// HP3 stage 4 (D-93): UMaterial::RequiresSorting (vtable +0x84) of the HP3 Engine.dll material classes, read from each
// class's vtable (constructor -> vtable -> slot +0x84 -> body). Judge: tools/hp3/bsp_judge.py frame (every BSP surface
// material of the judged maps, against the real call).
using System;
using HP1.Core;
using HP1.UEScript;
using UELib.Core;

namespace HP1.UEScript.Render
{
    public static class UE2MaterialSorting
    {
        // Original: Engine.dll not exported: FUN_1031dde0 [HP3 0x1031dde0] (UMaterial vtable 0x10652530 +0x84; also
        // UBitmapMaterial, URenderedMaterial, UConstantColor, UFadeColor, UConstantMaterial, UScriptedTexture,
        // UShadowBitmapMaterial, UTerrainMaterial): returns 0
        // Original: Engine.dll not exported: FUN_1032d550 [HP3 0x1032d550] (UCombiner vtable 0x10653c58 +0x84): returns 0
        // Original: Engine.dll not exported: FUN_1031f1e0 [HP3 0x1031f1e0] (UTexture vtable 0x10664a58 +0x84, UCubemap): +0x80 bit 1 (bAlphaTexture)
        // Original: Engine.dll not exported: FUN_10441760 [HP3 0x10441760] (UShader vtable 0x10653058 +0x84): OutputBlending
        // (+0x5c) 0 with Opacity (+0x40) set, or OutputBlending 2, 3, 5 or 6
        // Original: Engine.dll not exported: FUN_10442a80 [HP3 0x10442a80] (UFinalBlend vtable 0x10653ad8 +0x84): FrameBufferBlending (+0x40) 1..6
        // Original: Engine.dll not exported: FUN_1032a430 [HP3 0x1032a430] (UModifier vtable 0x10653118 +0x84 and every
        // UTexModifier / UMaterialSwitch / UMaterialSequence class): its Material's (+0x3c), 0 when None
        // Fire.dll's texture classes (FireTexture, FluidTexture, FractalTexture, IceTexture, WaterTexture, WaveTexture,
        // WetTexture: vtables 0x105160e8 .. 0x10515688 +0x84 -> thunk 0x1050f9fc -> import ?RequiresSorting@UTexture@@UAEHXZ,
        // Engine thunk 0x10301d7a -> 0x1031f1e0) are UTexture's.
        // A class between the object's and the matched Engine class that comes from a package with native code (isNative)
        // may override the slot: refused. `resolve`: an object reference property's object (null: None).
        public static bool RequiresSorting(UEObject m, Func<object, UEObject> resolve, Func<UClass, bool> isNative)
        {
            for (UClass c = m.Class; c != null; c = UEClassRegistry.Shared.CanonicalSuper(c))
            {
                string pkg = c.Package?.PackageName ?? "";
                if (pkg.Equals("Engine", StringComparison.OrdinalIgnoreCase))
                    switch (c.Name.ToString().ToLowerInvariant())
                    {
                        case "material":
                        case "bitmapmaterial":
                        case "renderedmaterial":
                        case "constantcolor":
                        case "fadecolor":
                        case "constantmaterial":
                        case "scriptedtexture":
                        case "shadowbitmapmaterial":
                        case "terrainmaterial":
                        case "combiner":
                            return false;
                        case "texture":
                        case "cubemap":
                            return UEValue.ToBool(m.GetProp("bAlphaTexture"));
                        case "shader":
                            {
                                byte ob = Convert.ToByte(m.GetProp("OutputBlending") ?? (byte)0);
                                return (ob == 0 && resolve(m.GetProp("Opacity")) != null) || ob is 2 or 3 or 5 or 6;
                            }
                        case "finalblend":
                            return Convert.ToByte(m.GetProp("FrameBufferBlending") ?? (byte)0) is >= 1 and <= 6;
                        case "modifier":
                        case "texmodifier":
                        case "texpanner":
                        case "texrotator":
                        case "texscaler":
                        case "texoscillator":
                        case "texenvmap":
                        case "texcoordsource":
                        case "texmatrix":
                        case "materialswitch":
                        case "materialsequence":
                            return resolve(m.GetProp("Material")) is UEObject inner && RequiresSorting(inner, resolve, isNative);
                        default:
                            throw new NotSupportedException($"UMaterial::RequiresSorting: Engine class {c.Name.ToString()}'s vtable +0x84 is not read");
                    }
                if (pkg.Equals("Fire", StringComparison.OrdinalIgnoreCase) && c.Name.ToString().ToLowerInvariant() is "firetexture" or "fluidtexture"
                    or "fractaltexture" or "icetexture" or "watertexture" or "wavetexture" or "wettexture")
                    return UEValue.ToBool(m.GetProp("bAlphaTexture"));
                if (isNative(c)) throw new NotSupportedException($"UMaterial::RequiresSorting: native class {pkg}.{c.Name.ToString()} may override vtable +0x84 (not read)");
            }
            throw new NotSupportedException($"UMaterial::RequiresSorting: {m.Class?.Name} is not a material");
        }
    }
}
