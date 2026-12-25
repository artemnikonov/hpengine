// The data folder and portable mode (issue #28; hpengine/packaging/DataLocation.cs): the three modes at start, a missing
// drive, the checks of a chosen folder, the move (copy, read-back compare, switch, removal of the old copy by the list of
// what was copied), its failures (interrupted, cancelled, a copy that does not compare, no space, a read-only target) and a
// portable folder that changed its mount point. Every folder is under a temporary directory: `profile` stands for the
// per-user folder, `stick` for the Launcher's own folder. Run alone: Desktop.Tests --data-location-tests.
using System.Security.Cryptography;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using HPEngine.Launcher;
using HPEngine.Packaging;

static partial class T
{
    static string Sha(string f) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f)));
    // relative path -> hash of every file below dir (links: "-> target"), sorted
    static string Tree(string dir) => !Directory.Exists(dir) ? "(none)" : string.Join("|", new DirectoryInfo(dir).EnumerateFileSystemInfos("*", SearchOption.AllDirectories)
        .Where(e => e.LinkTarget != null || e is FileInfo).Select(e => Path.GetRelativePath(dir, e.FullName).Replace('\\', '/') + "=" + (e.LinkTarget != null ? "-> " + e.LinkTarget : Sha(e.FullName)[..8]))
        .OrderBy(x => x, StringComparer.Ordinal));
    static void Put(string file, string text) { Directory.CreateDirectory(Path.GetDirectoryName(file)); File.WriteAllText(file, text); }

    // A data root as the Launcher makes it: HP1 installed with a save, HP2 and HP3 data, the launcher's own files.
    static void Fill(string root)
    {
        Put(Path.Combine(root, "game", ".hp1-installed"), "edition=US 1.53: exact\n");
        Put(Path.Combine(root, "game", "System", "HP.u"), new string('u', 300000));
        Put(Path.Combine(root, "game", "Maps", "Lev_Tut1.unr"), new string('m', 70000));
        Put(Path.Combine(root, "game", "Save", "save0.hp1sav"), "slot one");
        Put(Path.Combine(root, "game", "HPEngineData", "DefUser.ini"), "[Engine.Input]\n");
        Put(Path.Combine(root, "game", "HPEngineData", "logs", "run_20261223_101010.log"), "log\n");
        Put(Path.Combine(root, "HP2Data", "Save", "Slot1", "Save0.usa"), "hp2 save");
        Put(Path.Combine(root, "HP3Data", "HPEngineData", "Save", "Save0.usa"), "hp3 save");
        Put(Path.Combine(root, "launcher-language.txt"), "ru");
        Put(Path.Combine(root, "HPEngine.log"), "console\n");
    }

    static void DataLocationCases()
    {
        var tmp = Path.Combine(Path.GetTempPath(), "hp1-dataloc-test-" + Guid.NewGuid().ToString("N"));
        string Code(Action a) { try { a(); return "ok"; } catch (DataLocationException e) { return e.Code; } }
        try
        {
            string profile = Path.Combine(tmp, "profile", "HPEngine"), stick = Path.Combine(tmp, "stick"), disk = Path.Combine(tmp, "disk");
            Directory.CreateDirectory(stick); Directory.CreateDirectory(disk);

            // ── at start
            var r = DataLocation.Resolve(stick, profile);
            Eq("data: nothing set -> the per-user folder", (DataMode.Default, profile, (string)null), (r.Mode, r.Root, r.Problem));
            Check("data: resolving creates nothing", !Directory.Exists(profile) && !Directory.EnumerateFileSystemEntries(stick).Any());
            Fill(profile);
            string before = Tree(profile);

            // ── the checks of a chosen folder
            string original = Path.Combine(tmp, "Original HP2"); Put(Path.Combine(original, "System", "hgame.u"), "x"); Directory.CreateDirectory(Path.Combine(original, "Maps"));
            Eq("check: inside the original game", "inside_original", Code(() => DataLocation.Check(r, stick, profile, DataMode.Custom, Path.Combine(original, "data"))));
            Eq("check: inside a game folder the launcher was told about", "inside_original",
                Code(() => DataLocation.Check(r, stick, profile, DataMode.Custom, Path.Combine(tmp, "Told", "sub"), new[] { Path.Combine(tmp, "Told") })));
            Eq("check: inside the current data folder", "nested", Code(() => DataLocation.Check(r, stick, profile, DataMode.Custom, Path.Combine(profile, "inner"))));
            Eq("check: around the current data folder", "nested", Code(() => DataLocation.Check(r, stick, profile, DataMode.Custom, Path.Combine(tmp, "profile"))));
            Eq("check: inside an app bundle", "inside_app", Code(() => DataLocation.Check(r, stick, profile, DataMode.Custom, Path.Combine(tmp, "HPEngine.app", "Contents", "Data"))));
            Eq("check: inside the engine's folder beside the launcher", "inside_app", Code(() => DataLocation.Check(r, stick, profile, DataMode.Custom, Path.Combine(stick, "HPEngine", "data"))));
            Eq("check: not enough space", "no_space", Code(() => DataLocation.Check(r, stick, profile, DataMode.Custom, Path.Combine(disk, "small"), free: _ => 100000)));
            Eq("check: a translocated app cannot be portable", "translocated",
                Code(() => DataLocation.Check(r, "/private/var/folders/x/T/AppTranslocation/1234/d", profile, DataMode.Portable, null)));
            string other = Path.Combine(disk, "Other"); Put(Path.Combine(other, "holiday.jpg"), "photo"); Put(Path.Combine(other, "HPEngine", "mine.txt"), "not ours");
            Eq("check: a folder with other files and no room for our subfolder", "not_empty", Code(() => DataLocation.Check(r, stick, profile, DataMode.Custom, other)));
            Directory.Delete(Path.Combine(other, "HPEngine"), true);
            var sub = DataLocation.Check(r, stick, profile, DataMode.Custom, other);
            Eq("check: a folder with other files gets the subfolder HPEngine", (Path.Combine(other, "HPEngine"), "move"), (sub.To, sub.Kind));
            Check("check: the checks created nothing", !Directory.Exists(Path.Combine(other, "HPEngine")) && !Directory.Exists(Path.Combine(disk, "small")) && Tree(profile) == before);
            if (!OperatingSystem.IsWindows() && !Environment.IsPrivilegedProcess)
            {
                string ro = Path.Combine(tmp, "readonly"); Directory.CreateDirectory(ro);
                File.SetUnixFileMode(ro, UnixFileMode.UserRead | UnixFileMode.UserExecute);
                Eq("check: a read-only folder", "read_only", Code(() => DataLocation.Check(r, stick, profile, DataMode.Custom, Path.Combine(ro, "data"))));
                File.SetUnixFileMode(ro, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                fired.Add("data:readonly");
            }
            fired.Add("data:checks");

            // ── a move that fails leaves the old folder as it was and in use, and nothing of its own in the target
            string custom = Path.Combine(disk, "Games", "HPEngine Data");
            var plan = DataLocation.Check(r, stick, profile, DataMode.Custom, custom);
            Eq("move: the plan names both folders and the size", (profile, custom, "move", true), (plan.From, plan.To, plan.Kind, plan.Bytes > 370000));
            // interrupted: the copy throws in the middle
            Eq("move: an interrupted copy reports copy", "copy", Code(() => DataLocation.Relocate(plan, stick, profile, step: s => { if (s == "copied game/System/HP.u") throw new IOException("unplugged"); })));
            Check("move: interrupted -> the old folder untouched, still the one in use", Tree(profile) == before && DataLocation.Resolve(stick, profile).Root == profile);
            Check("move: interrupted -> nothing left in the target", !Directory.Exists(custom), Tree(custom));
            // a journal that is not this version's (or any file under that name): set aside, nothing removed by it
            Put(Path.Combine(custom, "game", "System", "HP.u"), "half a file"); Put(Path.Combine(custom, "keep.txt"), "the player's own");
            File.WriteAllLines(Path.Combine(custom, DataLocation.Journal), new[] { "game", "game/System", "game/System/HP.u", "../../escape.txt" });
            Put(Path.Combine(disk, "escape.txt"), "outside");
            DataLocation.Settle(custom, false, DataMode.Custom, profile);
            Eq("move: an unknown journal removes nothing and is set aside", (true, true, true, false, true),
                (File.Exists(Path.Combine(custom, "game", "System", "HP.u")), File.Exists(Path.Combine(custom, "keep.txt")), File.Exists(Path.Combine(custom, DataLocation.Stale)),
                 File.Exists(Path.Combine(custom, DataLocation.Journal)), File.Exists(Path.Combine(disk, "escape.txt"))));
            Directory.Delete(custom, true);
            // cancelled
            using (var cts = new CancellationTokenSource())
                Eq("move: cancelled", "cancelled", Code(() => DataLocation.Relocate(plan, stick, profile, cancel: cts.Token, step: s => { if (s.StartsWith("copied game/Save")) cts.Cancel(); })));
            Check("move: cancelled -> old folder untouched and in use, target clean", Tree(profile) == before && DataLocation.Resolve(stick, profile).Root == profile && !Directory.Exists(custom));
            // a copy that does not compare (the target returns other bytes than were written)
            Eq("move: a copy that reads back differently is refused", "verify", Code(() => DataLocation.Relocate(plan, stick, profile, step: s =>
            {
                if (s != "copied game/Save/save0.hp1sav") return;
                string f = Path.Combine(custom, "game", "Save", "save0.hp1sav"); var t = File.GetLastWriteTimeUtc(f); File.WriteAllText(f, "slot 0ne"); File.SetLastWriteTimeUtc(f, t);
            })));
            Check("move: verify mismatch -> old folder untouched and in use, target clean", Tree(profile) == before && DataLocation.Resolve(stick, profile).Root == profile && !Directory.Exists(custom));
            // the source changed during the copy (the game was writing): refused too
            Eq("move: a source that changed during the copy is refused", "verify", Code(() => DataLocation.Relocate(plan, stick, profile, step: s =>
            { if (s == "copied game/Save/save0.hp1sav") File.AppendAllText(Path.Combine(profile, "game", "Save", "save0.hp1sav"), "!"); })));
            File.WriteAllText(Path.Combine(profile, "game", "Save", "save0.hp1sav"), "slot one"); before = Tree(profile);
            // the switch fails (the pointer cannot be written)
            Eq("move: a failed switch reports copy", "copy", Code(() => DataLocation.Relocate(plan, stick, profile, step: s => { if (s == "switch") throw new IOException("no pointer"); })));
            Check("move: failed switch -> old folder untouched and in use, target clean", Tree(profile) == before && DataLocation.Resolve(stick, profile).Root == profile && !Directory.Exists(custom));
            fired.Add("data:failures");

            // ── the move: a mods working copy (links into the install) is not copied and goes with the old folder; a link is moved as a link
            bool links = !OperatingSystem.IsWindows();
            if (links)
            {
                Directory.CreateDirectory(Path.Combine(profile, "game", "HPEngineData", "modroot", "System"));
                File.CreateSymbolicLink(Path.Combine(profile, "game", "HPEngineData", "modroot", "System", "HP.u"), Path.Combine(profile, "game", "System", "HP.u"));
                Put(Path.Combine(tmp, "elsewhere", "My Mod", "System", "Mod.u"), "mod");
                Directory.CreateDirectory(Path.Combine(profile, "game", "Mods"));
                Directory.CreateSymbolicLink(Path.Combine(profile, "game", "Mods", "My Mod"), Path.Combine(tmp, "elsewhere", "My Mod"));
            }
            // an install folder the player chose inside the data folder moves with it
            Put(Path.Combine(profile, "hp3-dir.txt"), Path.Combine(profile, "Chosen", "HP3")); Put(Path.Combine(profile, "Chosen", "HP3", ".hp1-installed"), "edition=HP3\n");
            Put(Path.Combine(profile, "hp2-dir.txt"), Path.Combine(tmp, "elsewhere", "HP2"));
            plan = DataLocation.Check(r, stick, profile, DataMode.Custom, custom);
            var steps = new List<string>();
            string expect = Tree(profile);
            var left = DataLocation.Relocate(plan, stick, profile, progress: (s, _, _) => { if (steps.LastOrDefault() != s) steps.Add(s); });
            Seq("move: copy, verify, switch, clean", new[] { "copy", "verify", "switch", "clean" }, steps);
            r = DataLocation.Resolve(stick, profile);
            Eq("move: the new folder is in use", (DataMode.Custom, custom, (string)null), (r.Mode, r.Root, r.Problem));
            string moved = Tree(custom);
            string want = string.Join("|", (expect + "|" + DataLocation.RootMarker + "=x").Split('|').Where(l => !l.Contains("modroot")).Select(l => l.Split('=')[0]).OrderBy(x => x, StringComparer.Ordinal));
            Eq("move: every file arrived, the working copy did not", want, string.Join("|", moved.Split('|').Select(l => l.Split('=')[0]).OrderBy(x => x, StringComparer.Ordinal)));
            Check("move: the contents are the same", expect.Split('|').Where(l => !l.Contains("modroot") && !l.Contains("-dir.txt")).All(l => moved.Split('|').Contains(l)), moved);
            if (links)
            {
                Eq("move: a link is moved as a link, its target untouched", (Path.Combine(tmp, "elsewhere", "My Mod"), true),
                    (new DirectoryInfo(Path.Combine(custom, "game", "Mods", "My Mod")).LinkTarget, File.Exists(Path.Combine(tmp, "elsewhere", "My Mod", "System", "Mod.u"))));
                fired.Add("data:links");
            }
            Eq("move: nothing could not be removed", 0, left.Count);
            Eq("move: the old folder holds only the pointer", DataLocation.PointerFile, string.Join("|", Directory.EnumerateFileSystemEntries(profile).Select(Path.GetFileName)));
            Eq("move: a chosen install folder inside the data folder is named relative", "./Chosen/HP3", File.ReadAllText(Path.Combine(custom, "hp3-dir.txt")).Trim());
            Eq("move: ... and read back as the folder in the new place", Path.Combine(custom, "Chosen", "HP3"), DataLocation.ReadDir(Path.Combine(custom, "hp3-dir.txt"), custom, "fallback"));
            Eq("move: a chosen install folder elsewhere stays", Path.Combine(tmp, "elsewhere", "HP2"), DataLocation.ReadDir(Path.Combine(custom, "hp2-dir.txt"), custom, "fallback"));
            fired.Add("data:move");

            // ── the drive is missing at start: said so, nothing created anywhere
            string away = custom + " (unplugged)"; Directory.Move(custom, away);
            r = DataLocation.Resolve(stick, profile);
            Eq("missing: the chosen folder is not there", (DataMode.Custom, custom, "missing"), (r.Mode, r.Root, r.Problem));
            Directory.CreateDirectory(custom);   // the mount point exists, the drive is not mounted
            Eq("missing: an empty mount point is not the data folder", "missing", DataLocation.Resolve(stick, profile).Problem);
            Check("missing: nothing was created", !Directory.EnumerateFileSystemEntries(custom).Any() && Directory.EnumerateFileSystemEntries(profile).Count() == 1);
            Directory.Delete(custom);
            // "Locate Folder…": the folder under its new name is adopted as it is
            var locate = DataLocation.Check(r, stick, profile, DataMode.Custom, away);
            Eq("missing: the located folder is adopted, nothing copied", (away, "adopt"), (locate.To, locate.Kind));
            DataLocation.Relocate(locate, stick, profile);
            r = DataLocation.Resolve(stick, profile);
            Eq("missing: located -> in use", (away, (string)null, moved), (r.Root, r.Problem, Tree(away)));
            // "Use the Default Folder" while the drive is away: the pointer goes, the folder on the drive is not touched
            Directory.Move(away, custom + " (again)"); r = DataLocation.Resolve(stick, profile);
            DataLocation.Relocate(DataLocation.Check(r, stick, profile, DataMode.Default, null), stick, profile);
            Eq("missing: back to the default folder, the data on the drive untouched", (DataMode.Default, moved), (DataLocation.Resolve(stick, profile).Mode, Tree(custom + " (again)")));
            Directory.Move(custom + " (again)", custom);
            fired.Add("data:missing");

            // ── starting empty in a new folder leaves the current data where it is
            Fill(profile); before = Tree(profile);
            string fresh = Path.Combine(disk, "Fresh");
            DataLocation.Relocate(DataLocation.Check(DataLocation.Resolve(stick, profile), stick, profile, DataMode.Custom, fresh), stick, profile, move: false);
            Eq("empty: the new folder is in use and holds only its marker", (fresh, DataLocation.RootMarker), (DataLocation.Resolve(stick, profile).Root, string.Join("|", Directory.EnumerateFileSystemEntries(fresh).Select(Path.GetFileName))));
            Check("empty: the old data is untouched", string.Join("|", before.Split('|')) == string.Join("|", Tree(profile).Split('|').Where(l => !l.StartsWith(DataLocation.PointerFile))));
            // back to a default folder that still has data: adopted, not overwritten
            var back = DataLocation.Check(DataLocation.Resolve(stick, profile), stick, profile, DataMode.Default, null);
            Eq("default: its own data is adopted", "adopt", back.Kind);
            DataLocation.Relocate(back, stick, profile);
            Check("default: in use again with its data", DataLocation.Resolve(stick, profile).Mode == DataMode.Default && Tree(profile) == before);
            fired.Add("data:empty");

            // ── portable: everything next to the launcher, nothing in the profile, and the folder works from another mount point
            r = DataLocation.Resolve(stick, profile);
            DataLocation.Relocate(DataLocation.Check(r, stick, profile, DataMode.Portable, null), stick, profile);
            r = DataLocation.Resolve(stick, profile);
            Eq("portable: the folder next to the launcher is in use", (DataMode.Portable, Path.Combine(stick, "PortableData"), (string)null), (r.Mode, r.Root, r.Problem));
            Check("portable: nothing is left in the profile", !Directory.Exists(profile), Tree(profile));
            string portableTree = Tree(r.Root);
            Check("portable: no file in the folder names an absolute path", Directory.EnumerateFiles(stick, "*.txt", SearchOption.AllDirectories).All(f => !File.ReadAllText(f).Contains(tmp)));
            string stick2 = Path.Combine(tmp, "other mount", "E"); Directory.CreateDirectory(Path.GetDirectoryName(stick2)); Directory.Move(stick, stick2);
            string profile2 = Path.Combine(tmp, "another pc", "HPEngine");
            r = DataLocation.Resolve(stick2, profile2);
            Eq("portable: moved to another mount point and another PC, still in use", (DataMode.Portable, Path.Combine(stick2, "PortableData"), (string)null, portableTree), (r.Mode, r.Root, r.Problem, Tree(r.Root)));
            Check("portable: the other PC's profile is not created", !Directory.Exists(Path.GetDirectoryName(profile2)));
            // temporary files stay in the portable folder (Program.PortableTemp): the variables Path.GetTempPath reads
            var set = new List<string>();
            string ptemp = Program.PortableTemp(stick2, (k, v) => set.Add(k + "=" + v));
            Eq("portable: temporary files go to PortableData/Temp", (Path.Combine(r.Root, "Temp"), OperatingSystem.IsWindows() ? "TMP|TEMP" : "TMPDIR", true),
                (ptemp, string.Join("|", set.Select(x => x.Split('=')[0])), ptemp != null && Directory.Exists(ptemp) && set.All(x => x.EndsWith("=" + ptemp))));
            Directory.Delete(ptemp);
            set.Clear();
            Check("not portable: the temp variables are left alone", Program.PortableTemp(profile2, (k, v) => set.Add(k)) == null && set.Count == 0);
            if (!OperatingSystem.IsWindows() && !Environment.IsPrivilegedProcess)
            {
                File.SetUnixFileMode(r.Root, UnixFileMode.UserRead | UnixFileMode.UserExecute);
                Eq("portable: a write-protected drive is a problem, not a silent fallback", (DataMode.Portable, "readonly"), (DataLocation.Resolve(stick2, profile2).Mode, DataLocation.Resolve(stick2, profile2).Problem));
                File.SetUnixFileMode(r.Root, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }
            // portable off: back to this PC's per-user folder, the stick left without data
            DataLocation.Relocate(DataLocation.Check(r, stick2, profile2, DataMode.Default, null), stick2, profile2);
            r = DataLocation.Resolve(stick2, profile2);
            Eq("portable off: the per-user folder holds the data", (DataMode.Default, string.Join("|", portableTree.Split('|').Where(l => !l.StartsWith(DataLocation.RootMarker)))), (r.Mode, Tree(profile2)));
            Check("portable off: nothing is left next to the launcher", !Directory.EnumerateFileSystemEntries(stick2).Any(), string.Join("|", Directory.EnumerateFileSystemEntries(stick2)));
            fired.Add("data:portable");
        }
        finally { try { Directory.Delete(tmp, true); } catch (IOException) { } }
    }

    // The window (headless, no window opens): the Settings row, the page, a refused folder, a cancelled confirmation, a move
    // to a chosen folder and into portable mode, each ending in the restart the Launcher asks for.
    static void DataWindowCases()
    {
        var tmp = Path.Combine(Path.GetTempPath(), "hp1-datawin-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            string profile = Path.Combine(tmp, "profile", "HPEngine"), app = Path.Combine(tmp, "app"), chosen = Path.Combine(tmp, "disk", "Data");
            Directory.CreateDirectory(app); Fill(profile);
            int restarts = 0; var asked = new List<(string Title, string Text, string Buttons)>(); int answer = 0;
            MainWindow Open()
            {
                var loc = DataLocation.Resolve(app, profile);
                var w = new MainWindow(Path.Combine(loc.Root, "game"), app, "1.4.6", false, loc, profile) { Restart = () => restarts++ };
                w.DataAsk = (t, x, b) => { asked.Add((t, x, string.Join("|", b))); return answer; };
                w.Show(); Dispatcher.UIThread.RunJobs();
                return w;
            }
            void Press(MainWindow w, string n) { Find<Button>(w, n).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs(); }
            void Wait(Func<bool> done) { for (int i = 0; i < 1000 && !done(); i++) { Thread.Sleep(10); Dispatcher.UIThread.RunJobs(); } Dispatcher.UIThread.RunJobs(); }
            string before = Tree(profile);

            var w = Open();
            Press(w, "SettingsButton");
            Eq("window: the Settings row shows the mode", (true, "Default"), (Find<Button>(w, "DataFolder").IsEffectivelyVisible, Find<TextBlock>(w, "DataMode").Text));
            Press(w, "DataFolder");
            Eq("window: the row opens the Data folder page in place of Settings", (true, true, false, profile),
                (w.DataOpen, Find<StackPanel>(w, "DataPage").IsVisible, Find<StackPanel>(w, "SettingsPage").IsVisible, Find<TextBlock>(w, "DataPath").Text));
            Check("window: the default folder has no 'Use the Default Folder' row", !Find<Button>(w, "DefaultData").IsVisible);
            foreach (var tab in new[] { "TabHp2", "TabHp3", "TabHp1" })
            {
                Hp2Release.Available = true; Press(w, tab);
                Check($"window: the same page on {tab}", Find<StackPanel>(w, "DataPage").IsVisible && Find<TextBlock>(w, "DataPath").Text == profile);
            }
            // a folder that cannot be used: said in the banner, nothing asked, nothing changed
            w.DataPick = () => Path.Combine(profile, "inner"); Press(w, "ChangeData");
            Wait(() => Find<TextBlock>(w, "ErrorText").IsEffectivelyVisible);
            Eq("window: a refused folder is explained, not asked about", (true, 0), ((Find<TextBlock>(w, "ErrorText").Text ?? "").Contains("can't be inside the current data folder"), asked.Count));
            // the confirmation names both folders and the size; Cancel changes nothing
            w.DataPick = () => chosen; answer = 0; Press(w, "ChangeData"); Wait(() => asked.Count == 1);
            Check("window: the confirmation names both folders and the size", asked.Count == 1 && asked[0].Text.Contains(profile) && asked[0].Text.Contains(chosen) && asked[0].Text.Contains(" MB") && asked[0].Buttons == "Start Empty|Move", asked.Count == 1 ? asked[0].Text + " / " + asked[0].Buttons : "");
            Check("window: cancelled -> nothing changed, no restart", Tree(profile) == before && !Directory.Exists(chosen) && restarts == 0 && !w.DataMoving);
            // Move
            asked.Clear(); answer = 2; Press(w, "ChangeData"); Wait(() => restarts == 1);
            var r = DataLocation.Resolve(app, profile);
            Eq("window: Move -> the chosen folder is in use and the Launcher restarts", (1, DataMode.Custom, chosen, true), (restarts, r.Mode, r.Root, File.Exists(Path.Combine(chosen, "game", "Save", "save0.hp1sav"))));
            Eq("window: Move -> the old folder holds only the pointer", DataLocation.PointerFile, string.Join("|", Directory.EnumerateFileSystemEntries(profile).Select(Path.GetFileName)));
            w.Close();
            fired.Add("data:window-move");

            // the restarted Launcher: the custom folder, its language file read from there, the row back to the default
            w = Open(); Press(w, "SettingsButton");
            Eq("window: restarted on the chosen folder", ("Custom", "ru"), (Find<TextBlock>(w, "DataMode").Text is "Custom" or "Своя" ? "Custom" : "?", Tr.Saved(chosen)));
            Press(w, "DataFolder");
            Check("window: a custom folder offers the default one", Find<Button>(w, "DefaultData").IsVisible && Find<TextBlock>(w, "DataPath").Text == chosen);
            // portable on
            asked.Clear(); answer = 2; Press(w, "PortableData"); Wait(() => restarts == 2);
            r = DataLocation.Resolve(app, profile);
            Eq("window: portable on -> next to the Launcher, nothing in the profile", (DataMode.Portable, Path.Combine(app, "PortableData"), false, false),
                (r.Mode, r.Root, Directory.Exists(profile), Directory.Exists(chosen)));
            w.Close();
            w = Open(); Press(w, "SettingsButton"); Press(w, "DataFolder");
            // portable off: back to the per-user folder
            asked.Clear(); answer = 2; Press(w, "PortableData"); Wait(() => restarts == 3);
            r = DataLocation.Resolve(app, profile);
            Eq("window: portable off -> the per-user folder again, with the data", (DataMode.Default, before, false), (r.Mode, Tree(profile), File.Exists(Path.Combine(app, DataLocation.PortableMarker))));
            w.Close(); Tr.Apply(null);
            fired.Add("data:window-portable");
        }
        finally { try { Directory.Delete(tmp, true); } catch (IOException) { } }
    }

    // The review of the move (2026-12-24, L1-L4). Rule: a move never loses or half-loses the data, and after any
    // interruption the Launcher comes up pointing at one complete copy. Kill: the process dies at a step (an exception no
    // handler of the move catches, so nothing is undone); Start: what the Launcher does first at its next start.
    sealed class Kill : Exception { }
    static void DataReviewCases()
    {
        var tmp = Path.Combine(Path.GetTempPath(), "hp1-datareview-test-" + Guid.NewGuid().ToString("N"));
        string Code(Action a) { try { a(); return "ok"; } catch (DataLocationException e) { return e.Code; } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return "threw " + e.GetType().Name; } }
        bool Killed(Action a) { try { a(); return false; } catch (Kill) { return true; } }
        // the data of a folder: its tree without the move's own files and the pointer
        string Data(string dir) => string.Join("|", Tree(dir).Split('|').Where(l => !l.StartsWith(".hpengine-") && !l.StartsWith(DataLocation.PointerFile)));
        string Names(string dir) => !Directory.Exists(dir) ? "(none)" : string.Join("|", Directory.EnumerateFileSystemEntries(dir).Select(Path.GetFileName).OrderBy(x => x, StringComparer.Ordinal));
        try
        {
            // each case in its own folders: `p` the per-user folder, `s` the Launcher's, `c` a chosen one
            (string P, string S, string C) Case(string name)
            {
                string d = Path.Combine(tmp, name); Directory.CreateDirectory(Path.Combine(d, "stick")); Directory.CreateDirectory(Path.Combine(d, "disk"));
                return (Path.Combine(d, "profile", "HPEngine"), Path.Combine(d, "stick"), Path.Combine(d, "disk", "Data"));
            }
            (DataResolved R, List<string> Log) Start(string s, string p) { var log = DataLocation.Recover(s, p); return (DataLocation.Resolve(s, p), log); }
            DataPlan Plan(string s, string p, DataMode m, string target) => DataLocation.Check(DataLocation.Resolve(s, p), s, p, m, target);

            // ── L1: both folders hold the files a file manager drops (.DS_Store, desktop.ini, Thumbs.db)
            {
                var (p, s, c) = Case("junk"); Fill(p); string data = Data(p);
                foreach (string n in new[] { ".DS_Store", "desktop.ini", "Thumbs.db" }) { Put(Path.Combine(p, n), "source " + n); Put(Path.Combine(c, n), "target " + n); }
                data = Data(p);
                var plan = Plan(s, p, DataMode.Custom, c);
                Eq("junk: a target with only such files is empty: a move, and they are not counted", ("move", Directory.EnumerateFiles(p, "*", SearchOption.AllDirectories).Where(f => Path.GetDirectoryName(f) != p || Path.GetFileName(f) is "launcher-language.txt" or "HPEngine.log").Sum(f => new FileInfo(f).Length)), (plan.Kind, plan.Bytes));
                Eq("junk: the move goes through at the first try", "ok", Code(() => DataLocation.Relocate(plan, s, p)));
                Eq("junk: the chosen folder is in use with the data", (c, string.Join("|", data.Split('|').Where(l => !l.StartsWith(".DS_Store") && !l.StartsWith("desktop.ini") && !l.StartsWith("Thumbs.db")))),
                    (DataLocation.Resolve(s, p).Root, string.Join("|", Data(c).Split('|').Where(l => !l.StartsWith(".DS_Store") && !l.StartsWith("desktop.ini") && !l.StartsWith("Thumbs.db")))));
                Check("junk: the target's own files were not replaced, the source's not copied", new[] { ".DS_Store", "desktop.ini", "Thumbs.db" }.All(n => File.Exists(Path.Combine(c, n)) && File.ReadAllText(Path.Combine(c, n)) == "target " + n));
                fired.Add("data:junk");
            }

            // ── L2: the kill points. After each: exactly one complete copy is pointed at, nothing outside the journal's list is gone.
            {
                // (a) mid-copy into a chosen folder (the Launcher does not know it at start): the old folder stays in use and
                // whole; the leftovers do not count when the folder is chosen again and are removed by the list first
                var (p, s, c) = Case("kill-copy"); Fill(p); string data = Data(p);
                Put(Path.Combine(c, ".DS_Store"), "finder");
                var plan = Plan(s, p, DataMode.Custom, c);
                Check("kill mid-copy: killed", Killed(() => DataLocation.Relocate(plan, s, p, step: x => { if (x == "copied game/Save/save0.hp1sav") throw new Kill(); })));
                Check("kill mid-copy: a half copy and its journal are in the target", File.Exists(Path.Combine(c, DataLocation.Journal)) && File.Exists(Path.Combine(c, "game", "Save", "save0.hp1sav")) && !File.Exists(Path.Combine(c, "launcher-language.txt")));
                var (r, _) = Start(s, p);
                Eq("kill mid-copy: the old folder is in use, complete", (DataMode.Default, p, (string)null, data), (r.Mode, r.Root, r.Problem, Data(p)));
                plan = Plan(s, p, DataMode.Custom, c);
                Eq("kill mid-copy: the folder is chosen again: a move into it, not into a subfolder", ("move", c), (plan.Kind, plan.To));
                Eq("kill mid-copy: the second move goes through", "ok", Code(() => DataLocation.Relocate(plan, s, p)));
                Eq("kill mid-copy: then the chosen folder is in use, complete, no journal", (c, data, false),
                    (Start(s, p).R.Root, string.Join("|", Data(c).Split('|').Where(l => !l.StartsWith(".DS_Store"))), File.Exists(Path.Combine(c, DataLocation.Journal))));
                Eq("kill mid-copy: the target's own file is still its own", "finder", File.ReadAllText(Path.Combine(c, ".DS_Store")));

                // (b) after the copy, before the switch, into the per-user folder: rolled back at start, the chosen folder stays in use
                (p, s, c) = Case("kill-before-switch"); Fill(c); File.WriteAllText(Path.Combine(c, DataLocation.RootMarker), "x"); Put(Path.Combine(p, DataLocation.PointerFile), c + "\n"); data = Data(c);
                Put(Path.Combine(p, "notes.txt"), "the player's own file in the per-user folder");
                Eq("kill before switch: the per-user folder with a stray file is adopted, so a move goes to it only when empty", "adopt", Plan(s, p, DataMode.Default, null).Kind);
                File.Delete(Path.Combine(p, "notes.txt"));
                plan = Plan(s, p, DataMode.Default, null);
                Check("kill before switch: killed", plan.Kind == "move" && Killed(() => DataLocation.Relocate(plan, s, p, step: x => { if (x == "switch") throw new Kill(); })));
                Check("kill before switch: a complete copy and its journal are in the per-user folder", Data(p) == data && File.Exists(Path.Combine(p, DataLocation.Journal)));
                Put(Path.Combine(p, "notes.txt"), "written after the kill");
                var st = Start(s, p);
                Eq("kill before switch: the chosen folder is in use, complete", (DataMode.Custom, c, (string)null, data), (st.R.Mode, st.R.Root, st.R.Problem, Data(c)));
                Eq("kill before switch: the copy is rolled back by its list; a file that is not in the list stays", DataLocation.PointerFile + "|notes.txt", Names(p));
                Check("kill before switch: said in the log", st.Log.Count == 1 && st.Log[0].Contains("rolled back"), string.Join(" / ", st.Log));
                Eq("kill before switch: a second start does nothing", (0, data), (Start(s, p).Log.Count, Data(c)));

                // (c) after the switch, before the old copy is removed: the new folder is in use; the removal is finished at start
                (p, s, c) = Case("kill-after-switch"); Fill(p); data = Data(p);
                plan = Plan(s, p, DataMode.Custom, c);
                Check("kill after switch: killed", Killed(() => DataLocation.Relocate(plan, s, p, step: x => { if (x == "switched") throw new Kill(); })));
                Check("kill after switch: both copies and the journal are there", Data(p) == data && Data(c) == data && File.Exists(Path.Combine(c, DataLocation.Journal)));
                File.AppendAllText(Path.Combine(p, "game", "Save", "save0.hp1sav"), " (written after the kill)"); Put(Path.Combine(p, "game", "Save", "new.hp1sav"), "made after the kill");
                st = Start(s, p);
                Eq("kill after switch: the new folder is in use, complete, the journal gone", (DataMode.Custom, c, (string)null, data, false), (st.R.Mode, st.R.Root, st.R.Problem, Data(c), File.Exists(Path.Combine(c, DataLocation.Journal))));
                Eq("kill after switch: the old copy is removed by the list; a file changed since and a new one stay", "game/Save/new.hp1sav|game/Save/save0.hp1sav", string.Join("|", Data(p).Split('|').Select(l => l.Split('=')[0])));
                Check("kill after switch: said in the log", st.Log.Count == 1 && st.Log[0].Contains("finished"), string.Join(" / ", st.Log));

                // (d) in the middle of the removal of the old copy (L4): what is left of it is not a data folder to adopt
                (p, s, c) = Case("kill-in-clean"); string c2 = c + " 2"; Fill(c); File.WriteAllText(Path.Combine(c, DataLocation.RootMarker), "x"); Put(Path.Combine(p, DataLocation.PointerFile), c + "\n"); data = Data(c);
                plan = Plan(s, p, DataMode.Custom, c2);
                Check("kill in clean: killed", Killed(() => DataLocation.Relocate(plan, s, p, step: x => { if (x == "clean") throw new Kill(); })));
                Directory.Delete(Path.Combine(c, "game", "System"), true); File.Delete(Path.Combine(c, "HPEngine.log"));   // the part of the old copy the clean got to
                st = Start(s, p);
                Eq("kill in clean: the new folder is in use, complete", (c2, (string)null, data), (st.R.Root, st.R.Problem, Data(c2)));
                Eq("kill in clean: the half-removed old folder is gone, not left to be adopted", (false, "move"), (Directory.Exists(c), Plan(s, p, DataMode.Custom, c).Kind));
                fired.Add("data:kill");
            }

            // ── L2: the sequence of the review. A move into the per-user folder is killed mid-copy, its drive goes away, the
            // player takes "Use the Default Folder", plays there, adopts another folder, and later moves back.
            {
                var (p, s, c) = Case("stale"); Fill(c); File.WriteAllText(Path.Combine(c, DataLocation.RootMarker), "x"); Put(Path.Combine(p, DataLocation.PointerFile), c + "\n"); string data = Data(c);
                var plan = Plan(s, p, DataMode.Default, null);
                Check("sequence: killed mid-copy", Killed(() => DataLocation.Relocate(plan, s, p, step: x => { if (x == "copied game/System/HP.u") throw new Kill(); })));
                string away = c + " (unplugged)"; Directory.Move(c, away);
                Eq("sequence: the drive is away: said at start", "missing", Start(s, p).R.Problem);
                DataLocation.Relocate(Plan(s, p, DataMode.Default, null), s, p, false);   // "Use the Default Folder"
                var r = Start(s, p).R;
                Eq("sequence: the per-user folder is in use, with nothing of the half copy and no journal", (DataMode.Default, "", false), (r.Mode, Data(p) == "(none)" ? "" : Data(p), File.Exists(Path.Combine(p, DataLocation.Journal))));
                Eq("sequence: the data on the drive is untouched", data, Data(away));
                Fill(p); File.WriteAllText(Path.Combine(p, "game", "Save", "save0.hp1sav"), "played on the per-user folder"); string live = Data(p);   // the player plays there
                string other = Path.Combine(Path.GetDirectoryName(c), "Other"); Fill(other); File.WriteAllText(Path.Combine(other, DataLocation.RootMarker), "x");
                DataLocation.Relocate(Plan(s, p, DataMode.Custom, other), s, p); Start(s, p);   // adopts another folder
                var back = Plan(s, p, DataMode.Default, null);
                Eq("sequence: moving back finds the per-user folder's data: adopted", "adopt", back.Kind);
                Eq("sequence: no file of the per-user folder was deleted or replaced", ("ok", DataMode.Default, live), (Code(() => DataLocation.Relocate(back, s, p)), Start(s, p).R.Mode, Data(p)));

                // the same with the journal still there when the folder is live (the launcher did not get to settle it: the
                // folder was used by a game started from it): files of the list have changed -> set aside, nothing deleted
                (p, s, c) = Case("stale-live"); Fill(c); File.WriteAllText(Path.Combine(c, DataLocation.RootMarker), "x"); Put(Path.Combine(p, DataLocation.PointerFile), c + "\n");
                plan = Plan(s, p, DataMode.Default, null);
                Check("stale: killed mid-copy", Killed(() => DataLocation.Relocate(plan, s, p, step: x => { if (x == "copied game/Save/save0.hp1sav") throw new Kill(); })));
                File.WriteAllText(Path.Combine(p, "game", "Save", "save0.hp1sav"), "a newer save"); Put(Path.Combine(p, "game", "Save", "save1.hp1sav"), "another");
                live = Data(p);
                var st = Start(s, p);
                Eq("stale: a journal whose files changed deletes nothing and is set aside", (live, false, true), (Data(p), File.Exists(Path.Combine(p, DataLocation.Journal)), File.Exists(Path.Combine(p, DataLocation.Stale))));
                Check("stale: said in the log", st.Log.Count == 1 && st.Log[0].Contains("set aside") && st.Log[0].Contains(p), string.Join(" / ", st.Log));
                back = Plan(s, p, DataMode.Default, null);
                Eq("stale: the folder is taken as it is, not as an empty target", "adopt", back.Kind);
                Eq("stale: still every file", ("ok", DataMode.Default, live), (Code(() => DataLocation.Relocate(back, s, p)), Start(s, p).R.Mode, Data(p)));
                fired.Add("data:stale");

                // a complete copy that was never switched to, and the source is gone since: it may be the only copy -> kept
                (p, s, c) = Case("only-copy"); Fill(p); data = Data(p);
                plan = Plan(s, p, DataMode.Custom, c);
                Check("only copy: killed before the switch", Killed(() => DataLocation.Relocate(plan, s, p, step: x => { if (x == "switch") throw new Kill(); })));
                Directory.Delete(Path.Combine(p, "game"), true);   // the player removed the old folder's games by hand
                back = Plan(s, p, DataMode.Custom, c);
                Eq("only copy: the folder is a data folder to adopt, not leftovers to remove", "adopt", back.Kind);
                Eq("only copy: in use with every file", ("ok", c, data, true), (Code(() => DataLocation.Relocate(back, s, p)), Start(s, p).R.Root, Data(c), File.Exists(Path.Combine(c, DataLocation.Stale))));
                fired.Add("data:only-copy");
            }

            // ── L3: an I/O error on the journal's removal, after the switch: the move is done and says so
            {
                var (p, s, c) = Case("journal-io"); Fill(p); string data = Data(p);
                var plan = Plan(s, p, DataMode.Custom, c);
                string journal = Path.Combine(c, DataLocation.Journal);
                // the journal becomes something File.Delete refuses (a folder with a file in it), just before the switch
                string code = Code(() => DataLocation.Relocate(plan, s, p, step: x => { if (x == "switch") { File.Delete(journal); Put(Path.Combine(journal, "x"), "x"); } }));
                Check("journal i/o: the error was really injected", Directory.Exists(journal));
                Eq("journal i/o: the move reports success", "ok", code);
                Directory.Delete(journal, true);
                Eq("journal i/o: the new folder is in use, complete; the old one removed", (c, data, DataLocation.PointerFile), (Start(s, p).R.Root, Data(c), Names(p)));
                fired.Add("data:journal-io");
            }

            // ── L4: a pointer file that names no folder is a problem with the file named, not the default folder
            {
                var (p, s, c) = Case("pointer"); Fill(c); File.WriteAllText(Path.Combine(c, DataLocation.RootMarker), "x"); string data = Data(c);
                string pointer = Path.Combine(p, DataLocation.PointerFile);
                foreach (var (name, text) in new[] { ("empty (a power loss while it was written)", ""), ("not a folder's path", "games\n") })
                {
                    Put(pointer, text);
                    var r = DataLocation.Resolve(s, p);
                    Eq($"pointer: {name}", (DataMode.Custom, pointer, "pointer"), (r.Mode, r.Root, r.Problem));
                }
                if (!OperatingSystem.IsWindows() && !Environment.IsPrivilegedProcess)
                {
                    Put(pointer, c + "\n"); File.SetUnixFileMode(pointer, UnixFileMode.None);
                    Eq("pointer: no right to read it", (pointer, "pointer"), (DataLocation.Resolve(s, p).Root, DataLocation.Resolve(s, p).Problem));
                    File.SetUnixFileMode(pointer, UnixFileMode.UserRead | UnixFileMode.UserWrite);
                }
                Put(pointer, "");
                Eq("pointer: nothing was created or settled for it", (0, DataLocation.PointerFile), (DataLocation.Recover(s, p).Count, Names(p)));
                var locate = Plan(s, p, DataMode.Custom, c);   // "Locate Folder…"
                Eq("pointer: the data folder is located and adopted", "adopt", locate.Kind);
                DataLocation.Relocate(locate, s, p);
                Eq("pointer: in use again, untouched", (c, (string)null, data), (DataLocation.Resolve(s, p).Root, DataLocation.Resolve(s, p).Problem, Data(c)));
                Put(pointer, "");
                DataLocation.Relocate(Plan(s, p, DataMode.Default, null), s, p);   // "Use the Default Folder…"
                Eq("pointer: or the default folder is taken; the data folder untouched", (DataMode.Default, (string)null, data), (DataLocation.Resolve(s, p).Mode, DataLocation.Resolve(s, p).Problem, Data(c)));
                File.Delete(pointer);
                Eq("pointer: no file is the default folder, as before", (DataMode.Default, (string)null), (DataLocation.Resolve(s, p).Mode, DataLocation.Resolve(s, p).Problem));
                fired.Add("data:pointer");
            }

            // ── L4: a game running from the folder blocks the move whoever started it: its run journal is open as the game
            // opens it (HPEngineProgram.StartRunLog: new StreamWriter(path))
            {
                var (p, s, c) = Case("running"); Fill(p); string data = Data(p);
                var idle = Plan(s, p, DataMode.Custom, c);
                string log = Path.Combine(p, "HP2Data", "HPEngineData", "logs", "run_20261224_101010.log"); Directory.CreateDirectory(Path.GetDirectoryName(log));
                using (var game = new StreamWriter(log) { AutoFlush = true })
                {
                    game.WriteLine("[Log] journal");
                    Eq("running: the check refuses and names the folder", "game_running", Code(() => Plan(s, p, DataMode.Custom, c)));
                    Eq("running: a move planned before the game started refuses too", "game_running", Code(() => DataLocation.Relocate(idle, s, p)));
                    Check("running: nothing was created or changed", !Directory.Exists(c) && DataLocation.Resolve(s, p).Root == p);
                }
                Eq("running: after the game quit the move is planned", "move", Plan(s, p, DataMode.Custom, c).Kind);
                fired.Add("data:running");
            }
        }
        finally { try { Directory.Delete(tmp, true); } catch (IOException) { } }
    }
}
