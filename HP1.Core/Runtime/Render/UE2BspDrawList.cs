// HP3 stage 4 (D-93), track BSP: FBspDrawList, the per-section list of BSP nodes RenderLevel's walk collects, and its
// drawing into the frame contract (UE2RenderList). Ported from the HP3 Engine.dll disassembly (decompile read alongside:
// it drops the lightmap selection 0x104a2863..0x104a28a3). Judge: tools/hp3/bsp_judge.py drawlist (the real walk's lists
// under unicorn, FBspDrawList::Render's calls vs the port's).
// AddNode's projector part fills the FProjectorRenderBatch list (UE2ProjectorBatch.cs).
// Not ported here (each stops loudly or is listed in the stage notes (stage4_bsp.md)): the editor paths (hit
// testing, wireframe, RendMaps 2/3/4), the ShowFlags 0x20000 debug overlay of PF 0x2000000 surfaces.
using System;
using System.Collections.Generic;
using HP1.Core;

namespace HP1.UEScript.Render
{
    // What FBspDrawList::Render reads of the scene node and its viewport.
    public struct UE2BspView
    {
        public int RendMap;              // Viewport->Actor +0x5d0
        public uint ShowFlags;           // Viewport->Actor +0x5c4
        public bool ActorFlag5C8;        // Viewport->Actor +0x5c8 (RendMap 16's lightmap condition)
        public bool HitTesting;          // Viewport +0x160
        public bool DeviceFlag54;        // Viewport +0x74 (the render device) +0x54: the static lightmap texture may be used
    }

    // EnableLighting's lightmap: FLightMapTexture Index of the model, Static = its FStaticLightMapTexture (+0x14) rather
    // than the FLightMapTexture itself; Revision = its +0x68 (GetRevision: the device re-uploads when it changes). One
    // object per (texture, static, revision): the frontend's device caches by identity, as D3DDrv's by cache id + revision.
    public sealed record UE2BspLightmap(UE2Model Model, int Index, bool Static, int Revision)
    {
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<UE2Model, Dictionary<(int, bool, int), UE2BspLightmap>> Interned = new();
        public static UE2BspLightmap Of(UE2Model model, int index, bool stat, int revision)
        {
            var d = Interned.GetOrCreateValue(model);
            if (!d.TryGetValue((index, stat, revision), out var l)) d[(index, stat, revision)] = l = new UE2BspLightmap(model, index, stat, revision);
            return l;
        }
    }

    public sealed class UE2BspDrawList
    {
        public readonly UE2Model Model;
        public readonly int Section;                    // +0x04
        // (a list of the running tick: the frame's commands keep this draw list as their index buffer's owner, never its nodes)
        public readonly List<int> Nodes = UE2TickScratch.List<int>();   // +0x08 count, +0x10 data
        public int NumTriangles;                        // +0x0c
        public readonly UE2VertexStream Stream;         // the section's FBspVertexStream (SetVertexStreams' one stream)
        public readonly List<UE2BspLightDrawList> Lights = new();   // +0x14, head first

        public UE2BspDrawList(UE2Model model, int section, UE2VertexStream stream) { Model = model; Section = section; Stream = stream; }

        // The section's vertex stream as SetVertexStreams hands it over: FBspVertex in memory order Position, Normal, U, V,
        // U2, V2 (0x28 bytes).
        // One stream per section, made once: its vertices and VertexStreamRevision are loaded with the level and never
        // written after (a new array every frame also made the device upload it again: UE2GpuDevice keys on the array).
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<FBspSection, UE2VertexStream> _sectionStreams = new();
        public static UE2VertexStream SectionStream(UE2Model model, int section)
            => _sectionStreams.GetValue(model.Sections[section], _ => MakeSectionStream(model, section));
        static UE2VertexStream MakeSectionStream(UE2Model model, int section)
        {
            FBspVertex[] v = model.Sections[section].Vertices;
            var d = new float[v.Length * 10];
            for (int i = 0; i < v.Length; i++)
            {
                int o = i * 10;
                d[o] = v[i].Position.x; d[o + 1] = v[i].Position.y; d[o + 2] = v[i].Position.z;
                d[o + 3] = v[i].Normal.x; d[o + 4] = v[i].Normal.y; d[o + 5] = v[i].Normal.z;
                d[o + 6] = v[i].U; d[o + 7] = v[i].V; d[o + 8] = v[i].U2; d[o + 9] = v[i].V2;
            }
            FBspSection s = model.Sections[section];
            return new UE2VertexStream
            {
                Owner = s,
                Kind = "BspVertexStream",
                Stride = 0x28,
                Data = d,
                Components = BspComponents,
                CacheId = s,
                Revision = s.VertexStreamRevision,
                CacheSize = v.Length * 0x28,
                Upload = d,
            };
        }
        // Original: Engine.dll ?GetComponents@FBspVertexStream@@UAEHPAUFVertexComponent@@@Z [HP3 thunk 0x103083dc, body 0x1031f5f0]:
        // (1,0)(1,1)(2,4)(2,5). GetCacheId [0x1031f640] is the stream's own id (+0x14, made once by the constructor
        // 0x1036c6e0: the section is the key here), GetRevision [0x1031f660] its +0x1c (serialized with the section,
        // 0x1036c77a), GetSize [0x1031f5b0] vertices * 0x28.
        static readonly UE2VertexComponent[] BspComponents = { new(1, 0), new(1, 1), new(2, 4), new(2, 5) };

        // Original: Engine.dll not exported: FUN_104a3280 [HP3 0x104a3280] (FBspDrawList::AddNode; called by the walk's
        // FUN_104bce50 through thunk 0x1030f6c3): a node whose first section vertex (+0x64) is not -1 joins the list and
        // adds NumVertices - 2 triangles (a node of fewer than three vertices subtracts: the original's arithmetic). Its
        // Lights [0x104a330a..0x104a34b4] (a section without PF 0x400000 and with a lightmap +0x2c): a light with its
        // +0x34 set reaches the node when directional (LightEffect 0x13) and -Direction . Normal > 0, or < 0 on a two-sided
        // (PF 0x100) surface; otherwise when (Radius + sphere W)^2 is not below |Position - sphere centre|^2. The light's
        // FBspLightDrawList (found by light, else a new one at the head) takes the node like the list does. Then the
        // projector part (AddProjectors).
        public void AddNode(int iNode, IReadOnlyList<UE2WalkLight> lights = null, IReadOnlyList<UE2WalkProjector> projectors = null, UE2ProjectorBatches batches = null)
        {
            ref FBspNode n = ref Model.Nodes[iNode];
            if (n.Int64 != -1) { Nodes.Add(iNode); NumTriangles += n.NumVertices - 2; }
            FBspSection s = Model.Sections[Section];
            if ((s.Dword28 & 0x400000) == 0 && s.Int2C != -1 && lights != null)
                for (int li = 0; li < lights.Count; li++)
                {
                    UE2WalkLight l = lights[li];
                    if (!l.Field34) continue;
                    if (l.Effect == 0x13)
                    {
                        X53 d = R(R(R(-X(l.Direction.x) * X(n.Plane.X)) + R(-X(l.Direction.y) * X(n.Plane.Y))) + R(-X(l.Direction.z) * X(n.Plane.Z)));
                        if ((X53.Fcom(d, X(0f)) & 0x41) != 0)
                        {
                            if ((X53.Fcom(d, X(0f)) & 0x45) != 1 || (Model.Surfs[n.iSurf].PolyFlags & 0x100) == 0) continue;
                        }
                    }
                    else
                    {
                        var diff = new UEVector(R(X(l.Position.x) - X(n.Sphere2C.X)).ToFloat(), R(X(l.Position.y) - X(n.Sphere2C.Y)).ToFloat(), R(X(l.Position.z) - X(n.Sphere2C.Z)).ToFloat());
                        float r = R(X(l.Radius) + X(n.Sphere2C.W)).ToFloat();
                        if ((X53.Fcom(R(X(r) * X(r)), X53.From(UE2Math.SizeSquared(diff))) & 0x45) == 1) continue;
                    }
                    UE2BspLightDrawList ld = null;
                    foreach (UE2BspLightDrawList x in Lights) if (x.Light == l) { ld = x; break; }
                    if (ld == null) Lights.Insert(0, ld = new UE2BspLightDrawList { Light = l });
                    if (n.Int64 != -1) { ld.Nodes.Add(iNode); ld.NumTriangles += n.NumVertices - 2; }
                }
            if (batches != null) AddProjectors(iNode, s, projectors, batches);
        }

        // AddNode's projector part [0x104a34b9..0x104a3bf0], every node. (a) The node's static infos (+0x6c / +0x70, filled by
        // UModel::AttachProjector): one whose RenderInfo->Render(Level.TimeSeconds) [FUN_10416580] says expired is freed and
        // removed (TArray::Remove, the index steps back). (b) [0x104a3559] each left: skipped on an unlit section (PF
        // 0x400000) unless RenderInfo Flags 2; else a static item into the batch keyed by the RenderInfo's Material (+0x18),
        // its blending ops (+0x21, +0x20), the info's Material (+0x4) and TwoSided (+0x2c). (c) [0x104a3747] each walk
        // projector (args +0x14 / +0x18; the same unlit skip): an FPoly of the node's vertices (Points[Verts[iVertPool +
        // i].pVertex]), Normal the node's plane, cut by FPoly::Split(P, P * P.W, 1) [0x1040cfb0] for each of the RenderInfo's
        // six planes (+0xbc; an all-behind cut drops the projector); the base material: the section's (+0x24) when
        // MaterialBlendingOp is set, else as UModel::AttachProjector chooses it from the section's; a dynamic item (the
        // vertices reversed) into the batch keyed likewise. Without batches (the walk judges; a frame without the projector world,
        // listed in its NotPorted) none.
        UE2Poly _projPoly;
        List<UEVector> _projSpare;
        void AddProjectors(int iNode, FBspSection s, IReadOnlyList<UE2WalkProjector> projectors, UE2ProjectorBatches batches)
        {
            ref FBspNode n = ref Model.Nodes[iNode];
            bool unlit = (s.Dword28 & 0x400000) != 0;
            if (Model.NodeProjectors?[iNode] is { } list)
            {
                for (int i = 0; i < list.Count; i++)
                    if (!list[i].RenderInfo.Render(batches.Time, batches.EngineRenders)) { list.RemoveAt(i); i--; }
                foreach (var info in list)
                {
                    if (unlit && (info.RenderInfo.Flags & 2) == 0) continue;
                    batches.Add(info.RenderInfo, info.Material, info.Int2C, new UE2ProjectorBatch.StaticItem(info));
                }
            }
            if (projectors == null) return;
            for (int pi = 0; pi < projectors.Count; pi++)
            {
                UE2WalkProjector wp = projectors[pi];
                UE2ProjectorRenderInfo ri = batches.Infos[wp.Id];
                if (unlit && (ri.Flags & 2) == 0) continue;
                if (n.NumVertices > 16) throw new NotSupportedException($"FBspDrawList::AddNode: node {iNode} has {n.NumVertices} vertices (FPoly holds 16)");
                // the FPoly is scratch of this draw list (its vertices leave as the array below): one poly and a spare list
                var poly = _projPoly ??= new UE2Poly { V = UE2TickScratch.List<UEVector>() };
                _projSpare ??= UE2TickScratch.List<UEVector>();
                poly.Normal = new UEVector(n.Plane.X, n.Plane.Y, n.Plane.Z);
                poly.V.Clear();
                for (int k = 0; k < n.NumVertices; k++) poly.V.Add(Model.Points[Model.Verts[n.iVertPool + k].pVertex]);
                bool kept = true;
                foreach (FPlane P in ri.FrustumPlanes)
                {
                    var b = new UEVector(R(X(P.X) * X(P.W)).ToFloat(), R(X(P.Y) * X(P.W)).ToFloat(), R(X(P.Z) * X(P.W)).ToFloat());   // FPlane::operator*(W)
                    List<UEVector> before = poly.V;
                    bool front = UE2BspWalk.Split(poly, new UEVector(P.X, P.Y, P.Z), b, _projSpare);
                    if (!ReferenceEquals(poly.V, before)) _projSpare = before;
                    if (!front) { kept = false; break; }
                }
                if (!kept || poly.V.Count <= 0) continue;
                UEMaterialNode mat = null;
                int twoSided = 0;
                if (s.Material24 != 0)
                {
                    UEMaterialNode sm = batches.Resolve?.Invoke(new UE2ModelRef(Model, s.Material24))
                        ?? throw new NotSupportedException("FBspDrawList::AddNode: the section material's class is needed and there is no material binder");
                    mat = ri.MaterialBlendingOp != 0 ? sm : UE2ProjectorAttach.ProjectedBase(sm, out twoSided);
                }
                // (the item's vertices live until its batch is rendered and cleared, in this frame's build)
                UEVector[] verts = UE2TickScratch.Array<UEVector>(poly.V.Count);
                for (int k = 0; k < verts.Length; k++) verts[k] = poly.V[verts.Length - 1 - k];
                batches.Add(ri, mat, twoSided, new UE2ProjectorBatch.DynamicItem
                {
                    Material = mat,
                    RenderInfo = ri,
                    Vertices = verts,
                    Normal = poly.Normal,
                    NumVertices = verts.Length,
                    NumIndices = 3 * verts.Length - 6,
                });
            }
        }

        static X53 X(float v) => X53.From(v);
        static X53 R(X53 v) => X53.Round53(v);

        // Original: Engine.dll not exported: FUN_104a0a70 [HP3 0x104a0a70] (the BSP index buffer's GetContents, vtable
        // 0x1067631c +0xc; GetSize +8 = NumTriangles * 6 [0x104a0a30]): per node of n vertices from first, the fan
        // (first, first + k, first + k - 1) for k = 2..n-1; a node with n != 0 also moves the buffer's min (+0x10, from
        // 0x7fff) and max (+0x12, from 0) index to first and first + n - 1, as 16-bit unsigned values.
        public (ushort[] Indices, ushort Min, ushort Max) IndexContents()
        {
            ushort[] idx = UE2FrameRecycle.FrameUShorts(Math.Max(NumTriangles, 0) * 3);   // carried by the frame's index buffer
            int o = 0;
            ushort min = 0x7fff, max = 0;
            foreach (int iNode in Nodes)
            {
                ref FBspNode n = ref Model.Nodes[iNode];
                if (n.NumVertices == 0) continue;
                ushort first = (ushort)n.Int64;
                for (int k = 2; k < n.NumVertices; k++)
                {
                    idx[o++] = first; idx[o++] = (ushort)(first + k); idx[o++] = (ushort)(first + k - 1);
                }
                if (first <= min) min = first;
                ushort last = (ushort)(n.NumVertices + first - 1);
                if (last >= max) max = last;
            }
            return (idx, min, max);
        }

        // Original: Engine.dll not exported: IsWire [HP3 0x103f1a90] (?IsWire@UViewport@@QAEHXZ, thunk 0x1030852b), with
        // the viewport's actor present: the model has no nodes or RendMap is 13/14/15/1, and RendMap is none of
        // 0x10, 0x12..0x15, 0x1a, 0x1e, 0x1f.
        public static bool IsWire(UE2Model levelModel, int rendMap)
            => (levelModel.Nodes.Length == 0 || rendMap is 13 or 14 or 15 or 1)
               && rendMap is not (0x12 or 0x14 or 0x13 or 0x1a or 0x1f or 0x15 or 0x1e or 0x10);

        // Original: Engine.dll not exported: FUN_104a27a0 [HP3 0x104a27a0] (FBspDrawList::Render, the unwind text
        // "FBspDrawList::Render"; called by RenderLevel 0x104be510): PushState; SetTransform(LocalToWorld, Identity);
        // EnableLighting(0, 0, 1, lightmap, RendMap == 7, sphere 0); SetMaterial(section +0x24); SetVertexStreams(0, the
        // section's stream); SetDynamicIndexBuffer(the list's index buffer, 0); SetCullMode(2) when the section's PolyFlags
        // have 0x4000100; one DrawPrimitive(0, the buffer's start, NumTriangles, min, max); PopState. Nothing when the list
        // has no triangles.
        public void Render(UE2RenderList ri, in UE2BspView view, UE2Model levelModel)
        {
            if (NumTriangles <= 0) return;
            FBspSection s = Model.Sections[Section];
            if (view.HitTesting) throw new NotSupportedException("UE2BspDrawList.Render: hit testing (Viewport +0x160) is an editor path, not ported");
            ri.PushState();
            ri.SetTransform(0, Identity);
            // 0x104a2831..0x104a28a3: the lightmap under the lit RendMaps, an unlit section (PF 0x400000) and a section
            // without one (+0x2c == -1 or past the model's LightMapTextures) draw none.
            UE2BspLightmap lightmap = null;
            if ((view.RendMap is 5 or 7 or 8 or 0x1e || (view.RendMap == 0x10 && view.ActorFlag5C8))
                && (s.Dword28 & 0x400000) == 0 && s.Int2C != -1 && s.Int2C < Model.LightMapTextures.Length)
            {
                FLightMapTexture t = Model.LightMapTextures[s.Int2C];
                lightmap = UE2BspLightmap.Of(Model, s.Int2C, view.DeviceFlag54 && t.StaticTexture.Int48 == t.Int68, t.Int68);
            }
            if (IsWire(levelModel, view.RendMap)) throw new NotSupportedException("UE2BspDrawList.Render: the wireframe material path (0x104a28ae) is an editor path, not ported");
            if (view.RendMap is 2 or 3 or 4) throw new NotSupportedException($"UE2BspDrawList.Render: RendMap {view.RendMap} (editor zone/poly colours, 0x104a29aa) is not ported");
            ri.EnableLighting(false, false, true, lightmap, view.RendMap == 7, new FSphere4(0, 0, 0, 0));
            ri.SetMaterial(s.Material24 == 0 ? null : new UE2ModelRef(Model, s.Material24));
            ri.SetVertexStreams(0, new[] { Stream });
            var (idx, min, max) = IndexContents();
            ri.SetDynamicIndexBuffer(new UE2IndexBuffer { Owner = this, Kind = "BspIndexBuffer", Indices = idx }, 0);
            if ((s.Dword28 & 0x4000100) != 0) ri.SetCullMode(2);
            ri.DrawPrimitive(0, UE2RenderList.DynamicIndexBase, NumTriangles, min, max);
            // 0x104a2ad5: the lit RendMaps draw each light's list (head first) through FBspLightDrawList::Render, except a
            // section with PF 0x400000
            if ((view.RendMap is 5 or 7 or 8 or 0x1e || (view.RendMap == 0x10 && view.ActorFlag5C8)) && (s.Dword28 & 0x400000) == 0)
                foreach (UE2BspLightDrawList ld in Lights) UE2BspLightPass.Render(ri, Model, Section, ld, view.RendMap);
            if ((s.Dword28 & 0x2000000) != 0 && (view.ShowFlags & 0x20000) != 0)
                throw new NotSupportedException("UE2BspDrawList.Render: the ShowFlags 0x20000 overlay of PF 0x2000000 surfaces (0x104a2e3e) is not ported");
            ri.PopState();
        }

        static readonly float[] Identity = { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1 };
    }

    // FBspLightDrawList [ctor HP3 0x104a0410]: a light's nodes of one draw list.
    public sealed class UE2BspLightDrawList
    {
        public UE2WalkLight Light;                      // +0x14
        public readonly List<int> Nodes = UE2TickScratch.List<int>();   // +0x08 count, +0x10 data (a list of the running tick)
        public int NumTriangles;                        // +0x0c
    }

    // An object reference of the model's package (the raw compact index the model was read with): the caller resolves it.
    public sealed record UE2ModelRef(UE2Model Model, int Index);
}
