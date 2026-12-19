// GFileManager->Copy as HP2's Game.exe does it (the save code's file copies: the thumbnail, the PA cache).

using System;
using System.Collections.Generic;
using System.IO;

namespace HP1.UEScript
{
    public static class UEFileManager
    {
        // Original: not exported: FFileManagerWindows::Copy [HP2 Game.exe 0x10909c90] (vtable slot +0x10 of the
        // FFileManagerWindows vtable at Game.exe 0x1093482c, after Delete 0x10909f00 at +0xc; thunk 0x10901145; Ghidra
        // left the body undecompiled, read from the disassembly):
        //   EvenIfReadOnly (arg4)  -> SetFileAttributes(Dest, 0)                                   (0x10909c99..0x10909d01)
        //   Progress (arg6) null   -> ok = CopyFile(Src, Dest, !ReplaceExisting) != 0              (0x10909d32..0x10909df6)
        //   ok && !Attributes      -> SetFileAttributes(Dest, 0)                                   (0x10909dff..0x10909e70)
        //   returns COPY_OK / COPY_MiscFail; every shipped caller ignores it (SetThumbnailForSaveSlot 0x103abe8e/0x103abf69,
        //   SavePersistentActorCache 0x10157b21, LoadPersistentActorCache 0x10158069 all pass (1, 1, 0, 0)).
        // So a read-only destination is overwritten, and CopyFile's carried-over source attributes (a read-only BMP from a
        // CD) are cleared again: the copy is never read-only. A failed copy is silent. SetFileAttributes(p, 0) is
        // FileAttributes.Normal (on Unix .NET maps it to the write bits); a missing Dest just fails that call.
        public static bool Copy(string dest, string src, bool replaceExisting = true, bool evenIfReadOnly = true, bool attributes = false)
        {
            if (evenIfReadOnly) ClearAttributes(dest);
            bool ok;
            try { File.Copy(src, dest, replaceExisting); ok = true; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { ok = false; }
            if (ok && !attributes) ClearAttributes(dest);
            return ok;
        }

        static void ClearAttributes(string path)
        {
            try { if (File.Exists(path)) File.SetAttributes(path, FileAttributes.Normal); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }

        // ── One file per name whatever its letter case (DECISIONS.md 2026-12-17, HP2 level-state file case). The original's
        // GFileManager is the Win32 file API: a name that differs only in case opens, replaces and copies over the same
        // directory entry. Shipped maps travel to one map under several spellings (Entryhall_hub / EntryHall_Hub), so on a
        // case-sensitive disk (Linux, the Deck's ext4) the port's save directory must fold case itself. Several variants
        // already on disk (an older port build wrote them): the most recently written is the one Windows' single file would
        // hold (author 2026-12-17, option a); a write keeps only the file it wrote.

        // The files in path's directory whose name equals path's name ignoring case, newest write first (ties: ordinal).
        public static List<string> CaseVariants(string path)
        {
            var found = new List<string>();
            string dir = Path.GetDirectoryName(path), leaf = Path.GetFileName(path);
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return found;
            foreach (string f in Directory.GetFiles(dir))
                if (string.Equals(Path.GetFileName(f), leaf, StringComparison.OrdinalIgnoreCase)) found.Add(f);
            found.Sort((a, b) =>
            {
                int t = File.GetLastWriteTimeUtc(b).CompareTo(File.GetLastWriteTimeUtc(a));
                return t != 0 ? t : string.CompareOrdinal(a, b);
            });
            return found;
        }

        // The read: the file a Win32 open of path reaches (the newest variant), or null.
        public static string FindFile(string path) => CaseVariants(path) is { Count: > 0 } v ? v[0] : null;

        // The write target: the existing entry (the newest variant) when there is one, else path itself.
        public static string WriteTarget(string path) => FindFile(path) ?? path;

        // After writing `written`: every other case variant of its name is deleted, so one file stays.
        public static void DropOtherCaseVariants(string written)
        {
            foreach (string f in CaseVariants(written))
                if (!string.Equals(f, written, StringComparison.Ordinal)) File.Delete(f);
        }

        // A directory listing (names) folded to one name per case-insensitive group: the newest file of each group.
        public static List<string> NewestPerName(string dir, IEnumerable<string> names)
        {
            var best = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var order = new List<string>();
            foreach (string n in names)
            {
                if (!best.TryGetValue(n, out string cur)) { best[n] = n; order.Add(n); continue; }
                DateTime tn = File.GetLastWriteTimeUtc(Path.Combine(dir, n)), tc = File.GetLastWriteTimeUtc(Path.Combine(dir, cur));
                if (tn > tc || (tn == tc && string.CompareOrdinal(n, cur) < 0)) best[n] = n;
            }
            return order.ConvertAll(k => best[k]);
        }
    }
}
