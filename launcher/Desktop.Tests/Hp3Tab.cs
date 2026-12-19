// The HP3 tab (MainWindow.Hp3.cs, Logic.cs Hp3Scope / Hp3Release): off = the teaser (Hp3Teaser.cs has the rest); on = the
// folder check (lowercase system/ maps/ as HP3 ships them), Play with the engine's arguments, the run's error and log, the
// HP1 / HP2 tabs unchanged; and (Hp3Install) the setup view installing HP3 as HP2's: HP1Setup --game hp3, the install
// location, the setup's error, the installed copy played and removed.
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using HPEngine.Launcher;

static partial class T
{
    // The table launcher/Launcher.swift --hp3-scope prints from its mirror (test_update.sh compares): folder checks of the
    // HP3 layouts under <dir>, the data / logs / console paths, the banner and its ×.
    static IEnumerable<string> Hp3ScopeTable(string dir)
    {
        foreach (var (name, dirs, exe) in Hp3Layouts)
        {
            var r = Path.Combine(dir, name);
            foreach (var d in dirs) Directory.CreateDirectory(Path.Combine(r, d));
            if (exe != null) File.WriteAllText(Path.Combine(r, exe), "x");
            yield return $"hp3 folder {name} -> {(Hp3Scope.Why(r) == null ? "ok" : "refused")}";
        }
        var game = Path.Combine(dir, "game");
        yield return $"hp3 data={Hp3Scope.Data(game)[(dir.Length + 1)..]} datadir={Hp3Scope.DataDir(game)[(dir.Length + 1)..]} logs={Hp3Scope.LogsDir(game)[(dir.Length + 1)..]} root={Hp3Scope.RootFile(game)[(dir.Length + 1)..]} console={Hp3Scope.ConsoleLog("/d/HPEngine.log")}";
        yield return "hp3 play " + string.Join(" ", Hp3Scope.PlayArgs("/g/hp3", game)).Replace(dir, "<dir>");
        foreach (var h3 in new[] { null, "e3" }) foreach (var l in new[] { null, "eL" })
        {
            var d = Hp3Scope.Dismiss(h3, l);
            yield return $"hp3 error hp3={h3 ?? "-"} launcher={l ?? "-"} -> {Hp3Scope.Error(h3, l) ?? "-"} dismiss -> hp3={d.Hp3 ?? "-"} launcher={d.Launcher ?? "-"}";
        }
    }
    static readonly (string Name, string[] Dirs, string Exe)[] Hp3Layouts = {
        ("lower", new[] { "system", "maps" }, "system/hppoa.exe"),
        ("upper", new[] { "System", "Maps" }, "System/HPPOA.EXE"),
        ("nomaps", new[] { "system" }, "system/hppoa.exe"),
        ("noexe", new[] { "system", "maps" }, null),
        ("hp1", new[] { "System", "Maps" }, "System/HP.exe") };

    static void Hp3Tab()
    {
        var tmp = Path.Combine(Path.GetTempPath(), "hp3-tab-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var g = Path.Combine(tmp, "game"); Directory.CreateDirectory(Path.Combine(g, "System")); File.WriteAllText(Path.Combine(g, ".hp1-installed"), "edition=US 1.53: exact\n");
            var h3 = Path.Combine(tmp, "hp3");
            foreach (var d in new[] { "system", "maps" }) Directory.CreateDirectory(Path.Combine(h3, d));
            File.WriteAllText(Path.Combine(h3, "system", "hppoa.exe"), "x");
            Check("hp3 scope: an HP3 install with lowercase system/ maps/ is accepted (UEInstallPath), an HP1 one is not",
                Hp3Scope.Why(h3) == null && Hp3Scope.Why(g) != null);
            fired.Add("hp3:folder");

            // off (the release): the teaser
            Hp3Release.Available = false;
            File.WriteAllText(Hp3Scope.RootFile(g), h3);
            var w0 = new MainWindow(g, tmp, "0.1.0-beta", false); w0.Show(); Dispatcher.UIThread.RunJobs();
            w0.RaiseEvent(new Avalonia.Input.KeyEventArgs { RoutedEvent = Avalonia.Input.InputElement.KeyDownEvent, Key = Avalonia.Input.Key.D3, KeyModifiers = Avalonia.Input.KeyModifiers.Control }); Dispatcher.UIThread.RunJobs();
            Check("hp3 off: the teaser (Ctrl+3 selects it), the saved folder ignored: no Play, no Choose", Find<Button>(w0, "TabHp3") != null && Find<TextBlock>(w0, "Title")?.Text == Hp3Release.Title
                && !Find<StackPanel>(w0, "Hp3Panel").IsVisible && Find<Button>(w0, "Hp3Play") == null && Find<Button>(w0, "Hp3ChooseFolder") == null);
            w0.Close(); fired.Add("hp3:off");

            Hp3Release.Available = true;
            File.Delete(Hp3Scope.RootFile(g));
            var w = new MainWindow(g, tmp, "0.1.0-beta", false); w.Show(); Dispatcher.UIThread.RunJobs();
            void Click(string n) { Find<Button>(w, n)?.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs(); }
            Check("hp3 on: the HP3 tab, HP1 selected first", Find<Button>(w, "TabHp3") != null && Find<StackPanel>(w, "ReadyPanel").IsVisible);
            Click("TabHp3");
            Check("hp3 tab: no folder -> the setup view (drop zone, Choose files gold), HP1's ready and HP2's panels hidden", Find<StackPanel>(w, "SetupPanel").IsVisible
                && !Find<StackPanel>(w, "Hp3Panel").IsVisible && Find<Button>(w, "ChooseButton") is { IsVisible: true } c3 && c3.Classes.Contains("gold")
                && Find<TextBlock>(w, "Status").Text == "Not installed" && Find<TextBlock>(w, "Title").Text == Hp3Release.Title
                && !Find<StackPanel>(w, "ReadyPanel").IsVisible && !Find<StackPanel>(w, "Hp2Panel").IsVisible);
            File.WriteAllText(Hp3Scope.RootFile(g), h3);
            Click("TabHp1"); Click("TabHp3");
            Check("hp3 tab: a chosen folder -> Play", Find<Button>(w, "Hp3Play") is { IsEnabled: true } p3 && p3.Classes.Contains("gold"));
            w.Pad(PadMap.LB); Dispatcher.UIThread.RunJobs();
            Check("hp3 tab: pad LB goes to HP2", Find<StackPanel>(w, "Hp2Panel").IsVisible || Find<StackPanel>(w, "SetupPanel").IsVisible);
            w.Pad(PadMap.RB); Dispatcher.UIThread.RunJobs();
            Check("hp3 tab: pad RB on HP2 comes back", Find<StackPanel>(w, "Hp3Panel").IsVisible);
            fired.Add("hp3:tab");
            if (!OperatingSystem.IsWindows())
            {
                // a stand-in engine: records its arguments, says what the HP3 window refusal says, exits 4
                var exe = Path.Combine(tmp, "HPEngine", "HPEngine"); Directory.CreateDirectory(Path.GetDirectoryName(exe));
                File.WriteAllText(exe, "#!/bin/sh\nprintf '%s\\n' \"$@\" > \"$0.args.tmp\" && mv \"$0.args.tmp\" \"$0.args\"\necho '[HP3] the game window is not ported yet' >&2\nexit 4\n");
                File.SetUnixFileMode(exe, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                Click("Hp3Play");
                for (int i = 0; i < 500 && (!File.Exists(exe + ".args") || Find<TextBlock>(w, "ErrorText").Text == null); i++) { Thread.Sleep(20); Dispatcher.UIThread.RunJobs(); }
                Eq("hp3 tab: Play starts HPEngine on the HP3 folder with its data dir", $"--root|{h3}|--launched-by-launcher|--hp3-data|{Path.Combine(tmp, "HP3Data")}",
                    File.Exists(exe + ".args") ? string.Join("|", File.ReadAllLines(exe + ".args")) : "-");
                Eq("hp3 tab: the run's error with the engine's line", "The game stopped with an error (code 4).\n[HP3] the game window is not ported yet", Find<TextBlock>(w, "ErrorText").Text);
                Check("hp3 tab: Open log = the console capture HPEngine-HP3.log", Find<Button>(w, "OpenLogButton").IsVisible && w.LogToOpen().EndsWith("HPEngine-HP3.log", StringComparison.Ordinal) && File.Exists(w.LogToOpen()));
                Click("TabHp1");
                Check("hp3 tab: its error is not shown on HP1", Find<TextBlock>(w, "ErrorText").Text == null);
                Click("TabHp3"); Click("DismissButton");
                Check("hp3 tab: × clears it", Find<TextBlock>(w, "ErrorText").Text == null);
                fired.Add("hp3:play");
            }
            Check("hp3 tab: the HP3 folder is not written", Directory.GetFileSystemEntries(h3, "*", SearchOption.AllDirectories).Length == 3);

            // Settings on the HP3 tab: every row of HP1 / HP2 (author 2026-12-13), Change game folder for a chosen folder
            Find<Button>(w, "SettingsButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs();
            Button Item(string n) => Find<Button>(w, n);
            Check("hp3 settings: Open saved games, Open logs, Install again, Change game folder, Reset settings, Reset gamepad and Remove game shown and enabled",
                new[] { "OpenSaves", "OpenLogs", "InstallAgain", "Hp3Folder", "ResetSettings", "ResetPad", "RemoveGame" }.All(n => Item(n) is { IsEffectivelyVisible: true, IsEnabled: true }));
            Check("hp3 settings: no Mods row in its Game card", !Find<Button>(w, "ModsRow").IsVisible && Find<Border>(w, "SettingsGame").IsEffectivelyVisible);
            fired.Add("hp3:menu");

            // Remove game on HP3 forgets the chosen folder (hp3-root.txt), the HP3 files untouched; the tab asks for a folder again
            Item("RemoveGame").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs();
            var dlg = w.OwnedWindows.FirstOrDefault();
            dlg?.GetLogicalDescendants().OfType<Button>().FirstOrDefault(b => b.Content as string == "Remove")?.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            for (int i = 0; i < 100 && File.Exists(Hp3Scope.RootFile(g)); i++) { Thread.Sleep(10); Dispatcher.UIThread.RunJobs(); }
            Find<Button>(w, "SettingsBack").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs();
            Check("hp3 remove: the folder forgotten, its files untouched, the setup view again",
                dlg != null && !File.Exists(Hp3Scope.RootFile(g)) && Directory.GetFileSystemEntries(h3, "*", SearchOption.AllDirectories).Length == 3 && Find<StackPanel>(w, "SetupPanel").IsVisible);
            fired.Add("hp3:remove");
            w.Close();

            // HP1 installed in a folder the player chose (issue #17): HP3's state stays beside the data directory, not that folder
            var chosen = Path.Combine(tmp, "chosen-hp1"); Directory.CreateDirectory(Path.Combine(chosen, "System")); File.WriteAllText(Path.Combine(chosen, ".hp1-installed"), "edition=US 1.53: exact\n");
            DataDir.SetHp1(g, chosen);
            File.WriteAllText(Hp3Scope.RootFile(g), h3);
            var w2 = new MainWindow(g, tmp, "0.1.0-beta", false); w2.Show(); Dispatcher.UIThread.RunJobs();
            Find<Button>(w2, "TabHp3").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs();
            Check("hp3 with a chosen HP1 folder: the HP3 folder still found beside the data directory, logs there",
                Find<Button>(w2, "Hp3Play") != null && w2.LogToOpen().StartsWith(tmp, StringComparison.Ordinal) && !w2.LogToOpen().StartsWith(chosen, StringComparison.Ordinal));
            w2.Close();
            fired.Add("hp3:chosen-hp1");

            // issue #17: the Launcher unpacked into the player's HP3 folder plays that copy on the HP3 tab (Remove off, the folder
            // never forgotten or written); the HP1 and HP2 tabs do not take it
            File.Delete(Hp3Scope.RootFile(g));
            File.WriteAllText(Path.Combine(h3, "system", "HGame.u"), "x");   // as HP3 ships it: not an HP2 folder for that (OwnHp2)
            var w3 = new MainWindow(g, h3, "0.1.0-beta", false); w3.Show(); Dispatcher.UIThread.RunJobs();
            Find<Button>(w3, "TabHp3").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs();
            w3.Add(Path.Combine(tmp, "HP3 CD"));
            Find<Button>(w3, "SettingsButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs();
            Button Item3(string n) => Find<Button>(w3, n);
            bool rows3 = Item3("RemoveGame") is { IsEnabled: false } && Item3("Hp3Folder") is { IsVisible: false } && Item3("InstallAgain") is { IsVisible: false };
            Find<Button>(w3, "SettingsBack").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs();
            Check("hp3 own: unpacked into an HP3 folder -> Play on the HP3 tab, Remove off, no Change folder or Install again, a dropped copy "
                + "ignored; not HP1's or HP2's (its System/HGame.u)",
                Find<Button>(w3, "Hp3Play") != null && rows3
                && !Find<StackPanel>(w3, "SetupPanel").IsVisible && !DataDir.OwnGame(h3, g) && !DataDir.OwnHp2(h3) && Directory.GetFileSystemEntries(h3, "*", SearchOption.AllDirectories).Length == 4);
            w3.Close();
            fired.Add("hp3:own");
        }
        finally { Hp3Release.Available = false; Directory.Delete(tmp, true); }
    }

    // The HP3 tab installing HP3 (a stand-in HP1Setup): the setup view, Install location… (hp3-dir.txt), HP1Setup --game hp3 --dest
    // the chosen folder, the tabs held while it runs, the installed copy played (Play, the edition chip as HP2's), the setup's
    // ERROR on the HP3 tab only, Install again from the Menu, and Remove game removing the installed copy (its Save and
    // HPEngineData kept, HP3's own saves and settings beside it kept) and forgetting a chosen folder too.
    static void Hp3Install()
    {
        if (OperatingSystem.IsWindows()) return;   // the stand-in HP1Setup is a shell script
        var tmp = Path.Combine(Path.GetTempPath(), "hp3-install-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            Hp3Release.Available = true;
            var g = Path.Combine(tmp, "game"); Directory.CreateDirectory(g); File.WriteAllText(Path.Combine(g, ".hp1-installed"), "edition=US 1.53: exact\n");
            Eq("hp3 dir: no setting -> <HP3Data>/game", Path.Combine(tmp, "HP3Data", "game"), DataDir.Hp3(g));
            var setup = Path.Combine(tmp, "HPEngine", "HP1Setup"); Directory.CreateDirectory(Path.GetDirectoryName(setup));
            // an ERROR for a source named "HP1 CD" (another game's copy), else the steps, the edition and the copy
            File.WriteAllText(setup, "#!/bin/sh\nprintf '%s\\n' \"$@\" > \"$0.args\"\nwhile [ \"$1\" != --dest ]; do shift; done; d=$2\n"
                + "case \"$3\" in *'HP1 CD') echo STEP find; echo STEP check; echo \"ERROR other_game This is Harry Potter and the Philosopher's Stone (2001).\"; exit 2 ;; esac\n"
                + "echo STEP find; echo STEP unpack; echo STEP check; echo 'EDITION HP3_RU_EA RU EA: supported'; echo STEP copy; echo PROGRESS 50\nread x < \"$0.go\" 2> /dev/null || sleep 1\n"
                + "mkdir -p \"$d/System\" \"$d/Maps\" \"$d/Save\"; echo x > \"$d/System/Engine.dll\"; echo s > \"$d/Save/mine\"\n"
                + "printf 'data=HP3_RU_EA\\nedition=RU EA: supported\\n' > \"$d/.hp1-installed\"; echo \"DONE $d\"\n");
            File.SetUnixFileMode(setup, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            var w = new MainWindow(g, tmp, "1.3.0", false); w.Show(); Dispatcher.UIThread.RunJobs();
            void Click(string n) { Find<Button>(w, n)?.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs(); }
            Click("TabHp3");
            Check("hp3 install: not installed -> the setup view with the location row (<HP3Data>/game)", Find<StackPanel>(w, "SetupPanel").IsVisible
                && Find<Button>(w, "InstallDirButton").IsEffectivelyVisible && Find<TextBlock>(w, "InstallDirText").Text == Path.Combine(tmp, "HP3Data", "game"));
            var chosen = Path.Combine(tmp, "My Games", "HP3"); Directory.CreateDirectory(chosen);
            w.InstallDir(chosen);
            Check("hp3 install: Install location chosen -> shown and kept in hp3-dir.txt, HP1's and HP2's untouched",
                Find<TextBlock>(w, "InstallDirText").Text == chosen && DataDir.Hp3(g) == chosen && File.Exists(Path.Combine(tmp, "hp3-dir.txt"))
                && DataDir.Hp1(g) == g && !File.Exists(DataDir.Hp2File(g)));
            fired.Add("hp3:install-dir");

            // another game's copy: the setup's ERROR on the HP3 tab, not on HP1's
            w.Add(Path.Combine(tmp, "HP1 CD"));
            Click("InstallButton");
            for (int i = 0; i < 300 && Find<TextBlock>(w, "ErrorText").Text == null; i++) { Thread.Sleep(20); Dispatcher.UIThread.RunJobs(); }
            Check("hp3 install: the setup's ERROR shown on the HP3 tab, nothing installed", Find<TextBlock>(w, "ErrorText").Text?.StartsWith("This is Harry Potter and the Philosopher's Stone") == true
                && Find<StackPanel>(w, "SetupPanel").IsVisible && !File.Exists(Path.Combine(chosen, ".hp1-installed")), "error=" + Find<TextBlock>(w, "ErrorText").Text);
            Click("TabHp1");
            Check("hp3 install: its ERROR not on HP1's tab", Find<TextBlock>(w, "ErrorText").Text == null && Find<StackPanel>(w, "ReadyPanel").IsVisible);
            Click("TabHp3");
            fired.Add("hp3:setup-error");

            w.Add(Path.Combine(tmp, "HP3 CD.iso"));
            Check("hp3 install: files chosen -> Install", Find<Button>(w, "InstallButton") is { IsVisible: true, IsEnabled: true });
            Click("InstallButton");
            for (int i = 0; i < 250 && Find<ProgressBar>(w, "ProgressBar").Value < 0.5; i++) { Thread.Sleep(20); Dispatcher.UIThread.RunJobs(); }
            Click("TabHp1");
            Check("hp3 install: running, the tabs stay (HP3 installing, its tab selected)", Find<StackPanel>(w, "SetupPanel").IsVisible && Find<TextBlock>(w, "Title").Text == Hp3Release.Title
                && Find<TextBlock>(w, "Status").Text == "Installing…" && Find<Button>(w, "TabHp3").Classes.Contains("on") && !Find<Button>(w, "TabHp1").Classes.Contains("on"));
            for (int i = 0; i < 300 && Find<Button>(w, "Hp3Play") == null; i++) { Thread.Sleep(20); Dispatcher.UIThread.RunJobs(); }
            Eq("hp3 install: HP1Setup --game hp3 into the chosen location", $"--game|hp3|--dest|{chosen}|{Path.Combine(tmp, "HP3 CD.iso")}",
                File.Exists(setup + ".args") ? string.Join("|", File.ReadAllLines(setup + ".args")) : "-");
            Check("hp3 install: done -> Play on the installed copy, no folder beside the status, no edition chip for a known edition", Find<Button>(w, "Hp3Play") is { IsEnabled: true }
                && !Find<StackPanel>(w, "SetupPanel").IsVisible && !Find<TextBlock>(w, "MetaExtra").IsVisible && !Find<TextBlock>(w, "EditionText").IsEffectivelyVisible);
            fired.Add("hp3:install");

            Find<Button>(w, "SettingsButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs();
            Button Item(string n) => Find<Button>(w, n);
            Check("hp3 install settings: Install again and Remove game, no Change game folder (an installed copy)", Item("InstallAgain") is { IsVisible: true, IsEnabled: true }
                && Item("RemoveGame") is { IsVisible: true, IsEnabled: true } && Item("Hp3Folder") is { IsVisible: false });
            Find<Button>(w, "SettingsBack").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs();
            w.Add(Path.Combine(tmp, "other"));
            Check("hp3 install: files chosen again -> the setup view, Install Again", Find<StackPanel>(w, "SetupPanel").IsVisible
                && ((StackPanel)Find<Button>(w, "InstallButton").Content).Children.OfType<TextBlock>().Any(t => t.Text == "Install Again"));
            Click("ClearButton");

            // Remove game: the installed copy goes (its Save and HPEngineData kept), a chosen folder is forgotten, HP3's saves kept
            var h3 = Path.Combine(tmp, "hp3"); foreach (var d in new[] { "system", "maps" }) Directory.CreateDirectory(Path.Combine(h3, d));
            File.WriteAllText(Path.Combine(h3, "system", "hppoa.exe"), "x"); File.WriteAllText(Hp3Scope.RootFile(g), h3);
            Directory.CreateDirectory(Hp3Scope.SaveDir(g)); File.WriteAllText(Path.Combine(Hp3Scope.SaveDir(g), "slot"), "s");
            Find<Button>(w, "SettingsButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs();
            Item("RemoveGame").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs();
            var dlg = w.OwnedWindows.FirstOrDefault();
            dlg?.GetLogicalDescendants().OfType<Button>().FirstOrDefault(b => b.Content as string == "Remove")?.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            for (int i = 0; i < 100 && File.Exists(Path.Combine(chosen, ".hp1-installed")); i++) { Thread.Sleep(10); Dispatcher.UIThread.RunJobs(); }
            Find<Button>(w, "SettingsBack").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs();
            Check("hp3 remove copy: the copy removed (Save kept), the chosen folder forgotten, HP3's saves kept, the setup view again",
                dlg != null && !File.Exists(Path.Combine(chosen, ".hp1-installed")) && !Directory.Exists(Path.Combine(chosen, "System")) && File.Exists(Path.Combine(chosen, "Save", "mine"))
                && !File.Exists(Hp3Scope.RootFile(g)) && File.Exists(Path.Combine(Hp3Scope.SaveDir(g), "slot")) && File.Exists(Path.Combine(h3, "system", "hppoa.exe"))
                && Find<StackPanel>(w, "SetupPanel").IsVisible);
            fired.Add("hp3:remove-copy");
            w.Close();
        }
        finally { Hp3Release.Available = false; Directory.Delete(tmp, true); }
    }
}
