// Compiled token trees (port, CPU only; on by default, HP1_VM_PLAN=0 turns them off for an A/B or a judge).
// A function's token stream is decoded once per interpreter into nodes, one per token, each pointing at the nodes of its
// child expressions. A node runs its token's own handler body (the handler and the node share one method in
// UEInterpreter.TokenHandlers.cs / UEInterpreter.Eval.cs); what the tree removes is the EvalNext walk between them: the
// DebugInfo skip, the bound and token-kind checks, the handler lookup and the delegate call per token, the argument loop's
// terminator tests.
//
// Exact by construction: a compiled child is taken only where the walk would read it — the frame's cursor at the child's
// start (Pre) in the node's own stream; any other cursor or stream (a frame redirected in place by GotoState/GotoLabel from
// a call inside the expression, a handler that left the cursor elsewhere) runs EvalNext / EvalLValue from there, as before.
// A node is entered with the cursor just past its token (where EvalNext calls the handler) and leaves it where the handler
// would. The cursor-dependent readers (PropRefAt, ConstBox, NativeSiteAt, FindEventFunctionAt, latent resume, GotoLabel,
// Switch and iterators by token index) therefore see the cursor they saw before. Extents of tokens without a dedicated
// node come from UELib's Token.Size (the serialized size of the token and its children); a wrong extent only means a miss
// of the next child's guard, i.e. the walk.
// Every node except a plain handler node is also installed in the stream's handler slot, so EvalNext reaching its token
// (from Run, from a handler's own EvalNext) runs it; Run takes a statement's node directly.
// Not counted: HP3_PERF_DETAIL=2 / HP3_PERF_OPS token counts skip the tokens a tree walks (EvalNext is not entered).
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HP1.Core;      // UEClassRegistry
using Tok = UELib.Core.UStruct.UByteCodeDecompiler;

namespace HP1.UEScript
{
    public partial class UEInterpreter
    {
        internal static readonly bool PlanOn = Environment.GetEnvironmentVariable("HP1_VM_PLAN") != "0";

        internal abstract class Node
        {
            internal List<Tok.Token> S;   // the stream
            internal Tok.Token Tok;
            internal UETokenHandler H;    // the token's handler
            internal int Pre;             // the cursor where the parent's walk reads this child (before DebugInfo tokens)
            internal int Index, End;      // the token and the index after its subtree
            internal bool Skipped;        // NothingToken / EmptyParmToken (an omitted argument)
            internal bool HasL;           // LEval: the EvalLValue body of the token
            // Cursor = Index + 1 on entry.
            internal abstract UEEvalResult Exec(UEInterpreter it, UEFrame f);
            internal virtual object Eval(UEInterpreter it, UEFrame f) => Exec(it, f).Value;
            internal virtual UELValueRef LEval(UEInterpreter it, UEFrame f) => throw new InvalidOperationException("not an lvalue node");
        }

        // EvalNext / EvalLValue at the cursor, through the compiled child when the cursor is at its start in its stream.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static UEEvalResult ChildR(Node c, UEInterpreter it, UEFrame f)
        {
            if (c is not null && f.Cursor == c.Pre && ReferenceEquals(f.Tokens, c.S)) { f.Cursor = c.Index + 1; return c.Exec(it, f); }
            return it.EvalNext(f);
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static object Child(Node c, UEInterpreter it, UEFrame f)
        {
            if (c is not null && f.Cursor == c.Pre && ReferenceEquals(f.Tokens, c.S)) { f.Cursor = c.Index + 1; return c.Eval(it, f); }
            return it.EvalNext(f).Value;
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static UELValueRef ChildL(Node c, UEInterpreter it, UEFrame f)
        {
            if (c is not null && c.HasL && f.Cursor == c.Pre && ReferenceEquals(f.Tokens, c.S)) { f.Cursor = c.Index + 1; return c.LEval(it, f); }
            return it.EvalLValue(f);
        }

        // The arguments of a call token: their nodes (Pre = the cursor the argument loop reads each at) and the terminator.
        internal sealed class ArgPlan
        {
            internal List<Tok.Token> S;
            internal Node[] Args;
            internal int EndPre, End;   // the cursor at the EndFunctionParms (before DebugInfo), the index after it
        }

        // A token run by its handler (a constant, a jump, any token without a dedicated node).
        sealed class HNode : Node
        {
            internal override UEEvalResult Exec(UEInterpreter it, UEFrame f) => H(it, f, Tok);
        }
        // Variable reads with the token's resolved property (PropRefAt's entry for the token, immutable) and the slot of the
        // last layout read through (SlotForProp's answer for it: a slot never moves once the layout has the key). The read
        // is the handler's: GetSlot of that slot, absent = null; an unresolved token, a non-UProperty or an instance read
        // that needs a fallback (PlayerHarry / Level / Class / XLevel when the slot is empty) runs the handler body.
        sealed class LocalNode : Node
        {
            UEPropRef _pr; UEPropLayout _lay; int _slot;
            internal override UEEvalResult Exec(UEInterpreter it, UEFrame f) => new UEEvalResult { Value = Eval(it, f) };
            internal override object Eval(UEInterpreter it, UEFrame f)
            {
                UEPropRef pr = _pr ??= PropRefAt(f, Tok, ((Tok.LocalVariableToken)Tok).Object);
                if (pr.PropId < 0 || string.IsNullOrEmpty(pr.Name)) return LocalVariableEval(it, f, Tok).Value;
                UEProps vars = f.Variables;
                UEPropLayout lay = vars.Layout;
                if (!ReferenceEquals(lay, _lay)) { _slot = lay.SlotForProp(pr.PropId); _lay = lay; }
                return vars.GetSlot(_slot);
            }
            internal override UELValueRef LEval(UEInterpreter it, UEFrame f) => it.LocalLValue(f, Tok);
        }
        sealed class InstanceNode : Node
        {
            UEPropRef _pr; UEPropLayout _lay; int _slot;
            internal override UEEvalResult Exec(UEInterpreter it, UEFrame f) => new UEEvalResult { Value = Eval(it, f) };
            internal override object Eval(UEInterpreter it, UEFrame f)
            {
                UEPropRef pr = _pr ??= PropRefAt(f, Tok, ((Tok.InstanceVariableToken)Tok).Object);
                if (pr.PropId < 0 || string.IsNullOrEmpty(pr.Name)) return InstanceVariableEval(it, f, Tok).Value;
                UEObject ctx = f.Context;
                if (ctx is null) return InstanceVariableEval(it, f, Tok).Value;
                UEProps props = ctx.Props;
                UEPropLayout lay = props.Layout;
                if (!ReferenceEquals(lay, _lay)) { _slot = lay.SlotForProp(pr.PropId); _lay = lay; }
                object val = props.GetSlot(_slot);
                if (val is null && pr.Special != UEPropRef.None) return InstanceVariableEval(it, f, Tok).Value;
                return val;
            }
            internal override UELValueRef LEval(UEInterpreter it, UEFrame f) => it.InstanceLValue(f, Tok);
        }
        // BoolVariableToken (value and lvalue are the child's) and SkipToken (the child's value).
        sealed class PassNode : Node
        {
            internal Node C;
            internal override UEEvalResult Exec(UEInterpreter it, UEFrame f) => ChildR(C, it, f);
            internal override object Eval(UEInterpreter it, UEFrame f) => Child(C, it, f);
            internal override UELValueRef LEval(UEInterpreter it, UEFrame f) => ChildL(C, it, f);
        }
        sealed class CastNode : Node
        {
            internal UELib.Tokens.CastToken Op; internal Node C;
            internal override UEEvalResult Exec(UEInterpreter it, UEFrame f) => new UEEvalResult { Value = Eval(it, f) };
            internal override object Eval(UEInterpreter it, UEFrame f) => PrimitiveCast(Op, Child(C, it, f), f);
        }
        // && / || (Lhs, Rhs): NativeFunctionEval's short-circuit branch. Any other native (P): the handler's steps with the
        // token's index and name taken once.
        sealed class NativeNode : Node
        {
            internal ArgPlan P; internal Node Lhs, Rhs; internal int Idx; internal string Name;
            internal override UEEvalResult Exec(UEInterpreter it, UEFrame f)
            {
                if (P is null) return NativeFunctionEval(it, f, Tok, null, Lhs, Rhs);
                NativeSite site = it.NativeSiteAt(f, Tok, Idx);
                var (args, outRefs) = site is null
                    ? CollectArgsWithOuts(it, f, UEClassRegistry.Shared.FindByNativeIndex(Idx), Name ?? "?", P)
                    : CollectArgsWithOuts(it, f, site.Pd, site.IsNative, Name ?? "?", P);
                return NativeCall(it, f, Idx, Name, site, args, outRefs);
            }
        }
        sealed class FinalNode : Node
        {
            internal ArgPlan P;
            internal override UEEvalResult Exec(UEInterpreter it, UEFrame f) => FinalFunctionEval(it, f, Tok, P);
        }
        sealed class VirtualNode : Node
        {
            internal ArgPlan P; internal string Name;
            internal override UEEvalResult Exec(UEInterpreter it, UEFrame f) => CallVirtual(it, f, f.Context, Name, Tok, P);
        }
        sealed class GlobalNode : Node
        {
            internal ArgPlan P;
            internal override UEEvalResult Exec(UEInterpreter it, UEFrame f) => GlobalFunctionEval(it, f, Tok, P);
        }
        sealed class ContextNode : Node
        {
            internal Node A, B;
            internal override UEEvalResult Exec(UEInterpreter it, UEFrame f) => ContextEval(it, f, Tok, A, B);
            internal override UELValueRef LEval(UEInterpreter it, UEFrame f) => it.ContextLValue(f, Tok, A, B);
        }
        sealed class StructMemberNode : Node
        {
            internal Node A;
            internal override UEEvalResult Exec(UEInterpreter it, UEFrame f) => StructMemberEval(it, f, Tok, A);
            internal override UELValueRef LEval(UEInterpreter it, UEFrame f) => it.StructMemberLValue(f, Tok, A);
        }
        sealed class LetNode : Node
        {
            internal Node A, B;
            internal override UEEvalResult Exec(UEInterpreter it, UEFrame f) => LetEval(it, f, Tok, A, B);
        }
        sealed class JumpIfNotNode : Node
        {
            internal Node A;
            internal override UEEvalResult Exec(UEInterpreter it, UEFrame f) => JumpIfNotEval(it, f, Tok, A);
        }
        sealed class ReturnNode : Node
        {
            internal Node A;
            internal override UEEvalResult Exec(UEInterpreter it, UEFrame f) => ReturnEval(it, f, Tok, A);
        }

        // The tree of one stream for this interpreter: a node per token (null: DebugInfo, EndFunctionParms, no handler, no
        // known extent); the dedicated nodes go into the stream's handler slots. Called once per stream and interpreter.
        void BuildPlans(List<Tok.Token> toks, StreamSlots slots)
        {
            var b = new TreeBuilder(this, toks);
            for (int i = 0; i < toks.Count; i++) b.Build(i);
            for (int i = 0; i < toks.Count; i++)
            {
                Node n = b.Nodes[i];
                if (n is null || n is HNode) continue;
                slots.Handlers[i] = (it, f, t) => n.Exec(it, f);
            }
            slots.Roots = b.Nodes;
        }

        sealed class TreeBuilder
        {
            readonly UEInterpreter _it;
            readonly List<Tok.Token> _t;
            internal readonly Node[] Nodes;
            readonly bool[] _done;
            readonly Dictionary<int, int> _byPos;
            readonly int _scriptEnd;
            internal TreeBuilder(UEInterpreter it, List<Tok.Token> toks)
            {
                _it = it; _t = toks; Nodes = new Node[toks.Count]; _done = new bool[toks.Count];
                _byPos = new Dictionary<int, int>(toks.Count);
                for (int i = 0; i < toks.Count; i++) _byPos.TryAdd(toks[i].Position, i);
                _scriptEnd = toks.Count > 0 ? toks[^1].Position + toks[^1].Size : 0;
            }
            int SkipDebug(int j)
            {
                while (j < _t.Count && KindOf(_t[j]) == TokenKind.DebugInfo) j++;
                return j;
            }
            // The index after the token's subtree by its serialized size; -1 when that is not a token start.
            int SizeEnd(int i)
            {
                int end = _t[i].Position + _t[i].Size;
                if (_t[i].Size <= 0) return -1;
                if (_byPos.TryGetValue(end, out int j) && j > i) return j;
                return end == _scriptEnd ? _t.Count : -1;
            }
            // The child read at cursor j (DebugInfo skipped), its Pre set; null: not compiled.
            Node ChildAt(int j)
            {
                int k = SkipDebug(j);
                if (k >= _t.Count) return null;
                Node c = Build(k);
                if (c is not null) c.Pre = j;
                return c;
            }
            ArgPlan Args(int j)
            {
                var args = new List<Node>();
                while (true)
                {
                    int k = SkipDebug(j);
                    if (k >= _t.Count) return null;
                    if (KindOf(_t[k]) == TokenKind.EndFunctionParms)
                        return new ArgPlan { S = _t, Args = args.ToArray(), EndPre = j, End = k + 1 };
                    Node a = ChildAt(j);
                    if (a is null) return null;
                    args.Add(a);
                    j = a.End;
                }
            }
            internal Node Build(int i)
            {
                if (_done[i]) return Nodes[i];
                _done[i] = true;
                Tok.Token t = _t[i];
                Type ty = t.GetType();
                TokenKind kind = KindOf(t);
                if (kind is TokenKind.DebugInfo or TokenKind.EndFunctionParms) return null;
                if (!_it._handlers.TryGetValue(ty, out UETokenHandler h)) return null;
                Node n = null;
                if (ty == typeof(Tok.LocalVariableToken)) n = new LocalNode { End = i + 1, HasL = true };
                else if (ty == typeof(Tok.InstanceVariableToken)) n = new InstanceNode { End = i + 1, HasL = true };
                else if (ty == typeof(Tok.BoolVariableToken) || ty == typeof(Tok.SkipToken))
                {
                    if (ChildAt(i + 1) is { } c) n = new PassNode { C = c, End = c.End, HasL = ty == typeof(Tok.BoolVariableToken) };
                }
                else if (ty == typeof(Tok.PrimitiveCastToken) || ty == typeof(Tok.PrimitiveInlineCastToken) || ty == typeof(Tok.PrimitiveShiftedCastToken))
                {
                    if (ChildAt(i + 1) is { } c) n = new CastNode { C = c, End = c.End, Op = ((Tok.PrimitiveCastToken)t).CastOpCode };
                }
                else if (ty == typeof(Tok.NativeFunctionToken))
                {
                    int idx = ((Tok.NativeFunctionToken)t).NativeItem?.ByteToken ?? 0;
                    if (idx == 130 || idx == 132)
                    {
                        // && / ||: <A> EX_Skip(<B>) EndFunctionParms (EvalShortCircuit reads them by the cursor).
                        if (ChildAt(i + 1) is { } l && ChildAt(l.End) is { } r && SkipDebug(r.End) is int e && e < _t.Count
                            && KindOf(_t[e]) == TokenKind.EndFunctionParms)
                            n = new NativeNode { Lhs = l, Rhs = r, End = e + 1 };
                    }
                    else if (Args(i + 1) is { } p) n = new NativeNode { P = p, End = p.End, Idx = idx, Name = ((Tok.NativeFunctionToken)t).NativeItem?.Name };
                }
                else if (ty == typeof(Tok.FinalFunctionToken)) { if (Args(i + 1) is { } p) n = new FinalNode { P = p, End = p.End }; }
                else if (ty == typeof(Tok.VirtualFunctionToken))
                {
                    if (Args(i + 1) is { } p) n = new VirtualNode { P = p, End = p.End, Name = ((Tok.VirtualFunctionToken)t).FunctionName.ToString() };
                }
                else if (ty == typeof(Tok.GlobalFunctionToken)) { if (Args(i + 1) is { } p) n = new GlobalNode { P = p, End = p.End }; }
                else if (ty == typeof(Tok.ContextToken))
                {
                    if (ChildAt(i + 1) is { } a && ChildAt(a.End) is { } c) n = new ContextNode { A = a, B = c, End = c.End, HasL = true };
                }
                else if (ty == typeof(Tok.StructMemberToken))
                {
                    if (ChildAt(i + 1) is { } a) n = new StructMemberNode { A = a, End = a.End, HasL = true };
                }
                else if (ty == typeof(Tok.LetToken) || ty == typeof(Tok.LetBoolToken))
                {
                    // HP3 `Array.Length = N` is LetEval's own branch (NextIsArrayLength): left to the handler.
                    int l0 = SkipDebug(i + 1);
                    if (l0 < _t.Count && _t[l0] is not Tok.DynamicArrayLengthToken
                        && ChildAt(i + 1) is { } a && ChildAt(a.End) is { } c)
                        n = new LetNode { A = a, B = c, End = c.End };
                }
                else if (ty == typeof(Tok.JumpIfNotToken)) { if (ChildAt(i + 1) is { } a) n = new JumpIfNotNode { A = a, End = a.End }; }
                else if (ty == typeof(Tok.ReturnToken)) { if (ChildAt(i + 1) is { } a) n = new ReturnNode { A = a, End = a.End }; }
                if (n is null)
                {
                    int end = SizeEnd(i);
                    if (end < 0) return null;
                    n = new HNode { End = end };
                }
                n.S = _t; n.Tok = t; n.H = h; n.Index = i; n.Pre = i;
                n.Skipped = kind is TokenKind.Nothing or TokenKind.EmptyParm;
                Nodes[i] = n;
                return n;
            }
        }
    }
}
