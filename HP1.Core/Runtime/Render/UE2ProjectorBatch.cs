// HP3 projectors on BSP (D-93 stage 5): FBspDrawList::AddNode's projector part fills FProjectorRenderBatch objects in the
// FMemStack batch list [HP3 0x109422e8]; RenderLevel draws and empties that list. Ported from the HP3 Engine.dll
// disassembly (bodies named on each function).
// x87 at PC53: a register value is a double, a dword store a float.
using System;
using System.Collections.Generic;
using HP1.Core;

namespace HP1.UEScript.Render
{
    // The batch list [0x109422e8] of one RenderLevel and what AddNode reads besides the node. RenderLevel saves the list head
    // and clears it at its start [0x104bec83] and restores it at its end [0x104c0469], so a scene node's own list is the
    // original's for every push AddNode makes (the walk, the sorted list). Batches: list head first (a new batch goes to the
    // head).
    public sealed class UE2ProjectorBatches
    {
        public readonly List<UE2ProjectorBatch> Batches = new();
        public double Time;                                        // Level.TimeSeconds (scene node +4 -> +0x34 -> GetLevel -> +0x9c -> +0x488)
        public bool EngineRenders;                                 // FProjectorRenderInfo::Render's gate
        public IReadOnlyList<UE2ProjectorRenderInfo> Infos = Array.Empty<UE2ProjectorRenderInfo>();   // the walk projectors' infos, by Id
        public Func<object, UEMaterialNode> Resolve;               // the binder's material nodes (null: no binder)

        // [0x104a3585..0x104a3675] / [0x104a38e1..0x104a3a7e]: the LAST batch of the list (head first) with this key and fewer
        // than 100000 (0x186a0) vertex bytes, else a new one at the head; the item appended (chunks of 32 [0x104a36b6]), the
        // vertex bytes grow by its vertices * stride, the index bytes by its index count * 2.
        internal void Add(UE2ProjectorRenderInfo ri, UEMaterialNode material, int twoSided, UE2ProjectorBatch.Item item)
        {
            if (item.NumIndices < 0) throw new NotSupportedException($"FProjectorRenderBatch: an item of {item.NumVertices} vertex (index count 3n-6 below zero moves the original's index writes backwards), not ported");
            UE2ProjectorBatch b = null;
            foreach (var x in Batches)
                if (ReferenceEquals(x.Projected, ri.Material) && x.FrameBufferBlendingOp == ri.FrameBufferBlendingOp
                    && x.MaterialBlendingOp == ri.MaterialBlendingOp && ReferenceEquals(x.Material, material) && x.TwoSided == twoSided
                    && x.VertexBytes < 0x186a0)
                    b = x;
            if (b == null)
            {
                b = new UE2ProjectorBatch
                {
                    Material = material,
                    Projected = ri.Material,
                    MaterialBlendingOp = ri.MaterialBlendingOp,
                    FrameBufferBlendingOp = ri.FrameBufferBlendingOp,
                    TwoSided = twoSided,
                    Stride = material != null ? 0x24 : 0x1c,
                };
                Batches.Insert(0, b);
            }
            b.Items.Add(item);
            b.VertexBytes += item.NumVertices * b.Stride;
            b.IndexBytes += item.NumIndices * 2;
        }

        // RenderLevel [0x104bffa5..0x104bffcc] and [0x104c042e..0x104c0459] (not under hit testing): every batch, list head
        // first, FProjectorRenderBatch::Render; the list emptied.
        public void RenderAndClear(UE2RenderList ri)
        {
            foreach (var b in Batches) b.Render(ri);
            Batches.Clear();
        }
    }

    // FProjectorRenderBatch (0x2c bytes, FMemStack): items +0 / +4 (chunks) / +8 (count), base material +0xc, the
    // RenderInfo's Material (ProjTexture) +0x10, MaterialBlendingOp +0x14, FrameBufferBlendingOp +0x18, TwoSided +0x1c,
    // stride +0x20 (0x24 with a base material, else 0x1c), vertex bytes +0x24, index bytes +0x28.
    public sealed class UE2ProjectorBatch
    {
        public UEMaterialNode Material;
        public object Projected;
        public byte MaterialBlendingOp, FrameBufferBlendingOp;
        public int TwoSided, Stride, VertexBytes, IndexBytes;
        public readonly List<Item> Items = new();

        // An item: index count +4, vertex count +8; vtable slot 0 GetIndices, slot 1 GetVertices.
        public abstract class Item
        {
            public int NumIndices, NumVertices;
            public abstract void GetVertices(float[] d, int o, int stride);

            // GetIndices of both BSP items [HP3 0x1049fe90, 0x104a0510]: (base, base + k - 1, base + k), k = 2..n-1.
            public virtual void GetIndices(ushort[] idx, int o, ushort bas)
            {
                for (int k = 2; k < NumVertices; k++) { idx[o++] = bas; idx[o++] = (ushort)(bas + k - 1); idx[o++] = (ushort)(bas + k); }
            }
        }

        // The BSP static item (vtable 0x10676310, made at [0x104a3678]; its base 0x10676304 is the terrain one): +0xc the
        // node's FStaticProjectorInfo; index count 3n - 6.
        public class StaticItem : Item
        {
            public readonly UE2StaticProjectorInfo Info;
            public StaticItem(UE2StaticProjectorInfo info) { Info = info; NumVertices = info.Vertices.Count; NumIndices = 3 * NumVertices - 6; }

            // Original: Engine.dll not exported: FUN_104a0060 [HP3 0x104a0060] (vtable 0x10676310 slot 1, thunk 0x10306a91)
            // Per info vertex: the position; (P, 1) through the RenderInfo's Matrix (+0x24) to (x, y, z), z replaced by 1.0
            // without RenderInfo Flags 1; the colour appFloor((t * attenuation) * 255) clamped to 0..255 in all four bytes,
            // t the fade time (FadeTime); with the info's Material the info's UV (+0x14).
            public override void GetVertices(float[] d, int o, int stride)
            {
                UE2ProjectorRenderInfo ri = Info.RenderInfo;
                double t = FadeTime(ri);
                for (int i = 0; i < NumVertices; i++, o += stride / 4)
                {
                    var (p, att) = Info.Vertices[i];
                    d[o] = p.x; d[o + 1] = p.y; d[o + 2] = p.z;
                    d[o + 3] = Color(t * att * 255.0);
                    var (tx, ty, tz) = Transform(p, ri.Matrix);
                    d[o + 4] = tx; d[o + 5] = ty; d[o + 6] = (ri.Flags & 1) != 0 ? tz : 1f;
                    if (Info.Material != null) { var (u, v) = Info.UVs[i]; d[o + 7] = u; d[o + 8] = v; }
                }
            }
        }

        // The terrain static item (vtable 0x10676304, ATerrainInfo::Render [0x105314a9..0x1053164d]): the info's index count
        // and its indices.
        public sealed class TerrainItem : StaticItem
        {
            public TerrainItem(UE2StaticProjectorInfo info) : base(info) { NumIndices = info.Indices.Count; }

            // Original: Engine.dll not exported: FUN_1049fff0 [HP3 0x1049fff0] (vtable 0x10676304 slot 0): Indices[i] + base (word)
            public override void GetIndices(ushort[] idx, int o, ushort bas)
            {
                for (int i = 0; i < Info.Indices.Count; i++) idx[o + i] = (ushort)(Info.Indices[i] + bas);
            }
        }

        // The dynamic item (0x24 bytes, vtable 0x106762f8, made at [0x104a3ad4]): base material +0xc, RenderInfo +0x10, the
        // clipped polygon's vertices (reversed) +0x14, its normal (the node's plane) +0x18.
        public sealed class DynamicItem : Item
        {
            public UEMaterialNode Material;
            public UE2ProjectorRenderInfo RenderInfo;
            public UEVector[] Vertices;
            public UEVector Normal;

            // Original: Engine.dll not exported: FUN_104a0580 [HP3 0x104a0580] (vtable 0x106762f8 slot 1, thunk 0x10306d5c)
            // dir = Projector.Rotation.Vector(), inv = 1 / MaxTraceDistance (stored). Per vertex: the position; (P, 1) through
            // the RenderInfo's Matrix to (x, y, z); facing = ((-dir.z N.z + -dir.y N.y) + -dir.x N.x), 0 when below 0 or
            // unordered, 1 with RenderInfo Flags 0x10; fade = 1 - (((P.y - L.y) dir.y + (P.z - L.z) dir.z) + (P.x - L.x)
            // dir.x) * inv clamped to 0..1 (unordered: 1) with Flags 4, else 1; the colour appFloor(((fade * facing) * t) *
            // 255) clamped, t FadeTime; with a base material the UV (0, 0).
            public override void GetVertices(float[] d, int o, int stride)
            {
                UE2ProjectorRenderInfo ri = RenderInfo;
                UE2Projector p = ri.Projector ?? throw new InvalidOperationException("FUN_104a0580: a dynamic projector item whose RenderInfo has no Projector (the original reads null +0x15c)");
                UEVector dir = UE2Math.Div(UE2Math.Unit, p.Actor.Rotation).X;   // Core ?Vector@FRotator@@QAE?AVFVector@@XZ
                float inv = (float)(1.0 / p.MaxTraceDistance);
                double t = FadeTime(ri);
                UEVector L = p.Actor.Location;
                for (int i = 0; i < NumVertices; i++, o += stride / 4)
                {
                    UEVector v = Vertices[i];
                    d[o] = v.x; d[o + 1] = v.y; d[o + 2] = v.z;
                    var (tx, ty, tz) = Transform(v, ri.Matrix);
                    d[o + 4] = tx; d[o + 5] = ty; d[o + 6] = tz;
                    double facing = 1.0;
                    if ((ri.Flags & 0x10) == 0)
                    {
                        facing = ((double)-dir.z * Normal.z + (double)-dir.y * Normal.y) + (double)-dir.x * Normal.x;
                        if (!(facing >= 0.0)) facing = 0.0;
                    }
                    double fade = 1.0;
                    if ((ri.Flags & 4) != 0)
                    {
                        double dd = (((double)v.y - L.y) * dir.y + ((double)v.z - L.z) * dir.z) + ((double)v.x - L.x) * dir.x;
                        fade = 1.0 - dd * inv;
                        fade = fade < 0.0 ? 0.0 : (fade < 1.0 ? fade : 1.0);
                    }
                    d[o + 3] = Color(fade * facing * t * 255.0);
                    if (Material != null) { d[o + 7] = 0f; d[o + 8] = 0f; }
                }
            }
        }

        // [0x104a01a5..0x104a01f8] / [0x104a06d7..0x104a0728]: 1.0 when the RenderInfo's Expires (+0x10) is 0, else
        // Expires - LastRenderTime (+0x8) clamped to 0..1 (unordered: 1).
        static double FadeTime(UE2ProjectorRenderInfo ri)
        {
            if (ri.Expires == 0.0) return 1.0;
            double t = ri.Expires - ri.LastRenderTime;
            return t < 0.0 ? 0.0 : (t < 1.0 ? t : 1.0);
        }

        // The product stored as a float, Core appFloor, clamped to 0..255, the byte in all four bytes of the colour dword.
        static float Color(double v)
        {
            int c = UE2Math.Floor((float)v);
            uint b = c < 0 ? 0u : (c >= 0xff ? 0xffu : (uint)c);
            return BitConverter.UInt32BitsToSingle(b * 0x01010101u);
        }

        // (P, 1) times the matrix (memory order): column j = ((x M[j] + y M[4 + j]) + z M[8 + j]) + M[12 + j], stored.
        static (float, float, float) Transform(UEVector p, float[] m)
        {
            float C(int j) => (float)((((double)p.x * m[j] + (double)p.y * m[4 + j]) + (double)p.z * m[8 + j]) + (double)m[12 + j]);
            return (C(0), C(1), C(2));
        }

        // Original: Engine.dll not exported: FUN_104a53f0 [HP3 0x104a53f0] (the batch vertex stream's GetStreamData, vtable
        // 0x106767fc slot 7): every item's GetVertices, the destination advancing by its vertices * stride.
        public float[] StreamData()
        {
            var d = UE2FrameRecycle.FrameFloats(VertexBytes / 4);   // the frame's own (made for this frame's stream)
            int o = 0;
            foreach (var it in Items) { it.GetVertices(d, o, Stride); o += it.NumVertices * Stride / 4; }
            return d;
        }

        // NOT ORIGINAL, render only (D-93 "HP3 display interpolation"): the vertex ranges of the dynamic items whose projector
        // follows an actor, for the frontend to move their projection with it between two ticks; null: none.
        UE2InterpProjected[] InterpProjected()
        {
            List<UE2InterpProjected> r = null;
            int o = 0;
            foreach (var it in Items)
            {
                if (it is DynamicItem d && d.RenderInfo.InterpOwner is { } owner)
                    (r ??= UE2TickScratch.List<UE2InterpProjected>()).Add(new UE2InterpProjected { First = o, Count = it.NumVertices, Owner = owner, Matrix = UE2FrameRecycle.FrameFloatsCopy(d.RenderInfo.Matrix) });
                o += it.NumVertices;
            }
            return r?.ToArray();
        }

        // Original: Engine.dll not exported: FUN_104a3ff0 [HP3 0x104a3ff0] (the batch index buffer's GetContents, vtable
        // 0x1067664c slot 3): every item's GetIndices with the running vertex base (a word), the destination advancing by its
        // index count.
        public ushort[] IndexContents()
        {
            var idx = UE2FrameRecycle.FrameUShorts(IndexBytes / 2);
            int o = 0;
            ushort bas = 0;
            foreach (var it in Items)
            {
                it.GetIndices(idx, o, bas);
                bas += (ushort)it.NumVertices;
                o += it.NumIndices;
            }
            return idx;
        }

        // The vertex stream's GetComponents [HP3 0x104a5350]: (Float3, Position), (Color, Diffuse), (Float3, TexCoord0), and
        // with a base material (Float2, TexCoord1). GetCacheId [0x104a52d0] 0, GetRevision [0x104a52f0] 1.
        static readonly UE2VertexComponent[] Components3 = { new(1, 0), new(4, 2), new(1, 4) };
        static readonly UE2VertexComponent[] Components4 = { new(1, 0), new(4, 2), new(1, 4), new(2, 5) };

        // The process-wide UProjectorMaterial [0x109333f0] Render makes once (StaticConstructObject of
        // UProjectorMaterial::PrivateStaticClass [0x10932a58], Outer the transient package, NAME_None; registered by
        // FUN_103f44a0 [thunk 0x10301217]; its constructor [0x10328e50] sets no field and the class has no default
        // properties: every field it does not write stays 0) with bStaticProjector (+0xcc 0x20).
        // A new level (UE2MaterialBinder.LevelGone): what Render wrote for the last batch, written again by the next one.
        internal static void LevelGone() => UE2MaterialBinder.Forget(BatchMaterial, "Projected", "BaseMaterial");
        static readonly UEMaterialNode BatchMaterial = new() { Id = "ProjectorMaterial", Classes = new[] { "ProjectorMaterial", "RenderedMaterial", "Material" } };

        // Original: Engine.dll not exported: FUN_104a5e20 [HP3 0x104a5e20] (FProjectorRenderBatch::Render, thunk 0x103089fe;
        // called by RenderLevel 0x104bffb8 / 0x104c0442): the material's Projected (+0x40) = +0x10, BaseMaterial (+0x44) =
        // +0xc, BaseMaterialBlending (+0x48) = +0x14, FrameBufferBlending (+0x49) = +0x18, bStaticProjector set, bTwoSided
        // (0x40) = TwoSided bit 0; PushState; EnableLighting(0, 1, 0, 0, 0, FSphere(0, 0)); SetMaterial; SetZBias(1);
        // SetDynamicStream(0, the stream: stride 0x1c + 8 with a base material, size +0x24); SetDynamicIndexBuffer(the
        // index buffer: size +0x28, the stream's base); DrawPrimitive(0, its first index, +0x28 / 6 (unsigned), 0,
        // +0x24 / +0x20 - 1); the stat counters [0x10951edc] (not drawn); PopState.
        public void Render(UE2RenderList ri)
        {
            var m = BatchMaterial;
            UEMaterialNode projected = Projected is null ? null : ri.Binder is { } bd ? bd.Node(Projected) : Projected as UEMaterialNode;
            if (projected is null) m.R.Remove("Projected"); else m.R["Projected"] = projected;
            if (Material is null) m.R.Remove("BaseMaterial"); else m.R["BaseMaterial"] = Material;
            m.V["BaseMaterialBlending"] = MaterialBlendingOp; m.V["FrameBufferBlending"] = FrameBufferBlendingOp;
            m.V["bStaticProjector"] = 1; m.V["bTwoSided"] = (uint)TwoSided & 1;
            ri.PushState();
            ri.EnableLighting(false, true, false, null, false, new FSphere4(0, 0, 0, 0));
            ri.SetMaterial(m);
            ri.SetZBias(1);
            ri.SetDynamicStream(0, new UE2VertexStream
            {
                Owner = this,
                Kind = "CompositeVertexStream",
                Stride = Stride,
                Data = StreamData(),
                Components = Stride == 0x24 ? Components4 : Components3,
                Revision = 1,
                InterpProjected = InterpProjected(),
            });
            ri.SetDynamicIndexBuffer(new UE2IndexBuffer { Owner = this, Kind = "CompositeIndexBuffer", Indices = IndexContents(), Revision = 1 }, UE2RenderList.DynamicBase);
            ri.DrawPrimitive(0, UE2RenderList.DynamicIndexBase, (int)((uint)IndexBytes / 6), 0, VertexBytes / Stride - 1);
            ri.PopState();
        }
    }
}
