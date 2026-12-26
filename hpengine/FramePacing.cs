// LOGIC AT 60, RENDERING AT THE DISPLAY'S RATE (NOT ORIGINAL; logic always at 60).
//
// Why: above 128 fps the original's fire freezes (particle float Age), above 200 the game outruns the clock
// (0.005 clamp in ULevel::Tick), and it is unknown where else logic depends on the rate. So the game (Core tick)
// runs 60 times per second on its own thread, and every frame is a display frame between two finished ticks: the shown
// state is lerp(older tick, newer tick, α) at the game time one logic step plus a tick budget back (Shown) - at every
// display rate, the logic's own included (DECISIONS 2026-12-23 "A frame never waits for a tick"). Presentation only:
// nothing is written to Core.
//
// Interpolated: camera and level clock (here), skeleton and wand poses (ActorBuilder), movers (SdlMovers),
// particles (by Core identity; newborns shifted back along velocity), decals (shifted with their own record,
// Interp.Decals), sprite tiles (actor Location, SpriteBuilder.Alpha), canvas items (Interp.Hud). Audit of every category:
// hpengine/tests/InterpAuditTests.
using HP1.UEScript;

namespace HPEngine
{
    public sealed class FramePacer
    {
        // Draw rate for the pacer: the monitor rate, no cap (interpolation is always on, no menu item); 0 (no interpolation)
        // when [HPEngine] SmoothMotion=False. The 120 cap (2026-10-15, "should anything ever tie to the draw rate") was
        // removed 2026-11-28: audit/draw_rate_judge.sh runs the same session at 60/120/144/240 Hz drawing and Core's output
        // (tick and world digests, every Core frame's audio, particles, texture frames, HUD, mixed samples, saves) is
        // byte-identical. The fire freeze (128) and the 0.005 s clamp (200) are logic-rate limits, and logic stays at 60.
        public static double DrawHz(double displayHz, bool smooth) => smooth ? displayHz : 0;

        // Window title with fps and Core/frame timings — only with the launch flag --perf-title (no developer tools for the player, D-77); otherwise null and the window keeps its plain title.
        // The plain title the window is created with (SdlRenderer) and keeps without --perf-title: Core's
        // UELocalization.ViewportCaption, as WinDrv.
        public static bool PerfTitleFromArgs(string[] args) => Array.IndexOf(args, "--perf-title") >= 0;
        public static string PerfTitle(bool enabled, double fps, double logicHz, double coreMs, double frameMs, string suffix)
            => enabled ? $"HPEngine — {fps:F0} fps (logic {logicHz:F0}), Core tick {coreMs:F1} ms, frame {frameMs:F1} ms{suffix}" : null;

        public readonly double LogicStep;    // 1 / 60 (or --fps)
        public readonly double RenderStep;   // 1 / the display's rate while interpolating; else LogicStep
        double _last = double.NegativeInfinity, _prev = double.NegativeInfinity, _lastRender = double.NegativeInfinity;

        // everyRate (the window's Core thread, DECISIONS 2026-12-23 "A frame never waits for a tick"): frames are drawn at the
        // display's rate and interpolated whatever that rate is - also at the logic's own rate and below it. false
        // (--single-thread: the tick and the frame share a thread, so the frame is the tick's): only a faster display.
        public FramePacer(double logicHz, double displayHz, bool everyRate = true)
        {
            if (!(logicHz > 0)) throw new ArgumentOutOfRangeException(nameof(logicHz));
            LogicStep = 1.0 / logicHz;
            Interpolates = displayHz > 0 && (everyRate || displayHz > logicHz);
            RenderStep = Interpolates ? 1.0 / displayHz : LogicStep;
        }

        // A pacer rebuilt for a new draw rate (window moved to another monitor, mode change) continues the previous one's
        // clock: otherwise the next tick would come at once, off the 60 Hz grid, and the first frame after it would not interpolate.
        public FramePacer(double logicHz, double displayHz, FramePacer previous, bool everyRate = true) : this(logicHz, displayHz, everyRate)
        {
            if (previous is null) return;
            _last = previous._last; _prev = previous._prev; _lastRender = previous._lastRender;
        }

        // Frames are display frames between ticks (false: [HPEngine] SmoothMotion=False or no display rate - a frame per tick).
        public readonly bool Interpolates;

        public bool LogicDue(double now) => now - _last >= LogicStep;
        // Ticks keep a fixed 60 Hz grid (author 2026-12-18, option A of issue #21): the next tick is due a LogicStep after the
        // previous one was DUE, not after it was posted. Restarting at the late `now` added each wake's lateness (and a frame
        // draw the tick waited behind) to every step: 58.4-59.0 ticks/s asked 60. The tick's dt is the difference of the ticks' grid
        // times (HPEngineProgram, LastTick; DECISIONS 2026-12-22): frames show the ticks at those times. More
        // than a step late (a load, a hold, a GC) restarts the grid at `now`: no catch-up ticks.
        public double LastTick => _last;   // the grid time of the last tick
        public void LogicDone(double now) { _prev = _last; _last = now - _last < 2 * LogicStep ? _last + LogicStep : now; }

        public bool RenderDue(double now) => now - _lastRender >= RenderStep;
        // Seconds past the frame's due time (a measurement: PlayBudget's `late`).
        public double RenderLate(double now) => double.IsNegativeInfinity(_lastRender) ? 0 : Math.Max(0, now - _lastRender - RenderStep);
        // THE FRAME GRID. A frame's time is a point of a grid of RenderStep (plus Slack of it), not the moment the loop got
        // to draw it: the display shows frames a refresh apart whenever the loop woke, so the time a frame interpolates at
        // (Shown) advances by whole steps. A wake's lateness or the tick hand-off before the draw then do not move the
        // picture's time (they did: Alpha(now)). Not interpolating, a frame belongs to its tick and its time is `now`.
        // THE GRID YIELDS: a frame half a step late or more restarts the grid at its own `now` (as until 1.4.5; DECISIONS
        // 2026-12-25 "the frame grid yields again"). What makes a frame that late in steady play is the swapchain: the
        // acquire of the frame before it was held to a refresh, or past one. The frame after it is then drawn in step with
        // that refresh, and so are the frames of a full queue, each right after the refresh that let the one before it
        // through; the full queue's run of long waits is what TakeFull counts. 1.5.0 kept the grid's own phase instead (a
        // late frame took the nearest grid point): on a 120 Hz MacBook Pro the window thread then stayed in held acquires for
        // whole sessions, 107 frames a second of 120 (issue #21).
        // The grid is Slack slower than the refresh so that it never runs ahead of the display and fills the VSYNC swapchain
        // (1.4.0, issue #21); a queue that is full anyway is emptied by `held` (PresentClock.TakeFull): the next frame waits
        // one step more, once, so one queued frame leaves unreplaced.
        // HPENGINE_TEST_SLACK=<fraction> (a test hook, inert unset; printed by "[Pace] logic ..."): another Slack for one session,
        // to tell whether the swapchain's holds follow the grid's slip against the display (one refresh per 1 / Slack frames).
        public static readonly double Slack = double.TryParse(Environment.GetEnvironmentVariable("HPENGINE_TEST_SLACK"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double sl) && sl >= 0 && sl <= 0.01 ? sl : DefaultSlack;
        public const double DefaultSlack = 0.0005;
        public double FrameTime(double now)
        {
            if (!Interpolates || double.IsNegativeInfinity(_lastRender)) return now;
            double due = _lastRender + RenderStep * (1 + Slack);
            return now - due < RenderStep / 2 ? due : now;
        }
        // The grid time of the next frame to be drawn: the due one's, else the point after the last frame's.
        public double NextFrameTime(double now) => !Interpolates || RenderDue(now) ? FrameTime(now) : _lastRender + RenderStep * (1 + Slack);
        public void RenderDone(double now, bool held = false)
        {
            _lastRender = FrameTime(now);
            if (held && Interpolates) _lastRender += RenderStep;
        }

        // Draw a frame now? Interpolating: on the frame grid, whatever the Core thread does - a frame never waits for a tick
        // and a tick alone does not force a frame (at 90 Hz the ticks between monitor steps added frames: 120 a second,
        // 11.1/5.6 ms apart, seen on a Steam Deck). Not interpolating: one frame per tick, when the tick is taken.
        public bool DrawNow(double now, bool ticked) => Interpolates ? RenderDue(now) : ticked;

        // --single-thread only (the tick and the frame share the thread; the Core thread's frames use Shown): the display
        // fraction between the previous and current tick, 0 = previous tick, 1 = current.
        public float Alpha(double now)
        {
            if (!Interpolates || double.IsNegativeInfinity(_prev)) return 1f;
            double span = _last - _prev;
            if (!(span > 0)) return 1f;
            double a = (now - _last) / span;
            return a <= 0 ? 0f : a >= 1 ? 1f : (float)a;
        }

        // How long to sleep until the next event (logic tick or frame). logic false: no tick can start now (the Core thread is
        // still running one), only a frame is awaited. frame false: no frame can be drawn now (Core's synchronous presentation
        // holds the window, or a frame per tick). Neither: +infinity (the caller waits for the Core thread's signal).
        public double SleepUntil(double now, bool logic = true, bool frame = true)
            => Math.Min(logic ? _last + LogicStep : double.PositiveInfinity,
                        frame && Interpolates ? _lastRender + RenderStep : double.PositiveInfinity) - now;
    }

    // THE PRESENTATION DELAY (NOT ORIGINAL; DECISIONS 2026-12-23 "A frame never waits for a tick"; all three games). The
    // display shows the game a delay back, so that the two ticks a frame lies between are both finished when it is drawn.
    // The delay follows what the ticks needed: each tick says how long after the older state's time it was there (Need);
    // the target is a high quantile of the last Window needs plus Margin, and the delay moves to it by at most Up / Down per
    // display frame, so that a change is a small change of the shown time's speed, never a step. Down only past Deadband
    // (the quantile's own noise must not make the delay breathe). [Min, Max] bound it.
    public sealed class PresentDelay
    {
        public const double LagUp = 0.0005, LagDown = 0.0002;   // HP3's values since 2026-12-17; HP1/HP2 take the same
        public const int MinNeeds = 8;
        readonly double[] _needs, _sorted; int _n, _at, _hold; bool _dirty; double _target = double.NaN;
        public readonly double Quantile, Margin, Up, Down, Deadband;
        public double Min = 0, Max = double.PositiveInfinity;
        public double Value = double.NaN;   // NaN: not started (the caller sets the first value)
        public PresentDelay(int window, double quantile, double margin, double up = LagUp, double down = LagDown, double deadband = 0)
        { _needs = new double[window]; _sorted = new double[window]; Quantile = quantile; Margin = margin; Up = up; Down = down; Deadband = deadband; }
        public void Need(double seconds) { _needs[_at] = seconds; _at = (_at + 1) % _needs.Length; if (_n < _needs.Length) _n++; _dirty = true; }
        public void Forget() { _n = _at = 0; _dirty = false; _target = double.NaN; }
        // NaN until MinNeeds needs are known
        public double Target
        {
            get
            {
                if (_dirty)
                {
                    _dirty = false;
                    if (_n < MinNeeds) _target = double.NaN;
                    else { Array.Copy(_needs, _sorted, _n); Array.Sort(_sorted, 0, _n); _target = _sorted[Math.Min(_n - 1, (int)(Quantile * _n))] + Margin; }
                }
                return Math.Clamp(_target, Min, Max);
            }
        }
        // once per display frame
        public double Step()
        {
            double t = Target;
            if (double.IsNaN(t) || double.IsNaN(Value)) return Value;
            double d = t - Value;
            if (_hold > 0 && d < 0) { _hold--; return Value; }
            if (d > 0 || d < -Deadband) Value += Math.Clamp(d, -Down, Up);
            return Value;
        }
        // the value does not go down for the next `frames` display frames (it was just raised for a reason the needs do not show yet)
        public void HoldDown(int frames) => _hold = frames;
    }

    // WHAT A DISPLAY FRAME SHOWS (HP1 / HP2 with the Core thread; NOT ORIGINAL, DECISIONS 2026-12-23 "A frame never waits
    // for a tick"). The window holds the two newest finished ticks it took, each with the time of its place on the tick
    // grid (FramePacer.LastTick when it was posted). A frame of grid time t (FramePacer.FrameTime) shows the game time
    // t - Delay, between those two. Delay = one logic step + a budget for the tick: a frame needs the tick whose time lies
    // AFTER its game time, and with the step alone that tick would be needed the moment it starts. The budget follows the
    // ticks (PresentDelay: the 99th percentile of the last Window ticks' time to be ready, plus Margin), between MinBudget
    // and one step: the window holds two states, so a tick must be taken before the next is posted. A tick that comes
    // later than the delay allows is an UNDERRUN: the frames show the newest state until it is there (nothing the game
    // did not compute is drawn), counted with how late, and the delay takes the lateness (Underrun, Posted).
    // The next tick's state is taken when the shown time reaches the newer state's (TakeNow), not when the next tick is
    // posted: the hand-off is then off the post's path.
    public sealed class Shown
    {
        public const double MinBudget = 0.002, Margin = 0.001, Quantile = 0.99, Deadband = 0.0005;
        public const double Late = 0.0001;   // a frame's game time this far past the newest state is an underrun
        public const int Window = 240;
        // up as slowly as down: a tick that does come late raises the delay at once by its lateness (Underrun)
        public readonly PresentDelay Delay = new(Window, Quantile, Margin, up: PresentDelay.LagDown, deadband: Deadband);
        double _t0 = double.NaN, _t1 = double.NaN, _step;
        public Shown(double logicStep) { Rate(logicStep); Delay.Value = Delay.Max; }
        // the logic rate (60, or the automatic 30): the delay's bounds; the needs of the other rate are forgotten
        public void Rate(double logicStep)
        {
            if (_step == logicStep) return;
            _step = logicStep;
            Delay.Min = logicStep + MinBudget; Delay.Max = 2 * logicStep; Delay.Forget();
            Delay.Value = Delay.Max;
        }
        // A tick was posted at `now`, `grid` its time on the tick grid. The finished tick before it had to be taken for
        // this post, and with it the older of the two held states was dropped: the state of two posts back had to be
        // reached by now, so the delay may be `now` minus that state's time and no more. With ticks on time that is two
        // steps (the target's bound); it is more while the posts run late: FramePacer.LogicDone keeps the grid while a
        // post is under a step late (ticks a little over the step fall behind their grid times, each a little more), and
        // restarts it at the post's own time when it is later (ticks of 25 ms: the states are 25 ms apart, the bound 50).
        double _p1 = double.NaN, _p2 = double.NaN;
        public void Posted(double now, double grid)
        {
            if (!double.IsNaN(_p2)) Delay.Value = Math.Min(Delay.Value, Math.Max(now - _p2, 2 * _step));
            _p2 = _p1; _p1 = grid;
        }
        // A tick's state was taken: `at` its grid time. cut: nothing to interpolate from (a new scene, the first frame).
        public void Took(double at, bool cut) { _t0 = cut ? double.NaN : _t1; _t1 = at; }
        // The tick after the newer state is finished and could be taken, at `now`: what the delay had to be for it
        public void Ready(double now) { if (!double.IsNaN(_t1)) Delay.Need(Math.Clamp(now - _t1, Delay.Min, 3 * _step)); }
        // A frame step was left out to empty the swapchain's queue (FramePacer.RenderDone held): the frames after it are
        // shown a step sooner than their time says, so the delay takes the step and gives it back at its own pace.
        public void Skipped(double renderStep) => Delay.Value = Math.Max(Delay.Value, Math.Min(Delay.Value + renderStep, Delay.Max));
        // UNDERRUN POLICY. A frame's game time was `late` past the newest state (Alpha): the frame holds that state - it never
        // draws ahead of what the game computed - and the delay takes the lateness, so that when the tick arrives the shown
        // time goes on from where it stood instead of jumping forward to catch up. Over two steps that is still inside what
        // two held states allow: the tick the frame lacks is running, so the post after it will be at least that late
        // (Posted takes back what a post did not need). Three steps at most: after one long stall the shown time is not
        // left far behind. The delay stays raised for
        // HoldFrames frames and then returns to its target at its own pace: ticks that each run a little over the step
        // (a Steam Deck in a heavy HP2 hall) would otherwise underrun at every tick.
        public const int HoldFrames = 120;
        public void Underrun(double late) { Delay.Value = Math.Min(Delay.Value + late, 3 * _step); Delay.HoldDown(HoldFrames); }
        // The shown time at `t` has reached the newer state: the next tick's state is wanted. In: seconds until then.
        public bool TakeDue(double t) => double.IsNaN(_t1) || t - Delay.Value >= _t1;
        public double TakeIn(double now) => double.IsNaN(_t1) ? 0 : _t1 + Delay.Value - now;
        // Take the finished tick's state now? When the clock's shown time has reached the newer state, or the frame about
        // to be drawn needs it - and only if the next frame to be drawn (grid time nextFrame) is past the newer state too:
        // a frame that is drawn late still shows its own grid time, between the two states it was due in.
        public bool TakeNow(double now, double nextFrame, bool frameDue) => TakeDue(nextFrame) && (frameDue || TakeDue(now));
        // The frame of grid time t: the fraction between the older state (0) and the newer (1). game: the game time it
        // shows; late: seconds its game time is past the newer state (an underrun when the next tick could not be taken).
        public float Alpha(double t, out double game, out double late)
        {
            double g = t - Delay.Value;
            late = double.IsNaN(_t1) ? 0 : Math.Max(0, g - _t1);
            if (double.IsNaN(_t0) || !(_t1 > _t0)) { game = double.IsNaN(_t1) ? g : _t1; return 1f; }
            game = Math.Clamp(g, _t0, _t1);
            return (float)Math.Clamp((g - _t0) / (_t1 - _t0), 0, 1);
        }
    }

    // HPENGINE_TEST_VSYNC=<Hz> (a test hook for hidden runs, which have no swapchain; inert unset): a model of a VSYNC swapchain
    // as a queue. The display takes one queued frame per refresh; a refresh that finds none shows the previous frame again
    // (Empty: what the player sees as a repeated frame). A frame presented while Depth frames wait is held until the next
    // refresh (the acquire's wait, which the window loop then sees as on a display). A model: the real compositor is not it.
    // Miss (HPENGINE_TEST_VSYNC_MISS=<n>, 0: none): the queue is full when the run starts, and of the refreshes a held
    // present waits for, every n-th frees nothing, so that present waits a refresh more - what a 120 Hz MacBook Pro's run
    // log shows of its display while the queue is full (issue #21, 1.5.1: one acquire in ten held for two refreshes; why
    // the display does it is not known).
    public sealed class VsyncModel
    {
        public const int Depth = 2;   // CAMetalLayer: three drawables, one of them on the screen
        public static readonly double TestHz = double.TryParse(Environment.GetEnvironmentVariable("HPENGINE_TEST_VSYNC"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double hz) ? hz : 0;
        public static readonly int TestMiss = int.TryParse(Environment.GetEnvironmentVariable("HPENGINE_TEST_VSYNC_MISS"), out int miss) ? miss : 0;
        readonly double _step; double _next = double.NaN; int _queued, _waited;
        public int Empty, Held, Miss;
        public double LastShown;   // the refresh the last presented frame is shown at
        public VsyncModel(double hz) { _step = 1.0 / hz; }
        void Advance(double now)
        {
            for (; _next <= now; _next += _step) { if (_queued > 0) _queued--; else Empty++; }
        }
        // The seconds the acquire of a frame presented at `now` waits.
        public double Present(double now)
        {
            if (double.IsNaN(_next)) { _next = now + _step / 2; if (Miss > 0) _queued = Depth; }
            Advance(now);
            double wait = 0;
            if (_queued >= Depth)
            {
                if (Miss > 0 && ++_waited % Miss == 0) _next += _step;
                wait = _next - now; Advance(_next); Held++;
            }
            LastShown = _next + _queued * _step;
            _queued++;
            return wait;
        }
    }

    // Run log, Windows only: the timer period the process's timed waits are rounded up to (NtQueryTimerResolution, 100 ns units).
    // SDL asks for 1 ms at its start (timeBeginPeriod(1), SDL_HINT_TIMER_RESOLUTION's default); the system default is 15.6 ms,
    // and Windows 11 may ignore the request for a window that is minimized or fully covered. Measured in a Windows 11 VM
    // 2026-12-22 (DECISIONS): 1.000 ms from the first frame to the exit in hidden runs of the three games.
    public static class WindowsTimer
    {
        [System.Runtime.InteropServices.DllImport("ntdll.dll")]
        static extern int NtQueryTimerResolution(out uint coarsest, out uint finest, out uint current);
        public static void Log(string tag)
        {
            if (!OperatingSystem.IsWindows()) return;
            try
            {
                if (NtQueryTimerResolution(out _, out _, out uint current) == 0)
                    Console.WriteLine(FormattableString.Invariant($"{tag} Windows timer period {current / 10000.0:F3} ms"));
            }
            catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { }
        }
    }

    // Whether the Core thread waits for its next tick awake (scheduling only, NOT ORIGINAL). A thread that sleeps between paced
    // ticks lets the processor choose a low clock: the Steam Deck (amd-pstate, balance_performance) ran it at 2.3 of 3.5 GHz.
    // Awake the same ticks take 20-25 % less for ~1.7 W, so only while they are heavy: on over a mean of 8 ms, off under 5.5
    // (a tick just over 8 asleep is ~6 awake). Loads (over 100 ms) are not counted.
    public sealed class StayAwake
    {
        public const int Window = 30;
        public const double LimitMs = 40;   // the longest awake wait: a window that posts nothing (hidden, blocked) lets it sleep
        public bool On { get; private set; }
        int _n; double _ms;
        public void Book(double ms)
        {
            if (ms > 100) return;
            _ms += ms;
            if (++_n < Window) return;
            double mean = _ms / _n; _n = 0; _ms = 0;
            On = mean > 8.0 || On && mean >= 5.5;
        }
    }

    // The automatic logic rate of HP1 / HP2 (NOT ORIGINAL; [HPEngine] LogicHz unset): 60 Hz, or 30 on a machine whose Core tick
    // does not fit 1/60 s. Judged on the mean tick of a window. Two windows in a row over 14 ms are needed to leave 60, one under
    // 12 to return. Not counted: a level's first window (Steam Deck, HP2 hubs 2026-12-22: 15-16 ms in the first 120 ticks, cold
    // caches, 11-14 after; that window alone put every hub at 30 Hz, and 12 was then never reached), ticks over 100 ms (loading, a
    // GC), and ticks posted with a menu shown (issue #21: HP1's options page cost 35-55 ms a tick on a fast Mac).
    public sealed class AutoLogicRate
    {
        public const int Window = 120;
        public int Hz { get; private set; } = 60;
        int _ticks, _heavy; double _ms; bool _cold = true;

        public void LevelStarted() { Restart(); _heavy = 0; _cold = true; }
        void Restart() { _ticks = 0; _ms = 0; }

        public void Book(double ms, bool menu)
        {
            if (menu) Restart();
            else if (ms <= 100) { _ms += ms; _ticks++; }
        }

        // The mean tick when the rate has just changed, else null.
        public double? Judge()
        {
            if (_ticks < Window) return null;
            double mean = _ms / _ticks;
            Restart();
            if (_cold) { _cold = false; return null; }
            _heavy = mean > 14.0 ? _heavy + 1 : 0;
            int next = Hz == 60 ? (_heavy >= 2 ? 30 : 60) : mean < 12.0 ? 60 : 30;
            if (next == Hz) return null;
            Hz = next;
            return mean;
        }
    }

    // PRESENT RATE (NOT ORIGINAL; render scheduling only, CLAUDE.md §1). The display mode's refresh is not always the rate
    // frames reach the screen: in Steam Deck Game Mode with the 60 Hz limit SDL reports the panel's 90 Hz while gamescope
    // presents 60, and 90 interpolated frames on 60 refreshes judder 3:2 (author 2026-12-12); a macOS 144 Hz mode was seen
    // presenting 120. The window swapchain is VSYNC (FIFO, SdlRenderer.Create): when the pacer asks for frames faster than
    // they are presented, the swapchain holds the window thread (SdlRenderer.RenderToWindow times the acquire), and the gap
    // between two consecutive held acquires is one presented frame. Over the last Samples gaps, if they are regular (middle
    // half within Regular), their trimmed mean is the present rate (Hz) when it is below the rate the pacer asks (Asked) by
    // more than Change: a rate near the asked one is the pacer's own cadence (Metal's acquire waits ~1 ms even when the
    // display keeps up), not a limit, and must not creep the rate down. Irregular gaps (a GPU-bound stretch: whole refreshes missed) are not a
    // rate. Once the pacer draws at the measured rate it is no longer held, so the rate stays until a display event drops it
    // (HPEngineProgram.DisplayEvent); a slower presentation later is held and measured again. NOT measured: a presentation
    // that gets faster without a display event (Steam's limit raised in game) — the window keeps the lower rate until the
    // next display event or start. The pacer never runs ahead on purpose: a held window thread posts Core ticks late.
    public sealed class PresentClock
    {
        public const int Samples = 32;
        public const double Held = 0.0003, Change = 0.03, Regular = 1.05;
        readonly double[] _gaps = new double[Samples], _sorted = new double[Samples];
        int _n;
        double _lastHeld = double.NaN;
        public double Hz { get; private set; }   // 0: not measured
        public double LastWait { get; private set; }   // seconds the last acquire waited (--frame-trace acq=)
        public double LastFence;   // seconds of it spent waiting for the GPU (SdlRenderer.RenderToWindow); the rest: for the display
        public double Asked;   // the pacer's draw rate (1 / FramePacer.RenderStep), set by the window loop

        public void Acquired(double start, double end)
        {
            LastWait = end - start;
            Log(start, end);
            if (end - start < Held)
            {
                _lastHeld = double.NaN;
                return;
            }
            if (!double.IsNaN(_lastHeld) && end > _lastHeld)
            {
                _gaps[_n++ % Samples] = end - _lastHeld;
                if (_n >= Samples)
                {
                    Array.Copy(_gaps, _sorted, Samples);
                    Array.Sort(_sorted);
                    if (_sorted[Samples * 3 / 4] > _sorted[Samples / 4] * Regular) { _lastHeld = end; return; }
                    double sum = 0;
                    for (int k = Samples / 4; k < Samples * 3 / 4; k++) sum += _sorted[k];
                    double hz = (Samples / 2) / sum;
                    if (hz < Asked * (1 - Change)) Hz = hz;
                }
            }
            _lastHeld = end;
        }

        // THE FULL QUEUE. After one slow frame the VSYNC swapchain can stay full at the asked rate: each acquire then waits for
        // the next refresh (~10 ms at 90 Hz), and the window thread, held there, posts the Core ticks late and unevenly
        // (Steam Deck, 2026-12-22: 562 of 600 ticks off by over 2 ms, for tens of seconds). True once per run of FullRun acquires
        // in a row that each waited over half the asked step: the caller leaves one step out (FramePacer.RenderDone). Longer
        // than Samples, so a display slower than asked is measured first (Hz); then the pacer slows down instead.
        // Where leaving a step out does not end the waits (another cause), it is asked half as often each time, until FreeRun
        // acquires in a row did not wait.
        // RateKnown (gamescope publishes the rate): nothing to measure, a run of KnownRun is enough.
        public const int FullRun = Samples + 4, KnownRun = 4, FreeRun = 300;
        public bool RateKnown;
        int Run => RateKnown ? KnownRun : FullRun;
        int _full, _free, _times;
        public bool TakeFull()
        {
            if (!(LastWait >= 0.5 / Asked))
            {
                _full = 0;
                if (++_free >= FreeRun) _times = 0;
                return false;
            }
            _free = 0;
            if (++_full < Run << _times) return false;
            _full = 0; _times = Math.Min(_times + 1, 10);
            if (Logging) { _wLeft++; _rLeft++; _leftPending = true; }
            return true;
        }

        // THE PRESENT LOG (a measurement, always on where frames reach a swapchain; it decides nothing). DECISIONS 2026-12-25
        // "Missed refreshes outside rules 1-3": a hidden run has no swapchain, so the class `present` (a frame the swapchain
        // held) is filled from ordinary play. Per Every seconds and per map one "[Present]" line: the acquires, how many waited
        // (Held or more; half the asked step or more: "held"), the presents that came 1.5 steps or more after the previous
        // one split by whether their own acquire held them, the steps the pacer left out (TakeFull) and how many of them
        // ended the waits at once, and the GPU probe (Gpu). Per run of acquires that each waited RunWait or more one "[Held]"
        // line (at most MaxRuns a session): its length, the waits (first ones, lowest, highest, last ones), the display's period
        // as the run's acquires returned (they return when the display releases an image: a clock of the display itself),
        // the left-out steps inside it (and after how many the next acquire was free), and the window thread's cadence just before it (the gaps between the starts of the
        // acquires before the run: a frame that started late shows here).
        public const double Every = 10, RunWait = 0.002;
        public const int MaxRuns = 300, Listed = 6;
        public bool Logging;   // set where frames reach a swapchain (a window; the hidden runs' swapchain models)
        public string Map = "?";
        public double Origin = double.NaN;   // the run clock's zero on the acquire's clock (the lines' t=); unset: the first acquire
        double _wFrom = double.NaN, _wSum, _wMax, _lastStart = double.NaN, _lastEnd = double.NaN;
        int _wN, _wWaited, _wHeld, _wLate, _wLateHeld, _wLeft, _wLeftEnded, _wRuns, _wRunMax, _wGpuN, _wGpuLate; double _wGpuMax;
        bool _leftPending;
        readonly double[] _before = new double[4], _firstWaits = new double[Listed], _lastWaits = new double[Listed], _beforeRun = new double[4];
        int _rN, _rLeft, _rLeftEnded, _rLogged; double _rStart, _rFirstEnd, _rLastEnd, _rMin, _rMax, _rSum;
        void Log(double start, double end)
        {
            if (!Logging) return;
            double w = end - start, step = Asked > 0 ? 1 / Asked : 0;
            if (double.IsNaN(Origin)) Origin = start;
            if (double.IsNaN(_wFrom)) _wFrom = start;
            _wN++; _wSum += w; if (w > _wMax) _wMax = w;
            if (w >= Held) _wWaited++;
            bool held = step > 0 && w >= step / 2;
            if (held) _wHeld++;
            if (step > 0 && !double.IsNaN(_lastEnd) && end - _lastEnd >= 1.5 * step) { _wLate++; if (held) _wLateHeld++; }
            if (_leftPending) { _leftPending = false; if (!held) { _wLeftEnded++; _rLeftEnded++; } }
            if (w >= RunWait)
            {
                if (_rN == 0) { _rStart = start; _rFirstEnd = end; _rMin = w; _rMax = w; _rSum = 0; _rLeft = _rLeftEnded = 0; Array.Copy(_before, _beforeRun, _before.Length); }
                if (_rN < Listed) _firstWaits[_rN] = w;
                _lastWaits[_rN % Listed] = w;
                _rN++; _rLastEnd = end; _rSum += w; if (w < _rMin) _rMin = w; if (w > _rMax) _rMax = w;
            }
            else if (_rN > 0) EndRun();
            if (!double.IsNaN(_lastStart)) { for (int i = 0; i < _before.Length - 1; i++) _before[i] = _before[i + 1]; _before[^1] = start - _lastStart; }
            _lastStart = start; _lastEnd = end;
            if (end - _wFrom >= Every) Window(end);
        }
        void EndRun()
        {
            _wRuns++; if (_rN > _wRunMax) _wRunMax = _rN;
            if (_rN > 1 && _rLogged++ < MaxRuns)
            {
                var sb = new System.Text.StringBuilder();
                sb.Append(System.FormattableString.Invariant($"[Held] map={Map} t={_rStart - Origin:F2}s acquires={_rN} waits ms: first"));
                for (int i = 0; i < Math.Min(_rN, Listed); i++) sb.Append(System.FormattableString.Invariant($" {_firstWaits[i] * 1000:F1}"));
                sb.Append(System.FormattableString.Invariant($"; min {_rMin * 1000:F1} max {_rMax * 1000:F1} mean {_rSum / _rN * 1000:F1}; last"));
                for (int i = Math.Max(0, _rN - Listed); i < _rN; i++) sb.Append(System.FormattableString.Invariant($" {_lastWaits[i % Listed] * 1000:F1}"));
                // the display's period: the run's acquires returned one refresh apart each (whole refreshes at the asked rate)
                double span = _rLastEnd - _rFirstEnd; int refreshes = Asked > 0 ? (int)Math.Round(span * Asked) : 0;
                if (refreshes > 0) sb.Append(System.FormattableString.Invariant($"; display period {span / refreshes * 1000:F4} ms over {refreshes} refreshes (asked {1000 / Asked:F4})"));
                sb.Append(System.FormattableString.Invariant($"; steps left out {_rLeft} (the next acquire under half a step after {_rLeftEnded}); starts before it, ms apart:"));
                foreach (double g in _beforeRun) sb.Append(System.FormattableString.Invariant($" {g * 1000:F1}"));
                Console.WriteLine(sb.ToString());
            }
            _rN = 0;
        }
        // The GPU probe: at the start of a window frame, whether the GPU had finished the previous one (its fence), `after`
        // seconds after it was submitted. A frame not finished by then took the GPU that long or longer.
        public void Gpu(bool finished, double after)
        {
            _wGpuN++;
            if (!finished) { _wGpuLate++; if (after > _wGpuMax) _wGpuMax = after; }
        }
        void Window(double end)
        {
            if (_wN > 0)
                Console.WriteLine(System.FormattableString.Invariant($"[Present] map={Map} {end - _wFrom:F1} s: acquires {_wN}, waited {_wWaited} (held {_wHeld}, max {_wMax * 1000:F1} ms, mean {_wSum / _wN * 1000:F2} ms); late presents {_wLate} (held by their acquire {_wLateHeld}); steps left out {_wLeft} (ended the waits {_wLeftEnded}); held runs {_wRuns} (longest {_wRunMax}); GPU not finished by the next frame {_wGpuLate} of {_wGpuN} (max {_wGpuMax * 1000:F1} ms after the submit)"));
            _wFrom = end; _wN = _wWaited = _wHeld = _wLate = _wLateHeld = _wLeft = _wLeftEnded = _wRuns = _wRunMax = _wGpuN = _wGpuLate = 0; _wSum = _wMax = _wGpuMax = 0;
        }
        // a map change or the end of the run: the window so far is the old map's
        public void Flush(string map = null)
        {
            if (map is not null && map == Map) return;
            if (_rN > 0) EndRun();
            if (!double.IsNaN(_lastEnd)) Window(_lastEnd);
            if (map is not null) Map = map;
        }

        public void Reset() { _n = 0; _full = _free = _times = 0; _lastHeld = double.NaN; Hz = 0; }
    }

    public static class Interp
    {
        // CUT: a move larger than CutDistance in one logic tick is a teleport or a camera cut; such a transition is
        // shown at once, without in-between "fly-through" frames. 256 uu per tick is 15 360 uu/s at 60 Hz, faster
        // than any camera or actor moves in the game; a rotation larger than CutAngle (45°) per tick is also a cut.
        public const float CutDistance = 256f;
        public const int CutAngle = 8192;
        // JERK: the anchor's step this tick differs from last tick's step by more than CutJerk: the actor was placed
        // by script (SetLocation), not moving. Example: the HProps.Star in state pickupstar: the pickup tick is at the
        // camera (ZoomDist = −400·dt: the Tick event runs before Begin code, Engine.dll.c:128700), the next is 160 uu in
        // front of the camera; both steps are below CutDistance, and an in-between frame would draw the star halfway
        // (73 uu), a jerk to the screen and back the original does not have (it draws ticks). A cut is always safe: the
        // frame shows the current tick, as without interpolation. 32 uu/tick per tick (≈1900 uu/s velocity jump) is a
        // presentation choice, not an original value.
        public const float CutJerk = 32f;
        public static bool IsJerk(UEVector a0, UEVector a1, UEVector a2)
        {
            float dx = a2.x - 2 * a1.x + a0.x, dy = a2.y - 2 * a1.y + a0.y, dz = a2.z - 2 * a1.z + a0.z;
            return dx * dx + dy * dy + dz * dz > CutJerk * CutJerk;
        }

        public static float Lerp(float a, float b, float t) => a + (b - a) * t;
        public static UEVector Lerp(UEVector a, UEVector b, float t) => new(Lerp(a.x, b.x, t), Lerp(a.y, b.y, t), Lerp(a.z, b.z, t));

        // UE angle (65536 per turn) along the shortest arc.
        public static int AngleDelta(int a, int b) => (short)(ushort)((b - a) & 0xffff);
        public static int LerpAngle(int a, int b, float t) => a + (int)MathF.Round(AngleDelta(a, b) * t);
        public static UERotator Lerp(UERotator a, UERotator b, float t)
            => new(LerpAngle(a.Pitch, b.Pitch, t), LerpAngle(a.Yaw, b.Yaw, t), LerpAngle(a.Roll, b.Roll, t));

        public static bool IsCut(UEVector a, UEVector b)
        {
            float dx = b.x - a.x, dy = b.y - a.y, dz = b.z - a.z;
            return dx * dx + dy * dy + dz * dz > CutDistance * CutDistance;
        }
        static bool IsCut(UERotator a, UERotator b)
            => Math.Abs(AngleDelta(a.Pitch, b.Pitch)) > CutAngle || Math.Abs(AngleDelta(a.Yaw, b.Yaw)) > CutAngle
               || Math.Abs(AngleDelta(a.Roll, b.Roll)) > CutAngle;

        // VIEW CUT (DECISIONS 2026-12-23 "HP1/HP2 view cut marker"): Core marks the frames whose view is a cut - another view
        // actor, or the view placed by a cutscene command, a camera mode's start, a teleport (CameraSnapshot.Cut, UEViewCut) -
        // from what the scripts did, whatever the distance. The thresholds below are the fallback for a jump Core did not
        // mark; each use is counted and logged (ViewCuts).
        static bool OverThresholds(in CameraSnapshot a, in CameraSnapshot b)
            => IsCut(a.Location, b.Location) || IsCut(a.Rotation, b.Rotation);
        // Not a cut test: Proj.Z changes sign at 180, a lerp across it would pass the collapsed projection (HP2's timed
        // "FOV Angle=90" from 200 crosses it in motion), so that one step is not lerped.
        static bool FovAcross180(in CameraSnapshot a, in CameraSnapshot b) => (a.FovAngle < 180f) != (b.FovAngle < 180f);
        static bool CameraLerps(in CameraSnapshot a, in CameraSnapshot b, float t)
            => !(t >= 1f || !a.Valid || !b.Valid || a.Cut != b.Cut && !IgnoreViewCut || OverThresholds(a, b) || FovAcross180(a, b));

        // Core's view cut mark (CameraSnapshot.Cut differs between the two ticks) cuts only the VIEW: the camera and the
        // child views that hang on it (CameraLerps). The pair's display frames keep their own alpha, so actors, particles and
        // the canvas go on moving and no display frame repeats. (Until 2026-12-24 a marked pair was drawn whole at alpha 1: at
        // 90 Hz that repeated a frame per mark - a missed refresh for the player, also on marks where the view did not jump.)
        // HPE_VIEWCUT_IGNORE=1 (the check's mutant): the frontend does not act on Core's mark
        static readonly bool IgnoreViewCut = Environment.GetEnvironmentVariable("HPE_VIEWCUT_IGNORE") == "1";

        // The run's view cuts (log only). Marked: tick pairs Core marked, Inside of them within the thresholds (blended before
        // the mark existed); Fallback: unmarked pairs the thresholds cut; Fov180: unmarked steps across FOV 180; Blended: display frames drawn between the two ticks
        // of a marked pair (0 by construction; counted from the frames' own data, not from ViewCut's answer).
        public static class ViewCuts
        {
            public static int Marked, Inside, Fallback, Fov180, Blended, CutFrames;
            static readonly string LogLevel = Environment.GetEnvironmentVariable("HP1_VIEWCUT_LOG");
            static readonly bool Log = LogLevel is "1" or "2", Steps = LogLevel == "2";   // 2: every tick's view step (the check's free-play part)
            static string Jump(in CameraSnapshot a, in CameraSnapshot b, out float d, out int turn)
            {
                float dx = b.Location.x - a.Location.x, dy = b.Location.y - a.Location.y, dz = b.Location.z - a.Location.z;
                d = MathF.Sqrt(dx * dx + dy * dy + dz * dz);
                turn = Math.Max(Math.Abs(AngleDelta(a.Rotation.Pitch, b.Rotation.Pitch)), Math.Max(Math.Abs(AngleDelta(a.Rotation.Yaw, b.Rotation.Yaw)), Math.Abs(AngleDelta(a.Rotation.Roll, b.Rotation.Roll))));
                return FormattableString.Invariant($"moved {d:F1} uu, turned {turn * 360.0 / 65536:F1} deg, FOV {a.FovAngle:F1} -> {b.FovAngle:F1}");
            }
            // once per tick the window takes
            static int _seen;
            public static void Pair(WorldFrame prev, WorldFrame cur)
            {
                if (cur is null || !cur.Camera.Valid) return;
                int before = _seen;
                _seen = cur.Camera.Cut;
                // a cut in a frame the window drew nothing from (the first frame of a scene, a tick's second frame)
                if (Log && _seen != before && (prev is null || !prev.Camera.Valid || prev.Camera.Cut == _seen))
                    Console.WriteLine($"[ViewCut] tick {cur.Tick}: marked, no previous frame to blend with (cuts {before} -> {_seen})");
                if (prev is null || !prev.Camera.Valid) return;
                bool over = OverThresholds(prev.Camera, cur.Camera);
                if (Steps) Console.WriteLine($"[ViewCut] step {cur.Tick}: {Jump(prev.Camera, cur.Camera, out _, out _)}");
                if (prev.Camera.Cut != cur.Camera.Cut)
                {
                    Marked++; if (!over) Inside++;
                    if (Log) Console.WriteLine($"[ViewCut] tick {cur.Tick}: marked, {Jump(prev.Camera, cur.Camera, out _, out _)} ({(over ? "over" : "inside")} the thresholds) (cuts {before} -> {_seen})");
                }
                else if (over)
                {
                    if (++Fallback <= 50 || Log) Console.WriteLine($"[ViewCut] tick {cur.Tick}: not marked, cut by the thresholds: {Jump(prev.Camera, cur.Camera, out _, out _)}");
                }
                else if (FovAcross180(prev.Camera, cur.Camera))
                {
                    Fov180++;
                    if (Log) Console.WriteLine($"[ViewCut] tick {cur.Tick}: not marked, a step across FOV 180 is not lerped: {Jump(prev.Camera, cur.Camera, out _, out _)}");
                }
                else if (Log)
                {
                    string j = Jump(prev.Camera, cur.Camera, out float d, out int turn);
                    if (d > NoteDistance || turn > NoteAngle || MathF.Abs(cur.Camera.FovAngle - prev.Camera.FovAngle) > NoteFov) Console.WriteLine($"[ViewCut] tick {cur.Tick}: note, blended step: {j}");
                }
            }
            // the check's log only: unmarked steps inside the thresholds worth a look (a quarter of each threshold; 5 degrees of FOV)
            const float NoteDistance = CutDistance / 4, NoteFov = 5f; const int NoteAngle = CutAngle / 4;
            // once per display frame drawn from the pair at fraction alpha
            // `shown`: the display frame drawn from the pair. Across a marked pair its view must be the newer tick's.
            public static void Frame(WorldFrame prev, WorldFrame cur, WorldFrame shown)
            {
                if (prev is null || cur is null || !prev.Camera.Valid || !cur.Camera.Valid || prev.Camera.Cut == cur.Camera.Cut) return;
                CutFrames++;
                CameraSnapshot s = shown.Camera, c = cur.Camera;
                if (!s.Location.Equals(c.Location) || !s.Rotation.Equals(c.Rotation) || s.FovAngle != c.FovAngle) Blended++;
            }
            public static void Summary()
            {
                if (Marked + Fallback + Blended > 0 || Log)
                    Console.WriteLine($"[ViewCut] run: marked ticks {Marked} ({Inside} inside the thresholds), threshold fallback {Fallback}, frames blended across a marked tick {Blended}, steps across FOV 180 {Fov180}, display frames of marked ticks {CutFrames}");
            }
        }

        // The camera the window draws a display frame from: a frame without one (the held loading screen of the browsing
        // tick after a travel or load, UGameEngine::Tick returns after Browse) keeps the last drawn camera; the travel gate
        // hides the world until the new world's first frame.
        public static CameraSnapshot Follow(in CameraSnapshot last, in CameraSnapshot shown) => shown.Valid ? shown : last;

        public static CameraSnapshot Lerp(in CameraSnapshot a, in CameraSnapshot b, float t)
        {
            if (!CameraLerps(a, b, t)) return b;
            return new CameraSnapshot(b.Valid, b.ViewActorId, Lerp(a.Location, b.Location, t), Lerp(a.Rotation, b.Rotation, t),
                Lerp(a.FovAngle, b.FovAngle, t), b.BehindView, b.Cut);
        }

        // Particle between ticks. Drawn in both ticks (same Core particle: ParticleInstance.Serial, emitter and view): its
        // position is lerped between the two ticks — a particle the emitter carries (HP2 duel spells: Vel 0, moved with the
        // flying emitter) otherwise stepped at the logic rate (InterpAuditTests, Duel01). A move above CutDistance is a cut
        // (the tick's). Born this tick (no previous position): back along its own velocity by the missing tick fraction
        // (dt = logic step). The spin goes back by the same time in both cases (UParticle::Update advances SpinPos +=
        // dt·SpinRate), otherwise the billboard turns at the logic rate while it moves at the draw rate. The View (the
        // DrawParticleSystem call that kept it) stays: without it every view of the emitter drew every call's particles
        // (doubled in a mirror between ticks).
        public static IReadOnlyList<ParticleInstance> Particles(IReadOnlyList<ParticleInstance> prev, IReadOnlyList<ParticleInstance> cur, float t, float dt)
        {
            if (t >= 1f || cur is null || cur.Count == 0) return cur;
            Dictionary<(int, int, int), UEVector> before = PrevParticles(prev);
            float back = (1f - t) * dt;
            var r = new ParticleInstance[cur.Count];
            for (int i = 0; i < cur.Count; i++)
            {
                ParticleInstance p = cur[i];
                UEVector pos = p.Serial != 0 && before.TryGetValue((p.EmitterId, p.Serial, p.View), out UEVector a) && !IsCut(a, p.Pos)
                    ? Lerp(a, p.Pos, t)
                    : new UEVector(p.Pos.x - p.Vel.x * back, p.Pos.y - p.Vel.y * back, p.Pos.z - p.Vel.z * back);
                r[i] = new ParticleInstance(p.EmitterId, pos, p.Width, p.Length, p.Alpha, p.Color, p.SpinPos - p.SpinRate * back, p.TexturePath, p.Vel, p.DripTimer, p.SpinRate, p.View, p.Serial);
            }
            return r;
        }

        // The previous tick's particle positions by identity, built once per previous list (display frames of one tick pair
        // share it). Window thread only.
        static IReadOnlyList<ParticleInstance> _prevList;
        static readonly Dictionary<(int, int, int), UEVector> _prevPos = new();
        static Dictionary<(int, int, int), UEVector> PrevParticles(IReadOnlyList<ParticleInstance> prev)
        {
            if (ReferenceEquals(prev, _prevList)) return _prevPos;
            _prevList = prev; _prevPos.Clear();
            if (prev is not null) foreach (ParticleInstance p in prev) if (p.Serial != 0) _prevPos.TryAdd((p.EmitterId, p.Serial, p.View), p.Pos);
            return _prevPos;
        }

        // Decal between ticks (author report 2026-11-17: Harry's shadow jerked while he was interpolated). The original draws
        // one frame per tick and re-attaches the shadow every frame its owner moved more than MoveThreshold (1 uu,
        // ActorShadow.Update from SetupDynamics), so the shadow follows its owner. A record on the same surface in both ticks
        // is interpolated piece by piece: a piece with the same node, view and point count is lerped point by point with
        // its U/V (a piece is the record's rectangle clipped by fixed polygon edges, so its points move linearly while the
        // rectangle moves); another piece of that record (its clip changed) is moved by the record's step d =
        // lerp(prev, cur, t) - cur of the record centre (Base + (V0 + V2) / 2), projected on the record's plane. A record
        // with no counterpart on its surface, or a cut, stays the current tick's. α = 1 is the tick's frame untouched.
        // ponytail: a record that appears or vanishes between the ticks (the decal crossing onto another surface, a
        // MultiDecalLevel neighbour) is drawn as the tick's — its in-between part (at most one tick's step wide) is only
        // known to a re-clip; Core would have to clip per display frame to draw it.
        // Each current record's counterpart in the previous tick depends only on the tick pair: found once per pair (by the
        // list references; Core builds the lists new per frame), the display frames between the two ticks share it.
        static IReadOnlyList<DecalInstance> _matchPrev, _matchCur;
        static DecalInstance?[] _match; static bool _matchAny;
        static (DecalInstance?[], bool) DecalMatch(IReadOnlyList<DecalInstance> prev, IReadOnlyList<DecalInstance> cur)
        {
            if (ReferenceEquals(prev, _matchPrev) && ReferenceEquals(cur, _matchCur)) return (_match, _matchAny);
            var match = new DecalInstance?[cur.Count];
            bool any = false;
            for (int i = 0; i < cur.Count; i++)
                for (int q = 0; q < prev.Count; q++)
                {
                    DecalInstance p = prev[q];
                    if (p.DecalId != cur[i].DecalId || p.Surf != cur[i].Surf) continue;
                    UEVector a = Centre(p), b = Centre(cur[i]);
                    if (IsCut(a, b)) break;
                    match[i] = p; any = true;
                    break;
                }
            _matchPrev = prev; _matchCur = cur; _match = match; _matchAny = any;
            return (match, any);
        }

        public static IReadOnlyList<DecalInstance> Decals(IReadOnlyList<DecalInstance> prev, IReadOnlyList<DecalInstance> cur, float t)
        {
            if (t >= 1f || prev is null || cur is null || cur.Count == 0) return cur;
            var (match, any) = DecalMatch(prev, cur);
            if (!any) return cur;
            var r = new DecalInstance[cur.Count];
            for (int i = 0; i < cur.Count; i++)
            {
                DecalInstance c = cur[i];
                if (match[i] is not { } p || c.Pieces is null) { r[i] = c; continue; }
                UEVector a = Centre(p), b = Centre(c), n = c.Normal;
                var d = new UEVector((a.x - b.x) * (1f - t), (a.y - b.y) * (1f - t), (a.z - b.z) * (1f - t));
                float nn = n.x * n.x + n.y * n.y + n.z * n.z, k = nn > 0f ? (d.x * n.x + d.y * n.y + d.z * n.z) / nn : 0f;
                d = new UEVector(d.x - n.x * k, d.y - n.y * k, d.z - n.z * k);
                DecalPiece[] old = p.Pieces;
                var pieces = new DecalPiece[c.Pieces.Length];
                for (int j = 0; j < pieces.Length; j++)
                {
                    DecalPiece pc = c.Pieces[j];
                    if (pc.Points is null) { pieces[j] = pc; continue; }
                    int m = pc.Points.Length;
                    var pts = new UEVector[m];
                    if (old is not null && j < old.Length && old[j].Node == pc.Node && old[j].View == pc.View && old[j].Points?.Length == m)
                    {
                        DecalPiece o = old[j];
                        float[] u = new float[m], v = new float[m];
                        for (int q = 0; q < m; q++)
                        { pts[q] = Lerp(o.Points[q], pc.Points[q], t); u[q] = Lerp(o.U[q], pc.U[q], t); v[q] = Lerp(o.V[q], pc.V[q], t); }
                        pieces[j] = new DecalPiece(pc.Node, pts, u, v, pc.View);
                        continue;
                    }
                    for (int q = 0; q < m; q++) pts[q] = new UEVector(pc.Points[q].x + d.x, pc.Points[q].y + d.y, pc.Points[q].z + d.z);
                    pieces[j] = new DecalPiece(pc.Node, pts, pc.U, pc.V, pc.View);
                }
                r[i] = new DecalInstance(c.DecalId, c.OwnerId, c.Surf, c.Normal, c.Base, c.V0, c.V1, c.V2, c.V3, c.Nodes, pieces,
                    c.SurfPolyFlags, c.SurfTexturePolyFlags);
            }
            return r;
        }
        static UEVector Centre(in DecalInstance d)
            => new(d.Base.x + (d.V0.x + d.V2.x) * 0.5f, d.Base.y + (d.V0.y + d.V2.y) * 0.5f, d.Base.z + (d.V0.z + d.V2.z) * 0.5f);

        // Canvas items between ticks: the HUD is script output per tick (PostRender), so an animated item (the cut-scene
        // bars, HPBase/HGame.Icons.leftPanel tiles growing from the screen edges; a sliding line of text; InterpAuditTests)
        // moved at 60 Hz over a world drawn at the display rate. An item at the same index in both ticks, the same in
        // everything but its place (kind, texture window, text, font, colour, style, glyph windows and their offsets; a
        // tile may also change its size), is drawn at the lerped place and size, a text's glyphs moved with it; anything
        // else (another texture window: a digit, a bar fill), a list of another length, a canvas actor (HudKind.Actor) or a
        // move above HudCut canvas units is the tick's. α = 1 is the tick's list untouched.
        // While the game is paused (a menu) the newer tick's list is drawn as it is: nothing in the world moves, and the
        // cursor the menu draws is then on the screen a step sooner than a blend would show it (DECISIONS 2026-12-23 "A frame
        // never waits for a tick": every frame is a delay behind the game, the menu's pointer need not be).
        public const float HudCut = 128f;
        public static IReadOnlyList<HudCommand> Hud(IReadOnlyList<HudCommand> prev, IReadOnlyList<HudCommand> cur, float t)
        {
            if (t >= 1f || prev is null || cur is null || prev.Count != cur.Count) return cur;
            HudCommand[] r = null;
            for (int i = 0; i < cur.Count; i++)
            {
                HudCommand a = prev[i], b = cur[i];
                float dx = a.X - b.X, dy = a.Y - b.Y, dw = a.XL - b.XL, dh = a.YL - b.YL;
                if (dx == 0f && dy == 0f && dw == 0f && dh == 0f || dx * dx + dy * dy > HudCut * HudCut
                    || dw * dw + dh * dh > HudCut * HudCut || !SameItem(a, b)) continue;
                r ??= cur.ToArray();
                float ox = dx * (1f - t), oy = dy * (1f - t);
                HudGlyph[] g = b.Glyphs;
                if (g is not null)
                {
                    g = new HudGlyph[b.Glyphs.Length];
                    for (int k = 0; k < g.Length; k++)
                    {
                        HudGlyph q = b.Glyphs[k];
                        g[k] = new HudGlyph(q.Page, q.X + ox, q.Y + oy, q.XL, q.YL, q.U, q.V, q.UL, q.VL);
                    }
                }
                r[i] = new HudCommand(b.Kind, b.X + ox, b.Y + oy, b.XL + dw * (1f - t), b.YL + dh * (1f - t), b.U, b.V, b.UL, b.VL, b.TexturePath, b.Text, b.FontPath,
                    b.Color, b.Style, b.Smooth, b.Clipped, g, b.PolyFlags, b.ActorId);
            }
            return r ?? cur;
        }

        // The same texture window: equal up to float noise of the script's arithmetic (1 vs 0.99999994).
        static bool Near(float a, float b) => MathF.Abs(a - b) <= 1e-4f * MathF.Max(1f, MathF.Abs(b));
        static bool SameItem(in HudCommand a, in HudCommand b)
        {
            if (b.Kind == HudKind.Actor || a.Kind != b.Kind || a.TexturePath != b.TexturePath || a.Text != b.Text || a.FontPath != b.FontPath
                || (b.Kind != HudKind.Tile && (a.XL != b.XL || a.YL != b.YL))
                || !Near(a.U, b.U) || !Near(a.V, b.V) || !Near(a.UL, b.UL) || !Near(a.VL, b.VL) || a.Color != b.Color
                || a.Style != b.Style || a.Smooth != b.Smooth || a.Clipped != b.Clipped || a.PolyFlags != b.PolyFlags || a.ActorId != b.ActorId)
                return false;
            if (a.Glyphs is null || b.Glyphs is null) return a.Glyphs is null && b.Glyphs is null;
            if (a.Glyphs.Length != b.Glyphs.Length) return false;
            for (int k = 0; k < a.Glyphs.Length; k++)
            {
                HudGlyph p = a.Glyphs[k], q = b.Glyphs[k];
                if (p.Page != q.Page || p.U != q.U || p.V != q.V || p.UL != q.UL || p.VL != q.VL || p.XL != q.XL || p.YL != q.YL
                    || p.X - a.X != q.X - b.X || p.Y - a.Y != q.Y - b.Y) return false;
            }
            return true;
        }

        // Child display frames (WorldFrame.Views): M, NearClip and the frame Coords are interpolated with the camera, view by
        // view, when both ticks have as many views and the view is the same one (SameCamera); otherwise the current tick. For
        // mirror and portal M does not depend on the camera; for sky it is a shift by camera position (the sky frame sits in
        // SkyZone, rotated like the camera: UEOcclusion SkyCoords of the parent frame and the sky zone), and a linear M gives
        // the same camera as the interpolated frame camera. A sky view whose visible sky windows changed between the ticks
        // is still the same camera: taking the current tick's M there shifted the sky against the lerped world for one
        // frame (seen in Lev2_Quid1).
        // A sky view of the master frame with no counterpart (the sky came into view this tick, or the tree changed) is the
        // current tick's view moved with the display camera: its M is [R | eye − R·SkyZone.Location] with R = the sky
        // zone's rotation alone (Σ r⊗(T·r) over the camera axes r = Tᵀ, SkyCoords), so only the translation follows the
        // camera — shifted by camShift = display camera − tick camera. Taking the tick's M unshifted put the sky eye up to
        // one camera step off the drawn eye for a display frame (Lev_Tut3 jump: 3.75 uu ≈ 16 px at 1920 on its 222 uu sky
        // dome; author report 2026-12-10, "the clouds jump").
        public static IReadOnlyList<ViewFrame> Views(IReadOnlyList<ViewFrame> prev, IReadOnlyList<ViewFrame> cur, float t, UEVector camShift = default)
        {
            if (t >= 1f || cur.Count == 0) return cur;
            bool paired = prev is not null && prev.Count == cur.Count;
            if (!paired && !cur.Any(v => v.Kind == ViewFrame.KindSky && v.Parent == -1)) return cur;
            var r = new ViewFrame[cur.Count];
            for (int i = 0; i < r.Length; i++)
            {
                ViewFrame b = cur[i];
                if (!paired || !SameCamera(prev[i], b)) { r[i] = b.Kind == ViewFrame.KindSky && b.Parent == -1 ? Shifted(b, camShift) : b; continue; }
                ViewFrame a = prev[i];
                Affine m = new()
                {
                    M00 = Lerp(a.M.M00, b.M.M00, t),
                    M01 = Lerp(a.M.M01, b.M.M01, t),
                    M02 = Lerp(a.M.M02, b.M.M02, t),
                    M03 = Lerp(a.M.M03, b.M.M03, t),
                    M10 = Lerp(a.M.M10, b.M.M10, t),
                    M11 = Lerp(a.M.M11, b.M.M11, t),
                    M12 = Lerp(a.M.M12, b.M.M12, t),
                    M13 = Lerp(a.M.M13, b.M.M13, t),
                    M20 = Lerp(a.M.M20, b.M.M20, t),
                    M21 = Lerp(a.M.M21, b.M.M21, t),
                    M22 = Lerp(a.M.M22, b.M.M22, t),
                    M23 = Lerp(a.M.M23, b.M.M23, t),
                };
                var c = new BrushCoords
                {
                    Origin = Lerp(a.Coords.Origin, b.Coords.Origin, t),
                    X = Lerp(a.Coords.X, b.Coords.X, t),
                    Y = Lerp(a.Coords.Y, b.Coords.Y, t),
                    Z = Lerp(a.Coords.Z, b.Coords.Z, t)
                };
                r[i] = new ViewFrame(b.Parent, b.Kind, b.Recursion, m, Lerp(a.ClipN, b.ClipN, t), Lerp(a.ClipD, b.ClipD, t), b.Flip, b.Sources, c, b.Zone);
            }
            return r;
        }

        // A master sky view moved by d (its eye follows the master camera; SkyCoords): only M's translation changes.
        static ViewFrame Shifted(in ViewFrame v, UEVector d)
        {
            Affine m = v.M;
            m.M03 += d.x; m.M13 += d.y; m.M23 += d.z;
            return new ViewFrame(v.Parent, v.Kind, v.Recursion, m, v.ClipN, v.ClipD, v.Flip, v.Sources, v.Coords, v.Zone);
        }

        // The camera of a view is the same function of the parent camera in both ticks: sky — the same sky zone (its sources
        // are only the windows it shows through); mirror and portal — the same source surfaces (another plane otherwise).
        static bool SameCamera(in ViewFrame a, in ViewFrame b)
            => a.Kind == ViewFrame.KindSky
                ? b.Kind == ViewFrame.KindSky && a.Parent == b.Parent && a.Zone == b.Zone && a.Flip == b.Flip
                : SameView(a, b);

        static bool SameView(in ViewFrame a, in ViewFrame b)
        {
            if (a.Parent != b.Parent || a.Kind != b.Kind || a.Flip != b.Flip || a.Sources.Length != b.Sources.Length) return false;
            for (int i = 0; i < a.Sources.Length; i++)
                if (a.Sources[i].Surf != b.Sources[i].Surf || a.Sources[i].MoverId != b.Sources[i].MoverId || a.Sources[i].MoverPoly != b.Sources[i].MoverPoly) return false;
            return true;
        }

        // WORLD POLYGONS OF A DISPLAY FRAME: Core's occlusion ran at the two tick cameras, not at
        // the lerped one, so a frame between them draws the UNION of both ticks' drawn sets (WorldFrame.Drawn, per view; a
        // child view only when both ticks have the same frame tree, otherwise the current tick's) and of their drawn
        // textures. A camera cut shows the current tick, and its sets alone.
        public static IReadOnlyList<DrawnWorld> Drawn(IReadOnlyList<DrawnWorld> prev, IReadOnlyList<DrawnWorld> cur, bool sameTree)
        {
            if (prev is null || cur is null) return cur;
            var r = new DrawnWorld[cur.Count];
            for (int i = 0; i < r.Length; i++)
                r[i] = (i == 0 || sameTree) && i < prev.Count ? Union(prev[i], cur[i]) : cur[i];
            return r;
        }

        // A node in both ticks keeps the current tick's side, draw-record flags and Lumos arguments (BackNodes / Reflagged /
        // Lumos of b, plus a's for the polygons b did not draw).
        static DrawnWorld Union(DrawnWorld a, DrawnWorld b)
            => new(UnionOrdered(b.Nodes, a.Nodes, null),
                b.Movers.Union(a.Movers).ToArray(),
                UnionOrdered(b.SkyWindows, a.SkyWindows, null),
                UnionOrdered(b.BackNodes, a.BackNodes, b.Nodes),
                b.Reflagged.Concat(a.Reflagged.Where(r => r.Node >= 0 ? !b.Nodes.Contains(r.Node) : !b.Movers.Contains(r.Mover))).ToArray(),
                b.Lumos.Concat(a.Lumos.Where(r => r.Node >= 0 ? !b.Nodes.Contains(r.Node) : !b.Movers.Contains(r.Mover))).ToArray());

        // first.Union(second.Except(not)).ToArray() of node numbers (not: null — nothing excepted): first's distinct
        // values in order, then second's that are neither in `not` nor seen. The sets are the window thread's scratch
        // (allocation only: the LINQ form built two hash sets per call, once per tick pair and view).
        static readonly HashSet<int> _unionSeen = new(), _unionNot = new();
        static readonly List<int> _unionOut = new();
        static int[] UnionOrdered(int[] first, int[] second, int[] not)
        {
            _unionSeen.Clear(); _unionOut.Clear(); _unionNot.Clear();
            if (not is not null) foreach (int x in not) _unionNot.Add(x);
            foreach (int x in first) if (_unionSeen.Add(x)) _unionOut.Add(x);
            foreach (int x in second) if (!_unionNot.Contains(x) && _unionSeen.Add(x)) _unionOut.Add(x);
            return _unionOut.ToArray();
        }

        // THE UNION AT THE DISPLAY EYE (NOT ORIGINAL in its moment: the original draws no frame between ticks; DECISIONS
        // 2026-12-24 "display frame: the union faces the display eye"). A tick's drawn set holds the polygons that tick's
        // eye sees from their front. When the eye crosses a polygon's plane between the two ticks (the camera goes round a
        // corner, or enters a wall for a few ticks as HP1's BaseCam does beside a pillar of Lev_Tut1), the union still held that polygon and a display
        // frame past the crossing drew it from behind - the device does not cull by winding, Core's set is what is drawn - as
        // a slab over the screen that neither tick shows (author report 2026-12-24, HP1 Lev_Tut1, "objects from the
        // background get into the camera"; tools/flash_check.py). A display frame keeps of the union what OccludeBsp keeps
        // at ITS eye, by the two tests the original applies to a node's surface:
        //   * the surface test: drawn with the eye in front of the plane, or at most 1 unit behind it, or when the surface is
        //     two-sided or a portal;
        //   * the span rasteriser: a one-sided polygon seen from behind rasterises reversed (X0 > X1) and its rows are
        //     dropped, so behind the plane it is not drawn. The exception is the edge-on sliver the 1 unit allows; whether
        //     one exists is known only to a tick's own occlusion, so a polygon is kept behind its plane, within that unit,
        //     only when one of the two ticks drew it from behind (DrawnWorld.BackNodes).
        // Original: Render.dll URender::OccludeBsp [HP1 0x10b22480..0x10b24f30, export 0x1140]: the node surface test at
        // 0x10b23190 as ported in Core (UEOcclusion.Surface: `side != 0 || -1 <= dist || (PolyFlags & 0x4000100) != 0`, with
        // dist = eye . normal - plane W, side = dist > 0, UEOcclusion.ProcessNode 0x10b22f85) and the row rule of its span
        // buffer (FSpanBuffer::CopyFromRasterUpdate 0x10b2e830..0x10b2eb44, Core UESpanBuffer: rows with x0 < x1 only).
        // The eye lies between the two ticks' eyes and the distance is linear along that segment, so a polygon both ticks
        // drew from the front is never dropped, and a tick's own frame (alpha 1) is not touched. Master view only.
        // ponytail: child views (sky, mirror, portal) keep the plain union - their eye is not the display camera; mover
        // polygons too (their planes move). Add the same test with the view's eye if a slab shows up there.
        // Per level node: its plane and whether OccludeBsp draws its surface from behind at any distance (PF_TwoSided |
        // PF_Portal, the 0x4000100 of its surface test; also a node without a surface, which is never dropped).
        public sealed class NodePlanes { public UEVector[] Normal = Array.Empty<UEVector>(); public float[] W = Array.Empty<float>(); public bool[] BothSides = Array.Empty<bool>(); }
        public static NodePlanes Facing;   // of the level whose nodes the frames name (set with the scene); null: no test

        static float PlaneDist(NodePlanes m, int n, UEVector o)
        {
            UEVector p = m.Normal[n];
            return ((o.z * p.z + o.y * p.y) + o.x * p.x) - m.W[n];
        }
        static bool OneSided(NodePlanes m, int n) => (uint)n < (uint)m.BothSides.Length && !m.BothSides[n];

        // The union's one-sided nodes that one of the two ticks' eyes is not in front of: the only ones a display eye
        // between them can be behind. nearBack: those of them a tick drew from behind. Both are the window thread's
        // scratch, owned by the one pair kept (_pair) and refilled for the next (a pair allocates nothing here).
        static readonly List<int> _turning = new(), _dropped = new();
        static readonly HashSet<int> _nearBack = new();
        static List<int> Turning(NodePlanes m, DrawnWorld u, DrawnWorld a, DrawnWorld b, UEVector eyeA, UEVector eyeB, out HashSet<int> nearBack)
        {
            nearBack = _nearBack;
            _turning.Clear(); _nearBack.Clear();
            foreach (int n in u.Nodes) if (OneSided(m, n) && (!(PlaneDist(m, n, eyeA) > 0f) || !(PlaneDist(m, n, eyeB) > 0f))) _turning.Add(n);
            foreach (int n in u.SkyWindows) if (OneSided(m, n) && (!(PlaneDist(m, n, eyeA) > 0f) || !(PlaneDist(m, n, eyeB) > 0f))) _turning.Add(n);
            foreach (int n in _turning)
                if (Array.IndexOf(a.BackNodes, n) >= 0 || Array.IndexOf(b.BackNodes, n) >= 0) _nearBack.Add(n);
            return _turning;
        }

        // FlashLog (a check aid; reads the frame as drawn, whatever AtEye did): the master view's one-sided polygons of a
        // display frame that its eye is not in front of and no tick drew from behind.
        public static int SeenFromBehind(WorldFrame f)
        {
            NodePlanes m = Facing;
            if (m is null || f?.Drawn is null || f.Drawn.Count == 0) return 0;
            int n = 0;
            foreach (int node in f.Drawn[0].Nodes)
                if (OneSided(m, node) && !(PlaneDist(m, node, f.Camera.Location) > 0f) && Array.IndexOf(f.Drawn[0].BackNodes, node) < 0) n++;
            return n;
        }

        // FlashLog (a check aid): the pair's turning nodes with the plane distance of the older eye, the display eye and
        // the newer eye, and the nodes of the plain union within `near` units of the display eye's plane side.
        public static string FacingReport(WorldFrame prev, WorldFrame cur, UEVector eye, float near = 4f)
        {
            NodePlanes m = Facing;
            if (m is null || _pair is null || prev is null || cur is null) return "facing: off";
            float D(int n, UEVector o) { UEVector p = m.Normal[n]; return ((o.z * p.z + o.y * p.y) + o.x * p.x) - m.W[n]; }
            static bool Has(IReadOnlyList<DrawnWorld> d, int n, bool back = false) => d is { Count: > 0 } && (back ? d[0].BackNodes : d[0].Nodes).Contains(n);
            var sb = new System.Text.StringBuilder($"facing: turning {_pair.Turning?.Count ?? -1}, frames dropped so far {FacingDropped}:");
            if (_pair.Turning is not null) foreach (int n in _pair.Turning.Take(12)) sb.Append(FormattableString.Invariant($" n{n}({D(n, prev.Camera.Location):F2},{D(n, eye):F2},{D(n, cur.Camera.Location):F2})"));
            sb.Append(" near:");
            int k = 0;
            // a tick that drew no world (the menu over the screen) has no set to name
            if (_pair.Drawn is { Count: > 0 } pairDrawn) foreach (int n in pairDrawn[0].Nodes)
            {
                if ((uint)n >= (uint)m.BothSides.Length) continue;
                float d = D(n, eye);
                if (MathF.Abs(d) < near && k++ < 12) sb.Append(FormattableString.Invariant($" n{n}{(m.BothSides[n] ? "*" : "")}({D(n, prev.Camera.Location):F2},{d:F2},{D(n, cur.Camera.Location):F2}{(Has(prev.Drawn, n) ? "a" : "")}{(Has(cur.Drawn, n) ? "c" : "")}{(Has(pairDrawn, n, back: true) ? "B" : "")})"));
            }
            return sb.ToString();
        }

        // `drawn` without the master view's polygons the eye does not see by the rule above; `drawn` itself when there is none.
        // the run log (FlashLog): display frames that dropped a polygon, tick pairs that had a turning polygon, and the
        // polygons the last display frame dropped
        public static int FacingDropped, FacingPairs, LastDropped;
        static IReadOnlyList<DrawnWorld> AtEye(IReadOnlyList<DrawnWorld> drawn, PairUnion u, UEVector eye)
        {
            NodePlanes m = u.Facing;
            List<int> turning = u.Turning;
            LastDropped = 0;
            if (m is null || turning is null || turning.Count == 0 || drawn is null || drawn.Count == 0 || IgnoreFacing) return drawn;
            _dropped.Clear();
            foreach (int n in turning)
            {
                float dist = PlaneDist(m, n, eye);
                if (!(dist > 0f) && !(-1f <= dist && u.NearBack.Contains(n))) _dropped.Add(n);
            }
            if (_dropped.Count == 0) return drawn;
            FacingDropped++; LastDropped = _dropped.Count;
            // The set depends on the pair and on which of its turning polygons are dropped: built once and shared by the
            // pair's display frames that drop the same ones (a display frame of a known pair allocates nothing here).
            if (u.AtEye is not null)
                foreach ((int[] dropped, DrawnWorld[] set) in u.AtEye)
                    if (System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_dropped).SequenceEqual(dropped)) return set;
            _unionNot.Clear();
            foreach (int n in _dropped) _unionNot.Add(n);
            DrawnWorld d = drawn[0];
            var r = new DrawnWorld[drawn.Count];
            for (int i = 1; i < r.Length; i++) r[i] = drawn[i];
            r[0] = new DrawnWorld(Array.FindAll(d.Nodes, n => !_unionNot.Contains(n)), d.Movers, Array.FindAll(d.SkyWindows, n => !_unionNot.Contains(n)),
                Array.FindAll(d.BackNodes, n => !_unionNot.Contains(n)), d.Reflagged, d.Lumos);
            (u.AtEye ??= new()).Add((_dropped.ToArray(), r));
            return r;
        }

        // Display frame: camera, canvas items, particles and decals interpolated, world polygons the union of both ticks, the
        // rest is the current tick.
        public static WorldFrame Frame(WorldFrame prev, WorldFrame cur, float t, float dt)
        {
            UEFrameSets.CheckLive(prev, "Interp.Frame (previous tick)"); UEFrameSets.CheckLive(cur, "Interp.Frame (current tick)");
            if (t >= 1f || prev is null || cur is null) return cur;
            // The particle and decal lists are Core's frame sets (UEFrameSets): the same list object comes back with another
            // frame's contents, so what is remembered by list reference below is dropped when the pair of frames changes.
            if (!ReferenceEquals(prev, _pairPrev) || !ReferenceEquals(cur, _pairCur))
            { _pairPrev = prev; _pairCur = cur; _prevList = null; _prevPos.Clear(); _matchPrev = _matchCur = null; }
            bool lerps = CameraLerps(prev.Camera, cur.Camera, t);
            CameraSnapshot cam = Lerp(prev.Camera, cur.Camera, t);
            IReadOnlyList<ViewFrame> views = lerps ? Views(prev.Views, cur.Views, t, cam.Location - cur.Camera.Location) : cur.Views;
            bool sameTree = lerps && SameTree(prev.Views, cur.Views);
            PairUnion u = lerps ? UnionOf(prev, cur, sameTree) : null;
            IReadOnlyList<DrawnWorld> drawn = lerps ? AtEye(u.Drawn, u, cam.Location) : cur.Drawn;
            // The sky left the view this tick: the union still draws the previous tick's sky windows (Drawn), and with no sky
            // view the renderer draws them depth only — the screen clear (black) showed through them for the display frames
            // between the ticks (Lev_Tut3 jump, author report 2026-12-10). The previous tick's master sky view, moved with
            // the display camera, is drawn through them instead; its world polygons are the previous tick's.
            // ponytail: actors / particles drawn in that sky view are not carried (the lists are the current tick's; no
            // shipped sky view seen with actors: Lev_Tut3, Lev2_Quid1) — carry them if a sky zone with actors shows up.
            if (lerps && prev.Drawn is not null && drawn is not null && drawn.Count == views.Count + 1
                && !cur.Views.Any(v => v.Kind == ViewFrame.KindSky && v.Parent == -1))
                for (int i = 0; i < prev.Views.Count; i++)
                    if (prev.Views[i].Kind == ViewFrame.KindSky && prev.Views[i].Parent == -1 && i + 1 < prev.Drawn.Count)
                    {
                        views = views.Append(Shifted(prev.Views[i], cam.Location - prev.Camera.Location)).ToArray();
                        drawn = drawn.Append(prev.Drawn[i + 1]).ToArray();
                        break;
                    }
            return new WorldFrame(cur.Tick, cur.Label, cur.Actors, cam, cur.Audio, cur.Music,
                cur.Paused ? cur.Hud : Hud(prev.Hud, cur.Hud, t), Particles(prev.Particles, cur.Particles, t, dt), cur.LocalPlayerId, cur.LevelAmbient, cur.HighDetailActors,
                Decals(prev.Decals, cur.Decals, t), cur.Paused, cur.ViewFlash, cur.DrawWorld, cur.Reverb,
                views, cur.MeshPoses, cur.SpriteActors,
                cur.AudioChannels, cur.AudioResumeSerial, cur.ActorViews, cur.Coronas, cur.EnhancedVisuals,
                drawn,
                lerps ? u.Textures : cur.DrawnTextures,
                cur.AudioCallStops, cur.AudioMixDt, cur.DrawOrder, cur.CanvasScale, cur.TextureFrames, cur.ScriptedTexels,
                cur.PointerTracing, cur.PlayerControl, cur.PrecacheBits, cur.CanvasFovAngle, cur.CanvasFrameSize, cur.PointerTracePoint)
            { Arrays = cur.Arrays };
        }
        static WorldFrame _pairPrev, _pairCur;

        // The union of the drawn sets depends only on the tick pair (lerps reads t only as t >= 1, which Frame returns
        // before), so it is computed once per pair and the display frames between two ticks share it. Keyed by the inputs
        // themselves: Core builds Drawn / DrawnTextures new per occlusion and never changes them after publishing.
        sealed class PairUnion
        {
            public IReadOnlyList<DrawnWorld> PrevDrawn, CurDrawn, Drawn;
            public IReadOnlyList<string> PrevTextures, CurTextures, Textures;
            public bool SameTree;
            public NodePlanes Facing;   // the level's planes Turning was made with (part of the key: another level's planes are another pair)
            public List<int> Turning; public HashSet<int> NearBack;   // AtEye: the master view's nodes one of the two eyes is not in front of; those a tick drew from behind
            public List<(int[] Dropped, DrawnWorld[] Set)> AtEye;   // AtEye's sets of this pair, by the turning polygons dropped
        }
        static PairUnion _pair;

        // HPE_FACING_OFF=1 (the flash check's mutant): the plain union, as before 2026-12-24
        static readonly bool IgnoreFacing = Environment.GetEnvironmentVariable("HPE_FACING_OFF") == "1";
        static PairUnion UnionOf(WorldFrame prev, WorldFrame cur, bool sameTree)
        {
            PairUnion u = _pair;
            if (u is not null && u.SameTree == sameTree && ReferenceEquals(u.Facing, Facing) && ReferenceEquals(u.PrevDrawn, prev.Drawn) && ReferenceEquals(u.CurDrawn, cur.Drawn)
                && ReferenceEquals(u.PrevTextures, prev.DrawnTextures) && ReferenceEquals(u.CurTextures, cur.DrawnTextures))
                return u;
            _pair = u = new PairUnion
            {
                PrevDrawn = prev.Drawn,
                CurDrawn = cur.Drawn,
                PrevTextures = prev.DrawnTextures,
                CurTextures = cur.DrawnTextures,
                SameTree = sameTree,
                Facing = Facing,
                Drawn = Drawn(prev.Drawn, cur.Drawn, sameTree),
                Textures = cur.DrawnTextures.Union(prev.DrawnTextures, StringComparer.OrdinalIgnoreCase).ToArray(),
            };
            // A tick whose frame drew no world (Drawn null: the menu over the screen) has no eye to test against: the
            // union is then the other tick's own set (Drawn above), nothing in it is turning.
            if (Facing is { } m && u.Drawn is { Count: > 0 } && prev.Drawn is { Count: > 0 } pd && cur.Drawn is { Count: > 0 } cd)
            {
                u.Turning = Turning(m, u.Drawn[0], pd[0], cd[0], prev.Camera.Location, cur.Camera.Location, out u.NearBack);
                if (u.Turning.Count > 0) FacingPairs++;
            }
            return u;
        }

        // The tick's frame with its own copy of the actor list: Core rotates three snapshot buffers (WorldFrameProjector.
        // ProjectScratch), and a tick that builds several frames (LoadMap fade, post-load, save progress) would overwrite the
        // list the window thread is drawing from while the Core thread runs. The other lists are built new per frame.
        // `into`: the caller's buffer, reused (the window alternates two: the frame being replaced may still be drawn).
        public static WorldFrame Detach(WorldFrame f, List<ActorSnapshot> into)
        {
            if (f is null) return null;
            // One block copy over the buffer's old contents (SetCount clears only what a shorter list leaves behind):
            // Clear + AddRange cleared every reference of the old list first (Steam Deck 2026-12-23, HP2 hubs: 10 % of the
            // window thread, in the tick hand-off the Core thread waits for).
            ReadOnlySpan<ActorSnapshot> src = f.ActorSpan;
            System.Runtime.InteropServices.CollectionsMarshal.SetCount(into, src.Length);
            src.CopyTo(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(into));
            return new WorldFrame(f.Tick, f.Label, into, f.Camera, f.Audio, f.Music,
                f.Hud, f.Particles, f.LocalPlayerId, f.LevelAmbient, f.HighDetailActors,
                f.Decals, f.Paused, f.ViewFlash, f.DrawWorld, f.Reverb,
                f.Views, f.MeshPoses, f.SpriteActors,
                f.AudioChannels, f.AudioResumeSerial, f.ActorViews, f.Coronas, f.EnhancedVisuals,
                f.Drawn, f.DrawnTextures, f.AudioCallStops, f.AudioMixDt, f.DrawOrder, f.CanvasScale, f.TextureFrames, f.ScriptedTexels,
                f.PointerTracing, f.PlayerControl, f.PrecacheBits, f.CanvasFovAngle, f.CanvasFrameSize, f.PointerTracePoint)
            { Arrays = f.Arrays };
        }

        static bool SameTree(IReadOnlyList<ViewFrame> prev, IReadOnlyList<ViewFrame> cur)
        {
            if (prev is null || cur is null || prev.Count != cur.Count) return false;
            for (int i = 0; i < cur.Count; i++) if (!SameView(prev[i], cur[i])) return false;
            return true;
        }
    }

    // Pose points by tick: on a new tick the current ones become "previous". Previous points are valid only from the tick
    // right before the current one (an actor that was not in the frame last tick is drawn without interpolation).
    public sealed class PoseHistory
    {
        sealed class Entry { public int Tick = int.MinValue; public UEVector[] Cur, Prev, Buf; public UEVector CurAt, PrevAt, PrevPrevAt; public int PrevTick = int.MinValue, PrevPrevTick = int.MinValue; }
        readonly Dictionary<int, Entry> _e = new();

        public bool Has(int key, int tick) => _e.TryGetValue(key, out var e) && e.Tick == tick;

        // pts is copied. The array two ticks old is reused for it (Get returns only Cur or Buf, so nothing still holds it).
        public void Store(int key, int tick, ReadOnlySpan<UEVector> pts, UEVector anchor)
        {
            if (!_e.TryGetValue(key, out var e)) _e[key] = e = new Entry();
            if (e.Tick == tick) return;
            UEVector[] free = e.Prev;
            e.PrevPrevAt = e.PrevAt; e.PrevPrevTick = e.PrevTick;
            e.Prev = e.Cur; e.PrevAt = e.CurAt; e.PrevTick = e.Tick;
            e.Cur = free is not null && free.Length == pts.Length ? free : new UEVector[pts.Length];
            pts.CopyTo(e.Cur); e.CurAt = anchor; e.Tick = tick;
        }

        // true if the display frame at t interpolates this key (consecutive ticks, no cut, no jerk of its anchor).
        public bool Lerps(int key, float t)
        {
            Entry e = _e[key];
            return !(t >= 1f || e.Prev is null || e.PrevTick != e.Tick - 1 || e.Prev.Length != e.Cur.Length || Interp.IsCut(e.PrevAt, e.CurAt)
                     || (e.PrevPrevTick == e.Tick - 2 && Interp.IsJerk(e.PrevPrevAt, e.PrevAt, e.CurAt)));
        }

        // lerpsPoint (optional): point i is interpolated only if true, otherwise it is the current tick's (a cut decided by
        // another owner of the point, e.g. its mover).
        public UEVector[] Get(int key, float t, Func<int, bool> lerpsPoint = null)
        {
            Entry e = _e[key];
            if (!Lerps(key, t)) return e.Cur;
            if (e.Buf is null || e.Buf.Length != e.Cur.Length) e.Buf = new UEVector[e.Cur.Length];
            for (int i = 0; i < e.Cur.Length; i++) e.Buf[i] = lerpsPoint is null || lerpsPoint(i) ? Interp.Lerp(e.Prev[i], e.Cur[i], t) : e.Cur[i];
            return e.Buf;
        }

        // FlashLog (a check aid): the two ticks' points and anchors of a key the display frame interpolates; null otherwise.
        public (UEVector[] Prev, UEVector[] Cur, UEVector PrevAt, UEVector CurAt)? Pair(int key, float t)
            => _e.TryGetValue(key, out Entry e) && Lerps(key, t) ? (e.Prev, e.Cur, e.PrevAt, e.CurAt) : null;

        public void Forget(int key) => _e.Remove(key);
        public void Clear() => _e.Clear();
    }
}
