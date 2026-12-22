// What a slow tick or frame made for the first time (a texture decoded, a mesh read, an actor spawned): the names behind the
// phase milliseconds of the [Hitch] / [HP3] slow lines, so a player's log says what to look at. Measurement only: nothing reads
// it but the log. One list per thread; a frontend clears it where its tick or frame begins.
using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace HP1.UEScript
{
    public static class UESlow
    {
        const int Kept = 256;
        [ThreadStatic] static List<(string What, string Name, double Ms)> _items;

        // methods the thread had compiled itself when the list was cleared, and the time that took: a method the ReadyToRun
        // image does not hold is compiled on its first call, inside the tick or frame that makes it
        [ThreadStatic] static long _jitMethods, _jitTicks;

        public static void Clear()
        {
            _items?.Clear();
            _jitMethods = System.Runtime.JitInfo.GetCompiledMethodCount(currentThread: true);
            _jitTicks = System.Runtime.JitInfo.GetCompilationTime(currentThread: true).Ticks;
        }
        static string Jit()
        {
            long n = System.Runtime.JitInfo.GetCompiledMethodCount(currentThread: true) - _jitMethods;
            double ms = (System.Runtime.JitInfo.GetCompilationTime(currentThread: true).Ticks - _jitTicks) / (double)TimeSpan.TicksPerMillisecond;
            return n == 0 ? "" : FormattableString.Invariant($" jit={n}/{ms:F1}ms");
        }
        // since: a Stopwatch timestamp at the item's start
        public static void Note(string what, string name, long since)
        {
            var l = _items ??= new();
            if (l.Count < Kept) l.Add((what, name, Stopwatch.GetElapsedTime(since).TotalMilliseconds));
        }

        // " jit=<methods>/<ms>", then " new: <what> <count>/<ms> (<name> <ms>, ...)" for each kind, the longest names first; "" when
        // there is neither.
        public static string Take(int names = 8)
        {
            string jit = Jit();
            if (_items is not { Count: > 0 } l) return jit;
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            var sb = new System.Text.StringBuilder(jit + " new:");
            var kinds = new List<string>();
            foreach (var i in l) if (!kinds.Contains(i.What)) kinds.Add(i.What);
            foreach (string k in kinds)
            {
                var by = new Dictionary<string, (int N, double Ms)>(StringComparer.Ordinal);
                double ms = 0; int n = 0;
                foreach (var i in l) if (i.What == k) { var b = by.GetValueOrDefault(i.Name); by[i.Name] = (b.N + 1, b.Ms + i.Ms); ms += i.Ms; n++; }
                var top = new List<KeyValuePair<string, (int N, double Ms)>>(by);
                top.Sort((a, b) => b.Value.Ms.CompareTo(a.Value.Ms));
                sb.Append(' ').Append(k).Append(' ').Append(n).Append('/').Append(ms.ToString("F1", inv)).Append("ms (");
                for (int i = 0; i < top.Count && i < names; i++)
                    sb.Append(i > 0 ? ", " : "").Append(top[i].Key).Append(top[i].Value.N > 1 ? " x" + top[i].Value.N : "").Append(' ').Append(top[i].Value.Ms.ToString("F1", inv));
                sb.Append(')');
            }
            l.Clear();
            return sb.ToString();
        }
    }
}
