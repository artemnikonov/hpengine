// HP1Setup — installs the game data for HPEngine from the player's own copy of Harry Potter (2001, PC).
//
//   HP1Setup [--game hp2|hp3] [--dest <dir>] [--language <code>] <source> [<source> ...]
//   HP1Setup                        (in a terminal: asks for the source)
//   HP1Setup --unpack-cab <data1.hdr> <dir>   (test: only unpacks an InstallShield cabinet)
//   HP1Setup --unpack-image <image> <dir>    (test: only writes a disc image's files, DiscImage.cs)
//   HP1Setup --check-manifests               (test: the manifests agree with UEEdition)
//   HP1Setup --add-mod <install> <source>    (a mod folder or archive into <install>/Mods: MOD <name> | ERROR add_mod <why>)
//
// <source>: the installed game folder, the game CD (its drive or mount point), a folder copy of the CD, a .zip of
// those, a disc image .iso / .bin+.cue / .mdf+.mds / .img(+.ccd) (DiscImage.cs, every system), or a game installer: Inno
// Setup (Setup.exe with its Setup-1.bin, unpacked by the bundled innoextract), InstallShield cabinets (data1.hdr +
// data1.cab ..., read by InstallShield.cs), or a .7z / .rar (by the system's bsdtar where there is one: macOS, Windows 10+). A folder with
// System/ and Maps/ up to 3 levels down is found; without one, archives and installers up to 3 levels down are
// unpacked (into temporary folders, removed at the end), also inside each other up to 3 deep. Nothing from the source
// is ever executed and the source is never written.
// <dest>: the install root HPEngine runs with. Default: `game/` in this executable's directory, i.e. next to HPEngine
// (hpengine/packaging/InstallRoot.cs, step 3), so after setup `HPEngine` starts without arguments. With no --dest and a
// game already next to this executable (the package unpacked into the game folder) nothing is needed: refused.
//
// SAFETY: a <dest> that holds game data (System, Maps, Textures, Sounds, Music or Help, any case) not installed by
// HP1Setup (no .hp1-installed or .hp1-installing) is refused before anything is read: an original game install is
// never changed. <dest>/Save and <dest>/HPEngineData (settings, logs) are never deleted or overwritten.
//
// Check: the edition is Core's UEEdition (linked from HP1.Core: the same SHA-1 keys, System/Engine.dll + Render.dll +
// HPBase.u, so HP1Setup and Core never disagree), and so is its support tier (UEEdition.Support). A supported edition
// (US 1.53, UK 1.1, RU EA) must then match its manifest fully — every file of us153.sha1 / uk11.sha1 / ru_ea.sha1 present with that size and SHA-1 (the top-level
// packages, maps, textures, sounds, music and DLLs the port loads; the CD and an installed copy share them). The game
// exe is neither checked nor copied in any edition (the port never runs it); it only names the No-CD variant. A release
// with modified game scripts (a listed one, or a listed DLL build with another HPBase.u), or a supported edition whose
// files differ from its manifest, is installed with WARNING modified (author decision 2026-11-10); an unknown one
// (Unverified, author decision 2026-11-09) is installed without a manifest, with a WARNING naming the hashes to report.
// The two ini files Core opens unconditionally must exist.
// Copy: System, Maps, Textures, Sounds, Music, Help as found, without *.exe; checked files and the ini files get their
// canonical name case (Linux: Core opens System/DefUser.ini by exact name; the rest it finds in any case through
// UEInstallPath). .hp1-installing is written first. Each directory is staged as <Dir>.new; then the old one is moved
// to <Dir>.old and <Dir>.new takes its place; .hp1-installed is (re)written after all swaps, then .hp1-installing and
// the <Dir>.old backups are removed. An interrupted run is resumed by the next one (a lone <Dir>.old is moved back).
// Save/ is merged: files already there are kept. Every installed file is writable, as after an InstallShield install (issue #19:
// a CD, image or archive gave read-only files; InstallRoot.MakeWritable), and so is what an old install's backup or a temporary
// folder holds before it is deleted.
//
// --game hp2: Harry Potter and the Chamber of Secrets (2002) instead (the launcher's HP2 tab): recognised by its
// System/Engine.dll + System/hgame.u (UEEdition.Identify: Game HP2, data set by hgame.u); manifests hp2_en.sha1 /
// hp2_ru_ea.sha1 (the RU EA release is EN's tier, author 2026-11-17), the modified re-release with WARNING modified, and
// an unknown Engine.dll beside hgame.u (no HPBase.u) installed like an unknown HP1 release: Unverified, WARNING + REPORT
// (author 2026-11-30). Localized files follow the source's Language in both games (Localize). Each game refuses the other's
// copy (other_game). The retail CDs (EN, its US re-release, EN-FR-DE-NL, EN-JA, EN-FI-DA, EN-KO, EN-SV-NO; DECISIONS "HP2
// disc editions") have no unpacked game: the InstallShield cabinet (setup/data1.hdr + data2.cab) is unpacked in the install
// layout (InstallShield.cs: the groups that go into the game folder, language-neutral and of the chosen language) and
// setup/hgame.u is put into System, as the CD's setup script copies it there (the file is not in the cabinet). The disc's
// languages are its setup/Setup.ini [Languages] keys (SetupLanguage); several are chosen as on EA's HP3 discs below
// (--language, LANGUAGE lines, ERROR choose_language); each language's manifest lines are in a [<Language>] section.
//
// --game hp3: Harry Potter and the Prisoner of Azkaban (2004) instead (the launcher's HP3 tab): recognised by its
// System/Engine.dll + System/kwGame.u (UEEdition.Identify: Game HP3, data set by kwGame.u); manifests hp3_en.sha1 /
// hp3_ru_ea.sha1 (DECISIONS "HP3 setup in the launcher"); a known Engine.dll with an unknown kwGame.u is installed as an
// unknown release (Unverified, WARNING + REPORT). A copy with System/hppoa.exe (HP3's game exe, InstallRoot.Hp3Exe) whose
// Engine.dll is not HP3's is refused (unknown_release): Core would not run it as HP3. Copied: HP1's folders and HP3's
// StaticMeshes, Animations, Movies. The other games refuse an HP3 copy, HP3 refuses theirs (other_game). The RU EA CD keeps
// the game in 0compressed.zip and a few files beside it, listed in common_filelist.txt (<n>,<n>,<path>; EA's installer
// copies them into the game folder): a .zip with that list beside it gets those files, in the list's paths, after unpacking.
// EA's multi-language discs (EN-DA-NO, PL-CS, EN-NL-SV, FR-DE-IT, ES-PT; DECISIONS "HP3 disc editions"): beside the common compressed.zip, one
// <code>_compressed.zip per language, which EA's installer (AutoRun.exe 0x410f50) unpacks over the common one after its
// language screen. The disc's languages are the AutoRun/autorun.cfg keys set to 1 (EaLanguages: the installer's own table);
// one language (US, ZH-CN, ZH-TW) needs no choice (its zip, if the disc has one, is unpacked); several need --language
// <code>: without it setup prints LANGUAGE <code> <name> per language and ERROR choose_language (the launchers ask the
// player and run again with --language). The language's zip sets Language= in its System/Default.ini; a manifest of such a
// disc has a [<Language>] section per language (LoadManifest).
// Every language of a multi-language disc (HP2 InstallShield, HP3 EA; author 2026-12-17, DECISIONS "Launcher redesign:
// Settings page, launcher language, Language row on HP2/HP3"): the install itself is the --language one, unchanged; then,
// for each other language the disc offers, setup produces that language's own install the same way (a separate run of
// find/check/copy with --language <it>, checked against its manifest section: a WARNING modified there refuses the whole
// install, language_part_modified) and keeps in <dest>/Languages/<code>/<path> every game file of it whose bytes differ
// from the install's or that the install lacks (always its System/Default.ini); <code> = its Default.ini Language, lower
// case. Save/ and the setup markers are not compared. The launchers' Language row switches to it (GameLanguage). A
// reinstall replaces Languages/; a disc with one language (and every HP1 disc) leaves none.
// Output, one per line (read by launcher/Launcher.swift): STEP <find|unpack|check|copy>, PROGRESS <0..100>,
// EDITION <UEEdition id> <edition: support tier>, WARNING <key> <text for the player>, REPORT <https new-issue link> (an unrecognised release), LANGUAGE <code> <name> (a language of the disc, before ERROR choose_language), ERROR <key> <text for the player>, DONE <dest>. Exit code: 0 done, 2 the source was rejected, 1 other failure.
using System.Diagnostics;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using HP1.UEScript;
using HPEngine.Packaging;

static class Program
{
    sealed class Reject(string key, string text) : Exception(text) { public readonly string Key = key; }

    sealed record Entry(string Sha1, long Size, string Path);   // Path: canonical case, '/'-separated

    static string[] DataDirs => _hp3 ? DataDirsHp3 : DataDirsUe1;
    static readonly string[] DataDirsUe1 = { "System", "Maps", "Textures", "Sounds", "Music", "Help" };
    // HP3: also the folders of its UE2 package paths (UEInstallPath.PackagePathsHp3) and its movies (UEHp3Movie).
    static readonly string[] DataDirsHp3 = { "System", "Maps", "Textures", "Sounds", "Music", "Help", "StaticMeshes", "Animations", "Movies" };
    const string Marker = ".hp1-installed", Installing = ".hp1-installing";
    // Files Core opens by exact name (HP1.Core/Runtime/World/UELevelRuntime.Bootstrap.cs InstallInis,
    // UEGameEngineNatives.cs: System/DefUser.ini) or that the Check names; copied with this case.
    static readonly string[] CanonIni = { "System/DefUser.ini", "System/Default.ini", "System/0/Default.ini" };

    // Manifest, name and language of every data set UEEdition rates Exact or Supported (the tier is UEEdition's). The
    // language is the manifest's own [Engine.Engine] Language: its <Name>.<lang>_<ext> and <Name>.<lang> files are the
    // ones Localize renames for a copy of another language (HP1: only UK 1.1 has such files; HP2 EN: AllDialog.USA_uax
    // and the four System/*.usa; HP2 RU EA: MenuArt.Rus_utx and the six System/*.rus).
    static readonly Dictionary<UEEdition.DataSet, (string manifest, string name, string lang)> Editions = new()
    {
        [UEEdition.DataSet.US153] = ("us153.sha1", "US 1.53", "eng"),
        [UEEdition.DataSet.UK11] = ("uk11.sha1", "UK 1.1", "eng"),
        [UEEdition.DataSet.RU_EA] = ("ru_ea.sha1", "RU EA", "eng"),
        [UEEdition.DataSet.ASIA_EA] = ("asia.sha1", "EA Asian", "eng"),
        [UEEdition.DataSet.HP2_EN] = ("hp2_en.sha1", "EN", "usa"),
        [UEEdition.DataSet.HP2_RU_EA] = ("hp2_ru_ea.sha1", "RU EA", "rus"),
        // The InstallShield retail discs (DECISIONS "HP2 disc editions"): each language's files in the manifest's [<Language>]
        // section. EN and its US re-release keep "usa": an install of a language none of their sections has is checked against
        // [usa] renamed (Localize), as before the sections; the others' English is Language=int (no language-named files).
        [UEEdition.DataSet.HP2_EN_RE] = ("hp2_en_re.sha1", "EN re-release", "usa"),
        [UEEdition.DataSet.HP2_EN_FR_DE_NL] = ("hp2_en_fr_de_nl.sha1", "EN-FR-DE-NL", ""),
        [UEEdition.DataSet.HP2_EN_JA] = ("hp2_en_ja.sha1", "EN-JA", ""),
        [UEEdition.DataSet.HP2_EN_FI_DA] = ("hp2_en_fi_da.sha1", "EN-FI-DA", ""),
        [UEEdition.DataSet.HP2_EN_KO] = ("hp2_en_ko.sha1", "EN-KO", ""),
        [UEEdition.DataSet.HP2_EN_SV_NO] = ("hp2_en_sv_no.sha1", "EN-SV-NO", ""),
        [UEEdition.DataSet.HP2_EN_ES_IT_PT] = ("hp2_en_es_it_pt.sha1", "ES-IT-PT re-release", ""),
        [UEEdition.DataSet.HP2_EN_ZH_CN] = ("hp2_en_zh_cn.sha1", "EN-ZH-CN", ""),
        [UEEdition.DataSet.HP2_EN_ZH_TW] = ("hp2_en_zh_tw.sha1", "EN-ZH-TW", ""),
        [UEEdition.DataSet.HP2_EN_PL] = ("hp2_en_pl.sha1", "EN-PL", ""),
        // HP3 EN: Language=int (no language-named files: "" = nothing to localize); RU EA: Language=Rus, its *.Rus and .rus_uax.
        [UEEdition.DataSet.HP3_EN] = ("hp3_en.sha1", "EN", ""),
        [UEEdition.DataSet.HP3_RU_EA] = ("hp3_ru_ea.sha1", "RU EA", "rus"),
        // The EA retail discs (DECISIONS "HP3 disc editions"): each language's files in the manifest's [<Language>] section.
        [UEEdition.DataSet.HP3_EN_DA_NO] = ("hp3_en_da_no.sha1", "EN-DA-NO", ""),
        [UEEdition.DataSet.HP3_PL_CS] = ("hp3_pl_cs.sha1", "PL-CS", ""),
        [UEEdition.DataSet.HP3_ZH_CN] = ("hp3_zh_cn.sha1", "ZH-CN", ""),
        // ZH-TW: its Language (Tra) named, as RU EA's: FR-DE-IT shares its kwGame.u, and UEEdition tells them apart by Language.
        [UEEdition.DataSet.HP3_ZH_TW] = ("hp3_zh_tw.sha1", "ZH-TW", "tra"),
        [UEEdition.DataSet.HP3_EN_NL_SV] = ("hp3_en_nl_sv.sha1", "EN-NL-SV", ""),
        [UEEdition.DataSet.HP3_FR_DE_IT] = ("hp3_fr_de_it.sha1", "FR-DE-IT", ""),
        [UEEdition.DataSet.HP3_ES_PT] = ("hp3_es_pt.sha1", "ES-PT", ""),
        // JA: its Language (Jap) named, as ZH-TW's: its kwGame.u is the same.
        [UEEdition.DataSet.HP3_JA] = ("hp3_ja.sha1", "JA", "jap"),
    };

    // A second manifest of a data set (DECISIONS "HP1 EA edition"): the RU EA build's EA international discs (EN-FR-NL, JA, KO)
    // hold English assets and EA's HPMenu.u / UWindow.u (bytecode that differs from the RU files: HPConsole.SetupLanguage,
    // UWindowRootWindow.SetScale), chosen by the source's System/HPMenu.u; every other file still has to match that manifest.
    static readonly (UEEdition.DataSet Data, string File, string Sha1, string Manifest, string Name, string[] Skus)[] Variants =
    {
        (UEEdition.DataSet.RU_EA, "System/HPMenu.u", "6a9bf0ad8815b09c70d61ce5e8b9cd83c471a44d", "ea.sha1", "EA", UEEdition.EaSkuHarryPotterU),
    };

    static bool _hp2, _hp3;   // --game hp2: Chamber of Secrets; --game hp3: Prisoner of Azkaban
    static string _language;   // --language <code>: the language of an EA multi-language disc (EaLanguage)
    const string Hp1Name = "Harry Potter and the Philosopher's Stone", Hp2Name = "Harry Potter and the Chamber of Secrets", Hp3Name = "Harry Potter and the Prisoner of Azkaban";
    static string NothingFound => $"No {(_hp3 ? Hp3Name : _hp2 ? Hp2Name : "Harry Potter")} game files found here. Add the installed game folder, the game CD or its image "
        + "(.iso, .bin/.cue, .mdf), its installer (Setup.exe with its .bin files, or the setup folder with data1.cab), "
        + "or a copy of the CD (a folder or .zip with System and Maps inside).";

    static readonly List<string> Temps = new();
    static Process _child;   // a running unpacker, stopped on SIGTERM before its output folder is removed
    const int MaxNest = 3;   // archives or installers inside each other
    static Reject _hint;   // why a source gave nothing (archive, image), reported if no source is usable
    static Reject _otherCab;   // a .cab that is no InstallShield cabinet (e.g. a disc's EA registration Data1.cab): said last

    // --data resolve <launcher dir> <default root>
    //     -> "<default|custom|portable>\t<root>\t<problem or ->"                       (the mode at start, DataLocation.Resolve)
    // --data <check|move|fresh> <launcher dir> <default root> <default|custom|portable> [<chosen folder>] [--original <dir>]...
    //   check -> "PLAN <move|adopt|empty>\t<from>\t<to>\t<bytes>\t<free bytes>\t<date>\t<date>"   (nothing is changed; the dates —
    //            DataLocation.DateText — only when the folder to adopt holds older data than the one in use: of the data in
    //            use, of the data to adopt; else "-")
    //   move  -> STEP <copy|verify|switch|clean>, PROGRESS <0..100>, then "DONE <to>" and "LEFT <old entry>" per entry not removed
    //   fresh -> the same without copying: the current data stays where it is
    //   a failure: "ERROR <code>\t<path>\t<detail>" (DataLocationException), exit 1. The line "cancel" on stdin stops a move.
    // --data pending <launcher dir> <default root>
    //     -> "PENDING <folder>\t<bytes>\t<files>": the unfinished copy a killed move left in a chosen folder (DataLocation.Interrupted); else "NONE"
    // --data discard <launcher dir> <default root>
    //     -> "DONE <folder>": that copy removed by its journal (DataLocation.Discard); "NONE": there is none; "ERROR copy\t<folder>\t<detail>"
    static int Data(string[] a)
    {
        string launcherDir = a[2], defaultRoot = a[3];
        var current = HPEngine.Packaging.DataLocation.Resolve(launcherDir, defaultRoot);
        if (a[1] == "resolve" && a.Length == 4)
        {
            Console.WriteLine($"{current.Mode.ToString().ToLowerInvariant()}\t{current.Root}\t{current.Problem ?? "-"}");
            return 0;
        }
        if (a[1] == "recover" && a.Length == 4)   // at the Launcher's start: interrupted moves settled (DataLocation.Recover), then the mode
        {
            foreach (string l in HPEngine.Packaging.DataLocation.Recover(launcherDir, defaultRoot)) Console.WriteLine("LOG " + l);
            current = HPEngine.Packaging.DataLocation.Resolve(launcherDir, defaultRoot);
            Console.WriteLine($"{current.Mode.ToString().ToLowerInvariant()}\t{current.Root}\t{current.Problem ?? "-"}");
            return 0;
        }
        if (a[1] is "pending" or "discard" && a.Length == 4)
        {
            var log = new List<string>();
            var pending = HPEngine.Packaging.DataLocation.Interrupted(launcherDir, defaultRoot, log);
            try
            {
                if (pending != null && a[1] == "discard") HPEngine.Packaging.DataLocation.Discard(launcherDir, defaultRoot, log);
                foreach (string l in log) Console.WriteLine("LOG " + l);
                Console.WriteLine(pending == null ? "NONE" : a[1] == "discard" ? "DONE " + pending.To : $"PENDING {pending.To}\t{pending.Bytes}\t{pending.Files}");
                return 0;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Console.WriteLine($"ERROR copy\t{pending.To}\t{e.Message}"); return 1; }
        }
        if (a[1] is not ("check" or "move" or "fresh") || a.Length < 5 || !Enum.TryParse<HPEngine.Packaging.DataMode>(a[4], true, out var mode))
        { Console.WriteLine("ERROR usage\t\t--data resolve|recover|pending|discard|check|move|fresh <launcher dir> <default root> [default|custom|portable] [<folder>] [--original <dir>]..."); return 1; }
        string target = null; var originals = new List<string>();
        for (int i = 5; i < a.Length; i++)
            if (a[i] == "--original" && i + 1 < a.Length) originals.Add(a[++i]); else target ??= a[i];
        if (mode == HPEngine.Packaging.DataMode.Custom && target == null) { Console.WriteLine("ERROR usage\t\tno folder"); return 1; }
        try
        {
            var plan = HPEngine.Packaging.DataLocation.Check(current, launcherDir, defaultRoot, mode, target, originals);
            if (a[1] == "check")
            {
                string D(long t) => plan.Older ? HPEngine.Packaging.DataLocation.DateText(t) : "-";
                Console.WriteLine($"PLAN {plan.Kind}\t{plan.From}\t{plan.To}\t{plan.Bytes}\t{plan.Free}\t{D(plan.FromTime)}\t{D(plan.ToTime)}");
                return 0;
            }
            using var cancel = new CancellationTokenSource();
            new Thread(() => { try { string l; while ((l = Console.In.ReadLine()) != null) if (l.Trim() == "cancel") cancel.Cancel(); } catch (Exception e) when (e is IOException or ObjectDisposedException) { } }) { IsBackground = true }.Start();
            string shownStep = null; long shown = -1;
            var left = HPEngine.Packaging.DataLocation.Relocate(plan, launcherDir, defaultRoot, a[1] == "move", (step, done, total) =>
            {
                if (step != shownStep) { shownStep = step; shown = -1; Console.WriteLine("STEP " + step); }
                long p = total > 0 ? done * 100 / total : 100;
                if (p != shown) { shown = p; Console.WriteLine("PROGRESS " + p); }
            }, cancel.Token);
            Console.WriteLine("DONE " + plan.To);
            foreach (string l in left) Console.WriteLine("LEFT " + l);
            return 0;
        }
        catch (HPEngine.Packaging.DataLocationException e) { Console.WriteLine($"ERROR {e.Code}\t{e.Path}\t{(e.Message == e.Code ? "" : e.Message)}"); return 1; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Console.WriteLine($"ERROR copy\t\t{e.Message}"); return 1; }
    }

    // An exception nothing below caught: not a signal (the launchers' "code 6") but exit 1 and three stdout lines no
    // launcher recognises, which they show after "The setup stopped unexpectedly" (the last three: MainWindow, Launcher.swift).
    static int Main(string[] args)
    {
        try { return Command(args); }
        catch (Exception e)
        {
            Console.WriteLine($"{e.GetType().Name}: {e.Message.ReplaceLineEndings(" ")}");
            foreach (string frame in (e.StackTrace ?? "").Split('\n').Take(2)) Console.WriteLine(frame.Trim());
            return 1;
        }
    }

    static int Command(string[] args)
    {
        if (args.Length == 3 && args[0] == "--unpack-cab")   // launcher/test_setup.sh: InstallShield.cs against unshield
        {
            Console.WriteLine($"{InstallShield.Extract(args[1], args[2])} files");
            return 0;
        }
        if (args.Length == 3 && args[0] == "--unpack-image")   // launcher/test_setup.sh: DiscImage.cs against hdiutil
        {
            Console.WriteLine($"{DiscImage.Extract(args[1], args[2])} files");
            return 0;
        }
        if (args.Length == 1 && args[0] == "--check-manifests") return CheckManifests();   // launcher/test_setup.sh
        if (args.Length == 3 && args[0] == "--add-mod")   // launcher/Launcher.swift Mods page: hpengine/packaging/ModInstall.cs
        {
            try { Console.WriteLine("MOD " + HPEngine.Packaging.ModInstall.Add(args[1], args[2])); return 0; }
            catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException) { Console.WriteLine("ERROR add_mod " + e.Message); return 2; }
        }
        if (args.Length >= 4 && args[0] == "--data") return Data(args);   // launcher/Launcher.swift: the data folder (hpengine/packaging/DataLocation.cs)
        if (args.Length >= 2 && args[0] == "--game")
        {
            if (args[1] is not ("hp1" or "hp2" or "hp3")) { Console.WriteLine($"ERROR usage --game is hp1, hp2 or hp3, not {args[1]}"); return 1; }
            _hp2 = args[1] == "hp2"; _hp3 = args[1] == "hp3";
            args = args[2..];
        }
        if (args.Length == 1 && args[0] is "--help" or "-h" or "/?")
        {
            Console.WriteLine("HP1Setup installs the game data for HPEngine from your own copy of Harry Potter and the Philosopher's Stone (PC, 2001)"
                + " or, with --game hp2, of Harry Potter and the Chamber of Secrets (PC, 2002), with --game hp3, of Harry Potter and the Prisoner of Azkaban (PC, 2004).");
            Console.WriteLine("Usage: HP1Setup [--game hp2|hp3] [--dest <dir>] [--language <code>] <source> [<source> ...]");
            Console.WriteLine("  <source>  the installed game folder, the game CD, a copy of the CD, the game's installer, or a .zip of those");
            Console.WriteLine("  --dest    where to install (default: game/ next to HP1Setup, where HPEngine finds it)");
            Console.WriteLine("  --language  the language to install from a disc with several (setup lists them when it is not given)");
            Console.WriteLine("Without arguments, in a terminal, it asks for the source. Your game files are only read, never changed.");
            return 0;
        }
        string dest = null;
        var sources = new List<string>();
        for (int i = 0; i < args.Length; i++)
            if (args[i] == "--dest" && i + 1 < args.Length) dest = args[++i];
            else if (args[i] == "--language" && i + 1 < args.Length) _language = args[++i];
            else sources.Add(args[i]);
        if (dest is null && IsRoot(AppContext.BaseDirectory))
        {
            Console.WriteLine("ERROR already_installed HPEngine is in a game folder already (System and Maps are next to it): "
                + "HP1Setup is not needed here. Start HPEngine.");
            return 2;
        }
        dest ??= Path.Combine(AppContext.BaseDirectory, "game");   // InstallRoot.SetupDir
        bool interactive = sources.Count == 0 && !Console.IsInputRedirected;
        if (interactive)
        {
            Console.WriteLine("HP1Setup installs the game data for HPEngine from your own copy of " + (_hp3
                ? "Harry Potter and the Prisoner of Azkaban (PC, 2004: the English or the Russian EA release)."
                : _hp2 ? "Harry Potter and the Chamber of Secrets (PC, 2002: the English CD or the Russian EA release)."
                : "Harry Potter and the Philosopher's Stone (PC, 2001: US 1.53, UK 1.1 or the Russian EA release).") + "\nDrag the installed game folder or the game CD "
                + "(or a copy of it, or a .zip of it) into this window and press Enter:");
            Console.Write("> ");
            string line = Console.ReadLine();
            if (!string.IsNullOrWhiteSpace(line)) sources.Add(line);
        }
        // The launcher stops a running setup with SIGTERM: stop the unpacker and remove temporary copies first.
        using var term = PosixSignalRegistration.Create(PosixSignal.SIGTERM, _ => Cleanup());
        int code;
        try { code = Run(Path.GetFullPath(dest), sources); }
        catch (Reject r) { Console.WriteLine($"ERROR {r.Key} {r.Message}"); code = 2; }
        catch (Exception e) { Console.WriteLine($"ERROR failed {e.Message}"); code = 1; }
        finally { Cleanup(); }
        if (interactive)
        {
            Console.WriteLine(code == 0 ? "Done. Start HPEngine." : "Nothing was installed.");
            Console.WriteLine("Press Enter to close.");
            Console.ReadLine();
        }
        return code;
    }

    static int Run(string dest, List<string> sources)
    {
        RefuseForeign(dest);
        Console.WriteLine("STEP find");
        string root = null;
        List<Entry> manifest = null;
        Reject first = null;
        foreach (string s in sources)
        {
            foreach (string cand in Roots(Path.GetFullPath(Unquote(s))))
            {
                Console.WriteLine("STEP check");
                try { manifest = Check(cand); root = cand; break; }
                catch (Reject r) { first ??= r; }
            }
            if (root is not null) break;
        }
        if (root is null) throw first ?? _hint ?? _otherCab ?? new Reject("nothing_found", NothingFound);

        Console.WriteLine("STEP copy");
        bool same = string.Equals(Path.TrimEndingDirectorySeparator(root), Path.TrimEndingDirectorySeparator(dest),
            StringComparison.OrdinalIgnoreCase);
        if (!same) Copy(root, dest, manifest);   // the source is this install itself (ours: RefuseForeign): checked
        if (!same) OtherLanguages(dest, sources);
        Console.WriteLine("DONE " + dest);
        return 0;
    }

    // The lines before a manifest's first "[<Language>]" line are every install's; a section's lines only an install whose
    // Default.ini Language is that one (any case; an EA multi-language disc, hp3_en_da_no.sha1). language null: no section.
    // sections (if given) receives the manifest's section names.
    static List<Entry> LoadManifest(string name, string language = null, List<string> sections = null)
    {
        using var s = typeof(Program).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException(name + " is not embedded");
        var list = new List<Entry>();
        string section = null;
        foreach (string raw in new StreamReader(s).ReadToEnd().Split('\n'))
        {
            string line = raw.TrimEnd('\r');
            if (line.Length == 0 || line[0] == '#') continue;
            if (line[0] == '[' && line[^1] == ']') { section = line[1..^1]; sections?.Add(section); continue; }
            if (section is not null && !section.Equals(language, StringComparison.OrdinalIgnoreCase)) continue;
            string[] p = line.Split(' ', 3);
            list.Add(new Entry(p[0], long.Parse(p[1]), p[2]));
        }
        return list;
    }

    // Every manifest's key files classify, in UEEdition, to the edition the manifest is for (HP3: in each language of the
    // manifest, its [<Language>] sections or else its own language, as an install's Default.ini Language picks the row
    // among those sharing a kwGame.u), and every data set UEEdition rates Exact or Supported has a manifest.
    static int CheckManifests()
    {
        int bad = 0;
        foreach (var d in Enum.GetValues<UEEdition.DataSet>())
            if (UEEdition.TierOf(d) is UEEdition.Support.Exact or UEEdition.Support.Supported && !Editions.ContainsKey(d))
            { Console.WriteLine($"{d}: {UEEdition.TierOf(d)} without a manifest"); bad++; }
        foreach (var (data, ed) in Editions)
        {
            var sections = new List<string>();
            var m = LoadManifest(ed.manifest, null, sections).ToDictionary(e => e.Path, e => e.Sha1, StringComparer.OrdinalIgnoreCase);
            var hp3 = (sections.Count > 0 ? sections : new List<string> { ed.lang })
                .Select(l => UEEdition.HP3DataOf(m.GetValueOrDefault("System/Engine.dll"), m.GetValueOrDefault("System/kwGame.u"), l)).Distinct().ToList();
            var got = m.ContainsKey("System/kwGame.u")
                ? (hp3.Count == 1 ? hp3[0] : UEEdition.DataSet.Unknown)
                : m.ContainsKey("System/hgame.u")
                ? UEEdition.HP2DataOf(m.GetValueOrDefault("System/Engine.dll"), m.GetValueOrDefault("System/hgame.u"))
                : UEEdition.DataOf(m.GetValueOrDefault("System/Engine.dll"), m.GetValueOrDefault("System/Render.dll"),
                    m.GetValueOrDefault("System/HPBase.u"));
            Console.WriteLine($"{ed.manifest}: {got}{(got == data ? "" : $", want {data}")}");
            if (got != data) bad++;
        }
        foreach (var v in Variants)
        {
            var m = LoadManifest(v.Manifest).ToDictionary(e => e.Path, e => e.Sha1, StringComparer.OrdinalIgnoreCase);
            var got = UEEdition.DataOf(m.GetValueOrDefault("System/Engine.dll"), m.GetValueOrDefault("System/Render.dll"), m.GetValueOrDefault("System/HPBase.u"));
            bool key = m.GetValueOrDefault(v.File) == v.Sha1;
            Console.WriteLine($"{v.Manifest}: {got}{(got == v.Data ? "" : $", want {v.Data}")}{(key ? "" : $", {v.File} not {v.Sha1}")}");
            if (got != v.Data || !key) bad++;
        }
        return bad == 0 ? 0 : 1;
    }

    // ---- the disc's other languages ----

    const string LanguagesDir = "Languages";
    static List<(string Code, string Name)> _discLanguages;   // ChooseLanguage: the disc's languages when it has several
    static string _chosen;   // ChooseLanguage: the code of the language installed

    // See the header: each other language's install, then its differences from <dest> into <dest>/Languages/<code>/.
    static void OtherLanguages(string dest, List<string> sources)
    {
        string done = Path.Combine(dest, LanguagesDir), staged = done + ".new";
        if (Directory.Exists(staged)) { InstallRoot.ClearReadOnly(staged); Directory.Delete(staged, true); }
        var langs = _discLanguages;
        string top = _chosen;
        if (langs is not { Count: > 1 } || !(_hp2 || _hp3))   // HP1: its discs install as before
        {
            if (Directory.Exists(done)) { InstallRoot.ClearReadOnly(done); Directory.Delete(done, true); }
            return;
        }
        var codes = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { SourceLanguage(dest) };
        var topFiles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string dir in DataDirs)
            if (DirCI(dest, dir) is string d)
                foreach (string f in Directory.EnumerateFiles(d, "*", SearchOption.AllDirectories))
                    topFiles[dir + "/" + Path.GetRelativePath(d, f).Replace('\\', '/')] = f;
        var data = _data; string edition = _edition, language = _language;
        var stdout = Console.Out;
        int n = 0;
        try
        {
            foreach (var l in langs.Where(l => !l.Code.Equals(top, StringComparison.OrdinalIgnoreCase)))
            {
                Console.WriteLine($"PROGRESS {n++ * 100 / (langs.Count - 1)}");
                _language = l.Code; _hint = null; _otherCab = null; _inFolder.Clear();
                var log = new StringWriter();
                Console.SetOut(log);   // its own STEP/EDITION/PROGRESS lines are not this install's
                string root = null; List<Entry> manifest = null; Reject first = null;
                foreach (string s in sources)
                {
                    foreach (string cand in Roots(Path.GetFullPath(Unquote(s))))
                        try { manifest = Check(cand); root = cand; break; }
                        catch (Reject r) { first ??= r; }
                    if (root is not null) break;
                }
                Console.SetOut(stdout);
                if (root is null) throw first ?? _hint ?? new Reject("missing_files", $"The {l.Name} part of the disc was not found.");
                if (log.ToString().Split('\n').FirstOrDefault(x => x.StartsWith("WARNING modified")) is string w)
                    throw new Reject("language_part_modified", $"The {l.Name} part of the disc differs from the release ({w[17..].Trim()}).");
                string other = Path.Combine(NewTemp(), "game");
                Console.SetOut(log);
                Copy(root, other, manifest);
                Console.SetOut(stdout);
                string code = SourceLanguage(other);
                if (code == "" || !codes.Add(code)) continue;
                foreach (string dir in DataDirs)
                    if (DirCI(other, dir) is string d)
                        foreach (string f in Directory.EnumerateFiles(d, "*", SearchOption.AllDirectories))
                        {
                            string rel = dir + "/" + Path.GetRelativePath(d, f).Replace('\\', '/');
                            bool ini = rel.Equals("System/Default.ini", StringComparison.OrdinalIgnoreCase);
                            if (!ini && topFiles.TryGetValue(rel, out string mine) && Same(f, mine)) continue;
                            string target = Path.Combine(staged, code, rel);
                            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                            File.Copy(f, target);
                        }
                CleanupTemps();
            }
        }
        finally { Console.SetOut(stdout); _data = data; _edition = edition; _language = language; }
        if (Directory.Exists(done)) { InstallRoot.ClearReadOnly(done); Directory.Delete(done, true); }
        if (Directory.Exists(staged)) Directory.Move(staged, done);
        Console.WriteLine("PROGRESS 100");
    }

    static string Chosen(string code) { _chosen ??= code; return code; }   // the first choice is the install's (OtherLanguages)

    static bool Same(string a, string b) => Size(a) == Size(b) && Sha1(a) == Sha1(b);

    // ---- finding the game in a source ----

    static IEnumerable<string> Roots(string p, int nest = 0)
    {
        if (Directory.Exists(p))
        {
            var found = new List<string>();
            FindRoots(p, 3, found);
            if (found.Count > 0) { foreach (string f in found) yield return f; yield break; }
            if (nest >= MaxNest) yield break;
            var scan = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 3, IgnoreInaccessible = true };
            // In name order (the same on every system): the first reason a candidate gave nothing is the one reported.
            foreach (var dir in Directory.EnumerateFiles(p, "*", scan).Order(StringComparer.Ordinal).GroupBy(Path.GetDirectoryName))
            {
                var files = dir.Where(f => !MacMetadata(f)).ToList();
                // A .bin/.mdf/.img next to a .cue, .mds or .iso is the same disc: read only when no such sheet gave a game (a
                // .cue the reader cannot use, e.g. one naming a missing file, falls back to the image beside it).
                bool sheetRead = false;
                // An EA disc's <code>_compressed.zip beside its compressed.zip is a language part, unpacked over it (EaLanguage).
                bool ea = FileCI(dir.Key, EaMainZip) is not null;
                foreach (string f in files)
                    if (Ext(f) is ".zip" && !(ea && IsEaLanguageZip(f)) || Ext(f) is ".iso" or ".cue" or ".mds" or ".7z" or ".rar" or ".exe" || IsCabHeader(f))
                        foreach (string r in Roots(f, nest + 1)) { sheetRead |= Ext(f) is ".cue" or ".mds" or ".iso"; yield return r; }
                if (!sheetRead)
                    foreach (string f in files)
                        if (Ext(f) is ".bin" or ".mdf" or ".img" && !IsInnoVolume(f))
                            foreach (string r in Roots(f, nest + 1)) yield return r;
            }
            yield break;
        }
        if (!File.Exists(p)) { _hint ??= new Reject("not_found", "Not found: " + p); yield break; }
        string o = null;
        switch (Ext(p))
        {
            case ".zip":
                // EA's disc: the language is chosen (or asked for) before the common zip is unpacked, and its zip unpacked over it.
                string code = Path.GetFileName(p).Equals(EaMainZip, StringComparison.OrdinalIgnoreCase) ? EaLanguage(Path.GetDirectoryName(p)) : null;
                o = Extract(p);
                if (o is not null) EaFileList(Path.GetDirectoryName(p), o);
                if (o is not null && code is not null && FileCI(Path.GetDirectoryName(p), code + EaZipSuffix) is string part) Overlay(part, o);
                break;
            case ".iso": case ".bin": case ".img": case ".mdf": case ".cue": case ".mds": case ".ccd": o = Image(p); break;
            case ".rar": case ".7z": o = Untar(p); break;
            default:   // a file inside the copy (Setup.exe, AutoRun.exe, System/HP.exe): its folder or one above
                string d = Path.GetDirectoryName(p);
                for (int k = 0; k < 3 && d is not null; k++, d = Path.GetDirectoryName(d))
                    if (IsRoot(d)) { o = d; break; }
                if (o is null && Ext(p) == ".exe") o = Inno(p);
                else if (o is null && IsCabHeader(p)) o = Cab(p);
                break;
        }
        if (o is not null) foreach (string r in Roots(o, nest)) yield return r;
    }

    // <prefix>1.hdr, or <prefix>1.cab without a .hdr next to it (InstallShield keeps the header in the first cabinet
    // then); <prefix> has no digits (InstallShield.cs names the volumes <prefix>N).
    static bool IsCabHeader(string f)
    {
        string n = Path.GetFileName(f).ToLowerInvariant();
        if (n.Length < 6 || n[^5] != '1' || n[..^5].Any(char.IsAsciiDigit)) return false;
        return n.EndsWith(".hdr") || (n.EndsWith(".cab") && FileCI(Path.GetDirectoryName(f), n[..^4] + ".hdr") is null);
    }

    // Setup-1.bin next to Setup.exe: a volume of an Inno Setup installer, not a disc image.
    static bool IsInnoVolume(string f)
    {
        string n = Path.GetFileNameWithoutExtension(f);
        int dash = n.LastIndexOf('-');
        return dash > 0 && n[(dash + 1)..].All(char.IsAsciiDigit) && FileCI(Path.GetDirectoryName(f), n[..dash] + ".exe") is not null;
    }

    static void FindRoots(string dir, int depth, List<string> found)
    {
        if (IsRoot(dir)) { found.Add(dir); return; }
        if (depth == 0) return;
        IEnumerable<string> subs;
        try { subs = Directory.EnumerateDirectories(dir).ToList(); } catch (UnauthorizedAccessException) { return; }
        foreach (string s in subs) FindRoots(s, depth - 1, found);
    }

    static bool IsRoot(string d) => DirCI(d, "System") is not null && DirCI(d, "Maps") is not null;

    static string Ext(string f) => Path.GetExtension(f).ToLowerInvariant();
    // macOS AppleDouble metadata ("._<name>", next to every file copied from a Mac to FAT/exFAT, SMB or a Mac-made tar):
    // never game data, never copied (author 2026-11-18: "._Core.u" in an HP2 install broke the boot).
    static bool MacMetadata(string f) => Path.GetFileName(f).StartsWith("._", StringComparison.Ordinal);

    static string Unquote(string s)
    {
        s = s.Trim();
        if (s.Length >= 2 && (s[0] == '"' || s[0] == '\'') && s[^1] == s[0]) s = s[1..^1];
        else if (!OperatingSystem.IsWindows()) s = s.Replace("\\ ", " ");   // a terminal's drag-and-drop escaping
        return s;
    }

    // Directory or file `name` in `parent`, exact name first, otherwise any case (a CD or a copy may differ).
    static string DirCI(string parent, string name) => EntryCI(parent, name, dir: true);
    static string FileCI(string parent, string name) => EntryCI(parent, name, dir: false);
    static string EntryCI(string parent, string name, bool dir)
    {
        if (parent is null || !Directory.Exists(parent)) return null;
        string exact = Path.Combine(parent, name);
        if (dir ? Directory.Exists(exact) : File.Exists(exact)) return exact;
        try
        {
            return (dir ? Directory.EnumerateDirectories(parent) : Directory.EnumerateFiles(parent))
                .FirstOrDefault(e => string.Equals(Path.GetFileName(e), name, StringComparison.OrdinalIgnoreCase));
        }
        catch (UnauthorizedAccessException) { return null; }
    }

    static string NewTemp()
    {
        string t = Path.Combine(Path.GetTempPath(), "hp1setup-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(t);
        Temps.Add(t);
        return t;
    }

    static string Extract(string zip)
    {
        Console.WriteLine("STEP unpack");
        string o = NewTemp();
        try { Unzip(zip, o); return o; }
        catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            _hint ??= new Reject("unpack_failed", $"Could not read {Path.GetFileName(zip)}: {e.Message}");
            return null;
        }
    }

    // Every entry of the archive into `o`. A '\' in an entry's name is a folder separator (the RU EA HP3 CD's 0compressed.zip
    // names "sounds\alldialog.rus_uax": ZipFile.ExtractToDirectory keeps that as one file name outside Windows). An entry
    // outside `o` (an absolute path, "..") or two entries for one file: refused, as ExtractToDirectory refuses them.
    static void Unzip(string zip, string o)
    {
        using var archive = ZipFile.OpenRead(zip);
        string inside = Path.TrimEndingDirectorySeparator(Path.GetFullPath(o)) + Path.DirectorySeparatorChar;
        foreach (var e in archive.Entries)
        {
            string name = e.FullName.Replace('\\', '/');
            string target = Path.GetFullPath(Path.Combine(o, name));
            if (!target.StartsWith(inside, StringComparison.Ordinal)) throw new IOException($"{e.FullName} is outside the archive's folder");
            if (name.EndsWith('/')) { Directory.CreateDirectory(target); continue; }
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            e.ExtractToFile(target, overwrite: false);
        }
    }

    // EA's disc installer (the RU EA HP3 CD): the files common_filelist.txt beside the archive names ("1,1,System\kwGame.u",
    // "1,1,Support\*.*") are copied into the game folder in those paths; the unpacked archive is that folder. Each path part is
    // found in any case (an ISO 9660 copy may be upper case) and merged into the unpacked folder of the same name in any case.
    static void EaFileList(string disc, string o)
    {
        if (FileCI(disc, "common_filelist.txt") is not string list) return;
        foreach (string line in File.ReadLines(list))
        {
            string[] f = line.Split(',', 3);
            if (f.Length < 3 || f[2].Trim().Length == 0) continue;
            string[] parts = f[2].Trim().Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Any(x => x is "." or "..")) continue;
            string src = disc, dst = o;
            for (int i = 0; i < parts.Length - 1 && src is not null; i++)
            {
                src = DirCI(src, parts[i]);
                dst = DirCI(dst, parts[i]) ?? Path.Combine(dst, parts[i]);
            }
            if (src is null) continue;
            string pattern = parts[^1];
            var files = pattern.IndexOfAny(new[] { '*', '?' }) >= 0
                ? Directory.EnumerateFiles(src, pattern).Where(x => !MacMetadata(x)).ToList()
                : FileCI(src, pattern) is string one ? new List<string> { one } : new List<string>();
            foreach (string file in files)
            {
                Directory.CreateDirectory(dst);
                string name = Path.GetFileName(file);
                File.Copy(file, FileCI(dst, name) ?? Path.Combine(dst, name), overwrite: true);
            }
        }
    }

    // EA's installer (AutoRun.exe, the same on the US, EN-DA-NO, PL-CS, ZH-CN, ZH-TW and RU HP3 discs): its language table
    // (names at .data 0x4531d0, 25 bytes each, from "Unknown"; codes at 0x453428, 10 bytes each; disassembly of the EN-DA-NO disc's
    // AutoRun.exe), indexed like the autorun.cfg language keys. After the language screen, 0x410f50 unpacks
    // <disc>\compressed.zip and then <disc>\<code>_compressed.zip ("%s" + "_" + "compressed.zip") into the game folder, both
    // with -o (overwrite).
    const string EaMainZip = "compressed.zip", EaZipSuffix = "_compressed.zip";
    static readonly (string Key, string Code)[] EaLanguages =
    {
        ("English US", "en-us"), ("French", "fr-fr"), ("German", "de"), ("Italian", "it"), ("Spanish", "es"), ("Swedish", "sv"),
        ("Finnish", "fi"), ("Dutch", "nl"), ("Danish", "da"), ("PortBrzl", "pt-br"), ("Czech", "cs"), ("Hebrew", "he"), ("Greek", "el"),
        ("Japanese", "ja"), ("Korean", "ko"), ("Russian", "ru"), ("Chinese (Simplified)", "zh-cn"), ("Chinese (Traditional)", "zh-tw"),
        ("English UK", "en-uk"), ("Polish", "pl"), ("Thai", "th"), ("Norwegian", "no"), ("Portuguese", "pt-pt"),
    };

    // The name shown for a language (LANGUAGE lines, the launchers' list): its key, PortBrzl spelled out as in SetupLanguages.
    static string EaName(string key) => key == "PortBrzl" ? "Portuguese (Brazil)" : key;

    static bool IsEaLanguageZip(string f) => Path.GetFileName(f) is string n && n.Length > EaZipSuffix.Length
        && n.EndsWith(EaZipSuffix, StringComparison.OrdinalIgnoreCase);

    // The disc's languages: the autorun.cfg keys set to 1, in the installer's order; a copy without AutoRun/autorun.cfg: the
    // <code>_compressed.zip files beside compressed.zip (the installer's own name for each language's part).
    static List<(string Code, string Name)> DiscLanguages(string disc)
    {
        if (FileCI(DirCI(disc, "AutoRun"), "autorun.cfg") is string cfg)
        {
            var on = File.ReadLines(cfg).Select(l => l.Split('=', 2)).Where(kv => kv.Length == 2 && kv[1].Trim() == "1")
                .Select(kv => kv[0].Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
            return EaLanguages.Where(l => on.Contains(l.Key)).Select(l => (l.Code, EaName(l.Key))).ToList();
        }
        return Directory.EnumerateFiles(disc).Where(IsEaLanguageZip).Select(f => Path.GetFileName(f)[..^EaZipSuffix.Length].ToLowerInvariant())
            .Order(StringComparer.Ordinal).Select(c => (c, EaLanguages.FirstOrDefault(l => l.Code == c).Key is string k ? EaName(k) : c)).ToList();
    }

    // The language to install from an EA disc (null: none to choose): --language, or the disc's only one. Several and no
    // --language: each as LANGUAGE <code> <name>, then ERROR choose_language. A language the disc offers without its zip:
    // nothing to unpack when it is the only one (the US disc: English US=1, no en-us_compressed.zip; its compressed.zip is
    // the whole English game, hp3_en.sha1), missing_files when it was chosen among several.
    static string EaLanguage(string disc)
    {
        var langs = DiscLanguages(disc);
        if (langs.Count == 0) return null;
        string code = ChooseLanguage(langs);
        if (langs.Count > 1 && FileCI(disc, code + EaZipSuffix) is null)
            throw new Reject("missing_files", $"{code}{EaZipSuffix} (the {langs.First(l => l.Code == code).Name} part of the disc) is missing. A full copy of the game CD is needed.");
        return code;
    }

    // The language to install from a disc's languages (EA's and InstallShield's discs alike): --language, or the disc's only
    // one. Several and no --language: each as LANGUAGE <code> <name>, then ERROR choose_language. A code the disc does not
    // offer: unknown_language.
    static string ChooseLanguage(List<(string Code, string Name)> langs)
    {
        if (langs.Count > 1) _discLanguages ??= langs;
        if (_language is not null)
            return Chosen(langs.FirstOrDefault(l => l.Code.Equals(_language, StringComparison.OrdinalIgnoreCase)).Code
                ?? throw new Reject("unknown_language", $"This disc has no language \"{_language}\". Its languages: "
                    + string.Join(", ", langs.Select(l => $"{l.Name} ({l.Code})")) + "."));
        if (langs.Count == 1) return Chosen(langs[0].Code);
        foreach (var l in langs) Console.WriteLine($"LANGUAGE {l.Code} {l.Name}");
        throw new Reject("choose_language", $"This disc installs the game in one of {langs.Count} languages: "
            + string.Join(", ", langs.Select(l => l.Name)) + ". Choose one.");
    }

    // A language part unpacked over the unpacked common archive, as the installer's -o: each entry replaces the file of that
    // path in any case (Windows keeps the existing name; the common zip names "system\Default.ini", the Danish one
    // "System\Default.ini"), or is added.
    static void Overlay(string zip, string o)
    {
        Console.WriteLine("STEP unpack");
        try
        {
            using var archive = ZipFile.OpenRead(zip);
            foreach (var e in archive.Entries)
            {
                string[] parts = e.FullName.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 0 || parts.Any(x => x is "." or "..")) throw new IOException($"{e.FullName} is outside the archive's folder");
                if (e.FullName.EndsWith('/') || e.FullName.EndsWith('\\')) continue;
                string dir = o;
                foreach (string d in parts[..^1]) dir = DirCI(dir, d) ?? Directory.CreateDirectory(Path.Combine(dir, d)).FullName;
                e.ExtractToFile(FileCI(dir, parts[^1]) ?? Path.Combine(dir, parts[^1]), overwrite: true);
            }
        }
        catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            throw new Reject("unpack_failed", $"Could not read {Path.GetFileName(zip)}: {e.Message}");
        }
    }

    // Inno Setup: innoextract (bundled in tools/ by launcher/third_party.sh; else on PATH) reads Setup.exe and its
    // Setup-N.bin; it never runs them. Its own temporary files are left out; two different files for one path are an error.
    static string Inno(string exe)
    {
        string tool = Tool("innoextract");
        if (tool is null)
        {
            _hint ??= new Reject("unpack_tool_missing", $"{Path.GetFileName(exe)} may be a game installer, but the unpacker "
                + "(innoextract) is missing next to HP1Setup. Reinstall HPEngine, or install the game and add its folder.");
            return null;
        }
        Console.WriteLine("STEP unpack");
        string o = NewTemp();
        var (code, err) = Exec(tool, "--extract", "--silent", "--exclude-temp", "--collisions=error", "--progress=0",
            "--output-dir", o, exe);
        if (code == 0) return Unpacked(o, exe);
        if (!err.Contains("Not a supported Inno Setup installer"))   // any other program: not an installer, no hint
            _hint ??= new Reject("unpack_failed", $"Could not unpack the installer {Path.GetFileName(exe)}: "
                + string.Join(" ", err.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Take(2)));
        return null;
    }

    static string Cab(string header)
    {
        Console.WriteLine("STEP unpack");
        string o = NewTemp();
        try
        {
            string setupDir = Path.GetDirectoryName(Path.GetFullPath(header));
            InstallShield.Extract(header, o, SetupLanguage(setupDir));
            // The HP2 CD's setup script copies setup/hgame.u into System (it is not in the cabinet).
            if (DirCI(o, "System") is string sys && FileCI(setupDir, "hgame.u") is string hgame && FileCI(sys, "hgame.u") is null)
            {
                File.Copy(hgame, Path.Combine(sys, "hgame.u"));
                InstallRoot.MakeWritable(Path.Combine(sys, "hgame.u"));   // the CD's file is read-only (issue #19)
            }
            return Unpacked(o, header);
        }
        catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException
                                  or IndexOutOfRangeException or ArgumentException or OverflowException)
        {
            if (e is InstallShield.NotCabinet) _otherCab ??= new Reject("unpack_failed", $"{Path.GetFileName(header)} is in an installer format HPEngine cannot unpack yet. "
                    + "Install the game with the CD's Setup.exe (on Linux or Steam Deck through Proton or Wine) and add the installed "
                    + "game folder here, and please report this disc so it can be supported: " + UEEdition.Issues);
            else _hint ??= new Reject("unpack_failed", $"Could not read the InstallShield cabinet {Path.GetFileName(header)}: {e.Message}");
            return null;
        }
    }

    // The language the InstallShield setup installs, in the group descriptors' form ("0009"). The setup's languages are its
    // setup/Setup.ini [Languages] key<N>= (0x0009 -> "0009"); EA's AutoRun.exe on the HP2 discs runs
    // .\setup\setup.exe -l0x<LCID> for the language chosen on its screen (HP2 AutoRun.exe e5008382..., 0x40ce62-0x40d613: each
    // ID_<LANGUAGE> button sets the -l argument at 0x439eec, run by ShellExecute at 0x40a40e), and the setup installs the file
    // groups of that language with the language-neutral ones (InstallShield.Extract). One language: that one; several: chosen
    // as on EA's discs (ChooseLanguage; the codes and names below). No key<N>, or not HP2 (the HP1 US CD lists English and
    // Spanish but has no AutoRun language screen): Default=, as before; neither: null, the cabinet is
    // unpacked as unshield does (every group in its own folder). The game reads none of the setup's registry values
    // (HKLM\Software\EA Games\Harry Potter and the Chamber of Secrets Language / LanguageName): HP2's only registry reads are
    // WinDrv's HKCU ...\CurrentVersion keys and Game.exe's mplayer key; Language= comes from the language group's System/default.ini.
    static string SetupLanguage(string setupDir)
    {
        if (FileCI(setupDir, "Setup.ini") is not string ini) return null;
        bool inside = false;
        string def = null;
        var keys = new List<string>();
        static string Lcid(string v)
        {
            v = v.Trim();
            if (v.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) v = v[2..];
            return v.Length == 4 && v.All(char.IsAsciiHexDigit) ? v.ToLowerInvariant() : null;
        }
        foreach (string raw in File.ReadLines(ini))
        {
            string l = raw.Trim();
            int eq = l.IndexOf('=');
            if (l.StartsWith('[')) inside = l.Equals("[Languages]", StringComparison.OrdinalIgnoreCase);
            else if (inside && eq > 0 && l[..eq].Trim().Equals("Default", StringComparison.OrdinalIgnoreCase)) def = Lcid(l[(eq + 1)..]);
            else if (inside && eq > 3 && l[..eq].Trim() is string k && k.StartsWith("key", StringComparison.OrdinalIgnoreCase) && k[3..].All(char.IsAsciiDigit)
                     && Lcid(l[(eq + 1)..]) is string lcid && !keys.Contains(lcid)) keys.Add(lcid);
        }
        if (keys.Count == 0 || !_hp2) return def;
        // The languages AutoRun.exe offers are the autorun.cfg keys set to 1 (NumLanguages), not every Setup.ini key: the ES-IT-PT
        // re-release keeps key 0x0009 (English) beside 0x000a/0x0010/0x0816 though autorun.cfg flags only Italian, Spanish and
        // PortStd, and the disc has no English group (no AllDialog.uax): English is not a language of that disc.
        if (FileCI(DirCI(Path.GetDirectoryName(setupDir), "AutoRun"), "autorun.cfg") is string cfg)
        {
            var on = File.ReadLines(cfg).Select(l => l.Split('=', 2)).Where(kv => kv.Length == 2 && kv[1].Trim() == "1")
                .Select(kv => kv[0].Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var offered = keys.Where(k => SetupLanguages.FirstOrDefault(s => s.Lcid == k) is { Cfg: not null } s && on.Contains(s.Cfg)).ToList();
            if (offered.Count > 0) keys = offered;
        }
        var langs = keys.Select(k => SetupLanguages.FirstOrDefault(s => s.Lcid == k) is { Code: not null } s
            ? (Code: s.Code, Name: s.Name) : (Code: "0x" + k, Name: "Language 0x" + k)).ToList();
        string code = ChooseLanguage(langs);
        return keys[langs.FindIndex(l => l.Code == code)];
    }

    // The LCIDs of EA's HP2 AutoRun.exe (its ID_<LANGUAGE> -> -l0x<LCID> table, above) with the language's name (its autorun.cfg
    // key; PortBrzl / PortStd spelled out) and a code in the form of EaLanguages' (the launchers' language list defaults by it).
    static readonly (string Lcid, string Code, string Name, string Cfg)[] SetupLanguages =
    {
        ("0009", "en", "English", "English"), ("040c", "fr", "French", "French"), ("0007", "de", "German", "German"),
        ("0010", "it", "Italian", "Italian"), ("000a", "es", "Spanish", "Spanish"), ("001d", "sv", "Swedish", "Swedish"),
        ("000b", "fi", "Finnish", "Finnish"), ("0013", "nl", "Dutch", "Dutch"), ("0006", "da", "Danish", "Danish"),
        ("0416", "pt-br", "Portuguese (Brazil)", "PortBrzl"), ("0005", "cs", "Czech", "Czech"), ("0008", "el", "Greek", "Greek"),
        ("0019", "ru", "Russian", "Russian"), ("0012", "ko", "Korean", "Korean"), ("0011", "ja", "Japanese", "Japanese"),
        ("0804", "zh-cn", "Chinese (Simplified)", "Chinese (Simplified)"), ("0404", "zh-tw", "Chinese (Traditional)", "Chinese (Traditional)"),
        ("001e", "th", "Thai", "Thai"), ("0014", "no", "Norwegian", "Norwegian"), ("0816", "pt-pt", "Portuguese", "PortStd"),
        ("0015", "pl", "Polish", "Polish"),
    };


    // An installer that unpacked into something without the game folder: said by name if nothing else is found.
    static string Unpacked(string o, string installer)
    {
        var found = new List<string>();
        FindRoots(o, 3, found);
        if (found.Count == 0)
            _hint ??= new Reject("installer_layout", $"The installer {Path.GetFileName(installer)} was unpacked, but it "
                + "holds no game folder (System and Maps). Install the game, then add the installed game folder.");
        return o;
    }

    // .7z / .rar: bsdtar (libarchive) of the system — /usr/bin/tar on macOS, tar.exe on Windows 10+, bsdtar on Linux if
    // installed. It refuses absolute paths and ".." on its own (no -P).
    static string Untar(string archive)
    {
        string tool = Tool("bsdtar") ?? (OperatingSystem.IsLinux() ? null : Tool("tar"));
        if (tool is not null)
        {
            Console.WriteLine("STEP unpack");
            string o = NewTemp();
            if (Exec(tool, "-x", "-f", archive, "-C", o).code == 0) return o;
        }
        _hint ??= new Reject("unpack_archive", $"This archive can't be opened here: {Path.GetFileName(archive)}. "
            + "Unpack it first, then add the unpacked folder.");
        return null;
    }

    static string Tool(string name)
    {
        string exe = OperatingSystem.IsWindows() ? name + ".exe" : name;
        string bundled = Path.Combine(AppContext.BaseDirectory, "tools", exe);
        if (File.Exists(bundled)) return bundled;
        return (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)
            .Where(d => d.Length > 0).Select(d => Path.Combine(d, exe)).FirstOrDefault(File.Exists);
    }

    static (int code, string err) Exec(string tool, params string[] args)
    {
        var psi = new ProcessStartInfo(tool) { RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true };
        foreach (string a in args) psi.ArgumentList.Add(a);
        Process p;
        lock (Temps) p = _child = Process.Start(psi)!;
        p.StandardInput.Close();
        var err = p.StandardError.ReadToEndAsync();
        p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        lock (Temps) _child = null;
        return (p.ExitCode, err.Result);
    }

    // Disc images: DiscImage.cs, the same reader on every system; the files are written into a temporary folder.
    static string Image(string img)
    {
        Console.WriteLine("STEP unpack");
        string o = NewTemp();
        try { DiscImage.Extract(img, o); return o; }
        catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            _hint ??= new Reject("unpack_failed", $"Could not read the disc image {Path.GetFileName(img)}: {e.Message}");
            return null;
        }
    }

    // The temporary folders so far (a language part's unpacked disc and install), as Cleanup without stopping anything.
    static void CleanupTemps()
    {
        lock (Temps)
        {
            foreach (string t in Temps)
                try { if (Directory.Exists(t)) { InstallRoot.ClearReadOnly(t); Directory.Delete(t, true); } }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            Temps.Clear();
        }
    }

    static void Cleanup()
    {
        lock (Temps)
        {
            try { _child?.Kill(true); _child?.WaitForExit(); } catch (InvalidOperationException) { }
            foreach (string t in Temps)
                try { if (Directory.Exists(t)) { InstallRoot.ClearReadOnly(t); Directory.Delete(t, true); } }   // unpacked read-only files (issue #19)
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            Temps.Clear();
        }
    }

    // ---- check ----

    // Top-level files of the checked directories, keyed by canonical relative path, case-insensitive.
    static Dictionary<string, string> Index(string root)
    {
        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string dir in _hp3 ? new[] { "System", "Maps", "Textures", "Sounds", "Music", "StaticMeshes", "Animations", "Movies" }
                     : new[] { "System", "Maps", "Textures", "Sounds", "Music" })
            if (DirCI(root, dir) is string d)
            {
                foreach (string f in Directory.EnumerateFiles(d))
                    if (!MacMetadata(f)) files.TryAdd(dir + "/" + Path.GetFileName(f), f);
                // A multi-language CD (EU) keeps each language's files in numbered folders (Sounds/0/AllDialog.eng_uax,
                // Textures/0/MenuArt.eng_utx, like the US CD's System/0). The names carry the language, so a file is
                // found by its own name wherever it lies; a flat file wins, then the lower number.
                foreach (string sub in Directory.EnumerateDirectories(d).Where(x => Path.GetFileName(x).All(char.IsAsciiDigit))
                             .OrderBy(x => Path.GetFileName(x).Length).ThenBy(x => Path.GetFileName(x), StringComparer.Ordinal))
                    foreach (string f in Directory.EnumerateFiles(sub))
                        if (!MacMetadata(f) && files.TryAdd(dir + "/" + Path.GetFileName(f), f)) _inFolder.Add(f);
            }
        return files;
    }

    // Files Index took from a numbered language folder: a checked one is installed flat, where Core opens it (Copy).
    static readonly HashSet<string> _inFolder = new();

    static List<Entry> Check(string root)
    {
        var files = Index(root);
        var id = UEEdition.Identify(root);
        string here = _hp3 ? Hp3Name + " (PC, 2004)" : _hp2 ? Hp2Name + " (PC, 2002)" : Hp1Name + " (PC, 2001)";
        Reject Other(string name, int tab) => new("other_game", $"This is {name}. Install it on the launcher's Harry Potter {tab} tab; here {here} is installed.");
        // An HP3 copy: its Engine.dll, or its game exe (InstallRoot.Hp3Exe) beside an Engine.dll Core does not know as HP3's.
        bool hp3Copy = id.Game == UEEdition.Game.HP3 || files.ContainsKey("System/" + HPEngine.Packaging.InstallRoot.Hp3Exe);
        if (!_hp3 && hp3Copy) throw Other(Hp3Name + " (2004)", 3);
        if (_hp3 && !hp3Copy && id.Game == UEEdition.Game.HP2) throw Other(Hp2Name + " (2002)", 2);
        if (_hp3 && !hp3Copy && files.ContainsKey("System/HPBase.u")) throw Other(Hp1Name + " (2001)", 1);
        if (!_hp2 && !_hp3 && id.Game == UEEdition.Game.HP2) throw Other(Hp2Name + " (2002)", 2);
        var hp1Here = Other(Hp1Name + " (2001)", 1);
        if (_hp2 && id.Game != UEEdition.Game.HP2 && files.ContainsKey("System/HPBase.u")) throw hp1Here;
        string[] keys = _hp3 ? new[] { "System/Engine.dll", "System/kwGame.u" }
            : _hp2 ? new[] { "System/Engine.dll", "System/hgame.u" } : new[] { "System/Engine.dll", "System/Render.dll", "System/HPBase.u" };
        if (keys.FirstOrDefault(k => !files.ContainsKey(k)) is string absent)
            throw new Reject("missing_files", $"{absent} is missing. A full copy of the game is needed: the installed game folder or the game CD.");
        // Both keys present and still not HP2 (UEEdition.IsHP2): a known HP1 Engine.dll beside hgame.u, which Core runs as HP1.
        // An unknown Engine.dll beside hgame.u is HP2 (Unverified: installed with a WARNING, author 2026-11-30).
        if (_hp2 && id.Game != UEEdition.Game.HP2) throw hp1Here;
        // HP3 is recognised by its Engine.dll only (UEEdition.HP3Engines): another build is a release Core does not run as HP3.
        if (_hp3 && id.Game != UEEdition.Game.HP3)
            throw new Reject("unknown_release", $"This release of {Hp3Name} is not known to HPEngine yet (System/Engine.dll "
                + $"{id.EngineSha1}), so it cannot be installed. Please report it so it can be supported: {UEEdition.Issues}");
        // Releases with modified game scripts (the author's inventory, audit/versions_survey_2026-11-03.md, or a listed
        // DLL build with another HPBase.u) and unknown releases have no manifest: installed as found, with a WARNING.
        (string manifest, string name, string lang) ed = Editions.TryGetValue(id.Data, out var known) ? known : ("", id.Data switch
        {
            UEEdition.DataSet.CITY_PL => "City re-release",
            UEEdition.DataSet.MODDED_EN or UEEdition.DataSet.HP2_MODIFIED => "Modded re-release",
            _ => id.Tier == UEEdition.Support.Modified ? "Modified release" : "Unknown release",
        }, "");
        string[] variantSkus = null;
        foreach (var v in Variants)
            if (v.Data == id.Data && files.TryGetValue(v.File, out string vf) && Sha1(vf) == v.Sha1)
            { ed = (v.Manifest, v.Name, ed.lang); variantSkus = v.Skus; }
        string lang = SourceLanguage(root);
        var sections = new List<string>();
        var manifest = ed.manifest == "" ? new List<Entry>() : LoadManifest(ed.manifest, lang, sections);
        // A US 1.53 or UK 1.1 disc of another SKU (UEEdition.Us153SkuHarryPotterU: the 2003 re-release; Uk11SkuHarryPotterU): its
        // HarryPotter.u (the same size) is the manifest's. Any other HarryPotter.u stays a difference (modified).
        string[] skus = id.Data switch { UEEdition.DataSet.US153 => UEEdition.Us153SkuHarryPotterU, UEEdition.DataSet.UK11 => UEEdition.Uk11SkuHarryPotterU,
            UEEdition.DataSet.ASIA_EA => UEEdition.AsiaSkuHarryPotterU, _ => variantSkus };
        if (skus is not null && files.TryGetValue("System/HarryPotter.u", out string hpu)
            && Array.IndexOf(skus, Sha1(hpu)) >= 0)
            manifest = manifest.Select(e => e.Path == "System/HarryPotter.u" ? e with { Sha1 = Sha1(hpu) } : e).ToList();
        // A multi-language disc's install in a language its disc does not install (an edited Default.ini): its own files unverified;
        // with a manifest language that is one of its sections (HP2 EN: [usa]), that section renamed by Localize instead.
        bool otherLanguage = sections.Count > 0 && !sections.Contains(lang, StringComparer.OrdinalIgnoreCase);
        if (otherLanguage && sections.Contains(ed.lang, StringComparer.OrdinalIgnoreCase))
        {
            manifest = LoadManifest(ed.manifest, ed.lang);
            otherLanguage = false;
        }
        var localized = Localize(manifest, lang, ed.lang, files.ContainsKey);
        var missing = manifest.Where(e => !files.ContainsKey(e.Path)).Select(e => e.Path).ToList();
        if (missing.Count > 0)
            throw new Reject("missing_files", $"{missing.Count} game file(s) missing here (for example "
                + $"{string.Join(", ", missing.Take(3))}). A full copy of the game is needed: the installed game folder or the game CD.");
        long total = manifest.Sum(e => e.Size), done = 0;
        int shown = -1;
        var differ = new List<string>();
        foreach (var e in manifest)
        {
            string path = files[e.Path];
            if (e.Sha1 != "" && (Size(path) != e.Size || Sha1(path) != e.Sha1)) differ.Add(e.Path);   // "": localized, not verified
            done += e.Size;
            Progress(done, total, ref shown);
        }

        // Opened unconditionally by Core: System/DefUser.ini, and Default.ini in System/ or (CD layout) System/0/.
        string sys = DirCI(root, "System");
        if (FileCI(sys, "DefUser.ini") is null)
            throw new Reject("missing_files", "System/DefUser.ini is missing. A full copy of the game is needed.");
        if (FileCI(sys, "Default.ini") is null && FileCI(DirCI(sys, "0"), "Default.ini") is null)
            throw new Reject("missing_files", "System/Default.ini is missing. A full copy of the game is needed.");
        // A supported edition with files that differ from its manifest: a patch, a mod or a damaged copy.
        var tier = differ.Count > 0 || otherLanguage ? UEEdition.Support.Modified : id.Tier;
        _edition = $"{ed.name}: {tier.ToString().ToLowerInvariant()}";
        Console.WriteLine($"EDITION {(_hp2 || _hp3 ? id.Data.ToString() : id.Edition.ToString())} {_edition}");   // HP2, HP3: no exe-based ids
        // The WARNING/REPORT lines are for the log and bug reports only: the launchers do not show them (author 2026-11-20).
        if (localized.Count > 0)
            Console.WriteLine($"WARNING localized {localized.Count} localized game file(s) ({string.Join(", ", localized.Take(3))}) are for the "
                + $"language of this copy's Default.ini, not {ed.name}'s ({ed.lang}): present, not verified against {ed.name}.");
        if (otherLanguage)
            Console.WriteLine($"WARNING modified Language={lang} of this copy is none of {ed.name}'s ({string.Join(", ", sections)}): its language "
                + "files are not verified. " + UEEdition.ModifiedWarning);
        if (differ.Count > 0)
            Console.WriteLine($"WARNING modified {differ.Count} game file(s) differ from {ed.name} (for example "
                + $"{string.Join(", ", differ.Take(3))}). " + UEEdition.ModifiedWarning);
        else if (id.Warning is string w) Console.WriteLine($"WARNING {tier.ToString().ToLowerInvariant()} " + w);
        if (id.ReportUrl is string report) Console.WriteLine("REPORT " + report);
        _data = id.Data;
        return manifest;
    }

    // [Engine.Engine] Language= of the source's Default.ini (System/ or the CD's System/0/), lower case; "" if none.
    // File.ReadLines honours a UTF-16 BOM (RU copies).
    static string SourceLanguage(string root)
    {
        string sys = DirCI(root, "System");
        if (sys is null || (FileCI(sys, "Default.ini") ?? FileCI(DirCI(sys, "0"), "Default.ini")) is not string ini) return "";
        bool inside = false;
        foreach (string raw in File.ReadLines(ini))
        {
            string l = raw.Trim();
            if (l.StartsWith('[')) inside = l.Equals("[Engine.Engine]", StringComparison.OrdinalIgnoreCase);
            else if (inside && l.StartsWith("Language=", StringComparison.OrdinalIgnoreCase)) return l[9..].Trim().ToLowerInvariant();
        }
        return "";
    }

    // A manifest's language files (own = the manifest's Language: UK 1.1 "eng", HP2 EN "usa", HP2 RU EA "rus"; matched
    // case-insensitively, HP2 EN spells AllDialog.USA_uax) are the ones Core opens for that Language. For another source
    // language an entry becomes Core's name for it, required but unhashed (Sha1 ""): package <Name>.<own>_<ext> ->
    // <Name>.<lang>_<ext> (appFindPackageFile, UEInstallPath.Packages.cs), its plain <Name>.<ext> sibling dropped (Core
    // never reads it beside a language file; its bytes are the language's); text <Name>.<own> -> <Name>.<lang> when the
    // copy has it, else dropped: Localize reads <package>.<Language> and then <package>.int (UELocalization.Localize),
    // and the .int files stay in the manifest. lang=int: only plain names and .int text, so the entries go. No
    // Language / own: unchanged. Returns the localized paths. Hashes of other languages are not known: never claimed verified.
    static List<string> Localize(List<Entry> manifest, string lang, string own, Func<string, bool> present)
    {
        var done = new List<string>();
        if (lang == "" || lang == own) return done;
        foreach (var e in manifest.ToList())
        {
            string ext = Path.GetExtension(e.Path), stem = e.Path[..^ext.Length];
            bool text = ext.Equals("." + own, StringComparison.OrdinalIgnoreCase);
            if (!text && !ext.StartsWith("." + own + "_", StringComparison.OrdinalIgnoreCase)) continue;
            manifest.Remove(e);
            if (lang == "int") continue;
            string rest = text ? "" : ext[(own.Length + 1)..];   // "_<ext>"
            if (!text) manifest.RemoveAll(x => x.Path.Equals(stem + "." + rest[1..], StringComparison.OrdinalIgnoreCase));
            string path = stem + "." + lang + rest;
            if (text && !present(path)) continue;
            manifest.Add(new Entry("", 0, path));
            done.Add(path);
        }
        return done;
    }

    static UEEdition.DataSet _data;   // of the checked root, written into the marker (the Launcher shows edition=)
    static string _edition;

    static string Sha1(string path)
    {
        using var s = File.OpenRead(path);
        return Convert.ToHexStringLower(SHA1.HashData(s));
    }

    // Size of the file itself, through a symbolic link if it is one.
    static long Size(string path)
    {
        var fi = new FileInfo(path);
        return fi.LinkTarget is null ? fi.Length : ((FileInfo)fi.ResolveLinkTarget(true)!).Length;
    }

    static void Progress(long done, long total, ref int shown)
    {
        int p = total == 0 ? 100 : (int)(done * 100 / total);
        if (p != shown) { shown = p; Console.WriteLine("PROGRESS " + p); }
    }

    // ---- copy ----

    // A destination with game data HP1Setup did not install (an original install, the package unpacked into it) is
    // never written to: Copy would replace its System/ (HP.exe, HP.ini, User.ini, patches) and the rest.
    static void RefuseForeign(string dest)
    {
        if (!Directory.Exists(dest) || File.Exists(Path.Combine(dest, Marker)) || File.Exists(Path.Combine(dest, Installing))) return;
        string[] found = DataDirs.Where(d => DirCI(dest, d) is not null).ToArray();
        if (found.Length > 0)
            throw new Reject("dest_not_ours", $"{dest} already holds game files ({string.Join(", ", found)}) that HP1Setup did "
                + "not install. They are left as they are. Choose an empty folder for the game data.");
        // Anything else HP1Setup did not put there (a folder the player chose in the Launcher, issue #17): removing the game
        // later deletes the folder's contents, so it must hold only what a removal keeps (Save, HPEngineData, Mods) or dot files.
        string[] other = Directory.EnumerateFileSystemEntries(dest).Select(Path.GetFileName)
            .Where(n => !n.StartsWith('.') && !new[] { "Save", "HPEngineData", "Mods" }.Contains(n, StringComparer.OrdinalIgnoreCase)).Order().ToArray();
        if (other.Length > 0)
            throw new Reject("dest_not_ours", $"{dest} is not empty ({string.Join(", ", other.Take(3))}{(other.Length > 3 ? ", …" : "")}) and HP1Setup did "
                + "not install it. Nothing was changed. Choose an empty folder for the game data.");
    }

    static void Copy(string root, string dest, List<Entry> manifest)
    {
        var canon = manifest.Select(e => e.Path).Concat(CanonIni).ToDictionary(p => p, p => p, StringComparer.OrdinalIgnoreCase);
        // Only checked (manifest) files leave a numbered folder. A CD's System/0/Default.ini stays there (issue #17): Core
        // looks for the splash in Help/0 only when Default.ini is System/0's (UELevelRuntime.SplashBitmapPath), and the
        // CD's splashint.bmp is in Help/0.
        var flat = manifest.Select(e => e.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var plan = new List<(string src, string rel)>();
        foreach (string dir in DataDirs.Append("Save"))
        {
            if (DirCI(root, dir) is not string s) continue;
            foreach (string f in Directory.EnumerateFiles(s, "*", SearchOption.AllDirectories))
            {
                if (Ext(f) == ".exe" || MacMetadata(f)) continue;
                string rel = dir + "/" + Path.GetRelativePath(s, f).Replace('\\', '/');
                if (_inFolder.Contains(f) && flat.Contains(dir + "/" + Path.GetFileName(f))) rel = dir + "/" + Path.GetFileName(f);
                plan.Add((f, canon.TryGetValue(rel, out string c) ? c : rel));
            }
        }
        Directory.CreateDirectory(dest);
        File.WriteAllText(Path.Combine(dest, Installing), "");   // ours from here on, also if this run is interrupted
        foreach (string dir in DataDirs)   // a previous run stopped between its two moves: put its data back first
        {
            string staged = Path.Combine(dest, dir + ".new"), backup = Path.Combine(dest, dir + ".old");
            if (Directory.Exists(staged)) Directory.Delete(staged, true);
            if (Directory.Exists(backup))
                if (DirCI(dest, dir) is null) Directory.Move(backup, Path.Combine(dest, dir));
                else Directory.Delete(backup, true);
        }
        long total = plan.Sum(p => Size(p.src)), done = 0;
        int shown = -1;
        foreach (var (src, rel) in plan)
        {
            int slash = rel.IndexOf('/');
            string dir = rel[..slash], rest = rel[(slash + 1)..];
            string target = dir == "Save" ? Path.Combine(dest, "Save", rest) : Path.Combine(dest, dir + ".new", rest);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            if (!(dir == "Save" && File.Exists(target)))
            {
                File.Copy(src, target, overwrite: true);
                InstallRoot.MakeWritable(target);   // issue #19: a read-only source (CD, image, archive) installs writable
            }
            done += Size(src);
            Progress(done, total, ref shown);
        }
        var backups = new List<string>();
        foreach (string dir in DataDirs)
        {
            string staged = Path.Combine(dest, dir + ".new");
            if (!Directory.Exists(staged)) continue;
            if (DirCI(dest, dir) is string old)
            {
                string backup = Path.Combine(dest, dir + ".old");
                Directory.Move(old, backup);
                backups.Add(backup);
            }
            Directory.Move(staged, Path.Combine(dest, dir));
        }
        string version = typeof(Program).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        string tmp = Path.Combine(dest, Marker + ".tmp");
        File.WriteAllText(tmp, $"data={_data}\nedition={_edition}\nsetup={version}\n");
        File.Move(tmp, Path.Combine(dest, Marker), overwrite: true);   // the old marker stays until here
        File.Delete(Path.Combine(dest, Installing));
        foreach (string b in backups) { InstallRoot.ClearReadOnly(b); Directory.Delete(b, true); }   // a 1.2.2 install's read-only files (issue #19)
    }
}
