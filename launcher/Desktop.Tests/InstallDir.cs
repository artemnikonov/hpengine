// HP1's install location (issue #17): the folder the player chose (DataDir.Hp1, <data>/HPEngine/hp1-dir.txt), used by the
// install (HP1Setup --dest), later starts and the logs; HP2's data and the console log stay under the data directory; a game
// installed in the default folder keeps working with no setting; a folder holding an installed game is used where it is.
// HP2 the same (DataDir.Hp2, hp2-dir.txt, default <HP2Data>/game); its saves, settings and logs stay in <HP2Data>.
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using HPEngine.Launcher;

static partial class T
{
    static void InstallDirCases()
    {
        var tmp = Path.Combine(Path.GetTempPath(), "hp1-installdir-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var data = Path.Combine(tmp, "data", "HPEngine"); var home = Path.Combine(data, "game");
            Eq("dir: no setting -> the data directory's game/", home, DataDir.Hp1(home));
            Directory.CreateDirectory(data); File.WriteAllText(DataDir.Hp1File(home), "relative/dir");
            Eq("dir: a relative setting is ignored", home, DataDir.Hp1(home));
            var chosen = Path.Combine(tmp, "My Games", "HP1"); Directory.CreateDirectory(chosen);
            DataDir.SetHp1(home, chosen);
            Eq("dir: the chosen folder, beside hp2-root.txt", (Path.Combine(data, "hp1-dir.txt"), chosen), (DataDir.Hp1File(home), DataDir.Hp1(home)));
            File.Delete(DataDir.Hp1File(home));
            fired.Add("dir:rule");

            // an old install in the default folder, no setting: ready as before, no location row
            Directory.CreateDirectory(home); File.WriteAllText(Path.Combine(home, ".hp1-installed"), "edition=US 1.53: exact\n");
            var w = new MainWindow(home, tmp, "1.2.1", false); w.Show(); Dispatcher.UIThread.RunJobs();
            Check("dir: default install ready, no location row", Find<Button>(w, "PlayButton").IsVisible && !Find<DockPanel>(w, "InstallDirRow").IsEffectivelyVisible);
            w.Close();
            File.Delete(Path.Combine(home, ".hp1-installed"));

            if (OperatingSystem.IsWindows()) return;   // the stand-in HP1Setup is a shell script
            var setup = Path.Combine(tmp, "HPEngine", "HP1Setup"); Directory.CreateDirectory(Path.GetDirectoryName(setup));
            File.WriteAllText(setup, "#!/bin/sh\nprintf '%s\\n' \"$@\" > \"$0.args\"\nwhile [ \"$1\" != --dest ]; do shift; done; d=$2\n"
                + "echo STEP find; echo STEP check; echo 'EDITION US153 US 1.53: exact'; echo STEP copy\n"
                + "mkdir -p \"$d/System\" \"$d/Maps\"; printf 'edition=US 1.53: exact\\n' > \"$d/.hp1-installed\"; echo \"DONE $d\"\n");
            File.SetUnixFileMode(setup, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            w = new MainWindow(home, tmp, "1.2.1", false); w.Show(); Dispatcher.UIThread.RunJobs();
            Check("dir: not installed -> the location row, the default shown", Find<Button>(w, "InstallDirButton").IsEffectivelyVisible
                && Find<TextBlock>(w, "InstallDirText").Text == home);
            w.InstallDir(chosen);
            Check("dir: chosen -> shown and kept in the settings", Find<TextBlock>(w, "InstallDirText").Text == chosen && DataDir.Hp1(home) == chosen);
            w.Add(Path.Combine(tmp, "CD"));
            Find<Button>(w, "InstallButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs();
            for (int i = 0; i < 300 && !Find<Button>(w, "PlayButton").IsVisible; i++) { Thread.Sleep(20); Dispatcher.UIThread.RunJobs(); }
            Eq("dir: HP1Setup --dest the chosen folder", $"--dest|{chosen}|{Path.Combine(tmp, "CD")}", File.Exists(setup + ".args") ? string.Join("|", File.ReadAllLines(setup + ".args")) : "-");
            Check("dir: installed there -> ready, the row gone, nothing in the default folder", Find<Button>(w, "PlayButton").IsVisible && !Find<DockPanel>(w, "InstallDirRow").IsEffectivelyVisible
                && !Directory.EnumerateFileSystemEntries(home).Any());
            Eq("dir: HP1's logs in the chosen folder", Path.Combine(chosen, "HPEngineData", "logs"), w.LogToOpen());
            w.Close();
            w = new MainWindow(home, tmp, "1.2.1", false); w.Show(); Dispatcher.UIThread.RunJobs();
            Check("dir: a later start uses the chosen folder", Find<Button>(w, "PlayButton").IsVisible);
            Find<Button>(w, "TabHp2").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs();
            Eq("dir: HP2's logs stay under the data directory", GameScope.LogsDir(home, true), w.LogToOpen());
            w.Close();
            fired.Add("dir:window");

            // the player moved the game: not installed at the old place, the new place chosen -> that game, nothing moved
            var moved = Path.Combine(tmp, "Moved"); Directory.Move(chosen, moved);
            w = new MainWindow(home, tmp, "1.2.1", false); w.Show(); Dispatcher.UIThread.RunJobs();
            Check("dir: moved away -> not installed, the location row", !Find<Button>(w, "PlayButton").IsVisible && Find<Button>(w, "InstallDirButton").IsEffectivelyVisible);
            w.InstallDir(moved);
            Check("dir: the moved folder chosen -> ready there", Find<Button>(w, "PlayButton").IsVisible && DataDir.Hp1(home) == moved && !Directory.Exists(chosen));
            w.Close();
            fired.Add("dir:moved");

            // HP2 the same way (hp2-dir.txt, else <HP2Data>/game); its saves, settings and logs stay in <HP2Data>
            var hp2Default = Path.Combine(data, "HP2Data", "game");
            Eq("dir2: no setting -> <HP2Data>/game", hp2Default, DataDir.Hp2(home));
            var chosen2 = Path.Combine(tmp, "My Games", "HP2"); Directory.CreateDirectory(chosen2);
            File.WriteAllText(setup, "#!/bin/sh\nprintf '%s\\n' \"$@\" > \"$0.args\"\nwhile [ \"$1\" != --dest ]; do shift; done; d=$2\n"
                + "echo STEP find; echo STEP check; echo 'EDITION HP2_RU_EA RU EA: supported'; echo STEP copy\n"
                + "mkdir -p \"$d/System\" \"$d/Maps\"; echo x > \"$d/System/Engine.dll\"\n"
                + "printf '[IDDIALOG_FrontEndPageMainMenu]\\nIDC_NewGame=New Game\\nIDC_LoadGame=Load Game\\n' > \"$d/System/Startup.int\"\n"
                + "printf 'data=HP2_RU_EA\\nedition=RU EA: supported\\n' > \"$d/.hp1-installed\"; echo \"DONE $d\"\n");
            File.Delete(setup + ".args");
            w = new MainWindow(home, tmp, "1.2.1", false); w.Show(); Dispatcher.UIThread.RunJobs();
            Find<Button>(w, "TabHp2").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs();
            Check("dir2: HP2 not installed -> the location row in the drop zone, the default shown", Find<Button>(w, "InstallDirButton").IsEffectivelyVisible
                && Find<TextBlock>(w, "InstallDirText").Text == hp2Default && Avalonia.LogicalTree.LogicalExtensions.FindLogicalAncestorOfType<Grid>(Find<DockPanel>(w, "InstallDirRow")) == Avalonia.LogicalTree.LogicalExtensions.FindLogicalAncestorOfType<Grid>(Find<Button>(w, "ChooseButton")));
            w.InstallDir(chosen2);
            Check("dir2: chosen -> shown and kept in the settings, HP1's untouched", Find<TextBlock>(w, "InstallDirText").Text == chosen2
                && DataDir.Hp2(home) == chosen2 && DataDir.Hp1(home) == moved);
            w.Add(Path.Combine(tmp, "HP2 CD"));
            Find<Button>(w, "InstallButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs();
            for (int i = 0; i < 300 && Find<Button>(w, "Hp2NewGame") == null; i++) { Thread.Sleep(20); Dispatcher.UIThread.RunJobs(); }
            Eq("dir2: HP1Setup --game hp2 --dest the chosen folder", $"--game|hp2|--dest|{chosen2}|{Path.Combine(tmp, "HP2 CD")}", File.Exists(setup + ".args") ? string.Join("|", File.ReadAllLines(setup + ".args")) : "-");
            Check("dir2: installed there -> the HP2 menu, nothing in <HP2Data>/game", Find<Button>(w, "Hp2NewGame") != null && !Directory.Exists(hp2Default));
            Eq("dir2: HP2's logs stay in <HP2Data>", GameScope.LogsDir(home, true), w.LogToOpen());
            w.Close();
            w = new MainWindow(home, tmp, "1.2.1", false); w.Show(); Dispatcher.UIThread.RunJobs();
            Find<Button>(w, "TabHp2").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs();
            Check("dir2: a later start uses the chosen folder", Find<Button>(w, "Hp2NewGame") != null);
            w.Close();
            fired.Add("dir2:window");

            var moved2 = Path.Combine(tmp, "Moved2"); Directory.Move(chosen2, moved2);
            w = new MainWindow(home, tmp, "1.2.1", false); w.Show(); Dispatcher.UIThread.RunJobs();
            Find<Button>(w, "TabHp2").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs();
            Check("dir2: moved away -> not installed, the location row", Find<Button>(w, "Hp2NewGame") == null && Find<Button>(w, "InstallDirButton").IsEffectivelyVisible);
            w.InstallDir(moved2);
            Check("dir2: the moved folder chosen -> the HP2 menu there", Find<Button>(w, "Hp2NewGame") != null && DataDir.Hp2(home) == moved2);
            w.Close();
            fired.Add("dir2:moved");
        }
        finally { Directory.Delete(tmp, true); }
    }
}
