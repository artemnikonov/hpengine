using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using HPEngine.Launcher;
using HPEngine.Packaging;
using System.Security.Cryptography;

static partial class T
{
    static void Languages()
    {
        string tmp = Path.Combine(Path.GetTempPath(), "hp1-language-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            string game = Path.Combine(tmp, "game");
            void Put(string rel, string text)
            { string p = Path.Combine(game, rel); Directory.CreateDirectory(Path.GetDirectoryName(p)); File.WriteAllText(p, text); }
            Put(".hp1-installed", "edition=European release: unverified\n");
            Put("Maps/Startup.unr", "map"); Put("Save/save0.hp1sav", "save");
            Put("System/0/Default.ini", "[Engine.Engine]\nLanguage=eng\n[Core.System]\nPaths=../System/*.u\n");
            // A different folder number and mixed-case filename prove that Finnish is discovered from the ini.
            Put("System/7/default.INI", "[Engine.Engine]\nLanguage=fin\n");
            Put("System/7/HPMenu.fin", "Finnish text"); Put("Sounds/7/AllDialog.fin_uax", "Finnish voices");
            Put("Sounds/0/AllDialog.eng_uax", "English voices"); Put("Sounds/AllDialog.uax", "original voices");
            Put("Textures/7/MenuArt.fin_utx", "Finnish art"); Put("Help/7/splashfin.bmp", "Finnish splash");
            Put("Textures/MenuArt.utx", "original art");
            string readOnly = Path.Combine(game, "Sounds", "7", "AllDialog.fin_uax");
            File.SetAttributes(readOnly, File.GetAttributes(readOnly) | FileAttributes.ReadOnly);
            Put("HPEngineData/Default.ini", "; settings\r\n[Engine.Engine]\r\nLanguage=eng\r\nLanguage=eng\r\n[Other]\r\nKeep=42\r\n");
            File.AppendAllText(Path.Combine(game, "HPEngineData", "Default.ini"), "Owner=H\u00e4\r\n", System.Text.Encoding.Latin1);
            Put("System/not-a-language/Default.ini", "[Engine.Engine]\nLanguage=../bad\n");
            string data = Path.Combine(game, "HPEngineData");
            var originals = Directory.GetFiles(game, "*", SearchOption.AllDirectories)
                .Where(p => !p.StartsWith(data)).ToDictionary(p => p, p => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(p))));
            Seq("language codes read from data", new[] { "eng", "fin" }, GameLanguage.Available(game).Select(l => l.Code));
            // The HP1 US discs: System/0 Language=int, System/1 spa; the Brazilian CD bra; the Polish CD pol; every code of the known HP1 editions shows a name.
            string disc = Path.Combine(tmp, "disc"); Directory.CreateDirectory(Path.Combine(disc, "System", "0")); Directory.CreateDirectory(Path.Combine(disc, "System", "1"));
            foreach (string n in new[] { "2", "3", "4", "5", "6" }) Directory.CreateDirectory(Path.Combine(disc, "System", n));
            File.WriteAllText(Path.Combine(disc, "System", "0", "Default.ini"), "[Engine.Engine]\nLanguage=int\n");
            File.WriteAllText(Path.Combine(disc, "System", "1", "Default.ini"), "[Engine.Engine]\nLanguage=spa\n");
            File.WriteAllText(Path.Combine(disc, "System", "2", "Default.ini"), "[Engine.Engine]\nLanguage=bra\n");
            File.WriteAllText(Path.Combine(disc, "System", "3", "Default.ini"), "[Engine.Engine]\nLanguage=pol\n");
            File.WriteAllText(Path.Combine(disc, "System", "4", "Default.ini"), "[Engine.Engine]\nLanguage=jap\n");
            File.WriteAllText(Path.Combine(disc, "System", "5", "Default.ini"), "[Engine.Engine]\nLanguage=kor\n");
            File.WriteAllText(Path.Combine(disc, "System", "6", "Default.ini"), "[Engine.Engine]\nLanguage=tha\n");
            Seq("HP1 US disc languages are named, not raw codes", new[] { "English", "Japanese", "Korean", "Polish", "Portuguese (Brazil)", "Spanish", "Thai" }, GameLanguage.Available(disc).Select(l => l.Label));
            Eq("no selection: unchanged game root", game, ModOverlay.Prepare(game, data).GameRoot);
            GameLanguage.Save(game, "fin");
            string saved = File.ReadAllText(Path.Combine(data, "Default.ini"));
            Check("language preserves comments, CRLF and other settings", saved.StartsWith("; settings\r\n") && saved.Contains("Keep=42\r\n"));
            Eq("one engine language key", 1, saved.Split('\n').Count(l => l.Trim() == "Language=fin"));
            Check("narrator selection saved", saved.Contains("CurLanguageName=FINNISH"));
            byte[] raw = File.ReadAllBytes(Path.Combine(data, "Default.ini"));
            Check("settings overlay kept as ISO-8859-1 (UEConfig.FileStore)", raw.Contains((byte)0xe4) && !raw.Contains((byte)0xc3));
            var prepared = ModOverlay.Prepare(game, data);
            Check("selected language creates a working root", prepared.GameRoot != game);
            Eq("Finnish engine configuration", "[Engine.Engine]\nLanguage=fin\n", File.ReadAllText(Path.Combine(prepared.GameRoot, "System", "Default.ini")));
            Eq("Finnish text", "Finnish text", File.ReadAllText(Path.Combine(prepared.GameRoot, "System", "HPMenu.fin")));
            // Core opens <Name>.fin_<ext> before <Name>.<ext> for Language=fin (UEInstallPath.Packages.cs): kept under its name.
            Eq("Finnish dialogue under its localized name", "Finnish voices", File.ReadAllText(Path.Combine(prepared.GameRoot, "Sounds", "AllDialog.fin_uax")));
            Eq("Finnish menu art under its localized name", "Finnish art", File.ReadAllText(Path.Combine(prepared.GameRoot, "Textures", "MenuArt.fin_utx")));
            Eq("plain package not renamed over", "original voices", File.ReadAllText(Path.Combine(prepared.GameRoot, "Sounds", "AllDialog.uax")));
            Check("Finnish splash present", File.Exists(Path.Combine(prepared.GameRoot, "Help", "splashfin.bmp")));
            Eq("language is not a script mod", 0, prepared.Active.Count);
            Eq("language files are not counted as mod replacements", 0, prepared.Replaced);
            fired.Add("language:overlay");
            Put("Mods/Translation/Sounds/AllDialog.fin_uax", "mod voices");
            Put("HPEngineData/Mods.ini", "[Mods]\nEnabled=Translation\n");
            prepared = ModOverlay.Prepare(game, data);
            Eq("community mod wins over language", "mod voices", File.ReadAllText(Path.Combine(prepared.GameRoot, "Sounds", "AllDialog.fin_uax")));
            Seq("mod identity unchanged by language", new[] { "Translation" }, prepared.Active);
            Eq("only the mod's own replacement is counted", 1, prepared.Replaced);
            Put("HPEngineData/Mods.ini", "[Mods]\n");
            GameLanguage.Save(game, "eng");
            prepared = ModOverlay.Prepare(game, data);
            Eq("switch back to English voices", "English voices", File.ReadAllText(Path.Combine(prepared.GameRoot, "Sounds", "AllDialog.eng_uax")));
            Check("old Finnish voices removed on switch", !File.Exists(Path.Combine(prepared.GameRoot, "Sounds", "AllDialog.fin_uax")));
            Check("old Finnish root text removed on switch", !File.Exists(Path.Combine(prepared.GameRoot, "System", "HPMenu.fin")));
            GameLanguage.Save(game, null);
            Eq("default returns original root", game, ModOverlay.Prepare(game, data).GameRoot);
            Check("default removes engine/narrator overrides", !File.ReadAllText(Path.Combine(data, "Default.ini")).Contains("Language="));
            Check("every source file and save unchanged", originals.All(kv => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(kv.Key))) == kv.Value));
            Check("read-only source attribute unchanged", (File.GetAttributes(readOnly) & FileAttributes.ReadOnly) != 0);
            fired.Add("language:default");
            // A read-only settings file: the write is refused as Core's UEConfig.FileStore does (no exception), the file and
            // its attribute stay, no temporary file is left.
            string settings = Path.Combine(data, "Default.ini");
            byte[] before = File.ReadAllBytes(settings);
            File.SetAttributes(settings, File.GetAttributes(settings) | FileAttributes.ReadOnly);
            bool savedReadOnly = true;
            try { savedReadOnly = GameLanguage.Save(game, "fin"); } catch (Exception e) { Check("read-only settings: no exception", false, e.GetType().Name); }
            Check("read-only settings: write refused", !savedReadOnly);
            Check("read-only settings: file unchanged", File.ReadAllBytes(settings).SequenceEqual(before));
            Check("read-only settings: attribute kept", (File.GetAttributes(settings) & FileAttributes.ReadOnly) != 0);
            Check("read-only settings: no temporary file", !File.Exists(settings + ".language-new"));
            File.SetAttributes(settings, File.GetAttributes(settings) & ~FileAttributes.ReadOnly);
            fired.Add("language:readonly");
            var window = new MainWindow(game, tmp, "0.3.0-beta", false); window.Show(); Dispatcher.UIThread.RunJobs();
            var box = Find<ComboBox>(window, "GameLanguage");
            Seq("chooser only installed languages", new[] { "Game default", "English", "Finnish" }, box.Items.Cast<string>());
            box.SelectedIndex = 2; Dispatcher.UIThread.RunJobs();
            Eq("chooser writes Finnish selection", "fin", GameLanguage.Selected(game));
            window.Close();
            window = new MainWindow(game, tmp, "0.3.0-beta", false); window.Show(); Dispatcher.UIThread.RunJobs();
            Eq("chooser restores selection after restart", 2, Find<ComboBox>(window, "GameLanguage").SelectedIndex);
            window.Close(); fired.Add("language:window");
            Directory.Move(Path.Combine(game, "System", "7"), Path.Combine(game, "System", "removed"));
            bool rejected = false;
            try { ModOverlay.Prepare(game, data); } catch (ModOverlayException e) { rejected = e.Message.Contains("no longer installed"); }
            Check("missing selected language fails visibly", rejected);
            rejected = false;
            try { GameLanguage.Save(game, "../bad"); } catch (InvalidDataException) { rejected = true; }
            Check("unknown language cannot be saved", rejected);
            window = new MainWindow(game, tmp, "0.3.0-beta", false); window.Show(); Dispatcher.UIThread.RunJobs();
            box = Find<ComboBox>(window, "GameLanguage");
            Eq("removed selection is not silently reset", "Unavailable (fin)", box.SelectedItem);
            box.SelectedIndex = 0; Dispatcher.UIThread.RunJobs();
            Eq("default recovers from removed language", null, GameLanguage.Selected(game));
            window.Close(); fired.Add("language:missing");
            // A chooser listed before the language folder went away: the pick is refused on screen, not a crash.
            Directory.Move(Path.Combine(game, "System", "removed"), Path.Combine(game, "System", "7"));
            window = new MainWindow(game, tmp, "0.3.0-beta", false); window.Show(); Dispatcher.UIThread.RunJobs();
            Directory.Move(Path.Combine(game, "System", "7"), Path.Combine(game, "System", "removed"));
            string stale = null;
            try { Find<ComboBox>(window, "GameLanguage").SelectedIndex = 2; Dispatcher.UIThread.RunJobs(); stale = Find<TextBlock>(window, "ErrorText").Text; }
            catch (Exception e) { stale = "escaped: " + e.GetType().Name; }
            Check("stale chooser pick of a removed language is shown, not thrown", stale?.StartsWith("Could not change game language") == true, stale);
            Eq("stale pick leaves the selection as it was", null, GameLanguage.Selected(game));
            window.Close(); fired.Add("language:stale");
            var nordic = new[] { "dan", "eng", "fin", "nor", "swe" }
                .Select(c => new LanguageChoice(c, c, "0")).ToList();
            var display = EditionLabel.Describe("UK 1.1: modified", nordic);
            Eq("Nordic label describes data rather than claiming a UK disc", "Nordic multilingual data", display.Name);
            Check("engine family retained as separate information", display.Detail.StartsWith("Engine family: UK 1.1."));
            Eq("other multilingual sets are not labelled Nordic", "Multilingual game data", EditionLabel.Describe("UK 1.1: modified", nordic.Take(2).ToList()).Name);
            Eq("single-language edition keeps original name", "US 1.53", EditionLabel.Describe("US 1.53: exact", nordic.Take(1).ToList()).Name);
            foreach (var (code, folder) in new[] { ("dan", "1"), ("fin", "2"), ("nor", "4"), ("swe", "3") })
                Put("System/" + folder + "/Default.ini", "[Engine.Engine]\nLanguage=" + code + "\n");
            Put(".hp1-installed", "edition=UK 1.1: modified\n");
            window = new MainWindow(game, tmp, "0.3.0-beta", false); window.Show(); Dispatcher.UIThread.RunJobs();
            Eq("window shows Nordic data label", "Nordic multilingual data", Find<TextBlock>(window, "EditionText").Text);
            Check("window shows no chip for the genuine disc's manifest difference", !Find<TextBlock>(window, "EditionText").IsEffectivelyVisible);
            Check("window exposes engine family separately", Find<TextBlock>(window, "EditionDetail").IsVisible && Find<TextBlock>(window, "EditionDetail").Text.Contains("UK 1.1"));
            window.Close();
            Put(".hp1-installed", "edition=Modded re-release: modified\n");
            window = new MainWindow(game, tmp, "0.3.0-beta", false); window.Show(); Dispatcher.UIThread.RunJobs();
            Check("a modified copy shows no chip and no warning (author 2026-11-20)", !Find<TextBlock>(window, "EditionText").IsEffectivelyVisible && !Find<TextBlock>(window, "WarningText").IsEffectivelyVisible);
            window.Close(); fired.Add("language:edition");
        }
        finally
        {
            foreach (string file in Directory.GetFiles(tmp, "*", SearchOption.AllDirectories))
                if ((File.GetAttributes(file) & FileAttributes.ReadOnly) != 0) File.SetAttributes(file, File.GetAttributes(file) & ~FileAttributes.ReadOnly);
            Directory.Delete(tmp, true);
        }
    }

    // HP2 / HP3 (DECISIONS 2026-12-17, option (a)): Languages/<code>/ from setup. The choice goes to the data overlay apart from the
    // install; the working copy is the install with EVERY file of the chosen folder over it at its relative path (any folder:
    // Movies too); the installed language's own files stay beside them; Languages/ itself is not game data.
    static void LanguagesFolder()
    {
        string tmp = Path.Combine(Path.GetTempPath(), "hp-languages-folder-" + Guid.NewGuid().ToString("N"));
        try
        {
            string game = Path.Combine(tmp, "game"), data = Path.Combine(tmp, "HP3Data", "HPEngineData");
            void Put(string rel, string text) { string p = Path.Combine(game, rel); Directory.CreateDirectory(Path.GetDirectoryName(p)); File.WriteAllText(p, text); }
            Put("System/Default.ini", "[Engine.Engine]\r\nLanguage=int\r\n"); Put("System/HpDialog.int", "english");
            Put("Sounds/alldialog.uax", "english voices"); Put("Movies/EAG_640.bik", "english logo"); Put("System/credits.txt", "english credits");
            Put("Languages/dan/System/Default.ini", "[Engine.Engine]\r\nLanguage=Dan\r\n"); Put("Languages/dan/System/HpDialog.Dan", "danish");
            Put("Languages/dan/Sounds/alldialog.dan_uax", "danish voices"); Put("Languages/dan/Movies/EAG_640.bik", "danish logo");
            Put("Languages/dan/System/credits.txt", "danish credits");
            Seq("Languages folder: installed + kept languages", new[] { "dan", "int" }, GameLanguage.Available(game).Select(l => l.Code));
            Eq("no choice: the install itself", game, ModOverlay.Prepare(game, data, withMods: false).GameRoot);
            Check("choice saved to the data overlay", GameLanguage.Save(game, "dan", data));
            string saved = File.ReadAllText(Path.Combine(data, "Default.ini"));
            Check("Language as the folder spells it, no HP1 narrator key", saved.Contains("Language=Dan") && !saved.Contains("CurLanguageName"));
            Check("install's HPEngineData untouched", !Directory.Exists(Path.Combine(game, "HPEngineData")));
            string root = ModOverlay.Prepare(game, data, withMods: false).GameRoot;
            Check("working copy built", root != game);
            Eq("its Default.ini", "[Engine.Engine]\r\nLanguage=Dan\r\n", File.ReadAllText(Path.Combine(root, "System", "Default.ini")));
            Eq("plain-named movie replaced", "danish logo", File.ReadAllText(Path.Combine(root, "Movies", "EAG_640.bik")));
            Eq("plain-named credits replaced", "danish credits", File.ReadAllText(Path.Combine(root, "System", "credits.txt")));
            Eq("language-named voices added", "danish voices", File.ReadAllText(Path.Combine(root, "Sounds", "alldialog.dan_uax")));
            Eq("installed language's files stay", "english voices", File.ReadAllText(Path.Combine(root, "Sounds", "alldialog.uax")));
            Check("Languages/ not linked into the working copy", !Directory.Exists(Path.Combine(root, "Languages")));
            Eq("install unchanged", "english logo", File.ReadAllText(Path.Combine(game, "Movies", "EAG_640.bik")));
            Check("back to the game default", GameLanguage.Save(game, null, data));
            Eq("default: the install itself", game, ModOverlay.Prepare(game, data, withMods: false).GameRoot);
        }
        finally { try { Directory.Delete(tmp, true); } catch (IOException) { } }
    }

    static void LanguageShot(string game, string path)
    {
        AppBuilder.Configure<App>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).SetupWithoutStarting();
        var window = new MainWindow(game, Path.GetDirectoryName(game), "0.2.0-beta (language preview)", false);
        window.Show(); Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Dispatcher.UIThread.RunJobs();
        window.CaptureRenderedFrame().Save(path); window.Close();
    }
}
