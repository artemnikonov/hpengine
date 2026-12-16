// The fonts of this computer for a CJK language's native text — NOT ORIGINAL (DECISIONS 2026-12-15 "HP3 fonts", author
// 2026-12-15: CJK through the system font). The original hands the face of System/SAPFont.<lang> (Sim: 'simsun',
// Tra: 'PMingLiU') to GDI CreateFontW (WinDrv UWindowsViewport::CreateNativeFont [HP3 body 0x11104030]); GDI draws with
// that Windows font. The port uses the same face when it is installed (Windows, or a copy the user installed), else the
// first installed font of the script's list below, Song / Ming faces (the style of SimSun / PMingLiU) before sans ones.
// HP2's Japanese and Korean (DECISIONS 2026-12-15 "HP2 disc editions"; the same CreateNativeFont, WinDrv [HP2 0x1110a870]):
// Korean asks for 'Gulim' (SAPFont.kor), a gothic (sans) face: Gulim, then the sans Korean faces. Japanese: SAPFont.jap
// names 'ＭＳ Ｐ明朝' (Font1) and 'ＭＳ Ｐｺﾞｼｯｸ' (Font2..4) in Shift-JIS, which appLoadFileToString widens byte by byte
// (HP2 Core 0x1015514f movzx) into a face no font has, so on Windows NT GDI's font mapper falls back to a font of the
// charset (SHIFTJIS_CHARSET 0x80): the gothic list, MS P Gothic first, serves every face. No font is bundled for CJK. Font files: Windows %WINDIR%\Fonts and the user's fonts; macOS /System/Library/Fonts (with
// Supplemental), /Library/Fonts, the user's Library/Fonts; Linux every file fontconfig lists (fc-list), else its standard folders.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HP1.Core;

namespace HP1.UEScript
{
    public static class UESystemFonts
    {
        // Family names, exact and case-insensitive, in order of preference after the face the game asks for.
        static readonly Dictionary<string, string[]> CandidatesOf = new()
        {
            ["zh-Hans"] = new[] { "SimSun", "NSimSun", "Songti SC", "STSong", "Noto Serif CJK SC", "Source Han Serif SC", "AR PL UMing CN",
                "Noto Sans CJK SC", "Source Han Sans SC", "WenQuanYi Zen Hei", "WenQuanYi Micro Hei", "Microsoft YaHei", "Heiti SC",
                "Hiragino Sans GB", "Droid Sans Fallback" },
            ["zh-Hant"] = new[] { "PMingLiU", "MingLiU", "Songti TC", "Noto Serif CJK TC", "Source Han Serif TC", "AR PL UMing TW",
                "Noto Sans CJK TC", "Source Han Sans TC", "WenQuanYi Zen Hei", "WenQuanYi Micro Hei", "Microsoft JhengHei", "Heiti TC",
                "Droid Sans Fallback" },
            ["ja"] = new[] { "MS PGothic", "MS Gothic", "MS UI Gothic", "Meiryo", "Yu Gothic", "Hiragino Sans", "Hiragino Kaku Gothic ProN",
                "Hiragino Kaku Gothic Pro", "Noto Sans CJK JP", "Source Han Sans JP", "IPAPGothic", "IPAGothic", "TakaoPGothic", "VL PGothic",
                "Droid Sans Fallback" },
            ["ko"] = new[] { "Gulim", "GulimChe", "Dotum", "Malgun Gothic", "Apple SD Gothic Neo", "AppleGothic", "Noto Sans CJK KR",
                "Source Han Sans KR", "NanumGothic", "UnDotum", "Baekmuk Gulim", "Droid Sans Fallback" },
        };
        // A character every font of the script must have (one / the traditional "ge"; hiragana a, "day"; hangul ga, han).
        static readonly Dictionary<string, int[]> Probe = new()
        {
            ["zh-Hans"] = new[] { 0x4E00, 0x4E2A },
            ["zh-Hant"] = new[] { 0x4E00, 0x500B },
            ["ja"] = new[] { 0x3042, 0x65E5 },
            ["ko"] = new[] { 0xAC00, 0xD55C }
        };

        public static string[] Candidates(string script) => CandidatesOf.TryGetValue(script, out var c) ? c : Array.Empty<string>();

        public static string ScriptName(string script) => script switch
        {
            "zh-Hans" => "Chinese (Simplified)",
            "zh-Hant" => "Chinese (Traditional)",
            "ja" => "Japanese",
            "ko" => "Korean",
            "th" => "Thai",
            _ => script,
        };

        // One face of a font file: its family / full names (name IDs 1, 4, 16), weight class, outline kind.
        public sealed record FaceInfo(string Path, int Face, string[] Names, string FullName, int Weight);

        static List<FaceInfo> _faces;

        // The installed face for `face` (when installed) or the script's first installed candidate, the face of a family
        // whose weight is nearest FW_NORMAL 400 (the original's CreateFontW weight), with a glyph for every Probe character;
        // null when there is none.
        public static (UETrueType Font, string Path, int Face, string Family, string Name)? Find(string face, string script)
        {
            var wanted = new List<string>();
            if (!string.IsNullOrEmpty(face)) wanted.Add(face);
            wanted.AddRange(Candidates(script));
            var faces = Faces();
            foreach (string family in wanted)
            {
                foreach (var fi in faces.Where(f => f.Names.Contains(family, StringComparer.OrdinalIgnoreCase))
                                        .OrderBy(f => Math.Abs(f.Weight - 400)).ThenBy(f => f.Path, StringComparer.Ordinal).ThenBy(f => f.Face))
                {
                    UETrueType tt;
                    try { tt = new UETrueType(File.ReadAllBytes(fi.Path), fi.Face); }
                    catch (Exception e) when (e is IOException or InvalidDataException or NotSupportedException or UnauthorizedAccessException or IndexOutOfRangeException)
                    {
                        UETrace.Info($"[Font] {fi.Path} #{fi.Face} ({family}) not usable: {e.Message}");
                        continue;
                    }
                    if (Probe.TryGetValue(script, out var probe) && probe.Any(c => tt.GlyphIndex(c) == 0)) continue;
                    return (tt, fi.Path, fi.Face, family, fi.FullName);
                }
            }
            return null;
        }

        static List<FaceInfo> Faces()
        {
            if (_faces != null) return _faces;
            var list = new List<FaceInfo>();
            foreach (string path in FontFiles().Distinct(StringComparer.Ordinal))
            {
                try { list.AddRange(Describe(path)); }
                catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or EndOfStreamException) { }
            }
            return _faces = list;
        }

        static IEnumerable<string> FontFiles()
        {
            static bool IsFont(string p) => p.EndsWith(".ttf", StringComparison.OrdinalIgnoreCase) || p.EndsWith(".ttc", StringComparison.OrdinalIgnoreCase)
                || p.EndsWith(".otf", StringComparison.OrdinalIgnoreCase) || p.EndsWith(".otc", StringComparison.OrdinalIgnoreCase);
            static IEnumerable<string> Under(string dir)
            {
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return Array.Empty<string>();
                try { return Directory.EnumerateFiles(dir, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }).Where(IsFont).ToList(); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return Array.Empty<string>(); }
            }
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (OperatingSystem.IsWindows())
                return Under(Environment.GetFolderPath(Environment.SpecialFolder.Fonts))
                    .Concat(Under(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "Windows", "Fonts")));
            if (OperatingSystem.IsMacOS())
                return Under("/System/Library/Fonts").Concat(Under("/Library/Fonts")).Concat(Under(Path.Combine(home, "Library", "Fonts")));
            var fc = FontconfigFiles();
            if (fc.Count > 0) return fc.Where(IsFont);
            return Under("/usr/share/fonts").Concat(Under("/usr/local/share/fonts")).Concat(Under(Path.Combine(home, ".local", "share", "fonts")))
                .Concat(Under(Path.Combine(home, ".fonts")));
        }

        // fc-list's font files (Linux); empty when fontconfig is not there.
        static List<string> FontconfigFiles()
        {
            var files = new List<string>();
            try
            {
                var psi = new System.Diagnostics.ProcessStartInfo("fc-list", "-f \"%{file}\\n\"") { RedirectStandardOutput = true, UseShellExecute = false };
                using var p = System.Diagnostics.Process.Start(psi);
                string line;
                while ((line = p.StandardOutput.ReadLine()) != null) if (line.Length > 0) files.Add(line);
                p.WaitForExit(10000);
            }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException) { }
            return files;
        }

        // The faces of a font file from its table directories, 'name' and 'OS/2' tables only (the file is not read whole).
        // Faces without 'glyf' or 'CFF ' outlines (bitmap-only, CFF2) are left out.
        public static List<FaceInfo> Describe(string path)
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            byte[] Read(long at, int n)
            {
                var buf = new byte[n];
                fs.Position = at;
                fs.ReadExactly(buf, 0, n);
                return buf;
            }
            static int U16(byte[] b, int p) => (b[p] << 8) | b[p + 1];
            static uint U32(byte[] b, int p) => (uint)((b[p] << 24) | (b[p + 1] << 16) | (b[p + 2] << 8) | b[p + 3]);
            byte[] hdr = Read(0, 12);
            var dirs = new List<long>();
            if (System.Text.Encoding.ASCII.GetString(hdr, 0, 4) == "ttcf")
            {
                int n = (int)U32(hdr, 8);
                if (n <= 0 || n > 256) throw new InvalidDataException("bad collection");
                byte[] offs = Read(12, 4 * n);
                for (int i = 0; i < n; i++) dirs.Add(U32(offs, 4 * i));
            }
            else dirs.Add(0);
            var faces = new List<FaceInfo>();
            for (int face = 0; face < dirs.Count; face++)
            {
                byte[] d = Read(dirs[face], 12);
                int nt = U16(d, 4);
                if (nt > 200) throw new InvalidDataException("bad table count");
                byte[] recs = Read(dirs[face] + 12, 16 * nt);
                var t = new Dictionary<string, (uint Off, uint Len)>();
                for (int i = 0; i < nt; i++) t[System.Text.Encoding.ASCII.GetString(recs, 16 * i, 4)] = (U32(recs, 16 * i + 8), U32(recs, 16 * i + 12));
                if (!t.ContainsKey("name") || !t.ContainsKey("cmap") || !(t.ContainsKey("glyf") || t.ContainsKey("CFF "))) continue;
                int weight = 400;
                if (t.TryGetValue("OS/2", out var os2) && os2.Len >= 6) weight = U16(Read(os2.Off, 6), 4);
                byte[] nm = Read(t["name"].Off, (int)Math.Min(t["name"].Len, 1 << 20));
                int count = U16(nm, 2), strings = U16(nm, 4);
                var names = new List<string>();
                string full = null;
                foreach (int want in new[] { 1, 4, 16 })
                    for (int i = 0; i < count; i++)
                    {
                        int r = 6 + 12 * i, pid = U16(nm, r), eid = U16(nm, r + 2), id = U16(nm, r + 6), len = U16(nm, r + 8), off = strings + U16(nm, r + 10);
                        if (id != want || off + len > nm.Length) continue;
                        string v = pid == 3 || pid == 0 ? System.Text.Encoding.BigEndianUnicode.GetString(nm, off, len)
                            : pid == 1 && eid == 0 ? System.Text.Encoding.Latin1.GetString(nm, off, len) : null;
                        if (string.IsNullOrEmpty(v)) continue;
                        if (!names.Contains(v, StringComparer.OrdinalIgnoreCase)) names.Add(v);
                        // the English full name for the log (Windows English US, or Macintosh Roman)
                        if (id == 4 && (pid == 3 && U16(nm, r + 4) == 0x409 || pid == 1 && eid == 0) && full == null) full = v;
                    }
                if (names.Count > 0) faces.Add(new FaceInfo(path, face, names.ToArray(), full ?? names[0], weight));
            }
            return faces;
        }
    }
}
