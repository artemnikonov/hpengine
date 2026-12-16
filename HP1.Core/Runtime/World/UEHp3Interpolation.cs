// HP3 (D-93) spline interpolation: KWGame.dll's AInterpolationManager::performPhysics and the AKWInterpolationPoint
// helpers it calls, on views of the manager, its points and its owner (a KWPawnNative: KWPawnNative.FollowSplinePath is
// the only script that spawns a manager, SplineManager, with itself as the owner).
// Not ported, refused loudly (no shipped trigger; census in the stage notes (stage21_interp.md)): the pause branch
// (RemainingPause > 0: no placed KWInterpolationPoint has a Pause, no script writes one), the old-style rotation smoothing
// (bNewRotationSmoothing false: the class default is true, no map or script clears it) and GetInterpolatedPosition without
// bFaceMoveDirection (default true, no map or script clears it) with GetDesiredRotationAtPosition / AtPause behind it.
using System;
using HP1.UEScript.Render;
using Vector3 = HP1.UEScript.UEVector;

namespace HP1.UEScript
{
    // AInterpolationManager (KWGame, HP3 offsets): Dest 0x3f8, Last 0x3fc, PhysAlpha 0x400, PhysRate 0x404, RemainingPause
    // 0x408, PauseNum 0x410, MaxOffset 0x414, MinOffset 0x420, MaxOffsetNonPenalty 0x42c, MinOffsetNonPenalty 0x438,
    // bInstantMove 0x474 bit 1.
    public sealed class UEHp3InterpManagerActor : UEOctreeActor
    {
        UEHp3InterpPointActor _dest, _last;
        public UEHp3InterpPointActor Dest { get => Obj is null ? _dest : (UEHp3InterpPointActor)Views.Octree(UEHp3View.Get(Obj, K_Dest) as UEObject); set { if (Obj is null) _dest = value; else UEHp3View.Set(Obj, K_Dest, UEHp3View.Obj(value)); } }
        public UEHp3InterpPointActor Last { get => Obj is null ? _last : (UEHp3InterpPointActor)Views.Octree(UEHp3View.Get(Obj, K_Last) as UEObject); set { if (Obj is null) _last = value; else UEHp3View.Set(Obj, K_Last, UEHp3View.Obj(value)); } }
        float _physAlpha, _physRate, _remainingPause;
        public float PhysAlpha { get => Obj is null ? _physAlpha : UEHp3View.F(Obj, K_PhysAlpha); set { if (Obj is null) _physAlpha = value; else UEHp3View.Set(Obj, K_PhysAlpha, value); } }
        public float PhysRate { get => Obj is null ? _physRate : UEHp3View.F(Obj, K_PhysRate); set { if (Obj is null) _physRate = value; else UEHp3View.Set(Obj, K_PhysRate, value); } }
        public float RemainingPause { get => Obj is null ? _remainingPause : UEHp3View.F(Obj, K_RemainingPause); set { if (Obj is null) _remainingPause = value; else UEHp3View.Set(Obj, K_RemainingPause, value); } }
        Vector3 _maxOffset, _minOffset, _maxOffsetNP, _minOffsetNP;
        public Vector3 MaxOffset { get => Obj is null ? _maxOffset : UEHp3View.V(Obj, K_MaxOffset); set { if (Obj is null) _maxOffset = value; else UEHp3View.Set(Obj, K_MaxOffset, value); } }
        public Vector3 MinOffset { get => Obj is null ? _minOffset : UEHp3View.V(Obj, K_MinOffset); set { if (Obj is null) _minOffset = value; else UEHp3View.Set(Obj, K_MinOffset, value); } }
        public Vector3 MaxOffsetNonPenalty { get => Obj is null ? _maxOffsetNP : UEHp3View.V(Obj, K_MaxOffsetNonPenalty); set { if (Obj is null) _maxOffsetNP = value; else UEHp3View.Set(Obj, K_MaxOffsetNonPenalty, value); } }
        public Vector3 MinOffsetNonPenalty { get => Obj is null ? _minOffsetNP : UEHp3View.V(Obj, K_MinOffsetNonPenalty); set { if (Obj is null) _minOffsetNP = value; else UEHp3View.Set(Obj, K_MinOffsetNonPenalty, value); } }
        bool _bInstantMove; public bool bInstantMove { get => Obj is null ? _bInstantMove : UEHp3View.Z(Obj, K_bInstantMove); set { if (Obj is null) _bInstantMove = value; else UEHp3View.Set(Obj, K_bInstantMove, value); } }
        static readonly int K_Dest = UEHp3View.Key("Dest"), K_Last = UEHp3View.Key("Last"), K_PhysAlpha = UEHp3View.Key("PhysAlpha"), K_PhysRate = UEHp3View.Key("PhysRate"),
            K_RemainingPause = UEHp3View.Key("RemainingPause"), K_MaxOffset = UEHp3View.Key("MaxOffset"), K_MinOffset = UEHp3View.Key("MinOffset"),
            K_MaxOffsetNonPenalty = UEHp3View.Key("MaxOffsetNonPenalty"), K_MinOffsetNonPenalty = UEHp3View.Key("MinOffsetNonPenalty"), K_bInstantMove = UEHp3View.Key("bInstantMove");
    }

    // AKWInterpolationPoint (KWGame, HP3 offsets): the bool dword 0x400 (bEndOfPath 1, bInstantNextPath 2, bFaceMoveDirection
    // 4, bSmoothPath 8, bConstantSpeed 0x10, bTurnChange 0x20), bNewRotationSmoothing 0x444 bit 1, Prev 0x498, Next 0x49c,
    // StartControlPoint 0x4a0, EndControlPoint 0x4ac, DesiredSpeed 0x4bc, PathDist 0x4c0, MaxOffset 0x5fc, MinOffset 0x608,
    // MaxOffsetNonPenalty 0x614, MinOffsetNonPenalty 0x620.
    public sealed class UEHp3InterpPointActor : UEOctreeActor
    {
        public const uint bInstantNextPath = 2, bFaceMoveDirection = 4, bConstantSpeed = 0x10;
        UEHp3View.WordBits _w400; uint _flags;
        public uint PointFlags { get => Obj is null ? _flags : UEHp3View.Word(Obj, _w400.For(Obj, 0x400)); set { if (Obj is null) _flags = value; else UEHp3View.SetWord(Obj, _w400.For(Obj, 0x400), value); } }
        bool _bNewRotationSmoothing; public bool bNewRotationSmoothing { get => Obj is null ? _bNewRotationSmoothing : UEHp3View.Z(Obj, K_bNewRotationSmoothing); set { if (Obj is null) _bNewRotationSmoothing = value; else UEHp3View.Set(Obj, K_bNewRotationSmoothing, value); } }
        UEHp3InterpPointActor _prev, _next;
        public UEHp3InterpPointActor Prev { get => Obj is null ? _prev : (UEHp3InterpPointActor)Views.Octree(UEHp3View.Get(Obj, K_Prev) as UEObject); set { if (Obj is null) _prev = value; else UEHp3View.Set(Obj, K_Prev, UEHp3View.Obj(value)); } }
        public UEHp3InterpPointActor Next { get => Obj is null ? _next : (UEHp3InterpPointActor)Views.Octree(UEHp3View.Get(Obj, K_Next) as UEObject); set { if (Obj is null) _next = value; else UEHp3View.Set(Obj, K_Next, UEHp3View.Obj(value)); } }
        Vector3 _startCP, _endCP, _maxOffset, _minOffset, _maxOffsetNP, _minOffsetNP;
        public Vector3 StartControlPoint { get => Obj is null ? _startCP : UEHp3View.V(Obj, K_StartControlPoint); set { if (Obj is null) _startCP = value; else UEHp3View.Set(Obj, K_StartControlPoint, value); } }
        public Vector3 EndControlPoint { get => Obj is null ? _endCP : UEHp3View.V(Obj, K_EndControlPoint); set { if (Obj is null) _endCP = value; else UEHp3View.Set(Obj, K_EndControlPoint, value); } }
        public Vector3 MaxOffset { get => Obj is null ? _maxOffset : UEHp3View.V(Obj, K_MaxOffset); set { if (Obj is null) _maxOffset = value; else UEHp3View.Set(Obj, K_MaxOffset, value); } }
        public Vector3 MinOffset { get => Obj is null ? _minOffset : UEHp3View.V(Obj, K_MinOffset); set { if (Obj is null) _minOffset = value; else UEHp3View.Set(Obj, K_MinOffset, value); } }
        public Vector3 MaxOffsetNonPenalty { get => Obj is null ? _maxOffsetNP : UEHp3View.V(Obj, K_MaxOffsetNonPenalty); set { if (Obj is null) _maxOffsetNP = value; else UEHp3View.Set(Obj, K_MaxOffsetNonPenalty, value); } }
        public Vector3 MinOffsetNonPenalty { get => Obj is null ? _minOffsetNP : UEHp3View.V(Obj, K_MinOffsetNonPenalty); set { if (Obj is null) _minOffsetNP = value; else UEHp3View.Set(Obj, K_MinOffsetNonPenalty, value); } }
        float _desiredSpeed, _pathDist;
        public float DesiredSpeed { get => Obj is null ? _desiredSpeed : UEHp3View.F(Obj, K_DesiredSpeed); set { if (Obj is null) _desiredSpeed = value; else UEHp3View.Set(Obj, K_DesiredSpeed, value); } }
        public float PathDist { get => Obj is null ? _pathDist : UEHp3View.F(Obj, K_PathDist); set { if (Obj is null) _pathDist = value; else UEHp3View.Set(Obj, K_PathDist, value); } }
        static readonly int K_bNewRotationSmoothing = UEHp3View.Key("bNewRotationSmoothing"), K_Prev = UEHp3View.Key("Prev"), K_Next = UEHp3View.Key("Next"),
            K_StartControlPoint = UEHp3View.Key("StartControlPoint"), K_EndControlPoint = UEHp3View.Key("EndControlPoint"), K_MaxOffset = UEHp3View.Key("MaxOffset"),
            K_MinOffset = UEHp3View.Key("MinOffset"), K_MaxOffsetNonPenalty = UEHp3View.Key("MaxOffsetNonPenalty"), K_MinOffsetNonPenalty = UEHp3View.Key("MinOffsetNonPenalty"),
            K_DesiredSpeed = UEHp3View.Key("DesiredSpeed"), K_PathDist = UEHp3View.Key("PathDist");
    }

    // AKWPawnNative's interpolation fields: bInterpolating_IgnoreRot 0x678 bit 1, IPSpeed 0x67c.
    public partial class UEHp3PawnActor
    {
        bool _bInterpolatingIgnoreRot; public bool bInterpolating_IgnoreRot { get => Obj is null ? _bInterpolatingIgnoreRot : UEHp3View.Z(Obj, K_bInterpolating_IgnoreRot); set { if (Obj is null) _bInterpolatingIgnoreRot = value; else UEHp3View.Set(Obj, K_bInterpolating_IgnoreRot, value); } }
        float _ipSpeed; public float IPSpeed { get => Obj is null ? _ipSpeed : UEHp3View.F(Obj, K_IPSpeed); set { if (Obj is null) _ipSpeed = value; else UEHp3View.Set(Obj, K_IPSpeed, value); } }
        static readonly int K_bInterpolating_IgnoreRot = UEHp3View.Key("bInterpolating_IgnoreRot"), K_IPSpeed = UEHp3View.Key("IPSpeed");
    }

    public static class UEHp3Interpolation
    {
        static float F(double x) => (float)x;
        static Vector3 Sub(Vector3 a, Vector3 b) => new(F((double)a.x - b.x), F((double)a.y - b.y), F((double)a.z - b.z));
        static UEOctreeCheckResult NewHit() => new UEOctreeCheckResult { Time = 1f, Item = -1 };
        static NotSupportedException Refused(string what) => new("HP3 AInterpolationManager::performPhysics: " + what + " is not ported (no shipped trigger, stage21_interp.md)");

        // Original: KWGame.dll ?performPhysics@AInterpolationManager@@UAEXM@Z [HP3 0x10006670] (thunk 0x10001271; vtable 0x10015410 +0x120)
        // Each comparison as the x87 tests it: a NaN falls where the jump sends it. Register values are doubles (PC53),
        // memory values floats. The debug Logf when Owner.CollisionRadius == 49.4 (qword) cannot fire for a float.
        public static void PerformPhysics(IUEHp3PhysHost h, UEHp3InterpManagerActor m, float deltaTime)
        {
            UEOctreeActor owner = m.Owner;
            if (owner == null || owner.bDeleteMe) { h.DestroyActor(m); return; }   // XLevel +0xa8 (this, 0)
            Vector3 startLoc = owner.Location, startVel = owner.Velocity;
            float remaining = deltaTime, speed = 0f;
            for (int guard = 0; ; guard++)
            {
                if (guard == 1_000_000) throw new InvalidOperationException("HP3 AInterpolationManager::performPhysics: the segment loop does not end");
                owner = m.Owner;
                if (m.PhysRate == 0f || !owner.bInterpolating || !(remaining > 0f)) break;
                UEHp3PawnActor pawn = owner as UEHp3PawnActor;
                if (pawn is null || !pawn.IsKWPawnNative) throw Refused("an owner that is not a KWPawnNative (IPSpeed 0x67c, bInterpolating_IgnoreRot 0x678 of another class)");
                Vector3 prevLoc = owner.Location;
                float ss = 1f;
                UEHp3InterpPointActor dest = m.Dest;
                if (dest != null)
                {
                    float ip = pawn.IPSpeed;
                    if (ip != 0f) speed = ip;
                    else if (dest.Next is { } next)
                    {
                        double cur = dest.DesiredSpeed > 0f ? dest.DesiredSpeed : UE2Math.Size(owner.Velocity);
                        if (next.DesiredSpeed > 0f) speed = F((1.0 - m.PhysAlpha) * cur + (double)next.DesiredSpeed * m.PhysAlpha);
                        else speed = dest.DesiredSpeed > 0f ? dest.DesiredSpeed : 0f;
                    }
                    if (speed > 0f) { if (dest.PathDist > 0f) ss = F((double)speed / dest.PathDist); }
                    else
                    {
                        float e = F(UE2Math.Size(dest.EndControlPoint)), s = F(UE2Math.Size(dest.StartControlPoint));
                        ss = F(((double)e / s - 1.0) * m.PhysAlpha + 1.0);
                    }
                }
                float oldAlpha = m.PhysAlpha;
                double stepReg = (double)ss * m.PhysRate * remaining;
                float stepF = F(stepReg);
                double newReg = stepReg + oldAlpha;
                float newA = F(newReg);
                m.PhysAlpha = newReg < 0.0 ? 0f : newA < 1f ? newA : 1f;
                bool endReached = false;
                float stepDt = remaining;
                if (newA > 1f && m.RemainingPause <= 0f) stepDt = F((double)stepF - newA + 1.0);
                Vector3 newLoc = owner.Location;
                if (dest == null) endReached = true;
                else
                {
                    if (m.RemainingPause > 0f) throw Refused("the pause branch (RemainingPause > 0)");
                    UEHp3InterpPointActor last = m.Last;
                    FCoords prev;
                    Vector3 startCP = default;
                    if (last != null) { prev = UE2Math.Div(UE2Math.Unit, last.Rotation); prev.Origin = last.Location; startCP = last.StartControlPoint; }
                    else { prev = UE2Math.Div(UE2Math.Unit, dest.Rotation); prev.Origin = owner.Location; }
                    FCoords result = GetInterpolatedPosition(dest, prev, startCP, m.PhysAlpha);
                    newLoc = result.Origin;
                    uint fl = dest.PointFlags;
                    if ((fl & UEHp3InterpPointActor.bConstantSpeed) != 0 && speed > 0f && m.PhysAlpha < 1f && (fl & UEHp3InterpPointActor.bInstantNextPath) == 0)
                    {
                        double rate = UE2Math.Size(Sub(newLoc, prevLoc)) / stepDt;
                        float rateF = F(rate);
                        if ((double)speed * 0.05 < Math.Abs(F(rate - speed)))
                        {
                            newA = F((double)m.PhysRate / rateF * stepDt * ss * speed + oldAlpha);
                            float c = newA < 0f ? 0f : newA < 1f ? newA : 1f;   // FUN_10006630 (thunk 0x10001433): clamp(x, 0, 1)
                            m.PhysAlpha = c;
                            result = GetInterpolatedPosition(m.Dest, prev, startCP, c);
                            newLoc = result.Origin;
                            if (newA > 1f && m.RemainingPause <= 0f) stepDt = F((double)ss * m.PhysRate * remaining - newA + 1.0);
                        }
                    }
                    if ((m.Dest.PointFlags & UEHp3InterpPointActor.bFaceMoveDirection) != 0)
                    {
                        result = UE2Math.Div(UE2Math.Unit, UE2Math.Rotation(Sub(result.Origin, owner.Location)));
                        result.Origin = newLoc;
                    }
                    if (!m.Dest.bNewRotationSmoothing) throw Refused("the old-style rotation smoothing (bNewRotationSmoothing false)");
                    Vector3 delta = Sub(newLoc, owner.Location);
                    UERotator rot = pawn.bInterpolating_IgnoreRot ? owner.Rotation : X87.OrthoRotation(result.X, result.Y, result.Z);
                    h.MoveActor(owner, delta, rot, NewHit(), false, false, false, false);   // XLevel +0xa0
                    if (m.Last is { } l)
                    {
                        m.MaxOffset = GetInterpolatedOffset(l, l.MaxOffset, m.Dest.MaxOffset, m.PhysAlpha);
                        l = m.Last; m.MinOffset = GetInterpolatedOffset(l, l.MinOffset, m.Dest.MinOffset, m.PhysAlpha);
                        l = m.Last; m.MaxOffsetNonPenalty = GetInterpolatedOffset(l, l.MaxOffsetNonPenalty, m.Dest.MaxOffsetNonPenalty, m.PhysAlpha);
                        l = m.Last; m.MinOffsetNonPenalty = GetInterpolatedOffset(l, l.MinOffsetNonPenalty, m.Dest.MinOffsetNonPenalty, m.PhysAlpha);
                    }
                    if (m.Owner == null) return;
                }
                bool fire, forward = m.PhysRate > 0f;
                if (forward)
                {
                    fire = newA > 1f;
                    if (fire) { m.PhysAlpha = 0f; remaining = F(((double)newA - 1.0) / ((double)newA - oldAlpha) * remaining); }
                }
                else
                {
                    fire = newA < 0f;
                    if (fire) { m.PhysAlpha = 1f; remaining = F(-(double)newA / ((double)oldAlpha - newA) * remaining); }
                }
                if (!fire && !endReached) { remaining = 0f; continue; }
                // Original: KWGame.dll ?eventKWInterpolateEnd@AKWInterpolationPoint@@QAEXPAVAInterpolationManager@@K@Z [HP3 0x10002220] (thunk 0x10001195)
                // FindFunctionChecked(KWGAME_KWInterpolateEnd) + ProcessEvent(Other, bForward); else Engine AActor::eventFinishedInterpolation
                if (m.Dest is { } d) h.CallEvent(d, "KWInterpolateEnd", m.Obj ?? (object)m, forward);
                else h.CallEvent(m, "FinishedInterpolation");
                owner = m.Owner;
                if (owner == null) return;
                if (m.bInstantMove) { m.bInstantMove = false; startLoc = prevLoc = owner.Location; }
                double inv = 1.0 / deltaTime;
                float invF = F(inv);
                Vector3 loc = owner.Location;
                owner.Velocity = new Vector3(F((double)invF * F((double)loc.x - prevLoc.x)), F((double)invF * F((double)loc.y - prevLoc.y)), F(((double)loc.z - prevLoc.z) * inv));
                if (UE2Math.Size(owner.Velocity) >= speed) remaining = 0f;
            }
            {
                Vector3 loc = owner.Location;
                double inv = 1.0 / deltaTime;
                float invF = F(inv);
                owner.Velocity = new Vector3(F((double)invF * F((double)loc.x - startLoc.x)), F((double)invF * F((double)loc.y - startLoc.y)), F(((double)loc.z - startLoc.z) * inv));
                float vsize = F(UE2Math.Size(owner.Velocity));
                if (speed > 0f && (double)speed * 1.05f < vsize)
                {
                    float k = F((double)speed / vsize);
                    var target = new Vector3(F((double)F((double)loc.x - startLoc.x) * k + startLoc.x), F(startLoc.y + ((double)loc.y - startLoc.y) * k),
                        F(startLoc.z + (double)F(((double)loc.z - startLoc.z) * k)));
                    h.MoveActor(owner, Sub(target, loc), owner.Rotation, NewHit(), false, false, false, false);
                    owner = m.Owner;
                    if (owner == null) return;
                    loc = owner.Location;
                    owner.Velocity = new Vector3(F((double)invF * ((double)loc.x - startLoc.x)), F(((double)loc.y - startLoc.y) * invF), F((double)F((double)loc.z - startLoc.z) * invF));
                }
                owner = m.Owner;
                Vector3 v = owner.Velocity;
                owner.Acceleration = new Vector3(F((double)invF * ((double)v.x - startVel.x)), F(((double)v.y - startVel.y) * invF), F((double)F((double)v.z - startVel.z) * invF));
            }
        }

        // Original: KWGame.dll ?GetInterpolatedPosition@AKWInterpolationPoint@@QAE?AVFCoords@@V2@VFVector@@MH1@Z [HP3 0x10008e30] (thunk 0x1000137a)
        // (Prev coords, StartControlPoint, Alpha, PauseNum, PrevLocation): the cubic Bezier from prev's origin to this point;
        // PauseNum and PrevLocation are read only by the refused branches.
        public static FCoords GetInterpolatedPosition(UEHp3InterpPointActor pt, FCoords prev, Vector3 startCP, float alpha)
        {
            uint fl = pt.PointFlags;
            if ((fl & UEHp3InterpPointActor.bInstantNextPath) != 0) { FCoords c = UE2Math.Div(UE2Math.Unit, pt.Rotation); c.Origin = pt.Location; return c; }
            double s = 1.0 - alpha;
            float sF = F(s);
            double ss = s * sF, b0 = sF * ss, b1 = ss * alpha * 3.0, b2 = (double)sF * alpha * alpha * 3.0, b3 = (double)alpha * alpha * alpha;
            Vector3 L = pt.Location, E = pt.EndControlPoint, O = prev.Origin;
            float b3Lz = F(b3 * L.z), b3Ly = F(b3 * L.y), b3Lx = F(b3 * L.x);
            float ezb2 = F(((double)L.z + E.z) * b2), eyb2 = F(((double)L.y + E.y) * b2), exb2 = F((double)F((double)L.x + E.x) * b2);
            double sz = (double)startCP.z + O.z, sy = (double)startCP.y + O.y;
            float szF = F(sz), syF = F(sy), sxF = F((double)startCP.x + O.x);
            float szb1 = F(sz * b1), syb1 = F(sy * b1), sxb1 = F(sxF * b1);
            float ozb0 = F(O.z * b0), oyb0 = F(O.y * b0);
            float px = F((double)F((double)F(O.x * b0 + sxb1) + exb2) + b3Lx);
            float py = F((double)F((double)oyb0 + syb1) + eyb2 + b3Ly);
            float pz = F((double)ozb0 + szb1 + ezb2 + b3Lz);
            if ((fl & UEHp3InterpPointActor.bFaceMoveDirection) == 0) throw Refused("GetInterpolatedPosition without bFaceMoveDirection");
            float t = F((double)alpha - (double)0.001f);
            UERotator rot;
            if (t > 0f || float.IsNaN(t))
            {
                // the position a thousandth of alpha back on the same curve: the direction of travel
                double u = 1.0 - t;
                float c0 = F(u * u * u);
                double c1 = u * u * t * 3.0, c2 = u * t * t * 3.0, c3 = (double)t * t * t;
                float c3Lz = F(c3 * L.z), c3Ly = F(c3 * L.y), c3Lx = F(c3 * L.x);
                float ezc2 = F(((double)E.z + L.z) * c2), eyc2 = F(((double)E.y + L.y) * c2), exc2 = F((double)F((double)E.x + L.x) * c2);
                float szc1 = F(szF * c1), syc1 = F(syF * c1);
                float qz = F((double)F((double)F((double)O.z * c0 + szc1) + ezc2) + c3Lz);
                float qy = F((double)O.y * c0 + syc1 + eyc2 + c3Ly);
                float qx = F((double)F((double)F((double)O.x * c0) + sxF * c1) + exc2 + c3Lx);
                rot = UE2Math.Rotation(new Vector3(F((double)px - qx), F((double)py - qy), F((double)pz - qz)));
            }
            else rot = (pt.Prev ?? pt).Rotation;
            FCoords r = UE2Math.Div(UE2Math.Unit, rot);
            r.Origin = new Vector3(px, py, pz);
            return r;
        }

        // Original: KWGame.dll ?GetInterpolatedOffset@AKWInterpolationPoint@@QAE?AVFVector@@V2@0M@Z [HP3 0x100084c0] (thunk 0x10001348)
        public static Vector3 GetInterpolatedOffset(UEHp3InterpPointActor pt, Vector3 a, Vector3 b, float alpha)
        {
            if ((pt.PointFlags & UEHp3InterpPointActor.bInstantNextPath) != 0) return b;
            return new Vector3(F((double)F(((double)b.x - a.x) * alpha) + a.x), F(((double)b.y - a.y) * alpha + a.y), F((double)F((double)b.z - a.z) * alpha + a.z));
        }
    }
}
