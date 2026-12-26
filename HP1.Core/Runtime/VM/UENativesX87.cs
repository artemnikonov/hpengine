// BODIES OF Core.dll ARITHMETIC exec NATIVES WHOSE INTERMEDIATES LIVE IN THE x87 REGISTER.
//
// The shipped process runs with PC = 64 (appEnableFastMath(0)): the product of two
// floats is exact, sum/difference rounds to a 64-bit mantissa, the result is
// one fstp dword rounding. Plain C# float arithmetic rounds EVERY step to
// float and differs by an ulp (VSize 63, Dot 167, Cross 252 corpus cases),
// and at boundaries also in script branches. X87Ext reproduces exactly these
// roundings (double rounding 64 -> 24, as the CPU does).
//
// RENDER WINDOW. Script that runs between appEnableFastMath(1) in URender::PreRender and appEnableFastMath(0) in
// PostRender (HUD, console: UEWorldFrameProducer.FastMathWindow) calls the same bodies with the FPU at PC24: every
// fmul/fadd/fsub/fdiv/fsqrt rounds the register to a 24-bit mantissa, the exponent stays the register's (15 bits).
// Each body below follows the window: the PC24 chain inside it (same instructions, same stores), the PC64 chain
// outside. R24 models one PC24 operation: the exact result of float-grid operands is computed in double and rounded
// once to 24 bits keeping the double's exponent. Double holds the exact product of two floats; for + - / sqrt of
// 24-bit operands the double rounding 53 -> 24 is innocuous (53 >= 2*24 + 2); every intermediate of these chains on
// float inputs lies in [2^-330, 2^260], inside the normal double range, so the register's wide exponent is kept.
// +-0 and +-inf propagate through double as through the x87 (IEEE); a NaN does not (.NET makes its CPU's default NaN
// where x87 makes the indefinite 0xFFC00000, and picks another operand of two NaNs), so every body with a non-finite
// input runs its chain in X87Ext (RW: the window's rounding), which carries NaN sign and payload as the FPU does.
//
// Oracle for all bodies: the real exec natives under unicorn,
// compared against the port registered as natives, also with FPCW 0x007F against the port with the
// window open (PC24). Addresses are given at each body.
using System;
using HP1.Core;
using Vector3 = HP1.UEScript.UEVector;

namespace HP1.UEScript
{
    internal static class X87
    {
        static X87Ext E(float f) => X87Ext.From(f);
        static X87Ext R(X87Ext v) => X87Ext.Round64(v);

        static bool Window => UEWorldFrameProducer.FastMathWindow;

        static double R24(double d) => X87Ext.Round24(d);

        static bool Finite(float f) => !float.IsNaN(f) && !float.IsInfinity(f);
        static bool Finite(Vector3 v) => Finite(v.x) && Finite(v.y) && Finite(v.z);
        // One register operation in the caller's window.
        static X87Ext RW(X87Ext v) => Window ? X87Ext.Round24(v) : X87Ext.Round64(v);

        // One x87 operation on two floats and one fstp dword (execAdd/Subtract/Multiply/Divide_FloatFloat, their
        // *Equal forms, the component loops of the vector natives): the C# float result is that value in both windows
        // (a single + - * / of floats rounds alike at 24, 53 or 64 bits then 24), except a NaN, whose sign and payload
        // follow the x87 rules (X87Ext). Checked against the real natives under unicorn, special operands crossed.
        public static float Add(float a, float b) { float r = a + b; return float.IsNaN(r) ? (E(a) + E(b)).ToFloat() : r; }
        public static float Sub(float a, float b) { float r = a - b; return float.IsNaN(r) ? (E(a) - E(b)).ToFloat() : r; }
        public static float Mul(float a, float b) { float r = a * b; return float.IsNaN(r) ? (E(a) * E(b)).ToFloat() : r; }
        public static float Div(float a, float b) { float r = a / b; return float.IsNaN(r) ? X87Ext.Div64(E(a), E(b)).ToFloat() : r; }
        public static Vector3 Add(Vector3 a, Vector3 b) => new Vector3(Add(a.x, b.x), Add(a.y, b.y), Add(a.z, b.z));
        public static Vector3 Sub(Vector3 a, Vector3 b) => new Vector3(Sub(a.x, b.x), Sub(a.y, b.y), Sub(a.z, b.z));
        public static Vector3 Mul(Vector3 a, float b) => new Vector3(Mul(a.x, b), Mul(a.y, b), Mul(a.z, b));
        public static Vector3 Mul(Vector3 a, Vector3 b) => new Vector3(Mul(a.x, b.x), Mul(a.y, b.y), Mul(a.z, b.z));
        // execSqrt 0x10139a00: appSqrt (bare fsqrt) of the argument, fstp dword; a NaN as the FPU makes it.
        public static float Sqrt(float a) { float r = (float)Math.Sqrt(a); return float.IsNaN(r) ? X87Ext.Sqrt64(E(a)).ToFloat() : r; }

        // execVSize 0x1013c763: fld Y; fld Z; Z·Z + Y·Y (faddp) + X·X; fstp qword;
        // appSqrt 0x10126100 (fld qword; fsqrt); fstp dword.
        // PC24: the same chain with every operation rounded to 24 bits = UEVector.Size24 with the operands in
        // (Z, Y, X) order ((Z*Z + Y*Y) + X*X); fstp qword of a 24-bit value is exact.
        public static float VSize(Vector3 v)
        {
            if (Window && Finite(v)) return Vector3.Size24(v.z, v.y, v.x);
            double sum = RW(RW(RW(E(v.z) * E(v.z)) + RW(E(v.y) * E(v.y))) + RW(E(v.x) * E(v.x))).ToDouble();
            return RW(X87Ext.Sqrt64(X87Ext.From(sum))).ToFloat();
        }

        // execDot_VectorVector 0x1013c09e: (Az·Bz + Ay·By) + Ax·Bx; fstp dword.
        public static float Dot(Vector3 a, Vector3 b)
        {
            if (!Finite(a) || !Finite(b))
                return RW(RW(RW(E(a.z) * E(b.z)) + RW(E(a.y) * E(b.y))) + RW(E(a.x) * E(b.x))).ToFloat();
            if (Window)
                return (float)R24(R24(R24((double)a.z * b.z) + R24((double)a.y * b.y)) + R24((double)a.x * b.x));
            var s = R(R(E(a.z) * E(b.z) + E(a.y) * E(b.y)) + E(a.x) * E(b.x));
            return s.ToFloat();
        }

        // execCross_VectorVector 0x1013c16e: X = Ay·Bz − Az·By, Y = Az·Bx − Ax·Bz,
        // Z = Ax·By − Ay·Bx; each is fsubp of two exact products, fstp dword.
        public static Vector3 Cross(Vector3 a, Vector3 b) => new Vector3(
            Diff(a.y, b.z, a.z, b.y), Diff(a.z, b.x, a.x, b.z), Diff(a.x, b.y, a.y, b.x));

        static float Diff(float p, float q, float r, float t)
        {
            if (!Finite(p) || !Finite(q) || !Finite(r) || !Finite(t)) return RW(RW(E(p) * E(q)) - RW(E(r) * E(t))).ToFloat();
            if (Window) return (float)R24(R24((double)p * q) - R24((double)r * t));
            return R(E(p) * E(q) - E(r) * E(t)).ToFloat();
        }

        // execLerp 0x10139f41: fld B; fsub A; fmul Alpha; fadd A; fstp dword.
        public static float Lerp(float alpha, float a, float b)
        {
            if (!Finite(alpha) || !Finite(a) || !Finite(b)) return RW(RW(RW(E(b) - E(a)) * E(alpha)) + E(a)).ToFloat();
            if (Window) return (float)R24(R24(R24((double)b - a) * alpha) + a);
            var d = R(E(b) - E(a));
            var m = R(d * E(alpha));
            return R(m + E(a)).ToFloat();
        }

        // FVector::SafeNormal (Core 0x1014f4e0), as exec natives call it: one owner, UEVector.normalized, which follows
        // the window (SafeNormal64 / SafeNormal24).
        public static Vector3 SafeNormal(Vector3 v) => Hp3 ? SafeNormalHp3(v) : v.normalized;

        static bool Hp3 => UEGameProfile.Current.Game == UEEdition.Game.HP3;

        // HP3's FVector::SafeNormal: S = (X·X + Y·Y) + Z·Z in the register; `fcom qword 1e-8 (0x101675e8); test ah, 5;
        // jp` -> the zero vector only when S < 1e-8 (a NaN S goes on); fstp qword, appSqrt [HP3 0x10118be0] (fsqrt),
        // fdivr 1.0f; `fst dword` Scale: Z times the register Scale, Y and X times the stored float, fstp dword each.
        // Original: Core.dll ?SafeNormal@FVector@@QBE?AV1@XZ [HP3 0x101337f0]
        static Vector3 SafeNormalHp3(Vector3 v)
        {
            X87Ext sum = RW(RW(RW(E(v.x) * E(v.x)) + RW(E(v.y) * E(v.y))) + RW(E(v.z) * E(v.z)));
            if ((X87Ext.Fcom(sum, X87Ext.From(1e-8)) & (X87Ext.C0 | X87Ext.C2)) == X87Ext.C0) return new Vector3(0f, 0f, 0f);
            X87Ext root = RW(X87Ext.Sqrt64(sum.IsFinite ? X87Ext.From(sum.ToDouble()) : sum));
            X87Ext scale = Window ? X87Ext.Div24(E(1f), root) : X87Ext.Div64(E(1f), root);
            X87Ext sf = E(scale.ToFloat());
            return new Vector3(RW(sf * E(v.x)).ToFloat(), RW(sf * E(v.y)).ToFloat(), RW(scale * E(v.z)).ToFloat());
        }

        // execDivide_VectorFloat 0x1013b526 / execDivideEqual_VectorFloat 0x1013c49f: `fld B; fdivr 1.0f`, the
        // reciprocal stays in the register; X*rv, Y*rv, Z*rv each fstp dword. PC64 keeps the port's float division
        // (UEVector operator /, judged by the same oracle); PC24 rounds the reciprocal and each product to 24 bits.
        public static Vector3 DivVectorFloat(Vector3 a, float b)
        {
            if (!Finite(a) || !Finite(b) || b == 0f)
            {
                X87Ext r87 = Window ? X87Ext.Div24(E(1f), E(b)) : X87Ext.Div64(E(1f), E(b));
                return new Vector3(RW(E(a.x) * r87).ToFloat(), RW(E(a.y) * r87).ToFloat(), RW(E(a.z) * r87).ToFloat());
            }
            if (!Window) return a / b;
            double rv = R24(1.0 / b);
            return new Vector3((float)R24(a.x * rv), (float)R24(a.y * rv), (float)R24(a.z * rv));
        }

        // execMirrorVectorByNormal 0x1013cd2e: N = FVector::SafeNormal(Normal)
        // (SafeNormal above, checked by the oracle against native Normal);
        // 2Ny, 2Nz — fstp dword, 2Nx stays in the register;
        // d = fstp dword((Ay·Ny + Az·Nz) + Ax·Nx);
        // X = fstp dword(Ax − 2Nx·d)   (product in the register),
        // Y = fstp dword(Ay − fstp dword(2Ny·d)), Z like Y.
        // PC24: every product and difference rounds to 24 bits; the same values are stored (d, 2Ny*d, 2Nz*d) and
        // 2Nx stays in the register (doubling is exact).
        public static Vector3 Mirror(Vector3 a, Vector3 normal)
        {
            Vector3 n = SafeNormal(normal);
            if (Hp3) return MirrorHp3(a, n);
            if (!Finite(a) || !Finite(n))
            {
                float dd = RW(RW(RW(E(a.y) * E(n.y)) + RW(E(a.z) * E(n.z))) + RW(E(a.x) * E(n.x))).ToFloat();
                float tyd = RW(E(2f * n.y) * E(dd)).ToFloat(), tzd = RW(E(2f * n.z) * E(dd)).ToFloat();
                return new Vector3(RW(E(a.x) - RW(E(2f * n.x) * E(dd))).ToFloat(), RW(E(a.y) - E(tyd)).ToFloat(),
                    RW(E(a.z) - E(tzd)).ToFloat());
            }
            if (Window)
            {
                float d24 = (float)R24(R24(R24((double)a.y * n.y) + R24((double)a.z * n.z)) + R24((double)a.x * n.x));
                float ty24 = (float)R24(2.0 * n.y * d24), tz24 = (float)R24(2.0 * n.z * d24);
                return new Vector3((float)R24(a.x - R24(2.0 * n.x * d24)), (float)R24((double)a.y - ty24),
                    (float)R24((double)a.z - tz24));
            }
            float d = R(R(E(a.y) * E(n.y) + E(a.z) * E(n.z)) + E(a.x) * E(n.x)).ToFloat();
            float ty = 2f * n.y * d, tz = 2f * n.z * d;      // doubling is exact, the product is one rounding
            float x = R(E(a.x) - E(2f * n.x) * E(d)).ToFloat();
            float y = R(E(a.y) - E(ty)).ToFloat();
            float z = R(E(a.z) - E(tz)).ToFloat();
            return new Vector3(x, y, z);
        }

        // HP3's chain: 2Nx, 2Ny, 2Nz in the register (2Nz stored as a dword); d = fstp dword((Ay·Ny + Az·Nz) + Ax·Nx);
        // 2Nx·d is stored as a dword, 2Ny·d and 2Nz·d stay in the register; X = Ax − stored, Y = Ay − 2Ny·d,
        // Z = Az − 2Nz·d, fstp dword each.
        // Original: Core.dll ?execMirrorVectorByNormal@UObject@@QAEXAAUFFrame@@QAX@Z [HP3 0x10126340]
        static Vector3 MirrorHp3(Vector3 a, Vector3 n)
        {
            X87Ext d = E(RW(RW(RW(E(a.y) * E(n.y)) + RW(E(a.z) * E(n.z))) + RW(E(a.x) * E(n.x))).ToFloat());
            float tx = RW(E(2f * n.x) * d).ToFloat();
            return new Vector3(RW(E(a.x) - E(tx)).ToFloat(), RW(E(a.y) - RW(E(2f * n.y) * d)).ToFloat(),
                RW(E(a.z) - RW(E(2f * n.z) * d)).ToFloat());
        }

        // UInput::Exec, AXIS branches (Engine, disasm 0x103a547b..0x103a54bd):
        // fld Delta; fmul A; fmul B; fadd [Value]; fstp [Value] — products and
        // sum in the register, one rounding on store. Hold calls it with B = 1
        // (multiplying by 1 is exact).
        public static float MulMulAdd(float a, float b, float c, float add)
        {
            return R(R(R(E(a) * E(b)) * E(c)) + E(add)).ToFloat();
        }

        // execMultiplyEqual_IntFloat 0x10137ba5: fild A; fmul B; _ftol.
        // |A| < 2^31, B is float: the product (<= 55 bits) is exact in a 64-bit
        // mantissa. _ftol: truncation; NaN/outside int64 -> 0x8000000000000000 (low
        // dword 0), otherwise the low dword.
        // PC24: fmul rounds the product to 24 bits before _ftol (X87Ext: the int*float product can have 55 bits, more
        // than double holds).
        public static int MulIntFloatFtol(int a, float b)
        {
            if (!Finite(b)) return 0;                        // inf·a and NaN are indefinite
            X87Ext prod = X87Ext.From(a) * E(b);
            return Ftol(RW(prod));   // exact at 64 bits (int32 x float24), rounded at HP3's 53
        }

        // execDivideEqual_IntFloat 0x10137c90..0x10137cc7: `fcomp 0.0f; test ah,0x40` (C3: B == 0 or NaN) ->
        // _ftol(0.0) = 0; otherwise `fild A; fdiv B; _ftol`: the quotient rounded to 64 bits (PC64; a double quotient
        // changed the low dword of large quotients, e.g. -223 / -5.9e-17) or to 24 bits (PC24). Div64 then Round24 is
        // the one PC24 rounding: a false tie needs |A/B - M| < 2^-64*M for a 25-bit midpoint M, but A - M*B is a
        // nonzero multiple of min(1, ulp(M)*ulp(B)), i.e. at least 2^-49*M*B. B = +-inf gives 0 (Div64).
        public static int DivIntFloatFtol(int a, float b)
        {
            if (b == 0f || float.IsNaN(b)) return 0;
            X87Ext q = X87Ext.Div64(X87Ext.From(a), E(b));
            return Ftol(Window ? X87Ext.Round24(q) : q);
        }

        // HP3 rotator / float: `fld 1.0f; fdiv B` once (the reciprocal stays in the register), per component
        // `fild A; fmul st, st(1)`, _ftol2 [HP3 0x10159950] (truncation; NaN, inf and outside int64 -> low dword 0).
        public static int MulIntRecipFtol(int a, float b)
        {
            X87Ext p = RW(X87Ext.From(a) * (Window ? X87Ext.Div24(E(1f), E(b)) : X87Ext.Div64(E(1f), E(b))));
            return p.IsFinite ? Ftol(p) : 0;
        }

        // ── v030 area B: Core math natives with no shipped call site (bodies from the disassembly) ──
        // Every operation runs in X87Ext at the window's precision (RW); NaN/inf flow as on the FPU.

        // execComplementEqual_FloatFloat 0x101390a0 (native 210, `~=`): fld A; fsub B; fcom 0.0f; C0 -> fchs;
        // fcomp qword 0.0001 (0x1017efe8); C0 -> 1 else 0. Unordered sets C0 in both compares: NaN ~= x is true.
        public static bool ComplementEqual(float a, float b)
        {
            X87Ext d = RW(E(a) - E(b));
            if ((X87Ext.Fcom(d, X87Ext.From(0f)) & 1) != 0) d = -d;
            // HP3 [0x10124450]: the same chain, the last compare `test ah, 5; jp` -> false when unordered.
            int c = X87Ext.Fcom(d, X87Ext.From(0.0001));
            return UEGameProfile.Current.Game == UEEdition.Game.HP3 ? (c & 0x45) == 1 : (c & 1) != 0;
        }

        // execSmerp 0x10139fd0 (native 248): a2 = α·α; h = a2·3.0f (0x1017eff4) − (a2·α + a2·α); fstp dword(A + (B − A)·h).
        public static float Smerp(float alpha, float a, float b)
        {
            X87Ext a2 = RW(E(alpha) * E(alpha));
            X87Ext t = RW(a2 * E(3f));
            X87Ext a3 = RW(a2 * E(alpha));
            X87Ext h = RW(t - RW(a3 + a3));
            return RW(RW(RW(E(b) - E(a)) * h) + E(a)).ToFloat();
        }

        // execInvert 0x1013c8d0 (native 227): FCoords(0, X, Y, Z).Inverse() (0x1014e700), the axes written back.
        // Inverse: RDet = 1.0f / ((Y.z·Z.x − Y.x·Z.z)·X.y + (Z.y·Y.x − Y.y·Z.x)·X.z + (Y.y·Z.z − Z.y·Y.z)·X.x) (fdivr,
        // kept in the register). Each result axis is a row (a, b, c)·RDet, a from the register, b and c stored as dwords
        // first; X' = row3, Y' = row2, Z' = row1 (stores 0x1014e74e..0x1014e842).
        // Original: Core.dll ?Inverse@FCoords@@QBE?AV1@XZ [HP3 0x10133120]
        public static (Vector3 X, Vector3 Y, Vector3 Z) Invert(Vector3 x, Vector3 y, Vector3 z)
        {
            X87Ext P(float p, float q) => RW(E(p) * E(q));
            X87Ext D(float p, float q, float r, float s) => RW(P(p, q) - P(r, s));
            bool hp3 = Hp3;
            X87Ext det = hp3
                ? RW(RW(RW(D(z.y, y.x, y.y, z.x) * E(x.z)) + RW(D(z.x, y.z, y.x, z.z) * E(x.y))) + RW(D(y.y, z.z, z.y, y.z) * E(x.x)))
                : RW(RW(RW(D(y.z, z.x, y.x, z.z) * E(x.y)) + RW(D(z.y, y.x, y.y, z.x) * E(x.z)))
                + RW(D(y.y, z.z, z.y, y.z) * E(x.x)));
            // HP3 Inverse [HP3 0x10133120]: the same rows and stores except b, kept in the register; the determinant in
            // (X.z, X.y, X.x) order, `fcom 0.0f; test ah, 0x44; jp` -> an exact zero becomes 1.0f.
            if (hp3 && X87Ext.Fcom(det, E(0f)) == X87Ext.C3) det = E(1f);
            X87Ext rdet = Window ? X87Ext.Div24(E(1f), det) : X87Ext.Div64(E(1f), det);
            Vector3 Row(X87Ext a, X87Ext b, X87Ext c) => new Vector3(RW(a * rdet).ToFloat(),
                RW((hp3 ? b : E(b.ToFloat())) * rdet).ToFloat(), RW(E(c.ToFloat()) * rdet).ToFloat());
            Vector3 r1 = Row(D(z.y, y.x, y.y, z.x), D(z.x, x.y, x.x, z.y), D(x.x, y.y, y.x, x.y));
            Vector3 r2 = Row(D(y.z, z.x, z.z, y.x), D(z.z, x.x, x.z, z.x), D(x.z, y.x, y.z, x.x));
            Vector3 r3 = Row(D(z.z, y.y, y.z, z.y), D(x.z, z.y, z.z, x.y), D(y.z, x.y, x.z, y.y));
            return (r3, r2, r1);
        }

        // HP3 FQuat::operator* (A * B), every component one register chain, fstp dword:
        // W = ((Aw·Bw − Bx·Ax) − Ay·By) − Az·Bz, Z = ((Bz·Aw + By·Ax) − Ay·Bx) + Az·Bw,
        // Y = ((By·Aw − Bz·Ax) + Ay·Bw) + Az·Bx, X = ((Aw·Bx + Ax·Bw) + Ay·Bz) − Az·By.
        // Original: Core.dll ??DFQuat@@QBE?AV0@ABV0@@Z [HP3 0x10107910]
        public static (float X, float Y, float Z, float W) QuatProduct((float X, float Y, float Z, float W) a,
            (float X, float Y, float Z, float W) b)
        {
            X87Ext P(float p, float q) => RW(E(p) * E(q));
            float w = RW(RW(RW(P(a.W, b.W) - P(b.X, a.X)) - P(a.Y, b.Y)) - P(a.Z, b.Z)).ToFloat();
            float z = RW(RW(RW(P(b.Z, a.W) + P(b.Y, a.X)) - P(a.Y, b.X)) + P(a.Z, b.W)).ToFloat();
            float y = RW(RW(RW(P(b.Y, a.W) - P(b.Z, a.X)) + P(a.Y, b.W)) + P(a.Z, b.X)).ToFloat();
            float x = RW(RW(RW(P(a.W, b.X) + P(a.X, b.W)) + P(a.Y, b.Z)) - P(a.Z, b.Y)).ToFloat();
            return (x, y, z, w);
        }

        // HP3 FQuat::RotateVector: c = q × v in the register (cz stored as a dword); W2 = dword(2W); t1 = dword(cx·W2),
        // t2 = cy·W2, t3 = dword(cz)·W2 in the register; k = dword(W·W − ((Z·Z + Y·Y) + X·X)); r1 = dword(vx·k + t1),
        // r2 = dword(vy·k + t2), r3 = dword(dword(vz·k) + t3); d2 = 2((vz·Z + vy·Y) + vx·X) in the register and as a
        // dword D2; out = (dword(dword(d2·X) + r1), dword(Y·D2 + r2), dword(Z·D2 + r3)).
        // Original: Core.dll ?RotateVector@FQuat@@QAE?AVFVector@@V2@@Z [HP3 0x10107c40]
        public static Vector3 QuatRotateVector((float X, float Y, float Z, float W) q, Vector3 v)
        {
            X87Ext cx = RW(RW(E(v.z) * E(q.Y)) - RW(E(v.y) * E(q.Z)));
            X87Ext cy = RW(RW(E(q.Z) * E(v.x)) - RW(E(v.z) * E(q.X)));
            float cz = RW(RW(E(v.y) * E(q.X)) - RW(E(q.Y) * E(v.x))).ToFloat();
            X87Ext w2 = E(RW(E(q.W) + E(q.W)).ToFloat());
            float t1 = RW(cx * w2).ToFloat();
            X87Ext t2 = RW(cy * w2), t3 = RW(E(cz) * w2);
            X87Ext k = E(RW(RW(E(q.W) * E(q.W)) - RW(RW(RW(E(q.Z) * E(q.Z)) + RW(E(q.Y) * E(q.Y))) + RW(E(q.X) * E(q.X)))).ToFloat());
            float r1 = RW(RW(E(v.x) * k) + E(t1)).ToFloat();
            float r2 = RW(RW(E(v.y) * k) + t2).ToFloat();
            float r3 = RW(E(RW(E(v.z) * k).ToFloat()) + t3).ToFloat();
            X87Ext d = RW(RW(RW(E(v.z) * E(q.Z)) + RW(E(v.y) * E(q.Y))) + RW(E(v.x) * E(q.X)));
            X87Ext d2 = RW(d + d), d2f = E(d2.ToFloat());
            return new Vector3(RW(E(RW(d2 * E(q.X)).ToFloat()) + E(r1)).ToFloat(), RW(RW(E(q.Y) * d2f) + E(r2)).ToFloat(),
                RW(RW(E(q.Z) * d2f) + E(r3)).ToFloat());
        }

        // C = A ^ B (each component `fmul; fmul; fsubp` in the register, fstp dword); S = (Cz_reg·Cz + Cy·Cy) + Cx·Cx (Z
        // keeps its register value: `fst dword` then `fmul dword`); L = appSqrt(qword S) (fsqrt), `fst dword` Lf;
        // `fcomp qword 1e-4 [0x10167778]; test ah, 5; jp`: L < 1e-4 -> (0, 0, 0, 1). Otherwise a = appAsin(qword Lf) (msvcr70
        // _CIasin); D = (Bz·Az + Ay·By) + Bx·Ax in the register; `fcomp dword 0.0f; jp`: D < 0 -> a = qword π [0x10169780] − a;
        // h = a·0.5f, `fst dword` hf; s = appSin(qword h); r = 1.0f / Lf in the register; X = (Cx·r)·s from the register,
        // Y = float(Cy·r)·s, Z = float(Cz·r)·s; W = appCos(qword hf). asin(±1) gives π/2 as 80 bits or as the double by the
        // sticky PE; h reaches only a dword and a qword store (a·0.5 is exact, and π − either form rounds to the same
        // double), so both give the same quaternion (toFloat).
        // Original: Core.dll ?execQuatFindBetween@UObject@@QAEXAAUFFrame@@QAX@Z [HP3 0x10127390]
        public static (float X, float Y, float Z, float W) QuatFindBetween(Vector3 a, Vector3 b)
        {
            X87Ext cxr = RW(RW(E(b.z) * E(a.y)) - RW(E(a.z) * E(b.y)));
            X87Ext cyr = RW(RW(E(a.z) * E(b.x)) - RW(E(b.z) * E(a.x)));
            X87Ext czr = RW(RW(E(b.y) * E(a.x)) - RW(E(a.y) * E(b.x)));
            float cx = cxr.ToFloat(), cy = cyr.ToFloat(), cz = czr.ToFloat();
            X87Ext sum = RW(RW(RW(czr * E(cz)) + RW(E(cy) * E(cy))) + RW(E(cx) * E(cx)));
            X87Ext len = RW(X87Ext.Sqrt64(sum.IsFinite ? X87Ext.From(sum.ToDouble()) : sum));
            if ((X87Ext.Fcom(len, X87Ext.From(1e-4)) & (X87Ext.C0 | X87Ext.C2)) == X87Ext.C0) return (0f, 0f, 0f, 1f);
            float lf = len.ToFloat();
            X87Ext ang = UEX87Transcendental.CIasin(X87Ext.From((double)lf), Window, toFloat: true);
            X87Ext dot = RW(RW(RW(E(b.z) * E(a.z)) + RW(E(a.y) * E(b.y))) + RW(E(b.x) * E(a.x)));
            if ((X87Ext.Fcom(dot, X87Ext.From(0f)) & (X87Ext.C0 | X87Ext.C2)) == X87Ext.C0) ang = RW(X87Ext.From(Math.PI) - ang);
            X87Ext half = RW(ang * E(0.5f));
            float hf = half.ToFloat();
            X87Ext s = UEX87Transcendental.Fsin(X87Ext.From(half.ToDouble()));
            X87Ext r = Window ? X87Ext.Div24(E(1f), E(lf)) : X87Ext.Div64(E(1f), E(lf));
            float qx = RW(RW(E(cx) * r) * s).ToFloat();
            float ny = RW(E(cy) * r).ToFloat(), nz = RW(E(cz) * r).ToFloat();
            return (qx, RW(E(ny) * s).ToFloat(), RW(E(nz) * s).ToFloat(), UEX87Transcendental.Fcos(X87Ext.From((double)hf)).ToFloat());
        }

        // HP3 FQuat(FCoords) (not exported: FUN_10120e10 [HP3 0x10120e10], the only callee of execQuatFromRotator
        // [HP3 0x101276f1] after `UnitCoords / R`). tr = ((Z.z + Y.y) + X.x) + 1.0f; `fcom 0.0f; test ah, 0x41; jne`:
        // tr > 0 -> s = 0.5 / appSqrt(qword tr) in the register, W = 0.25f / s, X = (Z.y − Y.z)·s, Y = (X.z − Z.x)·s,
        // Z = (Y.x − X.y)·s; otherwise the largest diagonal (strict `>`, X.x before Y.y before Z.z): s = 0.5 /
        // appSqrt(((D + 1.0f) − O1) − O2) and that component 0.5f·s, the others (sum of the off-diagonal pair)·s.
        // Original: Core.dll not exported: FUN_10120e10 [HP3 0x10120e10] (FQuat::FQuat(FCoords), called by execQuatFromRotator)
        public static (float X, float Y, float Z, float W) QuatFromCoords(Vector3 x, Vector3 y, Vector3 z)
        {
            X87Ext One = E(1f), Half = E(0.5f);
            X87Ext S(X87Ext t)
            {
                X87Ext root = RW(X87Ext.Sqrt64(t.IsFinite ? X87Ext.From(t.ToDouble()) : t));
                return Window ? X87Ext.Div24(X87Ext.From(0.5), root) : X87Ext.Div64(X87Ext.From(0.5), root);
            }
            float M(X87Ext a, X87Ext s) => RW(a * s).ToFloat();
            X87Ext Sum(float p, float q) => RW(E(p) + E(q));
            X87Ext tr = RW(RW(RW(E(z.z) + E(y.y)) + E(x.x)) + One);
            if ((X87Ext.Fcom(tr, E(0f)) & (X87Ext.C0 | X87Ext.C3)) == 0)
            {
                X87Ext s = S(tr);
                float w = (Window ? X87Ext.Div24(E(0.25f), s) : X87Ext.Div64(E(0.25f), s)).ToFloat();
                return (M(RW(E(z.y) - E(y.z)), s), M(RW(E(x.z) - E(z.x)), s), M(RW(E(y.x) - E(x.y)), s), w);
            }
            static bool Gt(float a, float b) => (X87Ext.Fcom(E(a), E(b)) & (X87Ext.C0 | X87Ext.C3)) == 0;
            if (Gt(x.x, y.y) && Gt(x.x, z.z))
            {
                X87Ext s = S(RW(RW(RW(E(x.x) + One) - E(y.y)) - E(z.z)));
                return (M(Half, s), M(Sum(x.y, y.x), s), M(Sum(z.x, x.z), s), M(Sum(y.z, z.y), s));
            }
            if (Gt(y.y, z.z))
            {
                X87Ext s = S(RW(RW(RW(E(y.y) + One) - E(x.x)) - E(z.z)));
                return (M(Sum(x.y, y.x), s), M(Half, s), M(Sum(y.z, z.y), s), M(Sum(z.x, x.z), s));
            }
            X87Ext s3 = S(RW(RW(RW(E(z.z) + One) - E(x.x)) - E(y.y)));
            return (M(Sum(z.x, x.z), s3), M(Sum(y.z, z.y), s3), M(Half, s3), M(Sum(x.y, y.x), s3));
        }

        // HP3 FCoords(FQuat) (not exported: FUN_10120fd0 [HP3 0x10120fd0], the only callee of execQuatToRotator before
        // FCoords::OrthoRotation): x2 = X+X, y2 = Y+Y in the register, z2 = dword(Z+Z); the dwords xx = X·x2, xy = X·y2,
        // xz = z2·X, yy = Y·y2, yz = z2·Y, zz = Z·z2, wx = W·x2; wy = W·y2 and wz = W·z2 in the register. Axes:
        // X = (1 − (zz + yy), xy − wz, wy + xz), Y = (wz + xy, 1 − (zz + xx), yz − wx), Z = (xz − wy, wx + yz, 1 − (yy + xx)).
        // Original: Core.dll not exported: FUN_10120fd0 [HP3 0x10120fd0] (FCoords::FCoords(FQuat), called by execQuatToRotator)
        public static (Vector3 X, Vector3 Y, Vector3 Z) CoordsFromQuat((float X, float Y, float Z, float W) q)
        {
            X87Ext x2 = RW(E(q.X) + E(q.X)), y2 = RW(E(q.Y) + E(q.Y)), z2 = E(RW(E(q.Z) + E(q.Z)).ToFloat());
            X87Ext D(X87Ext v) => E(v.ToFloat());
            X87Ext xx = D(RW(E(q.X) * x2)), xy = D(RW(E(q.X) * y2)), xz = D(RW(z2 * E(q.X))), yy = D(RW(E(q.Y) * y2));
            X87Ext yz = D(RW(z2 * E(q.Y))), zz = D(RW(E(q.Z) * z2)), wx = D(RW(E(q.W) * x2));
            X87Ext wy = RW(E(q.W) * y2), wz = RW(E(q.W) * z2), one = E(1f);
            float F(X87Ext v) => v.ToFloat();
            return (new Vector3(F(RW(one - RW(zz + yy))), F(RW(xy - wz)), F(RW(wy + xz))),
                new Vector3(F(RW(wz + xy)), F(RW(one - RW(zz + xx))), F(RW(yz - wx))),
                new Vector3(F(RW(xz - wy)), F(RW(wx + yz)), F(RW(one - RW(yy + xx)))));
        }

        // FCoords::OrthoRotation 0x1014ed10 (execOrthoRotation 0x1013e1b0, FCoords(0, X, Y, Z)). Its own scale
        // C = qword [0x1017fa50] = 10430.37806021874 (NOT FVector::Rotation's 0x1017fa40). Yaw = _ftol(appAtan2(X.y, X.x)·C);
        // Pitch = _ftol(appAtan2(X.z, appSqrt(X.y·X.y + X.x·X.x))·C), the sum and the root stored as qwords; Y' = YAxis of
        // GMath.UnitCoords / (Pitch, Yaw, 0) (0x10103369, the GetAxes body); Roll = _ftol(appAtan2(Y'·Z, Y'·Y)·C), each
        // dot in (z, y, x) order stored as a qword. appAtan2 = fpatan (0x101260f0), _ftol 0x10176f72. Every register
        // operation at the window's precision.
        // HP3 [HP3 0x10133590]: the same chain (the dots in (y, z) + x order: the same value) with its scale
        // qword [0x1016a478] = 10430.378350470453 and HP3's GetAxes (its GMath table).
        // Original: Core.dll ?OrthoRotation@FCoords@@QBE?AVFRotator@@XZ [HP3 0x10133590]
        static readonly X87Ext OrthoScale = X87Ext.From(BitConverter.Int64BitsToDouble(0x40C45F306446F9B4));
        static readonly X87Ext OrthoScaleHp3 = X87Ext.From(BitConverter.Int64BitsToDouble(0x40C45F306DC9C883));
        public static UERotator OrthoRotation(Vector3 x, Vector3 y, Vector3 z)
        {
            X87Ext OrthoScale = Hp3 ? OrthoScaleHp3 : X87.OrthoScale;
            static int FtolAny(X87Ext v) => v.IsNaN || v.IsInfinity ? 0 : Ftol(v);
            static X87Ext Q(X87Ext v) => v.IsNaN || v.IsInfinity ? v : X87Ext.From(v.ToDouble());   // fstp qword
            int yaw = FtolAny(RW(UEX87Transcendental.Fpatan(E(x.y), E(x.x)) * OrthoScale));
            X87Ext xy = Q(RW(RW(E(x.y) * E(x.y)) + RW(E(x.x) * E(x.x))));
            X87Ext d = Q(RW(X87Ext.Sqrt64(xy)));
            int pitch = FtolAny(RW(UEX87Transcendental.Fpatan(E(x.z), d) * OrthoScale));
            Vector3 c = UEValue.GetAxes(new UERotator(pitch, yaw, 0)).Y;
            X87Ext Dot(Vector3 a) => Q(RW(RW(RW(E(c.z) * E(a.z)) + RW(E(c.y) * E(a.y))) + RW(E(c.x) * E(a.x))));
            X87Ext dy = Dot(y), dz = Dot(z);
            return new UERotator(pitch, yaw, FtolAny(RW(UEX87Transcendental.Fpatan(dz, dy) * OrthoScale)));
        }

        // _ftol of a finite register value: truncation; outside int64 -> 0x8000000000000000 (low dword 0), otherwise
        // the low dword.
        static readonly System.Numerics.BigInteger TwoTo63 = System.Numerics.BigInteger.One << 63, MinusTwoTo63 = -(System.Numerics.BigInteger.One << 63);   // made once (allocation only)
        static int Ftol(X87Ext v)
        {
            System.Numerics.BigInteger t = v.TruncateToInteger();
            if (t >= TwoTo63 || t < MinusTwoTo63) return 0;
            return unchecked((int)(long)t);
        }
    }
}
