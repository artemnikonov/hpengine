// MESH FACE CLIPPING: the original's mesh renderer never hands the device a vertex outside the frame. DrawLodMesh/DrawMesh
// compute per-vertex outcodes against the four side planes of the frame and pass each accepted face to FUN_10b0d3c0
// [HP1] / FUN_10b0cda0 [HP2], which clips it Sutherland-Hodgman against every side plane some vertex is outside of (no near
// plane), lerping the FRAME POINT, light, fog and UV, projects the new vertices afresh and fans the polygon into the batch.
// The two-sided depth bias (MeshTriangleOrder.TwoSidedDepthScale) changes only the wedges' RZ, so it reaches the device
// only on vertices the clip keeps; a vertex outside the frame (behind the eye too) never reaches it. The port baked the
// bias into the drawn position (the point moved along its eye ray) and left the clip to the GPU, which then clipped a
// different triangle: HP2 Grounds_hub MapleTreeFull0 face 57 at camera o0 has a vertex at view z -0.6, biased to -1.0,
// and the GPU drew a wide tilted bark blade the original does not show (clipping the biased points puts the top-edge
// vertex at depth 165, UV (0.45, 0.72); the original's DP vertex there has 120.7, (0.389, 0.538)). Here every actor mesh batch is clipped like the
// original, in clip space of the camera that draws it (the side planes w ± x, w ± y are the frame's PrjXM/PrjXP/PrjYM/
// PrjYP planes), from the unbiased points (ActorDraw.Points), before the upload; faces with all outcodes zero pass through.
// Frontend: the clip is device-level execution of the frame camera's projection (the rows are the frontend's, interpolated
// between ticks); which faces a frame draws stays Core's (MeshTriangleOrder, culling).
using System.Collections.Generic;
using HP1.UEScript;

namespace HPEngine
{
    sealed unsafe partial class Renderer
    {
        readonly HashSet<uint> _meshFirst = new();   // first index of every actor mesh batch (SetActors)
        readonly Dictionary<uint, (uint first, uint count)> _clipped = new();   // batch first -> its clipped index range
        readonly Dictionary<int, float[]> _clipRows = new();   // frame (WorldFrame.Views index, −1 master) -> rows of its one view
        UEVector[] _dynP = System.Array.Empty<UEVector>();   // per actor mesh vertex: its unbiased frame point (ActorDraw.Points)
        int _clipV, _clipI;   // vertices/indices appended after the batches' own (_dynVCount, _dynICount) this frame
        readonly Dictionary<int, int> _clipSeen = new();   // frame -> number of views drawing it
        readonly List<(uint v, System.Numerics.Vector4 c)> _clipPoly = new(9), _clipNext = new(9);

        // Every actor mesh batch drawn in exactly one view, clipped with that view's rows. Canvas meshes (HUD pass, canvas
        // rows) and frames drawn in several views keep their triangles: those go to the GPU whole, as before.
        // ponytail: one view per frame; a frame drawn by two views (none known) would need a copy per view.
        void ClipMeshes()
        {
            _clipped.Clear(); _clipV = _clipI = 0;
            if (_meshFirst.Count == 0) return;
            var seen = _clipSeen; seen.Clear();
            for (int vi = 0; vi < _views.Count; vi++)
            {
                int f = vi < _frameOfView.Count ? _frameOfView[vi] : -1;
                seen[f] = seen.TryGetValue(f, out int n) ? n + 1 : 1;
                if (!_clipRows.TryGetValue(f, out float[] rows)) _clipRows[f] = rows = new float[20];
                if (vi == 0) System.Array.Copy(_rows, rows, 20); else RowsOf(_rows, _views[vi].M, rows);
            }
            foreach (var d in _actorDraws)
            {
                if (!_meshFirst.Contains(d.first) || d.actorId >= 0 && _canvasActors.Contains(d.actorId)) continue;
                if (!seen.TryGetValue(d.frameView, out int nv) || nv != 1) continue;
                float[] rows = _clipRows[d.frameView];
                if (Clip(rows, d.first, d.count, out uint first, out uint count)) _clipped[d.first] = (first, count);
            }
        }

        // The batch's triangles [first, first + count) with every face that has a vertex outside a side plane replaced by its
        // clipped fan; false — no face needed it (the batch keeps its range).
        // Original: Render.dll not exported: FUN_10b0d3c0 [HP1 0x10B0D3C0] (the face-batch callee of ?DrawLodMesh@URender@@QAEXPAUFSceneNode@@PAUFDynamicSprite@@PAVAActor@@ABVFCoords@@K@Z [HP1 0x10B0FF00] and ?DrawMesh@URender@@QAEXPAUFSceneNode@@PAUFDynamicSprite@@PAVAActor@@ABVFCoords@@K@Z [HP1 0x10B0E920]; outcode OR 0x10b0d723..0x10b0d738, plane 0x04 0x10b0d73e..0x10b0d967, fan Render.dll.c:22662)
        // Original: Render.dll not exported: FUN_10b0cda0 [HP2 0x10B0CDA0] (the same body; callee of DrawLodMesh [HP2 0x10B0F800]; plane 0x04 0x10b0d0f9..0x10b0d2e4, fan HP2 Render.dll.c:23028)
        bool Clip(float[] rows, uint first, uint count, out uint nfirst, out uint ncount)
        {
            nfirst = first; ncount = count;
            int start = _dynICount + _clipI;
            bool any = false;
            List<(uint v, System.Numerics.Vector4 c)> poly = _clipPoly, next = _clipNext;
            for (uint t = first; t + 2 < first + count; t += 3)
            {
                poly.Clear();
                int or = 0;
                for (int k = 0; k < 3; k++)
                {
                    uint vi = _dynI[t + k];
                    var c = ClipOf(rows, _dynP[vi]);
                    or |= Outcode(c);
                    poly.Add((vi, c));
                }
                if (or == 0)
                {
                    EnsureI(start + 3);
                    _dynI[start] = poly[0].v; _dynI[start + 1] = poly[1].v; _dynI[start + 2] = poly[2].v; start += 3;
                    continue;
                }
                any = true;
                // Planes in the original's order: 0x04 (w + x: PrjXM), 0x08 (w − x: PrjXP), 0x10 (w − y: PrjYM, clip +Y is the
                // frame top), 0x20 (w + y: PrjYP); only the planes some vertex is outside of.
                for (int p = 0; p < 4 && poly.Count > 0; p++)
                {
                    if ((or & (4 << p)) == 0) continue;
                    next.Clear();
                    for (int i = 0, prev = poly.Count - 1; i < poly.Count; prev = i, i++)
                    {
                        float dp = Dist(p, poly[prev].c), dc = Dist(p, poly[i].c);
                        // fcomp 0.0 / test ah, 1: the previous vertex is kept unless d < 0; an edge is split when d·d' < 0.
                        if (!(dp < 0f)) next.Add(poly[prev]);
                        if (dc * dp < 0f)
                        {
                            // New vertex = prev + (cur − prev)·(dp / (dp − dc)) over point, light, fog and UV (all fields here).
                            float s = dp / (dp - dc);
                            uint nv = (uint)(_dynVCount + _clipV);
                            EnsureV((int)nv + 1);
                            // The point from the unbiased frame points (the new vertex is projected afresh: unbiased RZ); the
                            // kept vertices keep their biased depth (MeshTriangleOrder.TwoSidedDepthScale).
                            UEVector a = _dynP[poly[prev].v], b = _dynP[poly[i].v];
                            var pt = new UEVector(a.x + (b.x - a.x) * s, a.y + (b.y - a.y) * s, a.z + (b.z - a.z) * s);
                            _dynV[nv] = Lerp(_dynV[poly[prev].v], _dynV[poly[i].v], s);
                            _dynV[nv].X = pt.x; _dynV[nv].Y = pt.y; _dynV[nv].Z = pt.z;
                            _dynP[nv] = pt;
                            _clipV++;
                            next.Add((nv, poly[prev].c + (poly[i].c - poly[prev].c) * s));
                        }
                    }
                    (poly, next) = (next, poly);
                }
                // Fan (0, i − 1, i), the batch's index order (the first three, then the previous triangle's first and last
                // with the next vertex). ponytail: a polygon of 1–2 vertices (a face touching a plane at a
                // vertex) is dropped; the original emits one triangle from stale pointers there — zero area on screen.
                for (int i = 2; i < poly.Count; i++)
                {
                    EnsureI(start + 3);
                    _dynI[start] = poly[0].v; _dynI[start + 1] = poly[i - 1].v; _dynI[start + 2] = poly[i].v; start += 3;
                }
            }
            if (!any) return false;
            nfirst = (uint)(_dynICount + _clipI);
            ncount = (uint)(start - (int)nfirst);
            _clipI = start - _dynICount;
            return true;
        }

        static System.Numerics.Vector4 ClipOf(float[] rows, UEVector v)
        {
            float x = v.x - rows[16], y = v.y - rows[17], z = v.z - rows[18];
            return new System.Numerics.Vector4(rows[0] * x + rows[1] * y + rows[2] * z + rows[3], rows[4] * x + rows[5] * y + rows[6] * z + rows[7],
                rows[8] * x + rows[9] * y + rows[10] * z + rows[11], rows[12] * x + rows[13] * y + rows[14] * z + rows[15]);
        }

        static float Dist(int plane, System.Numerics.Vector4 c) => plane switch { 0 => c.W + c.X, 1 => c.W - c.X, 2 => c.W - c.Y, _ => c.W + c.Y };

        // The outcode bits of DrawLodMesh: 0x04/0x08/0x10/0x20 when that plane's distance has its sign bit set (NaN too).
        static int Outcode(System.Numerics.Vector4 c)
        {
            static bool Neg(float v) => float.IsNaN(v) || System.BitConverter.SingleToInt32Bits(v) < 0;
            return (Neg(c.W + c.X) ? 4 : 0) | (Neg(c.W - c.X) ? 8 : 0) | (Neg(c.W - c.Y) ? 0x10 : 0) | (Neg(c.W + c.Y) ? 0x20 : 0);
        }

        static Vertex Lerp(in Vertex a, in Vertex b, float s) => new Vertex
        {
            X = a.X + (b.X - a.X) * s,
            Y = a.Y + (b.Y - a.Y) * s,
            Z = a.Z + (b.Z - a.Z) * s,
            U = a.U + (b.U - a.U) * s,
            V = a.V + (b.V - a.V) * s,
            U2 = a.U2 + (b.U2 - a.U2) * s,
            V2 = a.V2 + (b.V2 - a.V2) * s,
            R = a.R + (b.R - a.R) * s,
            G = a.G + (b.G - a.G) * s,
            B = a.B + (b.B - a.B) * s,
            U3 = a.U3 + (b.U3 - a.U3) * s,
            V3 = a.V3 + (b.V3 - a.V3) * s,
            FogR = a.FogR + (b.FogR - a.FogR) * s,
            FogG = a.FogG + (b.FogG - a.FogG) * s,
            FogB = a.FogB + (b.FogB - a.FogB) * s,
            A = a.A + (b.A - a.A) * s,
        };

        void EnsureV(int n)
        {
            if (_dynV.Length >= n) return;
            System.Array.Resize(ref _dynV, System.Math.Max(n, _dynV.Length * 2));
            System.Array.Resize(ref _dynP, _dynV.Length);
        }
        void EnsureI(int n) { if (_dynI.Length < n) System.Array.Resize(ref _dynI, System.Math.Max(n, _dynI.Length * 2)); }
    }
}
