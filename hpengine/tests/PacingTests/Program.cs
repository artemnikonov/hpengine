// FramePacing (author decisions): the Core tick runs at 60 Hz; every frame is a display frame between two finished ticks, at
// the display's rate whatever it is (2026-12-23 "A frame never waits for a tick").
// Code 0 — all green; 1 — FAILs (each named by a line).
using HP1.UEScript;
using HPEngine;

static class Program
{
    static int _pass, _fail;
    static void Check(string name, bool ok, string detail = "")
    {
        if (ok) _pass++;
        else { _fail++; Console.WriteLine($"FAIL {name}{(detail.Length > 0 ? ": " + detail : "")}"); }
    }

    // ── RULE 2: A FRAME NEVER WAITS FOR A TICK (DECISIONS 2026-12-23) ──
    // The window loop's pacing (HPEngineProgram.Run, the Core thread's branch) over a virtual clock: ticks of a given cost on
    // the Core thread, the loop's wakes late by a given time, a VSYNC display (VsyncModel). legacy: the loop as it was (the
    // state taken when the next tick is posted, the frame's time = the wall clock, a frame per tick at equal rates).
    sealed class Run
    {
        public int Frames, Ticks, Waited, Under, Stale; public double UnderMax, Delay;
        public List<double> Anim = new(), First = new(), Full = new();
        public double AnimP(double q) { var a = Anim.OrderBy(x => x).ToArray(); return a.Length == 0 ? 0 : a[Math.Min(a.Length - 1, (int)(q * a.Length))]; }
        public double Mean(List<double> l) => l.Count == 0 ? 0 : l.Average();
    }
    static Run Sim(double displayHz, double askedHz, Func<int, double> tickCost, Func<int, double> wakeLate, double seconds = 30, double logicHz = 60,
        bool legacy = false, double take = 0.0008, double draw = 0.003, double settle = 6)
    {
        var res = new Run();
        var pacer = new FramePacer(logicHz, askedHz, everyRate: !legacy); var shown = new Shown(pacer.LogicStep); var vs = new VsyncModel(displayHz);
        var clock = new PresentClock { Asked = askedHz };
        double t = 0, coreEnd = -1, jobGrid = double.NaN, readyAt = double.NaN, lastGame = double.NaN, lastShownAt = 0, legacyPrev = double.NaN;
        bool jobPending = false; int k = 0, iter = 0, newest = -1, firstSeen = -1, fullSeen = -1; float lastAlpha = -1; int lastNewest = -2;
        var posted = new List<double>();
        while (t < seconds)
        {
            double now = t; bool coreIdle = t >= coreEnd, ticked = false;
            if (coreIdle)
            {
                bool postDue = pacer.LogicDue(now), post = postDue;
                if (jobPending)
                {
                    if (double.IsNaN(readyAt)) { readyAt = now; shown.Ready(now); }
                    if (postDue || !legacy && pacer.Interpolates && shown.TakeNow(now, pacer.NextFrameTime(now), pacer.RenderDue(now)))
                    {
                        jobPending = false; readyAt = double.NaN; shown.Took(jobGrid, cut: false); newest = k - 1; t += take;
                    }
                }
                if (post && !pacer.Interpolates && k > 0 && coreEnd > pacer.LastTick + pacer.LogicStep && now >= settle) res.Waited++;
                if (post) { pacer.LogicDone(now); jobGrid = pacer.LastTick; if (!legacy) shown.Posted(now, jobGrid); coreEnd = t + tickCost(k); posted.Add(now); k++; jobPending = true; ticked = true; res.Ticks++; }
            }
            if (pacer.DrawNow(now, ticked))
            {
                double frameAt = pacer.FrameTime(now), game, late = 0; float alpha;
                if (legacy) { alpha = pacer.Alpha(now); game = pacer.Interpolates ? pacer.LastTick - (1 - alpha) * pacer.LogicStep : now; if (alpha >= 1 && pacer.Interpolates) game = pacer.LastTick; }
                else { shown.Delay.Step(); alpha = shown.Alpha(frameAt, out game, out late); if (late > Shown.Late) shown.Underrun(late); }
                t += draw;
                double w = vs.Present(t); clock.Acquired(t, t + w); t += w;
                double shownAt = vs.LastShown;
                if (now >= settle && newest >= 1)
                {
                    res.Frames++;
                    if (late > Shown.Late) { res.Under++; res.UnderMax = Math.Max(res.UnderMax, late); }
                    if (!double.IsNaN(lastGame)) res.Anim.Add(Math.Abs((game - lastGame) - (shownAt - lastShownAt)));
                    if (alpha >= 1 && lastAlpha >= 1 && newest == lastNewest) res.Stale++;
                    // input: the tick `newest` sampled its input when it was posted
                    if (alpha > 0 && newest > firstSeen) { firstSeen = newest; res.First.Add(shownAt - posted[newest]); }
                    // ... shown fully: the frame's game time is at the tick's or past it
                    int full = alpha >= 1 ? newest : newest - 1;
                    if (full > fullSeen) { fullSeen = full; res.Full.Add(shownAt - posted[full]); }
                }
                lastGame = game; lastShownAt = shownAt; lastAlpha = alpha; lastNewest = newest;
                bool held = clock.TakeFull();
                pacer.RenderDone(now, held);
                if (held && !legacy && pacer.Interpolates) shown.Skipped(pacer.RenderStep);
            }
            bool busy = t < coreEnd;
            double wait = pacer.SleepUntil(t, logic: !busy);
            if (jobPending && !busy && !legacy && pacer.Interpolates) wait = Math.Min(wait, shown.TakeIn(t));
            if (busy) wait = Math.Min(wait, coreEnd - t);   // the tick's end wakes the loop
            else if (jobPending && double.IsNaN(readyAt)) wait = 0;   // ... also when it came during the frame's draw (the event stays set)
            t += Math.Max(0, wait) + wakeLate(iter++);
        }
        res.Delay = shown.Delay.Value;
        return res;
    }

    static void Rule2()
    {
        double step = 1 / 60.0;
        // ---- PresentDelay: follows a high quantile of the needs, by small steps
        var pd = new PresentDelay(100, 0.95, 0.001) { Min = 0.010, Max = 0.030, Value = 0.030 };
        Check("delay: no target before 8 needs", double.IsNaN(pd.Target) && pd.Step() == 0.030);
        for (int i = 0; i < 100; i++) pd.Need(i == 50 ? 0.050 : 0.012 + (i % 5) * 0.001);
        Check("delay: the target is the quantile plus the margin, inside its bounds", Math.Abs(pd.Target - 0.017) < 1e-9, $"{pd.Target}");
        double before = pd.Value; pd.Step();
        Check("delay: moves down by Down a frame", Math.Abs(before - pd.Value - PresentDelay.LagDown) < 1e-12);
        for (int i = 0; i < 1000; i++) pd.Step();
        Check("delay: settles on the target", Math.Abs(pd.Value - 0.017) < PresentDelay.LagDown, $"{pd.Value}");
        for (int i = 0; i < 100; i++) pd.Need(0.024);
        before = pd.Value; pd.Step();
        Check("delay: moves up by Up a frame", Math.Abs(pd.Value - before - PresentDelay.LagUp) < 1e-12);
        Check("shown: HP1/HP2's delay moves by 0.2 ms a frame both ways", new Shown(step).Delay is { Up: 0.0002, Down: 0.0002 });
        var dead = new PresentDelay(16, 0.99, 0, deadband: 0.0005) { Value = 0.0203 };
        for (int i = 0; i < 16; i++) dead.Need(0.020);
        dead.Step();
        Check("delay: a target inside the deadband below does not move it", dead.Value == 0.0203);

        // ---- Shown: the game time a frame shows
        var sh = new Shown(step);
        Check("shown: the delay starts at two steps and is bounded by step + MinBudget .. 2 steps", sh.Delay.Value == 2 * step && sh.Delay.Min == step + Shown.MinBudget && sh.Delay.Max == 2 * step);
        Check("shown: nothing taken yet - the first state is wanted at once, alpha 1", sh.TakeDue(0) && sh.Alpha(5, out _, out double l0) == 1f && l0 == 0);
        sh.Took(1.0, cut: false);
        Check("shown: one state - alpha 1", sh.Alpha(1.0 + 2 * step, out double g1, out _) == 1f && g1 == 1.0);
        sh.Took(1.0 + step, cut: false);
        float am = sh.Alpha(1.0 + 2.5 * step, out double gm, out double lm);
        Check("shown: a frame shows the game time one delay back, between the two states", Math.Abs(am - 0.5f) < 1e-5f && Math.Abs(gm - (1.0 + 0.5 * step)) < 1e-12 && lm == 0, $"{am} {gm}");
        Check("shown: the next state is wanted when the shown time reaches the newer one", !sh.TakeDue(1.0 + 3 * step - 1e-6) && sh.TakeDue(1.0 + 3 * step + 1e-9)
            && Math.Abs(sh.TakeIn(1.0 + 2 * step) - step) < 1e-12);
        Check("shown: the state is taken at the clock's time, or for the frame that needs it - never ahead of a late frame still due before it",
            sh.TakeNow(1.0 + 3 * step, 1.0 + 3 * step + 0.004, false) && sh.TakeNow(1.0 + 3 * step - 0.002, 1.0 + 3 * step + 0.001, true)
            && !sh.TakeNow(1.0 + 3 * step - 0.002, 1.0 + 3 * step + 0.001, false) && !sh.TakeNow(1.0 + 3 * step + 0.003, 1.0 + 3 * step - 0.001, true));
        float au = sh.Alpha(1.0 + 3 * step + 0.004, out double gu, out double lu);
        Check("shown: an underrun holds the newest state and says how late", au == 1f && gu == 1.0 + step && Math.Abs(lu - 0.004) < 1e-12, $"{au} {gu} {lu}");
        sh.Took(9.0, cut: true);
        Check("shown: a cut is never interpolated across", sh.Alpha(9.0 + step, out double gc, out _) == 1f && gc == 9.0 && sh.Alpha(9.0 - 5 * step, out _, out _) == 1f);
        sh.Took(9.0 + step, cut: false);
        Check("shown: the tick after a cut is interpolated again", sh.Alpha(9.0 + 2.25 * step, out _, out _) is > 0.2f and < 0.3f);
        double d0 = sh.Delay.Value; sh.Skipped(1 / 90.0);
        Check("shown: a left-out frame step is taken into the delay, up to its bound (the shown time does not jump)", sh.Delay.Value == 2 * step);
        var sk = new Shown(step); sk.Delay.Value = 2 * step + 0.004; sk.Skipped(1 / 90.0);
        Check("shown: a left-out frame step never lowers a delay an underrun raised over two steps", sk.Delay.Value == 2 * step + 0.004);
        var su = new Shown(step); su.Delay.Value = step + 0.005; su.Took(1.0, false); su.Took(1.0 + step, false);
        su.Alpha(1.0 + 2 * step + 0.008, out _, out double lateU); su.Underrun(lateU);
        Check("shown: an underrun is taken into the delay (the shown time holds, then goes on; it does not jump forward)", Math.Abs(lateU - 0.003) < 1e-12 && Math.Abs(su.Delay.Value - (step + 0.008)) < 1e-12
            && su.Alpha(1.0 + 2 * step + 0.008, out double gAfter, out double lAfter) == 1f && lAfter < 1e-12 && Math.Abs(gAfter - (1.0 + step)) < 1e-12);
        su.Underrun(1.0);
        Check("shown: ... up to three steps (the tick grid restarts there)", su.Delay.Value == 3 * step);
        su.Posted(5.0, 5.0); su.Posted(5.0 + step, 5.0 + step);
        bool kept = su.Delay.Value == 3 * step;
        su.Posted(5.0 + 2 * step + 0.002, 5.0 + 2 * step);
        Check("shown: a post takes back what it did not need: the state of two posts back had to be reached by now", kept && Math.Abs(su.Delay.Value - (2 * step + 0.002)) < 1e-12, $"{su.Delay.Value * 1000:F3}");
        var sq = new Shown(step); sq.Delay.Value = 3 * step; sq.Posted(1.0, 1.0); sq.Posted(1.025, 1.025); sq.Posted(1.050, 1.050);
        Check("shown: ticks of 25 ms (the tick grid restarts at every post): the bound is two of their intervals", sq.Delay.Value == 3 * step);
        sq.Posted(1.050 + step, 1.050 + step); sq.Posted(1.050 + 2 * step, 1.050 + 2 * step);
        Check("shown: ... and two steps again when the ticks are on time", Math.Abs(sq.Delay.Value - 2 * step) < 1e-12);
        double held = su.Delay.Value; for (int i = 0; i < 8; i++) su.Ready(1.0 + step + 0.020);
        for (int i = 0; i < Shown.HoldFrames; i++) su.Delay.Step();
        bool stays = su.Delay.Value == held; su.Delay.Step();
        Check("shown: after an underrun the delay stays raised for HoldFrames frames, then goes down at its pace", stays && Math.Abs(su.Delay.Value - (held - PresentDelay.LagDown)) < 1e-12, $"{su.Delay.Value * 1000:F3} from {held * 1000:F3}");
        var sr = new Shown(step); sr.Rate(2 * step);
        Check("shown: the logic rate sets the bounds", sr.Delay.Max == 4 * step && sr.Delay.Value == 4 * step);

        // ---- the loop on the model: ticks of 5 ms +- 2, wakes 0..2 ms late, every display rate
        static double Lcg(int i, int salt) { unchecked { uint x = (uint)(i * 2654435761u + (uint)salt * 40503u); x ^= x >> 15; x *= 2246822519u; x ^= x >> 13; return (x & 0xffffff) / (double)0x1000000; } }
        Func<int, double> cost = k => 0.004 + 0.003 * Lcg(k, 1), wake = i => 0.002 * Lcg(i, 2) * Lcg(i, 3);
        foreach (var (display, asked) in new[] { (60.0, 60.0), (59.94, 60.0), (90.0, 90.0), (89.89, 90.0), (120.0, 120.0), (144.0, 144.0), (30.0, 30.0) })
        {
            var r = Sim(display, asked, cost, wake);
            double period = 1 / display; int slips = (int)(24 * display * FramePacer.Slack * 2) + 3;   // the grid is Slack slower than the display by design
            int big = r.Anim.Count(x => x > period / 2);
            Check($"model {display} Hz: no frame waits for a tick", r.Waited == 0 && r.Frames > 24 * display * 0.99, $"waited {r.Waited}, frames {r.Frames}");
            Check($"model {display} Hz: no underrun with ticks inside the budget", r.Under == 0 && r.Stale == 0, $"underruns {r.Under} (max {r.UnderMax * 1000:F2} ms), stale {r.Stale}");
            Check($"model {display} Hz: animation error p99 under 0.3 ms", r.AnimP(0.99) < 0.0003 && big <= slips, $"p50 {r.AnimP(0.5) * 1000:F3} p99 {r.AnimP(0.99) * 1000:F3} ms, {big} over half a refresh (allowed {slips})");
            // 89.89 under an asked 90: the swapchain's queue fills now and then and holds the window thread a refresh a frame, so the ticks are taken late and the delay is at its bound
            if (display != 89.89) Check($"model {display} Hz: the delay settles at a step plus the ticks' time (7 ms; a frame's draw, wakes, hand-off, margin)", r.Delay < step + 0.015 && r.Delay > step + 0.007, $"{r.Delay * 1000:F2} ms");
            else Check($"model {display} Hz: the delay stays inside its bound", r.Delay <= 3 * step, $"{r.Delay * 1000:F2} ms");
            Console.WriteLine(FormattableString.Invariant($"  model {display} Hz: delay {r.Delay * 1000:F1} ms; input to the first frame showing it {r.Mean(r.First) * 1000:F1} ms, to the frame showing it fully {r.Mean(r.Full) * 1000:F1} ms; animation error p50 {r.AnimP(0.5) * 1000:F3} p99 {r.AnimP(0.99) * 1000:F3} ms"));
        }
        // ---- a late tick: 14 ms over its usual 5 every 300 ticks (the injected one of issue #21), 60 Hz on 60 Hz
        Func<int, double> lateCost = k => k % 300 == 150 ? 0.019 : 0.005;
        var late60 = Sim(60, 60, lateCost, wake);
        Check("model 60 Hz, a tick of 19 ms every 5 s: no frame waits, none shown twice", late60.Waited == 0 && late60.Stale == 0, $"waited {late60.Waited}, stale {late60.Stale}");
        Check("model 60 Hz, a tick of 19 ms every 5 s: at most the late ticks' frames underrun, by under the tick's excess over the budget", late60.Under <= 5 && late60.UnderMax < 0.019 + 0.003 - (late60.Delay - step), $"{late60.Under} (max {late60.UnderMax * 1000:F2} ms), delay {late60.Delay * 1000:F1} ms");
        var old60 = Sim(60, 60, lateCost, wake, legacy: true);
        Check("model 60 Hz, the loop as it was: the late tick's frame is waited for", old60.Waited >= 4, $"{old60.Waited}");
        // ---- ticks longer than a step cannot be hidden: they are underruns, counted with how late, and nothing else breaks
        var heavy = Sim(90, 90, k => k % 60 == 30 ? 0.030 : 0.006, wake);
        Check("model 90 Hz, a tick of 30 ms every second: underruns counted, under a step late, no wait", heavy.Under >= 20 && heavy.UnderMax < step && heavy.Waited == 0, $"{heavy.Under} (max {heavy.UnderMax * 1000:F1} ms)");
        // ---- the delay follows the ticks: slower ticks, a longer delay, never over two steps
        var slow = Sim(90, 90, k => 0.012 + 0.002 * Lcg(k, 4), wake);
        Check("model 90 Hz, ticks of 12-14 ms: the delay is a step plus their time", slow.Delay > step + 0.013 && slow.Delay <= 2 * step + 1e-9 && slow.Under == 0, $"{slow.Delay * 1000:F2} ms, underruns {slow.Under}");
        // ---- ticks a little longer than the step (a Steam Deck in a heavy HP2 hall): every post is later after its grid
        // time than the one before, until the grid restarts. The delay follows the posts' lateness; it does not underrun
        // at every tick.
        var over = Sim(90, 90, k => 0.0166 + 0.0002 * Lcg(k, 5), wake);
        var overOld = Sim(90, 90, k => 0.0166 + 0.0002 * Lcg(k, 5), wake, legacy: true);
        Console.WriteLine($"  model 90 Hz, ticks of 16.6-16.8 ms: held frames {overOld.Stale} -> {over.Stale}, animation error mean {overOld.Mean(overOld.Anim) * 1000:F2} -> {over.Mean(over.Anim) * 1000:F2} ms, p99 {overOld.AnimP(0.99) * 1000:F1} -> {over.AnimP(0.99) * 1000:F1} ms (the loop as it was -> now); underruns {over.Under} of {over.Frames} frames, max {over.UnderMax * 1000:F1} ms");
        Check("model 90 Hz, ticks of 16.6-16.8 ms (the posts fall behind the grid): fewer held frames and two thirds of the animation error of the loop as it was, no wait",
            over.Stale * 3 <= overOld.Stale * 2 && over.Mean(over.Anim) * 3 <= overOld.Mean(overOld.Anim) * 2 && over.Waited == 0, $"held {over.Stale} / {overOld.Stale}, mean {over.Mean(over.Anim) * 1000:F2} / {overOld.Mean(overOld.Anim) * 1000:F2} ms");
        // ---- ticks of 22-26 ms (the tick grid restarts at every post): the states are that far apart and the delay follows
        var slow25 = Sim(90, 90, k => 0.022 + 0.004 * Lcg(k, 6), wake); var slow25Old = Sim(90, 90, k => 0.022 + 0.004 * Lcg(k, 6), wake, legacy: true);
        Console.WriteLine($"  model 90 Hz, ticks of 22-26 ms: held frames {slow25Old.Stale} -> {slow25.Stale}, animation error mean {slow25Old.Mean(slow25Old.Anim) * 1000:F2} -> {slow25.Mean(slow25.Anim) * 1000:F2} ms (the loop as it was -> now); underruns {slow25.Under} of {slow25.Frames} frames, delay {slow25.Delay * 1000:F1} ms");
        Check("model 90 Hz, ticks of 22-26 ms: fewer held frames and less animation error than the loop as it was, no wait",
            slow25.Stale < slow25Old.Stale && slow25.Mean(slow25.Anim) < slow25Old.Mean(slow25Old.Anim) && slow25.Waited == 0, $"held {slow25.Stale} / {slow25Old.Stale}, mean {slow25.Mean(slow25.Anim) * 1000:F2} / {slow25Old.Mean(slow25Old.Anim) * 1000:F2} ms");
        // ---- input: against the loop as it was
        foreach (double hz in new[] { 60.0, 90.0, 120.0 })
        {
            var a = Sim(hz, hz, cost, wake); var b = Sim(hz, hz, cost, wake, legacy: true);
            Console.WriteLine(FormattableString.Invariant($"  input at {hz} Hz (model, ticks 4-7 ms): first frame showing it {b.Mean(b.First) * 1000:F1} -> {a.Mean(a.First) * 1000:F1} ms; shown fully {b.Mean(b.Full) * 1000:F1} -> {a.Mean(a.Full) * 1000:F1} ms"));
            // at equal rates the loop as it was showed a tick a step after its post; now a frame shows it fully a delay after it, on the frame grid
            Check($"input at {hz} Hz: shown fully no later than the tick budget and a frame after the loop as it was", a.Mean(a.Full) <= b.Mean(b.Full) + (a.Delay - step) + 1 / hz + 0.001 && a.Mean(a.First) <= b.Mean(b.First) + a.Delay - step, $"{b.Mean(b.Full) * 1000:F1} -> {a.Mean(a.Full) * 1000:F1} ms");
            if (hz > 60) Check($"input at {hz} Hz: no later than before", a.Mean(a.Full) <= b.Mean(b.Full) + 0.0005 && a.Mean(a.First) <= b.Mean(b.First) + 0.0005, $"full {b.Mean(b.Full) * 1000:F1} -> {a.Mean(a.Full) * 1000:F1}, first {b.Mean(b.First) * 1000:F1} -> {a.Mean(a.First) * 1000:F1} ms");
        }
    }

    static int Main()
    {
        // ── schedule: 60 Hz logic on a 144 Hz monitor ──
        var p = new FramePacer(60, 144);
        Check("interpolation on when the monitor is faster than the logic", p.Interpolates);
        Check("steps", Math.Abs(p.LogicStep - 1 / 60.0) < 1e-12 && Math.Abs(p.RenderStep - 1 / 144.0) < 1e-12);
        Check("first tick immediately", p.LogicDue(0));
        p.LogicDone(0);
        Check("before the second tick α = 1 (no past)", p.Alpha(0.005) == 1f);
        Check("tick not before the step", !p.LogicDue(1 / 60.0 - 1e-6) && p.LogicDue(1 / 60.0));
        p.LogicDone(1 / 60.0);
        float a = p.Alpha(1 / 60.0 + 1 / 120.0);
        Check("α — fraction of the step after the tick", Math.Abs(a - 0.5f) < 1e-5f, $"{a}");
        Check("α clamped to [0,1]", p.Alpha(1.0) == 1f && p.Alpha(0.0) == 0f);
        p.RenderDone(1 / 60.0);
        Check("frame not before the monitor step", !p.RenderDue(1 / 60.0 + 1 / 150.0) && p.RenderDue(1 / 60.0 + 1 / 144.0));
        double w = p.SleepUntil(1 / 60.0);
        Check("sleep — until the nearest event (monitor frame)", Math.Abs(w - 1 / 144.0) < 1e-9, $"{w}");

        // --single-thread (the tick and the frame share the thread): a monitor not faster than logic gets one frame per tick, α = 1
        var q = new FramePacer(120, 60, everyRate: false);
        Check("single thread, monitor 60 with logic 120: no interpolation", !q.Interpolates && q.RenderStep == q.LogicStep);
        q.LogicDone(0); q.LogicDone(1 / 120.0);
        Check("without interpolation α = 1", q.Alpha(1 / 120.0 + 0.004) == 1f);
        // the Core thread (the default): every display rate is drawn at its own step and interpolated - the logic's rate and below too
        foreach (double hz in new[] { 30.0, 50.0, 59.94, 60.0, 90.0 })
        {
            var e = new FramePacer(60, hz);
            Check($"display {hz} Hz with logic 60: drawn at {hz}, interpolated", e.Interpolates && Math.Abs(e.RenderStep - 1 / hz) < 1e-12);
        }
        var z = new FramePacer(60, 0);
        Check("monitor rate unknown — no interpolation", !z.Interpolates);
        // A pacer rebuilt for a new draw rate (moved to a 144 Hz monitor after 10 minutes) continues the old clock: no
        // extra tick off the 60 Hz grid right after the rebuild.
        var old60 = new FramePacer(60, 60); old60.LogicDone(600.0); old60.RenderDone(600.0);
        var re144 = new FramePacer(60, 120, old60);
        Check("rebuilt pacer continues the clock (no tick before the step after a rate change)",
            !re144.LogicDue(600.0 + 1 / 120.0) && re144.LogicDue(600.0 + 1 / 60.0 + 1e-9));

        // ── draw rate (author decisions 2026-10-15, 2026-11-28): interpolation always on, at the monitor rate (no cap since
        // audit/draw_rate_judge.sh showed nothing Core produces depends on it) ──
        Check("draw: 144 Hz monitor as is", FramePacer.DrawHz(144, true) == 144, $"{FramePacer.DrawHz(144, true)}");
        Check("draw: 100 Hz monitor as is", FramePacer.DrawHz(100, true) == 100, $"{FramePacer.DrawHz(100, true)}");
        var d = new FramePacer(60, FramePacer.DrawHz(240, true));
        Check("draw: 240 Hz monitor interpolates at 240", d.Interpolates && Math.Abs(d.RenderStep - 1 / 240.0) < 1e-12, $"{1 / d.RenderStep}");
        Check("draw: SmoothMotion=False — one frame per tick", FramePacer.DrawHz(144, false) == 0 && !new FramePacer(60, FramePacer.DrawHz(144, false)).Interpolates);

        // ── frames per second: a tick alone does not add a frame while interpolating (90 Hz Steam Deck drew 120) ──
        foreach (double hz in new[] { 30.0, 59.94, 60.0, 90.0, 75.0, 120.0, 144.0, 240.0 })
        {
            double draw = FramePacer.DrawHz(hz, true);
            var s = new FramePacer(60, draw);
            int frames = 0, ticks = 0;
            double lastF = -1, minIv = double.MaxValue, maxIv = 0;   // evenness: a tick-forced frame between grid frames (11.1/5.6 ms)
            for (double t = 0; t < 10.0; t += 1e-4)
            {
                bool tk = false;
                if (s.LogicDue(t)) { s.LogicDone(t); tk = true; ticks++; }
                if (s.DrawNow(t, tk))
                {
                    s.RenderDone(t); frames++;
                    if (lastF >= 0) { minIv = Math.Min(minIv, t - lastF); maxIv = Math.Max(maxIv, t - lastF); }
                    lastF = t;
                }
            }
            Check($"frames per second at {hz} Hz = draw rate {draw}", Math.Abs(frames / 10.0 - draw) <= draw * 0.02 && maxIv - minIv < 3e-4,
                $"{frames / 10.0} fps, {ticks / 10.0} ticks/s, frame interval {minIv * 1000:F2}..{maxIv * 1000:F2} ms");
        }
        // ── frame grid while interpolating: a frame's time is its grid point, whenever the loop woke; a frame half a step
        // late or more restarts the grid at its own time (DECISIONS 2026-12-25 "the frame grid yields again") ──
        double gp = (1 + FramePacer.Slack) / 120.0;
        var grid = new FramePacer(60, 120); grid.RenderDone(1.0);
        Check("frame grid: a frame drawn 1 ms late has its due time", Math.Abs(grid.FrameTime(1.0 + 1 / 120.0 + 0.001) - (1.0 + gp)) < 1e-12, $"{grid.FrameTime(1.0 + 1 / 120.0 + 0.001)}");
        grid.RenderDone(1.0 + 1 / 120.0 + 0.001);
        Check("frame grid: after a wake 1 ms late the next frame is due a step after the due time",
            grid.RenderDue(1.0 + 2 / 120.0 + 2e-5) && !grid.RenderDue(1.0 + 2 / 120.0 - 1e-5));
        double lateAt = 1.0 + 1 / 120.0 + 0.005;
        var behind = new FramePacer(60, 120); behind.RenderDone(1.0);
        Check("frame grid: half a step late or more restarts the grid at the frame", behind.FrameTime(lateAt) == lateAt && behind.FrameTime(2.0) == 2.0, $"{behind.FrameTime(lateAt)}");
        behind.RenderDone(lateAt);
        Check("frame grid: the frame after a late one is due a step after it was drawn", !behind.RenderDue(lateAt + 1 / 120.0 - 1e-5) && behind.RenderDue(lateAt + 1 / 120.0 + 1e-9)
            && Math.Abs(behind.FrameTime(lateAt + 1 / 120.0 + 0.0002) - (lateAt + gp)) < 1e-12);
        Check("frame grid: a frame per tick has the tick's wall time", new FramePacer(60, 0).FrameTime(3.25) == 3.25);
        // ── the full queue on a display that misses refreshes while it is full (issue #21, 1.5.1 on a 120 Hz MacBook Pro: one
        // held acquire in ten waited two refreshes). The frame grid starts late in the refresh, where an acquire that waits
        // for the next refresh waits under half a step: TakeFull does not count those. A grid that keeps its phase stays
        // there until its Slack has moved it; a grid that yields is in step with the refresh after the first missed one,
        // every wait is then a whole step, and TakeFull empties the queue. Counted over the 10 s after the queue filled:
        // acquires that waited at all, and frames not drawn. ──
        static (int Waited, int Lost) Missing(double phase, int miss, double hz = 120, double build = 0.0007, double after = 0.0003)
        {
            var s = new FramePacer(60, hz); var clock = new PresentClock { Asked = hz }; var vs = new VsyncModel(hz) { Miss = miss };
            vs.Present(1.0);   // the model starts full; its refreshes: 1.0 plus half a step, then whole steps
            double t = 1.0 + 0.5 / hz + phase, end = t + 10; int waited = 0, frames = 0;
            while (t < end)
            {
                bool tk = false;
                if (s.LogicDue(t)) { s.LogicDone(t); tk = true; }
                if (s.DrawNow(t, tk))
                {
                    double at = t; t += build;
                    double w = vs.Present(t); clock.Acquired(t, t + w); t += w + after;
                    if (w > PresentClock.Held) waited++;
                    frames++;
                    s.RenderDone(at, clock.TakeFull());
                }
                t += Math.Max(1e-5, s.SleepUntil(t)) + 0.00002;
            }
            return (waited, (int)Math.Round(10 * hz) - frames);
        }
        foreach (double phase in new[] { 0.0005, 0.003, 0.0055, 0.0065 })
        {
            var m = Missing(phase, miss: 10);
            // at most `miss` acquires until the first missed refresh restarts the grid, then TakeFull's run; frames not drawn:
            // the refreshes missed meanwhile and the step TakeFull leaves out
            Check($"full queue, grid {phase * 1000:F1} ms into the refresh, a display that misses one held refresh in ten: left within {PresentClock.FullRun + 10} acquires",
                m.Waited <= PresentClock.FullRun + 10 && m.Lost <= (PresentClock.FullRun + 10) / 10 + 2, $"{m.Waited} acquires waited, {m.Lost} frames not drawn in 10 s");
            Console.WriteLine($"  full queue, grid {phase * 1000:F1} ms into the refresh: {m.Waited} acquires waited, {m.Lost} frames not drawn in 10 s");
        }
        // ── the window loop against a VSYNC display (FIFO, `images` frames queued at most; an acquire waits for the refresh that
        // frees one), wakes 0.1 ms late, one slow frame of 40 ms every 5 s that leaves the queue full: refreshes that showed a new
        // frame, and acquires that waited over half a step ──
        static (double Shown, double Held, double Hz) Window(double display, double asked, bool release, bool known = false, int images = 2, double seconds = 60)
        {
            var clock = new PresentClock { RateKnown = known }; var s = new FramePacer(60, asked);
            double t = 0; long refresh = 0; int queued = 0, held = 0, shown = 0, frames = 0; double slow = 5;
            void Advance(double to) { while ((refresh + 1) / display <= to) { refresh++; if (queued > 0) { queued--; shown++; } } }
            while (t < seconds)
            {
                bool tk = false;
                if (s.LogicDue(t)) { s.LogicDone(t); tk = true; }
                if (s.DrawNow(t, tk))
                {
                    double at = t;
                    clock.Asked = 1 / s.RenderStep;
                    Advance(t);
                    if (queued >= images) { t = (refresh + 1) / display + 1e-6; Advance(t); }
                    clock.Acquired(at, t);
                    if (clock.LastWait > 0.5 * s.RenderStep) held++;
                    queued++; frames++;
                    s.RenderDone(at, release && clock.TakeFull());
                    if (clock.Hz > 0 && Math.Abs(clock.Hz * s.RenderStep - 1) > 0.02) s = new FramePacer(60, clock.Hz, s);
                    if (at > slow) { slow += 5; while (queued < images) queued++; }
                }
                t += Math.Max(1e-5, s.SleepUntil(t)) + 0.0001;
            }
            return (shown / seconds, held / (double)frames, 1 / s.RenderStep);
        }
        foreach (var (display, asked) in new[] { (89.89, 90.0), (90.0, 90.0), (120.0, 120.0), (119.88, 120.0), (143.9, 144.0) })
        {
            var stuck = Window(display, asked, release: false); var kept = Window(display, asked, release: true);
            Check($"display {display}: the full queue is emptied", kept.Held < 0.12 && (display == asked || stuck.Held > 2 * kept.Held), $"held {stuck.Held:P1} without, {kept.Held:P1} with");
            Check($"display {display}: every refresh gets a frame (99.8 %)", kept.Shown > display * 0.998, $"{kept.Shown:F2} of {display}");
        }
        var always = new PresentClock { Asked = 90 }; int left = 0;
        for (int i = 0; i < 5400; i++) { always.Acquired(i / 90.0, i / 90.0 + 0.01); if (always.TakeFull()) left++; }
        Check("waits that a left-out step does not end: 7 steps in a minute at most", left is > 0 and <= 7, $"{left}");
        // ── the present log (PresentClock.Logging): a run of held acquires is reported with the display's own period ──
        {
            var log = new PresentClock { Asked = 90 * (1 - 0.0005), Logging = true, Map = "T" }; var sb = new StringWriter(); var con = Console.Out; Console.SetOut(sb);
            double disp = 1 / 90.0, app = 1 / log.Asked, t = 0; int leftOut = 0;
            for (int i = 0; i < 40; i++) { log.Acquired(t, t + 0.0001); t += app; }
            // 500 acquires that each return at the display's next refresh (11 ms the first, shorter each frame: the grid slips)
            for (int i = 0; i < 500; i++) { double start = 40 * app + i * app, end = 40 * app + 0.0111 + i * disp; if (end - start < PresentClock.RunWait) break; log.Acquired(start, end); if (log.TakeFull()) leftOut++; }
            for (int i = 0; i < 1000; i++) { log.Acquired(100 + i * app, 100 + i * app + 0.0001); log.Gpu(i % 100 != 0, 0.009); }
            log.Flush(); Console.SetOut(con); string text = sb.ToString();
            var held = System.Text.RegularExpressions.Regex.Match(text, @"\[Held\] map=T t=[\d.]+s acquires=500 waits ms: first 11\.1 .*display period (\d+\.\d+) ms over 499 refreshes.*steps left out (\d+) \(the next acquire under half a step after 0\)");
            Check("present log: a held run with the display's period", held.Success && Math.Abs(double.Parse(held.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) - 1000 / 90.0) < 0.0002 && int.Parse(held.Groups[2].Value) == leftOut && leftOut == 3, text.Split('\n')[0]);
            Check("present log: the window line counts the GPU probe", text.Contains("GPU not finished by the next frame 9 of 900 (max 9.0 ms after the submit)") && text.Contains("steps left out 3 (ended the waits 0); held runs 1 (longest 500)"), text);
            var quiet = new PresentClock { Asked = 90 }; sb = new StringWriter(); Console.SetOut(sb);
            for (int i = 0; i < 2000; i++) quiet.Acquired(i / 90.0, i / 90.0 + 0.01);
            quiet.Flush(); Console.SetOut(con);
            Check("present log: silent where no frame reaches a swapchain", sb.ToString().Length == 0);
        }
        var gs = Window(89.89, 90, release: true, known: true);
        Check("gamescope's rate: the full queue is emptied sooner", gs.Held < 0.01 && gs.Shown > 89.89 * 0.998, $"held {gs.Held:P2}, {gs.Shown:F2} shown");
        var limited = Window(60, 90, release: true);
        Check("display 60 under an asked 90 is still measured", Math.Abs(limited.Hz - 60) < 1, $"{limited.Hz:F1}");
        // ── tick grid (author 2026-12-18, option A): late wakes keep 60 ticks/s, on a 60 Hz display (one frame per tick) too ──
        foreach (double hz in new[] { 60.0, 120.0 })
        {
            var s = new FramePacer(60, hz);
            int ticks = 0; double t = 0;
            while (t < 10.0)
            {
                bool tk = false;
                if (s.LogicDue(t)) { s.LogicDone(t); tk = true; ticks++; }
                if (s.DrawNow(t, tk)) s.RenderDone(t);
                t += Math.Max(1e-5, s.SleepUntil(t)) + 0.0003;
            }
            Check($"tick grid: late wakes keep 60 ticks/s at draw {hz}", Math.Abs(ticks / 10.0 - 60) <= 60 * 0.002, $"{ticks / 10.0} ticks/s");
        }
        var even = new FramePacer(60, 90); even.LogicDone(1.0); double from = even.LastTick, worst = 0, wall = 1.0;
        for (int i = 1; i <= 600; i++)   // posts up to 11 ms behind their due time (a held acquire)
        {
            wall = 1.0 + i / 60.0 + (i % 4) * 0.0036;
            even.LogicDone(wall); worst = Math.Max(worst, Math.Abs(even.LastTick - from - 1 / 60.0)); from = even.LastTick;
        }
        Check("tick grid: late posts, even steps", worst < 1e-9 && Math.Abs(even.LastTick - (1.0 + 600 / 60.0)) < 1e-6, $"{worst * 1000:F3} ms off");
        var lateTick = new FramePacer(60, 120); lateTick.LogicDone(1.0); lateTick.LogicDone(1.5);
        Check("tick grid: a tick more than a step late restarts the grid (no catch-up)", !lateTick.LogicDue(1.5 + 1 / 120.0));
        var n = new FramePacer(60, 0); n.LogicDone(0); n.RenderDone(0);
        Check("a frame per tick (SmoothMotion=False): a tick draws its frame, nothing else does", n.DrawNow(1 / 60.0, true) && !n.DrawNow(5 / 60.0, false)
            && double.IsPositiveInfinity(n.SleepUntil(1 / 60.0, logic: false)));
        var e60 = new FramePacer(60, 60); e60.LogicDone(0); e60.RenderDone(0);
        Check("equal rates: a frame is due on the frame grid, with or without a tick", e60.DrawNow(1 / 60.0, false) && !e60.DrawNow(0.5 / 60.0, true));
        var vsm = new VsyncModel(60); double vheld = 0;
        for (int i = 0; i < 4; i++) vheld += vsm.Present(1.0 + vheld);   // four frames back to back: the third waits for the first refresh (half a step away), the fourth for the next
        Check("vsync model: a full queue holds the present", vsm.Held == 2 && Math.Abs(vheld - 1.5 / 60.0) < 1e-9 && vsm.Empty == 0, $"held {vsm.Held}, {vheld * 1000:F2} ms");
        vsm.Present(1.0 + 10 / 60.0);   // refreshes at 2.5 .. 9.5 steps: two take the queued frames, six find none
        Check("vsync model: refreshes with nothing queued are counted", vsm.Empty == 6, $"{vsm.Empty}");
        Check("vsync model: a frame is shown at the next refresh", Math.Abs(vsm.LastShown - (1.0 + 10.5 / 60.0)) < 1e-9, $"{vsm.LastShown}");
        Rule2();

        // ── present rate (PresentClock): Steam Deck Game Mode, mode 90 Hz, gamescope presents 60 (author 2026-12-12) ──
        // Held acquires return on each 60 Hz refresh (±0.2 ms jitter): the rate is measured and replaces the mode's.
        static PresentClock Feed(double asked, Func<int, double> gapAt, Func<int, double> waitAt, int count = 40)
        {
            var c = new PresentClock { Asked = asked };
            double t = 1.0;
            for (int i = 0; i < count; i++) { t += gapAt(i); c.Acquired(t - waitAt(i), t); }
            return c;
        }
        var deck = Feed(90, i => 1 / 60.0 + (i % 3 - 1) * 0.0002, _ => 0.005);
        Check("present rate: held at 60 Hz under a 90 Hz mode -> 60", Math.Abs(deck.Hz - 60) < 0.5, $"{deck.Hz}");
        Check("present rate: not before Samples gaps", Feed(90, _ => 1 / 60.0, _ => 0.005, PresentClock.Samples).Hz == 0);
        Check("present rate: acquires that do not wait are no measure", Feed(90, _ => 1 / 60.0, _ => 0.0001).Hz == 0);
        Check("present rate: the pacer's own cadence near the asked rate is no limit (macOS 1 ms waits)",
            Feed(144, _ => 1 / 142.0, _ => 0.00114).Hz == 0);
        Check("present rate: irregular gaps (GPU-bound, refreshes missed) are no rate",
            Feed(90, i => (i % 2 == 0 ? 1 : 2) / 60.0, _ => 0.005).Hz == 0);
        Check("gamescope: 60 limit on a 90 Hz panel -> 60", GamescopeRate.Hz(60, 90) == 60);
        Check("gamescope: no limit -> the panel's refresh", GamescopeRate.Hz(0, 90) == 90);
        Check("gamescope: nothing published -> 0 (other sources)", GamescopeRate.Hz(0, 0) == 0);
        deck.Reset();
        Check("present rate: a display event drops the measure", deck.Hz == 0);

        // ── angles and vectors ──
        Check("angle along the shortest arc through 0 (65000 -> 536: +1072, midpoint 65536)", Interp.LerpAngle(65000, 536, 0.5f) == 65536,
            $"{Interp.LerpAngle(65000, 536, 0.5f)}");
        Check("angle backwards", Interp.LerpAngle(1000, 0, 0.5f) == 500);
        Check("vector", Interp.Lerp(new UEVector(0, 10, -4), new UEVector(10, 20, 4), 0.25f).Equals(new UEVector(2.5f, 12.5f, -2f)));

        // ── camera: interpolation and cuts ──
        var c0 = new CameraSnapshot(true, 7, new UEVector(0, 0, 0), new UERotator(0, 0, 0), 90f, true);
        var c1 = new CameraSnapshot(true, 7, new UEVector(100, 0, 0), new UERotator(0, 4000, 0), 80f, true);
        var cm = Interp.Lerp(c0, c1, 0.5f);
        Check("camera: midpoint", cm.Location.x == 50f && cm.Rotation.Yaw == 2000 && cm.FovAngle == 85f);
        var noCam = new CameraSnapshot(false, 0, default, default, 0f, false);   // a browsing tick's loading screen
        Check("window camera: a frame without a camera keeps the last one", Interp.Follow(c0, noCam).FovAngle == 90f);
        Check("window camera: a frame with a camera is followed", Interp.Follow(c0, c1).Location.x == 100f);
        Check("camera: cut by distance", Interp.Lerp(c0, new CameraSnapshot(true, 7, new UEVector(257, 0, 0), default, 90f, true), 0.5f).Location.x == 257f);
        Check("camera: 256 uu — not a cut yet", Interp.Lerp(c0, new CameraSnapshot(true, 7, new UEVector(256, 0, 0), default, 90f, true), 0.5f).Location.x == 128f);
        Check("camera: cut by rotation (> 45°)", Interp.Lerp(c0, new CameraSnapshot(true, 7, default, new UERotator(0, 8193, 0), 90f, true), 0.5f).Rotation.Yaw == 8193);
        // Core's mark (CameraSnapshot.Cut, UEViewCut: another view actor, a placement by a cutscene command, a camera mode's start)
        Check("camera: a view Core marked as a cut — cut, whatever the distance", Interp.Lerp(c0, new CameraSnapshot(true, 7, new UEVector(10, 0, 0), default, 90f, true, cut: 1), 0.5f).Location.x == 10f);
        Check("camera: the same cut count — not a cut", Interp.Lerp(new CameraSnapshot(true, 7, default, default, 90f, true, cut: 3), new CameraSnapshot(true, 7, new UEVector(10, 0, 0), default, 90f, true, cut: 3), 0.5f) is { Cut: 3 } cc && cc.Location.x == 5f);
        Check("camera: FovAngle across 180 (Proj.Z changes sign) — cut", Interp.Lerp(c0, new CameraSnapshot(true, 7, default, default, 200f, true), 0.5f).FovAngle == 200f);

        // ── pose history: only adjacent ticks, cut by anchor ──
        var h = new PoseHistory();
        UEVector[] P(float x) => new[] { new UEVector(x, 0, 0), new UEVector(x, 1, 0) };
        h.Store(1, 10, P(0), new UEVector(0, 0, 0));
        Check("first tick — current pose", h.Get(1, 0.5f)[0].x == 0f);
        h.Store(1, 11, P(10), new UEVector(10, 0, 0));
        Check("adjacent ticks — lerp", h.Get(1, 0.5f)[0].x == 5f && h.Get(1, 1f)[0].x == 10f);
        h.Store(1, 11, P(99), default);
        Check("a repeated Store of the same tick does not shift the history", h.Get(1, 0.5f)[0].x == 5f);
        h.Store(1, 13, P(20), new UEVector(20, 0, 0));
        Check("skipped tick (actor not drawn) — no interpolation", h.Get(1, 0.5f)[0].x == 20f);
        h.Store(1, 14, P(1000), new UEVector(1000, 0, 0));
        Check("anchor teleport — no interpolation", h.Get(1, 0.5f)[0].x == 1000f);
        Check("Has by tick", h.Has(1, 14) && !h.Has(1, 13) && !h.Has(2, 14));

        // ── HProps.Star on pickup (measured with --star-probe, Lev_Tut1b, camera at the origin, looking +X):
        // at rest in the world -> at the camera (ZoomDist −6.67) -> 153.3 in front of the camera -> 146.7 -> 140. Jumps < CutDistance.
        var hs = new PoseHistory();
        float[] starX = { 120, 120, 120, -6.667f, 153.333f, 146.667f, 140f };
        var shown = new List<float>();
        for (int i = 0; i < starX.Length; i++)
        {
            var at = new UEVector(starX[i], 0, i < 3 ? -40 : 0);
            hs.Store(3, 100 + i, new[] { at }, at);
            shown.Add(hs.Get(3, 0.5f)[0].x);
        }
        Check("star: frame between rest and camera — tick, not a fly-through", shown[3] == starX[3], $"{shown[3]}");
        Check("star: frame between camera and 153 uu — tick, not the midpoint of 73 uu", shown[4] == starX[4], $"{shown[4]}");
        Check("star: step reversal (+160 -> −6.7) — tick", shown[5] == starX[5], $"{shown[5]}");
        Check("star: a smooth approach is interpolated again", Math.Abs(shown[6] - 143.333f) < 1e-3f, $"{shown[6]}");
        // smooth motion and a soft speed change (landing 15 uu/tick -> 0) are interpolated
        var hm = new PoseHistory();
        float[] walk = { 0, 20, 40, 60, 75, 75 };
        var ws2 = new List<float>();
        for (int i = 0; i < walk.Length; i++) { var at = new UEVector(walk[i], 0, 0); hm.Store(4, i, new[] { at }, at); ws2.Add(hm.Get(4, 0.5f)[0].x); }
        Check("smooth motion 20 uu/tick — lerp", ws2[2] == 30f && ws2[3] == 50f, $"{ws2[2]} {ws2[3]}");
        Check("stop 15 uu/tick -> 0 — lerp", ws2[5] == 75f && ws2[4] == 67.5f, $"{ws2[4]} {ws2[5]}");

        // ── particles: backwards along velocity, the frame keeps all fields ──
        var parts = new[] { new ParticleInstance(5, new UEVector(10, 0, 0), 1, 2, 0.5f, new UEVector(1, 1, 1), 0.3f, "T", new UEVector(60, 0, 0), 0.7f) };
        var sp = Interp.Particles(null, parts, 0.5f, 1 / 60f);
        Check("particle: pos − vel·(1−α)·dt", Math.Abs(sp[0].Pos.x - 9.5f) < 1e-5f && sp[0].DripTimer == 0.7f && sp[0].EmitterId == 5, $"{sp[0].Pos.x}");
        // spin back by the same time: SpinPos 0.3, SpinRate 6 rad/s, α 0.5 -> 0.3 − 6·(1/120) = 0.25; SpinRate 0 keeps SpinPos
        // and the View of the DrawParticleSystem call that kept it stays (2 = a child frame's call)
        var spun = Interp.Particles(null, new[] { new ParticleInstance(5, new UEVector(10, 0, 0), 1, 2, 0.5f, new UEVector(1, 1, 1), 0.3f, "T", new UEVector(60, 0, 0), 0.7f, 6f, 2) }, 0.5f, 1 / 60f);
        Check("particle: spinPos − spinRate·(1−α)·dt", Math.Abs(spun[0].SpinPos - 0.25f) < 1e-6f && spun[0].SpinRate == 6f && sp[0].SpinPos == 0.3f, $"{spun[0].SpinPos} {sp[0].SpinPos}");
        Check("particle: view of its draw call kept", spun[0].View == 2 && sp[0].View == -1, $"{spun[0].View} {sp[0].View}");
        var f0 = new WorldFrame(1, "a", Array.Empty<ActorSnapshot>(), c0, Array.Empty<AudioCommand>(), default, Array.Empty<HudCommand>(), parts, 3);
        var f1 = new WorldFrame(2, "b", Array.Empty<ActorSnapshot>(), c1, Array.Empty<AudioCommand>(), default, Array.Empty<HudCommand>(), parts, 3,
            default, false, null, true, default, false,
            ReverbState.FromZoneBytes(128, 4000, new byte[6], new byte[6]),
            new[] { new ViewFrame(-1, ViewFrame.KindMirror, 1, Affine.Identity, default, 0f, true, new[] { new ViewSource(7, 0, 0) }, default) },
            new[] { new MeshPose(9, false, "Pkg.Mesh", new[] { new UEVector(1, 2, 3) }) }, enhancedVisuals: false);
        var fm = Interp.Frame(f0, f1, 0.5f, 1 / 60f);
        Check("display frame: camera interpolated, the rest — the current tick",
            fm.Camera.Location.x == 50f && fm.Tick == 2 && fm.Label == "b" && fm.LocalPlayerId == 3 && !fm.HighDetailActors
            && fm.Paused && !fm.DrawWorld && ReferenceEquals(fm.Actors, f1.Actors) && fm.Particles[0].Pos.x != 10f
            && !fm.EnhancedVisuals && f0.EnhancedVisuals);
        // Zone reverb comes from the current tick (the display frame must not lose Reverb); child views
        // (WorldFrame.Views) differ from the previous tick's (there are none) — the current tick's.
        Check("display frame carries Reverb and Views", fm.Reverb.Valid && fm.Reverb.CutoffHz == 4000f && ReferenceEquals(fm.Views, f1.Views),
            $"Reverb.Valid={fm.Reverb.Valid}");
        // The same sky view in both ticks: M is interpolated between ticks together with the camera (sky shifts with the camera), NearClip too;
        // the same sky zone seen through other windows — still interpolated; another sky zone — the current tick's view moved
        // with the display camera (its eye follows the camera: M's translation shifts by display − tick camera).
        static ViewFrame Sky(float tx, float cd, int surf, int zone = 7) => new(-1, ViewFrame.KindSky, 1, new Affine { M00 = 1, M11 = 1, M22 = 1, M03 = tx },
            new UEVector(0, 0, 1), cd, false, new[] { new ViewSource(surf, 0, 0) },
            new BrushCoords { Origin = new UEVector(tx, 0, 0), X = new UEVector(0, 1, 0), Y = new UEVector(0, 0, -1), Z = new UEVector(1, 0, 0) }, zone);
        WorldFrame Fv(WorldFrame f, ViewFrame v) => new(f.Tick, f.Label, f.Actors, f.Camera, f.Audio, f.Music, f.Hud, f.Particles, f.LocalPlayerId,
            views: new[] { v });
        var vm = Interp.Frame(Fv(f0, Sky(10, 2, 4)), Fv(f1, Sky(20, 6, 4)), 0.5f, 1 / 60f);
        Check("sky frame: M and NearClip between ticks", vm.Views.Count == 1 && vm.Views[0].M.M03 == 15f && vm.Views[0].ClipD == 4f && vm.Views[0].Kind == ViewFrame.KindSky,
            $"M03={vm.Views[0].M.M03} ClipD={vm.Views[0].ClipD}");
        // The frame's own Coords (the eye of per-view setup) move with M.
        Check("sky frame: Coords between ticks", vm.Views[0].Coords.Origin.x == 15f && vm.Views[0].Coords.Z.x == 1f, $"origin={vm.Views[0].Coords.Origin}");
        var vw = Interp.Frame(Fv(f0, Sky(10, 2, 4)), Fv(f1, Sky(20, 6, 5)), 0.5f, 1 / 60f);
        Check("sky frame: other sky windows, same sky zone — between ticks", vw.Views[0].M.M03 == 15f, $"M03={vw.Views[0].M.M03}");
        var vc = Interp.Frame(Fv(f0, Sky(10, 2, 4, 7)), Fv(f1, Sky(20, 6, 4, 8)), 0.5f, 1 / 60f);
        Check("another sky zone — the current tick moved with the camera", vc.Views[0].M.M03 == 20f + (vc.Camera.Location.x - c1.Location.x)
            && vc.Views[0].Coords.Origin.x == 20f, $"M03={vc.Views[0].M.M03}");
        static ViewFrame Mirror(float tx, int surf) => new(-1, ViewFrame.KindMirror, 1, new Affine { M00 = 1, M11 = 1, M22 = 1, M03 = tx },
            new UEVector(0, 0, 1), 1, true, new[] { new ViewSource(surf, 0, 0) }, default, 7);
        var vx = Interp.Frame(Fv(f0, Mirror(10, 4)), Fv(f1, Mirror(20, 5)), 0.5f, 1 / 60f);
        Check("mirror: another source surface — the current tick", vx.Views[0].M.M03 == 20f, $"M03={vx.Views[0].M.M03}");
        // Drawn polygons of a child view: the union of both ticks only when the frame tree is the same (SameTree); a mirror on
        // another source surface, with as many views, is another tree — the child view draws the current tick's set alone.
        static DrawnWorld Dw(int node) => new(new[] { node }, Array.Empty<ViewSource>(), Array.Empty<int>());
        WorldFrame Fd(WorldFrame f, ViewFrame v, int child) => new(f.Tick, f.Label, f.Actors, f.Camera, f.Audio, f.Music, f.Hud, f.Particles,
            f.LocalPlayerId, views: new[] { v }, drawn: new[] { Dw(100 + child), Dw(child) });
        var dt1 = Interp.Frame(Fd(f0, Mirror(10, 4), 1), Fd(f1, Mirror(20, 4), 2), 0.5f, 1 / 60f);
        var dt2 = Interp.Frame(Fd(f0, Mirror(10, 4), 1), Fd(f1, Mirror(20, 5), 2), 0.5f, 1 / 60f);
        Check("child view drawn: same tree — union of both ticks", dt1.Drawn[1].Nodes.OrderBy(n => n).SequenceEqual(new[] { 1, 2 }),
            string.Join(",", dt1.Drawn[1].Nodes));
        Check("child view drawn: another mirror source — the current tick only", dt2.Drawn[1].Nodes.SequenceEqual(new[] { 2 })
            && dt2.Drawn[0].Nodes.Length == 2, string.Join(",", dt2.Drawn[1].Nodes));
        // The union at the display eye (Interp.Facing): the eye goes from x = 0 to x = 100. Planes face -x (the eye is in
        // front while x < W). Node 1 (W 50): drawn by the older tick, the eye crosses it. Node 2: the same plane, two-sided.
        // Node 3 (W 200): in front for both. Node 4 (W 99.5): the newer tick drew it from behind (BackNodes), the newer eye
        // is 0.5 behind. Node 5 (W 50): the newer tick drew it from behind, the display eye is further than 1 unit behind.
        {
            var fm5 = new Interp.NodePlanes
            {
                Normal = Enumerable.Repeat(new UEVector(-1, 0, 0), 6).ToArray(),
                W = new[] { 0f, -50f, -50f, -200f, -99.5f, -50f },
                BothSides = new[] { false, false, true, false, false, false },
            };
            WorldFrame Fn(WorldFrame f, int[] nodes, int[] back) => new(f.Tick, f.Label, f.Actors, f.Camera, f.Audio, f.Music, f.Hud, f.Particles,
                f.LocalPlayerId, drawn: new[] { new DrawnWorld(nodes, Array.Empty<ViewSource>(), Array.Empty<int>(), back) });
            WorldFrame a0 = Fn(f0, new[] { 1, 2, 3 }, null), a1 = Fn(f1, new[] { 3, 4, 5 }, new[] { 4, 5 });
            string At(float t) { var d = Interp.Frame(a0, a1, t, 1 / 60f).Drawn[0]; return string.Join(",", d.Nodes.OrderBy(n => n)) + "|" + string.Join(",", d.BackNodes.OrderBy(n => n)); }
            Interp.Facing = null;
            Check("union at the display eye: no level mesh - the plain union", At(0.75f) == "1,2,3,4,5|4,5", At(0.75f));
            Interp.Facing = fm5;
            int dropped0 = Interp.FacingDropped;
            a0 = Fn(f0, new[] { 1, 2, 3 }, null); a1 = Fn(f1, new[] { 3, 4, 5 }, new[] { 4, 5 });   // a new pair: the union is kept per pair
            Check("union at the display eye: before the eye reaches the planes nothing is dropped",
                At(0.25f) == "1,2,3,4,5|4,5" && Interp.FacingDropped == dropped0, At(0.25f));
            Check("union at the display eye: past the plane the one-sided polygon of the older tick is dropped, the two-sided one and the one both face are kept; "
                + "a polygon a tick drew from behind is kept within 1 unit behind its plane only",
                At(0.75f) == "2,3,4|4" && Interp.FacingDropped == dropped0 + 1, At(0.75f));
            Check("union at the display eye: half a unit behind, the polygon a tick drew from behind is kept (OccludeBsp's -1 <= dist), the other is not",
                At(0.505f) == "2,3,4,5|4,5", At(0.505f));
            Check("union at the display eye: the tick's own frame is untouched", ReferenceEquals(Interp.Frame(a0, a1, 1f, 1 / 60f), a1));
            // A tick that drew no world (the menu over the screen: Drawn null) next to one that did, either way round
            // (Steam Deck 2026-12-24: HP1 closed its menu and the window thread threw in UnionOf).
            {
                WorldFrame n0 = new(f0.Tick, f0.Label, f0.Actors, f0.Camera, f0.Audio, f0.Music, f0.Hud, f0.Particles, f0.LocalPlayerId);
                WorldFrame n1 = new(f1.Tick, f1.Label, f1.Actors, f1.Camera, f1.Audio, f1.Music, f1.Hud, f1.Particles, f1.LocalPlayerId);
                WorldFrame w1 = Fn(f1, new[] { 3, 4, 5 }, new[] { 4, 5 }), w0 = Fn(f0, new[] { 1, 2, 3 }, null);
                string leave = "", enter = "";
                try { leave = string.Join(",", Interp.Frame(n0, w1, 0.75f, 1 / 60f).Drawn[0].Nodes); } catch (Exception e) { leave = e.GetType().Name; }
                try { enter = Interp.Frame(w0, n1, 0.75f, 1 / 60f).Drawn is null ? "null" : "set"; } catch (Exception e) { enter = e.GetType().Name; }
                Check("union at the display eye: the older tick drew no world - the newer tick's own set", leave == "3,4,5", leave);
                Check("union at the display eye: the newer tick drew no world - no world", enter == "null", enter);
            }
            // The pair's kept union is made with one level's planes: the same two frames under other planes are another
            // pair (first planes none of the eyes cross, then fm5: the polygons must be dropped as for a new pair).
            {
                var flat = new Interp.NodePlanes { Normal = fm5.Normal, W = Enumerable.Repeat(-1000f, 6).ToArray(), BothSides = fm5.BothSides };
                a0 = Fn(f0, new[] { 1, 2, 3 }, null); a1 = Fn(f1, new[] { 3, 4, 5 }, new[] { 4, 5 });
                Interp.Facing = flat; string far = At(0.75f);
                Interp.Facing = fm5; string near = At(0.75f);
                Check("union at the display eye: the kept pair is not reused with another level's planes", far == "1,2,3,4,5|4,5" && near == "2,3,4|4", far + " / " + near);
            }
            // The display frames of one pair: the same set object while the same polygons are dropped, and a frame that
            // drops polygons allocates exactly what a frame that drops none does (the rest of Interp.Frame is the same work).
            {
                a0 = Fn(f0, new[] { 1, 2, 3 }, null); a1 = Fn(f1, new[] { 3, 4, 5 }, new[] { 4, 5 });
                long Bytes(float t, int n) { long b0 = GC.GetAllocatedBytesForCurrentThread(); for (int i = 0; i < n; i++) Interp.Frame(a0, a1, t, 1 / 60f); return GC.GetAllocatedBytesForCurrentThread() - b0; }
                var s1 = Interp.Frame(a0, a1, 0.75f, 1 / 60f).Drawn; var s2 = Interp.Frame(a0, a1, 0.505f, 1 / 60f).Drawn; var s3 = Interp.Frame(a0, a1, 0.8f, 1 / 60f).Drawn;
                Check("union at the display eye: one pair, the same polygons dropped - the same set; other polygons dropped - another",
                    ReferenceEquals(s1, s3) && !ReferenceEquals(s1, s2) && ReferenceEquals(s2, Interp.Frame(a0, a1, 0.505f, 1 / 60f).Drawn));
                Bytes(0.25f, 50); Bytes(0.75f, 50);
                int d0 = Interp.FacingDropped;
                long keep = Bytes(0.25f, 200), drop = Bytes(0.75f, 200);
                Check("union at the display eye: repeated display frames of one pair allocate nothing for the dropped polygons",
                    drop == keep && Interp.FacingDropped == d0 + 200, $"dropping {drop} bytes, not dropping {keep} bytes over 200 frames, dropped {Interp.FacingDropped - d0}");
                // a new pair with turning polygons costs what a new pair without the planes costs (Turning's lists are reused)
                WorldFrame[] pa = new WorldFrame[64], pb = new WorldFrame[64];
                long Pairs(Interp.NodePlanes planes)
                {
                    for (int i = 0; i < 64; i++) { pa[i] = Fn(f0, new[] { 1, 2, 3 }, null); pb[i] = Fn(f1, new[] { 3, 4, 5 }, new[] { 4, 5 }); }
                    Interp.Facing = planes;
                    long b0 = GC.GetAllocatedBytesForCurrentThread();
                    for (int i = 0; i < 64; i++) Interp.Frame(pa[i], pb[i], 0.25f, 1 / 60f);
                    return GC.GetAllocatedBytesForCurrentThread() - b0;
                }
                Pairs(null); Pairs(fm5);
                int p0 = Interp.FacingPairs;
                long plain = Pairs(null), turning = Pairs(fm5);
                // the pair's record holds the planes' reference either way; nothing else may differ
                Check("union at the display eye: a pair with turning polygons allocates what a pair without the planes does",
                    turning == plain && Interp.FacingPairs == p0 + 64, $"with planes {turning} bytes, without {plain} bytes over 64 pairs, pairs {Interp.FacingPairs - p0}");
            }
            // The rule against its statement, on random pairs: every display frame's set is the plain union (no planes)
            // without the one-sided polygons a tick's eye is not in front of, the display eye is not in front of, and
            // that are not within 1 unit behind it with a tick having drawn them from behind; order kept.
            {
                var rnd = new Random(151); int cases = 0, droppedCases = 0; string bad = "";
                for (int c = 0; c < 400 && bad.Length == 0; c++)
                {
                    int count = 24;
                    var pl = new Interp.NodePlanes { Normal = Enumerable.Repeat(new UEVector(-1, 0, 0), count).ToArray(),
                        W = Enumerable.Range(0, count).Select(_ => -(float)(rnd.NextDouble() * 120 - 10)).ToArray(),
                        BothSides = Enumerable.Range(0, count).Select(_ => rnd.Next(5) == 0).ToArray() };
                    int[] Pick() => Enumerable.Range(0, count + 2).Where(_ => rnd.Next(2) == 0).OrderBy(_ => rnd.Next()).ToArray();   // count, count + 1: no plane
                    int[] na = Pick(), nb = Pick(), ba = na.Where(_ => rnd.Next(3) == 0).ToArray(), bb = nb.Where(_ => rnd.Next(3) == 0).ToArray();
                    int[] wa = Pick().Except(na).ToArray(), wb = Pick().Except(nb).ToArray();
                    WorldFrame Fw(WorldFrame f, int[] nodes, int[] back, int[] sky) => new(f.Tick, f.Label, f.Actors, f.Camera, f.Audio, f.Music, f.Hud, f.Particles,
                        f.LocalPlayerId, drawn: new[] { new DrawnWorld(nodes, Array.Empty<ViewSource>(), sky, back) });
                    // the plain union from frames of its own, so the case does not lean on the pair's key
                    WorldFrame x0 = Fw(f0, na, ba, wa), x1 = Fw(f1, nb, bb, wb), y0 = Fw(f0, na, ba, wa), y1 = Fw(f1, nb, bb, wb);
                    foreach (float t in new[] { (float)rnd.NextDouble(), (float)rnd.NextDouble(), 0.5f })
                    {
                        Interp.Facing = null; DrawnWorld plain = Interp.Frame(y0, y1, t, 1 / 60f).Drawn[0];
                        Interp.Facing = pl; WorldFrame disp = Interp.Frame(x0, x1, t, 1 / 60f); DrawnWorld got = disp.Drawn[0];
                        float Dist(int n, UEVector o) => ((o.z * pl.Normal[n].z + o.y * pl.Normal[n].y) + o.x * pl.Normal[n].x) - pl.W[n];
                        bool Gone(int n) => n < count && !pl.BothSides[n] && (!(Dist(n, f0.Camera.Location) > 0f) || !(Dist(n, f1.Camera.Location) > 0f))
                            && !(Dist(n, disp.Camera.Location) > 0f) && !(-1f <= Dist(n, disp.Camera.Location) && (ba.Contains(n) || bb.Contains(n)));
                        cases++; if (plain.Nodes.Any(Gone)) droppedCases++;
                        if (!got.Nodes.SequenceEqual(plain.Nodes.Where(n => !Gone(n))) || !got.SkyWindows.SequenceEqual(plain.SkyWindows.Where(n => !Gone(n)))
                            || !got.BackNodes.SequenceEqual(plain.BackNodes.Where(n => !Gone(n))))
                            bad = $"case {c} t={t}: {string.Join(",", got.Nodes)} of {string.Join(",", plain.Nodes)}";
                    }
                }
                Check("union at the display eye: random pairs keep exactly what the rule states", bad.Length == 0 && droppedCases > 100, bad.Length > 0 ? bad : $"only {droppedCases} of {cases} cases dropped a polygon");
            }
            // FacingReport (the flash check's aid) on pairs with a tick that drew no world
            {
                WorldFrame n0 = new(f0.Tick, f0.Label, f0.Actors, f0.Camera, f0.Audio, f0.Music, f0.Hud, f0.Particles, f0.LocalPlayerId);
                WorldFrame n1 = new(f1.Tick, f1.Label, f1.Actors, f1.Camera, f1.Audio, f1.Music, f1.Hud, f1.Particles, f1.LocalPlayerId);
                WorldFrame w1 = Fn(f1, new[] { 3, 4, 5 }, new[] { 4, 5 }), w0 = Fn(f0, new[] { 1, 2, 3 }, null);
                Interp.Facing = fm5;
                string Report(WorldFrame p, WorldFrame c) { try { var f = Interp.Frame(p, c, 0.5f, 1 / 60f); return Interp.FacingReport(p, c, f.Camera.Location, 1000f); } catch (Exception e) { return e.GetType().Name; } }
                string r1 = Report(n0, w1), r2 = Report(w0, n1), r3 = Report(n0, n1), r4 = Report(w0, w1);
                Check("facing report: the older tick drew no world", r1.Contains(" n3(") && r1.Contains("c"), r1);
                Check("facing report: the newer tick drew no world", r2.StartsWith("facing:") && !r2.Contains(" n1("), r2);
                Check("facing report: neither tick drew a world", r3.StartsWith("facing:"), r3);
                Check("facing report: both ticks drew a world", r4.Contains(" n1(") && r4.Contains("B)"), r4);
            }
            Interp.Facing = null;
        }
        // Frame mesh vertices (WorldFrame.MeshPoses) come from the current tick: without them the frontend draws no mesh at all.
        Check("display frame carries MeshPoses", ReferenceEquals(fm.MeshPoses, f1.MeshPoses) && fm.MeshPoses.Count == 1, $"{fm.MeshPoses.Count}");
        Check("α = 1 — the same frame", ReferenceEquals(Interp.Frame(f0, f1, 1f, 1 / 60f), f1));
        // Core's view cut mark: the pair's frames take the newer tick's view at any α; a frame whose view did not is counted
        var fcut = new WorldFrame(2, "b", Array.Empty<ActorSnapshot>(), c1.WithCut(1), Array.Empty<AudioCommand>(), default, Array.Empty<HudCommand>(), parts, 3);
        Check("view cut: the marked pair's camera is the newer tick's at any α", Interp.Frame(f0, fcut, 0.5f, 1 / 60f).Camera.Location.x == c1.Location.x);
        int blended0 = Interp.ViewCuts.Blended, cutFrames0 = Interp.ViewCuts.CutFrames;
        var midCut = Interp.Frame(f0, fcut, 0.5f, 1 / 60f);
        Interp.ViewCuts.Frame(f0, fcut, midCut); Interp.ViewCuts.Frame(f0, f1, Interp.Frame(f0, f1, 0.5f, 1 / 60f));
        Check("view cut: a marked pair's frame between the ticks has the newer view and is not counted as blended; an unmarked pair is not counted at all",
            Interp.ViewCuts.Blended == blended0 && Interp.ViewCuts.CutFrames == cutFrames0 + 1);
        Check("view cut: only the view is cut - the marked pair's frame between the ticks is not the newer tick's frame (particles still move)", !ReferenceEquals(midCut, fcut));
        Interp.ViewCuts.Frame(f0, fcut, Interp.Frame(f0, f1, 0.5f, 1 / 60f));
        Check("view cut: a frame whose view is between the two ticks of a marked pair is counted", Interp.ViewCuts.Blended == blended0 + 1);
        int marked0 = Interp.ViewCuts.Marked, inside0 = Interp.ViewCuts.Inside, fallback0 = Interp.ViewCuts.Fallback;
        Interp.ViewCuts.Pair(f0, fcut);
        Check("view cut: a marked pair inside the thresholds is counted as such", Interp.ViewCuts.Marked == marked0 + 1 && Interp.ViewCuts.Inside == inside0 + 1 && Interp.ViewCuts.Fallback == fallback0);
        Interp.ViewCuts.Pair(fcut, new WorldFrame(3, "c", Array.Empty<ActorSnapshot>(), new CameraSnapshot(true, 7, new UEVector(900, 0, 0), default, 80f, true, cut: 1), Array.Empty<AudioCommand>(), default, Array.Empty<HudCommand>(), parts, 3));
        Check("view cut: an unmarked jump over the thresholds is a fallback use", Interp.ViewCuts.Marked == marked0 + 1 && Interp.ViewCuts.Fallback == fallback0 + 1);
        // Every WorldFrame field the display frame does not interpolate is the current tick's (review 2026-11-09: CanvasScale
        // was dropped, the HUD drew at scale 1 between ticks). Fields are enumerated: a new field must be set here and carried.
        var fx = new WorldFrame(f1.Tick, f1.Label, new ActorSnapshot[0], f1.Camera, new AudioCommand[0], new MusicState(true, "Song", 1, 2, 3, true, 50),
            new HudCommand[0], f1.Particles, 4, new LevelAmbientState(1, 2, 3), f1.HighDetailActors, new DecalInstance[0],
            f1.Paused, new ViewFlashState(1, 2, 3, 4), f1.DrawWorld, f1.Reverb, f1.Views, f1.MeshPoses,
            new[] { 9 }, new UEGalaxyAudio.Playback[0], 5, new ActorViewSets(new Dictionary<int, int>(), new List<int[]>()),
            new CoronaInstance[0], f1.EnhancedVisuals, f1.Drawn, f1.DrawnTextures, new[] { 4 }, 0.25f, new[] { new[] { 1 } }, 3,
            new Dictionary<string, string> { ["P.A00"] = "P.A01" }, pointerTracing: true, playerControl: true, pointerTracePoint: new TracePoint(true, 0.25f, -0.5f));
        var fxm = Interp.Frame(f0, fx, 0.5f, 1 / 60f);
        var bare = new WorldFrame(0, null, null, default, null, default, null, null, 0);
        var lerped = new HashSet<string> { "Camera", "Particles", "Views", "Drawn", "DrawnTextures" };
        var fields = typeof(WorldFrame).GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance)
            .Where(fi => !lerped.Contains(fi.Name)).ToList();
        // The fixture gives every compared field a value other than the constructor default and the previous tick's: a field
        // equal to either (or a new field nobody set here) would compare equal even if Interp.Frame dropped it or read prev.
        var unset = fields.Where(fi => Equals(fi.GetValue(fx), fi.GetValue(bare)) || Equals(fi.GetValue(fx), fi.GetValue(f0)))
            .Select(fi => fi.Name).ToList();
        Check("display frame fixture sets every field", unset.Count == 0, string.Join(",", unset));
        var lost = fields.Where(fi => !Equals(fi.GetValue(fxm), fi.GetValue(fx))).Select(fi => fi.Name).ToList();
        Check("display frame carries every non-interpolated field", !ReferenceEquals(fxm, fx) && lost.Count == 0, string.Join(",", lost));
        // The window thread's copy of the tick frame (Interp.Detach) carries every field but its own actor list.
        var fdet = Interp.Detach(fx, new List<ActorSnapshot>());
        var lostDet = fields.Where(fi => fi.Name != "Actors" && !Equals(fi.GetValue(fdet), fi.GetValue(fx))).Select(fi => fi.Name).ToList();
        Check("detached tick frame carries every field", lostDet.Count == 0, string.Join(",", lostDet));
        // ... and its actor list is the frame's, in a reused buffer that was longer or shorter before
        static ActorSnapshot Snap(int id)
        {
            object o = default(ActorSnapshot);
            typeof(ActorSnapshot).GetField("ObjectId").SetValue(o, id); typeof(ActorSnapshot).GetField("Class").SetValue(o, "C" + id);
            return (ActorSnapshot)o;
        }
        var five = Enumerable.Range(1, 5).Select(Snap).ToList();
        var fa = new WorldFrame(7, "a", five, f1.Camera, Array.Empty<AudioCommand>(), default, Array.Empty<HudCommand>(), parts, 3);
        var longer = Enumerable.Range(10, 9).Select(Snap).ToList(); var shorter = new List<ActorSnapshot> { Snap(20) };
        bool SameActors(List<ActorSnapshot> buf) => ReferenceEquals(Interp.Detach(fa, buf).Actors, buf) && buf.Count == 5 && buf.Select((x, k) => x.ObjectId == k + 1 && x.Class == "C" + (k + 1)).All(x => x);
        Check("detached tick frame: the frame's actors in a reused buffer", SameActors(longer) && SameActors(shorter) && SameActors(new List<ActorSnapshot>()));

        // Window title (D-77): fps/timings only with --perf-title; a plain launch keeps the plain title.
        Check("perf title off by default", !FramePacer.PerfTitleFromArgs(new string[0]) && !FramePacer.PerfTitleFromArgs(new[] { "--root", "x", "--map", "Lev_Tut1" }));
        Check("perf title flag", FramePacer.PerfTitleFromArgs(new[] { "--root", "x", "--perf-title" }));
        Check("no fps in the title without the flag", FramePacer.PerfTitle(false, 60, 60, 5, 5, "") is null);
        Check("fps in the title with the flag", FramePacer.PerfTitle(true, 60, 60, 5, 5, "")?.Contains(" fps") == true);

        // ── the Core thread's awake wait: StayAwake ──
        static bool Awake(StayAwake s, double ms) { for (int i = 0; i < StayAwake.Window; i++) s.Book(ms); return s.On; }
        var sa = new StayAwake();
        Check("awake: light ticks sleep", !Awake(sa, 6) && !Awake(sa, 8));
        Check("awake: heavy ticks stay awake, also when that made them shorter", Awake(sa, 9) && Awake(sa, 6));
        Check("awake: light ticks sleep again", !Awake(sa, 5));
        for (int i = 0; i < StayAwake.Window; i++) sa.Book(500);
        Check("awake: loads are not counted", !sa.On);

        // ── automatic logic rate: AutoLogicRate ──
        static double? Win(AutoLogicRate r, double ms) { for (int i = 0; i < AutoLogicRate.Window; i++) r.Book(ms, false); return r.Judge(); }
        var ar = new AutoLogicRate();
        Check("auto rate: a level's first window is not judged", Win(ar, 16) is null && ar.Hz == 60);
        Check("auto rate: one heavy window keeps 60", Win(ar, 15) is null && ar.Hz == 60);
        Check("auto rate: a window at 14 ms or less breaks the row", Win(ar, 14) is null && Win(ar, 15) is null && ar.Hz == 60);
        Check("auto rate: the second heavy window in a row gives 30", Win(ar, 15) is 15.0 && ar.Hz == 30);
        Check("auto rate: 12 ms stays at 30", Win(ar, 12) is null && ar.Hz == 30);
        Check("auto rate: under 12 ms returns to 60 at once", Win(ar, 11.5) is 11.5 && ar.Hz == 60);
        Win(ar, 15); ar.LevelStarted();
        Check("auto rate: a new level forgets the heavy window and is cold again", Win(ar, 20) is null && Win(ar, 20) is null && ar.Hz == 60);
        Check("auto rate: a slow machine still gets 30", Win(ar, 20) is 20.0 && ar.Hz == 30);
        ar.LevelStarted();
        Check("auto rate: a new level keeps the rate", Win(ar, 5) is null && ar.Hz == 30 && Win(ar, 5) is 5.0 && ar.Hz == 60);
        for (int i = 0; i < 119; i++) ar.Book(50, false);
        ar.Book(50, true); ar.Book(50, false);
        Check("auto rate: a menu tick restarts the window", ar.Judge() is null);
        for (int i = 0; i < 118; i++) ar.Book(5, false);
        ar.Book(500, false);
        Check("auto rate: ticks over 100 ms are not counted", ar.Judge() is null);

        Console.WriteLine($"PacingTests: {_pass} passed, {_fail} failed");
        return _fail == 0 ? 0 : 1;
    }
}
