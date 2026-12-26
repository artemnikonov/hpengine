// HP3 (UE2) terrain decoration draw: ATerrainInfo::RenderDecorations, from the HP3 Engine.dll disassembly [0x10532490..
// 0x1053306b] (decompile read alongside). Over UpdateDecorations' blocks (UE2TerrainRender.DecoLayerData): the sectors sorted
// by distance (layer 0's DrawOrder), each sector whose box (grown by the largest decoration) is visible, per layer: the
// block's sphere test, every instance's distance / fade written back into its DecoInfo (TempScale.X = fade or -1, TempScale.Y
// = distance, Distance = ftol(distance) << 19 | its index), the sector's directional lights (LitDirectional), the layer's
// static mesh streams, and per mesh section the ColorModifier around its material, the instances sorted in place by that key
// (the layer's DrawOrder) and one transform / global colour (alpha scaled by the fade) / DrawPrimitive per instance.
// Judge: tools/hp3/terrain_draw_judge.py (the real body under unicorn with a recording FRenderInterface).
using System;
using System.Collections.Generic;
using HP1.Core;

namespace HP1.UEScript.Render
{
    // What RenderDecorations reads outside the terrain.
    public sealed class UE2DecoDrawView
    {
        public UEVector ViewOrigin;                   // scene node +0x194
        public bool IsWire;                           // UViewport::IsWire (viewport +4)
        public int RendMap;                           // viewport actor +0x5d0
        public bool IsSoftwareRendering;              // terrain XLevel (+0xa0) vtable +0xe4
        public Func<FBox, bool> IsVisible;            // FVisibilityInterface vtable +0x8 (the caller's zone entry)
        public Func<int, UE2SmMesh> Mesh;             // a layer's StaticMesh (+0x10, the package's raw reference) as its data
        public Func<int, byte> LightEffect;           // a sector LightInfos actor (raw reference): its byte +0x30 (LightEffect)
        public Func<int, UE2SmLight> NewLight;        // ??0FDynamicLight@@QAE@PAVAActor@@@Z on that actor: the SetLight view
    }

    public static class UE2TerrainDecorations
    {
        // Statics 0x109522cc (a transient UColorModifier) and 0x109522c8 (a transient UShader, Wireframe set), made on first use.
        static UEMaterialNode _colorModifier, _wireShader;
        public static void ResetStatics() { _colorModifier = _wireShader = null; }

        static readonly float DirectionalGrey = BitConverter.Int32BitsToSingle(0x3f126e98);   // [0x1053293c..0x10532971]

        // Original: Engine.dll ?RenderDecorations@ATerrainInfo@@QAEXPAVFLevelSceneNode@@PAVFRenderInterface@@PAVFVisibilityInterface@@@Z [HP3 0x10532490]
        // Original: Core.dll ?GetExtent@FBox@@QBE?AVFVector@@XZ [HP3 0x10106040]
        // Original: Core.dll ?GetMax@FRangeVector@@QBE?AVFVector@@XZ [HP3 0x1010c9f0]
        // Original: Core.dll ?GetMax@FVector@@QBEMXZ [HP3 0x1010b940]
        // Original: Core.dll ?ExpandBy@FBox@@QBE?AV1@M@Z [HP3 0x10105f60]
        // The editor's GIsEditor / +0x35c test and the GStats counters (+= at 0x10533044..) are not carried.
        public static void Render(UE2TerrainRenderData t, UE2TerrainDevice dev, UE2DecoDrawView v, UE2RenderList ri)
        {
            if (t.TerrainMap == null || t.NumDecoLayers == 0) return;                       // [0x105324b2..0x105324d2]
            UE2TerrainRender.CheckComputeDataOnLoad(t, dev);                                // [0x105324f2]
            // [0x10532504..0x10532576]: the largest Max(Extent of the mesh box) * Max(ScaleMultiplier maxima) over the layers
            float grow = 0f;
            for (int l = 0; l < t.NumDecoLayers; l++)
            {
                var d = t.DecoLayers[l];
                if (d.StaticMesh == 0) continue;
                FBox mb = v.Mesh(d.StaticMesh).Data.BoundingBox;
                var ext = new UEVector((float)((mb.Max.x - mb.Min.x) * 0.5f), (float)((mb.Max.y - mb.Min.y) * 0.5f), (float)((mb.Max.z - mb.Min.z) * 0.5f));
                var sm = new UEVector(RMax(d.ScaleMultiplier.X), RMax(d.ScaleMultiplier.Y), RMax(d.ScaleMultiplier.Z));
                double p = (double)VMax(sm) * VMax(ext);
                if (grow < p) grow = (float)p;
            }
            // [0x10532578..0x1053260b]: key = ftol(distance to the sector's (layer 0 block) Location) << 16 + index
            int n = t.Sectors.Length;
            var keys = new int[n];
            for (int i = n - 1; i >= 0; i--)
                keys[i] = unchecked((UE2Math.Ftol(Dist(t.DecoLayerData[0][i].Location, v.ViewOrigin)) << 16) + i);
            byte order0 = t.DecoLayers[0].DrawOrder;
            if (order0 != 0) Sort(keys, k => k, order0 != 2 ? 1 : -1);                      // FUN_10526a80 [0x10532636]
            for (int i = n - 1; i >= 0; i--) keys[i] &= 0xffff;                              // [0x10532650]
            bool software = v.IsSoftwareRendering;                                           // [0x10532664]
            for (int k = n - 1; k >= 0; k--)
            {
                int si = keys[k];
                var s = t.Sectors[si];
                FBox box = s.Box;                                                            // [0x105326a1..0x105326ca]
                box = new FBox { Min = new UEVector(box.Min.x - grow, box.Min.y - grow, box.Min.z - grow), Max = new UEVector(grow + box.Max.x, grow + box.Max.y, grow + box.Max.z), IsValid = 1 };
                if (!v.IsVisible(box)) continue;                                             // [0x105326d8]
                for (int l = 0; l < t.NumDecoLayers; l++)
                {
                    var d = t.DecoLayers[l];
                    if (d.StaticMesh == 0 || d.ShowOnTerrain == 0) continue;
                    if (software && !d.DisplayInSoftwareMode) continue;
                    var blk = t.DecoLayerData[l][si];
                    var list = blk.DecoInfo;
                    int count = list.Count;
                    if (count == 0) continue;
                    // [0x10532766..0x105327d8]: drawn unless |Location - origin|^2 > (Radius + FadeoutRadius.Max + grow)^2
                    double dx = (double)blk.Location.x - v.ViewOrigin.x, dy = (double)blk.Location.y - v.ViewOrigin.y, dz = (double)blk.Location.z - v.ViewOrigin.z;
                    double r = (double)blk.Radius + d.FadeoutRadius.Max + grow;
                    if (r * r < dz * dz + dy * dy + dx * dx) continue;
                    // [0x105327de..0x10532800]: 1 / (Max - Min), 1.0 when that is 0
                    float inv = 1f;
                    double span = (double)d.FadeoutRadius.Max - d.FadeoutRadius.Min;
                    if (span != 0.0) inv = (float)(1.0 / span);
                    int visible = 0;
                    for (int i = 0; i < count; i++)                                          // [0x10532810..0x105328da]
                    {
                        var di = list[i];
                        float dist = (float)Dist(di.Location, v.ViewOrigin);
                        di.TempScale.y = dist;
                        if (!(dist <= d.FadeoutRadius.Max)) { di.TempScale.x = -1f; list[i] = di; continue; }
                        float fade = dist <= d.FadeoutRadius.Min ? 1f : (float)(1.0 - ((double)dist - d.FadeoutRadius.Min) * inv);
                        di.TempScale.x = fade;
                        di.Distance = unchecked((UE2Math.Ftol(dist) << 19) | (di.Distance & 0xffff));
                        list[i] = di;
                        visible++;
                    }
                    if (visible == 0) continue;
                    if (d.LitDirectional != 0)                                               // [0x10532904..0x105329b5]
                    {
                        int slot = 0;
                        foreach (var li in s.LightInfos)
                        {
                            if (v.LightEffect(li.Object00) != 0x13) continue;
                            UE2SmLight light = v.NewLight(li.Object00);
                            light.R = light.G = light.B = DirectionalGrey;                   // +0x8..+0x10 (+0x14 = 1.0)
                            ri.SetLight(slot++, light, 1f);
                        }
                        for (; slot < 8; slot++) ri.SetLight(slot, null, 1f);
                    }
                    bool lit = d.LitDirectional != 0 && !v.IsWire;                           // [0x105329ba..0x10532a57]
                    ri.EnableLighting(lit, false, true, null, v.RendMap == 7, new FSphere4(0, 0, 0, 0));
                    UE2SmMesh mesh = v.Mesh(d.StaticMesh);
                    ri.SetVertexStreams(0, UE2StaticMeshDraw.VertexAndUVStreams(mesh));      // [0x10532a5a..0x10532ab7]
                    ri.SetIndexBuffer(UE2StaticMeshDraw.MeshIndexBuffer(mesh), 0);           // [0x10532ac7]
                    var secs = mesh.Data.Sections;
                    for (int sx = 0; sx < secs.Length; sx++)
                    {
                        FStaticMeshSection sec = secs[sx];
                        // [0x10532aee..0x10532b24]: Materials[i].Material; None: Level +0x598's vtable +0xa0 (not ported)
                        UEMaterialNode mat = sx < mesh.Materials.Length ? mesh.Materials[sx] : throw new NotSupportedException($"RenderDecorations: section {sx} past the mesh's Materials array");
                        if (mat is null) throw new NotSupportedException("RenderDecorations: a decoration mesh section without a material (Level +0x598 vtable +0xa0 [0x10532b24] not ported)");
                        if (sec.Word10 == 0) continue;
                        _colorModifier ??= UE2BspLightPass.ClassDefaults("ColorModifier");
                        if (v.IsWire)
                        {
                            if (_wireShader is null) { _wireShader = UE2BspLightPass.ClassDefaults("Shader"); _wireShader.V["Wireframe"] = 1; }
                            _colorModifier.R["Material"] = _wireShader;
                        }
                        else _colorModifier.R["Material"] = mat;
                        ri.SetMaterial(_colorModifier);                                      // [0x10532c8a]
                        if (d.DrawOrder != 0) Sort(list, x => x.Distance, d.DrawOrder == 2 ? 1 : -1);   // FUN_10526c60 [0x10532ce4]
                        for (int i = 0; i < count; i++)                                      // [0x10532cf3..0x10533009]
                        {
                            var di = list[i];
                            if (!(di.TempScale.x >= 0f)) continue;
                            // S(Scale) * FRotationMatrix(Rotation) * T(Location), Core's FMatrix::operator*
                            // (the factors and the product are the tick's: SetTransform copies the product)
                            float[] m = UE2Math.MatMul(UE2Math.MatMul(UEHp3Matrix.Set(UE2TickScratch.M16(), di.Scale.x, 0, 0, 0, 0, di.Scale.y, 0, 0, 0, 0, di.Scale.z, 0, 0, 0, 0, 1),
                                UE2Math.RotationMatrix(di.Rotation, UE2TickScratch.M16()), UE2TickScratch.M16()), UE2Math.TranslationMatrix(di.Location.x, di.Location.y, di.Location.z, UE2TickScratch.M16()), UE2TickScratch.M16());
                            ri.SetTransform(0, m);
                            // [0x10532f91..0x10532fbb]: alpha = ftol(float(A) * fade)
                            byte a = unchecked((byte)UE2Math.Ftol((double)(int)(di.Color >> 24) * di.TempScale.x));
                            ri.SetGlobalColor((di.Color & 0x00ffffffu) | ((uint)a << 24));
                            ri.DrawPrimitive(sec.Int04 != 0 ? 1 : 0, sec.Word08, sec.Word10, sec.Word0A, sec.Word0C);
                        }
                    }
                }
            }
        }

        // appSqrt((dz^2 + dy^2) + dx^2) at PC53, the differences of the floats
        static double Dist(UEVector p, UEVector o)
        {
            double dx = (double)p.x - o.x, dy = (double)p.y - o.y, dz = (double)p.z - o.z;
            return Math.Sqrt(dz * dz + dy * dy + dx * dx);
        }
        static float RMax(in FRange r) => r.Max <= r.Min ? r.Min : r.Max;
        static float VMax(UEVector v) { float m = v.y <= v.x ? v.x : v.y; return m < v.z ? v.z : m; }

        // Original: Engine.dll not exported: FUN_10526a80 [HP3 0x10526a80] (thunk 0x10304d31; sign DAT_10753d78; int keys)
        // Original: Engine.dll not exported: FUN_10526c60 [HP3 0x10526c60] (thunk 0x1030d5e4; sign DAT_107541cc; 0x38-byte
        //   DecoInfo by its dword +0x34)
        // The same in-place sort as FUN_105265f0 (UE2TerrainDraw.Sort): middle element swapped to the front, both scans, the
        // smaller half continued and the larger pushed; ranges of 8 or fewer by selection of the maximum to the end. The
        // comparison is (key(a) - key(b)) * sign in 32-bit arithmetic (it wraps).
        static void Sort<T>(IList<T> a, Func<T, int> key, int sign)
        {
            if (a.Count < 2) return;
            int Cmp(int i, int j) => unchecked((key(a[i]) - key(a[j])) * sign);
            void Swap(int i, int j) { (a[i], a[j]) = (a[j], a[i]); }
            var stack = new List<(int Lo, int Hi)> { (0, a.Count - 1) };
            int top = 0;
            while (top >= 0)
            {
                var (lo, hi) = stack[top];
                while (true)
                {
                    int cnt = hi - lo + 1;
                    if (cnt <= 8)
                    {
                        while (hi > lo)
                        {
                            int m = lo;
                            for (int i = lo + 1; i <= hi; i++) if (Cmp(i, m) > 0) m = i;
                            Swap(m, hi); hi--;
                        }
                        break;
                    }
                    Swap(lo + cnt / 2, lo);
                    int inMin = lo, inMax = hi + 1;
                    while (true)
                    {
                        while (++inMin <= hi && Cmp(inMin, lo) <= 0) { }
                        while (--inMax > lo && Cmp(inMax, lo) >= 0) { }
                        if (inMin > inMax) break;
                        Swap(inMin, inMax);
                    }
                    Swap(lo, inMax);
                    if (inMax - 1 - lo >= hi - inMin)
                    {
                        if (lo + 1 < inMax) Push(lo, inMax - 1);
                        if (hi > inMin) { lo = inMin; continue; }
                    }
                    else
                    {
                        if (hi > inMin) Push(inMin, hi);
                        if (lo + 1 < inMax) { hi = inMax - 1; continue; }
                    }
                    break;
                }
                top--;
            }
            void Push(int lo, int hi) { if (top < stack.Count) stack[top] = (lo, hi); else stack.Add((lo, hi)); top++; }
        }
    }
}
