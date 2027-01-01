// CORE TICK ON ITS OWN THREAD (author decision 2026-11-12: Steam Deck drew ~60 fps of 90 with Core and drawing on one thread).
//
// The window (main) thread keeps SDL: window, events, input polling, gamepad, GPU, the OS half of mouse capture. The Core
// thread runs one job per logic tick — PrepareStep, InputStage.RunFrame, UEGameEngine.Tick — on the schedule FramePacer
// gives the window, posted by the window thread, so the input of a tick, its dt and its screen size are decided exactly
// where the single-thread loop decides them. While a job runs the window thread draws only from frontend-owned data
// (the tick's frame taken while Core was idle, HPEngineProgram.TakeTick); it reads Core again only when the job is done.
//
// What Core calls back during a tick that belongs to the window thread (window device, synchronous presentations of
// LoadMap, the mouse capture, the first gamepad read) is marshalled: the Core thread posts the request and waits for its
// result (MainThread.Invoke), so the semantics the scripts rely on (GetRes / SetRes answers in the same tick) hold.
// While it waits, the window thread owns Core (UECoreOwner) and may read it. The window device's size and mode are the
// exception: read every painted frame of an options page, they are taken when the tick is posted (MarshalledViewportDevice).
//
// The single-thread loop (--single-thread) stays the judge baseline; --shot, --video and the probes never use this.
using System.Runtime.ExceptionServices;
using HP1.Core;
using HP1.UEScript;

namespace HPEngine
{
    static class MainThread
    {
        static int _id;
        static readonly Queue<Action> _queue = new();
        // Set when a request is queued or a job ends: the window thread's sleep returns early.
        public static readonly AutoResetEvent Wake = new(false);

        public static void Bind() { _id = Environment.CurrentManagedThreadId; UECoreOwner.SetFrontendThread(_id); }
        public static bool OnMain => _id == 0 || Environment.CurrentManagedThreadId == _id;
        public static bool Pending { get { lock (_queue) return _queue.Count > 0; } }

        // Runs `f` on the window thread and returns its result; the calling Core thread waits, handing Core to the window
        // thread for that time. On the window thread itself: a direct call.
        public static T Invoke<T>(Func<T> f) => Invoke(f, f.Method.Name);
        static T Invoke<T>(Func<T> f, string name)   // name: the request, for PlayBudget's `cinv`
        {
            if (OnMain) return f();
            T result = default; ExceptionDispatchInfo error = null;
            using var done = new ManualResetEventSlim(false);
            // Core is handed over BEFORE the request is queued: the window thread may run it at once.
            int me = Environment.CurrentManagedThreadId;
            UECoreOwner.SetOwner(_id);
            Enqueue(() =>
            {
                try { result = f(); } catch (Exception e) { error = ExceptionDispatchInfo.Capture(e); }
                done.Set();
            });
            long w0 = PlayBudget.On ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
            done.Wait();
            if (PlayBudget.On) PlayBudget.CoreInvoked(System.Diagnostics.Stopwatch.GetElapsedTime(w0).TotalMilliseconds, name);
            UECoreOwner.SetOwner(me);
            error?.Throw();
            return result;
        }
        public static void Invoke(Action a) => Invoke<bool>(() => { a(); return true; }, a.Method.Name);

        // Without waiting (window-only effects Core does not read back).
        public static void Post(Action a) { if (OnMain) a(); else Enqueue(a); }

        static void Enqueue(Action a) { lock (_queue) _queue.Enqueue(a); Wake.Set(); }

        // Window thread: run the queued requests in order.
        public static long Served;   // requests of the Core thread run here (the [Perf] line: the marshalled branch ran)
        public static int Service()
        {
            int n = 0;
            while (true)
            {
                Action a;
                lock (_queue) { if (_queue.Count == 0) return n; a = _queue.Dequeue(); }
                a(); n++; Served++;
            }
        }
    }

    // The Core thread: one job at a time, posted by the window thread.
    sealed class CoreThread : IDisposable
    {
        readonly Thread _thread;
        readonly SemaphoreSlim _go = new(0);
        Action _job;
        volatile bool _busy, _stop;
        ExceptionDispatchInfo _error;

        public CoreThread()
        {
            // Stack as large as the main thread's (8 MiB on macOS/Linux) and then some: the VM recurses through script.
            _thread = new Thread(Run, 64 << 20) { Name = "Core", IsBackground = true };
            _thread.Start();
        }

        public bool Busy => _busy;
        public int ThreadId => _thread.ManagedThreadId;

        public void Start(Action job)
        {
            if (_busy) throw new InvalidOperationException("CoreThread: a tick job is still running");
            _job = job;
            _busy = true;
            UECoreOwner.SetOwner(_thread.ManagedThreadId);
            _go.Release();
        }

        // macOS: the Core thread's quality of service is user-interactive (pthread_set_qos_class_self_np, QOS_CLASS_USER_INTERACTIVE
        // 0x21). With the default class a thread that sleeps between paced ticks is clocked down or moved to an efficiency core:
        // HP3 hidden 5120x2880 GroundsHub, ticks paced at 72/s, Core p50 7.6 / p90 14.3 ms against 5.2 / 6.0 ms when ticking
        // back to back (DECISIONS 2026-12-13 "HP3 frame pacing on the display's refresh"). Scheduling only.
        [System.Runtime.InteropServices.DllImport("libSystem.dylib")]
        static extern int pthread_set_qos_class_self_np(int qos, int relativePriority);
        public static void Interactive()
        {
            if (!OperatingSystem.IsMacOS() && !OperatingSystem.IsIOS()) return;
            try { pthread_set_qos_class_self_np(0x21, 0); } catch (Exception) { }
        }

        void Run()
        {
            Interactive();
            // Linux only (measured on the Steam Deck); macOS has its own request above, Windows is not measured. HPE_STAY_AWAKE=0: off.
            var awake = OperatingSystem.IsLinux() && Environment.ProcessorCount >= 6
                && Environment.GetEnvironmentVariable("HPE_STAY_AWAKE") != "0" ? new StayAwake() : null;
            long done = 0;
            while (true)
            {
                if (awake is { On: true })
                    while (_go.CurrentCount == 0 && System.Diagnostics.Stopwatch.GetElapsedTime(done).TotalMilliseconds < StayAwake.LimitMs) Thread.SpinWait(20);
                _go.Wait();
                if (_stop) return;
                long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                try { _job(); }
                catch (Exception e) { _error = ExceptionDispatchInfo.Capture(e); }
                done = System.Diagnostics.Stopwatch.GetTimestamp();
                awake?.Book(System.Diagnostics.Stopwatch.GetElapsedTime(t0, done).TotalMilliseconds);
                _job = null;
                UECoreOwner.SetOwner(0);
                _busy = false;
                MainThread.Wake.Set();
            }
        }

        // Window thread, job done: a Core exception surfaces here as in the single-thread loop.
        public void ThrowIfFailed() { var e = _error; _error = null; e?.Throw(); }

        public void Dispose() { _stop = true; _go.Release(); }
    }

    // The window device seen from the Core thread. Size and mode (SizeX, SizeY, Fullscreen) are the window thread's reading
    // taken when it posts the tick (Take, Core idle) and again inside every Resize, so a tick sees the state its screen size
    // was decided with, as the single-thread loop, which handles window events only between ticks. They are read every
    // painted frame of HP1's options page (OptionsBeforePaint) and HP2's sound/video page (Hp2VideoPaintClients): marshalled,
    // each read waited for the window thread's next loop pass, which a vsync present blocks — 3 reads a tick took a 3024x1898
    // Mac's tick to 35-55 ms (issue #21). The rest still runs on the window thread while the Core thread waits.
    sealed class MarshalledViewportDevice : IViewportDevice
    {
        readonly IViewportDevice inner;
        (int X, int Y, bool Full) _state;
        public MarshalledViewportDevice(IViewportDevice inner) { this.inner = inner; Take(); }
        // Window thread, Core idle or waiting in Resize.
        public void Take() => _state = (inner.SizeX, inner.SizeY, inner.Fullscreen);
        public int SizeX => _state.X;
        public int SizeY => _state.Y;
        public bool Fullscreen => _state.Full;
        public int ColorBytes => MainThread.Invoke(() => inner.ColorBytes);
        public string DisplayModes => MainThread.Invoke(() => inner.DisplayModes);
        public ViewportResizeOutcome Resize(int sizeX, int sizeY, int colorBytes, bool fullscreen)
            => MainThread.Invoke(() => { ViewportResizeOutcome o = inner.Resize(sizeX, sizeY, colorBytes, fullscreen); Take(); return o; });
    }

    // The calling thread's own cost so far (the hitch record's cpu= and diskkb=, a measurement aid): CPU ms, and on Linux the KB the
    // kernel read from the disk for it (rusage.ru_inblock, 512-byte blocks; a page-cache hit counts nothing). -1: not known here.
    static unsafe class ThreadUsage
    {
        [System.Runtime.InteropServices.DllImport("libc")] static extern int getrusage(int who, long* usage);
        [System.Runtime.InteropServices.DllImport("libSystem.dylib")] static extern ulong clock_gettime_nsec_np(int clock);
        static bool _off = !Environment.Is64BitProcess;

        public static (double Cpu, long DiskKb) Now()
        {
            if (_off) return (-1, -1);
            try
            {
                if (OperatingSystem.IsMacOS()) return (clock_gettime_nsec_np(16) / 1e6, -1);   // CLOCK_THREAD_CPUTIME_ID
                if (OperatingSystem.IsLinux())
                {
                    // struct rusage, 64-bit: utime and stime (s, us each), then 14 longs; ru_inblock is the 8th of them. RUSAGE_THREAD = 1.
                    long* u = stackalloc long[18];
                    if (getrusage(1, u) == 0) return ((u[0] + u[2]) * 1000.0 + (u[1] + u[3]) / 1000.0, u[11] / 2);
                }
            }
            catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { }
            _off = true;
            return (-1, -1);
        }
    }

    // JUDGE SESSION (--window-script <file>): the window loop on a fixed step with a scripted input sequence, so the single-
    // thread and the Core-thread loops can be compared tick by tick (--digest). Lines "<tick> <verb> <args>", '#' comments:
    //   key <SDL scancode name, e.g. W, ESCAPE> down|up   — InputStage.OnKey (the window's key route)
    //   mouse <dx> <dy>                                   — InputStage.OnMouseMotion
    //   text <characters>                                 — InputStage.OnTextInput (WM_CHAR)
    //   console <command>                                 — UEConsoleCommand.Execute on the Core thread before the tick's input
    //   exec <command>                                    — a live-probe command on the Core thread before the tick's input
    //                                                       (HPEngineProgram.ProbeExec: causeevent, trigger <actor>, kill, set ...)
    //   report <png>                                      — the F12 spot report (SpotReport) at the first frame drawn after this
    //                                                       tick, its screenshot written to <png>
    //   shot <png>                                        — the first window frame drawn after this tick, also rendered offscreen
    //                                                       with the window's camera and written as PNG
    //   loadshot <png>                                    — every frame Core presents synchronously inside this tick (LoadMap
    //                                                       fade, HP2's loading screen) is also rendered offscreen and written
    //                                                       as PNG: the last one stays
    //   pad <lx> <ly> <rx> <ry> <lt> <rt> <buttons> | pad none — the gamepad state Core reads from that tick on
    //   tap <x> <y> down|move|up                          — a finger on a menu at window pixels (InputStage.OnMenuTouch; iOS touch)
    //   probe                                             — after the tick, log the menu state (page, control under the
    //                                                       cursor, Brightness, Interface Size, an open combo list, the saved
    //                                                       [HPEngine] ImageQuality)
    //   kill                                              — baseHarry.KillHarry(true) on the Core thread before the tick's input
    //                                                       (UEGameEngine.KillPlayerProbe: death -> stateDead -> slot 99 reload)
    //   click <control text>                              — on the Core thread before the tick's input: Notify(DE_Click) of the
    //                                                       open menu page's control with that Text (UEGameEngine.MenuClickProbe)
    //   quit                                              — no tick is run from this one on
    // Events of tick k are handed to InputStage where the loop hands it the polled OS events of that tick (both loops), so
    // a late or early delivery in either loop changes the digest. Real OS input is ignored, the cursor is (0, 0), the mouse
    // is never captured, the clocks Core reads (dt, LoadMap fade clock, local time) are fixed.
    //
    // STRESS (--window-stress, audit/core_thread_judge.sh): the key and mouse lines of tick k do not go to InputStage at the
    // dispatch; they are pushed into the SDL event queue (SDL_PushEvent) when tick k-1 is posted — events that arrive while
    // Core runs a tick — and reach InputStage only through the loop's own SDL_PollEvent. So the digest equals the injected
    // run's only if every tick is posted after the events queued before it were polled. Core ticks are slowed (20·(k mod 3)
    // ms, so ticks run late), and on every second tick the window loop, having found Core busy at the poll, waits for the
    // tick to end before it decides the dispatch: the interleaving in which a second read of the busy flag posts a tick
    // without its events. text and pad lines stay injected (a text event carries a pointer; the pad is not an event).
    sealed class WindowScript
    {
        public const float Dt = 1f / 60f;
        // Marks the pushed events (SDL keeps a non-zero timestamp): the isolated window ignores every other OS event.
        public const ulong OsStamp = 1;
        public bool OsEvents;
        public int Pushed;
        readonly List<(int Tick, string Verb, string Args)> _lines = new();
        public int QuitTick = int.MaxValue;
        bool _padOk; UEInput.GamepadState _pad;
        double _clock;

        public WindowScript(string path)
        {
            foreach (string raw in File.ReadAllLines(path))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line[0] == '#') continue;
                string[] p = line.Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
                int tick = int.Parse(p[0], System.Globalization.CultureInfo.InvariantCulture);
                if (p[1] == "quit") { QuitTick = Math.Min(QuitTick, tick); continue; }
                _lines.Add((tick, p[1], p.Length > 2 ? p[2] : ""));
            }
        }

        // Fixed clock for LoadMap's fade (UEGameEngineNatives.WallSeconds): one step per read.
        public double WallSeconds() => _clock += Dt;

        public IEnumerable<string> ConsoleAt(int tick)
        {
            foreach (var (t, verb, args) in _lines) if (t == tick && verb == "console") yield return args;
        }
        public IEnumerable<string> ExecAt(int tick)
        {
            foreach (var (t, verb, args) in _lines) if (t == tick && verb == "exec") yield return args;
        }
        public string ReportAt(int tick) => _lines.Find(l => l.Tick == tick && l.Verb == "report").Args;
        public string ShotAt(int tick) => _lines.Find(l => l.Tick == tick && l.Verb == "shot").Args;
        public string LoadShotAt(int tick) => _lines.Find(l => l.Tick == tick && l.Verb == "loadshot").Args;
        public bool ProbeAt(int tick) => _lines.Exists(l => l.Tick == tick && l.Verb == "probe");
        public bool KillAt(int tick) => _lines.Exists(l => l.Tick == tick && l.Verb == "kill");
        public IEnumerable<string> ClicksAt(int tick)
        {
            foreach (var (t, verb, args) in _lines) if (t == tick && verb == "click") yield return args;
        }

        // Stress: the tick's key and mouse lines into the SDL event queue, in file order (window thread).
        public unsafe void Push(int tick)
        {
            if (!OsEvents) return;
            foreach (var (t, verb, args) in _lines)
            {
                if (t != tick || verb is not ("key" or "mouse")) continue;
                string[] a = args.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                SDL.SDL_Event e = default;
                if (verb == "key")
                {
                    bool down = a[1] == "down";
                    e.key.type = down ? SDL.SDL_EventType.SDL_EVENT_KEY_DOWN : SDL.SDL_EventType.SDL_EVENT_KEY_UP;
                    // No keycode: the key is its scancode whatever the machine's layout (SdlKeyMap.LayoutScancode), as the
                    // injected line; raw != 0: not the SDL_ResetKeyboard signature (InputStage.Feed).
                    e.key.scancode = Enum.Parse<SDL.SDL_Scancode>("SDL_SCANCODE_" + a[0], true); e.key.down = down; e.key.raw = 1;
                }
                else { e.motion.type = SDL.SDL_EventType.SDL_EVENT_MOUSE_MOTION; e.motion.xrel = F(a[0]); e.motion.yrel = F(a[1]); }
                e.common.timestamp = OsStamp;
                if (!SDL.SDL3.SDL_PushEvent(&e)) throw new InvalidOperationException($"window script: SDL_PushEvent refused '{verb} {args}' of tick {tick}");
                Pushed++;
            }
        }

        // The menu state after a tick (Core thread): which page, which control the cursor is over, the Options values.
        public static string MenuProbe(UEGameEngine host)
        {
            UEObject con = host.Runtime.ViewportConsole;
            UEObject book = con?.GetProp("menuBook") as UEObject, page = book?.GetProp("curPage") as UEObject;
            UEObject root = con?.GetProp("Root") as UEObject, over = root?.GetProp("MouseWindow") as UEObject;
            string Val(UEObject combo) => ((combo?.GetProp("EditBox") as UEObject)?.GetProp("Value"))?.ToString();
            string list = "";
            for (UEObject w = root?.GetProp("FirstChildWindow") as UEObject; w is not null; w = w.GetProp("NextSiblingWindow") as UEObject)
                if (UEInterpreter.ClassIsA(w.Class, "UWindowComboList")) list = $" list={(w.GetProp("Selected") as UEObject)?.GetProp("Value")}";
            return $"page={page?.Class?.Name} over={over?.Class?.Name}:{over?.GetProp("Name")}"
                + (over is not null && UEInterpreter.ClassIsA(over.Class, "UWindowHSliderControl") ? $" value={over.GetProp("Value")}" : "")
                + $" brightness={(page?.GetProp("BrightnessSlider") as UEObject)?.GetProp("Value")} size={Val(page?.GetProp("ObjectDetailCombo") as UEObject)}"
                + $" mode={Val(page?.GetProp("ColorDepthCombo") as UEObject)} res={Val(page?.GetProp("ResolutionCombo") as UEObject)}{list}"
                + (root is null ? "" : $" root: scale={root.GetProp("GUIScale")} win={root.GetProp("WinWidth")}x{root.GetProp("WinHeight")} real={root.GetProp("RealWidth")}x{root.GetProp("RealHeight")}"
                    + $" book={book?.GetProp("WinLeft")},{book?.GetProp("WinTop")} mouse={con.GetProp("MouseX")},{con.GetProp("MouseY")} canvas={host.Runtime.FrameProducer?.ViewportX}x{host.Runtime.FrameProducer?.ViewportY}/{host.Runtime.FrameProducer?.CanvasScale}"
                    + $" quality={host.Runtime.Config?.Get(UEConfig.ScopeSystem, UEConfig.HPEngineSection, UEImageQuality.Key)}");
        }

        // The tick's input, in file order (window thread, where the loop hands InputStage the tick's polled events).
        public void Inject(HPEngine.Input.InputStage input, int tick)
        {
            foreach (var (t, verb, args) in _lines)
            {
                if (t != tick) continue;
                string[] a = args.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                switch (verb)
                {
                    case "key": if (!OsEvents) input.OnKey(Enum.Parse<SDL.SDL_Scancode>("SDL_SCANCODE_" + a[0], true), a[1] == "down"); break;
                    case "mouse": if (!OsEvents) input.OnMouseMotion(F(a[0]), F(a[1])); break;
                    case "text": input.OnTextInput(args); break;
                    case "tap": input.OnMenuTouch(F(a[0]), F(a[1]), a[2] == "down" ? true : a[2] == "up" ? false : null); break;   // a finger on a menu (window pixels; iOS touch)
                    case "button": input.OnMouseButton(int.Parse(a[0], System.Globalization.CultureInfo.InvariantCulture), a[1] == "down"); break;   // SDL button (1 left, 3 right)
                    case "pad":
                        _padOk = a[0] != "none";
                        if (_padOk)
                            _pad = new UEInput.GamepadState
                            {
                                LeftX = S(a[0]),
                                LeftY = S(a[1]),
                                RightX = S(a[2]),
                                RightY = S(a[3]),
                                LeftTrigger = S(a[4]),
                                RightTrigger = S(a[5]),
                                Buttons = uint.Parse(a[6], System.Globalization.CultureInfo.InvariantCulture),
                                Type = a.Length > 7 ? a[7] : null,
                                Faces = a.Length > 8 ? a[8].Replace(',', ' ') : null,   // optional: the SDL type name, the face labels
                            };
                        break;
                    case "console": case "probe": case "kill": case "click": case "exec": case "shot": case "loadshot": case "report": break;
                    default: throw new InvalidDataException($"window script: unknown verb '{verb}' at tick {tick}");
                }
            }
        }

        public bool ReadPad(out UEInput.GamepadState s) { s = _pad; return _padOk; }

        static float F(string s) => float.Parse(s, System.Globalization.CultureInfo.InvariantCulture);
        static short S(string s) => short.Parse(s, System.Globalization.CultureInfo.InvariantCulture);
    }

    // Per-tick state digest (--digest <file>), written on the thread that ran the tick right after UEGameEngine.Tick: every
    // live actor's gameplay projection (the fields of the harness digest, HeadlessSmoke.FormatSnapshot), the frame's
    // HUD and audio table (the camera is the view actor's projection), level time and the game/render random draw counts — hashed, one line per tick.
    static class StateDigest
    {
        static string F(float v) => v.ToString("R", System.Globalization.CultureInfo.InvariantCulture);

        public static void Write(TextWriter w, UEGameEngine host, int tick, float dt, bool menu)
        {
            UELevelRuntime rt = host.Runtime;
            var sb = new System.Text.StringBuilder();
            int n = 0;
            foreach (UEObject a in rt.Actors)
            {
                if (a is null || a.Destroyed) continue;
                n++;
                ActorSnapshot s = WorldFrameProjector.Project(a, outsideFrame: true);
                sb.Append(s.Name).Append(' ').Append(s.Class).Append(" loc=").Append(F(s.Location.x)).Append(',').Append(F(s.Location.y)).Append(',').Append(F(s.Location.z))
                  .Append(" rot=").Append(s.Rotation.Pitch).Append(',').Append(s.Rotation.Yaw).Append(',').Append(s.Rotation.Roll)
                  .Append(" vel=").Append(F(s.Velocity.x)).Append(',').Append(F(s.Velocity.y)).Append(',').Append(F(s.Velocity.z))
                  .Append(" accel=").Append(F(s.Acceleration.x)).Append(',').Append(F(s.Acceleration.y)).Append(',').Append(F(s.Acceleration.z))
                  .Append(" phys=").Append(s.Physics).Append(" zone=").Append(s.ZoneNumber).Append('/').Append(s.Leaf)
                  .Append(" base=").Append(s.Base).Append(" owner=").Append(s.Owner).Append(" state=").Append(s.State).Append(" latent=").Append(s.Latent)
                  .Append(" movetimer=").Append(F(s.MoveTimer)).Append(" anim=").Append(s.AnimSequence).Append(':').Append(F(s.AnimFrame)).Append(':').Append(F(s.AnimRate))
                  .Append(" timer=").Append(F(s.TimerRate)).Append('/').Append(F(s.TimerCounter)).Append(" lifespan=").Append(F(s.LifeSpan))
                  .Append(" touch=").Append(string.Join(',', s.Touching)).Append('\n');
            }
            WorldFrame f = rt.LatestFrame;
            if (f is not null)
            {
                foreach (HudCommand h in f.Hud)
                    sb.Append("hud ").Append(h.Kind).Append(' ').Append(F(h.X)).Append(',').Append(F(h.Y)).Append(',').Append(F(h.XL)).Append(',').Append(F(h.YL))
                      .Append(' ').Append(h.TexturePath).Append(' ').Append(h.Text).Append('\n');
                if (f.AudioChannels is { } ch)
                    foreach (var p in ch) sb.Append("chan ").Append(p is null ? "-" : $"{p.Serial} {p.Sound} {p.Playing}").Append('\n');
            }
            var nat = (UENativesCore)host.Natives;
            string map = Path.GetFileNameWithoutExtension(rt.LoadedMapPath ?? "");
            string time = F(rt.PresentedLevelTime);
            sb.Append("time ").Append(time).Append(" rand ").Append(nat.GameRandomDraws).Append(' ').Append(nat.RenderRandomDraws).Append(" map ").Append(map);
            byte[] hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(sb.ToString()));
            w.WriteLine($"tick {tick} dt={F(dt)} map={map} frame={f?.Tick} time={time} actors={n} menu={menu} rand={nat.GameRandomDraws}/{nat.RenderRandomDraws} sha={Convert.ToHexString(hash, 0, 12)}");
        }
    }

    // World digest (--world-digest <file>, judge): every Every-th tick, right after the tick like StateDigest, the hash of
    // the whole world as SaveGame serialises it (UELevelRuntime.WorldStateBytes) — every object and property, also what the
    // per-tick projection does not cover. --world-ref <file>: the first sampled tick whose hash differs from that file's
    // writes this run's world bytes to <file>.t<tick>.bin; --world-dump <tick>: write them at that tick (the baseline's side
    // of the difference). tools/save_dump.py prints the bytes as one line per field.
    static class WorldDigest
    {
        public const int Every = 20;
        public static string Path, RefPath; public static int DumpAt = -1;
        static Dictionary<int, string> _ref; static bool _dumped;

        public static void Write(UEGameEngine host, int tick)
        {
            if (tick % Every != 0) return;
            byte[] b = host.Runtime.WorldStateBytes(host.Interp);
            string sha = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(b), 0, 12);
            File.AppendAllText(Path, $"{tick} {sha}\n");
            if (tick == DumpAt) File.WriteAllBytes($"{Path}.t{tick}.bin", b);
            if (RefPath is null || _dumped) return;
            _ref ??= File.ReadAllLines(RefPath).Select(l => l.Split(' ')).ToDictionary(p => int.Parse(p[0]), p => p[1]);
            if (_ref.TryGetValue(tick, out string want) && want != sha) { _dumped = true; File.WriteAllBytes($"{Path}.t{tick}.bin", b); }
        }
    }

    // Core-frame digest (--frame-digest <file>, audit/draw_rate_judge.sh): one line per Core frame as it reaches the mixer
    // (UELevelRuntime.PresentAudioFrameNow: the tick's frames and those built inside a tick — LoadMap fade, loading, post-load,
    // save progress, al-calls): label, tick, the audio it hands the frontend (mixDt, call stops, channel table, OpenAL
    // calls), its particles, texture-animation frames, HUD, flash and pause (the camera is StateDigest's view actor), and the hash of the samples the
    // mixer queued for it. A window without an audio device (judge) drains the queue here, so every frame's samples are
    // hashed and nothing is dropped at MaxLeadSeconds. Written on the thread that builds the frame.
    static class FrameDigest
    {
        public static string Path;
        public static int Fade, Loading, Paused;   // branch counters (fade / loading Draws, paused frames) for the judge

        public static void Hook(UEGameEngine host, GameAudio audio, bool drain)
        {
            if (Path is null || audio is null) return;
            var w = new StreamWriter(Path) { AutoFlush = false };
            AppDomain.CurrentDomain.ProcessExit += (_, _) => { lock (w) w.Flush(); };
            Action<WorldFrame> feed = host.Runtime.PresentAudioFrameNow;
            var pcm = new float[0];
            host.Runtime.PresentAudioFrameNow = f =>
            {
                long before = audio.System.MixedFrames;
                feed(f);
                int n = (int)(audio.System.MixedFrames - before);
                string samples = "-";
                if (drain && n > 0)
                {
                    if (pcm.Length < 2 * n) pcm = new float[2 * n];
                    audio.System.TakeQueued(pcm, n);
                    samples = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Runtime.InteropServices.MemoryMarshal.AsBytes(pcm.AsSpan(0, 2 * n))), 0, 12);
                }
                if (f.Label == "fade") Fade++; else if (f.Label == "loading") Loading++;
                if (f.Paused) Paused++;
                lock (w) w.WriteLine(Line(f, n, samples));
            };
        }

        static string F(float v) => v.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
        static string V(UEVector v) => $"{F(v.x)},{F(v.y)},{F(v.z)}";

        // An emitter by the order it first shows up: its id is the port's object counter, which moves with every temporary copy.
        static readonly Dictionary<int, int> Emitters = new();
        static string Line(WorldFrame f, int mixed, string samples)
        {
            var sb = new System.Text.StringBuilder();
            sb.Append("stops ").AppendJoin(',', f.AudioCallStops).Append('\n');
            if (f.AudioChannels is { } ch)
                foreach (var p in ch) sb.Append("chan ").Append(p is null ? "-" : $"{p.Serial} {p.Sound} {p.Playing} {p.Started} {p.Ended} {p.Pos.ToString("R", System.Globalization.CultureInfo.InvariantCulture)}").Append('\n');
            if (f.ALCommands is { } al) foreach (var c in al) sb.Append("al ").Append(c.ToString()).Append('\n');
            foreach (ParticleInstance p in f.Particles)
                sb.Append("p ").Append(Emitters.TryGetValue(p.EmitterId, out int nth) ? nth : Emitters[p.EmitterId] = Emitters.Count).Append(' ').Append(p.Serial).Append(' ').Append(p.View).Append(' ').Append(V(p.Pos)).Append(' ').Append(V(p.Vel))
                  .Append(' ').Append(F(p.Width)).Append(' ').Append(F(p.Length)).Append(' ').Append(F(p.Alpha)).Append(' ').Append(V(p.Color)).Append(' ').Append(F(p.SpinPos))
                  .Append(' ').Append(F(p.DripTimer)).Append(' ').Append(p.TexturePath).Append('\n');
            foreach (var kv in f.TextureFrames.OrderBy(k => k.Key, StringComparer.Ordinal)) sb.Append("tex ").Append(kv.Key).Append('=').Append(kv.Value).Append('\n');
            foreach (HudCommand h in f.Hud)
                sb.Append("hud ").Append(h.Kind).Append(' ').Append(F(h.X)).Append(',').Append(F(h.Y)).Append(',').Append(F(h.XL)).Append(',').Append(F(h.YL))
                  .Append(' ').Append(h.TexturePath).Append(' ').Append(h.Text).Append(' ').Append(h.Color).Append('\n');
            sb.Append("flash ").Append(F(f.ViewFlash.R)).Append(',').Append(F(f.ViewFlash.G))
              .Append(',').Append(F(f.ViewFlash.B)).Append(',').Append(F(f.ViewFlash.W));
            byte[] hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(sb.ToString()));
            string hud = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(string.Join('|', f.Hud.Select(h => $"{h.Kind} {F(h.X)},{F(h.Y)},{F(h.XL)},{F(h.YL)} {h.TexturePath} {h.Text}")))), 0, 6);
            return $"{f.Label} tick={f.Tick} paused={f.Paused} mixDt={F(f.AudioMixDt)} mixed={mixed} pcm={samples} particles={f.Particles.Count} tex={f.TextureFrames.Count} al={f.ALCommands?.Count ?? 0} hud={f.Hud.Count}/{hud} sha={Convert.ToHexString(hash, 0, 12)}";
        }
    }
}
