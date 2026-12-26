// HP3 (D-93): which collision primitive an actor answers with, from the loaded actor's own fields.
// Source: HP3 Engine.dll disassembly (Russian EA release).
using HP1.Core;

namespace HP1.UEScript
{
    public enum UEHp3PrimitiveKind { None, CollBox, Mesh, StaticMesh, AntiPortal, Cylinder, Brush, FluidSurface, Projector, Terrain }

    public static class UEHp3ActorPrimitive
    {
        // The level has an engine (XLevel->Engine, +0x44) in a running game; without one the engine's primitives
        // (UCollBox at Engine+0x4c, the cylinder at Engine+0x48) are not handed out.
        // Original: Engine.dll ?GetPrimitive@AActor@@UAEPAVUPrimitive@@XZ [HP3 0x103e27c0]
        // Original: Engine.dll ?GetPrimitive@ABrush@@UAEPAVUPrimitive@@XZ [HP3 0x103e2810]
        // The three other overrides hand out an object of their own, made on the first call: AFluidSurfaceInfo
        // [HP3 0x104116c0], AProjector [HP3 0x10491e00], ATerrainInfo [HP3 0x1033c170] (only with sectors, Sectors.Num
        // +0x1334 - a natively loaded array, so the caller says; without them AActor's).
        public static UEHp3PrimitiveKind Kind(UEObject a, bool hasEngine, bool terrainSectors)
        {
            if (UEInterpreter.ClassIsA(a.Class, "FluidSurfaceInfo")) return UEHp3PrimitiveKind.FluidSurface;
            if (UEInterpreter.ClassIsA(a.Class, "Projector")) return UEHp3PrimitiveKind.Projector;
            if (terrainSectors && UEInterpreter.ClassIsA(a.Class, "TerrainInfo")) return UEHp3PrimitiveKind.Terrain;
            if (UEInterpreter.ClassIsA(a.Class, "Brush"))
                return a.GetProp("Brush") != null ? UEHp3PrimitiveKind.Brush : hasEngine ? UEHp3PrimitiveKind.Cylinder : UEHp3PrimitiveKind.None;
            if (hasEngine && a.GetProp("CollideType") is { } collide && System.Convert.ToInt32(collide) == 1) return UEHp3PrimitiveKind.CollBox;
            if (a.GetProp("Mesh") != null) return UEHp3PrimitiveKind.Mesh;
            if (a.GetProp("StaticMesh") != null) return UEHp3PrimitiveKind.StaticMesh;
            if (a.GetProp("AntiPortal") != null) return UEHp3PrimitiveKind.AntiPortal;
            return hasEngine ? UEHp3PrimitiveKind.Cylinder : UEHp3PrimitiveKind.None;
        }
    }
}
