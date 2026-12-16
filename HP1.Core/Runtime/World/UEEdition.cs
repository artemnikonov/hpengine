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
        public enum Id { Unknown, US153, US153_NOCD, UK11, UK11_NOCD, RU_EA, RU_EA_NOCD, CITY_PL, MODDED_EN, ASIA_EA }

        // A native + script set (DLLs and .u of one build). UK11 = the "Fix" EN zip (R3): an earlier build than US 1.53
        // (DLL stamps 2001-10-19..22) with eng/0407/040c/0809 tables; that it is the UK 1.1 retail data is an assumption.
        public enum DataSet
        {
            Unknown, US153, UK11, RU_EA, CITY_PL, MODDED_EN, HP2_EN, HP2_RU_EA, HP2_MODIFIED, HP3_EN, HP3_RU_EA,
            HP3_EN_DA_NO, HP3_PL_CS, HP3_ZH_CN, HP3_ZH_TW, HP2_EN_RE, HP2_EN_FR_DE_NL, HP2_EN_JA, HP2_EN_FI_DA, HP2_EN_KO, HP2_EN_SV_NO, HP2_EN_ES_IT_PT,
            HP3_EN_NL_SV, HP3_FR_DE_IT, HP3_ES_PT, HP3_JA, HP2_EN_ZH_CN, HP2_EN_ZH_TW, HP2_EN_PL, ASIA_EA
        }

        // Which game's scripts and DLLs a root holds (IsHP2). An unrecognised release of either game runs with a warning:
        // an unknown HP1 one with the US bodies, an unknown HP2 one with the HP2 bodies (author 2026-11-30).
        // HP3: Prisoner of Azkaban (PC 2004, UE2), D-93; recognised by its Engine.dll build only (HP3Engines).
        public enum Game { HP1, HP2, HP3 }

        // Which DLL bodies Core ports for a root: the Render.dll build (the only DLL whose ported behaviour differs
        // between US153 and UK11). Unknown runs the US bodies.
        public enum RenderSet { Unknown, US153, UK11, RU_EA }

        public readonly record struct ExeInfo(bool NoCD, string Note);

        public sealed record Info(Id Edition, DataSet Data, string ExeName, string ExeSha1, ExeInfo? Exe,
                                  string EngineSha1, string RenderSha1, string HPBaseSha1, string HGameSha1 = null, string KWGameSha1 = null)
        {
            public Game Game => IsHP3(EngineSha1) ? Game.HP3 : IsHP2(EngineSha1, HPBaseSha1, HGameSha1) ? Game.HP2 : Game.HP1;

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

            // The files Identify hashed for this game: HP2 has Game.exe and hgame.u where HP1 has HP.exe and HPBase.u; HP3
            // hppoa.exe and kwGame.u.
            string Hashes => $"System/{ExeName ?? (Game == Game.HP3 ? HP3Exe : Game == Game.HP2 ? HP2Exe : "HP.exe")} {ExeSha1 ?? "(not found)"}, "
                + $"System/Engine.dll {EngineSha1 ?? "(not found)"}, System/Render.dll {RenderSha1 ?? "(not found)"}, "
                + (Game == Game.HP3 ? $"System/kwGame.u {KWGameSha1 ?? "(not found)"}"
                    : Game == Game.HP2 ? $"System/hgame.u {HGameSha1 ?? "(not found)"}" : $"System/HPBase.u {HPBaseSha1 ?? "(not found)"}")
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
            // HP3_RU_EA: the release the HP3 port is built against (D-93); HP3_EN: the English data the launcher's HP3 tab installs
            // (DECISIONS "HP3 setup in the launcher"): every DLL, map and package but kwGame.u (20 bytes) and the localized files
            // byte-equal to RU EA's. HP3_EN_DA_NO, HP3_PL_CS, HP3_ZH_CN, HP3_ZH_TW: the retail discs of those SKUs (DECISIONS "HP3
            // disc editions"), HP3_EN's data but kwGame.u's 20-byte SKU field and their languages' files: EN's tier; so are
            // HP3_EN_NL_SV, HP3_FR_DE_IT, HP3_ES_PT (DECISIONS "HP3 disc editions: EN-NL-SV, FR-DE-IT, ES-PT"), HP3_JA (the Japanese disc,
            // DECISIONS "HP3 disc editions: JA").
            // HP2_EN_RE, HP2_EN_FR_DE_NL, HP2_EN_JA, HP2_EN_FI_DA, HP2_EN_KO, HP2_EN_SV_NO, HP2_EN_ES_IT_PT, HP2_EN_ZH_CN, HP2_EN_ZH_TW, HP2_EN_PL:
            // the US re-release and the European, Japanese, Finnish-Danish, Korean, Swedish-Norwegian, Spanish-Italian-Portuguese,
            // Simplified Chinese, Traditional Chinese and Polish retail discs (DECISIONS "HP2 disc editions"), HP2_EN's data but hgame.u's 20-byte SKU field and their
            // languages' files: EN's tier, as RU EA.
            // ASIA_EA: EA's Asian re-save of the RU EA build (the Thai and Simplified Chinese discs; DECISIONS "HP1 Asian build"):
            // RU EA's DLLs, every package re-saved; its scripts and defaults are EA's but for the Thai word wrap and a few defaults.
            DataSet.UK11 or DataSet.RU_EA or DataSet.ASIA_EA or DataSet.HP2_EN or DataSet.HP2_RU_EA or DataSet.HP3_EN or DataSet.HP3_RU_EA
                or DataSet.HP3_EN_DA_NO or DataSet.HP3_PL_CS or DataSet.HP3_ZH_CN or DataSet.HP3_ZH_TW
                or DataSet.HP3_EN_NL_SV or DataSet.HP3_FR_DE_IT or DataSet.HP3_ES_PT or DataSet.HP3_JA
                or DataSet.HP2_EN_RE or DataSet.HP2_EN_FR_DE_NL or DataSet.HP2_EN_JA or DataSet.HP2_EN_FI_DA or DataSet.HP2_EN_KO
                or DataSet.HP2_EN_SV_NO or DataSet.HP2_EN_ES_IT_PT or DataSet.HP2_EN_ZH_CN or DataSet.HP2_EN_ZH_TW or DataSet.HP2_EN_PL => Support.Supported,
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
            // RU EA's DLLs with EA's Asian re-saved packages (the Thai and ZH-CN discs; DECISIONS "HP1 Asian build").
            ("4f7c99a64b4e4a2ee62af841bb9ac1462944b3ca", "2fffbb05ff66d9a8fa1225894e0c03cbbf1f5267", "087c47714f11df4e68c2e1db7da7cf8b6bd9df91", DataSet.ASIA_EA),
            // US DLLs with a modified HPBase.u (and more .u): modded releases, VERSIONS.md R5 / R4 (v3 and v4 share it).
            ("318353ee6c160093a8c756d61c6742a2f16fe4df", "8364fe75196806385aba117ce5cca3a0af186be5", "ca1107bcbf313e722d277bbc92411aad6cc2cb61", DataSet.CITY_PL),
            ("318353ee6c160093a8c756d61c6742a2f16fe4df", "8364fe75196806385aba117ce5cca3a0af186be5", "377a9c32b1589bc321fe3cfaa1fb121c0f4d55d8", DataSet.MODDED_EN),
        };

        // US 1.53 SKUs: the retail discs of this build differ in System/HarryPotter.u only by the 20-byte per-SKU string of the
        // default of Harry.eaid (nothing reads it; DECISIONS "HP1 2003 US re-release"). The data set stays US153 (Core runs the
        // same DLLs and scripts, the edition name stays "US 1.53"); HP1Setup accepts these HarryPotter.u SHA-1s as the
        // manifest's (us153.sha1 lists the 1.53 CD's, c53f048d...). Other SKUs: add the file's SHA-1 here.
        public static readonly string[] Us153SkuHarryPotterU =
        {
            "88f3d2e2f6e4b7469966e2f0769c9b440e3b62cb",   // EA's 2003 US re-release (automenu, ad/, eDocs/)
            "d601570d3b58cf18994df8f3330a1cd29e3a56e0",   // Polish CD (System/0 pol only)
            "a424d2ed7276f2d5df87bd5bd86b2ebca1dcee4f",   // Brazilian PT-ES CD (System/0 spa, System/1 bra)
            "02325f9f94cdc0c43adcdb37ad56cf0fe96b4d48",   // EU ES-IT-PT re-release (System/0 spa, 1 ita, 2 por)
        };

        // UK 1.1 SKUs: the same 20-byte Harry.eaid field of the UK 1.1 build's HarryPotter.u (uk11.sha1 lists the EU EN-FR-DE
        // disc's, a63557e5...); data set UK11, as Us153SkuHarryPotterU for US153 (DECISIONS "HP1 disc SKUs").
        public static readonly string[] Uk11SkuHarryPotterU =
        {
            "d99719b7ee4e4820c809d443cbd1215a04006b3f",   // Scandinavian EN-SV-NO-DA-FI disc (System/0 eng .. 4 nor)
        };

        // The EA international discs of the RU EA build (DECISIONS "HP1 EA edition"): HP1Setup checks them against ea.sha1 (its
        // HarryPotter.u is the EN-FR-NL disc's); the other SKUs of that build, the same Harry.eaid field. Data set RU_EA: Core runs
        // the same DLLs and the bytecode of the files present.
        public static readonly string[] EaSkuHarryPotterU =
        {
            "8ca60764985373b0af776357f1a414494eaa7c4b",   // Japanese disc (System/0 jap)
            "a3394595e2bf4c339bd0e4f984ddd17bb3756887",   // Korean disc (System/0 kor)
            "763746a4df54157fccc7f42357f748319f7e518a",   // Traditional Chinese (ZH-TW) disc (System/0 tra)
        };

        // The Asian re-save's other SKU (asia.sha1 lists the ZH-CN disc's HarryPotter.u, c1802daa...): the same Harry.eaid field.
        public static readonly string[] AsiaSkuHarryPotterU =
        {
            "178142447c03e973b139802ade72d6b12cd4d4ed",   // Thai disc (System/0 tha)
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
            // The retail discs of DECISIONS "HP2 disc editions": hgame.u differs from EN's only in the SKU field (201890..201909).
            ("f7b7b69e91b2d5525fe9601e6a5b278af624ed7f", "d20e879e1f5a713f672da0c0f4e23292f5ce4051", DataSet.HP2_EN_RE),
            ("f7b7b69e91b2d5525fe9601e6a5b278af624ed7f", "1a4fadd2939c5b3851b235d887107d0c629f43cf", DataSet.HP2_EN_FR_DE_NL),
            ("f7b7b69e91b2d5525fe9601e6a5b278af624ed7f", "9881b99b6f8838cfe131ad846651b1c9d2a2ca4e", DataSet.HP2_EN_JA),
            ("f7b7b69e91b2d5525fe9601e6a5b278af624ed7f", "2dd074b2d2866a7b8792ffe9bc509f9bec136ef5", DataSet.HP2_EN_FI_DA),
            ("f7b7b69e91b2d5525fe9601e6a5b278af624ed7f", "cf0c600af6cd7929aef26b2bf81a4d2aec430255", DataSet.HP2_EN_KO),
            ("f7b7b69e91b2d5525fe9601e6a5b278af624ed7f", "bec2c3d2672362c3c3d7a988a60a1cfaf47df39b", DataSet.HP2_EN_SV_NO),
            ("f7b7b69e91b2d5525fe9601e6a5b278af624ed7f", "85851f000766a84ad6a072259c8657bd0a725535", DataSet.HP2_EN_ES_IT_PT),
            ("f7b7b69e91b2d5525fe9601e6a5b278af624ed7f", "c749f5ab13cbf246af428f17d40df3717b2ca890", DataSet.HP2_EN_ZH_CN),
            ("f7b7b69e91b2d5525fe9601e6a5b278af624ed7f", "511165e65b1ddffbf40c27388ff82010e4b8608d", DataSet.HP2_EN_ZH_TW),
            ("f7b7b69e91b2d5525fe9601e6a5b278af624ed7f", "6c27327191b776da35f57952e3ec25cb3b633f4a", DataSet.HP2_EN_PL),
        };

        // HP3 (D-93): its game executable and Engine.dll. The Russian EA CD ("HPPOA 3 547") and an English preinstalled copy
        // ("HPPOA 3 544", the same Engine.dll) are on hand; another HP3 release (an Engine.dll not listed) is not recognised as
        // HP3 until its row is added.
        const string HP3Exe = "hppoa.exe";
        static readonly string[] HP3Engines = { "ea421b44a0acf668ad76cb209eca193774fcb4be" };
        static bool IsHP3(string engine) => engine is not null && Array.IndexOf(HP3Engines, engine) >= 0;

        // (HP3 Engine.dll, System/kwGame.u) -> data set. EN and RU EA differ in kwGame.u only by 20 bytes (as HP2's hgame.u SKU
        // bytes); the rest of the editions is their localized dialogue, text and five movies. The EN-DA-NO, PL-CS, ZH-CN, ZH-TW,
        // EN-NL-SV, FR-DE-IT, ES-PT and JA retail discs (Version.txt HPPOA 3 546 / 546 / 550 / 546 / 546 / 546 / 547 / 550) differ from EN's
        // kwGame.u in the same 20 bytes. The field is not one per SKU: FR-DE-IT's kwGame.u is ZH-TW's byte for byte and ES-PT's
        // is RU EA's (DECISIONS "HP3 disc editions: EN-NL-SV, FR-DE-IT, ES-PT"). What differs between such SKUs is their
        // languages: Languages = the System/Default.ini [Engine.Engine] Language values their discs install (a language part's
        // Default.ini; int: none written). A kwGame.u of one row is that row's whatever the Language; of several, the row whose
        // Languages has the install's Language (any case), none: Unknown.
        static readonly (string Engine, string KWGame, string[] Languages, DataSet Set)[] HP3Sets =
        {
            ("ea421b44a0acf668ad76cb209eca193774fcb4be", "789fec0babebd5fd158b582c0af9966ac010d941", new[] { "int" }, DataSet.HP3_EN),
            ("ea421b44a0acf668ad76cb209eca193774fcb4be", "f12b75664ee5a1d06726117be4990ffb1fcc24eb", new[] { "Rus" }, DataSet.HP3_RU_EA),
            ("ea421b44a0acf668ad76cb209eca193774fcb4be", "a3ad9e1c8872ae9047ffba1210d327c92fd295b4", new[] { "int", "Dan", "Nor" }, DataSet.HP3_EN_DA_NO),
            ("ea421b44a0acf668ad76cb209eca193774fcb4be", "b08bf4261891befa1731529ea43e92bff5ad7986", new[] { "int", "Pol", "Cze" }, DataSet.HP3_PL_CS),
            ("ea421b44a0acf668ad76cb209eca193774fcb4be", "611cfa195d280dcb00b9baf022f9515442d4c9a6", new[] { "Sim" }, DataSet.HP3_ZH_CN),
            ("ea421b44a0acf668ad76cb209eca193774fcb4be", "7eb1ecb16174f033eed543b39410240c9bad6f20", new[] { "Tra" }, DataSet.HP3_ZH_TW),
            ("ea421b44a0acf668ad76cb209eca193774fcb4be", "585b5f671b5a458243272e815b619d83532d1acc", new[] { "int", "Dut", "Swe" }, DataSet.HP3_EN_NL_SV),
            ("ea421b44a0acf668ad76cb209eca193774fcb4be", "7eb1ecb16174f033eed543b39410240c9bad6f20", new[] { "Fre", "Ger", "Ita" }, DataSet.HP3_FR_DE_IT),
            ("ea421b44a0acf668ad76cb209eca193774fcb4be", "f12b75664ee5a1d06726117be4990ffb1fcc24eb", new[] { "Spa", "Bra", "Por" }, DataSet.HP3_ES_PT),
            ("ea421b44a0acf668ad76cb209eca193774fcb4be", "7eb1ecb16174f033eed543b39410240c9bad6f20", new[] { "Jap" }, DataSet.HP3_JA),
        };

        // language: the install's System/Default.ini [Engine.Engine] Language ("" or null: none, i.e. int); it decides only
        // when the kwGame.u is several rows'.
        public static DataSet HP3DataOf(string engineSha1, string kwgameSha1, string language)
        {
            var rows = Array.FindAll(HP3Sets, s => s.Engine == engineSha1 && s.KWGame == kwgameSha1);
            if (rows.Length == 1) return rows[0].Set;
            string lang = string.IsNullOrEmpty(language) ? "int" : language;
            foreach (var s in rows)
                if (Array.Exists(s.Languages, l => l.Equals(lang, StringComparison.OrdinalIgnoreCase))) return s.Set;
            return DataSet.Unknown;
        }

        // [Engine.Engine] Language= of an HP3 install's System/Default.ini ("" if none; the last one wins, as FConfigFile).
        // File.ReadLines honours a UTF-16 BOM.
        static string HP3Language(string sys)
        {
            if (sys is null || UEInstallPath.File(Path.Combine(sys, "Default.ini")) is not { } ini) return "";
            bool inside = false;
            string value = "";
            foreach (string raw in File.ReadLines(ini))
            {
                string l = raw.Trim();
                if (l.StartsWith('[')) inside = l.Equals("[Engine.Engine]", StringComparison.OrdinalIgnoreCase);
                else if (inside && l.StartsWith("Language=", StringComparison.OrdinalIgnoreCase)) value = l[9..].Trim();
            }
            return value;
        }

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
                DataSet.ASIA_EA => Id.ASIA_EA,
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
            if (IsHP3(engine))   // before IsHP2: an HP3 root also has System/HGame.u and no HPBase.u
            {
                string hp3Exe = Sha1Of(sys, HP3Exe), kwgame = Sha1Of(sys, "kwGame.u");
                return new Info(Id.Unknown, HP3DataOf(engine, kwgame, HP3Language(sys)), hp3Exe is null ? null : HP3Exe, hp3Exe, null, engine, render, hpbase, KWGameSha1: kwgame);
            }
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
        // execAttachDecal (ASIA_EA ships the same three DLLs, so the same order); every other set runs the US 1.53 order (UK11 = US in these bodies). GetFrame skinning is NOT
        // switched: the RU order from the disasm made the RU engine judge worse (STOP, report). One install
        // per process: set by UELevelRuntime.AppInit from the install's data set.
        public static DataSet NativeOrder { get; internal set; } = DataSet.US153;
        internal static bool RuOrder => NativeOrder is DataSet.RU_EA or DataSet.ASIA_EA;

        static string Sha1Of(string dir, string name)
            => dir is not null && UEInstallPath.File(Path.Combine(dir, name)) is { } p ? Sha1(p) : null;

        static string Sha1(string path)
        {
            using var s = File.OpenRead(path);
            return Convert.ToHexStringLower(SHA1.HashData(s));
        }
    }
}
