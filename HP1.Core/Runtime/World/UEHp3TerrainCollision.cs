// HP3 (D-93, stage 3): ATerrainInfo::LineCheck / PointCheck and their callees, ported from the HP3 Engine.dll disassembly.
// x87 runs at 53 bits in HP3: a register operation is a C# double operation, a store to a dword is a cast to float.
// The terrain is a heightmap grid of HeightmapX x HeightmapY world-space vertices (Vertices, built at load); quad (x, y)
// is split into two triangles along one diagonal, chosen by EdgeTurnBitmap; QuadVisibilityBitmap holes a quad unless
// the caller passes ExtraNodeFlags. A non-zero extent is folded in: the line is widened by |Extent.x| in heightmap space,
// every vertex is raised by Extent.z (lowered when Inverted), and Extent.x is the tolerance of the edge tests.
// Not ported: the transform of the hit normal by the terrain's Owner (AActor +0x48, vtable +0xb0) — a terrain with an
// Owner throws. The dominant-material array (+0x13f0) a material trace (TraceFlags 0x1000) reads is ATerrainInfo::PostLoad's
// (BuildQuadDomMaterial); a terrain without it built throws.
// Judge: tools/hp3/terrain_judge.py (the real bodies under unicorn over every shipped terrain).
using System;
using System.Collections.Generic;
using HP1.Core;
using HP1.UEScript.Render;
using Vector3 = HP1.UEScript.UEVector;

namespace HP1.UEScript
{
    // The members of an ATerrainInfo the collision bodies read.
    public sealed class UEHp3Terrain
    {
        public int HeightmapX, HeightmapY;          // +0x1348, +0x134c
        public int SectorsX, SectorsY;              // +0x1350, +0x1354
        public int TerrainSectorSize;               // +0x3f8
        public bool Inverted;                       // +0x131c bit 0
        public bool DeleteMe;                       // AActor +0x70 bDeleteMe (0x1000)
        public bool HasTerrainMap;                  // +0x3fc TerrainMap not null
        public bool HasOwner;                       // AActor +0x48 Owner not null
        public Vector3[] Vertices;                  // +0x133c
        public Vector3[] ToHeightmap;               // +0x1398: FCoords Origin, XAxis, YAxis, ZAxis
        public uint[] QuadVisibilityBitmap;         // +0x13d8
        public uint[] EdgeTurnBitmap;               // +0x13e4
        public object[] QuadDomMaterial;            // +0x13f0 (PostLoad's; null: not built)
        public FBox[] SectorBoxes;                  // Sectors(i) +0x48
    }

    public static class UEHp3TerrainCollision
    {
        static float F(double v) => (float)v;

        // Original: Core.dll ?TransformPointBy@FVector@@QBE?AV1@ABVFCoords@@@Z [HP3 0x10106570] (body 0x10106480)
        static Vector3 TransformPointBy(Vector3 v, Vector3[] c)
        {
            double a = (double)v.x - c[0].x, b = (double)v.y - c[0].y, d = (double)v.z - c[0].z;
            return new Vector3(F(a * c[1].x + b * c[1].y + d * c[1].z), F(a * c[2].x + b * c[2].y + d * c[2].z), F(a * c[3].x + b * c[3].y + d * c[3].z));
        }

        // Original: Core.dll ?TransformVectorBy@FVector@@QBE?AV1@ABVFCoords@@@Z [HP3 0x101065b0] (body 0x10106500)
        static Vector3 TransformVectorBy(Vector3 v, Vector3[] c)
            => new Vector3(F((double)v.x * c[1].x + (double)v.y * c[1].y + (double)v.z * c[1].z),
                           F((double)v.x * c[2].x + (double)v.y * c[2].y + (double)v.z * c[2].z),
                           F((double)v.x * c[3].x + (double)v.y * c[3].y + (double)v.z * c[3].z));

        // Original: Core.dll ??8FVector@@QBEHABV0@@Z [HP3 0x10103f10] (each axis `fcomp; test ah,0x44`: equal and ordered)
        static bool Equal(Vector3 a, Vector3 b) => a.x == b.x && a.y == b.y && a.z == b.z;

        static Vector3 Sub(Vector3 a, Vector3 b) => new(F((double)a.x - b.x), F((double)a.y - b.y), F((double)a.z - b.z));

        // Original: Engine.dll not exported: FUN_10523ae0 [HP3 0x10523ae0] (called by LineCheckWithQuad at 0x105291e9 and
        // 0x105296c6; eax = p0, ecx = p1, edx = p2): SafeNormal((p2 - p0) ^ (p1 - p0)). p1 - p0 and (p2 - p0).Z stay in
        // registers, (p2 - p0).X/.Y are stored.
        static Vector3 TriangleNormal(Vector3 p0, Vector3 p1, Vector3 p2)
        {
            double ax = (double)p1.x - p0.x, ay = (double)p1.y - p0.y, az = (double)p1.z - p0.z;
            float bx = F((double)p2.x - p0.x), by = F((double)p2.y - p0.y);
            double bz = (double)p2.z - p0.z;
            return UE2Math.SafeNormal(new Vector3(F(by * az - bz * ay), F(bz * ax - bx * az), F(bx * ay - by * ax)));
        }

        // Original: Engine.dll not exported: FUN_1040beb0 [HP3 0x1040beb0] (thunk 0x103090ac; FLinePlaneIntersection(Point1,
        // Point2, Plane)): (Point2 - Point1).X stays in the register, .Y/.Z are stored.
        static Vector3 LinePlane(Vector3 p1, Vector3 p2, Vector3 n, float w)
        {
            double dx = (double)p2.x - p1.x;
            float dxF = F(dx), dyF = F((double)p2.y - p1.y), dzF = F((double)p2.z - p1.z);
            double num = w - ((double)p1.x * n.x + (double)n.z * p1.z + (double)n.y * p1.y);
            double t = num / ((double)dzF * n.z + (double)dyF * n.y + dx * n.x);
            return new Vector3(F(F(dxF * t) + (double)p1.x), F(F(dyF * t) + (double)p1.y), F(t * dzF + p1.z));
        }

        static bool Bit(uint[] bits, int i) => (bits[i >> 5] & (1u << (i & 31))) != 0;

        // The dominant-material part of ATerrainInfo::PostLoad (GIsEditor == 0) [0x10528604..0x10528801]: the array is emptied
        // and refilled with HeightmapX * HeightmapY zeros; the layers counted are 0, 1, ... while both Layers[n].Texture (+0x40c)
        // and .AlphaMap (+0x410) are set. For each quad (x < HeightmapX - 1, y < HeightmapY - 1) and each of its corners
        // (x, y), (x + 1, y), (x, y + 1), (x + 1, y + 1): weight[0] = 1, then for layer i >= 1 weight[i] = GetLayerAlpha(corner,
        // i, NULL) and every weight[j < i] = (byte)((1 - weight[i]) * weight[j]) (byte imul). The quad's material is the Texture
        // of the first layer with the largest corner sum (strictly greater than the running best, which starts at 0), else NULL.
        // Original: Engine.dll ?PostLoad@ATerrainInfo@@UAEXXZ [HP3 0x10528350]
        public static object[] BuildQuadDomMaterial(UE2TerrainRenderData t, Func<int, object> layerTexture)
        {
            int hx = t.HeightmapX, hy = t.HeightmapY;
            var dom = new object[hx * hy];
            int n = 0;
            while (n < 32 && t.Layers[n] is { Texture: not null, AlphaMap: not null }) n++;
            var w = new byte[4, 32];
            for (int y = 0; y < hy - 1; y++)
                for (int x = 0; x < hx - 1; x++)
                {
                    for (int c = 0; c < 4; c++) w[c, 0] = 1;
                    for (int i = 1; i < n; i++)
                    {
                        w[0, i] = UE2TerrainRender.GetLayerAlpha(t, x, y, i, null);
                        w[1, i] = UE2TerrainRender.GetLayerAlpha(t, x + 1, y, i, null);
                        w[2, i] = UE2TerrainRender.GetLayerAlpha(t, x, y + 1, i, null);
                        w[3, i] = UE2TerrainRender.GetLayerAlpha(t, x + 1, y + 1, i, null);
                        for (int j = 0; j < i; j++)
                            for (int c = 0; c < 4; c++) w[c, j] = (byte)((byte)(1 - w[c, i]) * w[c, j]);
                    }
                    object best = null;
                    int max = 0;
                    for (int i = 0; i < n; i++)
                    {
                        int sum = w[3, i] + w[2, i] + w[1, i] + w[0, i];
                        if (sum > max) { best = layerTexture(i); max = sum; }
                    }
                    dom[hx * y + x] = best;
                }
            return dom;
        }

        // Original: Engine.dll ?GetQuadDomMaterialBitmap@ATerrainInfo@@QAEPAVUMaterial@@HH@Z [HP3 0x1034bbd0]
        static object QuadDomMaterial(UEHp3Terrain t, int x, int y)
        {
            if (t.QuadDomMaterial is null) throw new NotSupportedException("HP3 terrain: material trace on a terrain whose dominant-material array was not built");
            return t.QuadDomMaterial.Length > 0 ? t.QuadDomMaterial[t.HeightmapX * y + x] : null;
        }

        // One edge test of LineCheckWithQuad (six copies in the body, 0x1052936e.., 0x105293e2.., 0x10529455.. and
        // 0x1052986e.., 0x105298e0.., 0x10529963..): edge a -> b against the hit point with the scaled normal sn; true when
        // the point is inside by the tolerance (Extent.X).
        static bool InsideEdge(Vector3 a, Vector3 b, Vector3 ip, float snx, float sny, float snz, float tol)
        {
            double ex = (double)b.x - a.x, ey = (double)b.y - a.y, ez = (double)b.z - a.z;
            float ca = F(sny * ex - ey * snx), cb = F(ez * snx - ex * snz);
            double cc = ey * snz - ez * sny;
            double wa = (double)a.y * cb + (double)a.z * ca + cc * a.x;
            double wp = (double)ip.y * cb + (double)ip.z * ca + cc * ip.x;
            return wp - wa <= tol;
        }

        // One triangle of LineCheckWithQuad: the first at 0x10529174..0x1052966b, the second at 0x1052966e..0x10529b89.
        // planePoint is v0 for the first, v2 for the second; the two bodies sum the plane's W in different orders.
        static bool Triangle(UEHp3Terrain t, UEOctreeActor self, int x, int y, UEOctreeCheckResult r, Vector3 end, Vector3 start, Vector3 extent,
            uint traceFlags, Vector3 n, Vector3 e0, Vector3 e1, Vector3 e2, bool second, Vector3 planePoint, float s, float dx, float dy, float dz)
        {
            if (!((double)dx * n.x + (double)n.y * dy + (double)n.z * dz < -0.0001f)) return false;   // `jp`: not below, or unordered
            float w = second ? F((double)n.z * planePoint.z + (double)planePoint.x * n.x + (double)planePoint.y * n.y)
                             : F((double)planePoint.y * n.y + (double)planePoint.x * n.x + (double)n.z * planePoint.z);
            Vector3 ip = LinePlane(end, start, n, w);
            if (r.Actor != null)
            {
                float mine = F(UE2Math.SizeSquared(Sub(ip, start))), prev = F(UE2Math.SizeSquared(Sub(r.Location, start)));
                if (!(mine < prev)) return false;
            }
            double tt = (((double)ip.x - start.x) * dx + ((double)ip.y - start.y) * dy + ((double)ip.z - start.z) * dz)
                        / ((double)dx * dx + (double)dy * dy + (double)dz * dz);
            if (!(tt >= 0) || !(tt <= 1)) return false;
            float snz = F((double)n.z * s), sny = F((double)n.y * s), snx = F((double)s * n.x);
            if (!InsideEdge(e0, e1, ip, snx, sny, snz, extent.x)) return false;
            if (!InsideEdge(e1, e2, ip, snx, sny, snz, extent.x)) return false;
            if (!InsideEdge(e2, e0, ip, snx, sny, snz, extent.x)) return false;
            // the hit; FVector::Normalize of a copy of the direction runs here and its result is not used
            r.Location = ip; r.Normal = n;
            float time = F((((double)ip.x - start.x) * dx + ((double)ip.y - start.y) * dy + ((double)ip.z - start.z) * dz)
                           / ((double)dx * dx + (double)dy * dy + (double)dz * dz));
            float size = F(UE2Math.Size(new Vector3(dx, dy, dz)));
            float tc = UE2Math.Clamp(F(time - 0.5f / (double)size), 0f, 1f);    // Original: not exported: FUN_10345050 [HP3 0x10345050]
            r.Time = tc;
            float mz = F((double)dz * tc), my = F((double)dy * tc), mx = F((double)dx * tc);
            r.Location = new Vector3(F((double)mx + start.x), F((double)start.y + my), F((double)start.z + mz));
            r.Material = (traceFlags & 0x1000) != 0 ? QuadDomMaterial(t, x, y) : null;
            r.Actor = self;
            if (t.HasOwner) throw new NotSupportedException("HP3 terrain: the hit normal through the terrain's Owner (vtable +0xb0) is not ported");
            return true;
        }

        // Original: Engine.dll ?LineCheckWithQuad@ATerrainInfo@@QAEHHHAAUFCheckResult@@VFVector@@11KH@Z [HP3 0x10528ff0]
        // True on a hit (the original returns 1).
        static bool LineCheckWithQuad(UEHp3Terrain t, UEOctreeActor self, int x, int y, UEOctreeCheckResult r, Vector3 end, Vector3 start,
            Vector3 extent, uint traceFlags, int extraNodeFlags)
        {
            if (t.DeleteMe) return false;
            int hx = t.HeightmapX, i = hx * y + x;
            if (extraNodeFlags == 0 && !Bit(t.QuadVisibilityBitmap, i)) return false;
            int sign = t.Inverted ? -1 : 1;
            float s = sign;
            double lift = (double)sign * extent.z;
            Vector3 V(int k) { Vector3 v = t.Vertices[k]; return new Vector3(v.x, v.y, F(v.z + lift)); }
            Vector3 v0 = V(i), v1 = V(i + 1), v2 = V(i + hx + 1), v3 = V(i + hx);
            bool turn = Bit(t.EdgeTurnBitmap, i);
            float dz = F((double)end.z - start.z), dy = F((double)end.y - start.y), dx = F((double)end.x - start.x);

            Vector3 n1 = turn ? (t.Inverted ? TriangleNormal(v0, v1, v3) : TriangleNormal(v0, v3, v1))
                              : (t.Inverted ? TriangleNormal(v0, v1, v2) : TriangleNormal(v0, v2, v1));
            bool hit = Triangle(t, self, x, y, r, end, start, extent, traceFlags, n1, v0, v1, turn ? v3 : v2, false, v0, s, dx, dy, dz);

            Vector3 n2 = turn ? (t.Inverted ? TriangleNormal(v3, v1, v2) : TriangleNormal(v3, v2, v1))
                              : (t.Inverted ? TriangleNormal(v0, v2, v3) : TriangleNormal(v0, v3, v2));
            if (turn ? Triangle(t, self, x, y, r, end, start, extent, traceFlags, n2, v3, v1, v2, true, v2, s, dx, dy, dz)
                     : Triangle(t, self, x, y, r, end, start, extent, traceFlags, n2, v0, v2, v3, true, v2, s, dx, dy, dz)) return true;
            return hit;
        }

        // Original: Engine.dll not exported: FUN_10529ee0 [HP3 0x10529ee0] (thunk 0x103012ad, called by ATerrainInfo::LineCheck
        // for a zero extent): whether the sector of quad (x, y) can be hit, remembered per sector (0 unknown, 1 no, 2 yes).
        static bool SectorMayHit(UEHp3Terrain t, byte[] seen, Vector3 start, Vector3 dir, Vector3 oneOverDir, int x, int y)
        {
            int k = y / t.TerrainSectorSize * t.SectorsX + x / t.TerrainSectorSize;   // appFloor of an exact int
            if (seen[k] == 0)
            {
                FBox b = t.SectorBoxes[k];
                seen[k] = (byte)(UEHp3StaticMeshPrimitive.LineBox(b.Min, b.Max, start, dir, oneOverDir) ? 2 : 1);
            }
            return seen[k] != 1;
        }

        static int ClampIndex(int v, int max) => v < 0 ? 0 : v < max ? v : max;

        // Original: Engine.dll ?LineCheck@ATerrainInfo@@QAEHAAUFCheckResult@@VFVector@@11KH@Z [HP3 0x10529fb0]
        // True on a hit (the original returns 0). The cycle counter it adds to the stats is not ported (no effect).
        public static bool LineCheck(UEHp3Terrain t, UEOctreeActor self, UEOctreeCheckResult r, Vector3 end, Vector3 start, Vector3 extent,
            uint traceFlags, int extraNodeFlags)
        {
            if (!t.HasTerrainMap || t.Vertices.Length == 0) return false;
            Vector3 hs = TransformPointBy(start, t.ToHeightmap), he = TransformPointBy(end, t.ToHeightmap);
            Vector3 hx = TransformVectorBy(extent, t.ToHeightmap);
            Vector3 dir = UE2Math.SafeNormal(Sub(he, hs));
            float e = hx.x < 0 ? -hx.x : hx.x;
            byte[] seen = null;
            Vector3 wdir = default, oneOver = default;
            if (Equal(extent, default))
            {
                // the sectors' line-box results of this check: a per-thread buffer of the exact length (one per length:
                // terrains of two sizes no longer make a new one at each turn), cleared to a new array's zeros
                int ns = t.SectorsY * t.SectorsX;
                if (t_seen is { } sb && sb.Length == ns) seen = sb;
                else
                {
                    t_seenByLength ??= new Dictionary<int, byte[]>();
                    if (!t_seenByLength.TryGetValue(ns, out seen)) t_seenByLength[ns] = seen = new byte[ns];
                    t_seen = seen;
                }
                Array.Clear(seen);
                double wdz = (double)end.z - start.z;
                wdir = new Vector3(F((double)end.x - start.x), F((double)end.y - start.y), F(wdz));
                oneOver = new Vector3(F(1.0 / wdir.x), F(1.0 / wdir.y), F(1.0 / wdz));
            }
            // widen the line by |extent.x| along its heightmap direction (0x1052a19b..0x1052a1ef)
            double ey = (double)dir.y * e, ex = (double)dir.x * e;
            float exF = F(ex);
            float sx = F(hs.x - ex), sy = F(hs.y - ey), tx = F((double)exF + he.x), ty = F(ey + he.y);   // Z is widened too, never read
            bool Ge0(float v) => !(v < 0);
            if (!(Ge0(sx) || Ge0(tx)) || !(Ge0(sy) || Ge0(ty))) return false;
            int xMax = t.HeightmapX - 2, yMax = t.HeightmapY - 2;
            if (!(!(sx > xMax) || !(tx > xMax)) || !(!(sy > yMax) || !(ty > yMax))) return false;
            r.Actor = null;
            var ctx = new QuadCheck
            {
                T = t,
                Self = self,
                R = r,
                Seen = seen,
                End = end,
                Start = start,
                Extent = extent,
                Wdir = wdir,
                OneOver = oneOver,
                TraceFlags = traceFlags,
                ExtraNodeFlags = extraNodeFlags
            };
            int x0 = ClampIndex(UE2Math.Ftol(sx), xMax), x1 = ClampIndex(UE2Math.Ftol(tx), xMax);
            bool hit = false;
            if (x0 == x1)
            {
                int y0 = ClampIndex(UE2Math.Ftol(sy), yMax), y1 = ClampIndex(UE2Math.Ftol(ty), yMax);
                if (y0 == y1) return ctx.Quad(x0, y0);
                // along Y: X as a function of Y (0x1052a404..0x1052a59f)
                double slope = ((double)tx - sx) / ((double)ty - sy);
                int step = y0 <= y1 ? 1 : -1, first = 0;
                float slopeF = F(slope), icpt = F(tx - slope * ty);
                for (int qy = y0; qy * step <= step * y1; qy += step)
                {
                    if (Walk(qy, xMax, slopeF, icpt, e, ref ctx, true, ref hit, ref first)) break;
                }
            }
            else
            {
                // along X: Y as a function of X (0x1052a5a4..0x1052a73f)
                double slope = ((double)ty - sy) / ((double)tx - sx);
                int step = x0 <= x1 ? 1 : -1, first = 0;
                float slopeF = F(slope), icpt = F(ty - slope * tx);
                for (int qx = x0; qx * step <= step * x1; qx += step)
                {
                    if (Walk(qx, yMax, slopeF, icpt, e, ref ctx, false, ref hit, ref first)) break;
                }
            }
            return hit;
        }

        [ThreadStatic] static byte[] t_seen;
        [ThreadStatic] static Dictionary<int, byte[]> t_seenByLength;
        // LineCheck's quad test (a sector the zero-extent line's box test rules out is skipped), without a closure
        struct QuadCheck
        {
            public UEHp3Terrain T; public UEOctreeActor Self; public UEOctreeCheckResult R; public byte[] Seen;
            public Vector3 End, Start, Extent, Wdir, OneOver; public uint TraceFlags; public int ExtraNodeFlags;
            public readonly bool Quad(int qx, int qy) => (Seen is null || SectorMayHit(T, Seen, Start, Wdir, OneOver, qx, qy))
                                                         && LineCheckWithQuad(T, Self, qx, qy, R, End, Start, Extent, TraceFlags, ExtraNodeFlags);
        }

        // One row (or column) q of the walk: the other coordinate's span over [q, q + 1] widened by e, its quads in order
        // (swap: q is the quad's Y); true when the walk stops (a hit more than e rows back).
        static bool Walk(int q, int max, float slopeF, float icpt, float e, ref QuadCheck quad, bool swap, ref bool hit, ref int first)
        {
            double a = (double)q * slopeF + icpt;
            float b = F((double)(q + 1) * slopeF + icpt);
            double lo; float hi;
            if (a > b) { lo = b; hi = F(a); } else { lo = a; hi = b; }
            lo -= e;
            hi = F((double)hi + e);
            int o0 = ClampIndex(UE2Math.Ftol(lo), max), o1 = ClampIndex(UE2Math.Ftol(hi), max);
            for (int o = o0; o <= o1; o++)
                if (swap ? quad.Quad(o, q) : quad.Quad(q, o)) { if (!hit) first = q; hit = true; }
            return hit && (double)Math.Abs(first - q) > e;
        }

        // Original: Engine.dll ?PointCheck@ATerrainInfo@@QAEHAAUFCheckResult@@VFVector@@1H@Z [HP3 0x1052a9a0]
        // A vertical line through the point, Extent.Z above to below, with the extent's X/Y. True on a hit (the original
        // returns 0); the hit location is raised back by Extent.Z.
        public static bool PointCheck(UEHp3Terrain t, UEOctreeActor self, UEOctreeCheckResult r, Vector3 location, Vector3 extent, int extraNodeFlags)
        {
            var top = new Vector3(location.x, location.y, F((double)location.z + extent.z));
            var bottom = new Vector3(location.x, location.y, F((double)location.z - extent.z));
            if (!LineCheck(t, self, r, bottom, top, new Vector3(extent.x, extent.y, 0f), 0, extraNodeFlags)) return false;
            r.Location = new Vector3(r.Location.x, r.Location.y, F((double)extent.z + r.Location.z));
            return true;
        }
    }
}
