// The HP3 tab with Hp3Release off (the release build, author 2026-12-13): a teaser — HP3's gold palette, its title and "Coming
// soon", no setup / Play / Remove / Menu items of its own, the HP1 and HP2 tabs unchanged; the per-game palettes (HP1 purple,
// HP2 emerald, HP3 gold; the body text >= 4.5:1 on the lightest point) and the fixed 16:10 window; a Launcher unpacked into
// an HP3 folder is no tab's own game (issue #17: no tab takes another game's folder).
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using HPEngine.Launcher;

static partial class T
{
    static double Lum(Avalonia.Media.Color c)
    {
        static double f(byte v) { var x = v / 255.0; return x <= 0.03928 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4); }
        return 0.2126 * f(c.R) + 0.7152 * f(c.G) + 0.0722 * f(c.B);
    }
    static double Contrast(Avalonia.Media.Color a, Avalonia.Media.Color b) { double x = Lum(a), y = Lum(b); return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05); }

    static void Hp3Teaser()
    {
        var tmp = Path.Combine(Path.GetTempPath(), "hp3-teaser-test-" + Guid.NewGuid().ToString("N"));
        bool was = Hp3Release.Available; Hp3Release.Available = false;
        try
        {
            var g = Path.Combine(tmp, "game"); Directory.CreateDirectory(Path.Combine(g, "System")); File.WriteAllText(Path.Combine(g, ".hp1-installed"), "edition=US 1.53: exact\n");
            var w = new MainWindow(g, tmp, "1.2.2", false); w.Show(); Dispatcher.UIThread.RunJobs();
            void Click(string n) { Find<Button>(w, n)?.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs(); }
            var tab = Find<Button>(w, "TabHp3");
            Check("hp3 teaser: the third tab, its name alone (no promise under it)", tab is { IsEnabled: true } && ((Grid)tab.Content).Children.OfType<TextBlock>().Single().Text == "Harry Potter 3");
            Click("TabHp3");
            Check("hp3 teaser: its title and \"Not in this build\", nothing to set up or play", Find<TextBlock>(w, "Title")?.Text == Hp3Release.Title
                && Find<TextBlock>(w, "Status").Text == "Not in this build" && !Find<TextBlock>(w, "HeroSub").IsVisible
                && !Find<StackPanel>(w, "ReadyPanel").IsVisible && !Find<StackPanel>(w, "SetupPanel").IsVisible && !Find<StackPanel>(w, "Hp2Panel").IsVisible
                && !w.GetLogicalDescendants().OfType<Button>().Any(b => b.IsEffectivelyVisible && b.Classes.Contains("gold")));
            Find<Button>(w, "SettingsButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs();
            var items = Find<StackPanel>(w, "SettingsPage").GetLogicalDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible && b.Name != null && b.Name != "SettingsBack").Select(b => b.Name).ToList();
            Eq("hp3 teaser: Settings has only the Launcher's card", "DataFolder CheckUpdates" + (OperatingSystem.IsLinux() ? " AddToSteam" : "") + " About", string.Join(" ", items));
            Find<Button>(w, "SettingsBack").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs();
            w.Add(tmp); Dispatcher.UIThread.RunJobs();
            Check("hp3 teaser: a dropped folder is not taken", !Find<StackPanel>(w, "SetupPanel").IsVisible);
            w.Pad(PadMap.LB); Dispatcher.UIThread.RunJobs();
            Check("hp3 teaser: pad LB goes to HP2", Find<StackPanel>(w, "Hp2Panel").IsVisible || Find<StackPanel>(w, "SetupPanel").IsVisible);
            w.Pad(PadMap.RB); Dispatcher.UIThread.RunJobs();
            Check("hp3 teaser: pad RB on HP2 comes back", Find<TextBlock>(w, "Title")?.Text == Hp3Release.Title);
            Click("TabHp1");
            Check("hp3 teaser: HP1 unchanged", Find<StackPanel>(w, "ReadyPanel").IsVisible);
            fired.Add("hp3:teaser");

            // the palettes and the window
            var bg = w.GetVisualDescendants().OfType<Border>().Select(b => b.Background).OfType<Avalonia.Media.LinearGradientBrush>().First(b => b.GradientStops.Count == 3);
            var tops = new List<Avalonia.Media.Color>();
            foreach (var (t, hue) in new[] { ("TabHp1", "purple"), ("TabHp2", "emerald"), ("TabHp3", "steel blue") })
            {
                Click(t);
                var top = bg.GradientStops[0].Color; tops.Add(top);
                var h = top.ToHsv().H;
                bool hueOk = hue switch { "purple" => h is > 250 and < 300, "emerald" => h is > 140 and < 175, _ => h is > 200 and < 235 };   // palette 1 (DECISIONS 2026-12-17)
                var fg = ((Avalonia.Media.ISolidColorBrush)w.Foreground).Color;
                Check($"looks {t}: {hue} {top}, dark, text {Contrast(fg, top):0.00}:1 >= 4.5", hueOk && Lum(top) < 0.08 && Contrast(fg, top) >= 4.5);
            }
            Check("looks: three different backgrounds", tops.Distinct().Count() == 3);
            Check($"window: a fixed 16:10 ({w.Width}x{w.Height})", !w.CanResize && w.Width * 10 == w.Height * 16);
            fired.Add("looks:tabs");
            w.Close();

            // issue #17: a Launcher unpacked into an HP3 folder (system/ maps/, system/hppoa.exe) is neither HP1's nor HP2's own game
            var h3 = Path.Combine(tmp, "hp3");
            foreach (var d in new[] { "system", "maps" }) Directory.CreateDirectory(Path.Combine(h3, d));
            File.WriteAllText(Path.Combine(h3, "system", "hppoa.exe"), "x"); File.WriteAllText(Path.Combine(h3, "system", "Engine.u"), "x");
            Check("own: an HP3 folder is not HP1's or HP2's own game", !DataDir.OwnGame(h3, g) && !DataDir.OwnHp2(h3));
            fired.Add("hp3:not-own");
        }
        finally { Hp3Release.Available = was; Directory.Delete(tmp, true); }
    }
}
