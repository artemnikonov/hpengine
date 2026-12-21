// The HP3 tab of the launcher (D-93), behind Logic.cs Hp3Release. Off (a build without HP3): the window in HP3's palette, its
// title and "Not in this build"; nothing to set up, play or remove, Settings with the Launcher card only. On:
// as the HP2 tab, the setup view installing HP3 (HP1Setup --game hp3 into DataDir.Hp3; author 2026-12-13: every way HP1 and
// HP2 install) or a chosen installed folder (Logic.cs Hp3Scope), then Play and the run's logs. No front end: HP3 starts at its
// own menu map (the engine reads [URL] LocalMap).
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Glyph = Avalonia.Controls.Shapes.Path;

namespace HPEngine.Launcher;

public sealed partial class MainWindow
{
    bool _hp3Tab;
    string _hp3Error, _hp3RunError;
    string[] _hp3RunLogsBefore;
    readonly StackPanel _hp3Panel = new() { Name = "Hp3Panel", Spacing = 12, IsVisible = false, Margin = new Thickness(0, 22, 0, 0) };
    readonly Button _tabHp3 = new() { Name = "TabHp3" };
    // HP3's install root (HP1Setup --game hp3: <HP3Data>/game or the chosen install location), installed once its marker is written.
    string Hp3Game => DataDir.Hp3(_home);
    bool Hp3Installed => File.Exists(Path.Combine(Hp3Game, ".hp1-installed"));
    // The game the tab plays: unpacked into the player's HP3 folder (issue #17, as HP1's _own and HP2's OwnHp2): that copy, never
    // another tab's; else the installed copy; else the chosen HP3 folder. Off (the teaser): none.
    string Hp3Root => !Hp3Release.Available ? null : OwnHp3 ? _appDir : Hp3Installed ? Hp3Game : Hp3Scope.Root(_home);
    bool OwnHp3 => Hp3Release.Available && Hp3Scope.Why(_appDir) == null;

    Button BuildHp3Tab()
    {
        _tabHp3.Classes.Add("tab");
        _tabHp3.Content = TabContent("Harry Potter 3");
        _tabHp3.Click += (_, _) => { if (_running) return; SwitchTo(false, true); _modsOpen = false; Refresh(); };
        return _tabHp3;
    }

    // Settings → "Change Game Folder…" (no installed copy): an installed HP3 played where it is, as HP2's.
    async Task Hp3ChooseFolder()
    {
        foreach (var f in await StorageProvider.OpenFolderPickerAsync(new() { Title = Tr.T("Installed " + Hp3Scope.Title) }))
            if (f.TryGetLocalPath() is { } p)
            {
                if (Hp3Scope.Why(p) is string why) { _hp3Error = $"Not an installed HP3 game folder ({why}): {p}"; break; }
                try { File.WriteAllText(Hp3Scope.RootFile(_home), p); _hp3Error = null; } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _hp3Error = e.Message; }
            }
        Refresh();
    }

    void RefreshHp3()
    {
        _setupPanel.IsVisible = _readyPanel.IsVisible = _modsPage.IsVisible = _actions.IsVisible = _resumeNote.IsVisible = _hp2Panel.IsVisible = false;
        _modsOpen = false;   // HP3 has no Mods page
        if (!Hp3Release.Available)   // the teaser: the title alone
        {
            _hp3Panel.IsVisible = false; _hero.IsVisible = true;
            _title.Text = Tr.T(Hp3Release.Title); _chipBox.IsVisible = _metaExtra.IsVisible = _heroSub.IsVisible = false;
            Status(Tr.T("Not in this build"), Th.Dim, false);   // no promise (DECISIONS 2026-12-17)
            _primary = null;
            UpdateBanners();
            return;
        }
        _title.Text = Tr.T(Hp3Scope.Title); _chipBox.IsVisible = false;
        var root = Hp3Root;
        if (root == null || _running || _inputs.Count > 0)
        {
            // Not installed, or files chosen to install (again): HP1's setup view, installing HP3 (HP1Setup --game hp3), as HP2's.
            _hp3Panel.IsVisible = _metaExtra.IsVisible = false; _hero.IsVisible = _setupPanel.IsVisible = _actions.IsVisible = true;
            if (_running) Status(Tr.T("Installing…"), Th.Title); else if (Hp3Installed) Status(Tr.T("Ready to play"), Th.Ok); else Status(Tr.T("Not installed"), Th.Dim, false);
            _heroSub.Text = Tr.T("Set up once from your own copy of the game. Nothing of the game is included."); _heroSub.IsVisible = !Hp3Installed && !_running;
            RefreshSetup(Hp3Installed, true, false);
            return;
        }
        _hero.IsVisible = _hp3Panel.IsVisible = _readyPanel.IsVisible = true;   // Play and the game card (Language; no Mods row)
        RefreshSetup(Hp3Installed, false, false);   // the edition chip (an installed copy), as HP2's
        Status(Tr.T(_playing ? "Playing" : "Ready to play"), Th.Ok);
        _heroSub.IsVisible = false;
        _metaExtra.IsVisible = false;   // no game folder beside the status (author 2026-12-14)
        UpdateBanners();
        _hp3Panel.Children.Clear();
        var b = new Button { Name = "Hp3Play", IsEnabled = !_playing, Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, HorizontalAlignment = HorizontalAlignment.Center, Children = {
            new Glyph { Data = Geometry.Parse("M0,0 L11,7 L0,14 Z"), Fill = Th.OnAccent, VerticalAlignment = VerticalAlignment.Center, IsVisible = !_playing },
            new TextBlock { Text = Tr.T(_playing ? "Playing…" : "Play") } } } };
        b.Click += (_, _) => Hp3Play(root);
        b.Classes.Add("gold"); b.HorizontalAlignment = HorizontalAlignment.Left;
        _hp3Panel.Children.Add(b);
        _primary = b;
    }

    // HPEngine on the HP3 folder, its settings and logs in <HP3Data>/HPEngineData (Hp3Scope.PlayArgs), as HP2's Hp2Play.
    void Hp3Play(string root)
    {
        if (_playing) return;
        if (!File.Exists(Exe("HPEngine"))) { _hp3Error = $"HPEngine was not found (the HPEngine folder must stay next to the Launcher) ({Exe("HPEngine")})."; Refresh(); return; }
        try
        {
            var logFile = Hp3Scope.ConsoleLog(LogFile(false));
            Directory.CreateDirectory(Path.GetDirectoryName(logFile));
            var log = new StreamWriter(new FileStream(logFile, FileMode.Create, FileAccess.Write, FileShare.ReadWrite)) { AutoFlush = true };   // the run's own console output, as Play's
            var psi = new ProcessStartInfo(Exe("HPEngine")) { WorkingDirectory = root, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true, UseShellExecute = false, CreateNoWindow = true };
            foreach (var a in Hp3Scope.PlayArgs(root, _home)) psi.ArgumentList.Add(a);
            psi.Environment.TryAdd("DOTNET_GCgen0size", "0x1000000");   // HP3 only: a 16 MB gen0 budget (DECISIONS 2026-12-12 "HP3 GC gen0 budget", 2026-12-21 16 MB); a value the user set wins
            var said = new List<string>();
            _hp3RunLogsBefore = GameScope.RunLogs(Hp3Scope.LogsDir(_home));
            var p = Process.Start(psi); _play = p; p.StandardInput.Close();
            p.OutputDataReceived += (_, e) => { lock (log) if (e.Data != null) { log.WriteLine(e.Data); said.Add(e.Data); } };
            p.ErrorDataReceived += (_, e) => { lock (log) if (e.Data != null) { log.WriteLine(e.Data); said.Add(e.Data); } };
            p.BeginOutputReadLine(); p.BeginErrorReadLine();
            _playing = true; _hp3Error = null;
            _ = Task.Run(async () =>
            {
                await p.WaitForExitAsync(); lock (log) log.Dispose();
                Dispatcher.UIThread.Post(() =>
                {
                    _playing = false;
                    lock (log) _warning = EngineError.RunWarning(said);
                    if (p.ExitCode != 0) lock (log) _hp3Error = _hp3RunError = EngineError.Banner(said, p.ExitCode);
                    Refresh();
                });
            });
        }
        catch (Exception e) { _hp3Error = e.Message; }
        Refresh();
    }
}
