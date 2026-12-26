// UnrealScript VM.
//
// Runtime object model (UEObject), execution frame (UEFrame), and the
// interpreter (UEInterpreter). Token handlers are verified against the exec*
// bodies of Core.dll HP1 1.53. Bytecode parsing is UELib
// (UELib/Core/Tokens/*.cs). The source of truth is the original binaries and scripts.
//
// Behaviour is documented at the handlers below; Location/Rotation
// reads through the frontend hook are at InstanceVariableToken.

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


    public delegate UEVal UETokenHandler(UEInterpreter interp, UEFrame frame, Tok.Token tok);

    public partial class UEInterpreter
    {
        // The frontend's native table (UENatives / HeadlessNatives). Assigned
        // at bootstrap (UEScriptRuntime ctor / headless smoke): registration
        // and every handler body live with the frontend, the Core only
        // resolves by index/name and reports unknowns.
        public IUENativeRegistry Natives;
        // HP3: the level this interpreter ran was left (UEHp3Map.Release; its name). Read only by the poison check
        // (HP1.Core.UELevelRelease): a call into it after the release is a use of a level that is gone.
        internal string ReleasedLevel;

        // The Core-owned ULevel.Actors list: the world's
        // actor set in its ORIGINAL stable order, filled by the level loader.
        // Frame building enumerates THIS — never a frontend scene graph (a
        // Core actor without a frontend proxy must still be in the frame,
        // and scene order is not the authoritative actor order).
        public System.Collections.Generic.List<UEObject> LevelActors;

        // In the headless core a compiled call that resolves to
        // NOTHING (no state/class function, no registered native) or a token
        // with no handler must STOP the scenario — logging and returning null would hide
        // missing subtitles/warnings.
        // UEGameEngine.Boot sets true; false only for fixtures that build the interpreter by hand.
        public bool ThrowOnMissingScript;
        // Diagnostics-only: native-dispatch coverage hook (headless native log and test fixtures
        // proving which native ran; null in a normal run).
        public static System.Action<string> NativeCoverageHook;


        // execIterator (Core.dll.c:33534) is empty in shipped: the loop lives in the
        // iterator native itself. Port-specific form: the native (AllActors etc.)
        // builds an iterator and parks it here, IteratorToken moves it to the
        // frame's iterator stack. Also here — the loop variable lvalue (an
        // out-param), taken while collecting the native's arguments: in shipped
        // its address is GPropAddr inside the native.
        public UEIterator PendingIterator;
        public UELValueRef PendingIteratorLoopVar;
        public List<UELValueRef?> PendingIteratorOutRefs;
        // Log of actors created by SpawnActor (one ref per spawn). The AllActors
        // walk does NOT read it (it uses the live Actors list, as execAllActors
        // 0x1040d847, UELevelRuntime.VisibilityNatives.cs). In HP1.Core the log
        // is only written and cleared (test fixtures read it).
        //
        // ONE LOG PER WORLD. Shipped keeps two live levels — the game level and the
        // resident Entry (UGameEngine::Init, Engine.dll.c:38221-38243), and each one's
        // spawns go to ITS OWN ULevel::Actors. While the Entry world runs, the log is
        // swapped for its own (UELevelRuntime.InEntryWorld), otherwise Entry's
        // GameInfo/Mutator/GRI would leak into the game map's iterations and registries.
        public List<UEObject> SpawnLog => ActiveSpawnLog ?? _spawnLogMain;
        readonly List<UEObject> _spawnLogMain = new();
        internal List<UEObject> ActiveSpawnLog;

        // UClass::ClassUnique — the MakeUniqueObjectName counter (Core.dll.c:41313).
        // It lives ON THE CLASS, and classes survive map changes, so the counter is
        // session state, not level state: the live 1.53 original on all 39 maps
        // gives GameInfo1/Mutator1/GameReplicationInfo1 (the zeros went to Entry).
        public readonly Dictionary<UClass, int> ClassUnique = new(ClassIdentity.Instance);
        // UParticleListPriv's ClassUnique: a native-only class (no UClass in the registry), session state as above.
        internal int ParticleListPrivUnique;
        // Object names in the Transient package — the outer of `new` without Outer
        // (UObject::execNew -> GetTransientPackage, Core.dll.c:25126-25128):
        // StaticFindObject(NULL, Transient, name) in MakeUniqueObjectName.
        // The port has no garbage collection, so names are never released.
        internal readonly HashSet<string> TransientObjectNames = new(StringComparer.OrdinalIgnoreCase);
        internal readonly System.Runtime.CompilerServices.ConditionalWeakTable<UEObject, HashSet<string>> _namesInOuter = new();
        internal sealed class ClassIdentity : IEqualityComparer<UClass>
        {
            public static readonly ClassIdentity Instance = new();
            public bool Equals(UClass a, UClass b) => ReferenceEquals(a, b);
            public int GetHashCode(UClass c) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(c);
        }
        // Dedup for the per-frame "Accessed None" diagnostic: UE1 logs Accessed None and
        // continues, and faithful unguarded reads (e.g. BaseCam.CheckPosition's debug-string
        // PossibleVictim.Name with a clear view) repeat every frame. Log each site once.
        static readonly HashSet<string> _loggedAccessedNone = new();
        // Counts execContext / execClassContext steps on None (GProperty = GPropAddr = NULL, the member skipped). A static
        // array element reads it around its array operand: a None context there leaves execArrayElement no property.
        internal int ContextNoneSteps;

        // Player singleton as a VM object. HP1 reads `PlayerHarry` bare (a baseHarry
        // instance var) from many classes; UE1 assigns it at runtime, which we never
        // run, so the InstanceVariableToken handler falls back to this. Set by
        // HP1PlayerHarryBridge (thin bridge UEObject: BridgeMethods + myHUD prop).
        public UEObject PlayerHarry;

        // DEBUG: when set (from execute_script), TickPawnMove + HP1UE1Physics.TickWalkingSubstep
        // log their internals for THIS one pawn only (so a stuck NPC can be traced without spam).
        public UEObject DebugWalkTarget;

        // The world LevelInfo — what UE1's engine assigns to every actor's `Level`
        // property at load. We never run that, so a bare `Level` read resolves here
        // (see InstanceVariableToken). Bootstrapped lazily with the minimal world the
        // VM bytecode expects to exist: LevelInfo(NetMode=NM_Standalone).Game =
        // GameInfo(Difficulty=1).BaseMutator = Mutator. This is the FAITHFUL fix for
        // Actor.PreBeginPlay's relevance cull — Engine.Actor.PreBeginPlay does
        //   if(!bGameRelevant && Level.NetMode!=NM_Client && !Level.Game.IsRelevant(self)) Destroy();
        // With a real Level.Game, GameInfo.IsRelevant (run through the VM) returns
        // true for placed SP actors (bSinglePlayer/bDifficulty* default true,
        // Mutator.CheckReplacement returns true) → the branch is false → no spurious
        // self-destruct. We instantiate these as bare VM objects (no GameObject):
        // IsRelevant only reads props + calls Mutator methods, never Spawns.
        UEObject _levelInfo;
        public UEObject GetLevelInfo()
        {
            if (_levelInfo != null) return _levelInfo;
            var rt = UEClassRegistry.Shared;
            var liClass = rt.Find("LevelInfo");
            if (liClass == null) return null;           // Engine not loaded — give up
            _levelInfo = new UEObject { Class = liClass, Interp = this };
            _levelInfo.LoadDefaults();
            _levelInfo.Props.Put("NetMode", (byte)0);       // ENetMode.NM_Standalone
            _levelInfo.Props.Put("Level", _levelInfo);       // LevelInfo.Level == self
            var giClass = rt.Find("GameInfo");
            if (giClass != null)
            {
                var gi = new UEObject { Class = giClass, Interp = this };
                gi.LoadDefaults();                        // Difficulty=1, MutatorClass=Mutator
                gi.Props.Put("Level", _levelInfo);           // GameInfo.IsRelevant reads Level.NetMode
                var mutClass = rt.Find("Mutator");
                if (mutClass != null)
                {
                    var mut = new UEObject { Class = mutClass, Interp = this };
                    mut.LoadDefaults();
                    mut.Props.Put("Level", _levelInfo);
                    gi.Props.Put("BaseMutator", mut);        // GameInfo normally Spawns this in InitGame
                }
                _levelInfo.Props.Put("Game", gi);
            }
            return _levelInfo;
        }

        // ── LIFECYCLE OF THE SINGLE LevelInfo ───────────────────────────────
        //
        // In shipped there is ONE LevelInfo and it is ULevel::Actors(0): `GetLevelInfo()`
        // in the decompile is Actors(0), guarded by
        // `Actors(0)->IsA(ALevelInfo::StaticClass())` (UnLevel.h:0xf7-0xf8).
        //
        // The object GetLevelInfo() above creates is a pre-world STUB: before the
        // map is read there is no level yet, but pre-world code (class
        // registration, GameInfo.IsRelevant) already needs one. Once the map is
        // loaded the stub must give way to the real actor, otherwise TWO
        // LevelInfos live in the world and any identity-based "is this the world?"
        // check fails (e.g. APawn::Mount rejecting ALL wall hits).
        //
        // A transaction, not an assignment: binding carries over what the stub
        // accumulated and the map does not serialize, zeroes time exactly where
        // shipped does, and fixes back-references. Release is mandatory on world
        // teardown — otherwise the next map would take the previous LevelInfo as
        // bootstrap and drag its Game along.
        // The world's ULevel for Actor.XLevel: one object per world LevelInfo (new map — new ULevel).
        // The port does not model ULevel fields in it — nothing reads them (see the XLevel read above).
        UEObject _xLevel, _xLevelOf;
        public UEObject XLevel
        {
            get
            {
                UEObject li = GetLevelInfo();
                if (!ReferenceEquals(li, _xLevelOf))
                {
                    _xLevelOf = li;
                    // Engine.Level is a native class without an export in Engine.u; the witness is the map's import (export MyLevel).
                    _xLevel = new UEObject
                    {
                        Class = UEClassRegistry.Shared?.Find("Level") ?? UEClassRegistry.Shared?.FindImportedClass("Level")
                        ?? throw new InvalidOperationException("Actor.XLevel: class Engine.Level is absent (neither export nor import)"),
                        Interp = this
                    };
                }
                return _xLevel;
            }
        }

        public void BindWorldLevelInfo(UEObject placed)
        {
            if (placed is null || ReferenceEquals(placed, _levelInfo)) return;
            UEObject stub = _levelInfo;
            if (stub is not null)
            {
                // The map does not serialize the net mode, and pre-world code has already read it.
                if (placed.GetProp(PK.NetMode) is null && stub.GetProp(PK.NetMode) is not null)
                    placed.Props.Put("NetMode", stub.GetProp(PK.NetMode));
                // Game is carried over UNCONDITIONALLY: on a placed LevelInfo this field
                // is serialized by the map and means nothing before InitGame, while
                // pre-world code already holds a reference to the stub GameInfo.
                // The real GameInfo registers itself here (BootstrapPlayWorld).
                if (stub.GetProp(PK.Game) is not null)
                    placed.Props.Put("Game", stub.GetProp(PK.Game));
            }
            // TimeSeconds=0 — shipped does this in LoadMap (Engine.dll.c:247341),
            // BEFORE the InitExecution pass over all actors (247376-247381). On a
            // placed LevelInfo the field is SERIALIZED by the map (Tut1: 118.3 s —
            // how long the level lived in the editor), and without zeroing the world
            // would start at a foreign time. The load-time prime of steady-state
            // emitters (ParticleFxInitExecution) is gated on this same zero.
            placed.Props.Put("TimeSeconds", 0f);
            placed.Props.Put("Level", placed);               // LevelInfo.Level == self
            if (placed.GetProp(PK.Game) is UEObject game)
            {
                game.Props.Put("Level", placed);
                if (game.GetProp(PK.BaseMutator) is UEObject mutator)
                    mutator.Props.Put("Level", placed);
            }
            _levelInfo = placed;
        }

        // World teardown. The next GetLevelInfo() builds a FRESH stub instead of
        // returning the torn-down map's level.
        //
        // Release BY OWNERSHIP: the tearing-down world releases the level only if
        // the interpreter holds EXACTLY it. Otherwise tearing down one world would
        // take identity from another — and not only in fixtures: any code that
        // brings up a second UELevelRuntime must be able to tear it down without
        // touching the current one.
        //
        // NULL MEANS "I BOUND NOTHING", NOT "I OWN EVERYTHING". If null cleared ANY
        // active level, tearing down an empty or failed foreign world would take
        // identity from the current one — exactly what this method must forbid.
        // Whoever bound nothing has nothing to release.
        public void ReleaseWorldLevelInfo(UEObject owned)
        {
            if (owned is not null && ReferenceEquals(_levelInfo, owned)) _levelInfo = null;
        }

        // Restoring an identity snapshot (harness isolation): put the level back
        // as is, without the binding transaction.
        public void RestoreWorldLevelInfo(UEObject level) => _levelInfo = level;

        // Identity without side effects: GetLevelInfo() builds a stub, while world
        // switching needs to know what is there NOW (including "nothing").
        public UEObject PeekLevelInfo() => _levelInfo;

        readonly Dictionary<Type, UETokenHandler> _handlers = new();

        public UEInterpreter()
        {
            RegisterTokenHandlers();
        }

        // A render-resource ref (UELib Texture UObject or UEResourceRef) used as a
        // member-access context needs USize/VSize readable — the HUD sizes its tiles
        // from Tex.USize/VSize. Resolve the ref to a Texture2D and cache a proxy
        // UEObject exposing USize/VSize. Returns null if the ref isn't a resolvable
        // texture (non-texture object refs fall through to the Accessed-None path).
        //
        // ONE PROXY PER TEXTURE OBJECT, keyed by the resolved export itself (physical package file + export
        // index), never by the leaf name: 94 leaf names in the shipped install name textures of DIFFERENT size
        // (Engine.MedFont.Texture1 256x128 vs HPBase.HugeInkFont.Texture1 256x64, GenFX.LensFlar.flare4 64x64 vs
        // HP_FX.Particles.flare4 128x128 — measured over 127 packages). Misses are not cached: an
        // unresolvable reference throws every time. `_proxyByRef`/`_proxyByRefSpelling` only skip re-resolving
        // the SAME reference (object or exact spelling) once it has a hit.
        static readonly Dictionary<string, UEObject> _texProxies = new(StringComparer.OrdinalIgnoreCase);   // file names: as the catalogue
        static readonly Dictionary<object, UEObject> _proxyByRef = new(ReferenceEqualityComparer.Instance);
        static readonly Dictionary<string, UEObject> _proxyByRefSpelling = new(StringComparer.Ordinal);

        static readonly Dictionary<string, UELib.UnrealPackage> _resourcePackagesByPath =
            new(StringComparer.OrdinalIgnoreCase);

        // Shared arg-collection loop for FunctionToken descendants. Consumes
        // sub-expressions via EvalNext until the EndFunctionParmsToken marker
        // (UELib FunctionTokens.cs:35-39).
        //
        // For each positional parameter on `targetFn`: if the parameter has
        // PropertyFlag.OutParm, we read the corresponding arg expression as
        // an LValue (capturing where to write back) AND its current value;
        // otherwise we eval as a normal RValue. Shipped UObject::CallFunction
        // (Core.dll.c:7715) records the argument's GPropAddr for a parameter with
        // the OutParm flag (0x100); our streaming model needs the explicit split
        // (lvalue + value).
        //
        // If `targetFn` is null (we don't have a UFunction for the native
        // we're calling), every arg is treated as RValue — the writeback
        // path is simply skipped.
        // ── DECLARATION BEHIND AN IMPORT STUB ────────────────────────────────
        //
        // A cross-package SCRIPT function (e.g. Object.AddEqual_PlanePlane called
        // from Engine.u) arrives in the token as an IMPORT STUB: it has no body, no
        // parameters, no flags. Invoke can resolve the body, but reading the `out`
        // flags from the stub before the call would mean "no out-params": the argument
        // would be collected by value, with no writeback, and `FlashFog += ...`
        // in PlayerPawn.ViewFlash would change only the callee's local copy. Here the
        // stub is resolved to the real declaration by THE SAME rule (canonical
        // DECLARING class chain, name match, body with tokens; a state stub via
        // the same-named state); the result is cached per stub.
        readonly Dictionary<UFunction, UFunction> _stubDecl = new(UERefComparer<UFunction>.Instance);

        static readonly List<UELValueRef?> NoOutRefs = new List<UELValueRef?>(0);
        // Shared boxes of script bool / int / byte values (constants, comparison results): boxes are immutable, and every
        // VM comparison of these types is by value (UEValue.ValueEquals: ReferenceEquals is only a shortcut that gives
        // the same answer). A float or vector box is shared only where the value has no NaN (a literal's ConstBox, an assign
        // operator's result): a shared NaN box would be ReferenceEquals to itself.
        internal static readonly object BoxTrue = true, BoxFalse = false;
        static readonly object[] SmallInts = MakeBoxes(-1, 257, i => i);
        // One box per rotator / vector literal token (VectorConstToken, RotationConstToken), kept in the stream's slots:
        // the token's value is immutable and a box is never written in place, so the shared box always equals a fresh
        // one. Vectors with a NaN component are not shared (see above); the caller passes only shareable values. A
        // token evaluated outside its slot (no slots, or the cursor not right after it) gets a fresh box.
        internal static object ConstBox<T>(UEFrame frame, Tok.Token tok, T value) where T : struct
        {
            object[] boxes = frame.ConstBoxes; int i = frame.Cursor - 1;
            if (boxes is null || (uint)i >= (uint)boxes.Length || !ReferenceEquals(frame.Tokens[i], tok)) return value;
            return boxes[i] ??= value;
        }
        static readonly object[] Bytes = MakeBoxes(0, 256, i => (byte)i);
        static object[] MakeBoxes(int first, int count, Func<int, object> box)
        {
            var a = new object[count];
            for (int i = 0; i < count; i++) a[i] = box(first + i);
            return a;
        }
        internal static object Box(bool b) => b ? BoxTrue : BoxFalse;
        internal static object Box(int v) => (uint)(v + 1) < (uint)SmallInts.Length ? SmallInts[v + 1] : v;
        internal static object Box(byte v) => Bytes[v];
        // Collection list — one per call nesting depth (an argument may itself be
        // a call); returned as an array right away. A new List per call with its
        // array growing would be a notable share of tick garbage.
        readonly List<List<UEVal>> _argLists = new List<List<UEVal>>();
        // Frames, argument arrays and out-ref lists of returned calls (UEVmPool).
        internal readonly UEVmPool Pool = new UEVmPool();
        int _argDepth;

        // Handlers by token index — per function token stream (shared by all its
        // frames in this interpreter). The _handlers table is filled only by the
        // constructor, so the cache never goes stale.
        readonly Dictionary<List<Tok.Token>, StreamSlots> _handlerCache =
            new(UERefComparer<List<Tok.Token>>.Instance);
        sealed class StreamSlots
        {
            public readonly UETokenHandler[] Handlers; public readonly NativeSite[] Natives; public readonly object[] Consts;
            public readonly VirtualSite[] Virtuals;
            public Node[] Roots;   // the compiled tree's node by token index (UEInterpreter.Plan.cs); null: none
            public StreamSlots(int n) { Handlers = new UETokenHandler[n]; Natives = new NativeSite[n]; Consts = new object[n]; Virtuals = new VirtualSite[n]; }
        }

        // A native call token's lookups, kept per token of a stream (UEFrame.NativeSites): the declaration
        // (UEClassRegistry.FindByNativeIndex), what CollectArgsWithOuts takes from it (the parameter descriptor of its
        // declaration, whether that is native) and the handler (GetByIndex, else GetByName). Each part is taken again
        // when what it was read from moved: the catalogue (registry identity and Generation) or this interpreter's
        // function memo (_fnMemoEpoch) for the declaration part, checked before the arguments as the lookup was; the
        // native tables (registry identity and UENativesCore.RegistrationVersion) for the handler, checked after the
        // arguments as the lookup was. A null handler is not kept (the lookup runs again, then the loud unknown).
        // A virtual call token's last FindEventFunction answer (UEFrame.VirtualSites): the function for (Class, StateNode) of
        // the target and the token's name, kept while this interpreter's function memo is current (_fnMemoEpoch, which
        // ForgetReleasedClasses moves together with clearing the FindEventFunction caches). An entry is immutable.
        // One object per token, written again when the target changes (allocation only; an interpreter runs on one thread).
        internal sealed class VirtualSite { public UClass Cls; public UState State; public UFunction Fn; public int Epoch; }
        internal sealed class NativeSite
        {
            internal UEClassRegistry Reg; internal int Gen, Epoch; internal ParamDesc Pd; internal bool IsNative;
            internal UENativesCore Nat; internal int NatVersion; internal UENativeFn Cb;
        }
        int _fnMemoEpoch;
        static readonly Dictionary<List<Tok.Token>, TokenKind[]> _tokenKinds = new(UERefComparer<List<Tok.Token>>.Instance);

        // Read the next token in the stream as an LValue (storage location)
        // rather than its current value. Used by LetToken/LetBoolToken to
        // resolve the LHS. In shipped the lvalue is GPropAddr/GProperty, set by the
        // variable tokens (execLocalVariable / execInstanceVariable /
        // execBoolVariable) and consumed by execLet/execLetBool; we recover the
        // same information by peeking the token type and extracting its
        // name/owner.
        // AllowValueLocalStructWrites: the flag is only saved/set/restored in
        // Invoke; nothing in the tree reads it to change struct member writes.
        public bool AllowValueLocalStructWrites;

        // UObject::CallFunction (Core.dll.c:7715): locals are zeroed, arguments
        // are written to parameters, the body is ProcessInternal (or a native),
        // then out-params are copied back starting from the LAST. Here — out locals
        // are copied into args[]; the caller-side LValue writeback happens in the
        // FinalFunction/NativeFunction handlers using outRefs we recorded
        // during CollectArgsWithOuts.
        // Observation hook FOR FIXTURES ONLY — at the FUNCTION CALL level, not the
        // engine event level. Production never sets it.
        //
        // WHY SEPARATE FROM UELifecycle.EventProbe (measured, not assumed):
        // `TriggerEvent` is neither an engine event nor a native but a SCRIPT
        // function (`foreach AllActors(...) A.Trigger(Other, Instig)`), so its
        // target arrives here, in Invoke, and never reaches CallEvent. A hook on
        // CallEvent is blind to that whole class of calls (a KidPath2 fixture
        // counted zero spawner triggers with two pawns actually spawned).
        public static Action<UEObject, UFunction, object[]> CallProbe;

        // Diagnostic-only (HP1_TRACE=1): trace trigger-chain calls. Read-only,
        // no simulation effect; disabled builds pay one bool check in Invoke.
        private static void TraceWatchedCall(UEObject obj, UFunction fn, object[] args)
        {
            string name = fn.Name?.ToString();
            if (name == null) return;
            bool interpolateTo = name.Equals("InterpolateTo", StringComparison.OrdinalIgnoreCase);
            if (!interpolateTo
                && !name.Equals("Trigger", StringComparison.OrdinalIgnoreCase)
                && !name.Equals("UnTrigger", StringComparison.OrdinalIgnoreCase)
                && !name.Equals("TriggerEvent", StringComparison.OrdinalIgnoreCase)) return;
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < args.Length; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(args[i] is UEObject u
                    ? (u.GetProp(PK.Name)?.ToString() ?? u.Class?.Name ?? "obj")
                    : (args[i]?.ToString() ?? "None"));
            }
            string keys = interpolateTo
                ? $" keynum={obj?.GetProp(PK.KeyNum)} prevkeynum={obj?.GetProp(PK.PrevKeyNum)}"
                : "";
            HP1.Core.UETrace.Log(
                $"call={name}"
                + $" target={obj?.GetProp(PK.Name)} class={obj?.Class?.Name}"
                + $" state={obj?.CurrentStateName ?? "None"}{keys} args=[{sb}]");
        }

        // ROUTE LOG: NAMES TAKEN FROM .uc, NOT INVENTED.
        //
        // Each name below is declared in the game scripts and lies on the mandatory
        // Tut1/Tut1b route: the cutscene (CutScene.uc), its actor commands
        // (baseChar/baseHarry Cut*), lesson HUD commands (baseHud), granting and
        // selecting a spell (baseWand), a line (theNarrator.FindDialog), house
        // points and the level transition itself (baseConsole.ChangeLevel — CUT_CHANGELEVEL=14).
        //
        // WHY A LIST, NOT "ALL CALLS". A level playthrough is millions of calls; a
        // log that writes everything answers "what did the frame do", while the
        // question is "how far did the route get".
        static readonly System.Collections.Generic.Dictionary<string, string> RouteCalls =
            new(UEPropNameComparer.Instance)
            {
                ["StartPlaying"] = "cutscene",
                ["FinishPlaying"] = "cutscene",
                ["CutSkip"] = "cutscene",
                ["CutCue"] = "cutscene",
                ["Reset"] = "cutscene",
                ["CutCapture"] = "cutact",
                ["CutRelease"] = "cutact",
                ["CutMoveTo"] = "cutact",
                ["CutTurnTo"] = "cutact",
                ["CutAnimate"] = "cutact",
                ["CutDoTalk"] = "cutact",
                ["ShowPopup"] = "hud",
                ["DestroyPopup"] = "hud",
                ["StartCountdown"] = "hud",
                ["StopCountdown"] = "hud",
                ["ReceiveIconMessage"] = "hud",
                ["addSpell"] = "spell",
                ["SelectSpell"] = "spell",
                ["FindDialog"] = "dialog",
                // A cutscene line is delivered NOT by FindDialog but by DeliverDialog:
                // CutScene.uc case 20 (CUT_TALK) and case 6 (CUT_SAY) call
                // `theNarrator.DeliverDialog(var1)` and take the delay until the
                // next action FROM IT. Without this name "zero dialogs" in the log
                // would mean a probe gap, not a silent game.
                ["DeliverDialog"] = "dialog",
                ["CutDoTalk"] = "cutact",
                ["AddHousePoints"] = "score",
                ["ChangeLevel"] = "travel",
                ["TriggerNext"] = "lesson",
                // Original camera bootstrap: Harry.PostBeginPlay calls
                // ViewClass(BaseCam,true) and makeCamTarget() (Harry.uc:1238-1239).
                // Observing them distinguishes "the port does not run them" from
                // "runs them while the bridge duplicates".
                // Camera mode and its entry: BaseCam picks stationary or moving
                // mode by the DIFFERENCE of player positions, and "not standing
                // still" requires a non-zero difference on ALL THREE axes
                // (BaseCam.uc, operator 181 = NotEqual_FloatFloat). On a flat
                // floor the vertical difference is zero — so a walking player
                // counts as standing. The observation prints both the mode and the
                // exact position, because the breadcrumb trail rounds to integers
                // and `dz` cannot be proven from it.
                ["GeneralStationaryModeCamera"] = "cammode",
                ["GeneralMoveModeCamera"] = "cammode",
                ["makeCamTarget"] = "camboot",
                ["ViewClass"] = "camboot",
                ["PostBeginPlay"] = "lifecycle",
                ["PreBeginPlay"] = "lifecycle",
                ["Trigger"] = "trigger",
                ["UnTrigger"] = "trigger",
                ["TriggerEvent"] = "trigger",
                ["InterpolateTo"] = "mover",
            };

        private static void NoteRouteCall(UEObject obj, UFunction fn, object[] args)
        {
            string name = fn.Name?.ToString();
            if (name == null || !RouteCalls.TryGetValue(name, out string kind)) return;
            // `Reset` is a name not only the cutscene carries (e.g.
            // `Reset on=HeadlessCanvas(Canvas)`); the function name does NOT
            // prove the owner, so the object type is checked.
            if (kind == "cutscene" && !ClassIsA(obj?.Class, "CutScene")) return;
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < args.Length; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(args[i] is UEObject u
                    ? (u.GetProp(PK.Name)?.ToString() ?? u.Class?.Name?.ToString() ?? "obj")
                    : (args[i]?.ToString() ?? "None"));
            }
            string self = obj?.GetProp(PK.Name)?.ToString() ?? obj?.Class?.Name?.ToString() ?? "?";
            string line = $"{name} on={self}({obj?.Class?.Name}) args=[{sb}]";
            if (kind == "cammode" && obj?.GetProp(PK.P) is UEObject camP)
            {
                var pl = AsVector3(camP.GetProp(PK.Location));
                // Print THE VERY DIFFERENCE the source compares:
                // `HarrysPreviousPosition - P.Location`, per component. Otherwise
                // one would subtract neighbouring log lines, which the repeat cap
                // collapses — and which component breaks `&&` would stay a guess.
                var prev = AsVector3(obj.GetProp(PK.HarrysPreviousPosition));
                var camLoc = AsVector3(obj.GetProp(PK.Location));
                var track = AsVector3(obj.GetProp(PK.TrackingPoint));
                line += $" bStationary={ToBool(camP.GetProp(PK.bStationary))}"
                      + $" dif=({prev.x - pl.x:F4},{prev.y - pl.y:F4},{prev.z - pl.z:F4})"
                      // Pinning terms: the camera teleports to
                      // Location + TrackingPoint (SetLocation, step <= 300*dt).
                      // A small TrackingPoint with a moving player means the
                      // target is considered where the camera already is; a large
                      // one with a stationary camera means SetLocation itself refuses.
                      + $" cam=({camLoc.x:F1},{camLoc.y:F1},{camLoc.z:F1})"
                      + $" track=({track.x:F3},{track.y:F3},{track.z:F3})"
                      + $" |track|={track.magnitude:F3}";
            }
            // travel NEVER collapses: it is the end of the route.
            if (kind == "travel") HP1.Core.UEPlaythroughLog.Always(kind, line);
            // THE DEDUP KEY INCLUDES THE FIRST ARGUMENT, AND THIS MATTERS.
            //
            // For cues and triggers the identity IS the argument: `CutCue(DumEnter)`
            // and `CutCue(DumbTalkOnWalk)` are different events of one cutscene.
            // Keyed by `name:actor`, all cues would collapse into a few lines and
            // the chain of lines could not be reconstructed from the log.
            string first = args.Length > 0
                ? (args[0] is UEObject a0
                    ? (a0.GetProp(PK.Name)?.ToString() ?? a0.Class?.Name?.ToString() ?? "obj")
                    : (args[0]?.ToString() ?? "None"))
                : "";
            HP1.Core.UEPlaythroughLog.Note(kind, $"{name}:{self}:{first}", line);
            HP1.Core.UEPlaythroughLog.MarkIfCheckpoint(self, name);
        }

        // Original body of a function replaced by the port (UEPortScriptOverrides) —
        // re-entry with this flag runs the bytecode without the override. The flag covers only that one entry: Invoke
        // clears it, so the same function called again from inside the original body (UWindowWindow.PaintClients paints
        // its children with PaintClients) is overridden for those calls too (InvokePortOverride's finally restores it).
        [ThreadStatic] static UFunction _portBypass;

        // The override closure lives in its own method: inside Invoke the capture
        // (obj, fn, args) would be allocated on EVERY call.
        object InvokePortOverride(UEObject obj, UFunction fn, object[] args, UEPortScriptOverrides.Handler portBody)
            => portBody(this, obj, args, () =>
            {
                UFunction prev = _portBypass;
                _portBypass = fn;
                try { return Invoke(obj, fn, args); }
                finally { _portBypass = prev; }
            });

        // Shipped probe check — IsProbing in UObject::ProcessInternal (Core.dll.c:21624)
        // before ANY script body, including an explicit script call
        // `A.Trigger(...)` (Core 0x101431df, disasm); the mask bit is
        // FStateFrame.ProbeMask, edited by natives Disable/Enable (execDisable
        // Core.dll.c:31010, execEnable :54226). The check sits in Invoke before
        // Run. (Example: Engine.Inventory.Sleeping has no Touch stub at all,
        // only a cleared IgnoreMask bit.) There are no other checks: shipped stores
        // the disable only in the mask (D-20); there is no separate name-based disable map.
        // The object form (engine code calling script: events, fixtures): the arguments as tagged values in a pooled array,
        // InvokeV, and each argument the call changed (an out parameter, a native's write) stored back as an object.
        public object Invoke(UEObject obj, UFunction fn, params object[] args)
        {
            if (fn == null) return null;
            args ??= Array.Empty<object>();
            if (UEVmPool.Verify) UEVmPool.CheckArgs(args);
            int n = args.Length;
            UEVal[] vals = Pool.RentVals(n);
            for (int i = 0; i < n; i++) vals[i] = UEVal.FromObject(args[i]);
            UEVal ret = InvokeV(obj, fn, vals, args);
            for (int i = 0; i < n; i++)
                if (!vals[i].Same(UEVal.FromObject(args[i]))) args[i] = vals[i].ToObject();
            Pool.ReleaseVals(vals);
            return ret.ToObject();
        }

        // objArgs: the caller's object array when the call came through the object form (the diagnostics and a port
        // override read it instead of a copy); null for a bytecode call.
        public UEVal InvokeV(UEObject obj, UFunction fn, UEVal[] args, object[] objArgs = null)
        {
            if (fn == null) return default;
            if (HP1.Core.UELevelRelease.Poison && ReleasedLevel is not null) HP1.Core.UELevelRelease.Used(ReleasedLevel, $"script call {obj?.Class?.Name}.{fn.Name}");
            using var perfCall = UEHp3Perf.EnterD2(UEHp3Perf.Phase.ScCall);   // HP3_PERF_DETAIL=2: the call's own set-up
            if (UEVmPool.Verify) UEVmPool.CheckArgs(args);
            if (HP1.Core.UETrace.Enabled) TraceWatchedCall(obj, fn, objArgs ?? ObjectsOf(args));
            if (HP1.Core.UEPlaythroughLog.Enabled) NoteRouteCall(obj, fn, objArgs ?? ObjectsOf(args));
            CallProbe?.Invoke(obj, fn, objArgs ?? ObjectsOf(args));
            // Empty body (bare `return;`) — execution has no effects: no property
            // writes, no out-params (none to write), no RNG. All dispatch semantics
            // (trace, probe hooks) already ran above, so no frame/locals/token loop
            // is built. Reason: HP1 Actor.uc defines an EMPTY event Tick dispatched
            // to every actor every tick (2147 on Lev_Tut1b); without the fast path
            // an empty call cost ~6 µs of interpreter overhead (HP1_TICK_PROF).
            // Zero tokens never get here: that is an import stub with its own
            // fallback path below.
            FnMemo memo = MemoOf(fn);
            CallPlan plan = memo.Plan(fn);
            if (!plan.IsNative && memo.IsEmptyBody(fn))
            {
                UEHp3Perf.AddD(UEHp3Perf.Count.EmptyCall);
                return default;
            }
            if (ReferenceEquals(_portBypass, fn)) _portBypass = null;
            else if (memo.PortOverride(fn) is { } portBody)
            {
                // A port override takes objects (and its `original` re-enters the object form with the same array): the
                // arguments as objects, then whatever it left in the array back into the call's values.
                object[] oa = objArgs ?? ObjectsOf(args);
                object oret = InvokePortOverride(obj, fn, oa, portBody);
                for (int i = 0; i < args.Length; i++) args[i] = UEVal.FromObject(oa[i]);
                return UEVal.FromObject(oret);
            }
            if (!plan.IsNative && memo.RefGuard(this, fn) is { } guard && RefGuardFails(guard, memo, fn, plan, obj, args)) return default;
            // Pooled (UEVmPool): released below only on the two normal returns (native body, script body); the
            // stub/import paths and exceptions leave the frame to the GC.
            var frame = Pool.RentFrame(obj, fn);
            frame.LayoutFunc = fn; frame.LayoutHint = plan.Layout;
            BindParams(frame, plan, args);

            // Native fast path — UObject::CallFunction (Core.dll.c:7715): iNative
            // != 0 → Func(Stack, Result) bypassing ProcessInternal (no probe gate).
            // Native callbacks mutate args[] directly for out params (in shipped —
            // the write goes through GPropAddr inside the native).
            if (plan.IsNative)
            {
                int idx = fn.NativeToken;
                var cb = idx > 0
                       ? Natives.FnByIndex(idx)
                       : Natives.FnByName(fn.Name?.ToString());
                if (cb == null)
                {
                    Natives.OnUnknownNative(idx, fn.Name?.ToString(),
                        $"{frame.Object?.Class?.Name}.{fn.Name}");
                    return default;
                }
                NativeCoverageHook?.Invoke(fn.Name?.ToString());
                UEHp3Perf.AddD(UEHp3Perf.Count.NativeCall);
                UEVal nret;
                using (UEHp3Perf.EnterD2(UEHp3Perf.Phase.ScNative)) using (UEHp3Perf.NoteCall(UEHp3Perf.Table.Native, fn)) nret = cb(this, frame, args);
                Pool.ReleaseFrame(frame);
                return nret;
            }

            // Bytecode path.
            frame.Tokens = memo.Tokens(fn);
            // Import-stub native fallback. A native function referenced across
            // packages (e.g. Object.DynamicLoadObject called from UWindow.u) can be
            // resolved to an IMPORT-STUB UFunction that lost its Native flag — so the
            // native fast-path above skipped it and we arrive here with an empty
            // body. If a native is registered under this name, dispatch to it. (A
            // real script function always has tokens, so this only catches stubs.)
            if (frame.Tokens.Count == 0)
            {
                // ── VM-13: DECLARATION BEFORE NATIVE-BY-NAME ─────────────────
                //
                // The shipped linker binds an import to the REAL export of the same
                // FName in the declaring class (ULinkerLoad::CreateImport), not to
                // "anything with that name". So the stub is first resolved to its
                // declaration: a script with a body runs as script, a native runs by
                // its index (by name only for a native without an index). A by-name
                // native lookup first would hijack shipped scripts with matching names:
                // Object.VSize2D (static final, body `A.Z=0; return VSize(A)`; imported
                // by HPBase/HarryPotter/Hog2/Hub2/Hub5) would go to Pair(271) — HP1 has
                // no index 271; UWindowWindow.TextSize/GetEntryLevel (imports in
                // HPMenu/HPBase) would go to Canvas.TextSize(470) / PlayerPawn.GetEntryLevel.
                UFunction decl = ResolveStubDeclaration(fn);
                if (!ReferenceEquals(decl, fn))
                {
                    if (!decl.FunctionFlags.HasFlag(UELib.Flags.FunctionFlag.Native))
                    { Pool.ReleaseFrame(frame); return InvokeV(obj, decl, args); }
                    string dname = decl.Name?.ToString();
                    var dcb = decl.NativeToken > 0 ? Natives.FnByIndex(decl.NativeToken) : Natives.FnByName(dname);
                    if (dcb != null) { NativeCoverageHook?.Invoke(dname); return dcb(this, frame, args); }
                    Natives.OnUnknownNative(decl.NativeToken, dname, $"{obj?.Class?.Name}.{dname} (import stub)");
                    return default;
                }
                // Declaration not found at all (declaring class not loaded by the
                // registry): fall back to native by name, otherwise loud.
                var ncb = Natives.FnByName(fn.Name?.ToString());
                if (ncb != null) { NativeCoverageHook?.Invoke(fn.Name?.ToString()); return ncb(this, frame, args); }
                // Cross-package SCRIPT function resolved to an IMPORT STUB (empty
                // body, flags lost) — e.g. Object.Vec called from HPBase bytecode.
                // Previously this ran 0 tokens and silently returned null (every
                // `Vec(d,0,0) >> Rotation` placement in the game collapsed to
                // zero). Re-resolve the real declaration starting at the stub's
                // DECLARING class (canonicalized) — NOT the object's most-derived
                // class: a `super.Tick()` stub re-resolved by dynamic type binds
                // back to the override itself (CutScene.Tick/HPHud.Tick infinite
                // recursion, stack-overflowed the editor).
                // STATE-function stub (fn.Outer is the UState, not the class) —
                // e.g. HPConsole.state UWindow `super.KeyEvent` → HPBase
                // WindowConsole.state UWindow.KeyEvent. Re-resolve via the
                // canonical declaring class, matching the same-named STATE down
                // the super chain first (UnrealScript state inheritance), then
                // that state's function. Starting at the DECLARING class keeps
                // the no-recursion guarantee above.
                if (fn.Outer is UState stubState && !(fn.Outer is UClass))
                {
                    string stName = stubState.Name?.ToString();
                    string ownerName = (stubState.Outer as UClass)?.Name
                                     ?? stubState.Outer?.Name?.ToString();
                    var ownerCanon = UEClassRegistry.Shared.Find(ownerName);
                    if (ownerCanon != null)
                    {
                        try { ownerCanon.BeginDeserializing(); } catch { }
                        string sfName = fn.Name?.ToString();
                        for (var c = ownerCanon; c != null; c = CanonicalSuper(c))
                            foreach (var st in c.EnumerateFields<UState>())
                            {
                                if (st is UClass) continue;
                                if (!string.Equals(st.Name?.ToString(), stName,
                                                   StringComparison.OrdinalIgnoreCase)) continue;
                                foreach (var f in st.EnumerateFields<UFunction>())
                                    if (string.Equals(f.Name?.ToString(), sfName,
                                                      StringComparison.OrdinalIgnoreCase)
                                     && !ReferenceEquals(f, fn) && LoadTokens(f).Count > 0)
                                    { Pool.ReleaseFrame(frame); return InvokeV(obj, f, args); }
                            }
                    }
                }
                string declName = (fn.Outer as UClass)?.Name ?? fn.Outer?.Name?.ToString();
                var declCanon = UEClassRegistry.Shared.Find(declName);
                if (declCanon != null)
                {
                    // UELib materializes a class's Children (functions) lazily —
                    // canonical Core.Object is typically still raw here, making
                    // EnumerateFields empty. Idempotent, cheap after first call.
                    try { declCanon.BeginDeserializing(); } catch { }
                    string fname = fn.Name?.ToString();
                    for (var c = declCanon; c != null; c = CanonicalSuper(c))
                        foreach (var f in c.EnumerateFields<UFunction>())
                            if (string.Equals(f.Name?.ToString(), fname, StringComparison.OrdinalIgnoreCase))
                            {
                                if (!ReferenceEquals(f, fn) && LoadTokens(f).Count > 0)
                                { Pool.ReleaseFrame(frame); return InvokeV(obj, f, args); }
                                // The real declaration is a NATIVE: run its handler
                                // by index; no handler — loud, not an empty
                                // body returning null.
                                if (f.FunctionFlags.HasFlag(UELib.Flags.FunctionFlag.Native))
                                {
                                    var hcb = f.NativeToken > 0 ? Natives.FnByIndex(f.NativeToken) : null;
                                    if (hcb != null) { NativeCoverageHook?.Invoke(fname); return hcb(this, frame, args); }
                                    Natives.OnUnknownNative(f.NativeToken, fname, $"{obj?.Class?.Name}.{fname} (import stub)");
                                    return default;
                                }
                                goto stubUnresolved;
                            }
                }
                // Neither a handler nor a declaration with a body: unresolved import.
                // Measured over 8 maps × 1500 ticks: zero hits; the path is loud.
                Natives.OnUnknownNative(0, fn.Name?.ToString(), $"{obj?.Class?.Name}.{fn.Name} (unresolved import stub, decl={declName})");
                return default;
            stubUnresolved:
                Natives.OnUnknownNative(0, fn.Name?.ToString(), $"{obj?.Class?.Name}.{fn.Name} (import stub resolves to an empty declaration)");
                return default;
            }
            memo.BindStream(this, frame);
            // AllowValueLocalStructWrites below is set for STATIC functions and
            // restored after the body, but the flag has no reader: writing a member
            // of a value struct is always enabled (EvalLValue, StructMemberToken), as
            // in execStructMember.
            // UObject::ProcessInternal (Core 0x101431a0) — BEFORE ANY script body,
            // not only before an event: (1) IsProbing(FriendlyName) (0x101431df) —
            // a function disabled by ignores/Disable does not run on a direct call
            // `A.Trigger(...)`; (2) singular (FunctionFlags & 0x20, 0x101431bc):
            // if bit 0x20 is set in ObjectFlags the body does not run, otherwise it
            // is set for the body's duration. A skip yields a zero result.
            UEObject self = frame.Object;
            if (self is not null && !IsProbing(self, memo.ProbeBit(fn, out int probeBit), probeBit)) { Pool.ReleaseFrame(frame); return default; }
            bool singular = self is not null && plan.Singular;
            if (singular)
            {
                if (self.InSingularFunction) { Pool.ReleaseFrame(frame); return default; }
                self.InSingularFunction = true;
            }
            bool savedGate = AllowValueLocalStructWrites;
            if (plan.IsStatic)
                AllowValueLocalStructWrites = true;
            UEHp3Perf.AddD(UEHp3Perf.Count.ScriptCall);
            try { using (UEHp3Perf.EnterD2(UEHp3Perf.Phase.Script)) using (UEHp3Perf.NoteCall(UEHp3Perf.Table.ScriptCall, fn)) Run(frame); }
            finally
            {
                AllowValueLocalStructWrites = savedGate;
                if (singular) self.InSingularFunction = false;
            }
            // CallFunction (Core.dll.c:7715): after the body, out-params are copied
            // to the argument addresses starting from the LAST. Here — copy any OutParm locals
            // back into the caller's args[] slot so the
            // FinalFunction/NativeFunction handler can write through to the
            // caller's lvalue.
            if (plan.Params.AnyOut) WriteOutParamsBack(frame, plan.Params, args);
            UEVal ret = frame.ReturnV;
            Pool.ReleaseFrame(frame);
            return ret;
        }

        // The arguments as the objects the VM passed before (diagnostics, port overrides, bridge methods).
        internal static object[] ObjectsOf(UEVal[] args)
        {
            var o = new object[args.Length];
            for (int i = 0; i < o.Length; i++) o[i] = args[i].ToObject();
            return o;
        }

        // Out-param post-call writeback (CallFunction, Core.dll.c:7715: copies the
        // local into the argument's GPropAddr; the "from last" order is kept by
        // the calling handler). For each
        // PropertyFlag.Parm | OutParm field on fn, copy callee's local back
        // into the caller's args[] slot. ReturnParm and non-out params are
        // skipped.
        static void WriteOutParamsBack(UEFrame frame, ParamDesc d, UEVal[] args)
        {
            if (args == null || args.Length == 0) return;
            int n = Math.Min(d.Names.Length, args.Length);
            for (int i = 0; i < n; i++)
                if (d.IsOut[i])
                    args[i] = frame.Variables.GetVal(d.KeyIds[i]);
        }

        // The offset map is a pure function of the token LIST (cached per function
        // in ByteCodeManager and immutable after deserialization), so it is built
        // ONCE per function/state, not on every Invoke: building an O(tokens)
        // dictionary per call would be a notable share of hot-script overhead.
        static readonly Dictionary<List<Tok.Token>, Dictionary<int, int>> _offsetMapCache
            = new Dictionary<List<Tok.Token>, Dictionary<int, int>>(UERefComparer<List<Tok.Token>>.Instance);
        static Dictionary<int, int> OffsetMapFor(List<Tok.Token> toks)
        {
            if (!_offsetMapCache.TryGetValue(toks, out var m))
                _offsetMapCache[toks] = m = BuildOffsetMap(toks);
            return m;
        }

        // Build a byte-position → token-index lookup. execJump (Core.dll.c:37072)
        // sets Code = Script + offset; the port stores tokens, so this map translates
        // the offset into a token index (equivalent to the direct address).
        static Dictionary<int, int> BuildOffsetMap(List<Tok.Token> toks)
        {
            var map = new Dictionary<int, int>(toks.Count);
            for (int i = 0; i < toks.Count; i++) map[toks[i].Position] = i;
            return map;
        }

        // Decode the function body via UELib if not already cached. UELib's
        // ByteCodeManager.Deserialize fills DeserializedTokens with the flat
        // pre-order token stream.
        // NoTokens: the one empty stream every body without tokens answers with (a native declaration, an import stub: asked on
        // every call, HP2 Entryhall_hub ~30 000 lists a second). Read only, like the deserialized list the others share.
        static readonly List<Tok.Token> NoTokens = new();
        internal static List<Tok.Token> LoadTokens(UStruct node)
        {
            if (node?.ByteCodeManager == null) return NoTokens;
            if (node.ByteCodeManager.DeserializedTokens == null
             || node.ByteCodeManager.DeserializedTokens.Count == 0)
            {
                node.ByteCodeManager.Deserialize();
                foreach (Tok.Token t in node.ByteCodeManager.DeserializedTokens ?? NoTokens)
                    if (t is Tok.DebugInfoToken d && d.Version != 100)
                        throw new NotSupportedException(
                            $"{node.GetPath()}: DebugInfo token version {d.Version} at {t.Position}: HP2 execDebugInfo "
                            + "[HP2 0x10132fe0] rewinds 5 bytes for a version other than 100 (0x10133014), so the original "
                            + "executes the token again and again; not reproduced");
            }
            return node.ByteCodeManager.DeserializedTokens ?? NoTokens;
        }

        // A "bare return" body: a non-empty token stream consisting entirely of
        // Return/Nothing/terminator. Zero tokens is NOT empty in this sense —
        // that is an import stub with its own fallback route in Invoke.
        // Internal: the hot Tick dispatch site in UELevelRuntime asks this BEFORE
        // building the closure/argument array — an empty tick must cost zero
        // allocations (2147 actors per tick, Lev_Tut1b).
        static readonly Dictionary<UFunction, bool> _emptyBody = new(UERefComparer<UFunction>.Instance);
        internal static bool IsEmptyScriptBody(UFunction fn)
            => fn is not null
               && !fn.FunctionFlags.HasFlag(UELib.Flags.FunctionFlag.Native)
               && IsEmptyBody(fn);
        static bool IsEmptyBody(UFunction fn)
        {
            if (_emptyBody.TryGetValue(fn, out bool cached)) return cached;
            List<Tok.Token> toks = LoadTokens(fn);
            bool empty = toks.Count > 0;
            foreach (Tok.Token t in toks)
            {
                string n = t.GetType().Name;
                if (n != "ReturnToken" && n != "NothingToken"
                    && n != "EndOfScriptToken" && n != "EndFunctionToken")
                { empty = false; break; }
            }
            _emptyBody[fn] = empty;
            return empty;
        }

        // A body that is one `if (<object variable of self> == <parameter>) {...}` and the bare return (HP1 / HP2 Pawn.Killed,
        // called on every pawn of the level for each destroyed pawn: an HP2 card chest makes and destroys 18-98 cards in one
        // tick). While the two references differ the body has one effect, the runaway count of its execJumpIfNot, so no frame is
        // built (as for an empty body). Recognised by the tokens, not by name: a mod's other body runs as script.
        internal sealed class RefGuardBody { public int PropId, Param; }
        static RefGuardBody RefGuardOf(UFunction fn, CallPlan plan)
        {
            if (plan.IsStatic || plan.Singular || plan.Params.AnyOut) return null;
            List<Tok.Token> t = LoadTokens(fn).FindAll(x => x is not Tok.DebugInfoToken);
            if (t.Count < 7 || t[0] is not Tok.JumpIfNotToken jump || t[1] is not Tok.NativeFunctionToken { NativeItem: { ByteToken: 114 } }
                || t[2] is not Tok.InstanceVariableToken iv || t[3] is not Tok.LocalVariableToken lv || KindOf(t[4]) != TokenKind.EndFunctionParms) return null;
            int end = t.FindIndex(x => x.Position == jump.CodeOffset);
            if (end < 5 || t[end] is not Tok.ReturnToken || end + 1 >= t.Count || KindOf(t[end + 1]) != TokenKind.Nothing) return null;
            var pr = new UEPropRef(iv, iv.Object);
            int param = Array.IndexOf(plan.Params.Props, lv.Object as UProperty);
            return pr.PropId >= 0 && pr.Special == UEPropRef.None && param >= 0 ? new RefGuardBody { PropId = pr.PropId, Param = param } : null;
        }
        bool RefGuardFails(RefGuardBody g, FnMemo memo, UFunction fn, CallPlan plan, UEObject self, UEVal[] args)
        {
            // Two script objects, or None against one: anything else is the native's own comparison.
            if (self is null || args is null || g.Param >= args.Length || args[g.Param].O is not UEObject other) return false;
            object own = self.Props.GetSlot(self.Props.Layout.SlotForProp(g.PropId));
            if (own is not (null or UEObject) || ReferenceEquals(own, other)) return false;
            if (UECoverage.On || NativeCoverageHook is not null || _runawayJumps >= RunawayLimit) return false;
            if (IsProbing(self, memo.ProbeBit(fn, out int bit), bit)) _runawayJumps++;   // a disabled function does not run
            return true;
        }

        // UObject::ProcessInternal (Core.dll.c:21624): Step until EX_Return; state
        // code — the AActor::ProcessState loop (Engine.dll.c:45801). Drives
        // statements until Return/Stop or end-of-body. Per-statement evaluation
        // comes from EvalNext (≙ FFrame::Step).
        // Runaway counter (DAT_101e9588). Shipped increments it in execJump and
        // execJumpIfNot (disasm 0x10132f30..0x10132f76, Core.dll.c:37072 / 45428):
        // ++ on EVERY jump, > 10 000 000 (cmp 0x989680) -> Stack.Logf(0x88, ...);
        // FFrame::Serialize sends event 0x88 (NAME_Critical) to GError — fatal
        // (-norunaway, never on the shipped command line, only skips the Logf).
        // GInitRunaway (Core.dll.c:31964) zeroes it at the start of ULevel::Tick
        // (Engine.dll.c:262584) — AdvanceLevelClock here. One global counter, as in
        // shipped (fatal like the original, D-13).
        const int RunawayLimit = 10_000_000;
        static int _runawayJumps;
        public static void InitRunaway() => _runawayJumps = 0;
        public static int RunawayJumpsForTest => _runawayJumps;
        internal void CountRunawayJump(UEFrame frame)
        {
            if (++_runawayJumps > RunawayLimit)
            {
                AiDiagRunaway();
                throw new InvalidOperationException(
                    $"Runaway loop detected (over {RunawayLimit} iterations) in {frame.Object?.Class?.Name}.{frame.Func?.Name}"
                    + $" (state '{frame.Object?.CurrentStateName}'); chain: {FrameStackText()} — "
                    + "shipped: FFrame::Logf(NAME_Critical) -> GError, fatal");
            }
        }
        // UObject::ProcessInternal (Core.dll.c:21655-21657): ++DAT_101e958c per script call,
        // > 250 (0xfa) -> Stack.Logf(0x88) -> GError, fatal. Must trip BEFORE the C# stack
        // overflows (each script call is dozens of interpreter frames deep).
        const int RecurseLimit = 250;
        int _runDepth;

        // ── CALL CHAIN AT THE MOMENT OF A TRIP ──────────────────────────────
        //
        // WHY. The runaway message names the whole chain, not only the innermost frame — the one
        // where the counter hit the limit. That is not the culprit: the 10M
        // operations may have accumulated further up the chain (e.g. a report of
        // "Runaway loop in GameInfo.SetGameSpeed", an Engine.u function that loops
        // over nothing). The chain identifies the real caller.
        //
        // COST. One reference store per script entry; formatting happens only at
        // the trip. Depth is bounded by the same RecurseLimit, beyond which
        // execution never goes.
        readonly UEFrame[] _frameStack = new UEFrame[RecurseLimit + 8];
        // Each entry's call number (one counter for every Run): tells two calls apart that reuse a pooled frame at the same depth.
        readonly long[] _frameCall = new long[RecurseLimit + 8];
        long _calls;
        // The script call chain, read by the port's wide-screen HUD layout (UE2HudAnchor): its depth, the frame at a depth, its call number.
        public int RunDepth => _runDepth;
        public UEFrame FrameAt(int i) => i >= 0 && i < _runDepth && i < _frameStack.Length ? _frameStack[i] : null;
        public long CallAt(int i) => i >= 0 && i < _runDepth && i < _frameCall.Length ? _frameCall[i] : 0;

        string FrameStackText()
        {
            var sb = new System.Text.StringBuilder();
            int depth = _runDepth < _frameStack.Length ? _runDepth : _frameStack.Length;
            for (int i = 0; i < depth; i++)
            {
                UEFrame f = _frameStack[i];
                if (f is null) continue;
                if (sb.Length > 0) sb.Append(" <- ");
                sb.Append(f.Object?.Class?.Name).Append('.').Append(f.Func?.Name);
                string st = f.Object?.CurrentStateName;
                if (!string.IsNullOrEmpty(st)) sb.Append('[').Append(st).Append(']');
            }
            return sb.Length > 0 ? sb.ToString() : "(chain empty)";
        }

        // Judge tap: sees every top-level statement before and after it runs; observes only,
        // never changes VM state. Null outside the SwARc corpus dump.
        public interface IStatementTap
        {
            object Before(UEFrame frame);
            void After(UEFrame frame, object state, UEVal result);
        }
        public static IStatementTap StatementTap;

        public void Run(UEFrame frame) => Run(frame, frame.Object?.CurrentStateName);

        // stateNodeBeforePoll: the StateNode baseline of the state-code 5-change cap.
        // AActor::ProcessState takes it BEFORE the latent poll (0x1040ef77
        // `mov ebx,[eax+0x1c]`, poll at 0x1040efb7), so a GotoState fired from inside
        // the poll counts as a change after the first statement. Unused for function frames.
        public void Run(UEFrame frame, string stateNodeBeforePoll)
        {
            if (UEVmPool.Verify && frame.PoolReleased) UEVmPool.LateRead(frame, "Run");
            _runDepth++;
            if (_runDepth <= _frameStack.Length) { _frameStack[_runDepth - 1] = frame; _frameCall[_runDepth - 1] = ++_calls; }
            if (_runDepth > RecurseLimit)
            {
                _runDepth--;
                throw new InvalidOperationException(
                    $"Infinite script recursion ({RecurseLimit} calls) detected in " +
                    $"{frame.Object?.Class?.Name}.{frame.Func?.Name}" +
                    $" (state '{frame.Object?.CurrentStateName}') — shipped: FFrame::Logf(NAME_Critical) -> GError, fatal");
            }
            bool prevInRun = frame.InRun;
            frame.InRun = true;
            try
            {
                // STATE code: the AActor::ProcessState loop (Engine 0x1040efba..0x1040f00e)
                // checks bDeleteMe (+0x28 & 0x200) before each statement and exits;
                // after a statement it counts StateNode changes and aborts on the fifth.
                UEObject stateOwner = ReferenceEquals(frame, frame.Object?.StateFrame) ? frame.Object : null;
                string stateNode = stateNodeBeforePoll;
                int stateChanges = 0;
                while (frame.Cursor < frame.Tokens.Count)
                {
                    if (stateOwner is not null && stateOwner.Destroyed) return;
                    int cur = frame.Cursor;
                    var stmtTok = frame.Tokens[cur];
                    var tap = StatementTap;
                    object tapState = tap?.Before(frame);
                    // The statement's compiled node (UEInterpreter.Plan.cs) where EvalNext would run its token's handler
                    // slot: the frame's arrays belong to this interpreter, no DebugInfo before it (the node of a DebugInfo is null).
                    Node[] roots = frame.Roots;
                    Node sn = roots is not null && ReferenceEquals(frame.HandlerOwner, this) && (uint)cur < (uint)roots.Length ? roots[cur] : null;
                    UEVal result;
                    if (sn is not null) { _stmtFrame = null; frame.Cursor = cur + 1; result = sn.Exec(this, frame); }
                    else { _stmtFrame = frame; _stmtAt = cur; result = EvalNext(frame); }
                    if (tapState != null) tap.After(frame, tapState, result);
                    // GotoState(None) (Core.dll.c:58247): StateNode = class, Code =
                    // NULL — the ProcessState loop halts; here a statement may have
                    // dropped all states (Func = null) — the body aborts immediately.
                    if (frame.Func == null) return;
                    // A latent native (Sleep/MoveToward/...) sets LatentState on
                    // this frame and we suspend immediately, preserving Cursor.
                    // TickStateFrame resumes once the latent completes. ProcessState
                    // (Engine.dll.c:45801) steps only while LatentAction == 0.
                    if (frame.LatentState != LatentRunState.Continue) return;
                    if (stateOwner is not null
                     && !string.Equals(stateOwner.CurrentStateName, stateNode, StringComparison.OrdinalIgnoreCase))
                    {
                        stateNode = stateOwner.CurrentStateName;
                        if (++stateChanges > 4) return;
                    }
                    switch (result.R)
                    {
                        case UEStmtResult.Next:
                            continue;
                        case UEStmtResult.Return:
                            frame.ReturnV = result; frame.ReturnV.R = UEStmtResult.Next;
                            return;
                        case UEStmtResult.Stop:
                            frame.LatentState = LatentRunState.Stop;
                            return;
                        case UEStmtResult.Jump:
                            if (frame.OffsetToIndex != null
                             && frame.OffsetToIndex.TryGetValue(result.A, out var idx))
                            {
                                frame.Cursor = idx;
                                continue;
                            }
                            UETrace.Error(
                                $"[VM] Jump to unknown offset 0x{result.A:X} in " +
                                $"{frame.Object?.Class?.Name}.{frame.Func?.Name}");
                            return;
                        case UEStmtResult.Switch:
                            result.R = UEStmtResult.Next; ProcessSwitch(frame, result);
                            if (UECoverage.On && stmtTok is Tok.SwitchToken && frame.Cursor < frame.Tokens.Count)
                                UECoverage.Hit(frame.Func, stmtTok.Position, frame.Tokens[frame.Cursor].Position);
                            continue;
                        default:
                            // Switch/GotoLabel/Iterator land in subsequent commits.
                            UETrace.Error($"[VM] Run: unhandled StmtResult={result.R} " +
                                           $"in {frame.Object?.Class?.Name}.{frame.Func?.Name}");
                            return;
                    }
                }
            }
            finally
            {
                if (_runDepth <= _frameStack.Length) _frameStack[_runDepth - 1] = null;
                _runDepth--;
                frame.InRun = prevInRun;
            }
        }

        // Evaluate one expression starting at the cursor. FFrame::Step
        // (Core.dll.c:39376): GNatives[*Code++]; we dispatch on UELib's token type.
        // DebugInfoTokens are skipped. HP1 bytecode has none (no DebugInfo slot in HP1 1.53 GNatives). HP2's 0x38
        // (UELib HP2 build) with version 100 is the original's behaviour: execDebugInfo [HP2 0x10132fe0] consumes
        // the two ints and the string and hands them only to GDebugger, which no shipped HP2 module ever writes
        // (zero .bss, Core 0x101ec07c; audit/hp2_plan_stage0_1_2026-11-15.md S-4). Another version: LoadTokens stops.
        public UEVal EvalNext(UEFrame frame)
        {
            if (UEVmPool.Verify && frame.PoolReleased) UEVmPool.LateRead(frame, "EvalNext");
            if (HP1.Core.UELevelRelease.Poison && ReleasedLevel is not null) HP1.Core.UELevelRelease.Used(ReleasedLevel, $"bytecode of {frame.Object?.Class?.Name}.{frame.Func?.Name}");
            int first = frame.Cursor;
            while (frame.Cursor < frame.Tokens.Count && IsDebugInfoAt(frame, frame.Cursor))
                frame.Cursor++;

            if (frame.Cursor >= frame.Tokens.Count)
            {
                UETrace.Error($"[VM] EvalNext: unexpected end of bytecode in " +
                               $"{frame.Object?.Class?.Name}.{frame.Func?.Name}");
                return Unevaluated(frame, first);
            }

            int idx = frame.Cursor++;
            var tok = frame.Tokens[idx];
            if (UEHp3Perf.Detail2 || UEHp3Perf.Ops) UEHp3Perf.CountToken(tok.GetType());   // HP3_PERF_DETAIL=2 / HP3_PERF_OPS
            var hc = frame.HandlerCache;
            if (hc is null || !ReferenceEquals(frame.HandlerOwner, this))
            {
                StreamSlots slots = HandlersFor(frame.Tokens);
                frame.HandlerCache = hc = slots.Handlers;
                frame.NativeSites = slots.Natives;
                frame.VirtualSites = slots.Virtuals;
                frame.ConstBoxes = slots.Consts;
                frame.Roots = slots.Roots;
                frame.HandlerOwner = this;
            }
            var handler = hc[idx];
            if (handler is null && _handlers.TryGetValue(tok.GetType(), out handler)) hc[idx] = handler;
            if (handler is not null)
                return handler(this, frame, tok);

            string noHandler = $"[VM] No handler for token {tok.GetType().Name} " +
                               $"in {frame.Object?.Class?.Name}.{frame.Func?.Name} " +
                               $"at pos {tok.Position}";
            if (ThrowOnMissingScript) throw new NotSupportedException(noHandler);
            UETrace.Error(noHandler);
            return Unevaluated(frame, first);
        }

        // What EvalNext answers for a token it could not run: Return to Run (the statement ends the function), no value
        // and Next to a token that asked for an operand, which goes on with None. The outcome rides in the value (UEVal.R),
        // so an operand must not carry Return into a local or an argument; Run names each statement it starts (none for a
        // compiled node, which never comes here as a statement).
        UEFrame _stmtFrame; int _stmtAt;
        UEVal Unevaluated(UEFrame frame, int first)
            => ReferenceEquals(frame, _stmtFrame) && first == _stmtAt ? UEVal.Ctl(UEStmtResult.Return) : default;

        // Function PARAMETER DESCRIPTION — names and the out flag, in declaration
        // order, with the same filter (Parm and not ReturnParm) as the three
        // consumers below. Computed ONCE per function.
        //
        // Why: otherwise EVERY call enumerated the declaration fields three times
        // (argument collection, parameter binding, out writeback) and called
        // Name.ToString() three times — the bulk of tick-event allocations (GC
        // stalls under Mono). Declaration data is immutable after package load,
        // so the cache never goes stale.
        internal sealed class ParamDesc
        {
            public readonly string[] Names;
            public readonly int[] KeyIds;     // UEPropKeys.Id(Names[i])
            public readonly bool[] IsOut;
            public readonly bool AnyOut;      // Array.IndexOf(IsOut, true) >= 0
            public readonly UProperty[] Props;
            public ParamDesc(string[] names, bool[] isOut, UProperty[] props)
            {
                Names = names; IsOut = isOut; AnyOut = Array.IndexOf(isOut, true) >= 0; Props = props;
                KeyIds = Array.ConvertAll(names, UEPropKeys.Id);
            }
        }
        static readonly Dictionary<UFunction, ParamDesc> _paramDescs = new(UERefComparer<UFunction>.Instance);

        // A native that reads a parameter declared without `out` through GPropAddr (the argument's address) and writes
        // into it: the port takes that argument as an lvalue and writes it back after the native, like an out-param.
        // HP3 Object.LoadStringArray (native 2001): P_GET_TARRAY's GPropAddr is the array it fills
        // [HP3 Core execLoadStringArray 0x1012c890: GPropAddr = 0, Step, the address kept; a temporary when none].
        static bool IsAddressParam(UFunction fn, int index)
            => index == 0 && fn.NativeToken == 2001 && fn.Name?.ToString() == "LoadStringArray";

        static ParamDesc ParamsOf(UFunction fn)
        {
            if (_paramDescs.TryGetValue(fn, out ParamDesc d)) return d;
            var names = new List<string>();
            var outs = new List<bool>();
            var props = new List<UProperty>();
            foreach (var p in fn.EnumerateFields<UProperty>())
            {
                if (!p.PropertyFlags.HasFlag(UELib.Flags.PropertyFlag.Parm)) continue;
                if (p.PropertyFlags.HasFlag(UELib.Flags.PropertyFlag.ReturnParm)) continue;
                names.Add(p.Name.ToString());
                outs.Add(p.PropertyFlags.HasFlag(UELib.Flags.PropertyFlag.OutParm)
                         || fn.FunctionFlags.HasFlag(UELib.Flags.FunctionFlag.Native) && IsAddressParam(fn, names.Count - 1));
                props.Add(p);
            }
            d = new ParamDesc(names.ToArray(), outs.ToArray(), props.ToArray());
            _paramDescs[fn] = d;
            return d;
        }

        // One read per call instead of one per table: the answers a call takes from the per-function and per-stream
        // caches (stub declaration, parameter descriptors, empty body, port override, the stream's offset map, handler,
        // token-kind and property-reference arrays), memoized per function in this interpreter. Each entry is the very
        // object (or value) its own cache returns, filled from it on first use: those caches never change an answer
        // once given (identity-keyed, immutable after load), except the stub declarations ForgetReleasedClasses drops
        // (it drops this memo too) and a test seam's port override (UEPortScriptOverrides.Version). The stream entries
        // are keyed by the token list they were taken for, so a replaced list is looked up again.
        sealed class FnMemo
        {
            UFunction _decl; ParamDesc _params, _declParams;
            byte _empty;   // 0 unknown, 1 empty, 2 not empty
            int _portVersion = -1; UEPortScriptOverrides.Handler _port;
            List<Tok.Token> _tokens; Dictionary<int, int> _offsets; StreamSlots _handlers; TokenKind[] _kinds; UEPropRef[] _propRefs;
            List<Tok.Token> _body; UEPropLayout _layout; object _probeTable; bool _probeIn; int _probeBit;
            public UFunction Decl(UEInterpreter interp, UFunction fn) => _decl ??= interp.ResolveStubDeclaration(fn);
            // LoadTokens(fn): a non-empty stream is the deserialized list, never replaced; an empty one (import stub) is
            // asked again each time, as before.
            public List<Tok.Token> Tokens(UFunction fn)
            {
                if (_body is not null) return _body;
                List<Tok.Token> t = LoadTokens(fn);
                if (t.Count > 0) _body = t;
                return t;
            }
            public UEPropLayout Layout(UFunction fn) => _layout ??= UEPropLayout.ForStruct(fn);
            // UEProbe.TryBit(fn.Name) while the game's probe name table is the same object.
            public bool ProbeBit(UFunction fn, out int bit)
            {
                object table = UEProbe.Table;
                if (!ReferenceEquals(_probeTable, table))
                {
                    _probeIn = UEProbe.TryBit(fn.Name?.ToString(), out _probeBit);
                    _probeTable = table;
                }
                bit = _probeBit;
                return _probeIn;
            }
            public ParamDesc Params(UFunction fn) => _params ??= ParamsOf(fn);
            CallPlan _plan;
            public CallPlan Plan(UFunction fn) => _plan ??= new CallPlan(fn, Params(fn), Layout(fn));
            // CollectArgsWithOuts' answers for a call of this function: the declaration's parameter descriptor and whether
            // the declaration is native.
            bool _declNativeKnown, _declNative;
            public ParamDesc DeclParams(UEInterpreter interp, UFunction fn, out bool declNative)
            {
                ParamDesc pd = DeclParams(interp, fn);
                if (!_declNativeKnown) { _declNative = pd != null && Decl(interp, fn).FunctionFlags.HasFlag(UELib.Flags.FunctionFlag.Native); _declNativeKnown = true; }
                declNative = _declNative;
                return pd;
            }
            public ParamDesc DeclParams(UEInterpreter interp, UFunction fn) => _declParams ??= ParamsOf(Decl(interp, fn));
            public bool IsEmptyBody(UFunction fn)
            {
                if (_empty == 0) _empty = UEInterpreter.IsEmptyBody(fn) ? (byte)1 : (byte)2;
                return _empty == 1;
            }
            bool _guardKnown; RefGuardBody _guard;
            public RefGuardBody RefGuard(UEInterpreter interp, UFunction fn)
            {
                if (!_guardKnown) { _guard = RefGuardOf(fn, Plan(fn)); _guardKnown = true; }
                return _guard;
            }
            public UEPortScriptOverrides.Handler PortOverride(UFunction fn)
            {
                int v = UEPortScriptOverrides.Version;
                if (_portVersion != v) { UEPortScriptOverrides.TryGet(fn, out _port); _portVersion = v; }
                return _port;
            }
            // frame.Tokens is the function's non-empty stream; the frame gets the stream's shared arrays at once (what
            // OffsetMapFor here and EvalNext / TokenKindAt / PropRefAt on their first use would look up).
            public void BindStream(UEInterpreter interp, UEFrame frame)
            {
                List<Tok.Token> toks = frame.Tokens;
                if (!ReferenceEquals(_tokens, toks))
                {
                    _offsets = OffsetMapFor(toks); _handlers = interp.HandlersFor(toks); _kinds = TokenKindsFor(toks);
                    _propRefs = PropRefsFor(toks); _tokens = toks;
                }
                frame.OffsetToIndex = _offsets;
                frame.HandlerCache = _handlers.Handlers; frame.NativeSites = _handlers.Natives; frame.VirtualSites = _handlers.Virtuals;
                frame.ConstBoxes = _handlers.Consts;
                frame.Roots = _handlers.Roots;
                frame.HandlerOwner = interp;
                frame.TokenKinds = _kinds; frame.PropRefs = _propRefs;
            }
        }
        // Per-function call plan (port, CPU only): what Invoke read from the function on every call — its flags (native,
        // static, singular 0x20), parameter descriptor, locals layout — and the parameter slots BindParams writes in that
        // layout (SlotForKey of each parameter's key, taken on the first call and kept: a slot never moves once assigned).
        // The flags and the descriptor are immutable after load; the plan lives in the function memo.
        internal sealed class CallPlan
        {
            public readonly bool IsNative, IsStatic, Singular;
            public readonly ParamDesc Params;
            public readonly UEPropLayout Layout;
            int[] _slots;
            public CallPlan(UFunction fn, ParamDesc pd, UEPropLayout layout)
            {
                IsNative = fn.FunctionFlags.HasFlag(UELib.Flags.FunctionFlag.Native);
                IsStatic = fn.FunctionFlags.HasFlag(UELib.Flags.FunctionFlag.Static);
                Singular = ((ulong)fn.FunctionFlags & 0x20UL) != 0;
                Params = pd; Layout = layout;
            }
            public int[] ParamSlots(UEPropLayout layout)
            {
                if (_slots is not null) return _slots;
                int[] keys = Params.KeyIds, s = new int[keys.Length];
                for (int i = 0; i < keys.Length; i++) s[i] = layout.SlotForKey(keys[i]);
                return _slots = s;
            }
        }
        readonly Dictionary<UFunction, FnMemo> _fnMemo = new(UERefComparer<UFunction>.Instance);
        FnMemo MemoOf(UFunction fn)
        {
            int h = System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(fn) & (FnMemoHitSize - 1);
            ref FnMemoHit hit = ref _fnMemoHit[h];
            if (ReferenceEquals(hit.F, fn)) return hit.M;
            if (!_fnMemo.TryGetValue(fn, out FnMemo m)) _fnMemo[fn] = m = new FnMemo();
            hit = new FnMemoHit { F = fn, M = m };
            return m;
        }
        // Port (CPU only): direct-mapped memo in front of _fnMemo by the function's reference; cleared with _fnMemo.
        struct FnMemoHit { public UFunction F; public FnMemo M; }
        const int FnMemoHitSize = 2048;
        readonly FnMemoHit[] _fnMemoHit = new FnMemoHit[FnMemoHitSize];

        // CallFunction (Core.dll.c:7715): parameters along the Children/Next chain
        // are written to locals at Offset. Here — picks UProperty fields flagged Parm (excluding
        // ReturnParm), writes the corresponding args[] slot into Variables.
        void BindParams(UEFrame frame, CallPlan plan, UEVal[] args)
        {
            int[] keys = plan.Params.KeyIds;
            int n = Math.Min(keys.Length, args.Length);
            var vars = frame.Variables;
            // The parameter slots of the layout the locals bag has (the function's own, LayoutHint): SlotForKey's answers,
            // kept by the plan; a key's slot never changes once the layout has it. Another layout: by key as before.
            int[] slots = n > 0 && ReferenceEquals(vars.Layout, plan.Layout) ? plan.ParamSlots(vars.Layout) : null;
            // CallFunction copies the parameter value into frame memory (CopyCompleteValue): a struct or array
            // passed by value is the callee's OWN copy (an out-param is written back separately).
            for (int i = 0; i < n; i++)
            {
                if (slots is not null) vars.SetSlotVal(slots[i], UEValue.CopyValue(args[i]));
                else vars.SetVal(keys[i], UEValue.CopyValue(args[i]));
            }
        }

        // UELib parses a function/state's LabelTable (name → code offset) into
        // a private `_Labels` list on the ByteCodeManager but does not expose
        // it. We read that already-computed data via reflection (not faking
        // behaviour — surfacing parsed metadata) and cache per UStruct.
        // ULabelEntry = { string Name; int Position }.
        static readonly Dictionary<UStruct, Dictionary<string, int>> _labelCache = new(UERefComparer<UStruct>.Instance);
        static System.Reflection.FieldInfo _labelsField, _labelNameField, _labelPosField;

        // Resolved property access for token `tok` that EvalNext/EvalLValue just
        // took at index frame.Cursor-1. The cache lives on the function's token
        // stream (shared by all its frames).
        static readonly Dictionary<List<Tok.Token>, UEPropRef[]> _propRefs =
            new(UERefComparer<List<Tok.Token>>.Instance);
        readonly Dictionary<EventFnKey, UFunction> _eventFnCache = new();
        readonly Dictionary<EventFnKey, UFunction> _globalFnCache = new();
        readonly Dictionary<EventFnKey, UState> _stateCache = new();

        // `default.X` lookup — the default value of property X for a class.
        // Cached per class via a throwaway defaults object (LoadDefaults applies
        // the class's defaultproperties + static-array zero-init exactly like a
        // real instance's init). Used by DefaultVariableToken.
        readonly Dictionary<UClass, UEObject> _classDefaults = new(UERefComparer<UClass>.Instance);
    }
}
