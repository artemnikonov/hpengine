// HP3 stage 5 (D-93), track actors: the actor part of the Core frame owner, ported from the HP3 Engine.dll disassembly
// (Russian EA release; the Ghidra decompile read alongside):
//  - AActor::RenderRevision (+0x58) and AActor::ClearRenderData's bump;
//  - FDynamicActor (AActor::GetActorRenderData, FDynamicActor::Update, AActor::UpdateRenderData with UModel::BoxLeaves and
//    the zone ambient) and FDynamicLight (AActor::GetLightRenderData, FDynamicLight::Update for the light types the shipped
//    maps use);
//  - ULevel::BuildRenderData's game part (zone AmbientVector, the per-leaf static actor lists Level +0x1120, the static mesh
//    batches through UE2StaticMeshBatching);
//  - RenderLevel's collection of the dynamic actors and the root lights [0x104be6a0..0x104be8d1], the leaf body FUN_104bbf60,
//    the zone-0 list [0x104bf7b0], FLevelSceneNode::FilterActor, the per-actor render FUN_104bb6b0 and FDynamicActor::Render
//    for DT_StaticMesh actors (UE2StaticMeshDraw);
//  - DT_Mesh actors (stage 5, track characters): MeshToWorld and the mesh instance's bounds in FDynamicActor::Update, their
//    Materials in FUN_10499430, the root bone's offset of the lit sphere in FUN_104bb6b0, and the instance's Render
//    (UE2SkeletalRender / UE2VertMeshRender) in FDynamicActor::Render; the actors attached to its bones
//    (USkeletalMesh::SetAttachmentLocation, then their own render: stage 5, track chars2).
// What a frame reaches and this file does not port stops loudly (NotSupportedException) or, for one actor whose kind is not
// ported, leaves that actor undrawn with a line in UE2LevelFrame.NotPorted - never a stand-in.
// Rendering takes no random numbers here. Writes to game objects the original's render makes (StaticFilterState +0x5c,
// LastRenderTime +0xbc, a bCorona actor's DrawType, zone AmbientVector, a bone-attached actor's Location and Rotation) are
// made here, in Core.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Vector3 = HP1.UEScript.UEVector;
using HP1.Core;

namespace HP1.UEScript.Render
{
    // AActor::RenderRevision (+0x58): FDynamicActor / FDynamicLight recompute when their +4 differs from it.
    public static class UE2RenderRevision
    {
        static readonly ConditionalWeakTable<UEObject, StrongBox<int>> rev = new();
        public static int Of(UEObject a) => rev.TryGetValue(a, out var b) ? b.Value : 0;

        // Original: Engine.dll ?ClearRenderData@AActor@@QAEXXZ [HP3 thunk 0x10301280, body 0x103e54a0]: RenderRevision + 1; outside
        // the editor an actor with an AntiPortal (+0x29c) also leaves the Level +0x112c list of each of its leaves' zones
        // (FUN_103d3e10, every occurrence): UE2LevelRender.AntiPortalCleared, the level render that holds the lists.
        public static void Clear(UEObject a)
        {
            rev.GetOrCreateValue(a).Value++;
            if (a.GetProp(PK.AntiPortal) == null) return;
            lock (LevelRenders)
            {
                LevelRenders.RemoveAll(w => !w.TryGetTarget(out _));
                foreach (var w in LevelRenders) if (w.TryGetTarget(out UE2LevelRender r)) r.AntiPortalCleared(a);
            }
        }
        // Weak: a level render goes with its level (a subscription kept every level left in memory).
        internal static readonly List<WeakReference<UE2LevelRender>> LevelRenders = new();
    }

    // FDynamicActor, 0xec bytes.
    public sealed class UE2DynamicActor
    {
        public readonly UEObject Actor;                  // +0x00
        public readonly int Id = ++_ids; static int _ids; // the walk's events name an anti-portal by it (the original: its address)
        public int Revision = -1;                        // +0x04
        public float[] LocalToWorld = new float[16];     // +0x08
        public float[] WorldToLocal = new float[16];     // +0x48
        public float Determinant;                        // +0x88
        public FBox Box;                                 // +0x8c
        public FSphere Sphere;                           // +0xa8
        public uint Ambient;                             // +0xb8
        public bool Translucent;                         // +0xbc (FUN_10499430)
        public int FrameStamp;                           // +0xc0
        public FBox LeafBox;                             // +0xc4 (IsValid +0xdc): the box Leaves were found for
        public float ZoneAmbientR, ZoneAmbientG, ZoneAmbientB;   // +0xe0..+0xe8
        public int[] Leaves = Array.Empty<int>();        // AActor::Leaves (+0xc4), kept here (the script property is not mirrored)
        internal UE2SmActor Sm;                          // the static mesh draw's view of this actor (DT_StaticMesh)
        public UE2DynamicActor(UEObject a) { Actor = a; }
        // The batch stream's view as of this call, written into `into` (null: a new one). The matrices are copied: Update
        // rewrites this object's arrays in place, and the view keeps the values of the call that made it.
        public UE2SmRenderData SmData(UE2SmRenderData into)
        {
            into ??= new UE2SmRenderData();
            Array.Copy(LocalToWorld, into.LocalToWorld, 16);
            Array.Copy(WorldToLocal, into.WorldToLocal, 16);
            into.Determinant = Determinant;
            into.AmbientColor = Ambient;
            into.BoundsCenter = new UEVector(Sphere.X, Sphere.Y, Sphere.Z);
            into.BoundsRadius = Sphere.W;
            return into;
        }
    }

    // FDynamicLight, 0x44 bytes.
    public sealed class UE2DynamicLight
    {
        public readonly UEObject Actor;                  // +0x00
        public int Revision = -1;                        // +0x04
        public float R, G, B, A;                         // +0x08..+0x14
        public UEVector Position, Direction;             // +0x18, +0x24
        public float Radius;                             // +0x30
        public int Int34, Int38;                         // +0x34 (bDynamicLight), +0x38 (changed: bLightChanged or bDeleteMe)
        public int Int3C;                                // +0x3c: the brightness at the actor being lit (UE2LightSelect.Brightness)
        public float Float40 = 1f;                       // +0x40
        public float UpdateTime;                         // Level.TimeSeconds the last Update read (the pulse types' input)
        public readonly UE2WalkLight Walk;               // the walk's view (Source = this)
        public readonly UE2SmLight Sm = new();           // the static mesh code's view
        static int _ids;
        public UE2DynamicLight(UEObject a) { Actor = a; Walk = new UE2WalkLight { Id = ++_ids, Source = this }; }
    }

    // What the actor render reads that is not an actor property: the level's model, its objects, the mesh data.
    public interface IUE2ActorAssets
    {
        UE2Model Model { get; }
        UEObject LevelInfo { get; }                      // Actors[0]
        UEObject MapObject(int index);                   // a map object by the package's raw compact index (Model.Lights, zone actors)
        UE2SmMesh StaticMesh(object meshRef);            // a StaticMesh object's data and section materials (null: None)
        UEMaterialNode Material(object materialRef);     // a material reference's node (null: None)
        UEMaterialNode DefaultMaterial { get; }          // the Material class default's DefaultMaterial
        UE2StaticMeshInstance StaticMeshInstance(object r);   // a StaticMeshInstance object's native data (null: None)
        UE2ConvexVolume ConvexVolume(object r);          // a ConvexVolume object's native data (UConvexVolume::Serialize)
        bool UseStaticMeshBatching { get; }              // Engine +0xa0 bit 2
        bool StaticMeshHasKarmaProps(object meshRef);   // UStaticMesh KarmaProps (+0x17c) != None
        IUE2MeshInstance MeshInstance(UEObject actor);   // Mesh->MeshGetInstance(actor) (vtable +0x94); null: neither a SkeletalMesh nor a VertMesh
        UEMaterialNode[] MeshMaterials(UEObject actor);  // the actor's ULodMesh Materials (+0x70) as nodes
        double ViewportTime { get; }                     // Viewport +0x13c CurrentTime (appSeconds at the frame)
        bool ShowLightStats { get; }                     // XLevel->Engine +0x84 bShowLightStats
        // XLevel->SingleLineCheck(Hit, source, end, start, TraceFlags 0x304, no extent) found nothing
        bool LightLineClear(UEObject source, UEVector end, UEVector start);
        // SetAttachmentLocation's writes: Location and Rotation of an actor attached to a bone (out of / into the collision hash)
        void SetAttachmentLocation(UEObject a, UEVector location, UERotator rotation);
        // AFluidSurfaceInfo's native state (the level's UE2FluidSurface, made by its PostLoad / Spawned; null: none)
        UE2FluidSurface Fluid(UEObject actor);
        // AActor::SetOpacity [HP3 0x103e4a60] (the script-visible part: the actor's TGFB / TGCM skins, OpacityInitted)
        void SetOpacity(UEObject actor, float opacity);
    }

    // ULevel's render data of a running level and the actor half of the frame.
    public sealed class UE2LevelRender : IUE2LightSelectHost
    {
        static X87Ext X(float v) => X87Ext.From(v);
        static X87Ext R(X87Ext v) => X87Ext.Round53(v);
        static bool Bit(UEObject o, int k) => o.GetZ(k);
        // AActor::bHidden (+0x70 bit): the Actor declaration, not a script subclass's own variable of that name (HGame.ImpController
        // declares a bHidden of its own; its spawned controllers keep Actor.bHidden = True from the Controller defaults and are not drawn)
        static bool Hidden(UEObject a) => UEValue.ToBool(a.GetDeclared("Actor", "bHidden"));
        static float Fl(UEObject o, int k) => o.GetF(k);
        static int Int(UEObject o, int k) => o.GetProp(k) is { } v ? Convert.ToInt32(v) : 0;   // unset: 0 (without boxing one)
        static UEObject Obj(UEObject o, int k) => o.GetProp(k) as UEObject;

        readonly IUE2ActorAssets A;
        readonly UE2LightSelect LightSelect = new();   // the per-actor light caches (GCache items)
        readonly Dictionary<UEObject, UE2DynamicActor> actors = new(ReferenceEqualityComparer.Instance);
        readonly Dictionary<UEObject, UE2DynamicLight> lights = new(ReferenceEqualityComparer.Instance);
        public List<UEObject>[] StaticLeafActors;        // Level +0x1120 [leaf]
        public List<UEObject>[] ZoneAntiPortals;         // Level +0x112c [zone]: anti-portal actors, in registration order
        public List<UE2StaticMeshBatch> Batches;         // Level +0x1114
        public UE2StaticMeshBatchList BatchList;         // the scene's FStaticMeshBatchList (ctx +0x340)
        public int FrameNumber;                          // [0x109422ec]: RenderLevel's stamp, + 1 per call [0x104be5b6]
        public readonly SortedDictionary<string, int> Skipped = new(StringComparer.Ordinal);   // actors left undrawn, why

        public UE2LevelRender(IUE2ActorAssets assets) { A = assets; lock (UE2RenderRevision.LevelRenders) UE2RenderRevision.LevelRenders.Add(new(this)); }

        UEObject ZoneActor(int zone) => A.Model.Zones[zone].ZoneActor is int z and > 0 ? A.MapObject(z) ?? A.LevelInfo : A.LevelInfo;

        // ---- ULevel::BuildRenderData
        // Original: not exported: FUN_1043e220 [HP3 0x1043e220] (ULevel vtable +0xfc, ULevel::BuildRenderData), game path: the
        // zones' AmbientVector = FGetHSV(AmbientHue, AmbientSaturation, AmbientBrightness) [0x1043e250..0x1043e2ac]; Level +0x1120
        // one list per leaf, every bStatic actor (Actors order) in the lists of its leaves after GetActorRenderData
        // [0x1043e2c0..]; the anti-portal lists +0x112c (refused by the frame host when any exist); the static mesh batches.
        // ULevel::UpdateTerrainArrays (its first call) is the terrain track's. The port builds it at the level's first frame
        // (LoadMap's call point is not traced; a frames-off run must hash as before).
        public void BuildRenderData(IReadOnlyList<UEObject> levelActors)
        {
            var m = A.Model;
            for (int z = 0; z < m.NumZones; z++)
            {
                var za = ZoneActor(z);
                // FGetHSV [HP3 Engine thunk 0x1030d4b8, body 0x10538af0] (call at 0x1043e28d): HP3's own body (UE2LightMaps.FGetHSV,
                // judged by lightmap_judge); HP1's PC24 body differs by an ulp. AmbientVector is script-visible.
                var v = UE2LightMaps.FGetHSV((byte)Int(za, PK.AmbientHue), (byte)Int(za, PK.AmbientSaturation), (byte)Int(za, PK.AmbientBrightness));
                za.Props.Put("AmbientVector", new UEVector(v.X, v.Y, v.Z));
            }
            StaticLeafActors = new List<UEObject>[m.Leaves.Length];
            for (int i = 0; i < StaticLeafActors.Length; i++) StaticLeafActors[i] = new List<UEObject>();
            foreach (var a in levelActors)
            {
                if (a is null || !Bit(a, PK.bStatic)) continue;
                var d = GetActorRenderData(a, null);
                if (d is null) continue;
                foreach (int leaf in d.Leaves) StaticLeafActors[leaf].Add(a);
            }
            // [0x1043e3bb..]: Level +0x112c, one empty list per model zone (after the static actors' render data)
            ZoneAntiPortals = new List<UEObject>[m.NumZones];
            for (int z = 0; z < m.NumZones; z++) ZoneAntiPortals[z] = new List<UEObject>();
            var sm = new List<UE2SmActor>();
            // the batch streams read each element actor's FDynamicActor (+8) and StaticMeshInstance when first drawn
            foreach (var a in levelActors)
                sm.Add(a is null ? null : actors.TryGetValue(a, out var d) && (byte)Int(a, PK.DrawType) == 8 && a.GetProp(PK.StaticMesh) != null ? Sm(d) : SmActor(a, null));
            Batches = UE2StaticMeshBatching.Build(sm, A.UseStaticMeshBatching, A.DefaultMaterial).Batches;
            BatchList = new UE2StaticMeshBatchList(Batches);
        }

        // The UE2SmActor view of an actor (made once; the per-frame fields are refreshed by the caller).
        UE2SmActor SmActor(UEObject a, UE2DynamicActor d)
        {
            if (d?.Sm is { } have) return have;
            byte dt = (byte)Int(a, PK.DrawType);
            var s = new UE2SmActor
            {
                Key = a,
                LumosType = (byte)Int(a, PK.LumosType),
                bStatic = Bit(a, PK.bStatic),
                bHidden = Hidden(a),
                bDisableSorting = Bit(a, PK.bDisableSorting),
                DrawType = dt,
                NumProjectors = ProjectorsOf(a).Count,
                ScaleGlow = Fl(a, PK.ScaleGlow),
                bUnlit = Bit(a, PK.bUnlit),
            };
            if (dt == 8)
            {
                s.StaticMesh = A.StaticMesh(a.GetProp(PK.StaticMesh));
                s.Skins = a.GetProp(PK.Skins) is IList sk ? MaterialArray(sk) : Array.Empty<UEMaterialNode>();
            }
            if (d is not null) d.Sm = s;
            return s;
        }

        UEMaterialNode[] MaterialArray(IList l)
        {
            var r = new UEMaterialNode[l.Count];
            for (int i = 0; i < r.Length; i++) r[i] = A.Material(l[i]);
            return r;
        }

        // ---- FDynamicActor
        // Original: Engine.dll ?GetActorRenderData@AActor@@QAEPAVFDynamicActor@@XZ [HP3 thunk 0x1030a43e]: made once
        // (??0FDynamicActor@@QAE@PAVAActor@@@Z: +0xc0 0, +4 -1, the leaf box empty), UpdateRenderData when +4 differs from the
        // actor's RenderRevision. Null (with a Skipped line) for an actor kind whose Update is not ported.
        public UE2DynamicActor GetActorRenderData(UEObject a, List<string> notPorted)
        {
            if (!actors.TryGetValue(a, out var d)) actors[a] = d = new UE2DynamicActor(a);
            if (d.Revision == UE2RenderRevision.Of(a)) return d;
            string why = UnportedBounds(a) is { } kind ? $"FDynamicActor::Update: GetRenderBoundingBox of the {kind} primitive" : null;
            if (why is null)
                try { UpdateRenderData(d); }
                catch (NotSupportedException e) { why = e.Message; }
            if (why is null) return d;
            string k = $"{a.Class.Name}: {why}";
            Skipped[k] = Skipped.GetValueOrDefault(k) + 1;
            actors.Remove(a);
            return null;
        }

        // The actor whose UpdateRenderData reaches Update's GetRenderBoundingBox default (the throw below) after only pure work
        // and MeshGetInstance (no bDeleteMe return, not DT_Particle): its primitive kind, answered without the throw, which the
        // port repeats on every call for such an actor (it is never cached); null for every other actor. MeshGetInstance is
        // called here as Update calls it (its first call makes the instance; Update's own call then finds it).
        UEHp3PrimitiveKind? UnportedBounds(UEObject a)
        {
            if (Bit(a, PK.bDeleteMe)) return null;
            byte dt = (byte)Int(a, PK.DrawType);
            if (dt == 10) return null;
            if (dt == 2 && a.GetProp(PK.Mesh) != null)
                try { if (A.MeshInstance(a) is null) return null; }
                catch (NotSupportedException) { return null; }
            var k = UEHp3ActorPrimitive.Kind(a, true, false);
            return k is UEHp3PrimitiveKind.StaticMesh or UEHp3PrimitiveKind.Cylinder or UEHp3PrimitiveKind.CollBox or UEHp3PrimitiveKind.Mesh
                or UEHp3PrimitiveKind.AntiPortal or UEHp3PrimitiveKind.FluidSurface or UEHp3PrimitiveKind.None ? null : k;
        }

        // Original: Engine.dll ?Update@FDynamicActor@@QAEXXZ [HP3 thunk 0x10304eee, body 0x10499690]
        void Update(UE2DynamicActor d)
        {
            var a = d.Actor;
            byte dt = (byte)Int(a, PK.DrawType);
            // +8: DT_Mesh with a Mesh: Mesh->MeshGetInstance(actor) (vtable +0x94) ->MeshToWorld (+0x128) [0x104996c5..0x104996e3];
            // else AActor::LocalToWorld (vtable +0xb4, AActor's body 0x10321510 in every shipped class's vtable)
            IUE2MeshInstance inst = dt == 2 && a.GetProp(PK.Mesh) != null ? Instance(a) : null;
            // AActor::LocalToWorld over the actor object's own five fields (no actor view: the object is the one owner)
            // (allocation only: both matrices are written into this FDynamicActor's own arrays, as the original writes +8 and
            // +0x48; whoever needs the values of an earlier Update copies them: SmData, WalkAntiPortal)
            if (inst is not null) Array.Copy(MeshToWorld(inst), d.LocalToWorld, 16);
            else UEHp3Matrix.LocalToWorld(a.GetV(PK.Location), a.GetR(PK.Rotation), Fl(a, PK.DrawScale), a.GetV(PK.DrawScale3D), a.GetV(PK.PrePivot), d.LocalToWorld);
            UE2SceneMatrices.Inverse(d.LocalToWorld, d.WorldToLocal);
            d.Determinant = UEHp3CoreMath.Determinant(d.LocalToWorld);
            if (dt == 10)
            {
                // [0x10499755..0x1049982d]: the AEmitter cast's BoundingBox (+0x42c, AEmitter::Tick's) as the box; a DT_Particle
                // actor of another class reads through the null cast in the original. GIsEditor only [0x1049979e..0x104997fc]:
                // Initialize, box += Location, ExpandBy. The sphere: FSphere(&Box.Min, 2), the box's Min and Max as points.
                if (!UEInterpreter.ClassIsA(a.Class, "Emitter")) throw new NotSupportedException("FDynamicActor::Update of a DT_Particle actor that is not an AEmitter (a null cast in the original) [0x1049977b]");
                d.Box = UE2EmitterViews.Emitter(a).BoundingBox;
                d.Sphere = UE2Math.Sphere(stackalloc UEVector[] { d.Box.Min, d.Box.Max });
                goto done;
            }
            // AActor::GetPrimitive (vtable +0xc4) then its GetRenderBoundingBox (+0x74) / GetRenderBoundingSphere (+0x78) of the
            // actor, through +8 (FBox::TransformBy [0x1049985b], FSphere::TransformBy [0x10499899])
            FBox box; FSphere sph;
            switch (UEHp3ActorPrimitive.Kind(a, true, false))
            {
                case UEHp3PrimitiveKind.StaticMesh:
                    {
                        // UStaticMesh [HP3 0x10508ab0 / 0x10508ae0]: UPrimitive BoundingBox (+0x2c) / BoundingSphere (+0x48)
                        var m = A.StaticMesh(a.GetProp(PK.StaticMesh)) ?? throw new NotSupportedException("static mesh data not loaded");
                        box = m.Data.BoundingBox; sph = m.Data.BoundingSphere;
                        break;
                    }
                case UEHp3PrimitiveKind.Cylinder:
                case UEHp3PrimitiveKind.CollBox:
                    {
                        // UCollBox (vtable 0x106520f8) does not override +0x74 / +0x78: its slots are UPrimitive's thunks 0x10302c02 /
                        // 0x1030a1a5, the same bodies as the cylinder's (neither reads a virtual of the primitive).
                        // UPrimitive::GetRenderBoundingBox [HP3 0x1048c0b0] with an actor: R = CollisionRadius + 1, H = CollisionHeight + 1
                        // (each stored), FBox((-R, -R, -H), (R, R, H)); GetRenderBoundingSphere [HP3 0x1048c790]
                        float r = (float)((double)Fl(a, PK.CollisionRadius) + 1.0), h = (float)((double)Fl(a, PK.CollisionHeight) + 1.0);
                        box = new FBox { Min = new UEVector(-r, -r, -h), Max = new UEVector(r, r, h), IsValid = 1 };
                        sph = UEHp3ActorNatives.PrimitiveSphere(Fl(a, PK.CollisionRadius), Fl(a, PK.CollisionHeight));
                        break;
                    }
                case UEHp3PrimitiveKind.Mesh:
                    // USkeletalMesh / UVertMesh GetRenderBoundingBox / GetRenderBoundingSphere [HP3 0x104e1480 / 0x10547e20, 0x104e14c0 /
                    // 0x10547ee0]: MeshGetInstance(actor) (vtable +0x94) and its +0x74 / +0x78
                    switch (inst ?? Instance(a))
                    {
                        // Original: Engine.dll ?GetRenderBoundingBox@USkeletalMeshInstance@@UAE?AVFBox@@PBVAActor@@@Z [HP3 thunk 0x1030cd7e, body 0x104e1500]: GetMesh()'s BoundingBox (+0x2c)
                        case UE2SkeletalMeshInstance sk: box = sk.Mesh.BoundingBox; sph = sk.Mesh.BoundingSphere; break;
                        case UE2VertMeshInstance vi: box = vi.GetRenderBoundingBox(); sph = vi.GetRenderBoundingSphere(); break;
                        case var x: throw new NotSupportedException($"FDynamicActor::Update: the bounds of a {x?.GetType().Name} mesh instance");
                    }
                    break;
                case UEHp3PrimitiveKind.AntiPortal:
                    {
                        // UConvexVolume::GetRenderBoundingBox [HP3 thunk 0x1030972d, body 0x1031bd80]: its BoundingBox (+0x70); its
                        // vtable +0x78 is UPrimitive::GetRenderBoundingSphere [HP3 0x1048c790] (UConvexVolume vtable 0x10665208 + 0x78
                        // = 0x1030a1a5): the actor's collision cylinder
                        box = A.ConvexVolume(a.GetProp(PK.AntiPortal)).BoundingBox;
                        sph = UEHp3ActorNatives.PrimitiveSphere(Fl(a, PK.CollisionRadius), Fl(a, PK.CollisionHeight));
                        break;
                    }
                case UEHp3PrimitiveKind.FluidSurface:
                    {
                        // Original: Engine.dll ?GetRenderBoundingBox@UFluidSurfacePrimitive@@UAE?AVFBox@@PBVAActor@@@Z [HP3 thunk 0x10305fe7, body 0x1040e000]
                        // the FluidInfo's (+0x58) FluidBoundingBox (+0x4b8), copied
                        // Original: Engine.dll ?GetRenderBoundingSphere@UFluidSurfacePrimitive@@UAE?AVFSphere@@PBVAActor@@@Z [HP3 thunk 0x1030d06c, body 0x1040e030]
                        // FSphere(&FluidBoundingBox.Min, 2): the box's Min and Max as points
                        var f = A.Fluid(a) ?? throw new NotSupportedException("FDynamicActor::Update: a FluidSurfaceInfo without its native state (never PostLoaded / Spawned)");
                        box = f.FluidBoundingBox;
                        sph = UE2Math.Sphere(stackalloc UEVector[] { box.Min, box.Max });
                        break;
                    }
                case UEHp3PrimitiveKind.None:
                    box = default; UE2Math.Add(ref box, a.GetV(PK.Location));   // FBox(0) += Location [0x104998bd]
                    d.Box = box; d.Sphere = default;
                    goto done;
                default:
                    throw new NotSupportedException($"FDynamicActor::Update: GetRenderBoundingBox of the {UEHp3ActorPrimitive.Kind(a, true, false)} primitive");
            }
            d.Box = UE2Math.TransformBy(box, d.LocalToWorld);
            d.Sphere = UEHp3ActorNatives.TransformBy(sph, d.LocalToWorld);
        done:
            d.Ambient = 0xff000000;                       // [0x104998ec]
            d.Translucent = Translucent(a, dt);
            d.Revision = UE2RenderRevision.Of(a);
        }

        // Original: not exported: FUN_10499430 [HP3 0x10499430] (thunk 0x103088fa): the actor draws sorted. bDisableSorting (+0x70
        // bit 31) -> no. DT_Mesh / 12: a Skin whose RequiresSorting. DT_StaticMesh with a mesh: each section's GetSkin, the mesh's
        // Materials[i].Material, else the Material default's DefaultMaterial. DT_Mesh with a LodMesh: its Materials (+0x70).
        // DT_Brush / AntiPortal / Particle / Sprite: yes. Then the Attached actors (+0x1dc).
        bool Translucent(UEObject a, byte dt)
        {
            if (Bit(a, PK.bDisableSorting)) return false;
            if (dt is 2 or 12)
                foreach (var s in a.GetProp(PK.Skins) as IList ?? Array.Empty<object>())
                    if (A.Material(s) is { } n && UE2MaterialProps.RequiresSorting(n)) return true;
            if (dt == 8 && a.GetProp(PK.StaticMesh) != null)
            {
                var m = A.StaticMesh(a.GetProp(PK.StaticMesh));
                var skins = a.GetProp(PK.Skins) as IList;
                for (int i = 0; i < m.Data.Sections.Length; i++)
                {
                    UEMaterialNode n = skins != null && i < skins.Count ? A.Material(skins[i]) : null;
                    n ??= i < m.Materials.Length ? m.Materials[i] : throw new NotSupportedException($"static mesh section {i} past its Materials array");
                    n ??= A.DefaultMaterial;
                    if (n != null && UE2MaterialProps.RequiresSorting(n)) return true;
                }
            }
            else if (dt == 2 && a.GetProp(PK.Mesh) != null)
            {
                // Mesh IsA ULodMesh [0x1049951c]: its Materials (+0x70), each non-null one's RequiresSorting (vtable +0x84)
                foreach (var n in A.MeshMaterials(a))
                    if (n != null && UE2MaterialProps.RequiresSorting(n)) return true;
            }
            else if (dt is 3 or 11 or 10 or 1) return true;
            foreach (var x in a.GetProp(PK.Attached) as IList ?? Array.Empty<object>())
                if (x is UEObject at && Translucent(at, (byte)Int(at, PK.DrawType))) return true;
            return false;
        }

        // Original: Engine.dll ?UpdateRenderData@AActor@@QAEXXZ [HP3 thunk 0x10304971, body 0x103e3f80], game path (GIsEditor 0)
        void UpdateRenderData(UE2DynamicActor d)
        {
            var a = d.Actor;
            if (Bit(a, PK.bDeleteMe)) return;                                   // +0x70 bit 0x1000 [0x103e3fc3]
            Update(d);
            static bool In(UEVector p, in FBox b) => b.Min.x <= p.x && p.x <= b.Max.x && b.Min.y <= p.y && p.y <= b.Max.y && b.Min.z <= p.z && p.z <= b.Max.z;   // FUN_103da300
            if (d.LeafBox.IsValid != 0 && In(d.Box.Min, d.LeafBox) && In(d.Box.Max, d.LeafBox))
            {
                AmbientColor(d);                                                // [0x103e4049..0x103e4124]
                AntiPortalZones(d);                                             // [0x103e4135..0x103e4197]
                return;
            }
            int phys = Int(a, PK.Physics);
            if (phys == 5)
            {
                // [0x103e41cf]: a cube around the box centre, half side |extent| * 1.2
                var (c, e) = CenterAndExtents(d.Box);
                float size = (float)Math.Sqrt((double)e.x * e.x + (double)e.y * e.y + (double)e.z * e.z);   // FVector::Size (Core): order not read
                d.LeafBox = UE2Math.ExpandBy(new FBox { Min = c, Max = c, IsValid = 1 }, (float)((double)size * 1.2000000476837158));
            }
            else
            {
                d.LeafBox = d.Box;
                if (phys != 0) d.LeafBox = UE2Math.ExpandBy(d.LeafBox, 128f);    // [0x10669994]
            }
            List<int> leaves = UE2TickScratch.List<int>();
            BoxLeaves(A.Model, d.LeafBox, leaves, UE2TickScratch.List<int>());
            // ForcedVisibilityZoneTag (+0x6c) set: the leaves whose zone actor's Tag (+0xc0) differs are removed [0x103e4333]
            if (a.GetProp(PK.ForcedVisibilityZoneTag) is { } tag && !UEHp3Level.NameIsNone(tag))
            {
                int kept = 0;
                for (int i = 0; i < leaves.Count; i++)
                    if (UEHp3Level.NameEq(ZoneActor(A.Model.Leaves[leaves[i]].iZone).GetProp(PK.Tag), tag)) leaves[kept++] = leaves[i];
                leaves.RemoveRange(kept, leaves.Count - kept);
            }
            // (the array is kept when the leaves are the ones it holds)
            if (!SameLeaves(d.Leaves, leaves)) d.Leaves = leaves.ToArray();
            // the brightest zone AmbientVector per channel over the leaves (fcomp: a NaN running value takes the zone's)
            float r = 0, g = 0, b = 0;
            foreach (int l in d.Leaves)
            {
                var v = ZoneActor(A.Model.Leaves[l].iZone).GetV(PK.AmbientVector);
                if (!(r >= v.x)) r = v.x;
                if (!(g >= v.y)) g = v.y;
                if (!(b >= v.z)) b = v.z;
            }
            d.ZoneAmbientR = r; d.ZoneAmbientG = g; d.ZoneAmbientB = b;
            AmbientColor(d);
            AntiPortalZones(d);                                                 // [0x103e4580..]
        }

        // UpdateRenderData's tail (both paths, GIsEditor 0): an actor with DrawType DT_AntiPortal (11) and an AntiPortal joins the
        // Level +0x112c list of each of its leaves' zones (Model Leaves[leaf] +0 iZone), in leaf order, unless already there
        // (FUN_103e3340 [HP3 0x103e3340] on the fast path, the same loop inline on the other).
        static bool SameLeaves(int[] have, List<int> now)
        {
            if (have.Length != now.Count) return false;
            for (int i = 0; i < have.Length; i++) if (have[i] != now[i]) return false;
            return true;
        }
        static bool Holds(List<UEObject> l, UEObject a)
        {
            for (int i = 0; i < l.Count; i++) if (ReferenceEquals(l[i], a)) return true;
            return false;
        }

        void AntiPortalZones(UE2DynamicActor d)
        {
            var a = d.Actor;
            if ((byte)Int(a, PK.DrawType) != 11 || a.GetProp(PK.AntiPortal) == null || d.Leaves.Length == 0) return;
            if (ZoneAntiPortals == null) throw new NotSupportedException("UpdateRenderData: an anti-portal actor before BuildRenderData made Level +0x112c (a bStatic anti-portal)");
            foreach (int leaf in d.Leaves)
            {
                var l = ZoneAntiPortals[A.Model.Leaves[leaf].iZone];
                if (!Holds(l, a)) l.Add(a);
            }
        }

        // ClearRenderData's anti-portal part [0x103e54b1..0x103e5510]: the actor leaves the lists of its leaves' zones
        internal void AntiPortalCleared(UEObject a)
        {
            if (!actors.TryGetValue(a, out var d) || d.Leaves.Length == 0) return;   // no render data: AActor::Leaves empty
            if (ZoneAntiPortals == null) throw new NotSupportedException("ClearRenderData: an anti-portal actor's leaves before BuildRenderData made Level +0x112c");
            foreach (int leaf in d.Leaves) ZoneAntiPortals[A.Model.Leaves[leaf].iZone].RemoveAll(x => ReferenceEquals(x, a));
        }

        // The walk's view of an anti-portal actor's render data: FDynamicActor +8 / +0x8c, the actor's CullDistance pair
        // (+0x2a0 / +0x2a4) and its AntiPortal volume's faces and edges.
        UE2WalkAntiPortal WalkAntiPortal(UE2DynamicActor d)
        {
            var cv = A.ConvexVolume(d.Actor.GetProp(PK.AntiPortal));
            return new UE2WalkAntiPortal
            {
                Id = d.Id,
                LocalToWorld = UE2TickScratch.Copy(d.LocalToWorld),   // a copy: Update writes the FDynamicActor's in place
                Box = d.Box,
                CullDistance = Fl(d.Actor, PK.CullDistance),
                CullDistance2A4 = Fl(d.Actor, PK.CullDistanceSW),
                FacePlanes = cv.FacePlanes,
                FaceVertices = cv.FaceVertices,
                Edges = cv.Edges,
            };
        }

        // FUN_104ba040's list [0x104ba05d..0x104ba0a4]: Level +0x112c [zone] when zone < its count, each entry through
        // GetActorRenderData (in list order; the entries are read live, an update during the loop is seen).
        public IReadOnlyList<UE2WalkAntiPortal> AntiPortals(int zone, List<string> notPorted)
        {
            List<UE2WalkAntiPortal> r = UE2TickScratch.List<UE2WalkAntiPortal>();   // read by the walk's FUN_104ba040 at once
            if (ZoneAntiPortals == null || zone >= ZoneAntiPortals.Length) return r;
            var l = ZoneAntiPortals[zone];
            for (int k = 0; k < l.Count; k++)
                r.Add(WalkAntiPortal(GetActorRenderData(l[k], notPorted) ?? throw new NotSupportedException($"anti-portal {l[k].Class.Name}: render data not ported ({string.Join("; ", Skipped.Keys)})")));
            return r;
        }

        // Core ?GetCenterAndExtents@FBox@@QBEXAAVFVector@@0@Z [HP3 Core 0x10106090]: extent = float(Max - Min) * 0.5, centre = Min + extent
        static (UEVector C, UEVector E) CenterAndExtents(in FBox b)
        {
            float ex = (float)((double)(float)((double)b.Max.x - b.Min.x) * 0.5), ey = (float)((double)(float)((double)b.Max.y - b.Min.y) * 0.5),
                  ez = (float)((double)(float)((double)b.Max.z - b.Min.z) * 0.5);
            return (new UEVector((float)((double)ex + b.Min.x), (float)((double)ey + b.Min.y), (float)((double)ez + b.Min.z)), new UEVector(ex, ey, ez));
        }

        // The ambient colour [0x103e4467..0x103e4521]: AmbientGlow of GetAmbientLightingActor (Base's when bUseLightingFromBase):
        // 255 pulses 0.25 + 0.2 sin(2 pi TimeSeconds / AmbientGlow255Period), else glow / 255 (doubles); per channel the zone
        // ambient plus it, stored; FColor(FPlane(r, g, b, 0)).
        void AmbientColor(UE2DynamicActor d)
        {
            var a = d.Actor;
            var la = Bit(a, PK.bUseLightingFromBase) && Obj(a, PK.Base) is { } bs ? AmbientLightingActor(bs) : a;
            int glow = Int(la, PK.AmbientGlow);
            double gl = glow == 255
                ? Math.Sin((double)Fl(Obj(a, PK.Level) ?? A.LevelInfo, PK.TimeSeconds) * 6.283185307179586 / Fl(a, PK.AmbientGlow255Period)) * 0.20000000298023224 + 0.25
                : glow * 0.00392156862745098;
            d.Ambient = UE2Canvas.FColorFromPlane((float)(gl + d.ZoneAmbientR), (float)(gl + d.ZoneAmbientG), (float)(gl + d.ZoneAmbientB), 0f);
        }

        // Original: Engine.dll ?GetAmbientLightingActor@AActor@@QAEPAV1@XZ [HP3 thunk 0x1030afa1, body 0x103219d0]
        static UEObject AmbientLightingActor(UEObject a)
        {
            while (Bit(a, PK.bUseLightingFromBase) && Obj(a, PK.Base) is { } b) a = b;
            return a;
        }

        // Original: Engine.dll ?BoxLeaves@UModel@@QAE?AV?$TArray@H@@VFBox@@@Z [HP3 thunk 0x10309241] with its walk FUN_1044a4f0
        // [HP3 0x1044a4f0]: from node 0 (a model with nodes); a box whose doubled smallest extent exceeds the largest is tested
        // as a sphere of radius |extent| (stored), else by the box's push-out (|e n| products stored, ((z + y) + x) stored). The
        // distance stays in the register for the back test (< push: iBack, else leaf iLeaf0) and is stored for the front one
        // (-d < push: iFront, else iLeaf1). Front children are walked first (the back one replaces the popped slot).
        public static List<int> BoxLeaves(UE2Model m, in FBox box)
        {
            var leaves = new List<int>();
            BoxLeaves(m, box, leaves, new List<int>());
            return leaves;
        }
        // the same into `leaves` (empty), with `stack` (empty) as the walk's working stack
        static void BoxLeaves(UE2Model m, in FBox box, List<int> leaves, List<int> stack)
        {
            if (m.Nodes.Length == 0) return;
            var (c, e) = CenterAndExtents(box);
            float mn = e.x > e.y ? e.y : e.x; if (mn > e.z) mn = e.z;        // [0x1044a52a..0x1044a551]: unordered keeps the right side
            float mx = e.x < e.y ? e.y : e.x; if (!(mx >= e.z)) mx = e.z;
            bool sphere = !((double)mn + mn <= mx);
            float r = sphere ? (float)Math.Sqrt((double)e.x * e.x + (double)e.y * e.y + (double)e.z * e.z) : 0f;   // FVector::Size
            stack.Add(0);
            int top = 0;
            while (top >= 0)
            {
                ref FBspNode n = ref m.Nodes[stack[top]];
                top--;
                double dist; float push;
                if (sphere)
                {
                    dist = ((double)c.y * n.Plane.Y + (double)c.z * n.Plane.Z + (double)c.x * n.Plane.X) - n.Plane.W;
                    push = r;
                }
                else
                {
                    float px = Math.Abs((float)((double)e.x * n.Plane.X)), py = Math.Abs((float)((double)e.y * n.Plane.Y)), pz = Math.Abs((float)((double)e.z * n.Plane.Z));
                    push = (float)((double)pz + py + px);
                    dist = ((double)c.x * n.Plane.X + (double)c.y * n.Plane.Y + (double)c.z * n.Plane.Z) - n.Plane.W;
                }
                float distF = (float)dist;
                if (dist < push) { if (n.iBack != -1) Push(++top, n.iBack); else if (n.iLeaf0 != -1) leaves.Add(n.iLeaf0); }
                if (-(double)distF < push) { if (n.iFront != -1) Push(++top, n.iFront); else if (n.iLeaf1 != -1) leaves.Add(n.iLeaf1); }
            }
            void Push(int at, int node) { if (at == stack.Count) stack.Add(node); else stack[at] = node; }
        }

        // ---- FDynamicLight
        // Original: Engine.dll ?GetLightRenderData@AActor@@QAEPAVFDynamicLight@@XZ [HP3 thunk 0x1030ca13]: made once
        // (??0FDynamicLight@@QAE@PAVAActor@@@Z: +0x40 1.0, +4 -1, Update), Update when +4 differs from RenderRevision.
        bool IUE2LightSelectHost.LightLineClear(UEObject source, UEVector end, UEVector start) => A.LightLineClear(source, end, start);
        public UE2DynamicLight GetLightRenderData(UEObject a)
        {
            if (!lights.TryGetValue(a, out var l)) { lights[a] = l = new UE2DynamicLight(a); Update(l); }
            if (l.Revision != UE2RenderRevision.Of(a)) Update(l);
            return l;
        }

        // ??0FDynamicLight@@QAE@PAVAActor@@@Z [HP3 0x104ae480] on its own (a temporary, RenderDecorations' sector lights): +0x40
        // 1.0, +4 -1, Update
        public UE2DynamicLight NewDynamicLight(UEObject a) { var l = new UE2DynamicLight(a); Update(l); return l; }
        // a map package reference (a terrain's DecoLayers StaticMesh, its sectors' LightInfos actors)
        public UE2SmMesh DecorationMesh(int r) => A.StaticMesh(new UEMapRef(r));
        public UEObject MapActor(int r) => A.MapObject(r) ?? throw new NotSupportedException($"map reference {r} is not a live object");

        // Original: Engine.dll ?Update@FDynamicLight@@QAEXXZ [HP3 thunk 0x1030930e, body 0x104adce0]: colour = ((FGetHSV(LightHue,
        // LightSaturation, 255) * float(LightBrightness * 1/255)) * the type's factor) * Level.Brightness (each FPlane * float stored);
        // LightEffect 0x13: Direction only; 0x0c / 0x08: Position, Direction, Radius; else Position, Radius = WorldLightRadius
        // ((LightRadius + 1) * 25, AActor 0x10321390); +0x40 1.0; +0x34 bDynamicLight; +0x38 !bDynamicLight and (bLightChanged or
        // bDeleteMe); +4 the revision. Types ported: 0 (none: 0), 1 (steady: 1), 2 / 7 (pulse / subtle pulse, the sine table).
        public void Update(UE2DynamicLight l)
        {
            var a = l.Actor;
            var lvl = Obj(a, PK.Level) ?? A.LevelInfo;
            float factor;
            switch ((byte)Int(a, PK.LightType))
            {
                case 0: factor = 0f; break;
                case 1: factor = 1f; break;
                case 2:
                case 7:
                    {
                        // [0x104add37 / 0x104ade5c]: ftol(TimeSeconds * 2293760 / max(LightPeriod, 1) + (LightPhase << 8)), the sine
                        // table, * 0.39 + 0.6 (pulse) or * 0.09 + 0.9 (subtle pulse)
                        int period = Math.Max(Int(a, PK.LightPeriod), 1);
                        int t = UE2Math.Ftol((double)Fl(lvl, PK.TimeSeconds) * 2293760.0 / period + (Int(a, PK.LightPhase) << 8));
                        bool subtle = (byte)Int(a, PK.LightType) == 7;
                        factor = (float)((double)UE2Math.SinTab(t) * (subtle ? 0.09000000357627869 : 0.38999998569488525) + (subtle ? 0.8999999761581421 : 0.6000000238418579));
                        break;
                    }
                default: throw new NotSupportedException($"FDynamicLight::Update: LightType {Int(a, PK.LightType)} [0x104add97..0x104ae125]");
            }
            // FGetHSV: HP3's own body [HP3 0x10538af0] (UE2LightMaps.FGetHSV, judged; HP1's PC24 body differs by an ulp)
            var (hx, hy, hz, _) = UE2LightMaps.FGetHSV((byte)Int(a, PK.LightHue), (byte)Int(a, PK.LightSaturation), 255);
            float k = (float)((double)Fl(a, PK.LightBrightness) * 0.003921568859368563), lb = Fl(lvl, PK.Brightness);
            float C(float v) => (float)((double)(float)((double)(float)((double)v * k) * factor) * lb);
            l.R = C(hx); l.G = C(hy); l.B = C(hz); l.A = C(1f);
            byte eff = (byte)Int(a, PK.LightEffect);
            var loc = a.GetV(PK.Location);
            UEVector Dir() => UEHp3MoveActor.Div(UE2Math.Unit, a.GetR(PK.Rotation)).X;   // FRotator::Vector
            float Radius() => (float)(((double)Fl(a, PK.LightRadius) + 1.0) * 25.0);
            if (eff == 0x13) l.Direction = Dir();
            else
            {
                l.Position = loc;
                if (eff is 0x0c or 0x08) l.Direction = Dir();
                l.Radius = Radius();
            }
            l.Float40 = 1f;
            uint f = (uint)Convert.ToInt64(0) | (Bit(a, PK.bDynamicLight) ? 0x4000u : 0) | (Bit(a, PK.bLightChanged) ? 0x40u : 0) | (Bit(a, PK.bDeleteMe) ? 0x1000u : 0);
            l.Int34 = (f & 0x4000) != 0 ? 1 : 0;
            l.Int38 = (f & 0x4000) == 0 && (f & 0x1040) != 0 ? 1 : 0;
            l.Revision = UE2RenderRevision.Of(a);
            l.UpdateTime = Fl(lvl, PK.TimeSeconds);
            var w = l.Walk; w.Effect = eff; w.Position = l.Position; w.Direction = l.Direction; w.Radius = l.Radius; w.Field34 = l.Int34 != 0;
            var s = l.Sm; s.LightEffect = eff; s.LightCone = (byte)Int(a, PK.LightCone); s.R = l.R; s.G = l.G; s.B = l.B;
            s.Position = l.Position; s.Direction = l.Direction; s.Radius = l.Radius; s.Int34 = l.Int34; s.Int38 = l.Int38; s.Float40 = l.Float40;
        }

        // ---- FLevelSceneNode::FilterActor
        // Original: Engine.dll ?FilterActor@FLevelSceneNode@@UAEHPAVAActor@@@Z [HP3 0x10316490 (decompile 0x5a7e)] game path:
        // ShowFlags 8 (actors) off -> brushes only; 0x8000 off -> no static mesh actor; 0x10000000 off -> no fluid surface;
        // bit 31 and a BlockingVolume -> 1; bCorona -> DrawType = DT_None and 1; 0x800000 and a volume brush (refused);
        // bHidden, bOnlyDrawIfAttached without Base -> 0; not owned by the view actor and bOnlyOwnerSee -> 0; owned and
        // bOwnerNoSee without the PlayerController's bBehindView -> 0; bHighDetail at DetailMode 0, bSuperHighDetail below 2 ->
        // 0; a Base with an AttachmentBone on a skeletal mesh -> 0 (its parent draws it; attachmentNone: the parent's call
        // with AttachmentBone set to None around it [0x1049ce4c..0x1049ce6f]).
        public static bool FilterActor(UEObject a, uint showFlags, UEObject viewActor, UEObject viewportActor, bool attachmentNone = false)
        {
            if ((showFlags & 8) == 0 && !UEInterpreter.ClassIsA(a.Class, "Brush")) return false;
            if ((showFlags & 0x8000) == 0 && a.GetProp(PK.StaticMesh) != null) return false;
            if ((showFlags & 0x10000000) == 0 && UEInterpreter.ClassIsA(a.Class, "FluidSurfaceInfo")) return false;
            if ((int)showFlags < 0 && UEInterpreter.ClassIsA(a.Class, "BlockingVolume")) return true;
            if (Bit(a, PK.bCorona)) { a.Props.Put("DrawType", (byte)0); return true; }
            if ((showFlags & 0x800000) != 0) throw new NotSupportedException("FilterActor: ShowFlags 0x800000's AActor::IsVolumeBrush");
            if (Hidden(a)) return false;
            if (Bit(a, PK.bOnlyDrawIfAttached) && Obj(a, PK.Base) is null) return false;
            bool owned = false;
            for (var o = a; o != null; o = Obj(o, PK.Owner)) if (ReferenceEquals(o, viewActor)) { owned = true; break; }   // AActor::IsOwnedBy
            if (!owned) { if (Bit(a, PK.bOnlyOwnerSee)) return false; }
            else if (Bit(a, PK.bOwnerNoSee) && !(viewportActor is not null && Bit(viewportActor, PK.bBehindView))) return false;
            var lvl = Obj(a, PK.Level);
            if (Bit(a, PK.bHighDetail) && lvl != null && Int(lvl, PK.DetailMode) == 0) return false;
            if (Bit(a, PK.bSuperHighDetail) && lvl != null && Int(lvl, PK.DetailMode) != 2) return false;
            if (!attachmentNone && Obj(a, PK.Base) is { } b && !UEHp3Level.NameIsNone(a.GetProp(PK.AttachmentBone)) && b.GetProp(PK.Mesh) is UEResourceRef { Class: var mc }
                && string.Equals(mc, "SkeletalMesh", StringComparison.OrdinalIgnoreCase)) return false;
            return true;
        }

        // ---- the frame: RenderLevel's actor half
        public IReadOnlyList<UEObject> LevelActors;      // ULevel Actors, this frame
        public int FirstDynamicActor;                    // ULevel +0x108
        public UEObject ViewActor, ViewportActor;        // the scene's view actor (owner test), Viewport->Actor (PlayerController)
        public bool NoDynamicLights;                     // UClient +0x4c (Default.ini [WinDrv.WindowsClient] NoDynamicLights)
        // AActor +0x244 Projectors (AActor::AttachProjector's list, kept by the projector natives' level table; the const
        // transient script property is not mirrored): null = no table, every actor's list empty
        public Func<UEObject, IReadOnlyList<UE2ProjectorRenderInfo>> ActorProjectors;
        // AEmitter::CheckForProjectors' hash query (the level's UEHp3Projectors.ParticlePointCheck); null: no hash
        public Func<UEVector, UEVector, uint, IEnumerable<UE2Projector>> ParticleProjectorCheck;
        IReadOnlyList<UE2ProjectorRenderInfo> ProjectorsOf(UEObject a) => ActorProjectors?.Invoke(a) ?? Array.Empty<UE2ProjectorRenderInfo>();
        public Func<UEObject, IList<UE2StaticProjectorInfo>> StaticMeshProjectors;   // AActor +0x250 (the projector natives' table)
        IList<UE2StaticProjectorInfo> StaticMeshProjectorsOf(UEObject a) => StaticMeshProjectors?.Invoke(a) ?? Array.Empty<UE2StaticProjectorInfo>();
        List<UE2DynamicActor>[] leafDynamic;             // ctx +0x14 (per leaf, head first = last added)
        List<UE2DynamicActor> globalDynamic;             // ctx +0x18 (ViewZone 0)
        readonly List<UE2WalkLight> rootLights = new();  // the root lights [ebp-0x94c], at most 256

        // RenderLevel's collection [0x104be6a0..0x104be8d1] (the first RenderLevel of the frame; the others share its lists
        // [0x104beac0]): every actor from iFirstDynamicActor that is not bDeleteMe and passes FilterActor goes, after
        // GetActorRenderData, to the head of the lists of its leaves (ViewZone != 0; an actor without leaves to none) or of the
        // global list; with a lit view every actor with a LightType (filtered or not) gets GetLightRenderData, the top node
        // Updates the light when bDynamicLight, +0x34, bLightChanged, bDeleteMe or +0x38, and +0x34 or +0x38 makes it a root
        // light (under 256, without the client's NoDynamicLights).
        internal IList<UE2WalkLight> Collect(UE2LevelSceneNode node, bool lit)
        {
            // the lists are kept across frames and emptied here (nothing else holds them)
            if (leafDynamic?.Length != A.Model.Leaves.Length) leafDynamic = new List<UE2DynamicActor>[A.Model.Leaves.Length];
            else foreach (var l in leafDynamic) l?.Clear();
            (globalDynamic ??= new()).Clear();
            rootLights.Clear();
            for (int i = FirstDynamicActor; i < LevelActors.Count; i++)
            {
                var a = LevelActors[i];
                if (a is null || Bit(a, PK.bDeleteMe)) continue;
                if (FilterActor(a, node.F.ShowFlags, ViewActor, ViewportActor) && GetActorRenderData(a, node.F.NotPorted) is { } d)
                {
                    if (node.ViewZone != 0) foreach (int leaf in d.Leaves) (leafDynamic[leaf] ??= new()).Add(d);
                    else globalDynamic.Add(d);
                }
                if (!lit || Int(a, PK.LightType) == 0) continue;
                var l = GetLightRenderData(a);
                if (node.Parent == null && (Bit(a, PK.bDynamicLight) || l.Int34 != 0 || Bit(a, PK.bLightChanged) || Bit(a, PK.bDeleteMe) || l.Int38 != 0)) Update(l);
                if ((l.Int34 != 0 || l.Int38 != 0) && rootLights.Count < 0x100 && !NoDynamicLights) rootLights.Add(l.Walk);
            }
            // RenderLevel [0x104bf02c..0x104bf120] reads the global list (ctx +0x18, head first) for its anti-portals (DrawType 11
            // with an AntiPortal); the walk tests them (UE2BspWalk.Run's dynamicAntiPortals)
            List<UE2WalkAntiPortal> aps = UE2TickScratch.List<UE2WalkAntiPortal>();   // read by this frame's walks only
            for (int k = globalDynamic.Count - 1; k >= 0; k--)
                if ((byte)Int(globalDynamic[k].Actor, PK.DrawType) == 11 && globalDynamic[k].Actor.GetProp(PK.AntiPortal) != null) aps.Add(WalkAntiPortal(globalDynamic[k]));
            node.F.DynamicAntiPortals = aps;
            return rootLights;
        }

        // RenderLevel's start [0x104be5b6]: every RenderLevel (sky children too) takes the next frame stamp
        internal void NextStamp() => FrameNumber++;

        static readonly ConditionalWeakTable<UE2LevelSceneNode, NodeLists> nodeLists = new();
        sealed class NodeLists { public readonly List<UE2DynamicActor> Visible = new(); public UE2StaticMeshBatchList Batches; }   // ctx +0x338, +0x340
        NodeLists Lists(UE2LevelSceneNode node)
        {
            if (!nodeLists.TryGetValue(node, out NodeLists nl)) nodeLists.Add(node, nl = new NodeLists { Batches = new UE2StaticMeshBatchList(Batches) });
            return nl;
        }

        bool Batching(UE2LevelSceneNode node) => !UE2BspDrawList.IsWire(A.Model, node.F.RendMap) && A.UseStaticMeshBatching;   // !IsWire, !GIsEditor, Engine +0xa0 bit 2

        // Original: not exported: FUN_104bbf60 [HP3 0x104bbf60] (the walk's leaf body; game path)
        internal void Leaf(UE2LevelSceneNode node, UE2BspWalk w, int leaf)
        {
            int zone = node.ViewZone != 0 ? A.Model.Leaves[leaf].iZone : 0;
            if (zone == node.ExcludeZone) return;
            var nl = Lists(node);
            // the level's static actors of the leaf (Level +0x1120): FilterActor once, cached in StaticFilterState (+0x5c: 1 draw, 2 not)
            foreach (var a in StaticLeafActors[leaf])
            {
                if (Int(a, PK.StaticFilterState) == 0) a.Props.Put("StaticFilterState", (byte)(FilterActor(a, node.F.ShowFlags, ViewActor, ViewportActor) ? 1 : 2));
                if (Int(a, PK.StaticFilterState) != 1) continue;
                var d = GetActorRenderData(a, node.F.NotPorted);
                if (d is null || d.FrameStamp == FrameNumber) continue;
                if (!Visible(node, w, zone, d)) continue;
                if (d.Translucent) SortedInsert(node, w, d);
                else
                {
                    var (L, P) = w.LeafList(leaf);
                    if ((byte)Int(a, PK.DrawType) == 8 && Bit(a, PK.bStatic) && ProjectorsOf(a).Count == 0
                        && (L == null || !Bit(a, PK.bUseDynamicLights)) && P == null && Batching(node))
                        nl.Batches.Add(Sm(d), (node.F.ShowFlags & 0x20000000) != 0, node.ProjectorBatches);   // FUN_104b0b50 [0x104bc3f8]
                    else nl.Visible.Add(d);
                }
                Corona(d);
                d.FrameStamp = FrameNumber;
            }
            // the frame's dynamic actors of the leaf (ctx +0x14) [0x104bc51d]
            if (leafDynamic?[leaf] is { } dyn)
                for (int k = dyn.Count - 1; k >= 0; k--)
                {
                    var d = dyn[k];
                    if (d.FrameStamp == FrameNumber || !Visible(node, w, zone, d)) continue;
                    if ((byte)Int(d.Actor, PK.DrawType) == 11 && (node.F.ShowFlags & 0x800) != 0) continue;
                    if (d.Translucent) SortedInsert(node, w, d); else nl.Visible.Add(d);
                    Corona(d);
                    d.FrameStamp = FrameNumber;
                }
        }

        // the zone's convex volume (ctx +0x1c + 12 zone, vtable +8) with the FDynamicActor box, FUN_104b9700's cull distance, or
        // the viewport's NoVisibility (+0x158)
        static bool Visible(UE2LevelSceneNode node, UE2BspWalk w, int zone, UE2DynamicActor d)
            => w.ActorVisible(zone, d.Box, Fl(d.Actor, PK.CullDistance), Fl(d.Actor, PK.CullDistanceSW)) || node.F.NoVisibility;

        // [0x104bc42a]: a bCorona actor joins the corona list [0x10942300] (the coronas are not ported: RenderLevel lists them)
        void Corona(UE2DynamicActor d)
        {
            if (Bit(d.Actor, PK.bCorona)) Skipped["corona list entry [0x104bc4fa] (coronas not ported)"] = Skipped.GetValueOrDefault("corona list entry [0x104bc4fa] (coronas not ported)") + 1;
        }

        // The sorted list insertion [0x104bc206..0x104bc380]: from the head, before the first actor entry whose squared
        // distance (FPlane::operator- of the sphere and (ViewOrigin, 0), FVector::SizeSquared) is not above this one's (stored
        // as a float), or the first BSP entry whose node plane has the view origin and the sphere centre on different sides
        // (product of the two plane distances not above 0); the end of the list otherwise. The walk's Sorted holds the list
        // reversed (its head is the last element).
        static void SortedInsert(UE2LevelSceneNode node, UE2BspWalk w, UE2DynamicActor d)
        {
            var o = node.ViewOrigin;
            float mine = (float)DistSq(d.Sphere, o);
            var S = w.Sorted;
            int k = S.Count - 1;
            for (; k >= 0; k--)
            {
                var e = S[k];
                if (e.Actor is UE2DynamicActor x) { if (!(DistSq(x.Sphere, o) > mine)) break; }
                else
                {
                    ref FBspNode n = ref node.F.Model.Nodes[e.Node];
                    double po = (double)o.y * n.Plane.Y + (double)o.z * n.Plane.Z + (double)o.x * n.Plane.X - n.Plane.W;
                    double pc = (double)d.Sphere.Y * n.Plane.Y + (double)d.Sphere.Z * n.Plane.Z + (double)d.Sphere.X * n.Plane.X - n.Plane.W;
                    if (!(po * pc > 0.0)) break;
                }
            }
            S.Insert(k + 1, (-1, null, null, d));
        }

        // FPlane::operator- (stored floats) then FVector::SizeSquared (Core; the sum order not read: x, y, z)
        static double DistSq(in FSphere s, Vector3 o)
        {
            float x = (float)((double)s.X - o.x), y = (float)((double)s.Y - o.y), z = (float)((double)s.Z - o.z);
            return (double)x * x + (double)y * y + (double)z * z;
        }

        // The global list [0x104bf7b0]: a visible actor (zone 0's volume, the cull distance; an anti-portal under ShowFlags
        // 0x800 skipped) goes to the visible list, translucent or not. Every RenderLevel runs it after its walk (the walk's
        // end jumps there unconditionally [0x104bf122]); the list is the frame's first RenderLevel's (ctx +0x18, taken by
        // the others [0x104beac9]), filled only when that node's ViewZone is 0 — so a sky child of a ViewZone 0 top node
        // (the precache's NoVisibility renders) tests it too, against zone 0's volumes of its own walk.
        internal void GlobalList(UE2LevelSceneNode node, UE2BspWalk w)
        {
            if (globalDynamic is null) return;
            var nl = Lists(node);
            for (int k = globalDynamic.Count - 1; k >= 0; k--)
            {
                var d = globalDynamic[k];
                if ((byte)Int(d.Actor, PK.DrawType) == 11 && d.Actor.GetProp(PK.AntiPortal) != null && (node.F.ShowFlags & 0x800) != 0) continue;
                if (w.BoxOnly(0, d.Box) && w.CullOnly(d.Box, Fl(d.Actor, PK.CullDistance), Fl(d.Actor, PK.CullDistanceSW))) nl.Visible.Add(d);
            }
        }

        // RenderLevel [0x104bff66..0x104bffc2] inside the identity bracket: the visible list head first through FUN_104bb6b0,
        // FStaticMeshBatchList::Render (the FProjectorRenderBatch list [0x109422e8] after it: UE2LevelSceneNode).
        internal void RenderVisible(UE2RenderList ri, UE2LevelSceneNode node, UE2BspWalk w)
        {
            var nl = Lists(node);
            for (int k = nl.Visible.Count - 1; k >= 0; k--) RenderActor(ri, node, w, nl.Visible[k]);
            nl.Visible.Clear();
            nl.Batches.Render(ri, SmView(node));
        }

        // A sorted list actor entry [0x104c0335..]: AlphaSortLayer > 0 defers it (not ported), else FUN_104bb6b0, then the
        // batches it may have registered.
        // An actor with AlphaSortLayer (+0x74) > 0 is not drawn here: RenderLevel's local FArray [0x104c03d4..0x104c03f4]
        // keeps it, and after the terrain decorations each one in that order goes through FUN_104bb6b0 alone, no batch list
        // [0x104c061c..0x104c063c] (RenderDeferred).
        internal void RenderSorted(UE2RenderList ri, UE2LevelSceneNode node, UE2BspWalk w, object entry, List<object> deferred)
        {
            var d = (UE2DynamicActor)entry;
            if (Int(d.Actor, PK.AlphaSortLayer) > 0) { deferred.Add(entry); return; }
            var nl = Lists(node);
            RenderActor(ri, node, w, d);
            if (!nl.Batches.Empty) nl.Batches.Render(ri, SmView(node));
        }

        internal void RenderDeferred(UE2RenderList ri, UE2LevelSceneNode node, UE2BspWalk w, object entry) => RenderActor(ri, node, w, (UE2DynamicActor)entry);

        UE2SmView SmView(UE2LevelSceneNode node) => new()
        {
            HasActor = ViewportActor != null,
            RendMap = node.F.RendMap,
            Actor5c8 = node.F.ActorMisc1 ? 1 : 0,
            ViewOrigin = new UEVector(node.ViewOrigin.x, node.ViewOrigin.y, node.ViewOrigin.z),
        };

        // Original: not exported: FUN_104bb6b0 [HP3 0x104bb6b0] (one actor of the visible or sorted list)
        // the duplicate tests of RenderActor / RenderActorNode's lists (membership only, cleared per call; not re-entered: the
        // shadow bitmap's actor draw inside RenderActor's Render runs after RenderActor's own lists are complete)
        readonly HashSet<UE2DynamicLight> pickedSet = new(ReferenceEqualityComparer.Instance);
        readonly HashSet<UE2ProjectorRenderInfo> projectorSet = new(ReferenceEqualityComparer.Instance);
        // the lights a light loop already tested for this actor (Model.Lights object indices; dynamic lights): every test is
        // a function of the light and the actor alone, so a light met again in another leaf is skipped (picked once, or
        // rejected again); the picked order is the first meetings' order
        readonly HashSet<int> seenLightObj = new();
        readonly HashSet<UE2DynamicLight> seenLight = new(ReferenceEqualityComparer.Instance);
        void RenderActor(UE2RenderList ri, UE2LevelSceneNode node, UE2BspWalk w, UE2DynamicActor d)
        {
            var a = d.Actor;
            byte dt = (byte)Int(a, PK.DrawType);
            var F = node.F;
            int max = Int(A.LevelInfo, PK.MaxRenderActorLights);                 // XLevel Actors[0] +0x658
            FSphere sph = d.Sphere;
            // [0x104bb701..0x104bb7d0] DT_Mesh, Mesh IsA USkeletalMesh: the sphere's centre moves by the root bone's offset from the
            // actor, GetBoneCoords(0).Origin - Location (stored floats), through FPlane::operator+= (W + 0). The GIsPixomatic
            // branch after it [0x104bb7d6] (a viewport visibility test of the box) is not taken: the D3D device does not set it.
            if (dt == 2 && a.GetProp(PK.Mesh) != null && Instance(a) is UE2SkeletalMeshInstance sk)
            {
                var o = sk.GetBoneCoords(0, UEHp3AnimNatives.GTicks).Origin;
                var loc = a.GetV(PK.Location);
                sph.X = (float)((double)sph.X + (float)((double)o.x - loc.x));
                sph.Y = (float)((double)sph.Y + (float)((double)o.y - loc.y));
                sph.Z = (float)((double)sph.Z + (float)((double)o.z - loc.z));
            }
            if (dt == 8 && Bit(a, PK.bSpecialLit)) sph.W = (float)((double)sph.W * 10.5);   // [0x10677afc]
            // (picked, projectors and the selected lights are lists of the running tick: nothing below keeps one)
            List<UE2DynamicLight> picked = UE2TickScratch.List<UE2DynamicLight>();
            pickedSet.Clear();   // picked's members (the duplicate test; the list keeps the order)
            bool flag = d.Translucent;                                          // [esp+0x30]: +0xbc, then 1 per light or projector seen
            List<UE2ProjectorRenderInfo> projectors = UE2TickScratch.List<UE2ProjectorRenderInfo>();   // [esp+0x10]: the FMemStack list, head first
            projectorSet.Clear();
            var la = Bit(a, PK.bUseLightingFromBase) && Obj(a, PK.Base) is { } bs ? AmbientLightingActor(bs) : a;
            if (!Bit(la, PK.bUnlit))
            {
                // the first pass: 1 (the dynamic lights only) for a DT_StaticMesh mover without bDynamicLightMover, or a bStatic one
                // without bLightChanged and bDontBatch
                bool skipStatic = dt == 8 && (UEInterpreter.ClassIsA(a.Class, "Mover") && !Bit(a, PK.bDynamicLightMover)
                                              || Bit(a, PK.bStatic) && !Bit(a, PK.bLightChanged) && !Bit(a, PK.bDontBatch));
                bool specialLit = Bit(a, PK.bSpecialLit), dynamicLights = Bit(a, PK.bUseDynamicLights);
                seenLightObj.Clear(); seenLight.Clear();
                foreach (int leaf in d.Leaves)
                {
                    int perm = A.Model.Leaves[leaf].iPermeating;
                    var (L, P) = w.LeafList(leaf);
                    for (int pass = skipStatic ? 1 : 0; pass < 2; pass++)
                    {
                        if (pass == 0 ? perm == -1 : L == null || !dynamicLights) continue;
                        for (int j = 0; picked.Count < max; j++)
                        {
                            UE2DynamicLight l;
                            if (pass == 0)
                            {
                                int o = A.Model.Lights[perm + j]; if (o == 0) break;
                                flag = true;
                                if (!seenLightObj.Add(o)) continue;
                                l = GetLightRenderData(A.MapObject(o));
                            }
                            else { if (j >= L.Length) break; l = (UE2DynamicLight)L[j].Source; flag = true; if (!seenLight.Add(l)) continue; }
                            if (Bit(l.Actor, PK.bSpecialLit) != specialLit) continue;
                            float dx = (float)((double)l.Position.x - sph.X), dy = (float)((double)l.Position.y - sph.Y), dz = (float)((double)l.Position.z - sph.Z);
                            double dist = (double)dx * dx + (double)dy * dy + (double)dz * dz;
                            if (Int(l.Actor, PK.LightEffect) != 0x13)
                            {
                                double r = (double)sph.W + l.Radius;
                                if (dist > r * r) continue;
                            }
                            if (!pickedSet.Add(l)) continue;
                            picked.Add(l);
                        }
                    }
                    if (Bit(a, PK.bAcceptsProjectors) && P != null)
                        foreach (var wp in P)
                        {
                            // [0x104bbb10..0x104bbc33]: per leaf projector (node +0x334 [leaf]): the flag; not bProjectActor and a Mesh
                            // (+0xb8), or not bProjectStaticMesh and a StaticMesh (+0x44): skipped; already taken: skipped; else
                            // the FDynamicActor box (+0x8c) against the info's six frustum planes (+0xbc), then pushed at the head
                            var info = F.ProjectorInfos[wp.Id];
                            uint pf = info.Projector.Flags408;
                            flag = true;
                            if ((pf & 0x10) == 0 && a.GetProp(PK.Mesh) != null) continue;
                            if ((pf & 0x4) == 0 && a.GetProp(PK.StaticMesh) != null) continue;
                            if (projectorSet.Contains(info)) continue;
                            if (!BoxInFrustum(d.Box, info.FrustumPlanes)) continue;
                            projectorSet.Add(info);
                            projectors.Insert(0, info);
                        }
                }
            }
            // [0x104bbc54]: with picked lights, the set FDynamicActor::Render lights the actor with (FUN_104baae0)
            List<UE2DynamicLight> lit = picked.Count > 0
                ? LightSelect.Select(a, sph, picked, A.ViewportTime, this, A.ShowLightStats)
                : null;
            if (dt == 8 && Bit(a, PK.bStatic) && ProjectorsOf(a).Count == 0 && Batching(node) && projectors.Count == 0 && lit == null
                && Int(a, PK.LumosType) == 0 && flag)
            {
                Lists(node).Batches.Add(Sm(d), (F.ShowFlags & 0x20000000) != 0, node.ProjectorBatches);   // [0x104bbd1b]
                return;
            }
            ri.PushState();
            ri.SetCullMode((X87Ext.Fcom(X87Ext.From(node.View.Determinant) * X87Ext.From(d.Determinant), X(0f)) & 5) == 1 ? 1 : 0);
            Render(ri, node, d, lit, projectors);
            ri.PopState();
        }

        // Original: Engine.dll ?Render@FActorSceneNode@@UAEXPAVFRenderInterface@@@Z [HP3 thunk 0x103058df, body 0x1049f830]
        // (the node UShadowBitmapMaterial::Get makes, UE2ShadowBitmap.cs; ri carries its FShadowRenderInterface): PushState;
        // the view (PlayerController +0x630 with UseFixedVisibility +0x578 0x800000, else the node's +0x14) and the
        // projection (+0x94); GetActorRenderData; with a lit RendMap (5, 7, 8, 0x1e, or 0x10 with +0x5c8) the permeating
        // lights of the actor's leaves (Model +0xc4 [leaf] +4, Model +0xd0 until 0) at most 256: a bStatic DT_StaticMesh actor
        // without bLightChanged takes only a light with +0x34 or +0x38; bSpecialLit must match; the distance from the
        // FDynamicActor sphere (+0xa8) is SizeSquared stored as a float against (W + Radius)^2 unless LightEffect 0x13; no
        // duplicates; then FUN_104baae0 with the FDynamicActor sphere [0x1049fa78]. With bAcceptsProjectors the level list
        // (XLevel +0x1138): an expired info swapped with the last and removed (the same index again), a live one's Projector
        // asserted (line 0x733), FilterProjector (vtable +0x30), bProjectActor / bProjectStaticMesh against Mesh / StaticMesh,
        // the box (+0x8c) against its six planes (the BoxInFrustum order), pushed at the head. FDynamicActor::Render; PopState.
        public void RenderActorNode(UE2RenderList ri, UE2LevelSceneNode node, UEObject actor)
        {
            var F = node.F;
            ri.PushState();
            if (F.UseFixedVisibility) throw new NotSupportedException("FActorSceneNode::Render: UseFixedVisibility's RenderWorldToCamera (+0x630) is not read");
            ri.SetTransform(1, node.View.WorldToCamera);
            ri.SetTransform(2, node.View.Projection);
            var d = GetActorRenderData(actor, F.NotPorted) ?? throw new NotSupportedException("FActorSceneNode::Render: no FDynamicActor for the actor");
            List<UE2DynamicLight> lit = null;
            if (ViewportActor != null && (F.RendMap is 5 or 7 or 8 or 0x1e || F.RendMap == 0x10 && F.ActorMisc1))
            {
                List<UE2DynamicLight> picked = UE2TickScratch.List<UE2DynamicLight>();
                pickedSet.Clear();
                bool staticSm = Int(actor, PK.DrawType) == 8 && Bit(actor, PK.bStatic) && !Bit(actor, PK.bLightChanged);
                bool specialLit = Bit(actor, PK.bSpecialLit);
                seenLightObj.Clear();   // (RenderActor's loops: see there)
                foreach (int leaf in d.Leaves)
                {
                    int perm = A.Model.Leaves[leaf].iPermeating;
                    if (perm == -1 || picked.Count >= 0x100) continue;
                    for (int j = perm; ; j++)
                    {
                        int o = A.Model.Lights[j];
                        if (o == 0) break;
                        if (!seenLightObj.Add(o)) continue;
                        var l = GetLightRenderData(A.MapObject(o));
                        if (staticSm && l.Int34 == 0 && l.Int38 == 0) continue;
                        if (Bit(l.Actor, PK.bSpecialLit) != specialLit) continue;
                        if (Int(l.Actor, PK.LightEffect) != 0x13 && OutsideFast(l.Position, d.Sphere, l.Radius) is { } outside)
                        {
                            if (outside) continue;
                        }
                        else if (Int(l.Actor, PK.LightEffect) != 0x13)
                        {
                            X87Ext dx = X(l.Position.x) - X(d.Sphere.X), dy = X(l.Position.y) - X(d.Sphere.Y), dz = X(l.Position.z) - X(d.Sphere.Z);
                            float fx = dx.ToFloat(), fy = dy.ToFloat(), fz = dz.ToFloat();
                            float dist = (X(fx) * X(fx) + X(fy) * X(fy) + X(fz) * X(fz)).ToFloat();   // Core FVector::SizeSquared, stored
                            X87Ext r = X(d.Sphere.W) + X(l.Radius);
                            if ((X87Ext.Fcom(X(dist), r * r) & 0x41) == 0) continue;                    // fcompp; test ah, 0x41; je
                        }
                        if (!pickedSet.Add(l)) continue;
                        picked.Add(l);
                        if (picked.Count >= 0x100) break;
                    }
                }
                lit = LightSelect.Select(actor, d.Sphere, picked, A.ViewportTime, this, A.ShowLightStats);
            }
            List<UE2ProjectorRenderInfo> projectors = UE2TickScratch.List<UE2ProjectorRenderInfo>();
            if (Bit(actor, PK.bAcceptsProjectors) && F.ProjectorWorld != null)
            {
                var level = F.ProjectorWorld.LevelProjectors;
                for (int i = 0; i < level.Count; i++)
                {
                    var info = level[i];
                    if (!info.Render(F.LevelTime(), F.ProjectorWorld.EngineRenders)) { level[i] = level[^1]; level.RemoveAt(level.Count - 1); i--; continue; }
                    if (info.Projector == null) throw new InvalidOperationException("FActorSceneNode::Render: a live level projector info without a Projector (the original fails an assertion, line 0x733)");
                    if (!node.FilterProjector(info.Projector)) continue;
                    uint pf = info.Projector.Flags408;
                    if ((pf & 0x10) == 0 && actor.GetProp(PK.Mesh) != null) continue;
                    if ((pf & 0x4) == 0 && actor.GetProp(PK.StaticMesh) != null) continue;
                    if (!BoxInFrustum(d.Box, info.FrustumPlanes)) continue;
                    projectors.Insert(0, info);
                }
            }
            Render(ri, node, d, lit, projectors);
            ri.PopState();
        }

        // UShadowBitmapMaterial::Get [0x104e06f3..0x104e0754]: a DT_Mesh actor whose Mesh->MeshGetInstance (vtable +0x94) is a
        // USkeletalMeshInstance gives GetBoneCoords(0).Origin; null otherwise
        public UEVector? RootBoneOrigin(UEObject a)
            => Int(a, PK.DrawType) == 2 && a.GetProp(PK.Mesh) != null && A.MeshInstance(a) is UE2SkeletalMeshInstance sk
                ? sk.GetBoneCoords(0, UEHp3AnimNatives.GTicks).Origin : null;

        // RenderActorNode's distance test (the X87Ext chain below it) in doubles when every step of the chain is exact in a
        // double: the same exact values, so the same rounded floats and the same compare; null when a step is not exact (or a
        // value is not finite): the caller runs the X87Ext chain. True: the light's sphere misses the actor's (skipped).
        static bool? OutsideFast(UEVector lp, FSphere s, float radius)
        {
            static bool Sum(double a, double b, out double r)   // r = a + b, true when exact (TwoSum error 0)
            {
                r = a + b; double bb = r - a;
                return (a - (r - bb)) + (b - bb) == 0;
            }
            if (!Sum(lp.x, -(double)s.X, out double ex) || !Sum(lp.y, -(double)s.Y, out double ey) || !Sum(lp.z, -(double)s.Z, out double ez)) return null;
            double fx = (float)ex, fy = (float)ey, fz = (float)ez;                    // ToFloat of the exact differences
            if (!Sum(fx * fx, fy * fy, out double xy) || !Sum(xy, fz * fz, out double sq)) return null;   // float squares: exact
            float dist = (float)sq;
            if (!Sum(s.W, radius, out double r)) return null;
            double rr = r * r;
            if (Math.FusedMultiplyAdd(r, r, -rr) != 0 || !double.IsFinite(rr) || !float.IsFinite(dist)) return null;
            return dist > rr;
        }

        // [0x104bbb61..0x104bbc0c]: FBox::GetCenter / GetExtent of the box, then per plane: each extent * normal product
        // stored as a float and made absolute; the box is outside when -(|z|+|y|+|x|) > (C.y*N.y + C.z*N.z) + C.x*N.x - W
        static bool BoxInFrustum(in FBox box, FPlane[] planes)
        {
            static X53 X(float v) => X53.From(v);   // every operation below is rounded to 53 bits or exact (X53.cs)
            static X53 R(X53 v) => X53.Round53(v);
            UEVector c = UE2Math.GetCenter(box), e = UE2Math.GetExtent(box);
            for (int i = 0; i < 6; i++)
            {
                FPlane p = planes[i];
                X53 px = X(Math.Abs((X(e.x) * X(p.X)).ToFloat())), py = X(Math.Abs((X(e.y) * X(p.Y)).ToFloat())), pz = X(Math.Abs((X(e.z) * X(p.Z)).ToFloat()));
                X53 dist = R(R(R(R(X(c.y) * X(p.Y)) + R(X(c.z) * X(p.Z))) + R(X(c.x) * X(p.X))) - X(p.W));
                if ((X53.Fcom(-R(R(pz + py) + px), dist) & 0x41) == 0) return false;
            }
            return true;
        }

        void Skip(UEObject a, string why)
        {
            string k = $"{a.Class.Name}: {why}";
            Skipped[k] = Skipped.GetValueOrDefault(k) + 1;
        }

        // the census journal's "Actor" scope around FDynamicActor::Render (UE2RenderList.Scopes; nothing when not recorded)
        void Render(UE2RenderList ri, UE2LevelSceneNode node, UE2DynamicActor d, List<UE2DynamicLight> lights, List<UE2ProjectorRenderInfo> projectors)
        {
            ri.EnterScope("Actor", d.Actor);
            object outer = ri.InterpActor;
            ri.InterpActor = d.Actor;   // render only: the key of this actor's root transform (UE2RenderList.InterpActor)
            try { RenderDynamicActor(ri, node, d, lights, projectors); }
            finally { ri.InterpActor = outer; ri.LeaveScope(); }
        }

        // Original: Engine.dll ?Render@FDynamicActor@@QAEXPAVFLevelSceneNode@@PAV?$TList@PAVFDynamicLight@@@@PAV?$TList@PAUFProjectorRenderInfo@@@@PAVFRenderInterface@@@Z
        // [HP3 thunk 0x103049a3, body 0x1049cc60] game path, with the selected lights (UE2LightSelect) and FUN_104bb6b0's projector
        // list (arg 3: passed on to the static mesh draw [0x1049cd7c] and the mesh instance, not to AEmitter::Render)
        void RenderDynamicActor(UE2RenderList ri, UE2LevelSceneNode node, UE2DynamicActor d, List<UE2DynamicLight> lights, List<UE2ProjectorRenderInfo> projectors)
        {
            var a = d.Actor; var F = node.F;
            if ((F.ShowFlags & 2) != 0) throw new NotSupportedException("FDynamicActor::Render: ShowFlags 2's actor vtable +0x100 (0x104a83b0)");
            a.Props.Put("LastRenderTime", Fl(Obj(a, PK.Level) ?? A.LevelInfo, PK.TimeSeconds));   // +0xbc = Level.TimeSeconds
            byte dt = (byte)Int(a, PK.DrawType);
            if (dt == 8 && a.GetProp(PK.StaticMesh) != null)
            {
                var s = Sm(d);
                // FUN_104b1180 reads the actor's skins (GetSkin, vtable +0xa4) at the draw: SetOpacity / SetSkinColor replace them
                UEMaterialNode[] SkinsNow() => a.GetProp(PK.Skins) is IList sk ? MaterialArray(sk) : Array.Empty<UEMaterialNode>();
                s.Skins = SkinsNow();
                // FUN_104b1180's Lumos fade FUN_104b0940 [call 0x104b21cc]: LevelInfo +0x66c PlayerHeroActor, its +0x620 bit 4
                // bLumosOn and +0x624 fLumosRadius (Pawn fields: another class there is refused)
                UE2SmLumos lumos = null;
                if (Int(a, PK.LumosType) != 0)
                {
                    var hero = A.LevelInfo is { } li ? Obj(li, PK.PlayerHeroActor) : null;
                    if (hero is not null && !UEInterpreter.ClassIsA(hero.Class, "Pawn"))
                        throw new NotSupportedException($"the Lumos fade FUN_104b0940: PlayerHeroActor is a {hero.Class.Name}, not a Pawn (+0x620 / +0x624 read)");
                    lumos = new UE2SmLumos
                    {
                        LumosType = (byte)Int(a, PK.LumosType),
                        bHidden = Hidden(a),
                        Location = a.GetV(PK.Location),
                        HasPawn = hero is not null,
                        PawnLocation = hero is null ? default : hero.GetV(PK.Location),
                        PawnLumos = hero is not null && Bit(hero, PK.bLumosOn),
                        PawnLumosRadius = hero is null ? 0f : Fl(hero, PK.fLumosRadius),
                    };
                }
                // the fade's writes to the actor (LumosType +0x2c, bHidden +0x70 0x200), made before SetOpacity and the bHidden test
                void LumosBack()
                {
                    if (lumos is null) return;
                    if ((byte)Int(a, PK.LumosType) != lumos.LumosType) a.Props.Put("LumosType", lumos.LumosType);
                    if (Hidden(a) != lumos.bHidden) a.SetDeclared("Actor", "bHidden", lumos.bHidden);
                }
                if (s.KarmaProps) { Skip(a, "the Karma model (vtable +0x148) of a bBlockKarma mesh with KarmaProps"); return; }
                var v = new UE2SmDrawView
                {
                    IsLit = F.RendMap is 5 or 7 or 8 or 0x1e || (F.RendMap == 0x10 && F.ActorMisc1),
                    IsWire = UE2BspDrawList.IsWire(A.Model, F.RendMap),
                    ShowFlags = F.ShowFlags,
                    RendMap = F.RendMap,
                    ViewOrigin = new UEVector(node.ViewOrigin.x, node.ViewOrigin.y, node.ViewOrigin.z),
                };
                IReadOnlyList<UE2SmLight> smLights = Array.Empty<UE2SmLight>();
                if (lights is not null)
                {
                    List<UE2SmLight> sl = UE2TickScratch.List<UE2SmLight>();
                    foreach (UE2DynamicLight l in lights) sl.Add(l.Sm);
                    smLights = sl;
                }
                UE2StaticMeshDraw.Render(ri, s, v, smLights, projectors, Batches, A.DefaultMaterial, lumos,
                    op =>
                    {
                        LumosBack();
                        A.SetOpacity(a, op);
                        d.Translucent = op < 1f;   // AActor::SetOpacity: ActorRenderData (+0x50) ->+0xbc = op < 1
                        s.Skins = SkinsNow();      // the section loop after the call reads GetSkin: SetOpacity's FinalBlends
                    }, F.LevelTime?.Invoke() ?? 0f, F.ProjectorWorld?.EngineRenders ?? true, node.ProjectorBatches);
                LumosBack();
            }
            else if (dt == 2 && a.GetProp(PK.Mesh) != null)
            {
                if (!Bit(a, PK.bSpecialHidden)) RenderMesh(ri, node, d, lights, projectors);   // +0x70 bit 0x400 [0x1049cdab]
            }
            else if (dt == 3 && UEInterpreter.ClassIsA(a.Class, "Brush") && a.GetProp(PK.Brush) != null) Skip(a, "UModel::Render of a brush");
            else if (dt == 1 && a.GetProp(PK.Texture) != null && F.RendMap != 0x1e)
            {
                var s3 = a.GetV(PK.DrawScale3D);
                UE2ActorSprite.Render(ri, new UE2ActorSprite.Inputs
                {
                    ScreenX = node.View.ScreenX,
                    ScreenY = node.View.ScreenY,
                    DrawScale = Fl(a, PK.DrawScale),
                    DrawScale3DX = s3.x,
                    DrawScale3DY = s3.y,
                    Location = a.GetV(PK.Location),
                    Style = Int(a, PK.Style),
                    Texture = A.Material(a.GetProp(PK.Texture)) ?? throw new NotSupportedException("sprite FUN_1049c3c0: the Texture has no material node"),
                }, UE2BspLightPass.ClassDefaults);
            }
            else if (dt == 10 && UEInterpreter.ClassIsA(a.Class, "Emitter"))
            {
                var view = new UE2ParticleDrawView
                {
                    ScreenToWorld = node.View.ScreenToWorld,
                    ViewOrigin = new UEVector(node.ViewOrigin.x, node.ViewOrigin.y, node.ViewOrigin.z),
                    RendMap = F.RendMap,
                    IsWire = UE2BspDrawList.IsWire(A.Model, F.RendMap),
                    IsOpenGL = false,
                    IsLit = F.RendMap is 5 or 7 or 8 or 0x1e || (F.RendMap == 0x10 && F.ActorMisc1),
                };
                var skins = a.GetProp(PK.Skins) as IList;
                var mesh = new UE2MeshEmitterInputs
                {
                    Mesh = me => A.StaticMesh(me.Obj.GetProp(PK.StaticMesh)),
                    DefaultMaterial = A.DefaultMaterial,
                    Skin = i => skins != null && i < skins.Count ? A.Material(skins[i]) : null,
                    Lights = SmLightObjects(lights),
                    Ambient = d.Ambient,
                };
                using var perf = UEHp3Perf.Enter(UEHp3Perf.Phase.Particles);
                if (UE2EmitterRender.Render(UE2EmitterViews.Emitter(a), view, F.ShowFlags, ri, F.RenderRandom, mesh, ParticleProjectorCheck) is { } why) Skip(a, why);
            }
            else if (dt == 12 && UEInterpreter.ClassIsA(a.Class, "FluidSurfaceInfo"))
            {
                // [0x1049cfa8..0x1049cfc9]: AFluidSurfaceInfo::Render(this FDynamicActor, scene node, lights, RI)
                var f = A.Fluid(a) ?? throw new NotSupportedException("AFluidSurfaceInfo::Render: a FluidSurfaceInfo without its native state");
                bool wire = UE2BspDrawList.IsWire(A.Model, F.RendMap);
                if (wire) throw new NotSupportedException("AFluidSurfaceInfo::Render under IsWire: the static wireframe UShader [0x107e83f8] is not ported");
                // the render inputs UE2FluidSurface keeps of the actor: +0x47c bShowBoundingBox / bUseNoRenderZ, +0x2c0 bUnlit,
                // bUseLightingFromBase with a Base (+0x4c), Skins[0] (+0x284), LocalToWorld (AActor vtable +0xb4)
                f.bShowBoundingBox = Bit(a, PK.bShowBoundingBox); f.bUseNoRenderZ = Bit(a, PK.bUseNoRenderZ); f.bUnlit = Bit(a, PK.bUnlit);
                f.LightingFromBase = Bit(a, PK.bUseLightingFromBase) && Obj(a, PK.Base) is not null;
                f.Skin0 = a.GetProp(PK.Skins) is IList sk && sk.Count > 0 ? A.Material(sk[0]) : null;
                f.LocalToWorld = d.LocalToWorld;
                var lv = Obj(a, PK.Level) ?? A.LevelInfo;
                var view = new UE2FluidView
                {
                    RendMap = F.RendMap,
                    IsWire = false,
                    OpenGL = false,
                    PhysicsDetail = lv is null ? null : Int(lv, PK.PhysicsDetailLevel),
                    IsLit = F.RendMap is 5 or 7 or 8 or 0x1e || (F.RendMap == 0x10 && F.ActorMisc1),
                };
                if (lights is not null) foreach (var l in lights) view.Lights.Add(l);
                UE2FluidSurface.Render(f, view, ri);
            }
            if (dt == 11 && a.GetProp(PK.AntiPortal) != null && (F.ShowFlags & 0x800000) != 0) throw new NotSupportedException("FDynamicActor::Render: the anti-portal lines");
        }

        // The lights as the mesh and emitter bodies take them (each FDynamicLight's +0x40 copied to its static mesh view), a
        // list of the running tick; null: an empty list.
        static List<object> SmLightObjects(List<UE2DynamicLight> lights)
        {
            List<object> r = UE2TickScratch.List<object>();
            if (lights is not null) foreach (UE2DynamicLight l in lights) { l.Sm.Float40 = l.Float40; r.Add(l.Sm); }
            return r;
        }

        // ---- DT_Mesh
        IUE2MeshInstance Instance(UEObject a) => A.MeshInstance(a)
            ?? throw new NotSupportedException($"MeshGetInstance of a Mesh that is neither a SkeletalMesh nor a VertMesh ({a.GetProp(PK.Mesh)})");

        static float[] MeshToWorld(IUE2MeshInstance inst) => inst switch
        {
            UE2SkeletalMeshInstance sk => sk.MeshToWorldMatrix(sk.Owner.PoseActor),
            UE2VertMeshInstance vi => vi.MeshToWorldMatrix(vi.Owner.PoseActor),
            _ => throw new NotSupportedException($"MeshToWorld of a {inst.GetType().Name}"),
        };

        // [0x1049cdb5..0x1049cec0]: Mesh->MeshGetInstance(actor)->Render(this, scene node, lights, projectors, RI) (vtable +0x12c);
        // then, for a USkeletalMesh, each Attached actor (+0x1dc) that is not bDeleteMe and has an AttachmentBone: the scene
        // node's FilterActor (vtable +0x28) with AttachmentBone None for the call, FilterAttachment (vtable +0x2c: 1 in every
        // shipped scene node, 0x10337630), USkeletalMesh::SetAttachmentLocation (it moves the attached actor; false: not
        // drawn), ClearRenderData, GetActorRenderData and its own FDynamicActor::Render with this actor's lights and projectors
        // (args +0xc / +0x10 / +0x14 passed on [0x1049cea0]), under this
        // actor's render state (no PushState / cull mode of its own).
        void RenderMesh(UE2RenderList ri, UE2LevelSceneNode node, UE2DynamicActor d, List<UE2DynamicLight> lights, List<UE2ProjectorRenderInfo> projectors)
        {
            var a = d.Actor; var F = node.F;
            var inst = Instance(a);
            var mats = A.MeshMaterials(a);
            List<object> L = SmLightObjects(lights);   // null: no lights
            var sphere = new FSphere4(d.Sphere.X, d.Sphere.Y, d.Sphere.Z, d.Sphere.W);
            var cam = node; while (cam.Parent != null) cam = cam.Parent;   // GetCameraSceneNode (vtable +4): the root camera node
            cam = cam.F.LodNode ?? cam;   // FShadowSceneNode's [0x104dff80]: Viewport +0x150 (the player scene node), else itself
            var view = new UE2SkelDrawView
            {
                FovAngle = F.ViewActorFov,
                RenderTargetSize = cam.F.Width,
                Viewport8C = cam.F.Width,
                RendMap = (int)F.RendMap,
                ShowFlags = F.ShowFlags,
                IsWire = UE2BspDrawList.IsWire(A.Model, F.RendMap),
                IsLit = F.RendMap is 5 or 7 or 8 or 0x1e || (F.RendMap == 0x10 && F.ActorMisc1),
            };
            switch (inst)
            {
                case UE2SkeletalMeshInstance sk:
                    view.Projection = cam.View.WorldToScreen;      // the camera node's +0x114
                    UE2SkeletalRender.Render(sk, DrawActor(a, sk.Owner.PoseActor, F), sphere, d.Ambient, view, L, projectors, i => mats[i], ri, UEHp3AnimNatives.GTicks);
                    // the list is read live (Num +0x1e0 each turn) [0x1049ce00]
                    for (int i = 0; a.GetProp(PK.Attached) is IList att && i < att.Count; i++)
                    {
                        if (att[i] is not UEObject at || Bit(at, PK.bDeleteMe) || UEHp3Level.NameIsNone(at.GetProp(PK.AttachmentBone))) continue;
                        if (!FilterActor(at, F.ShowFlags, ViewActor, ViewportActor, attachmentNone: true)) continue;
                        if (F.ShadowNode && !Bit(at, PK.bActorShadows)) continue;   // FShadowSceneNode::FilterAttachment [0x104e01b0]: +0x70 bit 2
                        UEName bone = at.GetProp(PK.AttachmentBone) as UEName;
                        UEVector rl = at.GetV(PK.RelativeLocation); UERotator rr = at.GetR(PK.RelativeRotation);
                        if (AttachCasesFile is { } cf) DumpAttachCases(cf, sk, bone, rl, rr);
                        if (!sk.AttachmentPlacement(bone, rl, rr, out var loc, out var rot)) continue;
                        A.SetAttachmentLocation(at, loc, rot);
                        UE2RenderRevision.Clear(at);
                        if (GetActorRenderData(at, F.NotPorted) is { } ad) Render(ri, node, ad, lights, projectors);
                    }
                    break;
                case UE2VertMeshInstance vi:
                    view.Projection = node.View.WorldToScreen;     // the scene node's own +0x114
                    UE2VertMeshRender.Render(vi, DrawActor(a, vi.Owner.PoseActor, F), sphere, d.Ambient, view, L, i => mats[i], ri);
                    break;
            }
        }

        // HP3_ATTACH_CASES=<file>: per attached actor drawn, the inputs and the port's AttachmentPlacement as JSON lines for
        // tools/hp3/attach_judge.py (the real SetAttachmentLocation under unicorn): the actor's bone, and two variants on the
        // same pose (an alias's bone named directly; a name no bone has) and, for a mesh without aliases (none on DungeonHUB),
        // one with an alias set put on the mesh for the dump only (alias -> the bone, TagCoords = the pose's last bone). Floats as bits.
        static readonly string AttachCasesFile = Environment.GetEnvironmentVariable("HP3_ATTACH_CASES");   // read once, not per attachment drawn
        static void DumpAttachCases(string file, UE2SkeletalMeshInstance sk, UEName bone, UEVector rl, UERotator rr)
        {
            static uint B(float f) => BitConverter.SingleToUInt32Bits(f);
            static string V(UEVector v) => $"{B(v.x)},{B(v.y)},{B(v.z)}";
            static string C(FCoords c) => $"[{V(c.Origin)},{V(c.X)},{V(c.Y)},{V(c.Z)}]";
            static string N(UEName n) => System.Text.Json.JsonSerializer.Serialize(n?.Value ?? "None");
            static string Ns(IEnumerable<UEName> ns) => "[" + string.Join(",", System.Linq.Enumerable.Select(ns, N)) + "]";
            var m = sk.Mesh;
            var names = new List<UEName> { bone };
            int alias = Array.FindIndex(m.Names2F0, n => string.Equals(n?.Value, bone?.Value, StringComparison.OrdinalIgnoreCase));
            if (alias >= 0) names.Add(m.Names2FC[alias]);
            names.Add(new UEName("HP3AttachJudgeNoBone"));
            var saved = (m.Names2F0, m.Names2FC, m.Coords308);
            if (m.Names2F0.Length == 0 && sk.BoneCoords.Length > 0)
            {
                var t = sk.BoneCoords[^1];
                m.Names2F0 = new[] { new UEName("HP3AttachJudgeTag") }; m.Names2FC = new[] { bone };
                m.Coords308 = new[] { new FSkelCoords { V0 = t.Origin, V1 = t.X, V2 = t.Y, V3 = t.Z } };
                names.Add(m.Names2F0[0]);
            }
            using var w = System.IO.File.AppendText(file);
            foreach (var n in names)
            {
                bool ok = sk.AttachmentPlacement(n, rl, rr, out var loc, out var rot);
                w.WriteLine($"{{\"bone\":{N(n)},\"aliases\":{Ns(m.Names2F0)},\"tagnames\":{Ns(m.Names2FC)},"
                    + $"\"tagcoords\":[{string.Join(",", Array.ConvertAll(m.Coords308, t => $"[{V(t.V0)},{V(t.V1)},{V(t.V2)},{V(t.V3)}]"))}],"
                    + $"\"bones\":{Ns(Array.ConvertAll(m.Bones1E0, b => b.Name00))},\"pose\":[{string.Join(",", Array.ConvertAll(sk.BoneCoords, C))}],"
                    + $"\"m2w\":{C(sk.MeshToWorld)},\"rl\":[{V(rl)}],\"rr\":[{rr.Pitch},{rr.Yaw},{rr.Roll}],"
                    + $"\"ok\":{(ok ? 1 : 0)},\"loc\":[{V(loc)}],\"rot\":[{rot.Pitch},{rot.Yaw},{rot.Roll}]}}");
            }
            (m.Names2F0, m.Names2FC, m.Coords308) = saved;
        }

        // The actor members the mesh bodies read (UE2SkelDrawActor's offsets).
        UE2SkelDrawActor DrawActor(UEObject a, in UE2PoseActor pose, UE2LevelFrame F)
        {
            var r = Flags(a);
            r.Pose = pose; r.LODBias = Fl(a, PK.LODBias); r.LODBiasSW = Fl(a, PK.LODBiasSW); r.SoftwareRendering = F.Scene.IsSoftwareRendering;
            r.Selected = Bit(a, PK.bSelected); r.Skins = MaterialArray(a.GetProp(PK.Skins) as IList ?? Array.Empty<object>());
            r.MaxLights = (byte)Int(a, PK.MaxLights);
            r.ProjectorBaseProjectors = (IList<UE2ProjectorRenderInfo>)ProjectorsOf(ProjectorBase(a));   // AActor +0x244 (the projector natives' table)
            r.LevelTime = F.LevelTime?.Invoke() ?? 0f; r.EngineRenders = F.ProjectorWorld?.EngineRenders ?? true;
            r.HasTexture = a.GetProp(PK.Texture) != null;
            r.ZoneEnvironmentMap = (a.GetProp(PK.Region) as UEObject)?.GetProp(PK.Zone) is UEObject z && z.GetProp(PK.EnvironmentMap) != null;
            r.LevelEnvironmentMap = (Obj(a, PK.Level) ?? A.LevelInfo).GetProp(PK.EnvironmentMap) != null;
            return r;
            // bUnlit (0x1) and bUseLightingFromBase (0x8) of +0x2c0, and the Base chain GetAmbientLightingActor walks
            static UE2SkelDrawActor Flags(UEObject o) => new()
            {
                Flags2C0 = (Bit(o, PK.bUnlit) ? 1u : 0) | (Bit(o, PK.bUseLightingFromBase) ? 8u : 0),
                Base = Bit(o, PK.bUseLightingFromBase) && Obj(o, PK.Base) is { } b ? Flags(b) : null,
            };
        }

        // The UE2SmActor of a DT_StaticMesh actor with this frame's render data and flags.
        UE2SmActor Sm(UE2DynamicActor d)
        {
            var a = d.Actor;
            var s = SmActor(a, d);
            s.RenderData = d.SmData(s.RenderData);
            s.bHidden = Hidden(a);
            s.NumProjectors = ProjectorsOf(a).Count;
            s.StaticMeshProjectors = StaticMeshProjectorsOf(a);
            s.ProjectorBaseStaticMeshProjectors = StaticMeshProjectorsOf(ProjectorBase(a));
            s.Flag35c_1000 = Bit(a, PK.bSelected); s.Flag70_1 = Bit(a, PK.bSpecialLit); s.Flag2c0_4 = Bit(a, PK.bStaticLighting);
            var la = Bit(a, PK.bUseLightingFromBase) && Obj(a, PK.Base) is { } bs ? AmbientLightingActor(bs) : a;
            s.AmbientActorUnlit = Bit(la, PK.bUnlit);
            s.ProjectorBaseProjectors = (IList<UE2ProjectorRenderInfo>)ProjectorsOf(ProjectorBase(a));
            // mesh +0x17c is read only with a StaticMesh (+0x44): FUN_104b0b50 returns at once without one [0x104b0b70..0x104b0b86]
            s.KarmaProps = Bit(a, PK.bBlockKarma) && a.GetProp(PK.StaticMesh) is { } mesh && A.StaticMeshHasKarmaProps(mesh);
            if (s.StaticMeshInstance is null && A.StaticMeshInstance(a.GetProp(PK.StaticMeshInstance)) is { } si)
            {
                s.StaticMeshInstance = si;
                s.InstanceLights = Array.ConvertAll(si.LightInfos, li => li.Object00 == 0 ? null : GetLightRenderData(A.MapObject(li.Object00)).Sm);
            }
            return s;
        }

        // Original: not exported: AActor::GetProjectorBase [HP3 0x104d20d0] (vtable +0x17c, every shipped class): the Base's
        // when !bCollideActors, bAcceptsProjectors and a Base; else the actor
        static UEObject ProjectorBase(UEObject a)
            => !Bit(a, PK.bCollideActors) && Bit(a, PK.bAcceptsProjectors) && Obj(a, PK.Base) is { } b ? ProjectorBase(b) : a;
    }
}
