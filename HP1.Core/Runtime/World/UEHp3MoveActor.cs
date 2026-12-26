// HP3 (D-93, stage 3): ULevel::MoveActor and the AActor bodies it runs (BeginTouch, EndTouch, IsBasedOn,
// UpdateRelativeRotation), ported from the HP3 Engine.dll / Core.dll disassembly. UE2 bodies: a new module next to the
// UE1 MoveActor of HP1/HP2, not a copy of it.
// Everything MoveActor calls outside these bodies is IUEHp3MoveHost (the level wiring's seam). x87 runs at 53 bits in
// HP3 (FPCW 0x027F): a register operation is a C# double operation, a store to a dword is a cast to float.
// Judge: tools/hp3/move_judge.py (the real bodies under unicorn).
using System;
using System.Collections.Generic;
using HP1.UEScript.Render;
using Vector3 = HP1.UEScript.UEVector;

namespace HP1.UEScript
{
    // The AActor fields MoveActor reads or writes beyond the octree's (HP3 offsets, ShippedLayout of Engine.u).
    public partial class UEOctreeActor
    {
        UEHp3ActorList _touching, _attached;
        public UEHp3ActorList Touching => _touching ??= new UEHp3ActorList(this, "Touching");   // 0xf0
        public UEHp3ActorList Attached => _attached ??= new UEHp3ActorList(this, "Attached");   // 0x1dc; a null entry is skipped
        Vector3 _relativeLocation; public Vector3 RelativeLocation { get => Obj is null ? _relativeLocation : UEHp3View.V(Obj, K_RelativeLocation); set { if (Obj is null) _relativeLocation = value; else UEHp3View.Set(Obj, K_RelativeLocation, value); } }   // 0x1e8
        UERotator _relativeRotation; public UERotator RelativeRotation { get => Obj is null ? _relativeRotation : UEHp3View.R(Obj, K_RelativeRotation); set { if (Obj is null) _relativeRotation = value; else UEHp3View.Set(Obj, K_RelativeRotation, value); } }   // 0x1f4
        bool _bHardAttach; public bool bHardAttach { get => Obj is null ? _bHardAttach : UEHp3View.Z(Obj, K_bHardAttach); set { if (Obj is null) _bHardAttach = value; else UEHp3View.Set(Obj, K_bHardAttach, value); } }   // 0x200 bit 0x1
        bool _bStatic; public bool bStatic { get => Obj is null ? _bStatic : UEHp3View.Z(Obj, K_bStatic); set { if (Obj is null) _bStatic = value; else UEHp3View.Set(Obj, K_bStatic, value); } }   // 0x70 bit 0x100
        bool _bOnlyDrawIfAttached; public bool bOnlyDrawIfAttached { get => Obj is null ? _bOnlyDrawIfAttached : UEHp3View.Z(Obj, K_bOnlyDrawIfAttached); set { if (Obj is null) _bOnlyDrawIfAttached = value; else UEHp3View.Set(Obj, K_bOnlyDrawIfAttached, value); } }   // 0x70 bit 0x200000
        bool _bMovable; public bool bMovable { get => Obj is null ? _bMovable : UEHp3View.Z(Obj, K_bMovable); set { if (Obj is null) _bMovable = value; else UEHp3View.Set(Obj, K_bMovable, value); } }   // 0x2c0 bit 0x100
        bool _bCollideWhenPlacing; public bool bCollideWhenPlacing { get => Obj is null ? _bCollideWhenPlacing : UEHp3View.Z(Obj, K_bCollideWhenPlacing); set { if (Obj is null) _bCollideWhenPlacing = value; else UEHp3View.Set(Obj, K_bCollideWhenPlacing, value); } }   // 0x2c0 bit 0x40
        bool _bJustTeleported; public bool bJustTeleported { get => Obj is null ? _bJustTeleported : UEHp3View.Z(Obj, K_bJustTeleported); set { if (Obj is null) _bJustTeleported = value; else UEHp3View.Set(Obj, K_bJustTeleported, value); } }   // 0x2ec bit 0x40000
        bool _bCrawler; public bool bCrawler { get => Obj is null ? _bCrawler : UEHp3View.Z(Obj, K_bCrawler); set { if (Obj is null) _bCrawler = value; else UEHp3View.Set(Obj, K_bCrawler, value); } }   // APawn 0x408 bit 0x400

        bool _hasAttachmentBone, _hasAntiPortal; float[] _hardRelMatrix;
        public bool HasAttachmentBone { get => Obj is null ? _hasAttachmentBone : UEHp3View.NotNone(Obj, K_AttachmentBone); set => Unbound(_hasAttachmentBone = value); }   // 0x98 != NAME_None
        public bool HasAntiPortal { get => Obj is null ? _hasAntiPortal : UEHp3View.Get(Obj, K_AntiPortal) != null; set => Unbound(_hasAntiPortal = value); }   // 0x29c not null
        public float[] HardRelMatrix { get => Obj is null ? _hardRelMatrix : UEHp3View.Matrix(Obj, K_HardRelMatrix); set { if (Obj is null) _hardRelMatrix = value; else UEHp3View.SetMatrix(Obj, K_HardRelMatrix, value); } }   // 0x204
        static readonly int K_RelativeLocation = UEHp3View.Key("RelativeLocation");
        static readonly int K_RelativeRotation = UEHp3View.Key("RelativeRotation");
        static readonly int K_bCollideWhenPlacing = UEHp3View.Key("bCollideWhenPlacing");
        static readonly int K_bCrawler = UEHp3View.Key("bCrawler");
        static readonly int K_bHardAttach = UEHp3View.Key("bHardAttach");
        static readonly int K_bJustTeleported = UEHp3View.Key("bJustTeleported");
        static readonly int K_bMovable = UEHp3View.Key("bMovable");
        static readonly int K_bOnlyDrawIfAttached = UEHp3View.Key("bOnlyDrawIfAttached");
        static readonly int K_bStatic = UEHp3View.Key("bStatic");

        // Original: Engine.dll ?IsBasedOn@AActor@@QBEHPBV1@@Z [HP3 0x1033b660] (called with a null `this`)
        public static bool IsBasedOn(UEOctreeActor a, UEOctreeActor other)
        {
            for (; a != null; a = a.Base) if (a == other) return true;
            return false;
        }
    }

    // UPrimitive vtable +0x80. Lives here until the collision line's primitives take it as a virtual.
    public interface IUEHp3UseCylinderCollision { bool UseCylinderCollision(UEOctreeActor owner); }

    // What MoveActor calls outside this file. Names are the original's.
    public interface IUEHp3MoveHost : IUEHp3LineHost
    {
        bool IsEditor { get; }                                             // Core GIsEditor
        void HashAddActor(UEOctreeActor a);                                // Hash vtable +0x8
        void HashRemoveActor(UEOctreeActor a);                             // Hash vtable +0xc
        bool CheckEncroachment(UEOctreeActor a, Vector3 testLocation, UERotator testRotation, bool touchNotify);   // ULevel +0xc8
        bool IsProbing(UEOctreeActor a, string name);                      // UObject::IsProbing(NAME_x)
        // The same with the name's probe bit already resolved by the caller (UEProbe.TryBit of that name: inRange, bit).
        bool IsProbing(UEOctreeActor a, string name, bool inRange, int bit) => IsProbing(a, name);
        bool Event(UEOctreeActor a, string name, UEOctreeActor other);     // ProcessEvent(ENGINE_x, {Other, ReturnValue}); the return value
        void NotifyBump(UEOctreeActor a, UEOctreeActor other);             // AActor +0xc8
        void SetZone(UEOctreeActor a, bool bTest, bool bForceRefresh);     // AActor +0x110
        byte NetMode { get; }                                              // ALevelInfo NetMode (0x5b4)
        bool FindSpot(Vector3 extent, ref Vector3 location);               // ULevel +0xc0
        void SetBase(UEOctreeActor a, UEOctreeActor newBase, Vector3 newFloor, bool bNotifyActor);   // AActor +0xcc
        void ClearRenderData(UEOctreeActor a);                             // ?ClearRenderData@AActor@@QAEXXZ [HP3 0x103e54a0]
        // not exported: FUN_1042e480 [HP3 0x1042e480] (thunk 0x1030a092; called by MoveActor's Touching loop with 0.01):
        // a cylinder actor against a box-collision actor (the collision line's UCollBox)
        bool CollBoxOverlap(UEOctreeActor a, UEOctreeActor box, float tolerance);
        // Hash vtable +0x1c, FCollisionOctree::ActorEncroachmentCheck (Mem, Actor, Location, Rotation, TraceFlags, 0)
        UEOctreeCheckResult EncroachingCheck(UEOctreeActor a, Vector3 location, UERotator rotation, uint traceFlags);
        // ULevel +0xd8, ?MultiPointCheck@ULevel@@... [HP3 0x104340b0] (GMem, Location, Extent, ExtraNodeFlags, LevelInfo, bActors, bOnlyWorldGeometry, bSingleResult)
        UEOctreeCheckResult MultiPointCheck(Vector3 location, Vector3 extent, uint extraNodeFlags, UEOctreeActor levelInfo, bool bActors, bool bOnlyWorldGeometry, bool bSingleResult);
        void MoveSmooth(UEOctreeActor a, Vector3 delta);                   // ?moveSmooth@AActor@@QAEHVFVector@@@Z [HP3 0x1047f090]; the result is not read
    }

    public static class UEHp3MoveActor
    {
        static float F(double v) => (float)v;
        static bool Same(UERotator a, UERotator b) => a.Pitch == b.Pitch && a.Yaw == b.Yaw && a.Roll == b.Roll;   // Core ??8FRotator [HP3 0x101051e0]

        // AActor vtable +0xc8, the bodies:
        // Original: Engine.dll ?NotifyBump@AActor@@UAEXPAV1@@Z [HP3 0x1042e940]   IsProbing(NAME_Bump 0x13b): ProcessEvent(ENGINE_Bump, {Other})
        // Original: Engine.dll ?NotifyBump@APawn@@UAEXPAVAActor@@@Z [HP3 0x1042e9b0]   Controller && Controller.eventNotifyBump(Other)
        //   [HP3 0x103268e0: IsProbing(NAME_NotifyBump 0x15c), ReturnValue 0] != 0 -> done; else eventBump(Other) [HP3 0x10320a10, = AActor's]
        public static void NotifyBump(IUEHp3MoveHost h, UEOctreeActor a, UEOctreeActor other)
        {
            if (a is UEHp3PawnActor p && p.Controller is { } c && h.IsProbing(c, "NotifyBump") && h.Event(c, "NotifyBump", other)) return;
            if (h.IsProbing(a, "Bump")) h.Event(a, "Bump", other);
        }

        // Original: Engine.dll not exported: FUN_1042e480 [HP3 0x1042e480] (thunk 0x1030a092; MoveActor's and CheckEncroachment's
        // Touching pass call it with 0.01 through FUN_1042e8c0): a cylinder against a box-collision actor. Z bands (with the
        // tolerance), then the box's corners (±CollisionRadius, ±CollisionWidth) through Box->ToWorld() [AActor vtable +0xb0,
        // ?ToWorld@AActor@@UBE?AVFCoords@@XZ HP3 0x103214c0: GMath.UnitCoords * Location * Rotation; a brush: ABrush's, below]:
        // the centre inside the quad, or the circle (Radius + tolerance) crossing an edge.
        public static bool CollBoxOverlap(UEOctreeActor a, UEOctreeActor box, float tol)
        {
            Vector3 al = a.Location, bl = box.Location;
            if ((double)bl.z - box.CollisionHeight > (double)tol + al.z + a.CollisionHeight) return false;
            if ((double)box.CollisionHeight + bl.z < (double)al.z - a.CollisionHeight - tol) return false;
            float r = box.CollisionRadius, w = box.CollisionWidth;
            FCoords c = UE2Math.Unit;   // Core ??DFCoords@@QBE?AV0@ABVFVector@@@Z [HP3 0x10107170]: Origin - Point
            c.Origin = new Vector3(F(0.0 - bl.x), F(0.0 - bl.y), F(0.0 - bl.z));
            c = UE2Math.Mul(c, box.Rotation);
            if (box is UEHp3BrushActor) c = BrushToWorldTail(c, box.PrePivot);
            Vector3 p1 = UE2Math.TransformPointBy(new Vector3(r, w, 0f), c), p4 = UE2Math.TransformPointBy(new Vector3(r, -w, 0f), c),
                    p2 = UE2Math.TransformPointBy(new Vector3(-r, -w, 0f), c), p3 = UE2Math.TransformPointBy(new Vector3(-r, w, 0f), c);
            if (InQuad(al, p1, p4, p2, p3)) return true;
            float rad = a.CollisionRadius;
            return SegmentCircle(p1, p4, al, rad, tol) || SegmentCircle(p4, p2, al, rad, tol) || SegmentCircle(p2, p3, al, rad, tol) || SegmentCircle(p3, p1, al, rad, tol);
        }

        // Original: Engine.dll ?ToWorld@ABrush@@UBE?AVFCoords@@XZ [HP3 0x10325b80] (ABrush vtable +0xb0, export thunk
        // 0x10306e60): GMath.UnitCoords * Location * Rotation * -PrePivot. Its first two products are AActor::ToWorld's
        // (above); the last is ??DFCoords@@QBE?AV0@ABVFVector@@@Z (Origin - Point) with Point = -PrePivot (fchs).
        // The only game caller with a brush is FUN_1042e480 (a Brush / Volume with CollideType 1; ABrush::GetPrimitive
        // [HP3 0x103e2810] never hands out UCollBox).
        static FCoords BrushToWorldTail(FCoords c, Vector3 prePivot)
        {
            c.Origin = new Vector3(F((double)c.Origin.x - -prePivot.x), F((double)c.Origin.y - -prePivot.y), F((double)c.Origin.z - -prePivot.z));
            return c;
        }

        // Original: Engine.dll not exported: FUN_1042d9d0 [HP3 0x1042d9d0] (thunk 0x10303b7a, called only by FUN_1042e480): the
        // centre (A + C) / 2 and the point on the same side of every edge AB, BC, CD, DA.
        static bool InQuad(Vector3 pt, Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            Vector3 center = UE2Math.Div(new Vector3(F((double)c.x + a.x), F((double)c.y + a.y), F((double)c.z + a.z)), 2f);   // Core ??KFVector@@QBE?AV0@M@Z
            return !OppositeSides(pt, center, a, b) && !OppositeSides(pt, center, b, c) && !OppositeSides(pt, center, c, d) && !OppositeSides(pt, center, d, a);
        }

        // Original: Engine.dll not exported: FUN_1042d7a0 [HP3 0x1042d7a0] (thunk 0x1030c38d): P1 and P2 strictly on the two
        // sides of the line AB in XY. A vertical or horizontal AB compares one axis; otherwise s = (P.y - A.y)/dy - (P.x - A.x)/dx,
        // dy from the register, dx stored; the first s from the register, the signs from the stored floats.
        static bool OppositeSides(Vector3 p1, Vector3 p2, Vector3 a, Vector3 b)
        {
            double dx = (double)b.x - a.x;
            if (dx == 0.0) return Split(p1.x, p2.x, a.x);
            double dy = (double)b.y - a.y;
            if (dy == 0.0) return Split(p1.y, p2.y, a.y);
            double idy = 1.0 / dy, idx = 1.0 / F(dx);
            double s1 = ((double)p1.y - a.y) * idy - ((double)p1.x - a.x) * idx;
            if (s1 == 0.0) return false;
            float s2 = F(((double)p2.y - a.y) * idy - ((double)p2.x - a.x) * idx);
            return s2 != 0f && Signs(F(s1), s2, 0f);
        }
        // the flag tests of FUN_1042d7a0: equal -> 0; both greater -> 0; P1 not less (or unordered) -> 1; P2 less -> 0; else 1
        static bool Split(float p1, float p2, float k) => p1 != k && p2 != k && Signs(p1, p2, k);
        static bool Signs(float p1, float p2, float k)
        {
            if (p1 > k && p2 > k) return false;
            if (!(p1 < k)) return true;
            return !(p2 < k);
        }

        // Original: Engine.dll not exported: FUN_1042e310 [HP3 0x1042e310] (thunk 0x103083ff, called only by FUN_1042e480): the
        // segment AB (XY) against the circle at P of Radius + tolerance: a = |AB|², b = 2·AB·(A - P) (stored), c = |A - P|² - R²
        // (register); b² - 4ac < 0 or a < 1e-8 -> 0; t = (-b ∓ sqrt)·(0.5/a) in [0, 1] -> 1.
        static bool SegmentCircle(Vector3 a, Vector3 b, Vector3 p, float radius, float tol)
        {
            double ax = (double)a.x - p.x, ay = (double)a.y - p.y, dx = (double)b.x - a.x, dy = (double)b.y - a.y;
            float qa = F(dy * dy + dx * dx), qb = F(2.0 * (dy * ay + dx * ax));
            double rr = (double)radius + tol;
            double qc = (ay * ay + ax * ax) - rr * rr;
            double disc = (double)qb * qb - qc * qa * 4.0;
            if (disc < 0.0) return false;
            if (qa < 9.99999905104687e-09f) return false;
            double sq = Math.Sqrt(F(disc)), inv = 0.5 / qa;
            double t1 = (-(double)qb - sq) * inv;
            if (!(t1 < 0.0 || double.IsNaN(t1)) && t1 <= 1.0) return true;
            double t2 = (sq - qb) * inv;
            return !(t2 < 0.0 || double.IsNaN(t2)) && t2 <= 1.0;
        }
        static void Reset(UEOctreeCheckResult r)
        {
            r.Next = null; r.Actor = null; r.Location = default; r.Normal = default; r.Primitive = null; r.Time = 1f; r.Item = -1; r.Material = null;
        }

        // UPrimitive vtable +0x80: ?UseCylinderCollision@UPrimitive@@UAEHPBVAActor@@@Z [HP3 0x1048bf30] returns 1,
        // UStaticMesh's [HP3 0x10510330] the actor's bUseCylinderCollision, UModel's [HP3 0x1053ece0] 0.
        // UFluidSurfacePrimitive's [HP3 0x1040e100] and UProjectorPrimitive's [HP3 0x1048e240] 0 (IUEHp3UseCylinderCollision).
        // USkeletalMesh's [HP3 0x104fa500] has no port primitive (stage20_B2: no shipped mesh has per-bone collision).
        static bool UseCylinderCollision(UEOctreeActor a) => a.GetPrimitive() switch
        {
            IUEHp3UseCylinderCollision p => p.UseCylinderCollision(a),
            UEHp3StaticMeshPrimitive => UEHp3StaticMeshPrimitive.UseCylinderCollision(a),
            UEHp3ModelPrimitive => false,
            _ => true,
        };

        // Original: Core.dll ?IsNearlyZero@FVector@@QBEHXZ [HP3 0x1010ba30] (qword [0x10167778] = 0.0001)
        internal static bool IsNearlyZero(Vector3 v) => Math.Abs((double)v.x) < 0.0001 && Math.Abs((double)v.y) < 0.0001 && Math.Abs((double)v.z) < 0.0001;

        // Original: Core.dll ??_0FCoords@@QAEAAV0@ABVFRotator@@@Z [HP3 0x101071c0]   *= inverse roll, pitch, yaw
        // Original: Core.dll ??KFCoords@@QBE?AV0@ABVFRotator@@@Z [HP3 0x101074d0]    a copy, then /= R
        public static FCoords Div(in FCoords a, UERotator r)
        {
            float sr = UE2Math.SinTab(r.Roll), cr = UE2Math.CosTab(r.Roll);
            var roll = new FCoords { X = new Vector3(1, 0, 0), Y = new Vector3(0, cr, sr), Z = new Vector3(0, -sr, cr) };
            float sp = UE2Math.SinTab(r.Pitch), cp = UE2Math.CosTab(r.Pitch);
            var pitch = new FCoords { X = new Vector3(cp, 0, -sp), Y = new Vector3(0, 1, 0), Z = new Vector3(sp, 0, cp) };
            float sy = UE2Math.SinTab(r.Yaw), cy = UE2Math.CosTab(r.Yaw);
            var yaw = new FCoords { X = new Vector3(cy, -sy, 0), Y = new Vector3(sy, cy, 0), Z = new Vector3(0, 0, 1) };
            return UE2Math.Mul(UE2Math.Mul(UE2Math.Mul(a, roll), pitch), yaw);
        }

        // Original: Engine.dll not exported: FUN_103da7a0 [HP3 0x103da7a0] (thunk 0x1030924b; called by MoveActor with the
        // actor's Rotation): the rotation matrix of (Pitch, Yaw, Roll).
        static float[] RotationMatrix(UERotator r, float[] into = null)
        {
            double SR = UE2Math.SinTab(r.Roll), SP = UE2Math.SinTab(r.Pitch), SY = UE2Math.SinTab(r.Yaw);
            double CR = UE2Math.CosTab(r.Roll), CP = UE2Math.CosTab(r.Pitch), CY = UE2Math.CosTab(r.Yaw);
            float[] m = into ?? new float[16];   // into: zeroed (a tick scratch array)
            m[0] = F(CY * CP); m[1] = F(CP * SY); m[2] = (float)SP;
            float crsy = F(CR * SY);
            m[4] = F(CY * SP * SR - crsy);
            double cycr = CY * CR;
            m[5] = F(SY * SP * SR + cycr);
            m[6] = F(-(CP * SR));
            m[8] = F(-(cycr * SP + SY * SR));
            m[9] = F(CY * SR - crsy * SP);
            m[10] = F(CP * CR);
            m[15] = 1f;
            return m;
        }

        // Original: Engine.dll ?UpdateRelativeRotation@AActor@@QAEXXZ [HP3 0x103da3c0]
        public static void UpdateRelativeRotation(UEOctreeActor a)
        {
            if (a.Base == null || a.Base.bWorldGeometry || a.HasAttachmentBone) return;
            FCoords b = UE2Math.Mul(UE2Math.Unit, a.Base.Rotation);
            FCoords own = Div(UE2Math.Unit, a.Rotation);
            FCoords rel = Div(own, X87.OrthoRotation(b.X, b.Y, b.Z));
            a.RelativeRotation = X87.OrthoRotation(rel.X, rel.Y, rel.Z);
        }

        // Original: Engine.dll not exported: FUN_103e3d00 [HP3 0x103e3d00] (called twice by AActor::BeginTouch)
        static bool TouchOne(IUEHp3MoveHost h, UEOctreeActor self, UEOctreeActor other)
        {
            if (self.Touching.Contains(other)) return true;
            self.Touching.Add(other);
            if (h.IsProbing(self, "Touch")) h.Event(self, "Touch", other);
            return self.Touching.Contains(other);
        }

        // Original: Engine.dll ?BeginTouch@AActor@@QAEXPAV1@@Z [HP3 0x103e3ec0]
        public static void BeginTouch(IUEHp3MoveHost h, UEOctreeActor a, UEOctreeActor other)
        {
            if (TouchOne(h, a, other)) TouchOne(h, other, a);
        }

        // Original: Engine.dll ?eventUnTouch@AActor@@QAEXPAV1@@Z [HP3 0x10320a80]
        static void EventUnTouch(IUEHp3MoveHost h, UEOctreeActor a, UEOctreeActor other) { if (h.IsProbing(a, "UnTouch")) h.Event(a, "UnTouch", other); }

        // Original: Engine.dll ?EndTouch@AActor@@QAEXPAV1@H@Z [HP3 0x103e5230]
        public static void EndTouch(IUEHp3MoveHost h, UEOctreeActor a, UEOctreeActor other, bool bNoNotifySelf)
        {
            if (!bNoNotifySelf && a.Touching.Contains(other)) EventUnTouch(h, a, other);
            a.Touching.RemoveAll(other);
            if (other.Touching.Contains(a))
            {
                EventUnTouch(h, other, a);
                other.Touching.RemoveAll(a);
            }
        }

        // Original: Engine.dll ?FarMoveActor@ULevel@@UAEHPAVAActor@@VFVector@@HHH@Z [HP3 0x10430de0] (ULevel vtable +0xa4)
        // A test move of an actor that fits still writes Location. When CheckEncroachment's events moved the actor, the
        // real move returns at once: the actor stays out of the octree and neither SetZone nor ClearRenderData runs.
        public static bool FarMoveActor(IUEHp3MoveHost h, UEOctreeActor a, Vector3 dest, bool bTest, bool bNoCheck, bool bAttachedMove)
        {
            UEHp3Perf.Add(UEHp3Perf.Count.FarMoveActor);
            using var perf = UEHp3Perf.Enter(UEHp3Perf.Phase.Move);
            if ((a.bStatic || !a.bMovable) && !h.IsEditor) return false;
            if (a.bCollideActors && h.HasHash) h.HashRemoveActor(a);
            Vector3 old = a.Location;
            bool ok = true;
            if (!bNoCheck && (a.bCollideWorld || (a.bCollideWhenPlacing && h.NetMode != 3))) ok = h.FindSpot(a.GetCylinderExtent(), ref dest);
            if (ok && !bTest && !bNoCheck) ok = !h.CheckEncroachment(a, dest, a.Rotation, true);
            if ((old.x != a.Location.x || old.y != a.Location.y || old.z != a.Location.z) && !bTest) return ok;
            if (ok)
            {
                if (!bTest)
                {
                    a.bJustTeleported = true;
                    if (!bAttachedMove) h.SetBase(a, null, new Vector3(0f, 0f, 1f), true);
                    for (int i = 0; i < a.Attached.Count; i++)
                    {
                        UEOctreeActor t = a.Attached[i];
                        if (t == null || t.HasAttachmentBone) continue;
                        FarMoveActor(h, t, new Vector3(F((double)F((double)dest.x + t.Location.x) - a.Location.x),
                            F((double)F((double)dest.y + t.Location.y) - a.Location.y), F(((double)dest.z + t.Location.z) - a.Location.z)), false, bNoCheck, true);
                    }
                }
                if (a.OctreeNodes.Count > 0) h.HashRemoveActor(a);   // no null check of the hash here
                a.Location = dest;
            }
            if (a.bCollideActors && h.HasHash) h.HashAddActor(a);
            if (ok) h.SetZone(a, bTest, false);
            if (!bTest) h.ClearRenderData(a);
            return ok;
        }

        // Original: Engine.dll ?MoveActor@ULevel@@UAEHPAVAActor@@VFVector@@VFRotator@@AAUFCheckResult@@HHHH@Z [HP3 0x10431230]
        // (export thunk 0x10309930; ULevel vtable +0xa0)
        public static bool MoveActor(IUEHp3MoveHost h, UEOctreeActor a, Vector3 delta, UERotator newRotation, UEOctreeCheckResult hit,
            bool bTest = false, bool bIgnorePawns = false, bool bIgnoreBases = false, bool bNoFail = false)
        {
            UEHp3Perf.Add(UEHp3Perf.Count.MoveActor);
            using var perf = UEHp3Perf.Enter(UEHp3Perf.Phase.Move);
            if ((a.bStatic || !a.bMovable) && !h.IsEditor) return false;
            bool plainAttached = false;
            UEHp3ActorList attached = a.Attached;
            for (int i = 0; i < attached.Count; i++)
                if (attached[i] is { } t && !t.HasAttachmentBone) { plainAttached = true; break; }

            // 0x10431301: a move that is only a rotation, on a primitive that rotates without a collision check
            if (delta.x == 0f && delta.y == 0f && delta.z == 0f)
            {
                if (Same(newRotation, a.Rotation)) return true;
                if (!plainAttached && UseCylinderCollision(a))
                {
                    a.Rotation = newRotation;
                    if (!bTest) { UpdateRelativeRotation(a); h.ClearRenderData(a); }
                    return true;
                }
            }
            // 0x104313a6: no collision at all
            if (!plainAttached && !a.bCollideActors && !a.bCollideWorld)
            {
                a.Location = new Vector3(F((double)delta.x + a.Location.x), F((double)delta.y + a.Location.y), F((double)delta.z + a.Location.z));
                if (!bTest) h.ClearRenderData(a);
                if (Same(newRotation, a.Rotation)) return true;
                a.Rotation = newRotation;
                if (!bTest) UpdateRelativeRotation(a);
                return true;
            }

            Reset(hit);
            float deltaSize; Vector3 dir;
            if (IsNearlyZero(delta)) { deltaSize = 0f; dir = delta; }
            else { deltaSize = F(UE2Math.Size(delta)); dir = UE2Math.Div(delta, deltaSize); }
            // TestDelta = Delta + 2 * DeltaDir (the sweep is 2 units longer than the move)
            var test = new Vector3(F((double)delta.x + 2.0 * dir.x), F((double)delta.y + 2.0 * dir.y), F((double)delta.z + 2.0 * dir.z));
            bool sawTouchCandidate = false, noSweep = true;
            UEOctreeCheckResult firstHit = null;
            if ((a.bCollideActors || a.bCollideWorld) && !a.IsEncroacher() && !(deltaSize == 0f))
            {
                noSweep = false;
                uint flags = 0;
                if (a.bCollideActors) flags = (bIgnorePawns ? 0u : 1u) | 0x18;
                if (a.bCollideWorld) flags |= 0x86;
                var end = new Vector3(F((double)test.x + a.Location.x), F((double)test.y + a.Location.y), F((double)test.z + a.Location.z));
                firstHit = h.MultiLineCheck(end, a.Location, a.GetCylinderExtent(), a.bCollideWorld ? h.LevelInfo : null, flags, a);
                if (a.bCollideWorld || a.bBlockActors || a.bBlockPlayers)
                    for (UEOctreeCheckResult c = firstHit; c != null; c = c.Next)
                    {
                        if (bIgnoreBases && UEOctreeActor.IsBasedOn(a, c.Actor)) continue;
                        if (UEOctreeActor.IsBasedOn(c.Actor, a)) continue;
                        sawTouchCandidate = true;
                        if (!a.IsBlockedBy(c.Actor)) continue;
                        hit.Next = c.Next; hit.Actor = c.Actor; hit.Location = c.Location; hit.Normal = c.Normal; hit.Primitive = c.Primitive;
                        hit.Time = c.Time; hit.Item = c.Item; hit.Material = c.Material;
                        break;
                    }
            }

            // 0x1043172a: the move stops 2 units before the blocking hit
            Vector3 final = delta;
            if (hit.Time < 1f && !bNoFail)
            {
                double t = (2.0 + deltaSize) * hit.Time;
                if (!(t <= 2.0))
                {
                    final = new Vector3(F(F((double)test.x * hit.Time) - 2.0 * dir.x), F(F((double)test.y * hit.Time) - 2.0 * dir.y),
                        F(F((double)test.z * hit.Time) - 2.0 * dir.z));
                    hit.Time = F((t - 2.0) / deltaSize);
                }
                else { final = default; hit.Time = 0f; }
            }

            if (!bTest && !bNoFail && a.IsEncroacher())
            {
                var testLocation = new Vector3(F((double)final.x + a.Location.x), F((double)final.y + a.Location.y), F((double)final.z + a.Location.z));
                if (h.CheckEncroachment(a, testLocation, newRotation, noSweep)) return false;
            }
            if (a.bCollideActors && h.HasHash) h.HashRemoveActor(a);
            a.Location = new Vector3(F((double)final.x + a.Location.x), F((double)final.y + a.Location.y), F((double)final.z + a.Location.z));
            UERotator oldRotation = a.Rotation;
            a.Rotation = newRotation;

            if (a.Attached.Count > 0 && !bTest && !MoveAttached(h, a, final, oldRotation, bNoFail)) return false;

            // 0x1043231d
            if (!bTest && !a.bOnlyDrawIfAttached)
            {
                if (a.Base != null && !a.HasAttachmentBone)
                    a.RelativeLocation = new Vector3(F((double)a.Location.x - a.Base.Location.x), F((double)a.Location.y - a.Base.Location.y),
                        F((double)a.Location.z - a.Base.Location.z));
                if (!Same(oldRotation, a.Rotation)) UpdateRelativeRotation(a);
            }
            if (a.bCollideActors && h.HasHash) h.HashAddActor(a);
            // 0x104323e6: getKModel (AActor +0x148) not null -> the Karma body follows the actor (FUN_105809b0, FUN_10583400,
            // KU2METransform). Not ported: no Karma actor is placed in a shipped map (recon).
            if (a.HasKarmaBody) throw new NotSupportedException("HP3 MoveActor: the Karma body sync [HP3 0x104323f6] is not ported");

            if (!bTest)
            {
                if (hit.Actor != null && !hit.Actor.bWorldGeometry && !UEOctreeActor.IsBasedOn(a, hit.Actor))
                {
                    h.NotifyBump(hit.Actor, a);
                    h.NotifyBump(a, hit.Actor);
                }
                if (sawTouchCandidate || !a.bBlockActors || !a.bBlockPlayers)
                    for (UEOctreeCheckResult c = firstHit; c != null && c.Time < hit.Time; c = c.Next)
                    {
                        if (bIgnoreBases && a.IsJoinedTo(c.Actor)) continue;
                        if (a.IsBlockedBy(c.Actor) || a == c.Actor) continue;
                        BeginTouch(h, a, c.Actor);
                    }
                EndStaleTouches(h, a);
            }
            h.SetZone(a, bTest, false);
            if (!bTest) h.ClearRenderData(a);
            return hit.Time > 0f;
        }

        // The Touching pass MoveActor [HP3 0x10432540] and CheckEncroachment [HP3 0x104332a0] both inline.
        static void EndStaleTouches(IUEHp3MoveHost h, UEOctreeActor a)
        {
            for (int i = 0; i < a.Touching.Count;)
            {
                UEOctreeActor t = a.Touching[i];
                if (t == null) { i++; continue; }
                if (TouchKept(h, a, t)) i++;
                else EndTouch(h, a, a.Touching[i], false);
            }
        }

        // The Touching pass's test of one entry: whether a, where it stands, still touches t (false: EndTouch). Also read by
        // the HP3 PortraitPasswordTrigger override (UEPortScriptOverrides, NOT ORIGINAL) to know a Touch this move ends.
        public static bool TouchKept(IUEHp3MoveHost h, UEOctreeActor a, UEOctreeActor t)
            => a.CollideType == 0 && !t.HasStaticMesh && !t.HasAntiPortal && t.CollideType == 1 && !(t.CollisionWidth == 0f)
                ? h.CollBoxOverlap(a, t, 0.01f)
                : a.IsOverlapping(t, null);

        // Original: Engine.dll ?FindBase@AActor@@QAEXXZ [HP3 0x1047b380]
        // The ADoor [HP3 0x1045c690], ALiftCenter [HP3 0x1045eb70] and ANavigationPoint [HP3 0x1045c3e0] overrides are not ported.
        public static void FindBase(IUEHp3MoveHost h, UEOctreeActor a)
        {
            var hit = UEOctreeCheckResult.Take(1f);
            UEHp3LineCheck.SingleLineCheck(h, hit, a, new Vector3(a.Location.x, a.Location.y, F((double)a.Location.z - 8.0)), a.Location, 0xdf, a.GetCylinderExtent());
            if (a.Base != hit.Actor) h.SetBase(a, hit.Actor, hit.Normal, true);
        }

        // Original: Engine.dll ?SetBase@AActor@@UAEXPAV1@VFVector@@H@Z [HP3 0x103e5540], its bHardAttach block
        // 0x103e5666..0x103e584f: HardRelMatrix = (Rotation * Translate(Location)) * (Translate(-Base.Location) *
        // InverseRotation(Base.Rotation)). The translation matrix is the unexported FUN_1031a590 [HP3 0x1031a590]
        // (thunk 0x1030b58c, called here with a Location). The rest of SetBase is UEHp3Level.SetBase.
        public static float[] HardAttachMatrix(UEOctreeActor a, UEOctreeActor newBase)
        {
            static float[] Translate(Vector3 v) => new float[] { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, v.x, v.y, v.z, 1 };
            Vector3 b = newBase.Location;
            float[] worldToBase = UEHp3Matrix.Mul(Translate(new Vector3(-b.x, -b.y, -b.z)), UEHp3Matrix.InverseRotation(newBase.Rotation));
            return UEHp3Matrix.Mul(UEHp3Matrix.Mul(RotationMatrix(a.Rotation), Translate(a.Location)), worldToBase);
        }

        // Original: Engine.dll ?CheckEncroachment@ULevel@@UAEHPAVAActor@@VFVector@@VFRotator@@H@Z [HP3 0x10432b70]
        // Its three unexported helpers are inlined here: the FVector swap FUN_103d7060 [HP3 0x103d7060] (thunk
        // 0x1030d56c), the FRotator swap FUN_103d70b0 [HP3 0x103d70b0] (thunk 0x10305286) and FCheckResult's
        // constructor FUN_103b3e50 [HP3 0x103b3e50] (thunk 0x10306a0a); all three are called only from this body's range.
        public static bool CheckEncroachment(IUEHp3MoveHost h, UEOctreeActor a, Vector3 testLocation, UERotator testRotation, bool bTouchNotify)
        {
            if (!a.bCollideActors && !a.bBlockActors && !a.bBlockPlayers && !a.IsEncroacher()) return false;
            // 0x10432bd9: an encroacher's WorldToLocal where it is and LocalToWorld where it is tested
            float[] oldWorldToLocal = null, newLocalToWorld = null;
            if (a.IsEncroacher())
            {
                oldWorldToLocal = UEHp3Matrix.WorldToLocal(a, Render.UE2TickScratch.M16());
                Vector3 l = a.Location; UERotator r = a.Rotation;
                a.Location = testLocation; a.Rotation = testRotation;
                newLocalToWorld = UEHp3Matrix.LocalToWorld(a, Render.UE2TickScratch.M16());
                a.Location = l; a.Rotation = r;
            }
            UEOctreeCheckResult first = h.HasHash ? h.EncroachingCheck(a, testLocation, testRotation, 0x9f) : null;
            for (UEOctreeCheckResult c = first; c != null; c = c.Next)
            {
                UEOctreeActor o = c.Actor;
                if (o == a || o == h.LevelInfo || o.IsJoinedTo(a) || !a.IsBlockedBy(o)) continue;
                if (a.IsEncroacher() && !o.IsEncroacher())
                {
                    // 0x10432dda: push the actor out of the way by the encroacher's move, then see if it is clear
                    float dz = F((double)testLocation.z - a.Location.z), dy = F((double)testLocation.y - a.Location.y), dx = F((double)testLocation.x - a.Location.x);
                    if (!Same(testRotation, a.Rotation))
                    {
                        Vector3 p = UEHp3Matrix.Transform(UEHp3Matrix.Transform(o.Location, 1f, oldWorldToLocal), 1f, newLocalToWorld);
                        float ez = F(((double)p.z - o.Location.z) * 1.5);
                        double ey = ((double)p.y - o.Location.y) * 1.5;     // stays in the register
                        float ex = F((double)p.x - o.Location.x);
                        dx = F(ex * 1.5 + dx); dy = F(ey + dy); dz = F((double)ez + dz);
                    }
                    h.MoveSmooth(o, new Vector3(dx, dy, dz));
                    (testLocation, a.Location) = (a.Location, testLocation);
                    (testRotation, a.Rotation) = (a.Rotation, testRotation);
                    var res = UEOctreeCheckResult.Take(1f);
                    bool inside = o.HasBrush && o.IsAVolume()
                        ? o.GetPrimitive().PointCheck(res, o, a.Location, a.GetCylinderExtent(), 0)
                        : a.GetPrimitive().PointCheck(res, a, o.Location, o.GetCylinderExtent(), 0);
                    (testLocation, a.Location) = (a.Location, testLocation);
                    (testRotation, a.Rotation) = (a.Rotation, testRotation);
                    if (!inside)
                    {
                        // 0x10433179: the actor is moved by the opposite delta with the encroacher at the tested place
                        Vector3 keep = a.Location;
                        a.Location = testLocation;
                        MoveActor(h, o, new Vector3(-dx, -dy, -dz), o.Rotation, res, false, false, false, false);
                        a.Location = keep;
                        continue;
                    }
                }
                // ?eventEncroachingOn@AActor@@QAEKPAV1@@Z [HP3 0x103207e0]
                if (h.IsProbing(a, "EncroachingOn") && h.Event(a, "EncroachingOn", o)) return true;
            }
            if (bTouchNotify) EndStaleTouches(h, a);
            for (UEOctreeCheckResult c = first; c != null; c = c.Next)
            {
                UEOctreeActor o = c.Actor;
                if (o == a || o.IsJoinedTo(a) || o == h.LevelInfo) continue;
                if (a.IsBlockedBy(o))
                {
                    if (h.IsProbing(o, "EncroachedBy")) h.Event(o, "EncroachedBy", a);
                }
                else if (bTouchNotify) BeginTouch(h, a, o);
            }
            return false;
        }

        // 0x104319a9..0x1043230a: the attached actors follow; false = one of them is encroached and the move is undone.
        static bool MoveAttached(IUEHp3MoveHost h, UEOctreeActor a, Vector3 final, UERotator oldRotation, bool bNoFail)
        {
            FCoords oldC = Div(UE2Math.Unit, oldRotation), newC = Div(UE2Math.Unit, a.Rotation);
            bool rotated = !Same(oldRotation, a.Rotation);
            var rotDelta = new UERotator(0, 0, 0);
            if (rotated)
                rotDelta = new UERotator((a.Rotation.Pitch & 0xfffc) - (oldRotation.Pitch & 0xfffc), (a.Rotation.Yaw & 0xfffc) - (oldRotation.Yaw & 0xfffc),
                    (a.Rotation.Roll & 0xfffc) - (oldRotation.Roll & 0xfffc));
            float[] translation = Render.UE2TickScratch.M16();
            translation[0] = translation[5] = translation[10] = translation[15] = 1f;
            translation[12] = a.Location.x; translation[13] = a.Location.y; translation[14] = a.Location.z;
            float[] world = UEHp3Matrix.Mul(RotationMatrix(a.Rotation, Render.UE2TickScratch.M16()), translation, Render.UE2TickScratch.M16());
            var sub = UEOctreeCheckResult.Take();

            for (int i = 0; i < a.Attached.Count; i++)
            {
                UEOctreeActor b = a.Attached[i];
                if (b == null) continue;
                if (b.bHardAttach && !b.bBlockActors && !b.bBlockPlayers)
                {
                    float[] m = UEHp3Matrix.Mul(b.HardRelMatrix, world, Render.UE2TickScratch.M16());
                    // Core ?Coords@FMatrix@@QAE?AVFCoords@@XZ [HP3 0x10108d00]: the axes are the columns
                    var mc = new FCoords { Origin = new Vector3(m[12], m[13], m[14]), X = new Vector3(m[0], m[4], m[8]), Y = new Vector3(m[1], m[5], m[9]), Z = new Vector3(m[2], m[6], m[10]) };
                    FCoords c = UE2Math.Mul(UE2Math.Unit, mc);
                    UERotator r = X87.OrthoRotation(c.X, c.Y, c.Z);
                    MoveActor(h, b, new Vector3(F((double)m[12] - b.Location.x), F((double)m[13] - b.Location.y), F((double)m[14] - b.Location.z)), r, sub, false, false, true, false);
                }
                else if (!b.HasAttachmentBone)
                {
                    var newRot = new UERotator(b.Rotation.Pitch + rotDelta.Pitch, b.Rotation.Yaw + rotDelta.Yaw, b.Rotation.Roll + rotDelta.Roll);
                    Vector3 ad = default;
                    if (rotated)
                    {
                        if (b.IsAPawn() && b.IsPawnClass && b is UEHp3PawnActor pawn)
                        {
                            UEOctreeActor ctl = pawn.Controller;
                            float savedRoll = 0f;
                            if (ctl != null)
                            {
                                savedRoll = ctl.Rotation.Roll;
                                ctl.Rotation = new UERotator(ctl.Rotation.Pitch + rotDelta.Pitch, ctl.Rotation.Yaw + rotDelta.Yaw, ctl.Rotation.Roll + rotDelta.Roll);
                            }
                            if (!b.bCrawler)
                            {
                                newRot.Roll = b.Rotation.Roll;
                                if (ctl != null) { UERotator cr = ctl.Rotation; cr.Roll = unchecked((int)(long)savedRoll); ctl.Rotation = cr; }   // __ftol2
                            }
                        }
                        // 0x10431e60: RelativeLocation taken through the old axes and back through the new ones
                        Vector3 rl = b.RelativeLocation;
                        double Dot(Vector3 ax) => ((double)ax.y * rl.y + (double)ax.z * rl.z) + (double)ax.x * rl.x;
                        double dz = Dot(oldC.Z), dy = Dot(oldC.Y), dx = Dot(oldC.X);
                        double z = (F(newC.X.z * dx) + newC.Y.z * dy) + newC.Z.z * dz;
                        float y = F((double)F((double)F(newC.X.y * dx) + F(newC.Y.y * dy)) + F(newC.Z.y * dz));
                        float x = F((double)F((double)F(newC.X.x * dx) + F(newC.Y.x * dy)) + F(newC.Z.x * dz));
                        ad = new Vector3(F((double)x - rl.x), F((double)y - rl.y), F(z - rl.z));
                    }
                    MoveActor(h, b, new Vector3(F((double)ad.x + final.x), F((double)ad.y + final.y), F((double)ad.z + final.z)), newRot, sub, false, false, true, false);
                }

                if (bNoFail || !b.IsBlockedBy(a)) continue;
                var pc = UEOctreeCheckResult.Take();
                bool inside = b.HasBrush && b.IsAVolume()
                    ? b.GetPrimitive().PointCheck(pc, b, a.Location, a.GetCylinderExtent(), 0)
                    : a.GetPrimitive().PointCheck(pc, a, b.Location, b.GetCylinderExtent(), 0);
                // ?eventEncroachingOn@AActor@@QAEKPAV1@@Z [HP3 0x103207e0]
                if (!inside || !h.IsProbing(a, "EncroachingOn") || !h.Event(a, "EncroachingOn", b)) continue;
                // 0x104321b8: undo
                a.Location = new Vector3(F((double)a.Location.x - final.x), F((double)a.Location.y - final.y), F((double)a.Location.z - final.z));
                a.Rotation = oldRotation;
                if (a.bCollideActors && h.HasHash) h.HashAddActor(a);
                for (int k = 0; k < a.Attached.Count; k++)
                {
                    UEOctreeActor u = a.Attached[k];
                    if (u != null) MoveActor(h, u, new Vector3(-final.x, -final.y, -final.z), u.Rotation, sub, false, false, true, false);
                }
                return false;
            }
            return true;
        }
    }
}
