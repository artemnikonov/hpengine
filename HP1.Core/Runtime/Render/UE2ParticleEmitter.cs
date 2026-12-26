// HP3 (UE2) particle emitters: UParticleEmitter and its simulation, ported from the HP3 Engine.dll disassembly
// (D-93; stage notes (stage_emitter.md)). HP1 and HP2 use KnowWonder's UE1 particle
// system (UEParticleSystem*), a different system: nothing here is shared with it.
//
// Arithmetic: see UE2EmitterMath.cs (PC53 x87 chains as double, `fstp dword` as a float cast). "F(...)" marks a store.
// Loud stops: a block the port does not carry throws UE2EmitterStop naming the property and the original address; the
// shipped data that enables it is listed in the stage notes.
using System;
using System.Collections.Generic;
using HP1.Core;

namespace HP1.UEScript.Render
{
    public sealed class UE2EmitterStop : NotSupportedException
    {
        public UE2EmitterStop(string what) : base("STOP (HP3 emitter): " + what) { }
    }

    // FParticle [HP3 Engine], 200 bytes; field offsets in the comments.
    public struct FParticle
    {
        public UEVector Location;              // 0x00
        public UEVector OldLocation;           // 0x0c
        public UEVector Velocity;              // 0x18
        public UEVector StartSize;             // 0x24
        public UEVector SpinsPerSecond;        // 0x30
        public UEVector StartSpin;             // 0x3c
        public UEVector RevolutionCenter;      // 0x48
        public UEVector RevolutionsPerSecond;  // 0x54
        public UEVector RevolutionsMultiplier; // 0x60
        public UEVector Size;                  // 0x6c
        public UEVector StartLocation;         // 0x78
        public UEVector ColorMultiplier;       // 0x84
        public UEVector VelocityMultiplier;    // 0x90
        public UEVector OldMeshLocation;       // 0x9c
        public uint Color;                     // 0xa8  B | G<<8 | R<<16 | A<<24
        public float Time;                     // 0xac
        public float MaxLifetime;              // 0xb0
        public float Mass;                     // 0xb4
        public int HitCount;                   // 0xb8
        public int Flags;                      // 0xbc  1 live, 2 below MinSquaredVelocity, 4 skip the next update
        public int Subdivision;                // 0xc0
        public int BoneIndex;                  // 0xc4
    }

    public struct ParticleColorScale { public float RelativeTime; public uint Color; }
    public struct ParticleVectorScale { public float RelativeTime; public UEVector Value; }   // revolution / velocity scale
    public struct ParticleSizeScale { public float RelativeTime, RelativeSize; }

    // The vertex stream of a UStaticMesh as SpawnParticle reads it (MeshSpawning) and its bounding box (UMeshEmitter).
    public interface IUE2EmitterMesh
    {
        int VertexCount { get; }                 // [mesh + 0x70]
        UEVector Position(int i);                // [mesh + 0x6c] + 24 i
        UEVector Normal(int i);                  // ... + 12
        uint Color(int i);                       // [mesh + 0x8c] + 4 i  (B | G<<8 | R<<16 | A<<24)
        FBox BoundingBox { get; }                // mesh + 0x2c
    }

    // What the simulation asks of the world outside the emitter objects.
    public interface IUE2EmitterWorld
    {
        MsvcRandom Rand { get; }      // appFrand / appRand (msvcr70 rand): the game's process-wide stream
        UE2SRand SRand { get; }       // appSRand (Core's GSRandSeed)
        bool HasAudio { get; }        // XLevel->Engine->Audio != NULL
        bool IsEditor { get; }        // GIsEditor
        // The first UEngine object's GRenDev vtable +0xa8 (UParticleEmitter::Initialize logs "Software Mode LowScale").
        bool SoftwareRendering { get; }
        // ULevel::SingleLineCheck (XLevel vtable +0xd4) (Hit, Source, End, Start, TraceFlags 0x84, Extent 0). True = no
        // hit (the original's return value); on a hit, Hit.Location and Hit.Normal.
        bool SingleLineCheck(UE2Emitter source, in UEVector end, in UEVector start, out UEVector hitLocation, out UEVector hitNormal);
        // AEmitter::delegateLineExpression [HP3 0x10349390]: the script delegate __LineExpression__Delegate(float).
        FCoords LineExpression(UE2Emitter emitter, float t);
        // XLevel->Actors [ULevel + 0x30], in order, null slots included (UBeamEmitter's end point actors).
        IReadOnlyList<UE2Actor> LevelActors { get; }
        // XLevel->DestroyActor(emitter) (XLevel vtable +0xa8).
        void DestroyActor(UE2Emitter emitter);
        // SkeletalMeshActor's joints as UParticleEmitter::UpdateParticles takes them [HP3 0x10466456..0x104664d9]: when
        // bDeleteMe (+0x70 & 0x1000) is clear, UObject::GetFlags() != 0 (asked twice), Mesh (+0xb8) IsA USkeletalMesh
        // [0x1030aa51] and Mesh->MeshGetInstance(actor) (vtable +0x94) is not null, the instance's
        // GetMeshJointsAndNormals(actor, joints, 0) fills `joints` and its count is returned; otherwise 0, `joints` untouched.
        int SkeletalJoints(object actor, List<UEVector> joints);
    }

    public class UE2ParticleEmitter
    {
        public UEObject Obj;                     // the script object this view is over (null: the view keeps its fields)
        static readonly int K_Acceleration = UEHp3View.Key("Acceleration");
        static readonly int K_UseCollision = UEHp3View.Key("UseCollision");
        static readonly int K_PawnCollision = UEHp3View.Key("PawnCollision");
        static readonly int K_ExtentMultiplier = UEHp3View.Key("ExtentMultiplier");
        static readonly int K_DampingFactorRange = UEHp3View.Key("DampingFactorRange");
        static readonly int K_UseCollisionPlanes = UEHp3View.Key("UseCollisionPlanes");
        static readonly int K_CollisionPlanes = UEHp3View.Key("CollisionPlanes");
        static readonly int K_UseMaxCollisions = UEHp3View.Key("UseMaxCollisions");
        static readonly int K_MaxCollisions = UEHp3View.Key("MaxCollisions");
        static readonly int K_SpawnFromOtherEmitter = UEHp3View.Key("SpawnFromOtherEmitter");
        static readonly int K_SpawnAmount = UEHp3View.Key("SpawnAmount");
        static readonly int K_SpawnedVelocityScaleRange = UEHp3View.Key("SpawnedVelocityScaleRange");
        static readonly int K_UseSpawnedVelocityScale = UEHp3View.Key("UseSpawnedVelocityScale");
        static readonly int K_OuterEmitter = UEHp3View.Key("OuterEmitter");
        static readonly int K_AttractingActorTag = UEHp3View.Key("AttractingActorTag");
        static readonly int K_AttractingActor = UEHp3View.Key("AttractingActor");
        static readonly int K_Opacity = UEHp3View.Key("Opacity");
        static readonly int K_bAddOwnerVelocity = UEHp3View.Key("bAddOwnerVelocity");
        static readonly int K_UseColorScale = UEHp3View.Key("UseColorScale");
        static readonly int K_ColorScale = UEHp3View.Key("ColorScale");
        static readonly int K_ColorScaleRepeats = UEHp3View.Key("ColorScaleRepeats");
        static readonly int K_ColorMultiplierRange = UEHp3View.Key("ColorMultiplierRange");
        static readonly int K_FadeOutFactor = UEHp3View.Key("FadeOutFactor");
        static readonly int K_FadeOutStartTime = UEHp3View.Key("FadeOutStartTime");
        static readonly int K_FadeOut = UEHp3View.Key("FadeOut");
        static readonly int K_FadeInFactor = UEHp3View.Key("FadeInFactor");
        static readonly int K_FadeInEndTime = UEHp3View.Key("FadeInEndTime");
        static readonly int K_FadeIn = UEHp3View.Key("FadeIn");
        static readonly int K_UseActorForces = UEHp3View.Key("UseActorForces");
        static readonly int K_CoordinateSystem = UEHp3View.Key("CoordinateSystem");
        static readonly int K_MaxParticles = UEHp3View.Key("MaxParticles");
        static readonly int K_ResetAfterChange = UEHp3View.Key("ResetAfterChange");
        static readonly int K_EffectAxis = UEHp3View.Key("EffectAxis");
        static readonly int K_LowScale = UEHp3View.Key("LowScale");
        static readonly int K_RespawnDeadParticles = UEHp3View.Key("RespawnDeadParticles");
        static readonly int K_AutoDestroy = UEHp3View.Key("AutoDestroy");
        static readonly int K_AutoReset = UEHp3View.Key("AutoReset");
        static readonly int K_Disabled = UEHp3View.Key("Disabled");
        static readonly int K_DisableFogging = UEHp3View.Key("DisableFogging");
        static readonly int K_AutoResetTimeRange = UEHp3View.Key("AutoResetTimeRange");
        static readonly int K_Name = UEHp3View.Key("Name");
        static readonly int K_StartLocationOffset = UEHp3View.Key("StartLocationOffset");
        static readonly int K_StartLocationRange = UEHp3View.Key("StartLocationRange");
        static readonly int K_AddLocationFromOtherEmitter = UEHp3View.Key("AddLocationFromOtherEmitter");
        static readonly int K_StartLocationShape = UEHp3View.Key("StartLocationShape");
        static readonly int K_SphereRadiusRange = UEHp3View.Key("SphereRadiusRange");
        static readonly int K_StartLocationPolarRange = UEHp3View.Key("StartLocationPolarRange");
        static readonly int K_StartMassRange = UEHp3View.Key("StartMassRange");
        static readonly int K_MeshSpawningStaticMesh = UEHp3View.Key("MeshSpawningStaticMesh");
        static readonly int K_MeshSpawning = UEHp3View.Key("MeshSpawning");
        static readonly int K_VelocityFromMesh = UEHp3View.Key("VelocityFromMesh");
        static readonly int K_VelocityScaleRange = UEHp3View.Key("VelocityScaleRange");
        static readonly int K_MeshScaleRange = UEHp3View.Key("MeshScaleRange");
        static readonly int K_UniformMeshScale = UEHp3View.Key("UniformMeshScale");
        static readonly int K_UniformVelocityScale = UEHp3View.Key("UniformVelocityScale");
        static readonly int K_UseColorFromMesh = UEHp3View.Key("UseColorFromMesh");
        static readonly int K_SpawnOnlyInDirectionOfNormal = UEHp3View.Key("SpawnOnlyInDirectionOfNormal");
        static readonly int K_MeshNormal = UEHp3View.Key("MeshNormal");
        static readonly int K_MeshNormalThresholdRange = UEHp3View.Key("MeshNormalThresholdRange");
        static readonly int K_AlphaRef = UEHp3View.Key("AlphaRef");
        static readonly int K_AlphaTest = UEHp3View.Key("AlphaTest");
        static readonly int K_AcceptsProjectors = UEHp3View.Key("AcceptsProjectors");
        static readonly int K_ZTest = UEHp3View.Key("ZTest");
        static readonly int K_ZWrite = UEHp3View.Key("ZWrite");
        static readonly int K_UseRevolution = UEHp3View.Key("UseRevolution");
        static readonly int K_RevolutionCenterOffsetRange = UEHp3View.Key("RevolutionCenterOffsetRange");
        static readonly int K_RevolutionsPerSecondRange = UEHp3View.Key("RevolutionsPerSecondRange");
        static readonly int K_UseRevolutionScale = UEHp3View.Key("UseRevolutionScale");
        static readonly int K_RevolutionScale = UEHp3View.Key("RevolutionScale");
        static readonly int K_RevolutionScaleRepeats = UEHp3View.Key("RevolutionScaleRepeats");
        static readonly int K_UseRotationFrom = UEHp3View.Key("UseRotationFrom");
        static readonly int K_SpinParticles = UEHp3View.Key("SpinParticles");
        static readonly int K_RotationOffset = UEHp3View.Key("RotationOffset");
        static readonly int K_SpinCCWorCW = UEHp3View.Key("SpinCCWorCW");
        static readonly int K_SpinsPerSecondRange = UEHp3View.Key("SpinsPerSecondRange");
        static readonly int K_StartSpinRange = UEHp3View.Key("StartSpinRange");
        static readonly int K_DampRotation = UEHp3View.Key("DampRotation");
        static readonly int K_RotationDampingFactorRange = UEHp3View.Key("RotationDampingFactorRange");
        static readonly int K_RotationNormal = UEHp3View.Key("RotationNormal");
        static readonly int K_UseSizeScale = UEHp3View.Key("UseSizeScale");
        static readonly int K_UseRegularSizeScale = UEHp3View.Key("UseRegularSizeScale");
        static readonly int K_SizeScale = UEHp3View.Key("SizeScale");
        static readonly int K_SizeScaleRepeats = UEHp3View.Key("SizeScaleRepeats");
        static readonly int K_StartSizeRange = UEHp3View.Key("StartSizeRange");
        static readonly int K_UniformSize = UEHp3View.Key("UniformSize");
        static readonly int K_UseSkeletalLocationAs = UEHp3View.Key("UseSkeletalLocationAs");
        static readonly int K_SkeletalMeshActor = UEHp3View.Key("SkeletalMeshActor");
        static readonly int K_SkeletalScale = UEHp3View.Key("SkeletalScale");
        static readonly int K_RelativeBoneIndexRange = UEHp3View.Key("RelativeBoneIndexRange");
        static readonly int K_Sounds = UEHp3View.Key("Sounds");
        static readonly int K_SpawningSound = UEHp3View.Key("SpawningSound");
        static readonly int K_SpawningSoundIndex = UEHp3View.Key("SpawningSoundIndex");
        static readonly int K_SpawningSoundProbability = UEHp3View.Key("SpawningSoundProbability");
        static readonly int K_CollisionSound = UEHp3View.Key("CollisionSound");
        static readonly int K_CollisionSoundIndex = UEHp3View.Key("CollisionSoundIndex");
        static readonly int K_CollisionSoundProbability = UEHp3View.Key("CollisionSoundProbability");
        static readonly int K_ParticlesPerSecond = UEHp3View.Key("ParticlesPerSecond");
        static readonly int K_InitialParticlesPerSecond = UEHp3View.Key("InitialParticlesPerSecond");
        static readonly int K_AutomaticInitialSpawning = UEHp3View.Key("AutomaticInitialSpawning");
        static readonly int K_DrawStyle = UEHp3View.Key("DrawStyle");
        static readonly int K_Texture = UEHp3View.Key("Texture");
        static readonly int K_TextureUSubdivisions = UEHp3View.Key("TextureUSubdivisions");
        static readonly int K_TextureVSubdivisions = UEHp3View.Key("TextureVSubdivisions");
        static readonly int K_BlendBetweenSubdivisions = UEHp3View.Key("BlendBetweenSubdivisions");
        static readonly int K_UseSubdivisionScale = UEHp3View.Key("UseSubdivisionScale");
        static readonly int K_SubdivisionScale = UEHp3View.Key("SubdivisionScale");
        static readonly int K_SubdivisionStart = UEHp3View.Key("SubdivisionStart");
        static readonly int K_SubdivisionEnd = UEHp3View.Key("SubdivisionEnd");
        static readonly int K_UseRandomSubdivision = UEHp3View.Key("UseRandomSubdivision");
        static readonly int K_SecondsBeforeInactive = UEHp3View.Key("SecondsBeforeInactive");
        static readonly int K_MinSquaredVelocity = UEHp3View.Key("MinSquaredVelocity");
        static readonly int K_InitialTimeRange = UEHp3View.Key("InitialTimeRange");
        static readonly int K_LifetimeRange = UEHp3View.Key("LifetimeRange");
        static readonly int K_InitialDelayRange = UEHp3View.Key("InitialDelayRange");
        static readonly int K_TriggerDisabled = UEHp3View.Key("TriggerDisabled");
        static readonly int K_ResetOnTrigger = UEHp3View.Key("ResetOnTrigger");
        static readonly int K_SpawnOnTriggerRange = UEHp3View.Key("SpawnOnTriggerRange");
        static readonly int K_SpawnOnTriggerPPS = UEHp3View.Key("SpawnOnTriggerPPS");
        static readonly int K_StartVelocityRange = UEHp3View.Key("StartVelocityRange");
        static readonly int K_StartVelocityRadialRange = UEHp3View.Key("StartVelocityRadialRange");
        static readonly int K_MaxAbsVelocity = UEHp3View.Key("MaxAbsVelocity");
        static readonly int K_VelocityLossRange = UEHp3View.Key("VelocityLossRange");
        static readonly int K_AddVelocityFromOtherEmitter = UEHp3View.Key("AddVelocityFromOtherEmitter");
        static readonly int K_AddVelocityMultiplierRange = UEHp3View.Key("AddVelocityMultiplierRange");
        static readonly int K_GetVelocityDirectionFrom = UEHp3View.Key("GetVelocityDirectionFrom");
        static readonly int K_UseVelocityScale = UEHp3View.Key("UseVelocityScale");
        static readonly int K_VelocityScale = UEHp3View.Key("VelocityScale");
        static readonly int K_VelocityScaleRepeats = UEHp3View.Key("VelocityScaleRepeats");
        static readonly int K_WarmupTicksPerSecond = UEHp3View.Key("WarmupTicksPerSecond");
        static readonly int K_RelativeWarmupTime = UEHp3View.Key("RelativeWarmupTime");
        static readonly int K_Owner = UEHp3View.Key("Owner");
        static readonly int K_Initialized = UEHp3View.Key("Initialized");
        static readonly int K_Inactive = UEHp3View.Key("Inactive");
        static readonly int K_InactiveTime = UEHp3View.Key("InactiveTime");
        static readonly int K_ParticleIndex = UEHp3View.Key("ParticleIndex");
        static readonly int K_ActiveParticles = UEHp3View.Key("ActiveParticles");
        static readonly int K_PPSFraction = UEHp3View.Key("PPSFraction");
        static readonly int K_RealExtentMultiplier = UEHp3View.Key("RealExtentMultiplier");
        static readonly int K_RealDisableFogging = UEHp3View.Key("RealDisableFogging");
        static readonly int K_AllParticlesDead = UEHp3View.Key("AllParticlesDead");
        static readonly int K_WarmedUp = UEHp3View.Key("WarmedUp");
        static readonly int K_OtherIndex = UEHp3View.Key("OtherIndex");
        static readonly int K_InitialDelay = UEHp3View.Key("InitialDelay");
        static readonly int K_GlobalOffset = UEHp3View.Key("GlobalOffset");
        static readonly int K_TimeTillReset = UEHp3View.Key("TimeTillReset");
        static readonly int K_MaxActiveParticles = UEHp3View.Key("MaxActiveParticles");
        static readonly int K_CurrentCollisionSoundIndex = UEHp3View.Key("CurrentCollisionSoundIndex");
        static readonly int K_CurrentSpawningSoundIndex = UEHp3View.Key("CurrentSpawningSoundIndex");
        static readonly int K_CurrentMeshSpawningIndex = UEHp3View.Key("CurrentMeshSpawningIndex");
        static readonly int K_MaxSizeScale = UEHp3View.Key("MaxSizeScale");
        static readonly int K_KillPending = UEHp3View.Key("KillPending");
        static readonly int K_DeferredParticles = UEHp3View.Key("DeferredParticles");
        static readonly int K_RealMeshNormal = UEHp3View.Key("RealMeshNormal");
        static readonly int K_CurrentSpawnOnTrigger = UEHp3View.Key("CurrentSpawnOnTrigger");
        // ---- properties (UParticleEmitter, HP3 Engine.u; offsets in the object) ----
        UEVector _Acceleration; public UEVector Acceleration { get => Obj is null ? _Acceleration : UEHp3View.V(Obj, K_Acceleration); set { if (Obj is null) _Acceleration = value; else UEHp3View.Set(Obj, K_Acceleration, value); } }                        // 0x2c
        bool _UseCollision; public bool UseCollision { get => Obj is null ? _UseCollision : UEHp3View.Z(Obj, K_UseCollision); set { if (Obj is null) _UseCollision = value; else UEHp3View.Set(Obj, K_UseCollision, value); } }             // 0x38
        bool _PawnCollision; public bool PawnCollision { get => Obj is null ? _PawnCollision : UEHp3View.Z(Obj, K_PawnCollision); set { if (Obj is null) _PawnCollision = value; else UEHp3View.Set(Obj, K_PawnCollision, value); } }
        UEVector _ExtentMultiplier; public UEVector ExtentMultiplier { get => Obj is null ? _ExtentMultiplier : UEHp3View.V(Obj, K_ExtentMultiplier); set { if (Obj is null) _ExtentMultiplier = value; else UEHp3View.Set(Obj, K_ExtentMultiplier, value); } }                    // 0x3c
        FRangeVector _DampingFactorRange; public FRangeVector DampingFactorRange { get => Obj is null ? _DampingFactorRange : UE2EmitterView.RangeVector(Obj, K_DampingFactorRange); set { if (Obj is null) _DampingFactorRange = value; else UE2EmitterView.NotWritten<FRangeVector>("DampingFactorRange"); } }              // 0x48
        bool _UseCollisionPlanes; public bool UseCollisionPlanes { get => Obj is null ? _UseCollisionPlanes : UEHp3View.Z(Obj, K_UseCollisionPlanes); set { if (Obj is null) _UseCollisionPlanes = value; else UEHp3View.Set(Obj, K_UseCollisionPlanes, value); } }                      // 0x60
        List<UEPlane> _CollisionPlanes = new(); public List<UEPlane> CollisionPlanes { get => Obj is null ? _CollisionPlanes : UE2EmitterLoader.TickList<UEPlane>(Obj, K_CollisionPlanes); set { if (Obj is null) _CollisionPlanes = value; else UE2EmitterView.NotWritten<List<UEPlane>>("CollisionPlanes"); } }         // 0x64
        bool _UseMaxCollisions; public bool UseMaxCollisions { get => Obj is null ? _UseMaxCollisions : UEHp3View.Z(Obj, K_UseMaxCollisions); set { if (Obj is null) _UseMaxCollisions = value; else UEHp3View.Set(Obj, K_UseMaxCollisions, value); } }                        // 0x70
        FRange _MaxCollisions; public FRange MaxCollisions { get => Obj is null ? _MaxCollisions : UE2EmitterView.Range(Obj, K_MaxCollisions); set { if (Obj is null) _MaxCollisions = value; else UE2EmitterView.NotWritten<FRange>("MaxCollisions"); } }                         // 0x74
        int _SpawnFromOtherEmitter; public int SpawnFromOtherEmitter { get => Obj is null ? _SpawnFromOtherEmitter : UEHp3View.I(Obj, K_SpawnFromOtherEmitter); set { if (Obj is null) _SpawnFromOtherEmitter = value; else UEHp3View.Set(Obj, K_SpawnFromOtherEmitter, value); } }                    // 0x7c
        int _SpawnAmount; public int SpawnAmount { get => Obj is null ? _SpawnAmount : UEHp3View.I(Obj, K_SpawnAmount); set { if (Obj is null) _SpawnAmount = value; else UEHp3View.Set(Obj, K_SpawnAmount, value); } }                              // 0x80
        FRangeVector _SpawnedVelocityScaleRange; public FRangeVector SpawnedVelocityScaleRange { get => Obj is null ? _SpawnedVelocityScaleRange : UE2EmitterView.RangeVector(Obj, K_SpawnedVelocityScaleRange); set { if (Obj is null) _SpawnedVelocityScaleRange = value; else UE2EmitterView.NotWritten<FRangeVector>("SpawnedVelocityScaleRange"); } }       // 0x84
        bool _UseSpawnedVelocityScale; public bool UseSpawnedVelocityScale { get => Obj is null ? _UseSpawnedVelocityScale : UEHp3View.Z(Obj, K_UseSpawnedVelocityScale); set { if (Obj is null) _UseSpawnedVelocityScale = value; else UEHp3View.Set(Obj, K_UseSpawnedVelocityScale, value); } }                 // 0x9c
        UE2Emitter _OuterEmitter; public UE2Emitter OuterEmitter { get => Obj is null ? _OuterEmitter : (UE2Emitter)UE2EmitterViews.Actor(Back(K_OuterEmitter)); set { if (Obj is null) _OuterEmitter = value; else SetBack(K_OuterEmitter, UE2EmitterView.Obj(value)); } }                      // 0xa0
        string _AttractingActorTag; public string AttractingActorTag { get => Obj is null ? _AttractingActorTag : UE2EmitterView.Name(Obj, K_AttractingActorTag); set { if (Obj is null) _AttractingActorTag = value; else UE2EmitterView.NotWritten<string>("AttractingActorTag"); } }                    // 0xa4
        UE2Actor _AttractingActor; public UE2Actor AttractingActor { get => Obj is null ? _AttractingActor : UE2EmitterViews.Actor(UEHp3View.Get(Obj, K_AttractingActor) as UEObject); set { if (Obj is null) _AttractingActor = value; else UEHp3View.Set(Obj, K_AttractingActor, UE2EmitterView.Obj(value)); } }                    // 0xa8 (set by script)
        float _Opacity; public float Opacity { get => Obj is null ? _Opacity : UEHp3View.F(Obj, K_Opacity); set { if (Obj is null) _Opacity = value; else UEHp3View.Set(Obj, K_Opacity, value); } }                                // 0xac
        bool _bAddOwnerVelocity; public bool bAddOwnerVelocity { get => Obj is null ? _bAddOwnerVelocity : UEHp3View.Z(Obj, K_bAddOwnerVelocity); set { if (Obj is null) _bAddOwnerVelocity = value; else UEHp3View.Set(Obj, K_bAddOwnerVelocity, value); } }        // 0xb0
        bool _UseColorScale; public bool UseColorScale { get => Obj is null ? _UseColorScale : UEHp3View.Z(Obj, K_UseColorScale); set { if (Obj is null) _UseColorScale = value; else UEHp3View.Set(Obj, K_UseColorScale, value); } }
        List<ParticleColorScale> _ColorScale = new(); public List<ParticleColorScale> ColorScale { get => Obj is null ? _ColorScale : UE2EmitterLoader.TickList<ParticleColorScale>(Obj, K_ColorScale); set { if (Obj is null) _ColorScale = value; else UE2EmitterView.NotWritten<List<ParticleColorScale>>("ColorScale"); } }  // 0xb4
        float _ColorScaleRepeats; public float ColorScaleRepeats { get => Obj is null ? _ColorScaleRepeats : UEHp3View.F(Obj, K_ColorScaleRepeats); set { if (Obj is null) _ColorScaleRepeats = value; else UEHp3View.Set(Obj, K_ColorScaleRepeats, value); } }                      // 0xc0
        FRangeVector _ColorMultiplierRange; public FRangeVector ColorMultiplierRange { get => Obj is null ? _ColorMultiplierRange : UE2EmitterView.RangeVector(Obj, K_ColorMultiplierRange); set { if (Obj is null) _ColorMultiplierRange = value; else UE2EmitterView.NotWritten<FRangeVector>("ColorMultiplierRange"); } }            // 0xc4
        UEPlane _FadeOutFactor; public UEPlane FadeOutFactor { get => Obj is null ? _FadeOutFactor : UE2EmitterLoader.TickPlane(Obj, K_FadeOutFactor); set { if (Obj is null) _FadeOutFactor = value; else UE2EmitterView.NotWritten<UEPlane>("FadeOutFactor"); } }                         // 0xdc
        float _FadeOutStartTime; public float FadeOutStartTime { get => Obj is null ? _FadeOutStartTime : UEHp3View.F(Obj, K_FadeOutStartTime); set { if (Obj is null) _FadeOutStartTime = value; else UEHp3View.Set(Obj, K_FadeOutStartTime, value); } }                       // 0xec
        bool _FadeOut; public bool FadeOut { get => Obj is null ? _FadeOut : UEHp3View.Z(Obj, K_FadeOut); set { if (Obj is null) _FadeOut = value; else UEHp3View.Set(Obj, K_FadeOut, value); } }                                 // 0xf0
        UEPlane _FadeInFactor; public UEPlane FadeInFactor { get => Obj is null ? _FadeInFactor : UE2EmitterLoader.TickPlane(Obj, K_FadeInFactor); set { if (Obj is null) _FadeInFactor = value; else UE2EmitterView.NotWritten<UEPlane>("FadeInFactor"); } }                          // 0xf4
        float _FadeInEndTime; public float FadeInEndTime { get => Obj is null ? _FadeInEndTime : UEHp3View.F(Obj, K_FadeInEndTime); set { if (Obj is null) _FadeInEndTime = value; else UEHp3View.Set(Obj, K_FadeInEndTime, value); } }                          // 0x104
        bool _FadeIn; public bool FadeIn { get => Obj is null ? _FadeIn : UEHp3View.Z(Obj, K_FadeIn); set { if (Obj is null) _FadeIn = value; else UEHp3View.Set(Obj, K_FadeIn, value); } }                  // 0x108
        bool _UseActorForces; public bool UseActorForces { get => Obj is null ? _UseActorForces : UEHp3View.Z(Obj, K_UseActorForces); set { if (Obj is null) _UseActorForces = value; else UEHp3View.Set(Obj, K_UseActorForces, value); } }
        byte _CoordinateSystem; public byte CoordinateSystem { get => Obj is null ? _CoordinateSystem : UEHp3View.B(Obj, K_CoordinateSystem); set { if (Obj is null) _CoordinateSystem = value; else UEHp3View.Set(Obj, K_CoordinateSystem, (int)value); } }                        // 0x10c
        int _MaxParticles; public int MaxParticles { get => Obj is null ? _MaxParticles : UEHp3View.I(Obj, K_MaxParticles); set { if (Obj is null) _MaxParticles = value; else UEHp3View.Set(Obj, K_MaxParticles, value); } }                             // 0x110
        bool _ResetAfterChange; public bool ResetAfterChange { get => Obj is null ? _ResetAfterChange : UEHp3View.Z(Obj, K_ResetAfterChange); set { if (Obj is null) _ResetAfterChange = value; else UEHp3View.Set(Obj, K_ResetAfterChange, value); } }                        // 0x114
        byte _EffectAxis; public byte EffectAxis { get => Obj is null ? _EffectAxis : UEHp3View.B(Obj, K_EffectAxis); set { if (Obj is null) _EffectAxis = value; else UEHp3View.Set(Obj, K_EffectAxis, (int)value); } }                              // 0x118
        float _LowScale; public float LowScale { get => Obj is null ? _LowScale : UEHp3View.F(Obj, K_LowScale); set { if (Obj is null) _LowScale = value; else UEHp3View.Set(Obj, K_LowScale, value); } }                               // 0x11c
        bool _RespawnDeadParticles; public bool RespawnDeadParticles { get => Obj is null ? _RespawnDeadParticles : UEHp3View.Z(Obj, K_RespawnDeadParticles); set { if (Obj is null) _RespawnDeadParticles = value; else UEHp3View.Set(Obj, K_RespawnDeadParticles, value); } }   // 0x120
        bool _AutoDestroy; public bool AutoDestroy { get => Obj is null ? _AutoDestroy : UEHp3View.Z(Obj, K_AutoDestroy); set { if (Obj is null) _AutoDestroy = value; else UEHp3View.Set(Obj, K_AutoDestroy, value); } }
        bool _AutoReset; public bool AutoReset { get => Obj is null ? _AutoReset : UEHp3View.Z(Obj, K_AutoReset); set { if (Obj is null) _AutoReset = value; else UEHp3View.Set(Obj, K_AutoReset, value); } }
        bool _Disabled; public bool Disabled { get => Obj is null ? _Disabled : UEHp3View.Z(Obj, K_Disabled); set { if (Obj is null) _Disabled = value; else UEHp3View.Set(Obj, K_Disabled, value); } }
        bool _DisableFogging; public bool DisableFogging { get => Obj is null ? _DisableFogging : UEHp3View.Z(Obj, K_DisableFogging); set { if (Obj is null) _DisableFogging = value; else UEHp3View.Set(Obj, K_DisableFogging, value); } }
        FRange _AutoResetTimeRange; public FRange AutoResetTimeRange { get => Obj is null ? _AutoResetTimeRange : UE2EmitterView.Range(Obj, K_AutoResetTimeRange); set { if (Obj is null) _AutoResetTimeRange = value; else UE2EmitterView.NotWritten<FRange>("AutoResetTimeRange"); } }                    // 0x124
        string _Name; public string Name { get => Obj is null ? _Name : UE2EmitterView.Name(Obj, K_Name); set { if (Obj is null) _Name = value; else UE2EmitterView.NotWritten<string>("Name"); } }                                  // 0x12c
        UEVector _StartLocationOffset; public UEVector StartLocationOffset { get => Obj is null ? _StartLocationOffset : UEHp3View.V(Obj, K_StartLocationOffset); set { if (Obj is null) _StartLocationOffset = value; else UEHp3View.Set(Obj, K_StartLocationOffset, value); } }                 // 0x138
        FRangeVector _StartLocationRange; public FRangeVector StartLocationRange { get => Obj is null ? _StartLocationRange : UE2EmitterView.RangeVector(Obj, K_StartLocationRange); set { if (Obj is null) _StartLocationRange = value; else UE2EmitterView.NotWritten<FRangeVector>("StartLocationRange"); } }              // 0x144
        int _AddLocationFromOtherEmitter; public int AddLocationFromOtherEmitter { get => Obj is null ? _AddLocationFromOtherEmitter : UEHp3View.I(Obj, K_AddLocationFromOtherEmitter); set { if (Obj is null) _AddLocationFromOtherEmitter = value; else UEHp3View.Set(Obj, K_AddLocationFromOtherEmitter, value); } }              // 0x15c
        byte _StartLocationShape; public byte StartLocationShape { get => Obj is null ? _StartLocationShape : UEHp3View.B(Obj, K_StartLocationShape); set { if (Obj is null) _StartLocationShape = value; else UEHp3View.Set(Obj, K_StartLocationShape, (int)value); } }                      // 0x160
        FRange _SphereRadiusRange; public FRange SphereRadiusRange { get => Obj is null ? _SphereRadiusRange : UE2EmitterView.Range(Obj, K_SphereRadiusRange); set { if (Obj is null) _SphereRadiusRange = value; else UE2EmitterView.NotWritten<FRange>("SphereRadiusRange"); } }                     // 0x164
        FRangeVector _StartLocationPolarRange; public FRangeVector StartLocationPolarRange { get => Obj is null ? _StartLocationPolarRange : UE2EmitterView.RangeVector(Obj, K_StartLocationPolarRange); set { if (Obj is null) _StartLocationPolarRange = value; else UE2EmitterView.NotWritten<FRangeVector>("StartLocationPolarRange"); } }         // 0x16c
        FRange _StartMassRange; public FRange StartMassRange { get => Obj is null ? _StartMassRange : UE2EmitterView.Range(Obj, K_StartMassRange); set { if (Obj is null) _StartMassRange = value; else UE2EmitterView.NotWritten<FRange>("StartMassRange"); } }                        // 0x184
        IUE2EmitterMesh _MeshSpawningStaticMesh; public IUE2EmitterMesh MeshSpawningStaticMesh { get => Obj is null ? _MeshSpawningStaticMesh : UE2EmitterView.Mesh(Obj, K_MeshSpawningStaticMesh); set { if (Obj is null) _MeshSpawningStaticMesh = value; else UE2EmitterView.NotWritten<IUE2EmitterMesh>("MeshSpawningStaticMesh"); } }                // 0x18c
        byte _MeshSpawning; public byte MeshSpawning { get => Obj is null ? _MeshSpawning : UEHp3View.B(Obj, K_MeshSpawning); set { if (Obj is null) _MeshSpawning = value; else UEHp3View.Set(Obj, K_MeshSpawning, (int)value); } }                            // 0x190
        bool _VelocityFromMesh; public bool VelocityFromMesh { get => Obj is null ? _VelocityFromMesh : UEHp3View.Z(Obj, K_VelocityFromMesh); set { if (Obj is null) _VelocityFromMesh = value; else UEHp3View.Set(Obj, K_VelocityFromMesh, value); } }                        // 0x194
        FRangeVector _VelocityScaleRange; public FRangeVector VelocityScaleRange { get => Obj is null ? _VelocityScaleRange : UE2EmitterView.RangeVector(Obj, K_VelocityScaleRange); set { if (Obj is null) _VelocityScaleRange = value; else UE2EmitterView.NotWritten<FRangeVector>("VelocityScaleRange"); } }              // 0x198
        FRangeVector _MeshScaleRange; public FRangeVector MeshScaleRange { get => Obj is null ? _MeshScaleRange : UE2EmitterView.RangeVector(Obj, K_MeshScaleRange); set { if (Obj is null) _MeshScaleRange = value; else UE2EmitterView.NotWritten<FRangeVector>("MeshScaleRange"); } }                  // 0x1b0
        bool _UniformMeshScale; public bool UniformMeshScale { get => Obj is null ? _UniformMeshScale : UEHp3View.Z(Obj, K_UniformMeshScale); set { if (Obj is null) _UniformMeshScale = value; else UEHp3View.Set(Obj, K_UniformMeshScale, value); } }   // 0x1c8
        bool _UniformVelocityScale; public bool UniformVelocityScale { get => Obj is null ? _UniformVelocityScale : UEHp3View.Z(Obj, K_UniformVelocityScale); set { if (Obj is null) _UniformVelocityScale = value; else UEHp3View.Set(Obj, K_UniformVelocityScale, value); } }
        bool _UseColorFromMesh; public bool UseColorFromMesh { get => Obj is null ? _UseColorFromMesh : UEHp3View.Z(Obj, K_UseColorFromMesh); set { if (Obj is null) _UseColorFromMesh = value; else UEHp3View.Set(Obj, K_UseColorFromMesh, value); } }
        bool _SpawnOnlyInDirectionOfNormal; public bool SpawnOnlyInDirectionOfNormal { get => Obj is null ? _SpawnOnlyInDirectionOfNormal : UEHp3View.Z(Obj, K_SpawnOnlyInDirectionOfNormal); set { if (Obj is null) _SpawnOnlyInDirectionOfNormal = value; else UEHp3View.Set(Obj, K_SpawnOnlyInDirectionOfNormal, value); } }
        UEVector _MeshNormal; public UEVector MeshNormal { get => Obj is null ? _MeshNormal : UEHp3View.V(Obj, K_MeshNormal); set { if (Obj is null) _MeshNormal = value; else UEHp3View.Set(Obj, K_MeshNormal, value); } }                          // 0x1cc
        FRange _MeshNormalThresholdRange; public FRange MeshNormalThresholdRange { get => Obj is null ? _MeshNormalThresholdRange : UE2EmitterView.Range(Obj, K_MeshNormalThresholdRange); set { if (Obj is null) _MeshNormalThresholdRange = value; else UE2EmitterView.NotWritten<FRange>("MeshNormalThresholdRange"); } }              // 0x1d8
        int _AlphaRef; public int AlphaRef { get => Obj is null ? _AlphaRef : UEHp3View.I(Obj, K_AlphaRef); set { if (Obj is null) _AlphaRef = value; else UEHp3View.Set(Obj, K_AlphaRef, value); } }                                 // 0x1e0
        bool _AlphaTest; public bool AlphaTest { get => Obj is null ? _AlphaTest : UEHp3View.Z(Obj, K_AlphaTest); set { if (Obj is null) _AlphaTest = value; else UEHp3View.Set(Obj, K_AlphaTest, value); } }   // 0x1e4
        bool _AcceptsProjectors; public bool AcceptsProjectors { get => Obj is null ? _AcceptsProjectors : UEHp3View.Z(Obj, K_AcceptsProjectors); set { if (Obj is null) _AcceptsProjectors = value; else UEHp3View.Set(Obj, K_AcceptsProjectors, value); } }
        bool _ZTest; public bool ZTest { get => Obj is null ? _ZTest : UEHp3View.Z(Obj, K_ZTest); set { if (Obj is null) _ZTest = value; else UEHp3View.Set(Obj, K_ZTest, value); } }
        bool _ZWrite; public bool ZWrite { get => Obj is null ? _ZWrite : UEHp3View.Z(Obj, K_ZWrite); set { if (Obj is null) _ZWrite = value; else UEHp3View.Set(Obj, K_ZWrite, value); } }
        bool _UseRevolution; public bool UseRevolution { get => Obj is null ? _UseRevolution : UEHp3View.Z(Obj, K_UseRevolution); set { if (Obj is null) _UseRevolution = value; else UEHp3View.Set(Obj, K_UseRevolution, value); } }
        FRangeVector _RevolutionCenterOffsetRange; public FRangeVector RevolutionCenterOffsetRange { get => Obj is null ? _RevolutionCenterOffsetRange : UE2EmitterView.RangeVector(Obj, K_RevolutionCenterOffsetRange); set { if (Obj is null) _RevolutionCenterOffsetRange = value; else UE2EmitterView.NotWritten<FRangeVector>("RevolutionCenterOffsetRange"); } }     // 0x1e8
        FRangeVector _RevolutionsPerSecondRange; public FRangeVector RevolutionsPerSecondRange { get => Obj is null ? _RevolutionsPerSecondRange : UE2EmitterView.RangeVector(Obj, K_RevolutionsPerSecondRange); set { if (Obj is null) _RevolutionsPerSecondRange = value; else UE2EmitterView.NotWritten<FRangeVector>("RevolutionsPerSecondRange"); } }       // 0x200
        bool _UseRevolutionScale; public bool UseRevolutionScale { get => Obj is null ? _UseRevolutionScale : UEHp3View.Z(Obj, K_UseRevolutionScale); set { if (Obj is null) _UseRevolutionScale = value; else UEHp3View.Set(Obj, K_UseRevolutionScale, value); } }                      // 0x218
        List<ParticleVectorScale> _RevolutionScale = new(); public List<ParticleVectorScale> RevolutionScale { get => Obj is null ? _RevolutionScale : UE2EmitterLoader.TickList<ParticleVectorScale>(Obj, K_RevolutionScale); set { if (Obj is null) _RevolutionScale = value; else UE2EmitterView.NotWritten<List<ParticleVectorScale>>("RevolutionScale"); } }   // 0x21c
        float _RevolutionScaleRepeats; public float RevolutionScaleRepeats { get => Obj is null ? _RevolutionScaleRepeats : UEHp3View.F(Obj, K_RevolutionScaleRepeats); set { if (Obj is null) _RevolutionScaleRepeats = value; else UEHp3View.Set(Obj, K_RevolutionScaleRepeats, value); } }                 // 0x228
        byte _UseRotationFrom; public byte UseRotationFrom { get => Obj is null ? _UseRotationFrom : UEHp3View.B(Obj, K_UseRotationFrom); set { if (Obj is null) _UseRotationFrom = value; else UEHp3View.Set(Obj, K_UseRotationFrom, (int)value); } }                         // 0x22c
        bool _SpinParticles; public bool SpinParticles { get => Obj is null ? _SpinParticles : UEHp3View.Z(Obj, K_SpinParticles); set { if (Obj is null) _SpinParticles = value; else UEHp3View.Set(Obj, K_SpinParticles, value); } }                           // 0x230
        UERotator _RotationOffset; public UERotator RotationOffset { get => Obj is null ? _RotationOffset : UEHp3View.R(Obj, K_RotationOffset); set { if (Obj is null) _RotationOffset = value; else UEHp3View.Set(Obj, K_RotationOffset, value); } }                     // 0x234
        UEVector _SpinCCWorCW; public UEVector SpinCCWorCW { get => Obj is null ? _SpinCCWorCW : UEHp3View.V(Obj, K_SpinCCWorCW); set { if (Obj is null) _SpinCCWorCW = value; else UEHp3View.Set(Obj, K_SpinCCWorCW, value); } }                         // 0x240
        FRangeVector _SpinsPerSecondRange; public FRangeVector SpinsPerSecondRange { get => Obj is null ? _SpinsPerSecondRange : UE2EmitterView.RangeVector(Obj, K_SpinsPerSecondRange); set { if (Obj is null) _SpinsPerSecondRange = value; else UE2EmitterView.NotWritten<FRangeVector>("SpinsPerSecondRange"); } }             // 0x24c
        FRangeVector _StartSpinRange; public FRangeVector StartSpinRange { get => Obj is null ? _StartSpinRange : UE2EmitterView.RangeVector(Obj, K_StartSpinRange); set { if (Obj is null) _StartSpinRange = value; else UE2EmitterView.NotWritten<FRangeVector>("StartSpinRange"); } }                  // 0x264
        bool _DampRotation; public bool DampRotation { get => Obj is null ? _DampRotation : UEHp3View.Z(Obj, K_DampRotation); set { if (Obj is null) _DampRotation = value; else UEHp3View.Set(Obj, K_DampRotation, value); } }                            // 0x27c
        FRangeVector _RotationDampingFactorRange; public FRangeVector RotationDampingFactorRange { get => Obj is null ? _RotationDampingFactorRange : UE2EmitterView.RangeVector(Obj, K_RotationDampingFactorRange); set { if (Obj is null) _RotationDampingFactorRange = value; else UE2EmitterView.NotWritten<FRangeVector>("RotationDampingFactorRange"); } }      // 0x280
        UEVector _RotationNormal; public UEVector RotationNormal { get => Obj is null ? _RotationNormal : UEHp3View.V(Obj, K_RotationNormal); set { if (Obj is null) _RotationNormal = value; else UEHp3View.Set(Obj, K_RotationNormal, value); } }                      // 0x298
        bool _UseSizeScale; public bool UseSizeScale { get => Obj is null ? _UseSizeScale : UEHp3View.Z(Obj, K_UseSizeScale); set { if (Obj is null) _UseSizeScale = value; else UEHp3View.Set(Obj, K_UseSizeScale, value); } }       // 0x2a4
        bool _UseRegularSizeScale; public bool UseRegularSizeScale { get => Obj is null ? _UseRegularSizeScale : UEHp3View.Z(Obj, K_UseRegularSizeScale); set { if (Obj is null) _UseRegularSizeScale = value; else UEHp3View.Set(Obj, K_UseRegularSizeScale, value); } }
        List<ParticleSizeScale> _SizeScale = new(); public List<ParticleSizeScale> SizeScale { get => Obj is null ? _SizeScale : UE2EmitterLoader.TickList<ParticleSizeScale>(Obj, K_SizeScale); set { if (Obj is null) _SizeScale = value; else UE2EmitterView.NotWritten<List<ParticleSizeScale>>("SizeScale"); } }    // 0x2a8
        float _SizeScaleRepeats; public float SizeScaleRepeats { get => Obj is null ? _SizeScaleRepeats : UEHp3View.F(Obj, K_SizeScaleRepeats); set { if (Obj is null) _SizeScaleRepeats = value; else UEHp3View.Set(Obj, K_SizeScaleRepeats, value); } }                       // 0x2b4
        FRangeVector _StartSizeRange; public FRangeVector StartSizeRange { get => Obj is null ? _StartSizeRange : UE2EmitterView.RangeVector(Obj, K_StartSizeRange); set { if (Obj is null) _StartSizeRange = value; else UE2EmitterView.NotWritten<FRangeVector>("StartSizeRange"); } }                  // 0x2b8
        bool _UniformSize; public bool UniformSize { get => Obj is null ? _UniformSize : UEHp3View.Z(Obj, K_UniformSize); set { if (Obj is null) _UniformSize = value; else UEHp3View.Set(Obj, K_UniformSize, value); } }                             // 0x2d0
        byte _UseSkeletalLocationAs; public byte UseSkeletalLocationAs { get => Obj is null ? _UseSkeletalLocationAs : UEHp3View.B(Obj, K_UseSkeletalLocationAs); set { if (Obj is null) _UseSkeletalLocationAs = value; else UEHp3View.Set(Obj, K_UseSkeletalLocationAs, (int)value); } }                   // 0x2d4
        object _SkeletalMeshActor; public object SkeletalMeshActor { get => Obj is null ? _SkeletalMeshActor : UEHp3View.Get(Obj, K_SkeletalMeshActor); set { if (Obj is null) _SkeletalMeshActor = value; else UEHp3View.Set(Obj, K_SkeletalMeshActor, value); } }                     // 0x2d8
        UEVector _SkeletalScale; public UEVector SkeletalScale { get => Obj is null ? _SkeletalScale : UEHp3View.V(Obj, K_SkeletalScale); set { if (Obj is null) _SkeletalScale = value; else UEHp3View.Set(Obj, K_SkeletalScale, value); } }                       // 0x2dc
        FRange _RelativeBoneIndexRange; public FRange RelativeBoneIndexRange { get => Obj is null ? _RelativeBoneIndexRange : UE2EmitterView.Range(Obj, K_RelativeBoneIndexRange); set { if (Obj is null) _RelativeBoneIndexRange = value; else UE2EmitterView.NotWritten<FRange>("RelativeBoneIndexRange"); } }                // 0x2e8
        int _SoundsCount; public int SoundsCount { get => Obj is null ? _SoundsCount : UE2EmitterView.Count(Obj, K_Sounds); set { if (Obj is null) _SoundsCount = value; else UE2EmitterView.NotWritten<int>("SoundsCount"); } }                              // 0x2f0 (TArray<ParticleSound>; only its Num is used here)
        byte _SpawningSound; public byte SpawningSound { get => Obj is null ? _SpawningSound : UEHp3View.B(Obj, K_SpawningSound); set { if (Obj is null) _SpawningSound = value; else UEHp3View.Set(Obj, K_SpawningSound, (int)value); } }                           // 0x2fc
        FRange _SpawningSoundIndex; public FRange SpawningSoundIndex { get => Obj is null ? _SpawningSoundIndex : UE2EmitterView.Range(Obj, K_SpawningSoundIndex); set { if (Obj is null) _SpawningSoundIndex = value; else UE2EmitterView.NotWritten<FRange>("SpawningSoundIndex"); } }                    // 0x300
        FRange _SpawningSoundProbability; public FRange SpawningSoundProbability { get => Obj is null ? _SpawningSoundProbability : UE2EmitterView.Range(Obj, K_SpawningSoundProbability); set { if (Obj is null) _SpawningSoundProbability = value; else UE2EmitterView.NotWritten<FRange>("SpawningSoundProbability"); } }              // 0x308
        byte _CollisionSound; public byte CollisionSound { get => Obj is null ? _CollisionSound : UEHp3View.B(Obj, K_CollisionSound); set { if (Obj is null) _CollisionSound = value; else UEHp3View.Set(Obj, K_CollisionSound, (int)value); } }                          // 0x310
        FRange _CollisionSoundIndex; public FRange CollisionSoundIndex { get => Obj is null ? _CollisionSoundIndex : UE2EmitterView.Range(Obj, K_CollisionSoundIndex); set { if (Obj is null) _CollisionSoundIndex = value; else UE2EmitterView.NotWritten<FRange>("CollisionSoundIndex"); } }                   // 0x314
        FRange _CollisionSoundProbability; public FRange CollisionSoundProbability { get => Obj is null ? _CollisionSoundProbability : UE2EmitterView.Range(Obj, K_CollisionSoundProbability); set { if (Obj is null) _CollisionSoundProbability = value; else UE2EmitterView.NotWritten<FRange>("CollisionSoundProbability"); } }             // 0x31c
        float _ParticlesPerSecond; public float ParticlesPerSecond { get => Obj is null ? _ParticlesPerSecond : UEHp3View.F(Obj, K_ParticlesPerSecond); set { if (Obj is null) _ParticlesPerSecond = value; else UEHp3View.Set(Obj, K_ParticlesPerSecond, value); } }                     // 0x324
        float _InitialParticlesPerSecond; public float InitialParticlesPerSecond { get => Obj is null ? _InitialParticlesPerSecond : UEHp3View.F(Obj, K_InitialParticlesPerSecond); set { if (Obj is null) _InitialParticlesPerSecond = value; else UEHp3View.Set(Obj, K_InitialParticlesPerSecond, value); } }              // 0x328
        bool _AutomaticInitialSpawning; public bool AutomaticInitialSpawning { get => Obj is null ? _AutomaticInitialSpawning : UEHp3View.Z(Obj, K_AutomaticInitialSpawning); set { if (Obj is null) _AutomaticInitialSpawning = value; else UEHp3View.Set(Obj, K_AutomaticInitialSpawning, value); } }                // 0x32c
        byte _DrawStyle; public byte DrawStyle { get => Obj is null ? _DrawStyle : UEHp3View.B(Obj, K_DrawStyle); set { if (Obj is null) _DrawStyle = value; else UEHp3View.Set(Obj, K_DrawStyle, (int)value); } }                               // 0x330
        object _Texture; public object Texture { get => Obj is null ? _Texture : UEHp3View.Get(Obj, K_Texture); set { if (Obj is null) _Texture = value; else UEHp3View.Set(Obj, K_Texture, value); } }                               // 0x334
        int _TextureUSubdivisions; public int TextureUSubdivisions { get => Obj is null ? _TextureUSubdivisions : UEHp3View.I(Obj, K_TextureUSubdivisions); set { if (Obj is null) _TextureUSubdivisions = value; else UEHp3View.Set(Obj, K_TextureUSubdivisions, value); } }   // 0x338, 0x33c
        int _TextureVSubdivisions; public int TextureVSubdivisions { get => Obj is null ? _TextureVSubdivisions : UEHp3View.I(Obj, K_TextureVSubdivisions); set { if (Obj is null) _TextureVSubdivisions = value; else UEHp3View.Set(Obj, K_TextureVSubdivisions, value); } }
        bool _BlendBetweenSubdivisions; public bool BlendBetweenSubdivisions { get => Obj is null ? _BlendBetweenSubdivisions : UEHp3View.Z(Obj, K_BlendBetweenSubdivisions); set { if (Obj is null) _BlendBetweenSubdivisions = value; else UEHp3View.Set(Obj, K_BlendBetweenSubdivisions, value); } }   // 0x340
        bool _UseSubdivisionScale; public bool UseSubdivisionScale { get => Obj is null ? _UseSubdivisionScale : UEHp3View.Z(Obj, K_UseSubdivisionScale); set { if (Obj is null) _UseSubdivisionScale = value; else UEHp3View.Set(Obj, K_UseSubdivisionScale, value); } }
        List<float> _SubdivisionScale = new(); public List<float> SubdivisionScale { get => Obj is null ? _SubdivisionScale : UE2EmitterLoader.TickList<float>(Obj, K_SubdivisionScale); set { if (Obj is null) _SubdivisionScale = value; else UE2EmitterView.NotWritten<List<float>>("SubdivisionScale"); } }         // 0x344
        int _SubdivisionStart; public int SubdivisionStart { get => Obj is null ? _SubdivisionStart : UEHp3View.I(Obj, K_SubdivisionStart); set { if (Obj is null) _SubdivisionStart = value; else UEHp3View.Set(Obj, K_SubdivisionStart, value); } }         // 0x350, 0x354
        int _SubdivisionEnd; public int SubdivisionEnd { get => Obj is null ? _SubdivisionEnd : UEHp3View.I(Obj, K_SubdivisionEnd); set { if (Obj is null) _SubdivisionEnd = value; else UEHp3View.Set(Obj, K_SubdivisionEnd, value); } }
        bool _UseRandomSubdivision; public bool UseRandomSubdivision { get => Obj is null ? _UseRandomSubdivision : UEHp3View.Z(Obj, K_UseRandomSubdivision); set { if (Obj is null) _UseRandomSubdivision = value; else UEHp3View.Set(Obj, K_UseRandomSubdivision, value); } }                    // 0x358
        float _SecondsBeforeInactive; public float SecondsBeforeInactive { get => Obj is null ? _SecondsBeforeInactive : UEHp3View.F(Obj, K_SecondsBeforeInactive); set { if (Obj is null) _SecondsBeforeInactive = value; else UEHp3View.Set(Obj, K_SecondsBeforeInactive, value); } }                  // 0x35c
        float _MinSquaredVelocity; public float MinSquaredVelocity { get => Obj is null ? _MinSquaredVelocity : UEHp3View.F(Obj, K_MinSquaredVelocity); set { if (Obj is null) _MinSquaredVelocity = value; else UEHp3View.Set(Obj, K_MinSquaredVelocity, value); } }                     // 0x360
        FRange _InitialTimeRange; public FRange InitialTimeRange { get => Obj is null ? _InitialTimeRange : UE2EmitterView.Range(Obj, K_InitialTimeRange); set { if (Obj is null) _InitialTimeRange = value; else UE2EmitterView.NotWritten<FRange>("InitialTimeRange"); } }                      // 0x364
        FRange _LifetimeRange; public FRange LifetimeRange { get => Obj is null ? _LifetimeRange : UE2EmitterView.Range(Obj, K_LifetimeRange); set { if (Obj is null) _LifetimeRange = value; else UE2EmitterView.NotWritten<FRange>("LifetimeRange"); } }                         // 0x36c
        FRange _InitialDelayRange; public FRange InitialDelayRange { get => Obj is null ? _InitialDelayRange : UE2EmitterView.Range(Obj, K_InitialDelayRange); set { if (Obj is null) _InitialDelayRange = value; else UE2EmitterView.NotWritten<FRange>("InitialDelayRange"); } }                     // 0x374
        bool _TriggerDisabled; public bool TriggerDisabled { get => Obj is null ? _TriggerDisabled : UEHp3View.Z(Obj, K_TriggerDisabled); set { if (Obj is null) _TriggerDisabled = value; else UEHp3View.Set(Obj, K_TriggerDisabled, value); } }         // 0x37c
        bool _ResetOnTrigger; public bool ResetOnTrigger { get => Obj is null ? _ResetOnTrigger : UEHp3View.Z(Obj, K_ResetOnTrigger); set { if (Obj is null) _ResetOnTrigger = value; else UEHp3View.Set(Obj, K_ResetOnTrigger, value); } }
        FRange _SpawnOnTriggerRange; public FRange SpawnOnTriggerRange { get => Obj is null ? _SpawnOnTriggerRange : UE2EmitterView.Range(Obj, K_SpawnOnTriggerRange); set { if (Obj is null) _SpawnOnTriggerRange = value; else UE2EmitterView.NotWritten<FRange>("SpawnOnTriggerRange"); } }                   // 0x380
        float _SpawnOnTriggerPPS; public float SpawnOnTriggerPPS { get => Obj is null ? _SpawnOnTriggerPPS : UEHp3View.F(Obj, K_SpawnOnTriggerPPS); set { if (Obj is null) _SpawnOnTriggerPPS = value; else UEHp3View.Set(Obj, K_SpawnOnTriggerPPS, value); } }                      // 0x388
        FRangeVector _StartVelocityRange; public FRangeVector StartVelocityRange { get => Obj is null ? _StartVelocityRange : UE2EmitterView.RangeVector(Obj, K_StartVelocityRange); set { if (Obj is null) _StartVelocityRange = value; else UE2EmitterView.NotWritten<FRangeVector>("StartVelocityRange"); } }              // 0x38c
        FRange _StartVelocityRadialRange; public FRange StartVelocityRadialRange { get => Obj is null ? _StartVelocityRadialRange : UE2EmitterView.Range(Obj, K_StartVelocityRadialRange); set { if (Obj is null) _StartVelocityRadialRange = value; else UE2EmitterView.NotWritten<FRange>("StartVelocityRadialRange"); } }              // 0x3a4
        UEVector _MaxAbsVelocity; public UEVector MaxAbsVelocity { get => Obj is null ? _MaxAbsVelocity : UEHp3View.V(Obj, K_MaxAbsVelocity); set { if (Obj is null) _MaxAbsVelocity = value; else UEHp3View.Set(Obj, K_MaxAbsVelocity, value); } }                      // 0x3ac
        FRangeVector _VelocityLossRange; public FRangeVector VelocityLossRange { get => Obj is null ? _VelocityLossRange : UE2EmitterView.RangeVector(Obj, K_VelocityLossRange); set { if (Obj is null) _VelocityLossRange = value; else UE2EmitterView.NotWritten<FRangeVector>("VelocityLossRange"); } }               // 0x3b8
        int _AddVelocityFromOtherEmitter; public int AddVelocityFromOtherEmitter { get => Obj is null ? _AddVelocityFromOtherEmitter : UEHp3View.I(Obj, K_AddVelocityFromOtherEmitter); set { if (Obj is null) _AddVelocityFromOtherEmitter = value; else UEHp3View.Set(Obj, K_AddVelocityFromOtherEmitter, value); } }              // 0x3d0
        FRangeVector _AddVelocityMultiplierRange; public FRangeVector AddVelocityMultiplierRange { get => Obj is null ? _AddVelocityMultiplierRange : UE2EmitterView.RangeVector(Obj, K_AddVelocityMultiplierRange); set { if (Obj is null) _AddVelocityMultiplierRange = value; else UE2EmitterView.NotWritten<FRangeVector>("AddVelocityMultiplierRange"); } }      // 0x3d4
        byte _GetVelocityDirectionFrom; public byte GetVelocityDirectionFrom { get => Obj is null ? _GetVelocityDirectionFrom : UEHp3View.B(Obj, K_GetVelocityDirectionFrom); set { if (Obj is null) _GetVelocityDirectionFrom = value; else UEHp3View.Set(Obj, K_GetVelocityDirectionFrom, (int)value); } }                // 0x3ec
        bool _UseVelocityScale; public bool UseVelocityScale { get => Obj is null ? _UseVelocityScale : UEHp3View.Z(Obj, K_UseVelocityScale); set { if (Obj is null) _UseVelocityScale = value; else UEHp3View.Set(Obj, K_UseVelocityScale, value); } }                        // 0x3f0
        List<ParticleVectorScale> _VelocityScale = new(); public List<ParticleVectorScale> VelocityScale { get => Obj is null ? _VelocityScale : UE2EmitterLoader.TickList<ParticleVectorScale>(Obj, K_VelocityScale); set { if (Obj is null) _VelocityScale = value; else UE2EmitterView.NotWritten<List<ParticleVectorScale>>("VelocityScale"); } }   // 0x3f4
        float _VelocityScaleRepeats; public float VelocityScaleRepeats { get => Obj is null ? _VelocityScaleRepeats : UEHp3View.F(Obj, K_VelocityScaleRepeats); set { if (Obj is null) _VelocityScaleRepeats = value; else UEHp3View.Set(Obj, K_VelocityScaleRepeats, value); } }                   // 0x400
        float _WarmupTicksPerSecond; public float WarmupTicksPerSecond { get => Obj is null ? _WarmupTicksPerSecond : UEHp3View.F(Obj, K_WarmupTicksPerSecond); set { if (Obj is null) _WarmupTicksPerSecond = value; else UEHp3View.Set(Obj, K_WarmupTicksPerSecond, value); } }                   // 0x404
        float _RelativeWarmupTime; public float RelativeWarmupTime { get => Obj is null ? _RelativeWarmupTime : UEHp3View.F(Obj, K_RelativeWarmupTime); set { if (Obj is null) _RelativeWarmupTime = value; else UEHp3View.Set(Obj, K_RelativeWarmupTime, value); } }                     // 0x408
        // ---- transient state ----
        UE2Emitter _Owner; public UE2Emitter Owner { get => Obj is null ? _Owner : (UE2Emitter)UE2EmitterViews.Actor(Back(K_Owner)); set { if (Obj is null) _Owner = value; else SetBack(K_Owner, UE2EmitterView.Obj(value)); } }                             // 0x40c
        bool _Initialized; public bool Initialized { get => Obj is null ? _Initialized : UEHp3View.Z(Obj, K_Initialized); set { if (Obj is null) _Initialized = value; else UEHp3View.Set(Obj, K_Initialized, value); } }                   // 0x410
        bool _Inactive; public bool Inactive { get => Obj is null ? _Inactive : UEHp3View.Z(Obj, K_Inactive); set { if (Obj is null) _Inactive = value; else UEHp3View.Set(Obj, K_Inactive, value); } }
        float _InactiveTime; public float InactiveTime { get => Obj is null ? _InactiveTime : UEHp3View.F(Obj, K_InactiveTime); set { if (Obj is null) _InactiveTime = value; else UEHp3View.Set(Obj, K_InactiveTime, value); } }                           // 0x414
        public FParticle[] Particles = Array.Empty<FParticle>();   // 0x418
        int _ParticleIndex; public int ParticleIndex { get => Obj is null ? _ParticleIndex : UEHp3View.I(Obj, K_ParticleIndex); set { if (Obj is null) _ParticleIndex = value; else UEHp3View.Set(Obj, K_ParticleIndex, value); } }                            // 0x424
        int _ActiveParticles; public int ActiveParticles { get => Obj is null ? _ActiveParticles : UEHp3View.I(Obj, K_ActiveParticles); set { if (Obj is null) _ActiveParticles = value; else UEHp3View.Set(Obj, K_ActiveParticles, value); } }                          // 0x428
        float _PPSFraction; public float PPSFraction { get => Obj is null ? _PPSFraction : UEHp3View.F(Obj, K_PPSFraction); set { if (Obj is null) _PPSFraction = value; else UEHp3View.Set(Obj, K_PPSFraction, value); } }                            // 0x42c
        public FBox BoundingBox;                             // 0x430
        UEVector _RealExtentMultiplier; public UEVector RealExtentMultiplier { get => Obj is null ? _RealExtentMultiplier : UEHp3View.V(Obj, K_RealExtentMultiplier); set { if (Obj is null) _RealExtentMultiplier = value; else UEHp3View.Set(Obj, K_RealExtentMultiplier, value); } }                // 0x44c
        bool _RealDisableFogging; public bool RealDisableFogging { get => Obj is null ? _RealDisableFogging : UEHp3View.Z(Obj, K_RealDisableFogging); set { if (Obj is null) _RealDisableFogging = value; else UEHp3View.Set(Obj, K_RealDisableFogging, value); } }   // 0x458
        bool _AllParticlesDead; public bool AllParticlesDead { get => Obj is null ? _AllParticlesDead : UEHp3View.Z(Obj, K_AllParticlesDead); set { if (Obj is null) _AllParticlesDead = value; else UEHp3View.Set(Obj, K_AllParticlesDead, value); } }
        bool _WarmedUp; public bool WarmedUp { get => Obj is null ? _WarmedUp : UEHp3View.Z(Obj, K_WarmedUp); set { if (Obj is null) _WarmedUp = value; else UEHp3View.Set(Obj, K_WarmedUp, value); } }
        int _OtherIndex; public int OtherIndex { get => Obj is null ? _OtherIndex : UEHp3View.I(Obj, K_OtherIndex); set { if (Obj is null) _OtherIndex = value; else UEHp3View.Set(Obj, K_OtherIndex, value); } }                               // 0x45c
        float _InitialDelay; public float InitialDelay { get => Obj is null ? _InitialDelay : UEHp3View.F(Obj, K_InitialDelay); set { if (Obj is null) _InitialDelay = value; else UEHp3View.Set(Obj, K_InitialDelay, value); } }                           // 0x460
        UEVector _GlobalOffset; public UEVector GlobalOffset { get => Obj is null ? _GlobalOffset : UEHp3View.V(Obj, K_GlobalOffset); set { if (Obj is null) _GlobalOffset = value; else UEHp3View.Set(Obj, K_GlobalOffset, value); } }                        // 0x464
        float _TimeTillReset; public float TimeTillReset { get => Obj is null ? _TimeTillReset : UEHp3View.F(Obj, K_TimeTillReset); set { if (Obj is null) _TimeTillReset = value; else UEHp3View.Set(Obj, K_TimeTillReset, value); } }                          // 0x470
        int _MaxActiveParticles; public int MaxActiveParticles { get => Obj is null ? _MaxActiveParticles : UEHp3View.I(Obj, K_MaxActiveParticles); set { if (Obj is null) _MaxActiveParticles = value; else UEHp3View.Set(Obj, K_MaxActiveParticles, value); } }                       // 0x478
        int _CurrentCollisionSoundIndex; public int CurrentCollisionSoundIndex { get => Obj is null ? _CurrentCollisionSoundIndex : UEHp3View.I(Obj, K_CurrentCollisionSoundIndex); set { if (Obj is null) _CurrentCollisionSoundIndex = value; else UEHp3View.Set(Obj, K_CurrentCollisionSoundIndex, value); } }               // 0x47c
        int _CurrentSpawningSoundIndex; public int CurrentSpawningSoundIndex { get => Obj is null ? _CurrentSpawningSoundIndex : UEHp3View.I(Obj, K_CurrentSpawningSoundIndex); set { if (Obj is null) _CurrentSpawningSoundIndex = value; else UEHp3View.Set(Obj, K_CurrentSpawningSoundIndex, value); } }                // 0x480
        int _CurrentMeshSpawningIndex; public int CurrentMeshSpawningIndex { get => Obj is null ? _CurrentMeshSpawningIndex : UEHp3View.I(Obj, K_CurrentMeshSpawningIndex); set { if (Obj is null) _CurrentMeshSpawningIndex = value; else UEHp3View.Set(Obj, K_CurrentMeshSpawningIndex, value); } }                 // 0x484
        float _MaxSizeScale; public float MaxSizeScale { get => Obj is null ? _MaxSizeScale : UEHp3View.F(Obj, K_MaxSizeScale); set { if (Obj is null) _MaxSizeScale = value; else UEHp3View.Set(Obj, K_MaxSizeScale, value); } }                           // 0x488
        int _KillPending; public int KillPending { get => Obj is null ? _KillPending : UEHp3View.I(Obj, K_KillPending); set { if (Obj is null) _KillPending = value; else UEHp3View.Set(Obj, K_KillPending, value); } }                              // 0x48c
        int _DeferredParticles; public int DeferredParticles { get => Obj is null ? _DeferredParticles : UEHp3View.I(Obj, K_DeferredParticles); set { if (Obj is null) _DeferredParticles = value; else UEHp3View.Set(Obj, K_DeferredParticles, value); } }                        // 0x490
        UEVector _RealMeshNormal; public UEVector RealMeshNormal { get => Obj is null ? _RealMeshNormal : UEHp3View.V(Obj, K_RealMeshNormal); set { if (Obj is null) _RealMeshNormal = value; else UEHp3View.Set(Obj, K_RealMeshNormal, value); } }                      // 0x494
        public readonly List<UEVector> MeshVertsAndNormals = new();   // 0x4a0 TArray<FVector>: joint, direction pairs (UpdateParticles)
        int _CurrentSpawnOnTrigger; public int CurrentSpawnOnTrigger { get => Obj is null ? _CurrentSpawnOnTrigger : UEHp3View.I(Obj, K_CurrentSpawnOnTrigger); set { if (Obj is null) _CurrentSpawnOnTrigger = value; else UEHp3View.Set(Obj, K_CurrentSpawnOnTrigger, value); } }                    // 0x4ac

        // The globals the original bodies read (GMath, rand, GObjObjects, Audio): set by UE2Emitter before any call.
        public IUE2EmitterWorld Env;
        protected IUE2EmitterWorld World => Env;
        protected MsvcRandom Rnd => Env.Rand;

        static float F(double d) => (float)d;

        // ================================================================================================================
        // Original: Engine.dll ?SpawnParticles@UParticleEmitter@@UAEMMMM@Z [HP3 0x10464a50]
        public virtual float SpawnParticles(float oldLeftover, float rate, float deltaTime)
        {
            if (!(rate > 0 || float.IsNaN(rate)) || Owner == null) return 0f;
            float t = F((double)rate * deltaTime + oldLeftover);
            int n = UE2Math.Floor(t);
            float leftover = F((double)t - n);
            double inv = 1.0 / rate; float invF = F(inv);
            float baseTime = F((inv * oldLeftover + deltaTime) - invF);
            if (n < 0) n = 0; else if (n >= MaxActiveParticles) n = MaxActiveParticles;
            if (CurrentSpawnOnTrigger != 0)
            {
                if (n < 0) n = 0; else if (n >= CurrentSpawnOnTrigger) n = CurrentSpawnOnTrigger;
                CurrentSpawnOnTrigger -= n;
            }
            for (int i = 0; i < n; i++)
            {
                var zero = default(UEVector);
                SpawnParticle(ParticleIndex, F(baseTime - i * (double)invF), 4, 0, zero);
                AdvanceIndex(this);
            }
            return leftover;
        }

        // ActiveParticles = Max(ActiveParticles, ParticleIndex + 1); ParticleIndex = (ParticleIndex + 1) % MaxActiveParticles
        protected static void AdvanceIndex(UE2ParticleEmitter e)
        {
            int next = e.ParticleIndex + 1;
            if (e.ActiveParticles < next) e.ActiveParticles = next;
            e.ParticleIndex = next % e.MaxActiveParticles;
        }

        // ================================================================================================================
        // The object's fields UpdateParticles' loop reads, read once instead of once per particle (a bound view's read is a
        // property lookup; a warm-up runs the loop hundreds of times in one tick). The loop itself writes none of them; what
        // can (SpawnParticle: the LineExpression delegate is script; AdvanceIndex) is followed by a new read. The tables: converted at first use.
        struct LoopReads
        {
            public int Live;   // Math.Min(ActiveParticles, MaxActiveParticles)
            public byte CoordinateSystem, UseSkeletalLocationAs, DrawStyle;
            public bool RespawnDeadParticles, UseRevolution, UseCollision, UseCollisionPlanes, UseSizeScale, UseRegularSizeScale, UseVelocityScale, UseRevolutionScale, UseColorScale, FadeOut, FadeIn;
            public UE2Actor AttractingActor;
            public UEVector Acceleration, MaxAbsVelocity;
            public float SizeScaleRepeats, VelocityScaleRepeats, RevolutionScaleRepeats, ColorScaleRepeats, FadeOutStartTime, FadeInEndTime, Opacity, MinSquaredVelocity;
            public FRangeVector VelocityLossRange;
            public UEPlane? FadeOutFactor, FadeInFactor;
            public List<ParticleSizeScale> SizeScale;
            public List<ParticleColorScale> ColorScale;
            public List<ParticleVectorScale> VelocityScale;
            public List<ParticleVectorScale> RevolutionScale;
            public List<UEPlane> CollisionPlanes;
        }
        LoopReads ReadLoop() => new()
        {
            Live = Math.Min(ActiveParticles, MaxActiveParticles),
            CoordinateSystem = CoordinateSystem,
            RespawnDeadParticles = RespawnDeadParticles,
            AttractingActor = AttractingActor,
            Acceleration = Acceleration,
            UseSkeletalLocationAs = UseSkeletalLocationAs,
            UseRevolution = UseRevolution,
            UseCollision = UseCollision,
            UseCollisionPlanes = UseCollisionPlanes,
            UseSizeScale = UseSizeScale,
            UseRegularSizeScale = UseRegularSizeScale,
            SizeScaleRepeats = SizeScaleRepeats,
            UseVelocityScale = UseVelocityScale,
            VelocityScaleRepeats = VelocityScaleRepeats,
            UseRevolutionScale = UseRevolutionScale,
            RevolutionScaleRepeats = RevolutionScaleRepeats,
            UseColorScale = UseColorScale,
            ColorScaleRepeats = ColorScaleRepeats,
            DrawStyle = DrawStyle,
            FadeOut = FadeOut,
            FadeOutStartTime = FadeOutStartTime,
            FadeIn = FadeIn,
            FadeInEndTime = FadeInEndTime,
            Opacity = Opacity,
            MaxAbsVelocity = MaxAbsVelocity,
            VelocityLossRange = VelocityLossRange,
            MinSquaredVelocity = MinSquaredVelocity,
        };

        // Original: Engine.dll ?UpdateParticles@UParticleEmitter@@UAEHM@Z [HP3 0x104663a0]
        public virtual int UpdateParticles(float dt)
        {
            BoundingBox = UE2Math.BoxInit();
            if (Owner == null) return 0;
            int dead = 0;
            int last = Owner.Emitters.Count - 1;
            if (AddLocationFromOtherEmitter >= 0 && AddLocationFromOtherEmitter > last) AddLocationFromOtherEmitter = last;
            if (AddVelocityFromOtherEmitter >= 0 && AddVelocityFromOtherEmitter > last) AddVelocityFromOtherEmitter = last;
            if (SpawnFromOtherEmitter >= 0 && SpawnFromOtherEmitter > last) SpawnFromOtherEmitter = last;
            int joints = 0;
            if (SkeletalMeshActor != null && UseSkeletalLocationAs != 0)
            {
                joints = World.SkeletalJoints(SkeletalMeshActor, MeshVertsAndNormals);
                if (joints != 0) B("update skeletal joints");
            }

            float pps;
            if (ActiveParticles < MaxActiveParticles)
                pps = AutomaticInitialSpawning ? F((float)MaxActiveParticles / UE2Math.GetCenter(LifetimeRange)) : InitialParticlesPerSecond;
            else pps = ParticlesPerSecond;
            if (CurrentSpawnOnTrigger != 0) pps = F((double)pps + SpawnOnTriggerPPS);
            if (pps > 0 && KillPending == 0) PPSFraction = SpawnParticles(PPSFraction, pps, dt);
            if (KillPending == 0)
            {
                int d = DeferredParticles;
                if (d < 0) d = 0; else if (d >= MaxActiveParticles) d = MaxActiveParticles;
                for (; d > 0; d--)
                {
                    B("update deferred spawn"); SpawnParticle(ParticleIndex, 0f, 0, 0, default);
                    AdvanceIndex(this);
                }
                DeferredParticles = 0;
            }

            LoopReads lr = ReadLoop();
            for (int i = 0; i < lr.Live; i++)
            {
                ref FParticle p = ref Particles[i];
                if ((p.Flags & 1) == 0) { dead++; continue; }
                bool moved = (p.Flags & 2) == 0 || lr.CoordinateSystem == 1;
                if ((p.Flags & 4) != 0) { moved = false; p.Flags &= ~4; }
                else p.Time = F((double)dt + p.Time);

                if (p.Time > p.MaxLifetime)
                {
                    if (!lr.RespawnDeadParticles) { B("update lifetime kill"); p.Flags &= ~1; dead++; continue; }
                    B("update lifetime respawn");
                    float st = F(UE2Math.GetRand(Rnd, InitialTimeRange) + ((double)p.Time - p.MaxLifetime));
                    st = p.MaxLifetime != 0 ? F(UE2Math.Fmod(st, p.MaxLifetime)) : 0f;
                    SpawnParticle(i, st, 0, 0, default); lr = ReadLoop();
                }
                else if (moved)
                {
                    if (lr.AttractingActor != null && lr.AttractingActor.HasObjectFlags)   // UObject::GetFlags() != 0 [HP3 0x10466824]
                    {
                        B("update attract"); double a = p.MaxLifetime > 0 || float.IsNaN(p.MaxLifetime) ? (double)p.Time / p.MaxLifetime : 0.0;
                        UEVector al = lr.AttractingActor.Location;
                        double dx = (double)al.x - p.StartLocation.x, dy = (double)al.y - p.StartLocation.y;
                        float dz = F((double)al.z - p.StartLocation.z);
                        float ox = F(dx * a), oz = F(a * dz);
                        p.Location = new UEVector(F((double)ox + p.StartLocation.x), F(a * dy + p.StartLocation.y), F((double)oz + p.StartLocation.z));
                    }
                    else
                    {
                        B("update move"); float az = F((double)dt * lr.Acceleration.z);
                        p.Velocity.x = F((double)dt * lr.Acceleration.x + p.Velocity.x);
                        p.Velocity.y = F((double)dt * lr.Acceleration.y + p.Velocity.y);
                        p.Velocity.z = F((double)az + p.Velocity.z);
                        p.OldLocation = p.Location;
                        float mz = F((double)p.Velocity.z * p.VelocityMultiplier.z);
                        float mx = F((double)p.Velocity.x * p.VelocityMultiplier.x * dt);
                        p.Location.x = F((double)mx + p.Location.x);
                        p.Location.y = F((double)p.Velocity.y * p.VelocityMultiplier.y * dt + p.Location.y);
                        p.Location.z = F((double)mz * dt + p.Location.z);
                    }
                    if (joints != 0 && lr.UseSkeletalLocationAs == 2)   // [HP3 0x10466984]: the particle follows its joint
                    {
                        B("update skeletal location");
                        if ((uint)p.BoneIndex >= (uint)(MeshVertsAndNormals.Count / 2))   // spawned while the array was empty: BoneIndex -1
                            throw new UE2EmitterStop("UpdateParticles skeletal location: BoneIndex outside MeshVertsAndNormals (the original reads past the array)");
                        UEVector j = MeshVertsAndNormals[2 * p.BoneIndex], k = SkeletalScale;
                        var now = new UEVector(F((double)k.x * j.x), F((double)j.y * k.y), F((double)j.z * k.z));
                        double dx = (double)now.x - p.OldMeshLocation.x, dy = (double)now.y - p.OldMeshLocation.y;
                        float dz = F((double)now.z - p.OldMeshLocation.z);
                        p.OldMeshLocation = now;
                        p.Location = new UEVector(F(dx + p.Location.x), F(dy + p.Location.y), F((double)dz + p.Location.z));
                    }
                    if (lr.UseRevolution)
                    {
                        B("update revolution"); UEVector c = p.RevolutionCenter;
                        var d = new UEVector(F((double)p.Location.x - c.x), F((double)p.Location.y - c.y), F((double)p.Location.z - c.z));
                        d = UE2Math.RotateAngleAxis(d, UE2Math.Ftol((double)p.RevolutionsMultiplier.x * p.RevolutionsPerSecond.x * dt * 65535.0), new UEVector(1, 0, 0));
                        d = UE2Math.RotateAngleAxis(d, UE2Math.Ftol((double)p.RevolutionsMultiplier.y * p.RevolutionsPerSecond.y * dt * 65535.0), new UEVector(0, 1, 0));
                        d = UE2Math.RotateAngleAxis(d, UE2Math.Ftol((double)p.RevolutionsMultiplier.z * p.RevolutionsPerSecond.z * dt * 65535.0), new UEVector(0, 0, 1));
                        p.Location = new UEVector(F((double)d.x + c.x), F((double)d.y + c.y), F((double)d.z + c.z));
                    }
                }

                // ---- collision [HP3 0x10466beb] ----
                bool hit = false;
                UEVector hitNormal = default, hitLocation = default;
                if (moved && lr.CoordinateSystem != 1)
                {
                    if (lr.UseCollision)
                    {
                        var dir = UE2Math.SafeNormal(new UEVector(F((double)p.Location.x - p.OldLocation.x), F((double)p.Location.y - p.OldLocation.y), F((double)p.Location.z - p.OldLocation.z)));
                        float ez = F((double)RealExtentMultiplier.z * dir.z);
                        var off = new UEVector(F((double)dir.x * RealExtentMultiplier.x * p.Size.x), F((double)RealExtentMultiplier.y * dir.y * p.Size.y), F((double)ez * p.Size.z));
                        var end = new UEVector(F((double)off.x + p.Location.x), F((double)off.y + p.Location.y), F((double)off.z + p.Location.z));
                        if (!World.SingleLineCheck(Owner, end, p.OldLocation, out UEVector hl, out UEVector hn))
                        {
                            B("update collision hit"); hitNormal = hn;
                            hitLocation = new UEVector(F((double)hl.x - off.x), F((double)hl.y - off.y), F((double)hl.z - off.z));
                            hit = true;
                        }
                    }
                    if (lr.UseCollisionPlanes && !hit)
                        foreach (UEPlane pl in lr.CollisionPlanes ??= CollisionPlanes)
                        {
                            double d1 = (((double)pl.Y * p.Location.y + (double)p.Location.z * pl.Z) + (double)pl.X * p.Location.x) - pl.W;
                            double d2 = (((double)p.OldLocation.z * pl.Z + (double)pl.Y * p.OldLocation.y) + (double)p.OldLocation.x * pl.X) - pl.W;
                            if (Sign(d1) == Sign(d2)) continue;
                            hitLocation = LinePlaneIntersection(p.Location, p.OldLocation, pl);
                            hitNormal = new UEVector(pl.X, pl.Y, pl.Z);
                            hit = true;
                            break;
                        }
                }
                if (hit)
                {
                    if (CollisionSound != 0 && World.HasAudio)
                        throw new UE2EmitterStop("CollisionSound with an audio subsystem: PlaySound through Audio vtable +0x84 [HP3 0x10466efc]");
                    B("update hit"); bool bounce = true;
                    if (UseMaxCollisions && p.HitCount + 1 >= UE2Math.Floor(F(UE2Math.GetRand(Rnd, MaxCollisions))))
                    {
                        B("update max collisions");
                        if (!lr.RespawnDeadParticles) { p.Flags &= ~1; dead++; continue; }
                        SpawnParticle(i, F((double)dt * 0.5), 0, 0, default); lr = ReadLoop();
                        bounce = false;
                    }
                    if (bounce)
                    {
                        B("update bounce"); float hx = F((double)dt * lr.Acceleration.x * 0.5), hz = F((double)dt * lr.Acceleration.z);
                        p.Velocity.x = F((double)p.Velocity.x - hx);
                        p.Velocity.y = F((double)p.Velocity.y - (double)dt * lr.Acceleration.y * 0.5);
                        p.Velocity.z = F((double)p.Velocity.z - hz * 0.5);
                        p.Velocity = UE2Math.MirrorByVector(p.Velocity, hitNormal);
                        p.Velocity = UE2Math.Mul(p.Velocity, UE2Math.GetRand(Rnd, DampingFactorRange));
                        if (DampRotation) p.SpinsPerSecond = UE2Math.Mul(p.SpinsPerSecond, UE2Math.GetRand(Rnd, RotationDampingFactorRange));
                        p.Location = Offset01(hitNormal, hitLocation);
                        p.OldLocation = p.Location;
                        p.HitCount++;
                    }
                    if (SpawnFromOtherEmitter >= 0)
                    {
                        UE2ParticleEmitter o = Owner.Emitters[SpawnFromOtherEmitter];
                        if (o != null && o.Initialized && o.Owner != null && dt != 0)
                            for (int k = 0; k < SpawnAmount; k++)
                            {
                                B("update spawn from other"); o.SpawnParticle(o.ParticleIndex, dt, 0, 3, Offset01(hitNormal, hitLocation));
                                if (UseSpawnedVelocityScale)
                                {
                                    ref FParticle q = ref o.Particles[o.ParticleIndex];
                                    UEVector s = UE2Math.GetRand(Rnd, SpawnedVelocityScaleRange);
                                    float vz = F((double)hitNormal.z * s.z);
                                    q.Velocity.x = F((double)hitNormal.x * s.x + q.Velocity.x);
                                    q.Velocity.y = F((double)hitNormal.y * s.y + q.Velocity.y);
                                    q.Velocity.z = F((double)vz + q.Velocity.z);
                                }
                                AdvanceIndex(o); lr = ReadLoop();
                            }
                    }
                }

                // ---- scales, colour, fades [HP3 0x10467484] ----
                float t = p.Time;
                float sizeScale = 1f;
                uint color = 0xffffffffu;
                float rel;
                if (p.MaxLifetime == 0) rel = 0f;
                else
                {
                    double r = (double)t / p.MaxLifetime;
                    rel = r < 0 ? 0f : (r < 1.0 ? F(r) : 1f);
                }
                if (lr.UseSizeScale)
                {
                    if (lr.UseRegularSizeScale) { B("update size scale regular"); sizeScale = F(1.0 / ((double)p.Time + 1.0)); }
                    else if (p.MaxLifetime != 0)
                    {
                        float f = F(UE2Math.Fractional(F(((double)lr.SizeScaleRepeats + 1.0) * rel)));
                        var ss = lr.SizeScale ??= SizeScale;
                        int k = FindScale(ss, f);
                        if (k >= 0)
                        {
                            B("update size scale table"); float curT = ss[k].RelativeTime, curS = ss[k].RelativeSize;
                            float prevT = k > 0 ? ss[k - 1].RelativeTime : 0f, prevS = k > 0 ? ss[k - 1].RelativeSize : 1f;
                            double a = curT == 0 ? 1.0 : ((double)f - prevT) / ((double)curT - prevT);
                            sizeScale = F(((double)curS - prevS) * a + prevS);
                        }
                    }
                }
                p.Size = new UEVector(F((double)sizeScale * p.StartSize.x), F((double)sizeScale * p.StartSize.y), F((double)sizeScale * p.StartSize.z));
                if (lr.UseVelocityScale && p.MaxLifetime != 0)
                    VectorScale(lr.VelocityScale ??= VelocityScale, lr.VelocityScaleRepeats, rel, ref p.VelocityMultiplier);
                if (lr.UseRevolutionScale && p.MaxLifetime != 0)
                    VectorScale(lr.RevolutionScale ??= RevolutionScale, lr.RevolutionScaleRepeats, rel, ref p.RevolutionsMultiplier);
                if (lr.UseColorScale && p.MaxLifetime != 0)
                {
                    float f = F(UE2Math.Fractional(F(((double)lr.ColorScaleRepeats + 1.0) * rel)));
                    var cs = lr.ColorScale ??= ColorScale;
                    int k = FindScale(cs, f);
                    if (k >= 0)
                    {
                        B("update color scale"); float curT = cs[k].RelativeTime; uint cur = cs[k].Color;
                        float prevT = k > 0 ? cs[k - 1].RelativeTime : 0f; uint prev = k > 0 ? cs[k - 1].Color : 0xffffffffu;
                        double a = curT == 0 ? 1.0 : ((double)f - prevT) / ((double)curT - prevT);
                        int Lerp(int sh) { int c = (int)(cur >> sh) & 0xff, q = (int)(prev >> sh) & 0xff; return UE2Math.Ftol((c - q) * a + q) & 0xff; }
                        uint rr = (uint)Lerp(16), gg = (uint)Lerp(8), bb = (uint)Lerp(0);
                        uint aa = lr.DrawStyle == 1 ? (uint)Lerp(24) : 0xffu;
                        color = bb | gg << 8 | rr << 16 | aa << 24;
                    }
                }
                {
                    uint rr = (uint)(UE2Math.Ftol(((color >> 16) & 0xff) * (double)p.ColorMultiplier.x) & 0xff);
                    uint gg = (uint)(UE2Math.Ftol(((color >> 8) & 0xff) * (double)p.ColorMultiplier.y) & 0xff);
                    uint bb = (uint)(UE2Math.Ftol((color & 0xff) * (double)p.ColorMultiplier.z) & 0xff);
                    color = bb | gg << 8 | rr << 16 | (color & 0xff000000u);
                }
                bool fadeOutNow = lr.FadeOut && t > lr.FadeOutStartTime;
                if ((fadeOutNow && p.MaxLifetime != lr.FadeOutStartTime) || (lr.FadeIn && t < lr.FadeInEndTime && lr.FadeInEndTime != 0))
                {
                    double f; UEPlane fac;
                    B("update fade"); if (fadeOutNow) { f = ((double)t - lr.FadeOutStartTime) / ((double)p.MaxLifetime - lr.FadeOutStartTime); fac = lr.FadeOutFactor ??= FadeOutFactor; }
                    else { f = ((double)lr.FadeInEndTime - t) / lr.FadeInEndTime; fac = lr.FadeInFactor ??= FadeInFactor; }
                    f *= 255.0;
                    if (lr.DrawStyle == 2)
                        color = 0x7f7f7fu | (uint)(byte)(0xff - (byte)UE2Math.Ftol(fac.W * f)) << 24;
                    else if (lr.DrawStyle == 1)
                        color = (color & 0xffffffu) | (uint)(Clamp255(((color >> 24) & 0xff) - fac.W * f) & 0xff) << 24;
                    else
                    {
                        uint rr = (uint)(Clamp255(((color >> 16) & 0xff) - fac.X * f) & 0xff);
                        uint gg = (uint)(Clamp255(((color >> 8) & 0xff) - fac.Y * f) & 0xff);
                        uint bb = (uint)(Clamp255((color & 0xff) - fac.Z * f) & 0xff);
                        uint aa = (uint)(Clamp255(((color >> 24) & 0xff) - fac.W * f) & 0xff);
                        color = bb | gg << 8 | rr << 16 | aa << 24;
                    }
                }
                p.Color = color;
                if (lr.Opacity < 1.0 && lr.DrawStyle != 0)
                {
                    B("update opacity"); if (lr.DrawStyle == 1 || lr.DrawStyle == 2 || lr.DrawStyle == 4)
                        p.Color = (p.Color & 0xffffffu) | (uint)(UE2Math.Ftol(((p.Color >> 24) & 0xff) * (double)lr.Opacity) & 0xff) << 24;
                    else
                    {
                        uint rr = (uint)(UE2Math.Ftol(((p.Color >> 16) & 0xff) * (double)lr.Opacity) & 0xff);
                        uint gg = (uint)(UE2Math.Ftol(((p.Color >> 8) & 0xff) * (double)lr.Opacity) & 0xff);
                        uint bb = (uint)(UE2Math.Ftol((p.Color & 0xff) * (double)lr.Opacity) & 0xff);
                        p.Color = bb | gg << 8 | rr << 16 | (p.Color & 0xff000000u);
                    }
                }

                // ---- bounds, velocity limits [HP3 0x10467ead] ----
                if (lr.CoordinateSystem == 0 || lr.CoordinateSystem == 2) UE2Math.Add(ref BoundingBox, p.Location);
                else if (lr.CoordinateSystem == 1)
                {
                    B("update relative bounds"); UEVector w = UE2Math.TransformPointBy(p.Location, UE2Math.Mul(UE2Math.Unit, Owner.Rotation));
                    UE2Math.Add(ref BoundingBox, new UEVector(F((double)w.x + Owner.Location.x), F((double)Owner.Location.y + w.y), F((double)Owner.Location.z + w.z)));
                }
                if (lr.MaxAbsVelocity.x != 0) p.Velocity.x = ClampAbs(p.Velocity.x, lr.MaxAbsVelocity.x);
                if (lr.MaxAbsVelocity.y != 0) p.Velocity.y = ClampAbs(p.Velocity.y, lr.MaxAbsVelocity.y);
                if (lr.MaxAbsVelocity.z != 0) p.Velocity.z = ClampAbs(p.Velocity.z, lr.MaxAbsVelocity.z);
                {
                    UEVector l = UE2Math.GetRand(Rnd, lr.VelocityLossRange);
                    float lz = F((double)l.z * p.Velocity.z);
                    float lx = F((double)l.x * p.Velocity.x * dt);
                    p.Velocity.x = F((double)p.Velocity.x - lx);
                    p.Velocity.y = F((double)p.Velocity.y - (double)l.y * p.Velocity.y * dt);
                    p.Velocity.z = F((double)p.Velocity.z - (double)lz * dt);
                }
                if (hit && lr.MinSquaredVelocity != 0 && UE2Math.SizeSquared(p.Velocity) < lr.MinSquaredVelocity) { B("update min velocity"); p.Flags |= 2; }
                UpdateParticle(dt, i);
            }

            float m = 1f;
            if (UseSizeScale && !UseRegularSizeScale)
                foreach (ParticleSizeScale s in SizeScale) if (!(s.RelativeSize < m) && !float.IsNaN(s.RelativeSize)) m = s.RelativeSize;
            MaxSizeScale = m;
            AllParticlesDead = (dead >= MaxActiveParticles || ActiveParticles == dead) && pps == 0 && !RespawnDeadParticles;
            return ActiveParticles - dead;
        }

        // Original: Engine.dll ?UpdateParticle@UParticleEmitter@@UAEXMH@Z [HP3 0x10328240] (empty)
        public virtual void UpdateParticle(float dt, int index) { }

        static int Sign(double d) => d > 0 ? 1 : (d < 0 ? -1 : 0);
        static int Clamp255(double v) => UE2Math.Ftol(v < 0 ? 0.0 : (v < 255.0 ? v : 255.0));
        static float ClampAbs(float v, float m) { float lo = -m; return v < lo ? lo : (v < m ? v : m); }
        static UEVector Offset01(in UEVector n, in UEVector at)
        {
            const float k = 0.00999999977648258f;   // dword [HP3 Engine 0x10655f60]
            return new UEVector(F((double)n.x * k + at.x), F((double)n.y * k + at.y), F((double)F((double)n.z * k) + at.z));
        }
        // First entry whose RelativeTime >= f; -1 if none.
        // (one body per table type: no delegate per particle)
        static int FindScale(List<ParticleSizeScale> s, float f)
        {
            for (int j = 0; j < s.Count; j++) if (s[j].RelativeTime >= f) return j;   // `fcomp; test ah,1; je`: unordered is not a match
            return -1;
        }
        static int FindScale(List<ParticleColorScale> s, float f)
        {
            for (int j = 0; j < s.Count; j++) if (s[j].RelativeTime >= f) return j;
            return -1;
        }
        static int FindScale(List<ParticleVectorScale> s, float f)
        {
            for (int j = 0; j < s.Count; j++) if (s[j].RelativeTime >= f) return j;
            return -1;
        }
        static void VectorScale(List<ParticleVectorScale> s, float repeats, float rel, ref UEVector target)
        {
            float f = F(UE2Math.Fractional(F(((double)repeats + 1.0) * rel)));
            int k = FindScale(s, f);
            if (k < 0) return;
            B("update vector scale"); float curT = s[k].RelativeTime; UEVector cur = s[k].Value;
            float prevT = k > 0 ? s[k - 1].RelativeTime : 0f; UEVector prev = k > 0 ? s[k - 1].Value : new UEVector(1, 1, 1);
            double a = curT == 0 ? 1.0 : ((double)f - prevT) / ((double)curT - prevT);
            double dx = (double)cur.x - prev.x, dy = (double)cur.y - prev.y;
            float dz = F((double)cur.z - prev.z);
            float ax = F(a * dx), az = F(a * dz);
            target = new UEVector(F((double)ax + prev.x), F(a * dy + prev.y), F((double)az + prev.z));
        }

        // not exported: FUN_1040beb0 [HP3 Engine 0x1040beb0] (jmp thunk 0x103090ac; called from UpdateParticles 0x10466ec1),
        // FLinePlaneIntersection(Point1, Point2, Plane). D = P2 - P1 (x also kept in the register for the denominator).
        static UEVector LinePlaneIntersection(in UEVector p1, in UEVector p2, in UEPlane pl)
        {
            double dx = (double)p2.x - p1.x; float dxf = F(dx), dyf = F((double)p2.y - p1.y), dzf = F((double)p2.z - p1.z);
            double num = pl.W - (((double)p1.x * pl.X + (double)pl.Z * p1.z) + (double)pl.Y * p1.y);
            double den = ((double)dzf * pl.Z + (double)dyf * pl.Y) + dx * pl.X;
            double t = num / den;
            float x = F(dxf * t), y = F(dyf * t);
            return new UEVector(F((double)x + p1.x), F((double)y + p1.y), F(dzf * t + p1.z));
        }

        // ================================================================================================================
        // not exported: FUN_10464330 [HP3 Engine 0x10464330] (called from SpawnParticle 0x10464d9f): a random direction.
        // Draws Z, Y, X = 1 - 2·appFrand() until 0.1 <= |V| <= 1 (Size stored to float), then V / Size.
        static UEVector RandomUnit(MsvcRandom r)
        {
            for (; ; )
            {
                float z = F(1.0 - 2 * UE2Math.Frand(r)), y = F(1.0 - 2 * UE2Math.Frand(r)), x = F(1.0 - 2 * UE2Math.Frand(r));
                var v = new UEVector(x, y, z);
                double sd = UE2Math.Size(v);
                if (sd > 1.0) continue;        // the register value: `fst [s]; fcomp 1.0; test ah,0x41; je`: above 1 -> again
                float s = F(sd);
                if (s < 0.1f) continue;        // the stored float: `fcomp 0.1f; test ah,5; jnp`: below 0.1 -> again
                return UE2Math.Div(v, s);
            }
        }

        // Original: Engine.dll ?SpawnParticle@UParticleEmitter@@UAEXHMHHABVFVector@@@Z [HP3 0x10464c90]
        // SpawnFlags: 1 = no GlobalOffset, 2 = no owner location/velocity offset (the caller gives a world location).
        public virtual void SpawnParticle(int index, float spawnTime, int flags, int spawnFlags, in UEVector localOffset)
        {
            if (MaxParticles == 0 || Owner == null || KillPending != 0) return;
            if (!(LifetimeRange.Max > 0 || float.IsNaN(LifetimeRange.Max))) return;
            MsvcRandom rnd = Rnd;
            ref FParticle p = ref Particles[index];
            p.Location = StartLocationOffset;
            p.Velocity = UE2Math.GetRand(rnd, StartVelocityRange);
            bool all = StartLocationShape == 4;
            if (all || StartLocationShape == 0)
            {
                B("spawn box");
                UEVector r = UE2Math.GetRand(rnd, StartLocationRange);
                p.Location = new UEVector(F((double)p.Location.x + r.x), F((double)r.y + p.Location.y), F((double)r.z + p.Location.z));
            }
            if (all || StartLocationShape == 1)
            {
                B("spawn sphere");
                UEVector u = RandomUnit(rnd);
                double radius = UE2Math.GetRand(rnd, SphereRadiusRange);
                p.Location = new UEVector(F(radius * u.x + p.Location.x), F(radius * u.y + p.Location.y), F(radius * u.z + p.Location.z));
            }
            if (all || StartLocationShape == 2)
            {
                B("spawn polar");
                const double k = 9.587379924285257e-05;   // qword [HP3 Engine 0x10673e68], 2π/65536
                UEVector pr = UE2Math.GetRand(rnd, StartLocationPolarRange);
                float a = UE2Math.CosFloat(F(pr.x * k));
                float dx = F((double)UE2Math.SinFloat(F(pr.y * k)) * a * pr.z);
                float c = UE2Math.SinFloat(F(pr.x * k));
                float dy = F((double)UE2Math.SinFloat(F(pr.y * k)) * c * pr.z);
                double dz = (double)UE2Math.CosFloat(F(pr.y * k)) * pr.z;
                p.Location = new UEVector(F((double)dx + p.Location.x), F((double)dy + p.Location.y), F(dz + p.Location.z));
            }
            if ((all || StartLocationShape == 3) && OuterEmitter != null)
            {
                // KnowWonder: a point of the owner's script line (delegate LineExpression), optionally filling over time.
                B("spawn line expression");
                UE2Emitter oe = OuterEmitter;
                var range = new FRange(0f, 1f);
                if (oe.bAddOverTime) range.Max = UE2Math.Clamp(F((double)oe.fTimeSoFar / oe.fTimeToFill), 0f, 1f);
                if (oe.bDeleteOverTime) range.Min = UE2Math.Clamp(F((double)oe.fTimeSoFar / oe.fTimeToFill), 0f, 1f);
                float t = F(UE2Math.GetRand(rnd, range));
                FCoords co = World.LineExpression(oe, t);
                double sz = (double)co.X.z + co.Origin.z, sy = (double)co.X.y + co.Origin.y;
                float sx = F((double)co.X.x + co.Origin.x);
                float tz = F(co.Y.z + sz);
                double uy = co.Y.y + sy;
                double ux = (double)sx + co.Y.x;
                float rz = F((double)co.Z.z + tz);
                float ry = F(co.Z.y + uy);
                double rx = ux + co.Z.x;
                p.Location = new UEVector(F(rx + p.Location.x), F((double)ry + p.Location.y), F((double)rz + p.Location.z));
            }
            p.ColorMultiplier = new UEVector(1, 1, 1);

            if (MeshSpawning != 0 && MeshSpawningStaticMesh != null)
            {
                IUE2EmitterMesh mesh = MeshSpawningStaticMesh;
                int n = mesh.VertexCount - 1;
                if (n > 0)
                {
                    B("spawn mesh");
                    int vi;
                    if (MeshSpawning == 1) vi = CurrentMeshSpawningIndex++;
                    else vi = UE2Math.Ftol(n * (double)F(UE2Math.SRand(World.SRand)));
                    vi %= n;
                    if (vi < 0) vi = 0; else if (vi >= n) vi = n;
                    if (SpawnOnlyInDirectionOfNormal)
                    {
                        UEVector nm = mesh.Normal(vi);
                        float thr = F(UE2Math.GetRand(rnd, MeshNormalThresholdRange));
                        double dot = ((double)nm.y * RealMeshNormal.y + (double)nm.z * RealMeshNormal.z) + (double)nm.x * RealMeshNormal.x;
                        double lim = 1.0 - ((double)thr + thr);
                        if (lim > dot) { p.Flags &= ~1; return; }   // `fcompp; test ah,0x41; jne continue`
                    }
                    UEVector ms = UE2Math.GetRand(rnd, MeshScaleRange);
                    UEVector vp = mesh.Position(vi);
                    UEVector add = UniformMeshScale
                        ? new UEVector(F((double)vp.x * ms.x), F((double)vp.y * ms.x), F((double)vp.z * ms.x))
                        : new UEVector(F((double)vp.x * ms.x), F((double)ms.y * vp.y), F((double)ms.z * vp.z));
                    p.Location = new UEVector(F((double)p.Location.x + add.x), F((double)add.y + p.Location.y), F((double)add.z + p.Location.z));
                    if (VelocityFromMesh)
                    {
                        UEVector vs = UE2Math.GetRand(rnd, VelocityScaleRange);
                        UEVector nm = mesh.Normal(vi);
                        UEVector av = UniformVelocityScale
                            ? new UEVector(F((double)nm.x * vs.x), F((double)nm.y * vs.x), F((double)nm.z * vs.x))
                            : new UEVector(F((double)nm.x * vs.x), F((double)vs.y * nm.y), F((double)vs.z * nm.z));
                        p.Velocity = new UEVector(F((double)p.Velocity.x + av.x), F((double)av.y + p.Velocity.y), F((double)av.z + p.Velocity.z));
                    }
                    if (UseColorFromMesh)
                    {
                        const float inv255 = 0.003921568859368563f;   // dword [HP3 Engine 0x106521b8]
                        uint c = mesh.Color(vi);
                        p.ColorMultiplier = new UEVector(F((double)((c >> 16) & 0xff) * inv255), F((double)((c >> 8) & 0xff) * inv255), F((double)(c & 0xff) * inv255));
                    }
                }
            }

            {
                int half = MeshVertsAndNormals.Count / 2;
                float r = F(UE2Math.GetRand(rnd, RelativeBoneIndexRange));
                int bi = UE2Math.Ftol(half * (double)r);
                if (bi < 0) bi = 0; else if (bi >= half - 1) bi = half - 1;
                p.BoneIndex = bi;
                if (UseSkeletalLocationAs != 0 && half != 0)
                {
                    B("spawn skeletal offset");
                    UEVector j = MeshVertsAndNormals[2 * bi], k = SkeletalScale;
                    p.OldMeshLocation = new UEVector(F((double)j.x * k.x), F((double)k.y * j.y), F((double)k.z * j.z));
                    p.Location = new UEVector(F((double)p.Location.x + p.OldMeshLocation.x), F((double)p.OldMeshLocation.y + p.Location.y), F((double)p.OldMeshLocation.z + p.Location.z));
                }
            }

            int other = ++OtherIndex;
            if (AddLocationFromOtherEmitter >= 0)
            {
                UE2ParticleEmitter o = Owner.Emitters[AddLocationFromOtherEmitter];
                if (o.ActiveParticles > 0)
                {
                    B("spawn add location from other");
                    ref FParticle q = ref o.Particles[other % o.ActiveParticles];
                    double qz = (double)q.Location.z - Owner.Location.z, qy = (double)q.Location.y - Owner.Location.y, qx = (double)q.Location.x - Owner.Location.x;
                    p.Location = new UEVector(F(qx + p.Location.x), F(qy + p.Location.y), F(qz + p.Location.z));
                }
            }
            switch (UseRotationFrom)
            {
                case 1: B("spawn rotation from actor"); p.Location = UE2Math.TransformVectorBy(p.Location, UE2Math.Mul(UE2Math.Mul(UE2Math.Unit, RotationOffset), Owner.Rotation)); break;
                case 2: B("spawn rotation from offset"); p.Location = UE2Math.TransformVectorBy(p.Location, UE2Math.Mul(UE2Math.Unit, RotationOffset)); break;
                case 3:
                    {
                        B("spawn rotation from normal");
                        UERotator rot = UE2Math.Rotation(RotationNormal);
                        if (EffectAxis == 1) rot.Pitch -= 0x4000;
                        p.Location = UE2Math.TransformVectorBy(p.Location, UE2Math.Mul(UE2Math.Unit, rot));
                        break;
                    }
            }
            p.RevolutionCenter = UE2Math.GetRand(rnd, RevolutionCenterOffsetRange);
            p.RevolutionsPerSecond = UE2Math.GetRand(rnd, RevolutionsPerSecondRange);
            if (CoordinateSystem == 0)
            {
                if ((spawnFlags & 2) == 0)
                {
                    B("spawn independent owner offset");
                    UEVector ov = UE2Math.Scale(spawnTime, Owner.Velocity);
                    double oz = (double)ov.z + Owner.Location.z, oy = (double)ov.y + Owner.Location.y, ox = (double)Owner.Location.x + ov.x;
                    p.Location = new UEVector(F(ox + p.Location.x), F(oy + p.Location.y), F(oz + p.Location.z));
                }
                p.RevolutionCenter = new UEVector(F((double)p.RevolutionCenter.x + Owner.Location.x), F((double)Owner.Location.y + p.RevolutionCenter.y), F((double)Owner.Location.z + p.RevolutionCenter.z));
            }
            if ((spawnFlags & 1) == 0)
                p.Location = new UEVector(F((double)p.Location.x + GlobalOffset.x), F((double)GlobalOffset.y + p.Location.y), F((double)GlobalOffset.z + p.Location.z));
            p.Location = new UEVector(F((double)p.Location.x + localOffset.x), F((double)localOffset.y + p.Location.y), F((double)localOffset.z + p.Location.z));
            p.OldLocation = p.Location;
            p.StartLocation = p.Location;
            p.ColorMultiplier = UE2Math.Mul(p.ColorMultiplier, UE2Math.GetRand(rnd, ColorMultiplierRange));
            p.MaxLifetime = F(UE2Math.GetRand(rnd, LifetimeRange));
            p.Time = F(UE2Math.GetRand(rnd, InitialTimeRange) + spawnTime);
            p.Flags = flags | 1;
            p.HitCount = 0;
            p.Mass = F(UE2Math.GetRand(rnd, StartMassRange));
            p.StartSize = UE2Math.GetRand(rnd, StartSizeRange);
            if (UniformSize) { p.StartSize.y = p.StartSize.x; p.StartSize.z = p.StartSize.x; }
            p.Size = p.StartSize;
            p.Velocity = new UEVector(F((double)spawnTime * Acceleration.x + p.Velocity.x), F((double)spawnTime * Acceleration.y + p.Velocity.y), F((double)spawnTime * Acceleration.z + p.Velocity.z));
            p.VelocityMultiplier = new UEVector(1, 1, 1);
            p.RevolutionsMultiplier = new UEVector(1, 1, 1);
            switch (UseRotationFrom)
            {
                case 1: p.Velocity = UE2Math.TransformVectorBy(p.Velocity, UE2Math.Mul(UE2Math.Mul(UE2Math.Unit, RotationOffset), Owner.Rotation)); break;
                case 2: p.Velocity = UE2Math.TransformVectorBy(p.Velocity, UE2Math.Mul(UE2Math.Unit, RotationOffset)); break;
                case 3: p.Velocity = UE2Math.TransformVectorBy(p.Velocity, UE2Math.Mul(UE2Math.Unit, UE2Math.Rotation(RotationNormal))); break;   // no EffectAxis here
            }
            if (GetVelocityDirectionFrom != 0)
            {
                UEVector dir = CoordinateSystem == 1
                    ? UE2Math.SafeNormal(p.Location)
                    : UE2Math.SafeNormal(new UEVector(F((double)Owner.Location.x - p.Location.x), F((double)Owner.Location.y - p.Location.y), F((double)Owner.Location.z - p.Location.z)));
                switch (GetVelocityDirectionFrom)
                {
                    case 3:
                        {
                            B("spawn velocity radial");
                            UEVector rv = UE2Math.Scale(F(UE2Math.GetRand(rnd, StartVelocityRadialRange)), dir);
                            p.Velocity = new UEVector(F((double)rv.x + p.Velocity.x), F((double)rv.y + p.Velocity.y), F((double)rv.z + p.Velocity.z));
                            break;
                        }
                    case 2:
                        p.Velocity = new UEVector(F((double)dir.x * p.Velocity.x), F((double)dir.y * p.Velocity.y), F((double)dir.z * p.Velocity.z));
                        break;
                    case 1:
                        {
                            float ny = -p.Velocity.y, nx = -p.Velocity.x;
                            p.Velocity = new UEVector(F((double)dir.x * nx), F((double)dir.y * ny), F(-(double)p.Velocity.z * dir.z));
                            break;
                        }
                }
            }
            if (AddVelocityFromOtherEmitter >= 0)
            {
                UE2ParticleEmitter o = Owner.Emitters[AddVelocityFromOtherEmitter];
                if (o.ActiveParticles > 0)
                {
                    B("spawn add velocity from other");
                    UEVector qv = o.Particles[OtherIndex % o.ActiveParticles].Velocity;
                    UEVector m = UE2Math.GetRand(rnd, AddVelocityMultiplierRange);
                    p.Velocity = new UEVector(F((double)qv.x * m.x + p.Velocity.x), F((double)qv.y * m.y + p.Velocity.y), F((double)qv.z * m.z + p.Velocity.z));
                }
            }
            p.Location = new UEVector(F((double)spawnTime * p.Velocity.x + p.Location.x), F((double)spawnTime * p.Velocity.y + p.Location.y), F((double)spawnTime * p.Velocity.z + p.Location.z));
            if (p.Mass != 0) p.Mass = F(1.0 / p.Mass);
            p.StartSpin = UE2Math.GetRand(rnd, StartSpinRange);
            p.SpinsPerSecond = UE2Math.GetRand(rnd, SpinsPerSecondRange);
            if (SpinCCWorCW.x > F(UE2Math.Frand(rnd))) p.SpinsPerSecond.x = -p.SpinsPerSecond.x;
            if (SpinCCWorCW.y > F(UE2Math.Frand(rnd))) p.SpinsPerSecond.y = -p.SpinsPerSecond.y;
            if (SpinCCWorCW.z > F(UE2Math.Frand(rnd))) p.SpinsPerSecond.z = -p.SpinsPerSecond.z;
            p.StartSpin = new UEVector(F((double)p.StartSpin.x * 65535.0), F((double)p.StartSpin.y * 65535.0), F((double)p.StartSpin.z * 65535.0));
            p.SpinsPerSecond = new UEVector(F((double)p.SpinsPerSecond.x * 65535.0), F((double)p.SpinsPerSecond.y * 65535.0), F((double)p.SpinsPerSecond.z * 65535.0));
            if (UseRandomSubdivision)
            {
                B("spawn random subdivision");
                float r = F(UE2Math.Frand(rnd));
                p.Subdivision = SubdivisionEnd != 0
                    ? UE2Math.Ftol((double)(SubdivisionEnd - SubdivisionStart) * r + SubdivisionStart)
                    : UE2Math.Ftol((double)TextureVSubdivisions * TextureUSubdivisions * r);
            }
            else p.Subdivision = -1;
            if (p.Time > p.MaxLifetime && p.MaxLifetime != 0)
            {
                B("spawn past lifetime");
                SpawnParticle(index, F(UE2Math.Fmod(p.Time, p.MaxLifetime)), 0, 0, default);
                p = ref Particles[index];
            }
            if (SpawningSound != 0 && World.HasAudio && SoundsCount != 0)
                throw new UE2EmitterStop("SpawningSound with an audio subsystem and Sounds: PlaySound through Audio vtable +0x84 [HP3 0x10465c0a]");
            if (bAddOwnerVelocity)
            {
                B("spawn add owner velocity");
                UE2Actor src;
                UE2Actor b = Owner.Base;
                if (b != null && b.bMovable && !b.bWorldGeometry) src = b;
                else if (Owner.Owner != null && Owner.Physics == 10)
                {
                    src = Owner;
                    while (src.Owner != null && src.Physics == 10) src = src.Owner;   // PHYS_Trailer chain
                }
                else src = Owner;
                p.Velocity = new UEVector(F((double)src.Velocity.x + p.Velocity.x), F((double)src.Velocity.y + p.Velocity.y), F((double)src.Velocity.z + p.Velocity.z));
            }
            AllParticlesDead = false;
        }

        // Original: Engine.dll ?Initialize@UParticleEmitter@@UAEXH@Z [HP3 0x10468c20]
        public virtual void Initialize(int inMaxParticles)
        {
            int max = inMaxParticles;
            if (World.SoftwareRendering)
            {
                max = UE2Math.Ftol((double)inMaxParticles * LowScale);
                if (max < 1 && inMaxParticles != 0) max = 1;
            }
            Particles = new FParticle[max];   // FArray::Empty(200, 0); FArray::Add(max, 200)
            Reset();
            RealExtentMultiplier = ExtentMultiplier;
            RealMeshNormal = UE2Math.SafeNormal(MeshNormal);
            MaxActiveParticles = max;
            Initialized = true;
        }

        // THE EMITTER'S ACTOR AFTER A TRAVEL. Owner (+0x40c) and OuterEmitter (+0xa0) are the actor that ticked the emitter
        // last: AEmitter::Tick [HP3 0x10469050] writes both for every emitter of its list before it updates one, and the
        // actor's render writes Owner again. A class-default emitter object (a package's, shared by the actors that list it)
        // outlives the level, so after LoadMap the two still named an actor of the level left: in the original a pointer no
        // code reads before the next tick writes it; here the property kept that actor, and through it its whole level, in
        // memory. LevelLeft (UE2EmitterViews.Rehome, at the hand-over: no actor of the new level exists yet) writes None, as
        // Reset does for Owner. HPENGINE_TEST_LEVEL_POISON reports a read of either before it is written again.
        internal static void LevelLeft(UEObject o)
        {
            foreach (int k in new[] { K_Owner, K_OuterEmitter })
            {
                if (UEHp3View.Get(o, k) is not UEObject) continue;
                UEHp3View.Set(o, k, null);
                if (HP1.Core.UELevelRelease.Poison) s_left.GetOrCreateValue(o).Keys.Add(k);
            }
        }
        // the poison check's marks (weak: a mark must not keep an emitter object the linker purged)
        sealed class Left { public readonly HashSet<int> Keys = new(); }
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<UEObject, Left> s_left = new();
        UEObject Back(int k)
        {
            if (HP1.Core.UELevelRelease.Poison && s_left.TryGetValue(Obj, out Left l) && l.Keys.Contains(k))
                HP1.Core.UELevelRelease.Used("(the level left)", $"read of {Obj.OuterPath}.{Obj.GetProp("Name")} {(k == K_Owner ? "Owner" : "OuterEmitter")} before AEmitter::Tick wrote it");
            return UEHp3View.Get(Obj, k) as UEObject;
        }
        void SetBack(int k, UEObject v)
        {
            if (HP1.Core.UELevelRelease.Poison && s_left.TryGetValue(Obj, out Left l)) l.Keys.Remove(k);
            UEHp3View.Set(Obj, k, v);
        }

        // Original: Engine.dll ?Reset@UParticleEmitter@@UAEXXZ [HP3 0x10464540]
        // Clears Owner too ([this + 0x40c]); AEmitter::Tick sets it again before the next update.
        public virtual void Reset()
        {
            MsvcRandom rnd = Rnd;
            AllParticlesDead = false; WarmedUp = false;
            ActiveParticles = 0; ParticleIndex = 0; OtherIndex = 0;
            Owner = null;
            InitialDelay = F(UE2Math.GetRand(rnd, InitialDelayRange));
            TimeTillReset = F(UE2Math.GetRand(rnd, AutoResetTimeRange));
        }

        // Original: Engine.dll ?execTrigger@UParticleEmitter@@QAEXAAUFFrame@@QAX@Z [HP3 0x104641d0]
        public void Trigger()
        {
            if (TriggerDisabled) Disabled = !Disabled;
            if (ResetOnTrigger) Reset();
            CurrentSpawnOnTrigger = UE2Math.Ftol(CurrentSpawnOnTrigger + (double)F(UE2Math.GetRand(Rnd, SpawnOnTriggerRange)));
            if (CurrentSpawnOnTrigger != 0) { AllParticlesDead = false; Inactive = false; }
        }

        // Original: Engine.dll ?execSpawnParticle@UParticleEmitter@@QAEXAAUFFrame@@QAX@Z [HP3 0x104640c0]
        public void SpawnParticleNative(int amount) => DeferredParticles += amount;

        // Original: Engine.dll ?RenderParticles@UParticleEmitter@@UAEHPAVFDynamicActor@@PAVFLevelSceneNode@@PAV?$TList@PAVFDynamicLight@@@@PAVFRenderInterface@@@Z [HP3 0x10464780]
        // The part of rendering the simulation reads: drawing an emitter clears Inactive (see UE2Emitter.Tick).
        public void MarkRendered() => Inactive = false;

        // Branch counters for tools/hp3/emitter_judge.py (null in the game).
        public static Dictionary<string, long> Branches;
        protected static void B(string name) { if (Branches != null) { Branches.TryGetValue(name, out long n); Branches[name] = n + 1; } }
    }
}
