// States and labels: RestoreStateFrame, EnterState/GotoStateCore, GotoLabel and label maps, the
// state super chain, probing, and event/global function lookup. Fields live in UEInterpreter.cs.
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
        // ── State machine ────────────────────────────────────────────────
        // GotoState is documented at its body below, per UObject::GotoState
        // (Core.dll.c:58247). The body starts only when the actor's next Tick
        // drives StateFrame.
        // State frame FROM A SAVE (UELevelRuntime.SaveGame): built the same way as
        // in EnterState (Func/Tokens/OffsetToIndex/ProbeMask), but without
        // BeginState/EndState events and without resetting position — Cursor, the
        // latent wait and variables come from the file. stateName/ownerClassName name the CODE node (FStateFrame.Node);
        // the state node (StateNode = CurrentStateName) is a separate saved field the caller has already restored —
        // UObject::Serialize writes Node (+0x4) and StateNode (+0x1c) separately (Core.dll.c:14441-14442), and a
        // frame running a super-state label (ResolveStateLabel) has Node != StateNode.
        internal void RestoreStateFrame(UEObject obj, string stateName, string ownerClassName, int cursor, ulong probeMask,
            LatentRunState latent, float sleepTimeLeft, Dictionary<string, object> variables, bool cursorIsCodeOffset = false)
        {
            // The state owner is the class whose code was running (see UELevelRuntime.SaveGame):
            // look up the state among THIS class's own fields.
            UState state = null;
            UClass owner = string.IsNullOrEmpty(ownerClassName) ? null : UEClassRegistry.Shared.Find(ownerClassName);
            if (owner is not null)
                foreach (var st in owner.EnumerateFields<UState>())
                    if (st is not UClass && string.Equals(st.Name?.ToString(), stateName, StringComparison.OrdinalIgnoreCase))
                    { state = st; break; }
            state ??= FindState(obj.Class, stateName)
                ?? throw new System.IO.InvalidDataException(
                    $"RestoreStateFrame: {obj.Class?.Name} has no state {stateName} (owner {ownerClassName})");
            var sf = new UEFrame { Object = obj, Context = obj, Func = state };
            sf.Tokens = LoadTokens(state);
            sf.OffsetToIndex = OffsetMapFor(sf.Tokens);
            // Save format 3: the bytecode offset of the token (-1 = past the last one), not the port's token index.
            if (cursorIsCodeOffset)
                cursor = cursor == -1 ? sf.Tokens.Count
                    : sf.OffsetToIndex.TryGetValue(cursor, out int idx) ? idx
                    : throw new System.IO.InvalidDataException(
                        $"RestoreStateFrame: code offset {cursor} is not a token start in state {stateName}");
            if (cursor < 0 || cursor > sf.Tokens.Count)
                throw new System.IO.InvalidDataException(
                    $"RestoreStateFrame: position {cursor} outside the code of state {stateName} ({sf.Tokens.Count} tokens)");
            sf.Cursor = cursor;
            sf.ProbeMask = probeMask;
            sf.LatentState = latent;
            sf.SleepTimeLeft = sleepTimeLeft;
            sf.ResetVariables();
            if (variables is not null)
                foreach (var kv in variables) sf.Variables[kv.Key] = kv.Value;
            obj.StateFrame = sf;
        }

        // Full "state + label" transition for C# callers (frontends, probes):
        // UObject::GotoState, then GotoLabel on success — exactly like
        // execGotoState, but without its skip for the same name.
        public void EnterState(UEObject obj, string stateName, string label)
        {
            if (GotoStateCore(obj, stateName, label) == GotoStateResult.Success)
                GotoLabel(obj, label);
        }

        public enum GotoStateResult { NotFound = 0, Success = 1, Preempted = 2 }

        // Original: Core.dll ?GotoState@UObject@@UAE?AW4EGotoState@@VFName@@@Z [HP3 0x101283e0] (same logic plus LastStateName)
        // UObject::GotoState (Core.dll.c:58247-58388):
        //   * LatentAction = 0 at entry, Code = NULL after EndState — state code does
        //     not run until the caller sets a label (GotoLabel);
        //   * EndState/BeginState go through ProcessEvent (vtbl+0x10) with its gates;
        //   * "same state" compares NAMES (FName), not nodes: the frame's node
        //     may be an ancestor state a label led to;
        //   * EndState — only if IsProbing(EndState) under the OLD mask and not
        //     inside a running EndState (RF 0x2000); if the object changed state
        //     during EndState (RF 0x1000), the outer transition is preempted (2);
        //   * the probe mask is always recomputed: (Class|State)&Ignore;
        //   * BeginState — on a name change and IsProbing(BeginState) under the NEW
        //     mask; a nested state change again preempts (2);
        //   * success sets RF 0x1000; state not found — node = class, 0.
        public GotoStateResult GotoStateCore(UEObject obj, string stateName, string label = null)
        {
            if (obj?.Class == null) return GotoStateResult.NotFound;

            // "Auto" → the class's auto-state: UObject::GotoState (Core.dll.c:58247)
            // with name == _Names[0x68] takes the first UState with StateFlags & 2
            // while iterating the class fields (TFieldIterator). That field IS the new
            // node (Core.dll.c:58310 `pUVar10 = pUStack_24`, [HP3 Core 0x10128495] `mov edi, eax`):
            // it is not looked up again by name, so an ancestor's auto state wins over a
            // same-named state of the class that is not marked auto.
            UState newState = string.Equals(stateName, "Auto", StringComparison.OrdinalIgnoreCase) ? FindAutoState(obj.Class)
                            : string.IsNullOrEmpty(stateName) ? null
                            : FindState(obj.Class, stateName);
            string oldStateName = obj.CurrentStateName;
            string newStateName = newState?.Name?.ToString();
            bool changing = !string.Equals(oldStateName, newStateName, StringComparison.OrdinalIgnoreCase);

            UEFrame sf = obj.StateFrame;
            if (sf == null)
                sf = obj.StateFrame = new UEFrame { Object = obj, Context = obj };
            // LatentAction = 0 at ENTRY, before EndState (0x10131bf7 `mov [eax+0x28], edi`,
            // Core.dll.c:58290): EndState already sees no latent (StopWaiting reads it).
            // Stop is the port's Code = NULL, not a latent — it is left alone.
            if (sf.LatentState != LatentRunState.Stop) sf.LatentState = LatentRunState.Continue;

            if (HP1.Core.UETrace.Enabled)
                HP1.Core.UETrace.Log(
                    $"goto_state actor={obj.GetProp(PK.Name)} class={obj.Class?.Name}"
                    + $" from={oldStateName ?? "None"} to={newState?.Name?.ToString() ?? "None"}"
                    + $" label={(string.IsNullOrEmpty(label) ? "None" : label)} changing={changing}");

            // Route log: a state change is the main visible sign that a route
            // participant progressed. The dedup key includes BOTH ends of the
            // transition, otherwise Walking->Falling and Falling->Walking of one
            // pawn would collapse into one line and lose direction.
            if (HP1.Core.UEPlaythroughLog.Enabled && changing)
            {
                string who = obj.GetProp(PK.Name)?.ToString() ?? obj.Class?.Name?.ToString() ?? "?";
                string to = newState?.Name?.ToString() ?? "None";
                HP1.Core.UEPlaythroughLog.Note("state", $"{who}:{oldStateName}->{to}",
                    $"{who}({obj.Class?.Name}) {oldStateName ?? "None"} -> {to}"
                    + (string.IsNullOrEmpty(label) ? "" : $" label={label}"));
                // A CHECKPOINT IS AN ACTION, NOT INITIALIZATION. Entering the auto
                // state from None (e.g. `None -> NormalTrigger` of SpellLearnTrigger0
                // at tick 0) is actor bootstrap and would falsely claim route progress,
                // so the marker requires a non-empty previous state.
                if (!string.IsNullOrEmpty(oldStateName))
                    HP1.Core.UEPlaythroughLog.MarkIfCheckpoint(who, $"state {oldStateName}->{to}");
            }

            if (!string.IsNullOrEmpty(oldStateName) && changing
                && IsProbing(obj, "EndState") && !obj.InEndState)
            {
                obj.StateChangedFlag = false;
                obj.InEndState = true;
                // Dispatched via vtbl+0x10 = ProcessEvent (0x10131cdd): the AActor
                // (bBegunPlay) and UObject (IsProbing, !IsPendingKill) gates apply —
                // the one owner of those gates is UELifecycle.CallEvent.
                UELifecycle.CallEvent(this, obj, "EndState");
                obj.InEndState = false;
                if (obj.StateChangedFlag) return GotoStateResult.Preempted;
            }

            obj.CurrentStateName = newStateName;
            obj.StateNode = newState;
            sf.ProbeMask = UEProbe.MaskFor(obj.Class, newState);
            sf.Func = newState;
            sf.Tokens = newState is null ? null : LoadTokens(newState);
            sf.OffsetToIndex = newState is null ? null : OffsetMapFor(sf.Tokens);
            sf.ResetVariables();
            sf.LatentState = LatentRunState.Stop;          // Code = NULL
            sf.Cursor = sf.Tokens?.Count ?? 0;
            // HP3 only: Object.LastStateName takes the state left, after BeginState and unless that preempted, also when
            // the new state is None or the same one (`mov [esi+0x28], edx` at [HP3 Core 0x101285c8]).
            bool hp3 = UEGameProfile.Current.Game == UEEdition.Game.HP3;
            if (newState == null)
            {
                if (hp3) obj.SetProp("LastStateName", new UEName(oldStateName ?? "None"));
                return GotoStateResult.NotFound;
            }

            if (changing && IsProbing(obj, "BeginState"))
            {
                obj.StateChangedFlag = false;
                UELifecycle.CallEvent(this, obj, "BeginState");   // ProcessEvent, 0x10131d73
                if (obj.StateChangedFlag) return GotoStateResult.Preempted;
            }
            if (hp3) obj.SetProp("LastStateName", new UEName(oldStateName ?? "None"));
            obj.StateChangedFlag = true;
            return GotoStateResult.Success;
        }

        // UObject::GotoLabel: LatentAction = 0; label None/empty — 'Begin';
        // not found — Code = NULL (frame halts).
        public bool GotoLabel(UEObject obj, string label)
        {
            UEFrame sf = obj?.StateFrame;
            if (sf?.Func == null || sf.Tokens == null) return false;
            int start = ResolveStateLabel(sf, label);
            if (start < 0)
            {
                sf.LatentState = LatentRunState.Stop;
                sf.Cursor = sf.Tokens.Count;
                return false;
            }
            sf.Cursor = start;
            sf.LatentState = LatentRunState.Continue;
            return true;
        }



        // UObject::GotoLabel (Core.dll.c:45497): LatentAction = 0; walks StateNode
        // → SuperField over LabelTable; miss or None → Code = NULL. The None → Begin
        // substitution comes from execGotoState (Core.dll.c:33347, _Names[0x20]),
        // so callers (GotoState and EnterState) own it here, while the opcode
        // goto 'X' handles None itself (Stop, GotoLabelToken). Returns -1 when the
        // label is missing, and then LatentState = Stop: a state with NO "Begin" label (e.g. Mover's
        // TriggerToggle, whose only labels are Open:/Close:) runs NO latent code
        // on entry; it idles until a function (Trigger) jumps to a label.
        // Returns -1 to signal "no entry point" so RunStateBody stops the frame
        // instead of falling through to statement 0 (which opened every door at load).
        int ResolveStateLabel(UEFrame frame, string label)
        {
            string target = (string.IsNullOrEmpty(label)
                          || string.Equals(label, "None", StringComparison.OrdinalIgnoreCase))
                ? "Begin" : label;
            // UObject::GotoLabel (Core 0x10131e08..0x10131e3c): walk from StateNode
            // (the most-derived state with the current name — FindState, as for
            // state function lookup) along SuperField: this covers both `extends`
            // and the same-named ancestor state (the compiler puts it in Super).
            // The code node (frame.Func) may already be an ancestor after a prior
            // transition — the search still starts at StateNode. Found in another
            // node — the frame switches to that node's code.
            var obj = frame.Object;
            UState node = StateNodeOf(obj) ?? frame.Func as UState;
            for (UState st = node; st != null; st = CanonicalSuperState(st))
            {
                var pm = GetLabelMap(st);
                if (pm == null || !pm.TryGetValue(target, out int ppos)) continue;
                if (!ReferenceEquals(st, frame.Func))
                {
                    frame.Func = st;
                    frame.Tokens = LoadTokens(st);
                    frame.OffsetToIndex = OffsetMapFor(frame.Tokens);
                }
                if (frame.OffsetToIndex.TryGetValue(ppos, out int pidx)) return pidx;
            }
            return -1;   // label not found in the chain → Frame::GotoLabel sets LatentState = Stop
        }

        static Dictionary<string, int> GetLabelMap(UStruct node)
        {
            if (node == null) return null;
            if (_labelCache.TryGetValue(node, out var cached)) return cached;

            var map = new Dictionary<string, int>(UEPropNameComparer.Instance);
            var bcm = node.ByteCodeManager;
            if (bcm != null)
            {
                if (_labelsField == null)
                    _labelsField = bcm.GetType().GetField("_Labels",
                        System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                if (_labelsField?.GetValue(bcm) is System.Collections.IEnumerable labels)
                    foreach (var e in labels)
                    {
                        if (_labelNameField == null) {
                            _labelNameField = e.GetType().GetField("Name");
                            _labelPosField  = e.GetType().GetField("Position");
                        }
                        string nm = _labelNameField?.GetValue(e) as string;
                        int pos = (_labelPosField?.GetValue(e) as int?) ?? -1;
                        if (!string.IsNullOrEmpty(nm) && pos >= 0
                         && !string.Equals(nm, "None", StringComparison.OrdinalIgnoreCase))
                            map[nm] = pos;
                    }
            }
            _labelCache[node] = map;
            return map;
        }

        // HP1's packages re-export base classes as empty IMPORT STUBS — e.g.
        // HarryPotter.BaseCam and Tut1.baseChar each have 0 children and a
        // null Super. UELib links a subclass's Super to that local stub rather
        // than to the real export (HPBase.BaseCam, 32 functions), so the
        // inheritance chain dead-ends at every package boundary. CanonicalSuper
        // redirects a stub super to the registered export of the same name
        // (the version that actually carries the script content), stitching
        // the chain back together. This is load-bearing for ALL cross-package
        // method/state resolution, not just cameras.
        // Forwarding shims to the Core registry (HP1.Core.UEClassRegistry),
        // which now OWNS class-chain resolution. Kept static so the 130+
        // existing call sites are unchanged.
        public static UClass CanonicalSuper(UClass c)
            => UEClassRegistry.Shared.CanonicalSuper(c);

        // Declaring class of a property from a bytecode token (UProperty.Outer; for
        // a property from another package this is an import stub — same name).
        static string PropDeclClass(UObject prop) => UEObject.PropDeclClassName(prop);
        static UEPropRef[] PropRefsFor(List<Tok.Token> toks)
        {
            UEPropRef[] arr;
            lock (_propRefs)
            {
                if (!_propRefs.TryGetValue(toks, out arr))
                    _propRefs[toks] = arr = new UEPropRef[toks.Count];
            }
            return arr;
        }
        internal static UEPropRef PropRefAt(UEFrame frame, Tok.Token tok, UObject prop)
        {
            int idx = frame.Cursor - 1;
            var arr = frame.PropRefs;
            if (arr is null) frame.PropRefs = arr = PropRefsFor(frame.Tokens);
            if ((uint)idx < (uint)arr.Length)
            {
                var r = System.Threading.Volatile.Read(ref arr[idx]);
                if (r is not null && ReferenceEquals(r.Tok, tok)) return r;
                r = new UEPropRef(tok, prop);
                if (ReferenceEquals(frame.Tokens[idx], tok)) System.Threading.Volatile.Write(ref arr[idx], r);
                return r;
            }
            return new UEPropRef(tok, prop);
        }

        // UObject::IsProbing (Core.dll.c:40251). True if the name is OUTSIDE the
        // probe range (the 0xc4/0x105 comparison precedes any mask work) OR the
        // object has no state frame; otherwise the frame's mask bit.
        //
        // This is where UnrealScript `ignores` lives: a dormant Inventory has no
        // Touch stub function — only a cleared bit in the state's IgnoreMask,
        // and the original does not deliver Touch to it at all.
        public static bool IsProbing(UEObject obj, string eventName)
            => IsProbing(obj, UEProbe.TryBit(eventName, out int bit), bit);
        // The same with the name's UEProbe.TryBit answer (inRange, bit) taken by the caller.
        internal static bool IsProbing(UEObject obj, bool inRange, int bit)
        {
            if (!inRange) return true;
            UEFrame sf = obj?.StateFrame;
            if (sf is null) return true;
            return (sf.ProbeMask & (1UL << bit)) != 0;
        }

        // UObject::IsA — true if cls or any ancestor matches targetName
        // (case-insensitive). Name-based IsA — UObject::execIsA (native 303,
        // Core.dll.c:44651): FName comparison along the SuperField chain. DynamicCast/MetaCast go by
        // class identity (IsChildOfClass). Owned by the Core registry.
        public static bool ClassIsA(UClass cls, string targetName)
            => UEClassRegistry.Shared.ClassIsA(cls, targetName);

        // A state's SuperField (UState::Link, Core.dll.c:45270) in canonical
        // form. Super may be an import stub — a class state from ANOTHER package
        // without Children (Harry.PlayerWalking -> Engine
        // PlayerPawn.PlayerWalking), so the same-named state declared in the
        // canonical owner class is taken.
        // Port (CPU only, 2026-12-21 perf/hp3-script): the answer per state while the class catalogue is the same (the
        // registry and its Generation; ForgetReleasedClasses clears it too), once the owner class and the fields walked are
        // deserialized. The walk is a pure function of the state and the catalogue, but each call re-read the owner class
        // from the package file (UELib Load has no "already loaded" test) and scanned its fields: every GotoState label walk
        // (ResolveStateLabel) and every FindEventFunction miss of an actor in a state paid that per hop. The first call per
        // state still makes the BeginDeserializing call.
        UState CanonicalSuperState(UState st)
        {
            if (st is null) return null;
            UEClassRegistry reg = UEClassRegistry.Shared;
            if (!ReferenceEquals(_superStateReg, reg) || _superStateGen != reg.Generation)
            { _superState.Clear(); _superStateReg = reg; _superStateGen = reg.Generation; }
            if (_superState.TryGetValue(st, out UState known)) return known;
            UState r = CanonicalSuperStateWalk(st, out bool final);
            if (final) _superState[st] = r;
            return r;
        }
        readonly Dictionary<UState, UState> _superState = new(UERefComparer<UState>.Instance);
        UEClassRegistry _superStateReg; int _superStateGen = -1;

        UState CanonicalSuperStateWalk(UState st, out bool final)
        {
            final = true;
            if (st?.Super is not UState sup || sup is UClass) return null;
            string owner = (sup.Outer as UClass)?.Name ?? sup.Outer?.Name?.ToString();
            UClass canon = owner is null ? null : UEClassRegistry.Shared.Find(owner);
            if (canon != null)
            {
                try { canon.BeginDeserializing(); } catch { }
                final = (canon.DeserializationState & UObject.ObjectState.Deserialized) != 0;
                string supName = sup.Name?.ToString();
                foreach (var f in canon.EnumerateFields<UField>())
                {
                    if ((f.DeserializationState & UObject.ObjectState.Deserialized) == 0) final = false;
                    if (f is UState s && s is not UClass && string.Equals(s.Name?.ToString(), supName,
                                                                          StringComparison.OrdinalIgnoreCase))
                        return s;
                }
            }
            return sup;
        }

        // Walk the class hierarchy for a state by name.
        // FStateFrame::StateNode (+0x1c) of an object in a state; null when it has none (the node is then the class).
        public UState StateNodeOf(UEObject obj)
        {
            if (obj is null || string.IsNullOrEmpty(obj.CurrentStateName)) return null;
            if (obj.StateNode is { } n && string.Equals(n.Name?.ToString(), obj.CurrentStateName, StringComparison.OrdinalIgnoreCase)) return n;
            return FindState(obj.Class, obj.CurrentStateName);
        }

        // Memoised like FindEventFunction (a pure function of (class, name); the walk on a miss is unchanged): an object whose
        // StateNode is not its CurrentStateName's (a restored save sets the name only) walked the hierarchy on every event.
        public UState FindState(UClass cls, string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            var key = new EventFnKey(cls, null, name);
            if (_stateCache.TryGetValue(key, out UState cached)) return cached;
            UState result = null;
            for (var c = cls; c != null && result is null; c = CanonicalSuper(c))
                foreach (var st in c.EnumerateFields<UState>())
                {
                    if (st is UClass) continue;
                    if (string.Equals(st.Name?.ToString(), name, StringComparison.OrdinalIgnoreCase))
                    { result = st; break; }
                }
            _stateCache[key] = result;
            return result;
        }

        // Find the class's auto-state (StateFlag.Auto, bit 0x2 in the UE1
        // state flags bitfield).
        public UState FindAutoState(UClass cls)
        {
            for (var c = cls; c != null; c = CanonicalSuper(c))
                foreach (var st in c.EnumerateFields<UState>())
                {
                    if (st is UClass) continue;
                    if (((uint)st.StateFlags & 0x2) != 0) return st;
                }
            return null;
        }

        // UObject::FindObjectField (Core.dll.c:64356): the state node's VfHash
        // (unless Global), then the class VfHash — state-first priority, then
        // the class hierarchy. Used by Bump/Touch/Tick/PostBeginPlay dispatch.
        //
        // MEMOIZATION: resolution is a pure function of (class, state name, event
        // name); the walk on a miss is unchanged byte for byte. Without the cache
        // the walk ran on EVERY dispatch (85% of tick cost on Tut1b, HP1_TICK_PROF).
        // The class registry is filled only at bootstrap (all GetOrLoadPackage
        // calls are startup calls), so the cache never goes stale.
        // The cache key compares strings case-insensitively WITHOUT
        // ToLowerInvariant, so no strings are allocated per call.
        readonly struct EventFnKey : IEquatable<EventFnKey>
        {
            public readonly UClass Cls; public readonly UState State; public readonly string Name;
            public EventFnKey(UClass cls, UState state, string name) { Cls = cls; State = state; Name = name; }
            public bool Equals(EventFnKey o) => ReferenceEquals(Cls, o.Cls)
                && ReferenceEquals(State, o.State)
                && string.Equals(Name, o.Name, StringComparison.OrdinalIgnoreCase);
            public override bool Equals(object o) => o is EventFnKey k && Equals(k);
            public override int GetHashCode() => HashCode.Combine(
                System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(Cls),
                System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(State),
                StringComparer.OrdinalIgnoreCase.GetHashCode(Name));
        }

        public UFunction FindEventFunction(UEObject obj, string name)
        {
            if (obj?.Class == null || string.IsNullOrEmpty(name)) return null;

            UState stateNode = StateNodeOf(obj);
            int h = (System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(obj.Class) * 31
                     + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(stateNode)) * 31
                    + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(name);
            ref EventFnHit m = ref _eventFnMemo[h & (EventFnMemoSize - 1)];
            if (m.Cls is not null && ReferenceEquals(m.Cls, obj.Class) && ReferenceEquals(m.State, stateNode) && ReferenceEquals(m.Name, name)) return m.Fn;
            var key = new EventFnKey(obj.Class, stateNode, name);
            if (_eventFnCache.TryGetValue(key, out UFunction cached))
            {
                m = new EventFnHit { Cls = obj.Class, State = stateNode, Name = name, Fn = cached };
                return cached;
            }
            UFunction result = null;

            // Shipped UObject::FindObjectField (Core.dll.c:64356) searches the
            // state node's VfHash, and UState::Link (45270) builds it as a COPY of
            // the SuperField (+0x28) hash plus its own functions. A state's
            // SuperField is both an explicit `extends` (QuidPlayer.BEATER extends
            // Fly) and the same-named parent-class state (Harry.PlayerWalking ->
            // PlayerPawn.PlayerWalking). So the walk follows the state Super chain,
            // not only same-named class states: otherwise inherited
            // Fly.BeginState was not found for BEATER/Chaser.
            for (UState st = stateNode; st != null && result is null; st = CanonicalSuperState(st))
                result = DeclaredFunction(st, name);

            if (result is null)
                for (var c = obj.Class; c != null && result is null; c = CanonicalSuper(c))
                    result = DeclaredFunction(c, name);
            _eventFnCache[key] = result;
            m = new EventFnHit { Cls = obj.Class, State = stateNode, Name = name, Fn = result };
            return result;
        }

        // The first function declared directly in a struct (its Children, in field order) whose name equals `name`
        // case-insensitively: what one level of the FindEventFunction / FindGlobalFunction walks returns. Port (CPU only,
        // 2026-12-21 perf/hp3-script): the struct's functions by name, indexed once per struct instead of a field walk per
        // (class, state, name) miss - a first `foreach AllActors(class'Actor', A) A.OnLumosOn()` walked ~200 000 fields
        // (190 class/state chains). First-declared wins, as the walk's break. Kept only when the struct and every field in
        // its chain are deserialized (NextField final); otherwise the walk, every time, as before.
        UFunction DeclaredFunction(UStruct s, string name)
        {
            if (!_declaredFns.TryGetValue(s, out var byName))
            {
                bool final = (s.DeserializationState & UObject.ObjectState.Deserialized) != 0;
                byName = new Dictionary<string, UFunction>(StringComparer.OrdinalIgnoreCase);
                foreach (UField f in s.EnumerateFields<UField>())
                {
                    if ((f.DeserializationState & UObject.ObjectState.Deserialized) == 0) final = false;
                    if (f is UFunction fn && fn.Name?.ToString() is string n) byName.TryAdd(n, fn);
                }
                if (final) _declaredFns[s] = byName;
            }
            return byName.TryGetValue(name, out UFunction r) ? r : null;
        }
        readonly Dictionary<UStruct, Dictionary<string, UFunction>> _declaredFns = new(UERefComparer<UStruct>.Instance);

        // FindEventFunction for the virtual call token being handled (frame.Cursor - 1): the site's last answer while the
        // target's class and state node are the ones it was found for (the token's name is fixed), else the lookup.
        internal UFunction FindEventFunctionAt(UEFrame frame, Tok.Token tok, UEObject obj, string name)
        {
            VirtualSite[] sites = frame.VirtualSites;
            int i = frame.Cursor - 1;
            if (obj?.Class == null || sites is null || !ReferenceEquals(frame.HandlerOwner, this) || (uint)i >= (uint)sites.Length
                || !ReferenceEquals(frame.Tokens[i], tok)) return FindEventFunction(obj, name);
            UState stateNode = StateNodeOf(obj);
            VirtualSite s = sites[i];
            if (s is not null && ReferenceEquals(s.Cls, obj.Class) && ReferenceEquals(s.State, stateNode) && s.Epoch == _fnMemoEpoch)
                return s.Fn;
            UFunction fn = FindEventFunction(obj, name);
            if (s is null) sites[i] = s = new VirtualSite();
            s.Cls = obj.Class; s.State = stateNode; s.Fn = fn; s.Epoch = _fnMemoEpoch;
            return fn;
        }

        // Port (CPU only): direct-mapped memo in front of _eventFnCache by reference identity of the class, the state node
        // (_eventFnCache's key) and the event name literal: equal references are equal keys, so a hit is the dictionary's
        // answer without hashing the name. Cleared with _eventFnCache (ForgetReleasedClasses).
        struct EventFnHit { public UClass Cls; public UState State; public string Name; public UFunction Fn; }
        const int EventFnMemoSize = 4096;
        readonly EventFnHit[] _eventFnMemo = new EventFnHit[EventFnMemoSize];

        // FindObjectField(name, Global=1) (Core.dll.c:64356): only the class
        // VfHash (`global.Foo()`). Like FindEventFunction but SKIPS state functions:
        // searches only class-level member functions down the hierarchy, so a
        // state's Tick override can call `global.Tick()` to run the base
        // (non-state) implementation.
        // Memoised like FindEventFunction (same key type, empty state: the class hierarchy only): a pure
        // function of (class, name), the walk on a miss is unchanged. The walk (EnumerateFields type tests + a
        // string compare per field, every class up the chain) ran on every `global.Foo()` call.
        public UFunction FindGlobalFunction(UEObject obj, string name)
        {
            if (obj?.Class == null || string.IsNullOrEmpty(name)) return null;
            var key = new EventFnKey(obj.Class, null, name);
            if (_globalFnCache.TryGetValue(key, out UFunction cached)) return cached;
            UFunction result = null;
            for (var c = obj.Class; c != null && result is null; c = CanonicalSuper(c))
                result = DeclaredFunction(c, name);
            _globalFnCache[key] = result;
            return result;
        }
    }
}
