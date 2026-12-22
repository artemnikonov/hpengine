using System;
using System.Diagnostics;

namespace HPEngine
{
    /// <summary>
    /// The collections a level load owes, taken while its loading picture is still shown (scheduling only). Under server GC
    /// the young budget is large, so what a load leaves (50-280 MB) used to be copied by the first collections in play: one
    /// or two pauses of 30-110 ms within 20 s of the level's start (Steam Deck). One ephemeral collection only moves it from
    /// generation 0 to 1, where the next one copies all of it again; the second puts it in generation 2.
    /// The first is a full one: the level left is garbage in generation 2 (200-300 MB), and with the large budgets no
    /// collection reached it for whole sessions (1.8 GB after five HP3 levels, Steam Deck 2026-12-22).
    /// </summary>
    static class LoadSettle
    {
        public static void Run(string map)
        {
            if (!System.Runtime.GCSettings.IsServerGC) return;   // HP1 (workstation GC): small young budget, nothing to settle
            var sw = Stopwatch.StartNew();
            GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: false);
            double fullMs = sw.Elapsed.TotalMilliseconds;
            GC.Collect(1, GCCollectionMode.Forced, blocking: true);
            var g = GC.GetGCMemoryInfo(GCKind.Ephemeral);
            Console.WriteLine(FormattableString.Invariant($"[Load] settled the heap in {sw.Elapsed.TotalMilliseconds:F0} ms (full {fullMs:F0}), last promoted {g.PromotedBytes / 1048576.0:F0} MB, heap {g.HeapSizeBytes / 1048576.0:F0} MB (map={map})"));
        }
    }
}
