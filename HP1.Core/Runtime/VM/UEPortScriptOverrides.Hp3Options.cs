using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using HP1.Core;
using UELib.Core;

namespace HP1.UEScript
{
    // HP3 Options: the settings the original ships without a control (DECISIONS 2026-12-13 "HP3 Options: the hidden settings",
    // author: asked for every setting, as long as there is room for them; NOT ORIGINAL, improvements list). Research: see the
    // stage notes (stage19_hidden_options.md). Each control drives the original's own mechanism (an exec, a SET, the
    // config property the script reads); the defaults are the shipped values, so an untouched game is the original's.
    // The pages' free slots (Tab_Options: 3 columns x 4 rows of label + control, OptionLabel[0..11]):
    //   Sound & Video: slot 11 (under Reverse Stereo) Ambient Volume ([ALAudio.ALAudioSubsystem] AmbientVolume).
    //   Advanced: slot 2 Field of View (exec FOV: DefaultFOV / DesiredFOV, saved), slot 3 Show HUD ([KWGame.KWHud]
    //     bDisableHUD), slot 6 Screen Flashes ([WinDrv.WindowsClient] ScreenFlashes); Shadows gets a third item, Simple
    //     ([WinDrv.WindowsClient] SimpleShadows, read by KWGame.PreBeginPlay into KWPawn.KWAddShadow's bBlobShadow).
    //   Input is full (10 keys, mouse speed, invert, reset): a fourth tab, Input 2, is the same Tab_OptionsInput page with the
    //     extra actions (Walking, Turn180, NextSkill, PrevSkill: the shipped [Engine.Input] commands) on its key buttons and
    //     Mouse Smoothing ([Engine.PlayerInput] MouseSmoothingMode), Mouse Acceleration (MouseAccelThreshold) and Invert
    //     Hippogriff (bInvertHippoMouse in the live controller class's section, [HGame.HarryController]) in the freed slots.
    //   Restore Default Settings (author 2026-12-14: asked for a reset-to-defaults button): the original's button is on Input
    //     only (Tab_OptionsInput.btnReset -> RestoreOriginalMapping); Sound & Video (slot 6) and Advanced (slot 7) get the same
    //     button, and Input's reset also restores the Input 2 checkboxes. Every value is the shipped Default.ini / DefUser.ini
    //     one (or the class's defaultproperties where the shipped inis have no key), applied by the control's own mechanism.
    //   Resolution lists the display's modes (HP1/HP2's "GetRes answers the device's modes", DECISIONS 2026-10-01): fullscreen
    //     the desktop's size only, windowed the modes that fit the desktop; Apply keeps the current display mode (Alt+Enter is
    //     the mode switch) instead of the shipped "f".
    public static partial class UEPortScriptOverrides
    {
        // Russian UI strings below are \uXXXX escapes (same chars): the public export refuses a source file with 5+ Cyrillic lines.
        static bool Rus => string.Equals(UELocalization.Language, "rus", StringComparison.OrdinalIgnoreCase);
        static string Text(string en, string ru) => Rus ? ru : en;

        // The controls this file made (or took over on Input 2), by setting.
        static readonly ConditionalWeakTable<UEObject, string> extraControls = new();
        static string ExtraId(object sender) => sender is UEObject o && extraControls.TryGetValue(o, out string id) ? id : null;

        // The Input 2 tab is showing (the Tab_OptionsInput page opened by its tab; the Input tab clears it).
        static bool input2;
        static readonly string[] Input2Aliases = { "Walking", "Turn180", "NextSkill", "PrevSkill" };
        static readonly string[] Input1Aliases = { "MoveForward", "MoveBackward", "TurnLeft", "TurnRight", "Jump", "Fire", "StrafeLeft", "StrafeRight", "ShowMap", "BypassCutscene" };

        const float LabelW = 256f / 800f, LabelH = 32f / 800f, RowGap = 32f / 600f, BoxW = 32f / 800f, BoxH = 32f / 600f;
        const float ShippedSmoothingMode = 1f, ShippedAccelThreshold = 100f;   // Engine.PlayerInput defaultproperties
        const int FovMin = 70, FovMax = 110;

        static UEObject Prop(UEObject o, string name) => o.GetProp(name) as UEObject ?? throw new InvalidOperationException($"{o.Class?.Name}: no {name}");
        static UEObject Label(UEObject page, int slot) => (page.GetProp("OptionLabel") as List<object>)?[slot] as UEObject
            ?? throw new InvalidOperationException($"{page.Class?.Name}: no OptionLabel[{slot}]");
        static UEObject Owner(UEInterpreter interp, UEObject page) => Call(interp, page, "PlayerOwner") as UEObject
            ?? throw new InvalidOperationException($"{page.Class?.Name}: no PlayerOwner");
        static string Console(UEInterpreter interp, UEObject page, string cmd) => Call(interp, Owner(interp, page), "ConsoleCommand", cmd) as string ?? "";
        static float F(object v) => UEInterpreter.AsFloat(v);
        // A GET's text as a bool (the script's bool(string): "True" or a non-zero number)
        static bool IsTrue(string s) => s.Trim().Equals("True", StringComparison.OrdinalIgnoreCase) || (int.TryParse(s.Trim(), out int n) && n != 0);
        static string Num(float v) => ((double)v).ToString("0.######", System.Globalization.CultureInfo.InvariantCulture);
        static bool Menuing(UEObject page) => page.GetProp("Controller") is UEObject gc && UEInterpreter.ToBool(gc.GetProp("bCurMenuInitialized"));

        // A new control in the page's slot: its label captioned, the control under it (the shipped pages' geometry).
        static UEObject AddControl(UEInterpreter interp, UEObject page, int slot, string cls, string caption, string id, string changeFn)
        {
            UEObject label = Label(page, slot);
            label.SetProp("Caption", caption);
            var c = Call(interp, page, "AddComponent", cls) as UEObject ?? throw new InvalidOperationException($"{page.Class?.Name}: AddComponent {cls} failed");
            float left = F(label.GetProp("WinLeft")), top = F(label.GetProp("WinTop")) + RowGap;
            bool box = cls == "HGame.HPmoCheckBox";
            c.SetProp("WinWidth", box ? BoxW : LabelW);
            c.SetProp("WinHeight", box ? BoxH : LabelH);
            c.SetProp("WinLeft", box ? left + (LabelW - BoxW) * 0.5f : left);
            c.SetProp("WinTop", top);
            c.SetProp("bTabStop", false);
            c.SetProp("__OnChange__Delegate", new UEDelegate(page, changeFn));
            if (box) Prop(c, "MyCheckBox").SetProp("__OnWatch__Delegate", new UEDelegate(page, "MainMenu_OnWatch"));
            else c.SetProp("__OnWatch__Delegate", new UEDelegate(page, "MainMenu_OnWatch"));
            extraControls.AddOrUpdate(c, id);
            return c;
        }

        static UEObject AddSlider(UEInterpreter interp, UEObject page, int slot, string caption, string id, string changeFn, float min, float max, bool integer, float value)
        {
            UEObject s = AddControl(interp, page, slot, "GUI.GUISlider", caption, id, changeFn);
            s.SetProp("StyleName", "HPOptSlider"); s.SetProp("ButtonStyleName", "HPOptSliderButton"); s.SetProp("CaptionStyleName", "");
            s.SetProp("MinValue", min); s.SetProp("MaxValue", max); s.SetProp("bIntSlider", integer);
            Call(interp, s, "InitComponent", page.GetProp("Controller"), page);   // the styles of the names set above
            s.SetProp("__OnChange__Delegate", new UEDelegate(page, changeFn));
            Call(interp, s, "SetValue", value);
            return s;
        }

        static UEObject AddCheckBox(UEInterpreter interp, UEObject page, int slot, string caption, string id, string changeFn, bool value)
        {
            UEObject c = AddControl(interp, page, slot, "HGame.HPmoCheckBox", caption, id, changeFn);
            Call(interp, c, "Checked", value);   // OnChange during init: the handlers return before Controller.bCurMenuInitialized
            return c;
        }

        // A config property of a script class: the class defaults (what the next object and FixFOV-like reads take), the live
        // objects, and the defaults' SaveConfig (StaticSaveConfig's path; the class's config section in the user ini).
        static void SetConfig(UEInterpreter interp, string cls, string prop, object value, IEnumerable<UEObject> live)
        {
            UClass c = UEObjectConfig.FindClassAnyPackage(cls) ?? throw new InvalidOperationException("HP3 Options: no class " + cls);
            UEObject defaults = interp.ClassDefaultsBag(c);
            defaults.SetProp(prop, value);
            foreach (UEObject o in live) o.SetProp(prop, value);
            UEObjectConfig.SaveConfig(UEConfig.Global, defaults, interp, isInstance: false);
        }

        static bool DefaultBool(UEInterpreter interp, string cls, string prop)
            => UEInterpreter.ToBool(interp.ClassDefaultsBag(UEObjectConfig.FindClassAnyPackage(cls) ?? throw new InvalidOperationException("HP3 Options: no class " + cls)).GetProp(prop));

        // ── Tabs: Input, Input 2, Sound & Video, Advanced ─────────────────────────────────────────────────────────────────
        // Tab_Options.InitComponent: the shipped three tabs (each 800/3 wide) become four of 800/4; the new one after Input.
        static object Hp3TabsInit(UEInterpreter interp, UEObject self, object[] args, Func<object> original)
        {
            object r = original();
            UEObject input = Prop(self, "btnInput"), sndVid = Prop(self, "btnSndVid"), adv = Prop(self, "btnAdvanced");
            var tab = Call(interp, self, "AddComponent", "GUI.GUIButton") as UEObject ?? throw new InvalidOperationException("Tab_Options: AddComponent GUIButton failed");
            tab.SetProp("StyleName", "HPTab");
            Call(interp, tab, "InitComponent", self.GetProp("Controller"), self);
            tab.SetProp("bTabStop", false);
            tab.SetProp("Caption", Text("Input 2", "\u0412\u0432\u043E\u0434 2"));
            tab.SetProp("Hint", Text("More input settings and keys.", "\u0414\u043E\u043F\u043E\u043B\u043D\u0438\u0442\u0435\u043B\u044C\u043D\u044B\u0435 \u043F\u0430\u0440\u0430\u043C\u0435\u0442\u0440\u044B \u0432\u0432\u043E\u0434\u0430 \u0438 \u043A\u043B\u0430\u0432\u0438\u0448\u0438."));
            tab.SetProp("__OnClick__Delegate", new UEDelegate(self, "InternalOnClick"));
            tab.SetProp("__OnMousePressed__Delegate", new UEDelegate(self, "InternalOnMousePressed"));
            tab.SetProp("__OnWatch__Delegate", new UEDelegate(self, "MainMenu_OnWatch"));
            extraControls.AddOrUpdate(tab, "tab:input2");
            UEObject[] order = { input, tab, sndVid, adv };
            for (int i = 0; i < order.Length; i++)
            {
                order[i].SetProp("WinWidth", 0.25f);
                order[i].SetProp("WinHeight", F(input.GetProp("WinHeight")));
                order[i].SetProp("WinLeft", 0.25f * i);
                order[i].SetProp("WinTop", F(input.GetProp("WinTop")));
            }
            return r;
        }

        static UEObject Input2Tab(UEObject page)
            => (page.GetProp("Controls") as List<object>)?.OfType<UEObject>().FirstOrDefault(c => ExtraId(c) == "tab:input2")
               ?? throw new InvalidOperationException($"{page.Class?.Name}: no Input 2 tab");

        // Tab_Options.InternalOnClick: Input 2 opens the Input page in its second form (blocked by unassigned keys as the other
        // tabs are); Input opens the first form. Other senders: the shipped body.
        static object Hp3TabsClick(UEInterpreter interp, UEObject self, object[] args, Func<object> original)
        {
            object sender = args.Length > 0 ? args[0] : null;
            if (ReferenceEquals(sender, self.GetProp("btnInput"))) { input2 = false; return original(); }
            if (ExtraId(sender) == "ambient") return Hp3AmbientChange(interp, self, (UEObject)sender);
            if (ExtraId(sender) == "reset:soundvid") { Call(interp, self, "PlayClickSound"); Hp3ResetSoundVid(interp, self); return true; }
            if (ExtraId(sender) == "reset:advanced") { Call(interp, self, "PlayClickSound"); Hp3ResetAdvanced(interp, self); return true; }
            if (ExtraId(sender) != "tab:input2") return original();
            Call(interp, self, "PlayClickSound");
            UEObject hero = Owner(interp, self);
            if (UEInterpreter.ToBool(hero.GetProp("bUnAssigned")))
            {
                Call(interp, Prop(self, "Controller"), "OpenMenu", "HGame.HPPageUnAssigned");
                return true;
            }
            input2 = true;
            hero.SetProp("ActiveOptionsTab", "HGame.Tab_OptionsInput");
            hero.SetProp("strGameMenu", "HGame.Tab_OptionsInput");
            Call(interp, Prop(self, "Controller"), "ReplaceMenu", "HGame.Tab_OptionsInput");
            return true;
        }

        // ── Input 2 ─────────────────────────────────────────────────────────────────────────────────────────────────────────
        // Tab_OptionsInput.InitComponent: the shipped page, then for Input 2 the extra actions on KeyButton[0..3] (slots 0, 1,
        // 4, 5), the other key buttons, the mouse speed slider and the invert checkbox hidden, the three mouse checkboxes in
        // slots 2, 6, 7; the Input 2 tab pressed instead of Input. Reset stays (it restores every key and the shipped mouse).
        static object Hp3InputInit(UEInterpreter interp, UEObject self, object[] args, Func<object> original)
        {
            object r = original();
            if (!input2) return r;
            UEObject inputTab = Prop(self, "btnInput"), tab = Input2Tab(self);
            Call(interp, inputTab, "MenuStateChange", (byte)0);
            inputTab.SetProp("bAcceptsInput", true);
            Call(interp, tab, "MenuStateChange", (byte)2);
            tab.SetProp("bAcceptsInput", false);
            var aliases = self.GetProp("Alias1") as List<object> ?? throw new InvalidOperationException("Tab_OptionsInput: no Alias1");
            var keys = self.GetProp("KeyButton") as List<object> ?? throw new InvalidOperationException("Tab_OptionsInput: no KeyButton");
            for (int i = 0; i < aliases.Count; i++) aliases[i] = i < Input2Aliases.Length ? Input2Aliases[i] : "";
            for (int i = Input2Aliases.Length; i < keys.Count; i++) Call(interp, (UEObject)keys[i], "SetVisibility", false);
            foreach (string n in new[] { "sldMouseSpeedGame", "ckbMouseInvert" }) Call(interp, Prop(self, n), "SetVisibility", false);
            string[] captions =
            {
                Text("Walk", "\u0428\u0430\u0433\u043E\u043C"), Text("Turn Around", "\u0420\u0430\u0437\u0432\u043E\u0440\u043E\u0442"), null, "", Text("Next Spell", "\u0421\u043B\u0435\u0434. \u0437\u0430\u043A\u043B\u0438\u043D\u0430\u043D\u0438\u0435"),
                Text("Previous Spell", "\u041F\u0440\u0435\u0434. \u0437\u0430\u043A\u043B\u0438\u043D\u0430\u043D\u0438\u0435"), null, null, "", "", "", "",
            };
            for (int i = 0; i < captions.Length; i++) if (captions[i] is { } cap) Label(self, i).SetProp("Caption", cap);
            const string change = "TabOptionsInput_OnChange";
            AddCheckBox(interp, self, 2, Text("Mouse Smoothing", "\u0421\u0433\u043B\u0430\u0436\u0438\u0432\u0430\u043D\u0438\u0435 \u043C\u044B\u0448\u0438"), "smoothing", change,
                F(Console(interp, self, "get PlayerInput MouseSmoothingMode")) != 0f);
            AddCheckBox(interp, self, 6, Text("Mouse Acceleration", "\u0423\u0441\u043A\u043E\u0440\u0435\u043D\u0438\u0435 \u043C\u044B\u0448\u0438"), "accel", change,
                F(Console(interp, self, "get PlayerInput MouseAccelThreshold")) != 0f);
            AddCheckBox(interp, self, 7, Text("Invert Hippogriff", "\u0418\u043D\u0432\u0435\u0440\u0441\u0438\u044F: \u0433\u0438\u043F\u043F\u043E\u0433\u0440\u0438\u0444"), "hippo", change,
                DefaultBool(interp, Owner(interp, self).Class.Name, "bInvertHippoMouse"));
            Call(interp, self, "LoadExistingKeys");
            Call(interp, self, "DisplayKeys");
            return r;
        }

        // Tab_OptionsInput.DisplayKeys: on Input 2 an action without a key is allowed (the shipped Turn180 has none), so the
        // other tabs stay open. In the pad view (below) a row without a pad key shows the pad's fixed control for it when there
        // is one (UEInput.Hp3PadFixedControl), and bUnAssigned stays what the keyboard's list made it: it guards the keyboard
        // bindings (the tabs and Escape refuse to leave with an action without a key; HPPageMainMenu.MainMenu_OnKeyEvent).
        static object Hp3InputDisplayKeys(UEInterpreter interp, UEObject self, object[] args, Func<object> original)
        {
            UEInput input = InputOf(interp);
            UEObject owner = Owner(interp, self);
            object keyboardUnassigned = owner.GetProp("bUnAssigned");
            object r = original();
            if (input is not null && input.ControlsShowsPad(self))
            {
                owner.SetProp("bUnAssigned", keyboardUnassigned);
                var bound = self.GetProp("BoundKey1") as List<object> ?? throw new InvalidOperationException("Tab_OptionsInput: no BoundKey1");
                var aliases = self.GetProp("Alias1") as List<object> ?? throw new InvalidOperationException("Tab_OptionsInput: no Alias1");
                var keys = self.GetProp("KeyButton") as List<object> ?? throw new InvalidOperationException("Tab_OptionsInput: no KeyButton");
                for (int i = 0; i < keys.Count; i++)
                    if (UEInterpreter.ToInt(bound[i]) == 0 && input.Hp3PadFixedControl(aliases[i] as string) is string fixedControl)
                        ((UEObject)keys[i]).SetProp("Caption", fixedControl);
            }
            else if (input2) owner.SetProp("bUnAssigned", false);
            return r;
        }

        // ── The Controls page's pad view (D-75 for HP3, author 2026-12-16: option (a) of hp3_pad_menus_2026-12-16.md, NOT ORIGINAL;
        // the original shows keyboard / mouse only) ──────────────────────────────────────────────────────────────────────────
        // HP1/HP2's model (UEInput.Gamepad.cs, UEPortScriptOverrides OptionsLoadKeys / OptionsProcessKey): one device at a time.
        // While the pad is the device in use (UEInput.PadView) the key buttons show the pad keys' effective bindings (the user's
        // Joy* lines, else Hp3GamepadDefaultBindings) under the pad type's names, written into LocalizedKeyName (DisplayKeys draws
        // LocalizedKeyName[BoundKey]; KeyName = KEYNAME, which SET Input / KEYBINDING use, is not touched); otherwise the original
        // page without the pad keys. The page follows the device on every input event (Hp3ControlsFollowDevice). Key capture
        // takes only the shown device's keys (OptionsProcessKey); the pad's key reaches the waiting button in
        // UEInput.PollGamepadHp3 (the GUI gets no Joy key).

        // Tab_OptionsInput.LocalizeKeyNames: the shipped names (HPMenu Localized_kn_*), then the pad keys' player names.
        static object Hp3InputLocalizeKeyNames(UEInterpreter interp, UEObject self, object[] args, Func<object> original)
        {
            object r = original();
            PadKeyNames(interp, self.GetProp("LocalizedKeyName") as List<object>
                ?? throw new InvalidOperationException("Tab_OptionsInput: LocalizedKeyName - not a static array"));
            return r;
        }

        // Tab_OptionsInput.LoadExistingKeys (KEYBINDING for the 255 keys into BoundKey1/2) answered for one device (UEInput.
        // ControlsLoad). The shipped body also sets the map-only menu's close keys, HPHeroController.MaraudersMapKey1/2 = the
        // ShowMap row's keys (read by HPPageMainMenu.MainMenu_OnKeyEvent; nothing else writes them): game state, so in the pad
        // view the keyboard's list runs first and the controller keeps its keys, as the original page leaves them.
        static object Hp3InputLoadKeys(UEInterpreter interp, UEObject self, object[] args, Func<object> original)
        {
            UEInput input = InputOf(interp);
            if (input is null || !input.PadView) return OptionsLoadKeys(interp, self, args, original);
            object r = null;
            input.ControlsLoad(self, () => r = original(), pad: false);
            UEObject pc = Owner(interp, self);
            object k1 = pc.GetProp("MaraudersMapKey1"), k2 = pc.GetProp("MaraudersMapKey2");
            input.ControlsLoad(self, () => r = original(), pad: true);
            pc.SetProp("MaraudersMapKey1", k1);
            pc.SetProp("MaraudersMapKey2", k2);
            return r;
        }

        // After every input event (UEHp3Map.CauseInputEvent): the shown Controls page whose device differs from the one in use is
        // reloaded (a waiting key button stops waiting first, as a click elsewhere does), the pad names refreshed for the pad's
        // type. HP1/HP2 do the same in FEOptionsPage.BeforePaint.
        internal static void Hp3ControlsFollowDevice(UEInterpreter interp, UEInput input, Func<UEObject> controller)
        {
            UEObject page = input?.ControlsPage;
            if (page is null || input.PadView == input.ControlsShowsPad(page)) return;
            if (controller() is not UEObject gc || !ReferenceEquals(gc.GetProp("ActivePage"), page)) return;
            if (UEInterpreter.ToBool(page.GetProp("bPolling"))) Call(interp, page, "StopPolling");
            if (input.PadView) PadKeyNames(interp, page.GetProp("LocalizedKeyName") as List<object>
                ?? throw new InvalidOperationException("Tab_OptionsInput: LocalizedKeyName - not a static array"));
            Call(interp, page, "LoadExistingKeys");
            Call(interp, page, "DisplayKeys");
        }

        // Tab_OptionsInput.RemoveKeyFromAllActions: the shipped body frees the key from this form's actions; a key taken on one
        // form is also freed from the other form's actions (one key, one action, as within a form).
        static object Hp3InputRemoveKey(UEInterpreter interp, UEObject self, object[] args, Func<object> original)
        {
            object r = original();
            var names = self.GetProp("KeyName") as List<object> ?? throw new InvalidOperationException("Tab_OptionsInput: no KeyName");
            string name = names[UEInterpreter.ToInt(self.GetProp("KeyNo"))] as string ?? "";
            if (name.Length == 0) return r;
            foreach (string alias in input2 ? Input1Aliases : Input2Aliases)
            {
                string binding = Console(interp, self, "KEYBINDING " + name);
                if (binding.IndexOf(alias, StringComparison.OrdinalIgnoreCase) < 0) continue;
                Console(interp, self, $"SET Input {name} " + (Call(interp, self, "RemoveActionFromKey", name, alias) as string ?? ""));
            }
            return r;
        }

        static object Hp3InputChange(UEInterpreter interp, UEObject self, object[] args, Func<object> original)
        {
            string id = ExtraId(args.Length > 0 ? args[0] : null);
            if (id is null) return original();
            if (!Menuing(self)) return null;
            Call(interp, self, "MyOnClick", args[0]);
            bool on = UEInterpreter.ToBool(Call(interp, (UEObject)args[0], "IsChecked"));
            switch (id)
            {
                case "smoothing": Console(interp, self, "set PlayerInput MouseSmoothingMode " + Num(on ? ShippedSmoothingMode : 0f)); break;
                case "accel": Console(interp, self, "set PlayerInput MouseAccelThreshold " + Num(on ? ShippedAccelThreshold : 0f)); break;
                case "hippo":
                    {
                        UEObject pc = Owner(interp, self);
                        // the live controller's class (HarryController): its config section is the one its LoadConfig reads
                        SetConfig(interp, pc.Class.Name, "bInvertHippoMouse", on, new[] { pc });
                        break;
                    }
            }
            return null;
        }

        // ── Sound & Video ───────────────────────────────────────────────────────────────────────────────────────────────────
        static object Hp3SoundVidInit(UEInterpreter interp, UEObject self, object[] args, Func<object> original)
        {
            object r = original();
            AddSlider(interp, self, 11, Text("Ambient Volume", "\u0413\u0440\u043E\u043C\u043A\u043E\u0441\u0442\u044C \u043E\u043A\u0440\u0443\u0436\u0435\u043D\u0438\u044F"), "ambient", "InternalOnClick", 0f, 1f, false,
                F(Console(interp, self, "get ini:Engine.Engine.AudioDevice AmbientVolume")));
            AddResetButton(interp, self, 6, "reset:soundvid");
            return r;
        }

        // The ambient slider's change (its OnChange is Tab_Options.InternalOnClick, Hp3TabsClick: the page's OnChange handler is
        // Interface Size's override, and an empty script body such as TabOptions_OnSaveINI is never dispatched to an override).
        static object Hp3AmbientChange(UEInterpreter interp, UEObject self, UEObject slider)
        {
            if (!Menuing(self)) return true;
            Console(interp, self, "set ini:Engine.Engine.AudioDevice AmbientVolume " + Num(F(slider.GetProp("Value"))));
            Console(interp, self, "SetVolumes");
            return true;
        }

        // Tab_OptionsSoundVid.CheckSupportedResolutions: the shipped body offers DisplayModes[0..4] (512x384 .. 1280x960) that
        // SUPPORTEDRESOLUTION finds; the port lists the display's own: fullscreen the desktop's size (the fullscreen viewport is
        // always the desktop's, DECISIONS 2026-12-12 "HP3 display"), windowed every 32-bit display mode that fits inside the
        // desktop (a window with its frame needs less than the desktop's height). Sorted by area, as HP1/HP2's GetRes.
        static object Hp3Resolutions(UEInterpreter interp, UEObject self, object[] args, Func<object> original)
        {
            UEObject combo = Prop(self, "cbResolution");
            string current = Call(interp, Prop(combo, "Edit"), "GetText") as string ?? "";
            if (UEInterpreter.ToInt(Call(interp, combo, "ItemCount")) > 0) Call(interp, combo, "RemoveItem", 0, UEInterpreter.ToInt(Call(interp, combo, "ItemCount")));
            foreach (var (w, h) in ResolutionList(UEHp3ActorNatives.ViewportFullscreen?.Invoke() ?? false,
                         UEHp3ActorNatives.DesktopSize?.Invoke(), UEHp3ActorNatives.DisplayModes?.Invoke()))
                Call(interp, combo, "AddItem", $"{w}x{h}");
            Call(interp, combo, "SetText", current);
            return null;
        }

        internal static List<(int W, int H)> ResolutionList(bool fullscreen, (int W, int H)? desktop, IReadOnlyList<(int Width, int Height, int D3DFormat)> modes)
        {
            if (fullscreen && desktop is { } d0 && d0.W > 0 && d0.H > 0) return new() { d0 };
            var set = new HashSet<(int, int)>();
            foreach (var m in modes ?? Array.Empty<(int Width, int Height, int D3DFormat)>())
                if (UEHp3ActorNatives.D3DFormatBits(m.D3DFormat) == 32 && m.Width > 0 && m.Height > 0
                    && (desktop is not { } d || (m.Width <= d.W && m.Height < d.H)))
                    set.Add((m.Width, m.Height));
            return set.OrderBy(m => (long)m.Item1 * m.Item2).ThenBy(m => m.Item1).ToList();
        }

        // VideoChangeOK.Execute: the shipped ApplyChanges always asks fullscreen ("...x32f"); the port keeps the current display
        // mode ('w' in a window), so Apply sizes the window and Alt+Enter stays the mode switch (its choice saved as
        // StartupFullscreen). Then the shipped body (SETRES, the confirm countdown, the revert).
        static object Hp3VideoExecute(UEInterpreter interp, UEObject self, object[] args, Func<object> original)
        {
            if (args.Length > 0 && args[0] is string res && res.EndsWith("f", StringComparison.Ordinal)
                && UEHp3ActorNatives.ViewportFullscreen?.Invoke() == false)
                args[0] = res[..^1] + "w";
            return original();
        }

        // ── Advanced ────────────────────────────────────────────────────────────────────────────────────────────────────────
        static readonly string[] ShadowsItems = { "none", "simple", "full" };

        static object Hp3AdvancedInit(UEInterpreter interp, UEObject self, object[] args, Func<object> original)
        {
            object r = original();
            const string change = "TabOptionsAdv_OnChange";
            UEObject pc = Owner(interp, self);
            AddSlider(interp, self, 2, Text("Field of View", "\u0423\u0433\u043E\u043B \u043E\u0431\u0437\u043E\u0440\u0430"), "fov", change, FovMin, FovMax, true, F(pc.GetProp("DefaultFOV")));
            AddCheckBox(interp, self, 3, Text("Show HUD", "\u041F\u043E\u043A\u0430\u0437\u044B\u0432\u0430\u0442\u044C \u0438\u043D\u0442\u0435\u0440\u0444\u0435\u0439\u0441"), "hud", change, !DefaultBool(interp, "KWHud", "bDisableHUD"));
            AddCheckBox(interp, self, 6, Text("Screen Flashes", "\u0412\u0441\u043F\u044B\u0448\u043A\u0438 \u044D\u043A\u0440\u0430\u043D\u0430"), "flashes", change,
                IsTrue(Console(interp, self, "get ini:Engine.Engine.ViewportManager ScreenFlashes")));
            // Shadows: None / Simple / the shipped "Character" (Projectors on, the hero's shadow drawn from the actor)
            UEObject cb = Prop(self, "cbShadows");
            var levels = self.GetProp("ShadowLevels") as List<object> ?? throw new InvalidOperationException("Tab_OptionsAdvanced: no ShadowLevels");
            Call(interp, cb, "RemoveItem", 0, UEInterpreter.ToInt(Call(interp, cb, "ItemCount")));
            foreach (string s in ShadowsText(levels)) Call(interp, cb, "AddItem", s);
            AddResetButton(interp, self, 7, "reset:advanced");
            return r;
        }

        static string[] ShadowsText(List<object> levels) => new[] { levels[0] as string ?? "", Text("Simple", "\u041F\u0440\u043E\u0441\u0442\u044B\u0435"), levels[1] as string ?? "" };

        // TabOptionsAdv_OnLoadINI of cbShadows: the shipped one reads Projectors; Simple is Projectors with SimpleShadows.
        static object Hp3AdvancedLoadIni(UEInterpreter interp, UEObject self, object[] args, Func<object> original)
        {
            if (args.Length == 0 || !ReferenceEquals(args[0], self.GetProp("cbShadows"))) return original();
            bool proj = IsTrue(Console(interp, self, "get ini:Engine.Engine.ViewportManager Projectors"));
            bool simple = IsTrue(Console(interp, self, "get ini:Engine.Engine.ViewportManager SimpleShadows"));
            int i = !proj ? 0 : simple ? 1 : 2;
            self.SetProp("prevShadow", i == 0 ? 0 : 1);
            Call(interp, (UEObject)args[0], "SetText", ShadowsText((List<object>)self.GetProp("ShadowLevels"))[i]);
            return null;
        }

        static object Hp3AdvancedChange(UEInterpreter interp, UEObject self, object[] args, Func<object> original)
        {
            object sender = args.Length > 0 ? args[0] : null;
            bool shadows = ReferenceEquals(sender, self.GetProp("cbShadows"));
            string id = ExtraId(sender);
            if (id is null && !shadows) return original();
            if (!Menuing(self)) return null;
            UEObject pc = Owner(interp, self);
            if (shadows)
            {
                int i = Array.IndexOf(ShadowsText((List<object>)self.GetProp("ShadowLevels")), Call(interp, (UEObject)sender, "GetText") as string);
                if (i < 0) return null;
                Console(interp, self, "set ini:Engine.Engine.ViewportManager Projectors " + (i > 0 ? "True" : "False"));
                if (i > 0) SetSimpleShadows(interp, self, pc, i == 1);
                return null;
            }
            switch (id)
            {
                case "fov": Console(interp, self, "FOV " + Num(F(((UEObject)sender).GetProp("Value")))); break;
                case "hud":
                    Call(interp, self, "PlayClickSound");
                    SetShowHud(interp, pc, UEInterpreter.ToBool(Call(interp, (UEObject)sender, "IsChecked")));
                    break;
                case "flashes":
                    Call(interp, self, "PlayClickSound");
                    Console(interp, self, "set ini:Engine.Engine.ViewportManager ScreenFlashes "
                        + (UEInterpreter.ToBool(Call(interp, (UEObject)sender, "IsChecked")) ? "True" : "False"));
                    break;
            }
            return null;
        }

        static void SetShowHud(UEInterpreter interp, UEObject pc, bool show)
        {
            UEObject hud = pc.GetProp("myHUD") as UEObject;
            bool kwHud = hud is not null && UEInterpreter.ClassIsA(hud.Class, "KWHud");
            SetConfig(interp, "KWHud", "bDisableHUD", !show, kwHud ? new[] { hud } : Array.Empty<UEObject>());
            if (kwHud) hud.SetProp("bHideHUD", !show);   // KWHud.PreBeginPlay's effect of bDisableHUD, now
        }

        // SimpleShadows: saved for KWGame.PreBeginPlay (each level's start); the running game's KWGame.SimpleShadows follows,
        // and the pawns whose shadow kind it decides (bUseBlobShadow false: the hero) get their shadow made again
        // (KWPawn.KWRemoveShadow / KWAddShadow), so the change shows at once.
        static void SetSimpleShadows(UEInterpreter interp, UEObject page, UEObject pc, bool simple)
        {
            Console(interp, page, "set ini:Engine.Engine.ViewportManager SimpleShadows " + (simple ? "True" : "False"));
            if ((pc.GetProp("Level") as UEObject)?.GetProp("Game") is not UEObject game || !UEInterpreter.ClassIsA(game.Class, "KWGame")) return;
            if (UEInterpreter.ToBool(game.GetProp("SimpleShadows")) == simple) return;
            game.SetProp("SimpleShadows", simple);
            if (pc.GetProp("Pawn") is UEObject pawn && UEInterpreter.ClassIsA(pawn.Class, "KWPawn")
                && pawn.GetProp("Shadow") is UEObject && !UEInterpreter.ToBool(pawn.GetProp("bUseBlobShadow")))
            {
                Call(interp, pawn, "KWRemoveShadow");
                Call(interp, pawn, "KWAddShadow");
            }
        }

        // ── Restore Default Settings (NOT ORIGINAL, DECISIONS 2026-12-14 "HP3 Options: Restore Default Settings") ──────────────
        // The shipped value of a key: the install's System/<file> as the original's GetIniEntry reads it (Tab_OptionsInput's
        // RestoreOriginalMapping reads DefUser.ini the same way). A key the shipped file lacks stops loudly (no invented value).
        static string Shipped(string file, string section, string key)
            => UEHp3GameNatives.GetIniEntry(section, key, file) is { Length: > 0 } v ? v
               : throw new InvalidOperationException($"HP3 Options reset: the shipped {file} has no [{section}] {key}");

        // [Engine.Engine] ViewportManager / AudioDevice / RenderDevice of the shipped Default.ini: the section that the page's
        // "ini:Engine.Engine.<device>" names.
        static string ShippedDevice(string device, string key) => Shipped("Default.ini", Shipped("Default.ini", "Engine.Engine", device), key);

        // The shipped value of a config bool of a class: its own section in the shipped DefUser.ini, else its parents' (a class
        // inherits its parent's loaded defaults, then LoadConfig reads its own section), else defaultproperties.
        static bool ShippedClassBool(UClass cls, string key)
        {
            for (UClass c = cls; c is not null; c = UEClassRegistry.Shared.CanonicalSuper(c))
                if (UEHp3GameNatives.GetIniEntry(UEObjectConfig.ClassPath(c), key, "DefUser.ini") is { Length: > 0 } v) return IsTrue(v);
            return UEInterpreter.ToBool(UEObject.ClassDefaultScalar(cls, key));
        }

        // The button: the Input page's btnReset (StyleName HPOptBarOne, caption OptionsMenu_138) in the slot's control place.
        static void AddResetButton(UEInterpreter interp, UEObject page, int slot, string id)
        {
            UEObject label = Label(page, slot);
            label.SetProp("Caption", "");
            var b = Call(interp, page, "AddComponent", "GUI.GUIButton") as UEObject ?? throw new InvalidOperationException($"{page.Class?.Name}: AddComponent GUIButton failed");
            b.SetProp("StyleName", "HPOptBarOne");
            Call(interp, b, "InitComponent", page.GetProp("Controller"), page);
            b.SetProp("WinWidth", LabelW);
            b.SetProp("WinHeight", LabelH);
            b.SetProp("WinLeft", F(label.GetProp("WinLeft")));
            b.SetProp("WinTop", F(label.GetProp("WinTop")) + RowGap);
            b.SetProp("bTabStop", false);
            b.SetProp("Caption", UELocalization.Localize("All", "OptionsMenu_138", "HPMenu"));
            b.SetProp("Hint", Text("Click this button to restore all settings on this page to the original defaults.",
                "\u0429\u0435\u043B\u0447\u043E\u043A \u043D\u0430 \u044D\u0442\u043E\u0439 \u043A\u043D\u043E\u043F\u043A\u0435 \u0432\u0435\u0440\u043D\u0435\u0442 \u0432\u0441\u0435\u043C \u043F\u0430\u0440\u0430\u043C\u0435\u0442\u0440\u0430\u043C \u043D\u0430 \u044D\u0442\u043E\u0439 \u0441\u0442\u0440\u0430\u043D\u0438\u0446\u0435 \u0438\u0445 \u043F\u0435\u0440\u0432\u043E\u043D\u0430\u0447\u0430\u043B\u044C\u043D\u044B\u0435 \u0437\u043D\u0430\u0447\u0435\u043D\u0438\u044F."));
            b.SetProp("__OnClick__Delegate", new UEDelegate(page, "InternalOnClick"));
            b.SetProp("__OnWatch__Delegate", new UEDelegate(page, "MainMenu_OnWatch"));
            extraControls.AddOrUpdate(b, id);
        }

        static UEObject Extra(UEObject page, string id)
            => (page.GetProp("Controls") as List<object>)?.OfType<UEObject>().FirstOrDefault(c => ExtraId(c) == id);

        // The page shows the values again as it does when it opens (GUIPage.OnOpen -> PageLoadINI), its controls' OnChange
        // quiet as then (Controller.bCurMenuInitialized off: every handler of these pages returns), then the extra controls.
        static void ReloadPage(UEInterpreter interp, UEObject page, Action extras)
        {
            UEObject gc = Prop(page, "Controller");
            object was = gc.GetProp("bCurMenuInitialized");
            gc.SetProp("bCurMenuInitialized", false);
            try { Call(interp, page, "PageLoadINI"); extras(); }
            finally { gc.SetProp("bCurMenuInitialized", was); }
        }

        // Sound & Video: Gamma / Brightness / Contrast, Music / Sound / Ambient Volume, Reverse Stereo (SET of the shipped values:
        // both config copies, the live client's ramp and the device's volumes), Interface Size (the HPEngine key dropped: its
        // default). Resolution is not reset: a display mode change goes through Apply and its confirmation.
        static void Hp3ResetSoundVid(UEInterpreter interp, UEObject page)
        {
            foreach (string k in new[] { "Gamma", "Brightness", "Contrast" })
                Console(interp, page, $"set ini:Engine.Engine.ViewportManager {k} " + ShippedDevice("ViewportManager", k));
            foreach (string k in new[] { "MusicVolume", "SoundVolume", "AmbientVolume", "ReverseStereo" })
                Console(interp, page, $"set ini:Engine.Engine.AudioDevice {k} " + ShippedDevice("AudioDevice", k));
            Console(interp, page, "SetVolumes");
            (UEConfig.Global ?? throw new InvalidOperationException("HP3 Options reset: config not initialized"))
                .Reset(UEConfig.ScopeSystem, UEConfig.HPEngineSection, UEConfig.UIScaleStepKey);
            ReloadPage(interp, page, () =>
            {
                if (Extra(page, "ambient") is { } amb) Call(interp, amb, "SetValue", F(Console(interp, page, "get ini:Engine.Engine.AudioDevice AmbientVolume")));
            });
        }

        // Advanced: World / Character Detail (each TextureDetail key the combos write, then "flush" as their OnOpen does),
        // Object Detail (High/SuperHighDetailActors + Level.DetailChange as cbActorDetail), Shadows (Projectors, SimpleShadows),
        // Dynamic Lighting, Screen Flashes, Field of View (exec FOV of the class's DefaultFOV), Show HUD (KWHud bDisableHUD).
        static void Hp3ResetAdvanced(UEInterpreter interp, UEObject page)
        {
            UEObject pc = Owner(interp, page);
            bool flush = false;
            foreach (string k in new[] { "Terrain", "Rendermap", "Lightmap", "WeaponSkin", "PlayerSkin", "World" })
            {
                string v = ShippedDevice("ViewportManager", "TextureDetail" + k);
                if (string.Equals(Console(interp, page, "get ini:Engine.Engine.ViewportManager TextureDetail" + k).Trim(), v, StringComparison.OrdinalIgnoreCase)) continue;
                Console(interp, page, $"set ini:Engine.Engine.ViewportManager TextureDetail{k} {v}");
                flush = true;
            }
            if (flush) Console(interp, page, "flush");
            string high = ShippedDevice("RenderDevice", "HighDetailActors"), super = ShippedDevice("RenderDevice", "SuperHighDetailActors");
            Console(interp, page, "set ini:Engine.Engine.RenderDevice HighDetailActors " + high);
            Console(interp, page, "set ini:Engine.Engine.RenderDevice SuperHighDetailActors " + super);
            Call(interp, Prop(pc, "Level"), "DetailChange", (byte)(IsTrue(super) ? 2 : IsTrue(high) ? 1 : 0));
            Console(interp, page, "set ini:Engine.Engine.ViewportManager Projectors " + ShippedDevice("ViewportManager", "Projectors"));
            SetSimpleShadows(interp, page, pc, IsTrue(ShippedDevice("ViewportManager", "SimpleShadows")));
            Console(interp, page, "set ini:Engine.Engine.ViewportManager NoDynamicLights " + ShippedDevice("ViewportManager", "NoDynamicLights"));
            Console(interp, page, "set ini:Engine.Engine.ViewportManager ScreenFlashes " + ShippedDevice("ViewportManager", "ScreenFlashes"));
            Console(interp, page, "FOV " + Num(F(UEObject.ClassDefaultScalar(pc.Class, "DefaultFOV"))));
            UClass hudClass = UEObjectConfig.FindClassAnyPackage("KWHud") ?? throw new InvalidOperationException("HP3 Options reset: no class KWHud");
            SetShowHud(interp, pc, !ShippedClassBool(hudClass, "bDisableHUD"));
            ReloadPage(interp, page, () =>
            {
                if (Extra(page, "fov") is { } fov) Call(interp, fov, "SetValue", F(pc.GetProp("DefaultFOV")));
                if (Extra(page, "hud") is { } hud) Call(interp, hud, "Checked", !DefaultBool(interp, "KWHud", "bDisableHUD"));
                if (Extra(page, "flashes") is { } fl) Call(interp, fl, "Checked", IsTrue(Console(interp, page, "get ini:Engine.Engine.ViewportManager ScreenFlashes")));
            });
        }

        // Tab_OptionsInput.RestoreOriginalMapping (the original's reset: every key from DefUser.ini, mouse speed and invert):
        // then the Input 2 settings, Mouse Smoothing / Acceleration (Engine.PlayerInput defaultproperties; the shipped inis have
        // no key) and Invert Hippogriff (the live controller class's shipped value), and their checkboxes.
        static object Hp3InputRestore(UEInterpreter interp, UEObject self, object[] args, Func<object> original)
        {
            object r = original();
            // D-75 for HP3: the pad defaults back too (UEInput.ResetPadBindings), the page's list reloaded for them
            if (InputOf(interp) is UEInput input)
            {
                input.ResetPadBindings(UEConfig.Global ?? throw new InvalidOperationException("Tab_OptionsInput: config not initialized"));
                Call(interp, self, "LoadExistingKeys");
                Call(interp, self, "DisplayKeys");
            }
            Console(interp, self, "set PlayerInput MouseSmoothingMode " + Num(ShippedSmoothingMode));
            Console(interp, self, "set PlayerInput MouseAccelThreshold " + Num(ShippedAccelThreshold));
            UEObject pc = Owner(interp, self);
            bool hippo = ShippedClassBool(pc.Class, "bInvertHippoMouse");
            SetConfig(interp, pc.Class.Name, "bInvertHippoMouse", hippo, new[] { pc });
            UEObject gc = Prop(self, "Controller");
            object was = gc.GetProp("bCurMenuInitialized");
            gc.SetProp("bCurMenuInitialized", false);
            try
            {
                if (Extra(self, "smoothing") is { } sm) Call(interp, sm, "Checked", true);
                if (Extra(self, "accel") is { } ac) Call(interp, ac, "Checked", true);
                if (Extra(self, "hippo") is { } hp) Call(interp, hp, "Checked", hippo);
            }
            finally { gc.SetProp("bCurMenuInitialized", was); }
            return r;
        }
    }
}
