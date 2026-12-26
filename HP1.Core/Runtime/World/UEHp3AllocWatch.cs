// HP3_ALLOC_WATCH=1 (a check aid of rule 1 "a tick allocates nothing in steady play"; off: one static bool test per scope):
// the bytes the calling thread allocated inside named pieces of the HP3 tick, INCLUSIVE of what they call. A piece whose
// allocations were removed is named here by its owner (static readonly int W = UEHp3AllocWatch.Site("Name")) and wrapped
// in `using var w = UEHp3AllocWatch.Enter(W);`. The frontend resets the counts when steady play begins and prints
// "[HP3alloc] ticks=N Name=bytes/calls ..." at the end of the run; tools/hp3/alloc_watch_check.sh fails when a piece
// allocates more per tick than its ceiling (tools/hp3/alloc_watch_ceilings.tsv; default 64 bytes: first-time work of an
// actor or a material seen for the first time is not a steady allocation).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace HP1.UEScript
{
    public static class UEHp3AllocWatch
    {
        public static readonly bool On = Environment.GetEnvironmentVariable("HP3_ALLOC_WATCH") == "1";
        static readonly List<string> s_names = new();
        static long[] s_bytes = new long[64], s_calls = new long[64];
        static long s_ticks;

        public static int Site(string name)
        {
            lock (s_names)
            {
                int i = s_names.IndexOf(name);
                if (i >= 0) return i;
                s_names.Add(name);
                if (s_names.Count > s_bytes.Length) { Array.Resize(ref s_bytes, s_bytes.Length * 2); Array.Resize(ref s_calls, s_calls.Length * 2); }
                return s_names.Count - 1;
            }
        }

        public readonly struct Scope : IDisposable
        {
            readonly int site; readonly long a0;
            internal Scope(int site) { this.site = site; a0 = GC.GetAllocatedBytesForCurrentThread(); }
            internal Scope(int site, long a0) { this.site = site; this.a0 = a0; }
            public void Dispose()
            {
                if (site < 0) return;
                s_bytes[site] += GC.GetAllocatedBytesForCurrentThread() - a0; s_calls[site]++;
            }
        }
        public static Scope Enter(int site) => On ? new Scope(site) : new Scope(-1, 0);

        // the frontend, between ticks: steady play begins (counts from zero) / one tick counted
        public static void Reset() { Array.Clear(s_bytes); Array.Clear(s_calls); s_ticks = 0; }
        public static void Tick() => s_ticks++;
        public static string Line()
        {
            var sb = new StringBuilder("[HP3alloc] ticks=").Append(s_ticks.ToString(CultureInfo.InvariantCulture));
            for (int i = 0; i < s_names.Count; i++)
                sb.Append(' ').Append(s_names[i]).Append('=').Append(s_bytes[i].ToString(CultureInfo.InvariantCulture)).Append('/').Append(s_calls[i].ToString(CultureInfo.InvariantCulture));
            return sb.ToString();
        }
    }
}
