// HP3 (D-93, stage 3 part 4): the pawn's own physics bodies, ported from the HP3 Engine.dll disassembly (UE2 bodies with
// KnowWonder's changes: MaxStepHeight, the slope push of physWalking, the ground friction override). Same conventions as
// UEHp3Physics.cs: x87 at 53 bits (FPCW 0x027F), a register value is a C# double, a store to a dword is a cast to float.
// Judge: tools/hp3/move_judge.py.
using System;
using HP1.UEScript.Render;
using Vector3 = HP1.UEScript.UEVector;

namespace HP1.UEScript
{
    public partial class UEHp3PawnActor
    {
        float _groundSpeed; public float GroundSpeed { get => Obj is null ? _groundSpeed : UEHp3View.F(Obj, K_GroundSpeed); set { if (Obj is null) _groundSpeed = value; else UEHp3View.Set(Obj, K_GroundSpeed, value); } }   // 0x470
        float _airSpeed; public float AirSpeed { get => Obj is null ? _airSpeed : UEHp3View.F(Obj, K_AirSpeed); set { if (Obj is null) _airSpeed = value; else UEHp3View.Set(Obj, K_AirSpeed, value); } }   // 0x478
        float _minFloorZ; public float fMinFloorZ { get => Obj is null ? _minFloorZ : UEHp3View.F(Obj, K_fMinFloorZ); set { if (Obj is null) _minFloorZ = value; else UEHp3View.Set(Obj, K_fMinFloorZ, value); } }   // 0x4a4
        Vector3 _floor; public Vector3 Floor { get => Obj is null ? _floor : UEHp3View.V(Obj, K_Floor); set { if (Obj is null) _floor = value; else UEHp3View.Set(Obj, K_Floor, value); } }   // 0x4c8
        float _groundFrictionOverride; public float GroundFrictionOverride { get => Obj is null ? _groundFrictionOverride : UEHp3View.F(Obj, K_GroundFrictionOverride); set { if (Obj is null) _groundFrictionOverride = value; else UEHp3View.Set(Obj, K_GroundFrictionOverride, value); } }   // 0x638
        bool _bOverrideGroundFriction; public bool bOverrideGroundFriction { get => Obj is null ? _bOverrideGroundFriction : UEHp3View.Z(Obj, K_bOverrideGroundFriction); set { if (Obj is null) _bOverrideGroundFriction = value; else UEHp3View.Set(Obj, K_bOverrideGroundFriction, value); } }   // 0x63c bit 0x1
        float _maxStepHeight; public float MaxStepHeight { get => Obj is null ? _maxStepHeight : UEHp3View.F(Obj, K_MaxStepHeight); set { if (Obj is null) _maxStepHeight = value; else UEHp3View.Set(Obj, K_MaxStepHeight, value); } }   // 0x648
        static readonly int K_GroundSpeed = UEHp3View.Key("GroundSpeed");
        static readonly int K_AirSpeed = UEHp3View.Key("AirSpeed");
        static readonly int K_fMinFloorZ = UEHp3View.Key("fMinFloorZ");
        static readonly int K_Floor = UEHp3View.Key("Floor");
        static readonly int K_GroundFrictionOverride = UEHp3View.Key("GroundFrictionOverride");
        static readonly int K_bOverrideGroundFriction = UEHp3View.Key("bOverrideGroundFriction");
        static readonly int K_MaxStepHeight = UEHp3View.Key("MaxStepHeight");
        float _maxMountHeight; public float MaxMountHeight { get => Obj is null ? _maxMountHeight : UEHp3View.F(Obj, K_MaxMountHeight); set { if (Obj is null) _maxMountHeight = value; else UEHp3View.Set(Obj, K_MaxMountHeight, value); } }   // 0x630
        bool _bUseStaticMeshSizeForMount; public bool bUseStaticMeshSizeForMount { get => Obj is null ? _bUseStaticMeshSizeForMount : UEHp3View.Z(Obj, K_bUseStaticMeshSizeForMount); set { if (Obj is null) _bUseStaticMeshSizeForMount = value; else UEHp3View.Set(Obj, K_bUseStaticMeshSizeForMount, value); } }   // 0x634 bit 1
        static readonly int K_MaxMountHeight = UEHp3View.Key("MaxMountHeight");
        static readonly int K_bUseStaticMeshSizeForMount = UEHp3View.Key("bUseStaticMeshSizeForMount");
        // part 5
        bool _bDirectHitWall; public bool bDirectHitWall { get => Obj is null ? _bDirectHitWall : UEHp3View.Z(Obj, K_bDirectHitWall); set { if (Obj is null) _bDirectHitWall = value; else UEHp3View.Set(Obj, K_bDirectHitWall, value); } }   // 0x40c bit 0x2
        float _crouchHeight; public float CrouchHeight { get => Obj is null ? _crouchHeight : UEHp3View.F(Obj, K_CrouchHeight); set { if (Obj is null) _crouchHeight = value; else UEHp3View.Set(Obj, K_CrouchHeight, value); } }   // 0x4d8
        float _crouchRadius; public float CrouchRadius { get => Obj is null ? _crouchRadius : UEHp3View.F(Obj, K_CrouchRadius); set { if (Obj is null) _crouchRadius = value; else UEHp3View.Set(Obj, K_CrouchRadius, value); } }   // 0x4dc
        float _health; public float Health { get => Obj is null ? _health : UEHp3View.F(Obj, K_Health); set { if (Obj is null) _health = value; else UEHp3View.Set(Obj, K_Health, value); } }   // 0x4e8
        static readonly int K_bDirectHitWall = UEHp3View.Key("bDirectHitWall");
        static readonly int K_CrouchHeight = UEHp3View.Key("CrouchHeight");
        static readonly int K_CrouchRadius = UEHp3View.Key("CrouchRadius");
        static readonly int K_Health = UEHp3View.Key("Health");
        // part 6
        float _airControl; public float AirControl { get => Obj is null ? _airControl : UEHp3View.F(Obj, K_AirControl); set { if (Obj is null) _airControl = value; else UEHp3View.Set(Obj, K_AirControl, value); } }   // 0x488
        static readonly int K_AirControl = UEHp3View.Key("AirControl");
    }

    // part 8: what physFlying reads
    public partial class UEHp3PawnActor
    {
        bool _bOverrideFlyFriction; public bool bOverrideFlyFriction { get => Obj is null ? _bOverrideFlyFriction : UEHp3View.Z(Obj, K_bOverrideFlyFriction); set { if (Obj is null) _bOverrideFlyFriction = value; else UEHp3View.Set(Obj, K_bOverrideFlyFriction, value); } }   // 0x644 bit 1
        static readonly int K_bOverrideFlyFriction = UEHp3View.Key("bOverrideFlyFriction");
        float _FlyFrictionOverride; public float FlyFrictionOverride { get => Obj is null ? _FlyFrictionOverride : UEHp3View.F(Obj, K_FlyFrictionOverride); set { if (Obj is null) _FlyFrictionOverride = value; else UEHp3View.Set(Obj, K_FlyFrictionOverride, value); } }   // 0x640
        static readonly int K_FlyFrictionOverride = UEHp3View.Key("FlyFrictionOverride");
    }

    public partial class UEHp3ControllerActor
    {
        bool _bIsPlayer; public bool bIsPlayer { get => Obj is null ? _bIsPlayer : UEHp3View.Z(Obj, K_bIsPlayer); set { if (Obj is null) _bIsPlayer = value; else UEHp3View.Set(Obj, K_bIsPlayer, value); } }   // 0x40c bit 1
        static readonly int K_bIsPlayer = UEHp3View.Key("bIsPlayer");
    }

    // part 7: what physicsRotation and smoothTurn read
    public partial class UEOctreeActor
    {
        bool _bSmoothDesiredRot; public bool bSmoothDesiredRot { get => Obj is null ? _bSmoothDesiredRot : UEHp3View.Z(Obj, K_bSmoothDesiredRot); set { if (Obj is null) _bSmoothDesiredRot = value; else UEHp3View.Set(Obj, K_bSmoothDesiredRot, value); } }   // 0x2ec bit 0x80000
        static readonly int K_bSmoothDesiredRot = UEHp3View.Key("bSmoothDesiredRot");
        UERotator _RotationalAcceleration; public UERotator RotationalAcceleration { get => Obj is null ? _RotationalAcceleration : UEHp3View.R(Obj, K_RotationalAcceleration); set { if (Obj is null) _RotationalAcceleration = value; else UEHp3View.Set(Obj, K_RotationalAcceleration, value); } }   // 0x2f0
        static readonly int K_RotationalAcceleration = UEHp3View.Key("RotationalAcceleration");
        float _fRotationalTightness; public float fRotationalTightness { get => Obj is null ? _fRotationalTightness : UEHp3View.F(Obj, K_fRotationalTightness); set { if (Obj is null) _fRotationalTightness = value; else UEHp3View.Set(Obj, K_fRotationalTightness, value); } }   // 0x2fc
        static readonly int K_fRotationalTightness = UEHp3View.Key("fRotationalTightness");
        float _currentYawVelocity; public float currentYawVelocity { get => Obj is null ? _currentYawVelocity : UEHp3View.F(Obj, K_currentYawVelocity); set { if (Obj is null) _currentYawVelocity = value; else UEHp3View.Set(Obj, K_currentYawVelocity, value); } }   // 0x300
        static readonly int K_currentYawVelocity = UEHp3View.Key("currentYawVelocity");
        float _currentPitchVelocity; public float currentPitchVelocity { get => Obj is null ? _currentPitchVelocity : UEHp3View.F(Obj, K_currentPitchVelocity); set { if (Obj is null) _currentPitchVelocity = value; else UEHp3View.Set(Obj, K_currentPitchVelocity, value); } }   // 0x304
        static readonly int K_currentPitchVelocity = UEHp3View.Key("currentPitchVelocity");
        float _currentRollVelocity; public float currentRollVelocity { get => Obj is null ? _currentRollVelocity : UEHp3View.F(Obj, K_currentRollVelocity); set { if (Obj is null) _currentRollVelocity = value; else UEHp3View.Set(Obj, K_currentRollVelocity, value); } }   // 0x308
        static readonly int K_currentRollVelocity = UEHp3View.Key("currentRollVelocity");
    }

    public partial class UEHp3PawnActor
    {
        bool _bRollToDesired; public bool bRollToDesired { get => Obj is null ? _bRollToDesired : UEHp3View.Z(Obj, K_bRollToDesired); set { if (Obj is null) _bRollToDesired = value; else UEHp3View.Set(Obj, K_bRollToDesired, value); } }   // 0x40c bit 0x10000
        static readonly int K_bRollToDesired = UEHp3View.Key("bRollToDesired");
        UEOctreeActor _OnLadder; public UEOctreeActor OnLadder { get => Obj is null ? _OnLadder : (UEOctreeActor)Views.Octree(UEHp3View.Get(Obj, K_OnLadder) as UEObject); set { if (Obj is null) _OnLadder = value; else UEHp3View.Set(Obj, K_OnLadder, UEHp3View.Obj(value)); } }   // 0x578
        static readonly int K_OnLadder = UEHp3View.Key("OnLadder");
        byte _Visibility; public byte Visibility { get => Obj is null ? _Visibility : UEHp3View.B(Obj, K_Visibility); set { if (Obj is null) _Visibility = value; else UEHp3View.Set(Obj, K_Visibility, value); } }   // 0x411
        static readonly int K_Visibility = UEHp3View.Key("Visibility");
        // AKWPawnNative::StepUpDownStairs: Pawn StepHeight 0x628, StepWidth 0x62c; Actor SavedPrePivot 0x2ac; KWPawnNative
        // vStepDiff 0x6a0 and its class default (GetDefaultActor)
        float _stepHeight; public float StepHeight { get => Obj is null ? _stepHeight : UEHp3View.F(Obj, K_StepHeight); set { if (Obj is null) _stepHeight = value; else UEHp3View.Set(Obj, K_StepHeight, value); } }   // 0x628
        float _stepWidth; public float StepWidth { get => Obj is null ? _stepWidth : UEHp3View.F(Obj, K_StepWidth); set { if (Obj is null) _stepWidth = value; else UEHp3View.Set(Obj, K_StepWidth, value); } }   // 0x62c
        Vector3 _savedPrePivot; public Vector3 SavedPrePivot { get => Obj is null ? _savedPrePivot : UEHp3View.V(Obj, K_SavedPrePivot); set { if (Obj is null) _savedPrePivot = value; else UEHp3View.Set(Obj, K_SavedPrePivot, value); } }   // 0x2ac
        Vector3 _vStepDiff; public Vector3 vStepDiff { get => Obj is null ? _vStepDiff : UEHp3View.V(Obj, K_vStepDiff); set { if (Obj is null) _vStepDiff = value; else UEHp3View.Set(Obj, K_vStepDiff, value); } }   // 0x6a0
        Vector3 _defaultStepDiff; public Vector3 DefaultStepDiff { get => Obj is null ? _defaultStepDiff : UEObject.ClassDefaultVector(Obj.Class, "vStepDiff") is { } v ? UEValue.AsVector3(v) : default; set => Unbound(_defaultStepDiff = value); }
        static readonly int K_StepHeight = UEHp3View.Key("StepHeight"), K_StepWidth = UEHp3View.Key("StepWidth"), K_SavedPrePivot = UEHp3View.Key("SavedPrePivot"), K_vStepDiff = UEHp3View.Key("vStepDiff");
    }

    public partial class UEHp3ControllerActor
    {
        UEOctreeActor _Enemy; public UEOctreeActor Enemy { get => Obj is null ? _Enemy : (UEOctreeActor)Views.Octree(UEHp3View.Get(Obj, K_Enemy) as UEObject); set { if (Obj is null) _Enemy = value; else UEHp3View.Set(Obj, K_Enemy, UEHp3View.Obj(value)); } }   // 0x474
        static readonly int K_Enemy = UEHp3View.Key("Enemy");
        UEOctreeActor _Focus; public UEOctreeActor Focus { get => Obj is null ? _Focus : (UEOctreeActor)Views.Octree(UEHp3View.Get(Obj, K_Focus) as UEObject); set { if (Obj is null) _Focus = value; else UEHp3View.Set(Obj, K_Focus, UEHp3View.Obj(value)); } }   // 0x44c
        static readonly int K_Focus = UEHp3View.Key("Focus");
        bool _bEnemyAcquired; public bool bEnemyAcquired { get => Obj is null ? _bEnemyAcquired : UEHp3View.Z(Obj, K_bEnemyAcquired); set { if (Obj is null) _bEnemyAcquired = value; else UEHp3View.Set(Obj, K_bEnemyAcquired, value); } }   // 0x40c bit 0x2000
        static readonly int K_bEnemyAcquired = UEHp3View.Key("bEnemyAcquired");
        int _AcquisitionYawRate; public int AcquisitionYawRate { get => Obj is null ? _AcquisitionYawRate : UEHp3View.I(Obj, K_AcquisitionYawRate); set { if (Obj is null) _AcquisitionYawRate = value; else UEHp3View.Set(Obj, K_AcquisitionYawRate, value); } }   // 0x470
        static readonly int K_AcquisitionYawRate = UEHp3View.Key("AcquisitionYawRate");
    }

    public partial class UEHp3VolumeActor
    {
        UEOctreeActor _MyLadderMarker; public UEOctreeActor MyLadderMarker { get => Obj is null ? _MyLadderMarker : (UEOctreeActor)Views.Octree(UEHp3View.Get(Obj, K_MyLadderMarker) as UEObject); set { if (Obj is null) _MyLadderMarker = value; else UEHp3View.Set(Obj, K_MyLadderMarker, UEHp3View.Obj(value)); } }   // LadderVolume 0x534
        static readonly int K_MyLadderMarker = UEHp3View.Key("MyLadderMarker");
        UERotator _WallDir; public UERotator WallDir { get => Obj is null ? _WallDir : UEHp3View.R(Obj, K_WallDir); set { if (Obj is null) _WallDir = value; else UEHp3View.Set(Obj, K_WallDir, value); } }   // LadderVolume 0x4fc
        static readonly int K_WallDir = UEHp3View.Key("WallDir");
    }

    public partial class UEHp3PhysicsVolumeActor
    {
        float _groundFriction; public float GroundFriction { get => Obj is null ? _groundFriction : UEHp3View.F(Obj, K_GroundFriction); set { if (Obj is null) _groundFriction = value; else UEHp3View.Set(Obj, K_GroundFriction, value); } }   // 0x48c
        bool _bAffectAllActors; public bool bAffectAllActors { get => Obj is null ? _bAffectAllActors : UEHp3View.Z(Obj, K_bAffectAllActors); set { if (Obj is null) _bAffectAllActors = value; else UEHp3View.Set(Obj, K_bAffectAllActors, value); } }   // 0x4cc bit 0x40
        static readonly int K_GroundFriction = UEHp3View.Key("GroundFriction");
        static readonly int K_bAffectAllActors = UEHp3View.Key("bAffectAllActors");
    }

    public partial class UEHp3DecorationActor
    {
        bool _bPushable; public bool bPushable { get => Obj is null ? _bPushable : UEHp3View.Z(Obj, K_bPushable); set { if (Obj is null) _bPushable = value; else UEHp3View.Set(Obj, K_bPushable, value); } }   // 0x3fc bit 0x1
        static readonly int K_bPushable = UEHp3View.Key("bPushable");
    }

    public partial class UEHp3ControllerActor
    {
        UEOctreeActor _pawn; public UEOctreeActor Pawn { get => Obj is null ? _pawn : (UEOctreeActor)Views.Octree(UEHp3View.Get(Obj, K_Pawn) as UEObject); set { if (Obj is null) _pawn = value; else UEHp3View.Set(Obj, K_Pawn, UEHp3View.Obj(value)); } }   // 0x3f8
        static readonly int K_Pawn = UEHp3View.Key("Pawn");
        Vector3 _destination; public Vector3 Destination { get => Obj is null ? _destination : UEHp3View.V(Obj, K_Destination); set { if (Obj is null) _destination = value; else UEHp3View.Set(Obj, K_Destination, value); } }   // 0x434
        float _minHitWall; public float MinHitWall { get => Obj is null ? _minHitWall : UEHp3View.F(Obj, K_MinHitWall); set { if (Obj is null) _minHitWall = value; else UEHp3View.Set(Obj, K_MinHitWall, value); } }   // 0x468
        static readonly int K_Destination = UEHp3View.Key("Destination");
        static readonly int K_MinHitWall = UEHp3View.Key("MinHitWall");
        // part 6
        bool _bNotifyApex; public bool bNotifyApex { get => Obj is null ? _bNotifyApex : UEHp3View.Z(Obj, K_bNotifyApex); set { if (Obj is null) _bNotifyApex = value; else UEHp3View.Set(Obj, K_bNotifyApex, value); } }   // 0x40c bit 0x400
        bool _bJumpOverWall; public bool bJumpOverWall { get => Obj is null ? _bJumpOverWall : UEHp3View.Z(Obj, K_bJumpOverWall); set { if (Obj is null) _bJumpOverWall = value; else UEHp3View.Set(Obj, K_bJumpOverWall, value); } }   // 0x40c bit 0x1000
        static readonly int K_bNotifyApex = UEHp3View.Key("bNotifyApex");
        static readonly int K_bJumpOverWall = UEHp3View.Key("bJumpOverWall");
        UEOctreeActor _moveTarget; public UEOctreeActor MoveTarget { get => Obj is null ? _moveTarget : (UEOctreeActor)Views.Octree(UEHp3View.Get(Obj, K_MoveTarget) as UEObject); set { if (Obj is null) _moveTarget = value; else UEHp3View.Set(Obj, K_MoveTarget, UEHp3View.Obj(value)); } }   // 0x42c
        static readonly int K_MoveTarget = UEHp3View.Key("MoveTarget");
        // CurrentPath (0x4e8, a ReachSpec) and its Start (ReachSpec +0x30); unbound: HasCurrentPath/_currentPathStart
        bool _hasCurrentPath; UEOctreeActor _currentPathStart;
        public bool HasCurrentPath { get => Obj is null ? _hasCurrentPath : UEHp3View.Get(Obj, K_CurrentPath) is UEObject; set => Unbound(_hasCurrentPath = value); }
        public UEOctreeActor CurrentPathStart { get => Obj is null ? _currentPathStart : (UEOctreeActor)Views.Octree(((UEObject)UEHp3View.Get(Obj, K_CurrentPath)).GetProp("Start") as UEObject); set => Unbound(_currentPathStart = value); }
        static readonly int K_CurrentPath = UEHp3View.Key("CurrentPath");
        bool _isAIController; public bool IsAIController { get => Obj is null ? _isAIController : UEInterpreter.ClassIsA(Obj.Class, "AIController"); set => _isAIController = value; }

        // AController vtable +0x1b4. Original: Engine.dll ?WantsLedgeCheck@APlayerController@@UAEHXZ [HP3 0x103fbc80]; AController's
        // own [HP3 0x103fcca0] reads the route (CurrentPath, MoveTarget) and is the host's (not ported: AI, stage 5).
        public bool WantsLedgeCheck(IUEHp3PhysHost h) => this is UEHp3PlayerControllerActor
            ? Pawn is UEHp3PawnActor p && (p.PawnFlags & 0x88) != 0
            : h.WantsLedgeCheck(this);
    }

    public static partial class UEHp3Physics
    {
        static bool HasNaN(Vector3 v) => float.IsNaN(v.x) || float.IsNaN(v.y) || float.IsNaN(v.z);   // Core ??9FVector [HP3 0x10103f50] (v != v)
        static double Size2D(Vector3 v) => Math.Sqrt((double)v.x * v.x + (double)v.y * v.y);           // Core ?Size2D@FVector [HP3 0x101041e0]

        // ?eventFalling@AActor@@QAEXXZ [HP3 0x10320cb0]
        static void EventFalling(IUEHp3PhysHost h, UEOctreeActor a) { if (h.IsProbing(a, "Falling")) h.Event(a, "Falling", null); }

        // Original: Core.dll ?appFrand@@YAMXZ [HP3 0x10118c40] — rand() * (1/32767 as float), left in the register.
        static double Frand(IUEHp3PhysHost h) => h.Rand() * (double)BitConverter.Int32BitsToSingle(0x38000100);

        // Original: Engine.dll ?SmoothHitWall@APawn@@UAEXVFVector@@PAVAActor@@@Z [HP3 0x1047f5f0] (APawn vtable +0x13c)
        // The controller hears it first (NotifyHitWall, a walking pawn's normal flattened); SafeNormal(Destination - Location)
        // is computed and not used.
        public static void PawnSmoothHitWall(IUEHp3PhysHost h, UEHp3PawnActor a, Vector3 hitNormal, UEOctreeActor hitActor)
        {
            if (a.Controller is UEHp3ControllerActor c)
            {
                if (a.Physics == 1) hitNormal.z = 0f;
                if (h.NotifyHitWall(c, hitNormal, hitActor)) return;
            }
            EventHitWall(h, a, hitNormal, hitActor);
        }

        // Original: Engine.dll ?CanCrouchWalk@APawn@@QAEHABVFVector@@0@Z [HP3 0x1047c3f0]
        // Both lines are raised by CrouchHeight - CollisionHeight: a zero-extent line that hits nothing actor-wise, then a
        // crouch-sized sweep that is clear, set bWantsToCrouch | bTryToUncrouch and UncrouchTime 0.5.
        static bool CanCrouchWalk(IUEHp3PhysHost h, UEHp3PawnActor a, Vector3 start, Vector3 end)
        {
            float rise = F((double)a.CrouchHeight - a.CollisionHeight);
            if ((a.PawnFlags & 0x200) == 0) return false;
            var hit = NewHit();
            var s = new Vector3(start.x, start.y, F((double)rise + start.z));
            var e = new Vector3(end.x, end.y, F((double)rise + end.z));
            UEHp3LineCheck.SingleLineCheck(h, hit, a, e, s, 0x286, default);
            if (hit.Actor != null) return false;
            UEHp3LineCheck.SingleLineCheck(h, hit, a, e, s, 0x86, new Vector3(a.CrouchRadius, a.CrouchRadius, a.CrouchHeight));
            if (hit.Time != 1f) return false;
            a.PawnFlags |= 0x140u;
            a.UncrouchTime = 0.5f;
            return true;
        }

        // Original: Engine.dll ?processHitWall@APawn@@UAEXVFVector@@PAVAActor@@@Z [HP3 0x104826d0] (APawn vtable +0x128)
        // KnowWonder's: not against a pawn; with a controller and no bDirectHitWall the wall counts only when the move heads into
        // it (dot with the direction to Destination <= MinHitWall) and NotifyHitWall declines; then an AI walker tries to crouch
        // under it, the pawn is moved down by MaxStepHeight, tries again, and the controller adjusts.
        public static void PawnProcessHitWall(IUEHp3PhysHost h, UEHp3PawnActor a, Vector3 hitNormal, UEOctreeActor hitActor)
        {
            if (hitActor == null || hitActor.IsPawnClass) return;
            if (!a.bDirectHitWall && a.Controller is UEHp3ControllerActor c)
            {
                if (IsZero(a.Acceleration)) return;
                Vector3 dir = UE2Math.SafeNormal(Sub(c.Destination, a.Location));
                if (a.Physics == 1)
                {
                    hitNormal = UE2Math.SafeNormal(new Vector3(hitNormal.x, hitNormal.y, 0f));
                    dir = UE2Math.SafeNormal(new Vector3(dir.x, dir.y, 0f));
                }
                double dot = ((double)hitNormal.y * dir.y + (double)hitNormal.x * dir.x) + (double)dir.z * hitNormal.z;
                if (dot > c.MinHitWall) return;
                if (h.NotifyHitWall(c, hitNormal, hitActor)) return;
                if (a.Physics != 2)
                {
                    bool tryCrouch = a.Physics == 1 && !IsHumanControlled(a) && (a.PawnFlags & 0x200) != 0 && (a.PawnFlags & 0x80) == 0;
                    float r = a.CollisionRadius;
                    if (tryCrouch && CanCrouchWalk(h, a, a.Location, new Vector3(F((double)F((double)r * dir.x) + a.Location.x), F((double)F((double)r * dir.y) + a.Location.y), F((double)F((double)r * dir.z) + a.Location.z)))) return;
                    h.MoveActor(a, new Vector3(0f, 0f, -a.MaxStepHeight), a.Rotation, NewHit(), false, false, false, false);
                    if (tryCrouch && CanCrouchWalk(h, a, a.Location, new Vector3(F((double)a.Location.x + F((double)r * dir.x)), F((double)a.Location.y + F((double)r * dir.y)), F((double)a.Location.z + F((double)r * dir.z))))) return;
                    if (a.Controller is UEHp3ControllerActor c2) h.AdjustFromWall(c2, hitNormal, hitActor);
                }
            }
            EventHitWall(h, a, hitNormal, hitActor);
        }

        // Original: Engine.dll ?FindSlopeRotation@APawn@@UAE?AVFRotator@@VFVector@@V2@@Z [HP3 0x1047af90] (APawn vtable +0x138)
        // AActor's body (called directly, thunk 0x103068f7) unless Physics is PHYS_Spider with a Controller: that branch
        // (Floor ^ Controller->Floor, FCoords::OrthoRotation [0x1047afd0..0x1047b041]) is refused, no shipped content enters
        // PHYS_Spider (tools/hp3/movement_census.py).
        public static UERotator PawnFindSlopeRotation(UEHp3PawnActor a, Vector3 floorNormal, UERotator newRotation)
        {
            if (a.Physics == 9 && a.Controller != null)
                throw new NotSupportedException($"HP3 APawn::FindSlopeRotation of a spider pawn with a controller [HP3 0x1047afd0] is not ported (actor {a.Name})");
            return FindSlopeRotation(floorNormal, newRotation);
        }

        // Original: Engine.dll ?processLanded@APawn@@UAEXVFVector@@PAVAActor@@MH@Z [HP3 0x104884a0] (APawn vtable +0x12c)
        // KnowWonder's: no floor under 0.9 of the cylinder within CollisionHeight * 0.2 + 8 -> FindSpot with 1.1 of it; if the
        // spot moved, the pawn is put there with a random push of up to 30 in X and Y (the game's rand stream) and nothing
        // else happens. Otherwise Floor, NotifyLanded / Landed, walking (Health > 0) or none, and a controller-less pawn that
        // stopped takes the slope rotation.
        public static void PawnProcessLanded(IUEHp3PhysHost h, UEHp3PawnActor a, Vector3 hitNormal, UEOctreeActor hitActor, float remainingTime, int iterations)
        {
            var hit = NewHit();
            Vector3 ce = a.GetCylinderExtent(), loc = a.Location;
            UEHp3LineCheck.SingleLineCheck(h, hit, a, new Vector3(loc.x, loc.y, F(loc.z - ((double)a.CollisionHeight * 0.2f + 8f))), loc, 0x297,
                new Vector3(F(ce.x * (double)0.9f), F(ce.y * (double)0.9f), F(ce.z * (double)0.9f)));
            if (hit.Time == 1f)
            {
                Vector3 spot = a.Location;
                ce = a.GetCylinderExtent();
                if (h.FindSpot(new Vector3(F(ce.x * (double)1.1f), F(ce.y * (double)1.1f), F(ce.z * (double)1.1f)), ref spot)
                    && (spot.x != a.Location.x || spot.y != a.Location.y || spot.z != a.Location.z))
                {
                    h.FarMoveActor(a, spot, false, false, false);
                    float vx = F(Frand(h) * 60f - 30f + a.Velocity.x);
                    a.Velocity = new Vector3(vx, a.Velocity.y, a.Velocity.z);
                    float vy = F(Frand(h) * 60f - 30f + a.Velocity.y);
                    a.Velocity = new Vector3(a.Velocity.x, vy, a.Velocity.z);
                    return;
                }
            }
            a.Floor = hitNormal;
            if (!(a.Controller is UEHp3ControllerActor c && h.NotifyLanded(c, hitNormal)) && h.IsProbing(a, "Landed")) h.Notify(a, "Landed", hitNormal, null);
            if (a.Physics == 2) h.SetPhysics(a, (byte)(a.Health > 0f ? 1 : 0), hitActor, hitNormal);
            if (a.Physics == 1) a.Acceleration = UE2Math.SafeNormal(a.Acceleration);
            StartNewPhysics(h, a, remainingTime, iterations);
            if (a.Controller == null && a.Physics == 0)
                h.MoveActor(a, default, h.FindSlopeRotation(a, hitNormal, a.Rotation), NewHit(), false, false, false, false);
        }

        // Original: Engine.dll ?stepUp@APawn@@UAEXVFVector@@00AAUFCheckResult@@@Z [HP3 0x104816b0] (APawn vtable +0x140)
        // KnowWonder's: Mount first; a floor-steep surface is climbed along the move (not while walking), a human pushing into a
        // bPushable decoration shares the velocity by mass and has no velocity update; a wall (|Normal.z| < 0.08) of a long enough
        // move (|Delta|^2 * Time > 144) is stepped over by MaxStepHeight.
        public static void PawnStepUp(IUEHp3PhysHost h, UEHp3PawnActor a, Vector3 gravDir, Vector3 desiredDir, Vector3 delta, UEOctreeCheckResult hit)
        {
            if (h.Mount(a, new Vector3(-gravDir.x, -gravDir.y, -gravDir.z), hit)) return;
            float stepHeight = a.MaxStepHeight;
            var stepDown = new Vector3(F((double)gravDir.x * stepHeight), F((double)gravDir.y * stepHeight), F((double)gravDir.z * stepHeight));
            float nz = hit.Normal.z;
            if (!(Math.Abs(nz) < 0.08f) && !(nz >= a.fMinFloorZ))
            {
                if (a.Physics != 1)
                {
                    float size = F(UE2Math.Size(delta));
                    h.MoveActor(a, new Vector3(delta.x, delta.y, F((double)size * nz + delta.z)), a.Rotation, hit, false, false, false, false);
                }
            }
            else
            {
                h.MoveActor(a, new Vector3(-stepDown.x, -stepDown.y, -stepDown.z), a.Rotation, hit, false, false, false, false);
                h.MoveActor(a, delta, a.Rotation, hit, false, false, false, false);
            }
            if (hit.Time < 1f)
            {
                Vector3 n = hit.Normal;
                if (IsHumanControlled(a) && hit.Actor is UEHp3DecorationActor deco && deco.bPushable
                    && ((double)desiredDir.y * n.y + (double)desiredDir.z * n.z) + (double)desiredDir.x * n.x < -0.9)
                {
                    a.PawnFlags |= 0x8000000u;
                    double k = a.Mass / ((double)deco.Mass + a.Mass);
                    a.Velocity = new Vector3(F(k * a.Velocity.x), F(k * a.Velocity.y), F(k * a.Velocity.z));
                    h.ProcessHitWall(a, n, deco);
                    if (a.Physics == 2) return;
                }
                else if (Math.Abs(hit.Normal.z) < 0.08f)
                {
                    double ss = UE2Math.SizeSquared(delta) * hit.Time;
                    if (ss > 144f)
                    {
                        h.MoveActor(a, stepDown, a.Rotation, hit, false, false, false, false);
                        float rest = F(1.0 - hit.Time);
                        h.StepUp(a, gravDir, desiredDir, new Vector3(F((double)rest * delta.x), F((double)delta.y * rest), F((double)delta.z * rest)), hit);
                        return;
                    }
                }
                // slide along the wall
                h.ProcessHitWall(a, hit.Normal, hit.Actor);
                if (a.Physics == 2) return;
                hit.Normal = UE2Math.SafeNormal(new Vector3(hit.Normal.x, hit.Normal.y, 0f));
                Vector3 oldHitNormal = hit.Normal, oldDelta = delta;
                n = hit.Normal;
                double dot = ((double)delta.y * n.y + (double)delta.z * n.z) + (double)delta.x * n.x;
                float dny = F(dot * n.y), dnx = F(dot * n.x);
                double z = delta.z - dot * n.z, y = (double)delta.y - dny;
                float x = F((double)delta.x - dnx), f = F(1.0 - hit.Time);
                float zf = F(z * f), xf = F((double)x * f);
                double yf = y * f;
                delta = new Vector3(xf, F(yf), zf);
                double back = ((double)oldDelta.y * yf + (double)oldDelta.z * zf) + (double)xf * oldDelta.x;
                if (back >= 0.0)
                {
                    h.MoveActor(a, delta, a.Rotation, hit, false, false, false, false);
                    if (hit.Time < 1f)
                    {
                        h.ProcessHitWall(a, hit.Normal, hit.Actor);
                        if (a.Physics == 2) return;
                        TwoWallAdjust(desiredDir, ref delta, hit.Normal, oldHitNormal, hit.Time);
                        h.MoveActor(a, delta, a.Rotation, hit, false, false, false, false);
                    }
                }
            }
            h.MoveActor(a, stepDown, a.Rotation, hit, false, false, false, false);
        }

        // Original: Engine.dll ?physWalking@APawn@@QAEXMH@Z [HP3 0x10486910]
        // KnowWonder's: the down trace is MaxStepHeight + 2 long, a floor steeper than fMinFloorZ under a move into it
        // pushes the pawn back along the floor, a floor flatter than that slides the pawn down by gravity scaled by the
        // ground friction. The zone velocity counts for a human, a fast zone or a bAffectAllActors volume. ebx is 0 at the
        // loop exit, so Velocity.z ends 0 there.
        public static void PhysWalking(IUEHp3PhysHost h, UEHp3PawnActor a, float deltaTime, int iterations)
        {
            if (a.Controller == null) return;
            a.Velocity = new Vector3(a.Velocity.x, a.Velocity.y, 0f);
            a.Acceleration = new Vector3(a.Acceleration.x, a.Acceleration.y, 0f);
            if (HasNaN(a.Acceleration)) a.Acceleration = default;
            if (HasNaN(a.Velocity)) a.Velocity = default;
            if (HasNaN(a.ConstantAcceleration)) a.ConstantAcceleration = default;
            var sum = new Vector3(F((double)a.ConstantAcceleration.x + a.Acceleration.x), F((double)a.ConstantAcceleration.y + a.Acceleration.y), 0f);
            Vector3 accelDir = IsZero(sum) ? sum : UE2Math.SafeNormal(sum);
            CalcVelocity(h, a, accelDir, deltaTime, a.GroundSpeed, a.bOverrideGroundFriction ? a.GroundFrictionOverride : a.PhysicsVolume.GroundFriction, 0, true, false);
            Vector3 desiredMove = a.Velocity;
            if (UE2Math.SizeSquared(a.PhysicsVolume.ZoneVelocity) > 0.0
                && (IsHumanControlled(a) || UE2Math.SizeSquared(a.PhysicsVolume.ZoneVelocity) > 10000.0 || a.PhysicsVolume.bAffectAllActors))
            {
                Vector3 zv = a.PhysicsVolume.ZoneVelocity;
                float zz = F((double)zv.z * 25f * deltaTime), zy = F((double)zv.y * 25f * deltaTime), zx = F((double)F((double)zv.x * 25f) * deltaTime);
                desiredMove = new Vector3(F((double)zx + desiredMove.x), F((double)desiredMove.y + zy), F((double)zz + desiredMove.z));
            }
            desiredMove.z = 0f;
            var gravDir = new Vector3(0f, 0f, a.PhysicsVolume.Gravity.z > 0f ? 1f : -1f);
            float stepDown = F((double)a.MaxStepHeight + 2f);
            var down = new Vector3(F((double)gravDir.x * stepDown), F((double)gravDir.y * stepDown), F((double)gravDir.z * stepDown));
            Vector3 oldFloor = a.Floor, startLocation = a.Location;
            UEOctreeActor oldBase = a.Base;
            UEOctreeCheckResult hit = NewHit();
            a.bJustTeleported = false;
            int bCheckedFall = 0, bMustJump = 0;
            float remainingTime = deltaTime, timeTick = 0f;
            Vector3 delta = default;
            while (remainingTime > 0f && iterations < 8 && a.Controller != null)
            {
                iterations++;
                timeTick = remainingTime;
                if (remainingTime > 0.05f) { double half = remainingTime * 0.5; timeTick = 0.05f > half || double.IsNaN(half) ? F(half) : 0.05f; }
                remainingTime = F((double)remainingTime - timeTick);
                Vector3 oldLocation = a.Location;
                delta = new Vector3(F((double)desiredMove.x * timeTick), F((double)desiredMove.y * timeTick), F((double)timeTick * desiredMove.z));
                if (UEHp3MoveActor.IsNearlyZero(delta)) remainingTime = 0f;
                else
                {
                    if (a.Controller != null && ((UEHp3ControllerActor)a.Controller).WantsLedgeCheck(h))
                    {
                        delta = h.CheckForLedges(a, accelDir, delta, gravDir, ref bCheckedFall, ref bMustJump);
                        if (((UEHp3ControllerActor)a.Controller).MoveTimer == -1f) remainingTime = 0f;
                    }
                    h.MoveActor(a, delta, a.Rotation, hit, false, false, false, false);
                    if (hit.Time < 1f)
                    {
                        float deltaLen = F(UE2Math.Size(delta));
                        Vector3 desiredDir = UE2Math.Div(delta, deltaLen);
                        float f = F(1.0 - hit.Time);
                        h.StepUp(a, gravDir, desiredDir, new Vector3(F((double)delta.x * f), F((double)delta.y * f), F((double)delta.z * f)), hit);
                        if (a.Physics == 2)
                        {
                            double r = Size2D(Sub(a.Location, oldLocation)) / deltaLen;
                            if (!(1.0 > r) && !double.IsNaN(r)) r = 1.0;
                            remainingTime = F((1.0 - r) * timeTick + remainingTime);
                            EventFalling(h, a);
                            if (a.Physics == 4)
                            {
                                a.Velocity = new Vector3(0f, 0f, a.AirSpeed);
                                a.Acceleration = new Vector3(0f, 0f, a.AccelRate);
                            }
                            StartNewPhysics(h, a, remainingTime, iterations);
                            return;
                        }
                    }
                    if (a.Physics == 3) { h.StartSwimming(a, startLocation, a.Velocity, timeTick, remainingTime, iterations); return; }
                }

                // the floor: out of it first if the centre line is inside it, then down by MaxStepHeight + 2
                Vector3 loc = a.Location;
                UEHp3LineCheck.SingleLineCheck(h, hit, a, new Vector3(loc.x, loc.y, F((double)loc.z - a.CollisionHeight)), loc, 0x204, default);
                if (hit.Time < 1f)
                {
                    loc = a.Location;
                    UEHp3LineCheck.SingleLineCheck(h, hit, a, new Vector3(loc.x, loc.y, F((double)loc.z - a.CollisionHeight)), loc, 0xdf, new Vector3(a.CollisionRadius, a.CollisionRadius, 2f));
                    h.MoveActor(a, new Vector3(0f, 0f, F((1.0 - hit.Time) * a.CollisionHeight + 2f)), a.Rotation, hit, false, false, false, false);
                }
                loc = a.Location;
                UEHp3LineCheck.SingleLineCheck(h, hit, a, new Vector3(F((double)down.x + loc.x), F((double)down.y + loc.y), F((double)down.z + loc.z)), loc, 0xdf, a.GetCylinderExtent());
                float floorDist = F(((double)a.MaxStepHeight + 2f) * hit.Time);
                a.Floor = hit.Normal;
                Vector3 n = hit.Normal;
                if (n.z < a.fMinFloorZ && !UEHp3MoveActor.IsNearlyZero(delta) && ((double)delta.z * n.z + (double)n.y * delta.y) + (double)n.x * delta.x < 0.0)
                {
                    double hgt = a.MaxStepHeight;
                    double d = ((double)n.y + n.x) * 0.0 + hgt * n.z;
                    float ny = F(n.y * d), nx = F(d * n.x);
                    h.MoveActor(a, new Vector3(nx, ny, F((hgt - n.z * d) * -1.0)), a.Rotation, hit, false, false, false, false);
                    if (hit.Actor != a.Base && a.Physics == 1) h.SetBase(a, hit.Actor, hit.Normal, true);
                }
                else if (hit.Time < 1f && (hit.Actor != a.Base || floorDist > 2.4f))
                {
                    h.MoveActor(a, down, a.Rotation, hit, false, false, false, false);
                    if (hit.Actor != a.Base && a.Physics == 1) h.SetBase(a, hit.Actor, hit.Normal, true);
                }
                else if (floorDist < 1.9f)
                {
                    Vector3 keep = hit.Normal;
                    h.MoveActor(a, new Vector3(0f, 0f, F(((double)1.9f + 2.4f) * 0.5 - floorDist)), a.Rotation, hit, false, false, false, false);
                    hit.Time = 0f; hit.Normal = keep;
                }
                if (a.Physics == 3) { h.StartSwimming(a, startLocation, a.Velocity, timeTick, remainingTime, iterations); return; }
                if (bMustJump == 0)
                {
                    if (hit.Time < 1f && !(hit.Normal.z < a.fMinFloorZ || float.IsNaN(hit.Normal.z)))
                    {
                        // on the floor: a slope flatter than the friction holds slides the pawn down it
                        float friction = a.bOverrideGroundFriction ? a.GroundFrictionOverride : a.PhysicsVolume.GroundFriction;
                        n = hit.Normal;
                        if (n.z < 1f && (double)friction * n.z < 3.3f)
                        {
                            float m2 = F(2.0 * (0.5f < friction || float.IsNaN(friction) ? friction : 0.5f));   // FUN_103dab80 (a < b ? b : a), then st + st
                            Vector3 g = a.PhysicsVolume.Gravity;
                            g = UE2Math.Div(new Vector3(F((double)deltaTime * g.x), F((double)deltaTime * g.y), F((double)deltaTime * g.z)), m2);   // FUN_1031a3f0 (float * FVector)
                            double gz = (double)deltaTime * g.z, gy = (double)deltaTime * g.y, gx = (double)deltaTime * g.x;
                            double dot = (gz * n.z + n.y * gy) + gx * n.x;
                            float sy2 = F(n.y * dot), sx2 = F(dot * n.x);
                            double sz = gz - n.z * dot, sy = gy - sy2, sx = gx - sx2;
                            delta = new Vector3(F(sx), F(sy), F(sz));
                            if (!(((double)delta.x * gx + sy * gy) + sz * gz < 0.0 || double.IsNaN(((double)delta.x * gx + sy * gy) + sz * gz)))
                                h.MoveActor(a, delta, a.Rotation, hit, false, false, false, false);
                            if (a.Physics == 3) { h.StartSwimming(a, startLocation, a.Velocity, timeTick, remainingTime, iterations); return; }
                        }
                        continue;
                    }
                    if ((a.PawnFlags & 0x2000) != 0 && bCheckedFall == 0 && a.Controller != null && h.IsProbing(a.Controller, "MayFall"))
                        if (h.IsProbing(a.Controller, "MayFall")) h.Event(a.Controller, "MayFall", null);   // ?eventMayFall@AController@@QAEXXZ [HP3 0x10326aa0]
                }

                // no floor: stop at the ledge, or fall
                uint flags = a.PawnFlags;
                if (!a.bJustTeleported && bMustJump == 0 && ((flags & 0x2000) == 0 || ((flags & 0x10000000) == 0 && (flags & 0x88) != 0)))
                {
                    a.Velocity = default; a.Acceleration = default;
                    h.FarMoveActor(a, startLocation, false, false, false);
                    if (oldBase != null && (oldBase.bStatic || oldBase.bWorldGeometry || !oldBase.bMovable)) h.SetBase(a, oldBase, oldFloor, true);
                    if (a.Controller != null) ((UEHp3ControllerActor)a.Controller).MoveTimer = -1f;
                    return;
                }
                float len = F(UE2Math.Size(delta)), dist = F(Size2D(Sub(a.Location, oldLocation)));
                if (len == 0f) remainingTime = 0f;
                else
                {
                    double r = (double)dist / len;
                    if (!(1.0 > r) && !double.IsNaN(r)) r = 1.0;
                    remainingTime = F((1.0 - r) * timeTick + remainingTime);
                }
                a.Velocity = new Vector3(a.Velocity.x, a.Velocity.y, 0f);
                EventFalling(h, a);
                if (a.Physics == 1) h.SetPhysics(a, 2, null, new Vector3(0f, 0f, 1f));
                StartNewPhysics(h, a, remainingTime, iterations);
                return;
            }
            if (!a.bJustTeleported && (a.PawnFlags & 0x8000000) == 0) a.Velocity = UE2Math.Div(Sub(a.Location, startLocation), deltaTime);
            a.Velocity = new Vector3(a.Velocity.x, a.Velocity.y, 0f);
            a.PawnFlags &= ~0x8000000u;
        }

        // Original: Engine.dll ?NewFallVelocity@APawn@@QAE?AVFVector@@V2@0M@Z [HP3 0x10483640] (thunk 0x103022de)
        // Half the step's acceleration, net of buoyancy, on top of the velocity slowed by the fluid friction.
        static Vector3 NewFallVelocity(IUEHp3PhysHost h, UEHp3PawnActor a, Vector3 oldVelocity, Vector3 acceleration, float timeTick)
        {
            GetNetBuoyancy(h, a, out float netBuoyancy, out float netFluidFriction);
            double g = 1.0 - (double)netBuoyancy / a.Mass;
            double gx = g * acceleration.x;
            float gy = F(g * acceleration.y), gz = F(g * acceleration.z);
            float dx = F(gx * 0.5 * timeTick);
            double dy = (double)gy * 0.5 * timeTick, dz = (double)F((double)gz * 0.5) * timeTick;
            double k = 1.0 - (double)netFluidFriction * timeTick;
            float vy = F(oldVelocity.y * k), vz = F(oldVelocity.z * k);
            return new Vector3(F(oldVelocity.x * k + dx), F(vy + dy), F(vz + dz));
        }

        // Original: Engine.dll ?physFalling@APawn@@QAEXMH@Z [HP3 0x1048a930] (APawn vtable +0x130)
        // AirControl steers the fall (cut to 0.05 when a sweep ahead touches an actor); at most 8 steps of at most 0.05 s. A floor
        // (Normal.Z >= fMinFloorZ) lands; a wall is Mount's, or an AI's with no acceleration turns its velocity into acceleration,
        // or processHitWall's. Acceleration is put back only when the loop ends by itself. (A zero second-hit normal writes a log line.)
        public static void PawnPhysFalling(IUEHp3PhysHost h, UEHp3PawnActor a, float deltaTime, int iterations)
        {
            Vector3 oldAcceleration = a.Acceleration;
            float tickAirControl = a.AirControl, limitSpeed = 0f;
            UEOctreeCheckResult hit = NewHit();
            a.Acceleration = new Vector3(a.Acceleration.x, a.Acceleration.y, 0f);
            if (tickAirControl > 0.05f)
            {
                // 0x1048a9d2: is the way the air control would take blocked by an actor?
                Vector3 dir = UE2Math.SafeNormal(a.Acceleration);
                double s = (double)tickAirControl * a.AccelRate;
                float sx = F(s * dir.x);
                float ey = F((s * dir.y + a.Velocity.y) * deltaTime), ex = F(((double)sx + a.Velocity.x) * deltaTime);
                Vector3 loc = a.Location;
                UEHp3LineCheck.SingleLineCheck(h, hit, a, new Vector3(F((double)ex + loc.x), F((double)ey + loc.y), loc.z), loc, 0x286,
                    new Vector3(a.CollisionRadius, a.CollisionRadius, a.CollisionHeight));
                if (hit.Actor != null) tickAirControl = 0.05f;
            }
            float maxAccel = F((double)tickAirControl * a.AccelRate);
            double speed = Size2D(a.Velocity);
            if (speed < 10.0 && tickAirControl > 0f) maxAccel = F((10.0 - speed) / deltaTime + maxAccel);
            else if (!(speed < a.GroundSpeed) && !double.IsNaN(speed) && !float.IsNaN(a.GroundSpeed))
            {
                if (tickAirControl > 0.05f || float.IsNaN(tickAirControl)) limitSpeed = F(speed);
                else maxAccel = 1f;
            }
            if ((double)maxAccel * maxAccel < F(UE2Math.SizeSquared(a.Acceleration)))
            {
                Vector3 d = UE2Math.SafeNormal(a.Acceleration);
                a.Acceleration = new Vector3(F((double)maxAccel * d.x), F((double)maxAccel * d.y), F((double)maxAccel * d.z));
            }
            float remainingTime = deltaTime;
            while (remainingTime > 0f && iterations < 8)
            {
                iterations++;
                float timeTick = remainingTime;
                if (remainingTime > 0.05f) { double half = remainingTime * 0.5; timeTick = 0.05f < half ? 0.05f : F(half); }
                remainingTime = F((double)remainingTime - timeTick);
                Vector3 oldLocation = a.Location;
                a.bJustTeleported = false;
                Vector3 oldVelocity = a.Velocity;
                Vector3 g = a.PhysicsVolume.Gravity, acc = a.Acceleration, ca = a.ConstantAcceleration;
                var accel = new Vector3(F((double)F((double)acc.x + g.x) + ca.x), F((double)F((double)g.y + acc.y) + ca.y), F(((double)g.z + acc.z) + ca.z));
                a.Velocity = NewFallVelocity(h, a, a.Velocity, accel, timeTick);
                if (h.IsProbing(a, "ModifyVelocity")) h.ModifyVelocity(a, timeTick, oldVelocity);
                if (a.Controller is UEHp3ControllerActor c && c.bNotifyApex && a.Velocity.z <= 0f)
                {
                    a.bJustTeleported = true;
                    c.bNotifyApex = false;
                    h.NotifyJumpApex((UEHp3ControllerActor)a.Controller);
                    ((UEHp3ControllerActor)a.Controller).bJumpOverWall = false;
                }
                if (limitSpeed != 0f)
                {
                    // 0x1048adea: the horizontal speed kept at what it was when the fall began
                    var v2 = new Vector3(a.Velocity.x, a.Velocity.y, 0f);
                    if ((double)limitSpeed * limitSpeed < F(UE2Math.SizeSquared(v2)))
                    {
                        Vector3 d = UE2Math.SafeNormal(v2);
                        a.Velocity = new Vector3(F((double)d.x * limitSpeed), F((double)d.y * limitSpeed), a.Velocity.z);
                    }
                }
                Vector3 zv = a.PhysicsVolume.ZoneVelocity;
                var adjusted = new Vector3(F((double)F((double)a.Velocity.x + zv.x) * timeTick), F((double)F((double)zv.y + a.Velocity.y) * timeTick),
                    F(((double)zv.z + a.Velocity.z) * timeTick));
                Move(h, a, adjusted, hit);
                if (a.bDeleteMe) return;
                if (a.Physics == 3)
                {
                    remainingTime = F((1.0 - hit.Time) * timeTick + remainingTime);
                    h.StartSwimming(a, oldLocation, oldVelocity, timeTick, remainingTime, iterations);
                    return;
                }
                if (hit.Time < 1f)
                {
                    if (hit.Normal.z >= a.fMinFloorZ)
                    {
                        remainingTime = F((1.0 - hit.Time) * timeTick + remainingTime);
                        if (!a.bJustTeleported && hit.Time > 0.1f)
                        {
                            double moved = (double)hit.Time * timeTick;
                            if (moved > (double)0.003f) a.Velocity = UE2Math.Div(Sub(a.Location, oldLocation), F(moved));
                        }
                        h.ProcessLanded(a, hit.Normal, hit.Actor, remainingTime, iterations);
                        return;
                    }
                    if (h.Mount(a, new Vector3(0f, 0f, 1f), hit)) return;
                    if (oldAcceleration.x == 0f && oldAcceleration.y == 0f && oldAcceleration.z == 0f && a.Controller is UEHp3ControllerActor ai && ai.IsAIController)
                    {
                        // 0x1048b0fb: Cast<AAIController>(Controller) (FUN_1047f010 [HP3 0x1047f010], thunk 0x1030b6c2)
                        a.Acceleration = new Vector3(a.Velocity.x, a.Velocity.y, 0f);
                        Vector3 d = UE2Math.SafeNormal(a.Acceleration);
                        double r = a.AccelRate;
                        a.Acceleration = new Vector3(F(r * d.x), F(r * d.y), F(r * d.z));
                        oldAcceleration = a.Acceleration;
                    }
                    else h.ProcessHitWall(a, hit.Normal, hit.Actor);
                    Vector3 oldHitNormal = hit.Normal, n = hit.Normal;
                    double dot = ((double)adjusted.z * n.z + (double)n.y * adjusted.y) + (double)n.x * adjusted.x;
                    double rz = adjusted.z - n.z * dot, ry = (double)adjusted.y - F(n.y * dot);
                    float rx = F((double)adjusted.x - F(n.x * dot)), t = F(1.0 - hit.Time);
                    double dyU = ry * t;                                            // the y stays in the register for the test
                    var delta = new Vector3(F((double)rx * t), F(dyU), F(rz * t));
                    if (((double)adjusted.z * delta.z + (double)adjusted.y * dyU) + (double)delta.x * adjusted.x >= 0.0)
                    {
                        Move(h, a, delta, hit);
                        if (hit.Time < 1f)
                        {
                            if (hit.Normal.z >= a.fMinFloorZ) { h.ProcessLanded(a, hit.Normal, hit.Actor, 0f, iterations); return; }
                            h.ProcessHitWall(a, hit.Normal, hit.Actor);
                            Vector3 desiredDir = UE2Math.SafeNormal(adjusted);
                            TwoWallAdjust(desiredDir, ref delta, hit.Normal, oldHitNormal, hit.Time);
                            bool bDitch = oldHitNormal.z > 0f && hit.Normal.z > 0f && delta.z == 0f
                                && ((double)oldHitNormal.z * hit.Normal.z + (double)oldHitNormal.y * hit.Normal.y) + (double)oldHitNormal.x * hit.Normal.x < 0.0;
                            Move(h, a, delta, hit);
                            if (bDitch || hit.Normal.z >= a.fMinFloorZ) { h.ProcessLanded(a, hit.Normal, hit.Actor, 0f, iterations); return; }
                        }
                    }
                    float oldZ = oldVelocity.z;
                    oldVelocity = UE2Math.Div(Sub(a.Location, oldLocation), timeTick);
                    oldVelocity.z = oldZ;
                }
                if (a.bJustTeleported) continue;
                a.Velocity = Sub(UE2Math.Div(Sub(a.Location, oldLocation), timeTick), a.PhysicsVolume.ZoneVelocity);
                if (a.Velocity.z < oldVelocity.z || oldVelocity.z >= 0f)
                    a.Velocity = new Vector3(F((double)F(2.0 * a.Velocity.x) - oldVelocity.x), F((double)F(2.0 * a.Velocity.y) - oldVelocity.y), F(2.0 * a.Velocity.z - oldVelocity.z));
                double terminal = a.PhysicsVolume.TerminalVelocity;
                if (F(UE2Math.SizeSquared(a.Velocity)) > terminal * terminal)
                {
                    Vector3 d = UE2Math.SafeNormal(a.Velocity);
                    terminal = a.PhysicsVolume.TerminalVelocity;
                    a.Velocity = new Vector3(F(terminal * d.x), F(terminal * d.y), F(terminal * d.z));
                }
            }
            a.Acceleration = oldAcceleration;
        }

        // Original: Core.dll ?appRound@@YAHM@Z [HP3 Core 0x10118cb0]   _ftol2(floor((double)f + 0.5))
        static int AppRound(float f) => UE2Math.Ftol(Math.Floor((double)f + 0.5));

        static int Abs(int v) => v < 0 ? unchecked(-v) : v;        // cdq; xor; sub (int.MinValue stays)

        // Original: Engine.dll ?smoothTurn@AActor@@QAEHHHHMHAAM@Z [HP3 0x1047fa40] (thunk 0x10301177)
        // The turn's velocity grows by the acceleration, is clamped to the rate and to fRotationalTightness times the angle
        // left, and fixedTurn moves by velocity * DeltaTime.
        static int SmoothTurn(UEOctreeActor a, int current, int desired, int deltaRate, float deltaTime, int accel, ref float velocity)
        {
            int delta = (desired - current) & 0xffff;
            if ((delta & 0x8000) != 0) delta |= unchecked((int)0xffff8000);
            if (delta == 0) return current;
            double av = (double)Abs(accel) * deltaTime;
            velocity = F(delta < 0 ? velocity - av : av + velocity);
            int rate = Abs(deltaRate);
            float rateF = F(rate);
            double v = velocity, c = v < (double)unchecked(-rate) ? unchecked(-rate) : (v < rateF ? v : rateF);
            velocity = F(c);
            double df = (double)delta * a.fRotationalTightness;
            float sel = delta > 0 ? (df < c || double.IsNaN(df) || double.IsNaN(c) ? F(df) : F(c))
                                  : (df > c || double.IsNaN(df) || double.IsNaN(c) ? F(df) : F(c));
            velocity = sel;
            return FixedTurn(a, current, desired, UE2Math.Ftol((double)sel * deltaTime)) & 0xffff;
        }

        // Original: Engine.dll ?physicsRotation@APawn@@UAEXMVFVector@@@Z [HP3 0x1047fba0] (APawn vtable +0x1b0)
        // Turns toward DesiredRotation (the controller's for a human, an enemy's acquisition rate for an AI), smoothly when
        // bSmoothDesiredRot; a ladder faces its marker; Roll goes to DesiredRotation, a crawler's slope or the bank of the
        // turn. A changed rotation is set through MoveActor with no delta.
        // Original: Engine.dll ?Mount@APawn@@QAEHABVFVector@@AAUFCheckResult@@@Z [HP3 0x10481090]
        // MaxMountHeight > 0 and -0.1 < Hit.Normal.z < 0.17 (qwords) and facing the wall (Rotation.Vector()·Normal < 0). W = the
        // wall's inward horizontal normal, normalised; P = Location + H·Delta + W·(2·Radius + H·Normal.z), Q = P - H·Delta -
        // W·H·Normal.z (H = MaxMountHeight); with trace flags 0x86, then 1: a hit from P down to Q at least MaxStepHeight (0 when
        // falling) above the feet gives the ledge S = HitLocation + (0, 0, 2); the cylinder must pass Location -> (P.x, P.y, S.z)
        // and (P.x, P.y, S.z) -> S (SingleLineCheck true = clear). Then eventMount(S - Location, Hit.Actor) (no IsProbing).
        // bUseStaticMeshSizeForMount (H from a StaticMeshActor's box) stops: no class default, export or script sets it.
        public static bool PawnMount(IUEHp3PhysHost h, UEHp3PawnActor a, Vector3 delta, UEOctreeCheckResult hit)
        {
            if (!(a.MaxMountHeight > 0f)) return false;
            Vector3 n = hit.Normal;
            if (!((double)n.z > -0.1) || !((double)n.z < 0.17)) return false;
            Vector3 v = UEHp3MoveActor.Div(UE2Math.Unit, a.Rotation).X;   // Core ?Vector@FRotator [HP3 0x10107830]
            if (!((double)v.z * n.z + (double)v.y * n.y + (double)v.x * n.x < 0.0)) return false;
            Vector3 ext = a.GetCylinderExtent();
            Vector3 w = new Vector3(-n.x, -n.y, 0f);
            UE2Math.Normalize(ref w);
            float H = a.MaxMountHeight;
            if (a.bUseStaticMeshSizeForMount && hit.Actor != null)
                throw new NotSupportedException("HP3 APawn::Mount: bUseStaticMeshSizeForMount [HP3 0x1048116d] is not ported (no shipped carrier)");
            Vector3 l = a.Location;
            double hz = (double)H * delta.z, hy = (double)H * delta.y, hx = (double)H * delta.x;
            float hzf = F(hz), hxf = F(hx);
            float ux = F(hx + l.x), uy = F(hy + l.y), uz = F((double)hzf + l.z);
            double hn = (double)H * n.z, d = 2.0 * a.CollisionRadius + hn;
            var p = new Vector3(F((double)F(d * w.x) + ux), F((double)F(w.y * d) + uy), F(w.z * d + uz));
            var q = new Vector3(F((double)F((double)p.x - hxf) - F(hn * w.x)), F((double)F(p.y - hy) - F(w.y * hn)), F((double)F((double)p.z - hzf) - F(w.z * hn)));
            Vector3 s = default;
            bool ok = false;
            for (int pass = 0; pass < 2; pass++)
            {
                uint flags = pass == 0 ? 0x86u : 1u;
                var r = UEOctreeCheckResult.Take();
                if (UEHp3LineCheck.SingleLineCheck(h, r, a, q, p, flags, ext)) continue;
                float minUp = a.Physics == 2 ? 0f : a.MaxStepHeight;
                if (!((double)r.Location.z - l.z >= minUp)) continue;
                s = new Vector3(r.Location.x, r.Location.y, F((double)r.Location.z + 2.0));
                var u = new Vector3(ux, uy, s.z);
                if (!UEHp3LineCheck.SingleLineCheck(h, r, a, u, l, flags, ext)) continue;
                if (!UEHp3LineCheck.SingleLineCheck(h, r, a, s, u, flags, ext)) continue;
                ok = true; break;
            }
            if (!ok) return false;
            return h.MountEvent(a, new Vector3(F((double)s.x - l.x), F((double)s.y - l.y), F((double)s.z - l.z)), hit.Actor);
        }

        // Original: Engine.dll ?rotateToward@APawn@@UAEXPAVAActor@@VFVector@@@Z [HP3 0x10475f10]
        // bRollToDesired or PHYS_Spider: nothing. Flying/swimming without PawnFlags 0x40000: Acceleration = Rotation.Vector()·AccelRate.
        // A NavigationPoint focus that is the controller's MoveTarget on its CurrentPath while moving: the focal point is
        // Focus - CurrentPath.Start + Location; another focus: its Location. DesiredRotation = (FocalPoint - Location).Rotation(),
        // Yaw &= 0xffff (word +0x326 = 0); walking: Pitch = 0 unless the controller's MoveTarget is a Pawn.
        public static void PawnRotateToward(UEHp3PawnActor a, UEOctreeActor focus, Vector3 focalPoint)
        {
            if (a.bRollToDesired || a.Physics == 9) return;
            if ((a.PawnFlags & 0x40000) == 0 && (a.Physics == 4 || a.Physics == 3))
            {
                Vector3 v = UEHp3MoveActor.Div(UE2Math.Unit, a.Rotation).X;   // Core ?Vector@FRotator [HP3 0x10107830]
                double r = a.AccelRate;
                a.Acceleration = new Vector3(F(r * v.x), F(r * v.y), F(r * v.z));
            }
            var ctl = a.Controller as UEHp3ControllerActor;
            if (focus != null)
            {
                if (focus.IsNavigationPointClass && ctl != null && ctl.HasCurrentPath && ctl.MoveTarget == focus && !IsZero(a.Velocity))
                {
                    Vector3 f = focus.Location, st = ctl.CurrentPathStart.Location, l = a.Location;
                    float dx = F((double)f.x - st.x), dy = F((double)f.y - st.y);
                    focalPoint = new Vector3(F((double)dx + l.x), F((double)dy + l.y), F((double)f.z - st.z + l.z));
                }
                else focalPoint = focus.Location;
            }
            Vector3 loc = a.Location;
            UERotator d = UE2Math.Rotation(new UEVector(F((double)focalPoint.x - loc.x), F((double)focalPoint.y - loc.y), F((double)focalPoint.z - loc.z)));
            d.Yaw &= 0xffff;
            if (a.Physics == 1 && !(ctl?.MoveTarget is { IsPawnClass: true })) d.Pitch = 0;
            a.DesiredRotation = d;
        }

        public static void PawnPhysicsRotation(IUEHp3PhysHost h, UEHp3PawnActor a, float deltaTime, Vector3 oldVelocity)
        {
            UERotator rot = a.Rotation;
            int newPitch = rot.Pitch, newYaw = rot.Yaw, newRoll = rot.Roll;
            bool walking = a.Physics == 1 || a.Physics == 12;
            a.bFixedRotationDir = false;
            int yawChange = 0;
            if (IsHumanControlled(a))
            {
                var ctl = (UEHp3ControllerActor)a.Controller;
                a.bRotateToDesired = ctl.bRotateToDesired;
                if (a.bRotateToDesired)
                {
                    yawChange = AppRound(F((double)a.RotationRate.Yaw * deltaTime));
                    UERotator d = a.DesiredRotation, cd = ctl.DesiredRotation;
                    d.Pitch = cd.Pitch; d.Yaw = cd.Yaw;
                    if (a.bRollToDesired && !walking) d.Roll = cd.Roll;
                    a.DesiredRotation = d;
                }
            }
            else
            {
                var ctl = a.Controller as UEHp3ControllerActor;
                a.bRotateToDesired = ctl != null;
                if (ctl != null && ctl.Enemy != null && ctl.Focus == ctl.Enemy)
                {
                    // 0x1047fcef: facing the enemy
                    int rate = ctl.bEnemyAcquired && ctl.Enemy is UEHp3PawnActor en && en.Visibility > 1
                        ? (a.RotationRate.Yaw >= ctl.RotationRate.Yaw ? a.RotationRate.Yaw : ctl.RotationRate.Yaw) : ctl.AcquisitionYawRate;
                    yawChange = AppRound(F((double)rate * deltaTime));
                    int d = Abs(unchecked((rot.Yaw & 0xffff) - a.DesiredRotation.Yaw));
                    if (d < 0x800 || d > 0xf737) ctl.bEnemyAcquired = true;
                }
                else
                {
                    int d = Abs(unchecked((rot.Yaw & 0xffff) - a.DesiredRotation.Yaw));
                    if (d > 0x8000) d -= 0x8000;
                    d = unchecked(d + d);
                    int rr = a.RotationRate.Yaw, rr2 = unchecked(rr + rr);
                    yawChange = AppRound(F((double)(d < rr ? rr : d < rr2 ? d : rr2) * deltaTime));
                }
            }
            if (a.Physics == 11 && a.OnLadder != null)
            {
                var lad = (UEHp3VolumeActor)a.OnLadder;
                if (lad.MyLadderMarker is UEOctreeActor marker)
                {
                    Vector3 dir = Sub(marker.Location, a.Location);
                    UE2Math.Normalize(ref dir);
                    UERotator r = UE2Math.Rotation(dir);
                    newPitch = a.Rotation.Pitch; newYaw = r.Yaw; newRoll = r.Roll;
                }
                else { UERotator w = lad.WallDir; newPitch = w.Pitch; newYaw = w.Yaw; newRoll = w.Roll; }
            }
            else if (a.bRotateToDesired)
            {
                bool smooth = a.bSmoothDesiredRot;
                float vel;
                if (a.DesiredRotation.Yaw != newYaw)
                {
                    if (smooth) { vel = a.currentYawVelocity; newYaw = SmoothTurn(a, newYaw, a.DesiredRotation.Yaw, a.RotationRate.Yaw, deltaTime, a.RotationalAcceleration.Yaw, ref vel); a.currentYawVelocity = vel; }
                    else newYaw = FixedTurn(a, newYaw, a.DesiredRotation.Yaw, yawChange);
                }
                if (!a.bRollToDesired && (walking || a.Physics == 2)) { UERotator d = a.DesiredRotation; d.Pitch = 0; a.DesiredRotation = d; }
                if (!((a.PawnFlags & 0x400) != 0 && walking) && a.DesiredRotation.Pitch != newPitch)
                {
                    if (smooth) { vel = a.currentPitchVelocity; newPitch = SmoothTurn(a, newPitch, a.DesiredRotation.Pitch, a.RotationRate.Pitch, deltaTime, a.RotationalAcceleration.Pitch, ref vel); a.currentPitchVelocity = vel; }
                    else newPitch = FixedTurn(a, newPitch, a.DesiredRotation.Pitch, AppRound(F((double)a.RotationRate.Pitch * deltaTime)));
                }
                var c = (UEHp3ControllerActor)a.Controller;
                if (c.bRotateToDesired)
                {
                    // 0x1047ff22: the controller turns with the pawn
                    UERotator cr = c.Rotation; cr.Yaw = newYaw; c.Rotation = cr;
                    int p;
                    if (smooth) { vel = a.currentPitchVelocity; p = SmoothTurn(a, newPitch, a.DesiredRotation.Pitch, a.RotationRate.Pitch, deltaTime, a.RotationalAcceleration.Pitch, ref vel); a.currentPitchVelocity = vel; }
                    else p = FixedTurn(a, c.Rotation.Pitch, c.DesiredRotation.Pitch, AppRound(F((double)a.RotationRate.Pitch * deltaTime)));
                    c = (UEHp3ControllerActor)a.Controller;
                    cr = c.Rotation; cr.Pitch = p; c.Rotation = cr;
                }
            }
            if (a.bRollToDesired)
            {
                if (a.DesiredRotation.Roll != newRoll)
                {
                    if (a.bSmoothDesiredRot) { float vel = a.currentRollVelocity; newRoll = SmoothTurn(a, newRoll, a.DesiredRotation.Roll, a.RotationRate.Roll, deltaTime, a.RotationalAcceleration.Roll, ref vel); a.currentRollVelocity = vel; }
                    else newRoll = FixedTurn(a, newRoll, a.DesiredRotation.Roll, AppRound(F((double)a.RotationRate.Roll * deltaTime)));
                }
            }
            else if ((a.PawnFlags & 0x400) != 0)
            {
                if (!walking)
                {
                    int t = UE2Math.Ftol((double)a.RotationRate.Yaw * deltaTime);
                    newPitch = FixedTurn(a, newPitch, 0, t);
                    newRoll = FixedTurn(a, newRoll, 0, t);
                }
                else { UERotator sr = h.FindSlopeRotation(a, a.Floor, new UERotator(newPitch, newYaw, newRoll)); newPitch = sr.Pitch; newYaw = sr.Yaw; newRoll = sr.Roll; }
            }
            else if (a.RotationRate.Roll <= 0) newRoll = 0;
            else
            {
                // 0x1048021b: bank into the turn
                int rr = a.RotationRate.Roll;
                newRoll &= 0xffff;
                if (newRoll < 0x8000) { if (newRoll > rr) newRoll = rr; }
                else if (newRoll < 0x10000 - rr) newRoll = 0x10000 - rr;
                if (a.Physics == 1 && UE2Math.SizeSquared(a.Velocity) < 40000.0)
                {
                    float y = F(deltaTime * 8.0);
                    double s = 1.0 > y || float.IsNaN(y) ? y : 1.0;   // FUN_103ba540 [HP3 0x103ba540] (thunk 0x1030baff), min of two floats
                    newRoll = newRoll < 0x8000 ? UE2Math.Ftol((1.0 - s) * newRoll) : UE2Math.Ftol((double)(0x10000 - newRoll) * s + newRoll);
                }
                else
                {
                    Vector3 accel = UE2Math.Div(Sub(a.Velocity, oldVelocity), deltaTime);
                    if (UE2Math.SizeSquared(accel) > 10000.0)
                    {
                        float maxBank = a.Physics == 1 ? 1096f : a.Physics == 2 ? 8096f : 28000f;
                        Vector3 local = UE2Math.TransformVectorBy(accel, UE2Math.Div(UE2Math.Unit, new UERotator(newPitch, newYaw, 0)));
                        double q = (double)local.y / a.AccelRate * maxBank;
                        int target;
                        if (local.y > 0f) { int t = UE2Math.Ftol(q); target = rr > t ? t : rr; }
                        else { int t = UE2Math.Ftol(q + 65536.0), lo = 0x10000 - rr; target = lo >= t ? lo : t; }
                        // the actor's own Roll: its high word cleared, then put on the target's side of 0x8000
                        UERotator ar = a.Rotation; ar.Roll &= 0xffff;
                        if (target > 0x8000) { if (ar.Roll < 0x8000) ar.Roll += 0x10000; }
                        else if (ar.Roll > 0x8000) ar.Roll -= 0x10000;
                        a.Rotation = ar;
                        double s = deltaTime * 5.0;
                        if (!(1.0 > s) && !double.IsNaN(s)) s = 1.0;
                        newRoll = UE2Math.Ftol((1.0 - s) * ar.Roll + (double)target * s);
                    }
                    else
                    {
                        double s = deltaTime * 8.0;
                        if (!(1.0 > s) && !double.IsNaN(s)) s = 1.0;
                        newRoll = newRoll < 0x8000 ? UE2Math.Ftol((1.0 - s) * newRoll) : UE2Math.Ftol((double)(0x10000 - newRoll) * s + newRoll);
                    }
                }
            }
            var newRotation = new UERotator(newPitch, newYaw, newRoll);
            if (!Same(newRotation, a.Rotation)) h.MoveActor(a, default, newRotation, NewHit(), false, false, false, false);
        }

        // Original: Engine.dll ?physFlying@APawn@@QAEXMH@Z [HP3 0x104846c0] (thunk 0x1030ba00)
        // Out of the world (bCollideWorld, zone 0, not bIgnoreOutOfWorld): a pawn whose controller is not a player is
        // destroyed (the GLog line is not ported: a log, nothing the game reads). Otherwise one move of
        // (Velocity + ZoneVelocity) * DeltaTime; a low, nearly vertical wall is stepped up, any other hit slides along the
        // wall, then once more along two walls.
        public static void PawnPhysFlying(IUEHp3PhysHost h, UEHp3PawnActor a, float deltaTime, int iterations)
        {
            if (a.bCollideWorld && a.RegionZoneNumber == 0 && !a.bIgnoreOutOfWorld)
            {
                if (!(a.Controller is UEHp3ControllerActor c && c.bIsPlayer)) h.DestroyActor(a);
                return;
            }
            Vector3 accelDir = IsZero(a.Acceleration) ? a.Acceleration : UE2Math.SafeNormal(a.Acceleration);
            if (a.bOverrideFlyFriction) CalcVelocity(h, a, accelDir, deltaTime, a.AirSpeed, a.FlyFrictionOverride, 0, false, false);
            else CalcVelocity(h, a, accelDir, deltaTime, a.AirSpeed, F((double)a.PhysicsVolume.FluidFriction * 0.5), 1, false, false);
            Vector3 oldLocation = a.Location;
            a.bJustTeleported = false;
            Vector3 zv = !IsHumanControlled(a) && !(UE2Math.SizeSquared(a.PhysicsVolume.ZoneVelocity) > 90000.0) ? default : a.PhysicsVolume.ZoneVelocity;
            double sz = (double)zv.z + a.Velocity.z;
            float sy = F((double)zv.y + a.Velocity.y), sx = F((double)zv.x + a.Velocity.x);
            var adjusted = new Vector3(F((double)sx * deltaTime), F((double)sy * deltaTime), F(sz * deltaTime));
            UEOctreeCheckResult hit = NewHit();
            h.MoveActor(a, adjusted, a.Rotation, hit, false, false, false, false);
            if (hit.Time < 1f)
            {
                a.Floor = hit.Normal;
                var gravDir = new Vector3(0f, 0f, a.PhysicsVolume.Gravity.z > 0f ? 1f : -1f);
                Vector3 desiredDir = UE2Math.SafeNormal(adjusted);
                Vector3 velDir = UE2Math.SafeNormal(a.Velocity);
                double upDown = ((double)velDir.y + velDir.x) * 0.0 + (double)velDir.z * gravDir.z;
                double nz = hit.Normal.z < 0f || float.IsNaN(hit.Normal.z) ? -(double)hit.Normal.z : hit.Normal.z;
                if (nz < 0.2f && upDown < 0.5 && upDown > -0.2f)
                {
                    // 0x10484a18: step up
                    float stepZ = a.Location.z;
                    float t = F(1.0 - hit.Time);
                    h.StepUp(a, gravDir, desiredDir, new Vector3(F((double)t * adjusted.x), F((double)adjusted.y * t), F((double)adjusted.z * t)), hit);
                    oldLocation.z = F((double)oldLocation.z - stepZ + a.Location.z);
                }
                else
                {
                    h.ProcessHitWall(a, hit.Normal, hit.Actor);
                    Vector3 n = hit.Normal, oldHitNormal = hit.Normal;
                    double dot = ((double)n.y * adjusted.y + (double)n.x * adjusted.x) + (double)adjusted.z * n.z;
                    float ny = F((double)n.y * dot), nx = F((double)n.x * dot);
                    double rz = (double)adjusted.z - (double)n.z * dot, ry = (double)adjusted.y - ny;
                    float rx = F((double)adjusted.x - nx);
                    float t = F(1.0 - hit.Time);
                    float dz = F(rz * t);
                    double dyReg = ry * t;
                    var delta = new Vector3(F((double)rx * t), F(dyReg), dz);
                    double d2 = ((double)adjusted.z * dz + (double)adjusted.y * dyReg) + (double)delta.x * adjusted.x;
                    if (!(d2 < 0.0) && !double.IsNaN(d2))
                    {
                        h.MoveActor(a, delta, a.Rotation, hit, false, false, false, false);
                        if (hit.Time < 1f)
                        {
                            h.ProcessHitWall(a, hit.Normal, hit.Actor);
                            TwoWallAdjust(desiredDir, ref delta, hit.Normal, oldHitNormal, hit.Time);
                            h.MoveActor(a, delta, a.Rotation, hit, false, false, false, false);
                        }
                    }
                }
            }
            else a.Floor = new Vector3(0f, 0f, 1f);
            if (!a.bJustTeleported && (a.PawnFlags & 0x8000000) == 0)
                a.Velocity = UE2Math.Div(Sub(a.Location, oldLocation), deltaTime);
            a.PawnFlags &= ~0x8000000u;
        }

        // Original: KWGame.dll ?performPhysics@AKWPawnNative@@UAEXM@Z [HP3 KWGame 0x1000c250] (thunk 0x10001050; AKWPawnNative
        // vtable 0x10015600 +0x120): the Location before APawn::performPhysics, then StepUpDownStairs (the GStats cycle
        // counter around it is not ported).
        public static void KWPawnPerformPhysics(IUEHp3PhysHost h, UEHp3PawnActor a, float deltaTime)
        {
            Vector3 old = a.Location;
            PawnPerformPhysics(h, a, deltaTime);
            StepUpDownStairs(a, old, deltaTime);
        }

        // Original: KWGame.dll ?StepUpDownStairs@AKWPawnNative@@QAEXQAVAPawn@@VFVector@@M@Z [HP3 KWGame 0x1000bbd0] (thunk 0x1000100a)
        // The mesh's (and BaseCamTarget's) offset SavedPrePivot.Z after a stair step: a walking pawn that rose or sank by
        // StepHeight (within ±1) this tick gets -(StepHeight - s) / +(StepHeight - s), which then shrinks towards 0 by
        // s = (2D distance moved / StepWidth) * StepHeight (at most StepHeight) per tick. Not walking: SavedPrePivot.Z = 0 and
        // vStepDiff = the class default's. StepHeight and StepWidth both 0 with PHYS_Walking [0x1000bc22..0x1000bef5, the
        // vStepDiff branch with its two Logf lines] is refused, and so is StepWidth 0 while walking (the x87's NaN of 0 / 0 is
        // not modelled): Pawn's defaults are 16 / 32 and no shipped class default, script or map actor sets them
        // (stage19_stairs.md).
        public static void StepUpDownStairs(UEHp3PawnActor a, Vector3 old, float deltaTime)
        {
            float sh = a.StepHeight;
            if (a.StepWidth == 0f && a.Physics == 1)
                throw new NotSupportedException($"AKWPawnNative::StepUpDownStairs with StepWidth = 0 (StepHeight {sh}) while walking [HP3 KWGame {(sh == 0f ? "0x1000bc22" : "0x1000bf2d")}] is not ported (no shipped trigger)");
            Vector3 pp = a.SavedPrePivot;
            if (a.Physics != 1)
            {
                // [0x1000c093]: GetDefaultActor of the pawn's class, cast to AKWPawnNative
                a.SavedPrePivot = new Vector3(pp.x, pp.y, 0f);
                a.vStepDiff = a.DefaultStepDiff;
                return;
            }
            Vector3 loc = a.Location;
            double dx = (double)loc.x - old.x, dy = (double)loc.y - old.y;
            double sd = Math.Sqrt(dy * dy + dx * dx) / a.StepWidth * sh;   // appSqrt, fdiv StepWidth, fmul StepHeight
            float s = (float)sd;
            float z = pp.z;
            if (sd == 0.0 && z != 0f) { a.SavedPrePivot = new Vector3(pp.x, pp.y, 0f); return; }
            if (s > sh) s = sh;
            if (z < 0f)
            {
                double t = (double)s + z; z = (float)t;
                if (t > 0.0) z = 0f;
            }
            else if (z > 0f)
            {
                double t = (double)z - s; z = (float)t;
                if (t < 0.0) z = 0f;
            }
            float hi = (float)((double)sh + 1.0);
            double lo = (double)sh - 1.0;
            double down = (double)old.z - loc.z;
            if (down < hi && down > lo) z = (float)((double)sh - s);
            double up = (double)loc.z - old.z;
            if (up < hi && up > lo) z = (float)-((double)sh - s);
            a.SavedPrePivot = new Vector3(pp.x, pp.y, z);
        }
    }
}
