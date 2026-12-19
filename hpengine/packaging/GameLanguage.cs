// NOT ORIGINAL: choose data already present in a multilingual distribution. The original files stay unchanged;
// ModOverlay places this language first in its working copy, then applies community mods over it.
// Which package file the game opens stays Core's rule (UEInstallPath.Packages.cs): with [Engine.Engine] Language=<code>
// it opens <dir>/<Name>.<code>_<ext> before <dir>/<Name>.<ext>, so a language folder's packages are placed under their own
// names in the top directory (Sounds/7/AllDialog.fin_uax -> Sounds/AllDialog.fin_uax), never renamed to the plain name.
// Core reads only System/ for Default.ini and *.<code> text (DefaultIniPath, UELocalization.SystemDir) and Help/ for the
// splash, so those move from the numbered folder to the top one.
// HP2 / HP3 (author 2026-12-17, option (a) of the launcher redesign): setup installs the disc's other languages in
// <install>/Languages/<code>/ — every file of that language's own complete install that differs from (or is absent in) the
// installed one, its System/Default.ini included (launcher/HP1Setup). Choosing it links ALL those files over the install at
// their relative paths, so the working copy is that language's install as the original installer makes it; the installed
// language's own language-named files left beside them are never opened with the other Language (Localize <Pkg>.<Language>
// / .int, packages <Name>.<lang>_<ext> / <Name>.<ext>: UELocalization, UEInstallPath.Packages). The engine reads Language
// from System/Default.ini under the overlay (appInit: HP2 Core 0x10156d3c..0x10156dc7, HP3 Core 0x10139383..0x101393f1,
// disassembly checked 2026-12-17: GetString x2, SetString, GetString, SetLanguage, as HP1 0x10154e05..0x10154eab).
// The launcher does not reference HP1.Core: this small reader follows FConfigFile::Read (UEIniFile: no comments, no
// trimming, quotes stripped, the last duplicate wins) and writes ISO-8859-1, as Core's UEConfig.FileStore does.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace HPEngine.Packaging
{
    // Folder: HP1's numbered folder (null: the top); Languages: the HP2/HP3 Languages/<code> folder (null: none); Value: the
    // Language= value as that Default.ini spells it (HP3 writes "Dan").
    public sealed record LanguageChoice(string Code, string Label, string Folder, string Languages = null, string Value = null)
    {
        public override string ToString() => Label;
    }

    public static class GameLanguage
    {
        public const string SelectionKey = "DataLanguage";
        public const string DefaultLabel = "Game default";
        static readonly Dictionary<string, string> Names = new(StringComparer.OrdinalIgnoreCase)
        {
            ["eng"] = "English",
            ["int"] = "English",
            ["fin"] = "Finnish",
            ["dan"] = "Danish",
            ["swe"] = "Swedish",
            ["nor"] = "Norwegian",
            ["fra"] = "French",
            ["fre"] = "French",
            ["deu"] = "German",
            ["ger"] = "German",
            ["ita"] = "Italian",
            ["esn"] = "Spanish",
            ["esp"] = "Spanish",
            ["spa"] = "Spanish",   // HP1 US discs (System/1, Language=spa)
            ["rus"] = "Russian",
            ["pol"] = "Polish",
            ["hun"] = "Hungarian",
            ["por"] = "Portuguese",
            ["bra"] = "Portuguese (Brazil)",   // HP1 Brazilian CD (System/1, Language=bra)
            ["dut"] = "Dutch",
            ["nld"] = "Dutch",
            ["cze"] = "Czech",
            ["jap"] = "Japanese",   // HP1 EA discs (System/0, Language=jap / kor / tha)
            ["kor"] = "Korean",
            ["tha"] = "Thai",
            ["sim"] = "Chinese (Simplified)",   // HP3 ZH-CN disc (Language=Sim)
            ["tra"] = "Chinese (Traditional)",   // HP3 ZH-TW disc (Language=Tra)
            ["usa"] = "English",   // HP2 US / EN discs (Language=usa; its text files are the .int ones): the launcher's Language row
        };

        public const string LanguagesDirName = "Languages";
        // The settings overlay: <data>/Default.ini (HP2 / HP3 keep their data apart from the install), else <install>/HPEngineData.
        static string Settings(string install, string dataDir) => Path.Combine(dataDir ?? Path.Combine(install, InstallRoot.DataDirName), "Default.ini");
        static bool Code(string value) => value is { Length: >= 2 and <= 4 } && value.All(c => c is >= 'a' and <= 'z');

        // appLoadFileToString: UTF-16 with a BOM, otherwise ISO-8859-1 (UELocalization.DecodeFileBytes).
        internal static string Load(string path)
        {
            byte[] b = File.ReadAllBytes(path);
            if (b.Length > 1 && (b.Length & 1) == 0 && b[0] == 0xff && b[1] == 0xfe) return Encoding.Unicode.GetString(b, 2, b.Length - 2);
            if (b.Length > 1 && (b.Length & 1) == 0 && b[0] == 0xfe && b[1] == 0xff) return Encoding.BigEndianUnicode.GetString(b, 2, b.Length - 2);
            return Encoding.Latin1.GetString(b);
        }

        internal static string Read(string text, string section, string key)
        {
            bool inside = false; string value = null;
            foreach (string line in text.Split('\r', '\n'))
            {
                if (line.Length == 0) continue;
                if (line[0] == '[' && line[^1] == ']') { inside = line[1..^1].Equals(section, StringComparison.OrdinalIgnoreCase); continue; }
                int eq = line.IndexOf('=');
                if (!inside || eq < 0 || !line[..eq].Equals(key, StringComparison.OrdinalIgnoreCase)) continue;
                value = line[(eq + 1)..];
                if (value.Length > 1 && value[0] == '"' && value[^1] == '"') value = value[1..^1];
            }
            return value;
        }

        // The language code comes from the distribution's ini, never from a presumed folder-number table.
        public static List<LanguageChoice> Available(string install)
        {
            string system = ModOverlay.FindDir(install, "System");
            if (system == null) return new();
            var choices = new List<LanguageChoice>();
            foreach (string dir in new[] { system }.Concat(Directory.GetDirectories(system)
                .Where(p => Path.GetFileName(p).All(char.IsAsciiDigit)).OrderBy(p => p, StringComparer.Ordinal)))
            {
                string ini = ModOverlay.FindFile(dir, "Default.ini");
                string code = ini == null ? null : Read(Load(ini), "Engine.Engine", "Language")?.ToLowerInvariant();
                if (!Code(code) || choices.Any(c => c.Code == code)) continue;
                choices.Add(new(code, Names.GetValueOrDefault(code, code), dir == system ? null : Path.GetFileName(dir)));
            }
            if (ModOverlay.FindDir(install, LanguagesDirName) is string languages)
                foreach (string dir in Directory.GetDirectories(languages).OrderBy(p => p, StringComparer.Ordinal))
                {
                    string ini = ModOverlay.FindDir(dir, "System") is string s ? ModOverlay.FindFile(s, "Default.ini") : null;
                    string value = ini == null ? null : Read(Load(ini), "Engine.Engine", "Language");
                    string code = value?.ToLowerInvariant();
                    if (!Code(code) || choices.Any(c => c.Code == code)) continue;
                    choices.Add(new(code, Names.GetValueOrDefault(code, code), null, Path.GetFileName(dir), value));
                }
            return choices.OrderBy(c => c.Label, StringComparer.OrdinalIgnoreCase).ToList();
        }

        public static string Selected(string install, string dataDir = null) => File.Exists(Settings(install, dataDir))
            ? Read(Load(Settings(install, dataDir)), "HPEngine", SelectionKey) : null;

        // Only the writable settings overlay changes. Other settings, comments and line endings are retained.
        internal static string Set(string text, string section, string key, string value)
        {
            string nl = text.Contains("\r\n") ? "\r\n" : "\n";
            var lines = text.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
            if (lines.Count > 0 && lines[^1] == "") lines.RemoveAt(lines.Count - 1);
            var result = new List<string>(); bool inside = false, placed = false, found = false;
            void Place() { if (!placed && value != null) result.Add(key + "=" + value); placed = true; }
            foreach (string line in lines)
            {
                string t = line.Trim();
                if (t.StartsWith('['))
                {
                    if (inside) Place();
                    inside = t.Equals("[" + section + "]", StringComparison.OrdinalIgnoreCase); found |= inside;
                }
                int eq = t.IndexOf('=');
                if (inside && eq > 0 && t[..eq].Trim().Equals(key, StringComparison.OrdinalIgnoreCase)) { Place(); continue; }
                result.Add(line);
            }
            if (inside) Place();
            if (!found && value != null) { if (result.Count > 0) result.Add(""); result.Add("[" + section + "]"); result.Add(key + "=" + value); }
            return string.Join(nl, result) + nl;
        }

        // A refused write (read-only Default.ini or folder) is not an exception, as Core's UEConfig.FileStore.Rewrite: the file
        // stays as it was and the answer is false. The existing file is opened for writing first, because a rename replaces a
        // read-only file on Unix.
        public static bool Save(string install, string code, string dataDir = null)
        {
            LanguageChoice choice = code == null ? null : Available(install).FirstOrDefault(c => c.Code == code)
                ?? throw new InvalidDataException("The selected language is no longer installed: " + code);
            string path = Settings(install, dataDir);
            string text = File.Exists(path) ? Load(path) : "";
            text = Set(text, "HPEngine", SelectionKey, choice?.Code);
            text = Set(text, "Engine.Engine", "Language", choice == null ? null : choice.Value ?? choice.Code);
            // HP1: baseNarrator.SetLanguage stores Caps(Name) in its globalconfig CurLanguageName (HPBase baseNarrator.uc). An
            // install with a Languages folder is HP2's or HP3's (setup writes it only for them): no such class, no such key.
            if (ModOverlay.FindDir(install, LanguagesDirName) == null)
                text = Set(text, "HPBase.baseNarrator", "CurLanguageName", choice != null && Names.TryGetValue(choice.Code, out string name) ? name.ToUpperInvariant() : null);
            string temp = path + ".language-new";
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                if (File.Exists(path)) using (new FileStream(path, FileMode.Open, FileAccess.Write)) { }
                File.WriteAllText(temp, text, Encoding.Latin1);   // UEConfig.FileStore's encoding (codepage 28591)
                File.Move(temp, path, true);
                return true;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                try { File.Delete(temp); } catch (Exception d) when (d is IOException or UnauthorizedAccessException) { }
                return false;
            }
        }

        // Selected folder's Default.ini and *.<code> text (to System/), its <Name>.<code>_<ext> packages under their own
        // names (Core opens them for Language=<code>), and its splash<code>.bmp (to Help/). No game files are generated.
        // HP2 / HP3: a Languages/<code> choice gives every file of that folder at its relative path.
        public static List<(string Source, string Rel)> Files(string install, string dataDir = null)
        {
            string code = Selected(install, dataDir);
            if (string.IsNullOrEmpty(code)) return new();
            var choice = Available(install).FirstOrDefault(c => c.Code == code)
                ?? throw new ModOverlayException("selected language '" + code + "' is no longer installed; choose another language in the Launcher");
            var files = new List<(string, string)>();
            if (choice.Languages != null)
            {
                string dir = Path.Combine(ModOverlay.FindDir(install, LanguagesDirName), choice.Languages);
                foreach (string file in Directory.GetFiles(dir, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
                    files.Add((file, Path.GetRelativePath(dir, file)));
                return files;
            }
            foreach (string name in new[] { "System", "Sounds", "Textures", "Help" })
            {
                string top = ModOverlay.FindDir(install, name);
                string lang = top == null ? null : choice.Folder == null ? top : ModOverlay.FindDir(top, choice.Folder);
                if (lang == null) continue;
                foreach (string file in Directory.GetFiles(lang))
                {
                    string leaf = Path.GetFileName(file), ext = Path.GetExtension(leaf);
                    bool package = ext.StartsWith("." + code + "_", StringComparison.OrdinalIgnoreCase);
                    bool localized = ext.Equals("." + code, StringComparison.OrdinalIgnoreCase);
                    bool config = name == "System" && leaf.Equals("Default.ini", StringComparison.OrdinalIgnoreCase);
                    bool splash = name == "Help" && leaf.Equals("splash" + code + ".bmp", StringComparison.OrdinalIgnoreCase);
                    if (package || localized || config || splash) files.Add((file, Path.Combine(name, leaf)));
                }
            }
            return files;
        }
    }
}
