// HP3 AFluidSurfaceInfo (stage 4 "frame", D-93): the fluid grid's state, its simulation step and the vertex / index data
// the renderer draws. Ported from the HP3 Engine.dll disassembly (bodies named on each function); judged against the
// real bodies by tools/hp3/fluid_judge.py.
// Every shipped FluidSurfaceInfo uses the class default FluidGridType 1 (hexagonal); the square grid (type 0) is refused.
using System;
using HP1.Core;

namespace HP1.UEScript.Render
{
    public sealed class UE2FluidSurface
    {
        public byte FluidGridType;          // +0x3f8
        public float FluidGridSpacing;      // +0x3fc
        public int FluidXSize, FluidYSize;  // +0x400, +0x404
        public float FluidHeightScale;      // +0x408
        public float FluidSpeed;            // +0x40c
        public float FluidDamping;          // +0x410
        public float FluidNoiseFrequency;   // +0x414
        public FRange FluidNoiseStrength;   // +0x418
        public float UTiles, UOffset, VTiles, VOffset;   // +0x430..+0x43c
        public float AlphaCurveScale, AlphaHeightScale;  // +0x440, +0x444
        public byte AlphaMax;               // +0x448
        public int[] ClampBitmap = Array.Empty<int>();   // +0x46c
        public float UpdateRate;            // +0x488
        public uint FluidColor;             // +0x48c (FColor as the dword in memory: B, G, R, A)
        public float[] Verts0 = Array.Empty<float>(), Verts1 = Array.Empty<float>();   // +0x490, +0x49c
        public byte[] VertAlpha = Array.Empty<byte>();   // +0x4a8
        public int LatestVerts;             // +0x4b4
        public FBox FluidBoundingBox;       // +0x4b8
        public UEVector FluidOrigin;        // +0x4d4
        public int NumOscillators;          // +0x4f0 Oscillators.Num (UpdateOscillatorList's; none in shipped maps)
        public float RippleVelocityFactor;  // +0x454
        public float WarmUpTime;            // +0x484
        public float TimeRollover;          // +0x4e0
        public bool bHasWarmedUp;           // +0x4f8 (the dword: its only bit)
        // The actor: Location / Rotation / DrawScale / DrawScale3D / PrePivot (ToLocal, WorldToLocal), bDeleteMe (+0x70),
        // LastRenderTime (+0xbc), Touching (+0xf0).
        public UEOctreeActor Actor;
        // render inputs (actor state): +0x47c bShowBoundingBox (0x1) / bUseNoRenderZ (0x2); +0x2c0 bUnlit (0x1),
        // bUseLightingFromBase (0x8) with a Base (+0x4c); Skins[0] (+0x284, null when Skins is empty); LocalToWorld (vt +0xb4)
        public bool bShowBoundingBox, bUseNoRenderZ, bUnlit, LightingFromBase;
        public object Skin0;
        public float[] LocalToWorld;

        public const int VertexStride = 0x24;   // position, normal, colour dword, U, V
        // the fluid vertex stream [ctor 0x10410620, vtable 0x1066dacc]: GetComponents [0x1040e5d0] Float3 Position, Float3 Normal,
        // Color Diffuse, Float2 TexCoord0
        static readonly UE2VertexComponent[] StreamComponents = { new(1, 0), new(1, 1), new(4, 2), new(2, 4) };

        static float F(double v) => (float)v;

        static void RefuseSquare(UE2FluidSurface f, string where)
        {
            if (f.FluidGridType != 1) throw new NotSupportedException($"{where}: FluidGridType {f.FluidGridType} (square grid: no shipped fluid uses it, not ported)");
        }

        // ClampBitmap bit of vertex Index (word Index >> 5 arithmetic, bit Index & 31).
        // Original: Engine.dll ?GetClampedBitmap@AFluidSurfaceInfo@@QAEHHH@Z [HP3 0x1034bda0] (thunk 0x103055d8)
        public static bool GetClampedBitmap(UE2FluidSurface f, int x, int y)
        {
            int i = f.FluidXSize * y + x;
            return (f.ClampBitmap[i >> 5] & (1 << (i & 31))) != 0;
        }

        // Original: Engine.dll ?Init@AFluidSurfaceInfo@@QAEXXZ [HP3 0x10411120] (thunk 0x10301af5)
        // Clamps the sizes to 0..255; a new vertex count re-sizes the arrays (emptied first only when Verts0 had entries;
        // ClampBitmap grows by appCeil(N >> 2) zero words, keeping what it held); then the origin and the bounding box.
        // ClearRenderData (with an XLevel) drops the renderer's cached buffers: the port keeps none.
        public static void Init(UE2FluidSurface f)
        {
            f.FluidXSize = f.FluidXSize < 0 ? 0 : f.FluidXSize > 255 ? 255 : f.FluidXSize;
            f.FluidYSize = f.FluidYSize < 0 ? 0 : f.FluidYSize > 255 ? 255 : f.FluidYSize;
            int n = f.FluidYSize * f.FluidXSize;
            if (n != f.Verts0.Length)
            {
                bool empty = f.Verts0.Length > 0;
                int[] clamp = empty ? Array.Empty<int>() : f.ClampBitmap;
                f.Verts0 = new float[n]; f.Verts1 = new float[n]; f.VertAlpha = new byte[n];
                uint q = (uint)n >> 2;
                int add = UE2Math.Ftol(Math.Ceiling((double)(float)q));   // appCeil((float)(unsigned)(N >> 2))
                var c = new int[clamp.Length + add];
                Array.Copy(clamp, c, clamp.Length);
                f.ClampBitmap = c;
                f.LatestVerts = 0;
            }
            double hx = (double)(f.FluidXSize - 1) * f.FluidGridSpacing * 0.5;
            double hy = (double)(f.FluidYSize - 1) * f.FluidGridSpacing * 0.5;
            if (f.FluidGridType == 1) hy *= Hex;
            float fx = F(hx), fy = F(hy);
            f.FluidOrigin = new UEVector(-fx, -fy, 0f);
            f.FluidBoundingBox = UE2Math.BoxInit();
            UE2Math.Add(ref f.FluidBoundingBox, new UEVector(f.FluidOrigin.x, f.FluidOrigin.y, -5f));
            UE2Math.Add(ref f.FluidBoundingBox, new UEVector(fx, fy, 5f));
        }

        static readonly float Hex = BitConverter.Int32BitsToSingle(0x3f5db3d0);   // 0.866025 [HP3 Engine 0x1066d984]

        // Original: Engine.dll ?GetVertexPosLocal@AFluidSurfaceInfo@@QAE?AVFVector@@HH@Z [HP3 0x1040e290] (thunk 0x10308729)
        // The hexagonal half-cell shift tests X's parity (FillVertexBuffer shifts odd rows): as the original.
        public static UEVector GetVertexPosLocal(UE2FluidSurface f, int x, int y)
        {
            double sp = f.FluidGridSpacing;
            float px = F(x * sp + f.FluidOrigin.x), py;
            if (f.FluidGridType == 1)
            {
                if ((x & 1) != 0) px = F(sp * 0.5 + px);
                py = F(y * sp * Hex + f.FluidOrigin.y);
            }
            else py = F(y * sp + f.FluidOrigin.y);
            return new UEVector(px, py, f.FluidOrigin.z);
        }

        // Original: Engine.dll ?GetNearestIndex@AFluidSurfaceInfo@@QAEXABVFVector@@AAH1@Z [HP3 0x1040f020] (thunk 0x1030d134)
        // The world point through WorldToLocal (vtable +0xb8), then appRound of the grid coordinates, clamped to the grid.
        public static void GetNearestIndex(UE2FluidSurface f, UEVector pos, out int x, out int y)
        {
            UEVector l = UEHp3Matrix.Transform(pos, 1f, UEHp3Matrix.WorldToLocal(f.Actor));
            x = AppRound(F(((double)l.x - f.FluidOrigin.x) / f.FluidGridSpacing));
            int m = f.FluidXSize - 1;
            x = x < 0 ? 0 : x < m ? x : m;
            double dy = (double)l.y - f.FluidOrigin.y;
            y = AppRound(F(f.FluidGridType == 1 ? dy / ((double)f.FluidGridSpacing * Hex) : dy / f.FluidGridSpacing));
            m = f.FluidYSize - 1;
            y = y < 0 ? 0 : y < m ? y : m;
        }

        // Original: Engine.dll ?Pling@AFluidSurfaceInfo@@QAEXABVFVector@@MM@Z [HP3 0x10411910] (thunk 0x1030ae25)
        // Radius > 0.01: every vertex of the nearest one's +-appCeil(Radius / cell) box closer than Radius (in local X, Y)
        // takes Strength * sqrt(R^2 - d^2) / R; else the nearest vertex takes Strength.
        public static void Pling(UE2FluidSurface f, UEVector pos, float strength, float radius, int? physicsDetail)
        {
            if (physicsDetail == 0) return;
            GetNearestIndex(f, pos, out int hx, out int hy);
            UEVector l = UEHp3Matrix.Transform(pos, 1f, UEHp3Matrix.WorldToLocal(f.Actor));
            if (!(radius > PlingMinRadius)) { PlingVertex(f, hx, hy, strength, physicsDetail); return; }
            int dx = UE2Math.Ftol(Math.Ceiling((double)F((double)radius / f.FluidGridSpacing)));
            int dy = UE2Math.Ftol(Math.Ceiling((double)F(f.FluidGridType == 1 ? radius / ((double)f.FluidGridSpacing * Hex) : (double)radius / f.FluidGridSpacing)));
            double r2 = (double)radius * radius;
            for (int y = hy - dy; y <= hy + dy; y++)
                for (int x = hx - dx; x <= hx + dx; x++)
                {
                    UEVector p = GetVertexPosLocal(f, x, y);
                    double a = (double)p.x - l.x, b = (double)p.y - l.y;
                    double d2 = b * b + a * a;
                    if (d2 < r2) PlingVertex(f, x, y, F(Math.Sqrt(r2 - d2) / radius * strength), physicsDetail);
                }
        }

        static readonly float PlingMinRadius = BitConverter.Int32BitsToSingle(0x3c23d70a);   // 0.01 [HP3 Engine 0x10655f60]

        // Original: Engine.dll ?UpdateOscillatorList@AFluidSurfaceInfo@@QAEXXZ [HP3 0x10410920] (thunk 0x1030c243)
        // Appends (the list is not emptied first) every live FluidSurfaceOscillator of the XLevel whose FluidInfo is this.
        public static void UpdateOscillatorList(UE2FluidSurface f, int levelOscillators) => f.NumOscillators += levelOscillators;

        // Original: Engine.dll ?Tick@AFluidSurfaceInfo@@UAEHMW4ELevelTick@@@Z [HP3 0x104131c0] (thunk 0x10308cab)
        // The part after AActor::Tick returned nonzero (the caller runs the base tick and returns its 0 as is). The first
        // tick warms up (UpdateSimulation(1 / UpdateRate) while the running time, compared unrounded, is below WarmUpTime);
        // then, while the actor was rendered within the last second, DeltaTime accumulates in TimeRollover and each whole
        // 1 / UpdateRate in it is one UpdateSimulation.
        public static void Tick(UE2FluidSurface f, float dt, int tickType, UE2FluidLevel lv)
        {
            if (f.Actor.bDeleteMe) return;
            if (tickType == 1 && !lv.GIsEditor) return;
            if (lv.PhysicsDetail == 0) return;
            float rate = F(1.0 / f.UpdateRate);
            if (!f.bHasWarmedUp)
            {
                UpdateOscillatorList(f, lv.Oscillators);
                double t = 0.0;
                while (true)
                {
                    float stored = F(t);   // fst: the comparison uses the register
                    if (!(t < f.WarmUpTime)) break;
                    UpdateSimulation(f, rate, lv.Rng, lv.PhysicsDetail);
                    t = (double)stored + rate;
                }
                f.bHasWarmedUp = true;
            }
            if ((double)lv.TimeSeconds - f.Actor.LastRenderTime > 1.0) return;
            f.TimeRollover = F((double)dt + f.TimeRollover);
            while (f.TimeRollover > rate)
            {
                UpdateSimulation(f, rate, lv.Rng, lv.PhysicsDetail);
                f.TimeRollover = F((double)f.TimeRollover - rate);
            }
        }

        // Original: Engine.dll ?PlingVertex@AFluidSurfaceInfo@@QAEXHHM@Z [HP3 0x10410840] (thunk 0x1030851c)
        // physicsDetail: LevelInfo.PhysicsDetailLevel (+0x4cc) of the XLevel's first actor; null without one.
        public static void PlingVertex(UE2FluidSurface f, int x, int y, float strength, int? physicsDetail)
        {
            if (physicsDetail == 0) return;
            if (x < 1 || x > f.FluidXSize - 2 || y < 1 || y > f.FluidYSize - 2) return;
            if (GetClampedBitmap(f, x, y)) return;
            float[] v = f.LatestVerts == 0 ? f.Verts1 : f.Verts0;
            int i = f.FluidXSize * y + x;
            v[i] = F(1.0 / f.UpdateRate * strength + v[i]);
        }

        // Original: Engine.dll ?UpdateSimulation@AFluidSurfaceInfo@@QAEXM@Z [HP3 0x10412770] (thunk 0x1030b4d8)
        // Touching actors with bDisturbFluidSurface Pling at their Location (strength: Size2D of the Velocity in the fluid's
        // ToLocal axes times RippleVelocityFactor, radius their CollisionRadius); rain plings (appFloor(DeltaTime *
        // FluidNoiseFrequency) draws: x, y from appRand, strength FluidNoiseStrength's GetRand), then the buffers swap and
        // every unclamped inner vertex takes one damped wave step and its alpha.
        // Not ported (refused): oscillators (none shipped). The test ripple runs only with GIsEditor.
        public static void UpdateSimulation(UE2FluidSurface f, float dt, MsvcRandom rng, int? physicsDetail)
        {
            // [0x10412794..0x104127b7]: the guard reads XLevel (+0xa0) -> Actors[0] -> +0x4cc and is skipped (not a return)
            // when either is NULL: physicsDetail null. The touching loop (+0xf0/+0xf4, 0x104127bd) always runs; a NULL
            // entry is skipped (0x104127d3).
            if (physicsDetail == 0) return;
            RefuseSquare(f, "FluidSurfaceInfo UpdateSimulation");
            var touching = f.Actor.Touching;
            for (int k = 0; k < touching.Count; k++)
            {
                UEOctreeActor t = touching[k];
                if (t == null || !t.bDisturbFluidSurface || t.bDeleteMe) continue;
                // ToLocal (vtable +0xac) = GMath.UnitCoords / Rotation / Location: TransformVectorBy reads its axes only
                UEVector v = UE2Math.TransformVectorBy(t.Velocity, UE2Math.Div(UE2Math.Unit, f.Actor.Rotation));
                float size2D = F(Math.Sqrt((double)v.x * v.x + (double)v.y * v.y));   // Core ?Size2D@FVector@@QBEMXZ [HP3 0x101041e0]
                Pling(f, t.Location, F((double)size2D * f.RippleVelocityFactor), t.CollisionRadius, physicsDetail);
            }
            int rain = UE2Math.Floor(F((double)dt * f.FluidNoiseFrequency));
            for (int k = 0; k < rain; k++)
            {
                int x = rng.NextInt15() % (f.FluidXSize - 2) + 1;
                int y = rng.NextInt15() % (f.FluidYSize - 2) + 1;
                if (GetClampedBitmap(f, x, y)) continue;
                PlingVertex(f, x, y, F(UE2Math.GetRand(rng, f.FluidNoiseStrength)), physicsDetail);
            }
            if (f.NumOscillators > 0) throw new NotSupportedException("FluidSurfaceInfo UpdateSimulation: oscillators (none shipped, not ported)");
            float[] cur, old;
            if (f.LatestVerts == 0) { cur = f.Verts0; old = f.Verts1; f.LatestVerts = 1; }
            else { cur = f.Verts1; old = f.Verts0; f.LatestVerts = 0; }
            float damp = F(1.0 - (double)dt * f.FluidDamping);
            double ds = (double)dt * f.FluidSpeed;
            float c2 = F(ds * ds);
            double sp = f.FluidGridSpacing;
            float inv = F(1.0 / (sp * sp));
            int X = f.FluidXSize;
            for (int y = 1; y < f.FluidYSize - 1; y++)
            {
                int dx = (y & 1) != 0 ? 1 : -1;   // odd rows: the neighbours above and below at x and x + 1; even: x - 1 and x
                for (int x = 1; x < X - 1; x++)
                {
                    if (GetClampedBitmap(f, x, y)) continue;
                    int i = y * X + x, up = (y + 1) * X + x, dn = (y - 1) * X + x;
                    double sum = (((((double)old[i - 1] + old[i + 1]) + old[up + dx]) + old[dn + dx]) + old[up]) + old[dn];
                    double lap = (sum - old[i] * 6.0) * inv;
                    cur[i] = F((old[i] + (double)old[i]) + c2 * lap - cur[i]);
                    cur[i] = F((double)damp * cur[i]);
                    int a = AppRound(F(cur[i] * (double)f.AlphaHeightScale + lap * f.AlphaCurveScale));
                    f.VertAlpha[i] = (byte)(a < 0 ? 0 : a < f.AlphaMax ? a : f.AlphaMax);
                }
            }
        }

        // Original: Core.dll ?appRound@@YAHM@Z [HP3 Core 0x10118cb0]   _ftol2(floor((double)f + 0.5))
        static int AppRound(float v) => UE2Math.Ftol(Math.Floor((double)v + 0.5));

        static void Put(byte[] b, ref int o, float px, float py, float pz, float nx, float ny, float nz, uint colour, float u, float v)
        {
            BitConverter.TryWriteBytes(b.AsSpan(o), px); BitConverter.TryWriteBytes(b.AsSpan(o + 4), py); BitConverter.TryWriteBytes(b.AsSpan(o + 8), pz);
            BitConverter.TryWriteBytes(b.AsSpan(o + 12), nx); BitConverter.TryWriteBytes(b.AsSpan(o + 16), ny); BitConverter.TryWriteBytes(b.AsSpan(o + 20), nz);
            BitConverter.TryWriteBytes(b.AsSpan(o + 24), colour);
            BitConverter.TryWriteBytes(b.AsSpan(o + 28), u); BitConverter.TryWriteBytes(b.AsSpan(o + 32), v);
            o += VertexStride;
        }

        // FluidColor as the vertex colour: the dword; with GIsOpenGL R and B swap.
        static uint Colour(UE2FluidSurface f, bool openGL)
            => openGL ? (f.FluidColor & 0xff00ff00u) | ((f.FluidColor >> 16) & 0xff) | ((f.FluidColor & 0xff) << 16) : f.FluidColor;

        // Original: Engine.dll ?FillVertexBuffer@AFluidSurfaceInfo@@QAEXPAX@Z [HP3 0x1040f510] (thunk 0x10307e05)
        // X * Y vertices row by row. Edge vertices: flat (normal 0,0,1), colour with alpha 0. Inner vertices: height
        // Verts * FluidHeightScale + origin Z, normal from the six neighbours, colour alpha VertAlpha. Odd rows shift half
        // a cell in X. Reads Verts0 when LatestVerts is 0, else Verts1.
        public static byte[] FillVertexBuffer(UE2FluidSurface f, bool openGL)
        {
            RefuseSquare(f, "FluidSurfaceInfo FillVertexBuffer");
            int X = f.FluidXSize, Y = f.FluidYSize;
            var b = new byte[X * Y * VertexStride];
            int o = 0;
            float[] V = f.LatestVerts == 0 ? f.Verts0 : f.Verts1;
            uint full = Colour(f, openGL), edge = full & 0x00ffffffu;
            float ox = f.FluidOrigin.x, oy = f.FluidOrigin.y, oz = f.FluidOrigin.z;
            double sp = f.FluidGridSpacing;
            double xm = X - 0.5;
            float uScale = F(1.0 / xm);
            float lastRowY = F((double)(Y - 1) * sp * Hex + oy);
            float lastColX = F((double)(X - 1) * sp + ox);
            float oddFirstX = F(sp * 0.5 + ox);
            float oddLastX = F(xm * sp + ox);
            double hReg = sp * Hex;
            float h = F(hReg);
            float nz = F(hReg * sp * 4.0);
            for (int x = 0; x < X; x++)
                Put(b, ref o, F(x * sp + ox), oy, oz, 0f, 0f, 1f, edge, F((double)x * f.UTiles * uScale + f.UOffset), f.VOffset);
            for (int y = 1; y < Y - 1; y++)
            {
                float v = F((double)y * f.VTiles / (Y - 1) + f.VOffset);
                float py = F((double)y * sp * Hex + oy);
                bool odd = (y & 1) != 0;
                if (odd) Put(b, ref o, oddFirstX, py, oz, 0f, 0f, 1f, edge, F((double)uScale * f.UTiles * 0.5 + f.UOffset), v);
                else Put(b, ref o, ox, py, oz, 0f, 0f, 1f, edge, f.UOffset, v);
                for (int x = 1; x < X - 1; x++)
                {
                    double xx = odd ? x + 0.5 : x;
                    int i = y * X + x, up = (y + 1) * X + x, dn = (y - 1) * X + x;
                    double c = V[i], hs = f.FluidHeightScale;
                    double a = (V[i - 1] - c) * hs;
                    double bU = (V[up + (odd ? 0 : -1)] - c) * hs;   // odd: above-left is x, above-right x + 1; even: x - 1, x
                    double cU = (V[up + (odd ? 1 : 0)] - c) * hs;
                    double d = (V[i + 1] - c) * hs;
                    float e = F((V[dn + (odd ? 1 : 0)] - c) * hs);
                    float g = F((V[dn + (odd ? 0 : -1)] - c) * hs);
                    double nx = ((((a * h + a * h) - (d * h + d * h)) + bU * h) - cU * h) + g * (double)h - e * (double)h;
                    double ny = (((g - (cU + bU)) + e) * sp) * 1.5;
                    uint col = (full & 0x00ffffffu) | ((uint)f.VertAlpha[i] << 24);
                    Put(b, ref o, F(xx * sp + ox), py, F(V[i] * hs + oz), F(nx), F(ny), nz, col, F(xx * f.UTiles * uScale + f.UOffset), v);
                }
                if (odd) Put(b, ref o, oddLastX, py, oz, 0f, 0f, 1f, edge, F((double)f.UOffset + f.UTiles), v);
                else Put(b, ref o, lastColX, py, oz, 0f, 0f, 1f, edge, F((double)(X - 1) * f.UTiles * uScale + f.UOffset), v);
            }
            bool lastOdd = ((Y - 1) & 1) != 0;
            float vLast = F((double)f.VOffset + f.VTiles);
            for (int x = 0; x < X; x++)
            {
                double xx = lastOdd ? x + 0.5 : x;
                Put(b, ref o, F(xx * sp + ox), lastRowY, oz, 0f, 0f, 1f, edge, F(xx * f.UTiles * uScale + f.UOffset), vLast);
            }
            return b;
        }

        // Original: Engine.dll ?FillIndexBuffer@AFluidSurfaceInfo@@QAEXPAX@Z [HP3 0x1040e670] (thunk 0x10302d6a)
        // Two triangles per cell, (X - 1) * (Y - 1) cells; the diagonal follows the row's parity.
        public static ushort[] FillIndexBuffer(UE2FluidSurface f)
        {
            RefuseSquare(f, "FluidSurfaceInfo FillIndexBuffer");
            int X = f.FluidXSize, Y = f.FluidYSize;
            var r = new ushort[Math.Max(0, (X - 1) * (Y - 1)) * 6];
            int k = 0;
            for (int y = 0; y < Y - 1; y++)
                for (int x = 0; x < X - 1; x++)
                {
                    ushort a = (ushort)(X * y + x), b = (ushort)(X * (y + 1) + x);
                    if ((y & 1) == 0) { r[k++] = a; r[k++] = b; r[k++] = (ushort)(a + 1); r[k++] = b; r[k++] = (ushort)(b + 1); r[k++] = (ushort)(a + 1); }
                    else { r[k++] = a; r[k++] = (ushort)(b + 1); r[k++] = (ushort)(a + 1); r[k++] = a; r[k++] = b; r[k++] = (ushort)(b + 1); }
                }
            return r;
        }

        // Original: Engine.dll ?SimpleFillVertexBuffer@AFluidSurfaceInfo@@QAEXPAX@Z [HP3 0x1040f290] (thunk 0x1030adad)
        // The bounding box's four corners at the origin's Z, flat, colour alpha 0, the texture's tiling at the corners.
        public static byte[] SimpleFillVertexBuffer(UE2FluidSurface f, bool openGL)
        {
            var b = new byte[4 * VertexStride];
            int o = 0;
            uint c = Colour(f, openGL) & 0x00ffffffu;
            FBox bb = f.FluidBoundingBox;
            float z = f.FluidOrigin.z, u1 = F((double)f.UOffset + f.UTiles), v1 = F((double)f.VOffset + f.VTiles);
            Put(b, ref o, bb.Min.x, bb.Min.y, z, 0f, 0f, 1f, c, f.UOffset, f.VOffset);
            Put(b, ref o, bb.Max.x, bb.Min.y, z, 0f, 0f, 1f, c, u1, f.VOffset);
            Put(b, ref o, bb.Min.x, bb.Max.y, z, 0f, 0f, 1f, c, f.UOffset, v1);
            Put(b, ref o, bb.Max.x, bb.Max.y, z, 0f, 0f, 1f, c, u1, v1);
            return b;
        }

        // Original: Engine.dll ?Render@AFluidSurfaceInfo@@QAEXPAVFDynamicActor@@PAVFLevelSceneNode@@PAV?$TList@PAVFDynamicLight@@@@PAVFRenderInterface@@@Z [HP3 0x10411c60]
        // One dynamic stream (FillVertexBuffer, or the bounding box quad of SimpleFillVertexBuffer when the level's
        // PhysicsDetailLevel is 0) drawn as one triangle list in the actor's LocalToWorld. Refused (no shipped trigger):
        // bUseNoRenderZ, bShowBoundingBox (the editor box line batch), lighting from the Base.
        public static void Render(UE2FluidSurface f, UE2FluidView v, UE2RenderList ri)
        {
            if (f.bUseNoRenderZ) throw new NotSupportedException("FluidSurfaceInfo Render: bUseNoRenderZ (no shipped fluid sets it, not ported)");
            if (f.bShowBoundingBox) throw new NotSupportedException("FluidSurfaceInfo Render: bShowBoundingBox (no shipped fluid sets it, not ported)");
            if (f.FluidXSize <= 0 || f.FluidYSize <= 0 || f.Verts0.Length <= 0) return;
            bool simple = v.PhysicsDetail == 0;
            var stream = new UE2VertexStream { Owner = f, Kind = "FluidVertexStream", Stride = VertexStride, Components = StreamComponents };   // GetRevision [0x104106c0]: +0x14, 0 from the ctor
            byte[] vb = simple ? SimpleFillVertexBuffer(f, v.OpenGL) : FillVertexBuffer(f, v.OpenGL);
            stream.Data = new float[vb.Length / 4];
            Buffer.BlockCopy(vb, 0, stream.Data, 0, vb.Length);
            var ib = new UE2IndexBuffer { Owner = f, Kind = "FluidIndexBuffer", Indices = simple ? SimpleFillIndexBuffer() : FillIndexBuffer(f) };
            ri.PushState();
            ri.SetTransform(0, f.LocalToWorld);
            if (f.LightingFromBase) throw new NotSupportedException("FluidSurfaceInfo Render: lighting from the Base (GetAmbientLightingActor, not ported)");
            if (!f.bUnlit && v.IsLit)
            {
                float hx = F(((double)f.FluidBoundingBox.Max.x - f.FluidBoundingBox.Min.x) * 0.5);
                float hy = F(((double)f.FluidBoundingBox.Max.y - f.FluidBoundingBox.Min.y) * 0.5);
                float r = hx < hy ? hy : hx;   // FUN_103dab80 [HP3 0x103dab80]: fld a; fcomp b; C0 -> b, else a
                ri.EnableLighting(true, true, true, null, v.RendMap == 7, new FSphere4(0f, 0f, 0f, r));
                for (int i = 0; i < v.Lights.Count; i++) ri.SetLight(i, v.Lights[i], 1f);
            }
            else ri.EnableLighting(false, false, false, null, false, new FSphere4(0f, 0f, 0f, 0f));
            ri.SetMaterial(v.IsWire ? v.WireShader : f.Skin0);
            ri.SetDynamicStream(0, stream);
            ri.SetDynamicIndexBuffer(ib, UE2RenderList.DynamicBase);
            if (simple) ri.DrawPrimitive(0, UE2RenderList.DynamicIndexBase, 2, 0, 3);
            else ri.DrawPrimitive(0, UE2RenderList.DynamicIndexBase, (f.FluidYSize * 2 - 2) * (f.FluidXSize - 1), 0, f.FluidXSize * f.FluidYSize - 1);
            ri.PopState();
        }

        // Original: Engine.dll ?SimpleFillIndexBuffer@AFluidSurfaceInfo@@QAEXPAX@Z [HP3 0x1040e620] (thunk 0x1030c964)
        public static ushort[] SimpleFillIndexBuffer() => new ushort[] { 0, 3, 1, 0, 2, 3 };
    }

    // What AFluidSurfaceInfo::Tick reads of the level: GIsEditor, the XLevel's LevelInfo PhysicsDetailLevel (null without
    // one), Level->TimeSeconds (+0x488), the game's appRand stream, and the count UpdateOscillatorList would append.
    public sealed class UE2FluidLevel
    {
        public bool GIsEditor;
        public int? PhysicsDetail;
        public float TimeSeconds;
        public MsvcRandom Rng;
        public int Oscillators;
    }

    // The view of one AFluidSurfaceInfo::Render call: the viewport's mode (actor +0x5d0 RendMap, UViewport::IsWire / IsLit),
    // the frame's light list (TList<FDynamicLight*>, in order), the level's PhysicsDetailLevel (null without a level),
    // GIsOpenGL, and the static wireframe UShader Render uses under IsWire ([HP3 0x107e83f8], built once: the renderer's).
    public sealed class UE2FluidView
    {
        public int RendMap;
        public bool IsWire, IsLit, OpenGL;
        public System.Collections.Generic.List<object> Lights = new();
        public int? PhysicsDetail;
        public object WireShader;
    }
}

namespace HP1.UEScript
{
    public partial class UEOctreeActor
    {
        static readonly int K_bDisturbFluidSurface = UEHp3View.Key("bDisturbFluidSurface");
        bool _bDisturbFluidSurface; public bool bDisturbFluidSurface { get => Obj is null ? _bDisturbFluidSurface : UEHp3View.Z(Obj, K_bDisturbFluidSurface); set { if (Obj is null) _bDisturbFluidSurface = value; else UEHp3View.Set(Obj, K_bDisturbFluidSurface, value); } }   // 0x2c0: 0x20000
    }
}
