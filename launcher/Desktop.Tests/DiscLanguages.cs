// A disc with the game in several languages (HP1Setup: LANGUAGE <code> <name> lines, then ERROR choose_language; DECISIONS
// "HP3 disc editions"): the protocol lines, the list's default (Logic.cs DiscLanguage.Default), and the window asking the
// player and running the setup again with --language, on every tab (the launcher is the same for every game; HP2's InstallShield
// discs, DECISIONS "HP2 disc editions", use the same protocol).
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using HPEngine.Launcher;

static partial class T
{
    static void DiscLanguages()
    {
        var l = SetupProtocol.Parse("LANGUAGE en-uk English UK");
        Eq("LANGUAGE <code> <name>", (SetupKind.Language, "en-uk", "English UK"), (l.Kind, l.Key, l.Text));
        Eq("LANGUAGE without a name: malformed", SetupKind.Malformed, SetupProtocol.Parse("LANGUAGE da").Kind);
        var dano = new List<(string, string)> { ("da", "Danish"), ("en-uk", "English UK"), ("no", "Norwegian") };
        var plcs = new List<(string, string)> { ("cs", "Czech"), ("en-uk", "English UK"), ("pl", "Polish") };
        var zh = new List<(string, string)> { ("zh-cn", "Chinese (Simplified)"), ("zh-tw", "Chinese (Traditional)") };
        var en2 = new List<(string, string)> { ("en-us", "English US"), ("en-uk", "English UK") };
        // the EN-NL-SV, FR-DE-IT and ES-PT discs (autorun.cfg order); the last two have no English: the first is the default
        var nlsv = new List<(string, string)> { ("sv", "Swedish"), ("nl", "Dutch"), ("en-uk", "English UK") };
        var frdeit = new List<(string, string)> { ("fr-fr", "French"), ("de", "German"), ("it", "Italian") };
        var espt = new List<(string, string)> { ("es", "Spanish"), ("pt-br", "Portuguese (Brazil)"), ("pt-pt", "Portuguese") };
        foreach (var (langs, sys, want) in new[] {
            (dano, "da_DK.UTF-8", "da"), (dano, "nb-NO", "no"), (dano, "nn_NO", "no"), (dano, "en-US", "en-uk"), (dano, "de-DE", "en-uk"),
            (dano, "", "en-uk"), (dano, "C", "en-uk"), (plcs, "pl-PL", "pl"), (plcs, "cs_CZ.UTF-8@euro", "cs"), (plcs, "ru", "en-uk"),
            (zh, "zh-Hant-TW", "zh-tw"), (zh, "zh_HK", "zh-tw"), (zh, "zh-Hans-CN", "zh-cn"), (zh, "zh_CN.UTF-8", "zh-cn"), (zh, "fr", "zh-cn"),
            (en2, "en-GB", "en-uk"), (en2, "en_US", "en-us"), (en2, "en", "en-us"),
            (nlsv, "nl_NL", "nl"), (nlsv, "sv-SE", "sv"), (nlsv, "de-DE", "en-uk"), (frdeit, "fr-CA", "fr-fr"), (frdeit, "it_IT", "it"),
            (frdeit, "en-US", "fr-fr"), (espt, "pt-BR", "pt-br"), (espt, "pt_PT", "pt-pt"), (espt, "pt", "pt-br"), (espt, "es-MX", "es"),
            (espt, "en-GB", "es") })
            Eq($"disc language default: {string.Join(",", langs.Select(x => x.Item1))} on '{sys}'", want, DiscLanguage.Default(langs, sys));
        fired.Add("disclang:default");

        if (OperatingSystem.IsWindows()) return;   // the stand-in HP1Setup is a shell script
        var tmp = Path.Combine(Path.GetTempPath(), "disc-language-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            Hp3Release.Available = true;
            var g = Path.Combine(tmp, "game"); Directory.CreateDirectory(g); File.WriteAllText(Path.Combine(g, ".hp1-installed"), "edition=US 1.53: exact\n");
            var setup = Path.Combine(tmp, "HPEngine", "HP1Setup"); Directory.CreateDirectory(Path.GetDirectoryName(setup));
            // without --language: the disc's languages and ERROR choose_language (exit 2, as HP1Setup); with it: installed
            File.WriteAllText(setup, "#!/bin/sh\nprintf '%s\\n' \"$@\" >> \"$0.args\"; echo -- >> \"$0.args\"\n"
                + "case \" $* \" in *' --language '*) ;; *) echo STEP find; echo STEP unpack; echo 'LANGUAGE da Danish'; echo 'LANGUAGE en-uk English UK'; "
                + "echo 'LANGUAGE no Norwegian'; echo 'ERROR choose_language This disc installs the game in one of 3 languages: Danish, English UK, Norwegian. Choose one.'; exit 2 ;; esac\n"
                + "while [ \"$1\" != --dest ]; do shift; done; d=$2\n"
                + "echo STEP find; echo STEP check; echo 'EDITION HP3_EN_DA_NO EN-DA-NO: supported'; echo STEP copy\n"
                + "mkdir -p \"$d/System\" \"$d/Maps\"; printf 'data=HP3_EN_DA_NO\\nedition=EN-DA-NO: supported\\n' > \"$d/.hp1-installed\"; echo \"DONE $d\"\n");
            File.SetUnixFileMode(setup, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            foreach (var (tab, sys, want, pick) in new[] { ("TabHp3", "nb_NO.UTF-8", "Norwegian", "Danish"), ("TabHp1", "fr_FR", "English UK", "English UK"),
                ("TabHp2", "da_DK.UTF-8", "Danish", "Norwegian") })
            {
                File.Delete(setup + ".args");
                var w = new MainWindow(g, tmp, "1.3.0", false) { SystemLanguage = sys }; w.Show(); Dispatcher.UIThread.RunJobs();
                void Click(string n) { Find<Button>(w, n)?.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs(); }
                Click(tab);
                w.Add(Path.Combine(tmp, "EN-DA-NO CD"));
                Click("InstallButton");
                Window dlg = null;
                for (int i = 0; i < 300 && (dlg = w.OwnedWindows.FirstOrDefault()) == null; i++) { Thread.Sleep(20); Dispatcher.UIThread.RunJobs(); }
                var list = dlg?.GetLogicalDescendants().OfType<ComboBox>().FirstOrDefault(c => c.Name == "DiscLanguage");
                var names = list?.ItemsSource?.Cast<string>().ToList() ?? new();
                Check($"disc language {tab}: the setup's languages asked for, the system's ({sys}) or English selected, no error shown",
                    list != null && string.Join("|", names) == "Danish|English UK|Norwegian" && names.ElementAtOrDefault(list.SelectedIndex) == want
                    && Find<TextBlock>(w, "ErrorText").Text == null, $"dlg={dlg != null} names={string.Join("|", names)} sel={list?.SelectedIndex} err={Find<TextBlock>(w, "ErrorText").Text}");
                if (list != null) list.SelectedIndex = names.IndexOf(pick);
                dlg?.GetLogicalDescendants().OfType<Button>().FirstOrDefault(b => b.Name == "DiscLanguageInstall")?.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                string dest = tab == "TabHp3" ? DataDir.Hp3(g) : tab == "TabHp2" ? DataDir.Hp2(g) : g;
                string marker = Path.Combine(dest, ".hp1-installed");
                for (int i = 0; i < 300 && !(File.Exists(marker) && File.ReadAllText(marker).Contains("EN-DA-NO")); i++) { Thread.Sleep(20); Dispatcher.UIThread.RunJobs(); }
                var runs = File.ReadAllText(setup + ".args").Split("--\n", StringSplitOptions.RemoveEmptyEntries).Select(r => string.Join("|", r.TrimEnd('\n').Split('\n'))).ToList();
                string code = pick == "Danish" ? "da" : pick == "Norwegian" ? "no" : "en-uk";
                string game = tab == "TabHp3" ? "--game|hp3|" : tab == "TabHp2" ? "--game|hp2|" : "";
                Eq($"disc language {tab}: run again with --language {code}", $"{game}--dest|{dest}|{Path.Combine(tmp, "EN-DA-NO CD")} || {game}--dest|{dest}|--language|{code}|{Path.Combine(tmp, "EN-DA-NO CD")}",
                    string.Join(" || ", runs));
                w.Close();
                fired.Add("disclang:" + tab);
            }
        }
        finally { try { Directory.Delete(tmp, true); } catch (IOException) { } }
    }
}
