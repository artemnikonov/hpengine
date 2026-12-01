// EDITION OF THE PLAYER'S INSTALL — which release of HP1 a root holds, from SHA-1 of its files (every English edition runs, not only US 1.53). The port never runs HP.exe; it identifies the release so that Core can
// select the native behaviour of that release's DLLs and the launcher can name (or refuse) what it found.
//   native set  System/Engine.dll + System/Render.dll (the bodies Core ports);
//   script set  System/HPBase.u (the .u build; Engine.u/HarryPotter.u differ together with it in every known release);
//   exe         System/HP.exe or one of the long names some releases use (seen in players' installs):
//               only the protection (SafeDisc retail / community No-CD) — it carries no game code the port runs.
// Sources: the project's release inventory (hashes of R1..R5) and HP.exe hashes from players' public bug
// reports. The data set of the exe-only rows (EU, IT, the unknown disc) is
// not on hand: such a root identifies as Unknown (Tier Unverified: installed and run with a warning) unless its DLLs/.u
// match a known set.
// HP2 (Chamber of Secrets, build HPCos_021009_1205-1): one Engine.dll build in every known release (EN InstallShield,
// RU EA Hit-Parade, a modified Inno re-release; the maintainer's release notes); the editions differ only in System/hgame.u.
// The game a root holds (Game): HP2 for that Engine.dll, or for an unknown Engine.dll beside System/hgame.u with no
// System/HPBase.u (an unknown HP2 release: Unverified, run with the HP2 bodies; author 2026-11-30); every other root is HP1.
// A parallel RU branch may keep its own table;
// this file is the one owner for the editions it lists.
using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;

namespace HP1.UEScript
{
    public static class UEEdition
    {
        public enum Id { Unknown, US153, US153_NOCD, UK11, UK11_NOCD, RU_EA, RU_EA_NOCD, CITY_PL, MODDED_EN }

        // A native + script set (DLLs and .u of one build). UK11 = the "Fix" EN zip (R3): an earlier build than US 1.53
        // (DLL stamps 2001-10-19..22) with eng/0407/040c/0809 tables; that it is the UK 1.1 retail data is an assumption.
        public enum DataSet { Unknown, US153, UK11, RU_EA, CITY_PL, MODDED_EN, HP2_EN, HP2_RU_EA, HP2_MODIFIED }

        // Which game's scripts and DLLs a root holds (IsHP2). An unrecognised release of either game runs with a warning:
        // an unknown HP1 one with the US bodies, an unknown HP2 one with the HP2 bodies (author 2026-11-30).
        public enum Game { HP1, HP2 }

        // Which DLL bodies Core ports for a root: the Render.dll build (the only DLL whose ported behaviour differs
        // between US153 and UK11). Unknown runs the US bodies.
        public enum RenderSet { Unknown, US153, UK11, RU_EA }

        public readonly record struct ExeInfo(bool NoCD, string Note);

        public sealed record Info(Id Edition, DataSet Data, string ExeName, string ExeSha1, ExeInfo? Exe,
                                  string EngineSha1, string RenderSha1, string HPBaseSha1, string HGameSha1 = null)
        {
            public Game Game => IsHP2(EngineSha1, HPBaseSha1, HGameSha1) ? Game.HP2 : Game.HP1;

            // Which DLL bodies Core ports for this root: by Render.dll alone (a mixed root keeps its Render build).
            public RenderSet Render => RenderSha1 is not null && Renders.TryGetValue(RenderSha1, out RenderSet r) ? r : RenderSet.Unknown;

            // How far the port stands behind this root. An unlisted set whose Engine.dll + Render.dll are a listed
            // build is that build with a changed HPBase.u (a script mod such as the fan 1.55): Modified, as the
            // listed mods are. Any other unlisted set (another release, e.g. EU EN/FR/DE, ES/IT/PT) is Unverified.
            public Support Tier => Data != DataSet.Unknown ? TierOf(Data)
                : Array.Exists(Sets, s => s.Engine == EngineSha1 && s.Render == RenderSha1) ? Support.Modified : Support.Unverified;

            // For an Unverified or Modified root: the warning HP1Setup and HPEngine print (the root is run anyway, loudly).
            public string Warning => Tier switch
            {
                Support.Unverified => "release not in the port's table: " + Hashes,
                Support.Modified => ModifiedWarning,
                _ => null,
            };

            // A new-issue link with the hashes filled in (only file hashes of the game: nothing about the player), so that
            // an unrecognised release can be reported in one click and accepted by adding its row to Sets.
            public string ReportUrl => Tier != Support.Unverified ? null
                : Issues + "/new?title=" + Uri.EscapeDataString("Unrecognised release: " + (ExeSha1 ?? "no exe")[..Math.Min(12, (ExeSha1 ?? "no exe").Length)])
                + "&body=" + Uri.EscapeDataString("Release of the game (language, CD/download, patch): \n\n" + Hashes.Replace(", ", "\n"));

            // The files Identify hashed for this game: HP2 has Game.exe and hgame.u where HP1 has HP.exe and HPBase.u.
            string Hashes => $"System/{ExeName ?? (Game == Game.HP2 ? HP2Exe : "HP.exe")} {ExeSha1 ?? "(not found)"}, "
                + $"System/Engine.dll {EngineSha1 ?? "(not found)"}, System/Render.dll {RenderSha1 ?? "(not found)"}, "
                + (Game == Game.HP2 ? $"System/hgame.u {HGameSha1 ?? "(not found)"}" : $"System/HPBase.u {HPBaseSha1 ?? "(not found)"}")
                + $" — {Issues}";
        }

        // The game scripts or data differ from the release HPEngine is verified against (a patch, a mod such as the
        // unofficial 1.55, a modded re-release, or a damaged copy).
        public const string ModifiedWarning = "This copy of the game is modified (a patch, a mod such as the unofficial 1.55, "
            + "or a modded re-release): HPEngine is verified only against the unmodified game, so the game may not work "
            + "correctly. Before reporting a bug, please check it with the unmodified game.";

        // Exact: the reference the port is proven against. Supported: runs, not proven exact. Unverified: not
        // recognised, runs with a warning. Modified: game scripts changed by a re-release or a mod, runs with a warning.
        public enum Support { Exact, Supported, Unverified, Modified }

        public static Support TierOf(DataSet data) => data switch
        {
            DataSet.US153 => Support.Exact,
            // HP2_EN: the release the HP2 port is built against (en_root; the launcher's HP2 tab). Supported = runs, not
            // proven exact; UEGameProfile.HP2.NotPorted says how far it runs. HP2_RU_EA: the same tier as EN (author
            // 2026-11-17, DECISIONS "HP2 RU EA at EN's tier"): its DLLs, packages and data are EN's byte for byte; hgame.u
            // differs only in a 20-byte SKU string; the rest is its Russian dialogue and text.
            DataSet.UK11 or DataSet.RU_EA or DataSet.HP2_EN or DataSet.HP2_RU_EA => Support.Supported,
            DataSet.Unknown => Support.Unverified,
            _ => Support.Modified,
        };

        public const string Issues = "https://github.com/artemnikonov/hpengine/issues";

        // System/<name> of the game executable, first match wins (some releases rename HP.exe).
        public static readonly string[] ExeNames =
        {
            "HP.exe", "Harry Potter and the Philosophers Stone.exe", "Harry Potter and the Philosopher's Stone.exe",
            "Harry Potter and the Sorcerers Stone.exe", "Harry Potter and the Sorcerer's Stone.exe",
        };

        public static readonly IReadOnlyDictionary<string, ExeInfo> Exes = new Dictionary<string, ExeInfo>
        {
            ["f7abfd7d56a6792e119964aa40af2190b8fe4ec4"] = new(false, "US 1.53 retail, SafeDisc (R1)"),
            ["9aad58812940d27c7cd96d2920c726cc2d2fdde9"] = new(true, "community No-CD, EN (early EN build archive, US no-CD, modded EN build v4)"),
            ["7d5664c62634596fecf09013aa1aaf902a50cb27"] = new(true, "No-CD of the RU EA Hit-Parade release and of an EN image (modded EN build v3)"),
            ["5d7ff458f6a9c3f6ff70725ecb3dada3b320998e"] = new(false, "RU EA Hit-Parade retail, SafeDisc (player report)"),
            ["aac3b600dfc3ee689a2323021d3cf9f5c862cce9"] = new(false, "EU EN/FR/DE retail (player report; SafeDisc or No-CD not known)"),
            ["526232593aa0a5ebb57beed89ddecc9b992ab04f"] = new(false, "ES/IT/PT CD, Italian install (player report)"),
            ["061afa5b6a71a717fe0b4d52e00bdf34adac4847"] = new(false, "ES/IT/PT CD, Italian exe with a community widescreen patch (player report)"),
            ["597899fabeeb52e943356cf9134fa11ad657d29f"] = new(false, "original disc, language and release not known (player report)"),
            ["97882c5533b8eae434b10fab743f812a2993cfe4"] = new(false, "City disc (2002 re-release of US 1.53, Language=pol slot holding English or Russian text), patched SafeDisc exe (R5)"),
        };

        // (Engine.dll, Render.dll, HPBase.u) -> data set. All three must agree: a mixed root is Unknown.
        static readonly (string Engine, string Render, string HPBase, DataSet Set)[] Sets =
        {
            ("318353ee6c160093a8c756d61c6742a2f16fe4df", "8364fe75196806385aba117ce5cca3a0af186be5", "88cb1a9544570d0df481f8ce395ae73027dc83b1", DataSet.US153),
            ("6e42bc9998d84e5eec1b13043c622809ef2f2ac9", "901ff016056447b1d646051eca542b3b2ecf77cc", "5095512b496ce0c0b508747ccf684d795c614658", DataSet.UK11),
            ("4f7c99a64b4e4a2ee62af841bb9ac1462944b3ca", "2fffbb05ff66d9a8fa1225894e0c03cbbf1f5267", "9fa9d84870bb0a545b8378cc92fe26c5a0015a42", DataSet.RU_EA),
            // US DLLs with a modified HPBase.u (and more .u): modded releases, VERSIONS.md R5 / R4 (v3 and v4 share it).
            ("318353ee6c160093a8c756d61c6742a2f16fe4df", "8364fe75196806385aba117ce5cca3a0af186be5", "ca1107bcbf313e722d277bbc92411aad6cc2cb61", DataSet.CITY_PL),
            ("318353ee6c160093a8c756d61c6742a2f16fe4df", "8364fe75196806385aba117ce5cca3a0af186be5", "377a9c32b1589bc321fe3cfaa1fb121c0f4d55d8", DataSet.MODDED_EN),
        };

        // HP2's game executable (every known HP2 release names it so; VERSIONS.md). Hashed only for an HP2 Engine.dll.
        const string HP2Exe = "Game.exe";

        // HP2 Engine.dll (sha1 identical in EN, RU EA and the modified re-release: release notes "Identical across releases").
        static readonly string[] HP2Engines = { "f7b7b69e91b2d5525fe9601e6a5b278af624ed7f" };

        // (HP2 Engine.dll, System/hgame.u) -> data set. EN and RU EA differ only in a 20-byte SKU string of hgame.u; the
        // modified re-release's hgame.u also has 28 bytes of patched bytecode (release notes, "Protection"), so it is Modified.
        static readonly (string Engine, string HGame, DataSet Set)[] HP2Sets =
        {
            ("f7b7b69e91b2d5525fe9601e6a5b278af624ed7f", "f96ef903731c8efdbed2a21cadba0be30a612b39", DataSet.HP2_EN),
            ("f7b7b69e91b2d5525fe9601e6a5b278af624ed7f", "5bb9b8d169b3735c11a10da55800cd95c5105800", DataSet.HP2_RU_EA),
            ("f7b7b69e91b2d5525fe9601e6a5b278af624ed7f", "c2f2894be9ddbae972210877b92384d59bd6d643", DataSet.HP2_MODIFIED),
        };

        // THE ONE RULE for "this root is HP2": a known HP2 Engine.dll, or an Engine.dll that is neither a known HP1 nor HP2
        // build beside System/hgame.u with no System/HPBase.u (author 2026-11-30: every HP2 edition is accepted, as HP1's).
        static bool IsHP2(string engine, string hpbase, string hgame)
            => engine is not null && (Array.IndexOf(HP2Engines, engine) >= 0
                || hgame is not null && hpbase is null && !Array.Exists(Sets, s => s.Engine == engine));

        public static DataSet HP2DataOf(string engineSha1, string hgameSha1)
        {
            foreach (var s in HP2Sets)
                if (s.Engine == engineSha1 && s.HGame == hgameSha1) return s.Set;
            return DataSet.Unknown;
        }

        static readonly Dictionary<string, RenderSet> Renders = new()
        {
            ["8364fe75196806385aba117ce5cca3a0af186be5"] = RenderSet.US153,
            ["901ff016056447b1d646051eca542b3b2ecf77cc"] = RenderSet.UK11,
            ["2fffbb05ff66d9a8fa1225894e0c03cbbf1f5267"] = RenderSet.RU_EA,
        };

        public static DataSet DataOf(string engineSha1, string renderSha1, string hpbaseSha1)
        {
            foreach (var s in Sets)
                if (s.Engine == engineSha1 && s.Render == renderSha1 && s.HPBase == hpbaseSha1) return s.Set;
            return DataSet.Unknown;
        }

        // The edition is the data set; the _NOCD ids only where that release has a retail/No-CD pair and the exe is a
        // known No-CD. An exe outside the table (or missing) leaves the data set's plain id: the port does not run it.
        public static Id Classify(DataSet data, ExeInfo? exe)
        {
            bool nocd = exe is { NoCD: true };
            return data switch
            {
                DataSet.US153 => nocd ? Id.US153_NOCD : Id.US153,
                DataSet.UK11 => nocd ? Id.UK11_NOCD : Id.UK11,
                DataSet.RU_EA => nocd ? Id.RU_EA_NOCD : Id.RU_EA,
                DataSet.CITY_PL => Id.CITY_PL,
                DataSet.MODDED_EN => Id.MODDED_EN,
                _ => Id.Unknown,
            };
        }

        // THE ONE OWNER of "which release is this install": every Core reader (AppInit's NativeOrder, the natives'
        // DataSet, the producer's Render build) asks Of/OfSystem; the files are hashed once per root per process.
        static readonly Dictionary<string, Info> _installs = new(StringComparer.OrdinalIgnoreCase);
        // Identify runs per root (fixture: the root is hashed exactly once however many readers ask).
        internal static readonly Dictionary<string, int> IdentifyRuns = new(StringComparer.OrdinalIgnoreCase);
        public static Info Of(string installRoot)
        {
            string k = Path.GetFullPath(installRoot.TrimEnd('/', '\\'));
            lock (_installs)
            {
                if (!_installs.TryGetValue(k, out Info i)) _installs[k] = i = Identify(k);
                return i;
            }
        }
        public static Info OfSystem(string systemDir) => Of(Path.GetDirectoryName(Path.GetFullPath(systemDir.TrimEnd('/', '\\'))));

        public static Info Identify(string installRoot)
        {
            string key = Path.GetFullPath(installRoot.TrimEnd('/', '\\'));
            lock (IdentifyRuns) IdentifyRuns[key] = IdentifyRuns.GetValueOrDefault(key) + 1;
            string sys = UEInstallPath.Dir(Path.Combine(installRoot, "System"));
            string engine = Sha1Of(sys, "Engine.dll"), render = Sha1Of(sys, "Render.dll"), hpbase = Sha1Of(sys, "HPBase.u");
            // HP2 has no HPBase.u; hgame.u is hashed only where it can make the root HP2 (HP1 roots hash what they did before).
            string hgame = engine is not null && (hpbase is null || Array.IndexOf(HP2Engines, engine) >= 0) ? Sha1Of(sys, "hgame.u") : null;
            if (IsHP2(engine, hpbase, hgame))
            {
                string gameExe = Sha1Of(sys, HP2Exe);
                return new Info(Id.Unknown, HP2DataOf(engine, hgame), gameExe is null ? null : HP2Exe, gameExe, null, engine, render, hpbase, hgame);
            }
            string exeName = null, exeSha = null;
            if (sys is not null)
                foreach (string n in ExeNames)
                    if (UEInstallPath.File(Path.Combine(sys, n)) is { } p) { exeName = Path.GetFileName(p); exeSha = Sha1(p); break; }
            ExeInfo? exe = exeSha is not null && Exes.TryGetValue(exeSha, out ExeInfo e) ? e : null;
            DataSet data = DataOf(engine, render, hpbase);
            return new Info(Classify(data, exe), data, exeName, exeSha, exe, engine, render, hpbase);
        }

        // The x87 evaluation order Core follows where the builds' bodies differ only in it (matched bit for bit for RU). RU_EA: its Engine/Core/Render reassociate the
        // three-term sums of TwoWallAdjust, FBox(FBox, FCoords), operator<<(FBox, FCoords), BoundVisible, DrawLodMesh and
        // execAttachDecal; every other set runs the US 1.53 order (UK11 = US in these bodies). GetFrame skinning is NOT
        // switched: the RU order from the disasm made the RU engine judge worse (STOP, report). One install
        // per process: set by UELevelRuntime.AppInit from the install's data set.
        public static DataSet NativeOrder { get; internal set; } = DataSet.US153;
        internal static bool RuOrder => NativeOrder == DataSet.RU_EA;

        static string Sha1Of(string dir, string name)
            => dir is not null && UEInstallPath.File(Path.Combine(dir, name)) is { } p ? Sha1(p) : null;

        static string Sha1(string path)
        {
            using var s = File.OpenRead(path);
            return Convert.ToHexStringLower(SHA1.HashData(s));
        }
    }
}
