// HP3 level and actor tick (D-93, stage 2): ULevel::Tick's actor passes, AActor::Tick, TickAuthoritative, UpdateTimers,
// CheckOwnerUpdated (AActor, APawn, AKConstraint), AController::Tick, APlayerController::Tick, APawn::TickSpecial,
// AProjector::TickSpecial, the AEmitter::Tick hook, and the latent natives Sleep / FinishAnim / FinishInterpolation /
// SetTimer / FinishRotation / WaitForLanding / WaitToSeeEnemy with their polls. UE2 bodies: the HP1/HP2 AActor::Tick monolith is not this code (UELevelRuntime.Tick.cs).
// Source: HP3 Engine.dll / Core.dll disassembly (Russian EA release, HPPOA 3 547). x87 at FPCW 0x027F, measured in the
// live original (stage_probe.md "FPU state"): a register value is a double; C# double arithmetic is the same operation.
// Not wired into a level yet: the actor here is the plain record of the fields these bodies touch, and everything they
// call outside this file is a named seam of IUEHp3TickHost. Judge: tools/hp3/tick_judge.py (the real bodies under
// unicorn; event order and every field compared).
using System;
using System.Collections.Generic;
using Vector3 = HP1.UEScript.UEVector;

namespace HP1.UEScript
{
    public enum UEHp3TickKind { Actor, Pawn, Controller, PlayerController, Emitter, KConstraint, Projector, FluidSurface, SceneManager, LineOfSightTrigger }

    // The fields of AActor / APawn / AController the tick bodies read or write (HP3 offsets). Pawn and Controller share
    // offset 0x3f8 (Pawn.Controller / Controller.Pawn): one field, `Link`.
    public sealed class UEHp3TickActor
    {
        // Bound (Obj set: a level's actor), every engine field below is the script object's (UEHp3ActorView.cs); unbound
        // (the tick judge's records) the record keeps them itself. The view's own: Kind, Id, LatentAction (the poll the
        // bridge runs), Emitter.
        public UEObject Obj;
        public UEHp3ActorViews Views;
        public UEHp3TickKind Kind;
        public int Id;                       // the host's handle; not an engine field
        public int LatentAction;             // FStateFrame +0x28
        public Render.UE2Emitter Emitter;    // Kind.Emitter: the emitter whose Tick runs after AActor::Tick
        byte _physics; public byte Physics { get => Obj is null ? _physics : UEHp3View.B(Obj, K_Physics); set { if (Obj is null) _physics = value; else UEHp3View.Set(Obj, K_Physics, value); } }   // 0x41
        UEHp3TickActor _owner; public UEHp3TickActor Owner { get => Obj is null ? _owner : Views.Tick(UEHp3View.Get(Obj, K_Owner) as UEObject); set { if (Obj is null) _owner = value; else UEHp3View.Set(Obj, K_Owner, UEHp3View.Obj(value)); } }   // 0x48
        byte _remoteRole; public byte RemoteRole { get => Obj is null ? _remoteRole : UEHp3View.B(Obj, K_RemoteRole); set { if (Obj is null) _remoteRole = value; else UEHp3View.Set(Obj, K_RemoteRole, value); } }   // 0x7c
        byte _role; public byte Role { get => Obj is null ? _role : UEHp3View.B(Obj, K_Role); set { if (Obj is null) _role = value; else UEHp3View.Set(Obj, K_Role, value); } }   // 0x7d
        float _lifeSpan; public float LifeSpan { get => Obj is null ? _lifeSpan : UEHp3View.F(Obj, K_LifeSpan); set { if (Obj is null) _lifeSpan = value; else UEHp3View.Set(Obj, K_LifeSpan, value); } }   // 0xa4
        float _lastRenderTime; public float LastRenderTime { get => Obj is null ? _lastRenderTime : UEHp3View.F(Obj, K_LastRenderTime); set { if (Obj is null) _lastRenderTime = value; else UEHp3View.Set(Obj, K_LastRenderTime, value); } }   // 0xbc
        Vector3 _location; public Vector3 Location { get => Obj is null ? _location : UEHp3View.V(Obj, K_Location); set { if (Obj is null) _location = value; else UEHp3View.Set(Obj, K_Location, value); } }   // 0x150
        UERotator _rotation; public UERotator Rotation { get => Obj is null ? _rotation : UEHp3View.R(Obj, K_Rotation); set { if (Obj is null) _rotation = value; else UEHp3View.Set(Obj, K_Rotation, value); } }   // 0x15c
        Vector3 _velocity; public Vector3 Velocity { get => Obj is null ? _velocity : UEHp3View.V(Obj, K_Velocity); set { if (Obj is null) _velocity = value; else UEHp3View.Set(Obj, K_Velocity, value); } }   // 0x168
        int _defaultAnimChannel; public int DefaultAnimChannel { get => Obj is null ? _defaultAnimChannel : UEHp3View.I(Obj, K_DefaultAnimChannel); set { if (Obj is null) _defaultAnimChannel = value; else UEHp3View.Set(Obj, K_DefaultAnimChannel, value); } }   // 0x3ac
        float _sightCounter; public float SightCounter { get => Obj is null ? _sightCounter : UEHp3View.F(Obj, K_SightCounter); set { if (Obj is null) _sightCounter = value; else UEHp3View.Set(Obj, K_SightCounter, value); } }   // Controller 0x400
        Vector3 _focalPoint; public Vector3 FocalPoint { get => Obj is null ? _focalPoint : UEHp3View.V(Obj, K_FocalPoint); set { if (Obj is null) _focalPoint = value; else UEHp3View.Set(Obj, K_FocalPoint, value); } }   // Controller 0x440
        UEHp3TickActor _focus; public UEHp3TickActor Focus { get => Obj is null ? _focus : Views.Tick(UEHp3View.Get(Obj, K_Focus) as UEObject); set { if (Obj is null) _focus = value; else UEHp3View.Set(Obj, K_Focus, UEHp3View.Obj(value)); } }   // Controller 0x44c
        float _groundSpeed; public float GroundSpeed { get => Obj is null ? _groundSpeed : UEHp3View.F(Obj, K_GroundSpeed); set { if (Obj is null) _groundSpeed = value; else UEHp3View.Set(Obj, K_GroundSpeed, value); } }   // Pawn 0x470
        Vector3 _monitorStartLoc; public Vector3 MonitorStartLoc { get => Obj is null ? _monitorStartLoc : UEHp3View.V(Obj, K_MonitorStartLoc); set { if (Obj is null) _monitorStartLoc = value; else UEHp3View.Set(Obj, K_MonitorStartLoc, value); } }   // Controller 0x540
        UEHp3TickActor _monitoredPawn; public UEHp3TickActor MonitoredPawn { get => Obj is null ? _monitoredPawn : Views.Tick(UEHp3View.Get(Obj, K_MonitoredPawn) as UEObject); set { if (Obj is null) _monitoredPawn = value; else UEHp3View.Set(Obj, K_MonitoredPawn, UEHp3View.Obj(value)); } }   // Controller 0x54c
        float _monitorMaxDistSq; public float MonitorMaxDistSq { get => Obj is null ? _monitorMaxDistSq : UEHp3View.F(Obj, K_MonitorMaxDistSq); set { if (Obj is null) _monitorMaxDistSq = value; else UEHp3View.Set(Obj, K_MonitorMaxDistSq, value); } }   // Controller 0x550
        UERotator _desiredRotation; public UERotator DesiredRotation { get => Obj is null ? _desiredRotation : UEHp3View.R(Obj, K_DesiredRotation); set { if (Obj is null) _desiredRotation = value; else UEHp3View.Set(Obj, K_DesiredRotation, value); } }   // 0x320
        UEHp3TickActor _weapon; public UEHp3TickActor Weapon { get => Obj is null ? _weapon : Views.Tick(UEHp3View.Get(Obj, K_Weapon) as UEObject); set { if (Obj is null) _weapon = value; else UEHp3View.Set(Obj, K_Weapon, UEHp3View.Obj(value)); } }   // Pawn 0x4b4
        float _breathTime; public float BreathTime { get => Obj is null ? _breathTime : UEHp3View.F(Obj, K_BreathTime); set { if (Obj is null) _breathTime = value; else UEHp3View.Set(Obj, K_BreathTime, value); } }   // Pawn 0x4ec
        UEHp3TickActor _constraint1; public UEHp3TickActor Constraint1 { get => Obj is null ? _constraint1 : Views.Tick(UEHp3View.Get(Obj, K_KConstraintActor1) as UEObject); set { if (Obj is null) _constraint1 = value; else UEHp3View.Set(Obj, K_KConstraintActor1, UEHp3View.Obj(value)); } }   // AKConstraint 0x420
        UEHp3TickActor _constraint2; public UEHp3TickActor Constraint2 { get => Obj is null ? _constraint2 : Views.Tick(UEHp3View.Get(Obj, K_KConstraintActor2) as UEObject); set { if (Obj is null) _constraint2 = value; else UEHp3View.Set(Obj, K_KConstraintActor2, UEHp3View.Obj(value)); } }   // AKConstraint 0x424
        UEHp3TickActor _enemy; public UEHp3TickActor Enemy { get => Obj is null ? _enemy : Views.Tick(UEHp3View.Get(Obj, K_Enemy) as UEObject); set { if (Obj is null) _enemy = value; else UEHp3View.Set(Obj, K_Enemy, UEHp3View.Obj(value)); } }   // Controller 0x474
        float _lastSeenTime; public float LastSeenTime { get => Obj is null ? _lastSeenTime : UEHp3View.F(Obj, K_LastSeenTime); set { if (Obj is null) _lastSeenTime = value; else UEHp3View.Set(Obj, K_LastSeenTime, value); } }   // Controller 0x494
        float _timeSinceLastFogChange; public float TimeSinceLastFogChange { get => Obj is null ? _timeSinceLastFogChange : UEHp3View.F(Obj, K_TimeSinceLastFogChange); set { if (Obj is null) _timeSinceLastFogChange = value; else UEHp3View.Set(Obj, K_TimeSinceLastFogChange, value); } }   // PlayerController 0x6a8
        // packed bool dwords (ShippedLayout of the actor's class); bTimerLoop (0x70 bit 0x8000) is the object's timer
        // field, where execSetTimer writes it (UENativesCore SetTimer), as TimerRate (0xb4) and TimerCounter (0xd8) are
        uint _f70, _f2c0, _f2ec, _f374, _f40c, _f408, _f5ac, _f430, _f578;
        public uint F70
        {
            get => Obj is null ? _f70 : (UEHp3View.Word(Obj, B70) & ~bTimerLoop) | (Obj.TimerLoop ? bTimerLoop : 0);
            set { if (Obj is null) _f70 = value; else { UEHp3View.SetWord(Obj, B70, (value & ~bTimerLoop) | (UEHp3View.Word(Obj, B70) & bTimerLoop)); Obj.TimerLoop = (value & bTimerLoop) != 0; } }
        }
        // (F70 & mask) != 0 and F70 = on ? F70 | mask : F70 & ~mask (mask without bTimerLoop), touching only the bools under the mask
        public bool Has70(uint mask) => Obj is null ? (_f70 & mask) != 0
            : ((mask & bTimerLoop) != 0 && Obj.TimerLoop) || ((mask & ~bTimerLoop) != 0 && _b70.Any(Obj, 0x70, mask & ~bTimerLoop));
        public void Set70(uint mask, bool on)
        {
            if ((mask & bTimerLoop) != 0) throw new ArgumentException("Set70: bTimerLoop is the object's timer field");
            if (Obj is null) _f70 = on ? _f70 | mask : _f70 & ~mask; else _b70.SetBits(Obj, 0x70, mask, on);
        }
        (int Key, uint Mask)[] B70 => _b70.For(Obj, 0x70);
        UEHp3View.WordBits _b70, _b2c0, _b2ec, _b374, _b40c, _b408, _b5ac, _b430, _b578;
        public uint F2C0 { get => W(0x2c0, ref _b2c0, _f2c0); set => SetW(0x2c0, ref _b2c0, ref _f2c0, value); }   // bAlwaysTick 0x40000
        public uint F2EC { get => W(0x2ec, ref _b2ec, _f2ec); set => SetW(0x2ec, ref _b2ec, ref _f2ec, value); }   // bRotateToDesired 0x10000, bInterpolating 0x20000
        public uint F374 { get => W(0x374, ref _b374, _f374); set => SetW(0x374, ref _b374, ref _f374, value); }   // bPauseWithSpecial 0x1, bSpecialPaused 0x2
        public uint F40C { get => W(0x40c, ref _b40c, _f40c); set => SetW(0x40c, ref _b40c, ref _f40c, value); }   // Pawn: bAmbientCreature 0x100
        public uint F408 { get => W(0x408, ref _b408, _f408); set => SetW(0x408, ref _b408, ref _f408, value); }   // Pawn: bUpdateEyeheight 0x2000000
        public uint F5AC { get => W(0x5ac, ref _b5ac, _f5ac); set => SetW(0x5ac, ref _b5ac, ref _f5ac, value); }   // Pawn: bPhysicsAnimUpdate 0x1
        public uint F430 { get => W(0x430, ref _b430, _f430); set => SetW(0x430, ref _b430, ref _f430, value); }   // SceneManager: bIsRunning 0x1, bIsSceneStarted 0x2
        public uint F578 { get => W(0x578, ref _b578, _f578); set => SetW(0x578, ref _b578, ref _f578, value); }   // PlayerController: bBehindView 0x20
        // (F374 & mask) != 0 and F374 = on ? F374 | mask : F374 & ~mask, touching only the bools under the mask
        // (Fxxx & mask) != 0, reading only the bools under the mask (no whole-word rebuild for one bit)
        bool HasW(int offset, ref UEHp3View.WordBits b, uint own, uint mask) => Obj is null ? (own & mask) != 0 : b.Any(Obj, offset, mask);
        public bool Has2C0(uint m) => HasW(0x2c0, ref _b2c0, _f2c0, m);
        public bool Has2EC(uint m) => HasW(0x2ec, ref _b2ec, _f2ec, m);
        public bool Has408(uint m) => HasW(0x408, ref _b408, _f408, m);
        public bool Has40C(uint m) => HasW(0x40c, ref _b40c, _f40c, m);
        public bool Has5AC(uint m) => HasW(0x5ac, ref _b5ac, _f5ac, m);
        public bool Has578(uint m) => HasW(0x578, ref _b578, _f578, m);
        public bool Has430(uint m) => HasW(0x430, ref _b430, _f430, m);
        public bool Has374(uint mask) => Obj is null ? (_f374 & mask) != 0 : _b374.Any(Obj, 0x374, mask);
        public void Set374(uint mask, bool on) { if (Obj is null) _f374 = on ? _f374 | mask : _f374 & ~mask; else _b374.SetBits(Obj, 0x374, mask, on); }
        uint W(int offset, ref UEHp3View.WordBits b, uint own) => Obj is null ? own : UEHp3View.Word(Obj, b.For(Obj, offset));
        void SetW(int offset, ref UEHp3View.WordBits b, ref uint own, uint v) { if (Obj is null) own = v; else UEHp3View.SetWord(Obj, b.For(Obj, offset), v); }
        float _timerRate, _timerCounter, _latentFloat;
        public float TimerRate { get => Obj is null ? _timerRate : Obj.TimerRate; set { if (Obj is null) _timerRate = value; else Obj.TimerRate = value; } }            // 0xb4
        public float TimerCounter { get => Obj is null ? _timerCounter : Obj.TimerCounter; set { if (Obj is null) _timerCounter = value; else Obj.TimerCounter = value; } }   // 0xd8
        // 0x140; Sleep's count lives in the state frame the VM's latent loop reads (UEFrame.SleepTimeLeft)
        public float LatentFloat
        {
            get => Obj is null ? _latentFloat : Obj.StateFrame is { LatentState: LatentRunState.Sleep } sf ? sf.SleepTimeLeft : UEHp3View.F(Obj, K_LatentFloat);
            set { if (Obj is null) _latentFloat = value; else if (Obj.StateFrame is { LatentState: LatentRunState.Sleep } sf) sf.SleepTimeLeft = value; else UEHp3View.Set(Obj, K_LatentFloat, value); }
        }
        // Pawn.Controller and Controller.Pawn share offset 0x3f8: one field
        UEHp3TickActor _link;
        public UEHp3TickActor Link
        {
            get => Obj is null ? _link : Views.Tick(UEHp3View.Get(Obj, LinkKey) as UEObject);
            set { if (Obj is null) _link = value; else UEHp3View.Set(Obj, LinkKey, UEHp3View.Obj(value)); }
        }
        UELib.Core.UClass _linkCls; int _linkKey;   // IsA(Pawn) of the bound object, memoized by its class identity (Class can be rebound)
        int LinkKey { get { var c = Obj.Class; if (!ReferenceEquals(c, _linkCls)) { _linkKey = UEHp3View.IsA(Obj, "Pawn") ? K_Controller : K_Pawn; _linkCls = c; } return _linkKey; } }
        uint _showFlags;
        public uint ShowFlags { get => Obj is null ? _showFlags : unchecked((uint)UEHp3View.I(Obj, K_ShowFlags)); set { if (Obj is null) _showFlags = value; else UEHp3View.Set(Obj, K_ShowFlags, unchecked((int)value)); } }   // PlayerController 0x5c4
        // derived from the object when bound
        bool _hasStateFrame, _hasMesh, _hasPlayer, _hasPlayerInput, _isCamera; int _actionsNum;
        public bool HasStateFrame { get => Obj is null ? _hasStateFrame : Obj.StateFrame is not null; set => Unbound(_hasStateFrame = value); }   // UObject +0xc StateFrame != NULL
        public bool HasMesh { get => Obj is null ? _hasMesh : UEHp3View.Get(Obj, K_Mesh) is not null; set => Unbound(_hasMesh = value); }   // 0xb8 Mesh != NULL
        public bool HasPlayer { get => Obj is null ? _hasPlayer : UEHp3View.Get(Obj, K_Player) is not null; set => Unbound(_hasPlayer = value); }   // PlayerController 0x574
        public bool HasPlayerInput { get => Obj is null ? _hasPlayerInput : UEHp3View.Get(Obj, K_PlayerInput) is not null; set => Unbound(_hasPlayerInput = value); }   // PlayerController 0x81c (the InitInputSystem event creates it)
        public bool IsCamera { get => Obj is null ? _isCamera : UEHp3View.IsA(Obj, "Camera"); set => Unbound(_isCamera = value); }   // IsA(ACamera)
        public int ActionsNum { get => Obj is null ? _actionsNum : (UEHp3View.Get(Obj, K_Actions) as System.Collections.IList)?.Count ?? 0; set => Unbound(_actionsNum = value); }   // SceneManager 0x3fc: Actions.Num
        void Unbound(object _) { if (Obj is not null) throw new InvalidOperationException("a derived field of a bound tick record is its object's"); }
        static readonly int K_BreathTime = UEHp3View.Key("BreathTime");
        static readonly int K_DefaultAnimChannel = UEHp3View.Key("DefaultAnimChannel");
        static readonly int K_DesiredRotation = UEHp3View.Key("DesiredRotation");
        static readonly int K_Enemy = UEHp3View.Key("Enemy");
        static readonly int K_FocalPoint = UEHp3View.Key("FocalPoint");
        static readonly int K_Focus = UEHp3View.Key("Focus");
        static readonly int K_GroundSpeed = UEHp3View.Key("GroundSpeed");
        static readonly int K_KConstraintActor1 = UEHp3View.Key("KConstraintActor1");
        static readonly int K_KConstraintActor2 = UEHp3View.Key("KConstraintActor2");
        static readonly int K_LastRenderTime = UEHp3View.Key("LastRenderTime");
        static readonly int K_LastSeenTime = UEHp3View.Key("LastSeenTime");
        static readonly int K_LifeSpan = UEHp3View.Key("LifeSpan");
        static readonly int K_Location = UEHp3View.Key("Location");
        static readonly int K_MonitorMaxDistSq = UEHp3View.Key("MonitorMaxDistSq");
        static readonly int K_MonitorStartLoc = UEHp3View.Key("MonitorStartLoc");
        static readonly int K_MonitoredPawn = UEHp3View.Key("MonitoredPawn");
        static readonly int K_Owner = UEHp3View.Key("Owner");
        static readonly int K_Physics = UEHp3View.Key("Physics");
        static readonly int K_RemoteRole = UEHp3View.Key("RemoteRole");
        static readonly int K_Role = UEHp3View.Key("Role");
        static readonly int K_Rotation = UEHp3View.Key("Rotation");
        static readonly int K_SightCounter = UEHp3View.Key("SightCounter");
        static readonly int K_TimeSinceLastFogChange = UEHp3View.Key("TimeSinceLastFogChange");
        static readonly int K_Velocity = UEHp3View.Key("Velocity");
        static readonly int K_Weapon = UEHp3View.Key("Weapon");
        static readonly int K_LatentFloat = UEHp3View.Key("LatentFloat"), K_Controller = UEHp3View.Key("Controller"), K_Pawn = UEHp3View.Key("Pawn"),
            K_ShowFlags = UEHp3View.Key("ShowFlags"), K_Mesh = UEHp3View.Key("Mesh"), K_Player = UEHp3View.Key("Player"),
            K_PlayerInput = UEHp3View.Key("PlayerInput"), K_Actions = UEHp3View.Key("Actions");

        public const uint bHidden = 0x200, bDeleteMe = 0x1000, bTicked = 0x2000, bTimerLoop = 0x8000, bHideOnDetailDrop = 0x80000,
            bHiddenFromDetailDrop = 0x100000, bStasis = 0x400000, bDoStasisRegardlessOfPhysics = 0x800000;
        public const uint bAlwaysTick = 0x40000, bRotateToDesired = 0x10000, bInterpolating = 0x20000, bPauseWithSpecial = 0x1,
            bSpecialPaused = 0x2, bAmbientCreature = 0x100, bUpdateEyeheight = 0x2000000, bPhysicsAnimUpdate = 0x1, bBehindView = 0x20;
    }

    // ULevel and its LevelInfo (Actors(0)), the fields ULevel::Tick touches.
    public sealed class UEHp3TickLevel
    {
        public readonly List<UEHp3TickActor> Actors = new();   // 0x30, unbound only; a null entry is a destroyed actor's slot
        // ULevel::Tick reads Actors.Num() (+0x34) and Actors(i) (+0x30) afresh at every step [HP3 0x1043a081, 0x1043a08a,
        // 0x1043a161]: bound, that is the level's own list (UEHp3Level.Actors) as it stands, seen through the tick views.
        public int ActorCount => Level is null ? Actors.Count : Level.Actors.Count;
        public UEHp3TickActor ActorAt(int i) => Level is null ? Actors[i] : Level.Views.Tick(Level.Actors[i]);
        // Bound (Level set), ULevel's fields are UEHp3Level's and the LevelInfo's are its script object's; unbound (the tick
        // judge) the record keeps them.
        public UEHp3Level Level;
        UEObject Info => Level.Info;
        double _timeSeconds;
        public double TimeSeconds { get => Level is null ? _timeSeconds : Level.TimeSeconds; set { if (Level is null) _timeSeconds = value; else Level.TimeSeconds = value; } }   // 0xd4
        int _inTick, _ticked, _firstDynamicActor;
        public int InTick { get => Level is null ? _inTick : Level.InTick ? 1 : 0; set { if (Level is null) _inTick = value; else Level.InTick = value != 0; } }   // 0xfc
        public int Ticked { get => Level is null ? _ticked : Level.Ticked ? 1 : 0; set { if (Level is null) _ticked = value; else Level.Ticked = value != 0; } }   // 0x100
        public int FirstDynamicActor { get => Level is null ? _firstDynamicActor : Level.FirstDynamicActor; set { if (Level is null) _firstDynamicActor = value; else Level.FirstDynamicActor = value; } }   // 0x108
        internal readonly List<Node> Nodes = new(); internal int NodesUsed;   // the list's nodes (allocation only)
        internal Node NewlySpawned;          // 0xf8: actors whose owner has not ticked yet, last deferred first
        float _timeDilation, _infoTimeSeconds; uint _f520, _f528; byte _netMode;
        public float TimeDilation { get => Level is null ? _timeDilation : UEHp3View.F(Info, K_TimeDilation); set { if (Level is null) _timeDilation = value; else UEHp3View.Set(Info, K_TimeDilation, value); } }   // LevelInfo 0x484
        public float InfoTimeSeconds { get => Level is null ? _infoTimeSeconds : UEHp3View.F(Info, K_TimeSeconds); set { if (Level is null) _infoTimeSeconds = value; else UEHp3View.Set(Info, K_TimeSeconds, value); } }   // LevelInfo 0x488
        public uint F520 { get => Level is null ? _f520 : UEHp3View.Word(Info, _b520.For(Info, 0x520)); set { if (Level is null) _f520 = value; else UEHp3View.SetWord(Info, _b520.For(Info, 0x520), value); } }   // LevelInfo 0x520: bBegunPlay 0x8, bPlayersOnly 0x10
        public uint F528 { get => Level is null ? _f528 : UEHp3View.Word(Info, _b528.For(Info, 0x528)); set { if (Level is null) _f528 = value; else UEHp3View.SetWord(Info, _b528.For(Info, 0x528), value); } }   // LevelInfo 0x528: bDropDetail 0x1, bInSpecialPauseMode 0x100
        // (F520 & mask) != 0 / (F528 & mask) != 0, reading only the bools under the mask
        public bool Has520(uint mask) => Level is null ? (_f520 & mask) != 0 : _b520.Any(Info, 0x520, mask);
        public bool Has528(uint mask) => Level is null ? (_f528 & mask) != 0 : _b528.Any(Info, 0x528, mask);
        UEHp3View.WordBits _b520, _b528;
        public byte NetMode { get => Level is null ? _netMode : UEHp3View.B(Info, K_NetMode); set { if (Level is null) _netMode = value; else UEHp3View.Set(Info, K_NetMode, value); } }   // LevelInfo 0x5b4
        static readonly int K_TimeDilation = UEHp3View.Key("TimeDilation"), K_TimeSeconds = UEHp3View.Key("TimeSeconds"), K_NetMode = UEHp3View.Key("NetMode");
        public bool HasServerConnection;     // 0x8c NetDriver != NULL && NetDriver->ServerConnection (+0x3c) != NULL
        public IUEHp3TickHost Host;          // what UEHp3Tick.TickLevel calls out to
        internal sealed class Node { public UEHp3TickActor Actor; public Node Next; }
        public const uint bBegunPlay = 0x8, bPlayersOnly = 0x10, bDropDetail = 0x1, bInSpecialPauseMode = 0x100;
    }

    // What the tick bodies call outside this file. Names are the original's.
    public interface IUEHp3TickHost
    {
        bool IsProbing(UEHp3TickActor a, string name);          // UObject::IsProbing(NAME_x)
        void Event(UEHp3TickActor a, string name, float arg);   // ProcessEvent(FindFunctionChecked(ENGINE_x)); arg: Tick's DeltaTime
        void ProcessState(UEHp3TickActor a, float dt);          // vtable +0x18
        void UpdateAnimation(UEHp3TickActor a, float dt);       // +0xd4
        void TickSimulated(UEHp3TickActor a, float dt);         // +0xe8, APawn's [HP3 0x10436630]: movement code (moveSmooth), stage 3
        void TickSpecial(UEHp3TickActor a, float dt);           // +0xec of a class with no ported override (AActor's is empty)
        void PerformPhysics(UEHp3TickActor a, float dt);        // +0x120
        object GetTopPlayerController(UEHp3TickActor a);        // +0x198; the player controller's octree view (UEHp3Controller.cs) or null
        float MaxResponseTime(object playerController);         // APlayerController 0x588
        float ServerTimeStamp(object playerController);         // APlayerController 0x708
        void SetServerTimeStamp(object playerController, float v);
        bool LocalPlayerController(object controller);          // AController +0x1b0 (a UEHp3TickActor controller or that object)
        void DestroyActor(UEHp3TickActor a);                    // ULevel +0xa8 (Actor, bNetForce = 0)
        void CheckEnemyVisible(UEHp3TickActor controller);
        void ShowSelf(UEHp3TickActor controller);
        void RotateToward(UEHp3TickActor pawn, UEHp3TickActor focus, Vector3 focalPoint);   // APawn +0x1a0
        int Rand();                                             // msvcr70 rand() (appFrand's source)
        void StartAnimPoll(UEHp3TickActor a);                   // +0xd8
        bool CheckAnimFinished(UEHp3TickActor a, int channel);  // +0xdc
        // ULevel::Tick's own calls
        bool IsPaused();                                        // ULevel +0xf4
        void HashTick();                                        // Hash->Tick (FCollisionOctree::Tick)
        void UpdateTime();                                      // ULevel +0xf0 (LevelInfo)
        void KarmaTick(float dt);                               // FUN_103d34d0 [HP3 0x103d34d0]: steps the level's Karma world (no Karma body: nothing)
        void KarmaEndTick();                                    // KGData != NULL: KGData+0x15224 = 0
        bool PausedPlayerInput(UEHp3TickActor a, float dt);     // the paused pass's local-player branch; false: not a local player
        void CleanupDestroyed();                                // ULevel +0xac (bForce = 0)
        // APlayerController::Tick, APawn::TickSpecial, AProjector::TickSpecial, AFluidSurfaceInfo::Tick
        UEHp3TickActor GetViewTarget(UEHp3TickActor controller);                // AController +0x1a0
        void ReadInput(UEHp3TickActor playerController, float dt);              // Player (+0x574) vtable +0x6c; -1 after PlayerTick
        void UpdateMovementAnimation(UEHp3TickActor pawn, float dt);            // ?UpdateMovementAnimation@APawn@@QAEXM@Z
        void FarMoveActor(UEHp3TickActor actor, Vector3 dest);                  // ULevel +0xa4 (Actor, Dest, 0, 0, 1)
        void ProjectorSlot1A8(UEHp3TickActor projector);                        // AProjector +0x1a8 (not identified)
        void FluidSurfaceUpdate(UEHp3TickActor fluid, float dt, int tickType);  // AFluidSurfaceInfo::Tick after AActor::Tick [HP3 0x1041320e] (UEHp3Level.FluidTick)
        void LineOfSightTriggerTick(UEHp3TickActor trigger);                    // ALineOfSightTrigger::TickAuthoritative's own part (UEHp3Physics)
        void PollMove(UEHp3TickActor controller, int latentAction, float dt);   // execPollMoveTo [HP3 0x10402c30] / execPollMoveToward [HP3 0x103ff300]: stage 3
    }

    public static class UEHp3Tick
    {
        static void SetTicked(UEHp3TickActor a, UEHp3TickLevel l) => a.Set70(UEHp3TickActor.bTicked, l.Ticked != 0);
        static bool TickedThisFrame(UEHp3TickActor a, UEHp3TickLevel l) => (a.Has70(UEHp3TickActor.bTicked) ? 1 : 0) == l.Ticked;   // bTicked = bit 13
        internal static void Defer(UEHp3TickActor a, UEHp3TickLevel l)
        {
            // NOT ORIGINAL, allocation only: a node of the level's store; LevelTick takes the store back when it empties the list
            if (l.NodesUsed == l.Nodes.Count) l.Nodes.Add(new UEHp3TickLevel.Node());
            UEHp3TickLevel.Node n = l.Nodes[l.NodesUsed++];
            n.Actor = a; n.Next = l.NewlySpawned;
            l.NewlySpawned = n;
        }
        // LevelTick's `NewlySpawned = NULL` at the start of its actor pass: no list of the tick before is walked any more
        static void DropNewlySpawned(UEHp3TickLevel l)
        {
            for (int i = 0; i < l.NodesUsed; i++) { l.Nodes[i].Actor = null; l.Nodes[i].Next = null; }
            l.NodesUsed = 0;
            l.NewlySpawned = null;
        }

        // Original: Core.dll ?SizeSquared@FVector@@QBEMXZ [HP3 0x101041c0] — (x*x + y*y) + z*z, returned in the register.
        static double SizeSquared(float x, float y, float z) => ((double)x * x + (double)y * y) + (double)z * z;

        // Original: Engine.dll ?Tick@ULevel@@UAEXW4ELevelTick@@M@Z [HP3 0x10439de0]
        // The network and demo-recording branches (NetDriver, DemoRecDriver) are not ported: HP3 is single player.
        // tickType: 0 LEVELTICK_TimeOnly, 1 LEVELTICK_ViewportsOnly, 2 LEVELTICK_All.
        public static void LevelTick(UEHp3TickLevel l, IUEHp3TickHost h, int tickType, float dt, bool benchmarking = false)
        {
            if (HP1.Core.UELevelRelease.Poison && l.Level?.ReleasedLevel is { } gone) HP1.Core.UELevelRelease.Used(gone, "ULevel::Tick");
            var perfHead = UEHp3Perf.EnterD(UEHp3Perf.Phase.LtHead);   // HP3_PERF_DETAIL: the part before the actor loop
            UEInterpreter.InitRunaway();   // GInitRunaway, the first call of the body (Engine.dll.c:462054), before InTick
            l.InTick = 1;
            h.HashTick();
            if (!benchmarking) dt = (float)((double)dt * l.TimeDilation);
            if (!h.IsPaused()) l.TimeSeconds = dt + l.TimeSeconds;
            l.InfoTimeSeconds = (float)l.TimeSeconds;
            h.UpdateTime();
            if (l.Has520(UEHp3TickLevel.bPlayersOnly)) tickType = 1;
            // The clamp comes after the level clock took the unclamped step (0x10439f47..0x1043a00a).
            if (dt < 0.0005f) dt = 0.0005f;
            else if (!(dt < 0.4f)) dt = 0.4f;
            perfHead.Dispose();

            if (tickType != 0 && !h.IsPaused())
            {
                DropNewlySpawned(l);
                int updated = 1;
                h.KarmaTick(dt);
                for (int i = l.FirstDynamicActor; i < l.ActorCount; i++)
                {
                    var a = l.ActorAt(i);
                    if (a != null)
                    {
                        // Detail drop (0x1043a098..0x1043a114): hides bHideOnDetailDrop actors, and shows them again.
                        if (l.Has528(UEHp3TickLevel.bDropDetail) && l.Has520(UEHp3TickLevel.bBegunPlay) && l.InfoTimeSeconds > 5.0f
                            && a.Has70(UEHp3TickActor.bHideOnDetailDrop))
                        {
                            if (!a.Has70(UEHp3TickActor.bHidden)) a.Set70(UEHp3TickActor.bHiddenFromDetailDrop | UEHp3TickActor.bHidden, true);
                        }
                        else if (a.Has70(UEHp3TickActor.bHiddenFromDetailDrop))
                            a.Set70(UEHp3TickActor.bHidden | UEHp3TickActor.bHiddenFromDetailDrop, false);
                    }
                    if (a == null || a.Has70(UEHp3TickActor.bDeleteMe)
                        || (l.Has528(UEHp3TickLevel.bInSpecialPauseMode) && a.Has374(UEHp3TickActor.bSpecialPaused))
                        || (l.Has528(UEHp3TickLevel.bDropDetail) && a.Has70(UEHp3TickActor.bHideOnDetailDrop))) continue;
                    updated += Tick(a, l, h, dt, tickType);
                    a = l.ActorAt(i);   // read again: the tick may have destroyed it (0x1043a161..0x1043a16e)
                    if (a == null) continue;
                    // bSpecialPaused follows the pause mode one tick late: the actor still ticks in the tick that sets it.
                    if (l.Has528(UEHp3TickLevel.bInSpecialPauseMode) && a.Has374(UEHp3TickActor.bPauseWithSpecial)) a.Set374(UEHp3TickActor.bSpecialPaused, true);
                    else a.Set374(UEHp3TickActor.bSpecialPaused, false);
                }
                while (l.NewlySpawned != null && updated != 0)
                {
                    var n = l.NewlySpawned; l.NewlySpawned = null; updated = 0;
                    for (; n != null; n = n.Next)
                        if (!TickedThisFrame(n.Actor, l) && !n.Actor.Has70(UEHp3TickActor.bDeleteMe)) updated += Tick(n.Actor, l, h, dt, tickType);
                }
                h.KarmaEndTick();
            }
            else if (h.IsPaused())
            {
                DropNewlySpawned(l);
                int updated = 1;
                for (int i = l.FirstDynamicActor; i < l.ActorCount; i++)
                {
                    var a = l.ActorAt(i);
                    if (a == null) continue;
                    if (h.PausedPlayerInput(a, dt)) SetTicked(a, l);
                    // The result of an always-ticking actor's Tick is dropped here (0x1043a492: no add).
                    else if (a.Has2C0(UEHp3TickActor.bAlwaysTick) && !a.Has70(UEHp3TickActor.bDeleteMe)) Tick(a, l, h, dt, tickType);
                    else SetTicked(a, l);
                }
                while (l.NewlySpawned != null && updated != 0)
                {
                    var n = l.NewlySpawned; l.NewlySpawned = null; updated = 0;
                    for (; n != null; n = n.Next)
                    {
                        if (TickedThisFrame(n.Actor, l) || n.Actor.Has70(UEHp3TickActor.bDeleteMe)) continue;
                        if (n.Actor.Has2C0(UEHp3TickActor.bAlwaysTick)) updated += Tick(n.Actor, l, h, dt, tickType);
                        else SetTicked(n.Actor, l);
                    }
                }
            }
            l.Ticked = l.Ticked == 0 ? 1 : 0;
            l.InTick = 0;
            h.CleanupDestroyed();
        }

        // What the level fork's boot calls once per frame: ULevel::Tick(LEVELTICK_All, DeltaSeconds) with the level's host.
        public static void TickLevel(UEHp3TickLevel level, float deltaSeconds) => LevelTick(level, level.Host, 2, deltaSeconds);

        // The virtual AActor::Tick (vtable +0x80): Engine.dll's six bodies.
        public static int Tick(UEHp3TickActor a, UEHp3TickLevel l, IUEHp3TickHost h, float dt, int tickType)
        {
            using var perf = UEHp3Perf.EnterD(UEHp3Perf.Phase.LtActor);   // HP3_PERF_DETAIL: the tick bodies' own part
            UEHp3Perf.AddD(UEHp3Perf.Count.ActorTick);
            switch (a.Kind)
            {
                case UEHp3TickKind.Controller: return ControllerTick(a, l, h, dt, tickType);
                case UEHp3TickKind.PlayerController: return PlayerControllerTick(a, l, h, dt, tickType);
                case UEHp3TickKind.Emitter:
                    // Original: Engine.dll ?Tick@AEmitter@@UAEHMW4ELevelTick@@@Z [HP3 0x10469050]: AActor::Tick, 0 returned as is;
                    // then the emitter's own part (UE2Emitter.Tick), and 1.
                    if (ActorTick(a, l, h, dt, tickType) == 0) return 0;
                    using (UEHp3Perf.Enter(UEHp3Perf.Phase.EmitterTick)) a.Emitter.Tick(dt, tickType);
                    return 1;
                case UEHp3TickKind.FluidSurface:
                    // Original: Engine.dll ?Tick@AFluidSurfaceInfo@@UAEHMW4ELevelTick@@@Z [HP3 0x104131c0]: the same shape.
                    if (ActorTick(a, l, h, dt, tickType) == 0) return 0;
                    h.FluidSurfaceUpdate(a, dt, tickType);
                    return 1;
                case UEHp3TickKind.SceneManager:
                    {
                        // Original: Engine.dll ?Tick@ASceneManager@@UAEHMW4ELevelTick@@@Z [HP3 thunk 0x1030b546, body 0x104cede0]
                        // AActor::Tick; its 0 is returned only while the scene is not running. A running scene with actions
                        // (SceneStarted, UpdateViewerFromPct, the sub-actions, SceneEnded [0x104cee62..0x104cf0c4]) is not
                        // ported: a scene runs only after script's SceneManager.Trigger, on a manager whose Actions is not empty.
                        int r = ActorTick(a, l, h, dt, tickType);
                        if (r == 0 && !a.Has430(1)) return 0;
                        if (a.Has430(1) && a.ActionsNum > 0)
                            throw new NotSupportedException("ASceneManager::Tick [HP3 0x104cede0]: a running scene with actions is not ported");
                        return 1;
                    }
                default: return ActorTick(a, l, h, dt, tickType);
            }
        }

        // The stasis test AActor::Tick and AController::Tick share: `who` idle for more than 5 seconds of level time, in a
        // standalone game. The subtraction and the compare are in double (0x10437a28..0x10437a45).
        static bool InStasis(UEHp3TickActor who, UEHp3TickActor flagsOf, UEHp3TickLevel l)
            => who.Has70(UEHp3TickActor.bStasis)
               && (who.Physics == 0 || who.Physics == 5 || flagsOf.Has70(UEHp3TickActor.bDoStasisRegardlessOfPhysics))
               && l.TimeSeconds - who.LastRenderTime > 5.0 && l.NetMode == 0;

        // Original: Engine.dll ?Tick@AActor@@UAEHMW4ELevelTick@@@Z [HP3 0x104379e0]
        public static int ActorTick(UEHp3TickActor a, UEHp3TickLevel l, IUEHp3TickHost h, float dt, int tickType)
        {
            if (InStasis(a, a, l)) { SetTicked(a, l); return 1; }
            if (!CheckOwnerUpdated(a, l)) return 0;
            SetTicked(a, l);
            if (tickType == 1 && !PlayerControlled(a, h)) return 1;
            h.UpdateAnimation(a, dt);
            if (a.RemoteRole == 3)   // ROLE_AutonomousProxy
            {
                object pc = h.GetTopPlayerController(a);
                if ((pc != null && h.LocalPlayerController(pc)) || a.Physics == 13) TickAuthoritativeV(a, l, h, dt);
                else
                {
                    EventTick(a, h, dt);
                    h.ProcessState(a, dt);
                    UpdateTimers(a, h, dt);
                    if (a.Has70(UEHp3TickActor.bDeleteMe)) return 1;
                    if (a.Physics != 0 && pc != null)
                    {
                        double late = (double)l.InfoTimeSeconds - h.ServerTimeStamp(pc);
                        if ((double)h.MaxResponseTime(pc) * 0.5f < late && h.ServerTimeStamp(pc) != 0f)
                        {
                            if (!(a.Velocity.x == 0f && a.Velocity.y == 0f && a.Velocity.z == 0f)) h.PerformPhysics(a, (float)late);
                            h.SetServerTimeStamp(pc, l.InfoTimeSeconds);
                        }
                    }
                }
            }
            else if (a.Role > 2) TickAuthoritativeV(a, l, h, dt);
            else if (a.Role == 2)
            {
                // ?TickSimulated@AActor@@UAEXM@Z [HP3 0x10436340] is `jmp vtable +0xe4` (TickAuthoritative); APawn's is its own.
                if (a.Kind == UEHp3TickKind.Pawn) h.TickSimulated(a, dt); else TickAuthoritativeV(a, l, h, dt);
            }
            else
            {
                if (a.Has70(UEHp3TickActor.bDeleteMe)) return 1;
                if (a.Physics == 2 || a.Physics == 5) h.PerformPhysics(a, dt);
            }
            if (!a.Has70(UEHp3TickActor.bDeleteMe))
            {
                if (a.Kind == UEHp3TickKind.Pawn) PawnTickSpecial(a, h, dt);
                // Original: Engine.dll ?TickSpecial@AProjector@@UAEXM@Z [HP3 0x10324080]
                else if (a.Kind == UEHp3TickKind.Projector) { if (a.Physics == 5) h.ProjectorSlot1A8(a); }
                else h.TickSpecial(a, dt);
            }
            return 1;
        }

        // Original: Engine.dll ?IsHumanControlled@APawn@@QAEHXZ [HP3 0x104709b0] — Controller->IsAPlayerController() (+0x18c)
        static bool HumanControlled(UEHp3TickActor p) => p.Link != null && p.Link.Kind == UEHp3TickKind.PlayerController;

        // Original: Engine.dll ?TickSpecial@APawn@@UAEXM@Z [HP3 0x10436a20]
        public static void PawnTickSpecial(UEHp3TickActor p, IUEHp3TickHost h, float dt)
        {
            using var perf = UEHp3Perf.EnterD(UEHp3Perf.Phase.LtSpecial);
            if (!p.Has2EC(UEHp3TickActor.bInterpolating) && p.Has5AC(UEHp3TickActor.bPhysicsAnimUpdate) && p.HasMesh)
                h.UpdateMovementAnimation(p, dt);
            if (p.Weapon != null && !p.Weapon.Has70(UEHp3TickActor.bDeleteMe))
            {
                // The weapon follows the pawn unless the local human player looks through this pawn's eyes.
                bool firstPerson = PlayerControlled(p, h) && HumanControlled(p) && ReferenceEquals(h.GetViewTarget(p.Link), p)
                                   && !p.Link.Has578(UEHp3TickActor.bBehindView);
                if (!firstPerson) h.FarMoveActor(p.Weapon, p.Location);
            }
            // ?eventUpdateEyeHeight@APawn@@QAEXM@Z [HP3 0x10323850]
            if ((p.Has408(UEHp3TickActor.bUpdateEyeheight) || HumanControlled(p)) && h.IsProbing(p, "UpdateEyeHeight")) h.Event(p, "UpdateEyeHeight", dt);
            if (p.Role == 4 && p.BreathTime > 0f)
            {
                double left = (double)p.BreathTime - dt;   // stored as float, compared in the register (0x10436b10..0x10436b16)
                p.BreathTime = (float)left;
                if (left < 0.001f) { p.BreathTime = 0f; h.Event(p, "BreathTimer", 0f); }   // ENGINE_BreathTimer: no IsProbing
            }
        }

        // Original: Engine.dll ?PlayerControlled@AActor@@UAEHXZ [HP3 0x10436380] (0);
        //           ?PlayerControlled@APawn@@UAEHXZ [HP3 0x104363a0] = ?IsLocallyControlled@APawn@@QAEHXZ [HP3 0x104709e0]
        static bool PlayerControlled(UEHp3TickActor a, IUEHp3TickHost h)
            => a.Kind == UEHp3TickKind.Pawn && a.Link != null && h.LocalPlayerController(a.Link);

        // Original: Engine.dll ?CheckOwnerUpdated@AActor@@UAEHXZ [HP3 0x10436480]; ?CheckOwnerUpdated@APawn@@UAEHXZ [HP3 0x10436510]
        // An actor whose owner (a pawn: owner, then controller) has not ticked this frame waits on the NewlySpawned list.
        //           ?CheckOwnerUpdated@AKConstraint@@UAEHXZ [HP3 0x103b4220]: owner, then the two constrained actors.
        public static bool CheckOwnerUpdated(UEHp3TickActor a, UEHp3TickLevel l)
        {
            if (a.Owner != null && !TickedThisFrame(a.Owner, l)) { Defer(a, l); return false; }
            if (a.Kind == UEHp3TickKind.Pawn && a.Link != null && !TickedThisFrame(a.Link, l)) { Defer(a, l); return false; }
            if (a.Kind == UEHp3TickKind.KConstraint)
            {
                if (a.Constraint1 != null && !TickedThisFrame(a.Constraint1, l)) { Defer(a, l); return false; }
                if (a.Constraint2 != null && !TickedThisFrame(a.Constraint2, l)) { Defer(a, l); return false; }
            }
            return true;
        }

        // Original: Engine.dll not exported: __ftol2 [HP3 0x105f8858] (the compiler's float-to-int helper; every `call 0x105f8858`)
        // Truncation to 64 bits, the low 32 kept; out of the 64-bit range or NaN gives 0.
        internal static int Ftol(double q) => Math.Abs(q) < 9.2233720368547758e18 ? unchecked((int)(long)q) : 0;

        // Original: Engine.dll ?eventTick@AActor@@QAEXM@Z [HP3 0x10320f20]
        static void EventTick(UEHp3TickActor a, IUEHp3TickHost h, float dt) { if (h.IsProbing(a, "Tick")) h.Event(a, "Tick", dt); }

        // The vtable +0xe4 call: ALineOfSightTrigger's override [HP3 0x1043a870] is AActor's, then its own part.
        static void TickAuthoritativeV(UEHp3TickActor a, UEHp3TickLevel l, IUEHp3TickHost h, float dt)
        {
            TickAuthoritative(a, l, h, dt);
            if (a.Kind == UEHp3TickKind.LineOfSightTrigger) h.LineOfSightTriggerTick(a);
        }

        // Original: Engine.dll ?TickAuthoritative@AActor@@UAEXM@Z [HP3 0x104378d0]
        public static void TickAuthoritative(UEHp3TickActor a, UEHp3TickLevel l, IUEHp3TickHost h, float dt)
        {
            EventTick(a, h, dt);
            h.ProcessState(a, dt);
            UpdateTimers(a, h, dt);
            if (a.LifeSpan != 0f)
            {
                double left = (double)a.LifeSpan - dt;     // stored as float, compared in the register (0x1043793e..0x10437959)
                a.LifeSpan = (float)left;
                if (left <= 0.0001f) { h.DestroyActor(a); return; }
            }
            if (!a.Has70(UEHp3TickActor.bDeleteMe) && a.Physics != 0 && a.Role != 3) h.PerformPhysics(a, dt);
        }

        // Original: Engine.dll ?UpdateTimers@AActor@@QAEXM@Z [HP3 0x104370e0]
        public static void UpdateTimers(UEHp3TickActor a, IUEHp3TickHost h, float dt)
        {
            using var perf = UEHp3Perf.EnterD(UEHp3Perf.Phase.LtTimers);
            if (!(a.TimerRate > 0f)) return;
            float counter = (float)((double)dt + a.TimerCounter);
            a.TimerCounter = counter;
            if (counter < a.TimerRate) return;               // an unordered compare goes on, as the original's
            if (a.TimerRate > 0f)
            {
                int passed = Ftol((double)counter / a.TimerRate);
                a.TimerCounter = (float)(counter - (double)passed * a.TimerRate);
                if (passed != 0 && !a.Has70(UEHp3TickActor.bTimerLoop)) a.TimerRate = 0f;
            }
            if (h.IsProbing(a, "Timer")) h.Event(a, "Timer", 0f);   // ?eventTimer@AActor@@QAEXXZ [HP3 0x10320d00]
        }

        // Original: Engine.dll ?Tick@AController@@UAEHMW4ELevelTick@@@Z [HP3 0x10436bb0]
        public static int ControllerTick(UEHp3TickActor c, UEHp3TickLevel l, IUEHp3TickHost h, float dt, int tickType)
        {
            var pawn = c.Link;
            // The pawn's stasis counts, with the CONTROLLER's bDoStasisRegardlessOfPhysics (ecx is still this->flags, 0x10436c14).
            if (c.Has70(UEHp3TickActor.bStasis) || tickType == 1 || (pawn != null && InStasis(pawn, c, l))) { SetTicked(c, l); return 1; }
            SetTicked(c, l);
            if (c.Role >= 2) TickAuthoritative(c, l, h, dt);
            if (c.Role == 4 && tickType == 2)
            {
                if (c.SightCounter < 0f)
                {
                    if (h.IsProbing(c, "EnemyNotVisible"))
                    {
                        h.CheckEnemyVisible(c);
                        c.SightCounter = (float)(Frand(h) * 0.1f + 0.05f);
                    }
                    else c.SightCounter = (float)(Frand(h) * 0.1f + c.SightCounter + 0.15f);
                }
                c.SightCounter = (float)((double)c.SightCounter - dt);
                pawn = c.Link;
                if (pawn != null && !pawn.Has70(UEHp3TickActor.bHidden) && !pawn.Has40C(UEHp3TickActor.bAmbientCreature)) h.ShowSelf(c);
            }
            pawn = c.Link;
            if (pawn != null)
            {
                if (pawn.Has2EC(UEHp3TickActor.bRotateToDesired)) h.RotateToward(pawn, c.Focus, c.FocalPoint);
                pawn = c.Link;
                c.Rotation = pawn.Rotation;
            }
            var mp = c.MonitoredPawn;
            if (mp == null) return 1;
            if (pawn == null || mp.Has70(UEHp3TickActor.bDeleteMe) || mp.Link == null) { h.Event(c, "MonitoredPawnAlert", 0f); return 1; }
            double far = SizeSquared(mp.Location.x - pawn.Location.x, mp.Location.y - pawn.Location.y, mp.Location.z - pawn.Location.z);
            bool alert = far > c.MonitorMaxDistSq;
            if (!alert)
            {
                float moved = (float)SizeSquared(mp.Location.x - c.MonitorStartLoc.x, mp.Location.y - c.MonitorStartLoc.y, mp.Location.z - c.MonitorStartLoc.z);
                alert = (double)c.MonitorMaxDistSq * 0.25f < moved;
                if (!alert)
                {
                    float speedSq = (float)SizeSquared(mp.Velocity.x, mp.Velocity.y, mp.Velocity.z);
                    mp = c.MonitoredPawn;
                    if (!((double)mp.GroundSpeed * 0.6f < speedSq)) return 1;
                    pawn = c.Link;
                    double dx = (double)c.MonitorStartLoc.x - pawn.Location.x, dy = (double)c.MonitorStartLoc.y - pawn.Location.y, dz = (double)c.MonitorStartLoc.z - pawn.Location.z;
                    double toward = (dy * mp.Velocity.y + dz * mp.Velocity.z) + dx * mp.Velocity.x;
                    if (!(toward > 0f)) return 1;
                    float gap = (float)SizeSquared(mp.Location.x - pawn.Location.x, mp.Location.y - pawn.Location.y, mp.Location.z - pawn.Location.z);
                    if (!((double)c.MonitorMaxDistSq * 0.25f < gap)) return 1;
                }
            }
            h.Event(c, "MonitoredPawnAlert", 0f);   // ?eventMonitoredPawnAlert@AController@@QAEXXZ [HP3 0x103264d0]: no IsProbing either
            return 1;
        }

        // Original: Engine.dll ?Tick@APlayerController@@UAEHMW4ELevelTick@@@Z [HP3 0x10437d30]
        // The local player's path. Not ported, loudly: a remote client's controller on a server (RemoteRole 3 and not
        // LocalPlayerController) and a client connected to a server (NetDriver->ServerConnection): HP3 is single player.
        public static int PlayerControllerTick(UEHp3TickActor c, UEHp3TickLevel l, IUEHp3TickHost h, float dt, int tickType)
        {
            c.TimeSinceLastFogChange = (float)((double)dt + c.TimeSinceLastFogChange);
            SetTicked(c, l);
            h.GetViewTarget(c);
            if (c.RemoteRole == 3 && !h.LocalPlayerController(c))
                throw new NotSupportedException("APlayerController::Tick: a remote client's controller [HP3 0x10437db2] is not ported");
            if (c.Role >= 2)
            {
                if (c.IsCamera && (c.ShowFlags & 0x800) == 0) return 1;
                if (c.HasPlayer)
                {
                    if (!c.HasPlayerInput) h.Event(c, "InitInputSystem", 0f);   // ?eventInitInputSystem@APlayerController@@QAEXXZ [HP3 0x10326fa0]
                    if (c.HasPlayerInput)
                    {
                        h.ReadInput(c, dt);
                        if (h.IsProbing(c, "PlayerTick")) h.Event(c, "PlayerTick", dt);   // ?eventPlayerTick@APlayerController@@QAEXM@Z [HP3 0x10326e20]
                        h.ReadInput(c, -1f);
                    }
                }
                h.ProcessState(c, dt);
                UpdateTimers(c, h, dt);
                if (c.Has70(UEHp3TickActor.bDeleteMe)) return 1;
                if (c.Physics != 0 && c.Role != 3) h.PerformPhysics(c, dt);
            }
            if (l.HasServerConnection) throw new NotSupportedException("APlayerController::Tick: a network client [HP3 0x10437f5d] is not ported");
            if (c.Role != 4 || tickType != 2) return 1;
            if (c.SightCounter < 0f) c.SightCounter = (float)((double)c.SightCounter + 0.2f);
            c.SightCounter = (float)((double)c.SightCounter - dt);
            if (c.Link != null && !c.Link.Has70(UEHp3TickActor.bHidden)) h.ShowSelf(c);
            return 1;
        }

        // Original: Core.dll ?appFrand@@YAMXZ [HP3 0x10118c40] — rand() * (1/32767 as float), left in the register.
        static double Frand(IUEHp3TickHost h) => h.Rand() * (double)BitConverter.Int32BitsToSingle(0x38000100);

        // ---- latent natives and their polls ------------------------------------------------------------------------
        public const int PollSleepId = 384, PollFinishAnimId = 385, PollFinishInterpolationId = 302, PollMoveToId = 501, PollMoveTowardId = 503,
            PollFinishRotationId = 509, PollWaitToSeeEnemyId = 511, PollWaitForLandingId = 528;

        // GNatives[LatentAction](DeltaSeconds), as AActor::ProcessState calls it [HP3 0x104d1dea], for the polls ported here.
        // FinishAnim's poll is 0x181 (AActor::StartAnimPoll writes it, [HP3 0x104cf777]). MoveTo / MoveToward [HP3 0x103febf0, 0x10402e00] set
        // 501 / 503; they and their polls are movement code: the PollMove seam.
        public static void PollLatent(UEHp3TickActor a, UEHp3TickLevel l, IUEHp3TickHost h, float dt)
        {
            switch (a.LatentAction)
            {
                case PollSleepId: PollSleep(a, dt); break;
                case PollFinishAnimId: PollFinishAnim(a, h); break;
                case PollFinishInterpolationId: PollFinishInterpolation(a); break;
                case PollFinishRotationId: PollFinishRotation(a); break;
                case PollWaitToSeeEnemyId: PollWaitToSeeEnemy(a, l); break;
                case PollWaitForLandingId: PollWaitForLanding(a, h, dt); break;
                case PollMoveToId: case PollMoveTowardId: h.PollMove(a, a.LatentAction, dt); break;
                default: throw new NotSupportedException($"HP3 latent poll {a.LatentAction} is not ported");
            }
        }

        // The pawn faces DesiredRotation.Yaw within 2000 units either way round (0x103ff8ad..0x103ff8ea, 0x103feb66..0x103feba3):
        // DesiredRotation.Yaw as stored, Rotation.Yaw masked to 16 bits; the absolute value is `neg`.
        static bool YawReached(UEHp3TickActor pawn)
        {
            int d = unchecked(pawn.DesiredRotation.Yaw - (pawn.Rotation.Yaw & 0xffff));
            int ad = d < 0 ? unchecked(-d) : d;
            return ad < 2000 || ad > 63535;
        }

        // Original: Engine.dll ?execFinishRotation@AController@@QAEXAAUFFrame@@QAX@Z [HP3 0x103fc7a0]
        public static void FinishRotation(UEHp3TickActor c) => c.LatentAction = PollFinishRotationId;

        // Original: Engine.dll ?execPollFinishRotation@AController@@QAEXAAUFFrame@@QAX@Z [HP3 0x103ff8a0]
        // The turning itself is physicsRotation's (the pawn's physics, stage 3); the poll only tests the yaw.
        public static void PollFinishRotation(UEHp3TickActor c) { if (c.Link == null || YawReached(c.Link)) c.LatentAction = 0; }

        // Original: Engine.dll ?execWaitForLanding@AController@@QAEXAAUFFrame@@QAX@Z [HP3 0x103fc2a0]
        public static void WaitForLanding(UEHp3TickActor c)
        {
            c.LatentFloat = 4f;
            if (c.Link != null && c.Link.Physics == 2) c.LatentAction = PollWaitForLandingId;   // PHYS_Falling
        }

        // Original: Engine.dll ?execPollWaitForLanding@AController@@QAEXAAUFFrame@@QAX@Z [HP3 0x103fd7c0]
        // Still falling after the 4 seconds: the LongFall event every poll (no IsProbing), the latent action kept.
        public static void PollWaitForLanding(UEHp3TickActor c, IUEHp3TickHost h, float dt)
        {
            if (c.Link != null && c.Link.Physics != 2) { c.LatentAction = 0; return; }
            double left = (double)c.LatentFloat - dt;
            c.LatentFloat = (float)left;
            if (left < 0f) h.Event(c, "LongFall", 0f);
        }

        // Original: Engine.dll ?execWaitToSeeEnemy@AAIController@@QAEXAAUFFrame@@QAX@Z [HP3 0x103fc5f0]
        // (the body reads three parameters and uses none)
        public static void WaitToSeeEnemy(UEHp3TickActor c)
        {
            if (c.Link == null || c.Enemy == null) return;
            c.Focus = c.Enemy;
            c.LatentAction = PollWaitToSeeEnemyId;
        }

        // Original: Engine.dll ?execPollWaitToSeeEnemy@AAIController@@QAEXAAUFFrame@@QAX@Z [HP3 0x103feb30]
        public static void PollWaitToSeeEnemy(UEHp3TickActor c, UEHp3TickLevel l)
        {
            if (c.Link == null || c.Enemy == null) { c.LatentAction = 0; return; }
            if ((double)l.InfoTimeSeconds - c.LastSeenTime > 0.1f) return;   // the enemy was last seen more than 0.1 s ago
            if (YawReached(c.Link)) c.LatentAction = 0;
        }

        // Original: Engine.dll ?execSleep@AActor@@QAEXAAUFFrame@@QAX@Z [HP3 0x104cf5c0]
        public static void Sleep(UEHp3TickActor a, float seconds) { a.LatentAction = PollSleepId; a.LatentFloat = seconds; }

        // Original: Engine.dll ?execPollSleep@AActor@@QAEXAAUFFrame@@QAX@Z [HP3 0x104cfa30]
        // The remainder is stored as float and compared in the register against half a tick.
        public static void PollSleep(UEHp3TickActor a, float dt)
        {
            double left = (double)a.LatentFloat - dt;
            a.LatentFloat = (float)left;
            if ((double)dt * 0.5 > left) a.LatentAction = 0;
        }

        // Original: Engine.dll ?execFinishAnim@AActor@@QAEXAAUFFrame@@QAX@Z [HP3 0x104cf650]
        // channel: the optional parameter; absent = DefaultAnimChannel. StartAnimPoll (+0xd8) sets the latent action.
        public static void FinishAnim(UEHp3TickActor a, IUEHp3TickHost h, int? channel) { a.LatentFloat = channel ?? a.DefaultAnimChannel; h.StartAnimPoll(a); }

        // Original: Engine.dll ?execPollFinishAnim@AActor@@QAEXAAUFFrame@@QAX@Z [HP3 0x104cfa80]
        public static void PollFinishAnim(UEHp3TickActor a, IUEHp3TickHost h) { if (h.CheckAnimFinished(a, Ftol(a.LatentFloat))) a.LatentAction = 0; }

        // Original: Engine.dll ?execFinishInterpolation@AActor@@QAEXAAUFFrame@@QAX@Z [HP3 0x104cf9e0]
        public static void FinishInterpolation(UEHp3TickActor a) => a.LatentAction = PollFinishInterpolationId;

        // Original: Engine.dll ?execPollFinishInterpolation@AActor@@QAEXAAUFFrame@@QAX@Z [HP3 0x104cfad0]
        public static void PollFinishInterpolation(UEHp3TickActor a) { if (!a.Has2EC(UEHp3TickActor.bInterpolating)) a.LatentAction = 0; }

        // Original: Engine.dll ?execSetTimer@AActor@@QAEXAAUFFrame@@QAX@Z [HP3 0x104d1770]
        public static void SetTimer(UEHp3TickActor a, float rate, bool loop)
        {
            a.TimerRate = rate;
            a.TimerCounter = 0f;
            a.F70 = (a.F70 & ~UEHp3TickActor.bTimerLoop) | (loop ? UEHp3TickActor.bTimerLoop : 0);
        }
    }
}
