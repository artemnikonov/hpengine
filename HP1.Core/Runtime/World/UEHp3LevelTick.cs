// HP3: ULevel::Tick over a booted level — the bridge between UEHp3Level (actor objects, spawn, destroy), the VM and
// UEHp3Tick (the tick bodies, which work on UEHp3TickActor records).
//
// The tick record is a view of the actor's object (UEHp3ActorView.cs): the object is the one owner, nothing is pulled or
// pushed. performPhysics runs the ported bodies on the actor's octree view (UEHp3World).
//
// Named seams (counted in Seams, nothing guessed): animation, movement polls, input, the KWGame.dll tick overrides,
// msvcr70 rand()'s stream position; the world counts its own (UEHp3World.Seams).
using System;
using System.Collections.Generic;
using Vector3 = HP1.UEScript.UEVector;

namespace HP1.UEScript
{
    // thrown by a diagnostic native table for a latent native it does not have
    public sealed class UEHp3UnportedLatent : Exception { public UEHp3UnportedLatent(string native) : base(native) { } }

    public sealed class UEHp3LevelTick : IUEHp3TickHost
    {
        public readonly UEHp3Level Level;
        public readonly UEHp3TickLevel Tick = new();
        public readonly Dictionary<string, int> Seams = new(StringComparer.Ordinal);
        readonly UEInterpreter interp;
        readonly UELevelRuntime states = new();
        readonly Dictionary<UEObject, int> hp3Latent = new();   // FStateFrame.LatentAction of the latents UEHp3Tick polls
        readonly Func<int> rand;   // the game's one msvcr70 rand() stream (UENativesCore's), see UEHp3Natives
        int nextId;

        public UEHp3LevelTick(UEHp3Level level, Func<int> rand)
        {
            this.rand = rand;
            Level = level; interp = level.Interp; Tick.Host = this; Tick.Level = level;
            level.Input = states.Input;
            states.Hp3LatentPoll = PollHp3Latent;
            level.LatentActionOf = LatentId;
            level.RestoreHp3Latent = (o, id) => hp3Latent[o] = id;
            level.PushNewlySpawned = o => UEHp3Tick.Defer(Rec(o), Tick);
            // an emitter's World at its spawn (the tick record, and with it MakeTick's emitter-class test, stays the tick's)
            level.BindSpawned = o => { if (IsA(o, "Emitter")) Render.UE2EmitterViews.Emitter(o).World = EmitterWorld; };
            level.Views.MakeTick = o =>
            {
                // Kind by native class. KWGame.dll's own Tick overrides are not examined (stage 5): those classes tick as
                // their Engine base here.
                var r = new UEHp3TickActor
                {
                    Id = nextId++,
                    Kind = IsA(o, "PlayerController") ? UEHp3TickKind.PlayerController : IsA(o, "Controller") ? UEHp3TickKind.Controller
                         : IsA(o, "Pawn") ? UEHp3TickKind.Pawn : IsA(o, "Emitter") ? UEHp3TickKind.Emitter : IsA(o, "KConstraint") ? UEHp3TickKind.KConstraint
                         : IsA(o, "Projector") ? UEHp3TickKind.Projector : IsA(o, "FluidSurfaceInfo") ? UEHp3TickKind.FluidSurface
                         : IsA(o, "SceneManager") ? UEHp3TickKind.SceneManager : IsA(o, "LineOfSightTrigger") ? UEHp3TickKind.LineOfSightTrigger : UEHp3TickKind.Actor,
                };
                if (r.Kind == UEHp3TickKind.Emitter)
                {
                    r.Emitter = Render.UE2EmitterViews.Emitter(o);
                    r.Emitter.World = EmitterWorld;
                    // an emitter of a class whose bodies are not ported (TrailEmitter): the actor ticks as AActor
                    // and the particle tick is the named seam
                    if (UEHp3View.Get(o, UEHp3View.Key("Emitters")) is System.Collections.IList l)
                        foreach (object e in l)
                            if (e is UEObject eo && !Render.UE2EmitterViews.Ported(eo.Class) || e is UEResourceRef er && !Render.UE2EmitterViews.Ported(HP1.Core.UEClassRegistry.Shared.Find("Engine", er.Class)))
                            {
                                r.Emitter = null; r.Kind = UEHp3TickKind.Actor; Seam("AEmitter::Tick of an emitter with an unported emitter class");
                                break;
                            }
                }
                return r;
            };
        }

        // What the emitter bodies ask of the level (UE2ParticleEmitter.cs IUE2EmitterWorld); UEHp3Natives makes it.
        public Render.IUE2EmitterWorld EmitterWorld;
        public sealed class EmitterLevel : Render.IUE2EmitterWorld
        {
            readonly UEHp3LevelTick _t;
            public EmitterLevel(UEHp3LevelTick t, HP1.Core.MsvcRandom rand) { _t = t; Rand = rand; }
            public HP1.Core.MsvcRandom Rand { get; }
            public Render.UE2SRand SRand { get; } = new();
            public bool HasAudio => true;            // the shipped ini's AudioDevice (ALAudio), with which the captures ran
            public bool IsEditor => false;
            public bool SoftwareRendering => false;  // the shipped ini's RenderDevice (D3DDrv)
            // XLevel vtable +0xd4 with TraceFlags 0x84 and a zero extent (UE2ParticleEmitter.cs): ULevel::SingleLineCheck
            public bool SingleLineCheck(Render.UE2Emitter s, in Vector3 end, in Vector3 start, out Vector3 hitLocation, out Vector3 hitNormal)
            {
                var hit = UEOctreeCheckResult.Take();
                bool none = UEHp3LineCheck.SingleLineCheck(_t.Level.World, hit, _t.Level.Views.Octree(s.Obj), end, start, 0x84, default);
                hitLocation = hit.Location; hitNormal = hit.Normal;
                return none;
            }
            // The parms {float Alpha; FCoords ReturnValue} with ReturnValue = FCoords(0) (Core ?0FCoords@@QAE@H@Z: zero
            // origin, unit axes), then ProcessDelegate(LineExpression, &__LineExpression__Delegate (+0x48c), &parms) and
            // ReturnValue copied out [0x103493a2..0x103493ef]. A script body that does not write its return value
            // (Emitter's own delegate body is a bare `return;`) or a call ProcessEvent skips leaves FCoords(0).
            // Original: Engine.dll not exported: FUN_10349390 [HP3 0x10349390] (AEmitter::delegateLineExpression; the
            // FName global ENGINE_LineExpression [0x107e6730], vtable +0x14 = UObject::ProcessDelegate)
            public Render.FCoords LineExpression(Render.UE2Emitter e, float t)
            {
                var r = new Render.FCoords { X = new Vector3(1, 0, 0), Y = new Vector3(0, 1, 0), Z = new Vector3(0, 0, 1) };
                UEObject self = e.Obj ?? throw new Render.UE2EmitterStop("AEmitter::delegateLineExpression of an emitter without its object");
                if (new UE2GuiVmScript(_t.interp).Delegate(self, "LineExpression", t) is UEObject c)
                {
                    // a struct field never written holds zero
                    static Vector3 V(UEObject s, string n) => s.GetProp(n) is Vector3 v ? v : default;
                    r.Origin = V(c, "Origin"); r.X = V(c, "XAxis"); r.Y = V(c, "YAxis"); r.Z = V(c, "ZAxis");
                }
                return r;
            }
            public IReadOnlyList<Render.UE2Actor> LevelActors => _t.Level.Actors.ConvertAll(Render.UE2EmitterViews.Actor);
            public void DestroyActor(Render.UE2Emitter e) => _t.DestroyActor(_t.Rec(e.Obj));
            public int SkeletalJoints(object actor, List<Vector3> joints) => UEHp3AnimNatives.EmitterSkeletalJoints(actor, joints, _t.interp);
        }

        void Seam(string name) { Seams[name] = Seams.GetValueOrDefault(name) + 1; HP1.Core.UEGapJournal.Gap("seam", name); }
        static bool IsA(UEObject a, string cls) => UEInterpreter.ClassIsA(a.Class, cls);
        UEHp3TickActor Rec(UEObject o) => Level.Views.Tick(o);

        int LatentId(UEObject o) => o.StateFrame?.LatentState switch
        {
            LatentRunState.Sleep => UEHp3Tick.PollSleepId,
            LatentRunState.FinishInterpolation => UEHp3Tick.PollFinishInterpolationId,
            LatentRunState.MoveTo => UEHp3Tick.PollMoveToId,
            LatentRunState.MoveToward => UEHp3Tick.PollMoveTowardId,
            LatentRunState.Hp3Latent => hp3Latent.GetValueOrDefault(o),
            null or LatentRunState.Continue or LatentRunState.Stop => 0,
            var other => throw new NotSupportedException($"HP3 tick: latent {other} has no HP3 id here"),
        };

        // ULevel::Tick(LEVELTICK_All, dt); the tick reads the level's actor list itself (UEHp3TickLevel.ActorAt)
        public void TickLevel(float dt) => UEHp3Tick.TickLevel(Tick, dt);

        bool PollHp3Latent(UEObject o, float dt)
        {
            UEHp3TickActor r = Rec(o);
            r.LatentAction = LatentId(o);
            UEHp3Tick.PollLatent(r, Tick, this, dt);
            if (r.LatentAction != 0) { hp3Latent[o] = r.LatentAction; return true; }
            hp3Latent.Remove(o);
            return false;
        }

        // FinishRotation 508, WaitToSeeEnemy 510, WaitForLanding 527: the natives of UEHp3Tick on the state frame's owner
        public void Register(Action<int, string, UENativeHandler> pair)
        {
            void Latent(int index, string name, Action<UEHp3TickActor, object[]> body) => pair(index, name, (interp, frame, args) =>
            {
                UEObject o = frame.Context ?? frame.Object;
                UEHp3TickActor r = Rec(o);
                r.LatentAction = 0;
                body(r, args);
                if (r.LatentAction != 0 && o.StateFrame is { } sf) { hp3Latent[o] = r.LatentAction; sf.LatentState = LatentRunState.Hp3Latent; }
                return null;
            });
            Latent(256, "Sleep", (r, args) => UEHp3Tick.Sleep(r, UEValue.AsFloat(args[0])));
            Latent(301, "FinishInterpolation", (r, args) => UEHp3Tick.FinishInterpolation(r));
            // FinishAnim(optional int Channel): StartAnimPoll (vtable +0xd8) of the actor, or of a controller's Pawn
            Latent(261, "FinishAnim", (r, args) => UEHp3Tick.FinishAnim(r, this, args.Length > 0 && args[0] is not null ? UEInterpreter.ToInt(args[0]) : null));
            Latent(508, "FinishRotation", (r, args) => UEHp3Tick.FinishRotation(r));
            Latent(510, "WaitToSeeEnemy", (r, args) => UEHp3Tick.WaitToSeeEnemy(r));
            Latent(527, "WaitForLanding", (r, args) => UEHp3Tick.WaitForLanding(r));
            // MoveToward(NewTarget, optional ViewFocus = NewTarget, optional DestinationOffset, optional bUseStrafing,
            // optional bShouldWalk = Pawn.bIsWalking): AController::execMoveToward [HP3 0x10402e00] sets LatentAction 503
            Latent(502, "MoveToward", (r, args) =>
            {
                UEOctreeActor Arg(int i) => args.Length > i && args[i] is UEObject o ? Level.Views.Octree(o) : null;
                UEOctreeActor target = Arg(0);
                bool set = UEHp3Physics.ExecMoveToward(Level.World, (UEHp3ControllerActor)Level.Views.Octree(r.Obj), target, Arg(1) ?? target,
                    args.Length > 2 && args[2] is not null ? UEValue.AsFloat(args[2]) : 0f,
                    args.Length > 3 && args[3] is not null && UEInterpreter.ToBool(args[3]),
                    args.Length > 4 && args[4] is not null ? UEInterpreter.ToBool(args[4]) : null);
                if (set) r.LatentAction = UEHp3Tick.PollMoveTowardId;
            });
            // MoveTo(NewDestination, optional ViewFocus, optional bShouldWalk = Pawn.bIsWalking): AController::execMoveTo
            // [HP3 0x103febf0] sets LatentAction 501
            Latent(500, "MoveTo", (r, args) =>
            {
                bool set = UEHp3Physics.ExecMoveTo(Level.World, (UEHp3ControllerActor)Level.Views.Octree(r.Obj), UEInterpreter.AsVector3(args[0]),
                    args.Length > 1 && args[1] is UEObject f ? Level.Views.Octree(f) : null,
                    args.Length > 2 && args[2] is not null ? UEInterpreter.ToBool(args[2]) : null);
                if (set) r.LatentAction = UEHp3Tick.PollMoveToId;
            });
            // Original: Engine.dll ?execactorReachable@AController@@QAEXAAUFFrame@@QAX@Z [HP3 0x103fe1d0]
            pair(520, "actorReachable", (interp, frame, args) =>
                UEHp3Physics.ExecActorReachable(Level.World, (UEHp3ControllerActor)Level.Views.Octree(frame.Context ?? frame.Object),
                    args.Length > 0 && args[0] is UEObject a ? Level.Views.Octree(a) : null));
            // Original: Engine.dll ?execFindPathToward@AController@@QAEXAAUFFrame@@QAX@Z [HP3 0x103fe820]
            pair(517, "FindPathToward", (interp, frame, args) =>
                UEHp3View.Obj(UEHp3Physics.ExecFindPathToward(Level.World, (UEHp3ControllerActor)Level.Views.Octree(frame.Context ?? frame.Object),
                    args.Length > 0 && args[0] is UEObject a ? Level.Views.Octree(a) : null, args.Length > 1 && args[1] is not null && UEInterpreter.ToBool(args[1]))));
            // Original: Engine.dll ?execFindRandomDest@AController@@QAEXAAUFFrame@@QAX@Z [HP3 0x10402a30] (the body: UEHp3Physics.ExecFindRandomDest)
            pair(525, "FindRandomDest", (interp, frame, args) =>
                UEHp3View.Obj(UEHp3Physics.ExecFindRandomDest(Level.World, (UEHp3ControllerActor)Level.Views.Octree(frame.Context ?? frame.Object))));
            // Original: Engine.dll ?execFindPathTo@AController@@QAEXAAUFFrame@@QAX@Z [HP3 0x103fe780]
            // P_GET_VECTOR, P_FINISH; *Result = FindPath(Point, NULL, 0)
            pair(518, "FindPathTo", (interp, frame, args) =>
                UEHp3View.Obj(UEHp3Physics.FindPath(Level.World, (UEHp3ControllerActor)Level.Views.Octree(frame.Context ?? frame.Object),
                    UEInterpreter.AsVector3(args[0]), null, false)));
            // Original: Engine.dll ?execpointReachable@AController@@QAEXAAUFFrame@@QAX@Z [HP3 0x103fe420]
            // P_GET_VECTOR, P_FINISH; no Pawn (+0x3f8): debugf "Warning: No pawn for pointReachable ..." and 0; else Pawn vtable
            // +0x1a4 pointReachable(Point, 0)
            pair(521, "pointReachable", (interp, frame, args) =>
                ((UEHp3ControllerActor)Level.Views.Octree(frame.Context ?? frame.Object)).Pawn is UEHp3PawnActor p
                && UEHp3Physics.PawnPointReachable(Level.World, p, UEInterpreter.AsVector3(args[0]), false));
        }
        public static readonly string[] NativeNames = { "Sleep", "FinishInterpolation", "FinishAnim", "FinishRotation", "WaitToSeeEnemy", "WaitForLanding", "MoveTo", "MoveToward", "actorReachable", "FindPathToward", "FindPathTo", "pointReachable", "FindRandomDest" };

        // ── IUEHp3TickHost ──
        public bool IsProbing(UEHp3TickActor a, string name)
        {
            using var _ = UEHp3Perf.EnterD(UEHp3Perf.Phase.LtProbe);
            UEHp3Perf.AddD(UEHp3Perf.Count.Probe); UEHp3Perf.Tally(UEHp3Perf.Table.Probe, name);
            return UEInterpreter.IsProbing(a.Obj, name);
        }
        public void Event(UEHp3TickActor a, string name, float arg)
        {
            using var _ = UEHp3Perf.Enter(UEHp3Perf.DispatchPhase);
            if (name is not ("Tick" or "PlayerTick" or "UpdateEyeHeight")) { UELifecycle.CallEventResult(interp, a.Obj, name, Array.Empty<object>()); return; }
            // NOT ORIGINAL, allocation only: the one-argument array of this depth of nested events and the box of the last
            // DeltaTime (a tick sends one value to every actor); with an observer of the arguments, a new array as before.
            bool own = _evDepth < _evArgs.Length && UELifecycle.EventProbe is null && UEInterpreter.CallProbe is null
                && !HP1.Core.UEPlaythroughLog.Enabled && !HP1.Core.UETrace.Enabled;
            if (_evBox is null || BitConverter.SingleToInt32Bits(arg) != BitConverter.SingleToInt32Bits((float)_evBox)) _evBox = arg;
            object[] args = own ? _evArgs[_evDepth] ??= new object[1] : new object[1];
            args[0] = _evBox;
            _evDepth++;
            try { UELifecycle.CallEventResult(interp, a.Obj, name, args); }
            finally { _evDepth--; args[0] = null; }
        }
        readonly System.Runtime.CompilerServices.ConditionalWeakTable<UEObject, Action<string, object[]>> _pawnEvents = new();
        System.Runtime.CompilerServices.ConditionalWeakTable<UEObject, Action<string, object[]>>.CreateValueCallback _makePawnEvents;
        readonly object[][] _evArgs = new object[8][];
        int _evDepth;
        object _evBox;
        public void ProcessState(UEHp3TickActor a, float dt)
        {
            using var _ = UEHp3Perf.Enter(UEHp3Perf.Detail ? UEHp3Perf.Phase.ScState : UEHp3Perf.Phase.Script);
            UEHp3Perf.AddD(UEHp3Perf.Count.ProcessState);
            try { states.ProcessState(interp, a.Obj, dt, a.Role); }
            // a latent native of a later stage: the state code stops there for good (named, counted)
            catch (UEHp3UnportedLatent e) { a.Obj.StateFrame.LatentState = LatentRunState.Stop; Seam("state code stopped at unported latent " + e.Message); }
        }
        // AActor vtbl+0xd4 [HP3 0x103da270]: the actor's skeletal instance advances its channels (AnimEnd / notifies run script)
        public void UpdateAnimation(UEHp3TickActor a, float dt)
        {
            using var _ = UEHp3Perf.Enter(UEHp3Perf.Phase.Anim);
            UEHp3AnimNatives.UpdateAnimation(a.Obj, dt, interp);
        }
        public void TickSimulated(UEHp3TickActor a, float dt) => Seam("APawn::TickSimulated");
        public void TickSpecial(UEHp3TickActor a, float dt) { }
        // AActor vtbl+0x120: APawn::performPhysics for a pawn (AKWPawnNative::performPhysics for a KWPawnNative), AMover::performPhysics for a mover, AInterpolationManager::performPhysics for an interpolation manager, AActor::performPhysics otherwise, on the octree view
        public void PerformPhysics(UEHp3TickActor a, float dt)
        {
            using var _ = UEHp3Perf.Enter(UEHp3Perf.Phase.Physics);
            UEOctreeActor v = Level.Views.Octree(a.Obj);
            if (v is UEHp3PawnActor p)
            {
                if (p.IsKWPawnNative) UEHp3Physics.KWPawnPerformPhysics(Level.World, p, dt);   // AKWPawnNative's override (KWGame)
                else UEHp3Physics.PawnPerformPhysics(Level.World, p, dt);
            }
            else if (v is UEHp3MoverActor m) UEHp3Physics.MoverPerformPhysics(Level.World, m, dt);
            else if (v is UEHp3InterpManagerActor im) UEHp3Interpolation.PerformPhysics(Level.World, im, dt);   // AInterpolationManager's override (KWGame)
            else UEHp3Physics.PerformPhysics(Level.World, v, dt);
        }
        public void LineOfSightTriggerTick(UEHp3TickActor a) => UEHp3Physics.LineOfSightTriggerTick(Level.World, (UEHp3LineOfSightTriggerActor)Level.Views.Octree(a.Obj));
        UEHp3ControllerActor Ctl(UEHp3TickActor c) => (UEHp3ControllerActor)Level.Views.Octree(c.Obj);
        public object GetTopPlayerController(UEHp3TickActor a) => UEHp3Controller.GetTopPlayerController(Level.Views.Octree(a.Obj));
        public float MaxResponseTime(object pc) => throw new NotSupportedException("HP3 tick: MaxResponseTime (network client)");
        public float ServerTimeStamp(object pc) => throw new NotSupportedException("HP3 tick: ServerTimeStamp (network client)");
        public void SetServerTimeStamp(object pc, float v) => throw new NotSupportedException("HP3 tick: ServerTimeStamp (network client)");
        // AController vtable +0x1b0 (UEHp3Controller.cs): a tick record or GetTopPlayerController's view
        public bool LocalPlayerController(object c) => (c is UEHp3TickActor t ? Ctl(t) : (UEHp3ControllerActor)c).LocalPlayerController();
        public void DestroyActor(UEHp3TickActor a) => Level.DestroyActor(a.Obj, false);
        public void CheckEnemyVisible(UEHp3TickActor c) => Seam("AController::CheckEnemyVisible");
        public void ShowSelf(UEHp3TickActor c) => UEHp3Controller.ShowSelf(Level.World, Ctl(c));
        public void RotateToward(UEHp3TickActor p, UEHp3TickActor focus, Vector3 focalPoint) =>
            UEHp3Physics.PawnRotateToward((UEHp3PawnActor)Level.Views.Octree(p.Obj), focus == null ? null : Level.Views.Octree(focus.Obj), focalPoint);
        // msvcr70 rand(): the same per-thread stream the script natives (appRand/appFrand) draw from
        public int Rand() => rand();
        // AController's StartAnimPoll / CheckAnimFinished [HP3 0x104cf7c0, 0x104cf950] animate the controller's Pawn (+0x3f8)
        UEObject AnimActor(UEHp3TickActor a) => a.Kind is UEHp3TickKind.Controller or UEHp3TickKind.PlayerController ? a.Obj.GetProp("Pawn") as UEObject : a.Obj;
        public void StartAnimPoll(UEHp3TickActor a)
        {
            if (UEHp3AnimNatives.StartAnimPoll(AnimActor(a), UEHp3Tick.Ftol(a.LatentFloat), interp)) a.LatentAction = UEHp3Tick.PollFinishAnimId;
        }
        public bool CheckAnimFinished(UEHp3TickActor a, int channel) => UEHp3AnimNatives.CheckAnimFinished(AnimActor(a), channel, interp);
        // Original: Engine.dll ULevel vtbl+0xf4 (not exported: FUN_10439da0 [HP3 0x10439da0]): Pauser != NULL and PauseDelay <=
        // TimeSeconds (fld PauseDelay; fcomp qword TimeSeconds; test ah, 0x41; jp -> 0)
        public bool IsPaused() => Level.Info.GetProp("Pauser") is not null && (double)Level.Info.GetF("PauseDelay") <= Tick.TimeSeconds;
        public void HashTick() { }   // FCollisionOctree::Tick: an empty body [HP3 0x1045f810]
        // Original: Engine.dll ?UpdateTime@ULevel@@UAEXPAVALevelInfo@@@Z [HP3 0x1043b570] (ULevel vtbl+0xf0)
        // Core ?appSystemTime@@YAXAAH0000000@Z (Year +0x48c, Month +0x490, DayOfWeek +0x498, Day +0x494, Hour +0x49c, Minute +0x4a0,
        // Second +0x4a4, Millisecond +0x4a8): the same body as HP1's, written once (UELevelRuntime.UpdateTime, by name)
        public void UpdateTime() => states.UpdateTime(Level.Info);
        // UWindowsViewport::UpdateInput(0, dt) of the product's window (UEHp3Map.BindInputDevice); null headless: the named seam
        public Action<float> UpdateInput;
        // FUN_103d34d0 [HP3 0x103d34d0]: the original has a Karma level (KInitLevelKarma FUN_103d44a0 from LoadMap; its log
        // "(Karma): Initialising Karma for Level." in the live game) and steps it: the ragdoll list (+0x1170), contacts of
        // the Karma actor list (+0x1188), the MdtWorld step. Shipped play makes no Karma body (stage6_cutkarma.md; the port
        // refuses PHYS_Karma / KarmaRagDoll), so both lists are empty and the step moves nothing script or the frame sees.
        public void KarmaTick(float dt) { }
        public void KarmaEndTick() { }
        // The paused pass's local player [HP3 0x1043a38b..0x1043a462]: a PlayerController whose Player (+0x574) IsA UViewport (the
        // port's one Player is the viewport: single player, no net connection) reads its input — Player->ReadInput(dt) (vtable
        // +0x6c) — then PlayerInput (+0x81c) ProcessEvent(FindFunctionChecked(NAME_PlayerInput), {dt}), then every CPF_Input
        // property of the class chain (+0x40 & 4) gets a dword 0 at its Offset (+0x4c): a byte input also clears the three
        // bytes after it. The caller marks it ticked. Without this the open menu's controller saw no mouse while paused.
        // Original: Engine.dll ?Tick@ULevel@@UAEXW4ELevelTick@@M@Z [HP3 0x10439de0], the paused pass
        public bool PausedPlayerInput(UEHp3TickActor a, float dt)
        {
            UEObject pc = a.Obj;
            if (!UEHp3View.IsA(pc, "PlayerController") || pc.GetProp("Player") is not UEObject) return false;
            ReadInput(a, dt);
            UEObject pi = pc.GetProp("PlayerInput") as UEObject
                ?? throw new InvalidOperationException("ULevel::Tick paused pass: PlayerController.PlayerInput (+0x81c) is None (the original dereferences it)");
            UELifecycle.CallEventResult(interp, pi, "PlayerInput", dt);
            var fields = Render.ShippedLayout.ForClass(pc.Class).Fields;
            foreach (var f in fields)
            {
                if (f.Property is null || !f.Property.PropertyFlags.HasFlag(UELib.Flags.PropertyFlag.Input)) continue;
                foreach (var g in fields)
                {
                    if (g.Offset < f.Offset || g.Offset >= f.Offset + 4) continue;
                    if (g.ArrayDim != 1) throw new NotSupportedException($"ULevel::Tick paused pass: the dword 0 at {f.Name} reaches the static array {g.Name}");
                    if (g.Type == "UStructProperty" && g.Struct?.Name == "Vector")
                    {
                        // the dword runs into the low bytes of the vector's X: kept exact only while they are 0 already (bytes are
                        // not modelled inside a float); any other X stops loudly
                        float x = pc.GetV(g.Name).x;
                        uint mask = 0xffffffffu >> (8 * (4 - (f.Offset + 4 - g.Offset)));
                        if ((BitConverter.SingleToUInt32Bits(x) & mask) != 0)
                            throw new NotSupportedException($"ULevel::Tick paused pass: the dword 0 at {f.Name} clears low bytes of {g.Name}.X = {x}");
                        continue;
                    }
                    pc.Props[g.Name] = g.Type switch
                    {
                        "UByteProperty" => (byte)0,
                        "UFloatProperty" => 0f,
                        "UIntProperty" => 0,
                        "UBoolProperty" => false,
                        _ => throw new NotSupportedException($"ULevel::Tick paused pass: the dword 0 at {f.Name} reaches {g.Type} {g.Name}"),
                    };
                }
            }
            return true;
        }
        public void CleanupDestroyed() { using var _ = UEHp3Perf.EnterD(UEHp3Perf.Phase.LtCleanup); Level.CleanupDestroyed(false); }
        public UEHp3TickActor GetViewTarget(UEHp3TickActor c) => Rec(Ctl(c).GetViewTarget(Level.World).Obj);
        // Original: Engine.dll ?ReadInput@UViewport@@UAEXM@Z [HP3 0x103f1460] (the Player's vtable +0x6c): Input (+0x70) asserted;
        // dt != -1: UpdateInput(0, dt) (vtable +0x98: UWindowsViewport's device polling, no device here: a named seam until the
        // HP3 product feeds input); then Input->ReadInput(dt, *GLog) (+0x80) on Viewport->Actor, the PlayerController
        public void ReadInput(UEHp3TickActor pc, float dt)
        {
            if (dt != -1f) { if (UpdateInput is null) Seam("UWindowsViewport::UpdateInput (input device polling)"); else UpdateInput(dt); }
            states.Input.ReadInput(interp, pc.Obj, dt);
        }
        // APawn vtbl, from APawn::TickSpecial [HP3 0x10478470]: the pawn's movement channels; raises ChangeAnimation etc. on the pawn
        public void UpdateMovementAnimation(UEHp3TickActor p, float dt) =>
            // the pawn's event sender, made once per pawn (allocation only: it was a new delegate and closure per pawn per tick)
            UEHp3AnimNatives.UpdateMovementAnimation(p.Obj, dt, interp, _pawnEvents.GetValue(p.Obj, _makePawnEvents ??= o => UEHp3AnimNatives.PawnEvents(interp, o)));
        public void FarMoveActor(UEHp3TickActor a, Vector3 dest) => UEHp3MoveActor.FarMoveActor(Level.World, Level.Views.Octree(a.Obj), dest, false, false, true);
        public void ProjectorSlot1A8(UEHp3TickActor p) => Seam("AProjector vtbl+0x1a8");
        public void FluidSurfaceUpdate(UEHp3TickActor f, float dt, int tickType) => Level.FluidTick(f.Obj, dt, tickType, EmitterWorld.Rand);
        public void PollMove(UEHp3TickActor c, int latentAction, float dt)
        {
            var ctl = (UEHp3ControllerActor)Level.Views.Octree(c.Obj);
            c.LatentAction = latentAction == UEHp3Tick.PollMoveTowardId ? UEHp3Physics.PollMoveToward(Level.World, ctl) : UEHp3Physics.PollMoveTo(Level.World, ctl);
        }
    }
}
