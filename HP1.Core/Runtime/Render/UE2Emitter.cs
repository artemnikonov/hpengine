// HP3 (UE2) AEmitter and the emitter subclasses with shipped instances, ported from the HP3 Engine.dll disassembly (D-93;
// stage notes (stage_emitter.md)). See UE2ParticleEmitter.cs.
//
// The simulation is TICK driven: AEmitter::Tick updates every enabled emitter each level tick. Rendering feeds back one
// bit: drawing an emitter clears Inactive (UParticleEmitter::RenderParticles [HP3 0x10464780]); Tick sets it again and
// counts InactiveTime, and an emitter not drawn for longer than SecondsBeforeInactive is no longer updated.
using System;
using System.Runtime.CompilerServices;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HP1.Core;

namespace HP1.UEScript.Render
{
    // The AActor fields the emitter bodies read.
    public class UE2Actor
    {
        public UEObject Obj;                     // the script object this view is over (null: the view keeps its fields)
        static readonly int K_Physics = UEHp3View.Key("Physics");
        static readonly int K_Owner = UEHp3View.Key("Owner");
        static readonly int K_Base = UEHp3View.Key("Base");
        static readonly int K_bDeleteMe = UEHp3View.Key("bDeleteMe");
        static readonly int K_bWorldGeometry = UEHp3View.Key("bWorldGeometry");
        static readonly int K_Location = UEHp3View.Key("Location");
        static readonly int K_Rotation = UEHp3View.Key("Rotation");
        static readonly int K_Velocity = UEHp3View.Key("Velocity");
        static readonly int K_PrePivot = UEHp3View.Key("PrePivot");
        static readonly int K_bMovable = UEHp3View.Key("bMovable");
        static readonly int K_Tag = UEHp3View.Key("Tag");
        static readonly int K_bUnlit = UEHp3View.Key("bUnlit");
        // UObject::GetFlags() != 0, the only use of the flags here. Bound to a level actor it holds: SpawnActor sets RF_Transactional
        // [HP3 SetFlags(1) at 0x1042f207] and the only ClearFlags(1) callers are SpawnViewActor after SetFlags(0x300000) and the
        // editor's ReconcileActors; a loaded actor keeps export flags & 0x67f01a5 | 0x1000200 [HP3 Core CreateExport], nonzero
        // for every classed export of the 34 shipped maps (stage2_level.md Part 17).
        bool _hasFlags; public bool HasObjectFlags { get => Obj is not null || _hasFlags; set => _hasFlags = value; }
        byte _Physics; public byte Physics { get => Obj is null ? _Physics : UEHp3View.B(Obj, K_Physics); set { if (Obj is null) _Physics = value; else UEHp3View.Set(Obj, K_Physics, (int)value); } }                      // 0x41
        UE2Actor _Owner; public UE2Actor Owner { get => Obj is null ? _Owner : UE2EmitterViews.Actor(UEHp3View.Get(Obj, K_Owner) as UEObject); set { if (Obj is null) _Owner = value; else UEHp3View.Set(Obj, K_Owner, UE2EmitterView.Obj(value)); } }                    // 0x48
        UE2Actor _Base; public UE2Actor Base { get => Obj is null ? _Base : UE2EmitterViews.Actor(UEHp3View.Get(Obj, K_Base) as UEObject); set { if (Obj is null) _Base = value; else UEHp3View.Set(Obj, K_Base, UE2EmitterView.Obj(value)); } }                     // 0x4c
        bool _bDeleteMe; public bool bDeleteMe { get => Obj is null ? _bDeleteMe : UEHp3View.Z(Obj, K_bDeleteMe); set { if (Obj is null) _bDeleteMe = value; else UEHp3View.Set(Obj, K_bDeleteMe, value); } }    // 0x70: 0x1000, 0x8000000
        bool _bWorldGeometry; public bool bWorldGeometry { get => Obj is null ? _bWorldGeometry : UEHp3View.Z(Obj, K_bWorldGeometry); set { if (Obj is null) _bWorldGeometry = value; else UEHp3View.Set(Obj, K_bWorldGeometry, value); } }
        UEVector _Location; public UEVector Location { get => Obj is null ? _Location : UEHp3View.V(Obj, K_Location); set { if (Obj is null) _Location = value; else UEHp3View.Set(Obj, K_Location, value); } }                 // 0x150
        UERotator _Rotation; public UERotator Rotation { get => Obj is null ? _Rotation : UEHp3View.R(Obj, K_Rotation); set { if (Obj is null) _Rotation = value; else UEHp3View.Set(Obj, K_Rotation, value); } }                // 0x15c
        UEVector _Velocity; public UEVector Velocity { get => Obj is null ? _Velocity : UEHp3View.V(Obj, K_Velocity); set { if (Obj is null) _Velocity = value; else UEHp3View.Set(Obj, K_Velocity, value); } }                 // 0x168
        UEVector _PrePivot; public UEVector PrePivot { get => Obj is null ? _PrePivot : UEHp3View.V(Obj, K_PrePivot); set { if (Obj is null) _PrePivot = value; else UEHp3View.Set(Obj, K_PrePivot, value); } }                 // 0x278
        bool _bMovable; public bool bMovable { get => Obj is null ? _bMovable : UEHp3View.Z(Obj, K_bMovable); set { if (Obj is null) _bMovable = value; else UEHp3View.Set(Obj, K_bMovable, value); } }                     // 0x2c0: 0x100
        bool _bUnlit; public bool bUnlit { get => Obj is null ? _bUnlit : UEHp3View.Z(Obj, K_bUnlit); set { if (Obj is null) _bUnlit = value; else UEHp3View.Set(Obj, K_bUnlit, value); } }                         // 0x2c0: 0x1
        string _Tag = "None"; public string Tag { get => Obj is null ? _Tag : UE2EmitterView.Name(Obj, K_Tag); set { if (Obj is null) _Tag = value; else UE2EmitterView.NotWritten<string>("Tag"); } }               // 0xc0 (FName: compared without case)
    }

    public class UE2Emitter : UE2Actor
    {
        static readonly int K_Emitters = UEHp3View.Key("Emitters");
        static readonly int K_AutoDestroy = UEHp3View.Key("AutoDestroy");
        static readonly int K_AutoReset = UEHp3View.Key("AutoReset");
        static readonly int K_DisableFogging = UEHp3View.Key("DisableFogging");
        static readonly int K_GlobalOffsetRange = UEHp3View.Key("GlobalOffsetRange");
        static readonly int K_TimeTillResetRange = UEHp3View.Key("TimeTillResetRange");
        static readonly int K_Initialized = UEHp3View.Key("Initialized");
        static readonly int K_GlobalOffset = UEHp3View.Key("GlobalOffset");
        static readonly int K_TimeTillReset = UEHp3View.Key("TimeTillReset");
        static readonly int K_UseParticleProjectors = UEHp3View.Key("UseParticleProjectors");
        static readonly int K_fTimeToFill = UEHp3View.Key("fTimeToFill");
        static readonly int K_fTimeSoFar = UEHp3View.Key("fTimeSoFar");
        static readonly int K_bAddOverTime = UEHp3View.Key("bAddOverTime");
        static readonly int K_bDeleteOverTime = UEHp3View.Key("bDeleteOverTime");
        UE2EmitterList _Emitters;   // 0x3f8
        public UE2EmitterList Emitters => _Emitters ??= new UE2EmitterList(this);
        bool _AutoDestroy; public bool AutoDestroy { get => Obj is null ? _AutoDestroy : UEHp3View.Z(Obj, K_AutoDestroy); set { if (Obj is null) _AutoDestroy = value; else UEHp3View.Set(Obj, K_AutoDestroy, value); } }  // 0x404
        bool _AutoReset; public bool AutoReset { get => Obj is null ? _AutoReset : UEHp3View.Z(Obj, K_AutoReset); set { if (Obj is null) _AutoReset = value; else UEHp3View.Set(Obj, K_AutoReset, value); } }
        bool _DisableFogging; public bool DisableFogging { get => Obj is null ? _DisableFogging : UEHp3View.Z(Obj, K_DisableFogging); set { if (Obj is null) _DisableFogging = value; else UEHp3View.Set(Obj, K_DisableFogging, value); } }
        FRangeVector _GlobalOffsetRange; public FRangeVector GlobalOffsetRange { get => Obj is null ? _GlobalOffsetRange : UE2EmitterView.RangeVector(Obj, K_GlobalOffsetRange); set { if (Obj is null) _GlobalOffsetRange = value; else UE2EmitterView.NotWritten<FRangeVector>("GlobalOffsetRange"); } }               // 0x408
        FRange _TimeTillResetRange; public FRange TimeTillResetRange { get => Obj is null ? _TimeTillResetRange : UE2EmitterView.Range(Obj, K_TimeTillResetRange); set { if (Obj is null) _TimeTillResetRange = value; else UE2EmitterView.NotWritten<FRange>("TimeTillResetRange"); } }                    // 0x420
        int _Initialized; public int Initialized { get => Obj is null ? _Initialized : UEHp3View.I(Obj, K_Initialized); set { if (Obj is null) _Initialized = value; else UEHp3View.Set(Obj, K_Initialized, value); } }                              // 0x428
        public FBox BoundingBox;                             // 0x42c
        UEVector _GlobalOffset; public UEVector GlobalOffset { get => Obj is null ? _GlobalOffset : UEHp3View.V(Obj, K_GlobalOffset); set { if (Obj is null) _GlobalOffset = value; else UEHp3View.Set(Obj, K_GlobalOffset, value); } }                        // 0x454
        float _TimeTillReset; public float TimeTillReset { get => Obj is null ? _TimeTillReset : UEHp3View.F(Obj, K_TimeTillReset); set { if (Obj is null) _TimeTillReset = value; else UEHp3View.Set(Obj, K_TimeTillReset, value); } }                          // 0x460
        bool _UseParticleProjectors; public bool UseParticleProjectors { get => Obj is null ? _UseParticleProjectors : UEHp3View.Z(Obj, K_UseParticleProjectors); set { if (Obj is null) _UseParticleProjectors = value; else UEHp3View.Set(Obj, K_UseParticleProjectors, value); } }                   // 0x464
        float _fTimeToFill; public float fTimeToFill { get => Obj is null ? _fTimeToFill : UEHp3View.F(Obj, K_fTimeToFill); set { if (Obj is null) _fTimeToFill = value; else UEHp3View.Set(Obj, K_fTimeToFill, value); } }                // 0x480, 0x484 (KnowWonder)
        float _fTimeSoFar; public float fTimeSoFar { get => Obj is null ? _fTimeSoFar : UEHp3View.F(Obj, K_fTimeSoFar); set { if (Obj is null) _fTimeSoFar = value; else UEHp3View.Set(Obj, K_fTimeSoFar, value); } }
        bool _bAddOverTime; public bool bAddOverTime { get => Obj is null ? _bAddOverTime : UEHp3View.Z(Obj, K_bAddOverTime); set { if (Obj is null) _bAddOverTime = value; else UEHp3View.Set(Obj, K_bAddOverTime, value); } }           // 0x488
        bool _bDeleteOverTime; public bool bDeleteOverTime { get => Obj is null ? _bDeleteOverTime : UEHp3View.Z(Obj, K_bDeleteOverTime); set { if (Obj is null) _bDeleteOverTime = value; else UEHp3View.Set(Obj, K_bDeleteOverTime, value); } }
        public IUE2EmitterWorld World;

        static float F(double d) => (float)d;

        public UE2ParticleMaterial ParticleMaterial;          // 0x468 (constructed by Initialize; written by the emitters' RenderParticles)

        // Original: Engine.dll ?Initialize@AEmitter@@UAEXXZ [HP3 0x10469c80]
        public void Initialize()
        {
            if (Initialized != 0) return;
            ParticleMaterial = new UE2ParticleMaterial();     // StaticConstructObject(UParticleMaterial, transient package)
            GlobalOffset = UE2Math.GetRand(World.Rand, GlobalOffsetRange);
            TimeTillReset = F(UE2Math.GetRand(World.Rand, TimeTillResetRange));
            Initialized = 1;
            BoundingBox = UE2Math.BoxInit();
        }

        // Original: Engine.dll ?Kill@AEmitter@@UAEXXZ [HP3 0x10468f70]
        public void Kill()
        {
            foreach (UE2ParticleEmitter e in Emitters)
            {
                if (e == null) continue;
                e.RespawnDeadParticles = false; e.InitialParticlesPerSecond = 0; e.ParticlesPerSecond = 0;
                e.AutoReset = false; e.AutoDestroy = false; e.KillPending = 1; e.SkeletalMeshActor = null;
            }
            AutoReset = false; AutoDestroy = true;
        }

        // Original: Engine.dll ?Tick@AEmitter@@UAEHMW4ELevelTick@@@Z [HP3 0x10469050]
        // After AActor::Tick returned non-zero (the caller's part). tickType: ELevelTick (1 = LEVELTICK_ViewportsOnly).
        // Returns false when the actor destroyed itself.
        public bool Tick(float dt, int tickType)
        {
            if (Initialized == 0) Initialize();
            if (bDeleteMe) return true;
            if (tickType == 1 && !World.IsEditor) return true;
            BoundingBox = UE2Math.BoxInit();
            UseParticleProjectors = false;
            fTimeSoFar = F((double)dt + fTimeSoFar);
            bool allDead = true, noneEnabled = true, anyForces = false;
            for (int i = 0; i < Emitters.Count; i++)
            {
                UE2ParticleEmitter e = Emitters[i];
                if (e == null || e.Disabled) continue;
                UseParticleProjectors |= e.AcceptsProjectors;
                noneEnabled = false;
                e.Env = World;
                if (!e.Initialized) e.Initialize(e.MaxParticles);
                e.Owner = this; e.OuterEmitter = this;
                e.RealDisableFogging = e.DisableFogging || DisableFogging;
                if (e.InitialDelay != 0)
                {
                    double left = (double)e.InitialDelay - dt;
                    e.InitialDelay = F(left);
                    if (left > 0) { B("tick initial delay"); allDead = false; continue; }
                    e.InitialDelay = 0;
                }
                e.GlobalOffset = GlobalOffset;
                if (!e.WarmedUp && e.WarmupTicksPerSecond != 0 && e.RelativeWarmupTime != 0)
                {
                    B("tick warmup");
                    float warm = F(UE2Math.GetCenter(e.LifetimeRange) * e.RelativeWarmupTime);
                    float step = F(1.0 / e.WarmupTicksPerSecond);
                    for (int n = 0; n < UE2Math.Ftol((double)warm * e.WarmupTicksPerSecond); n++) e.UpdateParticles(step);
                    e.WarmedUp = true;
                }
                if (!e.AllParticlesDead)
                {
                    e.InactiveTime = e.Inactive ? F((double)dt + e.InactiveTime) : 0f;
                    // `fcomp; test ah,0x41; je skip`: skipped only when InactiveTime > SecondsBeforeInactive
                    if (e.SecondsBeforeInactive == 0 || !(e.InactiveTime > e.SecondsBeforeInactive))
                    {
                        B("tick update");
                        e.UpdateParticles(dt);
                    }
                    else B("tick inactive skip");
                    e.Inactive = true;
                    anyForces |= e.UseActorForces;
                    allDead = false;
                    if (e.UseActorForces)
                        throw new UE2EmitterStop("UseActorForces: UParticleEmitter::HandleActorForce over Touching [HP3 0x10469368] and the collision cylinder from the bounding box [HP3 0x10469482]");
                }
                else if (e.AutoReset && !AutoReset)
                {
                    double left = (double)e.TimeTillReset - dt;
                    if (left > 0) e.TimeTillReset = F(left);
                    else
                    {
                        B("tick emitter auto reset");
                        e.TimeTillReset = F(UE2Math.GetRand(World.Rand, e.AutoResetTimeRange));
                        e.Reset();
                    }
                }
                else if (e.AutoDestroy && !AutoDestroy) { B("tick emitter auto destroy"); e.Disabled = true; }
                BoundingBox = UE2Math.Add(BoundingBox, e.BoundingBox);
            }
            if (anyForces) { }   // unreachable: the stop above
            if (!World.IsEditor && allDead && !noneEnabled && Emitters.Count != 0 && AutoDestroy)
            {
                B("tick actor auto destroy");
                World.DestroyActor(this);
                return false;
            }
            if (allDead && AutoReset && !AutoDestroy)
            {
                double left = (double)TimeTillReset - dt;
                if (left > 0) TimeTillReset = F(left);
                else
                {
                    B("tick actor auto reset");
                    GlobalOffset = UE2Math.GetRand(World.Rand, GlobalOffsetRange);
                    TimeTillReset = F(UE2Math.GetRand(World.Rand, TimeTillResetRange));
                    foreach (UE2ParticleEmitter e in Emitters) if (e != null) { e.Env = World; e.Reset(); }
                }
            }
            if (Obj is not null) UE2RenderRevision.Clear(Obj);   // AActor::ClearRenderData [thunk 0x10301280, call at 0x104696be]
            return true;
        }

        static void B(string name) { if (UE2ParticleEmitter.Branches != null) { UE2ParticleEmitter.Branches.TryGetValue(name, out long n); UE2ParticleEmitter.Branches[name] = n + 1; } }
    }

    public class UE2SpriteEmitter : UE2ParticleEmitter
    {
        static readonly int K_UseDirectionAs = UEHp3View.Key("UseDirectionAs");
        static readonly int K_ProjectionNormal = UEHp3View.Key("ProjectionNormal");
        static readonly int K_RealProjectionNormal = UEHp3View.Key("RealProjectionNormal");
        byte _UseDirectionAs; public byte UseDirectionAs { get => Obj is null ? _UseDirectionAs : UEHp3View.B(Obj, K_UseDirectionAs); set { if (Obj is null) _UseDirectionAs = value; else UEHp3View.Set(Obj, K_UseDirectionAs, (int)value); } }              // 0x4b0
        UEVector _ProjectionNormal; public UEVector ProjectionNormal { get => Obj is null ? _ProjectionNormal : UEHp3View.V(Obj, K_ProjectionNormal); set { if (Obj is null) _ProjectionNormal = value; else UEHp3View.Set(Obj, K_ProjectionNormal, value); } }        // 0x4b4
        UEVector _RealProjectionNormal; public UEVector RealProjectionNormal { get => Obj is null ? _RealProjectionNormal : UEHp3View.V(Obj, K_RealProjectionNormal); set { if (Obj is null) _RealProjectionNormal = value; else UEHp3View.Set(Obj, K_RealProjectionNormal, value); } }    // 0x4c0

        // Original: Engine.dll ?Initialize@USpriteEmitter@@UAEXH@Z [HP3 0x10503a60]
        public override void Initialize(int inMaxParticles)
        {
            base.Initialize(inMaxParticles);
            RealProjectionNormal = UE2Math.SafeNormal(ProjectionNormal);
            UniformSize = UniformSize || UseDirectionAs == 0;
        }

        // Original: Engine.dll ?UpdateParticles@USpriteEmitter@@UAEHM@Z [HP3 0x10503c40]
        public override int UpdateParticles(float dt)
        {
            int n = base.UpdateParticles(dt);
            float s;
            if (UniformSize) s = UE2Math.GetMax(StartSizeRange.X);
            else
            {
                float y = UE2Math.GetMax(StartSizeRange.Y), x = UE2Math.GetMax(StartSizeRange.X);
                s = x >= y ? x : y;   // `fcom y; test ah,1; je keep x`
            }
            BoundingBox = UE2Math.ExpandBy(BoundingBox, (float)((double)s * MaxSizeScale));
            return n;
        }
    }

    public class UE2MeshEmitter : UE2ParticleEmitter
    {
        static readonly int K_StaticMesh = UEHp3View.Key("StaticMesh");
        static readonly int K_UseMeshBlendMode = UEHp3View.Key("UseMeshBlendMode");
        static readonly int K_RenderTwoSided = UEHp3View.Key("RenderTwoSided");
        static readonly int K_UseParticleColor = UEHp3View.Key("UseParticleColor");
        static readonly int K_MeshExtent = UEHp3View.Key("MeshExtent");
        IUE2EmitterMesh _StaticMesh; public IUE2EmitterMesh StaticMesh { get => Obj is null ? _StaticMesh : UE2EmitterView.Mesh(Obj, K_StaticMesh); set { if (Obj is null) _StaticMesh = value; else UE2EmitterView.NotWritten<IUE2EmitterMesh>("StaticMesh"); } }       // 0x4b0
        bool _UseMeshBlendMode; public bool UseMeshBlendMode { get => Obj is null ? _UseMeshBlendMode : UEHp3View.Z(Obj, K_UseMeshBlendMode); set { if (Obj is null) _UseMeshBlendMode = value; else UEHp3View.Set(Obj, K_UseMeshBlendMode, value); } }   // 0x4b4
        bool _RenderTwoSided; public bool RenderTwoSided { get => Obj is null ? _RenderTwoSided : UEHp3View.Z(Obj, K_RenderTwoSided); set { if (Obj is null) _RenderTwoSided = value; else UEHp3View.Set(Obj, K_RenderTwoSided, value); } }
        bool _UseParticleColor; public bool UseParticleColor { get => Obj is null ? _UseParticleColor : UEHp3View.Z(Obj, K_UseParticleColor); set { if (Obj is null) _UseParticleColor = value; else UEHp3View.Set(Obj, K_UseParticleColor, value); } }
        UEVector _MeshExtent; public UEVector MeshExtent { get => Obj is null ? _MeshExtent : UEHp3View.V(Obj, K_MeshExtent); set { if (Obj is null) _MeshExtent = value; else UEHp3View.Set(Obj, K_MeshExtent, value); } }              // 0x4b8

        // Original: Engine.dll ?Initialize@UMeshEmitter@@UAEXH@Z [HP3 0x10446a10]
        public override void Initialize(int inMaxParticles)
        {
            base.Initialize(inMaxParticles);
            if (StaticMesh != null)
            {
                FBox b = StaticMesh.BoundingBox;
                // per axis `fcomp; test ah,1; jne keep Max`: Min < Max or unordered -> Max
                var ext = new UEVector(b.Min.x >= b.Max.x ? b.Min.x : b.Max.x, b.Min.y >= b.Max.y ? b.Min.y : b.Max.y, b.Min.z >= b.Max.z ? b.Min.z : b.Max.z);
                UEVector c = UE2Math.GetCenter(b);
                MeshExtent = new UEVector((float)((double)ext.x - c.x), (float)((double)ext.y - c.y), (float)((double)ext.z - c.z));
            }
            RealExtentMultiplier = new UEVector((float)((double)MeshExtent.x * ExtentMultiplier.x), (float)((double)MeshExtent.y * ExtentMultiplier.y), (float)((double)MeshExtent.z * ExtentMultiplier.z));
        }

        // Original: Engine.dll ?UpdateParticles@UMeshEmitter@@UAEHM@Z [HP3 0x10446c10]
        public override int UpdateParticles(float dt)
        {
            int n = base.UpdateParticles(dt);
            float s;
            if (UniformSize) s = UE2Math.GetMax(StartSizeRange.X);
            else
            {
                float z = UE2Math.GetMax(StartSizeRange.Z), y = UE2Math.GetMax(StartSizeRange.Y), x = UE2Math.GetMax(StartSizeRange.X);
                s = x >= y ? x : y;
                s = s >= z ? s : z;
            }
            float k = (float)((double)s * MaxSizeScale);
            float e = MeshExtent.x < MeshExtent.y || float.IsNaN(MeshExtent.x) || float.IsNaN(MeshExtent.y) ? MeshExtent.y : MeshExtent.x;   // `test ah,1; jne keep y`
            e = e >= MeshExtent.z ? e : MeshExtent.z;
            double w = (double)e * k;
            BoundingBox = UE2Math.ExpandBy(BoundingBox, (float)(w + w));
            if (Owner != null) BoundingBox = UE2Math.ExpandBy(BoundingBox, (float)(UE2Math.Size(Owner.PrePivot) * k));
            return n;
        }
    }

    public struct ParticleSparkData { public float TimeBeforeVisible, TimeBetweenSegments; public UEVector StartLocation, StartVelocity; }   // 0x20

    public class UE2SparkEmitter : UE2ParticleEmitter
    {
        static readonly int K_LineSegmentsRange = UEHp3View.Key("LineSegmentsRange");
        static readonly int K_TimeBeforeVisibleRange = UEHp3View.Key("TimeBeforeVisibleRange");
        static readonly int K_TimeBetweenSegmentsRange = UEHp3View.Key("TimeBetweenSegmentsRange");
        static readonly int K_NumSegments = UEHp3View.Key("NumSegments");
        static readonly int K_VerticesPerParticle = UEHp3View.Key("VerticesPerParticle");
        static readonly int K_IndicesPerParticle = UEHp3View.Key("IndicesPerParticle");
        static readonly int K_PrimitivesPerParticle = UEHp3View.Key("PrimitivesPerParticle");
        FRange _LineSegmentsRange; public FRange LineSegmentsRange { get => Obj is null ? _LineSegmentsRange : UE2EmitterView.Range(Obj, K_LineSegmentsRange); set { if (Obj is null) _LineSegmentsRange = value; else UE2EmitterView.NotWritten<FRange>("LineSegmentsRange"); } }          // 0x4b0
        FRange _TimeBeforeVisibleRange; public FRange TimeBeforeVisibleRange { get => Obj is null ? _TimeBeforeVisibleRange : UE2EmitterView.Range(Obj, K_TimeBeforeVisibleRange); set { if (Obj is null) _TimeBeforeVisibleRange = value; else UE2EmitterView.NotWritten<FRange>("TimeBeforeVisibleRange"); } }     // 0x4b8
        FRange _TimeBetweenSegmentsRange; public FRange TimeBetweenSegmentsRange { get => Obj is null ? _TimeBetweenSegmentsRange : UE2EmitterView.Range(Obj, K_TimeBetweenSegmentsRange); set { if (Obj is null) _TimeBetweenSegmentsRange = value; else UE2EmitterView.NotWritten<FRange>("TimeBetweenSegmentsRange"); } }   // 0x4c0
        public ParticleSparkData[] SparkData = Array.Empty<ParticleSparkData>();   // 0x4c8
        int _NumSegments; public int NumSegments { get => Obj is null ? _NumSegments : UEHp3View.I(Obj, K_NumSegments); set { if (Obj is null) _NumSegments = value; else UEHp3View.Set(Obj, K_NumSegments, value); } }   // 0x4dc..0x4e8
        int _VerticesPerParticle; public int VerticesPerParticle { get => Obj is null ? _VerticesPerParticle : UEHp3View.I(Obj, K_VerticesPerParticle); set { if (Obj is null) _VerticesPerParticle = value; else UEHp3View.Set(Obj, K_VerticesPerParticle, value); } }
        int _IndicesPerParticle; public int IndicesPerParticle { get => Obj is null ? _IndicesPerParticle : UEHp3View.I(Obj, K_IndicesPerParticle); set { if (Obj is null) _IndicesPerParticle = value; else UEHp3View.Set(Obj, K_IndicesPerParticle, value); } }
        int _PrimitivesPerParticle; public int PrimitivesPerParticle { get => Obj is null ? _PrimitivesPerParticle : UEHp3View.I(Obj, K_PrimitivesPerParticle); set { if (Obj is null) _PrimitivesPerParticle = value; else UEHp3View.Set(Obj, K_PrimitivesPerParticle, value); } }

        // Original: Engine.dll ?Initialize@USparkEmitter@@UAEXH@Z [HP3 0x10502ae0]
        public override void Initialize(int inMaxParticles)
        {
            base.Initialize(inMaxParticles);
            float m = UE2Math.GetMax(LineSegmentsRange);
            // `fld 2.0f [0x1066a2d0]; fcomp max; test ah,1; jne keep max`: 2 < max or unordered -> max, else 2
            NumSegments = UE2Math.Ftol(2f < m || float.IsNaN(m) ? m : 2f);
            VerticesPerParticle = IndicesPerParticle = NumSegments + NumSegments;
            PrimitivesPerParticle = NumSegments;
            // SparkData.Add(InMaxParticles) (FArray::Add, element 0x20): appended on every call, not cleared
            Array.Resize(ref SparkData, SparkData.Length + inMaxParticles);
        }

        // Original: Engine.dll ?SpawnParticle@USparkEmitter@@UAEXHMHHABVFVector@@@Z [HP3 0x10502cb0]
        public override void SpawnParticle(int index, float spawnTime, int flags, int spawnFlags, in UEVector localOffset)
        {
            base.SpawnParticle(index, spawnTime, flags, spawnFlags, localOffset);
            B("spark spawn");
            ref ParticleSparkData d = ref SparkData[index];
            d.TimeBeforeVisible = (float)UE2Math.GetRand(Rnd, TimeBeforeVisibleRange);
            d.TimeBetweenSegments = (float)UE2Math.GetRand(Rnd, TimeBetweenSegmentsRange);
            d.StartLocation = Particles[index].Location;
            d.StartVelocity = Particles[index].Velocity;
        }

        // Original: Engine.dll ?UpdateParticles@USparkEmitter@@UAEHM@Z [HP3 0x105029b0]
        public override int UpdateParticles(float dt)
        {
            int n = base.UpdateParticles(dt);
            BoundingBox = UE2Math.ExpandBy(BoundingBox, MaxSizeScale);
            return n;
        }
    }

    public struct ParticleBeamEndPoint { public string ActorTag; public FRangeVector Offset; public float Weight; }   // 0x20: +0, +4, +0x1c
    public struct BeamHFPoint { public UEVector Location; public float V; }   // 0x10

    public class UE2BeamEmitter : UE2ParticleEmitter
    {
        static readonly int K_BeamDistanceRange = UEHp3View.Key("BeamDistanceRange");
        static readonly int K_BeamEndPoints = UEHp3View.Key("BeamEndPoints");
        static readonly int K_DetermineEndPointBy = UEHp3View.Key("DetermineEndPointBy");
        static readonly int K_RotatingSheets = UEHp3View.Key("RotatingSheets");
        static readonly int K_TriggerEndpoint = UEHp3View.Key("TriggerEndpoint");
        static readonly int K_LowFrequencyNoiseRange = UEHp3View.Key("LowFrequencyNoiseRange");
        static readonly int K_LowFrequencyPoints = UEHp3View.Key("LowFrequencyPoints");
        static readonly int K_HighFrequencyNoiseRange = UEHp3View.Key("HighFrequencyNoiseRange");
        static readonly int K_HighFrequencyPoints = UEHp3View.Key("HighFrequencyPoints");
        static readonly int K_UseHighFrequencyScale = UEHp3View.Key("UseHighFrequencyScale");
        static readonly int K_UseLowFrequencyScale = UEHp3View.Key("UseLowFrequencyScale");
        static readonly int K_NoiseDeterminesEndPoint = UEHp3View.Key("NoiseDeterminesEndPoint");
        static readonly int K_UseBranching = UEHp3View.Key("UseBranching");
        static readonly int K_BranchProbability = UEHp3View.Key("BranchProbability");
        static readonly int K_BranchHFPointsRange = UEHp3View.Key("BranchHFPointsRange");
        static readonly int K_BranchEmitter = UEHp3View.Key("BranchEmitter");
        static readonly int K_BranchSpawnAmountRange = UEHp3View.Key("BranchSpawnAmountRange");
        static readonly int K_LinkupLifetime = UEHp3View.Key("LinkupLifetime");
        static readonly int K_SheetsUsed = UEHp3View.Key("SheetsUsed");
        static readonly int K_VerticesPerParticle = UEHp3View.Key("VerticesPerParticle");
        static readonly int K_IndicesPerParticle = UEHp3View.Key("IndicesPerParticle");
        static readonly int K_PrimitivesPerParticle = UEHp3View.Key("PrimitivesPerParticle");
        static readonly int K_BeamValueSum = UEHp3View.Key("BeamValueSum");
        static readonly int K_TimeSinceLastDynamicNoise = UEHp3View.Key("TimeSinceLastDynamicNoise");
        static readonly int K_BeamTextureUScale = UEHp3View.Key("BeamTextureUScale");
        static readonly int K_BeamTextureVScale = UEHp3View.Key("BeamTextureVScale");
        static readonly int K_DynamicHFNoiseRange = UEHp3View.Key("DynamicHFNoiseRange");
        static readonly int K_DynamicHFNoisePointsRange = UEHp3View.Key("DynamicHFNoisePointsRange");
        static readonly int K_DynamicTimeBetweenNoiseRange = UEHp3View.Key("DynamicTimeBetweenNoiseRange");
        FRange _BeamDistanceRange; public FRange BeamDistanceRange { get => Obj is null ? _BeamDistanceRange : UE2EmitterView.Range(Obj, K_BeamDistanceRange); set { if (Obj is null) _BeamDistanceRange = value; else UE2EmitterView.NotWritten<FRange>("BeamDistanceRange"); } }                      // 0x4b0
        List<ParticleBeamEndPoint> _BeamEndPoints = new(); public List<ParticleBeamEndPoint> BeamEndPoints { get => Obj is null ? _BeamEndPoints : UE2EmitterLoader.TickList<ParticleBeamEndPoint>(Obj, K_BeamEndPoints); set { if (Obj is null) _BeamEndPoints = value; else UE2EmitterView.NotWritten<List<ParticleBeamEndPoint>>("BeamEndPoints"); } }   // 0x4b8
        byte _DetermineEndPointBy; public byte DetermineEndPointBy { get => Obj is null ? _DetermineEndPointBy : UEHp3View.B(Obj, K_DetermineEndPointBy); set { if (Obj is null) _DetermineEndPointBy = value; else UEHp3View.Set(Obj, K_DetermineEndPointBy, (int)value); } }                      // 0x4c4  0 velocity, 1 distance, 2 offset, 3 actor, 4 trace offset, 5 absolute offset
        // read by the frame output only (UE2BeamRender)
        float _BeamTextureUScale; public float BeamTextureUScale { get => Obj is null ? _BeamTextureUScale : UEHp3View.F(Obj, K_BeamTextureUScale); set { if (Obj is null) _BeamTextureUScale = value; else UEHp3View.Set(Obj, K_BeamTextureUScale, value); } }   // 0x4c8
        float _BeamTextureVScale; public float BeamTextureVScale { get => Obj is null ? _BeamTextureVScale : UEHp3View.F(Obj, K_BeamTextureVScale); set { if (Obj is null) _BeamTextureVScale = value; else UEHp3View.Set(Obj, K_BeamTextureVScale, value); } }   // 0x4cc
        FRangeVector _DynamicHFNoiseRange; public FRangeVector DynamicHFNoiseRange { get => Obj is null ? _DynamicHFNoiseRange : UE2EmitterView.RangeVector(Obj, K_DynamicHFNoiseRange); set { if (Obj is null) _DynamicHFNoiseRange = value; else UE2EmitterView.NotWritten<FRangeVector>("DynamicHFNoiseRange"); } }   // 0x534
        FRange _DynamicHFNoisePointsRange; public FRange DynamicHFNoisePointsRange { get => Obj is null ? _DynamicHFNoisePointsRange : UE2EmitterView.Range(Obj, K_DynamicHFNoisePointsRange); set { if (Obj is null) _DynamicHFNoisePointsRange = value; else UE2EmitterView.NotWritten<FRange>("DynamicHFNoisePointsRange"); } }   // 0x54c
        FRange _DynamicTimeBetweenNoiseRange; public FRange DynamicTimeBetweenNoiseRange { get => Obj is null ? _DynamicTimeBetweenNoiseRange : UE2EmitterView.Range(Obj, K_DynamicTimeBetweenNoiseRange); set { if (Obj is null) _DynamicTimeBetweenNoiseRange = value; else UE2EmitterView.NotWritten<FRange>("DynamicTimeBetweenNoiseRange"); } }   // 0x554
        int _RotatingSheets; public int RotatingSheets { get => Obj is null ? _RotatingSheets : UEHp3View.I(Obj, K_RotatingSheets); set { if (Obj is null) _RotatingSheets = value; else UEHp3View.Set(Obj, K_RotatingSheets, value); } }                            // 0x4d0
        bool _TriggerEndpoint; public bool TriggerEndpoint { get => Obj is null ? _TriggerEndpoint : UEHp3View.Z(Obj, K_TriggerEndpoint); set { if (Obj is null) _TriggerEndpoint = value; else UEHp3View.Set(Obj, K_TriggerEndpoint, value); } }                          // 0x4d4
        FRangeVector _LowFrequencyNoiseRange; public FRangeVector LowFrequencyNoiseRange { get => Obj is null ? _LowFrequencyNoiseRange : UE2EmitterView.RangeVector(Obj, K_LowFrequencyNoiseRange); set { if (Obj is null) _LowFrequencyNoiseRange = value; else UE2EmitterView.NotWritten<FRangeVector>("LowFrequencyNoiseRange"); } }           // 0x4d8
        int _LowFrequencyPoints; public int LowFrequencyPoints { get => Obj is null ? _LowFrequencyPoints : UEHp3View.I(Obj, K_LowFrequencyPoints); set { if (Obj is null) _LowFrequencyPoints = value; else UEHp3View.Set(Obj, K_LowFrequencyPoints, value); } }                        // 0x4f0
        FRangeVector _HighFrequencyNoiseRange; public FRangeVector HighFrequencyNoiseRange { get => Obj is null ? _HighFrequencyNoiseRange : UE2EmitterView.RangeVector(Obj, K_HighFrequencyNoiseRange); set { if (Obj is null) _HighFrequencyNoiseRange = value; else UE2EmitterView.NotWritten<FRangeVector>("HighFrequencyNoiseRange"); } }          // 0x4f4
        int _HighFrequencyPoints; public int HighFrequencyPoints { get => Obj is null ? _HighFrequencyPoints : UEHp3View.I(Obj, K_HighFrequencyPoints); set { if (Obj is null) _HighFrequencyPoints = value; else UEHp3View.Set(Obj, K_HighFrequencyPoints, value); } }                       // 0x50c
        bool _UseHighFrequencyScale; public bool UseHighFrequencyScale { get => Obj is null ? _UseHighFrequencyScale : UEHp3View.Z(Obj, K_UseHighFrequencyScale); set { if (Obj is null) _UseHighFrequencyScale = value; else UEHp3View.Set(Obj, K_UseHighFrequencyScale, value); } }   // 0x530
        bool _UseLowFrequencyScale; public bool UseLowFrequencyScale { get => Obj is null ? _UseLowFrequencyScale : UEHp3View.Z(Obj, K_UseLowFrequencyScale); set { if (Obj is null) _UseLowFrequencyScale = value; else UEHp3View.Set(Obj, K_UseLowFrequencyScale, value); } }
        bool _NoiseDeterminesEndPoint; public bool NoiseDeterminesEndPoint { get => Obj is null ? _NoiseDeterminesEndPoint : UEHp3View.Z(Obj, K_NoiseDeterminesEndPoint); set { if (Obj is null) _NoiseDeterminesEndPoint = value; else UEHp3View.Set(Obj, K_NoiseDeterminesEndPoint, value); } }
        bool _UseBranching; public bool UseBranching { get => Obj is null ? _UseBranching : UEHp3View.Z(Obj, K_UseBranching); set { if (Obj is null) _UseBranching = value; else UEHp3View.Set(Obj, K_UseBranching, value); } }                             // 0x55c
        FRange _BranchProbability; public FRange BranchProbability { get => Obj is null ? _BranchProbability : UE2EmitterView.Range(Obj, K_BranchProbability); set { if (Obj is null) _BranchProbability = value; else UE2EmitterView.NotWritten<FRange>("BranchProbability"); } }                      // 0x560
        FRange _BranchHFPointsRange; public FRange BranchHFPointsRange { get => Obj is null ? _BranchHFPointsRange : UE2EmitterView.Range(Obj, K_BranchHFPointsRange); set { if (Obj is null) _BranchHFPointsRange = value; else UE2EmitterView.NotWritten<FRange>("BranchHFPointsRange"); } }                    // 0x568
        int _BranchEmitter; public int BranchEmitter { get => Obj is null ? _BranchEmitter : UEHp3View.I(Obj, K_BranchEmitter); set { if (Obj is null) _BranchEmitter = value; else UEHp3View.Set(Obj, K_BranchEmitter, value); } }                             // 0x570
        FRange _BranchSpawnAmountRange; public FRange BranchSpawnAmountRange { get => Obj is null ? _BranchSpawnAmountRange : UE2EmitterView.Range(Obj, K_BranchSpawnAmountRange); set { if (Obj is null) _BranchSpawnAmountRange = value; else UE2EmitterView.NotWritten<FRange>("BranchSpawnAmountRange"); } }                 // 0x574
        bool _LinkupLifetime; public bool LinkupLifetime { get => Obj is null ? _LinkupLifetime : UEHp3View.Z(Obj, K_LinkupLifetime); set { if (Obj is null) _LinkupLifetime = value; else UEHp3View.Set(Obj, K_LinkupLifetime, value); } }                           // 0x57c
        int _SheetsUsed; public int SheetsUsed { get => Obj is null ? _SheetsUsed : UEHp3View.I(Obj, K_SheetsUsed); set { if (Obj is null) _SheetsUsed = value; else UEHp3View.Set(Obj, K_SheetsUsed, value); } }   // 0x580..0x58c
        int _VerticesPerParticle; public int VerticesPerParticle { get => Obj is null ? _VerticesPerParticle : UEHp3View.I(Obj, K_VerticesPerParticle); set { if (Obj is null) _VerticesPerParticle = value; else UEHp3View.Set(Obj, K_VerticesPerParticle, value); } }
        int _IndicesPerParticle; public int IndicesPerParticle { get => Obj is null ? _IndicesPerParticle : UEHp3View.I(Obj, K_IndicesPerParticle); set { if (Obj is null) _IndicesPerParticle = value; else UEHp3View.Set(Obj, K_IndicesPerParticle, value); } }
        int _PrimitivesPerParticle; public int PrimitivesPerParticle { get => Obj is null ? _PrimitivesPerParticle : UEHp3View.I(Obj, K_PrimitivesPerParticle); set { if (Obj is null) _PrimitivesPerParticle = value; else UEHp3View.Set(Obj, K_PrimitivesPerParticle, value); } }
        float _BeamValueSum; public float BeamValueSum { get => Obj is null ? _BeamValueSum : UEHp3View.F(Obj, K_BeamValueSum); set { if (Obj is null) _BeamValueSum = value; else UEHp3View.Set(Obj, K_BeamValueSum, value); } }                            // 0x590
        public BeamHFPoint[] HFPoints = Array.Empty<BeamHFPoint>();   // 0x594
        public UEVector[] LFPoints = Array.Empty<UEVector>();          // 0x5a0
        public UE2Actor[] HitActors = Array.Empty<UE2Actor>();         // 0x5ac
        float _TimeSinceLastDynamicNoise; public float TimeSinceLastDynamicNoise { get => Obj is null ? _TimeSinceLastDynamicNoise : UEHp3View.F(Obj, K_TimeSinceLastDynamicNoise); set { if (Obj is null) _TimeSinceLastDynamicNoise = value; else UEHp3View.Set(Obj, K_TimeSinceLastDynamicNoise, value); } }               // 0x5b8

        static float F(double d) => (float)d;

        // Original: Engine.dll ?Initialize@UBeamEmitter@@UAEXH@Z [HP3 0x103ec2c0]
        public override void Initialize(int inMaxParticles)
        {
            base.Initialize(inMaxParticles);
            SheetsUsed = RotatingSheets != 0 ? RotatingSheets : 1;
            VerticesPerParticle = HighFrequencyPoints * SheetsUsed * 2;
            int q = (HighFrequencyPoints - 1) * SheetsUsed;
            PrimitivesPerParticle = q + q;
            IndicesPerParticle = q * 3 * 2;
            Array.Resize(ref HFPoints, HFPoints.Length + HighFrequencyPoints * inMaxParticles);   // FArray::Add, not cleared
            Array.Resize(ref LFPoints, LFPoints.Length + LowFrequencyPoints * inMaxParticles);
            ResolveHitActors();
        }

        // Original: Engine.dll not exported: FUN_103ec760 [HP3 0x103ec760] (UBeamEmitter vtable ??_7UBeamEmitter@@6B@ + 0x94;
        // called by Initialize and UpdateParticles)
        // Each end point's actor: the first level actor whose Tag is the end point's ActorTag. Nothing without an Owner.
        void ResolveHitActors()
        {
            if (Owner == null) return;
            HitActors = new UE2Actor[BeamEndPoints.Count];
            IReadOnlyList<UE2Actor> actors = World.LevelActors;
            for (int i = 0; i < BeamEndPoints.Count; i++)
                foreach (UE2Actor a in actors)
                    if (a != null && string.Equals(a.Tag, BeamEndPoints[i].ActorTag, StringComparison.OrdinalIgnoreCase)) { HitActors[i] = a; break; }
        }

        // Original: Engine.dll ?SpawnParticle@UBeamEmitter@@UAEXHMHHABVFVector@@@Z [HP3 0x103ec870]
        public override void SpawnParticle(int index, float spawnTime, int flags, int spawnFlags, in UEVector localOffset)
        {
            base.SpawnParticle(index, spawnTime, flags, spawnFlags, localOffset);
            ref FParticle p = ref Particles[index];
            int ep = -1;
            UEVector dir = default, end = default;
            bool useEnd = false;
            if (DetermineEndPointBy >= 2 && DetermineEndPointBy <= 5)
            {
                if (BeamValueSum != 0)
                {
                    float r = F(UE2Math.Frand(Rnd) * BeamValueSum);
                    double acc = 0;
                    for (int i = 0; i < BeamEndPoints.Count; i++)
                    {
                        // picked: acc < r and not (acc + Weight < r)
                        if (acc < r && !(acc + BeamEndPoints[i].Weight < r)) { ep = i; break; }
                        acc += BeamEndPoints[i].Weight;
                    }
                }
                if (ep == -1 && BeamEndPoints.Count != 0) ep = 0;
            }
            switch (DetermineEndPointBy)
            {
                case 0:   // velocity: Velocity * MaxLifetime
                    dir = new UEVector(F((double)p.MaxLifetime * p.Velocity.x), F((double)p.MaxLifetime * p.Velocity.y), F((double)p.MaxLifetime * p.Velocity.z));
                    break;
                case 1:   // distance: the velocity is normalized IN the particle
                    {
                        B("beam end by distance");
                        UE2Math.Normalize(ref p.Velocity);
                        float d = F(UE2Math.GetRand(Rnd, BeamDistanceRange));
                        dir = new UEVector(F((double)d * p.Velocity.x), F((double)d * p.Velocity.y), F((double)d * p.Velocity.z));
                        break;
                    }
                case 3:   // actor
                    if (ep != -1 && ep < HitActors.Length && HitActors[ep] != null)
                    {
                        B("beam end by actor");
                        UEVector a = HitActors[ep].Location;
                        dir = new UEVector(F((double)a.x - p.Location.x), F((double)a.y - p.Location.y), F((double)a.z - p.Location.z));
                        end = a;
                        if (TriggerEndpoint) throw new UE2EmitterStop("BeamEmitter.TriggerEndpoint: AActor::eventTrigger on the end point actor [HP3 0x103eccb7]");
                    }
                    useEnd = true;
                    break;
                case 2: throw new UE2EmitterStop("BeamEmitter.DetermineEndPointBy = PTEP_Offset [HP3 0x103eca63]");
                case 4: throw new UE2EmitterStop("BeamEmitter.DetermineEndPointBy = PTEP_TraceOffset [HP3 0x103ecb29]");
                case 5: throw new UE2EmitterStop("BeamEmitter.DetermineEndPointBy = PTEP_OffsetAsAbsolute [HP3 0x103ecac6]");
            }
            if (NoiseDeterminesEndPoint) useEnd = false;
            if (UseLowFrequencyScale) throw new UE2EmitterStop("BeamEmitter.UseLowFrequencyScale [HP3 0x103ecd8a]");
            if (UseHighFrequencyScale) throw new UE2EmitterStop("BeamEmitter.UseHighFrequencyScale [HP3 0x103ed05d]");

            int lfp = LowFrequencyPoints, hfp = HighFrequencyPoints;
            float hfStep = F(1.0 / (hfp - 1)), lfStep = F(1.0 / (lfp - 1));
            int lf = lfp * index;
            LFPoints[lf] = p.Location;
            int k;
            for (k = 1; k < lfp; k++)
            {
                UEVector n = UE2Math.GetRand(Rnd, LowFrequencyNoiseRange);
                // x: (dir.x k) lfStep in the register, + Location.x stored; y: dir.y k stored, the rest in the register;
                // z: dir.z k stored, times lfStep stored, the sums in the register
                float xf = F((double)dir.x * k * lfStep + p.Location.x);
                float yk = F((double)dir.y * k), zk = F((double)dir.z * k);
                float zf = F((double)zk * lfStep);
                LFPoints[lf + k] = new UEVector(F((double)xf + n.x), F((double)yk * lfStep + p.Location.y + n.y), F((double)zf + p.Location.z + n.z));
            }
            if (useEnd) LFPoints[lf + k - 1] = end;

            int hf = hfp * index, seg = lf;
            HFPoints[hf].Location = LFPoints[lf]; HFPoints[hf].V = 0;
            float t = hfStep;
            int i2;
            for (i2 = 1; i2 < hfp; i2++)
            {
                UEVector n = UE2Math.GetRand(Rnd, HighFrequencyNoiseRange);
                double a = (double)(lfp - 1) * t, b = 1.0 - a;
                // NOT ORIGINAL at the array's end: when the walk has reached the particle's last low-frequency point, the
                // original reads the NEXT point [HP3 0x103ed224..0x103ed231] with weight a (a rounding residue): the next
                // particle's first point, or, for the last particle slot, memory past the LFPoints allocation (heap
                // garbage). Past the array the port reads (0,0,0). Stage notes: STOP item "beam LF read past the array".
                UEVector c = LFPoints[seg], nx = seg + 1 < LFPoints.Length ? LFPoints[seg + 1] : default;
                float ys = F((double)F(b * c.y) + F(a * nx.y)), xs = F((double)F(b * c.x) + F(a * nx.x));
                double zs = (double)F(b * c.z) + a * nx.z;
                ref BeamHFPoint h = ref HFPoints[hf + i2];
                h.Location = new UEVector(F((double)xs + n.x), F((double)n.y + ys), F(zs + n.z));
                h.V = F((double)hfStep * i2);
                // `fcom Min; test ah,1; jne skip` / `fcomp Max; test ah,0x41; jp skip`: Min <= i <= Max
                if (UseBranching && !(i2 < BranchHFPointsRange.Min) && i2 <= BranchHFPointsRange.Max)
                {
                    float pr = F(UE2Math.GetRand(Rnd, BranchProbability)), fr = F(UE2Math.Frand(Rnd));
                    if (!(pr < fr) && BranchEmitter >= 0)
                    {
                        UE2ParticleEmitter o = Owner.Emitters[BranchEmitter];
                        if (o.Initialized)
                        {
                            B("beam branch");
                            o.Owner = Owner;
                            int count = UE2Math.Ftol(UE2Math.GetRand(Rnd, BranchSpawnAmountRange));
                            for (int cnt = 0; cnt < count; cnt++)
                            {
                                o.SpawnParticle(o.ParticleIndex, spawnTime, 0, 3, h.Location);
                                if (LinkupLifetime) { o.Particles[o.ParticleIndex].Time = p.Time; o.Particles[o.ParticleIndex].MaxLifetime = p.MaxLifetime; }
                                if (o.ActiveParticles < o.ParticleIndex + 1) o.ActiveParticles = o.ParticleIndex + 1;
                                o.ParticleIndex = (o.ParticleIndex + 1) % o.MaxActiveParticles;
                            }
                        }
                    }
                }
                double sum = (double)t + hfStep;
                t = F(sum);
                if (!(sum < lfStep)) { t = F((double)t - lfStep); seg++; }   // the register value is compared, the stored one reduced
            }
            if (useEnd) HFPoints[hf + i2 - 1].Location = end;
        }

        // Original: Engine.dll ?UpdateParticles@UBeamEmitter@@UAEHM@Z [HP3 0x103ed7c0]
        public override int UpdateParticles(float dt)
        {
            BeamValueSum = 0;
            foreach (ParticleBeamEndPoint e in BeamEndPoints) BeamValueSum = F((double)e.Weight + BeamValueSum);
            if (HitActors.Length != BeamEndPoints.Count) ResolveHitActors();
            if (Owner == null) return 0;
            if (BranchEmitter >= 0 && BranchEmitter >= Owner.Emitters.Count - 1) BranchEmitter = Owner.Emitters.Count - 1;
            int n = base.UpdateParticles(dt);
            TimeSinceLastDynamicNoise = F((double)dt + TimeSinceLastDynamicNoise);
            BoundingBox = UE2Math.BoxInit();
            for (int i = 0; i < ActiveParticles; i++)
            {
                if ((Particles[i].Flags & 1) == 0) continue;
                UEVector first = HFPoints[HighFrequencyPoints * i].Location, last = HFPoints[HighFrequencyPoints * (i + 1) - 1].Location;
                if (CoordinateSystem == 1)
                {
                    UEVector o = Owner.Location;
                    first = new UEVector(F((double)o.x + first.x), F((double)o.y + first.y), F((double)o.z + first.z));
                    last = new UEVector(F((double)o.x + last.x), F((double)o.y + last.y), F((double)o.z + last.z));
                }
                UE2Math.Add(ref BoundingBox, first);
                UE2Math.Add(ref BoundingBox, last);
            }
            // FRange::Size (Core [HP3 0x1010c080]) = GetMax - GetMin, in the register; the larger of x, y, z
            float hz = F(UE2Math.Size(HighFrequencyNoiseRange.Z)), hy = F(UE2Math.Size(HighFrequencyNoiseRange.Y));
            double h = UE2Math.Size(HighFrequencyNoiseRange.X);
            if (!(h >= hy)) h = hy;
            if (!(h >= hz)) h = hz;
            float hmax = F(h);
            float lz = F(UE2Math.Size(LowFrequencyNoiseRange.Z)), ly = F(UE2Math.Size(LowFrequencyNoiseRange.Y));
            double l = UE2Math.Size(LowFrequencyNoiseRange.X);
            if (!(l >= ly)) l = ly;
            if (!(l >= lz)) l = lz;
            float noise = F(l + hmax);
            float size = UE2Math.GetMax(StartSizeRange.X);
            BoundingBox = UE2Math.ExpandBy(BoundingBox, F((double)size * MaxSizeScale * noise));
            if (CoordinateSystem == 1)
            {
                // the box rotated about the owner: Translation(-Location) * Rotation * Translation(Location)
                B("beam relative bounds");
                UEVector o = Owner.Location;
                float[] m = UE2Math.MatMul(UE2Math.MatMul(UE2Math.TranslationMatrix(-o.x, -o.y, -o.z), UE2Math.RotationMatrix(Owner.Rotation)), UE2Math.TranslationMatrix(o.x, o.y, o.z));
                BoundingBox = UE2Math.TransformBy(BoundingBox, m);
            }
            return n;
        }
    }

    public struct RibbonPoint { public UEVector Location, AxisNormal; public float Width; }   // 0x1c: +0, +0xc, +0x18

    // URibbonEmitter: the simulation; RenderParticles [HP3 0x104c3a50] is UE2RibbonRender, GetGlobalScale / GetPointScale
    // [0x104c1760 / 0x104c14a0] below (read only by it). CleanUp / Destroy / Scale / PostEditChange
    // [0x104c1690 / 0x104c12d0 / 0x104c1400 / 0x104c1360] have no caller on the ported path (the base class's are not ported).
    public class UE2RibbonEmitter : UE2ParticleEmitter
    {
        static readonly int K_SampleRate = UEHp3View.Key("SampleRate");
        static readonly int K_DecayRate = UEHp3View.Key("DecayRate");
        static readonly int K_NumPoints = UEHp3View.Key("NumPoints");
        static readonly int K_RibbonWidth = UEHp3View.Key("RibbonWidth");
        static readonly int K_GetPointAxisFrom = UEHp3View.Key("GetPointAxisFrom");
        static readonly int K_AxisNormal = UEHp3View.Key("AxisNormal");
        static readonly int K_MinSampleDist = UEHp3View.Key("MinSampleDist");
        static readonly int K_MinSampleDot = UEHp3View.Key("MinSampleDot");
        static readonly int K_PointOriginOffset = UEHp3View.Key("PointOriginOffset");
        static readonly int K_NumSheets = UEHp3View.Key("NumSheets");
        static readonly int K_RibbonTextureUScale = UEHp3View.Key("RibbonTextureUScale");
        static readonly int K_RibbonTextureVScale = UEHp3View.Key("RibbonTextureVScale");
        static readonly int K_SheetScale = UEHp3View.Key("SheetScale");
        static readonly int K_bLengthBasedTextureU = UEHp3View.Key("bLengthBasedTextureU");
        static readonly int K_bUseSheetScale = UEHp3View.Key("bUseSheetScale");
        static readonly int K_BoneNameStart = UEHp3View.Key("BoneNameStart");
        static readonly int K_RibbonPoints = UEHp3View.Key("RibbonPoints");
        static readonly int K_bSamplePoints = UEHp3View.Key("bSamplePoints");
        static readonly int K_bDecayPoints = UEHp3View.Key("bDecayPoints");
        static readonly int K_bDecayPointsWhenStopped = UEHp3View.Key("bDecayPointsWhenStopped");
        static readonly int K_bSyncDecayWhenKilled = UEHp3View.Key("bSyncDecayWhenKilled");
        static readonly int K_bUseBones = UEHp3View.Key("bUseBones");
        static readonly int K_SampleTimer = UEHp3View.Key("SampleTimer");
        static readonly int K_DecayTimer = UEHp3View.Key("DecayTimer");
        static readonly int K_RealSampleRate = UEHp3View.Key("RealSampleRate");
        static readonly int K_RealDecayRate = UEHp3View.Key("RealDecayRate");
        static readonly int K_SheetsUsed = UEHp3View.Key("SheetsUsed");
        static readonly int K_LastSampledPoint = UEHp3View.Key("LastSampledPoint");
        static readonly int K_bKilled = UEHp3View.Key("bKilled");
        static readonly int K_bDecaying = UEHp3View.Key("bDecaying");
        float _SampleRate; public float SampleRate { get => Obj is null ? _SampleRate : UEHp3View.F(Obj, K_SampleRate); set { if (Obj is null) _SampleRate = value; else UEHp3View.Set(Obj, K_SampleRate, value); } }   // 0x4b0
        float _DecayRate; public float DecayRate { get => Obj is null ? _DecayRate : UEHp3View.F(Obj, K_DecayRate); set { if (Obj is null) _DecayRate = value; else UEHp3View.Set(Obj, K_DecayRate, value); } }   // 0x4b4
        int _NumPoints; public int NumPoints { get => Obj is null ? _NumPoints : UEHp3View.I(Obj, K_NumPoints); set { if (Obj is null) _NumPoints = value; else UEHp3View.Set(Obj, K_NumPoints, value); } }   // 0x4b8
        float _RibbonWidth; public float RibbonWidth { get => Obj is null ? _RibbonWidth : UEHp3View.F(Obj, K_RibbonWidth); set { if (Obj is null) _RibbonWidth = value; else UEHp3View.Set(Obj, K_RibbonWidth, value); } }   // 0x4bc
        byte _GetPointAxisFrom; public byte GetPointAxisFrom { get => Obj is null ? _GetPointAxisFrom : UEHp3View.B(Obj, K_GetPointAxisFrom); set { if (Obj is null) _GetPointAxisFrom = value; else UEHp3View.Set(Obj, K_GetPointAxisFrom, (int)value); } }   // 0x4c0
        UEVector _AxisNormal; public UEVector AxisNormal { get => Obj is null ? _AxisNormal : UEHp3View.V(Obj, K_AxisNormal); set { if (Obj is null) _AxisNormal = value; else UEHp3View.Set(Obj, K_AxisNormal, value); } }   // 0x4c4
        float _MinSampleDist; public float MinSampleDist { get => Obj is null ? _MinSampleDist : UEHp3View.F(Obj, K_MinSampleDist); set { if (Obj is null) _MinSampleDist = value; else UEHp3View.Set(Obj, K_MinSampleDist, value); } }   // 0x4d0
        float _MinSampleDot; public float MinSampleDot { get => Obj is null ? _MinSampleDot : UEHp3View.F(Obj, K_MinSampleDot); set { if (Obj is null) _MinSampleDot = value; else UEHp3View.Set(Obj, K_MinSampleDot, value); } }   // 0x4d4
        float _PointOriginOffset; public float PointOriginOffset { get => Obj is null ? _PointOriginOffset : UEHp3View.F(Obj, K_PointOriginOffset); set { if (Obj is null) _PointOriginOffset = value; else UEHp3View.Set(Obj, K_PointOriginOffset, value); } }   // 0x4d8
        float _RibbonTextureUScale; public float RibbonTextureUScale { get => Obj is null ? _RibbonTextureUScale : UEHp3View.F(Obj, K_RibbonTextureUScale); set { if (Obj is null) _RibbonTextureUScale = value; else UEHp3View.Set(Obj, K_RibbonTextureUScale, value); } }   // 0x4dc
        float _RibbonTextureVScale; public float RibbonTextureVScale { get => Obj is null ? _RibbonTextureVScale : UEHp3View.F(Obj, K_RibbonTextureVScale); set { if (Obj is null) _RibbonTextureVScale = value; else UEHp3View.Set(Obj, K_RibbonTextureVScale, value); } }   // 0x4e0
        List<float> _SheetScale = new(); public List<float> SheetScale { get => Obj is null ? _SheetScale : UE2EmitterLoader.TickList<float>(Obj, K_SheetScale); set { if (Obj is null) _SheetScale = value; else UE2EmitterView.NotWritten<List<float>>("SheetScale"); } }   // 0x4e8
        bool _bLengthBasedTextureU; public bool bLengthBasedTextureU { get => Obj is null ? _bLengthBasedTextureU : UEHp3View.Z(Obj, K_bLengthBasedTextureU); set { if (Obj is null) _bLengthBasedTextureU = value; else UEHp3View.Set(Obj, K_bLengthBasedTextureU, value); } }   // 0x520 bit 4
        bool _bUseSheetScale; public bool bUseSheetScale { get => Obj is null ? _bUseSheetScale : UEHp3View.Z(Obj, K_bUseSheetScale); set { if (Obj is null) _bUseSheetScale = value; else UEHp3View.Set(Obj, K_bUseSheetScale, value); } }   // 0x520 bit 5
        int _NumSheets; public int NumSheets { get => Obj is null ? _NumSheets : UEHp3View.I(Obj, K_NumSheets); set { if (Obj is null) _NumSheets = value; else UEHp3View.Set(Obj, K_NumSheets, value); } }   // 0x4e4
        string _BoneNameStart = "None"; public string BoneNameStart { get => Obj is null ? _BoneNameStart : UE2EmitterView.Name(Obj, K_BoneNameStart); set { if (Obj is null) _BoneNameStart = value; else UE2EmitterView.NotWritten<string>("BoneNameStart"); } }   // 0x50c
        bool _bSamplePoints; public bool bSamplePoints { get => Obj is null ? _bSamplePoints : UEHp3View.Z(Obj, K_bSamplePoints); set { if (Obj is null) _bSamplePoints = value; else UEHp3View.Set(Obj, K_bSamplePoints, value); } }   // 0x520 bit 0
        bool _bDecayPoints; public bool bDecayPoints { get => Obj is null ? _bDecayPoints : UEHp3View.Z(Obj, K_bDecayPoints); set { if (Obj is null) _bDecayPoints = value; else UEHp3View.Set(Obj, K_bDecayPoints, value); } }   // bit 1
        bool _bDecayPointsWhenStopped; public bool bDecayPointsWhenStopped { get => Obj is null ? _bDecayPointsWhenStopped : UEHp3View.Z(Obj, K_bDecayPointsWhenStopped); set { if (Obj is null) _bDecayPointsWhenStopped = value; else UEHp3View.Set(Obj, K_bDecayPointsWhenStopped, value); } }   // bit 2
        bool _bSyncDecayWhenKilled; public bool bSyncDecayWhenKilled { get => Obj is null ? _bSyncDecayWhenKilled : UEHp3View.Z(Obj, K_bSyncDecayWhenKilled); set { if (Obj is null) _bSyncDecayWhenKilled = value; else UEHp3View.Set(Obj, K_bSyncDecayWhenKilled, value); } }   // bit 3
        bool _bUseBones; public bool bUseBones { get => Obj is null ? _bUseBones : UEHp3View.Z(Obj, K_bUseBones); set { if (Obj is null) _bUseBones = value; else UEHp3View.Set(Obj, K_bUseBones, value); } }   // bit 6
        float _SampleTimer; public float SampleTimer { get => Obj is null ? _SampleTimer : UEHp3View.F(Obj, K_SampleTimer); set { if (Obj is null) _SampleTimer = value; else UEHp3View.Set(Obj, K_SampleTimer, value); } }   // 0x524
        float _DecayTimer; public float DecayTimer { get => Obj is null ? _DecayTimer : UEHp3View.F(Obj, K_DecayTimer); set { if (Obj is null) _DecayTimer = value; else UEHp3View.Set(Obj, K_DecayTimer, value); } }   // 0x528 (no ported body writes it)
        float _RealSampleRate; public float RealSampleRate { get => Obj is null ? _RealSampleRate : UEHp3View.F(Obj, K_RealSampleRate); set { if (Obj is null) _RealSampleRate = value; else UEHp3View.Set(Obj, K_RealSampleRate, value); } }   // 0x52c
        float _RealDecayRate; public float RealDecayRate { get => Obj is null ? _RealDecayRate : UEHp3View.F(Obj, K_RealDecayRate); set { if (Obj is null) _RealDecayRate = value; else UEHp3View.Set(Obj, K_RealDecayRate, value); } }   // 0x530
        int _SheetsUsed; public int SheetsUsed { get => Obj is null ? _SheetsUsed : UEHp3View.I(Obj, K_SheetsUsed); set { if (Obj is null) _SheetsUsed = value; else UEHp3View.Set(Obj, K_SheetsUsed, value); } }   // 0x534
        bool _bKilled; public bool bKilled { get => Obj is null ? _bKilled : UEHp3View.Z(Obj, K_bKilled); set { if (Obj is null) _bKilled = value; else UEHp3View.Set(Obj, K_bKilled, value); } }   // 0x554 bit 0
        bool _bDecaying; public bool bDecaying { get => Obj is null ? _bDecaying : UEHp3View.Z(Obj, K_bDecaying); set { if (Obj is null) _bDecaying = value; else UEHp3View.Set(Obj, K_bDecaying, value); } }   // bit 1
        // The transient RibbonPoints (0x514) and LastSampledPoint (0x538) live on the view (UE2EmitterViews), seeded from the
        // object's loaded value: a shipped object saves RibbonPoints (HP3_Adv2ExpPatronum.RibbonEmitter0, one point).
        List<RibbonPoint> _RibbonPoints; public List<RibbonPoint> RibbonPoints { get => _RibbonPoints ??= Obj is null ? new() : UE2EmitterView.List<RibbonPoint>(Obj, K_RibbonPoints); set => _RibbonPoints = value; }
        RibbonPoint? _LastSampledPoint; public RibbonPoint LastSampledPoint
        {
            get => _LastSampledPoint ??= Obj is null ? default : UE2EmitterView.Ribbon(Obj, K_LastSampledPoint);
            set => _LastSampledPoint = value;
        }

        static float F(double d) => (float)d;

        // Original: Engine.dll ?GetGlobalScale@URibbonEmitter@@UAEMM@Z [HP3 0x104c1760]
        // vtable +0x98 (`ret 4`: its float argument, the first particle's Time / MaxLifetime, is not read): UseSizeScale
        // (+0x2a4 bit 0) -> Particles(0).Size.X (+0x6c), else 1.
        public float GetGlobalScale() => UseSizeScale ? Particles[0].Size.x : 1f;

        // Original: Engine.dll ?GetPointScale@URibbonEmitter@@UAEMMH@Z [HP3 0x104c14a0]
        // vtable +0x9c (`ret 8`: the relative time and the point index + 1 are not read): 1.
        public float GetPointScale() => 1f;

        // Original: Engine.dll ?Initialize@URibbonEmitter@@UAEXH@Z [HP3 0x104c14c0]
        public override void Initialize(int inMaxParticles)
        {
            base.Initialize(inMaxParticles);
            RealSampleRate = SampleRate;
            SampleTimer = SampleRate;
            RealDecayRate = DecayRate;
            bKilled = false;
            SheetsUsed = NumSheets < 1 ? 1 : NumSheets;
        }

        // Original: Engine.dll ?SpawnParticle@URibbonEmitter@@UAEXHMHHABVFVector@@@Z [HP3 0x104c1790]
        public override void SpawnParticle(int index, float spawnTime, int flags, int spawnFlags, in UEVector localOffset)
        {
            base.SpawnParticle(index, spawnTime, flags, spawnFlags, localOffset);
            if (bSamplePoints) { B("ribbon spawn empties"); RibbonPoints.Clear(); }   // FArray::Empty(0x1c, 0)
            RealSampleRate = SampleRate;
            RealDecayRate = DecayRate;
        }

        // Original: Engine.dll ?GetNewRibbonPoint@URibbonEmitter@@UAEXPAVFVector@@0PAM@Z [HP3 0x104c1940]
        // Without an Owner nothing is written. The bone path [0x104c1a23..0x104c2807] is not ported: refused whenever it may
        // run (bUseBones, the Owner's Owner set, BoneNameStart not None; the original also needs that actor's Mesh IsA
        // USkeletalMesh). Shipped: the three objects' BoneNameStart is None.
        void GetNewRibbonPoint(ref UEVector loc, ref UEVector axis, ref float width)
        {
            if (Owner == null) return;
            UE2Actor oo = Owner.Owner;
            if (bUseBones && oo != null && !string.Equals(BoneNameStart, "None", StringComparison.OrdinalIgnoreCase))
                throw new UE2EmitterStop("RibbonEmitter.bUseBones with BoneNameStart and the Owner's Owner set: the bone path [HP3 0x104c1a23] is not ported");
            UE2Actor rel = oo != null && (GetPointAxisFrom == 3 || GetPointAxisFrom == 4) ? oo : Owner;
            FCoords c = UE2Math.Div(UE2Math.Unit, Owner.Rotation);
            width = RibbonWidth;
            switch (GetPointAxisFrom)
            {
                case 0: axis = c.X; break;
                case 1: axis = c.Y; break;
                case 2: axis = c.Z; break;
                case 5: B("ribbon axis normal"); axis = UE2Math.SafeNormal(AxisNormal); break;
                default: axis = new UEVector(0, 0, 1); break;
            }
            UEVector o = Owner.Location, s = StartLocationOffset;
            if (CoordinateSystem == 1)
            {
                // x and y: the sum stored, then minus the actor's; z: the sum in the register [0x104c293d..0x104c297d]
                B("ribbon point relative");
                UEVector a = rel.Location;
                loc = new UEVector(F((double)F((double)s.x + o.x) - a.x), F((double)F((double)s.y + o.y) - a.y), F((double)s.z + o.z - a.z));
            }
            else loc = new UEVector(F((double)o.x + s.x), F((double)o.y + s.y), F((double)o.z + s.z));
            UERotator r = RotationOffset;
            if (((r.Pitch | r.Yaw | r.Roll) & 0xffff) != 0)   // FRotator::IsZero [HP3 Core 0x101052c0]
            {
                B("ribbon rotation offset");
                axis = UE2Math.TransformPointBy(axis, UE2Math.Mul(UE2Math.Unit, r));
            }
        }

        // Original: Engine.dll ?UpdateParticles@URibbonEmitter@@UAEHM@Z [HP3 0x104c2f10]
        public override int UpdateParticles(float dt)
        {
            int n = base.UpdateParticles(dt);
            if (Owner == null || Particles.Length == 0 || (Particles[0].Flags & 1) == 0) return n;
            Particles[0].Location = Owner.Location;
            List<RibbonPoint> rp = RibbonPoints;
            for (int i = 0; i < rp.Count; i++)
            {
                RibbonPoint p = rp[i];
                byte cs = CoordinateSystem;
                if (cs != 0 && cs != 1 && cs != 2) continue;
                // each end: the width times the normal, x and y stored, z in the register [0x104c2fb0..0x104c3098]
                double wz = (double)p.Width * p.AxisNormal.z;
                float wy = F((double)p.Width * p.AxisNormal.y), wx = F((double)p.Width * p.AxisNormal.x);
                float k = F(1.0 - PointOriginOffset);
                double zr = wz * k;
                float ty = F((double)wy * k), tx = F((double)wx * k);
                float k2 = PointOriginOffset;
                double zr2 = wz * k2;
                float ty2 = F((double)wy * k2), tx2 = F((double)wx * k2);
                if (cs != 1)
                {
                    B("ribbon bounds");
                    UE2Math.Add(ref BoundingBox, new UEVector(F((double)tx + p.Location.x), F((double)ty + p.Location.y), F(zr + p.Location.z)));
                    UE2Math.Add(ref BoundingBox, new UEVector(F((double)p.Location.x - tx2), F((double)p.Location.y - ty2), F((double)p.Location.z - zr2)));
                }
                else
                {
                    // [0x104c30aa..0x104c31ee]: Location + Owner.Location, x and y stored, z in the register
                    B("ribbon bounds relative");
                    UEVector o = Owner.Location;
                    float sy = F((double)p.Location.y + o.y), sx = F((double)o.x + p.Location.x);
                    double sz = (double)p.Location.z + o.z;
                    UE2Math.Add(ref BoundingBox, new UEVector(F((double)sx + tx), F((double)sy + ty), F(sz + zr)));
                    o = Owner.Location;
                    sy = F((double)p.Location.y + o.y); sx = F((double)o.x + p.Location.x);
                    sz = (double)p.Location.z + o.z;
                    UE2Math.Add(ref BoundingBox, new UEVector(F((double)sx - tx2), F((double)sy - ty2), F(sz - zr2)));
                }
            }
            if (!bSamplePoints || KillPending != 0)
            {
                B("ribbon stopped");
                if (KillPending != 0 && !bKilled)
                {
                    bKilled = true;
                    if (bSyncDecayWhenKilled)
                    {
                        // (MaxLifetime - Time) / (Num - 1), fidiv [0x104c354f..0x104c3562]
                        B("ribbon sync decay");
                        RealSampleRate = F(((double)Particles[0].MaxLifetime - Particles[0].Time) / (rp.Count - 1));
                    }
                }
                if (!bDecayPointsWhenStopped || rp.Count == 0) return rp.Count;
                B("ribbon decay when stopped");
                bDecaying = true;
                double st = (double)dt + SampleTimer;
                SampleTimer = F(st);
                if (!(st >= RealSampleRate)) return rp.Count;   // `fcomp; test ah, 1; jne`: less or unordered
                SampleTimer = 0;
                rp.RemoveAt(rp.Count - 1);
                return rp.Count;
            }
            B("ribbon sample");
            float width = RibbonWidth;
            UEVector loc = default, axis = default;
            GetNewRibbonPoint(ref loc, ref axis, ref width);   // vtable +0x94
            if (axis.x == 0 && axis.y == 0 && axis.z == 0) return rp.Count;   // FVector::operator==
            bool first = false;
            var np = new RibbonPoint { Location = loc, AxisNormal = axis, Width = width };
            if (rp.Count == 0) { B("ribbon first point"); rp.Add(np); first = true; }   // FArray::Insert(0, 1)
            else rp[0] = np;
            UEVector v = UE2Math.TransformVectorBy(Particles[0].Velocity, UE2Math.Mul(UE2Math.Unit, Owner.Rotation));
            // the older points move with the particle: x and y products in the register, z's stored [0x104c3358..0x104c3389]
            float vz = F((double)v.z * dt);
            for (int i = 1; i < rp.Count; i++)
            {
                RibbonPoint p = rp[i];
                p.Location = new UEVector(F((double)v.x * dt + p.Location.x), F((double)v.y * dt + p.Location.y), F((double)vz + p.Location.z));
                rp[i] = p;
            }
            RibbonPoint last = LastSampledPoint;
            last.Location = new UEVector(F((double)v.x * dt + last.Location.x), F((double)v.y * dt + last.Location.y), F((double)v.z * dt + last.Location.z));
            LastSampledPoint = last;
            bool skipped = false;
            double t = (double)dt + SampleTimer;
            SampleTimer = F(t);
            if (t >= RealSampleRate)   // `fcomp; test ah, 1; jne`: on unless less or unordered
            {
                bool close = false;
                if (!first)
                {
                    // FDist [HP3 0x10347620]: sqrt((dz·dz + dy·dy) + dx·dx), compared in the register
                    double dx = (double)loc.x - last.Location.x, dy = (double)loc.y - last.Location.y, dz = (double)loc.z - last.Location.z;
                    double d = Math.Sqrt((dz * dz + dy * dy) + dx * dx);
                    if (!(d >= MinSampleDist))
                    {
                        // `fcomp; test ah, 0x41; jnp`: sampled when less or equal, skipped when greater or unordered
                        double dot = ((double)axis.z * last.AxisNormal.z + (double)axis.y * last.AxisNormal.y) + (double)axis.x * last.AxisNormal.x;
                        close = !(dot <= MinSampleDot);
                    }
                }
                if (close) { B("ribbon skip close"); SampleTimer = RealSampleRate; skipped = true; }
                else
                {
                    B("ribbon insert");
                    bDecaying = false;
                    rp.Insert(1, np);
                    SampleTimer = 0;
                    LastSampledPoint = np;
                }
            }
            if (bDecayPoints && skipped)
            {
                B("ribbon decay");
                bDecaying = true;
                if (rp.Count > 1) rp.RemoveAt(rp.Count - 1);
                SampleTimer = 0;
            }
            if (rp.Count > NumPoints) { B("ribbon trim"); rp.RemoveAt(rp.Count - 1); }
            return rp.Count;
        }
    }

    // Fills an emitter object from its script properties by name (the object's loaded tagged properties).
    public static class UE2EmitterLoader
    {
        public static UE2ParticleEmitter Create(string className) => className.ToLowerInvariant() switch
        {
            "spriteemitter" => new UE2SpriteEmitter(),
            "meshemitter" => new UE2MeshEmitter(),
            "sparkemitter" => new UE2SparkEmitter(),
            "beamemitter" => new UE2BeamEmitter(),
            "ribbonemitter" => new UE2RibbonEmitter(),
            "trailemitter"
                => throw new UE2EmitterStop($"{className}: SpawnParticle/UpdateParticles of this class are not ported (stage notes)"),
            _ => throw new UE2EmitterStop($"emitter class {className}"),
        };

        // prop(name): the raw loaded value of the script property (null = not set); member(v, name): a struct member.
        public static void Fill(object target, Func<string, object> prop, Func<object, string, object> member)
        {
            foreach (PropertyInfo f in target.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (!f.CanWrite) continue;
                if (f.Name == "SoundsCount") { if (prop("Sounds") is IList sl) f.SetValue(target, sl.Count); continue; }
                Type t = f.PropertyType;
                if (!(t.IsPrimitive || t == typeof(string) || t == typeof(UEVector) || t == typeof(UERotator) || t == typeof(UEPlane) || t == typeof(FRange)
                      || t == typeof(FRangeVector) || t == typeof(RibbonPoint) || (t.IsGenericType && t != typeof(List<UE2ParticleEmitter>)))) continue;
                object v = prop(f.Name);
                if (v != null) f.SetValue(target, Conv(v, t, member));
            }
        }

        public static T ConvertValue<T>(object v, Func<object, string, object> member) => (T)Conv(v, typeof(T), member);

        static object Conv(object v, Type t, Func<object, string, object> m)
        {
            if (t == typeof(float)) return Convert.ToSingle(v);
            if (t == typeof(int)) return Convert.ToInt32(v);
            if (t == typeof(byte)) return Convert.ToByte(v);
            if (t == typeof(bool)) return v is true;
            if (t == typeof(string)) return v.ToString();
            if (t == typeof(UEVector)) return v is UEVector vv ? vv : new UEVector(Fl(m(v, "X")), Fl(m(v, "Y")), Fl(m(v, "Z")));
            if (t == typeof(UERotator)) return v is UERotator rr ? rr : new UERotator(Convert.ToInt32(m(v, "Pitch") ?? 0), Convert.ToInt32(m(v, "Yaw") ?? 0), Convert.ToInt32(m(v, "Roll") ?? 0));
            if (t == typeof(UEPlane)) return v is UEPlane pp ? pp : new UEPlane(new UEVector(Fl(m(v, "X")), Fl(m(v, "Y")), Fl(m(v, "Z"))), Fl(m(v, "W")));
            if (t == typeof(FRange)) return Range(v, m);
            if (t == typeof(FRangeVector)) return new FRangeVector { X = Range(m(v, "X"), m), Y = Range(m(v, "Y"), m), Z = Range(m(v, "Z"), m) };
            if (t == typeof(RibbonPoint))
                return v == null ? default(RibbonPoint) : new RibbonPoint
                {
                    Location = m(v, "Location") is { } lo ? (UEVector)Conv(lo, typeof(UEVector), m) : default,
                    AxisNormal = m(v, "AxisNormal") is { } an ? (UEVector)Conv(an, typeof(UEVector), m) : default,
                    Width = Fl(m(v, "Width"))
                };
            var src = (IList)v;
            if (t == typeof(List<RibbonPoint>)) { var l = new List<RibbonPoint>(); FillList(src, m, l); return l; }
            if (t == typeof(List<float>)) { var l = new List<float>(); FillList(src, m, l); return l; }
            if (t == typeof(List<UEPlane>)) { var l = new List<UEPlane>(); FillList(src, m, l); return l; }
            if (t == typeof(List<ParticleBeamEndPoint>)) { var l = new List<ParticleBeamEndPoint>(); FillList(src, m, l); return l; }
            if (t == typeof(List<ParticleSizeScale>)) { var l = new List<ParticleSizeScale>(); FillList(src, m, l); return l; }
            if (t == typeof(List<ParticleColorScale>)) { var l = new List<ParticleColorScale>(); FillList(src, m, l); return l; }
            if (t == typeof(List<ParticleVectorScale>)) { var l = new List<ParticleVectorScale>(); FillList(src, m, l); return l; }
            throw new NotSupportedException($"emitter loader: {t}");
        }

        // Conv's struct and list cases without a box per value and an enumerator per list (allocation only: the same reads in
        // the same order, the same values).
        static UEVector VectorOf(object v, Func<object, string, object> m) => v is UEVector vv ? vv : new UEVector(Fl(m(v, "X")), Fl(m(v, "Y")), Fl(m(v, "Z")));
        internal static UEPlane PlaneOf(object v, Func<object, string, object> m) => v is UEPlane pp ? pp : new UEPlane(new UEVector(Fl(m(v, "X")), Fl(m(v, "Y")), Fl(m(v, "Z"))), Fl(m(v, "W")));
        static RibbonPoint RibbonOf(object v, Func<object, string, object> m) => v == null ? default : new RibbonPoint
        {
            Location = m(v, "Location") is { } lo ? VectorOf(lo, m) : default,
            AxisNormal = m(v, "AxisNormal") is { } an ? VectorOf(an, m) : default,
            Width = Fl(m(v, "Width"))
        };
        static void FillList<T>(IList src, Func<object, string, object> m, List<T> into)
        {
            int n = src.Count;
            if (typeof(T) == typeof(RibbonPoint)) { var l = Unsafe.As<List<RibbonPoint>>(into); for (int i = 0; i < n; i++) l.Add(RibbonOf(src[i], m)); }
            else if (typeof(T) == typeof(float)) { var l = Unsafe.As<List<float>>(into); for (int i = 0; i < n; i++) l.Add(Fl(src[i])); }
            else if (typeof(T) == typeof(UEPlane)) { var l = Unsafe.As<List<UEPlane>>(into); for (int i = 0; i < n; i++) l.Add(PlaneOf(src[i], m)); }
            else if (typeof(T) == typeof(ParticleBeamEndPoint))
            {
                var l = Unsafe.As<List<ParticleBeamEndPoint>>(into);
                for (int i = 0; i < n; i++) { object o = src[i]; l.Add(new ParticleBeamEndPoint { ActorTag = m(o, "ActorTag")?.ToString() ?? "None", Offset = (FRangeVector)Conv(m(o, "Offset"), typeof(FRangeVector), m), Weight = Fl(m(o, "Weight")) }); }
            }
            else if (typeof(T) == typeof(ParticleSizeScale))
            {
                var l = Unsafe.As<List<ParticleSizeScale>>(into);
                for (int i = 0; i < n; i++) { object o = src[i]; l.Add(new ParticleSizeScale { RelativeTime = Fl(m(o, "RelativeTime")), RelativeSize = Fl(m(o, "RelativeSize")) }); }
            }
            else if (typeof(T) == typeof(ParticleColorScale))
            {
                var l = Unsafe.As<List<ParticleColorScale>>(into);
                for (int i = 0; i < n; i++)
                {
                    object o = src[i];
                    object c = m(o, "Color");
                    uint col = c == null ? 0u : By(m(c, "B")) | By(m(c, "G")) << 8 | By(m(c, "R")) << 16 | By(m(c, "A")) << 24;
                    l.Add(new ParticleColorScale { RelativeTime = Fl(m(o, "RelativeTime")), Color = col });
                }
            }
            else if (typeof(T) == typeof(ParticleVectorScale))
            {
                var l = Unsafe.As<List<ParticleVectorScale>>(into);
                for (int i = 0; i < n; i++)
                {
                    object o = src[i];
                    object vec = m(o, "RelativeRevolution") ?? m(o, "RelativeVelocity");
                    l.Add(new ParticleVectorScale { RelativeTime = Fl(m(o, "RelativeTime")), Value = vec == null ? default : VectorOf(vec, m) });
                }
            }
            else throw new NotSupportedException($"emitter loader: {typeof(List<T>)}");
        }
        // A bound emitter's list / plane property read for use inside the tick only (UE2EmitterView.List / Plane without the
        // allocations: the list is UE2TickScratch's, so the reader must not keep it past the tick).
        static readonly Func<object, string, object> ViewMember = (v, n) => (v as UEObject)?.Props.Get(n);
        public static List<T> TickList<T>(UEObject o, int k)
        {
            List<T> l = UE2TickScratch.List<T>();
            if (o.Props.Get(k) is { } v) FillList((IList)v, ViewMember, l);
            return l;
        }
        public static UEPlane TickPlane(UEObject o, int k) => PlaneOf(o.Props.Get(k), ViewMember);

        internal static float Fl(object o) => o == null ? 0f : Convert.ToSingle(o);
        static uint By(object o) => o == null ? 0u : Convert.ToUInt32(o);
        static FRange Range(object v, Func<object, string, object> m) => v == null ? default : new FRange(Fl(m(v, "Min")), Fl(m(v, "Max")));
    }
}
