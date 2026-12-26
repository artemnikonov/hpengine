// HP3 actor collision structure (D-93): FCollisionOctree, the object GNewCollisionHash [HP3 0x103d79c0] builds (the UE1
// FCollisionHash is never constructed in HP3), the AActor filters its queries call and the UPrimitive cylinder checks.
// Source: HP3 Engine.dll / Core.dll disassembly (Russian EA release, HPPOA 3 547). x87 at PC53 (FPCW 0x027F,
// measured in the live game: the stage notes (stage_probe.md)): a value in a register keeps a 53-bit mantissa
// until an fst/fstp dword rounds it to float; no body here has an SSE variant.
// Not wired into a level yet: the HP3 actor model is stage 2. Judge: tools/hp3/octree_judge.py (the real bodies under
// unicorn, tree and result lists compared bit for bit).
using System;
using System.Collections.Generic;
using Vector3 = HP1.UEScript.UEVector;
using X53 = HP1.Core.X53;

namespace HP1.UEScript
{
    // FBox: Min, Max, IsValid (0x1c bytes).
    public struct UEOctreeBox
    {
        public Vector3 Min, Max;
        public bool IsValid;
        public UEOctreeBox(Vector3 min, Vector3 max) { Min = min; Max = max; IsValid = true; }

        // Original: Core.dll ?GetCenter@FBox@@QBE?AVFVector@@XZ [HP3 0x10105fe0]: x and y (Max + Min) * 0.5 in the register, z's
        // sum stored as a float first (IsValid not read)
        public static Vector3 GetCenter(UEOctreeBox b)
        {
            static X53 X(float v) => X53.From(v);
            static float F(X53 v) => X53.Round53(v).ToFloat();
            return new Vector3(F(X53.Round53(X(b.Max.x) + X(b.Min.x)) * X(0.5f)), F(X53.Round53(X(b.Max.y) + X(b.Min.y)) * X(0.5f)),
                F(X(F(X(b.Max.z) + X(b.Min.z))) * X(0.5f)));
        }

        // Original: Core.dll ??YFBox@@QAEAAV0@ABVFVector@@@Z [HP3 0x1010cb90]
        public void Add(Vector3 v)
        {
            if (!IsValid) { Min = Max = v; IsValid = true; return; }
            // Min keeps its value only while min <= v (ordered); Max only while max >= v.
            if (!(Min.x <= v.x)) Min.x = v.x;
            if (!(Min.y <= v.y)) Min.y = v.y;
            if (!(Min.z <= v.z)) Min.z = v.z;
            if (!(Max.x >= v.x)) Max.x = v.x;
            if (!(Max.y >= v.y)) Max.y = v.y;
            if (!(Max.z >= v.z)) Max.z = v.z;
        }
    }

    // FCheckResult (0x30 bytes): Next 0x0, Actor 0x4, Location 0x8, Normal 0x14, Primitive 0x20, Time 0x24, Item 0x28,
    // Material 0x2c. A query returns the head of a list linked through Next: the LAST hit found is the head.
    public sealed class UEOctreeCheckResult
    {
        public UEOctreeCheckResult Next;
        public UEOctreeActor Actor;
        public Vector3 Location, Normal;
        public object Primitive;
        public float Time;
        public int Item = -1;
        public object Material;

        // NOT ORIGINAL, allocation only: a result with a new one's values (and the given Time, Actor). Inside an engine tick
        // (UE2TickScratch) it is one of the thread's results of the tick before, so it must not be reachable after the tick
        // (the original's are on the memory stack a check's caller marks and pops). Outside a tick: a new one.
        // HP3_SCRATCH_VERIFY=1: always new, and the ones of the tick before are overwritten when the next tick takes its first.
        public static UEOctreeCheckResult Take(float time = 0f, UEOctreeActor actor = null)
        {
            int tick = Render.UE2TickScratch.Tick;
            if (tick == 0) return new UEOctreeCheckResult { Time = time, Actor = actor };
            if (tick != t_tick)
            {
                if (Render.UE2TickScratch.Verify)
                {
                    for (int i = 0; i < t_used; i++)
                    {
                        UEOctreeCheckResult p = t_pool[i]; t_pool[i] = null;
                        p.Next = null; p.Actor = null; p.Primitive = null; p.Material = null; p.Time = float.NaN; p.Item = int.MinValue;
                        p.Location = p.Normal = new Vector3(float.NaN, float.NaN, float.NaN);
                    }
                }
                t_tick = tick; t_used = 0;
            }
            t_pool ??= new UEOctreeCheckResult[64];
            if (t_used == t_pool.Length) Array.Resize(ref t_pool, t_used * 2);
            UEOctreeCheckResult r = t_pool[t_used] ??= new UEOctreeCheckResult();
            t_used++;
            r.Next = null; r.Actor = actor; r.Location = default; r.Normal = default; r.Primitive = null; r.Time = time; r.Item = -1; r.Material = null;
            return r;
        }
        [ThreadStatic] static UEOctreeCheckResult[] t_pool;
        [ThreadStatic] static int t_used, t_tick;
        // A level travel, on the thread that ran the level: the store's results name actors of the level left.
        internal static void LevelGone()
        {
            if (t_pool is null) return;
            foreach (UEOctreeCheckResult r in t_pool) if (r is not null) { r.Next = null; r.Actor = null; r.Primitive = null; r.Material = null; }
        }
    }

    // The UPrimitive vtable slots the octree and AActor::IsOverlapping call [HP3 ??_7UPrimitive@@6B@ 0x10652048]:
    // +0x6c PointCheck, +0x70 LineCheck, +0x7c GetCollisionBoundingBox, +0x88 GetEncroachExtent, +0x8c GetEncroachCenter.
    // LineCheck and PointCheck return true on a HIT (the original returns 0 on a hit). Static meshes, terrain, brushes
    // (UModel) and skeletal meshes plug in here as further subclasses.
    public abstract class UEOctreePrimitive
    {
        public abstract bool PointCheck(UEOctreeCheckResult result, UEOctreeActor owner, Vector3 location, Vector3 extent, uint extraNodeFlags);
        public abstract bool LineCheck(UEOctreeCheckResult result, UEOctreeActor owner, Vector3 end, Vector3 start, Vector3 extent, uint extraNodeFlags, uint traceFlags);
        public abstract UEOctreeBox GetCollisionBoundingBox(UEOctreeActor owner);
        // Original: Engine.dll ?GetEncroachExtent@UPrimitive@@UAE?AVFVector@@PAVAActor@@@Z [HP3 0x1048c8c0]
        public virtual Vector3 GetEncroachExtent(UEOctreeActor owner) => owner.GetCylinderExtent();
        // Original: Engine.dll ?GetEncroachCenter@UPrimitive@@UAE?AVFVector@@PAVAActor@@@Z [HP3 0x1048c1e0]
        public virtual Vector3 GetEncroachCenter(UEOctreeActor owner) => owner.Location;

        // The UStaticMesh / UModel / UProjectorPrimitive overrides [HP3 0x10508b10 / 0x10508b50, 0x1053ee40 / 0x1053ee80,
        // 0x10339100 / 0x10339140] are one body each: this->GetCollisionBoundingBox(owner) (vtable +0x7c), then FBox::GetExtent
        // [Core import 0x1096536c] / FBox::GetCenter [Core import 0x10965370] of it.
        protected Vector3 BoxEncroachExtent(UEOctreeActor owner) => UEHp3CoreMath.GetExtent(GetCollisionBoundingBox(owner));
        protected Vector3 BoxEncroachCenter(UEOctreeActor owner) => UEOctreeBox.GetCenter(GetCollisionBoundingBox(owner));
    }

    // The AActor fields and virtuals the octree, ShouldTrace, IsBlockedBy and IsOverlapping read. Offsets are HP3
    // Engine.Actor's (ShippedLayout of the shipped Engine.u; the octree's hard-coded offsets match it).
    public partial class UEOctreeActor
    {
        // Bound (Obj set: the level's actors), every field below is the script object's (UEHp3ActorView.cs): the object is
        // the one owner. Unbound (the judges' standalone actors) the view keeps them itself.
        public UEObject Obj;
        public UEHp3ActorViews Views;
        string _name; public string Name { get => Obj is null ? _name : Obj.Props.Get(K_Name)?.ToString(); set { if (Obj is null) _name = value; else UEHp3View.Set(Obj, K_Name, new UEName(value)); } }
        Vector3 _location; public Vector3 Location { get => Obj is null ? _location : UEHp3View.V(Obj, K_Location); set { if (Obj is null) _location = value; else UEHp3View.Set(Obj, K_Location, value); } }   // 0x150
        UERotator _rotation; public UERotator Rotation { get => Obj is null ? _rotation : UEHp3View.R(Obj, K_Rotation); set { if (Obj is null) _rotation = value; else UEHp3View.Set(Obj, K_Rotation, value); } }   // 0x15c
        Vector3 _colLocation; public Vector3 ColLocation { get => Obj is null ? _colLocation : UEHp3View.V(Obj, K_ColLocation); set { if (Obj is null) _colLocation = value; else UEHp3View.Set(Obj, K_ColLocation, value); } }   // 0x330
        float _collisionRadius; public float CollisionRadius { get => Obj is null ? _collisionRadius : UEHp3View.F(Obj, K_CollisionRadius); set { if (Obj is null) _collisionRadius = value; else UEHp3View.Set(Obj, K_CollisionRadius, value); } }   // 0x2dc
        float _collisionWidth; public float CollisionWidth { get => Obj is null ? _collisionWidth : UEHp3View.F(Obj, K_CollisionWidth); set { if (Obj is null) _collisionWidth = value; else UEHp3View.Set(Obj, K_CollisionWidth, value); } }   // 0x2e0
        float _collisionHeight; public float CollisionHeight { get => Obj is null ? _collisionHeight : UEHp3View.F(Obj, K_CollisionHeight); set { if (Obj is null) _collisionHeight = value; else UEHp3View.Set(Obj, K_CollisionHeight, value); } }   // 0x2e4
        byte _collideType; public byte CollideType { get => Obj is null ? _collideType : UEHp3View.B(Obj, K_CollideType); set { if (Obj is null) _collideType = value; else UEHp3View.Set(Obj, K_CollideType, value); } }   // 0x2e8
        byte _physics; public byte Physics { get => Obj is null ? _physics : DenseB(13, K_Physics); set { if (Obj is null) _physics = value; else UEHp3View.Set(Obj, K_Physics, value); } }   // 0x41
        byte _drawType; public byte DrawType { get => Obj is null ? _drawType : DenseB(12, K_DrawType); set { if (Obj is null) _drawType = value; else UEHp3View.Set(Obj, K_DrawType, value); } }   // 0x42
        UEOctreeActor _owner; public UEOctreeActor Owner { get => Obj is null ? _owner : DenseActor(17, K_Owner); set { if (Obj is null) _owner = value; else UEHp3View.Set(Obj, K_Owner, UEHp3View.Obj(value)); } }   // 0x48
        UEOctreeActor _base; public UEOctreeActor Base { get => Obj is null ? _base : (UEOctreeActor)Views.Octree(UEHp3View.Get(Obj, K_Base) as UEObject); set { if (Obj is null) _base = value; else UEHp3View.Set(Obj, K_Base, UEHp3View.Obj(value)); } }   // 0x4c
        UEOctreeActor _level; public UEOctreeActor Level { get => Obj is null ? _level : DenseActor(18, K_Level); set { if (Obj is null) _level = value; else UEHp3View.Set(Obj, K_Level, UEHp3View.Obj(value)); } }   // 0x9c (the LevelInfo)
        int _joinedTag; public int JoinedTag { get => Obj is null ? _joinedTag : UEHp3View.I(Obj, K_JoinedTag); set { if (Obj is null) _joinedTag = value; else UEHp3View.Set(Obj, K_JoinedTag, value); } }   // 0x148
        int _collisionTag; public int CollisionTag { get => Obj is null ? _collisionTag : UEHp3View.I(Obj, K_CollisionTag); set { if (Obj is null) _collisionTag = value; else Obj.Props.PutUnversioned(K_CollisionTag, value); } }   // 0x144
        bool _bDeleteMe; public bool bDeleteMe { get => Obj is null ? _bDeleteMe : UEHp3View.Z(Obj, K_bDeleteMe); set { if (Obj is null) _bDeleteMe = value; else UEHp3View.Set(Obj, K_bDeleteMe, value); } }   // 0x70
        bool _bPendingDelete; public bool bPendingDelete { get => Obj is null ? _bPendingDelete : UEHp3View.Z(Obj, K_bPendingDelete); set { if (Obj is null) _bPendingDelete = value; else UEHp3View.Set(Obj, K_bPendingDelete, value); } }   // 0x2c0
        bool _bWorldGeometry; public bool bWorldGeometry { get => Obj is null ? _bWorldGeometry : DenseZ(3, K_bWorldGeometry); set { if (Obj is null) _bWorldGeometry = value; else UEHp3View.Set(Obj, K_bWorldGeometry, value); } }   // 0x70
        bool _bOnlyAffectPawns; public bool bOnlyAffectPawns { get => Obj is null ? _bOnlyAffectPawns : DenseZ(1, K_bOnlyAffectPawns); set { if (Obj is null) _bOnlyAffectPawns = value; else UEHp3View.Set(Obj, K_bOnlyAffectPawns, value); } }   // 0x70
        bool _bAcceptsProjectors; public bool bAcceptsProjectors { get => Obj is null ? _bAcceptsProjectors : DenseZ(2, K_bAcceptsProjectors); set { if (Obj is null) _bAcceptsProjectors = value; else UEHp3View.Set(Obj, K_bAcceptsProjectors, value); } }   // 0x70
        bool _bShadowCast; public bool bShadowCast { get => Obj is null ? _bShadowCast : DenseZ(0, K_bShadowCast); set { if (Obj is null) _bShadowCast = value; else UEHp3View.Set(Obj, K_bShadowCast, value); } }   // 0x2c0
        bool _bIgnoreEncroachers; public bool bIgnoreEncroachers { get => Obj is null ? _bIgnoreEncroachers : DenseZ(11, K_bIgnoreEncroachers); set { if (Obj is null) _bIgnoreEncroachers = value; else UEHp3View.Set(Obj, K_bIgnoreEncroachers, value); } }   // 0x78
        bool _bWasSNFiltered; public bool bWasSNFiltered { get => Obj is null ? _bWasSNFiltered : UEHp3View.Z(Obj, K_bWasSNFiltered); set { if (Obj is null) _bWasSNFiltered = value; else UEHp3View.Set(Obj, K_bWasSNFiltered, value); } }   // 0x78
        bool _bCollideActors; public bool bCollideActors { get => Obj is null ? _bCollideActors : DenseZ(10, K_bCollideActors); set { if (Obj is null) _bCollideActors = value; else UEHp3View.Set(Obj, K_bCollideActors, value); } }   // 0x2ec
        bool _bCollideWorld; public bool bCollideWorld { get => Obj is null ? _bCollideWorld : DenseZ(9, K_bCollideWorld); set { if (Obj is null) _bCollideWorld = value; else UEHp3View.Set(Obj, K_bCollideWorld, value); } }   // 0x2ec
        bool _bBlockActors; public bool bBlockActors { get => Obj is null ? _bBlockActors : DenseZ(5, K_bBlockActors); set { if (Obj is null) _bBlockActors = value; else UEHp3View.Set(Obj, K_bBlockActors, value); } }   // 0x2ec
        bool _bBlockPlayers; public bool bBlockPlayers { get => Obj is null ? _bBlockPlayers : DenseZ(6, K_bBlockPlayers); set { if (Obj is null) _bBlockPlayers = value; else UEHp3View.Set(Obj, K_bBlockPlayers, value); } }   // 0x2ec
        bool _bProjTarget; public bool bProjTarget { get => Obj is null ? _bProjTarget : DenseZ(4, K_bProjTarget); set { if (Obj is null) _bProjTarget = value; else UEHp3View.Set(Obj, K_bProjTarget, value); } }   // 0x2ec
        bool _bBlockZeroExtentTraces; public bool bBlockZeroExtentTraces { get => Obj is null ? _bBlockZeroExtentTraces : DenseZ(7, K_bBlockZeroExtentTraces); set { if (Obj is null) _bBlockZeroExtentTraces = value; else UEHp3View.Set(Obj, K_bBlockZeroExtentTraces, value); } }   // 0x2ec
        bool _bBlockNonZeroExtentTraces; public bool bBlockNonZeroExtentTraces { get => Obj is null ? _bBlockNonZeroExtentTraces : DenseZ(8, K_bBlockNonZeroExtentTraces); set { if (Obj is null) _bBlockNonZeroExtentTraces = value; else UEHp3View.Set(Obj, K_bBlockNonZeroExtentTraces, value); } }   // 0x2ec
        bool _bBlockKarma; public bool bBlockKarma { get => Obj is null ? _bBlockKarma : UEHp3View.Z(Obj, K_bBlockKarma); set { if (Obj is null) _bBlockKarma = value; else UEHp3View.Set(Obj, K_bBlockKarma, value); } }   // 0x2ec
        bool _bUseCylinderCollision; public bool bUseCylinderCollision { get => Obj is null ? _bUseCylinderCollision : UEHp3View.Z(Obj, K_bUseCylinderCollision); set { if (Obj is null) _bUseCylinderCollision = value; else UEHp3View.Set(Obj, K_bUseCylinderCollision, value); } }   // 0x2ec bit 0x400
        float _drawScale = 1f; public float DrawScale { get => Obj is null ? _drawScale : UEHp3View.F(Obj, K_DrawScale); set { if (Obj is null) _drawScale = value; else UEHp3View.Set(Obj, K_DrawScale, value); } }   // 0x268
        Vector3 _drawScale3D = new Vector3(1f, 1f, 1f); public Vector3 DrawScale3D { get => Obj is null ? _drawScale3D : UEHp3View.V(Obj, K_DrawScale3D); set { if (Obj is null) _drawScale3D = value; else UEHp3View.Set(Obj, K_DrawScale3D, value); } }   // 0x26c
        Vector3 _prePivot; public Vector3 PrePivot { get => Obj is null ? _prePivot : UEHp3View.V(Obj, K_PrePivot); set { if (Obj is null) _prePivot = value; else UEHp3View.Set(Obj, K_PrePivot, value); } }   // 0x278
        // Derived from the object when bound: StaticMesh (0x44), Mesh (0xb8), Brush (0x264) not null; Skins (0x284, Num 0x288)
        // and Skins(0); UObject::IsA against APawn, AProjector, AFluidSurfaceInfo, AKConstraint (their PrivateStaticClass).
        bool _hasStaticMesh, _hasMesh, _hasBrush; object[] _skins; object _firstSkin;
        bool _isPawnClass, _isNavigationPointClass, _isProjectorClass, _isFluidSurfaceClass, _isKConstraintClass;
        public bool HasStaticMesh { get => Obj is null ? _hasStaticMesh : DenseNotNull(14, K_StaticMesh); set => Unbound(_hasStaticMesh = value); }
        public bool HasMesh { get => Obj is null ? _hasMesh : DenseNotNull(15, K_Mesh); set => Unbound(_hasMesh = value); }
        public bool HasBrush { get => Obj is null ? _hasBrush : DenseNotNull(16, K_Brush); set => Unbound(_hasBrush = value); }
        public object[] Skins { get => Obj is null ? _skins : (UEHp3View.Get(Obj, K_Skins) as System.Collections.IList) is { } l ? System.Linq.Enumerable.ToArray(System.Linq.Enumerable.Cast<object>(l)) : Array.Empty<object>(); set => Unbound(_skins = value); }
        public object FirstSkin { get => Obj is null ? _firstSkin : Skins is { Length: > 0 } s ? s[0] : null; set => Unbound(_firstSkin = value); }
        public bool IsPawnClass { get => Obj is null ? _isPawnClass : UEHp3View.IsA(Obj, "Pawn"); set => Unbound(_isPawnClass = value); }
        public bool IsNavigationPointClass { get => Obj is null ? _isNavigationPointClass : UEHp3View.IsA(Obj, "NavigationPoint"); set => Unbound(_isNavigationPointClass = value); }
        public bool IsProjectorClass { get => Obj is null ? _isProjectorClass : UEHp3View.IsA(Obj, "Projector"); set => Unbound(_isProjectorClass = value); }
        public bool IsFluidSurfaceClass { get => Obj is null ? _isFluidSurfaceClass : UEHp3View.IsA(Obj, "FluidSurfaceInfo"); set => Unbound(_isFluidSurfaceClass = value); }
        public bool IsKConstraintClass { get => Obj is null ? _isKConstraintClass : UEHp3View.IsA(Obj, "KConstraint"); set => Unbound(_isKConstraintClass = value); }
        protected void Unbound(object _) { if (Obj is not null) throw new InvalidOperationException($"{Name}: a derived field of a bound actor is its object's"); }
        // AActor vtable +0x148 returns an object (read by UStaticMesh::GetCollisionBoundingBox): the Karma body. No placed
        // actor has one (stage 1 census); not derived.
        public bool HasKarmaBody;
        // XLevel (0xa0) is null, or its LevelInfo's flag at 0x520 bit 0x1 is set (ShippedLayout: bDoneLoading): AddActor
        // then stores the actor in ONE node (SingleNodeFilter), otherwise in every leaf it touches.
        bool _levelSingleNodeFilter = true;
        public bool LevelSingleNodeFilter { get => Obj is null ? _levelSingleNodeFilter : Level?.Obj is not { } li || UEHp3View.Z(li, K_bDoneLoading); set => Unbound(_levelSingleNodeFilter = value); }
        // AActor::GetPrimitive [HP3 0x103e27c0]: Engine+0x4c when CollideType == 1, else Mesh, StaticMesh, AntiPortal
        // (0x29c), else Engine->Cylinder (Engine+0x48). Bound: resolved by the level's loader (UEHp3ActorViews.PrimitiveOf).
        UEOctreePrimitive _primitive;
        public UEOctreePrimitive Primitive { get => Obj is null ? _primitive : Views.PrimitiveOf(Obj); set => Unbound(_primitive = value); }

        // ── Dense reads of a bound actor's collision fields (perf, 2026-12-17) ──
        // The octree's candidate filters (ShouldTrace, IsBlockedBy, IsOwnedBy, the bBlock*Traces tests) read these fields of
        // every first-seen candidate through the property bag. The values are kept here per field, used only while the
        // object's bag and its value Version are those at the read (UEProps.Version: every write that changes a value moves
        // it; none of these keys is version-blind or written unversioned); otherwise the field is read again from the bag at
        // that moment. A cache of the object's state, never an owner. HP3_COLL_DENSE_VERIFY=1 re-reads every cached answer
        // and throws on a difference.
        static readonly bool DenseVerify = Environment.GetEnvironmentVariable("HP3_COLL_DENSE_VERIFY") == "1";
        UEProps _denseProps;
        int _denseVersion;
        uint _denseHave, _denseBits;
        byte _denseDrawType, _densePhysics;
        UEOctreeActor _denseOwner, _denseLevel;

        bool DenseHas(int bit)
        {
            UEProps p = Obj.Props;
            if (!ReferenceEquals(p, _denseProps) || p.Version != _denseVersion)
            {
                _denseProps = p; _denseVersion = p.Version; _denseHave = 0;
                return false;
            }
            return (_denseHave & (1u << bit)) != 0;
        }
        void DenseStale(int key, object cached, object read)
            => throw new InvalidOperationException($"HP3 collision dense: stale {UEPropKeys.Name(key)} of {Name}: cached {cached}, bag {read}");
        bool DenseZ(int bit, int key)
        {
            uint m = 1u << bit;
            if (DenseHas(bit))
            {
                bool c = (_denseBits & m) != 0;
                if (DenseVerify && c != UEHp3View.Z(Obj, key)) DenseStale(key, c, !c);
                return c;
            }
            bool v = UEHp3View.Z(Obj, key);
            _denseBits = v ? _denseBits | m : _denseBits & ~m;
            _denseHave |= m;
            return v;
        }
        bool DenseNotNull(int bit, int key)
        {
            uint m = 1u << bit;
            if (DenseHas(bit))
            {
                bool c = (_denseBits & m) != 0;
                if (DenseVerify && c != (UEHp3View.Get(Obj, key) != null)) DenseStale(key, c, !c);
                return c;
            }
            bool v = UEHp3View.Get(Obj, key) != null;
            _denseBits = v ? _denseBits | m : _denseBits & ~m;
            _denseHave |= m;
            return v;
        }
        byte DenseB(int bit, int key)
        {
            ref byte slot = ref key == K_DrawType ? ref _denseDrawType : ref _densePhysics;
            if (DenseHas(bit))
            {
                if (DenseVerify && slot != UEHp3View.B(Obj, key)) DenseStale(key, slot, UEHp3View.B(Obj, key));
                return slot;
            }
            slot = UEHp3View.B(Obj, key);
            _denseHave |= 1u << bit;
            return slot;
        }
        UEOctreeActor DenseActor(int bit, int key)
        {
            ref UEOctreeActor slot = ref key == K_Owner ? ref _denseOwner : ref _denseLevel;
            if (DenseHas(bit))
            {
                if (DenseVerify && !ReferenceEquals(slot, Views.Octree(UEHp3View.Get(Obj, key) as UEObject)))
                    DenseStale(key, slot?.Name, Views.Octree(UEHp3View.Get(Obj, key) as UEObject)?.Name);
                return slot;
            }
            slot = Views.Octree(UEHp3View.Get(Obj, key) as UEObject);
            _denseHave |= 1u << bit;
            return slot;
        }

        // CollisionTag is the octree's first-sight mark: a native int (saved with the actor, as the original's), no script
        // reads it (HP3 shipped packages: the name is only in Engine.u, at its declaration), and no Version-keyed cache reads
        // it, so its writes do not move the bag's Version (they would make every candidate's dense fields stale at each
        // query). The tag is kept unboxed in the bag (UEProps.PutUnversioned).

        static readonly int K_Base = UEHp3View.Key("Base");
        static readonly int K_ColLocation = UEHp3View.Key("ColLocation");
        static readonly int K_CollideType = UEHp3View.Key("CollideType");
        static readonly int K_CollisionHeight = UEHp3View.Key("CollisionHeight");
        static readonly int K_CollisionRadius = UEHp3View.Key("CollisionRadius");
        static readonly int K_CollisionTag = UEHp3View.Key("CollisionTag");
        static readonly int K_CollisionWidth = UEHp3View.Key("CollisionWidth");
        static readonly int K_DrawScale = UEHp3View.Key("DrawScale");
        static readonly int K_DrawScale3D = UEHp3View.Key("DrawScale3D");
        static readonly int K_DrawType = UEHp3View.Key("DrawType");
        static readonly int K_JoinedTag = UEHp3View.Key("JoinedTag");
        static readonly int K_Level = UEHp3View.Key("Level");
        static readonly int K_Location = UEHp3View.Key("Location");
        static readonly int K_Owner = UEHp3View.Key("Owner");
        static readonly int K_Physics = UEHp3View.Key("Physics");
        static readonly int K_PrePivot = UEHp3View.Key("PrePivot");
        static readonly int K_Rotation = UEHp3View.Key("Rotation");
        static readonly int K_bAcceptsProjectors = UEHp3View.Key("bAcceptsProjectors");
        static readonly int K_bBlockActors = UEHp3View.Key("bBlockActors");
        static readonly int K_bBlockKarma = UEHp3View.Key("bBlockKarma");
        static readonly int K_bBlockNonZeroExtentTraces = UEHp3View.Key("bBlockNonZeroExtentTraces");
        static readonly int K_bBlockPlayers = UEHp3View.Key("bBlockPlayers");
        static readonly int K_bBlockZeroExtentTraces = UEHp3View.Key("bBlockZeroExtentTraces");
        static readonly int K_bCollideActors = UEHp3View.Key("bCollideActors");
        static readonly int K_bCollideWorld = UEHp3View.Key("bCollideWorld");
        static readonly int K_bDeleteMe = UEHp3View.Key("bDeleteMe");
        static readonly int K_bIgnoreEncroachers = UEHp3View.Key("bIgnoreEncroachers");
        static readonly int K_bOnlyAffectPawns = UEHp3View.Key("bOnlyAffectPawns");
        static readonly int K_bPendingDelete = UEHp3View.Key("bPendingDelete");
        static readonly int K_bProjTarget = UEHp3View.Key("bProjTarget");
        static readonly int K_bShadowCast = UEHp3View.Key("bShadowCast");
        static readonly int K_bUseCylinderCollision = UEHp3View.Key("bUseCylinderCollision");
        static readonly int K_bWasSNFiltered = UEHp3View.Key("bWasSNFiltered");
        static readonly int K_bWorldGeometry = UEHp3View.Key("bWorldGeometry");
        static readonly int K_Name = UEHp3View.Key("Name"), K_StaticMesh = UEHp3View.Key("StaticMesh"), K_Mesh = UEHp3View.Key("Mesh"),
            K_Brush = UEHp3View.Key("Brush"), K_Skins = UEHp3View.Key("Skins"), K_bDoneLoading = UEHp3View.Key("bDoneLoading"),
            K_AttachmentBone = UEHp3View.Key("AttachmentBone"), K_AntiPortal = UEHp3View.Key("AntiPortal"), K_HardRelMatrix = UEHp3View.Key("HardRelMatrix"),
            K_Region = UEHp3View.Key("Region");

        public readonly List<UEOctreeNode> OctreeNodes = new();   // 0xfc
        public UEOctreeBox OctreeBox;                              // 0x108
        public Vector3 OctreeBoxCenter, OctreeBoxRadii;            // 0x124, 0x130

        // AActor vtable [HP3 ??_7AActor@@6B@ 0x10657d60]: +0x70 GetPlayerPawn (not null), +0x180 IsABrush,
        // +0x184 IsAMover, +0x188 IsAVolume, +0x18c IsAPlayerController, +0x190 IsAPawn, +0x194 IsAProjectile.
        public virtual bool HasPlayerPawn() => false;
        public virtual bool IsABrush() => false;
        public virtual bool IsAMover() => false;
        public virtual bool IsAVolume() => false;
        public virtual bool IsAPlayerController() => false;
        public virtual bool IsAPawn() => false;
        public virtual bool IsAProjectile() => false;

        public UEOctreePrimitive GetPrimitive() => Primitive;

        // Original: Engine.dll ?GetSkin@AActor@@UAEPAVUMaterial@@H@Z [HP3 0x103e1d00] (no test for a negative index)
        public object GetSkin(int index) => Skins != null && index < Skins.Length ? Skins[index] : null;

        // Original: Engine.dll ?GetCylinderExtent@AActor@@QBE?AVFVector@@XZ [HP3 0x103218c0]
        public Vector3 GetCylinderExtent() =>
            new Vector3(CollisionRadius, CollideType == 1 && CollisionWidth != 0f ? CollisionWidth : CollisionRadius, CollisionHeight);

        // Original: Engine.dll ?IsOwnedBy@AActor@@QBEHPBV1@@Z [HP3 0x1033b5c0] (called with a null `this` by the octree)
        public static bool IsOwnedBy(UEOctreeActor actor, UEOctreeActor test)
        {
            for (; actor != null; actor = actor.Owner)
                if (actor == test) return true;
            return false;
        }

        // Original: Engine.dll ?IsJoinedTo@AActor@@QBEHPBV1@@Z [HP3 0x103da5a0]
        public bool IsJoinedTo(UEOctreeActor other)
        {
            for (UEOctreeActor a = this; a != null; a = a.Base)
            {
                if (a == other) return true;
                if (other != null && a.JoinedTag == other.JoinedTag && a.JoinedTag != 0) return true;
            }
            return false;
        }

        // Original: Engine.dll not exported: FUN_1033b550 [HP3 0x1033b550] (thunk 0x103045cf; called by
        // AActor::IsBlockedBy and IsOverlapping, inlined in FOctreeNode::ActorEncroachmentCheck)
        public bool IsEncroacher() =>
            bCollideActors && ((HasStaticMesh && IsAMover()) || Physics == 14 || (Physics == 13 && !IsKConstraintClass));

        // Original: Engine.dll not exported: FUN_1033b520 [HP3 0x1033b520] (thunk 0x1030487c, called by IsOverlapping)
        bool IsVolumeBrush() => HasBrush && IsAVolume();

        // Original: Engine.dll ?ShouldTrace@AActor@@UAEHPAV1@K@Z [HP3 0x103e2d80]
        // The APawn, AMover, AVolume and AProjector overrides are not ported yet.
        public virtual bool ShouldTrace(UEOctreeActor source, uint traceFlags)
        {
            if (Level != null && this != Level && !bShadowCast && (traceFlags & 0x100) != 0) return false;
            if (source != null && source.bOnlyAffectPawns) return false;
            if (bOnlyAffectPawns && source != null && !source.IsAPawn()) return false;
            if ((traceFlags & 0x8000) != 0) return bAcceptsProjectors;
            if ((traceFlags & 0x2000) != 0 && ((HasStaticMesh && DrawType == 8) || (HasMesh && DrawType == 2))) return true;
            if ((traceFlags & 0x100) != 0) return bShadowCast;
            if (bWorldGeometry) return (traceFlags & 0x80) != 0;
            if ((traceFlags & 0x10) == 0) return false;
            if ((traceFlags & 0x20) != 0) return bProjTarget || (bBlockActors && bBlockPlayers);
            if ((traceFlags & 0x40) == 0) return true;
            return source != null && source.IsBlockedBy(this);
        }

        // Original: Engine.dll ?IsBlockedBy@AActor@@QBEHPBV1@@Z [HP3 0x103e2910]
        public bool IsBlockedBy(UEOctreeActor other)
        {
            if (other.bWorldGeometry) return bCollideWorld;
            if (IsEncroacher() && other.bIgnoreEncroachers) return false;
            if (other.IsEncroacher() && bIgnoreEncroachers) return false;
            if ((other.HasBrush && other.IsABrush()) || other.IsEncroacher())
            {
                if (other.HasStaticMesh && other.IsAMover() && IsAPlayerController()) return false;
                if (!bCollideWorld) return false;
                return HasPlayerPawn() ? other.bBlockPlayers : other.bBlockActors;
            }
            if ((HasBrush && IsABrush()) || IsEncroacher())
            {
                if (HasStaticMesh && IsAMover() && other.IsAPlayerController()) return false;
                if (!other.bCollideWorld) return false;
                return other.HasPlayerPawn() ? bBlockPlayers : bBlockActors;
            }
            if (!(HasPlayerPawn() || IsAProjectile() ? other.bBlockPlayers : other.bBlockActors)) return false;
            return other.HasPlayerPawn() || other.IsAProjectile() ? bBlockPlayers : bBlockActors;
        }

        // Original: Engine.dll ?IsOverlapping@AActor@@QAEHPAV1@PAUFCheckResult@@@Z [HP3 0x103e2450]
        public bool IsOverlapping(UEOctreeActor other, UEOctreeCheckResult result, UEOctreePrimitive ownPrimitive = null)
        {
            if (HasBrush && IsABrush() && other.HasBrush && other.IsABrush()) return false;
            if (other == Level || this == other) return false;
            if (IsEncroacher() && other.IsEncroacher()) return false;
            if (IsJoinedTo(other) || other.IsJoinedTo(this)) return false;
            if (bOnlyAffectPawns && !other.IsPawnClass) return false;
            if (other.bOnlyAffectPawns && !IsPawnClass) return false;
            if (!bBlockNonZeroExtentTraces || !other.bBlockNonZeroExtentTraces) return false;
            UEOctreeActor prim, cyl;   // prim's primitive is point-checked with cyl's encroach centre and extent
            if (IsProjectorClass) { prim = this; cyl = other; }
            else if (other.IsProjectorClass) { prim = other; cyl = this; }
            else if (IsVolumeBrush() || IsFluidSurfaceClass) { prim = this; cyl = other; }
            else if (other.IsVolumeBrush() || other.IsFluidSurfaceClass) { prim = other; cyl = this; }
            else if (IsEncroacher()) { prim = this; cyl = other; }
            else if (other.IsEncroacher()) { prim = other; cyl = this; }
            else
            {
                // 0x103e25c5: two cylinders, squares compared in the register.
                X53 dz = R(X(Location.z) - X(other.Location.z)), hs = R(X(other.CollisionHeight) + X(CollisionHeight));
                if ((X53.Fcom(R(hs * hs), R(dz * dz)) & 0x41) != 0) return false;
                X53 dx = R(X(Location.x) - X(other.Location.x)), dy = R(X(Location.y) - X(other.Location.y));
                X53 rs = R(X(other.CollisionRadius) + X(CollisionRadius));
                return (X53.Fcom(R(rs * rs), R(R(dy * dy) + R(dx * dx))) & 0x41) == 0;
            }
            UEOctreePrimitive Of(UEOctreeActor x) => x == this && ownPrimitive != null ? ownPrimitive : x.GetPrimitive();
            UEOctreePrimitive cp = Of(cyl);
            Vector3 extent = cp.GetEncroachExtent(cyl), centre = cp.GetEncroachCenter(cyl);
            return Of(prim).PointCheck(result ?? UEOctreeCheckResult.Take(), prim, centre, extent, 0);
        }

        static X53 X(float v) => X53.From(v);
        static X53 R(X53 v) => X53.Round53(v);
    }

    // UCollBox (Engine+0x4c): the primitive of an actor with CollideType == 1 - a box of (CollisionRadius, CollisionWidth
    // or CollisionRadius, CollisionHeight) turned by the actor's Rotation. The bodies are HP1/HP2's UBox (ActorBoxTrace),
    // run at this game's precision; the result's Time of a point check is the depth the worker leaves there.
    public sealed class UEHp3CollBoxPrimitive : UEOctreePrimitive
    {
        public static readonly UEHp3CollBoxPrimitive Instance = new();

        // Original: Engine.dll ?GetCollisionExtent@UCollBox@@UBE?AVFVector@@PBVAActor@@@Z [HP3 0x1048c650]
        static Vector3 Half(UEOctreeActor o) => new Vector3(o.CollisionRadius, o.CollisionWidth != 0f ? o.CollisionWidth : o.CollisionRadius, o.CollisionHeight);
        static Vector3 Neg(Vector3 v) => new Vector3(-v.x, -v.y, -v.z);

        public override bool PointCheck(UEOctreeCheckResult r, UEOctreeActor o, Vector3 location, Vector3 extent, uint extraNodeFlags)
            => Put(r, o, ActorBoxTrace.PointCheckDepth(location, extent, o.Location, Neg(Half(o)), Half(o), o.Rotation));

        public override bool LineCheck(UEOctreeCheckResult r, UEOctreeActor o, Vector3 end, Vector3 start, Vector3 extent, uint extraNodeFlags, uint traceFlags)
            => Put(r, o, ActorBoxTrace.LineCheck(start, end, extent, o.Location, Neg(Half(o)), Half(o), o.Rotation));

        static bool Put(UEOctreeCheckResult r, UEOctreeActor o, ActorHit hit)
        {
            if (!hit.Blocked) return false;
            r.Time = hit.Time; r.Location = hit.Location; r.Normal = hit.Normal; r.Actor = o;
            return true;
        }

        // Original: Engine.dll ?GetCollisionBoundingBox@UCollBox@@UBE?AVFBox@@PBVAActor@@_N@Z [HP3 0x1048c4e0] (the world
        // form, bool = true: the box through AActor::ToWorld [HP3 0x103214c0])
        public override UEOctreeBox GetCollisionBoundingBox(UEOctreeActor o)
        {
            Vector3 h = Half(o);
            (Vector3 min, Vector3 max) = HashBoxes.OrientedLocalBox(h.x, h.y, h.z, o.Location, o.Rotation.Pitch, o.Rotation.Yaw, o.Rotation.Roll);
            return new UEOctreeBox(min, max);
        }
    }

    // UPrimitive's own bodies: the actor's collision cylinder (Engine->Cylinder).
    public sealed class UEOctreeCylinderPrimitive : UEOctreePrimitive
    {
        public static readonly UEOctreeCylinderPrimitive Instance = new();
        public UEOctreeBox BoundingBox;   // UPrimitive+0x2c, returned for a null owner

        static X53 X(float v) => X53.From(v);
        static X53 R(X53 v) => X53.Round53(v);
        static float F(X53 v) => X53.Round53(v).ToFloat();
        // st0 = a compared with b: `test ah,0x41` clear (above, ordered) and `test ah,5` == C0 (below, ordered).
        static bool Gt(X53 a, X53 b) => (X53.Fcom(a, b) & 0x41) == 0;
        static bool Lt(X53 a, X53 b) => (X53.Fcom(a, b) & 5) == 1;
        static readonly float VerticalA = BitConverter.Int32BitsToSingle(0x322bcc76);   // 0x1066fee8

        // Original: Engine.dll not exported: FUN_103dab80 [HP3 0x103dab80] (thunk 0x1030461f, called by UPrimitive::LineCheck)
        static float MaxF(float a, float b) => a < b || float.IsNaN(a) || float.IsNaN(b) ? b : a;
        // Original: Engine.dll not exported: FUN_103ba540 [HP3 0x103ba540] (thunk 0x1030baff, called by UPrimitive::LineCheck)
        static float MinF(float a, float b) => a > b || float.IsNaN(a) || float.IsNaN(b) ? b : a;
        // Original: Engine.dll not exported: FUN_10345050 [HP3 0x10345050] (thunk 0x1030433b, called by UPrimitive::LineCheck)
        internal static float Clamp(float x, float lo, float hi) => x < lo ? lo : x < hi ? x : hi;

        static X53 SizeSquared(Vector3 v) => R(R(R(X(v.x) * X(v.x)) + R(X(v.y) * X(v.y))) + R(X(v.z) * X(v.z)));

        // Original: Core.dll ?SafeNormal@FVector@@QBE?AV1@XZ [HP3 0x101337f0]
        internal static Vector3 SafeNormal(Vector3 v)
        {
            X53 m = SizeSquared(v);
            if ((X53.Fcom(m, X53.From(1e-8)) & 5) == 1) return default;
            X53 inv = X53.Div53(X(1f), R(X53.Sqrt53(X53.From(m.ToDouble()))));
            float invF = inv.ToFloat();   // fst dword: x and y use the float, z the register
            return new Vector3(F(X(invF) * X(v.x)), F(X(invF) * X(v.y)), F(inv * X(v.z)));
        }

        // Original: Core.dll ?Normalize@FVector@@QAEHXZ [HP3 0x10104270]
        internal static Vector3 Normalize(Vector3 v)
        {
            X53 m = SizeSquared(v);
            if ((X53.Fcom(m, X53.From(1e-8)) & 1) != 0) return v;
            X53 inv = X53.Div53(X53.From(1.0), R(X53.Sqrt53(X53.From(m.ToDouble()))));
            return new Vector3(F(inv * X(v.x)), F(inv * X(v.y)), F(inv * X(v.z)));
        }

        // Original: Engine.dll ?GetCollisionBoundingBox@UPrimitive@@UBE?AVFBox@@PBVAActor@@@Z [HP3 0x1048bf50]
        public override UEOctreeBox GetCollisionBoundingBox(UEOctreeActor o)
        {
            if (o == null) return BoundingBox;
            X53 h1 = R(X(o.CollisionHeight) + X(1f));       // stays in the register
            float r1 = F(X(o.CollisionRadius) + X(1f));
            Vector3 l = o.Location;
            return new UEOctreeBox(new Vector3(F(X(l.x) - X(r1)), F(X(l.y) - X(r1)), F(X(l.z) - h1)),
                new Vector3(F(X(r1) + X(l.x)), F(X(r1) + X(l.y)), F(h1 + X(l.z))));
        }

        // Original: Engine.dll ?PointCheck@UPrimitive@@UAEHAAUFCheckResult@@PAVAActor@@VFVector@@2K@Z [HP3 0x1048c8f0]
        public override bool PointCheck(UEOctreeCheckResult r, UEOctreeActor o, Vector3 p, Vector3 x, uint extraNodeFlags)
        {
            if (o == null) return false;
            Vector3 l = o.Location;
            X53 dz = R(X(l.z) - X(p.z)), hs = R(X(x.z) + X(o.CollisionHeight));
            if ((X53.Fcom(R(hs * hs), R(dz * dz)) & 0x41) != 0) return false;
            X53 dx = R(X(l.x) - X(p.x)), dy = R(X(l.y) - X(p.y)), rs = R(X(x.x) + X(o.CollisionRadius));
            if ((X53.Fcom(R(rs * rs), R(R(dy * dy) + R(dx * dx))) & 0x41) != 0) return false;
            r.Actor = o;
            r.Normal = SafeNormal(new Vector3(F(X(p.x) - X(l.x)), F(X(p.y) - X(l.y)), F(X(p.z) - X(l.z))));
            if (r.Normal.z < -0.5 || r.Normal.z > 0.5)
            {
                // 0x1048c9e6 and 0x1048ca35: both ends write the same Location.
                r.Location = new Vector3(p.x, p.y, F(X(l.z) - X(x.z)));
                return true;
            }
            Vector3 w = SafeNormal(new Vector3(r.Normal.x, r.Normal.y, F(X(r.Normal.z) * X(0f))));
            // Original: Engine.dll not exported: FUN_1031a3f0 [HP3 0x1031a3f0] (thunk 0x1030ba14): float * FVector
            Vector3 q = new Vector3(F(X(x.x) * X(w.x)), F(X(x.x) * X(w.y)), F(X(x.x) * X(w.z)));
            r.Location = new Vector3(F(X(l.x) - X(q.x)), F(X(l.y) - X(q.y)), F(X(F(X(l.z) - X(q.z))) + X(p.z)));
            return true;
        }

        // Original: Engine.dll ?LineCheck@UPrimitive@@UAEHAAUFCheckResult@@PAVAActor@@VFVector@@22KK@Z [HP3 0x1048cbf0]
        // Not HP1/HP2's body (ActorCylinderTrace.LineCheck): the box rejects are inclusive here, there is no Z offset,
        // the slab times go through Max/Min helpers and the square root is stored as a float.
        public override bool LineCheck(UEOctreeCheckResult r, UEOctreeActor o, Vector3 e, Vector3 s, Vector3 x, uint extraNodeFlags, uint traceFlags)
        {
            r.Time = 1f;
            if (o == null) return false;
            Vector3 ce = o.GetCylinderExtent(), l = o.Location;
            float hp = F(X(x.z) + X(ce.z)), ry = F(X(x.y) + X(ce.y));
            X53 rpReg = R(X(x.x) + X(ce.x));
            float rp = rpReg.ToFloat();
            X53 b = R(rpReg + X(l.x));
            if (Gt(X(s.x), b) && Gt(X(e.x), b)) return false;
            b = R(X(l.x) - X(rp));
            if (Lt(X(s.x), b) && Lt(X(e.x), b)) return false;
            b = R(X(ry) + X(l.y));
            if (Gt(X(s.y), b) && Gt(X(e.y), b)) return false;
            b = R(X(l.y) - X(ry));
            if (Lt(X(s.y), b) && Lt(X(e.y), b)) return false;
            float top = F(X(hp) + X(l.z));
            if (s.z > top && e.z > top) return false;
            float bottom = F(X(l.z) - X(hp));
            if (s.z < bottom && e.z < bottom) return false;

            float tmin = 0f, tmax = 1f;
            X53 Slab(float plane) => X53.Div53(R(X(plane) - X(s.z)), R(X(e.z) - X(s.z)));
            if (s.z > top && e.z < top)
            {
                X53 t = Slab(top);
                if (Gt(t, X(0f))) { tmin = MaxF(0f, t.ToFloat()); r.Normal = new Vector3(0f, 0f, 1f); }
            }
            else if (s.z < top && e.z > top) tmax = MinF(1f, Slab(top).ToFloat());
            if (s.z < bottom && e.z > bottom)
            {
                X53 t = Slab(bottom);
                if (Gt(t, X(tmin))) { tmin = MaxF(tmin, t.ToFloat()); r.Normal = new Vector3(0f, 0f, -1f); }
            }
            else if (s.z > bottom && e.z < bottom) tmax = MinF(tmax, Slab(bottom).ToFloat());
            if (tmin >= tmax) return false;

            // 0x1048cec8: rel and dir stay in the register (dir is also stored); a, b, c and disc are stored floats.
            X53 relx = R(X(s.x) - X(l.x)), rely = R(X(s.y) - X(l.y));
            X53 dxr = R(X(e.x) - X(s.x)), dyr = R(X(e.y) - X(s.y));
            float dirx = dxr.ToFloat(), diry = dyr.ToFloat();
            float a = F(R(dyr * dyr) + R(dxr * dxr));
            X53 bs = R(R(dyr * rely) + R(dxr * relx));
            float bq = F(bs + bs);
            float c = F(R(R(rely * rely) + R(relx * relx)) - R(X(rp) * X(rp)));
            float disc = F(R(X(bq) * X(bq)) - R(R(X(c) * X(a)) * X(4f)));

            if (c < 1f && s.z > bottom && s.z < top)
            {
                // Start inside the cylinder: a hit at Time 0 only when moving toward the axis.
                X53 rz = R(X(s.z) - X(l.z));
                float zc = F(X(F(X(e.z) - X(s.z))) * X(0f));
                X53 dot = R(R(R(X(dirx) * relx) + R(X(diry) * rely)) + R(X(zc) * rz));
                if (!Lt(dot, X(-0.1f))) return false;
                r.Location = s;
                r.Time = 0f;
                r.Normal = SafeNormal(new Vector3(relx.ToFloat(), rely.ToFloat(), F(rz * X(0f))));
                r.Actor = o;
                r.Primitive = null;
                r.Material = o.FirstSkin;
                return true;
            }
            if (disc < 0f) return false;
            if (a < VerticalA)
            {
                if (c > 0f) return false;
            }
            else
            {
                float sq = R(X53.Sqrt53(X53.From((double)disc))).ToFloat();
                float inv = X53.Div53(X53.From(0.5), X(a)).ToFloat();
                tmax = MinF(tmax, F(R(X(sq) - X(bq)) * X(inv)));
                X53 t1 = -R(R(X(sq) + X(bq)) * X(inv));
                if (Gt(t1, X(tmin)))
                {
                    tmin = t1.ToFloat();
                    float pz = F(X(F(R(X(e.z) - X(s.z)) * X(tmin))) + X(s.z));
                    float py = F(R(X(diry) * X(tmin)) + X(s.y)), px = F(R(X(dirx) * X(tmin)) + X(s.x));
                    _ = pz;   // the original computes Normal.z from it, then overwrites it with 0
                    r.Normal = Normalize(new Vector3(F(X(px) - X(l.x)), F(X(py) - X(l.y)), 0f));
                }
                if (tmin >= tmax) return false;
            }
            float tm = Clamp(F(X(tmin) - X(0.001f)), 0f, 1f);
            r.Time = tm;
            r.Actor = o;
            r.Primitive = null;
            float dzf = F(X(e.z) - X(s.z));
            r.Location = new Vector3(F(R(X(dirx) * X(tm)) + X(s.x)), F(R(X(diry) * X(tm)) + X(s.y)), F(X(F(X(dzf) * X(tm))) + X(s.z)));
            return true;
        }
    }

    // FOctreeNode (0x10 bytes): Actors (TArray) 0x0, Children (8 nodes or null) 0xc. Child index: 4 = +X, 2 = +Y, 1 = +Z.
    public sealed class UEOctreeNode
    {
        public readonly List<UEOctreeActor> Actors = new();
        public UEOctreeNode[] Children;
    }

    // FCollisionOctree (0x114 bytes). vtable [HP3 ??_7FCollisionOctree@@6B@ 0x1066962c]: +0x4 Tick (empty body
    // 0x1045f810), +0x8 AddActor, +0xc RemoveActor, +0x10 ActorLineCheck, +0x14 ActorPointCheck, +0x18 ActorRadiusCheck,
    // +0x1c ActorEncroachmentCheck, +0x20 ActorOverlapCheck, +0x24 CheckActorNotReferenced (empty body 0x1045f860),
    // +0x28 CheckIsEmpty and +0x2c CheckActorLocations (log only, not ported).
    // Nodes never merge: RemoveActor leaves the children of a split node in place until the octree is destroyed.
    public sealed class UEHp3CollisionOctree
    {
        // A node's bounds: centre and half-size (the FPlane the bodies pass down). Root: 0x10748b14.
        readonly struct Cube
        {
            public readonly float X, Y, Z, W;
            public Cube(float x, float y, float z, float w) { X = x; Y = y; Z = z; W = w; }
        }
        static readonly Cube RootBounds = new(0f, 0f, 0f, 262144f);

        public readonly UEOctreeNode Root = new();
        public Action<string> Warn;                    // GLog lines ("Octree Warning ...")

        // The state of the running query (this+0x8..0xa0).
        int _tag = 0x1fffffff;                         // +0x8, compared with AActor.CollisionTag
        UEOctreeCheckResult _result, _nearest;         // +0xc, +0x8c
        Vector3 _end, _start, _dir, _oneOverDir, _extent;   // +0x14, +0x20, +0x38, +0x44, +0x50
        uint _traceFlags, _extraNodeFlags;             // +0x5c, +0x60
        UEOctreeActor _source;                         // +0x64
        float _radiusSq;                               // +0x68
        UEOctreeBox _box;                              // +0x6c
        bool _onlyBlockKarma;                          // +0x88
        Vector3 _mirrorStart;                          // +0x90: Start with the axes of a negative direction negated
        int _parallel, _mirror;                        // +0x9c (axes the line does not move along), +0xa0

        static X53 X(float v) => X53.From(v);
        static X53 R(X53 v) => X53.Round53(v);
        static float F(X53 v) => X53.Round53(v).ToFloat();
        static X53 Abs(X53 v) => v.IsNegative ? -v : v;

        // Original: Engine.dll not exported: FUN_1045f200 [HP3 0x1045f200] (inlined in every FOctreeNode query, called by
        // FOctreeNode::SingleNodeFilter and ActorZeroExtentLineCheck). One float operation per component.
        static Cube Child(int i, in Cube p)
        {
            float h = p.W * 0.5f;
            return new Cube((((i >> 1) & 2) - 1) * h + p.X, ((i & 2) - 1) * h + p.Y, ((i & 1) * 2 - 1) * h + p.Z, h);
        }

        // Original: Engine.dll not exported: FUN_1045f0a0 [HP3 0x1045f0a0] (called by the point, encroachment and overlap checks)
        static bool BoxesOverlap(in UEOctreeBox a, in UEOctreeBox b) =>
            !(b.Min.x > a.Max.x) && !(a.Min.x > b.Max.x) && !(b.Min.y > a.Max.y) && !(a.Min.y > b.Max.y)
            && !(b.Min.z > a.Max.z) && !(a.Min.z > b.Max.z);

        // Original: Engine.dll not exported: FUN_1045f280 [HP3 0x1045f280] (called by FOctreeNode::MultiNodeFilter and
        // FilterTest): the node's cube lies inside the box. Sum and difference are compared in the register.
        static bool CubeInsideBox(in Cube c, in UEOctreeBox b)
        {
            X53 w = X(c.W);
            return (X53.Fcom(R(X(c.X) - w), X(b.Min.x)) & 5) != 1 && (X53.Fcom(R(X(c.X) + w), X(b.Max.x)) & 0x41) != 0
                && (X53.Fcom(R(X(c.Y) - w), X(b.Min.y)) & 5) != 1 && (X53.Fcom(R(w + X(c.Y)), X(b.Max.y)) & 0x41) != 0
                && (X53.Fcom(R(X(c.Z) - w), X(b.Min.z)) & 5) != 1 && (X53.Fcom(R(X(c.Z) + w), X(b.Max.z)) & 0x41) != 0;
        }

        // Original: Engine.dll not exported: FUN_1045f310 [HP3 0x1045f310] (called by every FOctreeNode query and by
        // MultiNodeFilter): the children a box touches, always in the order 7..0.
        static int ChildrenTouching(in Cube c, in UEOctreeBox b, Span<int> o)
        {
            int n = 0;
            if (b.Max.x > c.X)
            {
                if (b.Max.y > c.Y)
                {
                    if (b.Max.z > c.Z) o[n++] = 7;
                    if (b.Min.z < c.Z) o[n++] = 6;
                }
                if (b.Min.y < c.Y)
                {
                    if (b.Max.z > c.Z) o[n++] = 5;
                    if (b.Min.z < c.Z) o[n++] = 4;
                }
            }
            if (b.Min.x < c.X)
            {
                if (b.Max.y > c.Y)
                {
                    if (b.Max.z > c.Z) o[n++] = 3;
                    if (b.Min.z < c.Z) o[n++] = 2;
                }
                if (b.Min.y < c.Y)
                {
                    if (b.Max.z > c.Z) o[n++] = 1;
                    if (b.Min.z < c.Z) o[n++] = 0;
                }
            }
            return n;
        }

        // Original: Engine.dll not exported: FUN_1045f450 [HP3 0x1045f450] (called by FOctreeNode::SingleNodeFilter and
        // FilterTest): the one child holding the whole box, or -1 when the box crosses a centre plane.
        static int ChildHolding(in UEOctreeBox b, in Cube c)
        {
            int i = 0;
            if (b.Min.x > c.X) i = 4; else if (b.Max.x > c.X) return -1;
            if (b.Min.y > c.Y) i |= 2; else if (b.Max.y > c.Y) return -1;
            if (b.Min.z > c.Z) return i | 1;
            return b.Max.z > c.Z ? -1 : i;
        }

        // Original: Engine.dll not exported: FUN_1045f900 [HP3 0x1045f900] (called by both FOctreeNode line checks): the
        // segment from `start` along _dir against a box (centre, radii); slab times clipped to [0, 1].
        bool LineTouchesBox(Vector3 centre, Vector3 radii)
        {
            float tmin = 0f, tmax = 1f;
            X53 dx = R(X(_start.x) - X(centre.x));                  // stays in the register
            float dy = F(X(_start.y) - X(centre.y)), dz = F(X(_start.z) - X(centre.z));
            if (_dir.x == 0f)
            {
                int f = X53.Fcom(Abs(dx), X(radii.x)) & 0x41;
                if (f == 0 || f == 0x41) return false;
            }
            else if (!Slab(dx, _oneOverDir.x, radii.x, ref tmin, ref tmax)) return false;
            if (_dir.y == 0f)
            {
                // 0x1045fa0a: negated when below zero or unordered, then compared.
                X53 a = X(dy);
                if ((X53.Fcom(a, X(0f)) & 1) != 0) a = -a;
                int f = X53.Fcom(a, X(radii.y)) & 0x41;
                if (f == 0 || f == 0x41) return false;
            }
            else if (!Slab(X(dy), _oneOverDir.y, radii.y, ref tmin, ref tmax)) return false;
            if (_dir.z == 0f)
            {
                int f = X53.Fcom(Abs(X(dz)), X(radii.z)) & 0x41;
                return f != 0 && f != 0x41;
            }
            return Slab(X(dz), _oneOverDir.z, radii.z, ref tmin, ref tmax);
        }

        static bool Slab(X53 d, float inv, float radius, ref float tmin, ref float tmax)
        {
            X53 t = R(d * X(inv)), e = R(X(MathF.Abs(inv)) * X(radius));
            float lo = F((-t) - e);                 // fstp dword
            X53 hi = R(e - t);                   // compared in the register
            if (lo > tmin) tmin = lo;
            if ((X53.Fcom(hi, X(tmax)) & 5) == 1) tmax = hi.ToFloat();
            return !(tmax < tmin);
        }

        void Push(UEOctreeCheckResult r) { r.Next = _result; _result = r; }

        // ---- add / remove ---------------------------------------------------------------------------------------

        // Original: Engine.dll ?AddActor@FCollisionOctree@@UAEXPAVAActor@@@Z [HP3 0x10463470]
        public void AddActor(UEOctreeActor actor)
        {
            if (!actor.bCollideActors) throw new InvalidOperationException("Actor->bCollideActors (UnOctree.cpp 0x5fc)");
            if (actor.bDeleteMe || actor.bPendingDelete) return;
            Vector3 l = actor.Location;
            if (float.IsNaN(l.x) || float.IsNaN(l.y) || float.IsNaN(l.z))
            {
                Warn?.Invoke($"Octree Warning (AddActor): {actor.Name} Has Invalid Location.");
                return;
            }
            if (actor.OctreeNodes.Count > 0)
            {
                Warn?.Invoke($"Octree Warning (AddActor): {actor.Name} Already In Octree.");   // not in the editor
                RemoveActor(actor);
            }
            UEOctreeBox box = actor.GetPrimitive().GetCollisionBoundingBox(actor);
            // FBox::ExpandBy(4.2f) [HP3 Core 0x10105f60], then FBox::GetCenterAndExtents [HP3 Core 0x10106090].
            const float Loose = 4.2f;
            box = new UEOctreeBox(new Vector3(F(X(box.Min.x) - X(Loose)), F(X(box.Min.y) - X(Loose)), F(X(box.Min.z) - X(Loose))),
                new Vector3(F(X(Loose) + X(box.Max.x)), F(X(Loose) + X(box.Max.y)), F(X(Loose) + X(box.Max.z))));
            actor.OctreeBox = box;
            Vector3 ext = new Vector3(F(X(F(X(box.Max.x) - X(box.Min.x))) * X(0.5f)), F(X(F(X(box.Max.y) - X(box.Min.y))) * X(0.5f)),
                F(X(F(X(box.Max.z) - X(box.Min.z))) * X(0.5f)));
            actor.OctreeBoxRadii = ext;
            actor.OctreeBoxCenter = new Vector3(F(X(ext.x) + X(box.Min.x)), F(X(ext.y) + X(box.Min.y)), F(X(ext.z) + X(box.Min.z)));
            if (box.Max.x < -262144f || box.Min.x > 262144f || box.Max.y < -262144f || box.Min.y > 262144f
                || box.Max.z < -262144f || box.Min.z > 262144f)
            {
                Warn?.Invoke($"Octree Warning (AddActor): {actor.Name} Outside World.");
                return;
            }
            actor.bWasSNFiltered = actor.LevelSingleNodeFilter;
            if (actor.bWasSNFiltered) SingleNodeFilter(Root, actor, RootBounds);
            else MultiNodeFilter(Root, actor, RootBounds);
            actor.ColLocation = actor.Location;
        }

        // Original: Engine.dll ?RemoveActor@FCollisionOctree@@UAEXPAVAActor@@@Z [HP3 0x10462ed0]
        public void RemoveActor(UEOctreeActor actor)
        {
            if (!actor.bCollideActors) throw new InvalidOperationException("Actor->bCollideActors (UnOctree.cpp 0x63e)");
            if (!actor.bDeleteMe)
            {
                Vector3 a = actor.Location, c = actor.ColLocation;
                if (a.x != c.x || a.y != c.y || a.z != c.z)
                {
                    if (float.IsNaN(c.x) || float.IsNaN(c.y) || float.IsNaN(c.z))
                        Warn?.Invoke($"Octree Warning (RemoveActor): {actor.Name} has invalid ColLocation");
                    Warn?.Invoke($"Octree Warning (RemoveActor): {actor.Name} moved without proper hashing");
                }
            }
            foreach (UEOctreeNode n in actor.OctreeNodes)
            {
                List<UEOctreeActor> l = n.Actors;   // every entry of the actor, the others in their order (no closure)
                for (int i = l.Count - 1; i >= 0; i--) if (l[i] == actor) l.RemoveAt(i);
            }
            actor.OctreeNodes.Clear();
        }

        // Original: Engine.dll ?SingleNodeFilter@FOctreeNode@@QAEXPAVAActor@@PAVFCollisionOctree@@PBVFPlane@@@Z [HP3 0x10463270]
        void SingleNodeFilter(UEOctreeNode node, UEOctreeActor actor, in Cube bounds)
        {
            int i = ChildHolding(actor.OctreeBox, bounds);
            if (node.Children == null || i == -1) StoreActor(node, actor, bounds);
            else SingleNodeFilter(node.Children[i], actor, Child(i, bounds));
        }

        // Original: Engine.dll ?MultiNodeFilter@FOctreeNode@@QAEXPAVAActor@@PAVFCollisionOctree@@PBVFPlane@@@Z [HP3 0x1045f560]
        void MultiNodeFilter(UEOctreeNode node, UEOctreeActor actor, in Cube bounds)
        {
            if (node.Children == null || CubeInsideBox(bounds, actor.OctreeBox)) { StoreActor(node, actor, bounds); return; }
            Span<int> kids = stackalloc int[8];
            int n = ChildrenTouching(bounds, actor.OctreeBox, kids);
            for (int k = 0; k < n; k++) MultiNodeFilter(node.Children[kids[k]], actor, Child(kids[k], bounds));
        }

        // Original: Engine.dll ?StoreActor@FOctreeNode@@AAEXPAVAActor@@PAVFCollisionOctree@@PBVFPlane@@@Z [HP3 0x10462690]
        // A childless node holding more than 2 actors, whose children would be larger than 100 units (half-size), splits
        // and filters its actors and the new one again, in their stored order.
        void StoreActor(UEOctreeNode node, UEOctreeActor actor, in Cube bounds)
        {
            if (node.Actors.Count > 2 && node.Children == null && bounds.W * 0.5f > 100f) { SplitNode(node, actor, bounds); return; }
            node.Actors.Add(actor);
            actor.OctreeNodes.Add(node);
        }
        // StoreActor's split, in its own method: its lambda's closure was made on every StoreActor call (allocation only)
        void SplitNode(UEOctreeNode node, UEOctreeActor actor, in Cube bounds)
        {
            {
                node.Children = new UEOctreeNode[8];
                for (int i = 0; i < 8; i++) node.Children[i] = new UEOctreeNode();
                var pending = new List<UEOctreeActor>(node.Actors) { actor };
                node.Actors.Clear();
                foreach (UEOctreeActor a in pending)
                {
                    a.OctreeNodes.RemoveAll(x => x == node);
                    if (a.bWasSNFiltered) SingleNodeFilter(node, a, bounds);
                    else MultiNodeFilter(node, a, bounds);
                }
            }
        }

        // ---- queries --------------------------------------------------------------------------------------------

        // Original: Engine.dll ?ActorLineCheck@FCollisionOctree@@UAEPAUFCheckResult@@AAVFMemStack@@VFVector@@11KKPAVAActor@@@Z [HP3 0x10461230]
        // TraceFlags 0x200: stop at the first hit; 0x400: return only the nearest hit.
        public UEOctreeCheckResult ActorLineCheck(Vector3 end, Vector3 start, Vector3 extent, uint traceFlags, uint extraNodeFlags, UEOctreeActor sourceActor)
        {
            _tag++;
            _end = end; _start = start; _extent = extent;
            _traceFlags = traceFlags; _extraNodeFlags = extraNodeFlags; _source = sourceActor;
            _dir = new Vector3(F(X(end.x) - X(start.x)), F(X(end.y) - X(start.y)), F(X(end.z) - X(start.z)));
            _result = null; _nearest = null;
            _oneOverDir = new Vector3(X53.Div53(X(1f), X(_dir.x)).ToFloat(), X53.Div53(X(1f), X(_dir.y)).ToFloat(),
                X53.Div53(X(1f), X(_dir.z)).ToFloat());
            if (extent.x == 0f && extent.y == 0f && extent.z == 0f)
            {
                // Revelles' parametric traversal: the line is mirrored so that its direction is positive on every axis.
                Vector3 d = _dir;
                _mirrorStart = start; _mirror = 0; _parallel = 0;
                if (d.x < 0f) { _mirror = 4; _mirrorStart.x = -_mirrorStart.x; d.x = -d.x; }
                if (d.y < 0f) { _mirrorStart.y = -_mirrorStart.y; _mirror |= 2; d.y = -d.y; }
                if (d.z < 0f) { _mirrorStart.z = -_mirrorStart.z; _mirror |= 1; d.z = -d.z; }
                Cube b = RootBounds;
                Entry(d.x, b.X, b.W, _mirrorStart.x, 4, out float tx0, out float tx1);
                Entry(d.y, b.Y, b.W, _mirrorStart.y, 2, out float ty0, out float ty1);
                Entry(d.z, b.Z, b.W, _mirrorStart.z, 1, out float tz0, out float tz1);
                // 0x10461619: FVector::GetMax of BOTH triples (not the minimum of the exit times).
                if (GetMax(tx0, ty0, tz0) < GetMax(tx1, ty1, tz1)) ZeroExtentLineCheck(Root, tx0, ty0, tz0, tx1, ty1, tz1, b);
                if ((traceFlags & 0x400) != 0)
                {
                    _result = _nearest;
                    if (_result != null) _result.Next = null;
                }
            }
            else
            {
                _box = default;
                _box.Add(start);
                _box.Add(end);
                _box.Min = new Vector3(F(X(_box.Min.x) - X(extent.x)), F(X(_box.Min.y) - X(extent.y)), F(X(_box.Min.z) - X(extent.z)));
                _box.Max = new Vector3(F(X(extent.x) + X(_box.Max.x)), F(X(extent.y) + X(_box.Max.y)), F(X(extent.z) + X(_box.Max.z)));
                NonZeroExtentLineCheck(Root, RootBounds);
            }
            if (_result == null || (traceFlags & 0x400) == 0) return _result;
            // Original: Engine.dll not exported: FUN_1045fb20 [HP3 0x1045fb20] (thunk 0x1030d1ed): the hit with the
            // smallest Time, cut out of the list.
            UEOctreeCheckResult best = null;
            float t = float.MaxValue;
            for (UEOctreeCheckResult c = _result; c != null; c = c.Next)
                if (c.Time < t) { t = c.Time; best = c; }
            if (best != null) best.Next = null;
            return best;
        }

        // 0x10461400..0x10461613: entry and exit times of the root cube on one axis.
        void Entry(float dir, float centre, float half, float mirrorStart, int bit, out float t0, out float t1)
        {
            X53 lo = R(R(X(centre) - X(half)) - X(mirrorStart)), hi = R(R(X(half) + X(centre)) - X(mirrorStart));
            if (dir > 0f)
            {
                X53 inv = X53.Div53(X(1f), X(dir));
                t0 = F(lo * inv); t1 = F(hi * inv);
                return;
            }
            t0 = (X53.Fcom(lo, X(0f)) & 0x41) == 0 ? float.MaxValue : -float.MaxValue;
            t1 = (X53.Fcom(hi, X(0f)) & 0x41) == 0 ? float.MaxValue : -float.MaxValue;
            _parallel |= bit;
        }

        // Original: Core.dll ?GetMax@FVector@@QBEMXZ [HP3 0x1010b940]
        static float GetMax(float x, float y, float z)
        {
            float m = x < y || float.IsNaN(x) || float.IsNaN(y) ? y : x;
            return m < z || float.IsNaN(m) || float.IsNaN(z) ? z : m;
        }

        // Original: Engine.dll not exported: FUN_1045f6e0 [HP3 0x1045f6e0] (called by ActorZeroExtentLineCheck): the
        // first child the mirrored line enters.
        static int FirstNode(float tx0, float ty0, float tz0, float txm, float tym, float tzm)
        {
            int i = 0;
            if (tx0 > ty0)
            {
                if (tx0 > tz0)
                {
                    if (tym < tx0) i = 2;
                    if (tzm < tx0) i |= 1;
                    return i;
                }
            }
            else if (ty0 > tz0)
            {
                if (txm < ty0) i = 4;
                if (tzm < ty0) i |= 1;
                return i;
            }
            if (txm < tz0) i = 4;
            if (tym < tz0) i |= 2;
            return i;
        }

        // Original: Engine.dll not exported: FUN_1045f7c0 [HP3 0x1045f7c0] (called by ActorZeroExtentLineCheck): the
        // child entered through the nearest of three exit planes.
        static int NextNode(float tx, int x, float ty, int y, float tz, int z) => tx < ty ? (tx < tz ? x : z) : (ty < tz ? y : z);

        // Original: Engine.dll ?ActorZeroExtentLineCheck@FOctreeNode@@QAEXPAVFCollisionOctree@@MMMMMMPBVFPlane@@@Z [HP3 0x1045fd50]
        void ZeroExtentLineCheck(UEOctreeNode node, float tx0, float ty0, float tz0, float tx1, float ty1, float tz1, in Cube bounds)
        {
            if (tx1 < 0f || ty1 < 0f || tz1 < 0f) return;
            float maxT = (_traceFlags & 0x400) != 0 && _nearest != null ? _nearest.Time : 1f;
            if (tx0 > maxT || ty0 > maxT || tz0 > maxT) return;
            for (int i = 0; i < node.Actors.Count; i++)
            {
                UEOctreeActor a = node.Actors[i];
                if (a.CollisionTag == _tag) continue;
                a.CollisionTag = _tag;
                if (!a.bBlockZeroExtentTraces || a == _source || UEOctreeActor.IsOwnedBy(_source, a)) continue;
                if (!a.ShouldTrace(_source, _traceFlags) || !LineTouchesBox(a.OctreeBoxCenter, a.OctreeBoxRadii)) continue;
                var hit = UEOctreeCheckResult.Take();
                if (!a.GetPrimitive().LineCheck(hit, a, _end, _start, _extent, _extraNodeFlags, _traceFlags)) continue;
                Push(hit);
                if (_nearest == null || hit.Time < _nearest.Time) _nearest = hit;
                if ((_traceFlags & 0x200) != 0) return;
            }
            if (node.Children == null) return;
            float txm = F(R(X(tx0) + X(tx1)) * X(0.5f)), tym = F(R(X(ty0) + X(ty1)) * X(0.5f)), tzm = F(R(X(tz0) + X(tz1)) * X(0.5f));
            // An axis the line does not move along: the half plane lies before or behind the whole line.
            if ((_parallel & 4) != 0) txm = _mirrorStart.x < bounds.X ? float.MaxValue : -float.MaxValue;
            if ((_parallel & 2) != 0) tym = _mirrorStart.y < bounds.Y ? float.MaxValue : -float.MaxValue;
            if ((_parallel & 1) != 0) tzm = _mirrorStart.z < bounds.Z ? float.MaxValue : -float.MaxValue;
            int cur = FirstNode(tx0, ty0, tz0, txm, tym, tzm);
            do
            {
                int c = _mirror ^ cur;
                UEOctreeNode kid = node.Children[c];
                Cube kb = Child(c, bounds);
                switch (cur)
                {
                    case 0: ZeroExtentLineCheck(kid, tx0, ty0, tz0, txm, tym, tzm, kb); cur = NextNode(txm, 4, tym, 2, tzm, 1); break;
                    case 1: ZeroExtentLineCheck(kid, tx0, ty0, tzm, txm, tym, tz1, kb); cur = NextNode(txm, 5, tym, 3, tz1, 8); break;
                    case 2: ZeroExtentLineCheck(kid, tx0, tym, tz0, txm, ty1, tzm, kb); cur = NextNode(txm, 6, ty1, 8, tzm, 3); break;
                    case 3: ZeroExtentLineCheck(kid, tx0, tym, tzm, txm, ty1, tz1, kb); cur = NextNode(txm, 7, ty1, 8, tz1, 8); break;
                    case 4: ZeroExtentLineCheck(kid, txm, ty0, tz0, tx1, tym, tzm, kb); cur = NextNode(tx1, 8, tym, 6, tzm, 5); break;
                    case 5: ZeroExtentLineCheck(kid, txm, ty0, tzm, tx1, tym, tz1, kb); cur = NextNode(tx1, 8, tym, 7, tz1, 8); break;
                    case 6: ZeroExtentLineCheck(kid, txm, tym, tz0, tx1, ty1, tzm, kb); cur = NextNode(tx1, 8, ty1, 8, tzm, 7); break;
                    default: ZeroExtentLineCheck(kid, txm, tym, tzm, tx1, ty1, tz1, kb); return;
                }
            } while (cur < 8);
        }

        // Original: Engine.dll ?ActorNonZeroExtentLineCheck@FOctreeNode@@QAEXPAVFCollisionOctree@@PBVFPlane@@@Z [HP3 0x10460480]
        void NonZeroExtentLineCheck(UEOctreeNode node, in Cube bounds)
        {
            for (int i = 0; i < node.Actors.Count; i++)
            {
                UEOctreeActor a = node.Actors[i];
                if (a.CollisionTag == _tag) continue;
                a.CollisionTag = _tag;
                if (!a.bBlockNonZeroExtentTraces || a == _source || UEOctreeActor.IsOwnedBy(_source, a)) continue;
                if (!a.ShouldTrace(_source, _traceFlags)) continue;
                Vector3 r = a.OctreeBoxRadii;
                if (!LineTouchesBox(a.OctreeBoxCenter, new Vector3(F(X(_extent.x) + X(r.x)), F(X(_extent.y) + X(r.y)), F(X(_extent.z) + X(r.z))))) continue;
                var hit = UEOctreeCheckResult.Take();
                if (!a.GetPrimitive().LineCheck(hit, a, _end, _start, _extent, _extraNodeFlags, _traceFlags)) continue;
                Push(hit);
                if ((_traceFlags & 0x200) != 0) return;
            }
            if (node.Children == null) return;
            Span<int> kids = stackalloc int[8];
            int n = ChildrenTouching(bounds, _box, kids);
            for (int k = 0; k < n; k++)
            {
                Cube kb = Child(kids[k], bounds);
                var radii = new Vector3(F(X(kb.W) + X(_extent.x)), F(X(kb.W) + X(_extent.y)), F(X(kb.W) + X(_extent.z)));
                if (!LineTouchesBox(new Vector3(kb.X, kb.Y, kb.Z), radii)) continue;
                NonZeroExtentLineCheck(node.Children[kids[k]], kb);
                if (_result != null && (_traceFlags & 0x200) != 0) return;
            }
        }

        // Original: Engine.dll ?ActorPointCheck@FCollisionOctree@@UAEPAUFCheckResult@@AAVFMemStack@@VFVector@@1KKH@Z [HP3 0x104618e0]
        public UEOctreeCheckResult ActorPointCheck(Vector3 location, Vector3 extent, uint traceFlags, uint extraNodeFlags, bool singleResult)
        {
            _start = location; _extent = extent; _extraNodeFlags = extraNodeFlags;
            _tag++;
            _result = null;
            _traceFlags = singleResult ? traceFlags | 0x200 : traceFlags;
            _box = new UEOctreeBox(new Vector3(F(X(location.x) - X(extent.x)), F(X(location.y) - X(extent.y)), F(X(location.z) - X(extent.z))),
                new Vector3(F(X(extent.x) + X(location.x)), F(X(extent.y) + X(location.y)), F(X(extent.z) + X(location.z))));
            PointCheck(Root, RootBounds);
            return _result;
        }

        // Original: Engine.dll ?ActorPointCheck@FOctreeNode@@QAEXPAVFCollisionOctree@@PBVFPlane@@@Z [HP3 0x10460b00]
        void PointCheck(UEOctreeNode node, in Cube bounds)
        {
            for (int i = 0; i < node.Actors.Count; i++)
            {
                UEOctreeActor a = node.Actors[i];
                if (!a.bBlockNonZeroExtentTraces || a.CollisionTag == _tag || !a.ShouldTrace(null, _traceFlags)) continue;
                a.CollisionTag = _tag;
                if (!BoxesOverlap(_box, a.OctreeBox)) continue;
                var hit = UEOctreeCheckResult.Take(1f);
                if (!a.GetPrimitive().PointCheck(hit, a, _start, _extent, 0)) continue;
                if (hit.Actor != a) throw new InvalidOperationException("TestHit.Actor == testActor (UnOctree.cpp 0x4ba)");
                Push(hit);
                if ((_traceFlags & 0x200) != 0) return;
            }
            if (node.Children == null) return;
            Span<int> kids = stackalloc int[8];
            int n = ChildrenTouching(bounds, _box, kids);
            for (int k = 0; k < n; k++) PointCheck(node.Children[kids[k]], Child(kids[k], bounds));
        }

        // Original: Engine.dll ?ActorRadiusCheck@FCollisionOctree@@UAEPAUFCheckResult@@AAVFMemStack@@VFVector@@MK@Z [HP3 0x10461a60]
        // A result carries the actor only (the other FCheckResult fields are left unwritten by the original).
        public UEOctreeCheckResult ActorRadiusCheck(Vector3 location, float radius, uint extraNodeFlags)
        {
            _radiusSq = F(X(radius) * X(radius));
            _start = location; _extraNodeFlags = extraNodeFlags;
            _tag++;
            _result = null;
            _box = new UEOctreeBox(new Vector3(F(X(location.x) - X(radius)), F(X(location.y) - X(radius)), F(X(location.z) - X(radius))),
                new Vector3(F(X(location.x) + X(radius)), F(X(location.y) + X(radius)), F(X(location.z) + X(radius))));
            RadiusCheck(Root, RootBounds);
            return _result;
        }

        // Original: Engine.dll ?ActorRadiusCheck@FOctreeNode@@QAEXPAVFCollisionOctree@@PBVFPlane@@@Z [HP3 0x10460e00]
        void RadiusCheck(UEOctreeNode node, in Cube bounds)
        {
            for (int i = 0; i < node.Actors.Count; i++)
            {
                UEOctreeActor a = node.Actors[i];
                if (a.CollisionTag == _tag) continue;
                a.CollisionTag = _tag;
                // FBox::GetCenter [HP3 Core 0x10105fe0], minus the location, FVector::SizeSquared [HP3 Core 0x101041c0].
                UEOctreeBox b = a.OctreeBox;
                float cx = F(R(X(b.Max.x) + X(b.Min.x)) * X(0.5f)), cy = F(R(X(b.Max.y) + X(b.Min.y)) * X(0.5f)), cz = F(R(X(b.Max.z) + X(b.Min.z)) * X(0.5f));
                float dx = F(X(cx) - X(_start.x)), dy = F(X(cy) - X(_start.y)), dz = F(X(cz) - X(_start.z));
                X53 d2 = R(R(R(X(dx) * X(dx)) + R(X(dy) * X(dy))) + R(X(dz) * X(dz)));
                if ((X53.Fcom(d2, X(_radiusSq)) & 5) == 1) Push(UEOctreeCheckResult.Take(0f, a));
            }
            if (node.Children == null) return;
            Span<int> kids = stackalloc int[8];
            int n = ChildrenTouching(bounds, _box, kids);
            for (int k = 0; k < n; k++) RadiusCheck(node.Children[kids[k]], Child(kids[k], bounds));
        }

        // Original: Engine.dll ?ActorEncroachmentCheck@FCollisionOctree@@UAEPAUFCheckResult@@AAVFMemStack@@PAVAActor@@VFVector@@VFRotator@@KK@Z [HP3 0x10461bc0]
        // The actor is placed at the tested location and rotation for the duration of the query. primitive: the actor's
        // GetPrimitive object given by the caller (AProjector::Attach passes AProjector::GetPrimitive's UProjectorPrimitive).
        public UEOctreeCheckResult ActorEncroachmentCheck(UEOctreeActor actor, Vector3 location, UERotator rotation, uint traceFlags, uint extraNodeFlags, UEOctreePrimitive primitive = null)
        {
            _sourcePrimitive = primitive;
            _extraNodeFlags = extraNodeFlags;
            _result = null;
            _tag++;
            _traceFlags = traceFlags;
            _source = actor;
            Vector3 oldLocation = actor.Location;
            UERotator oldRotation = actor.Rotation;
            actor.Location = location;
            actor.Rotation = rotation;
            _box = (primitive ?? actor.GetPrimitive()).GetCollisionBoundingBox(actor);
            if (_box.IsValid) EncroachmentCheck(Root, RootBounds);
            actor.Location = oldLocation;
            actor.Rotation = oldRotation;
            return _result;
        }

        // Original: Engine.dll ?ActorEncroachmentCheck@FOctreeNode@@QAEXPAVFCollisionOctree@@PBVFPlane@@@Z [HP3 0x10460810]
        UEOctreePrimitive _sourcePrimitive;
        void EncroachmentCheck(UEOctreeNode node, in Cube bounds)
        {
            for (int i = 0; i < node.Actors.Count; i++)
            {
                UEOctreeActor a = node.Actors[i];
                if (a.CollisionTag == _tag || a.IsJoinedTo(_source) || !a.ShouldTrace(_source, _traceFlags)) continue;
                // An encroacher (a moving static mesh or a Karma body) leaves world geometry alone; the tag is not set.
                if (_source.IsEncroacher() && a.bWorldGeometry) continue;
                a.CollisionTag = _tag;
                if (!BoxesOverlap(_box, a.OctreeBox)) continue;
                var hit = UEOctreeCheckResult.Take(1f);
                if (!_source.IsOverlapping(a, hit, _sourcePrimitive)) continue;
                hit.Actor = a;
                hit.Primitive = null;
                Push(hit);
            }
            if (node.Children == null) return;
            Span<int> kids = stackalloc int[8];
            int n = ChildrenTouching(bounds, _box, kids);
            for (int k = 0; k < n; k++) EncroachmentCheck(node.Children[kids[k]], Child(kids[k], bounds));
        }

        // Original: Engine.dll ?ActorOverlapCheck@FCollisionOctree@@UAEPAUFCheckResult@@AAVFMemStack@@PAVAActor@@PAVFBox@@H@Z [HP3 0x10461d90]
        // A result carries the actor only.
        public UEOctreeCheckResult ActorOverlapCheck(UEOctreeActor actor, UEOctreeBox box, bool onlyBlockKarma)
        {
            _tag++;
            _result = null;
            _box = box;
            _source = actor;
            _onlyBlockKarma = onlyBlockKarma;
            if (_box.IsValid) OverlapCheck(Root, RootBounds);
            return _result;
        }

        // Original: Engine.dll ?ActorOverlapCheck@FOctreeNode@@QAEXPAVFCollisionOctree@@PBVFPlane@@@Z [HP3 0x10461020]
        void OverlapCheck(UEOctreeNode node, in Cube bounds)
        {
            for (int i = 0; i < node.Actors.Count; i++)
            {
                UEOctreeActor a = node.Actors[i];
                if (a == _source || a.CollisionTag == _tag) continue;
                a.CollisionTag = _tag;
                if ((!_onlyBlockKarma || a.bBlockKarma) && BoxesOverlap(_box, a.OctreeBox)) Push(UEOctreeCheckResult.Take(0f, a));
            }
            if (node.Children == null) return;
            Span<int> kids = stackalloc int[8];
            int n = ChildrenTouching(bounds, _box, kids);
            for (int k = 0; k < n; k++) OverlapCheck(node.Children[kids[k]], Child(kids[k], bounds));
        }
    }
}
