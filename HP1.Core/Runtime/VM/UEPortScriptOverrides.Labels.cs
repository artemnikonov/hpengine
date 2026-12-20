// Port-added Options labels (Display Mode, Interface Size, Graphics; NOT ORIGINAL) in the edition's language
// (author decision 2026-12-20, DECISIONS "Labels in the editions' languages"). Text(en, ru) of Hp3Options.cs takes one
// extra language; Tr(en) is its per-language form: the table row of the edition's Language= (UELocalization.Language,
// case-insensitive; HP3 writes "Dan"), the English string itself for int / eng / usa, any code without a row and any key
// without an entry. The codes are the Language= values of the shipped editions (HP1 int eng spa bra pol rus jap kor tha sim
// tra fre ger dut ita por dan fin swe nor; HP2 the same plus usa; HP3 adds cze). Not translated: tha (English; the port
// draws Thai as boxes, DECISIONS 2026-12-15 "HP1 Asian build"). Non-ASCII chars are \uXXXX escapes (the public export
// refuses a source file with 5+ Cyrillic lines).
using System;
using System.Collections.Generic;

namespace HP1.UEScript
{
    public static partial class UEPortScriptOverrides
    {
        // The English strings the table translates, in the order of each row.
        public static readonly string[] LabelKeys = {
            "Graphics", "Improved", "Original", "Display Mode", "Fullscreen", "Windowed", "Interface Size", "Smaller", "Standard",
            "Larger", "The size of the menu and HUD text." };

        static readonly Dictionary<string, string[]> Labels = new(StringComparer.OrdinalIgnoreCase)
        {
            ["rus"] = new[] { "\u0413\u0440\u0430\u0444\u0438\u043A\u0430", "\u0423\u043B\u0443\u0447\u0448\u0435\u043D\u043D\u0430\u044F", "\u041E\u0440\u0438\u0433\u0438\u043D\u0430\u043B\u044C\u043D\u0430\u044F", "\u0420\u0435\u0436\u0438\u043C \u044D\u043A\u0440\u0430\u043D\u0430", "\u041F\u043E\u043B\u043D\u044B\u0439 \u044D\u043A\u0440\u0430\u043D", "\u0412 \u043E\u043A\u043D\u0435", "\u0420\u0430\u0437\u043C\u0435\u0440 \u0438\u043D\u0442\u0435\u0440\u0444\u0435\u0439\u0441\u0430", "\u041C\u0435\u043B\u043A\u0438\u0439", "\u041E\u0431\u044B\u0447\u043D\u044B\u0439", "\u041A\u0440\u0443\u043F\u043D\u044B\u0439", "\u0420\u0430\u0437\u043C\u0435\u0440 \u0442\u0435\u043A\u0441\u0442\u0430 \u043C\u0435\u043D\u044E \u0438 \u0438\u043D\u0442\u0435\u0440\u0444\u0435\u0439\u0441\u0430." },
            ["spa"] = new[] { "Gr\u00E1ficos", "Mejorados", "Originales", "Modo de pantalla", "Pantalla completa", "En ventana", "Tama\u00F1o de interfaz", "M\u00E1s peque\u00F1a", "Est\u00E1ndar", "M\u00E1s grande", "El tama\u00F1o del texto del men\u00FA y de la interfaz." },
            ["fre"] = new[] { "Graphismes", "Am\u00E9lior\u00E9s", "Originaux", "Mode d'affichage", "Plein \u00E9cran", "Fen\u00EAtr\u00E9", "Taille de l'interface", "Plus petite", "Standard", "Plus grande", "La taille du texte des menus et de l'interface." },
            ["ger"] = new[] { "Grafik", "Verbessert", "Original", "Anzeigemodus", "Vollbild", "Fenster", "Interface-Gr\u00F6\u00DFe", "Kleiner", "Standard", "Gr\u00F6\u00DFer", "Die Gr\u00F6\u00DFe des Men\u00FC- und HUD-Texts." },
            ["ita"] = new[] { "Grafica", "Migliorata", "Originale", "Modalit\u00E0 schermo", "Schermo intero", "Finestra", "Dimensione interfaccia", "Pi\u00F9 piccola", "Standard", "Pi\u00F9 grande", "La dimensione del testo di menu e interfaccia." },
            ["bra"] = new[] { "Gr\u00E1ficos", "Aprimorados", "Originais", "Modo de tela", "Tela cheia", "Em janela", "Tamanho da interface", "Menor", "Padr\u00E3o", "Maior", "O tamanho do texto do menu e da interface." },
            ["por"] = new[] { "Gr\u00E1ficos", "Melhorados", "Originais", "Modo de ecr\u00E3", "Ecr\u00E3 inteiro", "Em janela", "Tamanho da interface", "Menor", "Padr\u00E3o", "Maior", "O tamanho do texto do menu e da interface." },
            ["dut"] = new[] { "Graphics", "Verbeterd", "Origineel", "Weergavemodus", "Volledig scherm", "Venster", "Interfacegrootte", "Kleiner", "Standaard", "Groter", "De grootte van de tekst in menu en interface." },
            ["dan"] = new[] { "Grafik", "Forbedret", "Original", "Sk\u00E6rmtilstand", "Fuld sk\u00E6rm", "Vindue", "Brugerfladest\u00F8rrelse", "Mindre", "Standard", "St\u00F8rre", "St\u00F8rrelsen p\u00E5 teksten i menuen og brugerfladen." },
            ["nor"] = new[] { "Grafikk", "Forbedret", "Original", "Skjermmodus", "Fullskjerm", "Vindu", "Grensesnittst\u00F8rrelse", "Mindre", "Standard", "St\u00F8rre", "St\u00F8rrelsen p\u00E5 teksten i menyen og grensesnittet." },
            ["swe"] = new[] { "Grafik", "F\u00F6rb\u00E4ttrad", "Original", "Visningsl\u00E4ge", "Helsk\u00E4rm", "F\u00F6nster", "Gr\u00E4nssnittsstorlek", "Mindre", "Standard", "St\u00F6rre", "Storleken p\u00E5 texten i menyn och gr\u00E4nssnittet." },
            ["fin"] = new[] { "Grafiikka", "Parannettu", "Alkuper\u00E4inen", "N\u00E4ytt\u00F6tila", "Koko n\u00E4ytt\u00F6", "Ikkuna", "K\u00E4ytt\u00F6liittym\u00E4n koko", "Pienempi", "Vakio", "Suurempi", "Valikon ja k\u00E4ytt\u00F6liittym\u00E4n tekstin koko." },
            ["pol"] = new[] { "Grafika", "Ulepszona", "Oryginalna", "Tryb wy\u015Bwietlania", "Pe\u0142ny ekran", "W oknie", "Rozmiar interfejsu", "Mniejszy", "Standardowy", "Wi\u0119kszy", "Rozmiar tekstu menu i interfejsu." },
            ["cze"] = new[] { "Grafika", "Vylep\u0161en\u00E1", "P\u016Fvodn\u00ED", "Re\u017Eim zobrazen\u00ED", "Cel\u00E1 obrazovka", "V okn\u011B", "Velikost rozhran\u00ED", "Men\u0161\u00ED", "Standardn\u00ED", "V\u011Bt\u0161\u00ED", "Velikost textu v nab\u00EDdce a rozhran\u00ED." },
            ["hun"] = new[] { "Grafika", "Jav\u00EDtott", "Eredeti", "Megjelen\u00EDt\u00E9si m\u00F3d", "Teljes k\u00E9perny\u0151", "Ablakban", "Fel\u00FClet m\u00E9rete", "Kisebb", "Norm\u00E1l", "Nagyobb", "A men\u00FC \u00E9s a fel\u00FClet sz\u00F6veg\u00E9nek m\u00E9rete." },
            ["jap"] = new[] { "\u30B0\u30E9\u30D5\u30A3\u30C3\u30AF", "\u5F37\u5316", "\u30AA\u30EA\u30B8\u30CA\u30EB", "\u8868\u793A\u30E2\u30FC\u30C9", "\u30D5\u30EB\u30B9\u30AF\u30EA\u30FC\u30F3", "\u30A6\u30A3\u30F3\u30C9\u30A6", "UI\u30B5\u30A4\u30BA", "\u5C0F", "\u6A19\u6E96", "\u5927", "\u30E1\u30CB\u30E5\u30FC\u3068HUD\u306E\u6587\u5B57\u30B5\u30A4\u30BA\u3002" },
            ["kor"] = new[] { "\uADF8\uB798\uD53D", "\uD5A5\uC0C1", "\uC6D0\uBCF8", "\uD654\uBA74 \uBAA8\uB4DC", "\uC804\uCCB4 \uD654\uBA74", "\uCC3D \uBAA8\uB4DC", "UI \uD06C\uAE30", "\uC791\uAC8C", "\uD45C\uC900", "\uD06C\uAC8C", "\uBA54\uB274\uC640 HUD \uD14D\uC2A4\uD2B8\uC758 \uD06C\uAE30." },
            ["sim"] = new[] { "\u753B\u9762", "\u589E\u5F3A", "\u539F\u7248", "\u663E\u793A\u6A21\u5F0F", "\u5168\u5C4F", "\u7A97\u53E3", "\u754C\u9762\u5927\u5C0F", "\u8F83\u5C0F", "\u6807\u51C6", "\u8F83\u5927", "\u83DC\u5355\u548C\u754C\u9762\u6587\u5B57\u7684\u5927\u5C0F\u3002" },
            ["tra"] = new[] { "\u756B\u9762", "\u589E\u5F37", "\u539F\u7248", "\u986F\u793A\u6A21\u5F0F", "\u5168\u87A2\u5E55", "\u8996\u7A97", "\u4ECB\u9762\u5927\u5C0F", "\u8F03\u5C0F", "\u6A19\u6E96", "\u8F03\u5927", "\u9078\u55AE\u548C\u4ECB\u9762\u6587\u5B57\u7684\u5927\u5C0F\u3002" },
        };

        // Other spellings of the same language (HPConsole.SetupLanguage and the launcher's names).
        static readonly Dictionary<string, string> LabelLanguageAlias = new(StringComparer.OrdinalIgnoreCase)
        {
            ["fra"] = "fre",
            ["deu"] = "ger",
            ["esn"] = "spa",
            ["esp"] = "spa",
            ["nld"] = "dut",
        };

        // The Language= codes that have a translated row.
        public static IEnumerable<string> LabelLanguages => Labels.Keys;

        // en in the given language (null / int / unknown: en itself).
        public static string Tr(string language, string en)
        {
            if (language is null) return en;
            if (LabelLanguageAlias.TryGetValue(language, out string code)) language = code;
            if (!Labels.TryGetValue(language, out string[] row)) return en;
            int i = Array.IndexOf(LabelKeys, en);
            return i >= 0 && i < row.Length && !string.IsNullOrEmpty(row[i]) ? row[i] : en;
        }

        static string Tr(string en) => Tr(UELocalization.Language, en);
    }
}
