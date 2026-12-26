// HP3 (UE2) Core.dll helpers the particle emitter bodies call, ported from the HP3 Core.dll disassembly (D-93).
//
// PRECISION. No HP3 DLL sets the x87 control word: Core, Engine, WinDrv and Window contain no fldcw and import no
// _controlfp, and D3DDrv creates its device with D3DCREATE_FPU_PRESERVE (`bVar2 | 2` [HP3 D3DDrv 0x10016a1c]) and restores
// every word it changes. The game thread therefore runs at the Windows thread default 0x027F: PC53, round to nearest.
// At PC53 every x87 operation rounds to the IEEE double grid (the extended exponent range never matters for these
// values), so a register chain is C# `double` arithmetic, one operation at a time, and each `fstp dword` is a cast to
// float. RESIDUAL UNKNOWN: hppoa.exe is encrypted; if its startup code changed the control word, the chains differ
// (tools/hp3/emitter_judge.py --fpcw 0x037f measures how much). To be confirmed by the live probe (read FPCW in
// AEmitter::Tick).
//
// RANDOM. appFrand/appRand draw from msvcr70 rand() (the game's process-wide stream, HP1.Core.MsvcRandom); appSRand from
// Core's own seed GSRandSeed [HP3 Core 0x101d8b54] (UE2SRand).
using System;
using HP1.Core;

namespace HP1.UEScript.Render
{
    public struct FRange { public float Min, Max; public FRange(float min, float max) { Min = min; Max = max; } }
    public struct FRangeVector { public FRange X, Y, Z; }
    public struct FCoords { public UEVector Origin, X, Y, Z; }

    // Core's GSRandSeed (appSRandInit / appSRand).
    public sealed class UE2SRand { public uint Seed; }

    public static class UE2Math
    {
        static readonly float FrandScale = BitConverter.Int32BitsToSingle(0x38000100);   // [HP3 Core 0x10168e18]

        // Original: Core.dll ?appFrand@@YAMXZ [HP3 0x10118c40]
        // fild rand; fmul dword 1/32767: a 15-bit integer times a float, exact at PC53; returned in st0.
        public static double Frand(MsvcRandom r) => r.NextInt15() * (double)FrandScale;

        // Original: Core.dll ?appSRand@@YAMXZ [HP3 0x10119040]
        // Seed = Seed*0x0bb38435 + 0x3619636b; f = float bits (Seed & 0x7fffff) | bits(1.0f) in [1,2); st0 = f - floor(f).
        public static double SRand(UE2SRand s)
        {
            s.Seed = unchecked(s.Seed * 0x0bb38435u + 0x3619636bu);
            double f = BitConverter.Int32BitsToSingle((int)((s.Seed & 0x7fffffu) | 0x3f800000u));
            return f - Math.Floor(f);
        }

        // Original: Core.dll ?GetRand@FRange@@QBEMXZ [HP3 0x101057d0]
        // appFrand; fld Min; fsub Max; fmulp; fadd Max (st0).
        public static double GetRand(MsvcRandom r, in FRange g)
        {
            double f = Frand(r);
            return f * ((double)g.Min - g.Max) + g.Max;
        }

        // Original: Core.dll ?GetRand@FRangeVector@@QBE?AVFVector@@XZ [HP3 0x10105cb0]
        // The draws run Y, X, Z; each component is stored to float.
        public static UEVector GetRand(MsvcRandom r, in FRangeVector g)
        {
            float y = (float)GetRand(r, g.Y);
            float x = (float)GetRand(r, g.X);
            float z = (float)GetRand(r, g.Z);
            return new UEVector(x, y, z);
        }

        // Original: Core.dll ?GetCenter@FRange@@QBEMXZ [HP3 0x101057c0]   (Max + Min) * 0.5f, st0
        public static double GetCenter(in FRange g) => ((double)g.Max + g.Min) * 0.5;

        // Original: Core.dll ?GetMax@FRange@@QBEMXZ [HP3 0x1010c040]   `fcomp; test ah,1`: Min < Max or unordered -> Max
        public static float GetMax(in FRange g) => g.Min >= g.Max ? g.Min : g.Max;

        // Original: Core.dll ?GetMin@FRange@@QBEMXZ [HP3 0x1010c060]   `test ah,0x41; jp`: Min > Max or unordered -> Max
        public static float GetMin(in FRange g) => g.Min <= g.Max ? g.Min : g.Max;

        // Original: Core.dll ?Size@FRange@@QBEMXZ [HP3 0x1010c080]   GetMax() - GetMin(), one fsub in the register
        public static double Size(in FRange g) => (double)GetMax(g) - GetMin(g);

        // Original: Core.dll ?appFloor@@YAHM@Z [HP3 0x10118c70]   floor (msvcr70) then _ftol2
        public static int Floor(float v) => Ftol(Math.Floor((double)v));

        // Original: Core.dll ?appFractional@@YAMM@Z [HP3 0x10118cd0]   v - (int)floor(v), st0
        public static double Fractional(float v) => v - (double)Ftol(Math.Floor((double)v));

        // Original: Core.dll ?appRound@@YAHM@Z [HP3 Core 0x10118cb0]   _ftol2(floor((double)f + 0.5))
        public static int AppRound(float f) => Ftol(Math.Floor((double)f + 0.5));

        // _ftol2 [HP3 Engine 0x105f8858] [HP3 Core 0x10159950]: truncation of st0 toward zero; the low dword of the int64
        // (NaN, inf and out-of-range give 0x80000000 from fistp's indefinite integer).
        public static int Ftol(double v)
        {
            if (double.IsNaN(v) || v >= 9.2233720368547758e18 || v < -9.2233720368547758e18) return int.MinValue;
            return unchecked((int)(long)Math.Truncate(v));
        }

        // msvcr70 _CIfmod [HP3 0x7c0082cf] (fprem loop): HP1.Core.UEX87Transcendental.CIfmod.
        public static double Fmod(double x, double y) => UEX87Transcendental.CIfmod(x, y);

        // Original: Core.dll ?SizeSquared@FVector@@QBEMXZ [HP3 0x101041c0]   (x·x + y·y) + z·z, st0
        public static double SizeSquared(in UEVector v) => ((double)v.x * v.x + (double)v.y * v.y) + (double)v.z * v.z;

        // Original: Core.dll ?Size@FVector@@QBEMXZ [HP3 0x10104190]   fstp qword; appSqrt (fsqrt)
        public static double Size(in UEVector v) => Math.Sqrt(SizeSquared(v));

        // Original: Core.dll ?SafeNormal@FVector@@QBE?AV1@XZ [HP3 0x101337f0]
        // S = (x·x + y·y) + z·z; S < 1e-8 (qword) -> zero; else k = 1/sqrt(S): `fst` to float, and z takes the register
        // value [0x1013384c..0x10133850], x and y the stored float.
        public static UEVector SafeNormal(in UEVector v)
        {
            double s = SizeSquared(v);
            if (s < 1e-8) return default;
            double kd = 1.0 / Math.Sqrt(s);
            float k = (float)kd;
            return new UEVector((float)((double)k * v.x), (float)((double)k * v.y), (float)(kd * v.z));
        }

        // Original: Core.dll ?Normalize@FVector@@QAEHXZ [HP3 0x10104270]
        // S < 1e-8 or NaN (fcom; test ah, 1: C0 [0x10104291..0x1010429c]) -> unchanged, 0; else each axis times 1/sqrt(S)
        // kept in the register.
        public static bool Normalize(ref UEVector v)
        {
            double s = SizeSquared(v);
            if (!(s >= 1e-8)) return false;
            double k = 1.0 / Math.Sqrt(s);
            v = new UEVector((float)(k * v.x), (float)(k * v.y), (float)(k * v.z));
            return true;
        }

        // Original: Core.dll ??KFVector@@QBE?AV0@M@Z [HP3 0x10103eb0]   k = 1/s kept in st0 for z (fst to memory), the
        // stored k for y and x.
        // A zero vector over zero: k = +inf, 0·inf is invalid and x87 gives the indefinite 0xFFC00000 (Mul87).
        public static UEVector Div(in UEVector v, float s)
        {
            double k = 1.0 / s; float kf = (float)k;
            return new UEVector((float)Mul87(kf, v.x), (float)Mul87(kf, v.y), (float)Mul87(k, v.z));
        }

        // x87 fmul: an invalid product (0·inf) is the indefinite NaN (sign set); a NaN operand propagates as it is.
        static readonly double Indefinite = BitConverter.Int64BitsToDouble(unchecked((long)0xFFF8000000000000UL));
        static double Mul87(double a, double b)
        {
            double r = a * b;
            return double.IsNaN(r) && !double.IsNaN(a) && !double.IsNaN(b) ? Indefinite : r;
        }

        // Original: Core.dll ?MirrorByVector@FVector@@QBE?AV1@ABV1@@Z [HP3 0x101066c0]
        // d2 = ((n.y·v.y + n.x·v.x) + v.z·n.z) · 2 in the register; x = v.x - F(d2·n.x), y = v.y - F(d2·n.y), z = v.z - d2·n.z.
        public static UEVector MirrorByVector(in UEVector v, in UEVector n)
        {
            double d = ((double)n.y * v.y + (double)n.x * v.x) + (double)v.z * n.z;
            d += d;
            float px = (float)(d * n.x), py = (float)(d * n.y);
            return new UEVector((float)((double)v.x - px), (float)((double)v.y - py), (float)((double)v.z - d * n.z));
        }

        // Original: Core.dll ??XFVector@@QAE?AV0@ABV0@@Z [HP3 0x101040b0]   this *= other, per axis, stored
        public static UEVector Mul(in UEVector a, in UEVector b)
            => new UEVector((float)((double)b.x * a.x), (float)((double)b.y * a.y), (float)((double)b.z * a.z));

        // not exported: FUN_1031a3f0 [HP3 Engine 0x1031a3f0] (jmp thunk 0x1030ba14), FVector operator*(float, FVector)
        public static UEVector Scale(float s, in UEVector v)
            => new UEVector((float)((double)s * v.x), (float)((double)s * v.y), (float)((double)s * v.z));

        // GMath's sine table: HP3's own FGlobalMath ctor [HP3 Core 0x10132e30] (UEBspCollision.BrushCoords.SinTabHp3).
        public static float SinTab(int a) => BrushCoords.SinTabHp3[(a >> 2) & 0x3fff];
        public static float CosTab(int a) => BrushCoords.SinTabHp3[((a + 0x4000) >> 2) & 0x3fff];

        // Original: Core.dll ?SinFloat@FGlobalMath@@QAEMM@Z [HP3 0x10106400]   tab[(ftol(F·65536·(1/2π)) >> 2) & 0x3fff]
        public static float SinFloat(float f) => SinTab(Ftol((double)f * 65536.0 * 0.15915494309189535));

        // Original: Core.dll ?CosFloat@FGlobalMath@@QAEMM@Z [HP3 0x10106430]   tab[((0x4000 - ftol(F·65536·(-1/2π))) >> 2)]
        public static float CosFloat(float f) => BrushCoords.SinTabHp3[((0x4000 - Ftol((double)f * 65536.0 * -0.15915494309189535)) >> 2) & 0x3fff];

        // Original: Core.dll ?RotateAngleAxis@FVector@@QBE?AV1@HABV1@@Z [HP3 0x10106780]
        public static UEVector RotateAngleAxis(in UEVector v, int angle, in UEVector ax)
        {
            float s = SinTab(angle), c = CosTab(angle);
            float xy = (float)((double)ax.y * ax.x);
            double yz = (double)ax.z * ax.y;
            float zx = (float)((double)ax.z * ax.x);
            float sx = (float)((double)s * ax.x), sy = (float)((double)s * ax.y), sz = (float)((double)s * ax.z);
            float omc = (float)(1.0 - c);
            float omcYz = (float)(omc * yz);
            float omcZx = (float)((double)omc * zx);
            double rz = (((double)ax.z * ax.z) * omc + c) * v.z;
            rz += ((double)omcZx - sy) * v.x;
            rz += ((double)omcYz + sx) * v.y;
            float omcXy = (float)((double)omc * xy);
            double ry = (((double)ax.y * ax.y) * omc + c) * v.y;
            ry += ((double)omcYz - sx) * v.z;
            ry += ((double)omcXy + sz) * v.x;
            double rx = (((double)ax.x * ax.x) * omc + c) * v.x;
            rx += ((double)omcZx + sy) * v.z;
            rx += ((double)omcXy - sz) * v.y;
            return new UEVector((float)rx, (float)ry, (float)rz);
        }

        // not exported: FUN_10106500 [HP3 Core 0x10106500] (TransformVectorBy's body): (v.x·A.x + v.y·A.y) + v.z·A.z per axis.
        public static UEVector TransformVectorBy(in UEVector v, in FCoords c)
            => new UEVector(
                (float)(((double)v.x * c.X.x + (double)v.y * c.X.y) + (double)v.z * c.X.z),
                (float)(((double)v.x * c.Y.x + (double)v.y * c.Y.y) + (double)v.z * c.Y.z),
                (float)(((double)v.x * c.Z.x + (double)v.y * c.Z.y) + (double)v.z * c.Z.z));

        // not exported: FUN_10106480 [HP3 Core 0x10106480] (TransformPointBy's body): the same on v - Origin in the register.
        public static UEVector TransformPointBy(in UEVector v, in FCoords c)
        {
            double x = (double)v.x - c.Origin.x, y = (double)v.y - c.Origin.y, z = (double)v.z - c.Origin.z;
            return new UEVector(
                (float)((x * c.X.x + y * c.X.y) + z * c.X.z),
                (float)((x * c.Y.x + y * c.Y.y) + z * c.Y.z),
                (float)((x * c.Z.x + y * c.Z.y) + z * c.Z.z));
        }

        // Original: Core.dll ??XFCoords@@QAEAAV0@ABV0@@Z [HP3 0x10106d00]   Origin by point, axes by vector
        public static FCoords Mul(in FCoords a, in FCoords b) => new FCoords
        {
            Origin = TransformPointBy(a.Origin, b),
            X = TransformVectorBy(a.X, b),
            Y = TransformVectorBy(a.Y, b),
            Z = TransformVectorBy(a.Z, b),
        };

        // GMath.UnitCoords [HP3 Core GMath+0x18].
        public static readonly FCoords Unit = new FCoords { X = new UEVector(1, 0, 0), Y = new UEVector(0, 1, 0), Z = new UEVector(0, 0, 1) };

        // Original: Core.dll ??XFCoords@@QAEAAV0@ABVFRotator@@@Z [HP3 0x10106df0]   *= yaw, *= pitch, *= roll
        // Original: Core.dll ??DFCoords@@QBE?AV0@ABVFRotator@@@Z [HP3 0x10107100]   a copy, then *= R
        public static FCoords Mul(in FCoords a, in UERotator r)
        {
            float sy = SinTab(r.Yaw), cy = CosTab(r.Yaw);
            var yaw = new FCoords { X = new UEVector(cy, sy, 0), Y = new UEVector(-sy, cy, 0), Z = new UEVector(0, 0, 1) };
            float sp = SinTab(r.Pitch), cp = CosTab(r.Pitch);
            var pitch = new FCoords { X = new UEVector(cp, 0, sp), Y = new UEVector(0, 1, 0), Z = new UEVector(-sp, 0, cp) };
            float sr = SinTab(r.Roll), cr = CosTab(r.Roll);
            var roll = new FCoords { X = new UEVector(1, 0, 0), Y = new UEVector(0, cr, -sr), Z = new UEVector(0, sr, cr) };
            return Mul(Mul(Mul(a, yaw), pitch), roll);
        }

        // Original: Core.dll ??_0FCoords@@QAEAAV0@ABVFRotator@@@Z [HP3 0x101071c0]   *= roll, pitch, yaw, each transposed
        // Original: Core.dll ??KFCoords@@QBE?AV0@ABVFRotator@@@Z [HP3 0x101074d0]   a copy, then /= R
        public static FCoords Div(in FCoords a, in UERotator r)
        {
            float sr = SinTab(r.Roll), cr = CosTab(r.Roll);
            var roll = new FCoords { X = new UEVector(1, 0, 0), Y = new UEVector(0, cr, sr), Z = new UEVector(0, -sr, cr) };
            float sp = SinTab(r.Pitch), cp = CosTab(r.Pitch);
            var pitch = new FCoords { X = new UEVector(cp, 0, -sp), Y = new UEVector(0, 1, 0), Z = new UEVector(sp, 0, cp) };
            float sy = SinTab(r.Yaw), cy = CosTab(r.Yaw);
            var yaw = new FCoords { X = new UEVector(cy, -sy, 0), Y = new UEVector(sy, cy, 0), Z = new UEVector(0, 0, 1) };
            return Mul(Mul(Mul(a, roll), pitch), yaw);
        }

        // Original: Core.dll ?Rotation@FVector@@QAE?AVFRotator@@XZ [HP3 0x101330a0]
        // Yaw = ftol(atan2(y, x)·(32768/π)), Pitch = ftol(atan2(z, sqrt(x·x + y·y))·(32768/π)), Roll 0. fpatan through
        // HP1.Core.UEX87Transcendental (correctly rounded at 64 bits), then to the double grid of PC53.
        public static UERotator Rotation(in UEVector v)
        {
            const double k = 10430.219195527361;   // qword [HP3 Core 0x1016a470]
            int yaw = Ftol(UEX87Transcendental.Fpatan(X87Ext.From((double)v.y), X87Ext.From((double)v.x)).ToDouble() * k);
            double h = Math.Sqrt((double)v.x * v.x + (double)v.y * v.y);
            int pitch = Ftol(UEX87Transcendental.Fpatan(X87Ext.From((double)v.z), X87Ext.From(h)).ToDouble() * k);
            return new UERotator(pitch, yaw, 0);
        }

        // Original: Core.dll ??YFBox@@QAEAAV0@ABVFVector@@@Z [HP3 0x1010cb90]
        // Valid: Min = (Min <= P ? Min : P), Max = (Max < P or unordered ? P : Max) per axis; invalid: Min = Max = P, valid.
        public static void Add(ref FBox b, in UEVector p)
        {
            if (b.IsValid == 0) { b.Min = p; b.Max = p; b.IsValid = 1; return; }
            b.Min.x = b.Min.x <= p.x ? b.Min.x : p.x; b.Min.y = b.Min.y <= p.y ? b.Min.y : p.y; b.Min.z = b.Min.z <= p.z ? b.Min.z : p.z;
            b.Max.x = b.Max.x >= p.x ? b.Max.x : p.x; b.Max.y = b.Max.y >= p.y ? b.Max.y : p.y; b.Max.z = b.Max.z >= p.z ? b.Max.z : p.z;
        }

        // Original: Core.dll ?Init@FBox@@QAEXXZ [HP3 0x10105ec0]   Min = Max = 0, IsValid = 0
        public static FBox BoxInit() => default;

        // Original: Core.dll ??0FSphere@@QAE@PBVFVector@@H@Z [HP3 Core 0x101341e0]
        // (0,0,0,0); with points: FBox(Points, Count) [Core 0x101337b0] (zero, invalid, then += each point); the centre is
        // the box's (Min + Max) * 0.5 per axis (x and y sums stored as floats first, z kept on the x87 stack); W = the largest
        // (dy^2 + dz^2) + dx^2 strictly above W, then sqrt(W) * 1.0010000467300415 (the double at Core 0x1016a550).
        // 53-bit x87 precision, as the rest of the emitter port (stage_emitter.md STOP 2).
        public static FSphere Sphere(ReadOnlySpan<UEVector> p)
        {
            var s = new FSphere();
            if (p.Length == 0) return s;
            FBox b = default;
            foreach (var v in p) Add(ref b, v);
            double zs = (double)b.Max.z + b.Min.z;
            float ys = (float)((double)b.Max.y + b.Min.y), xs = (float)((double)b.Min.x + b.Max.x);
            s.X = (float)((double)xs * 0.5); s.Y = (float)((double)ys * 0.5); s.Z = (float)(zs * 0.5);
            foreach (var v in p)
            {
                double dx = (double)s.X - v.x, dy = (double)s.Y - v.y, dz = (double)s.Z - v.z;
                double d = (dy * dy + dz * dz) + dx * dx;
                if (d > s.W) s.W = (float)d;
            }
            s.W = (float)(Math.Sqrt((double)s.W) * 1.0010000467300415);
            return s;
        }

        // Original: Core.dll ??YFBox@@QAEAAV0@ABV0@@Z [HP3 0x1010ccc0]   both valid: Min/Max per axis as in += FVector;
        // otherwise *this = Other (a valid box plus an invalid one becomes the invalid one)
        // Original: Core.dll ??HFBox@@QBE?AV0@ABV0@@Z [HP3 0x1010cda0]   a copy, then += Other
        public static FBox Add(in FBox a, in FBox o)
        {
            if (a.IsValid == 0 || o.IsValid == 0) return o;
            FBox b = a;
            b.Min.x = a.Min.x <= o.Min.x ? a.Min.x : o.Min.x; b.Min.y = a.Min.y <= o.Min.y ? a.Min.y : o.Min.y; b.Min.z = a.Min.z <= o.Min.z ? a.Min.z : o.Min.z;
            b.Max.x = a.Max.x >= o.Max.x ? a.Max.x : o.Max.x; b.Max.y = a.Max.y >= o.Max.y ? a.Max.y : o.Max.y; b.Max.z = a.Max.z >= o.Max.z ? a.Max.z : o.Max.z;
            return b;
        }

        // not exported: FUN_10345050 [HP3 Engine 0x10345050] (jmp thunk 0x1030433b; called from UParticleEmitter::SpawnParticle
        // 0x10464f1b), Clamp(X, Min, Max): X < Min -> Min, X < Max -> X, else Max
        public static float Clamp(float x, float lo, float hi) => x < lo ? lo : (x < hi ? x : hi);

        // FMatrix: float[16], M[row][col] at row * 4 + col; a point is a row vector (the translation is row 3).
        // Original: Core.dll ??DFMatrix@@QBE?AV0@V0@@Z [HP3 0x10107e80]
        // R = A * B. Each element is summed in the register and stored once; the order of the four products is the body's:
        // row 0: ((A00 B0j + A01 B1j) + A03 B3j) + A02 B2j; rows 1..3: ((Ai3 B3j + Ai2 B2j) + Ai0 B0j) + Ai1 B1j.
        // into (allocation only, NOT ORIGINAL): the array the result is written to, every element (not one of the operands);
        // null: a new one. A caller whose result does not outlive the tick passes UE2TickScratch.M16().
        public static float[] MatMul(float[] a, float[] b, float[] into = null)
        {
            var r = into ?? new float[16];
            for (int i = 0; i < 4; i++)
                for (int j = 0; j < 4; j++)
                {
                    double a0 = (double)a[i * 4] * b[j], a1 = (double)a[i * 4 + 1] * b[4 + j], a2 = (double)a[i * 4 + 2] * b[8 + j], a3 = (double)a[i * 4 + 3] * b[12 + j];
                    r[i * 4 + j] = (float)(i == 0 ? ((a0 + a1) + a3) + a2 : ((a3 + a2) + a0) + a1);
                }
            return r;
        }

        public static float[] TranslationMatrix(float x, float y, float z, float[] into = null) => UEHp3Matrix.Set(into, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, x, y, z, 1);

        // Original: Engine.dll not exported: FUN_103da7a0 [HP3 0x103da7a0] (FRotationMatrix::FRotationMatrix(FRotator); thunk
        // 0x1030924b, called by UBeamEmitter::UpdateParticles at 0x103edb6b)
        public static float[] RotationMatrix(UERotator rot, float[] into = null)
        {
            double sr = SinTab(rot.Roll), sp = SinTab(rot.Pitch), sy = SinTab(rot.Yaw);
            float cr = CosTab(rot.Roll), cp = CosTab(rot.Pitch), cy = CosTab(rot.Yaw);
            float t = (float)(cr * sy);
            double cycr = (double)cy * cr;
            return UEHp3Matrix.Set(into,
                (float)((double)cy * cp), (float)(cp * sy), (float)sp, 0,
                (float)((double)cy * sp * sr - t), (float)(sy * sp * sr + cycr), (float)-(cp * sr), 0,
                (float)-(cycr * sp + sy * sr), (float)((double)cy * sr - (double)t * sp), (float)((double)cp * cr), 0,
                0, 0, 0, 1);
        }

        // Original: Core.dll ?TransformBy@FBox@@QBE?AV1@ABVFMatrix@@@Z [HP3 0x1010cf70]
        // The eight corners (x outer, y, z inner; Min before Max), each ((x M0c + y M1c) + z M2c) + M3c stored to float,
        // added to an empty box.
        public static FBox TransformBy(in FBox b, float[] m)
        {
            FBox r = default;
            for (int i = 0; i < 2; i++)
                for (int j = 0; j < 2; j++)
                    for (int k = 0; k < 2; k++)
                    {
                        float x = i == 0 ? b.Min.x : b.Max.x, y = j == 0 ? b.Min.y : b.Max.y, z = k == 0 ? b.Min.z : b.Max.z;
                        Add(ref r, new UEVector(
                            (float)((((double)x * m[0] + (double)y * m[4]) + (double)z * m[8]) + m[12]),
                            (float)((((double)x * m[1] + (double)y * m[5]) + (double)z * m[9]) + m[13]),
                            (float)((((double)x * m[2] + (double)y * m[6]) + (double)z * m[10]) + m[14])));
                    }
            return r;
        }

        // Original: Core.dll ?GetCenter@FBox@@QBE?AVFVector@@XZ [HP3 0x10105fe0]   (Max + Min) * 0.5f; the z sum is stored first
        public static UEVector GetCenter(in FBox b) => new UEVector(
            (float)(((double)b.Max.x + b.Min.x) * 0.5), (float)(((double)b.Max.y + b.Min.y) * 0.5), (float)((double)(float)((double)b.Max.z + b.Min.z) * 0.5));

        // Original: Core.dll ?GetExtent@FBox@@QBE?AVFVector@@XZ [HP3 0x10106040]   (Max - Min) * 0.5f; the z difference stored first
        public static UEVector GetExtent(in FBox b) => new UEVector(
            (float)(((double)b.Max.x - b.Min.x) * 0.5), (float)(((double)b.Max.y - b.Min.y) * 0.5), (float)((double)(float)((double)b.Max.z - b.Min.z) * 0.5));

        // Original: Core.dll ?Intersect@FBox@@QBE_NABV1@@Z [HP3 0x10106130]   per axis Min <= Other.Max and Other.Min <= Max
        // (fcomp, C0|C3: an unordered compare passes); IsValid is not read.
        public static bool Intersect(in FBox a, in FBox o)
        {
            static bool Le(float x, float y) => !(x > y);
            return Le(a.Min.x, o.Max.x) && Le(o.Min.x, a.Max.x) && Le(a.Min.y, o.Max.y) && Le(o.Min.y, a.Max.y)
                && Le(a.Min.z, o.Max.z) && Le(o.Min.z, a.Max.z);
        }

        // Original: Core.dll ?TransformBy@FBox@@QBE?AV1@ABVFCoords@@@Z [HP3 0x1010cde0]
        // The eight corners (x outer, y, z inner; Min before Max), each TransformPointBy (the corner stored as floats first),
        // added to an empty box.
        public static FBox TransformBy(in FBox b, in FCoords c)
        {
            FBox r = default;
            for (int i = 0; i < 2; i++)
                for (int j = 0; j < 2; j++)
                    for (int k = 0; k < 2; k++)
                        Add(ref r, TransformPointBy(new UEVector(i == 0 ? b.Min.x : b.Max.x, j == 0 ? b.Min.y : b.Max.y, k == 0 ? b.Min.z : b.Max.z), c));
            return r;
        }

        // Original: Core.dll ?ExpandBy@FBox@@QBE?AV1@M@Z [HP3 0x10105f60]   Max + W, Min - W, a valid box (FBox(Min, Max))
        public static FBox ExpandBy(in FBox b, float w) => new FBox
        {
            Min = new UEVector((float)((double)b.Min.x - w), (float)((double)b.Min.y - w), (float)((double)b.Min.z - w)),
            Max = new UEVector((float)((double)w + b.Max.x), (float)((double)w + b.Max.y), (float)((double)w + b.Max.z)),
            IsValid = 1,
        };
    }
}
