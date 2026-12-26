// The HP3 game in the product (D-93): Core boots Entry and the start map on the Core thread (UEHp3Game: the same boot body as
// runtime_poc --hp3-boot) and runs the exe's main loop (Hp3Game.Run: one engine tick per frame with the measured frame time, or,
// for checks, the -BENCHMARK step 1/30 s paced in real time); each tick's viewport frame
// comes back finished (UE2FinishedFrame: Core's list, passes and texture pixels) and the frame executor draws it on the GPU device
// (UE2Executor, UE2GpuDevice). The frontend executes, presents and passes input; it decides nothing and writes no Core state
// (CLAUDE.md §2).
// Window (not --hidden-game): each tick's frame is presented once on the window's swapchain (VSYNC: the display paces the
// variable-step loop, see Run); while Core ticks on its thread, and until a fixed-step tick is due, the window only reads the OS (a present per vsync of the same frame kept the
// swapchain full, so every tick's end and EndFrame waited for the display: up to two refreshes per tick). A tick's frame is
// executed and presented while Core runs the next tick (DECISIONS "HP3 frame overlap"; HP3_OVERLAP_CHECK=1 checks that the
// next tick leaves what the executor reads of it unchanged). Input is the HP3 WinDrv's (Hp3Device):
// keys and typed characters through the window procedure (UEHp3Map.CauseInputEvent / KeyType, queued in OS order and handed
// to Core before the next tick), focus -> UInput::ResetInput, the mouse as a DirectInput buffer and GetKeyState that Core's
// UWindowsViewport::UpdateInput reads inside the player's tick. Audio: each tick's OpenAL calls of Core's device are executed
// (ALExecutor) and the tick's span is mixed into AudioSystem's frame queue, which the default output device pulls (HP1/HP2's
// output: a fixed lead, a backlog cut to it, the device mixing on while a tick is late; hidden: mixed into a counter only,
// HP3_AUDIO_OUT=1 a silent real-time device).
// The user ini is the port's own: <data>/User.ini, a copy of DefUser.ini made on the first run as the original makes its User.ini;
// the game's saves go to <data>/Save (--hp3-savedir <dir> overrides; D-93 saves); <data> is <HP3Data>/HPEngineData for the launcher's HP3 tab (--hp3-data; HPEngineProgram also keeps the run log there, the
// install is never written), <install>/HPEngineData for a direct windowed run, a temporary directory for --hidden-game.
// Checks: --hp3-key <tick>:<EInputKey name>:<ticks held> (a press before that tick, the release that many ticks later, through
// the same device path), --hp3-mouse <tick>:<dx>:<dy> (one DirectInput mouse move, read by that tick's UpdateInput), --hp3-cursor <tick>:<x>:<y> (the OS cursor moved to that client point: WM_MOUSEMOVE), --hp3-pad <tick>:<control>:<ticks held> (a synthetic gamepad, D-75 for HP3: A B X Y LB RB LT RT Back Start LS RS Up Down Left Right, LStickUp/Down/Left/Right, RStickUp/Down/Left/Right; --hp3-pad-type <SDL_GamepadType name> its type), --hp3-ticks <n> (stop after n ticks), --hp3-shot-at <tick>:<png>, --shot <png> (the last frame);
// the player's pawn Location is logged at each injected key event and at the end.
using System.Diagnostics;
using HP1.UEScript;
using HP1.UEScript.Render;
using SDL;
using static SDL.SDL3;

namespace HPEngine.Hp3
{
    static unsafe class Hp3Game
    {
        // The render device's display mode list, a platform input (DECISIONS.md D-93.s9): SDL's fullscreen modes of the primary
        // display in pixels, read once on the main thread; each SDL pixel format named as the D3DFORMAT a D3D8 adapter reports
        // for it (X8R8G8B8 0x16, A8R8G8B8 0x15, R5G6B5 0x17, X1R5G5B5 0x18, A1R5G5B5 0x19, R8G8B8 0x14, A2R10G10B10 0x23;
        // another: 0, D3DFMT_UNKNOWN).
        static Func<IReadOnlyList<(int Width, int Height, int D3DFormat)>> DisplayModes()
        {
            var modes = new List<(int, int, int)>();
            int n;
            SDL_DisplayMode** list = SDL_GetFullscreenDisplayModes(SDL_GetPrimaryDisplay(), &n);
            if (list != null)
            {
                for (int i = 0; i < n; i++)
                {
                    int fmt = list[i]->format switch
                    {
                        SDL_PixelFormat.SDL_PIXELFORMAT_XRGB8888 => 0x16,
                        SDL_PixelFormat.SDL_PIXELFORMAT_ARGB8888 => 0x15,
                        SDL_PixelFormat.SDL_PIXELFORMAT_RGB565 => 0x17,
                        SDL_PixelFormat.SDL_PIXELFORMAT_XRGB1555 => 0x18,
                        SDL_PixelFormat.SDL_PIXELFORMAT_ARGB1555 => 0x19,
                        SDL_PixelFormat.SDL_PIXELFORMAT_RGB24 => 0x14,
                        SDL_PixelFormat.SDL_PIXELFORMAT_ARGB2101010 => 0x23,
                        _ => 0,
                    };
                    modes.Add(((int)MathF.Round(list[i]->w * list[i]->pixel_density), (int)MathF.Round(list[i]->h * list[i]->pixel_density), fmt));
                }
                SDL_free(list);
            }
            Console.WriteLine($"[HP3] display modes: {string.Join(" ", modes.Select(m => $"{m.Item1}x{m.Item2}/{m.Item3:x}"))}");
            return () => modes;
        }

        public sealed class Checks
        {
            public readonly List<(int Tick, string Key, int Held)> Keys = new();
            public readonly List<(int Tick, string Png)> Shots = new();
            // --hp3-present-shot-at <tick>:<png>: that frame as the display shows it (the device gamma ramp applied), not the back buffer
            public readonly List<(int Tick, string Png)> PresentShots = new();
            // --hp3-between-shot-at <tick>:<png>: the display frame halfway between the frames of ticks <tick>-1 and <tick> (D-93
            // "HP3 display interpolation"; a check of it: tools/hp3/render_interp_check.py)
            public readonly List<(int Tick, string Png)> BetweenShots = new();
            public bool StateDigest;   // --hp3-state-digest: the digest of every live actor's properties at the end (Core idle)
            public readonly List<(int Tick, int Dx, int Dy)> Mouse = new();
            public readonly List<(int Tick, int X, int Y)> Cursor = new();
            public readonly List<(int Tick, int Ofs, int Held)> Buttons = new();
            public readonly List<(int Tick, string Event)> Sdl = new();
            // --hp3-sdl-midtick <tick>:<event>: an --hp3-sdl event that arrives while Core runs that tick (after the tick's queued
            // events, before its level tick): the window's Pump during a Core tick, at a fixed point
            public readonly List<(int Tick, string Event)> SdlMidTick = new();
            public readonly List<(int Tick, string Command)> Exec = new();
            public readonly List<(int Tick, string Actor)> Touch = new();
            public readonly List<(int Tick, string Actor)> Trigger = new();
            // --hp3-pad <tick>:<control>:<ticks held>: a synthetic gamepad (PadControl names) in place of SDL's (D-75 for HP3)
            public readonly List<(int Tick, string Control, int Held)> Pad = new();
            public bool PadGraph;    // --hp3-pad-graph: with each --hp3-pad log line, the page's pad targets and d-pad moves (Map.PadGraph)
            public string PadType;   // --hp3-pad-type <SDL_GamepadType name>: the synthetic pad's type (its Controls page labels)
            public int Ticks;
            public bool Benchmark;   // --hp3-benchmark: the fixed -BENCHMARK step (any tick-addressed check above implies it)
            // --hp3-input-window (a hidden run): a hidden SDL window for the device's OS half only (relative mode, the cursor's
            // window mapping), so a check reads what the device asks of the OS; nothing is drawn or presented on it
            public bool InputWindow;
            public bool VarStep;     // --hp3-varstep (a measurement aid): the frame time as DeltaTime with tick-addressed checks too
            public bool FixedStep => !VarStep && (Benchmark || Keys.Count + Shots.Count + PresentShots.Count + BetweenShots.Count + Mouse.Count + Cursor.Count + Buttons.Count + Sdl.Count + SdlMidTick.Count + Exec.Count + Touch.Count + Trigger.Count + Pad.Count > 0);
        }

        // Compiled optimized at once (no quick first version): this method never returns, and its quick version keeps every
        // value an expression took in a frame slot for as long as the method runs, written only while that version still
        // runs the loop. The first map's level, its actor list and its audio view sat there for the whole session, and a
        // level left until the next travel (heap dump 2026-12-24, DECISIONS "HP3: a level left leaves the memory").
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
        public static int Run(string root, string map, bool hidden, double quitAfter, string shot, (int W, int H)? debugSize, Checks checks, string dataDir, string saveDir = null)
        {
            // UGameEngine::Init's OpenWindow: Core gives the startup viewport (StartupFullscreen and the mode's size pair of the
            // ini, UEHp3Boot.StartupViewport); the window is opened at it, fullscreen when the ini says so (the canvas stretched over
            // the display, as a D3D fullscreen mode fills the screen). --size: a debug window of that size outside the ini's chain.
            // The original's WinDrv WndProc swallows SC_SCREENSAVE/SC_MONITORPOWER (0xF140/0xF170): the game window keeps the display
            // awake. Only a hidden or capture run lets it sleep (author 2026-11-29: check runs must not keep the screen on), as HP1/HP2.
            if (hidden || shot is not null) SDL_SetHint("SDL_VIDEO_ALLOW_SCREENSAVER", "1");
            // Text input is on for the whole session (SDL_StartTextInput below); without this hint SDL shows the on-screen
            // keyboard on a device without a physical one (Steam Deck), as HP1/HP2 do (HPEngineProgram, author 2026-11-18 / 2026-12-16).
            SDL_SetHint("SDL_ENABLE_SCREEN_KEYBOARD", "0");
            if (!SDL_Init(SDL_InitFlags.SDL_INIT_VIDEO | (hidden ? 0 : SDL_InitFlags.SDL_INIT_AUDIO))) { Console.Error.WriteLine("[HP3] SDL: " + SDL_GetError()); return 2; }
            UEHp3ActorNatives.DisplayModes = DisplayModes();
            // the desktop's bit depth (D3D Init's GetDeviceCaps(BITSPIXEL)): the primary display's desktop mode, bytes per pixel x 8
            SDL_DisplayMode* desk = SDL_GetDesktopDisplayMode(SDL_GetPrimaryDisplay());
            int deskBits = desk == null ? 0 : SDL_BYTESPERPIXEL(desk->format) * 8;
            Console.WriteLine($"[HP3] desktop bit depth: {deskBits}");
            UEHp3ActorNatives.DesktopBits = deskBits > 0 ? () => deskBits : null;
            // the desktop's size in pixels (a platform input, as HP1/HP2's SdlViewport.Desktop): a fullscreen viewport takes it
            // (Core: UEHp3Boot.ViewportSizeFor, NOT ORIGINAL). A hidden check run or a --size window gives none: the asked mode.
            (int W, int H) deskPx = desk == null ? (0, 0) : ((int)MathF.Round(desk->w * desk->pixel_density), (int)MathF.Round(desk->h * desk->pixel_density));
            UEHp3ActorNatives.DesktopSize = !hidden && debugSize is null && deskPx.W > 0 && deskPx.H > 0 ? () => deskPx : null;
            (bool Fullscreen, int SizeX, int SizeY) mode;
            // the settings overlay goes to the data directory (the store appInit binds before the first ini read)
            try { mode = UEHp3Boot.StartupViewport(root, null, new UEConfig.FileStore(dataDir)); }
            catch (NotSupportedException e) { Console.Error.WriteLine("[HP3] STOP: " + e.Message); return 1; }
            var vs = UEHp3Boot.ViewportSizeFor(debugSize is null && mode.Fullscreen, mode.SizeX, mode.SizeY);
            int w = debugSize?.W ?? vs.W, h = debugSize?.H ?? vs.H;
            bool fullscreen = debugSize is null && mode.Fullscreen;
            Console.WriteLine(debugSize is null ? $"[HP3] viewport {w}x{h}{(mode.Fullscreen ? " fullscreen" : " windowed")} (the ini's startup mode{((w, h) != (mode.SizeX, mode.SizeY) ? $" {mode.SizeX}x{mode.SizeY}, at the desktop's size" : "")})"
                : $"[HP3] viewport {w}x{h} (--size, a debug window; the ini's startup mode is {mode.SizeX}x{mode.SizeY}{(mode.Fullscreen ? " fullscreen" : " windowed")})");
            string saves = saveDir ?? Path.Combine(dataDir, "Save");
            Console.WriteLine($"[HP3] settings: {dataDir}; saves: {saves}");
            MainThread.Bind();
            using var core = new CoreThread();
            var sw = Stopwatch.StartNew();
            UEHp3Game game = null;
            // NOT ORIGINAL (DECISIONS 2026-12-13 "HP3 gap journal"): the "[Gap] " lines of what the port does not do yet, into
            // the console and so the run log (Core's UEGapJournal, an observer; tools/hp3_gaplog_summary.py reads them)
            var gaps = HP1.Core.UEGapJournal.Current = new HP1.Core.UEGapJournal(Console.WriteLine) { Map = "Entry" };
            gaps.GameTime = () => game?.Map?.Level?.TimeSeconds ?? 0;
            gaps.Interp = () => game?.Map?.Interp;
            gaps.HookTrace();
            AppDomain.CurrentDomain.UnhandledException += (_, e) => gaps.Close("crash: " + (e.ExceptionObject is Exception x ? $"{x.GetType().Name}: {x.Message}" : e.ExceptionObject));
            gaps.Event($"run start {map}");
            try { OnCore(core, () => game = UEHp3Game.Start(root, map, Console.WriteLine, w, h, null, saves, (mode.SizeX, mode.SizeY))); }
            catch (Exception e) { Console.Error.WriteLine($"[HP3] STOP booting {map}: {e.GetType().Name}: {e.Message}"); Console.Error.WriteLine(e.StackTrace); GapStop(gaps, e); return 1; }
            UEReadAhead.StartHp3(root);   // a first spell hit, door or line otherwise waits for the disk inside its tick (35-60 ms on the Deck)
            Console.WriteLine($"[HP3] {map} booted in {sw.ElapsedMilliseconds} ms ({game.Map.Level.Actors.Count(a => a is not null)} actors)");

            UE2FinishedFrame frame = null;
            using var dev = UE2GpuDevice.Create(w, h, o => frame?.Images.GetValueOrDefault(o), false);
            if (dev is null) { Console.Error.WriteLine("[HP3] " + UE2GpuDevice.Error); return 2; }
            dev.Label = o => frame?.Labels.GetValueOrDefault(o);
            Console.WriteLine($"[HP3] GPU: {dev.Driver}{dev.Adapter}");
            // NOT ORIGINAL (D-53 for HP3): the world textures' anisotropy, the player's [HPEngine] Anisotropy (read once on Core's thread)
            int anisotropy = 16;
            try { OnCore(core, () => anisotropy = UEConfig.Global?.Anisotropy ?? 16); }
            catch (Exception e) { Console.Error.WriteLine($"[HP3] STOP: {e.GetType().Name}: {e.Message}"); return 1; }
            dev.Anisotropy = anisotropy;
            // NOT ORIGINAL (D-93 "HP3 display interpolation", coordinator 2026-12-16): display frames between the logic ticks, HP1/HP2's
            // [HPEngine] SmoothMotion key; on unless it is False, as in HP1/HP2 (the author's decision 2026-12-17)
            bool smooth = true;
            try { OnCore(core, () => smooth = UEConfig.Global?.SmoothMotion ?? true); }
            catch (Exception e) { Console.Error.WriteLine($"[HP3] STOP: {e.GetType().Name}: {e.Message}"); return 1; }
            var interp = smooth ? new UE2Interp() : null;
            if (interp is not null) dev.Volatile = interp.SlotBuffer;
            Console.WriteLine($"[HP3] anisotropy {dev.Anisotropy} on world textures (D-53)");
            SDL_Window* window = null;
            if (!hidden)
            {
                // HP3 UWindowsViewport::OpenWindow creates the window with the empty wide string at WinDrv 0x11155320 (.data, its
                // only reference the push at 0x11104eb2); UpdateWindowFrame then sets the caption: Core's
                // UELocalization.ViewportCaption (HPMenu [All] gametitle_1), the window created with it directly.
                string caption = "";
                try { OnCore(core, () => caption = UELocalization.ViewportCaption()); }
                catch (Exception e) { Console.Error.WriteLine($"[HP3] STOP: {e.GetType().Name}: {e.Message}"); return 1; }
                window = SDL_CreateWindow(caption, w, h, SDL_WindowFlags.SDL_WINDOW_RESIZABLE | SDL_WindowFlags.SDL_WINDOW_HIGH_PIXEL_DENSITY | (fullscreen ? SDL_WindowFlags.SDL_WINDOW_FULLSCREEN : 0));
                if (window == null || !dev.ClaimWindow(window)) { Console.Error.WriteLine("[HP3] window: " + (window == null ? SDL_GetError() : UE2GpuDevice.Error)); return 2; }
                SDL_StartTextInput(window);
                // The window icon: HP3 ships no .ico in System/; Help/hppoa.ico holds the same 48/32/16 images as hppoa.exe's
                // own icon resource (the one the original's window shows), byte for byte.
                Program.SetWindowIcon(window, UEInstallPath.File(Path.Combine(root, "Help", "hppoa.ico")) ?? Path.Combine(root, "Help", "hppoa.ico"));
            }
            SDL_Window* inputWindow = window;
            if (hidden && checks.InputWindow && (inputWindow = SDL_CreateWindow("", w, h, SDL_WindowFlags.SDL_WINDOW_HIDDEN)) == null)
            { Console.Error.WriteLine("[HP3] input window: " + SDL_GetError()); return 2; }
            var input = new Hp3Device(inputWindow, w, h);
            bool captured = false, look = false, windowFull = fullscreen;
            // The viewport's mode and size Core set (UEHp3Map.ToggleFullscreen, ResizeViewport), executed on the window and device:
            // the device's canvas at the frame's size, the window fullscreen or at that size, the OS cursor captured or free.
            bool WindowIs(int ww, int wh) { int cw, ch; SDL_GetWindowSize(window, &cw, &ch); return cw == ww && ch == wh; }
            void ApplyViewport(UE2FinishedFrame f, bool full, bool capture)
            {
                // leaving fullscreen first, so the window's size below is the windowed one (not the restored frame's)
                if (full != windowFull && !full)
                {
                    windowFull = full;
                    if (window != null) SDL_SetWindowFullscreen(window, false);
                }
                if (f is not null && f.Width > 0 && (f.Width != dev.Width || f.Height != dev.Height))
                {
                    dev.Resize(f.Width, f.Height);
                    input.Resize(f.Width, f.Height);
                    Console.WriteLine($"[HP3] viewport {f.Width}x{f.Height}{(full ? " fullscreen" : " windowed")} (Core's ResizeViewport)");
                    if (window != null && !full && !WindowIs(f.Width, f.Height)) SDL_SetWindowSize(window, f.Width, f.Height);
                }
                if (full != windowFull)
                {
                    windowFull = full;
                    if (window != null) SDL_SetWindowFullscreen(window, full);
                }
                if (capture != captured) { captured = capture; input.Capture(captured); }
            }
            // LoadMap's PaintProgress (a level travel without ?quiet): Core hands the old level's loading frame over and waits
            // while the window executes and presents it (MainThread.Invoke: Core is idle meanwhile)
            int hLoads = 0;   // loading frames Core handed over (the hitch line's `load`)
            game.PresentLoading = f => MainThread.Invoke(() =>
            {
                hLoads++;
                if (f.List is null) { Console.WriteLine($"[HP3] loading frame {f.Name}: refused by Core: {f.Refused}"); return; }
                // the device's texture pixels come from the frame it executes (`frame` feeds UE2GpuDevice's provider)
                UE2FinishedFrame shown = frame;
                frame = f;
                try
                {
                    if (f.Width > 0 && (f.Width != dev.Width || f.Height != dev.Height)) { dev.Resize(f.Width, f.Height); input.Resize(f.Width, f.Height); }
                    var lx = new UE2Executor(dev, o => f.Labels.TryGetValue(o, out string l) ? l : o.ToString());
                    lx.Execute(f.List);
                    // --hp3-shot-at -1:<png>: the first loading frame's picture
                    string loadShot = checks.Shots.FirstOrDefault(s => s.Tick == -1).Png;
                    byte[] px = dev.EndFrame(0x000000ff, out _, download: loadShot is not null);
                    if (loadShot is not null && px is not null)
                    {
                        Png.WriteOpaque(loadShot, dev.Width, dev.Height, px);
                        checks.Shots.RemoveAll(s => s.Tick == -1);
                        Console.WriteLine($"[HP3] shot {loadShot} of loading frame {f.Name} (wide HUD groups={UE2HudAnchor.LastGroups} pictures={UE2HudAnchor.LastPictures} scaled={UE2HudAnchor.LastScaled} k={UE2HudAnchor.LastK})");
                    }
                    if (window != null) dev.PresentLast();
                }
                finally { frame = shown; }
                Console.WriteLine($"[HP3] loading frame {f.Name}: commands={f.List.Commands.Count}");
            });
            // The gamepad (improvement D-75 for HP3, NOT ORIGINAL; Core UEInput.Hp3Gamepad.cs): its state is read on the window thread
            // before each tick (SDL updates it in the event pump) and handed to Core's poll; a check run (--hp3-pad) feeds a
            // synthetic pad instead, a hidden run without one has no pad.
            UEInput.GamepadState padState = default;
            bool padOk = false;
            var padHeld = new List<(int Until, string Control)>();
            int padCursorSeq = 0;
            try { OnCore(core, () => { game.Map.Unported = Unported; game.Map.BindInputDevice(input.KeyDown, input.ReadMouse); game.Map.BindGamepad((out UEInput.GamepadState s) => { s = padState; return padOk; }); captured = !game.Map.WindowsMouseAvailable; look = game.Map.WindowedMouseLook; }); }
            catch (Exception e) { Console.Error.WriteLine($"[HP3] STOP: {e.GetType().Name}: {e.Message}"); GapStop(gaps, e); return 1; }
            input.Capture(captured);
            input.Look(look);
            Console.WriteLine($"[HP3] mouse: {input.MouseState}");
            Console.WriteLine(hidden ? "[HP3] input: injected keys only (--hp3-key), no window" : "[HP3] input: the window's keyboard and mouse (HP3 WinDrv path)");

            var refused = new SortedDictionary<string, int>(StringComparer.Ordinal);
            UEALAudio device = game.Map.Audio?.Device;
            // The mix rate: 44100, HP1/HP2's mixer rate (D-50, NOT ORIGINAL for HP1's Galaxy) and the rate HP3's ALAudio asks of its
            // OpenAL device (alcCreateContext's attributes ALC_FREQUENCY 0x1007 = 0xac44, FUN_10008ed0 [HP3 ALAudio 0x1000903a..
            // 0x10009047], the DLL's only 0xac44); was HP1's Galaxy 22050 (DECISIONS 2026-12-13 "HP3: HP1/HP2 improvements").
            // The output is HP1/HP2's (AudioSystem: the frame queue the device pulls with HP2's ALAudio lead, the backlog a late
            // tick delivers cut to it, the device mixing the current sources on while a tick is late; it was a queue of its own
            // that played a load's span late and dropped the following ticks' audio, author 2026-12-14). No Galaxy voices.
            var sounds = device is null ? null : new Hp3Sounds(() => game.Map.Audio);
            var audio = device is null ? null : new HPEngine.Audio.AudioSystem(sounds, new HPEngine.Audio.CoreMusicSource(), outputRate: HPEngine.Audio.AudioMixer.DefaultRate);
            if (audio is not null) audio.AL = new HPEngine.Audio.ALExecutor(UEALAudio.MaxSources, audio.Mixer.Rate, sounds, new HPEngine.Audio.CoreMusicSource());
            HPEngine.Audio.AudioOutput audioOut = null;
            bool nullOut = hidden && Environment.GetEnvironmentVariable("HP3_AUDIO_OUT") == "1";   // a measurement aid: the queue's counts of a hidden run
            if (audio is not null && (!hidden || nullOut))
            {
                audioOut = new HPEngine.Audio.AudioOutput(audio);
                if (!(nullOut ? audioOut.OpenPacedNull(out string err) : audioOut.Open(out err))) { Console.Error.WriteLine("[HP3] audio output: " + err); audioOut = null; }
            }
            Console.WriteLine(device is null ? "[HP3] audio: no Engine->Audio" : audioOut != null ? $"[HP3] audio: ALAudio device -> {(nullOut ? "a silent real-time device" : "the default output")}" : "[HP3] audio: ALAudio device, mixed without output");
            bool audioLog = Environment.GetEnvironmentVariable("HP3_FRAME_LOG") == "1";   // with the frame lines: one per drain
            long audioT0 = Stopwatch.GetTimestamp();
            // One drain's audio (a tick's end, or LoadMap's at the loading frame: UEHp3Game.PresentAudio): the span the device clock
            // advanced is mixed with the sources as they were, then the calls apply (HP2's order). The sounds the calls attach are
            // decoded before the queue's lock is taken, so the device plays on meanwhile, and at once on the CPU's cores (the
            // first ticks of a level attach a few hundred: 0.36 s on one core after a GroundsHub load).
            // THE LEVEL'S REACH LIST (rule 3, DECISIONS 2026-12-24), after the tick that loaded a level: Core names the sounds the
            // level can play and reads their data (UEHp3Map.BuildReach); their decodes start here on pool threads, so a first
            // play finds the samples. NOT ORIGINAL moment: the original converts a sound at its first PlaySound (the shipped
            // ini's UsePrecache=False); the samples are the same. HPENGINE_TEST_PREPARE=reach|sounds: an empty list (the mutant:
            // the counter's "sounds" rise).
            void PrepareReach(int tick)
            {
                long t0 = Stopwatch.GetTimestamp();
                UEHp3Map.ReachList reach = null;
                OnCore(core, () => reach = game.Map.BuildReach());
                int started = sounds is null ? 0 : sounds.PrepareAhead(reach.Sounds);
                Console.WriteLine(FormattableString.Invariant($"[Prepare] hp3 map={game.Map.Name} tick={tick}: reach: sounds {reach.Sounds.Count} (read now {reach.Read}, {reach.Bytes / 1048576.0:F1} MB, not read {reach.Failed}, Core {reach.Ms:F0} ms), decodes started {started} ({(sounds?.AheadSamples ?? 0) * 2 / 1048576.0:F0} MB of samples so far); {Stopwatch.GetElapsedTime(t0).TotalMilliseconds:F0} ms"));
            }
            Action showDue = null;   // the display frames due now (ShowSlots at the wall clock), set once the display loop exists
            void ApplyAudio((UEALAudio.Command[] Calls, double Dt) a, int tick)
            {
                long ap0 = Stopwatch.GetTimestamp();
                // a tick's drain (not a loading frame's): the display frames due while the new sounds decode are shown meanwhile
                // (render scheduling only: the window thread waits for the decode as before, Core stays idle)
                sounds.Prepare(a.Calls.Where(c => ((c.Op == "Buffer" && c.A != 0f) || (c.Op == "QueueBuffers" && !c.Ogg)) && c.Sound is not null).Select(c => c.Sound),
                    tick >= 0 ? showDue : null);
                long ap1 = Stopwatch.GetTimestamp();
                s_hitchPrepMs += (ap1 - ap0) * 1000.0 / Stopwatch.Frequency; s_gapPrepMs += (ap1 - ap0) * 1000.0 / Stopwatch.Frequency;
                if (sounds.TakeNew() is var sn && sn > 0) HPEngine.PlayBudget.WindowFirst("sounds", sn, (ap1 - ap0) * 1000.0 / Stopwatch.Frequency);
                audio.ApplyFrame(tick, Array.Empty<int>(), (float)a.Dt, Array.Empty<UEGalaxyAudio.Playback>(), 0, default, NoGalaxy.World);
                lock (audio.Gate) audio.AL.Execute(a.Calls);
                audioOut?.ThrowIfFaulted();
                s_hitchAudioMs += (Stopwatch.GetTimestamp() - ap1) * 1000.0 / Stopwatch.Frequency;
                if (audioLog) Console.WriteLine(FormattableString.Invariant($"[HP3audio] tick={tick} t={Stopwatch.GetElapsedTime(audioT0).TotalMilliseconds:F1} span={a.Dt * 1000:F1} calls={a.Calls.Length} underruns={audio.QueueUnderruns} dropped={audio.QueueDropped} topups={audio.TopUpFrames}"));
            }
            if (audio is not null) game.PresentAudio = a => MainThread.Invoke(() => ApplyAudio(a, -1));
            bool vpFull = windowFull, vpCapture = captured, vpLook = look;
            ushort[] vpGamma = null;
            (UEALAudio.Command[] Calls, double Dt) tickAudio = default;
            // RULE 2 (DECISIONS 2026-12-23 "A frame never waits for a tick"): the window thread's audio work for a finished tick
            // (decode, mix, the AL calls: about 1.3 ms) does not hold up the next tick's start. With the frame time as the step
            // it is done after the next tick has been started or while the loop waits for the tick's time, in the ticks' order
            // and before any loading frame's audio of the next tick (those are served after it, MainThread.Service). The fixed
            // check steps apply it at the tick's end as before.
            (UEALAudio.Command[] Calls, double Dt) dueAudio = default; int dueAudioTick = -1;
            void DueAudio() { if (dueAudioTick < 0) return; int t = dueAudioTick; dueAudioTick = -1; ApplyAudio(dueAudio, t); }
            int ticks = 0, frames = 0, coreRefused = 0, movieFrames = 0;
            byte[] last = null;
            double coreMs = 0;
            // The exe's main loop step [hppoa_nocd.exe FUN_1090e3a0, disasm 0x1090e418..0x1090e4d3]: DeltaTime = (float)(appSeconds -
            // LastTime) (x87 at PC53, fstps), LastTime = appSeconds (first: the loop's constructor FUN_1090e0a0), Engine->Tick(DeltaTime)
            // (vtable +0x6c); under GIsBenchmarking (or RECORDMOVIE) Engine->Tick(0x3d088889 = 1/30) instead. Then, not benchmarking,
            // Engine->GetMaxTickRate() (+0xa8) > 0 sleeps the rest of 1/rate [0x1090e545..0x1090e5cf]: UGameEngine::GetMaxTickRate
            // [HP3 Engine 0x10418ad0] is 0.0 with no NetDriver (Level +0x40) and no DemoRecDriver (+0x8c), so a standalone game
            // never sleeps: its rate is the present's (D3DDrv: fullscreen UseVSync=true -> D3DPRESENT_INTERVAL_ONE; windowed D3D8
            // DISCARD -> no wait). The port's window presents with VSYNC, so a frame per display refresh; ULevel::Tick clamps the
            // level step to [0.0005, 0.4] (UEHp3Tick.LevelTick). The fixed path (checks.FixedStep): the -BENCHMARK step paced in real
            // time, reproducible for the checks and the census (DECISIONS "HP3 main loop: the frame time").
            bool fixedStep = checks.FixedStep;
            float step = UEHp3Map.BenchmarkStep;
            var wall = Stopwatch.StartNew();
            double lastTime = 0;   // LastTime (the loop's +0x10): the wall clock of the previous tick
            Console.WriteLine(fixedStep ? "[HP3] main loop: fixed step 1/30 s (-BENCHMARK; a check)" : "[HP3] main loop: one tick per frame, DeltaTime = the frame time");
            UEHp3Perf.Phases = UEHp3Perf.On || Environment.GetEnvironmentVariable("HP3_PHASES") != "0";
            var perf = UEHp3Perf.On ? new Hp3Perf() : null;   // HP3_PERF=1: the per-phase lines (tools/hp3/perf_harness.sh)
            Hp3Perf.SetGpuWait(hidden);
            // the journal's rate line every FpsEvery s of wall time: frames and ticks per second, Core / executor / present ms per frame
            const double FpsEvery = 10;
            const double MinTickSeconds = UEHp3Map.MinTickSeconds;   // the logic rate cap (NOT ORIGINAL, see the loop)
            // Frame pacing (render scheduling, NOT ORIGINAL; DECISIONS 2026-12-13 "HP3 frame pacing on the display's refresh"): the
            // ticks are paced on a grid of a whole number of display refreshes (at most 90 ticks/s: 120 Hz -> 60, 144 Hz -> 72,
            // 60 Hz -> 60), so every frame stays on the screen equally long and DeltaTime matches the time it is shown; while the
            // ticks miss the grid (a frame costs more than its refreshes) one more refresh per tick is taken, and one less when the
            // frames fit again. With no display rate (a hidden run without HP3_PACE_HZ) the plain 1/90 s minimum.
            // Under gamescope (Steam Deck Game Mode) the rate frames are shown at is Steam's published frame limit / panel
            // refresh (GamescopeRate, read once a second as HP1/HP2's loop does; the window's mode says 90 whatever the limit);
            // HP3_PACE_HZ (a measurement) still wins.
            // With display interpolation (SmoothMotion, the default) there is no grid (DECISIONS 2026-12-17 "HP3 logic rate without
            // the refresh grid"): a tick starts when the last one ended and 1/90 s passed (Hp3Pacer.Mode.Free), and the display
            // shows each refresh the game time a measured lag back (PresentTimed / ShowSlots); the grid stays for SmoothMotion=False.
            double gsHz = 0, gsReadAt = double.NegativeInfinity;
            double PaceHz() => gsHz > 0 && Environment.GetEnvironmentVariable("HP3_PACE_HZ") is null ? gsHz : DisplayHz(window);
            void ReadGamescope(double now)
            {
                if (window == null || !HPEngine.GamescopeRate.Active || now - gsReadAt < 1.0) return;
                bool first = double.IsNegativeInfinity(gsReadAt);
                gsReadAt = now;
                var (gsLimit, gsRefresh) = HPEngine.GamescopeRate.Read();
                double hz = HPEngine.GamescopeRate.Hz(gsLimit, gsRefresh);
                if (first || hz != gsHz) Console.WriteLine($"[HP3] gamescope {HPEngine.GamescopeRate.Server}: GAMESCOPE_FPS_LIMIT {gsLimit}, GAMESCOPE_DISPLAY_REFRESH_RATE_FEEDBACK {gsRefresh} -> {hz} Hz");
                gsHz = hz;
            }
            ReadGamescope(0);
            var paceMode = Environment.GetEnvironmentVariable("HP3_PACING") switch
            {
                "grid" => Hp3Pacer.Mode.Grid,
                _ => Hp3Pacer.Mode.Free,
            };
            var pace = new Hp3Pacer(PaceHz(), MinTickSeconds, perTickWork: interp is not null, paceMode);
            if (!hidden || pace.Hz > 0) Console.WriteLine($"[HP3] frame pacing: {pace}");
            if (pace.Hz > 0) dev.Presents.Asked = pace.Hz;
            HPEngine.WindowsTimer.Log("[HP3]");
            HPEngine.SystemLoad.Start();
            // HP3_FRAME_LOG=1 (a measurement aid): one line per presented frame - its tick's wall start, DeltaTime and Core ms, the
            // frame's executor and EndFrame+present ms and the wall time it was handed to the display (tools/hp3/frame_pacing.py)
            bool frameLog = Environment.GetEnvironmentVariable("HP3_FRAME_LOG") == "1";
            double pendStart = 0, pendDt = 0, pendCore = 0;
            // HP3_FRAME_LOG: the presented display frame's refresh time and alpha ([HP3disp]); the pending frame's tick start and
            // DeltaTime (the game time it shows: start - (1 - alpha) * dt)
            double dispW = 0, dispA = 1, pendingStart = 0, pendingDt = 0; bool dispSeq = false;
            double seqStart = 0, seqDt = 0, nextW = double.NaN; bool seqTimed = false;
            double fpsT0 = 0, fpsCore = 0, fpsExec = 0, fpsPresent = 0;
            int fpsTicks0 = 0, fpsFrames0 = 0;
            double next = 0;
            // The hitch line (a diagnostic of the frontend's own timings, reads only; no pacing or Core state): a tick's interval from
            // its start to the next tick's start longer than max(50 ms, 3 pacer periods) is one "[HP3] hitch" line in the journal, at
            // most one per second (the rest counted: "N more suppressed"); a level load / travel is marked `load`, a tick Core ended before Draw (queued save, travel) `noframe`, never hidden.
            // HPENGINE_TEST_STALL_TICK=<n>: a test hook (tools/hp3/hitch_log_check.py), 200 ms sleep inside tick n; inert unset.
            // HPENGINE_TEST_CORE_SCALE=<k> (a test hook, a slower machine's Core on a fast one): the Core thread spins (k - 1) times the
            // tick's own time after each tick; inert unset
            double coreScale = double.TryParse(Environment.GetEnvironmentVariable("HPENGINE_TEST_CORE_SCALE"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double csk) ? csk : 1;
            int stallTick = int.TryParse(Environment.GetEnvironmentVariable("HPENGINE_TEST_STALL_TICK"), out int st) ? st : -1;
            // pump-gap: the longest interval between the window thread's turns of its wait loop while Core ticked (each turn serves
            // Core's requests and pumps the OS events with a window): a level load that keeps the window answering the OS shows a
            // small gap however long the load (tools/hp3/travel_loading_check.py). pump-parts: that longest turn's own time as
            // serve/show/os ms (Core's requests, the display frames between ticks, the OS event pump); the rest of the gap is the wake-up wait
            double hPumpServe = 0, hPumpShow = 0, hPumpOs = 0;
            double hStart = -1, hCore = 0, hExec = 0, hPresent = 0, hWaitFrom = double.NaN, hLogAt = double.NegativeInfinity, hPumpGap = 0;
            int hTick = 0, hDiv = 0, hSuppressed = 0, hG0 = 0, hG1 = 0, hG2 = 0, hLoadsAtStart = 0;
            long hDropped = 0;
            string hMap = "", hTravel = null; bool hSave = false;
            DateTime hWall = default;
            void HitchEnd(double now, Hp3Pacer pc)
            {
                if (hStart < 0) return;
                double totalMs = (now - hStart) * 1000, periodMs = 1000 * pc.PeriodSeconds;
                if (totalMs <= Math.Max(50, 3 * periodMs)) return;
                var newPipes = dev.TakeNewPipelines();
                var tags = new List<string>();
                if (hTravel is not null) tags.Add($"load travel={hTravel}");
                else if (hLoads != hLoadsAtStart) tags.Add("load");
                if (hSave) tags.Add("noframe");
                bool load = hTravel is not null || hLoads != hLoadsAtStart;
                if (!load && now - hLogAt < 1) { hSuppressed++; return; }
                if (hSuppressed > 0) { Console.WriteLine($"[HP3] hitch: {hSuppressed} more suppressed"); hSuppressed = 0; }
                hLogAt = now;
                double waitMs = double.IsNaN(hWaitFrom) ? 0 : (now - hWaitFrom) * 1000;
                long dr = (audio is null ? 0 : (long)audio.QueueDropped) - hDropped;
                string gcs = FormattableString.Invariant($"{GC.CollectionCount(0) - hG0}/{GC.CollectionCount(1) - hG1}/{GC.CollectionCount(2) - hG2}");
                Console.WriteLine(FormattableString.Invariant($"[HP3] hitch tick={hTick} map={hMap} wall={hWall:HH:mm:ss.fff} total={totalMs:F1} core={hCore:F1} exec={hExec:F1} present={hPresent:F1} wait={waitMs:F1} div={hDiv} gc={gcs}")
                    + (audio is null ? "" : $" audio-dropped={dr}") + FormattableString.Invariant($" pump-gap={hPumpGap:F1} sound-prep={s_hitchPrepMs:F1} sound-wait={Hp3Sounds.TakeWaitMs():F1} audio-apply={s_hitchAudioMs:F1}")
                    + (sounds?.TakeLargest() is { } big ? " sound-new=" + big : "") + (newPipes.Count == 0 ? "" : FormattableString.Invariant($" new-pipelines={newPipes.Count}/{newPipes.Ms:F1}ms"))
                    + FormattableString.Invariant($" pump-parts={hPumpServe:F1}/{hPumpShow:F1}/{hPumpOs:F1}") + HPEngine.WindowJournal.State(window) + (tags.Count == 0 ? "" : " " + string.Join(" ", tags)));
            }
            var held = new List<(int Until, string Key)>();
            var heldButtons = new List<(int Until, int Ofs)>();
            // HP3_PERF_UNPACED=1 (a measurement aid): the fixed step's ticks back to back, not paced in real time (the frame rate
            // of a reproducible run, tools/hp3/perf_harness.py)
            bool unpaced = Environment.GetEnvironmentVariable("HP3_PERF_UNPACED") == "1";
            // The last tick's finished frame, executed while Core runs the next tick (or before a fixed-step wait); `frame` is
            // the one the device executes (its texture pixels feed the device's provider).
            UE2FinishedFrame ticked = null, pending = null;
            int pendingTick = 0;
            bool frameSeq = Environment.GetEnvironmentVariable("HP3_FRAME_SEQ") == "1";
            bool overlapCheck = Environment.GetEnvironmentVariable("HP3_OVERLAP_CHECK") == "1";
            int allocWatchFrom = int.TryParse(Environment.GetEnvironmentVariable("HP3_ALLOC_WATCH_FROM"), out int awf) ? awf : 600;
            using var frameDigest = Hp3FrameDigest.FromEnv();   // HP3_FRAME_DIGEST=<file>: a check aid, inert unset
            UE2FinishedFrame checkFrame = null; long[] checkFp = null; int overlapChecked = 0, overlapChanged = 0;
            // the same check over every frame the window holds when it posts a tick (UE2FrameRecycle: Core reuses only the buffers
            // of frames below the lowest it is told): the frames' fingerprints and the interpolation history's pose arrays
            var heldFrames = new List<(UE2FinishedFrame F, long[] Fp)>(); var heldPoses = new List<float[]>(); var heldPoseFp = new List<long>();
            int heldChecked = 0, heldChanged = 0;
            // A finished frame executed on the device and presented: the executor's list, the movie surface, a check's shot.
            // between: a display frame between two ticks (UE2Interp; cmds its command list, null: the tick's own) - no shot, SHOT
            // or movie count of the tick's frame; betweenShot: a check's picture of it
            int betweenFrames = 0;
            bool timeLog = Environment.GetEnvironmentVariable("HP3_MATERIAL_TIME_LOG") == "1";   // a check aid (UE2Interp.TimeProbe)
            UE2Interp timeProbe = null;
            var levelsSeen = new List<WeakReference<object>>();   // the [Mem] line: the levels visited that are still in memory
            string LevelsInMemory() { levelsSeen.RemoveAll(w => !w.TryGetTarget(out _)); return $"levels in memory {levelsSeen.Count}; {dev.TextureMemory()}"; }
            int budgetEntry = 1;   // PlayBudget.Presented's entry: 1 the next frame is a level's first, 2 the excused frames after it
            int budgetLoadUntil = LoadSettle.Again + 2;   // PlayBudget: frames up to this tick belong to a level load (its first two ticks and first frame)
            void Show(UE2FinishedFrame f, int tick, bool between = false, IReadOnlyList<UE2RenderCommand> cmds = null, string betweenShot = null)
            {
                frame = f;
                var ex = new UE2Executor(dev, o => f.Labels.TryGetValue(o, out string l) ? l : o.ToString());
                int before = dev.Draws;
                long a0 = GC.GetAllocatedBytesForCurrentThread();
                long f0 = Stopwatch.GetTimestamp();
                double budgetLate = HPEngine.PlayBudget.On && dispSeq ? Math.Max(0, (wall.Elapsed.TotalSeconds - dispW) * 1000) : 0;   // a display frame's start after its refresh's grid time
                ex.Execute(f.List, cmds);
                long f1 = Stopwatch.GetTimestamp();
                if (timeLog)
                {
                    if (interp is null) (timeProbe ??= new UE2Interp()).Advance(f);   // interpolation off: the tick frames' own values
                    if ((interp ?? timeProbe).TimeProbe(f, cmds, o => o is not null && f.Labels.TryGetValue(o, out string l) ? l : "?") is { } tp)
                        Console.WriteLine($"[HP3] material time: tick {tick} {(between ? "between" : "own")}{(between && cmds is null ? " (the tick's list)" : "")} {tp}");
                }
                if (f.List.MovieSurface is { } movie) { dev.ReplaceFrame(movie, f.List.MovieWidth, f.List.MovieHeight, f.List.MovieRect); if (!between) movieFrames++; }
                foreach (var kv in ex.Refused) { refused[kv.Key] = refused.GetValueOrDefault(kv.Key) + kv.Value; gaps.Note("executor", kv.Key, count: kv.Value, script: false); }
                string shotNow = between ? null : checks.Shots.FirstOrDefault(s => s.Tick == tick).Png;
                bool want = shot is not null || shotNow is not null || betweenShot is not null || !between && f.ShotFile is not null;
                // HPE_FLICKER (a check aid, FlickerWatch.cs): a hidden run's presented frame read back and compared with its neighbours
                double flickT = FlickerWatch.On && hidden ? game?.Map?.Level?.TimeSeconds ?? 0 : 0;
                bool flick = FlickerWatch.On && hidden && FlickerWatch.Wants(flickT);
                byte[] shown = dev.EndFrame(0x000000ff, out _, download: want || flick);
                last = shown ?? last;
                if (flick && shown is not null)
                    FlickerWatch.Frame((byte[])shown.Clone(), dev.Width, dev.Height, flickT, FormattableString.Invariant($"tick{tick}{(between ? "b" : "t")}"), k =>
                    {
                        UE2Executor.ViewJitter = k == 0 ? null : FlickerWatch.Offset(k);
                        try { new UE2Executor(dev, o => f.Labels.TryGetValue(o, out string l) ? l : o.ToString()).Execute(f.List, cmds); }
                        finally { UE2Executor.ViewJitter = null; }
                        if (f.List.MovieSurface is { } again) dev.ReplaceFrame(again, f.List.MovieWidth, f.List.MovieHeight, f.List.MovieRect);
                        return dev.EndFrame(0x000000ff, out _, download: true);
                    });
                if (between) betweenFrames++;
                if (betweenShot is not null && last is not null) { Png.WriteOpaque(betweenShot, dev.Width, dev.Height, last); Console.WriteLine($"[HP3] between shot {betweenShot} before tick {tick}'s frame: {interp?.LastSummary() ?? "0 transforms interpolated"}"); }
                // the game's SHOT (F9 / PrintScrn): Core named the file, this frame's pixels go there as appCreateBitmap writes them
                if (!between && f.ShotFile is { } sf && last is not null) { File.WriteAllBytes(sf, UEHp3Shot.Bitmap(last, dev.Width, dev.Height)); Console.WriteLine($"[HP3] SHOT {sf}"); }
                long fEnd = Stopwatch.GetTimestamp();
                fpsExec += (f1 - f0) * 1000.0 / Stopwatch.Frequency;
                fpsPresent += (fEnd - f1) * 1000.0 / Stopwatch.Frequency;
                hExec += (f1 - f0) * 1000.0 / Stopwatch.Frequency;
                hPresent += (fEnd - f1) * 1000.0 / Stopwatch.Frequency;
                if (perf is not null) { long f2 = Stopwatch.GetTimestamp(); if (Hp3Perf.GpuWait) dev.WaitIdle(); perf.Frame(f0, f1, f2, Stopwatch.GetTimestamp(), GC.GetAllocatedBytesForCurrentThread() - a0); }
                // HP3_PERF (a measurement aid): a present more than 22 ms after the previous one, with what the window thread did
                // meanwhile - the GC's pause, the new sounds decoded, this frame's executor and present
                if (perf is not null)
                {
                    long gEnd = Stopwatch.GetTimestamp(); TimeSpan gp = GC.GetTotalPauseDuration(); int gc0 = GC.CollectionCount(0), gc1 = GC.CollectionCount(1);
                    double gapMs = s_gapPrevEnd == 0 ? 0 : (gEnd - s_gapPrevEnd) * 1000.0 / Stopwatch.Frequency;
                    if (gapMs > 22 && ticks > 2)
                        Console.WriteLine(FormattableString.Invariant($"[HP3gap] tick={tick} gap={gapMs:F1} gcpause={(gp - s_gapPrevPause).TotalMilliseconds:F1} gc={gc0 - s_gapPrevGc0}/{gc1 - s_gapPrevGc1} sound-prep={s_gapPrepMs:F1} exec={(f1 - f0) * 1000.0 / Stopwatch.Frequency:F1} present={(fEnd - f1) * 1000.0 / Stopwatch.Frequency:F1} between={between}"));
                    s_gapPrevEnd = gEnd; s_gapPrevPause = gp; s_gapPrevGc0 = gc0; s_gapPrevGc1 = gc1; s_gapPrepMs = 0;
                }
                if (shotNow is not null && last is not null) { Png.WriteOpaque(shotNow, dev.Width, dev.Height, last); Console.WriteLine($"[HP3] shot {shotNow} after tick {tick} (wide HUD groups={UE2HudAnchor.LastGroups} pictures={UE2HudAnchor.LastPictures} scaled={UE2HudAnchor.LastScaled} k={UE2HudAnchor.LastK})"); }
                if (!between && checks.PresentShots.FirstOrDefault(s => s.Tick == tick).Png is { } presentShot)
                {
                    Png.WriteOpaque(presentShot, dev.Width, dev.Height, dev.PresentedPixels());
                    Console.WriteLine($"[HP3] present shot {presentShot} after tick {tick} (gamma ramp {(dev.GammaRamp is null ? "none" : "applied")})");
                }
                frames++;
                HPEngine.PlayBudget.Presented("hp3", hMap, tick, pace.Hz > 0 ? 1000 / pace.Hz : 1000 * MinTickSeconds, load: tick <= budgetLoadUntil, dev.Presents.LastWait * 1000, drawMs: (fEnd - f0) * 1000.0 / Stopwatch.Frequency, lateMs: budgetLate, entry: tick <= budgetLoadUntil ? budgetEntry : 0);
                if (budgetEntry == 1) budgetEntry = 2;
                // HP3_FRAME_SEQ=1 (a check aid): one line per presented frame - the tick it is of, the wall time, movie or not
                if (frameLog) Console.WriteLine(FormattableString.Invariant($"[HP3frame] {frames} tick={tick} start={pendStart * 1000:F3} dt={pendDt * 1000:F3} core={pendCore:F3} exec={(f1 - f0) * 1000.0 / Stopwatch.Frequency:F3} end={(fEnd - f1) * 1000.0 / Stopwatch.Frequency:F3} done={wall.Elapsed.TotalMilliseconds:F3} div={pace.Div}"));
                if (frameLog)
                {
                    double ts = dispSeq ? seqStart : pendingStart, td = dispSeq ? seqDt : pendingDt, a = dispSeq ? dispA : 1, w = dispSeq ? dispW : wall.Elapsed.TotalSeconds;
                    Console.WriteLine(FormattableString.Invariant($"[HP3disp] tick={tick} w={w * 1000:F3} g={(ts - (1 - a) * td) * 1000:F3} a={a:F4} ts={ts * 1000:F3} dt={td * 1000:F3} done={wall.Elapsed.TotalMilliseconds:F3} iv={pace.PeriodSeconds * 1000:F2}"));
                }
                dispSeq = false;
                if (frameSeq) Console.WriteLine($"[HP3] present {frames} tick {tick} t={wall.Elapsed.TotalSeconds:F4} {(f.List.MovieSurface is null ? "frame" : "movie")} commands={f.List.Commands.Count}");
                if (frames <= 3 && !between)
                {
                    Console.WriteLine($"[HP3] frame {f.Name}: commands={f.List.Commands.Count} device-draws={dev.Draws - before}"
                        + (ex.Refused.Count == 0 ? "" : " executor refusals: " + string.Join(", ", ex.Refused.Select(kv => $"{kv.Value}x {kv.Key}"))));
                    foreach (string nm in f.NotPorted) Console.WriteLine("[HP3]   not ported: " + nm);
                }
            }
            // NOT ORIGINAL (D-93 "HP3 display interpolation"): a tick's frame is shown as `slots` display frames spread over the time
            // until the next tick's frame (one per display refresh of the pacer's grid: Div of them; a fixed-step check run: the step
            // times HP3_PACE_HZ), display frame j at alpha (j + 1) / slots between the previous tick's frame and this one - the
            // last is the tick's own list, untouched. Off (SmoothMotion=False), with no display rate or one slot: the tick's frame
            // once, as before.
            UE2FinishedFrame seq = null; int seqTick = 0, seqSlots = 0, seqShown = -1; double seqT0 = 0, seqPeriod = 0;
            // the shown frame's tick start and DeltaTime (frame log); seqTimed: seq belongs to the timed display below
            // The timed display (pacer Free: no tick grid) is a buffer of tick frames: at each refresh W of its own clock
            // (nextW, 1 / Hz apart) it shows game time G = W - lag - seq (the frame interpolated toward: tick start seqStart,
            // DeltaTime seqDt) at alpha (G - (seqStart - seqDt)) / seqDt, clamped to [0, 1] - and takes the queued next frame
            // when G reaches seqStart, so the game time shown advances with the display whatever the tick times. lag (the
            // presentation delay of all three games, HPEngine.PresentDelay; DECISIONS 2026-12-23 "A frame never waits for a tick") follows the
            // 95th percentile (+1 ms) of what the last LagWindow frames needed to be in time (the refresh before their first one, minus their previous
            // tick's start), up by at most LagUp and down by at most LagDown per refresh (the speed of the shown time changes by
            // at most LagUp / refresh); a frame not in time holds the last one (an underrun, counted with how late); more than QueueMax waiting frames take the
            // oldest at once. The tick's own frame is shown at alpha 1, once.
            const int LagWindow = 90;
            // HP3_PACE_LAG_Q=<0..1> (a measurement aid): the quantile of the frames' need the lag follows
            double LagQuantile = double.TryParse(Environment.GetEnvironmentVariable("HP3_PACE_LAG_Q"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double lq) && lq > 0 && lq <= 1 ? lq : 0.95;
            const int QueueMax = 3;
            var queued = new Queue<(UE2FinishedFrame F, int Tick, double Start, double Dt)>();
            var lag = new HPEngine.PresentDelay(LagWindow, LagQuantile, 0.001) { Min = double.NegativeInfinity };
            bool seqOwnShown = false;
            // rule 2's counters (PlayBudget.Shown): the last presented display frame's shown game time and refresh time
            double shownGame = double.NaN, shownW = 0;
            void TakeQueued()
            {
                var q = queued.Dequeue();
                interp.Advance(q.F);
                seq = q.F; seqTick = q.Tick; seqStart = q.Start; seqDt = q.Dt; seqOwnShown = false;
            }
            void PresentTimed(UE2FinishedFrame f, int tick, double now, double start, double dt)
            {
                if (!seqTimed) FinishSeq();
                seqTimed = true;
                if (seq is not null && dt > 0 && !double.IsNaN(nextW))
                {
                    // in time when it is here at the first refresh showing past its previous tick's start: the refresh at or after
                    // its arrival, one refresh back, is at most lag after that start
                    double r = 1 / pace.Hz, at = nextW + Math.Ceiling((now - nextW) / r) * r;
                    lag.Need(at - r - (start - dt));
                }
                if (queued.Count >= QueueMax) { while (queued.Count > 0) TakeQueued(); lag.Value = double.NaN; shownGame = double.NaN; }   // far behind (a lag grown on a hitch): the newest, then the lag again from it
                queued.Enqueue((f, tick, start, dt));
                if (seq is null || !(dt > 0)) { while (queued.Count > 0) TakeQueued(); lag.Value = double.NaN; shownGame = double.NaN; }
                ShowSlots(now);
            }
            void Present(UE2FinishedFrame f, int tick, double now, double period, int slots)
            {
                FinishSeq();
                interp?.Advance(f);
                // a check's between shot (--hp3-between-shot-at) is taken even when the loop is late (a shot's PNG costs a tick)
                bool shotDue = slots > 1 && checks.BetweenShots.Any(x => x.Tick == tick);
                if (interp is null || slots <= 1 || !(period > 0) && !shotDue) { Show(f, tick); return; }
                seq = f; seqTick = tick; seqSlots = slots; seqShown = -1; seqT0 = now; seqPeriod = Math.Max(period, 1e-3); seqTimed = false;
                seqStart = pendingStart; seqDt = pendingDt;
                if (shotDue) ShowSlot(slots / 2 - 1);
                ShowSlots(now);
            }
            // the display frame due now (a late one skips to the latest due: never two in a row for one refresh)
            void ShowSlots(double now)
            {
                if (seq is null) return;
                if (seqTimed)
                {
                    double r = 1 / pace.Hz;
                    if (double.IsNaN(nextW)) nextW = now;
                    if (now < nextW) return;
                    double w = nextW + Math.Floor((now - nextW) / r) * r;   // the latest refresh (a late loop skips to it)
                    nextW = w + r;
                    if (double.IsNaN(lag.Value)) lag.Value = w - seqStart;
                    lag.Step();
                    double g = w - lag.Value;
                    while (queued.Count > 0 && g >= seqStart) TakeQueued();
                    double a = seqDt > 0 ? Math.Clamp((g - (seqStart - seqDt)) / seqDt, 0, 1) : 1;
                    dispW = w; dispSeq = true;
                    // the frame's game time is past the newest finished tick: that tick's frame is held (an underrun)
                    double underMs = g - seqStart > HPEngine.Shown.Late ? (g - seqStart) * 1000 : 0;
                    if (a >= 1 && seqOwnShown) { dispSeq = false; HPEngine.PlayBudget.Starved(); return; }
                    if (HPEngine.PlayBudget.On)
                    {
                        double game = seqDt > 0 ? Math.Clamp(g, seqStart - seqDt, seqStart) : seqStart;
                        HPEngine.PlayBudget.Shown(underMs, double.IsNaN(shownGame) ? -1 : Math.Abs((game - shownGame) - (w - shownW)) * 1000, lag.Value * 1000);
                        shownGame = game; shownW = w;
                    }
                    if (a >= 1) { seqOwnShown = true; dispA = 1; Show(seq, seqTick); return; }
                    dispA = a;
                    Show(seq, seqTick, between: true, interp.Build(seq, (float)a));
                    return;
                }
                int j = Math.Min(seqSlots - 1, (int)Math.Floor((now - seqT0) * seqSlots / seqPeriod));
                if (j > seqShown) ShowSlot(j);
            }
            void ShowSlot(int j)
            {
                seqShown = j;
                var f = seq;
                if (j == seqSlots - 1) { seq = null; dispW = seqT0 + j * seqPeriod / seqSlots; dispA = 1; dispSeq = true; Show(f, seqTick); return; }
                float alpha = (float)(j + 1) / seqSlots;
                dispW = seqT0 + j * seqPeriod / seqSlots; dispA = alpha; dispSeq = true;
                var cmds = interp.Build(f, alpha);
                // a check's picture: the first display frame from halfway on (a late loop skips display frames)
                string bs = j >= seqSlots / 2 - 1 ? checks.BetweenShots.FirstOrDefault(x => x.Tick == seqTick).Png : null;
                if (bs is not null) { checks.BetweenShots.RemoveAll(x => x.Tick == seqTick); Console.WriteLine(FormattableString.Invariant($"[HP3] between frame alpha {alpha:F3} (display frame {j + 1} of {seqSlots})")); }
                Show(f, seqTick, between: true, cmds, bs);
            }
            // a sequence the next tick's frame cuts short: the tick's own frame still shown when a shot or SHOT asks for it
            void FinishSeq()
            {
                if (seqTimed) { queued.Clear(); seqTimed = false; lag.Value = double.NaN; lag.Forget(); shownGame = double.NaN; if (seqOwnShown) seq = null; }
                if (seq is null) return;
                var f = seq; seq = null;
                if (f.ShotFile is not null || checks.Shots.Any(x => x.Tick == seqTick) || checks.PresentShots.Any(x => x.Tick == seqTick)) Show(f, seqTick);
            }
            // the next display frame's time (+infinity: none waits)
            double SlotDue() => seq is null ? double.PositiveInfinity : seqTimed ? (double.IsNaN(nextW) ? 0 : nextW) : seqT0 + (seqShown + 1) * seqPeriod / seqSlots;
            int FixedSlots() => pace.Hz > 0 ? Math.Max(1, (int)Math.Round(step * pace.Hz)) : 1;
            // NOT ORIGINAL, render scheduling only (UE2FrameRecycle): the lowest sequence number of a finished frame the window still
            // holds - the pending one, the timed display's queue, the one shown between ticks, the interpolation history, the device's
            // texture source, an overlap check's - or past the newest taken when it holds none. Core is told so with the next tick's
            // input (UEHp3Game.FramesReleased) and may reuse the buffers of the frames below it; the window reads no other frame.
            long newestSeq = 0;
            long HeldFrom()
            {
                long m = newestSeq + 1;
                void H(UE2FinishedFrame f) { if (f is not null && f.Seq < m) m = f.Seq; }
                H(pending); H(seq); H(frame); H(checkFrame);
                foreach (var q in queued) H(q.F);
                if (interp is not null) m = Math.Min(m, interp.OldestSeq);
                return m;
            }
            // The exe's main loop runs while GIsRequestingExit is clear (hppoa 0x1090f2b0): EXIT / QUIT, or the closed window's next
            // tick ("All Windows Closed"). --quit-after and --hp3-ticks end a check run without the engine's exit.
            showDue = () => ShowSlots(wall.Elapsed.TotalSeconds);
            while (!game.Map.Level.RequestingExit && (quitAfter <= 0 || wall.Elapsed.TotalSeconds < quitAfter) && (checks.Ticks <= 0 || ticks < checks.Ticks))
            {
                input.Pump();
                double now = wall.Elapsed.TotalSeconds;
                if (fixedStep && now < next && !unpaced)
                {
                    // waiting for the next fixed tick: the last frame is executed now, not a tick later
                    if (pending is not null) { Present(pending, pendingTick, now, next - now, FixedSlots()); pending = null; continue; }
                    ShowSlots(now);
                    if (double.IsNaN(hWaitFrom)) hWaitFrom = now;
                    // the next tick's time: a wake-up sleep (a Core request or the window's events at most 2 ms late). The last
                    // frame is not presented again meanwhile: a present per vsync filled the swapchain, so EndFrame's acquire
                    // (and a Core tick's end, below) waited for the display
                    if (window != null) MainThread.Wake.WaitOne(Math.Clamp((int)((next - now) * 1000), 1, 2));
                    else Thread.Sleep(Math.Max(1, (int)((Math.Min(next, SlotDue()) - now) * 1000)));
                    continue;
                }
                // NOT ORIGINAL (DECISIONS "HP3 logic rate at most 120 ticks/s", 2026-12-13, and "below 100 ticks/s", 2026-12-16): a
                // tick is at least UEHp3Map.MinTickSeconds (1/90 s). The shipped scripts race above 150 ticks/s (the Ch1 imp's
                // Sleep(0.01) hand-off, stage19_imp.md) and above 100 (Trigger.ReTriggerDelay 0.01: trigger-controlled doors stay
                // shut); the wait's time goes into the next tick's DeltaTime, so game time still follows the wall clock.
                if (!fixedStep && now < pace.Due(lastTime))
                {
                    // on the refresh grid the frame is executed at the next tick's start, as when no wait comes (so it reaches the
                    // display a constant time after its grid point); without a display rate, while waiting (as before)
                    pace.Ready(now);
                    if (dueAudioTick >= 0) { DueAudio(); continue; }
                    if (double.IsNaN(hWaitFrom)) hWaitFrom = now;
                    if (pending is not null && pace.Hz <= 0) { Show(pending, pendingTick); pending = null; continue; }
                    // the timed display takes a frame as soon as it is finished (its buffer decides when it is shown)
                    if (pending is not null && pace.Timed && interp is not null) { PresentTimed(pending, pendingTick, now, pendingStart, pendingDt); pending = null; continue; }
                    ShowSlots(now);
                    // a 1 ms wake-up sleep while more than 1.5 ms remain, then yields: a sleep's own lateness would lower the rate
                    double rest = pace.Due(lastTime) - now;
                    if (rest > 0.0015) { if (window != null) MainThread.Wake.WaitOne(1); else Thread.Sleep(1); } else Thread.Yield();
                    continue;
                }
                next = Math.Max(next + step, now - 0.25);   // a late fixed tick catches up at most 1/4 s
                float dt = fixedStep ? step : (float)(now - lastTime);
                HitchEnd(now, pace);
                hStart = now; hTick = ticks; hMap = game.Map.Name; dev.Presents.Flush(hMap); hDiv = pace.Div; hWall = DateTime.Now; hCore = hExec = hPresent = hPumpGap = hPumpServe = hPumpShow = hPumpOs = 0; hWaitFrom = double.NaN; s_hitchPrepMs = s_hitchAudioMs = 0; Hp3Sounds.TakeWaitMs(); sounds?.TakeLargest();
                hTravel = null; hSave = false; hLoadsAtStart = hLoads; dev.TakeNewPipelines(); hG0 = GC.CollectionCount(0); hG1 = GC.CollectionCount(1); hG2 = GC.CollectionCount(2);
                hDropped = audio is null ? 0 : (long)audio.QueueDropped;
                if (!fixedStep)
                {
                    if (HPEngine.GamescopeRate.Active && now - gsReadAt >= 1.0) { double was = gsHz; ReadGamescope(now); if (gsHz != was) { pace.SetHz(PaceHz()); Console.WriteLine($"[HP3] frame pacing: {pace}"); } }
                    pace.Ticked(now);
                }
                pendStart = now; pendDt = now - lastTime;
                lastTime = now;
                // the injected keys of this tick: the device state and the window procedure's events, as a real key
                foreach (var k in checks.Keys) if (k.Tick == ticks) { input.Inject(k.Key, true); held.Add((ticks + k.Held, k.Key)); }
                foreach (var k in held.Where(x => x.Until == ticks).ToList()) { input.Inject(k.Key, false); held.Remove(k); }
                foreach (var mm in checks.Mouse) if (mm.Tick == ticks) input.InjectMouse(mm.Dx, mm.Dy);
                foreach (var cc in checks.Cursor) if (cc.Tick == ticks) input.InjectCursor(cc.X, cc.Y);
                foreach (var b in checks.Buttons) if (b.Tick == ticks) { input.InjectButton(b.Ofs, true); heldButtons.Add((ticks + b.Held, b.Ofs)); }
                foreach (var b in heldButtons.Where(x => x.Until == ticks).ToList()) { input.InjectButton(b.Ofs, false); heldButtons.Remove(b); }
                // the OS's quit / window-close event through SDL's queue and the same Pump as a real one
                foreach (var q in checks.Sdl) if (q.Tick == ticks) PushSdl(q.Event);
                if (checks.Sdl.Any(q => q.Tick == ticks)) input.Pump();
                foreach (var c in checks.Exec) if (c.Tick == ticks) { string cmd = c.Command; input.Queue(m => Console.WriteLine($"[HP3] exec \"{cmd}\": \"{m.ConsoleExec(cmd)}\"")); }
                foreach (var c in checks.Touch) if (c.Tick == ticks) { string an = c.Actor; input.Queue(m => Console.WriteLine($"[HP3] touch {an}: {m.CheckTouch(an)}")); }
                foreach (var c in checks.Trigger) if (c.Tick == ticks) { string an = c.Actor; input.Queue(m => Console.WriteLine($"[HP3] trigger {an}: {m.CheckTrigger(an)}")); }
                foreach (var p in checks.Pad) if (p.Tick == ticks) padHeld.Add((ticks + p.Held, p.Control));
                padHeld.RemoveAll(x => x.Until == ticks);
                if (checks.Pad.Count > 0) { padOk = true; padState = default; padState.Type = checks.PadType; foreach (var p in padHeld) PadControl(ref padState, p.Control); }
                else if (!hidden) padOk = HPEngine.Input.SdlGamepad.Read(out padState);
                bool logPad = checks.Pad.Any(p => p.Tick == ticks || p.Tick + p.Held == ticks || p.Tick + 1 == ticks);
                bool padGraph = checks.PadGraph;
                string mapBefore = game.Map.Name;
                bool logPawn = checks.Keys.Any(k => k.Tick == ticks || k.Tick + k.Held == ticks) || checks.Mouse.Any(mm => mm.Tick == ticks || mm.Tick + 1 == ticks)
                    || checks.Sdl.Concat(checks.SdlMidTick).Any(q => (q.Event.StartsWith("key", StringComparison.Ordinal) || q.Event.StartsWith("motion", StringComparison.Ordinal)) && ticks - q.Tick is 0 or 1 or 2 or 10);
                long jobStart = 0, jobEnd = 0;
                try
                {
                    var events = input.TakeEvents();
                    var midTick = checks.SdlMidTick.Where(q => q.Tick == ticks).ToList();
                    long heldFrom = HeldFrom();
                    frameDigest?.BeforeTick(game, ticks);
                    if (overlapCheck)
                    {
                        heldFrames.Clear(); heldPoses.Clear(); heldPoseFp.Clear();
                        void Hold(UE2FinishedFrame f) { if (f?.List is not null && !heldFrames.Exists(x => ReferenceEquals(x.F, f))) heldFrames.Add((f, FrameFingerprint(f))); }
                        Hold(pending); Hold(seq); Hold(frame); foreach (var q in queued) Hold(q.F);
                        interp?.HeldPoses(heldPoses);
                        foreach (var a in heldPoses) heldPoseFp.Add(PoseFingerprint(a));
                    }
                    core.Start(() =>
                    {
                        jobStart = Stopwatch.GetTimestamp();
                        HPEngine.PlayBudget.CoreBegin();
                        var sched0 = perf is null ? default : Hp3Perf.Sched(); long disk0 = perf is null ? -1 : Hp3Perf.DiskRead();
                        game.FramesReleased(heldFrom);
                        if (logPawn || logPad) Console.WriteLine($"[HP3] tick {ticks} before input: {PawnLine(game)}{PadLine(game)}");
                        if (logPad && padGraph) Console.WriteLine($"[HP3] tick {ticks} padgraph {game.Map.PadGraph()}");
                        foreach (var ev in events) ev(game.Map);
                        foreach (var q in midTick) MainThread.Invoke(() => { Console.WriteLine($"[HP3] sdl {q.Event} while Core ticks {q.Tick}"); PushSdl(q.Event); input.Pump(); });
                        UESlow.Clear();
                        long new0 = Stopwatch.GetTimestamp();
                        ticked = game.Tick(dt);
                        HPEngine.PlayBudget.CoreEnd();
                        s_slowNew = Stopwatch.GetElapsedTime(new0).TotalMilliseconds > SlowTickMs ? UESlow.Take() : "";
                        vpFull = game.Map.Fullscreen; vpCapture = game.Map.MouseCaptured; vpLook = game.Map.WindowedMouseLook; vpGamma = game.Map.PresentedGammaRamp;
                        if (audio is not null) tickAudio = game.Map.Audio.Drain();
                        if (coreScale > 1) { long spinTo = Stopwatch.GetTimestamp() + (long)((Stopwatch.GetTimestamp() - jobStart) * (coreScale - 1)); while (Stopwatch.GetTimestamp() < spinTo) Thread.SpinWait(50); }
                        jobEnd = Stopwatch.GetTimestamp();
                        if (perf is not null && sched0.Run >= 0) { var sched1 = Hp3Perf.Sched(); perf.SchedRun = (sched1.Run - sched0.Run) / 1e6; perf.SchedWait = (sched1.Wait - sched0.Wait) / 1e6; }
                        if (perf is not null && disk0 >= 0) perf.DiskKb = (Hp3Perf.DiskRead() - disk0) / 1024.0;
                    });
                    // the previous tick's frame is executed and presented while Core ticks this one (render scheduling only,
                    // DECISIONS "HP3 frame overlap": the executor reads the finished frame, which Core no longer writes)
                    if (ticks == stallTick) { Console.WriteLine($"[HP3] test stall: 200 ms in tick {ticks}"); Thread.Sleep(200); }
                    if (pending is not null)
                    {
                        if (fixedStep) Present(pending, pendingTick, now, step, FixedSlots());
                        else if (pace.Timed && interp is not null) PresentTimed(pending, pendingTick, now, pendingStart, pendingDt);
                        else Present(pending, pendingTick, now, pace.Hz > 0 ? pace.Div / pace.Hz : 0, pace.Hz > 0 ? pace.Div : 1);
                        pending = null;
                    }
                    DueAudio();
                    // Core ticks on its thread; the window keeps reading the OS meanwhile (woken by a Core request or the tick's end)
                    long lastTurn = Stopwatch.GetTimestamp();
                    while (core.Busy)
                    {
                        long p0 = Stopwatch.GetTimestamp();
                        MainThread.Service();
                        long p1 = Stopwatch.GetTimestamp();
                        ShowSlots(wall.Elapsed.TotalSeconds);
                        long p2 = Stopwatch.GetTimestamp();
                        if (window != null) input.Pump();
                        long turn = Stopwatch.GetTimestamp();
                        double gapMs = (turn - lastTurn) * 1000.0 / Stopwatch.Frequency;
                        if (gapMs > hPumpGap) { hPumpGap = gapMs; double pf = 1000.0 / Stopwatch.Frequency; hPumpServe = (p1 - p0) * pf; hPumpShow = (p2 - p1) * pf; hPumpOs = (turn - p2) * pf; }
                        lastTurn = turn;
                        // woken by a Core request, the tick's end, or the next display frame between ticks (no later than it
                        // is due: a turn that overslept it would skip that display frame)
                        int waitMs = window != null ? 2 : 5;
                        double slotIn = SlotDue() - wall.Elapsed.TotalSeconds;
                        if (slotIn < waitMs / 1000.0) waitMs = Math.Max(0, (int)Math.Ceiling(slotIn * 1000));
                        MainThread.Wake.WaitOne(waitMs);
                    }
                    core.ThrowIfFailed();
                    // the pad's menu cursor (D-75 for HP3): Core's request executed on the device's OS cursor, once per request
                    if (game.Map.PadCursorRequest.Seq != padCursorSeq) { padCursorSeq = game.Map.PadCursorRequest.Seq; input.PadCursor(game.Map.PadCursorRequest.X, game.Map.PadCursorRequest.Y); }
                }
                catch (Exception e) { Console.Error.WriteLine($"[HP3] STOP at tick {ticks}: {e.GetType().Name}: {e.Message}"); Console.Error.WriteLine(e.StackTrace); GapStop(gaps, e); return 1; }
                double tickMs = (jobEnd - jobStart) * 1000.0 / Stopwatch.Frequency;   // the Core thread's own time of the tick
                if (!fixedStep) pace.CoreDone(tickMs / 1000);
                coreMs += tickMs;
                hCore = tickMs;
                perf?.Core(tickMs);
                perf?.Spike(tickMs, ticks, game.Map.Name);
                SlowTick(tickMs, ticks, game.Map.Name, wall.Elapsed.TotalSeconds);
                fpsCore += tickMs;
                ticks++;
                // HP3_ALLOC_WATCH (a check aid): steady play is counted from tick HP3_ALLOC_WATCH_FROM (600)
                if (UEHp3AllocWatch.On) { if (ticks == allocWatchFrom) UEHp3AllocWatch.Reset(); else UEHp3AllocWatch.Tick(); }
                if (game.Map.Name != mapBefore) hTravel = $"{mapBefore}->{game.Map.Name}";
                // a travel or a loading frame: the next display frames do not reach back across it
                if (game.Map.Name != mapBefore || hLoads != hLoadsAtStart) { FinishSeq(); interp?.Reset(); }
                if (game.Map.Name != mapBefore || hLoads != hLoadsAtStart) { dev.LevelGone(); gapHost = null; }
                if (ticks == 1 || game.Map.Name != mapBefore || hLoads != hLoadsAtStart) { budgetLoadUntil = ticks + LoadSettle.Again + 1; budgetEntry = 1; HPEngine.PlayBudget.LevelLoaded(); }
                if (ticks == 1 || game.Map.Name != mapBefore || hLoads != hLoadsAtStart) PrepareReach(ticks - 1);
                if (ticks == 1 || game.Map.Name != mapBefore || hLoads != hLoadsAtStart)
                {
                    // the [Mem] line's count of levels still in memory: this one, and every level left that something still holds
                    // (measured 2026-12-24: all of them, about 100 MB each; DECISIONS "Memory over a session")
                    if (!levelsSeen.Exists(w => w.TryGetTarget(out object l) && ReferenceEquals(l, game.Map.Level))) levelsSeen.Add(new WeakReference<object>(game.Map.Level));
                    LoadSettle.Run(game.Map.Name, LevelsInMemory);
                    // a check's aid: with more levels in memory than the two a travel allows, wait so that a heap dump can be taken here
                    if (levelsSeen.Count > 2 && int.TryParse(Environment.GetEnvironmentVariable("HPENGINE_TEST_LEVEL_DUMP_WAIT"), out int dumpWait))
                    { Console.WriteLine($"[Mem] {levelsSeen.Count} levels in memory: waiting {dumpWait} s for a dump of process {Environment.ProcessId}"); Console.Out.Flush(); System.Threading.Thread.Sleep(dumpWait * 1000); }
                }
                else LoadSettle.Ticked(game.Map.Name);
                if (game.Map.Name != mapBefore)
                    Console.WriteLine($"[HP3] tick {ticks - 1}: travel {mapBefore} -> {game.Map.Name} ({game.Map.Level.Actors.Count(a => a is not null)} actors): {PawnLine(game)}");
                if (audio is not null) { if (fixedStep) ApplyAudio(tickAudio, ticks - 1); else { dueAudio = tickAudio; dueAudioTick = ticks - 1; } }
                // HP3_OVERLAP_CHECK=1: what the executor reads of the previous frame is unchanged by this tick
                if (overlapCheck && checkFrame is not null)
                {
                    long[] now2 = FrameFingerprint(checkFrame);
                    for (int i = 0; i < now2.Length; i++)
                        if (now2[i] != checkFp[i] && overlapChanged++ < 20) Console.WriteLine($"[HP3] overlap check: frame {checkFrame.Name} {FingerprintParts[i]} changed by tick {ticks - 1}");
                    overlapChecked++;
                    checkFrame = null;
                }
                if (overlapCheck)
                {
                    foreach (var (hf, fp) in heldFrames)
                    {
                        long[] now3 = FrameFingerprint(hf);
                        for (int i = 0; i < now3.Length; i++)
                            if (now3[i] != fp[i] && heldChanged++ < 20) Console.WriteLine($"[HP3] overlap check: held frame {hf.Name} {FingerprintParts[i]} changed by tick {ticks - 1}");
                        heldChecked++;
                    }
                    for (int i = 0; i < heldPoses.Count; i++)
                        if (PoseFingerprint(heldPoses[i]) != heldPoseFp[i] && heldChanged++ < 20) Console.WriteLine($"[HP3] overlap check: a held pose changed by tick {ticks - 1}");
                    heldChecked += heldPoses.Count;
                }
                ApplyViewport(ticked, vpFull, vpCapture);
                if (input.Look(vpLook)) Console.WriteLine($"[HP3] tick {ticks - 1}: mouse look {(vpLook ? "on" : "off")}: {input.MouseState}");
                dev.GammaRamp = vpGamma;   // the device gamma ramp Core says the display shows
                GapFrame(gaps, game, ticked);
                frameDigest?.Frame(ticks - 1, ticked);
                if (ticked is null) { hSave = true; interp?.Reset(); continue; }   // noframe: the tick returned before Draw (the queued save)
                newestSeq = Math.Max(newestSeq, ticked.Seq);
                if (ticked.List is null) { coreRefused++; interp?.Reset(); if (coreRefused <= 3) Console.WriteLine($"[HP3] frame {ticked.Name}: refused by Core: {ticked.Refused}"); continue; }
                pending = ticked; pendingTick = ticks; pendCore = tickMs; pendingStart = hStart; pendingDt = pendDt;
                if (overlapCheck) { checkFrame = ticked; checkFp = FrameFingerprint(ticked); }
                if (perf is not null && ticks % Hp3Perf.Window == 0) perf.Print(ticks, game.Map.Name, dev);
                if (ticks % 30 == 0) Console.WriteLine($"[HP3] tick {ticks}: frames {frames}, device draws {dev.Draws}, Core {coreMs / ticks:F1} ms/tick"
                    + (audio is null ? "" : $", audio mixed {audio.MixedFrames} frames ({audio.SoundingFrames} not silent{(audioOut != null ? $", {audio.QueueDropped} dropped, {audio.QueueUnderruns} underruns, {audio.QueueTopUps} top-ups ({audio.TopUpFrames} frames)" : "")})"));
                double fpsT = wall.Elapsed.TotalSeconds;
                if (fpsT - fpsT0 >= FpsEvery)
                {
                    int nf = frames - fpsFrames0, nt = ticks - fpsTicks0;
                    Console.WriteLine($"[HP3] rate {game.Map.Name}: {nf / (fpsT - fpsT0):F1} frames/s, {nt / (fpsT - fpsT0):F1} ticks/s; per tick Core {fpsCore / Math.Max(1, nt):F1} ms;"
                        + $" per frame executor {fpsExec / Math.Max(1, nf):F1} ms, end+present {fpsPresent / Math.Max(1, nf):F1} ms");
                    if (window != null) pace.SetHz(PaceHz());   // the window moved to another display, a mode change
                    fpsT0 = fpsT; fpsTicks0 = ticks; fpsFrames0 = frames; fpsCore = fpsExec = fpsPresent = 0;
                }
            }
            DueAudio();
            FinishSeq();
            if (pending is not null) Show(pending, pendingTick);
            dev.Presents.Flush();
            HPEngine.PlayBudget.Close("hp3");
            Console.WriteLine(interp is null ? "[HP3] display interpolation: off ([HPEngine] SmoothMotion=False)"
                : $"[HP3] display interpolation: on; {betweenFrames} display frames between ticks ({interp.InterpFrames} interpolated), {interp.Lerped} transforms interpolated, {interp.Cuts} cut, {interp.Unmatched} without a previous tick; {interp.RunSummary()}");
            if (checks.StateDigest)
            {
                string digest = null;
                try { OnCore(core, () => digest = StateDigest(game)); }
                catch (Exception e) { Console.Error.WriteLine($"[HP3] STOP: state digest: {e.GetType().Name}: {e.Message}"); return 1; }
                Console.WriteLine($"[HP3] state digest {digest}");
            }
            try { OnCore(core, () => Console.WriteLine($"[HP3] frame recycle: {HP1.UEScript.Render.UE2FrameRecycle.Reused} buffers reused, {HP1.UEScript.Render.UE2FrameRecycle.Retired} retired")); }
            catch (Exception) { }
            if (UEHp3AllocWatch.On) Console.WriteLine(UEHp3AllocWatch.Line());
            try { OnCore(core, () => Console.WriteLine($"[HP3] tick scratch: {HP1.UEScript.Render.UE2TickScratch.Taken} taken, {HP1.UEScript.Render.UE2TickScratch.Made} made{(HP1.UEScript.Render.UE2TickScratch.Verify ? " (HP3_SCRATCH_VERIFY: none reused, each overwritten after its tick)" : "")}")); }
            catch (Exception) { }
            if (hSuppressed > 0) Console.WriteLine($"[HP3] hitch: {hSuppressed} more suppressed");
            if (overlapCheck) Console.WriteLine($"[HP3] overlap check: {overlapChecked} frames checked across the next tick, {overlapChanged} changes; {heldChecked} held frames and poses checked across a tick, {heldChanged} changes");
            if (shot is not null && last is not null) Png.WriteOpaque(shot, dev.Width, dev.Height, last);
            foreach (var kv in dev.Refused) { refused["device: " + kv.Key] = refused.GetValueOrDefault("device: " + kv.Key) + kv.Value; gaps.Note("device", kv.Key, "the device's count over the whole run, booked at its end", kv.Value, script: false); }
            Console.WriteLine($"[HP3] {(game.Map.Name == map ? map : $"{map} -> {game.Map.Name}")}: ticks={ticks} frames={frames} core-refused={coreRefused} device-draws={dev.Draws} movie-frames={movieFrames} Core {(ticks == 0 ? 0 : coreMs / ticks):F1} ms/tick");
            Console.WriteLine(game.Map.Level.RequestingExit ? "[HP3] exit: GIsRequestingExit (the engine's exit)" : "[HP3] exit: the check's end (--quit-after / --hp3-ticks), not the engine's");
            Console.WriteLine($"[HP3] end: {PawnLine(game)}");
            if (audio is not null) Console.WriteLine($"[HP3] audio: mixed {audio.MixedFrames} frames, {audio.SoundingFrames} not silent{audio.MixHashText}" + (audioOut != null ? $", {audio.QueueDropped} dropped, {audio.QueueUnderruns} underruns, {audio.QueueTopUps} top-ups ({audio.TopUpFrames} frames), device {audioOut.FramesMixed} frames" : ""));
            if (input.UnknownKeys.Count > 0) Console.WriteLine("[HP3] keys with no EInputKey name, not passed: " + string.Join(", ", input.UnknownKeys));
            foreach (var kv in refused) Console.WriteLine($"[HP3]   refused {kv.Value}x {kv.Key}");
            foreach (var kv in game.Map.Natives.Unported.OrderByDescending(x => x.Value)) Console.WriteLine($"[HP3]   not ported native {kv.Key}: {kv.Value} calls");
            foreach (var kv in unportedInput) Console.WriteLine($"[HP3]   input not ported ({kv.Value}x): {kv.Key}");
            gaps.Close(game.Map.Level.RequestingExit ? "the engine's exit" : "the check's end");
            audioOut?.Dispose();
            dev.Dispose();   // the device (and its claim on the window) before the window
            if (window != null) SDL_DestroyWindow(window);
            return 0;
        }

        // The gap journal's reads after a tick (Core idle): the finished frame's not-ported list and refusal, and the new keys
        // of the frame host's refused images and undrawn actors (accumulated per map: each key once, with its count then).
        static object gapHost;
        static readonly HashSet<string> gapSeen = new(StringComparer.Ordinal);
        static int gapImages, gapSkipped;
        static void GapFrame(HP1.Core.UEGapJournal gaps, UEHp3Game game, UE2FinishedFrame f)
        {
            if (f is not null)
            {
                if (f.NotPorted is { } np) foreach (string nm in np) gaps.Note("render", nm, script: false);
                if (f.List is null && f.Refused is not null) gaps.Note("frame-refused", f.Refused, script: false);
            }
            var host = game.Map.Frames;
            if (!ReferenceEquals(host, gapHost)) { gapHost = host; gapSeen.Clear(); gapImages = gapSkipped = 0; }
            Poll(host.ImageRefused, ref gapImages, "image");
            if (host.ActorsSkipped is { } sk) Poll(sk, ref gapSkipped, "actor-undrawn");
            void Poll(SortedDictionary<string, int> d, ref int last, string kind)
            {
                if (d.Count == last) return;
                last = d.Count;
                foreach (var kv in d) if (gapSeen.Add(kind + "\0" + kv.Key)) gaps.Note(kind, kv.Key, count: kv.Value, script: false);
            }
        }
        static void GapStop(HP1.Core.UEGapJournal gaps, Exception e)
        {
            // the throwing method (the stack's first frame, without its file)
            string where = (e.StackTrace ?? "").Split('\n').FirstOrDefault()?.Trim() ?? "";
            if (where.IndexOf(" in /", StringComparison.Ordinal) is int k and > 0) where = where[..k];
            gaps.Note("stop", $"{e.GetType().Name}: {e.Message}", where, script: false);
            gaps.Close("stop");
        }

        static readonly SortedDictionary<string, int> unportedInput = new(StringComparer.Ordinal);
        static void Unported(string what)
        {
            if (!unportedInput.TryGetValue(what, out int n)) Console.WriteLine("[HP3] input not ported: " + what);
            HP1.Core.UEGapJournal.Current?.Note("input", what);
            unportedInput[what] = n + 1;
        }

        // HP3_OVERLAP_CHECK: a hash per part of everything the executor and the device read of a finished frame (the commands'
        // arguments and light snapshots, the streams' and index buffers' data, the passes, the texture pixels, the movie
        // surface). Read-only; taken while Core is idle.
        static readonly string[] FingerprintParts = { "commands", "vertex streams", "index buffers", "material passes", "texture pixels", "movie surface" };
        static long PoseFingerprint(float[] a) { var c = new HashCode(); c.Add(a.Length); c.AddBytes(System.Runtime.InteropServices.MemoryMarshal.AsBytes(a.AsSpan())); return c.ToHashCode(); }
        static long[] FrameFingerprint(UE2FinishedFrame f)
        {
            var h = new HashCode[FingerprintParts.Length];
            static void A<T>(ref HashCode c, T[] a) where T : unmanaged
            {
                if (a is null) { c.Add(-1); return; }
                c.Add(a.Length); c.AddBytes(System.Runtime.InteropServices.MemoryMarshal.AsBytes(a.AsSpan()));
            }
            static void V(ref HashCode c, UEVector v) { c.Add(v.x); c.Add(v.y); c.Add(v.z); }
            foreach (var c in f.List.Commands)
            {
                h[0].Add((int)c.Slot); A(ref h[0], c.I); A(ref h[0], c.F);
                if (c.Light is { } l)
                {
                    h[0].Add(l.LightEffect); h[0].Add(l.LightCone); h[0].Add(l.R); h[0].Add(l.G); h[0].Add(l.B); V(ref h[0], l.Position); V(ref h[0], l.Direction);
                    h[0].Add(l.Radius); h[0].Add(l.Int34); h[0].Add(l.Int38); h[0].Add(l.Float40);
                }
                if (c.Streams != null)
                    foreach (var st in c.Streams)
                    {
                        h[1].Add(st.Stride); h[1].Add(st.Revision); h[1].Add(st.CacheSize); A(ref h[1], st.Data); A(ref h[1], st.Upload);
                        if (st.Components != null) foreach (var k in st.Components) h[1].Add(k);
                    }
                if (c.Ref is UE2IndexBuffer ib) { h[2].Add(ib.Revision); A(ref h[2], ib.Indices); }
                if (c.Passes != null)
                    foreach (var p in c.Passes) { A(ref h[3], p.W); foreach (object t in p.Tex) h[3].Add(t is null ? 0 : System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(t)); }
            }
            foreach (var img in f.Images.Values)
            {
                if (img is null) continue;
                h[4].Add(img.D3DFormat); h[4].Add(img.Width); h[4].Add(img.Height); h[4].Add(img.Faces); h[4].Add(img.RenderTarget);
                if (img.Mips != null) foreach (var m in img.Mips) A(ref h[4], m);
            }
            A(ref h[5], f.List.MovieSurface);
            return Array.ConvertAll(h, x => (long)x.ToHashCode());
        }

        // A check's synthetic pad: the named control held (sticks at full tilt, triggers fully pressed).
        static void PadControl(ref UEInput.GamepadState s, string control)
        {
            int b = control switch
            {
                "A" => UEInput.PadSouth,
                "B" => UEInput.PadEast,
                "X" => UEInput.PadWest,
                "Y" => UEInput.PadNorth,
                "Back" => UEInput.PadBack,
                "Start" => UEInput.PadStart,
                "LS" => UEInput.PadLeftStick,
                "RS" => UEInput.PadRightStick,
                "LB" => UEInput.PadLeftShoulder,
                "RB" => UEInput.PadRightShoulder,
                "Up" => UEInput.PadDPadUp,
                "Down" => UEInput.PadDPadDown,
                "Left" => UEInput.PadDPadLeft,
                "Right" => UEInput.PadDPadRight,
                _ => -1,
            };
            if (b >= 0) { s.Buttons |= 1u << b; return; }
            switch (control)
            {
                case "LT": s.LeftTrigger = 32767; break;
                case "RT": s.RightTrigger = 32767; break;
                case "LStickUp": s.LeftY = -32768; break;
                case "LStickDown": s.LeftY = 32767; break;
                case "LStickLeft": s.LeftX = -32768; break;
                case "LStickRight": s.LeftX = 32767; break;
                case "RStickUp": s.RightY = -32768; break;
                case "RStickDown": s.RightY = 32767; break;
                case "RStickLeft": s.RightX = -32768; break;
                case "RStickRight": s.RightX = 32767; break;
                default: throw new ArgumentException("--hp3-pad: unknown control " + control);
            }
        }

        // The GUI menu that takes the keys, its cursor and the control under it, with a slider's Value, a check box's bChecked, a
        // combo part's combo Index, an open combo list (its hot-tracked Index) and the page's bPolling (the Controls page waiting
        // for a key) when there (a check's log line; read only).
        static string PadLine(UEHp3Game game)
        {
            if (UE2Gui.ActiveController(game.Map.Master) is not UEObject gc) return " menu=none";
            var ac = gc.GetProp("ActiveControl") as UEObject;
            var page = gc.GetProp("ActivePage") as UEObject;
            var open = UE2Gui.PadOpenList(gc);
            return $" menu={page?.Class?.Name ?? "None"} cursor=({gc.GetProp("MouseX")},{gc.GetProp("MouseY")})"
                + $" control={ac?.GetProp("Name") ?? "None"}"
                + (ac is not null && UEInterpreter.ClassIsA(ac.Class, "GUISlider") ? $" value={ac.GetProp("Value")}" : "")
                + (ac?.GetProp("bChecked") is object ck ? $" checked={ck}" : "")
                + (ac?.GetProp("MenuOwner") is UEObject mo && UEInterpreter.ClassIsA(mo.Class, "GUIComboBox") ? $" combo={mo.GetProp("Index") ?? 0}" : "")
                + (open.List is not null ? $" list={open.Combo.GetProp("Name")}:{open.List.GetProp("Index")}" : "")
                + (page?.GetProp("bPolling") is object pl ? $" polling={pl}" : "")
                + (page?.GetProp("KeyButton") is List<object> kb ? " keys=" + string.Join("|", kb.Select(b => (b as UEObject)?.GetProp("Caption"))) : "")
                + PadAudit(game, gc);
        }

        // HP3_PAD_AUDIT=1 (tools/hp3/pad_menu_check.py): the page's d-pad targets and every control a mouse handler of which the
        // page's hit test reaches (UE2Gui.PadTargets / PadMouseControls; read only).
        static string PadAudit(UEHp3Game game, UEObject gc)
        {
            if (Environment.GetEnvironmentVariable("HP3_PAD_AUDIT") != "1" || game.Map.Level.Input.Hp3Gui?.Invoke() is not var (_, script)
                || script is null) return "";
            static string Names(List<(UEObject C, float X, float Y)> l) => string.Join(",", l.Select(c => c.C.GetProp("Name")));
            return $" targets={Names(UE2Gui.PadTargets(gc, script))} mouse={Names(UE2Gui.PadMouseControls(gc, script))}";
        }

        // --hp3-state-digest (a check aid, read only on the Core thread while it is idle): SHA-256 over every level actor's class,
        // Destroyed flag and properties (sorted by name; floats by their bits, an object by its class and Name; not the OS clock's
        // fields), and the level's TimeSeconds - logic state that display interpolation must leave as it is
        // (tools/hp3/render_interp_check.py).
        // LevelInfo's real-time clock (ULevel::Tick copies the OS's local time into it each tick): the wall clock, not the game's
        static readonly HashSet<string> WallClock = new(StringComparer.Ordinal) { "Year", "Month", "Day", "DayOfWeek", "Hour", "Minute", "Second", "Millisecond" };
        static string StateDigest(UEHp3Game game)
        {
            var sb = new System.Text.StringBuilder();
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            void V(object v, int depth)
            {
                switch (v)
                {
                    case null: sb.Append("null"); break;
                    case float f: sb.Append(BitConverter.SingleToInt32Bits(f).ToString("x8", inv)); break;
                    case double d: sb.Append(BitConverter.DoubleToInt64Bits(d).ToString("x16", inv)); break;
                    case string str: sb.Append('"').Append(str).Append('"'); break;
                    case UEObject o: sb.Append(o.Class?.Name).Append(':').Append(o.Props.Get("Name")); break;
                    case System.Collections.IDictionary dict when depth < 4:
                        sb.Append('{');
                        foreach (var k in dict.Keys.Cast<object>().Select(k => k?.ToString()).OrderBy(k => k, StringComparer.Ordinal)) { sb.Append(k).Append('='); V(dict[k], depth + 1); sb.Append(';'); }
                        sb.Append('}'); break;
                    case System.Collections.IEnumerable list when depth < 4:
                        sb.Append('['); foreach (object e in list) { V(e, depth + 1); sb.Append(','); }
                        sb.Append(']'); break;
                    case IFormattable fm: sb.Append(fm.ToString(null, inv)); break;
                    default: sb.Append(v); break;
                }
            }
            int n = 0;
            foreach (UEObject a in game.Map.Level.Actors)
            {
                if (a is null) continue;
                n++;
                sb.Append(a.Class?.Name).Append(a.Destroyed ? " destroyed" : "").Append(' ');
                foreach (var kv in a.Props.OrderBy(kv => kv.Key, StringComparer.Ordinal))
                {
                    if (WallClock.Contains(kv.Key)) continue;
                    sb.Append(kv.Key).Append('='); V(kv.Value, 0); sb.Append(' ');
                }
                sb.Append('\n');
            }
            sb.Append("time=").Append(BitConverter.SingleToInt32Bits((float)game.Map.Level.TimeSeconds).ToString("x8", inv));
            // HP3_STATE_DIGEST_TEXT=<file>: the digested text itself (to find what differs)
            if (Environment.GetEnvironmentVariable("HP3_STATE_DIGEST_TEXT") is { Length: > 0 } tf) File.WriteAllText(tf, sb.ToString());
            byte[] h = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(sb.ToString()));
            return $"{Convert.ToHexString(h).ToLowerInvariant()} actors={n} time={game.Map.Level.TimeSeconds.ToString(inv)}";
        }

        static string PawnLine(UEHp3Game game)
        {
            var pc = game.Map.Viewport.GetProp("Actor") as UEObject;
            var pawn = pc?.GetProp("Pawn") as UEObject;
            return pawn is null ? "no pawn" : $"{pawn.GetProp("Name")} Location={pawn.GetProp("Location")} Rotation={pawn.GetProp("Rotation")}"
                // HP3_PAD_AUDIT=1 (tools/hp3/pad_camera_check.py): the controller's view, its camera's, the CenterView button and
                // the field of view (read only)
                + (Environment.GetEnvironmentVariable("HP3_PAD_AUDIT") == "1" ? $" View={pc.GetProp("Rotation")} Camera={(pc.GetProp("Camera") as UEObject)?.GetProp("Rotation")} SnapLevel={pc.GetProp("bSnapLevel")} FOV={pc.GetProp("FOVAngle")}/{pc.GetProp("DesiredFOV")}" : "");
        }

        // The port's HP3 data directory: <data> (the launcher's --hp3-data), else <install>/HPEngineData; a hidden run without
        // --hp3-data: a temporary one. It holds the settings overlay (Core's UEConfig.FileStore: Default.ini / DefUser.ini of the
        // changed keys, as HP1/HP2's), Save and logs.
        public static string DataDir(string root, bool hidden, string dataDir)
        {
            string dir = dataDir ?? (hidden ? Directory.CreateTempSubdirectory("hpengine_hp3_").FullName : HPEngine.Packaging.InstallRoot.DataDir(root));
            Directory.CreateDirectory(dir);
            return dir;
        }

        // The device side of the HP3 window (UWindowsViewport): the OS's state and messages, nothing of Core's.
        sealed class Hp3Device
        {
            readonly SDL_Window* _window;
            readonly Dictionary<string, int> _down = new(StringComparer.OrdinalIgnoreCase);   // held controls per key name, as the window read them
            // GetKeyState as Core's UpdateInput sees it: "the key status changes as a thread reads key messages from its message
            // queue" (Win32 GetKeyState), and the original's thread reads them right before their dispatch, so it is updated by
            // the queued messages themselves on the Core thread, in their order: a key the OS released while Core ticks stays
            // down for that tick's UpdateInput (UWindowsViewport::UpdateInput: KeyDown and GetKeyState up -> CauseInputEvent(key,
            // IST_Release) [HP3 WinDrv 0x111065c7..0x11106600]) until its WM_KEYUP is dispatched, so the Release comes once (two
            // Releases reached the menu's GUIController and the second closed the Escape menu at once, 2026-12-14)
            readonly Dictionary<string, int> _read = new(StringComparer.OrdinalIgnoreCase);
            readonly HashSet<SDL_Scancode> _keys = new();
            readonly Queue<UEInput.DIMouseData> _mouse = new();                               // the DirectInput mouse buffer
            List<Action<UEHp3Map>> _events = new();                                           // window procedure messages, in order
            public readonly SortedSet<string> UnknownKeys = new(StringComparer.Ordinal);
            bool _focused = true;
            // The OS cursor in client (canvas) pixels. The canvas is the client area (UViewport SizeX x SizeY = the frame's w x h);
            // the port's window is that canvas stretched (UE2GpuDevice.Blit), so a window point maps to canvas * w / window width.
            int _w, _h;
            float _cx, _cy;
            int _lastX = int.MinValue, _lastY = int.MinValue;
            bool _captured, _look;
            float _remX, _remY;   // the device's sub-count motion not yet in a DirectInput record
            // the OS cursor taken (hidden, confined, the device's relative counts): a captured viewport, or a windowed one's look
            // outside a menu (Core's WindowedMouseLook, NOT ORIGINAL)
            bool Relative => _captured || _look;
            public Hp3Device(SDL_Window* window, int w, int h) { _window = window; _w = w; _h = h; }
            // the client area's new size (Core's ResizeViewport): the cursor stays inside it
            public void Resize(int w, int h) { _w = w; _h = h; _cx = Math.Clamp(_cx, 0f, w - 1); _cy = Math.Clamp(_cy, 0f, h - 1); }

            // UWindowsViewport::SetMouseCapture(1, 1, 0) of a fullscreen viewport's ResizeViewport [HP3 WinDrv 0x11106f60 ->
            // vtable +0xa4, body 0x11105c00] and its re-take on WM_SETFOCUS [WndProc case 7]: the OS cursor hidden (ShowCursor(0)),
            // SetCursorPos to the client rect's centre ((left + right) / 2, (top + bottom) / 2), ClipCursor to the client rect;
            // the move posts WM_MOUSEMOVE. Not captured (a windowed viewport): the OS cursor stays visible and free.
            // The DirectInput mouse is non-exclusive (SetCooperativeLevel(hwnd, 6 = NONEXCLUSIVE | FOREGROUND) [0x11105068]):
            // the window gets the cursor's messages and DirectInput the device's deltas, both at once.
            public void Capture(bool captured)
            {
                _captured = captured;
                ApplyOs();
                if (captured) MoveCursor(_w / 2, _h / 2);
            }
            // NOT ORIGINAL (Core's UEHp3Map.WindowedMouseLook, DECISIONS 2026-12-14 "HP3 windowed mouse look"): an uncaptured
            // windowed viewport outside a menu takes the OS cursor as a captured one does; a menu frees it again, shown where the
            // hidden one was. True when the state changed.
            public bool Look(bool look)
            {
                if (look == _look) return false;
                _look = look;
                ApplyOs();
                if (!Relative) WarpOs();
                return true;
            }
            public string MouseState => $"relative {(_window != null && SDL_GetWindowRelativeMouseMode(_window))} (captured {_captured}, look {_look}, focus {_focused})";
            // The OS half: HP1/HP2's (SdlMouseCapture.Apply: SetForegroundWindow, the cursor hidden, confined and centred; the
            // release frees and shows it); taken only with the focus (WM_KILLFOCUS releases, WM_SETFOCUS takes it again).
            void ApplyOs() { if (_window != null) HPEngine.Input.SdlMouseCapture.Apply(_window, Relative && _focused); }
            // the free OS cursor to the device's client point (the canvas stretched over the window)
            void WarpOs()
            {
                if (_window == null || !_focused) return;
                int ww, wh;
                SDL_GetWindowSize(_window, &ww, &wh);
                SDL_WarpMouseInWindow(_window, _cx * ww / Math.Max(1, _w), _cy * wh / Math.Max(1, _h));
            }
            // NOT ORIGINAL (D-75 for HP3): the gamepad's menu cursor, Core's request (UEHp3Map.PadCursorRequest): the OS cursor to that
            // client point (SetCursorPos; the free cursor of a windowed viewport is moved on screen too), which posts WM_MOUSEMOVE.
            public void PadCursor(int x, int y)
            {
                MoveCursor(x, y);
                if (!Relative) WarpOs();
            }
            // WM_MOUSEMOVE: the cursor's client point (GetCursorPos + ScreenToClient) to Core when it changed.
            void MoveCursor(float x, float y)
            {
                // ClipCursor(client rect): the cursor stays on the rect's pixels, 0 .. size - 1
                _cx = Math.Clamp(x, 0f, _w - 1); _cy = Math.Clamp(y, 0f, _h - 1);
                int ix = (int)_cx, iy = (int)_cy;
                if (ix == _lastX && iy == _lastY) return;
                _lastX = ix; _lastY = iy;
                _events.Add(m => m.WindowMouseMove(ix, iy));
            }
            public void InjectCursor(int x, int y) => MoveCursor(x, y);

            public bool KeyDown(string name) => Held(_read, name);   // Core's GetKeyState (the Core thread)
            static bool Held(Dictionary<string, int> state, string name) => state.TryGetValue(name, out int n) && n > 0;
            static void Count(Dictionary<string, int> state, string name, bool down) => state[name] = Math.Max(0, state.GetValueOrDefault(name) + (down ? 1 : -1));
            public bool ReadMouse(out UEInput.DIMouseData d) { lock (_mouse) return _mouse.TryDequeue(out d); }
            public List<Action<UEHp3Map>> TakeEvents() { var e = _events; _events = new(); return e; }

            void Key(string name, bool down, bool repeat = false)
            {
                if (!repeat) { Count(_down, name, down); _events.Add(m => Count(_read, name, down)); }
                // WM_KEYDOWN / WM_SYSKEYDOWN of VK_RETURN with GetKeyState(VK_MENU) down: UWindowsViewport::ToggleFullscreen and no
                // input event [HP3 WinDrv 0x11108d0c..0x11108d22] (Core: UEHp3Map.PlayerToggleFullscreen); the key is down for GetKeyState
                if (down && name == "Enter" && Held(_down, "Alt")) { _events.Add(m => m.PlayerToggleFullscreen()); return; }
                // WM_KEYDOWN (autorepeat too) / WM_KEYUP: CauseInputEvent(VK, Press / Release) [HP3 WinDrv 0x11108d35, case 0x101]
                _events.Add(m => Cause(m, name, down ? UEInput.InputAction.Press : UEInput.InputAction.Release));
            }
            void Cause(UEHp3Map m, string name, UEInput.InputAction a)
            {
                int k = UEInput.KeyIndex(name);
                if (k < 0) { lock (UnknownKeys) UnknownKeys.Add(name); return; }
                m.CauseInputEvent(k, a, 0f);
            }
            public void Inject(string name, bool down) => Key(name, down);
            public void InjectMouse(int dx, int dy)
            {
                lock (_mouse)
                {
                    if (dx != 0) _mouse.Enqueue(new UEInput.DIMouseData { Ofs = 0, Data = dx });
                    if (dy != 0) _mouse.Enqueue(new UEInput.DIMouseData { Ofs = 4, Data = dy });
                }
            }

            public void Queue(Action<UEHp3Map> ev) => _events.Add(ev);
            public void InjectButton(int ofs, bool down) { lock (_mouse) _mouse.Enqueue(new UEInput.DIMouseData { Ofs = ofs, Data = down ? 0x80 : 0 }); }

            // The OS queue since the last call (a hidden run has no window: only what a check pushes arrives).
            public void Pump()
            {
                SDL_Event e;
                while (SDL_PollEvent(&e))
                {
                    HPEngine.WindowJournal.Event((SDL_EventType)e.type, _window);
                    switch ((SDL_EventType)e.type)
                    {
                        // The window's close button (WM_CLOSE: DefWindowProc -> DestroyWindow -> WM_DESTROY) and the application's
                        // quit (macOS Cmd+Q, the menu's Quit; SDL also sends it after the last window's close): the window is
                        // destroyed once, as Alt+F4 destroys the original's (UEHp3Map.DestroyViewport); the engine's next tick ends the game.
                        case SDL_EventType.SDL_EVENT_QUIT:
                        case SDL_EventType.SDL_EVENT_WINDOW_CLOSE_REQUESTED:
                            if (!_closed) { _closed = true; _events.Add(m => m.DestroyViewport()); }
                            break;
                        case SDL_EventType.SDL_EVENT_KEY_DOWN:
                        case SDL_EventType.SDL_EVENT_KEY_UP:
                            {
                                var sc = HPEngine.Input.SdlKeyMap.LayoutScancode(e.key.scancode, e.key.key);
                                string name = HPEngine.Input.SdlKeyMap.NameOf(sc);
                                if (name is null) { if (e.key.down) UnknownKeys.Add(sc.ToString()); break; }
                                bool down = e.key.down, repeat = down && !_keys.Add(sc);   // SDL's repeat flag aside: a down key's down is a repeat
                                if (!down && !_keys.Remove(sc)) break;   // a release of a key not down
                                Key(name, down, repeat);
                                // WM_CHAR of the control characters SDL's text input does not carry: Backspace, Tab, Escape (TranslateMessage)
                                int ch = !down ? 0 : name == "Backspace" ? 8 : name == "Tab" ? 9 : name == "Escape" ? 27 : 0;
                                if (ch != 0) _events.Add(m => m.KeyType(ch));
                                break;
                            }
                        case SDL_EventType.SDL_EVENT_TEXT_INPUT:
                            foreach (char c in System.Runtime.InteropServices.Marshal.PtrToStringUTF8((IntPtr)e.text.text) ?? "")
                                if (c != '\r') { char cc = c; _events.Add(m => m.KeyType(cc)); }
                            break;
                        case SDL_EventType.SDL_EVENT_MOUSE_MOTION:
                            if (!_focused) break;
                            if (_window != null)
                            {
                                int ww, wh;
                                SDL_GetWindowSize(_window, &ww, &wh);
                                float sx = ww > 0 ? (float)_w / ww : 1f, sy = wh > 0 ? (float)_h / wh : 1f;
                                // taken: the hidden cursor moves by the motion inside the clip rect; free: the cursor's own point
                                if (Relative) MoveCursor(_cx + e.motion.xrel * sx, _cy + e.motion.yrel * sy);
                                else MoveCursor(e.motion.x * sx, e.motion.y * sy);
                            }
                            // DirectInput's records carry whole counts (dwData): a fraction waits for the next motion
                            _remX += e.motion.xrel; _remY += e.motion.yrel;
                            int dx = (int)_remX, dy = (int)_remY;
                            _remX -= dx; _remY -= dy;
                            lock (_mouse)
                            {
                                if (dx != 0) _mouse.Enqueue(new UEInput.DIMouseData { Ofs = 0, Data = dx });
                                if (dy != 0) _mouse.Enqueue(new UEInput.DIMouseData { Ofs = 4, Data = dy });
                            }
                            break;
                        case SDL_EventType.SDL_EVENT_MOUSE_WHEEL:
                            if (_focused && e.wheel.integer_y != 0) lock (_mouse) _mouse.Enqueue(new UEInput.DIMouseData { Ofs = 8, Data = e.wheel.integer_y * 120 });
                            break;
                        case SDL_EventType.SDL_EVENT_MOUSE_BUTTON_DOWN:
                        case SDL_EventType.SDL_EVENT_MOUSE_BUTTON_UP:
                            {
                                // DIMOFS_BUTTON0..7: SDL left 1, middle 2, right 3, X1 4, X2 5
                                int ofs = e.button.button switch { 1 => 0xc, 3 => 0xd, 2 => 0xe, 4 => 0xf, 5 => 0x10, _ => -1 };
                                if (ofs >= 0 && _focused) lock (_mouse) _mouse.Enqueue(new UEInput.DIMouseData { Ofs = ofs, Data = e.button.down ? 0x80 : 0 });
                                break;
                            }
                        // WM_SIZE (SIZE_RESTORED): the client area's new size goes to Core (UEHp3Map.WindowResized: a windowed
                        // viewport's SetRes at that size; a fullscreen one keeps its size); the window's own resize of the
                        // viewport's size (ApplyViewport) arrives here too, as the original's MoveWindow sends WM_SIZE
                        case SDL_EventType.SDL_EVENT_WINDOW_RESIZED:
                            {
                                int rw = e.window.data1, rh = e.window.data2;
                                _events.Add(m => m.WindowResized(rw, rh));
                                break;
                            }
                        // WM_SIZE SIZE_MINIMIZED: SetMouseCapture(0, 0, 0) and OnGameMinimize (UEHp3Map.Minimized)
                        case SDL_EventType.SDL_EVENT_WINDOW_MINIMIZED:
                            _events.Add(m => m.Minimized());
                            break;
                        case SDL_EventType.SDL_EVENT_WINDOW_FOCUS_GAINED:
                        case SDL_EventType.SDL_EVENT_WINDOW_FOCUS_LOST:
                            {
                                // WM_SETFOCUS / WM_KILLFOCUS: Input->ResetInput; the DirectInput mouse is unacquired without focus
                                bool f = (SDL_EventType)e.type == SDL_EventType.SDL_EVENT_WINDOW_FOCUS_GAINED;
                                _focused = f;
                                if (!f) { lock (_mouse) _mouse.Clear(); _remX = _remY = 0; _keys.Clear(); _down.Clear(); _events.Add(m => _read.Clear()); }
                                // WM_ACTIVATE first (OnGameMinimize / OnGameMaximize: the game's pause and PAUSESOUNDS), then the focus
                                _events.Add(m => m.Activate(f));
                                _events.Add(m => m.Focus(f));
                                ApplyOs();
                                // WM_SETFOCUS re-takes the capture (+0x1b4 kept by WM_KILLFOCUS's release): the cursor centred again
                                if (f && _captured) MoveCursor(_w / 2, _h / 2);
                                break;
                            }
                    }
                }
            }
            bool _closed;
        }

        static void PushSdl(string what)
        {
            var e = new SDL_Event();
            // resize=WxH: the window's client area dragged to W x H (SDL_EVENT_WINDOW_RESIZED, as the OS sends it)
            if (what.StartsWith("resize=", StringComparison.Ordinal) && what[7..].Split('x') is [var rw, var rh]
                && int.TryParse(rw, out int w) && int.TryParse(rh, out int h))
            {
                e.type = (uint)SDL_EventType.SDL_EVENT_WINDOW_RESIZED;
                e.window.data1 = w; e.window.data2 = h;
                if (!SDL_PushEvent(&e)) Console.Error.WriteLine("[HP3] SDL_PushEvent: " + SDL_GetError());
                return;
            }
            // motion=<dx>,<dy>[,<x>,<y>]: the mouse's motion event (relative counts; the cursor's window point when given)
            if (what.StartsWith("motion=", StringComparison.Ordinal))
            {
                float[] v = what[7..].Split(',').Select(t => float.Parse(t, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
                if (v.Length is not (2 or 4)) throw new ArgumentException($"--hp3-sdl {what}: motion=<dx>,<dy>[,<x>,<y>]");
                e.type = (uint)SDL_EventType.SDL_EVENT_MOUSE_MOTION;
                e.motion.xrel = v[0]; e.motion.yrel = v[1];
                if (v.Length == 4) { e.motion.x = v[2]; e.motion.y = v[3]; }
                if (!SDL_PushEvent(&e)) Console.Error.WriteLine("[HP3] SDL_PushEvent: " + SDL_GetError());
                return;
            }
            // keydown=<SDL key name> / keyup=<name>: a keyboard key's event as the OS sends it, through Pump (with its WM_CHAR)
            if (what.StartsWith("keydown=", StringComparison.Ordinal) || what.StartsWith("keyup=", StringComparison.Ordinal))
            {
                bool kdown = what.StartsWith("keydown=", StringComparison.Ordinal);
                var sc = SDL_GetScancodeFromName(what[(what.IndexOf('=') + 1)..]);
                if (sc == SDL_Scancode.SDL_SCANCODE_UNKNOWN) throw new ArgumentException($"--hp3-sdl {what}: unknown key");
                e.type = (uint)(kdown ? SDL_EventType.SDL_EVENT_KEY_DOWN : SDL_EventType.SDL_EVENT_KEY_UP);
                e.key.scancode = sc;
                e.key.key = SDL_GetKeyFromScancode(sc, SDL_Keymod.SDL_KMOD_NONE, false);
                e.key.down = kdown;
                if (!SDL_PushEvent(&e)) Console.Error.WriteLine("[HP3] SDL_PushEvent: " + SDL_GetError());
                return;
            }
            e.type = (uint)(what switch
            {
                "quit" => SDL_EventType.SDL_EVENT_QUIT,
                "close" => SDL_EventType.SDL_EVENT_WINDOW_CLOSE_REQUESTED,
                _ => throw new ArgumentException($"--hp3-sdl {what}: quit, close, resize=WxH, keydown=<key>, keyup=<key> or motion=<dx>,<dy>[,<x>,<y>]"),
            });
            if (!SDL_PushEvent(&e)) Console.Error.WriteLine("[HP3] SDL_PushEvent: " + SDL_GetError());
        }

        // AudioSystem's world for its Galaxy voices: HP3 has none (no Galaxy channels, no zone reverb words).
        sealed class NoGalaxy : HPEngine.Audio.IAudioWorld
        {
            public static readonly NoGalaxy World = new();
            public float SoundMaster => 0f;
            public bool UseReverb => false;
        }

        // The device's sound data (Core reads the package); a sound it cannot decode is refused loudly once and is silent.
        sealed class Hp3Sounds : HPEngine.Audio.ISoundSource
        {
            readonly Func<UEHp3Audio> _a;   // Engine->Audio's view of the level up (a travel replaces it)
            readonly HashSet<string> _refused = new(StringComparer.OrdinalIgnoreCase);
            // The decoded data per sound, as the original's OpenAL buffer (decoded once at RegisterSound): a Bink sound is not
            // decoded again at each play or rewind.
            readonly Dictionary<string, UEPcm> _pcm = new(StringComparer.OrdinalIgnoreCase);
            // A BIK sound being decoded on a pool thread (Prepare): its sources read it as it fills.
            readonly Dictionary<string, FillingPcm> _filling = new(StringComparer.OrdinalIgnoreCase);
            public Hp3Sounds(Func<UEHp3Audio> a) { _a = a; }
            public bool Exists(string objectPath) => LoadPcm(objectPath) is not null;
            public UEPcm LoadPcm(string objectPath)
            {
                if (_filling.TryGetValue(objectPath, out var f)) return f.WaitAll() ? f.Pcm : null;
                if (_pcm.TryGetValue(objectPath, out var cached)) return cached;
                if (_ahead.Remove(objectPath, out var early)) try { return _pcm[objectPath] = early.GetAwaiter().GetResult(); } catch (NotSupportedException) { }
                try { var p = _a().Pcm(objectPath); if (p is not null) _pcm[objectPath] = p; return p; }
                catch (NotSupportedException e) { if (_refused.Add(objectPath)) Console.Error.WriteLine("[HP3] audio: " + e.Message); return null; }
            }
            public HPEngine.Audio.ISoundStream OpenBuffer(string objectPath) => _filling.TryGetValue(objectPath, out var f) ? new FillingReader(f)
                : LoadPcm(objectPath) is UEPcm p ? new HPEngine.Audio.PcmSoundStream(p) : null;
            public HPEngine.Audio.ISoundStream OpenStream(string objectPath) => OpenBuffer(objectPath);
            public string PathForUniqueLeaf(string leaf) => null;
            // The largest sound Prepare took since the last call (the hitch line): its path, file type, rate, channels, samples.
            public string TakeLargest() { string s = _largest; _largest = null; _largestSamples = -1; return s; }
            string _largest; long _largestSamples = -1;
            // the sounds Prepare took since the last call (PlayBudget: first-time work)
            public int TakeNew() { int n = _new; _new = 0; return n; }
            int _new;
            void Note(string path, string type, int rate, int ch, long samples)
            {
                _new++;
                if (samples <= _largestSamples) return;
                _largestSamples = samples;
                _largest = FormattableString.Invariant($"{path}:{type}:{rate}x{ch}:{(rate > 0 && ch > 0 ? (double)samples / ch / rate : 0):F1}s");
            }
            // The reach list's sounds (PrepareReach): each decode starts on a pool thread now and nobody waits for it; a play
            // that comes before its end reads the samples as they fill (a BIK sound) or waits for the rest (Prepare).
            // The decodes started.
            readonly Dictionary<string, Task<UEPcm>> _ahead = new(StringComparer.OrdinalIgnoreCase);
            public long AheadSamples;
            // decoded ahead and not played yet: dropped when the next level's list does not name them (the memory is one
            // level's list plus what was played, as before)
            readonly HashSet<string> _unplayed = new(StringComparer.OrdinalIgnoreCase);
            public int PrepareAhead(IReadOnlyList<(string Path, string File, int Export)> reach)
            {
                int n = 0;
                var now = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var (p, _, _) in reach) now.Add(p);
                foreach (string p in _unplayed) if (!now.Contains(p)) { if (_filling.Remove(p, out var f)) AheadSamples -= f.Pcm.Samples.Length; _ahead.Remove(p); }
                _unplayed.IntersectWith(now);
                foreach (var (p, file, export) in reach)
                {
                    if (_pcm.ContainsKey(p) || _filling.ContainsKey(p) || _ahead.ContainsKey(p) || _refused.Contains(p)) continue;
                    try
                    {
                        if (_a().PcmDecoderAt(p, file, export) is not { } d) continue;
                        if (d.Bink is { } b) { _filling[p] = new FillingPcm(b, p); AheadSamples += b.Samples; }
                        else { var whole = d.Whole; _ahead[p] = Task.Run(whole); }
                        _unplayed.Add(p);
                        n++;
                    }
                    // a sound that does not open is left to the play that asks for it (it is refused and said there)
                    catch (Exception e) when (e is NotSupportedException or InvalidDataException or IOException) { }
                }
                return n;
            }

            // The sounds not decoded yet: their data is read here (Core idle: the drain's place). A BIK sound (nearly all) starts
            // decoding on a pool thread and is attached at once, its sources reading the samples as they are decoded (the
            // decode runs ~100x faster than real time); the others decode in parallel and the calling thread waits for them;
            // a refusal as LoadPcm's.
            public void Prepare(IEnumerable<string> paths, Action whileDecoding = null)
            {
                var todo = new List<(string Path, string Type, Func<UEPcm> Decode)>();
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (string p in paths)
                {
                    _unplayed.Remove(p);
                    if (_pcm.ContainsKey(p) || _filling.ContainsKey(p) || _refused.Contains(p) || !seen.Add(p)) continue;
                    if (_ahead.Remove(p, out var early))
                    {
                        try { _pcm[p] = early.GetAwaiter().GetResult(); continue; }
                        catch (NotSupportedException) { }   // refused: the play's own path below says so
                    }
                    try
                    {
                        if (_a().PcmDecoder(p) is not { } d) continue;
                        if (d.Bink is { } b) { _filling[p] = new FillingPcm(b, p); Note(p, d.FileType, b.SampleRate, b.Channels, b.Samples); }
                        else todo.Add((p, d.FileType, d.Whole));
                    }
                    catch (NotSupportedException e) { if (_refused.Add(p)) Console.Error.WriteLine("[HP3] audio: " + e.Message); }
                }
                if (todo.Count == 0) return;
                var pcm = new UEPcm[todo.Count];
                var refused = new NotSupportedException[todo.Count];
                // the decodes on pool threads; the calling (window) thread runs whileDecoding about every millisecond until they end
                var decode = Task.Run(() => Parallel.For(0, todo.Count, i => { try { pcm[i] = todo[i].Decode(); } catch (NotSupportedException e) { refused[i] = e; } }));
                if (whileDecoding is not null) while (!decode.Wait(1)) whileDecoding();
                try { decode.Wait(); }
                catch (AggregateException e) { var inner = e.Flatten().InnerExceptions[0]; System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(inner).Throw(); }
                for (int i = 0; i < todo.Count; i++)
                    if (pcm[i] is not null) { _pcm[todo[i].Path] = pcm[i]; Note(todo[i].Path, todo[i].Type, pcm[i].SampleRate, pcm[i].Channels, pcm[i].Samples.Length); }
                    else if (refused[i] is not null && _refused.Add(todo[i].Path)) Console.Error.WriteLine("[HP3] audio: " + refused[i].Message);
            }

            // The readers' waits for samples not decoded yet, ms (the hitch line's sound-wait; any thread that mixes).
            public static double TakeWaitMs() => Interlocked.Exchange(ref s_waitTicks, 0) * 1000.0 / Stopwatch.Frequency;
            static long s_waitTicks;

            // A BIK sound's PCM decoded on a pool thread (UEHp3Sound.BinkFill: the samples DecodePcm gives, zero until written).
            sealed class FillingPcm
            {
                public readonly UEPcm Pcm;
                readonly object _gate = new();
                int _ready;          // samples [0, _ready) final
                bool _ended, _failed;
                public FillingPcm(UEHp3Sound.BinkFill b, string path)
                {
                    Pcm = new UEPcm { SampleRate = b.SampleRate, Channels = b.Channels, Samples = new short[b.Samples] };
                    Task.Run(() =>
                    {
                        try { b.Run(Pcm.Samples, n => { if (n - Volatile.Read(ref _ready) >= 4096 || n == Pcm.Samples.Length) Publish(n, false); }); }
                        // a decode that fails part way (no shipped sound: tools/hp3/bink_audio_judge.py decodes them all) is loud;
                        // the part not decoded stays silent
                        catch (Exception e) { Console.Error.WriteLine($"[HP3] audio: {path}: decode failed at sample {Volatile.Read(ref _ready)}: {e.Message}"); Publish(Volatile.Read(ref _ready), true); return; }
                        Publish(Pcm.Samples.Length, false);
                    });
                }
                void Publish(int n, bool failed)
                {
                    lock (_gate) { Volatile.Write(ref _ready, n); if (failed) _failed = true; if (failed || n == Pcm.Samples.Length) _ended = true; Monitor.PulseAll(_gate); }
                }
                // samples [0, need) final (or the decode ended)
                public void WaitFor(long need)
                {
                    if (Volatile.Read(ref _ready) >= need) return;
                    long t0 = Stopwatch.GetTimestamp();
                    lock (_gate) while (_ready < need && !_ended) Monitor.Wait(_gate);
                    Interlocked.Add(ref s_waitTicks, Stopwatch.GetTimestamp() - t0);
                }
                public bool WaitAll() { WaitFor(Pcm.Samples.Length); lock (_gate) return !_failed; }
            }

            // PcmSoundStream over a filling sound: a read waits for its samples.
            sealed class FillingReader : HPEngine.Audio.ISoundStream
            {
                readonly FillingPcm _f;
                long _pos;
                public FillingReader(FillingPcm f) { _f = f; }
                public int SampleRate => _f.Pcm.SampleRate;
                public int Channels => _f.Pcm.Channels;
                public int SampleBytes => 2;
                public int Read(short[] dst, int offset, int count)
                {
                    short[] s = _f.Pcm.Samples;
                    int n = (int)Math.Min(count, s.Length - _pos);
                    if (n <= 0) return 0;
                    _f.WaitFor(_pos + n);
                    Array.Copy(s, _pos, dst, offset, n);
                    _pos += n;
                    return n;
                }
                public void Restart() => _pos = (long)_f.Pcm.LoopStart * _f.Pcm.Channels;
            }
        }

        // HP3_PERF=1 (a measurement aid): per Window ticks one "[HP3perf]" line - the Core thread's time per tick (mean, max),
        // Core's phases (UEHp3Perf, exclusive; other = the tick's time outside them), the frame's execution on the device
        // (exec: recording the list, submit: EndFrame, gpu: the wait for the GPU to finish it, only in this mode; execMB: the
        // window thread's allocation per frame while executing it), and the GC
        // (collections gen0/1/2, pause and allocated MB per tick, both threads). ms per tick over the window's ticks; fps: the
        // window's frames per wall second.
        // The display's refresh rate of the window (0: unknown); HP3_PACE_HZ=<hz> overrides it (a hidden measurement run).
        static double DisplayHz(SDL_Window* window)
        {
            if (double.TryParse(Environment.GetEnvironmentVariable("HP3_PACE_HZ"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double o) && o > 0) return o;
            if (window == null) return 0;
            SDL_DisplayMode* m = SDL_GetCurrentDisplayMode(SDL_GetDisplayForWindow(window));
            if (m == null) return 0;
            if (m->refresh_rate_numerator > 0 && m->refresh_rate_denominator > 0) return (double)m->refresh_rate_numerator / m->refresh_rate_denominator;
            return m->refresh_rate > 0 ? m->refresh_rate : 0;
        }

        // The tick grid of the frame pacing (render scheduling; see the loop): a tick every Div refreshes of the display, Div the
        // least with Hz / Div <= the logic cap. A tick's work is the wall time from its start until the loop could start the next
        // one (Core's tick, the previous frame's executor and EndFrame + present). Per second of ticks: Div grows after two
        // seconds in a row in which more than 1/4 of the ticks' work took longer than Div refreshes (a frame that is late now
        // and then stays one refresh longer, a rare hitch; a rate the frames cannot keep is a judder every few frames), and
        // shrinks after two seconds in a row in which at most 1/8 took longer than 9/10 of Div - 1 refreshes. A late tick starts
        // at once; the grid keeps its phase unless a tick is a whole period late. Never less than the logic cap's minimum.
        // With display interpolation (SmoothMotion) a tick's work is Core's tick alone (perTickWork): the window presents a
        // display frame per refresh whatever Div is, so a frame that costs more than a refresh (a GPU-bound present) is not
        // made cheaper by fewer ticks - Div grew on it and then could not shrink, since a display frame's present stayed
        // inside every tick's work (issue #21: 30-41 ticks/s at 56-57 display frames/s while Core took 8-10 ms).
        sealed class Hp3Pacer
        {
            // Grid: the whole-refresh grid above. Free (display interpolation only; the default, HP3_PACING=grid a measurement
            // aid): no grid, a tick as soon as the last one ended and the logic cap's minimum passed (the minimum keeps its phase
            // while the ticks keep up); the display interpolates on a refresh clock of its own (Hp3Game's PresentTimed).
            public enum Mode { Grid, Free }
            public readonly Mode Kind;
            readonly double _minTick;
            readonly bool _perTickWork;
            public double Hz { get; private set; }
            public int Div { get; private set; }
            int _base, _winTicks, _over, _overLower, _fitWindows, _overWindows;
            double _due = double.NegativeInfinity, _start = double.NegativeInfinity, _winT0;
            bool _ready;
            public Hp3Pacer(double hz, double minTick, bool perTickWork, Mode kind = Mode.Grid)
            {
                _minTick = minTick; _perTickWork = perTickWork; Kind = perTickWork ? kind : Mode.Grid; SetHz(hz);
            }
            // the display frames between ticks follow a refresh clock, not the tick grid
            public bool Timed => Kind != Mode.Grid && Hz > 0;
            public void SetHz(double hz)
            {
                if (Math.Abs(hz - Hz) < 0.01) return;
                Hz = hz;
                _base = hz > 0 ? Math.Max(1, (int)Math.Ceiling(hz * _minTick - 1e-6)) : 0;
                Div = Kind == Mode.Grid ? _base : 1;
                _due = double.NegativeInfinity;
            }
            double Period => Kind == Mode.Grid ? Div / Hz : _minTick;
            // the pacer's tick interval (the hitch line's period)
            public double PeriodSeconds => Hz > 0 ? Period : _minTick;
            public double Due(double lastTime) => Hz > 0 ? Math.Max(_due, lastTime + _minTick) : lastTime + _minTick;
            // the loop is ready for the next tick (before its wait): the tick's work is done
            public void Ready(double now)
            {
                if (_ready || Hz <= 0 || double.IsNegativeInfinity(_start)) return;
                _ready = true;
                if (!_perTickWork) Count(now - _start);
            }
            // Core's own time of the tick (perTickWork: the tick's work)
            public void CoreDone(double seconds)
            {
                if (!_perTickWork || Hz <= 0 || double.IsNegativeInfinity(_start)) return;
                if (Kind == Mode.Grid) Count(seconds);
            }
            void Count(double work)
            {
                _winTicks++;
                if (work > Period) _over++;
                if (work > 0.9 * (Div - 1) / Hz) _overLower++;
            }
            public void Ticked(double now)
            {
                if (Hz <= 0) return;
                Ready(now);   // no wait before this tick: its work took the whole interval
                _start = now; _ready = false;
                _due = double.IsNegativeInfinity(_due) || now - _due >= Period ? now + Period : _due + Period;
                if (Kind != Mode.Grid) return;
                if (now - _winT0 < 1) return;
                _overWindows = _over * 4 > _winTicks && Hz / (Div + 1) >= 20 ? _overWindows + 1 : 0;
                _fitWindows = Div > _base && _overLower * 8 <= _winTicks ? _fitWindows + 1 : 0;
                if (_overWindows >= 2) { Div++; _overWindows = _fitWindows = 0; _due = now + Period; }
                else if (_fitWindows >= 2) { Div--; _overWindows = _fitWindows = 0; _due = now + Period; }
                _winT0 = now; _winTicks = _over = _overLower = 0;
            }
            public override string ToString() => Hz <= 0 ? FormattableString.Invariant($"no display rate: at most {1 / _minTick:F0} ticks/s")
                : Kind == Mode.Grid ? FormattableString.Invariant($"{Hz:F2} Hz display, a tick every {Div} refresh(es) ({Hz / Div:F1} ticks/s at most)")
                : FormattableString.Invariant($"{Hz:F2} Hz display interpolated, ticks back to back (at most {1 / _minTick:F0} ticks/s)");
        }

        // the hitch line's main-thread audio time in the loop turn: new sounds decoded (Hp3Sounds.Prepare), the rest of ApplyAudio;
        // sound-wait: the mixing's waits for samples still decoding (any thread); sound-new: the largest new sound (path:type:
        // rate x channels:seconds)
        static double s_hitchPrepMs, s_hitchAudioMs, s_gapPrepMs;

        // A Core tick over two 60 Hz steps (the presenter then runs out of ticks to show): one "[HP3] slow tick" line with the
        // tick's base phases (UEHp3Perf, exclusive ms, those of 1 ms or more), the rest as other, and the GCs and their pause in
        // it. Every run (2026-12-21, issue #21: players' logs carry the breakdown); at most one a second and 200 a session, the
        // ones held back counted.
        const double SlowTickMs = 2000.0 / 60;
        static readonly long[] s_phPrev = new long[UEHp3Perf.Names.Length], s_phNow = new long[UEHp3Perf.Names.Length];
        static double s_slowPause = -1, s_slowLogAt = double.NegativeInfinity;
        static int s_slowG0, s_slowG1, s_slowG2, s_slowLines, s_slowHeld;
        static string s_slowNew = "";   // what the tick made for the first time (UESlow), written on the Core thread before the tick is handed over
        static void SlowTick(double ms, int tick, string map, double now)
        {
            if (!UEHp3Perf.Phases) return;
            UEHp3Perf.CopyTicks(s_phNow);
            double pause = GC.GetTotalPauseDuration().TotalMilliseconds;
            int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1), g2 = GC.CollectionCount(2);
            if (ms > SlowTickMs && s_slowPause >= 0 && s_slowLines < 200)
            {
                if (now - s_slowLogAt < 1) s_slowHeld++;
                else
                {
                    var inv = System.Globalization.CultureInfo.InvariantCulture;
                    var sb = new System.Text.StringBuilder();
                    double named = 0, f = 1000.0 / Stopwatch.Frequency;
                    for (int i = 1; i < s_phNow.Length; i++)
                    {
                        double d = (s_phNow[i] - s_phPrev[i]) * f; named += d;
                        if (d >= 1) sb.Append(' ').Append(UEHp3Perf.Names[i]).Append('=').Append(d.ToString("F1", inv));
                    }
                    Console.WriteLine(FormattableString.Invariant($"[HP3] slow tick={tick} map={map} core={ms:F1}{sb} other={ms - named:F1} gc={g0 - s_slowG0}/{g1 - s_slowG1}/{g2 - s_slowG2} gcpause={pause - s_slowPause:F1}") + s_slowNew
                        + (s_slowHeld > 0 ? $" (held back since the last: {s_slowHeld})" : ""));
                    s_slowLogAt = now; s_slowHeld = 0; s_slowLines++;
                }
            }
            Array.Copy(s_phNow, s_phPrev, s_phNow.Length);
            s_slowPause = pause; s_slowG0 = g0; s_slowG1 = g1; s_slowG2 = g2;
        }
        static long s_gapPrevEnd; static TimeSpan s_gapPrevPause; static int s_gapPrevGc0, s_gapPrevGc1;
        sealed class Hp3Perf
        {
            public const int Window = 300;
            // The wait for the GPU after each frame (gpu: the frame's GPU time): in hidden runs, or with HP3_PERF_GPU=1. Never in a
            // visible game unless asked (HP3_PERF_GPU=0: nowhere): the wait holds the window thread, so a frame whose executor,
            // submit and GPU time add up to more than a refresh lost display frames to the measurement (the author's Deck play
            // of 2026-12-22 with HP3_PERF=1: 62-80 frames/s wherever gpu was 5-10 ms, 90 elsewhere).
            public static bool GpuWait;
            public static void SetGpuWait(bool hidden) => GpuWait = Environment.GetEnvironmentVariable("HP3_PERF_GPU") is "1" || hidden && Environment.GetEnvironmentVariable("HP3_PERF_GPU") != "0";
            double core, coreMax, exec, submit, gpu, execAlloc; int n, frames;
            long permDraws, generalDraws;
            long t0 = Stopwatch.GetTimestamp();
            double[] phases = UEHp3Perf.Totals();
            long[] counts = UEHp3Perf.CountTotals();
            long[] allocs = UEHp3Perf.AllocTotals();
            double calib = UEHp3Perf.Detail ? UEHp3Perf.CalibNs() : 0;
            int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1), g2 = GC.CollectionCount(2);
            double pause = GC.GetTotalPauseDuration().TotalMilliseconds; long alloc = GC.GetTotalAllocatedBytes();
            public void Core(double ms) { core += ms; coreMax = Math.Max(coreMax, ms); n++; }
            // HP3_PERF_SPIKE_MS=<ms> (a measurement aid, with HP3_PERF_DETAIL for the tables): one "[HP3spike]" line for a tick whose
            // Core time is over ms - its phases (exclusive ms, the ones over 1 ms), GC counts, and the per-name tables' top 8 each by
            // inclusive time ("[HP3spikeD]"). The tables are taken every tick (the [HP3perfD] window lines then stay empty).
            static readonly double SpikeMs = double.TryParse(Environment.GetEnvironmentVariable("HP3_PERF_SPIKE_MS"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double sm) ? sm : 0;
            double[] spikePh = UEHp3Perf.Totals();
            long[] spikeCn = UEHp3Perf.CountTotals();
            int sg0 = GC.CollectionCount(0), sg1 = GC.CollectionCount(1), sg2 = GC.CollectionCount(2);
            // Linux (a measurement aid): the Core thread's own CPU time and run-queue wait in the tick (/proc/thread-self/schedstat:
            // ns on the CPU, ns waiting for one), to tell a long tick's work from the thread not being scheduled; -1 elsewhere
            public double SchedRun = -1, SchedWait = -1;
            public static (long Run, long Wait) Sched()
            {
                if (!OperatingSystem.IsLinux()) return (-1_000_000, -1_000_000);
                try
                {
                    string[] f = File.ReadAllText("/proc/thread-self/schedstat").Split(' ');
                    return (long.Parse(f[0], System.Globalization.CultureInfo.InvariantCulture), long.Parse(f[1], System.Globalization.CultureInfo.InvariantCulture));
                }
                catch (Exception e) when (e is IOException or FormatException or UnauthorizedAccessException) { return (-1_000_000, -1_000_000); }
            }
            // Linux (a measurement aid): bytes the Core thread itself fetched from the storage in the tick (/proc/thread-self/io
            // read_bytes: the block layer's count, 0 for a read the OS file cache answered). A tick that reads waits for the disk:
            // 35 ms on the Deck when its SSD has been idle for 2 s (UEReadAhead).
            public double DiskKb = -1;
            public static long DiskRead()
            {
                if (!OperatingSystem.IsLinux()) return -1;
                try
                {
                    foreach (string l in File.ReadLines("/proc/thread-self/io"))
                        if (l.StartsWith("read_bytes:", StringComparison.Ordinal)) return long.Parse(l.AsSpan(11), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture);
                }
                catch (Exception e) when (e is IOException or FormatException or UnauthorizedAccessException) { }
                return -1;
            }
            public void Spike(double ms, int tick, string map)
            {
                if (SpikeMs <= 0) return;
                double[] now = UEHp3Perf.Totals(); long[] cn = UEHp3Perf.CountTotals();
                var tables = UEHp3Perf.Detail ? UEHp3Perf.TakeTables(UEHp3Perf.KeyName).ToList() : null;
                int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1), g2 = GC.CollectionCount(2);
                if (ms > SpikeMs)
                {
                    var inv = System.Globalization.CultureInfo.InvariantCulture;
                    var parts = new List<string>();
                    double named = 0;
                    for (int i = 1; i < now.Length; i++) { double d = now[i] - spikePh[i]; named += d; if (d >= 1) parts.Add($"{UEHp3Perf.Names[i]}={d.ToString("F1", inv)}"); }
                    parts.Add($"other={(ms - named).ToString("F1", inv)}");
                    for (int i = 0; i < cn.Length; i++) if (cn[i] != spikeCn[i]) parts.Add($"n:{UEHp3Perf.CountNames[i]}={cn[i] - spikeCn[i]}");
                    string sched = SchedRun >= 0 ? $" cpu={SchedRun.ToString("F1", inv)} runq={SchedWait.ToString("F1", inv)}" : "";
                    if (DiskKb > 0) sched += $" disk={DiskKb.ToString("F0", inv)}kB";
                    Console.WriteLine($"[HP3spike] {map} tick {tick}: core={ms.ToString("F1", inv)}{sched} gc={g0 - sg0}/{g1 - sg1}/{g2 - sg2} {string.Join(" ", parts)}");
                    if (tables is not null)
                        foreach (var (table, key, st) in tables.GroupBy(t => t.Table).SelectMany(g => g.OrderByDescending(t => t.S.Ticks).Take(8)))
                            Console.WriteLine($"[HP3spikeD] tick {tick}: {table} {key} n={st.N} ms={(st.Ticks * 1000.0 / Stopwatch.Frequency).ToString("F2", inv)} kb={(st.Alloc / 1024.0).ToString("F0", inv)}");
                }
                spikePh = now; spikeCn = cn; sg0 = g0; sg1 = g1; sg2 = g2;
            }
            public void Frame(long f0, long f1, long f2, long f3, long allocated)
            {
                double Ms(long a, long b) => (b - a) * 1000.0 / Stopwatch.Frequency;
                exec += Ms(f0, f1); submit += Ms(f1, f2); gpu += Ms(f2, f3); execAlloc += allocated; frames++;
            }
            public void Print(int tick, string map, UE2GpuDevice dev)
            {
                double[] now = UEHp3Perf.Totals(), ph = new double[now.Length];
                for (int i = 0; i < now.Length; i++) ph[i] = now[i] - phases[i];
                phases = now;
                double named = 0; for (int i = 1; i < ph.Length; i++) named += ph[i];
                var inv = System.Globalization.CultureInfo.InvariantCulture;
                string F(double v) => (v / Math.Max(1, n)).ToString("F2", inv);
                string G(double v) => (v / Math.Max(1, frames)).ToString("F2", inv);
                long t1 = Stopwatch.GetTimestamp();
                var parts = new List<string> { $"fps={(frames * (double)Stopwatch.Frequency / Math.Max(1, t1 - t0)).ToString("F1", inv)}", $"core={F(core)}", $"max={coreMax.ToString("F1", inv)}" };
                t0 = t1;
                int shown = UEHp3Perf.Detail ? ph.Length : (int)UEHp3Perf.FirstDetail;   // the detail phases only with HP3_PERF_DETAIL
                for (int i = 1; i < shown; i++) parts.Add($"{UEHp3Perf.Names[i]}={F(ph[i])}");
                parts.Add($"other={F(core - named)}");
                long[] cn = UEHp3Perf.CountTotals();
                int shownN = UEHp3Perf.Detail ? cn.Length : (int)UEHp3Perf.FirstDetailCount;
                for (int i = 0; i < shownN; i++) parts.Add($"n:{UEHp3Perf.CountNames[i]}={F(cn[i] - counts[i])}");
                counts = cn;
                if (UEHp3Perf.Detail)
                {
                    // KB allocated on the Core thread per tick by phase, the scope cost, and the per-name tables (calls, inclusive
                    // us and KB per tick), one "[HP3perfD]" line per row
                    long[] al2 = UEHp3Perf.AllocTotals();
                    for (int i = 0; i < al2.Length; i++) if (al2[i] != allocs[i]) parts.Add($"kb:{UEHp3Perf.Names[i]}={F((al2[i] - allocs[i]) / 1024.0)}");
                    allocs = al2;
                    parts.Add($"calibns={calib.ToString("F1", inv)}");
                    foreach (var (table, key, st) in UEHp3Perf.TakeTables(UEHp3Perf.KeyName))
                        Console.WriteLine($"[HP3perfD] {map} ticks {tick - n}..{tick}: {table} {key} n={F(st.N)} us={F(st.Ticks * 1e6 / Stopwatch.Frequency)} kb={F(st.Alloc / 1024.0)}");
                }
                double p = GC.GetTotalPauseDuration().TotalMilliseconds; long al = GC.GetTotalAllocatedBytes();
                parts.Add($"exec={G(exec)} submit={G(submit)} gpu={G(gpu)} execMB={G(execAlloc / 1048576.0)}");
                long pd = dev.PermDraws, gd = dev.GeneralDraws;   // the window's draws by fragment entry: a cascade permutation / the general cascade
                parts.Add($"perm={pd - permDraws} general={gd - generalDraws}"); permDraws = pd; generalDraws = gd;
                parts.Add($"gc={GC.CollectionCount(0) - g0}/{GC.CollectionCount(1) - g1}/{GC.CollectionCount(2) - g2} gcpause={F(p - pause)} allocMB={F((al - alloc) / 1048576.0)}");
                Console.WriteLine($"[HP3perf] {map} ticks {tick - n}..{tick}: {string.Join(" ", parts)}");
                core = coreMax = exec = submit = gpu = execAlloc = 0; n = frames = 0;
                g0 = GC.CollectionCount(0); g1 = GC.CollectionCount(1); g2 = GC.CollectionCount(2); pause = p; alloc = al;
            }
        }

        // A Core job on the Core thread; the window thread serves its requests until it ends (CoreThread.cs).
        static void OnCore(CoreThread core, Action job)
        {
            core.Start(job);
            while (core.Busy) { MainThread.Service(); MainThread.Wake.WaitOne(20); }
            core.ThrowIfFailed();
        }
    }
}
