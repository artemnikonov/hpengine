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
    public sealed class UELinkerSim
    {
        const uint RF_Public = 0x4, RF_HasStack = 0x02000000, RF_Native = 0x04000000;
        // The game's load context (ULinker::ULinker, Core.dll.c:15607..15622): GIsClient | GIsServer.
        const uint Context = 0x00010000 | 0x00020000;
        const string CameraName = "Camera";   // hardcoded FName 56 ([0x1023a8f8]+0xe0), CreateExport 0x1014a7ad..0x1014a7d2

        sealed class Linker
        {
            public string Name, Path;
            public int Seq, Ver;
            public string[] Names;
            public bool[] NameIsNone;
            public Exp[] Exports;
            public Imp[] Imports;
        }
        sealed class Exp
        {
            public Linker L; public int Index;
            public int ClassIndex, SuperIndex, PackageIndex, NameIndex, Size, Offset;
            public uint Flags;
            public bool Created, NeedLoad;
            public Exp Super, Next, Children;
            public string Name => L.Names[NameIndex];
        }
        sealed class Imp
        {
            public int ClassPackage, ClassName, PackageIndex, ObjectName;
            public bool Verified;
            public Linker Src; public int SrcIndex = -1;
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

        public UELinkerSim(string gameRoot) { _root = gameRoot; }

        // ── top-level loads ──────────────────────────────────────────────
        // UObject::StaticLoadObject: BeginLoad, GetPackageLinker, Linker->Create (FindExportIndex + CreateExport), EndLoad.
        // Original: Core.dll ?StaticLoadObject@UObject@@SAPAV1@PAVUClass@@PAV1@PBG2KPAVUPackageMap@@@Z [HP1 0x1015ec70, Core.dll.c:124215] [HP2 0x10162040, identical]
        public void StaticLoadObject(string package, string objectName, string className = null)
        {
            TopLevelLoads++;
            _beginLoad++;
            Linker l = GetLinker(package);
            if (l is not null)
            {
                int i = FindExportIndex(l, objectName, className);
                if (i >= 0) CreateExport(l, i);
            }
            EndLoad();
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
            StaticLoadObject(name, "LevelInfo0", "LevelInfo");
            StaticLoadObject(name, "MyLevel", "Level");
        }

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
            for (int k = l.Exports.Length - 1; k >= 0; k--)
            {
                Exp e = l.Exports[k];
                if (!NameEq(e.Name, name)) continue;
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
            if (index > 0) return index - 1 < l.Exports.Length ? CreateExport(l, index - 1) : null;
            if (index < 0) return -index - 1 < l.Imports.Length ? CreateImport(l, -index - 1) : null;
            return null;
        }

        // Original: not exported: [HP1 Core 0x1014a990] (ULinkerLoad::CreateImport; thunk 0x10102b99) [HP2 0x1014c220, identical]
        Exp CreateImport(Linker l, int i)
        {
            Imp imp = l.Imports[i];
            if (!imp.Verified) VerifyImport(l, i);
            return imp.Src is not null && imp.SrcIndex >= 0 ? CreateExport(imp.Src, imp.SrcIndex) : null;
        }

        // Original: not exported: [HP1 Core 0x1014a6e0] (ULinkerLoad::CreateExport; thunk 0x1010132a, called by LoadAllObjects FUN_1014a080) [HP2 0x1014bf70, identical; the Camera check reads hardcoded FName 56 = Camera in both tables]
        Exp CreateExport(Linker l, int i)
        {
            Exp e = l.Exports[i];
            if (e.Created) return e;
            if ((e.Flags & Context) == 0) return null;
            Exp loadClass = IndexToObject(l, e.ClassIndex);              // NULL -> UClass (static, nothing to load)
            if (loadClass is not null && NameEq(loadClass.Name, CameraName)) return null;
            if (loadClass is not null) Preload(loadClass);
            if (e.PackageIndex != 0) IndexToObject(l, e.PackageIndex);
            if (e.Created) return e;
            e.Created = true; e.NeedLoad = true;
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
                case "ObjectProperty": case "StructProperty": case "ByteProperty": case "ArrayProperty": Ref(r); break;
                case "ClassProperty": case "MapProperty": Ref(r); Ref(r); break;
                case "FixedArrayProperty": Ref(r); r.Skip(4); break;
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
