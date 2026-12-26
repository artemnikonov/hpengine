// HP3 (UE2) terrain frame output: ATerrainInfo::Render's FRenderInterface calls (the frame contract UE2RenderList), ported
// from the HP3 Engine.dll disassembly of 0x10530430..0x10531db1 read with the Ghidra decompile of the same range.
// Game path only (GIsEditor = 0): the editor's hit proxies, StaticLight and the selected-layer / tool overlays are not
// here; the wireframe path (RendMap 1) is refused loudly (not ported). The GStats counters the
// body bumps are not frame data and are not kept.
// Judge: tools/hp3/terrain_draw_judge.py (the real body under unicorn with a recording FRenderInterface); the projector
// block [0x10531333..0x105317bd] and the batch draw: tools/hp3/projector_terrain_judge.py (R ops).
using System;
using System.Collections.Generic;
using HP1.UEScript;
using HP1.UEScript.Render;

namespace HP1.Core
{
    public static class UE2TerrainDraw
    {
        static readonly float[] Identity = { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1 };   // FMatrix::Identity

        // One pass of one visible sector (a 0x34-byte record in GMem).
        sealed class Rec
        {
            public int Field0;                  // +0x00: 0 for a sector's first pass, the pass index for a method-2 pass, else 1
            public int NumLayers;               // +0x04: the pass combination's layer count
            public UE2TerrainPass Pass;         // +0x08
            public int Stream;                  // +0x0c: the sector's vertex stream (an address in VertexStreams: index order)
            public float Distance;              // +0x10: |sector centre - view origin|
            public readonly UE2TerrainDynamicLight[] Lights = new UE2TerrainDynamicLight[8];   // +0x14
        }

        // Original: Engine.dll ?Render@ATerrainInfo@@QAEXPAVFLevelSceneNode@@PAVFRenderInterface@@PAVFVisibilityInterface@@PAPAVFDynamicLight@@HPAPAUFProjectorRenderInfo@@H@Z [HP3 0x10530430]
        public static void Render(UE2TerrainRenderData t, UE2TerrainDevice dev, UE2TerrainView v, UE2RenderList ri)
        {
            if (t.TerrainMap == null) return;                                            // +0x3fc
            if (v.HitTesting) throw new NotSupportedException("terrain Render: viewport hit testing (+0x160, editor) not ported");
            UE2TerrainRender.CheckComputeDataOnLoad(t, dev);
            ri.PushState();
            ri.SetTransform(0, Identity);                                                // [0x105304a7]
            if (v.RendMap == 1) throw new NotSupportedException("terrain Render: wireframe path (RendMap 1) not ported");
            if (t.CollapsedLayers != null && v.Viewport74_6C) { RenderCollapsed(t, v, ri); ri.PopState(); return; }

            // visible sectors [0x105308e2]
            var visible = UE2TickScratch.List<int>();
            int numRecs = 0;
            for (int k = 0; k < t.Sectors.Length; k++)
            {
                var s = t.Sectors[k];
                if (v.IsVisible != null && !v.IsVisible(s)) continue;
                visible.Add(k);
                numRecs += s.Passes.Count;
            }

            // the projector render infos [0x1053097a..0x10530bf0]: per info (its Projector asserted, line 0xc4e) the
            // projector's Box (+0x4d4) TransformBy(ToHeightmap), appFloor of its x / y bounds divided (idiv) by
            // TerrainSectorSize; every sector in range whose Box intersects the projector's gets a new index buffer at the
            // head of its list (GMem, per sector index), the bounds made sector-relative and clamped to 0 .. Quads - 1
            var dyn = new List<ProjectorIndexBuffer>[t.Sectors.Length];
            foreach (var info in v.Projectors)
            {
                UE2Projector p = info.Projector ?? throw new InvalidOperationException("ATerrainInfo::Render: a projector render info without a Projector (the original fails an assertion, line 0xc4e)");
                FBox hb = UE2Math.TransformBy(p.Box, t.ToHeightmap);   // Core ?TransformBy@FBox@@QBE?AV1@ABVFCoords@@@Z
                int x0 = UE2Math.Floor(hb.Min.x), x1 = UE2Math.Floor(hb.Max.x), y0 = UE2Math.Floor(hb.Min.y), y1 = UE2Math.Floor(hb.Max.y);
                int ss = t.TerrainSectorSize;
                for (int sy = y0 / ss; sy <= y1 / ss; sy++)
                {
                    if (sy < 0 || sy >= t.SectorsY) continue;
                    for (int sx = x0 / ss; sx <= x1 / ss; sx++)
                    {
                        if (sx < 0 || sx >= t.SectorsX) continue;
                        int k = t.SectorsX * sy + sx;
                        var sec = t.Sectors[k];
                        if (!UE2Math.Intersect(sec.Box, p.Box)) continue;
                        static int Clamp(int c, int hi) => c < 0 ? 0 : (c < hi ? c : hi);
                        (dyn[k] ??= new()).Add(new ProjectorIndexBuffer
                        {
                            Sector = sec,
                            Info = info,
                            MinX = Clamp(x0 - ss * sx, sec.QuadsX - 1),
                            MinY = Clamp(y0 - ss * sy, sec.QuadsY - 1),
                            MaxX = Clamp(x1 - ss * sx, sec.QuadsX - 1),
                            MaxY = Clamp(y1 - ss * sy, sec.QuadsY - 1),
                        });
                    }
                }
            }

            // one record per pass [0x10530c0f]
            var recs = new List<Rec>(numRecs);
            foreach (int k in visible)
            {
                var s = t.Sectors[k];
                double dx = (double)s.Center.x - v.ViewOrigin.x, dy = (double)s.Center.y - v.ViewOrigin.y, dz = (double)s.Center.z - v.ViewOrigin.z;
                float dist = (float)Math.Sqrt((dy * dy + dz * dz) + dx * dx);         // [0x10530c35..0x10530c7e]
                var lights = new UE2TerrainDynamicLight[8];
                int n = 0;
                foreach (var l in v.Lights)                                              // [0x10530ca6]
                {
                    if (l.Int34 == 0 && l.Int38 == 0) continue;
                    // Original: Core.dll ?ExpandBy@FBox@@QBE?AV1@M@Z [HP3 0x10105f60]   Min - W, W + Max, IsValid = 1
                    UEVector mn = new(s.Box.Min.x - l.Radius, s.Box.Min.y - l.Radius, s.Box.Min.z - l.Radius);
                    UEVector mx = new(l.Radius + s.Box.Max.x, l.Radius + s.Box.Max.y, l.Radius + s.Box.Max.z);
                    // `fcomp; test ah,1` (skip below Min) and `test ah,0x41; jp` (skip above Max); unordered skips
                    if (!(l.Position.x >= mn.x && l.Position.x <= mx.x && l.Position.y >= mn.y && l.Position.y <= mx.y
                          && l.Position.z >= mn.z && l.Position.z <= mx.z)) continue;
                    lights[n++] = l;
                    if (n > 7) break;
                }
                for (int p = 0; p < s.Passes.Count; p++)
                {
                    var pass = s.Passes[p];
                    var comb = t.RenderCombinations[pass.RenderCombinationNum];
                    var r = new Rec
                    {
                        Field0 = p == 0 || comb.RenderMethod == 2 ? p : 1,                 // [0x10530d49..0x10530d71]
                        NumLayers = comb.Layers.Length,
                        Pass = pass,
                        Stream = s.StreamIndex,
                        Distance = dist,
                    };
                    Array.Copy(lights, r.Lights, 8);
                    recs.Add(r);
                }
            }
            Sort(recs);                                                                  // [0x10530df3] -> 0x105265f0

            // batches [0x10530e30]
            for (int i = 0; i < recs.Count; i++)
            {
                var batch = new List<Rec> { recs[i] };
                int min = int.MaxValue, max = 0, prims = 0;
                if (recs[i].Pass.MinIndex < min) min = recs[i].Pass.MinIndex;
                if (recs[i].Pass.MaxIndex > max) max = recs[i].Pass.MaxIndex;
                prims += recs[i].Pass.NumTriangles;
                if (dev.Caps.HardwareTL != 0)                                            // GetRenderCaps()+0x8 [0x10530ee8]
                    for (int j = i + 1; j < recs.Count; j++)
                    {
                        Rec a = recs[i], b = recs[j];
                        if (a.Field0 != b.Field0 || a.Stream != b.Stream || a.Pass.RenderCombinationNum != b.Pass.RenderCombinationNum) break;
                        bool same = true;
                        for (int k = 0; k < 8; k++) if (a.Lights[k] != b.Lights[k]) { same = false; break; }
                        if (!same) break;
                        batch.Add(b);
                        if (b.Pass.MinIndex < min) min = b.Pass.MinIndex;
                        if (max < b.Pass.MaxIndex) max = b.Pass.MaxIndex;
                        prims += b.Pass.NumTriangles;
                        i = j;
                    }
                Rec last = recs[i];
                var comb = t.RenderCombinations[last.Pass.RenderCombinationNum];
                ri.SetVertexStreams(0, new[] { Stream(t.VertexStreams[last.Stream]) });
                // Original: not exported FUN_10526140 [HP3 0x10526140] (vtable 0x1067c170 slot 3, GetContents): each pass's
                // indices in batch order; GetSize [0x105260e0] = 2 * their count.
                var idx = UE2TickScratch.List<ushort>();   // copied into the frame's array
                foreach (var r in batch) idx.AddRange(r.Pass.Indices);
                ushort[] indices = UE2FrameRecycle.FrameUShorts(idx.Count, false);
                idx.CopyTo(indices);
                ri.SetDynamicIndexBuffer(new UE2IndexBuffer { Owner = batch, Kind = "TerrainPassIndexBuffer", Indices = indices }, 0);
                var mat = new UE2TerrainMaterial
                {
                    FirstPass = last.Field0 == 0,
                    RenderMethod = (byte)comb.RenderMethod,
                    Layers = new UE2TerrainMaterialLayer[comb.Layers.Length],
                };
                for (int k = 0; k < comb.Layers.Length; k++)                             // [0x105310e1]
                {
                    var L = t.Layers[comb.Layers[k]];
                    mat.Layers[k] = new UE2TerrainMaterialLayer
                    {
                        Texture = L.Texture,
                        AlphaWeight = comb.RenderMethod switch
                        {
                            0 => L.LayerWeightMap,
                            1 => k == 0 ? comb.CombinedWeightMaps : null,
                            2 => L.AlphaMap,
                            _ => throw new NotSupportedException($"terrain Render: render method {comb.RenderMethod} leaves the alpha unwritten"),
                        },
                        TextureMatrix = (float[])L.TerrainMatrix.Clone(),
                    };
                }
                if (v.RendMap == 7)                                                      // [0x1053119b]
                {
                    ri.EnableLighting(true, true, true, null, true, new FSphere4(0, 0, 0, -1));
                    ri.SetMaterial(mat);
                }
                else if (v.RendMap == 6)
                {
                    ri.EnableLighting(false, false, false, null, false, new FSphere4(0, 0, 0, 0));
                    ri.SetMaterial(mat);
                }
                else
                {
                    ri.EnableLighting(true, true, true, null, false, new FSphere4(0, 0, 0, -1));
                    ri.SetMaterial(mat);
                }
                for (int k = 0; k < 8; k++) ri.SetLight(k, last.Lights[k]?.Light, 1f); // [0x105312c8]
                ri.DrawPrimitive(0, UE2RenderList.DynamicIndexBase, prims, min, max);
            }

            // projectors [0x10531333..0x105317bd] (appUnwindf "ATerrainInfo::Render::RenderProjectors"): not in a wire view and
            // with ShowFlags 0x20000000, per visible sector
            bool wire = UE2ViewportModes.IsWire(true, v.EngineFlag60, v.RendMap);
            if (!wire && (v.ShowFlags & 0x20000000) != 0)
            {
                foreach (int k in visible)
                {
                    var s = t.Sectors[k];
                    // its attached infos (+0x84 / +0x88) inside PushState / PopState: one whose RenderInfo->Render(Level.TimeSeconds)
                    // [FUN_10416580] says expired is freed and removed (the index stays); a live one goes to the scene node's
                    // projector batches (UE2ProjectorBatches.Add), drawn by RenderLevel
                    if (s.Projectors.Count != 0)
                    {
                        if (v.ProjectorBatches == null || v.Time == null) throw new NotSupportedException("ATerrainInfo::Render: sector projectors without the scene node's projector batch list or Level.TimeSeconds");
                        double time = v.Time();                                  // fld dword [Level +0x488]; fstp qword
                        ri.PushState();
                        for (int i = 0; i < s.Projectors.Count;)
                        {
                            var info = s.Projectors[i];
                            if (!info.RenderInfo.Render(time, v.EngineRenders)) { s.Projectors.RemoveAt(i); continue; }
                            v.ProjectorBatches.Add(info.RenderInfo, info.Material, info.Int2C, new UE2ProjectorBatch.TerrainItem(info));
                            i++;
                        }
                        ri.PopState();
                    }
                    // this frame's infos [0x1053167d], the list head first, inside PushState / PopState: EnableLighting all off
                    // with the sphere (0,0,0,0); SetMaterial(the info's GetMaterial(this, null)); the sector's stream; the index
                    // buffer (base 0); DrawPrimitive when its contents made a triangle
                    var l = dyn[k];
                    if (l == null) continue;
                    ri.PushState();
                    for (int j = l.Count - 1; j >= 0; j--)
                    {
                        var ib = l[j];
                        ri.EnableLighting(false, false, false, null, false, new FSphere4(0, 0, 0, 0));
                        ri.SetMaterial(ib.Info.GetMaterial(null, ri.Binder), ib.Info.InterpOwner);
                        ri.SetVertexStreams(0, new[] { Stream(t.VertexStreams[s.StreamIndex]) });
                        ri.SetDynamicIndexBuffer(new UE2IndexBuffer { Owner = ib, Kind = "TerrainProjectorIndexBuffer", Indices = ib.Contents(t), Revision = 1 }, 0);
                        if (ib.NumPrims != 0) ri.DrawPrimitive(0, UE2RenderList.DynamicIndexBase, ib.NumPrims, ib.MinIndex, ib.MaxIndex);
                    }
                    ri.PopState();
                }
            }
            ri.PopState();                                                               // [0x10531b25]
        }

        // A projector's index buffer over one sector (0x2c bytes, GMem, vtable 0x1067c1a0): Sector +0x4, Info +0x8, the next
        // +0xc, the quad bounds +0x10..+0x1c, NumPrims +0x20 (0), MinIndex +0x24 (0xffff), MaxIndex +0x28 (0).
        // Original: Engine.dll not exported: FUN_105263d0 [HP3 0x105263d0] (vtable +0x0, GetCacheId: 0)
        // Original: Engine.dll not exported: FUN_105263f0 [HP3 0x105263f0] (vtable +0x4, GetRevision: 1)
        // Original: Engine.dll not exported: FUN_10526410 [HP3 0x10526410] (vtable +0x8, GetSize: quads * 12; the tail the
        //   contents leave unwritten (dropped triangles) is not drawn and is not kept here)
        // Original: Engine.dll not exported: FUN_10526440 [HP3 0x10526440] (vtable +0x10, GetIndexSize: 2)
        sealed class ProjectorIndexBuffer
        {
            public UE2TerrainSectorState Sector;
            public UE2ProjectorRenderInfo Info;
            public int MinX, MinY, MaxX, MaxY;
            public int NumPrims, MinIndex = 0xffff, MaxIndex;

            // Original: Engine.dll not exported: FUN_1052ba30 [HP3 0x1052ba30] (vtable +0xc, GetContents)
            // Per quad (y outer, x inner) of the sector's vertex rows (QuadsX + 1 wide, from FirstVertex +0x94): the outcodes
            // [FUN_10523560] of its four heightmap vertices against the info's planes (+0xbc); with the quad's EdgeTurnBitmap bit
            // (i00, i01, i10) and (i01, i11, i10), else (i00, i01, i11) and (i00, i11, i10) (Inverted is not read), each dropped
            // when its three outcodes share a plane bit; a kept one counts in NumPrims, MinIndex takes the lower of i00 (i10
            // for the turned quad's second) and MaxIndex the higher of i01 (i11 for the second triangles).
            public ushort[] Contents(UE2TerrainRenderData t)
            {
                var r = UE2TickScratch.List<ushort>();   // copied into the frame's array
                var s = Sector;
                int hx = t.HeightmapX, W = s.QuadsX + 1;
                FPlane[] pl = Info.FrustumPlanes;
                for (int y = MinY; y <= MaxY; y++)
                    for (int x = MinX; x <= MaxX; x++)
                    {
                        int i00 = W * y + s.FirstVertex + x, i11 = (y + 1) * W + s.FirstVertex + x + 1, i10 = i00 + 1, i01 = i11 - 1;
                        int g = (s.OffsetY + y) * hx + s.OffsetX + x;
                        int o00 = UE2ProjectorAttach.Outcode(pl, t.Vertices[g]), o10 = UE2ProjectorAttach.Outcode(pl, t.Vertices[g + 1]);
                        int o11 = UE2ProjectorAttach.Outcode(pl, t.Vertices[g + hx + 1]), o01 = UE2ProjectorAttach.Outcode(pl, t.Vertices[g + hx]);
                        bool turn = (t.EdgeTurnBitmap[g >> 5] & (1u << (g & 31))) != 0;
                        if (turn)
                        {
                            if (Keep(o00, o01, o10)) Tri(r, i00, i01, i10, i00, i01);
                            if (Keep(o01, o11, o10)) Tri(r, i01, i11, i10, i10, i11);
                        }
                        else
                        {
                            if (Keep(o00, o01, o11)) Tri(r, i00, i01, i11, i00, i11);
                            if (Keep(o00, o11, o10)) Tri(r, i00, i11, i10, i00, i11);
                        }
                    }
                ushort[] o = UE2FrameRecycle.FrameUShorts(r.Count, false);
                r.CopyTo(o);
                return o;
            }

            static bool Keep(int a, int b, int c) => (a & b & c & 0x3f) == 0;

            void Tri(List<ushort> r, int a, int b, int c, int lo, int hi)
            {
                r.Add((ushort)a); r.Add((ushort)b); r.Add((ushort)c);
                NumPrims++;
                if (lo < MinIndex) MinIndex = lo;
                if (hi > MaxIndex) MaxIndex = hi;
            }
        }

        // Path B [0x10530783]: CollapsedLayers set and viewport +0x74 -> +0x6c: each visible sector with triangles drawn
        // whole with the collapsed texture.
        static void RenderCollapsed(UE2TerrainRenderData t, UE2TerrainView v, UE2RenderList ri)
        {
            foreach (var s in t.Sectors)
            {
                if (v.IsVisible != null && !v.IsVisible(s)) continue;
                if (s.NumTriangles == 0) continue;
                ri.SetVertexStreams(0, new[] { Stream(t.VertexStreams[s.StreamIndex]) });
                ri.EnableLighting(false, false, false, null, false, new FSphere4(0, 0, 0, 0));
                ri.SetMaterial(t.CollapsedLayers);
                ri.SetIndexBuffer(new UE2IndexBuffer { Owner = s, Kind = "TerrainSectorIndexBuffer", Indices = s.Indices.ToArray() }, 0);
                ri.DrawPrimitive(0, 0, s.NumTriangles, s.MinIndex, s.MaxIndex);
            }
        }

        // The sector stream as the device asks it: FTerrainVertexStream, vtable 0x10656878 (constructor FUN_1052daa0 [HP3
        // 0x1052daa0], thunk 0x1030c1c1, called by GenerateTriangles 0x1052dca1: cache id +0x14 = GMakeCacheIDIndex * 0x100
        // + 0xe1, made once per stream object: the object is the key here).
        // Original: Engine.dll not exported: FUN_10368aa0 [HP3 0x10368aa0] (vtable +0x0, GetCacheId: +0x14)
        // Original: Engine.dll not exported: FUN_10368ac0 [HP3 0x10368ac0] (vtable +0x4, GetRevision: +0x1c)
        // Original: Engine.dll not exported: FUN_10368ae0 [HP3 0x10368ae0] (vtable +0xc, GetSize: Num * 0x24)
        // Original: Engine.dll not exported: FUN_10368b20 [HP3 0x10368b20] (vtable +0x18, GetComponents: (1,0)(1,1)(4,2)(2,4), 4)
        // Original: Engine.dll not exported: FUN_10368b70 [HP3 0x10368b70] (vtable +0x1c, GetStreamData: the vertices, Num * 0x24 bytes)
        // A new interface object per revision (the frame file keys identity); Data stays null (the cached path reads Upload).
        static readonly UE2VertexComponent[] TerrainComponents = { new(1, 0), new(1, 1), new(4, 2), new(2, 4) };
        static UE2VertexStream Stream(UE2TerrainVertexStream vs)
        {
            if (vs.Interface is { } i && i.Revision == vs.Revision) return i;
            var d = new float[vs.Vertices.Count * 9];
            for (int k = 0; k < vs.Vertices.Count; k++)
            {
                var v = vs.Vertices[k]; int o = k * 9;
                d[o] = v.Position.x; d[o + 1] = v.Position.y; d[o + 2] = v.Position.z;
                d[o + 3] = v.Normal.x; d[o + 4] = v.Normal.y; d[o + 5] = v.Normal.z;
                d[o + 6] = BitConverter.UInt32BitsToSingle(v.Color); d[o + 7] = v.U; d[o + 8] = v.V;
            }
            return vs.Interface = new UE2VertexStream
            {
                Owner = vs,
                Kind = "TerrainVertexStream",
                Stride = 0x24,
                Components = TerrainComponents,
                CacheId = vs,
                Revision = vs.Revision,
                CacheSize = vs.Vertices.Count * 0x24,
                Upload = d,
            };
        }

        // Original: not exported FUN_105265f0 [HP3 0x105265f0] (thunk 0x1030527c): the records' in-place sort. Quicksort
        // with an explicit stack: middle element swapped to the front, both scans, the smaller half continued, the larger
        // pushed; ranges of 8 or fewer by selection of the maximum to the end.
        static void Sort(List<Rec> a)
        {
            if (a.Count < 2) return;
            void Swap(int i, int j) { (a[i], a[j]) = (a[j], a[i]); }
            var stack = new List<(int Lo, int Hi)> { (0, a.Count - 1) };
            int top = 0;
            while (top >= 0)
            {
                var (lo, hi) = stack[top];
                while (true)
                {
                    int count = hi - lo + 1;
                    if (count <= 8)
                    {
                        while (hi > lo)                                                  // [0x1052684d]
                        {
                            int m = lo;
                            for (int i = lo + 1; i <= hi; i++) if (Compare(a[i], a[m]) > 0) m = i;
                            Swap(m, hi); hi--;
                        }
                        break;
                    }
                    Swap(lo + count / 2, lo);                                            // [0x10526670]
                    int inMin = lo, inMax = hi + 1;
                    while (true)
                    {
                        while (++inMin <= hi && Compare(a[inMin], a[lo]) <= 0) { }
                        while (--inMax > lo && Compare(a[inMax], a[lo]) >= 0) { }
                        if (inMin > inMax) break;
                        Swap(inMin, inMax);
                    }
                    Swap(lo, inMax);
                    if (inMax - 1 - lo >= hi - inMin)                                     // [0x105267d7]
                    {
                        if (lo + 1 < inMax) Push(stack, ref top, lo, inMax - 1);
                        if (hi > inMin) { lo = inMin; continue; }
                    }
                    else
                    {
                        if (hi > inMin) Push(stack, ref top, inMin, hi);
                        if (lo + 1 < inMax) { hi = inMax - 1; continue; }
                    }
                    break;
                }
                top--;
            }
        }

        static void Push(List<(int, int)> stack, ref int top, int lo, int hi)
        {
            if (top < stack.Count) stack[top] = (lo, hi); else stack.Add((lo, hi));
            top++;
        }

        // The sort's comparison [0x105266b3..0x105266fa]: stream address (unsigned), field 0 (a - b), layer count (b - a),
        // combination (signed), then _ftol2(a.Distance - b.Distance).
        static int Compare(Rec a, Rec b)
        {
            if (a.Stream != b.Stream) return a.Stream > b.Stream ? 1 : -1;
            if (a.Field0 != b.Field0) return a.Field0 - b.Field0;
            if (a.NumLayers != b.NumLayers) return b.NumLayers - a.NumLayers;
            int ca = a.Pass.RenderCombinationNum, cb = b.Pass.RenderCombinationNum;
            if (ca != cb) return ca > cb ? 1 : -1;
            return UE2Math.Ftol((double)a.Distance - b.Distance);
        }
    }
}
