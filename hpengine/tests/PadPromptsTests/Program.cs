// Gamepad prompts (NOT ORIGINAL, UEPadPrompts): which phrases are replaced, by what on which pad, and what stays as shipped.
// The sentences are written for this test; none is a line of the games. Exit 0: all green; 1: a FAIL (each named on its line).
using HP1.UEScript;
using static HP1.UEScript.UEEdition;

static class Program
{
    static int _pass, _fail;
    static void Eq(string name, string got, string want)
    {
        if (got == want) _pass++;
        else { _fail++; Console.WriteLine($"FAIL {name}: got '{got}', expected '{want}'"); }
    }

    const string Ps5 = "SDL_GAMEPAD_TYPE_PS5", Xbox = "SDL_GAMEPAD_TYPE_XBOXONE", Switch = "SDL_GAMEPAD_TYPE_NINTENDO_SWITCH_PRO";
    const string PsFaces = "CROSS CIRCLE SQUARE TRIANGLE", AbxyFaces = "A B X Y", SwitchFaces = "B A Y X";

    // A binding table: command -> controls (button indices, 15 and 16 are the triggers).
    static readonly Dictionary<string, List<int>> Bound = new()
    {
        ["AltFire"] = new() { UEInput.PadWest, 16 },
        ["Fire"] = new() { UEInput.PadWest },
        ["Jump"] = new() { UEInput.PadSouth },
        ["ShowMap"] = new() { UEInput.PadBack },
        ["Button bBroomAction"] = new() { UEInput.PadSouth },
    };
    static List<int> Controls(string command) => Bound.TryGetValue(command, out var c) ? c : new();

    static string Text(Game game, string text, string type, string faces) => UEPadPrompts.Resolve(game, text, type, faces, Controls, icons: false, names: true);

    static int Main()
    {
        // ── the pad's own names, for the same sentence ──
        const string cast = "Hold the left mouse button now.";
        Eq("cast PS5", Text(Game.HP2, cast, Ps5, PsFaces), "Hold Square or R2 now.");
        Eq("cast Xbox", Text(Game.HP2, cast, Xbox, AbxyFaces), "Hold X or RT now.");
        Eq("cast Switch", Text(Game.HP2, cast, Switch, SwitchFaces), "Hold Y or ZR now.");
        Eq("cast Deck", Text(Game.HP2, cast, UEInput.PadTypeSteamDeck, AbxyFaces), "Hold X or R2 now.");
        Eq("on-screen controls have no such buttons", Text(Game.HP2, cast, UEInput.PadTypeTouch, AbxyFaces), cast);
        Eq("HP3 casts with Fire", Text(Game.HP3, cast, Xbox, AbxyFaces), "Hold X now.");

        // ── Valve's controllers, told apart by their product id ──
        foreach (var (product, type) in new[] { (0x1205, UEInput.PadTypeSteamDeck), (0x1302, UEInput.PadTypeSteamDeck), (0x1304, UEInput.PadTypeSteamDeck),
                     (0x1102, UEInput.PadTypeSteamController), (0x1142, UEInput.PadTypeSteamController), (0x11ff, Xbox) })
            Eq($"Valve 0x{product:x}", UEInput.PadTypeOf(0x28de, product, Xbox), type);
        Eq("another vendor with such an id", UEInput.PadTypeOf(0x54c, 0x1142, Ps5), Ps5);
        const string sc = UEInput.PadTypeSteamController;
        Eq("2015 triggers", Text(Game.HP2, cast, sc, AbxyFaces), "Hold X or RT now.");
        Eq("2015 right trackpad", Text(Game.HP3, "Turn by moving the mouse.", sc, AbxyFaces), "Turn by moving the right trackpad.");
        Eq("2015 left trackpad", Text(Game.HP2, "Hit the corresponding arrow key.", sc, AbxyFaces), "Hit the corresponding direction on the left trackpad.");
        Eq("2015 Back", Text(Game.HP3, "Press the tab key for it.", sc, AbxyFaces), "Press Back for it.");
        Eq("2015 Start", Text(Game.HP1, "Press ESC to stop", sc, AbxyFaces), "Press the Start button to stop");

        // ── each game's own phrases ──
        Eq("HP1 jump", Text(Game.HP1, "Press CONTROL key to hop", Ps5, PsFaces), "Press Cross to hop");
        Eq("HP2 broom", Text(Game.HP2, "Press Ctrl key or action key to grab it", Xbox, AbxyFaces), "Press A to grab it");
        Eq("HP3 map", Text(Game.HP3, "Press the tab key for it.", Xbox, AbxyFaces), "Press View for it.");
        Eq("HP3 stick", Text(Game.HP3, "Push the up arrow or the W key to go", Xbox, AbxyFaces), "Push the left stick forward to go");
        Eq("sentence start", Text(Game.HP3, "Go. The spacebar hops.", Ps5, PsFaces), "Go. Cross hops.");
        Eq("menu", Text(Game.HP1, "Press ESC to stop", Ps5, PsFaces), "Press the Options button to stop");
        Eq("nothing bound", UEPadPrompts.Resolve(Game.HP1, "Use the left mouse button", Ps5, PsFaces, _ => new(), false, true), "Use (no button set)");

        // ── what is not a prompt stays the shipped text: no template at all ──
        foreach (var (game, text) in new[] { (Game.HP1, "Catch the winged key!"), (Game.HP1, "You can't escape me"), (Game.HP2, "Click the Yes button"),
                     (Game.HP1, "Spacebar"), (Game.HP2, "Spacebar"), (Game.HP3, "Invert Mouse"), (Game.HP3, "Mouse Speed"), (Game.HP3, "Enter the room"),
                     (Game.HP2, "Halte la touche gauche"), (Game.HP3, "{cast}") })
            Eq($"shipped {game} '{text}'", UEPadPrompts.Template(game, text), null);

        // ── pictures: beside the name, or alone ──
        string both = UEPadPrompts.Resolve(Game.HP3, "Hit the spacebar", Ps5, PsFaces, Controls, icons: true, names: true);
        string glyph = UEPadPrompts.Resolve(Game.HP3, "Hit the spacebar", Ps5, PsFaces, Controls, icons: true, names: false);
        Eq("name then picture", both.Length == "Hit Cross".Length + 1 && UEPadPrompts.IsIcon(both[^1]) ? both[..^1] : both, "Hit Cross");
        Eq("picture alone", glyph.Length == 5 && UEPadPrompts.IsIcon(glyph[^1]) ? glyph[..^1] : glyph, "Hit ");
        string xbox = UEPadPrompts.Resolve(Game.HP3, "Hit the spacebar", Xbox, AbxyFaces, Controls, icons: true, names: false);
        Eq("another pad, another picture", (xbox[^1] != glyph[^1]).ToString(), "True");

        Console.WriteLine($"pad prompts: {_pass} passed, {_fail} failed");
        return _fail == 0 ? 0 : 1;
    }
}
