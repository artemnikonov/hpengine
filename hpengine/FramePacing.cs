// LOGIC AT 60, RENDERING AT MONITOR RATE (NOT ORIGINAL; logic always at 60).
//
// Why: above 128 fps the original's fire freezes (particle float Age), above 200 the game outruns the clock
// (0.005 clamp in ULevel::Tick), and it is unknown where else logic depends on the rate. So the game (Core tick)
// runs 60 times per second, and frames between ticks are drawn by
// interpolation: the shown state is lerp(previous tick, current tick, α), α being the fraction of time until the
// next tick. Display latency is at most one logic tick. Presentation only: nothing is written to Core.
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
        public readonly double RenderStep;   // 1 / monitor rate; not less than LogicStep
        double _last = double.NegativeInfinity, _prev = double.NegativeInfinity, _lastRender = double.NegativeInfinity;

        public FramePacer(double logicHz, double displayHz)
        {
            if (!(logicHz > 0)) throw new ArgumentOutOfRangeException(nameof(logicHz));
            LogicStep = 1.0 / logicHz;
            RenderStep = displayHz > logicHz ? 1.0 / displayHz : LogicStep;
        }

        // A pacer rebuilt for a new draw rate (window moved to another monitor, mode change) continues the previous one's
        // clock: otherwise the next tick would come at once, off the 60 Hz grid, and the first frame after it would not interpolate.
        public FramePacer(double logicHz, double displayHz, FramePacer previous) : this(logicHz, displayHz)
        {
            if (previous is null) return;
            _last = previous._last; _prev = previous._prev; _lastRender = previous._lastRender;
        }

        // Interpolation is needed only if the monitor is faster than logic.
        public bool Interpolates => RenderStep < LogicStep;

        public bool LogicDue(double now) => now - _last >= LogicStep;
        // Ticks keep a fixed 60 Hz grid (author 2026-12-18, option A of issue #21): the next tick is due a LogicStep after the
        // previous one was DUE, not after it was posted. Restarting at the late `now` added each wake's lateness (and a frame
        // draw the tick waited behind) to every step: 58.4-59.0 ticks/s asked 60. The tick's dt is the difference of the ticks' grid
        // times (HPEngineProgram, LastTick; DECISIONS 2026-12-22): frames show the ticks at those times. More
        // than a step late (a load, a hold, a GC) restarts the grid at `now`: no catch-up ticks.
        public double LastTick => _last;   // the grid time of the last tick
        public void LogicDone(double now) { _prev = _last; _last = now - _last < 2 * LogicStep ? _last + LogicStep : now; }

        public bool RenderDue(double now) => now - _lastRender >= RenderStep;
        // The next frame is due a RenderStep after this one was due, plus Slack of it (`now`: taken before the build and the
        // swapchain acquire); a frame half a step late or more restarts at `now`. Not interpolating, a frame belongs to its tick
        // (DrawNow, on the tick grid of LogicDone). Restarting at `now` every time (DECISIONS 2026-12-21) added each wake's
        // lateness to the step: ~89.4 frames/s on a 90 Hz Steam Deck, one refresh in ~2 s shown twice. A plain grid (1.4.0,
        // issue #21) never fell behind the display and kept the VSYNC swapchain full; here a full queue is emptied by
        // `held` (PresentClock.TakeFull): the next frame waits one step more, once, so one queued frame leaves unreplaced.
        public const double Slack = 0.0005;
        public void RenderDone(double now, bool held = false)
        {
            double due = _lastRender + RenderStep * (1 + Slack);
            _lastRender = Interpolates && now >= due - RenderStep * Slack * 2 && now - due < RenderStep / 2 ? Math.Min(now, due) : now;
            if (held && Interpolates) _lastRender += RenderStep;
        }

        // Draw a frame now? Interpolating: only on the monitor step — a tick alone does not force a frame, otherwise at
        // 90 Hz the ticks between monitor steps add frames (120 a second, 11.1/5.6 ms apart: uneven, seen on a Steam Deck).
        // Not interpolating: one frame per tick.
        public bool DrawNow(double now, bool ticked) => Interpolates ? RenderDue(now) : ticked || RenderDue(now);

        // Display fraction between the previous and current tick: 0 = previous tick, 1 = current.
        public float Alpha(double now)
        {
            if (!Interpolates || double.IsNegativeInfinity(_prev)) return 1f;
            double span = _last - _prev;
            if (!(span > 0)) return 1f;
            double a = (now - _last) / span;
            return a <= 0 ? 0f : a >= 1 ? 1f : (float)a;
        }

        // How long to sleep until the next event (logic tick or frame). logic false: no tick can start now (the Core thread is
        // still running one), only a frame is awaited — also when not interpolating, where DrawNow repeats the frame on
        // the render step. frame false: no frame can be drawn now (Core's synchronous presentation holds the window).
        // Neither: +infinity (the caller waits for the Core thread's signal).
        public double SleepUntil(double now, bool logic = true, bool frame = true)
            => Math.Min(logic ? _last + LogicStep : double.PositiveInfinity,
                        frame && (Interpolates || !logic) ? _lastRender + RenderStep : double.PositiveInfinity) - now;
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
            return true;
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

        static bool CameraLerps(in CameraSnapshot a, in CameraSnapshot b, float t)
            => !(t >= 1f || !a.Valid || !b.Valid || a.ViewActorId != b.ViewActorId
                 || IsCut(a.Location, b.Location) || IsCut(a.Rotation, b.Rotation)
                 || (a.FovAngle < 180f) != (b.FovAngle < 180f));   // Proj.Z changes sign: a lerp would pass the collapsed 180

        // The camera the window draws a display frame from: a frame without one (the held loading screen of the browsing
        // tick after a travel or load, UGameEngine::Tick returns after Browse) keeps the last drawn camera; the travel gate
        // hides the world until the new world's first frame.
        public static CameraSnapshot Follow(in CameraSnapshot last, in CameraSnapshot shown) => shown.Valid ? shown : last;

        public static CameraSnapshot Lerp(in CameraSnapshot a, in CameraSnapshot b, float t)
        {
            if (!CameraLerps(a, b, t)) return b;
            return new CameraSnapshot(b.Valid, b.ViewActorId, Lerp(a.Location, b.Location, t), Lerp(a.Rotation, b.Rotation, t),
                Lerp(a.FovAngle, b.FovAngle, t), b.BehindView);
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
            => new(b.Nodes.Union(a.Nodes).ToArray(),
                b.Movers.Union(a.Movers).ToArray(),
                b.SkyWindows.Union(a.SkyWindows).ToArray(),
                b.BackNodes.Union(a.BackNodes.Except(b.Nodes)).ToArray(),
                b.Reflagged.Concat(a.Reflagged.Where(r => r.Node >= 0 ? !b.Nodes.Contains(r.Node) : !b.Movers.Contains(r.Mover))).ToArray(),
                b.Lumos.Concat(a.Lumos.Where(r => r.Node >= 0 ? !b.Nodes.Contains(r.Node) : !b.Movers.Contains(r.Mover))).ToArray());

        // Display frame: camera, canvas items, particles and decals interpolated, world polygons the union of both ticks, the
        // rest is the current tick.
        public static WorldFrame Frame(WorldFrame prev, WorldFrame cur, float t, float dt)
        {
            if (t >= 1f || prev is null || cur is null) return cur;
            bool lerps = CameraLerps(prev.Camera, cur.Camera, t);
            CameraSnapshot cam = Lerp(prev.Camera, cur.Camera, t);
            IReadOnlyList<ViewFrame> views = lerps ? Views(prev.Views, cur.Views, t, cam.Location - cur.Camera.Location) : cur.Views;
            bool sameTree = lerps && SameTree(prev.Views, cur.Views);
            PairUnion u = lerps ? UnionOf(prev, cur, sameTree) : null;
            IReadOnlyList<DrawnWorld> drawn = lerps ? u.Drawn : cur.Drawn;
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
                Hud(prev.Hud, cur.Hud, t), Particles(prev.Particles, cur.Particles, t, dt), cur.LocalPlayerId, cur.LevelAmbient, cur.HighDetailActors,
                Decals(prev.Decals, cur.Decals, t), cur.Paused, cur.ViewFlash, cur.DrawWorld, cur.Reverb,
                views, cur.MeshPoses, cur.SpriteActors,
                cur.AudioChannels, cur.AudioResumeSerial, cur.ActorViews, cur.Coronas, cur.EnhancedVisuals,
                drawn,
                lerps ? u.Textures : cur.DrawnTextures,
                cur.AudioCallStops, cur.AudioMixDt, cur.DrawOrder, cur.CanvasScale, cur.TextureFrames, cur.ScriptedTexels,
                cur.PointerTracing, cur.PlayerControl, cur.PrecacheBits);
        }

        // The union of the drawn sets depends only on the tick pair (lerps reads t only as t >= 1, which Frame returns
        // before), so it is computed once per pair and the display frames between two ticks share it. Keyed by the inputs
        // themselves: Core builds Drawn / DrawnTextures new per occlusion and never changes them after publishing.
        sealed class PairUnion
        {
            public IReadOnlyList<DrawnWorld> PrevDrawn, CurDrawn, Drawn;
            public IReadOnlyList<string> PrevTextures, CurTextures, Textures;
            public bool SameTree;
        }
        static PairUnion _pair;

        static PairUnion UnionOf(WorldFrame prev, WorldFrame cur, bool sameTree)
        {
            PairUnion u = _pair;
            if (u is not null && u.SameTree == sameTree && ReferenceEquals(u.PrevDrawn, prev.Drawn) && ReferenceEquals(u.CurDrawn, cur.Drawn)
                && ReferenceEquals(u.PrevTextures, prev.DrawnTextures) && ReferenceEquals(u.CurTextures, cur.DrawnTextures))
                return u;
            _pair = u = new PairUnion
            {
                PrevDrawn = prev.Drawn,
                CurDrawn = cur.Drawn,
                PrevTextures = prev.DrawnTextures,
                CurTextures = cur.DrawnTextures,
                SameTree = sameTree,
                Drawn = Drawn(prev.Drawn, cur.Drawn, sameTree),
                Textures = cur.DrawnTextures.Union(prev.DrawnTextures, StringComparer.OrdinalIgnoreCase).ToArray(),
            };
            return u;
        }

        // The tick's frame with its own copy of the actor list: Core rotates three snapshot buffers (WorldFrameProjector.
        // ProjectScratch), and a tick that builds several frames (LoadMap fade, post-load, save progress) would overwrite the
        // list the window thread is drawing from while the Core thread runs. The other lists are built new per frame.
        // `into`: the caller's buffer, reused (the window alternates two: the frame being replaced may still be drawn).
        public static WorldFrame Detach(WorldFrame f, List<ActorSnapshot> into)
        {
            if (f is null) return null;
            into.Clear();
            into.AddRange(f.Actors);
            return new WorldFrame(f.Tick, f.Label, into, f.Camera, f.Audio, f.Music,
                f.Hud, f.Particles, f.LocalPlayerId, f.LevelAmbient, f.HighDetailActors,
                f.Decals, f.Paused, f.ViewFlash, f.DrawWorld, f.Reverb,
                f.Views, f.MeshPoses, f.SpriteActors,
                f.AudioChannels, f.AudioResumeSerial, f.ActorViews, f.Coronas, f.EnhancedVisuals,
                f.Drawn, f.DrawnTextures, f.AudioCallStops, f.AudioMixDt, f.DrawOrder, f.CanvasScale, f.TextureFrames, f.ScriptedTexels,
                f.PointerTracing, f.PlayerControl, f.PrecacheBits);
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

        public void Forget(int key) => _e.Remove(key);
        public void Clear() => _e.Clear();
    }
}
