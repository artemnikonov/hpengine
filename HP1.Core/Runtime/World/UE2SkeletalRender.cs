// HP3 (UE2) USkeletalMeshInstance::Render: the FRenderInterface calls that draw one skeletal actor (transform, lighting,
// the instance's skinned stream, one DrawPrimitive per smooth section with the section's material), recorded into Core's
// UE2RenderList (UE2RenderInterface.cs). The frontend executes the list; the skinned vertices are UE2SkeletalSkin.Skin of
// the instance at the LOD chosen here (the stream's GetStreamData, called by the device while drawing).
// Ported from the HP3 Engine.dll bodies named above each function (disassembly read). x87 at control word 0x027F: a register
// value is a double, a store to a float rounds once.
// Shipped data (169 skeletal meshes, mesh_judge census): no impostor (mesh +0xf4), no N-patches (mesh +0x130 <= 1), no rigid
// sections (LOD +0x2c). The paths only the editor or a debug view takes are refused loudly (NotSupportedException): the
// impostor, rigid sections, wireframe (UViewport::IsWire or instance +0x70: a transient UShader replaces every material),
// the per-section projector redraw (actor's GetProjectorBase Projectors or the frame's projector list, with ShowFlags
// 0x20000000), the debug skeleton (viewport +0x10c with instance +0x17c) and the bounding box (viewport +0x108).
// Judge: tools/hp3/mesh_judge.py, operation R (the real Render under unicorn with a recording FRenderInterface).
using System;
using System.Collections.Generic;
using HP1.UEScript;
using HP1.UEScript.Render;

namespace HP1.Core
{
    // The actor members Render reads (AActor offsets, HP3).
    public sealed class UE2SkelDrawActor
    {
        public UE2PoseActor Pose;           // Location, Rotation, DrawScale, DrawScale3D, ... (GetFrame, MeshToWorld)
        public float LODBias = 1f;          // +0xe0
        public float LODBiasSW = 1f;        // +0xe4
        public bool SoftwareRendering;      // XLevel (+0xa0) vtable +0xe4: read only when LODBiasSW != 1.0
        public uint Flags2C0;               // +0x2c0: bUnlit 0x1, bUseLightingFromBase 0x8
        public UE2SkelDrawActor Base;       // +0x4c
        public bool Selected;               // +0x35c & 0x1000
        public object[] Skins = Array.Empty<object>();   // +0x284
        public byte MaxLights;              // +0x294
        // GetProjectorBase() (vtable +0x17c) Projectors (+0x244): the projector passes remove expired infos
        public IList<UE2ProjectorRenderInfo> ProjectorBaseProjectors = Array.Empty<UE2ProjectorRenderInfo>();
        public double LevelTime;            // Level (+0x9c) TimeSeconds (+0x488): FProjectorRenderInfo::Render's time
        public bool EngineRenders = true;   // FProjectorRenderInfo::Render's engine gate (UE2ProjectorWorld.EngineRenders)
        public bool HasTexture;             // +0x25c != null (UVertMeshInstance::Render)
        public bool ZoneEnvironmentMap;     // Region.Zone (+0xa8) != null and its EnvironmentMap (+0x464) != null (vertex Render)
        public bool LevelEnvironmentMap;    // Level (+0x9c) EnvironmentMap (+0x464) != null (vertex Render)
    }

    // The scene node / viewport members Render reads.
    public sealed class UE2SkelDrawView
    {
        public float FovAngle;              // viewport actor +0x404
        public int RenderTargetSize;        // camera node's render target (+8) vtable +0x1c
        public float[] Projection;          // camera node +0x114 (FMatrix, 16 floats, row-major): FSceneNode::Project (vertex Render: the scene node's)
        public int Viewport8C;              // viewport +0x8c (vertex Render's LOD metric)
        public int RendMap;                 // viewport actor +0x5d0
        public uint ShowFlags;              // viewport actor +0x5c4
        public bool IsWire, IsLit;          // UViewport::IsWire / IsLit (UE2ViewportModes)
        public int Vp108, Vp10C, Vp110, Vp114;   // viewport +0x108 bounding box, +0x10c skeleton, +0x110 no draw, +0x114 shadow copy
    }

    public static class UE2ViewportModes
    {
        // Original: Engine.dll ?IsWire@UViewport@@QAEHXZ [HP3 thunk 0x1030852b, body 0x103f1a90]
        // engine60: viewport actor -> XLevel (+0xa0) -> +0x90 -> +0x60 (nonzero in the game).
        public static bool IsWire(bool hasActor, bool engine60, int rendMap)
        {
            if (!hasActor) return false;
            if (engine60 && rendMap != 0xd && rendMap != 0xe && rendMap != 0xf && rendMap != 1) return false;
            return rendMap is not (0x12 or 0x14 or 0x13 or 0x1a or 0x1f or 0x15 or 0x1e or 0x10);
        }

        // Original: Engine.dll ?IsLit@UViewport@@QAEHXZ [HP3 thunk 0x1030bfa5, body 0x103360f0]
        // misc5C8: viewport actor +0x5c8.
        public static bool IsLit(bool hasActor, int rendMap, int misc5C8)
            => hasActor && (rendMap is 5 or 7 or 8 or 0x1e || (rendMap == 0x10 && misc5C8 != 0));
    }

    public sealed partial class UE2SkeletalMeshInstance
    {
        public int CurrentLOD;              // +0xf8
        public float LODMetric;             // +0xfc
        public int ForcedLOD;               // +0x19c: 1..LOD count forces LOD ForcedLOD - 1
        public int Int70;                   // +0x70: wireframe (refused)
        public int Int17C;                  // +0x17c: debug skeleton bone count (refused with viewport +0x10c)
        public int ShadowCopy1A8;           // +0x1a8: the skinning core's shadow copy (not ported; Render sets it)
        // The FSkinVertexStream subobject at +0x80 (vtable 0x1065767c; constructor [HP3 0x103732b0]: revision 1, flag 0):
        public int SkinStreamRevision98 = 1;   // +0x98 (stream +0x18): GetRevision [HP3 0x1033a6b0]
        public int SkinStreamActiveA0;      // +0xa0 (stream +0x20): Render sets it to 1; 0 makes GetSize answer 0
    }

    // One pooled vertex stream (0x28 bytes, vtable 0x10677210, alloc tag "VertexPool"): the stream object the device sees in
    // place of a source stream. Stride, components and data are the source's (vtable +8 / +0x18 / +0x1c forward to +0x1c);
    // +0x10 / +0x14 of its vtable answer 1 (a D3DUSAGE_DYNAMIC buffer, N-patches when the device has them).
    public sealed class UE2PooledVertexStream
    {
        public int Capacity;         // +0x10: GetSize [HP3 0x104aef40], the source's size when the entry was made
        public int RevisionBase;     // +0x14
        public int Counter;          // +0x18
        public object Source;        // +0x1c
        public int Ttl;              // +0x24
        // The cache id (+8, a new one per entry) is the entry itself. Not original fields: what GetStreamData gave at the
        // revision the device last uploaded (a new device resource starts at revision 0, a pooled revision is >= 1).
        public float[] Data; public int DataRevision;

        // Original: Engine.dll not exported: FUN_104af0d0 [HP3 0x104af0d0] (thunk 0x1030b348; callers: Render 0x104f12cf, Tick 0x104af1cc)
        public void SetSource(object source)
        {
            Source = source;
            if (source != null) RevisionBase = ++Counter;
        }

        // Original: Engine.dll not exported: FUN_104af080 [HP3 0x104af080] (vtable 0x10677210 + 4)
        public int GetRevision(int sourceRevision) => Counter = sourceRevision + RevisionBase;
    }

    // The engine's list of pooled vertex streams [HP3 Engine 0x1093ea94], newest first.
    public sealed class UE2VertexPool
    {
        public readonly List<UE2PooledVertexStream> Entries = new();

        // The entry for a source of `size` bytes: among the entries at least that large, the one bound to the source, else
        // the free one with the least slack (the first of equals); none -> a new entry of exactly `size` at the head.
        // Original: Engine.dll not exported: FUN_104af350 [HP3 0x104af350] (thunk 0x10303792; caller: Render 0x104f12b3)
        public UE2PooledVertexStream Allocate(object source, int size)
        {
            UE2PooledVertexStream best = null; int slack = int.MaxValue;
            foreach (var e in Entries)
            {
                if (e.Capacity < size) continue;
                if (e.Source != null)
                {
                    if (!ReferenceEquals(e.Source, source)) continue;
                    best = e; break;
                }
                if (best == null || e.Capacity - size < slack) { best = e; slack = e.Capacity - size; }
            }
            if (best == null) Entries.Insert(0, best = new UE2PooledVertexStream { Capacity = size });
            return best;
        }

        // Once per FPlayerSceneNode::Render / FCameraSceneNode::Render (after the scene; call sites 0x1049e51f, 0x1049f451):
        // every entry loses its source and one tick of life; the expired ones leave the list and the render device flushes
        // their resource (RenDev vtable +0x80 with the cache id). Returns the flushed entries, list order.
        // Original: Engine.dll not exported: FUN_104af190 [HP3 0x104af190] (thunk 0x10308ae4)
        public List<UE2PooledVertexStream> Tick()
        {
            var flushed = UE2TickScratch.List<UE2PooledVertexStream>();   // the caller (EndScene) copies it out
            for (int i = 0; i < Entries.Count; i++)
            {
                var e = Entries[i];
                e.SetSource(null);
                if (--e.Ttl > 0) continue;
                Entries.RemoveAt(i--); flushed.Add(e);
            }
            return flushed;
        }
    }

    public static class UE2SkeletalRender
    {
        // The one pool of the engine (the frame owner ticks it; a judge unit starts with a new one)
        public static UE2VertexPool Pool = new();
        // Called once at the end of every FPlayerSceneNode::Render (UE2PlayerSceneNode.Render, call site 0x1049f451) with the
        // scene's list; the other call site 0x1049e51f (the Render body before FPlayerSceneNode's) has no port yet. Ticks the pool (FUN_104af190) and
        // records the flushed entries' cache ids so the frontend drops their device resources.
        public static void EndScene(UE2RenderList sceneList) { foreach (var e in Pool.Tick()) sceneList.FlushedResources.Add(e); }
        // Original: Engine.dll ?GetComponents@FSkinVertexStream@@UAEHPAUFVertexComponent@@@Z [HP3 thunk 0x10306e0b, body 0x1033a6d0]
        static readonly UE2VertexComponent[] SkinComponents = { new(1, 0), new(1, 1), new(2, 4) };

        // [HP3 Engine] constants of Render's LOD metric
        const double FovToHalfRad = 0.008726646259971648;   // qword 0x10675f78
        const float LodVertScale = 0.003f, LodVertBias = 0.25f;           // 0x1067534c, 0x1066d6c8
        const float LodSizeScale = 0.00109375f, LodSizeBias = 0.3f;       // 0x1067a73c, 0x1066ca74
        const float LodMetricScale = 420f;                                // 0x1067a738

        // FMatrix * FPlane(v, 1) as the bodies inline it (TransformFPlane): ((x*m[j] + y*m[4+j]) + z*m[8+j]) + w*m[12+j] in
        // the register, one float store per component.
        static float Row(float[] m, int j, float x, float y, float z, float w)
            => (float)(((((double)x * m[j]) + (double)y * m[4 + j]) + (double)z * m[8 + j]) + (double)w * m[12 + j]);

        // Original: Engine.dll ?Project@FSceneNode@@QAE?AVFPlane@@VFVector@@@Z [HP3 thunk 0x10306195, body 0x10496bb0] (W only:
        // the fourth component of the camera node's +0x114 matrix times (V, 1), stored as a float)
        public static float ProjectW(float[] m, in UEVector v) => Row(m, 3, v.x, v.y, v.z, 1f);

        // Original: Core.dll ?GetMax@FVector@@QBEMXZ [HP3 0x1010b940] (fcomp: an unordered compare takes the later component)
        public static float GetMax(in UEVector v)
        {
            float m = !(v.x >= v.y) ? v.y : v.x;
            return !(m >= v.z) ? v.z : m;
        }

        // Original: Engine.dll ?GetAmbientLightingActor@AActor@@QAEPAV1@XZ [HP3 thunk 0x1030afa1, body 0x103219d0]
        public static UE2SkelDrawActor GetAmbientLightingActor(UE2SkelDrawActor a)
        {
            while ((a.Flags2C0 & 8) != 0 && a.Base != null) a = a.Base;
            return a;
        }

        // Original: Engine.dll ?GetSkin@AActor@@UAEPAVUMaterial@@H@Z [HP3 0x103e1d00]
        static object GetSkin(UE2SkelDrawActor a, int i) => i < a.Skins.Length ? a.Skins[i] : null;

        // Original: Engine.dll ?GetMaterial@UMeshInstance@@UAEPAVUMaterial@@HPAVAActor@@@Z [HP3 0x1034b6b0] (instance vtable +0x120)
        // meshMaterial: the mesh's Materials (+0x70) element by index.
        public static object GetMaterial(UE2LodMesh mesh, Func<int, object> meshMaterial, int idx, UE2SkelDrawActor a)
        {
            if (a != null && GetSkin(a, idx) != null) return GetSkin(a, idx);
            int n = mesh.Objects70?.Length ?? 0;
            if (idx != 0 && idx < n)
            {
                if (idx < 0) throw new NotSupportedException("GetMaterial: a negative material index reads before the Materials array");
                return meshMaterial(idx);
            }
            if (a != null && a.Skins.Length != 0) return a.Skins[0];
            if (idx >= 0 && idx < n) return meshMaterial(idx);
            if (idx < n) return null;                  // negative index
            return n > 0 ? meshMaterial(0) : null;
        }

        // Original: Engine.dll ?Render@USkeletalMeshInstance@@UAEXPAVFDynamicActor@@PAVFLevelSceneNode@@PAV?$TList@PAVFDynamicLight@@@@PAV?$TList@PAVFProjectorRenderInfo@@@@PAVFRenderInterface@@@Z [HP3 0x104f08b0]
        // da: FDynamicActor +0xa8 bounding sphere (W at +0xb4), +0xb8 ambient colour. lights: the TList nodes' lights in order.
        // ticks: GTicks for the GetFrame inside. view == null: no scene node (nothing drawn; GetFrame and SetTransform still run).
        public static void Render(UE2SkeletalMeshInstance inst, UE2SkelDrawActor a, in FSphere4 daSphere, uint daAmbient,
            UE2SkelDrawView view, IReadOnlyList<object> lights, IReadOnlyList<UE2ProjectorRenderInfo> projectors, Func<int, object> meshMaterial,
            UE2RenderList ri, long ticks)
        {
            UE2SkeletalMesh mesh = inst.Mesh;
            int nLod = mesh.LodModels1F0?.Length ?? 0;
            if (nLod == 0) return;                                   // the body logs "...has no LODs" and returns
            if (mesh.IntF4 != 0) throw new NotSupportedException("skeletal Render: impostor mesh (+0xf4)");
            // RenderPreProcess [HP3 0x104fb7e0] returns 1
            inst.ShadowCopy1A8 = view != null && view.Vp114 != 0 ? 1 : 0;
            float[] M = inst.MeshToWorldMatrix(a.Pose, UE2TickScratch.M16());   // read here and copied by SetTransform
            UEVector lodPoint = a.Pose.Location;

            // the LOD metric 0x104f0ad9..0x104f0c22 (view is the camera node / viewport; the body dereferences it unchecked)
            if (view == null) throw new NotSupportedException("skeletal Render without a scene node (the original dereferences it)");
            float tan = UEX87Transcendental.AppTan(X87Ext.From((double)view.FovAngle * FovToHalfRad)).ToFloat();
            float va = (float)((double)mesh.LodModels1F0[0].Int18 * LodVertScale + LodVertBias);
            int size = view.RenderTargetSize > 0x334 ? view.RenderTargetSize : 0x334;
            float vb = (float)((double)size * LodSizeScale + LodSizeBias);
            double d = (double)ProjectW(view.Projection, lodPoint) - mesh.FloatEC;
            if (!(1.0 < d)) d = 1.0;
            float q = (float)(((d * mesh.FloatE0) * va) * tan);
            float lodbias = 1f;
            if (!(a.LODBiasSW == 1.0) && a.SoftwareRendering) lodbias = a.LODBiasSW;
            UEVector s3 = a.Pose.DrawScale3D;
            float gmax = GetMax(s3);
            float metric = (float)((((((((double)a.Pose.DrawScale / q) * mesh.FloatDC) * a.LODBias) * gmax) * lodbias) * vb) * LodMetricScale);
            inst.LODMetric = metric;
            int lod = 0;
            if (inst.ForcedLOD >= 1 && inst.ForcedLOD <= nLod) inst.CurrentLOD = inst.ForcedLOD - 1;
            else if (nLod > 1)
            {
                while (lod < nLod - 1 && mesh.LodModels1F0[lod].Float108 >= metric) lod++;
                int cur = inst.CurrentLOD;
                if (cur < lod)
                {
                    FSkelLodModel c = mesh.LodModels1F0[cur];
                    if (c.Float108 <= (double)c.Float10C + metric) lod = cur;
                }
                inst.CurrentLOD = lod;
            }

            bool wire = view.IsWire || inst.Int70 != 0;
            if (wire) throw new NotSupportedException("skeletal Render: wireframe (IsWire or instance +0x70)");
            inst.GetFrame(a.Pose, ticks);
            bool debugBones = view.Vp10C != 0 && inst.Int17C != 0;
            bool draw = view.Vp110 == 0;
            ri.SetTransform(0, M, ri.InterpActor);

            FSkelLodModel L = mesh.LodModels1F0[inst.CurrentLOD];
            int smooth = L.Sections1C?.Length ?? 0, rigid = L.Sections28?.Length ?? 0;
            if (draw)
            {
                if (smooth > 0 || rigid > 0) Lighting(inst, a, daSphere, daAmbient, view, lights, M, ri);
                if (smooth > 0)
                {
                    // With instance +0x1a8 set (viewport +0x114) the skinning core keeps a shadow copy (+0x190) at an upload
                    // and Render's tail 0x104f399a then draws influence-coloured lines (mesh_judge reached it at 0x104f3b1a
                    // once the stream's upload ran): not ported.
                    if (inst.ShadowCopy1A8 != 0) throw new NotSupportedException("skeletal Render: influence debug view (viewport +0x114: the skinning core's shadow copy and tail 0x104f399a not ported)");
                    inst.SkinStreamActiveA0 = 1;
                    // 0x104f12a9..0x104f12d4: the pooled stream of the skin stream's size (GetSize [HP3 0x104e1080]: the
                    // LOD's vertex count (instance vtable +0x150 [0x104e8080]) << 5), bound to it, 500 ticks of life
                    UE2PooledVertexStream pe = Pool.Allocate(inst, L.Int18 << 5);
                    if (!ReferenceEquals(pe.Source, inst)) pe.SetSource(inst);
                    pe.Ttl = 0x1f4;
                    // The device [HP3 D3DDrv 0x1001bdd0] asks the revision and, when its resource's differs, the size and
                    // the data (GetStreamData [HP3 0x104e3b60] -> instance vtable +0x14c [0x104f6390] -> the skinning core)
                    int rev = pe.GetRevision(inst.SkinStreamRevision98);
                    if (rev != pe.DataRevision)
                    {
                        // NOT ORIGINAL, allocation only: the skinned vertices go into a buffer no held frame carries (UE2FrameRecycle)
                        // and the replaced one is retired: only finished frames still carry it
                        float[] old = pe.Data;
                        pe.Data = UE2SkeletalSkin.Skin(mesh, inst.BoneCoords, inst.CurrentLOD, UE2FrameRecycle.RentFloats(L.SkinFloats > 0 ? L.SkinFloats : Math.Max(0, L.Int18) * 8));
                        pe.DataRevision = rev;
                        UE2FrameRecycle.RetireFloats(old);
                    }
                    ri.SetVertexStreams(0, new[] { new UE2VertexStream { Owner = inst, Kind = "SkinStream", Stride = 0x20,
                        Components = SkinComponents, CacheId = pe, Revision = rev, CacheSize = pe.Capacity, Upload = pe.Data } });
                    if (mesh.Float130 > 1f) throw new NotSupportedException("skeletal Render: N-patch tesselation (mesh +0x130 > 1)");
                    if (L.IndexBuffer34.Revision < 1) L.IndexBuffer34.Revision = 1;
                    // FRawIndexBuffer (vtable 0x10655f98): cache id +0x10 [HP3 0x104b40a0], revision +0x18 [0x104b40c0], index size 2 [0x104b4100]
                    ri.SetIndexBuffer(new UE2IndexBuffer
                    {
                        Owner = L.IndexBuffer34,
                        Kind = "LOD+0x34",
                        Indices = L.IndexBuffer34.Indices,
                        CacheId = L.IndexBuffer34,
                        Revision = L.IndexBuffer34.Revision
                    }, 0);
                    int first = 0;
                    for (int s = 0; s < smooth; s++)
                    {
                        FSkelLodSection sec = L.Sections1C[s];
                        if (sec.Word12 == 0) continue;
                        object mat = GetMaterial(mesh, meshMaterial, mesh.ItemsD0[sec.Word00].Int04, a);
                        ri.SetMaterial(mat);
                        ri.DrawPrimitive(0, first, sec.Word12, sec.Word04, sec.Word06);
                        // [0x104f14bc..0x104f1703] with base projectors or a projector list, not wire (refused above) and ShowFlags
                        // 0x20000000: PushState, EnableLighting off; each base info (an expired one removed from the base's
                        // Projectors) and each live listed info draws the section again with its GetMaterial over the section's
                        // material (the 0x400000 flag that would skip an info without RenderInfo flag 2 is set only when wire);
                        // PopState
                        var bp = a.ProjectorBaseProjectors;
                        if ((bp.Count != 0 || projectors.Count != 0) && (view.ShowFlags & 0x20000000) != 0)
                        {
                            ri.PushState();
                            ri.EnableLighting(false, false, false, null, false, default);
                            UEMaterialNode baseMat = ri.Binder is { } b ? b.Node(mat) : mat as UEMaterialNode;
                            void Pass(UE2ProjectorRenderInfo info)
                            {
                                ri.SetMaterial(info.GetMaterial(baseMat, ri.Binder), info.InterpOwner);
                                ri.DrawPrimitive(0, first, sec.Word12, sec.Word04, sec.Word06);
                            }
                            for (int i = 0; i < bp.Count; i++)
                            {
                                if (!bp[i].Render(a.LevelTime, a.EngineRenders)) { bp.RemoveAt(i); i--; continue; }
                                Pass(bp[i]);
                            }
                            for (int i = 0; i < projectors.Count; i++) { var info = projectors[i]; if (info.Render(a.LevelTime, a.EngineRenders)) Pass(info); }
                            ri.PopState();
                        }
                        first += sec.Word12 * 3;
                    }
                }
                if (rigid != 0) throw new NotSupportedException("skeletal Render: rigid sections (LOD +0x2c)");
            }
            if (debugBones) throw new NotSupportedException("skeletal Render: debug skeleton (viewport +0x10c)");
            if (view.Vp108 != 0) throw new NotSupportedException("skeletal Render: bounding box (viewport +0x108)");
            // Tail 0x104f29fe..~0x104f3f7e, debug views, NOT PORTED (verifier finding 1); refused on every trigger the port can see:
            // (a) 0x104f2ab1 collision primitives via FLineBatcher (ShowFlags bit 31, uniform scale);
            // (b) 0x104f38fd mesh +0x338 UKMeshProps::Draw / Karma vt+0x148 (ShowFlags 0x08000000);
            // (c) 0x104f399a re-skin + influence-coloured lines (instance +0x1a8 && shadow copy +0x194): refused above, at the smooth sections, whenever +0x1a8 is set;
            // (d) level +0x44+0x84 debug flag: canvas text with actor / light names (flag not visible to the port).
            if ((view.ShowFlags & 0x80000000) != 0) throw new NotSupportedException("skeletal Render: collision-primitive debug view (ShowFlags bit 31, tail 0x104f2ab1 not ported)");
            if ((view.ShowFlags & 0x08000000) != 0) throw new NotSupportedException("skeletal Render: KMeshProps debug draw (ShowFlags 0x08000000, tail 0x104f38fd not ported)");
        }

        // 0x104f0e49..0x104f125b and 0x104f15c0..0x104f160d (not wireframe)
        static void Lighting(UE2SkeletalMeshInstance inst, UE2SkelDrawActor a, in FSphere4 daSphere, uint daAmbient,
            UE2SkelDrawView view, IReadOnlyList<object> lights, float[] M, UE2RenderList ri)
        {
            bool rm7 = view.RendMap == 7;
            if (a.Selected && (view.ShowFlags & 0x20000) != 0)
            {
                ri.EnableLighting(true, false, false, null, rm7, daSphere);
                ri.SetAmbientLight(0xff80ff80);
                return;
            }
            UE2SkelDrawActor la = GetAmbientLightingActor(a);
            if ((la.Flags2C0 & 1) == 0 && view.IsLit)
            {
                int max = a.MaxLights;
                UEVector o = inst.BoneCoords.Length != 0 ? inst.BoneCoords[0].Origin
                    : throw new NotSupportedException("skeletal Render: lit with no bones posed");
                float px = Row(M, 0, o.x, o.y, o.z, 1f), py = Row(M, 1, o.x, o.y, o.z, 1f), pz = Row(M, 2, o.x, o.y, o.z, 1f);
                UEVector loc = a.Pose.Location;
                float dx = (float)((double)px - loc.x), dy = (float)((double)py - loc.y), dz = (float)((double)pz - loc.z);
                // FPlane::operator+ (Core, float adds), then FSphere(FVector, W = FDynamicActor +0xb4)
                var sphere = new FSphere4(daSphere.X + dx, daSphere.Y + dy, daSphere.Z + dz, daSphere.W);
                ri.EnableLighting(true, false, true, null, rm7, sphere);
                for (int i = 0; i < lights.Count && i < max; i++) ri.SetLight(i, lights[i], 1f);
                ri.SetAmbientLight(daAmbient);
                return;
            }
            ri.EnableLighting(false, false, false, null, false, new FSphere4(0, 0, 0, 0));
        }
    }
}
