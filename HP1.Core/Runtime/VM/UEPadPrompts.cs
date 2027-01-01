// GAMEPAD PROMPTS - IMPROVEMENT, NOT ORIGINAL. The games' tutorials and help lines name the keyboard and mouse ("press the
// left mouse button"). While a gamepad is the device in use (UEInput.PadView), a canvas text that names such a control is
// drawn with the connected pad's control for the same action instead: its name as printed on that pad and its picture.
//   * Only what is drawn and measured changes. Scripts, saves and the localization files keep the shipped text, and with the
//     keyboard and mouse in use (or no pad, or the on-screen touch controls) every text is the shipped one.
//   * The rules below are phrases, not lines: a text they do not match is drawn as shipped, so a localization other than the
//     English one is untouched until it gets rules of its own.
//   * {action} is looked up in the pad's effective bindings at every draw, so a rebound button and a changed pad show at once.
//   * [HPEngine] GamepadPrompts=Both (name and picture, the default) | Glyphs | Text | False.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace HP1.UEScript
{
    public sealed partial class UEInput
    {
        // The pad's controls (index into PadLabelsFor) whose effective binding runs `command`.
        internal List<int> PadControlsFor(string command)
        {
            var found = new List<int>();
            static string Norm(string s) => string.Join(' ', s.Split(' ', StringSplitOptions.RemoveEmptyEntries));
            void Try(string key, int control)
            {
                if (TryGetDispatchBinding(key, out string bound) && bound is not null
                    && bound.Split('|').Any(c => string.Equals(Norm(c), command, StringComparison.OrdinalIgnoreCase))) found.Add(control);
            }
            foreach (var (button, slot) in JoySlots) Try("Joy" + slot, button);
            Try("Joy" + JoyLeftTrigger, 15);
            Try("Joy" + JoyRightTrigger, 16);
            Try("JoyPovUp", PadDPadUp);
            Try("JoyPovDown", PadDPadDown);
            Try("JoyPovLeft", PadDPadLeft);
            Try("JoyPovRight", PadDPadRight);
            return found;
        }
        internal string PadTypeInUse => _padType;
        internal string PadFacesInUse => _padFaces;
    }

    public static class UEPadPrompts
    {
        public const string ConfigKey = "GamepadPrompts";
        // The input whose pad and bindings the prompts follow (UEInput.InitGamepad / InitGamepadHp3 / CarryGamepadHp3).
        internal static UEInput Input { get; private set; }
        static string _style = "both";

        internal static void Follow(UEInput input) => Input = input;
        internal static void Configure(string value)
        {
            _style = (value ?? "both").Trim().ToLowerInvariant();
            if (_style is not ("both" or "glyphs" or "text" or "false"))
            {
                HP1.Core.UETrace.Warn($"[HPEngine] {ConfigKey}={value}: not Both, Glyphs, Text or False; Both is used");
                _style = "both";
            }
        }

        // ── Rules ── in order, case-insensitive; the game's own first, then the shared ones.
        static (Regex, string)[] Rules(params (string From, string To)[] r)
            => r.Select(x => (new Regex(x.From, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant), x.To)).ToArray();
        static readonly Dictionary<UEEdition.Game, (Regex From, string To)[]> ByGame = new()
        {
            [UEEdition.Game.HP1] = Rules(
                (@"the mouse (?:b-)?button( and (?:follow|repeat|make) the (?:same )?(?:p-)?pattern)", "{cast}$1 with {look}"),
                (@"(?<=\. +)(make the same (?:p-)?pattern)(?=,)", "$1 with {look}"),
                (@"the mouse (?:b-)?button", "{cast}"),
                (@"the (?:arrow|direction) keys or the mouse", "{move} or {look}"),
                (@"the direction keys", "{move}"),
                (@"the mouse(?= for control)", "{look}"),
                (@"the speed up and slow down keys", "{faster} and {slower}"),
                (@"\bA(?= to speed up)", "{faster}"),
                (@"\bZ(?= to slow down)", "{slower}"),
                (@"(?<=press )(?:the )?(?:jump|control)(?: button| key)?(?= to )", "{jump}"),
                (@"the control key", "{jump}"),
                (@"(?<=\w )(?:the )?space(?: ?bar| key)", "{skip}")),
            [UEEdition.Game.HP2] = Rules(
                (@"(?<=to jump: press )(?:control key or right mouse button)", "{jump}"),
                // Quidditch: every key the shipped lines name for the catch and the shove is bBroomAction
                (@"(?:the |your )?ctrl key or action key", "{broom}"),
                (@"(?:the |your )?(?:control|action|jump|alt|spell) key or (?:left|right) mouse button", "{broom}"),
                (@"(?:the |your )?(?:control key|action key|action button|jump key|alt key|spell key|left mouse button)(?= to (?:catch|grab|push|kick|shove))", "{broom}"),
                (@"the A key or the left mouse button(?= to speed up)", "{faster}"),
                (@"the space ?bar or the right mouse button", "{nextspell}"),
                (@"(?<=\w )(?:the )?space ?bar", "{potion}"),
                (@"the corresponding arrow key", "the corresponding direction on {dpad}"),
                (@"push the (up|down) arrow or [WS] key", "push {move} $1"),
                (@"push the left and right arrows", "push {move} left and right"),
                (@"push the A key", "push {move} left"),
                (@"push the D key", "push {move} right")),
            [UEEdition.Game.HP3] = Rules(
                (@" *Advanced players can use the A, W, S and D keys\.", ""),
                (@"Use the W and S keys to move forwards and backwards\. *", ""),
                (@"You may find mouse controls better than the keyboard[^.]*\. *", ""),
                (@"mouse controls", "{look}"),
                (@"the A and D keys", "{move}"),
                (@"\bclick(?= the (?:right|left) mouse button| the space ?bar)", "press"),
                (@"press the up arrow", "push {move} forward"),
                (@"push the up arrow or the W key", "push {move} forward"),
                (@"push the down arrow or S key", "push {move} back"),
                (@"push the left and right arrows", "push {move} left and right"),
                (@"push the A key", "push {move}"),
                (@"push the D key", "push {move}"),
                (@"the (?:forward|up) arrow(?: key)?", "{move} forward"),
                (@"the down arrow(?: key)?", "{move} back"),
                (@"the left and right arrow keys", "{move}"),
                (@"the arrow key\b", "{move}"),
                (@"the tab key(?: on your keyboard)?", "{map}"),
                (@"the enter key|(?<=press )enter(?= to skip)", "{skip}"),
                (@"the space ?bar", "{jump}")),
        };
        static readonly (Regex From, string To)[] Shared = Rules(
            (@"(?:the )?(?:control key or )?right mouse button", "{jump}"),
            (@"(?:the )?left mouse button", "{cast}"),
            (@"press enter(?= to skip)", "press {skip}"),
            (@"(?:the |your )?(?:left and right )?arrow keys", "{move}"),
            (@"press up arrow", "push {move} up"),
            (@"<esc>|the escape \(esc\) key|(?:the )?esc(?:ape)? (?:key|button)|(?<=press(?:ing)? )esc(?:ape)?\b", "{menu}"),
            (@"the mouse button", "the button"),
            (@"(?<=(?:move|moving|with|using|use) )the mouse", "{look}"));
        // A text without any of these words goes through no rule (counters, names, most dialogue).
        static readonly Regex Hint = new(@"mouse|button|\bkeys?\b|arrow|space ?bar|\besc|\benter\b|speed up|slow down|press (?:the )?jump",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        static readonly Dictionary<string, string> _templates = new();   // drawn text -> with {actions}; null: no rule matched
        static UEEdition.Game _game;

        // The text with {actions} in place of the keyboard and mouse controls, or null.
        public static string Template(UEEdition.Game game, string text)
        {
            if (_game != game) { _game = game; _templates.Clear(); }
            if (_templates.TryGetValue(text, out string t)) return t;
            if (_templates.Count > 2000) _templates.Clear();
            t = text;
            if (Hint.IsMatch(text))
                foreach (var (from, to) in ByGame.TryGetValue(game, out var own) ? own.Concat(Shared) : Shared)
                    t = from.Replace(t, m => Cased(m, to));
            return _templates[text] = t == text ? null : t;
        }

        // The replacement begins with a capital where the phrase it replaces did and stands at a sentence's start.
        static string Cased(Match m, string to)
        {
            string r = m.Result(to);
            return r.Length > 0 && char.IsLower(r[0]) && m.Value.Length > 1 && char.IsUpper(m.Value[0]) && char.IsLower(m.Value[1]) ? char.ToUpperInvariant(r[0]) + r.Substring(1) : r;
        }

        // The text to draw for `text`. icons: the caller can draw the picture characters.
        internal static string Resolve(string text, bool icons)
        {
            if (_style == "false" || Input is null || string.IsNullOrEmpty(text) || !Input.PadView || string.IsNullOrEmpty(Input.PadTypeInUse)) return text;
            return Resolve(UEGameProfile.Current.Game, text, Input.PadTypeInUse, Input.PadFacesInUse, Input.PadControlsFor, icons && _style != "text", names: !icons || _style != "glyphs");
        }

        // type and faces as in GamepadState; controlsFor: a binding's command -> the pad's controls that run it.
        public static string Resolve(UEEdition.Game game, string text, string type, string faces, Func<string, List<int>> controlsFor, bool icons, bool names)
        {
            if (type == UEInput.PadTypeTouch || Template(game, text) is not { } template) return text;
            var pad = Pad(type, faces);
            var sb = new StringBuilder();
            for (int i = 0; i < template.Length; i++)
            {
                int end = template[i] == '{' ? template.IndexOf('}', i) : -1;
                if (end < 0) { sb.Append(template[i]); continue; }
                string name = Name(template.Substring(i + 1, end - i - 1), pad, game, controlsFor, icons, names);
                int k = sb.Length - 1;
                while (k >= 0 && sb[k] == ' ') k--;
                if (k < 0 || sb[k] is '.' or '!' or '?') name = char.ToUpperInvariant(name[0]) + name.Substring(1);
                sb.Append(name);
                i = end;
            }
            return sb.ToString();
        }

        // The pad's family, for the pictures, and its labels without the Controls page's "Pad ".
        static (string Kind, string[] Labels) Pad(string type, string faces)
        {
            string kind = type.Contains("_PS") ? "ps" : type.Contains("NINTENDO") ? "switch" : type == UEInput.PadTypeSteamDeck ? "deck"
                : type == UEInput.PadTypeSteamController ? "steam" : "xbox";
            return (kind, Array.ConvertAll(UEInput.PadLabelsFor(type, faces), l => l.StartsWith("Pad ", StringComparison.Ordinal) ? l.Substring(4)
                : kind == "steam" ? l.Replace("D-pad", "Left Trackpad") : l));   // its left trackpad is the D-pad
        }

        static string Name(string action, (string Kind, string[] Labels) f, UEEdition.Game game, Func<string, List<int>> controlsFor,
            bool icons, bool names)
        {
            string One(string label, string icon)
                => !icons || icon is null ? label : names ? label + icon : icon;
            string command;
            switch (action)
            {
                case "move": return One("the left stick", Icon("s_L", f));
                case "look": return One(f.Kind == "steam" ? "the right trackpad" : "the right stick", Icon(f.Kind == "steam" ? "p_R" : "s_R", f));
                case "dpad": return One(f.Kind == "steam" ? "the left trackpad" : "the D-pad", Icon(f.Kind == "steam" ? "p_L" : "dpad", f));
                // B and Start are virtual keys, not bindable (UEInput.VirtualOf)
                case "skip": return One(f.Labels[UEInput.PadEast], Icon(UEInput.PadEast, f));
                case "menu": return One(f.Labels[UEInput.PadStart].Length > 1 ? "the " + f.Labels[UEInput.PadStart] + " button" : f.Labels[UEInput.PadStart], Icon(UEInput.PadStart, f));
                case "cast": command = game == UEEdition.Game.HP3 ? "Fire" : "AltFire"; break;
                case "jump": command = "Jump"; break;
                case "map": command = "ShowMap"; break;
                case "faster": command = "Button bBroomBoost"; break;
                case "slower": command = "Button bBroomBrake"; break;
                case "broom": command = "Button bBroomAction"; break;
                case "potion": command = "Button bDrinkWiggenwell"; break;
                case "nextspell": command = "Button bDuelCycleSpell"; break;
                default: throw new InvalidOperationException($"gamepad prompt: unknown action '{action}'");
            }
            var controls = controlsFor(command);
            if (controls.Count == 0) return "(no button set)";   // cleared on the Controls page
            return string.Join(" or ", controls.Select(c => One(f.Labels[c], Icon(c, f))));
        }

        // ── Pictures ── characters of the private use area in a resolved text; each is layers of the bundled PadButtons.ttf
        // (made by Fonts/padbuttons.py; one-colour glyphs at U+E200 + the index in Names), drawn as text commands in the layer's own colour.
        const char First = '\uE100';
        static readonly string[] Names = ("disc ring l_A l_B l_X l_Y l_+ l_- cross circle square triangle bumper trigger w_LB w_RB w_LT w_RT w_L1 w_R1 "
            + "w_L2 w_R2 w_L w_R w_ZL w_ZR s_L s_R stickring s_LS s_RS s_L3 s_R3 lines view dpad d_up d_down d_left d_right back start padring").Split(' ');
        static readonly List<(char Glyph, UEVector Color)[]> _icons = new();
        static readonly Dictionary<string, string> _iconOf = new();
        static readonly UEVector Dark = new(38, 40, 46), Light = new(226, 228, 232), White = new(255, 255, 255), Grey = new(150, 154, 162);

        public static bool IsIcon(char c) => c >= First && c < First + _icons.Count;
        internal static (char Glyph, UEVector Color)[] Layers(char c) => _icons[c - First];

        // The icon font at a line height. Its em is the line: top 0.8, bottom 0.2 of it.
        static readonly Dictionary<int, UENativeFont> _fonts = new();
        internal static UENativeFont Font(int height)
            => _fonts.TryGetValue(height, out var f) ? f : _fonts[height] = UENativeFonts.CreateIcons("PadButtons.ttf", height,
                new string(Enumerable.Range(0, Names.Length).Select(i => (char)(0xE200 + i)).ToArray()));

        static string Icon(int control, (string Kind, string[] Labels) f)
        {
            string l = f.Labels[control];
            return control switch
            {
                >= 0 and <= 3 when f.Kind == "ps" => Icon(new[] { "cross", "circle", "square", "triangle" }[control], f),
                >= 0 and <= 3 => Icon("l_" + l, f),
                4 => Icon(f.Kind == "switch" ? "l_-" : f.Kind == "steam" ? "back" : "view", f),
                UEInput.PadStart => Icon(f.Kind == "switch" ? "l_+" : f.Kind == "steam" ? "start" : "lines", f),
                UEInput.PadLeftStick or UEInput.PadRightStick => Icon("s_" + l, f),
                UEInput.PadLeftShoulder or UEInput.PadRightShoulder or 15 or 16 => Icon("w_" + l, f, control >= 15 ? "trigger" : "bumper"),
                UEInput.PadDPadUp => Icon("d_up", f),
                UEInput.PadDPadDown => Icon("d_down", f),
                UEInput.PadDPadLeft => Icon("d_left", f),
                UEInput.PadDPadRight => Icon("d_right", f),
                _ => null,
            };
        }

        static string Icon(string name, (string Kind, string[] Labels) f, string back = null)
        {
            if (Array.IndexOf(Names, name.Replace("p_", "s_")) < 0) return null;   // a printed label without a picture: the name alone
            string id = f.Kind + "|" + name + "|" + back;
            if (_iconOf.TryGetValue(id, out string s)) return s;
            (char, UEVector) G(string n, UEVector c) => ((char)(0xE200 + Array.IndexOf(Names, n)), c);
            (char, UEVector)[] layers = name switch
            {
                "l_A" when f.Kind is "xbox" or "steam" => new[] { G("disc", new(60, 158, 62)), G(name, White) },
                "l_B" when f.Kind is "xbox" or "steam" => new[] { G("disc", new(205, 52, 46)), G(name, White) },
                "l_X" when f.Kind is "xbox" or "steam" => new[] { G("disc", new(36, 108, 205)), G(name, White) },
                "l_Y" when f.Kind is "xbox" or "steam" => new[] { G("disc", new(238, 178, 30)), G(name, Dark) },
                "cross" => new[] { G("disc", Dark), G("ring", Grey), G(name, new(136, 172, 240)) },
                "circle" => new[] { G("disc", Dark), G("ring", Grey), G(name, new(246, 104, 108)) },
                "square" => new[] { G("disc", Dark), G("ring", Grey), G(name, new(226, 146, 206)) },
                "triangle" => new[] { G("disc", Dark), G("ring", Grey), G(name, new(84, 208, 168)) },
                _ when back is not null => new[] { G(back, Light), G(name, Dark) },
                _ when name.StartsWith("s_") => new[] { G("disc", Dark), G("ring", Light), G("stickring", Grey), G(name, White) },
                // a trackpad: the stick's letter, dark on a light disc
                "p_L" or "p_R" => new[] { G("disc", Light), G("padring", Dark), G(name == "p_L" ? "s_L" : "s_R", Dark) },
                "dpad" => new[] { G(name, Light) },
                _ when name.StartsWith("d_") => new[] { G("dpad", Light), G(name, new(205, 52, 46)) },
                _ => new[] { G("disc", Dark), G("ring", Light), G(name, White) },
            };
            _icons.Add(layers);
            return _iconOf[id] = ((char)(First + _icons.Count - 1)).ToString();
        }
    }
}
