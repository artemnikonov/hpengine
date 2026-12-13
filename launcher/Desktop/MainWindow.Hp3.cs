// The HP3 tab of the launcher (author 2026-12-13), behind Logic.cs Hp3Release. Off (the release build): a teaser — the window in
// HP3's gold palette, its title and "Coming soon"; nothing to set up, play or remove, no Menu items of its own. The HP1 and HP2
// tabs are unchanged.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace HPEngine.Launcher;

public sealed partial class MainWindow
{
    bool _hp3Tab;
    readonly StackPanel _hp3Panel = new() { Name = "Hp3Panel", Spacing = 12, IsVisible = false, Margin = new Thickness(24, 20, 24, 0) };
    readonly Button _tabHp3 = new() { Name = "TabHp3" };

    Button BuildHp3Tab()
    {
        _tabHp3.Classes.Add("tab");
        _tabHp3.Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = {
            new Avalonia.Controls.Shapes.Ellipse { Width = 8, Height = 8, VerticalAlignment = VerticalAlignment.Center },
            new TextBlock { Text = "Harry Potter 3", VerticalAlignment = VerticalAlignment.Center },
            new TextBlock { FontSize = 12, FontWeight = FontWeight.Medium, Foreground = Th.Dim, VerticalAlignment = VerticalAlignment.Center } } };
        _tabHp3.Click += (_, _) => { if (_running) return; SwitchTo(false, true); _modsOpen = false; Refresh(); };
        return _tabHp3;
    }

    void RefreshHp3()
    {
        _setupPanel.IsVisible = _readyPanel.IsVisible = _modsPage.IsVisible = _actions.IsVisible = _resumeNote.IsVisible = _hp2Panel.IsVisible = _hp3Panel.IsVisible = false;
        _hero.IsVisible = true;
        _title.Text = Hp3Release.Title; _editionDetail.IsVisible = _chipBox.IsVisible = _metaExtra.IsVisible = false;
        Status(Hp3Release.Soon, Th.Dim, Ring);
        _heroSub.Text = Hp3Release.SoonText; _heroSub.IsVisible = true;
        _primary = null;
        UpdateBanners();
    }
}
