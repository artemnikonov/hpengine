// The data-folder move, review of release candidate 1.5.0 (area 4, D4.1-D4.5 and D4.7; DECISIONS 2026-12-25 "Data move:
// what a killed or disturbed move leaves"). Rule for everything here: a file is deleted or replaced only when the move's
// journal proves the move wrote it; otherwise both stay and it is said. Every folder is under a temporary directory; the
// FAT cases use times rounded by hand and, on macOS, a FAT disk image made and detached here (hdiutil, no privileges).
using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using HPEngine.Launcher;
using HPEngine.Packaging;

static partial class T
{
    static string DebtData(string dir) => string.Join("|", Tree(dir).Split('|').Where(l => !l.StartsWith(".hpengine-") && !l.StartsWith(DataLocation.PointerFile)));
    static string DebtNames(string dir) => !Directory.Exists(dir) ? "(none)" : string.Join("|", Directory.EnumerateFileSystemEntries(dir).Select(Path.GetFileName).OrderBy(x => x, StringComparer.Ordinal));
    static string DebtCode(Action a) { try { a(); return "ok"; } catch (DataLocationException e) { return e.Code; } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return "threw " + e.GetType().Name; } }
    static bool DebtKilled(Action a) { try { a(); return false; } catch (Kill) { return true; } }
    static (DataResolved R, List<string> Log) DebtStart(string s, string p) { var log = DataLocation.Recover(s, p); return (DataLocation.Resolve(s, p), log); }
    static DataPlan DebtPlan(string s, string p, DataMode m, string target) => DataLocation.Check(DataLocation.Resolve(s, p), s, p, m, target);
    // What a FAT drive shows after it was taken out and put back across a clock change: every file's time in 2-second
    // steps and one hour off.
    static void FatTimes(string dir, bool hour = true)
    {
        foreach (string f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
        {
            if (Path.GetFileName(f).StartsWith(".hpengine-move")) continue;
            long t = File.GetLastWriteTimeUtc(f).Ticks;
            File.SetLastWriteTimeUtc(f, new DateTime(t - t % (2 * TimeSpan.TicksPerSecond), DateTimeKind.Utc).AddHours(hour ? 1 : 0));
        }
    }
    // What macOS leaves on a drive without extended attributes: a "._<name>" file next to every entry.
    static void Sidecars(string dir)
    {
        foreach (string e in Directory.EnumerateFileSystemEntries(dir, "*", SearchOption.AllDirectories).ToList())
            if (!Path.GetFileName(e).StartsWith("._")) File.WriteAllText(Path.Combine(Path.GetDirectoryName(e), "._" + Path.GetFileName(e)), "Mac OS X        ");
    }
    static string NoSidecars(string tree) => string.Join("|", tree.Split('|').Where(l => !l.StartsWith("._") && !l.Contains("/._")));
    static string Run(string exe, params string[] args)
    {
        var i = new ProcessStartInfo(exe) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (string a in args) i.ArgumentList.Add(a);
        try { using var p = Process.Start(i); string o = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd(); p.WaitForExit(); return p.ExitCode == 0 ? o : null; }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { return null; }
    }

    static void DataDebtCases()
    {
        var tmp = Path.Combine(Path.GetTempPath(), "hp1-datadebt-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            (string P, string S, string C) Case(string name)
            {
                string d = Path.Combine(tmp, name); Directory.CreateDirectory(Path.Combine(d, "stick")); Directory.CreateDirectory(Path.Combine(d, "disk"));
                return (Path.Combine(d, "profile", "HPEngine"), Path.Combine(d, "stick"), Path.Combine(d, "disk", "Data"));
            }

            // ── D4.3: a drive that keeps file times in 2-second steps and as local time (FAT, exFAT)
            {
                // the rule itself
                string f = Path.Combine(tmp, "same.bin"); Directory.CreateDirectory(tmp); File.WriteAllText(f, "contents");
                var at = new DateTime(2026, 12, 24, 10, 0, 1, DateTimeKind.Utc).AddTicks(1234567); File.SetLastWriteTimeUtc(f, at);
                string hash = Sha(f), wrong = new string('0', 64);
                long sec = TimeSpan.TicksPerSecond;
                Eq("same file: size and time", (true, false), (DataLocation.SameFile(f, 8, at.Ticks, wrong, false), DataLocation.SameFile(f, 9, at.Ticks, hash, false)));
                Eq("same file: another time, the contents decide", (true, false, true, false),
                    (DataLocation.SameFile(f, 8, at.Ticks + 3600 * sec, hash, false), DataLocation.SameFile(f, 8, at.Ticks + sec, wrong, false),
                     DataLocation.SameFile(f, 8, at.Ticks + sec, hash, true), DataLocation.SameFile(f, 8, at.Ticks + sec, wrong, true)));
                Eq("same file: a line without a hash (1.5.0) has the drive's 2 seconds only", (true, false, false),
                    (DataLocation.SameFile(f, 8, at.Ticks - sec, null, true), DataLocation.SameFile(f, 8, at.Ticks - 2 * sec, null, true), DataLocation.SameFile(f, 8, at.Ticks - sec, null, false)));
                using (var big = new FileStream(f, FileMode.Create)) big.SetLength(DataLocation.SmallFile + 1);
                File.SetLastWriteTimeUtc(f, at);
                string bigHash = Sha(f);
                Eq("same file: a large one within the drive's 2 seconds is not read; beyond them the contents decide", (true, false, true, false),
                    (DataLocation.SameFile(f, DataLocation.SmallFile + 1, at.Ticks + sec, wrong, true), DataLocation.SameFile(f, DataLocation.SmallFile + 1, at.Ticks + sec, wrong, false),
                     DataLocation.SameFile(f, DataLocation.SmallFile + 1, at.Ticks + 3600 * sec, bigHash, true), DataLocation.SameFile(f, DataLocation.SmallFile + 1, at.Ticks + 3600 * sec, wrong, true)));
                File.Delete(f);
                Check("same file: the temporary folder's drive is not taken for FAT", !DataLocation.Coarse(tmp));

                // a move into the portable folder killed mid-copy; the stick's times then read differently: rolled back all the same
                var (p, s, c) = Case("fat-copy"); Fill(p); string data = DebtData(p);
                string pd = Path.Combine(s, "PortableData");
                Check("fat: killed mid-copy", DebtKilled(() => DataLocation.Relocate(DebtPlan(s, p, DataMode.Portable, null), s, p, step: x => { if (x == "copied game/System/HP.u") throw new Kill(); })));
                FatTimes(pd); Sidecars(pd);
                var st = DebtStart(s, p);
                Eq("fat: the half copy is rolled back by its list, the old folder in use and whole", (DataMode.Default, data, false, true), (st.R.Mode, DebtData(p), Directory.Exists(pd), st.Log.Count == 1 && st.Log[0].Contains("rolled back")));
                Eq("fat: the move then goes through", ("ok", DataMode.Portable, string.Join("|", data.Split('|'))), (DebtCode(() => DataLocation.Relocate(DebtPlan(s, p, DataMode.Portable, null), s, p)), DebtStart(s, p).R.Mode, DebtData(pd)));

                // back from the stick, killed after the switch; the stick's times read differently: the old copy is removed
                Check("fat: killed after the switch", DebtKilled(() => DataLocation.Relocate(DebtPlan(s, p, DataMode.Default, null), s, p, step: x => { if (x == "switched") throw new Kill(); })));
                FatTimes(pd); Sidecars(pd);
                st = DebtStart(s, p);
                Eq("fat: the old copy on the stick is removed by the list; macOS's ._ files went with it and were not copied", (DataMode.Default, data, false, true), (st.R.Mode, DebtData(p), Directory.Exists(pd), st.Log.Count == 1 && st.Log[0].Contains("finished") && st.Log[0].Contains(" 0 old")));

                // a file of the list rewritten since, with the same size and a time 1 second off: not the move's, nothing is deleted
                (p, s, c) = Case("fat-changed"); Fill(p); pd = Path.Combine(s, "PortableData");
                Check("fat changed: killed mid-copy", DebtKilled(() => DataLocation.Relocate(DebtPlan(s, p, DataMode.Portable, null), s, p, step: x => { if (x == "copied game/System/HP.u") throw new Kill(); })));
                string save = Path.Combine(pd, "game", "Save", "save0.hp1sav"); var was = File.GetLastWriteTimeUtc(save);
                File.WriteAllText(save, "slot 0ne"); File.SetLastWriteTimeUtc(save, was.AddSeconds(1));
                string half = DebtData(pd);
                st = DebtStart(s, p);
                Eq("fat changed: the journal is set aside and no file is gone", (half, true, true), (DebtData(pd), File.Exists(Path.Combine(pd, DataLocation.Stale)), st.Log.Count == 1 && st.Log[0].Contains("set aside")));

                // the journal of 1.5.0 (no hash column) left by a killed move is still settled
                (p, s, c) = Case("journal-2"); Fill(p); data = DebtData(p); pd = Path.Combine(s, "PortableData");
                Check("journal 2: killed mid-copy", DebtKilled(() => DataLocation.Relocate(DebtPlan(s, p, DataMode.Portable, null), s, p, step: x => { if (x == "copied game/System/HP.u") throw new Kill(); })));
                string journal = Path.Combine(pd, DataLocation.Journal);
                var lines = File.ReadAllLines(journal);
                Check("journal 2: this version writes a hash for every file", lines[0].StartsWith("HPEngine move 3\t") && lines.Skip(1).All(l => l.Split('\t').Length == 6 && (l[0] == 'f') == (l.Split('\t')[4].Length == 64)), lines[0]);
                File.WriteAllText(journal, string.Concat(lines.Select((l, k) => (k == 0 ? l.Replace("HPEngine move 3", "HPEngine move 2") : string.Join("\t", l.Split('\t').Where((_, n) => n != 4))) + "\n")));
                st = DebtStart(s, p);
                Eq("journal 2: rolled back by its list", (data, false, true), (DebtData(p), Directory.Exists(pd), st.Log.Count == 1 && st.Log[0].Contains("rolled back")));
                fired.Add("data:fat-times");

                // a real FAT volume (macOS: a disk image made here): the move to it is killed, the volume taken out and put
                // back, and the move completes; then back from it, killed after the switch, taken out and put back
                string image = Path.Combine(tmp, "fat.dmg"), mount = Path.Combine(tmp, "fatvol");
                bool attached = false;
                bool Attach() => attached = Run("/usr/bin/hdiutil", "attach", image, "-mountpoint", mount, "-nobrowse") != null;
                void Detach() { if (attached && Run("/usr/bin/hdiutil", "detach", mount) == null) Run("/usr/bin/hdiutil", "detach", mount, "-force"); attached = false; }
                if (OperatingSystem.IsMacOS() && File.Exists("/usr/bin/hdiutil") && Run("/usr/bin/hdiutil", "create", "-size", "100m", "-fs", "MS-DOS", "-volname", "HPFAT", "-o", image) != null)
                    try
                    {
                        Directory.CreateDirectory(mount);
                        if (Attach())
                        {
                            (p, s, _) = Case("fat-image"); Fill(p); data = DebtData(p); c = Path.Combine(mount, "Data");
                            Check("fat image: the system names the drive's format as FAT", DataLocation.Coarse(c));
                            Check("fat image: killed mid-copy", DebtKilled(() => DataLocation.Relocate(DebtPlan(s, p, DataMode.Custom, c), s, p, step: x => { if (x == "copied game/Save/save0.hp1sav") throw new Kill(); })));
                            Detach(); Check("fat image: taken out and put back", Attach());
                            var plan = DebtPlan(s, p, DataMode.Custom, c);
                            Eq("fat image: the folder is chosen again: a move into it, not into a subfolder", ("move", c), (plan.Kind, plan.To));
                            Eq("fat image: the move goes through", ("ok", c, data), (DebtCode(() => DataLocation.Relocate(plan, s, p)), DebtStart(s, p).R.Root, NoSidecars(DebtData(c))));
                            Check("fat image: killed after the switch back", DebtKilled(() => DataLocation.Relocate(DebtPlan(s, p, DataMode.Default, null), s, p, step: x => { if (x == "switched") throw new Kill(); })));
                            Detach(); Check("fat image: taken out and put back again", Attach());
                            st = DebtStart(s, p);
                            Eq("fat image: the per-user folder is in use, whole; the old copy on the drive removed", (DataMode.Default, data, false, true),
                                (st.R.Mode, DebtData(p), Directory.Exists(c), st.Log.Count == 1 && st.Log[0].Contains("finished") && st.Log[0].Contains(" 0 old")));
                            fired.Add("data:fat-image");
                        }
                    }
                    finally { Detach(); }
                if (!fired.Contains("data:fat-image")) Console.WriteLine("note  fat image: no disk image here; the FAT cases ran with times rounded by hand only");
            }

            // ── D4.4: a file another program puts into the target during the copy, under a name the move was about to
            // use: the move stops, and its rollback removes its own files only
            {
                var (p, s, c) = Case("foreign"); Fill(p); string data = DebtData(p);
                var plan = DebtPlan(s, p, DataMode.Custom, c);
                Eq("foreign file: the move stops", "copy", DebtCode(() => DataLocation.Relocate(plan, s, p, step: x =>
                { if (x == "copied game/Save/save0.hp1sav") { Put(Path.Combine(c, "launcher-language.txt"), "another program's file"); Put(Path.Combine(c, "game", "Save", "theirs.txt"), "theirs too"); } })));
                Eq("foreign file: it is still there, with its folder; everything the move wrote is gone", "game/Save/theirs.txt=" + Sha(Path.Combine(c, "game", "Save", "theirs.txt"))[..8] + "|launcher-language.txt=" + Sha(Path.Combine(c, "launcher-language.txt"))[..8], Tree(c));
                Eq("foreign file: not replaced", "another program's file", File.ReadAllText(Path.Combine(c, "launcher-language.txt")));
                Eq("foreign file: the old folder is in use and whole", (p, data), (DebtStart(s, p).R.Root, DebtData(p)));
                fired.Add("data:foreign");
            }

            // ── D4.5: a game the launcher could not see saved during the copy
            {
                // a new save, then quiet: it is copied and compared too, and the old folder is left without it
                var (p, s, c) = Case("late-save"); Fill(p);
                var plan = DebtPlan(s, p, DataMode.Custom, c);
                Eq("late save: the move goes through", "ok", DebtCode(() => DataLocation.Relocate(plan, s, p, step: x =>
                { if (x == "copied game/Save/save0.hp1sav") { Put(Path.Combine(p, "game", "Save", "save1.hp1sav"), "saved during the copy"); Put(Path.Combine(p, "HP2Data", "Save", "Slot2", "Save0.usa"), "a new slot"); } })));
                Eq("late save: the new folder has it; nothing is left in the old one", ("saved during the copy", "a new slot", DataLocation.PointerFile),
                    (File.ReadAllText(Path.Combine(c, "game", "Save", "save1.hp1sav")), File.ReadAllText(Path.Combine(c, "HP2Data", "Save", "Slot2", "Save0.usa")), DebtNames(p)));

                // a file that was already copied changed after its comparison: the move stops, nothing is switched
                (p, s, c) = Case("late-change"); Fill(p);
                plan = DebtPlan(s, p, DataMode.Custom, c);
                bool changed = false;
                Eq("late change: the move stops", "verify", DebtCode(() => DataLocation.Relocate(plan, s, p, progress: (st, done, total) =>
                { if (st == "verify" && done == total && !changed) { changed = true; File.AppendAllText(Path.Combine(p, "HP2Data", "Save", "Slot1", "Save0.usa"), " and more"); } })));
                Eq("late change: the old folder is in use with the newer save; the target is clean", (true, p, "hp2 save and more", false), (changed, DebtStart(s, p).R.Root, File.ReadAllText(Path.Combine(p, "HP2Data", "Save", "Slot1", "Save0.usa")), Directory.Exists(c)));

                // a copied file removed since: the move stops too
                plan = DebtPlan(s, p, DataMode.Custom, c); changed = false;
                Eq("late removal: the move stops", "verify", DebtCode(() => DataLocation.Relocate(plan, s, p, progress: (st, done, total) =>
                { if (st == "verify" && done == total && !changed) { changed = true; File.Delete(Path.Combine(p, "HP3Data", "HPEngineData", "Save", "Save0.usa")); } })));
                Check("late removal: nothing switched, the target is clean", changed && DebtStart(s, p).R.Root == p && !Directory.Exists(c));

                // a source that keeps getting new files is in use: refused as a running game, nothing switched or lost
                (p, s, c) = Case("late-busy"); Fill(p);
                plan = DebtPlan(s, p, DataMode.Custom, c);
                int n = 0;
                Eq("busy source: refused as a running game", "game_running", DebtCode(() => DataLocation.Relocate(plan, s, p, step: x =>
                { if (x.StartsWith("copied ") && (x.EndsWith("launcher-language.txt") || x.Contains("autosave"))) Put(Path.Combine(p, "game", "Save", $"autosave{n++}.hp1sav"), "again"); })));
                Eq("busy source: the old folder is in use with every save; the target is clean", (p, 4, false), (DebtStart(s, p).R.Root, Directory.GetFiles(Path.Combine(p, "game", "Save"), "autosave*").Length, Directory.Exists(c)));
                fired.Add("data:late");
            }

            // ── D4.7: portable mode to a chosen folder when portable.txt cannot be removed (the launcher's folder is
            // write-protected): the move has not happened, and the Custom pointer is as it was before
            if (!OperatingSystem.IsWindows() && !Environment.IsPrivilegedProcess)
            {
                var (p, s, c) = Case("portable-stuck"); string pd = Path.Combine(s, "PortableData"); Fill(pd); File.WriteAllText(Path.Combine(pd, DataLocation.RootMarker), "x"); File.WriteAllText(Path.Combine(s, DataLocation.PortableMarker), "portable\n");
                string data = DebtData(pd), pointer = Path.Combine(p, DataLocation.PointerFile);
                var plan = DebtPlan(s, p, DataMode.Custom, c);
                File.SetUnixFileMode(s, UnixFileMode.UserRead | UnixFileMode.UserExecute);
                try
                {
                    Eq("portable stuck: the move reports the failure", "copy", DebtCode(() => DataLocation.Relocate(plan, s, p)));
                    var r = DataLocation.Resolve(s, p);
                    Eq("portable stuck: portable mode is in use with its data; the copy is gone", (DataMode.Portable, (string)null, data, false), (r.Mode, r.Problem, DebtData(pd), Directory.Exists(c)));
                    Check("portable stuck: no pointer names the removed folder, nothing is left in the profile", !File.Exists(pointer) && !Directory.Exists(p), DebtNames(p));
                    // another launcher of this user keeps its own chosen folder in the pointer: it is put back
                    string theirs = Path.Combine(Path.GetDirectoryName(c), "Theirs"); Put(pointer, theirs + "\n");
                    Eq("portable stuck: again, with another launcher's pointer in the profile", "copy", DebtCode(() => DataLocation.Relocate(DebtPlan(s, p, DataMode.Custom, c), s, p)));
                    Eq("portable stuck: that pointer is as it was", (theirs + "\n", DataLocation.PointerFile, false), (File.ReadAllText(pointer), DebtNames(p), Directory.Exists(c)));
                }
                finally { File.SetUnixFileMode(s, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute); }
                // the folder can be written again: the same move goes through
                File.Delete(pointer);
                Eq("portable stuck: with the folder writable the move goes through", ("ok", DataMode.Custom, c, data, false),
                    (DebtCode(() => DataLocation.Relocate(DebtPlan(s, p, DataMode.Custom, c), s, p)), DataLocation.Resolve(s, p).Mode, DataLocation.Resolve(s, p).Root, DebtData(c), File.Exists(Path.Combine(s, DataLocation.PortableMarker))));
                fired.Add("data:portable-stuck");
            }

            // ── D4.2: a complete copy a killed move left is older than the data in use once the player has played on:
            // the plan says so with both dates (the Launcher asks before it uses the folder)
            {
                var (p, s, c) = Case("older-copy"); Fill(p);
                DateTime t0 = new(2026, 12, 20, 18, 5, 0, DateTimeKind.Utc), t1 = new(2026, 12, 24, 21, 40, 0, DateTimeKind.Utc);
                foreach (string f in Directory.EnumerateFiles(p, "*", SearchOption.AllDirectories)) File.SetLastWriteTimeUtc(f, t0);
                Check("older copy: killed before the switch", DebtKilled(() => DataLocation.Relocate(DebtPlan(s, p, DataMode.Custom, c), s, p, step: x => { if (x == "switch") throw new Kill(); })));
                var plan = DebtPlan(s, p, DataMode.Custom, c);
                Eq("older copy: untouched since, the folder is leftovers to move into, as before", "move", plan.Kind);
                File.WriteAllText(Path.Combine(p, "HPEngine.log"), "a game ran and saved nothing\n");
                plan = DebtPlan(s, p, DataMode.Custom, c);
                Eq("older copy: a newer log alone does not make the data newer", ("adopt", false), (plan.Kind, plan.Older));
                string save = Path.Combine(p, "game", "Save", "save0.hp1sav"); File.WriteAllText(save, "a later save"); File.SetLastWriteTimeUtc(save, t1);
                plan = DebtPlan(s, p, DataMode.Custom, c);
                Eq("older copy: after the player played on it is a data folder to adopt, marked older, with both dates", ("adopt", true, t1.Ticks, t0.Ticks), (plan.Kind, plan.Older, plan.FromTime, plan.ToTime));
                Eq("older copy: the dates as shown", t1.ToLocalTime().ToString("yyyy-MM-dd HH:mm"), DataLocation.DateText(plan.FromTime));
                // the other way round (the folder to adopt holds the newer data) and equal dates: not marked
                var (p2, s2, c2) = Case("newer-folder"); Fill(p2); Fill(c2); File.WriteAllText(Path.Combine(c2, DataLocation.RootMarker), "x");
                foreach (string f in Directory.EnumerateFiles(p2, "*", SearchOption.AllDirectories).Concat(Directory.EnumerateFiles(c2, "*", SearchOption.AllDirectories))) File.SetLastWriteTimeUtc(f, t0);
                Eq("older copy: the same dates are not older", ("adopt", false), (DebtPlan(s2, p2, DataMode.Custom, c2).Kind, DebtPlan(s2, p2, DataMode.Custom, c2).Older));
                File.SetLastWriteTimeUtc(Path.Combine(c2, "HP2Data", "Save", "Slot1", "Save0.usa"), t1);
                Eq("older copy: a folder with newer data is not older", ("adopt", false), (DebtPlan(s2, p2, DataMode.Custom, c2).Kind, DebtPlan(s2, p2, DataMode.Custom, c2).Older));
                fired.Add("data:older-copy");
            }

            // ── D4.1: a move into a chosen folder killed before its switch: the next start finds the unfinished copy
            // (the folder in use names it) and reports it; nothing is removed until the player answers
            {
                var (p, s, c) = Case("interrupted"); Fill(p); string data = DebtData(p), note = Path.Combine(p, DataLocation.PendingFile);
                void KillAt(string step) => Check($"interrupted: killed at '{step}'", DebtKilled(() => DataLocation.Relocate(DebtPlan(s, p, DataMode.Custom, c), s, p, step: x => { if (x == step) throw new Kill(); })));
                KillAt("copied game/Save/save0.hp1sav");
                Eq("interrupted: the folder in use names the folder the move went to", c, File.Exists(note) ? File.ReadAllText(note).Trim() : "(no note)");
                var st = DebtStart(s, p);
                string half = DebtData(c);
                var log = new List<string>();
                var pending = DataLocation.Interrupted(s, p, log);
                Eq("interrupted: reported at start with what is there; the old folder in use and whole; nothing removed yet",
                    (c, half.Split('|').Length, Directory.EnumerateFiles(c, "*", SearchOption.AllDirectories).Where(f => !Path.GetFileName(f).StartsWith(".hpengine-")).Sum(f => new FileInfo(f).Length), p, data, half, 0),
                    (pending?.To, pending?.Files ?? 0, pending?.Bytes ?? 0, st.R.Root, DebtData(p), DebtData(c), log.Count + st.Log.Count));
                // "Remove Copy": by the journal; a file the player put there since is not the move's and stays
                Put(Path.Combine(c, "notes.txt"), "the player's own");
                Eq("interrupted: Remove Copy removes what the move wrote and nothing else", (true, "notes.txt", false, data, true),
                    (DataLocation.Discard(s, p, log), DebtNames(c), File.Exists(note), DebtData(p), log.Count == 1 && log[0].Contains("rolled back")));
                Eq("interrupted: then there is nothing to ask", (null, false), (DataLocation.Interrupted(s, p), DataLocation.Discard(s, p)));
                File.Delete(Path.Combine(c, "notes.txt"));

                // a copy that was changed since is not the move's to remove: not asked about, said in the log, nothing deleted
                KillAt("copied game/Save/save0.hp1sav");
                File.WriteAllText(Path.Combine(c, "game", "Save", "save0.hp1sav"), "someone played from this folder");
                half = DebtData(c); log.Clear();
                Eq("interrupted: a changed copy is left as it is and said in the log", (null, half, false, true), (DataLocation.Interrupted(s, p, log), DebtData(c), File.Exists(note), log.Count == 1 && log[0].Contains("nothing deleted")));
                Directory.Delete(c, true);

                // the folder's drive is not connected at this start: nothing is asked, and it is asked when the drive is back
                KillAt("copied game/Save/save0.hp1sav");
                Directory.Move(c, c + " (unplugged)");
                Eq("interrupted: the drive is away: not asked, the note kept", (null, true), (DataLocation.Interrupted(s, p), File.Exists(note)));
                Directory.Move(c + " (unplugged)", c);
                Eq("interrupted: the drive is back: asked", c, DataLocation.Interrupted(s, p)?.To);
                // "Move Again": the folder chosen again; the copy goes first, then the move runs and ends as any other
                var plan = DebtPlan(s, p, DataMode.Custom, c);
                Eq("interrupted: Move Again is a move into the same folder", ("move", c), (plan.Kind, plan.To));
                Eq("interrupted: it goes through; the old folder holds only the pointer", ("ok", c, data, DataLocation.PointerFile), (DebtCode(() => DataLocation.Relocate(plan, s, p)), DebtStart(s, p).R.Root, DebtData(c), DebtNames(p)));
                Check("interrupted: nothing to ask after it", DataLocation.Interrupted(s, p) == null && !File.Exists(Path.Combine(c, DataLocation.PendingFile)));

                // a move that fails or is cancelled in the process leaves no note
                (p, s, c) = Case("interrupted-clean"); Fill(p);
                Eq("interrupted: a failed move leaves no note", ("copy", false), (DebtCode(() => DataLocation.Relocate(DebtPlan(s, p, DataMode.Custom, c), s, p, step: x => { if (x == "copied game/System/HP.u") throw new IOException("unplugged"); })), File.Exists(Path.Combine(p, DataLocation.PendingFile))));
                Eq("interrupted: a failed switch leaves no note", ("copy", false), (DebtCode(() => DataLocation.Relocate(DebtPlan(s, p, DataMode.Custom, c), s, p, step: x => { if (x == "switch") throw new IOException("no pointer"); })), File.Exists(Path.Combine(p, DataLocation.PendingFile))));

                // out of portable mode, killed after the Custom pointer was written and before portable.txt was removed
                // (D4.7's kill): portable mode stays in use; Remove Copy takes the complete copy and the pointer that names it
                (p, s, c) = Case("interrupted-portable"); string pd = Path.Combine(s, "PortableData"); Fill(pd); File.WriteAllText(Path.Combine(pd, DataLocation.RootMarker), "x"); File.WriteAllText(Path.Combine(s, DataLocation.PortableMarker), "portable\n");
                data = DebtData(pd);
                Check("interrupted portable: killed at the switch", DebtKilled(() => DataLocation.Relocate(DebtPlan(s, p, DataMode.Custom, c), s, p, step: x => { if (x == "switch") throw new Kill(); })));
                Put(Path.Combine(p, DataLocation.PointerFile), c + "\n");   // the first half of the switch
                st = DebtStart(s, p);
                Eq("interrupted portable: portable mode is in use; the complete copy is reported", (DataMode.Portable, c, data), (st.R.Mode, DataLocation.Interrupted(s, p)?.To, DebtData(c)));
                Eq("interrupted portable: Remove Copy takes the copy and the pointer that named it; nothing is left in the profile", (true, false, false, data, DataMode.Portable),
                    (DataLocation.Discard(s, p), Directory.Exists(c), Directory.Exists(p), DebtData(pd), DataLocation.Resolve(s, p).Mode));
                fired.Add("data:interrupted");
            }
        }
        finally { try { Directory.Delete(tmp, true); } catch (IOException) { } }
    }

    // The window (headless, no window opens) for the cases above that ask the player.
    static void DataDebtWindowCases()
    {
        var tmp = Path.Combine(Path.GetTempPath(), "hp1-datadebtwin-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            int restarts = 0; var asked = new List<(string Title, string Text, string Buttons)>(); int answer = 0;
            MainWindow Open(string app, string profile)
            {
                var loc = DataLocation.Resolve(app, profile);
                var w = new MainWindow(Path.Combine(loc.Root, "game"), app, "1.5.1", false, loc, profile) { Restart = () => restarts++ };
                w.DataAsk = (t, x, b) => { asked.Add((t, x, string.Join("|", b))); return answer; };
                w.Show(); Dispatcher.UIThread.RunJobs();
                return w;
            }
            void Press(MainWindow w, string n) { Find<Button>(w, n).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs(); }
            void Wait(Func<bool> done) { for (int i = 0; i < 1000 && !done(); i++) { Thread.Sleep(10); Dispatcher.UIThread.RunJobs(); } Dispatcher.UIThread.RunJobs(); }

            // ── D4.1: the start's question about a killed move's unfinished copy, and its three answers
            {
                string profile = Path.Combine(tmp, "killed", "profile", "HPEngine"), app = Path.Combine(tmp, "killed", "app"), chosen = Path.Combine(tmp, "killed", "disk", "Data");
                Directory.CreateDirectory(app); Fill(profile); string data = DebtData(profile);
                void KillMove() => Check("window interrupted: killed mid-copy", DebtKilled(() => DataLocation.Relocate(DebtPlan(app, profile, DataMode.Custom, chosen), app, profile, step: x => { if (x == "copied game/Save/save0.hp1sav") throw new Kill(); })));
                KillMove(); string half = DebtData(chosen);
                asked.Clear(); answer = 0;
                var w = Open(app, profile); Wait(() => asked.Count == 1);
                Check("window interrupted: asked at start, with both folders, the size and the two ways out",
                    asked.Count == 1 && asked[0].Title == "A data move did not finish" && asked[0].Buttons == "Remove Copy|Move Again" && asked[0].Text.Contains(chosen) && asked[0].Text.Contains(profile) && asked[0].Text.Contains("(1 MB)") && asked[0].Text.Contains("Nothing was lost"),
                    asked.Count == 1 ? asked[0].Title + " / " + asked[0].Text + " / " + asked[0].Buttons : asked.Count.ToString());
                Eq("window interrupted: Cancel -> nothing removed, nothing changed", (half, data, 0), (DebtData(chosen), DebtData(profile), restarts));
                w.Close();
                asked.Clear(); answer = 1;
                w = Open(app, profile); Wait(() => asked.Count == 1 && !Directory.Exists(chosen));
                Eq("window interrupted: asked again at the next start; Remove Copy -> the copy is gone, the data whole and in use, no restart", (1, false, data, profile, 0, false),
                    (asked.Count, Directory.Exists(chosen), DebtData(profile), DataLocation.Resolve(app, profile).Root, restarts, File.Exists(Path.Combine(profile, DataLocation.PendingFile))));
                w.Close();
                asked.Clear(); w = Open(app, profile); Dispatcher.UIThread.RunJobs();
                Eq("window interrupted: then nothing is asked", 0, asked.Count);
                w.Close();
                KillMove();
                asked.Clear(); answer = 2;
                w = Open(app, profile); Wait(() => restarts == 1);
                Eq("window interrupted: Move Again -> one question, the move runs, the chosen folder is in use and the Launcher restarts", (1, 1, chosen, data, DataLocation.PointerFile),
                    (asked.Count, restarts, DataLocation.Resolve(app, profile).Root, DebtData(chosen), DebtNames(profile)));
                w.Close(); restarts = 0;
                fired.Add("data:window-interrupted");
            }

            // ── D4.2: the older copy is not adopted without the question that names both dates
            {
                string profile = Path.Combine(tmp, "older", "profile", "HPEngine"), app = Path.Combine(tmp, "older", "app"), chosen = Path.Combine(tmp, "older", "disk", "Data");
                Directory.CreateDirectory(app); Fill(profile);
                DateTime t0 = new(2026, 12, 20, 18, 5, 0, DateTimeKind.Utc), t1 = new(2026, 12, 24, 21, 40, 0, DateTimeKind.Utc);
                foreach (string f in Directory.EnumerateFiles(profile, "*", SearchOption.AllDirectories)) File.SetLastWriteTimeUtc(f, t0);
                Check("window older copy: killed before the switch", DebtKilled(() => DataLocation.Relocate(DebtPlan(app, profile, DataMode.Custom, chosen), app, profile, step: x => { if (x == "switch") throw new Kill(); })));
                string save = Path.Combine(profile, "game", "Save", "save0.hp1sav"); File.WriteAllText(save, "a later save"); File.SetLastWriteTimeUtc(save, t1);
                File.Delete(Path.Combine(profile, DataLocation.PendingFile));   // (the start's own question about the killed move is the case above)
                string before = DebtData(profile);
                var w = Open(app, profile); Press(w, "SettingsButton"); Press(w, "DataFolder");
                asked.Clear(); w.DataPick = () => chosen; answer = 0; Press(w, "ChangeData"); Wait(() => asked.Count == 1);
                Check("window older copy: the question says the current data is newer and names both dates",
                    asked.Count == 1 && asked[0].Title == "Use the data in this folder?" && asked[0].Buttons == "Use This Folder" && asked[0].Text.Contains("is newer")
                    && asked[0].Text.Contains(DataLocation.DateText(t0.Ticks)) && asked[0].Text.Contains(DataLocation.DateText(t1.Ticks)) && asked[0].Text.Contains(profile) && asked[0].Text.Contains(chosen), asked.Count == 1 ? asked[0].Text : "");
                Eq("window older copy: cancelled -> nothing changed", (0, profile, before), (restarts, DataLocation.Resolve(app, profile).Root, DebtData(profile)));
                answer = 1; Press(w, "ChangeData"); Wait(() => restarts == 1);
                Eq("window older copy: confirmed -> the folder is used; the newer data stays where it was", (1, chosen, before), (restarts, DataLocation.Resolve(app, profile).Root, DebtData(profile)));
                w.Close(); restarts = 0;
                fired.Add("data:window-older");
            }
        }
        finally { try { Directory.Delete(tmp, true); } catch (IOException) { } }
    }
}
