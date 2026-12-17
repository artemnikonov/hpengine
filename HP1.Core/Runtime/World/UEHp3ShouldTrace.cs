// HP3 (D-93): AActor's subclasses as the collision octree sees them - the virtuals of the AActor vtable
// [HP3 ??_7AActor@@6B@ 0x10657d60] that each native class overrides (+0x70 GetPlayerPawn, +0xc0 ShouldTrace,
// +0x180..+0x194 IsABrush / IsAMover / IsAVolume / IsAPlayerController / IsAPawn / IsAProjectile), read from the class
// vtables and ported from the HP3 Engine.dll disassembly. AActor's own bodies are UEOctreeActor's. The level wiring
// picks the class by the actor's native class chain. Judge: tools/hp3/collide_judge.py (SHOULD and GPP lines).
namespace HP1.UEScript
{
    public sealed partial class UEHp3MoverActor : UEOctreeActor
    {
        public override bool IsAMover() => true;   // [HP3 0x10324250]

        // Original: Engine.dll ?ShouldTrace@AMover@@UAEHPAVAActor@@K@Z [HP3 0x10324230] (thunk 0x10301a82)
        public override bool ShouldTrace(UEOctreeActor source, uint traceFlags) => (traceFlags & 2) != 0;
    }

    public sealed class UEHp3ProjectorActor : UEOctreeActor
    {
        // Original: Engine.dll ?ShouldTrace@AProjector@@UAEHPAVAActor@@K@Z [HP3 0x1048e640] (thunk 0x10303bca)
        public override bool ShouldTrace(UEOctreeActor source, uint traceFlags) =>
            (traceFlags & 0x4000) != 0 || base.ShouldTrace(source, traceFlags);
    }

    public sealed partial class UEHp3PawnActor : UEOctreeActor
    {
        UEOctreeActor _controller; public UEOctreeActor Controller { get => Obj is null ? _controller : (UEOctreeActor)Views.Octree(UEHp3View.Get(Obj, K_Controller) as UEObject); set { if (Obj is null) _controller = value; else UEHp3View.Set(Obj, K_Controller, UEHp3View.Obj(value)); } }   // +0x3f8
        static readonly int K_Controller = UEHp3View.Key("Controller");

        public override bool IsAPawn() => true;   // [HP3 0x10323a80]

        // Original: Engine.dll ?GetPlayerPawn@APawn@@UBEPAV1@XZ [HP3 0x10470930]: the pawn itself when its Controller is a
        // player controller (vtable +0x18c) with a Player (+0x574).
        public override bool HasPlayerPawn() => Controller != null && Controller.IsAPlayerController() && ((UEHp3PlayerControllerActor)Controller).HasPlayer;

        // Original: Engine.dll ?ShouldTrace@APawn@@UAEHPAVAActor@@K@Z [HP3 0x10470a10] (thunk 0x10303099)
        // The 0x2000 test asks only for a static mesh drawn as one (0x44 not null, DrawType 8); AActor's also takes a mesh.
        public override bool ShouldTrace(UEOctreeActor source, uint traceFlags)
        {
            if (!bShadowCast && (traceFlags & 0x100) != 0) return false;
            if (bOnlyAffectPawns && source != null && !source.IsAPawn()) return false;
            if ((traceFlags & 0x8000) != 0) return bAcceptsProjectors;
            if ((traceFlags & 0x2000) != 0 && HasStaticMesh && DrawType == 8) return true;
            return (traceFlags & 1) != 0;
        }
    }

    public class UEHp3BrushActor : UEOctreeActor
    {
        public override bool IsABrush() => true;   // [HP3 0x10325660]
    }

    // AVolume and its subclasses (APhysicsVolume, ABlockingVolume: the same slots).
    public partial class UEHp3VolumeActor : UEHp3BrushActor
    {
        public override bool IsAVolume() => true;   // [HP3 0x10325f80]

        // Original: Engine.dll ?ShouldTrace@AVolume@@UAEHPAVAActor@@K@Z [HP3 0x103e2fb0] (thunk 0x1030548e)
        public override bool ShouldTrace(UEOctreeActor source, uint traceFlags)
        {
            if (!bShadowCast && (traceFlags & 0x100) != 0) return false;
            if (source != null && source.bOnlyAffectPawns) return false;
            if (bOnlyAffectPawns && source != null && !source.IsAPawn()) return false;
            if (bWorldGeometry && (traceFlags & 0x80) != 0) return true;
            if ((traceFlags & 8) == 0) return false;
            if ((traceFlags & 0x20) != 0) return bProjTarget || (bBlockActors && bBlockPlayers);
            if ((traceFlags & 0x40) == 0) return true;
            return source != null && source.IsBlockedBy(this);
        }
    }

    public sealed partial class UEHp3ProjectileActor : UEOctreeActor
    {
        public override bool IsAProjectile() => true;   // [HP3 0x10327b90]
    }

    public sealed partial class UEHp3PlayerControllerActor : UEHp3ControllerActor
    {
        bool _hasPlayer;
        public bool HasPlayer { get => Obj is null ? _hasPlayer : UEHp3View.Get(Obj, K_Player) != null; set => Unbound(_hasPlayer = value); }   // Player (+0x574) is not null
        static readonly int K_Player = UEHp3View.Key("Player");

        public override bool IsAPlayerController() => true;   // [HP3 0x10327100]
    }
}
