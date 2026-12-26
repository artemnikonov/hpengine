using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using HP1.UEScript;

namespace HPEngine
{
    /// <summary>
    /// HPE_BUDGET=1 (a measurement, all three games; tools/stutter_census.py reads it): what a presented frame's interval held
    /// that the rules of play forbid, one "[Budget]" line per interval that breaks one, and "[BudgetSum]" lines with the play
    /// time they are counted against. Reads only: no pacing or Core state.
    /// The rules (DECISIONS 2026-12-22 "Hitch classes"), for the Core thread and the window thread outside a level load:
    ///   disk   no byte read from or written to the storage (Linux: /proc/thread-self/io read_bytes / write_bytes; the Steam
    ///          Deck's SSD sleeps after 2 s and the first request waits 35 ms);
    ///   gc     no collector pause over 2 ms;
    ///   first  nothing made for the first time (UESlow: a texture, mesh, font page; a method compiled on the thread; the
    ///          frontend's own notes: a graphics pipeline, a sound) that takes 1 ms or more together;
    ///   Rule 3 of DECISIONS 2026-12-23 ("nothing happens for the first time in play") is counted apart from the 1 ms limit: every
    ///          interval of play that made anything at all prints a "[First]" line with the kinds and names, and "[BudgetSum]"
    ///          carries their count (first=items/ms) and the methods the two threads compiled themselves (jit=methods/ms; their names:
    ///          HPE_JIT_LOG=1, JitLog.cs).
    ///   wait   every display refresh gets a frame: `missed` counts the refreshes that got none (the intervals' excess over
    ///          one refresh period, carried from frame to frame) and the frames that showed nothing new (Stale).
    /// Where an interval went, so that a missed refresh is never without a counter (DECISIONS 2026-12-23 "Deck: every missed refresh has a counter"):
    ///   draw / front / late   the window thread's frame (build, draw, submit), its work between frames (taking a tick, serving
    ///          Core) and how long after its due time the frame started;
    ///   busy   how long the Core tick in progress had run when the frame was presented (0: Core idle). A frame that showed
    ///          nothing new while one tick ran for over two steps is the game's work of that tick (the census's `longtick`);
    ///   cinv   the Core thread's requests to the window thread in that tick (MainThread.Invoke: count / ms waited : the longest one);
    ///   wcpu / wrun / wflt and ccpu / crun / cflt   the window thread's interval and the Core thread's longest tick of it: ms on a
    ///          processor, ms runnable but not given one (Linux /proc/thread-self/schedstat), page faults (stat). A tick's
    ///          coretick - ccpu - crun is time it slept (a lock, the collector's suspension, a request to the window thread, the join
    ///          of the frame's lightmap worker); "[BudgetRun]" has its percentiles over every tick (tick-asleep, tick-invoke).
    /// Rule 4 (DECISIONS 2026-12-25 "A logic tick fits its step"): no Core tick of steady play costs more than the step the
    ///          display needs (one refresh period). Per map visit a "[BudgetTick]" line: the ticks that ended in intervals of
    ///          play (not a load's), their mean / percentiles / max and how many were over the step.
    /// </summary>
    static class PlayBudget
    {
        public static readonly bool On = Environment.GetEnvironmentVariable("HPE_BUDGET") == "1";
        const double PauseLimitMs = 2, FirstLimitMs = 1, SumEvery = 5;

        // ---- a thread's own storage traffic
        [ThreadStatic] static Microsoft.Win32.SafeHandles.SafeFileHandle t_io;
        [ThreadStatic] static bool t_ioTried;
        public static (long Read, long Write) ThreadIo()
        {
            if (!OperatingSystem.IsLinux()) return (0, 0);
            if (!t_ioTried)
            {
                t_ioTried = true;
                try { t_io = File.OpenHandle("/proc/thread-self/io", FileMode.Open, FileAccess.Read, FileShare.ReadWrite); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { t_io = null; }
            }
            if (t_io is null) return (0, 0);
            Span<byte> b = stackalloc byte[512];
            int n;
            try { n = RandomAccess.Read(t_io, b, 0); } catch (IOException) { return (0, 0); }
            return (Field(b[..n], "\nread_bytes: "u8), Field(b[..n], "\nwrite_bytes: "u8));
        }
        static long Field(ReadOnlySpan<byte> text, ReadOnlySpan<byte> key)
        {
            int i = text.IndexOf(key);
            if (i < 0) return 0;
            long v = 0;
            for (i += key.Length; i < text.Length && text[i] >= '0' && text[i] <= '9'; i++) v = v * 10 + (text[i] - '0');
            return v;
        }

        // ---- a thread's own scheduling (Linux): ns on a processor, ns runnable without one, page faults so far
        public readonly record struct Sched(long CpuNs, long WaitNs, long Faults);
        [ThreadStatic] static Microsoft.Win32.SafeHandles.SafeFileHandle t_sched, t_stat;
        [ThreadStatic] static bool t_schedTried;
        public static Sched ThreadSched()
        {
            if (!OperatingSystem.IsLinux()) return default;
            if (!t_schedTried)
            {
                t_schedTried = true;
                try
                {
                    t_sched = File.OpenHandle("/proc/thread-self/schedstat", FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                    t_stat = File.OpenHandle("/proc/thread-self/stat", FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { t_sched = null; }
            }
            if (t_sched is null || t_stat is null) return default;
            Span<byte> b = stackalloc byte[512];
            try
            {
                int n = RandomAccess.Read(t_sched, b, 0), i = 0;
                long cpu = Number(b[..n], ref i), wait = Number(b[..n], ref i);
                n = RandomAccess.Read(t_stat, b, 0);
                // "pid (name) state ppid pgrp session tty tpgid flags minflt cminflt majflt": the name may hold spaces
                i = b[..n].LastIndexOf((byte)')') + 1;
                long minflt = 0, majflt = 0;
                for (int f = 3; f <= 12 && i < n; f++) { long v = Number(b[..n], ref i); if (f == 10) minflt = v; else if (f == 12) majflt = v; }
                return new Sched(cpu, wait, minflt + majflt);
            }
            catch (IOException) { return default; }
        }
        // the next space-separated field as a number (0 for a field that is not one)
        static long Number(ReadOnlySpan<byte> text, ref int i)
        {
            while (i < text.Length && text[i] == ' ') i++;
            long v = 0; bool neg = i < text.Length && text[i] == '-'; if (neg) i++;
            for (; i < text.Length && text[i] != ' ' && text[i] != '\n'; i++) v = text[i] >= '0' && text[i] <= '9' ? v * 10 + (text[i] - '0') : 0;
            return neg ? -v : v;
        }

        // ---- the Core thread's part of the interval, added at each tick's end and taken by the next presented frame
        static readonly object Gate = new();
        static long cRead, cWrite, cAlloc; static int cTicks, cAllocTicks, cSlowTicks; static int cNew, cJit; static double cNewMs, cJitMs, cTickMs, cTickCpu, cTickRun; static long cFaults; static string cText = ""; static int cInv; static double cInvMs; static string cInvName;
        [ThreadStatic] static long t_r0, t_w0, t_a0, t_t0; [ThreadStatic] static Sched t_s0;
        public static void CoreBegin()
        {
            if (!On) return;
            JitLog.Core();
            (t_r0, t_w0) = ThreadIo(); t_a0 = GC.GetAllocatedBytesForCurrentThread(); t_s0 = ThreadSched(); t_t0 = Stopwatch.GetTimestamp();
            t_inv = 0; t_invMs = t_invMax = 0; t_invName = null;
            Volatile.Write(ref s_coreSince, t_t0);
        }
        // The Core thread's requests to the window thread during the tick (MainThread.Invoke: the Core thread waits for each).
        [ThreadStatic] static int t_inv; [ThreadStatic] static double t_invMs, t_invMax; [ThreadStatic] static string t_invName;
        public static void CoreInvoked(double ms, string name) { t_inv++; t_invMs += ms; if (ms >= t_invMax) { t_invMax = ms; t_invName = name; } }
        static long s_coreSince;   // the start of the Core tick in progress, 0 between ticks (read by the window thread: `busy=`)
        // after the tick, before the thread's UESlow list is taken or cleared
        // A LEVEL'S ENTRY (DECISIONS 2026-12-25 "A level's entry"). From LevelLoaded (the tick that loaded a level was taken;
        // the start of the run) to the first frame of that level's world, what the Core thread makes is made by the level's
        // own first ticks with its loading picture still shown: kept apart from the intervals' counters (a frame of the
        // loading picture presented in between takes those) and printed by that first frame's "[Entry]" line.
        static bool eOn = true; static int eNew, eTicks; static double eNewMs, eTickMs; static string eText = "";
        public static void LevelLoaded() { if (On) lock (Gate) { eOn = true; eNew = eTicks = 0; eNewMs = eTickMs = 0; eText = ""; } }

        // THE CLASS RULES' COUNTERS (DECISIONS 2026-12-25 "Missed refreshes outside rules 1-3"), per map in "[BudgetSum]", loads
        // apart, whether or not a refresh was missed: slowticks - Core ticks longer than one logic step (StepMs, set by the
        // window loop; 0: not counted - HP3 ticks back to back); slowdraws - frames whose draw plus the window thread's other
        // work took DrawShare of the period or more; sched - frames whose thread was runnable without a processor for
        // SchedRunMs or more or started SchedLateMs or more after its due time.
        public static double StepMs;
        public const double DrawShare = 0.75, SchedRunMs = 1, SchedLateMs = 2;
        static int sumSlowTicks, sumSlowDraws, sumSched;
        static readonly System.Collections.Generic.List<float> s_gpu = new();

        public static void CoreEnd()
        {
            if (!On) return;
            var (r, w) = ThreadIo();
            UESlow.FirstTime(out int items, out double itemsMs, out int jit, out double jitMs, out string text);
            double ms = Stopwatch.GetElapsedTime(t_t0).TotalMilliseconds;
            Volatile.Write(ref s_coreSince, 0);
            Sched sc = ThreadSched();
            lock (Gate)
            {
                cFaults += sc.Faults - t_s0.Faults;
                if (ms >= cTickMs) { cTickCpu = (sc.CpuNs - t_s0.CpuNs) / 1e6; cTickRun = (sc.WaitNs - t_s0.WaitNs) / 1e6; cInv = t_inv; cInvMs = t_invMs; cInvName = t_invName; }
                s_invoked.Add((float)t_invMs);
                long ta = GC.GetAllocatedBytesForCurrentThread() - t_a0;
                cRead += r - t_r0; cWrite += w - t_w0; cAlloc += ta; cTicks++; if (ta > 0) cAllocTicks++; if (StepMs > 0 && ms > StepMs) cSlowTicks++;
                cNew += items; cNewMs += itemsMs; cJit += jit; cJitMs += jitMs; cTickMs = Math.Max(cTickMs, ms);
                if (text.Length > 0) cText += " core:" + text;
                if (eOn) { eNew += items; eNewMs += itemsMs; eTicks++; eTickMs = Math.Max(eTickMs, ms); if (text.Length > 0) eText += " core:" + text; }
                if (cPend.Count < 100_000) cPend.Add((float)ms);
                if (s_ticks.Count < 2_000_000) { s_ticks.Add((float)ms); if (sc.CpuNs != 0) s_asleep.Add((float)Math.Max(0, ms - (sc.CpuNs - t_s0.CpuNs) / 1e6 - (sc.WaitNs - t_s0.WaitNs) / 1e6)); }
            }
        }

        // Rule 4: the Core ticks that ended since the last presented frame (under Gate), and the ticks of the map visit's
        // intervals of play with the step they are judged against (window thread)
        static readonly System.Collections.Generic.List<float> cPend = new(), wPend = new(), mapTicks = new();
        static double mapStep; static string mapOf;
        static void TickLine(string game)
        {
            if (mapOf is not null && mapTicks.Count > 0)
            {
                float[] t = mapTicks.ToArray(); Array.Sort(t);
                float P(double q) => t[Math.Min(t.Length - 1, (int)(q * t.Length))];
                double sum = 0; int over = 0; foreach (float x in t) { sum += x; if (x > mapStep) over++; }
                Console.WriteLine(FormattableString.Invariant($"[BudgetTick] {game} map={mapOf} step={mapStep:F2} ticks={t.Length} mean={sum / t.Length:F2} p50={P(0.5):F2} p90={P(0.9):F2} p99={P(0.99):F2} max={t[^1]:F1} over={over}"));
            }
            mapTicks.Clear();
        }
        // every Core tick's time, for the p50 / p99 of the run ("[BudgetRun]" at the end)
        static readonly System.Collections.Generic.List<float> s_ticks = new();
        // ... and the part of it the thread was neither on a processor nor waiting for one (Linux): asleep in a lock, the
        // collector's suspension or a request to the window thread
        static readonly System.Collections.Generic.List<float> s_asleep = new();
        // ... and the part of it spent waiting for the window thread to serve its requests (CoreInvoked)
        static readonly System.Collections.Generic.List<float> s_invoked = new();
        // every posted tick (window thread): ms from its grid time to its start, the part of it after the previous tick's end
        // (the window thread's hand-off: taking the result, switching the drawn pair, a frame's draw it waited behind), and
        // the two steps of the hand-off
        static readonly System.Collections.Generic.List<float> s_late = new(), s_handoff = new(), s_take = new(), s_switch = new();
        // every frame of play (window thread): its draw, its start after its due time, and the thread's page faults over play
        static readonly System.Collections.Generic.List<float> s_draw = new(), s_frameLate = new(); static long s_playFaults, s_playFrames;
        public static void Posted(double lateMs, double handoffMs, double takeMs, double switchMs)
        {
            if (!On || s_late.Count >= 2_000_000) return;
            s_late.Add((float)lateMs); s_handoff.Add((float)handoffMs); s_take.Add((float)takeMs); s_switch.Add((float)switchMs);
        }
        static string Pcts(string name, System.Collections.Generic.List<float> list)
        {
            float[] t = list.ToArray(); Array.Sort(t);
            float P(double q) => t.Length == 0 ? 0 : t[Math.Min(t.Length - 1, (int)(q * t.Length))];
            return FormattableString.Invariant($" {name}-p50={P(0.5):F2} {name}-p90={P(0.9):F2} {name}-p99={P(0.99):F2}");
        }
        static long s_jit0 = -1; static double s_jitMs0, s_first;

        // ---- the window thread
        static int wNew; static double wNewMs; static string wText = "";
        static bool starved;
        static int stale;
        // the frontend's own first-time work on the window thread (a pipeline, a sound decoded)
        public static void WindowFirst(string what, int n, double ms, string name = null)
        {
            if (!On || n <= 0) return;
            wNew += n; wNewMs += ms; wText += FormattableString.Invariant($" window: {what} {n}/{ms:F1}ms") + (name is null ? "" : " (" + name + ")");
        }
        // a refresh that got no frame because the logic had none new
        public static void Starved() { if (On) starved = true; }
        // a frame presented that shows what the previous one did
        public static void Stale() { if (On) { stale++; starved = true; } }
        // RULE 2 (DECISIONS 2026-12-23 "A frame never waits for a tick"), per display frame before Presented.
        // Waited: a frame that was due was not drawn because the tick it shows was still running (must be 0).
        // Shown: underMs - the frame's game time is that far past the newest finished tick (an underrun: the tick came later
        // than the presentation delay allows; the frame holds the newest state), 0 if not; animErrMs - the step of the shown
        // game time against the step of the display time since the previous frame (under 0: no previous frame of the scene);
        // delayMs - the presentation delay in force.
        static int waited, sumWaited, sumUnder, runWaited, runUnder; static double under, animErr = -1, sumUnderMs;
        static readonly System.Collections.Generic.List<float> s_under = new(), s_animErr = new(), s_delay = new();
        public static void Waited() { if (On) waited++; }
        public static void Shown(double underMs, double animErrMs, double delayMs)
        {
            if (!On) return;
            under = underMs; animErr = animErrMs; shownDelay = delayMs;
        }
        static double shownDelay = -1;

        static long lastEnd, lastRead, lastWrite, lastAlloc, lastProc; static Sched lastSched; static TimeSpan lastPause; static int lastG0, lastG1, lastG2;
        static double carry;
        static string sumMap; static double sumPlay, sumLoad; static int sumFrames, sumMissed, sumLines, sumG0, sumG1, sumG2; static long sumCoreAlloc, sumWinAlloc, sumProcAlloc; static int sumTicks, sumAllocTicks, sumAllocFrames;
        // Rule 1 (DECISIONS 2026-12-23): the process allocates nothing in steady play. The run's totals outside loads.
        static long runCoreAlloc, runWinAlloc, runProcAlloc; static int runTicks, runAllocTicks, runFrames, runAllocFrames; static double runPlay; static double sumPause, sumPauseMax;
        static int sumFirst, sumJit; static double sumFirstMs, sumJitMs;

        /// <summary>The window thread, after each presented frame. load: the interval belongs to a level load (not play).
        /// acquireMs: the present's wait for the swapchain (0 where there is none). drawMs: this frame on the window thread, from
        /// its start to here (build, draw, submit, acquire). frontMs: the window thread's other work since the last frame (taking
        /// a tick's result, serving the Core thread). lateMs: how long after its due time the frame started.</summary>
        // entry (DECISIONS 2026-12-25 "A level's entry"): 1 the first frame of a level's world, whose interval holds the
        // level's first tick and the scene's build: a "[Entry]" line says what the two threads made in it, still behind the
        // loading picture; 2 a later frame of the excused load frames: the level is on the screen, so rule 3 counts what it
        // makes ("[First]") though the other rules do not judge the interval yet.
        public static void Presented(string game, string map, int tick, double periodMs, bool load, double acquireMs = 0, double drawMs = 0, double frontMs = 0, double lateMs = 0, int entry = 0, double gpuMs = -1)
        {
            if (!On) return;
            JitLog.Presented(load, tick, map);
            long end = Stopwatch.GetTimestamp();
            var (r, w) = ThreadIo();
            Sched sc = ThreadSched();
            long alloc = GC.GetAllocatedBytesForCurrentThread(), proc = GC.GetTotalAllocatedBytes(false);
            TimeSpan pause = GC.GetTotalPauseDuration(); int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1), g2 = GC.CollectionCount(2);
            UESlow.FirstTime(out int items, out double itemsMs, out int jit, out double jitMs, out string text);
            UESlow.Clear();
            long cr, cw, ca, cf; int cn, cj, ci, ctk, cat, cst; double cnMs, cjMs, cTick, cCpu, cRun, ciMs; string ct, ciName;
            long since = Volatile.Read(ref s_coreSince); double busyMs = since != 0 ? Stopwatch.GetElapsedTime(since).TotalMilliseconds : 0;
            lock (Gate) { ctk = cTicks; cat = cAllocTicks; cst = cSlowTicks; cTicks = cAllocTicks = cSlowTicks = 0; cr = cRead; cw = cWrite; ca = cAlloc; cf = cFaults; cn = cNew; cj = cJit; cnMs = cNewMs; cjMs = cJitMs; cTick = cTickMs; cCpu = cTickCpu; cRun = cTickRun; ct = cText; ci = cInv; ciMs = cInvMs; ciName = cInvName; cInv = 0; cInvMs = 0; cInvName = null; cRead = cWrite = cAlloc = cFaults = 0; cNew = cJit = 0; cNewMs = cJitMs = cTickMs = cTickCpu = cTickRun = 0; cText = ""; wPend.Clear(); wPend.AddRange(cPend); cPend.Clear(); }
            items += wNew; itemsMs += wNewMs; text = (text.Length > 0 ? " window:" + text : "") + wText;
            bool st = starved; int stl = stale, wtd = waited; double und = under, aerr = animErr, dly = shownDelay;
            wNew = 0; wNewMs = 0; wText = ""; starved = false; stale = 0; waited = 0; under = 0; animErr = -1; shownDelay = -1;
            if (lastEnd == 0)
            {
                var cfg = new System.Text.StringBuilder();
                foreach (var kv in GC.GetConfigurationVariables()) cfg.Append(' ').Append(kv.Key).Append('=').Append(kv.Value);
                // the whole process's compiled methods from here on (every thread: tier-up runs on the runtime's own)
                s_jit0 = System.Runtime.JitInfo.GetCompiledMethodCount(false); s_jitMs0 = System.Runtime.JitInfo.GetCompilationTime(false).TotalMilliseconds;
                s_first = (DateTime.Now - Process.GetCurrentProcess().StartTime).TotalSeconds;
                Console.WriteLine(FormattableString.Invariant($"[Budget] {game} first frame {s_first:F2} s after the process started; compiled until then: {s_jit0} methods, {s_jitMs0:F0} ms; DOTNET_TieredCompilation={Environment.GetEnvironmentVariable("DOTNET_TieredCompilation") ?? "unset"} DOTNET_TieredPGO={Environment.GetEnvironmentVariable("DOTNET_TieredPGO") ?? "unset"} DOTNET_ReadyToRun={Environment.GetEnvironmentVariable("DOTNET_ReadyToRun") ?? "unset"}"));
                Console.WriteLine($"[Budget] {game} runtime: server GC {System.Runtime.GCSettings.IsServerGC}, latency {System.Runtime.GCSettings.LatencyMode}, processors {Environment.ProcessorCount};{cfg}");
            }
            if (entry == 1 && lastEnd == 0)   // the run's first frame is the level's first (HP3): no interval before it
                lock (Gate)
                {
                    Console.WriteLine(FormattableString.Invariant($"[Entry] {game} map={map} tick={tick} gap=0.0 ticks={eTicks} coretick={eTickMs:F1} core={eNew}/{eNewMs:F2} window={items}/{itemsMs:F2} |{text}{eText}"));
                    eOn = false;
                }
            if (lastEnd != 0 && periodMs > 0)
            {
                if (map != sumMap) { Sum(game); sumMap = map; carry = 0; }
                if (map != mapOf) { TickLine(game); mapOf = map; }
                if (!load) { mapStep = periodMs; mapTicks.AddRange(wPend); }
                double gap = (end - lastEnd) * 1000.0 / Stopwatch.Frequency, pauseMs = (pause - lastPause).TotalMilliseconds;
                long wr = r - lastRead, ww = w - lastWrite;
                int missed = stl;
                if (load) { carry = 0; sumLoad += gap / 1000; }
                else
                {
                    carry = Math.Max(-0.5, carry + gap / periodMs - 1);
                    if (carry >= 0.5) { int m = (int)Math.Round(carry); missed += m; carry -= m; }
                    if (s_draw.Count < 2_000_000) { s_draw.Add((float)drawMs); s_frameLate.Add((float)lateMs); if (aerr >= 0) s_animErr.Add((float)aerr); if (und > 0) s_under.Add((float)und); if (dly >= 0) s_delay.Add((float)dly); }
                    sumWaited += wtd; runWaited += wtd; if (und > 0) { sumUnder++; runUnder++; sumUnderMs += und; }
                    s_playFaults += sc.Faults - lastSched.Faults; s_playFrames++;
                    sumPlay += gap / 1000; sumFrames++; sumMissed += missed; sumCoreAlloc += ca; sumWinAlloc += alloc - lastAlloc; sumProcAlloc += proc - lastProc; sumTicks += ctk; sumAllocTicks += cat; if (alloc > lastAlloc) sumAllocFrames++;
                    sumSlowTicks += cst; if (drawMs + frontMs >= DrawShare * periodMs) sumSlowDraws++; if ((sc.WaitNs - lastSched.WaitNs) / 1e6 >= SchedRunMs || lateMs >= SchedLateMs) sumSched++;
                    if (gpuMs >= 0 && s_gpu.Count < 2_000_000) s_gpu.Add((float)gpuMs);
                    sumG0 += g0 - lastG0; sumG1 += g1 - lastG1; sumG2 += g2 - lastG2; sumPause += pauseMs; sumPauseMax = Math.Max(sumPauseMax, pauseMs);
                }
                double firstMs = itemsMs + jitMs + cnMs + cjMs;
                if (entry == 1)
                    lock (Gate)
                    {
                        Console.WriteLine(FormattableString.Invariant($"[Entry] {game} map={map} tick={tick} gap={gap:F1} ticks={eTicks} coretick={eTickMs:F1} core={eNew}/{eNewMs:F2} window={items}/{itemsMs:F2} |{text}{eText}"));
                        eOn = false;
                    }
                if ((!load || entry == 2) && items + cn + jit + cj > 0)
                {
                    sumFirst += items + cn; sumFirstMs += itemsMs + cnMs; sumJit += jit + cj; sumJitMs += jitMs + cjMs;
                    Console.WriteLine(FormattableString.Invariant($"[First] {game} map={map} tick={tick} items={items + cn}/{itemsMs + cnMs:F2} jit={jit + cj}/{jitMs + cjMs:F2} |{text}{ct}"));
                }
                bool disk = wr + ww + cr + cw > 0, gc = pauseMs > PauseLimitMs, first = firstMs >= FirstLimitMs;
                if (missed > 0 || disk || gc || first || !load && (wtd > 0 || und > 0))
                {
                    sumLines++;
                    if (gc)
                    {
                        // the last collection of the interval: what it was and how much it had to copy
                        var gi = GC.GetGCMemoryInfo(GCKind.Any); var gens = gi.GenerationInfo;
                        text = FormattableString.Invariant($" lastgc=gen{gi.Generation}{(gi.Concurrent ? "bg" : "")}{(gi.Compacted ? "c" : "")} promotedMB={gi.PromotedBytes / 1048576.0:F1} gen0MB={(gens.Length > 0 ? gens[0].SizeBeforeBytes : 0) / 1048576.0:F0} gen1MB={(gens.Length > 1 ? gens[1].SizeBeforeBytes : 0) / 1048576.0:F0} heapMB={gi.HeapSizeBytes / 1048576.0:F0}") + text;
                    }
                    Console.WriteLine(FormattableString.Invariant($"[Budget] {game} map={map} tick={tick} gap={gap:F1} missed={missed} load={(load ? 1 : 0)} gcpause={pauseMs:F1} gc={g0 - lastG0}/{g1 - lastG1}/{g2 - lastG2} wr={wr / 1024.0:F0} ww={ww / 1024.0:F0} cr={cr / 1024.0:F0} cw={cw / 1024.0:F0} wnew={items}/{itemsMs:F1} cnew={cn}/{cnMs:F1} wjit={jit}/{jitMs:F1} cjit={cj}/{cjMs:F1} starved={(st ? 1 : 0)} waited={wtd} under={und:F1} aerr={Math.Max(0, aerr):F2} acq={acquireMs:F1} coretick={cTick:F1} busy={busyMs:F1} draw={drawMs:F1} gpu={Math.Max(0, gpuMs):F1} front={frontMs:F1} late={lateMs:F1} wcpu={(sc.CpuNs - lastSched.CpuNs) / 1e6:F1} wrun={(sc.WaitNs - lastSched.WaitNs) / 1e6:F1} wflt={sc.Faults - lastSched.Faults} ccpu={cCpu:F1} crun={cRun:F1} cflt={cf} cinv={ci}/{ciMs:F1}{(ci > 0 ? ":" + ciName : "")} |{text}{ct}"));
                }
                if (sumPlay + sumLoad >= SumEvery) Sum(game);
            }
            lastEnd = end; lastRead = r; lastWrite = w; lastAlloc = alloc; lastProc = proc; lastSched = sc; lastPause = pause; lastG0 = g0; lastG1 = g1; lastG2 = g2;
        }
        // the play time and the frames the lines since the last one are counted against (also at a map change and at the end)
        static void Sum(string game)
        {
            if (sumMap is not null && sumPlay + sumLoad > 0)
                Console.WriteLine(FormattableString.Invariant($"[BudgetSum] {game} map={sumMap} play={sumPlay:F3} load={sumLoad:F3} frames={sumFrames} missed={sumMissed} lines={sumLines} gc={sumG0}/{sumG1}/{sumG2} gcpause={sumPause:F1} gcpausemax={sumPauseMax:F1} corealloc={sumCoreAlloc / 1024.0:F0} winalloc={sumWinAlloc / 1024.0:F0} procalloc={sumProcAlloc / 1024.0:F0} allocticks={sumAllocTicks}/{sumTicks} allocframes={sumAllocFrames}/{sumFrames} waited={sumWaited} underruns={sumUnder} underms={sumUnderMs:F1} first={sumFirst}/{sumFirstMs:F1} jit={sumJit}/{sumJitMs:F1} slowticks={(StepMs > 0 ? sumSlowTicks : -1)} slowdraws={sumSlowDraws} sched={sumSched}"));
            runCoreAlloc += sumCoreAlloc; runWinAlloc += sumWinAlloc; runProcAlloc += sumProcAlloc; runTicks += sumTicks; runAllocTicks += sumAllocTicks; runFrames += sumFrames; runAllocFrames += sumAllocFrames; runPlay += sumPlay;
            sumPlay = sumLoad = sumPause = sumPauseMax = 0; sumFrames = sumMissed = sumLines = sumG0 = sumG1 = sumG2 = 0; sumCoreAlloc = sumWinAlloc = sumProcAlloc = 0; sumTicks = sumAllocTicks = sumAllocFrames = 0; sumUnderMs = 0; sumWaited = sumUnder = 0; sumFirst = sumJit = 0; sumFirstMs = sumJitMs = 0; sumSlowTicks = sumSlowDraws = sumSched = 0;
        }
        public static void Close(string game)
        {
            if (!On) return;
            JitLog.Close();
            Sum(game); TickLine(game);
            // procalloc is approximate (the runtime counts a thread's bytes when its allocation buffer is handed back), so
            // `other` (the process's other threads: audio, read-ahead, pool workers) is a remainder, not a per-thread count.
            // The number of allocations is not available in-process: bytes, and how many ticks / frames allocated at all.
            double sec = Math.Max(runPlay, 1e-9);
            Console.WriteLine(FormattableString.Invariant($"[BudgetAlloc] {game} play={runPlay:F1} core={runCoreAlloc / 1024.0:F0}kB {runCoreAlloc / 1048576.0 / sec:F2}MB/s ticks={runAllocTicks}/{runTicks} window={runWinAlloc / 1024.0:F0}kB {runWinAlloc / 1048576.0 / sec:F2}MB/s frames={runAllocFrames}/{runFrames} process={runProcAlloc / 1024.0:F0}kB {runProcAlloc / 1048576.0 / sec:F2}MB/s other={(runProcAlloc - runCoreAlloc - runWinAlloc) / 1048576.0 / sec:F2}MB/s rule1={(runAllocTicks + runAllocFrames == 0 && runProcAlloc - runCoreAlloc - runWinAlloc <= 0 ? "kept" : "BROKEN")}"));
            float[] t; System.Collections.Generic.List<float> asleep, invoked; lock (Gate) { t = s_ticks.ToArray(); asleep = new(s_asleep); invoked = new(s_invoked); }
            Array.Sort(t);
            float P(double q) => t.Length == 0 ? 0 : t[Math.Min(t.Length - 1, (int)(q * t.Length))];
            Console.WriteLine(FormattableString.Invariant($"[BudgetRun] {game} ticks={t.Length} tick-p50={P(0.5):F2} tick-p90={P(0.9):F2} tick-p99={P(0.99):F2} first-frame={s_first:F2} jit-after-first-frame={System.Runtime.JitInfo.GetCompiledMethodCount(false) - s_jit0}/{System.Runtime.JitInfo.GetCompilationTime(false).TotalMilliseconds - s_jitMs0:F0}ms jit-before={s_jit0}/{s_jitMs0:F0}ms{Pcts("tick-asleep", asleep)}{Pcts("tick-invoke", invoked)}{Pcts("draw", s_draw)}{(s_gpu.Count > 0 ? Pcts("gpu", s_gpu) : "")}{Pcts("frame-late", s_frameLate)} wflt-per-frame={s_playFaults / (double)Math.Max(1, s_playFrames):F1}{(s_late.Count > 0 ? Pcts("post-late", s_late) + Pcts("handoff", s_handoff) + Pcts("take", s_take) + Pcts("switch", s_switch) : "")} frames-waited={runWaited} underruns={runUnder}{Pcts("underrun", s_under)} anim-frames={s_animErr.Count}{Pcts("anim-err", s_animErr)}{Pcts("delay", s_delay)}"));
        }
    }
}
