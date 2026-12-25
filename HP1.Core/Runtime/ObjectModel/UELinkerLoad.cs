using System;
using System.Collections.Generic;
using System.IO;
using HP1.UEScript;
using UELib.Core;

namespace HP1.Core
{
    // ── D-79-a: THE ORDER IN WHICH THE ORIGINAL CREATES OBJECTS (ULinkerLoad over the shipped packages) ──
    //
    // The DrawFrame sprite sort keys a class run by its UClass address, and the address follows the moment
    // StaticConstructObject allocated the class (UEClassRegistry.SpriteSortKey). That moment is set by the linker:
    //   IndexToObject (index > 0 -> CreateExport, < 0 -> CreateImport, 0 -> NULL)            [HP1 Core 0x1014aa60]
    //   CreateImport: the verified source export is created through ITS linker                [HP1 Core 0x1014a990]
    //   CreateExport: LoadClass = IndexToObject(ClassIndex) (NULL -> UClass), Preload(LoadClass), the outer by
    //     IndexToObject(PackageIndex), construct + SetLinker + GObjLoaded.AddItem, then a struct's SuperField by
    //     IndexToObject(SuperIndex)                                                           [HP1 Core 0x1014a6e0]
    //   Preload: a struct preloads its SuperField first, then the object serializes itself    [HP1 Core 0x1014a400]
    //   EndLoad: preloads GObjLoaded in order, re-sorting the rest whenever it grew           [HP1 Core 0x1015f440]
    // Every object reference a Serialize reads goes through IndexToObject, so serializing creates what it names:
    // a class's own bytecode (SerializeExpr), then UStruct::Link preloads each child in Children/Next order, then
    // UClass::Serialize reads Dependencies, ClassWithin and the defaults. This class replays exactly that walk over the
    // packages' tables and bytes and reports each class export at its CreateExport.
    //
    // Native tails (D-79-a rest): the reference-reading tails are walked — ULevel (Model, ReachSpecs, the +0x100 object,
    // TextBlocks, then Preload(Model)), UModel (surf Texture/Actor, ZoneActor, Polys + Preload(Polys), Lights), UPolys
    // (Actor, Texture), UFont (page Textures), USkeletalMesh (DefaultAnimation). Every other native body of the shipped
    // classes reads no object (UTexture, UFireTexture, UPalette, USound, UMusic, UAnimation, UMesh, ULodMesh, UPrimitive,
    // UTextBuffer: no FArchive operator<<(UObject*&) call in their bodies or callees), so it can create nothing.
    // LoadConfig cannot create an object: UObjectProperty/UClassProperty::ImportText call StaticFindObject only
    // [HP1 Core 0x1016e790] [HP2 0x10171c00]. Startup before Entry: UEngine::Init loads nothing; UGameEngine::Init loads
    // ViewportManager and Render before Entry (both games). Premise left: linkers are ordered by creation in EndLoad's sort,
    // the original orders them by ULinkerLoad address. Live probe 2026-11-27 (6 maps): the addresses come from HP.exe's
    // FMallocWindows [HP1 HP.exe 0x10902f30], a best-fit free-list heap over every size (freed chunks split and reused,
    // a miss VirtualAllocs a new region), so they follow the whole process's allocation history, not creation (53-68
    // inversions of ~700 linker pairs per map). Not portable; creation order kept (DECISIONS 2026-11-27 D-79-a).
    // HP1 and HP2: every linker body is identical between the games except SerializeExpr (two tokens, below).
    //
    // ── HP3 (UE2, package version 129): THE OBJECTS A LOAD CREATES AND THE ORDER OF THEIR PostLoad ──
    // What the walk is for in HP3: UParticleEmitter::PostLoad draws from the game rand stream, so which emitter objects a
    // load creates, and in which order EndLoad PostLoads them, is game state (Observed / PostLoad below). The linker
    // bodies were read in the HP3 Core.dll (decompile + disassembly); the differences from HP1/HP2 are HP3 branches at
    // the line that differs:
    //   CreateExport [HP3 Core 0x101312e0]: a LoadClass that does not resolve (ClassIndex != 0) creates nothing; the
    //     excluded class names are hardcoded FNames 0xa2 Camera and 0xa3 PlayerInput (AllocateNameEntry 0x1013b758..);
    //     a class object is Bound after its SuperField is set (no load).
    //   CreateImport [HP3 Core 0x10131570]: an import VerifyImport resolved in memory (StaticFindObject of an intrinsic
    //     class with no export in its package file, 0x10130be0) is that native object.
    //   EndLoad [HP3 Core 0x101425c0]: NO sort (its calls: Realloc, memcpy, Logf, Preload, ConditionalPostLoad). It moves
    //     GObjLoaded to a local array, Preloads the array from index 0 while GObjLoaded keeps growing, then
    //     ConditionalPostLoads the whole array in order; repeated while a PostLoad loaded more. So PostLoad order is
    //     CreateExport order, and linker order plays no part.
    //   UObject::Serialize [HP3 0x10140640]: the state frame reads its code offset only when Node is set.
    //   UStruct::Serialize [HP3 0x1011b960]: one more object after FriendlyName above version 0x77; Link [HP3 0x1011f6e0]
    //     also runs each property's Link: UArrayProperty Preloads and Links Inner, UMapProperty Key and Value,
    //     UStructProperty Preloads Struct [HP3 0x1014f380, 0x1014f580, 0x1014f720].
    //   UClass::Serialize [HP3 0x1011ecf0]: a name array above version 0x62 before the defaults.
    //   SerializeExpr [HP3 0x1011bf50]: the UE2 token set. Tagged properties: UETaggedProperties (the judged HP3 reader).
    //   UGameEngine::LoadMap [HP3 Engine 0x1041c7f0]: StaticLoadObject(ULevel, "MyLevel", LOAD_Verify), ResetLoaders,
    //     StaticLoadObject(ULevel, "MyLevel"); no LevelInfo0 load. Later StaticLoadClass of the GameInfo class.
    // No other load starts inside a load: the only callers of StaticLoadObject / StaticLoadClass / LoadPackage are
    // Core's execDynamicLoadObject, StaticLoadClass and UObjectProperty::ImportText (0x101501f4, only for the
    // Class'Path' text form, which no shipped ini or int file holds), Engine's UViewport, UCanvas::Init, UEngine::Init /
    // InitAudio, UGameEngine::Init / LoadMap, SpawnPlayActor, Listen, Exec, FStatGraph and the net driver, GUI's
    // execGetFont and one style body; none in KWGame.dll or Fire.dll, none in a Serialize or PostLoad. The only caller
    // of ConditionalPostLoad besides EndLoad is UClass::PostLoad (its super class).
    // STERILE LINKERS ARE NOT WALKED. An object reference read through a linker resolves to an export of that package
    // or, by its import table, of a package it imports. A package from which no package holding an Observed export is
    // reachable over the import tables (Fertile below, computed from the shipped tables) can therefore create no
    // Observed object, and with no sort in EndLoad the objects it creates do not move the others in the PostLoad
    // order. Shipped: only HGame.u and the 33 maps that import it are fertile.
    // Native tails of fertile packages (SerializeNativeHp3): every Serialize body that reads past the tagged properties
    // is walked to the export's SerialSize, each object reference through IndexToObject in the body's order: ULevel,
    // UModel (+ Preload(Polys) [Engine 0x1044f59f]), UPolys, UStaticMesh, UStaticMeshInstance, ATerrainInfo,
    // UTerrainSector, UVertMesh (ULodMesh), UFont, UConvexVolume, UTexture (also Cubemap and Fire's WetTexture, whose
    // vtable slot is UTexture::Serialize), UPalette. An export of any other class with bytes after its tags stops the
    // walk. None of these bodies draws a random number or creates an object: the direct-call closure of each
    // (disassembly, every body reachable by call/jmp from the entry) imports no rand, appRand, appFrand, GetRand,
    // StaticConstructObject, StaticAllocateObject, StaticLoadObject/Class or LoadPackage; their only indirect calls
    // are the archive's own slots (0x04 bytes, 0x10 Preload, 0x18 object, 0x1c name, lazy-loader attach).
    public sealed class UELinkerSim
    {
        const uint RF_Public = 0x4, RF_HasStack = 0x02000000, RF_Native = 0x04000000;
        // The game's load context (ULinker::ULinker, Core.dll.c:15607..15622): GIsClient | GIsServer.
        const uint Context = 0x00010000 | 0x00020000;
        const string CameraName = "Camera";   // hardcoded FName 56 ([0x1023a8f8]+0xe0), CreateExport 0x1014a7ad..0x1014a7d2
        const string PlayerInputName = "PlayerInput";   // HP3: hardcoded FNames 0xa2 Camera, 0xa3 PlayerInput (CreateExport 0x10131377..0x1013138d)

        sealed class Linker
        {
            public string Name, Path;
            public int Seq, Ver;
            public string[] Names;
            public bool[] NameIsNone;
            public Exp[] Exports;
            public Imp[] Imports;
            public byte[] Data;          // HP3: the file's bytes
            public int Fertile;          // HP3: 0 unknown, 1 yes, 2 no
            // Port (CPU only): the exports of a name, in table order, indexed at the first question (FindExportIndex)
            Dictionary<string, List<int>> _named;
            public List<int> Named(string name)
            {
                if (_named is null)
                {
                    _named = new(StringComparer.OrdinalIgnoreCase);
                    for (int k = 0; k < Exports.Length; k++) if (_named.TryGetValue(Exports[k].Name, out var at)) at.Add(k); else _named[Exports[k].Name] = new() { k };
                }
                return _named.GetValueOrDefault(name) ?? NoExports;
            }
            static readonly List<int> NoExports = new();   // read only
        }
        sealed class Exp
        {
            public Linker L; public int Index;
            public int ClassIndex, SuperIndex, PackageIndex, NameIndex, Size, Offset;
            public uint Flags;
            public bool Created, NeedLoad;
            public Exp Super, Next, Children;
            public bool NeedPostLoad;    // HP3: RF_NeedPostLoad
            public Exp PropA, PropB;     // HP3: a property's Inner / Struct / Key, and Value (their Link Preloads them)
            public string Name => L.Names[NameIndex];
        }
        sealed class Imp
        {
            public int ClassPackage, ClassName, PackageIndex, ObjectName;
            public bool Verified;
            public Linker Src; public int SrcIndex = -1;
            public Exp Native;           // HP3: the intrinsic object the import resolved to in memory
        }

        readonly string _root;
        readonly Dictionary<string, Linker> _linkers = new(StringComparer.OrdinalIgnoreCase);
        int _nextSeq;
        readonly List<Exp> _loaded = new();      // GObjLoaded
        int _beginLoad;
        Exp _last;                               // DAT_10245e54: the last object EndLoad preloaded

        // Class exports in CreateExport order (package, name, RF_Native).
        public readonly List<(string Package, string Name, bool Native)> Created = new();
        public event Action<string, string, bool> ClassCreated;
        public int TopLevelLoads { get; private set; }

        public UELinkerSim(string gameRoot) => _root = gameRoot;

        static bool Hp3 => UEGameProfile.Current.Game == UEEdition.Game.HP3;

        // ── HP3: what the walk reports ──────────────────────────────────────
        // Observed(class package, class name): the classes whose objects are reported; a package that can reach none is
        // not walked. PostLoad(package, export index from 1, object path, class name): EndLoad's ConditionalPostLoad of
        // an observed object, in the original's order.
        public Func<string, string, bool> Observed;
        public event Action<string, int, string, string> PostLoad;
        // Which branches of the HP3 walk ran (the check prints them).
        public readonly Dictionary<string, int> Branches = new(StringComparer.Ordinal);
        void Hit(string b) => Branches[b] = Branches.GetValueOrDefault(b) + 1;

        // Original: Core.dll ?StaticLoadClass@UObject@@SAPAVUClass@@PAV2@PAV1@PBG2KPAVUPackageMap@@@Z [HP3 0x1014a3e0] (StaticLoadObject of a UClass, call at 0x1014a446)
        public void StaticLoadClass(string package, string name) => StaticLoadObject(package, name, "Class");

        string PathOf(Exp e)
        {
            string s = e.Name;
            for (int o = e.PackageIndex; o > 0; o = e.L.Exports[o - 1].PackageIndex) s = e.L.Exports[o - 1].Name + "." + s;
            return e.L.Name + "." + s;
        }

        bool IsObserved(Exp e) => Observed is not null && e.ClassIndex != 0 && Observed(ExportClassPackage(e.L, e), ExportClassName(e.L, e));

        // A package is fertile when it, or a package reachable from it over the import tables (which have cycles:
        // Engine.u imports texture packages that import Engine), holds an export of an observed class.
        bool Fertile(Linker l)
        {
            if (l.Fertile != 0) return l.Fertile == 1;
            var seen = new HashSet<Linker> { l };
            var queue = new Queue<Linker>();
            queue.Enqueue(l);
            bool f = false;
            while (!f && queue.Count > 0)
            {
                Linker x = queue.Dequeue();
                if (x.Fertile == 2) continue;
                var classes = new HashSet<int>();
                foreach (Exp e in x.Exports)
                    if (e.ClassIndex != 0 && classes.Add(e.ClassIndex) && IsObserved(e)) { f = true; break; }
                if (f || x.Fertile == 1) { f = true; break; }
                foreach (Imp imp in x.Imports)
                    if (imp.PackageIndex == 0 && !x.NameIsNone[imp.ObjectName] && GetLinker(x.Names[imp.ObjectName]) is { } il && seen.Add(il)) queue.Enqueue(il);
            }
            l.Fertile = f ? 1 : 2;
            if (!f) foreach (Linker x in seen) x.Fertile = 2;   // what a sterile package reaches is sterile
            return f;
        }

        // ── top-level loads ──────────────────────────────────────────────
        // UObject::StaticLoadObject: BeginLoad, GetPackageLinker, Linker->Create (FindExportIndex + CreateExport), EndLoad.
        // Original: Core.dll ?StaticLoadObject@UObject@@SAPAV1@PAVUClass@@PAV1@PBG2KPAVUPackageMap@@@Z [HP1 0x1015ec70, Core.dll.c:124215] [HP2 0x10162040, identical]
        public void StaticLoadObject(string package, string objectName, string className = null)
        {
            // HP3 StaticLoadObject's catch [Core 0x10149fa1..0x1014a05d]: a failed load from a package that is a key of
            // GObjPackageRemap is retried in the mapped packages. StaticInit [0x10148b3d] adds one pair, UnrealI ->
            // UnrealShare, and nothing else writes the map; no shipped package has that name.
            if (Hp3 && NameEq(package, "UnrealI")) throw new NotSupportedException("HP3 linker: a load from package UnrealI (GObjPackageRemap retries it in UnrealShare; not ported)");
            TopLevelLoads++;
            _beginLoad++;
            Linker l = GetLinker(package);
            if (l is not null)
            {
                int i = FindExportIndex(l, objectName, className);
                if (i >= 0 && CreateExport(l, i) is { } root && RecordRefs) (_inMapLoad || _mapLoads == 0 ? _heldRoots : _playRoots).Add(root);
            }
            EndLoad();
        }

        // ── THE LEVEL'S REACH (HP1/HP2; DECISIONS 2026-12-24 "Rule 3, stage 2") ──────────────
        // NOT ORIGINAL in purpose (the port's own preparation, render scheduling and caches only): which objects of the
        // given classes the loads so far hold for the level that is up. The original needs no such list: its objects are
        // loaded when the walk creates them, and URender::Precache [HP1 Render 0x10b1d900] then takes every loaded
        // UTexture. The port reads a resource at its first use instead, so this names the same set ahead of use.
        // The set: everything reachable over the references the walk read (each object's Serialize, its class, outer and
        // SuperField) from the loads' own objects - the startup loads and Entry (held by the engine), the current map's
        // two loads, and the loads made since (a class loaded in play). What an earlier map alone referenced is left
        // out, as LoadMap's CollectGarbage purges it in the original; a later use of such an object is a counted miss,
        // never an error. RecordRefs must be set before the first load.
        public bool RecordRefs;
        readonly List<Exp> _heldRoots = new(), _mapRoots = new(), _playRoots = new();
        bool _inMapLoad; int _mapLoads;

        // Who holds the reference to a listed object, as far as the walk shows it: the class whose defaults or script
        // read it (a struct-like export's enclosing class) or, for any other object, that object's class.
        // ActorScript: an Actor class's function or state names it (script sets it on an actor or a particle in play); Actor: its
        // class defaults or an actor object hold it.
        [Flags] public enum ReachUse { None = 0, Actor = 1, Hud = 2, Font = 4, Other = 8, ActorScript = 16 }

        // usesFor: the classes whose objects get a ReachUse (null: none; the referrer's class is walked for those only)
        public List<(string Path, string Class, ReachUse Use)> Reach(Func<string, bool> wanted, Func<string, bool> usesFor = null)
        {
            var found = new List<(string, string, ReachUse)>();
            foreach (var (path, cls, use, _, _, _) in ReachExports(wanted, usesFor)) found.Add((path, cls, use));
            return found;
        }

        // The same with each object's place: its package file and export index (from 1). HP3: a package the walk does not
        // enter (a sterile one, the header) gives the objects the walked ones reference and no further.
        public List<(string Path, string Class, ReachUse Use, string File, int Export, string ClassPackage)> ReachExports(Func<string, bool> wanted, Func<string, bool> usesFor = null)
        {
            var hasUse = new Dictionary<Exp, bool>();
            var found = new List<(string, string, ReachUse, string, int, string)>();
            if (!RecordRefs) return found;
            var marked = new HashSet<Exp>();
            var work = new Stack<Exp>();
            var uses = new Dictionary<Exp, ReachUse>();
            var useOf = new Dictionary<Exp, ReachUse>();
            // the class that owns a referrer: a class itself, the class around a function / state / property / struct,
            // otherwise the object's own class
            ReachUse UseOf(Exp from)
            {
                Exp cls = from;
                bool code = false;
                if (from.ClassIndex != 0)
                {
                    string cn = ExportClassName(from.L, from);
                    if (NameEq(cn, "Font")) return ReachUse.Font;   // an intrinsic class: no export to walk to
                    code = NameEq(cn, "Function") || NameEq(cn, "State");
                    if (IsStructClass(cn) || cn.EndsWith("Property", StringComparison.Ordinal) || cn is "Const" or "Enum")
                        for (cls = Static(from.L, from.PackageIndex); cls is not null && cls.Index >= 0 && cls.ClassIndex != 0; cls = Static(cls.L, cls.PackageIndex)) { }
                    else cls = Static(from.L, from.ClassIndex);
                }
                if (cls is null || cls.Index < 0) return ReachUse.None;
                ReachUse Of(ReachUse of) => code && of == ReachUse.Actor ? ReachUse.ActorScript : of;
                if (useOf.TryGetValue(cls, out ReachUse u)) return Of(u);
                bool actor = false, hud = false, font = false, other = false;
                int depth = 0;
                for (Exp c = cls; c is not null && c.Index >= 0 && depth < 64; c = c.Super ?? Static(c.L, c.SuperIndex), depth++)
                {
                    string n = c.Name;
                    if (NameEq(n, "Actor")) actor = true;
                    else if (NameEq(n, "HUD")) hud = true;
                    else if (NameEq(n, "Font")) font = true;
                    else if (NameEq(n, "Bitmap") || NameEq(n, "Primitive") || NameEq(n, "Level") || NameEq(n, "Polys") || NameEq(n, "Palette")) other = true;
                }
                u = font ? ReachUse.Font : hud ? ReachUse.Hud : actor ? ReachUse.Actor : other ? ReachUse.None : ReachUse.Other;
                return Of(useOf[cls] = u);
            }
            void Mark(Exp e, Exp from)
            {
                if (e is null || e.Index < 0 || !(e.Created || Hp3 && e.L.Fertile == 2)) return;
                if (from is not null && usesFor is not null)
                {
                    if (!hasUse.TryGetValue(e, out bool u)) hasUse[e] = u = usesFor(ExportClassName(e.L, e));
                    if (u) uses[e] = uses.GetValueOrDefault(e) | UseOf(from);
                }
                if (marked.Add(e)) work.Push(e);
            }
            foreach (Exp e in _heldRoots) Mark(e, null);
            foreach (Exp e in _mapRoots) Mark(e, null);
            foreach (Exp e in _playRoots) Mark(e, null);
            while (work.Count > 0)
            {
                Exp e = work.Pop();
                Mark(Static(e.L, e.ClassIndex), null); Mark(Static(e.L, e.PackageIndex), null); Mark(e.Super, null);
                if (_refs.TryGetValue(e, out var rs)) foreach (Exp t in rs) Mark(t, e);
            }
            foreach (Exp e in marked)
            {
                string cls = ExportClassName(e.L, e);
                if (wanted(cls)) found.Add((PathOf(e), cls, uses.GetValueOrDefault(e), e.L.Path, e.Index + 1, ExportClassPackage(e.L, e)));
            }
            found.Sort(static (x, y) => string.CompareOrdinal(x.Item1, y.Item1));
            return found;
        }

        // UGameEngine::LoadMap [HP1 Engine FUN_1039c130]: StaticLoadObject(ULevel, "MyLevel", LOAD_Verify) only verifies
        // the linker (Engine.dll.c:246642), the old level's loaders are reset, then StaticLoadObject(ALevelInfo,
        // "LevelInfo0") (246695) and StaticLoadObject(ULevel, "MyLevel") (246776).
        // Original: not exported: FUN_1039c130 [HP1 Engine 0x1039c130] (UGameEngine::LoadMap; the u_MyLevel / LevelInfo0 StaticLoadObject calls) [HP2 ?LoadMap@UGameEngine@@ 0x103a5430: the same MyLevel LOAD_Verify / ResetLoaders / LevelInfo0 / MyLevel calls at 0x103a5a20, 0x103a5b2c, 0x103a5c64, 0x103a5d26; the body differs elsewhere (no DrawLevelInfo, the push save)]
        public void LoadMap(string mapPath)
        {
            string name = Path.GetFileNameWithoutExtension(mapPath);
            foreach (var kv in new List<KeyValuePair<string, Linker>>(_linkers))
                if (kv.Value.Path is { } p && p.EndsWith(".unr", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(kv.Key, "Entry", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(kv.Key, name, StringComparison.OrdinalIgnoreCase))
                    _linkers.Remove(kv.Key);    // ResetLoaders(old level) (246663)
            GetLinker(name, mapPath);
            bool entry = string.Equals(name, "Entry", StringComparison.OrdinalIgnoreCase);
            if (RecordRefs && !(entry && _mapLoads == 0)) { _mapRoots.Clear(); _playRoots.Clear(); }
            _inMapLoad = true;
            int held = _heldRoots.Count;
            try
            {
                if (!Hp3) StaticLoadObject(name, "LevelInfo0", "LevelInfo");   // HP3 [Engine 0x1041ca7e, 0x1041cd99]: MyLevel only
                StaticLoadObject(name, "MyLevel", "Level");
            }
            finally { _inMapLoad = false; }
            if (RecordRefs && !(entry && _mapLoads == 0)) { _mapRoots.AddRange(_heldRoots.GetRange(held, _heldRoots.Count - held)); _heldRoots.RemoveRange(held, _heldRoots.Count - held); }
            _mapLoads++;
        }

        // A level travel to the map that is up (UEHp3Boot.Load with a carried session): LoadMap's ResetLoaders of the old level
        // and the purge of its objects; its package is read and made anew.
        public void ForgetPackage(string package) => _linkers.Remove(package);
        // NOT ORIGINAL in what it may add (owed: a live probe): a level travel's LoadMap takes the objects CollectGarbageCheck does
        // not show reachable as purged (that set is a superset of the purge); a later load makes them, and PostLoads the observed
        // ones, again. The boot keeps the refusal (false).
        public bool PurgeUnreached;
        public event Action<string> Recreated;

        public bool IsCreated(string package, string className)
        {
            if (!_linkers.TryGetValue(package ?? "", out Linker l)) return false;
            int i = FindExportIndex(l, className, "Class");
            return i >= 0 && l.Exports[i].Created;
        }

        // ── linkers ─────────────────────────────────────────────────────
        // UObject::GetPackageLinker: one linker per package name; its constructor reads the tables and Verify()s every
        // import in table order (0x1014931d..0x1014932f -> VerifyImport).
        // Original: Core.dll ?GetPackageLinker@UObject@@SAPAVULinkerLoad@@PAV1@PBGKPAVUPackageMap@@PAVFGuid@@@Z [HP1 0x1015e440, Core.dll.c:124023] [HP2 0x10161810, identical]; ULinkerLoad constructor [HP1 0x10148980] [HP2 0x1014a210: stack frame size and the export-hash register allocation only]; Verify [HP1 0x10149280] [HP2 0x1014ab10, identical]
        Linker GetLinker(string package, string path = null)
        {
            if (string.IsNullOrEmpty(package)) return null;
            if (_linkers.TryGetValue(package, out Linker l)) return l;
            path ??= UEInstallPath.PackageFile(_root, package);
            if (path is null || !File.Exists(path)) return null;
            l = ReadTables(package, path);
            l.Seq = _nextSeq++;
            _linkers[package] = l;
            for (int i = 0; i < l.Imports.Length; i++) VerifyImport(l, i);
            return l;
        }

        static Linker ReadTables(string package, string path)
        {
            using var f = new BinaryReader(File.OpenRead(path));
            if (f.ReadUInt32() != 0x9e2a83c1) throw new InvalidDataException("not an Unreal package: " + path);
            var l = new Linker { Name = package, Path = path, Ver = f.ReadUInt16() };
            f.ReadUInt16(); f.ReadUInt32();
            int nameCount = f.ReadInt32(), nameOffset = f.ReadInt32();
            int exportCount = f.ReadInt32(), exportOffset = f.ReadInt32();
            int importCount = f.ReadInt32(), importOffset = f.ReadInt32();
            f.BaseStream.Position = nameOffset;
            l.Names = new string[nameCount]; l.NameIsNone = new bool[nameCount];
            for (int i = 0; i < nameCount; i++)
            {
                string s;
                if (l.Ver < 64) { var sb = new System.Text.StringBuilder(); for (byte c; (c = f.ReadByte()) != 0;) sb.Append((char)c); s = sb.ToString(); }
                else { int n = Compact(f); var bytes = f.ReadBytes(n); s = System.Text.Encoding.Latin1.GetString(bytes, 0, Math.Max(0, n - 1)); }
                uint flags = f.ReadUInt32();
                l.Names[i] = s;
                // A name whose flags miss the context is NAME_None in this package (ULinkerLoad constructor, 0x10148e22).
                l.NameIsNone[i] = string.Equals(s, "None", StringComparison.OrdinalIgnoreCase) || (flags & Context) == 0;
            }
            f.BaseStream.Position = exportOffset;
            l.Exports = new Exp[exportCount];
            for (int i = 0; i < exportCount; i++)
            {
                var e = new Exp { L = l, Index = i, ClassIndex = Compact(f), SuperIndex = Compact(f), PackageIndex = f.ReadInt32(), NameIndex = Compact(f), Flags = f.ReadUInt32() };
                e.Size = Compact(f); e.Offset = e.Size > 0 ? Compact(f) : 0;
                l.Exports[i] = e;
            }
            f.BaseStream.Position = importOffset;
            l.Imports = new Imp[importCount];
            for (int i = 0; i < importCount; i++)
                l.Imports[i] = new Imp { ClassPackage = Compact(f), ClassName = Compact(f), PackageIndex = f.ReadInt32(), ObjectName = Compact(f) };
            return l;
        }

        static int Compact(BinaryReader f)
        {
            int b0 = f.ReadByte(), v = b0 & 0x3f;
            if ((b0 & 0x40) != 0)
                for (int k = 0, shift = 6; k < 4; k++, shift += 7) { int b = f.ReadByte(); v |= (b & 0x7f) << shift; if ((b & 0x80) == 0) break; }
            return (b0 & 0x80) != 0 ? -v : v;
        }

        static bool NameEq(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        string ExportClassName(Linker l, Exp e)
            => e.ClassIndex < 0 ? l.Names[l.Imports[-e.ClassIndex - 1].ObjectName] : e.ClassIndex == 0 ? "Class" : l.Exports[e.ClassIndex - 1].Name;
        string ExportClassPackage(Linker l, Exp e)
        {
            if (e.ClassIndex == 0) return "Core";
            if (e.ClassIndex > 0) return l.Name;
            int o = l.Imports[-e.ClassIndex - 1].PackageIndex;
            return o < 0 ? l.Names[l.Imports[-o - 1].ObjectName] : l.Name;
        }

        // ULinkerLoad::VerifyImport [HP1 Core FUN_10149590, Core.dll.c:111660-111900]: a package import gets its
        // linker; any other resolves its outer first, then the source export by object name, class name, class package
        // and outer (Export.PackageIndex == Outer.SourceIndex + 1, or 0), RF_Public; `Mesh` retried as `LodMesh`.
        // The hash chain is built head-first in export order, so the LAST matching export wins (UEClassRegistry).
        // Original: not exported: FUN_10149590 [HP1 Core 0x10149590] (ULinkerLoad::VerifyImport; thunk 0x101021bc, UnwindF string) [HP2 0x1014ae20, identical; callee of Verify]
        void VerifyImport(Linker l, int i)
        {
            Imp imp = l.Imports[i];
            if (imp.Verified) return;
            imp.Verified = true;
            if (l.NameIsNone[imp.ClassPackage] || l.NameIsNone[imp.ClassName] || l.NameIsNone[imp.ObjectName]) return;
            Imp outer = null;
            if (imp.PackageIndex == 0) { imp.Src = GetLinker(l.Names[imp.ObjectName]); return; }
            if (imp.PackageIndex > 0) return;
            VerifyImport(l, -imp.PackageIndex - 1);
            outer = l.Imports[-imp.PackageIndex - 1];
            imp.Src = outer.Src;
            if (imp.Src is null) return;
            string want = l.Names[imp.ObjectName], cls = l.Names[imp.ClassName], cpk = l.Names[imp.ClassPackage];
            for (int pass = 0; pass < 2; pass++)
            {
                Linker s = imp.Src;
                for (int k = s.Exports.Length - 1; k >= 0; k--)
                {
                    Exp e = s.Exports[k];
                    if (!NameEq(e.Name, want) || !NameEq(ExportClassName(s, e), cls) || !NameEq(ExportClassPackage(s, e), cpk)) continue;
                    if (outer.SrcIndex == -1 ? e.PackageIndex != 0 : e.PackageIndex != outer.SrcIndex + 1 && e.PackageIndex != 0) continue;
                    if ((e.Flags & RF_Public) == 0) continue;
                    imp.SrcIndex = k;
                    return;
                }
                if (!NameEq(cls, "Mesh")) return;
                cls = "LodMesh";
            }
        }

        // ULinkerLoad::FindExportIndex [HP1 Core FUN_1014a120]: name, class name (any when null); Mesh -> LodMesh.
        // Original: not exported: FUN_1014a120 [HP1 Core 0x1014a120] (ULinkerLoad::FindExportIndex; thunk 0x101019ba) [HP2 0x1014b9b0, identical; callee of StaticLoadObject]
        static int FindExportIndex(Linker l, string name, string cls)
        {
            List<int> named = l.Named(name);
            for (int i = named.Count - 1; i >= 0; i--)
            {
                int k = named[i];
                Exp e = l.Exports[k];
                if (cls is null) return k;
                string ec = e.ClassIndex < 0 ? l.Names[l.Imports[-e.ClassIndex - 1].ObjectName] : e.ClassIndex == 0 ? "Class" : l.Exports[e.ClassIndex - 1].Name;
                if (NameEq(ec, cls) || (NameEq(cls, "Mesh") && NameEq(ec, "LodMesh"))) return k;
            }
            return -1;
        }

        // ── the linker's object calls ─────────────────────────────────────
        // Original: not exported: [HP1 Core 0x1014aa60] (ULinkerLoad::IndexToObject; thunk 0x10102dc4, UnwindF "IndexToObject") [HP2 0x1014c2f0, identical]
        Exp IndexToObject(Linker l, int index)
        {
            if ((Hp3 || RecordRefs) && _from is { } from) { _from = null; Exp t = IndexToObject(l, index); _from = from; if (t is not null) RefsOf(from).Add(t); return t; }
            if (index > 0) return index - 1 < l.Exports.Length ? CreateExport(l, index - 1) : null;
            if (index < 0) return -index - 1 < l.Imports.Length ? CreateImport(l, -index - 1) : null;
            return null;
        }

        // Original: not exported: [HP1 Core 0x1014a990] (ULinkerLoad::CreateImport; thunk 0x10102b99) [HP2 0x1014c220, identical]
        Exp CreateImport(Linker l, int i)
        {
            Imp imp = l.Imports[i];
            if (!imp.Verified) VerifyImport(l, i);
            if (Hp3 && imp.Src is null)
            {
                // HP3 CreateImport [Core 0x10131570]: with no XObject and no SourceLinker (+0x14) it runs BeginLoad,
                // VerifyImport, EndLoad [0x101315b6..0x101315c3]. Inside a load the pair only counts. From a Preload of
                // EndLoad's own loop the count is 0 (EndLoad decrements first, 0x10142606), so that EndLoad is a whole
                // one: it Preloads and PostLoads the objects created since the outer loop took the list, before the outer
                // loop PostLoads the earlier ones. Not ported: no shipped load reaches it (the walk stops here if one does).
                Hit("CreateImport: no source linker");
                if (_beginLoad == 0) throw new NotSupportedException($"HP3 linker: import {l.Name}.{l.Names[imp.ObjectName]} has no source linker inside EndLoad's loop: the original runs a nested EndLoad here (PostLoad order changes; not ported)");
            }
            if (Hp3 && imp.Src is not null && imp.SrcIndex < 0 && imp.PackageIndex < 0)
            {
                // HP3 VerifyImport [Core 0x10130be0, after the hash walk]: StaticFindObject of the class, then of the object
                // in its package; a shipped load does not fail, so the intrinsic object is there.
                Hit("import resolved to an intrinsic object");
                return imp.Native ??= new Exp { L = l, Index = -1, NameIndex = imp.ObjectName };
            }
            return imp.Src is not null && imp.SrcIndex >= 0 ? CreateExport(imp.Src, imp.SrcIndex) : null;
        }

        // Original: not exported: [HP1 Core 0x1014a6e0] (ULinkerLoad::CreateExport; thunk 0x1010132a, called by LoadAllObjects FUN_1014a080) [HP2 0x1014bf70, identical; the Camera check reads hardcoded FName 56 = Camera in both tables]
        Exp CreateExport(Linker l, int i)
        {
            Exp e = l.Exports[i];
            if (e.Created && _unreached.Contains(e))
            {
                if (!PurgeUnreached) throw new NotSupportedException($"HP3 linker: {PathOf(e)} is loaded again after LoadMap's CollectGarbage, which the references read by the loads do not show to keep it: the original may purge it there and create and PostLoad it again here (not ported)");
                // a level travel (UEHp3Travel): the unmarked object is taken as purged and is made (and PostLoaded) again
                _unreached.Remove(e);
                e.Created = false; e.NeedLoad = false; e.NeedPostLoad = false;
                Hit("re-created after a travel's CollectGarbage");
                Recreated?.Invoke(PathOf(e));
            }
            if (e.Created) return e;
            if ((e.Flags & Context) == 0) return null;
            if (Hp3 && !Fertile(l))
            {
                // not walked (header): the export stands for its object; the class-name refusal below still applies
                if (e.ClassIndex != 0 && ExportClassName(l, e) is { } cn && (NameEq(cn, CameraName) || NameEq(cn, PlayerInputName))) return null;
                return e;
            }
            Exp loadClass = IndexToObject(l, e.ClassIndex);              // NULL -> UClass (static, nothing to load)
            if (Hp3 && loadClass is null && e.ClassIndex != 0) { Hit("CreateExport: LoadClass not resolved"); return null; }   // [HP3 0x10131388]
            if (Hp3 && loadClass is not null && NameEq(loadClass.Name, PlayerInputName)) return null;
            if (loadClass is not null && NameEq(loadClass.Name, CameraName)) { if (Hp3) Hit("CreateExport: class Camera refused"); return null; }
            if (loadClass is not null) Preload(loadClass);
            if (e.PackageIndex != 0) IndexToObject(l, e.PackageIndex);
            if (e.Created) return e;
            e.Created = true; e.NeedLoad = true; e.NeedPostLoad = true;
            _loaded.Add(e);
            bool isStruct = e.ClassIndex == 0 || IsStructClass(ExportClassName(l, e));
            if (e.ClassIndex == 0)
            {
                bool native = (e.Flags & RF_Native) != 0;
                Created.Add((l.Name, e.Name, native));
                ClassCreated?.Invoke(l.Name, e.Name, native);
            }
            if (isStruct && e.SuperIndex != 0) e.Super = IndexToObject(l, e.SuperIndex);
            return e;
        }

        static bool IsStructClass(string cls) => cls is "State" or "Function" or "Struct";

        // Original: not exported: FUN_1014a400 [HP1 Core 0x1014a400] (ULinkerLoad::Preload; thunk 0x1010312a, FArchive vtable slot 0x1017f6b8) [HP2 0x1014bc90, identical; thunk 0x1010317f in the same slot 0x10184748]
        void Preload(Exp e)
        {
            if (e is null || !e.NeedLoad) return;
            if (e.ClassIndex == 0 || IsStructClass(ExportClassName(e.L, e))) Preload(e.Super);
            if (!e.NeedLoad) return;
            e.NeedLoad = false;
            Serialize(e);
        }

        // UObject::EndLoad [HP1 Core 0x1015f440..0x1015f54f]: preload GObjLoaded[i] in order; before each one, when the
        // array grew since the last sort and something was preloaded, the rest [i, Num) is sorted (FUN_1016c010).
        // Original: Core.dll ?EndLoad@UObject@@SAXXZ [HP1 0x1015f440] [HP2 0x10162810, identical]
        void EndLoad()
        {
            if (--_beginLoad > 0) return;
            if (Hp3)
            {
                var objLoaded = new List<Exp>();
                while (_loaded.Count > 0)
                {
                    do
                    {
                        objLoaded.AddRange(_loaded);
                        _loaded.Clear();
                        for (int i = 0; i < objLoaded.Count; i++) if (objLoaded[i].NeedLoad) Preload(objLoaded[i]);
                    } while (_loaded.Count > 0);
                    // UObject::ConditionalPostLoad [HP3 Core 0x101404d0]: once per object (RF_NeedPostLoad)
                    for (int i = 0; i < objLoaded.Count; i++)
                    {
                        Exp o = objLoaded[i];
                        if (!o.NeedPostLoad) continue;
                        o.NeedPostLoad = false;
                        if (IsObserved(o)) PostLoad?.Invoke(o.L.Name, o.Index + 1, PathOf(o), ExportClassName(o.L, o));
                    }
                }
                return;
            }
            int sorted = 0;
            _last = null;
            for (int i = 0; i < _loaded.Count; i++)
            {
                if (_last is not null && _loaded.Count > sorted && i < _loaded.Count - 1)
                {
                    _loaded.Sort(i, _loaded.Count - i, Comparer<Exp>.Create(Compare));
                    sorted = _loaded.Count;
                }
                Exp e = _loaded[i];
                if (e.NeedLoad) { Preload(e); _last = _loaded[i]; }
            }
            _loaded.Clear();
        }

        // ── HP3: LoadMap's CollectGarbage, as a check on the later loads ──────────────────
        // UGameEngine::LoadMap, any map but Entry, after the MyLevel load and before the GameInfo class load [HP3 Engine
        // 0x10420547..0x1042063d]: every AActor object inside the level package gets RF_EliminateObject (0x400), the
        // members of ULevel::Actors lose it, CollectGarbage(RF_Native). CollectGarbage [HP3 Core 0x10143090] marks from
        // GObjRoot and the RF_Native objects (SerializeRootSet 0x101429d0) through each object's Serialize; the archive's
        // object operator [0x10142bd0] nulls a reference to an RF_EliminateObject object and does not enter it;
        // PurgeGarbage [0x10142d30] then runs ConditionalDestroy and the deleting destructor of every unmarked object
        // that is not RF_Native. UObject::Destroy clears the object's export slot, so a later load that reaches the
        // export creates and PostLoads the object again (a second pair of draws for an emitter).
        // No Destroy body runs a script event or draws a random number (stage2_level.md Part 13a), so the purge itself
        // is not game state; a re-creation would be. The port keeps every created object. This check finds whether that
        // can differ: it marks from the given roots over the references the loads read (each object's Serialize, its
        // Class, Outer and SuperField), which the collector's Serialize reads as well; what stays unmarked is a superset
        // of the purged objects (the live heap only adds references). A later load that reaches an unmarked object
        // stops in CreateExport. Entry's GameInfo actor (in GEntry's Actors) and GWorldInfo are held by
        // UGameEngine::Serialize [HP3 Engine 0x104159d0: +0x134 GLevel, +0x138 GEntry, +0x13c GPendingLevel, +0x1a8].
        // Original: Engine.dll ?LoadMap@UGameEngine@@UAEPAVULevel@@ABVFURL@@PAVUPendingLevel@@PBV?$TMap@VFString@@V1@@@AAVFString@@@Z [HP3 0x1041c7f0] (the purge block 0x10420547..0x1042063d)
        // Original: Core.dll ?CollectGarbage@UObject@@SAXK@Z [HP3 0x10143090]
        // Original: Core.dll ?SerializeRootSet@UObject@@SAXAAVFArchive@@KK@Z [HP3 0x101429d0]
        // Original: not exported: FArchiveTagUsed::operator<<(UObject*&) [HP3 Core 0x10142bd0] (slot 0x18 of the vtable 0x1016b400 its constructor 0x10142ab0 sets; CollectGarbage calls the constructor at 0x101430d3)
        // Original: Core.dll ?PurgeGarbage@UObject@@CAXXZ [HP3 0x10142d30]
        Exp _from;                                                   // the object whose Serialize is reading references
        readonly Dictionary<Exp, HashSet<Exp>> _refs = new();
        readonly HashSet<Exp> _unreached = new();
        HashSet<Exp> RefsOf(Exp e) => _refs.TryGetValue(e, out var s) ? s : _refs[e] = new HashSet<Exp>();
        Exp Static(Linker l, int index)
            => index > 0 ? l.Exports[index - 1]
             : index < 0 && l.Imports[-index - 1] is { } imp ? imp.Src is not null && imp.SrcIndex >= 0 ? imp.Src.Exports[imp.SrcIndex] : imp.Native
             : null;

        // roots: (package, object, class) of the objects the engine holds; eliminated: the level package's exports (index
        // from 1) that carry RF_EliminateObject. Returns the objects of walked packages: created, unmarked, unmarked
        // Observed, unmarked outside the level package.
        public (int Created, int Unreached, int UnreachedObserved, int UnreachedOutsideLevel) CollectGarbageCheck(string levelPackage, Func<int, bool> eliminated, IEnumerable<(string Package, string Name, string Class)> roots)
        {
            Linker level = _linkers[levelPackage];
            var marked = new HashSet<Exp>();
            var work = new Stack<Exp>();
            void Mark(Exp e)
            {
                if (e is null || e.Index < 0 || !e.Created || (e.L == level && eliminated(e.Index + 1)) || !marked.Add(e)) return;
                work.Push(e);
            }
            // ULinker::Serialize [HP3 Core 0x1012fa00] (ULinkerLoad's 0x1012fd30 calls it): the archive's object operator over
            // LinkerRoot (+0x2c) and every import's XObject (+0x14 of each 0x1c entry); the exports' objects are not read. The
            // linkers up (the old level's was reset by LoadMap) keep what they import.
            foreach (Linker ll in _linkers.Values)
                for (int k = 0; k < ll.Imports.Length; k++) Mark(Static(ll, -(k + 1)));
            foreach (var (pkg, name, cls) in roots)
                if (_linkers.TryGetValue(pkg, out Linker rl) && FindExportIndex(rl, name, cls) is var ri and >= 0) Mark(rl.Exports[ri]);
                else throw new InvalidDataException($"HP3 linker: garbage root {pkg}.{name} not found");
            while (work.Count > 0)
            {
                Exp e = work.Pop();
                Mark(Static(e.L, e.ClassIndex)); Mark(Static(e.L, e.PackageIndex)); Mark(e.Super);
                if (_refs.TryGetValue(e, out var rs)) foreach (Exp t in rs) Mark(t);
            }
            _unreached.Clear();
            int created = 0, observed = 0, outside = 0;
            foreach (Linker l in _linkers.Values)
                if (l.Fertile == 1)
                    foreach (Exp e in l.Exports)
                        if (e.Created) { created++; if (!marked.Contains(e)) { _unreached.Add(e); if (IsObserved(e)) observed++; if (l != level) outside++; } }
            Hit("CollectGarbage check");
            return (created, _unreached.Count, observed, outside);
        }
        public IEnumerable<string> UnreachedPaths() { foreach (Exp e in _unreached) yield return PathOf(e); }

        // The sort's Compare (FUN_1016c010, inlined at 0x1016c09c..0x1016c110): the Last object's linker first, then
        // linkers by address (here: creation order); in one linker by SerialOffset, and in the Last's linker the
        // offsets after the Last's come before the ones below it.
        // Original: not exported: FUN_1016c010 [HP1 Core 0x1016c010] (EndLoad's sort; thunk 0x10103229, called at 0x1015f4ec) [HP2 0x1016f480, identical]
        int Compare(Exp a, Exp b)
        {
            Linker ll = _last.L;
            if (a.L != b.L)
            {
                if (a.L == ll) return -1;
                if (b.L == ll) return 1;
                return a.L.Seq.CompareTo(b.L.Seq);
            }
            if (a.L == ll)
            {
                int lo = _last.Offset;
                if (a.Offset > lo && b.Offset < lo) return -1;
                if (a.Offset < lo && b.Offset > lo) return 1;
            }
            return a.Offset.CompareTo(b.Offset);
        }

        // ── Serialize: the object references each body reads, in order ─────────────
        sealed class Reader
        {
            public readonly byte[] B; public int P; public readonly Linker L;
            public Reader(Linker l, byte[] b) { L = l; B = b; }
            public int Compact()
            {
                int b0 = B[P++], v = b0 & 0x3f;
                if ((b0 & 0x40) != 0)
                    for (int k = 0, shift = 6; k < 4; k++, shift += 7) { int b = B[P++]; v |= (b & 0x7f) << shift; if ((b & 0x80) == 0) break; }
                return (b0 & 0x80) != 0 ? -v : v;
            }
            public int Int() { int v = BitConverter.ToInt32(B, P); P += 4; return v; }
            public void Skip(int n) { P += n; }
            public void Str() { int n = Compact(); P += n >= 0 ? n : -n * 2; }
            public bool NameIsNone() { int n = Compact(); return L.NameIsNone[n]; }
            public string Name() => L.Names[Compact()];
        }

        Exp Ref(Reader r) => IndexToObject(r.L, r.Compact());

        // Original: Core.dll ?Serialize@UClass@@UAEXAAVFArchive@@@Z [HP1 0x1012b370] [HP2 0x1012b7a0, identical]
        // Original: Core.dll ?Serialize@UState@@UAEXAAVFArchive@@@Z [HP1 0x1012a5b0] [HP2 0x1012a9e0, identical]
        // Original: Core.dll ?Serialize@UFunction@@UAEXAAVFArchive@@@Z [HP1 0x1012c410] [HP2 0x1012cc60, identical]
        void Serialize(Exp e)
        {
            if (e.Size <= 0) return;
            if (Hp3) { Exp from = _from; _from = e; SerializeHp3(e); _from = from; return; }
            if (RecordRefs) { Exp from = _from; _from = e; try { SerializeUe1(e); } finally { _from = from; } return; }
            SerializeUe1(e);
        }

        void SerializeUe1(Exp e)
        {
            byte[] b = new byte[e.Size];
            using (var f = File.OpenRead(e.L.Path)) { f.Position = e.Offset; f.ReadExactly(b); }
            var r = new Reader(e.L, b);
            string cls = ExportClassName(e.L, e);
            UObjectSerialize(e, r, cls);
            switch (cls)
            {
                case "Class": SerializeStruct(e, r); r.Skip(8 + 8 + 2 + 4); SerializeClassTail(e, r); return;
                case "State": SerializeStruct(e, r); return;
                case "Function": case "Struct": SerializeStruct(e, r); return;
                case "Const": case "Enum": UField(e, r); return;
                case "TextBuffer": case "Package": return;
                case "Level": SerializeLevel(e, r); return;
                case "Model": SerializeModel(e, r); return;
                case "Polys": SerializePolys(r); return;
                case "Font": SerializeFont(e, r); return;
                case "SkeletalMesh": SerializeSkeletalMesh(e); return;
            }
            if (cls.EndsWith("Property", StringComparison.Ordinal)) { SerializeProperty(e, r, cls); return; }
            // Any other object: UObject::Serialize only (its native body reads no object, see the header).
        }

        // UObject::Serialize [HP1 Core 0x10159c90]: Preload(Class) unless UClass; RF_HasStack: Node, StateNode, ProbeMask,
        // LatentAction, Preload(Node), the code offset; then (Class != UClass) Class->SerializeTaggedProperties.
        // Original: Core.dll ?Serialize@UObject@@UAEXAAVFArchive@@@Z [HP1 0x10159c90] [HP2 0x1015d030, identical]
        void UObjectSerialize(Exp e, Reader r, string cls)
        {
            Exp classObj = e.ClassIndex == 0 ? null : IndexToObject(e.L, e.ClassIndex);
            if (classObj is not null) Preload(classObj);
            if ((e.Flags & RF_HasStack) != 0)
            {
                Exp node = Ref(r); Ref(r); r.Skip(8 + 4);
                if (node is not null) Preload(node);
                r.Compact();
            }
            if (e.ClassIndex == 0) return;
            SerializeTagged(r, classObj is null ? null : DeclOf(classObj) as UClass);
        }

        // Original: Core.dll ?Serialize@UField@@UAEXAAVFArchive@@@Z [HP1 0x10128af0] [HP2 0x10128710, identical]
        void UField(Exp e, Reader r) { e.Super = Ref(r) ?? e.Super; e.Next = Ref(r); }

        // UStruct::Serialize [HP1 Core 0x10129fa0]: UField; ScriptText, Children, FriendlyName, Line, TextPos, ScriptSize,
        // the script by SerializeExpr until iCode reaches ScriptSize, then Link(Ar, 1): Preload each child in Children/Next
        // order while its Outer is this struct (UStruct::Link, Core.dll.c:17975-17990).
        // Original: Core.dll ?Serialize@UStruct@@UAEXAAVFArchive@@@Z [HP1 0x10129fa0] [HP2 0x1012a3d0, identical]
        // Original: Core.dll ?Link@UStruct@@UAEXAAVFArchive@@H@Z [HP1 0x10128f40] [HP2 0x10128b60, identical]
        void SerializeStruct(Exp e, Reader r)
        {
            UField(e, r);
            Ref(r);                       // ScriptText
            e.Children = Ref(r);
            r.Compact(); r.Skip(4 + 4);   // FriendlyName, Line, TextPos
            int scriptSize = r.Int();
            int iCode = 0;
            while (iCode < scriptSize) SerializeExpr(r, ref iCode);
            if (iCode != scriptSize)
                throw new InvalidDataException($"D-79-a linker walk: {e.L.Name} export {e.Index} script read to {iCode}, ScriptSize {scriptSize}");
            for (Exp f = e.Children; f is not null; f = f.Next)
            {
                Preload(f);
                if (f.L != e.L || f.PackageIndex != e.Index + 1) break;
            }
        }

        // UClass::Serialize [HP1 Core 0x1012b370] after UState (ProbeMask, IgnoreMask, LabelTableOffset, StateFlags):
        // ClassFlags, ClassGuid, Dependencies {Class, Deep, ScriptTextCRC}, PackageImports, ClassWithin, ClassConfigName,
        // then the defaults by SerializeTaggedProperties with this class's properties.
        void SerializeClassTail(Exp e, Reader r)
        {
            if (e.L.Ver < 0x3e) r.Skip(4);
            r.Skip(4 + 16);
            int deps = r.Compact();
            for (int k = 0; k < deps; k++) { Ref(r); r.Skip(8); }
            int imports = r.Compact();
            for (int k = 0; k < imports; k++) r.Compact();
            if (e.L.Ver >= 0x3e) { Ref(r); r.Compact(); }
            SerializeTagged(r, DeclOf(e) as UClass);
        }

        // UProperty::Serialize [HP1 Core 0x1016c950]: UField, ArrayDim, PropertyFlags, Category, RepOffset if CPF_Net;
        // Object/Struct/Byte/Array: one object (PropertyClass, Struct, Enum, Inner); Class: and MetaClass;
        // FixedArray: Inner and Count; Map: Key and Value.
        // Original: Core.dll ?Serialize@UProperty@@UAEXAAVFArchive@@@Z [HP1 0x1016c950] [HP2 0x1016fdc0, identical]
        // Original: Core.dll ?Serialize@UObjectProperty@@UAEXAAVFArchive@@@Z [HP1 0x1016e550] [HP2 0x101719c0, identical]
        // Original: Core.dll ?Serialize@UClassProperty@@UAEXAAVFArchive@@@Z [HP1 0x1016e9c0] [HP2 0x10171e30, identical]
        // Original: Core.dll ?Serialize@UFixedArrayProperty@@UAEXAAVFArchive@@@Z [HP1 0x1016f7b0] [HP2 0x10172c20, identical]
        void SerializeProperty(Exp e, Reader r, string cls)
        {
            UField(e, r);
            r.Skip(4);
            int flags = r.Int();
            r.Compact();
            if ((flags & 0x20) != 0) r.Skip(2);
            switch (cls)
            {
                case "ObjectProperty": case "StructProperty": case "ByteProperty": case "ArrayProperty": e.PropA = Ref(r); break;
                case "ClassProperty": case "MapProperty": e.PropA = Ref(r); e.PropB = Ref(r); break;
                case "FixedArrayProperty": Ref(r); r.Skip(4); break;
                case "DelegateProperty" when Hp3: Ref(r); break;   // [HP3 Core 0x1014e300]: Function
            }
        }

        // ULevelBase::Serialize [HP1 Engine 0x103adce0]: UObject, not transacting: Actors (int32 Num, int32 Max, Num object
        // references), the FURL (0x1042dc90: Protocol, Host, Map, Portal, Op TArray<FString>, Port, Valid). ULevel::Serialize
        // [HP1 Engine 0x103aec60] then: Model, ReachSpecs (0x103b2e80: compact count of 0x1c-byte FReachSpec by 0x103b3730:
        // Distance, Start, End, CollisionRadius, CollisionHeight, reachFlags, bPruned byte), the clock as a float, the
        // object at +0x100, sixteen objects at +0x9c..+0xd8, above version 62 the TravelInfo map (0x103b33c0: compact count,
        // string pairs); then Preload(Model) when the Model is set and the archive is not transacting (0x103af0b9).
        // The same layout UEBspCollision.LoadReachSpecs reads for navigation.
        // Original: Engine.dll ?Serialize@ULevelBase@@UAEXAAVFArchive@@@Z [HP1 0x103adce0] [HP2 0x103b7e50, identical]
        // Original: Engine.dll ?Serialize@ULevel@@UAEXAAVFArchive@@@Z [HP1 0x103aec60] [HP2 0x103bb780, identical]
        void SerializeLevel(Exp e, Reader r)
        {
            int num = r.Int(); r.Int();
            for (int k = 0; k < num; k++) Ref(r);
            for (int k = 0; k < 4; k++) r.Str();
            int ops = r.Compact();
            for (int k = 0; k < ops; k++) r.Str();
            r.Skip(8);
            Exp model = Ref(r);
            int specs = r.Compact();
            for (int k = 0; k < specs; k++) { r.Skip(4); Ref(r); Ref(r); r.Skip(13); }
            r.Skip(4);
            Ref(r);
            for (int k = 0; k < 16; k++) Ref(r);
            if (e.L.Ver <= 62) throw new NotSupportedException($"D-79-a linker walk: Level of package version {e.L.Ver} ({e.L.Name})");
            int travel = r.Compact();
            for (int k = 0; k < 2 * travel; k++) r.Str();
            if (r.P != r.B.Length) throw new InvalidDataException($"D-79-a linker walk: {e.L.Name} Level: {r.B.Length - r.P} bytes not read");
            Preload(model);
        }

        // UModel::Serialize [HP1 Engine 0x103bb750], version 62 and above: UPrimitive (0x103fa0d0: FBox + FSphere, 41 bytes),
        // Vectors, Points (12-byte), Nodes (FBspNode: plane 16, ZoneMask 8, NodeFlags byte, 7 compact indices, 3 bytes, 2
        // int32), Surfs (FBspSurf 0x103baea0: Texture, PolyFlags int32, 6 compact indices, PanU/PanV int16, Actor), Verts
        // (2 compact), NumSharedSides, NumZones, Zones (FZoneProperties 0x103131e0: ZoneActor, Connectivity, Visibility),
        // Polys, then Preload(Polys) when set and not transacting; LightMap (int32, FVector, 2 compact, 2 float, int32),
        // LightBits, Bounds (FBox), LeafHulls (int32), Leaves (3 compact, int64), Lights (objects), RootOutside, Linked.
        // The same layout UEBspCollision.ParseModelExport reads (its parse ends at SerialSize).
        // Original: Engine.dll ?Serialize@UModel@@UAEXAAVFArchive@@@Z [HP1 0x103bb750] [HP2 0x103c8d50, identical]
        void SerializeModel(Exp e, Reader r)
        {
            if (e.L.Ver < 0x3e) throw new NotSupportedException($"D-79-a linker walk: Model of package version {e.L.Ver} ({e.L.Name})");
            r.Skip(41);
            r.Skip(12 * r.Compact());
            r.Skip(12 * r.Compact());
            int nodes = r.Compact();
            for (int k = 0; k < nodes; k++) { r.Skip(25); for (int c = 0; c < 7; c++) r.Compact(); r.Skip(11); }
            int surfs = r.Compact();
            for (int k = 0; k < surfs; k++) { Ref(r); r.Skip(4); for (int c = 0; c < 6; c++) r.Compact(); r.Skip(4); Ref(r); }
            int verts = r.Compact();
            for (int k = 0; k < 2 * verts; k++) r.Compact();
            r.Skip(4);
            int zones = r.Int();
            for (int k = 0; k < zones; k++) { Ref(r); r.Skip(16); }
            Exp polys = Ref(r);
            Preload(polys);
            int maps = r.Compact();
            for (int k = 0; k < maps; k++) { r.Skip(16); r.Compact(); r.Compact(); r.Skip(12); }
            r.Skip(r.Compact());
            r.Skip(25 * r.Compact());
            r.Skip(4 * r.Compact());
            int leaves = r.Compact();
            for (int k = 0; k < leaves; k++) { r.Compact(); r.Compact(); r.Compact(); r.Skip(8); }
            int lights = r.Compact();
            for (int k = 0; k < lights; k++) Ref(r);
            r.Skip(8);
            if (r.P != r.B.Length) throw new InvalidDataException($"D-79-a linker walk: {e.L.Name} Model {e.Name}: {r.B.Length - r.P} bytes not read");
        }

        // UPolys::Serialize [HP1 Engine 0x1030d4c0]: int32 Num, int32 Max, Num FPoly (operator<< 0x103bafa0: compact
        // NumVertices, Base/Normal/TextureU/TextureV, the vertices, PolyFlags int32, Actor, Texture, ItemName, iLink,
        // iBrushPoly, PanU/PanV int16). The same layout UEBspCollision.ReadPolys reads.
        // Original: Engine.dll ?Serialize@UPolys@@UAEXAAVFArchive@@@Z [HP1 0x1030d4c0] [HP2 0x1030d7e0, identical]
        void SerializePolys(Reader r)
        {
            int num = r.Int(); r.Int();
            for (int k = 0; k < num; k++)
            {
                int nv = r.Compact();
                r.Skip(48 + 12 * nv + 4);
                Ref(r); Ref(r);
                r.Compact(); r.Compact(); r.Compact();
                r.Skip(4);
            }
            if (r.P != r.B.Length) throw new InvalidDataException($"D-79-a linker walk: Polys: {r.B.Length - r.P} bytes not read");
        }

        // UFont::Serialize [HP1 Engine 0x10394610]: UObject, then (GLazyLoad set around it, so the page texture loop at
        // 0x103946a0 never runs on load) Pages (0x103949b0: compact count of FFontPage by 0x10394d20: Texture, Characters
        // = compact count of 16-byte FFontCharacter 0x10394fa0), CharactersPerPage int32; from version 69 the Remap map
        // (0x10394b90: compact count of two WORDs) and an int32; with no pages and CharactersPerPage 0 an FString and an
        // int32 (the native font's name).
        // Original: Engine.dll ?Serialize@UFont@@UAEXAAVFArchive@@@Z [HP1 0x10394610] [HP2 0x1039d030, identical]
        void SerializeFont(Exp e, Reader r)
        {
            int pages = r.Compact();
            for (int k = 0; k < pages; k++) { Ref(r); r.Skip(16 * r.Compact()); }
            int perPage = r.Int();
            if (e.L.Ver >= 0x45) { r.Skip(4 * r.Compact()); r.Skip(4); }
            if (pages == 0 && perPage == 0) { r.Str(); r.Skip(4); }
            if (r.P != r.B.Length) throw new InvalidDataException($"D-79-a linker walk: {e.L.Name} Font {e.Name}: {r.B.Length - r.P} bytes not read");
        }

        // USkeletalMesh::Serialize [HP1 Engine 0x1041a7d0]: ULodMesh, the skeletal tables, SkeletalDepth, then the one
        // object reference of the tail, DefaultAnimation (+0x24c, 0x1041a8b6), before WeaponBoneIndex and WeaponAdjust.
        // Its index is the one the port's mesh reader takes from the same bytes (Hp1SkeletalMesh.DefaultAnimationRef).
        // Original: Engine.dll ?Serialize@USkeletalMesh@@UAEXAAVFArchive@@@Z [HP1 0x1041a7d0] [HP2 0x10429330, identical]
        readonly Dictionary<Linker, Hp1SkeletalMeshCatalog.PackageFile> _meshFiles = new();
        void SerializeSkeletalMesh(Exp e)
        {
            if (!_meshFiles.TryGetValue(e.L, out var file)) _meshFiles[e.L] = file = new Hp1SkeletalMeshCatalog.PackageFile(e.L.Path);
            IndexToObject(e.L, file.ReadSkeletalMesh(file.Exports[e.Index]).DefaultAnimationRef);
        }

        // UStruct::SerializeExpr [HP1 Core 0x1012bdd0, jump table 0x1012c24c]: the object references of the bytecode.
        // iCode counts the in-memory script (an object or name is 4 bytes there), the reader the bytes on disk.
        // HP2 [Core 0x1012c200, jump table 0x1012ca98] reads the same operands for every token except: the one-operand cast
        // range starts at 0x3a; 0x39 is read as 0x1b (a name, then parameters to 0x16; handler 0x1012c675); 0x38 is three
        // dwords and a zero-terminated byte string (handler 0x1012c54e), no object. After a function call (0x1b, 0x1c,
        // 0x39, 0x60.., 0x70..) HP2 peeks the next token and, for 0x38 whose first dword is 100, reads it inside the call
        // (Tell/Seek, 0x1012c3c4..0x1012c447; 0x82 skips the peek in two named structs): the bytes are read in the same
        // order either way, so the references are the same.
        // Original: Core.dll ?SerializeExpr@UStruct@@UAE?AW4EExprToken@@AAHAAVFArchive@@@Z [HP1 0x1012bdd0] [HP2 0x1012c200]
        int SerializeExpr(Reader r, ref int iCode)
        {
            if (Hp3) return SerializeExprHp3(r, ref iCode);
            int t = r.B[r.P++]; iCode++;
            if (t >= 0x70) { while (SerializeExpr(r, ref iCode) != 0x16) { } return t; }
            if (t >= 0x60) { r.P++; iCode++; while (SerializeExpr(r, ref iCode) != 0x16) { } return t; }
            bool hp2 = UEGameProfile.Current.Game == UEEdition.Game.HP2;
            if (t >= (hp2 ? 0x3a : 0x39)) { SerializeExpr(r, ref iCode); return t; }
            if (hp2 && t == 0x38)
            {
                r.P += 12; iCode += 12;
                while (r.B[r.P++] != 0) iCode++;
                iCode++;
                return t;
            }
            switch (t)
            {
                case 0x00: case 0x01: case 0x02: case 0x20: case 0x29: Ref(r); iCode += 4; break;
                case 0x05: r.P++; iCode++; SerializeExpr(r, ref iCode); break;
                case 0x06: r.P += 2; iCode += 2; break;
                case 0x07: case 0x09: case 0x18: r.P += 2; iCode += 2; SerializeExpr(r, ref iCode); break;
                case 0x0a:
                    {
                        int w = BitConverter.ToUInt16(r.B, r.P); r.P += 2; iCode += 2;
                        if (w != 0xffff) SerializeExpr(r, ref iCode);
                        break;
                    }
                case 0x0c:
                    while (true) { bool none = r.NameIsNone(); r.P += 4; iCode += 8; if (none) break; }
                    break;
                case 0x0d: case 0x0e: SerializeExpr(r, ref iCode); break;
                case 0x0f: case 0x10: case 0x14: case 0x1a: SerializeExpr(r, ref iCode); SerializeExpr(r, ref iCode); break;
                case 0x11: for (int k = 0; k < 4; k++) SerializeExpr(r, ref iCode); break;
                case 0x12: case 0x19: SerializeExpr(r, ref iCode); r.P += 3; iCode += 3; SerializeExpr(r, ref iCode); break;
                case 0x13: case 0x2e: case 0x36: Ref(r); iCode += 4; SerializeExpr(r, ref iCode); break;
                case 0x1b: case 0x38: case 0x39: r.Compact(); iCode += 4; while (SerializeExpr(r, ref iCode) != 0x16) { } break;
                case 0x1c: Ref(r); iCode += 4; while (SerializeExpr(r, ref iCode) != 0x16) { } break;
                case 0x1d: case 0x1e: r.P += 4; iCode += 4; break;
                case 0x1f: while (r.B[r.P++] != 0) iCode++; iCode++; break;
                case 0x21: r.Compact(); iCode += 4; break;
                case 0x22: case 0x23: r.P += 12; iCode += 12; break;
                case 0x24: case 0x2c: r.P++; iCode++; break;
                case 0x2f: SerializeExpr(r, ref iCode); r.P += 2; iCode += 2; break;
                case 0x32: case 0x33: Ref(r); iCode += 4; SerializeExpr(r, ref iCode); SerializeExpr(r, ref iCode); break;
                case 0x04: case 0x37: SerializeExpr(r, ref iCode); break;
                case 0x34: while (true) { byte hi = r.B[r.P + 1]; r.P += 2; iCode += 2; if (hi == 0) break; } break;
                case 0x08:
                case 0x0b:
                case 0x16:
                case 0x17:
                case 0x25:
                case 0x26:
                case 0x27:
                case 0x28:
                case 0x2a:
                case 0x2d:
                case 0x30:
                case 0x31: break;
                default: throw new InvalidDataException($"SerializeExpr: token 0x{t:x2} ({r.L.Name} offset {r.P - 1}) — GError in the original");
            }
            return t;
        }

        // ══ HP3 (UE2) Serialize bodies: the object references each reads, in order ══════════════
        void End(Exp e, Reader r, string what)
        {
            if (r.P != r.B.Length) throw new InvalidDataException($"HP3 linker walk: {PathOf(e)} ({what}): read {r.P} of {r.B.Length} bytes");
        }

        static bool IsPropertyClass(string cls) => cls.EndsWith("Property", StringComparison.Ordinal);

        void SerializeHp3(Exp e)
        {
            Linker l = e.L;
            l.Data ??= File.ReadAllBytes(l.Path);
            byte[] b = new byte[e.Size];
            Buffer.BlockCopy(l.Data, e.Offset, b, 0, e.Size);
            var r = new Reader(l, b);
            string cls = ExportClassName(l, e);
            bool core = e.ClassIndex == 0 || NameEq(ExportClassPackage(l, e), "Core");
            var tags = UObjectSerializeHp3(e, r);
            if (core)
                switch (cls)
                {
                    // Original: Core.dll ?Serialize@UState@@UAEXAAVFArchive@@@Z [HP3 0x1011bbb0] (ProbeMask, IgnoreMask, LabelTableOffset, StateFlags: no object)
                    case "Class": Hit("Serialize UClass"); SerializeStructHp3(e, r); r.Skip(8 + 8 + 2 + 4); SerializeClassTailHp3(e, r); End(e, r, cls); return;
                    case "State": Hit("Serialize UState"); SerializeStructHp3(e, r); r.Skip(8 + 8 + 2 + 4); End(e, r, cls); return;
                    // Original: Core.dll ?Serialize@UFunction@@UAEXAAVFArchive@@@Z [HP3 0x1011db40] (iNative, OperPrecedence, FunctionFlags, RepOffset when FUNC_Net: no object)
                    case "Function":
                        {
                            Hit("Serialize UFunction");
                            SerializeStructHp3(e, r);
                            r.Skip(2 + 1);
                            if ((r.Int() & 0x40) != 0) r.Skip(2);
                            End(e, r, cls);
                            return;
                        }
                    case "Struct": Hit("Serialize UStruct"); SerializeStructHp3(e, r); End(e, r, cls); return;
                    // Original: Core.dll ?Serialize@UConst@@UAEXAAVFArchive@@@Z [HP3 0x1011c750] (UField, the value FString)
                    case "Const": Hit("Serialize UConst"); UField(e, r); r.Str(); End(e, r, cls); return;
                    // Original: Core.dll ?Serialize@UEnum@@UAEXAAVFArchive@@@Z [HP3 0x101435a0] (UField, the names)
                    case "Enum": Hit("Serialize UEnum"); UField(e, r); for (int n = r.Compact(); n > 0; n--) r.Compact(); End(e, r, cls); return;
                    // Original: Core.dll ?Serialize@UTextBuffer@@UAEXAAVFArchive@@@Z [HP3 0x101434e0] (Pos, Top, the text)
                    case "TextBuffer": Hit("Serialize UTextBuffer"); r.Skip(8); r.Str(); End(e, r, cls); return;
                    // Original: Core.dll ?Serialize@UPackage@@UAEXAAVFArchive@@@Z [HP3 0x10143710] (UObject only)
                    case "Package": End(e, r, cls); return;
                }
            if (core && IsPropertyClass(cls)) { Hit("Serialize UProperty"); SerializeProperty(e, r, cls); End(e, r, cls); return; }
            if (NameEq(cls, "Level") && NameEq(ExportClassPackage(l, e), "Engine")) { Hit("Serialize ULevel"); SerializeLevelHp3(e, r); End(e, r, cls); return; }
            if (SerializeNativeHp3(e, r, cls, ExportClassPackage(l, e), tags)) { Hit("Serialize " + cls + " tail"); End(e, r, cls); return; }
            // Any other object: when its bytes end with the tagged properties no native Serialize read more.
            if (r.P == r.B.Length) { Hit("Serialize UObject only"); return; }
            throw new NotSupportedException($"HP3 linker walk: {PathOf(e)}: the native Serialize tail of class {ExportClassPackage(l, e)}.{cls} is not ported ({r.B.Length - r.P} bytes after the tagged properties)");
        }

        // The native Serialize tails (what each body reads after UObject::Serialize) of the classes fertile packages hold.
        // The byte layouts are the judged UE2 readers' (tools/hp3/assets_judge.py runs the real bodies); which of their
        // compact indices is an object (the archive's vtable slot 0x18, not FCompactIndex) and the order are from the
        // bodies named here. Version branches: the ones package version 129 takes (the readers refuse any other).
        bool SerializeNativeHp3(Exp e, Reader r, string cls, string pkg, List<UETaggedProperties.Write> tags)
        {
            Linker l = e.L;
            var raw = new RawReader(l.Data) { Position = e.Offset + r.P, Names = l.Names };
            void O(int index) => IndexToObject(l, index);
            if (NameEq(pkg, "Fire") && cls == "WetTexture") cls = "Texture";   // Fire.dll ??_7UWetTexture@@6B@ slot 11 = import ?Serialize@UTexture@@
            else if (!NameEq(pkg, "Engine")) return false;
            switch (cls)
            {
                // Original: Engine.dll ?Serialize@UStaticMeshInstance@@UAEXAAVFArchive@@@Z [HP3 0x1050cc60] (the light infos' object: 0x1050b927)
                case "StaticMeshInstance":
                    foreach (var li in UE2StaticMeshReader.ReadStaticMeshInstance(raw, l.Ver).LightInfos) O(li.Object00);
                    break;
                // Original: Engine.dll ?Serialize@UModel@@UAEXAAVFArchive@@@Z [HP3 0x1044f4c0] (objects: surf Material 0x10449b13 and Actor 0x10449bb1, ZoneActor 0x104492a1, Polys 0x1044f584 then Ar.Preload(Polys) 0x1044f59f, Lights 0x1043d8f0, section Material 0x1036ca4d, light map light 0x1035c9ac and +4 object 0x103a3086, light map texture 0x1036c97e)
                case "Model":
                    {
                        // UE2ModelReader reads the whole body before the objects are resolved here; nothing between two
                        // references of this body depends on an earlier one, so only their order matters.
                        UE2Model m = UE2ModelReader.Read(raw, l.Ver);
                        foreach (FBspSurf s in m.Surfs) { O(s.Material); O(s.Actor); }
                        foreach (FZoneProperties z in m.Zones) O(z.ZoneActor);
                        Preload(IndexToObject(l, m.Polys));
                        foreach (int light in m.Lights) O(light);
                        foreach (FBspSection s in m.Sections) O(s.Material24);
                        foreach (FLightMap lm in m.LightMaps) { foreach (FLightMapLight x in lm.Lights8C) O(x.Object00); O(lm.Object04); }
                        foreach (FLightMapTexture t in m.LightMapTextures) O(t.Object04);
                        break;
                    }
                // UPolys::Serialize: int32 Num, int32 Max, Num FPoly. FPoly<<: compact NumVertices, Base/Normal/TextureU/
                // TextureV (48 bytes), the vertices, PolyFlags, Actor, Material, ItemName, iLink, iBrushPoly, above
                // version 0x69 a float (no PanU/PanV from version 0x4e).
                // Original: Engine.dll ?Serialize@UPolys@@UAEXAAVFArchive@@@Z [HP3 0x10379f40]
                // Original: Engine.dll ??6@YAAAVFArchive@@AAV0@AAVFPoly@@@Z [HP3 0x10449cf0] (objects at 0x10449e05, 0x10449e13)
                case "Polys":
                    {
                        if (l.Ver <= 0x69) throw new NotSupportedException($"HP3 linker walk: Polys of package version {l.Ver} ({l.Name})");
                        int num = raw.Int32(); raw.Int32();
                        for (int k = 0; k < num; k++)
                        {
                            int nv = raw.CompactIndex();
                            raw.Skip(48 + 12 * nv + 4);
                            O(raw.CompactIndex()); O(raw.CompactIndex());
                            raw.CompactIndex(); raw.CompactIndex(); raw.CompactIndex();
                            raw.Skip(4);
                        }
                        break;
                    }
                // Original: Engine.dll ?Serialize@UStaticMesh@@UAEXAAVFArchive@@@Z [HP3 0x1050cf30] (objects: +0x138 at 0x1050d104, +0x17c at 0x1050d373; the triangles stay lazy)
                case "StaticMesh":
                    {
                        UE2StaticMesh m = UE2StaticMeshReader.ReadStaticMesh(raw, l.Ver);
                        O(m.Object138); O(m.Object17C);
                        break;
                    }
                // Original: Engine.dll ?Serialize@ATerrainInfo@@UAEXAAVFArchive@@@Z [HP3 0x10534d30] (Sectors: 0x1052ce20)
                case "TerrainInfo":
                    foreach (int sector in UE2TerrainReader.ReadTerrainInfo(raw, l.Ver).Sectors) O(sector);
                    break;
                // Original: Engine.dll ?Serialize@UTerrainSector@@UAEXAAVFArchive@@@Z [HP3 0x1052f200] (objects: +0x44 at 0x1052f275, the light infos' at 0x1052eead)
                case "TerrainSector":
                    {
                        UE2TerrainSector s = UE2TerrainReader.ReadTerrainSector(raw, l.Ver);
                        O(s.Object44);
                        foreach (var li in s.LightInfos38) O(li.Object00);
                        break;
                    }
                // Original: Engine.dll ?Serialize@UVertMesh@@UAEXAAVFArchive@@@Z [HP3 0x1054c570]
                // Original: Engine.dll ?Serialize@ULodMesh@@UAEXAAVFArchive@@@Z [HP3 0x10441230] (objects: the array +0x70 at 0x10440ca0, +0xf8 at 0x104409f2; a sequence notify's at 0x10446393)
                case "VertMesh":
                    {
                        UE2VertMesh m = UE2MeshReader.ReadVertMesh(raw, l.Ver);
                        foreach (int o in m.Objects70) O(o);
                        if (m.Int5C > 2) O(m.BlockF8.Object00);
                        foreach (FMeshAnimSeq q in m.AnimSeqs15C) foreach (FMeshAnimNotify n in q.Notifys1C) O(n.Object08);
                        break;
                    }
                // UFont::Serialize from version 0x7a: Characters (0x10413ab0: compact count of four int32 and a byte,
                // 0x10413750), Textures (0x10413c10: compact count of objects), above 0x76 an int32, the remap (0x10413860:
                // compact count of two WORDs), an int32. GLazyLoad is 1 around the arrays, so the page loop does not run.
                // Original: Engine.dll ?Serialize@UFont@@UAEXAAVFArchive@@@Z [HP3 0x104145b0] (Textures' objects: 0x10413cc0)
                case "Font":
                    {
                        if (l.Ver < 0x7a) throw new NotSupportedException($"HP3 linker walk: Font of package version {l.Ver} ({l.Name})");
                        raw.Skip(17 * raw.CompactIndex());
                        for (int n = raw.CompactIndex(); n > 0; n--) O(raw.CompactIndex());
                        raw.Skip(4);
                        raw.Skip(4 * raw.CompactIndex());
                        raw.Skip(4);
                        break;
                    }
                // UConvexVolume::Serialize: UPrimitive (FBox, FSphere), the faces (0x104043a0: compact count of four
                // floats and a TArray<FVector>), the edges (0x10404130: compact count of four int32), an FBox. No object.
                // Original: Engine.dll ?Serialize@UConvexVolume@@UAEXAAVFArchive@@@Z [HP3 0x10404630]
                case "ConvexVolume":
                    raw.Skip(25 + 16);
                    for (int n = raw.CompactIndex(); n > 0; n--) { raw.Skip(16); raw.Skip(12 * raw.CompactIndex()); }
                    raw.Skip(16 * raw.CompactIndex());
                    raw.Skip(25);
                    break;
                // UTexture::Serialize: UMaterial::Serialize [HP3 0x104415b0] (loading: UObject's), then the mips
                // (0x1053cae0: compact count of FMipmap 0x1053bb40: a TLazyArray<BYTE> = its end position and a seek
                // there, USize, VSize, UBits, VBits). bParametric only resizes the mips in memory. bHasComp from version
                // 0x54 is appFailAssert [0x1053ea88]. No object.
                // Original: Engine.dll ?Serialize@UTexture@@UAEXAAVFArchive@@@Z [HP3 0x1053e9a0]
                case "Texture":
                case "Cubemap":
                    if (l.Ver < 0x54) throw new NotSupportedException($"HP3 linker walk: Texture of package version {l.Ver} ({l.Name})");
                    foreach (var w in tags)
                        if (w.Path.Length == 1 && NameEq(w.Path[0].Prop.Name, "bHasComp") && w.Value is true)
                            throw new InvalidDataException($"HP3 linker walk: {PathOf(e)}: bHasComp — appFailAssert in the original [HP3 Engine 0x1053ea88]");
                    for (int n = raw.CompactIndex(); n > 0; n--) { raw.Position = raw.Int32(); raw.Skip(4 + 4 + 1 + 1); }
                    break;
                // Original: Engine.dll ?Serialize@UPalette@@UAEXAAVFArchive@@@Z [HP3 0x1053bca0] (the colors: no object)
                case "Palette": raw.Skip(4 * raw.CompactIndex()); break;
                default: return false;
            }
            r.P = raw.Position - e.Offset;
            return true;
        }

        // UObject::Serialize: Ar.Preload(Class) unless the class is UClass; an RF_HasStack object reads Node, StateNode,
        // ProbeMask, LatentAction, and with a Node Preloads it and reads the code offset; then (not a UClass)
        // Class->SerializeTaggedProperties.
        // Original: Core.dll ?Serialize@UObject@@UAEXAAVFArchive@@@Z [HP3 0x10140640]
        List<UETaggedProperties.Write> UObjectSerializeHp3(Exp e, Reader r)
        {
            Exp classObj = e.ClassIndex == 0 ? null : IndexToObject(e.L, e.ClassIndex);
            if (classObj is not null) Preload(classObj);
            if ((e.Flags & RF_HasStack) != 0)
            {
                Hit("state frame");
                int nodeIndex = r.Compact();
                Exp node = IndexToObject(e.L, nodeIndex);
                Ref(r);
                r.Skip(8 + 4);
                if ((node is null) != (nodeIndex == 0)) throw new InvalidDataException($"HP3 linker walk: {PathOf(e)}: the state frame's Node {nodeIndex} does not resolve");
                if (node is not null) { Preload(node); r.Compact(); }
            }
            if (e.ClassIndex == 0) return null;
            UClass decl = UEClassRegistry.Shared?.Find(ExportClassPackage(e.L, e), ExportClassName(e.L, e)) ?? UEClassRegistry.Shared?.Find("Core", "Object")
                ?? throw new InvalidOperationException("HP3 linker walk: the class registry is not loaded");
            return TaggedHp3(r, decl);
        }

        // Original: Core.dll ?SerializeTaggedProperties@UStruct@@UAEXAAVFArchive@@PAEPAVUClass@@@Z [HP3 0x1011e460] (through UETaggedProperties: each object value is one IndexToObject, in stream order)
        List<UETaggedProperties.Write> TaggedHp3(Reader r, UStruct decl)
        {
            var ar = new UETaggedProperties.Archive
            {
                B = r.B,
                P = r.P,
                Ver = r.L.Ver,
                Names = r.L.Names,
                Object = i => { IndexToObject(r.L, i); return null; },
                Preload = s => Preload(ExpOf(s)),
            };
            var writes = UETaggedProperties.Read(ar, decl);
            r.P = ar.P;
            return writes;
        }

        // UStruct::Serialize: UField (SuperField, Next); ScriptText, Children, FriendlyName, above version 0x77 one more
        // object (+0x3c), Line, TextPos, ScriptSize, the script by SerializeExpr; then Link(Ar, 1): Preload of the
        // inheritance super (already Preloaded by ULinkerLoad::Preload), then each child in Children/Next order is
        // Preloaded, the walk ends after the first child whose Outer is not this struct, and a property child is Linked.
        // Original: Core.dll ?Serialize@UStruct@@UAEXAAVFArchive@@@Z [HP3 0x1011b960]
        // Original: Core.dll ?Serialize@UField@@UAEXAAVFArchive@@@Z [HP3 0x1011b7a0]
        // Original: Core.dll ?Link@UStruct@@UAEXAAVFArchive@@H@Z [HP3 0x1011f6e0]
        void SerializeStructHp3(Exp e, Reader r)
        {
            UField(e, r);
            Ref(r);
            e.Children = Ref(r);
            r.Compact();
            if (e.L.Ver > 0x77) Ref(r);
            r.Skip(4 + 4);
            int scriptSize = r.Int();
            int iCode = 0;
            while (iCode < scriptSize) SerializeExprHp3(r, ref iCode);
            if (iCode != scriptSize)
                throw new InvalidDataException($"HP3 linker walk: {PathOf(e)} script read to {iCode}, ScriptSize {scriptSize}");
            Preload(e.Super);
            for (Exp f = e.Children; f is not null; f = f.Next)
            {
                Preload(f);
                if (f.L != e.L || f.PackageIndex != e.Index + 1) break;
                if (f.Created && IsPropertyClass(ExportClassName(f.L, f))) LinkPropertyHp3(f);
            }
        }

        // Original: Core.dll ?Link@UArrayProperty@@UAEXAAVFArchive@@PAVUProperty@@@Z [HP3 0x1014f380]
        // Original: Core.dll ?Link@UMapProperty@@UAEXAAVFArchive@@PAVUProperty@@@Z [HP3 0x1014f580]
        // Original: Core.dll ?Link@UStructProperty@@UAEXAAVFArchive@@PAVUProperty@@@Z [HP3 0x1014f720]
        void LinkPropertyHp3(Exp p)
        {
            switch (ExportClassName(p.L, p))
            {
                case "ArrayProperty": Hit("Link UArrayProperty"); Preload(p.PropA); if (p.PropA is { Created: true }) LinkPropertyHp3(p.PropA); break;
                case "MapProperty":
                    Preload(p.PropA); if (p.PropA is { Created: true }) LinkPropertyHp3(p.PropA);
                    Preload(p.PropB); if (p.PropB is { Created: true }) LinkPropertyHp3(p.PropB);
                    break;
                case "StructProperty": Hit("Link UStructProperty"); Preload(p.PropA); break;
            }
        }

        // UClass::Serialize after UState: ClassFlags, ClassGuid, Dependencies {Class, Deep, ScriptTextCRC} [0x1011dee0],
        // PackageImports (names) [0x1011c7e0], ClassWithin, ClassConfigName, above version 0x62 a second name array, then
        // the defaults by SerializeTaggedProperties with this class's properties. LoadConfig and LoadLocalized follow:
        // they load nothing (header).
        // Original: Core.dll ?Serialize@UClass@@UAEXAAVFArchive@@@Z [HP3 0x1011ecf0]
        void SerializeClassTailHp3(Exp e, Reader r)
        {
            r.Skip(4 + 16);
            for (int n = r.Compact(); n > 0; n--) { Ref(r); r.Skip(8); }
            for (int n = r.Compact(); n > 0; n--) r.Compact();
            Ref(r); r.Compact();
            if (e.L.Ver > 0x62) for (int n = r.Compact(); n > 0; n--) r.Compact();
            TaggedHp3(r, DeclOf(e) as UClass ?? throw new InvalidOperationException($"HP3 linker walk: no declaration of class {PathOf(e)}"));
        }

        // ULevelBase::Serialize: Actors (count, a second int, the objects), the FURL. ULevel::Serialize: Model, a float,
        // the object at +0xf4, sixteen objects at +0x94, the string map; then Ar.Preload(Model) [0x10440544].
        // The layout is UE2LevelReader's (same bodies).
        // Original: Engine.dll ?Serialize@ULevelBase@@UAEXAAVFArchive@@@Z [HP3 0x1043e090]
        // Original: Engine.dll ?Serialize@ULevel@@UAEXAAVFArchive@@@Z [HP3 0x10440320]
        void SerializeLevelHp3(Exp e, Reader r)
        {
            int num = r.Int(); r.Int();
            for (int k = 0; k < num; k++) Ref(r);
            for (int k = 0; k < 4; k++) r.Str();
            for (int n = r.Compact(); n > 0; n--) r.Str();
            r.Skip(8);
            Exp model = Ref(r);
            r.Skip(4);
            Ref(r);
            for (int k = 0; k < 16; k++) Ref(r);
            for (int n = 2 * r.Compact(); n > 0; n--) r.Str();
            Preload(model);
        }

        // UStruct::SerializeExpr, the UE2 token set [HP3 Core 0x1011bf50]. iCode counts the in-memory script (an object or a
        // name is 4 bytes there). After a call token (0x1b, 0x1c, 0x38, 0x60.., 0x70..) the original peeks the next token
        // and reads a 0x42 whose first int is 100 inside the call (Tell/Seek): the same bytes in the same order.
        // Original: Core.dll ?SerializeExpr@UStruct@@UAE?AW4EExprToken@@AAHAAVFArchive@@@Z [HP3 0x1011bf50]
        int SerializeExprHp3(Reader r, ref int iCode)
        {
            int t = r.B[r.P++]; iCode++;
            if (t >= 0x70) { while (SerializeExprHp3(r, ref iCode) != 0x16) { } return t; }
            if (t >= 0x60) { r.P++; iCode++; while (SerializeExprHp3(r, ref iCode) != 0x16) { } return t; }
            switch (t)
            {
                case 0x00: case 0x01: case 0x02: case 0x29: case 0x20: Ref(r); iCode += 4; break;
                case 0x05: case 0x39: r.P++; iCode++; SerializeExprHp3(r, ref iCode); break;
                case 0x06: r.P += 2; iCode += 2; break;
                case 0x07: case 0x18: case 0x09: r.P += 2; iCode += 2; SerializeExprHp3(r, ref iCode); break;
                case 0x08: case 0x0b: case 0x16: case 0x17: case 0x25: case 0x26: case 0x27: case 0x28: case 0x2a: case 0x2d: case 0x30: case 0x31: break;
                case 0x0a:
                    {
                        int w = BitConverter.ToUInt16(r.B, r.P); r.P += 2; iCode += 2;
                        if (w != 0xffff) SerializeExprHp3(r, ref iCode);
                        break;
                    }
                case 0x0c:
                    while (true) { bool none = r.NameIsNone(); r.P += 4; iCode += 8; if (none) break; }
                    break;
                case 0x04: case 0x0d: case 0x0e: case 0x37: SerializeExprHp3(r, ref iCode); break;
                case 0x0f: case 0x10: case 0x14: case 0x1a: case 0x45: SerializeExprHp3(r, ref iCode); SerializeExprHp3(r, ref iCode); break;
                case 0x40: case 0x41: for (int k = 0; k < 3; k++) SerializeExprHp3(r, ref iCode); break;
                case 0x11: for (int k = 0; k < 4; k++) SerializeExprHp3(r, ref iCode); break;
                case 0x12: case 0x19: SerializeExprHp3(r, ref iCode); r.P += 3; iCode += 3; SerializeExprHp3(r, ref iCode); break;
                case 0x13: case 0x2e: case 0x36: Ref(r); iCode += 4; SerializeExprHp3(r, ref iCode); break;
                case 0x1b: case 0x38: r.Compact(); iCode += 4; while (SerializeExprHp3(r, ref iCode) != 0x16) { } break;
                case 0x1c: Ref(r); iCode += 4; while (SerializeExprHp3(r, ref iCode) != 0x16) { } break;
                case 0x1d: case 0x1e: r.P += 4; iCode += 4; break;
                case 0x1f: while (r.B[r.P++] != 0) iCode++; iCode++; break;
                case 0x21: case 0x44: r.Compact(); iCode += 4; break;
                case 0x22: case 0x23: r.P += 12; iCode += 12; break;
                case 0x24: case 0x2c: r.P++; iCode++; break;
                case 0x2f: SerializeExprHp3(r, ref iCode); r.P += 2; iCode += 2; break;
                case 0x32: case 0x33: Ref(r); iCode += 4; SerializeExprHp3(r, ref iCode); SerializeExprHp3(r, ref iCode); break;
                case 0x34: while (true) { byte hi = r.B[r.P + 1]; r.P += 2; iCode += 2; if (hi == 0) break; } break;
                case 0x42: r.P += 12; iCode += 12; while (r.B[r.P++] != 0) iCode++; iCode++; break;
                case 0x43: Ref(r); r.Compact(); iCode += 8; break;
                default: throw new InvalidDataException($"HP3 SerializeExpr: token 0x{t:x2} ({r.L.Name} offset {r.P - 1}) — GError in the original");
            }
            return t;
        }

        // ── tagged properties: UStruct::SerializeTaggedProperties [HP1 Core 0x10129a50 area, Core.dll.c:32561] ──
        // Tag (FUN_1012de40): name (None ends), info (type & 0xf, size code, array bit), struct name when type 10, size,
        // array index. A tag whose property is found with the same type, an index below ArrayDim and (struct) the same
        // struct name is read by the property's SerializeItem; any other is skipped by its size.
        // Original: Core.dll ?SerializeTaggedProperties@UStruct@@UAEXAAVFArchive@@PAEPAVUClass@@@Z [HP1 0x101296e0, Core.dll.c:32561] [HP2 0x10129b10, identical]
        // Original: not exported: FUN_1012de40 [HP1 Core 0x1012de40] (FPropertyTag operator<<) [HP2 0x1012e9a0, identical]
        void SerializeTagged(Reader r, UClass decl)
        {
            while (true)
            {
                int nameIdx = r.Compact();
                if (r.L.NameIsNone[nameIdx]) return;
                int info = r.B[r.P++];
                int type = info & 0xf;
                string structName = type == 10 ? r.Name() : null;
                int size = (info & 0x70) switch
                {
                    0x00 => 1,
                    0x10 => 2,
                    0x20 => 4,
                    0x30 => 12,
                    0x40 => 16,
                    0x50 => r.B[r.P++],
                    0x60 => BitConverter.ToUInt16(r.B, (r.P += 2) - 2),
                    _ => r.Int(),
                };
                int index = 0;
                if ((info & 0x80) != 0 && type != 3)
                {
                    int b0 = r.B[r.P++];
                    if ((b0 & 0x80) == 0) index = b0;
                    else if ((b0 & 0xc0) == 0x80) index = ((b0 & 0x7f) << 8) | r.B[r.P++];
                    else { index = ((b0 & 0x3f) << 24) | (r.B[r.P] << 16) | (r.B[r.P + 1] << 8) | r.B[r.P + 2]; r.P += 3; }
                }
                if (type == 3) continue;          // bool: the value is the array bit, no bytes
                int end = r.P + size;
                UELib.Core.UProperty p = decl is null ? null : FindProperty(decl, r.L.Names[nameIdx]);
                if (p is not null && TypeId(p) == type && index < Math.Max(1, (int)p.ArrayDim)
                    && (type != 10 || (p is UStructProperty sp && NameEq(sp.Struct?.Name, structName))))
                    SerializeItem(r, p);
                r.P = end;
            }
        }

        static int TypeId(UELib.Core.UProperty p) => p switch
        {
            UByteProperty => 1,
            UIntProperty => 2,
            UBoolProperty => 3,
            UFloatProperty => 4,
            UObjectProperty => 5,
            UNameProperty => 6,
            UArrayProperty => 9,
            UStructProperty => 10,
            UStrProperty => 13,
            UFixedArrayProperty => 15,
            _ => -1,
        };

        // UProperty::SerializeItem per type: object -> the reference; struct -> Preload(Struct) then SerializeBin
        // (0x1012e910 field walk: own fields, then the super chain; CPF_Native never, CPF_Transient not on a persistent
        // archive; each ArrayDim times); array -> count, then the inner items.
        // Original: Core.dll ?SerializeItem@UStructProperty@@UBEXAAVFArchive@@PAX@Z [HP1 0x10170b50, Core.dll.c:60744] [HP2 0x10173fc0, identical]
        // Original: Core.dll ?SerializeBin@UStruct@@UAEXAAVFArchive@@PAE@Z [HP1 0x10129560, Core.dll.c:45567] [HP2 0x10129180, identical; field walk 0x1012e910 / 0x1012f470 identical]
        // Original: Core.dll ?SerializeItem@UArrayProperty@@UBEXAAVFArchive@@PAX@Z [HP1 0x1016fee0] [HP2 0x10173350, identical]
        void SerializeItem(Reader r, UELib.Core.UProperty p)
        {
            switch (p)
            {
                case UByteProperty: case UBoolProperty: r.P++; break;
                case UIntProperty: case UFloatProperty: r.P += 4; break;
                case UNameProperty: r.Compact(); break;
                case UStrProperty: r.Str(); break;
                case UObjectProperty: Ref(r); break;
                case UArrayProperty ap:
                    {
                        int n = r.Compact();
                        for (int k = 0; k < n; k++) SerializeItem(r, ap.InnerProperty);
                        break;
                    }
                case UStructProperty sp:
                    {
                        var (def, mark) = HP1.UEScript.Render.ShippedLayout.ResolveStruct(sp.Struct);
                        if (mark is not null) throw new NotSupportedException($"D-79-a linker walk: struct {sp.Struct?.Name} {mark}");
                        Preload(ExpOf(def));
                        foreach (var f in UEObject.SerializeBinFields(def))
                        {
                            if (f.PropertyFlags.HasFlag(UELib.Flags.PropertyFlag.Native) || f.PropertyFlags.HasFlag(UELib.Flags.PropertyFlag.Transient)) continue;
                            for (int k = 0; k < Math.Max(1, (int)f.ArrayDim); k++) SerializeItem(r, f);
                        }
                        break;
                    }
                default: throw new NotSupportedException($"D-79-a linker walk: SerializeItem of {p.GetType().Name} {p.Name}");
            }
        }

        static UELib.Core.UProperty FindProperty(UClass cls, string name)
        {
            for (UClass c = cls; c is not null; c = UEInterpreter.CanonicalSuper(c))
                foreach (var prop in c.EnumerateFields<UELib.Core.UProperty>())
                    if (NameEq(prop.Name?.ToString(), name)) return prop;
            return null;
        }

        // The UELib object of an export (the registry's catalogue of script packages), and back.
        static UObject DeclOf(Exp e)
            => UEClassRegistry.Shared?.FindPackage(e.L.Name) is { } pkg && e.Index < pkg.Exports.Count ? pkg.Exports[e.Index].Object : null;

        Exp ExpOf(UObject o)
        {
            if (o?.ExportTable is not { } t || o.Package is null) return null;
            Linker l = GetLinker(o.Package.PackageName);
            return l is not null && t.Index < l.Exports.Length && l.Exports[t.Index].Created ? l.Exports[t.Index] : null;
        }
    }
}
