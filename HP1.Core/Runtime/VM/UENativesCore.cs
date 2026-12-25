// The pure core of the VM's native-function table: machinery (registration +
// dispatch + the shipped MSVCRT random stream) and the pure intrinsic groups —
// no frontend types. Frontends derive from this and add the bridge-backed
// groups; the headless runtime derives directly and re-registers only these
// pure groups plus its own handlers.

using System;
using System.Collections.Generic;
using UELib.Core;
using HP1.Core;      // UETrace + UEClassRegistry + MsvcRandom
// Script vectors are the Core value type (see UEInterpreter.cs).
using Vector3 = HP1.UEScript.UEVector;

namespace HP1.UEScript
{
    public class UENativesCore : IUENativeRegistry
    {
        readonly Dictionary<int, UENativeHandler> _byIndex = new();
        readonly Dictionary<string, UENativeHandler> _byName =
            new(UEPropNameComparer.Instance);
        readonly MsvcRandom _random;
        // Presentation stream (rendering never draws from the game's random numbers): particles, FGlobalRandoms,
        // ported render bodies. Separate from the game stream so that what reaches
        // the frame never changes random game outcomes.
        readonly MsvcRandom _renderRandom;
        // Fixture seam: how many rand() draws each stream consumed.
        internal long GameRandomDrawsForTest => _random.Draws;
        internal uint GameRandomStateForTest => _random.StateForTest;
        // Read-only draw counts of the game and Core render streams, for a frontend's per-tick state digest (HPEngine --digest).
        public long GameRandomDraws => _random.Draws;
        public long RenderRandomDraws => _renderRandom.Draws;
        internal long RenderRandomDrawsForTest => _renderRandom.Draws;
        internal HP1.Core.MsvcRandom RenderRandomForTest => _renderRandom;
        // The render stream a Core frame owner hands to the render bodies that call appFrand / appRand (CLAUDE.md section 2).
        internal HP1.Core.MsvcRandom RenderStream => _renderRandom;

        // Registers NOTHING: every group is registered by the derived
        // frontend, in its own order (the headless runtime registers only
        // the pure groups, with its provenance-journaling Pair override).
        // x87 COMPARISONS (Core.dll: fld A; fcomp B; fnstsw; test ah, M). With
        // unordered operands (NaN) fcomp sets C0, C2 and C3 at once,
        // so in shipped Less (test ah,1; je), LessEqual (0x41) and Equal (0x40)
        // give true and NotEqual gives false; Greater/GreaterEqual match C#.
        // Addresses: 0x10138bac, 0x10138d6c, 0x10138f2c, 0x1013900c, vectors
        // 0x1013be9e/0x1013bf9e.
        // HP3 (MSVC 7) tests the unordered case away: `test ah, 5` / `0x41` / `0x44; jp` -> false with a NaN operand,
        // which is C#'s IEEE comparison.
        // Original: Core.dll ?execLess_FloatFloat@UObject@@QAEXAAUFFrame@@QAX@Z [HP3 0x10124090]
        // Original: Core.dll ?execLessEqual_FloatFloat@UObject@@QAEXAAUFFrame@@QAX@Z [HP3 0x101241d0]
        // Original: Core.dll ?execEqualEqual_FloatFloat@UObject@@QAEXAAUFFrame@@QAX@Z [HP3 0x10124310]
        // Original: Core.dll ?execNotEqual_FloatFloat@UObject@@QAEXAAUFFrame@@QAX@Z [HP3 0x101243b0]
        // Original: Core.dll ?execEqualEqual_VectorVector@UObject@@QAEXAAUFFrame@@QAX@Z [HP3 0x101258e0]
        // Original: Core.dll ?execNotEqual_VectorVector@UObject@@QAEXAAUFFrame@@QAX@Z [HP3 0x10125990]
        static bool X87Less(float a, float b) => a < b || !Hp3 && (float.IsNaN(a) || float.IsNaN(b));
        static bool X87LessEqual(float a, float b) => a <= b || !Hp3 && (float.IsNaN(a) || float.IsNaN(b));
        static bool X87Equal(float a, float b) => a == b || !Hp3 && (float.IsNaN(a) || float.IsNaN(b));
        static bool Hp3 => UEGameProfile.Current.Game == UEEdition.Game.HP3;

        protected UENativesCore(uint randomSeed)
        {
            _random = new MsvcRandom(randomSeed);
            _renderRandom = new MsvcRandom(randomSeed);
        }

        protected int NextRandomInt15() => _random.NextInt15();
        protected MsvcRandom GameRandom => _random;
        protected float NextRandomFloat01() => _random.NextFloat01();
        // execVRand body (see handler 252): static so the --crtrandbatch check
        // can run the same code against the real Core.
        internal static Vector3 VRandBody(HP1.Core.MsvcRandom rng)
        {
            // Core 0x1013cac0. Components are fstp dword of
            // 2f−1, where f is the UNROUNDED st0 of appFrand;
            // the sum of squares (z²+y²)+x² is in a 64-bit mantissa; loop while
            // 1 < sum. Then the same sum -> fstp qword -> appSqrt (Core
            // 0x10126100: fld qword; fsqrt) -> fdivr 1.0 -> fmul component ->
            // fstp dword. All in 64 bits: a float sum (Vector3.Dot) differed
            // from shipped by 1-4 ulp.
            // LOOP SUBTLETY (0x1013caf9): the third component is stored with `fst`
            // (no pop), and `fmul dword [esp+8]` multiplies the UNROUNDED
            // 2f-1 by its float store; after the loop the sum is recomputed from
            // the three floats.
            // The body sets no control word: PC64 in game logic, PC24 inside the render window
            // (UEWorldFrameProducer.FastMathWindow), where appFrand's fmul and every fadd/fsub/fmul/fsqrt/fdivr round
            // the register to 24 bits (at PC64 a float·float product is exact, so R of it is a no-op there).
            bool pc24 = UEWorldFrameProducer.FastMathWindow;
            HP1.Core.X87Ext R(HP1.Core.X87Ext v) => pc24 ? HP1.Core.X87Ext.Round24(v) : HP1.Core.X87Ext.Round64(v);
            float x, y, z;
            HP1.Core.X87Ext loopSum;
            do
            {
                x = VRandComponent(rng, pc24).ToFloat();
                y = VRandComponent(rng, pc24).ToFloat();
                var zExt = VRandComponent(rng, pc24);
                z = zExt.ToFloat();
                var X = HP1.Core.X87Ext.From(x); var Y = HP1.Core.X87Ext.From(y);
                loopSum = R(R(R(zExt * HP1.Core.X87Ext.From(z)) + R(Y * Y)) + R(X * X));
            } while (loopSum.CompareTo(HP1.Core.X87Ext.From(1f)) > 0);
            var Xf = HP1.Core.X87Ext.From(x); var Yf = HP1.Core.X87Ext.From(y); var Zf = HP1.Core.X87Ext.From(z);
            var sum = R(R(R(Zf * Zf) + R(Yf * Yf)) + R(Xf * Xf));          // 0x1013cb22..0x1013cb3f
            var root = R(HP1.Core.X87Ext.Sqrt64(HP1.Core.X87Ext.From(sum.ToDouble())));
            var inv = pc24 ? HP1.Core.X87Ext.Div24(HP1.Core.X87Ext.From(1.0), root) : HP1.Core.X87Ext.Div64(HP1.Core.X87Ext.From(1.0), root);
            return new Vector3(R(inv * Xf).ToFloat(), R(inv * Yf).ToFloat(), R(inv * Zf).ToFloat());
        }

        // Node names of the state node's SuperField chain (see IsInState).
        static IEnumerable<string> StateNodeChain(UEInterpreter interp, UEObject self)
        {
            string cur = self.CurrentStateName;
            if (string.IsNullOrEmpty(cur))
            {
                for (UClass c = self.Class; c != null; c = UEInterpreter.CanonicalSuper(c))
                    yield return c.Name.ToString();
                yield break;
            }
            UState st = interp?.StateNodeOf(self);
            if (st is null) { yield return cur; yield break; }
            for (UStruct n = st; n != null; n = n.Super as UStruct)
                yield return n.Name.ToString();
        }

        // Original: Core.dll not exported: FUN_10147c30 [HP1 0x10147c30] [HP2 0x101494c0] [HP3 0x1012b960] (the field walk
        // execGetPropertyText / execSetPropertyText call through the thunk 0x101011f9 in HP1/HP2, directly in HP3
        // [HP3 0x1012c1d9]; HP3: Children +0x40, Next +0x30, the same appStricmp on the FNameEntry text +0xc)
        // FUN_10147c30 (Core): TFieldIterator<UProperty> over the class chain, own fields first, appStricmp on the name.
        internal static UProperty FindPropertyText(UEObject self, string name)
        {
            for (UClass c = self?.Class; c is not null; c = UEInterpreter.CanonicalSuper(c))
                foreach (UProperty f in c.EnumerateFields<UProperty>())
                    if (string.Equals(f.Name.ToString(), name, StringComparison.OrdinalIgnoreCase)) return f;
            return null;
        }

        // An enum object from an ObjectConst: an export UEnum carries its names; an import stub is looked up by its exact
        // name inside its exact outer (UEClassRegistry.EnumNames). Anything else is not a UEnum -> null (NAME_None).
        internal static IReadOnlyList<string> EnumNamesOf(object o)
        {
            if (o is UEnum en && en.Names is { Count: > 0 })
            {
                var l = new List<string>(en.Names.Count);
                foreach (var n in en.Names) l.Add(n.ToString());
                return l;
            }
            if (o is UObject uo && uo.ImportTable is { } imp
                && string.Equals(imp.ClassName.ToString(), "Enum", StringComparison.OrdinalIgnoreCase))
                return UEClassRegistry.Shared.EnumNames(uo.Name.ToString(), imp.OuterTable?.ObjectName.ToString());
            return null;
        }

        // FString::Caps (Core.dll.c:64283).
        internal static string ShippedCaps(string s)
        {
            var c = s.ToCharArray();
            for (int i = 0; i < c.Length; i++)
                if (c[i] > 0x60 && c[i] < 0x7b) c[i] = (char)(c[i] - 0x20);
            return new string(c);
        }

        // FString::Mid (Core.dll.c:35057), unsigned comparisons.
        internal static string ShippedMid(string s, int start, int count)
        {
            uint len = (uint)s.Length;
            uint st = (uint)start < len ? (uint)start : len;
            uint end = unchecked((uint)(start + count));
            uint en = end >= st ? Math.Min(end, len) : st;
            return s.Substring((int)st, (int)(en - st));
        }

        // _wcsicmp in the "C" locale == 0: 'A'..'Z' fold to 'a'..'z',
        // everything else compares by character code.
        internal static bool AsciiStricmpEquals(string a, string b)
        {
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++)
            {
                char x = a[i], y = b[i];
                if (x >= 'A' && x <= 'Z') x = (char)(x + 0x20);
                if (y >= 'A' && y <= 'Z') y = (char)(y + 0x20);
                if (x != y) return false;
            }
            return true;
        }

        // fadd st0,st0; fsub 1.0 over appFrand's st0 (Core 0x1013cacf): 2f−1 at the caller's precision.
        static HP1.Core.X87Ext VRandComponent(HP1.Core.MsvcRandom rng, bool pc24)
        {
            var f = rng.NextFrandSt0(pc24);
            HP1.Core.X87Ext d = f + f - HP1.Core.X87Ext.From(1f);                    // doubling is exact
            return pc24 ? HP1.Core.X87Ext.Round24(d) : HP1.Core.X87Ext.Round64(d);
        }
        protected HP1.Core.X87Ext NextRandomFrandSt0() => _random.NextFrandSt0(UEWorldFrameProducer.FastMathWindow);
        protected float NextRandomRange(float min, float max) => _random.NextRandRange(min, max, UEWorldFrameProducer.FastMathWindow);
        protected void SeedRandom(uint seed) => _random.Seed(seed);

        protected static string Str(object v) => v?.ToString();
        protected static string Str(in UEVal v) => v.TextOrNull();

        // HP3 Object.Quat struct value <-> its four floats.
        internal static (float X, float Y, float Z, float W) QuatOf(object v) => v is UEObject o
            ? (o.GetF("X"), o.GetF("Y"), o.GetF("Z"),
                o.GetF("W"))
            : throw new InvalidOperationException($"Quat argument is {v?.GetType().Name ?? "null"}, not a struct value");
        internal static UEObject QuatValue((float X, float Y, float Z, float W) q)
        {
            var o = new UEObject(UEPropLayout.ForStructName("Quat")) { IsStruct = true };
            o.Props.Put("X", q.X); o.Props.Put("Y", q.Y); o.Props.Put("Z", q.Z); o.Props.Put("W", q.W);
            return o;
        }

        protected static UERotator RotAdd(UERotator a, UERotator b, int sign) =>
            new UERotator(a.Pitch + sign * b.Pitch, a.Yaw + sign * b.Yaw, a.Roll + sign * b.Roll);

        // Core.dll 0x1013d020 (287) / 0x1013d0c0 (288) / 0x1013d320 (290):
        // `fild comp; fmul B; fstp dword; fld; fistp` — the product
        // rounds to float, then fistp in the default mode (round to
        // nearest even), not truncation. The product is computed in double:
        // exact for |comp| < 2^29 (x87 holds it exactly in a 64-bit mantissa).
        // HP3: `fild comp; fmul B; call _ftol2` [HP3 0x10159950] — the register product truncated, no float store.
        // Original: Core.dll ?execMultiply_RotatorFloat@UObject@@QAEXAAUFFrame@@QAX@Z [HP3 0x10126590]
        // Original: Core.dll ?execMultiply_FloatRotator@UObject@@QAEXAAUFFrame@@QAX@Z [HP3 0x10126640]
        // Original: Core.dll ?execMultiplyEqual_RotatorFloat@UObject@@QAEXAAUFFrame@@QAX@Z [HP3 0x101267a0]
        protected static UERotator RotScale(UERotator a, float s) => Hp3
            ? new UERotator(X87.MulIntFloatFtol(a.Pitch, s), X87.MulIntFloatFtol(a.Yaw, s), X87.MulIntFloatFtol(a.Roll, s))
            : new UERotator(Fistp((float)((double)a.Pitch * s)),
                          Fistp((float)((double)a.Yaw * s)),
                          Fistp((float)((double)a.Roll * s)));

        // 0x1013d220 (289) / 0x1013d450 (291): `fld 1.0; fdiv B; fstp dword` —
        // division is multiplication by the float reciprocal, then as in RotScale.
        // HP3: the reciprocal stays in the register (X87.MulIntRecipFtol).
        // Original: Core.dll ?execDivide_RotatorFloat@UObject@@QAEXAAUFFrame@@QAX@Z [HP3 0x101266f0]
        // Original: Core.dll ?execDivideEqual_RotatorFloat@UObject@@QAEXAAUFFrame@@QAX@Z [HP3 0x10126880]
        protected static UERotator RotDiv(UERotator a, float s) => Hp3
            ? new UERotator(X87.MulIntRecipFtol(a.Pitch, s), X87.MulIntRecipFtol(a.Yaw, s), X87.MulIntRecipFtol(a.Roll, s))
            : RotScale(a, 1f / s);

        // x87 fistp with RC=00: round to nearest even; NaN and outside int32 —
        // "integer indefinite" 0x80000000.
        protected static int Fistp(float f)
        {
            double d = Math.Round((double)f, MidpointRounding.ToEven);
            return double.IsNaN(d) || d < int.MinValue || d > int.MaxValue ? int.MinValue : (int)d;
        }

        // Logical operators: bodies of UObject::exec*_BoolBool in Core.dll (references
        // at each registration).
        // Note: AndAnd / OrOr are not dispatched through these eager callbacks.
        // UEInterpreter.NativeFunctionToken intercepts indices 130/132 and
        // evaluates the RHS lazily through EX_Skip, like execAndAnd_BoolBool /
        // execOrOr_BoolBool (Core.dll.c:67281 / 34421).
        protected void RegisterBoolOps()
        {
            // execNot_PreBool (Core.dll.c:11557 / 0x101360e0) — `!A`
            PairV(129, "Not_PreBool", (interp, frame, args) =>
                UEVal.Of(!UEInterpreter.ToBool(args.Length > 0 ? args[0] : default(UEVal))));

            // execAndAnd_BoolBool (Core.dll.c:67281 / 0x10136350) — `A && B`
            // (the registration is not called by the dispatcher — see above)
            PairV(130, "AndAnd_BoolBool", (interp, frame, args) =>
                UEInterpreter.ToBool(args.Length > 0 ? args[0] : default(UEVal))
                && UEInterpreter.ToBool(args.Length > 1 ? args[1] : default(UEVal)));

            // execXorXor_BoolBool (Core.dll.c:45976 / 0x10136450) — `A ^^ B`
            PairV(131, "XorXor_BoolBool", (interp, frame, args) =>
                UEInterpreter.ToBool(args.Length > 0 ? args[0] : default(UEVal))
                ^ UEInterpreter.ToBool(args.Length > 1 ? args[1] : default(UEVal)));

            // execOrOr_BoolBool (Core.dll.c:34421 / 0x10136530) — `A || B`
            // (the registration is not called by the dispatcher — see above)
            PairV(132, "OrOr_BoolBool", (interp, frame, args) =>
                UEInterpreter.ToBool(args.Length > 0 ? args[0] : default(UEVal))
                || UEInterpreter.ToBool(args.Length > 1 ? args[1] : default(UEVal)));

            // execEqualEqual_BoolBool (Core.dll.c:64018 / 0x10136190) — `A == B`
            PairV(242, "EqualEqual_BoolBool", (interp, frame, args) =>
                UEInterpreter.ToBool(args.Length > 0 ? args[0] : default(UEVal))
                == UEInterpreter.ToBool(args.Length > 1 ? args[1] : default(UEVal)));

            // execNotEqual_BoolBool (Core.dll.c:9212 / 0x10136270) — `A != B`
            PairV(243, "NotEqual_BoolBool", (interp, frame, args) =>
                UEInterpreter.ToBool(args.Length > 0 ? args[0] : default(UEVal))
                != UEInterpreter.ToBool(args.Length > 1 ? args[1] : default(UEVal)));
        }

        // Integer operators — bodies of UObject::exec*_Int* in Core.dll: int arithmetic, bitwise,
        // comparison, and in-place operators. The in-place variants
        // (AddAdd_PreInt, AddEqual_IntInt, etc.) take their first parameter
        // by reference; UELib exposes that as PropertyFlag.OutParm on the
        // UFunction declaration. Our CollectArgsWithOuts + WriteLValue
        // round-trip (UEInterpreter.cs) handles the writeback transparently —
        // the native just mutates args[0] before returning.
        protected void RegisterIntOps()
        {
            // ── Arithmetic ─────────────────────────────────────────────────
            // execAdd_IntInt (Core.dll.c:60616 / 0x101370b0) — `A + B`
            PairV(146, "Add_IntInt", (interp, frame, args) =>
                UEInterpreter.ToInt(args[0]) + UEInterpreter.ToInt(args[1]));
            // execSubtract_IntInt (Core.dll.c:64908 / 0x10137180) — `A - B`
            PairV(147, "Subtract_IntInt", (interp, frame, args) =>
                UEInterpreter.ToInt(args[0]) - UEInterpreter.ToInt(args[1]));
            // execMultiply_IntInt (Core.dll.c:59611) — `A * B`
            PairV(144, "Multiply_IntInt", (interp, frame, args) =>
                UEInterpreter.ToInt(args[0]) * UEInterpreter.ToInt(args[1]));
            // Core.dll 0x10137022: `cmp B,0; je` — for B == 0 the result is 0, no
            // exception; otherwise idiv.
            PairV(145, "Divide_IntInt", (interp, frame, args) =>
            {
                int b = UEInterpreter.ToInt(args[1]);
                return b == 0 ? 0 : UEInterpreter.ToInt(args[0]) / b;
            });
            // execSubtract_PreInt (Core.dll.c:65723 / 0x10136e50) — `-A` (unary minus)
            PairV(143, "Subtract_PreInt", (interp, frame, args) =>
                -UEInterpreter.ToInt(args[0]));
            // execComplement_PreInt (Core.dll.c:48758 / 0x10136cd0) — `~A` (bitwise NOT)
            PairV(141, "Complement_PreInt", (interp, frame, args) =>
                ~UEInterpreter.ToInt(args[0]));

            // ── Bitwise ────────────────────────────────────────────────────
            // execAnd_IntInt (Core.dll.c:64580 / 0x101378d0) — `A & B`
            PairV(156, "And_IntInt", (interp, frame, args) =>
                UEInterpreter.ToInt(args[0]) & UEInterpreter.ToInt(args[1]));
            // execOr_IntInt (Core.dll.c:38796 / 0x10137a70) — `A | B`
            PairV(158, "Or_IntInt", (interp, frame, args) =>
                UEInterpreter.ToInt(args[0]) | UEInterpreter.ToInt(args[1]));
            // execXor_IntInt (Core.dll.c:38423 / 0x101379a0) — `A ^ B`
            PairV(157, "Xor_IntInt", (interp, frame, args) =>
                UEVal.Of(UEInterpreter.ToInt(args[0]) ^ UEInterpreter.ToInt(args[1])));
            // execLessLess_IntInt (Core.dll.c:32474 / 0x10137250) — `A << B`
            PairV(148, "LessLess_IntInt", (interp, frame, args) =>
                UEInterpreter.ToInt(args[0]) << UEInterpreter.ToInt(args[1]));
            // execGreaterGreater_IntInt (Core.dll.c:61521 / 0x10137320) — `A >> B` (arithmetic shift)
            PairV(149, "GreaterGreater_IntInt", (interp, frame, args) =>
                UEInterpreter.ToInt(args[0]) >> UEInterpreter.ToInt(args[1]));
            // execGreaterGreaterGreater_IntInt (Core.dll.c:33902 / 0x10136d80) — `A >>> B` (logical
            // shift); C# integer right-shift is arithmetic for int, so cast
            // through uint to get unsigned-shift behavior.
            PairV(196, "GreaterGreaterGreater_IntInt", (interp, frame, args) =>
                (int)((uint)UEInterpreter.ToInt(args[0]) >> UEInterpreter.ToInt(args[1])));

            // ── Comparison (return bool) ───────────────────────────────────
            // execLess_IntInt (Core.dll.c:12381 / 0x101373f0) — `A < B`
            PairV(150, "Less_IntInt", (interp, frame, args) =>
                UEVal.Of(UEInterpreter.ToInt(args[0]) < UEInterpreter.ToInt(args[1])));
            // execGreater_IntInt (Core.dll.c:9189 / 0x101374c0) — `A > B`
            PairV(151, "Greater_IntInt", (interp, frame, args) =>
                UEVal.Of(UEInterpreter.ToInt(args[0]) > UEInterpreter.ToInt(args[1])));
            // execLessEqual_IntInt (Core.dll.c:57543 / 0x10137590) — `A <= B`
            PairV(152, "LessEqual_IntInt", (interp, frame, args) =>
                UEVal.Of(UEInterpreter.ToInt(args[0]) <= UEInterpreter.ToInt(args[1])));
            // execGreaterEqual_IntInt (Core.dll.c:53449 / 0x10137660) — `A >= B`
            PairV(153, "GreaterEqual_IntInt", (interp, frame, args) =>
                UEVal.Of(UEInterpreter.ToInt(args[0]) >= UEInterpreter.ToInt(args[1])));
            // execEqualEqual_IntInt (Core.dll.c:51351 / 0x10137730) — `A == B`
            PairV(154, "EqualEqual_IntInt", (interp, frame, args) =>
                UEVal.Of(UEInterpreter.ToInt(args[0]) == UEInterpreter.ToInt(args[1])));
            // execNotEqual_IntInt (Core.dll.c:25788 / 0x10137800) — `A != B`
            PairV(155, "NotEqual_IntInt", (interp, frame, args) =>
                UEVal.Of(UEInterpreter.ToInt(args[0]) != UEInterpreter.ToInt(args[1])));

            // ── In-place (arg 0 is OutParm; mutate args[0]) ───────────────
            // execAddAdd_PreInt (Core.dll.c:5914 / 0x10137f20) — `++A`
            PairV(163, "AddAdd_PreInt", (interp, frame, args) =>
            {
                int v = UEInterpreter.ToInt(args[0]) + 1;
                return Both(args, v);
            });
            // execSubtractSubtract_PreInt (Core.dll.c:10013 / 0x10137fe0) — `--A`
            PairV(164, "SubtractSubtract_PreInt", (interp, frame, args) =>
            {
                int v = UEInterpreter.ToInt(args[0]) - 1;
                return Both(args, v);
            });
            // execAddAdd_Int (Core.dll.c:55279 / 0x101380a0) — `A++` (post, returns old)
            PairV(165, "AddAdd_Int", (interp, frame, args) =>
            {
                int v = UEInterpreter.ToInt(args[0]);
                args[0] = v + 1;
                return v;
            });
            // execSubtractSubtract_Int (Core.dll.c:47504 / 0x10138160) — `A--` (post)
            PairV(166, "SubtractSubtract_Int", (interp, frame, args) =>
            {
                int v = UEInterpreter.ToInt(args[0]);
                args[0] = v - 1;
                return v;
            });
            // execAddEqual_IntInt (Core.dll.c:16217 / 0x10137d40) — `A += B`
            PairV(161, "AddEqual_IntInt", (interp, frame, args) =>
            {
                int v = UEInterpreter.ToInt(args[0]) + UEInterpreter.ToInt(args[1]);
                return Both(args, v);
            });
            // execSubtractEqual_IntInt (Core.dll.c:1384) — `A -= B`
            PairV(162, "SubtractEqual_IntInt", (interp, frame, args) =>
            {
                int v = UEInterpreter.ToInt(args[0]) - UEInterpreter.ToInt(args[1]);
                return Both(args, v);
            });
            // Core.dll 0x10137ba5: `fild A; fmul B; _ftol` — product in a
            // 64-bit mantissa (exact for int32×float), _ftol truncation
            // (outside int64 and NaN — 0, otherwise the low dword). Rounding A and the
            // product to float would make `100 *= 0.01` give 1
            // instead of shipped 0 (0.01f < 0.01).
            PairV(159, "MultiplyEqual_IntFloat", (interp, frame, args) =>
            {
                int v = X87.MulIntFloatFtol(UEInterpreter.ToInt(args[0]), UEInterpreter.AsFloat(args[1]));
                return Both(args, v);
            });
            // Core.dll 0x10137c97: B == 0.0 → A = _ftol(0.0) = 0; otherwise
            // `fild A; fdiv B; _ftol` (MSVCRT, truncation, outside int64 — 0) — the dividend
            // never passes through float. The quotient here is double (x87 — extended).
            PairV(160, "DivideEqual_IntFloat", (interp, frame, args) =>
            {
                int v = X87.DivIntFloatFtol(UEInterpreter.ToInt(args[0]), UEInterpreter.AsFloat(args[1]));
                return Both(args, v);
            });
        }

        // Byte operators — bodies of UObject::exec*_Byte* in Core.dll: byte in-place / increment operators
        // (class Object). uint8 wraparound via the (byte) cast. Same out-param
        // contract as int ops (arg 0 mutated, written back). Byte comparisons reuse
        // the Int handlers (by name the Core.dll decompile has only
        // exec{Add,Subtract,Multiply,Divide}Equal_ByteByte — no byte comparisons
        // among them). Previously absent →
        // `byte i; i++` silently no-op'd ("Unknown native idx=139").
        protected void RegisterByteOps()
        {
            // post: ReturnValue = A++ / A-- ; pre: ++A / --A — execAddAdd_Byte /
            // execSubtractSubtract_Byte / execAddAdd_PreByte / execSubtractSubtract_PreByte
            // (Core.dll.c:16726 / 64143 / 47830 / 13124)
            PairV(139, "AddAdd_Byte", (interp, frame, args) =>
            {
                byte v = (byte)UEInterpreter.ToInt(args[0]); args[0] = (byte)(v + 1); return v;
            });
            PairV(140, "SubtractSubtract_Byte", (interp, frame, args) =>
            {
                byte v = (byte)UEInterpreter.ToInt(args[0]); args[0] = (byte)(v - 1); return v;
            });
            PairV(137, "AddAdd_PreByte", (interp, frame, args) =>
            {
                byte v = (byte)(UEInterpreter.ToInt(args[0]) + 1); return Both(args, v);
            });
            PairV(138, "SubtractSubtract_PreByte", (interp, frame, args) =>
            {
                byte v = (byte)(UEInterpreter.ToInt(args[0]) - 1); return Both(args, v);
            });
            // in-place A op= B — execAddEqual_ByteByte / execSubtractEqual_ByteByte /
            // execMultiplyEqual_ByteByte / execDivideEqual_ByteByte (Core.dll.c:3616 /
            // 12145 / 13157 / 19521)
            PairV(135, "AddEqual_ByteByte", (interp, frame, args) =>
            {
                byte v = (byte)(UEInterpreter.ToInt(args[0]) + UEInterpreter.ToInt(args[1])); return Both(args, v);
            });
            PairV(136, "SubtractEqual_ByteByte", (interp, frame, args) =>
            {
                byte v = (byte)(UEInterpreter.ToInt(args[0]) - UEInterpreter.ToInt(args[1])); return Both(args, v);
            });
            PairV(133, "MultiplyEqual_ByteByte", (interp, frame, args) =>
            {
                byte v = (byte)(UEInterpreter.ToInt(args[0]) * UEInterpreter.ToInt(args[1])); return Both(args, v);
            });
            // Core.dll 0x10136779: for B == 0 A is NOT changed, the result is 0.
            PairV(134, "DivideEqual_ByteByte", (interp, frame, args) =>
            {
                int b = UEInterpreter.ToInt(args[1]);
                if (b == 0) return (byte)0;
                byte v = (byte)(UEInterpreter.ToInt(args[0]) / b); return Both(args, v);
            });
        }

        // Float operators — bodies of UObject::exec*_Float* in Core.dll: float arithmetic, comparison,
        // and in-place operator family. Same out-param contract as int ops
        // for the *Equal variants (arg 0 mutated, writes back via
        // CollectArgsWithOuts/WriteLValue).
        // `A op= B`: the result goes to the out argument and is the call's value.
        static UEVal Both(UEVal[] args, int v) { args[0] = v; return v; }
        static UEVal Both(UEVal[] args, byte v) { args[0] = v; return v; }
        static UEVal Both(UEVal[] args, float v) { args[0] = v; return v; }
        static UEVal Both(UEVal[] args, UEVector v) { args[0] = v; return v; }
        static UEVal Both(UEVal[] args, UERotator v) { args[0] = v; return v; }

        protected void RegisterFloatOps()
        {
            // ── Unary / power / arithmetic ────────────────────────────────
            // execSubtract_PreFloat (Core.dll.c:9304 / 0x101385b0) — `-A`
            PairV(169, "Subtract_PreFloat", (interp, frame, args) =>
                -UEInterpreter.AsFloat(args[0]));
            // execMultiplyMultiply_FloatFloat (Core.dll.c:21912 / 0x10138660) — `A ** B`
            // (power): (float)appPow(double, double) → MSVCRT _CIpow; bit-exactness is not
            // established
            // Original: Core.dll ?execMultiplyMultiply_FloatFloat@UObject@@QAEXAAUFFrame@@QAX@Z [HP3 0x10123d70]
            // HP3: (float)appPow(qword A, qword B) = msvcr70 _CIpow, its SSE2 body (Msvcr70PowSse2; D-93).
            PairV(170, "MultiplyMultiply_FloatFloat", (interp, frame, args) => Hp3
                ? (float)Msvcr70PowSse2.Pow(UEInterpreter.AsFloat(args[0]), UEInterpreter.AsFloat(args[1]))
                : (float)System.Math.Pow(
                    UEInterpreter.AsFloat(args[0]),
                    UEInterpreter.AsFloat(args[1])));
            // execMultiply_FloatFloat (Core.dll.c:28351 / 0x10138740) — `A * B`
            PairV(171, "Multiply_FloatFloat", (interp, frame, args) =>
                X87.Mul(UEInterpreter.AsFloat(args[0]), UEInterpreter.AsFloat(args[1])));
            // execDivide_FloatFloat (Core.dll.c:51871 / 0x10138810) — `A / B`
            PairV(172, "Divide_FloatFloat", (interp, frame, args) =>
                X87.Div(UEInterpreter.AsFloat(args[0]), UEInterpreter.AsFloat(args[1])));
            // execPercent_FloatFloat (Core.dll.c:63768 / 0x101388e0) — `A % B`
            // HP3: (float)appFmod(qword A, qword B) = msvcr70 _CIfmod (UEX87Transcendental.CIfmod).
            // Original: Core.dll ?execPercent_FloatFloat@UObject@@QAEXAAUFFrame@@QAX@Z [HP3 0x10123f00]
            PairV(173, "Percent_FloatFloat", (interp, frame, args) => Hp3
                ? (float)UEX87Transcendental.CIfmod(UEInterpreter.AsFloat(args[0]), UEInterpreter.AsFloat(args[1]))
                : UEInterpreter.AsFloat(args[0]) % UEInterpreter.AsFloat(args[1]));
            if (Hp3)
            {
                // fld dword A; fstp qword; call appAsin / appAcos (fld qword; jmp msvcr70 _CIasin / _CIacos); fstp dword.
                // Original: Core.dll ?execAsin@UObject@@QAEXAAUFFrame@@QAX@Z [HP3 0x101248b0]
                PairV(0, "Asin", (interp, frame, args) => UEX87Transcendental.CIasin(
                    X87Ext.From(UEInterpreter.AsFloat(args[0])), UEWorldFrameProducer.FastMathWindow, toFloat: true).ToFloat());
                // Original: Core.dll ?execAcos@UObject@@QAEXAAUFFrame@@QAX@Z [HP3 0x10124990]
                PairV(0, "Acos", (interp, frame, args) => UEX87Transcendental.CIacos(
                    X87Ext.From(UEInterpreter.AsFloat(args[0])), UEWorldFrameProducer.FastMathWindow, toFloat: true).ToFloat());
            }
            // execAdd_FloatFloat (Core.dll.c:32180 / 0x101389c0) — `A + B`
            PairV(174, "Add_FloatFloat", (interp, frame, args) =>
                X87.Add(UEInterpreter.AsFloat(args[0]), UEInterpreter.AsFloat(args[1])));
            // execSubtract_FloatFloat (Core.dll.c:41677 / 0x10138a90) — `A - B`
            PairV(175, "Subtract_FloatFloat", (interp, frame, args) =>
                X87.Sub(UEInterpreter.AsFloat(args[0]), UEInterpreter.AsFloat(args[1])));

            // ── Comparison (return bool) ───────────────────────────────────
            // Less_FloatFloat — x87 fcomp (X87Less above): `A < B` or a NaN operand -> true.
            PairV(176, "Less_FloatFloat", (interp, frame, args) =>
                UEVal.Of(X87Less(UEInterpreter.AsFloat(args[0]), UEInterpreter.AsFloat(args[1]))));
            // execGreater_FloatFloat (Core.dll.c:67258 / 0x10138c40) — `A > B`
            PairV(177, "Greater_FloatFloat", (interp, frame, args) =>
                UEVal.Of(UEInterpreter.AsFloat(args[0]) > UEInterpreter.AsFloat(args[1])));
            // LessEqual_FloatFloat — x87 fcomp (X87LessEqual): `A <= B` or a NaN operand -> true.
            PairV(178, "LessEqual_FloatFloat", (interp, frame, args) =>
                UEVal.Of(X87LessEqual(UEInterpreter.AsFloat(args[0]), UEInterpreter.AsFloat(args[1]))));
            // execGreaterEqual_FloatFloat (Core.dll.c:58163 / 0x10138e00) — `A >= B`
            PairV(179, "GreaterEqual_FloatFloat", (interp, frame, args) =>
                UEVal.Of(UEInterpreter.AsFloat(args[0]) >= UEInterpreter.AsFloat(args[1])));
            // EqualEqual_FloatFloat — x87 fcomp (X87Equal): `A == B` or a NaN operand -> true.
            PairV(180, "EqualEqual_FloatFloat", (interp, frame, args) =>
                UEVal.Of(X87Equal(UEInterpreter.AsFloat(args[0]), UEInterpreter.AsFloat(args[1]))));
            // NotEqual_FloatFloat — negation of X87Equal: false with a NaN operand.
            PairV(181, "NotEqual_FloatFloat", (interp, frame, args) =>
                UEVal.Of(!X87Equal(UEInterpreter.AsFloat(args[0]), UEInterpreter.AsFloat(args[1]))));

            // ── In-place (arg 0 OutParm) ──────────────────────────────────
            // execMultiplyEqual_FloatFloat (Core.dll.c:33946 / 0x101391a0) — `A *= B`
            PairV(182, "MultiplyEqual_FloatFloat", (interp, frame, args) =>
            {
                float v = X87.Mul(UEInterpreter.AsFloat(args[0]), UEInterpreter.AsFloat(args[1]));
                return Both(args, v);
            });
            // execDivideEqual_FloatFloat (Core.dll.c:1298 / 0x10139280) — `A /= B`
            PairV(183, "DivideEqual_FloatFloat", (interp, frame, args) =>
            {
                float v = X87.Div(UEInterpreter.AsFloat(args[0]), UEInterpreter.AsFloat(args[1]));
                return Both(args, v);
            });
            // execAddEqual_FloatFloat (Core.dll.c:39089 / 0x10139360) — `A += B`
            PairV(184, "AddEqual_FloatFloat", (interp, frame, args) =>
            {
                float v = X87.Add(UEInterpreter.AsFloat(args[0]), UEInterpreter.AsFloat(args[1]));
                return Both(args, v);
            });
            // execSubtractEqual_FloatFloat (Core.dll.c:12081 / 0x10139440) — `A -= B`
            PairV(185, "SubtractEqual_FloatFloat", (interp, frame, args) =>
            {
                float v = X87.Sub(UEInterpreter.AsFloat(args[0]), UEInterpreter.AsFloat(args[1]));
                return Both(args, v);
            });
        }

        // String functions and operators — bodies of UObject::exec* in Core.dll
        // for UE1 v220 (the secondary registrations at idx 197+ are for
        // newer engine versions, not HP1).
        // Pure string intrinsics (no game bridge) — safe for the
        // headless core. Localize is Core-owned (RegisterLocalizationOps).
        protected void RegisterStringOpsPure()
        {
            // ── Constructors / accessors ──────────────────────────────────
            // execConcat_StringString (Core.dll.c:16447 / 0x1013e5b0) — `A $ B` (string concatenation)
            PairV(112, "Concat_StrStr", (interp, frame, args) =>
                UEVal.FromObject((Str(args[0]) ?? "") + (Str(args[1]) ?? "")));
            // execAt_StringString (Core.dll.c:26971 / 0x1013e7a0) — `A @ B` (concat with single space)
            PairV(168, "At_StrStr", (interp, frame, args) =>
                UEVal.FromObject((Str(args[0]) ?? "") + " " + (Str(args[1]) ?? "")));
            // execLen (Core.dll.c:16821) — string length
            PairV(125, "Len", (interp, frame, args) =>
                (Str(args[0]) ?? "").Length);
            // FString::Caps (Core.dll.c:64283): only 'a'..'z' (0x60 < c < 0x7b)
            // are reduced by 0x20; other characters (incl. non-ASCII) stay as-is.
            PairV(235, "Caps", (interp, frame, args) => UEVal.FromObject(ShippedCaps(Str(args[0]) ?? "")));
            // Original: Core.dll ?execSetPropertyText@UObject@@QAEXAAUFFrame@@QAX@Z [HP1 0x10142320] [HP2 0x10143850] [HP3 0x1012c130]
            // UObject::execSetPropertyText (Core.dll.c:4734): the same field walk; RF_Public (+0x1c & 4) and not
            // CPF_Const (PropertyFlags +0x3c & 2), then ImportText(Value, this + Offset, PortFlags 1) via slot +0x88:
            // element 0; a value ImportText does not accept leaves the property unchanged. HP3 (disassembly read): the
            // same body on UE2's layout (PropertyFlags +0x40, Offset +0x4c, ImportText slot +0xa0; P_FINISH also steps
            // a 0x42 DebugInfo). Matched for HP3: UNameProperty::ImportText [HP3 0x1014ec10] (ReadToken [HP3 0x1014da30],
            // 0x400 chars, no dots, then FName(Temp, FNAME_Add)) and UBoolProperty::ImportText [HP3 0x1014e630] (the same
            // ReadToken; appStricmp "1" / "True" / GTrue sets BitMask +0x70, "0" / "False" / GFalse clears it, anything
            // else refuses) — ReadToken judged by tools/hp3/propertytext_judge.py. Any other property class stops loudly
            // until its HP3 ImportText is matched.
            PairV(0, "SetPropertyText", (interp, frame, args) =>
            {
                UEObject self = frame.Context ?? frame.Object;
                UProperty prop = FindPropertyText(self, Str(args.Length > 0 ? args[0] : default(UEVal)) ?? "");
                if (prop is null || !prop.HasObjectFlag(UELib.Flags.ObjectFlagsLO.Public)
                    || prop.PropertyFlags.HasFlag(UELib.Flags.PropertyFlag.Const)) return default;
                if (Hp3 && prop.Type is not (UELib.Types.PropertyType.NameProperty or UELib.Types.PropertyType.BoolProperty))
                {
                    OnUnknownNative(0, "SetPropertyText", $"{self.Class?.Name}.{prop.Name} ({prop.Type}: its HP3 ImportText is not matched)");
                    return default;
                }
                string key = prop.Name.ToString();
                object cur = self.GetProp(key);
                if (prop.ArrayDim > 1)
                {
                    // A static array is preallocated to its list form by LoadDefaults; without it element 0 has no
                    // slot to write (as in LoadConfig): loud, never the scalar over the whole array.
                    if (cur is not System.Collections.IList list)
                        throw new InvalidOperationException("SetPropertyText: static array " + key
                            + " not preallocated on " + self.Class?.Name);
                    if (list.Count == 0) list.Add(null);
                    object e = list[0];
                    if (UEObjectConfig.ImportText(prop, Str(args.Length > 1 ? args[1] : default(UEVal)) ?? "", ref e)) list[0] = e;
                    return default;
                }
                if (UEObjectConfig.ImportText(prop, Str(args.Length > 1 ? args[1] : default(UEVal)) ?? "", ref cur)) self.Props.Put(key, cur);
                return default;
            });
            // Original: Core.dll ?execGetPropertyText@UObject@@QAEXAAUFFrame@@QAX@Z [HP1 0x10142050] [HP2 0x101435c0]
            // UObject::execGetPropertyText (Core.dll.c:27996): FUN_10147c30 = UProperty walk of the class chain (own
            // fields, then super, vtable +0x6c), appStricmp on the name; no field or not RF_Public (ObjectFlags +0x1c & 4)
            // -> ""; otherwise ExportText(0, buf, this, this, PortFlags 1) via slot +0x8c: element 0, PPF_Localized.
            PairV(0, "GetPropertyText", (interp, frame, args) =>
            {
                UEObject self = frame.Context ?? frame.Object;
                string name = Str(args.Length > 0 ? args[0] : default(UEVal)) ?? "";
                UProperty prop = FindPropertyText(self, name);
                if (prop is null || !prop.HasObjectFlag(UELib.Flags.ObjectFlagsLO.Public)) return UEVal.FromObject("");
                object v = self.GetProp(prop.Name.ToString());
                if (v is System.Collections.IList list && prop.ArrayDim > 1) v = list.Count > 0 ? list[0] : null;
                if (prop.Type == UELib.Types.PropertyType.BoolProperty)
                {
                    // UBoolProperty::ExportTextItem (Core.dll.c:18767): PortFlags & 1 -> GTrue/GFalse (D03).
                    return UEVal.FromObject(UEValue.ToBool(v) ? UELocalization.GTrue : UELocalization.GFalse);
                }
                return UEVal.FromObject(UEObjectConfig.ExportTextItem(prop, v));
            });
            // UObject::execGetEnum (Core.dll.c:33418, export 0x22b6): result NAME_None unless E IsA UEnum and
            // i < Names.Num (+0x38) — then Names(i) (+0x34). No native index in HP1 (iNative 0).
            PairV(0, "GetEnum", (interp, frame, args) =>
            {
                IReadOnlyList<string> names = EnumNamesOf(args.Length > 0 ? args[0].ToObject() : null);
                int i = args.Length > 1 ? UEInterpreter.ToInt(args[1]) : 0;
                if (names is null || i >= names.Count) return UEVal.FromObject(new UEName("None"));
                // 0x101428bf `cmp; jge`: signed, no lower bound — a negative i reads before the Names data (not emulable).
                if (i < 0) throw new InvalidOperationException($"GetEnum: negative index {i} reads outside Names in the original");
                return UEVal.FromObject(new UEName(names[i]));
            });
            // Locs (238) is NOT registered: HP1 has no such native — no execLocs
            // in Core.dll, no Locs name in Core.u (only FString::Locs,
            // Core.dll.c:7393). A call to native 238 goes loudly to OnUnknownNative.
            // ── Substring family ──────────────────────────────────────────
            // execLeft (Core.dll.c:22754 / 0x1013fdb0) — substring(0, clamp(i, 0, len))
            PairV(128, "Left", (interp, frame, args) =>
            {
                var s = Str(args[0]) ?? "";
                int i = System.Math.Max(0, System.Math.Min(UEInterpreter.ToInt(args[1]), s.Length));
                return UEVal.FromObject(s.Substring(0, i));
            });
            // execRight (Core.dll.c:28435) — last `count` chars
            PairV(234, "Right", (interp, frame, args) =>
            {
                var s = Str(args[0]) ?? "";
                int count = System.Math.Max(0, System.Math.Min(UEInterpreter.ToInt(args[1]), s.Length));
                return UEVal.FromObject(s.Substring(s.Length - count, count));
            });
            // execMid -> FString::Mid (Core.dll.c:35057): Count defaults to 0xffff;
            // Start and End = Start + Count are compared UNSIGNED:
            //   Start' = (uint)Start < Len ? Start : Len;
            //   End'   = (uint)End >= Start' ? min((uint)End, Len) : Start'.
            // A negative Start gives an empty string.
            PairV(127, "Mid", (interp, frame, args) =>
            {
                var s = Str(args[0]) ?? "";
                int start = UEInterpreter.ToInt(args[1]);
                int count = (args.Length > 2 && !args[2].IsNull) ? UEInterpreter.ToInt(args[2]) : 0xffff;
                return UEVal.FromObject(ShippedMid(s, start, count));
            });

            // ── Search / character ─────────────────────────────────────────
            // execInStr (Core.dll.c:65471) — index of substring, -1 if not found.
            PairV(126, "InStr", (interp, frame, args) =>
                (Str(args[0]) ?? "").IndexOf(Str(args[1]) ?? "", StringComparison.Ordinal));
            // execAsc (Core.dll.c:24245): `(ushort)*Str` — the whole first character
            // (16 bits), 0 for an empty string.
            PairV(237, "Asc", (interp, frame, args) =>
            {
                var s = Str(args[0]) ?? "";
                return s.Length > 0 ? (int)s[0] : 0;
            });
            // execChr (Core.dll.c:43715): character `A & 0xffff`; for a zero
            // character the string is EMPTY (length by appStrlen), not "\0".
            PairV(236, "Chr", (interp, frame, args) =>
            {
                int c = UEInterpreter.ToInt(args[0]) & 0xffff;
                return UEVal.FromObject(c == 0 ? "" : new string((char)c, 1));
            });

            // ── Comparison (return bool) ───────────────────────────────────
            // execLess_StringString (Core.dll.c:10051 / 0x1013e990) — lexicographic `A < B`
            PairV(115, "Less_StrStr", (interp, frame, args) =>
                UEVal.Of(string.CompareOrdinal(Str(args[0]) ?? "", Str(args[1]) ?? "") < 0));
            // execGreater_StringString (Core.dll.c:42173 / 0x1013eba0) — `A > B`
            PairV(116, "Greater_StrStr", (interp, frame, args) =>
                UEVal.Of(string.CompareOrdinal(Str(args[0]) ?? "", Str(args[1]) ?? "") > 0));
            // execLessEqual_StringString (Core.dll.c:51122 / 0x1013edb0) — `A <= B`
            PairV(120, "LessEqual_StrStr", (interp, frame, args) =>
                UEVal.Of(string.CompareOrdinal(Str(args[0]) ?? "", Str(args[1]) ?? "") <= 0));
            // execGreaterEqual_StringString (Core.dll.c:61185 / 0x1013efc0) — `A >= B`
            PairV(121, "GreaterEqual_StrStr", (interp, frame, args) =>
                UEVal.Of(string.CompareOrdinal(Str(args[0]) ?? "", Str(args[1]) ?? "") >= 0));
            // execEqualEqual_StringString (Core.dll.c:22595 / 0x1013f1d0) — `A == B`
            PairV(122, "EqualEqual_StrStr", (interp, frame, args) =>
                UEVal.Of((Str(args[0]) ?? "") == (Str(args[1]) ?? "")));
            // execNotEqual_StringString (Core.dll.c:60642) — `A != B`
            PairV(123, "NotEqual_StrStr", (interp, frame, args) =>
                UEVal.Of((Str(args[0]) ?? "") != (Str(args[1]) ?? "")));
            // execComplementEqual_StringString (Core.dll.c:28895) — `A ~= B`, case-insensitive
            // equality. CutScene.handleCast
            // uses it to match command keywords (Command ~= "MOVETO" etc.).
            // execComplementEqual_StringString (Core.dll.c:28895): appStricmp ==
            // msvcrt _wcsicmp. No shipped module imports setlocale
            // (import tables of Core/Engine/.../HP.exe), so the CRT stays in the
            // "C" locale: case folds only for 'A'..'Z'.
            PairV(124, "ComplementEqual_StrStr", (interp, frame, args) =>
                UEVal.Of(AsciiStricmpEquals(Str(args[0]) ?? "", Str(args[1]) ?? "")));
        }

        // Math functions — bodies of UObject::exec* in Core.dll. All pure (no
        // game bridge). Float trig/exp/sqrt map to System.Math; Rand/FRand use
        // the shared shipped MSVCRT stream in HP1.Core.
        protected void RegisterMathOps()
        {
            // Core.dll execAbs (0x10139549): `fcomp 0.0; test ah,1; jne -> fchs`
            // — the sign flips only when A < 0 (and for NaN); Abs(-0.0) = -0.0.
            PairV(186, "Abs", (interp, frame, args) =>
            {
                float a = UEInterpreter.AsFloat(args[0]);
                return a < 0f || float.IsNaN(a) ? -a : a;
            });
            // Sin/Cos/Tan/Atan — radians. execSin/Cos/Tan/Atan call appSin/appCos/appTan/appAtan (Core 0x101260a0
            // fsin, 0x101260b0 fcos, 0x101260d0 fptan; fstp st(0), 0x101260e0 fld1; fpatan) on the qword argument;
            // the result goes out by fstp dword. UEX87Transcendental: correctly rounded 64-bit results; finite
            // |x| >= 2^63: fsin/fcos leave x (C2), appTan reads the popped register (NaN); ±inf -> the indefinite NaN.
            // ±0 gives ±0 for sin, tan, atan (X87Ext keeps the sign of zero).
            PairV(187, "Sin", (interp, frame, args) =>
                UEX87Transcendental.Fsin(X87Ext.From(UEInterpreter.AsFloat(args[0]))).ToFloat());
            PairV(188, "Cos", (interp, frame, args) =>
                UEX87Transcendental.Fcos(X87Ext.From(UEInterpreter.AsFloat(args[0]))).ToFloat());
            PairV(189, "Tan", (interp, frame, args) =>
                UEX87Transcendental.AppTan(X87Ext.From(UEInterpreter.AsFloat(args[0]))).ToFloat());
            // HP3: Atan(A, B) = appAtan2(A, B) [HP3 0x10118bd0] (fld A; fld B; fpatan), each argument stored as a qword.
            // Original: Core.dll ?execAtan@UObject@@QAEXAAUFFrame@@QAX@Z [HP3 0x10124a70]
            PairV(190, "Atan", (interp, frame, args) => Hp3
                ? UEX87Transcendental.Fpatan(X87Ext.From(UEInterpreter.AsFloat(args[0])), X87Ext.From(UEInterpreter.AsFloat(args[1]))).ToFloat()
                : UEX87Transcendental.AppAtan(X87Ext.From(UEInterpreter.AsFloat(args[0]))).ToFloat());
            if (Hp3)
            {
                // A' = A & 0xffff, B' = B & 0xffff; |A' − B'| > 0x8000 ? A' < B' : A' > B'.
                // Original: Core.dll ?execClockwiseFrom_IntInt@UObject@@QAEXAAUFFrame@@QAX@Z [HP3 0x10127120]
                PairV(0, "ClockwiseFrom_IntInt", (interp, frame, args) =>
                {
                    int a = UEInterpreter.ToInt(args[0]) & 0xffff, b = UEInterpreter.ToInt(args[1]) & 0xffff;
                    return Math.Abs(a - b) > 0x8000 ? a < b : a > b;
                });
            }
            // execExp (Core 0x101398a0) / execLoge (0x10139950): fld dword A; fstp qword; call appExp / appLoge; fstp dword
            // Result — the 80-bit st0 is rounded to float once. appExp's fmul / fsub / fadd follow the window (PC24 in the
            // render window); appLoge has no PC-dependent step. Models: UEX87Transcendental.AppExp / AppLoge (judge:
            // validate_core_math_natives.py, real bodies, f2xm1 / fyl2x correctly rounded by x87_cr).
            // Original: Core.dll ?execExp@UObject@@QAEXAAUFFrame@@QAX@Z [HP1 0x101398a0] (thunk 0x10102824)
            PairV(191, "Exp", (interp, frame, args) => UEX87Transcendental.AppExp(
                X87Ext.From(UEInterpreter.AsFloat(args[0])).ToDouble(), UEWorldFrameProducer.FastMathWindow).ToFloat());
            // Original: Core.dll ?execLoge@UObject@@QAEXAAUFFrame@@QAX@Z [HP1 0x10139950] (thunk 0x10102144)
            PairV(192, "Loge", (interp, frame, args) =>
                UEX87Transcendental.AppLoge(X87Ext.From(UEInterpreter.AsFloat(args[0])).ToDouble()).ToFloat());
            // execSqrt (Core.dll.c:43915 / 0x10139a00) / execSquare (:7049 / 0x10139ab0)
            PairV(193, "Sqrt", (interp, frame, args) =>
                X87.Sqrt(UEInterpreter.AsFloat(args[0])));
            PairV(194, "Square", (interp, frame, args) =>
            {
                float a = UEInterpreter.AsFloat(args[0]);
                return a * a;
            });
            // execMin (Core.dll.c:17627 / 0x101382e0) / execMax (:11531 / 0x101383c0) /
            // execClamp — int
            PairV(249, "Min", (interp, frame, args) =>
                System.Math.Min(UEInterpreter.ToInt(args[0]), UEInterpreter.ToInt(args[1])));
            PairV(250, "Max", (interp, frame, args) =>
                System.Math.Max(UEInterpreter.ToInt(args[0]), UEInterpreter.ToInt(args[1])));
            // execClamp (Core.dll.c:24065) — `clamp(V, A, B)`
            PairV(251, "Clamp", (interp, frame, args) =>
            {
                int v = UEInterpreter.ToInt(args[0]);
                int lo = UEInterpreter.ToInt(args[1]);
                int hi = UEInterpreter.ToInt(args[2]);
                return v < lo ? lo : (v > hi ? hi : v);
            });
            // Core.dll execFMax (0x10139d13): `fcomp; test ah,1; jne` — A when
            // A >= B (including equal ±0), otherwise and for NaN — B.
            // System.Math.Max would pick +0 and NaN.
            PairV(245, "FMax", (interp, frame, args) =>
            {
                float a = UEInterpreter.AsFloat(args[0]), b = UEInterpreter.AsFloat(args[1]);
                return a >= b ? a : b;
            });
            // Core.dll execFMin (0x10139c33): `test ah,0x41; je` — B only when
            // A > B; when equal or unordered — A.
            // Original: Core.dll ?execFMin@UObject@@QAEXAAUFFrame@@QAX@Z [HP3 0x10124ce0]
            PairV(244, "FMin", (interp, frame, args) =>
            {
                float a = UEInterpreter.AsFloat(args[0]), b = UEInterpreter.AsFloat(args[1]);
                // HP3 [0x10124ce0]: `fld A; fcomp B; test ah, 0x41; jp` -> A only when A <= B (ordered), else B.
                return Hp3 ? (a <= b ? a : b) : a > b ? b : a;
            });
            // execFClamp (Core.dll.c:46203; disasm 0x10139e11..0x10139e5f) — float `clamp(V, A, B)`: `fld V; fcomp A;
            // test ah, 1` (V < A or unordered) -> A; else `fld V; fcomp B; test ah, 1` (V < B or unordered) -> V; else B.
            // Original: Core.dll ?execFClamp@UObject@@QAEXAAUFFrame@@QAX@Z [HP3 0x10124e20]
            PairV(246, "FClamp", (interp, frame, args) =>
            {
                float v = UEInterpreter.AsFloat(args[0]);
                float lo = UEInterpreter.AsFloat(args[1]);
                float hi = UEInterpreter.AsFloat(args[2]);
                // HP3 [0x10124e20]: both compares `test ah, 5; jp` -> V < A ? A : V < B ? V : B, a NaN falls through to B.
                if (Hp3) return v < lo ? lo : v < hi ? v : hi;
                return !(v >= lo) ? lo : !(v >= hi) ? v : hi;
            });
            // Core.dll execLerp (0x10139f41): `fld B; fsub A; fmul Alpha; fadd A;
            // fstp dword` — the whole chain in a 64-bit mantissa, one rounding
            // to float at the end.
            PairV(247, "Lerp", (interp, frame, args) =>
                X87.Lerp(UEInterpreter.AsFloat(args[0]), UEInterpreter.AsFloat(args[1]),
                         UEInterpreter.AsFloat(args[2])));
            // Core.dll execRand (0x10138255): `A > 0 ? appRand() % A : 0` (idiv,
            // A unbounded; for A <= 0 rand() is not called). Clamping to
            // Min(A, 32767) would give 0 instead of 32767 when A > 32767 and rand() = 32767.
            PairV(167, "Rand", (interp, frame, args) =>
            {
                int max = UEInterpreter.ToInt(args[0]);
                return max > 0 ? NextRandomInt15() % max : 0;
            });
            // execFRand (Core.dll.c:66816) — random float in [0, 1)
            PairV(195, "FRand", (interp, frame, args) =>
                NextRandomFloat01());
            // execRandRange (Core.dll.c:6905) -> appRandRange(float,float)
            // (0x101261a0) at the caller's precision (PC64 game tick, PC24 render window).
            PairV(1033, "RandRange", (interp, frame, args) =>
                NextRandomRange(UEInterpreter.AsFloat(args[0]), UEInterpreter.AsFloat(args[1])));
        }

        // Vector/Rotator operators — bodies of UObject::exec* in Core.dll: Vector (HP1.UEScript.UEVector) and
        // Rotator (UERotator) intrinsic math. Pure arithmetic in UE1 space;
        // no engine-to-frontend conversion here (that lives in the SetLocation/
        // SetRotation bridge). The coordinate-transform operators
        // (>>/<< VectorRotator, idx 275/276) and Vector<->Rotator casts are
        // deferred to the transform-bridge commit where UE1's Coords::Rotation
        // convention is established.
        protected void RegisterVectorOps()
        {
            // ── Vector arithmetic ─────────────────────────────────────────
            PairV(211, "Subtract_PreVector", (interp, frame, args) =>      // -A
                -UEInterpreter.AsVector3(args[0]));
            PairV(212, "Multiply_VectorFloat", (interp, frame, args) =>    // A*B
                X87.Mul(UEInterpreter.AsVector3(args[0]), UEInterpreter.AsFloat(args[1])));
            PairV(213, "Multiply_FloatVector", (interp, frame, args) =>    // A*B
                X87.Mul(UEInterpreter.AsVector3(args[1]), UEInterpreter.AsFloat(args[0])));
            PairV(214, "Divide_VectorFloat", (interp, frame, args) =>      // A/B, see X87.DivVectorFloat
                X87.DivVectorFloat(UEInterpreter.AsVector3(args[0]), UEInterpreter.AsFloat(args[1])));
            PairV(215, "Add_VectorVector", (interp, frame, args) =>        // A+B
                X87.Add(UEInterpreter.AsVector3(args[0]), UEInterpreter.AsVector3(args[1])));
            PairV(216, "Subtract_VectorVector", (interp, frame, args) =>   // A-B
                X87.Sub(UEInterpreter.AsVector3(args[0]), UEInterpreter.AsVector3(args[1])));
            // execEqualEqual_VectorVector / execNotEqual_VectorVector (Core.dll.c:12350 /
            // 36660) — component-wise EXACT float comparison via x87 fcomp
            // (X87Equal: a NaN component compares equal; 0x1013be60). An approximate
            // (~1e-5 epsilon) comparison would turn sub-milliunit residuals (Harry.uc:910 `Acceleration ==
            // vect(0,0,0)`) into false equality. Same fix as VectorToBool above.
            PairV(217, "EqualEqual_VectorVector", (interp, frame, args) =>
            { // A==B
                var a = UEInterpreter.AsVector3(args[0]); var b = UEInterpreter.AsVector3(args[1]);
                return X87Equal(a.x, b.x) && X87Equal(a.y, b.y) && X87Equal(a.z, b.z);
            });
            PairV(218, "NotEqual_VectorVector", (interp, frame, args) =>
            {   // A!=B
                var a = UEInterpreter.AsVector3(args[0]); var b = UEInterpreter.AsVector3(args[1]);
                return !(X87Equal(a.x, b.x) && X87Equal(a.y, b.y) && X87Equal(a.z, b.z));
            });
            // Core.dll execDot_VectorVector (0x1013c09e): (Az·Bz + Ay·By) + Ax·Bx
            // in a 64-bit mantissa, fstp dword.
            PairV(219, "Dot_VectorVector", (interp, frame, args) =>        // dot
                X87.Dot(UEInterpreter.AsVector3(args[0]), UEInterpreter.AsVector3(args[1])));
            // execGreaterGreater_VectorRotator / execLessLess_VectorRotator
            // (Core.dll.c:24784 / 18270) — pure vector⊗rotator transforms (moved here
            // UEValue.Rotate/UnRotate is a 1:1 Coords::Rotation port).
            // `V >> R` transforms V from R's local frame to world; `V << R` the
            // inverse (world → local). Used by camera-target placement.
            PairV(276, "GreaterGreater_VectorRotator", (interp, frame, args) =>  // V >> R
                UEValue.RotateVector(UEInterpreter.AsVector3(args[0]), UEInterpreter.AsRotator(args[1])));
            PairV(275, "LessLess_VectorRotator", (interp, frame, args) =>        // V << R
                UEValue.UnRotateVector(UEInterpreter.AsVector3(args[0]), UEInterpreter.AsRotator(args[1])));
            // Core.dll execCross_VectorVector (0x1013c16e): each component is the
            // difference of two exact products in a 64-bit mantissa, fstp dword.
            PairV(220, "Cross_VectorVector", (interp, frame, args) =>      // cross
                X87.Cross(UEInterpreter.AsVector3(args[0]), UEInterpreter.AsVector3(args[1])));
            // execMultiply_VectorVector (Core.dll.c:59951) — COMPONENT-WISE A*B (vec3*vec3
            // is component-wise, NOT the dot product).
            PairV(296, "Multiply_VectorVector", (interp, frame, args) =>   // A*B (per-component)
                X87.Mul(UEInterpreter.AsVector3(args[0]), UEInterpreter.AsVector3(args[1])));
            // Core.dll execVSize (0x1013c763): (Z²+Y²)+X² in a 64-bit mantissa,
            // fstp qword, appSqrt (fsqrt, PC64), fstp dword.
            PairV(225, "VSize", (interp, frame, args) =>
                X87.VSize(UEInterpreter.AsVector3(args[0])));
            // Normal (226, execNormal 0x1013c810: one call of FVector::SafeNormal) — X87.SafeNormal, PC64 or PC24 by
            // the render window; checked against the original in both precisions.
            // Original: Core.dll ?execNormal@UObject@@QAEXAAUFFrame@@QAX@Z [HP3 0x10125ff0]
            PairV(226, "Normal", (interp, frame, args) => X87.SafeNormal(UEInterpreter.AsVector3(args[0])));
            // UObject::execNormalize (Core.dll 0x1013e320, from disasm): each
            // rotator component (Pitch, Yaw, Roll) is `& 0xffff`, and values above 0x7fff
            // are reduced by 0x10000, i.e. wrapped into [−32768, 32767]. Called
            // by name (HPBase.spellVoldemortTracking.Tick, the Hub5 final fight).
            PairV(0, "Normalize", (interp, frame, args) =>
            {
                UERotator r = UEInterpreter.AsRotator(args[0]);
                static int Wrap(int c) { int w = c & 0xffff; return w > 0x7fff ? w - 0x10000 : w; }
                return new UERotator(Wrap(r.Pitch), Wrap(r.Yaw), Wrap(r.Roll));
            });
            // Core.dll.c:63839 UObject::execVRand — reject-sample a cube, `while (1.0 <
            // x²+y²+z²)` keeps points INSIDE the unit ball, then normalize → uniform on the
            // sphere. Components are raw UE space (just a direction).
            PairV(252, "VRand", (interp, frame, args) => VRandBody(_random));
            // VSize2D (native 271) — no execVSize2D body found by name in the Core/Engine
            // decompiles; not verified. Length of the horizontal (XY) components.
            // Our Vector3 holds raw UE (X,Y,Z); UE's 2D plane is XY (Z is up).
            PairV(271, "VSize2D", (interp, frame, args) =>
            {
                var v = UEInterpreter.AsVector3(args[0]);
                return (float)Math.Sqrt(v.x * v.x + v.y * v.y);
            });
            // Core.dll execMirrorVectorByNormal (0x1013cd2e): N = SafeNormal(Normal)
            // (not assumed to be unit length), see X87.Mirror.
            // Original: Core.dll ?execMirrorVectorByNormal@UObject@@QAEXAAUFFrame@@QAX@Z [HP3 0x10126340]
            PairV(300, "MirrorVectorByNormal", (interp, frame, args) =>
                X87.Mirror(UEInterpreter.AsVector3(args[0]), UEInterpreter.AsVector3(args[1])));

            // execGetAxes (Core.dll.c:53242 / 0x1013d940): GetAxes(Rotation, out X, out Y, out Z) — the rotation
            // frame's 3 world-space axis vectors (Coords::Rotation(R).GetAxes); X is
            // forward. UEValue.GetAxes is the 1:1 Coords::Rotation port. X/Y/Z are
            // `out` params (Object.uc) → flow back via the native out-arg writeback.
            PairV(229, "GetAxes", (interp, frame, args) =>
            {
                var (X, Y, Z) = UEValue.GetAxes(UEInterpreter.AsRotator(args[0]));
                if (args.Length > 1) args[1] = X;
                if (args.Length > 2) args[2] = Y;
                if (args.Length > 3) args[3] = Z;
                return default;
            });
            // v030 area B — Core math natives no shipped script calls (bodies: X87 / UEValue, addresses there).
            // Original: Core.dll ?execComplementEqual_FloatFloat@UObject@@QAEXAAUFFrame@@QAX@Z [HP3 0x10124450]
            PairV(210, "ComplementEqual_FloatFloat", (interp, frame, args) =>
                UEVal.Of(X87.ComplementEqual(UEInterpreter.AsFloat(args[0]), UEInterpreter.AsFloat(args[1]))));
            PairV(248, "Smerp", (interp, frame, args) =>
                X87.Smerp(UEInterpreter.AsFloat(args[0]), UEInterpreter.AsFloat(args[1]), UEInterpreter.AsFloat(args[2])));
            PairV(230, "GetUnAxes", (interp, frame, args) =>
            {
                var (X, Y, Z) = UEValue.GetUnAxes(UEInterpreter.AsRotator(args[0]));
                if (args.Length > 1) args[1] = X;
                if (args.Length > 2) args[2] = Y;
                if (args.Length > 3) args[3] = Z;
                return default;
            });
            // Original: Core.dll ?execInvert@UObject@@QAEXAAUFFrame@@QAX@Z [HP3 0x10126060]
            PairV(227, "Invert", (interp, frame, args) =>
            {
                var (X, Y, Z) = X87.Invert(UEInterpreter.AsVector3(args[0]), UEInterpreter.AsVector3(args[1]),
                    UEInterpreter.AsVector3(args[2]));
                args[0] = X; args[1] = Y; args[2] = Z;
                return default;
            });
            PairV(0, "OrthoRotation", (interp, frame, args) =>
                X87.OrthoRotation(UEInterpreter.AsVector3(args[0]), UEInterpreter.AsVector3(args[1]),
                    UEInterpreter.AsVector3(args[2])));

            if (Hp3)
            {
                // HP3 Object.Quat (X, Y, Z, W floats) natives, bound by name.
                // Original: Core.dll ?execQuatProduct@UObject@@QAEXAAUFFrame@@QAX@Z [HP3 0x101271d0]
                PairV(0, "QuatProduct", (interp, frame, args) => UEVal.FromObject(QuatValue(X87.QuatProduct(QuatOf(args[0].ToObject()), QuatOf(args[1].ToObject())))));
                // (−X, −Y, −Z, W): fchs, fstp dword.
                // Original: Core.dll ?execQuatInvert@UObject@@QAEXAAUFFrame@@QAX@Z [HP3 0x10127260]
                PairV(0, "QuatInvert", (interp, frame, args) =>
                {
                    var q = QuatOf(args[0].ToObject());
                    return UEVal.FromObject(QuatValue((-q.X, -q.Y, -q.Z, q.W)));
                });
                // Original: Core.dll ?execQuatRotateVector@UObject@@QAEXAAUFFrame@@QAX@Z [HP3 0x101272f0]
                PairV(0, "QuatRotateVector", (interp, frame, args) =>
                    X87.QuatRotateVector(QuatOf(args[0].ToObject()), UEInterpreter.AsVector3(args[1])));
                // N = SafeNormal(Axis); s = dword(appSin(qword(Angle·0.5f))), c = dword(appCos(...)) (bare fsin / fcos
                // [HP3 0x10118b70 / 0x10118b90]); Q = (N.x·s, N.y·s, N.z·s, c).
                // Original: Core.dll ?execQuatFromAxisAndAngle@UObject@@QAEXAAUFFrame@@QAX@Z [HP3 0x10127580]
                PairV(0, "QuatFromAxisAndAngle", (interp, frame, args) =>
                {
                    Vector3 n = X87.SafeNormal(UEInterpreter.AsVector3(args[0]));
                    X87Ext half = X87Ext.From(X87Ext.Round64(X87Ext.From(UEInterpreter.AsFloat(args[1])) * X87Ext.From(0.5f)).ToDouble());
                    float s = UEX87Transcendental.Fsin(half).ToFloat(), c = UEX87Transcendental.Fcos(half).ToFloat();
                    return UEVal.FromObject(QuatValue((X87.Mul(n.x, s), X87.Mul(n.y, s), X87.Mul(n.z, s), c)));
                });
                // Original: Core.dll ?execQuatFindBetween@UObject@@QAEXAAUFFrame@@QAX@Z [HP3 0x10127390]
                PairV(0, "QuatFindBetween", (interp, frame, args) =>
                    UEVal.FromObject(QuatValue(X87.QuatFindBetween(UEInterpreter.AsVector3(args[0]), UEInterpreter.AsVector3(args[1])))));
                // FQuat(GMath.UnitCoords / R) (X87.QuatFromCoords).
                // Original: Core.dll ?execQuatFromRotator@UObject@@QAEXAAUFFrame@@QAX@Z [HP3 0x10127680]
                PairV(0, "QuatFromRotator", (interp, frame, args) =>
                {
                    var (x, y, z) = UEValue.GetAxes(UEInterpreter.AsRotator(args[0]));
                    return UEVal.FromObject(QuatValue(X87.QuatFromCoords(x, y, z)));
                });
                // FCoords(Q).OrthoRotation() (X87.CoordsFromQuat, X87.OrthoRotation).
                // Original: Core.dll ?execQuatToRotator@UObject@@QAEXAAUFFrame@@QAX@Z [HP3 0x10127720]
                PairV(0, "QuatToRotator", (interp, frame, args) =>
                {
                    var (x, y, z) = X87.CoordsFromQuat(QuatOf(args[0].ToObject()));
                    return X87.OrthoRotation(x, y, z);
                });
            }

            // ── Vector in-place (arg 0 OutParm) ───────────────────────────
            PairV(221, "MultiplyEqual_VectorFloat", (interp, frame, args) =>
            {
                var v = X87.Mul(UEInterpreter.AsVector3(args[0]), UEInterpreter.AsFloat(args[1]));
                return Both(args, v);
            });
            PairV(222, "DivideEqual_VectorFloat", (interp, frame, args) =>
            {
                var v = X87.DivVectorFloat(UEInterpreter.AsVector3(args[0]), UEInterpreter.AsFloat(args[1]));
                return Both(args, v);
            });
            // HP3: per component `fld B; fadd A` / `fld A; fsub B` / `fld B; fmul A`, fstp dword A (a NaN as the FPU picks).
            // Original: Core.dll ?execAddEqual_VectorVector@UObject@@QAEXAAUFFrame@@QAX@Z [HP3 0x10125df0]
            PairV(223, "AddEqual_VectorVector", (interp, frame, args) =>
            {
                var v = Hp3 ? X87.Add(UEInterpreter.AsVector3(args[1]), UEInterpreter.AsVector3(args[0]))
                    : UEInterpreter.AsVector3(args[0]) + UEInterpreter.AsVector3(args[1]);
                return Both(args, v);
            });
            // Original: Core.dll ?execSubtractEqual_VectorVector@UObject@@QAEXAAUFFrame@@QAX@Z [HP3 0x10125eb0]
            PairV(224, "SubtractEqual_VectorVector", (interp, frame, args) =>
            {
                var v = Hp3 ? X87.Sub(UEInterpreter.AsVector3(args[0]), UEInterpreter.AsVector3(args[1]))
                    : UEInterpreter.AsVector3(args[0]) - UEInterpreter.AsVector3(args[1]);
                return Both(args, v);
            });
            // execMultiplyEqual_VectorVector (Core.dll.c:38213 / 0x1013c340) — COMPONENT-WISE `A *= B`
            // (Hadamard, in-place). Tut1: Harry.uc:1555 `Acceleration *= vect(0,0,1)`
            // in state Hit.Begin zeroes the knockback X/Y accel, keeps Z (live on a
            // Peeves hit). Was native idx=297 unimplemented → Accel X/Y not cleared.
            // Original: Core.dll ?execMultiplyEqual_VectorVector@UObject@@QAEXAAUFFrame@@QAX@Z [HP3 0x10125c60]
            PairV(297, "MultiplyEqual_VectorVector", (interp, frame, args) =>
            {
                var v = Hp3 ? X87.Mul(UEInterpreter.AsVector3(args[1]), UEInterpreter.AsVector3(args[0]))
                    : Vector3.Scale(UEInterpreter.AsVector3(args[0]), UEInterpreter.AsVector3(args[1]));
                return Both(args, v);
            });

            // ── Rotator arithmetic (component-wise int math) ──────────────
            PairV(316, "Add_RotatorRotator", (interp, frame, args) =>
                RotAdd(UEInterpreter.AsRotator(args[0]), UEInterpreter.AsRotator(args[1]), 1));
            PairV(317, "Subtract_RotatorRotator", (interp, frame, args) =>
                RotAdd(UEInterpreter.AsRotator(args[0]), UEInterpreter.AsRotator(args[1]), -1));
            // execMultiply_RotatorFloat (Core.dll.c:29004 / 0x1013d020) /
            // execMultiply_FloatRotator (:23487)
            // / :289 Divide_RotatorFloat — scale each component.
            PairV(287, "Multiply_RotatorFloat", (interp, frame, args) =>
                RotScale(UEInterpreter.AsRotator(args[0]), UEInterpreter.AsFloat(args[1])));
            PairV(288, "Multiply_FloatRotator", (interp, frame, args) =>
                RotScale(UEInterpreter.AsRotator(args[1]), UEInterpreter.AsFloat(args[0])));
            // Shipped 0x1013d220 — multiplication by the float reciprocal with fistp to nearest
            // (see RotDiv); direct division with truncation (as in SurrealEngine's rotator.h) differs from
            // shipped. B==0 → ±inf/NaN → 0x80000000.
            PairV(289, "Divide_RotatorFloat", (interp, frame, args) =>
                RotDiv(UEInterpreter.AsRotator(args[0]), UEInterpreter.AsFloat(args[1])));
            // Shipped Core.dll compares rotator components as RAW 32-bit ints — disasm of
            // execEqualEqual_RotatorRotator (body 0x1013ce40, export thunk RVA 0x2ced):
            // three plain `cmpl` on Pitch/Yaw/Roll, no movzx/and-0xFFFF/cmpw anywhere;
            // execNotEqual (0x1013cf30) identical inverted. Same as UT-public FRotator.
            // SurrealEngine's rotator.h:88-89 uint16 casts (0 == 65536) are its own deviation —
            // native wins by source priority (the shipped engine says 0 != 65536).
            PairV(142, "EqualEqual_RotatorRotator", (interp, frame, args) =>
            {
                var a = UEInterpreter.AsRotator(args[0]); var b = UEInterpreter.AsRotator(args[1]);
                return a.Pitch == b.Pitch && a.Yaw == b.Yaw && a.Roll == b.Roll;
            });
            PairV(203, "NotEqual_RotatorRotator", (interp, frame, args) =>
            {
                var a = UEInterpreter.AsRotator(args[0]); var b = UEInterpreter.AsRotator(args[1]);
                return a.Pitch != b.Pitch || a.Yaw != b.Yaw || a.Roll != b.Roll;
            });
            // ── Rotator in-place (arg 0 OutParm) ──────────────────────────
            PairV(318, "AddEqual_RotatorRotator", (interp, frame, args) =>
            {
                var v = RotAdd(UEInterpreter.AsRotator(args[0]), UEInterpreter.AsRotator(args[1]), 1);
                return Both(args, v);
            });
            PairV(319, "SubtractEqual_RotatorRotator", (interp, frame, args) =>
            {
                var v = RotAdd(UEInterpreter.AsRotator(args[0]), UEInterpreter.AsRotator(args[1]), -1);
                return Both(args, v);
            });
            PairV(290, "MultiplyEqual_RotatorFloat", (interp, frame, args) =>
            {
                var v = RotScale(UEInterpreter.AsRotator(args[0]), UEInterpreter.AsFloat(args[1]));
                return Both(args, v);
            });
            PairV(291, "DivideEqual_RotatorFloat", (interp, frame, args) =>
            {
                var v = RotDiv(UEInterpreter.AsRotator(args[0]), UEInterpreter.AsFloat(args[1]));
                return Both(args, v);
            });
            // Shipped Core.dll.c:57626-57634 — yaw consumes the first appRand,
            // pitch the second, and roll the optional third. Each component is
            // `(rand()<<1) % 0xffff`, hence the exact even range [0,65534].
            PairV(320, "RotRand", (interp, frame, args) =>
            {
                bool bRoll = args.Length > 0 && !args[0].IsNull && UEInterpreter.ToBool(args[0]);
                int yaw = (NextRandomInt15() << 1) % 0xffff;
                int pitch = (NextRandomInt15() << 1) % 0xffff;
                int roll = bRoll ? (NextRandomInt15() << 1) % 0xffff : 0;
                return new UERotator(pitch, yaw, roll);
            });
        }

        // Object and name operators — bodies of UObject::exec* in Core.dll: object identity / name equality /
        // class hierarchy queries / state-membership tests. No state-mutating
        // natives here (GotoState/Enable/Disable/Spawn/Destroy land with the
        // state-machine commit alongside their bridge requirements).
        // Pure VM type/state intrinsics (reference equality, IsA, state name) —
        // safe for the headless core. SaveConfig is Core-owned
        // (RegisterLocalizationOps); DynamicLoadObject stays per frontend.
        protected void RegisterTypeOpsPure()
        {
            // execEqualEqual_ObjectObject (Core.dll.c:36331 / 0x101407a0) — `A == B` (reference)
            PairV(114, "EqualEqual_ObjectObject", (interp, frame, args) =>
                UEVal.Of(ObjectRefEquals(args[0], args[1])));
            // execNotEqual_ObjectObject (Core.dll.c:36516 / 0x10140870) — `A != B`
            PairV(119, "NotEqual_ObjectObject", (interp, frame, args) =>
                UEVal.Of(!ObjectRefEquals(args[0], args[1])));

            // execEqualEqual_NameName (Core.dll.c:9281 / 0x10140600) — `A == B`. UEName wraps
            // UELib's UName; compare by Value (case-insensitive per UE1).
            PairV(254, "EqualEqual_NameName", (interp, frame, args) =>
                UEVal.Of(NameEquals(args[0], args[1])));
            // execNotEqual_NameName (Core.dll.c:26831 / 0x101406d0) — `A != B`
            PairV(255, "NotEqual_NameName", (interp, frame, args) =>
                UEVal.Of(!NameEquals(args[0], args[1])));

            // execIsA (Core.dll.c:44651) — `Self->IsA(ClassName)`. Delegates to the
            // shared name-based walk (which stitches cross-package import
            // stubs via CanonicalSuper).
            PairV(303, "IsA", (interp, frame, args) =>
            {
                string nm = NameOf(args[0]);
                if (string.IsNullOrEmpty(nm)) return false;
                var self = frame.Context ?? frame.Object;
                return UEInterpreter.ClassIsA(self?.Class, nm);
            });

            // AActor::execIsOSVer2kOrXP (Engine.dll.c:16482) — a wrapper with no
            // logic of its own: it calls IsOSVer2kOrXP (Core.dll.c:14279) and
            // returns the bool. The body is ONE predicate over the HOST OS version:
            //     GetVersionEx(&vi);
            //     return vi.dwPlatformId == 2 && vi.dwMajorVersion > 4;
            // where 2 = VER_PLATFORM_WIN32_NT, i.e. "NT family, version
            // 5.0 and up" — Windows 2000/XP VERSUS Windows 9x/ME and NT4.
            //
            // The only caller is FEOptionsPage.IsSupportedResolution
            // (:340): when true the resolution list loses 512x384. The answer is
            // visible to the player, so the native must be registered.
            //
            // WHAT IS ASSUMED AND WHAT IS FROM SOURCE. The predicate is ported
            // verbatim and evaluated against the LIVE OS, as in shipped. On a non-Windows
            // host dwPlatformId has no equivalent: there the answer true is a DECLARED
            // assumption. Reason: this predicate gives false EXACTLY on
            // Win9x/ME/NT4, and no such system runs this port; on every host where the
            // port runs at all (including Windows 10/11 — platformId=2, major=10)
            // shipped would return true.
            PairV(327, "IsOSVer2kOrXP", (interp, frame, args) =>
                IsOSVer2kOrXPFor(Environment.OSVersion.Platform,
                                 Environment.OSVersion.Version.Major));

            // Original: Engine.dll ?execIsSoftwareRendering@AActor@@QAEXAAUFFrame@@QAX@Z [HP2 0x10422a50] (HP1: none,
            // index 329 unregistered). P_FINISH, then GConfig->GetString(TEXT("Engine.Engine"), TEXT("GameRenderDevice"),
            // Device) (FConfigCache vtable +0xc, Filename NULL: the system ini) and appStricmp(*Device,
            // TEXT("SoftDrv.SoftwareRenderDevice")) == 0 into the result's low byte (0x10422ae6 sete cl; mov [edx], cl;
            // every UBOOL result buffer of the VM is zeroed first). A missing key leaves Device empty: false.
            if (UEGameProfile.Current.Game == UEEdition.Game.HP2)
                PairV(329, "IsSoftwareRendering", (interp, frame, args) =>
                    AsciiStricmpEquals(UEConfig.Global.TryGetIni(UEConfig.ScopeSystem, "Engine.Engine", "GameRenderDevice",
                        out string device) ? device : "", "SoftDrv.SoftwareRenderDevice"));

            // execClassIsChildOf (Core 0x10141b50..0x10141bc6): NULL -> false, then
            // a walk of the test class's SuperField comparing POINTERS
            // (0x10141bb4 cmp). Import stubs resolve to the real class of
            // THE SAME package (the linker binds them before the call); matching by
            // name would confuse same-named classes of different packages (HPModels/HProps).
            PairV(258, "ClassIsChildOf", (interp, frame, args) =>
            {
                return UEClassRegistry.Shared.IsChildOfClass(AsClass(args[0]), AsClass(args[1]));
            });

            // execIsInState (Core.dll 0x10142cd0..0x10142d3c): the frame's state
            // node (StateFrame+0x1c) and on up SuperField (+0x28) until the name
            // matches. The node of an object without a state is its CLASS (GotoState sets
            // Class when not found/None), so the chain walks class
            // names; a state node walks ancestor states (`extends` and
            // same-named states of parent classes).
            PairV(281, "IsInState", (interp, frame, args) =>
            {
                var self = frame.Context ?? frame.Object;
                string target = NameOf(args[0]);
                if (self?.Class is null || string.IsNullOrEmpty(target)) return false;
                foreach (string n in StateNodeChain(interp, self))
                    if (string.Equals(n, target, StringComparison.OrdinalIgnoreCase)) return true;
                return false;
            });

            // execGetStateName (Core.dll 0x10142da0..0x10142de3): name of the frame's
            // state node; for an object without a state the node is the class, so
            // the answer is the CLASS NAME (not 'None').
            PairV(284, "GetStateName", (interp, frame, args) =>
            {
                var self = frame.Context ?? frame.Object;
                if (self?.Class is null) return UEVal.FromObject(new UEName("None"));
                string s = self.CurrentStateName;
                return UEVal.FromObject(new UEName(string.IsNullOrEmpty(s) ? self.Class.Name.ToString() : s));
            });

        }

        // State machine natives — bodies of UObject::exec* in Core.dll (execGotoState
        // Core.dll.c:33347, execDisable :31010, execEnable :54226). These
        // operate on the *current Context* object (the implicit Self for the
        // call): in shipped this is `this`, the object the native runs on.
        // Pure VM state intrinsics (GotoState/Enable/Disable) — safe for the
        // headless core.
        // Shipped UObject::execLocalize (Core.dll.c:10463 → worker :11150) —
        // reads the original .int files through the Core UELocalization port
        // (semantics + literals documented there). ONE body for BOTH
        // frontends: they register this same group.
        //
        // Also here — the other config/localisation natives whose body is entirely
        // Core-side:
        //   GetLanguage (UObject::execGetLanguage, Core.dll.c:49839) — a copy of
        //     GLanguage (UELocalization.Language), which appInit takes from
        //     `[Engine.Engine] Language`, not a literal;
        //   SaveConfig (536, UObject::execSaveConfig, Core.dll.c:5999) —
        //     SaveConfig(this, CPF_Config, NULL) over the process GConfig;
        //   SaveGameSaveInfo/LoadGameSaveInfo (325/326, Engine.dll.c:138213 /
        //     121710) — the file format is Core-side; the frontend only supplies the DIRECTORY
        //     (GSys->SavePath — the platform boundary).
        protected void RegisterLocalizationOps(Func<string> saveDir)
        {
            Pair(0, "Localize", (interp, frame, args) =>
                UELocalization.Localize(
                    Str(args.Length > 0 ? args[0] : null),
                    Str(args.Length > 1 ? args[1] : null),
                    Str(args.Length > 2 ? args[2] : null)));
            Pair(0, "GetLanguage", (interp, frame, args) => UELocalization.Language);
            // UObject::execStaticSaveConfig (export 0x1a78): SaveConfig(Class->GetDefaultObject(), CPF_Config 0x4000) — the class
            // defaults (the port's default.X bag) are written. The default object has Index -1, so a PerObjectConfig class
            // still writes its class section of Class->ConfigName (UEObjectConfig.SaveConfig isInstance).
            Pair(0, "StaticSaveConfig", (interp, frame, args) =>
            {
                UClass cls = (frame.Context ?? frame.Object)?.Class ?? throw new InvalidOperationException("StaticSaveConfig without a class");
                UEObjectConfig.SaveConfig(UEConfig.Global, interp.ClassDefaultsBag(cls), interp, isInstance: false);
                return null;
            });
            Pair(536, "SaveConfig", (interp, frame, args) =>
            {
                UEObjectConfig.SaveConfig(UEConfig.Global, frame.Context ?? frame.Object, interp);
                return null;
            });
            Pair(325, "SaveGameSaveInfo", (interp, frame, args) =>
                UELevelRuntime.WriteGameSaveInfo(
                    UELevelRuntime.GameSaveInfoPath(saveDir(), Str(args.Length > 0 ? args[0] : null)),
                    args.Length > 1 ? args[1] as UEObject : null));
            Pair(326, "LoadGameSaveInfo", (interp, frame, args) =>
                UELevelRuntime.LoadGameSaveInfo(saveDir(), Str(args.Length > 0 ? args[0] : null),
                    args.Length > 1 ? args[1] as UEObject : null));
            // Slot thumbnails: AActor::execCreateTextureFromBMP (Engine.dll
            // 0x10413630) -> StaticImportObject -> UEngineTextureFactory. The body is
            // Core (UETextureImport), pixels go to the UERuntimeTextures registry. The file
            // name is relative to shipped's working directory — the install's System,
            // the same one appInit loaded GConfig from.
            Pair(321, "CreateTextureFromBMP", (interp, frame, args) =>
                UETextureImport.CreateTextureFromBMP(interp,
                    Str(args.Length > 0 ? args[0] : null), Str(args.Length > 1 ? args[1] : null),
                    UEConfig.Global?.InstallSystemDir
                        ?? throw new InvalidOperationException(
                            "CreateTextureFromBMP: process GConfig not initialized (appInit) — the System working directory is unknown"),
                    HP1.Core.UETrace.Info));
        }

        // ── GetEntryLevel — THE ENTRY LEVEL, NOT THE CURRENT ONE ──────────
        //
        // Shipped APlayerPawn::execGetEntryLevel (Engine.dll.c:122381) reads the
        // CHAIN `XLevel->Engine->EntryLevel->Actors(0)` (UGameEngine+0x74) and
        // asserts that Actors(0) is an ALevelInfo. That is the LevelInfo of the SEPARATE,
        // permanently alive Entry level — loaded by UGameEngine::Init
        // (Engine.dll.c:38221: FURL(L"Entry")), not `[URL] LocalMap`.
        // It has its own TimeSeconds (window timeouts use it,
        // HPMessageBox.uc:77,81).
        //
        // The Entry world is loaded in Core (UELevelRuntime.Entry.cs); the frontend only
        // supplies a reference to the session's main runtime. No Entry is a shipped
        // assert, and it stays loud here.
        //
        // The native is declared WITHOUT an index (measured: FunctionFlags.Native, NativeToken
        // 0), so it is dispatched by name — one registration for both
        // frontends, as with Localize.
        protected void RegisterEntryLevelOps(Func<UELevelRuntime> sessionRuntime)
        {
            Pair(0, "GetEntryLevel", (interp, frame, args) =>
            {
                UELevelRuntime entry = sessionRuntime?.Invoke()?.EntryWorld
                    ?? throw new InvalidOperationException(
                        "GetEntryLevel: ((UGameEngine*)XLevel->Engine)->EntryLevel == NULL "
                        + "(Engine.dll.c:122408) — the Entry world is not up in this session");
                UEObject a0 = entry.Actors.Count > 0 ? entry.Actors[0] : null;
                if (a0 is null || !UEInterpreter.ClassIsA(a0.Class, "LevelInfo"))
                    throw new InvalidOperationException(
                        "GetEntryLevel: Actors(0)->IsA(ALevelInfo) (UnLevel.h:0xf8) violated for the Entry world");
                return a0;
            });
        }

        // Timer, Sleep and the level pawn list — Core-owned (one body for all frontends).
        // shipped APawn::execRemovePawn (Engine.dll.c:40035, disasm 0x103d6d40..
        // 0x103d6e30) writes only PawnList/the chain link; the removed pawn's nextPawn is kept.
        // Engine natives whose body runs on its arguments and its own object's fields alone (no level, collision,
        // renderer or audio device): registered by the game's native table and by the judges' world-less table
        // (tools/hp3/engine_native_judge.py).
        protected void RegisterEngineSelfContainedOps()
        {
            // Color operators (Engine.Actor 549-552). Add 0x10413410 / Sub 0x104134b0: R,G,B bytewise with 8-bit wrap,
            // A kept from the FIRST operand. Color*Float 0x10413230 / Float*Color 0x10413320: per R,G,B channel
            // `fild dword(byte); fmul dword f; call _ftol 0x10459c18`, low byte stored; A kept from the color.
            // Original: Engine.dll ?execAdd_ColorColor@AActor@@QAEXAAUFFrame@@QAX@Z [HP3 0x104d99a0]
            // Original: Engine.dll ?execSubtract_ColorColor@AActor@@QAEXAAUFFrame@@QAX@Z [HP3 0x104d9a70]
            // Original: Engine.dll ?execMultiply_ColorFloat@AActor@@QAEXAAUFFrame@@QAX@Z [HP3 0x104d9780]
            // Original: Engine.dll ?execMultiply_FloatColor@AActor@@QAEXAAUFFrame@@QAX@Z [HP3 0x104d9890]
            // HP3: the same bodies (bytes 0..2 of the FColor dword wrap / `fild byte; fmul float; _ftol2 0x105f8858`,
            // byte 3 kept from the colour operand); the float-to-int helper is MSVC 7's _ftol2 (fistp qword + adjust).
            Pair(551, "Add_ColorColor", (interp, frame, args) => UEGameEngineNatives.ColorOp(args[0], args[1], (a, b) => a + b));
            Pair(549, "Subtract_ColorColor", (interp, frame, args) => UEGameEngineNatives.ColorOp(args[0], args[1], (a, b) => a - b));
            Pair(552, "Multiply_ColorFloat", (interp, frame, args) => UEGameEngineNatives.ColorScale(args[0], UEInterpreter.AsFloat(args[1])));
            Pair(550, "Multiply_FloatColor", (interp, frame, args) => UEGameEngineNatives.ColorScale(args[1], UEInterpreter.AsFloat(args[0])));
            if (!Hp3) return;
            // Original: Engine.dll ?execIsDemoBuild@ALevelInfo@@QAEXAAUFFrame@@QAX@Z [HP3 0x104cf570]
            // P_FINISH; *(UBOOL*)Result = 0.
            Pair(0, "IsDemoBuild", (interp, frame, args) => false);
            // Original: Engine.dll ?execSetDetailFlags@AActor@@QAEXAAUFFrame@@QAX@Z [HP3 0x104d2990]
            // Two UBOOL arguments A, B; the actor's flag dword at +0x70 = (old & ~0x900) | (A & 1) << 8 | (B & 1) << 11:
            // by the shipped Engine.u layout bit 0x100 is bStatic and bit 0x800 is bNoDelete [0x104d2a03..0x104d2a24].
            Pair(2005, "SetDetailFlags", (interp, frame, args) =>
            {
                UEObject self = frame.Context ?? frame.Object;
                if (self is null) return null;
                self.Props.Put("bStatic", args.Length > 0 && UEInterpreter.ToBool(args[0]));
                self.Props.Put("bNoDelete", args.Length > 1 && UEInterpreter.ToBool(args[1]));
                return null;
            });
        }

        // The list walk of execRemovePawn (see RemovePawn above); public for tools/hp3/pawnlist_judge.py (--hp3-pawncase).
        public static void RemovePawnFrom(UEObject level, UEObject self)
        {
            if (ReferenceEquals(level.GetProp("PawnList") as UEObject, self))
            {
                level.Props.Put("PawnList", self.GetProp("nextPawn"));
                return;
            }
            for (UEObject p = level.GetProp("PawnList") as UEObject; p is not null; p = p.GetProp("nextPawn") as UEObject)
                if (ReferenceEquals(p.GetProp("nextPawn") as UEObject, self))
                {
                    p.Props.Put("nextPawn", self.GetProp("nextPawn"));
                    return;
                }
        }

        protected void RegisterActorTimerAndPawnListOps()
        {
            // Sleep (256, latent): the counter is TickStateFrame (LatentRunState.Sleep).
            PairV(256, "Sleep", (interp, frame, args) =>
            {
                frame.LatentState = LatentRunState.Sleep;
                frame.SleepTimeLeft = UEInterpreter.AsFloat(args.Length > 0 ? args[0] : default(UEVal));
                return default;
            });
            // Original: Engine.dll ?execSetTimer@AActor@@QAEXAAUFFrame@@QAX@Z [HP3 0x104d1770]
            // HP3: the same body at other offsets — TimerRate (+0xb4) = the argument, TimerCounter (+0xd8) = 0,
            // bTimerLoop (+0x70 bit 0x8000) = bLoop & 1.
            // SetTimer (280): AActor::execSetTimer (disasm 0x1040cc70..0x1040ccee) —
            // TimerCounter (+0x48) = 0, TimerRate (+0x44) = the argument AS-IS (no
            // clamp: rate <= 0 does not arm the timer because the tick checks
            // 0 < TimerRate), bTimerLoop bit 0x4000 = bLoop & 1.
            Pair(280, "SetTimer", (interp, frame, args) =>
            {
                UEObject self = frame.Context ?? frame.Object;
                if (self is null) return null;
                float rate = UEInterpreter.AsFloat(args.Length > 0 ? args[0] : null);
                self.TimerRate = rate;
                self.TimerCounter = 0f;
                self.TimerLoop = args.Length > 1 && UEInterpreter.ToBool(args[1]);
                return null;
            });
            // AddPawn (529): execAddPawn (Engine.dll.c:46972) — nextPawn =
            // LevelInfo.PawnList; LevelInfo.PawnList = Self.
            // HP3: by name (index 529 is Controller.AddController there); the same body, APawn::execAddPawn
            // [HP3 Engine 0x10474a30]: nextPawn (+0x618) = Actors(0).PawnList (+0x604); PawnList = Self.
            Pair(UEGameProfile.Current.Game == UEEdition.Game.HP3 ? 0 : 529, "AddPawn", (interp, frame, args) =>
            {
                UEObject pawn = frame.Context ?? frame.Object;
                if (pawn is null) return null;
                UEObject level = interp.GetLevelInfo();
                pawn.Props.Put("nextPawn", level.GetProp("PawnList"));
                level.Props.Put("PawnList", pawn);
                return null;
            });
            // RemovePawn (530): execRemovePawn (Engine.dll.c:40035) — unlink Self
            // from the nextPawn chain; Self's own nextPawn is not touched.
            // HP3: by name (index 530 is Controller.RemoveController there); the same body:
            // Original: Engine.dll ?execRemovePawn@APawn@@QAEXAAUFFrame@@QAX@Z [HP3 0x10474b40] (thunk 0x103060be): XLevel (+0xa0)
            // Actors(0).PawnList (+0x604) == Self -> PawnList = Self.nextPawn (+0x618); else the first p with p.nextPawn == Self gets
            // Self.nextPawn; not found -> nothing.
            Pair(UEGameProfile.Current.Game == UEEdition.Game.HP3 ? 0 : 530, "RemovePawn", (interp, frame, args) =>
            {
                UEObject self = frame.Context ?? frame.Object;
                if (self is not null) RemovePawnFrom(interp.GetLevelInfo(), self);
                return null;
            });
        }

        protected void RegisterStateOpsPure()
        {
            // execGotoState (Core.dll 0x10141cd0; UT UnScript.cpp form): the state name
            // defaults to the current one; UObject::GotoState is called
            // ONLY for a different name (otherwise no End/BeginState and no mask
            // recompute — Disable() survives GotoState into the same state); on
            // success — GotoLabel(L == None ? Begin : L).
            Pair(113, "GotoState", (interp, frame, args) =>
            {
                var self = frame.Context ?? frame.Object;
                string current = self?.CurrentStateName;
                string state = NameOf(args.Length > 0 ? args[0] : null);
                string label = NameOf(args.Length > 1 ? args[1] : null);
                if (string.IsNullOrEmpty(state) || string.Equals(state, "None", StringComparison.OrdinalIgnoreCase))
                    state = args.Length > 0 && args[0] is not null ? null : current;
                var result = UEInterpreter.GotoStateResult.Success;
                if (!string.Equals(state ?? "", current ?? "", StringComparison.OrdinalIgnoreCase))
                    result = interp.GotoStateCore(self, state, label);
                if (result == UEInterpreter.GotoStateResult.Success)
                    interp.GotoLabel(self, label);
                return null;
            });

            // Pawn.StopWaiting — BREAKS A LATENT SLEEP.
            //
            // Shipped APawn::execStopWaiting (Engine.dll.c:50959):
            //     if (StateFrame->LatentAction == 0x180) LatentFloat = -1.0f;
            // Code 0x180 (384) is the latent action `Sleep`: set by
            // AActor::execSleep (Engine.dll.c:124854), which also puts the seconds into
            // LatentFloat (+0xcc, verified against the shipped class layout). So the native
            // means "if the pawn is asleep now, finish sleeping immediately"; for
            // any other latent (FinishAnim, MoveTo, TurnTo…) it does
            // nothing.
            //
            // Mapping to the port model: UEFrame.SleepTimeLeft is the actor's
            // LatentFloat, the poll (UELevelRuntime.StateFrame) is
            // execPollSleep with a 0.5·dt threshold, so breaking writes the same -1.0.
            //
            // ONE body for both frontends: in Tut2 (BroomHarry) this native is live.
            Pair(0, "StopWaiting", (interp, frame, args) =>
            {
                var self = frame.Context ?? frame.Object;
                UEFrame sf = self?.StateFrame;
                if (sf is not null && sf.LatentState == LatentRunState.Sleep)
                    sf.SleepTimeLeft = -1f;
                return null;
            });

            // Enable/Disable change ONE BIT of the state frame's probe mask —
            // exactly like shipped execEnable/execDisable (Core.dll.c). For a name
            // OUTSIDE the probe range both natives do NOTHING: the check against
            // 0xc4/0x105 precedes any mask work.
            //
            // The mask is the only store (D-20); a separate per-name disable table is
            // not allowed (two stores could disagree).

            // execEnable: the bit is restored ONLY if the class or state actually
            // defines it and it is not in ignores — the mask is recomputed with the
            // same formula as in GotoState.
            Pair(117, "Enable", (interp, frame, args) =>
            {
                var self = frame.Context ?? frame.Object;
                string probe = NameOf(args.Length > 0 ? args[0] : null);
                if (self?.StateFrame is UEFrame sf && UEProbe.TryBit(probe, out int onBit))
                    sf.ProbeMask |= (1UL << onBit)
                        & UEProbe.MaskFor(self.Class, interp.StateNodeOf(self));   // StateNode (+0x1c), not the code node
                return null;
            });

            // execDisable: the bit is simply cleared.
            Pair(118, "Disable", (interp, frame, args) =>
            {
                var self = frame.Context ?? frame.Object;
                string probe = NameOf(args.Length > 0 ? args[0] : null);
                if (self?.StateFrame is UEFrame sf && UEProbe.TryBit(probe, out int offBit))
                    sf.ProbeMask &= ~(1UL << offBit);
                return null;
            });

        }

        // DynamicLoadObject RESOLUTION — ONE BODY FOR BOTH FRONTENDS.
        //
        // Shipped execDynamicLoadObject (Core.dll.c:63931) is
        // StaticLoadObject (Core.dll.c:48076): the path is parsed by ResolveName
        // (groups are CREATED, Create=1), and the object itself comes from ULinkerLoad::Create
        // -> FindExportIndex(class name, class package, NAME, OuterIndex=-1):
        // the path's group is NOT COMPARED (disasm 0x1014a1cb..0x1014a1d8). Only
        // if the linker finds nothing — StaticFindObject by exact outer. Measured on the
        // live original 1.53: BroomHoopStage4.PreBeginPlay asks for
        // "HP_BroomTraining.TrainingHoop.BTStage4" (there is no TrainingHoop group),
        // shipped returns HP_BroomTraining.HoopTextures.BTStage4.
        //
        // Three outcomes; the third is an admitted boundary, not an invention:
        //   1. found and IsA          → typed reference;
        //   2. package KNOWN to the registry, no object → None (as shipped);
        //   3. package found NEITHER by the registry NOR on disk → marker reference and
        //      ONE loud log (a resource package on disk without the object — None
        //      and shipped's "Failed to load" line, as outcome 2). The script registry loads only .u, but the campaign
        //      also asks for resource packages (Lev_Tut2: FireTexture from
        //      HP_BroomTraining.utx). Silently returning None here would
        //      erase a resource the original loads, and silently
        //      returning a marker would lie that the check passed.
        public static object ResolveDynamicLoad(string path, string requestedClass,
            Action<string> warnOnce)
        {
            if (string.IsNullOrEmpty(path)) return null;
            int dot = path.LastIndexOf('.');
            string leaf = dot >= 0 ? path.Substring(dot + 1) : path;
            UELib.Core.UObject found = UEClassRegistry.Shared?.FindExport(path);
            if (found is not null)
            {
                // UELib does not fill Class for a CLASS export (its class is
                // Core.Class itself), so a naive check rejects every class as "of the wrong
                // class": DynamicLoadObject(..., Class'Core.Class') would always give None.
                string foundClass = found is UELib.Core.UClass ? "Class" : found.Class?.Name?.ToString();
                bool isA = foundClass is not null && (requestedClass is null
                    || string.Equals(foundClass, requestedClass, StringComparison.OrdinalIgnoreCase)
                    || UEInterpreter.ClassIsA(UEClassRegistry.Shared.Find(foundClass), requestedClass));
                if (!isA) return null;
                // A CLASS object is returned ITSELF (StaticLoadObject returns a UClass*):
                // `new (none) Class<UWindowRootWindow>(DynamicLoadObject(RootWindow,
                // Class'Core.Class'))` (WindowConsole.CreateRootWindow) metacasts it
                // and instantiates it.
                if (found is UELib.Core.UClass foundType) return foundType;
                // StaticLoadObject returns the object itself, so its path is the export's own names, not the request's
                // spelling (names compare case-insensitively): HP2 00020FlyingFordIntro asks for
                // HPSounds.Adv1willow.Anglia_stalled_loop and FordFlying0.AmbientSound is HPSounds.Adv1Willow.Anglia_stalled_loop
                // in the original (tools/hp2/progress_judge.py flyingford000, Tick1218).
                if (dot < 0) return new UEResourceRef(foundClass, leaf, path);
                // UELib's GetPath is the Outer chain; for an export of a resource package that chain already starts at
                // the package (HPSounds.Adv1Willow.Anglia_stalled_loop), for a script package's export it does not.
                string pkgName = path.Substring(0, path.IndexOf('.')), own = found.GetPath();
                return new UEResourceRef(foundClass, found.Name.ToString(),
                    own.StartsWith(pkgName + ".", StringComparison.OrdinalIgnoreCase) ? own : pkgName + "." + own);
            }
            string pkg = dot >= 0 ? path.Substring(0, path.IndexOf('.')) : path;
            if (UEClassRegistry.Shared is not null && UEClassRegistry.Shared.KnowsPackage(pkg))
            {
                // FindExportIndex(..., -1): name + EXACT class, any group.
                var hits = requestedClass is null ? new System.Collections.Generic.List<UELib.Core.UObject>()
                    : UEClassRegistry.Shared.FindExportsByNameAndClass(pkg, leaf, requestedClass);
                // Several matches: FindExportIndex returns the first in the hash
                // chain, and the chain is built by inserting at the head in ascending
                // index order (Core.dll.c:29644-29688; walk 17718-17755) — i.e. the
                // export with the LARGEST index. The list is in table order.
                if (hits.Count > 0)
                {
                    var hit = hits[hits.Count - 1];
                    string hitPath = pkg + "." + hit.GetPath();
                    return new UEResourceRef(requestedClass, leaf, hitPath);
                }
                return null;                       // package exists, object does not — None
            }
            // A resource package outside the script registry — the same linker rule over its
            // export table from disk.
            var resHits = requestedClass is null ? new System.Collections.Generic.List<string>()
                : UEClassRegistry.Shared?.FindResourceExportPaths(pkg, leaf, requestedClass)
                  ?? new System.Collections.Generic.List<string>();
            if (resHits.Count > 0) return new UEResourceRef(requestedClass, leaf, resHits[resHits.Count - 1]);
            // The package is on disk but its table lacks the object: shipped
            // StaticLoadObject (Core.dll.c:48076) finds the export neither by the linker
            // nor by StaticFindObject and throws ObjectNotFound (appThrowf, :48140);
            // the caller gets None, the log gets a line with the OUTERMOST
            // package path (loop to outermost, :48119). Live original 1.53, story
            // book: "Failed to load 'Texture StoryBookTest.CommonRoom001'" —
            // FEStoryBookPage asks for textures absent from StoryBookTest.utx.
            if (requestedClass is not null && UEClassRegistry.Shared is not null
                && UEClassRegistry.Shared.HasResourcePackage(pkg))
            {
                string shown = $"{requestedClass} {pkg}.{leaf}";
                UETrace.Info($"Failed to load '{shown}': Failed to find object '{shown}'");
                return null;
            }
            // The package is neither in the registry nor on disk (the port's search covers all Paths directories:
            // System, Maps, Textures, Sounds, Music): shipped StaticLoadObject -> LoadPackage does not find the file
            // -> None. (A marker reference would be true under `!= None`.)
            warnOnce?.Invoke(pkg);
            return null;
        }

        protected static bool NameEquals(in UEVal a, in UEVal b)
            => a.T <= UEValTag.Ref && b.T <= UEValTag.Ref ? NameEquals(a.O, b.O) : NameEquals(a.ToObject(), b.ToObject());
        protected static string NameOf(in UEVal v) => v.T == UEValTag.Ref && v.O is UEName n ? n.Value : v.TextOrNull();
        protected static UClass AsClass(in UEVal v) => v.T <= UEValTag.Ref ? AsClass(v.O) : AsClass(v.ToObject());
        protected static bool ObjectRefEquals(in UEVal a, in UEVal b)
            => a.T <= UEValTag.Ref && b.T <= UEValTag.Ref ? ObjectRefEquals(a.O, b.O) : ObjectRefEquals(a.ToObject(), b.ToObject());
        protected static bool NameEquals(object a, object b)
        {
            // UE1 names: the empty/unset name IS 'None' (name table index 0) — there
            // is no distinct empty name. So normalise null/"" → "None" before compare.
            // Without this, a Dispatcher OutEvent fed as "" passes its `!= 'None'`
            // guard and AllActors("") (no tag filter) Triggers EVERY actor — which
            // made migrated knights wobble perpetually.
            string sa = NameOf(a); if (string.IsNullOrEmpty(sa)) sa = "None";
            string sb = NameOf(b); if (string.IsNullOrEmpty(sb)) sb = "None";
            return string.Equals(sa, sb, StringComparison.OrdinalIgnoreCase);
        }

        protected static string NameOf(object v)
        {
            if (v == null) return null;
            if (v is UEName n) return n.Value;
            return v.ToString();
        }

        protected static UClass AsClass(object v)
        {
            if (v is UClass c) return c;
            string nm = NameOf(v);
            return string.IsNullOrEmpty(nm) ? null : UEClassRegistry.Shared.Find(nm);
        }

        // `A == B` for object refs. In UE1 a cross-package class literal
        // (Class'HPBase.spellFlip' compiled into Tut1.u) RESOLVES at package
        // load to the same UClass object the spawned actor's .Class points at —
        // our loader keeps the import stub and the canonical export as separate
        // instances, so plain ReferenceEquals breaks every
        // `X.Class == Class'Pkg.Y'` comparison across packages (found via
        // tut1Peeves.TakeSpellEffect never matching spellFlip). Class names are
        // globally unique in UE1, so name equality IS class identity.
        protected static bool ObjectRefEquals(object a, object b)
        {
            if (ReferenceEquals(a, b)) return true;
            if (a is UClass ca && b is UClass cb)
                return string.Equals(ca.Name?.ToString(), cb.Name?.ToString(),
                                     StringComparison.OrdinalIgnoreCase);
            // Resource: one UE1 object = one full path (Outer chain + FName,
            // case-insensitive), while port references are distinct instances (the default and
            // the literal `Mesh == SkeletalMesh'HPModels.skdevilronMesh'`,
            // Hog2.SausageRollKidOnAStick). A texture embedded in the map has no path
            // ("export:Leaf", UEBspCollision) — only IdentityKey decides it.
            if (a is UEResourceRef ra && b is UEResourceRef rb)
                return ra.IdentityKey is not null && rb.IdentityKey is not null
                    ? ra.IdentityKey == rb.IdentityKey
                    : ra.ObjectPath is not null && !ra.ObjectPath.StartsWith("export:", StringComparison.Ordinal)
                      && string.Equals(ra.ObjectPath, rb.ObjectPath, StringComparison.OrdinalIgnoreCase);
            return false;
        }

        // The IsOSVer2kOrXP predicate (Core.dll.c:14279), split out so that a
        // fixture can drive it with a TABLE of inputs rather than the single value of
        // the host machine: `platformId == 2 && major > 4`.
        //
        // The Win32-to-PlatformID constant mapping is exact: VER_PLATFORM_WIN32_NT
        // (2) = Win32NT, VER_PLATFORM_WIN32_WINDOWS (1) = Win32Windows,
        // VER_PLATFORM_WIN32s (0) = Win32S. On all three the answer follows the
        // shipped predicate exactly. The `default` branch is the only place where
        // shipped has no equivalent (a non-Windows host), and it holds the
        // DECLARED assumption discussed at Pair(327).
        public static bool IsOSVer2kOrXPFor(PlatformID platform, int major)
        {
            switch (platform)
            {
                case PlatformID.Win32NT: return major > 4;
                case PlatformID.Win32Windows:
                case PlatformID.Win32S:
                case PlatformID.WinCE: return false;
                default: return true;
            }
        }

        // A native whose body is a bool expression binds here (C# prefers the delegate with the lambda's exact return
        // type) and returns the shared boxes (UEInterpreter.Box) instead of a new box per call.
        protected void Pair(int idx, string name, Func<UEInterpreter, UEFrame, object[], bool> handler)
            => Pair(idx, name, (interp, frame, args) => UEInterpreter.Box(handler(interp, frame, args)));

        // HP3 (stage 1): the Core natives whose HP3 Core.dll body the port matches — the HP3 profile's Natives (the
        // loader stage's profile passes this set). Each AGREEs in tools/hp3/core_native_judge.py (the state natives
        // GotoState / Enable / Disable / IsInState / GetStateName: tools/hp3/state_judge.py); Sin/Cos/Tan/Loge are
        // HP1's bare fsin/fcos/fptan/fyl2x, judged by the Deck x87 table. Every other native (Engine's, Core's
        // pow (msvcr70 _CIpow: x87 or SSE2 body by the CPU), the object/state/config ones) stops loudly by name.
        public static readonly IReadOnlySet<string> HP3Matched = new HashSet<string>
        {
                "Abs", "Acos", "Add_ColorColor", "AddAdd_Byte", "AddAdd_Int", "AddAdd_PreByte", "AddAdd_PreInt", "AddEqual_ByteByte",
                "AddEqual_FloatFloat", "AddEqual_IntInt", "AddEqual_RotatorRotator", "AddEqual_VectorVector",
                "Add_FloatFloat", "Add_IntInt", "Add_RotatorRotator", "Add_VectorVector", "And_IntInt", "Asc",
                "Asin", "At_StrStr", "Atan", "Caps", "Chr", "Clamp", "ClockwiseFrom_IntInt", "ComplementEqual_FloatFloat",
                "ComplementEqual_StrStr", "Complement_PreInt", "Concat_StrStr", "Cos", "Cross_VectorVector", "Disable",
                "DivideEqual_ByteByte", "DivideEqual_FloatFloat", "DivideEqual_IntFloat", "DivideEqual_RotatorFloat",
                "DivideEqual_VectorFloat", "Divide_FloatFloat", "Divide_IntInt", "Divide_RotatorFloat",
                "Divide_VectorFloat", "Dot_VectorVector", "EqualEqual_BoolBool", "EqualEqual_FloatFloat",
                "EqualEqual_IntInt", "EqualEqual_NameName", "EqualEqual_ObjectObject", "EqualEqual_RotatorRotator",
                "EqualEqual_StrStr", "EqualEqual_VectorVector", "Enable", "Exp", "FClamp", "FMax", "FMin", "FRand",
                "GetAxes", "GetStateName", "GetUnAxes", "GotoState", "GreaterEqual_FloatFloat", "GreaterEqual_IntInt", "GreaterGreater_VectorRotator", "GreaterEqual_StrStr",
                "GreaterGreaterGreater_IntInt", "GreaterGreater_IntInt", "Greater_FloatFloat", "Greater_IntInt",
                "Greater_StrStr", "InStr", "Invert", "IsDemoBuild", "Left", "Len", "Lerp", "LessEqual_FloatFloat",
                "Greater_StrStr", "InStr", "Invert", "IsInState", "Left", "Len", "Lerp", "LessEqual_FloatFloat",
                "LessEqual_IntInt", "LessEqual_StrStr", "LessLess_IntInt", "LessLess_VectorRotator", "Less_FloatFloat", "Less_IntInt",
                "Less_StrStr", "Loge", "Max", "Mid", "Min", "MirrorVectorByNormal", "MultiplyEqual_ByteByte",
                "MultiplyEqual_FloatFloat", "MultiplyEqual_IntFloat", "MultiplyEqual_RotatorFloat",
                "MultiplyEqual_VectorFloat", "MultiplyEqual_VectorVector", "MultiplyMultiply_FloatFloat", "Multiply_ColorFloat", "Multiply_FloatColor", "Multiply_FloatFloat",
                "Multiply_FloatRotator", "Multiply_FloatVector", "Multiply_IntInt", "Multiply_RotatorFloat",
                "Multiply_VectorFloat", "Multiply_VectorVector", "Normal", "Normalize", "NotEqual_BoolBool",
                "NotEqual_FloatFloat", "NotEqual_IntInt", "NotEqual_NameName", "NotEqual_ObjectObject",
                "NotEqual_RotatorRotator", "NotEqual_StrStr", "NotEqual_VectorVector", "Not_PreBool", "Or_IntInt", "OrthoRotation", "Percent_FloatFloat",
                "QuatFindBetween", "QuatFromAxisAndAngle", "QuatFromRotator", "QuatInvert", "QuatProduct", "QuatRotateVector", "QuatToRotator", "Rand", "Right", "RotRand", "SetDetailFlags", "SetPropertyText", "SetTimer", "Sin",
                "Smerp", "Sqrt", "Square", "SubtractEqual_ByteByte", "SubtractEqual_FloatFloat",
                "SubtractEqual_IntInt", "SubtractEqual_RotatorRotator", "SubtractEqual_VectorVector",
                "SubtractSubtract_Byte", "SubtractSubtract_Int", "SubtractSubtract_PreByte",
                "SubtractSubtract_PreInt", "Subtract_ColorColor", "Subtract_FloatFloat", "Subtract_IntInt", "Subtract_PreFloat",
                "Subtract_PreInt", "Subtract_PreVector", "Subtract_RotatorRotator", "Subtract_VectorVector", "Tan",
                "VRand", "VSize", "XorXor_BoolBool", "Xor_IntInt"
        };

        protected virtual void Pair(int idx, string name, UENativeHandler handler)
        {
            // A game whose natives are re-matched one by one (HP2, stage 4): an HP1 body is registered only once its
            // HP2 body is matched (UEGameProfile.Natives); a call to any other is OnUnknownNative's loud STOP.
            if (UEGameProfile.Current.Natives is { } matched && !matched.Contains(name ?? "")) return;
            Store(idx, name, handler, Legacy(handler));
        }
        // A native written over the VM's tagged values (no box for a scalar argument or result). Same registration as
        // Pair; the object view of it (GetByIndex / GetByName: engine code and fixtures calling a native) is ObjectView.
        protected virtual void PairV(int idx, string name, UENativeFn fn)
        {
            if (UEGameProfile.Current.Natives is { } matched && !matched.Contains(name ?? "")) return;
            Store(idx, name, ObjectView(fn), fn);
        }
        void Store(int idx, string name, UENativeHandler handler, UENativeFn fn)
        {
            _fnOf[handler] = fn;
            if (idx > 0) { _byIndex[idx] = handler; _fnByIndex[idx] = fn; }
            if (!string.IsNullOrEmpty(name)) { _byName[name] = handler; _fnByName[name] = fn; }
            if (idx > 0 && !string.IsNullOrEmpty(name)) _nameByIndex[idx] = name;
            RegistrationVersion++;
        }
        // The two views of one registration: _byIndex / _byName hold the object form, _fnByIndex / _fnByName the form the
        // VM calls; _fnOf is the VM form of every object form ever stored (RestoreRegistration puts back both).
        readonly Dictionary<int, UENativeFn> _fnByIndex = new();
        readonly Dictionary<string, UENativeFn> _fnByName = new(UEPropNameComparer.Instance);
        readonly Dictionary<UENativeHandler, UENativeFn> _fnOf = new(ReferenceEqualityComparer.Instance);

        // An object-form native as the VM calls it: the arguments boxed into a pooled array, the call, every argument
        // read back (a native writes its out arguments into the array), the result unboxed. An iterator native parks
        // its iterator (PendingIterator) and may keep the array: it is then not returned to the pool.
        static UENativeFn Legacy(UENativeHandler handler) => (interp, frame, args) =>
        {
            int n = args.Length;
            object[] oa = interp.Pool.RentArgs(n);
            for (int i = 0; i < n; i++) oa[i] = args[i].ToObject();
            object ret = handler(interp, frame, oa);
            for (int i = 0; i < n; i++) args[i] = UEVal.FromObject(oa[i]);
            if (interp.PendingIterator is null) interp.Pool.ReleaseArgs(oa);
            return UEVal.FromObject(ret);
        };
        // A tagged-value native as an object-form one.
        static UENativeHandler ObjectView(UENativeFn fn) => (interp, frame, args) =>
        {
            args ??= Array.Empty<object>();
            var vals = new UEVal[args.Length];
            for (int i = 0; i < vals.Length; i++) vals[i] = UEVal.FromObject(args[i]);
            UEVal ret = fn(interp, frame, vals);
            for (int i = 0; i < vals.Length; i++)
                if (!vals[i].Same(UEVal.FromObject(args[i]))) args[i] = vals[i].ToObject();
            return ret.ToObject();
        };
        // Moved by every write to the handler tables (Pair, RestoreRegistration): the VM's native call sites keep a
        // handler only while it is unchanged (UEInterpreter.NativeSite).
        internal int RegistrationVersion { get; private set; }

        // EXACT REGISTRATION SNAPSHOT AND EXACT RESTORE.
        //
        // Restoring through the ordinary Pair is wrong: headless Pair WRAPS the handler
        // with journaling, so the restored entry would no longer be the same one (a second
        // wrapper, a rewritten provider, a lost _nameByIndex). Here EXACTLY what was
        // captured is written straight into the tables.
        protected readonly struct NativeRegistration
        {
            public readonly bool HadIndex, HadName, HadNameOfIndex;
            public readonly UENativeHandler ByIndex, ByName;
            public readonly string NameOfIndex;
            public NativeRegistration(bool hadIndex, UENativeHandler byIndex,
                bool hadName, UENativeHandler byName,
                bool hadNameOfIndex, string nameOfIndex)
            {
                HadIndex = hadIndex; ByIndex = byIndex;
                HadName = hadName; ByName = byName;
                HadNameOfIndex = hadNameOfIndex; NameOfIndex = nameOfIndex;
            }
        }

        protected NativeRegistration SnapshotRegistration(int idx, string name)
        {
            UENativeHandler byIndex = null, byName = null;
            string nameOfIndex = null;
            bool hadIndex = false, hadName = false, hadNameOfIndex = false;
            if (idx > 0)
            {
                hadIndex = _byIndex.TryGetValue(idx, out byIndex);
                hadNameOfIndex = _nameByIndex.TryGetValue(idx, out nameOfIndex);
            }
            if (!string.IsNullOrEmpty(name))
                hadName = _byName.TryGetValue(name, out byName);
            return new NativeRegistration(hadIndex, byIndex, hadName, byName,
                hadNameOfIndex, nameOfIndex);
        }

        protected void RestoreRegistration(int idx, string name, in NativeRegistration snap)
        {
            if (idx > 0)
            {
                if (snap.HadIndex) { _byIndex[idx] = snap.ByIndex; _fnByIndex[idx] = _fnOf[snap.ByIndex]; } else { _byIndex.Remove(idx); _fnByIndex.Remove(idx); }
                if (snap.HadNameOfIndex) _nameByIndex[idx] = snap.NameOfIndex;
                else _nameByIndex.Remove(idx);
            }
            if (!string.IsNullOrEmpty(name))
            {
                if (snap.HadName) { _byName[name] = snap.ByName; _fnByName[name] = _fnOf[snap.ByName]; } else { _byName.Remove(name); _fnByName.Remove(name); }
            }
            RegistrationVersion++;
        }

        // HP3: the level these natives are bound to was left (UEHp3Map.Release); a lookup after it is reported (UELevelRelease).
        internal string ReleasedLevel;
        void Poisoned(string what) { if (HP1.Core.UELevelRelease.Poison && ReleasedLevel is not null) HP1.Core.UELevelRelease.Used(ReleasedLevel, what); }

        public UENativeHandler GetByIndex(int idx)
        { Poisoned("native by index"); return _byIndex.TryGetValue(idx, out var h) ? h : null; }

        public UENativeHandler GetByName(string name)
        { Poisoned("native by name"); return !string.IsNullOrEmpty(name) && _byName.TryGetValue(name, out var h) ? h : null; }

        public UENativeFn FnByIndex(int idx)
        { Poisoned("native by index"); return _fnByIndex.TryGetValue(idx, out var h) ? h : null; }
        public UENativeFn FnByName(string name)
        { Poisoned("native by name"); return !string.IsNullOrEmpty(name) && _fnByName.TryGetValue(name, out var h) ? h : null; }

        // ── UNKNOWN NATIVE IS FATAL, FOR EVERY FRONTEND ──
        //
        // A skipped native returns no value and the bytecode then computes
        // from garbage — that would be faking a working game, forbidden by the STOP rule.
        // So an unknown native throws in every frontend; the only legitimate override is
        // headless survey mode, which calls the base.
        public virtual void OnUnknownNative(int idx, string name, string context)
            => throw new NotSupportedException(UEGameProfile.Current.Natives is null
                ? $"native idx={idx} name='{name}' reached in {context} but has no handler; "
                  + "implement it from source (PLAN_core: unknowns are loud, never silent no-ops)"
                : $"{UEGameProfile.Current.Game}: native idx={idx} name='{DeclaredName(idx, name)}' reached in {context} is not ported "
                  + $"for this game (its {UEGameProfile.Current.Game} body is not matched yet, stage 4)");

        // The function a native index is declared by in the loaded scripts, for a STOP message ("__NFUN_<idx>__" is UELib's
        // placeholder for an index its own table lacks, e.g. HP2's 328-330).
        static string DeclaredName(int idx, string name)
            => name is null || name.StartsWith("__NFUN_", StringComparison.Ordinal)
                ? (idx > 0 ? HP1.Core.UEClassRegistry.Shared?.FindByNativeIndex(idx) is { } fn
                    ? $"{(fn.Outer as UELib.Core.UClass)?.Name}.{fn.Name}" : name : name)
                : name;

        // Diagnostics (HP1BridgeValidator coverage): registered name for a native
        // index (bytecode-side intrinsics only expose "__NFUN_<idx>__" stubs), and
        // the full registered-name set for the called-vs-registered session diff.
        readonly Dictionary<int, string> _nameByIndex = new();
        public string NameOfIndex(int idx)
            => _nameByIndex.TryGetValue(idx, out var n) ? n : null;

        // ── The shared WorldFrame producer + Canvas exec group ──────────────
        // Frame building is owned by ONE Core object;
        // every frontend sets FrameProducer at bootstrap and calls
        // RegisterCanvasOps so the UCanvas execs (Engine.u Canvas.uc natives
        // 464-470/480) dispatch into it. SetPos/SetOrigin/DrawIcon/DrawPattern
        // /DrawRect are SCRIPT in Canvas.uc and run as plain bytecode.
        public UEWorldFrameProducer FrameProducer;

        // One-call frontend wiring: sets the producer, binds the render-side
        // MSVCRT stream (shipped appFrand = rand()*C, C = 1/32767 — Core 0x1017ddb0; appRandRange =
        // a + rand() % (b-a) for b>a, else a — Core.dll.c:3578, modulo by the
        // DIFFERENCE, an off-by-one shipped quirk preserved exactly), and
        // registers the Canvas exec group.
        public void BindFrameProducer(UEWorldFrameProducer producer)
        {
            FrameProducer = producer;
            // SEPARATE PRESENTATION STREAM (rendering has its own random numbers). In shipped the
            // renderer pulls rand() from the shared MSVCRT stream: FGlobalRandoms::Tick
            // (256/512 appFrand per frame) and particle emission in DrawParticleSystem,
            // so which emitters reached the frame shifted game outcomes
            // (spawn variants, timers): turn the camera — a different roll.
            // Bit-exact stream matching is invisible to the player, while camera-dependent
            // gameplay is visible. The renderer draws from its own stream; formulas and
            // call counts in every body are unchanged.
            producer.Frand = _renderRandom.NextFloat01;
            producer.RandRange = (a, b) => b - a > 0 ? a + _renderRandom.NextInt15() % (b - a) : a;
            // appFrand(float,float) (Core 0x10126170; Engine.dll.c:23527 —
            // particle emission in DrawParticleSystem, 24-bit render precision):
            // rand()·C·(max−min) + min, one rand per call, always.
            producer.FrandRange = _renderRandom.NextFrandRangePc24;
            producer.RandInt = _renderRandom.NextInt15;
            RegisterCanvasOps();
        }

        protected virtual void RegisterCanvasOps()
        {
            Pair(466, "DrawTile", (interp, frame, args) => { FrameProducer.DrawTile(frame, args, clipped: false); return null; });
            Pair(468, "DrawTileClipped", (interp, frame, args) => { FrameProducer.DrawTile(frame, args, clipped: true); return null; });
            Pair(465, "DrawText", (interp, frame, args) =>
            {
                UEObject canvas = frame.Context ?? frame.Object;
                string text = args is { Length: > 0 } ? args[0]?.ToString() ?? "" : "";
                // Shipped execDrawText pre-sets the optional CR local to TRUE
                // between the two arg evals (same pattern as StopSound's slot).
                bool cr = args is { Length: > 1 } && args[1] is not null
                    ? UEValue.ToBool(args[1]) : true;
                // HP2 [HP2 0x10391605..0x10391641]: numChars and bCursor, both pre-set to 0; bCursor is not read.
                int numChars = args is { Length: > 2 } && args[2] is not null ? UEValue.ToInt(args[2]) : 0;
                FrameProducer.DrawText(canvas, text, cr, numChars);
                return null;
            });
            // execDrawTextClipped 0x1038a2f0: the optional bCheckHotKey is
            // pre-filled with 0 (0x1038a348 mov [ebp-0x14], 0).
            Pair(469, "DrawTextClipped", (interp, frame, args) =>
            {
                UEObject canvas = frame.Context ?? frame.Object;
                string text = args is { Length: > 0 } ? args[0]?.ToString() ?? "" : "";
                bool hotkey = args is { Length: > 1 } && args[1] is not null && UEValue.ToBool(args[1]);
                FrameProducer.DrawTextClipped(canvas, text, hotkey);
                return null;
            });
            PairV(470, "TextSize", (interp, frame, args) =>
            {
                UEObject canvas = frame.Context ?? frame.Object;
                string text = args is { Length: > 0 } ? args[0].TextOrNull() ?? "" : "";
                // execTextSize 0x1038a640: ClipX=32767.0 for the duration of WrappedPrint.
                // Without a font the out parameters are NOT written (0x1038a6f5-0x1038a730):
                // the VM write-back restores their previous values.
                if (!FrameProducer.TextSize(canvas, text, out float xl, out float yl)) return default;
                if (args.Length > 1) args[1] = xl;
                if (args.Length > 2) args[2] = yl;
                return default;
            });
            // ScriptedTexture.TextSize(string Text, out float XL, out float YL, Font Font): no texture state is read.
            // DrawText (472) / DrawColoredText (474): into the receiver's texels, which Core owns
            // (UEWorldFrameProducer.ScriptedTextures: load, PostLoad, Tick and RenderTexture, WorldFrame.ScriptedTexels).
            // 473 DrawTile and 475 ReplaceTexture have no shipped caller and stay unregistered (their bodies are in
            // ScriptedTexture.cs): a call is the loud unknown-native report.
            Pair(472, "ScriptedTexture.DrawText", (interp, frame, args) =>
            { FrameProducer.ScriptedDrawText(frame.Context ?? frame.Object, args, colored: false); return null; });
            Pair(474, "ScriptedTexture.DrawColoredText", (interp, frame, args) =>
            { FrameProducer.ScriptedDrawText(frame.Context ?? frame.Object, args, colored: true); return null; });
            Pair(476, "ScriptedTexture.TextSize", (interp, frame, args) =>   // qualified: "TextSize" by name is Canvas 470
            {
                string text = args is { Length: > 0 } ? args[0]?.ToString() ?? "" : "";
                if (!FrameProducer.ScriptedTextureTextSize(args.Length > 3 ? args[3] : null, text, out float xl, out float yl)) return null;
                if (args.Length > 1) args[1] = xl;
                if (args.Length > 2) args[2] = yl;
                return null;
            });
            Pair(464, "StrLen", (interp, frame, args) =>
            {
                UEObject canvas = frame.Context ?? frame.Object;
                string text = args is { Length: > 0 } ? args[0]?.ToString() ?? "" : "";
                // execStrLen 0x10389050: wrapping by the LIVE ClipX.
                (float xl, float yl) = FrameProducer.StrLen(canvas, text);
                if (args.Length > 1) args[1] = xl;
                if (args.Length > 2) args[2] = yl;
                return null;
            });
            // 467 DrawActor(Actor A, bool WireFrame, optional bool ClearZ): callers are Inventory.RenderOverlays and
            // Weapon.RenderOverlays (Engine.u), reached from the tail of DrawWorld when !bBehindView (shipped campaign:
            // never; the Restored mod's HP1FlyKeys: Weapon.RenderOverlays of a baseWand without Mesh). The optional
            // ClearZ is pre-filled with 0 (0x1038999c). Body: UEWorldFrameProducer.CanvasDrawActor.
            Pair(467, "DrawActor", (interp, frame, args) =>
            {
                bool wire = args is { Length: > 1 } && args[1] is not null && UEValue.ToBool(args[1]);
                bool clearZ = args is { Length: > 2 } && args[2] is not null && UEValue.ToBool(args[2]);
                FrameProducer.CanvasDrawActor(frame.Context ?? frame.Object, args is { Length: > 0 } ? args[0] as UEObject : null, wire, clearZ);
                return null;
            });
            // 471 DrawClippedActor(Actor A, bool WireFrame, int X, int Y, int XB, int YB, optional bool ClearZ): read in that
            // order (execDrawClippedActor 0x10389b30, ClearZ pre-filled with 0); the one shipped caller,
            // UWindowWindow.DrawClippedActor, has no caller and passes ClearZ = True. Body: CanvasDrawClippedActor.
            Pair(471, "DrawClippedActor", (interp, frame, args) =>
            {
                bool Given(int i) => args is not null && args.Length > i && args[i] is not null;
                int I(int i) => Given(i) ? UEValue.ToInt(args[i]) : 0;
                FrameProducer.CanvasDrawClippedActor(frame.Context ?? frame.Object, Given(0) ? args[0] as UEObject : null,
                    Given(1) && UEValue.ToBool(args[1]), I(2), I(3), I(4), I(5), Given(6) && UEValue.ToBool(args[6]));
                return null;
            });
            // 480 DrawPortal(int X, int Y, int Width, int Height, Actor CamActor, vector CamLocation, rotator CamRotation,
            // optional int FOV = 90, optional bool ClearZ = True) — LOUD BOUNDARY, no shipped call site. Read from the disasm
            // (execDrawPortal 0x1038a960..0x1038ab8e): Viewport->Actor FovAngle (+0x370) = FOV for the call (restored after);
            // Render->CreateMasterFrame (+0x68)(Viewport, CamLocation, CamRotation) — CamActor is read but not passed on;
            // the new node's XB/YB = X/Y, X/Y = Width/Height, ComputeRenderSize; ClearZ -> GRenderDevice->ClearZ (+0x9c, the
            // global device, not Viewport->RenDev); Render->DrawWorld (+0x74)(node); Render->FinishMasterFrame (+0x70). A
            // second camera's whole world render into the HUD (visibility, lighting, coronas, the render-side game writes
            // of DrawWorld): a frame item Core does not build. Not ported.
            Pair(480, "DrawPortal", (interp, frame, args) =>
                throw new NotSupportedException("Canvas.DrawPortal reached — not ported: Render->CreateMasterFrame + DrawWorld of a second camera into the canvas (Engine 0x1038a960)"));
            // UConsole.CreateNativeFont (Engine 0x33a0 execCreateNativeFont -> UViewport::CreateNativeFont,
            // WinDrv UWindowsViewport::CreateNativeFont): an OS font (CreateFont(-Height, …, 400, …)) that GDI DrawText
            // measures and draws (WinDrv UWindowsViewport::DrawString). Called only by HPConsole.SetupLanguage for
            // languages without bitmap fonts (RU edition: 'MS Sans Serif' 24/16/10/12 from System/SAPFont.rus).
            // NOT ORIGINAL: served by the substitute chain (UENativeFonts.Create). The face is the script's string as is: SAPFont.<lang>
            // has no BOM, appLoadFileToString widens it byte by byte (HP1 Core movzx [HP1 0x10153a5f]), and WinDrv hands it to
            // CreateFontW on Windows NT (GUnicodeOS) or narrows it back for CreateFontA (Windows 9x, the OS's ANSI code page);
            // DECISIONS "HP1 disc SKUs".
            // Original: Engine.dll ?execCreateNativeFont@UConsole@@QAEXAAUFFrame@@QAX@Z [HP1 0x1038B860]
            // Original: Engine.dll ?CreateNativeFont@UViewport@@UAEPAVUFont@@PBGH@Z [HP1 0x10350B30]
            // Original: WinDrv.dll ?CreateNativeFont@UWindowsViewport@@UAEPAVUFont@@PBGH@Z [HP1 0x1110A3C0]
            Pair(0, "CreateNativeFont", (interp, frame, args) =>
            {
                string name = args is { Length: > 0 } ? args[0]?.ToString() ?? "" : "";
                int height = args is { Length: > 1 } ? UEValue.ToInt(args[1]) : 0;
                return UENativeFonts.Create(name, height);
            });
        }
    }
}
