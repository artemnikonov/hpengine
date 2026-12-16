// HP3 (UE2) ribbon emitter frame output: URibbonEmitter::RenderParticles, from the HP3 Engine.dll disassembly [0x104c3a50..
// 0x104c48ad] (decompile read alongside). Per sheet: two vertices of 24 bytes per RibbonPoint (the point +/- its axis times
// width, the first particle's colour, U along the ribbon, V 0 / RibbonTextureVScale), six indices per segment, the transform,
// the owner's UParticleMaterial, one triangle list. No rand (nothing for the render stream to draw).
// Judge: tools/hp3/particle_judge.py (the real body under unicorn with a recording FRenderInterface).
using System;
using HP1.Core;

namespace HP1.UEScript.Render
{
    public static class UE2RibbonRender
    {
        // The original's stream class is not exported and has no RTTI name: its vtable 0x10677dfc, constructed in place by
        // FUN_104c38b0 [HP3 0x104c38b0] (thunk 0x1030c022). GetRevision 1 [0x104c3950], GetStride 0x18 [0x104c3990], GetSize
        // Num * 0x18 [0x104c3970], GetComponents [0x104c39b0]: Float3 position, colour diffuse, Float2 texcoord 0.
        public const string StreamKind = "RibbonVertexStream", IndexKind = "RawIndexBuffer";
        static readonly UE2VertexComponent[] StreamComponents = { new(1, 0), new(4, 2), new(2, 4) };
        static float F(double d) => (float)d;

        // [0x104c3f6f..0x104c3ff5] / [0x104c3fd8..]: `fcom 0; test ah,5; jp` then `fcom 1; test ah,5; jp`: below 0 -> 0,
        // below 1 -> the value stored, else (1 or more, NaN) 1.
        static float Clamp01(double v) => v < 0 ? 0f : v < 1 ? F(v) : 1f;

        // Original: Engine.dll ?RenderParticles@URibbonEmitter@@UAEHPAVFDynamicActor@@PAVFLevelSceneNode@@PAV?$TList@PAVFDynamicLight@@@@PAVFRenderInterface@@@Z [HP3 0x104c3a50]
        // Returns the number of segments drawn over all sheets.
        public static int RenderParticles(UE2RibbonEmitter e, UE2ParticleDrawView view, UE2RenderList ri)
        {
            e.MarkRendered();                                  // [0x104c3a71..0x104c3a8d]: +0x410 &= ~2 (as UParticleEmitter::RenderParticles)
            var pts = e.RibbonPoints;
            int num = pts.Count;
            if (num < 2 || e.Particles.Length == 0 || (e.Particles[0].Flags & 1) == 0) return 0;   // Particles.Num (+0x41c)
            ref FParticle p0 = ref e.Particles[0];
            // [0x104c3b13..0x104c3b65]: frac = clamp(SampleTimer, 0, RealSampleRate) / RealSampleRate (NaN takes RealSampleRate)
            float rate = e.RealSampleRate, timer = e.SampleTimer;
            float t = timer < 0 ? 0f : timer < rate ? timer : rate;
            // 0 / 0 (RealSampleRate 0; no shipped ribbon: SampleRate 0.05, sync decay off) is the x87 indefinite (sign set)
            float frac = t == 0 && rate == 0 ? BitConverter.UInt32BitsToSingle(0xffc00000) : F((double)t / rate);
            uint color = p0.Color;
            float globalScale = e.GetGlobalScale();            // vtable +0x98 (its argument Time / MaxLifetime unread)
            int sheets = e.SheetsUsed, drawn = 0;
            bool sample = e.bSamplePoints, decaying = e.bDecaying;
            // [0x104c3c94..0x104c3d04], the same for every point: interp = the first / last vertex pair moves towards the
            // previous one by frac; growing = still sampling up to NumPoints
            bool interp = (sample && num == e.NumPoints) || ((!sample || e.KillPending != 0) && e.bDecayPointsWhenStopped)
                          || (sample && e.bDecayPoints && decaying);
            bool growing = sample && !decaying && num < e.NumPoints;
            var verts = new float[12 * num];
            UEVector prev0 = default, prev1 = default;         // [0x104c3bad..0x104c3be9]: zeroed once, kept across sheets
            for (int s = 0; s < sheets; s++)
            {
                // [0x104c3c01..0x104c3c19]: ftol(pi / SheetsUsed * s * 65536 * (1 / 2pi)), each product rounded (PC53)
                int angle = UE2Math.Ftol(Math.PI / sheets * s * 65536.0 * 0.15915494309189535);
                float scale = globalScale;
                if (e.bUseSheetScale && e.SheetScale.Count != 0) scale = F((double)globalScale * e.SheetScale[s % e.SheetScale.Count]);
                float len0 = 0, len1 = 0;
                for (int i = 0; i < num; i++)
                {
                    RibbonPoint pt = pts[i];
                    UEVector L = pt.Location, A = pt.AxisNormal;
                    float w = F((double)e.GetPointScale() * pt.Width * scale);   // vtable +0x9c (relative time, i + 1 unread)
                    if (sheets > 1)
                    {
                        // [0x104c3d51..0x104c3ed9]: the segment direction (to the next point for the first two, else from the
                        // previous one); the axis turned about it by the sheet's angle
                        UEVector dir;
                        if (i > 1) dir = UE2Math.SafeNormal(Sub(L, pts[i - 1].Location));
                        else
                        {
                            if (i + 1 >= num) throw new UE2EmitterStop($"URibbonEmitter::RenderParticles: point {i} of {num} reads RibbonPoints({i + 1}) past the array [HP3 0x104c3da3] (heap in the game)");
                            dir = UE2Math.SafeNormal(Sub(pts[i + 1].Location, L));
                            if (IsZero(dir) && num > 2)
                            {
                                if (i + 2 >= num) throw new UE2EmitterStop($"URibbonEmitter::RenderParticles: point {i} of {num} reads RibbonPoints({i + 2}) past the array [HP3 0x104c3e26] (heap in the game)");
                                dir = UE2Math.SafeNormal(Sub(pts[i + 2].Location, L));
                            }
                        }
                        if (!IsZero(dir)) A = UE2Math.RotateAngleAxis(A, angle, dir);   // FVector::operator!= (NaN differs)
                    }
                    // [0x104c3edc..0x104c3ff9]: V along the ribbon
                    float v; bool second = false;
                    if (i == 0) v = 0;
                    else
                    {
                        if (i == num - 1) v = 1;
                        else if (e.bLengthBasedTextureU) v = 0;
                        else if ((interp && decaying) || growing)
                        {
                            double f = 1.0 / (num - 1);
                            v = decaying ? Clamp01(((1.0 / (num - 2) - f) * frac + f) * i)
                                         : Clamp01(((1.0 / num - f) * frac + f) * ((double)i + frac));
                        }
                        else v = Clamp01(((double)i + frac) * (1.0 / (num - 1)));
                        second = i == 1 && !decaying;
                    }
                    bool last = i == num - 1 && !growing;
                    bool move = interp && (second || last);
                    int o = 12 * i;
                    // [0x104c3ff9..0x104c4303]: the two vertices; which products are stored as floats follows the x87 code
                    float k = F(1.0 - e.PointOriginOffset);
                    float xw = F((double)A.x * w);
                    var v0 = new UEVector(F((double)xw * k + L.x), F((double)A.y * w * k + L.y), F((double)F((double)A.z * w * k) + L.z));
                    if (move) v0 = Lerp(prev0, v0, frac);
                    if (i > 0) len0 = F(Dist(prev0, v0) + len0);
                    prev0 = v0;
                    float k2 = e.PointOriginOffset;
                    var v1 = new UEVector(F(L.x - (double)xw * k2), F(L.y - (double)A.y * w * k2), F((double)L.z - F((double)A.z * w * k2)));
                    if (move) v1 = Lerp(prev1, v1, frac);
                    if (i > 0) len1 = F(Dist(prev1, v1) + len1);
                    prev1 = v1;
                    float u = F((double)v * e.RibbonTextureUScale);
                    Put(verts, o, v0, color, u, 0f);
                    Put(verts, o + 6, v1, color, u, e.RibbonTextureVScale);
                }
                if (e.bLengthBasedTextureU)
                {
                    // [0x104c4308..0x104c4415]: U of the inner vertices = the running length fraction of each edge
                    float a = 0, b = 0;
                    for (int j = 2; j < 2 * num - 2; j += 2)
                    {
                        float d0 = F(Dist2(verts, 6 * (j - 2), 6 * j));
                        double d1 = Dist2(verts, 6 * (j - 1), 6 * (j + 1));
                        a = F((double)d0 / len0 + a);
                        b = F(d1 / len1 + b);
                        verts[6 * j + 4] = F((double)a * e.RibbonTextureUScale);
                        verts[6 * (j + 1) + 4] = F((double)b * e.RibbonTextureUScale);
                    }
                }
                // [0x104c441a..0x104c4473]: 2i, 2i+1, 2i+2, 2i+1, 2i+3, 2i+2 per segment into the Num * 6 buffer (TArray::Add
                // leaves the last six unwritten: heap in the game, zero here; never drawn)
                int segs = num - 1;
                var idx = new ushort[6 * num];
                for (int i = 0; i < segs; i++)
                {
                    int q = 2 * i;
                    idx[6 * i] = (ushort)q; idx[6 * i + 1] = (ushort)(q + 1); idx[6 * i + 2] = (ushort)(q + 2);
                    idx[6 * i + 3] = (ushort)(q + 1); idx[6 * i + 4] = (ushort)(q + 3); idx[6 * i + 5] = (ushort)(q + 2);
                }
                // [0x104c4480..0x104c4637]: the Owner's Owner for GetPointAxisFrom 3 / 4 (when set), else the Owner
                UE2Actor oo = e.Owner.Owner;
                UE2SpriteRender.Transform(e, ri, oo != null && (e.GetPointAxisFrom == 3 || e.GetPointAxisFrom == 4) ? oo : e.Owner);
                UE2SpriteRender.Material(e, view, ri, e.BlendBetweenSubdivisions && !e.UseRandomSubdivision);
                // InterpKey: NOT ORIGINAL, render only (D-93): the sheet's vertices across ticks
                ri.SetDynamicStream(0, new UE2VertexStream
                {
                    Owner = e,
                    Kind = StreamKind,
                    Stride = 24,
                    Data = (float[])verts.Clone(),
                    Components = StreamComponents,
                    Revision = 1,
                    InterpKey = new UE2InterpPart(e.Owner.Obj ?? (object)e.Owner, e, s)
                });
                ri.SetDynamicIndexBuffer(new UE2IndexBuffer { Owner = e, Kind = IndexKind, Indices = idx }, UE2RenderList.DynamicBase);
                ri.DrawPrimitive(0, UE2RenderList.DynamicIndexBase, 2 * segs, 0, 2 * segs - 1);
                drawn += segs;
            }
            return drawn;
        }

        static UEVector Sub(in UEVector a, in UEVector b) => new(F((double)a.x - b.x), F((double)a.y - b.y), F((double)a.z - b.z));
        static bool IsZero(in UEVector v) => v.x == 0 && v.y == 0 && v.z == 0;   // FVector::operator== (0, 0, 0)
        static UEVector Lerp(in UEVector prev, in UEVector v, float frac)
            => new(F(((double)prev.x - v.x) * frac + v.x), F(((double)prev.y - v.y) * frac + v.y), F(((double)prev.z - v.z) * frac + v.z));
        // [0x104c40f8..0x104c4143]: appSqrt((dy^2 + dx^2) + dz^2) of prev - v
        static double Dist(in UEVector prev, in UEVector v)
        {
            double dx = (double)prev.x - v.x, dy = (double)prev.y - v.y, dz = (double)prev.z - v.z;
            return Math.Sqrt(dy * dy + dx * dx + dz * dz);
        }
        // [0x104c4359..0x104c43cd]: appSqrt((dz^2 + dy^2) + dx^2) of vertex a - vertex b
        static double Dist2(float[] v, int a, int b)
        {
            double dx = (double)v[a] - v[b], dy = (double)v[a + 1] - v[b + 1], dz = (double)v[a + 2] - v[b + 2];
            return Math.Sqrt(dz * dz + dy * dy + dx * dx);
        }
        static void Put(float[] d, int o, in UEVector p, uint color, float u, float v)
        {
            d[o] = p.x; d[o + 1] = p.y; d[o + 2] = p.z; d[o + 3] = BitConverter.UInt32BitsToSingle(color); d[o + 4] = u; d[o + 5] = v;
        }
    }
}
