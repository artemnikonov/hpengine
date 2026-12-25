// HP3 TAGGED PROPERTIES (D-93 stage 1): the LOAD path of HP3's UStruct::SerializeTaggedProperties, the one reader of the
// tags of every HP3 object (class defaults, map actors, any export with a script class). HP1/HP2 keep their own readers
// (UELib's list + UEPackageReader's walker, UEObject.DecodeStructDefault): their Core reads every struct binary.
//
// What the HP3 body does on load [HP3 Core 0x1011e460..0x1011e8d0, decompile Core.dll.c:35953, disasm Core.asm]:
//   tag (FUN_1011d0c0): name (None ends), info byte (type & 0xf, size code & 0x70, bit 0x80 = array index follows, or the
//     value of a bool), struct name when type 10, size, array index (1/2/4 bytes) unless bool;
//   property: the FIRST of the struct's PropertyLink (+0x68, next +0x50) with the tag's name — PropertyLink is built by
//     UStruct::Link [HP3 0x1011f6e0] with TFieldIterator (FUN_1010a0f0): own fields, then GetInheritanceSuper's;
//   not found -> "Property %s of %s not found", the value skipped by its size;
//   a dynamic array met by a tag of its INNER type (not 9) -> "Converting in %s of %s to dynamic array": element
//     ArrayIndex (AddZeroed up to it) gets the value;
//   a byte tag on a float property -> one byte, stored as a float;
//   other type mismatch -> "Type mismatch", skipped by size;
//   ArrayIndex < ArrayDim: a struct tag whose struct name differs -> skipped; ShouldSerializeValue (not CPF_Native, not
//     CPF_Transient on a persistent archive) -> FPropertyTag::SerializeTaggedProperty (FUN_1011b670: a bool takes the tag's
//     bit, everything else Property->SerializeItem), and ONLY for Ar.Ver < 0x76 the read is checked against the tag size
//     ("Tag %s of %s size mismatch", then Seek to the tag's end) [disasm 0x1011e870 cmp [eax+4], 0x76]. At v129 the tag
//     size is NOT used once the value is read: HP3_InsideHub's Region tags carry a size without their nested None
//     (audit/hp3_recon_2026-12-05.md) and the original reads them right; any skip by size there loses the later tags;
//   otherwise (not serializable, array bounds) skipped by size.
// SerializeItem per property [HP3 Core 0x1014bce0..0x1014e2b0]: byte 1, int/float 4, bool 1 byte, name and object a compact
// index, string FString, array a compact count then Inner->SerializeItem per element (a load empties and AddZeroes it),
// delegate an object then a name, struct: for a loading/saving archive with Ver > 0x75 and a struct named anything but
// Vector/Rotator/Color (hardcoded FNames 0x57/0x58/0x5a) its own SerializeTaggedProperties (nested tags + None), else
// SerializeBin (own fields then the super's, CPF_Native never, CPF_Transient not on a persistent archive, ArrayDim times).
//
// The reader returns WRITES (a path of property/index steps and a value), applied by Apply: a nested struct tag
// overwrites one member of the value already there (the defaults' or the super defaults'), exactly as the original
// writes into the object's memory; a whole value (an array, a binary struct, an element of an array) replaces.
using System;
using System.Collections.Generic;
using HP1.UEScript;
using UELib.Core;
using Vector3 = HP1.UEScript.UEVector;

namespace HP1.Core
{
    public static class UETaggedProperties
    {
        // One step of a write: a property (its element Index when ArrayDim > 1), or element Index of a dynamic array.
        public readonly struct Step
        {
            public readonly UProperty Prop; public readonly int Index; public readonly bool DynElem;
            public Step(UProperty prop, int index, bool dynElem) { Prop = prop; Index = index; DynElem = dynElem; }
        }
        public sealed class Write { public Step[] Path; public object Value; }

        // The archive: the package bytes, its version, its name table, how an object reference resolves, the log lines.
        public sealed class Archive
        {
            public byte[] B; public int P; public int Ver;
            public IReadOnlyList<string> Names;
            public Func<int, object> Object;
            // Ar.Preload(Struct) of a binary struct value [HP3 Core 0x1014d8be]; the linker replay (UELinkerSim) sets it
            public Action<UStruct> Preload;
            public readonly List<string> Log = new();
        }

        const ulong CPF_Native = 0x1000, CPF_Transient = 0x2000;

        // Original: Core.dll ?SerializeTaggedProperties@UStruct@@UAEXAAVFArchive@@PAEPAVUClass@@@Z [HP3 0x1011e460]
        // Original: not exported: FUN_1011d0c0 [HP3 Core 0x1011d0c0] (FPropertyTag operator<<; called at the top of the load loop)
        // Original: not exported: FUN_1011b670 [HP3 Core 0x1011b670] (FPropertyTag::SerializeTaggedProperty; unwind string)
        // Original: Core.dll ?ShouldSerializeValue@UProperty@@QBEHAAVFArchive@@@Z [HP3 0x10103180]
        public static List<Write> Read(Archive ar, UStruct decl)
        {
            var writes = new List<Write>();
            ReadInto(ar, decl, Array.Empty<Step>(), writes);
            return writes;
        }

        // ── where the tags are ────────────────────────────────────────────
        // CLASS DEFAULTS: UClass::Serialize [HP3 Core 0x1011ecf0] ends with SerializeTaggedProperties(Ar, Defaults,
        // SuperClass) on load, so the defaults' tags run to the export's end. Their start is the first tag UELib read
        // (UDefaultProperty._TagPosition, the position in the export's buffer before its name): UELib's v129 class reader
        // places it and nothing else of UELib's tag list is used; a class without a tag has nothing to read. The read
        // must end exactly at SerialSize, or the start was wrong: loud.
        // ponytail: decoded per class once and cached; the cache lives as long as the class object.
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<UClass, Decoded> _classDefaults = new();
        public sealed class Decoded { public List<Write> Writes; public List<string> Log; public int Start, End; }
        static readonly System.Reflection.PropertyInfo _tagPosition = typeof(UDefaultProperty).GetProperty("_TagPosition",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        static readonly Dictionary<string, byte[]> _files = new(StringComparer.OrdinalIgnoreCase);

        public static Decoded ClassDefaults(UClass cls)
        {
            if (_classDefaults.TryGetValue(cls, out Decoded d)) return d;
            d = ClassDefaults(cls, idx => UEObject.ResolveAtomicObjRef(cls, idx));
            _classDefaults.AddOrUpdate(cls, d);
            return d;
        }

        // The same read with the caller's object resolver, not cached (the judge's dump: raw indices).
        public static Decoded ClassDefaults(UClass cls, Func<int, object> objectRef)
        {
            var d = new Decoded { Writes = new List<Write>(), Log = new List<string>(), Start = -1 };
            if (cls.Properties is { Count: > 0 } tags)
            {
                if (_tagPosition is null) throw new MissingMemberException("UELib UDefaultProperty._TagPosition (the HP3 defaults' start)");
                var pkg = cls.Package;
                var e = cls.ExportTable;
                byte[] file;
                lock (_files)
                    if (!_files.TryGetValue(pkg.FullPackageName, out file)) _files[pkg.FullPackageName] = file = System.IO.File.ReadAllBytes(pkg.FullPackageName);
                d.Start = (int)(long)_tagPosition.GetValue(tags[0]);
                var names = new string[pkg.Names.Count];
                for (int i = 0; i < names.Length; i++) names[i] = pkg.Names[i].Name;
                var ar = new Archive
                {
                    B = file,
                    P = (int)e.SerialOffset + d.Start,
                    Ver = (int)pkg.Version,
                    Names = names,
                    Object = objectRef,
                };
                d.Writes = Read(ar, cls);
                d.Log = ar.Log;
                d.End = ar.P - (int)e.SerialOffset;
                if (d.End != e.SerialSize)
                    throw new System.IO.InvalidDataException($"HP3 defaults of {pkg.PackageName}.{N(cls)}: tags from {d.Start} ended at {d.End}, SerialSize {e.SerialSize}");
            }
            return d;
        }

        // ANY EXPORT WITH A SCRIPT CLASS (a map actor, a resource): UObject::Serialize [HP3 Core 0x10140640] reads the state
        // frame of an RF_HasStack object, then Class->SerializeTaggedProperties(Ar, this, Class). What follows the None is
        // the class's native body (StaticMesh, Level, textures ...), not read here: End says where the tags ended.
        // Original: Core.dll ?Serialize@UObject@@UAEXAAVFArchive@@@Z [HP3 0x10140640]
        public static Decoded Export(UEPackageReader reader, PackageExport export, UClass cls, Func<int, object> objectRef)
        {
            var ar = new Archive { B = reader.Data, P = reader.TagsStart(export), Ver = reader.Version, Names = reader.NameTable, Object = objectRef };
            int start = ar.P;
            var writes = Read(ar, cls);
            return new Decoded { Writes = writes, Log = ar.Log, Start = start - export.Offset, End = ar.P - export.Offset };
        }

        static void ReadInto(Archive ar, UStruct decl, Step[] prefix, List<Write> writes)
        {
            string declName = N(decl);
            while (true)
            {
                string name = ar.Names[Compact(ar)];
                if (string.Equals(name, "None", StringComparison.OrdinalIgnoreCase)) return;
                byte info = ar.B[ar.P++];
                int type = info & 0xf;
                string structName = type == 10 ? ar.Names[Compact(ar)] : null;
                int size = (info & 0x70) switch
                {
                    0x00 => 1,
                    0x10 => 2,
                    0x20 => 4,
                    0x30 => 12,
                    0x40 => 16,
                    0x50 => ar.B[ar.P++],
                    0x60 => BitConverter.ToUInt16(ar.B, (ar.P += 2) - 2),
                    _ => BitConverter.ToInt32(ar.B, (ar.P += 4) - 4),
                };
                int index = 0;
                if ((info & 0x80) != 0 && type != 3)
                {
                    int b0 = ar.B[ar.P++];
                    if ((b0 & 0x80) == 0) index = b0;
                    else if ((b0 & 0xc0) == 0x80) index = ((b0 & 0x7f) << 8) | ar.B[ar.P++];
                    else { index = ((b0 & 0x3f) << 24) | (ar.B[ar.P] << 16) | (ar.B[ar.P + 1] << 8) | ar.B[ar.P + 2]; ar.P += 3; }
                }
                bool tagBool = (info & 0x80) != 0;

                UProperty p = FindLink(decl, name);
                if (p is null) { Skip(ar, size, $"Property {name} of {declName} not found"); continue; }
                int id = TypeId(p);
                if (p is UArrayProperty ap && type != 9)
                {
                    if (TypeId(ap.InnerProperty) == type)
                    {
                        ar.Log.Add($"Converting in {name} of {declName} to dynamic array");
                        var step = new Step(p, index, true);
                        if (ap.InnerProperty is UBoolProperty) Add(writes, prefix, step, tagBool);
                        else ReadValue(ar, ap.InnerProperty, Append(prefix, step), writes, 0);
                        continue;
                    }
                }
                if (type == 1 && id == 4)
                {
                    // the byte is stored at Offset + ElementSize * ArrayIndex with no bounds check: refused loudly past ArrayDim
                    if (index >= Math.Max(1, (int)p.ArrayDim))
                        throw new NotSupportedException($"byte tag {name}[{index}] of {declName} on a float property past ArrayDim {p.ArrayDim}");
                    Add(writes, prefix, new Step(p, index, false), (float)ar.B[ar.P++]);
                    continue;
                }
                if (type != id) { Skip(ar, size, $"Type mismatch in {name} of {declName}: file {type}, class {id}"); continue; }
                if (index >= Math.Max(1, (int)p.ArrayDim)) { Skip(ar, size, $"Array bounds in {name} of {declName}: {index}/{p.ArrayDim}"); continue; }
                if (type == 10 && !string.Equals(N(StructOf(p)), structName, StringComparison.OrdinalIgnoreCase))
                {
                    Skip(ar, size, $"Property {name} of {declName} struct type mismatch {structName}/{N(StructOf(p))}");
                    continue;
                }
                if (!ShouldSerialize(p))
                {
                    Skip(ar, size, string.Equals(name, "XLevel", StringComparison.OrdinalIgnoreCase) ? null : $"Property {name} of {declName} is not serializable");
                    continue;
                }
                int start = ar.P;
                var here = new Step(p, index, false);
                if (p is UBoolProperty) Add(writes, prefix, here, tagBool);
                else ReadValue(ar, p, Append(prefix, here), writes, size);
                if (ar.Ver < 0x76 && ar.P - start != size)
                {
                    ar.Log.Add($"Tag {name} of {declName} size mismatch: Serial {ar.P - start}, Tag {size}");
                    ar.P = start + size;
                }
            }
        }

        static void Skip(Archive ar, int size, string why)
        {
            if (why is not null) ar.Log.Add(why);
            ar.P += size;
        }

        static void Add(List<Write> writes, Step[] prefix, Step step, object value)
            => writes.Add(new Write { Path = Append(prefix, step), Value = value });

        static Step[] Append(Step[] prefix, Step s)
        {
            var a = new Step[prefix.Length + 1];
            prefix.CopyTo(a, 0);
            a[^1] = s;
            return a;
        }

        // UStructProperty::SerializeItem's choice [HP3 Core 0x1014d886..0x1014d89f]: Ver > 0x75 and not Vector/Rotator/Color.
        static bool Tagged(Archive ar, UStructProperty sp)
            => ar.Ver > 0x75 && N(sp.Struct) is string n
               && !n.Equals("Vector", StringComparison.OrdinalIgnoreCase)
               && !n.Equals("Rotator", StringComparison.OrdinalIgnoreCase)
               && !n.Equals("Color", StringComparison.OrdinalIgnoreCase);

        static bool ShouldSerialize(UProperty p)
        {
            ulong f = (ulong)p.PropertyFlags;
            return (f & CPF_Native) == 0 && (f & CPF_Transient) == 0;   // a package load is persistent, not saving
        }

        // UProperty::GetID [HP3 Core 0x1014de70] = the property class's hardcoded FName (FName::StaticInit, Core.dll.c:63366):
        // Byte 1, Int 2, Bool 3, Float 4, Object 5 (Class answers 5, ?GetID@UClassProperty 0x101033b0), Name 6, Delegate 7,
        // Array 9, Struct 10, Str 13, Map 14, FixedArray 15.
        static int TypeId(UProperty p) => p switch
        {
            UByteProperty => 1,
            UIntProperty => 2,
            UBoolProperty => 3,
            UFloatProperty => 4,
            UObjectProperty => 5,
            UNameProperty => 6,
            UDelegateProperty => 7,
            UArrayProperty => 9,
            UStructProperty => 10,
            UStrProperty => 13,
            UMapProperty => 14,
            UFixedArrayProperty => 15,
            _ => throw new NotSupportedException($"HP3 tagged properties: property class {p.GetType().Name} ({p.Name})"),
        };

        // SerializeItem of one whole value. maxBytes: the MaxReadBytes SerializeBin checks below Ver 0x76.
        // Original: Core.dll ?SerializeItem@UByteProperty@@UBEXAAVFArchive@@PAXH@Z [HP3 0x1014bce0]
        // Original: Core.dll ?SerializeItem@UIntProperty@@UBEXAAVFArchive@@PAXH@Z [HP3 0x1014be40]
        // Original: Core.dll ?SerializeItem@UBoolProperty@@UBEXAAVFArchive@@PAXH@Z [HP3 0x1014c2f0]
        // Original: Core.dll ?SerializeItem@UFloatProperty@@UBEXAAVFArchive@@PAXH@Z [HP3 0x1014c450]
        // Original: Core.dll ?SerializeItem@UObjectProperty@@UBEXAAVFArchive@@PAXH@Z [HP3 0x1014c7e0]
        // Original: Core.dll ?SerializeItem@UNameProperty@@UBEXAAVFArchive@@PAXH@Z [HP3 0x1014c930]
        // Original: Core.dll ?SerializeItem@UStrProperty@@UBEXAAVFArchive@@PAXH@Z [HP3 0x1014c9f0]
        // Original: Core.dll ?SerializeItem@UArrayProperty@@UBEXAAVFArchive@@PAXH@Z [HP3 0x1014d080]
        // Original: Core.dll ?SerializeItem@UStructProperty@@UBEXAAVFArchive@@PAXH@Z [HP3 0x1014d870]
        // Original: Core.dll ?SerializeItem@UDelegateProperty@@UBEXAAVFArchive@@PAXH@Z [HP3 0x1014e2b0]
        static object ReadItem(Archive ar, UProperty p, int maxBytes)
        {
            switch (p)
            {
                case UByteProperty: return ar.B[ar.P++];
                case UIntProperty: { int v = BitConverter.ToInt32(ar.B, ar.P); ar.P += 4; return v; }
                case UFloatProperty: { float v = BitConverter.ToSingle(ar.B, ar.P); ar.P += 4; return v; }
                case UBoolProperty: return ar.B[ar.P++] != 0;
                case UNameProperty: return new UEName(ar.Names[Compact(ar)]);
                case UStrProperty:
                    if (!UEObject.ReadAtomicFString(ar.B, ref ar.P, out string s)) throw new System.IO.InvalidDataException($"FString of {p.Name}");
                    return s;
                case UDelegateProperty:
                    {
                        // Ar << Object (+0) << FunctionName (+4): a loaded {None, None} is the same 8 zero bytes as the VM's
                        // zero delegate, which the port holds as null.
                        int oi = Compact(ar); string fn = ar.Names[Compact(ar)];
                        return oi == 0 && fn.Equals("None", StringComparison.OrdinalIgnoreCase) ? null : new UEDelegate(ar.Object(oi), fn);
                    }
                case UObjectProperty: return ar.Object(Compact(ar));
                case UArrayProperty ap:
                    {
                        int n = Compact(ar);
                        if (n < 0) throw new System.IO.InvalidDataException($"array<> {N(p)}: count {n}");
                        var list = new List<object>(n);
                        for (int k = 0; k < n; k++) list.Add(ReadItem(ar, ap.InnerProperty, maxBytes > 0 ? maxBytes / n : 0));
                        return list;
                    }
                case UStructProperty:
                    {
                        // an element of an array: AddZeroed, then the struct's SerializeItem into it
                        var writes = new List<Write>();
                        ReadStruct(ar, (UStructProperty)p, Array.Empty<Step>(), writes, maxBytes);
                        object value = ZeroOf(p);
                        foreach (var w in writes) value = Apply(value, w);
                        return value;
                    }
                default:
                    throw new NotSupportedException($"HP3 tagged properties: SerializeItem of {p.GetType().Name} {p.Name}");
            }
        }

        // SerializeItem of one value INTO what the path already holds: a struct writes member by member (nested tags or
        // SerializeBin), so the members it does not serialize keep their value, as in the object's memory; any other
        // property is one whole value.
        static void ReadValue(Archive ar, UProperty p, Step[] path, List<Write> writes, int maxBytes)
        {
            if (p is UStructProperty sp) ReadStruct(ar, sp, path, writes, maxBytes);
            else writes.Add(new Write { Path = path, Value = ReadItem(ar, p, maxBytes) });
        }

        static void ReadStruct(Archive ar, UStructProperty sp, Step[] path, List<Write> writes, int maxBytes)
        {
            UStruct def = StructOf(sp);
            if (Tagged(ar, sp)) { ReadInto(ar, def, path, writes); return; }
            ar.Preload?.Invoke(def);
            ReadBin(ar, def, path, writes, maxBytes);
        }

        // Original: Core.dll ?SerializeBin@UStruct@@UAEXAAVFArchive@@PAEH@Z [HP3 0x1011e220]
        static void ReadBin(Archive ar, UStruct def, Step[] path, List<Write> writes, int maxBytes)
        {
            if (ar.Ver < 0x73 && N(def) == "DecorationLayer")
                throw new NotSupportedException("HP3 SerializeBin: the DecorationLayer branch below Ver 0x73 is not read");
            int end = ar.P + maxBytes;
            foreach (UProperty f in UEObject.SerializeBinFields(def))
            {
                if (!ShouldSerialize(f)) continue;
                for (int k = 0; k < Math.Max(1, (int)f.ArrayDim); k++)
                {
                    if (ar.Ver < 0x76 && maxBytes != 0 && ar.P >= end)
                    {
                        ar.Log.Add($"Binary serialized struct property {N(f)} of {N(def)} past the tag");
                        continue;
                    }
                    ReadValue(ar, f, Append(path, new Step(f, k, false)), writes, 0);
                }
            }
        }

        static string N(UELib.Core.UObject o) => o?.Name?.ToString();

        // The struct of a struct property (an import stub replaced by its export, as every struct reader does).
        static UStruct StructOf(UProperty p)
        {
            var (full, mark) = HP1.UEScript.Render.ShippedLayout.ResolveStruct((p as UStructProperty)?.Struct);
            if (mark is not null) throw new NotSupportedException($"HP3 tagged properties: struct of {p.Name} {mark}");
            return full;
        }

        // PropertyLink order: own fields, then the inheritance super's (a class through the registry's canonical super).
        static UProperty FindLink(UStruct decl, string name)
        {
            for (UStruct s = decl; s is not null; s = Super(s))
                foreach (UProperty p in s.EnumerateFields<UProperty>())
                    if (string.Equals(N(p), name, StringComparison.OrdinalIgnoreCase)) return p;
            return null;
        }

        static UStruct Super(UStruct s)
        {
            if (s is UClass c) return UEInterpreter.CanonicalSuper(c);
            if (s.Super is not UStruct sup) return null;
            var (full, mark) = HP1.UEScript.Render.ShippedLayout.ResolveStruct(sup);
            if (mark is not null) throw new NotSupportedException($"HP3 tagged properties: super of {s.Name} {mark}");
            return full;
        }

        // The zero value of a property (one element): what AddZeroed / a zero-filled object holds.
        static object ZeroOf(UProperty p) => p switch
        {
            UStructProperty => UEObject.ZeroStructValue(StructOf(p)),
            UArrayProperty => new List<object>(),
            UDelegateProperty or UObjectProperty => null,
            _ => UEObject.ZeroValueForType(p.Type),
        };

        static int Compact(Archive ar)
        {
            int b0 = ar.B[ar.P++], v = b0 & 0x3f;
            if ((b0 & 0x40) != 0)
                for (int k = 0, shift = 6; k < 4; k++, shift += 7) { int b = ar.B[ar.P++]; v |= (b & 0x7f) << shift; if ((b & 0x80) == 0) break; }
            return (b0 & 0x80) != 0 ? -v : v;
        }

        // ── applying writes ───────────────────────────────────────────────
        // The container is a class-level object (a slot per property key, UEObject.PropKey: a shadowed declaration has its
        // own slot), a struct bag (a slot per member name) or a value struct (Vector/Rotator/Plane: members through
        // UEValue.Get/SetStructMember). Returns the container (a value struct is a new value).
        public static object Apply(object container, Write w) => Set(container, w.Path, 0, w.Value);

        static object Set(object container, Step[] path, int i, object value)
        {
            Step s = path[i];
            string key = container is UEObject o && !o.IsStruct
                ? UEObject.PropKey(o.Class, N(s.Prop.Outer), N(s.Prop)) : N(s.Prop);
            object slot = Get(container, key);
            object Leaf(object cur) => i == path.Length - 1 ? UEValue.CopyValue(value)
                : Set(cur ?? ZeroOf(s.DynElem ? ((UArrayProperty)s.Prop).InnerProperty : s.Prop), path, i + 1, value);
            if (s.DynElem)
            {
                var list = slot as List<object> ?? new List<object>();
                UProperty inner = ((UArrayProperty)s.Prop).InnerProperty;
                while (list.Count <= s.Index) list.Add(ZeroOf(inner));   // FArray::AddZeroed up to ArrayIndex
                list[s.Index] = Leaf(list[s.Index]);
                slot = list;
            }
            else if (s.Prop.ArrayDim > 1)
            {
                var list = slot as System.Collections.IList ?? UEObject.ZeroStaticArray(s.Prop);
                list[s.Index] = Leaf(list[s.Index]);
                slot = list;
            }
            else slot = Leaf(slot);
            return Put(container, key, slot);
        }

        static object Get(object container, string key)
            => container is UEObject o ? o.GetProp(key) : UEValue.GetStructMember(container, key);

        static object Put(object container, string key, object v)
        {
            if (container is UEObject o) { o.Props.Put(key, v); return o; }
            if (container is Vector3 or UERotator or UEPlane) return UEValue.SetStructMember(container, key, v);
            throw new NotSupportedException($"HP3 tagged properties: write {key} into a {container?.GetType().Name ?? "null"}");
        }
    }
}
