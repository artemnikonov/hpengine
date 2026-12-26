// HP3 AProjector (stage 4 "frame", D-93): the projector's frustum and matrices. Ported from the HP3 Engine.dll
// disassembly (bodies named on each function); judged against the real bodies by tools/hp3/projector_judge.py.
// x87 at PC53: a register value is a double, a dword store a float.
using System;
using System.Collections.Generic;
using HP1.Core;
using Vector3 = HP1.UEScript.UEVector;

namespace HP1.UEScript.Render
{
    public sealed class UE2Projector
    {
        // The actor: Location (+0x150), Rotation (+0x15c), DrawScale (+0x268), Physics (+0x41).
        public UEOctreeActor Actor;
        public object ProjTexture;                  // +0x3fc
        public int ProjUSize, ProjVSize;            // ProjTexture's MaterialUSize / MaterialVSize (vtable +0x7c / +0x80)
        public int FOV;                             // +0x400
        public int MaxTraceDistance;                // +0x404
        public byte MaterialBlendingOp, FrameBufferBlendingOp;   // +0x3f8, +0x3f9
        public uint Flags408;                       // +0x408: 0x1 BSP, 0x2 terrain, 0x4 / 0x10 actors, 0x40 bClipBSP, 0x100, 0x200 bGradient, 0x400, 0x800
        public bool bGradient { get => (Flags408 & 0x200) != 0; set => Flags408 = (Flags408 & ~0x200u) | (value ? 0x200u : 0); }
        public string ProjectTag = "None";          // +0x40c (FName)
        public uint Flags410;                       // +0x410: bit 0 -> Attach only adds the render info to the level's list
        public object GradientTexture;              // +0x4f4
        public int GradientVSize;                   // GradientTexture's VSize (+0x48)
        public FPlane[] FrustumPlanes = new FPlane[6];           // +0x414
        public UEVector[] FrustumVertices = new UEVector[8];     // +0x474
        public FBox Box;                                         // +0x4d4
        public UE2ProjectorRenderInfo RenderInfo;                // +0x4f0
        public float[] GradientMatrix = new float[16];           // +0x4f8
        public float[] Matrix = new float[16];                   // +0x538
        public UE2ProjectorPrimitive Primitive;                  // AProjector::GetPrimitive's object, made once (UEHp3Projectors.PrimitiveOf)

        static float F(double v) => (float)v;

        static UEVector Corner(UEVector l, float r, UEVector n)   // x, y: the product stored first; z in the register
            => new UEVector(F((double)F((double)r * n.x) + l.x), F((double)F((double)r * n.y) + l.y), F((double)r * n.z + l.z));

        static FPlane Plane(UEVector a, UEVector b, UEVector c)
        {
            var (n, w) = UEHp3CoreMath.Plane(a, b, c);
            return new FPlane { X = n.x, Y = n.y, Z = n.z, W = w };
        }

        // Original: Engine.dll ?CalcMatrix@AProjector@@UAEXXZ [HP3 0x1048f180] (thunk 0x1030c7ed)
        // With a ProjTexture: the frustum's near corners (Location + R * the SafeNormal of +-Z +-Y of the rotation's axes,
        // R half the diagonal of the texture times DrawScale), the near plane, the perspective side planes through the
        // apex Location - X * (USize * DrawScale / 2) / tan(FOV / 2), Matrix = that frame's matrix times the projection,
        // the far corners MaxTraceDistance / cos(FOV / 2) along each apex ray, the far plane, the gradient matrix
        // (bGradient with a GradientTexture), and Box around the eight corners; with a RenderInfo attached [0x1049041f] its
        // Matrix and InvMatrix (Core FMatrix::Inverse) are refreshed.
        // Refused (no shipped trigger: every shipped projector has Physics 0 and FOV > 0): Physics PHYS_Rotating (5) (the
        // corners without SafeNormal), FOV 0 (the orthographic branch 0x1048f736..0x1048fc21).
        public static void CalcMatrix(UE2Projector p)
        {
            if (p.ProjTexture == null) return;
            UEOctreeActor a = p.Actor;
            if (a.Physics == 5) throw new NotSupportedException("AProjector::CalcMatrix: Physics PHYS_Rotating (no shipped projector, not ported)");
            if (p.FOV == 0) throw new NotSupportedException("AProjector::CalcMatrix: FOV 0, the orthographic frustum (no shipped projector, not ported)");
            // GMath.UnitCoords / Rotation [Core 0x101074d0]: X the direction; Y and Z the frustum's sides
            FCoords c = UE2Math.Div(UE2Math.Unit, a.Rotation);
            UEVector X = c.X, Z = c.Z, L = a.Location;
            float nYx = -c.Y.x, nYy = -c.Y.y, nYz = -c.Y.z;
            float uw = F((double)p.ProjUSize * a.DrawScale);
            double vh = (double)p.ProjVSize * a.DrawScale;
            float vhF = F(vh);
            float r = F(Math.Sqrt(vh * vhF * 0.25 + (double)uw * uw * 0.25));   // appSqrt [Core]: fsqrt
            // 0x1048f4a5: the near corners
            var v = p.FrustumVertices;
            v[0] = Corner(L, r, UE2Math.SafeNormal(new UEVector(F((double)Z.x + nYx), F((double)Z.y + nYy), F((double)Z.z + nYz))));
            v[1] = Corner(L, r, UE2Math.SafeNormal(new UEVector(F((double)Z.x - nYx), F((double)Z.y - nYy), F((double)Z.z - nYz))));
            v[2] = Corner(L, r, UE2Math.SafeNormal(new UEVector(F((double)-Z.x - nYx), F((double)-Z.y - nYy), F((double)-Z.z - nYz))));
            v[3] = Corner(L, r, UE2Math.SafeNormal(new UEVector(F((double)-Z.x + nYx), F((double)-Z.y + nYy), F((double)-Z.z + nYz))));
            p.FrustumPlanes[0] = new FPlane { X = X.x, Y = X.y, Z = X.z, W = F(((double)X.z * L.z + (double)X.y * L.y) + (double)X.x * L.x) };
            // 0x1048fc26: the perspective frustum
            double half = (double)p.FOV * 0.5 * 0.017453292519943295;
            X87Ext h = X87Ext.From(half);
            float tanF = UEX87Transcendental.AppTan(h).ToFloat();   // Core ?appTan@@YANN@Z [HP3 0x10118bb0]: fptan
            float cosF = UEX87Transcendental.Fcos(h).ToFloat();     // Core ?appCos@@YANN@Z [HP3 0x10118b90]: fcos
            double d = (double)uw * 0.5 / tanF;
            var o = new UEVector(F((double)L.x - F(d * X.x)), F((double)L.y - F(d * X.y)), F((double)L.z - F(d * X.z)));
            p.FrustumPlanes[1] = Plane(o, v[1], v[0]);
            p.FrustumPlanes[2] = Plane(o, v[2], v[1]);
            p.FrustumPlanes[3] = Plane(o, v[3], v[2]);
            p.FrustumPlanes[4] = Plane(o, v[0], v[3]);
            float[] frame = UE2SkeletalMeshInstance.CoordsMatrix(new FCoords { Origin = o, X = c.Y, Y = new UEVector(-Z.x, -Z.y, -Z.z), Z = X }, UE2TickScratch.M16());
            float s = F(0.5 / tanF);
            var proj = UE2TickScratch.M16();
            proj[0] = s; proj[5] = s; proj[8] = 0.5f; proj[9] = 0.5f; proj[10] = 1f; proj[15] = 1f;
            // written into the projector's own array (nothing else holds it: the render info and the particle info copy it)
            p.Matrix = UEHp3Matrix.Mul(frame, proj, p.Matrix is { Length: 16 } ? p.Matrix : null);   // Core ??DFMatrix@@QBE?AV0@V0@@Z [HP3 0x10107e80]
            for (int i = 0; i < 4; i++)
            {
                UEVector n = UE2Math.SafeNormal(new UEVector(F((double)v[i].x - o.x), F((double)v[i].y - o.y), F((double)v[i].z - o.z)));
                float m = p.MaxTraceDistance;
                UEVector e = UE2Math.Div(new UEVector(F((double)m * n.x), F((double)m * n.y), F((double)p.MaxTraceDistance * n.z)), cosF);
                v[4 + i] = new UEVector(F((double)v[i].x + e.x), F((double)v[i].y + e.y), F((double)v[i].z + e.z));
            }
            // 0x10490257: the far plane
            float fx = -X.x, fy = -X.y, fz = -X.z;
            p.FrustumPlanes[5] = new FPlane { X = fx, Y = fy, Z = fz, W = F(((double)fz * v[7].z + (double)fy * v[7].y) + (double)v[7].x * fx) };
            if (p.bGradient && p.GradientTexture != null)
            {
                int q = p.MaxTraceDistance / p.GradientVSize;
                var g = new UEVector(F((double)L.x - F((double)X.x * q)), F((double)L.y - F((double)X.y * q)), F((double)L.z - F((double)X.z * q)));
                float gs = F((double)(p.GradientVSize * p.MaxTraceDistance) / (p.GradientVSize - 2));
                p.GradientMatrix = UE2SkeletalMeshInstance.CoordsMatrix(new FCoords { Origin = g, Y = UE2Math.Div(X, gs) }, p.GradientMatrix is { Length: 16 } ? p.GradientMatrix : null);
            }
            p.Box = UE2Math.BoxInit();
            for (int i = 0; i < 8; i++) UE2Math.Add(ref p.Box, v[i]);
            if (p.RenderInfo is { } ri)
            {
                ri.Matrix = (float[])p.Matrix.Clone();
                ri.InvMatrix = UE2SceneMatrices.Inverse(p.Matrix);   // Core ?Inverse@FMatrix@@QAE?AV1@XZ [HP3 0x10108850]
            }
        }

        // Original: Engine.dll ?Detach@AProjector@@UAEXH@Z [HP3 0x10492830]
        // With a RenderInfo: its Projector cleared, Expires = Level.TimeSeconds (+0x488) or, when that compares equal to 0,
        // the float [0x10667370] = -1.0 (already expired, yet not 0);
        // bForce clears LastRenderTime; one reference released; RenderInfo = null.
        public static void Detach(UE2Projector p, float timeSeconds, bool force)
        {
            var ri = p.RenderInfo;
            if (ri == null) return;
            ri.Projector = null;
            ri.Expires = timeSeconds != 0f ? timeSeconds : -1.0f;
            if (force) ri.LastRenderTime = 0.0;
            ri.RefCount--;
            p.RenderInfo = null;
        }

        // Original: Engine.dll ?execAbandonProjector@AProjector@@QAEXAAUFFrame@@QAX@Z [HP3 0x1048e510] (thunk 0x103072f2)
        // With a RenderInfo and a Lifetime that does not compare equal to 0 (fcomp [0x1065202c]; test ah, 0x44; jnp): its
        // Expires (qword) = Lifetime + Level.TimeSeconds (in the register); then Abandon (vtable +0x1a4).
        // Original: Engine.dll ?Abandon@AProjector@@UAEXXZ [HP3 0x10492960] (thunk 0x1030c950)
        // With a RenderInfo: its Projector cleared, one reference released, RenderInfo = null (Expires is left).
        public static void Abandon(UE2Projector p, float lifetime, float timeSeconds)
        {
            if (p.RenderInfo is { } r && !(lifetime == 0f)) r.Expires = (double)lifetime + timeSeconds;
            var ri = p.RenderInfo;
            if (ri == null) return;
            ri.Projector = null;
            ri.RefCount--;
            p.RenderInfo = null;
        }
    }

    // What AProjector::Attach reads besides the projector (named by offset where the name is not established).
    public sealed class UE2ProjectorWorld
    {
        public bool GEngineSet = true, Engine5C = true, Engine50 = true, Engine48 = true;   // GEngine, +0x5c, +0x2c->+0x58->+0x50, +0x48
        public byte LevelInfo5B4;                  // LevelInfo +0x5b4 (Attach returns when it is 1)
        public float TimeSeconds;                  // LevelInfo +0x488
        public List<UE2TerrainRenderData> ZoneTerrains = new();   // the projector's Region.Zone (+0xa8) -> +0x418 / +0x41c
        public UE2TerrainDevice Device;            // for CheckComputeDataOnLoad
        public readonly List<UE2ProjectorRenderInfo> LevelProjectors = new();   // XLevel +0x1138
        public UE2Model Model;                     // XLevel +0x90
        public Func<int, UEMaterialNode> SurfaceMaterial;   // by surface index: its Material (FBspSurf +0x0) as an object
        // XLevel->Hash (+0xf0) ActorEncroachmentCheck's result actors in list order (null: no hash)
        public Func<UE2Projector, IEnumerable<UEOctreeActor>> EncroachingActors;
        public Func<UEOctreeActor, List<UE2ProjectorRenderInfo>> ActorProjectors;   // AActor +0x244 Projectors
        public Func<UEOctreeActor, string> TagOf;          // AActor +0xc0 Tag
        public Func<UEOctreeActor, bool> IsStatic;         // AActor +0x70 bit 0x100 bStatic
        public Func<UEOctreeActor, UE2StaticMeshProjectorTarget> StaticMeshTarget;   // a bStatic static mesh actor's mesh, matrices, list
        // FProjectorRenderInfo::Render's gate (FUN_10416580): GEngine +0x48, +0x5c, +0x2c->+0x58->+0x50 all set
        public bool EngineRenders => Engine48 && Engine5C && Engine50;
    }

    // FStaticProjectorInfo (0x30 bytes): one projector's piece of one terrain sector or one BSP node.
    public sealed class UE2StaticProjectorInfo
    {
        public UE2ProjectorRenderInfo RenderInfo;   // +0x0
        public UEMaterialNode Material;             // +0x4 (terrain: null; BSP: the surface's material when it is used)
        public int Int2C;                           // +0x2c (BSP: the material's TwoSided)
        public readonly List<(UEVector Position, float Attenuation)> Vertices = new();   // +0x8, 16 bytes each
        public readonly List<(float U, float V)> UVs = new();                            // +0x14, 8 bytes each (BSP)
        public readonly List<ushort> Indices = new();                                    // +0x20 (terrain)
    }

    public static class UE2ProjectorAttach
    {
        // Original: Engine.dll ?Attach@AProjector@@UAEXXZ [HP3 0x104944f0] (thunk 0x1030c059)
        // Returns when GEngine is set and +0x5c or +0x2c->+0x58->+0x50 is 0, without a ProjTexture, or when LevelInfo +0x5b4
        // is 1. CalcMatrix (vtable +0x1a8); the editor's block (GIsEditor: +0x578 = Location, vtable +0x110) is not ported
        // (GIsEditor is 0 in the game); RenderInfo = new FProjectorRenderInfo(this, 0), one reference. Flags410 bit 0: a
        // second reference and the level's list (+0x1138), nothing else. Else Flags408 0x2: per terrain of the projector's
        // zone, Box.TransformBy(ToHeightmap), appFloor of its x / y bounds, divided (idiv) by TerrainSectorSize; every
        // sector in range whose Box intersects the projector's Box gets UTerrainSector::AttachProjector with the bounds
        // made sector-relative and clamped to 0 .. Quads - 1.
        // Flags408 0x1: the BSP nodes (below). Flags408 0x14 (bProjectStaticMesh 4 / bProjectActor 0x10) with a collision hash
        // (XLevel +0xf0) [0x10494926..0x10494a86]: the hash's ActorEncroachmentCheck (vtable +0x1c; GMem, this, Location,
        // Rotation, TRACE_Projectors 0x8000, 0) - its box the projector's (UProjectorPrimitive) - and per result actor with
        // bAcceptsProjectors (+0x70 0x10000000) and ProjectTag None or equal to its Tag (+0xc0): bProjectStaticMesh and a
        // StaticMesh (+0x44): bStatic (+0x70 0x100) -> the static mesh projector FUN_10493560 / ~FUN_104934e0
        // (UE2StaticMeshProjector.Attach), else AActor::AttachProjector; else bProjectActor and no StaticMesh ->
        // AActor::AttachProjector, in the query's order.
        // The query runs right after CalcMatrix here (it reads only actor state and the projector's Box / planes, which the
        // terrain and BSP blocks do not change), and every static mesh actor's inputs are gathered there, so that a refusal
        // comes before the RenderInfo and every sector, node or actor list write: a refused Attach leaves only CalcMatrix's
        // members (rewritten by the next Attach) and the hash's CollisionTag stamps (the original stamps the same actors in
        // the same call).
        public static void Attach(UE2Projector p, UE2ProjectorWorld w)
        {
            if (w.GEngineSet && (!w.Engine5C || !w.Engine50)) return;
            if (p.ProjTexture == null || w.LevelInfo5B4 == 1) return;
            UE2Projector.CalcMatrix(p);
            List<(UEOctreeActor Actor, UE2StaticMeshProjectorTarget Static)> toActors = null;
            if ((p.Flags410 & 1) == 0 && (p.Flags408 & 0x14) != 0 && w.EncroachingActors != null)
            {
                toActors = UE2TickScratch.List<(UEOctreeActor Actor, UE2StaticMeshProjectorTarget Static)>();
                foreach (UEOctreeActor a in w.EncroachingActors(p))
                {
                    if (!a.bAcceptsProjectors) continue;
                    if (!p.ProjectTag.Equals("None", StringComparison.OrdinalIgnoreCase) && !p.ProjectTag.Equals(w.TagOf(a), StringComparison.OrdinalIgnoreCase)) continue;
                    if ((p.Flags408 & 4) != 0 && a.HasStaticMesh)
                    {
                        toActors.Add((a, w.IsStatic(a) ? (w.StaticMeshTarget ?? throw new NotSupportedException("AProjector::Attach: a bStatic static mesh actor without the static mesh inputs")).Invoke(a) : null));
                    }
                    else if ((p.Flags408 & 0x10) != 0 && !a.HasStaticMesh) toActors.Add((a, null));
                }
            }
            var ri = p.RenderInfo = new UE2ProjectorRenderInfo(p, 0f);
            ri.RefCount++;
            if ((p.Flags410 & 1) != 0)
            {
                ri.RefCount++;
                w.LevelProjectors.Add(ri);
                return;
            }
            if ((p.Flags408 & 2) != 0)
                foreach (var t in w.ZoneTerrains)
                {
                    FBox hb = UE2Math.TransformBy(p.Box, t.ToHeightmap);   // Core ?TransformBy@FBox@@QBE?AV1@ABVFCoords@@@Z
                    int x0 = UE2Math.Floor(hb.Min.x), x1 = UE2Math.Floor(hb.Max.x), y0 = UE2Math.Floor(hb.Min.y), y1 = UE2Math.Floor(hb.Max.y);
                    int ss = t.TerrainSectorSize, sectorsX = t.SectorsX, sectorsY = t.SectorsY;
                    for (int sy = y0 / ss; sy <= y1 / ss; sy++)
                    {
                        if (sy < 0 || sy >= sectorsY) continue;
                        for (int sx = x0 / ss; sx <= x1 / ss; sx++)
                        {
                            if (sx < 0 || sx >= sectorsX) continue;
                            var sec = t.Sectors[sectorsX * sy + sx];
                            if (!UE2Math.Intersect(sec.Box, p.Box)) continue;
                            static int Clamp(int v, int hi) => v < 0 ? 0 : (v < hi ? v : hi);
                            AttachToSector(t, sec, p, ri, w,
                                Clamp(x0 - ss * sx, sec.QuadsX - 1), Clamp(y0 - ss * sy, sec.QuadsY - 1),
                                Clamp(x1 - ss * sx, sec.QuadsX - 1), Clamp(y1 - ss * sy, sec.QuadsY - 1));
                        }
                    }
                }
            if ((p.Flags408 & 1) != 0)
            {
                // [0x10494858..0x10494923]: ConvexVolumeMultiCheck(Box +0x4d4, planes +0x414, 6, Rotation.Vector()) on
                // Level.XLevel.Model, then AttachProjector per node with the planes only under bClipBSP (0x40)
                var nodes = UE2TickScratch.List<int>();
                ConvexVolumeMultiCheck(w.Model, p.Box, p.FrustumPlanes, 6, UE2Math.Div(UE2Math.Unit, p.Actor.Rotation).X, nodes);
                foreach (int n in nodes) AttachToNode(w.Model, n, ri, (p.Flags408 & 0x40) != 0 ? p.FrustumPlanes : null, w);
            }
            if (toActors != null)
                foreach (var (a, st) in toActors)
                    if (st != null) UE2StaticMeshProjector.Attach(st, ri);
                    else AttachToActor(w.ActorProjectors(a), p, w);
        }

        // Original: Engine.dll ?AttachProjector@AActor@@QAEXPAVAProjector@@@Z [HP3 0x104dd710] (thunk 0x1030a5a6)
        // The actor's Projectors (+0x244): every info whose Render(Level.TimeSeconds) [FUN_10416580] says expired removed; then
        // the projector's RenderInfo takes a reference (even when it is already in the list) and is added unless it is there.
        public static void AttachToActor(List<UE2ProjectorRenderInfo> projectors, UE2Projector p, UE2ProjectorWorld w)
        {
            for (int i = 0; i < projectors.Count; i++)
                if (!projectors[i].Render(w.TimeSeconds, w.EngineRenders)) { projectors.RemoveAt(i); i--; }
            var ri = p.RenderInfo;
            ri.RefCount++;
            if (!projectors.Contains(ri)) projectors.Add(ri);
        }

        // Original: Engine.dll ?DetachProjector@AActor@@QAEXPAVAProjector@@@Z [HP3 0x104dd7e0] (thunk 0x103033d7)
        // One reference of the projector's RenderInfo released, then the info removed from the actor's Projectors (RemoveItem).
        public static void DetachFromActor(List<UE2ProjectorRenderInfo> projectors, UE2Projector p)
        {
            var ri = p.RenderInfo;
            ri.RefCount--;
            projectors.RemoveAll(x => x == ri);
        }

        // Original: Engine.dll ?execAttachActor@AProjector@@QAEXAAUFFrame@@QAX@Z [HP3 0x10492030] (thunk 0x10309dd6)
        // With a RenderInfo and an actor: the actor's expired infos removed (as AActor::AttachProjector); the RenderInfo added
        // with a reference when it is not in the list.
        public static void ExecAttachActor(List<UE2ProjectorRenderInfo> projectors, UE2Projector p, UE2ProjectorWorld w)
        {
            var ri = p.RenderInfo;
            if (ri == null || projectors == null) return;
            for (int i = 0; i < projectors.Count; i++)
                if (!projectors[i].Render(w.TimeSeconds, w.EngineRenders)) { projectors.RemoveAt(i); i--; }
            if (projectors.Contains(ri)) return;
            ri.RefCount++;
            projectors.Add(ri);
        }

        // Original: Engine.dll ?execDetachActor@AProjector@@QAEXAAUFFrame@@QAX@Z [HP3 0x104921f0] (thunk 0x10302351)
        // With a RenderInfo and an actor whose Projectors holds it: one reference released, the entry removed.
        public static void ExecDetachActor(List<UE2ProjectorRenderInfo> projectors, UE2Projector p)
        {
            var ri = p.RenderInfo;
            if (ri == null || projectors == null) return;
            int i = projectors.IndexOf(ri);
            if (i == -1) return;
            ri.RefCount--;
            projectors.RemoveAt(i);
        }

        // Original: Engine.dll ?AttachProjector@UTerrainSector@@QAEXPAVAProjector@@PAUFProjectorRenderInfo@@HHHH@Z [HP3 0x105333f0]
        // CheckComputeDataOnLoad; every attached info whose RenderInfo->Render(Level.TimeSeconds) [FUN_10416580] says expired
        // is removed; a new FStaticProjectorInfo: per vertex (minX..maxX+1, minY..maxY+1) the terrain vertex and its
        // attenuation = fade * facing, facing = max(0, -Dir . GetVertexNormal) unless RenderInfo flag 0x10 (else 1), fade =
        // clamp(1 - ((P - Location) . Dir) * (1 / MaxTraceDistance), 0, 1) with RenderInfo flag 4 (else 1), Dir the projector's
        // Rotation.Vector(); per quad (minX..maxX, minY..maxY) its two triangles (split by EdgeTurnBitmap, wound by
        // Inverted), each dropped when its three vertices share one frustum plane's outcode bit [0x10523560]. No index: the
        // info is freed; else it takes a reference to the RenderInfo and is appended.
        public static void AttachToSector(UE2TerrainRenderData t, UE2TerrainSectorState s, UE2Projector p, UE2ProjectorRenderInfo ri,
                                          UE2ProjectorWorld w, int minX, int minY, int maxX, int maxY)
        {
            UE2TerrainRender.CheckComputeDataOnLoad(t, w.Device);
            for (int i = 0; i < s.Projectors.Count; i++)
                if (!s.Projectors[i].RenderInfo.Render(w.TimeSeconds, w.EngineRenders)) { s.Projectors.RemoveAt(i); i--; }
            var info = new UE2StaticProjectorInfo();
            UEVector dir = UE2Math.Div(UE2Math.Unit, p.Actor.Rotation).X;   // Core ?Vector@FRotator@@QAE?AVFVector@@XZ [HP3 0x10107830]
            float inv = (float)(1.0 / p.MaxTraceDistance);
            int hx = t.HeightmapX;
            UEVector L = p.Actor.Location;
            float ndx = -dir.x, ndy = -dir.y, ndz = -dir.z;
            for (int y = minY; y <= maxY + 1; y++)
                for (int x = minX; x <= maxX + 1; x++)
                {
                    UEVector v = t.Vertices[(s.OffsetY + y) * hx + s.OffsetX + x];
                    double facing = 1.0;
                    if ((ri.Flags & 0x10) == 0)
                    {
                        UEVector n = UE2TerrainRender.GetVertexNormal(t, s.OffsetX + x, s.OffsetY + y);
                        facing = ((double)ndy * n.y + (double)ndz * n.z) + (double)ndx * n.x;
                        if (facing < 0.0 || double.IsNaN(facing)) facing = 0.0;
                    }
                    double fade = 1.0;
                    if ((ri.Flags & 4) != 0)
                    {
                        double d = (((double)v.x - L.x) * dir.x + ((double)v.y - L.y) * dir.y) + ((double)v.z - L.z) * dir.z;
                        fade = 1.0 - d * inv;
                        fade = fade < 0.0 ? 0.0 : (fade < 1.0 ? fade : 1.0);
                    }
                    info.Vertices.Add((v, (float)(fade * facing)));
                }
            int W = maxX - minX + 2;
            for (int y = minY; y <= maxY; y++)
                for (int x = minX; x <= maxX; x++)
                {
                    int g = (s.OffsetY + y) * hx + s.OffsetX + x;
                    int o00 = Outcode(p.FrustumPlanes, t.Vertices[g]), o10 = Outcode(p.FrustumPlanes, t.Vertices[g + 1]);
                    int o11 = Outcode(p.FrustumPlanes, t.Vertices[g + hx + 1]), o01 = Outcode(p.FrustumPlanes, t.Vertices[g + hx]);
                    int dy = y - minY;
                    int i00 = dy * W - minX + x, i10 = i00 + 1, i01 = (dy + 1) * W - minX + x, i11 = i01 + 1;
                    bool turn = (t.EdgeTurnBitmap[g >> 5] & (1u << (g & 31))) != 0;
                    void Tri(int oa, int ob, int oc, int a, int b, int c)
                    {
                        if ((oa & ob & oc & 0x3f) != 0) return;
                        info.Indices.Add((ushort)a); info.Indices.Add((ushort)b); info.Indices.Add((ushort)c);
                    }
                    if (turn)
                    {
                        if (t.Inverted) Tri(o00, o01, o10, i00, i10, i01); else Tri(o00, o01, o10, i00, i01, i10);
                        if (t.Inverted) Tri(o01, o11, o10, i01, i10, i11); else Tri(o01, o11, o10, i01, i11, i10);
                    }
                    else
                    {
                        if (t.Inverted) Tri(o00, o01, o11, i00, i11, i01); else Tri(o00, o01, o11, i00, i01, i11);
                        if (t.Inverted) Tri(o00, o11, o10, i00, i10, i11); else Tri(o00, o11, o10, i00, i11, i10);
                    }
                }
            if (info.Indices.Count == 0) return;
            info.Material = null; info.Int2C = 0;
            ri.RefCount++;
            info.RenderInfo = ri;
            s.Projectors.Add(info);
        }

        // Original: Engine.dll ?AttachProjector@UModel@@QAEXHPAUFProjectorRenderInfo@@PAVFPlane@@@Z [HP3 0x1044ced0] (thunk 0x103058fd)
        // Expired infos of the node removed (as the sector's); a new info: the node's vertices in reverse order, attenuation
        // = fade * facing as in UTerrainSector::AttachProjector but facing from the node's plane. Material: the surface's
        // when MaterialBlendingOp (RenderInfo +0x20) is set; else a UTexture with bMasked|bAlphaTexture (+0x80 & 3); a UShader
        // with an Opacity (TwoSided to +0x2c either way); a UFinalBlend with FrameBufferBlending 2 (TwoSided to +0x2c). With
        // a material, UVs = (P - Points[pBase]) . (Vectors[vTextureU / V] / USize / VSize). Then per clip plane (six, only
        // when given) the polygon is cut: a point inserted between two vertices of strictly opposite distance, its UV
        // interpolated from the stale slot FArray::Insert leaves (cur + (cur - prev) * t), and the vertices behind removed
        // (the UVs are not). Kept when a vertex is left: a reference to the RenderInfo and appended to the node's list.
        public static void AttachToNode(UE2Model m, int iNode, UE2ProjectorRenderInfo ri, FPlane[] clip, UE2ProjectorWorld w)
        {
            ref FBspNode n = ref m.Nodes[iNode];
            FBspSurf surf = m.Surfs[n.iSurf];
            UE2Projector p = ri.Projector;
            UEVector dir = UE2Math.Div(UE2Math.Unit, p.Actor.Rotation).X;   // Core ?Vector@FRotator@@QAE?AVFVector@@XZ
            float inv = (float)(1.0 / p.MaxTraceDistance);
            m.NodeProjectors ??= new List<UE2StaticProjectorInfo>[m.Nodes.Length];
            var list = m.NodeProjectors[iNode] ??= new List<UE2StaticProjectorInfo>();
            for (int i = 0; i < list.Count; i++)
                if (!list[i].RenderInfo.Render(w.TimeSeconds, w.EngineRenders)) { list.RemoveAt(i); i--; }
            var info = new UE2StaticProjectorInfo();
            var verts = info.Vertices;
            UEVector L = p.Actor.Location;
            for (int k = 0; k < n.NumVertices; k++)
            {
                UEVector v = m.Points[m.Verts[n.iVertPool + n.NumVertices - 1 - k].pVertex];
                double facing = 1.0;
                if ((ri.Flags & 0x10) == 0)
                {
                    facing = ((double)-dir.z * n.Plane.Z + (double)-dir.y * n.Plane.Y) + (double)-dir.x * n.Plane.X;
                    if (facing < 0.0 || double.IsNaN(facing)) facing = 0.0;
                }
                double fade = 1.0;
                if ((ri.Flags & 4) != 0)
                {
                    double d = (((double)v.x - L.x) * dir.x + ((double)v.y - L.y) * dir.y) + ((double)v.z - L.z) * dir.z;
                    fade = 1.0 - d * inv;
                    fade = fade < 0.0 ? 0.0 : (fade < 1.0 ? fade : 1.0);
                }
                verts.Add((v, (float)(fade * facing)));
            }
            info.Material = null; info.Int2C = 0;
            UEMaterialNode mat = w.SurfaceMaterial(n.iSurf);
            if (ri.MaterialBlendingOp != 0) info.Material = mat;
            else if (mat != null) info.Material = ProjectedBase(mat, out info.Int2C);
            var uvs = info.UVs;
            if (info.Material != null)
            {
                UEVector b = m.Points[surf.pBase];
                UEVector tu = UE2Math.Div(m.Vectors[surf.vTextureU], (float)UEMaterialCompiler.MaterialSize(info.Material, "USize"));
                UEVector tv = UE2Math.Div(m.Vectors[surf.vTextureV], (float)UEMaterialCompiler.MaterialSize(info.Material, "VSize"));
                foreach (var (v, _) in verts)
                {
                    double dx = (double)v.x - b.x, dy = (double)v.y - b.y, dz = (double)v.z - b.z;
                    uvs.Add(((float)((dx * tu.x + (double)tu.z * dz) + (double)tu.y * dy), (float)((dx * tv.x + (double)tv.z * dz) + (double)tv.y * dy)));
                }
            }
            if (clip != null)
                for (int pl = 0; pl < 6; pl++)
                {
                    FPlane P = clip[pl];
                    var dist = UE2TickScratch.List<float>();
                    foreach (var (v, _) in verts) dist.Add((float)(((double)v.z * P.Z + (double)v.y * P.Y) + (double)P.X * v.x - P.W));
                    int prev = verts.Count - 1;
                    for (int i = 0; i < verts.Count;)
                    {
                        double di = dist[i], dp = dist[prev];
                        if (!(dp * di < 0.0)) { prev = i; i++; continue; }
                        float t = (float)-(dp / (di - dp));
                        var (pv, pw) = verts[prev]; var (cv, cw) = verts[i];
                        float fdx = (float)((double)cv.x - pv.x);
                        float fdz = (float)(((double)cv.z - pv.z) * t), fdy = (float)(((double)cv.y - pv.y) * t), fdx2 = (float)((double)fdx * t);
                        verts.Insert(i, (new UEVector((float)((double)fdx2 + pv.x), (float)((double)pv.y + fdy), (float)((double)pv.z + fdz)),
                                         (float)(((double)cw - pw) * t + pw)));
                        if (info.Material != null)
                        {
                            uvs.Insert(i, uvs[i]);   // FArray::Insert leaves the slot as it was: the element now at i + 1
                            var (ui, vi) = uvs[i]; var (up, vp) = uvs[prev];
                            uvs[i] = ((float)(((double)ui - up) * t + ui), (float)(((double)vi - vp) * t + vi));
                        }
                        dist.Insert(i, 0f);
                        prev = i + 1; i += 2;
                    }
                    int wi = 0;
                    for (int k = 0; k < dist.Count; k++)
                        if (!(dist[k] < 0f)) wi++; else verts.RemoveAt(wi);
                }
            if (verts.Count <= 0) return;
            info.RenderInfo = ri;
            ri.RefCount++;
            list.Add(info);
        }

        // The base material a projection without MaterialBlendingOp keeps (UModel::AttachProjector [0x1044ced0]; the same
        // test in FBspDrawList::AddNode [0x104a3931..0x104a39e8]): a UTexture with bMasked|bAlphaTexture (+0x80 & 3); a UShader
        // with an Opacity (+0x40), TwoSided (+0x60 bit 0) either way; a UFinalBlend with FrameBufferBlending (+0x40) 2 and its
        // TwoSided (+0x44 bit 3); else none.
        internal static UEMaterialNode ProjectedBase(UEMaterialNode mat, out int twoSided)
        {
            twoSided = 0;
            if (mat.IsA("Texture") && (mat.B("bMasked") || mat.B("bAlphaTexture"))) return mat;
            if (mat.IsA("Shader")) { twoSided = mat.B("TwoSided") ? 1 : 0; return mat.O("Opacity") != null ? mat : null; }
            if (mat.IsA("FinalBlend") && mat.U("FrameBufferBlending") == 2) { twoSided = mat.B("TwoSided") ? 1 : 0; return mat; }
            return null;
        }

        // Original: Engine.dll ?ConvexVolumeMultiCheck@UModel@@QAEHAAVFBox@@PAVFPlane@@HVFVector@@AAV?$TArray@H@@@Z [HP3 0x10543c80]
        // Result emptied; with nodes: the BSP walked by FUN_10543a00 with the box's centre and its extent * 1.1f; then every
        // found node whose surface is not PF_Invisible (PolyFlags bit 0 keeps it unchecked) is removed when, for some plane,
        // none of its vertices is in front ((p.z P.z + p.y P.y) + p.x P.x - P.w > 0). Returns the count.
        public static int ConvexVolumeMultiCheck(UE2Model m, in FBox box, FPlane[] planes, int numPlanes, UEVector dir, List<int> result)
        {
            result.Clear();
            if (m.Nodes == null || m.Nodes.Length == 0) return 0;
            UEVector e = UE2Math.GetExtent(box);
            var ext = new UEVector((float)(e.x * (double)1.1f), (float)(e.y * (double)1.1f), (float)(e.z * (double)1.1f));   // [0x1067012c]
            BoxFilter(m, 0, UE2Math.GetCenter(box), ext, dir, result);
            for (int i = 0; i < result.Count; i++)
            {
                ref FBspNode n = ref m.Nodes[result[i]];
                if ((m.Surfs[n.iSurf].PolyFlags & 1) != 0) continue;
                for (int j = 0; j < numPlanes; j++)
                {
                    FPlane P = planes[j];
                    bool front = false;
                    for (int k = 0; k < n.NumVertices && !front; k++)
                    {
                        UEVector q = m.Points[m.Verts[n.iVertPool + k].pVertex];
                        front = ((double)q.z * P.Z + (double)q.y * P.Y) + (double)q.x * P.X - P.W > 0.0;
                    }
                    if (!front) { result.RemoveAt(i); i--; break; }
                }
            }
            return result.Count;
        }

        // Original: Engine.dll not exported: FUN_10543a00 [HP3 0x10543a00] (cdecl, recursive; called by ConvexVolumeMultiCheck
        // 0x10543d47): per node the box's push-out |e.x P.x| + |e.y P.y| + |e.z P.z| (each product stored, z + y + x) against the
        // centre's distance: in front (dist > pushout) -> iFront, behind (dist < -pushout) -> iBack, else every node of the
        // coplanar chain (iPlane) facing the direction ((d.z P.z + d.y P.y) + d.x P.x < -0.0001, qword [0x1067db30]) is
        // added, the front recursed, then the back.
        static void BoxFilter(UE2Model m, int iNode, UEVector c, UEVector e, UEVector d, List<int> result)
        {
            while (iNode != -1)
            {
                ref FBspNode n = ref m.Nodes[iNode];
                FPlane P = n.Plane;
                double push = ((double)Math.Abs((float)((double)e.z * P.Z)) + Math.Abs((float)((double)e.y * P.Y))) + Math.Abs((float)((double)e.x * P.X));
                double dist = (((double)c.x * P.X + (double)c.y * P.Y) + (double)c.z * P.Z) - P.W;
                if (dist > push) { iNode = n.iFront; continue; }
                if (dist < -push) { iNode = n.iBack; continue; }
                for (int k = iNode; k != -1; k = m.Nodes[k].iPlane)
                {
                    FPlane Q = m.Nodes[k].Plane;
                    if (((double)d.z * Q.Z + (double)d.y * Q.Y) + (double)d.x * Q.X < -0.0001) result.Add(k);
                }
                BoxFilter(m, n.iFront, c, e, d, result);
                iNode = n.iBack;
            }
        }

        // Original: Engine.dll not exported: FUN_10523560 [HP3 0x10523560] (ecx the six planes, edx the point; called by
        // UTerrainSector::AttachProjector 0x10533734): bit i set when ((Pi.Y v.y + Pi.Z v.z) + v.x Pi.X) - Pi.W <= 0 (an
        // unordered compare leaves it clear).
        internal static int Outcode(FPlane[] pl, UEVector v)
        {
            int r = 0;
            for (int i = 0; i < 6; i++)
                if ((((double)pl[i].Y * v.y + (double)pl[i].Z * v.z) + (double)v.x * pl[i].X) - pl[i].W <= 0.0) r |= 1 << i;
            return r;
        }
    }

    // FProjectorRenderInfo (0x160 bytes, GMalloc "FProjectorRenderInfo"): what a projector leaves on the surfaces it touches.
    public sealed class UE2ProjectorRenderInfo
    {
        public UE2Projector Projector;              // +0x0 (cleared by Detach)
        public int RefCount;                        // +0x4
        public double LastRenderTime;               // +0x8
        public double Expires;                      // +0x10
        public object Material;                     // +0x18: the projector's ProjTexture
        public object GradientTexture;              // +0x1c
        public byte MaterialBlendingOp, FrameBufferBlendingOp;   // +0x20, +0x21
        public float[] Matrix, InvMatrix;           // +0x24, +0x64
        public UEVector BoxCenter, BoxExtent;       // +0xa4, +0xb0
        public FPlane[] FrustumPlanes = new FPlane[6];           // +0xbc
        public float[] GradientMatrix;              // +0x11c
        public int Flags;                           // +0x15c: 1 FOV != 0, 2 projector 0x100, 4 gradient, 8 projector 0x800, 0x10 projector 0x400

        // Original: Engine.dll not exported: FUN_1048e990 [HP3 0x1048e990] (FProjectorRenderInfo(AProjector*, FLOAT Expires);
        // thunk 0x10309e71, only caller AProjector::Attach 0x104945c9)
        public UE2ProjectorRenderInfo(UE2Projector p, float expires)
        {
            Expires = expires;
            Projector = p;
            Material = p.ProjTexture;
            MaterialBlendingOp = p.MaterialBlendingOp; FrameBufferBlendingOp = p.FrameBufferBlendingOp;
            Matrix = (float[])p.Matrix.Clone();
            InvMatrix = UE2SceneMatrices.Inverse(Matrix);          // Core ?Inverse@FMatrix@@QAE?AV1@XZ [HP3 0x10108850]
            BoxCenter = UE2Math.GetCenter(p.Box);
            BoxExtent = UE2Math.GetExtent(p.Box);
            Array.Copy(p.FrustumPlanes, FrustumPlanes, 6);
            GradientTexture = p.GradientTexture;
            GradientMatrix = (float[])p.GradientMatrix.Clone();
            uint f = p.Flags408;
            Flags = (int)((((((f >> 1) & 0x400) | (f & 0x100)) >> 1) | (f & 0x400)) >> 6)   // 0x800 -> 8, 0x100 -> 2, 0x400 -> 0x10
                  | (p.FOV != 0 ? 1 : 0) | ((f & 0x200) != 0 && p.GradientTexture != null ? 4 : 0);
        }

        // Original: Engine.dll not exported: FUN_10416580 [HP3 0x10416580] (thunk 0x1030a5dd; called per attached info by
        // UTerrainSector::AttachProjector 0x10533451 with Level.TimeSeconds): false and one reference released when the info
        // has expired, else LastRenderTime = time and true. Only an info Detach gave an Expires (!= 0) can expire: when the
        // engine draws no 3D (GEngine +0x48, +0x5c, +0x2c->+0x58->+0x50 not all set: engineRenders false), when
        // Expires <= time, or when LastRenderTime != 0 and time - LastRenderTime > 1.0 (qword [0x1066c0f8]).
        public bool Render(double time, bool engineRenders)
        {
            if (Expires != 0.0 && (!engineRenders || Expires <= time || (LastRenderTime != 0.0 && time - LastRenderTime > 1.0)))
            {
                RefCount--;
                return false;
            }
            LastRenderTime = time;
            return true;
        }

        // The three UProjectorMaterial objects FUN_10492c10 constructs once per process (StaticConstructObject of
        // UProjectorMaterial::PrivateStaticClass [0x10932a58], Outer the transient package, Name NAME_None, flags 0; each
        // pointer registered by FUN_103f44a0 [thunk 0x10301217]) and rewrites at every call: process globals
        // [0x109332a4] / [0x109332a0] / [0x1093329c] in the original, statics here. Their names are the unique names
        // StaticConstructObject gives NAME_None (nothing reads them).
        static readonly UEMaterialNode[] ProjectorMaterials = { NewProjectorMaterial(), NewProjectorMaterial(), NewProjectorMaterial() };
        // A new level (UE2MaterialBinder.LevelGone): what GetMaterial wrote for the last projector, written again by the next call.
        internal static void LevelGone() { foreach (var n in ProjectorMaterials) UE2MaterialBinder.Forget(n, "Gradient", "Projected", "BaseMaterial"); }
        static UEMaterialNode NewProjectorMaterial() => new() { Id = "ProjectorMaterial", Classes = new[] { "ProjectorMaterial", "RenderedMaterial", "Material" } };
        static readonly string[] MatrixKeys = BuildMatrixKeys();
        static readonly string[] MatrixNodeKeys = Array.ConvertAll(MatrixKeys, k => "Matrix." + k), GradientNodeKeys = Array.ConvertAll(MatrixKeys, k => "GradientMatrix." + k);
        static string[] BuildMatrixKeys()
        {
            var k = new string[16];
            for (int i = 0; i < 16; i++) k[i] = $"{"XYZW"[i / 4]}Plane.{"XYZW"[i % 4]}";
            return k;
        }

        // NOT ORIGINAL, render only (D-93 "HP3 display interpolation"): a projector that follows an actor (a ShadowProjector with a
        // ShadowActor) and its own Location at this tick (read, never written); null: none. Its script puts it at the actor's root
        // bone (RootMotion) or Location, so the actor's own transform does not say how it moved: an animation moves the bone alone.
        // null too for a rendered shadow bitmap: the actor drawn into it is placed between the ticks itself (UE2RenderCommand
        // .InterpShadow), so the bitmap's view and the projector stay the tick's.
        public UE2InterpFollow InterpOwner => _follow ??= Projector?.Actor?.Obj is { } o && o.GetProp("ShadowActor") is UEObject && !ShadowBitmap(Material)
            && o.GetV("Location") is var at ? new UE2InterpFollow(o, new UEVector(at.x, at.y, at.z)) : null;
        UE2InterpFollow _follow;
        static bool ShadowBitmap(object m) => m is UEObject b && b.GetProp("ShadowActor") is UEObject
            && !b.GetZ("Invalid") && !b.GetZ("bBlobShadow");

        // Original: not exported: FUN_10492c10 [HP3 0x10492c10] (FProjectorRenderInfo::GetMaterial, its appUnwindf name;
        //   thunk 0x10307b17; thiscall (this info, FLevelSceneNode* (unread), UMaterial* base))
        // m0 -> m1 -> m2 by FallbackMaterial (+0x2c). bTwoSided: the base's Shader TwoSided (+0x60 bit 0), else its FinalBlend
        // TwoSided (+0x44 bit 3), else 0. Each of the three: Gradient (+0x3c) = GradientTexture, Projected (+0x40) = Material,
        // BaseMaterial (+0x44) = base, the blending ops (+0x48 / +0x49), Matrix (+0x4c), GradientMatrix (+0x8c), UseFallback
        // (+0x34 bit 0) cleared, +0xcc bits 0..4 = the info's Flags bits 0..4, bStaticProjector (0x20) cleared, bTwoSided (0x40).
        // Then m1 and m2 lose bGradient (4); m2 gets bProjectOnBackfaces (0x10). Returns m0. resolve: an object -> its node.
        public UEMaterialNode GetMaterial(UEMaterialNode baseMaterial, Func<object, UEMaterialNode> resolve) => GetMaterial(baseMaterial, resolve, null);
        // the render list's binder (null: a node is its own object) as the resolver, with no delegate made per call
        public UEMaterialNode GetMaterial(UEMaterialNode baseMaterial, UE2MaterialBinder binder) => GetMaterial(baseMaterial, null, binder);
        UEMaterialNode GetMaterial(UEMaterialNode baseMaterial, Func<object, UEMaterialNode> resolve, UE2MaterialBinder binder)
        {
            UEMaterialNode Res(object o) => resolve is not null ? resolve(o) : binder is not null ? binder.Node(o) : o as UEMaterialNode;
            var m = ProjectorMaterials;
            m[0].R["FallbackMaterial"] = m[1];
            m[1].R["FallbackMaterial"] = m[2];
            bool twoSided = baseMaterial != null && (baseMaterial.IsA("Shader") ? baseMaterial.B("TwoSided") : baseMaterial.IsA("FinalBlend") && baseMaterial.B("TwoSided"));
            UEMaterialNode gradient = GradientTexture is null ? null : Res(GradientTexture), projected = Material is null ? null : Res(Material);
            foreach (var n in m)
            {
                Set(n, "Gradient", gradient); Set(n, "Projected", projected); Set(n, "BaseMaterial", baseMaterial);
                n.V["BaseMaterialBlending"] = MaterialBlendingOp; n.V["FrameBufferBlending"] = FrameBufferBlendingOp;
                for (int i = 0; i < 16; i++) { n.SetF(MatrixNodeKeys[i], Matrix[i]); n.SetF(GradientNodeKeys[i], GradientMatrix[i]); }
                n.V["UseFallback"] = 0;
                n.V["bProjected"] = (uint)Flags & 1; n.V["bProjectOnUnlit"] = (uint)Flags >> 1 & 1; n.V["bGradient"] = (uint)Flags >> 2 & 1;
                n.V["bProjectOnAlpha"] = (uint)Flags >> 3 & 1; n.V["bProjectOnBackfaces"] = (uint)Flags >> 4 & 1;
                n.V["bStaticProjector"] = 0; n.V["bTwoSided"] = twoSided ? 1u : 0;
            }
            m[1].V["bGradient"] = 0;
            m[2].V["bGradient"] = 0; m[2].V["bProjectOnBackfaces"] = 1;
            return m[0];
            static void Set(UEMaterialNode n, string k, UEMaterialNode v) { if (v is null) n.R.Remove(k); else n.R[k] = v; }
        }
    }

    // UProjectorPrimitive (AProjector::GetPrimitive [HP3 0x10491e00]: one static object): the projector's frustum as a
    // collision primitive, read from the owner's members. A colliding projector is in the hash like any actor: LoadMap's
    // SetActorCollision [HP3 0x10420696] runs before every PreBeginPlay, so a placed projector goes in with its transient
    // Box still zero (octree box +-4.2 around the origin) and stays there unless a hash re-add (SetCollision, a move)
    // comes after its first Attach; AProjector::Attach / CalcMatrix never touch the hash (stage21_projhash.md).
    public sealed class UE2ProjectorPrimitive : UEOctreePrimitive, IUEHp3UseCylinderCollision
    {
        readonly UE2Projector _p;
        public UE2ProjectorPrimitive(UE2Projector p) { _p = p; }

        // Original: Engine.dll ?GetEncroachExtent@UProjectorPrimitive@@UAE?AVFVector@@PAVAActor@@@Z [HP3 0x10339100]
        public override Vector3 GetEncroachExtent(UEOctreeActor owner) => BoxEncroachExtent(owner);
        // Original: Engine.dll ?GetEncroachCenter@UProjectorPrimitive@@UAE?AVFVector@@PAVAActor@@@Z [HP3 0x10339140]
        public override Vector3 GetEncroachCenter(UEOctreeActor owner) => BoxEncroachCenter(owner);
        // Original: Engine.dll ?UseCylinderCollision@UProjectorPrimitive@@UAEHPBVAActor@@@Z [HP3 0x1048e240]: xor eax, eax
        public bool UseCylinderCollision(UEOctreeActor owner) => false;

        // Original: Engine.dll ?GetCollisionBoundingBox@UProjectorPrimitive@@UBE?AVFBox@@PBVAActor@@@Z [HP3 0x1048e260]: Box (+0x4d4)
        public override UEOctreeBox GetCollisionBoundingBox(UEOctreeActor owner)
            => _p.Box.IsValid != 0 ? new UEOctreeBox(_p.Box.Min, _p.Box.Max) : default;

        // Original: Engine.dll ?PointCheck@UProjectorPrimitive@@UAEHAAUFCheckResult@@PAVAActor@@VFVector@@2K@Z [HP3 0x10490cc0]
        // No hit (true here: false) when, for one of the six frustum planes (+0x414), the point's distance
        // ((L.y P.y + L.z P.z) + L.x P.x - P.w) is below -((|E.z P.z| + |E.y P.y|) + |E.x P.x|) (each product stored, fcompp;
        // test ah, 0x41; je), or when the point is outside Box grown by the extent (Max + E, Min - E stored; six axis planes
        // inward, distance ((L.y Y + L.x X) + L.z Z) - W below 0: test ah, 5; jnp). Else the hit: Actor = the projector,
        // Normal = Rotation.Vector(), Location = the point.
        public override bool PointCheck(UEOctreeCheckResult r, UEOctreeActor owner, Vector3 l, Vector3 e, uint extraNodeFlags)
        {
            foreach (FPlane P in _p.FrustumPlanes)
            {
                float ax = Math.Abs((float)((double)e.x * P.X)), ay = Math.Abs((float)((double)e.y * P.Y)), az = Math.Abs((float)((double)e.z * P.Z));
                double dist = (((double)l.y * P.Y + (double)l.z * P.Z) + (double)l.x * P.X) - P.W;
                double push = ((double)az + ay) + ax;
                if (dist < -push) return false;
            }
            FBox b = _p.Box;
            var mx = new Vector3((float)((double)e.x + b.Max.x), (float)((double)e.y + b.Max.y), (float)((double)e.z + b.Max.z));
            var mn = new Vector3((float)((double)b.Min.x - e.x), (float)((double)b.Min.y - e.y), (float)((double)b.Min.z - e.z));
            Span<(float X, float Y, float Z, float W)> pl = stackalloc (float, float, float, float)[6]
            {
                (0f, 0f, 1f, mn.z), (0f, 0f, -1f, -mx.z), (1f, 0f, 0f, mn.x), (-1f, 0f, 0f, -mx.x), (0f, 1f, 0f, mn.y), (0f, -1f, 0f, -mx.y),
            };
            foreach (var q in pl)
                if ((((double)l.y * q.Y + (double)l.x * q.X) + (double)l.z * q.Z) - q.W < 0.0) return false;
            r.Actor = owner;
            r.Normal = UE2Math.Div(UE2Math.Unit, owner.Rotation).X;   // Core ?Vector@FRotator@@QAE?AVFVector@@XZ [0x109657fc]
            r.Location = l;
            return true;
        }

        static X53 X(float v) => X53.From(v);
        static float F(X53 v) => v.ToFloat();

        // Original: Engine.dll ?LineCheck@UProjectorPrimitive@@UAEHAAUFCheckResult@@PAVAActor@@VFVector@@22KK@Z [HP3 0x10491160] (thunk 0x1030863e)
        // A slab clip of the segment against 12 planes: the six frustum planes (+0x414) each pushed out by the extent
        // (push = (|F(Ez Pz)| + |F(Ey Py)|) + |F(Ex Px)| in the register; W = P . (V - P push), V a frustum corner (+0x474),
        // z's product in the register, x / y stored; the sum order per plane as compiled), then Box (+0x4d4) grown by the
        // extent as six axis planes. D = End - Start (stored), Len = D.Size(), Dn = D.SafeNormal(); per plane flipped
        // (Core FPlane::Flip): denom = F((Dn.z Z + Dn.y Y) + Dn.x X), dist = ((Y S.y + Z S.z) + S.x X) - W in the register;
        // denom == 0: dist > 0 -> no hit; else t = -(dist / denom): denom < 0 (entering) t > tExit -> no hit, t > tEnter ->
        // tEnter = t, the plane kept; else (leaving, or NaN) t < 0 -> no hit, t < tExit -> tExit = t. tEnter (from -FLT_MAX)
        // < 0 or NaN: the hit at Start, Normal -Dn, Time 0 (the tExit test there [0x10491abc] sets flags no branch reads);
        // else Time = tEnter / Len, Location = Start + D Time (x's product in the register), Normal = the plane's normal times
        // -1 [0x10667370]. Primitive (+0x20) 0. No owner: no hit.
        public override bool LineCheck(UEOctreeCheckResult r, UEOctreeActor owner, Vector3 end, Vector3 start, Vector3 extent, uint extraNodeFlags, uint traceFlags)
        {
            if (owner == null) return false;
            // IsA(AProjector) [0x10491196]: any other owner reads +0x4d4 of NULL
            if (!owner.IsProjectorClass) throw new InvalidOperationException("UProjectorPrimitive::LineCheck: the owner is not an AProjector");
            FBox b = _p.Box;
            var mx = new Vector3(F(X(extent.x) + X(b.Max.x)), F(X(extent.y) + X(b.Max.y)), F(X(extent.z) + X(b.Max.z)));
            var mn = new Vector3(F(X(b.Min.x) - X(extent.x)), F(X(b.Min.y) - X(extent.y)), F(X(b.Min.z) - X(extent.z)));
            Span<FPlane> pl = stackalloc FPlane[12];
            // the corner of each frustum plane and its sum order: 0 (z + y) + x, 1 (x + z) + y, 2 (y + z) + x
            ReadOnlySpan<int> corner = stackalloc int[] { 0, 0, 1, 2, 3, 4 };
            ReadOnlySpan<int> order = stackalloc int[] { 0, 1, 1, 2, 0, 0 };
            for (int i = 0; i < 6; i++)
            {
                FPlane P = _p.FrustumPlanes[i];
                UEVector V = _p.FrustumVertices[corner[i]];
                X53 push = (X(Math.Abs(F(X(extent.z) * X(P.Z)))) + X(Math.Abs(F(X(extent.y) * X(P.Y))))) + X(Math.Abs(F(X(extent.x) * X(P.X))));
                X53 zd = X(V.z) - X(P.Z) * push, yd = X(V.y) - X(F(X(P.Y) * push)), xd = X(V.x) - X(F(X(P.X) * push));
                X53 px = X(P.X) * xd, py = X(P.Y) * yd, pz = X(P.Z) * zd;
                X53 w = order[i] switch { 0 => (pz + py) + px, 1 => (px + pz) + py, _ => (py + pz) + px };
                pl[i] = new FPlane { X = P.X, Y = P.Y, Z = P.Z, W = F(w) };
            }
            pl[6] = new FPlane { X = 0f, Y = 0f, Z = 1f, W = mn.z };
            pl[7] = new FPlane { X = 0f, Y = 0f, Z = -1f, W = -mx.z };
            pl[8] = new FPlane { X = 1f, Y = 0f, Z = 0f, W = mn.x };
            pl[9] = new FPlane { X = -1f, Y = 0f, Z = 0f, W = -mx.x };
            pl[10] = new FPlane { X = 0f, Y = 1f, Z = 0f, W = mn.y };
            pl[11] = new FPlane { X = 0f, Y = -1f, Z = 0f, W = -mx.y };
            var d = new Vector3(F(X(end.x) - X(start.x)), F(X(end.y) - X(start.y)), F(X(end.z) - X(start.z)));
            Vector3 dn = UEOctreeCylinderPrimitive.SafeNormal(d);
            float len = X53.From(UE2Math.Size(d)).ToFloat();
            float tEnter = -float.MaxValue, tExit = len;
            int best = -1;
            X53 zero = X(0f);
            for (int i = 0; i < 12; i++)
            {
                float fx = -pl[i].X, fy = -pl[i].Y, fz = -pl[i].Z, fw = -pl[i].W;   // Core ?Flip@FPlane@@QBE?AV1@XZ
                X53 denomR = (X(dn.z) * X(fz) + X(dn.y) * X(fy)) + X(dn.x) * X(fx);
                float denom = F(denomR);
                X53 dist = ((X(fy) * X(start.y) + X(fz) * X(start.z)) + X(start.x) * X(fx)) - X(fw);
                if ((X53.Fcom(X(denom), zero) & 0x44) == X53.C3)
                {
                    if ((X53.Fcom(dist, zero) & 0x41) == 0) return false;
                    continue;
                }
                X53 t = -X53.Div53(dist, X(denom));
                if ((X53.Fcom(X(denom), zero) & 5) == X53.C0)
                {
                    if ((X53.Fcom(t, X(tExit)) & 0x41) == 0) return false;
                    if ((X53.Fcom(t, X(tEnter)) & 0x41) == 0) { best = i; tEnter = F(t); }
                }
                else
                {
                    if ((X53.Fcom(t, zero) & 5) == X53.C0) return false;
                    if ((X53.Fcom(t, X(tExit)) & 5) == X53.C0) tExit = F(t);
                }
            }
            r.Actor = owner;
            r.Primitive = null;
            if ((X53.Fcom(X(tEnter), zero) & X53.C0) != 0)
            {
                r.Location = start;
                r.Normal = new Vector3(-dn.x, -dn.y, -dn.z);
                r.Time = 0f;
                return true;
            }
            if (best == -1) throw new InvalidOperationException("fnorm_num != INDEX_NONE (UnProjector.cpp 0xfc)");
            X53 time = X53.Div53(X(tEnter), X(len));
            r.Time = F(time);
            float yf = F(X(d.y) * time), zf = F(X(d.z) * time);
            r.Location = new Vector3(F(X(d.x) * time + X(start.x)), F(X(yf) + X(start.y)), F(X(zf) + X(start.z)));
            r.Normal = new Vector3(-pl[best].X, -pl[best].Y, -pl[best].Z);
            return true;
        }
    }

    // RenderLevel's projector collection and FLevelSceneNode::FilterProjector.
    public static class UE2FrameProjectors
    {
        // Original: Engine.dll not exported: FUN_104be510 [HP3 0x104be510] (RenderLevel), its projector part 0x104be8d1..0x104bea04
        // Over the level's list (XLevel +0x1138) from index 0: an info whose Render(Level.TimeSeconds) [FUN_10416580] says
        // expired is replaced by the last entry and the last removed (the index steps back); a live one must have a Projector
        // (appFailAssert at line 0x651 otherwise) and is taken when the scene node's FilterProjector (vtable +0x30) passes it;
        // the collection stops at 256 (0x100).
        // Original: Engine.dll ?Draw@UGameEngine@@UAEXPAVUViewport@@HPAEPAH@Z [HP3 0x10417450], its loop 0x10417efb..0x10417f7c:
        // the same swap-with-last removal of expired infos over XLevel +0x1138, nothing taken.
        public static void Expire(List<UE2ProjectorRenderInfo> level, double time, bool engineRenders)
        {
            for (int i = 0; i < level.Count; i++)
                if (!level[i].Render(time, engineRenders)) { level[i] = level[^1]; level.RemoveAt(level.Count - 1); i--; }
        }

        public static List<UE2ProjectorRenderInfo> Collect(List<UE2ProjectorRenderInfo> level, double time, bool engineRenders, Func<UE2Projector, bool> filter)
        {
            var taken = new List<UE2ProjectorRenderInfo>();
            for (int i = 0; i < level.Count; i++)
            {
                var ri = level[i];
                if (!ri.Render(time, engineRenders))
                {
                    level[i] = level[^1];
                    level.RemoveAt(level.Count - 1);
                    i--;
                    continue;
                }
                if (ri.Projector == null) throw new InvalidOperationException("RenderLevel: a live level projector info without a Projector (the original fails an assertion, line 0x651)");
                if (!filter(ri.Projector)) continue;
                taken.Add(ri);
                if (taken.Count == 0x100) break;
            }
            return taken;
        }

        // Original: Engine.dll ?FilterProjector@FLevelSceneNode@@UAEHPAVAProjector@@@Z [HP3 0x10497d80] (thunk 0x10307fa4)
        // 1 for a null projector; 0 in a wire view; the projector's Owner chain (+0x48) reaching the node's view actor
        // (+0x1c4): bOwnerNoSee (+0x2c0 0x4000) without the viewport actor's bBehindView (+0x578 0x20) -> 0, else the detail
        // tests; not reaching it: bOnlyOwnerSee (+0x70 0x10000) -> 0, else the detail tests: bHighDetail (0x20000) with
        // Level.DetailMode (+0x524) 0 -> 0; bSuperHighDetail (0x40000) with DetailMode not 2 -> 0; else 1.
        public static bool Filter(bool wire, bool ownedByViewActor, bool bOwnerNoSee, bool viewActorBehindView, bool bOnlyOwnerSee,
                                  bool bHighDetail, bool bSuperHighDetail, byte detailMode)
        {
            if (wire) return false;
            if (ownedByViewActor) { if (bOwnerNoSee && !viewActorBehindView) return false; }
            else if (bOnlyOwnerSee) return false;
            if (bHighDetail && detailMode == 0) return false;
            if (bSuperHighDetail && detailMode != 2) return false;
            return true;
        }
    }

    public static class UE2ParticleProjectors
    {
        // Original: Engine.dll ?CheckForProjectors@AEmitter@@UAEHXZ [HP3 0x10469d90] (thunk 0x10308f53; AEmitter vtable +0x1a0,
        // called by AEmitter::Render 0x104699d0 when UseParticleProjectors)
        // No collision hash (XLevel +0xf0): NumProjectors = 0. Else the hash's ActorPointCheck (vtable +0x14) at Location with
        // the BoundingBox's extent, flags 0x4000 (TRACE_Projectors), 0, 0; every result actor that is an AProjector with
        // bProjectParticles (+0x408 bit 3) and ProjectTag None or the emitter's Tag gets UpdateParticleMaterial(ParticleMaterial,
        // n), n counting from 0; NumProjectors (+0x68) = min(n, 4), returned. pointCheck answers, in the hash's order, the
        // result actors as projectors (null: not an AProjector).
        public static int CheckForProjectors(UE2Emitter e, Func<UEVector, UEVector, uint, IEnumerable<UE2Projector>> pointCheck)
        {
            int n = 0;
            if (pointCheck != null)
                foreach (UE2Projector p in pointCheck(e.Location, UE2Math.GetExtent(e.BoundingBox), 0x4000))
                {
                    if (p == null || (p.Flags408 & 8) == 0) continue;
                    if (!p.ProjectTag.Equals("None", StringComparison.OrdinalIgnoreCase) && !e.Tag.Equals(p.ProjectTag, StringComparison.OrdinalIgnoreCase)) continue;
                    UpdateParticleMaterial(p, e.ParticleMaterial, n);
                    n++;
                }
            return e.ParticleMaterial.NumProjectors = n < 4 ? n : 4;
        }

        // Original: Engine.dll ?UpdateParticleMaterial@AProjector@@UAEXPAVUParticleMaterial@@H@Z [HP3 0x10491f20] (thunk 0x1030a961)
        // Entry index of Projectors (+0x6c + 0x4c index): ProjTexture if it IsA UBitmapMaterial, Matrix (+0x538) copied,
        // FOV (+0x400) != 0, FrameBufferBlendingOp (+0x3f9). The original writes past the eight entries for index 8 and above
        // (the next members of the object): refused loudly.
        public static void UpdateParticleMaterial(UE2Projector p, UE2ParticleMaterial pm, int index)
        {
            if (index >= pm.Projectors.Length) throw new NotSupportedException($"AProjector::UpdateParticleMaterial: entry {index} is past ParticleMaterial's eight (the original overwrites the object)");
            object bitmap = p.ProjTexture switch
            {
                null => null,
                UEMaterialNode m => m.IsA("BitmapMaterial") ? m : null,
                UEObject o => UEInterpreter.ClassIsA(o.Class, "BitmapMaterial") ? o : null,   // a live projector's (UEHp3Projectors)
                _ => throw new NotSupportedException($"AProjector::UpdateParticleMaterial: ProjTexture {p.ProjTexture.GetType().Name} has no class chain"),
            };
            pm.Projectors[index] = new UE2ParticleProjectorInfo
            {
                BitmapMaterial = bitmap,
                Matrix = (float[])p.Matrix.Clone(),
                Projected = p.FOV != 0 ? 1 : 0,
                BlendMode = p.FrameBufferBlendingOp,
            };
        }
    }
}
