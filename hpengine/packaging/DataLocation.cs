// NOT ORIGINAL (issue #28, DECISIONS 2026-12-23 "Launcher: data folder and portable mode"): where the Launcher keeps
// everything it owns — the installed games, their saves, settings and logs, its own settings. ONE folder, the data root:
//
//   <root>/game            HP1's install (with Save/ and HPEngineData/)      <root>/hp1-dir.txt ... the chosen install folders
//   <root>/HP2Data, HP3Data  HP2's / HP3's install, saves, settings, logs    <root>/HPEngine.log  the console capture
//
// Every other path of the Launchers and of the engine's arguments (--root, --hp2-savedir, --hp3-data) is derived from the
// root, so this file is the single owner of "where the data lives". Three modes, resolved at every start (Resolve):
//
//   Portable  the file portable.txt is next to the Launcher: the root is PortableData/ next to it. Nothing is read from or
//             written to the user profile, and nothing absolute is stored, so the folder runs from any drive letter or mount.
//   Custom    <default root>/data-dir.txt holds an absolute path: that folder. It carries the marker .hpengine-data; when
//             the marker cannot be read (the drive is not connected) the answer is Problem "missing" and the Launcher asks —
//             it never creates an empty data folder somewhere else.
//   Default   the per-user folder (Windows %LOCALAPPDATA%\HPEngine, macOS ~/Library/Application Support/HPEngine, Linux
//             $XDG_DATA_HOME/HPEngine): what every install before 1.4.6 has; nothing is migrated or marked.
//
// Changing the location (Relocate): the target is checked (Check), the data is copied, every copy is read back and compared
// by SHA-256 with what was read from the source, the pointer is switched, and only then the old copy is removed — file by
// file from the list of what was copied, each only while it still has the size and time it was copied with. Links are
// recreated as links and never followed; nothing is ever deleted recursively. A failed or cancelled move removes only what
// it created in the target and leaves the old location in use. A move that was killed is settled at the next start (Recover)
// by its journal .hpengine-move, which lists every entry with its size and time before the entry gets its name: see Settle.
// MIRROR: launcher/Launcher.swift DataLocation.resolve / start (launcher/test_update.sh compares --data-location, --data-start).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;

namespace HPEngine.Packaging
{
    public enum DataMode { Default, Custom, Portable }

    // Problem: null, "missing" (Custom: the folder or its marker is not there; Root names it), "pointer" (Custom: the pointer
    // file is there but names no folder — unreadable, empty, not an absolute path; Root is the pointer file), "readonly"
    // (Portable: the folder next to the Launcher cannot be written).
    public sealed record DataResolved(DataMode Mode, string Root, string Problem);

    // Code: not_empty, read_only, no_space (detail "<needed>\t<free>"), inside_original, inside_app, nested, translocated, game_running, copy, verify, link, cancelled.
    public sealed class DataLocationException : Exception
    {
        public string Code { get; }
        public string Path { get; }
        public DataLocationException(string code, string path, string detail = null) : base(detail ?? code) { Code = code; Path = path; }
    }

    // Kind: "move" (the current data is copied there), "adopt" (the target already holds HPEngine data: it is used as it is,
    // the current data stays where it is), "empty" (nothing to move). Bytes: what a move copies; Free: on the target's drive.
    public sealed record DataPlan(DataMode Mode, string From, string To, string Kind, long Bytes, long Free);

    public static class DataLocation
    {
        public const string PortableMarker = "portable.txt", PortableDir = "PortableData", PointerFile = "data-dir.txt";
        public const string RootMarker = ".hpengine-data", Journal = ".hpengine-move", SubDir = "HPEngine";
        // A move's own names in its target: the file being copied (it gets its name only when it is complete), a journal that
        // was set aside (Settle), and the journal's first line.
        public const string Part = Journal + ".part", Stale = Journal + ".stale";
        const string JournalHead = "HPEngine move 2";
        // The install-folder pointers kept in the root ("Install location…"); a path inside the root is stored as "./<relative>".
        public static readonly string[] DirFiles = { "hp1-dir.txt", "hp2-dir.txt", "hp3-dir.txt" };
        const long Margin = 64L << 20;   // free space kept beyond the data's size

        static StringComparison PathCase => OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        static string Norm(string p) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(p));
        // a is b or below it
        public static bool Inside(string a, string b)
        {
            a = Norm(a); b = Norm(b);
            return a.Equals(b, PathCase) || a.StartsWith(b + Path.DirectorySeparatorChar, PathCase);
        }

        public static string PortableRoot(string launcherDir) => Path.Combine(launcherDir, PortableDir);

        // macOS App Translocation: a quarantined app opened where it was unpacked runs from a random read-only mount, so
        // "next to the Launcher" is not the folder the player sees.
        public static bool Translocated(string launcherDir) => launcherDir.Contains("/AppTranslocation/", StringComparison.Ordinal);

        public static DataResolved Resolve(string launcherDir, string defaultRoot)
        {
            if (File.Exists(Path.Combine(launcherDir, PortableMarker)))
            {
                string root = PortableRoot(launcherDir);
                return new DataResolved(DataMode.Portable, root, Writable(root) ? null : "readonly");
            }
            string pointer = Path.Combine(defaultRoot, PointerFile);
            if (!File.Exists(pointer)) return new DataResolved(DataMode.Default, defaultRoot, null);
            // A pointer that is there but names no folder (a power loss while it was written, no right to read it) is said,
            // with the file named: the default folder would look like an empty Launcher whose data vanished.
            string custom = Pointer(pointer);
            if (custom == null) return new DataResolved(DataMode.Custom, pointer, "pointer");
            return new DataResolved(DataMode.Custom, custom, File.Exists(Path.Combine(custom, RootMarker)) ? null : "missing");
        }

        // The Custom pointer's folder: an absolute path, else null (unreadable, empty, not absolute).
        static string Pointer(string file)
        {
            try { string p = File.ReadAllText(file).Trim(); return Path.IsPathRooted(p) ? p : null; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
        }

        // A pointer file's folder: absolute as written, "./<relative>" below the root; else the fallback.
        public static string ReadDir(string file, string root, string fallback)
        {
            try
            {
                string p = File.ReadAllText(file).Trim();
                if (p.StartsWith("./", StringComparison.Ordinal) && !p.Contains("..", StringComparison.Ordinal))
                    return Path.Combine(root, p[2..].Replace('/', Path.DirectorySeparatorChar));
                return Path.IsPathRooted(p) ? p : fallback;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return fallback; }
        }
        public static string DirText(string dir, string root) =>
            Inside(dir, root) && !Norm(dir).Equals(Norm(root), PathCase) ? "./" + Path.GetRelativePath(Norm(root), Norm(dir)).Replace('\\', '/') : dir;

        // The folder can be written: a probe file is created in it (the folder too, when missing) and removed. A missing
        // folder the probe created is removed again.
        public static bool Writable(string dir)
        {
            string made = null;
            try
            {
                for (string d = Norm(dir); d != null && !Directory.Exists(d); d = Path.GetDirectoryName(d)) made = d;
                Directory.CreateDirectory(dir);
                string probe = Path.Combine(dir, ".hpengine-probe-" + Guid.NewGuid().ToString("N")[..8]);
                using (File.Create(probe)) { }
                File.Delete(probe);
                return true;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
            finally { if (made != null) RemoveEmptyDirs(dir, made); }
        }
        static void RemoveEmptyDirs(string leaf, string top)
        {
            try
            {
                for (string d = Norm(leaf); d != null && Inside(d, top); d = Path.GetDirectoryName(d))
                {
                    if (!Directory.Exists(d)) continue;
                    if (Directory.EnumerateFileSystemEntries(d).Any()) return;
                    Directory.Delete(d, false);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }

        static bool IsLink(FileSystemInfo i) => i.LinkTarget != null || (i.Attributes & FileAttributes.ReparsePoint) != 0;
        // The files of a root that are never data — what a file manager drops into any folder it showed, and the data
        // folder's own bookkeeping. ONE list for "the folder is empty" (Empty) and "what a move copies" (Entries): a file
        // that does not count is not copied either, so it can never be the reason a move fails.
        static readonly string[] Junk = { ".DS_Store", "desktop.ini", "Thumbs.db" };
        static bool NotData(string name) => Junk.Contains(name) || name is PointerFile or Journal or Part or Stale;
        // The folder holds nothing but the files that are never data and `leftover`: the top-level entries an interrupted
        // move left there, which the next change removes first (Settle).
        static bool Empty(string dir, HashSet<string> leftover) => !Directory.Exists(dir)
            || !Directory.EnumerateFileSystemEntries(dir).Select(Path.GetFileName).Any(n => !NotData(n) && !leftover.Contains(n));
        static bool Marked(string dir) => File.Exists(Path.Combine(dir, RootMarker));

        public static long FreeBytes(string dir)
        {
            string d = Norm(dir);
            while (d != null && !Directory.Exists(d)) d = Path.GetDirectoryName(d);
            return d == null ? 0 : new DriveInfo(d).AvailableFreeSpace;
        }

        // The entries a move copies, relative to the root, parents first: directories, files and links (a link is one
        // entry, never entered). Not the root's files that are never data (NotData), the marker, nor the mods' working copies
        // (HPEngineData/modroot: links into the install, rebuilt at every start of the game — ModOverlay.Prepare).
        public static List<(string Rel, char Kind, long Size)> Entries(string root)
        {
            var list = new List<(string, char, long)>();
            if (!Directory.Exists(root)) return list;
            void Walk(DirectoryInfo dir, string rel)
            {
                foreach (var e in dir.EnumerateFileSystemInfos().OrderBy(e => e.Name, StringComparer.Ordinal))
                {
                    string r = rel.Length == 0 ? e.Name : rel + "/" + e.Name;
                    if (rel.Length == 0 && (e.Name == RootMarker || NotData(e.Name))) continue;
                    if (IsLink(e)) { list.Add((r, 'l', 0)); continue; }
                    if (e is DirectoryInfo d)
                    {
                        if (IsWorkCopy(d)) continue;
                        list.Add((r, 'd', 0)); Walk(d, r);
                    }
                    else list.Add((r, 'f', ((FileInfo)e).Length));
                }
            }
            Walk(new DirectoryInfo(root), "");
            return list;
        }
        static bool IsWorkCopy(DirectoryInfo d) => d.Name == "modroot" && d.Parent?.Name == InstallRoot.DataDirName;

        // Where `mode` puts the data and what changing to it does; throws DataLocationException (see its codes) when the
        // target cannot be used. target: the folder the player chose (Custom only). originals: the player's own game
        // folders the Launcher knows (never written). A chosen folder that already holds other files gets the subfolder
        // HPEngine, as an installer would. free: a test hook (the free bytes of a folder's drive).
        public static DataPlan Check(DataResolved current, string launcherDir, string defaultRoot, DataMode mode, string target,
            IEnumerable<string> originals = null, Func<string, long> free = null)
        {
            string to = mode == DataMode.Default ? defaultRoot : mode == DataMode.Portable ? PortableRoot(launcherDir) : Norm(target);
            if (mode == DataMode.Custom && current.Problem == null && (Inside(to, current.Root) || Inside(current.Root, to))) throw new DataLocationException("nested", to);
            // What an interrupted move left in a folder does not count: the change removes it first (Relocate: Settle).
            HashSet<string> Left(string d) => Leftover(d, current.Problem == null && Norm(d).Equals(Norm(current.Root), PathCase));
            bool Marked(string d) => DataLocation.Marked(d) && !Left(d).Contains(RootMarker);
            bool Empty(string d) => DataLocation.Empty(d, Left(d));
            if (mode == DataMode.Custom && !Marked(to) && !Empty(to)) to = Path.Combine(to, SubDir);
            string from = current.Root;
            bool same = from != null && Norm(from).Equals(Norm(to), PathCase);
            if (!same && from != null && current.Problem == null && (Inside(to, from) || Inside(from, to))) throw new DataLocationException("nested", to);
            if (mode == DataMode.Portable && Translocated(launcherDir)) throw new DataLocationException("translocated", to);
            if (mode != DataMode.Default)
            {
                if (to.Replace('\\', '/').Contains(".app/", StringComparison.OrdinalIgnoreCase) || to.EndsWith(".app", StringComparison.OrdinalIgnoreCase)
                    || (mode == DataMode.Custom && Inside(to, Path.Combine(launcherDir, "HPEngine"))))
                    throw new DataLocationException("inside_app", to);
                foreach (string o in originals ?? Array.Empty<string>())
                    if (!string.IsNullOrEmpty(o) && Inside(to, o)) throw new DataLocationException("inside_original", to, o);
                for (string d = Norm(to); d != null; d = Path.GetDirectoryName(d))   // any game folder above: the player's or ours
                    if (Directory.Exists(d) && InstallRoot.Missing(d) is null) throw new DataLocationException("inside_original", to, d);
                if (mode == DataMode.Custom && !Marked(to) && !Empty(to)) throw new DataLocationException("not_empty", to);
            }
            if (!Writable(to)) throw new DataLocationException("read_only", to);
            long freeBytes = (free ?? FreeBytes)(to);
            bool adopt = !same && (Marked(to) || (mode != DataMode.Custom && !Empty(to)));
            bool nothing = same || current.Problem != null || Entries(from).Count == 0;
            if (adopt || nothing) return new DataPlan(mode, from, to, adopt ? "adopt" : "empty", 0, freeBytes);
            if (GameRunning(from)) throw new DataLocationException("game_running", from);
            long bytes = Entries(from).Sum(e => e.Size);
            if (bytes + Margin > freeBytes) throw new DataLocationException("no_space", to, $"{bytes + Margin}\t{freeBytes}");
            return new DataPlan(mode, from, to, "move", bytes, freeBytes);
        }

        // Carries the plan out. move: false leaves the current data where it is and starts with what the target holds
        // (nothing, or the data adopted). progress(step, done, total): "copy" / "verify" in bytes, then "switch", "clean".
        // Returns the old entries that could not be removed (changed since the copy, or in use), for the log; the new
        // location is in use whatever it lists. step: a test hook, called with "copied <rel>", "switch", "switched", "clean".
        public static List<string> Relocate(DataPlan plan, string launcherDir, string defaultRoot, bool move = true,
            Action<string, long, long> progress = null, CancellationToken cancel = default, Action<string> step = null)
        {
            bool copy = move && plan.Kind == "move";
            List<(string Rel, char Kind, long Size, DateTime Time)> copied = null;
            var made = new List<MoveEntry>();
            if (!Norm(plan.From).Equals(Norm(plan.To), PathCase))
                try { Settle(plan.To, false, plan.Mode, defaultRoot); }   // what an interrupted move left there, before the folder is used
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new DataLocationException("copy", plan.To, e.Message); }
            if (copy) copied = Copy(plan.From, plan.To, plan.Bytes, plan.Mode != DataMode.Default, made, progress, cancel, step);
            try
            {
                cancel.ThrowIfCancellationRequested();
                progress?.Invoke("switch", 0, 0); step?.Invoke("switch");
                if (!copy && plan.Mode != DataMode.Default)
                {
                    Directory.CreateDirectory(plan.To);
                    if (!Marked(plan.To)) File.WriteAllText(Path.Combine(plan.To, RootMarker), MarkerText);
                }
                Switch(plan.Mode, plan.To, launcherDir, defaultRoot);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or OperationCanceledException)
            {
                if (copy) Rollback(plan.To, made);
                if (e is OperationCanceledException) throw new DataLocationException("cancelled", plan.To);
                throw new DataLocationException("copy", plan.To, e.Message);
            }
            step?.Invoke("switched");
            var left = new List<string>();
            if (!copy) return left;
            // The move has happened: the new folder is in use. What follows is tidying and never reports a failed move: an
            // old entry that could not be removed is listed; a journal that could not be removed, or a clean that stopped,
            // is finished at the next start (Recover: the journal is there until the old copy is gone).
            try
            {
                progress?.Invoke("clean", 0, 0); step?.Invoke("clean");
                left = RemoveOld(plan.From, copied, plan.Mode == DataMode.Portable || !Norm(plan.From).Equals(Norm(defaultRoot), PathCase));
                File.Delete(Path.Combine(plan.To, Journal));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            return left;
        }
        const string MarkerText = "HPEngine data folder (games, saves, settings). Do not delete this file.\n";

        // The pointer of each mode; Portable's marker is written last and removed first, so an interruption never leaves a
        // marker without its folder. Leaving Default for Portable takes the Custom pointer out of the profile too.
        static void Switch(DataMode mode, string to, string launcherDir, string defaultRoot)
        {
            string portable = Path.Combine(launcherDir, PortableMarker), pointer = Path.Combine(defaultRoot, PointerFile);
            if (mode == DataMode.Portable)
            {
                File.WriteAllText(portable, "HPEngine portable mode: games, saves and settings are kept in the PortableData folder next to this file.\nDelete this file to go back to the per-user folder.\n");
                // the Custom pointer of this user, if any, is no longer read (Resolve looks at portable.txt first); it is removed
                // so that nothing of HPEngine's stays in the profile
                // (and the per-user folder itself once it is empty)
                try { File.Delete(pointer); if (Directory.Exists(defaultRoot) && !Directory.EnumerateFileSystemEntries(defaultRoot).Any()) Directory.Delete(defaultRoot, false); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
                return;
            }
            if (mode == DataMode.Custom)
            {
                Directory.CreateDirectory(defaultRoot);
                string tmp = pointer + ".new";
                // on the disk before it takes the pointer's name: a power loss leaves the old pointer or the new one, never an empty file
                using (var f = new FileStream(tmp, FileMode.Create, FileAccess.Write)) { f.Write(System.Text.Encoding.UTF8.GetBytes(Norm(to) + "\n")); f.Flush(true); }
                File.Move(tmp, pointer, true);
            }
            else File.Delete(pointer);
            File.Delete(portable);
        }

        // A game is running from the folder — whoever started it (this Launcher, another one, the player from the folder).
        // The game holds its run journal (HPEngineProgram.StartRunLog: <game data>/logs/run_<time>.log) open for writing
        // until it exits, so the journal cannot be opened alone: a sharing violation on Windows, the runtime's advisory
        // lock elsewhere. Not known this way: a game on a network drive (the runtime takes no lock there) and a game
        // started with its console only (no journal); for those a source that changes during the copy still stops the
        // move at the read-back check.
        public static bool GameRunning(string root)
        {
            foreach (var (rel, kind, _) in Entries(root))
            {
                string name = Path.GetFileName(rel);
                if (kind != 'f' || !name.StartsWith("run_", StringComparison.Ordinal) || !name.EndsWith(".log", StringComparison.Ordinal) || !rel.EndsWith("/logs/" + name, StringComparison.Ordinal)) continue;
                try { using (new FileStream(Path.Combine(root, rel), FileMode.Open, FileAccess.Read, FileShare.None)) { } }
                catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException or UnauthorizedAccessException) { }
                catch (IOException) { return true; }
            }
            return false;
        }

        // marker: the root marker is this move's last entry (a chosen or portable folder). made: every entry this run
        // journaled, for the caller's rollback when the switch fails.
        static List<(string, char, long, DateTime)> Copy(string from, string to, long total, bool marker, List<MoveEntry> made,
            Action<string, long, long> progress, CancellationToken cancel, Action<string> step)
        {
            if (GameRunning(from)) throw new DataLocationException("game_running", from);
            var done = new List<(string Rel, char Kind, long Size, DateTime Time)>();
            var hashes = new List<byte[]>();
            try
            {
                Directory.CreateDirectory(to);
                string part = Path.Combine(to, Part);
                File.Delete(part);
                using (var file = new FileStream(Path.Combine(to, Journal), FileMode.Create, FileAccess.Write))
                {
                    // One line per entry, on the disk BEFORE the entry gets its name in the target.
                    void Line(string l) { file.Write(System.Text.Encoding.UTF8.GetBytes(l + "\n")); file.Flush(true); }
                    void Note(char kind, long size, long sourceTime, long time, string rel)
                    {
                        made.Add(new MoveEntry(kind, size, sourceTime, time, rel));
                        Line($"{kind}\t{size}\t{sourceTime}\t{time}\t{rel}");
                    }
                    // The complete file `part` becomes <to>/<rel>; without replace a file that is already there stops the move.
                    void Place(string rel, long sourceTime, bool replace)
                    {
                        var p = new FileInfo(part);
                        Note('f', p.Length, sourceTime, p.LastWriteTimeUtc.Ticks, rel);
                        File.Move(part, Path.Combine(to, rel), replace);
                    }
                    Line(JournalHead + "\t" + Norm(from));
                    long bytes = 0;
                    var buffer = new byte[1 << 20];
                    foreach (var (rel, kind, size) in Entries(from))
                    {
                        cancel.ThrowIfCancellationRequested();
                        string src = Path.Combine(from, rel), dst = Path.Combine(to, rel);
                        if (kind == 'd') { Note('d', 0, 0, 0, rel); Directory.CreateDirectory(dst); done.Add((rel, kind, 0, default)); hashes.Add(null); continue; }
                        if (kind == 'l')
                        {
                            FileSystemInfo link = Directory.Exists(src) ? new DirectoryInfo(src) : new FileInfo(src);
                            Note('l', 0, 0, 0, rel);
                            try { if (link is DirectoryInfo) Directory.CreateSymbolicLink(dst, link.LinkTarget); else File.CreateSymbolicLink(dst, link.LinkTarget); }
                            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { throw new DataLocationException("link", dst, e.Message); }
                            done.Add((rel, kind, 0, default)); hashes.Add(null); continue;
                        }
                        var time = File.GetLastWriteTimeUtc(src);
                        using (var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
                        {
                            using (var i = File.OpenRead(src))
                            using (var o = new FileStream(part, FileMode.Create, FileAccess.Write))
                            {
                                int n;
                                while ((n = i.Read(buffer, 0, buffer.Length)) > 0)
                                {
                                    cancel.ThrowIfCancellationRequested();
                                    o.Write(buffer, 0, n); sha.AppendData(buffer, 0, n);
                                    bytes += n; progress?.Invoke("copy", bytes, total);
                                }
                                o.Flush(true);
                            }
                            hashes.Add(sha.GetHashAndReset());
                        }
                        File.SetLastWriteTimeUtc(part, time);
                        if (!OperatingSystem.IsWindows())
                            try { File.SetUnixFileMode(part, File.GetUnixFileMode(src) | UnixFileMode.UserWrite); }
                            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }   // a drive without Unix modes (exFAT)
                        Place(rel, time.Ticks, false);
                        done.Add((rel, kind, size, time));
                        step?.Invoke("copied " + rel);
                    }
                    // Every copy read back from the target and compared with what was read from the source.
                    long checkedBytes = 0;
                    for (int k = 0; k < done.Count; k++)
                    {
                        if (done[k].Kind != 'f') continue;
                        cancel.ThrowIfCancellationRequested();
                        string dst = Path.Combine(to, done[k].Rel);
                        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                        long length = 0;
                        using (var i = File.OpenRead(dst))
                        {
                            int n;
                            while ((n = i.Read(buffer, 0, buffer.Length)) > 0)
                            {
                                cancel.ThrowIfCancellationRequested();
                                sha.AppendData(buffer, 0, n); length += n; checkedBytes += n; progress?.Invoke("verify", checkedBytes, total);
                            }
                        }
                        var src = new FileInfo(Path.Combine(from, done[k].Rel));
                        if (length != done[k].Size || !sha.GetHashAndReset().AsSpan().SequenceEqual(hashes[k]) || !src.Exists || src.Length != done[k].Size || src.LastWriteTimeUtc != done[k].Time)
                            throw new DataLocationException("verify", dst);
                    }
                    // An install folder the player chose inside the old root moved with it: its pointer in the new root names it relative.
                    foreach (string name in DirFiles)
                    {
                        string f = Path.Combine(to, name);
                        if (!File.Exists(f)) continue;
                        string dir = ReadDir(f, from, null);
                        if (dir == null || !Inside(dir, from)) continue;
                        File.WriteAllText(part, DirText(Path.Combine(to, Path.GetRelativePath(Norm(from), Norm(dir))), to));
                        Place(name, 0, true);
                    }
                    if (marker) { File.WriteAllText(part, MarkerText); Place(RootMarker, 0, false); }
                    Line("copied");
                }
                return done;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or OperationCanceledException or DataLocationException)
            {
                Rollback(to, made);
                if (e is DataLocationException) throw;
                if (e is OperationCanceledException) throw new DataLocationException("cancelled", to);
                throw new DataLocationException("copy", to, e.Message);
            }
        }

        // ── The journal of a move, in its target. Line 1: "HPEngine move 2\t<the folder copied from>". Then one line per
        // entry, written and flushed before the entry gets its name there: "<d|l|f>\t<size>\t<the source's time>\t<the
        // copy's time>\t<relative path>" (times in ticks; a file rewritten in the target — an install pointer, the marker —
        // has the source's time 0 and may be listed twice). "copied": everything was copied and compared, only the switch
        // of the pointer and the removal of the old copy remain.
        public sealed record MoveEntry(char Kind, long Size, long SourceTime, long Time, string Rel);
        sealed record MoveJournal(string From, List<MoveEntry> Entries, bool Copied);

        // null: unreadable, or not this format. A last line without its line end was torn by the kill: its entry never
        // got its name.
        static MoveJournal ReadJournal(string dir)
        {
            string text;
            try { text = File.ReadAllText(Path.Combine(dir, Journal)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
            var lines = text.Split('\n');
            int n = lines.Length - 1;
            if (n < 1 || !lines[0].StartsWith(JournalHead + "\t", StringComparison.Ordinal)) return null;
            var entries = new List<MoveEntry>(); bool copied = false;
            for (int i = 1; i < n; i++)
            {
                if (copied) return null;
                if (lines[i] == "copied") { copied = true; continue; }
                var f = lines[i].Split('\t', 5);
                if (f.Length != 5 || f[0] is not ("d" or "l" or "f") || !long.TryParse(f[1], out long size) || !long.TryParse(f[2], out long sourceTime) || !long.TryParse(f[3], out long time)
                    || f[4].Length == 0 || f[4].Contains("..", StringComparison.Ordinal) || Path.IsPathRooted(f[4])) return null;
                entries.Add(new MoveEntry(f[0][0], size, sourceTime, time, f[4]));
            }
            return new MoveJournal(lines[0][(JournalHead.Length + 1)..], entries, copied);
        }

        // Every listed entry that is in the folder is still what the move made: a folder, a link, a file with the size and
        // time one of its lines names. And the folder was not a data folder before the move (a marker the journal does not list).
        static bool Matches(string dir, MoveJournal j)
        {
            foreach (var g in j.Entries.GroupBy(e => e.Rel))
            {
                string p = Path.Combine(dir, g.Key);
                FileSystemInfo i = Directory.Exists(p) ? new DirectoryInfo(p) : new FileInfo(p);
                if (!i.Exists && i.LinkTarget == null) continue;
                bool link = IsLink(i);
                if (!g.Any(e => e.Kind == 'l' ? link : !link && (e.Kind == 'd' ? i is DirectoryInfo : i is FileInfo f && f.Length == e.Size && f.LastWriteTimeUtc.Ticks == e.Time))) return false;
            }
            return !Marked(dir) || j.Entries.Any(e => e.Rel == RootMarker);
        }
        // The files a move copied, as the source had them (not the ones it wrote itself in the target).
        static List<(string Rel, char Kind, long Size, DateTime Time)> Sources(MoveJournal j) =>
            j.Entries.Where(e => e.Kind != 'f' || e.SourceTime != 0).GroupBy(e => e.Rel).Select(g => g.First())
                .Select(e => (e.Rel, e.Kind, e.Size, new DateTime(e.SourceTime, DateTimeKind.Utc))).ToList();
        static bool SourceHolds(MoveJournal j) => Sources(j).Where(e => e.Kind == 'f').All(e =>
        {
            var f = new FileInfo(Path.Combine(j.From, e.Rel));
            return f.Exists && f.Length == e.Size && f.LastWriteTimeUtc == e.Time;
        });

        // What to do with the journal an EARLIER run left in a folder. The rule (review L2): such a journal never drives a
        // delete unless the folder still is exactly what that move made.
        //   Stale     unreadable, another format, or an entry in the folder differs from its line (the folder was used
        //             since); or the folder is in use and the copy was not complete (the player pointed the Launcher at it
        //             by hand); or the copy was complete, never switched to, and the source no longer holds every file as
        //             copied (this may be the only copy). Set aside as .hpengine-move.stale; nothing is deleted.
        //   Finish    the folder is in use and the copy was complete: the move was killed after the switch. The removal of
        //             the old copy is finished by the journal's list (each old file only with the size and time it was
        //             copied with), then the journal goes.
        //   Rollback  the folder is not in use: the move never switched. Its entries are removed; the source is complete.
        enum Settled { None, Finish, Rollback, Stale }
        static (MoveJournal Journal, Settled What) Decide(string dir, bool inUse)
        {
            if (!File.Exists(Path.Combine(dir, Journal))) return (null, Settled.None);
            var j = ReadJournal(dir);
            if (j == null || !Matches(dir, j)) return (j, Settled.Stale);
            if (inUse) return (j, j.Copied ? Settled.Finish : Settled.Stale);
            return (j, !j.Copied || SourceHolds(j) ? Settled.Rollback : Settled.Stale);
        }
        // The top-level names a rollback of the folder's journal removes.
        static HashSet<string> Leftover(string dir, bool inUse)
        {
            var (j, what) = Decide(dir, inUse);
            return what == Settled.Rollback ? j.Entries.Select(e => e.Rel.Split('/')[0]).ToHashSet() : new HashSet<string>();
        }

        // Carries Decide out, once: afterwards the folder has no journal. mode: the mode in use (Finish: whether the old
        // root itself goes when empty). log: what was done, for the Launcher's console.
        public static void Settle(string dir, bool inUse, DataMode mode, string defaultRoot, List<string> log = null)
        {
            var (j, what) = Decide(dir, inUse);
            string journal = Path.Combine(dir, Journal);
            if (what == Settled.None) return;
            if (what == Settled.Stale)
            {
                string aside = Path.Combine(dir, Stale);
                File.Move(journal, aside, true);
                File.AppendAllText(aside, $"# set aside {DateTime.UtcNow:u}: the folder is not what this journal's move left; nothing was deleted\n");
                log?.Add($"[Data] the move journal in {dir} does not match the folder: set aside as {Stale}, nothing deleted");
            }
            else if (what == Settled.Rollback)
            {
                Rollback(dir, j.Entries);
                log?.Add($"[Data] an interrupted move from {j.From} to {dir} was rolled back: {j.Entries.Count} journal entries; the data is in {j.From}");
            }
            else
            {
                int left = -1;
                if (Directory.Exists(j.From) && !Norm(j.From).Equals(Norm(dir), PathCase))
                    left = RemoveOld(j.From, Sources(j), mode == DataMode.Portable || !Norm(j.From).Equals(Norm(defaultRoot), PathCase)).Count;
                File.Delete(journal);
                log?.Add($"[Data] an interrupted move from {j.From} to {dir} was finished: " + (left < 0 ? "the old folder is not available and was left as it is" : $"{left} old entries could not be removed"));
            }
        }

        // At every start of the Launcher, before the data folder is used: the journals of interrupted moves in the folders
        // the Launcher knows — the one in use, the per-user folder, the portable folder — are settled (a journal in any
        // other folder is settled when that folder is next chosen: Check counts it, Relocate carries it out). Returns the
        // lines for the console. Never throws: a folder that cannot be settled now is said and tried at the next start.
        public static List<string> Recover(string launcherDir, string defaultRoot)
        {
            var log = new List<string>();
            var current = Resolve(launcherDir, defaultRoot);
            string inUse = current.Problem == null ? Norm(current.Root) : null;
            var dirs = new List<string>();
            foreach (string d in new[] { inUse, Norm(defaultRoot), Norm(PortableRoot(launcherDir)) })
                if (d != null && !dirs.Contains(d, StringComparer.FromComparison(PathCase)) && (current.Problem == null || !d.Equals(Norm(current.Root), PathCase))) dirs.Add(d);
            foreach (string d in dirs)
                try { Settle(d, d == inUse, current.Mode, defaultRoot, log); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { log.Add($"[Data] the move journal in {d} could not be settled: {e.Message}"); }
            return log;
        }

        // Removes what a move created in `to`: the listed files and links, then the listed folders that are empty, then the
        // file being copied, the journal and the folder itself when nothing else is in it. A link is removed as a link.
        // Nothing that is not listed is touched. The caller knows the entries are this move's: its own run's list, or a
        // journal that Matches.
        static void Rollback(string to, IEnumerable<MoveEntry> entries)
        {
            if (!Directory.Exists(to)) return;
            var rels = entries.Select(e => e.Rel).Distinct().ToList();
            foreach (string rel in rels) RemoveEntry(Path.Combine(to, rel), false);
            foreach (string rel in rels.OrderByDescending(r => r.Length)) RemoveEntry(Path.Combine(to, rel), true);
            RemoveEntry(Path.Combine(to, Part), false); RemoveEntry(Path.Combine(to, Journal), false);
            try { if (!Directory.EnumerateFileSystemEntries(to).Any()) Directory.Delete(to, false); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        // One entry, never recursive: a link (to a file or a folder) or a file; dirs: an EMPTY real folder only.
        static bool RemoveEntry(string path, bool dirs)
        {
            try
            {
                FileSystemInfo i = Directory.Exists(path) ? new DirectoryInfo(path) : new FileInfo(path);
                if (!i.Exists && i.LinkTarget == null) return true;
                if (IsLink(i)) { if (!dirs) i.Delete(); return true; }
                if (i is DirectoryInfo d) { if (dirs && !d.EnumerateFileSystemInfos().Any()) d.Delete(false); return !d.Exists || !dirs; }
                if (dirs) return true;
                InstallRoot.MakeWritable(path); File.Delete(path);
                return true;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
        }

        // The old copy, after the switch: each copied file only while it still has the size and time it was copied with,
        // each link, then the folders that became empty; the mods' working copies (links into the old install) with them.
        // removeRoot: the old root itself when empty (not the default folder that holds the Custom pointer). The marker goes
        // FIRST: a clean that is interrupted leaves a folder that no longer says "HPEngine data" (and Recover finishes it).
        static List<string> RemoveOld(string from, List<(string Rel, char Kind, long Size, DateTime Time)> copied, bool removeRoot)
        {
            var left = new List<string>();
            RemoveEntry(Path.Combine(from, RootMarker), false);
            foreach (var d in WorkCopies(from)) GameLinks(d);
            foreach (var (rel, kind, size, time) in copied)
            {
                string p = Path.Combine(from, rel);
                if (kind == 'd') continue;
                if (kind == 'f') { var f = new FileInfo(p); if (f.Exists && (f.Length != size || f.LastWriteTimeUtc != time)) { left.Add(rel); continue; } }
                if (!RemoveEntry(p, false)) left.Add(rel);
            }
            foreach (var (rel, kind, _, _) in copied.Where(c => c.Kind == 'd').OrderByDescending(c => c.Rel.Length))
                if (!RemoveEntry(Path.Combine(from, rel), true)) left.Add(rel);
            if (removeRoot) foreach (string name in Junk) RemoveEntry(Path.Combine(from, name), false);
            if (removeRoot) RemoveEntry(from, true);
            return left;
        }
        static IEnumerable<string> WorkCopies(string root)
        {
            if (!Directory.Exists(root)) yield break;
            foreach (string g in new[] { "game", "HP2Data", "HP3Data" })
            {
                string w = Path.Combine(root, g, InstallRoot.DataDirName, "modroot");
                if (Directory.Exists(w) && !IsLink(new DirectoryInfo(w))) yield return w;
            }
        }
        // A working copy holds only what ModOverlay.Prepare made: links (hard links or copies on Windows) and folders.
        static void GameLinks(string work)
        {
            foreach (var e in new DirectoryInfo(work).EnumerateFileSystemInfos().ToList())
            {
                if (!IsLink(e) && e is DirectoryInfo d) GameLinks(d.FullName);
                else RemoveEntry(e.FullName, false);
            }
            RemoveEntry(work, true);
        }
    }
}
