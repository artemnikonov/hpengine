// HP3 (UE2) static mesh batching, from the HP3 Engine.dll disassembly (decompile read alongside):
//  - the static mesh part of ULevel::BuildRenderData (which actors are batched, the batch key, the per-actor element list
//    AActor::StaticSectionBatches +0x60, the totals logged);
//  - FStaticMeshBatch (+ its FStaticMeshBatchVertexStream / FStaticMeshBatchIndexBuffer): AddElement, the vertex stream's
//    format and GetStreamData (world-space vertices, normals, diffuse from the actor's ambient or the StaticMeshInstance's
//    relit colours, UVs), the index buffer's GetContents;
//  - the static light pass a StaticMeshInstance gets in GetStreamData (not exported FUN_104b03a0) with
//    FDynamicLight::SampleIntensity and its attenuation helper;
//  - UMaterial::RequiresSorting / RequiredUVStreams (vtable +0x84 / +0x8c) of the material classes, over UEMaterialNode.
// Boundary (inputs this file does not compute; the caller supplies them, the judge reads them from the original):
//  FDynamicActor (AActor::GetActorRenderData: LocalToWorld +8, determinant +0x88, ambient colour +0xb8) and FDynamicLight
//  (AActor::GetLightRenderData: colour +8, position +0x18, direction +0x24, radius +0x30, +0x34 / +0x38).
// Judge: tools/hp3/staticmesh_judge.py (the real bodies under unicorn over shipped maps).
using System;
using System.Collections.Generic;
using HP1.Core;

namespace HP1.UEScript.Render
{
    // FDynamicActor fields the batch stream reads (AActor::GetActorRenderData [HP3 0x1033b720]).
    public sealed class UE2SmRenderData
    {
        public float[] LocalToWorld = new float[16];  // +0x08 (row-major FMatrix)
        public float[] WorldToLocal = new float[16];  // +0x48
        public UEVector BoundsCenter;                 // +0xa8 (the bounding sphere's centre; the sorted index buffer's distance)
        public float BoundsRadius;                    // +0xb4
        public float Determinant;                     // +0x88
        public uint AmbientColor;                     // +0xb8 (FColor dword: B, G, R, A)
    }

    // FDynamicLight fields SampleIntensity and the static light pass read (AActor::GetLightRenderData [HP3 0x1033b7e0]).
    public sealed class UE2SmLight
    {
        public byte LightEffect;                      // the light actor's LightEffect (+0x30)
        public byte LightCone;                        // the light actor's byte +0x40
        public float R, G, B;                         // +0x08, +0x0c, +0x10
        public UEVector Position, Direction;          // +0x18, +0x24
        public float Radius;                          // +0x30
        public int Int34, Int38;                      // +0x34, +0x38 (the static pass skips the light when either is set)
        // +0x40: 1.0 from the constructor and Update [HP3 0x104ae480 / 0x104adce0]; the dynamic actor light list builder
        // rewrites it per frame (a fade, write at 0x104bb0d1..); D3DDrv's SetLight scales the colour by it.
        public float Float40 = 1f;

        // The fields D3DDrv's SetLight [HP3 D3DDrv 0x1001b0e0] reads, as they are when SetLight is called (the list keeps
        // this copy: the original reads them at the call).
        public UE2SmLight Snapshot() => (UE2SmLight)MemberwiseClone();
    }

    public sealed class UE2SmMesh
    {
        public object Key;                            // the UStaticMesh object (for labels)
        public UE2StaticMesh Data;
        public UEMaterialNode[] Materials = Array.Empty<UEMaterialNode>();   // Materials[i].Material (+0x108, 0xc each)
        public bool UseVertexColor;                   // +0x148
        public bool HasCollision;                     // +0x138 collision model with +0x140 / +0x144 / +0x14c set (collision debug lines)
    }

    // The AActor fields batching reads (Actor's declaration layout).
    public sealed class UE2SmActor
    {
        public object Key;
        public byte LumosType;                        // +0x2c
        public bool bStatic, bHidden, bDisableSorting;// +0x70 bits 0x100, 0x200, 0x80000000
        public byte DrawType;                         // +0x42
        public UE2SmMesh StaticMesh;                  // +0x44
        public int NumProjectors;                     // +0x248 (Projectors.Num)
        public UEMaterialNode[] Skins = Array.Empty<UEMaterialNode>();   // +0x284
        public float ScaleGlow;                       // +0x2a8
        public bool bUnlit;                           // +0x2c0 bit 1
        public UE2StaticMeshInstance StaticMeshInstance;   // +0x260
        public UE2SmLight[] InstanceLights = Array.Empty<UE2SmLight>(); // per StaticMeshInstance.LightInfos: GetLightRenderData of its actor (null: none)
        public UE2SmRenderData RenderData;            // GetActorRenderData
        public readonly List<(int Batch, int Element)> StaticSectionBatches = new();   // +0x60
        // StaticMeshProjectors (+0x250, the projector natives' table) of the actor (FUN_104b1180) and of its GetProjectorBase
        // (FUN_104b0b50); the passes remove expired infos
        public IList<UE2StaticProjectorInfo> StaticMeshProjectors = Array.Empty<UE2StaticProjectorInfo>(), ProjectorBaseStaticMeshProjectors = Array.Empty<UE2StaticProjectorInfo>();
        // read by the per-actor draw (UE2StaticMeshDraw)
        public bool Flag35c_1000, Flag70_1, Flag2c0_4;    // +0x35c bit 0x1000 (selected), +0x70 bit 1, +0x2c0 bit 4
        public bool AmbientActorUnlit;                // AActor::GetAmbientLightingActor()'s bUnlit (+0x2c0 bit 1)
        public bool KarmaProps;                       // mesh KarmaProps (+0x17c) set and actor +0x2ec bit 0x800
        public bool KarmaModel;                       // actor vtable +0x148 (its Karma model) not null
        // vtable +0x17c (GetProjectorBase [HP3 0x104d20d0])'s Projectors (+0x244): the projector passes remove expired infos
        public IList<UE2ProjectorRenderInfo> ProjectorBaseProjectors = Array.Empty<UE2ProjectorRenderInfo>();
    }

    // FStaticMeshBatch element, 0x14 bytes.
    public struct UE2SmElement
    {
        public UE2SmActor Actor;                      // +0x0
        public int Section;                           // +0x4
        public int FirstIndex;                        // +0x8
        public int NumTriangles;                      // +0xc
        public short MinVertexIndex, MaxVertexIndex;  // +0x10, +0x12
    }

    // FStaticMeshBatch, 0x4c bytes.
    public sealed class UE2StaticMeshBatch
    {
        public UEMaterialNode Material;               // +0x00
        public bool Sorted;                           // +0x04
        public readonly List<UE2SmElement> Elements = new();   // +0x08
        // FStaticMeshBatchVertexStream (+0x14): +0x28 size in bytes, +0x2c UV count, +0x30 stride, +0x34 normals
        public int VertexBytes, NumUVs, Stride;
        public bool Normals;
        public int IndexBytes;                        // FStaticMeshBatchIndexBuffer (+0x38): +0x48 size in bytes

        // Original: Engine.dll ??0FStaticMeshBatch@@QAE@PAVUMaterial@@H@Z [HP3 0x104a6140]
        // Original: Engine.dll ??0FStaticMeshBatchVertexStream@@QAE@PAVUMaterial@@@Z [HP3 0x104a5500]
        // (the cache ids GMakeCacheIDIndex hands out are device bookkeeping, not kept)
        public UE2StaticMeshBatch(UEMaterialNode material, bool disableSorting)
        {
            Material = material;
            Sorted = UE2MaterialProps.RequiresSorting(material) && !disableSorting;
            byte uv = UE2MaterialProps.RequiredUVStreams(material);
            // +0x18: the first k with no mask bit at or above k; a mask with bit 7 leaves the field unwritten (refused)
            int n = -1;
            for (int k = 0, bit = 0xff; k < 8; k++, bit = (bit << 1) & 0xff) if ((uv & bit) == 0) { n = k; break; }
            if (n < 0) throw new NotSupportedException("FStaticMeshBatchVertexStream: RequiredUVStreams 0xff leaves the UV count unset");
            NumUVs = n; Normals = true; Stride = n * 8 + 0x1c;
        }

        UE2VertexStream _stream;
        UE2IndexBuffer _indices;
        // The device's copies (built when first drawn; the original's cache ids make the device upload them once).
        public UE2VertexStream Stream => _stream ??= MakeStream(null);
        UE2VertexStream MakeStream(HashSet<UE2StaticMeshInstance> relit)
        {
            float[] d = System.Runtime.InteropServices.MemoryMarshal.Cast<uint, float>(StreamData(relit)).ToArray();
            return new UE2VertexStream
            {
                Owner = this,
                Kind = "StaticMeshBatchVertexStream",
                Stride = Stride,
                Data = d,
                Components = Components(),
                CacheId = this,
                Revision = 1,
                CacheSize = VertexBytes,
                Upload = d,
            };
        }

        // CPU only: the streams the coming draws ask for the first time, built at once on the pool threads (a level's first
        // frame builds nearly all of them). An instance's light pass runs once instead of once per element of its actor: the
        // render data and the lights do not change between two draws of the list. Nothing is built ahead when two actors
        // share an instance (the draw order would decide its colours).
        public static void BuildStreams(IReadOnlyList<UE2StaticMeshBatch> batches, List<int> drawn)
        {
            int missing = 0;
            foreach (int b in drawn) if (batches[b]._stream is null) missing++;
            if (missing < 2) return;
            var todo = new List<UE2StaticMeshBatch>(missing);
            foreach (int b in drawn) if (batches[b]._stream is null) todo.Add(batches[b]);
            var lit = new Dictionary<UE2StaticMeshInstance, UE2SmActor>(ReferenceEqualityComparer.Instance);
            foreach (UE2StaticMeshBatch b in todo)
                foreach (UE2SmElement e in b.Elements)
                    if (LitInstance(e.Actor) is { } si && !lit.TryAdd(si, e.Actor) && !ReferenceEquals(lit[si], e.Actor)) return;
            try
            {
                System.Threading.Tasks.Parallel.ForEach(lit, kv => UE2SmStaticLight.Relight(kv.Value.StaticMesh.Data, kv.Key, kv.Value));
                var relit = new HashSet<UE2StaticMeshInstance>(lit.Keys, ReferenceEqualityComparer.Instance);
                System.Threading.Tasks.Parallel.ForEach(todo, b => b._stream = b.MakeStream(relit));
            }
            catch (AggregateException x) { System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(x.InnerException); }
        }

        // The actor's instance when its colours count: they cover the mesh and every light info's bit mask covers the vertices.
        static UE2StaticMeshInstance LitInstance(UE2SmActor a)
        {
            int n = a.StaticMesh.Data.Vertices.Length;
            if (a.StaticMeshInstance is not { } si || si.ColorStream.Colors.Length != n) return null;
            int bytes = (n + 7) >> 3;   // (n + 7) / 8 with the sign fix-up of cdq/and/sar (n >= 0)
            foreach (FStaticMeshLightInfo li in si.LightInfos) if (li.Bytes04.Length != bytes) return null;
            return si;
        }

        // Original: Engine.dll ?GetComponents@FStaticMeshBatchVertexStream@@UAEHPAUFVertexComponent@@@Z [HP3 thunk 0x10303e86,
        // body 0x104a3e80]: (1,0), (1,1) when +0x20 (normals), (4,2), then (2, 4 + i) for each of +0x18 UV sets.
        // GetRevision [HP3 thunk 0x1030b61d, body 0x103347a0] 1; GetSize [thunk 0x10301645, body 0x103347c0] +0x14 (the vertex
        // bytes); GetCacheId [thunk 0x10302e73, body 0x10334780] +0xc (the stream's own id: the batch is the key here).
        UE2VertexComponent[] Components()
        {
            var c = new List<UE2VertexComponent> { new(1, 0) };
            if (Normals) c.Add(new(1, 1));
            c.Add(new(4, 2));
            for (int i = 0; i < NumUVs; i++) c.Add(new(2, i + 4));
            return c.ToArray();
        }
        public UE2IndexBuffer IndexBuffer => _indices ??= new UE2IndexBuffer { Owner = this, Kind = "StaticMeshBatchIndexBuffer", Indices = IndexContents() };

        // Original: Engine.dll ?AddElement@FStaticMeshBatch@@QAEHPAVAActor@@H@Z [HP3 0x104a5c90]
        public int AddElement(UE2SmActor actor, int section)
        {
            FStaticMeshSection s = actor.StaticMesh.Data.Sections[section];
            // appFailAssert("!Section.IsStrip", UnRenderBatch.cpp, 450): fatal in the shipped game
            if (s.Int04 != 0) throw new NotSupportedException($"FStaticMeshBatch::AddElement: section {section} is a strip (appFailAssert)");
            if (s.Word10 == 0) return -1;
            short min = (short)(VertexBytes / Stride);
            Elements.Add(new UE2SmElement
            {
                Actor = actor,
                Section = section,
                FirstIndex = (int)((uint)IndexBytes >> 1),
                NumTriangles = s.Word10,
                MinVertexIndex = min,
                MaxVertexIndex = (short)(min - (short)s.Word0A + (short)s.Word0C),
            });
            IndexBytes += s.Word10 * 6;
            VertexBytes += (s.Word0C - s.Word0A + 1) * Stride;
            return Elements.Count - 1;
        }

        // Original: Engine.dll ?GetContents@FStaticMeshBatchIndexBuffer@@UAEXPAX@Z [HP3 0x104a4180]
        // Each element's section triangles rebased to the element's first batch vertex; a mirrored actor (FDynamicActor
        // determinant < 0; a NaN determinant takes the unmirrored branch: `fcomp 0; test ah, 5; jp` at 0x104a420f) gets every
        // triangle reversed (c, b, a).
        public ushort[] IndexContents()
        {
            var o = new ushort[IndexBytes / 2];
            int w = 0; short b = 0;
            foreach (UE2SmElement e in Elements)
            {
                UE2StaticMesh m = e.Actor.StaticMesh.Data;
                FStaticMeshSection s = m.Sections[e.Section];
                ushort[] ib = m.IndexBuffer.Indices;
                int p = s.Word08;
                short min = (short)s.Word0A;
                bool flip = e.Actor.RenderData.Determinant < 0.0f;
                for (int t = 0; t < s.Word10; t++, p += 3)
                {
                    ushort i0 = ib[p], i1 = ib[p + 1], i2 = ib[p + 2];
                    if (flip) (i0, i2) = (i2, i0);
                    o[w++] = (ushort)(i0 - min + b); o[w++] = (ushort)(i1 - min + b); o[w++] = (ushort)(i2 - min + b);
                }
                b = (short)(b + 1 + ((short)s.Word0C - min));
            }
            return o;
        }

        // Original: Engine.dll ?GetStreamData@FStaticMeshBatchVertexStream@@UAEXPAX@Z [HP3 0x104a55c0]
        // Per element, per section vertex (MinVertexIndex..MaxVertexIndex): position = LocalToWorld * (p, 1), normal =
        // LocalToWorld * (n, 0) (x87 at 53 bits: ((x·m0 + y·m4) + z·m8) + w·m12, stored as floats), diffuse, then the
        // mesh's UV streams up to the batch's count (zeros past the mesh's). Dwords of the stream, Stride / 4 per vertex.
        // relit: instances whose light pass has already run for these draws (BuildStreams): only their revision advances here.
        public uint[] StreamData(HashSet<UE2StaticMeshInstance> relit = null)
        {
            var o = new uint[VertexBytes / 4];
            int w = 0;
            foreach (UE2SmElement e in Elements)
            {
                UE2SmActor a = e.Actor;
                UE2StaticMesh m = a.StaticMesh.Data;
                UE2SmRenderData rd = a.RenderData;
                float[] M = rd.LocalToWorld;
                FStaticMeshSection s = m.Sections[e.Section];
                UE2StaticMeshInstance inst = LitInstance(a);
                if (inst is not null)
                {
                    if (relit is not null && relit.Contains(inst)) System.Threading.Interlocked.Increment(ref inst.ColorStream.Revision);
                    else UE2SmStaticLight.Apply(m, inst, a);
                }
                int nuv = Math.Min(NumUVs, m.UVStreams.Length);
                uint ambient = UE2Canvas.FColorFromPlane(Half(rd.AmbientColor >> 16), Half(rd.AmbientColor >> 8), Half(rd.AmbientColor), Half(rd.AmbientColor >> 24));
                for (int v = s.Word0A; v <= s.Word0C; v++)
                {
                    FStaticMeshVertex vx = m.Vertices[v];
                    Transform(M, vx.Position, 1f, o, w);
                    if (Normals) Transform(M, vx.Normal, 0f, o, w + 3);
                    int c = w + (Normals ? 6 : 3);
                    if (a.bUnlit) o[c] = 0xff7f7f7f;
                    else if (inst is null) o[c] = ambient;
                    else o[c] = UE2SmStaticLight.AddSaturate(inst.ColorStream.Colors[v], ambient);
                    int uv = c + 1;
                    for (int k = 0; k < nuv; k++)
                    {
                        FStaticMeshUV t = m.UVStreams[k].UVs[v];
                        o[uv + 2 * k] = BitConverter.SingleToUInt32Bits(t.U); o[uv + 2 * k + 1] = BitConverter.SingleToUInt32Bits(t.V);
                    }
                    for (int k = nuv; k < NumUVs; k++) { o[uv + 2 * k] = 0; o[uv + 2 * k + 1] = 0; }
                    w += Stride / 4;
                }
            }
            return o;
        }

        // the ambient byte as FPlane (FColor::Plane-like: float(c * 1/255)) times 0.5 (FPlane::operator*(float), float)
        static float Half(uint c) => (float)((double)(float)((double)(c & 0xff) * 0.003921568859368563f) * 0.5);

        internal static void Transform(float[] M, UEVector p, float wv, uint[] o, int at)
        {
            for (int j = 0; j < 3; j++)
                o[at + j] = BitConverter.SingleToUInt32Bits((float)((((double)p.x * M[j] + (double)p.y * M[4 + j]) + (double)p.z * M[8 + j]) + (double)wv * M[12 + j]));
        }
    }

    // What FStaticMeshBatchList::Render reads of the scene node: the viewport actor (null: none), its RendMap (+0x5d0) and
    // +0x5c8, and the view origin (node +0x194).
    public sealed class UE2SmView
    {
        public bool HasActor;
        public int RendMap;
        public int Actor5c8;
        public UEVector ViewOrigin;
    }

    // FStaticMeshBatchList: the batched sections drawn this frame (Level +0x1114 batches; +4 batch order, +8 / +0xc each
    // batch's registered elements, +0x10 the count), filled by the scene's static mesh actors and drawn by Render.
    // Frame owner hook: Add(actor) per visible batched static mesh actor (in the visibility pass, where the original calls
    // FUN_104b0b50), then Render(ri, view) once.
    public sealed class UE2StaticMeshBatchList
    {
        readonly IReadOnlyList<UE2StaticMeshBatch> _batches;
        readonly List<int> _order = new();
        readonly List<int>[] _elements;
        readonly List<int>[] _kept;   // allocation only: batch b's list object, emptied and used again for _elements[b]
        static readonly float[] Identity = { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1 };   // FMatrix::Identity

        public UE2StaticMeshBatchList(IReadOnlyList<UE2StaticMeshBatch> batches) { _batches = batches; _elements = new List<int>[batches.Count]; _kept = new List<int>[batches.Count]; }
        public bool Empty => _order.Count == 0;       // the list's +0x10 count is 0 (RenderLevel tests it after a sorted actor [0x104c040c])

        // The batch part of FUN_104b0b50 (its static projector, Karma and collision debug parts are not ported: refused below
        // when they would run).
        // Original: not exported: FUN_104b0b50 [HP3 0x104b0b50] (cdecl (FStaticMeshBatchList*, FDynamicActor*, FLevelSceneNode*,
        //   FRenderInterface*); reached from FDynamicActor::Render for a bStatic DT_StaticMesh actor with StaticSectionBatches)
        public void Add(UE2SmActor a, bool showProjectors, UE2ProjectorBatches projectorBatches = null)
        {
            if (a.StaticMesh is null) return;
            if (a.StaticSectionBatches.Count == a.StaticMesh.Data.Sections.Length)
                foreach (var (b, e) in a.StaticSectionBatches)
                {
                    if (e == -1) continue;
                    if (_elements[b] is null) { (_elements[b] = _kept[b] ??= new List<int>()).Clear(); _order.Add(b); }
                    _elements[b].Add(e);
                }
            // [0x104b0c36..0x104b0e31]: not IsWire (refused by the caller's view) and ShowFlags 0x20000000: GetProjectorBase's
            // StaticMeshProjectors into the level's projector batches
            if (showProjectors) UE2StaticMeshDraw.StaticMeshProjectorPass(a.ProjectorBaseStaticMeshProjectors, projectorBatches);
        }

        // Original: not exported: FUN_104a4bf0 [HP3 0x104a4bf0] (FStaticMeshBatchList::Render (FLevelSceneNode*, FRenderInterface*),
        //   per stage4_bsp.md; called from the level scene node's render)
        // Unsorted batches first, then sorted, each in registration order; a sorted batch draws through a dynamic index buffer
        // of its registered elements sorted back to front (UE2SmSortedIndexBuffer). The lists are emptied after.
        public void Render(UE2RenderList ri, UE2SmView v)
        {
            UE2StaticMeshBatch.BuildStreams(_batches, _order);
            ri.SetTransform(0, Identity);
            ri.SetCullMode(0);
            bool lit = v.HasActor && (v.RendMap is 5 or 7 or 8 or 0x1e || (v.RendMap == 0x10 && v.Actor5c8 != 0));
            for (int pass = 0; pass < 2; pass++)
                foreach (int b in _order)
                {
                    bool sorted = pass == 1;
                    UE2StaticMeshBatch batch = _batches[b];
                    if (batch.Sorted != sorted) continue;
                    ri.EnableLighting(false, lit, true, null, v.RendMap == 7, new FSphere4(0, 0, 0, 0));
                    ri.SetMaterial(batch.Material);
                    ri.SetVertexStreams(0, new[] { batch.Stream });
                    List<int> els = _elements[b];
                    if (!sorted)
                    {
                        ri.SetIndexBuffer(batch.IndexBuffer, 0);
                        foreach (int e in els)
                        {
                            UE2SmElement el = batch.Elements[e];
                            ri.DrawPrimitive(0, el.FirstIndex, el.NumTriangles, (ushort)el.MinVertexIndex, (ushort)el.MaxVertexIndex);
                        }
                    }
                    else
                    {
                        ri.SetDynamicIndexBuffer(new UE2IndexBuffer { Owner = batch, Kind = "StaticMeshBatchSortedIndexBuffer", Indices = UE2SmSortedIndexBuffer.Contents(batch, els, v.ViewOrigin) }, 0);
                        int first = 0;
                        foreach (int e in els)
                        {
                            UE2SmElement el = batch.Elements[e];
                            ri.DrawPrimitive(0, UE2RenderList.DynamicIndex(first), el.NumTriangles, (ushort)el.MinVertexIndex, (ushort)el.MaxVertexIndex);
                            first += el.NumTriangles * 3;
                        }
                    }
                }
            _order.Clear();
            Array.Clear(_elements);
        }
    }

    public static class UE2SmSortedIndexBuffer
    {
        // Original: not exported: FUN_104a43b0 [HP3 0x104a43b0] (the sorted index buffer's constructor: size = sum NumTriangles * 6)
        // Original: not exported: FUN_104a44c0 [HP3 0x104a44c0] (its GetContents)
        // Original: not exported: FUN_104a4bd0 [HP3 0x104a4bd0] (the qsort comparator: b.key - a.key, wrapping)
        // Per element: an actor whose bounds centre is 8192 or more from the view origin (or NaN) gets its section as is;
        // otherwise the view origin goes to the actor's local space and the section's Word0E triangles are sorted by msvcr70
        // qsort on the largest rounded squared distance of their vertices, far first. Mirrored actors reverse each triangle.
        public static ushort[] Contents(UE2StaticMeshBatch batch, List<int> elements, UEVector origin)
        {
            int size = 0;
            foreach (int e in elements) size += batch.Elements[e].NumTriangles * 3;
            var o = UE2TickScratch.List<ushort>();   // copied into the frame's array at the end
            foreach (int ei in elements)
            {
                UE2SmElement el = batch.Elements[ei];
                UE2SmRenderData rd = el.Actor.RenderData;
                UE2StaticMesh m = el.Actor.StaticMesh.Data;
                FStaticMeshSection s = m.Sections[el.Section];
                ushort[] ib = m.IndexBuffer.Indices;
                bool flip = rd.Determinant < 0.0f;
                short rebase = (short)(el.MinVertexIndex - (short)s.Word0A);
                var c = rd.BoundsCenter;
                var d = new UEVector(c.x - origin.x, c.y - origin.y, c.z - origin.z);
                if (!(UE2Math.SizeSquared(d) < 67108864.0))
                {
                    for (int t = 0, p = s.Word08; t < s.Word10; t++, p += 3)
                        Tri(o, ib[p], ib[p + 1], ib[p + 2], flip, rebase);
                    continue;
                }
                var lv = UE2TickScratch.Array<uint>(3);
                UE2StaticMeshBatch.Transform(rd.WorldToLocal, origin, 1f, lv, 0);
                float lx = BitConverter.UInt32BitsToSingle(lv[0]), ly = BitConverter.UInt32BitsToSingle(lv[1]), lz = BitConverter.UInt32BitsToSingle(lv[2]);
                var tris = UE2TickScratch.Array<(int Key, ushort A, ushort B, ushort C)>(s.Word0E);
                for (int t = 0; t < tris.Length; t++)
                {
                    int p = s.Word08 + 3 * t;
                    int Key(ushort i)
                    {
                        UEVector v = m.Vertices[i].Position;
                        float f = (float)UE2Math.SizeSquared(new UEVector(v.x - lx, v.y - ly, v.z - lz));
                        double r = Math.Round((double)f, MidpointRounding.ToEven);   // frndint + fistp (round to nearest)
                        return r >= -2147483648.0 && r <= 2147483647.0 ? (int)r : int.MinValue;   // out of range: the integer indefinite
                    }
                    int k0 = Key(ib[p]), k1 = Key(ib[p + 1]), k2 = Key(ib[p + 2]);
                    int k = k1 < k2 ? k2 : k1;
                    if (k0 >= k) k = k0;
                    tris[t] = (k, ib[p], ib[p + 1], ib[p + 2]);
                }
                MsvcQsort.Sort(tris, (a, b) => unchecked(b.Key - a.Key));
                foreach (var t in tris) Tri(o, t.A, t.B, t.C, flip, rebase);
            }
            if (o.Count != size) throw new NotSupportedException($"sorted static mesh index buffer: {o.Count} indices written into a buffer of {size} (a section's Word0E differs from its triangle count)");
            ushort[] r = UE2FrameRecycle.FrameUShorts(size, false);   // a new index buffer object's contents, per frame
            o.CopyTo(r);
            return r;
        }

        static void Tri(List<ushort> o, ushort a, ushort b, ushort c, bool flip, short rebase)
        {
            if (flip) (a, c) = (c, a);
            o.Add((ushort)(a + rebase)); o.Add((ushort)(b + rebase)); o.Add((ushort)(c + rebase));
        }
    }

    public static class UE2StaticMeshBatching
    {
        // The static mesh part of ULevel::BuildRenderData, game branch (GIsEditor 0).
        // Original: not exported: FUN_1043e220 [HP3 0x1043e220] (ULevel vtable +0xfc; its unwind names ULevel::BuildRenderData)
        // actors: ULevel::Actors in order (nulls kept); useBatching: Engine->UseStaticMeshBatching (+0xa0 bit 2);
        // defaultMaterial: the Material class default object's DefaultMaterial (+0x30). Returns the batches (Level +0x1114)
        // and the two totals of the "Static mesh batches: %u vertex bytes, %u index bytes" log line.
        public static (List<UE2StaticMeshBatch> Batches, int VertexBytes, int IndexBytes) Build(IReadOnlyList<UE2SmActor> actors, bool useBatching, UEMaterialNode defaultMaterial)
        {
            var batches = new List<UE2StaticMeshBatch>();
            foreach (UE2SmActor a in actors)
            {
                if (a is null || a.LumosType != 0 || !a.bStatic || a.bHidden || a.DrawType != 8 || a.StaticMesh is null || a.NumProjectors != 0 || !useBatching) continue;
                UE2SmMesh mesh = a.StaticMesh;
                for (int s = 0; s < mesh.Data.Sections.Length; s++)
                {
                    // AActor::GetSkin (vtable +0xa4) [HP3 0x103e1d00], then the mesh's Materials[s], then the default
                    UEMaterialNode mat = s < a.Skins.Length ? a.Skins[s] : null;
                    if (mat is null) mat = s < mesh.Materials.Length ? mesh.Materials[s] : throw new NotSupportedException($"static mesh section {s} past its Materials array");
                    if (mat is null) mat = defaultMaterial ?? throw new NotSupportedException("Material.DefaultMaterial is None");
                    int found = -1;
                    for (int b = 0; b < batches.Count; b++)
                    {
                        UE2StaticMeshBatch x = batches[b];
                        if (x.Material == mat && (!a.bDisableSorting || !x.Sorted) && x.VertexBytes < 0x80000) { found = b; break; }
                    }
                    if (found == -1) { found = batches.Count; batches.Add(new UE2StaticMeshBatch(mat, a.bDisableSorting)); }
                    int el = batches[found].AddElement(a, s);
                    a.StaticSectionBatches.Add((found, el));
                }
            }
            int vb = 0, ib = 0;
            foreach (UE2StaticMeshBatch b in batches) { vb += b.VertexBytes; ib += b.IndexBytes; }
            return (batches, vb, ib);
        }
    }

    // The static light pass of a StaticMeshInstance, and the light sampling it uses.
    public static class UE2SmStaticLight
    {
        // Original: Engine.dll ??YFColor@@QAEXV0@@Z [HP3 thunk 0x10308d9b, body 0x1031bf00] (saturating byte adds)
        public static uint AddSaturate(uint a, uint b)
        {
            uint r = 0;
            for (int k = 0; k < 32; k += 8)
            {
                uint s = ((a >> k) & 0xff) + ((b >> k) & 0xff);
                r |= (s > 0xff ? 0xffu : s) << k;
            }
            return r;
        }

        // Original: not exported: FUN_104b03a0 [HP3 0x104b03a0] (thunk 0x1030ae2f; called by FStaticMeshBatchVertexStream::
        // GetStreamData per element of an actor whose StaticMeshInstance covers the mesh)
        // The instance colours are cleared and its revision (+0x54) advanced; per light info whose light has render data
        // with +0x38 == 0 and +0x34 == 0, per vertex whose bit is set: FColor(light colour * ScaleGlow * 0.5 *
        // SampleIntensity(world position, SafeNormal(world normal))) added; the info's +0x10 = 1 then. Last, per vertex:
        // UseVertexColor multiplies R, G, B by the mesh colour / 255, and alpha is the mesh colour's.
        public static void Apply(UE2StaticMesh mesh, UE2StaticMeshInstance inst, UE2SmActor actor)
        {
            inst.ColorStream.Revision++;
            Relight(mesh, inst, actor);
        }

        // Apply without the revision: writes the instance's colours and its light infos' +0x10 only.
        internal static void Relight(UE2StaticMesh mesh, UE2StaticMeshInstance inst, UE2SmActor actor)
        {
            uint[] col = inst.ColorStream.Colors;
            Array.Clear(col);
            float[] M = actor.RenderData.LocalToWorld;
            for (int i = 0; i < inst.LightInfos.Length; i++)
            {
                FStaticMeshLightInfo li = inst.LightInfos[i];
                li.Int10 = 0;
                if (li.Object00 == 0) continue;
                UE2SmLight l = actor.InstanceLights[i];
                if (l is null || l.Int38 != 0 || l.Int34 != 0) continue;
                var pw = new uint[3]; var nw = new uint[3];
                for (int v = 0; v < mesh.Vertices.Length; v++)
                {
                    if ((li.Bytes04[v >> 3] & (1 << (v & 7))) == 0) continue;   // tested before the transforms, whose results nothing else reads
                    UE2StaticMeshBatch.Transform(M, mesh.Vertices[v].Position, 1f, pw, 0);
                    UE2StaticMeshBatch.Transform(M, mesh.Vertices[v].Normal, 0f, nw, 0);
                    var pos = new UEVector(F(pw[0]), F(pw[1]), F(pw[2]));
                    UEVector n = UE2Math.SafeNormal(new UEVector(F(nw[0]), F(nw[1]), F(nw[2])));
                    float scale = actor.ScaleGlow * 0.5f;
                    float cr = scale * l.R, cg = scale * l.G, cb = scale * l.B;
                    float I = (float)SampleIntensity(l, pos, n);
                    col[v] = AddSaturate(col[v], UE2Canvas.FColorFromPlane(cr * I, cg * I, cb * I, 0f));
                }
                li.Int10 = 1;
            }
            uint[] mc = mesh.ColorStream.Colors;
            if (mc.Length < mesh.Vertices.Length) throw new NotSupportedException("static light pass: the mesh's colour stream is shorter than its vertices (the body reads past it)");
            for (int v = 0; v < mesh.Vertices.Length; v++)
            {
                uint c = col[v], m = mc[v];
                if (actor.StaticMesh.UseVertexColor)
                {
                    uint r = 0;
                    for (int k = 0; k < 24; k += 8) r |= (((m >> k) & 0xff) * ((c >> k) & 0xff) / 0xff) << k;
                    c = r | (c & 0xff000000u);
                }
                col[v] = (c & 0x00ffffffu) | (m & 0xff000000u);
            }
        }

        static float F(uint u) => BitConverter.UInt32BitsToSingle(u);

        // Original: Engine.dll ?SampleIntensity@FDynamicLight@@QAEMVFVector@@0@Z [HP3 thunk 0x10306b13, body 0x104aa5a0]
        // x87 at 53 bits: register values are doubles, values stored to the stack floats. Returned in st0.
        public static double SampleIntensity(UE2SmLight l, UEVector p, UEVector n)
        {
            switch (l.LightEffect)
            {
                case 0x13:
                    {
                        double dot = ((double)n.y * l.Direction.y + (double)n.z * l.Direction.z) + (double)n.x * l.Direction.x;
                        return dot < 0.0 ? dot * -2.0 : 0.0;
                    }
                case 0x11:
                    {
                        UEVector d = Delta(l, p);
                        double dist = Math.Sqrt(UE2Math.SizeSquared(d));
                        if (!(dist < l.Radius)) return 0.0;
                        double v = 1.0 - ((double)d.y * d.y + (double)d.x * d.x) / ((double)l.Radius * l.Radius);
                        if (!(0.0 < v)) v = 0.0;
                        return v + v;
                    }
                case 0x0d:
                    {
                        UEVector d = Delta(l, p);
                        float dist = (float)Math.Sqrt(UE2Math.SizeSquared(d));
                        double dot = ((double)d.y * n.y + (double)d.z * n.z) + (double)d.x * n.x;
                        if (!(dot > 0.0)) return 0.0;
                        if (!(dist < l.Radius)) return 0.0;
                        double s = Math.Sqrt((double)1.02f - (double)dist / l.Radius);
                        return s + s;
                    }
                case 0x14:
                    {
                        UEVector d = Delta(l, p);
                        float s = (float)UE2Math.SizeSquared(d);
                        float rr = (float)((double)l.Radius * l.Radius);
                        double dot = ((double)d.y * n.y + (double)d.z * n.z) + (double)d.x * n.x;
                        if (!(dot > 0.0)) return 0.0;
                        if (!(s < rr)) return 0.0;
                        return rr / ((double)s * 8.0f);
                    }
                case 0x0c:
                case 0x08:
                    {
                        UEVector d = Delta(l, p);
                        double S = UE2Math.SizeSquared(d);
                        float sf = (float)S;
                        float dist = (float)Math.Sqrt(S);
                        double attD = Attenuation(dist, l.Radius, d, n);
                        float att = (float)attD;
                        if (!(attD > 0.0)) return 0.0;
                        double c = 1.0 - l.LightCone * 0.00390625;
                        float cf = (float)c;
                        float inv = (float)(1.0 / (1.0 - c));
                        double dot = (((double)-d.z * l.Direction.z) + (double)-d.y * l.Direction.y) + (double)-d.x * l.Direction.x;
                        float dotf = (float)dot;
                        if (!(dot > 0.0)) return 0.0;
                        if (!((double)cf * cf * sf < (double)dotf * dotf)) return 0.0;
                        double x = (double)dotf / dist * inv - (double)inv * cf;
                        return x * x * att;
                    }
                default:
                    {
                        UEVector d = Delta(l, p);
                        float dist = (float)Math.Sqrt(UE2Math.SizeSquared(d));
                        return Attenuation(dist, l.Radius, d, n);
                    }
            }
        }

        // light position - sample position, per axis stored as a float
        static UEVector Delta(UE2SmLight l, UEVector p) => new UEVector(l.Position.x - p.x, l.Position.y - p.y, l.Position.z - p.z);

        // Original: not exported: FUN_104aa4d0 [HP3 0x104aa4d0] (thunk 0x10309cb9; cdecl (dist, radius, FVector delta,
        // FVector normal)) - the point light falloff: N·D <= 0 or dist > radius -> 0; r = dist / radius, a = 2r³ - 3r² + 1
        // (stored as a float), result 2 · |N·D / radius| / r · a, with N·D and r rounded to floats where the body stores them.
        static double Attenuation(float dist, float radius, UEVector d, UEVector n)
        {
            double dot = ((double)n.z * d.z + (double)n.y * d.y) + (double)n.x * d.x;
            float dotf = (float)dot;
            if (!(dot > 0.0)) return 0.0;
            if (!(dist <= radius)) return 0.0;
            double t = 1.0 / radius;
            double r = dist * t;
            float rf = (float)r;
            double sq = r * rf;
            double cube2 = rf * sq; cube2 += cube2;
            float a = (float)(cube2 - sq * 3.0f + 1.0);
            double x = t * dotf;
            if (x < 0.0) x = -x;
            x = x / rf * a;
            return x + x;
        }
    }

    // UMaterial::RequiresSorting (vtable +0x84) and RequiredUVStreams (+0x8c) per native material class, over the node's
    // class chain (most derived first): the first class with its own body decides. A class with no known body is refused.
    public static class UE2MaterialProps
    {
        static string Native(UEMaterialNode m)
        {
            foreach (string c in m.Classes)
                switch (c)
                {
                    case "Shader":
                    case "FinalBlend":
                    case "Combiner":
                    case "TexModifier":
                    case "Modifier":
                    case "Texture":
                    case "BitmapMaterial":
                    case "ConstantColor":
                    case "ConstantMaterial":
                    case "FadeColor":
                    case "Material":
                    case "ParticleMaterial":
                    case "ProjectorMaterial":
                    case "ProxyBitmapMaterial":
                    case "RenderedMaterial":
                    case "ScriptedTexture":
                    case "ShadowBitmapMaterial":
                    case "TexCoordMaterial":
                        return c;
                }
            throw new NotSupportedException($"material {m.Id}: no RequiresSorting / RequiredUVStreams body known for {string.Join(">", m.Classes)}");
        }

        // Original: not exported: FUN_1031dde0 [HP3 0x1031dde0] (UMaterial, the base: 0)
        // Original: not exported: FUN_1031f1e0 [HP3 0x1031f1e0] (UTexture / UCubemap / UMovieTexture: bAlphaTexture, +0x80 bit 2)
        // Original: not exported: FUN_1032a430 [HP3 0x1032a430] (UModifier and its subclasses: Material's, 0 when None)
        // Original: not exported: FUN_1032d550 [HP3 0x1032d550] (UCombiner: 0)
        // Original: not exported: FUN_10442a80 [HP3 0x10442a80] (UFinalBlend: FrameBufferBlending 1..6)
        // Original: not exported: FUN_10441760 [HP3 0x10441760] (UShader: OutputBlending 0 -> Opacity set, else 2, 3, 5, 6)
        public static bool RequiresSorting(UEMaterialNode m)
        {
            switch (Native(m))
            {
                case "Texture": return m.B("bAlphaTexture");
                case "Modifier": case "TexModifier": return m.O("Material") is { } x && RequiresSorting(x);
                case "FinalBlend": { uint b = m.U("FrameBufferBlending"); return b >= 1 && b <= 6; }
                case "Shader":
                    {
                        uint ob = m.U("OutputBlending");
                        if (ob == 0) return m.O("Opacity") is not null;
                        return ob == 2 || ob == 5 || ob == 6 || ob == 3;
                    }
                default: return false;   // Combiner and the base
            }
        }

        // Original: not exported: FUN_1031de20 [HP3 0x1031de20] (UMaterial, the base, and UTexture: 1)
        // Original: not exported: FUN_1032a400 [HP3 0x1032a400] (UModifier / UFinalBlend: Material's, 1 when None)
        // Original: not exported: FUN_10441f90 [HP3 0x10441f90] (UTexModifier: TexCoordSource <= 7 adds bit TexCoordSource)
        // Original: not exported: FUN_1032d590 [HP3 0x1032d590] (UCombiner: Material1's | Material2's, 1 for a None)
        // Original: not exported: FUN_104416a0 [HP3 0x104416a0] (UShader: 1 | Diffuse | Opacity | Specular | SpecularityMask
        //   | SelfIllumination | SelfIlluminationMask | Detail, each only when set)
        public static byte RequiredUVStreams(UEMaterialNode m)
        {
            static byte Of(UEMaterialNode x, byte none) => x is null ? none : RequiredUVStreams(x);
            switch (Native(m))
            {
                case "Modifier": case "FinalBlend": return Of(m.O("Material"), 1);
                case "TexModifier":
                    {
                        uint src = m.U("TexCoordSource");
                        byte b = Of(m.O("Material"), 1);
                        return src <= 7 ? (byte)(b | (1 << (int)src)) : b;
                    }
                case "Combiner": return (byte)(Of(m.O("Material1"), 1) | Of(m.O("Material2"), 1));
                case "Shader":
                    {
                        byte b = m.O("Diffuse") is { } d ? (byte)(RequiredUVStreams(d) | 1) : (byte)1;
                        foreach (string f in new[] { "Opacity", "Specular", "SpecularityMask", "SelfIllumination", "SelfIlluminationMask", "Detail" })
                            if (m.O(f) is { } x) b |= RequiredUVStreams(x);
                        return b;
                    }
                default: return 1;
            }
        }
    }
}
