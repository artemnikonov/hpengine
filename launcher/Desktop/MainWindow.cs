// The launcher window (code only, no XAML): install flow, Play, Mods, Settings. Behaviour and layout as launcher/Launcher.swift
// (DECISIONS 2026-12-17, direction A): a fixed 960x600 (16:10) window, one skeleton on every tab — text tabs and Settings at the
// top; the game's title, status, its primary action and a card of its rows on the left; a framed game shot on the right (Shots:
// random from the tab's set at start and on every switch to the tab); the version and the update notice in the footer.
// Sub-pages (Settings, Mods, HP2 New / Load Game) take the whole width. English and Russian (Tr). Gamepad A/B/LB/RB/Start/Y.
using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Templates;
using Glyph = Avalonia.Controls.Shapes.Path;
using Ellipse = Avalonia.Controls.Shapes.Ellipse;
using Rectangle = Avalonia.Controls.Shapes.Rectangle;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Media.Transformation;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace HPEngine.Launcher;

// The palette of the selected game: palette 1 "shared ink, per-game accent" (author 2026-12-17, DECISIONS "Launcher
// redesign: direction A"): one cool near-black base on every tab, the game's accent on the title, the primary button, the tab
// underline, the strokes and a faint glow — HP1 candle gold, HP2 serpent green, HP3 steel blue. The brushes are shared and
// recoloured in place by Use(), so every control painted with them follows a game switch. MIRROR: launcher/Launcher.swift
// Palette.hp1 / hp2 / hp3 (the same values; contrast checked there).
static class Th
{
    static SolidColorBrush B() => new(Colors.Transparent);
    public static readonly SolidColorBrush Text = B(), Dim = B(), Title = B(), Accent = B(), AccentHover = B(), AccentPress = B(), OnAccent = B(),
        Surface = B(), Surface2 = B(), Stroke = B(), Hot = B(), ItemHover = B(), ItemPress = B(), Ok = B(), Warn = B(), Err = B(), Popup = B(),
        Hairline = new(Colors.White, 0.08);
    public static readonly GradientStop Top = new(), Mid = new() { Offset = 0.55 }, Bottom = new() { Offset = 1 }, Glow = new(), GlowEnd = new() { Offset = 1 },
        StripeA = new(), StripeA2 = new() { Offset = 0.5 }, StripeB = new() { Offset = 0.5 }, StripeB2 = new() { Offset = 1 },
        ShotMid = new(), ShotMidEnd = new() { Offset = 0.30 };
    public static readonly FontFamily Serif = LoadSerif();

    public static void Use(int game)
    {
        static Color C(string hex, double a = 1) { var c = Color.Parse(hex); return Color.FromArgb((byte)Math.Round(a * 255), c.R, c.G, c.B); }
        string P(string hp1, string hp2, string hp3) => game == 3 ? hp3 : game == 2 ? hp2 : hp1;
        Top.Color = C(P("#241A2C", "#16241F", "#1B2230")); Mid.Color = C(P("#17121E", "#101A17", "#131824")); Bottom.Color = C(P("#0B090F", "#080D0B", "#090B11"));
        Glow.Color = C(P("#B03442", "#2F966A", "#608AC8"), game == 1 ? 0.26 : 0.24); GlowEnd.Color = Glow.Color.WithA(0);
        Text.Color = C(P("#F5F2F7", "#F2F6F4", "#F2F5FA")); Dim.Color = C(P("#C9C3D1", "#BFCEC7", "#BFC9DA")); Title.Color = C(P("#E9BA67", "#9EDDBB", "#B3CBEC"));
        Accent.Color = C(P("#DDA953", "#6FC29A", "#8DB4E0")); AccentHover.Color = C(P("#EABF72", "#8AD3B0", "#A7C7EA")); AccentPress.Color = C(P("#C9963F", "#5AAE86", "#779FCC"));
        OnAccent.Color = C(P("#17121E", "#0C1612", "#0F1522"));
        Surface.Color = C("#FFFFFF", 0.055); Surface2.Color = C("#FFFFFF", 0.10);
        Stroke.Color = Accent.Color.WithA((byte)Math.Round(0.55 * 255));
        Hot.Color = Accent.Color.WithA(153);   // a hovered / focused framed control's border: the accent at 60 %
        ItemHover.Color = Accent.Color.WithA(41); ItemPress.Color = Accent.Color.WithA(71);   // a list item under the pointer / pressed: the accent 16 / 28 %
        Ok.Color = C("#BDEBB8"); Warn.Color = C("#F2CC6C"); Err.Color = C("#FFC9C4");
        Popup.Color = C(P("#1D1724", "#14201C", "#182030"));
        StripeA.Color = StripeA2.Color = C(P("#A8323A", "#2F7A55", "#3A5A8C")); StripeB.Color = StripeB2.Color = C(P("#DDA953", "#B9C6BF", "#C9A24A"));
        ShotMid.Color = Mid.Color.WithA(230); ShotMidEnd.Color = Mid.Color.WithA(0);
    }
    static Color WithA(this Color c, byte a) => Color.FromArgb(a, c.R, c.G, c.B);

    // Cormorant Garamond Bold from the launcher's resources; if it cannot be loaded, the system serif.
    public const string SerifUri = "avares://HPEngineLauncher/Fonts#Cormorant Garamond";
    public const string SystemSerif = "Georgia, Times New Roman, Liberation Serif, DejaVu Serif, serif";
    static FontFamily LoadSerif()
    {
        try
        {
            var f = new FontFamily(SerifUri);
            if (FontManager.Current.TryGetGlyphTypeface(new Typeface(f, FontStyle.Normal, FontWeight.Bold), out var g) && g.FamilyName == "Cormorant Garamond") return f;
        }
        catch (Exception) { }
        return new FontFamily(SystemSerif);
    }
}

// Reduce motion (Windows: "Show animations in Windows" off; GNOME: enable-animations false): colours still change, nothing
// moves (no press scale, no list or banner entrance), as Launcher.swift with accessibilityReduceMotion.
static class Motion
{
    public static readonly bool Reduced = Detect();
    static bool Detect()
    {
        if (Environment.GetEnvironmentVariable("HPENGINE_REDUCE_MOTION") is { Length: > 0 } v) return v != "0";   // an override, also for the headless shots
        try
        {
            if (OperatingSystem.IsWindows()) { bool on = true; return SystemParametersInfo(0x1042 /* SPI_GETCLIENTAREAANIMATION */, 0, ref on, 0) && !on; }
            if (OperatingSystem.IsLinux())
            {
                using var p = Process.Start(new ProcessStartInfo("gsettings", "get org.gnome.desktop.interface enable-animations") { RedirectStandardOutput = true, UseShellExecute = false });
                var o = p.StandardOutput.ReadToEnd(); p.WaitForExit(1000);
                return o.Trim() == "false";
            }
        }
        catch (Exception) { /* no gsettings: animations as usual */ }
        return false;
    }
    [DllImport("user32.dll")] static extern bool SystemParametersInfo(uint action, uint param, ref bool value, uint ini);
}

public sealed partial class MainWindow : Window
{
    readonly string _home, _appDir, _version;   // _home: the data directory's game/ (HP2's data and the console log are beside it)
    string _game;   // HP1's game: the data directory's game/, the folder the player chose (DataDir.Hp1) or the player's own (_own)
    readonly bool _own;   // _game is the player's own game folder (DataDir.OwnGame): nothing to install, never removed
    readonly List<string> _inputs = new();
    List<ModEntry> _mods = new();
    Process _setup, _play;
    int _step = -1; double _progress; bool _running, _playing; string _edition, _warning, _error, _runError;
    // A disc with several languages (DiscLanguage): the setup's LANGUAGE lines, then the player's choice for the next run.
    readonly List<(string Code, string Name)> _discLanguages = new();
    string _installLanguage;
    // Public for the headless check: the system language the choice defaults to (DiscLanguage.SystemName()).
    public string SystemLanguage = DiscLanguage.SystemName();
    string _hp2Error, _hp2RunError, _launcherError;   // per game (GameScope): HP1's in _error, HP2's, the launcher's own (update)
    string[] _runLogsBefore, _hp2RunLogsBefore;   // each game's run journals before its last run started: "Open log" opens the one that run wrote
    bool _modsOpen;   // the Mods page in place of the selected tab's main page
    Release _newer;
    static readonly HttpClient Http = new();

    readonly TextBlock _title = new() { Name = "Title" }, _status = new() { Name = "Status", VerticalAlignment = VerticalAlignment.Center },
        _heroSub = new() { Name = "HeroSub", FontSize = 13, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) },
        _metaExtra = new() { Name = "MetaExtra", FontSize = 14, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 300, TextTrimming = TextTrimming.CharacterEllipsis },
        _editionText = new() { Name = "EditionText", FontSize = 12, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 300 },
        _editionDetail = new() { Name = "EditionDetail", FontSize = 12, TextWrapping = TextWrapping.Wrap, IsVisible = false, Margin = new Thickness(16, 0, 16, 6) },
        _warningText = new() { Name = "WarningText", VerticalAlignment = VerticalAlignment.Center },
        _errorText = new() { Name = "ErrorText", VerticalAlignment = VerticalAlignment.Center };
    // the status line's dot: filled in the status colour (ready, playing, installing), a ring (not installed)
    readonly Ellipse _statusDot = new() { Width = 8, Height = 8, VerticalAlignment = VerticalAlignment.Center, StrokeThickness = 1.5 };
    readonly Border _chipBox = new() { CornerRadius = new CornerRadius(99), Padding = new Thickness(8, 2), BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Center };
    readonly StackPanel _hero = new() { Name = "Hero" };
    readonly StackPanel _setupPanel = new() { Name = "SetupPanel", Spacing = 20, Margin = new Thickness(0, 20, 0, 0) },
        _inputsList = new() { Name = "InputsList", Spacing = 6 },
        _readyPanel = new() { Name = "ReadyPanel", Margin = new Thickness(0, 26, 0, 0) }, _modsList = new() { Name = "ModsList", Spacing = 4 },
        _modsPage = new() { Name = "ModsPage", Spacing = 10, IsVisible = false },
        _stepsList = new() { Spacing = 0 }, _actions = new() { Name = "Actions", Orientation = Orientation.Horizontal, Spacing = 12, Margin = new Thickness(0, 22, 0, 0) };
    readonly Border _stepsCard;
    readonly TextBlock _percent = new() { FontSize = 12, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 4, 0, 0) },
        _resumeNote = new() { FontSize = 12, Margin = new Thickness(0, 10, 0, 0), TextWrapping = TextWrapping.Wrap };
    readonly ProgressBar _bar = new() { Name = "ProgressBar", Maximum = 1, Height = 6, MinHeight = 6, CornerRadius = new CornerRadius(3), Margin = new Thickness(0, 10, 0, 0) };
    readonly StackPanel _dropIdle = new() { Spacing = 8, HorizontalAlignment = HorizontalAlignment.Center };
    readonly Border _warningBanner, _errorBanner;
    readonly Button _play2 = new() { Name = "PlayButton" }, _install = new() { Name = "InstallButton" },
        _choose = new() { Name = "ChooseButton" }, _chooseDir = new() { Name = "ChooseFolderButton" }, _clear = new() { Name = "ClearButton" },
        _installDir = new() { Name = "InstallDirButton" };
    readonly TextBlock _installDirText = new() { Name = "InstallDirText", FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    readonly DockPanel _installDirRow = new() { Name = "InstallDirRow" };
    // "Start map" (Logic.cs StartMap): a row of the game card only while an enabled mod adds a map; never saved.
    readonly ComboBox _startMap = new() { Name = "StartMap", MinWidth = 160, MaxWidth = 240, MaxDropDownHeight = 320, VerticalAlignment = VerticalAlignment.Center };
    readonly ComboBox _language = new() { Name = "GameLanguage", MinWidth = 160, MaxWidth = 240, MaxDropDownHeight = 240, VerticalAlignment = VerticalAlignment.Center };
    readonly Grid _languageRow = new() { Name = "GameLanguageRow", ColumnDefinitions = new ColumnDefinitions("*,Auto"), MinHeight = 48 };
    List<HPEngine.Packaging.LanguageChoice> _languages = new();
    bool _loadingLanguage;
    readonly Grid _startMapBox = new() { Name = "StartMapBox", ColumnDefinitions = new ColumnDefinitions("*,Auto"), MinHeight = 48, IsVisible = false };
    List<(string Mod, string Map)> _addedMaps = new();
    string SelectedMap => _startMap.SelectedIndex > 0 && _startMap.SelectedIndex <= _addedMaps.Count ? _addedMaps[_startMap.SelectedIndex - 1].Map : null;
    readonly TextBlock _installText = new() { TextAlignment = TextAlignment.Center };
    // The update notice (in the footer, as Launcher.swift updateNotice).
    readonly Border _updateBanner = new() { Name = "UpdateBanner", IsVisible = false, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock _updateText = new() { VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeight.SemiBold };
    readonly Button _openLog = new() { Name = "OpenLogButton", IsVisible = false };
    readonly Button _dismiss = new() { Name = "DismissButton", IsVisible = false };   // the error banner's ×
    readonly Button _updateOpen = new() { Name = "WhatsNewButton" }, _updateInstall = new() { Name = "UpdateButton" };
    bool _updating;
    readonly Button _menuButton = new() { Name = "SettingsButton" }, _modsRow = new() { Name = "ModsRow" }, _modsBack = new() { Name = "ModsBack" };
    readonly TextBlock _modsValue = new() { Name = "ModsSummary", FontSize = 13, VerticalAlignment = VerticalAlignment.Center };
    readonly Glyph _modsAlert = new() { Width = 16, Height = 16, VerticalAlignment = VerticalAlignment.Center, IsVisible = false };
    readonly Border _stripe = new() { Height = 3 };
    readonly Rectangle _dropRect = new() { RadiusX = 14, RadiusY = 14, StrokeThickness = 1.5, StrokeDashArray = new Avalonia.Collections.AvaloniaList<double> { 7 / 1.5, 5 / 1.5 } };
    readonly TextBlock _versionText = new() { FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center };
    readonly StackPanel _padHints = new() { Name = "PadHints", Orientation = Orientation.Horizontal, Spacing = 14, IsVisible = false, VerticalAlignment = VerticalAlignment.Center };
    Control _primary;   // where focus goes when it has nowhere else (start, page change): the screen's primary button
    bool _padUsed;
    // Direction A (DECISIONS 2026-12-17): the page column on the left (or the whole width for a sub-page) and the framed shot.
    readonly ScrollViewer _scroll = new() { Name = "PageScroll" };
    readonly StackPanel _bannerBox = new() { Spacing = 8, Margin = new Thickness(0, 0, 0, 16), IsVisible = false };
    readonly StackPanel _page = new() { Name = "Page" };
    readonly Border _shotFrame = new() { Name = "ShotFrame", Width = 404, Height = 456, CornerRadius = new CornerRadius(18), Margin = new Thickness(0, 20, 28, 0),
        VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Right, BoxShadow = BoxShadows.Parse("0 18 40 0 #59000000") };
    readonly Image _shot = new() { Name = "ShotImage", Stretch = Stretch.UniformToFill, Width = 404, Height = 456 };
    // The slideshow's crossfade (Shots.Next): the shot shown before, over the new one, fading out (none with reduce motion).
    readonly Image _shotPrev = new() { Name = "ShotPrev", Stretch = Stretch.UniformToFill, Width = 404, Height = 456, Opacity = 0, IsHitTestVisible = false };
    DateTime _shotSince = DateTime.UtcNow;   // when the shown shot appeared, or the slideshow's last pause
    // Public for the headless check: the shot each tab shows now (Shots.Random on open and on every switch to the tab).
    public readonly string[] TabShots = new string[3];
    readonly string _dataDir;   // the launcher's data directory (launcher-language.txt)
    // The UI texts set once (Tr.T of each English text again on a language change).
    readonly List<(TextBlock Text, string En)> _texts = new();
    TextBlock L(string en, double size = 0)
    {
        var t = new TextBlock { Text = Tr.T(en), VerticalAlignment = VerticalAlignment.Center };
        if (size > 0) t.FontSize = size;
        _texts.Add((t, en));
        return t;
    }

    // location: the data folder in use (Program.cs: DataLocation.Resolve) and the per-user folder it was resolved against;
    // none: gameDir's folder as the default one (the checks).
    public MainWindow(string gameDir, string appDir, string version, bool checkUpdates, HPEngine.Packaging.DataResolved location = null, string defaultRoot = null)
    {
        _own = DataDir.OwnGame(appDir, gameDir);   // the Launcher was unpacked into the player's own game folder: that game, not the data directory
        _home = _own ? appDir : gameDir; _game = _own ? appDir : DataDir.Hp1(gameDir); _appDir = appDir; _version = version;
        _dataDir = Path.GetDirectoryName(Path.GetFullPath(gameDir)) ?? gameDir;
        _location = location ?? new HPEngine.Packaging.DataResolved(HPEngine.Packaging.DataMode.Default, _dataDir, null); _defaultRoot = defaultRoot ?? _dataDir;
        Tr.Apply(Tr.Saved(_dataDir)); _uiChoice = Tr.Saved(_dataDir);
        Title = "HPEngine Launcher"; Width = 960; Height = 600; CanResize = false;   // a fixed 16:10 (author 2026-12-13); gamescope shows it full screen at 1280x800
        Th.Use(1);
        Background = new SolidColorBrush(Color.Parse("#0B090F")); Foreground = Th.Text; FontSize = 14;
        AddStyles(Styles);
        _edition = Edition();
        try { Icon = ShieldIcon.Make(); } catch (Exception) { /* no renderer for the bitmap: the default icon stays */ }
        for (int t = 0; t < 3; t++) TabShots[t] = Shots.Random(t);

        // the hero: the game's title (50 pt serif, up to three lines), a line under it, the status line
        _title.FontSize = 50; _title.FontWeight = FontWeight.Bold; _title.Foreground = Th.Title; _title.FontFamily = Th.Serif; _title.TextWrapping = TextWrapping.Wrap;
        _title.LineHeight = 54; _title.MaxLines = 3; _title.TextTrimming = TextTrimming.WordEllipsis; _title.Margin = new Thickness(0, 0, 0, 14);
        foreach (var t in new[] { _heroSub, _metaExtra, _editionDetail, _percent, _resumeNote, _versionText, _modsValue }) t.Foreground = Th.Dim;
        _chipBox.Child = _editionText; _chipBox.BorderBrush = Th.Stroke;
        _hero.Children.Add(_title);
        _hero.Children.Add(_heroSub);
        _hero.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14, Children = {
            new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { _statusDot, _status } }, _metaExtra, _chipBox } });
        _versionText.Text = "HPEngine " + version;

        // the update notice: arrow, "HPEngine x is available", ·, What's new, Update (when this build can verify the download)
        _updateOpen.Classes.Add("flat"); _updateOpen.MinHeight = 28; _updateOpen.Padding = new Thickness(4, 0);
        var whatsNew = L("What's new"); whatsNew.FontWeight = FontWeight.SemiBold; whatsNew.Foreground = Th.Accent; _updateOpen.Content = whatsNew;
        _updateOpen.Click += (_, _) => { if (_newer != null) Open(_newer.Page); };
        _updateInstall.Classes.Add("quiet"); _updateInstall.Classes.Add("small"); _updateInstall.Content = L("Update");
        _updateInstall.Click += (_, _) => _ = InstallUpdate();
        _updateText.Foreground = Th.Accent;
        _updateBanner.Child = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { Glyph24(Download, Th.Accent, 16), _updateText,
            new TextBlock { Text = "·", Foreground = Th.Dim, VerticalAlignment = VerticalAlignment.Center }, _updateOpen, _updateInstall } };

        _stepsCard = Panel(new StackPanel { Children = { _stepsList, _bar, _percent } }, new Thickness(16));
        _openLog.Classes.Add("quiet"); _openLog.Classes.Add("small"); _openLog.Content = L("Open log");
        _openLog.Click += (_, _) => { var f = LogToOpen(); if (f == (_hp3Tab ? Hp3Scope.LogsDir(_home) : GameScope.LogsDir(Scope, _hp2Tab))) OpenFolder(f); else Open(f); };
        _dismiss.Classes.Add("flat"); _dismiss.Width = 28; _dismiss.Height = 28; _dismiss.MinHeight = 28; _dismiss.Padding = new Thickness(0); _dismiss.VerticalAlignment = VerticalAlignment.Top;
        _dismiss.Margin = new Thickness(0, -4, -4, 0);
        var cross = Glyph24(Cross, Th.Dim, 12); cross.HorizontalAlignment = HorizontalAlignment.Center; _dismiss.Content = cross;
        _dismiss.Click += (_, _) => DismissError();
        _warningBanner = MakeBanner(Th.Warn, Alert, _warningText);
        _errorBanner = MakeBanner(Th.Err, Stop, _errorText, _openLog, _dismiss);
        BuildSetupPanel();
        BuildReadyPanel();
        BuildModsPage();
        BuildDataPage();
        BuildSettingsPage();
        _language.SelectionChanged += (_, _) =>
        {
            if (_loadingLanguage || _playing || _running || _language.SelectedIndex < 0) return;
            if ((_hp2Tab || _hp3Tab) && (TabLanguageRoot == null || _languages.Count < 2)) return;
            try
            {
                string code = _language.SelectedIndex == 0 || _language.SelectedIndex > _languages.Count ? null : _languages[_language.SelectedIndex - 1].Code;
                _error = (_hp2Tab || _hp3Tab ? HPEngine.Packaging.GameLanguage.Save(TabLanguageRoot, code, TabLanguageData) : HPEngine.Packaging.GameLanguage.Save(_game, code))
                    ? null : Tr.F("Could not change game language: %@", "HPEngineData/Default.ini is not writable");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { _error = Tr.F("Could not change game language: %@", e.Message); }
            Refresh();
        };

        // a drop-down list fits the window: under its box down to the footer, or above it up to the tabs when there is more room
        // there (Launcher.swift popupLayer); it scrolls when longer
        foreach (var c in new[] { _startMap, _language, _uiLanguage })
            c.DropDownOpened += (_, _) =>
            {
                if (c.TranslatePoint(new Point(0, 0), this) is not { } t) return;
                double below = Height - 37 - (t.Y + c.Bounds.Height) - 8, above = t.Y - 64 - 8;
                c.MaxDropDownHeight = Math.Max(3 * 36 + 8, Math.Max(below, above));
            };
        _play2.Classes.Add("gold"); _install.Classes.Add("gold");
        _play2.Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, HorizontalAlignment = HorizontalAlignment.Center, Children = {
            _playSpin, new Glyph { Data = Geometry.Parse("M0,0 L11,7 L0,14 Z"), Fill = Th.OnAccent, VerticalAlignment = VerticalAlignment.Center }, _playText } };
        _install.Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, HorizontalAlignment = HorizontalAlignment.Center, Children = { _installSpin, _installText } };
        _play2.Click += (_, _) => Play();
        _install.Click += (_, _) => Install();
        _actions.Children.Add(_play2); _actions.Children.Add(_install);

        // the top bar: the games as text tabs, Settings on the right
        _menuButton.Classes.Add("quiet");
        _menuButton.Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { Icon18(Gear, Th.Text), L("Settings") } };
        _menuButton.Click += (_, _) => ToggleSettings();
        var tabs = BuildTabs();
        var top = new DockPanel { Height = 46, Margin = new Thickness(28, 18, 28, 0) };
        top.Children.Add(Dock(_menuButton, Avalonia.Controls.Dock.Right));
        top.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center, Children = { tabs[0], tabs[1], BuildHp3Tab() } });

        // the footer: the stripe, the version, the pad's button hints, the update notice
        foreach (var (k, txt) in new[] { ("A", "Select"), ("B", "Back"), ("LB RB", "Game"), ("☰", "Settings") })
        {
            var keys = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3 };
            foreach (var key in k.Split(' '))
                keys.Children.Add(new Border { MinWidth = 20, Height = 20, CornerRadius = new CornerRadius(10), Padding = new Thickness(4, 0), Background = Th.Surface2, BorderBrush = Th.Stroke, BorderThickness = new Thickness(1),
                    Child = new TextBlock { Text = key, FontSize = 10, FontWeight = FontWeight.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } });
            var what = L(txt, 12.5); what.Foreground = Th.Dim;
            _padHints.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, Children = { keys, what } });
        }
        var bar = new DockPanel { Height = 34, Background = new SolidColorBrush(Colors.Black, 0.34) };
        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14, Margin = new Thickness(0, 0, 28, 0), Children = { _padHints, _updateBanner } };
        bar.Children.Add(Dock(right, Avalonia.Controls.Dock.Right)); _versionText.Margin = new Thickness(28, 0, 0, 0); bar.Children.Add(_versionText);
        // the stripe: the game's two colours on a 115° diagonal, 8 px each (Launcher.swift Stripe)
        _stripe.Background = new LinearGradientBrush { SpreadMethod = GradientSpreadMethod.Repeat, StartPoint = new RelativePoint(0, 0, RelativeUnit.Absolute),
            EndPoint = new RelativePoint(13.1, 6.16, RelativeUnit.Absolute), GradientStops = { Th.StripeA, Th.StripeA2, Th.StripeB, Th.StripeB2 } };
        var footer = new StackPanel { Children = { _stripe, bar } };

        // the page: banners, then the selected tab's views; the shot on the right
        _bannerBox.Children.Add(_warningBanner); _bannerBox.Children.Add(_errorBanner); _page.Children.Add(_bannerBox);
        foreach (var c in new Control[] { _hero, _setupPanel, _actions, _resumeNote, _hp2Panel, _hp3Panel, _readyPanel, _modsPage, _settingsPage, _dataPage }) _page.Children.Add(c);
        _scroll.Content = _page;
        _shotFrame.Child = new Border { CornerRadius = new CornerRadius(18), ClipToBounds = true, Background = Th.Surface, Child = new Grid { Children = { _shot, _shotPrev,
            new Border { Background = new LinearGradientBrush { StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
                GradientStops = { new(Colors.Transparent, 0.55), new(Color.FromArgb(104, 0, 0, 0), 1) } } },   // the bottom darker: black 45 % at 90 %
            new Border { Background = new LinearGradientBrush { StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
                GradientStops = { Th.ShotMid, Th.ShotMidEnd } } },   // the left edge fading into the page
            new Border { CornerRadius = new CornerRadius(18), BorderBrush = Th.Stroke, BorderThickness = new Thickness(1) } } } };
        var body = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
        body.Children.Add(_scroll); Grid.SetColumn(_shotFrame, 2); body.Children.Add(_shotFrame);
        var layout = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto") };
        Grid.SetRow(body, 1); Grid.SetRow(footer, 2);
        foreach (var c in new Control[] { top, body, footer }) layout.Children.Add(c);
        Content = new Panel { Children = {
            new Border { Background = new LinearGradientBrush { StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative), GradientStops = { Th.Top, Th.Mid, Th.Bottom } } },
            // the faint glow at the top right (the mockups' ellipse at 78 % 0)
            new Border { Background = new RadialGradientBrush { Center = new RelativePoint(0.78, 0, RelativeUnit.Relative), GradientOrigin = new RelativePoint(0.78, 0, RelativeUnit.Relative),
                RadiusX = new RelativeScalar(1.12, RelativeUnit.Relative), RadiusY = new RelativeScalar(0.84, RelativeUnit.Relative), GradientStops = { Th.Glow, Th.GlowEnd } } },
            layout } };

        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DropEvent, (_, e) =>
        {
            foreach (var f in e.DataTransfer.TryGetFiles() ?? Array.Empty<IStorageItem>())
                if (f.TryGetLocalPath() is { } p) { if (_modsOpen && ModsReady) AddMod(p); else Add(p); }
        });
        Closing += (_, _) => { if (_setup is { HasExited: false }) try { _setup.Kill(true); } catch { } };   // HP1Setup resumes an interrupted copy
        Opened += (_, _) => { KeepFocus(); _ = AskInterrupted(); };
        Refresh();
        if (checkUpdates) _ = CheckForUpdate(false);
    }

    static Control Dock(Control c, Dock d) { DockPanel.SetDock(c, d); return c; }
    bool Installed => _own || File.Exists(Path.Combine(_game, ".hp1-installed"));   // HP1Setup writes it last
    bool Setup => !Installed || _running || _inputs.Count > 0;
    // The selected tab's mods (ModOverlay): HP1 <game>/Mods with <game>/HPEngineData/Mods.ini; HP2 <its game folder>/Mods
    // with <HP2Data>/HPEngineData/Mods.ini, the data dir the engine runs HP2 with (InstallRoot.Hp2DataDir).
    string ModsGame => _hp2Tab ? Hp2Root : _game;
    string ModsData => GameScope.DataDir(Scope, _hp2Tab);
    string Scope => _hp2Tab ? _home : _game;   // what GameScope takes: HP1's game, or the anchor of HP2's data
    bool ModsReady => !_hp3Tab && (_hp2Tab ? Hp2Root != null : Installed);   // HP3: no mods (MainWindow.Hp3.cs)
    string Edition() => EditionOf(_hp3Tab ? Hp3Game : _hp2Tab ? Hp2Game : _game);   // the selected tab's game
    static string EditionOf(string root) => !File.Exists(Path.Combine(root, ".hp1-installed")) ? null : File.ReadLines(Path.Combine(root, ".hp1-installed")).FirstOrDefault(l => l.StartsWith("edition="))?[8..];
    void SetupError(string e) { if (_hp3Tab) _hp3Error = e; else if (_hp2Tab) _hp2Error = e; else _error = e; }   // the setup's errors: the selected tab's game
    // The engine and HP1Setup live in the HPEngine/ folder of the archive, beside the Launcher (make_launcher.sh); no other layout is built.
    string Exe(string n) => Path.Combine(_appDir, "HPEngine", OperatingSystem.IsWindows() ? n + ".exe" : n);
    string LogFile(bool hp2) => GameScope.ConsoleLog(_own ? Path.Combine(_game, "HPEngineData", "HPEngine.log") : Path.Combine(Path.GetDirectoryName(_home), "HPEngine.log"), hp2);

    // ---- look ----
    // 24-unit stroke icons (mockup.html symbols)
    const string Check = "M5,12.5 L9.5,17 L19,7.5", Spark = "M12,3 V7 M12,17 V21 M3,12 H7 M17,12 H21 M6,6 L8.5,8.5 M15.5,15.5 L18,18 M6,18 L8.5,15.5 M15.5,8.5 L18,6",
        Alert = "M12,3 L22,21 H2 Z M12,10 V15 M12,18 V18.01", Stop = "M8,3 H16 L21,8 V16 L16,21 H8 L3,16 V8 Z M9,9 L15,15 M15,9 L9,15", Cross = "M6,6 L18,18 M18,6 L6,18", Chev = "M9,6 L15,12 L9,18", BackChev = "M15,6 L9,12 L15,18",
        Folder = "M3,7 A2,2 0 0 1 5,5 H9 L11,7 H19 A2,2 0 0 1 21,9 V17 A2,2 0 0 1 19,19 H5 A2,2 0 0 1 3,17 Z", Disc = "M3,12 A9,9 0 1 0 21,12 A9,9 0 1 0 3,12 M9.5,12 A2.5,2.5 0 1 0 14.5,12 A2.5,2.5 0 1 0 9.5,12",
        Ring = "M5,12 A7,7 0 1 0 19,12 A7,7 0 1 0 5,12", Download = "M3,12 A9,9 0 1 0 21,12 A9,9 0 1 0 3,12 M12,7.5 V16 M8.5,12.5 L12,16 L15.5,12.5",
        Gear = "M9,12 A3,3 0 1 0 15,12 A3,3 0 1 0 9,12 M12,2.5 V5 M12,19 V21.5 M2.5,12 H5 M19,12 H21.5 M5.3,5.3 L7,7 M17,17 L18.7,18.7 M5.3,18.7 L7,17 M17,7 L18.7,5.3 M6,12 A6,6 0 1 0 18,12 A6,6 0 1 0 6,12",
        Plus = "M12,5 V19 M5,12 H19", RefreshIcon = "M20,12 A8,8 0 1 1 17.7,6.3 M20,4 V9 H15";
    static Glyph Glyph24(string path, IBrush color, double size) => new() { Data = Geometry.Parse("M0,0 M24,24 " + path), Stroke = color, StrokeThickness = 1.8, Width = size, Height = size, Stretch = Stretch.Uniform,
        StrokeLineCap = PenLineCap.Round, StrokeJoin = PenLineJoin.Round, VerticalAlignment = VerticalAlignment.Center };
    static Glyph Icon18(string path, IBrush color) => Glyph24(path, color, 18);

    // Button looks (proposal §5): "gold" (primary: accent fill, 52 high, radius 10, one per screen), "quiet" (secondary:
    // surface + border, 44 high), "flat" (no box, 44 high), "row" (a 52-high list row), "tab" (game switcher segment, 44
    // high; "on" = selected). Fluent restyles the template's presenter on hover, so the states are set there.
    void AddStyles(Styles st)
    {
        Resources["ToggleSwitchFillOn"] = Th.Accent; Resources["ToggleSwitchFillOnPointerOver"] = Th.AccentHover; Resources["ToggleSwitchFillOnPressed"] = Th.AccentPress;
        Resources["ToggleSwitchKnobFillOn"] = Th.OnAccent; Resources["ToggleSwitchKnobFillOnPointerOver"] = Th.OnAccent; Resources["ToggleSwitchKnobFillOnPressed"] = Th.OnAccent;
        foreach (var k in new[] { "CheckBoxCheckBackgroundFillChecked", "CheckBoxCheckBackgroundFillCheckedPointerOver", "CheckBoxCheckBackgroundFillCheckedPressed",
            "CheckBoxCheckBackgroundStrokeChecked", "CheckBoxCheckBackgroundStrokeCheckedPointerOver", "CheckBoxCheckBackgroundStrokeCheckedPressed" }) Resources[k] = Th.Accent;
        foreach (var k in new[] { "CheckBoxCheckGlyphForegroundChecked", "CheckBoxCheckGlyphForegroundCheckedPointerOver", "CheckBoxCheckGlyphForegroundCheckedPressed" }) Resources[k] = Th.OnAccent;
        Resources["ProgressBarForeground"] = Th.Accent; Resources["ProgressBarBackground"] = new SolidColorBrush(Colors.White, 0.12);
        Resources["ComboBoxBackground"] = Th.Surface; Resources["ComboBoxBorderBrush"] = Th.Stroke; Resources["ComboBoxDropDownBackground"] = Th.Popup;
        void Look(string cls, IBrush bg, IBrush hover, IBrush pressed, IBrush fg, IBrush border, double height, double radius, Thickness pad, FontWeight weight, double size, IBrush offBg = null, IBrush offFg = null)
        {
            Style Pres(string state, IBrush b, IBrush f, IBrush edge = null)
            {
                var s = new Style(x => state == null ? x.OfType<Button>().Class(cls).Template().OfType<ContentPresenter>() : x.OfType<Button>().Class(cls).Class(state).Template().OfType<ContentPresenter>());
                s.Setters.Add(new Setter(ContentPresenter.BackgroundProperty, b)); s.Setters.Add(new Setter(ContentPresenter.ForegroundProperty, f));
                s.Setters.Add(new Setter(ContentPresenter.BorderBrushProperty, edge ?? border));
                return s;
            }
            st.Add(new Style(x => x.OfType<Button>().Class(cls)) { Setters = { new Setter(Button.MinHeightProperty, height), new Setter(Button.CornerRadiusProperty, new CornerRadius(radius)),
                new Setter(Button.PaddingProperty, pad), new Setter(Button.FontWeightProperty, weight), new Setter(Button.FontSizeProperty, size), new Setter(Button.BackgroundProperty, bg), new Setter(Button.ForegroundProperty, fg),
                new Setter(Button.BorderBrushProperty, border), new Setter(Button.BorderThicknessProperty, new Thickness(border == Brushes.Transparent ? 0 : 1)),
                new Setter(Button.VerticalContentAlignmentProperty, VerticalAlignment.Center), new Setter(Button.VerticalAlignmentProperty, VerticalAlignment.Center) } });
            // keyboard / pad focus looks like hover (plus the ring); a framed button's border brightens on both
            var hotEdge = border == Brushes.Transparent ? null : Th.Hot;
            st.Add(Pres(null, bg, fg)); st.Add(Pres(":focus-visible", hover, fg, hotEdge)); st.Add(Pres(":pointerover", hover, fg, hotEdge)); st.Add(Pres(":pressed", pressed, fg, hotEdge));
            if (offBg == null) st.Add(new Style(x => x.OfType<Button>().Class(cls).Class(":disabled")) { Setters = { new Setter(OpacityProperty, 0.45) } });
            st.Add(Pres(":disabled", offBg ?? bg, offFg ?? fg));
        }
        Look("gold", Th.Accent, Th.AccentHover, Th.AccentPress, Th.OnAccent, Brushes.Transparent, 52, 12, new Thickness(28, 0), FontWeight.SemiBold, 17, Th.Surface2, Th.Dim);
        Look("quiet", Th.Surface, Th.Surface2, new SolidColorBrush(Colors.Black, 0.40), Th.Text, Th.Stroke, 44, 10, new Thickness(18, 0), FontWeight.SemiBold, 14);
        st.Add(new Style(x => x.OfType<Button>().Class("quiet").Class("held").Template().OfType<ContentPresenter>()) { Setters = { new Setter(ContentPresenter.BackgroundProperty, Th.Surface2) } });
        Look("flat", Brushes.Transparent, Th.Surface, Th.Surface2, Th.Dim, Brushes.Transparent, 44, 10, new Thickness(12, 0), FontWeight.SemiBold, 14);
        Look("row", Brushes.Transparent, Th.Surface, Th.Surface2, Th.Text, Brushes.Transparent, 48, 0, new Thickness(16, 0), FontWeight.Normal, 14);
        Look("tab", Brushes.Transparent, Th.Surface, Th.Surface2, Th.Dim, Brushes.Transparent, 40, 10, new Thickness(16, 0), FontWeight.Medium, 15);
        // a secondary as tall as the primary beside it ("tall") and the footer's / banner's small one
        st.Add(new Style(x => x.OfType<Button>().Class("quiet").Class("tall")) { Setters = { new Setter(Button.MinHeightProperty, 52.0), new Setter(Button.CornerRadiusProperty, new CornerRadius(12)), new Setter(Button.FontSizeProperty, 15.0) } });
        st.Add(new Style(x => x.OfType<Button>().Class("quiet").Class("small")) { Setters = { new Setter(Button.MinHeightProperty, 28.0), new Setter(Button.CornerRadiusProperty, new CornerRadius(8)),
            new Setter(Button.PaddingProperty, new Thickness(12, 0)), new Setter(Button.FontSizeProperty, 12.5) } });
        st.Add(new Style(x => x.OfType<Button>().Class("gold")) { Setters = { new Setter(MinWidthProperty, 132.0), new Setter(Button.HorizontalContentAlignmentProperty, HorizontalAlignment.Center) } });
        st.Add(new Style(x => x.OfType<Button>().Class("row")) { Setters = { new Setter(Button.HorizontalAlignmentProperty, HorizontalAlignment.Stretch), new Setter(Button.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch) } });
        st.Add(new Style(x => x.OfType<Button>().Class("tab")) { Setters = { new Setter(Button.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch), new Setter(Button.VerticalContentAlignmentProperty, VerticalAlignment.Stretch) } });
        st.Add(new Style(x => x.OfType<Button>().Class("tab").Class("on").Template().OfType<ContentPresenter>()) { Setters = {
            new Setter(ContentPresenter.BackgroundProperty, Th.Surface2), new Setter(ContentPresenter.ForegroundProperty, Th.Text) } });
        st.Add(new Style(x => x.OfType<Button>().Class("tab").Class("on")) { Setters = { new Setter(Button.FontWeightProperty, FontWeight.SemiBold) } });
        st.Add(new Style(x => x.OfType<ComboBox>()) { Setters = { new Setter(MinHeightProperty, 40.0), new Setter(ComboBox.CornerRadiusProperty, new CornerRadius(10)), new Setter(BackgroundProperty, Th.Surface) } });
        Interaction(st);
        // Focus ring (proposal §6): 3 px in the title colour, 3 px outside the control, whenever focus came by keyboard or pad.
        st.Add(new Style(x => x.Is<Control>()) { Setters = { new Setter(FocusAdornerProperty, new FuncTemplate<Control>(() =>
        {
            var ring = new Border { BorderBrush = Th.Title, BorderThickness = new Thickness(3), CornerRadius = new CornerRadius(13), Margin = new Thickness(-6), IsHitTestVisible = false };
            ring.SetValue(AdornerLayer.IsClipEnabledProperty, false);   // the ring sits outside the control's bounds
            return ring;
        })) } });
    }

    // The interaction layer of every control (proposal §5; the same as Launcher.swift's Interactive): hover brightens, a
    // press darkens and scales to 0.97, the primary lifts 1 px, the pointing hand over what can be clicked, list items lit
    // in the title gold; a list grows out of its control (160 ms) and a new banner slides in (200 ms). With reduce motion
    // (Motion) only the colours change.
    void Interaction(Styles st)
    {
        var hand = new Cursor(StandardCursorType.Hand);
        foreach (var t in new[] { typeof(Button), typeof(ComboBox), typeof(ComboBoxItem), typeof(ToggleSwitch) })
            st.Add(new Style(x => x.Is(t).Not(y => y.Class(":disabled"))) { Setters = { new Setter(CursorProperty, hand) } });
        st.Add(new Style(x => x.OfType<Button>().Class("gold").Class(":pointerover")) { Setters = { new Setter(RenderTransformProperty, TransformOperations.Parse(Motion.Reduced ? "none" : "translateY(-1px)")) } });   // the primary lifts
        st.Add(new Style(x => x.OfType<Button>().Class(":pressed")) { Setters = { new Setter(RenderTransformProperty, TransformOperations.Parse(Motion.Reduced ? "none" : "scale(0.97)")) } });
        st.Add(new Style(x => x.OfType<Button>().Class("row").Class(":pressed")) { Setters = { new Setter(RenderTransformProperty, TransformOperations.Parse("none")) } });   // a full-width row: the fill says it
        // the gold primary: a soft shadow that grows on hover
        st.Add(new Style(x => x.OfType<Button>().Class("gold").Template().OfType<ContentPresenter>()) { Setters = { new Setter(ContentPresenter.BoxShadowProperty, BoxShadows.Parse("0 6 18 0 #59000000")) } });
        st.Add(new Style(x => x.OfType<Button>().Class("gold").Class(":pointerover").Template().OfType<ContentPresenter>()) { Setters = { new Setter(ContentPresenter.BoxShadowProperty, BoxShadows.Parse("0 8 24 0 #73000000")) } });
        st.Add(new Style(x => x.OfType<Button>().Class("gold").Class(":disabled").Template().OfType<ContentPresenter>()) { Setters = { new Setter(ContentPresenter.BoxShadowProperty, BoxShadows.Parse("0 0 0 0 #00000000")) } });
        // list items (Language, Start map, Launcher language) and the drop-down boxes themselves
        foreach (var k in new[] { "ComboBoxItemBackgroundPointerOver", "ComboBoxItemBackgroundSelectedPointerOver" }) Resources[k] = Th.ItemHover;
        foreach (var k in new[] { "ComboBoxItemBackgroundPressed", "ComboBoxItemBackgroundSelectedPressed", "ComboBoxItemBackgroundSelected" }) Resources[k] = Th.ItemPress;
        foreach (var k in new[] { "ComboBoxItemForegroundPointerOver", "ComboBoxItemForegroundPressed",
            "ComboBoxItemForegroundSelected", "ComboBoxItemForegroundSelectedPointerOver", "ComboBoxItemForegroundSelectedPressed" }) Resources[k] = Th.Text;
        Resources["ComboBoxBackgroundPointerOver"] = Th.Surface2; Resources["ComboBoxBackgroundPressed"] = new SolidColorBrush(Colors.Black, 0.40);
        Resources["ComboBoxBorderBrushPointerOver"] = Th.Hot; Resources["ComboBoxBorderBrushPressed"] = Th.Hot;
        st.Add(new Style(x => x.OfType<ComboBox>().Class(":focus-visible")) { Setters = { new Setter(BackgroundProperty, Th.Surface2), new Setter(BorderBrushProperty, Th.Hot) } });
        // a long drop-down (Start map, Language) scrolls within MaxDropDownHeight; its scroll bar always shows; typing jumps
        st.Add(new Style(x => x.OfType<ComboBox>().Template().OfType<ScrollViewer>()) { Setters = { new Setter(ScrollViewer.AllowAutoHideProperty, false) } });
        st.Add(new Style(x => x.OfType<ComboBox>()) { Setters = { new Setter(ComboBox.IsTextSearchEnabledProperty, true) } });
        st.Add(new Style(x => x.OfType<ComboBoxItem>()) { Setters = { new Setter(MinHeightProperty, 36.0), new Setter(VerticalContentAlignmentProperty, VerticalAlignment.Center) } });
        st.Add(new Style(x => x.OfType<ComboBoxItem>().Class(":selected")) { Setters = { new Setter(FontWeightProperty, FontWeight.SemiBold) } });
        // Colours switch at once: a BrushTransition alone was seen to stall part way (Avalonia 11.3, headless), which would leave
        // a half-lit state; the movement (press 0.97, the primary's 1 px lift) is the animated part.
        if (!_handlers) TemplateAppliedEvent.AddClassHandler<Button>((b, _) =>   // a class handler: once per process
        {
            if (!Motion.Reduced) b.Transitions = new Transitions { new TransformOperationsTransition { Property = RenderTransformProperty, Duration = TimeSpan.FromMilliseconds(120), Easing = new CubicEaseOut() } };
        });
        _handlers = true;
        if (Motion.Reduced) return;
        st.Add(new Style(x => x.OfType<Glyph>().Class("spin").PropertyEquals(IsVisibleProperty, true)) { Animations = { new Animation { Duration = TimeSpan.FromMilliseconds(900), IterationCount = IterationCount.Infinite, Children = {
            new KeyFrame { Cue = new Cue(0), Setters = { Turn("rotate(0deg)") } },
            new KeyFrame { Cue = new Cue(1), Setters = { Turn("rotate(360deg)") } } } } } });
        // entrances: a list from its control (a drop-down from its top), a banner from above
        Animation Enter(double ms, string from) => new() { Duration = TimeSpan.FromMilliseconds(ms), Easing = new CubicEaseOut(), FillMode = FillMode.Forward, Children = {
            new KeyFrame { Cue = new Cue(0), Setters = { new Setter(OpacityProperty, 0.0), Turn(from) } },
            new KeyFrame { Cue = new Cue(1), Setters = { new Setter(OpacityProperty, 1.0), Turn("none") } } } };
        st.Add(new Style(x => x.OfType<ComboBox>().Class(":dropdownopen").Template().OfType<Border>().Name("PopupBorder")) { Setters = { new Setter(RenderTransformOriginProperty, new RelativePoint(0.5, 0, RelativeUnit.Relative)) },
            Animations = { Enter(160, "translateY(-6px) scale(0.94)") } });
        st.Add(new Style(x => x.OfType<Border>().Class("banner").PropertyEquals(IsVisibleProperty, true)) { Animations = { Enter(200, "translateY(-6px)") } });
    }

    static bool _handlers;
    // A keyframe setter of RenderTransform: code-built animations need its animator named (XAML infers it).
    static Setter Turn(string ops) { var t = new Setter(RenderTransformProperty, TransformOperations.Parse(ops)); Animation.SetAnimator(t, Lerp); return t; }
    static readonly TransformLerp Lerp = new();
    sealed class TransformLerp : InterpolatingAnimator<ITransform>
    {
        public override ITransform Interpolate(double p, ITransform from, ITransform to) => TransformOperations.Interpolate((TransformOperations)from, (TransformOperations)to, p);
    }

    // The busy mark of Install / Play (a turning arc; with reduce motion it stands still), shown while the setup runs or the game plays.
    static Glyph Spinner()
    {
        var g = Glyph24("M12,3 A9,9 0 1 1 3,12", Th.Dim, 16); g.StrokeThickness = 2.2; g.IsVisible = false;
        g.Classes.Add("spin");
        return g;
    }
    readonly Glyph _installSpin = Spinner(), _playSpin = Spinner();
    readonly TextBlock _playText = new() { Text = "Play" };

    // A card (Launcher.swift panel): the surface, the accent stroke, radius 14.
    static Border Panel(Control child, Thickness pad = default) => new() { Background = Th.Surface, BorderBrush = Th.Stroke, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(14),
        Padding = pad, ClipToBounds = true, Child = child };

    // Banner (as the macOS Launcher's Banner, below the page's content): dark well with the state colour as border, icon,
    // the whole text (wrapped) with its button under it, and its × at the top right.
    static Border MakeBanner(IBrush color, string glyph, TextBlock text, Button extra = null, Button close = null)
    {
        text.Foreground = Th.Text; text.FontSize = 13; text.TextWrapping = TextWrapping.Wrap;
        var icon = Icon18(glyph, color); icon.Margin = new Thickness(0, 2, 10, 0); icon.VerticalAlignment = VerticalAlignment.Top;
        var body = new StackPanel { Spacing = 8, Children = { text } };
        if (extra != null) { extra.HorizontalAlignment = HorizontalAlignment.Left; body.Children.Add(extra); }
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 4 };
        g.Children.Add(icon); Grid.SetColumn(body, 1); g.Children.Add(body);
        if (close != null) { close.VerticalAlignment = VerticalAlignment.Top; Grid.SetColumn(close, 2); g.Children.Add(close); }
        var banner = new Border { Background = new SolidColorBrush(Colors.Black, 0.30), BorderBrush = color, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10),
            Padding = new Thickness(10), Child = g, IsVisible = false };
        banner.Classes.Add("banner");
        return banner;
    }

    void BuildSetupPanel()
    {
        _choose.Content = new TextBlock { VerticalAlignment = VerticalAlignment.Center }; _chooseDir.Content = L("Choose folder…"); _chooseDir.Classes.Add("quiet"); _clear.Content = L("Clear"); _clear.Classes.Add("quiet");
        _choose.Click += async (_, _) => await PickFiles();
        _chooseDir.Click += async (_, _) => { foreach (var f in await StorageProvider.OpenFolderPickerAsync(new() { AllowMultiple = true, Title = Tr.T("The installed game folder, the game CD or its image (.iso, .bin/.cue, .mdf), its installer, or a .zip of the game") })) if (f.TryGetLocalPath() is { } p) Add(p); };
        _clear.Click += (_, _) => { _inputs.Clear(); Refresh(); };
        var icon = Glyph24(Disc, Th.Title, 28); icon.HorizontalAlignment = HorizontalAlignment.Center; icon.StrokeThickness = 1.3;
        _dropIdle.Children.Add(icon);
        var drop = L("Drop your copy of the game here", 16); drop.FontWeight = FontWeight.SemiBold; drop.HorizontalAlignment = HorizontalAlignment.Center; _dropIdle.Children.Add(drop);
        var kinds = L("Installed game folder, game CD, disc image (.iso, .bin/.cue, .mdf), installer (Setup.exe) or .zip", 13);
        kinds.Foreground = Th.Dim; kinds.MaxWidth = 380; kinds.HorizontalAlignment = HorizontalAlignment.Center; kinds.TextAlignment = TextAlignment.Center; kinds.TextWrapping = TextWrapping.Wrap;
        _dropIdle.Children.Add(kinds);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0), Children = { _choose, _chooseDir, _clear } };
        var zone = new Grid();
        _dropRect.Fill = Th.Surface; _dropRect.Stroke = Th.Stroke;
        zone.Children.Add(_dropRect);
        // Before the selected tab's game is installed: where it goes (issue #17; HP1 the data directory's game/, HP2 <HP2Data>/game,
        // HP3 <HP3Data>/game by default), inside the drop zone so the Install button below stays in view
        _installDir.Classes.Add("quiet"); _installDir.Content = L("Install location…");
        _installDirText.Foreground = Th.Text;
        _installDir.Click += async (_, _) => { foreach (var f in await StorageProvider.OpenFolderPickerAsync(new() { Title = Tr.T("Where to install the game (an empty folder)") })) if (f.TryGetLocalPath() is { } p) InstallDir(p); };
        var to = L("Install to", 12); to.Foreground = Th.Dim;
        _installDirRow.Children.Add(Dock(_installDir, Avalonia.Controls.Dock.Right));
        _installDirRow.Children.Add(new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0), Children = { to, _installDirText } });
        var dirBlock = new StackPanel { Spacing = 10, Children = { new Border { Height = 1, Background = Th.Hairline, Margin = new Thickness(0, 6, 0, 0) }, _installDirRow } };
        dirBlock.Bind(IsVisibleProperty, _installDirRow.GetObservable(IsVisibleProperty));
        zone.Children.Add(new StackPanel { Margin = new Thickness(16), Spacing = 8, VerticalAlignment = VerticalAlignment.Center, Children = { _dropIdle, _inputsList, buttons, dirBlock } });
        _setupPanel.Children.Add(zone);
        _setupPanel.Children.Add(_stepsCard);
        _resumeNote.Text = Tr.T("You can close the window: the copy resumes next time."); _texts.Add((_resumeNote, "You can close the window: the copy resumes next time."));
    }

    // Public for the headless check: the selected tab's install folder chosen (kept in the launcher's settings, DataDir.SetHp1 /
    // SetHp2). A folder with an installed game is that game (moved by the player: used where it is now, nothing is moved).
    public void InstallDir(string path)
    {
        if (NothingToInstall || _running || _playing) return;
        try { if (_hp3Tab) DataDir.SetHp3(_home, path); else if (_hp2Tab) DataDir.SetHp2(_home, path); else { DataDir.SetHp1(_home, path); _game = path; } SetupError(null); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { SetupError(Tr.F("Could not save the install location: %@", e.Message)); }
        _edition = Edition(); if (_hp2Tab) Hp2Scan(); Refresh();
    }

    async Task PickFiles()
    {
        foreach (var f in await StorageProvider.OpenFilePickerAsync(new() { AllowMultiple = true, Title = Tr.T("The installed game folder, the game CD or its image (.iso, .bin/.cue, .mdf), its installer, or a .zip of the game") })) if (f.TryGetLocalPath() is { } p) Add(p);
    }

    // The game card (Launcher.swift gameCard): Language (every tab), Start map (HP1, while an enabled mod adds a map), Mods (HP1,
    // HP2) — on the game page under its primary, and the same rows in Settings' Game card (moved there while Settings is open).
    readonly StackPanel _gameRows = new() { Name = "GameRows" };
    readonly Border _mainCard = new(), _settingsGameCard = new() { Name = "SettingsGame" };
    readonly ContentControl _mainCardHost = new(), _settingsCardHost = new();
    void BuildReadyPanel()
    {
        _languageRow.Margin = new Thickness(16, 0, 8, 0);
        _languageRow.Children.Add(L("Language"));
        Grid.SetColumn(_language, 1); _languageRow.Children.Add(_language);
        _startMapBox.Margin = new Thickness(16, 0, 8, 0);
        _startMapBox.Children.Add(L(StartMap.Title));
        Grid.SetColumn(_startMap, 1); _startMapBox.Children.Add(_startMap);
        _modsRow.Classes.Add("row");
        _modsAlert.Data = Geometry.Parse("M0,0 M24,24 M3,12 A9,9 0 1 0 21,12 A9,9 0 1 0 3,12 M12,7.5 V13 M12,16.5 V16.51"); _modsAlert.Stroke = Th.Warn; _modsAlert.StrokeThickness = 1.8;
        _modsAlert.StrokeLineCap = PenLineCap.Round; _modsAlert.Stretch = Stretch.Uniform;
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto,Auto"), ColumnSpacing = 8 };
        row.Children.Add(L("Mods"));
        Grid.SetColumn(_modsAlert, 1); row.Children.Add(_modsAlert); Grid.SetColumn(_modsValue, 2); row.Children.Add(_modsValue);
        var chev = Glyph24(Chev, Th.Dim, 16); Grid.SetColumn(chev, 3); row.Children.Add(chev);
        _modsRow.Content = row;
        _modsRow.Click += (_, _) => OpenMods();
        Control Line(Control above) { var l = new Border { Height = 1, Background = Th.Hairline }; l.Bind(IsVisibleProperty, above.GetObservable(IsVisibleProperty)); return l; }
        foreach (var c in new Control[] { _languageRow, Line(_startMapBox), _startMapBox, Line(_modsRow), _modsRow }) _gameRows.Children.Add(c);
        _mainCard.Child = _mainCardHost; _mainCard.Background = Th.Surface; _mainCard.BorderBrush = Th.Stroke; _mainCard.BorderThickness = new Thickness(1); _mainCard.CornerRadius = new CornerRadius(14); _mainCard.ClipToBounds = true;
        _mainCardHost.Content = _gameRows;
        _readyPanel.Children.Add(_mainCard);
    }

    void BuildModsPage()
    {
        var back = _modsBack; Back(back);
        back.Click += (_, _) => { _modsOpen = false; Refresh(); };
        var openMods = new Button { Name = "OpenModsButton", Content = IconText(Folder, "Open Mods Folder") }; var refresh = new Button { Name = "RefreshMods", Content = IconText(RefreshIcon, "Refresh") };
        Button addMod = new() { Name = "AddModButton", Content = IconText(Plus, "Add Mod…") }, addFolder = new() { Name = "AddModFolderButton", Content = L("Add Folder…") };
        foreach (var b in new[] { addMod, addFolder, openMods, refresh }) b.Classes.Add("quiet");
        openMods.Click += (_, _) => { if (ModsReady) OpenFolder(Path.Combine(ModsGame, "Mods")); };
        refresh.Click += (_, _) => Refresh();
        addMod.Click += async (_, _) =>
        {
            foreach (var f in await StorageProvider.OpenFilePickerAsync(new() { AllowMultiple = true, Title = Tr.T("A mod's folder, or its archive (.zip, .7z, .rar)") })) if (f.TryGetLocalPath() is { } p) AddMod(p);
        };
        addFolder.Click += async (_, _) =>
        {
            foreach (var f in await StorageProvider.OpenFolderPickerAsync(new() { Title = Tr.T("A mod's folder, or its archive (.zip, .7z, .rar)") })) if (f.TryGetLocalPath() is { } p) AddMod(p);
        };
        _modsHint.Foreground = Th.Dim; _noMods.Foreground = Th.Dim; ((TextBlock)_modsNotice.Children[1]).Foreground = Th.Dim;
        ((Glyph)_modsNotice.Children[0]).Stroke = Th.Warn;
        _texts.Add((_modsHint, ModsIni.OrderHint)); _texts.Add((_noMods, ModsIni.NoMods));
        _modsHint.Text = Tr.T(ModsIni.OrderHint); _noMods.Text = Tr.T(ModsIni.NoMods);   // the UI language from the start, not only after a change (Retext)
        _modsPage.Children.Add(SubHeader(back, L("Mods")));
        _modsPage.Children.Add(Panel(new StackPanel { Children = { _noMods, _modsList } }, new Thickness(8)));
        _modsPage.Children.Add(_modsNotice);
        _modsPage.Children.Add(_modsHint);
        _modsPage.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { addMod, addFolder, openMods, refresh } });
    }
    Control IconText(string icon, string en) => new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { Icon18(icon, Th.Text), L(en) } };

    // The Back button of a sub-page (secondary, chevron and its label in the accent) and its header with the page title in the 40 pt serif.
    void Back(Button b)
    {
        b.Classes.Add("quiet");
        var t = L("Back"); t.Foreground = Th.Accent;
        b.Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { Glyph24(BackChev, Th.Accent, 16), t } };
    }
    static Control SubHeader(Button back, TextBlock title)
    {
        title.FontSize = 40; title.FontWeight = FontWeight.Bold; title.FontFamily = Th.Serif; title.Foreground = Th.Title; title.VerticalAlignment = VerticalAlignment.Center; title.TextTrimming = TextTrimming.CharacterEllipsis;
        return new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16, Margin = new Thickness(0, 0, 0, 12), Children = { back, title } };
    }

    // "i" in a ring (warning colour) + the dim hint lines of the Mods page; shown by RebuildMods per ModsNotice.Lines
    readonly StackPanel _modsNotice = new() { Name = "ModsNotice", Orientation = Orientation.Horizontal, Spacing = 6, IsVisible = false, Children = {
        Glyph24("M3,12 A9,9 0 1 0 21,12 A9,9 0 1 0 3,12 M12,11 V16.5 M12,7.5 V7.51", Th.Warn, 14),
        new TextBlock { Name = "ModsNoticeText", FontSize = 12, TextWrapping = TextWrapping.Wrap, MaxWidth = 860 } } };
    readonly TextBlock _modsHint = new() { Name = "ModsHint", Text = ModsIni.OrderHint, FontSize = 12, TextWrapping = TextWrapping.Wrap },
        _noMods = new() { Name = "NoMods", Text = ModsIni.NoMods, FontSize = 13, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(8) };

    // ---- Settings (DECISIONS 2026-12-17 direction A; Launcher.swift settingsView / settingsGroups): the page of cards — Game
    // (the game card's rows; the edition's note) and Launcher on the left, Files and Reset and remove on the right. Every row on
    // every tab (author 2026-12-13); the HP3 build without HP3: the Launcher card only. Row names: the Menu items they replace.
    readonly StackPanel _settingsPage = new() { Name = "SettingsPage", IsVisible = false };
    readonly Button _settingsBack = new() { Name = "SettingsBack" };
    readonly ComboBox _uiLanguage = new() { Name = "UiLanguage", MinWidth = 140, VerticalAlignment = VerticalAlignment.Center };
    readonly List<(Button Row, Func<bool> Visible, Func<bool> Enabled)> _settingsRows = new();
    readonly List<(StackPanel Rows, Border Card)> _settingsCards = new();
    Border _filesCard, _resetCard;
    bool _settingsOpen;
    Control _focusBeforeSettings;
    string _uiChoice;   // the UI language choice (Tr): null the system's
    bool _loadingUi;
    // Public for the headless check: the Settings page is open.
    public bool SettingsOpen => _settingsOpen;
    // The selected tab's game is set up (installed or a chosen folder) and its data root, where its HPEngineData lives.
    bool TabGameSet => _hp3Tab ? Hp3Root != null : _hp2Tab ? Hp2Root != null : Installed;
    string TabDataRoot => _hp3Tab ? Hp3Scope.Data(_home) : _hp2Tab ? Path.GetDirectoryName(GameScope.DataDir(_home, true)) : _game;
    bool Teaser => _hp3Tab && !Hp3Release.Available;

    void BuildSettingsPage()
    {
        Back(_settingsBack); _settingsBack.Click += (_, _) => CloseSettings();
        _settingsPage.Children.Add(SubHeader(_settingsBack, L("Settings")));
        Border Card(string header, out StackPanel rows, Control note = null)
        {
            rows = new StackPanel();
            var h = L(header, 13); h.FontWeight = FontWeight.SemiBold; h.Foreground = Th.Dim; h.Margin = new Thickness(16, 12, 16, note == null ? 4 : 2);
            var all = new StackPanel { Children = { h } };
            if (note != null) all.Children.Add(note);
            all.Children.Add(rows);
            var card = Panel(all);
            _settingsCards.Add((rows, card));
            return card;
        }
        void Row(StackPanel rows, string name, string en, Action run, bool chevron = false, bool danger = false, Func<bool> visible = null, Func<bool> enabled = null)
        {
            var b = new Button { Name = name }; b.Classes.Add("row");
            var g = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            var t = L(en); t.TextTrimming = TextTrimming.CharacterEllipsis; if (danger) t.Foreground = Th.Err;
            g.Children.Add(t);
            if (chevron) { var c = Glyph24(Chev, Th.Dim, 16); Grid.SetColumn(c, 1); g.Children.Add(c); }
            b.Content = g; b.Click += (_, _) => run();
            _settingsRows.Add((b, visible, enabled));
            var line = new Border { Height = 1, Background = Th.Hairline };
            line.Bind(IsVisibleProperty, b.GetObservable(IsVisibleProperty));
            if (rows.Children.Count > 0) rows.Children.Add(line);
            rows.Children.Add(b);
        }
        var gameNote = new ContentControl { Content = _editionDetail };
        _settingsGameCard.Child = new StackPanel { Children = { new Func<TextBlock>(() => { var h = L("Game", 13); h.FontWeight = FontWeight.SemiBold; h.Foreground = Th.Dim; h.Margin = new Thickness(16, 12, 16, 4); return h; })(), gameNote, _settingsCardHost } };
        _settingsGameCard.Background = Th.Surface; _settingsGameCard.BorderBrush = Th.Stroke; _settingsGameCard.BorderThickness = new Thickness(1); _settingsGameCard.CornerRadius = new CornerRadius(14); _settingsGameCard.ClipToBounds = true;
        bool notBusy() => !_running && !_playing;
        _filesCard = Card("Files", out var files);
        Row(files, "OpenSaves", "Open Saved Games Folder", () => OpenFolder(_hp3Tab ? Hp3Scope.SaveDir(_home) : _hp2Tab ? Hp2FrontEnd.SaveDir(_home) : Path.Combine(_game, "Save")), true, enabled: () => TabGameSet);
        Row(files, "OpenLogs", "Open Logs Folder", () => OpenFolder(_hp3Tab ? Hp3Scope.LogsDir(_home) : GameScope.LogsDir(Scope, _hp2Tab)), true);
        Row(files, "InstallAgain", "Install Again from Other Files…", () => _ = PickFiles(), true, visible: () => !NothingToInstall, enabled: notBusy);
        Row(files, "Hp2Folder", "Change Game Folder…", () => _ = Hp2ChooseFolder(), true, visible: () => _hp2Tab && !Hp2Installed, enabled: notBusy);
        Row(files, "Hp3Folder", "Change Game Folder…", () => _ = Hp3ChooseFolder(), true, visible: () => _hp3Tab && !OwnHp3 && !Hp3Installed, enabled: notBusy);
        _resetCard = Card("Reset and remove", out var reset);
        Row(reset, "ResetSettings", "Reset Settings…", () => _ = ResetSettings(), enabled: () => TabGameSet);
        Row(reset, "ResetPad", "Reset Gamepad Bindings…", () => _ = ResetPad(), enabled: () => TabGameSet && !_playing);
        Row(reset, "RemoveGame", "Remove Game…", () => _ = RemoveGame(), danger: true,
            enabled: () => (_hp3Tab ? Hp3Root != null && !OwnHp3 : _hp2Tab ? Hp2Root != null && !OwnHp2 : !_own && Installed) && notBusy());
        var launcher = Card("Launcher", out var lrows);
        var ui = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), MinHeight = 48, Margin = new Thickness(16, 0, 8, 0) };
        ui.Children.Add(L("Launcher language")); Grid.SetColumn(_uiLanguage, 1); ui.Children.Add(_uiLanguage);
        lrows.Children.Add(ui);
        lrows.Children.Add(new Border { Height = 1, Background = Th.Hairline }); lrows.Children.Add(_dataRow);   // the data folder and portable mode (MainWindow.Data.cs)
        _uiLanguage.SelectionChanged += (_, _) =>
        {
            if (_loadingUi || _uiLanguage.SelectedIndex < 0) return;
            _uiChoice = Tr.Choices[_uiLanguage.SelectedIndex]; Tr.Save(_dataDir, _uiChoice); Retext(); Refresh();
        };
        Row(lrows, "CheckUpdates", "Check for Updates", () => _ = CheckForUpdate(true));
        if (OperatingSystem.IsLinux()) Row(lrows, "AddToSteam", "Add to Steam…", () => _ = AddToSteam(), enabled: () => !_running);
        Row(lrows, "About", "About HPEngine Launcher", () => _ = About());
        var columns = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), ColumnSpacing = 16 };
        // 8 between the cards (and 12 / 8 around the page, SubHeader / Refresh): four rows in the taller card of a column
        // fit the 600-high window without the page scrolling (the Launcher card has four since the Data Folder row)
        var left = new StackPanel { Spacing = 8, Children = { _settingsGameCard, launcher } };
        var rightCol = new StackPanel { Spacing = 8, Children = { _filesCard, _resetCard } }; Grid.SetColumn(rightCol, 1);
        columns.Children.Add(left); columns.Children.Add(rightCol);
        _settingsPage.Children.Add(columns);
    }

    // The UI language changed: every text set once, again (the rest is set by Refresh).
    void Retext()
    {
        foreach (var (t, en) in _texts) t.Text = Tr.T(en);
        if (_newer != null) _updateText.Text = Tr.F("HPEngine %@ is available", _newer.Version);
    }

    void RefreshSettings()
    {
        _settingsGameCard.IsVisible = _filesCard.IsVisible = _resetCard.IsVisible = !Teaser;
        foreach (var (b, v, e) in _settingsRows) { b.IsVisible = v?.Invoke() ?? true; b.IsEnabled = e?.Invoke() ?? true; }
        // a row's hairline: none above the first shown row of its card
        foreach (var (rows, _) in _settingsCards)
        {
            bool first = true;
            foreach (var c in rows.Children)
                if (c is Border { Height: 1 } line) line.Opacity = first ? 0 : 1;
                else if (c.IsVisible) first = false;
        }
        _loadingUi = true;
        _uiLanguage.ItemsSource = Tr.Choices.Select(Tr.ChoiceLabel).ToList(); _uiLanguage.SelectedIndex = Array.IndexOf(Tr.Choices, _uiChoice);
        _loadingUi = false;
    }

    // Settings opens with the focus on its primary (Back); closing it gives the focus back to where it was (Launcher.swift
    // toggleSettings / closeSettings). Opening Settings closes Mods; opening Mods closes Settings.
    void ToggleSettings()
    {
        if (Moving) return;
        if (_settingsOpen || _dataOpen) { _dataOpen = false; CloseSettings(); return; }
        _focusBeforeSettings = FocusManager?.GetFocusedElement() as Control;
        _settingsOpen = true; _modsOpen = false;
        Refresh();
        _settingsBack.Focus(_padUsed ? NavigationMethod.Directional : NavigationMethod.Unspecified);
    }
    void CloseSettings()
    {
        _settingsOpen = false;
        Refresh();
        var to = _focusBeforeSettings; _focusBeforeSettings = null;
        if (to is { IsEffectivelyVisible: true, IsEffectivelyEnabled: true } && to.IsAttachedToVisualTree()) to.Focus(_padUsed ? NavigationMethod.Directional : NavigationMethod.Unspecified);
        else KeepFocus();
    }
    void OpenMods() { _settingsOpen = false; _modsOpen = true; Refresh(); }

    // ---- state -> view ----
    void Refresh()
    {
        Th.Use(_hp3Tab ? 3 : _hp2Tab ? 2 : 1);
        bool hp1Tab = !_hp2Tab && !_hp3Tab;
        Tab(_tabHp1, hp1Tab); Tab(_tabHp2, _hp2Tab); Tab(_tabHp3, _hp3Tab);
        _tabHp2.IsEnabled = Hp2Release.Available; _tabHp2.Opacity = Hp2Release.Available ? 1 : 0.45;
        ToolTip.SetTip(_tabHp2, Hp2Release.Tip(Hp2Release.Available) is { } tip ? Tr.T(tip) : null); ToolTip.SetShowOnDisabled(_tabHp2, true);
        _menuButton.Classes.Set("held", _settingsOpen || _dataOpen);
        _shot.Source = ShotImage(TabShots[GameTab]);
        if (_hp3Tab) RefreshHp3();   // the HP3 tab (MainWindow.Hp3.cs)
        else if (_hp2Tab) RefreshHp2();   // the HP2 tab (MainWindow.Hp2.cs)
        else RefreshHp1();
        RefreshLanguageRow();
        _settingsPage.IsVisible = _settingsOpen;
        if (_settingsOpen)
        {
            // Settings in place of the tab's page; the game card's rows move into its Game card
            _hero.IsVisible = _setupPanel.IsVisible = _actions.IsVisible = _resumeNote.IsVisible = _hp2Panel.IsVisible = _hp3Panel.IsVisible = _readyPanel.IsVisible = _modsPage.IsVisible = false;
            _mainCardHost.Content = null; _settingsCardHost.Content = _gameRows;
            RefreshSettings();
            _primary = _settingsBack;
        }
        else { _settingsCardHost.Content = null; _mainCardHost.Content = _gameRows; }
        _dataPage.IsVisible = _dataOpen;
        if (_dataOpen)
        {
            // the Data folder page in place of Settings (MainWindow.Data.cs)
            _hero.IsVisible = _setupPanel.IsVisible = _actions.IsVisible = _resumeNote.IsVisible = _hp2Panel.IsVisible = _hp3Panel.IsVisible = _readyPanel.IsVisible = _modsPage.IsVisible = false;
            _primary = _dataBack;
        }
        RefreshData();
        // a page of the whole width (Settings, Mods, HP2's New / Load Game), else the game page with the shot
        bool sub = _settingsOpen || _dataOpen || _modsPage.IsVisible || (_hp2Tab && _hp2Panel.IsVisible && !_hero.IsVisible);
        Grid.SetColumnSpan(_scroll, sub ? 3 : 1); _scroll.Width = sub ? double.NaN : 460; _scroll.Margin = new Thickness(28, 0, sub ? 28 : 0, 0);
        _page.Margin = sub ? new Thickness(0, 14, 0, 8) : new Thickness(0, 26, 4, 16);
        _shotFrame.IsVisible = !sub;
        KeepFocus();
    }

    // The HP1 tab.
    void RefreshHp1()
    {
        _hp3Panel.IsVisible = _hp2Panel.IsVisible = false; _actions.IsVisible = !_modsOpen;
        if (_running) Status(Tr.T("Installing…"), Th.Title); else if (_playing) Status(Tr.T("Playing"), Th.Ok); else if (Installed) Status(Tr.T("Ready to play"), Th.Ok); else Status(Tr.T("Not installed"), Th.Dim, false);
        _title.Text = Tr.T(GameTitle.For(_edition));
        _heroSub.Text = Tr.T("Set up once from your own copy of the game. Nothing of the game is included."); _heroSub.IsVisible = !Installed && !_running;
        _metaExtra.IsVisible = false;
        _hero.IsVisible = !_modsOpen; _modsPage.IsVisible = _modsOpen && !Setup;
        _setupPanel.IsVisible = Setup && !_modsOpen; _readyPanel.IsVisible = !Setup && !_modsOpen;
        RefreshSetup(Installed, Setup, _own);
        LoadMods();
    }

    // The game card's Language row for the selected tab (Launcher.swift tabLanguageEntries): the same chooser on every tab
    // (GameLanguage.cs). HP1: its data's language folders; HP2 / HP3: the installed language and the disc's others that setup
    // keeps in Languages/<code> (DECISIONS 2026-12-17, option (a)), written to the tab's data overlay; one language: shown, no choice.
    string TabLanguageRoot => _hp3Tab ? Hp3Root : _hp2Tab ? Hp2Root : _game;
    string TabLanguageData => Path.Combine(TabDataRoot, HPEngine.Packaging.InstallRoot.DataDirName);
    void RefreshLanguageRow()
    {
        _loadingLanguage = true;
        try
        {
            List<string> labels; int index;
            if (!_hp2Tab && !_hp3Tab)
            {
                _languages = Installed ? HPEngine.Packaging.GameLanguage.Available(_game) : new();
                var editionDisplay = EditionLabel.Describe(_edition, _languages);
                if (_languages.Count > 1) { _editionText.Text = editionDisplay.Name; _editionDetail.Text = editionDisplay.Detail; }
                _editionDetail.IsVisible = _languages.Count > 1 && !Setup && editionDisplay.Detail != null;   // the Game card's note in Settings
                string selected = HPEngine.Packaging.GameLanguage.Selected(_game);
                labels = _languages.Select(l => Tr.T(l.Label)).Prepend(Tr.T(HPEngine.Packaging.GameLanguage.DefaultLabel)).ToList();
                index = _languages.FindIndex(l => l.Code == selected) + 1;
                if (!string.IsNullOrEmpty(selected) && index == 0) { labels.Add(Tr.F("Unavailable (%@)", selected)); index = labels.Count - 1; }
            }
            else
            {
                _editionDetail.IsVisible = false;
                var root = TabLanguageRoot;
                _languages = root == null ? new() : HPEngine.Packaging.GameLanguage.Available(root);
                if (_languages.Count < 2)
                {
                    labels = _languages.Select(l => Tr.T(l.Label)).ToList();
                    if (labels.Count == 0) labels.Add(Tr.T(HPEngine.Packaging.GameLanguage.DefaultLabel));
                    index = 0;
                }
                else
                {
                    string selected = HPEngine.Packaging.GameLanguage.Selected(root, TabLanguageData);
                    labels = _languages.Select(l => Tr.T(l.Label)).Prepend(Tr.T(HPEngine.Packaging.GameLanguage.DefaultLabel)).ToList();
                    index = _languages.FindIndex(l => l.Code == selected) + 1;
                    if (!string.IsNullOrEmpty(selected) && index == 0) { labels.Add(Tr.F("Unavailable (%@)", selected)); index = labels.Count - 1; }
                }
            }
            _language.ItemsSource = labels; _language.SelectedIndex = index;
            _language.IsEnabled = !_playing && !_running && labels.Count >= 2;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        { _error = "Could not read game languages: " + e.Message; UpdateBanners(); }
        finally { _loadingLanguage = false; }
        _modsRow.IsVisible = !_hp3Tab;   // HP3 has no Mods page (DECISIONS 2026-12-16)
        if (_hp2Tab || _hp3Tab) _startMapBox.IsVisible = false;   // Start map: HP1's
    }

    // The framed shot (launcher/shots, bundled as Avalonia resources); a missing picture: the card's surface alone.
    static readonly Dictionary<string, Avalonia.Media.Imaging.Bitmap> ShotCache = new();
    // The slideshow (Shots: author 2026-12-18): the app's window ticks it (App, not the headless checks, which call ShotTick).
    public void StartSlideshow() => DispatcherTimer.Run(() => { ShotTick(DateTime.UtcNow); return true; }, TimeSpan.FromMilliseconds(250));
    // One tick at now: the shown tab's shot advances to the next of its set when it has shown for Shots.Interval while the
    // slideshow runs (the window seen, no game, the game page); a pause restarts the interval. True: it advanced.
    public bool ShotTick(DateTime now)
    {
        if (!Shots.Advances(IsVisible && WindowState != WindowState.Minimized, _playing, !_shotFrame.IsVisible)) { _shotSince = now; return false; }
        if (now - _shotSince < Shots.Interval) return false;
        _shotSince = now;
        FadeFrom(_shot.Source);
        TabShots[GameTab] = Shots.Next(GameTab, TabShots[GameTab]);
        _shot.Source = ShotImage(TabShots[GameTab]);
        return true;
    }
    // The old shot over the new one, fading out over Shots.Fade; null (a tab switch): none. Reduce motion: a plain switch.
    void FadeFrom(IImage old)
    {
        _shotPrev.Transitions = null; _shotPrev.Source = old; _shotPrev.Opacity = old == null || Motion.Reduced ? 0 : 1;
        if (_shotPrev.Opacity == 0) return;
        _shotPrev.Transitions = new Transitions { new DoubleTransition { Property = OpacityProperty, Duration = Shots.Fade, Easing = new CubicEaseInOut() } };
        _shotPrev.Opacity = 0;
    }

    public static Avalonia.Media.Imaging.Bitmap ShotImage(string name)
    {
        if (ShotCache.TryGetValue(name, out var b)) return b;
        try { using var s = AssetLoader.Open(new Uri("avares://HPEngineLauncher/shots/" + name + ".jpg")); b = new Avalonia.Media.Imaging.Bitmap(s); }
        catch (Exception) { b = null; }
        return ShotCache[name] = b;
    }
    int GameTab => _hp3Tab ? 2 : _hp2Tab ? 1 : 0;

    // The setup view and the edition chip, for the selected tab's game (HP1: its install root or the player's own folder;
    // HP2, HP3: their install root). Every tab, one look.
    void RefreshSetup(bool installed, bool setup, bool own)
    {
        // "US 1.53: exact" -> the name only (author 2026-11-20: no tier, no verified/modified wording); the chip is shown only for the player's own folder
        var parts = (_edition ?? "").Split(": ");
        _editionText.Text = _edition == null ? (own ? "Your game folder: " + _game : "Installed") : parts.Length > 1 ? string.Join(": ", parts[..^1]) : _edition;
        bool steps = _running || _step >= 0;
        _chipBox.IsVisible = (!setup || steps) && _edition == null && own; _chipBox.Background = _edition != null ? Th.Surface : null; _chipBox.BorderThickness = new Thickness(_edition != null ? 1 : 0);
        _editionText.Foreground = _edition != null ? Th.Text : Th.Dim;
        UpdateBanners();
        _inputsList.Children.Clear();
        foreach (var i in _inputs)
            _inputsList.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { Glyph24("M6,3 H14 L19,8 V21 H6 Z M14,3 V8 H19", Th.Text, 14),
                new TextBlock { Text = Path.GetFileName(i.TrimEnd('/', '\\')) is { Length: > 0 } n ? n : i, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center } } });
        _dropIdle.IsVisible = _inputs.Count == 0;
        _stepsCard.IsVisible = steps; ((Control)_dropRect.Parent).IsVisible = !steps || _inputs.Count > 0;
        _stepsList.Children.Clear();
        for (int i = 0; i < SetupProtocol.Steps.Length; i++)
        {
            var done = i < _step; var cur = i == _step && _running; var failed = i == _step && !_running;
            var mark = Glyph24(done ? Check : cur ? Spark : failed ? Cross : Ring, done ? Th.Ok : cur ? Th.Title : failed ? Th.Err : Th.Dim, 16);
            _stepsList.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Height = 34, Children = { mark,
                new TextBlock { Text = Tr.T(SetupProtocol.Steps[i].Text), VerticalAlignment = VerticalAlignment.Center, FontWeight = cur ? FontWeight.SemiBold : FontWeight.Normal, Foreground = cur ? Th.Text : Th.Dim } } });
        }
        _bar.IsVisible = _running && _step >= 2; _bar.Value = _progress; _percent.IsVisible = _bar.IsVisible; _percent.Text = $"{Math.Round(_progress * 100)}%";
        bool ready = installed && !_running && _inputs.Count == 0;
        _play2.IsVisible = ready; _play2.IsEnabled = !_playing;
        _playSpin.IsVisible = _playing; ((StackPanel)_play2.Content).Children[1].IsVisible = !_playing; _playText.Text = Tr.T(_playing ? "Playing…" : "Play");
        _installSpin.IsVisible = _running;
        _install.IsVisible = !ready && (_inputs.Count > 0 || _running); _installText.Text = Tr.T(_running ? "Installing…" : installed ? "Install Again" : "Install");
        _install.IsEnabled = _inputs.Count > 0 && !_running && !_playing;
        _resumeNote.IsVisible = _running;
        // one primary per screen: "Choose…" while nothing is chosen, then Install
        _choose.Classes.Set("gold", _inputs.Count == 0); _choose.Classes.Set("quiet", _inputs.Count > 0); ((TextBlock)_choose.Content).Text = Tr.T(_inputs.Count == 0 ? "Choose…" : "Add more…");
        _chooseDir.IsVisible = !_running; _choose.IsVisible = !_running;
        _clear.IsVisible = _inputs.Count > 0;
        _installDirRow.IsVisible = !own && !installed && !_running; _installDirText.Text = _hp3Tab ? Hp3Game : _hp2Tab ? Hp2Game : _game;
        _primary = _modsOpen ? _modsBack : ready ? _play2 : _install.IsVisible ? _install : _choose;
    }

    // The status line: a dot (filled: ready / playing / installing; a ring: not installed) and its words in the status colour.
    void Status(string text, IBrush color, bool filled = true)
    {
        _status.Text = text; _status.Foreground = color;
        _statusDot.Fill = filled ? color : Brushes.Transparent; _statusDot.Stroke = filled ? Brushes.Transparent : Th.Dim;
    }

    // A game tab: its name (selected: the text colour, semibold, the surface behind it and the accent underline).
    static void Tab(Button b, bool on)
    {
        b.Classes.Set("on", on);
        var g = (Grid)b.Content;
        ((TextBlock)g.Children[0]).FontWeight = on ? FontWeight.SemiBold : FontWeight.Medium;
        ((TextBlock)g.Children[0]).Foreground = on ? Th.Text : Th.Dim;
        g.Children[1].IsVisible = on;
    }
    // The tab's content: the name and the underline (2 px, inset 16, 3 px above the bottom).
    Grid TabContent(string en)
    {
        var t = L(en, 15); t.HorizontalAlignment = HorizontalAlignment.Center;
        return new Grid { Children = { t, new Border { Height = 2, CornerRadius = new CornerRadius(1), Background = Th.Accent, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 3), IsVisible = false } } };
    }

    void UpdateBanners()
    {
        _warningText.Text = _warning; _warningBanner.IsVisible = _warning != null;   // a run's override miss or an unreadable setup line: the selected tab's (reset on a tab switch)
        // An unfinished rollback of an earlier update stays on screen while its marker exists (SelfUpdate.IncompleteNotice).
        var shown = _hp3Tab ? Hp3Scope.Error(_hp3Error, _launcherError) : GameScope.Error(_hp2Tab, _error, _hp2Error, _launcherError);
        var error = shown ?? SelfUpdate.IncompleteNotice(_appDir);
        _errorText.Text = error; _errorBanner.IsVisible = error != null;
        _openLog.IsVisible = error != null && ReferenceEquals(error, _hp3Tab ? _hp3RunError : _hp2Tab ? _hp2RunError : _runError);   // a failed run of this game: its log
        _dismiss.IsVisible = shown != null;   // an unfinished rollback's notice stays
        Avalonia.Automation.AutomationProperties.SetName(_dismiss, Tr.T("Dismiss")); ToolTip.SetTip(_dismiss, Tr.T("Dismiss"));
        _bannerBox.IsVisible = _warningBanner.IsVisible || _errorBanner.IsVisible;
    }

    // Public for the headless check: what the error banner's "Open log" opens for the selected tab's last run (GameScope.LogToOpen).
    public string LogToOpen() => _hp3Tab ? GameScope.LogToOpen(Hp3Scope.LogsDir(_home), Hp3Scope.ConsoleLog(LogFile(false)), _hp3RunLogsBefore)
        : GameScope.LogToOpen(GameScope.LogsDir(Scope, _hp2Tab), LogFile(_hp2Tab), _hp2Tab ? _hp2RunLogsBefore : _runLogsBefore);

    // The error banner's × (and pad B / Escape on its buttons): clears the shown error only (GameScope.Dismiss).
    void DismissError()
    {
        if (_hp3Tab) { (_hp3Error, _launcherError) = Hp3Scope.Dismiss(_hp3Error, _launcherError); if (_hp3Error == null) _hp3RunError = null; UpdateBanners(); return; }
        (_error, _hp2Error, _launcherError) = GameScope.Dismiss(_hp2Tab, _error, _hp2Error, _launcherError);
        if (_error == null) _runError = null;
        if (_hp2Error == null) _hp2RunError = null;
        UpdateBanners();
    }

    static Button Chevron(string name, string path, bool on)
    {
        var b = new Button { Name = name, IsEnabled = on, Width = 44, Padding = new Thickness(0),
            Content = new Glyph { Data = Geometry.Parse(path), Stroke = on ? Th.Text : Th.Dim, StrokeThickness = 1.6, StrokeLineCap = PenLineCap.Round, StrokeJoin = PenLineJoin.Round, HorizontalAlignment = HorizontalAlignment.Center } };
        b.Classes.Add("flat"); b.Opacity = on ? 1 : 0.4;
        return b;
    }

    void LoadMods() { _mods = ModsReady ? ModsIni.Load(ModsGame, ModsData) : new List<ModEntry>(); RebuildMods(); }

    void RebuildMods()
    {
        _modsList.Children.Clear();
        // HP1's slots name their mod set (ModsNotice); HP2's slot notice is not ported (what HP2 does with such a save is not established)
        var notice = ModsReady ? (_hp2Tab ? new List<string>() : ModsNotice.Lines(_game, _mods)).Concat(ModsIni.Misplaced(ModsGame, _mods)).Concat(ModsIni.Conflicts(ModsGame, ModsData)).ToList() : new List<string>();
        _modsNotice.IsVisible = notice.Count > 0;
        ((TextBlock)_modsNotice.Children[1]).Text = string.Join("\n", notice);
        _noMods.IsVisible = _mods.Count == 0; _modsHint.IsVisible = _mods.Any(m => m.Enabled);
        _modsValue.Text = _mods.Count == 0 ? Tr.T("None") : Tr.F("%@ of %@ on", _mods.Count(m => m.Enabled).ToString(), _mods.Count.ToString()); _modsAlert.IsVisible = notice.Count > 0;
        Avalonia.Automation.AutomationProperties.SetName(_modsAlert, Tr.T("Notes"));
        // The start maps of the mods as they are enabled now; the chosen one stays while it is still there, else "Game".
        var chosen = SelectedMap;
        _addedMaps = _play2.IsVisible && !_hp2Tab ? StartMap.Added(_game) : new();
        _startMap.ItemsSource = StartMap.Labels(_addedMaps).Prepend(Tr.T(StartMap.Game)).ToList();
        _startMap.SelectedIndex = _addedMaps.FindIndex(m => m.Map == chosen) + 1;
        _startMapBox.IsVisible = _addedMaps.Count > 0; _startMap.IsEnabled = !_playing;
        int firstOff = _mods.FindIndex(m => !m.Enabled), enabledCount = firstOff < 0 ? _mods.Count : firstOff;
        for (int i = 0; i < _mods.Count; i++)
        {
            var m = _mods[i]; int idx = i;
            var sw = new ToggleSwitch { Name = "Mod_" + m.Name, IsChecked = m.Enabled, OnContent = null, OffContent = null, IsEnabled = !_playing, VerticalAlignment = VerticalAlignment.Center, MinWidth = 0 };
            sw.IsCheckedChanged += (_, _) =>
            {
                var on = sw.IsChecked == true; if (on == m.Enabled) return;
                _mods.RemoveAt(idx); _mods.Insert(_mods.Count(x => x.Enabled), m with { Enabled = on });   // on: last of the enabled (wins); off: first of the disabled
                SaveMods();
            };
            var up = Chevron("Up_" + m.Name, "M3,8 L7,4 L11,8", m.Enabled && i > 0 && !_playing);
            var down = Chevron("Down_" + m.Name, "M3,4 L7,8 L11,4", m.Enabled && i < enabledCount - 1 && !_playing);
            up.Click += (_, _) => { (_mods[idx - 1], _mods[idx]) = (_mods[idx], _mods[idx - 1]); SaveMods(); };
            down.Click += (_, _) => { (_mods[idx + 1], _mods[idx]) = (_mods[idx], _mods[idx + 1]); SaveMods(); };
            var name = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
            // The apply order of an enabled mod (1 first; a higher number wins a file both have), as Launcher.swift orderLabel.
            if (m.Enabled) name.Children.Add(new TextBlock { Name = "ModOrder_" + m.Name, Text = (i + 1).ToString(), FontSize = 11, Foreground = Th.Dim, MinWidth = 12, VerticalAlignment = VerticalAlignment.Center });
            name.Children.Add(new TextBlock { Text = m.Name, Foreground = m.Enabled ? Th.Text : Th.Dim, TextTrimming = TextTrimming.CharacterEllipsis });
            if (!m.Present) name.Children.Add(new TextBlock { Text = Tr.T("folder missing"), FontSize = 12, Foreground = Th.Warn, VerticalAlignment = VerticalAlignment.Center });
            Control label = name;
            if (_hp2Tab && ModsIni.NewerEngine(ModsGame, m) is string newer)   // HP2: under the mod, the line Play refuses with
                label = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 4), Children = { name,
                    new TextBlock { Name = "ModNewer_" + m.Name, Text = newer, FontSize = 12, Foreground = Th.Warn, TextWrapping = TextWrapping.Wrap } } };
            var remove = Chevron("Remove_" + m.Name, "M3,3 L11,11 M11,3 L3,11", !_playing && m.Present);
            Avalonia.Automation.AutomationProperties.SetName(remove, Tr.F("Remove %@", m.Name)); ToolTip.SetTip(remove, Tr.F("Remove %@", m.Name));
            remove.Click += (_, _) => _ = RemoveMod(m.Name);
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto,Auto"), MinHeight = 44 };
            row.Children.Add(sw); Grid.SetColumn(label, 1); row.Children.Add(label);
            if (m.Enabled) { Grid.SetColumn(up, 2); row.Children.Add(up); Grid.SetColumn(down, 3); row.Children.Add(down); }
            if (m.Present) { Grid.SetColumn(remove, 4); row.Children.Add(remove); }
            _modsList.Children.Add(new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(8, 0), Background = m.Enabled ? Th.Surface : null, Child = row });
        }
    }

    void SaveMods()
    {
        if (!ModsReady) return;
        try { ModsIni.Save(ModsGame, _mods, ModsData); SetupError(null); }
        catch (Exception e) { SetupError(Tr.F("Could not save the mod list: %@", e.Message)); }
        LoadMods(); Refresh2();
    }

    // Add (button or a drop on the Mods page): ModsIni.Add, the mod listed switched off.
    void AddMod(string source)
    {
        if (!ModsReady || _playing) return;
        SetupError(ModsIni.Add(ModsGame, source));
        Refresh();
    }

    async Task RemoveMod(string name)
    {
        if (!ModsReady || _playing) return;
        var text = Tr.F(OperatingSystem.IsWindows() ? "Remove the mod %@? Its folder is moved to the Recycle Bin." : "Remove the mod %@? Its folder is deleted permanently.", name);
        if (!await Confirm("Remove mod?", text, "Remove")) return;
        try { ModsIni.Remove(ModsGame, ModsData, _mods, name, OperatingSystem.IsWindows() ? Recycle : null); SetupError(null); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { SetupError(Tr.F("Could not remove the mod: %@", e.Message)); }
        Refresh();
    }
    void Refresh2() => UpdateBanners();

    // ---- focus and gamepad (proposal §6) ----
    // Focus lost (start, a rebuilt page): the screen's primary button gets it; with a pad in use the ring shows.
    void KeepFocus()
    {
        var f = FocusManager?.GetFocusedElement() as Control;
        if (f != null && f.IsAttachedToVisualTree() && f.IsEffectivelyVisible && f.IsEffectivelyEnabled) return;
        var to = _primary is { IsEffectivelyVisible: true, IsEffectivelyEnabled: true } ? _primary
            : _hp3Tab ? _hp3Panel.GetLogicalDescendants().OfType<Button>().FirstOrDefault(b => b.IsEffectivelyVisible && b.IsEffectivelyEnabled)
            : _hp2Tab ? _hp2Panel.GetLogicalDescendants().OfType<Button>().FirstOrDefault(b => b.IsEffectivelyVisible && b.IsEffectivelyEnabled) : null;
        to?.Focus(_padUsed ? NavigationMethod.Directional : NavigationMethod.Unspecified);
    }

    // One gamepad button (PadMap numbers; what it does is PadMap.For, the answer launcher/Launcher.swift shares): A = activate
    // the focused control, B = back (popup, sub-page), LB/RB = game, Start = Settings, Y = Play, d-pad / stick = move through the
    // one focus column (inside an open menu or list: its items).
    public void Pad(int button)
    {
        _padUsed = true; _padHints.IsVisible = true;
        var f = FocusManager?.GetFocusedElement() as Control;
        bool popup = f != null && (TopLevel.GetTopLevel(f) != this || f is ComboBox { IsDropDownOpen: true });
        if (f == null || (!popup && !f.IsEffectivelyVisible)) { KeepFocus(); f = FocusManager?.GetFocusedElement() as Control; }
        else if (!popup) f.Focus(NavigationMethod.Directional);   // the ring shows from the first press
        void Key(Key k) => f?.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = k, Source = f });
        // HP3: RB on HP2 selects it, LB on it goes back to HP2; otherwise the HP2 tab's answers
        if (!popup && ((button == PadMap.RB && _hp2Tab) || (button == PadMap.LB && _hp3Tab))) { Click(_hp3Tab ? _tabHp2 : _tabHp3); return; }
        var act = PadMap.For(button, popup, _hp2Tab || _hp3Tab);
        switch (act)
        {
            case PadAction.Activate: Key(Avalonia.Input.Key.Enter); break;
            case PadAction.Escape: Key(Avalonia.Input.Key.Escape); break;
            case PadAction.Back: GoBack(); break;
            case PadAction.Hp1: Click(_tabHp1); break;
            case PadAction.Hp2: Click(_tabHp2); break;
            case PadAction.Menu: ToggleSettings(); break;
            case PadAction.Play: if (_play2.IsEffectivelyVisible && _play2.IsEnabled) Play(); break;
            case PadAction.KeyUp: Key(Avalonia.Input.Key.Up); break;
            case PadAction.KeyDown: Key(Avalonia.Input.Key.Down); break;
            case PadAction.Previous or PadAction.Next:
                if (f != null && KeyboardNavigationHandler.GetNext(f, act == PadAction.Previous ? NavigationDirection.Previous : NavigationDirection.Next) is Control next)
                    next.Focus(NavigationMethod.Directional);
                break;
        }
    }

    static void Click(Button b) => b.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
    // The visible sub-page's Back (Mods, HP2 New/Load Game): pad B and Escape.
    void GoBack()
    {
        if (_dismiss.IsEffectivelyVisible && FocusManager?.GetFocusedElement() is { } f && (f == _dismiss || f == _openLog)) { DismissError(); return; }   // on the error banner: close it
        if (_dataOpen) { if (_moveCancel == null) Click(_dataBack); return; }
        if (_settingsOpen) { CloseSettings(); return; }
        if (this.GetLogicalDescendants().OfType<Button>().FirstOrDefault(b => b.Name is "ModsBack" or "Hp2Back" && b.IsEffectivelyVisible) is { } back) Click(back);
    }

    // The keyboard shortcuts of both launchers (launcher/Launcher.swift): Ctrl+1 / 2 / 3 the game, Ctrl+, Settings,
    // Escape Back (macOS: Cmd for Ctrl). Enter presses the focused button, which starts on the screen's primary.
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled) return;
        bool ctrl = e.KeyModifiers == KeyModifiers.Control;
        if (ctrl && e.Key is Avalonia.Input.Key.D1 or Avalonia.Input.Key.D2) Click(e.Key == Avalonia.Input.Key.D2 ? _tabHp2 : _tabHp1);
        else if (ctrl && e.Key == Avalonia.Input.Key.D3) Click(_tabHp3);
        else if (ctrl && e.Key == Avalonia.Input.Key.OemComma) ToggleSettings();
        else if (e.Key == Avalonia.Input.Key.Escape && e.KeyModifiers == KeyModifiers.None) GoBack();
        else return;
        e.Handled = true;
    }

    // Polls the pad (the SDL3 library in HPEngine/, Gamepad.cs) while this window is in front (under gamescope: always) and no game runs.
    public void StartGamepad()
    {
        if (!Gamepad.Load(Path.Combine(_appDir, "HPEngine"))) return;
        uint last = 0;
        DispatcherTimer.Run(() =>
        {
            var now = Gamepad.Read();
            _padHints.IsVisible = now != null;
            // Under gamescope (Steam Deck Game Mode) the window may never become "active" (no X focus event reaches it) while it
            // is the only window shown: the pad acts whenever no game runs (author 2026-12-12: the Launcher ignored the pad).
            if (now is uint bits && (IsActive || GameModeWindow.Active()) && !_playing)
                foreach (var b in PadMap.Pressed(bits, last)) Pad(b);
            last = now ?? 0;
            return true;
        }, TimeSpan.FromMilliseconds(50));
    }

    // ---- install ----
    // Public for the headless check: a dropped or chosen path.
    public void Add(string path)
    {
        if (NothingToInstall) return;
        if (!_inputs.Contains(path)) _inputs.Add(path);
        SetupError(null); _step = -1; _modsOpen = false; Refresh();
    }

    // The selected tab's game is the copy next to the Launcher (HP1 _own, HP3 OwnHp3), or the HP3 teaser: nothing to install.
    bool NothingToInstall => _hp3Tab ? !Hp3Release.Available || OwnHp3 : _own && !_hp2Tab;

    void Install()
    {
        if (NothingToInstall || _inputs.Count == 0 || _running || _playing) return;
        if (!File.Exists(Exe("HP1Setup"))) { SetupError($"HP1Setup was not found (the HPEngine folder must stay next to the Launcher) ({Exe("HP1Setup")})."); Refresh(); return; }
        _running = true; SetupError(null); _warning = null; _step = 0; _progress = 0; _discLanguages.Clear();
        var psi = new ProcessStartInfo(Exe("HP1Setup")) { RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true, CreateNoWindow = true, UseShellExecute = false };
        if (_hp2Tab || _hp3Tab) { psi.ArgumentList.Add("--game"); psi.ArgumentList.Add(_hp3Tab ? "hp3" : "hp2"); }
        psi.ArgumentList.Add("--dest"); psi.ArgumentList.Add(_hp3Tab ? Hp3Game : _hp2Tab ? Hp2Game : _game);
        if (_installLanguage != null) { psi.ArgumentList.Add("--language"); psi.ArgumentList.Add(_installLanguage); _installLanguage = null; }
        foreach (var i in _inputs) psi.ArgumentList.Add(i);
        var odd = new List<string>();
        void Line(string l) => Dispatcher.UIThread.Post(() => { if (l != null) Handle(l, odd); });   // posted in line order per stream
        try
        {
            _setup = Process.Start(psi);
            _setup.StandardInput.Close();
            _setup.OutputDataReceived += (_, e) => Line(e.Data);
            _setup.ErrorDataReceived += (_, e) => Line(e.Data);
            _setup.BeginOutputReadLine(); _setup.BeginErrorReadLine();
            var p = _setup;
            _ = Task.Run(async () =>
            {
                await p.WaitForExitAsync();
                Dispatcher.UIThread.Post(() =>   // after the queued output lines
                {
                    _running = false;
                    if (_discLanguages.Count > 0) { _step = -1; Refresh(); _ = AskLanguage(); return; }   // ERROR choose_language: ask, run again
                    if (p.ExitCode != 0 && (_hp3Tab ? _hp3Error : _hp2Tab ? _hp2Error : _error) == null)
                        SetupError($"The setup stopped unexpectedly (code {p.ExitCode})." + (odd.Count > 0 ? " Its output: " + string.Join(" | ", odd.TakeLast(3)) : ""));
                    if (_hp2Tab) Hp2Scan();
                    Refresh();
                });
            });
        }
        catch (Exception e) { SetupError(e.Message); _running = false; }
        Refresh();
    }

    // Public for the headless check: one HP1Setup line applied to the state.
    public void Handle(string line, List<string> odd)
    {
        var l = SetupProtocol.Parse(line);
        switch (l.Kind)
        {
            case SetupKind.Step: _step = l.Index; _progress = 0; break;
            case SetupKind.Progress: _progress = l.Progress; break;
            case SetupKind.Error when l.Key == DiscLanguage.ErrorKey && _discLanguages.Count > 0: break;   // asked when the setup ends
            case SetupKind.Error: SetupError(l.Text); _edition = Edition(); _discLanguages.Clear(); break;   // the installed edition is still the marker's
            case SetupKind.Language: _discLanguages.Add((l.Key, l.Text)); break;
            case SetupKind.Warning: case SetupKind.Report: break;   // log only (author 2026-11-20): every copy runs
            case SetupKind.Edition: _edition = l.Text; break;
            case SetupKind.Done: _step = SetupProtocol.Steps.Length; _inputs.Clear(); _edition = Edition(); break;
            case SetupKind.Malformed:
                odd.Add(l.Raw);
                _warning = $"Unexpected output from the setup ({l.Text}): {l.Raw}"; break;
        }
        Refresh();
    }

    // ---- play ----
    void Play()
    {
        if (_playing) return;
        LoadMods();   // the folders as they are now
        if (ModsIni.Missing(_mods) is string gone) { _error = gone; Refresh(); return; }
        if (!File.Exists(Exe("HPEngine"))) { _error = $"HPEngine was not found (the HPEngine folder must stay next to the Launcher) ({Exe("HPEngine")})."; Refresh(); return; }
        try
        {
            var logFile = LogFile(false);
            Directory.CreateDirectory(Path.GetDirectoryName(logFile));
            var log = new StreamWriter(new FileStream(logFile, FileMode.Create, FileAccess.Write, FileShare.ReadWrite)) { AutoFlush = true };   // the run's own console output (crashes included)
            var psi = new ProcessStartInfo(Exe("HPEngine")) { WorkingDirectory = _game, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true, UseShellExecute = false, CreateNoWindow = true };
            foreach (var a in StartMap.PlayArgs(_game, SelectedMap)) psi.ArgumentList.Add(a);
            var said = new List<string>();   // the engine's console output, for the error banner
            _runLogsBefore = GameScope.RunLogs(GameScope.LogsDir(_game, false));
            var p = Process.Start(psi); _play = p; p.StandardInput.Close();
            p.OutputDataReceived += (_, e) => { lock (log) if (e.Data != null) { log.WriteLine(e.Data); said.Add(e.Data); } HideForGame(e.Data); };
            p.ErrorDataReceived += (_, e) => { lock (log) if (e.Data != null) { log.WriteLine(e.Data); said.Add(e.Data); } };
            p.BeginOutputReadLine(); p.BeginErrorReadLine();
            _playing = true; _error = null;
            _ = Task.Run(async () =>
            {
                await p.WaitForExitAsync(); lock (log) log.Dispose();
                Dispatcher.UIThread.Post(() =>
                {
                    _playing = false; ShowAfterGame();
                    lock (log) _warning = EngineError.RunWarning(said);
                    if (p.ExitCode != 0) lock (log) _error = _runError = EngineError.Banner(said, p.ExitCode);
                    Refresh();
                });
            });
        }
        catch (Exception e) { _error = e.Message; }
        Refresh();
    }

    // Steam Deck Game Mode (GameModeWindow): the window unmaps once the engine's window is on screen, maps again when it exits.
    bool _hiddenForGame;
    void HideForGame(string line)
    {
        if (GameModeWindow.GameWindowShown(line) && GameModeWindow.Active())
            Dispatcher.UIThread.Post(() => { if (_playing && !_hiddenForGame) { _hiddenForGame = true; Hide(); } });
    }
    void ShowAfterGame()
    {
        if (!_hiddenForGame) return;
        _hiddenForGame = false; Show(); Activate();
    }

    // ---- Settings actions ----
    async Task ResetSettings()
    {
        if (!await Confirm("Reset settings?", "Video, sound and control settings go back to the game's defaults. Saved games are kept. The old files are moved to HPEngineData/settings-backup.", "Reset")) return;
        var data = Path.Combine(TabDataRoot, "HPEngineData");   // the selected tab's game (HP2, HP3: <HP2Data> / <HP3Data>)
        foreach (var n in new[] { "Default.ini", "DefUser.ini" })   // the overlay HPEngine writes; the game's own ini files are never changed
        {
            var f = Path.Combine(data, n);
            if (!File.Exists(f)) continue;
            var bak = Path.Combine(data, "settings-backup"); Directory.CreateDirectory(bak);
            File.Move(f, Path.Combine(bak, $"{n}.{DateTime.Now:yyyyMMdd-HHmmss}"), true);
        }
    }

    async Task ResetPad()
    {
        if (!await Confirm("Reset gamepad bindings?", "The gamepad buttons and the left stick go back to their default actions. Keyboard and mouse bindings and all other settings are kept.", "Reset")) return;
        // the selected tab's game: the same rule for HP2 / HP3
        try { PadReset.Rebound(TabDataRoot, true); } catch (IOException e) { SetupError(e.Message); Refresh(); }
    }

    // Remove the installed game copy (saved games, settings and mods kept unless asked). Windows: Recycle Bin; Linux: permanent.
    async Task RemoveGame()
    {
        if (_hp3Tab && !Hp3Installed)
        {
            // HP3 played from a folder the player chose (no installed copy): forget the folder, its files untouched
            if (Hp3Root is not { } r3 || OwnHp3 || _running || _playing) return;
            if (!await Confirm("Remove game?", Tr.F("HPEngine forgets the game folder %@. Its files are not touched; saved games and settings are kept.", r3), "Remove")) return;
            try { File.Delete(Hp3Scope.RootFile(_home)); _hp3Error = null; } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _hp3Error = Tr.F("Could not remove the game: %@", e.Message); }
            Refresh(); return;
        }
        bool hp2 = _hp2Tab, hp3 = _hp3Tab;
        if ((hp3 ? OwnHp3 : hp2 ? Hp2Root == null || OwnHp2 : _own || !Installed) || _running || _playing) return;
        if (hp2 && !Hp2Installed)
        {
            // HP2 played from a folder the player chose (no installed copy): forget the folder, its files untouched
            if (!await Confirm("Remove game?", Tr.F("HPEngine forgets the game folder %@. Its files are not touched; saved games and settings are kept.", Hp2Root), "Remove")) return;
            try { File.Delete(Hp2RootFile); SetupError(null); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { SetupError(Tr.F("Could not remove the game: %@", e.Message)); }
            _hp2Page = "Main"; Hp2Scan(); Refresh(); return;
        }
        string root = hp3 ? Hp3Game : hp2 ? Hp2Game : _game;
        var fate = OperatingSystem.IsWindows() ? "It is moved to the Recycle Bin." : "It is deleted permanently (there is no portable trash on Linux).";
        var all = new CheckBox { Name = "AlsoDelete", Content = Tr.T("Also delete saved games, settings and mods") };
        var d = Dialog(Tr.T("Remove game?"), 460);
        var yes = new Button { Content = Tr.T("Remove"), MinWidth = 96, Foreground = Th.Err }; var no = new Button { Content = Tr.T("Cancel"), MinWidth = 96 };
        yes.Classes.Add("quiet"); no.Classes.Add("quiet");
        yes.Click += (_, _) => d.Close(true); no.Click += (_, _) => d.Close(false);
        d.Content = new StackPanel { Margin = new Thickness(20), Spacing = 14, Children = {
            new TextBlock { Text = $"The installed game copy in {root} is removed. Saved games, settings and mods are kept. {fate} Your own game files are not touched.", TextWrapping = TextWrapping.Wrap },
            all, new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { no, yes } } } };
        if (!await d.ShowDialog<bool>(this)) return;
        try
        {
            GameRemoval.Remove(root, all.IsChecked == true, OperatingSystem.IsWindows() ? Recycle : null);
            // a chosen HP2 folder (Change Game Folder…) is forgotten too, its files untouched: otherwise the tab falls back to
            // it and the removed game still shows as playable (author 2026-12-13)
            if (hp2 && File.Exists(Hp2RootFile)) File.Delete(Hp2RootFile);
            // HP2's saved games and settings live beside its install root (Hp2FrontEnd.SaveDir, InstallRoot.Hp2DataDir)
            if (hp2 && all.IsChecked == true)
                foreach (var dir in new[] { Hp2FrontEnd.SaveDir(_home), GameScope.DataDir(_home, true) }.Where(Directory.Exists))
                    if (OperatingSystem.IsWindows()) Recycle(dir); else GameRemoval.Walk(dir, false);
            // HP3 the same: a chosen folder forgotten; its saves, settings and logs in <HP3Data>/HPEngineData (Hp3Scope.DataDir)
            if (hp3 && File.Exists(Hp3Scope.RootFile(_home))) File.Delete(Hp3Scope.RootFile(_home));
            if (hp3 && all.IsChecked == true && Directory.Exists(Hp3Scope.DataDir(_home)))
                if (OperatingSystem.IsWindows()) Recycle(Hp3Scope.DataDir(_home)); else GameRemoval.Walk(Hp3Scope.DataDir(_home), false);
            SetupError(null); _warning = null; _step = -1; _edition = null;
        }
        catch (Exception e) { SetupError(Tr.F("Could not remove the game: %@", e.Message)); }
        if (hp2) { _hp2Page = "Main"; Hp2Scan(); }
        Refresh();
    }

    static void Recycle(string p)
    {
        if (Directory.Exists(p)) Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(p, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
        else Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(p, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
    }

    // Linux: HPEngine as a non-Steam game (SteamShortcuts.cs). Always asked first; nothing is written while Steam runs.
    async Task AddToSteam()
    {
        var exe = Environment.ProcessPath;
        if (!await Confirm("Add to Steam", $"Add HPEngine to your Steam library as a non-Steam game? Steam will start this Launcher ({exe}). Close Steam completely first. "
            + "Steam's shortcut list is saved as a backup copy next to it; every Steam account on this computer gets the entry (once).", "Add")) return;
        string text;   // fire-and-forget from the menu: an exception here would vanish unseen, so it is shown
        try { text = SteamShortcuts.AddTo(SteamShortcuts.FindRoot(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)), "HPEngine", exe, Path.GetDirectoryName(exe), SteamShortcuts.SteamRunning); }
        catch (Exception e) { text = "Could not add HPEngine to Steam: " + e.Message; }
        await Confirm("Add to Steam", text, "OK", false);
    }

    // About (author 2026-12-14): what HPEngine is, nothing per game (each tab already shows its own state).
    async Task About()
        => await Confirm("HPEngine Launcher " + _version,
            "HPEngine runs the Harry Potter PC games (2001-2004) from your own copies. No game files are included.", "OK", false);

    // The disc's languages (the setup's LANGUAGE lines): the player picks one, the setup runs again with --language; Cancel
    // leaves the chosen files in place.
    async Task AskLanguage()
    {
        var langs = _discLanguages.ToList(); _discLanguages.Clear();
        var d = Dialog(Tr.T("Game language"), 420);
        var list = new ComboBox { Name = "DiscLanguage", MinWidth = 220, ItemsSource = langs.Select(l => l.Name).ToList(),
            SelectedIndex = Math.Max(0, langs.FindIndex(l => l.Code == DiscLanguage.Default(langs, SystemLanguage))) };
        var yes = new Button { Name = "DiscLanguageInstall", Content = Tr.T("Install"), MinWidth = 96 }; var no = new Button { Content = Tr.T("Cancel"), MinWidth = 96 };
        yes.Classes.Add("quiet"); no.Classes.Add("quiet");
        yes.Click += (_, _) => d.Close(true); no.Click += (_, _) => d.Close(false);
        d.Content = new StackPanel { Margin = new Thickness(20), Spacing = 14, Children = {
            new TextBlock { Text = Tr.T("This disc has the game in several languages. Which one should be installed?"), TextWrapping = TextWrapping.Wrap }, list,
            new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { no, yes } } } };
        if (!await d.ShowDialog<bool>(this) || list.SelectedIndex < 0) return;
        _installLanguage = langs[list.SelectedIndex].Code;
        Install();
    }

    // A dialog in the selected game's colours.
    Window Dialog(string title, double width)
    {
        var d = new Window { Title = title, Width = width, SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.CenterOwner, CanResize = false, Background = new SolidColorBrush(Th.Popup.Color), Foreground = Th.Text, FontSize = 14 };
        AddStyles(d.Styles);   // a Style has one owner (Avalonia 11): the dialog gets its own copies
        return d;
    }

    async Task<bool> Confirm(string title, string text, string ok, bool cancel = true)
    {
        var d = Dialog(Tr.T(title), 420);
        var yes = new Button { Content = Tr.T(ok), MinWidth = 96 }; var no = new Button { Content = Tr.T("Cancel"), MinWidth = 96, IsVisible = cancel };
        yes.Classes.Add("quiet"); no.Classes.Add("quiet");
        yes.Click += (_, _) => d.Close(true); no.Click += (_, _) => d.Close(false);
        d.Content = new StackPanel { Margin = new Thickness(20), Spacing = 14, Children = { new TextBlock { Text = Tr.T(text), TextWrapping = TextWrapping.Wrap },
            new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { no, yes } } } };
        return await d.ShowDialog<bool>(this);
    }

    static void Open(string target)
    {
        try
        {
            if (OperatingSystem.IsWindows()) Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
            else Process.Start(new ProcessStartInfo(OperatingSystem.IsMacOS() ? "open" : "xdg-open") { ArgumentList = { target }, UseShellExecute = false });
        }
        catch (Exception) { /* no handler (e.g. no xdg-open): nothing to show the player beyond the path in the About box */ }
    }

    void OpenFolder(string dir) { Directory.CreateDirectory(dir); Open(dir); }

    // ---- updates: the signed archive is downloaded, verified and swapped in by a helper (SelfUpdate.cs); no key/archive: the release page ----
    async Task InstallUpdate()
    {
        if (_newer?.Archive == null || _newer.Sig == null || SelfUpdate.IncompleteNotice(_appDir) != null || _updating || _running || _playing) return;
        _updating = true; _updateInstall.IsEnabled = false; _updateText.Text = Tr.F("Downloading Launcher %@…", _newer.Version); _launcherError = null; UpdateBanners();
        var tmp = Path.Combine(Path.GetTempPath(), "hpengine-download-" + Guid.NewGuid().ToString("N"));
        var stage = Path.Combine(_appDir, SelfUpdate.StageName);
        bool handedOver = false;
        try
        {
            Directory.CreateDirectory(tmp);
            var sig = await Http.GetByteArrayAsync(_newer.Sig);
            var file = Path.Combine(tmp, Path.GetFileName(new Uri(_newer.Archive).LocalPath));
            using (var rs = await Http.GetStreamAsync(_newer.Archive)) using (var fs = File.Create(file)) await rs.CopyToAsync(fs);
            var err = await Task.Run(() => SelfUpdate.Verify(file, sig, Program.UpdateKey, _newer.Version, SelfUpdate.LauncherName, stage));
            if (err != null) { _launcherError = err; return; }   // nothing of the install was touched
            SelfUpdate.StartHelper(_appDir, stage);
            handedOver = true;
            Close();
        }
        // Every failure (a bad URL, a helper that cannot start, …): this task is fire-and-forget, so it is shown here or never.
        catch (Exception e) { _launcherError = "Could not update: " + e.Message; }
        finally
        {
            try { Directory.Delete(tmp, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            if (!handedOver) try { if (Directory.Exists(stage)) Directory.Delete(stage, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            _updating = false; _updateInstall.IsEnabled = true; _updateText.Text = Tr.F("HPEngine %@ is available", _newer.Version); UpdateBanners();
        }
    }

    async Task CheckForUpdate(bool manual)
    {
        string text = null; Release found = null;
        try
        {
            using var rq = new HttpRequestMessage(HttpMethod.Get, Environment.GetEnvironmentVariable("HPENGINE_RELEASES_URL") ?? "https://api.github.com/repos/artemnikonov/hpengine/releases?per_page=30");
            rq.Headers.UserAgent.ParseAdd("HPEngine-Launcher");
            text = await (await Http.SendAsync(rq)).EnsureSuccessStatusCode().Content.ReadAsStringAsync();
            found = Updates.Pick(text, _version, SelfUpdate.ArchiveName);
        }
        catch (Exception) { text = null; }
        if (found != null) { OfferUpdate(found); return; }
        if (manual) await Confirm("Check for Updates", text == null ? "Could not check for updates." : Tr.F("HPEngine Launcher %@ is up to date.", _version), "OK", false);
    }

    // Public for the headless screenshots: the update banner for a newer release.
    public void OfferUpdate(Release found)
    {
        _newer = found; _updateText.Text = Tr.F("HPEngine %@ is available", found.Version); _updateBanner.IsVisible = true;
        _updateInstall.IsVisible = SelfUpdate.Offered(found, Program.UpdateKey, _appDir);   // else only the release page
    }
}
