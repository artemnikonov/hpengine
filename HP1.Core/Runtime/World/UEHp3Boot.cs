// HP3 (D-93) boot: UGameEngine::Init's Entry, then LoadMap of one map and its player, then the engine ticks and the
// viewport frame, for the product (hpengine: the HP3 game on the Core thread) and runtime_poc --hp3-boot (the census, the
// boot and tick journals, the identity hash). One body: the census adds its counters and journal through the hooks here.
// Moved out of runtime_poc/HeadlessHp3Level.cs (BootMap, LoadActors); the order of every load, spawn, event and random
// draw is that body's (stage2_level.md, boot journals against the live original).
// NOT ORIGINAL (a partial port's policy, D-93): a native that is not ported is counted and returns nothing
// (UEHp3PartialNatives); the product logs the first call of each.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HP1.Core;
using HP1.UEScript.Render;
using UELib.Core;

namespace HP1.UEScript
{
    // The HP3 native table of a partial port's run: a native that is not ported is counted (Unported) and returns nothing,
    // so a map boots and ticks past it; in a level tick a latent one stops its state code (UEHp3UnportedLatent, the
    // ticker's seam), and one a script loop calls 2,000,000 times stops the run. OnFirstUnported: the first call of each.
    public sealed class UEHp3PartialNatives : UEHp3Natives
    {
        public readonly Dictionary<string, int> Unported = new(StringComparer.Ordinal);
        public bool Ticking;
        public Action<string, string> OnFirstUnported;   // (function, context)
        public UEHp3PartialNatives(UEHp3Level level, uint rand) : base(level, rand) { }
        public override void OnUnknownNative(int idx, string name, string context)
        {
            // the function the HP3 scripts declare for this index (the table is per game)
            var fn = idx > 0 ? UEClassRegistry.Shared.FindByNativeIndex(idx) : null;
            string key = fn is not null ? $"{(fn.Outer as UClass)?.Name}.{fn.Name}" : name ?? ("idx" + idx);
            int n = Unported[key] = Unported.GetValueOrDefault(key) + 1;
            if (n == 1) OnFirstUnported?.Invoke(key, context);
            HP1.Core.UEGapJournal.Gap("native", key, context);
            // in a level tick a latent native that is not ported cannot "return nothing": its state code would spin
            if (Ticking && fn is not null && fn.FunctionFlags.HasFlag(UELib.Flags.FunctionFlag.Latent)) throw new UEHp3UnportedLatent(key);
            if (Ticking && n > 2_000_000) throw new InvalidOperationException($"unported native {key} called 2,000,000 times: a script loop waits on it");
        }
    }

    public sealed class UEHp3Boot
    {
        public readonly string Root;
        public readonly UEClassRegistry Reg;
        public readonly string Ini, UserIni;   // the run's System ini and user ini (UTF-16 or ANSI)
        public readonly string MapsDir;
        readonly string defaultGame;
        public readonly Dictionary<UClass, int> Unique = new(ReferenceEqualityComparer.Instance);   // UClass::ClassUnique after Entry
        public uint RandAfterEntry;            // the game stream after Entry's boot (each map starts from it)
        readonly List<(TopLoad Load, uint Rand)> entryLoads = new();
        readonly List<(string, string, string)> entryHeld = new();   // what UGameEngine holds of Entry when a map loads
        // The game viewport's window state Core owns (one viewport per run, carried across travels; UEHp3Map.ToggleFullscreen):
        // UWindowsViewport BlitFlags bit 0 (+0x1ac & 1, BLIT_Fullscreen; null: the window's opening request, StartupFullscreen)
        // and SetMouseCapture's Capture (+0x1b4; null: what ResizeViewport gave the opening window, = fullscreen). The frontend
        // executes them (the window's mode and the OS cursor).
        internal bool? BlitFullscreen, MouseCapture;
        internal bool ToggleFullscreenGuard;   // ToggleFullscreen's re-entry guard [HP3 WinDrv 0x11155324]
        // NOT ORIGINAL (DECISIONS 2026-12-12 "HP3 display", HP1/HP2's "fullscreen covers the desktop", hpengine SdlViewport): a
        // fullscreen viewport is the desktop's size (UEHp3ActorNatives.DesktopSize), not the asked mode's, so the frame and the canvas
        // are drawn at the display's resolution (the world Hor+, the GUI in its 4:3 region, UEWideScreen). AskedViewport keeps the
        // mode the client asked (StartupViewport's or SetRes's: what the client saves and the script's ini reads give) while the
        // viewport differs from it (null: the viewport is the asked size); the movie surface is made at it (UEHp3FrameHost.Draw).
        public (int W, int H)? AskedViewport;
        public static (int W, int H) ViewportSizeFor(bool fullscreen, int x, int y)
            => fullscreen && UEHp3ActorNatives.DesktopSize?.Invoke() is (int, int) d && d.Item1 > 0 && d.Item2 > 0 ? d : (x, y);
        UEObject worldInfo;                     // UGameEngine +0x1a8 (GWorldInfo): made once by Init after Entry, kept across maps
        UEObject engine;                        // the UGameEngine (Client +0x2c), made once
        // THE SESSION'S OBJECTS GO ON INTO THE NEW LEVEL. The original has one VM for the process (GNatives, one FFrame code
        // path), so the objects UGameEngine::LoadMap leaves alone - the engine, GWorldInfo (+0x1a8), the Client, its viewport,
        // the InteractionMaster with its console and GUI controller, and what those own (pages, components, styles, native
        // fonts) [HP3 Engine 0x1041c7f0: none of them is touched] - belong to no level. Here each level has its own interpreter
        // and natives, and an object carries the one it was made under (UEObject.Interp; its state frame the stream arrays of
        // the interpreter that ran it last): left as made, each of these objects held the whole level it was made in for the
        // rest of the session (the viewport: the first map; GWorldInfo: Entry; a page: the level it was opened in).
        // So at the hand-over they are given the new level's interpreter, the way UE2EmitterViews.Rehome and UEHp3Assets.Rehome
        // give theirs. Reached from the five roots through the properties; an Actor that is not a root is an actor of the level
        // left (nothing of the new level exists yet) and is neither entered nor changed.
        // No behaviour hangs on the old value: UEObject.Interp is read at construction (LiveDefaults) and by CreateNativeFont
        // (the viewport's: its font-name counter goes over with it, UE2Gui.CarryFontUnique); a frame whose arrays belong to another
        // interpreter takes the running one's at its next token (UEInterpreter.EvalNext).
        void RehomeSession(UEInterpreter interp, UEHp3Map carry)
        {
            if (HP1.Core.UELevelRelease.Hold("session")) return;
            if (carry?.Viewport?.Interp is { } was && !ReferenceEquals(was, interp)) UE2Gui.CarryFontUnique(was, interp);
            var seen = new HashSet<UEObject>(UERefComparer<UEObject>.Instance);
            var work = new Stack<UEObject>();
            void Root(UEObject o) { if (o is not null && seen.Add(o)) work.Push(o); }
            void Reach(object v)
            {
                switch (v)
                {
                    case UEObject u:
                        if (!seen.Add(u)) return;
                        if (u.IsPackage) { if (!ReferenceEquals(u.Interp, interp)) u.Interp = interp; return; }   // a level's package object (an Outer): not entered
                        if (!u.IsStruct && UEInterpreter.ClassIsA(u.Class, "Actor")) return;
                        work.Push(u); return;
                    case UEObject[] a: foreach (UEObject u in a) Reach(u); return;
                    case string: return;
                    case System.Collections.IList l: foreach (object e in l) Reach(e); return;
                }
            }
            Root(worldInfo); Root(engine); Root(carry?.Viewport); Root(carry?.Client); Root(carry?.Master);
            while (work.Count > 0)
            {
                UEObject o = work.Pop();
                if (o.Interp is not null && !ReferenceEquals(o.Interp, interp)) o.Interp = interp;
                if (o.StateFrame is { } sf && !ReferenceEquals(sf.HandlerOwner, interp)) sf.ForgetHandlerOwner();
                foreach (var kv in o.Props) Reach(kv.Value);
            }
        }

        // HPENGINE_TEST_LEVEL_POISON: after LoadMap released the level left, everything the session's objects reach (actors
        // included: they are the new level's now) must be the new level's; an object or a frame of a released level is reported.
        internal void CheckSession(UEHp3Map now)
        {
            var seen = new HashSet<UEObject>(UERefComparer<UEObject>.Instance);
            var work = new Stack<(UEObject O, string Path)>();
            void Reach(object v, string path)
            {
                switch (v)
                {
                    case UEObject u: if (!u.IsPackage && seen.Add(u)) work.Push((u, path)); return;
                    case UEObject[] a: foreach (UEObject u in a) Reach(u, path); return;
                    case string: return;
                    case System.Collections.IList l: foreach (object e in l) Reach(e, path); return;
                }
            }
            Reach(worldInfo, "GWorldInfo"); Reach(engine, "GameEngine"); Reach(now.Viewport, "Viewport"); Reach(now.Client, "Client"); Reach(now.Master, "InteractionMaster");
            foreach (UEObject sub in UE2EmitterViews.Subobjects()) if (seen.Add(sub)) work.Push((sub, "class-default emitter " + sub.OuterPath));
            foreach (UEObject po in UEHp3Assets.Objects()) if (seen.Add(po)) work.Push((po, "package object " + po.OuterPath + "." + po.GetProp("Name")));
            while (work.Count > 0)
            {
                var (o, path) = work.Pop();
                string at = path.Length > 300 ? path[^300..] : path;
                if (o.Interp?.ReleasedLevel is { } gone) HP1.Core.UELevelRelease.Holds($"{at} ({o.Class?.Name}) is an object of the released level {gone}");
                if (o.StateFrame?.HandlerOwner is UEInterpreter { ReleasedLevel: { } goneFrame }) HP1.Core.UELevelRelease.Holds($"{at} ({o.Class?.Name}): its state frame holds the released level {goneFrame}");
                if (o.Holders is not null) foreach (UEObject h in o.Holders) if (h.Interp?.ReleasedLevel is { } goneHolder) HP1.Core.UELevelRelease.Holds($"{at} ({o.Class?.Name}): its holder list keeps {h.Class?.Name} of the released level {goneHolder}");
                foreach (var kv in o.Props) Reach(kv.Value, o.IsStruct ? path : path + "." + kv.Key);
            }
        }

        UEObject NewEngine(UEInterpreter interp)
        {
            var e = new UEObject { Class = Reg.Find("Engine", "GameEngine") ?? throw new InvalidDataException("no Engine.GameEngine class"), Interp = interp };
            e.LoadDefaults();
            return e;
        }
        public readonly UEHp3Assets.StaticMeshes StaticMeshes;

        public static UEClassRegistry LoadSystem(string root)
        {
            UEGameProfile.Current = UEGameProfile.Of(UEEdition.Of(root).Game);
            if (UEGameProfile.Current.Game != UEEdition.Game.HP3) throw new InvalidOperationException($"{root} is {UEGameProfile.Current.Game}, not HP3");
            var reg = UEClassRegistry.Shared = new UEClassRegistry();
            foreach (string f in UEInstallPath.PackageFiles(root, "System")) reg.GetOrLoadPackage(f);   // the script packages of System, by name
            return reg;
        }

        // GConfig GetString of the System ini as the port's readers see the live objects: the session's live value of a held
        // config object (UEHp3Settings.Live: what SET / BRIGHTNESS wrote into the live client or device), else FileKey.
        public static string IniKey(string ini, string section, string key)
            => UEHp3Settings.Live(section, key) ?? FileKey(ini, section, key);

        // The config file's value: the port's saved settings overlay (UEConfig.Global, the same FileStore as HP1/HP2's: what a
        // SaveConfig wrote, D-93 settings) over the run's ini file; null when neither has the key.
        public static string FileKey(string ini, string section, string key)
            => UEConfig.Global is { } g && g.HasOverlay(UEConfig.ScopeSystem, section, key) ? g.Get(UEConfig.ScopeSystem, section, key)
                : RawKey(ini, section, key);

        // The user ini's value: the saved overlay's User scope over the run's user ini file.
        public static string UserKey(string ini, string section, string key)
            => UEConfig.Global is { } g && g.HasOverlay(UEConfig.ScopeUser, section, key) ? g.Get(UEConfig.ScopeUser, section, key)
                : RawKey(ini, section, key);

        // GConfig GetString of one ini file: the key's value, or null when the section has no such key. The answer is kept
        // with the file's lines and dropped with them (IniLines), so a key is scanned once per version of the file.
        static string RawKey(string ini, string section, string key)
        {
            IniText text = IniLines(ini);
            lock (text.Keys)
                if (text.Keys.TryGetValue((section, key), out string known)) return known;
            string value = null;
            bool inside = false;
            foreach (string l0 in text.Lines)
            {
                string l = l0.Trim();
                if (l.StartsWith('[')) inside = l.Equals($"[{section}]", StringComparison.OrdinalIgnoreCase);
                else if (inside && l.StartsWith(key + "=", StringComparison.OrdinalIgnoreCase)) { value = l[(key.Length + 1)..]; break; }
            }
            lock (text.Keys) text.Keys[(section, key)] = value;
            return value;
        }

        // The ini file's lines, read again only when its size or write time changed (the frame reads client keys per draw:
        // the file was read and decoded every frame). The write time and size are checked once per engine frame (author's
        // decision 2026-12-17, DECISIONS.md): every read of a frame answers from the file as it stood at that frame's first
        // read, so a change by the menu or the launcher is seen by the next frame. Before the first engine frame (boot,
        // tools without a tick) every read checks, as before.
        sealed class IniText(string[] lines)
        {
            public readonly string[] Lines = lines;
            public readonly Dictionary<(string, string), string> Keys = new();   // section and key as asked (ordinal)
        }
        static readonly Dictionary<string, (DateTime Time, long Length, IniText Text, int Frame)> iniLines = new(StringComparer.Ordinal);
        static int iniFrame;   // 0: no engine frame yet
        // The start of an engine frame (UEHp3Map.EngineTick): the next read of each ini checks the file again.
        internal static void NewIniFrame() => System.Threading.Interlocked.Increment(ref iniFrame);
        static IniText IniLines(string ini)
        {
            int frame = System.Threading.Volatile.Read(ref iniFrame);
            if (frame != 0)
                lock (iniLines)
                    if (iniLines.TryGetValue(ini, out var seen) && seen.Frame == frame) return seen.Text;
            var fi = new FileInfo(ini);
            if (fi.Exists)
                lock (iniLines)
                    if (iniLines.TryGetValue(ini, out var c) && c.Time == fi.LastWriteTimeUtc && c.Length == fi.Length)
                    {
                        iniLines[ini] = (c.Time, c.Length, c.Text, frame);
                        return c.Text;
                    }
            byte[] raw = File.ReadAllBytes(ini);
            var text = new IniText((raw.Length > 1 && raw[0] == 0xff && raw[1] == 0xfe ? System.Text.Encoding.Unicode.GetString(raw, 2, raw.Length - 2) : System.Text.Encoding.Latin1.GetString(raw)).Split('\n'));
            lock (iniLines) iniLines[ini] = (fi.LastWriteTimeUtc, raw.Length, text, frame);
            return text;
        }

        // appInit (GConfig before the first class default object: UClass::Serialize runs LoadConfig on every class), the
        // script packages, the HP3 native table, and the game's one rand() stream as a -BENCHMARK run has it (the live
        // captures): seeded 0 in appInit, then the 0x200 draws of the procedural-texture byte ring by the first
        // UFractalTexture constructed (Fire.dll ??0UFractalTexture@@QAE@XZ -> FUN_10505d30 [HP3 Fire 0x10505d30], once per
        // process: HGame.u's fractal textures load at startup). ini / userIni: the run's inis (null: System/Default.ini and
        // System/DefUser.ini, the files a first run copies).
        // The port's own HP3 save directory (D-93: never the install's Save): the host's (HPEngine --hp3-savedir, the census's
        // HP3_BOOT_SAVEDIR). Without one the saves go to a scratch directory of this process, removed at its exit: nothing kept.
        public string SaveDir;
        static string scratchSaves;
        internal string SaveDirOrScratch()
        {
            if ((SaveDir ?? Environment.GetEnvironmentVariable("HP3_BOOT_SAVEDIR")) is { } d) return d;
            if (scratchSaves is null)
            {
                string tmp = scratchSaves = Directory.CreateTempSubdirectory("hp3save_").FullName;
                AppDomain.CurrentDomain.ProcessExit += (_, _) => { try { Directory.Delete(tmp, true); } catch (IOException) { } };
            }
            return scratchSaves;
        }

        // A section of the user ini with the saved overlay over it (the run's user ini is the install's DefUser.ini, as the
        // process GConfig's User file: the saved keys win; an explicit user ini of a census run is read as it is).
        internal IEnumerable<KeyValuePair<string, string>> UserSection(string section)
            => userIniGiven ? new UEIniFile(UserIni).Section(section) : UEConfig.Global.Section(UEConfig.ScopeUser, section);
        readonly bool userIniGiven;
        internal bool UserIniGiven => userIniGiven;

        public UEHp3Boot(string root, string ini = null, string userIni = null)
        {
            userIniGiven = userIni is not null;
            Root = root;
            UELevelRuntime.AppInit(UEInstallPath.Dir(Path.Combine(root, "System")));
            Reg = LoadSystem(root);
            UEGameProfile.Current = new UEGameProfile(UEEdition.Game.HP3, new[] { "Core" },
                UEPortScriptOverrides.HP3Table, UELib.UnrealPackage.GameBuild.BuildName.Unset,
                "HP3 boot census", UEHp3Natives.Names);
            MapsDir = UEInstallPath.Dir(Path.Combine(root, "Maps"));
            foreach (string line in File.ReadAllLines(UEInstallPath.File(Path.Combine(root, "System", "Default.ini"))))
                if (line.StartsWith("DefaultGame=", StringComparison.OrdinalIgnoreCase)) defaultGame = line[12..].Trim();
            Ini = ini ?? UEInstallPath.File(Path.Combine(root, "System", "Default.ini"));
            UserIni = userIni ?? UEInstallPath.File(Path.Combine(root, "System", "DefUser.ini"))
                ?? throw new InvalidDataException("no System/DefUser.ini (the user ini's key aliases)");
            var rand = new MsvcRandom(0);
            if (Reg.Find("Fire", "FractalTexture") is not null && !FractalRandom.Shared.Seeded) FractalRandom.Shared.Seed(rand.NextInt15);
            RandAfterEntry = rand.StateForTest;
            StaticMeshes = new UEHp3Assets.StaticMeshes(root, Reg);
        }

        // The fullscreen request OpenWindow makes (above, ViewportFullscreen): [WinDrv.WindowsClient] StartupFullscreen (UBoolProperty
        // Client +0xc4 [HP3 WinDrv UWindowsClient::StaticConstructor]); anything but True / False stops loudly.
        public static bool StartupFullscreen(string ini)
        {
            string v = IniKey(ini, "WinDrv.WindowsClient", "StartupFullscreen");
            return string.Equals(v, "True", StringComparison.OrdinalIgnoreCase) ? true
                : string.Equals(v, "False", StringComparison.OrdinalIgnoreCase) ? false
                : throw new NotSupportedException($"HP3 viewport: [WinDrv.WindowsClient] StartupFullscreen={v ?? "(absent)"} in {ini} is not True/False");
        }

        // The size UGameEngine::Init's OpenWindow(0, 0, -1, -1, -1, -1) gives the viewport (the window owner's: the host opens
        // its window and canvas at it) [HP3 Engine UGameEngine::Init body 0x1041b6f0, the call at 0x1041c211: vtable +0x90 with
        // 0, 0, -1, -1, -1, -1]. OpenWindow passes NewX / NewY = -1 on to TryRenderDevice [HP3 WinDrv 0x11105037..0x11105043:
        // push Fullscreen request, edi = NewY, ebx = NewX], whose body [HP3 WinDrv FUN_11106880] replaces -1 by the client's
        // pair: (request && SetActiveWindow succeeded) || the device's FullscreenOnly (+0xc0) -> FullscreenViewportX / Y
        // (Client +0x74 / +0x78), else WindowedViewportX / Y (+0x6c / +0x70) (UIntProperty offsets: HP3 Engine
        // UClient::StaticConstructor, Engine.dll.c:192715-192741), then SetRes(Viewport, X, Y, FullscreenOnly | request). The
        // same host conditions as ViewportFullscreen (the window activates, FullscreenOnly 0). UClient's constructor sets no
        // default for the four keys (absent: 0, no device mode); the port refuses an absent or non-positive value loudly.
        // ini: the run's System ini (null: the install's System/Default.ini, as the boot reads it).
        // Original: WinDrv.dll ?TryRenderDevice@UWindowsViewport@@UAEXPBGHHH@Z [HP3 WinDrv thunk 0x111010cd, body FUN_11106880]: the NewX/NewY == -1 part
        // store: the port's saved settings (HPEngine: <HP3Data>/HPEngineData, UEConfig.FileStore); appInit binds it here, before
        // the first read, so the saved size and mode (Alt+Enter, the Options pages) open the window.
        public static (bool Fullscreen, int SizeX, int SizeY) StartupViewport(string root, string ini = null, UEConfig.IStore store = null)
        {
            if (store is not null) UELevelRuntime.AppInit(UEInstallPath.Dir(Path.Combine(root, "System")), store);
            ini ??= UEInstallPath.File(Path.Combine(root, "System", "Default.ini")) ?? throw new FileNotFoundException("no System/Default.ini in " + root);
            bool full = StartupFullscreen(ini);
            int Size(string key)
            {
                string v = IniKey(ini, "WinDrv.WindowsClient", key);
                return int.TryParse(v?.Trim(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int n) && n > 0 ? n
                    : throw new NotSupportedException($"HP3 viewport: [WinDrv.WindowsClient] {key}={v ?? "(absent)"} in {ini} is not a positive integer");
            }
            return full ? (true, Size("FullscreenViewportX"), Size("FullscreenViewportY")) : (false, Size("WindowedViewportX"), Size("WindowedViewportY"));
        }

        public string MapPath(string map) => UEInstallPath.File(Path.Combine(MapsDir, map + ".unr")) ?? throw new FileNotFoundException(map);

        // The linker replay of the boot (HP1.Core.UELinkerSim, HP3 branches): every UParticleEmitter object a load creates is
        // PostLoaded on the game stream in the original's order. Observed: the classes that are a ParticleEmitter.
        public static UELinkerSim NewLinker(string root, UEClassRegistry reg)
        {
            var known = new Dictionary<(string, string), bool>();
            return new UELinkerSim(root)
            {
                RecordRefs = true,
                Observed = (pkg, cls) => known.TryGetValue((pkg, cls), out bool v) ? v
                    : known[(pkg, cls)] = reg.Find(pkg, cls) is { } c && UEInterpreter.ClassIsA(c, "ParticleEmitter"),
            };
        }
        // One top-level load: a map (UGameEngine::LoadMap's MyLevel loads) or an object (StaticLoadClass / StaticLoadObject).
        // A class load is ObjectClass "Class"; DynamicLoadObject's of another object names the export's own class.
        public readonly record struct TopLoad(string Map, string Package, string Class, string ObjectClass = "Class")
        {
            public void Run(UELinkerSim sim) { if (Map is not null) sim.LoadMap(Map); else sim.StaticLoadObject(Package, Class, ObjectClass); }
            public static TopLoad OfClass(string path) => path.IndexOf('.') is var d and > 0 ? new TopLoad(null, path[..d], path[(d + 1)..]) : throw new InvalidDataException("class path " + path);
        }
        public static (string, string, string) HeldClass(string path) => (path[..path.IndexOf('.')], path[(path.IndexOf('.') + 1)..], "Class");

        // The level package's exports LoadMap flags RF_EliminateObject before its CollectGarbage [HP3 Engine 0x10420590..0x10420635]:
        // the AActor objects that are not in ULevel::Actors (export index from 1).
        public static Func<int, bool> Eliminated(UEPackageReader reader, HashSet<int> inActors, Func<int, UClass> classOf)
            => i => !inActors.Contains(i) && classOf(reader.Exports[i - 1].ClassIndex) is { } c && UEInterpreter.ClassIsA(c, "Actor");

        // The actors of ULevel::Actors (null where the entry is None, has no script class or is not created in play), each
        // created from its class defaults and its tags, appended to `actors`; shared by the boot and the judges.
        public static (UEPackageReader Reader, UE2Level Level, Dictionary<int, UEObject> Objects, int NoClass, HashSet<int> InActors, Func<int, UClass> ClassOf)
            LoadActors(UEClassRegistry reg, UEPackageReader reader, string map, UEInterpreter interp, bool entry, List<UEObject> actors, UEObject package = null)
        {
            UClass objCls = reg.Find("Core", "Object");
            PackageExport levelExp = reader.Exports.First(e => reader.ClassName(e).Equals("Level", StringComparison.OrdinalIgnoreCase));
            var ld = UETaggedProperties.Export(reader, levelExp, objCls, i => null);
            UE2Level level = UE2LevelReader.Read(new RawReader(reader.Data) { Position = levelExp.Offset + ld.End, Names = reader.NameTable }, reader.Version);

            var objects = new Dictionary<int, UEObject>();
            var inActors = new HashSet<int>(level.Actors);
            var pending = new Queue<int>();
            int noClass = 0;
            UClass ClassOf(int classRef)
            {
                if (classRef == 0) return null;
                string full = reader.ObjectFullPath(classRef) ?? "";
                int dot = full.IndexOf('.');
                return dot > 0 ? reg.Find(full[..dot], full[(dot + 1)..]) : null;
            }
            UEObject Make(int idx)
            {
                if (objects.TryGetValue(idx, out UEObject o)) return o;
                PackageExport e = reader.Exports[idx - 1];
                // ULinkerLoad::CreateExport (not exported: FUN_101312e0 [HP3 Core 0x101312e0]): an export is created only when its ObjectFlags meet the linker's context
                // flags (+0xa4: RF_LoadForClient 0x10000 | RF_LoadForServer 0x20000 in the running game, set in ULinker's
                // constructor); the builder brushes of a map carry neither and are empty slots in play.
                UClass cls = e.Size > 0 && (e.Flags & 0x30000) != 0 ? ClassOf(e.ClassIndex) : null;
                if (cls is null) { objects[idx] = null; return null; }
                o = new UEObject { Class = cls, Interp = interp };
                o.LoadDefaults();
                o.Props.Put("Name", new UEName(e.Name));
                o.OuterPath = map;
                // UObject::Outer as script sees it (`Level.Outer`): the map package for an export of outer 0. Not modelled (Outer
                // stays None): the exports inside a group package (textures) and inside the ULevel object (Matinee actions).
                if (package is not null && e.OuterIndex == 0) o.Props.Put("Outer", package);
                objects[idx] = o;
                pending.Enqueue(idx);
                return o;
            }
            // an object reference: a script-class export of the map is created with its tags; a class import is the class;
            // anything else (meshes, textures, models, native-only objects) is an opaque placeholder
            object Resolve(int idx)
            {
                // LoadMap, any map but Entry [HP3 Engine 0x1041c7f0, before play]: every AActor object of the level package gets
                // RF_EliminateObject, the actors of ULevel::Actors lose it, and CollectGarbage removes the rest; references to
                // them become None (live original: HP3_Adv1Express saves a DefaultPhysicsVolume0 outside Actors that
                // LevelInfo.PhysicsVolume points to; in play the reference is None and a new DefaultPhysicsVolume0 is spawned).
                if (idx > 0 && !entry && !inActors.Contains(idx) && ClassOf(reader.Exports[idx - 1].ClassIndex) is { } rc && UEInterpreter.ClassIsA(rc, "Actor")) return null;
                if (idx == 0) return null;   // None
                if (idx > 0) return (object)Make(idx) ?? new UEMapRef(idx);
                // only an import of class Core.Class is a class (VerifyImport matches the import's ClassName): a SkeletalMesh import
                // HPCharacters.FlyingBook is the mesh, not the script class HGame.FlyingBook of the same name
                if (!string.Equals(reader.ImportClassName(idx), "Class", StringComparison.OrdinalIgnoreCase)) return new UEMapRef(idx);
                string full = reader.ObjectFullPath(idx) ?? "";
                int dot = full.IndexOf('.');
                return (dot > 0 ? reg.Find(full[..dot], full[(dot + 1)..]) : null) ?? (object)new UEMapRef(idx);
            }
            foreach (int idx in level.Actors)
            {
                UEObject a = idx > 0 ? Make(idx) : null;
                if (idx > 0 && a is null && (reader.Exports[idx - 1].Flags & 0x30000) != 0) noClass++;
                if (a is not null && !UEInterpreter.ClassIsA(a.Class, "Actor")) throw new InvalidDataException($"ULevel::Actors holds a non-actor {a.Class.Name}");
                actors.Add(a);
            }
            while (pending.Count > 0)
            {
                int idx = pending.Dequeue();
                foreach (var wr in UETaggedProperties.Export(reader, reader.Exports[idx - 1], objects[idx].Class, Resolve).Writes)
                    UETaggedProperties.Apply(objects[idx], wr);
            }
            return (reader, level, objects, noClass, inActors, ClassOf);
        }

        // LoadMap of one map up to play (the MyLevel load, the actors with their tags, the linker replay, the collision world
        // and the level's resolvers, the GameInfo class load); Play brings it up. A failure here is a load failure.
        // journal: the map's journal lines (UEHp3Level.Journal; the census's boot journal), null for none.
        // carry: a level travel (UEHp3Travel.LoadMap): the session of that map goes on into this one — its ClassUnique counters,
        // the linker (the packages its loads made stay made: no second PostLoad; the old level's package is let go), the
        // viewport and the client (UGameEngine's, kept across LoadMap); Entry's loads are not replayed.
        // saveLoad: LoadMap of a save (UEHp3Travel ?load): the map's own emitter exports are not PostLoaded here; the save's are,
        // after UEHp3Save.Restore (UEHp3Map.SaveLoadPostLoads).
        // Original: Engine.dll ?LoadMap@UGameEngine@@UAEPAVULevel@@ABVFURL@@PAVUPendingLevel@@PBV?$TMap@VFString@@V1@@@AAVFString@@@Z [HP3 0x1041c7f0] (from the MyLevel load to the GameInfo class load)
        public UEHp3Map Load(string path, string map, bool entry, uint randState, Action<string> journal = null, UEHp3Map carry = null, bool saveLoad = false)
        {
            var m = new UEHp3Map { Boot = this, Name = map, Entry = entry, SaveLoad = saveLoad };
            string ini = Ini;
            // the render device's detail flags, from the ini of the run
            string dev = IniKey(ini, "Engine.Engine", "RenderDevice") ?? throw new InvalidDataException("no Engine.Engine RenderDevice in " + ini);
            UEHp3ActorNatives.RenderDevice = dev;   // GRenDev's class (ALevelInfo.IsSoftwareRendering)
            UEHp3Settings.Ini = ini;
            UEHp3ActorNatives.SystemIni = (s, k) => UEHp3Settings.Default(s, k) ?? FileKey(ini, s, k);   // ConsoleCommand GET (StaticExec): the class defaults
            // UWindowsViewport +0x1ac bit 0 (ConsoleCommand ISFULLSCREEN): ResizeViewport's BlitFlags & ~0x20 [HP3 WinDrv 0x111074a4],
            // BLIT_Fullscreen = D3D SetRes's Fullscreen != 0 [HP3 D3DDrv 0x10016fb1]; SetRes gets FullscreenOnly (RenDev +0x68) | the
            // request from TryRenderDevice [HP3 WinDrv 0x11106880]; OpenWindow [HP3 WinDrv 0x11105020..0x11105043] requests
            // Client->StartupFullscreen (+0xc4, config [WinDrv.WindowsClient]) when GIsEditor is 0 and no "windowed" command-line
            // switch made a device first. This host: no command line (no "windowed"), the window activates (SetActiveWindow
            // succeeds, so the request is kept), the device is not a 3dfx card (D3D Init sets +0x68 = 1 for vendor 0x121a only).
            UEHp3ActorNatives.ViewportFullscreen = () => BlitFullscreen ?? StartupFullscreen(ini);
            // UWindowsViewport::Exec TOGGLEFULLSCREEN / ENDFULLSCREEN [HP3 WinDrv 0x11107ca8..0x11107cf5] on GLevel's viewport
            UEHp3ActorNatives.WindowModeExec = toggle => { if (toggle) m.ToggleFullscreen(); else if (m.Fullscreen) m.EndFullscreen(); };
            UEHp3ActorNatives.SetResExec = m.SetResExec;
            UEHp3ActorNatives.TempSetResExec = m.TempSetResExec;
            UEHp3ActorNatives.ShotExec = m.Shot;
            UEHp3ActorNatives.RenDevFlush = m.RenDevFlush;
            // UInput's key aliases: [Engine.Input] Aliases[0..39] of the user ini; the viewport chain stops on a command named like one
            string user = UserIni;
            UEHp3ActorNatives.InputAliases = Enumerable.Range(0, 40).Select(i => UserKey(user, "Engine.Input", $"Aliases[{i}]"))
                .Select(v => v is null ? null : System.Text.RegularExpressions.Regex.Match(v, @"Alias=([^,)]*)").Groups[1].Value)
                .Where(a => !string.IsNullOrEmpty(a) && !a.Equals("None", StringComparison.OrdinalIgnoreCase)).ToArray();
            bool On(string k) => string.Equals(IniKey(ini, dev, k), "True", StringComparison.OrdinalIgnoreCase);
            // GSys (USystem config, [Core.System]): the AI path constants the movement natives read
            string Sys(string k) => IniKey(ini, "Core.System", k) ?? throw new InvalidDataException($"no Core.System {k} in {ini}");
            UEHp3GSys.MaxPathDist = int.Parse(Sys("MAXPATHDIST"), System.Globalization.CultureInfo.InvariantCulture);
            UEHp3GSys.MaxPathDistSq = int.Parse(Sys("MAXPATHDISTSQ"), System.Globalization.CultureInfo.InvariantCulture);
            UEHp3GSys.MaxJumpHeight = float.Parse(Sys("MAXJUMPHEIGHT"), System.Globalization.CultureInfo.InvariantCulture);
            UEHp3GSys.MinMoveThreshold = float.Parse(Sys("MINMOVETHRESHOLD"), System.Globalization.CultureInfo.InvariantCulture);
            UEHp3GSys.CrouchCostMultiplier = float.Parse(Sys("CROUCHCOSTMULTIPLIER"), System.Globalization.CultureInfo.InvariantCulture);
            m.DetailMode = (byte)(On("SuperHighDetailActors") ? 2 : On("HighDetailActors") ? 1 : 0);
            var reader = m.Reader = new UEPackageReader(path);
            var interp = m.Interp = new UEInterpreter { ThrowOnMissingScript = true };
            foreach (var u in carry?.Interp.ClassUnique ?? Unique) interp.ClassUnique[u.Key] = u.Value;
            UEObject.DefaultInterp = interp;
            var lvl = m.Level = new UEHp3Level(interp) { PackageName = map, SaveDir = SaveDirOrScratch() };
            var natives = m.Natives = new UEHp3PartialNatives(lvl, randState);
            UE2EmitterViews.Rehome(natives.Ticker.EmitterWorld);   // the class-default emitters the levels before used
            UEHp3Assets.Rehome(interp);
            RehomeSession(interp, carry);
            UE2MaterialBinder.LevelGone(); UEHp3Physics.LevelGone();
            interp.Natives = natives;

            UClass objCls = Reg.Find("Core", "Object");
            var actors = lvl.Actors;
            var (_, level, objects, noClass, inActors, ClassOf) = LoadActors(Reg, reader, map, interp, entry, actors, lvl.Package);
            m.Objects = objects; m.NoClass = noClass; m.InActors = inActors; m.ClassOf = ClassOf;
            lvl.MapObjects = objects;
            // EndLoad's PostLoad of the loaded objects: UParticleEmitter::PostLoad draws from the game stream. The linker replay
            // says which emitter objects each load creates (the map's own and the class-default subobjects of other packages)
            // and in which order they are PostLoaded.
            string root = Root;
            UE2EmitterViews.Load ??= UEHp3Assets.SubobjectLoader(root, Reg);
            UE2EmitterViews.MeshOf = UEHp3Assets.EmitterMeshes(StaticMeshes, reader);
            // A travel carries the process's objects: a class-default emitter object stays the one its class's load made while
            // the linker replay keeps that object; one the travel's CollectGarbage purged and a load makes again is a new object
            // (its PostLoad below makes it). A fresh linker (the census's new process): none.
            UELinkerSim linker = m.Linker = carry?.Linker ?? NewLinker(root, Reg);
            if (carry is null) { UE2EmitterViews.ResetSubobjects(); linker.Recreated += UE2EmitterViews.ForgetSubobject; }
            if (carry is not null)
            {
                linker.PurgeUnreached = true;
                linker.PostLoad -= carry.PostLoadHandler;
                if (string.Equals(carry.Name, map, StringComparison.OrdinalIgnoreCase)) linker.ForgetPackage(map);   // the same map again: made anew
            }
            if (entry) entryLoads.Clear();
            linker.PostLoad += m.PostLoadHandler = (pkg, idx, objPath, cls) =>
            {
                bool own = pkg.Equals(map, StringComparison.OrdinalIgnoreCase);
                if (own && m.SaveLoad) { m.SaveLoadSkipped++; return; }   // the save's object (or one the save does not hold: never loaded by the original)
                UEObject o = !own ? UE2EmitterViews.LoadSubobject(objPath)
                    : objects.TryGetValue(idx, out UEObject mo) && mo is not null ? mo
                    : throw new InvalidDataException($"{objPath}: an emitter export the load creates and the boot's loader did not reach");
                if (m.DeferredPostLoads is { } q) q.Add(() => UE2EmitterViews.PostLoad(o, natives.Ticker.EmitterWorld));
                else UE2EmitterViews.PostLoad(o, natives.Ticker.EmitterWorld);
            };
            m.LinkerLoad = load =>
            {
                if (m.GcLine is not null) m.LoadsAfterGc++;
                if (entry) entryLoads.Add((load, natives.GameRandomStateForTest));
                load.Run(linker);
            };
            if (!entry && carry is null)
            {
                // the process's Entry: each load draws from the stream where Entry's boot had it (SeedRandom sets the state)
                foreach (var (load, at) in entryLoads) { natives.AppRandInit(at); load.Run(linker); }
                natives.AppRandInit(randState);
            }
            lvl.ObjectLoad = (pkg, name, cls) => m.LinkerLoad(new TopLoad(null, pkg, name, cls));
            lvl.Config = (section, key, file) => file == "System" ? IniKey(ini, section, key) : throw new NotSupportedException($"GConfig {file} ini ({section} {key}): the port reads the System ini only");
            m.LevelName = reader.Exports.First(e => reader.ClassName(e).Equals("Level", StringComparison.OrdinalIgnoreCase)).Name;
            UEObject info = m.Info = actors.Count > 0 ? actors[0] : null;
            if (info is null || !UEInterpreter.ClassIsA(info.Class, "LevelInfo")) throw new InvalidDataException("ULevel::Actors(0) is not a LevelInfo");
            interp.BindWorldLevelInfo(info);
            foreach (UEObject a in actors) if (a is not null) a.Props.Put("Level", info);
            lvl.FluidPostLoad();   // AFluidSurfaceInfo::PostLoad of the loaded fluid actors (their Init)

            {
                PackageExport me = reader.Exports[level.Model - 1];
                var md = UETaggedProperties.Export(reader, me, objCls, i => null);
                var model = UE2ModelReader.Read(new RawReader(reader.Data) { Position = me.Offset + md.End, Names = reader.NameTable }, reader.Version);
                lvl.World = new UEHp3World(lvl, model, i => i > 0 && objects.TryGetValue(i, out UEObject z) ? z : null);
                m.Model = model;
                // a collision result's Material (UEHp3World.LoadedObject, read by execTrace): a reference of the map (a BSP surface's
                // index, a skin's Ref) is the map's object or is loaded by its path; a path (a static mesh's material, a class default's
                // skin, the Material class's DefaultMaterial) is loaded from its package with its tagged properties (Material.MaterialType
                // is script state: KWPawn.TraceMaterial)
                var load = UEHp3Assets.PackageObjectLoader(root, Reg);
                UEObject MapRef(int i) => i > 0 && objects.TryGetValue(i, out UEObject o) ? o
                    : load(reader.ObjectFullPath(i) ?? throw new InvalidDataException($"material reference {i} of {reader.PackageName}"));
                // the GUI's material references (UE2Gui.MaterialObject): by path, a package object by its full path
                UE2Gui.MaterialObject = r => r switch
                {
                    UEObject o => o,
                    UEMapRef x when x.Index != 0 => MapRef(x.Index),
                    UEResourceRef { ObjectPath: { } p } => load(p),
                    UELib.Core.UObject u => load(ShippedLayout.FullPath(u)),
                    _ => throw new NotSupportedException($"a GUI material {r} ({r?.GetType().Name}) has no object to load"),
                };
                UEInterpreter.PackageObject = UE2Gui.MaterialObject;
                lvl.World.LoadedObject = r => r switch
                {
                    0 => null,                                                   // a BSP surface with Material None
                    int i => MapRef(i),
                    UEMapRef x when x.Index != 0 => MapRef(x.Index),
                    UEResourceRef { ObjectPath: { } p } => load(p),
                    // a script object constant (EX_ObjectConst, e.g. HGame ChallengeStar.MakeGhost's
                    // Skins[0] = Texture'HP3_Gameplay.GoldShield.GoldShieldBlue_SM' before SetOpacity, whose GetSkin hands the
                    // object to its ColorModifier [HP3 0x103e4a60]), as UE2Gui.MaterialObject resolves it
                    UELib.Core.UObject u => load(ShippedLayout.FullPath(u)),
                    _ => throw new NotSupportedException($"a collision result's Material {r} ({r?.GetType().Name}) has no object to load"),
                };
                lvl.Views.TerrainOf = UEHp3Assets.TerrainResolver(root, Reg, reader, level, actors);
                var (meshOf, animOf) = UEHp3Assets.MeshResolver(root, reader);
                UEHp3AnimNatives.SkeletalMeshOf = v => meshOf(v) as UEHp3SkeletalMeshAsset;
                UEHp3AnimNatives.VertMeshOf = v => meshOf(v) as UE2VertMesh;
                UEHp3AnimNatives.MeshAnimationOf = animOf;
                UEHp3AnimNatives.NotifyObjectOf = r => lvl.World.LoadedObject(r);   // a package notify's object (as a Material: map index or path)
                UEHp3AnimNatives.LevelSeam = lvl.Seam;
                UEHp3AnimNatives.NotifySound = (n, a) => lvl.Audio?.AnimNotifySound(n, a);
                (lvl.Views.PrimitiveOf, lvl.Views.BrushModelOf) = UEHp3Assets.Resolvers(StaticMeshes, Reg, reader, level, actors, lvl.FluidPrimitive,
                    a => (lvl.Projectors ?? throw new InvalidOperationException("a projector's primitive: the level has no projector table")).PrimitiveOf(a));
                // the projector natives' level inputs: the model, a surface's Material object, a zone's terrains as the frame owner
                // loads them (one render data per TerrainInfo for the run, shared with the frame), the frame's default device caps
                UEHp3Projectors.Model = model;
                UEHp3Projectors.StaticMeshOf = a => StaticMeshes.Mesh(reader, UEHp3Assets.RefOf(a.GetProp("StaticMesh")));
                UEHp3Projectors.SurfaceMaterialObject = s => lvl.World.LoadedObject(model.Surfs[s].Material);
                UEHp3Projectors.TerrainDevice = new UE2TerrainDevice();
                UEHp3Projectors.ZoneTerrains = z =>
                {
                    var list = new List<UE2TerrainRenderData>();
                    for (int k = 0; k < ((System.Collections.IList)z.GetProp("Terrains")).Count; k++) list.Add(m.Frames.Terrain(z, k));
                    return list;
                };
            }
            // the names taken in the level package: its exports, less the actors LoadMap's purge removed
            int en = 0;
            foreach (PackageExport e in reader.Exports)
                if (entry | inActors.Contains(++en) || ClassOf(e.ClassIndex) is not { } ec || !UEInterpreter.ClassIsA(ec, "Actor")) lvl.ObjectNames.Add(e.Name);

            lvl.Journal = journal;
            // LoadMap [HP3 Engine 0x1041c7f0]: the GameInfo class is the URL's GAME=, else LevelInfo.DefaultGameType, else the ini's
            // Engine.Engine DefaultGame, else GameInfo (0x10420920..0x104209f7). No URL option here.
            string gameType = info.GetProp("DefaultGameType") as string;
            UClass gameCls = null;
            foreach (string cand in new[] { gameType, defaultGame })
                if (gameCls is null && !string.IsNullOrEmpty(cand) && cand.IndexOf('.') is var d and > 0) gameCls = Reg.Find(cand[..d], cand[(d + 1)..]);
            gameCls ??= Reg.Find("Engine", "GameInfo");
            m.GameClass = gameCls;
            // LoadMap: the MyLevel load [HP3 Engine 0x1041cd99], then StaticLoadClass of the GameInfo class [0x1042093d]; the
            // port draws nothing from the game stream between them and the GameInfo spawn
            m.LinkerLoad(new TopLoad(path, null, null));
            // LoadMap's CollectGarbage [HP3 Engine 0x1042063d] between the two loads, any map but Entry: nothing of it is
            // ported (UELinkerSim.CollectGarbageCheck says why); a later load reaching an object it may have purged stops
            if (entry) { entryHeld.Clear(); entryHeld.Add((gameCls.Package.PackageName, gameCls.Name, "Class")); }
            else
            {
                // LoadMap, a map but Entry (appStricmp with "Entry" [HP3 Engine 0x10420536..0x10420547]): Flush(0) [0x10420556], so
                // also a travel's and a save's load: the first Draw after it precaches. Then, with Engine->Audio (a travel's: the
                // boot's loads run before UGameEngine::Init makes it), its viewport (GetViewport, vtable +0xb0) is kept and
                // Audio->SetViewport(NULL) (+0x74) [0x10420559..0x10420579] before the purge: the started non-music sources stop, the
                // static ambient list empties, the listener region (zone) clears; the music sources play on (UEALAudio.SetViewport3).
                m.RenDevFlush();
                UEHp3Audio audio = carry?.Audio;
                bool audioViewport = audio is not null && audio.Device.HasViewport;
                audio?.Device.SetViewport3(false);
                var gc = linker.CollectGarbageCheck(map, Eliminated(reader, inActors, ClassOf), entryHeld.Prepend((map, m.LevelName, "Level")));
                m.GcLine = $"hp3-gc {map}: {gc.Created} objects of walked packages, {gc.Unreached} not shown reachable ({gc.UnreachedObserved} UParticleEmitter, {gc.UnreachedOutsideLevel} outside the level package)";
                // after the purge [0x10420643..0x1042066d]: Audio->SetViewport(the kept one) when it is one of Client->Viewports
                // (its Actor is None here: LoadMap cleared it, so no static ambient list yet); then Audio->CleanUp (+0xb4: the
                // UAudioSubsystem one ALAudio imports: a bare ret [HP3 Engine thunk 0x1030cf68, body 0x1033b9b0])
                if (audioViewport && carry.Client.GetProp(UE2GuiViewport.ClientViewports) is List<object> vs && vs.Contains(carry.Viewport))
                    audio.Device.SetViewport3(true);
            }
            m.LinkerLoad(new TopLoad(null, gameCls.Package.PackageName, gameCls.Name));
            if (carry is not null) { m.Viewport = carry.Viewport; m.Client = carry.Client; lvl.NativeTransient.Add(m.Viewport); lvl.SetWorldInfo(worldInfo); return m; }
            m.Viewport = new UEObject { Class = Reg.Find("Engine", "Player"), Interp = interp };
            m.Viewport.LoadDefaults();
            // UWindowsViewport::ResizeViewport (the window's open): bWindowsMouseAvailable (+0x3c bit 0) = !(BlitFlags &
            // BLIT_Fullscreen) [HP3 WinDrv 0x11106f60, the write after vtable +0x8c]; a fullscreen viewport also takes
            // SetMouseCapture(1, 1, 0) (the OS cursor hidden, centred and clipped to the client rect: the frontend's).
            m.Viewport.Props.Put("bWindowsMouseAvailable", !UEHp3ActorNatives.ViewportFullscreen());
            lvl.NativeTransient.Add(m.Viewport);
            // The platform's client: UGameEngine::Init constructs the ViewportManager class (Default.ini: WinDrv.WindowsClient, a
            // native-only class; UClient is intrinsic too, not in Engine.u: the object gets the nearest script class, Core.Object,
            // as the viewport gets Engine.Player) and NewViewport adds the viewport to its Viewports.
            m.Client = new UEObject { Class = Reg.Find("Core", "Object") ?? throw new InvalidDataException("no Core.Object class"), Interp = interp };
            m.Client.LoadDefaults();
            m.Client.Props.Put(UE2GuiViewport.ClientViewports, new List<object> { m.Viewport });
            // UClient::Init(Engine): Client +0x2c = the engine [HP3 Engine thunk 0x1030d4c7, body 0x103ef120]; the engine object is
            // the boot's one UGameEngine (Engine.GameEngine; only its transient ActiveControllerId is read, by the GUI controller)
            m.Client.Props.Put(UE2Gui.EngineOfClient, engine ??= NewEngine(interp));
            lvl.SetWorldInfo(worldInfo);   // LoadMap [0x1041cdf5]: None for Entry (Init makes it later)
            return m;
        }

        // UGameEngine::Init between the two LoadMap calls, after Entry's: the loading PlayerController of Entry, the WorldInfo
        // class load and GWorldInfo; then the session state each map starts from (the game stream, ClassUnique).
        internal void FinishEntry(UEHp3Map m)
        {
            m.Level.SpawnLoadingController();
            string cls = IniKey(Ini, "Engine.Engine", "WorldInfo");
            int d = cls?.IndexOf('.') ?? -1;
            if (d > 0) entryHeld.Add(HeldClass(cls));
            if (d > 0) m.LinkerLoad(TopLoad.OfClass(cls));   // UGameEngine::Init: StaticLoadClass("ini:Engine.Engine.WorldInfo") [HP3 Engine.dll.c:444606]
            worldInfo = UEHp3Level.CreateWorldInfo(d > 0 ? Reg.Find(cls[..d], cls[(d + 1)..]) : null, m.Interp, null, IniKey(Ini, "URL", "DefaultGameState"), m.Info);
        }
        internal void KeepEntryState(UEHp3Map m)
        {
            RandAfterEntry = m.Natives.GameRandomStateForTest;
            foreach (var u in m.Interp.ClassUnique) Unique[u.Key] = u.Value;
        }
    }

    // One booted map: its level, natives, player, and the engine tick and frame over it.
    public sealed class UEHp3Map
    {
        public UEHp3Boot Boot; public string Name, LevelName; public bool Entry;
        public byte DetailMode;
        public UEPackageReader Reader; public UE2Model Model;
        public UEInterpreter Interp; public UEHp3Level Level; public UEHp3PartialNatives Natives;
        public Dictionary<int, UEObject> Objects; public int NoClass; public HashSet<int> InActors; public Func<int, UClass> ClassOf;
        public UEObject Info, Viewport, Client, Master, PlayerController;
        public UClass GameClass;
        public Action<UEHp3Boot.TopLoad> LinkerLoad;
        internal UELinkerSim Linker; internal Action<string, int, string, string> PostLoadHandler;
        // LoadMap of a save (UEHp3Boot.Load saveLoad): set until the save's PostLoads ran; DeferredPostLoads, when set, collects
        // the linker's PostLoads in GObjLoaded order instead of running them (UEHp3Travel: one EndLoad over the save's objects).
        internal bool SaveLoad; internal List<Action> DeferredPostLoads; internal int SaveLoadSkipped;
        internal Func<float, bool> TravelTick;   // UGameEngine::Tick's travel blocks (UEHp3Game; null: no travel host)
        public string GcLine; public int LoadsAfterGc;

        // THE LEVEL'S REACH LIST, HP3 (rule 3, DECISIONS 2026-12-24; UELevelRuntime.BuildReach is HP1's and HP2's): the Sound
        // objects the loads so far reference, from the linker replay, and their data read now (UEHp3Sound.Preload: the
        // original has read it by now too). Reads only; no object, property or stream of the game is touched.
        public sealed class ReachList
        {
            public IReadOnlyList<(string Path, string File, int Export)> Sounds = Array.Empty<(string, string, int)>();
            public int Read, Failed; public long Bytes; public double Ms;
        }
        // The material objects (any class under Engine.Material) the loads reference, for the level's precache Draw.
        public IReadOnlyList<string> ReachMaterials()
        {
            var list = new List<string>();
            if (Linker is null || Environment.GetEnvironmentVariable("HPENGINE_TEST_PREPARE") == "reach") return list;
            var isMaterial = new Dictionary<(string, string), bool>();
            foreach (var (path, cls, _, _, _, clsPackage) in Linker.ReachExports(static c => !c.Equals("Sound", StringComparison.OrdinalIgnoreCase) && !c.Equals("Class", StringComparison.OrdinalIgnoreCase)))
            {
                if (clsPackage is null) continue;
                if (!isMaterial.TryGetValue((clsPackage, cls), out bool m))
                    isMaterial[(clsPackage, cls)] = m = Boot.Reg.Find(clsPackage, cls) is { } c && UEInterpreter.ClassIsA(c, "Material");
                if (m) list.Add(path);
            }
            return list;
        }
        public ReachList BuildReach()
        {
            if (Environment.GetEnvironmentVariable("HPENGINE_TEST_PREPARE") != "text") UELocalization.ReadAhead();   // once a process
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var sounds = new List<(string, string, int)>();
            if (Linker is not null && Environment.GetEnvironmentVariable("HPENGINE_TEST_PREPARE") is not ("sounds" or "reach"))   // the mutants: an empty list
                foreach (var (path, _, _, file, export, _) in Linker.ReachExports(static c => c.Equals("Sound", StringComparison.OrdinalIgnoreCase))) sounds.Add((path, file, export));
            var (read, bytes, failed) = UEHp3Sound.Preload(sounds);
            return new ReachList { Sounds = sounds, Read = read, Bytes = bytes, Failed = failed, Ms = sw.Elapsed.TotalMilliseconds };
        }
        IUE2GuiScript guiTick;
        UEHp3FrameHost frames;
        public UEHp3Audio Audio;   // Engine->Audio (UGameEngine::Init's InitAudio), null for Entry / Channels 0
        // the GUI's script entry; its PlayInterfaceSound plays on Engine->Audio (none: nothing)
        // Clock: appSeconds, the clock the viewport's frame reads (UEHp3FrameHost.ViewportClock: the platform's, or the check's)
        IUE2GuiScript GuiScript() => guiTick ??= new UE2GuiVmScript(Interp) { Sound = (actor, sound) => Audio?.InterfaceSound(sound), Clock = () => Frames.ViewportClock() };

        // LoadMap's play part: SetActorCollision (before the GameInfo spawn, stage2_level.md section 2), the begin-play passes;
        // for a map (not Entry) UGameEngine::Init's InteractionMaster after LoadMap and the player login (SpawnPlayActor), then
        // the exe's appRandInit(0) before the first tick. Entry: UGameEngine::Init's part after it (UEHp3Boot.FinishEntry).
        // A failure here is the boot's stop.
        public void Play(Action<string> journal = null)
        {
            Level.SetActorCollision();
            Level.BeginPlay(GameClass, "", 2, Entry, null);
            if (Entry) return;
            // the viewport's UInput (UClient::NewViewport -> UInput::Init [HP3 0x10429ee0]): its config, [Engine.Input] of the
            // user ini (Aliases[40] and the key Bindings); a line a binding passes on goes on along the viewport's Exec chain
            Level.Input.LoadBindings(Boot.UserSection("Engine.Input"));
            Level.Input.ViewportExecAfterInput = cmd => UEHp3ActorNatives.ViewportExecAfterInput(Interp, Level, Viewport, cmd);
            // game start: the viewport is made after LoadMap returns, then SpawnPlayActor (live original, boot journal)
            // UGameEngine::Init after the map's LoadMap, before the login: StaticLoadClass("engine.InteractionMaster")
            LinkerLoad(UEHp3Boot.TopLoad.OfClass("Engine.InteractionMaster"));
            Master = Level.InitInteractionMaster(Boot.Reg.Find("Engine", "InteractionMaster"), Viewport, Client);
            // UGameEngine::Init [HP3 0x1041c1b0..0x1041c1c8]: InitAudio, Audio->SetViewport(Viewport); after SpawnPlayActor
            // [0x1041c1f4] SetViewport again
            Level.Audio = Audio = UEHp3Audio.Init(Level, Viewport, Boot.Root, (sec, key) => UEHp3Boot.IniKey(Boot.Ini, sec, key));
            if (Audio is not null)
            {
                Audio.ViewportTime = () => frames?.ViewportTime ?? 0;
                string mapFile = Boot.MapPath(Name);
                // an export of the map is read from the map; an import (< 0) by its full path from its package
                Audio.MapSound = r => (Reader.ObjectFullPath(r.Index) ?? throw new InvalidDataException($"map sound {r.Index}"), r.Index > 0 ? mapFile : null);
            }
            Audio?.SetViewport();
            PlayerController = Level.SpawnPlayActor(Viewport, true, 2, "", ""); journal?.Invoke("# /SpawnPlayActor"); Level.DetailChange(DetailMode);
            Audio?.SetViewport();
            // ULevel::Tick(LEVELTICK_All, 1/30): the step the exe's main loop passes with -BENCHMARK (0x3d088889)
            Natives.Ticking = true;
            Natives.AppRandInit(0);   // the exe's appRandInit before the first tick (UEHp3Natives.AppRandInit)
        }

        // A travel's play part (UEHp3Travel.LoadMap): the URL's options to InitGame and Login, the login of the kept viewport at
        // LoadMap's MatchViewportsToActors place, then Audio->SetViewport(Audio->GetViewport()) [HP3 0x10421549..0x10421557]. The
        // engine's InteractionMaster and Audio go on (made once by UGameEngine::Init); the viewport's UInput is made anew with the
        // same bindings and window device (the original keeps it: its held keys are not carried, owed).
        internal void PlayTravel(UEUrl url, UEHp3Map old)
        {
            Level.SetActorCollision();
            Level.Input.LoadBindings(Boot.UserSection("Engine.Input"));
            Level.Input.ViewportExecAfterInput = cmd => UEHp3ActorNatives.ViewportExecAfterInput(Interp, Level, Viewport, cmd);
            if (old.Level.Input is { } oi)
            {
                Level.Input.DeviceDown = oi.DeviceDown; Level.Input.Hp3Mouse = oi.Hp3Mouse;
                Level.Input.Hp3MouseXMultiplier = oi.Hp3MouseXMultiplier; Level.Input.Hp3MouseYMultiplier = oi.Hp3MouseYMultiplier;
                Level.Input.DeviceFocused = oi.DeviceFocused;
                if (old.Natives.Ticker.UpdateInput is not null) Natives.Ticker.UpdateInput = dt => Level.Input.UpdateInputHp3(false, CauseInputEvent, dt);
                Level.Input.CarryGamepadHp3(oi);   // improvement D-75 for HP3
                if (Level.Input.Hp3Gui is not null) { Level.Input.Hp3Gui = PadGui; Level.Input.Hp3PadCursor = PadCursor; }
            }
            Master = old.Master;
            Level.Audio = Audio = old.Audio is null ? null : UEHp3Audio.Carry(old.Audio, Level);
            if (Audio is not null)
            {
                Audio.ViewportTime = () => frames?.ViewportTime ?? 0;
                string mapFile = Boot.MapPath(Name);
                Audio.MapSound = r => (Reader.ObjectFullPath(r.Index) ?? throw new InvalidDataException($"map sound {r.Index}"), r.Index > 0 ? mapFile : null);
            }
            string options = url.OptionsString;
            Level.BeginPlay(GameClass, options, DetailMode, false, () =>
            {
                PlayerController = Level.SpawnPlayActor(Viewport, true, 2, url.Portal, options, url.GetOption("NAME=", null));
                if (PlayerController is null) throw new InvalidOperationException($"HP3 LoadMap {url.String()}: SpawnPlayActor failed (Login returned None)");
                Audio?.SetViewport();
            });
            Natives.Ticking = true;
        }

        // Entry after Play: UGameEngine::Init's part between the two LoadMap calls, and the state each map starts from.
        public void FinishEntry(bool stopped)
        {
            if (!stopped) Boot.FinishEntry(this);
            Boot.KeepEntryState(this);
        }

        // The step -BENCHMARK passes the level tick (0x3d088889, 1/30 s): the live captures' and the census's.
        public static float BenchmarkStep => BitConverter.Int32BitsToSingle(0x3d088889);

        // The product's logic rate cap (NOT ORIGINAL; DECISIONS 2026-12-13 "HP3 logic rate at most 120 ticks/s", lowered
        // 2026-12-16 "HP3 logic rate below 100 ticks/s"): the shortest DeltaTime the frame-time loop (hpengine Hp3Game) runs.
        // The shipped scripts race above 100 ticks/s: Trigger.ReTriggerDelay's default 0.01 s swallows the Touch that follows a
        // walking pawn's pre-touch / UnTouch one tick later, and a TriggerControl door stays shut (tools/hp3/door_retrigger_check.py).
        public const double MinTickSeconds = 1.0 / 90;

        // UGameEngine::Tick as far as ported: the level ticks, then Client->InteractionMaster->MasterProcessTick(DeltaSeconds)
        // [HP3 Engine 0x10423378..0x1042338d], the queued save (returns from UGameEngine::Tick: no frame), the viewport frame
        // (frame, when given: UGameEngine::Draw's place inside UGameEngine::Tick is not traced; drawn after the level ticks),
        // and the end of the engine tick. afterLevelTicks: an observer between the level ticks and the rest (the census).
        public void EngineTick(float dt, Action afterLevelTicks = null, Action frame = null)
        {
            UEHp3Boot.NewIniFrame();   // the ini files are checked once per engine frame (IniLines)
            // [HP3 0x10423075..0x10423098]: a Client with no viewport left (DestroyViewport) logs "All Windows Closed", calls
            // appRequestExit(0) and returns before anything else of the tick.
            if (Client.GetProp(UE2GuiViewport.ClientViewports) is List<object> { Count: 0 })
            {
                Level.Log?.Invoke("All Windows Closed");
                Level.RequestExit();
                return;
            }
            // the OpenAL model's clock (UEALAudio.Clock): sources play on through the engine tick's step
            if (Audio is not null) Audio.Device.Clock += (long)(dt * 4294967296.0);
            using (UEHp3Perf.Enter(UEHp3Perf.Phase.LevelTick)) Natives.Ticker.TickLevel(dt);
            afterLevelTicks?.Invoke();
            if (Master is not null) using (UEHp3Perf.Enter(UEHp3Perf.Phase.Gui)) UE2Gui.MasterProcessTick(Master, dt, GuiScript());
            using var perfRest = UEHp3Perf.EnterD(UEHp3Perf.Phase.EtRest);   // HP3_PERF_DETAIL: the engine tick after the levels
            if (Level.EngineTickAfterLevels(PlayerController)) return;   // the queued save returned from UGameEngine::Tick
            if (TravelTick?.Invoke(dt) == true) return;                   // a travel returned from UGameEngine::Tick (UEHp3Travel)
            using (UEHp3Perf.EnterD(UEHp3Perf.Phase.FrameOuter)) frame?.Invoke();
            UEHp3AnimNatives.EndEngineTick();   // the end of UGameEngine::Tick
        }

        // ── The window's input (the product; headless runs have none: UpdateInput stays the level tick's named seam) ──
        // UWindowsViewport::CauseInputEvent [HP3 WinDrv thunk 0x111011f4, body 0x11105b40]: Client->Engine->InputEvent(this, Key,
        // Action, Delta) (vtable +0x84): UEngine::InputEvent (UE2Gui.InputEvent) with this viewport's UInput as its PreProcess /
        // Process. NOT ORIGINAL (D-93 partial port): a command a key reaches that runs into an unported executor or native is
        // logged (Unported) and the key event ends there, as an unported native returns nothing.
        public bool CauseInputEvent(int key, UEInput.InputAction action, float delta)
        {
            bool handled;
            Level.Input.NoteDevice(UEInput.IsMouseKey(key), action, delta);   // improvement D-75: the device in use (PadView)
            try { handled = UE2Gui.InputEvent(Master, (byte)key, (byte)action, delta, GuiScript(), new ViewportInput(this)); }
            catch (NotSupportedException e) { Unported?.Invoke($"input {UEConsoleCommand.KeyName(key)} {action}: {e.Message}"); handled = true; }
            // improvement D-75: the Controls page follows the device in use (HP1/HP2's BeforePaint rule; UEPortScriptOverrides)
            UEPortScriptOverrides.Hp3ControlsFollowDevice(Interp, Level.Input, () => UE2Gui.ActiveController(Master));
            // NOT ORIGINAL (author 2026-12-12, DECISIONS "HP3: the intro movies skip by key"): the skip key's press, after its own
            // processing, also issues the original's exec StopMoviePlayback while the HUD movie it stops plays
            if (action == UEInput.InputAction.Press && UEHp3Movie.IsSkipKey(key) && UEHp3Movie.SkippableMoviePlays(Info))
            {
                Level.Log?.Invoke($"movie skip ({UEConsoleCommand.KeyName(key)}): StopMoviePlayback \"{ConsoleExec("StopMoviePlayback")}\"");
                if (UEHp3Movie.EndTimerWaits(Level.Actors))   // NOT ORIGINAL (author 2026-12-13): the skipped logo's wait ends too
                    UEHp3Movie.SkipEndsWait(Info);              // and its frame is black, not the level under it (2026-12-13)
            }
            return handled;
        }
        public Action<string> Unported;

        sealed class ViewportInput : IUE2Input
        {
            readonly UEHp3Map m;
            public ViewportInput(UEHp3Map m) { this.m = m; }
            public bool PreProcess(byte key, byte action, float delta) => m.Level.Input.PreProcess(key, (UEInput.InputAction)action);
            public bool Process(byte key, byte action, float delta)
                => m.Level.Input.Process(m.Interp, m.Viewport.GetProp("Actor") as UEObject, key, (UEInput.InputAction)action, delta);
        }

        // WM_CHAR (not Enter): Client->Engine->Key(this, wParam, wParam) (vtable +0x80) [HP3 WinDrv 0x11108f81..0x11108f9f]
        public bool KeyType(int ch)
        {
            try { return UE2Gui.Key(Master, (byte)ch, (char)ch, GuiScript()); }
            catch (NotSupportedException e) { Unported?.Invoke($"typed U+{ch:X4}: {e.Message}"); return true; }
        }

        // WM_MOUSEMOVE outside the editor [HP3 WinDrv 0x11109eac (jump table 0x1110a680, index 0), GIsEditor 0 -> 0x1110a3e6]:
        // GetCursorPos, ScreenToClient(the viewport's window): the client point, fild -> fstp, goes to the client's FIRST viewport's
        // WindowsMouseX / WindowsMouseY (+0x40 / +0x44) [0x1110a40c..0x1110a425]; then with this viewport's bShowWindowsMouse
        // (+0x3c bit 2) and SelectedCursor (+0x54) <= 6: SetCursor(the window's cursor of that index, +0x1e0 + 4 * i)
        // [0x1110a42b..0x1110a444]. Taken only when the viewport is in the client's Viewports and has an Actor (+0x34) and the
        // window is not inside a resize (+0x1a8) [the WndProc's common gate]. No input event: the GUI reads WindowsMouseX/Y in
        // NativePreRender / NativePostRender. Returns the SetCursor index for the window, -1 for none.
        // Original: not exported: FUN_11108580 [HP3 WinDrv 0x11108580] (UWindowsViewport::ViewportWndProc's body, WM_MOUSEMOVE)
        // The viewport's bWindowsMouseAvailable (ResizeViewport's): false = a fullscreen viewport, its OS cursor captured (the
        // frontend reads it to model the OS cursor; it writes nothing).
        public bool WindowsMouseAvailable => Viewport.GetZ("bWindowsMouseAvailable");
        public int WindowMouseMove(int clientX, int clientY)
        {
            if (Client.GetProp(UE2GuiViewport.ClientViewports) is not List<object> vps || !vps.Contains(Viewport)
                || Viewport.GetProp("Actor") is not UEObject) return -1;
            var first = (UEObject)vps[0];
            first.SetProp("WindowsMouseX", (float)clientX);
            first.SetProp("WindowsMouseY", (float)clientY);
            if (!Viewport.GetZ("bShowWindowsMouse")) return -1;
            int cursor = Viewport.GetI("SelectedCursor");
            return cursor <= 6 ? cursor : -1;
        }

        // WM_SETFOCUS / WM_KILLFOCUS [HP3 WinDrv 0x11108580, cases 7 / 8]: Input->ResetInput (vtable +0x84): KeyDownTable and the
        // controller's CPF_Input bytes and floats zeroed, then Viewport->UpdateInput(1, 0.0) presses what the focused device holds.
        // Original: Engine.dll ?ResetInput@UInput@@UAEXXZ (not exported: FUN_1042bfa0 [HP3 0x1042bfa0], UInput vtable +0x84)
        public void Focus(bool focused)
        {
            Level.Input.DeviceFocused = focused;
            Level.Input.ResetAll(Viewport.GetProp("Actor") as UEObject);
            Level.Input.UpdateInputHp3(true, CauseInputEvent);
        }

        // WM_ACTIVATE [HP3 WinDrv 0x11108580, case 6: 0x1110880c..0x1110886d]: not the editor, LOWORD(wParam) WA_INACTIVE (0) ->
        // the viewport's FExec (+0x30) Exec("OnGameMinimize"), WA_ACTIVE / WA_CLICKACTIVE (1 / 2) -> Exec("OnGameMaximize")
        // (UWindowsViewport::Exec: the GUIController's exec functions, HPGUIController: SetPause and PAUSESOUNDS / UNPAUSESOUNDS
        // through Interaction.ConsoleCommand); wParam 0 then calls vtable +0x7c (the window's drag state, the frontend's).
        // WM_SIZE SIZE_MINIMIZED [0x11108932..0x11108969]: SetMouseCapture(0, 0, 0) (vtable +0xa4), then Exec("OnGameMinimize").
        // The SDL window's focus / minimize events stand for those messages (the host sends Activate before Focus, as Windows
        // sends WM_ACTIVATE before WM_SETFOCUS / WM_KILLFOCUS).
        // Original: not exported: FUN_11108580 [HP3 WinDrv 0x11108580] (UWindowsViewport::ViewportWndProc's body), WM_ACTIVATE / WM_SIZE
        public void Activate(bool active) => UEHp3ActorNatives.ViewportExec(Interp, Level, Viewport, active ? "OnGameMaximize" : "OnGameMinimize");
        public void Minimized()
        {
            SetMouseCapture(false);
            UEHp3ActorNatives.ViewportExec(Interp, Level, Viewport, "OnGameMinimize");
        }

        // The viewport's window closed (WM_CLOSE: DefWindowProc -> DestroyWindow -> WM_DESTROY). WM_DESTROY [HP3 WinDrv
        // 0x111086e0..0x1110876c]: EndFullscreen, the HWND= reparenting and SetDrag(0) (vtable +0x7c) are the window's; with the
        // window state +0x19c == 1 it becomes 2 and the viewport is deleted (vtable +0xc, the deleting destructor 0x11103070:
        // ConditionalDestroy -> Destroy); then GLog "Closed viewport". UWindowsViewport::Destroy runs UViewport::Destroy, then
        // releases the DirectInput devices and the window (the device's side).
        // Original: not exported: FUN_11108580 [HP3 WinDrv 0x11108580] (UWindowsViewport::ViewportWndProc's body, WM_DESTROY)
        // Original: WinDrv.dll ?Destroy@UWindowsViewport@@UAEXXZ [HP3 WinDrv 0x111033b0]
        // Original: Engine.dll ?Destroy@UViewport@@UAEXXZ [HP3 0x103f3360]
        // Original: Engine.dll ?Destroy@UPlayer@@UAEXXZ [HP3 0x1048bb40]
        public void DestroyViewport()
        {
            // UViewport::Destroy: Engine->Audio's viewport (+0xb0) is this one -> Audio->SetViewport(NULL) (+0x74)
            if (Audio is not null && Audio.Device.HasViewport) Audio.Device.SetViewport3(false);
            // CloseWindow (+0x94: +0x19c is 2 already, nothing); delete Input (+0x70), Console (+0x38) and Canvas (+0x6c): UObject
            // destruction, no script; RenDev (+0x74) Exit: the device's. Client->Viewports.RemoveItem(this) [0x103f3310].
            ((List<object>)Client.GetProp(UE2GuiViewport.ClientViewports)).Remove(Viewport);
            // UPlayer::Destroy, GIsRunning set (in play): Actor->Player (+0x574) = NULL; unless Actor->RendMap (+0x5d0) is 0x14 or
            // 0x15, Actor->XLevel->DestroyActor(Actor, bNetForce 1) (vtable +0xa8): the controller's EndState / Destroyed run in
            // the VM; Actor (+0x34) = NULL.
            if (Viewport.GetProp("Actor") is UEObject pc)
            {
                pc.Props.Put("Player", null);
                int rend = pc.GetI("RendMap");
                if (rend != 0x14 && rend != 0x15) Level.DestroyActor(pc, true);
                Viewport.Props.Put("Actor", null);
            }
            Level.Log?.Invoke("Closed viewport");
        }

        // ── The viewport window's mode: Alt+Enter, TOGGLEFULLSCREEN / ENDFULLSCREEN ──────────────────────────────────────────
        // Core keeps what the original's viewport keeps and script or the frame read: BlitFlags' fullscreen bit (ISFULLSCREEN),
        // SizeX / SizeY (the frame's size, GETCURRENTRES, the canvas), bWindowsMouseAvailable, the mouse capture, the client's
        // saved viewport sizes and the level's DetailChange. The window itself (styles, MoveWindow, hot keys, the cursor) is the
        // frontend's: it executes Fullscreen, SizeX x SizeY and MouseCaptured after the tick.
        public bool Fullscreen => UEHp3ActorNatives.ViewportFullscreen();
        public bool MouseCaptured => Boot.MouseCapture ?? Fullscreen;
        // NOT ORIGINAL (DECISIONS 2026-12-14 "HP3 windowed mouse look"; HP1/HP2's windowed capture, author 2026-11-07): an
        // uncaptured windowed viewport outside a menu takes the mouse as a captured one does (the OS cursor hidden, the look from
        // the device's relative counts), so the look neither stops at the window edge nor follows the OS cursor's acceleration.
        // The original leaves that cursor free and visible and turns the view by DirectInput's own counts at once (non-exclusive
        // mouse, SetCooperativeLevel(hwnd, 6) [HP3 WinDrv 0x11105068]; UpdateInput's GetDeviceData -> CauseInputEvent(IK_MouseX,
        // IST_Axis, dwData * MouseXMultiplier) [0x11106341..0x111063a2]), which SDL gives only with the cursor taken. A menu
        // (an active GUIController, UE2Gui.ActiveController) keeps the free OS cursor: windowed (bWindowsMouseAvailable) the GUI
        // draws no cursor of its own (UGUIController::NativePostRender). Read only: Core's capture (+0x1b4) and
        // bWindowsMouseAvailable stay the original's; the frontend executes this after the tick.
        public bool WindowedMouseLook => !MouseCaptured && WindowsMouseAvailable && UE2Gui.ActiveController(Master) is null;
        // The device gamma ramp the display shows (null: the picture as drawn). UpdateGamma hands it to the D3D8 device
        // (UE2DeviceGamma.Ramp), whose ramp the D3D8 runtime applies in a fullscreen mode only: a windowed device takes it and
        // the screen does not change (the GDI branch would need the DC SetRes sets only in the editor).
        // NOT ORIGINAL (author 2026-12-14 «Включай гамму и в окне»): the ramp is shown in a window too, so the sliders work in
        // every window mode; the ramp itself is the original's.
        public ushort[] PresentedGammaRamp => UEHp3Settings.DeviceGammaRamp();
        public int SizeX => Viewport.GetI(UE2GuiViewport.SizeX);
        public int SizeY => Viewport.GetI(UE2GuiViewport.SizeY);

        // The player's mode switch (Alt+Enter) is also the next start's mode: StartupFullscreen through the same SET as the
        // Options pages (UEHp3Settings.StaticSet). NOT ORIGINAL: HP1/HP2's ToggleDisplayMode (author 2026-11-18), extended to HP3
        // (DECISIONS 2026-12-12 "HP3 Alt+Enter"); the console word TOGGLEFULLSCREEN stays the original's toggle alone.
        public void PlayerToggleFullscreen()
        {
            ToggleFullscreen();
            UEHp3Settings.StaticSet("SET ini:Engine.Engine.ViewportManager StartupFullscreen " + (Fullscreen ? "True" : "False"), Interp, Level);
        }

        // Original: WinDrv.dll ?ToggleFullscreen@UWindowsViewport@@QAEXXZ [HP3 WinDrv thunk 0x11101023, body FUN_11106e30]
        // Re-entry guard [0x11155324]; a fullscreen viewport (+0x1ac & 1): EndFullscreen, then SetMouseCapture(1, 1, 0) (vtable
        // +0xa4); a windowed one, unless the Actor's (+0x34) ShowFlags (+0x5c4) has 0x200: GLog "AttemptFullscreen" and
        // TryRenderDevice("ini:Engine.Engine.RenderDevice", -1, -1, 1) (vtable +0xac). WndProc's WM_KEYDOWN / WM_SYSKEYDOWN of
        // VK_RETURN with GetKeyState(VK_MENU) down calls it with no input event [HP3 WinDrv 0x11108d0c..0x11108d22].
        public void ToggleFullscreen()
        {
            if (Boot.ToggleFullscreenGuard) return;
            Boot.ToggleFullscreenGuard = true;
            try
            {
                if (Fullscreen) { EndFullscreen(); SetMouseCapture(true); }
                else
                {
                    var actor = Viewport.GetProp("Actor") as UEObject
                        ?? throw new NotSupportedException("HP3 ToggleFullscreen: the viewport has no Actor (the original reads its ShowFlags)");
                    if ((actor.GetI("ShowFlags") & 0x200) != 0) return;
                    Level.Log?.Invoke("AttemptFullscreen");
                    TryRenderDeviceFullscreen();
                }
            }
            finally { Boot.ToggleFullscreenGuard = false; }
        }

        // The window's client area resized by the player (the frame dragged with the mouse): WndProc's WM_SIZE with SIZE_RESTORED.
        // A fullscreen viewport (BlitFlags +0x1ac & 1) moves its window back (MoveWindow of +0x1cc, the frontend's) and keeps its
        // size; a windowed one with a RenDev whose BlitFlags has 0x90 (D3D's SetRes gives 0x10), neither FullscreenOnly (+0xc0)
        // nor SIZE_MAXIMIZED: RenDev->SetRes(this, LOWORD(lParam), HIWORD(lParam), Fullscreen 0, ColorBytes 0, bSaveSize 1)
        // [0x111089f0..0x111089fb]. SIZE_MAXIMIZED / SIZE_MINIMIZED (SetRes fullscreen, SetMouseCapture, "OnGameMinimize") are
        // not routed (the window's maximize button: stage10_resize.md open item).
        // Original: not exported: FUN_11108580 [HP3 WinDrv 0x11108580] (UWindowsViewport::ViewportWndProc's body, thunk export
        // ?ViewportWndProc@UWindowsViewport@@QAEJIIJ@Z) case WM_SIZE [0x1110896b..0x11108a3d]
        public void WindowResized(int x, int y)
        {
            if (Fullscreen || x <= 0 || y <= 0) return;
            D3DSetRes(x, y, false, true);
        }

        // Original: WinDrv.dll ?EndFullscreen@UWindowsViewport@@QAEXXZ [HP3 WinDrv thunk 0x11101078, body FUN_11106d00]
        // GLog "EndFullscreen"; RenDev (+0x74) with BlitFlags & 0x90 (D3D's SetRes gives 0x10) and neither the viewport's
        // FullscreenOnly copy (+0xc0) nor RenDev->FullscreenOnly (+0x68): RenDev->SetRes(this, Client WindowedViewportX / Y (+0x6c /
        // +0x70), Fullscreen 0, ColorBytes 0, bSaveSize 1) (vtable +0x74); then UpdateWindowFrame (vtable +0x8c, the window's). The
        // D3D device is not FullscreenOnly (D3D Init sets +0x68 only for a 3dfx card, vendor 0x121a), so the other branch (BlitFlags
        // & 0x80: SetRes(-1, -1, +0xc0, 0, 1)) is not reached.
        public void EndFullscreen()
        {
            Level.Log?.Invoke("EndFullscreen");
            D3DSetRes(ClientSize("WindowedViewportX"), ClientSize("WindowedViewportY"), false, true);
        }

        // Original: WinDrv.dll ?TryRenderDevice@UWindowsViewport@@UAEXPBGHHH@Z [HP3 WinDrv thunk 0x111010cd, body FUN_11106880]
        // From ToggleFullscreen (NewX = NewY = -1, Fullscreen 1) on the game viewport: its RenDev is the engine's GRenDev (kept:
        // no Exit); the window activates (the host's, as at startup: UEHp3Boot.StartupViewport), so -1 takes the client's
        // FullscreenViewportX / Y (+0x74 / +0x78); the device class is GRenDev's (reused); +0xc0 = RenDev->FullscreenOnly (0);
        // RenDev->SetRes(this, X, Y, FullscreenOnly | 1, ColorBytes 0, bSaveSize 1) [0x11106acf..0x11106adc]; on success with
        // GIsRunning: GetLevel(Actor)->DetailChange(2 when RenDev SuperHighDetailActors (+0x40), else HighDetailActors (+0x3c) != 0)
        // (ULevel vtable +0xe0) [0x11106ae3..0x11106b1a].
        void TryRenderDeviceFullscreen()
        {
            D3DSetRes(ClientSize("FullscreenViewportX"), ClientSize("FullscreenViewportY"), true, true);
            string dev = UEHp3Boot.IniKey(Boot.Ini, "Engine.Engine", "RenderDevice");
            bool On(string k) => string.Equals(UEHp3Boot.IniKey(Boot.Ini, dev, k), "True", StringComparison.OrdinalIgnoreCase);
            Level.DetailChange((byte)(On("SuperHighDetailActors") ? 2 : On("HighDetailActors") ? 1 : 0));
        }

        // Original: D3DDrv.dll ?SetRes@UD3DRenderDevice@@UAEHPAVUViewport@@HHHHH@Z [HP3 D3DDrv thunk 0x10001672, body FUN_100162b0]
        // Core's part. ColorBytes 0 keeps Use16bit (+0x5c); the depth asked is 16 with it, else 32. Windowed, a depth other than the
        // desktop's (+0x46c4, GetDeviceCaps(BITSPIXEL) at Init [HP3 D3DDrv 0x10014ee7]) takes the desktop's: Use16bit = (desktop
        // == 16) and bSaveSize = 0 [0x100163bf..0x100163e0]; then Viewport->ResizeViewport(Fullscreen | 0x10, NewX, NewY, bSaveSize)
        // (vtable +0x84) [0x10016fb1]. Fullscreen: the original takes the adapter's display mode nearest NewX x NewY at that depth;
        // the port's canvas is the asked size, stretched over the display, as at startup (DECISIONS 2026-12-12 "the HP3 window opens
        // at the ini's startup viewport"). The device's own work (Reset, the mode list, its caches) is the frontend's.
        // ColorBytes [0x10016376..0x1001639b]: the device's FullscreenOnly (+0x68, 0 on a non-3dfx card) would make it 2; 2 sets
        // Use16bit (+0x5c), 4 clears it, others keep it (the live device's copy: UEHp3Settings.SetLive, as the windowed flip).
        // MaxResWidth / MaxResHeight (+0x4684 / +0x4688, config; StaticConstructor makes an absent 0 0x7fffffff [0x10010baa..
        // 0x10010bc8]): a NewX above MaxResWidth takes both [0x10016309..0x10016344] (GLog line).
        void D3DSetRes(int x, int y, bool fullscreen, bool saveSize, int colorBytes = 0)
        {
            string device = UEHp3Boot.IniKey(Boot.Ini, "Engine.Engine", "RenderDevice");
            int MaxRes(string k)
            {
                string v = UEHp3Boot.IniKey(Boot.Ini, device, k);
                int n = v is { Length: > 0 } && (v[0] == '-' || char.IsAsciiDigit(v[0])) ? UEHp3ActorNatives.AppAtoi(v) : 0;
                return n == 0 ? int.MaxValue : n;
            }
            int maxX = MaxRes("MaxResWidth");
            if (x > maxX)
            {
                Level.Log?.Invoke($"Enter SetRes: Width {x} is greater than MaxResWidth {maxX}, resetting");   // 0x10088f20
                x = maxX; y = MaxRes("MaxResHeight");
            }
            Level.Log?.Invoke($"Enter SetRes: {x}x{y} Fullscreen {(fullscreen ? 1 : 0)}");   // 0x10088fa8
            RenDevFlush();   // vtable +0x7c [0x10016370]
            if (colorBytes == 2) UEHp3Settings.SetLive(device, "Use16bit", "True");
            else if (colorBytes == 4) UEHp3Settings.SetLive(device, "Use16bit", "False");
            if (!fullscreen)
            {
                string dev = device;
                bool use16 = string.Equals(UEHp3Boot.IniKey(Boot.Ini, dev, "Use16bit"), "True", StringComparison.OrdinalIgnoreCase);
                int desktop = (UEHp3ActorNatives.DesktopBits ?? throw new NotSupportedException("HP3 SetRes (windowed): the host gives no desktop bit depth (D3D +0x46c4)"))();
                if ((use16 ? 16 : 32) != desktop)
                {
                    UEHp3Settings.SetLive(dev, "Use16bit", desktop == 16 ? "True" : "False");
                    saveSize = false;
                }
            }
            ResizeViewport(fullscreen, x, y, saveSize);
        }

        // Original: WinDrv.dll ?Exec@UWindowsViewport@@UAEHPBGAAVFOutputDevice@@@Z [HP3 WinDrv 0x11107bb0], the SETRES branch [0x11107eac..0x1110806b]
        // tail: the text after SETRES. NewX = appAtoi(tail); NewY = appAtoi after the first 'x' of the tail (else the first 'X',
        // else ""); the depth = appAtoi after the next 'x' / 'X' (else ""); fullscreen = IsFullscreen() (vtable +0x80) or the
        // viewport's FullscreenOnly copy (+0xc0, 0 for the D3D device); a 'w' / 'W' after the depth's 'x' makes it 0, else an
        // 'f' / 'F' there makes it 1. NewX or NewY 0: taken, nothing done. ColorBytes 16 -> 2, 24 / 32 -> 4, else 0; then RenDev
        // (+0x74) SetRes(this, NewX, NewY, fullscreen, ColorBytes, bSaveSize 1) (vtable +0x74) inside the +0x1a8 counter (read by
        // the window procedure: the frontend's); a failed SetRes runs EndFullscreen (the port's SetRes does not fail, D3DSetRes).
        public void SetResExec(string tail)
        {
            static string After(string s, int from)
            {
                int i = s.IndexOf('x', from);
                if (i < 0) i = s.IndexOf('X', from);
                return i < 0 ? null : s[(i + 1)..];
            }
            int newX = UEHp3ActorNatives.AppAtoi(tail);
            string ys = After(tail, 0) ?? "";
            int newY = UEHp3ActorNatives.AppAtoi(ys);
            string ds = After(ys, 0) ?? "";
            int depth = UEHp3ActorNatives.AppAtoi(ds);
            bool fullscreen = Fullscreen;
            if (ds.IndexOf('w') >= 0 || ds.IndexOf('W') >= 0) fullscreen = false;
            else if (ds.IndexOf('f') >= 0 || ds.IndexOf('F') >= 0) fullscreen = true;
            if (newX == 0 || newY == 0) return;
            int colorBytes = depth == 16 ? 2 : depth is 24 or 32 ? 4 : 0;
            D3DSetRes(newX, newY, fullscreen, true, colorBytes);
        }

        // UViewport::Exec SHOT (UEHp3ActorNatives.ViewportExecUpToPlayer): appCreateBitmap's name now; the next finished frame
        // carries it (UE2FinishedFrame.ShotFile) and the frontend writes that frame's pixels there (UEHp3Shot.Bitmap). The original
        // reads the back buffer at the Exec and writes into its current directory (System); the port never writes the install: the
        // directory of the port's user ini when it has one, else the run's save directory.
        public void Shot() => PendingShot = UEHp3Shot.NextName(Boot.UserIniGiven ? Path.GetDirectoryName(Path.GetFullPath(Boot.UserIni)) : Boot.SaveDirOrScratch(), "Shot");
        internal string PendingShot;

        // Original: WinDrv.dll ?Exec@UWindowsViewport@@UAEHPBGAAVFOutputDevice@@@Z [HP3 WinDrv 0x11107bb0], the TEMPSETRES branch [0x1110806b..0x111082a0]
        // SETRES's parse (NewX, NewY, the depth; fullscreen = IsFullscreen() or +0xc0, then 'w' / 'W' -> 0 or 'f' / 'F' -> 1 after
        // the depth's 'x'); the client's (the viewport's Outer) saved size for that mode, WindowedViewportX / Y (+0x6c / +0x70) or
        // FullscreenViewportX / Y (+0x74 / +0x78), is read; NewX and NewY not 0: RenDev->SetRes(this, NewX, NewY, fullscreen,
        // ColorBytes, bSaveSize 0) inside the +0x1a8 counter (EndFullscreen when it fails: the port's does not); then the saved
        // size is written back and the client's SaveConfig(CPF_Config). Taken (1) in every case.
        public void TempSetResExec(string tail)
        {
            static string After(string s)
            {
                int i = s.IndexOf('x');
                if (i < 0) i = s.IndexOf('X');
                return i < 0 ? "" : s[(i + 1)..];
            }
            int newX = UEHp3ActorNatives.AppAtoi(tail);
            string ys = After(tail);
            int newY = UEHp3ActorNatives.AppAtoi(ys);
            string ds = After(ys);
            int depth = UEHp3ActorNatives.AppAtoi(ds);
            bool fullscreen = Fullscreen;
            if (ds.IndexOf('w') >= 0 || ds.IndexOf('W') >= 0) fullscreen = false;
            else if (ds.IndexOf('f') >= 0 || ds.IndexOf('F') >= 0) fullscreen = true;
            int Saved(string k) => UEHp3ActorNatives.AppAtoi(UEHp3Boot.IniKey(Boot.Ini, "WinDrv.WindowsClient", k) ?? "");
            int savedX = Saved(fullscreen ? "FullscreenViewportX" : "WindowedViewportX"), savedY = Saved(fullscreen ? "FullscreenViewportY" : "WindowedViewportY");
            if (newX != 0 && newY != 0) D3DSetRes(newX, newY, fullscreen, false, depth == 16 ? 2 : depth is 24 or 32 ? 4 : 0);
            // the saved size back (unchanged: SetRes without bSaveSize writes none of it), then SaveConfig
            UEHp3Settings.ClientViewportResized(fullscreen, savedX, savedY);
        }

        // Original: WinDrv.dll ?ResizeViewport@UWindowsViewport@@UAEHKHHH@Z [HP3 WinDrv thunk 0x1110100a, body FUN_11106f60]
        // Core's part (NewX given): SizeX (+0x8c) = (NewX + 1) & ~1, SizeY (+0x90) = NewY; BlitFlags (+0x1ac) = the flags & ~0x20;
        // leaving fullscreen: SetMouseCapture(0, 0, 0); fullscreen: SetMouseCapture(1, 1, 0); bWindowsMouseAvailable (+0x3c bit 0) =
        // !fullscreen [0x11107493..]; with a RenDev, not the editor and bSaveSize: a non-zero size goes to the client's
        // WindowedViewportX / Y or FullscreenViewportX / Y, then the client's SaveConfig(CPF_Config) [the tail]. The window's part
        // (styles, MoveWindow (skipped with ShowFlags & 0x200), hot keys, UpdateWindowFrame) is the frontend's; Engine->Audio's
        // viewport is read before and set back only when it changed (nothing here changes it).
        void ResizeViewport(bool fullscreen, int newX, int newY, bool saveSize)
        {
            bool was = Fullscreen;
            int x = (newX + 1) & ~1;
            Boot.BlitFullscreen = fullscreen;
            var (vx, vy) = UEHp3Boot.ViewportSizeFor(fullscreen, x, newY);   // NOT ORIGINAL: the desktop's size when fullscreen
            Boot.AskedViewport = (vx, vy) != (x, newY) ? (x, newY) : null;
            Viewport.Props.Put(UE2GuiViewport.SizeX, vx); Viewport.Props.Put(UE2GuiViewport.SizeY, vy);
            if (!fullscreen && was) SetMouseCapture(false);
            if (fullscreen) SetMouseCapture(true);
            Viewport.Props.Put("bWindowsMouseAvailable", !fullscreen);
            if (saveSize) UEHp3Settings.ClientViewportResized(fullscreen, x, newY);
        }

        // UWindowsViewport::SetMouseCapture(Capture, Clip, FocusOnly 0) [HP3 WinDrv thunk 0x11101082]: +0x1b4 = Capture; the OS
        // cursor (ShowCursor, SetCapture, ClipCursor, SetCursorPos to the client centre) is the frontend's.
        void SetMouseCapture(bool capture) => Boot.MouseCapture = capture;

        // The client's viewport size key (UIntProperty, config): the live client's value (UEHp3Boot.IniKey), a positive integer.
        int ClientSize(string key)
        {
            string v = UEHp3Boot.IniKey(Boot.Ini, "WinDrv.WindowsClient", key);
            return int.TryParse(v?.Trim(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int n) && n > 0 ? n
                : throw new NotSupportedException($"HP3 viewport: [WinDrv.WindowsClient] {key}={v ?? "(absent)"} is not a positive integer");
        }

        // A typed console line (Console.ConsoleCommand -> UInteraction::execConsoleCommand -> Master->Exec): the first viewport's
        // Exec chain (UEHp3ActorNatives.ViewportExec), no viewport: not taken (""). The shipped console opens only with
        // KWVersion.bDebugEnabled (KWConsole.type, default False): hpengine's --hp3-exec check enters here.
        // Original: Engine.dll ?Exec@UInteractionMaster@@QAEHPBGAAVFOutputDevice@@@Z [HP3 0x1042cde0]
        public string ConsoleExec(string cmd)
            => Client.GetProp(UE2GuiViewport.ClientViewports) is List<object> { Count: > 0 } vps && vps[0] is UEObject vp
                ? UEHp3ActorNatives.ViewportExec(Interp, Level, vp, cmd) ?? "" : "";

        // A check's one event (HPEngine --hp3-touch): the named actor's script event Touch(the player's pawn), as the pawn's
        // collision would raise it. Returns what it did.
        public string CheckTouch(string actorName)
        {
            UEObject a = Level.Actors.Find(x => x is not null && !x.Destroyed && string.Equals($"{x.GetProp("Name")}", actorName, StringComparison.OrdinalIgnoreCase));
            if (a is null) return "no actor " + actorName;
            // the controller's Pawn, else (a cutscene holds the hero unpossessed) LevelInfo.PlayerHeroActor
            if (((Viewport.GetProp("Actor") as UEObject)?.GetProp("Pawn") ?? Info.GetProp("PlayerHeroActor")) is not UEObject pawn) return "no player pawn";
            UELifecycle.CallEventArgs(Interp, a, "Touch", new object[] { pawn });
            return $"{a.Class?.Name} {actorName} touched by {pawn.GetProp("Name")}";
        }

        // A check's one event (HPEngine --hp3-trigger): the named actor's script event Trigger(the player's pawn, the player's
        // pawn), as a Trigger actor's event would raise it (runtime_poc's HP3_BOOT_TRIGGER for the product). Returns what it did.
        public string CheckTrigger(string actorName)
        {
            UEObject a = Level.Actors.Find(x => x is not null && !x.Destroyed && string.Equals($"{x.GetProp("Name")}", actorName, StringComparison.OrdinalIgnoreCase));
            if (a is null) return "no actor " + actorName;
            if (((Viewport.GetProp("Actor") as UEObject)?.GetProp("Pawn") ?? Info.GetProp("PlayerHeroActor")) is not UEObject pawn) return "no player pawn";
            UELifecycle.CallEventResult(Interp, a, "Trigger", pawn, pawn);
            return $"{a.Class?.Name} {actorName} triggered by {pawn.GetProp("Name")}";
        }

        // The window's device: GetKeyState by EInputKey name and the DirectInput mouse buffer; from here on UViewport::ReadInput
        // polls UWindowsViewport::UpdateInput(0, dt) before UInput::ReadInput. The client's config: UseJoystick must be False (the
        // DirectInput joystick block is not ported), MouseX/YMultiplier (absent: 0, read as 1.0).
        public void BindInputDevice(Func<string, bool> keyDown, UEInput.DIMouseRead mouse)
        {
            string ini = Boot.Ini;
            if (!string.Equals(UEHp3Boot.IniKey(ini, "WinDrv.WindowsClient", "UseJoystick"), "False", StringComparison.OrdinalIgnoreCase))
                throw new NotSupportedException($"HP3 input: [WinDrv.WindowsClient] UseJoystick is not False in {ini}: the DirectInput joystick block of UpdateInput is not ported");
            float Mult(string k) => UEHp3Boot.IniKey(ini, "WinDrv.WindowsClient", k) is string v ? UEValue.LeadingAtof(v) : 0f;
            UEInput input = Level.Input;
            input.DeviceDown = keyDown;
            input.Hp3Mouse = mouse;
            input.Hp3MouseXMultiplier = Mult("MouseXMultiplier");
            input.Hp3MouseYMultiplier = Mult("MouseYMultiplier");
            Natives.Ticker.UpdateInput = dt => input.UpdateInputHp3(false, CauseInputEvent, dt);
        }

        // IMPROVEMENT, NOT ORIGINAL (D-75 for HP3, UEInput.Hp3Gamepad.cs): the frontend's gamepad state, polled at the DirectInput
        // joystick block's place of UpdateInput; the [HPEngine] keys of the run's System ini.
        public void BindGamepad(UEInput.GamepadRead read)
        {
            Level.Input.InitGamepadHp3(k => UEHp3Boot.IniKey(Boot.Ini, "HPEngine", k), read);
            Level.Input.Hp3Gui = PadGui;
            Level.Input.Hp3PadCursor = PadCursor;
        }
        (UEObject, IUE2GuiScript) PadGui() => (UE2Gui.ActiveController(Master), GuiScript());
        // The pad's menu cursor point as a client point of the OS cursor (the inverse of UE2GuiRegion's WindowsMouseX / Y mapping:
        // x * Scale + OffsetX, y * Scale), for the frontend's device to move its cursor there (it posts the WM_MOUSEMOVE). Seq
        // counts the requests; the frontend executes each new one once.
        public (int Seq, int X, int Y) PadCursorRequest { get; private set; }
        void PadCursor(float x, float y)
        {
            int sx = Viewport.GetI(UE2GuiViewport.SizeX), sy = Viewport.GetI(UE2GuiViewport.SizeY);
            var r = UE2GuiRegion.Of(Master, sx, sy, UE2Gui.InterfaceScale(sy));
            PadCursorRequest = (PadCursorRequest.Seq + 1, (int)(x * r.Scale + r.OffsetX), (int)(y * r.Scale));
        }

        // A check aid (read only; tools/hp3/pad_pages_check.py): the open GUI page's pad targets (UE2Gui.PadTargets) and where a
        // d-pad press from each one's centre goes (UEInput.PickInDirection, the pick of UEInput.GuiNavStep; a slider's Left /
        // Right step it instead: "-"). "page=<class> n=<count>" then per target "<index>:<Name>@(<x>,<y>) U:<i> R:<i> D:<i> L:<i>".
        public string PadGraph()
        {
            var (ctl, script) = PadGui();
            if (ctl is null) return "page=none n=0";
            var t = UE2Gui.PadTargets(ctl, script);
            var sb = new System.Text.StringBuilder($"page={(ctl.GetProp("ActivePage") as UEObject)?.Class?.Name} n={t.Count}");
            for (int i = 0; i < t.Count; i++)
            {
                bool slider = UEInterpreter.ClassIsA(t[i].C.Class, "GUISlider");
                sb.Append($" | {i}:{t[i].C.GetProp("Name")}@({t[i].X:0},{t[i].Y:0})");
                for (int d = 0; d < 4; d++)
                    sb.Append($" {"URDL"[d]}:{(slider && d is 1 or 3 ? -1 : UEInput.PickInDirection(t, t[i].X, t[i].Y, d))}");
            }
            return sb.ToString();
        }

        // LoadMap let this level go (UEHp3Travel.LoadMap; Entry after the start map is up): from here nothing of the session
        // may use it. Marks only, read by the poison check (HP1.Core.UELevelRelease, HPENGINE_TEST_LEVEL_POISON=1).
        internal void Release()
        {
            Interp.ReleasedLevel = Level.ReleasedLevel = Natives.ReleasedLevel = Name;
            frames?.Release(Name);
        }

        // The Core frame owner over this level (made on first use).
        public UEHp3FrameHost Frames => frames ??= new UEHp3FrameHost(Boot.Root, Boot.Reg, Reader, Model, i => i > 0 && Objects.TryGetValue(i, out UEObject fo) ? fo : null,
            Entry ? null : UEHp3Boot.Eliminated(Reader, InActors, ClassOf))
        { SRand = Natives.Ticker.EmitterWorld.SRand, ReachMaterials = ReachMaterials };

        // Before the first drawn tick, after Play: the frame owner, and the viewport's canvas (UViewport's Canvas +0x6c:
        // Engine.Canvas, UCanvas::Init) with the client's ScreenFlashes for the frame's canvas pass; the viewport gets the
        // frame's size. ScreenFlashes is the live client's value at each frame (the scene node reads Client +0x40 per frame):
        // a SET (the Options page, DECISIONS 2026-12-13 "HP3 Options: the hidden settings") takes effect at once.
        UE2ViewportCanvas canvas;
        public void PrepareFrames(int width, int height)
        {
            _ = Frames;
            if (canvas is not null) { canvas.ScreenFlashes = ScreenFlashes(Boot.Ini); return; }
            var reg = Boot.Reg; string ini = Boot.Ini;
            Viewport.Props.Put(UE2GuiViewport.SizeX, width); Viewport.Props.Put(UE2GuiViewport.SizeY, height);
            var cv = new UEObject { Class = reg.Find("Engine", "Canvas") ?? throw new InvalidDataException("no Engine.Canvas class"), Interp = Interp };
            cv.LoadDefaults();
            UE2ScriptCanvas.Root = Boot.Root;
            UE2ScriptCanvas.Init(cv, Viewport);
            var fbDefaults = new UEObject { Class = reg.Find("Engine", "FinalBlend") ?? throw new InvalidDataException("no Engine.FinalBlend class") };
            fbDefaults.LoadDefaults();
            UE2ScriptCanvas.UseFinalBlendDefaults(fbDefaults);
            canvas = new UE2ViewportCanvas
            {
                Interp = Interp,
                Actor = PlayerController,
                Canvas = cv,
                Master = Master,
                GuiScript = GuiScript(),
                ScreenFlashes = ScreenFlashes(ini),
            };
        }

        static bool ScreenFlashes(string ini)
        {
            string flashes = UEHp3Boot.IniKey(ini, "WinDrv.WindowsClient", "ScreenFlashes");
            return string.Equals(flashes, "True", StringComparison.OrdinalIgnoreCase) ? true
                : string.Equals(flashes, "False", StringComparison.OrdinalIgnoreCase) ? false
                : throw new NotSupportedException($"[WinDrv.WindowsClient] ScreenFlashes={flashes ?? "(absent)"} in {ini} is not True/False");
        }

        // The viewport frame of the player after a tick (UGameEngine::Draw: PlayerCalcView, the scene node frame, the canvas pass;
        // with PrecacheOnFlip set its precache branch, which clears it [0x104175ed]).
        public (UE2RenderList Ri, UE2LevelFrame F, string Refused) Draw(int width, int height)
        {
            PrepareFrames(width, height);
            bool precache = PrecacheOnFlip;
            PrecacheOnFlip = false;
            return Frames.Draw(Level, Interp, PlayerController, Info, width, height, canvas, Boot.AskedViewport is (int, int) a && a != (width, height) ? a : null, precache);
        }

        // The viewport's RenDev->PrecacheOnFlip (UD3DRenderDevice +0x48), read by UGameEngine::Draw.
        internal bool PrecacheOnFlip;

        // Original: D3DDrv.dll ?Flush@UD3DRenderDevice@@UAEXPAVUViewport@@@Z [HP3 D3DDrv thunk 0x10001168, body FUN_10012260]
        // Core's part: PrecacheOnFlip (+0x48) = UsePrecaching (+0x40dc, config) [0x100123a1..0x100123aa]. The rest (the
        // device's resource caches, UMaterial::ClearFallbacks) is the frontend's device. Callers: LoadMap of a map but Entry
        // (UGameEngine vtable +0x74 Flush(0) -> UClient::Flush -> each viewport's RenDev Flush), UEngine::Exec FLUSH, SetRes.
        internal void RenDevFlush()
        {
            string dev = UEHp3ActorNatives.RenderDevice;
            if (!string.Equals(dev, "D3DDrv.D3DRenderDevice", StringComparison.OrdinalIgnoreCase))
                throw new NotSupportedException($"RenDev Flush of {dev} is not ported");
            PrecacheOnFlip = UEHp3ActorNatives.SystemIni(dev, "UsePrecaching") switch
            {
                { } v when v.Equals("True", StringComparison.OrdinalIgnoreCase) => true,
                { } v when v.Equals("False", StringComparison.OrdinalIgnoreCase) => false,
                var v => throw new NotSupportedException($"[{dev}] UsePrecaching={v ?? "(absent)"} is not True/False"),
            };
        }
    }

    // The product's HP3 game (hpengine runs it on its Core thread): Entry and the start map booted with the census's body,
    // then one engine tick per call with the player's viewport frame finished for the frontend (UE2FinishedFrame). As the
    // live captures: the game stream starts as a -BENCHMARK run's (seed 0), the inis are the install's Default.ini /
    // DefUser.ini (a first run's copies); the game's saves go to the host's HP3 save directory (none given: not kept). NOT ORIGINAL (D-93 partial port): a native that is not
    // ported returns nothing and its first call is logged (UEHp3PartialNatives).
    public sealed class UEHp3Game
    {
        public readonly UEHp3Boot Boot;
        public UEHp3Map Map { get; internal set; }   // GLevel's map: a travel replaces it (UEHp3Travel)
        public int Ticks;
        UEHp3Game(UEHp3Boot boot, UEHp3Map map) { Boot = boot; Map = map; }
        // UGameEngine::LastURL (+0x14c); the first viewport's TravelURL (+300), TravelType (+0x128), bTravelItems (+0x138)
        // (UGameEngine::SetClientTravel); GLog; PresentLoading: the host presents LoadMap's PaintProgress frame at once (the
        // window's loading screen), null: not presented.
        public UEUrl LastUrl;
        internal string ViewportTravelUrl = ""; internal int ViewportTravelType; internal bool ViewportTravelItems;
        public Action<string> Log;
        public Action<UE2FinishedFrame> PresentLoading;
        // PresentAudio: the host takes Engine->Audio's OpenAL calls made so far in this tick and the span its clock advanced
        // (UEHp3Audio.Drain) at once: LoadMap's after the loading frame's Audio->SetViewport, so the window's output plays the
        // sources that SetViewport left (not the old level's) while the level loads. Null: drained at the tick's end only.
        public Action<(UEALAudio.Command[] Calls, double Dt)> PresentAudio;

        void Bind(UEHp3Map m)
        {
            m.TravelTick = dt => UEHp3Travel.EngineTick(this, dt);
            // Original: Engine.dll ?SetClientTravel@UGameEngine@@UAEXPAVUPlayer@@PBGHW4ETravelType@@@Z [HP3 thunk 0x1030d5f3, body 0x104189e0]
            m.Level.SetClientTravel = (url, items, type) => { ViewportTravelUrl = url; ViewportTravelItems = items; ViewportTravelType = type; };
        }
        internal UE2FinishedFrame Frame(UEHp3Map m, string label) => FrameAtViewportSize(m, label);

        // The viewport's frame at its size now (SizeX / SizeY: ResizeViewport's, UEHp3Map.ToggleFullscreen); the finished frame
        // carries that size for the frontend's device.
        static readonly int WatchTick = UEHp3AllocWatch.Site("EngineTick"), WatchFrame = UEHp3AllocWatch.Site("FrameBuild");   // EngineTick holds FrameBuild
        static UE2FinishedFrame FrameAtViewportSize(UEHp3Map m, string label)
        {
            using var watch = UEHp3AllocWatch.Enter(WatchFrame);
            int w = m.SizeX, h = m.SizeY;
            var (ri, f, refused) = m.Draw(w, h);
            var frame = m.Frames.Finish($"{m.Name} {label}", ri, f, refused);
            frame.Width = w; frame.Height = h;
            frame.ShotFile = m.PendingShot; m.PendingShot = null;
            return frame;
        }

        // width x height: the viewport's size (UE2GuiViewport SizeX / SizeY, the window's).
        // userIni: the port's user ini (null: the install's DefUser.ini, read only). saveDir: the port's HP3 save directory
        // (HPEngine: beside the user ini, or --hp3-savedir), null: none kept (UEHp3Boot.SaveDir).
        // asked: the startup mode's size when the viewport differs from it (UEHp3Boot.AskedViewport; null: the same).
        public static UEHp3Game Start(string root, string map, Action<string> log, int width, int height, string userIni = null, string saveDir = null, (int W, int H)? asked = null)
        {
            var boot = new UEHp3Boot(root, null, userIni) { SaveDir = saveDir, AskedViewport = asked is (int, int) a && a != (width, height) ? a : null };
            UE2Gui.InterfaceScaleOn = true;   // NOT ORIGINAL (D-44 Interface Size): the product's canvas and GUI at screen / scale
            UE2Gui.GuiRegionOn = true;   // NOT ORIGINAL (DECISIONS 2026-12-12 "HP3 display"): the GUI in the 4:3 region of a wide screen
            UE2Canvas.SmoothText = true;   // NOT ORIGINAL (DECISIONS 2026-12-13 "HP3 text in the bundled font"): text drawn smooth in the bundled font
            UENativeFonts.WarmFrom(UE2Gui.InterfaceScale(height), aliased: false);   // the letters SmoothText draws, ahead of the first page
            Action<string, string> first = (fn, ctx) => log($"[HP3] not ported, returns nothing: {fn} ({ctx})");
            UEHp3Map entry = boot.Load(boot.MapPath("Entry"), "Entry", true, boot.RandAfterEntry);
            entry.Natives.OnFirstUnported = first;
            entry.Play();
            entry.FinishEntry(false);
            HP1.Core.UEGapJournal.Level(map, "start map");
            UEHp3Map m = boot.Load(boot.MapPath(map), map, false, boot.RandAfterEntry);
            m.Natives.OnFirstUnported = first;
            m.Level.Log = s => log("[HP3] log: " + s);
            UE2Gui.Warn = s => log("[HP3] log: " + s);
            m.Viewport.Props.Put(UE2GuiViewport.SizeX, width); m.Viewport.Props.Put(UE2GuiViewport.SizeY, height);
            m.Play();
            entry.Release();   // the port keeps nothing of Entry past here (the original's GEntry stays up, unused by a standalone game)
            m.PrepareFrames(width, height);
            // UGameEngine::Init's Browse of the start URL: FURL::StaticInit's [URL] defaults, LastURL the start map's
            UEUrl.StaticInit(k => UEHp3Boot.IniKey(boot.Ini, "URL", k));
            m.Level.Url = UEUrl.Parse(null, map, UEUrl.Absolute);
            var g = new UEHp3Game(boot, m) { LastUrl = m.Level.Url.Copy(), Log = log };
            g.Bind(m);
            return g;
        }

        // NOT ORIGINAL, render scheduling only (UE2FrameRecycle): the frontend's message, run on the Core thread before a tick: it
        // holds no finished frame with a sequence number below `before`, so Core may reuse the buffers those frames carried.
        public void FramesReleased(long before) => HP1.UEScript.Render.UE2FrameRecycle.Released(before);

        // One UGameEngine::Tick; its viewport frame finished (at the viewport's size), or null when the tick returned before drawing.
        public UE2FinishedFrame Tick(float dt)
        {
            UEHp3Map before = Map;
            int width = before.SizeX, height = before.SizeY;
            UE2FinishedFrame frame = null;
            // NOT ORIGINAL, allocation only: the tick's working arrays (UE2TickScratch) are the next tick's again
            bool scratch = HP1.UEScript.Render.UE2TickScratch.Begin();
            try { using var watch = UEHp3AllocWatch.Enter(WatchTick); Map.EngineTick(dt, null, () => frame = FrameAtViewportSize(Map, $"tick {Ticks}")); }
            finally { HP1.UEScript.Render.UE2TickScratch.End(scratch); }
            Ticks++;
            if (!ReferenceEquals(before, Map))
            {
                if (!ReferenceEquals(before.Viewport, Map.Viewport)) { Map.Viewport.Props.Put(UE2GuiViewport.SizeX, width); Map.Viewport.Props.Put(UE2GuiViewport.SizeY, height); }
                Map.PrepareFrames(Map.SizeX, Map.SizeY);
                Bind(Map);
            }
            return frame;
        }
    }
}
