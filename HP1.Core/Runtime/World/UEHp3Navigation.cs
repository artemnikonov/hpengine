// HP3 (D-93, stage 2 part 19): the controller movement latents the level's AI walks with - AController::execMoveToward
// and its poll, APawn::moveToward (and AKWPawnNative's stall-timer override), execactorReachable with
// APawn::actorReachable / Reachable / walkReachable / walkMove / ReachedDestination / HurtByVolume - ported from the HP3
// Engine.dll and KWGame.dll disassembly, on the octree views. Branches no shipped walker reaches yet (fly, swim, ladder,
// spider, jump, falling targets, crouching, the strafing serpentine, the anchor's reach specs) stop loudly.
// Judge: tools/hp3/nav_judge.py (actorReachable, moveToward and what they call); the exec wrappers have none.
using System;
using HP1.UEScript.Render;
using Vector3 = HP1.UEScript.UEVector;

namespace HP1.UEScript
{
    // GSys (USystem) fields these bodies read; the level's run ini [Core.System] sets them. Unset is a stop.
    public static class UEHp3GSys
    {
        public static int? MaxPathDist;          // +0x54 MAXPATHDIST
        public static int? MaxPathDistSq;        // +0x58 MAXPATHDISTSQ
        public static float? MaxJumpHeight;      // +0x70 MAXJUMPHEIGHT
        public static float? MinMoveThreshold;   // +0x74 MINMOVETHRESHOLD
        public static float? CrouchCostMultiplier;   // +0x7c CROUCHCOSTMULTIPLIER
        static T Need<T>(T? v, string n) where T : struct => v ?? throw new NotSupportedException($"HP3 GSys->{n} is not set (run ini [Core.System])");
        public static int MAXPATHDIST => Need(MaxPathDist, "MAXPATHDIST");
        public static int MAXPATHDISTSQ => Need(MaxPathDistSq, "MAXPATHDISTSQ");
        public static float CROUCHCOSTMULTIPLIER => Need(CrouchCostMultiplier, "CROUCHCOSTMULTIPLIER");
        public static float MAXJUMPHEIGHT => Need(MaxJumpHeight, "MAXJUMPHEIGHT");
        public static float MINMOVETHRESHOLD => Need(MinMoveThreshold, "MINMOVETHRESHOLD");
    }

    public partial class UEOctreeActor
    {
        // UObject::IsA by class name; unbound (the judge's records), the classes the record was given
        public System.Collections.Generic.HashSet<string> UnboundClasses;
        public bool IsA(string cls) => Obj is null ? UnboundClasses?.Contains(cls) == true : UEHp3View.IsA(Obj, cls);
        uint _navFlags; public uint NavFlags { get => Obj is null ? _navFlags : UEHp3View.Word(Obj, 0x444); set { if (Obj is null) _navFlags = value; else UEHp3View.SetWord(Obj, 0x444, value); } }   // NavigationPoint 0x444
        UEOctreeActor _myMarker; public UEOctreeActor PickupMarker { get => Obj is null ? _myMarker : (UEOctreeActor)Views.Octree(UEHp3View.Get(Obj, K_myMarker) as UEObject); set { if (Obj is null) _myMarker = value; else UEHp3View.Set(Obj, K_myMarker, UEHp3View.Obj(value)); } }   // Pickup 0x3fc
        static readonly int K_myMarker = UEHp3View.Key("myMarker");
    }

    public partial class UEHp3PhysicsVolumeActor
    {
        bool _bPainCausing; public bool bPainCausing { get => Obj is null ? _bPainCausing : UEHp3View.Z(Obj, K_bPainCausing); set { if (Obj is null) _bPainCausing = value; else UEHp3View.Set(Obj, K_bPainCausing, value); } }   // 0x470 bit 1
        float _damagePerSec; public float DamagePerSec { get => Obj is null ? _damagePerSec : UEHp3View.F(Obj, K_DamagePerSec); set { if (Obj is null) _damagePerSec = value; else UEHp3View.Set(Obj, K_DamagePerSec, value); } }   // 0x494
        object _damageType; public object DamageType { get => Obj is null ? _damageType : UEHp3View.Get(Obj, K_DamageType); set { if (Obj is null) _damageType = value; else UEHp3View.Set(Obj, K_DamageType, value); } }   // 0x498
        static readonly int K_bPainCausing = UEHp3View.Key("bPainCausing"), K_DamagePerSec = UEHp3View.Key("DamagePerSec"), K_DamageType = UEHp3View.Key("DamageType");
    }

    public partial class UEHp3PawnActor
    {
        UEOctreeActor _anchor; public UEOctreeActor Anchor { get => Obj is null ? _anchor : (UEOctreeActor)Views.Octree(UEHp3View.Get(Obj, K_Anchor) as UEObject); set { if (Obj is null) _anchor = value; else UEHp3View.Set(Obj, K_Anchor, UEHp3View.Obj(value)); } }   // 0x43c
        UEOctreeActor _lastAnchor; public UEOctreeActor LastAnchor { get => Obj is null ? _lastAnchor : (UEOctreeActor)Views.Octree(UEHp3View.Get(Obj, K_LastAnchor) as UEObject); set { if (Obj is null) _lastAnchor = value; else UEHp3View.Set(Obj, K_LastAnchor, UEHp3View.Obj(value)); } }   // 0x440
        float _lastValidAnchorTime; public float LastValidAnchorTime { get => Obj is null ? _lastValidAnchorTime : UEHp3View.F(Obj, K_LastValidAnchorTime); set { if (Obj is null) _lastValidAnchorTime = value; else UEHp3View.Set(Obj, K_LastValidAnchorTime, value); } }   // 0x448
        float _destinationOffset; public float DestinationOffset { get => Obj is null ? _destinationOffset : UEHp3View.F(Obj, K_DestinationOffset); set { if (Obj is null) _destinationOffset = value; else UEHp3View.Set(Obj, K_DestinationOffset, value); } }   // 0x44c
        float _nextPathRadius; public float NextPathRadius { get => Obj is null ? _nextPathRadius : UEHp3View.F(Obj, K_NextPathRadius); set { if (Obj is null) _nextPathRadius = value; else UEHp3View.Set(Obj, K_NextPathRadius, value); } }   // 0x450
        Vector3 _serpentineDir; public Vector3 SerpentineDir { get => Obj is null ? _serpentineDir : UEHp3View.V(Obj, K_SerpentineDir); set { if (Obj is null) _serpentineDir = value; else UEHp3View.Set(Obj, K_SerpentineDir, value); } }   // 0x454
        float _serpentineDist; public float SerpentineDist { get => Obj is null ? _serpentineDist : UEHp3View.F(Obj, K_SerpentineDist); set { if (Obj is null) _serpentineDist = value; else UEHp3View.Set(Obj, K_SerpentineDist, value); } }   // 0x460
        float _serpentineTime; public float SerpentineTime { get => Obj is null ? _serpentineTime : UEHp3View.F(Obj, K_SerpentineTime); set { if (Obj is null) _serpentineTime = value; else UEHp3View.Set(Obj, K_SerpentineTime, value); } }   // 0x464
        float _meleeRange; public float MeleeRange { get => Obj is null ? _meleeRange : UEHp3View.F(Obj, K_MeleeRange); set { if (Obj is null) _meleeRange = value; else UEHp3View.Set(Obj, K_MeleeRange, value); } }   // 0x438
        float _maxDesiredSpeed; public float MaxDesiredSpeed { get => Obj is null ? _maxDesiredSpeed : UEHp3View.F(Obj, K_MaxDesiredSpeed); set { if (Obj is null) _maxDesiredSpeed = value; else UEHp3View.Set(Obj, K_MaxDesiredSpeed, value); } }   // 0x418
        float _waterSpeed; public float WaterSpeed { get => Obj is null ? _waterSpeed : UEHp3View.F(Obj, K_WaterSpeed); set { if (Obj is null) _waterSpeed = value; else UEHp3View.Set(Obj, K_WaterSpeed, value); } }   // 0x474
        float _jumpZ; public float JumpZ { get => Obj is null ? _jumpZ : UEHp3View.F(Obj, K_JumpZ); set { if (Obj is null) _jumpZ = value; else UEHp3View.Set(Obj, K_JumpZ, value); } }   // 0x484
        float _maxFallSpeed; public float MaxFallSpeed { get => Obj is null ? _maxFallSpeed : UEHp3View.F(Obj, K_MaxFallSpeed); set { if (Obj is null) _maxFallSpeed = value; else UEHp3View.Set(Obj, K_MaxFallSpeed, value); } }   // 0x494
        static readonly int K_JumpZ = UEHp3View.Key("JumpZ"), K_MaxFallSpeed = UEHp3View.Key("MaxFallSpeed");
        object _reducedDamageType; public object ReducedDamageType { get => Obj is null ? _reducedDamageType : UEHp3View.Get(Obj, K_ReducedDamageType); set { if (Obj is null) _reducedDamageType = value; else UEHp3View.Set(Obj, K_ReducedDamageType, value); } }   // 0x4f8
        // AKWPawnNative (KWGame): LastMoveTime 0x680, OldLocation 0x684, fNavStallTime 0x690, fMinDistBeforeStall 0x694,
        // fTimeBeforeStall 0x698, fTimeToUseAdvancedTacticsAfterStall 0x69c
        float _lastMoveTime; public float LastMoveTime { get => Obj is null ? _lastMoveTime : UEHp3View.F(Obj, K_LastMoveTime); set { if (Obj is null) _lastMoveTime = value; else UEHp3View.Set(Obj, K_LastMoveTime, value); } }
        Vector3 _oldLocation; public Vector3 OldLocation { get => Obj is null ? _oldLocation : UEHp3View.V(Obj, K_OldLocation); set { if (Obj is null) _oldLocation = value; else UEHp3View.Set(Obj, K_OldLocation, value); } }
        float _navStallTime; public float fNavStallTime { get => Obj is null ? _navStallTime : UEHp3View.F(Obj, K_fNavStallTime); set { if (Obj is null) _navStallTime = value; else UEHp3View.Set(Obj, K_fNavStallTime, value); } }
        float _minDistBeforeStall; public float fMinDistBeforeStall { get => Obj is null ? _minDistBeforeStall : UEHp3View.F(Obj, K_fMinDistBeforeStall); set { if (Obj is null) _minDistBeforeStall = value; else UEHp3View.Set(Obj, K_fMinDistBeforeStall, value); } }
        float _timeBeforeStall; public float fTimeBeforeStall { get => Obj is null ? _timeBeforeStall : UEHp3View.F(Obj, K_fTimeBeforeStall); set { if (Obj is null) _timeBeforeStall = value; else UEHp3View.Set(Obj, K_fTimeBeforeStall, value); } }
        float _timeToUseAT; public float fTimeToUseAdvancedTacticsAfterStall { get => Obj is null ? _timeToUseAT : UEHp3View.F(Obj, K_fTimeToUseAT); set { if (Obj is null) _timeToUseAT = value; else UEHp3View.Set(Obj, K_fTimeToUseAT, value); } }
        float _defaultCollisionHeight; public float DefaultCollisionHeight { get => Obj is null ? _defaultCollisionHeight : UEValue.AsFloat(UEObject.ClassDefaultScalar(Obj.Class, "CollisionHeight")); set => Unbound(_defaultCollisionHeight = value); }   // GetClass()->GetDefaultObject() 0x2e4
        bool _isKWPawnNative; public bool IsKWPawnNative { get => Obj is null ? _isKWPawnNative : UEHp3View.IsA(Obj, "KWPawnNative"); set => Unbound(_isKWPawnNative = value); }
        // UClass::GetDefaultActor(ANavigationPoint)'s CollisionRadius (ReachedDestination without a goal)
        float _navDefaultRadius; public float NavigationPointDefaultRadius { get => Obj is null ? _navDefaultRadius : UEValue.AsFloat(UEObject.ClassDefaultScalar(HP1.Core.UEClassRegistry.Shared.Find("Engine", "NavigationPoint"), "CollisionRadius")); set => Unbound(_navDefaultRadius = value); }
        static readonly int K_Anchor = UEHp3View.Key("Anchor"), K_LastAnchor = UEHp3View.Key("LastAnchor"), K_LastValidAnchorTime = UEHp3View.Key("LastValidAnchorTime"),
            K_DestinationOffset = UEHp3View.Key("DestinationOffset"), K_NextPathRadius = UEHp3View.Key("NextPathRadius"), K_SerpentineDir = UEHp3View.Key("SerpentineDir"),
            K_SerpentineDist = UEHp3View.Key("SerpentineDist"), K_SerpentineTime = UEHp3View.Key("SerpentineTime"), K_MeleeRange = UEHp3View.Key("MeleeRange"),
            K_MaxDesiredSpeed = UEHp3View.Key("MaxDesiredSpeed"), K_WaterSpeed = UEHp3View.Key("WaterSpeed"), K_ReducedDamageType = UEHp3View.Key("ReducedDamageType"),
            K_LastMoveTime = UEHp3View.Key("LastMoveTime"), K_OldLocation = UEHp3View.Key("OldLocation"), K_fNavStallTime = UEHp3View.Key("fNavStallTime"),
            K_fMinDistBeforeStall = UEHp3View.Key("fMinDistBeforeStall"), K_fTimeBeforeStall = UEHp3View.Key("fTimeBeforeStall"),
            K_fTimeToUseAT = UEHp3View.Key("fTimeToUseAdvancedTacticsAfterStall");
    }

    public partial class UEHp3ControllerActor
    {
        // 0x40c: bIsPlayer 0x1, bAdvancedTactics 0x8, bCanOpenDoors 0x10, bCanDoSpecial 0x20, bAdjusting 0x40, bPreparingMove 0x80, bSoaking 0x4000
        uint _ctrlFlags; public uint CtrlFlags { get => Obj is null ? _ctrlFlags : UEHp3View.Word(Obj, 0x40c); set { if (Obj is null) _ctrlFlags = value; else UEHp3View.SetWord(Obj, 0x40c, value); } }
        bool _bMoveToSuccess; public bool bMoveToSuccess { get => Obj is null ? _bMoveToSuccess : UEHp3View.Z(Obj, K_bMoveToSuccess); set { if (Obj is null) _bMoveToSuccess = value; else UEHp3View.Set(Obj, K_bMoveToSuccess, value); } }   // 0x430 bit 1
        Vector3 _focalPoint; public Vector3 FocalPoint { get => Obj is null ? _focalPoint : UEHp3View.V(Obj, K_FocalPoint); set { if (Obj is null) _focalPoint = value; else UEHp3View.Set(Obj, K_FocalPoint, value); } }   // 0x440
        Vector3 _adjustLoc; public Vector3 AdjustLoc { get => Obj is null ? _adjustLoc : UEHp3View.V(Obj, K_AdjustLoc); set { if (Obj is null) _adjustLoc = value; else UEHp3View.Set(Obj, K_AdjustLoc, value); } }   // 0x414
        UEOctreeActor _pendingMover; public UEOctreeActor PendingMover { get => Obj is null ? _pendingMover : (UEOctreeActor)Views.Octree(UEHp3View.Get(Obj, K_PendingMover) as UEObject); set { if (Obj is null) _pendingMover = value; else UEHp3View.Set(Obj, K_PendingMover, UEHp3View.Obj(value)); } }   // 0x450
        object _currentPath; public object CurrentPath { get => Obj is null ? _currentPath : UEHp3View.Get(Obj, K_CurrentPath); set { if (Obj is null) _currentPath = value; else UEHp3View.Set(Obj, K_CurrentPath, value); } }   // 0x4e8, a ReachSpec
        UEOctreeActor _routeGoal; public UEOctreeActor RouteGoal { get => Obj is null ? _routeGoal : (UEOctreeActor)Views.Octree(UEHp3View.Get(Obj, K_RouteGoal) as UEObject); set { if (Obj is null) _routeGoal = value; else UEHp3View.Set(Obj, K_RouteGoal, UEHp3View.Obj(value)); } }   // 0x4f8
        UEOctreeActor _fear0, _fear1;
        public UEOctreeActor FearSpot(int i) => Obj is null ? (i == 0 ? _fear0 : _fear1) : (UEOctreeActor)Views.Octree((UEHp3View.Get(Obj, K_FearSpots) as object[])?[i] as UEObject);   // 0x554 [2]
        public void SetFearSpot(int i, UEOctreeActor a) { if (Obj is null) { if (i == 0) _fear0 = a; else _fear1 = a; } else throw new NotSupportedException("FearSpots write"); }
        UEOctreeActor _lastFailedReach; public UEOctreeActor LastFailedReach { get => Obj is null ? _lastFailedReach : (UEOctreeActor)Views.Octree(UEHp3View.Get(Obj, K_LastFailedReach) as UEObject); set { if (Obj is null) _lastFailedReach = value; else UEHp3View.Set(Obj, K_LastFailedReach, UEHp3View.Obj(value)); } }   // 0x55c
        float _failedReachTime; public float FailedReachTime { get => Obj is null ? _failedReachTime : UEHp3View.F(Obj, K_FailedReachTime); set { if (Obj is null) _failedReachTime = value; else UEHp3View.Set(Obj, K_FailedReachTime, value); } }   // 0x560
        Vector3 _failedReachLocation; public Vector3 FailedReachLocation { get => Obj is null ? _failedReachLocation : UEHp3View.V(Obj, K_FailedReachLocation); set { if (Obj is null) _failedReachLocation = value; else UEHp3View.Set(Obj, K_FailedReachLocation, value); } }   // 0x564
        static readonly int K_FocalPoint = UEHp3View.Key("FocalPoint");
        Vector3 _failedPathStart; public Vector3 FailedPathStart { get => Obj is null ? _failedPathStart : UEHp3View.V(Obj, K_FailedPathStart); set { if (Obj is null) _failedPathStart = value; else UEHp3View.Set(Obj, K_FailedPathStart, value); } }   // PlayerController 0x824
        static readonly int K_FailedPathStart = UEHp3View.Key("FailedPathStart");
        bool _bAdjustFromWalls; public bool bAdjustFromWalls { get => Obj is null ? _bAdjustFromWalls : UEHp3View.Z(Obj, K_bAdjustFromWalls); set { if (Obj is null) _bAdjustFromWalls = value; else UEHp3View.Set(Obj, K_bAdjustFromWalls, value); } }   // AIController 0x574 bit 2
        static readonly int K_bAdjustFromWalls = UEHp3View.Key("bAdjustFromWalls");
        static readonly int K_bMoveToSuccess = UEHp3View.Key("bMoveToSuccess"), K_AdjustLoc = UEHp3View.Key("AdjustLoc"), K_PendingMover = UEHp3View.Key("PendingMover"),
            K_RouteGoal = UEHp3View.Key("RouteGoal"), K_FearSpots = UEHp3View.Key("FearSpots"),
            K_LastFailedReach = UEHp3View.Key("LastFailedReach"), K_FailedReachTime = UEHp3View.Key("FailedReachTime"), K_FailedReachLocation = UEHp3View.Key("FailedReachLocation");
    }

    public static partial class UEHp3Physics
    {
        const uint bIsWalking = 0x8, bIsCrouched = 0x80, bCanCrouch = 0x200, bReducedSpeed = 0x800, bJumpCapable = 0x1000, bCanWalk = 0x4000,
            bCanSwim = 0x8000, bCanFly = 0x10000, bCanClimbLadders = 0x20000, bCanStrafe = 0x40000;
        const uint bAdvancedTactics = 0x8, bAdjusting = 0x40, bPreparingMove = 0x80, bSoaking = 0x4000;
        const uint bNeverUseStrafing = 0x40, bForceNoStrafing = 0x100, bSpecialMove = 0x400;
        static float Time(IUEHp3PhysHost h, UEOctreeActor a) => ((UEHp3LevelInfoActor)a.Level).TimeSeconds;
        static Vector3 Unported(string what) => throw new NotSupportedException("HP3 " + what + " is not ported (no shipped walker reached it)");
        // Original: Core.dll ?appFrand@@YAMXZ [HP3 0x10118c40] - rand() * (1/32767 as float), left in the register.
        static double NavFrand(IUEHp3PhysHost h) => h.Rand() * (double)BitConverter.Int32BitsToSingle(0x38000100);

        // Original: Engine.dll ?SetAnchor@APawn@@QAEXPAVANavigationPoint@@@Z [HP3 0x10470af0]
        public static void SetAnchor(IUEHp3PhysHost h, UEHp3PawnActor p, UEOctreeActor nav)
        {
            p.Anchor = nav;
            if (nav != null) { p.LastValidAnchorTime = Time(h, p); p.LastAnchor = nav; }
        }

        // Original: Engine.dll ?ClearSerpentine@APawn@@QAEXXZ [HP3 0x10470b70]
        public static void ClearSerpentine(UEHp3PawnActor p) { p.SerpentineTime = BitConverter.Int32BitsToSingle(0x4479c000); p.SerpentineDist = 0f; }

        // Original: Engine.dll ?StartNewSerpentine@APawn@@QAEXVFVector@@0@Z [HP3 0x104713e0]
        static void StartNewSerpentine(IUEHp3PhysHost h, UEHp3PawnActor p, Vector3 d, Vector3 start)
        {
            var c = (UEHp3ControllerActor)p.Controller;
            Vector3 sd = new Vector3(d.y, -d.x, d.z);
            Vector3 l = p.Location;
            double side = ((double)sd.y * ((double)l.y - start.y) + ((double)l.x - start.x) * sd.x) + ((double)l.z - start.z) * sd.z;
            if (side > 0.0) sd = new Vector3(-d.y, -sd.y, -d.z);
            p.SerpentineDir = sd;
            double margin = (double)UEOctreeActor.SpecInt(c.CurrentPath, UEOctreeActor.K_SpecRadius) - p.CollisionRadius;
            if ((c.CtrlFlags & bAdvancedTactics) == 0)
            {
                p.SerpentineTime = BitConverter.Int32BitsToSingle(0x461c3c00);   // 9999
                p.SerpentineDist = F(NavFrand(h));
                if (NavFrand(h) < BitConverter.Int32BitsToSingle(0x3ecccccd)) { sd = p.SerpentineDir; p.SerpentineDir = new Vector3(-sd.x, -sd.y, -sd.z); }
                p.SerpentineDist = F((0.0 < margin ? margin : 0.0) * p.SerpentineDist);
                return;
            }
            double r = NavFrand(h);
            if (r < BitConverter.Int32BitsToSingle(0x3e4ccccd))
            {
                p.SerpentineTime = F(NavFrand(h) * BitConverter.Int32BitsToSingle(0x3ecccccd) + BitConverter.Int32BitsToSingle(0x3dcccccd));
                return;
            }
            p.SerpentineTime = 0f;
            double t = (double)p.CollisionRadius * 4f / UEOctreeActor.SpecInt(c.CurrentPath, UEOctreeActor.K_SpecRadius);
            float m = 1.0 > t ? F(t) : 1f;
            double dist = (1.0 - m) * F(NavFrand(h)) + m;
            p.SerpentineDist = F(dist);
            p.SerpentineDist = F(margin * dist);
        }

        // Original: Engine.dll ?GetMaxSpeed@APawn@@QAEMXZ [HP3 0x10470b30]
        public static float GetMaxSpeed(UEHp3PawnActor p) => p.Physics == 4 ? p.AirSpeed : p.Physics == 3 ? p.WaterSpeed : p.GroundSpeed;

        // Original: Engine.dll ?setMoveTimer@APawn@@QAEXM@Z [HP3 0x10471260]
        public static void SetMoveTimer(UEHp3PawnActor p, float moveSize)
        {
            if (p.Controller is not UEHp3ControllerActor c) return;
            float ds = p.DesiredSpeed;
            if (!(ds != 0f) && !float.IsNaN(ds)) c.MoveTimer = 0.5f;
            else
            {
                float k = 2f;
                if ((p.PawnFlags & 0x88) != 0) { double r = 1.0 / p.WalkingPct; if (2.0 < r) k = F(r); }
                float ms = GetMaxSpeed(p);
                c.MoveTimer = F((double)k * moveSize / ((double)ms * p.DesiredSpeed * BitConverter.Int32BitsToSingle(0x3f19999a)) + 0.5);
            }
            if ((c.CtrlFlags & bPreparingMove) != 0 && c.PendingMover != null) c.MoveTimer = F(c.MoveTimer + 2.0);
        }

        // Original: Engine.dll ?HurtByVolume@APawn@@UAEHPAVAActor@@@Z [HP3 0x104761e0] (APawn vtable +0x1ac; AScout's override is path building only)
        public static bool HurtByVolume(UEHp3PawnActor p, UEOctreeActor a)
        {
            var t = a.Touching;
            for (int i = 0; i < t.Count; i++)
                if (t[i] is UEHp3PhysicsVolumeActor v && v.bPainCausing && !ReferenceEquals(v.DamageType, p.ReducedDamageType) && v.DamagePerSec > 0f) return true;
            return false;
        }

        // Original: Engine.dll ?ReachedDestination@APawn@@QAEHVFVector@@PAVAActor@@@Z [HP3 0x10471db0]
        public static bool ReachedDestination(IUEHp3PhysHost h, UEHp3PawnActor p, Vector3 dir, UEOctreeActor goal)
        {
            float defH = p.DefaultCollisionHeight;
            float up = F(2.0 * defH - p.CollisionHeight), down = p.CollisionHeight;
            double thr = p.CollisionRadius;
            if (goal != null)
            {
                if (goal.IsA("NavigationPoint"))
                {
                    if (goal.IsA("Ladder")) { Unported("APawn::ReachedDestination at a Ladder"); }
                    if (goal.bCollideActors && goal.IsA("Teleporter") && !h.IsEditor) return goal.Touching.Contains(p);
                    double u = (double)goal.CollisionHeight + 2.0 - p.CollisionHeight + p.MaxStepHeight;
                    if (up < u) up = F(u);
                    double d = (double)p.MaxStepHeight + p.CollisionHeight + 2.0 - goal.CollisionHeight;
                    if (down < d) down = F(d);
                    thr = p.CollisionRadius;
                }
                else if (goal.IsA("Pawn"))
                {
                    if (up < goal.CollisionHeight) up = goal.CollisionHeight;
                    if (goal.Physics == 2) up = F(2.0 * UEHp3GSys.MAXJUMPHEIGHT + up);
                    if (down < goal.CollisionHeight) down = goal.CollisionHeight;
                    float r15 = F(p.CollisionRadius * 1.5);
                    double m = r15 <= p.MeleeRange ? r15 : p.MeleeRange;
                    thr = m + goal.CollisionRadius + p.CollisionRadius;
                }
                else
                {
                    up = F((double)up + goal.CollisionHeight);
                    down = F((double)down + goal.CollisionHeight);
                    thr = goal.bBlockActors || h.IsEditor ? (double)goal.CollisionRadius + p.CollisionRadius : p.CollisionRadius;
                }
                thr += p.DestinationOffset;
            }
            double sq = thr * thr;
            float thrSq = sq < 8.0 ? 8f : F(sq);
            float z = dir.z;
            if (!(UE2Math.SizeSquared(new Vector3(dir.x, dir.y, 0f)) <= thrSq)) return false;
            if (p.Physics == 1) up = F(up + 40.0);
            float az = Math.Abs(z);
            float lim = z > 0f ? up : down;
            if (az <= lim) return true;
            if (!(az <= 2.0 * lim)) return false;
            var hit = NewHit();
            Vector3 loc = p.Location;
            UEHp3LineCheck.SingleLineCheck(h, hit, p, new Vector3(loc.x, loc.y, F(loc.z - 6.0)), loc, 0x86, new Vector3(p.CollisionRadius, p.CollisionRadius, p.CollisionHeight));
            float nz = hit.Normal.z;
            if (!(nz < 0.95f)) return false;
            if (nz < p.fMinFloorZ) return false;
            if (z < 0f)
            {
                double s = Math.Sqrt(1.0 / ((double)nz * nz) - 1.0);
                if ((double)p.CollisionRadius * s + defH > -(double)z) return true;
            }
            float tR = goal != null ? goal.CollisionRadius : p.NavigationPointDefaultRadius;
            if (!(p.CollisionRadius < tR)) return false;
            double s2 = Math.Sqrt(1.0 / ((double)nz * nz) - 1.0);
            return ((double)tR + 15.0 - p.CollisionRadius) * s2 + defH > z;
        }

        // Original: Engine.dll ?HitGoal@APawn@@QAE?AW4ETestMoveResult@@PAVAActor@@@Z [HP3 0x10472bd0]: a NavigationPoint goal stops (0), any other is hit (5)
        static int HitGoal(UEOctreeActor goal) => goal.IsA("NavigationPoint") ? 0 : 5;

        // Original: Engine.dll ?walkMove@APawn@@QAE?AW4ETestMoveResult@@VFVector@@AAUFCheckResult@@PAVAActor@@M@Z [HP3 0x10472c90]
        public static int WalkMove(IUEHp3PhysHost h, UEHp3PawnActor p, Vector3 delta, UEOctreeCheckResult hit, UEOctreeActor goal, float threshold)
        {
            Vector3 start = p.Location;
            delta = new Vector3(delta.x, delta.y, 0f);
            float dir = p.PhysicsVolume.Gravity.z > 0f ? 1f : -1f;
            float msh = p.MaxStepHeight;
            Vector3 down = new Vector3(F(msh * 0.0), F(msh * 0.0), F((double)dir * msh));
            h.MoveActor(p, delta, p.Rotation, hit, true, true, false, false);
            if (goal != null && hit.Actor == goal) return HitGoal(goal);
            Vector3 stepLoc = p.Location;
            if (hit.Time < 1f)
            {
                float rem = F(1.0 - hit.Time);
                Vector3 side = new Vector3(F((double)delta.x * rem), F((double)delta.y * rem), F(rem * 0.0));
                h.MoveActor(p, new Vector3(F(down.x * -1.0), F(down.y * -1.0), F(down.z * -1.0)), p.Rotation, hit, true, true, false, false);
                h.MoveActor(p, side, p.Rotation, hit, true, true, false, false);
                if (goal != null && hit.Actor == goal) return HitGoal(goal);
                h.MoveActor(p, down, p.Rotation, hit, true, true, false, false);
                if (hit.Time < 1f && hit.Normal.z < p.fMinFloorZ) { h.FarMoveActor(p, stepLoc, true, true, false); return 0; }
            }
            float hh = F(msh + 2.0);
            Vector3 pre = p.Location;
            h.MoveActor(p, new Vector3(F(hh * 0.0), F(hh * 0.0), F((double)hh * dir)), p.Rotation, hit, true, true, false, false);
            if (BitConverter.SingleToInt32Bits(hit.Time) == 0x3f800000 || hit.Normal.z < p.fMinFloorZ) { h.FarMoveActor(p, pre, true, true, false); return 2; }
            if (goal != null && hit.Actor == goal) return HitGoal(goal);
            Vector3 moved = Sub(p.Location, start);
            return UE2Math.SizeSquared(moved) < (double)threshold * threshold ? 0 : 1;
        }

        // Original: Engine.dll ?walkReachable@APawn@@QAEHVFVector@@HPAVAActor@@@Z [HP3 0x10479390]
        public static int WalkReachable(IUEHp3PhysHost h, UEHp3PawnActor p, Vector3 dest, int reachFlags, UEOctreeActor goal)
        {
            Vector3 startLoc = p.Location, startVel = p.Velocity;
            reachFlags |= 1;
            bool success = false;
            float stepsize = 16f;
            if (!h.IsEditor)
            {
                float r = p.CollisionRadius;
                if ((p.PawnFlags & bJumpCapable) != 0) stepsize = 128f < r ? r : 128f;
                else stepsize = 12f < r ? r : 12f;
            }
            int left = 100, result = 1;
            float stepSq = F((double)stepsize * stepsize);
            var hit = NewHit();
            while (result == 1)
            {
                Vector3 d = Sub(dest, p.Location);
                if (ReachedDestination(h, p, d, goal)) { result = 0; success = true; continue; }
                d = new Vector3(d.x, d.y, 0f);
                float dsq = F(UE2Math.SizeSquared(d));
                if (!(dsq < stepSq))
                {
                    Vector3 n = UE2Math.SafeNormal(d);
                    d = new Vector3(F((double)n.x * stepsize), F((double)n.y * stepsize), F((double)n.z * stepsize));
                    result = WalkMove(h, p, d, hit, goal, UEHp3GSys.MINMOVETHRESHOLD);
                }
                else result = WalkMove(h, p, d, hit, goal, 8f);
                if (result == 1) { if (h.IsEditor) Unported("APawn::walkReachable in the editor"); }
                else if (result == 5) { result = 0; success = true; }
                else if (p.RegionZoneNumber == 0) { result = 0; success = false; }   // GLog "walkReachable: outside the world" (not kept)
                else if ((p.PawnFlags & bCanFly) != 0) Unported("APawn::flyReachable");
                else if ((p.PawnFlags & bJumpCapable) != 0)
                {
                    reachFlags |= 8;   // R_JUMP
                    if (result == 2)
                    {
                        Vector3 jd = goal != null ? new Vector3(dest.x, dest.y, F((double)dest.z - goal.CollisionHeight + p.CollisionHeight)) : dest;
                        result = FindBestJump(h, p, jd);
                    }
                    else if (result == 0)
                    {
                        result = FindJumpUp(h, p, d);
                        if (result == 5) { result = 0; success = true; }
                    }
                }
                else if (result == 2 && stepsize > p.MaxStepHeight) { stepsize = p.MaxStepHeight; result = 1; }
                if (HurtByVolume(p, p)) { result = 0; success = false; }
                else if (p.PhysicsVolume.bWaterVolume) { result = 0; if ((p.PawnFlags & bCanSwim) != 0) Unported("APawn::swimReachable"); }
                else if ((p.PawnFlags & bCanClimbLadders) != 0 && p.PhysicsVolume.IsA("LadderVolume") && goal != null && goal.PhysicsVolume == p.PhysicsVolume)
                    Unported("APawn::walkReachable ladder branch");
                if (--left < 0) result = 0;
            }
            if (!success && goal != null && goal.IsA("WarpZoneMarker")) Unported("APawn::walkReachable WarpZoneMarker goal");
            h.FarMoveActor(p, startLoc, true, true, false);
            p.Velocity = startVel;
            return success ? reachFlags : 0;
        }

        // Original: Engine.dll ?SuggestJumpVelocity@APawn@@QAE?AVFVector@@V2@MM@Z [HP3 0x10472820]
        public static Vector3 SuggestJumpVelocity(IUEHp3PhysHost h, UEHp3PawnActor p, Vector3 dest, float xySpeed, float baseZ)
        {
            if (h.IsEditor) Unported("APawn::SuggestJumpVelocity in the editor (AActor::SuggestFallVelocity)");
            Vector3 g = p.PhysicsVolume.Gravity;
            float gravZ = F(g.z * 0.5);
            float dz = F((double)dest.z - p.Location.z);
            Vector3 delta = new Vector3(F((double)dest.x - p.Location.x), F((double)dest.y - p.Location.y), 0f);
            float dist = F(UE2Math.Size(delta));
            if (dist == 0f) return new Vector3(0f, 0f, baseZ < p.JumpZ ? p.JumpZ : baseZ);
            delta = UE2Math.Div(delta, dist);
            if (!(g.z < 0f)) { float gs = p.GroundSpeed; return new Vector3(F((double)delta.x * gs), F((double)delta.y * gs), F((double)gs * delta.z)); }
            double t = (double)dist / p.GroundSpeed;
            float zNeeded = F(dz / t - t * gravZ);
            float jz;
            if (!(zNeeded > baseZ)) jz = baseZ;
            else
            {
                double lim = (double)p.JumpZ * 0.5 + baseZ;
                jz = zNeeded > lim ? F((double)baseZ + p.JumpZ) : F(lim);
            }
            double disc = (double)jz * jz + (double)dz * gravZ * 4.0;
            double xy;
            if (disc < 0.0) xy = xySpeed;
            else
            {
                double sq = Math.Sqrt(disc);
                xy = dist / ((jz * -1.0 - sq) / (gravZ + (double)gravZ));
                float gs = p.GroundSpeed;
                if (!(gs > xy)) xy = gs;   // fcomp: GroundSpeed above keeps the register
            }
            return new Vector3(F(delta.x * xy), F(delta.y * xy), jz);
        }

        // Original: Engine.dll ?jumpLanding@APawn@@QAE?AW4ETestMoveResult@@VFVector@@H@Z [HP3 0x104768b0]
        // A 0.1 s step fall simulation from Location with testVel; 1 = it landed somewhere else than it started.
        public static int JumpLanding(IUEHp3PhysHost h, UEHp3PawnActor p, Vector3 testVel, bool bCheckLanding)
        {
            Vector3 start = p.Location;
            bool done = false;
            int iterations = 0;
            float dt = BitConverter.Int32BitsToSingle(0x3dcccccd);
            float vx = testVel.x, vy = testVel.y, vz = testVel.z;
            while (!done)
            {
                UEHp3PhysicsVolumeActor pv = p.PhysicsVolume;
                double fric = pv.bWaterVolume ? pv.FluidFriction : 0.0;
                Vector3 g = pv.Gravity, zv = pv.ZoneVelocity;
                double dtGz = (double)dt * g.z;
                float dtGy = F((double)dt * g.y), dtGx = F((double)dt * g.x);
                double k = 1.0 - fric * dt;
                float kz = F(vz * k), ky = F(vy * k), kx = F(vx * k);
                float nvz = F(kz + dtGz);
                double nvyReg = (double)ky + dtGy;
                float nvx = F((double)kx + dtGx);
                vx = nvx; vy = F(nvyReg); vz = nvz;
                float wz = F((double)nvz + zv.z), wy = F(nvyReg + zv.y), wx = F((double)nvx + zv.x);
                Vector3 D = new Vector3(F((double)wx * dt), F((double)wy * dt), F((double)wz * dt));
                var hit = NewHit();
                h.MoveActor(p, D, p.Rotation, hit, true, true, false, false);
                if (p.PhysicsVolume.bWaterVolume) done = true;
                else if (!(p.MaxFallSpeed * -1.0 <= nvz)) { done = true; h.FarMoveActor(p, start, true, true, false); }
                else if (hit.Time < 1f)
                {
                    if (!(hit.Normal.z < p.fMinFloorZ)) done = true;
                    else
                    {
                        Vector3 n = hit.Normal, oldN = n;
                        double dot = ((double)n.y * D.y + (double)n.x * D.x) + (double)D.z * n.z;
                        float nyd = F(n.y * dot), nxd = F(n.x * dot);
                        double rz = D.z - n.z * dot, ry = (double)D.y - nyd;
                        float rx = F((double)D.x - nxd);
                        float rem = F(1.0 - hit.Time);
                        float delz = F(rz * rem);
                        double delyReg = ry * rem;
                        Vector3 delta = new Vector3(F((double)rx * rem), F(delyReg), delz);
                        double s = ((double)D.z * delz + D.y * delyReg) + (double)delta.x * D.x;
                        if (!(s < 0.0))
                        {
                            h.MoveActor(p, delta, p.Rotation, hit, true, true, false, false);
                            if (hit.Time < 1f)
                            {
                                if (!(hit.Normal.z < p.fMinFloorZ)) done = true;
                                Vector3 desiredDir = UE2Math.SafeNormal(D);
                                TwoWallAdjust(desiredDir, ref delta, hit.Normal, oldN, hit.Time);
                                h.MoveActor(p, delta, p.Rotation, hit, true, true, false, false);
                                if (!(hit.Normal.z < p.fMinFloorZ)) done = true;
                            }
                        }
                    }
                }
                iterations++;
                if (p.RegionZoneNumber == 0 || iterations > 0x23) { h.FarMoveActor(p, start, true, true, false); done = true; }
            }
            if (p.IsA("Scout")) Unported("APawn::jumpLanding for a Scout (MaxLandingVelocity)");
            Vector3 landing = p.Location;
            if (!bCheckLanding) h.FarMoveActor(p, start, true, true, false);
            return landing.x != start.x || landing.y != start.y || landing.z != start.z ? 1 : 0;
        }

        // Original: Engine.dll ?FindBestJump@APawn@@QAE?AW4ETestMoveResult@@VFVector@@@Z [HP3 0x10477290]
        public static int FindBestJump(IUEHp3PhysHost h, UEHp3PawnActor p, Vector3 dest)
        {
            Vector3 start = p.Location;
            Vector3 v = SuggestJumpVelocity(h, p, dest, p.GroundSpeed, 0f);
            if (JumpLanding(h, p, v, true) == 0) return 0;
            if (HurtByVolume(p, p)) return 0;
            if ((p.PawnFlags & bCanSwim) == 0 && p.PhysicsVolume.bWaterVolume) return 0;
            float s1 = F(UE2Math.Size(new Vector3(F((double)dest.x - start.x), F((double)dest.y - start.y), 0f)));
            float s2 = F(UE2Math.Size(new Vector3(F((double)dest.x - p.Location.x), F((double)dest.y - p.Location.y), 0f)));
            return (double)s1 - s2 > 0.0 ? 1 : 0;
        }

        // Original: Engine.dll ?FindJumpUp@APawn@@QAE?AW4ETestMoveResult@@VFVector@@@Z [HP3 0x10476f80]
        public static int FindJumpUp(IUEHp3PhysHost h, UEHp3PawnActor p, Vector3 dir)
        {
            Vector3 start = p.Location;
            var hit = NewHit();
            h.MoveActor(p, new Vector3(0f, 0f, F((double)UEHp3GSys.MAXJUMPHEIGHT - p.MaxStepHeight)), p.Rotation, hit, true, true, false, false);
            int r = WalkMove(h, p, dir, hit, null, UEHp3GSys.MINMOVETHRESHOLD);
            start = new Vector3(start.x, start.y, p.Location.z);
            if (r == 0) { h.FarMoveActor(p, start, true, true, false); return 0; }
            h.MoveActor(p, new Vector3(0f, 0f, F(UEHp3GSys.MAXJUMPHEIGHT * -1.0)), p.Rotation, hit, true, true, false, false);
            start = new Vector3(start.x, start.y, p.Location.z);   // the Z term is Location.Z - Location.Z after the drop [HP3 0x10477106]: the test is horizontal
            float dsq = F(UE2Math.SizeSquared(Sub(start, p.Location)));
            double mm = UEHp3GSys.MINMOVETHRESHOLD;
            return dsq < mm * mm ? 0 : r;
        }

        // Original: Engine.dll ?Reachable@APawn@@QAEHVFVector@@PAVAActor@@@Z [HP3 0x10479ee0]
        public static int Reachable(IUEHp3PhysHost h, UEHp3PawnActor p, Vector3 dest, UEOctreeActor goal)
        {
            if ((p.PawnFlags & bCanCrouch) != 0 && (p.PawnFlags & bIsCrouched) == 0) Unported("APawn::Reachable with Crouch(1)");
            if (p.PhysicsVolume.bWaterVolume) Unported("APawn::swimReachable");
            if (p.PhysicsVolume.IsA("LadderVolume")) Unported("APawn::ladderReachable");
            byte ph = p.Physics;
            if (ph is 1 or 3 or 11 or 2) return WalkReachable(h, p, dest, 0, goal);
            if (ph == 4) Unported("APawn::flyReachable");
            return 0;
        }

        // Original: Engine.dll ?actorReachable@APawn@@UAEHPAVAActor@@HH@Z [HP3 0x1047a0b0]
        public static bool ActorReachable(IUEHp3PhysHost h, UEHp3PawnActor p, UEOctreeActor a, bool bKnowVisible, bool bNoAnchorCheck)
        {
            if (a == null || a.bDeleteMe || (a.Physics == 4 && (p.PawnFlags & bCanFly) == 0)) return false;
            UEOctreeActor pickup = null;
            if (a.IsA("Pickup") && a.PickupMarker != null) { pickup = a; a = a.PickupMarker; }
            if (a != null && a.IsA("NavigationPoint"))
            {
                Vector3 d = Sub(a.Location, p.Location);
                if (!bNoAnchorCheck)
                {
                    if (ReachedDestination(h, p, d, a)) { p.Anchor = a; return true; }
                    if (ValidAnchor(h, p)) return GetReachSpecTo(p.Anchor, a) is { } spec && PawnSupports(p, spec);
                }
                if ((double)UEHp3GSys.MAXPATHDISTSQ * 0.5 < UE2Math.SizeSquared(d) && !h.IsEditor) return false;
            }
            if (pickup != null) a = pickup;
            double distSq = UE2Math.SizeSquared(Sub(a.Location, p.Location));
            if (!h.IsEditor)
            {
                if (UEHp3GSys.MAXPATHDISTSQ < distSq) return false;
                if (HurtByVolume(p, a)) return false;
                if (a.PhysicsVolume != null && a.PhysicsVolume.bWaterVolume) { if ((p.PawnFlags & bCanSwim) == 0) return false; }
                else if ((p.PawnFlags & (bCanWalk | bCanFly)) == 0) return false;
            }
            if (!bKnowVisible)
            {
                var hit = NewHit();
                Vector3 eye = new Vector3(p.Location.x, p.Location.y, F((double)p.Location.z + p.BaseEyeHeight));
                UEHp3LineCheck.SingleLineCheck(h, hit, p, a.Location, eye, 0x86, default);
                if (hit.Time != 1f && hit.Actor != a) return false;
            }
            if (a.IsA("Pawn"))
            {
                float r15 = F(p.CollisionRadius * 1.5);
                double m = (r15 <= p.MeleeRange ? r15 : p.MeleeRange) + (double)a.CollisionRadius + p.CollisionRadius;
                if (distSq <= m * m) return true;
            }
            Vector3 start = p.Location, dest = a.Location;
            if (a.Physics == 2)
            {
                // [HP3 0x1047a461..0x1047a617]: trace 400 down from the falling actor; no floor = unreachable. The test
                // destination is the floor point raised by MaxStepHeight (+0x648) + CollisionRadius (+0x2dc); the pawn
                // test-moves there, the reached spot becomes dest, and it must be visible from the pawn's eye.
                var fh = NewHit();
                Vector3 al = a.Location;
                UEHp3LineCheck.SingleLineCheck(h, fh, p, new Vector3(al.x, al.y, F((double)al.z - 400.0)), al, 0x86, default);
                if (fh.Time == 1f) return false;
                Vector3 test = new Vector3(fh.Location.x, fh.Location.y, F((double)p.MaxStepHeight + p.CollisionRadius + fh.Location.z));
                if (!h.FarMoveActor(p, test, true, false, false)) return false;
                dest = p.Location;
                h.FarMoveActor(p, start, true, true, false);
                Vector3 l = p.Location;
                UEHp3LineCheck.SingleLineCheck(h, fh, p, dest, new Vector3(l.x, l.y, F((double)l.z + p.BaseEyeHeight)), 0x86, default);
                if (fh.Time != 1f && fh.Actor != a) return false;
                return Reachable(h, p, dest, a) != 0;
            }
            if ((a.CollisionRadius < p.CollisionRadius || a.CollisionHeight < p.CollisionHeight) && h.FarMoveActor(p, a.Location, true, false, false))
            {
                dest = p.Location;
                h.FarMoveActor(p, start, true, true, false);
            }
            return Reachable(h, p, dest, a) != 0;
        }

        // Original: Engine.dll ?ValidAnchor@APawn@@QAEHXZ [HP3 0x104c4c50]
        public static bool ValidAnchor(IUEHp3PhysHost h, UEHp3PawnActor p)
        {
            UEOctreeActor n = p.Anchor;
            if (n == null || (n.NavFlags & 0x8) != 0) return false;   // bBlocked
            if (!ReachedDestination(h, p, Sub(n.Location, p.Location), n)) return false;
            p.LastValidAnchorTime = Time(h, p);
            p.LastAnchor = n;
            return true;
        }

        // Original: Engine.dll ?execactorReachable@AController@@QAEXAAUFFrame@@QAX@Z [HP3 0x103fe1d0]
        public static bool ExecActorReachable(IUEHp3PhysHost h, UEHp3ControllerActor c, UEOctreeActor a)
        {
            if (a == null || c.Pawn is not UEHp3PawnActor p) return false;   // debugf "Warning: No pawn or goal for actorReachable by ..." (not kept)
            float now = Time(h, c);
            if (c.LastFailedReach == a && c.FailedReachTime == now && c.FailedReachLocation.x == p.Location.x && c.FailedReachLocation.y == p.Location.y && c.FailedReachLocation.z == p.Location.z) return false;
            bool r = PawnActorReachable(h, p, a, false, false);
            if (!r) { c.LastFailedReach = a; c.FailedReachTime = now; c.FailedReachLocation = p.Location; }
            return r;
        }

        // APawn vtable +0x1a8: AVehicle overrides it [HP3 0x10547760] (not ported)
        public static bool PawnActorReachable(IUEHp3PhysHost h, UEHp3PawnActor p, UEOctreeActor a, bool bKnowVisible, bool bNoAnchorCheck)
        {
            if (p.IsA("Vehicle")) Unported("AVehicle::actorReachable");
            return ActorReachable(h, p, a, bKnowVisible, bNoAnchorCheck);
        }

        // APawn vtable +0x19c: AKWPawnNative overrides it (KWGame), AVehicle too [HP3 0x105477a0] (not ported)
        public static bool PawnMoveToward(IUEHp3PhysHost h, UEHp3PawnActor p, Vector3 dest, UEOctreeActor goal)
        {
            if (p.IsA("Vehicle")) Unported("AVehicle::moveToward");
            return p.IsKWPawnNative ? KWMoveToward(h, p, dest, goal) : MoveToward(h, p, dest, goal);
        }

        // Original: KWGame.dll ?moveToward@AKWPawnNative@@UAEHABVFVector@@PAVAActor@@@Z [HP3 KWGame 0x1000b8f0]
        // The stall timer: moving less than fMinDistBeforeStall since OldLocation accumulates fNavStallTime (and sets the
        // controller's bAdvancedTactics); past fTimeBeforeStall the move gives up (bMoveToSuccess cleared, "reached").
        public static bool KWMoveToward(IUEHp3PhysHost h, UEHp3PawnActor p, Vector3 dest, UEOctreeActor goal)
        {
            var c = (UEHp3ControllerActor)p.Controller;
            Vector3 diff = Sub(p.OldLocation, p.Location);
            float lmt = p.LastMoveTime;
            if (!(lmt > 0f) || float.IsNaN(lmt))
            {
                c.CtrlFlags &= ~bAdvancedTactics;
                p.fNavStallTime = 0f;
                p.LastMoveTime = Time(h, p);
            }
            float dt = F((double)Time(h, p) - p.LastMoveTime);
            float len = F(UE2Math.Size(diff));
            if (len < p.fMinDistBeforeStall && dt > 0f)
            {
                p.fNavStallTime = F((double)dt + p.fNavStallTime);
                c.CtrlFlags |= bAdvancedTactics;
            }
            else
            {
                double v = (double)p.fNavStallTime - dt;
                // fld 0; fcomp st(1); test ah,0x41; jp: kept when 0 > v (or unordered), else 0 [0x1000b9f0..0x1000ba01]
                bool c0 = 0.0 < v || double.IsNaN(v), c3 = 0.0 == v || double.IsNaN(v);
                float s = (c0 ? 1 : 0) + (c3 ? 1 : 0) == 1 ? 0f : F(v);
                p.fNavStallTime = s;
                if (-(double)s > p.fTimeToUseAdvancedTacticsAfterStall) c.CtrlFlags &= ~bAdvancedTactics;
                p.OldLocation = p.Location;
            }
            if (!(p.fNavStallTime <= p.fTimeBeforeStall))
            {
                c.bMoveToSuccess = false;
                p.LastMoveTime = -1f;
                return true;
            }
            p.LastMoveTime = Time(h, p);
            if (MoveToward(h, p, dest, goal)) { p.LastMoveTime = -1f; return true; }
            return false;
        }

        // APawn::moveToward, Physics == PHYS_Falling [HP3 0x10474ffa..0x10475215]: always 0 ("not reached"). Air control only
        // while falling (Velocity.Z < 0) in a volume whose Gravity.Z (+0x488) is above 0.9 x its class default's; a goal above:
        // past 2 x MAXJUMPHEIGHT (GSys +0x70) MoveTimer = -1 and NotifyMissedJump; else no horizontal velocity -> no
        // Acceleration; else Acceleration = (dir.x, dir.y, 0).SafeNormal() * AccelRate, reversed when 0.5 * Abs(dir.z) exceeds
        // the 2D distance (dir.z is 0 there, 0x10475115) and dir|Velocity > 0.5 * dist^2; inside Min(goal.CollisionRadius,
        // 1.5 * CollisionRadius) [Min: 0x103ba540] horizontal Velocity is zeroed. Compares are x87 (extended), noted per line.
        static bool MoveTowardFalling(IUEHp3PhysHost h, UEHp3PawnActor p, UEHp3ControllerActor c, Vector3 dir, UEOctreeActor goal)
        {
            if (!(p.Velocity.z < 0f)) return false;                                          // test ah,5; jp [0x10475010]
            UEHp3PhysicsVolumeActor pv = p.PhysicsVolume;
            if (!((double)pv.DefaultGravityZ * BitConverter.Int32BitsToSingle(0x3f666666) < pv.Gravity.z)) return false;   // [0x10475043]
            if (dir.z > 0f)                                                                  // test ah,0x41; jne [0x10475053]
            {
                if (!((double)UEHp3GSys.MAXJUMPHEIGHT + UEHp3GSys.MAXJUMPHEIGHT < dir.z)) return false;   // [0x1047506a]
                c.MoveTimer = -1f;
                h.Event(c, "NotifyMissedJump", null);   // ?eventNotifyMissedJump@AController@@QAEXXZ (thunk 0x10304296)
                return false;
            }
            if (p.Velocity.x == 0f && p.Velocity.y == 0f) { p.Acceleration = default; return false; }   // test ah,0x44 [0x104750ad..0x104750c3]
            float dist = F(Math.Sqrt((double)dir.x * dir.x + (double)dir.y * dir.y));      // Core ?Size2D@FVector, fstp dword
            float dz = 0f;                                                                   // [ebp-0x28] = 0 [0x10475115]
            Vector3 n = UE2Math.SafeNormal(new Vector3(dir.x, dir.y, 0f));
            float ar = p.AccelRate;
            Vector3 acc = new Vector3(F((double)ar * n.x), F((double)ar * n.y), F((double)ar * n.z));
            Vector3 v = p.Velocity;
            if (dist < Math.Abs(dz) * 0.5                                                    // [0x10475166..0x10475177]
                && (double)dist * dist * 0.5 < ((double)dz * v.z + (double)dir.y * v.y) + (double)dir.x * v.x)   // [0x10475179..0x104751ab]
                acc = new Vector3(F(acc.x * -1.0), F(acc.y * -1.0), F(acc.z * -1.0));
            p.Acceleration = acc;
            double m = p.CollisionRadius * 1.5;                                              // extended, no goal
            if (goal != null) { float b = F(m), a = goal.CollisionRadius; m = a < b || a == b ? a : b; }   // Min(a, float b) [0x103ba540]
            if (!(dist < m)) return false;                                                   // test ah,5; jp [0x10475200]
            p.Velocity = new Vector3(0f, 0f, v.z);
            return false;
        }

        // Original: Engine.dll ?moveToward@APawn@@UAEHABVFVector@@PAVAActor@@@Z [HP3 0x10474eb0]
        public static bool MoveToward(IUEHp3PhysHost h, UEHp3PawnActor p, Vector3 dest, UEOctreeActor goal)
        {
            if (p.Controller is not UEHp3ControllerActor c) return false;
            if ((c.CtrlFlags & bAdjusting) != 0) goal = null;
            Vector3 loc = p.Location;
            float dz = F((double)dest.z - loc.z);
            Vector3 dir = new Vector3(F((double)dest.x - loc.x), F((double)dest.y - loc.y), dz);
            byte ph = p.Physics;
            if (ph == 1) dir = new Vector3(dir.x, dir.y, 0f);
            else if (ph == 2) return MoveTowardFalling(h, p, c, dir, goal);
            else if (ph == 11 && p.OnLadder != null) Unported("APawn::moveToward on a ladder");
            if (c.MoveTarget is { } mt && mt.IsA("Pickup"))
            {
                double ddz = Math.Abs((double)p.Location.z - mt.Location.z);
                double dx = (double)p.Location.x - mt.Location.x, dy = (double)p.Location.y - mt.Location.y;
                if (ddz < p.CollisionHeight && dx * dx + dy * dy < (double)p.CollisionRadius * p.CollisionRadius && h.IsProbing(mt, "Touch")) h.Event(mt, "Touch", p);
            }
            float dist = F(UE2Math.Size(dir));
            bool glider = (p.PawnFlags & bCanStrafe) == 0 && (p.Physics == 4 || p.Physics == 3);
            if (ReachedDestination(h, p, Sub(dest, p.Location), goal))
            {
                if (!glider) p.Acceleration = default;
                if (goal != null && goal.IsA("NavigationPoint")) SetAnchor(h, p, goal);
                return true;
            }
            if (p.Physics == 1 && dist < p.CollisionRadius)
            {
                if (goal == null) { c.bMoveToSuccess = false; return true; }
                if ((double)p.MaxStepHeight + p.MaxStepHeight + p.CollisionHeight < dz
                    && !UEHp3LineCheck.SingleLineCheck(h, NewHit(), p, dest, p.Location, 0x86, default)) { c.bMoveToSuccess = false; return true; }
            }
            // gliding (flying / swimming without bCanStrafe): dir = Rotation.Vector(), no normalize, no serpentine [0x1047555e..0x1047557f]
            if (glider) dir = UEHp3MoveActor.Div(UE2Math.Unit, p.Rotation).X;   // Core ?Vector@FRotator [HP3 0x10107830] (import 0x109657fc)
            else if (dist > 0f)
            {
                dir = UE2Math.Div(dir, dist);
                if (c.CurrentPath is { } cp)
                {
                    // the strafing serpentine along CurrentPath: off the path's line by more than SerpentineDist and heading
                    // away from it, the move turns back
                    Vector3 start = c.SpecStartOf(cp).Location, cpd = c.CurrentPathDir;
                    (Vector3 off, float offSq) Off()
                    {
                        Vector3 l = p.Location;
                        float proj = F((((double)l.y - start.y) * cpd.y + ((double)l.z - start.z) * cpd.z) + ((double)l.x - start.x) * cpd.x);
                        Vector3 pr = UE2Math.Scale(proj, cpd);
                        float cx = F((double)start.x + pr.x), cy = F((double)start.y + pr.y);
                        Vector3 o = new Vector3(F((double)l.x - cx), F((double)l.y - cy), F((double)l.z - ((double)start.z + pr.z)));
                        return (o, F(UE2Math.SizeSquared(o)));
                    }
                    bool Away(Vector3 o, float offSq)
                    {
                        Vector3 sd = p.SerpentineDir;
                        return !(offSq < (double)p.SerpentineDist * p.SerpentineDist) && ((double)o.z * sd.z + (double)o.y * sd.y) + (double)o.x * sd.x > 0.0;
                    }
                    if (p.SerpentineTime > 0f)
                    {
                        p.SerpentineTime = F((double)p.SerpentineTime - p.AvgPhysicsTime);
                        if (!(p.SerpentineTime > 0f)) StartNewSerpentine(h, p, cpd, start);
                        else if (p.SerpentineDist > 0f)
                        {
                            if (!((double)p.SerpentineDist + p.SerpentineDist <= dist)) ClearSerpentine(p);
                            else
                            {
                                var (o, offSq) = Off();
                                Vector3 sd = p.SerpentineDir;
                                if (Away(o, offSq))
                                {
                                    float sdist = p.SerpentineDist;
                                    float ax = F((double)sdist * sd.x), ay = F((double)sdist * sd.y), az = F((double)sdist * sd.z);
                                    dir = UE2Math.SafeNormal(new Vector3(F((double)F((double)dest.x - p.Location.x) + ax), F((double)F((double)dest.y - p.Location.y) + ay),
                                        F((double)dest.z - p.Location.z + az)));
                                }
                                else
                                {
                                    Vector3 k = UE2Math.Scale(BitConverter.Int32BitsToSingle(0x3e4ccccd), sd);
                                    dir = UE2Math.SafeNormal(new Vector3(F((double)dir.x + k.x), F((double)dir.y + k.y), F((double)dir.z + k.z)));
                                }
                            }
                        }
                    }
                    if (!(p.SerpentineTime > 0f))
                    {
                        if (!((double)p.SerpentineDist + p.SerpentineDist <= dist)) ClearSerpentine(p);
                        else
                        {
                            var (o, offSq) = Off();
                            if (Away(o, offSq)) StartNewSerpentine(h, p, cpd, start);
                            else
                            {
                                Vector3 sd = p.SerpentineDir;
                                dir = UE2Math.SafeNormal(new Vector3(F((double)dir.x + sd.x), F((double)dir.y + sd.y), F((double)dir.z + sd.z)));
                            }
                        }
                    }
                }
            }
            float ar = p.AccelRate;
            Vector3 acc = new Vector3(F((double)ar * dir.x), F((double)dir.y * ar), F((double)ar * dir.z));
            p.Acceleration = acc;
            if ((c.CtrlFlags & bAdjusting) == 0 && c.MoveTarget is { } t && t.IsA("Pawn"))
                return !((double)p.MeleeRange * BitConverter.Int32BitsToSingle(0x3f4ccccd) + t.CollisionRadius + p.CollisionRadius <= dist);
            float speed = F(UE2Math.Size(p.Velocity));
            if (!glider && speed > 100f)
            {
                Vector3 vd = UE2Math.Div(p.Velocity, speed);
                Vector3 q = Sub(vd, dir);
                float s = F((1.0 - (((double)vd.z * dir.z + (double)vd.y * dir.y) + (double)vd.x * dir.x)) * speed * BitConverter.Int32BitsToSingle(0x3e4ccccd));
                Vector3 sub = UE2Math.Scale(s, q);
                p.Acceleration = Sub(p.Acceleration, sub);
            }
            if ((double)speed * p.AvgPhysicsTime * BitConverter.Int32BitsToSingle(0x3fb33333) <= dist) return false;
            if ((p.PawnFlags & bReducedSpeed) == 0)
            {
                p.PawnFlags |= bReducedSpeed;
                p.DesiredSpeed = F((double)p.DesiredSpeed * BitConverter.Int32BitsToSingle(0x3f028f5c));
            }
            if (speed > 0f)
            {
                float lim = F(200.0 / speed);
                float ds = p.DesiredSpeed;
                p.DesiredSpeed = lim < ds ? lim : ds;   // Min(DesiredSpeed, 200/speed): the first on a tie
            }
            return glider;
        }

        // Original: Engine.dll ?execMoveToward@AController@@QAEXAAUFFrame@@QAX@Z [HP3 0x10402e00]
        // Returns whether the latent poll (503) was set.
        // NOT ORIGINAL (issue #27, DECISIONS 2026-12-24), the first test below: bShouldWalk's default is Pawn +0x408 bit 3,
        // read before any Pawn test [HP3 0x10402e8e, 0x10402e94], so the original dies here on a null read when the
        // controller has no Pawn. Shipped play reaches it: a spawner's student destroyed inside SetLocation still gets a
        // controller (KWPawn.CreateKWAIController on the deleted pawn), CleanupDestroyed clears its Pawn, and StateRouting
        // calls MoveToward again. The port destroys such a controller, as Controller.PawnDied does for one that is not a
        // player; its state code ends with it.
        public static bool ExecMoveToward(IUEHp3PhysHost h, UEHp3ControllerActor c, UEOctreeActor target, UEOctreeActor viewFocus, float destOffset, bool bUseStrafing, bool? bShouldWalk)
        {
            if (c.Pawn == null && !c.bIsPlayer)
            {
                HP1.Core.UETrace.Info($"[HP3] MoveToward by {c.Obj?.GetProp("Name")} without a Pawn: the controller is destroyed (NOT ORIGINAL: the original reads the null Pawn)");
                h.DestroyActor(c);
                return false;
            }
            c.bMoveToSuccess = true;
            if (target == null || c.Pawn is not UEHp3PawnActor p) return false;
            bool walk = bShouldWalk ?? (p.PawnFlags & bIsWalking) != 0;
            if (walk != ((p.PawnFlags & bIsWalking) != 0)) h.CallEvent(p, "SetWalking", walk);
            Vector3 move = Sub(target.Location, p.Location);
            p.PawnFlags &= ~bReducedSpeed;
            p.DesiredSpeed = p.MaxDesiredSpeed;
            c.MoveTarget = target;
            c.Focus = viewFocus;
            if (target.IsA("Pawn")) c.MoveTimer = BitConverter.Int32BitsToSingle(0x3f99999a);
            else SetMoveTimer(p, F(UE2Math.Size(move)));
            c.Destination = c.MoveTarget.Location;
            c.CtrlFlags &= ~bAdjusting;
            c.AdjustLoc = c.Destination;
            ClearSerpentine(p);
            bool tactics = bUseStrafing && (h.NetMode != 0 || (double)Time(h, c) - p.LastRenderTime < 5.0 || (c.CtrlFlags & bSoaking) != 0);
            c.CtrlFlags = tactics ? c.CtrlFlags | bAdvancedTactics : c.CtrlFlags & ~bAdvancedTactics;
            UEOctreeActor nav = target.IsA("NavigationPoint") ? target : null;
            float rnd = 0f;
            c.CurrentPath = null;
            if (nav != null)
            {
                // bSpecialMove (+0x444 0x400): nav->eventSuggestMovePreparation(Pawn), its answer not read [0x104030c8..0x104030dc]
                if ((nav.NavFlags & bSpecialMove) != 0) h.CallEvent(nav, "SuggestMovePreparation", UEHp3View.Obj(p));
                if (ValidAnchor(h, p) && GetReachSpecTo(p.Anchor, nav) is { } path)
                {
                    c.CurrentPath = path;
                    if (UEOctreeActor.SpecForced(path) && (nav.NavFlags & bSpecialForced) != 0) h.CallEvent(nav, "SuggestMovePreparation", UEHp3View.Obj(p));
                    else if (!PawnSupports(p, path)) h.CallEvent(c, "PrepareForMove", UEHp3View.Obj(nav), path);
                    c.CurrentPathDir = UE2Math.SafeNormal(Sub(nav.SpecEnd(path).Location, nav.SpecStart(path).Location));
                }
                if ((nav.NavFlags & (bNeverUseStrafing | bForceNoStrafing)) == 0)
                {
                    if (c.CurrentPath is { } cp)
                    {
                        p.SerpentineTime = 0f;
                        p.SerpentineDir = UE2Math.SafeNormal(p.Velocity);
                        float x = F((double)UEOctreeActor.SpecInt(cp, UEOctreeActor.K_SpecRadius) - p.CollisionRadius), mx = F(p.CollisionRadius * 4.0);
                        float clamp = x < 0f ? 0f : x < mx ? x : mx;   // Clamp [HP3 0x10345050]
                        p.SerpentineDist = F(((double)NavFrand(h) + 0.5) * clamp);
                        Vector3 sd = p.SerpentineDir, cd = c.CurrentPathDir;
                        double dot = (double)sd.z * cd.z + (double)sd.y * cd.y + (double)sd.x * cd.x;
                        float t = F(1.0 - dot * dot * dot * dot);
                        if (dot < 0.0 && t < 0.5f) p.SerpentineTime = BitConverter.Int32BitsToSingle(0x3f4ccccd);
                        else p.SerpentineDist = F((double)t * p.SerpentineDist);
                    }
                    if (nav != c.RouteGoal)
                    {
                        float m = F(p.NextPathRadius - (double)p.CollisionRadius);
                        float mx = 0f < m ? m : 0f;   // Max(0, NextPathRadius - R): the first on a tie
                        rnd = F((NavFrand(h) * BitConverter.Int32BitsToSingle(0x3e99999a) + BitConverter.Int32BitsToSingle(0x3f333333)) * mx);
                    }
                }
            }
            p.DestinationOffset = destOffset != 0f || float.IsNaN(destOffset) ? destOffset : rnd;
            p.NextPathRadius = 0f;
            if ((c.CtrlFlags & bPreparingMove) == 0) PawnMoveToward(h, p, c.Destination, c.MoveTarget);
            return true;
        }

        // Original: Engine.dll ?WantsLedgeCheck@AController@@UAEHXZ [HP3 0x103fcca0] (AController vtable +0x1b4; KWGame's
        // AKWAIControllerNative imports this body for its slot, no KWGame override). latentAction: the state frame's +0x28.
        // Pawn +0x408 0x2000 (bCanJump), a MoveTarget and the MoveToward poll (0x1f7): a Pawn standing within half its radius
        // of the CurrentPath line (when the path ends at the MoveTarget) -> 0; a falling MoveTarget, or a fall to it that
        // SuggestFallVelocity reaches with z >= JumpZ -> the default; a lower one -> 0. Default: !bCanFly (+0x408 0x10000).
        public static bool ControllerWantsLedgeCheck(UEHp3ControllerActor c, int latentAction)
        {
            if (c.Pawn is not UEHp3PawnActor p) return false;
            if ((p.PawnFlags & 0x2000) != 0 && c.MoveTarget is { } mt && latentAction == 0x1f7)
            {
                if (c.CurrentPath is { } path && c.SpecEnd(path) == mt)
                {
                    Vector3 sl = c.SpecStart(path).Location, pl = p.Location, cd = c.CurrentPathDir;
                    // x87 (PC53): the differences stay in registers; dot = (dy*cd.y + dz*cd.z) + dx*cd.x, stored float
                    double dx = (double)pl.x - sl.x, dy = (double)pl.y - sl.y, dz = (double)pl.z - sl.z;
                    Vector3 r = UE2Math.Scale(F((dy * cd.y + dz * cd.z) + dx * cd.x), cd);   // FUN_1031a3f0 [HP3 0x1031a3f0]
                    double sz = (double)r.z + sl.z;   // kept in st0
                    float py = F((double)r.y + sl.y), px = F((double)sl.x + r.x);
                    float distSq = F(UE2Math.SizeSquared(new Vector3(F((double)pl.x - px), F((double)pl.y - py), F(pl.z - sz))));
                    if ((double)p.CollisionRadius * 0.5 > distSq) return false;   // fmul [0x10655410] = 0.5
                }
                if (mt.Physics != 2)
                {
                    Vector3 v = SuggestFallVelocity(p, mt.Location, p.Location, p.GroundSpeed, 0f, F((double)p.JumpZ + p.JumpZ), p.GroundSpeed);
                    if (v.z < p.JumpZ) return false;
                }
            }
            return (p.PawnFlags & bCanFly) == 0;
        }

        // Original: Engine.dll ?StopAtLedge@AController@@UAEHXZ [HP3 0x103fbcd0] (vtable +0x1b8; AKWAIControllerNative imports it,
        // APlayerController's [HP3 0x103fbcb0] answers 0): Pawn +0x408 0x2000 (bCanJump) without 0x200000 -> 0; else
        // MoveTimer (+0x428) = -1.0 and 1.
        static bool StopAtLedge(UEHp3ControllerActor c)
        {
            if (c is UEHp3PlayerControllerActor) return false;
            uint f = ((UEHp3PawnActor)c.Pawn).PawnFlags;
            if ((f & 0x2000) != 0 && (f & 0x200000) == 0) return false;
            c.MoveTimer = -1f;
            return true;
        }

        // Original: Engine.dll ?CheckForLedges@APawn@@QAE?AVFVector@@V2@00AAH1@Z [HP3 0x1047b930] (thunk 0x1030c6cb)
        // Every trace is XLevel +0xd4 SingleLineCheck into one FCheckResult (Time 1, Item -1), source the pawn; "clear" is
        // Time == 1.0 (fcomp [0x10652998]; test ah,0x44). Sums with a register operand keep it unrounded (noted per line).
        public static Vector3 CheckForLedges(IUEHp3PhysHost h, UEHp3PawnActor p, Vector3 accelDir, Vector3 delta, Vector3 gravDir, ref int bCheckedFall, ref int bMustJump)
        {
            var hit = NewHit();
            Vector3 L = p.Location;
            bool Trace(Vector3 end, Vector3 start, uint flags, bool cyl)
            {
                UEHp3LineCheck.SingleLineCheck(h, hit, p, end, start, flags, cyl ? p.GetCylinderExtent() : default);
                return hit.Time == 1f;
            }
            float R = p.CollisionRadius, H = p.CollisionHeight, msh = p.MaxStepHeight, mfz = p.fMinFloorZ;
            if (p.Base == null && Trace(new Vector3(L.x, L.y, F(L.z - 4.0)), L, 0x2df, true)) { bMustJump = 1; return delta; }
            // the side point: F(Delta + Location) + F(AccelDir * R), z with Delta.z + Location.z unrounded
            float ax = F((double)accelDir.x * R), ay = F((double)accelDir.y * R), az = F((double)accelDir.z * R);
            Vector3 P = new Vector3(F((double)F((double)delta.x + L.x) + ax), F((double)F((double)delta.y + L.y) + ay), F((double)delta.z + L.z + az));
            if (!Trace(P, L, 0x2df, false)) return delta;
            float ds = F(UE2Math.Size(delta));
            double dsr = (double)ds + R;
            float dd = F(((msh < dsr ? dsr : msh) + H) + 4.0);   // MSH when MSH >= DeltaSize + R
            float gy = F((double)gravDir.y * dd), gx = F((double)gravDir.x * dd);
            Trace(new Vector3(F((double)gx + P.x), F((double)P.y + gy), F((double)gravDir.z * dd + P.z)), P, 0xdf, false);
            if ((p.PawnFlags & 0x100000) == 0) P = new Vector3(F((double)delta.x + L.x), F((double)delta.y + L.y), F((double)delta.z + L.z));
            Vector3 Down(Vector3 from)   // from + GravDir * F(MSH + 4), each product stored float
            {
                double m4 = (double)msh + 4.0;
                float dz = F((double)gravDir.z * m4), dy = F((double)gravDir.y * m4), dx = F(m4 * gravDir.x);
                return new Vector3(F((double)dx + from.x), F((double)from.y + dy), F((double)from.z + dz));
            }
            bool ledge;
            if (hit.Time != 1f && !(hit.Normal.z < mfz))   // a floor below: is it within reach of the step?
            {
                double sq = Math.Sqrt(1.0 - (double)hit.Normal.z * hit.Normal.z);
                double v = dsr * sq / hit.Normal.z;
                double m = msh > v || double.IsNaN(v) ? v : msh;
                ledge = (m + H) + 4.0 < (double)dd * hit.Time;   // fcompp; test ah,5; jp: >=, = and NaN skip
            }
            else ledge = true;
            if (ledge)
            {
                if (!Trace(P, L, 0x2df, true)) return delta;
                Trace(Down(P), P, 0x2df, true);
            }
            if (hit.Time != 1f && !(hit.Normal.z < mfz)) return delta;
            // a ledge
            if (p.Controller is UEHp3ControllerActor c && StopAtLedge(c)) return default;
            Vector3 dir = UE2Math.SafeNormal(new Vector3(F((double)P.x - L.x), F((double)P.y - L.y), F((double)P.z - L.z)));
            float sz = F(ds * 0.0), sy = F(-(double)dir.x * ds), sx = F((double)dir.y * ds);   // fmul -1.0, fmul 0.0
            bool Side(Vector3 s, out Vector3 result)
            {
                result = default;
                if (!Trace(s, P, 0x2df, true)) return false;
                Trace(Down(s), s, 0x2df, true);
                if (!(hit.Time < 1f) || !(hit.Normal.z >= mfz)) return false;   // test ah,1: NaN is steep
                Vector3 n = UE2Math.SafeNormal(new Vector3(F((double)s.x - L.x), F((double)s.y - L.y), F((double)s.z - L.z)));
                result = new Vector3(F((double)n.x * ds), F((double)n.y * ds), F((double)n.z * ds));
                return true;
            }
            if (Side(new Vector3(F((double)sx + P.x), F((double)P.y + sy), F((double)P.z + sz)), out Vector3 r1)) return r1;
            if (Side(new Vector3(F((double)P.x - sx), F((double)P.y - sy), F((double)P.z - sz)), out Vector3 r2)) return r2;
            if (bCheckedFall == 0 && p.Controller != null && h.IsProbing(p.Controller, "MayFall"))
            {
                bCheckedFall = 1;
                h.Event(p.Controller, "MayFall", null);   // ?eventMayFall@AController@@QAEXXZ
                bMustJump = (int)((p.PawnFlags >> 13) & 1);
            }
            return delta;
        }

        // Original: Engine.dll ?AssociatedLevelGeometry@AActor@@UAEPAV1@XZ [HP3 0x1045a7f0] (vtable +0x164): bWorldGeometry -> this
        // Original: Engine.dll ?AssociatedLevelGeometry@ADoor@@UAEPAVAActor@@XZ [HP3 0x10302a63 (no thunk: the body)]: MyDoor (+0x480)
        static UEOctreeActor AssociatedLevelGeometry(UEOctreeActor a)
            => a.IsA("Door") ? a.Views.Octree(UEHp3View.Get(UEHp3View.Obj(a), K_MyDoor) as UEObject) : a.bWorldGeometry ? a : null;

        // Original: Engine.dll ?HasAssociatedLevelGeometry@AActor@@UAEHPAV1@@Z [HP3 0x1045a830] (vtable +0x168): bWorldGeometry and Other == this
        // Original: Engine.dll ?HasAssociatedLevelGeometry@ADoor@@UAEHPAVAActor@@@Z [HP3 0x10302df1 (no thunk: the body)]: MyDoor (+0x480),
        // then each mover's Follower (+0x4ec)
        static bool HasAssociatedLevelGeometry(UEOctreeActor a, UEOctreeActor other)
        {
            if (!a.IsA("Door")) return a.bWorldGeometry && ReferenceEquals(other, a);
            if (other == null) return false;
            for (var m = UEHp3View.Get(UEHp3View.Obj(a), K_MyDoor) as UEObject; m != null; m = UEHp3View.Get(m, K_Follower) as UEObject)
                if (ReferenceEquals(m, UEHp3View.Obj(other))) return true;
            return false;
        }
        static readonly int K_MyDoor = UEHp3View.Key("MyDoor"), K_Follower = UEHp3View.Key("Follower");

        // Original: Engine.dll ?AdjustFromWall@AAIController@@UAEXVFVector@@PAVAActor@@@Z [HP3 0x10403ad0] (thunk 0x10304bdd; vtable +0x1a8)
        // bAdjustFromWalls (+0x574 0x2) and LatentAction 501 / 503 only. A mover wall (IsAMover vtable +0x184, Cast<AMover>) that the
        // MoveTarget's level geometry includes: unless the MoveTarget is a bSpecialMove NavigationPoint whose
        // eventSuggestMovePreparation(Pawn) answers true, eventNotifyHitMover(HitNormal, Mover) [0x10349420] (neither event tests
        // IsProbing). Otherwise (no Pawn, no MoveTarget, another wall): without bAdjusting the Pawn's SerpentineDir is negated and
        // PickWallAdjust tried; bAdjusting, or no adjustment found: MoveTimer = -1.0.
        public static void AIControllerAdjustFromWall(IUEHp3PhysHost h, UEHp3ControllerActor c, int latentAction, Vector3 hitNormal, UEOctreeActor wall)
        {
            if (!c.bAdjustFromWalls) return;
            if (latentAction != 501 && latentAction != 503) return;
            var mt = c.MoveTarget;
            if (c.Pawn is UEHp3PawnActor pawn && mt != null)
            {
                if (wall == null) throw new InvalidOperationException("AAIController::AdjustFromWall: no wall actor (the original calls its vtable)");
                if (wall.IsA("Mover") && HasAssociatedLevelGeometry(mt, wall))
                {
                    bool prepared = mt.IsA("NavigationPoint") && (mt.NavFlags & bSpecialMove) != 0
                                    && UEInterpreter.ToBool(h.CallEvent(mt, "SuggestMovePreparation", UEHp3View.Obj(pawn)));
                    if (!prepared) h.CallEvent(c, "NotifyHitMover", hitNormal, UEHp3View.Obj(wall));
                    return;
                }
            }
            if ((c.CtrlFlags & bAdjusting) == 0)
            {
                var p = c.Pawn as UEHp3PawnActor ?? throw new InvalidOperationException("AAIController::AdjustFromWall without a Pawn (the original reads Pawn->SerpentineDir)");
                Vector3 sd = p.SerpentineDir;
                p.SerpentineDir = new Vector3(F(sd.x * -1.0), F(sd.y * -1.0), F(sd.z * -1.0));
                if (PickWallAdjust(h, p, hitNormal)) return;
            }
            c.MoveTimer = -1f;
        }

        // Original: Engine.dll ?SetAdjustLocation@AAIController@@UAEXVFVector@@@Z [HP3 0x103fcb90] (vtable +0x1ac): bAdjusting, AdjustLoc
        // (AController's [HP3 0x1030a236 export] is empty)
        static void SetAdjustLocation(UEHp3ControllerActor c, Vector3 v)
        {
            if (!c.IsA("AIController")) return;
            c.CtrlFlags |= bAdjusting;
            c.AdjustLoc = v;
        }

        // Original: Engine.dll ?PickWallAdjust@APawn@@QAEHVFVector@@@Z [HP3 0x10477470] (thunk 0x10303607)
        // Falling or no Controller: 0. Flying / swimming: Pick3DWallAdjust (its result). Walking and the rest: is the
        // Controller's Destination (+0x434) visible from the eye or from a point 1.4 radii to the side (the other side when the
        // first is blocked); a jump over the wall (bCanJump 0x2000 while walking: traces up by MAXJUMPHEIGHT, twice for
        // bCanDoubleJump 0x80000, then forward 14 units); else a side step of AdjustDist (1.5 radii + 16, one radius more when
        // the eye trace is blocked) that is clear and clear 14 units forward: SetAdjustLocation there; else the other side.
        // A trace "blocks" when its Actor is set and not the MoveTarget's AssociatedLevelGeometry; "clear" is Time == 1.0.
        // Constants: 1.5 [0x1066712c], 16.0 [0x10674230], -1.0 [0x10667370], 1.4f [0x10674940], 0.0 [0x1065202c],
        // 14.0 [0x1067493c], 1.0 [0x10652998], 0.5 [0x10655410].
        public static bool PickWallAdjust(IUEHp3PhysHost h, UEHp3PawnActor p, Vector3 wallHitNormal)
        {
            byte phys = p.Physics;
            if (phys == 2 || p.Controller is not UEHp3ControllerActor c) return false;
            if (phys == 4 || phys == 3) return Pick3DWallAdjust(h, p, c);
            var hit = NewHit();
            Vector3 L = p.Location, dest = c.Destination;
            var view = new Vector3(L.x, L.y, F((double)p.BaseEyeHeight + L.z));
            float dz = F((double)dest.z - L.z);
            float dx = F((double)dest.x - L.x), dy = F((double)dest.y - L.y);
            float R = p.CollisionRadius;
            float adjustDist = F((double)R * 1.5f + 16f);
            UEOctreeActor geom = c.MoveTarget is { } mt ? AssociatedLevelGeometry(mt) : null;
            bool Blocked() => hit.Actor != null && !ReferenceEquals(hit.Actor, geom);
            void Trace(Vector3 end, Vector3 start, bool cyl) => UEHp3LineCheck.SingleLineCheck(h, hit, p, end, start, 0x286, cyl ? p.GetCylinderExtent() : default);
            // [0x10477557..0x10477596]: below the cylinder's height and inside its radius in XY -> 0 (`jp`: >= and NaN go on)
            if (dz < p.CollisionHeight && ((double)dy * dy + (double)dx * dx) + 0.0 * 0.0 - (double)R * R < 0.0) return false;
            var d2 = new Vector3(dx, dy, 0f);
            if (UE2Math.Size(d2) == 0.0) return false;
            float size = F(UE2Math.Size(d2));
            Vector3 dir = UE2Math.Div(d2, size);
            Trace(dest, view, false);
            if (Blocked()) adjustDist = F((double)adjustDist + R);
            float nx = F(dir.x * -1.0);
            float px = dir.y, py = nx, pz;                     // [-0x1c], [-0x18], [-0x14]: the side direction
            float lx = F((double)dir.y * 1.4f * R), ly = F((double)nx * 1.4f * R), lz = F(0.0 * R);   // [-0x60], [-0x5c], [-0x58]
            bool otherSide = false;                            // [-0x34]
            Vector3 Side() => new Vector3(F((double)lx + view.x), F((double)view.y + ly), F((double)view.z + lz));
            Trace(dest, Side(), false);
            if (Blocked())
            {
                px = F(px * -1.0); py = F(py * -1.0);
                lx = F(lx * -1.0); ly = F(ly * -1.0); lz = F(lz * -1.0);
                otherSide = true;
                Trace(dest, Side(), false);
                if (Blocked()) return false;
            }
            float cdz = F(dir.z * 14.0), cdy = F(dir.y * 14.0), cdx = F(dir.x * 14.0);   // [-0x3c], [-0x38], [-0x70]
            if (phys == 1 && (p.PawnFlags & 0x2000) != 0 && JumpOverWall(h, p, c, hit, L, dest, cdx, cdy, cdz)) return true;
            pz = F((double)adjustDist * 0.0);
            px = F((double)px * adjustDist); py = F((double)py * adjustDist);
            if (StepClear()) return true;
            if (otherSide) return false;
            lx = F(lx * -1.0); ly = F(ly * -1.0); lz = F(lz * -1.0);
            Trace(dest, new Vector3(F((double)lx + view.x), F((double)ly + view.y), F((double)lz + view.z)), false);
            if (hit.Time < 1f) return false;                   // `jnp`: >= 1.0 and NaN go on
            px = F(px * -1.0); py = F(py * -1.0); pz = F(pz * -1.0);
            return StepClear();

            // [0x10477bfa..0x10477d62] / [0x10477e49..0x10477fb3]: the side point clear from the Location, then 14 units on clear
            // (the second trace's Z keeps the side point's Z unrounded): SetAdjustLocation (Controller vtable +0x1ac) and 1
            bool StepClear()
            {
                var s = new Vector3(F((double)px + L.x), F((double)py + L.y), F((double)pz + L.z));
                Trace(s, L, true);
                if (hit.Time != 1f) return false;
                Trace(new Vector3(F((double)s.x + cdx), F((double)s.y + cdy), F((double)pz + L.z + cdz)), s, true);
                if (hit.Time != 1f) return false;
                SetAdjustLocation(c, s);
                return true;
            }
        }

        // PickWallAdjust of a flying / swimming pawn (the wall normal is not read). D = Destination - Location with Z 0, dz the Z
        // difference, AdjustDist = 1.5 radii + 16, the eye point (Location, Z + BaseEyeHeight). A trace "blocks" here when its
        // Actor is not the MoveTarget's AssociatedLevelGeometry (null against null does not block; unlike the walking case an
        // empty hit blocks when there is level geometry).
        // 1. Below the cylinder's top (dz < CollisionHeight), outside its radius in XY and SizeSquared(D) < 4 H^2: one
        //    CollisionHeight up (down when Location.Z < Destination.Z), cylinder trace clear (Time == 1.0), then one radius
        //    along SafeNormal(D) from there clear: SetAdjustLocation(that point), 1. Inside the radius: 0.
        // 2. D normalised (Size 0: 0). The eye to the Destination blocked and dz > 0: 2 H up clear -> adjust 1 H up.
        // 3. The side probes as PickWallAdjust's: 1.4 radii left of the eye (the other side when blocked; both blocked: 0),
        //    the side step of AdjustDist clear and 14 units along D clear -> adjust there; the first side failing tries the
        //    other side (the eye trace there needs Time >= 1.0).
        // 4. Vertical: unless step 1 went up, one H up clear and 14 units along D from there clear -> adjust there; unless step 1
        //    went down, the same one H down; else 0.
        // Constants: 1.5 [0x1066712c], 16.0 [0x10674230], 4.0 [0x106699e8], -1.0 [0x10667370], 1.4f [0x10674940],
        // 0.0 [0x1065202c], 14.0 [0x1067493c], 1.0 [0x10652998]. Traces: ULevel vtable +0xd4 (SingleLineCheck), flags 0x286.
        // Original: Engine.dll ?Pick3DWallAdjust@APawn@@AAEHVFVector@@@Z [HP3 thunk 0x10305b0f, body 0x104739b0]
        static bool Pick3DWallAdjust(IUEHp3PhysHost h, UEHp3PawnActor p, UEHp3ControllerActor c)
        {
            var hit = NewHit();
            Vector3 L = p.Location, dest = c.Destination;
            var view = new Vector3(L.x, L.y, F((double)p.BaseEyeHeight + L.z));                       // [-0x80]
            float dz = F((double)dest.z - L.z);                                                          // [-0x4c]
            float dx = F((double)dest.x - L.x), dy = F((double)dest.y - L.y);                            // [-0x6c] D
            float R = p.CollisionRadius, H = p.CollisionHeight;
            float adjustDist = F((double)R * 1.5f + 16f);                                                // [-0x70]
            UEOctreeActor geom = c.MoveTarget is { } mt ? AssociatedLevelGeometry(mt) : null;            // [-0x48]
            int vert = 0;                                                                                // [-0x74]
            void Trace(Vector3 end, Vector3 start, bool cyl) => UEHp3LineCheck.SingleLineCheck(h, hit, p, end, start, 0x286, cyl ? p.GetCylinderExtent() : default);
            bool Blocked() => !ReferenceEquals(hit.Actor, geom);
            bool Adjust(Vector3 v) { SetAdjustLocation(c, v); return true; }
            var d = new Vector3(dx, dy, 0f);
            // [0x10473aac..0x10473cf7] (`jp`: not below, NaN go to the general case)
            if (dz < H)
            {
                if (((double)dy * dy + (double)dx * dx) + 0.0 * 0.0 - (double)R * R < 0.0) return false;
                float sq = F(UE2Math.SizeSquared(d));
                if (sq < (double)H * H * 4.0)
                {
                    float up = H; vert = 1;                                                              // [-0x20]
                    if (L.z < dest.z) { up = F(H * -1.0); vert = -1; }
                    var top = new Vector3(L.x, L.y, F((double)up + L.z));
                    Trace(top, L, true);
                    if (hit.Time == 1f)
                    {
                        Vector3 n = UE2Math.SafeNormal(d);
                        float nx = F((double)n.x * R), ny = F((double)n.y * R), nz = F((double)n.z * R);
                        Trace(new Vector3(F((double)L.x + nx), F((double)ny + L.y), F(((double)up + L.z) + nz)), top, true);
                        if (hit.Time == 1f) return Adjust(top);
                    }
                }
            }
            // [0x10473cfa..0x10473e65]
            double size = UE2Math.Size(d);
            if (size == 0.0) return false;
            d = UE2Math.Div(d, F(size));
            Trace(dest, view, false);
            if (Blocked() && dz > 0f)                                                                    // `test ah,0x41`: <= and NaN skip
            {
                Trace(new Vector3(L.x, L.y, F(((double)H + H) + L.z)), L, true);
                if (hit.Time == 1f) return Adjust(new Vector3(L.x, L.y, F((double)H + L.z)));
            }
            // [0x10473e6a..0x10474004]: the side of the eye
            float nxm = F(d.x * -1.0);                                                                   // [-0x5c]
            float px = d.y, py = nxm;                                                                    // [-0x28], [-0x24]
            float lz = F(0.0 * R);                                                                       // [-0x4c] -> [-0x30]
            float ly = F((double)nxm * 1.4f * R), lx = F((double)d.y * 1.4f * R);                       // [-0x60] -> [-0x34], [-0x38]
            bool other = false;                                                                          // [-0x2c]
            Trace(dest, new Vector3(F((double)lx + view.x), F((double)view.y + ly), F((double)view.z + lz)), false);
            if (Blocked())
            {
                px = F(px * -1.0); py = F(nxm * -1.0);
                lx = F(lx * -1.0); ly = F(ly * -1.0); other = true; lz = F(lz * -1.0);
                Trace(dest, new Vector3(F((double)lx + view.x), F((double)ly + view.y), F((double)lz + view.z)), false);
                if (Blocked()) return false;
            }
            // [0x1047400a..0x10474393]: the side step
            float cdz = F(d.z * 14.0), cdy = F(d.y * 14.0), cdx = F(d.x * 14.0);                        // [-0x60], [-0x5c], [-0x58]
            px = F((double)px * adjustDist); py = F((double)py * adjustDist);
            float pz = F((double)adjustDist * 0.0);                                                      // [-0x20]
            if (StepClear()) return Adjust(StepPoint());
            if (!other)
            {
                lx = F(lx * -1.0); ly = F(ly * -1.0);
                Trace(dest, new Vector3(F((double)lx + view.x), F((double)ly + view.y), F((double)lz * -1.0 + view.z)), false);
                if (hit.Time < 1f) return false;                                                         // `jnp`: >= 1.0 and NaN go on
                px = F(px * -1.0); py = F(py * -1.0); pz = F(pz * -1.0);
                if (StepClear()) return Adjust(StepPoint());
            }
            // [0x10474398..0x10474640]: up, then down
            if (vert != 1)
            {
                var up = new Vector3(L.x, L.y, F((double)H + L.z));
                Trace(up, L, true);
                if (hit.Time == 1f)
                {
                    Trace(new Vector3(F((double)L.x + cdx), F((double)L.y + cdy), F(((double)H + L.z) + cdz)), up, true);
                    if (hit.Time == 1f) return Adjust(up);
                }
            }
            if (vert == -1) return false;
            float down = F(H * -1.0);                                                                    // [-0x14]
            var dn = new Vector3(L.x, L.y, F((double)down + L.z));
            Trace(dn, L, true);
            if (hit.Time != 1f) return false;
            Trace(new Vector3(F((double)L.x + cdx), F((double)L.y + cdy), F(((double)down + L.z) + cdz)), dn, true);
            if (hit.Time != 1f) return false;
            return Adjust(dn);

            Vector3 StepPoint() => new Vector3(F((double)px + L.x), F((double)py + L.y), F((double)pz + L.z));
            // the step point clear from the Location, then 14 units along D clear (the second trace's Z keeps the step
            // point's Z unrounded)
            bool StepClear()
            {
                Vector3 s = StepPoint();
                Trace(s, L, true);
                if (hit.Time != 1f) return false;
                Trace(new Vector3(F((double)s.x + cdx), F((double)s.y + cdy), F(((double)pz + L.z) + cdz)), s, true);
                return hit.Time == 1f;
            }
        }

        // PickWallAdjust's jump [0x1047782a..0x10477bca]: up by JumpMult * MAXJUMPHEIGHT (GSys +0x70) with the cylinder (flags 0x86);
        // when at least half of it is free, forward 14 units from that height; for a double jump that is blocked there and the
        // first rise went past a single jump's share, forward 14 units from one MAXJUMPHEIGHT up. Clear (Time == 1.0): Velocity =
        // GroundSpeed * SafeNormal(XY to Destination), Acceleration = AccelRate * the same, Velocity.Z = JumpZ, bNoJumpAdjust
        // (0x400000), the Controller's bJumpOverWall (0x1000) and bNotifyApex (0x400), setPhysics(PHYS_Falling, NULL, (0, 0, 1)).
        static bool JumpOverWall(IUEHp3PhysHost h, UEHp3PawnActor p, UEHp3ControllerActor c, UEOctreeCheckResult hit, Vector3 L, Vector3 dest, float cdx, float cdy, float cdz)
        {
            float jm = (p.PawnFlags & 0x80000) != 0 ? 2f : 1f;
            float up = F((double)jm * UEHp3GSys.MAXJUMPHEIGHT);
            UEHp3LineCheck.SingleLineCheck(h, hit, p, new Vector3(L.x, L.y, F((double)up + L.z)), L, 0x86, p.GetCylinderExtent());
            double inv = 1.0 / jm;
            float t1 = hit.Time, invF = F(inv);
            if (!(inv * 0.5f < hit.Time)) return false;       // `jp`: >=, = and NaN skip
            double u = (double)up * hit.Time, z0 = (double)hit.Time * 0.0;
            float uF = F(u), z0F = F(z0);
            var a = new Vector3(F((double)z0F + L.x), F((double)z0F + L.y), F((double)uF + L.z));
            float bx = F(z0 + L.x), by = F((double)z0F + L.y), bz = F((double)uF + L.z);
            UEHp3LineCheck.SingleLineCheck(h, hit, p, new Vector3(F((double)bx + cdx), F((double)by + cdy), F((double)bz + cdz)), a, 0x286, p.GetCylinderExtent());
            if (hit.Time < 1f && jm > 1f && t1 > invF)
            {
                double mj = UEHp3GSys.MAXJUMPHEIGHT;
                var s = new Vector3(L.x, L.y, F(mj + L.z));
                UEHp3LineCheck.SingleLineCheck(h, hit, p, new Vector3(F((double)L.x + cdx), F((double)L.y + cdy), F(mj + L.z + cdz)), s, 0x286, p.GetCylinderExtent());
            }
            if (hit.Time != 1f) return false;
            Vector3 dir = UE2Math.SafeNormal(new Vector3(F((double)dest.x - L.x), F((double)dest.y - L.y), 0f));
            float gs = p.GroundSpeed, ar = p.AccelRate;
            p.Velocity = new Vector3(F((double)gs * dir.x), F((double)gs * dir.y), p.JumpZ);
            p.Acceleration = new Vector3(F((double)ar * dir.x), F((double)ar * dir.y), F((double)ar * dir.z));
            p.PawnFlags |= 0x400000;
            c.CtrlFlags |= 0x1000;
            c.CtrlFlags |= 0x400;
            h.SetPhysics(p, 2, null, new Vector3(0f, 0f, 1f));
            return true;
        }

        // Original: Engine.dll ?SuggestFallVelocity@AActor@@QAE?AVFVector@@V2@0MMMM@Z [HP3 0x10472460] (thunk 0x1030c996)
        // Gravity is PhysicsVolume (+0x14c) Gravity.z (+0x488); "default" gravity is the volume class's default actor's.
        // Constants: 0.0 [0x1065202c], 0.5 [0x10655410], 50.0 [0x10674824], 4.0 [0x106699e8], 0.05f [0x1067052c].
        public static Vector3 SuggestFallVelocity(UEOctreeActor a, Vector3 dest, Vector3 start, float xySpeed, float baseZ, float jumpZ, float maxXYSpeed)
        {
            float dz = F((double)dest.z - start.z);
            Vector3 delta = new Vector3(F((double)dest.x - start.x), F((double)dest.y - start.y), 0f);
            float dist = F(UE2Math.Size(delta));
            if (dist == 0f || xySpeed == 0f) return new Vector3(0f, 0f, baseZ < jumpZ ? jumpZ : baseZ);   // fcomp; test ah,1
            delta = UE2Math.Div(delta, dist);
            UEHp3PhysicsVolumeActor vol = a.PhysicsVolume;
            float gz = vol.Gravity.z;
            if (!(gz < 0f) && !float.IsNaN(gz)) return new Vector3(F((double)delta.x * xySpeed), F((double)delta.y * xySpeed), F((double)delta.z * xySpeed));
            float gravZ = F(gz * 0.5);
            float t = F((double)dist / xySpeed);
            float defGz() => vol.DefaultGravityZ;
            if (dz < 0f && gz > defGz()) t = F(t - Math.Sqrt((double)dz / gravZ));   // fstp qword; appSqrt; fsub qword
            float zNeeded = F((double)dz / t - (double)t * gravZ);
            if (dz > 0f && gz <= defGz()) zNeeded = F(zNeeded + 50.0);   // test ah,0x41; jp: less or equal
            if (zNeeded < baseZ)
            {
                double sq = Math.Sqrt((double)dz * gravZ * 4.0 + (double)baseZ * baseZ);
                double v = (sq - baseZ) / ((double)gravZ + gravZ);
                if (v < 0.05f) v = 0.05f;
                double xy = dist / v;
                xySpeed = maxXYSpeed > xy || double.IsNaN(xy) || float.IsNaN(maxXYSpeed) ? F(xy) : maxXYSpeed;
                zNeeded = baseZ;
            }
            else
            {
                double lim = (double)baseZ + jumpZ;
                if (zNeeded > lim) { xySpeed = F(lim / zNeeded * xySpeed); zNeeded = F(lim); }
            }
            return new Vector3(F((double)delta.x * xySpeed), F((double)delta.y * xySpeed), zNeeded);
        }

        // Original: Engine.dll ?execMoveTo@AController@@QAEXAAUFFrame@@QAX@Z [HP3 0x103febf0]
        // Returns whether the latent poll (501) was set. bShouldWalk's default is Pawn +0x408 bit 3, read before the Pawn test
        // and before the parameter is read, given or not [HP3 0x103fec38]: without a Pawn the original reads NULL +0x408.
        public static bool ExecMoveTo(IUEHp3PhysHost h, UEHp3ControllerActor c, Vector3 dest, UEOctreeActor viewFocus, bool? bShouldWalk)
        {
            if (c.Pawn == null) Unported("AController::execMoveTo without a Pawn (the original reads NULL +0x408 [HP3 0x103fec38])");
            c.bMoveToSuccess = true;
            if (c.Pawn is not UEHp3PawnActor p) return false;
            bool walk = bShouldWalk ?? (p.PawnFlags & bIsWalking) != 0;
            if (walk != ((p.PawnFlags & bIsWalking) != 0)) h.CallEvent(p, "SetWalking", walk);
            p = c.Pawn as UEHp3PawnActor ?? throw new NotSupportedException("AController::execMoveTo: SetWalking left no Pawn (the original reads NULL)");
            float moveSize = F(UE2Math.Size(Sub(dest, p.Location)));
            c.MoveTarget = null;
            p.PawnFlags &= ~bReducedSpeed;
            p.DesiredSpeed = p.MaxDesiredSpeed;
            p.DestinationOffset = 0f;
            p.NextPathRadius = 0f;
            c.Focus = viewFocus;
            SetMoveTimer(p, moveSize);
            c.Destination = dest;
            if (c.Focus == null) c.FocalPoint = dest;
            c.CtrlFlags &= ~bAdjusting;
            c.CurrentPath = null;
            ClearSerpentine(p);
            c.AdjustLoc = c.Destination;
            c.CtrlFlags &= ~bAdvancedTactics;
            PawnMoveToward(h, p, c.Destination, null);
            return true;
        }

        // Original: Engine.dll ?execPollMoveTo@AController@@QAEXAAUFFrame@@QAX@Z [HP3 0x10402c30]
        // Returns the LatentAction left: 501 keeps polling, 0 ends the latent. MoveTimer < 0.0 (fcomp [0x1065202c] = 0.0; NaN
        // goes on) ends it unless falling; bAdjusting moves toward AdjustLoc first.
        public static int PollMoveTo(IUEHp3PhysHost h, UEHp3ControllerActor c)
        {
            const int Poll = 501;
            if (c.Pawn is not UEHp3PawnActor p || (c.MoveTimer < 0f && p.Physics != 2)) { c.bMoveToSuccess = false; return 0; }
            if ((c.CtrlFlags & bAdjusting) != 0)
            {
                c.CtrlFlags = PawnMoveToward(h, p, c.AdjustLoc, null) ? c.CtrlFlags & ~bAdjusting : c.CtrlFlags | bAdjusting;
                if ((c.CtrlFlags & bAdjusting) != 0) { CheckFears(c); return Poll; }
            }
            if (c.Pawn is not UEHp3PawnActor p2 || PawnMoveToward(h, p2, c.Destination, null)) return 0;
            CheckFears(c);
            return Poll;
        }

        // Original: Engine.dll ?CheckFears@AController@@QAEXXZ [HP3 0x103feeb0]: nothing while Pawn.Acceleration (+0x174) is zero
        // or both FearSpots (+0x554) are None
        static void CheckFears(UEHp3ControllerActor c)
        {
            if (c.Pawn is UEHp3PawnActor p && !IsZero(p.Acceleration) && (c.FearSpot(0) != null || c.FearSpot(1) != null))
                Unported("AController::CheckFears with a FearSpot");
        }

        // Original: Engine.dll ?execPollMoveToward@AController@@QAEXAAUFFrame@@QAX@Z [HP3 0x103ff300]
        // Returns the LatentAction left: 503 keeps polling, 0 ends the latent.
        public static int PollMoveToward(IUEHp3PhysHost h, UEHp3ControllerActor c)
        {
            const int Poll = 503;
            int latent = Poll;
            UEHp3PawnActor p = c.Pawn as UEHp3PawnActor;
            if (c.MoveTarget == null || p == null || (!(0f <= c.MoveTimer) && p.Physics != 2)) { c.bMoveToSuccess = false; return 0; }
            if ((c.CtrlFlags & bPreparingMove) != 0) return Poll;
            if ((c.CtrlFlags & bAdjusting) != 0)
                c.CtrlFlags = PawnMoveToward(h, p, c.AdjustLoc, c.MoveTarget) ? c.CtrlFlags & ~bAdjusting : c.CtrlFlags | bAdjusting;
            if (c.MoveTarget == null || c.Pawn == null) { c.bMoveToSuccess = false; return 0; }
            if ((c.CtrlFlags & bAdjusting) != 0) return Poll;
            c.Destination = c.MoveTarget.Location;
            if (p.Physics == 4) Unported("AController::execPollMoveToward flying");
            else if (p.Physics == 9) Unported("AController::execPollMoveToward spider");
            float saved = p.DesiredSpeed;
            if (PawnMoveToward(h, p, c.Destination, c.MoveTarget)) latent = 0;
            else
            {
                if (c.MoveTarget == null) { c.bMoveToSuccess = false; return 0; }
                p = c.Pawn as UEHp3PawnActor;
                if (p != null && p.Physics == 1)
                {
                    Vector3 dest = c.Destination;
                    double dz = (double)p.Location.z - dest.z;
                    var d = new Vector3(F((double)p.Location.x - dest.x), F((double)p.Location.y - dest.y), 0f);
                    float r = p.CollisionRadius;
                    if (UE2Math.SizeSquared(d) < (double)r * r)
                    {
                        c.MoveTimer = F((double)c.MoveTimer - p.AvgPhysicsTime);
                        if ((double)p.MaxStepHeight + p.MaxStepHeight + p.CollisionRadius < dz)
                        {
                            var hit = NewHit();
                            UEHp3LineCheck.SingleLineCheck(h, hit, p, dest, p.Location, 0x286, default);
                            if (hit.Time < 1f && hit.Actor != c.MoveTarget) { latent = 0; c.bMoveToSuccess = false; }
                        }
                    }
                }
            }
            p = c.Pawn as UEHp3PawnActor;
            if (c.MoveTarget == null || p == null) { c.bMoveToSuccess = false; return 0; }
            if (latent != 0 && (c.FearSpot(0) != null || c.FearSpot(1) != null) && !(p.Acceleration.x == 0f && p.Acceleration.y == 0f && p.Acceleration.z == 0f))
                Unported("AController::CheckFears with a FearSpot");
            c.Destination = c.MoveTarget.Location;
            if (!c.MoveTarget.IsA("Pawn")) return latent;
            p.DesiredSpeed = saved;
            if ((p.PawnFlags & bCanSwim) != 0) return latent;
            if (c.MoveTarget.PhysicsVolume.bWaterVolume) c.MoveTimer = -1f;
            return latent;
        }
    }
}
