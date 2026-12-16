// HP3 (D-93, stage 2): who hears a sound — the listener walk of execPlaySound / execPlayOwnedSound,
// AController::CheckHearSound and APlayerController::CheckHearSound (vtable +0x19c), AController::CanHearSound,
// ULevel::IsAudibleAt (+0x100) and ULevel::CalculateRadiusMultiplier (+0x104), ported from the HP3 Engine.dll disassembly
// on the octree views. The UE1 games' route (UELevelRuntime.SoundNatives.cs: PawnList, AActor::CheckHearSound, the BSP
// muffling) is a different body: HP3 walks Level.ControllerList and asks each controller's own virtual. The channel Id is
// the shared rule (UEGalaxyChannels.ChannelId: HP3 0x104d5a7a..0x104d5a8b computes the same expression).
// No audio here: the audio device's PlaySound is stage 6. x87 at 53 bits (FPCW 0x027F): a register value is a double.
// Judge: tools/hp3/move_judge.py (RUN HEAR, CANHEAR).
using System;
using HP1.UEScript.Render;
using Vector3 = HP1.UEScript.UEVector;

namespace HP1.UEScript
{
    public partial class UEOctreeActor
    {
        UEOctreeActor _instigator; public UEOctreeActor Instigator { get => Obj is null ? _instigator : Views.Octree(UEHp3View.Get(Obj, K_Instigator) as UEObject); set { if (Obj is null) _instigator = value; else UEHp3View.Set(Obj, K_Instigator, UEHp3View.Obj(value)); } }   // 0x90
        byte _soundOcclusion; public byte SoundOcclusion { get => Obj is null ? _soundOcclusion : UEHp3View.B(Obj, K_SoundOcclusion); set { if (Obj is null) _soundOcclusion = value; else UEHp3View.Set(Obj, K_SoundOcclusion, value); } }   // 0x2ca
        bool _isWeaponClass; public bool IsWeaponClass { get => Obj is null ? _isWeaponClass : UEHp3View.IsA(Obj, "Weapon"); set => Unbound(_isWeaponClass = value); }   // IsA(AWeapon)
        static readonly int K_Instigator = UEHp3View.Key("Instigator"), K_SoundOcclusion = UEHp3View.Key("SoundOcclusion");
    }

    public partial class UEHp3PawnActor
    {
        float _soundDampening; public float SoundDampening { get => Obj is null ? _soundDampening : UEHp3View.F(Obj, K_SoundDampening); set { if (Obj is null) _soundDampening = value; else UEHp3View.Set(Obj, K_SoundDampening, value); } }   // 0x550
        static readonly int K_SoundDampening = UEHp3View.Key("SoundDampening");
    }

    public static class UEHp3Hearing
    {
        // Core .data (?GAudioDefaultRadius@@3MA 0x10197920 = 80.0, ?GAudioMaxRadiusMultiplier@@3MA 0x1019791c = 100.0); written only
        // by ALAudio's console commands (UALAudioSubsystem::Exec WEAPONRADIUS), never in play.
        public const float GAudioDefaultRadius = 80f, GAudioMaxRadiusMultiplier = 100f;
        static float F(double v) => (float)v;

        // The listener walk of execPlaySound [HP3 0x104d5ac2..0x104d5bed] and execPlayOwnedSound [HP3 0x104db785..0x104db921] after
        // the arguments. Volume is dampened by the Instigator when it is this actor or its Owner. The demo-recording branch
        // (XLevel->DemoRecDriver, eventDemoPlaySound) is unreachable: the port records no demo. `viewport`: Client->Viewports'
        // actors (the port's one: the local PlayerController) for a client or a simulated caller; else Level.ControllerList,
        // the bIsPlayer controllers. PlaySound hands the raw Radius to the viewport's actor, every other call the Radius or
        // GAudioDefaultRadius when it is 0 (`fcomp 0; test ah, 0x44; jnp`: NaN keeps the Radius).
        public static void PlaySound(IUEHp3PhysHost h, UEOctreeActor self, bool owned, bool simulatedCaller, UEHp3PlayerControllerActor viewport,
            int index, object sound, byte slot, float volume, bool noOverride, float radius, float pitch, bool attenuate, bool no3D)
        {
            if (sound is null) return;
            UEOctreeActor inst = self.Instigator;
            if (inst != null && (inst == self || inst == self.Owner)) volume = F((double)volume * ((UEHp3PawnActor)inst).SoundDampening);
            int id = UEGalaxyChannels.ChannelId(index, slot, noOverride);
            var parameters = new Vector3(volume, radius, pitch);
            float r = radius == 0f ? GAudioDefaultRadius : radius;
            if (h.NetMode == 3 || !owned && simulatedCaller)
            {
                // Client->Viewports(i)->Actor on this XLevel [HP3 0x104d5b78..0x104d5be1] [HP3 0x104db786..0x104db81a]
                if (viewport != null) Check(h, viewport, self, id, sound, parameters, owned ? r : radius, attenuate, no3D);
                return;
            }
            // PlayOwnedSound: in a net game (NetMode != 0) the controller of self's (or its Owner's) pawn, when that pawn is not
            // locally controlled, plays its own sound [HP3 0x104db838..0x104db881]. Standalone excludes no one.
            if (owned && h.NetMode != 0) throw new NotSupportedException("PlayOwnedSound in a net game: the owner exclusion (APawn::IsLocallyControlled) is not ported");
            for (UEHp3ControllerActor c = ((UEHp3LevelInfoActor)self.Level).ControllerList; c != null; c = c.nextController)
                if (c.bIsPlayer) Check(h, c, self, id, sound, parameters, r, attenuate, no3D);
        }

        // Controller vtable +0x19c
        static void Check(IUEHp3PhysHost h, UEHp3ControllerActor c, UEOctreeActor actor, int id, object sound, Vector3 parameters, float radius, bool attenuate, bool no3D)
        {
            if (c is UEHp3PlayerControllerActor pc) CheckHearSound(h, pc, actor, id, sound, parameters, radius, attenuate, no3D);
            else CheckHearSound(h, c, actor, id, sound, parameters, radius, attenuate, no3D);
        }

        // Original: Engine.dll ?CheckHearSound@AController@@UAEXPAVAActor@@HPAVUSound@@VFVector@@MHH@Z [HP3 0x104db320]
        // With a Pawn probing AIHearSound (NAME 0x15e) that can hear it from its Location: eventAIHearSound with the PAWN's
        // Location as the sound's (0x104db3a6..0x104db3ca); ?eventAIHearSound@AController [HP3 0x10349680] tests IsProbing again.
        public static void CheckHearSound(IUEHp3PhysHost h, UEHp3ControllerActor c, UEOctreeActor actor, int id, object sound, Vector3 parameters, float radius, bool attenuate, bool no3D)
        {
            UEOctreeActor pawn = c.Pawn;
            if (pawn == null || !h.IsProbing(c, "AIHearSound")) return;
            if (!CanHearSound(h, c, pawn.Location, actor, radius)) return;
            if (h.IsProbing(c, "AIHearSound")) h.HearEvent(c, "AIHearSound", actor, id, sound, pawn.Location, parameters, attenuate, no3D);
        }

        // Original: Engine.dll ?CheckHearSound@APlayerController@@UAEXPAVAActor@@HPAVUSound@@VFVector@@MHH@Z [HP3 0x104db410]
        // The sound's location (a weapon's: its Instigator's); GetViewTarget (vtable +0x1a0, for its side effect: the result is
        // not read) and the ViewTarget's Location as the listener's. Heard, or not attenuated, or No3D: eventClientHearSound
        // [HP3 0x10349b90] (no IsProbing) with Volume and Pitch * 1000.0 (0x1066befc).
        public static void CheckHearSound(IUEHp3PhysHost h, UEHp3PlayerControllerActor c, UEOctreeActor actor, int id, object sound, Vector3 parameters, float radius, bool attenuate, bool no3D)
        {
            Vector3 loc = SoundLocation(actor);
            c.GetViewTarget(h);
            bool heard = CanHearSound(h, c, c.ViewTarget.Location, actor, radius);
            if (!heard && attenuate && !no3D) return;
            var p = new Vector3(F((double)parameters.x * 1000f), parameters.y, F((double)parameters.z * 1000f));
            h.HearEvent(c, "ClientHearSound", actor, id, sound, loc, p, attenuate, no3D);
        }

        static Vector3 SoundLocation(UEOctreeActor a) => a.IsWeaponClass && a.Instigator != null ? a.Instigator.Location : a.Location;

        // Original: Engine.dll ?CanHearSound@AController@@QAEHVFVector@@PAVAActor@@M@Z [HP3 0x104d4e80]
        // Audible at the listener (IsAudibleAt): the radius as given; otherwise scaled by the zone distance
        // (CalculateRadiusMultiplier(listener zone, sound zone), PointRegion of the listener first). Then
        // (radius * GAudioMaxRadiusMultiplier) stored to float, squared in the register, against SizeSquared(listener - sound):
        // heard only when strictly greater (`fcompp; test ah, 0x41; jne 0`: equal or NaN is not heard).
        public static bool CanHearSound(IUEHp3PhysHost h, UEHp3ControllerActor c, Vector3 hearLoc, UEOctreeActor soundMaker, float radius)
        {
            Vector3 src = SoundLocation(soundMaker);
            double r = radius;
            if (!IsAudibleAt(h, src, hearLoc, soundMaker, soundMaker.SoundOcclusion))
            {
                byte hearZone = h.PointRegionZoneNumber(hearLoc), srcZone = h.PointRegionZoneNumber(src);
                r = CalculateRadiusMultiplier(h, hearZone, srcZone) * radius;
            }
            var delta = new Vector3(F((double)hearLoc.x - src.x), F((double)hearLoc.y - src.y), F((double)hearLoc.z - src.z));
            float rr = F(r * GAudioMaxRadiusMultiplier);
            return (double)rr * rr > UE2Math.SizeSquared(delta);
        }

        // Original: Engine.dll ?IsAudibleAt@ULevel@@UAEHVFVector@@0PAVAActor@@W4ESoundOcclusion@@@Z [HP3 0x1043bba0]
        // No source: OCCLUSION_BSP; a mover: OCCLUSION_None. Default (0) and BSP (2): UModel::FastLineCheck(sound, listener);
        // StaticMeshes (3): SingleLineCheck(Hit, Source, End = sound, Start = listener, 0x286, zero extent); None (1) and any
        // other value: audible.
        public static bool IsAudibleAt(IUEHp3PhysHost h, Vector3 soundLoc, Vector3 listenerLoc, UEOctreeActor source, byte occlusion)
        {
            int occ = source == null ? 2 : source.IsAMover() ? 1 : occlusion;
            if (occ == 0 || occ == 2) return h.ModelFastLineCheck(soundLoc, listenerLoc);
            if (occ != 3) return true;
            var hit = new UEOctreeCheckResult { Time = 1f, Item = -1 };
            return UEHp3LineCheck.SingleLineCheck(h, hit, source, soundLoc, listenerLoc, 0x286, default);
        }

        // Original: Engine.dll ?CalculateRadiusMultiplier@ULevel@@UAEMHH@Z [HP3 0x1043b5e0]
        // appPow(0.85, ZoneDist[zone1][zone2]^2) (the integer square through fild), returned in the register unrounded.
        public static double CalculateRadiusMultiplier(IUEHp3PhysHost h, int zone1, int zone2)
        {
            int d = h.ZoneDist(zone1, zone2);
            return h.AppPow(0.85, d * d);
        }
    }
}
