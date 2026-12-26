// HP3 (D-93) level travel: UGameEngine::Tick's server- and client-travel blocks, UGameEngine::Browse and the travel part of
// UGameEngine::LoadMap (the loading screen, the old level's viewport actors, the new level with the travel info and the URL),
// ported from the HP3 Engine.dll bodies of the origin tags (decompile + disassembly, stage notes
// stage8_travel.md). The travel actors' export and accept records are the HP1/HP2 ones (UELevelRuntime.TravelActor,
// ExportTravelActor, AcceptTravelRecords: one core); the persistent data rides on them (PersistentStore is an Inventory of
// LevelInfo.InventoryCarrierPawn, its TravelExporting copies the keys into GWorldInfo) and the LoadMap passes
// Pre/Restore/PostPersistentDataRestored (UEHp3Level.BeginPlay).
// Refused loudly (no shipped trigger): ?push / ?pop with a hub stack, ?peer, ?failed / ?entry, network URLs, GAME= and the
// DefaultPlayer options SaveURLConfig writes into the user ini.
using System;
using System.Collections.Generic;
using System.IO;
using HP1.Core;
using UELib.Core;

namespace HP1.UEScript
{
    public static class UEHp3Travel
    {
        // UGameEngine::Tick after the queued save [HP3 0x10423537..0x1042370b]: GLevel's LevelInfo NextURL (+0x61c) non-empty ->
        // NextSwitchCountdown (+0x62c) -= DeltaSeconds; at <= 0 (NaN: not) the server travel; else, a first viewport whose
        // TravelURL (+300) is non-empty: the client travel. Either ends the engine tick (no client tick, no frame, no GTicks++).
        // Returns whether it ended the tick.
        // Original: Engine.dll ?Tick@UGameEngine@@UAEXM@Z [HP3 thunk 0x1030336e, body 0x10423000]
        internal static bool EngineTick(UEHp3Game g, float dt)
        {
            UEHp3Map m = g.Map;
            UEObject info = m.Info;
            if (info.GetProp("NextURL") is string next && next.Length > 0)
            {
                float c = info.GetF("NextSwitchCountdown") - dt;
                info.Props.Put("NextSwitchCountdown", c);
                if (!float.IsNaN(c) && c <= 0f)
                {
                    // GIsLoadingLevel = 1; TravelInfo: "?RESTART" (FString ==, case-insensitive) the level's own; else with bNextItems
                    // (+0x628 bit 0) the level's plus each PlayerController with a Player (+0x574) and a Pawn (+0x3f8): the pawn
                    // (LevelInfo.InventoryCarrierPawn +0x668 in its place while exporting, when set) and its Inventory (+0xd4) chain,
                    // keyed by PlayerReplicationInfo (+0x508) PlayerName (+0x414); the viewport's TravelURL is emptied.
                    var travel = NewInfo();
                    bool restart = string.Equals(next, "?RESTART", StringComparison.OrdinalIgnoreCase);
                    if (restart || info.GetZ("bNextItems"))
                    {
                        foreach (var kv in m.Level.TravelInfo ?? NewInfo()) travel[kv.Key] = kv.Value;
                        if (!restart)
                            foreach (UEObject a in m.Level.Actors)
                            {
                                if (a is null || a.Destroyed || !UEHp3View.IsA(a, "PlayerController") || a.GetProp("Player") is null || a.GetProp("Pawn") is not UEObject pawn) continue;
                                UEObject saved = null;
                                if (info.GetProp("InventoryCarrierPawn") is UEObject carrier) { saved = pawn; a.Props.Put("Pawn", carrier); }
                                Export(m, a, travel);
                                if (saved is not null) a.Props.Put("Pawn", saved);
                                g.ViewportTravelUrl = "";
                            }
                    }
                    g.Log?.Invoke($"Server switch level: {next}");
                    // Browse(FURL(&LastURL, NextURL, TRAVEL_Relative), &TravelInfo, Error); then GLevel (re-read: the new level when it
                    // loaded) NextURL = ""
                    Browse(g, UEUrl.Parse(g.LastUrl, next, UEUrl.Relative), travel);
                    g.Map.Info.Props.Put("NextURL", "");
                    return true;
                }
            }
            // [0x104235e3..0x1042370b]: Client->Viewports(0)->TravelURL non-empty
            if (g.ViewportTravelUrl is { Length: > 0 } url)
            {
                var travel = NewInfo();
                if (string.Equals(url, "?RESTART", StringComparison.OrdinalIgnoreCase)) { foreach (var kv in m.Level.TravelInfo ?? NewInfo()) travel[kv.Key] = kv.Value; }
                else if (g.ViewportTravelItems && m.Viewport.GetProp("Actor") is UEObject pc && pc.GetProp("Pawn") is UEObject)
                {
                    // bTravelItems (+0x138): the viewport Actor's Pawn and its Inventory chain (no carrier swap here)
                    Export(m, pc, travel);
                }
                int type = g.ViewportTravelType;
                Browse(g, UEUrl.Parse(g.LastUrl, url, type), travel);
                g.ViewportTravelUrl = "";
                return true;
            }
            return false;
        }

        static Dictionary<string, List<UELevelRuntime.TravelActor>> NewInfo() => new(StringComparer.OrdinalIgnoreCase);

        // ExportTravel of the controller's Pawn, then of each Inventory (+0xd4) to NULL; TMap::Set(PlayerName, text) (one record
        // list per key: the port keeps the parsed records, UELevelRuntime.TravelActor).
        // Original: not exported: FUN_104186f0 [HP3 0x104186f0] (ExportTravel: "Exporting travelling actor of class %s", the
        // bTravel test +0x2c0 bit 7, TravelExporting, the CPF_Travel properties), called from UGameEngine::Tick 0x10423893
        // Original: not exported: FUN_10419a30 [HP3 0x10419a30] (TMap<FString,FString>::Set), called at 0x10423900
        static void Export(UEHp3Map m, UEObject pc, Dictionary<string, List<UELevelRuntime.TravelActor>> travel)
        {
            var defaults = new Dictionary<UClass, UEObject>();
            var recs = new List<UELevelRuntime.TravelActor>();
            void One(UEObject a)
            {
                var r = UELevelRuntime.ExportTravelActor(m.Interp, a, defaults, x => UELifecycle.CallEventArgs(m.Interp, x, "TravelExporting", Array.Empty<object>()));
                if (r is not null) recs.Add(r);
            }
            UEObject pawn = (UEObject)pc.GetProp("Pawn");
            One(pawn);
            var seen = new HashSet<UEObject>(ReferenceEqualityComparer.Instance) { pawn };
            for (UEObject inv = pawn.GetProp("Inventory") as UEObject; inv is not null; inv = inv.GetProp("Inventory") as UEObject)
            {
                if (!seen.Add(inv)) throw new InvalidOperationException($"HP3 travel: a cycle in the Inventory chain of {pawn.GetProp("Name")} (the original loops forever)");
                One(inv);
            }
            string key = (pc.GetProp("PlayerReplicationInfo") as UEObject)?.GetProp("PlayerName")?.ToString() ?? "";
            travel[key] = recs;
            m.Level.Log?.Invoke($"travel export {key}: {string.Join(", ", recs.ConvertAll(r => $"{r.Class?.Name} {r.Name} ({r.Props.Count})"))}");
        }

        // UGameEngine::Browse for the local URLs a standalone game makes [HP3 0x1041a960]: Error = ""; a ".unreal" link file, an
        // invalid URL, ?failed / ?entry, ?pop with a hub stack, a network or external URL are refused; ?pop at hub level 0 returns
        // 0 (nothing loads); ?restart browses LastURL; ?load=n loads "<SavePath>\Save<n>.usa?load" (TRAVEL_Partial over LastURL)
        // and on success copies the hub's Save<n><i>.usa to Game<i>.usa for i < HubStackLevel, deletes the Game<i>.usa left and
        // sets LastURL to the loaded level's URL; a local map URL is LoadMap(URL, TravelInfo). Returns Browse's result.
        // Original: Engine.dll ?Browse@UGameEngine@@UAEHVFURL@@PBV?$TMap@VFString@@V1@@@AAVFString@@@Z [HP3 thunk 0x103021df, body 0x1041a960]
        internal static bool Browse(UEHp3Game g, UEUrl url, Dictionary<string, List<UELevelRuntime.TravelActor>> travel)
        {
            if (url.Map.EndsWith(".unreal", StringComparison.OrdinalIgnoreCase))
                throw new NotSupportedException($"HP3 Browse {url.String()}: a .unreal link file (not ported)");
            g.Log?.Invoke($"Browse: {url.String()}");
            if (url.HasOption("failed") || url.HasOption("entry"))
                throw new NotSupportedException($"HP3 Browse {url.String()}: ?failed / ?entry (abort to Entry) is not ported");
            if (url.HasOption("pop"))
            {
                if (g.Map.Info.GetI("HubStackLevel") < 1) return false;
                throw new NotSupportedException($"HP3 Browse {url.String()}: ?pop of a hub stack (Game<i>.usa) is not ported");
            }
            if (url.HasOption("restart")) url = g.LastUrl.Copy();
            else if (url.GetOption("load=", null) is { } slot)
            {
                // LoadMap(FURL(&LastURL, "%s\Save%i.usa?load", TRAVEL_Partial), NULL): the port's save body (UEHp3Save, D-01) of
                // that slot in the port's save directory
                int n = AppAtoi(slot);
                string file = Path.Combine(g.Boot.SaveDirOrScratch(), $"Save{n}.hp1sav");
                if (!LoadMap(g, UEUrl.Parse(g.LastUrl, $"Save{n}.usa?load", UEUrl.Partial), null, file)) return false;
                if (g.Map.Info.GetI("HubStackLevel") > 0)
                    throw new NotSupportedException("HP3 Browse ?load: the hub stack copies Save<n><i>.usa -> Game<i>.usa are not ported");
                if (Directory.GetFiles(g.Boot.SaveDirOrScratch(), "Game*.usa").Length > 0)
                    throw new NotSupportedException("HP3 Browse ?load: Game<i>.usa files to delete (the hub stack is not ported)");
                g.LastUrl = (g.Map.Level.Url ?? throw new InvalidDataException($"HP3 Browse ?load: Save{n} holds no level URL (a save of an older build)")).Copy();
                return true;
            }
            if (url.Host.Length != 0) throw new NotSupportedException($"HP3 Browse {url.String()}: a network URL");
            return LoadMap(g, url, travel, null);
        }

        static int AppAtoi(string s)
        {
            int i = 0; while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
            bool neg = i < s.Length && s[i] == '-'; if (i < s.Length && (s[i] == '-' || s[i] == '+')) i++;
            long v = 0; while (i < s.Length && char.IsAsciiDigit(s[i])) v = v * 10 + (s[i++] - '0');
            return (int)(neg ? -v : v);
        }

        // UGameEngine::LoadMap with a level up [HP3 0x1041c7f0]: the MyLevel LOAD_Verify (a map that is not there: Error, 0, the
        // old level plays on); with a viewport, a GLevel and no ?quiet: LevelInfo.LevelAction (+0x5ac) = LEVACT_Loading, Pauser
        // (+0x500) = None, PaintProgress (vtable +0xd8: the viewport frame of the old level, presented), Audio->SetViewport(
        // Audio->GetViewport()), LevelAction = 0; then vtable +0xe4 (FUN_10415c50: the viewports' +0x120 = 0, Audio->Exec(
        // "StopMusic"), which UALAudioSubsystem::Exec does not take); each viewport's Actor: Player = NULL, Viewport->Actor =
        // NULL, XLevel->DestroyActor(Pawn) when set, DestroyActor(Actor); the old level is let go (?push: its save to
        // Game<i>.usa, refused). The new level (UEHp3Boot.Load over the carried session); HubStackLevel (+0x5a8): ?load the
        // saved one, ?push +1, ?pop -1 (min 0), ?peer the old one, else 0; LevelEnterText = URL.Map when empty; URL (not for
        // ?load) and TravelInfo onto the level; the play part with the login of the viewport (UEHp3Map.PlayTravel); LastURL = URL.
        // Original: Engine.dll ?LoadMap@UGameEngine@@UAEPAVULevel@@ABVFURL@@PAVUPendingLevel@@PBV?$TMap@VFString@@V1@@@AAVFString@@@Z [HP3 0x1041c7f0]
        // Original: not exported: FUN_104156b0 [HP3 0x104156b0] (UGameEngine::PaintProgress, vtable 0x106572a0 +0xd8)
        // Original: not exported: FUN_10415c50 [HP3 0x10415c50] (vtable 0x106572a0 +0xe4)
        // Original: not exported: FUN_10415ae0 [HP3 0x10415ae0] (MatchViewportsToActors: SpawnPlayActor(Viewport, ROLE_SimulatedProxy, URL))
        static bool LoadMap(UEHp3Game g, UEUrl url, Dictionary<string, List<UELevelRuntime.TravelActor>> travel, string saveFile)
        {
            UEHp3Map old = g.Map;
            byte[] save = null;
            string map;
            if (saveFile is not null)
            {
                if (!File.Exists(saveFile)) { g.Log?.Invoke($"Failed to load '{url.Map}': no save {saveFile}"); return false; }
                save = File.ReadAllBytes(saveFile);
                map = UEHp3Save.MapOf(save);
            }
            else map = Path.GetFileNameWithoutExtension(url.Map);
            string path = UEInstallPath.File(Path.Combine(g.Boot.MapsDir, map + ".unr"));
            if (path is null) { g.Log?.Invoke($"Failed to load '{url.Map}': no map {map}"); return false; }
            HP1.Core.UEGapJournal.Level(map, save is not null ? $"load {Path.GetFileName(saveFile)}" : $"travel {url.String()}");
            foreach (string o in new[] { "push", "peer" })
                if (url.HasOption(o)) throw new NotSupportedException($"HP3 LoadMap {url.String()}: ?{o} (the hub stack's Game<i>.usa) is not ported");
            if (url.GetOption("GAME=", null) is not null) throw new NotSupportedException($"HP3 LoadMap {url.String()}: the GAME= option is not ported");
            foreach (string k in new[] { "Name=", "Team=", "Class=", "Skin=", "Face=", "Voice=", "OverrideClass=" })
                if (url.GetOption(k, null) is not null) throw new NotSupportedException($"HP3 LoadMap {url.String()}: SaveURLConfig of {k} into the user ini is not ported");

            if (!url.HasOption("quiet"))
            {
                old.Info.Props.Put("LevelAction", (byte)1);
                old.Info.Props.Put("Pauser", null);
                g.PresentLoading?.Invoke(g.Frame(old, "loading"));
                old.Audio?.SetViewport();
                if (old.Audio is { } oa && g.PresentAudio is { } pa) pa(oa.Drain());   // the host's output, not the game's state
                old.Info.Props.Put("LevelAction", (byte)0);
            }
            if (old.Viewport.GetProp("Actor") is UEObject pc)
            {
                pc.Props.Put("Player", null);
                old.Viewport.Props.Put("Actor", null);
                if (pc.GetProp("Pawn") is UEObject pawn) old.Level.DestroyActor(pawn, false);
                old.Level.DestroyActor(pc, false);
            }

            UEHp3Map m = g.Boot.Load(path, map, false, old.Natives.GameRandomStateForTest, carry: old, saveLoad: save is not null);
            m.Natives.OnFirstUnported = old.Natives.OnFirstUnported;
            m.Level.Log = old.Level.Log;
            m.Unported = old.Unported;
            if (save is not null)
            {
                // the save package's EndLoad (UEHp3Save.Restore): its class and object imports the process has not made are loaded
                // through the linker replay, their PostLoads and the emitter exports' PostLoads run in GObjLoaded order after the
                // objects are read. NOT ORIGINAL (stand-in): the map's linker replay above made the map's imports, not the save's.
                var order = m.DeferredPostLoads = new List<Action>();
                int exports = 0;
                UEHp3Save.Restore(m.Level, save,
                    o => { exports++; order.Add(() => Render.UE2EmitterViews.PostLoad(o, m.Natives.Ticker.EmitterWorld)); },
                    (pkg, cls) => { if (!m.Linker.IsCreated(pkg, cls)) m.LinkerLoad(new UEHp3Boot.TopLoad(null, pkg, cls)); });
                m.DeferredPostLoads = null;
                m.SaveLoad = false;
                foreach (Action a in order) a();
                g.Log?.Invoke($"load: {order.Count} emitter PostLoads ({exports} of the save's exports, {order.Count - exports} of its imports' loads); {m.SaveLoadSkipped} of the map's not run");
            }
            int hub = old.Info.GetI("HubStackLevel");
            if (save is null) m.Info.Props.Put("HubStackLevel", url.HasOption("pop") ? Math.Max(hub - 1, 0) : 0);
            if (m.Info.GetProp("LevelEnterText") is not string { Length: > 0 }) m.Info.Props.Put("LevelEnterText", url.Map);
            if (save is null) m.Level.Url = url.Copy();
            m.Level.TravelInfo = travel ?? NewInfo();
            g.Map = m;
            m.PlayTravel(url, old);
            if (!HP1.Core.UELevelRelease.Hold("scratch")) { UEHp3ModelPrimitive.LevelGone(); UEHp3LineCheck.LevelGone(); Render.UE2FrameRecycle.LevelGone(); Render.UE2TickScratch.LevelGone(); }
            old.Release();
            if (HP1.Core.UELevelRelease.Poison) g.Boot.CheckSession(m);
            g.LastUrl = url.Copy();
            g.Log?.Invoke($"travel: {old.Name} -> {m.Name} ({url.String()})");
            return true;
        }
    }
}
