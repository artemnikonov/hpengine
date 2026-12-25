// The VM's value (port, allocation only): what an expression evaluates to, what a call passes and returns, what an
// l-value reads and stores. A bool / byte / int / float / vector / rotator is carried in the struct itself; every other
// value (object reference, class, name, string, array list, struct bag, plane, resource reference, any other box) is
// the reference O. The same value as the `object` the VM passed before: FromObject(v.ToObject()) == v for every v, and
// FromObject(o).ToObject() is a box of the same runtime type and bits as o. What a tagged value does not have is the
// identity of a scalar's box; the VM never asked for it except as a shortcut that gave the value comparison's answer
// (UEValue.ValueEquals(UEVal, UEVal) names the one case where the answers could differ).
using System;
using System.Runtime.CompilerServices;

namespace HP1.UEScript
{
    public enum UEValTag : byte { Null = 0, Ref, Bool, Byte, Int, Float, Vector, Rotator }

    public struct UEVal
    {
        // Tag Ref: the value, never null and never a box of bool / byte / int / float / UEVector / UERotator. Else null.
        public object O;
        // Bool / Byte / Int: A. Float: A = its bits. Vector: A, B, C = the bits of x, y, z. Rotator: Pitch, Yaw, Roll.
        public int A, B, C;
        public UEValTag T;
        // A statement's outcome for UEInterpreter.Run (Next for every value: a value never carries another one; Run clears
        // it on the value a Return hands to the caller). Jump: A is the code offset, T is Null. Not part of the value:
        // Same, the conversions and the stores read T / A / B / C / O only.
        public UEStmtResult R;
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static UEVal Ctl(UEStmtResult r) => new UEVal { R = r };
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static UEVal Ctl(in UEVal v, UEStmtResult r) { UEVal x = v; x.R = r; return x; }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static UEVal Jump(int codeOffset) => new UEVal { R = UEStmtResult.Jump, A = codeOffset };

        public bool IsNull { [MethodImpl(MethodImplOptions.AggressiveInlining)] get => T == UEValTag.Null; }
        public float F => BitConverter.Int32BitsToSingle(A);
        public UEVector Vec => new UEVector(BitConverter.Int32BitsToSingle(A), BitConverter.Int32BitsToSingle(B), BitConverter.Int32BitsToSingle(C));
        public UERotator Rot => new UERotator(A, B, C);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static UEVal Of(bool v) => new UEVal { T = UEValTag.Bool, A = v ? 1 : 0 };
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static UEVal Of(byte v) => new UEVal { T = UEValTag.Byte, A = v };
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static UEVal Of(int v) => new UEVal { T = UEValTag.Int, A = v };
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static UEVal Of(float v) => new UEVal { T = UEValTag.Float, A = BitConverter.SingleToInt32Bits(v) };
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static UEVal Of(UEVector v) => new UEVal
        {
            T = UEValTag.Vector,
            A = BitConverter.SingleToInt32Bits(v.x),
            B = BitConverter.SingleToInt32Bits(v.y),
            C = BitConverter.SingleToInt32Bits(v.z)
        };
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static UEVal Of(UERotator v) => new UEVal { T = UEValTag.Rotator, A = v.Pitch, B = v.Yaw, C = v.Roll };
        // A reference that is known not to be a box of an unboxed kind (a class instance).
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static UEVal OfRef(object o) => o is null ? default : new UEVal { T = UEValTag.Ref, O = o };

        // Any VM value held as an object. Each test is written as a type test on the object itself, which the JIT compiles
        // to a compare of the object's method table: taking o.GetType() into a local made every call a real call of
        // Object.GetType (0.46 % of the Core thread on the Deck, HP3_GroundsHub).
        public static UEVal FromObject(object o)
        {
            if (o is null) return default;
            if (o.GetType() == typeof(UEObject)) return new UEVal { T = UEValTag.Ref, O = o };
            if (o is float f) return Of(f);
            if (o is int i) return Of(i);
            if (o is bool b) return Of(b);
            if (o is UEVector v) return Of(v);
            if (o is byte y) return Of(y);
            if (o is UERotator r) return Of(r);
            if (o is UEVal) throw new InvalidOperationException("UEVal boxed as an object: a tagged value reached object code without ToObject()");
            return new UEVal { T = UEValTag.Ref, O = o };
        }

        // The value as the object the VM passed before (a new box for a float / vector / rotator / large int).
        public object ToObject()
        {
            switch (T)
            {
                case UEValTag.Null: return null;
                case UEValTag.Ref: return O;
                case UEValTag.Bool: return UEInterpreter.Box(A != 0);
                case UEValTag.Byte: return UEInterpreter.Box((byte)A);
                case UEValTag.Int: return UEInterpreter.Box(A);
                case UEValTag.Float: return F;
                case UEValTag.Vector: return Vec;
                default: return Rot;
            }
        }

        // ToObject()?.ToString(): the text of the value's own type (bool "True", float in the current culture, ...).
        public string TextOrNull()
        {
            switch (T)
            {
                case UEValTag.Null: return null;
                case UEValTag.Ref: return O.ToString();
                case UEValTag.Bool: return (A != 0).ToString();
                case UEValTag.Byte: return ((byte)A).ToString();
                case UEValTag.Int: return A.ToString();
                case UEValTag.Float: return F.ToString();
                case UEValTag.Vector: return Vec.ToString();
                default: return Rot.ToString();
            }
        }
        // As an interpolated object prints: "" for null.
        public override string ToString() => TextOrNull() ?? "";

        // The same value: the same tag and bits, the same reference.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool Same(in UEVal b) => T == b.T && A == b.A && B == b.B && C == b.C && ReferenceEquals(O, b.O);

        public static implicit operator UEVal(bool v) => Of(v);
        public static implicit operator UEVal(byte v) => Of(v);
        public static implicit operator UEVal(int v) => Of(v);
        public static implicit operator UEVal(float v) => Of(v);
        public static implicit operator UEVal(UEVector v) => Of(v);
        public static implicit operator UEVal(UERotator v) => Of(v);
        // No conversion from a reference type (string, UEObject, UEName): `null` then has no conversion to UEVal, so a
        // call with a null literal keeps binding to the object overload of a function that has both. A reference becomes
        // a value through FromObject.
        // The other primitive types keep their own box, as an object did (C# would otherwise convert a char or a short to
        // the int operator, a long or a uint to the float one).
        public static implicit operator UEVal(double v) => OfRef(v);
        public static implicit operator UEVal(long v) => OfRef(v);
        public static implicit operator UEVal(ulong v) => OfRef(v);
        public static implicit operator UEVal(uint v) => OfRef(v);
        public static implicit operator UEVal(short v) => OfRef(v);
        public static implicit operator UEVal(ushort v) => OfRef(v);
        public static implicit operator UEVal(sbyte v) => OfRef(v);
        public static implicit operator UEVal(char v) => OfRef(v);
    }
}
