// HP3 (D-93, stage 2): who hears a noise — execMakeNoise, AActor::CheckNoiseHearing and AController::CanHear, ported from the
// HP3 Engine.dll disassembly on the actors' bound views. The UE1 games' route (UELevelRuntime MakeNoiseNative: the PawnList
// walk) is a different body: HP3 walks Level.ControllerList and, unless a player is involved, only controllers whose Tag is
// the noise maker's (a KnowWonder addition [HP3 0x10400bb3..0x10400bc8], not in the second walk).
// x87 at 53 bits (FPCW 0x027F): a register value is a double; a value stored to a float local is rounded there.
// The two world queries are the caller's: XLevel->SingleLineCheck (vtable +0xd4; judged in move_judge.py) and
// UModel::FastLineCheck. Judge: tools/hp3/actornat_judge.py (NOISE; CanHear has no row of its own).
using System;
using HP1.UEScript.Render;
using Vector3 = HP1.UEScript.UEVector;

namespace HP1.UEScript
{
    public interface IUEHp3NoiseHost
    {
        double TimeSeconds { get; }                                     // ULevel +0xd4 (a double)
        bool IsProbing(UEOctreeActor a, string name);
        void HearNoise(UEHp3ControllerActor c, float loudness, UEOctreeActor noiseMaker);   // ?eventHearNoise@AController [HP3 0x10326640]
        // XLevel->SingleLineCheck(Hit, Source, End, Start, TraceFlags, Extent 0) into the caller's FCheckResult
        void SingleLineCheck(UEOctreeCheckResult hit, UEOctreeActor source, Vector3 end, Vector3 start, uint traceFlags);
        bool FastLineCheck(Vector3 end, Vector3 start);                 // ?FastLineCheck@UModel@@QAEEVFVector@@0@Z of XLevel +0x90
        ulong ZoneConnectivity(int zone);                               // XLevel->Model->Zones[zone].Connectivity (UModel +0x128 + 0x18 * zone)
    }

    public static class UEHp3Noise
    {
        static float F(double v) => (float)v;
        static readonly int K_noise1spot = UEHp3View.Key("noise1spot"), K_noise1time = UEHp3View.Key("noise1time"), K_noise1loudness = UEHp3View.Key("noise1loudness"),
            K_noise2spot = UEHp3View.Key("noise2spot"), K_noise2time = UEHp3View.Key("noise2time"), K_noise2loudness = UEHp3View.Key("noise2loudness"),
            K_HearingThreshold = UEHp3View.Key("HearingThreshold"), K_Alertness = UEHp3View.Key("Alertness"), K_Visibility = UEHp3View.Key("Visibility"),
            K_bLOSHearing = UEHp3View.Key("bLOSHearing"), K_bSameZoneHearing = UEHp3View.Key("bSameZoneHearing"), K_bAdjacentZoneHearing = UEHp3View.Key("bAdjacentZoneHearing"),
            K_bMuffledHearing = UEHp3View.Key("bMuffledHearing"), K_bAroundCornerHearing = UEHp3View.Key("bAroundCornerHearing"),
            K_bUsePlayerHearing = UEHp3View.Key("bUsePlayerHearing"), K_Tag = UEHp3View.Key("Tag"), K_NetMode = UEHp3View.Key("NetMode"),
            K_NavigationPointList = UEHp3View.Key("NavigationPointList"), K_nextNavigationPoint = UEHp3View.Key("nextNavigationPoint"),
            K_bPropagatesSound = UEHp3View.Key("bPropagatesSound");

        // Original: Engine.dll ?execMakeNoise@AActor@@QAEXAAUFFrame@@QAX@Z [HP3 0x10471120]
        // Not a client (Level.NetMode != 3) and an Instigator: Loudness *= Instigator.SoundDampening when the Instigator is this
        // actor or its Owner, *= 0.3 [0x1066ca74] when the Instigator's Visibility (+0x411) < 2 (each stored to the float),
        // then CheckNoiseHearing. The rdtsc pair around it is the stat counter.
        public static void MakeNoise(IUEHp3NoiseHost h, UEOctreeActor self, float loudness)
        {
            if (UEHp3View.B(self.Level.Obj, K_NetMode) == 3) return;
            UEOctreeActor inst = self.Instigator;
            if (inst == null) return;
            if (self.Owner == inst || inst == self) loudness = F((double)loudness * ((UEHp3PawnActor)inst).SoundDampening);
            if (UEHp3View.B(inst.Obj, K_Visibility) < 2) loudness = F((double)loudness * 0.3f);
            CheckNoiseHearing(h, self, loudness);
        }

        // AActor / APawn vtable +0x74. Original: Engine.dll ?IsPlayer@APawn@@UAEHXZ [HP3 0x10470980] (Controller && its bIsPlayer);
        // ?IsPlayer@AActor@@UAEHXZ (every other actor; AController and APlayerController do not override it): 0
        static bool IsPlayer(UEOctreeActor a) => a is UEHp3PawnActor p && p.Controller is UEHp3ControllerActor c && c.bIsPlayer;

        // Original: Engine.dll ?CheckNoiseHearing@AActor@@QAEXM@Z [HP3 0x10400890]
        public static void CheckNoiseHearing(IUEHp3NoiseHost h, UEOctreeActor self, float loudness)
        {
            if (self.Instigator is not UEHp3PawnActor inst || inst.Controller == null) return;
            UEObject io = inst.Obj;
            double now = h.TimeSeconds;
            float t = F(now), recent = F(now - 0.2f);   // fst of the double, then fsub 0.2 [0x10667a94] on the unrounded register
            Vector3 loc = self.Location;
            // SizeSquared's register value (`fst` to a local, then `fcomp` of the register)
            double Dist2(int kSpot) { Vector3 s = UEHp3View.V(io, kSpot); return UE2Math.SizeSquared(new Vector3(F((double)s.x - loc.x), F((double)s.y - loc.y), F((double)s.z - loc.z))); }
            // a recent noise in either slot, within 50 units, at least 0.9 [0x1066b67c] as loud: this one is not new
            // (`fcomp; test ah, 0x41; jne`: time > recent; `test ah, 5; jp`: dist < 2500 [0x10667878]; `test ah, 0x41; jnp`: return when <=)
            if (UEHp3View.F(io, K_noise1time) > recent && Dist2(K_noise1spot) < 2500f && (double)loudness * 0.9f <= UEHp3View.F(io, K_noise1loudness)) return;
            if (UEHp3View.F(io, K_noise2time) > recent && Dist2(K_noise2spot) < 2500f && (double)loudness * 0.9f <= UEHp3View.F(io, K_noise2loudness)) return;
            double stale = (double)t - 0.18f;   // the rounded time minus 0.18 [0x1066c844], kept in the register
            void Write(int kTime, int kSpot, int kLoud) { UEHp3View.Set(io, kTime, t); UEHp3View.Set(io, kSpot, loc); UEHp3View.Set(io, kLoud, loudness); }
            if (stale > UEHp3View.F(io, K_noise1time)) Write(K_noise1time, K_noise1spot, K_noise1loudness);
            else if (stale > UEHp3View.F(io, K_noise2time)) Write(K_noise2time, K_noise2spot, K_noise2loudness);
            // both slots recent: slot 1 when it is near and no louder, or when slot 2 is no louder (UE2's own rule: both write slot 1)
            else if (Dist2(K_noise1spot) < 2500f && UEHp3View.F(io, K_noise1loudness) <= loudness || UEHp3View.F(io, K_noise2loudness) <= loudness)
                Write(K_noise1time, K_noise1spot, K_noise1loudness);
            // a player made it or a player is the Instigator's controller's Enemy: every listener; else only those of this Tag
            bool everyone = IsPlayer(inst) || ((UEHp3ControllerActor)inst.Controller).Enemy is { } enemy && IsPlayer(enemy);
            object tag = UEHp3View.Get(self.Obj, K_Tag);
            for (UEHp3ControllerActor c = ((UEHp3LevelInfoActor)self.Level).ControllerList; c != null; c = c.nextController)
            {
                if (c.Pawn == inst || !h.IsProbing(c, "HearNoise")) continue;
                if (!everyone && !UEHp3Level.NameEq(UEHp3View.Get(c.Obj, K_Tag), tag)) continue;
                if (CanHear(h, c, loc, loudness, self)) h.HearNoise(c, loudness, self);   // eventHearNoise: IsProbing again, true here
            }
        }

        // Original: Engine.dll ?CanHear@AController@@QAEHVFVector@@MPAVAActor@@@Z [HP3 0x10400260]
        public static bool CanHear(IUEHp3NoiseHost h, UEHp3ControllerActor c, Vector3 noiseLoc, float loudness, UEOctreeActor other)
        {
            if (UEHp3View.Z(c.Obj, K_bUsePlayerHearing)) return false;
            if (other.Instigator is not UEHp3PawnActor oi || oi.Controller == null || c.Pawn is not UEHp3PawnActor p) return false;
            UEObject po = p.Obj;
            Vector3 pl = p.Location;
            float distSq = F(UE2Math.SizeSquared(new Vector3(F((double)pl.x - noiseLoc.x), F((double)pl.y - noiseLoc.y), F((double)pl.z - noiseLoc.z))));
            double ht = UEHp3View.F(po, K_HearingThreshold), alert = (double)UEHp3View.F(po, K_Alertness) + 1.0;
            if (!(0.0 < alert) && !double.IsNaN(alert)) alert = 0.0;           // `fld 0; fcomp st1; test ah, 1; jne`: 0 < a (or NaN) keeps it
            double perceivedReg = ht * ht * loudness * alert;
            float perceived = F(perceivedReg);                                  // fst into the Loudness slot
            if (perceivedReg < distSq) return false;                            // `test ah, 5; jnp`: below only (NaN goes on)
            UEOctreeActor pz = p.RegionZone, oz = other.RegionZone;
            if ((UEHp3View.Z(po, K_bSameZoneHearing) || UEHp3View.Z(po, K_bAdjacentZoneHearing)) && pz == oz) return true;
            if (UEHp3View.Z(po, K_bAdjacentZoneHearing))
            {
                // 1 << (ZoneNumber & 31), sign-extended (cdq) to the high dword of Connectivity [0x10400394..0x104003c4]
                ulong conn = h.ZoneConnectivity(p.RegionZoneNumber);
                uint lo = 1u << (other.RegionZoneNumber & 31), hi = (int)lo < 0 ? 0xffffffffu : 0u;
                if (((uint)conn & lo | (uint)(conn >> 32) & hi) != 0) return true;
            }
            if (!UEHp3View.Z(po, K_bLOSHearing)) return false;
            var viewPoint = new Vector3(pl.x, pl.y, F((double)p.BaseEyeHeight + pl.z));
            var hit = new UEOctreeCheckResult { Time = 1f, Item = -1 };        // FCheckResult(1.0, NULL) [0x10306a0a]; reused, not reset
            h.SingleLineCheck(hit, c, noiseLoc, viewPoint, 4);
            if (hit.Time == 1f) return true;                                    // `test ah, 0x44; jnp`: equal
            if (UEHp3View.Z(po, K_bMuffledHearing))
            {
                float far4 = F((double)distSq * 4f);                            // 4.0 [0x106699e8], stored over the Other slot
                if (perceived > far4)
                {
                    Vector3 first = hit.Location;
                    h.SingleLineCheck(hit, c, viewPoint, noiseLoc, 4);
                    double s = UE2Math.SizeSquared(new Vector3(F((double)first.x - hit.Location.x), F((double)first.y - hit.Location.y), F((double)first.z - hit.Location.z)));
                    if (perceived > s * s + far4) return true;                  // the register value squared, plus the float
                }
            }
            if (!UEHp3View.Z(po, K_bAroundCornerHearing)) return false;
            // around a corner: the sound-propagating navigation points within reach of both, nearest first (FSortedPathList, 32),
            // each seen from the noise and from the listener's eyes by the BSP alone
            float reach = F((double)perceived * 0.125f);                       // 0.125 [0x1066c800]
            var list = new UEHp3Physics.SortedPathList();
            Vector3 ol = other.Location;
            for (UEObject n = UEHp3View.Get(c.Level.Obj, K_NavigationPointList) as UEObject; n != null; n = UEHp3View.Get(n, K_nextNavigationPoint) as UEObject)
            {
                if (!UEHp3View.Z(n, K_bPropagatesSound)) continue;
                UEOctreeActor nv = c.Views.Octree(n);
                Vector3 nl = nv.Location;
                float d1 = F(UE2Math.SizeSquared(new Vector3(F((double)nl.x - pl.x), F((double)nl.y - pl.y), F((double)nl.z - pl.z))));
                float d2 = F(UE2Math.SizeSquared(new Vector3(F((double)nl.x - ol.x), F((double)nl.y - ol.y), F((double)nl.z - ol.z))));
                if (d1 < reach && d2 < reach) list.AddPath(nv, UEHp3Tick.Ftol((double)d2 + d1));
            }
            for (int i = 0; i < list.Num; i++)
                if (h.FastLineCheck(list[i].Location, noiseLoc) && h.FastLineCheck(list[i].Location, viewPoint)) return true;
            return false;
        }
    }
}
