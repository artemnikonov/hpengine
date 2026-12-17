// HP3 (D-93, stage 3): actor physics, ported from the HP3 Engine.dll disassembly. UE2 bodies: a new module next to the
// UE1 physics of HP1/HP2, not a copy of it.
// Every virtual the bodies call (the AActor vtable slot is named at each method) and every body not ported yet is
// IUEHp3PhysHost, so each body's inputs and outputs are explicit. x87 runs at 53 bits in HP3 (FPCW 0x027F): a register
// operation is a C# double operation, a store to a dword is a cast to float.
// Judge: tools/hp3/move_judge.py (the real bodies under unicorn).
using System;
using HP1.UEScript.Render;
using Vector3 = HP1.UEScript.UEVector;

namespace HP1.UEScript
{
    // The AActor fields physics reads or writes beyond MoveActor's (HP3 offsets, ShippedLayout of Engine.u).
    public partial class UEOctreeActor
    {
        Vector3 _velocity; public Vector3 Velocity { get => Obj is null ? _velocity : UEHp3View.V(Obj, K_Velocity); set { if (Obj is null) _velocity = value; else UEHp3View.Set(Obj, K_Velocity, value); } }   // 0x168
        Vector3 _acceleration; public Vector3 Acceleration { get => Obj is null ? _acceleration : UEHp3View.V(Obj, K_Acceleration); set { if (Obj is null) _acceleration = value; else UEHp3View.Set(Obj, K_Acceleration, value); } }   // 0x174
        UERotator _rotationRate; public UERotator RotationRate { get => Obj is null ? _rotationRate : UEHp3View.R(Obj, K_RotationRate); set { if (Obj is null) _rotationRate = value; else UEHp3View.Set(Obj, K_RotationRate, value); } }   // 0x314
        UERotator _desiredRotation; public UERotator DesiredRotation { get => Obj is null ? _desiredRotation : UEHp3View.R(Obj, K_DesiredRotation); set { if (Obj is null) _desiredRotation = value; else UEHp3View.Set(Obj, K_DesiredRotation, value); } }   // 0x320
        UEOctreeActor _pendingTouch; public UEOctreeActor PendingTouch { get => Obj is null ? _pendingTouch : (UEOctreeActor)Views.Octree(UEHp3View.Get(Obj, K_PendingTouch) as UEObject); set { if (Obj is null) _pendingTouch = value; else UEHp3View.Set(Obj, K_PendingTouch, UEHp3View.Obj(value)); } }   // 0x32c
        UEHp3PhysicsVolumeActor _physicsVolume; public UEHp3PhysicsVolumeActor PhysicsVolume { get => Obj is null ? _physicsVolume : (UEHp3PhysicsVolumeActor)Views.Octree(UEHp3View.Get(Obj, K_PhysicsVolume) as UEObject); set { if (Obj is null) _physicsVolume = value; else UEHp3View.Set(Obj, K_PhysicsVolume, UEHp3View.Obj(value)); } }   // 0x14c
        float _lastRenderTime; public float LastRenderTime { get => Obj is null ? _lastRenderTime : UEHp3View.F(Obj, K_LastRenderTime); set { if (Obj is null) _lastRenderTime = value; else UEHp3View.Set(Obj, K_LastRenderTime, value); } }   // 0xbc
        float _mass; public float Mass { get => Obj is null ? _mass : UEHp3View.F(Obj, K_Mass); set { if (Obj is null) _mass = value; else UEHp3View.Set(Obj, K_Mass, value); } }   // 0x30c
        float _buoyancy; public float Buoyancy { get => Obj is null ? _buoyancy : UEHp3View.F(Obj, K_Buoyancy); set { if (Obj is null) _buoyancy = value; else UEHp3View.Set(Obj, K_Buoyancy, value); } }   // 0x310
        bool _bTrailerAllowRotation; public bool bTrailerAllowRotation { get => Obj is null ? _bTrailerAllowRotation : UEHp3View.Z(Obj, K_bTrailerAllowRotation); set { if (Obj is null) _bTrailerAllowRotation = value; else UEHp3View.Set(Obj, K_bTrailerAllowRotation, value); } }   // 0x70 bit 0x1000000
        bool _bTrailerSameRotation; public bool bTrailerSameRotation { get => Obj is null ? _bTrailerSameRotation : UEHp3View.Z(Obj, K_bTrailerSameRotation); set { if (Obj is null) _bTrailerSameRotation = value; else UEHp3View.Set(Obj, K_bTrailerSameRotation, value); } }   // 0x70 bit 0x2000000
        bool _bTrailerPrePivot; public bool bTrailerPrePivot { get => Obj is null ? _bTrailerPrePivot : UEHp3View.Z(Obj, K_bTrailerPrePivot); set { if (Obj is null) _bTrailerPrePivot = value; else UEHp3View.Set(Obj, K_bTrailerPrePivot, value); } }   // 0x70 bit 0x4000000
        bool _bOrientOnSlope; public bool bOrientOnSlope { get => Obj is null ? _bOrientOnSlope : UEHp3View.Z(Obj, K_bOrientOnSlope); set { if (Obj is null) _bOrientOnSlope = value; else UEHp3View.Set(Obj, K_bOrientOnSlope, value); } }   // 0x70 bit 0x20000000
        bool _bIgnoreOutOfWorld; public bool bIgnoreOutOfWorld { get => Obj is null ? _bIgnoreOutOfWorld : UEHp3View.Z(Obj, K_bIgnoreOutOfWorld); set { if (Obj is null) _bIgnoreOutOfWorld = value; else UEHp3View.Set(Obj, K_bIgnoreOutOfWorld, value); } }   // 0x2ec bit 0x2000
        bool _bBounce; public bool bBounce { get => Obj is null ? _bBounce : UEHp3View.Z(Obj, K_bBounce); set { if (Obj is null) _bBounce = value; else UEHp3View.Set(Obj, K_bBounce, value); } }   // 0x2ec bit 0x4000
        bool _bFixedRotationDir; public bool bFixedRotationDir { get => Obj is null ? _bFixedRotationDir : UEHp3View.Z(Obj, K_bFixedRotationDir); set { if (Obj is null) _bFixedRotationDir = value; else UEHp3View.Set(Obj, K_bFixedRotationDir, value); } }   // 0x2ec bit 0x8000
        bool _bRotateToDesired; public bool bRotateToDesired { get => Obj is null ? _bRotateToDesired : UEHp3View.Z(Obj, K_bRotateToDesired); set { if (Obj is null) _bRotateToDesired = value; else UEHp3View.Set(Obj, K_bRotateToDesired, value); } }   // 0x2ec bit 0x10000
        bool _bInterpolating; public bool bInterpolating { get => Obj is null ? _bInterpolating : UEHp3View.Z(Obj, K_bInterpolating); set { if (Obj is null) _bInterpolating = value; else UEHp3View.Set(Obj, K_bInterpolating, value); } }   // 0x2ec bit 0x20000
        // Region (0xa8): Zone, iLeaf, ZoneNumber (0xb0)
        UEHp3ZoneInfoActor _regionZone; byte _regionZoneNumber;
        public UEHp3ZoneInfoActor RegionZone
        {
            get => Obj is null ? _regionZone : (UEHp3ZoneInfoActor)Views.Octree((UEHp3View.Get(Obj, K_Region) as UEObject)?.Props.Get(PK.Zone) as UEObject);
            set { if (Obj is null) _regionZone = value; else SetRegion(UEHp3View.Obj(value), null); }
        }
        public byte RegionZoneNumber
        {
            get => Obj is null ? _regionZoneNumber : (UEHp3View.Get(Obj, K_Region) as UEObject)?.Props.Get(PK.ZoneNumber) is { } n ? (byte)UEValue.ToInt(n) : (byte)0;
            set { if (Obj is null) _regionZoneNumber = value; else SetRegion(null, value); }
        }
        void SetRegion(UEObject zone, byte? number)
        {
            var r = UEHp3View.Get(Obj, K_Region) as UEObject;
            UEHp3View.Set(Obj, K_Region, UEObject.MakeRegion(zone ?? r?.Props.Get("Zone") as UEObject, r?.Props.Get("iLeaf") is { } l ? UEValue.ToInt(l) : -1,
                number ?? (r?.Props.Get("ZoneNumber") is { } n ? (byte)UEValue.ToInt(n) : (byte)0)));
        }
        static readonly int K_Acceleration = UEHp3View.Key("Acceleration");
        static readonly int K_Buoyancy = UEHp3View.Key("Buoyancy");
        static readonly int K_DesiredRotation = UEHp3View.Key("DesiredRotation");
        static readonly int K_LastRenderTime = UEHp3View.Key("LastRenderTime");
        static readonly int K_Mass = UEHp3View.Key("Mass");
        static readonly int K_PendingTouch = UEHp3View.Key("PendingTouch");
        static readonly int K_PhysicsVolume = UEHp3View.Key("PhysicsVolume");
        static readonly int K_RotationRate = UEHp3View.Key("RotationRate");
        static readonly int K_Velocity = UEHp3View.Key("Velocity");
        static readonly int K_bBounce = UEHp3View.Key("bBounce");
        static readonly int K_bFixedRotationDir = UEHp3View.Key("bFixedRotationDir");
        static readonly int K_bIgnoreOutOfWorld = UEHp3View.Key("bIgnoreOutOfWorld");
        static readonly int K_bInterpolating = UEHp3View.Key("bInterpolating");
        static readonly int K_bOrientOnSlope = UEHp3View.Key("bOrientOnSlope");
        static readonly int K_bRotateToDesired = UEHp3View.Key("bRotateToDesired");
        static readonly int K_bTrailerAllowRotation = UEHp3View.Key("bTrailerAllowRotation");
        static readonly int K_bTrailerPrePivot = UEHp3View.Key("bTrailerPrePivot");
        static readonly int K_bTrailerSameRotation = UEHp3View.Key("bTrailerSameRotation");
    }

    public class UEHp3ZoneInfoActor : UEOctreeActor
    {
        float _killZ; public float KillZ { get => Obj is null ? _killZ : UEHp3View.F(Obj, K_KillZ); set { if (Obj is null) _killZ = value; else UEHp3View.Set(Obj, K_KillZ, value); } }   // 0x40c
        byte _killZType; public byte KillZType { get => Obj is null ? _killZType : UEHp3View.B(Obj, K_KillZType); set { if (Obj is null) _killZType = value; else UEHp3View.Set(Obj, K_KillZType, value); } }   // 0x410
        bool _bSoftKillZ; public bool bSoftKillZ { get => Obj is null ? _bSoftKillZ : UEHp3View.Z(Obj, K_bSoftKillZ); set { if (Obj is null) _bSoftKillZ = value; else UEHp3View.Set(Obj, K_bSoftKillZ, value); } }   // 0x414 bit 0x1
        static readonly int K_KillZ = UEHp3View.Key("KillZ");
        static readonly int K_KillZType = UEHp3View.Key("KillZType");
        static readonly int K_bSoftKillZ = UEHp3View.Key("bSoftKillZ");
    }

    public sealed partial class UEHp3LevelInfoActor : UEHp3ZoneInfoActor
    {
        float _timeSeconds; public float TimeSeconds { get => Obj is null ? _timeSeconds : UEHp3View.F(Obj, K_TimeSeconds); set { if (Obj is null) _timeSeconds = value; else UEHp3View.Set(Obj, K_TimeSeconds, value); } }   // 0x488
        static readonly int K_TimeSeconds = UEHp3View.Key("TimeSeconds");
    }

    public sealed partial class UEHp3PhysicsVolumeActor : UEHp3VolumeActor
    {
        Vector3 _zoneVelocity; public Vector3 ZoneVelocity { get => Obj is null ? _zoneVelocity : UEHp3View.V(Obj, K_ZoneVelocity); set { if (Obj is null) _zoneVelocity = value; else UEHp3View.Set(Obj, K_ZoneVelocity, value); } }   // 0x474
        Vector3 _gravity; public Vector3 Gravity { get => Obj is null ? _gravity : UEHp3View.V(Obj, K_Gravity); set { if (Obj is null) _gravity = value; else UEHp3View.Set(Obj, K_Gravity, value); } }   // 0x480
        float _terminalVelocity; public float TerminalVelocity { get => Obj is null ? _terminalVelocity : UEHp3View.F(Obj, K_TerminalVelocity); set { if (Obj is null) _terminalVelocity = value; else UEHp3View.Set(Obj, K_TerminalVelocity, value); } }   // 0x490
        float _fluidFriction; public float FluidFriction { get => Obj is null ? _fluidFriction : UEHp3View.F(Obj, K_FluidFriction); set { if (Obj is null) _fluidFriction = value; else UEHp3View.Set(Obj, K_FluidFriction, value); } }   // 0x4b0
        bool _bBounceVelocity; public bool bBounceVelocity { get => Obj is null ? _bBounceVelocity : UEHp3View.Z(Obj, K_bBounceVelocity); set { if (Obj is null) _bBounceVelocity = value; else UEHp3View.Set(Obj, K_bBounceVelocity, value); } }   // 0x4cc bit 0x8
        bool _bWaterVolume; public bool bWaterVolume { get => Obj is null ? _bWaterVolume : UEHp3View.Z(Obj, K_bWaterVolume); set { if (Obj is null) _bWaterVolume = value; else UEHp3View.Set(Obj, K_bWaterVolume, value); } }   // 0x4cc bit 0x20
        UEOctreePrimitive _brush;
        public UEOctreePrimitive Brush { get => Obj is null ? _brush : Views.BrushModelOf(Obj); set => Unbound(_brush = value); }   // 0x264, the UModel
        static readonly int K_ZoneVelocity = UEHp3View.Key("ZoneVelocity");
        static readonly int K_Gravity = UEHp3View.Key("Gravity");
        static readonly int K_TerminalVelocity = UEHp3View.Key("TerminalVelocity");
        static readonly int K_FluidFriction = UEHp3View.Key("FluidFriction");
        static readonly int K_bBounceVelocity = UEHp3View.Key("bBounceVelocity");
        static readonly int K_bWaterVolume = UEHp3View.Key("bWaterVolume");
        // GetDefaultActor(GetClass())->Gravity.z (+0x488): the class default; an unbound volume takes the host's value
        float _defaultGravityZ; public float DefaultGravityZ { get => Obj is null ? _defaultGravityZ : UEInterpreter.AsVector3(UEObject.ClassDefaultVector(Obj.Class, "Gravity") ?? throw new System.IO.InvalidDataException($"no class default Gravity for {Obj.Class.Name}")).z; set => Unbound(_defaultGravityZ = value); }
    }

    public sealed partial class UEHp3DecorationActor : UEOctreeActor
    {
        int _numLandings; public int numLandings { get => Obj is null ? _numLandings : UEHp3View.I(Obj, K_numLandings); set { if (Obj is null) _numLandings = value; else UEHp3View.Set(Obj, K_numLandings, value); } }   // 0x408
        static readonly int K_numLandings = UEHp3View.Key("numLandings");
    }

    // ALineOfSightTrigger (Engine.u ShippedLayout): MaxViewDist 0x3f8, OldTickTime 0x3fc, bEnabled 0x400 bit 0x1, bTriggered
    // 0x400 bit 0x2, SeenActor 0x408, RequiredViewDir 0x410.
    public sealed class UEHp3LineOfSightTriggerActor : UEOctreeActor
    {
        float _maxViewDist; public float MaxViewDist { get => Obj is null ? _maxViewDist : UEHp3View.F(Obj, K_MaxViewDist); set { if (Obj is null) _maxViewDist = value; else UEHp3View.Set(Obj, K_MaxViewDist, value); } }
        float _oldTickTime; public float OldTickTime { get => Obj is null ? _oldTickTime : UEHp3View.F(Obj, K_OldTickTime); set { if (Obj is null) _oldTickTime = value; else UEHp3View.Set(Obj, K_OldTickTime, value); } }
        bool _bEnabled; public bool bEnabled { get => Obj is null ? _bEnabled : UEHp3View.Z(Obj, K_bEnabled); set { if (Obj is null) _bEnabled = value; else UEHp3View.Set(Obj, K_bEnabled, value); } }
        bool _bTriggered; public bool bTriggered { get => Obj is null ? _bTriggered : UEHp3View.Z(Obj, K_bTriggered); set { if (Obj is null) _bTriggered = value; else UEHp3View.Set(Obj, K_bTriggered, value); } }
        UEOctreeActor _seenActor; public UEOctreeActor SeenActor { get => Obj is null ? _seenActor : Views.Octree(UEHp3View.Get(Obj, K_SeenActor) as UEObject); set { if (Obj is null) _seenActor = value; else UEHp3View.Set(Obj, K_SeenActor, UEHp3View.Obj(value)); } }
        float _requiredViewDir; public float RequiredViewDir { get => Obj is null ? _requiredViewDir : UEHp3View.F(Obj, K_RequiredViewDir); set { if (Obj is null) _requiredViewDir = value; else UEHp3View.Set(Obj, K_RequiredViewDir, value); } }
        static readonly int K_MaxViewDist = UEHp3View.Key("MaxViewDist"), K_OldTickTime = UEHp3View.Key("OldTickTime"), K_bEnabled = UEHp3View.Key("bEnabled"),
            K_bTriggered = UEHp3View.Key("bTriggered"), K_SeenActor = UEHp3View.Key("SeenActor"), K_RequiredViewDir = UEHp3View.Key("RequiredViewDir");
    }

    public partial class UEHp3ProjectileActor
    {
        UEOctreeActor _zeroCollider; public UEOctreeActor ZeroCollider { get => Obj is null ? _zeroCollider : (UEOctreeActor)Views.Octree(UEHp3View.Get(Obj, K_ZeroCollider) as UEObject); set { if (Obj is null) _zeroCollider = value; else UEHp3View.Set(Obj, K_ZeroCollider, UEHp3View.Obj(value)); } }   // 0x404
        float _defaultCollisionRadius, _defaultCollisionHeight;   // GetClass()->GetDefaultActor()'s 0x2dc, 0x2e4
        public float DefaultCollisionRadius { get => Obj is null ? _defaultCollisionRadius : UEValue.AsFloat(UEObject.ClassDefaultScalar(Obj.Class, "CollisionRadius")); set => Unbound(_defaultCollisionRadius = value); }
        public float DefaultCollisionHeight { get => Obj is null ? _defaultCollisionHeight : UEValue.AsFloat(UEObject.ClassDefaultScalar(Obj.Class, "CollisionHeight")); set => Unbound(_defaultCollisionHeight = value); }
        static readonly int K_ZeroCollider = UEHp3View.Key("ZeroCollider");
        bool _bSwitchToZeroCollision; public bool bSwitchToZeroCollision { get => Obj is null ? _bSwitchToZeroCollision : UEHp3View.Z(Obj, K_bSwitchToZeroCollision); set { if (Obj is null) _bSwitchToZeroCollision = value; else UEHp3View.Set(Obj, K_bSwitchToZeroCollision, value); } }   // 0x408 bit 0x1
        static readonly int K_bSwitchToZeroCollision = UEHp3View.Key("bSwitchToZeroCollision");
        float _maxSpeed; public float MaxSpeed { get => Obj is null ? _maxSpeed : UEHp3View.F(Obj, K_MaxSpeed); set { if (Obj is null) _maxSpeed = value; else UEHp3View.Set(Obj, K_MaxSpeed, value); } }   // 0x3fc
        static readonly int K_MaxSpeed = UEHp3View.Key("MaxSpeed");
    }

    public partial class UEOctreeActor
    {
        // AStaticMeshActor's bExactProjectileCollision (0x3f8 bit 0x1), false for any other class (IsA(AStaticMeshActor) first)
        bool _exactProjectileCollision;
        public bool StaticMeshExactProjectileCollision
        {
            get => Obj is null ? _exactProjectileCollision : UEHp3View.IsA(Obj, "StaticMeshActor") && UEHp3View.Z(Obj, K_bExactProjectileCollision);
            set => Unbound(_exactProjectileCollision = value);
        }
        static readonly int K_bExactProjectileCollision = UEHp3View.Key("bExactProjectileCollision");
    }

    public partial class UEHp3ControllerActor : UEOctreeActor
    {
        float _moveTimer; public float MoveTimer { get => Obj is null ? _moveTimer : UEHp3View.F(Obj, K_MoveTimer); set { if (Obj is null) _moveTimer = value; else UEHp3View.Set(Obj, K_MoveTimer, value); } }   // 0x428
        static readonly int K_MoveTimer = UEHp3View.Key("MoveTimer");
    }

    public partial class UEHp3PawnActor
    {
        // 0x408: bIsWalking 0x8, bUseAccelRateForWalkingBrake 0x10, bWantsToCrouch 0x40, bIsCrouched 0x80, bTryToUncrouch 0x100,
        // bCanCrouch 0x200, bSimulateGravity 0x1000000 (bCrawler 0x400 is UEOctreeActor.bCrawler)
        float _desiredSpeed; public float DesiredSpeed { get => Obj is null ? _desiredSpeed : UEHp3View.F(Obj, K_DesiredSpeed); set { if (Obj is null) _desiredSpeed = value; else UEHp3View.Set(Obj, K_DesiredSpeed, value); } }   // 0x414
        float _avgPhysicsTime; public float AvgPhysicsTime { get => Obj is null ? _avgPhysicsTime : UEHp3View.F(Obj, K_AvgPhysicsTime); set { if (Obj is null) _avgPhysicsTime = value; else UEHp3View.Set(Obj, K_AvgPhysicsTime, value); } }   // 0x434
        float _uncrouchTime; public float UncrouchTime { get => Obj is null ? _uncrouchTime : UEHp3View.F(Obj, K_UncrouchTime); set { if (Obj is null) _uncrouchTime = value; else UEHp3View.Set(Obj, K_UncrouchTime, value); } }   // 0x468
        float _accelRate; public float AccelRate { get => Obj is null ? _accelRate : UEHp3View.F(Obj, K_AccelRate); set { if (Obj is null) _accelRate = value; else UEHp3View.Set(Obj, K_AccelRate, value); } }   // 0x480
        float _walkingPct; public float WalkingPct { get => Obj is null ? _walkingPct : UEHp3View.F(Obj, K_WalkingPct); set { if (Obj is null) _walkingPct = value; else UEHp3View.Set(Obj, K_WalkingPct, value); } }   // 0x48c
        float _oldZ; public float OldZ { get => Obj is null ? _oldZ : UEHp3View.F(Obj, K_OldZ); set { if (Obj is null) _oldZ = value; else UEHp3View.Set(Obj, K_OldZ, value); } }   // 0x4e0
        Vector3 _constantAcceleration; public Vector3 ConstantAcceleration { get => Obj is null ? _constantAcceleration : UEHp3View.V(Obj, K_ConstantAcceleration); set { if (Obj is null) _constantAcceleration = value; else UEHp3View.Set(Obj, K_ConstantAcceleration, value); } }   // 0x498
        Vector3 _oldAcceleration; public Vector3 OldAcceleration { get => Obj is null ? _oldAcceleration : UEHp3View.V(Obj, K_OldAcceleration); set { if (Obj is null) _oldAcceleration = value; else UEHp3View.Set(Obj, K_OldAcceleration, value); } }   // 0x5b8
        uint _pawnFlags;
        public uint PawnFlags { get => Obj is null ? _pawnFlags : UEHp3View.Word(Obj, 0x408); set { if (Obj is null) _pawnFlags = value; else UEHp3View.SetWord(Obj, 0x408, value); } }
        static readonly int K_DesiredSpeed = UEHp3View.Key("DesiredSpeed");
        static readonly int K_AvgPhysicsTime = UEHp3View.Key("AvgPhysicsTime");
        static readonly int K_UncrouchTime = UEHp3View.Key("UncrouchTime");
        static readonly int K_AccelRate = UEHp3View.Key("AccelRate");
        static readonly int K_WalkingPct = UEHp3View.Key("WalkingPct");
        static readonly int K_OldZ = UEHp3View.Key("OldZ");
        static readonly int K_ConstantAcceleration = UEHp3View.Key("ConstantAcceleration");
        static readonly int K_OldAcceleration = UEHp3View.Key("OldAcceleration");
    }

    // What the physics bodies call outside this file. Names are the original's.
    public interface IUEHp3PhysHost : IUEHp3MoveHost
    {
        bool MoveActor(UEOctreeActor a, Vector3 delta, UERotator newRotation, UEOctreeCheckResult hit, bool bTest, bool bIgnorePawns, bool bIgnoreBases, bool bNoFail);   // ULevel +0xa0
        void DestroyActor(UEOctreeActor a);                                              // ULevel +0xa8 (Actor, bNetForce 0)
        object CallEvent(UEOctreeActor a, string name, params object[] args);           // FindFunctionChecked + ProcessEvent, no IsProbing (eventSetWalking)
        void SetDrawType(UEOctreeActor a, byte drawType);                                // ?SetDrawType@AActor@@QAEXW4EDrawType@@@Z [HP3 0x103e6310]
        void Notify(UEOctreeActor a, string name, Vector3 v, UEOctreeActor other);       // ProcessEvent(ENGINE_x, parms): HitWall, Landed
        void FellOutOfWorld(UEOctreeActor a, byte killType);                             // ?eventFellOutOfWorld@AActor [HP3 0x10320640], inlined: no IsProbing
        void PhysFalling(UEOctreeActor a, float deltaTime, int iterations);              // AActor +0x130
        void PhysPushPulled(UEOctreeActor a, float deltaTime, int iterations);           // AActor +0x134
        void PhysKarma(UEOctreeActor a, float deltaTime);                                // AActor +0x14c
        void PhysKarmaRagDoll(UEOctreeActor a, float deltaTime);                         // ?physKarmaRagDoll@AActor@@QAEXM@Z [HP3 0x103ca000]
        void PhysRootMotion(UEOctreeActor a, float deltaTime);                           // ?physRootMotion@AActor@@QAEXM@Z [HP3 0x10485670]
        bool FarMoveActor(UEOctreeActor a, Vector3 dest, bool bTest, bool bNoCheck, bool bAttachedMove);   // ULevel +0xa4
        void SetPhysics(UEOctreeActor a, byte newPhysics, UEOctreeActor newFloor, Vector3 newFloorV);      // AActor +0x11c
        UERotator FindSlopeRotation(UEOctreeActor a, Vector3 floorNormal, UERotator newRotation);          // AActor +0x138
        void ProcessHitWall(UEOctreeActor a, Vector3 hitNormal, UEOctreeActor hitActor);                   // AActor +0x128
        void ProcessLanded(UEOctreeActor a, Vector3 hitNormal, UEOctreeActor hitActor, float remainingTime, int iterations);   // AActor +0x12c
        UEHp3PhysicsVolumeActor DefaultPhysicsVolume(UEOctreeActor levelInfo);          // ?GetDefaultPhysicsVolume@ALevelInfo@@QAEPAVAPhysicsVolume@@XZ [HP3 0x104339f0]
        void BoundProjectileVelocity(UEOctreeActor a);                                   // AActor +0x124
        bool ShrinkCollision(UEOctreeActor a, UEOctreeActor hitActor);                   // AActor +0x144
        void SmoothHitWall(UEOctreeActor a, Vector3 hitNormal, UEOctreeActor hitActor);  // AActor +0x13c
        void StepUp(UEOctreeActor a, Vector3 gravDir, Vector3 desiredDir, Vector3 delta, UEOctreeCheckResult hit);   // AActor +0x140
        void SetCollisionSize(UEOctreeActor a, float radius, float height);              // ?SetCollisionSize@AActor@@QAEXMM@Z [HP3 thunk 0x1030d431]
        // APawn. Not ported yet (the bodies named are the seams of ?startNewPhysics@APawn):
        void PhysWalking(UEHp3PawnActor a, float deltaTime, int iterations);             // ?physWalking@APawn@@QAEXMH@Z [HP3 0x10486910]
        void PhysFlying(UEHp3PawnActor a, float deltaTime, int iterations);              // ?physFlying@APawn@@QAEXMH@Z [HP3 0x104846c0]
        void PhysSwimming(UEHp3PawnActor a, float deltaTime, int iterations);            // ?physSwimming@APawn@@QAEXMH@Z [HP3 0x104889a0]
        void PhysSpider(UEHp3PawnActor a, float deltaTime, int iterations);              // ?physSpider@APawn@@QAEXMH@Z [HP3 0x10489b90]
        void PhysLadder(UEHp3PawnActor a, float deltaTime, int iterations);              // ?physLadder@APawn@@QAEXMH@Z [HP3 0x1047cdd0]
        void Crouch(UEHp3PawnActor a, int bTest);                                        // ?Crouch@APawn@@QAEXH@Z [HP3 0x10471700]
        void UnCrouch(UEHp3PawnActor a, int bTest);                                      // ?UnCrouch@APawn@@QAEXH@Z [HP3 0x10471a90]
        void PawnPhysicsRotation(UEHp3PawnActor a, float deltaTime, Vector3 oldVelocity);   // APawn +0x1b0, ?physicsRotation@APawn [HP3 0x1047fba0]
        void ModifyVelocity(UEHp3PawnActor a, float deltaTime, Vector3 oldVelocity);     // ProcessEvent(ENGINE_ModifyVelocity, {DeltaTime, OldVelocity})
        // part 4: what physWalking calls that is not ported
        Vector3 CheckForLedges(UEHp3PawnActor a, Vector3 accelDir, Vector3 delta, Vector3 gravDir, ref int bCheckedFall, ref int bMustJump);   // ?CheckForLedges@APawn@@QAE?AVFVector@@V2@00AAH1@Z [HP3 0x1047b930]
        void StartSwimming(UEHp3PawnActor a, Vector3 oldLocation, Vector3 oldVelocity, float timeTick, float remainingTime, int iterations);   // ?startSwimming@APawn@@QAEXVFVector@@0MMH@Z [HP3 0x10489760]
        bool Mount(UEHp3PawnActor a, Vector3 up, UEOctreeCheckResult hit);              // ?Mount@APawn@@QAEHABVFVector@@AAUFCheckResult@@@Z [HP3 0x10481090]
        bool MountEvent(UEHp3PawnActor a, Vector3 delta, UEOctreeActor actor);         // ?eventMount@APawn@@QAEKVFVector@@PAVAActor@@@Z [HP3 0x10349310]: no IsProbing
        // part 5
        bool NotifyHitWall(UEHp3ControllerActor c, Vector3 hitNormal, UEOctreeActor wall);   // ?eventNotifyHitWall@AController@@QAEKVFVector@@PAVAActor@@@Z [HP3 0x10349490]
        bool NotifyLanded(UEHp3ControllerActor c, Vector3 hitNormal);                        // ?eventNotifyLanded@AController@@QAEKVFVector@@@Z [HP3 0x10349530]
        void AdjustFromWall(UEHp3ControllerActor c, Vector3 hitNormal, UEOctreeActor wall);  // AController vtable +0x1a8 (AController's is empty)
        int Rand();                                                                          // msvcr70 rand(), the game's stream (appFrand)
        // part 6
        void NotifyJumpApex(UEHp3ControllerActor c);                                     // FindFunctionChecked(ENGINE_NotifyJumpApex) + ProcessEvent: no IsProbing
        bool WantsLedgeCheck(UEHp3ControllerActor c);                                    // AController vtable +0x1b4, ?WantsLedgeCheck@AController@@UAEHXZ [HP3 0x103fcca0]
        int LatentAction(UEHp3ControllerActor c);                                        // UObject::GetStateFrame()->LatentAction (+0x28)
        // sound hearing (UEHp3Hearing.cs)
        bool ModelFastLineCheck(Vector3 end, Vector3 start);                             // ?FastLineCheck@UModel@@QAEEVFVector@@0@Z [HP3 0x1053f7a0] of ULevel +0x90
        byte PointRegionZoneNumber(Vector3 location);                                    // ?PointRegion@UModel@@... (LevelInfo, Location).ZoneNumber
        byte ZoneDist(int zone1, int zone2);                                             // ULevel +0x114, BYTE[64][64] built by LoadMap
        double AppPow(double x, double y);                                               // Core ?appPow@@YANNN@Z [HP3 0x10118bf0] -> msvcr70 _CIpow
        // ?eventClientHearSound@APlayerController [HP3 0x10349b90] / ?eventAIHearSound@AController [HP3 0x10349680]
        void HearEvent(UEHp3ControllerActor c, string name, UEOctreeActor actor, int id, object sound, Vector3 location, Vector3 parameters, bool attenuate, bool no3D);
    }

    public static partial class UEHp3Physics
    {
        static float F(double v) => (float)v;
        static Vector3 Sub(Vector3 a, Vector3 b) => new Vector3(F((double)a.x - b.x), F((double)a.y - b.y), F((double)a.z - b.z));
        static bool Same(UERotator a, UERotator b) => a.Pitch == b.Pitch && a.Yaw == b.Yaw && a.Roll == b.Roll;   // Core ??8FRotator [HP3 0x101051e0]
        static bool IsZero(Vector3 v) => v.x == 0f && v.y == 0f && v.z == 0f;                                       // Core ?IsZero@FVector [HP3 0x10104230]
        static UEOctreeCheckResult NewHit() => new UEOctreeCheckResult { Time = 1f, Item = -1 };
        static bool Move(IUEHp3PhysHost h, UEOctreeActor a, Vector3 delta, UEOctreeCheckResult hit) => h.MoveActor(a, delta, a.Rotation, hit, false, false, false, false);

        // Original: Engine.dll ?eventHitWall@AActor@@QAEXVFVector@@PAV1@@Z [HP3 0x103480c0]
        public static void EventHitWall(IUEHp3PhysHost h, UEOctreeActor a, Vector3 hitNormal, UEOctreeActor wall)
        {
            if (h.IsProbing(a, "HitWall")) h.Notify(a, "HitWall", hitNormal, wall);
        }

        // Original: Engine.dll ?fixedTurn@AActor@@QAEHHHH@Z [HP3 0x1047b500]
        public static int FixedTurn(UEOctreeActor a, int current, int desired, int deltaRate)
        {
            current &= 0xffff;
            if (deltaRate == 0) return current;
            desired &= 0xffff;
            if (a.bFixedRotationDir)
            {
                if (!a.bRotateToDesired) return (current + deltaRate) & 0xffff;
                if (deltaRate > 0)
                {
                    if (current > desired) desired += 0x10000;
                    return (current + Math.Min(deltaRate, desired - current)) & 0xffff;
                }
                return (current + Math.Max(deltaRate, desired - (current < desired ? current + 0x10000 : current))) & 0xffff;
            }
            if (!a.bRotateToDesired) return current;
            deltaRate = unchecked(deltaRate < 0 ? -deltaRate : deltaRate);
            if (current > desired)
                return current - desired < 0x8000 ? (current - Math.Min(current - desired, deltaRate)) & 0xffff
                    : (current + Math.Min(desired - current + 0x10000, deltaRate)) & 0xffff;
            return desired - current < 0x8000 ? (current + Math.Min(desired - current, deltaRate)) & 0xffff
                : (current - Math.Min(current - desired + 0x10000, deltaRate)) & 0xffff;
        }

        // Original: Engine.dll ?physicsRotation@AActor@@QAEXM@Z [HP3 0x1047b660]
        public static void PhysicsRotation(IUEHp3PhysHost h, UEOctreeActor a, float deltaTime)
        {
            if (!a.bRotateToDesired && !a.bFixedRotationDir) return;
            if (a.bRotateToDesired && Same(a.Rotation, a.DesiredRotation)) return;
            UERotator n = a.Rotation;
            // Core ??DFRotator@@QBE?AV0@M@Z [HP3 0x10105150]: each axis times the float, _ftol2
            int dp = UE2Math.Ftol((double)a.RotationRate.Pitch * deltaTime), dy = UE2Math.Ftol((double)a.RotationRate.Yaw * deltaTime), dr = UE2Math.Ftol((double)a.RotationRate.Roll * deltaTime);
            if (dy != 0 && (!a.bRotateToDesired || a.DesiredRotation.Yaw != n.Yaw)) n.Yaw = FixedTurn(a, n.Yaw, a.DesiredRotation.Yaw, dy);
            if (dp != 0 && (!a.bRotateToDesired || a.DesiredRotation.Pitch != n.Pitch)) n.Pitch = FixedTurn(a, n.Pitch, a.DesiredRotation.Pitch, dp);
            if (dr != 0 && (!a.bRotateToDesired || a.DesiredRotation.Roll != n.Roll)) n.Roll = FixedTurn(a, n.Roll, a.DesiredRotation.Roll, dr);
            if (!Same(n, a.Rotation)) h.MoveActor(a, default, n, NewHit(), false, false, false, false);
            // ?eventEndedRotation@AActor@@QAEXXZ [HP3 0x103206e0]
            if (a.bRotateToDesired && Same(a.Rotation, a.DesiredRotation) && h.IsProbing(a, "EndedRotation")) h.Event(a, "EndedRotation", null);
        }

        // Original: Engine.dll ?performPhysics@AActor@@UAEXM@Z [HP3 0x104866b0] (AActor vtable +0x120)
        // Physics 5 (rotating) of an actor not drawn for more than a second does nothing at all. A PendingTouch the
        // PostTouch event cleared is dereferenced by the original (a fault), as here.
        public static void PerformPhysics(IUEHp3PhysHost h, UEOctreeActor a, float deltaTime)
        {
            if (a.Physics == 5 && !a.bInterpolating && (double)((UEHp3LevelInfoActor)a.Level).TimeSeconds - a.LastRenderTime > 1.0) return;
            switch (a.Physics)
            {
                case 2: h.PhysFalling(a, deltaTime, 0); break;
                case 6: PhysProjectile(h, a, deltaTime, 0); break;
                case 10: PhysTrailer(h, a); break;
                case 12: h.PhysRootMotion(a, deltaTime); break;
                case 13: h.PhysKarma(a, deltaTime); break;
                case 14: h.PhysKarmaRagDoll(a, deltaTime); break;
                case 15: h.PhysPushPulled(a, deltaTime, 0); break;
            }
            if (((a.RotationRate.Pitch | a.RotationRate.Yaw | a.RotationRate.Roll) & 0xffff) != 0 && !a.bInterpolating) PhysicsRotation(h, a, deltaTime);   // Core ?IsZero@FRotator [HP3 0x101052c0]
            if (a.PendingTouch != null)
            {
                // ?eventPostTouch@AActor@@QAEXPAV1@@Z [HP3 0x10320af0]
                if (h.IsProbing(a.PendingTouch, "PostTouch")) h.Event(a.PendingTouch, "PostTouch", a);
                UEOctreeActor p = a.PendingTouch;
                a.PendingTouch = p.PendingTouch;
                p.PendingTouch = null;
            }
        }

        // Original: Engine.dll ?BoundProjectileVelocity@AActor@@UAEXXZ [HP3 0x1047b140] (AActor vtable +0x124)
        public static void BoundProjectileVelocity(UEOctreeActor a)
        {
            if (IsZero(a.Acceleration)) return;
            if (!(F(UE2Math.SizeSquared(a.Velocity)) > F(UE2Math.SizeSquared(a.Acceleration)))) return;
            Vector3 n = UE2Math.SafeNormal(a.Velocity);
            double s = UE2Math.Size(a.Acceleration);
            a.Velocity = new Vector3(F(s * n.x), F(s * n.y), F(s * n.z));
        }

        // Original: Engine.dll ?BoundProjectileVelocity@AProjectile@@UAEXXZ [HP3 0x1047b270] (AProjectile vtable +0x124)
        // Clamped to MaxSpeed: |Velocity|^2 stored to a float against MaxSpeed^2 on the x87 stack. No shipped script gives a
        // projectile an Acceleration (physProjectile calls this only then): no shipped trigger.
        public static void ProjectileBoundProjectileVelocity(UEHp3ProjectileActor a)
        {
            double m = a.MaxSpeed;
            if (!(F(UE2Math.SizeSquared(a.Velocity)) > m * m)) return;
            Vector3 n = UE2Math.SafeNormal(a.Velocity);
            a.Velocity = new Vector3(F(m * n.x), F(m * n.y), F(m * n.z));
        }

        // Original: Engine.dll ?TickAuthoritative@ALineOfSightTrigger@@UAEXM@Z [HP3 0x1043a870] (ALineOfSightTrigger vtable +0xe4),
        // after AActor::TickAuthoritative (UEHp3Tick.TickAuthoritativeV). Enabled, not triggered, with a SeenActor drawn since
        // the last tick (LastRenderTime >= OldTickTime): the first local player controller of Level.ControllerList whose
        // GetViewTarget is closer than MaxViewDist decides alone: its Rotation.Vector() against the unit direction from its
        // ViewTarget field to SeenActor (dot > RequiredViewDir) and a clear trace (flags 0x286, zero extent) from the
        // ViewTarget to SeenActor -> eventPlayerSeesMe(controller) (no IsProbing). OldTickTime = Level.TimeSeconds always.
        public static void LineOfSightTriggerTick(IUEHp3PhysHost h, UEHp3LineOfSightTriggerActor a)
        {
            UEOctreeActor seen = a.SeenActor;
            if (a.bEnabled && !a.bTriggered && seen != null && !(seen.LastRenderTime < a.OldTickTime))
            {
                for (UEHp3ControllerActor c = ((UEHp3LevelInfoActor)a.Level).ControllerList; c != null; c = c.nextController)
                {
                    if (!c.LocalPlayerController()) continue;   // vtable +0x1b0; true only for a player controller (the IsA cast)
                    var pc = (UEHp3PlayerControllerActor)c;
                    Vector3 vt = pc.GetViewTarget(h).Location;   // vtable +0x1a0
                    double md = a.MaxViewDist;
                    if (!(md * md > UE2Math.SizeSquared(Sub(vt, a.Location)))) continue;
                    UEOctreeActor eye = pc.ViewTarget;
                    Vector3 n = UE2Math.SafeNormal(Sub(seen.Location, eye.Location));
                    Vector3 v = UEHp3MoveActor.Div(UE2Math.Unit, pc.Rotation).X;   // Core ?Vector@FRotator [HP3 0x10107830]
                    if (((double)n.y * v.y + (double)n.z * v.z) + (double)n.x * v.x > a.RequiredViewDir)
                    {
                        var hit = NewHit();
                        UEHp3LineCheck.SingleLineCheck(h, hit, a, seen.Location, eye.Location, 0x286, default);
                        if (hit.Actor == null) h.Event(a, "PlayerSeesMe", pc);   // ?eventPlayerSeesMe@ALineOfSightTrigger [HP3 0x103250a0]
                    }
                    break;
                }
            }
            a.OldTickTime = ((UEHp3LevelInfoActor)a.Level).TimeSeconds;
        }

        // Original: Engine.dll ?SmoothHitWall@AActor@@UAEXVFVector@@PAV1@@Z [HP3 0x1047f5b0] (AActor vtable +0x13c)
        public static void SmoothHitWall(IUEHp3PhysHost h, UEOctreeActor a, Vector3 hitNormal, UEOctreeActor hitActor) => EventHitWall(h, a, hitNormal, hitActor);

        // Original: Engine.dll ?processHitWall@AActor@@UAEXVFVector@@PAV1@@Z [HP3 0x10482600] (AActor vtable +0x128)
        // Original: Engine.dll ?ShrinkCollision@AActor@@UAEHPAV1@@Z [HP3 0x1047b120] (returns 0) and
        // Original: Engine.dll ?ShrinkCollision@AProjectile@@UAEHPAVAActor@@@Z [HP3 0x10482ae0]: a projectile with
        // bSwitchToZeroCollision and a collision size becomes a point when the hit actor does not block zero-extent traces
        // (or is a static mesh with bExactProjectileCollision).
        public static bool ShrinkCollision(IUEHp3PhysHost h, UEOctreeActor a, UEOctreeActor hitActor)
        {
            if (!(a is UEHp3ProjectileActor p) || !p.bSwitchToZeroCollision || (a.CollisionHeight == 0f && a.CollisionRadius == 0f)) return false;
            if (hitActor.bBlockZeroExtentTraces && !hitActor.StaticMeshExactProjectileCollision) return false;
            h.SetCollisionSize(a, 0f, 0f);
            p.ZeroCollider = hitActor;
            return true;
        }

        public static void ProcessHitWall(IUEHp3PhysHost h, UEOctreeActor a, Vector3 hitNormal, UEOctreeActor hitActor)
        {
            if (!hitActor.IsPawnClass) EventHitWall(h, a, hitNormal, hitActor);
        }

        // Original: Engine.dll ?TwoWallAdjust@AActor@@QAEXAAVFVector@@000M@Z [HP3 0x1047c6a0]
        public static void TwoWallAdjust(Vector3 desiredDir, ref Vector3 delta, Vector3 hitNormal, Vector3 oldHitNormal, float hitTime)
        {
            Vector3 n = hitNormal, o = oldHitNormal;
            double Dot(Vector3 d) => ((double)desiredDir.z * d.z + (double)desiredDir.y * d.y) + (double)desiredDir.x * d.x;
            if (((double)n.y * o.y + (double)o.z * n.z) + (double)n.x * o.x <= 0.0)
            {
                // a corner of 90 degrees or less: along the cross product
                Vector3 dir = UE2Math.SafeNormal(new Vector3(F((double)n.y * o.z - (double)n.z * o.y), F((double)o.x * n.z - (double)n.x * o.z), F((double)n.x * o.y - (double)n.y * o.x)));
                double s = (((double)dir.x * delta.x + (double)dir.z * delta.z) + (double)dir.y * delta.y) * (1.0 - hitTime);
                delta = new Vector3(F(dir.x * s), F(dir.y * s), F(dir.z * s));
                if (Dot(delta) < 0.0) delta = new Vector3(F((double)delta.x * -1f), F((double)delta.y * -1f), F((double)delta.z * -1f));
            }
            else
            {
                double d = ((double)delta.x * n.x + (double)n.y * delta.y) + (double)delta.z * n.z;
                double ax = delta.x - d * n.x, ay = (double)delta.y - F(d * n.y);
                float az = F((double)delta.z - F(d * n.z)), f = F(1.0 - hitTime);
                delta = new Vector3(F(ax * f), F(ay * f), F((double)az * f));
                if (Dot(delta) <= 0.0) delta = default;
            }
        }

        // Original: Engine.dll ?moveSmooth@AActor@@QAEHVFVector@@@Z [HP3 0x1047f090]
        public static bool MoveSmooth(IUEHp3PhysHost h, UEOctreeActor a, Vector3 delta)
        {
            UEOctreeCheckResult hit = NewHit();
            bool moved = Move(h, a, delta, hit);
            if (!(hit.Time < 1f)) return moved;
            var gravDir = new Vector3(0f, 0f, a.PhysicsVolume.Gravity.z > 0f ? 1f : -1f);
            Vector3 downDir = UE2Math.SafeNormal(delta);
            double up = ((double)downDir.y + downDir.x) * 0.0 + (double)downDir.z * gravDir.z;
            if (Math.Abs(hit.Normal.z) < 0.2f && up < 0.5 && up > (double)-0.2f)
            {
                float f = F(1.0 - hit.Time);
                h.StepUp(a, gravDir, downDir, new Vector3(F((double)delta.x * f), F((double)delta.y * f), F((double)delta.z * f)), hit);
                return moved;
            }
            Vector3 n = hit.Normal;
            double d = ((double)n.y * delta.y + (double)n.x * delta.x) + (double)delta.z * n.z;
            double rz = delta.z - n.z * d, ry = (double)delta.y - F(n.y * d);
            float rx = F((double)delta.x - F(n.x * d)), t = F(1.0 - hit.Time);
            float z = F(rz * t);
            double yd = ry * t;
            var adjusted = new Vector3(F((double)rx * t), F(yd), z);
            if (!((delta.y * yd + (double)delta.z * z) + (double)adjusted.x * delta.x >= 0.0)) return moved;
            Vector3 oldHitNormal = n, desiredDir = UE2Math.SafeNormal(delta);
            Move(h, a, adjusted, hit);
            if (!(hit.Time < 1f)) return moved;
            h.SmoothHitWall(a, hit.Normal, hit.Actor);
            TwoWallAdjust(desiredDir, ref adjusted, hit.Normal, oldHitNormal, hit.Time);
            Move(h, a, adjusted, hit);
            return moved;
        }

        // Original: Engine.dll ?physProjectile@AActor@@QAEXMH@Z [HP3 0x104851d0]
        // Each step moves by Velocity * deltaTime, the whole tick, not by the time that is left.
        public static void PhysProjectile(IUEHp3PhysHost h, UEOctreeActor a, float deltaTime, int iterations)
        {
            UEHp3ZoneInfoActor zone = a.RegionZone;
            if ((zone.bSoftKillZ ? zone.KillZ - (double)2500f : zone.KillZ) > a.Location.z) { h.FellOutOfWorld(a, zone.KillZType); return; }
            float remainingTime = deltaTime;
            int numBounces = 0;
            if (a.RegionZoneNumber == 0 && !a.bIgnoreOutOfWorld) { h.DestroyActor(a); return; }
            a.bJustTeleported = false;
            UEOctreeCheckResult hit = NewHit();
            if (a.bCollideActors && a is UEHp3ProjectileActor p && p.ZeroCollider != null && !a.Touching.Contains(p.ZeroCollider))   // IsA(AProjectile)
            {
                p.ZeroCollider = null;
                h.SetCollisionSize(a, p.DefaultCollisionRadius, p.DefaultCollisionHeight);
            }
            while (remainingTime > 0f)
            {
                iterations++;
                if (!IsZero(a.Acceleration))
                {
                    a.Velocity = new Vector3(F((double)F((double)remainingTime * a.Acceleration.x) + a.Velocity.x), F((double)F((double)remainingTime * a.Acceleration.y) + a.Velocity.y),
                        F((double)remainingTime * a.Acceleration.z + a.Velocity.z));
                    h.BoundProjectileVelocity(a);
                }
                var delta = new Vector3(F((double)deltaTime * a.Velocity.x), F((double)deltaTime * a.Velocity.y), F((double)deltaTime * a.Velocity.z));
                float timeTick = remainingTime;
                hit.Time = 1f;
                remainingTime = 0f;
                Move(h, a, delta, hit);
                if (!(hit.Time < 1f) || a.bDeleteMe || a.bJustTeleported) continue;
                if (h.ShrinkCollision(a, hit.Actor)) { remainingTime = F((1.0 - hit.Time) * timeTick); continue; }
                EventHitWall(h, a, hit.Normal, hit.Actor);
                if (!a.bBounce) continue;
                if (numBounces < 2) remainingTime = F((1.0 - hit.Time) * timeTick);
                numBounces++;
                if (a.Physics == 2) h.PhysFalling(a, remainingTime, iterations);
            }
        }

        // Original: Engine.dll ?physTrailer@AActor@@QAEXM@Z [HP3 0x1047eba0]
        // bTrailerAllowRotation set leaves the rotation alone; the Owner is read again after the FarMoveActor.
        public static void PhysTrailer(IUEHp3PhysHost h, UEOctreeActor a)
        {
            UEOctreeActor o = a.Owner;
            if (o == null || a.Base != null) return;
            if (a.DrawType == 1)
            {
                Vector3 dest = o.Location;
                if (a.bTrailerPrePivot) dest = new Vector3(F((double)a.PrePivot.x + o.Location.x), F((double)a.PrePivot.y + o.Location.y), F((double)a.PrePivot.z + o.Location.z));
                else if (a.bTrailerSameRotation) dest = Sub(o.Location, UE2Math.Scale(a.Mass, UEHp3MoveActor.Div(UE2Math.Unit, o.Rotation).X));   // Core ?Vector@FRotator [HP3 0x10107830]
                h.FarMoveActor(a, dest, false, true, false);
                return;
            }
            h.FarMoveActor(a, o.Location, false, true, false);
            if (a.bTrailerAllowRotation) return;
            o = a.Owner;
            UERotator r = a.bTrailerSameRotation ? o.Rotation
                : UEHp3MoveActor.IsNearlyZero(o.Velocity) ? new UERotator(0x4000, 0, 0) : UE2Math.Rotation(UE2Math.Scale(-1f, o.Velocity));
            h.MoveActor(a, default, r, NewHit(), false, false, false, false);
        }

        // Original: Engine.dll ?GetNetBuoyancy@AActor@@QAEXAAM0@Z [HP3 0x1047c9a0]
        // In water: the part of the cylinder's axis under the volume's brush (a line check top to bottom).
        public static void GetNetBuoyancy(IUEHp3PhysHost h, UEOctreeActor a, out float netBuoyancy, out float netFluidFriction)
        {
            netBuoyancy = netFluidFriction = 0f;
            UEHp3PhysicsVolumeActor pv = a.PhysicsVolume;
            if (pv.bWaterVolume)
            {
                double ratio = 1.0;
                if (a.CollisionHeight != 0f && a.Buoyancy != 0f && pv.Brush != null)
                {
                    UEOctreeCheckResult hit = NewHit();
                    pv.Brush.LineCheck(hit, pv, new Vector3(a.Location.x, a.Location.y, F((double)a.Location.z - a.CollisionHeight)),
                        new Vector3(a.Location.x, a.Location.y, F((double)a.CollisionHeight + a.Location.z)), default, 0, 0);
                    if (hit.Time != 1f) ratio = 1.0 - hit.Time;
                }
                netBuoyancy = F(ratio * a.Buoyancy);
                netFluidFriction = F(ratio * pv.FluidFriction);
            }
            else if (pv.Gravity.z != h.DefaultPhysicsVolume(a.Level).Gravity.z)
            {
                netBuoyancy = F((double)a.Buoyancy * 0.5);
                netFluidFriction = F((double)a.PhysicsVolume.FluidFriction * 0.5);
            }
        }

        // Original: Engine.dll ?FindSlopeRotation@AActor@@UAE?AVFRotator@@VFVector@@V2@@Z [HP3 0x1047ad70] (AActor vtable +0x138)
        // FloorNormal.Z < 0.95 (the double at 0x10674d68; NaN fails) and not IsNearlyZero: YawDir = FRotator(0, Yaw, Roll).Vector(),
        // PitchDir = YawDir - FloorNormal * ((ny*Dy + Dz*nz) + nx*Dx) (the dot stays on the x87 stack, each product stored to a
        // float before the subtraction), RollDir = PitchDir ^ FloorNormal; the result is (PitchDir.Rotation().Pitch, Yaw,
        // RollDir.Rotation().Pitch). Otherwise FRotator(0, Yaw, 0).
        public static UERotator FindSlopeRotation(Vector3 n, UERotator newRotation)
        {
            if (!((double)n.z < 0.95) || UEHp3MoveActor.IsNearlyZero(n)) return new UERotator(0, newRotation.Yaw, 0);
            Vector3 d = UEHp3MoveActor.Div(UE2Math.Unit, new UERotator(0, newRotation.Yaw, newRotation.Roll)).X;   // Core ?Vector@FRotator [HP3 0x10107830]
            double dot = (double)n.y * d.y + (double)d.z * n.z + (double)n.x * d.x;
            float tz = F(n.z * dot), ty = F(n.y * dot), tx = F(n.x * dot);
            var p = new Vector3(F((double)d.x - tx), F((double)d.y - ty), F((double)d.z - tz));
            int pitch = UE2Math.Rotation(p).Pitch;                                                                 // Core ?Rotation@FVector [HP3 0x101330a0]
            var roll = new Vector3(F((double)p.y * n.z - (double)p.z * n.y), F((double)p.z * n.x - (double)p.x * n.z), F((double)n.y * p.x - (double)p.y * n.x));
            return new UERotator(pitch, newRotation.Yaw, UE2Math.Rotation(roll).Pitch);
        }

        // Original: Engine.dll ?processLanded@AActor@@UAEXVFVector@@PAV1@MH@Z [HP3 0x10482ba0] (AActor vtable +0x12c)
        public static void ProcessLanded(IUEHp3PhysHost h, UEOctreeActor a, Vector3 hitNormal, UEOctreeActor hitActor, float remainingTime, int iterations)
        {
            if (a.Location.z < a.RegionZone.KillZ) h.FellOutOfWorld(a, a.RegionZone.KillZType);
            if (a.bDeleteMe) return;
            UEHp3PhysicsVolumeActor pv = a.PhysicsVolume;
            if (pv.bBounceVelocity && (pv.ZoneVelocity.x != 0f || pv.ZoneVelocity.y != 0f || pv.ZoneVelocity.z != 0f))
            {
                pv = a.PhysicsVolume;
                a.Velocity = new Vector3(pv.ZoneVelocity.x, pv.ZoneVelocity.y, F((double)pv.ZoneVelocity.z + 80f));
                return;
            }
            if (h.IsProbing(a, "Landed")) h.Notify(a, "Landed", hitNormal, null);   // ?eventLanded@AActor@@QAEXVFVector@@@Z [HP3 0x10348030]
            if (a.Physics == 2)
            {
                h.SetPhysics(a, 0, hitActor, hitNormal);
                a.Velocity = default;
            }
            if (a.bOrientOnSlope && a.Physics == 0)
                h.MoveActor(a, default, h.FindSlopeRotation(a, hitNormal, a.Rotation), NewHit(), false, false, false, false);
        }

        // Original: Engine.dll ?processLanded@ADecoration@@UAEXVFVector@@PAVAActor@@MH@Z [HP3 0x10482ef0] (ADecoration vtable +0x12c)
        // Fewer than 5 landings in a row: nothing straight below the centre (a zero-extent trace, flags 0x2bf, from 0.8
        // CollisionHeight down to 8 below the cylinder) and four corner traces (half-radius boxes, flags 0x2df, 8 units down
        // at (+-R/2, +-R/2)) that find ground on more than one corner but on neither diagonal alone: the decoration tips off
        // the edge (numLandings + 1, Velocity = (x, y, 0.5) * 2 * Clamp(-Velocity.Z, 30, R + 30), the corner sums from the
        // traces' clear results). Otherwise numLandings = 0 and AActor::processLanded. KillZ and the bounce volume are tested
        // before (and AActor's tests them again).
        public static void DecorationProcessLanded(IUEHp3PhysHost h, UEHp3DecorationActor a, Vector3 hitNormal, UEOctreeActor hitActor, float remainingTime, int iterations)
        {
            if (a.Location.z < a.RegionZone.KillZ) h.FellOutOfWorld(a, a.RegionZone.KillZType);
            if (a.bDeleteMe) return;
            UEHp3PhysicsVolumeActor pv = a.PhysicsVolume;
            if (pv.bBounceVelocity && (pv.ZoneVelocity.x != 0f || pv.ZoneVelocity.y != 0f || pv.ZoneVelocity.z != 0f))
            {
                pv = a.PhysicsVolume;
                a.Velocity = new Vector3(pv.ZoneVelocity.x, pv.ZoneVelocity.y, F((double)pv.ZoneVelocity.z + 80f));
                return;
            }
            if (a.numLandings < 5)
            {
                Vector3 l = a.Location;
                double r = a.CollisionRadius, ht = a.CollisionHeight;
                UEOctreeCheckResult hit = NewHit();
                UEHp3LineCheck.SingleLineCheck(h, hit, a, new Vector3(l.x, l.y, F((double)l.z - ((r + ht) + 8f))), new Vector3(l.x, l.y, F((double)l.z - ht * 0.8)), 0x2bf, default);
                if (hit.Actor == null)
                {
                    Vector3 ce = a.GetCylinderExtent();
                    var extent = new Vector3(F(ce.x * 0.5), F(ce.y * 0.5), F((double)ce.z * 0.5 + (double)ce.z * 0.5));
                    float hp = F(r * 0.5), hm = F(r * -0.5);
                    int Corner(float ox, float oy)
                    {
                        Vector3 s = new Vector3(F((double)ox + l.x), F((double)oy + l.y), l.z), e = new Vector3(s.x, s.y, F((double)l.z - 8f));
                        return UEHp3LineCheck.SingleLineCheck(h, hit, a, e, s, 0x2df, extent) ? 1 : 0;
                    }
                    int t1 = Corner(hp, hp), t2 = Corner(hm, hp), t3 = Corner(hm, hm), t4 = Corner(hp, hm);
                    if (t1 + t2 + t3 + t4 > 1 && t1 + t3 != 0 && t2 + t4 != 0)
                    {
                        a.numLandings = a.numLandings + 1;
                        var dir = new Vector3(t4 - t3 - t2 + t1, t2 - t4 - t3 + t1, 0.5f);
                        // ?Clamp<float> FUN_10345050 [HP3 0x10345050]: below the minimum -> min, below the maximum -> value, else (NaN too) max
                        float vz = -a.Velocity.z, hi = F(r + 30f);
                        float c = vz < 30f ? 30f : vz < hi ? vz : hi;
                        float s2 = F((double)c + c);
                        a.Velocity = new Vector3(F((double)s2 * dir.x), F((double)s2 * dir.y), F((double)s2 * dir.z));   // FUN_1031a3f0 [HP3 0x1031a3f0]
                        return;
                    }
                }
            }
            a.numLandings = 0;
            ProcessLanded(h, a, hitNormal, hitActor, remainingTime, iterations);
        }

        // Original: Engine.dll ?stepUp@AActor@@UAEXVFVector@@00AAUFCheckResult@@@Z [HP3 0x10481f20] (AActor vtable +0x140)
        public static void StepUp(IUEHp3PhysHost h, UEOctreeActor a, Vector3 gravDir, Vector3 desiredDir, Vector3 delta, UEOctreeCheckResult hit)
        {
            var down = new Vector3(F((double)gravDir.x * 24f), F((double)gravDir.y * 24f), F((double)gravDir.z * 24f));
            if (Math.Abs(hit.Normal.z) < 0.08f)
            {
                Move(h, a, new Vector3(-down.x, -down.y, -down.z), hit);
                Move(h, a, delta, hit);
            }
            else
                Move(h, a, new Vector3(delta.x, delta.y, F((double)F(UE2Math.Size(delta)) * hit.Normal.z + delta.z)), hit);
            if (hit.Time < 1f)
            {
                if (Math.Abs(hit.Normal.z) < 0.08f && UE2Math.SizeSquared(delta) * hit.Time > (double)144f)
                {
                    Move(h, a, down, hit);
                    float f = F(1.0 - hit.Time);
                    h.StepUp(a, gravDir, desiredDir, new Vector3(F((double)f * delta.x), F((double)delta.y * f), F((double)delta.z * f)), hit);
                    return;
                }
                h.ProcessHitWall(a, hit.Normal, hit.Actor);
                if (a.Physics == 2) return;
                hit.Normal = UE2Math.SafeNormal(new Vector3(hit.Normal.x, hit.Normal.y, 0f));
                Vector3 oldHitNormal = hit.Normal, n = hit.Normal, orig = delta;
                double d = ((double)delta.y * n.y + (double)delta.z * n.z) + (double)delta.x * n.x;
                double rz = delta.z - d * n.z, ry = (double)delta.y - F(d * n.y);
                float rx = F((double)delta.x - F(d * n.x)), t = F(1.0 - hit.Time), z = F(rz * t);
                double yd = ry * t;
                delta = new Vector3(F((double)rx * t), F(yd), z);
                if ((orig.y * yd + (double)orig.z * z) + (double)delta.x * orig.x >= 0.0)
                {
                    Move(h, a, delta, hit);
                    if (hit.Time < 1f)
                    {
                        h.ProcessHitWall(a, hit.Normal, hit.Actor);
                        if (a.Physics == 2) return;
                        TwoWallAdjust(desiredDir, ref delta, hit.Normal, oldHitNormal, hit.Time);
                        Move(h, a, delta, hit);
                    }
                }
            }
            Move(h, a, down, hit);
        }

        // Original: Engine.dll ?physFalling@AActor@@UAEXMH@Z [HP3 0x104837c0] (AActor vtable +0x130)
        // At most 8 steps of at most 0.05 s. Acceleration is put back only when the loop ends by itself. (A pickup or a
        // decoration with Role 4 that leaves the world also writes a log line.)
        public static void PhysFalling(IUEHp3PhysHost h, UEOctreeActor a, float deltaTime, int iterations)
        {
            UEHp3ZoneInfoActor zone = a.RegionZone;
            if ((zone.bSoftKillZ ? zone.KillZ - (double)2500f : zone.KillZ) > a.Location.z) { h.FellOutOfWorld(a, zone.KillZType); return; }
            if (a.RegionZoneNumber == 0 && !a.bIgnoreOutOfWorld) { h.FellOutOfWorld(a, 0); return; }
            Vector3 oldAcceleration = a.Acceleration;
            UEOctreeCheckResult hit = NewHit();
            float remainingTime = deltaTime;
            int numBounces = 0;
            while (remainingTime > 0f && iterations < 8)
            {
                iterations++;
                float timeTick = remainingTime;
                if (remainingTime > 0.05f) { double half = remainingTime * 0.5; timeTick = 0.05f < half ? 0.05f : F(half); }
                remainingTime = F((double)remainingTime - timeTick);
                Vector3 oldLocation = a.Location, oldVelocity = a.Velocity;
                a.bJustTeleported = false;
                GetNetBuoyancy(h, a, out float netBuoyancy, out float netFluidFriction);
                UEHp3PhysicsVolumeActor pv = a.PhysicsVolume;
                double g = 1.0 - (double)netBuoyancy / a.Mass;
                double az = g * pv.Gravity.z + a.Acceleration.z, ay = (double)F(g * pv.Gravity.y) + a.Acceleration.y;
                float ax = F((double)F(g * pv.Gravity.x) + a.Acceleration.x);
                float dz = F((double)F(az * 0.5) * timeTick), dy = F(ay * 0.5 * timeTick), dx = F((double)ax * 0.5 * timeTick);
                double k = 1.0 - (double)netFluidFriction * timeTick;
                a.Velocity = new Vector3(F((double)F(oldVelocity.x * k) + dx), F((double)F(oldVelocity.y * k) + dy), F((double)F(oldVelocity.z * k) + dz));
                var adjusted = new Vector3(F((double)F((double)a.Velocity.x + pv.ZoneVelocity.x) * timeTick), F((double)F((double)pv.ZoneVelocity.y + a.Velocity.y) * timeTick),
                    F(((double)pv.ZoneVelocity.z + a.Velocity.z) * timeTick));
                Move(h, a, adjusted, hit);
                if (a.bDeleteMe) return;
                if (hit.Time < 1f && h.ShrinkCollision(a, hit.Actor))
                {
                    timeTick = F((1.0 - hit.Time) * timeTick);
                    pv = a.PhysicsVolume;
                    adjusted = new Vector3(F((double)F((double)a.Velocity.x + pv.ZoneVelocity.x) * timeTick), F((double)F((double)a.Velocity.y + pv.ZoneVelocity.y) * timeTick),
                        F(((double)a.Velocity.z + pv.ZoneVelocity.z) * timeTick));
                    Move(h, a, adjusted, hit);
                }
                if (hit.Time < 1f)
                {
                    if (a is UEHp3DecorationActor deco && hit.Actor.IsPawnClass) deco.numLandings = unchecked(deco.numLandings - 1) <= 0 ? 0 : unchecked(deco.numLandings - 1);
                    if (a.bBounce)
                    {
                        EventHitWall(h, a, hit.Normal, hit.Actor);
                        if (a.Physics == 0) return;
                        if (numBounces < 2) remainingTime = F((1.0 - hit.Time) * timeTick + remainingTime);
                        numBounces++;
                    }
                    else if (hit.Normal.z >= 0.7)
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
                    else
                    {
                        h.ProcessHitWall(a, hit.Normal, hit.Actor);
                        Vector3 oldHitNormal = hit.Normal, n = hit.Normal;
                        double d = ((double)adjusted.z * n.z + (double)n.y * adjusted.y) + (double)n.x * adjusted.x;
                        double rz = adjusted.z - n.z * d, ry = (double)adjusted.y - F(n.y * d);
                        float rx = F((double)adjusted.x - F(n.x * d)), t = F(1.0 - hit.Time);
                        var delta = new Vector3(F((double)rx * t), F(ry * t), F(rz * t));
                        if (((double)adjusted.z * delta.z + (double)adjusted.y * delta.y) + (double)delta.x * adjusted.x >= 0.0)
                        {
                            if (delta.z > 0f) delta = new Vector3(F(delta.x * 0.5), F(delta.y * 0.5), F(delta.z * 0.5));
                            Move(h, a, delta, hit);
                            if (hit.Time < 1f)
                            {
                                if (hit.Normal.z >= 0.7) { h.ProcessLanded(a, hit.Normal, hit.Actor, 0f, iterations); return; }
                                h.ProcessHitWall(a, hit.Normal, hit.Actor);
                                Vector3 desiredDir = UE2Math.SafeNormal(adjusted);
                                TwoWallAdjust(desiredDir, ref delta, hit.Normal, oldHitNormal, hit.Time);
                                bool bDitch = oldHitNormal.z > 0f && hit.Normal.z > 0f && delta.z == 0f
                                    && ((double)oldHitNormal.z * hit.Normal.z + (double)oldHitNormal.y * hit.Normal.y) + (double)oldHitNormal.x * hit.Normal.x < 0.0;
                                Move(h, a, delta, hit);
                                if (bDitch || hit.Normal.z >= 0.7) { h.ProcessLanded(a, hit.Normal, hit.Actor, 0f, iterations); return; }
                            }
                        }
                        float oldZ = oldVelocity.z;
                        oldVelocity = UE2Math.Div(Sub(a.Location, oldLocation), timeTick);
                        oldVelocity.z = oldZ;
                    }
                }
                if (a.bJustTeleported || a.bBounce) continue;
                Vector3 v = UE2Math.Div(Sub(a.Location, oldLocation), timeTick);
                a.Velocity = Sub(v, a.PhysicsVolume.ZoneVelocity);
                if (a.Velocity.z < oldVelocity.z || oldVelocity.z >= 0f)
                    a.Velocity = new Vector3(F((double)F(2.0 * a.Velocity.x) - oldVelocity.x), F((double)F(2.0 * a.Velocity.y) - oldVelocity.y), F(2.0 * a.Velocity.z - oldVelocity.z));
                double terminal = a.PhysicsVolume.TerminalVelocity;
                if (F(UE2Math.SizeSquared(a.Velocity)) > terminal * terminal)
                {
                    Vector3 dir = UE2Math.SafeNormal(a.Velocity);
                    terminal = a.PhysicsVolume.TerminalVelocity;
                    a.Velocity = new Vector3(F(terminal * dir.x), F(terminal * dir.y), F(terminal * dir.z));
                }
            }
            a.Acceleration = oldAcceleration;
        }

        // Original: Engine.dll ?IsHumanControlled@APawn@@QAEHXZ [HP3 0x104709b0]
        static bool IsHumanControlled(UEHp3PawnActor a) => a.Controller != null && a.Controller.IsAPlayerController();

        // Original: Engine.dll ?startNewPhysics@APawn@@QAEXMH@Z [HP3 0x10488370]. Nothing under 0.0003 s or after 7 iterations.
        // The jump table [HP3 0x10488418]: 5 to 8 and 10 do nothing; 12 to 15 as AActor::performPhysics.
        public static void StartNewPhysics(IUEHp3PhysHost h, UEHp3PawnActor a, float deltaTime, int iterations)
        {
            if (deltaTime < 0.0003f || iterations > 7) return;
            switch (a.Physics)
            {
                case 1: h.PhysWalking(a, deltaTime, iterations); break;
                case 2: h.PhysFalling(a, deltaTime, iterations); break;
                case 3: h.PhysSwimming(a, deltaTime, iterations); break;
                case 4: h.PhysFlying(a, deltaTime, iterations); break;
                case 9: h.PhysSpider(a, deltaTime, iterations); break;
                case 11: h.PhysLadder(a, deltaTime, iterations); break;
                case 12: h.PhysRootMotion(a, deltaTime); break;
                case 13: h.PhysKarma(a, deltaTime); break;
                case 14: h.PhysKarmaRagDoll(a, deltaTime); break;
                case 15: h.PhysPushPulled(a, deltaTime, 0); break;
            }
        }

        // Original: Engine.dll ?performPhysics@APawn@@UAEXM@Z [HP3 0x104892d0] (APawn vtable +0x120)
        // A soft kill zone lies 2500 lower for a pawn that is not walking. A pawn without a controller is not killed by
        // KillZType 2. Unlike AActor's, the PendingTouch the event cleared is checked. Not ported: the log line of the
        // fall out of the world.
        public static void PawnPerformPhysics(IUEHp3PhysHost h, UEHp3PawnActor a, float deltaTime)
        {
            UEHp3ZoneInfoActor zone = a.RegionZone;
            double killZ = zone.bSoftKillZ && a.Physics != 1 ? (double)zone.KillZ - 2500f : zone.KillZ;
            if (killZ > a.Location.z && (a.Controller != null || zone.KillZType != 2))
            {
                h.FellOutOfWorld(a, zone.KillZType);
                if (a.bDeleteMe) return;
            }
            if (a.bCollideWorld && a.RegionZoneNumber == 0 && !a.bIgnoreOutOfWorld) { h.FellOutOfWorld(a, 0); return; }
            Vector3 oldVelocity = a.Velocity;
            a.OldZ = a.Location.z;
            if (a.Physics != 1) { if ((a.PawnFlags & 0x80) != 0) h.UnCrouch(a, 0); }
            else if ((a.PawnFlags & 0x40) != 0 && (a.PawnFlags & 0x200) != 0)
            {
                if ((a.PawnFlags & 0x80) == 0) h.Crouch(a, 0);
                else if ((a.PawnFlags & 0x100) != 0)
                {
                    a.UncrouchTime = F((double)a.UncrouchTime - deltaTime);
                    if (a.UncrouchTime <= 0f) a.PawnFlags &= ~0x140u;
                }
            }
            StartNewPhysics(h, a, deltaTime, 0);
            a.PawnFlags = a.Physics == 2 || a.Physics == 1 ? a.PawnFlags | 0x1000000 : a.PawnFlags & ~0x1000000u;
            if ((a.PawnFlags & 0x80) != 0 && (a.Physics != 1 || (a.PawnFlags & 0x40) == 0)) h.UnCrouch(a, 0);
            if (a.Controller != null)
            {
                var c = (UEHp3ControllerActor)a.Controller;
                c.MoveTimer = F((double)c.MoveTimer - deltaTime);
                if (!a.bInterpolating && a.Physics != 13 && a.Physics != 14
                    && (a.bCrawler || !Same(a.Rotation, a.DesiredRotation) || a.RotationRate.Roll > 0 || IsHumanControlled(a)))
                    h.PawnPhysicsRotation(a, deltaTime, oldVelocity);
            }
            a.OldAcceleration = new Vector3(F((double)a.ConstantAcceleration.x + a.Acceleration.x), F((double)a.ConstantAcceleration.y + a.Acceleration.y),
                F((double)a.ConstantAcceleration.z + a.Acceleration.z));
            a.AvgPhysicsTime = F((double)a.AvgPhysicsTime * 0.8f + (double)deltaTime * 0.2f);
            if (a.PendingTouch != null)
            {
                if (h.IsProbing(a.PendingTouch, "PostTouch")) h.Event(a.PendingTouch, "PostTouch", a);
                UEOctreeActor p = a.PendingTouch;
                if (p != null) { a.PendingTouch = p.PendingTouch; p.PendingTouch = null; }
            }
        }

        // Original: Engine.dll ?calcVelocity@APawn@@QAEXVFVector@@MMMHHH@Z [HP3 0x10480710]
        // (AccelDir, DeltaTime, MaxSpeed, Friction, bFluid, bBrake, bBuoyant). Braking runs in steps of 0.03 s and stops the
        // pawn below a speed of 10; with bUseAccelRateForWalkingBrake it takes AccelRate off along the velocity instead.
        // Walking or crouched (0x408 bits 0x88) limits the acceleration and the speed by WalkingPct.
        public static void CalcVelocity(IUEHp3PhysHost h, UEHp3PawnActor a, Vector3 accelDir, float deltaTime, float maxSpeed, float friction, int bFluid, bool bBrake, bool bBuoyant)
        {
            static double Dot(Vector3 o, Vector3 v) => ((double)o.y * v.y + (double)o.z * v.z) + (double)o.x * v.x;
            bool slow = (a.PawnFlags & 0x88) != 0;
            Vector3 oldVelocity = a.Velocity;
            float speed = F(UE2Math.Size(a.Velocity));
            var acc = new Vector3(F((double)a.Acceleration.x + a.ConstantAcceleration.x), F((double)a.ConstantAcceleration.y + a.Acceleration.y),
                F((double)a.ConstantAcceleration.z + a.Acceleration.z));
            if (a.Physics == 1) acc.z = 0f;
            if (bBrake && IsZero(acc))
            {
                Vector3 o = a.Velocity;
                if ((a.PawnFlags & 0x10) != 0)
                {
                    if (speed > 0f)
                    {
                        Vector3 t = UE2Math.Div(a.Velocity, speed);
                        float rate = a.AccelRate;
                        float ax = F((double)rate * t.x);
                        double ay = (double)rate * t.y;
                        float az = F((double)rate * t.z * deltaTime);
                        a.Velocity = new Vector3(F(a.Velocity.x - (double)ax * deltaTime), F(a.Velocity.y - ay * deltaTime), F((double)a.Velocity.z - az));
                        if (Dot(o, a.Velocity) < 0.0) a.Velocity = default;
                    }
                }
                else
                {
                    Vector3 sum = default;
                    for (float remaining = deltaTime; ; remaining = F((double)remaining - 0.03f))
                    {
                        bool more = remaining > 0.03f;
                        float step = more ? 0.03f : remaining;
                        Vector3 v = a.Velocity;
                        float tz = F((double)F(2.0 * v.z * step) * friction), ty = F(2.0 * v.y * step * friction), tx = F((double)F(2.0 * v.x) * step * friction);
                        a.Velocity = new Vector3(F((double)v.x - tx), F((double)v.y - ty), F((double)v.z - tz));
                        if (Dot(o, a.Velocity) > 0.0)
                        {
                            Vector3 r = UE2Math.Div(new Vector3(F((double)a.Velocity.x * step), F((double)a.Velocity.y * step), F((double)a.Velocity.z * step)), deltaTime);
                            sum = new Vector3(F((double)sum.x + r.x), F((double)sum.y + r.y), F((double)sum.z + r.z));
                        }
                        if (!more) break;
                    }
                    a.Velocity = sum;
                    if (Dot(o, a.Velocity) < 0.0 || UE2Math.SizeSquared(a.Velocity) < 100.0) a.Velocity = default;
                }
            }
            else
            {
                float accSq = F(UE2Math.SizeSquared(acc)), ar = a.AccelRate, wp = a.WalkingPct;
                if (slow)
                {
                    if (accSq > (double)ar * ar * wp * wp)
                        acc = new Vector3(F((double)F((double)ar * accelDir.x) * wp), F((double)F((double)accelDir.y * ar) * wp), F((double)F((double)accelDir.z * ar) * wp));
                }
                else if (accSq > (double)ar * ar) acc = new Vector3(F((double)ar * accelDir.x), F((double)accelDir.y * ar), F((double)accelDir.z * ar));
                Vector3 v = a.Velocity;
                float sx = F((double)accelDir.x * speed);
                float tz1 = F((double)F((double)v.z - (double)accelDir.z * speed) * deltaTime);
                float ty1 = F(((double)v.y - (double)accelDir.y * speed) * deltaTime);
                double tx1 = ((double)v.x - sx) * deltaTime;
                a.Velocity = new Vector3(F((double)v.x - F(tx1 * friction)), F((double)v.y - F((double)ty1 * friction)), F((double)v.z - F((double)tz1 * friction)));
            }
            {
                double k = 1.0 - (double)bFluid * deltaTime * friction;
                Vector3 v = a.Velocity;
                a.Velocity = new Vector3(F((double)F(k * v.x) + F((double)acc.x * deltaTime)), F((double)F(k * v.y) + F((double)acc.y * deltaTime)), F((double)acc.z * deltaTime + F(k * v.z)));
            }
            if (!IsHumanControlled(a)) maxSpeed = F((double)maxSpeed * a.DesiredSpeed);
            if (bBuoyant)
            {
                Vector3 g = a.PhysicsVolume.Gravity, v = a.Velocity;
                float b = F(1.0 - (double)a.Buoyancy / a.Mass);
                a.Velocity = new Vector3(F((double)F((double)F((double)deltaTime * g.x) * b) + v.x), F((double)F((double)deltaTime * g.y * b) + v.y), F((double)F((double)deltaTime * g.z * b) + v.z));
            }
            if (h.IsProbing(a, "ModifyVelocity")) h.ModifyVelocity(a, deltaTime, oldVelocity);
            double limit = maxSpeed;
            if (slow)
            {
                float wp = a.WalkingPct;
                if (!(F(UE2Math.SizeSquared(a.Velocity)) > (double)wp * wp * maxSpeed * maxSpeed)) slow = false;
                else limit = (double)maxSpeed * wp;
            }
            if (slow || (double)maxSpeed * maxSpeed < F(UE2Math.SizeSquared(a.Velocity)))
            {
                Vector3 n = UE2Math.SafeNormal(a.Velocity);
                a.Velocity = new Vector3(F(limit * n.x), F(limit * n.y), F(limit * n.z));
            }
        }
    }
}
