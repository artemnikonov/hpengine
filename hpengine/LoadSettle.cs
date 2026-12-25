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
        // caches: the caller's own figures for the [Mem] line (device textures, levels still in memory), asked after the collections
        public static void Run(string map, Func<string> caches = null)
        {
            if (!System.Runtime.GCSettings.IsServerGC) return;   // HP1 (workstation GC): small young budget, nothing to settle
            var sw = Stopwatch.StartNew();
            GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: false);
            double fullMs = sw.Elapsed.TotalMilliseconds;
            GC.Collect(1, GCCollectionMode.Forced, blocking: true);
            var g = GC.GetGCMemoryInfo(GCKind.Ephemeral);
            Console.WriteLine(FormattableString.Invariant($"[Load] settled the heap in {sw.Elapsed.TotalMilliseconds:F0} ms (full {fullMs:F0}), last promoted {g.PromotedBytes / 1048576.0:F0} MB, heap {g.HeapSizeBytes / 1048576.0:F0} MB (map={map})"));
            // MEMORY OVER A SESSION, one line per level load (a measurement; DECISIONS 2026-12-24 "Memory over a session"): what is
            // alive after the full collection above (the heap less its free blocks), the heap as the collector holds it, the
            // process. A session's lines in a player's journal are the growth per level visited.
            var f = GC.GetGCMemoryInfo(GCKind.FullBlocking);
            Console.WriteLine(FormattableString.Invariant($"[Mem] map={map} load {++s_loads}: alive {(f.HeapSizeBytes - f.FragmentedBytes) / 1048576.0:F0} MB, heap {g.HeapSizeBytes / 1048576.0:F0} MB, committed {g.TotalCommittedBytes / 1048576.0:F0} MB, process {Environment.WorkingSet / 1048576.0:F0} MB{(caches is null ? "" : "; " + caches())}"));
            s_again = Again;
        }
        static int s_loads;

        // THE LEVEL'S FIRST FRAMES. Run comes right after the tick that loaded the level; the level's next tick (its first
        // frame build, emitters, scripts' first states: 816 ms on the Steam Deck in HP3_Adv1Express) and the executor's first
        // frame (312 ms of uploads) allocate after it, and what they keep was copied by the first young collections in play:
        // 36.6 ms at tick 356 and 54.2 ms at tick 937 of the author's play 2026-12-22 (25.5 and 19.2 ms the same evening),
        // 25-31 ms in every hidden run. So the two ephemeral collections are taken again Again ticks later, between two
        // ticks, next to the level's own long first frames. HPENGINE_TEST_SETTLE2=0: without it (a bench's before / after).
        public const int Again = 2, MaxAgain = 4;
        public const double LittleMb = 8;
        static int s_again;
        static readonly bool Second = Environment.GetEnvironmentVariable("HPENGINE_TEST_SETTLE2") != "0";
        public static void Ticked(string map)
        {
            if (s_again <= 0 || --s_again > 0 || !Second) return;
            // until a collection promotes little: one forced ephemeral collection does not always move what it kept to the next
            // generation (HP3_GroundsHub after two: 68 MB still in generation 1, copied again 4 s into play, 20.9 ms)
            var sw = Stopwatch.StartNew();
            var text = new System.Text.StringBuilder();
            for (int k = 0; k < MaxAgain; k++)
            {
                GC.Collect(1, GCCollectionMode.Forced, blocking: true);
                double mb = GC.GetGCMemoryInfo(GCKind.Ephemeral).PromotedBytes / 1048576.0;
                text.Append(k > 0 ? " + " : "").Append(mb.ToString("F0", System.Globalization.CultureInfo.InvariantCulture));
                if (mb < LittleMb) break;
            }
            Console.WriteLine(FormattableString.Invariant($"[Load] settled the first frames in {sw.Elapsed.TotalMilliseconds:F0} ms, promoted {text} MB (map={map})"));
        }
    }
}
