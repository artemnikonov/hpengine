// HP3 (D-93, stage 2): the controller bodies of the actor tick - AController::ShowSelf with SeePawn and LineOfSightTo,
// GetViewTarget, LocalPlayerController and AActor::GetTopPlayerController - ported from the HP3 Engine.dll disassembly, on
// the octree views. Judge: tools/hp3/move_judge.py (RUN SHOWSELF, SEEPAWN, LOS, VIEWTARGET, LOCALPC, TOPPC).
using System;
using HP1.UEScript.Render;
using Vector3 = HP1.UEScript.UEVector;

namespace HP1.UEScript
{
    public partial class UEHp3ControllerActor
    {
        float _sightCounter; public float SightCounter { get => Obj is null ? _sightCounter : UEHp3View.F(Obj, K_SightCounter); set { if (Obj is null) _sightCounter = value; else UEHp3View.Set(Obj, K_SightCounter, value); } }   // 0x400
        UEOctreeActor _nextController; public UEHp3ControllerActor nextController { get => (UEHp3ControllerActor)(Obj is null ? _nextController : Views.Octree(UEHp3View.Get(Obj, K_nextController) as UEObject)); set { if (Obj is null) _nextController = value; else UEHp3View.Set(Obj, K_nextController, UEHp3View.Obj(value)); } }   // 0x420
        float _stimulus; public float Stimulus { get => Obj is null ? _stimulus : UEHp3View.F(Obj, K_Stimulus); set { if (Obj is null) _stimulus = value; else UEHp3View.Set(Obj, K_Stimulus, value); } }   // 0x424
        Vector3 _lastSeenPos; public Vector3 LastSeenPos { get => Obj is null ? _lastSeenPos : UEHp3View.V(Obj, K_LastSeenPos); set { if (Obj is null) _lastSeenPos = value; else UEHp3View.Set(Obj, K_LastSeenPos, value); } }   // 0x47c
        Vector3 _lastSeeingPos; public Vector3 LastSeeingPos { get => Obj is null ? _lastSeeingPos : UEHp3View.V(Obj, K_LastSeeingPos); set { if (Obj is null) _lastSeeingPos = value; else UEHp3View.Set(Obj, K_LastSeeingPos, value); } }   // 0x488
        float _lastSeenTime; public float LastSeenTime { get => Obj is null ? _lastSeenTime : UEHp3View.F(Obj, K_LastSeenTime); set { if (Obj is null) _lastSeenTime = value; else UEHp3View.Set(Obj, K_LastSeenTime, value); } }   // 0x494
        bool _bLOSflag; public bool bLOSflag { get => Obj is null ? _bLOSflag : UEHp3View.Z(Obj, K_bLOSflag); set { if (Obj is null) _bLOSflag = value; else UEHp3View.Set(Obj, K_bLOSflag, value); } }   // 0x40c bit 0x4
        bool _bEnemyInfoValid; public bool bEnemyInfoValid { get => Obj is null ? _bEnemyInfoValid : UEHp3View.Z(Obj, K_bEnemyInfoValid); set { if (Obj is null) _bEnemyInfoValid = value; else UEHp3View.Set(Obj, K_bEnemyInfoValid, value); } }   // 0x40c bit 0x200
        static readonly int K_SightCounter = UEHp3View.Key("SightCounter"), K_nextController = UEHp3View.Key("nextController"), K_Stimulus = UEHp3View.Key("Stimulus"),
            K_LastSeenPos = UEHp3View.Key("LastSeenPos"), K_LastSeeingPos = UEHp3View.Key("LastSeeingPos"), K_LastSeenTime = UEHp3View.Key("LastSeenTime"),
            K_bLOSflag = UEHp3View.Key("bLOSflag"), K_bEnemyInfoValid = UEHp3View.Key("bEnemyInfoValid");

        // AController vtable +0x1a0
        // Original: Engine.dll ?GetViewTarget@AController@@UAEPAVAActor@@XZ [HP3 0x103fc7f0]
        public virtual UEOctreeActor GetViewTarget(IUEHp3MoveHost h) => Pawn ?? this;

        // AController vtable +0x1b0
        // Original: Engine.dll ?LocalPlayerController@AController@@UAEHXZ [HP3 0x103fbc60]
        public virtual bool LocalPlayerController() => false;
    }

    public partial class UEHp3PlayerControllerActor
    {
        UEOctreeActor _viewTarget; public UEOctreeActor ViewTarget { get => Obj is null ? _viewTarget : (UEOctreeActor)Views.Octree(UEHp3View.Get(Obj, K_ViewTarget) as UEObject); set { if (Obj is null) _viewTarget = value; else UEHp3View.Set(Obj, K_ViewTarget, UEHp3View.Obj(value)); } }   // 0x5d8
        UEOctreeActor _realViewTarget; public UEOctreeActor RealViewTarget { get => Obj is null ? _realViewTarget : (UEOctreeActor)Views.Octree(UEHp3View.Get(Obj, K_RealViewTarget) as UEObject); set { if (Obj is null) _realViewTarget = value; else UEHp3View.Set(Obj, K_RealViewTarget, UEHp3View.Obj(value)); } }   // 0x5dc
        static readonly int K_ViewTarget = UEHp3View.Key("ViewTarget"), K_RealViewTarget = UEHp3View.Key("RealViewTarget");

        // Original: Engine.dll ?LocalPlayerController@APlayerController@@UAEHXZ [HP3 0x103fcbd0]
        // Player (+0x574) != NULL && Player->IsA(UViewport). Every Player object the port makes is the local viewport (a
        // UNetConnection player does not exist in single player), so the IsA is the null test.
        public override bool LocalPlayerController() => HasPlayer;

        // Original: Engine.dll ?GetViewTarget@APlayerController@@UAEPAVAActor@@XZ [HP3 0x103ff930]
        public override UEOctreeActor GetViewTarget(IUEHp3MoveHost h)
        {
            UEOctreeActor rvt = RealViewTarget;
            if (rvt == null)
            {
                if (ViewTarget == null)
                {
                    // Pawn, unless bDeleteMe (0x70 bit 0x1000) or bPendingDelete (0x2c0 bit 0x1000); else the controller itself
                    UEOctreeActor p = Pawn;
                    ViewTarget = p != null && !p.bDeleteMe && !p.bPendingDelete ? p : this;
                }
                return ViewTarget;
            }
            UEOctreeActor old = ViewTarget;
            // RealViewTarget is a controller: its Pawn (+0x3f8)
            UEOctreeActor rp = ((UEHp3ControllerActor)rvt).Pawn;
            if (rp != null) ViewTarget = rp.bDeleteMe ? rvt : rp;
            else if (rvt.IsAPlayerController() && ((UEHp3PlayerControllerActor)rvt).ViewTarget is { } other) ViewTarget = other;
            else if (ViewTarget == null) ViewTarget = rvt;
            // ?eventClientSetViewTarget@APlayerController@@QAEXPAVAActor@@@Z [HP3 0x10326fe0]: no IsProbing
            if (old != ViewTarget && !LocalPlayerController()) h.Event(this, "ClientSetViewTarget", ViewTarget);
            return ViewTarget;
        }
    }

    public partial class UEHp3PawnActor
    {
        float _sightRadius; public float SightRadius { get => Obj is null ? _sightRadius : UEHp3View.F(Obj, K_SightRadius); set { if (Obj is null) _sightRadius = value; else UEHp3View.Set(Obj, K_SightRadius, value); } }   // 0x428
        float _peripheralVision; public float PeripheralVision { get => Obj is null ? _peripheralVision : UEHp3View.F(Obj, K_PeripheralVision); set { if (Obj is null) _peripheralVision = value; else UEHp3View.Set(Obj, K_PeripheralVision, value); } }   // 0x42c
        float _baseEyeHeight; public float BaseEyeHeight { get => Obj is null ? _baseEyeHeight : UEHp3View.F(Obj, K_BaseEyeHeight); set { if (Obj is null) _baseEyeHeight = value; else UEHp3View.Set(Obj, K_BaseEyeHeight, value); } }   // 0x4c0
        static readonly int K_SightRadius = UEHp3View.Key("SightRadius"), K_PeripheralVision = UEHp3View.Key("PeripheralVision"), K_BaseEyeHeight = UEHp3View.Key("BaseEyeHeight");
    }

    public partial class UEHp3LevelInfoActor
    {
        UEOctreeActor _controllerList; public UEHp3ControllerActor ControllerList { get => (UEHp3ControllerActor)(Obj is null ? _controllerList : Views.Octree(UEHp3View.Get(Obj, K_ControllerList) as UEObject)); set { if (Obj is null) _controllerList = value; else UEHp3View.Set(Obj, K_ControllerList, UEHp3View.Obj(value)); } }   // 0x600
        static readonly int K_ControllerList = UEHp3View.Key("ControllerList");
    }

    public static class UEHp3Controller
    {
        static float F(double v) => (float)v;
        static Vector3 Sub(Vector3 a, Vector3 b) => new Vector3(F((double)a.x - b.x), F((double)a.y - b.y), F((double)a.z - b.z));
        // Original: Core.dll ?appFrand@@YAMXZ [HP3 0x10118c40] — rand() * (1/32767 as float), left in the register.
        static double Frand(IUEHp3PhysHost h) => h.Rand() * (double)BitConverter.Int32BitsToSingle(0x38000100);
        static UEHp3PawnActor P(UEOctreeActor a) => (UEHp3PawnActor)a;

        // Original: Engine.dll ?GetTopPlayerController@AActor@@UAEPAVAPlayerController@@XZ [HP3 0x103488b0]
        // The top of the Owner (+0x48) chain when IsAPlayerController (+0x18c) and IsA(APlayerController).
        public static UEHp3PlayerControllerActor GetTopPlayerController(UEOctreeActor a)
        {
            while (a.Owner != null) a = a.Owner;
            return a.IsAPlayerController() ? a as UEHp3PlayerControllerActor : null;
        }

        // Original: Engine.dll ?ShowSelf@AController@@QAEXXZ [HP3 0x10403900]
        // Every other controller of the level's list that is a player or looks at one, with SightCounter < 0 and probing
        // SeePlayer (this a player: NAME 0x154) or SeeMonster (0x158), gets the event if it sees this Pawn.
        public static void ShowSelf(IUEHp3PhysHost h, UEHp3ControllerActor c)
        {
            if (c.Pawn == null) return;
            // the two names' probe bits, resolved once per call (the profile's name table does not change within it)
            bool playerIn = UEProbe.TryBit("SeePlayer", out int playerBit), monsterIn = UEProbe.TryBit("SeeMonster", out int monsterBit);
            for (UEHp3ControllerActor o = ((UEHp3LevelInfoActor)c.Level).ControllerList; o != null; o = o.nextController)
            {
                if (o == c || !c.bIsPlayer && !o.bIsPlayer) continue;
                if (!(o.SightCounter < 0f)) continue;                     // fcomp 0; test ah, 5; jp: on to the next
                bool player = c.bIsPlayer;
                string ev = player ? "SeePlayer" : "SeeMonster";
                bool evIn = player ? playerIn : monsterIn; int evBit = player ? playerBit : monsterBit;
                if (!h.IsProbing(o, ev, evIn, evBit) || !SeePawn(h, o, P(c.Pawn), true)) continue;
                // ?eventSeePlayer@AController [HP3 0x103265d0] / ?eventSeeMonster@AController [HP3 0x10326560]: IsProbing again
                if (h.IsProbing(o, ev, evIn, evBit)) h.Event(o, ev, c.Pawn);
            }
        }

        // Original: Engine.dll ?SeePawn@AController@@QAEKPAVAPawn@@H@Z [HP3 0x10403550]
        public static bool SeePawn(IUEHp3PhysHost h, UEHp3ControllerActor c, UEHp3PawnActor other, bool bMaySkipChecks)
        {
            if (other == null || c.Pawn == null) return false;
            if (other == c.Enemy) return LineOfSightTo(h, c, other, false);
            c.bLOSflag = !c.bLOSflag;
            UEHp3PawnActor pawn = P(c.Pawn);
            double vis = other.Visibility * (double)0.0078125f;
            if (!(1.0 > vis)) vis = 1.0;                                   // fld 1; fcomp st1; test ah, 0x41; jp keeps Visibility/128
            float maxDist = F(vis * pawn.SightRadius);
            float dist2 = F(UE2Math.SizeSquared(Sub(other.Location, pawn.Location)));
            if ((double)maxDist * maxDist < dist2) return false;
            float dist = F(UE2Math.Size(Sub(other.Location, pawn.Location)));
            if (bMaySkipChecks && (double)maxDist * 0.1f < Frand(h) * dist) return false;
            Vector3 dir = UE2Math.SafeNormal(Sub(other.Location, pawn.Location));
            Vector3 v = UEHp3MoveActor.Div(UE2Math.Unit, c.Rotation).X;   // Core ?Vector@FRotator [HP3 0x10107830] of the controller's Rotation
            double dot = ((double)v.y * dir.y + (double)v.x * dir.x) + (double)v.z * dir.z;
            c.Stimulus = F(dot);
            if (dot < pawn.PeripheralVision) return false;
            if (bMaySkipChecks && (double)maxDist * 0.1f < Frand(h) * dist)
            {
                dir.z = F((double)dir.z + dir.z);
                UE2Math.Normalize(ref dir);
                if (((double)v.y * dir.y + (double)v.x * dir.x) + (double)v.z * dir.z < pawn.PeripheralVision) return false;
                float dz = Math.Abs(F((double)other.Location.z - pawn.Location.z));   // FUN_10345020 [HP3 0x10345020]: fabs of the stored float
                if (Frand(h) * dist < dz) return false;
            }
            c.Stimulus = 1f;
            return LineOfSightTo(h, c, other, bMaySkipChecks);
        }

        // Original: Engine.dll ?LineOfSightTo@AController@@QAEKPAVAActor@@H@Z [HP3 0x103ffb00]
        // One FCheckResult serves every trace (it is not reset between them). TraceFlags 0x286, zero extent.
        public static bool LineOfSightTo(IUEHp3PhysHost h, UEHp3ControllerActor c, UEOctreeActor other, bool bUseLOSFlag)
        {
            if (other == null) return false;
            UEOctreeActor vt = c.GetViewTarget(h);
            Vector3 viewPoint = vt.Location;
            if (vt == c.Pawn) viewPoint.z = F((double)viewPoint.z + P(c.Pawn).BaseEyeHeight);
            var hit = new UEOctreeCheckResult { Time = 1f, Item = -1 };
            bool Clear(Vector3 end)
            {
                UEHp3LineCheck.SingleLineCheck(h, hit, c, end, viewPoint, 0x286, default);
                return hit.Actor == null || hit.Actor == other;
            }
            float dist, r = other.CollisionRadius;   // dist: squared, so the radius tests are R·R / dist²
            if (other == c.Enemy)
            {
                if (Clear(other.Location)) return Seen(h, c);
                UEOctreeActor e = c.Enemy;
                if (Clear(new Vector3(e.Location.x, e.Location.y, F((double)P(e).BaseEyeHeight + e.Location.z)))) return Seen(h, c);
                dist = F(UE2Math.SizeSquared(Sub(other.Location, vt.Location)));   // SizeSquared [0x109655a4]: a squared distance
                if (r / (double)dist * r < 0.0001f) return false;
            }
            else
            {
                if (Clear(other.Location)) return true;
                dist = F(UE2Math.SizeSquared(Sub(other.Location, vt.Location)));   // SizeSquared [0x109655a4]: a squared distance
                if (dist > 64000000f) return false;
                if (!(c.bIsPlayer && other.IsAPawn()) && dist > 4000000f) return false;
                if (!(bUseLOSFlag && c.bLOSflag)
                    && Clear(new Vector3(other.Location.x, other.Location.y, F((double)other.CollisionHeight * 0.8 + other.Location.z)))) return true;
                if (bUseLOSFlag && !c.bLOSflag) return false;
                if (r / (double)dist * r < 0.00015f) return false;
            }
            // the four corners of the collision square; the farthest and the nearest from the origin (SizeSquared of the corner
            // itself, as the original computes it) are skipped, and only corners 0..2 are traced
            Vector3 l = other.Location;
            Vector3[] corner =
            {
                new(F((double)l.x - r), F((double)l.y + r), l.z), new(F((double)r + l.x), F((double)r + l.y), l.z),
                new(F((double)l.x - r), F((double)l.y - r), l.z), new(F((double)r + l.x), F((double)l.y - r), l.z),
            };
            float hi = F(UE2Math.SizeSquared(corner[0])), lo = hi;
            int iHi = 0, iLo = 0;
            for (int i = 1; i < 4; i++)
            {
                double d = UE2Math.SizeSquared(corner[i]);
                if (d > hi) { iHi = i; hi = F(d); }
                else if (d < lo) { iLo = i; lo = F(d); }
            }
            for (int i = 0; i < 3; i++)
                if (i != iLo && i != iHi && Clear(corner[i])) return true;
            return false;
        }

        // LineOfSightTo's enemy seen by one of its first two traces [HP3 0x103ffce5]: LastSeenTime, LastSeeingPos (GetViewTarget
        // again), LastSeenPos = Enemy's Location, bEnemyInfoValid. Every other success is a plain return 1 [HP3 0x103ffd4f].
        static bool Seen(IUEHp3PhysHost h, UEHp3ControllerActor c)
        {
            c.LastSeenTime = ((UEHp3LevelInfoActor)c.Level).TimeSeconds;
            c.LastSeeingPos = c.GetViewTarget(h).Location;
            c.LastSeenPos = c.Enemy.Location;
            c.bEnemyInfoValid = true;
            return true;
        }
    }
}
