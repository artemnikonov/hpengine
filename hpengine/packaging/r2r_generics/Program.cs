// The methods the ReadyToRun compiler must precompile although it does not find them (DECISIONS "Rule 3: JIT on game threads").
//
//   r2r_generics <out.mibc> <prepare.txt> <assembly.dll> ... [--list <out.txt>]
//
// crossgen2 compiles the methods of its input assemblies that are visible from outside and what their code calls directly.
// Not in the image, so compiled by the JIT at the first call - on the game's thread, in play - are:
//   - a method of a generic instantiation that is reached only through a virtual or interface call;
//   - the types the runtime creates by reflection (sort helpers, comparers);
//   - a private or internal method, or any method of an instantiation, that crossgen2 inlined into every caller: tier-1 code
//     that does not inline it calls a body the image lacks.
// This program walks the IL of the given assemblies and of those they reference from call to call and names all of these:
// every method without type parameters; of generic instantiations each method the IL names, every virtual method and
// constructor of each type it names, and the overrides of the generic virtual methods it calls; the types CoreLib creates by
// reflection. It writes them as a .mibc profile (a list of methods without counts): crossgen2 compiles each method a profile
// names. It reads metadata only; no code of the assemblies runs.
// Some stay out of the image even when named (crossgen2 11.0.1, seen in the runtime's JIT events):
//   - the static constructor of an instantiation that shares code but is not over reference types only
//     (EqualityComparer<(string, int)>), and the constructor of such a lambda class (<>c);
//   - GenericArraySortHelper<T>.Sort of a value type;
//   - on x64, a method that uses Vector<T> (Span<T>.Fill, so string.PadLeft).
// The first two of the types the given assemblies can reach, and every method met that uses Vector<T>, are written to
// <prepare.txt>, a line "<type>\t<method>[\t<type argument>...]" each: the engine has them compiled at its start
// (JitPrepare.cs).
// The framework it reads is the one it runs on: a method the target's framework does not have is ignored by crossgen2.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;
using System.Runtime.Loader;

static class Program
{
    const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
    const int MaxDepth = 5;   // nesting of generic arguments: cuts recursive instantiations (crossgen2 has a cut of its own)

    static readonly HashSet<string> s_types = new(StringComparer.Ordinal), s_methods = new(StringComparer.Ordinal);
    static readonly List<MethodBase> s_out = new();
    static readonly Queue<MethodBase> s_bodies = new();
    static int s_unresolved;

    static int Main(string[] args)
    {
        string mibc = args[0], prepare = args[1], list = null;
        var inputs = new Dictionary<string, Assembly>();
        AssemblyLoadContext.Default.Resolving += (_, name) => inputs.GetValueOrDefault(name.Name);
        for (int i = 2; i < args.Length; i++)
            if (args[i] == "--list") list = args[++i]; else inputs[Path.GetFileNameWithoutExtension(args[i])] = Load(args[i]);
        // The given assemblies, then those they reference: every method without type parameters is written and walked.
        var seen = new HashSet<Assembly>(inputs.Values);
        foreach (Assembly a in inputs.Values) Walk(a);
        string[] reached = s_met.SelectMany(Prepared).ToArray();
        Assembly[] framework = [typeof(object).Assembly, .. inputs.Values.SelectMany(a => a.GetReferencedAssemblies()).Select(Find).Where(a => a is not null)];
        foreach (Assembly a in framework) if (seen.Add(a)) Walk(a);
        File.WriteAllLines(prepare, reached.Concat(s_vector.Select(Line)).Distinct().OrderBy(x => x, StringComparer.Ordinal));
        Write(mibc);
        var names = s_out.Select(Name).OrderBy(x => x, StringComparer.Ordinal).ToArray();
        if (list is not null) File.WriteAllLines(list, names);
        Console.WriteLine($"r2r_generics: {s_types.Count} types, {s_out.Count} methods, {s_unresolved} tokens not resolved -> {mibc}");
        return s_out.Count > 0 ? 0 : 1;
    }

    static Assembly Find(AssemblyName name) { try { return AssemblyLoadContext.Default.LoadFromAssemblyName(name); } catch (FileNotFoundException) { return null; } }

    static void Walk(Assembly a)
    {
        foreach (Type t in a.GetTypes())
            foreach (MethodBase m in Methods(t))
                if (!m.ContainsGenericParameters && !(t.Namespace?.StartsWith("System.Runtime.Intrinsics") ?? false)) Add(m);
        do { while (s_bodies.TryDequeue(out MethodBase m)) Scan(m); Overrides(); } while (s_bodies.Count > 0);
    }

    static IEnumerable<string> Prepared(Type t)
    {
        if (t.TypeInitializer is not null && Name(t).Contains("__Canon") && t.GetGenericArguments().Any(a => a.IsValueType))
        {
            yield return Full(t) + "\t.cctor";
            if (t.Name == "<>c") yield return Full(t) + "\t.ctor";
        }
        if (t.Name.StartsWith("GenericArraySortHelper`") && t.GetGenericArguments()[0].IsValueType) yield return Full(t) + "\tSort";
    }
    static readonly HashSet<MethodBase> s_vector = new();   // the methods whose IL names Vector<T>
    static string Line(MethodBase m) => Full(m.DeclaringType) + "\t" + m.Name + (m.IsGenericMethod ? "\t" + string.Join("\t", m.GetGenericArguments().Select(Full)) : "");
    // the assembly-qualified name without versions
    static string Full(Type t) => System.Text.RegularExpressions.Regex.Replace(t.AssemblyQualifiedName, @", Version=[^,\]]*, Culture=[^,\]]*, PublicKeyToken=[^,\]]*", "");

    // An assembly built for another processor (win-x64 on an arm64 Mac) holds the same IL, but the loader refuses its header.
    static Assembly Load(string path)
    {
        byte[] image = File.ReadAllBytes(path);
        int machine = BitConverter.ToInt32(image, 0x3c) + 4;
        if (BitConverter.ToUInt16(image, machine) != (ushort)Machine.I386)   // I386: any processor
            BitConverter.TryWriteBytes(image.AsSpan(machine), (ushort)(RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? Machine.Arm64 : Machine.Amd64));
        return AssemblyLoadContext.Default.LoadFromStream(new MemoryStream(image));
    }

    static IEnumerable<MethodBase> Methods(Type t) => t.GetMethods(All).Cast<MethodBase>().Concat(t.GetConstructors(All));

    // Every token of the method's body, with its type arguments put in.
    static void Scan(MethodBase m)
    {
        byte[] il;
        try { il = m.GetMethodBody()?.GetILAsByteArray(); } catch (Exception e) when (e is FileNotFoundException or TypeLoadException or BadImageFormatException) { s_unresolved++; return; }
        if (il is null) return;
        Type[] ta = m.DeclaringType is { IsGenericType: true } d ? d.GetGenericArguments() : null, ma = m.IsGenericMethod ? m.GetGenericArguments() : null;
        for (int i = 0; i < il.Length;)
        {
            int v = il[i++]; if (v == 0xfe) v = 0xfe00 | il[i++];
            switch (s_operand[v & 0xffff])
            {
                case OperandType.InlineNone: break;
                case OperandType.ShortInlineBrTarget: case OperandType.ShortInlineI: case OperandType.ShortInlineVar: i++; break;
                case OperandType.InlineVar: i += 2; break;
                case OperandType.InlineI8: case OperandType.InlineR: i += 8; break;
                case OperandType.InlineSwitch: i += 4 + 4 * BitConverter.ToInt32(il, i); break;
                case OperandType.InlineField: case OperandType.InlineMethod: case OperandType.InlineTok: case OperandType.InlineType:
                    int token = BitConverter.ToInt32(il, i); i += 4;
                    try
                    {
                        MemberInfo member = m.Module.ResolveMember(token, ta, ma);
                        if ((member as Type ?? member.DeclaringType) is { Namespace: "System.Numerics", Name: "Vector`1" or "Vector" } && m.DeclaringType.Namespace != "System.Numerics") s_vector.Add(m);
                        switch (member)
                        {
                            case Type t: Take(t); break;
                            case MethodBase c: if (c.DeclaringType is not null) Take(c.DeclaringType); Take(c); break;
                            case FieldInfo f: Take(f.DeclaringType); Take(f.FieldType); break;
                        }
                    }
                    catch (Exception e) when (e is ArgumentException or FileNotFoundException or TypeLoadException or BadImageFormatException or MissingMemberException or NotSupportedException) { s_unresolved++; }
                    break;
                default: i += 4; break;
            }
        }
    }
    static readonly Dictionary<int, OperandType> s_operand = typeof(OpCodes).GetFields().Select(f => (OpCode)f.GetValue(null)).ToDictionary(o => o.Value & 0xffff, o => o.OperandType);

    static bool Wanted(Type[] a) => a.Length > 0 && a.All(x => !x.IsByRef && !x.IsPointer && Depth(x) <= MaxDepth);
    static int Depth(Type t) => t.HasElementType ? Depth(t.GetElementType()) : t.IsGenericType ? 1 + t.GetGenericArguments().Max(Depth) : 0;

    static void Take(Type t)
    {
        while (t is { HasElementType: true }) t = t.GetElementType();
        if (t is null || t.ContainsGenericParameters || !t.IsGenericType) return;
        foreach (Type a in t.GetGenericArguments()) Take(a);
        if (!Wanted(t.GetGenericArguments()) || t.Namespace is "System.Runtime.Intrinsics" or "System.Numerics" || !s_types.Add(Name(t))) return;
        s_met.Add(t);
        for (Type d = t.BaseType; d is not null; d = d.BaseType)
        {
            if (!s_derived.TryGetValue(Name(d), out var of)) s_derived.Add(Name(d), of = new());
            of.Add(t);
        }
        if (t.BaseType is { } b) Take(b);
        foreach (MethodBase m in Methods(t)) if ((m.IsVirtual || m is ConstructorInfo) && !m.IsGenericMethodDefinition) Add(m);
        foreach (Type made in ByReflection(t)) Take(made);
    }

    static void Take(MethodBase m)
    {
        if (m.ContainsGenericParameters || m.DeclaringType is not { } d || d.Namespace is "System.Runtime.Intrinsics" or "System.Numerics") return;
        Type[] a = d.IsGenericType ? d.GetGenericArguments() : Type.EmptyTypes;
        if (m.IsGenericMethod) { foreach (Type x in m.GetGenericArguments()) Take(x); a = [.. a, .. m.GetGenericArguments()]; }
        if (Wanted(a)) Add(m);
        if (m is MethodInfo { IsVirtual: true, IsGenericMethod: true } g && !d.IsInterface) s_virtual.Add(g);
    }

    // A generic virtual method (LINQ's Iterator<T>.Select<R>) is bound at run time: its overrides in the types met.
    static readonly HashSet<MethodInfo> s_virtual = new();
    static readonly List<Type> s_met = new();
    static readonly Dictionary<string, List<Type>> s_derived = new(StringComparer.Ordinal);   // by the base type's name
    static readonly HashSet<(MethodInfo, Type)> s_bound = new();
    static void Overrides()
    {
        foreach (MethodInfo v in s_virtual.ToArray())
            foreach (Type t in s_derived.GetValueOrDefault(Name(v.DeclaringType))?.ToArray() ?? [])
                if (s_bound.Add((v, t)))
                    foreach (MethodInfo o in t.GetMethods(All))
                        if (o.IsVirtual && o.IsGenericMethodDefinition && o.Name == v.Name && o.GetGenericArguments().Length == v.GetGenericArguments().Length)
                            Take(o.MakeGenericMethod(v.GetGenericArguments()));
    }

    static void Add(MethodBase m)
    {
        if (m.IsAbstract || !s_methods.Add(Name(m))) return;
        s_out.Add(m); s_bodies.Enqueue(m);
    }

    // The types CoreLib instantiates by reflection for a type (ArraySortHelper<T>.CreateArraySortHelper, ComparerHelpers).
    static IEnumerable<Type> ByReflection(Type t)
    {
        if (t.Assembly != typeof(object).Assembly || t.Namespace != "System.Collections.Generic") yield break;
        Type a = t.GetGenericArguments()[0];
        string made = t.Name switch
        {
            "ArraySortHelper`1" => Is(typeof(IComparable<>), a) ? "GenericArraySortHelper`1" : null,
            "ArraySortHelper`2" => Is(typeof(IComparable<>), a) ? "GenericArraySortHelper`2" : null,
            "Comparer`1" => a.IsEnum ? "EnumComparer`1" : Is(typeof(IComparable<>), a) ? "GenericComparer`1" : "ObjectComparer`1",
            "EqualityComparer`1" => a.IsEnum ? "EnumEqualityComparer`1" : Is(typeof(IEquatable<>), a) ? "GenericEqualityComparer`1" : "ObjectEqualityComparer`1",
            _ => null
        };
        if (made is null) yield break;
        Type g = typeof(object).Assembly.GetType("System.Collections.Generic." + made, throwOnError: true);
        yield return g.MakeGenericType(t.GetGenericArguments());
    }
    static bool Is(Type open, Type a) { try { return open.MakeGenericType(a).IsAssignableFrom(a); } catch (ArgumentException) { return false; } }

    // The name with every reference type argument as __Canon: instantiations that share code are one.
    static string Name(Type t)
    {
        if (t.IsArray) return Arg(t.GetElementType()) + "[]";
        if (!t.IsGenericType) return t.FullName ?? t.Name;
        return (t.GetGenericTypeDefinition().FullName) + "[" + string.Join(",", t.GetGenericArguments().Select(Arg)) + "]";
    }
    static string Arg(Type t) => t.IsValueType ? Name(t) : "System.__Canon";
    static string Name(MethodBase m) =>
        Name(m.DeclaringType) + "::" + m.Name + (m.IsGenericMethod ? "<" + string.Join(",", m.GetGenericArguments().Select(Arg)) + ">" : "") + " #" + m.MetadataToken.ToString("x8");

    // A .mibc is an assembly: AssemblyDictionary() lists the groups (the assemblies a group's methods need), a group's method
    // names its methods with ldtoken. The shape is that of the runtime pack's own tools/StandardOptimizationData.mibc.
    static void Write(string path)
    {
        var ab = new PersistedAssemblyBuilder(new AssemblyName("HPEngineGenerics"), typeof(object).Assembly);
        ModuleBuilder mod = ab.DefineDynamicModule("HPEngineGenerics");
        const MethodAttributes attrs = System.Reflection.MethodAttributes.Public | System.Reflection.MethodAttributes.Static;
        ILGenerator dict = mod.DefineGlobalMethod("AssemblyDictionary", attrs, typeof(void), Type.EmptyTypes).GetILGenerator();
        int n = 0;
        foreach (var g in s_out.GroupBy(Assemblies).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            MethodBuilder group = mod.DefineGlobalMethod("Assemblies_" + g.Key + "_" + ++n, attrs, typeof(void), Type.EmptyTypes);
            ILGenerator il = group.GetILGenerator();
            foreach (MethodBase m in g)
            {
                if (m is ConstructorInfo c) il.Emit(OpCodes.Ldtoken, mod.GetMethodMetadataToken(c)); else il.Emit(OpCodes.Ldtoken, (MethodInfo)m);
                il.Emit(OpCodes.Pop);
            }
            il.Emit(OpCodes.Ret);
            dict.Emit(OpCodes.Ldstr, g.Key); dict.Emit(OpCodes.Ldtoken, group); dict.Emit(OpCodes.Pop);
        }
        dict.Emit(OpCodes.Ret);
        mod.CreateGlobalFunctions();
        ab.Save(path);
    }

    // "<definition's assembly>;<other assemblies of the instantiation>;"
    static string Assemblies(MethodBase m)
    {
        var names = new List<string> { m.DeclaringType.Assembly.GetName().Name };
        void Of(Type t)
        {
            while (t.HasElementType) t = t.GetElementType();
            string a = t.Assembly.GetName().Name;
            if (!names.Contains(a)) names.Add(a);
            if (t.IsGenericType) foreach (Type x in t.GetGenericArguments()) Of(x);
        }
        Of(m.DeclaringType);
        if (m.IsGenericMethod) foreach (Type x in m.GetGenericArguments()) Of(x);
        return string.Join(";", names) + ";";
    }
}
