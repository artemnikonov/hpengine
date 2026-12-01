// URender::Precache's texture flag write — Core-owned.
//
// The render device's PrecacheOnFlip (URenderDevice +0x6c) is set to its config UsePrecache by Flush(1)
// (UD3DRenderDevice::Flush [HP2 0x10002e00 body]: `if (AllowPrecache) PrecacheOnFlip = UsePrecache (+0x9d8)`), which the
// device's SetRes runs when the window opens (UGameEngine::Init's OpenWindow, after the first map) and LoadMap runs for
// every client viewport after ResetInput [HP1 0x1039e5ec] [HP2 0x103a75e2]. The next UGameEngine::Draw, right after
// PlayerCalcView, takes it: `if (RenDev->PrecacheOnFlip && !Viewport->bSuspendPrecaching && !Level->LevelAction)
// { RenDev->PrecacheOnFlip = 0; if (!Level->bNeverPrecache) Render->Precache(Viewport); }` [HP1 0x1039fb29..0x1039fb5f]
// [HP2 0x103a8b89..0x103a8bc5] (Viewport +0x38 bit 4; LevelInfo +0x45c/+0x460 bit 0 HP1, +0x4b8/+0x4bc bit 0 HP2 — the
// Player and LevelInfo declaration order: bWindowsMouseAvailable, bShowWindowsMouse, bSuspendPrecaching;
// LevelAction, bNeverPrecache). Precache walks every live UModel's Surfs and, for a surface with a texture,
// `Surf.Texture->PolyFlags |= Surf.PolyFlags & (PF_Masked | PF_NoSmooth)` [HP1 Render 0x10b1d9a6] [HP2 0x10b1d276] before it
// locks the texture on the device. The bit stays on the texture object: every surface, sprite or tile that draws the
// texture from then on sees it (live HP2 Adv11aCorridor: chamber.Details.tunnelTrim_CorM and grate_cor 0 -> 0x2 at the
// first frame, TEXWATCH).
// Live models here: the level's (with the brush tracker's surfaces), every brush model of its package, and the resident
// Entry level's (UELevelRuntime.Entry.cs) — Entry's map-embedded textures are Entry's own objects and are skipped.
// A map change keeps the bit on every texture object that survives it (PrecacheSurvivors): UGameEngine::LoadMap loads
// the new level BEFORE it resets the old level's loaders and collects garbage, so a texture the new level references is
// never destroyed and never serialized again — ULinkerLoad::CreateExport returns the live Export._Object; only a
// collected texture comes back from disk with its package word.
using System;
using System.Collections.Generic;

namespace HP1.UEScript
{
    public sealed partial class UELevelRuntime
    {
        bool _precacheOnFlip;   // URenderDevice +0x6c
        List<HeadlessBspModel> _entryBrushModels;   // the resident Entry package's (parsed once per session)
        public int PrecacheRuns;   // diagnostics: Precache calls of this level (probe/test)
        public int PrecacheCarried;   // diagnostics: texture words the last load kept from the previous level (probe/test)

        // RenDev->Flush(1): PrecacheOnFlip = UsePrecache of the GameRenderDevice (missing key: loud failure). SoftDrv's Flush
        // is `ret 4` [HP1 SoftDrv 0x10d4ab90] [HP2 0x10d4ab60]: its PrecacheOnFlip stays 0, it never precaches.
        // Original: D3DDrv.dll ?Flush@UD3DRenderDevice@@UAEXH@Z [HP1 0x10002e00] [HP2 0x10002e00] (PrecacheOnFlip line only)
        internal void FlushRenderDeviceAllowPrecache()
        {
            string device = Config?.ResolveSection(UEConfig.ScopeSystem, RenderDeviceRef);
            if (device == "SoftDrv.SoftwareRenderDevice") return;
            if (device != "D3DDrv.D3DRenderDevice")
                throw new NotSupportedException($"RenDev->Flush(1): PrecacheOnFlip of '{device}' not read from its DLL");
            string raw = Config.Get(UEConfig.ScopeSystem, device, "UsePrecache");
            if (string.IsNullOrEmpty(raw))
                throw new System.IO.InvalidDataException($"RenDev.UsePrecache: the device section '{device}' has no UsePrecache key");
            _precacheOnFlip = string.Equals(raw.Trim(), "True", StringComparison.OrdinalIgnoreCase);
        }

        // UGameEngine::Draw's precache branch, after PlayerCalcView (UEWorldFrameProducer.DrawPrecache).
        // Original: Engine.dll ?Draw@UGameEngine@@UAEXPAVUViewport@@HPAEPAH@Z [HP1 0x1039fa40] [HP2 0x103a8aa0] (precache branch)
        void DrawPrecacheBranch(UEInterpreter interp)
        {
            if (!_precacheOnFlip) return;
            if (UEInterpreter.ToBool(Viewport?.GetProp("bSuspendPrecaching"))) return;
            UEObject level = interp?.GetLevelInfo();
            if (level is null || UEInterpreter.ToInt(level.GetProp("LevelAction")) != 0) return;
            _precacheOnFlip = false;
            if (UEInterpreter.ToBool(level.GetProp("bNeverPrecache"))) return;
            Precache();
        }

        // Original: Render.dll ?Precache@URender@@UAEXPAVUViewport@@@Z [HP1 0x10b1d900] [HP2 0x10b1d1d0] (the bodies the
        // thunks at HP1 0x10b011db / HP2 0x10b011e0 jump to; only the flag write — the device locks are presentation)
        void Precache()
        {
            PrecacheRuns++;
            bool changed = PrecacheModel(Bsp, true);
            if (LoadedMapPath is not null)
                foreach (HeadlessBspModel m in HeadlessBspModel.LoadBrushModels(LoadedMapPath)) changed |= PrecacheModel(m, true);
            if (EntryWorld?.Bsp is HeadlessBspModel entry)
            {
                changed |= PrecacheModel(entry, false);
                _entryBrushModels ??= HeadlessBspModel.LoadBrushModels(EntryWorld.LoadedMapPath);
                foreach (HeadlessBspModel m in _entryBrushModels) changed |= PrecacheModel(m, false);
            }
            if (!changed) return;
            // Everything derived from the texture word of this level.
            _surfTexFlags.Clear();
            _coplanarFor = null;
            _fogMaps = null;
        }

        bool PrecacheModel(HeadlessBspModel m, bool ownLevel)
        {
            if (m is null) return false;
            bool changed = false;
            for (int s = 0; s < m.SurfCount; s++)
            {
                SurfMaterialRef mat = m.MaterialOfSurf(s);
                int bits = m.SurfPolyFlagsOf(s) & 0x802;   // PF_Masked | PF_NoSmooth
                if (mat is null || bits == 0 || (!ownLevel && mat.LocalExport > 0)) continue;
                changed |= TextureFacts.OrPrecacheBits(mat, bits);
            }
            return changed;
        }

        // The texture objects whose Precache bits outlive the load of `mapPath`, by IdentityKey; null = every one.
        // LoadMap: StaticLoadObject(ULevel, "MyLevel") [HP1 0x1039c9d7] [HP2 0x103a5a20], then ResetLoaders(old level's
        // package, 0, 1) [HP1 0x1039cadb] [HP2 0x103a5b2c] (only the linker whose LinkerRoot is that package [HP1 Core
        // 0x1015f7ba]), then CollectGarbage(RF_Native) [HP1 0x1039d6a7] [HP2 0x103a6689], skipped when the new level is
        // Entry. A texture another package holds survives while the new level or the resident Entry imports it (census
        // 2026-11-24: no bit-carrying texture is referenced from System/*.u, another texture package or Entry in either
        // campaign; HP1 HProps.Skins.TwoTierChandalierTex0 also stays alive through the chandelier mesh, which reads no
        // texture word in Core). Re-reading it on reuse: ULinkerLoad::CreateExport returns early when Export._Object is
        // set [HP1 Core 0x1014a71c..0x1014a722] [HP2 0x1014bfac..0x1014bfb2].
        // Original: Engine.dll not exported: FUN_1039c130 [HP1 0x1039c130] [HP2 FUN_103a5190 0x103a5190] (UGameEngine::LoadMap: the "MyLevel" StaticLoadObject, ResetLoaders, CollectGarbage(0x4000000) order)
        HashSet<string> PrecacheSurvivors(string mapPath)
        {
            if (string.Equals(System.IO.Path.GetFileNameWithoutExtension(mapPath), "Entry", StringComparison.OrdinalIgnoreCase))
                return null;   // no CollectGarbage: every object survives
            HashSet<string> keys = UEPackageVerify.ImportIdentityKeys(mapPath);
            if (EntryWorld?.LoadedMapPath is string entry)
                keys.UnionWith(_entryImportKeys ??= UEPackageVerify.ImportIdentityKeys(entry));
            return keys;
        }
        HashSet<string> _entryImportKeys;   // the resident Entry package's imports (read once per session)

        // Surf.Texture->PolyFlags bits Precache wrote, by texture object path — live Core state. The frontend reads the
        // frame's copy (WorldFrame.PrecacheBitsOf), never this.
        public int PrecacheTexturePolyFlags(string path) { HP1.Core.UECoreOwner.Check("UELevelRuntime.PrecacheTexturePolyFlags"); return TextureFacts.PrecacheBitsOfPath(path); }
    }
}
