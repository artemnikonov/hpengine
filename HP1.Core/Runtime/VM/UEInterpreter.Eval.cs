// Token evaluation helpers: stub declarations, argument collection with out-refs, short-circuit and
// skip tokens, handler lookup, token kinds, static/dynamic array indexing, l-values (EvalLValue,
// WriteLValue), switch, struct equality and value conversions. Fields live in UEInterpreter.cs.
using System;
using System.Collections.Generic;
using UELib;
using UELib.Core;
using Tok = UELib.Core.UStruct.UByteCodeDecompiler;
using UELib.Tokens;  // CastToken enum (UnrealTokens.cs)
using HP1.Core;      // UETrace sinks + UEClassRegistry
// Script vectors ARE the Core value type: prop-bag storage, struct decode,
// literals and the As*-surface all use HP1.UEScript.UEVector.
using Vector3 = HP1.UEScript.UEVector;

namespace HP1.UEScript
{
    public partial class UEInterpreter
    {
        internal UFunction ResolveStubDeclaration(UFunction fn)
        {
            if (fn == null) return null;
            if (fn.FunctionFlags.HasFlag(UELib.Flags.FunctionFlag.Native)) return fn;
            if (_stubDecl.TryGetValue(fn, out var cached)) return cached;
            UFunction real = fn;
            // VM-13: resolution does NOT depend on whether a native with the same
            // name is registered. A `GetByName(name) == null` guard would leave the
            // stub unresolved exactly where the name matches a native name
            // (UWindowWindow.TextSize(Canvas,…, out, out) vs Canvas.TextSize,
            // Object.VSize2D vs Pair(271)), and `out` flags would be read from the
            // stub — as "no out-params".
            if (LoadTokens(fn).Count == 0)
            {
                string fname = fn.Name?.ToString();
                if (fn.Outer is UState stubState && !(fn.Outer is UClass))
                {
                    string stName = stubState.Name?.ToString();
                    string ownerName = (stubState.Outer as UClass)?.Name ?? stubState.Outer?.Name?.ToString();
                    var ownerCanon = UEClassRegistry.Shared.Find(ownerName);
                    if (ownerCanon != null)
                    {
                        try { ownerCanon.BeginDeserializing(); } catch { }
                        for (var c = ownerCanon; c != null && ReferenceEquals(real, fn); c = CanonicalSuper(c))
                            foreach (var st in c.EnumerateFields<UState>())
                            {
                                if (st is UClass) continue;
                                if (!string.Equals(st.Name?.ToString(), stName, StringComparison.OrdinalIgnoreCase)) continue;
                                foreach (var f in st.EnumerateFields<UFunction>())
                                    if (string.Equals(f.Name?.ToString(), fname, StringComparison.OrdinalIgnoreCase)
                                     && !ReferenceEquals(f, fn) && LoadTokens(f).Count > 0)
                                    { real = f; break; }
                                if (!ReferenceEquals(real, fn)) break;
                            }
                    }
                }
                if (ReferenceEquals(real, fn))
                {
                    string declName = (fn.Outer as UClass)?.Name ?? fn.Outer?.Name?.ToString();
                    var declCanon = UEClassRegistry.Shared.Find(declName);
                    if (declCanon != null)
                    {
                        try { declCanon.BeginDeserializing(); } catch { }
                        for (var c = declCanon; c != null && ReferenceEquals(real, fn); c = CanonicalSuper(c))
                            foreach (var f in c.EnumerateFields<UFunction>())
                                if (string.Equals(f.Name?.ToString(), fname, StringComparison.OrdinalIgnoreCase))
                                {
                                    // The real declaration is a script with a body OR a native
                                    // (a native has no body but has parameter flags).
                                    if (!ReferenceEquals(f, fn)
                                        && (LoadTokens(f).Count > 0
                                            || f.FunctionFlags.HasFlag(UELib.Flags.FunctionFlag.Native)))
                                        real = f;
                                    break;
                                }
                    }
                }
            }
            _stubDecl[fn] = real;
            return real;
        }
        // The zero of a parameter's type; object references stay null (None).
        static UEVal ZeroOfParam(UProperty p)
        {
            switch (p.Type)   // UEObject.ZeroValueForType / ZeroStructValue of the type, a scalar without its box
            {
                case UELib.Types.PropertyType.BoolProperty: return false;
                case UELib.Types.PropertyType.IntProperty: return 0;
                case UELib.Types.PropertyType.ByteProperty: return (byte)0;
                case UELib.Types.PropertyType.FloatProperty: return 0f;
                case UELib.Types.PropertyType.StructProperty:
                    {
                        string sn = (p as UStructProperty)?.Struct?.Name?.ToString();
                        if (string.Equals(sn, "Vector", StringComparison.OrdinalIgnoreCase)) return Vector3.zero;
                        if (string.Equals(sn, "Rotator", StringComparison.OrdinalIgnoreCase)) return new UERotator(0, 0, 0);
                        return UEVal.FromObject(UEObject.ZeroStructValue(p));
                    }
                default: return UEVal.FromObject(UEObject.ZeroValueForType(p.Type));
            }
        }

        static (UEVal[] args, List<UELValueRef?> outRefs)
            CollectArgsWithOuts(UEInterpreter interp, UEFrame frame, UFunction targetFn, string label, ArgPlan plan = null)
        {
            // out flags come from the REAL declaration, not from the import stub.
            ParamDesc pd = null; bool declNative = false;
            if (targetFn != null) pd = interp.MemoOf(targetFn).DeclParams(interp, targetFn, out declNative);
            return CollectArgsWithOuts(interp, frame, pd, declNative, label, plan);
        }

        // The same with the declaration's parameter descriptor (null: none) and whether the declaration is native.
        static (UEVal[] args, List<UELValueRef?> outRefs)
            CollectArgsWithOuts(UEInterpreter interp, UEFrame frame, ParamDesc pd, bool isNative, string label, ArgPlan plan = null)
        {
            bool[] paramOutFlags = pd != null ? pd.IsOut : Array.Empty<bool>();
            int depth = interp._argDepth++;
            if (depth == interp._argLists.Count) interp._argLists.Add(new List<UEVal>(8));
            var args = interp._argLists[depth];
            args.Clear();
            // Without out-params the ref list would be all nulls, and consumers
            // only look at HasValue — use the shared empty list.
            bool anyOut = pd != null && pd.AnyOut;
            // Staging only (the stream is consumed by the same loop): a call without out-params stores its arguments
            // straight into a pooled array of the declaration's parameter count. More arguments than parameters move to
            // the staging list; fewer give an array of the count collected, as the list path does.
            // With out-params too: an out argument is stored in the array like any other (its lvalue goes to outRefs).
            UEVal[] direct = pd != null && paramOutFlags.Length > 0 ? interp.Pool.RentVals(paramOutFlags.Length) : null;
            var outRefs = anyOut ? interp.Pool.RentOutRefs(paramOutFlags.Length) : NoOutRefs;
            int idx = 0;
            // UObject::CallFunction (Core.dll.c:7715): arguments are evaluated by
            // GNatives in the caller's frame, with object Stack.Object, i.e. the
            // context is reset to Self (the caller). For a context call `A.B(C)` the RHS
            // runs with Context=A (so the function resolves on A), but the
            // ARGUMENT expressions still resolve against the caller — so `C`
            // (e.g. the camera's CutCueString in CutNotifyScript.CutCue(
            // CutCueString)) reads the caller's instance var, not A's. Mirror
            // that by pinning Context to Self (frame.Object) while collecting.
            var savedContext = frame.Context;
            frame.Context = frame.Object;
            try
            {
                // A compiled call without out-params whose argument count is the parameter count: its arguments straight
                // into the array while each is where the loop below would read it (the same steps as the loop's value
                // branch); the first one that is not, and the terminator, go on in the loop.
                if (plan is not null && direct is not null && !anyOut && plan.Args.Length == direct.Length)
                {
                    Node[] pargs = plan.Args;
                    for (; idx < pargs.Length; idx++)
                    {
                        Node pa = pargs[idx];
                        if (frame.Cursor != pa.Pre || !ReferenceEquals(frame.Tokens, plan.S)) break;
                        frame.Cursor = pa.Index + 1;
                        UEVal v = pa.Exec(interp, frame);
                        if (v.IsNull && !pa.Skipped && isNative && idx < pd.Props.Length) v = ZeroOfParam(pd.Props[idx]);
                        direct[idx] = v;
                    }
                    if (idx == pargs.Length && frame.Cursor == plan.EndPre && ReferenceEquals(frame.Tokens, plan.S))
                    {
                        frame.Cursor = plan.End;
                        goto collected;
                    }
                }
                while (true)
                {
                    // Compiled argument (UEInterpreter.Plan.cs): taken only where this loop would read it — the cursor at
                    // the argument's start in the plan's stream; the terminator likewise. Anything else: the walk below.
                    Node pa = null;
                    if (plan is not null && ReferenceEquals(frame.Tokens, plan.S))
                    {
                        if (idx < plan.Args.Length) { if (frame.Cursor == plan.Args[idx].Pre) pa = plan.Args[idx]; }
                        else if (frame.Cursor == plan.EndPre) { frame.Cursor = plan.End; break; }
                    }
                    if (pa is null)
                    {
                        while (frame.Cursor < frame.Tokens.Count && IsDebugInfoAt(frame, frame.Cursor))
                            frame.Cursor++;
                        if (frame.Cursor >= frame.Tokens.Count)
                        {
                            UETrace.Error(
                                $"[VM] {label}: unexpected EOF before EndFunctionParms in " +
                                $"{frame.Object?.Class?.Name}.{frame.Func?.Name}");
                            break;
                        }
                        if (TokenKindAt(frame, frame.Cursor) == TokenKind.EndFunctionParms)
                        {
                            frame.Cursor++;
                            break;
                        }
                    }

                    bool isOut = idx < paramOutFlags.Length && paramOutFlags[idx];
                    // A skipped optional OUT argument (HP3 KWHeroController.CheckForLeaveTrack's
                    // `KWPawn.TraceMaterial(.., .., , vn)`): CallFunction clears GPropAddr, steps the argument into the zeroed
                    // parameter and records an out address only if GPropAddr is set; execNothing is `ret 8`, so the parameter
                    // keeps its zero and nothing is copied back. Taken as a value argument with no out reference.
                    // Original: Core.dll ?CallFunction@UObject@@UAEXAAUFFrame@@QAXPAVUFunction@@@Z [HP1 0x10142FE0] [HP2 0x101445B0] [HP3 0x1012B1E0]
                    //   (GPropAddr = 0, GNatives[op], `test ah,1` OutParm && GPropAddr != 0 -> Outs: HP1 0x101430CD..0x101430FA,
                    //   HP2 0x1014469D..0x101446CA, HP3 0x1012B3D3..0x1012B414)
                    // Original: Core.dll ?execNothing@UObject@@QAEXAAUFFrame@@QAX@Z [HP1 0x10132AA0] [HP2 0x10133870] [HP3 0x10120130]
                    //   (GNatives[0x0B], HP3 registration 0x1015F424..0x1015F42A)
                    if (isOut && (pa is not null ? pa.Skipped : TokenKindAt(frame, frame.Cursor) is TokenKind.Nothing or TokenKind.EmptyParm))
                        isOut = false;
                    if (isOut)
                    {
                        UELValueRef lref;
                        if (pa is not null && pa.HasL) { frame.Cursor = pa.Index + 1; lref = pa.LEval(interp, frame); }
                        else lref = interp.EvalLValue(frame);
                        UEVal ov = UEValue.ReadLValueV(frame, lref);
                        outRefs.Add(lref);
                        // isOut implies idx < paramOutFlags.Length = direct.Length
                        if (direct is not null) { direct[idx] = ov; idx++; continue; }
                        args.Add(ov);
                    }
                    else
                    {
                        bool skipped; UEVal v;
                        if (pa is not null) { skipped = pa.Skipped; frame.Cursor = pa.Index + 1; v = pa.Exec(interp, frame); }
                        else
                        {
                            skipped = TokenKindAt(frame, frame.Cursor) is TokenKind.Nothing or TokenKind.EmptyParm;
                            v = interp.EvalNext(frame);
                        }
                        // A native's optional parameter (P_GET_X_OPTX, e.g. HP1 execSpawn 0x1040ca8f..: the default is
                        // written, then Stack.Step overwrites it) keeps its default only for a skipped argument (EX_Nothing
                        // writes nothing). Any other expression writes its value: a local or skipped script parameter the
                        // port holds as null is the zero of its type in UE1's zeroed Locals (CallFunction), not "omitted".
                        if (v.IsNull && !skipped && isNative && idx < pd.Props.Length)
                            v = ZeroOfParam(pd.Props[idx]);
                        if (direct is not null)
                        {
                            if (idx < direct.Length) { direct[idx] = v; if (anyOut) outRefs.Add(null); idx++; continue; }
                            for (int k = 0; k < direct.Length; k++) args.Add(direct[k]);
                            interp.Pool.ReleaseVals(direct); direct = null;
                        }
                        args.Add(v);
                        if (anyOut) outRefs.Add(null);
                    }
                    idx++;
                }
            collected:;
            }
            finally { frame.Context = savedContext; interp._argDepth--; }
            if (direct is not null)
            {
                if (idx == direct.Length) return (direct, outRefs);
                UEVal[] fewer = interp.Pool.RentVals(idx);
                Array.Copy(direct, fewer, idx);
                interp.Pool.ReleaseVals(direct);
                return (fewer, outRefs);
            }
            // Pooled (UEVmPool): the call site hands the array and the out-ref list back after its writeback.
            UEVal[] result = interp.Pool.RentVals(args.Count);
            args.CopyTo(result);
            args.Clear();
            return (result, outRefs);
        }

        // Lazy && (130) / || (132) — execAndAnd_BoolBool / execOrOr_BoolBool
        // (Core.dll.c:67281/34421): A; word wSkip; decided — Code += wSkip
        // (includes EndFunctionParms). Stream layout:
        // <A> EX_Skip(<RHS>) EndFunctionParms. Eval A; if it already decides the result
        // (&& on false / || on true) SKIP the EX_Skip-wrapped RHS without evaluating it
        // (so a None-guarding RHS — `X==None || X.foo()` — never derefs None); else eval
        // the RHS. Context pinned to Self while evaluating operands (as CollectArgsWithOuts).
        public UEVal EvalShortCircuit(UEFrame frame, int idx) => EvalShortCircuit(frame, idx, null, null);
        UEVal EvalShortCircuit(UEFrame frame, int idx, Node lhsNode, Node rhsNode)
        {
            var savedContext = frame.Context;
            frame.Context = frame.Object;
            bool result;
            bool skipped = false;
            try
            {
                bool lhs = ToBool(Child(lhsNode, this, frame));
                if ((idx == 130) ? !lhs : lhs)   // && decided by false, || by true
                {
                    result = idx == 132;          // && → false, || → true
                    skipped = SkipSkipToken(frame);
                }
                else
                {
                    result = ToBool(Child(rhsNode, this, frame));   // eval RHS through the SkipToken
                }
            }
            finally { frame.Context = savedContext; }
            // THE TERMINATOR IS READ ONLY WITHOUT A JUMP. The EX_Skip size already
            // includes this native's EndFunctionParms (measured — see SkipSkipToken),
            // so after a taken short-circuit the cursor is PAST it. An unconditional
            // read took the terminator of the ENCLOSING expression, and its argument
            // collection swallowed the rest of the body: in `baseHarry.stateDead` this
            // gave an endless loop (Sleep/FinishAnim stopped suspending the frame,
            // because the latent check in Run comes AFTER EvalNext, which never
            // returned) — player death hung the world.
            if (!skipped)
            {
                while (frame.Cursor < frame.Tokens.Count && IsDebugInfoAt(frame, frame.Cursor))
                    frame.Cursor++;
                if (frame.Cursor < frame.Tokens.Count && TokenKindAt(frame, frame.Cursor) == TokenKind.EndFunctionParms)
                    frame.Cursor++;
            }
            return result;
        }

        // Advance past an EX_Skip + its wrapped child WITHOUT evaluating it.
        //
        // WHAT `Size` COVERS — MEASURED ON SHIPPED BYTECODE, not inferred.
        // `baseHarry.stateDead`, condition `!(BossTarget != none &&
        // BossTarget.IsA('BossQuirrel'))`:
        //     EX_Skip header         pos 13   (opcode 1 + word 2 → body from 16)
        //     Size                   18
        //     RHS body               pos 16..32   — 17 bytes
        //     EndFunctionParms "&&"  pos 33       — 1 byte
        //     EndFunctionParms "!"   pos 34
        // 17 + 1 = 18 = Size. So the shipped `wSkip` INCLUDES the parameter
        // terminator of the native that owns the skip, and the jump lands
        // RIGHT AFTER it (pos 34).
        //
        // Consequence: EndFunctionParms must NOT be consumed after a taken jump —
        // it is already passed, and an extra read takes the terminator of the
        // ENCLOSING expression.
        //
        // Returns true if the jump happened. If the target cannot be mapped, the
        // body is evaluated the usual way (the value is correct, no short-circuit
        // this time) — the terminator is still ahead, returns false.
        bool SkipSkipToken(UEFrame frame)
        {
            while (frame.Cursor < frame.Tokens.Count && IsDebugInfoAt(frame, frame.Cursor))
                frame.Cursor++;
            if (frame.Cursor < frame.Tokens.Count && TokenKindAt(frame, frame.Cursor) == TokenKind.Skip)
            {
                var sk = (Tok.SkipToken)frame.Tokens[frame.Cursor];
                frame.Cursor++;   // past the SkipToken header
                if (frame.Cursor < frame.Tokens.Count
                 && frame.OffsetToIndex.TryGetValue(frame.Tokens[frame.Cursor].Position + sk.Size, out var ti))
                {
                    frame.Cursor = ti;
                    return true;
                }
                EvalNext(frame);   // couldn't map the target → evaluate the child instead
            }
            else EvalNext(frame);  // no SkipToken (unexpected) → evaluate the RHS normally
            return false;
        }

        void Register<T>(UETokenHandler h) where T : Tok.Token
            => _handlers[typeof(T)] = h;
        // Whether a token type has a handler (coverage check of a game's token types, SelfTest).
        internal bool HasHandler(System.Type tokenType) => _handlers.ContainsKey(tokenType);
        StreamSlots HandlersFor(List<Tok.Token> toks)
        {
            lock (_handlerCache)
            {
                if (!_handlerCache.TryGetValue(toks, out var arr))
                {
                    _handlerCache[toks] = arr = new StreamSlots(toks.Count);
                    if (PlanOn) BuildPlans(toks, arr);   // native call-site plans (UEInterpreter.Plan.cs)
                }
                return arr;
            }
        }

        // Token kind by index, per token stream (shared by all its frames): the `is` tests against UELib's token
        // hierarchy ran on every EvalNext and every call argument. A pure function of the stream, which is immutable
        // after deserialization; an index outside the cached array falls back to the type test.
        internal enum TokenKind : byte { Other, DebugInfo, EndFunctionParms, Nothing, EmptyParm, Skip }
        static TokenKind KindOf(Tok.Token t)
            => t is Tok.DebugInfoToken ? TokenKind.DebugInfo
             : t is Tok.EndFunctionParmsToken ? TokenKind.EndFunctionParms
             : t is Tok.NothingToken ? TokenKind.Nothing
             : t is Tok.EmptyParmToken ? TokenKind.EmptyParm
             : t is Tok.SkipToken ? TokenKind.Skip : TokenKind.Other;
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        static TokenKind TokenKindAt(UEFrame frame, int i)
        {
            var k = frame.TokenKinds ?? TokenKindsOf(frame);
            return (uint)i < (uint)k.Length ? k[i] : KindOf(frame.Tokens[i]);
        }
        static TokenKind[] TokenKindsOf(UEFrame frame) => frame.TokenKinds = TokenKindsFor(frame.Tokens);
        static TokenKind[] TokenKindsFor(List<Tok.Token> toks)
        {
            TokenKind[] k;
            lock (_tokenKinds)
            {
                if (!_tokenKinds.TryGetValue(toks, out k))
                {
                    k = new TokenKind[toks.Count];
                    for (int j = 0; j < k.Length; j++) k[j] = KindOf(toks[j]);
                    _tokenKinds[toks] = k;
                }
            }
            return k;
        }
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        static bool IsDebugInfoAt(UEFrame frame, int i) => TokenKindAt(frame, i) == TokenKind.DebugInfo;

        // MSVCRT `%f` (appSprintf -> _vsnwprintf): finite values — 6 digits;
        // special values — "1.#INF00", "-1.#INF00", indefinite (0/0: quiet NaN
        // without payload) "-1.#IND00", other NaNs "1.#QNAN0" with their sign.
        // .NET would print "∞"/"NaN".
        internal static string PercentF(float f)
        {
            if (float.IsInfinity(f)) return f > 0 ? "1.#INF00" : "-1.#INF00";
            if (float.IsNaN(f))
            {
                uint bits = (uint)BitConverter.SingleToInt32Bits(f);
                // The x87 indefinite is 0xFFC00000; an ARM host produces it with a
                // POSITIVE sign (0x7FC00000), so the sign does not decide here.
                if ((bits & 0x7FFFFFFFu) == 0x7FC00000u) return "-1.#IND00";
                return ((bits & 0x80000000u) != 0 ? "-" : "") + "1.#QNAN0";
            }
            return f.ToString("F6", System.Globalization.CultureInfo.InvariantCulture);
        }

        // The float text of FloatToString / VectorToString: HP3 formats "%.2f" (FloatToString [HP3 0x10128ed0],
        // VectorToString [HP3 0x101295c0], appSprintf -> msvcr70 _vsnwprintf), HP1/HP2 "%f". msvcr70 rounds its
        // special-value text like digits: "1.#INF"/"1.#IND" -> "1.#J", "1.#QNAN" -> "1.#R" (the letter after "1.#" + 1).
        internal static string FloatText(float f)
        {
            if (UEGameProfile.Current.Game != UEEdition.Game.HP3) return PercentF(f);
            if (!float.IsFinite(f))
            {
                // By the bits, as the CRT reads them: only 0xFFC00000 is the indefinite (not PercentF's ARM-host fold).
                uint bits = (uint)BitConverter.SingleToInt32Bits(f);
                string t = float.IsInfinity(f) ? "1.#I" : bits == 0xFFC00000u ? "1.#I" : "1.#Q";
                return (float.IsNegative(f) ? "-" : "") + t[..3] + (char)(t[3] + 1);
            }
            // msvcr70 _cftof: the value's 17 significant digits (_fltout2), rounded half up at the second decimal when
            // that lies within them, else padded with zeros (1e20f -> "100000002004087730000.00"; 0.125 -> "0.13").
            string e = Math.Abs((double)f).ToString("E16", System.Globalization.CultureInfo.InvariantCulture);
            var d = new System.Text.StringBuilder(e[0] + e.Substring(2, 16));
            int exp = int.Parse(e.Substring(19), System.Globalization.CultureInfo.InvariantCulture);
            if (f == 0) { d.Clear().Append('0', 17); exp = 0; }
            int keep = exp + 3;                       // digits up to the second decimal
            if (keep < 0) { d.Clear(); keep = 0; exp = -3; }
            else if (keep < 17)
            {
                bool up = d[keep] >= '5';
                d.Length = keep;
                for (int k = keep - 1; up && k >= 0; k--) { up = d[k] == '9'; d[k] = up ? '0' : (char)(d[k] + 1); }
                if (up) { d.Insert(0, '1'); exp++; keep++; }
            }
            while (d.Length < keep) d.Append('0');
            string digits = d.ToString(0, keep);
            int intLen = exp + 1;
            string a = intLen > 0 ? digits[..intLen] + "." + digits[intLen..]
                : "0." + new string('0', -intLen) + digits;
            a = a[..(a.IndexOf('.') + 3)];
            return (f < 0 ? "-" : "") + a;   // -0 prints "0.00", a negative that rounds to zero "-0.00"
        }

        // ArrayDim of a static array from the array-expression token that comes
        // next in the stream ([ArrayElement, Key, Array]). 0 — a form where the
        // property is not visible from the token (then the bound is the list length).
        static int StaticArrayDimAt(UEFrame frame)
        {
            int c = frame.Cursor;
            while (c < frame.Tokens.Count && IsDebugInfoAt(frame, c)) c++;
            if (c >= frame.Tokens.Count) return 0;
            UObject p = frame.Tokens[c] switch
            {
                Tok.LocalVariableToken lv => lv.Object,
                Tok.InstanceVariableToken iv => iv.Object,
                Tok.DefaultVariableToken dv => dv.Object,
                Tok.StructMemberToken sm => sm.Property,
                _ => null,
            };
            return (p as UProperty)?.ArrayDim ?? 0;
        }

        // execArrayElement (Core 0x101322f2..0x1013232b): an index outside
        // [0, ArrayDim) is logged "out of bounds" and CLAMPED to the bound
        // (<0 -> 0, >=dim -> dim-1); reads and writes go to that element.
        // Before that, GProperty == NULL or GPropAddr == NULL after the array operand (execContext on None clears both)
        // returns with no log and no address: the callers check ContextNoneSteps around the operand.
        // Original: Core.dll ?execArrayElement@UObject@@QAEXAAUFFrame@@QAX@Z [HP1 0x10132270]
        static int StaticArrayIndex(UEFrame frame, int idx, int dim, System.Collections.IList list)
        {
            if (dim <= 0) dim = list?.Count ?? 0;
            if (idx >= 0 && idx < dim) return idx;
            UETrace.Warn($"[VM] Accessed array out of bounds ({idx}/{dim}) in "
                       + $"{frame.Object?.Class?.Name}.{frame.Func?.Name}");
            if (dim <= 0) return idx;
            return idx < 0 ? 0 : dim - 1;
        }

        // execDynArrayElement (Core 0x10132522..0x101325ab), shared by read and
        // write: idx < 0 — log and 0 WITHOUT growth; idx >= Num — grow to idx+1
        // zero-filled. The array is resolved as an lvalue so that a missing one
        // is created in its slot.
        static bool Hp3 => UEGameProfile.Current.Game == UEEdition.Game.HP3;

        // Original: Core.dll ?execDynArrayElement@UObject@@QAEXAAUFFrame@@QAX@Z [HP3 0x101287c0]
        // Index first, then the array (GProperty = 0, Result NULL: its address), GPropObject = this; no property or address:
        // nothing. Index outside [0, Num): the lvalue form (Result NULL) with Index >= 0 grows the array to Index + 1
        // (AddZeroed); otherwise Logf "Accessed array '%s' out of bounds (%i/%i)" (property name, Index, Num), GPropAddr = 0
        // (a write through it is discarded by execLet's None path) and a read gives zero. HP1/HP2 grow on a read too.
        internal (UEVal Value, UELValueRef Ref) DynArrayElementHp3(UEFrame frame, bool lvalue)
        {
            int idx = ToInt(EvalNext(frame));
            var aref = EvalLValue(frame);
            if (aref.Kind == UELValueKind.Invalid) return (default, default);
            var list = UEValue.ReadLValueV(frame, aref).O as List<object>;
            int num = list?.Count ?? 0;
            if (idx < 0 || idx >= num)
            {
                if (!lvalue || idx < 0)
                {
                    UEInterpreter.ScriptWarn(frame, $"Accessed array '{aref.Name}' out of bounds ({idx}/{num})");
                    return (default, default);
                }
                if (list == null) { list = new List<object>(); WriteLValue(frame, aref, UEVal.FromObject(list)); }
                while (list.Count <= idx) list.Add(null);
            }
            return (UEVal.FromObject(list[idx]), new UELValueRef { Kind = UELValueKind.ArrayIndex, ListTarget = list, IntIndex = idx });
        }

        // HP3 `Array.Length = N` (execLet [HP3 0x10121850] after execDynArrayLength [HP3 0x10121420] stepped with
        // Result NULL set GRuntimeUCFlags bit 0): N > Num -> AddZeroed(N - Num); N < Num -> DestroyValue Num-1 down to N,
        // Remove(N, Num - N). A negative N fails FArray::Remove's assert in the original: a loud stop here.
        internal bool NextIsArrayLength(UEFrame frame)
        {
            int i = frame.Cursor;
            while (i < frame.Tokens.Count && IsDebugInfoAt(frame, i)) i++;
            return i < frame.Tokens.Count && frame.Tokens[i] is Tok.DynamicArrayLengthToken;
        }

        internal UEVal LetArrayLengthHp3(UEFrame frame)
        {
            while (IsDebugInfoAt(frame, frame.Cursor)) frame.Cursor++;
            frame.Cursor++;                                  // the DynArrayLength token; its array operand follows
            var aref = EvalLValue(frame);
            if (aref.Kind == UELValueKind.Invalid) UEInterpreter.ScriptWarn(frame, "Attempt to assign variable through None");
            int n = ToInt(EvalNext(frame));
            if (aref.Kind == UELValueKind.Invalid) return default;
            if (n < 0)
                throw new InvalidOperationException($"[VM] HP3: array length set to {n} (FArray::Remove asserts in the original) in "
                    + $"{frame.Object?.Class?.Name}.{frame.Func?.Name}");
            var list = UEValue.ReadLValueV(frame, aref).O as List<object>;
            if (list == null) { list = new List<object>(); WriteLValue(frame, aref, UEVal.FromObject(list)); }
            if (n > list.Count) list.AddRange(new object[n - list.Count]);
            else if (n < list.Count) list.RemoveRange(n, list.Count - n);
            return default;
        }

        List<object> DynArrayForElement(UEFrame frame, int idx, out int outIdx)
        {
            var arrRef = EvalLValue(frame);
            var list = UEValue.ReadLValueV(frame, arrRef).O as List<object>;
            if (list == null)
            {
                list = new List<object>();
                WriteLValue(frame, arrRef, UEVal.FromObject(list));
            }
            if (idx < 0)
            {
                UETrace.Warn($"[VM] Accessed array out of bounds ({idx}/{list.Count}) in "
                           + $"{frame.Object?.Class?.Name}.{frame.Func?.Name}");
                idx = 0;
            }
            else
            {
                while (list.Count <= idx) list.Add(null);   // zeros: null reads as the type's zero
            }
            outIdx = idx;
            return list;
        }

        public UELValueRef EvalLValue(UEFrame frame)
        {
            while (frame.Cursor < frame.Tokens.Count && IsDebugInfoAt(frame, frame.Cursor))
                frame.Cursor++;
            if (frame.Cursor >= frame.Tokens.Count)
            {
                UETrace.Error($"[VM] EvalLValue: unexpected EOF in " +
                               $"{frame.Object?.Class?.Name}.{frame.Func?.Name}");
                return default;
            }
            var tok = frame.Tokens[frame.Cursor++];
            switch (tok)
            {
                case Tok.LocalVariableToken:
                    return LocalLValue(frame, tok);
                case Tok.InstanceVariableToken:
                    return InstanceLValue(frame, tok);
                case Tok.DefaultVariableToken dv:
                    {
                        // `default.X` as an lvalue (HP2: CutScript.GenerateUniqueCue `default.lastCueNum++`, CutScene's
                        // `default.numScriptsPlaying++/--`): GPropAddr = GetClass()->Defaults + Property->Offset, the class of
                        // the context object — the same class defaults the read handler takes (ClassDefaultsBag).
                        // Original: Core.dll ?execDefaultVariable@UObject@@QAEXAAUFFrame@@QAX@Z [HP1 0x10131FE0] [HP2 0x10132B50]
                        var cls = frame.ClassContext ?? frame.Context?.Class ?? frame.Object?.Class;
                        string name = dv.Object?.Name?.ToString();
                        if (cls is null || name is null)
                            throw new InvalidOperationException($"[VM] default.{name} as an lvalue without a class in {frame.Object?.Class?.Name}.{frame.Func?.Name}");
                        return new UELValueRef
                        {
                            Kind = UELValueKind.Instance,
                            Name = UEObject.PropKey(cls, PropDeclClass(dv.Object), name),
                            Target = ClassDefaultsBag(cls),
                        };
                    }
                case Tok.BoolVariableToken:
                    // execBoolVariable (Core.dll.c:45463): the inner token gives the
                    // address, GProperty = the bool property. The child is the real
                    // lvalue.
                    return EvalLValue(frame);

                case Tok.StructMemberToken:
                    return StructMemberLValue(frame, tok, null);

                case Tok.DynamicArrayElementToken when Hp3:
                    return DynArrayElementHp3(frame, lvalue: true).Ref;
                case Tok.DynamicArrayElementToken:
                    // UnrealScript dynamic arrays AUTO-GROW on indexed assignment:
                    // `A[i] = x` with i >= Length resizes the array to i+1 (the
                    // engine's dynamic-array element store). Static ArrayElementToken
                    // (below) never grows. Must come BEFORE the ArrayElementToken case
                    // because it derives from it (a type-pattern would otherwise swallow
                    // it). Resolve the array itself as an lvalue so a null/short array
                    // can be created and extended in place. Layout [token, Key, Array].
                    {
                        var keyR = EvalNext(frame);
                        var list = DynArrayForElement(frame, ToInt(keyR), out int idx);
                        return new UELValueRef
                        {
                            Kind = UELValueKind.ArrayIndex,
                            ListTarget = list,
                            IntIndex = idx,
                        };
                    }

                case Tok.ArrayElementToken:
                    // execArrayElement (Core.dll.c:46481): GPropAddr +=
                    // ElementSize·idx after clamping the index. Our runtime stores arrays
                    // as IList, which supports indexed assignment directly.
                    // UELib emits children in order [ArrayElementToken,
                    // KeyExpr, ArrayExpr].
                    {
                        var keyR = EvalNext(frame);
                        int dim = StaticArrayDimAt(frame);
                        int noneSteps = ContextNoneSteps;
                        var arrR = EvalNext(frame);
                        var list = arrR.O as System.Collections.IList;
                        if (list == null && ContextNoneSteps != noneSteps)
                            return default;   // no GProperty: no address (execLet logs its own warning), no bounds log
                        return new UELValueRef
                        {
                            Kind = UELValueKind.ArrayIndex,
                            ListTarget = list,
                            IntIndex = StaticArrayIndex(frame, ToInt(keyR), dim, list),
                        };
                    }

                case Tok.ClassContextToken cct:
                    // `Cls.default.X = v` (HP3 Tab_OptionsInput.TabOptionsInput_OnChange
                    // `class'Engine.PlayerInput'.default.MouseSensitivity = Value`, HPPageLoadGame, GameInfo.InitGame;
                    // HP1/HP2 only Engine.TestInfo.Test, placed in no shipped map). execClassContext runs the inner
                    // expression with `this` = the class's Defaults data (HP3 0x101286b5 `mov ecx,[esi+0x4ec]`), so the
                    // inner execDefaultVariable's GPropAddr = GetClass()->Defaults + Offset lands in the CONTEXT class's
                    // defaults. Before this case the ContextToken path below took the class value as an object (null:
                    // a UClass is no UEObject) and DefaultVariableToken fell back to the caller's class: the write was lost.
                    // Original: Core.dll ?execClassContext@UObject@@QAEXAAUFFrame@@QAX@Z [HP1 0x10132090] [HP3 0x10128630]
                    {
                        var objR = EvalNext(frame);
                        UClass cls = objR.O as UClass ?? (objR.O as UEObject)?.Class;
                        if (cls is null)
                        {
                            // Null class: "Accessed null class context", Code += wSkip, GPropAddr = NULL: execLet writes nothing.
                            string anKey = $"{frame.Object?.Class?.Name}.{frame.Func?.Name} at pos {tok.Position}";
                            if (_loggedAccessedNone.Add(anKey))
                                UETrace.Info($"[VM] Accessed None in {anKey} (repeats suppressed)");
                            AiDiagAccessedNone(frame, tok.Position);
                            if (frame.Cursor < frame.Tokens.Count)
                            {
                                int targetByte = frame.Tokens[frame.Cursor].Position + cct.SkipSize;
                                while (frame.Cursor < frame.Tokens.Count && frame.Tokens[frame.Cursor].Position < targetByte)
                                    frame.Cursor++;
                            }
                            return default;
                        }
                        var savedClass = frame.ClassContext;
                        var savedCtx = frame.Context;
                        frame.ClassContext = cls;
                        frame.Context = ClassContextObject(cls);
                        try { return EvalLValue(frame); }
                        finally { frame.ClassContext = savedClass; frame.Context = savedCtx; }
                    }

                case Tok.ContextToken:
                    return ContextLValue(frame, tok, null, null);

                default:
                    UETrace.Error(
                        $"[VM] EvalLValue: unsupported LHS token {tok.GetType().Name} in " +
                        $"{frame.Object?.Class?.Name}.{frame.Func?.Name} at pos {tok.Position}");
                    return default;
            }
        }

        // EvalLValue's bodies for the token kinds the compiled trees take as lvalues (UEInterpreter.Plan.cs); the cursor is
        // just past the token, children through Child / ChildL (null: EvalNext / EvalLValue).
        UELValueRef LocalLValue(UEFrame frame, Tok.Token tok)
        {
            var pr = PropRefAt(frame, tok, ((Tok.LocalVariableToken)tok).Object);
            if (pr.PropId >= 0)
            {
                var layout = frame.Variables.Layout;
                int slot = layout.SlotForProp(pr.PropId);
                return new UELValueRef
                {
                    Kind = UELValueKind.Local,
                    Name = layout.KeyAt(slot),
                    SlotLayout = layout,
                    Slot = slot,
                };
            }
            return new UELValueRef
            {
                Kind = UELValueKind.Local,
                Name = pr.Name,
            };
        }

        UELValueRef InstanceLValue(UEFrame frame, Tok.Token tok)
        {
            var iv = (Tok.InstanceVariableToken)tok;
            var pr = PropRefAt(frame, tok, iv.Object);
            var ctx = frame.Context;
            if (ctx != null && pr.PropId >= 0)
            {
                var layout = ctx.Props.Layout;
                int slot = layout.SlotForProp(pr.PropId);
                return new UELValueRef
                {
                    Kind = UELValueKind.Instance,
                    Name = layout.KeyAt(slot),
                    Target = ctx,
                    SlotLayout = layout,
                    Slot = slot,
                };
            }
            return new UELValueRef
            {
                Kind = UELValueKind.Instance,
                Name = UEObject.PropKey(ctx?.Class, PropDeclClass(iv.Object),
                                        iv.Object?.Name?.ToString()),
                Target = ctx,
            };
        }

        UELValueRef StructMemberLValue(UEFrame frame, Tok.Token tok, Node parentNode)
        {
            var sm = (Tok.StructMemberToken)tok;
            var pr = PropRefAt(frame, tok, sm.Property);
            string fieldName = pr.Name;
            var pref = ChildL(parentNode, this, frame);              // parent as lvalue
            UEVal pval = UEValue.ReadLValueV(frame, pref);
            if (pval.O is UEObject bag)
            {
                if (fieldName is null)
                    return new UELValueRef { Kind = UELValueKind.Instance, Name = fieldName, Target = bag };
                var layout = bag.Props.Layout;
                return new UELValueRef
                {
                    Kind = UELValueKind.Instance,
                    Name = fieldName,
                    Target = bag,
                    SlotLayout = layout,
                    Slot = layout.SlotForKey(pr.NameKeyId)
                };
            }
            return UELValueRef.Member(fieldName, pref);
        }

        // Assignment through a context chain: `A.B = X`. Mirrors
        // the read-side execContext (Core.dll.c:47177) but the
        // member side is resolved as an lvalue. Evaluate the
        // object side, switch Context to it, resolve the member
        // lvalue against that Context, then restore. (For HP1:
        // `me.actorName.DesiredRotation = ...` etc.)
        UELValueRef ContextLValue(UEFrame frame, Tok.Token tok, Node objNode, Node innerNode)
        {
            var objR = Child(objNode, this, frame);
            object ctxObj = MapObject(objR.O);
            if (ctxObj is null && (objR.T == UEValTag.Null || objR.T == UEValTag.Ref))
            {
                // execContext on None, as on the read side: "Accessed None" is logged and the member
                // expression skipped (Code += wSkip), GPropAddr stays NULL, so execLet writes nothing.
                string anKey = $"{frame.Object?.Class?.Name}.{frame.Func?.Name} at pos {tok.Position}";
                if (_loggedAccessedNone.Add(anKey))
                    UETrace.Info($"[VM] Accessed None in {anKey} (repeats suppressed)");
                AiDiagAccessedNone(frame, tok.Position);
                var ct = (Tok.ContextToken)tok;
                if (frame.Cursor < frame.Tokens.Count)
                {
                    int targetByte = frame.Tokens[frame.Cursor].Position + ct.SkipSize;
                    while (frame.Cursor < frame.Tokens.Count && frame.Tokens[frame.Cursor].Position < targetByte)
                        frame.Cursor++;
                }
                return default;
            }
            var savedCtx = frame.Context;
            // A texture reference uses the same proxy as reads
            // (ContextToken above): `LogoTexture1.bMasked = true`
            // (FEBook.uc:495) and `Background.bTransparent = true`
            // (baseWarning.uc:34) would otherwise lose the write (Target=null).
            frame.Context = ctxObj as UEObject ?? TextureProxyFor(ctxObj ?? objR.ToObject());
            UELValueRef inner;
            try { inner = ChildL(innerNode, this, frame); }
            finally { frame.Context = savedCtx; }
            return inner;
        }

        // LValue plumbing lives in the Core (UEValue); instance/static
        // forwarders keep every call site unchanged.
        public void WriteLValue(UEFrame frame, UELValueRef lref, object value)
            => UEValue.WriteLValue(frame, lref, value);
        public void WriteLValue(UEFrame frame, in UELValueRef lref, in UEVal value)
            => UEValue.WriteLValue(frame, lref, value);
        public static object ReadLValue(UEFrame frame, UELValueRef lref)
            => UEValue.ReadLValue(frame, lref);

        // execSwitch (Core.dll.c:44827): case loop until NextOffset == 0xFFFF
        // (default); a match exits into the body; a miss — Code = Script + 1 +
        // NextOffset. Walk the sequence of CaseTokens; for each:
        //   - default case (CodeOffset == 0xFFFF, no Condition) — break,
        //     fall through to its body (the cursor is positioned after it).
        //   - regular case — evaluate its Condition, compare with the
        //     switch value. On match, break (fall through). On mismatch,
        //     jump to NextOffset (the next case's start byte).
        // The case body executes via the normal Run loop after this method
        // returns. CaseToken hit standalone (fall-through between cases) is
        // a no-op (Tok.CaseToken handler below).
        void ProcessSwitch(UEFrame frame, in UEVal condVal)
        {
            while (true)
            {
                while (frame.Cursor < frame.Tokens.Count && IsDebugInfoAt(frame, frame.Cursor))
                    frame.Cursor++;
                if (frame.Cursor >= frame.Tokens.Count)
                {
                    UETrace.Error(
                        $"[VM] Switch: ran out of tokens looking for a case in " +
                        $"{frame.Object?.Class?.Name}.{frame.Func?.Name}");
                    return;
                }
                var tok = frame.Tokens[frame.Cursor++];
                if (!(tok is Tok.CaseToken ct))
                {
                    UETrace.Error(
                        $"[VM] Switch: expected CaseToken, got {tok.GetType().Name} " +
                        $"at pos {tok.Position} in {frame.Object?.Class?.Name}.{frame.Func?.Name}");
                    return;
                }
                if (ct.CodeOffset == ushort.MaxValue)
                {
                    // Default case (UELib `IsDefault`).
                    return;
                }
                UEVal caseVal = EvalNext(frame);
                if (UEValue.SwitchCaseMatches(condVal, caseVal)) return;  // matched, fall through to body
                // Mismatch: jump to NextOffset (start of the next case).
                if (frame.OffsetToIndex.TryGetValue(ct.CodeOffset, out var idx))
                {
                    frame.Cursor = idx;
                }
                else
                {
                    UETrace.Error(
                        $"[VM] Switch: NextOffset 0x{ct.CodeOffset:X} not found in " +
                        $"{frame.Object?.Class?.Name}.{frame.Func?.Name}");
                    return;
                }
            }
        }

        // Comparisons: execSwitch — appStricmp for strings (size 0), otherwise
        // appMemcmp by size (UEValue.SwitchCaseMatches); StructCmp — property
        // Identical (e.g. UStrProperty::Identical, Core.dll.c:36474).
        // EX_StructCmpEq semantics: two struct instances are equal iff EVERY member is equal.
        // Struct values here are UEObject(IsStruct) (custom structs, Props dict) or intrinsic
        // value-structs (Vector3/UERotator/Color). Field-by-field via ValueEquals, which coerces
        // null↔type-zero — so a struct compares equal to a default/zero struct (the VM's
        // absent-property-reads-as-zero convention). (#audit gap 12)
        // The VM value semantics live in the Core (HP1.UEScript.UEValue);
        // these forwarders keep every existing call site unchanged.
        public static bool StructEquals(object a, object b) => UEValue.StructEquals(a, b);
        public static bool ValueEquals(object a, object b) => UEValue.ValueEquals(a, b);
        public static byte AsByte(object v) => UEValue.AsByte(v);
        public static Vector3 AsVector3(object v) => UEValue.AsVector3(v);
        public static UERotator AsRotator(object v) => UEValue.AsRotator(v);
        public static float AsFloat(object v) => UEValue.AsFloat(v);
        static int LeadingAtoi(string s) => UEValue.LeadingAtoi(s);
        static float LeadingAtof(string s) => UEValue.LeadingAtof(s);
        public static int ToInt(object v) => UEValue.ToInt(v);
        public static bool ToBool(object v) => UEValue.ToBool(v);
        public static bool StructEquals(in UEVal a, in UEVal b) => UEValue.StructEquals(a, b);
        public static byte AsByte(in UEVal v) => UEValue.AsByte(v);
        public static Vector3 AsVector3(in UEVal v) => UEValue.AsVector3(v);
        public static UERotator AsRotator(in UEVal v) => UEValue.AsRotator(v);
        public static float AsFloat(in UEVal v) => UEValue.AsFloat(v);
        public static int ToInt(in UEVal v) => UEValue.ToInt(v);
        public static bool ToBool(in UEVal v) => UEValue.ToBool(v);
    }
}
