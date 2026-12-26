// HP3 (D-93) asset resolution of a booted level: the objects of other packages the boot, the tick and the frame read
// (meshes and their animations, static meshes and models for collision, terrain, emitter meshes, package objects with
// their tags, class-default subobjects). Moved out of runtime_poc (HeadlessHp3Anim / HeadlessHp3LevelCollide /
// HeadlessHp3Level) so the product (hpengine) boots HP3 through Core; the census and the judges call the same bodies.
// Every lookup by path goes through the package reader's path index (UEPackageReader.ExportsAt, built once per package):
// no lookup walks an export table (perf_probe_2026-12-11.md: the walk per lookup cost 21 MB/tick on InsideHub).
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HP1.Core;
using HP1.UEScript.Render;
using UELib.Core;
using Vector3 = HP1.UEScript.UEVector;

namespace HP1.UEScript
{
    // An object reference of the map's tags that the boot keeps as the map's raw compact index (an export > 0 the boot did
    // not create, an import < 0 of a non-class object): meshes, textures, models, native-only objects.
    public sealed class UEMapRef { public readonly int Index; public UEMapRef(int i) { Index = i; } }

    public static class UEHp3Assets
    {
        // An asset reference: the map's raw index (a tag of the map), or a class default's path ("p:Package.Group.Name").
        public static string RefOf(object o) => o switch
        {
            null => "0",
            UEMapRef r => r.Index.ToString(),
            UEResourceRef p => "p:" + p.ObjectPath,
            _ => "obj",   // obj: an actor or a class
        };
        static bool Set(object o) => o is not null && o is not UEMapRef { Index: 0 };   // RefOf(o) != "0", without the string
        static int Iv(object o) => o is null ? 0 : Convert.ToInt32(o);
        static bool B(UEObject a, string n) => a.GetZ(n);

        // Static meshes and models by reference: a positive index is an export of the referencing package, a negative one
        // an import found in the file named by the path's first part, by its full path and class.
        public sealed class StaticMeshes
        {
            readonly string _root;
            readonly Dictionary<string, UEPackageReader> _readers = new(StringComparer.OrdinalIgnoreCase);
            readonly Dictionary<(string, int), UEHp3StaticMeshPrimitive> _meshes = new();
            readonly Dictionary<(string, int), UEHp3ModelPrimitive> _models = new();
            readonly UClass _objCls, _smCls;

            public StaticMeshes(string root, UEClassRegistry reg)
            {
                _root = root;
                _objCls = reg.Find("Core", "Object") ?? throw new InvalidDataException("Core.Object class not found");
                _smCls = UE2NativeDeclarations.StaticMesh(_objCls);
            }

            public UEPackageReader Reader(string file) => _readers.TryGetValue(file, out var r) ? r : _readers[file] = UEPackageReader.Shared(file);

            public (UEPackageReader, int) Resolve(UEPackageReader from, string reference, string cls)
            {
                int idx = reference.StartsWith("p:") ? 0 : int.Parse(reference);
                if (idx > 0) return (from, idx);
                string path = idx == 0 ? reference[2..] : from.ObjectFullPath(idx) ?? throw new InvalidDataException($"import {idx} of {from.PackageName}");
                if (path.IndexOf('.') < 0) throw new InvalidDataException($"{reference} of {from.PackageName}: path '{path}'");
                // the package's file as the linker found it (appFindPackageFile, UEInstallPath.PackageFile)
                string pkg = path[..path.IndexOf('.')];
                UEPackageReader rd = Reader(UEInstallPath.PackageFile(_root, pkg) ?? throw new InvalidDataException($"{path}: package {pkg} not found on the Paths"));
                foreach (int i in rd.ExportsAt(path))
                    if (cls.Equals(rd.ClassName(rd.Exports[i - 1]), StringComparison.OrdinalIgnoreCase)) return (rd, i);
                throw new InvalidDataException($"{cls} {path} not found");
            }

            public UEHp3ModelPrimitive Model(UEPackageReader from, string idx)
            {
                (UEPackageReader rd, int exp) = Resolve(from, idx, "Model");
                if (_models.TryGetValue((rd.PackageName, exp), out var m)) return m;
                PackageExport e = rd.Exports[exp - 1];
                var d = UETaggedProperties.Export(rd, e, _objCls, i => i);
                return _models[(rd.PackageName, exp)] = new UEHp3ModelPrimitive { Model = UE2ModelReader.Read(new RawReader(rd.Data) { Position = e.Offset + d.End }, rd.Version) };
            }

            // The mesh object: its body, and of its tags (UE2NativeDeclarations.StaticMesh) the two flags over the defaults
            // UStaticMesh::StaticConstructor writes and which Materials elements have a material.
            public UEHp3StaticMeshPrimitive Mesh(UEPackageReader from, string idx)
            {
                (UEPackageReader rd, int exp) = Resolve(from, idx, "StaticMesh");
                if (_meshes.TryGetValue((rd.PackageName, exp), out var m)) return m;
                PackageExport e = rd.Exports[exp - 1];
                var d = UETaggedProperties.Export(rd, e, _smCls, i => new UEMapRef(i));
                var o = new UEObject { Class = _smCls };
                bool line = false, box = UE2NativeDeclarations.StaticMeshDefaultUseSimpleBoxCollision;
                foreach (var w in d.Writes)
                {
                    UETaggedProperties.Apply(o, w);
                    string n = w.Path[0].Prop.Name.ToString();
                    if (w.Path.Length == 1 && w.Value is bool b) { if (n == "UseSimpleLineCollision") line = b; else if (n == "UseSimpleBoxCollision") box = b; }
                }
                // The tag reader gives the dynamic array Materials as ONE write (a list of StaticMeshMaterial structs), so each
                // element's Material is read from the applied list. (Read per element path before: no write had that shape,
                // every slot stayed None and a static mesh hit's Material was always Material.DefaultMaterial, MaterialType 0:
                // HP3 KWPawn.TraceMaterial on a static mesh never saw the shipped material types, e.g. the Glacius slide's.)
                IList l = o.Props.TryGetValue(UEObject.PropKey(_smCls, "StaticMesh", "Materials"), out object v) ? v as IList : null;
                // An import VerifyImport does not find loads as None (ObjectFullPath null, UEClassRegistry.ResolveImportPath).
                var mats = new object[l?.Count ?? 0];
                for (int k = 0; k < mats.Length; k++)
                    if (l[k] is UEObject sm && sm.GetProp("Material") is { } mv && Set(mv)
                        && (mv is UEMapRef r ? rd.ObjectFullPath(r.Index) : ((UEResourceRef)mv).ObjectPath) is { } path)
                        mats[k] = new UEResourceRef("Material", null, path);
                UE2StaticMesh mesh = UE2StaticMeshReader.ReadStaticMesh(new RawReader(rd.Data) { Position = e.Offset + d.End }, rd.Version);
                return _meshes[(rd.PackageName, exp)] = new UEHp3StaticMeshPrimitive
                {
                    Mesh = mesh,
                    Materials = mats,
                    UseSimpleLineCollision = line,
                    UseSimpleBoxCollision = box,
                    CollisionModel = mesh.Object138 != 0 ? Model(rd, mesh.Object138.ToString()) : null,
                };
            }
        }

        // UE2EmitterViews.MeshOf: an emitter's UStaticMesh reference (a map raw index, or a class default's path) as the
        // vertex stream and box the emitter bodies read.
        public static Func<object, IUE2EmitterMesh> EmitterMeshes(StaticMeshes assets, UEPackageReader reader)
            => r => RefOf(r) is var k && k != "obj" ? new EmitterMesh(assets.Mesh(reader, k).Mesh)
                : throw new InvalidDataException($"an emitter mesh reference {r}");
        sealed class EmitterMesh : IUE2EmitterMesh
        {
            readonly UE2StaticMesh _m;
            public EmitterMesh(UE2StaticMesh m) => _m = m;
            public int VertexCount => _m.Vertices.Length;                 // [mesh + 0x70]
            public Vector3 Position(int i) => _m.Vertices[i].Position;    // [mesh + 0x6c] + 24 i
            public Vector3 Normal(int i) => _m.Vertices[i].Normal;
            public uint Color(int i) => _m.ColorStream.Colors[i];         // [mesh + 0x8c] + 4 i
            public FBox BoundingBox => _m.BoundingBox;                    // mesh + 0x2c
        }

        // AActor::GetPrimitive's object for a booted level's actors (UEHp3ActorViews.PrimitiveOf) and a brush's model
        // (BrushModelOf); a fluid surface's from `fluid` (the level's fluid state), a projector's from `projector` (the level's
        // projector table). A kind not built here (terrain, anti-portal) is null: the world does not put the actor in the octree
        // and counts it.
        public static (Func<UEObject, UEOctreePrimitive> Primitive, Func<UEObject, UEOctreePrimitive> BrushModel) Resolvers(
            StaticMeshes assets, UEClassRegistry reg, UEPackageReader reader, UE2Level level, IReadOnlyList<UEObject> loaded,
            Func<UEObject, UEOctreePrimitive> fluid = null, Func<UEObject, UEOctreePrimitive> projector = null)
        {
            // UStaticMesh's triangle with no skin and no mesh material: the Material class default's DefaultMaterial
            var matDefaults = new UEObject { Class = reg.Find("Engine", "Material") ?? throw new InvalidDataException("class Engine.Material not loaded") };
            matDefaults.LoadDefaults();
            UEHp3StaticMeshPrimitive.DefaultMaterial = matDefaults.GetProp("DefaultMaterial") ?? throw new InvalidDataException("Material.DefaultMaterial is None");
            var withSectors = new HashSet<UEObject>(ReferenceEqualityComparer.Instance);
            for (int k = 0; k < loaded.Count; k++)
            {
                UEObject a = loaded[k];
                if (a is null || !UEInterpreter.ClassIsA(a.Class, "TerrainInfo")) continue;
                PackageExport e = reader.Exports[level.Actors[k] - 1];
                var d = UETaggedProperties.Export(reader, e, a.Class, i => null);
                if (UE2TerrainReader.ReadTerrainInfo(new RawReader(reader.Data) { Position = e.Offset + d.End, Names = reader.NameTable }, reader.Version).Sectors.Length != 0)
                    withSectors.Add(a);
            }
            // the model of a Brush reference, kept per reference object like the meshes below
            var modelOf = new Dictionary<object, UEHp3ModelPrimitive>(ReferenceEqualityComparer.Instance);
            UEOctreePrimitive Brush(UEObject a)
            {
                object r = a.GetProp(PK.Brush);
                if (!Set(r)) return null;
                if (r is not (UEMapRef or UEResourceRef)) return assets.Model(reader, RefOf(r));
                if (!modelOf.TryGetValue(r, out var m)) modelOf[r] = m = assets.Model(reader, RefOf(r));
                return m;
            }
            // the mesh of a StaticMesh reference (immutable UEMapRef / UEResourceRef), kept per reference object: Prim runs per
            // actor per collision query, and the reference text, its parse and the import path were made again each time
            var meshOf = new Dictionary<object, UEHp3StaticMeshPrimitive>(ReferenceEqualityComparer.Instance);
            UEHp3StaticMeshPrimitive Mesh(object r)
            {
                if (r is not (UEMapRef or UEResourceRef)) return assets.Mesh(reader, RefOf(r));
                if (!meshOf.TryGetValue(r, out var m)) meshOf[r] = m = assets.Mesh(reader, RefOf(r));
                return m;
            }
            UEOctreePrimitive Prim(UEObject a) => UEHp3ActorPrimitive.Kind(a, true, withSectors.Contains(a)) switch
            {
                UEHp3PrimitiveKind.CollBox => UEHp3CollBoxPrimitive.Instance,
                UEHp3PrimitiveKind.StaticMesh => Mesh(a.GetProp(PK.StaticMesh)),
                UEHp3PrimitiveKind.Brush => Brush(a),
                UEHp3PrimitiveKind.Mesh or UEHp3PrimitiveKind.Cylinder => UEOctreeCylinderPrimitive.Instance,
                UEHp3PrimitiveKind.FluidSurface => fluid?.Invoke(a),
                UEHp3PrimitiveKind.Projector => projector?.Invoke(a),
                _ => null,
            };
            return (Prim, Brush);
        }

        // A placed TerrainInfo's collision data: the tags (sector size, Inverted, TerrainMap, the two bitmaps) from the actor,
        // the heightmap data and sector boxes from its export.
        public static Func<UEObject, UEHp3Terrain> TerrainResolver(string root, UEClassRegistry reg, UEPackageReader reader, UE2Level level, IReadOnlyList<UEObject> loaded)
        {
            var tc = new UEHp3TerrainLoad.Ctx { Root = root, Reg = reg };
            tc.Readers[reader.PackageName] = reader;
            UClass objCls = reg.Find("Core", "Object");
            var made = new Dictionary<UEObject, UEHp3Terrain>(ReferenceEqualityComparer.Instance);
            // export of each placed actor, taken now: the loaded list is aligned with ULevel::Actors only until the first spawn
            var exportOf = new Dictionary<UEObject, int>(ReferenceEqualityComparer.Instance);
            for (int k = 0; k < loaded.Count; k++) if (loaded[k] is { } o) exportOf[o] = level.Actors[k];
            static uint[] Bits(object o) => o is IList l ? l.Cast<object>().Select(x => unchecked((uint)Convert.ToInt32(x))).ToArray() : Array.Empty<uint>();
            // the miss in its own function: its lambda's closure over `a` was made on every call, a hit included (allocation only)
            return a => made.TryGetValue(a, out var t) ? t : Make(a);
            UEHp3Terrain Make(UEObject a)
            {
                if (!exportOf.TryGetValue(a, out int idx)) throw new InvalidOperationException($"{a.GetProp("Name")}: a TerrainInfo not placed in the map");
                PackageExport e = reader.Exports[idx - 1];
                var d = UETaggedProperties.Export(reader, e, a.Class, i => i);
                var ti = UE2TerrainReader.ReadTerrainInfo(new RawReader(reader.Data) { Position = e.Offset + d.End, Names = reader.NameTable }, reader.Version);
                var boxes = new FBox[ti.Sectors.Length];
                for (int s = 0; s < boxes.Length; s++)
                {
                    PackageExport se = reader.Exports[ti.Sectors[s] - 1];
                    var sd = UETaggedProperties.Export(reader, se, objCls, i => i);
                    boxes[s] = UE2TerrainReader.ReadTerrainSector(new RawReader(reader.Data) { Position = se.Offset + sd.End, Names = reader.NameTable }, reader.Version).Box48;
                }
                return made[a] = new UEHp3Terrain
                {
                    HeightmapX = ti.HeightmapX,
                    HeightmapY = ti.HeightmapY,
                    SectorsX = ti.SectorsX,
                    SectorsY = ti.SectorsY,
                    TerrainSectorSize = Iv(a.GetProp("TerrainSectorSize")),
                    Inverted = B(a, "Inverted"),
                    HasTerrainMap = a.GetProp("TerrainMap") is not null,
                    Vertices = ti.Vertices,
                    ToHeightmap = ti.ToHeightmap,
                    QuadVisibilityBitmap = Bits(a.GetProp("QuadVisibilityBitmap")),
                    EdgeTurnBitmap = Bits(a.GetProp("EdgeTurnBitmap")),
                    SectorBoxes = boxes,
                    // PostLoad's dominant-material array from the layers' alpha maps (UEHp3TerrainLoad: the textures' first mips);
                    // a quad's entry is the actor's Layers[i].Texture value
                    QuadDomMaterial = UEHp3TerrainCollision.BuildQuadDomMaterial(
                        UEHp3TerrainLoad.Load(tc, reader, e, UEHp3TerrainLoad.Flat(reader, e, a.Class).Tags, d.End, objCls, $"{reader.PackageName}:{idx}").T,
                        i => ((a.GetProp("Layers") as IList)?[i] as UEObject)?.GetProp("Texture")),
                };
            }
        }

        // A booted level's resolver for UEHp3AnimNatives.SkeletalMeshOf / VertMeshOf: a Mesh property value (an export or
        // import index of the map, or a path) to its USkeletalMesh (UEHp3SkeletalMeshAsset) or UVertMesh (UE2VertMesh) export,
        // read once per export; another class or None is null. The import's file is the path's first part, found in Maps,
        // Animations and System; a path names one object per class (a mesh and its animation share the name), so the
        // export is looked up by path and class. Second result: the level's MeshAnimation resolver (by path), one object per export.
        // A UVertMesh's Materials (+0x70) as MeshResolver read it: the map's by index, another package's by path (the frame's
        // mesh draw resolves them).
        public static readonly System.Runtime.CompilerServices.ConditionalWeakTable<UE2VertMesh, object[]> VertMeshMaterials = new();

        public static (Func<object, object> Mesh, Func<UEResourceRef, UE2MeshAnimation> Anim) MeshResolver(string root, UEPackageReader map)
        {
            // package name -> its file as the linker found it (appFindPackageFile, UEInstallPath.PackageFile; null: none), kept
            // per resolver so a hit allocates no substring
            var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var filesBySpan = files.GetAlternateLookup<ReadOnlySpan<char>>();
            var readers = new Dictionary<string, UEPackageReader>(StringComparer.OrdinalIgnoreCase) { [map.PackageName] = map };
            var made = new Dictionary<(string, int), object>();
            var anims = new Dictionary<(string, int), UE2MeshAnimation>();
            var objCls = UEClassRegistry.Shared.Find("Core", "Object") ?? throw new InvalidDataException("Core.Object class not found");
            (UEPackageReader, int) Find(UEPackageReader from, int idx, string path, string cls)
            {
                if (idx > 0) return (from, idx);
                path ??= from.ObjectFullPath(idx) ?? throw new InvalidDataException($"import {idx} of {from.PackageName}");
                int dot = path.IndexOf('.');
                if (dot < 0) throw new InvalidDataException($"{path}: no package file");
                if (!filesBySpan.TryGetValue(path.AsSpan(0, dot), out string file)) files[path[..dot]] = file = UEInstallPath.PackageFile(root, path[..dot]);
                if (file is null) throw new InvalidDataException($"{path}: no package file");
                if (!readers.TryGetValue(file, out UEPackageReader rd)) readers[file] = rd = UEPackageReader.Shared(file);
                int other = 0;
                foreach (int i in rd.ExportsAt(path))
                {
                    if (cls.Equals(rd.ClassName(rd.Exports[i - 1]), StringComparison.OrdinalIgnoreCase)) return (rd, i);
                    other = i;
                }
                if (other != 0) return (rd, other);   // the object is of another class
                throw new InvalidDataException($"{path} not found in {file}");
            }
            object Read(UEPackageReader rd, int exp, string cls)
            {
                PackageExport e = rd.Exports[exp - 1];
                var d = UETaggedProperties.Export(rd, e, objCls, i => i);
                var r = new RawReader(rd.Data) { Position = e.Offset + d.End, Names = rd.NameTable };
                return cls switch
                {
                    "SkeletalMesh" => UE2MeshReader.ReadSkeletalMesh(r, rd.Version),
                    "VertMesh" => UE2MeshReader.ReadVertMesh(r, rd.Version),
                    _ => UE2MeshAnimationReader.Read(r, rd.Version),
                };
            }
            // a sequence notify's object (+8): the map's object by index, another package's by path (UEHp3AnimNatives.NotifyObjectOf)
            void NotifyObjects(UEPackageReader rd, FMeshAnimSeq[] seqs)
            {
                foreach (FMeshAnimSeq q in seqs)
                    for (int k = 0; k < q.Notifys1C.Length; k++)
                        if (q.Notifys1C[k].Object08 != 0)
                            q.Notifys1C[k].Obj = ReferenceEquals(rd, map) ? q.Notifys1C[k].Object08
                                : new UEResourceRef("Object", null, rd.ObjectFullPath(q.Notifys1C[k].Object08) ?? throw new InvalidDataException($"notify object {q.Notifys1C[k].Object08} of {rd.PackageName}"));
            }
            // The answer for a path reference depends only on its ObjectPath (Find and the VertMesh retry read nothing else)
            // and, after the first call, is the `made` / `anims` entry (or null) again: kept per path (the frame and the
            // animation natives ask per actor per tick).
            var byPath = new Dictionary<string, object>(StringComparer.Ordinal);
            var animByPath = new Dictionary<string, UE2MeshAnimation>(StringComparer.Ordinal);
            return (v => v is UEResourceRef pr && pr.ObjectPath is { } op
                ? (byPath.TryGetValue(op, out object known) ? known : byPath[op] = MeshOf(v))
                : MeshOf(v),
                r => r.ObjectPath is { } op ? (animByPath.TryGetValue(op, out var known) ? known : animByPath[op] = AnimOf(r)) : AnimOf(r));
            UE2MeshAnimation AnimOf(UEResourceRef r)
            {
                (UEPackageReader ard, int aexp) = Find(map, 0, r.ObjectPath ?? throw new InvalidDataException($"MeshAnimation {r}: no path"), "MeshAnimation");
                if (!"MeshAnimation".Equals(ard.ClassName(ard.Exports[aexp - 1]), StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException($"{r.ObjectPath}: a {ard.ClassName(ard.Exports[aexp - 1])}, not a MeshAnimation");
                return Anim(ard, aexp);
            }
            object MeshOf(object v)
            {
                (UEPackageReader rd, int exp) = v switch
                {
                    null => (null, 0),
                    UEMapRef r => r.Index == 0 ? (null, 0) : Find(map, r.Index, null, "SkeletalMesh"),
                    UEResourceRef p => Find(map, 0, p.ObjectPath ?? throw new InvalidDataException($"Mesh {p}: no path"), "SkeletalMesh"),
                    _ => throw new InvalidDataException($"Mesh value {v.GetType().Name}"),
                };
                // a path with no USkeletalMesh of that name: its UVertMesh, if any
                if (rd is not null && v is UEResourceRef vp && !"SkeletalMesh".Equals(rd.ClassName(rd.Exports[exp - 1]), StringComparison.OrdinalIgnoreCase))
                    (rd, exp) = Find(map, 0, vp.ObjectPath, "VertMesh");
                if (rd is null) return null;
                string cls = rd.ClassName(rd.Exports[exp - 1]);
                if (made.TryGetValue((rd.PackageName, exp), out var m)) return m;
                if ("VertMesh".Equals(cls, StringComparison.OrdinalIgnoreCase))
                {
                    var vm = (UE2VertMesh)Read(rd, exp, "VertMesh");
                    NotifyObjects(rd, vm.AnimSeqs15C);
                    VertMeshMaterials.AddOrUpdate(vm, Array.ConvertAll(vm.Objects70, i => i == 0 ? null : ReferenceEquals(rd, map) ? (object)i
                        : new UEResourceRef("Object", null, rd.ObjectFullPath(i) ?? throw new InvalidDataException($"material {i} of {rd.PackageName}"))));
                    return made[(rd.PackageName, exp)] = vm;
                }
                if (!"SkeletalMesh".Equals(cls, StringComparison.OrdinalIgnoreCase)) return null;
                var mesh = (UE2SkeletalMesh)Read(rd, exp, "SkeletalMesh");
                if (mesh.Object224 != 0) throw new InvalidDataException($"{rd.ObjectFullPath(exp)}: USkeletalMesh +0x224 set (none in shipped HP3)");
                UE2MeshAnimation anim = null;
                if (mesh.Object220 != 0)
                {
                    (UEPackageReader ard, int aexp) = Find(rd, mesh.Object220, null, "MeshAnimation");
                    if (!"MeshAnimation".Equals(ard.ClassName(ard.Exports[aexp - 1]), StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException($"{rd.ObjectFullPath(exp)}: +0x220 is a {ard.ClassName(ard.Exports[aexp - 1])}");
                    anim = Anim(ard, aexp);
                }
                // the mesh's materials (+0x70) as references UEHp3World.LoadedObject resolves: the map's by index, another package's by path
                var mats = Array.ConvertAll(mesh.Objects70, i => i == 0 ? null : ReferenceEquals(rd, map) ? (object)i
                    : new UEResourceRef("Object", null, rd.ObjectFullPath(i) ?? throw new InvalidDataException($"material {i} of {rd.PackageName}")));
                return made[(rd.PackageName, exp)] = new UEHp3SkeletalMeshAsset { Mesh = mesh, DefaultAnim = anim, Materials = mats };
            }
            UE2MeshAnimation Anim(UEPackageReader ard, int aexp)
            {
                if (anims.TryGetValue((ard.PackageName, aexp), out var known)) return known;
                var anim = (UE2MeshAnimation)Read(ard, aexp, "MeshAnimation");
                NotifyObjects(ard, anim.AnimSeqs48);
                return anims[(ard.PackageName, aexp)] = anim;
            }
        }

        // UE2EmitterViews.Load: a class-default subobject (HGame.SaveBookFX.SpriteEmitter12, GUI.GUIController.GUIMenuFont) from
        // its package in System, its tagged properties over the class defaults; an object it references stays a reference (a
        // mesh one stops in its view).
        public static Func<UEResourceRef, UEObject> SubobjectLoader(string root, UEClassRegistry reg)
        {
            var readers = new Dictionary<string, UEPackageReader>(StringComparer.OrdinalIgnoreCase);
            return r =>
            {
                string path = r.ObjectPath;
                int dot = path.IndexOf('.');
                string file = dot > 0 ? UEInstallPath.ScriptPackageFile(root, path[..dot]) : null;
                if (file is null) throw new InvalidDataException($"{path}: no package file");
                if (!readers.TryGetValue(file, out UEPackageReader rd)) readers[file] = rd = UEPackageReader.Shared(file);
                // a UClass export (class None) is the registry's script class, never an object made here: a package may hold a
                // class and an object of the same name (kwGame's class CompanionTrigger and its Texture CompanionTrigger, the
                // class's default sprite), and the object is the one asked for
                foreach (int i in rd.ExportsAt(path).Where(x => rd.ClassName(rd.Exports[x - 1]) != "None").Take(1))
                {
                    string cn = rd.ClassName(rd.Exports[i - 1]);
                    UClass c = reg.Find("Engine", cn) ?? reg.Find(cn) ?? throw new InvalidDataException($"{path}: class {cn}");
                    var o = new UEObject { Class = c };
                    o.LoadDefaults();
                    // a reference out of the subobject: by path, as a class default's (an index is the map's own)
                    foreach (var wr in UETaggedProperties.Export(rd, rd.Exports[i - 1], c, x => x == 0 ? null : new UEResourceRef("Object", null, rd.ObjectFullPath(x))).Writes) UETaggedProperties.Apply(o, wr);
                    LinkerMade.AddOrUpdate(o, new Made(path, CreateExportFlags(rd.Exports[i - 1]), true));
                    return o;
                }
                throw new InvalidDataException($"{path} not found in {file}");
            };
        }

        // An object of another package by its full path (Package.Group.Name), loaded once per process with its tagged
        // properties over its class's defaults (an object it references stays a reference by path). The package file is
        // appFindPackageFile's (UEInstallPath.PackageFile: Default.ini [Core.System] Paths in order). A package or object
        // that is not found stops.
        static readonly Dictionary<string, UEObject> PackageObjects = new(StringComparer.OrdinalIgnoreCase);
        // The full path an object of the shared package cache was loaded by (null: not loaded through it).
        public static string LoadedPath(UEObject o)
        {
            foreach (var kv in PackageObjects) if (ReferenceEquals(kv.Value, o)) return kv.Key;
            return null;
        }
        // An object of another package as its linker made it (PackageObjectLoader's, or a class-default subobject of
        // SubobjectLoader's): its full path and UObject::ObjectFlags, the export's serialized flags masked by
        // ULinkerLoad::CreateExport FUN_101312e0 (`and ecx, 0x67f01a5; or ecx, 0x1000200` [HP3 Core 0x10131449], the flags of its
        // StaticConstructObject; RF_Public 4 survives the mask, RF_Transient 0x4000 does not). False: not made by these loaders.
        // A new level: an object script or a native made into a package's object (MovieTexture.Movie: the texture lives for the
        // process) is given the new level's interpreter; the old one held its whole level in memory.
        internal static void Rehome(UEInterpreter interp)
        {
            foreach (UEObject o in PackageObjects.Values)
                foreach (var kv in o.Props) if (kv.Value is UEObject { Interp: not null } made) made.Interp = interp;
        }
        // The packages' objects (UE2EmitterViews.Rehome: the emitter objects among them; the poison check's walk, UEHp3Boot.CheckSession).
        internal static UEObject[] Objects() => System.Linq.Enumerable.ToArray(PackageObjects.Values);
        // Weak: a strong table kept every object of every level left, and through the emitters' views the levels themselves.
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<UEObject, Made> LinkerMade = new();
        sealed record Made(string Path, uint Flags, bool Subobject);
        static uint CreateExportFlags(PackageExport e) => (e.Flags & 0x67f01a5u) | 0x1000200u;
        public static bool MadeByLinker(UEObject o, out string path, out uint flags, out bool subobject)
        {
            bool hit = LinkerMade.TryGetValue(o, out Made r);
            (path, flags, subobject) = hit ? (r.Path, r.Flags, r.Subobject) : default;
            return hit;
        }
        // An object a native made outside any linker with explicit RF_ flags (UWindowsViewport::CreateNativeFont: RF_Public),
        // its UObject::ObjectFlags; 0 when not recorded.
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<UEObject, System.Runtime.CompilerServices.StrongBox<uint>> NativeMade = new();
        public static void MadeByNative(UEObject o, uint flags) => NativeMade.AddOrUpdate(o, new(flags));
        public static uint NativeMadeFlags(UEObject o) => NativeMade.TryGetValue(o, out var b) ? b.Value : 0u;
        public static Func<string, UEObject> PackageObjectLoader(string root, UEClassRegistry reg)
        {
            var readers = new Dictionary<string, UEPackageReader>(StringComparer.OrdinalIgnoreCase);
            // the miss in a function of its own: a hit allocates no closure of the miss's lambdas
            return path => PackageObjects.TryGetValue(path, out UEObject done) ? done : Load(path);
            UEObject Load(string path)
            {
                int dot = path.IndexOf('.');
                string pkg = dot > 0 ? path[..dot] : throw new InvalidDataException($"{path}: no package");
                string file = UEInstallPath.PackageFile(root, pkg) ?? throw new InvalidDataException($"{path}: package {pkg} not found on the Paths");
                if (!readers.TryGetValue(file, out UEPackageReader rd)) readers[file] = rd = UEPackageReader.Shared(file);
                // a UClass export (class None) is the registry's script class, never an object made here: a package may hold a
                // class and an object of the same name (kwGame's class CompanionTrigger and its Texture CompanionTrigger, the
                // class's default sprite), and the object is the one asked for
                foreach (int i in rd.ExportsAt(path).Where(x => rd.ClassName(rd.Exports[x - 1]) != "None").Take(1))
                {
                    string cn = rd.ClassName(rd.Exports[i - 1]);
                    UClass c = reg.Find("Engine", cn) ?? reg.Find(cn) ?? throw new InvalidDataException($"{path}: class {cn} not loaded");
                    var o = new UEObject { Class = c };
                    o.LoadDefaults();
                    foreach (var wr in UETaggedProperties.Export(rd, rd.Exports[i - 1], c, x => x == 0 ? null : new UEResourceRef("Object", null, rd.ObjectFullPath(x))).Writes) UETaggedProperties.Apply(o, wr);
                    LinkerMade.AddOrUpdate(o, new Made(path, CreateExportFlags(rd.Exports[i - 1]), false));
                    return PackageObjects[path] = o;
                }
                throw new InvalidDataException($"{path} not found in {file}");
            }
        }
    }
}
