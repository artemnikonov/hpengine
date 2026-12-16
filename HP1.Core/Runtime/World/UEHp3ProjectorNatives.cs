// HP3 (D-93, stage 5): the Projector script natives (bound by name) over the Core projector bodies of UE2Projector.cs.
// The native members the bodies write (Matrix, GradientMatrix, Box, FrustumVertices, FrustumPlanes, RenderInfo of the
// projector; Projectors / StaticMeshProjectors of an actor) are declared `const transient` script fields holding native
// matrices and heap pointers: they live in this per-level table, not in the objects' properties. No shipped script reads
// them (the decompiled text of every HP3 System/*.u and map: only the natives touch them). Report:
// the stage notes (stage5_projectors.md).
using System;
using System.Collections.Generic;
using HP1.Core;
using HP1.UEScript.Render;

namespace HP1.UEScript
{
    public sealed class UEHp3Projectors
    {
        public static readonly string[] NativeNames = { "AttachProjector", "DetachProjector", "AbandonProjector", "AttachActor", "DetachActor" };

        // The level loader's inputs: the BSP model (XLevel +0x90) and a surface's Material object, a zone actor's terrains'
        // render data (ZoneInfo +0x418 / +0x41c; the frame draws the same objects), the render device caps CheckComputeDataOnLoad reads.
        public static UE2Model Model;
        public static Func<int, UEObject> SurfaceMaterialObject;
        public static Func<UEObject, IReadOnlyList<UE2TerrainRenderData>> ZoneTerrains;
        public static UE2TerrainDevice TerrainDevice;
        public static UEHp3Projectors Current;
        public static Func<UEObject, UEHp3StaticMeshPrimitive> StaticMeshOf;   // an actor's StaticMesh (+0x44) as the level's loader reads it
        public readonly UE2MaterialGraph SurfaceGraph;   // the level's material graph (see the constructor)   // the running level's table (the frame's RenderLevel reads its level list)

        readonly UEHp3Level _level;
        readonly Dictionary<UEObject, UE2Projector> _projectors = new(ReferenceEqualityComparer.Instance);
        readonly Dictionary<UEObject, List<UE2ProjectorRenderInfo>> _actorProjectors = new(ReferenceEqualityComparer.Instance);   // AActor +0x244
        public readonly UE2ProjectorWorld World = new();
        public List<UE2ProjectorRenderInfo> LevelProjectors => World.LevelProjectors;   // XLevel +0x1138
        public UE2Projector ProjectorOf(UEObject o) => _projectors.TryGetValue(o, out var p) ? p : null;
        public IReadOnlyList<UE2ProjectorRenderInfo> ActorProjectors(UEObject a) => _actorProjectors.TryGetValue(a, out var l) ? l : Array.Empty<UE2ProjectorRenderInfo>();
        readonly Dictionary<UEObject, List<UE2StaticProjectorInfo>> _staticMeshProjectors = new(ReferenceEqualityComparer.Instance);   // AActor +0x250
        public List<UE2StaticProjectorInfo> StaticMeshProjectors(UEObject a) => _staticMeshProjectors.TryGetValue(a, out var l) ? l : null;

        static readonly int K_FOV = UEHp3View.Key("FOV"), K_MaxTrace = UEHp3View.Key("MaxTraceDistance"), K_ProjTexture = UEHp3View.Key("ProjTexture"),
            K_GradientTexture = UEHp3View.Key("GradientTexture"), K_MBO = UEHp3View.Key("MaterialBlendingOp"), K_FBO = UEHp3View.Key("FrameBufferBlendingOp"),
            K_ProjectTag = UEHp3View.Key("ProjectTag"), K_bDynamicAttach = UEHp3View.Key("bDynamicAttach"), K_Tag = UEHp3View.Key("Tag"),
            K_bStatic = UEHp3View.Key("bStatic"), K_TimeSeconds = UEHp3View.Key("TimeSeconds"), K_NetMode = UEHp3View.Key("NetMode"),
            K_Region = UEHp3View.Key("Region"), K_DrawType = UEHp3View.Key("DrawType");
        // Projector +0x408, bit by bit (the class layout)
        static readonly (int Key, uint Bit)[] Flags408 =
        {
            (UEHp3View.Key("bProjectBSP"), 0x1), (UEHp3View.Key("bProjectTerrain"), 0x2), (UEHp3View.Key("bProjectStaticMesh"), 0x4),
            (UEHp3View.Key("bProjectParticles"), 0x8), (UEHp3View.Key("bProjectActor"), 0x10), (UEHp3View.Key("bLevelStatic"), 0x20),
            (UEHp3View.Key("bClipBSP"), 0x40), (UEHp3View.Key("bClipStaticMesh"), 0x80), (UEHp3View.Key("bProjectOnUnlit"), 0x100),
            (UEHp3View.Key("bGradient"), 0x200), (UEHp3View.Key("bProjectOnBackfaces"), 0x400), (UEHp3View.Key("bProjectOnAlpha"), 0x800),
            (UEHp3View.Key("bProjectOnParallelBSP"), 0x1000),
        };

        public UEHp3Projectors(UEHp3Level level)
        {
            _level = level;
            level.Projectors = this;
            Current = this;
            // Attach's gate (and FProjectorRenderInfo::Render's) reads UTexture::__Client [0x10953bb8] +0x5c [HP3 Engine
            // 0x1049450e..0x1049452c]: the client's Projectors (UClient::StaticConstructor, UBoolProperty offset 0x5c [HP3 Engine
            // 0x103efba5..0x103efbb5]), config [WinDrv.WindowsClient] (the Options page's Shadows): SyncClient. +0x2c->+0x58->+0x50 is
            // not identified: the game with its window draws projector shadows (stage4 terrain notes, probe item), so it passes.
            SyncClient();
            World.EncroachingActors = Encroaching;
            World.ActorProjectors = a => List(a.Obj);
            World.TagOf = a => UEHp3View.Get(a.Obj, K_Tag)?.ToString() ?? "None";
            World.IsStatic = a => UEHp3View.Z(a.Obj, K_bStatic);
            World.StaticMeshTarget = StaticMeshTarget;
            // AttachToNode reads the surface material's class and flags, and the projected info keeps that material for the frame:
            // the level's one graph (the frame owner adopts it, UEHp3FrameHost), so a projected surface's material is the node
            // the frame draws (one UMaterial in the original)
            SurfaceGraph = new UE2MaterialGraph(r => Material(r)) { Label = o => UEHp3Assets.LoadedPath(o) ?? o.Class.Name.ToString() };
            World.SurfaceMaterial = s => SurfaceGraph.Node(SurfaceMaterialObject?.Invoke(s));
        }

        // The live client's Projectors (UEHp3Boot.IniKey: the client object's value), after the level loads and after each
        // UClient::PostEditChange (UEHp3Settings: a SET of the client).
        public void SyncClient()
        {
            string v = UEHp3Boot.IniKey(UEHp3Settings.Ini ?? throw new InvalidOperationException("UEHp3Projectors: the boot set no ini"), "WinDrv.WindowsClient", "Projectors");
            World.Engine5C = string.Equals(v, "True", StringComparison.OrdinalIgnoreCase) ? true
                : string.Equals(v, "False", StringComparison.OrdinalIgnoreCase) ? false
                : throw new NotSupportedException($"[WinDrv.WindowsClient] Projectors={v ?? "(absent)"} is not True/False");
        }

        List<UE2ProjectorRenderInfo> List(UEObject a)
        {
            if (!_actorProjectors.TryGetValue(a, out var l)) _actorProjectors[a] = l = new List<UE2ProjectorRenderInfo>();
            return l;
        }

        // What FUN_10493560 reads of a bStatic static mesh actor: its StaticMesh; GetActorRenderData's LocalToWorld (+0x8),
        // WorldToLocal (+0x48), Determinant (+0x88) as FDynamicActor::Update makes them for an actor that is not DT_Mesh with a
        // Mesh (AActor::LocalToWorld, vtable +0xb4); the section material chain; its StaticMeshProjectors (+0x250).
        UE2StaticMeshProjectorTarget StaticMeshTarget(UEOctreeActor a)
        {
            UEObject o = a.Obj;
            if (UEHp3View.B(o, K_DrawType) == 2 && o.GetProp("Mesh") != null)
                throw new NotSupportedException("AProjector::Attach: a bStatic static mesh actor drawn as DT_Mesh (its FDynamicActor matrix is the mesh instance's MeshToWorld)");
            UEHp3StaticMeshPrimitive m = StaticMeshOf?.Invoke(o) ?? throw new NotSupportedException("AProjector::Attach: the static mesh of a bStatic actor (no loader)");
            float[] l2w = UEHp3Matrix.LocalToWorld(a);
            if (!_staticMeshProjectors.TryGetValue(o, out var list)) _staticMeshProjectors[o] = list = new List<UE2StaticProjectorInfo>();
            return new UE2StaticMeshProjectorTarget
            {
                Mesh = m.Mesh,
                LocalToWorld = l2w,
                WorldToLocal = UE2SceneMatrices.Inverse(l2w),
                Determinant = UEHp3CoreMath.Determinant(l2w),
                // [0x10493f28..0x10493f9b] / [0x10493fac..0x10494023]: GetSkin(i), else Materials[i].Material (read past the array
                // in the original: refused), else the Material default object's +0x30
                SectionMaterial = i => SurfaceGraph.Node(Material(a.GetSkin(i)
                    ?? (i < m.Materials.Length ? m.Materials[i] : throw new NotSupportedException($"FUN_10493560: static mesh section {i} past its Materials array"))
                    ?? UEHp3StaticMeshPrimitive.DefaultMaterial)),
                Projectors = list,
            };
        }

        // XLevel->Hash->ActorEncroachmentCheck(GMem, Projector, Location, Rotation, 0x8000, 0) [0x10494954..0x104949bf]
        IEnumerable<UEOctreeActor> Encroaching(UE2Projector p)
        {
            UEHp3World w = _level.World ?? throw new NotSupportedException("AProjector::Attach: no collision hash (the loader makes it)");
            var hits = new List<UEOctreeActor>();
            for (var r = w.Octree.ActorEncroachmentCheck(p.Actor, p.Actor.Location, p.Actor.Rotation, 0x8000, 0, new UE2ProjectorPrimitive(p)); r != null; r = r.Next)
                hits.Add(r.Actor);
            return hits;
        }

        // AEmitter::CheckForProjectors' query (UE2ParticleProjectors.CheckForProjectors): XLevel->Hash (+0xf0) ActorPointCheck(GMem,
        // Location, Extent, TraceFlags, 0, 0) (vtable +0x14); each result actor as a projector (its live members) when it IsA
        // AProjector, else null. No hash: null (NumProjectors 0).
        public IEnumerable<UE2Projector> ParticlePointCheck(UEVector location, UEVector extent, uint traceFlags)
        {
            if (_level.World is not UEHp3World w) return null;
            var r = new List<UE2Projector>();
            for (var c = w.Octree.ActorPointCheck(location, extent, traceFlags, 0, false); c != null; c = c.Next)
                r.Add(c.Actor?.Obj is UEObject o && UEInterpreter.ClassIsA(o.Class, "Projector") ? Sync(o) : null);
            return r;
        }

        // AProjector::GetPrimitive [HP3 0x10491e00] for the collision hash: the projector's native members (zero until the
        // first CalcMatrix, as the transient members of a loaded or spawned projector).
        public UE2ProjectorPrimitive PrimitiveOf(UEObject o)
        {
            if (!_projectors.TryGetValue(o, out var p)) _projectors[o] = p = new UE2Projector();
            return p.Primitive ??= new UE2ProjectorPrimitive(p);
        }

        // The projector's members as the bodies read them, from its object (the native class reads them live on every call).
        UE2Projector Sync(UEObject o)
        {
            if (!_projectors.TryGetValue(o, out var p)) _projectors[o] = p = new UE2Projector();
            p.Actor = _level.Views.Octree(o);
            UEObject tex = Material(UEHp3View.Get(o, K_ProjTexture));
            p.ProjTexture = tex;
            p.ProjUSize = MaterialSize(tex, "USize");   // vtable +0x7c MaterialUSize
            p.ProjVSize = MaterialSize(tex, "VSize");   // vtable +0x80 MaterialVSize
            p.FOV = UEHp3View.I(o, K_FOV);
            p.MaxTraceDistance = UEHp3View.I(o, K_MaxTrace);
            p.MaterialBlendingOp = UEHp3View.B(o, K_MBO);
            p.FrameBufferBlendingOp = UEHp3View.B(o, K_FBO);
            uint f = 0;
            foreach (var (k, bit) in Flags408) if (UEHp3View.Z(o, k)) f |= bit;
            p.Flags408 = f;
            p.Flags410 = UEHp3View.Z(o, K_bDynamicAttach) ? 1u : 0u;
            p.ProjectTag = UEHp3View.Get(o, K_ProjectTag)?.ToString() ?? "None";
            UEObject g = Material(UEHp3View.Get(o, K_GradientTexture));
            p.GradientTexture = g;
            // CalcMatrix reads the GradientTexture's +0x48 (UBitmapMaterial.VSize); another class's +0x48 is not that field
            p.GradientVSize = g == null ? 0 : UEInterpreter.ClassIsA(g.Class, "BitmapMaterial") ? UEValue.ToInt(g.GetProp("VSize") ?? 0)
                : throw new NotSupportedException($"AProjector::CalcMatrix: GradientTexture of class {g.Class?.Name} (its +0x48 is not VSize)");
            UEObject info = _level.Info;
            World.TimeSeconds = UEHp3View.F(info, K_TimeSeconds);
            World.LevelInfo5B4 = UEHp3View.B(info, K_NetMode);
            return p;
        }

        // A material reference of a live object: the object, or a map / package reference loaded by the level's loader
        // (UEHp3World.LoadedObject).
        UEObject Material(object r) => r is null or UEObject ? (UEObject)r
            : (_level.World ?? throw new NotSupportedException($"material reference {r}: no level loader")).LoadedObject(r);

        // UMaterial::MaterialUSize / MaterialVSize (vtable +0x7c / +0x80) over a live object: the classes UEMaterialCompiler.MaterialSize
        // answers for the frame's material nodes (BitmapMaterial its USize / VSize, Modifier its Material, Shader Diffuse or else
        // SelfIllumination, Combiner the larger of Material1 / Material2, any other 0), read live: a projector's texture is
        // script state (ShadowProjector allocates it from the object pool), not a frame snapshot.
        int MaterialSize(UEObject m, string field)
        {
            if (m is null) return 0;
            bool Is(string c) => UEInterpreter.ClassIsA(m.Class, c);
            UEObject O(string n) => Material(m.GetProp(n));
            if (Is("BitmapMaterial")) return UEValue.ToInt(m.GetProp(field) ?? 0);
            if (Is("Modifier")) return MaterialSize(O("Material"), field);
            if (Is("Shader")) return MaterialSize(O("Diffuse") ?? O("SelfIllumination"), field);
            if (Is("Combiner")) return Math.Max(MaterialSize(O("Material1"), field), MaterialSize(O("Material2"), field));
            return 0;
        }

        // Original: Engine.dll ?Destroy@AProjector@@UAEXXZ [HP3 0x10324050] (thunk 0x10304c41; AProjector vtable +0x28, reached
        // from ULevel::DestroyActor's ConditionalDestroy [HP3 0x1042fc8a]): Detach(1) (vtable +0x1a0), then AActor::Destroy
        // (not ported). A projector no native ran for has no RenderInfo: Detach does nothing.
        public void Destroy(UEObject o)
        {
            if (_projectors.TryGetValue(o, out var p)) UE2Projector.Detach(p, UEHp3View.F(_level.Info, K_TimeSeconds), true);
        }

        // What Attach will read of the level, taken before it runs so that a missing input stops before any write.
        void AttachInputs(UEObject o, UE2Projector p)
        {
            World.ZoneTerrains.Clear();
            World.Model = Model;
            World.Device = TerrainDevice;
            if ((p.Flags410 & 1) != 0) return;
            if ((p.Flags408 & 1) != 0 && Model == null) throw new NotSupportedException("AProjector::Attach bProjectBSP: no BSP model from the level loader");
            if ((p.Flags408 & 2) != 0)
            {
                // Region.Zone (+0xa8) -> +0x418 / +0x41c (ZoneInfo.Terrains)
                var zone = (UEHp3View.Get(o, K_Region) as UEObject)?.GetProp("Zone") as UEObject;
                if (zone?.GetProp("Terrains") is System.Collections.IList { Count: > 0 })
                    World.ZoneTerrains.AddRange(ZoneTerrains?.Invoke(zone) ?? throw new NotSupportedException("AProjector::Attach bProjectTerrain: the zone's terrains have no render data from the level loader"));
            }
        }

        public void Register(Action<int, string, UENativeHandler> pair)
        {
            static UEObject Self(UEFrame f) => f.Context ?? f.Object;
            object Stop(UEInterpreter interp, UEObject self, string what, NotSupportedException e)
            {
                interp.Natives.OnUnknownNative(0, what + ": " + e.Message, self.Class?.Name);
                return null;
            }

            // Original: Engine.dll ?execAttachProjector@AProjector@@QAEXAAUFFrame@@QAX@Z [HP3 0x1048e330]: P_FINISH; Attach (vtable +0x19c)
            pair(0, "AttachProjector", (interp, frame, args) =>
            {
                UEObject self = Self(frame);
                try { var p = Sync(self); AttachInputs(self, p); UE2ProjectorAttach.Attach(p, World); }
                catch (NotSupportedException e) { return Stop(interp, self, "AttachProjector", e); }
                return null;
            });
            // Original: Engine.dll ?execDetachProjector@AProjector@@QAEXAAUFFrame@@QAX@Z [HP3 0x1048e400]: Detach(Force) (vtable +0x1a0)
            pair(0, "DetachProjector", (interp, frame, args) =>
            {
                UEObject self = Self(frame);
                try { UE2Projector.Detach(Sync(self), World.TimeSeconds, args.Length > 0 && args[0] is not null && UEInterpreter.ToBool(args[0])); }
                catch (NotSupportedException e) { return Stop(interp, self, "DetachProjector", e); }
                return null;
            });
            // execAbandonProjector [HP3 0x1048e510] (UE2Projector.Abandon)
            pair(0, "AbandonProjector", (interp, frame, args) =>
            {
                UEObject self = Self(frame);
                try { UE2Projector.Abandon(Sync(self), args.Length > 0 && args[0] is not null ? UEInterpreter.AsFloat(args[0]) : 0f, World.TimeSeconds); }
                catch (NotSupportedException e) { return Stop(interp, self, "AbandonProjector", e); }
                return null;
            });
            // execAttachActor [HP3 0x10492030] / execDetachActor [HP3 0x104921f0] (UE2ProjectorAttach.ExecAttachActor / ExecDetachActor)
            pair(0, "AttachActor", (interp, frame, args) =>
            {
                UEObject self = Self(frame);
                try { UE2ProjectorAttach.ExecAttachActor(args.Length > 0 && args[0] is UEObject a ? List(a) : null, Sync(self), World); }
                catch (NotSupportedException e) { return Stop(interp, self, "AttachActor", e); }
                return null;
            });
            pair(0, "DetachActor", (interp, frame, args) =>
            {
                UEObject self = Self(frame);
                try { UE2ProjectorAttach.ExecDetachActor(args.Length > 0 && args[0] is UEObject a ? List(a) : null, Sync(self)); }
                catch (NotSupportedException e) { return Stop(interp, self, "DetachActor", e); }
                return null;
            });
        }
    }
}
