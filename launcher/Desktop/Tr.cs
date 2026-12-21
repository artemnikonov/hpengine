// The launcher's UI language (DECISIONS 2026-12-17, the launcher redesign; 2026-12-18 "Launcher UI in six more languages"):
// English, Russian, French, German, Italian, Spanish, Portuguese, Polish; the system's language picks (its primary code when it
// is one of these, else English), a choice in Settings overrides it (launcher-language.txt in the launcher's data directory:
// the language code; none: the system's). One table per language, keyed by the English text, every language with the same
// keys; a text a table has not is shown in English. MIRROR: launcher/Launcher.swift Tr (the same tables; launcher/
// test_update.sh compares --ui-strings). The tables between the markers are copied from Launcher.swift's Tr, never edited
// by hand here.
using System.Runtime.InteropServices;

namespace HPEngine.Launcher;

public static class Tr
{
    public static string Lang = "en";
    // The UI languages in the Settings list's order (after "System", null), each named in its own language.
    public static readonly string[] Codes = { "en", "ru", "de", "es", "fr", "it", "pl", "pt" };
    static readonly Dictionary<string, string> Names = new()
    {
        ["en"] = "English", ["ru"] = "Русский", ["de"] = "Deutsch", ["es"] = "Español", ["fr"] = "Français", ["it"] = "Italiano", ["pl"] = "Polski", ["pt"] = "Português",
    };
    public static readonly string[] Choices = new string[] { null }.Concat(Codes).ToArray();
    public const string FileName = "launcher-language.txt";

    // The system's UI language among Codes, else English: Windows the user's UI language (its primary language id); elsewhere
    // the primary code of the first of LANGUAGE, LC_ALL, LC_MESSAGES, LANG that is set ("pt_BR.UTF-8" -> "pt"; LANGUAGE's
    // first entry; InvariantGlobalization: CultureInfo does not know it).
    static readonly Dictionary<int, string> WindowsPrimary = new()
    {
        [0x09] = "en", [0x19] = "ru", [0x07] = "de", [0x0A] = "es", [0x0C] = "fr", [0x10] = "it", [0x15] = "pl", [0x16] = "pt",
    };
    public static string SystemLanguage()
    {
        try { if (OperatingSystem.IsWindows()) return WindowsPrimary.GetValueOrDefault(GetUserDefaultUILanguage() & 0x3FF, "en"); }
        catch (Exception) { /* no kernel32 export: as elsewhere */ }
        foreach (var v in new[] { "LANGUAGE", "LC_ALL", "LC_MESSAGES", "LANG" })
            if (Environment.GetEnvironmentVariable(v) is { Length: > 0 } s) return Primary(s);
        return "en";
    }
    // "pt_BR.UTF-8", "pt-BR", "de:en" -> the code when supported, else English (Launcher.swift Tr.system).
    public static string Primary(string s)
    {
        int n = 0;
        while (n < s.Length && s[n] is not ('-' or '_' or '.' or '@' or ':')) n++;
        var p = s[..n].ToLowerInvariant();
        return Codes.Contains(p) ? p : "en";
    }
    [DllImport("kernel32.dll")] static extern ushort GetUserDefaultUILanguage();

    // Fixed: the checks' and the offscreen pictures' language, whatever the system or a saved choice says (null: none).
    public static string Fixed;
    public static void Apply(string choice) => Lang = Fixed ?? (choice != null && Codes.Contains(choice) ? choice : SystemLanguage());
    // The saved choice in the data directory (null: the system's).
    public static string Saved(string dataDir)
    {
        try { var s = File.ReadAllText(Path.Combine(dataDir, FileName)).Trim(); return Codes.Contains(s) ? s : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }
    public static void Save(string dataDir, string choice)
    {
        try
        {
            var f = Path.Combine(dataDir, FileName);
            if (choice != null) { Directory.CreateDirectory(dataDir); File.WriteAllText(f, choice); } else File.Delete(f);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* the choice holds for this run */ }
        Apply(choice);
    }
    // The Settings row's labels: each language in its own name, "System" in the UI's language.
    public static string ChoiceLabel(string c) => c != null && Names.TryGetValue(c, out var n) ? n : T("System");
    public static string T(string s) => Tables.TryGetValue(Lang, out var t) && t.TryGetValue(s, out var v) ? v : s;
    // The UI text of an English string with %@ arguments, in order (Launcher.swift tr).
    public static string F(string s, params string[] args)
    {
        var o = T(s);
        foreach (var a in args) { int i = o.IndexOf("%@", StringComparison.Ordinal); if (i >= 0) o = o[..i] + a + o[(i + 2)..]; }
        return o;
    }
    // The plural forms (CLDR): Russian and Polish one / few / many, French and Portuguese one for 0 and 1, the others one for 1.
    public static string SavedGames(int n)
    {
        int m10 = n % 10, m100 = n % 100;
        bool few = m10 is >= 2 and <= 4 && m100 is not (>= 12 and <= 14);
        return n + " " + Lang switch
        {
            "ru" => m10 == 1 && m100 != 11 ? "сохранённая игра" : few ? "сохранённые игры" : "сохранённых игр",
            "pl" => n == 1 ? "zapisana gra" : few ? "zapisane gry" : "zapisanych gier",
            "fr" => n <= 1 ? "partie sauvegardée" : "parties sauvegardées",
            "pt" => n <= 1 ? "jogo salvo" : "jogos salvos",
            "de" => n == 1 ? "gespeichertes Spiel" : "gespeicherte Spiele",
            "it" => n == 1 ? "partita salvata" : "partite salvate",
            "es" => n == 1 ? "partida guardada" : "partidas guardadas",
            _ => n == 1 ? "saved game" : "saved games",
        };
    }

    // The French, German, Italian, Spanish, Portuguese (Brazil) and Polish texts are machine-made (2026-12-18), not checked by
    // a native speaker. The games' titles are their official titles in each language (DECISIONS 2026-12-18).
    // TABLE BEGIN
    static readonly Dictionary<string, string> Ru = new(StringComparer.Ordinal)   // Russian
    {
        // tabs, footer, banners
        ["Harry Potter 1"] = "Гарри Поттер 1", ["Harry Potter 2"] = "Гарри Поттер 2", ["Harry Potter 3"] = "Гарри Поттер 3",
        ["Settings"] = "Настройки", ["Back"] = "Назад", ["Select"] = "Выбрать", ["Game"] = "Игра",
        ["HPEngine %@ is available"] = "Доступна HPEngine %@", ["Downloading Launcher %@…"] = "Загрузка лаунчера %@…", ["What's new"] = "Что нового",
        ["Update"] = "Обновить", ["Quit the game first"] = "Сначала закройте игру", ["Open log"] = "Открыть журнал", ["Dismiss"] = "Закрыть", ["Selected"] = "Выбрано",
        // game pages
        ["Harry Potter"] = "Гарри Поттер", ["Harry Potter and the Sorcerer's Stone"] = "Гарри Поттер и философский камень",
        ["Harry Potter and the Philosopher's Stone"] = "Гарри Поттер и философский камень",
        ["Harry Potter and the Chamber of Secrets"] = "Гарри Поттер и Тайная комната",
        ["Harry Potter and the Prisoner of Azkaban"] = "Гарри Поттер и узник Азкабана",
        ["Ready to play"] = "Готово к игре", ["Playing"] = "Идёт игра", ["Playing…"] = "Идёт игра…", ["Play"] = "Играть", ["New Game"] = "Новая игра", ["Load Game"] = "Загрузить игру",
        ["Loading Game"] = "Загрузить игру", ["Start a NEW game by clicking on the slot you wish to use."] = "Чтобы начать НОВУЮ игру, выберите ячейку для сохранения.", ["Load a game by clicking on a previously used slot."] = "Чтобы загрузить игру, выберите занятую ячейку.", ["Empty"] = "Пусто", ["Used"] = "Занято", ["Are you sure you want to replace this game?"] = "Заменить эту игру?", ["Replace Game"] = "Замена игры", ["Yes"] = "Да", ["No"] = "Нет", ["Not installed"] = "Не установлена",
        ["Not in this build"] = "Нет в этой сборке",
        ["Language"] = "Язык игры", ["Game default"] = "Как в игре", ["Mods"] = "Моды", ["None"] = "Нет", ["%@ of %@ on"] = "включено %@ из %@", ["Notes"] = "Замечания",
        ["Start map"] = "Стартовая карта", ["Game (normal start)"] = "Игра (обычный старт)", ["Unavailable (%@)"] = "Недоступен (%@)",
        // Windows/Linux-only buttons (one table for both launchers)
        ["Choose folder…"] = "Выбрать папку…", ["Add Folder…"] = "Добавить папку…", ["Add to Steam…"] = "Добавить в Steam…",
        // setup
        ["Set up once from your own copy of the game. Nothing of the game is included."] = "Один раз установите игру со своей копии. Файлов игры в HPEngine нет.",
        ["Installing…"] = "Установка…", ["Install Again"] = "Установить заново", ["Install"] = "Установить", ["Add more…"] = "Добавить ещё…", ["Clear"] = "Очистить",
        ["Choose…"] = "Выбрать…", ["You can close the window: the copy resumes next time."] = "Окно можно закрыть: копирование продолжится в следующий раз.",
        ["Install to"] = "Куда установить", ["Install location…"] = "Выбрать папку…", ["Drop your copy of the game here"] = "Перетащите сюда свою копию игры",
        ["Installed game folder, game CD, disc image (.iso, .bin/.cue, .mdf), installer (Setup.exe) or .zip"] = "Папка установленной игры, компакт-диск, образ диска (.iso, .bin/.cue, .mdf), установщик (Setup.exe) или .zip",
        ["Looking for the game"] = "Поиск игры", ["Unpacking"] = "Распаковка", ["Checking the game files"] = "Проверка файлов игры", ["Copying game data"] = "Копирование данных игры",
        ["Game language"] = "Язык игры", ["This disc has the game in several languages. Which one should be installed?"] = "На этом диске игра на нескольких языках. Какой установить?",
        ["Cancel"] = "Отмена", ["The setup stopped unexpectedly (code %@)."] = "Установка неожиданно прервалась (код %@).",
        ["The installed game folder, the game CD or its image (.iso, .bin/.cue, .mdf), its installer, or a .zip of the game"] = "Папка установленной игры, компакт-диск или его образ (.iso, .bin/.cue, .mdf), установщик или .zip с игрой",
        ["Where to install the game (an empty folder)"] = "Куда установить игру (пустая папка)",
        ["Could not save the install location: %@"] = "Не удалось сохранить папку установки: %@",
        ["Move HPEngine Launcher to the Applications folder, open it from there and try again."] = "Переместите HPEngine Launcher в папку «Программы», откройте его оттуда и попробуйте снова.",
        // mods
        ["Add Mod…"] = "Добавить мод…", ["Open Mods Folder"] = "Открыть папку модов", ["Refresh"] = "Обновить список", ["folder missing"] = "нет папки",
        ["Move %@ up"] = "Поднять %@", ["Move %@ down"] = "Опустить %@", ["Remove %@"] = "Удалить %@",
        ["Enabled mods apply in number order: a higher number wins"] = "Включённые моды применяются по номерам: побеждает больший номер",
        ["No mods yet. Drop a mod's folder or archive (.zip, .7z, .rar) here, or use Add Mod; it shows up here to switch on and off."] = "Модов пока нет. Перетащите сюда папку или архив мода (.zip, .7z, .rar) или нажмите «Добавить мод»: он появится здесь, его можно будет включать и выключать.",
        ["Remove mod?"] = "Удалить мод?", ["Remove the mod %@? Its folder is moved to the Trash."] = "Удалить мод %@? Его папка будет перемещена в Корзину.",
        ["Remove the mod %@? Its folder is moved to the Recycle Bin."] = "Удалить мод %@? Его папка будет перемещена в Корзину.", ["Remove the mod %@? Its folder is deleted permanently."] = "Удалить мод %@? Его папка будет удалена безвозвратно.",
        ["A mod's folder, or its archive (.zip, .7z, .rar)"] = "Папка мода или его архив (.zip, .7z, .rar)",
        ["Could not add the mod: %@"] = "Не удалось добавить мод: %@", ["Could not add the mod: the setup stopped unexpectedly."] = "Не удалось добавить мод: установка неожиданно прервалась.",
        ["Could not remove the mod: %@"] = "Не удалось удалить мод: %@", ["Could not save the mod list: %@"] = "Не удалось сохранить список модов: %@",
        // settings
        ["Files"] = "Файлы", ["Launcher"] = "Лаунчер", ["Reset and remove"] = "Сброс и удаление", ["Launcher language"] = "Язык лаунчера", ["System"] = "Как в системе",
        ["Open Saved Games Folder"] = "Открыть папку сохранений", ["Open Logs Folder"] = "Открыть папку журналов",
        ["Install Again from Other Files…"] = "Установить заново из других файлов…", ["Change Game Folder…"] = "Сменить папку игры…",
        ["Reset Settings…"] = "Сбросить настройки…", ["Reset Gamepad Bindings…"] = "Сбросить привязки геймпада…", ["Remove Game…"] = "Удалить игру…",
        ["Check for Updates"] = "Проверить обновления", ["About HPEngine Launcher"] = "О лаунчере HPEngine",
        ["Reset settings?"] = "Сбросить настройки?", ["Reset"] = "Сбросить", ["Remove"] = "Удалить",
        ["Video, sound and control settings go back to the game's defaults. Saved games are kept. The old files are moved to HPEngineData/settings-backup."] = "Настройки видео, звука и управления вернутся к стандартным. Сохранения останутся. Старые файлы будут перемещены в HPEngineData/settings-backup.",
        ["Reset gamepad bindings?"] = "Сбросить привязки геймпада?",
        ["The gamepad buttons and the left stick go back to their default actions. Keyboard and mouse bindings and all other settings are kept."] = "Кнопки геймпада и левый стик вернутся к стандартным действиям. Привязки клавиатуры и мыши и все остальные настройки останутся.",
        ["Remove game?"] = "Удалить игру?",
        ["HPEngine forgets the game folder %@. Its files are not touched; saved games and settings are kept."] = "HPEngine забудет папку игры %@. Её файлы не изменятся; сохранения и настройки останутся.",
        ["The installed game copy in %@ is moved to the Trash. Saved games, settings and mods are kept. Your own game files are not touched."] = "Установленная копия игры в %@ будет перемещена в Корзину. Сохранения, настройки и моды останутся. Ваши собственные файлы игры не изменятся.",
        ["Also delete saved games, settings and mods"] = "Также удалить сохранения, настройки и моды",
        ["Could not remove the game: %@"] = "Не удалось удалить игру: %@",
        ["Could not check for updates."] = "Не удалось проверить обновления.", ["HPEngine Launcher %@ is up to date."] = "HPEngine Launcher %@ — последняя версия.",
        ["HPEngine runs the Harry Potter PC games (2001-2004) from your own copies. No game files are included."] = "HPEngine запускает компьютерные игры о Гарри Поттере (2001–2004) с ваших собственных копий. Файлов игр в HPEngine нет.",
        ["Could not change game language: %@"] = "Не удалось сменить язык игры: %@", [" and "] = " и ",
        // the game languages' names (GameLanguage.cs Names) in the UI's language
        ["English"] = "Английский", ["Finnish"] = "Финский", ["Danish"] = "Датский", ["Swedish"] = "Шведский", ["Norwegian"] = "Норвежский", ["French"] = "Французский",
        ["German"] = "Немецкий", ["Italian"] = "Итальянский", ["Spanish"] = "Испанский", ["Russian"] = "Русский", ["Polish"] = "Польский", ["Hungarian"] = "Венгерский",
        ["Portuguese"] = "Португальский", ["Portuguese (Brazil)"] = "Португальский (Бразилия)", ["Dutch"] = "Нидерландский", ["Czech"] = "Чешский",
        ["Japanese"] = "Японский", ["Korean"] = "Корейский", ["Thai"] = "Тайский", ["Chinese (Simplified)"] = "Китайский (упрощённый)", ["Chinese (Traditional)"] = "Китайский (традиционный)",
        ["Installed Harry Potter and the Chamber of Secrets"] = "Установленная игра «Гарри Поттер и Тайная комната»",
        ["Installed Harry Potter and the Prisoner of Azkaban"] = "Установленная игра «Гарри Поттер и узник Азкабана»",
        ["Harry Potter 2 is not in this build."] = "Гарри Поттера 2 нет в этой сборке.",
        // errors the launcher itself writes
        ["The game stopped with an error (code %@)."] = "Игра остановилась с ошибкой (код %@).",
        ["The mod %@ is on, but its folder is gone. Turn off %@ or put its folder back into Mods."] = "Мод %@ включён, но его папки нет. Выключите %@ или верните его папку в Mods.",
        ["The mods %@ are on, but their folders are gone. Turn off %@ or put their folders back into Mods."] = "Моды %@ включены, но их папок нет. Выключите %@ или верните их папки в Mods.",
    };
    static readonly Dictionary<string, string> Fr = new(StringComparer.Ordinal)   // French
    {
        // tabs, footer, banners
        ["Harry Potter 1"] = "Harry Potter 1", ["Harry Potter 2"] = "Harry Potter 2", ["Harry Potter 3"] = "Harry Potter 3",
        ["Settings"] = "Paramètres", ["Back"] = "Retour", ["Select"] = "Sélectionner", ["Game"] = "Jeu",
        ["HPEngine %@ is available"] = "HPEngine %@ est disponible", ["Downloading Launcher %@…"] = "Téléchargement du lanceur %@…", ["What's new"] = "Nouveautés",
        ["Update"] = "Mettre à jour", ["Quit the game first"] = "Quittez d'abord le jeu", ["Open log"] = "Ouvrir le journal", ["Dismiss"] = "Fermer", ["Selected"] = "Sélectionné",
        // game pages
        ["Harry Potter"] = "Harry Potter", ["Harry Potter and the Sorcerer's Stone"] = "Harry Potter à l'école des sorciers",
        ["Harry Potter and the Philosopher's Stone"] = "Harry Potter à l'école des sorciers",
        ["Harry Potter and the Chamber of Secrets"] = "Harry Potter et la Chambre des Secrets",
        ["Harry Potter and the Prisoner of Azkaban"] = "Harry Potter et le Prisonnier d'Azkaban",
        ["Ready to play"] = "Prêt à jouer", ["Playing"] = "Partie en cours", ["Playing…"] = "Partie en cours…", ["Play"] = "Jouer", ["New Game"] = "Nouvelle partie", ["Load Game"] = "Charger une partie",
        ["Loading Game"] = "Charger une partie", ["Start a NEW game by clicking on the slot you wish to use."] = "Pour commencer une NOUVELLE partie, cliquez sur l'emplacement de votre choix.", ["Load a game by clicking on a previously used slot."] = "Pour charger une partie, cliquez sur un emplacement déjà utilisé.", ["Empty"] = "Vide", ["Used"] = "Utilisé", ["Are you sure you want to replace this game?"] = "Voulez-vous vraiment remplacer cette partie ?", ["Replace Game"] = "Remplacer la partie", ["Yes"] = "Oui", ["No"] = "Non", ["Not installed"] = "Non installé",
        ["Not in this build"] = "Absent de cette version",
        ["Language"] = "Langue du jeu", ["Game default"] = "Par défaut", ["Mods"] = "Mods", ["None"] = "Aucun", ["%@ of %@ on"] = "%@ sur %@ activés", ["Notes"] = "Remarques",
        ["Start map"] = "Carte de départ", ["Game (normal start)"] = "Jeu (démarrage normal)", ["Unavailable (%@)"] = "Indisponible (%@)",
        // Windows/Linux-only buttons (one table for both launchers)
        ["Choose folder…"] = "Choisir un dossier…", ["Add Folder…"] = "Ajouter un dossier…", ["Add to Steam…"] = "Ajouter à Steam…",
        // setup
        ["Set up once from your own copy of the game. Nothing of the game is included."] = "Installez le jeu une seule fois depuis votre propre copie. Aucun fichier du jeu n'est inclus.",
        ["Installing…"] = "Installation…", ["Install Again"] = "Réinstaller", ["Install"] = "Installer", ["Add more…"] = "Ajouter…", ["Clear"] = "Effacer",
        ["Choose…"] = "Choisir…", ["You can close the window: the copy resumes next time."] = "Vous pouvez fermer la fenêtre : la copie reprendra la prochaine fois.",
        ["Install to"] = "Installer dans", ["Install location…"] = "Choisir un dossier…", ["Drop your copy of the game here"] = "Déposez ici votre copie du jeu",
        ["Installed game folder, game CD, disc image (.iso, .bin/.cue, .mdf), installer (Setup.exe) or .zip"] = "Dossier du jeu installé, CD du jeu, image disque (.iso, .bin/.cue, .mdf), programme d'installation (Setup.exe) ou .zip",
        ["Looking for the game"] = "Recherche du jeu", ["Unpacking"] = "Décompression", ["Checking the game files"] = "Vérification des fichiers du jeu", ["Copying game data"] = "Copie des données du jeu",
        ["Game language"] = "Langue du jeu", ["This disc has the game in several languages. Which one should be installed?"] = "Ce disque contient le jeu en plusieurs langues. Laquelle installer ?",
        ["Cancel"] = "Annuler", ["The setup stopped unexpectedly (code %@)."] = "L'installation s'est arrêtée de façon inattendue (code %@).",
        ["The installed game folder, the game CD or its image (.iso, .bin/.cue, .mdf), its installer, or a .zip of the game"] = "Le dossier du jeu installé, le CD du jeu ou son image (.iso, .bin/.cue, .mdf), son programme d'installation, ou un .zip du jeu",
        ["Where to install the game (an empty folder)"] = "Où installer le jeu (un dossier vide)",
        ["Could not save the install location: %@"] = "Impossible d'enregistrer le dossier d'installation : %@",
        ["Move HPEngine Launcher to the Applications folder, open it from there and try again."] = "Déplacez HPEngine Launcher dans le dossier Applications, ouvrez-le depuis cet emplacement et réessayez.",
        // mods
        ["Add Mod…"] = "Ajouter un mod…", ["Open Mods Folder"] = "Ouvrir le dossier des mods", ["Refresh"] = "Actualiser", ["folder missing"] = "dossier absent",
        ["Move %@ up"] = "Monter %@", ["Move %@ down"] = "Descendre %@", ["Remove %@"] = "Supprimer %@",
        ["Enabled mods apply in number order: a higher number wins"] = "Les mods activés s'appliquent dans l'ordre des numéros : le plus grand l'emporte",
        ["No mods yet. Drop a mod's folder or archive (.zip, .7z, .rar) here, or use Add Mod; it shows up here to switch on and off."] = "Aucun mod pour l'instant. Déposez ici le dossier ou l'archive d'un mod (.zip, .7z, .rar), ou utilisez Ajouter un mod ; il apparaîtra ici pour être activé ou désactivé.",
        ["Remove mod?"] = "Supprimer le mod ?", ["Remove the mod %@? Its folder is moved to the Trash."] = "Supprimer le mod %@ ? Son dossier sera placé dans la Corbeille.",
        ["Remove the mod %@? Its folder is moved to the Recycle Bin."] = "Supprimer le mod %@ ? Son dossier sera placé dans la Corbeille.", ["Remove the mod %@? Its folder is deleted permanently."] = "Supprimer le mod %@ ? Son dossier sera supprimé définitivement.",
        ["A mod's folder, or its archive (.zip, .7z, .rar)"] = "Le dossier d'un mod, ou son archive (.zip, .7z, .rar)",
        ["Could not add the mod: %@"] = "Impossible d'ajouter le mod : %@", ["Could not add the mod: the setup stopped unexpectedly."] = "Impossible d'ajouter le mod : l'installation s'est arrêtée de façon inattendue.",
        ["Could not remove the mod: %@"] = "Impossible de supprimer le mod : %@", ["Could not save the mod list: %@"] = "Impossible d'enregistrer la liste des mods : %@",
        // settings
        ["Files"] = "Fichiers", ["Launcher"] = "Lanceur", ["Reset and remove"] = "Réinitialiser et supprimer", ["Launcher language"] = "Langue du lanceur", ["System"] = "Langue du système",
        ["Open Saved Games Folder"] = "Ouvrir le dossier des sauvegardes", ["Open Logs Folder"] = "Ouvrir le dossier des journaux",
        ["Install Again from Other Files…"] = "Réinstaller depuis d'autres fichiers…", ["Change Game Folder…"] = "Changer le dossier du jeu…",
        ["Reset Settings…"] = "Réinitialiser les paramètres…", ["Reset Gamepad Bindings…"] = "Réinitialiser les touches de la manette…", ["Remove Game…"] = "Supprimer le jeu…",
        ["Check for Updates"] = "Rechercher des mises à jour", ["About HPEngine Launcher"] = "À propos de HPEngine Launcher",
        ["Reset settings?"] = "Réinitialiser les paramètres ?", ["Reset"] = "Réinitialiser", ["Remove"] = "Supprimer",
        ["Video, sound and control settings go back to the game's defaults. Saved games are kept. The old files are moved to HPEngineData/settings-backup."] = "Les paramètres vidéo, son et commandes reviennent aux valeurs par défaut du jeu. Les sauvegardes sont conservées. Les anciens fichiers sont déplacés dans HPEngineData/settings-backup.",
        ["Reset gamepad bindings?"] = "Réinitialiser les touches de la manette ?",
        ["The gamepad buttons and the left stick go back to their default actions. Keyboard and mouse bindings and all other settings are kept."] = "Les boutons de la manette et le stick gauche reprennent leurs actions par défaut. Les touches du clavier et de la souris ainsi que tous les autres paramètres sont conservés.",
        ["Remove game?"] = "Supprimer le jeu ?",
        ["HPEngine forgets the game folder %@. Its files are not touched; saved games and settings are kept."] = "HPEngine oubliera le dossier du jeu %@. Ses fichiers ne sont pas modifiés ; les sauvegardes et les paramètres sont conservés.",
        ["The installed game copy in %@ is moved to the Trash. Saved games, settings and mods are kept. Your own game files are not touched."] = "La copie installée du jeu dans %@ sera placée dans la Corbeille. Les sauvegardes, les paramètres et les mods sont conservés. Vos propres fichiers du jeu ne sont pas modifiés.",
        ["Also delete saved games, settings and mods"] = "Supprimer aussi les sauvegardes, les paramètres et les mods",
        ["Could not remove the game: %@"] = "Impossible de supprimer le jeu : %@",
        ["Could not check for updates."] = "Impossible de rechercher des mises à jour.", ["HPEngine Launcher %@ is up to date."] = "HPEngine Launcher %@ est à jour.",
        ["HPEngine runs the Harry Potter PC games (2001-2004) from your own copies. No game files are included."] = "HPEngine fait tourner les jeux PC Harry Potter (2001–2004) à partir de vos propres copies. Aucun fichier de jeu n'est inclus.",
        ["Could not change game language: %@"] = "Impossible de changer la langue du jeu : %@", [" and "] = " et ",
        // the game languages' names (GameLanguage.cs Names) in the UI's language
        ["English"] = "Anglais", ["Finnish"] = "Finnois", ["Danish"] = "Danois", ["Swedish"] = "Suédois", ["Norwegian"] = "Norvégien", ["French"] = "Français",
        ["German"] = "Allemand", ["Italian"] = "Italien", ["Spanish"] = "Espagnol", ["Russian"] = "Russe", ["Polish"] = "Polonais", ["Hungarian"] = "Hongrois",
        ["Portuguese"] = "Portugais", ["Portuguese (Brazil)"] = "Portugais (Brésil)", ["Dutch"] = "Néerlandais", ["Czech"] = "Tchèque",
        ["Japanese"] = "Japonais", ["Korean"] = "Coréen", ["Thai"] = "Thaï", ["Chinese (Simplified)"] = "Chinois (simplifié)", ["Chinese (Traditional)"] = "Chinois (traditionnel)",
        ["Installed Harry Potter and the Chamber of Secrets"] = "Jeu installé « Harry Potter et la Chambre des Secrets »",
        ["Installed Harry Potter and the Prisoner of Azkaban"] = "Jeu installé « Harry Potter et le Prisonnier d'Azkaban »",
        ["Harry Potter 2 is not in this build."] = "Harry Potter 2 n'est pas inclus dans cette version.",
        // errors the launcher itself writes
        ["The game stopped with an error (code %@)."] = "Le jeu s'est arrêté sur une erreur (code %@).",
        ["The mod %@ is on, but its folder is gone. Turn off %@ or put its folder back into Mods."] = "Le mod %@ est activé, mais son dossier a disparu. Désactivez %@ ou remettez son dossier dans Mods.",
        ["The mods %@ are on, but their folders are gone. Turn off %@ or put their folders back into Mods."] = "Les mods %@ sont activés, mais leurs dossiers ont disparu. Désactivez %@ ou remettez leurs dossiers dans Mods.",
    };
    static readonly Dictionary<string, string> De = new(StringComparer.Ordinal)   // German
    {
        // tabs, footer, banners
        ["Harry Potter 1"] = "Harry Potter 1", ["Harry Potter 2"] = "Harry Potter 2", ["Harry Potter 3"] = "Harry Potter 3",
        ["Settings"] = "Einstellungen", ["Back"] = "Zurück", ["Select"] = "Auswählen", ["Game"] = "Spiel",
        ["HPEngine %@ is available"] = "HPEngine %@ ist verfügbar", ["Downloading Launcher %@…"] = "Launcher %@ wird heruntergeladen…", ["What's new"] = "Neuigkeiten",
        ["Update"] = "Aktualisieren", ["Quit the game first"] = "Beende zuerst das Spiel", ["Open log"] = "Protokoll öffnen", ["Dismiss"] = "Schließen", ["Selected"] = "Ausgewählt",
        // game pages
        ["Harry Potter"] = "Harry Potter", ["Harry Potter and the Sorcerer's Stone"] = "Harry Potter und der Stein der Weisen",
        ["Harry Potter and the Philosopher's Stone"] = "Harry Potter und der Stein der Weisen",
        ["Harry Potter and the Chamber of Secrets"] = "Harry Potter und die Kammer des Schreckens",
        ["Harry Potter and the Prisoner of Azkaban"] = "Harry Potter und der Gefangene von Askaban",
        ["Ready to play"] = "Spielbereit", ["Playing"] = "Spiel läuft", ["Playing…"] = "Spiel läuft…", ["Play"] = "Spielen", ["New Game"] = "Neues Spiel", ["Load Game"] = "Spiel laden",
        ["Loading Game"] = "Spiel laden", ["Start a NEW game by clicking on the slot you wish to use."] = "Klicke auf einen Speicherplatz, um ein NEUES Spiel zu beginnen.", ["Load a game by clicking on a previously used slot."] = "Klicke auf einen belegten Speicherplatz, um ein Spiel zu laden.", ["Empty"] = "Leer", ["Used"] = "Belegt", ["Are you sure you want to replace this game?"] = "Möchtest du dieses Spiel wirklich ersetzen?", ["Replace Game"] = "Spiel ersetzen", ["Yes"] = "Ja", ["No"] = "Nein", ["Not installed"] = "Nicht installiert",
        ["Not in this build"] = "Nicht in dieser Version",
        ["Language"] = "Spielsprache", ["Game default"] = "Standard des Spiels", ["Mods"] = "Mods", ["None"] = "Keine", ["%@ of %@ on"] = "%@ von %@ aktiv", ["Notes"] = "Hinweise",
        ["Start map"] = "Startkarte", ["Game (normal start)"] = "Spiel (normaler Start)", ["Unavailable (%@)"] = "Nicht verfügbar (%@)",
        // Windows/Linux-only buttons (one table for both launchers)
        ["Choose folder…"] = "Ordner wählen…", ["Add Folder…"] = "Ordner hinzufügen…", ["Add to Steam…"] = "Zu Steam hinzufügen…",
        // setup
        ["Set up once from your own copy of the game. Nothing of the game is included."] = "Einmalig von deiner eigenen Kopie des Spiels einrichten. Es sind keine Spieldateien enthalten.",
        ["Installing…"] = "Installation läuft…", ["Install Again"] = "Erneut installieren", ["Install"] = "Installieren", ["Add more…"] = "Weitere hinzufügen…", ["Clear"] = "Leeren",
        ["Choose…"] = "Wählen…", ["You can close the window: the copy resumes next time."] = "Du kannst das Fenster schließen: Das Kopieren wird beim nächsten Mal fortgesetzt.",
        ["Install to"] = "Installieren nach", ["Install location…"] = "Ordner wählen…", ["Drop your copy of the game here"] = "Ziehe deine Kopie des Spiels hierher",
        ["Installed game folder, game CD, disc image (.iso, .bin/.cue, .mdf), installer (Setup.exe) or .zip"] = "Ordner des installierten Spiels, Spiel-CD, Disk-Image (.iso, .bin/.cue, .mdf), Installationsprogramm (Setup.exe) oder .zip",
        ["Looking for the game"] = "Spiel wird gesucht", ["Unpacking"] = "Entpacken", ["Checking the game files"] = "Spieldateien werden geprüft", ["Copying game data"] = "Spieldaten werden kopiert",
        ["Game language"] = "Spielsprache", ["This disc has the game in several languages. Which one should be installed?"] = "Diese Disc enthält das Spiel in mehreren Sprachen. Welche soll installiert werden?",
        ["Cancel"] = "Abbrechen", ["The setup stopped unexpectedly (code %@)."] = "Die Installation wurde unerwartet beendet (Code %@).",
        ["The installed game folder, the game CD or its image (.iso, .bin/.cue, .mdf), its installer, or a .zip of the game"] = "Der Ordner des installierten Spiels, die Spiel-CD oder ihr Image (.iso, .bin/.cue, .mdf), ihr Installationsprogramm oder ein .zip des Spiels",
        ["Where to install the game (an empty folder)"] = "Wohin das Spiel installiert werden soll (ein leerer Ordner)",
        ["Could not save the install location: %@"] = "Der Installationsort konnte nicht gespeichert werden: %@",
        ["Move HPEngine Launcher to the Applications folder, open it from there and try again."] = "Bewege HPEngine Launcher in den Ordner „Programme“, öffne ihn von dort und versuche es erneut.",
        // mods
        ["Add Mod…"] = "Mod hinzufügen…", ["Open Mods Folder"] = "Mod-Ordner öffnen", ["Refresh"] = "Aktualisieren", ["folder missing"] = "Ordner fehlt",
        ["Move %@ up"] = "%@ nach oben", ["Move %@ down"] = "%@ nach unten", ["Remove %@"] = "%@ entfernen",
        ["Enabled mods apply in number order: a higher number wins"] = "Aktive Mods gelten in der Reihenfolge ihrer Nummern: Die höhere Nummer gewinnt",
        ["No mods yet. Drop a mod's folder or archive (.zip, .7z, .rar) here, or use Add Mod; it shows up here to switch on and off."] = "Noch keine Mods. Ziehe den Ordner oder das Archiv (.zip, .7z, .rar) eines Mods hierher oder nutze „Mod hinzufügen“; er erscheint dann hier zum Ein- und Ausschalten.",
        ["Remove mod?"] = "Mod entfernen?", ["Remove the mod %@? Its folder is moved to the Trash."] = "Den Mod %@ entfernen? Sein Ordner wird in den Papierkorb verschoben.",
        ["Remove the mod %@? Its folder is moved to the Recycle Bin."] = "Den Mod %@ entfernen? Sein Ordner wird in den Papierkorb verschoben.", ["Remove the mod %@? Its folder is deleted permanently."] = "Den Mod %@ entfernen? Sein Ordner wird endgültig gelöscht.",
        ["A mod's folder, or its archive (.zip, .7z, .rar)"] = "Der Ordner eines Mods oder sein Archiv (.zip, .7z, .rar)",
        ["Could not add the mod: %@"] = "Der Mod konnte nicht hinzugefügt werden: %@", ["Could not add the mod: the setup stopped unexpectedly."] = "Der Mod konnte nicht hinzugefügt werden: Die Installation wurde unerwartet beendet.",
        ["Could not remove the mod: %@"] = "Der Mod konnte nicht entfernt werden: %@", ["Could not save the mod list: %@"] = "Die Mod-Liste konnte nicht gespeichert werden: %@",
        // settings
        ["Files"] = "Dateien", ["Launcher"] = "Launcher", ["Reset and remove"] = "Zurücksetzen und entfernen", ["Launcher language"] = "Launcher-Sprache", ["System"] = "Systemsprache",
        ["Open Saved Games Folder"] = "Spielstand-Ordner öffnen", ["Open Logs Folder"] = "Protokollordner öffnen",
        ["Install Again from Other Files…"] = "Aus anderen Dateien neu installieren…", ["Change Game Folder…"] = "Spielordner ändern…",
        ["Reset Settings…"] = "Einstellungen zurücksetzen…", ["Reset Gamepad Bindings…"] = "Gamepad-Belegung zurücksetzen…", ["Remove Game…"] = "Spiel entfernen…",
        ["Check for Updates"] = "Nach Updates suchen", ["About HPEngine Launcher"] = "Über HPEngine Launcher",
        ["Reset settings?"] = "Einstellungen zurücksetzen?", ["Reset"] = "Zurücksetzen", ["Remove"] = "Entfernen",
        ["Video, sound and control settings go back to the game's defaults. Saved games are kept. The old files are moved to HPEngineData/settings-backup."] = "Video-, Ton- und Steuerungseinstellungen werden auf die Standardwerte des Spiels zurückgesetzt. Spielstände bleiben erhalten. Die alten Dateien werden nach HPEngineData/settings-backup verschoben.",
        ["Reset gamepad bindings?"] = "Gamepad-Belegung zurücksetzen?",
        ["The gamepad buttons and the left stick go back to their default actions. Keyboard and mouse bindings and all other settings are kept."] = "Die Gamepad-Tasten und der linke Stick erhalten wieder ihre Standardaktionen. Tastatur- und Mausbelegung und alle anderen Einstellungen bleiben erhalten.",
        ["Remove game?"] = "Spiel entfernen?",
        ["HPEngine forgets the game folder %@. Its files are not touched; saved games and settings are kept."] = "HPEngine vergisst den Spielordner %@. Seine Dateien bleiben unangetastet; Spielstände und Einstellungen bleiben erhalten.",
        ["The installed game copy in %@ is moved to the Trash. Saved games, settings and mods are kept. Your own game files are not touched."] = "Die installierte Kopie des Spiels in %@ wird in den Papierkorb verschoben. Spielstände, Einstellungen und Mods bleiben erhalten. Deine eigenen Spieldateien bleiben unangetastet.",
        ["Also delete saved games, settings and mods"] = "Auch Spielstände, Einstellungen und Mods löschen",
        ["Could not remove the game: %@"] = "Das Spiel konnte nicht entfernt werden: %@",
        ["Could not check for updates."] = "Es konnte nicht nach Updates gesucht werden.", ["HPEngine Launcher %@ is up to date."] = "HPEngine Launcher %@ ist aktuell.",
        ["HPEngine runs the Harry Potter PC games (2001-2004) from your own copies. No game files are included."] = "HPEngine startet die Harry-Potter-PC-Spiele (2001–2004) von deinen eigenen Kopien. Es sind keine Spieldateien enthalten.",
        ["Could not change game language: %@"] = "Die Spielsprache konnte nicht geändert werden: %@", [" and "] = " und ",
        // the game languages' names (GameLanguage.cs Names) in the UI's language
        ["English"] = "Englisch", ["Finnish"] = "Finnisch", ["Danish"] = "Dänisch", ["Swedish"] = "Schwedisch", ["Norwegian"] = "Norwegisch", ["French"] = "Französisch",
        ["German"] = "Deutsch", ["Italian"] = "Italienisch", ["Spanish"] = "Spanisch", ["Russian"] = "Russisch", ["Polish"] = "Polnisch", ["Hungarian"] = "Ungarisch",
        ["Portuguese"] = "Portugiesisch", ["Portuguese (Brazil)"] = "Portugiesisch (Brasilien)", ["Dutch"] = "Niederländisch", ["Czech"] = "Tschechisch",
        ["Japanese"] = "Japanisch", ["Korean"] = "Koreanisch", ["Thai"] = "Thailändisch", ["Chinese (Simplified)"] = "Chinesisch (vereinfacht)", ["Chinese (Traditional)"] = "Chinesisch (traditionell)",
        ["Installed Harry Potter and the Chamber of Secrets"] = "Installiertes Spiel „Harry Potter und die Kammer des Schreckens“",
        ["Installed Harry Potter and the Prisoner of Azkaban"] = "Installiertes Spiel „Harry Potter und der Gefangene von Askaban“",
        ["Harry Potter 2 is not in this build."] = "Harry Potter 2 ist in dieser Version nicht enthalten.",
        // errors the launcher itself writes
        ["The game stopped with an error (code %@)."] = "Das Spiel wurde mit einem Fehler beendet (Code %@).",
        ["The mod %@ is on, but its folder is gone. Turn off %@ or put its folder back into Mods."] = "Der Mod %@ ist aktiv, aber sein Ordner fehlt. Schalte %@ aus oder lege seinen Ordner wieder in Mods ab.",
        ["The mods %@ are on, but their folders are gone. Turn off %@ or put their folders back into Mods."] = "Die Mods %@ sind aktiv, aber ihre Ordner fehlen. Schalte %@ aus oder lege ihre Ordner wieder in Mods ab.",
    };
    static readonly Dictionary<string, string> It = new(StringComparer.Ordinal)   // Italian
    {
        // tabs, footer, banners
        ["Harry Potter 1"] = "Harry Potter 1", ["Harry Potter 2"] = "Harry Potter 2", ["Harry Potter 3"] = "Harry Potter 3",
        ["Settings"] = "Impostazioni", ["Back"] = "Indietro", ["Select"] = "Seleziona", ["Game"] = "Gioco",
        ["HPEngine %@ is available"] = "HPEngine %@ è disponibile", ["Downloading Launcher %@…"] = "Download del launcher %@…", ["What's new"] = "Novità",
        ["Update"] = "Aggiorna", ["Quit the game first"] = "Chiudi prima il gioco", ["Open log"] = "Apri registro", ["Dismiss"] = "Chiudi", ["Selected"] = "Selezionato",
        // game pages
        ["Harry Potter"] = "Harry Potter", ["Harry Potter and the Sorcerer's Stone"] = "Harry Potter e la Pietra Filosofale",
        ["Harry Potter and the Philosopher's Stone"] = "Harry Potter e la Pietra Filosofale",
        ["Harry Potter and the Chamber of Secrets"] = "Harry Potter e la Camera dei Segreti",
        ["Harry Potter and the Prisoner of Azkaban"] = "Harry Potter e il Prigioniero di Azkaban",
        ["Ready to play"] = "Pronto per giocare", ["Playing"] = "In gioco", ["Playing…"] = "In gioco…", ["Play"] = "Gioca", ["New Game"] = "Nuova partita", ["Load Game"] = "Carica partita",
        ["Loading Game"] = "Carica partita", ["Start a NEW game by clicking on the slot you wish to use."] = "Per iniziare una NUOVA partita, fai clic sullo slot che vuoi usare.", ["Load a game by clicking on a previously used slot."] = "Per caricare una partita, fai clic su uno slot già usato.", ["Empty"] = "Vuoto", ["Used"] = "Usato", ["Are you sure you want to replace this game?"] = "Vuoi davvero sostituire questa partita?", ["Replace Game"] = "Sostituisci partita", ["Yes"] = "Sì", ["No"] = "No", ["Not installed"] = "Non installato",
        ["Not in this build"] = "Non incluso in questa versione",
        ["Language"] = "Lingua del gioco", ["Game default"] = "Predefinita del gioco", ["Mods"] = "Mod", ["None"] = "Nessuna", ["%@ of %@ on"] = "%@ di %@ attive", ["Notes"] = "Note",
        ["Start map"] = "Mappa iniziale", ["Game (normal start)"] = "Gioco (avvio normale)", ["Unavailable (%@)"] = "Non disponibile (%@)",
        // Windows/Linux-only buttons (one table for both launchers)
        ["Choose folder…"] = "Scegli cartella…", ["Add Folder…"] = "Aggiungi cartella…", ["Add to Steam…"] = "Aggiungi a Steam…",
        // setup
        ["Set up once from your own copy of the game. Nothing of the game is included."] = "Installa il gioco una sola volta dalla tua copia. Nessun file del gioco è incluso.",
        ["Installing…"] = "Installazione…", ["Install Again"] = "Reinstalla", ["Install"] = "Installa", ["Add more…"] = "Aggiungi altro…", ["Clear"] = "Svuota",
        ["Choose…"] = "Scegli…", ["You can close the window: the copy resumes next time."] = "Puoi chiudere la finestra: la copia riprenderà la prossima volta.",
        ["Install to"] = "Installa in", ["Install location…"] = "Scegli cartella…", ["Drop your copy of the game here"] = "Trascina qui la tua copia del gioco",
        ["Installed game folder, game CD, disc image (.iso, .bin/.cue, .mdf), installer (Setup.exe) or .zip"] = "Cartella del gioco installato, CD del gioco, immagine disco (.iso, .bin/.cue, .mdf), programma di installazione (Setup.exe) o .zip",
        ["Looking for the game"] = "Ricerca del gioco", ["Unpacking"] = "Estrazione", ["Checking the game files"] = "Verifica dei file del gioco", ["Copying game data"] = "Copia dei dati del gioco",
        ["Game language"] = "Lingua del gioco", ["This disc has the game in several languages. Which one should be installed?"] = "Questo disco contiene il gioco in più lingue. Quale vuoi installare?",
        ["Cancel"] = "Annulla", ["The setup stopped unexpectedly (code %@)."] = "L'installazione si è interrotta in modo imprevisto (codice %@).",
        ["The installed game folder, the game CD or its image (.iso, .bin/.cue, .mdf), its installer, or a .zip of the game"] = "La cartella del gioco installato, il CD del gioco o la sua immagine (.iso, .bin/.cue, .mdf), il suo programma di installazione o un .zip del gioco",
        ["Where to install the game (an empty folder)"] = "Dove installare il gioco (una cartella vuota)",
        ["Could not save the install location: %@"] = "Impossibile salvare il percorso di installazione: %@",
        ["Move HPEngine Launcher to the Applications folder, open it from there and try again."] = "Sposta HPEngine Launcher nella cartella Applicazioni, aprilo da lì e riprova.",
        // mods
        ["Add Mod…"] = "Aggiungi mod…", ["Open Mods Folder"] = "Apri cartella delle mod", ["Refresh"] = "Aggiorna elenco", ["folder missing"] = "cartella mancante",
        ["Move %@ up"] = "Sposta su %@", ["Move %@ down"] = "Sposta giù %@", ["Remove %@"] = "Rimuovi %@",
        ["Enabled mods apply in number order: a higher number wins"] = "Le mod attive si applicano in ordine di numero: vince il numero più alto",
        ["No mods yet. Drop a mod's folder or archive (.zip, .7z, .rar) here, or use Add Mod; it shows up here to switch on and off."] = "Ancora nessuna mod. Trascina qui la cartella o l'archivio di una mod (.zip, .7z, .rar), oppure usa Aggiungi mod; comparirà qui per attivarla e disattivarla.",
        ["Remove mod?"] = "Rimuovere la mod?", ["Remove the mod %@? Its folder is moved to the Trash."] = "Rimuovere la mod %@? La sua cartella verrà spostata nel Cestino.",
        ["Remove the mod %@? Its folder is moved to the Recycle Bin."] = "Rimuovere la mod %@? La sua cartella verrà spostata nel Cestino.", ["Remove the mod %@? Its folder is deleted permanently."] = "Rimuovere la mod %@? La sua cartella verrà eliminata definitivamente.",
        ["A mod's folder, or its archive (.zip, .7z, .rar)"] = "La cartella di una mod o il suo archivio (.zip, .7z, .rar)",
        ["Could not add the mod: %@"] = "Impossibile aggiungere la mod: %@", ["Could not add the mod: the setup stopped unexpectedly."] = "Impossibile aggiungere la mod: l'installazione si è interrotta in modo imprevisto.",
        ["Could not remove the mod: %@"] = "Impossibile rimuovere la mod: %@", ["Could not save the mod list: %@"] = "Impossibile salvare l'elenco delle mod: %@",
        // settings
        ["Files"] = "File", ["Launcher"] = "Launcher", ["Reset and remove"] = "Ripristino e rimozione", ["Launcher language"] = "Lingua del launcher", ["System"] = "Lingua di sistema",
        ["Open Saved Games Folder"] = "Apri cartella dei salvataggi", ["Open Logs Folder"] = "Apri cartella dei registri",
        ["Install Again from Other Files…"] = "Reinstalla da altri file…", ["Change Game Folder…"] = "Cambia cartella del gioco…",
        ["Reset Settings…"] = "Ripristina impostazioni…", ["Reset Gamepad Bindings…"] = "Ripristina comandi del gamepad…", ["Remove Game…"] = "Rimuovi gioco…",
        ["Check for Updates"] = "Controlla aggiornamenti", ["About HPEngine Launcher"] = "Informazioni su HPEngine Launcher",
        ["Reset settings?"] = "Ripristinare le impostazioni?", ["Reset"] = "Ripristina", ["Remove"] = "Rimuovi",
        ["Video, sound and control settings go back to the game's defaults. Saved games are kept. The old files are moved to HPEngineData/settings-backup."] = "Le impostazioni di video, audio e comandi tornano ai valori predefiniti del gioco. I salvataggi vengono conservati. I vecchi file vengono spostati in HPEngineData/settings-backup.",
        ["Reset gamepad bindings?"] = "Ripristinare i comandi del gamepad?",
        ["The gamepad buttons and the left stick go back to their default actions. Keyboard and mouse bindings and all other settings are kept."] = "I pulsanti del gamepad e la levetta sinistra tornano alle azioni predefinite. I comandi di tastiera e mouse e tutte le altre impostazioni vengono conservati.",
        ["Remove game?"] = "Rimuovere il gioco?",
        ["HPEngine forgets the game folder %@. Its files are not touched; saved games and settings are kept."] = "HPEngine dimenticherà la cartella del gioco %@. I suoi file non vengono toccati; salvataggi e impostazioni vengono conservati.",
        ["The installed game copy in %@ is moved to the Trash. Saved games, settings and mods are kept. Your own game files are not touched."] = "La copia installata del gioco in %@ verrà spostata nel Cestino. Salvataggi, impostazioni e mod vengono conservati. I tuoi file del gioco non vengono toccati.",
        ["Also delete saved games, settings and mods"] = "Elimina anche salvataggi, impostazioni e mod",
        ["Could not remove the game: %@"] = "Impossibile rimuovere il gioco: %@",
        ["Could not check for updates."] = "Impossibile controllare gli aggiornamenti.", ["HPEngine Launcher %@ is up to date."] = "HPEngine Launcher %@ è aggiornato.",
        ["HPEngine runs the Harry Potter PC games (2001-2004) from your own copies. No game files are included."] = "HPEngine esegue i giochi per PC di Harry Potter (2001–2004) dalle tue copie. Nessun file dei giochi è incluso.",
        ["Could not change game language: %@"] = "Impossibile cambiare la lingua del gioco: %@", [" and "] = " e ",
        // the game languages' names (GameLanguage.cs Names) in the UI's language
        ["English"] = "Inglese", ["Finnish"] = "Finlandese", ["Danish"] = "Danese", ["Swedish"] = "Svedese", ["Norwegian"] = "Norvegese", ["French"] = "Francese",
        ["German"] = "Tedesco", ["Italian"] = "Italiano", ["Spanish"] = "Spagnolo", ["Russian"] = "Russo", ["Polish"] = "Polacco", ["Hungarian"] = "Ungherese",
        ["Portuguese"] = "Portoghese", ["Portuguese (Brazil)"] = "Portoghese (Brasile)", ["Dutch"] = "Olandese", ["Czech"] = "Ceco",
        ["Japanese"] = "Giapponese", ["Korean"] = "Coreano", ["Thai"] = "Thailandese", ["Chinese (Simplified)"] = "Cinese (semplificato)", ["Chinese (Traditional)"] = "Cinese (tradizionale)",
        ["Installed Harry Potter and the Chamber of Secrets"] = "Gioco installato «Harry Potter e la Camera dei Segreti»",
        ["Installed Harry Potter and the Prisoner of Azkaban"] = "Gioco installato «Harry Potter e il Prigioniero di Azkaban»",
        ["Harry Potter 2 is not in this build."] = "Harry Potter 2 non è incluso in questa versione.",
        // errors the launcher itself writes
        ["The game stopped with an error (code %@)."] = "Il gioco si è interrotto con un errore (codice %@).",
        ["The mod %@ is on, but its folder is gone. Turn off %@ or put its folder back into Mods."] = "La mod %@ è attiva, ma la sua cartella non c'è più. Disattiva %@ o rimetti la sua cartella in Mods.",
        ["The mods %@ are on, but their folders are gone. Turn off %@ or put their folders back into Mods."] = "Le mod %@ sono attive, ma le loro cartelle non ci sono più. Disattiva %@ o rimetti le loro cartelle in Mods.",
    };
    static readonly Dictionary<string, string> Es = new(StringComparer.Ordinal)   // Spanish
    {
        // tabs, footer, banners
        ["Harry Potter 1"] = "Harry Potter 1", ["Harry Potter 2"] = "Harry Potter 2", ["Harry Potter 3"] = "Harry Potter 3",
        ["Settings"] = "Ajustes", ["Back"] = "Atrás", ["Select"] = "Seleccionar", ["Game"] = "Juego",
        ["HPEngine %@ is available"] = "HPEngine %@ está disponible", ["Downloading Launcher %@…"] = "Descargando el launcher %@…", ["What's new"] = "Novedades",
        ["Update"] = "Actualizar", ["Quit the game first"] = "Cierra primero el juego", ["Open log"] = "Abrir registro", ["Dismiss"] = "Cerrar", ["Selected"] = "Seleccionado",
        // game pages
        ["Harry Potter"] = "Harry Potter", ["Harry Potter and the Sorcerer's Stone"] = "Harry Potter y la Piedra Filosofal",
        ["Harry Potter and the Philosopher's Stone"] = "Harry Potter y la Piedra Filosofal",
        ["Harry Potter and the Chamber of Secrets"] = "Harry Potter y la Cámara Secreta",
        ["Harry Potter and the Prisoner of Azkaban"] = "Harry Potter y el Prisionero de Azkaban",
        ["Ready to play"] = "Listo para jugar", ["Playing"] = "Jugando", ["Playing…"] = "Jugando…", ["Play"] = "Jugar", ["New Game"] = "Nueva partida", ["Load Game"] = "Cargar partida",
        ["Loading Game"] = "Cargar partida", ["Start a NEW game by clicking on the slot you wish to use."] = "Para empezar una NUEVA partida, haz clic en la ranura que quieras usar.", ["Load a game by clicking on a previously used slot."] = "Para cargar una partida, haz clic en una ranura ya usada.", ["Empty"] = "Vacía", ["Used"] = "Usada", ["Are you sure you want to replace this game?"] = "¿Seguro que quieres reemplazar esta partida?", ["Replace Game"] = "Reemplazar partida", ["Yes"] = "Sí", ["No"] = "No", ["Not installed"] = "No instalado",
        ["Not in this build"] = "No incluido en esta versión",
        ["Language"] = "Idioma del juego", ["Game default"] = "Predeterminado del juego", ["Mods"] = "Mods", ["None"] = "Ninguno", ["%@ of %@ on"] = "%@ de %@ activados", ["Notes"] = "Notas",
        ["Start map"] = "Mapa inicial", ["Game (normal start)"] = "Juego (inicio normal)", ["Unavailable (%@)"] = "No disponible (%@)",
        // Windows/Linux-only buttons (one table for both launchers)
        ["Choose folder…"] = "Elegir carpeta…", ["Add Folder…"] = "Añadir carpeta…", ["Add to Steam…"] = "Añadir a Steam…",
        // setup
        ["Set up once from your own copy of the game. Nothing of the game is included."] = "Instala el juego una sola vez desde tu propia copia. No se incluye ningún archivo del juego.",
        ["Installing…"] = "Instalando…", ["Install Again"] = "Reinstalar", ["Install"] = "Instalar", ["Add more…"] = "Añadir más…", ["Clear"] = "Borrar",
        ["Choose…"] = "Elegir…", ["You can close the window: the copy resumes next time."] = "Puedes cerrar la ventana: la copia continuará la próxima vez.",
        ["Install to"] = "Instalar en", ["Install location…"] = "Elegir carpeta…", ["Drop your copy of the game here"] = "Arrastra aquí tu copia del juego",
        ["Installed game folder, game CD, disc image (.iso, .bin/.cue, .mdf), installer (Setup.exe) or .zip"] = "Carpeta del juego instalado, CD del juego, imagen de disco (.iso, .bin/.cue, .mdf), instalador (Setup.exe) o .zip",
        ["Looking for the game"] = "Buscando el juego", ["Unpacking"] = "Descomprimiendo", ["Checking the game files"] = "Comprobando los archivos del juego", ["Copying game data"] = "Copiando los datos del juego",
        ["Game language"] = "Idioma del juego", ["This disc has the game in several languages. Which one should be installed?"] = "Este disco tiene el juego en varios idiomas. ¿Cuál quieres instalar?",
        ["Cancel"] = "Cancelar", ["The setup stopped unexpectedly (code %@)."] = "La instalación se detuvo inesperadamente (código %@).",
        ["The installed game folder, the game CD or its image (.iso, .bin/.cue, .mdf), its installer, or a .zip of the game"] = "La carpeta del juego instalado, el CD del juego o su imagen (.iso, .bin/.cue, .mdf), su instalador o un .zip del juego",
        ["Where to install the game (an empty folder)"] = "Dónde instalar el juego (una carpeta vacía)",
        ["Could not save the install location: %@"] = "No se pudo guardar la ubicación de instalación: %@",
        ["Move HPEngine Launcher to the Applications folder, open it from there and try again."] = "Mueve HPEngine Launcher a la carpeta Aplicaciones, ábrelo desde allí y vuelve a intentarlo.",
        // mods
        ["Add Mod…"] = "Añadir mod…", ["Open Mods Folder"] = "Abrir carpeta de mods", ["Refresh"] = "Actualizar", ["folder missing"] = "falta la carpeta",
        ["Move %@ up"] = "Subir %@", ["Move %@ down"] = "Bajar %@", ["Remove %@"] = "Quitar %@",
        ["Enabled mods apply in number order: a higher number wins"] = "Los mods activados se aplican por orden de número: gana el número más alto",
        ["No mods yet. Drop a mod's folder or archive (.zip, .7z, .rar) here, or use Add Mod; it shows up here to switch on and off."] = "Aún no hay mods. Arrastra aquí la carpeta o el archivo de un mod (.zip, .7z, .rar), o usa Añadir mod; aparecerá aquí para activarlo y desactivarlo.",
        ["Remove mod?"] = "¿Quitar el mod?", ["Remove the mod %@? Its folder is moved to the Trash."] = "¿Quitar el mod %@? Su carpeta se moverá a la Papelera.",
        ["Remove the mod %@? Its folder is moved to the Recycle Bin."] = "¿Quitar el mod %@? Su carpeta se moverá a la Papelera de reciclaje.", ["Remove the mod %@? Its folder is deleted permanently."] = "¿Quitar el mod %@? Su carpeta se eliminará definitivamente.",
        ["A mod's folder, or its archive (.zip, .7z, .rar)"] = "La carpeta de un mod o su archivo (.zip, .7z, .rar)",
        ["Could not add the mod: %@"] = "No se pudo añadir el mod: %@", ["Could not add the mod: the setup stopped unexpectedly."] = "No se pudo añadir el mod: la instalación se detuvo inesperadamente.",
        ["Could not remove the mod: %@"] = "No se pudo quitar el mod: %@", ["Could not save the mod list: %@"] = "No se pudo guardar la lista de mods: %@",
        // settings
        ["Files"] = "Archivos", ["Launcher"] = "Launcher", ["Reset and remove"] = "Restablecer y quitar", ["Launcher language"] = "Idioma del launcher", ["System"] = "Idioma del sistema",
        ["Open Saved Games Folder"] = "Abrir carpeta de partidas guardadas", ["Open Logs Folder"] = "Abrir carpeta de registros",
        ["Install Again from Other Files…"] = "Reinstalar desde otros archivos…", ["Change Game Folder…"] = "Cambiar carpeta del juego…",
        ["Reset Settings…"] = "Restablecer ajustes…", ["Reset Gamepad Bindings…"] = "Restablecer controles del mando…", ["Remove Game…"] = "Quitar juego…",
        ["Check for Updates"] = "Buscar actualizaciones", ["About HPEngine Launcher"] = "Acerca de HPEngine Launcher",
        ["Reset settings?"] = "¿Restablecer los ajustes?", ["Reset"] = "Restablecer", ["Remove"] = "Quitar",
        ["Video, sound and control settings go back to the game's defaults. Saved games are kept. The old files are moved to HPEngineData/settings-backup."] = "Los ajustes de vídeo, sonido y controles vuelven a los valores predeterminados del juego. Las partidas guardadas se conservan. Los archivos antiguos se mueven a HPEngineData/settings-backup.",
        ["Reset gamepad bindings?"] = "¿Restablecer los controles del mando?",
        ["The gamepad buttons and the left stick go back to their default actions. Keyboard and mouse bindings and all other settings are kept."] = "Los botones del mando y el stick izquierdo vuelven a sus acciones predeterminadas. Los controles de teclado y ratón y todos los demás ajustes se conservan.",
        ["Remove game?"] = "¿Quitar el juego?",
        ["HPEngine forgets the game folder %@. Its files are not touched; saved games and settings are kept."] = "HPEngine olvidará la carpeta del juego %@. Sus archivos no se modifican; las partidas guardadas y los ajustes se conservan.",
        ["The installed game copy in %@ is moved to the Trash. Saved games, settings and mods are kept. Your own game files are not touched."] = "La copia instalada del juego en %@ se moverá a la Papelera. Las partidas guardadas, los ajustes y los mods se conservan. Tus propios archivos del juego no se modifican.",
        ["Also delete saved games, settings and mods"] = "Eliminar también las partidas guardadas, los ajustes y los mods",
        ["Could not remove the game: %@"] = "No se pudo quitar el juego: %@",
        ["Could not check for updates."] = "No se pudieron buscar actualizaciones.", ["HPEngine Launcher %@ is up to date."] = "HPEngine Launcher %@ está actualizado.",
        ["HPEngine runs the Harry Potter PC games (2001-2004) from your own copies. No game files are included."] = "HPEngine ejecuta los juegos de PC de Harry Potter (2001–2004) desde tus propias copias. No se incluye ningún archivo de los juegos.",
        ["Could not change game language: %@"] = "No se pudo cambiar el idioma del juego: %@", [" and "] = " y ",
        // the game languages' names (GameLanguage.cs Names) in the UI's language
        ["English"] = "Inglés", ["Finnish"] = "Finés", ["Danish"] = "Danés", ["Swedish"] = "Sueco", ["Norwegian"] = "Noruego", ["French"] = "Francés",
        ["German"] = "Alemán", ["Italian"] = "Italiano", ["Spanish"] = "Español", ["Russian"] = "Ruso", ["Polish"] = "Polaco", ["Hungarian"] = "Húngaro",
        ["Portuguese"] = "Portugués", ["Portuguese (Brazil)"] = "Portugués (Brasil)", ["Dutch"] = "Neerlandés", ["Czech"] = "Checo",
        ["Japanese"] = "Japonés", ["Korean"] = "Coreano", ["Thai"] = "Tailandés", ["Chinese (Simplified)"] = "Chino (simplificado)", ["Chinese (Traditional)"] = "Chino (tradicional)",
        ["Installed Harry Potter and the Chamber of Secrets"] = "Juego instalado «Harry Potter y la Cámara Secreta»",
        ["Installed Harry Potter and the Prisoner of Azkaban"] = "Juego instalado «Harry Potter y el Prisionero de Azkaban»",
        ["Harry Potter 2 is not in this build."] = "Harry Potter 2 no está incluido en esta versión.",
        // errors the launcher itself writes
        ["The game stopped with an error (code %@)."] = "El juego se detuvo con un error (código %@).",
        ["The mod %@ is on, but its folder is gone. Turn off %@ or put its folder back into Mods."] = "El mod %@ está activado, pero su carpeta ya no está. Desactiva %@ o vuelve a poner su carpeta en Mods.",
        ["The mods %@ are on, but their folders are gone. Turn off %@ or put their folders back into Mods."] = "Los mods %@ están activados, pero sus carpetas ya no están. Desactiva %@ o vuelve a poner sus carpetas en Mods.",
    };
    static readonly Dictionary<string, string> Pt = new(StringComparer.Ordinal)   // Portuguese (Brazil)
    {
        // tabs, footer, banners
        ["Harry Potter 1"] = "Harry Potter 1", ["Harry Potter 2"] = "Harry Potter 2", ["Harry Potter 3"] = "Harry Potter 3",
        ["Settings"] = "Configurações", ["Back"] = "Voltar", ["Select"] = "Selecionar", ["Game"] = "Jogo",
        ["HPEngine %@ is available"] = "HPEngine %@ está disponível", ["Downloading Launcher %@…"] = "Baixando o inicializador %@…", ["What's new"] = "Novidades",
        ["Update"] = "Atualizar", ["Quit the game first"] = "Feche o jogo primeiro", ["Open log"] = "Abrir registro", ["Dismiss"] = "Fechar", ["Selected"] = "Selecionado",
        // game pages
        ["Harry Potter"] = "Harry Potter", ["Harry Potter and the Sorcerer's Stone"] = "Harry Potter e a Pedra Filosofal",
        ["Harry Potter and the Philosopher's Stone"] = "Harry Potter e a Pedra Filosofal",
        ["Harry Potter and the Chamber of Secrets"] = "Harry Potter e a Câmara Secreta",
        ["Harry Potter and the Prisoner of Azkaban"] = "Harry Potter e o Prisioneiro de Azkaban",
        ["Ready to play"] = "Pronto para jogar", ["Playing"] = "Jogando", ["Playing…"] = "Jogando…", ["Play"] = "Jogar", ["New Game"] = "Novo jogo", ["Load Game"] = "Carregar jogo",
        ["Loading Game"] = "Carregar jogo", ["Start a NEW game by clicking on the slot you wish to use."] = "Para começar um NOVO jogo, clique no espaço que deseja usar.", ["Load a game by clicking on a previously used slot."] = "Para carregar um jogo, clique em um espaço já usado.", ["Empty"] = "Vazio", ["Used"] = "Usado", ["Are you sure you want to replace this game?"] = "Tem certeza de que deseja substituir este jogo?", ["Replace Game"] = "Substituir jogo", ["Yes"] = "Sim", ["No"] = "Não", ["Not installed"] = "Não instalado",
        ["Not in this build"] = "Não incluído nesta versão",
        ["Language"] = "Idioma do jogo", ["Game default"] = "Padrão do jogo", ["Mods"] = "Mods", ["None"] = "Nenhum", ["%@ of %@ on"] = "%@ de %@ ativados", ["Notes"] = "Observações",
        ["Start map"] = "Mapa inicial", ["Game (normal start)"] = "Jogo (início normal)", ["Unavailable (%@)"] = "Indisponível (%@)",
        // Windows/Linux-only buttons (one table for both launchers)
        ["Choose folder…"] = "Escolher pasta…", ["Add Folder…"] = "Adicionar pasta…", ["Add to Steam…"] = "Adicionar à Steam…",
        // setup
        ["Set up once from your own copy of the game. Nothing of the game is included."] = "Instale o jogo uma vez a partir da sua própria cópia. Nenhum arquivo do jogo está incluído.",
        ["Installing…"] = "Instalando…", ["Install Again"] = "Reinstalar", ["Install"] = "Instalar", ["Add more…"] = "Adicionar mais…", ["Clear"] = "Limpar",
        ["Choose…"] = "Escolher…", ["You can close the window: the copy resumes next time."] = "Você pode fechar a janela: a cópia continua na próxima vez.",
        ["Install to"] = "Instalar em", ["Install location…"] = "Escolher pasta…", ["Drop your copy of the game here"] = "Arraste sua cópia do jogo para cá",
        ["Installed game folder, game CD, disc image (.iso, .bin/.cue, .mdf), installer (Setup.exe) or .zip"] = "Pasta do jogo instalado, CD do jogo, imagem de disco (.iso, .bin/.cue, .mdf), instalador (Setup.exe) ou .zip",
        ["Looking for the game"] = "Procurando o jogo", ["Unpacking"] = "Descompactando", ["Checking the game files"] = "Verificando os arquivos do jogo", ["Copying game data"] = "Copiando os dados do jogo",
        ["Game language"] = "Idioma do jogo", ["This disc has the game in several languages. Which one should be installed?"] = "Este disco tem o jogo em vários idiomas. Qual deve ser instalado?",
        ["Cancel"] = "Cancelar", ["The setup stopped unexpectedly (code %@)."] = "A instalação parou inesperadamente (código %@).",
        ["The installed game folder, the game CD or its image (.iso, .bin/.cue, .mdf), its installer, or a .zip of the game"] = "A pasta do jogo instalado, o CD do jogo ou sua imagem (.iso, .bin/.cue, .mdf), seu instalador ou um .zip do jogo",
        ["Where to install the game (an empty folder)"] = "Onde instalar o jogo (uma pasta vazia)",
        ["Could not save the install location: %@"] = "Não foi possível salvar o local de instalação: %@",
        ["Move HPEngine Launcher to the Applications folder, open it from there and try again."] = "Mova o HPEngine Launcher para a pasta Aplicativos, abra-o de lá e tente novamente.",
        // mods
        ["Add Mod…"] = "Adicionar mod…", ["Open Mods Folder"] = "Abrir pasta de mods", ["Refresh"] = "Atualizar", ["folder missing"] = "pasta ausente",
        ["Move %@ up"] = "Mover %@ para cima", ["Move %@ down"] = "Mover %@ para baixo", ["Remove %@"] = "Remover %@",
        ["Enabled mods apply in number order: a higher number wins"] = "Os mods ativados são aplicados em ordem numérica: o número maior prevalece",
        ["No mods yet. Drop a mod's folder or archive (.zip, .7z, .rar) here, or use Add Mod; it shows up here to switch on and off."] = "Ainda não há mods. Arraste para cá a pasta ou o arquivo compactado de um mod (.zip, .7z, .rar) ou use Adicionar mod; ele aparece aqui para ser ativado e desativado.",
        ["Remove mod?"] = "Remover o mod?", ["Remove the mod %@? Its folder is moved to the Trash."] = "Remover o mod %@? A pasta dele será movida para a Lixeira.",
        ["Remove the mod %@? Its folder is moved to the Recycle Bin."] = "Remover o mod %@? A pasta dele será movida para a Lixeira.", ["Remove the mod %@? Its folder is deleted permanently."] = "Remover o mod %@? A pasta dele será excluída permanentemente.",
        ["A mod's folder, or its archive (.zip, .7z, .rar)"] = "A pasta de um mod ou o arquivo compactado dele (.zip, .7z, .rar)",
        ["Could not add the mod: %@"] = "Não foi possível adicionar o mod: %@", ["Could not add the mod: the setup stopped unexpectedly."] = "Não foi possível adicionar o mod: a instalação parou inesperadamente.",
        ["Could not remove the mod: %@"] = "Não foi possível remover o mod: %@", ["Could not save the mod list: %@"] = "Não foi possível salvar a lista de mods: %@",
        // settings
        ["Files"] = "Arquivos", ["Launcher"] = "Inicializador", ["Reset and remove"] = "Redefinir e remover", ["Launcher language"] = "Idioma do inicializador", ["System"] = "Idioma do sistema",
        ["Open Saved Games Folder"] = "Abrir pasta de jogos salvos", ["Open Logs Folder"] = "Abrir pasta de registros",
        ["Install Again from Other Files…"] = "Reinstalar a partir de outros arquivos…", ["Change Game Folder…"] = "Alterar pasta do jogo…",
        ["Reset Settings…"] = "Redefinir configurações…", ["Reset Gamepad Bindings…"] = "Redefinir botões do controle…", ["Remove Game…"] = "Remover jogo…",
        ["Check for Updates"] = "Verificar atualizações", ["About HPEngine Launcher"] = "Sobre o HPEngine Launcher",
        ["Reset settings?"] = "Redefinir as configurações?", ["Reset"] = "Redefinir", ["Remove"] = "Remover",
        ["Video, sound and control settings go back to the game's defaults. Saved games are kept. The old files are moved to HPEngineData/settings-backup."] = "As configurações de vídeo, som e controles voltam ao padrão do jogo. Os jogos salvos são mantidos. Os arquivos antigos são movidos para HPEngineData/settings-backup.",
        ["Reset gamepad bindings?"] = "Redefinir os botões do controle?",
        ["The gamepad buttons and the left stick go back to their default actions. Keyboard and mouse bindings and all other settings are kept."] = "Os botões do controle e o analógico esquerdo voltam às ações padrão. Os comandos de teclado e mouse e todas as outras configurações são mantidos.",
        ["Remove game?"] = "Remover o jogo?",
        ["HPEngine forgets the game folder %@. Its files are not touched; saved games and settings are kept."] = "O HPEngine esquecerá a pasta do jogo %@. Os arquivos dela não são alterados; jogos salvos e configurações são mantidos.",
        ["The installed game copy in %@ is moved to the Trash. Saved games, settings and mods are kept. Your own game files are not touched."] = "A cópia instalada do jogo em %@ será movida para a Lixeira. Jogos salvos, configurações e mods são mantidos. Seus próprios arquivos do jogo não são alterados.",
        ["Also delete saved games, settings and mods"] = "Excluir também jogos salvos, configurações e mods",
        ["Could not remove the game: %@"] = "Não foi possível remover o jogo: %@",
        ["Could not check for updates."] = "Não foi possível verificar atualizações.", ["HPEngine Launcher %@ is up to date."] = "O HPEngine Launcher %@ está atualizado.",
        ["HPEngine runs the Harry Potter PC games (2001-2004) from your own copies. No game files are included."] = "O HPEngine roda os jogos de PC de Harry Potter (2001–2004) a partir das suas próprias cópias. Nenhum arquivo dos jogos está incluído.",
        ["Could not change game language: %@"] = "Não foi possível alterar o idioma do jogo: %@", [" and "] = " e ",
        // the game languages' names (GameLanguage.cs Names) in the UI's language
        ["English"] = "Inglês", ["Finnish"] = "Finlandês", ["Danish"] = "Dinamarquês", ["Swedish"] = "Sueco", ["Norwegian"] = "Norueguês", ["French"] = "Francês",
        ["German"] = "Alemão", ["Italian"] = "Italiano", ["Spanish"] = "Espanhol", ["Russian"] = "Russo", ["Polish"] = "Polonês", ["Hungarian"] = "Húngaro",
        ["Portuguese"] = "Português", ["Portuguese (Brazil)"] = "Português (Brasil)", ["Dutch"] = "Holandês", ["Czech"] = "Tcheco",
        ["Japanese"] = "Japonês", ["Korean"] = "Coreano", ["Thai"] = "Tailandês", ["Chinese (Simplified)"] = "Chinês (simplificado)", ["Chinese (Traditional)"] = "Chinês (tradicional)",
        ["Installed Harry Potter and the Chamber of Secrets"] = "Jogo instalado “Harry Potter e a Câmara Secreta”",
        ["Installed Harry Potter and the Prisoner of Azkaban"] = "Jogo instalado “Harry Potter e o Prisioneiro de Azkaban”",
        ["Harry Potter 2 is not in this build."] = "Harry Potter 2 não está incluído nesta versão.",
        // errors the launcher itself writes
        ["The game stopped with an error (code %@)."] = "O jogo parou com um erro (código %@).",
        ["The mod %@ is on, but its folder is gone. Turn off %@ or put its folder back into Mods."] = "O mod %@ está ativado, mas a pasta dele sumiu. Desative %@ ou coloque a pasta de volta em Mods.",
        ["The mods %@ are on, but their folders are gone. Turn off %@ or put their folders back into Mods."] = "Os mods %@ estão ativados, mas as pastas deles sumiram. Desative %@ ou coloque as pastas de volta em Mods.",
    };
    static readonly Dictionary<string, string> Pl = new(StringComparer.Ordinal)   // Polish
    {
        // tabs, footer, banners
        ["Harry Potter 1"] = "Harry Potter 1", ["Harry Potter 2"] = "Harry Potter 2", ["Harry Potter 3"] = "Harry Potter 3",
        ["Settings"] = "Ustawienia", ["Back"] = "Wstecz", ["Select"] = "Wybierz", ["Game"] = "Gra",
        ["HPEngine %@ is available"] = "Dostępna jest wersja HPEngine %@", ["Downloading Launcher %@…"] = "Pobieranie launchera %@…", ["What's new"] = "Co nowego",
        ["Update"] = "Aktualizuj", ["Quit the game first"] = "Najpierw zamknij grę", ["Open log"] = "Otwórz dziennik", ["Dismiss"] = "Zamknij", ["Selected"] = "Wybrano",
        // game pages
        ["Harry Potter"] = "Harry Potter", ["Harry Potter and the Sorcerer's Stone"] = "Harry Potter i Kamień Filozoficzny",
        ["Harry Potter and the Philosopher's Stone"] = "Harry Potter i Kamień Filozoficzny",
        ["Harry Potter and the Chamber of Secrets"] = "Harry Potter i Komnata Tajemnic",
        ["Harry Potter and the Prisoner of Azkaban"] = "Harry Potter i więzień Azkabanu",
        ["Ready to play"] = "Gotowe do gry", ["Playing"] = "Trwa gra", ["Playing…"] = "Trwa gra…", ["Play"] = "Graj", ["New Game"] = "Nowa gra", ["Load Game"] = "Wczytaj grę",
        ["Loading Game"] = "Wczytaj grę", ["Start a NEW game by clicking on the slot you wish to use."] = "Aby rozpocząć NOWĄ grę, kliknij miejsce zapisu, którego chcesz użyć.", ["Load a game by clicking on a previously used slot."] = "Aby wczytać grę, kliknij zajęte miejsce zapisu.", ["Empty"] = "Puste", ["Used"] = "Zajęte", ["Are you sure you want to replace this game?"] = "Czy na pewno chcesz zastąpić tę grę?", ["Replace Game"] = "Zastąp grę", ["Yes"] = "Tak", ["No"] = "Nie", ["Not installed"] = "Nie zainstalowano",
        ["Not in this build"] = "Brak w tej wersji",
        ["Language"] = "Język gry", ["Game default"] = "Domyślny w grze", ["Mods"] = "Mody", ["None"] = "Brak", ["%@ of %@ on"] = "włączono %@ z %@", ["Notes"] = "Uwagi",
        ["Start map"] = "Mapa startowa", ["Game (normal start)"] = "Gra (zwykły start)", ["Unavailable (%@)"] = "Niedostępne (%@)",
        // Windows/Linux-only buttons (one table for both launchers)
        ["Choose folder…"] = "Wybierz folder…", ["Add Folder…"] = "Dodaj folder…", ["Add to Steam…"] = "Dodaj do Steam…",
        // setup
        ["Set up once from your own copy of the game. Nothing of the game is included."] = "Zainstaluj grę raz z własnej kopii. Żadne pliki gry nie są dołączone.",
        ["Installing…"] = "Instalowanie…", ["Install Again"] = "Zainstaluj ponownie", ["Install"] = "Zainstaluj", ["Add more…"] = "Dodaj więcej…", ["Clear"] = "Wyczyść",
        ["Choose…"] = "Wybierz…", ["You can close the window: the copy resumes next time."] = "Możesz zamknąć okno: kopiowanie zostanie wznowione następnym razem.",
        ["Install to"] = "Zainstaluj w", ["Install location…"] = "Wybierz folder…", ["Drop your copy of the game here"] = "Upuść tutaj swoją kopię gry",
        ["Installed game folder, game CD, disc image (.iso, .bin/.cue, .mdf), installer (Setup.exe) or .zip"] = "Folder zainstalowanej gry, płyta CD z grą, obraz płyty (.iso, .bin/.cue, .mdf), instalator (Setup.exe) lub .zip",
        ["Looking for the game"] = "Szukanie gry", ["Unpacking"] = "Rozpakowywanie", ["Checking the game files"] = "Sprawdzanie plików gry", ["Copying game data"] = "Kopiowanie danych gry",
        ["Game language"] = "Język gry", ["This disc has the game in several languages. Which one should be installed?"] = "Ta płyta zawiera grę w kilku językach. Który zainstalować?",
        ["Cancel"] = "Anuluj", ["The setup stopped unexpectedly (code %@)."] = "Instalacja nieoczekiwanie się przerwała (kod %@).",
        ["The installed game folder, the game CD or its image (.iso, .bin/.cue, .mdf), its installer, or a .zip of the game"] = "Folder zainstalowanej gry, płyta CD z grą lub jej obraz (.iso, .bin/.cue, .mdf), jej instalator albo archiwum .zip z grą",
        ["Where to install the game (an empty folder)"] = "Gdzie zainstalować grę (pusty folder)",
        ["Could not save the install location: %@"] = "Nie udało się zapisać miejsca instalacji: %@",
        ["Move HPEngine Launcher to the Applications folder, open it from there and try again."] = "Przenieś HPEngine Launcher do folderu Programy, otwórz go stamtąd i spróbuj ponownie.",
        // mods
        ["Add Mod…"] = "Dodaj mod…", ["Open Mods Folder"] = "Otwórz folder modów", ["Refresh"] = "Odśwież", ["folder missing"] = "brak folderu",
        ["Move %@ up"] = "Przesuń %@ w górę", ["Move %@ down"] = "Przesuń %@ w dół", ["Remove %@"] = "Usuń %@",
        ["Enabled mods apply in number order: a higher number wins"] = "Włączone mody działają w kolejności numerów: wygrywa wyższy numer",
        ["No mods yet. Drop a mod's folder or archive (.zip, .7z, .rar) here, or use Add Mod; it shows up here to switch on and off."] = "Nie ma jeszcze modów. Upuść tutaj folder lub archiwum moda (.zip, .7z, .rar) albo użyj przycisku Dodaj mod; pojawi się tutaj do włączania i wyłączania.",
        ["Remove mod?"] = "Usunąć mod?", ["Remove the mod %@? Its folder is moved to the Trash."] = "Usunąć mod %@? Jego folder zostanie przeniesiony do Kosza.",
        ["Remove the mod %@? Its folder is moved to the Recycle Bin."] = "Usunąć mod %@? Jego folder zostanie przeniesiony do Kosza.", ["Remove the mod %@? Its folder is deleted permanently."] = "Usunąć mod %@? Jego folder zostanie trwale usunięty.",
        ["A mod's folder, or its archive (.zip, .7z, .rar)"] = "Folder moda lub jego archiwum (.zip, .7z, .rar)",
        ["Could not add the mod: %@"] = "Nie udało się dodać moda: %@", ["Could not add the mod: the setup stopped unexpectedly."] = "Nie udało się dodać moda: instalacja nieoczekiwanie się przerwała.",
        ["Could not remove the mod: %@"] = "Nie udało się usunąć moda: %@", ["Could not save the mod list: %@"] = "Nie udało się zapisać listy modów: %@",
        // settings
        ["Files"] = "Pliki", ["Launcher"] = "Launcher", ["Reset and remove"] = "Resetowanie i usuwanie", ["Launcher language"] = "Język launchera", ["System"] = "Język systemu",
        ["Open Saved Games Folder"] = "Otwórz folder zapisów", ["Open Logs Folder"] = "Otwórz folder dzienników",
        ["Install Again from Other Files…"] = "Zainstaluj ponownie z innych plików…", ["Change Game Folder…"] = "Zmień folder gry…",
        ["Reset Settings…"] = "Resetuj ustawienia…", ["Reset Gamepad Bindings…"] = "Resetuj przypisania pada…", ["Remove Game…"] = "Usuń grę…",
        ["Check for Updates"] = "Sprawdź aktualizacje", ["About HPEngine Launcher"] = "O programie HPEngine Launcher",
        ["Reset settings?"] = "Zresetować ustawienia?", ["Reset"] = "Resetuj", ["Remove"] = "Usuń",
        ["Video, sound and control settings go back to the game's defaults. Saved games are kept. The old files are moved to HPEngineData/settings-backup."] = "Ustawienia obrazu, dźwięku i sterowania wrócą do domyślnych ustawień gry. Zapisy gry zostaną zachowane. Stare pliki zostaną przeniesione do HPEngineData/settings-backup.",
        ["Reset gamepad bindings?"] = "Zresetować przypisania pada?",
        ["The gamepad buttons and the left stick go back to their default actions. Keyboard and mouse bindings and all other settings are kept."] = "Przyciski pada i lewa gałka wrócą do domyślnych akcji. Przypisania klawiatury i myszy oraz wszystkie pozostałe ustawienia zostaną zachowane.",
        ["Remove game?"] = "Usunąć grę?",
        ["HPEngine forgets the game folder %@. Its files are not touched; saved games and settings are kept."] = "HPEngine zapomni folder gry %@. Jego pliki pozostaną nietknięte; zapisy gry i ustawienia zostaną zachowane.",
        ["The installed game copy in %@ is moved to the Trash. Saved games, settings and mods are kept. Your own game files are not touched."] = "Zainstalowana kopia gry w %@ zostanie przeniesiona do Kosza. Zapisy gry, ustawienia i mody zostaną zachowane. Twoje własne pliki gry pozostaną nietknięte.",
        ["Also delete saved games, settings and mods"] = "Usuń też zapisy gry, ustawienia i mody",
        ["Could not remove the game: %@"] = "Nie udało się usunąć gry: %@",
        ["Could not check for updates."] = "Nie udało się sprawdzić aktualizacji.", ["HPEngine Launcher %@ is up to date."] = "HPEngine Launcher %@ jest aktualny.",
        ["HPEngine runs the Harry Potter PC games (2001-2004) from your own copies. No game files are included."] = "HPEngine uruchamia gry komputerowe o Harrym Potterze (2001–2004) z Twoich własnych kopii. Żadne pliki gier nie są dołączone.",
        ["Could not change game language: %@"] = "Nie udało się zmienić języka gry: %@", [" and "] = " i ",
        // the game languages' names (GameLanguage.cs Names) in the UI's language
        ["English"] = "Angielski", ["Finnish"] = "Fiński", ["Danish"] = "Duński", ["Swedish"] = "Szwedzki", ["Norwegian"] = "Norweski", ["French"] = "Francuski",
        ["German"] = "Niemiecki", ["Italian"] = "Włoski", ["Spanish"] = "Hiszpański", ["Russian"] = "Rosyjski", ["Polish"] = "Polski", ["Hungarian"] = "Węgierski",
        ["Portuguese"] = "Portugalski", ["Portuguese (Brazil)"] = "Portugalski (Brazylia)", ["Dutch"] = "Niderlandzki", ["Czech"] = "Czeski",
        ["Japanese"] = "Japoński", ["Korean"] = "Koreański", ["Thai"] = "Tajski", ["Chinese (Simplified)"] = "Chiński (uproszczony)", ["Chinese (Traditional)"] = "Chiński (tradycyjny)",
        ["Installed Harry Potter and the Chamber of Secrets"] = "Zainstalowana gra „Harry Potter i Komnata Tajemnic”",
        ["Installed Harry Potter and the Prisoner of Azkaban"] = "Zainstalowana gra „Harry Potter i więzień Azkabanu”",
        ["Harry Potter 2 is not in this build."] = "Gry Harry Potter 2 nie ma w tej wersji.",
        // errors the launcher itself writes
        ["The game stopped with an error (code %@)."] = "Gra zatrzymała się z błędem (kod %@).",
        ["The mod %@ is on, but its folder is gone. Turn off %@ or put its folder back into Mods."] = "Mod %@ jest włączony, ale jego folderu nie ma. Wyłącz %@ albo przywróć jego folder do Mods.",
        ["The mods %@ are on, but their folders are gone. Turn off %@ or put their folders back into Mods."] = "Mody %@ są włączone, ale ich folderów nie ma. Wyłącz %@ albo przywróć ich foldery do Mods.",
    };
    // TABLE END
    public static readonly Dictionary<string, Dictionary<string, string>> Tables = new()
    {
        ["ru"] = Ru, ["de"] = De, ["es"] = Es, ["fr"] = Fr, ["it"] = It, ["pl"] = Pl, ["pt"] = Pt,
    };

    // launcher/Desktop.Tests --ui-strings (Launcher.swift Tr.dump, the same lines): each language's table sorted by key
    // (UTF-16 code units), the plurals of every language, then the gaps: a key one language has and another not ("missing"),
    // a text whose %@ count differs from its key's ("args").
    public static List<string> Dump()
    {
        var langs = Codes.Where(l => l != "en").ToArray();
        var o = new List<string>();
        foreach (var l in langs) o.AddRange(Tables[l].Keys.OrderBy(k => k, StringComparer.Ordinal).Select(k => l + "\t" + k + "\t" + Tables[l][k]));
        var keep = Lang;
        foreach (var l in Codes) { Lang = l; foreach (var n in new[] { 0, 1, 2, 5, 11, 21, 22, 25, 111 }) o.Add("saved " + l + " " + n + "\t" + SavedGames(n)); }
        Lang = keep;
        var all = langs.SelectMany(l => Tables[l].Keys).ToHashSet();
        foreach (var l in langs) o.AddRange(all.Except(Tables[l].Keys).OrderBy(k => k, StringComparer.Ordinal).Select(k => "missing " + l + "\t" + k));
        static int Args(string s) => (s.Length - s.Replace("%@", "").Length) / 2;
        foreach (var l in langs) o.AddRange(Tables[l].Keys.Where(k => Args(k) != Args(Tables[l][k])).OrderBy(k => k, StringComparer.Ordinal).Select(k => "args " + l + "\t" + k));
        return o;
    }
}

// The framed game shot (DECISIONS 2026-12-17 "Launcher redesign: direction A, a random game shot per tab"): each tab's set
// (launcher/shots), one picked at random when the launcher opens and on every switch to the tab, never the one it showed last
// when the set has another; then the slideshow (Next, Advances). MIRROR: launcher/Launcher.swift Shots (launcher/test_update.sh
// compares --shots).
public static class Shots
{
    public static readonly string[][] Sets =
    {
        new[] { "hp1-mirror-of-erised", "hp1-library", "hp1-great-staircase-hall", "hp1-norbert-charlie-moon" },
        new[] { "hp2-dueling-club", "hp2-tom-riddle", "hp2-lockhart-corridor", "hp2-great-hall-students" },
        new[] { "hp3-hagrid-buckbeak", "hp3-express-viaduct", "hp3-boggart-dementor", "hp3-castle-facade" },
    };
    // r: a random number >= 0; the pick is the r-th (mod) of the set without the last shown.
    public static string Pick(int tab, string last, int r)
    {
        var c = Sets[tab].Where(s => s != last).ToArray();
        return c[r % c.Length];
    }
    public static string Random(int tab, string last = null) => Pick(tab, last, System.Random.Shared.Next(0, 1000));
    // The slideshow (author 2026-12-18): every Interval the shown tab's shot advances to the next of its set, in order, cycling
    // (from the random pick), with a Fade crossfade (none with reduce motion); only while the window is seen, no game runs and
    // the game page (not Settings, Mods or HP2's New / Load Game) shows it. A pause restarts the interval.
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(3.5), Fade = TimeSpan.FromSeconds(0.6);
    public static string Next(int tab, string current) { var s = Sets[tab]; return s[(Array.IndexOf(s, current) + 1) % s.Length]; }
    public static bool Advances(bool visible, bool playing, bool subPage) => visible && !playing && !subPage;
    public static List<string> Table()
    {
        var t = new List<string>();
        for (int i = 0; i < Sets.Length; i++)
        {
            t.Add("set " + (i + 1) + " " + string.Join(",", Sets[i]));
            foreach (var last in new string[] { null }.Concat(Sets[i]))
                t.Add("pick " + (i + 1) + " last=" + (last ?? "-") + " " + string.Join(",", Enumerable.Range(0, 5).Select(r => Pick(i, last, r))));
            foreach (var c in Sets[i]) t.Add("next " + (i + 1) + " " + c + " -> " + Next(i, c));
        }
        foreach (var v in new[] { false, true }) foreach (var p in new[] { false, true }) foreach (var sp in new[] { false, true })
            t.Add("advance visible=" + (v ? 1 : 0) + " playing=" + (p ? 1 : 0) + " subpage=" + (sp ? 1 : 0) + " -> " + (Advances(v, p, sp) ? 1 : 0));
        t.Add("interval " + Interval.TotalSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture) + " fade " + Fade.TotalSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture));
        return t;
    }
}
