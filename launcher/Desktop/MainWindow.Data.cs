// The data folder and portable mode (issue #28, DECISIONS 2026-12-23; the rules: hpengine/packaging/DataLocation.cs). One
// row in Settings' Launcher card ("Data Folder", its mode as the value) opens this page — the same on every tab: where the
// data is, Open / Change / back to the default, and portable mode on or off. A change is checked first, confirmed with both
// folders and the size named, shown with its progress and a Cancel, and ends with a restart of the Launcher, which then
// derives every path from the new folder. MIRROR: launcher/Launcher.swift dataView.
// DataProblemWindow: shown INSTEAD of the Launcher when the data folder cannot be used at start (its drive is not connected,
// a portable drive is write-protected): it says so and offers Try Again / Locate / the default folder; nothing is created.
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using HPEngine.Packaging;

namespace HPEngine.Launcher;

public sealed partial class MainWindow
{
    readonly StackPanel _dataPage = new() { Name = "DataPage", IsVisible = false };
    readonly Button _dataRow = new() { Name = "DataFolder" }, _dataBack = new() { Name = "DataBack" }, _dataOpenRow = new() { Name = "OpenData" }, _dataChange = new() { Name = "ChangeData" },
        _dataDefault = new() { Name = "DefaultData" }, _dataPortable = new() { Name = "PortableData" }, _moveStop = new() { Name = "MoveCancel" };
    readonly TextBlock _dataValue = new() { Name = "DataMode", FontSize = 13, VerticalAlignment = VerticalAlignment.Center },
        _dataWhere = new() { Name = "DataWhere", FontSize = 13, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(16, 0, 16, 2) },
        _dataPath = new() { Name = "DataPath", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(16, 0, 16, 10) },
        _portableText = new() { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis },
        _moveStatus = new() { Name = "MoveStatus", TextWrapping = TextWrapping.Wrap };
    readonly ProgressBar _moveBar = new() { Name = "MoveBar", Maximum = 1, Height = 6, MinHeight = 6, CornerRadius = new CornerRadius(3), Margin = new Thickness(0, 10, 0, 14) };
    Grid _dataCards; Border _moveCard; Border _dataDefaultLine;
    bool _dataOpen;
    DataResolved _location; string _defaultRoot;
    CancellationTokenSource _moveCancel; string _moveStep; long _moveDone, _moveTotal;
    // Public for the headless check: the page is open; the folder in use; a move is running; the dialogs and the folder
    // chooser answered without a window (null: the real ones); the restart after a change (the real one starts the Launcher again).
    public bool DataOpen => _dataOpen;
    public bool DataMoving => _moveCancel != null;
    bool Moving => _moveCancel != null;   // the page stays until the move ends: no tab, Settings or Back; closing the window cancels it first
    bool _closeAfterMove;
    public Func<string, string, string[], int> DataAsk;
    public Func<string> DataPick;
    public Action Restart;

    void BuildDataPage()
    {
        Restart ??= () =>
        {
            try { Process.Start(new ProcessStartInfo(Environment.ProcessPath) { UseShellExecute = false, WorkingDirectory = _appDir }); }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException) { /* the player starts it again */ }
            Close();
        };
        Closing += (_, e) => { if (Moving && !_closeAfterMove) { e.Cancel = true; _closeAfterMove = true; _moveCancel.Cancel(); } };
        Back(_dataBack); _dataBack.Click += (_, _) => { _dataOpen = false; _settingsOpen = true; Refresh(); _dataRow.Focus(); };
        _dataPage.Children.Add(SubHeader(_dataBack, L("Data folder")));
        TextBlock Header(string en) { var h = L(en, 13); h.FontWeight = FontWeight.SemiBold; h.Foreground = Th.Dim; h.Margin = new Thickness(16, 12, 16, 4); return h; }
        Border Line() => new() { Height = 1, Background = Th.Hairline };
        Button Row(Button b, TextBlock text, Action run, bool chevron)
        {
            b.Classes.Add("row");
            var g = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            text.TextTrimming = TextTrimming.CharacterEllipsis; g.Children.Add(text);
            if (chevron) { var c = Glyph24(Chev, Th.Dim, 16); Grid.SetColumn(c, 1); g.Children.Add(c); }
            b.Content = g; b.Click += (_, _) => run();
            return b;
        }
        _dataWhere.Foreground = Th.Dim;
        _dataDefaultLine = Line();
        var location = Panel(new StackPanel { Children = { Header("Location"), _dataWhere, _dataPath, Line(),
            Row(_dataOpenRow, L("Open Data Folder"), () => OpenFolder(_location.Root), true), Line(),
            Row(_dataChange, L("Change Folder…"), () => _ = PickData(), true), _dataDefaultLine,
            Row(_dataDefault, L("Use the Default Folder…"), () => _ = ChangeData(DataMode.Default, null), false) } });
        var note = L("Keeps games, saves and settings in a folder next to the launcher, so HPEngine runs from a USB stick or an external drive.", 13);
        note.Foreground = Th.Dim; note.TextWrapping = TextWrapping.Wrap; note.Margin = new Thickness(16, 0, 16, 10);
        var portable = Panel(new StackPanel { Children = { Header("Portable mode"), note, Line(),
            Row(_dataPortable, _portableText, () => _ = ChangeData(_location.Mode == DataMode.Portable ? DataMode.Default : DataMode.Portable, null), false) } });
        Grid.SetColumn(portable, 1);
        _dataCards = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), ColumnSpacing = 16, Children = { location, portable } };
        location.VerticalAlignment = portable.VerticalAlignment = VerticalAlignment.Top;
        _moveStop.Classes.Add("quiet"); _moveStop.Content = L("Cancel"); _moveStop.HorizontalAlignment = HorizontalAlignment.Left;
        _moveStop.Click += (_, _) => { _moveCancel?.Cancel(); _moveStop.IsEnabled = false; };
        _moveCard = Panel(new StackPanel { Children = { Header2("Moving data"), _moveStatus, _moveBar, _moveStop } }, new Thickness(16));
        _dataPage.Children.Add(_dataCards); _dataPage.Children.Add(_moveCard);

        // the Settings row: "Data Folder        Default >"
        _dataRow.Classes.Add("row"); _dataValue.Foreground = Th.Dim;
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), ColumnSpacing = 8 };
        row.Children.Add(L("Data Folder")); Grid.SetColumn(_dataValue, 1); row.Children.Add(_dataValue);
        var chev = Glyph24(Chev, Th.Dim, 16); Grid.SetColumn(chev, 2); row.Children.Add(chev);
        _dataRow.Content = row;
        _dataRow.Click += (_, _) => { _settingsOpen = false; _dataOpen = true; Refresh(); _dataBack.Focus(_padUsed ? Avalonia.Input.NavigationMethod.Directional : Avalonia.Input.NavigationMethod.Unspecified); };
    }
    TextBlock Header2(string en) { var h = L(en); h.FontWeight = FontWeight.SemiBold; h.Margin = new Thickness(0, 0, 0, 6); return h; }

    // The pictures of the states (Desktop.Tests --render-states): a move in progress, without moving anything.
    public void ShowMove(string step, long done, long total) { _moveCancel = new CancellationTokenSource(); _moveStep = step; _moveDone = done; _moveTotal = total; Refresh(); }

    void RefreshData()
    {
        bool moving = _moveCancel != null, busy = _running || _playing || moving;
        _dataValue.Text = Tr.T(DataTexts.Mode(_location.Mode));
        _dataWhere.Text = Tr.T(DataTexts.Where(_location.Mode)); _dataPath.Text = _location.Root;
        _portableText.Text = Tr.T(_location.Mode == DataMode.Portable ? "Turn Off Portable Mode…" : "Turn On Portable Mode…");
        _dataDefault.IsVisible = _dataDefaultLine.IsVisible = _location.Mode == DataMode.Custom;
        _dataChange.IsEnabled = _dataDefault.IsEnabled = _dataPortable.IsEnabled = !busy;
        _dataCards.IsVisible = !moving; _moveCard.IsVisible = moving;
        _dataBack.IsEnabled = _menuButton.IsEnabled = _tabHp1.IsEnabled = _tabHp3.IsEnabled = !moving; if (moving) _tabHp2.IsEnabled = false;
        if (!moving) return;
        string a = DataTexts.Size(_moveDone), b = DataTexts.Size(_moveTotal);
        _moveStatus.Text = _moveStep == "verify" ? Tr.F("Checking the copy… %@ of %@", a, b) : _moveStep == "clean" ? Tr.T("Removing the old copy…") : Tr.F("Copying… %@ of %@", a, b);
        // one bar for the whole move: the copy fills its first half, the read-back check the second
        _moveBar.Value = _moveTotal <= 0 ? 0 : _moveStep == "copy" ? 0.5 * _moveDone / _moveTotal : _moveStep == "verify" ? 0.5 + 0.5 * _moveDone / _moveTotal : 1;
        _moveStop.IsVisible = _moveStep is "copy" or "verify";
    }

    // The player's own game folders the Launcher knows: never a place for the data.
    IEnumerable<string> Originals() => new[] { _own ? _appDir : null, Hp2Root, Hp3Root }.Where(p => !string.IsNullOrEmpty(p));

    async Task PickData()
    {
        string dir = DataPick != null ? DataPick() : null;
        if (DataPick == null)
            foreach (var f in await StorageProvider.OpenFolderPickerAsync(new() { Title = Tr.T("Where to keep games, saves and settings") })) dir = f.TryGetLocalPath();
        if (dir != null) await ChangeData(DataMode.Custom, dir);
    }

    // 0: cancelled; else the 1-based button (the last one listed is the default, at the right).
    async Task<int> Ask(string title, string text, params string[] buttons)
    {
        if (DataAsk != null) return DataAsk(title, text, buttons);
        var d = Dialog(title, 480);
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        var no = new Button { Content = Tr.T("Cancel"), MinWidth = 96 }; no.Classes.Add("quiet"); no.Click += (_, _) => d.Close(0); row.Children.Add(no);
        for (int i = buttons.Length - 1; i >= 0; i--)
        {
            int n = i + 1; var b = new Button { Content = buttons[i], MinWidth = 96 }; b.Classes.Add("quiet"); b.Click += (_, _) => d.Close(n); row.Children.Add(b);
        }
        d.Content = new StackPanel { Margin = new Thickness(20), Spacing = 14, Children = { new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap }, row } };
        return await d.ShowDialog<int>(this);
    }

    // At start (Opened): a move into a chosen folder that was killed left an unfinished copy there (DataLocation.Interrupted).
    // Said once per start, with the folder in use named: Move Again (the copy is removed by its journal, then the move runs
    // from the beginning), Remove Copy, or Cancel (asked again at the next start). Nothing is removed without the answer.
    public async Task AskInterrupted()
    {
        if (_location == null || _location.Problem != null || _defaultRoot == null || _running || _playing || _moveCancel != null) return;
        var log = new List<string>();
        var pending = DataLocation.Interrupted(_appDir, _defaultRoot, log);
        foreach (string l in log) Console.Error.WriteLine(l);
        if (pending == null) return;
        int a = await Ask(Tr.T("A data move did not finish"), DataTexts.Interrupted(pending.To, pending.Bytes, _location.Root), Tr.T("Remove Copy"), Tr.T("Move Again"));
        if (a == 2) await ChangeData(DataMode.Custom, pending.To, true);
        else if (a == 1)
        {
            try { await Task.Run(() => DataLocation.Discard(_appDir, _defaultRoot, log)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _launcherError = DataTexts.Error("copy", pending.To, e.Message, _location.Root); Refresh(); }
        }
    }

    // confirmed: the player has already said "move" (AskInterrupted), so a plan to move is not asked about again.
    public async Task ChangeData(DataMode mode, string target, bool confirmed = false)
    {
        if (_running || _playing || _moveCancel != null) return;
        _launcherError = null;
        string Text(Exception e) => e is DataLocationException x ? DataTexts.Error(x.Code, x.Path, x.Message == x.Code ? null : x.Message, _location.Root) : DataTexts.Error("copy", null, e.Message, _location.Root);
        DataPlan plan;
        try { plan = await Task.Run(() => DataLocation.Check(_location, _appDir, _defaultRoot, mode, target, Originals())); }
        catch (Exception e) when (e is DataLocationException or IOException or UnauthorizedAccessException) { _launcherError = Text(e); Refresh(); return; }
        Refresh();
        bool move = false;
        if (plan.Kind == "move" && confirmed) move = true;
        else if (plan.Kind == "move")
        {
            int a = await Ask(Tr.T("Move your data?"), Tr.F("From: %@\nTo: %@\nSize: %@\n\nMove copies everything, checks the copy, and only then removes the old files. Start Empty leaves your data where it is and starts fresh in the new folder. The launcher restarts afterwards.",
                plan.From, plan.To, DataTexts.Size(plan.Bytes)), Tr.T("Start Empty"), Tr.T("Move"));
            if (a == 0) return;
            move = a == 2;
        }
        else if (plan.Kind == "adopt")
        {
            if (await Ask(Tr.T("Use the data in this folder?"), DataTexts.Adopt(plan.To, plan.From, plan.Older ? DataLocation.DateText(plan.ToTime) : null, plan.Older ? DataLocation.DateText(plan.FromTime) : null), Tr.T("Use This Folder")) == 0) return;
        }
        else if (await Ask(Tr.T("Use this folder?"), Tr.F("HPEngine will keep games, saves and settings in %@. The launcher restarts afterwards.", plan.To), Tr.T("Use This Folder")) == 0) return;
        _moveCancel = new CancellationTokenSource(); _moveStep = "copy"; _moveDone = 0; _moveTotal = plan.Bytes; _moveStop.IsEnabled = true;
        Refresh();
        try
        {
            long shown = -1; string shownStep = null;
            var token = _moveCancel.Token;
            var left = await Task.Run(() => DataLocation.Relocate(plan, _appDir, _defaultRoot, move, (step, done, total) =>
            {
                long p = total > 0 ? done * 200 / total : 0;
                if (p == shown && step == shownStep) return;
                shown = p; shownStep = step;
                Dispatcher.UIThread.Post(() => { _moveStep = step; _moveDone = done; RefreshData(); });
            }, token));
            _location = DataLocation.Resolve(_appDir, _defaultRoot);
            if (left.Count > 0)
                await Ask(Tr.T("Data moved"), Tr.F("Your data is now in %@. Some old files could not be removed from %@; you can delete them yourself.", plan.To, plan.From), "OK");
            Restart();
        }
        catch (DataLocationException e) when (e.Code == "cancelled") { }
        catch (Exception e) when (e is DataLocationException or IOException or UnauthorizedAccessException) { _launcherError = Text(e); }
        finally
        {
            _moveCancel.Dispose(); _moveCancel = null;
            // Whatever was reported: once the pointer names another folder the move has happened, and this session must not
            // go on writing to the old one.
            var now = DataLocation.Resolve(_appDir, _defaultRoot);   // (a finished change has set _location already)
            if (now.Root != _location.Root) { _location = now; _launcherError = null; Restart(); }
            Refresh(); if (_closeAfterMove) Close();
        }
    }
}

public sealed class DataProblemWindow : Window
{
    public DataProblemWindow(DataResolved location, string launcherDir, string defaultRoot)
    {
        Tr.Apply(null);   // the system's language: the Launcher's own choice is kept in the folder that is missing
        bool portable = location.Mode == DataMode.Portable;
        Title = "HPEngine Launcher"; Width = 520; SizeToContent = SizeToContent.Height; CanResize = false; WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = new SolidColorBrush(Color.Parse("#1D1724")); Foreground = new SolidColorBrush(Color.Parse("#F5F2F7")); FontSize = 14;
        var title = new TextBlock { Text = Tr.T(portable ? "Portable data can't be written" : "Data folder not found"), FontSize = 20, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
        var text = new TextBlock { TextWrapping = TextWrapping.Wrap, Text = portable
            ? Tr.F("HPEngine is in portable mode but can't write to %@. Check that the drive is not write-protected, then choose Try Again.", location.Root)
            : location.Problem == "pointer" ? Tr.F("HPEngine can't read %@, the file that names your data folder. Your data has not been touched. Choose Locate Folder… and pick the folder that has the file .hpengine-data in it.", location.Root)
            : Tr.F("HPEngine keeps your games, saves and settings in %@, and that folder is not available. If it is on an external drive, connect the drive and choose Try Again.", location.Root) };
        var error = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = new SolidColorBrush(Color.Parse("#FFC9C4")), IsVisible = false };
        Button B(string en, Action run) { var b = new Button { Content = Tr.T(en), MinHeight = 40, MinWidth = 96 }; b.Click += (_, _) => run(); return b; }
        void Again()
        {
            try { Process.Start(new ProcessStartInfo(Environment.ProcessPath) { UseShellExecute = false, WorkingDirectory = launcherDir }); }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException) { }
            Close();
        }
        void Use(DataMode mode, string target, bool mustAdopt)
        {
            try
            {
                var plan = DataLocation.Check(location, launcherDir, defaultRoot, mode, target);
                if (mustAdopt && plan.Kind != "adopt") { error.Text = Tr.F("%@ is not an HPEngine data folder. Choose the folder that has the file .hpengine-data in it.", target); error.IsVisible = true; return; }
                DataLocation.Relocate(plan, launcherDir, defaultRoot, false);
                Again();
            }
            catch (Exception e) when (e is DataLocationException or IOException or UnauthorizedAccessException)
            { error.Text = e is DataLocationException x ? DataTexts.Error(x.Code, x.Path, x.Message == x.Code ? null : x.Message, location.Root) : e.Message; error.IsVisible = true; }
        }
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        if (portable) buttons.Children.Add(B("Quit", Close));
        else
        {
            buttons.Children.Add(B("Use the Default Folder…", async () =>
            {
                var d = new Window { Title = Tr.T("Use the default folder?"), Width = 440, SizeToContent = SizeToContent.Height, CanResize = false, WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = Background, Foreground = Foreground, FontSize = 14 };
                var yes = B("Use Default Folder", () => d.Close(true)); var no = B("Cancel", () => d.Close(false));
                d.Content = new StackPanel { Margin = new Thickness(20), Spacing = 14, Children = {
                    new TextBlock { TextWrapping = TextWrapping.Wrap, Text = Tr.F("HPEngine will use %@. Nothing in the other folder is deleted; choose it again in Settings to go back to it.", defaultRoot) },
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { no, yes } } } };
                if (await d.ShowDialog<bool>(this)) Use(DataMode.Default, null, false);
            }));
            buttons.Children.Add(B("Locate Folder…", async () =>
            {
                foreach (var f in await StorageProvider.OpenFolderPickerAsync(new() { Title = Tr.T("Data folder") }))
                    if (f.TryGetLocalPath() is { } p) Use(DataMode.Custom, p, true);
            }));
        }
        var again = B("Try Again", Again); buttons.Children.Add(again);
        Content = new StackPanel { Margin = new Thickness(24), Spacing = 14, Children = { title, text, error, buttons } };
        Opened += (_, _) => again.Focus();
    }
}
