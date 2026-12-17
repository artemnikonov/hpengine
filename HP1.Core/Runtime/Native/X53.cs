// ONE x87 REGISTER OPERATION IN PC53 ON A VALUE A DOUBLE HOLDS — THE FAST FORM OF X87Ext.Round53 / Div53 / Sqrt53.
//
// HP3's game thread runs with control word 0x027F (PC53, round to nearest; X87Ext.RegBits): every register operation
// rounds its exact result once to 53 significant bits, nearest even, with the register's 15-bit exponent. IEEE double
// arithmetic does the same rounding while the result is a normal double; a sum or difference that lands below the
// normal range is exact in both (gradual underflow). So for operands a double holds, R(a op b) of X87Ext is the double
// operation itself. Everything else goes through X87Ext and comes back by its ToDouble: a NaN or infinite operand or
// result (the x87 NaN rules and the indefinite are not the host's), a product or quotient outside the normal double
// range, a zero divisor. A Round53 result the double cannot hold (the register's exponent is wider) makes
// X87Ext.ToDouble throw: a loud failure, never a silent difference. Differential fuzz against X87Ext: stage13_perf.md.
//
// Caller contract: a body uses X53 instead of X87Ext only where every operation of the chain is rounded to 53 bits
// (Round53 / Div53 / Sqrt53 around it, R(...) at the call sites) or exact in 53 bits (a product of two floats, a
// negation); R(...) stays written at the call sites as the record of the original's register rounding.
using System;
using System.Runtime.CompilerServices;

namespace HP1.Core
{
    public readonly struct X53
    {
        readonly double _v;
        X53(double v) { _v = v; }

        // From X87Ext's result of the same operation, rounded to 53 bits (NaN keeps sign and payload: the payloads that
        // reach a register — fld dword / qword, the indefinite — have their low 11 significand bits zero).
        static X53 Slow(X87Ext v) => new X53(X87Ext.Round53(v).ToDouble());
        // The rare cases out of line, so the double operations inline at the call sites (the fast paths are marked
        // AggressiveInlining: the large culling and clipping bodies exhausted the JIT's inline budget, Deck profile 2026-12-17).
        [MethodImpl(MethodImplOptions.NoInlining)] static X53 SlowAdd(double a, double b) => Slow(X87Ext.From(a) + X87Ext.From(b));
        [MethodImpl(MethodImplOptions.NoInlining)] static X53 SlowSub(double a, double b) => Slow(X87Ext.From(a) - X87Ext.From(b));
        [MethodImpl(MethodImplOptions.NoInlining)] static X53 SlowMul(double a, double b) => Slow(X87Ext.From(a) * X87Ext.From(b));
        [MethodImpl(MethodImplOptions.NoInlining)] static X53 SlowDiv(double a, double b) => Slow(X87Ext.Div53(X87Ext.From(a), X87Ext.From(b)));
        [MethodImpl(MethodImplOptions.NoInlining)] static X53 SlowSqrt(double a) => Slow(X87Ext.Sqrt53(X87Ext.From(a)));
        [MethodImpl(MethodImplOptions.NoInlining)] static X53 SlowLoad(double a) => Slow(X87Ext.From(a));
        [MethodImpl(MethodImplOptions.NoInlining)] static float SlowToFloat(double a) => X87Ext.From(a).ToFloat();

        // fld dword / fld qword: exact; a NaN is quieted as fld does.
        [MethodImpl(MethodImplOptions.AggressiveInlining)] public static X53 From(float v) => float.IsNaN(v) ? SlowLoad(v) : new X53(v);
        [MethodImpl(MethodImplOptions.AggressiveInlining)] public static X53 From(double v) => double.IsNaN(v) ? SlowLoad(v) : new X53(v);
        public static X53 From(X87Ext v) => Slow(v);
        public X87Ext ToX87() => X87Ext.From(_v);
        public double Value => _v;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static X53 operator +(X53 a, X53 b)
        {
            double r = a._v + b._v;
            return double.IsFinite(r) ? new X53(r) : SlowAdd(a._v, b._v);
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static X53 operator -(X53 a, X53 b)
        {
            double r = a._v - b._v;
            return double.IsFinite(r) ? new X53(r) : SlowSub(a._v, b._v);
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static X53 operator *(X53 a, X53 b)
        {
            double r = a._v * b._v;
            return double.IsNormal(r) || (r == 0 && (a._v == 0 || b._v == 0)) ? new X53(r) : SlowMul(a._v, b._v);
        }
        // fchs: flips the sign bit, of a zero and of a NaN too.
        [MethodImpl(MethodImplOptions.AggressiveInlining)] public static X53 operator -(X53 a) => new X53(-a._v);

        public static X53 Round53(X53 v) => v;
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static X53 Div53(X53 a, X53 b)
        {
            if (b._v != 0 && double.IsFinite(a._v) && double.IsFinite(b._v))
            {
                double r = a._v / b._v;
                if (double.IsNormal(r) || (r == 0 && a._v == 0)) return new X53(r);
            }
            return SlowDiv(a._v, b._v);
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)] public static X53 Sqrt53(X53 v) => v._v > 0 && double.IsNormal(v._v) ? new X53(Math.Sqrt(v._v)) : SlowSqrt(v._v);

        // fstp qword: the value itself (X87Ext.ToDouble refuses a value below the normal double range: so does this).
        public double ToDouble() => double.IsSubnormal(_v) ? X87Ext.From(_v).ToDouble() : _v;
        public bool IsNaN => double.IsNaN(_v);
        // The sign bit (of −0 and of a NaN too), as X87Ext.IsNegative.
        public bool IsNegative => double.IsNegative(_v);
        public const int C0 = X87Ext.C0, C2 = X87Ext.C2, C3 = X87Ext.C3;
        // fcom: C0 / C3 as X87Ext.Fcom; unordered (NaN) -> C0|C2|C3.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int Fcom(X53 a, X53 b)
            => double.IsNaN(a._v) || double.IsNaN(b._v) ? C0 | C2 | C3 : a._v < b._v ? C0 : a._v == b._v ? C3 : 0;
        // fstp dword: one rounding to the float grid.
        [MethodImpl(MethodImplOptions.AggressiveInlining)] public float ToFloat() => double.IsNaN(_v) ? SlowToFloat(_v) : (float)_v;
    }
}
