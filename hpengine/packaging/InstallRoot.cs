// Locates the game install for HPEngine instead of a hard-coded path in Main.
//
// Order:
//   1. `--root <dir>` — if given, it and only it. A wrong --root is a loud error, NOT a silent fallback
//      to the executable's directory: a typo in an explicit path would otherwise pick up another install
//      unnoticed.
//   2. The executable's directory (the package is unpacked over the game install).
//   2b. The PARENT of the executable's directory: the release archive keeps the engine in `HPEngine/` beside the Launcher,
//      so unpacking it into the game folder gives `<game>/HPEngine/HPEngine` and the game is the parent.
//   3. `<executable's directory>/game` — where HP1Setup installs the data by default,
//      so a package unpacked into an empty folder runs after HP1Setup without --root. Checked after 2: a package
//      unpacked over the game keeps using that game.
//   4. Otherwise InstallRootException listing the checked places, with a hint.
//
// An install is recognised by the `System` and `Maps` subdirectories — exactly what the engine opens
// unconditionally when loading a world:
//   - HP1.Core/Runtime/World/UEGameEngine.cs  Path.Combine(gameRoot, "System") — *.u packages, ini;
//   - HP1.Core/Runtime/World/UEGameEngine.cs  Path.Combine(gameRoot, "Maps", mapName + ".unr");
//   - HP1.Core/Runtime/World/UELevelRuntime.Bootstrap.cs  System/0/Default.ini (File.ReadAllBytes).
// Core reads `Textures`, `Sounds`, `Music` only if present (UETextureSource,
// UESoundCatalog, UEMusicCatalog), so they are not install markers.
//
// NAME CASE. Core opens exactly "System" and "Maps" (Path.Combine with a literal). The check here does
// THE SAME (Directory.Exists on the same path), so its answer matches what Core sees on this file system:
// on a case-sensitive one (Linux, Steam Deck) a `system` directory works for neither Core nor us; on a
// case-insensitive one (Windows, default APFS) it works for both. If the exact name is missing but a
// different-case variant exists, the error names it explicitly instead of accepting it silently.
// HP3 (D-93): its installs ship lowercase `system/` and `maps/`, and Core's HP3 loader opens install paths through
// UEInstallPath (any case, as Windows does). An install whose System/ holds hppoa.exe (IsHp3, found the same way) is
// checked through UEInstallPath too, so the answer is again what Core sees; HP1/HP2 keep the exact-case check.
using System;
using System.Collections.Generic;
using System.IO;
using HP1.UEScript;

namespace HPEngine.Packaging
{
    public sealed class InstallRootException : Exception
    {
        public InstallRootException(string message) : base(message) { }
    }

    public static class InstallRoot
    {
        // Main exit code when no install is found (HPEngineProgram.cs uses 2 and 3).
        public const int ExitCode = 4;

        // Subdirectories the engine opens unconditionally (references in the file header).
        public static readonly string[] RequiredDirs = { "System", "Maps" };

        // HP1Setup's default destination inside the executable's directory (step 3).
        public const string SetupDir = "game";

        // The player's settings overlay and run logs: <install>/HPEngineData. Not "HPEngine": the Linux/macOS package
        // unpacked over the game (step 2) puts the executable "HPEngine" into the same folder, and a file blocks a
        // directory of the same name (the game crashed at start on the Steam Deck).
        public const string DataDirName = "HPEngineData";

        // Creates <root>/HPEngineData and returns it.
        public static string DataDir(string root)
        {
            string dir = Path.Combine(root, DataDirName);
            Directory.CreateDirectory(dir);
            return dir;
        }

        // NOT ORIGINAL: the port's HP2 settings overlay and run logs, <HP2Data>/HPEngineData beside the port's HP2 save dir
        // <HP2Data>/Save (the launcher's --hp2-savedir, Hp2FrontEnd.SaveDir; its Sound page writes Default.ini here). The HP2
        // install is never written. Created; returned.
        public static string Hp2DataDir(string hp2SaveDir) =>
            DataDir(Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(hp2SaveDir))));

        const string Hint =
            "\nHint: the easy way is the HPEngine Launcher: it installs your copy of the game and starts it. Or run HP1Setup "
            + "next to HPEngine with your copy of the game, or unpack HPEngine into the game install directory (where System/ "
            + "and Maps/ are), or name it explicitly: HPEngine --root <game directory>.";

        // rootArg — the --root value (null if absent); exeDir — the executable's directory
        // (in Main: AppContext.BaseDirectory). Returns the full install path.
        public static string Resolve(string rootArg, string exeDir)
        {
            if (rootArg is not null)
            {
                string full = Path.GetFullPath(rootArg);
                string why = Missing(full);
                if (why is not null)
                    throw new InstallRootException($"--root {rootArg}: this is not a game install ({full}: {why})." + Hint);
                return full;
            }
            if (string.IsNullOrEmpty(exeDir)) throw new ArgumentNullException(nameof(exeDir));
            string dir = Path.GetFullPath(exeDir);
            string whyExe = Missing(dir);
            if (whyExe is null) return dir;
            string parent = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(dir));   // null at the file system root
            string whyParent = parent is null ? "there is no parent directory" : Missing(parent);
            if (whyParent is null) return parent;
            string setup = Path.Combine(dir, SetupDir);
            string whySetup = Missing(setup);
            if (whySetup is null) return setup;
            throw new InstallRootException(
                $"game install not found: --root not set, next to the executable ({dir}) {whyExe}, in its parent {parent} {whyParent}, and in {setup} {whySetup}." + Hint);
        }

        // null — the directory is a valid install; otherwise why not (all missing markers).
        public static string Missing(string dir)
        {
            if (!Directory.Exists(dir)) return "the directory does not exist";
            var problems = new List<string>();
            bool hp3 = IsHp3(dir);
            foreach (string sub in RequiredDirs)
            {
                if (hp3 ? UEInstallPath.Dir(Path.Combine(dir, sub)) is not null : Directory.Exists(Path.Combine(dir, sub))) continue;
                string variant = CaseVariant(dir, sub);
                problems.Add(variant is null
                    ? $"no directory {sub}/"
                    : $"no directory {sub}/ (there is \"{variant}/\", but the engine opens the name \"{sub}\" with exact case, and the file system is case-sensitive)");
            }
            return problems.Count == 0 ? null : string.Join("; ", problems);
        }

        // HP3's game executable in its System/ (any case: UEInstallPath), the HP3 install's marker for the check above and for
        // the launcher's HP3 tab (Logic.cs Hp3Scope.Why).
        public const string Hp3Exe = "hppoa.exe";
        public static bool IsHp3(string dir) => UEInstallPath.File(Path.Combine(dir, "System", Hp3Exe)) is not null;

        // ---- read-only files (issue #19) ----
        // A copy keeps its source's read-only attribute (Windows CopyFile; .NET File.Copy on Unix keeps the mode): the game
        // copied from a CD, a mounted image or an archive arrived read-only in the install, and HP2's Save0.bmp (copied from
        // System\Thumbnails) could not be overwritten (1.2.2). An InstallShield install leaves the files writable, so does
        // HP1Setup: every file it installs goes through MakeWritable, and HPEngine's own folders are repaired once
        // (RepairReadOnlyOnce). On Unix .NET maps FileAttributes.ReadOnly to the write bits.

        // HP1Setup's marker of an install it made (HP1Setup Program.Marker): only such a folder is HPEngine's own.
        public const string SetupMarker = ".hp1-installed";
        // The once-only repair's stamp in the data directory.
        public const string ReadOnlyRepairStamp = "readonly-cleared";

        // Clears the read-only attribute of one file (a no-op if it is not set); true if it was set.
        public static bool MakeWritable(string file)
        {
            FileAttributes a = File.GetAttributes(file);
            if ((a & FileAttributes.ReadOnly) == 0) return false;
            File.SetAttributes(file, a & ~FileAttributes.ReadOnly);
            return true;
        }

        // Every file below dir made writable; links (mods in Mods/, HPEngineData/modroot) are neither followed nor changed.
        // Returns how many were read-only.
        public static int ClearReadOnly(string dir)
        {
            if (!Directory.Exists(dir)) return 0;
            int n = 0;
            var pending = new Stack<string>();
            pending.Push(dir);
            while (pending.Count > 0)
                foreach (string e in Directory.EnumerateFileSystemEntries(pending.Pop()))
                {
                    if ((File.GetAttributes(e) & FileAttributes.ReparsePoint) != 0) continue;
                    if (Directory.Exists(e)) pending.Push(e);
                    else if (MakeWritable(e)) n++;
                }
            return n;
        }

        // The one-time repair of an install made by HPEngine 1.2.2 or older: once per data directory (its stamp), the
        // install root if HP1Setup made it (SetupMarker; a game folder HPEngine was unpacked into is never touched) and the
        // port's HP2 save directory (saveDir, <HP2Data>/Save; null for HP1, whose Save/ is inside the root). Returns the
        // number of files made writable, -1 if the stamp was already there.
        public static int RepairReadOnlyOnce(string root, string dataDir, string saveDir)
        {
            string stamp = Path.Combine(dataDir, ReadOnlyRepairStamp);
            if (File.Exists(stamp)) return -1;
            int n = (File.Exists(Path.Combine(root, SetupMarker)) ? ClearReadOnly(root) : 0) + (saveDir is null ? 0 : ClearReadOnly(saveDir));
            File.WriteAllText(stamp, "");
            return n;
        }

        static string CaseVariant(string dir, string sub)
        {
            foreach (string d in Directory.EnumerateDirectories(dir))
            {
                string name = Path.GetFileName(d);
                if (string.Equals(name, sub, StringComparison.OrdinalIgnoreCase)) return name;
            }
            return null;
        }
    }
}
