// HP3 (D-93) mover physics: AMover::performPhysics and physMovingBrush, ported from the HP3 Engine.dll disassembly.
// Judge: tools/hp3/move_judge.py (MPERF and MOVINGBRUSH runs).
using System;
using System.Collections;
using HP1.UEScript.Render;
using Vector3 = HP1.UEScript.UEVector;

namespace HP1.UEScript
{
    public partial class UEOctreeActor
    {
        bool _bOnlyDirtyReplication; public bool bOnlyDirtyReplication { get => Obj is null ? _bOnlyDirtyReplication : UEHp3View.Z(Obj, K_bOnlyDirtyReplication); set { if (Obj is null) _bOnlyDirtyReplication = value; else UEHp3View.Set(Obj, K_bOnlyDirtyReplication, value); } }   // 0x78 bit 0x1000
        static readonly int K_bOnlyDirtyReplication = UEHp3View.Key("bOnlyDirtyReplication");
        bool _bNetDirty; public bool bNetDirty { get => Obj is null ? _bNetDirty : UEHp3View.Z(Obj, K_bNetDirty); set { if (Obj is null) _bNetDirty = value; else UEHp3View.Set(Obj, K_bNetDirty, value); } }   // 0x78 bit 0x20
        static readonly int K_bNetDirty = UEHp3View.Key("bNetDirty");
    }

    public partial class UEHp3MoverActor
    {
        byte _MoverGlideType; public byte MoverGlideType { get => Obj is null ? _MoverGlideType : UEHp3View.B(Obj, K_MoverGlideType); set { if (Obj is null) _MoverGlideType = value; else UEHp3View.Set(Obj, K_MoverGlideType, value); } }   // 0x3f9
        static readonly int K_MoverGlideType = UEHp3View.Key("MoverGlideType");
        byte _KeyNum; public byte KeyNum { get => Obj is null ? _KeyNum : UEHp3View.B(Obj, K_KeyNum); set { if (Obj is null) _KeyNum = value; else UEHp3View.Set(Obj, K_KeyNum, value); } }   // 0x3fb
        static readonly int K_KeyNum = UEHp3View.Key("KeyNum");
        byte _PrevKeyNum; public byte PrevKeyNum { get => Obj is null ? _PrevKeyNum : UEHp3View.B(Obj, K_PrevKeyNum); set { if (Obj is null) _PrevKeyNum = value; else UEHp3View.Set(Obj, K_PrevKeyNum, value); } }   // 0x3fc
        static readonly int K_PrevKeyNum = UEHp3View.Key("PrevKeyNum");
        byte _NumKeys; public byte NumKeys { get => Obj is null ? _NumKeys : UEHp3View.B(Obj, K_NumKeys); set { if (Obj is null) _NumKeys = value; else UEHp3View.Set(Obj, K_NumKeys, value); } }   // 0x3fd
        static readonly int K_NumKeys = UEHp3View.Key("NumKeys");
        float _MoveTime; public float MoveTime { get => Obj is null ? _MoveTime : UEHp3View.F(Obj, K_MoveTime); set { if (Obj is null) _MoveTime = value; else UEHp3View.Set(Obj, K_MoveTime, value); } }   // 0x400
        static readonly int K_MoveTime = UEHp3View.Key("MoveTime");
        Vector3 _BasePos; public Vector3 BasePos { get => Obj is null ? _BasePos : UEHp3View.V(Obj, K_BasePos); set { if (Obj is null) _BasePos = value; else UEHp3View.Set(Obj, K_BasePos, value); } }   // 0x764
        static readonly int K_BasePos = UEHp3View.Key("BasePos");
        Vector3 _OldPos; public Vector3 OldPos { get => Obj is null ? _OldPos : UEHp3View.V(Obj, K_OldPos); set { if (Obj is null) _OldPos = value; else UEHp3View.Set(Obj, K_OldPos, value); } }   // 0x770
        static readonly int K_OldPos = UEHp3View.Key("OldPos");
        UERotator _BaseRot; public UERotator BaseRot { get => Obj is null ? _BaseRot : UEHp3View.R(Obj, K_BaseRot); set { if (Obj is null) _BaseRot = value; else UEHp3View.Set(Obj, K_BaseRot, value); } }   // 0x794
        static readonly int K_BaseRot = UEHp3View.Key("BaseRot");
        UERotator _OldRot; public UERotator OldRot { get => Obj is null ? _OldRot : UEHp3View.R(Obj, K_OldRot); set { if (Obj is null) _OldRot = value; else UEHp3View.Set(Obj, K_OldRot, value); } }   // 0x7a0
        static readonly int K_OldRot = UEHp3View.Key("OldRot");
        float _PhysAlpha; public float PhysAlpha { get => Obj is null ? _PhysAlpha : UEHp3View.F(Obj, K_PhysAlpha); set { if (Obj is null) _PhysAlpha = value; else UEHp3View.Set(Obj, K_PhysAlpha, value); } }   // 0x7b8
        static readonly int K_PhysAlpha = UEHp3View.Key("PhysAlpha");
        float _PhysRate; public float PhysRate { get => Obj is null ? _PhysRate : UEHp3View.F(Obj, K_PhysRate); set { if (Obj is null) _PhysRate = value; else UEHp3View.Set(Obj, K_PhysRate, value); } }   // 0x7bc
        static readonly int K_PhysRate = UEHp3View.Key("PhysRate");
        bool _bNoAIRelevance; public bool bNoAIRelevance { get => Obj is null ? _bNoAIRelevance : UEHp3View.Z(Obj, K_bNoAIRelevance); set { if (Obj is null) _bNoAIRelevance = value; else UEHp3View.Set(Obj, K_bNoAIRelevance, value); } }   // 0x7c4 bit 0x40
        static readonly int K_bNoAIRelevance = UEHp3View.Key("bNoAIRelevance");
        float _MoverSpringTime; public float MoverSpringTime { get => Obj is null ? _MoverSpringTime : UEHp3View.F(Obj, K_MoverSpringTime); set { if (Obj is null) _MoverSpringTime = value; else UEHp3View.Set(Obj, K_MoverSpringTime, value); } }   // 0x818
        static readonly int K_MoverSpringTime = UEHp3View.Key("MoverSpringTime");
        float _MoverMaxAmplitude; public float MoverMaxAmplitude { get => Obj is null ? _MoverMaxAmplitude : UEHp3View.F(Obj, K_MoverMaxAmplitude); set { if (Obj is null) _MoverMaxAmplitude = value; else UEHp3View.Set(Obj, K_MoverMaxAmplitude, value); } }   // 0x81c
        static readonly int K_MoverMaxAmplitude = UEHp3View.Key("MoverMaxAmplitude");
        byte _MoverFluctuations; public byte MoverFluctuations { get => Obj is null ? _MoverFluctuations : UEHp3View.B(Obj, K_MoverFluctuations); set { if (Obj is null) _MoverFluctuations = value; else UEHp3View.Set(Obj, K_MoverFluctuations, value); } }   // 0x820
        static readonly int K_MoverFluctuations = UEHp3View.Key("MoverFluctuations");
        float _LastMoveTime; public float LastMoveTime { get => Obj is null ? _LastMoveTime : UEHp3View.F(Obj, K_LastMoveTime); set { if (Obj is null) _LastMoveTime = value; else UEHp3View.Set(Obj, K_LastMoveTime, value); } }   // 0x824
        static readonly int K_LastMoveTime = UEHp3View.Key("LastMoveTime");
        // KeyPos[24] 0x524, KeyRot[24] 0x644 (static arrays: an IList in the bound object)
        readonly Vector3[] _keyPos = new Vector3[24]; readonly UERotator[] _keyRot = new UERotator[24];
        static readonly int K_KeyPos = UEHp3View.Key("KeyPos"), K_KeyRot = UEHp3View.Key("KeyRot");
        public Vector3 KeyPos(int i) => Obj is null ? _keyPos[i] : UEHp3View.Get(Obj, K_KeyPos) is IList l && i < l.Count ? UEValue.AsVector3(l[i]) : default;
        public UERotator KeyRot(int i) => Obj is null ? _keyRot[i] : UEHp3View.Get(Obj, K_KeyRot) is IList l && i < l.Count ? UEValue.AsRotator(l[i]) : default;
        public void SetKey(int i, Vector3 p, UERotator r) { if (Obj is not null) throw new InvalidOperationException("SetKey: an unbound (judge) mover only"); _keyPos[i] = p; _keyRot[i] = r; }

        UEHp3ActorList _antiPortals; public UEHp3ActorList AntiPortals => _antiPortals ??= new UEHp3ActorList(this, "AntiPortals");   // 0x808
    }

    public static partial class UEHp3Physics
    {
        // Original: Engine.dll ?performPhysics@AMover@@UAEXM@Z [HP3 0x10486450] (thunk 0x10307270)
        // AActor's switch with physMovingBrush for 8 (and no 4, 5, 7, 12, 15); bNetDirty for bOnlyDirtyReplication; the
        // rotation is skipped for a rotating mover with bNoAIRelevance not drawn for 2 seconds.
        public static void MoverPerformPhysics(IUEHp3PhysHost h, UEHp3MoverActor a, float deltaTime)
        {
            switch (a.Physics)
            {
                case 2: h.PhysFalling(a, deltaTime, 0); break;
                case 6: PhysProjectile(h, a, deltaTime, 0); break;
                case 8: MoverPhysMovingBrush(h, a, deltaTime); break;
                case 10: PhysTrailer(h, a); break;
                case 13: h.PhysKarma(a, deltaTime); break;
                case 14: h.PhysKarmaRagDoll(a, deltaTime); break;
            }
            if (a.bOnlyDirtyReplication && a.Physics != 5 && a.Physics != 8 && a.Physics != 0) a.bNetDirty = true;
            if (((a.RotationRate.Pitch | a.RotationRate.Yaw | a.RotationRate.Roll) & 0xffff) != 0 && !a.bInterpolating   // Core ?IsZero@FRotator [HP3 0x101052c0]
                && !(a.Physics == 5 && a.bNoAIRelevance && !((double)((UEHp3LevelInfoActor)a.Level).TimeSeconds - a.LastRenderTime < 2.0)))
                PhysicsRotation(h, a, deltaTime);
            if (a.PendingTouch != null)
            {
                // ?eventPostTouch@AActor@@QAEXPAV1@@Z [HP3 0x10320af0]
                if (h.IsProbing(a.PendingTouch, "PostTouch")) h.Event(a.PendingTouch, "PostTouch", a);
                UEOctreeActor p = a.PendingTouch;
                a.PendingTouch = p.PendingTouch;
                p.PendingTouch = null;
            }
        }

        // Original: Engine.dll ?physMovingBrush@AMover@@QAEXM@Z [HP3 0x104da1f0] (thunk 0x10302536)
        // While interpolating: PhysAlpha advances by PhysRate; the glide (1 cubic, 2 a damped spring at the far key) gives
        // the fraction of the way from OldPos / OldRot to BasePos + KeyPos[KeyNum] / BaseRot + KeyRot[KeyNum]; at the key the
        // interpolation ends with KeyFrameReached, and at key 0 the antiportals are drawn again. Velocity is the move over
        // the whole DeltaTime. The ASwingingDoor branch (MoveByForce) is not ported: no shipped map places a SwingingDoor.
        public static void MoverPhysMovingBrush(IUEHp3PhysHost h, UEHp3MoverActor a, float deltaTime)
        {
            if (a.bInterpolating)
                for (int i = 0; i < a.AntiPortals.Count; i++) if (a.AntiPortals[i].DrawType != 0) h.SetDrawType(a.AntiPortals[i], 0);
            if (a.Obj is not null && UEHp3View.IsA(a.Obj, "SwingingDoor"))
                throw new NotSupportedException("HP3 ASwingingDoor::physMovingBrush [HP3 0x104da288] is not ported: no shipped map places a SwingingDoor");
            Vector3 oldLocation = a.Location;
            int k = a.KeyNum;
            if (k >= 24) throw new NotSupportedException($"HP3 physMovingBrush: KeyNum {k} past KeyPos[24] (the original reads KeyPos[24])");
            float totalTime = deltaTime;
            while (a.bInterpolating && deltaTime > 0f)
            {
                double na = (double)deltaTime * a.PhysRate + a.PhysAlpha;
                float newAlpha = F(na);
                if (na > 1.0) { deltaTime = F(((double)newAlpha - 1.0) / ((double)newAlpha - a.PhysAlpha) * deltaTime); newAlpha = 1f; }
                else deltaTime = 0f;
                byte glide = a.MoverGlideType;
                if (glide == 2)
                {
                    byte prev = a.PrevKeyNum, key = a.KeyNum;
                    if (prev < key) { if (key != a.NumKeys - 1) glide = 0; }
                    else if (prev > key && key != 0) glide = 0;
                }
                float alpha;
                if (glide == 1) { double sq = (double)newAlpha * newAlpha; alpha = F(3.0 * sq - sq * newAlpha * 2.0); }
                else if (glide == 2) alpha = SpringAlpha(a, newAlpha);
                else alpha = newAlpha;
                // 0x104da78c: the place and rotation at alpha
                Vector3 kp = a.KeyPos(k), bp = a.BasePos, op = a.OldPos;
                float xt = F((double)kp.x + bp.x);
                float zd = F((double)kp.z + bp.z - op.z);
                double yd = (double)kp.y + bp.y - op.y, xd = (double)xt - op.x;
                float nz = F((double)F((double)zd * alpha) + op.z), ny = F((double)F(yd * alpha) + op.y), nx = F(xd * alpha + op.x);
                var delta = new Vector3(F((double)nx - a.Location.x), F((double)ny - a.Location.y), F((double)nz - a.Location.z));
                UERotator br = a.BaseRot, kr = a.KeyRot(k), or = a.OldRot;
                var newRotation = new UERotator(
                    unchecked(or.Pitch + UE2Math.Ftol((double)unchecked(br.Pitch + kr.Pitch - or.Pitch) * alpha)),
                    unchecked(or.Yaw + UE2Math.Ftol((double)unchecked(br.Yaw + kr.Yaw - or.Yaw) * alpha)),
                    unchecked(or.Roll + UE2Math.Ftol((double)unchecked(br.Roll + kr.Roll - or.Roll) * alpha)));
                if (!h.MoveActor(a, delta, newRotation, NewHit(), false, false, false, false)) continue;
                a.PhysAlpha = newAlpha;
                if (newAlpha != 1f) continue;
                a.bInterpolating = false;
                h.Event(a, "KeyFrameReached", null);   // ?eventKeyFrameReached@AMover@@QAEXXZ [HP3 0x10324150]
                if (k == 0)
                    for (int i = 0; i < a.AntiPortals.Count; i++) if (a.AntiPortals[i].DrawType != 11) h.SetDrawType(a.AntiPortals[i], 11);
            }
            a.Velocity = UE2Math.Div(Sub(a.Location, oldLocation), totalTime);
        }

        // physMovingBrush [HP3 0x104da612..0x104da77f]: the spring. Up to the settle point (MoveTime - MoverSpringTime) /
        // MoveTime (0.75 outside (0, 1)) the way is linear; after it MoverFluctuations swings, each half as high
        // (MoverMaxAmplitude, 0.1 outside (0, 1)), around the end.
        static float SpringAlpha(UEHp3MoverActor a, float newAlpha)
        {
            float settle = F(((double)a.MoveTime - a.MoverSpringTime) / a.MoveTime), amp = a.MoverMaxAmplitude;
            int fluct = a.MoverFluctuations == 0 ? 1 : a.MoverFluctuations;
            if (!((settle > 0f || float.IsNaN(settle)) && (settle < 1f || float.IsNaN(settle)))) settle = 0.75f;
            if (!((amp > 0f || float.IsNaN(amp)) && (amp < 1f || float.IsNaN(amp)))) amp = 0.1f;
            if (!(newAlpha > settle) && !float.IsNaN(newAlpha) && !float.IsNaN(settle)) return F((double)newAlpha / settle);
            float half = F((1.0 - settle) / ((double)fluct * 2.0));
            for (int i = 0; i < fluct; i++)
            {
                double mid = ((double)(2 * i) + 1.0) * half + settle;
                float midF = F(mid), hiF = F((double)midF + half);
                double lo = mid - half, height = amp / (double)(1 << i);
                float heightF = F(height), slope = F(height / half);
                if (newAlpha > lo && !(newAlpha > midF) && !float.IsNaN(midF))
                    return F(1.0 - (double)slope * newAlpha - heightF + (double)slope * midF);
                if (newAlpha > midF && !(newAlpha > hiF) && !float.IsNaN(hiF))
                    return F((double)slope * newAlpha + 1.0 - heightF - (double)slope * midF);
            }
            return 1f;
        }
    }
}
