// THE METHODS THE PRECOMPILED IMAGE CANNOT HOLD, COMPILED AT THE START (rule 3 of DECISIONS 2026-12-23: nothing for the first
// time in play).
//
// HPEngine.prepare.txt next to the program is written by the publish (packaging/r2r_generics/Program.cs): a line
// "<type>\t<method>[\t<type argument>...]" for each framework method the engine can reach and crossgen2 leaves out. A background thread has the JIT
// compile them (RuntimeHelpers.PrepareMethod): none is called, no type is initialised, nothing of the game is touched. A line
// that names nothing is skipped and a method missing from the list is compiled at its first call, as before (PlayBudget counts
// it). No file (a plain build, iOS): nothing to do. HPE_JIT_PREPARE=0: off (a check).
using System.Reflection;
using System.Runtime.CompilerServices;

namespace HPEngine
{
    static class JitPrepare
    {
        public static void Start()
        {
            string list = Path.Combine(AppContext.BaseDirectory, "HPEngine.prepare.txt");
            if (Environment.GetEnvironmentVariable("HPE_JIT_PREPARE") == "0" || !File.Exists(list)) return;
            new Thread(() => Run(list)) { Name = "JitPrepare", IsBackground = true, Priority = ThreadPriority.BelowNormal }.Start();
        }

        static void Run(string list)
        {
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            int done = 0, skipped = 0;
            string[] lines;
            try { lines = File.ReadAllLines(list); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return; }
            foreach (string line in lines)
            {
                string[] part = line.Split('\t');
                try
                {
                    Type type = Type.GetType(part[0], throwOnError: true);
                    Type[] args = Array.ConvertAll(part[2..], a => Type.GetType(a, throwOnError: true));
                    RuntimeTypeHandle[] handles = Array.ConvertAll([.. type.GetGenericArguments(), .. args], a => a.TypeHandle);
                    MemberInfo[] named = part[1] == ".cctor" ? [type.TypeInitializer]
                        : type.GetMember(part[1], MemberTypes.Method | MemberTypes.Constructor, BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                    int before = done;
                    foreach (MethodBase m in named)   // every overload of the name with as many type parameters
                        if ((m.IsGenericMethod ? m.GetGenericArguments().Length : 0) == args.Length) { RuntimeHelpers.PrepareMethod(m.MethodHandle, handles); done++; }
                    if (done == before) skipped++;
                }
                catch (Exception) { skipped++; }   // a list and a program of different builds: the method is compiled when it is first called
            }
            if (PlayBudget.On) Console.WriteLine(FormattableString.Invariant($"[Budget] prepared {done} methods, skipped {skipped}, in {System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds:F0} ms on a background thread"));
        }
    }
}
