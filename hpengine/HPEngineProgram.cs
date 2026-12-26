// Own engine: Core brings up and ticks the world, this process draws the static BSP with Core lightmaps via SDL_GPU.
// Modes: --shot <png> (no window: frame + timing), --selftest-gpu <png> (no game files: synthetic scene against the
// shader formulas), otherwise a window.
using System.Diagnostics;
using System.Runtime.InteropServices;
using HP1.UEScript;
using SDL;
using static SDL.SDL3;

namespace HPEngine
{
    static unsafe partial class Program
    {
        const int NoMapExitCode = 6;   // the windowed game: no Maps/<start map>.unr (the Launchers read it: EngineError.Pick)
        static int Main(string[] args)
        {
#if IOS
            return RunIos(args);
#else
            return Run(args);
#endif
        }

        static int Run(string[] args)
        {
            HugePages.Start();
            JitLog.Start();
            JitPrepare.Start();
            HarnessEnv.WarnUnread();   // harness probes do not affect the engine: loud
            SdlLog.Install();   // SDL's own errors and warnings (the GPU backends' refusals) into the run journal
            // macOS: a run with no window the player sees (hidden check runs, offscreen frames, shots, video, GPU selftest)
            // must not activate the app and take focus; SDL activates it at launch by default (f22bbcfda). A player's window
            // keeps that default: with the hint set for every run, 1.4.3's game windows started behind the launcher (author
            // 2026-12-21, HP2). Before the first SDL_Init.
            if (OperatingSystem.IsMacOS() && args.Any(a => a is "--hidden-game" or "--offscreen-window" or "--hp3-gpu" or "--shot" or "--video" or "--selftest-gpu"))
                SDL_SetHint(SDL_HINT_MAC_BACKGROUND_APP, "1");
            // HP3 stage 4: Core's finished frames drawn offscreen by the frame executor's GPU device (Hp3/UE2GpuReplay.cs)
            int hp3Gpu = Array.IndexOf(args, "--hp3-gpu");
            if (hp3Gpu >= 0)
            {
                SDL_SetHint("SDL_VIDEO_ALLOW_SCREENSAVER", "1");
                if (!SDL_Init(SDL_InitFlags.SDL_INIT_VIDEO)) { Console.Error.WriteLine(SDL_GetError()); return 2; }
                var rest = args.Skip(hp3Gpu + 3).ToList();
                bool standIns = rest.Remove("standins");
                HashSet<int> only = null;
                if (rest.Find(x => x.StartsWith("only=")) is { } ol) { rest.Remove(ol); only = ol[5..].Split(',').Select(int.Parse).ToHashSet(); }
                return Hp3.UE2GpuReplay.Run(args[hp3Gpu + 1], args[hp3Gpu + 2], standIns, rest.Count > 0 ? int.Parse(rest[0]) : 40, only);
            }
            // macOS: a held key repeats its character (WM_CHAR repeat, as Windows gives the original) instead of opening the
            // system accent menu over the game (held W on a Russian layout showed a numbered popup of its Cyrillic letter). Before the first SDL_Init
            // (the splash): Cocoa reads it when the app registers.
            SDL_SetHint("SDL_MAC_PRESS_AND_HOLD", "0");
            // Linux: X11 (XWayland) before native Wayland (author decision 2026-11-13). On Steam Deck desktop mode (KWin + RADV)
            // native Wayland stops presenting after setres + fullscreen toggles; XWayland does not, and Game Mode runs on it
            // anyway. The SDL_VIDEO_DRIVER environment variable still wins (the hint yields to it).
            if (OperatingSystem.IsLinux()) SDL_SetHint("SDL_VIDEO_DRIVER", "x11,wayland");
            string root = null, map = null, shot = null, video = null, selftest = null, visual = null, hp2CmdLine = null, hp2SaveDir = null, hp3Data = null, hp3SaveDir = null;
            bool touchControls = false, noTouchControls = false;
            int videoFrames = 300;
            string lookAt = null;
            int warm = 50, bench = 300, w = 1280, h = 720, post = 0, probeSettle = 0, kill = -1; bool sizeFromArgs = false, warmFromArgs = false;
            var causeEvents = new List<string>();
            var consoleAt = new List<(int Tick, string Cmd)>();
            var probeExecAt = new List<(int Tick, string Cmd)>();
            var iniSeeds = new List<(string, string, string, string)>();   // --ini <Section>:<Key>=<Value>: snapshot/probe system-scope seed
            var consoleCmds = new List<string>();   // --console "<command>": same entry as the menu ConsoleCommand (UEConsoleCommand.Execute)
            var books = new List<(int Tick, string Page)>();
            var keys = new List<(int Tick, string Key)>();
            var hp3Checks = new Hp3.Hp3Game.Checks();   // --key <post tick>:<EInputKey name>: Press before that post tick, Release before the next (CoreInputSink, the window's route)
            PerfTitle = FramePacer.PerfTitleFromArgs(args);   // --perf-title: fps/timings in the window title
            for (int i = 0; i < args.Length; i++)
                switch (args[i])
                {
                    case "--root": root = args[++i]; break;
                    case "--touch-controls": touchControls = true; break;
                    case "--no-touch-controls": noTouchControls = true; break;
                    case "--map": map = args[++i]; break;
                    case "--hp2-cmdline": hp2CmdLine = args[++i]; break;
                    case "--hp3-data": hp3Data = args[++i]; break;   // the launcher's HP3 tab: <HP1 data dir's parent>/HP3Data, the port's HP3 settings and logs (HPEngineData under it); the HP3 install is never written
                    case "--hp2-savedir": hp2SaveDir = args[++i]; break;   // the port's HP2 save directory (the launcher's <HP1 data dir's parent>/HP2Data/Save)   // HP2 Game.exe's own command line (the launcher's HP2 tab): map, -SAVESLOT=, -LOADGAME=
                    case "--hp3-savedir": hp3SaveDir = args[++i]; break;   // overrides the port's HP3 save directory (default: Save in the HP3 data directory, <HP3Data>/HPEngineData/Save)
                    case "--shot": shot = args[++i]; break;
                    case "--selftest-gpu": selftest = args[++i]; break;
                    case "--video": video = args[++i]; break;      // directory of PNG frames (no window)
                    case "--frames": videoFrames = int.Parse(args[++i]); break;
                    case "--look-at": lookAt = args[++i]; break;
                    case "--cam": CamOverride = args[++i].Split(',').Select(x => float.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray(); break;
                    case "--look-dist": LookDist = float.Parse(args[++i], System.Globalization.CultureInfo.InvariantCulture); break;   // snapshot: camera 300 units from the actor, along the actor's yaw

                    case "--debug-cam": DebugCam = true; break;
                    case "--warm": warm = int.Parse(args[++i]); warmFromArgs = true; break;
                    case "--fps": TargetFps = double.Parse(args[++i], System.Globalization.CultureInfo.InvariantCulture); FpsFromArgs = true; break;   // window pacing (Core ticks per second); otherwise 60
                    case "--dt": WarmDt = float.Parse(args[++i], System.Globalization.CultureInfo.InvariantCulture); break;   // snapshot warm-up step (s)
                    case "--bench": bench = int.Parse(args[++i]); break;
                    case "--size": var p = args[++i].Split('x'); w = int.Parse(p[0]); h = int.Parse(p[1]); sizeFromArgs = true; break;
                    case "--console": consoleCmds.Add(args[++i]); break;
                    case "--ini": var iv = args[++i]; int ic = iv.IndexOf(':'), ie = iv.IndexOf('='); iniSeeds.Add((UEConfig.ScopeSystem, iv[..ic], iv[(ic + 1)..ie], iv[(ie + 1)..])); break;   // snapshot/probe: a system ini value from the start (the frame judge's capture config, drawlog_map.sh PORT_INI)
                    case "--probe-exec-at": var pe = args[++i]; int pc0 = pe.IndexOf(':'); probeExecAt.Add((int.Parse(pe[..pc0]), pe[(pc0 + 1)..])); break;   // <warm tick>:<command>, the live probe's exec/pexec (UEGameEngine.ConsoleProbe), before that warm tick
                    case "--console-at": var ca = args[++i]; int cc = ca.IndexOf(':'); consoleAt.Add((int.Parse(ca[..cc]), ca[(cc + 1)..])); break;   // <post tick>:<command>, before that post tick
                    case "--drawlog": DrawLog.Path = args[++i]; break;   // snapshot draw-call log (DrawLog.cs)
                    case "--probe-settle": probeSettle = int.Parse(args[++i]); break;   // snapshot camera only for the last N warm-up ticks
                    case "--hp3-key": var hk = args[++i].Split(':'); hp3Checks.Keys.Add((int.Parse(hk[0]), hk[1], int.Parse(hk[2]))); break;   // HP3: <tick>:<EInputKey>:<ticks held>
                    case "--hp3-mouse": var hm = args[++i].Split(':'); hp3Checks.Mouse.Add((int.Parse(hm[0]), int.Parse(hm[1]), int.Parse(hm[2]))); break;   // HP3: <tick>:<dx>:<dy>
                    case "--hp3-cursor": var hcu = args[++i].Split(':'); hp3Checks.Cursor.Add((int.Parse(hcu[0]), int.Parse(hcu[1]), int.Parse(hcu[2]))); break;   // HP3: <tick>:<x>:<y>, the OS cursor's client point (WM_MOUSEMOVE)
                    case "--hp3-pad-graph": hp3Checks.PadGraph = true; break;   // HP3: the pad's menu graph with each pad log line
                    case "--hp3-pad-type": hp3Checks.PadType = args[++i]; break;   // HP3: the synthetic pad's SDL_GamepadType name
                    case "--hp3-pad": var hpd = args[++i].Split(':'); hp3Checks.Pad.Add((int.Parse(hpd[0]), hpd[1], int.Parse(hpd[2]))); break;   // HP3: <tick>:<pad control>:<ticks held> (a synthetic gamepad, D-75)
                    case "--hp3-ticks": hp3Checks.Ticks = int.Parse(args[++i]); break;   // HP3: stop after n ticks
                    case "--hp3-benchmark": hp3Checks.Benchmark = true; break;   // HP3: the fixed -BENCHMARK step 1/30 s instead of the frame time
                    case "--hp3-varstep": hp3Checks.VarStep = true; break;   // HP3 (a measurement aid): the frame time as DeltaTime with tick-addressed checks
                    case "--hp3-click": var hc = args[++i].Split(':'); hp3Checks.Buttons.Add((int.Parse(hc[0]), hc.Length > 2 ? Convert.ToInt32(hc[2], 16) : 0xc, int.Parse(hc[1]))); break;   // HP3: <tick>:<ticks held>[:<DIMOFS hex, default c = left>]
                    case "--hp3-sdl": var hq = args[++i].Split(':'); hp3Checks.Sdl.Add((int.Parse(hq[0]), hq[1])); break;   // HP3: <tick>:quit|close|resize=WxH|keydown=<key>|keyup=<key>, pushed to SDL's queue
                    case "--hp3-input-window": hp3Checks.InputWindow = true; break;   // HP3 hidden run: a hidden SDL window for the input device's OS half
                    case "--hp3-sdl-midtick": var hqm = args[++i].Split(':'); hp3Checks.SdlMidTick.Add((int.Parse(hqm[0]), hqm[1])); break;   // HP3: <tick>:<--hp3-sdl event>, arriving while Core runs that tick
                    case "--hp3-exec": var hx = args[++i]; int hxi = hx.IndexOf(':'); hp3Checks.Exec.Add((int.Parse(hx[..hxi]), hx[(hxi + 1)..])); break;   // HP3: <tick>:<console line>
                    case "--hp3-touch": var ht = args[++i]; int hti = ht.IndexOf(':'); hp3Checks.Touch.Add((int.Parse(ht[..hti]), ht[(hti + 1)..])); break;   // HP3: <tick>:<actor name> (its Touch(player pawn))
                    case "--hp3-trigger": var htr = args[++i]; int htri = htr.IndexOf(':'); hp3Checks.Trigger.Add((int.Parse(htr[..htri]), htr[(htri + 1)..])); break;   // HP3: <tick>:<actor name> (its Trigger(player pawn, player pawn))
                    case "--hp3-shot-at": var hs = args[++i]; int hsi = hs.IndexOf(':'); hp3Checks.Shots.Add((int.Parse(hs[..hsi]), hs[(hsi + 1)..])); break;   // HP3: <tick>:<png>
                    case "--hp3-between-shot-at": var hbs = args[++i]; int hbsi = hbs.IndexOf(':'); hp3Checks.BetweenShots.Add((int.Parse(hbs[..hbsi]), hbs[(hbsi + 1)..])); break;   // HP3: <tick>:<png>, the display frame halfway before that tick's frame (D-93 display interpolation)
                    case "--hp3-state-digest": hp3Checks.StateDigest = true; break;   // HP3: the logic state's digest at the end (Core idle)
                    case "--hp3-present-shot-at": var hps = args[++i]; int hpsi = hps.IndexOf(':'); hp3Checks.PresentShots.Add((int.Parse(hps[..hpsi]), hps[(hpsi + 1)..])); break;   // HP3: <tick>:<png>, as the display shows it (the device gamma ramp)
                    case "--key": var kp = args[++i].Split(':'); keys.Add((int.Parse(kp[0]), kp[1])); break;
                    case "--open-book-at": var ob = args[++i]; int obi = ob.IndexOf(':'); books.Add((int.Parse(ob[..obi]), ob[(obi + 1)..])); break;   // <post tick>:<page>, FEBook.OpenBook(page) (UEGameEngine.OpenBookProbe)
                    case "--post": post = int.Parse(args[++i]); break;   // ticks after --console (snapshot after loading a save etc.)
                    case "--causeevent": causeEvents.Add(args[++i]); break;   // snapshot: Trigger(player, player) on actors with that Tag after --console (UEGameEngine.CauseEventProbe)
                    case "--kill": kill = int.Parse(args[++i]); break;   // snapshot: baseHarry.KillHarry(true) before that post tick (death -> LoadSelectedSlot)
                    case "--visual": visual = args[++i]; break;   // snapshot/probe: [HPEngine] VisualMode (Enhanced|Original) from the start
                    case "--single-thread": SingleThread = true; break;   // window: Core tick on the window thread (CoreThread.cs)
                    case "--draw-hz": DrawHzOverride = double.Parse(args[++i], System.Globalization.CultureInfo.InvariantCulture); break;   // window: assumed display rate (bench)
                    case "--quit-after": QuitAfter = double.Parse(args[++i], System.Globalization.CultureInfo.InvariantCulture); break;   // window: close after N s, [Perf] line (bench)
                    case "--window-script": Script = new WindowScript(args[++i]); break;   // window: fixed-step scripted session (judge)
                    case "--window-stress": WindowStress = true; break;   // window script: key/mouse through the SDL queue, slow Core ticks, forced tick-end interleaving (CoreThread.cs WindowScript)
                    case "--digest": DigestOut = new StreamWriter(args[++i]); break;   // window: per-tick state digest (judge)
                    case "--frame-trace": FrameTrace = new StreamWriter(args[++i]); break;   // window: wall time of every tick and presented frame, menu region (audit/product_budget.sh)
                    case "--frame-digest": FrameDigest.Path = args[++i]; break;   // window: per-Core-frame digest of audio, particles, texture frames, HUD and mixed samples (audit/draw_rate_judge.sh)
                    case "--world-digest": WorldDigest.Path = args[++i]; break;   // window: per-20-tick whole-world digest (judge, CoreThread.cs)
                    case "--world-ref": WorldDigest.RefPath = args[++i]; break;   // window: dump the world bytes at the first tick differing from this digest
                    case "--world-dump": WorldDigest.DumpAt = int.Parse(args[++i], System.Globalization.CultureInfo.InvariantCulture); break;   // window: dump the world bytes at this tick
                    case "--scene-digest": SceneDigest = true; break;   // window/snapshot: Core's per-world lifecycle digest at each scene load and 60 ticks later (audit/lifecycle_check.sh)
                    case "--offscreen-window": OffscreenWindow = true; break;   // window: hidden, drawn offscreen, no audio device (judge/bench)
                    case "--mods-in-judge-window": ModsInJudgeWindow = true; break;
                    // check only (audit/hp2_window_boot.sh): the player's windowed game (run log, mods, splash, saved settings),
                    // every window hidden, drawn offscreen, no audio device or OS input — so no window reaches the screen
                    case "--null-audio": NullAudio = true; break;   // judge/bench window: a silent real-time paced audio device (AudioOutput.OpenPacedNull), so underruns are counted (tools/stall_sweep.py)
                    case "--hidden-game": OffscreenWindow = HiddenGame = true; break;   // check only (audit/mod_window_boot.sh): the player's mod overlay under a judge window
                }

            if (selftest is not null)   // no game files: synthetic scene (SdlSelfTest.cs)
            {
                SDL_SetHint("SDL_VIDEO_ALLOW_SCREENSAVER", "1");
                if (!SDL_Init(SDL_InitFlags.SDL_INIT_VIDEO)) { Console.Error.WriteLine(SDL_GetError()); return 2; }
                return GpuSelfTest.Run(selftest);
            }

            // Game installation (hpengine/packaging/README.md): --root, otherwise the executable's directory (package over
            // the installation), its parent or its game/ subfolder (packaging/InstallRoot.cs), otherwise a clear error and
            // exit code 4; no hard-coded path is substituted.
            bool dialog = HPEngine.Packaging.FatalDialog.Wanted(args);   // the failure is also shown in a native dialog
            try { root = HPEngine.Packaging.InstallRoot.Resolve(root, AppContext.BaseDirectory); }
            catch (HPEngine.Packaging.InstallRootException e)
            {
                Console.Error.WriteLine(e.Message);
                if (dialog) FatalBox(e.Message);
                return HPEngine.Packaging.InstallRoot.ExitCode;
            }
            // HP2's command line as Game.exe passes it to the engine (UEGameEngine.ParseHp2CommandLine).
            var hp2Cmd = hp2CmdLine is null ? default : UEGameEngine.ParseHp2CommandLine(hp2CmdLine);
            map ??= hp2Cmd.Map;
            // Startup map without --map, as in the original: UGameEngine::Init reads `[URL] LocalMap`
            // (Default.ini: LocalMap=Startup.unr, the main menu with the intro).
            try
            {
                map ??= System.IO.Path.GetFileNameWithoutExtension(
                    new UEIniFile(UELevelRuntime.DefaultIniPath(Path.Combine(root, "System"))).Get("URL", "LocalMap") ?? "")
                    is { Length: > 0 } localMap ? localMap
                    : throw new InvalidDataException("Default.ini: no [URL] LocalMap — the start map is not set");
            }
            catch (InvalidDataException e) { return StartFailed(e.Message, dialog); }
            // A judge/bench window (hidden, or a scripted session) is no player session: no run log, mods, splash or saved settings.
            bool judgeWindow = Script is not null || OffscreenWindow;
            bool windowedGame = HPEngine.Packaging.FatalDialog.WindowedGame(args);
            // HP3 (D-93): its own game loop over Core's HP3 boot (Hp3/Hp3Game.cs); nothing of the HP1/HP2 start below runs. The
            // windowed game first starts its run log in logs/ of the port's HP3 data directory: <HP3Data>/HPEngineData (the launcher's
            // --hp3-data), <install>/HPEngineData (a direct run), the hidden run's temporary directory (--hidden-game); other modes write none.
            bool hp3 = UEEdition.Of(root).Game == UEEdition.Game.HP3;
            string hp3DataDir = null;
            if (hp3)
            {
                try { hp3DataDir = Hp3.Hp3Game.DataDir(root, HiddenGame, hp3Data is null ? null : HPEngine.Packaging.InstallRoot.DataDir(Path.GetFullPath(hp3Data))); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return StartFailed($"[HP3] the port's data directory: {e.Message}", dialog); }
            }
            if (hp3 && !windowedGame)
                return Hp3.Hp3Game.Run(root, map, HiddenGame, QuitAfter, shot, sizeFromArgs ? (w, h) : null, hp3Checks, hp3DataDir, hp3SaveDir);
            // The player's settings overlay, run logs and mod working copy: <install>/HPEngineData; HP2 (the launcher's HP2 tab):
            // <HP2Data>/HPEngineData beside --hp2-savedir, never the HP2 install (DECISIONS 2026-11-16, HP2 ini overlay).
            if (windowedGame && hp2CmdLine is not null && hp2SaveDir is null)
            {
                const string noData = "--hp2-cmdline without --hp2-savedir: the port's HP2 settings and logs have no directory (the HP2 install is never written)";
                Console.Error.WriteLine(noData);
                if (dialog) FatalBox(noData);
                return HPEngine.Packaging.InstallRoot.ExitCode;
            }
            string DataDir(string dir) => hp3 ? hp3DataDir
                : hp2SaveDir is not null && hp2CmdLine is not null
                ? HPEngine.Packaging.InstallRoot.Hp2DataDir(hp2SaveDir) : HPEngine.Packaging.InstallRoot.DataDir(dir);
            if (windowedGame)   // only the windowed game
            {
                string logs;
                try { logs = Path.Combine(DataDir(root), "logs"); StartRunLog(logs); }
                catch (Exception e) when (e is UnauthorizedAccessException or IOException)
                {
                    return StartFailed($"HPEngine cannot write its settings and logs to {HPEngine.Packaging.InstallRoot.DataDirName} in {root} " +
                        $"({e.Message}). The game folder must be writable; unpack HPEngine over a game copy you can write to.", dialog);
                }
                // After StartRunLog's handler, so the log has the crash before the dialog waits for OK.
                // ponytail: window thread only (Core tick failures are rethrown there, CoreThread.ThrowIfFailed); macOS
                // shows a dialog on the main thread, and a crash on another thread cannot know that thread is free.
                int windowThread = Environment.CurrentManagedThreadId;
                if (dialog) AppDomain.CurrentDomain.UnhandledException += (_, e) =>
                {
                    if (Environment.CurrentManagedThreadId != windowThread) return;
                    string what = e.ExceptionObject is Exception x ? $"{x.GetType().Name}: {x.Message}" : e.ExceptionObject?.ToString();
                    FatalBox($"HPEngine crashed: {what}\n\nThe full report is in the newest log in {logs}");
                };
            }
            // NOT ORIGINAL (issue #19): an install from a read-only source made by HPEngine 1.2.2 or older is made writable once,
            // as an InstallShield install is (InstallRoot.RepairReadOnlyOnce: only HPEngine's own folders). A failure is not fatal.
            if (windowedGame && !hp3)   // HP3 installs (1.3.0) are made writable by HP1Setup itself; none from 1.2.2 exist
                try
                {
                    int fixedFiles = HPEngine.Packaging.InstallRoot.RepairReadOnlyOnce(root, DataDir(root), hp2CmdLine is not null ? hp2SaveDir : null);
                    if (fixedFiles > 0) Console.Error.WriteLine($"[Install] {fixedFiles} read-only files made writable");
                }
                catch (Exception e) when (e is UnauthorizedAccessException or IOException) { Console.Error.WriteLine("[Install] read-only repair: " + e.Message); }
            // HP3's language (launcher redesign, option (a)): the windowed game runs on the working copy with the chosen
            // Languages/<code> files over the install (GameLanguage, ModOverlay; no mods: HP3 has no Mods page). Settings and
            // saves stay in hp3DataDir / hp3SaveDir.
            if (hp3 && (windowedGame || ModsInJudgeWindow))
                try
                {
                    var language = HPEngine.Packaging.ModOverlay.Prepare(root, hp3DataDir, withMods: false);
                    if (HPEngine.Packaging.GameLanguage.Selected(root, hp3DataDir) is string chosen)
                        Console.Error.WriteLine("[Language] " + chosen + " -> " + language.GameRoot);
                    root = language.GameRoot;
                }
                catch (Exception e) when (e is HPEngine.Packaging.ModOverlayException or IOException or UnauthorizedAccessException)
                {
                    Console.Error.WriteLine("[Language] " + e.Message);
                    if (dialog) FatalBox("Language: " + e.Message);
                    return HPEngine.Packaging.ModOverlay.ExitCode;
                }
            if (hp3) return Hp3.Hp3Game.Run(root, map, HiddenGame, QuitAfter, shot, sizeFromArgs ? (w, h) : null, hp3Checks, hp3DataDir, hp3SaveDir);
            // An edition UEEdition does not recognise runs, with its warning in the console and the run log.
            if (UEEdition.Of(root).Warning is string editionWarning) Console.Error.WriteLine("[Edition] " + editionWarning);
            // A game Core recognises but cannot play yet (HP2): refused before Boot, which would run it to its first STOP.
            // NOT ORIGINAL: the launcher's HP2 tab (--hp2-cmdline) starts the partial port anyway; it runs to its first STOP.
            if (hp2CmdLine is null && UEGameProfile.Of(UEEdition.Of(root).Game).NotPorted is string notPorted)
            {
                Console.Error.WriteLine("[Edition] " + notPorted);
                if (dialog) FatalBox(notPorted);
                return HPEngine.Packaging.InstallRoot.ExitCode;
            }
            // Mods (packaging/ModOverlay.cs): only the windowed game; from here on `root` is the game data Core and the
            // frontend read (the install, or the working copy with the enabled mods), `install` keeps settings and saves.
            string install = root;
            IReadOnlyList<string> activeMods = null;
            if (windowedGame || ModsInJudgeWindow)
            {
                try
                {
                    // HP2: a mod with a package newer than the retail format does not run (Core's profile; ModOverlay.NewerPackage)
                    if (UEGameProfile.Of(UEEdition.Of(install).Game).MaxPackageVersion is int maxVersion)
                        foreach (string mod in HPEngine.Packaging.ModOverlay.Enabled(DataDir(install)))
                            if (HPEngine.Packaging.ModOverlay.FindDir(Path.Combine(install, HPEngine.Packaging.ModOverlay.ModsDirName), mod) is string modDir
                                && HPEngine.Packaging.ModOverlay.NewerPackage(modDir, maxVersion) is string newer)
                                throw new HPEngine.Packaging.ModOverlayException($"{HPEngine.Packaging.ModOverlay.NewerHp2Engine(mod)} ({newer}; this game reads up to version {maxVersion}). Turn it off in the launcher's Mods page.");
                    var mods = HPEngine.Packaging.ModOverlay.Prepare(install, DataDir(install));
                    root = mods.GameRoot;
                    activeMods = mods.Active;
                    if (HPEngine.Packaging.GameLanguage.Selected(install, DataDir(install)) is string language)
                        Console.Error.WriteLine("[Language] " + language + " -> " + root);
                    Console.Error.WriteLine(mods.Active.Count == 0 ? "[Mods] none"
                        : $"[Mods] active: {string.Join(", ", mods.Active)} ({mods.Replaced} game files replaced, {mods.Added} added) -> {root}");
                    if (mods.Ignored.Count > 0) Console.Error.WriteLine("[Mods] not game data, not used: " + string.Join(", ", mods.Ignored));
                    if (mods.Misplaced.Count > 0)
                        Console.Error.WriteLine($"[Mods] WARNING: {mods.Misplaced.Count} files are not in a game folder (System, Maps, ...), the game does not open them: "
                            + string.Join(", ", mods.Misplaced) + ". Unpack the mod so these folders are directly inside Mods/<name>.");
                    if (mods.Newer?.Count > 0)
                        Console.Error.WriteLine($"[Mods] WARNING: {mods.Newer.Count} packages were saved by a newer engine than this game's (package version): "
                            + string.Join(", ", mods.Newer.Take(8)) + (mods.Newer.Count > 8 ? ", ..." : "") + ". If the game stops loading them, the mod needs that engine.");
                }
                catch (Exception e) when (e is HPEngine.Packaging.ModOverlayException or IOException or UnauthorizedAccessException)
                {
                    Console.Error.WriteLine("[Mods] " + e.Message);
                    if (dialog) FatalBox("Mods: " + e.Message);
                    return HPEngine.Packaging.ModOverlay.ExitCode;
                }
            }
            // NOT ORIGINAL: a start map that is not there (--map from a Launcher's "Start map" list, or typed) stops the
            // windowed game with its own line and exit code 6, which the Launchers show, instead of a crash report.
            if (windowedGame && UEInstallPath.File(Path.Combine(root, "Maps", map + ".unr")) is null)
            {
                string noMap = $"there is no map \"{map}\": no Maps/{map}.unr in the game or in an enabled mod";
                Console.Error.WriteLine("[Map] " + noMap);
                if (dialog) FatalBox(noMap);
                return NoMapExitCode;
            }
            // Startup splash (HP.exe WinMain): before the engine comes up, closed once the first map is loaded.
            if (!OperatingSystem.IsIOS() && windowedGame && UELevelRuntime.ShowsSplash(string.Join(" ", args)))
            {
                var inis = UELevelRuntime.InstallInis(Path.Combine(root, "System"));
                var splashConfig = new UEConfig(inis.System, inis.User);
                splashConfig.BindStore(new UEConfig.FileStore(DataDir(install)));
                string splash = UELevelRuntime.SplashBitmapPath(root, splashConfig);
                Console.WriteLine("[Splash] " + splash);
                Splash.Show(splash, hidden: HiddenGame);
            }
            if (args.Contains("--prof")) Environment.SetEnvironmentVariable("HP1_TICK_PROF", "1");
            var sw = Stopwatch.StartNew();
            // NOT ORIGINAL: settings survive a restart: the changed menu is written as an overlay into
            // <install>/HPEngineData (Default.ini/DefUser.ini with the original sections); shipped files are untouched.
            // Only the windowed game owns the player's settings: snapshots and probes (--shot, --video, probe modes) get
            // the in-memory store (null), so a `--console "set ini:..."` in a check never rewrites the player's overlay.
            // Galaxy (HP1) and ALAudio (HP2) measure their own Update step by the wall clock (UEGalaxyAudio.WallClock,
            // UEALAudio.WallClock): the player's window only; judge, scripted and hidden windows keep the frame's dt so their
            // runs stay deterministic.
            if (windowedGame && !judgeWindow)
                UEGalaxyAudio.WallClock = UEALAudio.WallClock = () =>
                {
                    long t = Stopwatch.GetTimestamp(), f = Stopwatch.Frequency;
                    return ((t / f) << 32) + ((t % f) << 32) / f;   // FTime: seconds, 32.32 fixed point
                };
            UEGameEngine host;
            try
            {
                host = UEGameEngine.Boot(root, map, selectHardwareRenderDevice: true,
                    configStore: windowedGame ? new UEConfig.FileStore(DataDir(install))
                        : visual is null && iniSeeds.Count == 0 ? null
                        : UEConfig.SeededMemory((visual is null ? iniSeeds : iniSeeds.Prepend((UEConfig.ScopeSystem, UEConfig.HPEngineSection, UEConfig.VisualModeKey, visual))).ToArray()),
                    // HP2 (DECISIONS 2026-11-16, save dir (b)): only the launcher's --hp2-savedir, never the install's Save.
                    saveDir: hp2CmdLine is not null ? hp2SaveDir : root == install ? null : Path.Combine(install, "Save"),
                    mods: activeMods, saveSlot: hp2Cmd.SaveSlot);
            }
            catch (UEFailedBrowseException e)
            {
                // The original's GError (a critical-error box naming the package); here the [Map] line and exit code 6.
                Console.Error.WriteLine("[Map] " + e.Message);
                if (dialog) FatalBox(e.Message);
                return NoMapExitCode;
            }
            Host = host;
            if (hp2Cmd.LoadGame is int loadSlot) host.LoadGameAtInit(loadSlot);   // UGameEngine::Init's LOADGAME=
            // A port override whose function the loaded scripts (a mod's) no longer have does not run: say so in the log.
            if (windowedGame)
                foreach (string line in UEGameEngine.ScriptOverrideWarnings()) Console.Error.WriteLine("[Overrides] WARNING: " + line);
            // Windowed game (not a snapshot): ticks 2-3 after the world comes up get >= 0.1 s (UELevelRuntime.EmulateLoadStutter,
            // not original). Otherwise Trigger.Touch rejects touches before level time 0.25 s, and the startup music MU1
            // (Tut1b, Tut3, Lev3_Intro) does not start. Snapshots go without it (frame determinism).
            if (shot is null) host.SetRealFramePacing(true);
            Console.WriteLine($"core boot {sw.ElapsedMilliseconds} ms");
            for (int tIdx = 0; tIdx < args.Length; tIdx++)   // travel probe: --travel-at <tick> <map>, repeatable (a travel and back)
                if (args[tIdx] == "--travel-at") host.SetTravelProbe(int.Parse(args[tIdx + 1]), args[tIdx + 2]);
            Metrics = new UETextureMetrics(root);
            Anim = new UETextureAnim(root);
            // Fire and water (hpengine/ProcTex). The procedural-texture RNG ring is seeded from a SEPARATE presentation
            // stream, not from the game appRand (render has its own RNG stream; in the original the ring
            // pulled the shared rand() on the first UFractalTexture). Seed: launch time (MsvcRandom.UnixTimeSeed);
            // snapshots (--shot) use 1 so the frame is reproducible.
            var procData = new UEProceduralTextureData(root);
            var procRng = new HP1.Core.MsvcRandom(args.Contains("--shot") ? 1u : HP1.Core.MsvcRandom.UnixTimeSeed());
            if (!FractalRandom.Shared.Seeded) FractalRandom.Shared.Seed(procRng.NextInt15);
            Proc = new HPEngine.ProcTex.ProcTextures(procData.FireTextures(), procData.WetTextures());
            if (Environment.GetEnvironmentVariable("HP1_PROCDBG") == "1")
            {
                var firePkg = HP1.UEScript.UEPackageOpen.Load(UEInstallPath.ScriptPackageFile(root, "Fire") ?? throw new FileNotFoundException("HP1_PROCDBG: no script package Fire under " + root), FileAccess.Read);
                firePkg.InitializePackage(UELib.UnrealPackage.InitFlags.All);
                foreach (var e in firePkg.Exports)
                    if (e.Object is UELib.Core.UClass c && (e.ObjectName.ToString() is "IceTexture" or "FractalTexture" or "WaterTexture" or "WetTexture"))
                    {
                        try { c.BeginDeserializing(); } catch { }
                        Console.WriteLine($"[Ice] class {e.ObjectName}: " + string.Join(" ", new[] { "TimeMethod", "MinFrameRate", "MaxFrameRate", "PrimeCount", "HorizPanSpeed", "VertPanSpeed", "Frequency", "Amplitude", "MoveIce", "DropType", "WaveAmp" }.Select(k => $"{k}={UEObject.ClassDefaultScalar(c, k) ?? "-"}")));
                    }
            }
            IceDefs = new Dictionary<string, UEProceduralTextureData.Ice>(StringComparer.OrdinalIgnoreCase);
            foreach (var ice in procData.IceTextures())
            {
                IceDefs[ice.Path] = ice;
                if (ice.Dropped.Length > 0 || ice.SourceP8 == null || ice.GlassP8 == null)
                    Console.WriteLine($"[Ice] {ice.Path}: not drawn as ice — {(ice.Dropped.Length > 0 ? ice.Dropped : "")}{(ice.SourceP8 == null ? "no source; " : "")}{(ice.GlassP8 == null ? "no glass; " : "")}(RenderIce requires both)");
                if (ice.Defaulted.Count > 0 && Environment.GetEnvironmentVariable("HP1_PROCDBG") == "1")
                    Console.WriteLine($"[Ice] {ice.Path}: no tag, taken from UIceTexture::Init/0: {string.Join(",", ice.Defaulted)}");
            }
            foreach (string pr in procData.Problems) Console.WriteLine("[ProcTex] " + pr);
            if (Environment.GetEnvironmentVariable("HP1_PROCDBG") == "1")
            {
                foreach (var fd in procData.FireTextures().Take(5)) Console.WriteLine($"procdbg fire {fd.Path} / {fd.Name}");
                foreach (var wd in procData.WetTextures()) Console.WriteLine($"procdbg wet {wd.Path} src={wd.SourcePath}");
                Console.WriteLine($"procdbg fires={procData.FireTextures().Count} wets={procData.WetTextures().Count}");
            }
            if (args.Contains("--movers")) return MoverProbe(host);
            int mdIdx = Array.IndexOf(args, "--mesh-dump");   // skeletal mesh data: --mesh-dump <path>[,<path>...]
            if (mdIdx >= 0)
            {
                var ms = host.Runtime.MeshSource;
                foreach (string mp in args[mdIdx + 1].Split(','))
                {
                    var rm = ms.Skeletal(mp);
                    if (rm is null) { Console.WriteLine($"mesh {mp}: none"); continue; }
                    var wsum = new float[rm.numPoints]; var wcnt = new int[rm.numPoints];
                    for (int b = 0; b < rm.numBones; b++)
                        for (int k = rm.weightIdxStart[b]; k < rm.weightIdxStart[b] + rm.weightIdxCount[b]; k++) { wsum[rm.weightPointIndex[k]] += rm.weightValue[k]; wcnt[rm.weightPointIndex[k]]++; }
                    int bad = wsum.Count(x => Math.Abs(x - 1f) > 0.01f), zero = wsum.Count(x => x == 0f);
                    var scales = Enumerable.Range(0, rm.numBones).Where(b => rm.boneScale is { } bs && (Math.Abs(bs[b * 3] - 1) > 1e-4 || Math.Abs(bs[b * 3 + 1] - 1) > 1e-4 || Math.Abs(bs[b * 3 + 2] - 1) > 1e-4)).Select(b => $"{rm.boneNames[b]}({rm.boneScale[b * 3]:F3},{rm.boneScale[b * 3 + 1]:F3},{rm.boneScale[b * 3 + 2]:F3})").ToList();
                    Console.WriteLine($"mesh {mp}: points {rm.numPoints} bones {rm.numBones} weights {rm.numWeights} localPoints {rm.numLocalPoints} root={rm.rootConvention} scale=({string.Join(",", rm.scale ?? new float[0])}) origin=({string.Join(",", rm.origin ?? new float[0])}) rotOrigin=({string.Join(",", rm.rotationOrigin ?? new int[0])})");
                    Console.WriteLine($"   weight sum != 1: {bad}, without weights: {zero}, max weights per point {wcnt.Max()}; bones with scale != 1: {(scales.Count == 0 ? "none" : string.Join(" ", scales.Take(12)))}");
                    Console.WriteLine($"   bones: {string.Join(" ", rm.boneNames.Take(12))}");
                    var hm = host.Runtime.MeshCatalog.Get(mp.Substring(mp.LastIndexOf('.') + 1), mp);
                    var rp = hm.ComputeReferencePosePoints();
                    double mx = 0, sum = 0; int n = 0;
                    for (int i = 0; i < rp.Length && i < hm.Points.Length; i++) { double d = (rp[i] - hm.Points[i]).magnitude; mx = Math.Max(mx, d); sum += d; n++; }
                    Console.WriteLine($"   reference pose against the package Points: max {mx:F4}, mean {sum / Math.Max(1, n):F4} ({n} points)");
                }
                return 0;
            }
            if (args.Contains("--input-probe"))   // minimal input: right button + mouse motion, reading player fields
            {
                var stage = new HPEngine.Input.InputStage { Warn = Console.Error.WriteLine };
                var isink = new HPEngine.Input.CoreInputSink(host.Interp, host.Runtime) { Warn = Console.Error.WriteLine };
                for (int t = 0; t < 400; t++) { PrepareStep(w, h); stage.RunFrame(isink, 1f / 60f); host.Tick(1, 1f / 60f); }
                UEObject pl = host.Runtime.PlayerPawn;
                if (args.Contains("--spell-state")) { Console.WriteLine("GotoState SpellLearning: " + host.Interp.GotoStateCore(pl, "SpellLearning")); host.Tick(1, 1f / 60f); }
                if (args.Contains("--mouse-scale"))   // same deltas and dt as in the live original
                {
                    foreach (var (dx, dy, dt) in new[] { (80f, 0f, 0.03484f), (-80f, 0f, 0.04199f), (0f, 50f, 0.03540f), (0f, -50f, 0.03687f), (6f, 0f, 0.05501f), (200f, 0f, 0.03713f) })
                    {
                        stage.OnMouseMotion(dx, dy);   // SDL: yrel "down = +", as WM_MOUSEMOVE lParam
                        PrepareStep(w, h); stage.RunFrame(isink, dt);   // HoldFrame = UInput::ReadInput(dt): the axis is already ×20/dt
                        float ax = UEInterpreter.AsFloat(pl.GetProp("aMouseX")), ay = UEInterpreter.AsFloat(pl.GetProp("aMouseY"));
                        Console.WriteLine($"mouse-scale dx={dx} dy={dy} dt={dt:R} postX={ax:F4} postY={ay:F4} preX={ax * dt / 20f:F5} preY={ay * dt / 20f:F5}");
                        host.Tick(1, dt);
                    }
                    return 0;
                }
                string Dump(string tag) => $"{tag}: aMouseX={pl.GetProp("aMouseX")} aMouseY={pl.GetProp("aMouseY")} SmoothMouseX={pl.GetProp("SmoothMouseX")} SmoothMouseY={pl.GetProp("SmoothMouseY")} bAltFire={pl.GetProp("bAltFire")} bFire={pl.GetProp("bFire")} state={pl.CurrentStateName}";
                Console.WriteLine(Dump("before"));
                stage.OnMouseButton(1, true);   // SDL_BUTTON_LEFT (DefUser.ini: LeftMouse=AltFire)
                for (int t = 0; t < 10; t++) { stage.OnMouseMotion(8f, -5f); PrepareStep(w, h); stage.RunFrame(isink, 1f / 60f); host.Tick(1, 1f / 60f); if (t == 0 || t == 9) Console.WriteLine(Dump("right+motion tick " + t)); }
                stage.OnMouseButton(1, false);
                PrepareStep(w, h); stage.RunFrame(isink, 1f / 60f); host.Tick(1, 1f / 60f);
                Console.WriteLine(Dump("released"));
                for (int t = 0; t < 20; t++) { PrepareStep(w, h); stage.RunFrame(isink, 1f / 60f); host.Tick(1, 1f / 60f); if (t % 5 == 4) Console.WriteLine(Dump("idle tick " + t)); }
                return 0;
            }
            int iceIdx = Array.IndexOf(args, "--ice-png");   // ice probe: --ice-png <texture path> <out.png>, frames 0, 30, 60 (step 1/60 s) in a row
            if (iceIdx >= 0)
            {
                var d = IceDefs[args[iceIdx + 1]];
                var ice = new IceTexture(d.USize, d.VSize, d.SourceP8, d.GlassP8, d.PanningStyle, d.Frequency, d.Amplitude, d.HorizPanSpeed,
                    d.VertPanSpeed, d.UPosition, d.VPosition, d.MasterCount, d.MoveIce, d.TimeMethod, d.MinFrameRate, d.MaxFrameRate, (byte)d.PrimeCount);
                var strip = new byte[d.USize * 3 * d.VSize * 4]; var one = new byte[d.USize * d.VSize * 4];
                int col = 0;
                for (int fr = 0; fr <= 60; fr++)
                {
                    ice.Update(fr / 60.0, fr);
                    if (fr % 30 != 0) continue;
                    ice.WriteRgba(d.SourcePalette, one);
                    for (int y = 0; y < d.VSize; y++) Buffer.BlockCopy(one, y * d.USize * 4, strip, (y * d.USize * 3 + col * d.USize) * 4, d.USize * 4);
                    col++;
                }
                Png.Write(args[iceIdx + 2], d.USize * 3, d.VSize, strip);
                Console.WriteLine($"ice {d.Path} {d.USize}x{d.VSize} MoveIce={d.MoveIce} pan={d.PanningStyle} hs={d.HorizPanSpeed} vs={d.VertPanSpeed} freq={d.Frequency} amp={d.Amplitude} updates={ice.Updates} blits={ice.Blits}");
                return 0;
            }
            int apIdx = Array.IndexOf(args, "--audio-probe");
            if (apIdx >= 0) return GameAudio.Probe(host, root, int.Parse(args[apIdx + 1]));
            if (args.Contains("--weapon"))
            {
                host.Tick(200, 0.02f);
                foreach (UEObject o in host.Runtime.Actors)
                    if (o?.GetProp("Weapon") is UEObject wpn)
                        Console.WriteLine($"pawn {o.GetProp("Name")} weapon {wpn.GetProp("Name")} class={wpn.Class?.Name} mesh={wpn.GetProp("Mesh")} 3rd={wpn.GetProp("ThirdPersonMesh")} 3rdScale={wpn.GetProp("ThirdPersonScale")} hidden={wpn.GetProp("bHidden")} loc={wpn.GetProp("Location")} pawnWeaponLoc={o.GetProp("WeaponLoc")}");
                Console.WriteLine($"WeaponThirdPersonDraws={host.Runtime.WeaponThirdPersonDraws}");
                return 0;
            }
            int mlmIdx = Array.IndexOf(args, "--mover-lmatlas");
            if (mlmIdx >= 0) { host.RunOwedLoadFrame(); return MoverLmAtlas(host, args[mlmIdx + 1], int.Parse(args[mlmIdx + 2])); }


            // Key character as Windows VK (SdlKeyMap.LayoutScancode): the French digit row yields digits, non-Latin
            // letters yield Latin by US position. This is the SDL3 default; set explicitly so as not to depend on it.
            SDL_SetHint(SDL_HINT_KEYCODE_OPTIONS, "french_numbers,latin_letters");
            // An offscreen capture (--shot) or a hidden judge window (--offscreen-window, --hidden-game) must not keep the
            // display awake (author 2026-11-29: the locked screen stayed on during check runs); the game window still
            // disables the screensaver.
            if (shot is not null || OffscreenWindow) SDL_SetHint("SDL_VIDEO_ALLOW_SCREENSAVER", "1");
            // Text input is on for the whole session (UWindow edit fields, the console); without this hint SDL shows the
            // on-screen keyboard on a device without a physical one (Steam Deck: the keyboard popped up at every start, author
            // 2026-11-18). A physical keyboard still types; on the Deck Steam+X opens the keyboard when it is wanted.
            SDL_SetHint("SDL_ENABLE_SCREEN_KEYBOARD", "0");
            if (!SDL_Init(SDL_InitFlags.SDL_INIT_VIDEO)) return NoGpu("video: " + SDL_GetError(), dialog);
            if (OperatingSystem.IsLinux() && windowedGame && Script is null && !OffscreenWindow) LinuxTouchStart(touchControls, noTouchControls);
            var r = new Renderer { Anisotropy = host.Runtime.Config?.Anisotropy ?? 16, Msaa = host.Runtime.Config?.Msaa ?? 8 };
            if (!r.Create(shot is null, w, h, OffscreenWindow)) return NoGpu("GPU: " + SDL_GetError(), dialog);
            if (shot is null)
            {
                // The window is Core's viewport device (Resolution/Display Mode menu, SetRes, ToggleFullscreen). Startup
                // mode as UGameEngine::Init -> OpenWindow (UEViewportStartup: StartupFullscreen and the mode key pair,
                // -WINDOW for windowed); --size gives a window of the given size (debug).
                SetWindowIcon(r, root);
                var vp = new SdlViewportDevice(r.Window, OffscreenWindow);
                host.Natives.UseViewportDevice(vp);
                WindowViewport = vp;
                SdlViewportDevice.OpenStartup(vp, host.Runtime.Config, Environment.CommandLine, sizeFromArgs || OffscreenWindow ? (w, h) : null);
                if (!OffscreenWindow) SDL_ShowWindow(r.Window);   // created hidden (SdlRenderer.Create); a fullscreen startup shows it inside Resize
                vp.AwaitStartupMode();
                // The Launcher reads this line as "the game window is on screen" (launcher/Desktop GameModeWindow.GameWindowShown).
                Console.WriteLine($"[Viewport] {vp.SizeX}x{vp.SizeY}{(vp.Fullscreen ? " fullscreen" : " window")}");
                // Warm-up ticks step Core at the window's real pixel size, not the 1280x720 default: the shipped viewport
                // has its final size before the first frame, and HP2 HPConsole creates the UWindow root once, at the first
                // PostRender, with Root.SetScale(RealWidth / 640) and never rescales it (only RealWidth/WinWidth follow the
                // canvas). A first frame at 1280x720 left GUIScale 2 on a 5K screen: the loading screen (baseConsole.ScaleAndDraw
                // -> Root.DrawStretchedTexture) drew its 768x512 picture twice too big, Harry off screen (author 2026-11-18).
                (w, h) = r.PixelSize();
            }
            Src = new UETextureSource(root);
            // Render cache only: the font index (it opens every System/Textures package) is built here, under the splash,
            // not by the first frame that draws text — the first pause page froze one window frame for 90-185 ms.
            Src.GetFont("");
            Hud = new HPEngine.Hud.HudBatcher(
                // Runtime textures (CreateTextureFromBMP, SavePics package: save-slot pictures): Core registry.
                path => UERuntimeTextures.TryGet(path, out var rt) ? (rt.USize, rt.VSize)
                      : Src.Get(path) is { } td && td.Width > 0 ? (td.Width, td.Height) : null,
                // Native fonts (CreateNativeFont, RU edition): glyph page from Core's registry (runtime texture).
                key => UENativeFonts.PagePaths(key) ?? Src.GetFont(key)?.PagePaths);

            // The load frame emits static tiles of all lightmaps; the scene is built from it (AfterTick). HP2 publishes no
            // world frame before the first tick (UGameEngine::Draw is idle while GIsRunning is 0): its scene is built by the
            // AfterTick of the first tick that does.
            host.RunOwedLoadFrame();
            AfterTick(r);
            // NOT ORIGINAL (platform; author 2026-11-18): the game window takes the foreground BEFORE the splash closes, so
            // closing the splash does not hand the foreground to another app's window. Not on macOS: activation there is
            // requested once the window loop runs (SdlMouseCapture.MacActivate), never while the startup still blocks.
            if (shot is null && !OffscreenWindow && r.Window != null && !OperatingSystem.IsMacOS()) SDL_RaiseWindow(r.Window);
            Splash.Close();   // ExitSplash after InitEngine (HP.exe 0x1090b0eb; HP2 Game.exe the same place, 0x1090d460)
            // Windowless travel probe: --travel-png <dir>, the same Core carriers as the window (fade frames and the
            // loading screen), but the frame goes to PNG. Together with --travel-at <tick> <map>.
            int tpIdx = Array.IndexOf(args, "--travel-png");
            if (tpIdx >= 0)
            {
                string tdir = args[tpIdx + 1]; Directory.CreateDirectory(tdir);
                int fadeN = 0, screenN = 0;
                host.Runtime.PresentFadeFrameNow = ff =>
                {
                    FrameDraws(r, ff);
                    var c = Camera.From(ff.Camera);
                    r.RenderOffscreen(c, out byte[] px);
                    if (fadeN % 4 == 0) Png.Write(Path.Combine(tdir, $"fade_{fadeN:D2}.png"), r.Width, r.Height, px);
                    fadeN++;
                };
                host.Runtime.PresentLoadMapScreenNow = scr =>
                {
                    var quads = Hud.Build(scr, r.Width, r.Height, host.Runtime.FrameProducer?.LevelInfoOffsetX ?? 0);
                    r.SetHud(quads);
                    r.HideWorld = true;
                    r.RenderOffscreen(Camera.From(host.Runtime.LatestFrame.Camera), out byte[] px);
                    r.HideWorld = false;
                    Png.Write(Path.Combine(tdir, $"screen_{screenN++}.png"), r.Width, r.Height, px);
                    Console.WriteLine($"travel-png: {ParchmentProbe.Measure(Src, quads, px, r.Width, r.GammaExponent)}");
                    Console.WriteLine($"travel-png: loading screen, HUD commands {scr.Hud.Count}, fade frames before it {fadeN}");
                };
            }
            sw.Restart();
            // Window audio comes up BEFORE warm-up and receives each of its frames, as Galaxy from the first engine frame
            // (sound commands live one frame; music fades over frames).
            GameAudio audio = video is null && shot is null ? new GameAudio(host, root, device: !judgeWindow || NullAudio, pacedNullDevice: NullAudio) : null;
            FrameDigest.Hook(host, audio, drain: judgeWindow && !NullAudio);
            // --look-at <actor>: snapshot camera at LookDist from the actor (along its yaw, raised by a third), looking at
            // it; the same substitution as --cam.
            if (shot is not null && lookAt is not null)
                foreach (ActorSnapshot a in host.Runtime.LatestFrame.Actors)
                    if (string.Equals(a.Name, lookAt, StringComparison.OrdinalIgnoreCase))
                    {
                        float yaw = a.Rotation.Yaw * MathF.PI / 32768f + MathF.PI * 0.75f;
                        float cx = a.Location.x + LookDist * MathF.Cos(yaw), cy = a.Location.y + LookDist * MathF.Sin(yaw), cz = a.Location.z + LookDist / 3f;
                        float dx = a.Location.x - cx, dy = a.Location.y - cy, dz = a.Location.z - cz;
                        CamOverride = new[] { cx, cy, cz, MathF.Atan2(dz, MathF.Sqrt(dx * dx + dy * dy)) * 180f / MathF.PI, MathF.Atan2(dy, dx) * 180f / MathF.PI };
                        Console.WriteLine($"look-at {a.Name} {a.Class} @ {a.Location}");
                        break;
                    }
            // Snapshot with --cam: Core substitutes the render camera (like the original probe hp1drawlog), otherwise the
            // occlusion child frames (sky, mirrors, warp) would be built for the game camera and drawn for the snapshot
            // camera. With --probe-settle N the substitution starts N ticks before the snapshot: the original probe visits
            // points in turn and holds each point's camera for settle frames (hp1drawlog.c); before that the view is the game camera.
            (UEVector, UERotator)? probe = shot is not null && CamOverride is { Length: 5 } pc
                ? (new UEVector(pc[0], pc[1], pc[2]), new UERotator((int)MathF.Round(pc[3] * 65536f / 360f), (int)MathF.Round(pc[4] * 65536f / 360f), 0))
                : null;
            // The windowed game has no hidden warm-up: the original draws from its first tick (HP.exe MainLoop: Tick, then
            // Draw), while 50 undrawn ticks here played the first 1.24 s of the start map (3 x 0.1 s load stutter + 47 x
            // 0.02 s) behind a blank window for ~2.5 s after the splash closed (run logs: "core warm 50 ticks 2519 ms").
            // Only the ticks before the first world frame with a scene run here (HP2 publishes none before its first tick:
            // UGameEngine::Draw is idle while GIsRunning is 0); their frame is the first the window draws.
            bool untilScene = windowedGame && !warmFromArgs;
            int warmed = 0;
            for (int i = 0; untilScene ? Cur is null && i < warm : i < warm; i = ++warmed)
            {
                if (probe is not null && i == Math.Max(0, warm - (probeSettle > 0 ? probeSettle : warm)) && host.Runtime.FrameProducer is { } fp)
                    fp.ProbeCamera = probe;
                if (DrawLog.Path != null && i == 1) DrawLog.MarkFirst(host.Runtime.LatestFrame);
                if (DrawLog.Path != null && i == Math.Max(0, warm - DrawLog.StillTicks)) DrawLog.MarkState(host.Runtime.LatestFrame);
                foreach (var (pt, cmd) in probeExecAt)
                    if (pt == i) Console.WriteLine($"probe-exec@{i} '{cmd}' -> '{ProbeExec(host, cmd)}'");
                PrepareStep(w, h); var scene = Cur; host.Tick(1, WarmDt); AfterTick(r);
                audio?.Update(!ReferenceEquals(scene, Cur));
            }
            if (probe is not null && host.Runtime.FrameProducer is { ProbeCamera: null } fp0) fp0.ProbeCamera = probe;   // --warm 0
            Console.WriteLine($"core warm {warmed} ticks {sw.ElapsedMilliseconds} ms");
            foreach (string cmd in consoleCmds)
                Console.WriteLine($"console '{cmd}' -> '{UEConsoleCommand.Execute(host.Runtime.Config, cmd)}'");
            foreach (string ev in causeEvents)
                Console.WriteLine($"causeevent {ev} -> {host.CauseEventProbe(ev)} actor(s)");
            var keySink = keys.Count > 0 ? new HPEngine.Input.CoreInputSink(host.Interp, host.Runtime) { Warn = Console.Error.WriteLine } : null;
            for (int i = 0; i < post; i++)
            {
                // Death probe between ticks through Core (UEGameEngine.KillPlayerProbe; the console has no route to KillHarry).
                if (kill == i && host.KillPlayerProbe() is string victim) Console.WriteLine($"kill {victim}@{i}");
                // A load or travel in --post raises a new frame producer: the probe camera stays the snapshot camera
                // (as hp1drawlog keeps substituting it across the original's load).
                if (probe is not null && host.Runtime.FrameProducer is { ProbeCamera: null } fpp) fpp.ProbeCamera = probe;
                foreach (var (ct, cmd) in consoleAt)
                    if (ct == i) Console.WriteLine($"console@{i} '{cmd}' -> '{UEConsoleCommand.Execute(host.Runtime.Config, cmd)}'");
                foreach (var (bt, page) in books)
                    if (bt == i) Console.WriteLine($"open-book@{i} '{page}' -> {host.OpenBookProbe(page)}");
                foreach (var (kt, key) in keys)
                    if (kt == i || kt + 1 == i) keySink.CauseInput(key, kt == i ? UEInput.InputAction.Press : UEInput.InputAction.Release, 0f);
                // The window's 4:3 menu region (MenuRegionFor) while the console's UWindow is up, so a snapshot of a
                // menu is placed as the player sees it.
                bool uwin = host.Runtime.ViewportConsole is UEObject con && UEInterpreter.ToBool(con.GetProp("bUWindowActive"));
                PrepareStep(w, h, HPEngine.Input.InputStage.MenuRegion(uwin, w, h)); host.Tick(1, WarmDt); AfterTick(r);
                foreach (var (kt, key) in keys)
                    if (kt == i) Console.WriteLine($"key {key}@{i} -> uwindow={keySink.UWindowActive}");
            }

            if (video is not null) return Video(host, r, video, videoFrames);
            if (shot is not null) return Shot(host, r, shot, bench);
            return Window(host, r, audio);
        }

        // ── LEVEL SCENE ── everything built from the Core world; rebuilt on travel.
        sealed class Scene
        {
            public WorldStatic World;
            public WorldMesh Mesh;
            public LightmapAtlas Atlas;
            public ActorBuilder Actors;
            // Frame non-meshes (hpengine/Sprites): sprites, particles, shadows/marks, coronas.
            public HPEngine.Sprites.SpriteBuilder Sprites;
            public HPEngine.Sprites.ParticleBuilder Particles;
            public HPEngine.Sprites.DecalBuilder Decals;
            public HPEngine.Sprites.CoronaBuilder Coronas;
            public int[] SurfGroup;   // frame group of a level surface (WorldMesh.SurfGroup), for decals
        }
        static Scene Cur;
        static UETextureMetrics Metrics;
        static UETextureSource Src;
        public static int SceneLoads;

        static void LoadScene(Renderer r)
        {
            Host.Runtime.LoadProgress?.Invoke();   // the scene is built right after the level loads
            var sw = Stopwatch.StartNew();
            UELevelRuntime rt = Host.Runtime;
            WorldStatic world = rt.LatestFrameWorld;
            StaticGeometry g = world.Geometry;
            WorldFrame frame = rt.LatestFrame;
            var noMetrics = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            WorldMesh.TextureInfo texInfo = (string mat, out float tw, out float th, out int pf) =>
                { bool ok = Metrics.TryGet(mat, out tw, out th, out float ds, out pf); pf |= frame.PrecacheBitsOf(mat); tw *= ds; th *= ds; if (!ok) noMetrics.Add(mat); return ok; };
            var atlas = new LightmapAtlas(g, nearBack: true);
            int tiles = 0;
            if (rt.SurfaceLightmaps is { } slm) foreach (var t in slm.Tiles) if (atlas.Write(t, out _, out _, out _, out _)) tiles++;
            var pan = Sky.PanSpeeds(g, frame);
            string defaultTexture = (Host.Interp.GetLevelInfo()?.GetProp("DefaultTexture") as UEResourceRef)?.ObjectPath;
            Movers = new MoverScene(rt, frame, texInfo, pan, defaultTexture);
            // Unhandled accounting (RenderUnhandled): mover faces do not animate the AnimNext chain (BSP via AnimateWorld,
            // particles/sprites/decals/skins via the builders' FrameOf).
            foreach (Batch mb in Movers.Mesh.Batches)
                if (Anim.IsAnimated(mb.Material)) RenderUnhandled.Note("mover", "AnimNext", mb.Material);
            int moverTiles = 0;
            foreach (var t in rt.MoverLightmaps.Tiles) if (Movers.Atlas.Write(t, out _, out _, out _, out _)) moverTiles++;
            LevelFogMaps fogMaps = rt.FogMaps;
            HashSet<int> fogZones = LevelFogMaps.Zones(g, frame);
            HashSet<int> warpZones = Warp.ZoneSet(g, frame);
            WorldMesh mesh = WorldMesh.Build(g, texInfo, atlas.Place, LightmapAtlas.Width, atlas.Height, coplanarPieces: Host.Runtime.LevelCoplanarPieces, coplanarBackPieces: Host.Runtime.LevelCoplanarBackPieces, coplanarNearBackPieces: Host.Runtime.LevelCoplanarNearBackPieces, zonePan: pan, fogOf: (node, zone, pf) => fogMaps?.FogRecord(node, zone, pf) ?? -1, defaultTexture: defaultTexture, warpZones: warpZones, backZones: true);
            Fog = new FogScene(mesh, Movers.Mesh, Movers.FogKeys);   // BEFORE upload: rewrites vertex UV3 into the fog atlas (level and mover meshes)
            Movers.Fog = Fog;
            r.Proc ??= Proc; r.IceDefs ??= IceDefs;
            r.Upload(mesh, atlas, Src);
            r.CreateFogAtlas(Fog);
            r.CreateMoverAtlas(Movers.Atlas);
            Cur = new Scene { World = world, Mesh = mesh, Atlas = atlas, Actors = new ActorBuilder(rt), SurfGroup = mesh.SurfGroup };
            Interp.Facing = mesh.Planes;
            // Sprite providers (Sprites/README.md): size and bMasked are Core metrics, IceTexture is the metrics row
            // class, the AnimNext chain is UETextureAnim, Default.LifeSpan is the Core class default, visibility uses the
            // same gate as meshes.
            HPEngine.Sprites.TextureSizeFn size = (string path, out int u, out int v) =>
            {
                u = v = 0;
                if (!Metrics.TryGet(path, out float fu, out float fv, out _, out _) && !(fu > 0 && fv > 0)) return false;
                u = (int)fu; v = (int)fv; return u > 0 && v > 0;
            };
            Func<string, int> texFlags = path => { Metrics.TryGet(path, out _, out _, out _, out int tpf); return tpf | (path is not null && TickPrecacheBits.TryGetValue(path, out int pb) ? pb : 0); };
            Func<string, bool> isIce = path => Metrics.Find(path)?.Class == "IceTexture";
            // Taken per tick while Core is idle (TakeTick); a class the tick did not list is read from Core here.
            Func<string, float> lifeSpan = cls => TickLifeSpans.TryGetValue(cls, out float ls) ? ls : ClassLifeSpan(cls);
            Cur.Sprites = new HPEngine.Sprites.SpriteBuilder(size, texFlags, isIce, p => Anim.ChainLength(p), (p, k) => Anim.ChainAt(p, k), lifeSpan);
            Cur.Particles = new HPEngine.Sprites.ParticleBuilder(size, texFlags);
            Cur.Decals = new HPEngine.Sprites.DecalBuilder(size);
            // AnimNext chain frame: Core's WorldFrame.TextureFrames of the tick (TexFrame); the chain data for DT_SpriteAnimOnce
            // and the mover note stay here (Anim: package reads only, no chain state).
            Cur.Sprites.FrameOf = Cur.Particles.FrameOf = Cur.Decals.FrameOf = Cur.Actors.FrameOf = TexFrame;
            // Coronas: Core decides (UECoronas -> WorldFrame.Coronas); the builder only projects and emits tiles.
            Cur.Coronas = new HPEngine.Sprites.CoronaBuilder();
            SceneLoads++;
            Console.WriteLine($"scene #{SceneLoads} {Path.GetFileNameWithoutExtension(rt.LoadedMapPath)}: nodes {mesh.Nodes}, batches {mesh.Batches.Count}, "
                + $"atlas {LightmapAtlas.Width}x{atlas.Height} (tiles {tiles}), mirror polygons {mesh.SkippedMirror} (planes {mesh.MirrorPlanes.Count}), portals as surfaces {mesh.PortalsAsSurface}, "
                + $"without metrics {mesh.SkippedNoMetrics}; fog: zones {fogZones.Count}, surfaces {Fog.Surfaces.Count}, atlas {FogScene.W}x{Fog.H}; movers {Movers.Geo.Movers.Count} (tiles {moverTiles}, refusals {Movers.Geo.Problems.Count}, mirror planes {Movers.Mesh.MirrorPlanes.Count}); "
                + $"textures {r.TextureCount} (no pixels {r.MissingTextures.Count}, scripted {r.ScriptedTextures}); {sw.ElapsedMilliseconds} ms");
            foreach (string pr in Movers.Geo.Problems) Console.WriteLine("  mover: " + pr);
            foreach (var (mp, mn) in mesh.MirrorPlanes) Console.WriteLine($"  mirror: point {mp} normal {mn}");
            foreach (WarpPortal wp in mesh.WarpPortals) Console.WriteLine($"  warp portal: surf {wp.Surf} zones {wp.Zone0}/{wp.Zone1} plane {wp.Normal}·p={wp.Dist} (level warp zones {warpZones.Count})");
            if (mesh.WarpVisiblePortals > 0) Console.Error.WriteLine($"[Warp] STOP: visible warp-zone portals {mesh.WarpVisiblePortals} — the view through them is not ported (drawn as a surface)");
            if (noMetrics.Count > 0) Console.WriteLine($"  no metrics for {noMetrics.Count}: {string.Join(", ", noMetrics.Take(8))}");
            foreach (string m in r.MissingTextures.Take(10)) Console.WriteLine("  no pixels: " + m);
            PrepareLevel(r, frame);
        }

        // THE LEVEL'S PREPARE LIST (DECISIONS 2026-12-23, rule 3: nothing is made for the first time in play). Core's
        // frame of the load tick describes every actor of the level, drawn or not (WorldFrame.Actors: mesh, skins, style,
        // sprite texture, emitter textures); the frontend makes, behind the loading picture, what each of them is drawn
        // with by the rules its draws use (ActorBuilder.PrepareMesh, SpriteBuilder / ParticleBuilder flags, the movers'
        // and the level surfaces' batches) and decides nothing: an actor the list does not hold is not prepared.
        // HPENGINE_TEST_PREPARE=0: without it (a bench's before / after); =<kind>: without that kind (the census's mutant):
        // meshes, sprites, emitters, decals, movers, chains, reach (Core's reach list), uses (its textures by referrer), proc (procedural textures), sounds (Core: no sound read ahead), menus (the other classes' textures as canvas tiles), fonts (the native fonts' glyph pages), lightmaps (Core: no lightmap static part filled at the load); canvas-all (a measurement: every canvas use made).
        static readonly string PrepareOff = Environment.GetEnvironmentVariable("HPENGINE_TEST_PREPARE") ?? "";
        static void PrepareLevel(Renderer r, WorldFrame frame)
        {
            if (PrepareOff == "0" || frame is null) return;
            long t0 = Stopwatch.GetTimestamp(), bytes0 = r.PreparedTextureBytes;
            int meshes = 0, sprites = 0, emitters = 0, made = 0, named = 0;
            IEnumerable<string> Chain(string head)
            {
                int n = Anim.ChainLength(head);
                if (n <= 1) { yield return head; yield break; }
                for (int k = 0; k < n; k++) yield return Anim.ChainAt(head, k);
            }
            int TexFlags(string path) { Metrics.TryGet(path, out _, out _, out _, out int pf); return pf | frame.PrecacheBitsOf(path); }
            r.PrepareProcedural = PrepareOff != "proc";
            void Use(string tex, Renderer.TexDraw variant, TexLod lod) { named++; if (r.PrepareTexture(tex, variant, lod)) made++; }
            var decalIds = new HashSet<int>(); int decals = 0;
            foreach (DecalInstance di in frame.Decals) decalIds.Add(di.DecalId);
            void Actor(in ActorSnapshot a, bool decal)
            {
                if (a.Destroyed) return;
                // an attached decal (shadow, mark): the decal actor's texture, modulated (DecalBuilder)
                if (decal && a.Style == 4 && !HPEngine.Sprites.SpriteMath.NoTexture(a.TexturePath) && PrepareOff != "decals")
                {
                    decals++;
                    foreach (string f in Chain(a.TexturePath)) Use(f, Renderer.TexDraw.Normal, TextureDetail.OfSprite(HPEngine.Sprites.SpriteKind.Decal));
                }
                if (a.DrawType == 2 && PrepareOff != "meshes")   // DT_Mesh
                {
                    meshes++;
                    ActorSnapshot at = a;
                    Cur.Actors.PrepareMesh(at, Chain, (tex, alphaTest, blend, opacityMasked) => Use(tex, Renderer.TexDrawOf(alphaTest, blend, opacityMasked), TexLod.MeshSkin));
                }
                else if (a.DrawType is 1 or 7 && !HPEngine.Sprites.SpriteMath.NoTexture(a.TexturePath) && PrepareOff != "sprites")   // DT_Sprite, DT_SpriteAnimOnce
                {
                    sprites++;
                    foreach (string f in Chain(a.TexturePath))
                        Use(f, HPEngine.Sprites.SpriteMath.BlendOfFlags(HPEngine.Sprites.SpriteBuilder.FlagsOf(a.Style, TexFlags(f))) == HPEngine.Sprites.SpriteBlend.Masked ? Renderer.TexDraw.Masked : Renderer.TexDraw.Normal,
                            TextureDetail.OfSprite(HPEngine.Sprites.SpriteKind.Sprite));
                }
                if (a.Emitter.Valid && a.Emitter.TexturePaths is { Count: > 0 } et && !HPEngine.Sprites.SpriteMath.NoTexture(et[0]) && PrepareOff != "emitters")
                {
                    emitters++;
                    foreach (string f in Chain(et[0]))
                        Use(f, HPEngine.Sprites.SpriteMath.BlendOfFlags(HPEngine.Sprites.SpriteMath.StyleFlags(a.Style) | TexFlags(f)) == HPEngine.Sprites.SpriteBlend.Masked ? Renderer.TexDraw.Masked : Renderer.TexDraw.Normal,
                            TextureDetail.OfSprite(HPEngine.Sprites.SpriteKind.Particle));
                }
            }
            foreach (ActorSnapshot a in frame.Actors) Actor(a, decalIds.Contains(a.ObjectId));
            int levelNamed = named, levelMade = made;
            // THE REACH LIST (Core: UELevelRuntime.Reach.cs): the classes the level's loads hold, each as its class defaults
            // draw it - an actor spawned in play starts as that; then every texture the loads hold, read from its package
            // now (the read is the long part of a first use: the Deck's storage wakes for 35 ms), with no device texture:
            // which one it needs (masked, translucent, which mip) is known only to the draw that uses it.
            LevelReach reach = PrepareOff == "reach" ? null : Host.Runtime.Reach;
            int looks = 0, read = 0, hud = 0, menus = 0, meshesTaken = 0; double mbWorld = 0, mbCanvas = 0, mbMenus = 0, mbFonts = 0;
            // what each kind costs at this load, ms: the level's actors, the class looks, the texture reads, the meshes, the uses
            double msActors = Stopwatch.GetElapsedTime(t0).TotalMilliseconds, msLooks = 0, msRead = 0, msMeshes = 0, msUses = 0;
            long bytesReach = r.PreparedTextureBytes;
            if (reach is not null)
            {
                long k0 = Stopwatch.GetTimestamp();
                foreach (ActorSnapshot a in reach.ClassLooks) { looks++; Actor(a, false); }
                foreach (ActorSnapshot a in reach.DecalLooks) { looks++; Actor(a, true); }
                msLooks = Stopwatch.GetElapsedTime(k0).TotalMilliseconds; k0 = Stopwatch.GetTimestamp();
                foreach (string t in reach.Textures) if (r.PrepareSource(t)) read++;
                msRead = Stopwatch.GetElapsedTime(k0).TotalMilliseconds; k0 = Stopwatch.GetTimestamp();
                foreach (string m in reach.Meshes) if (Cur.Actors.PrepareMeshData(m)) meshesTaken++;
                msMeshes = Stopwatch.GetElapsedTime(k0).TotalMilliseconds; k0 = Stopwatch.GetTimestamp();
                // ... and by who holds the reference: a texture an Actor class's script names (set on a spawned actor or a
                // particle in play, and drawn by no level actor or class look) as an unmasked and, by the texture's flag, a masked world
                // texture; a HUD class's as a canvas tile;
                // a font's page as glyphs; the other classes' (below) as canvas tiles. A use these do not guess is made at
                // the draw and counted. A canvas copy of every actor texture is not made ahead (measured 2026-12-24 together
                // with the other classes' textures: 54 MB in Lev_Tut1 and 155 MB in Grandstaircase_hub;
                // HPENGINE_TEST_PREPARE=canvas-all makes them, for that measurement).
                if (PrepareOff != "uses")
                {
                    long b0 = r.PreparedTextureBytes;
                    foreach (string t in reach.WorldTextures)
                    {
                        if (r.HasWorldTexture(t)) continue;   // a level actor or a class look draws it: its variant is known
                        Use(t, Renderer.TexDraw.Normal, TexLod.Client);
                        if ((TexFlags(t) & 2) != 0) Use(t, Renderer.TexDraw.Masked, TexLod.Client);
                    }
                    mbWorld = (r.PreparedTextureBytes - b0) / 1048576.0; b0 = r.PreparedTextureBytes;
                    foreach (string t in reach.CanvasTextures) if (r.PrepareHud(t, glyph: false)) hud++;
                    if (PrepareOff == "canvas-all") foreach (string t in reach.WorldTextures) if (r.PrepareHud(t, glyph: false)) hud++;
                    mbCanvas = (r.PreparedTextureBytes - b0) / 1048576.0; b0 = r.PreparedTextureBytes;
                    // The other classes' textures (windows, menus, report and level-info pictures, icons) as canvas tiles:
                    // the first opening of the menu made them inside its frames (Steam Deck census of 1.5.0: about 400
                    // items and 71 ms a map in HP2, 23 items and 14 ms in HP1). DECISIONS 2026-12-25 "A level's entry", 5.
                    // HPENGINE_TEST_PREPARE=menus: without them.
                    if (PrepareOff != "menus") foreach (string t in reach.OtherTextures) if (r.PrepareHud(t, glyph: false)) menus++;
                    mbMenus = (r.PreparedTextureBytes - b0) / 1048576.0; b0 = r.PreparedTextureBytes;
                    foreach (string t in reach.FontPages) if (r.PrepareHud(t, glyph: true)) hud++;
                    mbFonts = (r.PreparedTextureBytes - b0) / 1048576.0;
                }
                msUses = Stopwatch.GetElapsedTime(k0).TotalMilliseconds;
            }
            // The glyph pages of the native fonts (CreateNativeFont: the Russian and other non-English editions' menu and
            // HUD fonts; none in the English ones), at the interface scale the canvas draws them at: a page is rasterised
            // at that scale (UENativeFont.Coverage) by whoever asks first, and the first frame with text in a font did it
            // inside its draw (44-68 ms a page at scale 6, the author's play of 2026-12-25). A font made later, a page
            // published again (a character outside the repertoire) or text drawn at another scale is made at its draw.
            int nativePages = 0, nativeScale = UEWorldFrameProducer.CanvasScaleFor(r.Height); double mbNative = 0;
            if (PrepareOff != "fonts")
            {
                long b0 = r.PreparedTextureBytes;
                foreach (string page in UENativeFonts.AllPagePaths()) if (r.PrepareNativeFontPage(page, nativeScale)) nativePages++;
                mbNative = (r.PreparedTextureBytes - b0) / 1048576.0;
            }
            int movers = 0;
            if (PrepareOff != "movers")
                foreach (Batch b in Movers.Mesh.Batches) { movers++; Use(b.Material, b.AlphaTest ? Renderer.TexDraw.Masked : Renderer.TexDraw.Normal, TexLod.Client); }
            int chains = PrepareOff != "chains" ? r.PrepareWorldChains(Chain) : 0;
            Console.WriteLine(FormattableString.Invariant($"[Prepare] map={Path.GetFileNameWithoutExtension(Host.Runtime.LoadedMapPath)} actors {frame.Actors.Count} (meshes {meshes}, sprites {sprites}, emitters {emitters}, decals {decals}), mover batches {movers}: textures named {named}, made {made} + {chains} surface chain frames; of them the level's actors named {levelNamed}, made {levelMade}; reach: class looks {looks}, textures {reach?.Textures.Count ?? 0} (read now {read}; world {reach?.WorldTextures.Count ?? 0} / {mbWorld:F1} MB, HUD {reach?.CanvasTextures.Count ?? 0} / {mbCanvas:F1} MB, font pages {reach?.FontPages.Count ?? 0} / {mbFonts:F1} MB, others {reach?.OtherTextures.Count ?? 0} made as canvas tiles {menus} / {mbMenus:F1} MB: canvas textures made {hud}), native font pages {nativePages} / {mbNative:F1} MB at scale {nativeScale}, sounds {reach?.Sounds.Count ?? 0} (read on a pool thread: their own line), meshes {reach?.Meshes.Count ?? 0} (taken now {meshesTaken}), Core {reach?.BuildMs ?? 0:F0} ms; device textures {(r.PreparedTextureBytes - bytes0) / 1048576.0:F1} MB of them the reach list's {(r.PreparedTextureBytes - bytesReach) / 1048576.0:F1}; ms: actors {msActors:F0}, class looks {msLooks:F0}, texture reads {msRead:F0}, meshes {msMeshes:F0}, uses {msUses:F0}; {Stopwatch.GetElapsedTime(t0).TotalMilliseconds:F0} ms{(PrepareOff.Length > 0 ? " (HPENGINE_TEST_PREPARE=" + PrepareOff + ")" : "")}"));
        }

        // Before the Core step: the screen size to Core (it picks the interface scale and the canvas, D-44), 4:3 menu
        // region, Hor+ (both NOT ORIGINAL).
        // 4:3 menu region (NOT ORIGINAL, DECISIONS 2026-09-29: menus, pause and loading) — not for the HP2 vendor bar
        // (author 2026-11-18, option (b)): VendorManager.SetConsoleVendorBarFlags sets HPConsole.bVendorBar together with
        // bUWindowActive over the playing world, and the region pillarboxed the world with it. The pause page draws its
        // own world-covering background, so the frame's DrawWorld cannot tell the two apart; bVendorBar does. Read only.
        // Both flags are read from Core as the last tick left them: the vendor's Yes/No (VendorTransaction.PlayerInput,
        // a script event inside the tick) clears them together, and a menu flag sampled before that tick (the input
        // stage's) pillarboxed the next frame of the world.
        static int MenuRegionFor(int pxw, int pxh)
        {
            var con = Host.Runtime.ViewportConsole as UEObject;
            bool menu = con is not null && UEInterpreter.ToBool(con.GetProp("bUWindowActive")) && !UEInterpreter.ToBool(con.GetProp("bVendorBar"));
            int region = HPEngine.Input.InputStage.MenuRegion(menu, pxw, pxh);
            lastMenuShown = menu;
            if (region != lastMenuRegion) Console.WriteLine($"[region] menu region {lastMenuRegion} -> {region} (frame {Host.Runtime.LatestFrame?.Tick})");
            return lastMenuRegion = region;
        }
        static int lastMenuRegion;
        static bool lastMenuShown;   // the menu predicate above at the last tick post (any aspect; the automatic logic rate)

        static void PrepareStep(int screenW, int screenH, int consoleRegion = 0)
        {
            var fp = Host.Runtime.FrameProducer;
            if (fp is null) return;
            fp.SetScreen(screenW, screenH);
            fp.SetConsoleRegion(consoleRegion / fp.CanvasScale);
            fp.SetWideScreen(horPlus: true, levelInfo43: true);
        }

        // The OS cursor in the canvas pixels PrepareStep gives Core (window points -> pixels -> / scale, minus the menu region).
        static unsafe (float X, float Y) CanvasCursor(Renderer r)
        {
            float x, y;
            SDL_GetMouseState(&x, &y);
            float d = SDL_GetWindowPixelDensity(r.Window);
            if (!(d > 0)) d = 1f;
            int scale = Host.Runtime.FrameProducer?.CanvasScale ?? 1;
            return (x * d / scale - (Host.Runtime.FrameProducer?.ConsoleRegionOffsetX ?? 0), y * d / scale);
        }

        // The same in two halves for the Core thread: the OS cursor in window pixels (window thread, SDL), then the canvas
        // conversion (Core's scale and menu region, read on the thread that runs the tick).
        static unsafe (float X, float Y) RawCursor(Renderer r)
        {
            float x, y;
            SDL_GetMouseState(&x, &y);
            float d = SDL_GetWindowPixelDensity(r.Window);
            if (!(d > 0)) d = 1f;
            return (x * d, y * d);
        }
        static (float X, float Y) ScaleCursor((float X, float Y) p)
        {
            int scale = Host.Runtime.FrameProducer?.CanvasScale ?? 1;
            return (p.X / scale - (Host.Runtime.FrameProducer?.ConsoleRegionOffsetX ?? 0), p.Y / scale);
        }

        // After the Core tick: world change (travel) rebuilds the scene; otherwise frame lightmap tiles go to the GPU.
        static void AfterTick(Renderer r)
        {
            UELevelRuntime rt = Host.Runtime;
            // The scene follows the world of Core's latest frame (UELevelRuntime.LatestFrameWorld): the held loading screen
            // of a browsing tick carries none, so the old scene stays (unused) until the new world's first frame.
            if (rt.LatestFrameWorld is null) return;
            if (!ReferenceEquals(rt.LatestFrameWorld, Cur?.World) && rt.LatestFrameWorld.Geometry is not null)
            {
                LoadScene(r);
                if (SceneDigest) { SceneDigestTicks = 0; Console.WriteLine($"scene-digest #{SceneLoads} +0 {rt.LifecycleDigest()}"); }
                return;
            }
            if (Cur is null) return;   // no scene until Core publishes a world frame with geometry
            if (SceneDigest && ++SceneDigestTicks == SceneDigestLate) Console.WriteLine($"scene-digest #{SceneLoads} +{SceneDigestLate} {rt.LifecycleDigest()}");
            WorldFrame f = rt.LatestFrame;
            r.UpdateTiles(Cur.Atlas, rt.SurfaceLightmaps);
            HitchTiles += r.TilesLastFrame;
            if (rt.MoverLightmaps is { } ml) { r.UpdateTiles(Movers.Atlas, ml.Tiles, moverAtlas: true); HitchTiles += r.TilesLastFrame; }
        }
        static double HitchAfterTickMs, HitchHoldMs;   // the hitch record's AfterTick and hold.Update time since the last present (a measurement aid)
        static int HitchTiles;   // the hitch record's lightmap tiles handed to the renderer since the last present (a measurement aid)

        // --scene-digest (audit/lifecycle_check.sh): Core's load-derived presentation data of the world (UELevelRuntime.LifecycleDigest,
        // read-only) at the scene load and SceneDigestLate ticks later; printed, never written back.
        static bool SceneDigest;
        const int SceneDigestLate = 60;
        static int SceneDigestTicks;
        static MoverScene Movers;
        static readonly List<HPEngine.Hud.HudQuad> _hud2 = new();
        static bool _loggedControl;
        static readonly List<HPEngine.Hud.HudQuad> _coronaQuads = new();
        static float LastRealDt = 1f / 60f;
        static readonly List<ActorDraw> _spritePool = new();

        static ActorDraw SpriteToDraw(HPEngine.Sprites.SpriteDraw s, int i)
        {
            while (_spritePool.Count <= i) _spritePool.Add(new ActorDraw());
            ActorDraw d = _spritePool[i];
            d.Vertices.Clear(); d.Indices.Clear();
            d.ActorId = s.ActorId; d.Texture = s.Texture; d.Blend = (ActorBlend)(int)s.Blend; d.Unlit = false; d.WorldMode = -1; d.Lightmapped = false; d.MoverAtlas = false; d.UvOffU = d.UvOffV = 0;
            // Render locks particles with LOD 0 (0x10b1514a); sprites, coronas, decals with -1 (UCanvas::DrawTile, decal 0x10b2643d).
            d.Lod = TextureDetail.OfSprite(s.Kind);
            d.NoSmooth = s.NoSmooth; d.AlphaTest = s.Blend == HPEngine.Sprites.SpriteBlend.Masked; d.FrameView = s.FrameView;
            // Sprites, particles and decals carry the frame that drew them (FrameView, one batch per frame);
            // coronas are 2D.
            d.LogKind = s.Kind switch { HPEngine.Sprites.SpriteKind.Particle => "PARTICLE", HPEngine.Sprites.SpriteKind.Decal => "DECAL", HPEngine.Sprites.SpriteKind.Corona => "CORONA", _ => "SPRITE" };
            d.LogOwner = DrawLog.Path != null ? Host.Runtime.FindActorById(s.ActorId)?.GetProp("Name")?.ToString() : null;
            d.Group = s.Kind != HPEngine.Sprites.SpriteKind.Decal ? RenderRules.ActorGroup(s.LatePass)
                : RenderRules.DecalGroup(s.Surf, Cur.SurfGroup, s.SurfPolyFlags, s.SurfTexturePolyFlags);
            foreach (var v in s.Vertices) d.Vertices.Add(new Vertex { X = v.X, Y = v.Y, Z = v.Z, U = v.U, V = v.V, R = v.R, G = v.G, B = v.B, A = 1f });
            foreach (int k in s.Indices) d.Indices.Add((uint)k);
            return d;
        }
        static FogScene Fog;
        static UEGameEngine Host;
        static UETextureAnim Anim;
        // The frame Core's TextureUses gave each chain head this tick (WorldFrame.TextureFrames, TakeTick). A chain the
        // frame did not list was not used by Core this tick: drawn as its head, said once per texture (loud).
        static IReadOnlyDictionary<string, string> TickTextureFrames = new Dictionary<string, string>();
        // The Precache bits of the tick (WorldFrame.PrecacheBits, TakeTick): the sprites' and particles' texture word.
        static IReadOnlyDictionary<string, int> TickPrecacheBits = new Dictionary<string, int>();
        static string TexFrame(string path)
        {
            if (path is not null && TickTextureFrames.TryGetValue(path, out string frame)) return frame;
            if (path is not null && Anim.IsAnimated(path)) RenderUnhandled.Note("texanim", "chain-not-used-by-core", path);
            return path;
        }
        static HPEngine.ProcTex.ProcTextures Proc;
        static Dictionary<string, UEProceduralTextureData.Ice> IceDefs;
        static int RenderFrame;
        static float WarmDt = 0.02f;
        static double TargetFps = 60;
        // Monitor rate of the window (0 = unknown: render at the logic rate).
        // NOT ORIGINAL: windowed game log: all console output is duplicated into
        // <install>/HPEngineData/logs/run_<date>_<time>.log; survives rebuilds, independent of the launch method.
        // The last 20 logs are kept.
        static string RunLogDir;   // SpotReport screenshots go next to the run log
        static void StartRunLog(string dir)
        {
            Directory.CreateDirectory(dir);
            RunLogDir = dir;
            foreach (var old in new DirectoryInfo(dir).GetFiles("run_*.log").OrderByDescending(f => f.Name).Skip(19)) old.Delete();
            var file = new StreamWriter(Path.Combine(dir, $"run_{DateTime.Now:yyyyMMdd_HHmmss}.log")) { AutoFlush = true };
            Console.SetOut(TextWriter.Synchronized(new QueuedWriter(new Tee(Console.Out, file))));
            Console.SetError(TextWriter.Synchronized(new QueuedWriter(new Tee(Console.Error, file))));
            // The runtime prints an unhandled exception to fd 2 directly, past Console.Error: without this the journal of a
            // crashed run just stops (seen in the Lev_Tut3 mirror room).
            AppDomain.CurrentDomain.UnhandledException += (_, e) => { Console.Error.WriteLine($"[Crash] unhandled exception: {e.ExceptionObject}"); QueuedWriter.Drain(); };
            AppDomain.CurrentDomain.ProcessExit += (_, _) => QueuedWriter.Drain();
            Console.WriteLine($"[Log] journal: {((FileStream)file.BaseStream).Name}");
        }

        // NOT ORIGINAL (Linux touch screen; public PR #32 and DECISIONS 2026-12-25). The touch path (Input/TouchControls.cs) is
        // on with --touch-controls, and by itself when SDL reports a touch screen and a gamepad is connected at start (a Steam
        // Deck): there it draws nothing and only lets a finger tap menus and draw the HP1 spell lesson. A touch screen without
        // a gamepad stays as it was (the mode would show its on-screen gamepad after the first touch): that needs the flag.
        // --no-touch-controls: never. One line in the run log says what SDL sees and what was chosen.
        static unsafe void LinuxTouchStart(bool asked, bool refused)
        {
            var devices = new List<string>();
            using (var ids = SDL_GetTouchDevices())
                for (int i = 0; ids is not null && i < ids.Count; i++)
                    devices.Add($"{SDL_GetTouchDeviceName(ids[i]) ?? "?"} ({SDL_GetTouchDeviceType(ids[i]).ToString().Replace("SDL_TOUCH_DEVICE_", "").ToLowerInvariant()})");
            bool pad = HPEngine.Input.SdlGamepad.IsConnected();
            bool on = !refused && (asked || (devices.Count > 0 && pad));
            string why = refused ? "off (--no-touch-controls)" : asked ? "on (--touch-controls)"
                : on ? "on (a touch screen and a gamepad: finger taps in menus and the spell lesson, nothing drawn)"
                : devices.Count == 0 ? "off (no touch screen)" : "off (a touch screen without a gamepad: --touch-controls turns the on-screen controls on)";
            // The touch mode owns the fingers: SDL's own touch-to-mouse synthesis is off, whatever the environment asks.
            if (on && !SDL_SetHintWithPriority("SDL_TOUCH_MOUSE_EVENTS", "0", SDL_HintPriority.SDL_HINT_OVERRIDE))
            {
                Console.Error.WriteLine("[Input] could not disable SDL touch-to-mouse synthesis: " + SDL_GetError());
                on = false; why = "off (SDL kept its touch-to-mouse synthesis)";
            }
            HPEngine.Input.TouchControls.LinuxEnabled = on;
            HPEngine.Input.TouchControls.LinuxVirtualPad = asked;
            Console.WriteLine($"[Touch] video driver {SDL_GetCurrentVideoDriver()}, touch devices {devices.Count}{(devices.Count > 0 ? ": " + string.Join(", ", devices) : "")}; gamepad {(pad ? "connected" : "none")}; touch controls {why}");
        }

        // NOT ORIGINAL: a start-up failure in a native dialog (when: packaging/FatalDialog.cs). Works before SDL_Init.
        // No window or GPU device: a "[Crash] " line the launchers' banner shows (exit 2 has no line of its own) and, for a
        // player start, the dialog — was a silent exit (review 2026-11-28).
        // A start-up failure before the crash handler and run log exist: a "[Crash] " line, the dialog for a player start, exit 4.
        static int StartFailed(string msg, bool dialog)
        {
            Console.Error.WriteLine("[Crash] " + msg);
            if (dialog) FatalBox(msg);
            return HPEngine.Packaging.InstallRoot.ExitCode;
        }
        static int NoGpu(string why, bool dialog)
        {
            string msg = "the game window could not be opened (" + why + ")";
            Console.Error.WriteLine("[Crash] " + msg);
            if (dialog) FatalBox(msg);
            return 2;
        }
        static void FatalBox(string message) =>
            SDL_ShowSimpleMessageBox(SDL_MessageBoxFlags.SDL_MESSAGEBOX_ERROR, "HPEngine", message, null);

        // The package reader library (UELib) prints its own read diagnostics for every package and object: headers,
        // "Trailing data", "PropertyTag value size error". Known and harmless
        // (~80% of a playthrough log); they stay on the console and are left out of the log file.
        static readonly string[] LibraryNoise =
        {
            "PropertyTag value size error", "Trailing data for object", "Package Version:", "Build:", "Branch:UELib",
            "Package Flags:", "Names Count:", "GUID:", "Generations Count:", "UELib.DeserializationException", " ---> System.IO.EndOfStreamException",
        };
        static bool IsLibraryNoise(string s) => s is not null && Array.Exists(LibraryNoise, p => s.StartsWith(p, StringComparison.Ordinal));

        // NOT ORIGINAL (scheduling only): the console and the run journal are written by one background thread, in order. A
        // line written on the window thread no longer waits for the file: on the Steam Deck a write could block ~33 ms when the
        // kernel wrote the journal back (every ~5 s), and the window missed refreshes (HP2 Entryhall_hub, Deck 2026-12-21).
        // Drain (process exit, an unhandled exception) waits until everything queued is written.
        sealed class QueuedWriter(TextWriter inner) : TextWriter
        {
            static readonly System.Collections.Concurrent.BlockingCollection<(TextWriter W, string S, bool Line)> Queue = new();
            static int _pending;
            static QueuedWriter()
            {
                var t = new Thread(() =>
                {
                    foreach (var (w, s, line) in Queue.GetConsumingEnumerable())
                    {
                        try { if (line) w.WriteLine(s); else w.Write(s); } catch (Exception e) when (e is IOException or ObjectDisposedException) { }
                        Interlocked.Decrement(ref _pending);
                    }
                })
                { IsBackground = true, Name = "log writer" };
                t.Start();
            }
            static void Put(TextWriter w, string s, bool line) { Interlocked.Increment(ref _pending); Queue.Add((w, s, line)); }
            public static void Drain() { var sw = Stopwatch.StartNew(); while (Volatile.Read(ref _pending) > 0 && sw.ElapsedMilliseconds < 2000) Thread.Sleep(1); }
            public override System.Text.Encoding Encoding => inner.Encoding;
            public override void Write(char c) => Put(inner, c.ToString(), false);
            public override void Write(string s) => Put(inner, s, false);
            public override void Write(char[] buffer, int index, int count) => Put(inner, new string(buffer, index, count), false);
            public override void WriteLine(string s) => Put(inner, s, true);
            public override void WriteLine() => Put(inner, "", true);
            public override void Flush() { }
        }

        sealed class Tee(TextWriter a, TextWriter b) : TextWriter
        {
            public override System.Text.Encoding Encoding => a.Encoding;
            public override void Write(char c) { a.Write(c); b.Write(c); }
            public override void Write(string s) { a.Write(s); b.Write(s); }
            public override void WriteLine(string s) { a.WriteLine(s); if (!IsLibraryNoise(s)) b.WriteLine(s); }
            public override void Flush() { a.Flush(); b.Flush(); }
        }

        // Cached until a display event (DisplayEvent): the query was made every frame and on macOS took ~2 ms on average,
        // once 354 ms (a frozen world frame in the HP2 product-budget route). Draw pacing only.
        static double DisplayHz(Renderer r)
        {
            if (_displayHz >= 0) return _displayHz;
            SDL_DisplayMode* m = SDL_GetCurrentDisplayMode(SDL_GetDisplayForWindow(r.Window));
            return _displayHz = m != null && m->refresh_rate > 0 ? m->refresh_rate : 0;
        }
        static double _displayHz = -1;
        // Run log only (issue #21: a run the player calls 120 Hz logged 60): the refresh rate the pacer has, SDL's and macOS's own
        // answer for the main display, at the start and the end of the window loop, so a missed rate change shows which copy is old.
        static void LogDisplay(string when, Renderer r)
        {
            SDL_DisplayMode* m = SDL_GetCurrentDisplayMode(SDL_GetDisplayForWindow(r.Window));
            string os = "";
            if (OperatingSystem.IsMacOS())
            {
                IntPtr mode = CGDisplayCopyDisplayMode(CGMainDisplayID());
                if (mode != IntPtr.Zero) { os = FormattableString.Invariant($", macOS main display {CGDisplayModeGetRefreshRate(mode):F2} Hz"); CGDisplayModeRelease(mode); }
            }
            Console.WriteLine(FormattableString.Invariant($"[Display] {when}: pacer {_displayHz:F2} Hz, SDL {(m != null ? m->refresh_rate : 0):F2} Hz{os}"));
        }
        const string CoreGraphics = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
        [System.Runtime.InteropServices.DllImport(CoreGraphics)] static extern uint CGMainDisplayID();
        [System.Runtime.InteropServices.DllImport(CoreGraphics)] static extern IntPtr CGDisplayCopyDisplayMode(uint display);
        [System.Runtime.InteropServices.DllImport(CoreGraphics)] static extern double CGDisplayModeGetRefreshRate(IntPtr mode);
        [System.Runtime.InteropServices.DllImport(CoreGraphics)] static extern void CGDisplayModeRelease(IntPtr mode);
        static void DisplayEvent(SDL_EventType t, Renderer r)
        {
            if (t == SDL_EventType.SDL_EVENT_WINDOW_DISPLAY_CHANGED || (t >= SDL_EventType.SDL_EVENT_DISPLAY_FIRST && t <= SDL_EventType.SDL_EVENT_DISPLAY_LAST))
            { _displayHz = -1; r.Presents.Reset(); }
        }
        static bool FpsFromArgs;
        const double MinLoadScreenSeconds = 2.0;
        static readonly Stopwatch Wall = Stopwatch.StartNew();
        static HPEngine.Hud.HudBatcher Hud;   // animated texture frames (Core, UTexture::Tick)
        static float LookDist = 300f;
        static float[] CamOverride;
        static bool DebugCam;   // --cam x,y,z,pitch,yaw (degrees)
        static bool PerfTitle;
        static readonly List<ActorDraw> _dyn = new(), _built = new();

        // Texture Detail menu item (`set ini:Engine.Engine.ViewportManager TextureDetail <name>`, FEOptionsPage.uc:583):
        // Core's config holds the value, parsing and formula are HP1.Core UETextureLod; polled every frame (the port needs
        // no Flush: the LOD is part of the cache key, like LOD in Lock's CacheID). An unrecognised value shipped does not
        // accept — the level stays, loudly.
        static readonly HashSet<string> _detailRejected = new(StringComparer.OrdinalIgnoreCase);
        static void ApplyTextureDetail(Renderer r)
        {
            UEConfig cfg = Host.Runtime.Config;
            if (cfg is null) return;
            string td = cfg.TextureDetail, sd = cfg.SkinDetail;
            int t = UETextureLod.Resolve(td, r.TextureDetailLevel, out bool badT);
            int s = UETextureLod.Resolve(sd, r.SkinDetailLevel, out bool badS);
            if (badT && _detailRejected.Add("T:" + td)) Console.Error.WriteLine($"[Texture] TextureDetail '{td}' is not a name of enum Details (UByteProperty::ImportText refuses it); level unchanged");
            if (badS && _detailRejected.Add("S:" + sd)) Console.Error.WriteLine($"[Texture] SkinDetail '{sd}' is not a name of enum Details; level unchanged");
            if (t != r.TextureDetailLevel || s != r.SkinDetailLevel)
            {
                r.ApplyTextureDetail(t, s);
                Console.WriteLine($"[Texture] TextureDetail={UETextureLod.DetailNames[t]} SkinDetail={UETextureLod.DetailNames[s]}");
            }
        }

        // THE CORE READS OF ONE TICK, made while Core is idle (the window's Core thread runs the next tick meanwhile, CoreThread.cs):
        // texture detail and brightness settings, the menu region offset, the fog maps, the actors' light lists, vertex fog
        // and triangle order (ActorBuilder.Prepare), the movers' coplanar cut and the sprites' class LifeSpan. Everything a
        // frame draws between ticks comes from here or from the tick's WorldFrame — never from live Core.
        static float TickBrightness;
        static int TickConsoleOffsetX, TickConsoleRegionWidth;
        static readonly Dictionary<string, float> TickLifeSpans = new(StringComparer.OrdinalIgnoreCase);
        static void TakeTick(Renderer r, WorldFrame f, float alpha)
        {
            ApplyTextureDetail(r);
            TickBrightness = Host.Runtime.Config.Brightness;
            TickConsoleOffsetX = Host.Runtime.FrameProducer?.ConsoleRegionOffsetX ?? 0;
            TickConsoleRegionWidth = Host.Runtime.FrameProducer?.ConsoleRegionWidth ?? 0;
            Fog.Fill(Host.Runtime.FogMaps);   // Core's fog maps of the tick, per frame of the tree
            Cur.Actors.Alpha = alpha;
            TickTextureFrames = f.TextureFrames;
            TickPrecacheBits = f.PrecacheBits;
            Cur.Actors.Prepare(f, Wall.Elapsed.TotalSeconds);
            Movers.TakeTick(f.Tick);
            TickLifeSpans.Clear();
            foreach (ActorSnapshot a in f.Actors)
                if (a.DrawType == 7 && !TickLifeSpans.ContainsKey(a.Class)) TickLifeSpans[a.Class] = ClassLifeSpan(a.Class);   // DT_SpriteAnimOnce (SpriteBuilder)
        }

        static float ClassLifeSpan(string cls)
        {
            var c = HP1.Core.UEClassRegistry.Shared?.Find(cls);
            return c is null ? 0f : UEInterpreter.AsFloat(Host.Interp.GetClassDefault(c, "LifeSpan"));
        }

        // Frame dynamic batches: actors + mover surfaces (their lightmap tiles go into the mover atlas).
        // alpha/levelTime: frame between logic ticks (FramePacing.cs); by default the current tick.
        // full = false — a frame between logic ticks: visibility and light stay the tick's; sprite tiles follow the frame camera.
        // takeTick (default: full) — the frame takes the tick's Core reads itself (TakeTick); false — they were taken while Core
        // was idle and this first frame of the tick re-emits the prepared actors at its alpha.
        static bool? _visualModeLogged;   // the WorldFrame.EnhancedVisuals last written to the log (FrameDraws)
        static void FrameDraws(Renderer r, WorldFrame f, float alpha = 1f, float? levelTime = null, bool full = true, bool? takeTick = null)
        {
            float lt = levelTime ?? Host.Runtime.PresentedLevelTime;
            bool take = takeTick ?? full;
            if (take) TakeTick(r, f, alpha);
            r.EnhancedVisuals = f.EnhancedVisuals;   // Original / Enhanced world sampler — Core's decision for this frame
            if (_visualModeLogged != f.EnhancedVisuals)   // the run log says which mode the player saw: at start and on each switch
            {
                _visualModeLogged = f.EnhancedVisuals;
                Console.WriteLine(f.EnhancedVisuals ? $"Visual mode: Enhanced ({(r.Samples > 1 ? $"MSAA {r.Samples}x" : "no MSAA")})" : "Visual mode: Original");
            }
            UEFrameSets.CheckLive(f, "FrameDraws");
            ActorBuilder actors = Cur.Actors;
            actors.Alpha = alpha;
            r.UploadFog(Fog);
            r.SetDrawn(f.Drawn, f.DrawnTextures);   // Core's world polygons per view and the textures DrawFrame updated
            r.TakeScriptedTexels(f.ScriptedTexels);   // ScriptedTexture texels Core's Tick/RenderTexture wrote this tick
            r.AnimateWorld(lt, f.TextureFrames);
            if (take) actors.EmitPrepared();
            else actors.Reemit(alpha);
            Movers.Build(f, lt, f.Tick, alpha);
            // Core occlusion child frames (WorldFrame.Views): a mirror batch is a level or mover plane.
            WorldMesh levelMesh = Cur.Mesh; MoverScene movers = Movers;
            r.SetViews(f.Views, src => src.Surf >= 0
                ? (levelMesh.MirrorPlaneOfSurf.TryGetValue(src.Surf, out int lp) ? lp : -1)
                : movers.MirrorPlaneOf(src.MoverId, src.MoverPoly) is int mp and >= 0 ? levelMesh.MirrorPlanes.Count + mp : -1);
            // 2D frame: coronas, flash (ScreenEffects.FlashQuad), HUD/menu/sides (Hud.Build), ScreenEffects.Overlay.
            var (pw, ph) = r.PixelSize();
            var quads = Hud.Build(f, pw, ph, TickConsoleOffsetX, TickConsoleRegionWidth);
            // Coronas are screen quads after the world and before the HUD, Translucent without depth (DrawIcon, PolyFlags 0x104).
            Cur.Coronas.Build(f, pw, ph, alpha < 1f ? f.Camera : null);   // between ticks: tiles at the frame's lerped master camera
            _coronaQuads.Clear();
            foreach (var cd in Cur.Coronas.Draws)
            {
                var v0 = cd.Vertices[0]; var v2 = cd.Vertices[2];
                _coronaQuads.Add(HPEngine.Hud.ScreenEffects.CoronaQuad(v0.X, v0.Y, v2.X, v2.Y, v0.U, v0.V, v2.U, v2.V,
                    v0.R, v0.G, v0.B, cd.Texture, cd.NoSmooth));
            }
            HPEngine.Hud.ScreenEffects.Overlay(_hud2, _coronaQuads, HPEngine.Hud.ScreenEffects.FlashQuad(f.ViewFlash, pw, ph), quads);
            if (HPEngine.Input.TouchControls.Enabled && f.PlayerControl != _loggedControl)   // when the touch controls switch (WorldFrame.PlayerControl)
            {
                _loggedControl = f.PlayerControl;
                Console.WriteLine($"[Control] {(f.PlayerControl ? "player controls Harry" : "no direct control")}{(f.PointerTracing ? " (spell lesson)" : "")}");
            }
            HPEngine.Input.TouchControls.AppendOverlay(_hud2, pw, ph, f.PointerTracing, f.PlayerControl);   // NOT ORIGINAL: touch controls
            r.SetHud(_hud2);
            r.SetCanvasActors(f.Hud, f.CanvasFovAngle, f.CanvasFrameSize.X * f.CanvasScale, f.CanvasFrameSize.Y * f.CanvasScale);
            // Menu brightness (UClient.Brightness, FEOptionsPage.BrightnessChanged): D3DDrv gamma ramp over the whole frame.
            r.GammaExponent = HPEngine.Hud.ScreenEffects.GammaExponent(TickBrightness);
            _built.Clear(); foreach (var d in actors.Draws) if (d.Indices.Count > 0) _built.Add(d);
            _built.AddRange(Movers.Draws);
            // Sprites, particles, shadows use the actor path (texel × vertex colour).
            // Sprite tiles face the camera of the frame being drawn (DrawActorSprite uses Frame->Coords every frame); the
            // set of sprites stays the tick's (WorldFrame.SpriteActors). Decal pieces move with their decal between ticks
            // (Interp.Decals): built per frame.
            Cur.Sprites.Alpha = alpha;
            Cur.Sprites.Build(f);
            Cur.Decals.Build(f);
            Cur.Particles.Build(f);
            int sd = 0;
            foreach (var list in new[] { Cur.Sprites.Draws, Cur.Particles.Draws, Cur.Decals.Draws })
                foreach (var sdraw in list) _built.Add(SpriteToDraw(sdraw, sd++));
            // Actors in Core's DrawActorSprite order (WorldFrame.DrawOrder); the renderer draws the list as given.
            HPEngine.Sprites.SpriteMath.InCoreOrder(_built, f, d => RenderRules.IsActorGroup(d.Group),
                d => d.ActorId, d => d.FrameView, _dyn);
            r.SetActors(_dyn);
            r.TickProc(++RenderFrame, Wall.Elapsed.TotalSeconds);
            foreach (string pr in Proc.Problems.Skip(_procReported)) Console.WriteLine(pr);
            _procReported = Proc.Problems.Count;
        }
        static int _procReported;

        // A live-probe command (--probe-exec-at, window script `exec`): the probe's `causeevent <Tag>` (a cheat exec, not
        // UEConsoleCommand), its pcall `<actor> Trigger player player` (`trigger <actor>`), `kill` (death -> slot reload, as
        // --kill), `event <actor> <Event>` (that event, the player not moved: a chest's
        // HandleSpellAlohomora), `pcall <actor> <function> [args]` (the probe's pcall: UEGameEngine.PCallProbe), else the console
        // through UEGameEngine.ConsoleProbe (live actors).
        static string ProbeExec(UEGameEngine host, string cmd)
            => cmd.StartsWith("causeevent ", StringComparison.OrdinalIgnoreCase) ? $"{host.CauseEventProbe(cmd[11..].Trim())} actor(s)"
            : cmd.StartsWith("trigger ", StringComparison.OrdinalIgnoreCase) ? host.TriggerProbe(cmd[8..].Trim())
            : cmd.Equals("kill", StringComparison.OrdinalIgnoreCase) ? $"kill {host.KillPlayerProbe()}"
            : cmd.StartsWith("reach ", StringComparison.OrdinalIgnoreCase) ? $"reach {host.ReachProbe(cmd[6..].Trim())}"
            : cmd.StartsWith("peek ", StringComparison.OrdinalIgnoreCase) && cmd.Split(' ', StringSplitOptions.RemoveEmptyEntries) is { Length: 3 } pk ? host.PeekProbe(pk[1], pk[2])
            : cmd.StartsWith("bump ", StringComparison.OrdinalIgnoreCase) ? $"bump {host.ReachProbe(cmd[5..].Trim(), "Bump")}"
            : cmd.StartsWith("event ", StringComparison.OrdinalIgnoreCase) && cmd.Split(' ', StringSplitOptions.RemoveEmptyEntries) is { Length: 3 } ev ? $"event {host.EventProbe(ev[1], ev[2])}"
            : cmd.StartsWith("pcall ", StringComparison.OrdinalIgnoreCase) && cmd.Split(' ', StringSplitOptions.RemoveEmptyEntries) is { Length: >= 3 } pc ? $"pcall {host.PCallProbe(pc[1], pc[2], pc[3..])}"
            : host.ConsoleProbe(cmd);

        static int Shot(UEGameEngine host, Renderer r, string path, int bench)
        {
            WorldFrame f = host.Runtime.LatestFrame;
            if (!f.Camera.Valid) { Console.Error.WriteLine("no camera in the frame"); return 3; }
            // Windowless interpolation check (FramePacing.cs): HP1_SHOT_ALPHA=<α> runs one more logic tick and a frame at
            // fraction α between it and the previous tick (α = 1 is a regular snapshot of the next tick).
            float shotAlpha = 1f; float? shotLt = null; bool shotFull = true;
            if (float.TryParse(Environment.GetEnvironmentVariable("HP1_SHOT_ALPHA"), System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out float sa))
            {
                FrameDraws(r, f);   // last tick's poses go into the history
                WorldFrame prev = f; float prevLt = host.Runtime.PresentedLevelTime;
                host.Tick(1, 1f / 60f); AfterTick(r);
                // As the window: the first frame after a tick is full (α ≈ 0), the following ones light (positions from interpolation).
                WorldFrame f0 = Interp.Frame(prev, host.Runtime.LatestFrame, 0f, 1f / 60f);
                FrameDraws(r, f0, 0f, prevLt);
                shotAlpha = sa; shotFull = false;
                shotLt = Interp.Lerp(prevLt, host.Runtime.PresentedLevelTime, sa);
                f = Interp.Frame(prev, host.Runtime.LatestFrame, sa, 1f / 60f);
            }
            FrameDraws(r, f, shotAlpha, shotLt, shotFull);
            Console.WriteLine("actors: " + Cur.Actors.Stats);
            Console.WriteLine($"fatness: actors displaced per frame {Cur.Actors.FatActors}, in the frame with Fatness != 128: {string.Join(", ", f.Actors.Where(x => !x.Destroyed && x.Fatness != 128 && x.DrawType == 2).Select(x => x.Name + "=" + x.Fatness).Take(10))}");
            foreach (string pr in Cur.Actors.Stats.Problems.Take(8)) Console.WriteLine("  " + pr);
            Console.WriteLine($"  textures total {r.TextureCount}, without pixels {r.MissingTextures.Count}, scripted texel uploads {r.ScriptedUploads}");
            foreach (string m in r.MissingTextures) Console.WriteLine("  no pixels: " + m);
            var cam = Camera.From(f.Camera);
            if (CamOverride is { Length: 5 } co)
            {
                // HP1_FOGDUMP=<file>: Core's fog-map bytes of the master frame per lightmap (built for the snapshot camera: Core
                // occlusion runs at the --cam probe camera) for comparison with the original probe's FOGDATA.
                var cso = new CameraSnapshot(true, f.Camera.ViewActorId, new UEVector(co[0], co[1], co[2]),
                    new UERotator((int)MathF.Round(co[3] * 65536f / 360f), (int)MathF.Round(co[4] * 65536f / 360f), 0), f.Camera.FovAngle, f.Camera.BehindView);
                cam = Camera.From(cso);
                string fogDump = Environment.GetEnvironmentVariable("HP1_FOGDUMP");
                if (fogDump is { Length: > 0 } && Host.Runtime.FogMaps is { Tiles.Count: > 0 } fdm)
                {
                    // Per lightmap the tile of its first record with a fog map in the walk (the original journals FOGDATA
                    // once per iLightMap); `fogrec <lm> <polygons>` for every such record of the master frame (the merge
                    // rule, checked against the live original's journal of SURF records).
                    var dt = new Dictionary<int, byte[]>();
                    foreach (int key in fdm.RecordPolys[0].Keys) dt.TryAdd(fdm.Records[key].Of.LightMap, fdm.Tiles[0][key]);
                    using var fw = new StreamWriter(fogDump) { NewLine = "\n" };
                    foreach (var kv in dt.OrderBy(k => k.Key))
                    {
                        LevelFogMaps.Surf fs = fdm.ByLightMap[kv.Key];
                        fw.WriteLine($"fog {kv.Key} {fs.UClamp} {fs.VClamp}");
                        fw.WriteLine(string.Concat(Enumerable.Range(0, kv.Value.Length / 4).Select(i => BitConverter.ToUInt32(kv.Value, i * 4).ToString("x8"))));
                    }
                    foreach (var kv in fdm.RecordPolys[0]) fw.WriteLine($"fogrec {fdm.Records[kv.Key].Of.LightMap} {kv.Value}");
                    int other = fdm.RecordPolys[0].Keys.Count(k => !fdm.Tiles[0][k].AsSpan().SequenceEqual(dt[fdm.Records[k].Of.LightMap]));
                    Console.WriteLine($"fogdump: tiles {dt.Count}, records {fdm.RecordPolys[0].Count} ({other} with bytes other than their lightmap's first record), sources {fdm.LastLights} -> {fogDump}");
                }
            }
            DrawLog.Begin(path);
            DrawLog.Camera(cam.X, cam.Y, cam.Z, cam.Pitch, cam.Yaw, cam.Roll, cam.Fov, r.Width, r.Height);
            DrawLog.States(f);
            // FX: emitter state read from Core (read only), the counterpart of the original hp1drawlog FX line (vtx=).
            if (DrawLog.Path != null)
                foreach (ActorSnapshot a in f.Actors)
                    if (Host.Runtime.FindActorById(a.ObjectId) is { } fx && UEInterpreter.ClassIsA(fx.Class, "ParticleFX"))
                        DrawLog.Line(FormattableString.Invariant($"FX\tname={a.Name}\talive={Host.Runtime.FrameProducer.FxStateOf(fx).Particles.Count}\tlod={UEInterpreter.AsFloat(fx.GetProp("LOD"))}\tage={UEInterpreter.AsFloat(fx.GetProp("Age"))}\telapsed={UEInterpreter.AsFloat(fx.GetProp("ElapsedTime"))}\temitted={UEInterpreter.ToInt(fx.GetProp("ParticlesEmitted"))}\tresidue={UEInterpreter.AsFloat(fx.GetProp("EmissionResidue"))}"));
            DrawLog.MeshLods(f);
            r.RenderOffscreen(cam, out byte[] rgba);
            DrawLog.Coronas(Cur.Coronas.Draws, f);
            DrawLog.End();
            Png.Write(path, r.Width, r.Height, rgba);
            Console.WriteLine($"shot -> {path}  cam {f.Camera.Location} rot {f.Camera.Rotation} fov {f.Camera.FovAngle}");
            Console.WriteLine($"shot views: mirror {r.MirrorPasses}, warp {r.WarpPasses}, sky {r.SkyPasses}, sampled {r.ViewsSampled}; Core frames "
                + string.Join(",", f.Views.Select(v => v.Kind + "@" + v.Parent)));

            // Timing: Core tick+frame, lightmaps and render with GPU wait, separately.
            double core = 0, tiles = 0, render = 0, lmMs = 0;
            long pa0 = UELevelRuntime.ProfileActorsTicks, pf0 = UELevelRuntime.ProfileFrameTicks, pp0 = UELevelRuntime.ProfileProjectTicks;
            var sw = new Stopwatch();
            // HP1_MEMLOG=N: managed heap after a full collection and resident size every N bench frames
            int memEvery = int.TryParse(Environment.GetEnvironmentVariable("HP1_MEMLOG"), out int me) ? me : 0;
            // HP1_MEMROUTE="<frames>;<console command>;...": every <frames> bench frames the heap line (tagged with the
            // leg number), then the next command of the cycle ("open Lev_Tut1b", "open save5.usa") — travels and loads.
            string[] route = Environment.GetEnvironmentVariable("HP1_MEMROUTE")?.Split(';');
            int routeEvery = route is { Length: > 1 } ? int.Parse(route[0]) : 0, leg = 0;
            static void MemLine(string tag, int n)
            {
                long total = GC.GetTotalMemory(true); var gi = GC.GetGCMemoryInfo(GCKind.FullBlocking);
                Console.WriteLine($"{tag} {n} gc {total >> 20} MB live {(gi.HeapSizeBytes - gi.FragmentedBytes) >> 20} MB frag {gi.FragmentedBytes >> 20} MB rss {Environment.WorkingSet >> 20} MB");
            }
            for (int i = 0; i < bench; i++)
            {
                if (memEvery > 0 && i % memEvery == 0) MemLine("mem", i);
                if (routeEvery > 0 && i % routeEvery == 0)
                {
                    MemLine("memleg", leg);
                    string cmd = route[1 + leg++ % (route.Length - 1)];
                    Console.WriteLine($"memroute '{cmd}' -> '{UEConsoleCommand.Execute(host.Runtime.Config, cmd)}' scene {host.Runtime.LatestFrame.Camera.Valid}");
                }
                PrepareStep(r.Width, r.Height); sw.Restart(); host.Tick(1, 1f / 60f); core += sw.Elapsed.TotalMilliseconds;
                lmMs += host.Runtime.LastLightmapMs;
                sw.Restart(); AfterTick(r);
                FrameDraws(r, host.Runtime.LatestFrame); tiles += sw.Elapsed.TotalMilliseconds;
                // A travel's loading frames carry no camera (the window keeps the last one, Interp.Follow): nothing to render.
                sw.Restart(); if (host.Runtime.LatestFrame.Camera.Valid) r.RenderOffscreen(Camera.From(host.Runtime.LatestFrame.Camera), out _, download: false); render += sw.Elapsed.TotalMilliseconds;
            }
            Console.WriteLine($"bench {bench} frames: core {core / bench:F2} ms (of which lightmaps {lmMs / bench:F2}), "
                + $"tiles+actors {tiles / bench:F2} ms, render+GPU {render / bench:F2} ms, total {(core + tiles + render) / bench:F2} ms "
                + $"=> {1000.0 * bench / (core + tiles + render):F0} fps");
            if (UELevelRuntime.ProfileTicks && bench > 0)
            {
                double k = 1000.0 / Stopwatch.Frequency / bench;
                Console.WriteLine($"core profile per frame: actors {(UELevelRuntime.ProfileActorsTicks - pa0) * k:F2} ms, engine frame {(UELevelRuntime.ProfileFrameTicks - pf0) * k:F2} ms (of which projection {(UELevelRuntime.ProfileProjectTicks - pp0) * k:F2})");
            }
            Console.WriteLine("actors (last frame): " + Cur.Actors.Stats);
            Console.WriteLine($"sprites: sprites {Cur.Sprites.Draws.Count}, particles {Cur.Particles.Draws.Count}, shadows {Cur.Decals.Draws.Count}, coronas {Cur.Coronas.Draws.Count}; refusals: {Cur.Sprites.Report} | {Cur.Particles.Report} | {Cur.Decals.Report} | {Cur.Coronas.Report}");
            Console.WriteLine("proctex: " + Proc.Journal());
            if (Environment.GetEnvironmentVariable("HP1_PROCDBG") == "1")
                foreach (string k in r.TextureKeys)
                {
                    string cls = Metrics.Find(k.Split('|')[0])?.Class;
                    if (cls != null && cls != "Texture") Console.WriteLine($"procdbg used {k} class={cls}");
                }
            Console.WriteLine($"hud: quads {r.HudQuads}, tiles {Hud.Tiles}, texts {Hud.Texts}, missing textures {Hud.TexMiss}+{r.HudMissing}, missing fonts {Hud.FontMiss}");
            Console.WriteLine($"scenes loaded: {SceneLoads}; lightmaps with dynamic lights (+0x48): {Host.Runtime.SurfaceLightmaps?.DynamicLightmaps ?? 0}");
            int nz = 0; byte[] fa = Fog.Atlases.Count > 0 ? Fog.Atlases[0] : Array.Empty<byte>();
            for (int i = 0; i < fa.Length; i += 4) if ((fa[i] | fa[i + 1] | fa[i + 2] | fa[i + 3]) != 0) nz++;
            Console.WriteLine($"fog: sources in the frame {Host.Runtime.FogMaps?.LastLights}, tiles {Fog.Surfaces.Count}, non-zero texels {nz} (master atlas)");
            Console.WriteLine($"movers: fog slots {Movers.FogKeys.Count}, fog-mapped polygons (master) {(Fog.MoverBuilt.Count > 0 ? Fog.MoverBuilt[0].Count : 0)}, fog records spanning tiles {Host.Runtime.FogMaps?.MoverSpanning}");
            Console.WriteLine($"movers: zone changes (lightmap layer) during the measurement {Host.Runtime.MoverLightmaps?.ZoneSwitches}; world: panned batches {r.PannedBatches}, animated {r.AnimatedBatches}");
            return 0;
        }

        // Windowless recording: Core tick of 1/30 s per frame, frame by frame to PNG.
        static int Video(UEGameEngine host, Renderer r, string dir, int frames)
        {
            Directory.CreateDirectory(dir);
            for (int i = 0; i < frames; i++)
            {
                PrepareStep(r.Width, r.Height); host.Tick(1, 1f / 30f);
                WorldFrame f = host.Runtime.LatestFrame;
                if (!f.Camera.Valid) continue;
                AfterTick(r); f = host.Runtime.LatestFrame;
                var cam = Camera.From(f.Camera);
                FrameDraws(r, f);
                r.RenderOffscreen(cam, out byte[] rgba);
                Png.Write(Path.Combine(dir, $"f{i:D4}.png"), r.Width, r.Height, rgba);
            }
            Console.WriteLine($"video: {frames} frames -> {dir}");
            return 0;
        }

        // Probe: what the brush model of each frame mover carries (nodes/surfaces/lightmaps/polygons).
        static int MoverProbe(UEGameEngine host)
        {
            WorldFrame f = host.Runtime.LatestFrame;
            int n = 0;
            foreach (ActorSnapshot a in f.Actors)
            {
                if (a.DrawType != 3) continue;   // DT_Brush
                UEObject o = host.Runtime.FindActorById(a.ObjectId);
                if (o is null) continue;
                try
                {
                    var m = host.Runtime.BrushModelOf(o);
                    StaticGeometry g = m.BuildStaticGeometry();
                    int lmSurf = g.Surfaces.Count(x => x.LightMap >= 0);
                    Console.WriteLine($"{a.Name,-22} {a.Class,-16} brush={a.Mover.BrushName} nodes={g.Nodes.Length} surfs={g.Surfaces.Length} lightmaps={g.LightMaps.Length} surfsWithLm={lmSurf} polysRef={m.ParseTables?.PolysRef} zone={a.ZoneNumber}");
                }
                catch (Exception ex) { Console.WriteLine($"{a.Name} {a.Class}: REFUSED {ex.Message}"); }
                n++;
            }
            Console.WriteLine($"brush actors in the frame: {n}");
            return 0;
        }

        // Mover lightmap tiles in --lmatlas format: all nodes use zone `zone`.
        static int MoverLmAtlas(UEGameEngine host, string outPath, int zone)
        {
            UEMoverGeometry geo = host.Runtime.BuildMoverGeometry(_ => zone);
            var lm = new LevelSurfLightmapRuntime(geo.Geometry, geo.LightBits);
            lm.Update(host.Runtime.LatestFrame, host.Runtime.FrameProducer?.LightmapFx, host.Runtime.ZoneAmbientHSB);
            StaticGeometry g = geo.Geometry;
            var w = new System.Text.StringBuilder();
            w.Append("lm ").Append(g.LightMaps.Length).Append('\n');
            var hasSurf = new bool[g.LightMaps.Length];
            foreach (StaticSurface sf in g.Surfaces) if (sf.LightMap >= 0) hasSurf[sf.LightMap] = true;
            for (int i = 0; i < g.LightMaps.Length; i++)
                w.Append(g.LightMaps[i].UClamp).Append(' ').Append(g.LightMaps[i].VClamp).Append(' ').Append(hasSurf[i] ? 1 : 0).Append('\n');
            foreach (LevelSurfLightmapRuntime.Tile t in lm.Tiles)
                w.Append("tile ").Append(t.LightMap).Append(' ').Append(t.Width).Append(' ').Append(t.Height)
                 .Append(' ').Append(t.Frame ? 1 : 0).Append(' ').Append(t.Zone).Append('\n').Append(Convert.ToHexString(t.Rgb)).Append('\n');
            File.WriteAllText(outPath, w.ToString());
            Console.WriteLine($"mover-lmatlas: lightmaps {g.LightMaps.Length}, tiles {lm.Tiles.Count}, zone {zone} -> {outPath}");
            return 0;
        }

        // Window icon (on macOS also the Dock) from the installation: System/hp.ico, largest entry (packaging/GameIcon.cs).
        // Missing file or unparsed format: loud on stderr, the window stays without an icon.
        static void SetWindowIcon(Renderer r, string root)
        {
            // The icon file the game ships beside its exe: HP1 System/hp.ico, HP2 System/Game.ico.
            string ico = UEEdition.Of(root).Game == UEEdition.Game.HP2 ? "Game.ico" : "hp.ico";
            string path = UEInstallPath.File(Path.Combine(root, "System", ico)) ?? Path.Combine(root, "System", ico);
            SetWindowIcon(r.Window, path);
        }

        // The icon of an .ico file (largest entry) on a window; HP3's own window calls it with its Help/hppoa.ico (Hp3Game).
        internal static void SetWindowIcon(SDL_Window* window, string path)
        {
            try
            {
                var (w, h, rgba) = HPEngine.Packaging.GameIcon.DecodeLargest(File.ReadAllBytes(path));
                fixed (byte* px = rgba)
                {
                    SDL_Surface* s = SDL_CreateSurfaceFrom(w, h, SDL_PixelFormat.SDL_PIXELFORMAT_ABGR8888, (IntPtr)px, w * 4);
                    if (s == null || !SDL_SetWindowIcon(window, s)) Console.Error.WriteLine($"[Icon] {path}: {SDL_GetError()}");
                    else Console.WriteLine($"[Icon] {path} {w}x{h}");
                    if (s != null) SDL_DestroySurface(s);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException or NotSupportedException or ArgumentOutOfRangeException)
            {
                Console.Error.WriteLine($"[Icon] {path}: {e.Message} — window without an icon");
            }
        }

        static SdlViewportDevice WindowViewport;   // window device of the Core viewport (Alt+Enter)

        // Window loop switches (CoreThread.cs). SingleThread: Core tick and drawing on the window thread, the loop before the Core
        // thread (judge baseline, diagnosis). The rest are judge/bench seams: DrawHzOverride assumes that display rate (a bench
        // without that monitor), Script runs a fixed-step scripted session, DigestOut writes the per-tick state digest,
        // OffscreenWindow keeps the window hidden and draws offscreen, QuitAfter ends the loop after that many seconds.
        static bool SingleThread;
        static double DrawHzOverride, QuitAfter;
        static WindowScript Script;
        static bool WindowStress;
        static StreamWriter DigestOut;
        // --frame-trace (audit/product_budget.sh, audit/hp2_menu_region_check.sh): one line per Core tick (its wall time, the
        // synchronous presentations inside it, HP2 SAVEPACTORS calls/ms in it, GC counts, the total GC pause ms and allocated MB so far, the mover brushes the tracker re-added so far, the menu region it got and Core's console flags when the region was taken)
        // and per presented frame (the wall gap since the previous presentation and its kind: w window, p save progress,
        // f LoadMap fade, l loading screen, g the travel gate). Written from both threads: the writer is the lock.
        static StreamWriter FrameTrace;

        // Hitch records in the run log (author 2026-12-12: "micro freezes when a card drops out of a chest" had no data): a
        // Core tick longer than two logic steps (the world stops moving: interpolation has no next tick) or a presented frame
        // more than two draw periods after the previous one. At most 200 lines a session; the count at exit.
        // HPENGINE_TEST_LATE_TICK=<period>:<ms> (a test hook, inert unset): every <period>-th Core tick sleeps <ms> first, so a
        // fast machine has the late ticks of a slower one (with HPENGINE_TEST_VSYNC: what a late tick costs on the screen).
        static readonly (int Period, int Ms) TestLateTick = Environment.GetEnvironmentVariable("HPENGINE_TEST_LATE_TICK")?.Split(':') is { Length: 2 } lt
            && int.TryParse(lt[0], out int ltp) && int.TryParse(lt[1], out int ltm) ? (ltp, ltm) : (0, 0);
        static int hitchCount;
        static void Hitch(string kind, string text)
        {
            int n = Interlocked.Increment(ref hitchCount);
            if (n <= 200) Console.WriteLine(FormattableString.Invariant($"[Hitch] {kind} t={Wall.Elapsed.TotalSeconds:F2}s {text}"));
        }
        // One Core tick's cost (TickJob, Core thread): wall ms, the outermost spawns (count of all, ms), the frame build ms (its
        // occlusion, projection and surface lightmap parts) and the actor pass ms (UELevelRuntime.Phase*: always booked),
        // package catalogue changes (a lazy package load), GCs and their pause, MB the Core thread allocated; Linux / macOS: the
        // thread's own CPU ms, Linux: KB it read from the disk itself (a tick much longer than cpu + gcpause waited: a cold file, a lock,
        // the scheduler).
        static TickCost lastTick;
        readonly struct TickCost
        {
            public readonly long Spawn, Build, Act, Occ, Proj, Lm; public readonly int Spawns, Pkg, Gc0, Gc1, Gc2; public readonly double Pause, Cpu; public readonly long DiskKb;
            public readonly double Ms; readonly string _text;
            TickCost(long spawn, long build, int spawns, int pkg, double pause, double ms = 0, string text = null)
            { Spawn = spawn; Build = build; Spawns = spawns; Pkg = pkg; Act = UELevelRuntime.PhaseActorsTicks; Occ = UELevelRuntime.PhaseOccludeTicks; Proj = UELevelRuntime.PhaseProjectTicks; Lm = UELevelRuntime.PhaseLightmapTicks; Gc0 = GC.CollectionCount(0); Gc1 = GC.CollectionCount(1); Gc2 = GC.CollectionCount(2); Pause = pause; Ms = ms; _text = text; (Cpu, DiskKb) = ThreadUsage.Now(); }
            public string Text => _text ?? "";
            public static TickCost Now(UELevelRuntime rt)
                => new(rt.SpawnTicks, rt.FrameBuildTicks, rt.SpawnCalls, HP1.Core.UEClassRegistry.Shared?.Generation ?? 0, GC.GetTotalPauseDuration().TotalMilliseconds);
            // The text only when it is read: a hitch (ms over the threshold) or --frame-trace; it ends with the loaded map (players' logs).
            public static TickCost Since(TickCost a, UELevelRuntime rt, int k, long t0, long t1, long alloc0, double hitchMs, bool trace)
            {
                TickCost b = Now(rt);
                string made = (t1 - t0) * 1000.0 / Stopwatch.Frequency <= hitchMs ? "" : UESlow.Take();
                double f = 1000.0 / Stopwatch.Frequency, ms = (t1 - t0) * f;
                return new(b.Spawn, b.Build, b.Spawns, b.Pkg, b.Pause, ms, ms <= hitchMs && !trace ? null : FormattableString.Invariant(
                    $"tick={k} ms={ms:F1} spawns={b.Spawns - a.Spawns}/{(b.Spawn - a.Spawn) * f:F1}ms build={(b.Build - a.Build) * f:F1}ms (occlusion={(b.Occ - a.Occ) * f:F1} project={(b.Proj - a.Proj) * f:F1} lightmaps={(b.Lm - a.Lm) * f:F1}) actors={(b.Act - a.Act) * f:F1}ms pkgloads={b.Pkg - a.Pkg} gc={b.Gc0 - a.Gc0}/{b.Gc1 - a.Gc1}/{b.Gc2 - a.Gc2} gcpause={b.Pause - a.Pause:F1}ms coremb={(GC.GetAllocatedBytesForCurrentThread() - alloc0) / 1048576.0:F1}{(b.Cpu >= 0 ? FormattableString.Invariant($" cpu={b.Cpu - a.Cpu:F1}ms") : "")}{(b.DiskKb >= 0 ? $" diskkb={b.DiskKb - a.DiskKb}" : "")} map={System.IO.Path.GetFileNameWithoutExtension(rt.LoadedMapPath ?? "?")}{made}"));
            }
        }
        static long traceLast;
        // PlayBudget: the presentations that belong to a load or a transition (Core's synchronous ones and the travel gate)
        static int budgetSync;
        // t: wall seconds (Stopwatch) at the end of the present; a: the interpolation fraction the frame was built with
        // (-1: none). Pacing evenness from t, a and the "post" lines: tools/pacing_metrics.py.
        static void TracePresent(char kind, long drawStart = 0, double acquireWait = -1, float alpha = -1f)
        {
            if (kind != 'w') budgetSync++;
            if (FrameTrace is null) return;
            long now = Stopwatch.GetTimestamp();
            lock (FrameTrace)
            {
                if (traceLast != 0) FrameTrace.WriteLine(FormattableString.Invariant($"frame gap={(now - traceLast) * 1000.0 / Stopwatch.Frequency:F2} kind={kind}")
                    + (drawStart != 0 ? FormattableString.Invariant($" draw={(now - drawStart) * 1000.0 / Stopwatch.Frequency:F2} walloc={GC.GetAllocatedBytesForCurrentThread() / 1048576.0:F2}") : "")
                    + (acquireWait >= 0 ? FormattableString.Invariant($" acq={acquireWait * 1000.0:F2}") : "")
                    + FormattableString.Invariant($" t={now / (double)Stopwatch.Frequency:F5}")
                    + (alpha >= 0 ? FormattableString.Invariant($" a={alpha:F4}") : ""));
                traceLast = now;
            }
        }
        static bool OffscreenWindow, ModsInJudgeWindow, HiddenGame;
        static bool NullAudio;

        static int Window(UEGameEngine host, Renderer r, GameAudio audio)
        {
            int lastUnderruns = 0, lastDropped = 0;
            HP1.Core.UETrace.Playthrough = Console.WriteLine;   // cutscene starts etc. in the playthrough log
            bool threaded = !SingleThread;
            MainThread.Bind();
            using CoreThread coreThread = threaded ? new CoreThread() : null;
            Console.WriteLine($"[Pace] Core tick on {(threaded ? "its own thread" : "the window thread (--single-thread)")}");
            // The window device Core calls from its tick (SetRes, ToggleFullscreen, GetRes, the Alt+Enter route): on the Core
            // thread every call runs on the window thread and Core waits for the answer (MarshalledViewportDevice).
            IViewportDevice device = WindowViewport is null ? null : threaded ? new MarshalledViewportDevice(WindowViewport) : WindowViewport;
            if (threaded && device is not null) host.Natives.UseViewportDevice(device);
            // Input: hpengine/Input: SDL events -> InputStage -> CoreInputSink before the Core tick. Escape is a game key.
            // Free camera (F) only with --debug-cam.
            var input = new HPEngine.Input.InputStage { Warn = Console.Error.WriteLine };
            HPEngine.Input.TouchControls.MouseMotion = input.OnMouseMotion;   // a drawing finger moves like the mouse
            HPEngine.Input.TouchControls.MenuPointer = input.OnMenuTouch;   // a finger on a menu taps there
            // Linux, a touch screen handed over as a mouse: the OS pointer in the window's pixels and the mouse devices' names
            // (TouchControls.PointerButton).
            HPEngine.Input.TouchControls.MouseName = id => SDL_GetMouseNameForID((SDL_MouseID)id);
            HPEngine.Input.TouchControls.Pointer = () =>
            {
                float gx, gy; int wx, wy, ww, wh;
                SDL_GetGlobalMouseState(&gx, &gy);
                if (!SDL_GetWindowPosition(r.Window, &wx, &wy) || !SDL_GetWindowSize(r.Window, &ww, &wh) || ww <= 0 || wh <= 0) return null;
                var (pw, ph) = r.PixelSize();
                return ((gx - wx) * pw / ww, (gy - wy) * ph / wh);
            };
            input.ToCanvas = ScaleCursor;
            var sink = new HPEngine.Input.CoreInputSink(host.Interp, host.Runtime) { Warn = Console.Error.WriteLine, Viewport = device };
            // iOS: UIKit shows its on-screen keyboard while text input is on, whatever SDL_ENABLE_SCREEN_KEYBOARD says, and it
            // stayed over the game all session. Text input only with a hardware keyboard there (one connected later types keys
            // but no characters until the next start).
            if (!OperatingSystem.IsIOS() || SDL_HasKeyboard()) SDL_StartTextInput(r.Window);
            // Mouse capture: InputStage decides (SetMouseCapture events), the window carries it out; a mode switch re-applies.
            // On the Core thread both halves run on the window thread, Core waiting: the capture, then the cursor read right
            // after it (a release puts the cursor back); the cursor of a tick is otherwise read before the tick is posted,
            // where the single-thread loop reads it (no event pump lies between).
            HPEngine.Input.SdlMouseCapture.Init();
            (float X, float Y) cursorRaw = default;
            // A judge/bench window (hidden or scripted) never grabs the OS mouse and reads no OS input.
            bool isolated = Script is not null || OffscreenWindow;
            void UpdateLinuxTouch()
            {
                if (!HPEngine.Input.TouchControls.LinuxEnabled) return;
                var (width, height) = r.PixelSize();
                var frame = host.Runtime.LatestFrame;
                HPEngine.Input.TouchControls.UpdateContext(width, height, frame.PointerTracing, frame.PlayerControl, frame.PointerTracePoint, frame.Camera.FovAngle);
            }
            bool stress = WindowStress && Script is not null;
            if (stress) Script.OsEvents = true;
            int stressFed = 0, stressForced = 0; long busyLoops = 0, lateWaits = 0;
            if (isolated) { input.OsCapture = _ => { }; input.CursorPosition = () => ScaleCursor(default); }
            else if (threaded)
            {
                input.OsCapture = captured => MainThread.Invoke(() => { HPEngine.Input.SdlMouseCapture.Apply(r.Window, captured); cursorRaw = RawCursor(r); });
                input.CursorPosition = () => ScaleCursor(cursorRaw);
            }
            else
            {
                input.OsCapture = captured => HPEngine.Input.SdlMouseCapture.Apply(r.Window, captured);
                input.CursorPosition = () => CanvasCursor(r);
            }
            // Gamepad: Core polls it in its tick. On the Core thread the first poll is read on the window thread (Core waiting);
            // from then on the window thread reads the pad before posting each tick and Core gets that state (SDL updates
            // the pad only in the event pump, so it is the state the single-thread loop reads inside the tick).
            UEInput.GamepadRead padRead = Script is not null ? Script.ReadPad : HPEngine.Input.TouchControls.Read;   // = SdlGamepad.Read without touch controls
            bool padActive = false, padOk = false; UEInput.GamepadState padState = default;
            if (threaded)
                input.Gamepad = (out UEInput.GamepadState s) =>
                {
                    if (!padActive) { (padOk, padState) = MainThread.Invoke(() => (padRead(out var g), g)); padActive = true; Console.WriteLine("[CoreThread] gamepad: Core polls it; first read on the window thread"); }
                    s = padState; return padOk;
                };
            else input.Gamepad = padRead;
            if (WindowViewport is not null) WindowViewport.ModeApplied = input.ViewportChanged;
            if (Script is not null)
            {
                if (host.Natives is UEGameEngineNatives gn) gn.WallSeconds = Script.WallSeconds;
                host.Runtime.LocalTimeSource = () => new DateTime(2001, 11, 16, 12, 0, 0);
            }
            CameraSnapshot followCam = host.Runtime.LatestFrame.Camera;
            Camera fly = Camera.From(followCam);
            var keys = new HashSet<SDL_Keycode>();
            bool follow = true, running = true, debugCam = DebugCam;
            using var audioOwner = audio;
            // Level travel (hpengine/Travel, Travel/README.md): the gate is black with 2D until the first frame of the new
            // world with a camera; LoadMap fade frames and the DrawLevelInfo loading screen are presented SYNCHRONOUSLY from
            // Core (PresentFadeFrameNow / PresentLoadMapScreenNow) while host.Tick loads the world.
            var hold = new HPEngine.Travel.TravelFrameHold(host.Runtime.LatestFrame) { Log = Console.WriteLine };
            Camera presentCam = Camera.From(host.Runtime.LatestFrame.Camera);
            // Map loading is synchronous (UGameEngine::LoadMap) and takes up to ~3 s; meanwhile the window pumps
            // the OS queue from the Core carrier, otherwise macOS/Windows declare it hung. Events stay in the SDL queue
            // and are handled after loading. 50 ms step, so the OS is not called per actor. On the Core thread the pump is
            // posted to the window thread (SDL events belong to it).
            double lastPump = 0;
            host.Runtime.LoadProgress = () =>
            {
                double t = Wall.Elapsed.TotalSeconds;
                if (t - lastPump < 0.05) return;
                lastPump = t;
                MainThread.Post(() => SDL_PumpEvents());
            };
            host.Runtime.PresentAudioNow = (channels, resumeSerial) => audioOwner?.ApplyChannels(channels, resumeSerial);
            // A synchronous presentation from inside the tick takes the window until the tick is taken: the window thread
            // draws no frame of its own meanwhile (the single-thread loop draws none during a tick either).
            bool presentedDuringJob = false; int fadeFrames = 0, loadScreens = 0, progressFrames = 0;
            string loadShot = null;   // window script `loadshot`: the tick's synchronously presented frames, offscreen to PNG
            // UGameEngine::SaveGame -> PaintProgress (UELevelRuntime.PaintProgress): the saving frame (FlashFog (0, 0.1, 0.25,
            // 0.2), baseConsole.DrawLevelAction's caption) is on screen BEFORE SavePackage and stays there while the package
            // is written, as shipped. The window never took it (no carrier since the Unity frontend), so a save showed no
            // frame at all (author 2026-11-18).
            host.Runtime.PresentProgressNow = pf =>
            {
                MainThread.Invoke(() =>
                {
                    if (pf.Camera.Valid) presentCam = Camera.From(pf.Camera);
                    FrameDraws(r, pf);
                    r.RenderToWindow(presentCam);
                    if (loadShot is not null)
                    {
                        r.RenderOffscreen(presentCam, out byte[] spx);
                        Png.WriteOpaque(loadShot, r.Width, r.Height, spx);
                        Console.WriteLine($"[Script] loadshot -> {loadShot} save frame, hud {pf.Hud.Count}");
                    }
                    presentedDuringJob = true; progressFrames++; TracePresent('p');
                });
                return true;
            };
            host.Runtime.PresentFadeFrameNow = ff => MainThread.Invoke(() =>
            {
                host.Runtime.LoadProgress();
                if (ff.Camera.Valid) presentCam = Camera.From(ff.Camera);
                FrameDraws(r, ff);
                r.RenderToWindow(presentCam);
                if (loadShot is not null)
                {
                    r.RenderOffscreen(presentCam, out byte[] lpx);
                    Png.WriteOpaque(loadShot, r.Width, r.Height, lpx);
                    Console.WriteLine($"[Script] loadshot -> {loadShot} hud {ff.Hud.Count}");
                }
                presentedDuringJob = true; fadeFrames++; TracePresent('f');
            });
            // The loading screen is held at least MinLoadScreenSeconds (NOT ORIGINAL): a level loads in a fraction of a
            // second and the screen merely flickered. The hold is after loading; the world does not tick meanwhile.
            // The screen is built once, when presented from Core, and held without rebuilding.
            double loadShownAt = -1; WorldFrame loadScreen = null; List<HPEngine.Hud.HudQuad> loadHud = null;
            host.Runtime.PresentLoadMapScreenNow = screen => MainThread.Invoke(() =>
            {
                if (loadShownAt < 0) loadShownAt = Wall.Elapsed.TotalSeconds;
                if (!ReferenceEquals(screen, loadScreen))
                {
                    var (sw2, sh2) = r.PixelSize();
                    // Centred 4:3 with bars, like the menu and pause (Core LevelInfo43).
                    loadHud = new(Hud.Build(screen, sw2, sh2, host.Runtime.FrameProducer?.LevelInfoOffsetX ?? 0));
                    loadScreen = screen;
                }
                r.SetHud(loadHud);
                r.HideWorld = true;
                r.RenderToWindow(presentCam);
                if (loadShot is not null)
                {
                    r.RenderOffscreen(presentCam, out byte[] lpx);
                    Png.WriteOpaque(loadShot, r.Width, r.Height, lpx);
                    Console.WriteLine($"[Script] loadshot -> {loadShot} loading screen, hud {screen.Hud.Count}");
                    loadShot = null;   // the screen is the last frame of a load; the hold re-presents the same one
                }
                r.HideWorld = false;
                presentedDuringJob = true; loadScreens++; TracePresent('l');
                if (FrameTrace is not null) lock (FrameTrace) FrameTrace.WriteLine($"loadscreen offx={host.Runtime.FrameProducer?.LevelInfoOffsetX ?? 0} w={r.PixelSize().Item1}");
            });
            // EXIT/QUIT console command (menu Exit button): Core calls the handler from the world step, the window closes
            // after the frame (flag, checked when the tick is taken).
            bool exitRequested = false;
            UEConsoleCommand.ExitHandler = () => exitRequested = true;
            // The OS clipboard for PlayerPawn.CopyToClipboard / PasteFromClipboard (UWindowEditBox Ctrl+C/X/V, the System
            // Console): Core asks, the window thread calls SDL (its clipboard functions belong to the main thread). A judge
            // window keeps the headless answer (no clipboard), so it never reads or writes the player's clipboard.
            if (!isolated)
            {
                UEGameEngineNatives.ClipboardCopy = text => MainThread.Post(() => SDL_SetClipboardText(text));
                UEGameEngineNatives.ClipboardPaste = () => MainThread.Invoke(() => SDL_HasClipboardText() ? SDL_GetClipboardText() ?? "" : "");
            }
            var sw = Stopwatch.StartNew();
            double last = 0, lastPost = 0, lastRender = 0, acc = 0, core = 0, rend = 0; int frames = 0, ticks = 0; bool tickedSinceDraw = false;
            string pendingShot = null; int shotScan = 0;   // window script `shot`
            string spotRequest = null; int spotScan = 0;                     // F12 / window script `report <png>`: SpotReport at the next drawn frame
            long allFrames = 0, allTicks = 0; double allCore = 0, allRend = 0;
            var autoRate = new AutoLogicRate();   // the pacing block
            bool jobMenu = false;
            FramePacer pacer = null; Shown shown = null; double pacerDrawHz = -1; double gamescopeHz = 0, gamescopeReadAt = double.NegativeInfinity;
            // The tick's frame the window draws from: the frame before the tick (prev) and after it (cur), level times, the
            // tick's dt; taken when the tick is taken (TakeTickResult), Core idle. On the Core thread cur is a detached copy.
            WorldFrame prevFrame = null, curFrame = host.Runtime.LatestFrame, curDraw = curFrame;
            float prevLevelTime = 0f, curLevelTime = host.Runtime.PresentedLevelTime, logicDt = 0f;
            bool smooth = host.Runtime.Config?.SmoothMotion ?? true, uwindow = false;
            int? iniLogicHz = host.Runtime.Config?.LogicHz;   // Core config: read where Core is idle, like smooth
            // The tick job: what the single-thread loop does from the screen size to UEGameEngine.Tick, in that order; on the
            // Core thread it runs there, its inputs decided by the window thread before posting.
            // PlayBudget (a measurement): the map's name as of the last taken tick, the frames after a level change that are its load
            // (the first draws of the new scene), the synchronous presentations seen, the last frame's tick frame and alpha
            string budgetGame = UEGameProfile.Current.Game.ToString().ToLowerInvariant(), budgetMap = Path.GetFileNameWithoutExtension(host.Runtime.LoadedMapPath ?? "?");
            r.Presents.Map = budgetMap; r.Presents.Origin = Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency - sw.Elapsed.TotalSeconds;
            int budgetEntry = 0;   // 1: the next frame is the first of a level's world; 2: the excused frames after it
            int budgetLoadFrames = 6, budgetSyncSeen = budgetSync; WorldFrame budgetCur = null; float budgetAlpha = -1f; double budgetFront = 0;
            WorldFrame jobBefore = null; float jobBeforeLevelTime = 0f, jobDt = 0f; int tickIndex = 0; long jobStart = 0, jobEnd = 0;
            void TickJob(float dt, int pxw, int pxh, int menuRegion, int k)
            {
                long traceT0 = Stopwatch.GetTimestamp(), traceA0 = GC.GetAllocatedBytesForCurrentThread(), tracePa = host.Runtime.SavePersistentActorsTicks; int traceL = loadScreens, traceF = fadeFrames, traceP = progressFrames, tracePaN = host.Runtime.SavePersistentActorsCalls;
                UESlow.Clear();
                PlayBudget.CoreBegin();
                var hitch0 = TickCost.Now(host.Runtime);
                string traceFlags = null;
                if (FrameTrace is not null && host.Runtime.ViewportConsole is UEObject tc)
                    traceFlags = $"uw={UEInterpreter.ToBool(tc.GetProp("bUWindowActive"))} vb={UEInterpreter.ToBool(tc.GetProp("bVendorBar"))}";
                if (stress && threaded) Thread.Sleep(20 * (k % 3));
                if (TestLateTick.Period > 0 && k % TestLateTick.Period == 0) Thread.Sleep(TestLateTick.Ms);
                if (Script is not null)
                    foreach (string cmd in Script.ConsoleAt(k))
                        Console.WriteLine($"[Script] tick {k} console '{cmd}' -> '{UEConsoleCommand.Execute(host.Runtime.Config, cmd, null, device)}'");
                if (Script is not null && Script.KillAt(k)) Console.WriteLine($"[Script] tick {k} kill {host.KillPlayerProbe()}");
                if (Script is not null)
                    foreach (string cmd in Script.ExecAt(k)) Console.WriteLine($"[Script] tick {k} exec '{cmd}' -> '{ProbeExec(host, cmd)}'");
                if (Script is not null)
                    foreach (string text in Script.ClicksAt(k))
                        Console.WriteLine($"[Script] tick {k} click '{text}' -> {host.MenuClickProbe(text)}");
                loadShot = Script?.LoadShotAt(k);
                PrepareStep(pxw, pxh, menuRegion);
                input.RunFrame(sink, dt);
                jobBefore = host.Runtime.LatestFrame; jobBeforeLevelTime = host.Runtime.PresentedLevelTime; jobDt = dt;
                host.Tick(1, dt);
                PlayBudget.CoreEnd();
                if (DigestOut is not null) StateDigest.Write(DigestOut, host, k, dt, sink.UWindowActive);
                if (WorldDigest.Path is not null) WorldDigest.Write(host, k);
                if (Script is not null && Script.ProbeAt(k)) Console.WriteLine($"[Script] tick {k} menu: {WindowScript.MenuProbe(host)}");
                jobEnd = Stopwatch.GetTimestamp();
                double hitchMs = 2000.0 * (pacer?.LogicStep ?? 1.0 / 60);
                lastTick = TickCost.Since(hitch0, host.Runtime, k, traceT0, jobEnd, traceA0, hitchMs, FrameTrace is not null);
                if (lastTick.Ms > hitchMs) Hitch("tick", lastTick.Text);
                if (FrameTrace is not null)
                    lock (FrameTrace)
                        FrameTrace.WriteLine(FormattableString.Invariant($"tick {k} ms={(jobEnd - traceT0) * 1000.0 / Stopwatch.Frequency:F2} load={loadScreens - traceL} fade={fadeFrames - traceF} progress={progressFrames - traceP} pa={host.Runtime.SavePersistentActorsCalls - tracePaN}/{(host.Runtime.SavePersistentActorsTicks - tracePa) * 1000.0 / Stopwatch.Frequency:F2} region={menuRegion} w={pxw} {traceFlags} gc={GC.CollectionCount(0)}/{GC.CollectionCount(1)}/{GC.CollectionCount(2)} gcpause={GC.GetTotalPauseDuration().TotalMilliseconds:F2} alloc={GC.GetTotalAllocatedBytes() / 1048576.0:F1} tmb={(GC.GetAllocatedBytesForCurrentThread() - traceA0) / 1048576.0:F1} movers={host.Runtime.Bsp?.Tracker?.BrushesAdded ?? 0} map={Path.GetFileNameWithoutExtension(host.Runtime.LoadedMapPath ?? "")} {lastTick.Text}"));
            }
            // After the tick, Core idle (window thread): the single-thread loop's post-tick steps in their order, then the
            // tick's frame for drawing. true: the loading screen was held (now/last moved past the hold).
            bool TakeTickResult(ref double now)
            {
                long tq0 = Stopwatch.GetTimestamp();
                coreThread?.ThrowIfFailed();
                var scene = Cur;
                long tt0 = Stopwatch.GetTimestamp();
                AfterTick(r);
                long tt1 = Stopwatch.GetTimestamp();
                bool sceneChanged = !ReferenceEquals(scene, Cur);
                if (sceneChanged) hold.SceneChanged(jobBefore);   // activeSceneChanged
                hold.Update(host.Runtime.LatestFrame, payloadPending: false);
                long tt2 = Stopwatch.GetTimestamp();
                audio.Update(sceneChanged);
                long tt3 = Stopwatch.GetTimestamp();
                HitchAfterTickMs += (tt1 - tt0) * 1000.0 / Stopwatch.Frequency; HitchHoldMs += (tt2 - tt1) * 1000.0 / Stopwatch.Frequency;
                // Device-queue gaps the player hears as crackle (AudioSystem.Fill zero-fills an underrun, the queue drops
                // audio past MaxLeadSeconds of lead): logged when they change, with the Core tick, so a playthrough log shows them.
                int ur = audio.System.QueueUnderruns, qd = audio.System.QueueDropped;
                if (ur != lastUnderruns || qd != lastDropped)
                {
                    Console.WriteLine($"[audio] device queue: underruns {ur}, dropped {qd} (tick {host.Runtime.LatestFrame?.Tick})");
                    lastUnderruns = ur; lastDropped = qd;
                }
                bool held = false;
                if (sceneChanged || loadShownAt >= 0) { budgetLoadFrames = 6; budgetEntry = sceneChanged ? 1 : 0; budgetMap = Path.GetFileNameWithoutExtension(host.Runtime.LoadedMapPath ?? "?"); r.Presents.Flush(budgetMap); }
                if (loadShownAt >= 0) PlayBudget.LevelLoaded();
                if (sceneChanged || loadShownAt >= 0) { host.Runtime.WarmSave(host.Interp); autoRate.LevelStarted(); }
                if (sceneChanged || loadShownAt >= 0) LoadSettle.Run(Path.GetFileNameWithoutExtension(host.Runtime.LoadedMapPath ?? ""), r.TextureMemory); else LoadSettle.Ticked(budgetMap);
                if (loadShownAt >= 0)
                {
                    while (running && Wall.Elapsed.TotalSeconds - loadShownAt < MinLoadScreenSeconds)
                    {
                        SDL_Event ev;
                        while (SDL_PollEvent(&ev))
                        {
                            DisplayEvent((SDL_EventType)ev.type, r);
                            UpdateLinuxTouch();
                            if (!isolated) HPEngine.Input.TouchControls.Feed(ev);   // a finger lifted during the load is released
                            if (!isolated && !input.PumpLoadHold(ev, sink, audio.Focus)) running = false;
                        }
                        host.Runtime.PresentLoadMapScreenNow(loadScreen);
                        SDL_Delay(16);
                    }
                    loadShownAt = -1; loadScreen = null; loadHud = null;
                    now = sw.Elapsed.TotalSeconds;   // `last` stays: the next tick's dt carries load + hold, as the original's carries its load (ULevel::Tick clamps it to 0.1)
                    held = true;
                }
                if (exitRequested) { Console.WriteLine("[Exit] Closing by request"); running = false; }
                if (!follow) fly.Move(keys, jobDt);
                prevFrame = sceneChanged ? null : jobBefore; prevLevelTime = jobBeforeLevelTime; logicDt = jobDt;
                curFrame = host.Runtime.LatestFrame; curLevelTime = host.Runtime.PresentedLevelTime;
                Interp.ViewCuts.Pair(prevFrame, curFrame);
                long tt4 = Stopwatch.GetTimestamp();
                smooth = host.Runtime.Config?.SmoothMotion ?? true; iniLogicHz = host.Runtime.Config?.LogicHz; uwindow = sink.UWindowActive;
                long tt5 = Stopwatch.GetTimestamp();
                double F(long a, long b) => (b - a) * 1000.0 / Stopwatch.Frequency;
                if (F(tq0, tt5) > 10) Console.WriteLine(FormattableString.Invariant($"[TakeSlow] t={Wall.Elapsed.TotalSeconds:F2}s total={F(tq0, tt5):F1} throw={F(tq0, tt0):F1} aftertick={F(tt0, tt1):F1} hold={F(tt1, tt2):F1} audio={F(tt2, tt3):F1} rest={F(tt3, tt4):F1} config={F(tt4, tt5):F1}"));
                return held;
            }
            // Core thread: the pair the window interpolates switches when the next tick is posted (the frames drawn while it
            // runs show the taken tick), and the tick's Core reads are taken now, Core idle (TakeTick at the tick pose).
            bool firstFrame = false, jobPending = false;
            // The posted tick's grid time, when the window first saw it finished (NaN: not yet), and the last hand-off's two steps.
            double jobGrid = double.NaN, readyAt = double.NaN, budgetTake = 0, budgetSwitch = 0;
            long hitchLastPresent = 0; int hitchTex = r.TextureCount; TimeSpan hitchLastPause = GC.GetTotalPauseDuration(); double hitchTakeMs = 0, hitchServiceMs = 0, hitchPrevAcq = 0;
            // Run log only: every 10 s what the [Hitch] threshold (two draw periods) leaves out — frames late by half a period or
            // more, acquires held half a period or more (the swapchain queue is full), the part of them waiting for the GPU,
            // frames repeating a shown tick (not interpolating), Core ticks over one logic step, ticks posted over 2 ms off it,
            // frame intervals with a collector pause (issue #21: a 17-23 ms tick at 60 Hz had no line saying what it held).
            // and rule 2's (DECISIONS 2026-12-23): frames that waited for a tick (0 while interpolating), underruns (a frame whose
            // tick was not there in time: it holds the newest state) with the longest, the animation error (mean, max) and the delay.
            int psFrames = 0, psTicks = 0, psLate = 0, psHeld = 0, psFence = 0, psSlow = 0, psOff = 0, psGc = 0, psWaited = 0, psUnder = 0, psAnimN = 0; double psFenceMax = 0, psTickMax = 0, psGcMax = 0, psUnderMax = 0, psAnimSum = 0, psAnimMax = 0, psFrom = sw.Elapsed.TotalSeconds;
            double lastShownGame = double.NaN, lastShownAt = 0;
            var vsyncModel = VsyncModel.TestHz > 0 ? new VsyncModel(VsyncModel.TestHz) { Miss = VsyncModel.TestMiss } : null; int vmEmpty = 0, vmHeld = 0;
            void PaceSummary(double at)
            {
                if (vsyncModel is not null && psFrames > 0)
                {
                    Console.WriteLine(FormattableString.Invariant($"[PaceModel] {at - psFrom:F1} s: refreshes without a new frame {vsyncModel.Empty - vmEmpty}, held presents {vsyncModel.Held - vmHeld} (HPENGINE_TEST_VSYNC={VsyncModel.TestHz})"));
                    vmEmpty = vsyncModel.Empty; vmHeld = vsyncModel.Held;
                }
                if (psFrames > 0) Console.WriteLine(FormattableString.Invariant($"[Pace] {at - psFrom:F1} s: frames {psFrames}, ticks {psTicks}; late frames {psLate}, held acquires {psHeld} (GPU {psFence}, max {psFenceMax:F1} ms), slow ticks {psSlow} (max {psTickMax:F1} ms), uneven ticks {psOff}, GC pauses {psGc} (max {psGcMax:F1} ms); frames that waited for a tick {psWaited}, underruns {psUnder} (max {psUnderMax:F1} ms late), animation error mean {(psAnimN > 0 ? psAnimSum / psAnimN : 0):F3} ms max {psAnimMax:F2} ms, delay {(pacer.Interpolates && threaded ? shown.Delay.Value * 1000 : 0):F1} ms; map {budgetMap}"));
                psFrames = psTicks = psLate = psHeld = psFence = psSlow = psOff = psGc = psWaited = psUnder = psAnimN = 0; psFenceMax = psTickMax = psGcMax = psUnderMax = psAnimSum = psAnimMax = 0; psFrom = at;
            }
            // The previous frame is Core's too (jobBefore = LatestFrame before the tick): its actor list is one of the three
            // Core rotates, which a tick that builds two frames (save progress, LoadMap fade) overwrites while it is drawn.
            var detached = new[] { new List<ActorSnapshot>(), new List<ActorSnapshot>() }; int detachedNext = 0;
            var detachedPrev = new[] { new List<ActorSnapshot>(), new List<ActorSnapshot>() };
            // The previous frame is as a rule the frame the last switch copied as its current one (the same WorldFrame, its
            // copy in the other `detached` buffer, which this switch leaves alone): that copy is used, not made again.
            WorldFrame detachedFrom = null;
            void SwitchPair()
            {
                WorldFrame lastDraw = curDraw; bool again = prevFrame is not null && ReferenceEquals(prevFrame, detachedFrom);
                detachedFrom = curFrame;
                curDraw = Interp.Detach(curFrame, detached[detachedNext ^= 1]);
                prevFrame = again ? lastDraw : Interp.Detach(prevFrame, detachedPrev[detachedNext]);
                TakeTick(r, curDraw, 1f);
                firstFrame = true;
                presentedDuringJob = false;
            }
            if (threaded) SwitchPair();
            host.Runtime.WarmSave(host.Interp);
            LoadSettle.Run(Path.GetFileNameWithoutExtension(host.Runtime.LoadedMapPath ?? ""), r.TextureMemory);   // the level the program starts in
            Script?.Push(0);
            bool displayLogged = false;
            bool activationAsked = false;   // macOS: the activation request, on the first loop pass (events already pumped)
            bool focusEverGained = false;   // macOS: until the window first has input focus, a launcher holding activation is asked again
            double activationAskedAt = 0;
            while (running)
            {
                // PACING (NOT ORIGINAL, FramePacing.cs). Logic: Core tick 60 times per second (--fps overrides);
                // drawing at the monitor rate (FramePacer.DrawHz). The original has NO limit: HP.exe MainLoop (0x10914a60)
                // sleeps only when GetMaxTickRate > 0, and in single player it is 0 (UGameEngine::GetMaxTickRate 0x103a06d0).
                // The limit fixes the original's problems on fast hardware: (1) Core, like ULevel::Tick, clamps the delta
                // from below to 0.005 s, so above 200 ticks/s the game would outrun the clock; (2) float data clocks: Tut1
                // torches have Age ≈ 199836 s, an increment dt < 1/128 is lost, so above 128 ticks/s the flame freezes.
                // Rendering runs at monitor rate: between ticks an interpolation of the previous and current tick is shown
                // (one tick of latency; on the Core thread two: the tick being computed is not shown yet). Input is delivered
                // right before the tick, as in the original (MessagePump -> UpdateWorld).
                // Logic is ALWAYS 60 Hz: the game is the same on any monitor and OS; about 45 places in
                // the bytecode count a step per tick (cameras, aiming, levitation, frogs) and behaved differently at 120.
                // Frames beyond 60 are drawn by interpolation (always on; [HPEngine] SmoothMotion=False in the ini turns it off).
                // [HPEngine] LogicHz 30/60 fixes the rate; unset: automatic (author 2026-12-12, NOT ORIGINAL — the original ticked with
                // the machine's frame time): a machine whose Core tick does not fit 1/60 s (the Steam Deck: ~21 ms on a real save,
                // so 60 Hz logic ran at ~40-47 ticks/s and juddered) ticks at 30 Hz; it goes back to 60 below 12 ms (8 ms until
                // 2026-12-22: HP2 on the Deck stayed at 30 for a whole session on ticks of 11-13 ms at most).
                // The rule is AutoLogicRate's. Window scripts stay fixed.
                if (autoRate.Judge() is { } mean)
                    Console.WriteLine(FormattableString.Invariant($"[Pace] auto: Core tick {mean:F1} ms over {AutoLogicRate.Window} ticks -> logic {autoRate.Hz} Hz"));
                double logicHz = FpsFromArgs ? TargetFps : iniLogicHz ?? (Script is not null ? 60 : autoRate.Hz);
                // The draw rate: --draw-hz; else under gamescope Steam's published limit/refresh (GamescopeRate, read once a
                // second: the Xwayland mode says 90 whatever the limit); else the swapchain's measured present rate once known
                // (PresentClock: a mode faster than what is presented); else the mode's refresh.
                if (GamescopeRate.Active && sw.Elapsed.TotalSeconds - gamescopeReadAt >= 1.0)
                {
                    bool first = double.IsNegativeInfinity(gamescopeReadAt);
                    gamescopeReadAt = sw.Elapsed.TotalSeconds;
                    var (gsLimit, gsRefresh) = GamescopeRate.Read();
                    double hz = GamescopeRate.Hz(gsLimit, gsRefresh);
                    if (first || hz != gamescopeHz) Console.WriteLine($"[Pace] gamescope {GamescopeRate.Server}: GAMESCOPE_LIMITER_FILE {GamescopeRate.LimiterFile()}, GAMESCOPE_FPS_LIMIT {gsLimit}, GAMESCOPE_DISPLAY_REFRESH_RATE_FEEDBACK {gsRefresh} -> {hz} Hz");
                    gamescopeHz = hz;
                }
                double shownHz = DrawHzOverride > 0 ? DrawHzOverride : gamescopeHz > 0 ? gamescopeHz : r.Presents.Hz > 0 ? r.Presents.Hz : DisplayHz(r);
                double drawHz = FramePacer.DrawHz(shownHz, threaded ? smooth : Host.Runtime.Config?.SmoothMotion ?? true);
                if (pacer is null || Math.Abs(1.0 / pacer.LogicStep - logicHz) > 1e-9 || drawHz != pacerDrawHz)
                {
                    pacerDrawHz = drawHz;
                    pacer = new FramePacer(logicHz, drawHz, pacer, everyRate: threaded);
                    if (shown is null) shown = new Shown(pacer.LogicStep); else shown.Rate(pacer.LogicStep);
                    PlayBudget.StepMs = 1000 * pacer.LogicStep; r.Presents.Asked = 1.0 / pacer.RenderStep; r.Presents.RateKnown = gamescopeHz > 0 && !(DrawHzOverride > 0);
                    Console.WriteLine($"[Pace] logic {logicHz:F0} Hz, drawing {1.0 / pacer.RenderStep:F1} Hz{(pacer.Interpolates ? " (interpolation)" : "")}"
                        + $" ({(DrawHzOverride > 0 ? "--draw-hz" : gamescopeHz > 0 ? "gamescope" : r.Presents.Hz > 0 ? "measured present rate" : "display mode")})"
                        + (FramePacer.Slack != FramePacer.DefaultSlack ? FormattableString.Invariant($", HPENGINE_TEST_SLACK={FramePacer.Slack}") : ""));
                    if (!displayLogged) { displayLogged = true; LogDisplay("start", r); WindowsTimer.Log("[Pace]"); SystemLoad.Start(); }
                }
                // While the Core thread runs a tick no tick is due, only a frame (none while Core's presentation holds the
                // window): a tick that is already late is no reason to loop without sleeping.
                bool coreBusy = threaded && coreThread.Busy;
                double sleepAt = sw.Elapsed.TotalSeconds;
                double wait = pacer.SleepUntil(sleepAt, logic: !coreBusy, frame: !(threaded && presentedDuringJob));
                if (jobPending && !coreBusy && pacer.Interpolates) wait = Math.Min(wait, shown.TakeIn(sleepAt));   // the finished tick's state is taken when the shown time reaches it
                if (!threaded) { if (wait > 0) SDL_DelayPrecise(Math.Max(100_000, (ulong)(wait * 1e9) - 500_000)); }
                else
                {
                    if (coreBusy) busyLoops++;
                    // Sleep until the next tick or frame, woken by a request of the Core thread (it waits for the answer) or by
                    // the end of its tick (CoreThread.Run sets Wake; the 0.1 s bound is not relied on). A late tick still
                    // running: the whole wait is that wakeable sleep, rounded up to the millisecond, so the next tick is posted
                    // the moment this one ends; otherwise the last millisecond before a frame is the precise delay. From 2 ms:
                    // WaitOne counts whole milliseconds, and a shorter one returns at once.
                    if (wait > 0 && !MainThread.Pending)
                    {
                        if (coreBusy && pacer.LogicDue(sleepAt)) { lateWaits++; MainThread.Wake.WaitOne((int)Math.Min(Math.Ceiling(wait * 1000), 100)); }
                        else if (wait >= 0.002) MainThread.Wake.WaitOne(TimeSpan.FromSeconds(Math.Min(wait - 0.001, 0.1)));
                        else SDL_DelayPrecise((ulong)(wait * 1e9));
                    }
                    long sv0 = Stopwatch.GetTimestamp();
                    MainThread.Service();
                    hitchServiceMs += (Stopwatch.GetTimestamp() - sv0) * 1000.0 / Stopwatch.Frequency;
                }
                // OS events are taken only while Core is idle: during a tick they wait in the SDL queue, as in the single-thread
                // loop, and go to the next tick. Core's idle state is read ONCE per iteration, for the poll and for the dispatch
                // below: a tick that ended between two reads would be posted without the events queued before it having been
                // polled (they would reach Core one tick late, the mouse motion of two ticks in one).
                bool coreIdle = !threaded || !coreThread.Busy;
                WindowViewport?.Settle();   // a resize the window finishes after Resize returned (macOS fullscreen animation)
                if (coreIdle)
                {
                    UpdateLinuxTouch();
                    SDL_Event e;
                    while (SDL_PollEvent(&e))
                    {
                        if (stress && e.common.timestamp == WindowScript.OsStamp) { stressFed++; input.Feed(e); continue; }
                        DisplayEvent((SDL_EventType)e.type, r);
                        WindowJournal.Event((SDL_EventType)e.type, r.Window);
                        if (isolated) continue;   // judge/bench window: scripted input only
                        if (HPEngine.Input.TouchControls.Feed(e)) continue;   // the touch path's alone (Linux: the compositor's pointer)
                        var type = (SDL_EventType)e.type;
                        if (type == SDL_EventType.SDL_EVENT_WINDOW_FOCUS_GAINED) { Console.WriteLine("[Focus] gained"); focusEverGained = true; }
                        if (!input.OnWindowEvent(e, sink, audio.Focus)) { running = false; break; }
                        // NOT ORIGINAL: F12 (unbound in HP1's and HP2's DefUser.ini) = report this spot (SpotReport); not passed to the game.
                        if (type == SDL_EventType.SDL_EVENT_KEY_DOWN && e.key.scancode == SDL_Scancode.SDL_SCANCODE_F12)
                        {
                            if (!e.key.repeat) spotRequest ??= Path.Combine(RunLogDir ?? Path.GetTempPath(), $"spot_{DateTime.Now:yyyyMMdd_HHmmss}.png");
                            continue;
                        }
                        if (type == SDL_EventType.SDL_EVENT_KEY_UP && e.key.scancode == SDL_Scancode.SDL_SCANCODE_F12) continue;
                        if (debugCam && type == SDL_EventType.SDL_EVENT_KEY_DOWN && e.key.key == SDL_Keycode.SDLK_F)
                        {
                            follow = !follow;
                            if (!follow) fly = Camera.From(host.Runtime.LatestFrame.Camera);
                            continue;
                        }
                        if (debugCam && !follow)
                        {
                            if (type == SDL_EventType.SDL_EVENT_KEY_DOWN) keys.Add(e.key.key);
                            else if (type == SDL_EventType.SDL_EVENT_KEY_UP) keys.Remove(e.key.key);
                            else if (type == SDL_EventType.SDL_EVENT_MOUSE_MOTION)
                            { fly.Yaw += e.motion.xrel * 0.15f; fly.Pitch = Math.Clamp(fly.Pitch - e.motion.yrel * 0.15f, -89f, 89f); fly.HasAxes = false; }
                            continue;   // in free-camera mode the game receives no input
                        }
                        input.Feed(e);
                    }
                }
                if (!activationAsked && !isolated && OperatingSystem.IsMacOS()) { activationAsked = true; activationAskedAt = sw.Elapsed.TotalSeconds; HPEngine.Input.SdlMouseCapture.MacActivate(r.Window); }
                // macOS: activation can go back to the launcher before the window ever had focus (focus log 2026-12-18, HP2:
                // game 0.3 s, launcher 11.9 s, the game only after a click at 13.5 s); the launcher keeps yielding while it is
                // active, so the game asks again, at most twice a second, only while the frontmost app is its parent (the
                // launcher), never taking activation from another app the player switched to. The same while this app is
                // already the frontmost one and its window still has no input focus (run log 2026-12-25: 10 s so): the
                // activation came after the first request's raise, and a raise of the frontmost app's own window takes
                // nothing from anybody.
                else if (activationAsked && !focusEverGained && !isolated && OperatingSystem.IsMacOS()
                         && sw.Elapsed.TotalSeconds - activationAskedAt >= 0.5
                         && (HPEngine.Input.SdlMouseCapture.MacFrontmostIsParent() || HPEngine.Input.SdlMouseCapture.MacFrontmostIsSelf()))
                { activationAskedAt = sw.Elapsed.TotalSeconds; HPEngine.Input.SdlMouseCapture.MacActivate(r.Window); }
                // Stress: every second tick ends between the poll and the dispatch decision (its requests served meanwhile).
                if (stress && !coreIdle && (tickIndex & 1) == 0)
                {
                    stressForced++;
                    while (coreThread.Busy) { MainThread.Wake.WaitOne(1); MainThread.Service(); }
                }
                double now = sw.Elapsed.TotalSeconds;
                if (QuitAfter > 0 && now >= QuitAfter) running = false;
                bool ticked = false;
                // The finished job's Core time is booked as soon as Core is idle, before the next tick can be posted (which
                // sets jobStart again): a late tick posts its successor in the same iteration it ends.
                if (threaded && coreIdle && jobStart != 0)
                {
                    double ms = (jobEnd - jobStart) * 1000.0 / Stopwatch.Frequency;
                    core += ms; allCore += ms; jobStart = 0;
                    autoRate.Book(ms, jobMenu);
                    psTicks++; psTickMax = Math.Max(psTickMax, ms);
                    if (ms > 1000 * pacer.LogicStep) psSlow++;
                }
                if (!threaded)
                {
                    if (running && pacer.LogicDue(now))
                    {
                        if (Script is not null && tickIndex >= Script.QuitTick) { running = false; break; }
                        // dt is raw, unclamped: HP.exe MainLoop (0x10914a60) passes the clock difference to Engine->Tick as is;
                        // the [0.005, 0.1]·TimeDilation clamp applies only to the level clock (ULevel::Tick 0x103b7062, same in Core).
                        float dt = Script is not null ? WindowScript.Dt : (float)(now - last); last = now;
                        long t0 = Stopwatch.GetTimestamp();
                        var (pxw, pxh) = r.PixelSize();
                        int menuRegion = MenuRegionFor(pxw, pxh);
                        Script?.Inject(input, tickIndex);
                        if (FrameTrace is not null) lock (FrameTrace) FrameTrace.WriteLine(FormattableString.Invariant($"post {tickIndex} t={t0 / (double)Stopwatch.Frequency:F5} dt={dt * 1000.0:F3}"));
                        TickJob(dt, pxw, pxh, menuRegion, tickIndex++);
                        TakeTickResult(ref now);
                        Script?.Push(tickIndex);
                        pacer.LogicDone(now);
                        ticked = true; ticks++; allTicks++;
                        double ms = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
                        core += ms; allCore += ms;
                        autoRate.Book(ms, lastMenuShown);
                    }
                }
                else if (running && coreIdle)
                {
                    // THE HAND-OFF (DECISIONS 2026-12-23 "A frame never waits for a tick"): a finished tick's state is taken
                    // when the shown time reaches the newer of the two states the window holds (Shown.TakeNow), and at the
                    // latest when the next tick is posted - the Core thread
                    // must be idle for it, and the window holds two states. Not interpolating: at the post, with its frame.
                    bool postDue = pacer.LogicDue(now), post = postDue; long budgetPrevEnd = jobEnd;
                    if (jobPending)
                    {
                        if (double.IsNaN(readyAt)) { readyAt = now; shown.Ready(now); }
                        if (postDue || pacer.Interpolates && shown.TakeNow(now, pacer.NextFrameTime(now), pacer.RenderDue(now)))
                        {
                            jobPending = false; readyAt = double.NaN;
                            long tk0 = Stopwatch.GetTimestamp();
                            bool held = TakeTickResult(ref now);
                            long tk1 = Stopwatch.GetTimestamp();
                            hitchTakeMs += (tk1 - tk0) * 1000.0 / Stopwatch.Frequency;
                            if (held) { pacer.LogicDone(now); post = false; }   // the next tick one step after the hold
                            SwitchPair();
                            shown.Took(jobGrid, cut: prevFrame is null);
                            budgetTake = (tk1 - tk0) * 1000.0 / Stopwatch.Frequency; budgetSwitch = (Stopwatch.GetTimestamp() - tk1) * 1000.0 / Stopwatch.Frequency;
                            budgetFront += budgetTake + budgetSwitch;
                        }
                    }
                    if (postDue && Script is not null && tickIndex >= Script.QuitTick) { running = false; post = false; }
                    if (post && running)
                    {
                        if (Math.Abs(now - lastPost - pacer.LogicStep) > 0.002) psOff++;
                        lastPost = now;
                        // A frame per tick ([HPEngine] SmoothMotion=False): the previous tick ended after this post's due time,
                        // so its frame, drawn with this post, waited for it.
                        if (!pacer.Interpolates && jobEnd != 0 && now - Stopwatch.GetElapsedTime(jobEnd).TotalSeconds > pacer.LastTick + pacer.LogicStep) { psWaited++; PlayBudget.Waited(); }
                        // dt on the pacer's grid, not from post to post (DECISIONS 2026-12-22): a post waits behind a frame's draw or a
                        // held acquire (up to 11 ms on a 90 Hz Steam Deck), while the frames show the tick at its grid time, so the
                        // world moved unevenly on the screen. The sum is the wall clock's; a load's or a hold's time still falls
                        // into the next tick's dt.
                        pacer.LogicDone(now);
                        jobGrid = pacer.LastTick;
                        shown.Posted(now, jobGrid);
                        float dt = Script is not null ? WindowScript.Dt : (float)(pacer.LastTick - last); last = pacer.LastTick;
                        var (pxw, pxh) = r.PixelSize();
                        int menuRegion = MenuRegionFor(pxw, pxh);
                        if (!isolated) cursorRaw = RawCursor(r);
                        Script?.Inject(input, tickIndex);
                        if (padActive) padOk = padRead(out padState);   // after the tick's input (the scripted pad is part of it)
                        int k = tickIndex++;
                        long t0 = Stopwatch.GetTimestamp();
                        if (FrameTrace is not null) lock (FrameTrace) FrameTrace.WriteLine(FormattableString.Invariant($"post {k} t={t0 / (double)Stopwatch.Frequency:F5} dt={dt * 1000.0:F3}"));
                        (device as MarshalledViewportDevice)?.Take();   // the device's size and mode this tick reads
                        if (PlayBudget.On)
                        {
                            // the tick's start after its grid time, and how much of that came after the previous tick had ended;
                            // the hand-off's two steps are those of the take before this post (in this pass or an earlier one)
                            double startS = sw.Elapsed.TotalSeconds, prevEndS = startS - (t0 - budgetPrevEnd) / (double)Stopwatch.Frequency;
                            PlayBudget.Posted((startS - pacer.LastTick) * 1000, (startS - Math.Max(prevEndS, pacer.LastTick)) * 1000, budgetTake, budgetSwitch);
                            budgetTake = budgetSwitch = 0;
                        }
                        // Core's frame sets (UEFrameSets, DECISIONS 2026-12-23 rule 1): the window reads the two frames of its pair
                        // and nothing older; Core may build the next frames in any other set.
                        host.Runtime.FrameProducer?.Sets.Hold(prevFrame?.Arrays, curDraw?.Arrays);
                        coreThread.Start(() => TickJob(dt, pxw, pxh, menuRegion, k));
                        Script?.Push(tickIndex);
                        jobPending = true; ticked = true; ticks++; allTicks++;
                        jobStart = t0; jobMenu = lastMenuShown;
                    }
                }
                tickedSinceDraw |= ticked;
                if (threaded && presentedDuringJob) continue;   // Core's synchronous presentation holds the window
                if (!pacer.DrawNow(now, ticked)) continue;
                double budgetLate = pacer.RenderLate(now) * 1000;
                LastRealDt = (float)(now - lastRender); lastRender = now;
                long t1 = Stopwatch.GetTimestamp();
                WorldFrame cur = threaded ? curDraw : curFrame;
                // The frame's time is its point of the frame grid, and it shows the game Shown's delay back (FramePacing.cs).
                double frameAt = pacer.FrameTime(now), shownGame = double.NaN, shownLate = 0;
                float alpha = 1f;
                if (threaded && pacer.Interpolates) { shown.Delay.Step(); alpha = shown.Alpha(frameAt, out shownGame, out shownLate); if (shownLate > Shown.Late) shown.Underrun(shownLate); if (prevFrame is null) alpha = 1f; }
                else if (prevFrame is not null) alpha = pacer.Alpha(now);
                WorldFrame show = Interp.Frame(prevFrame, cur, alpha, logicDt);
                Interp.ViewCuts.Frame(prevFrame, cur, show);
                float levelTime = prevFrame is null ? curLevelTime : Interp.Lerp(prevLevelTime, curLevelTime, alpha);
                if (follow) { followCam = Interp.Follow(followCam, show.Camera); fly = Camera.From(followCam); }
                if (threaded) { FrameDraws(r, show, alpha, levelTime, full: firstFrame, takeTick: false); firstFrame = false; }
                else FrameDraws(r, show, alpha, levelTime, full: tickedSinceDraw);
                tickedSinceDraw = false;
                // Gate: GateBlack without the 3D world, 2D as usual; LoadingScreen/HeldFrame do not occur here: the loading
                // screen is presented synchronously and no frame is held (no swapchain copy).
                r.HideWorld = hold.View == HPEngine.Travel.TravelView.GateBlack;
                if (hold.View is HPEngine.Travel.TravelView.LoadingScreen or HPEngine.Travel.TravelView.HeldFrame)
                    Console.Error.WriteLine($"[Travel] view {hold.View} not supported by the window (screen — synchronous, no frame copy)");
                // HPE_FLICKER (a check aid, FlickerWatch.cs): a hidden run's presented frame read back and compared with its neighbours
                string flashExtra = "";
                string FlashGeo(WorldFrame sf)
                {
                    // the level's BSP (immutable): is each camera in empty space, and the path between the two ticks' cameras
                    if (prevFrame is null || !prevFrame.Camera.Valid || !cur.Camera.Valid || host.Runtime.Bsp is not { } bsp) return "";
                    UEVector ca = prevFrame.Camera.Location, cb = sf.Camera.Location, cc = cur.Camera.Location;
                    return $"geo={(bsp.FastLineCheckClear(ca, ca) ? 'e' : 'S')}{(bsp.FastLineCheckClear(cb, cb) ? 'e' : 'S')}{(bsp.FastLineCheckClear(cc, cc) ? 'e' : 'S')}{(bsp.FastLineCheckClear(cc, ca) ? 'c' : 'X')} ";
                }
                bool flashPair = FlashLog.Images && r.Offscreen && prevFrame is not null && !r.HideWorld && cur.Camera.Valid && prevFrame.Camera.Valid;
                if (flashPair && FlashLog.Alphas.Length > 0)
                {
                    r.RenderToWindow(fly);
                    if (FlashLog.NewPair(prevFrame.Tick, cur.Tick))
                    {
                        float tickLevelTime = curLevelTime;
                        byte[] cpx = FlashLog.TickImage(cur.Tick, () => { FrameDraws(r, cur, 1f, tickLevelTime, full: false, takeTick: false); r.RenderOffscreen(Camera.From(cur.Camera), out byte[] x); return x; });
                        foreach (float sa in FlashLog.Alphas)
                        {
                            WorldFrame sf = Interp.Frame(prevFrame, cur, sa, logicDt);
                            FrameDraws(r, sf, sa, Interp.Lerp(prevLevelTime, curLevelTime, sa), full: false, takeTick: false);
                            r.RenderOffscreen(Camera.From(sf.Camera), out byte[] spx);
                            FlashLog.Frame(tickIndex, prevFrame, cur, sf, sa, 0, FlashGeo(sf) + $"drop={Interp.LastDropped} behind={Interp.SeenFromBehind(sf)} " + FlashLog.Judge(prevFrame.Tick, cur.Tick, sa, spx, cpx, r.Width, r.Height, () => Interp.FacingReport(prevFrame, cur, sf.Camera.Location) + " | " + Cur.Actors.FlashReport(sa) + " | " + Movers.FlashReport(sa)));
                        }
                    }
                }
                else if (flashPair && alpha < 1f)
                {
                    r.RenderOffscreen(fly, out byte[] bpx);
                    float tickLevelTime = curLevelTime;
                    byte[] cpx = FlashLog.TickImage(cur.Tick, () => { FrameDraws(r, cur, 1f, tickLevelTime, full: false, takeTick: false); r.RenderOffscreen(follow ? Camera.From(cur.Camera) : fly, out byte[] x); return x; });
                    flashExtra = FlashLog.Judge(prevFrame.Tick, cur.Tick, alpha, bpx, cpx, r.Width, r.Height, () => Interp.FacingReport(prevFrame, cur, show.Camera.Location) + " | " + Cur.Actors.FlashReport(alpha) + " | " + Movers.FlashReport(alpha));
                }
                else if (FlickerWatch.On && r.Offscreen && FlickerWatch.Wants(tickIndex / 60.0))
                {
                    r.RenderOffscreen(fly, out byte[] fpx);
                    FlickerWatch.Frame(fpx, r.Width, r.Height, tickIndex / 60.0, FormattableString.Invariant($"tick{tickIndex}a{alpha:F3}"), k => { var (jx, jy, jz) = FlickerWatch.Offset(k); Camera jc = fly; jc.X += jx; jc.Y += jy; jc.Z += jz; r.RenderOffscreen(jc, out byte[] again); return again; });
                }
                else r.RenderToWindow(fly);
                if (FlashLog.On && FlashLog.Alphas.Length == 0) FlashLog.Frame(tickIndex, prevFrame, cur, show, alpha, shownLate * 1000, FlashGeo(show) + flashExtra);
                double shownAt = frameAt;   // the display time the frame is judged against: the model's refresh, else its grid time
                if (vsyncModel is not null && r.Offscreen)
                {
                    double v0 = sw.Elapsed.TotalSeconds, vw = vsyncModel.Present(v0);
                    if (vw > 0) SDL_DelayPrecise((ulong)(vw * 1e9));
                    r.Presents.Logging = true; r.Presents.Acquired(v0, v0 + vw);
                    shownAt = vsyncModel.LastShown;
                }
                TracePresent(r.HideWorld ? 'g' : 'w', t1, r.Offscreen ? -1 : r.Presents.LastWait, prevFrame is null ? -1f : alpha);   // g: the travel gate (black, no world); draw: this frame's build + render; walloc: MB the window thread allocated so far
                {
                    // Hitch record: a presented frame more than two draw periods after the previous one (window side: this
                    // frame's draw, acquire wait, new textures; Core side: the last finished tick, which may still be running).
                    long hp = Stopwatch.GetTimestamp();
                    double gapMs = hitchLastPresent == 0 ? 0 : (hp - hitchLastPresent) * 1000.0 / Stopwatch.Frequency;
                    TimeSpan hitchPause = GC.GetTotalPauseDuration();
                    if (gapMs > 2000.0 * pacer.RenderStep)
                        Hitch("frame", FormattableString.Invariant($"gap={gapMs:F1} gcpause={(hitchPause - hitchLastPause).TotalMilliseconds:F1} take={hitchTakeMs:F1} aftertick={HitchAfterTickMs:F1} hold={HitchHoldMs:F1} tiles={HitchTiles} service={hitchServiceMs:F1} draw={(hp - t1) * 1000.0 / Stopwatch.Frequency:F1} acq={(r.Offscreen ? 0 : r.Presents.LastWait * 1000.0):F1} fence={r.Presents.LastFence * 1000.0:F1} prevacq={hitchPrevAcq:F1} newtex={r.TextureCount - hitchTex}{UESlow.Peek()} coreBusy={(threaded && coreThread.Busy ? 1 : 0)}{WindowJournal.State(r.Window)} lasttick: {(lastTick.Text.Length > 0 ? lastTick.Text : FormattableString.Invariant($"ms={lastTick.Ms:F1}"))}"));
                    double fenceMs = r.Presents.LastFence * 1000, half = 500 * pacer.RenderStep;
                    hitchPrevAcq = r.Offscreen && vsyncModel is null ? 0 : r.Presents.LastWait * 1000;
                    psFrames++; psFenceMax = Math.Max(psFenceMax, fenceMs);
                    if (hitchPause > hitchLastPause) { psGc++; psGcMax = Math.Max(psGcMax, (hitchPause - hitchLastPause).TotalMilliseconds); }
                    if (gapMs > 3 * half) psLate++;
                    if (hitchPrevAcq >= half) psHeld++;
                    if (fenceMs >= half) psFence++;
                    // Rule 2's counters. Underrun: the frame's game time is past the newest state (its tick was not there in
                    // time; the frame holds that state). Animation error: the step of the shown game time against the step of
                    // the display time between two consecutive frames of one scene (0: the picture moved as the display did).
                    bool paced = threaded && pacer.Interpolates && prevFrame is not null && !r.HideWorld;
                    double underMs = paced && shownLate > Shown.Late ? shownLate * 1000 : 0, animErrMs = -1;
                    if (paced && !double.IsNaN(lastShownGame)) animErrMs = Math.Abs((shownGame - lastShownGame) - (shownAt - lastShownAt)) * 1000;
                    lastShownGame = paced ? shownGame : double.NaN; lastShownAt = shownAt;
                    if (underMs > 0) { psUnder++; psUnderMax = Math.Max(psUnderMax, underMs); }
                    if (animErrMs >= 0) { psAnimN++; psAnimSum += animErrMs; psAnimMax = Math.Max(psAnimMax, animErrMs); }
                    if (now - psFrom >= 10) PaceSummary(now);
                    if (PlayBudget.On)
                    {
                        if (pacer.Interpolates && prevFrame is not null && alpha >= 1f && budgetAlpha >= 1f && ReferenceEquals(cur, budgetCur)) PlayBudget.Stale();
                        budgetCur = cur; budgetAlpha = prevFrame is null ? -1f : alpha;
                        bool bl = r.HideWorld || budgetSync != budgetSyncSeen || budgetLoadFrames > 0;
                        int entry = r.HideWorld || budgetSync != budgetSyncSeen || budgetLoadFrames == 0 ? 0 : budgetEntry;
                        if (entry == 1) budgetEntry = 2;
                        budgetSyncSeen = budgetSync; if (budgetLoadFrames > 0) budgetLoadFrames--;
                        PlayBudget.Shown(underMs, animErrMs, shown.Delay.Value * 1000);
                        PlayBudget.Presented(budgetGame, budgetMap, tickIndex, 1000 * pacer.RenderStep, bl, hitchPrevAcq, drawMs: (hp - t1) * 1000.0 / Stopwatch.Frequency, frontMs: budgetFront + hitchServiceMs, lateMs: budgetLate, entry: entry, gpuMs: r.Offscreen ? r.LastGpuWait * 1000 : -1); budgetFront = 0;
                    }
                    UESlow.Clear();   // the window thread's list: the next frame's new textures
                    hitchLastPresent = hp; hitchTex = r.TextureCount; hitchLastPause = hitchPause; hitchTakeMs = hitchServiceMs = HitchAfterTickMs = HitchHoldMs = 0; HitchTiles = 0;
                }
                if (Script is not null && pendingShot is null) for (int st = shotScan; st < tickIndex; st++) { shotScan = st + 1; if (Script.ShotAt(st) is string sp) { pendingShot = sp; break; } }
                if (Script is not null && spotRequest is null) for (int st = spotScan; st < tickIndex; st++) { spotScan = st + 1; if (Script.ReportAt(st) is string rp) { spotRequest = rp; break; } }
                if (spotRequest is not null && !(threaded && coreThread.Busy))
                {
                    // Core idle: the live movers are only read (tracker pose); everything else is the published frame. The text
                    // block goes to the log FIRST; the image is optional (TryCapture: no target -> no image) and never throws.
                    try
                    {
                        WorldFrame sf = cur;
                        var (spw, sph) = r.PixelSize();
                        string block = SpotReport.Build(sf, fly, $"{sf.Camera.Location} rot {sf.Camera.Rotation.Pitch},{sf.Camera.Rotation.Yaw},{sf.Camera.Rotation.Roll} fov {sf.Camera.FovAngle}", sf.Camera.ViewActorId, spw, sph, r.EnhancedVisuals,
                            Path.GetFileNameWithoutExtension(host.Runtime.LoadedMapPath ?? "?"), tickIndex, levelTime, Movers, _dyn,
                            id => host.Runtime.Actors.FirstOrDefault(a => a is not null && a.ObjectId == id));
                        Console.WriteLine(block);
                        Console.Out.Flush();
                        if (r.TryCapture(fly, out byte[] spotPx, out int cw, out int ch)) { Png.WriteOpaque(spotRequest, cw, ch, spotPx); Console.WriteLine($"[Spot] screenshot {spotRequest} ({cw}x{ch})"); }
                        else Console.WriteLine("[Spot] screenshot skipped: no capture target (window minimised / zero size / creation failed)");
                    }
                    catch (Exception ex) { Console.WriteLine($"[Spot] report failed: {ex.GetType().Name}: {ex.Message}"); }
                    spotRequest = null;
                }
                if (pendingShot is not null && !(threaded && coreThread.Busy))
                {
                    if (r.TryCapture(fly, out byte[] spx, out int sw2, out int sh2)) Png.WriteOpaque(pendingShot, sw2, sh2, spx);
                    Console.WriteLine($"[Script] shot -> {pendingShot} tick {tickIndex}");
                    pendingShot = null;
                }
                r.HideWorld = false;
                bool queueFull = (!r.Offscreen || vsyncModel is not null) && r.Presents.TakeFull();
                pacer.RenderDone(now, queueFull);
                if (queueFull && threaded && pacer.Interpolates) shown.Skipped(pacer.RenderStep);
                double rms = (Stopwatch.GetTimestamp() - t1) * 1000.0 / Stopwatch.Frequency;
                rend += rms; allRend += rms;
                frames++; allFrames++; acc += LastRealDt;
                if (acc >= 1.0)
                {
                    string title = FramePacer.PerfTitle(PerfTitle, frames / acc, ticks / acc, core / Math.Max(1, ticks), rend / frames,
                        $"{(follow ? "" : " (free camera, F)")}{((threaded ? uwindow : sink.UWindowActive) ? " [menu]" : "")}");
                    if (title is not null) SDL_SetWindowTitle(r.Window, title);
                    if (title is not null && QuitAfter > 0) Console.WriteLine("[Perf] " + title);   // bench: the per-second line in the log
                    acc = 0; frames = 0; ticks = 0; core = rend = 0;
                }
            }
            if (threaded)
            {
                // A tick still running finishes before the process leaves (its requests are served meanwhile).
                while (coreThread.Busy) { MainThread.Wake.WaitOne(5); MainThread.Service(); }
                if (jobPending) coreThread.ThrowIfFailed();
            }
            PaceSummary(sw.Elapsed.TotalSeconds);
            Interp.ViewCuts.Summary();
            FlashLog.Summary(); FlashLog.Close();
            if (displayLogged) LogDisplay("end", r);
            host.PreExit();   // Core idle: appPreExit's game part
            DigestOut?.Flush();
            FrameTrace?.Flush();
            double secs = sw.Elapsed.TotalSeconds;
            if (PerfTitle || QuitAfter > 0 || Script is not null)
                Console.WriteLine(FormattableString.Invariant($"[Perf] {(threaded ? "core thread" : "single thread")}: {allFrames} frames, {allTicks} ticks in {secs:F1} s — {allFrames / secs:F1} fps, {allTicks / secs:F1} ticks/s, Core tick {allCore / Math.Max(1, allTicks):F2} ms, frame {allRend / Math.Max(1, allFrames):F2} ms; Core presented {fadeFrames} fade frames, {loadScreens} loading screens; {MainThread.Served} Core-thread requests served"));
            r.Presents.Flush();
            PlayBudget.Close(UEGameProfile.Current.Game.ToString().ToLowerInvariant());
            if (hitchCount > 0) Console.WriteLine($"[Hitch] {hitchCount} hitch records this session{(hitchCount > 200 ? " (the first 200 logged)" : "")}");
            // audit/lifecycle_check.sh: the port caches' verify switches (each recomputes a cached answer and compares) — how many
            // answers were checked, so a run whose caches were never consulted gives no verdict. Read-only counters.
            if (SceneDigest)
                Console.WriteLine($"[lifecycle] cache verify: mlc reused {UELevelRuntime.MlcReused} verified {UELevelRuntime.MlcReuseVerified}; "
                    + $"collision dense verified {UELevelRuntime.CollDenseVerified}; {FrameCacheVerify.Report().Replace('\n', '|')}");
            if (audio is not null && (PerfTitle || QuitAfter > 0 || Script is not null))
                lock (audio.System.Gate)
                    Console.WriteLine($"[Audio] device {(audio.Open ? "open" : "none")}; mixed {audio.System.MixedFrames} frames, sounding {audio.System.SoundingFrames}; "
                        + $"Galaxy voices started {audio.System.Channels.Created}; AL calls {audio.System.AL?.Executed ?? 0}, plays {audio.System.AL?.Plays ?? 0}");
            // Judge counters: iterations of the window loop begun while Core ran a tick (a loop that does not sleep makes
            // millions), late-tick waits taken, and the stress session's own branches.
            if (threaded && Script is not null)
                Console.WriteLine($"[CoreThread] window loop: {busyLoops} iterations while Core ran a tick, {lateWaits} waits on a late tick; {allFrames} frames, {allTicks} ticks, {MainThread.Served} requests"
                    + (stress ? $"; stress: {Script.Pushed} OS events pushed, {stressFed} polled, {stressForced} tick ends forced between poll and dispatch" : ""));
            if (threaded && host.Runtime.FrameProducer?.Sets is { } fs)
                Console.WriteLine($"[FrameSets] {fs.Made} sets made, {fs.Begun} frames built from a set" + (UEFrameSets.Digests ? $", content digest {fs.Digest:x16}" : "") + (UEFrameSets.Verify ? $"; HP1_POOL_VERIFY: {fs.Checked} sets checked unchanged while held, poisoned and retired, no late reader" : ""));
            if (HP1.Core.UECoreOwner.Enabled)
                Console.WriteLine($"[CoreThread] owner check: {HP1.Core.UECoreOwner.Checks} frontend-thread reads judged, {HP1.Core.UECoreOwner.Violations} violations"
                    + string.Concat(HP1.Core.UECoreOwner.Sites.Select(kv => $"; {kv.Key} x{kv.Value}")));
            return 0;
        }
    }

    public partial struct Camera
    {
        public void Move(HashSet<SDL_Keycode> keys, float dt)
        {
            float s = 600f * dt * (keys.Contains(SDL_Keycode.SDLK_LSHIFT) ? 3f : 1f);
            Axes(out var fx, out var fy, out var fz, out var rx, out var ry, out var rz, out _, out _, out _);
            float f = (keys.Contains(SDL_Keycode.SDLK_W) ? 1 : 0) - (keys.Contains(SDL_Keycode.SDLK_S) ? 1 : 0);
            float rgt = (keys.Contains(SDL_Keycode.SDLK_D) ? 1 : 0) - (keys.Contains(SDL_Keycode.SDLK_A) ? 1 : 0);
            X += (fx * f + rx * rgt) * s; Y += (fy * f + ry * rgt) * s; Z += (fz * f + rz * rgt) * s;
        }
    }

    static class ParchmentProbe
    {
        // Loading-screen brightness against the menu path: the capture inside the
        // first parchment tile (HPLevelInfoBackground1, no text over it) over the same texels drawn as the menu draws a
        // picture (RenderUWindow colour 255: texel x 1, then the device gamma ramp). 1.000 = menu brightness.
        public static string Measure(UETextureSource src, IReadOnlyList<HPEngine.Hud.HudQuad> quads, byte[] px, int width, float gamma)
        {
            foreach (HPEngine.Hud.HudQuad q in quads)
            {
                if (q.Texture == null || !q.Texture.EndsWith("HPLevelInfoBackground1", StringComparison.OrdinalIgnoreCase)) continue;
                var d = src.Get(q.Texture);
                var (tw, th, rgba) = Renderer.ExpandP8(d, Renderer.TexDraw.Masked)[0];
                double cap = 0, menu = 0;
                for (int y = (int)q.Y0 + 2; y < (int)q.Y1 - 2; y++)
                    for (int x = (int)q.X0 + 2; x < (int)q.X1 - 2; x++)
                    {
                        float u = q.U0 + (x + 0.5f - q.X0) / (q.X1 - q.X0) * (q.U1 - q.U0);
                        float v = q.V0 + (y + 0.5f - q.Y0) / (q.Y1 - q.Y0) * (q.V1 - q.V0);
                        int t = (Math.Clamp((int)(v * th), 0, th - 1) * tw + Math.Clamp((int)(u * tw), 0, tw - 1)) * 4;
                        int o = (y * width + x) * 4;
                        for (int c = 0; c < 3; c++)
                        {
                            cap += px[o + c];
                            menu += 255.0 * Math.Pow(rgba[t + c] * (rgba[t + 3] / 255.0) / 255.0, gamma);
                        }
                    }
                return $"parchment brightness capture/menu = {cap / menu:F3} (tile colour {q.R:F3}, gamma {gamma:F3})";
            }
            return "parchment brightness: no HPLevelInfoBackground1 tile";
        }
    }

    static class Png
    {
        // A screenshot as the screen shows it: the swapchain ignores alpha, so a texel of alpha 0 drawn opaque (palette
        // index 0 of an unmasked HUD tile) is black on screen; a viewer would show it as transparent/white.
        public static void WriteOpaque(string path, int w, int h, byte[] rgba)
        {
            for (int i = 3; i < rgba.Length; i += 4) rgba[i] = 255;
            Write(path, w, h, rgba);
        }
        public static void Write(string path, int w, int h, byte[] rgba)
        {
            using var fs = File.Create(path);
            fs.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
            var hdr = new byte[13];
            BE(hdr, 0, w); BE(hdr, 4, h); hdr[8] = 8; hdr[9] = 6;
            Chunk(fs, "IHDR", hdr);
            using var ms = new MemoryStream();
            using (var z = new System.IO.Compression.ZLibStream(ms, System.IO.Compression.CompressionLevel.Fastest, true))
                for (int y = 0; y < h; y++) { z.WriteByte(0); z.Write(rgba, y * w * 4, w * 4); }
            Chunk(fs, "IDAT", ms.ToArray());
            Chunk(fs, "IEND", Array.Empty<byte>());
        }
        static uint[] _t;
        static uint Crc(byte[] d)
        {
            if (_t is null)
            {
                _t = new uint[256];
                for (uint n = 0; n < 256; n++) { uint c = n; for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1; _t[n] = c; }
            }
            uint x = 0xFFFFFFFFu;
            foreach (byte b in d) x = _t[(x ^ b) & 0xFF] ^ (x >> 8);
            return x ^ 0xFFFFFFFFu;
        }
        static void BE(byte[] b, int o, int v) { b[o] = (byte)(v >> 24); b[o + 1] = (byte)(v >> 16); b[o + 2] = (byte)(v >> 8); b[o + 3] = (byte)v; }
        static void Chunk(Stream s, string type, byte[] data)
        {
            var len = new byte[4]; BE(len, 0, data.Length); s.Write(len);
            var td = new byte[4 + data.Length];
            System.Text.Encoding.ASCII.GetBytes(type, 0, 4, td, 0); data.CopyTo(td, 4);
            s.Write(td);
            var crc = new byte[4]; BE(crc, 0, (int)Crc(td)); s.Write(crc);
        }
    }
}
