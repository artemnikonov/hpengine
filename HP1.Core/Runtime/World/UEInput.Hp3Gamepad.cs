// HP3 GAMEPAD — IMPROVEMENT, NOT ORIGINAL (D-75 extended to HP3, author 2026-12-13; DECISIONS.md, improvements list D-75 "HP3"
// in audit/DEFERRED_DEBT_2026-10-04.md).
//
// The shipped HP3 ships no Joy* binding and leaves UseJoystick=False, so its DirectInput joystick block of UpdateInput never
// runs (that block is not ported; UEHp3Map.BindInputDevice refuses UseJoystick=True). Here the SDL gamepad (GamepadState, the
// frontend's raw device state) becomes input on the HP3 WinDrv path, at the place of that block in UWindowsViewport::
// UpdateInput (before the DirectInput mouse, [HP3 WinDrv 0x11106024..0x111062ae]): every event goes through CauseInputEvent ->
// UEngine::InputEvent (the GUI controller, then the bindings), exactly as the window's keys and mouse do. HP1's model
// (UEInput.Gamepad.cs) with these HP3 differences, each a game-profile branch, no copied body:
//   * keys: the same slots (A Joy1, X Joy3, Y Joy4, LB Joy5, RB Joy6, Back Joy7, LS Joy9, RS Joy10, LT Joy11, RT Joy12, left
//     stick Joy13 up / Joy14 down / Joy15 left / Joy16 right, held keys exactly like a keyboard key), pressed / released
//     against KeyDownTable as the block's buttons are [0x11106076..0x111060cb]; HP3's EInputKey has no JoyPov keys, so the
//     d-pad sends no key (it navigates the menus only);
//   * a GUI controller takes the keys (UE2Gui.ActiveController: an open menu page): no Joy key is sent then (the GUI's own
//     joystick-button paths, UGUIController::NativeKeyEvent -> XControllerEvent, read GUIMultiComponent.Links past its four
//     entries for the button codes: the Xbox build's, undefined on PC), held ones are released; A is LeftMouse (the click),
//     B and Start are Escape, the right stick moves the GUI cursor (MouseX / MouseY axis events, as the DirectInput mouse:
//     NativeKeyEvent adds Delta * MenuMouseSens), and a d-pad press moves the cursor onto the nearest clickable control
//     in that direction (UE2Gui.PadTargets; the choice and the repeat are HP1's, UEInput.MenuNav.cs); a slider gets the cursor
//     on its thumb, Left / Right step it by its keyboard path and A there sends nothing; an open combo list is modal (Up / Down
//     over its rows, A picks, B closes it instead of Escape); see GuiPadStep (author 2026-12-14, tools/hp3/pad_menu_check.py);
//   * in the game: B is Enter (Use | BypassCutscene | EndCreaturePossess, also the movie skip key), Start Escape (ShowMenu),
//     the right stick MouseX / MouseY (MouseX=Count bXAxis | Axis aMouseX Speed=6.0: the look and the hippogriff's steering);
//   * defaults (Hp3GamepadDefaultBindings) are the key dispatch's fallback while a pad is connected; a [Engine.Input] Joy* line
//     of the user's ini wins. The first SET Input of a pad key saves the defaults as bindings (KeepPadDefaults, UEHp3Settings),
//     [HPEngine] GamepadBindingsSaved is read at InitGamepadHp3, as HP1/HP2;
//   * the Controls page (Tab_OptionsInput, Input / Input 2) has HP1/HP2's pad view (author 2026-12-16, option (a) of
//     hp3_pad_menus_2026-12-16.md; UEPortScriptOverrides.Hp3Options.cs): while the pad is the device in use the key buttons
//     show the pad keys' effective bindings under the pad type's names. Its key capture: the GUI gets no Joy key (above), so
//     while the shown pad-view page waits for a key (bPolling) a pad key's press goes straight to the waiting key button's
//     OnKeyEvent (the page's TabOptionsInput_OnKeyEvent: StopPolling, ProcessKey), A included (it is no click then), the
//     d-pad does not move the cursor; B / Start stay Escape (the shipped refusal ends the wait);
//   * config: the run's System ini [HPEngine] GamepadLookSpeed (pixels per 1/60 s at full tilt, as HP1/HP2) and
//     GamepadDefaults=False (no defaults).
// Windowed (the viewport's bWindowsMouseAvailable) the GUI takes its cursor from the OS cursor every frame (UE2GuiDraw), so
// the pad's cursor moves only in a fullscreen viewport (the shipped StartupFullscreen=True); open item in D-75 HP3.
using System;
using System.Collections.Generic;
using UELib.Core;

namespace HP1.UEScript
{
    public sealed partial class UEInput
    {
        // The GUI controller that takes the keys now (null: none, the bindings do) and the script the GUI bodies call; set by
        // the HP3 map (UEHp3Map.BindGamepad).
        public Func<(UEObject Controller, IUE2GuiScript Script)> Hp3Gui;
        // The menu cursor's new point in the GUI's space: the HP3 GUI takes its cursor from the viewport's WindowsMouseX / Y (the
        // OS cursor, WM_MOUSEMOVE) every frame (UGUIController::NativePreRender / NativePostRender), so the OS cursor must move
        // there; the map turns it into a request the frontend's device executes (UEHp3Map.PadCursorRequest).
        public Action<float, float> Hp3PadCursor;

        // The pad of an HP3 run: no WinDrv joystick gate (UseJoystick stays False), the HP3 [HPEngine] keys of the System ini.
        public void InitGamepadHp3(Func<string, string> hpengineKey, GamepadRead read)
        {
            _gamepad = read;
            _padDefaults = !string.Equals(hpengineKey(GamepadDefaultsKey), "False", StringComparison.OrdinalIgnoreCase);
            _padSaved = string.Equals(hpengineKey(GamepadBindingsSavedKey), "True", StringComparison.OrdinalIgnoreCase);
            string raw = hpengineKey(GamepadLookSpeedKey);
            _lookSpeed = raw is null ? DefaultLookSpeed : UEValue.LeadingAtof(raw);
        }

        // A travel's new UInput keeps the pad (UEHp3Map.PlayTravel).
        public void CarryGamepadHp3(UEInput from)
        {
            _gamepad = from._gamepad; _padDefaults = from._padDefaults; _padSaved = from._padSaved; _lookSpeed = from._lookSpeed;
            _padConnected = from._padConnected; Hp3Gui = from.Hp3Gui;
            _padLast = from._padLast; _padType = from._padType; _padFaces = from._padFaces;   // the device in use and its labels
        }

        // At the joystick block's place of UpdateInput: the pad's events through `cause`; the slots it reports are marked handled
        // for the final loop. A failed read (no pad) marks nothing: the final loop releases what is held.
        void PollGamepadHp3(Func<int, InputAction, float, bool> cause, bool[] handled)
        {
            _padRead = _gamepad(out GamepadState g);
            if (!_padRead)
            {
                _padVirtualDown.Clear();
                Array.Clear(_padLatch);
                _padPrev = 0;
                _navDir = -1;
                return;
            }
            _padConnected = true; _padType = g.Type; _padFaces = g.Faces;
            bool Has(int b) => (g.Buttons & (1u << b)) != 0;
            var (ctl, script) = Hp3Gui?.Invoke() ?? default;
            bool menu = ctl is not null;

            var open = menu ? UE2Gui.PadOpenList(ctl) : default;
            UEObject waiting = menu && open.List is null ? Hp3ControlsWaiting(ctl) : null;
            foreach (int b in new[] { PadSouth, PadEast, PadStart })
            {
                bool was = (_padPrev & (1u << b)) != 0;
                if (Has(b) && !was)
                {
                    _padLatch[b] = VirtualOf(b, menu);
                    // B on an open combo list closes the list (its combo's HideListBox, the body a click elsewhere reaches through
                    // InternalListDeActivate) instead of sending Escape, which would close the whole menu page
                    if (b == PadEast && open.List is not null) { script.Event(open.Combo, "HideListBox"); _padLatch[b] = "-"; }
                    // A on the slider the d-pad put the cursor on sends no click: a click only sets the value under the cursor
                    // (InternalOnMousePressed -> InternalCapturedMouseMove), which would round the stepped value to the pixel
                    if (b == PadSouth && menu && open.List is null && PadSlider(ctl, script) is not null) _padLatch[b] = "-";
                }
                else if (!Has(b)) _padLatch[b] = null;
            }
            if (waiting is not null && Has(PadSouth) && (_padPrev & (1u << PadSouth)) == 0) _padLatch[PadSouth] = "-";   // A is Joy1 there
            _padPrev = g.Buttons;
            bool Latched(string key) => _padLatch[PadSouth] == key || _padLatch[PadEast] == key || _padLatch[PadStart] == key;
            // the virtual keys in key order (LeftMouse 1, Enter 13, Escape 27): an edge of the pad state (a menu consumes the
            // press, so KeyDownTable would press it again every poll)
            void Virtual(string key, int ik, bool held)
            {
                if (held)
                {
                    if (_padVirtualDown.Add(key)) cause(ik, InputAction.Press, 0f);
                    handled[ik] = true;
                }
                else if (_padVirtualDown.Remove(key)) cause(ik, InputAction.Release, 0f);
            }
            Virtual("LeftMouse", 1, Latched("LeftMouse"));
            Virtual("Enter", 13, Latched("Enter"));
            Virtual("Escape", 27, Latched("Escape"));

            // the right stick: MouseX / MouseY as the DirectInput mouse's axes (Y up = +); in a menu the cursor moves with them
            float look = (menu ? 8f : _lookSpeed) * 60f * _pollDelta;
            float mx = JoystickAxis((uint)(g.RightX + 32768), look, true);
            float my = JoystickAxis((uint)(g.RightY + 32768), -look, true);
            if (menu && (mx != 0f || my != 0f))
            {
                float sens = UEValue.AsFloat(ctl.GetProp("MenuMouseSens"));
                GuiCursorTo(ctl, UEValue.AsFloat(ctl.GetProp("MouseX")) + mx * sens, UEValue.AsFloat(ctl.GetProp("MouseY")) - my * sens, cause);
            }
            else
            {
                if (mx != 0f) cause(0xe4, InputAction.Axis, mx);
                if (my != 0f) cause(0xe5, InputAction.Axis, my);
            }

            int dpad = Has(PadDPadUp) ? 0 : Has(PadDPadRight) ? 1 : Has(PadDPadDown) ? 2 : Has(PadDPadLeft) ? 3 : -1;
            if (menu) GuiListPoll(ctl, script, open, cause);
            else _guiListOpen = _guiListPlaced = false;
            UEObject slider = menu && (dpad == 1 || dpad == 3) && open.List is null ? PadSlider(ctl, script) : null;
            // a held Left / Right on a slider steps it every poll after the first delay (one step is 1% of its range); the d-pad
            // does not move the cursor while the Controls page waits for a pad key
            MenuNavRepeat(menu, waiting is null ? dpad : -1, d => GuiPadStep(ctl, script, open, slider, d, cause), slider is null ? NavRepeatInterval : 0f);

            uint keys = 0;
            foreach (var (button, slot) in JoySlots)
                if (Has(button) && (button != PadSouth || menu || _padLatch[PadSouth] == "")) keys |= 1u << (slot - 1);
            if (g.LeftTrigger > TriggerPressed) keys |= 1u << (JoyLeftTrigger - 1);
            if (g.RightTrigger > TriggerPressed) keys |= 1u << (JoyRightTrigger - 1);
            // the left stick's directions: down while past the WinDrv dead zone (0.2 of the range) that way
            float sx = JoystickAxis((uint)(g.LeftX + 32768), 1f, true), sy = JoystickAxis((uint)(g.LeftY + 32768), -1f, true);
            if (sy > 0f) keys |= 1u << (JoyStickUp - 1);
            if (sy < 0f) keys |= 1u << (JoyStickDown - 1);
            if (sx < 0f) keys |= 1u << (JoyStickLeft - 1);
            if (sx > 0f) keys |= 1u << (JoyStickRight - 1);
            uint pressed = keys & ~_padKeysPrev;
            _padKeysPrev = keys;
            uint joy = menu ? 0 : keys;
            // the waiting key button gets the first newly pressed pad key, as the GUI would hand it a key press (IST_Press)
            if (waiting is not null && pressed != 0)
            {
                int bit = System.Numerics.BitOperations.TrailingZeroCount(pressed);
                Log($"pad_capture Joy{bit + 1} -> {waiting.GetProp("Name")}");
                script.Delegate(waiting, "OnKeyEvent", (byte)(200 + bit), (byte)InputAction.Press, 0f);
            }
            IReadOnlyList<string> names = KeyNamesByIndex();
            for (int i = 0; i < 16; i++)
            {
                string key = names[200 + i];
                bool bit = (joy & (1u << i)) != 0;
                if (!_down.Contains(key) && bit) cause(200 + i, InputAction.Press, 0f);
                else if (_down.Contains(key) && !bit) cause(200 + i, InputAction.Release, 0f);
                handled[200 + i] = true;
            }
        }

        // The Controls page's pad view, a row whose action no pad key carries: the pad's fixed control for it (labels of the pad
        // type, PadLabelsFor), else null. B is Enter in the game (VirtualOf): the rows whose action Enter's binding carries (the
        // shipped Enter=Use | BypassCutscene | EndCreaturePossess; the shipped LoadExistingKeys' test, InStr of the alias). The
        // right stick is the mouse look (MouseX / MouseY, no key): the turn rows, as the author's approved mock shows them
        // (hp3_pad_menus_2026-12-16, option (a)).
        internal string Hp3PadFixedControl(string alias)
        {
            if (string.IsNullOrEmpty(alias)) return null;
            string[] l = PadLabelsFor(_padType, _padFaces);
            if (TryGetBinding(VirtualOf(PadEast, false), out string b) && b.IndexOf(alias, StringComparison.OrdinalIgnoreCase) >= 0) return l[PadEast];
            if (string.Equals(alias, "TurnLeft", StringComparison.OrdinalIgnoreCase)) return "Right Stick Left";
            if (string.Equals(alias, "TurnRight", StringComparison.OrdinalIgnoreCase)) return "Right Stick Right";
            return null;
        }

        // The Restore Default Settings of the Controls page (Tab_OptionsInput.RestoreOriginalMapping, which SETs every key to the
        // shipped DefUser.ini's line) also brings the pad defaults back: HP1/HP2's PAD RESET RULE (UEInput.Gamepad.cs) — the
        // user's Joy* lines of [Engine.Input] and [HPEngine] GamepadBindingsSaved deleted, the fallback on again.
        internal void ResetPadBindings(UEConfig config)
        {
            foreach (string k in KeyNamesByIndex())
                if (IsPadKey(k)) config.Reset(UEConfig.ScopeUser, UEConsoleCommand.InputSection, k);
            config.Reset(UEConfig.ScopeSystem, UEConfig.HPEngineSection, GamepadBindingsSavedKey);
            _padSaved = false;
        }

        uint _padKeysPrev;   // the pad keys down at the last poll (Joy1..16 bits), for the Controls page's capture edges

        // The shown pad-view Controls page waits for a key (bPolling, the menu's active page): its selected key button.
        UEObject Hp3ControlsWaiting(UEObject ctl)
            => _controlsPad && _controlsPage is not null && ReferenceEquals(ctl.GetProp("ActivePage"), _controlsPage)
               && UEInterpreter.ToBool(_controlsPage.GetProp("bPolling")) ? _controlsPage.GetProp("SelectedButton") as UEObject : null;

        // A d-pad step in a GUI menu. An open combo list is modal: Up / Down move the cursor onto the previous / next item's row
        // (the value is not changed until A: a step through Interface Size would rescale the menu at every item), scrolling the
        // list by its scroll bar (WheelUp / WheelDown: MoveGripBy(1), the mouse wheel's path) past the shown rows; A clicks the row
        // (InternalListClick: SetIndex, OnChange, the list closes); Left / Right do nothing. Left / Right with the cursor on the
        // slider the d-pad put it on step that slider by its keyboard path (IK_Left / IK_Right: GUISlider.InternalOnKeyEvent ->
        // Adjust -> OnChange) and the cursor follows its thumb. Else the cursor moves onto a control (GuiNavStep).
        void GuiPadStep(UEObject ctl, IUE2GuiScript script, (UEObject Combo, UEObject List) open, UEObject slider, int dir,
            Func<int, InputAction, float, bool> cause)
        {
            if (open.List is not null)
            {
                if ((dir != 0 && dir != 2) || !_guiListPlaced) return;
                int count = UEValue.ToInt(open.List.GetProp("ItemCount"));
                int next = Math.Clamp(_guiListItem + (dir == 0 ? -1 : 1), 0, Math.Max(0, count - 1));
                if (next == _guiListItem) return;
                _guiListItem = next;
                GuiListShow(ctl, script, open.List, cause);
                return;
            }
            if (slider is not null)
            {
                UE2Gui.PadKey(slider, dir == 3 ? (byte)0x25 : (byte)0x27, script);
                var (sx, sy) = UE2Gui.PadSliderPoint(slider);
                GuiCursorTo(ctl, sx, sy, cause);
                return;
            }
            GuiNavStep(ctl, script, dir, cause);
        }

        // The slider the d-pad put the cursor on, while the cursor is still on it (a right-stick move off it ends that).
        UEObject PadSlider(UEObject ctl, IUE2GuiScript script)
        {
            if (_navTarget is not UEObject t || !UEInterpreter.ClassIsA(t.Class, "GUISlider")) return null;
            float cx = UEValue.AsFloat(ctl.GetProp("MouseX")), cy = UEValue.AsFloat(ctl.GetProp("MouseY"));
            return UE2Gui.PadInside(t, cx, cy) && UE2Gui.PadTargets(ctl, script).Exists(c => ReferenceEquals(c.C, t)) ? t : null;
        }

        // Once per poll in a menu: a combo list that opened gets the cursor on its selected item's row (the first item when none)
        // on the second poll that sees it open (the list takes its rows, ItemsPerPage / ItemHeight / ClientBounds, in its first
        // draw after ShowListBox); a list that closed (A picked, B, a click elsewhere) sends the cursor back onto the control that
        // opened it, if still a target, on the poll after the one that sees it closed.
        bool _guiListOpen, _guiListPlaced, _guiListBack;
        int _guiListItem;
        void GuiListPoll(UEObject ctl, IUE2GuiScript script, (UEObject Combo, UEObject List) open, Func<int, InputAction, float, bool> cause)
        {
            if (open.List is not null)
            {
                if (_guiListOpen && !_guiListPlaced)
                {
                    _guiListPlaced = true;
                    int index = UEValue.ToInt(open.List.GetProp("Index"));
                    _guiListItem = index >= 0 ? index : 0;
                    GuiListShow(ctl, script, open.List, cause);
                }
            }
            else if (_guiListBack && _navTarget is UEObject t)
            {
                var back = UE2Gui.PadTargets(ctl, script).Find(c => ReferenceEquals(c.C, t));
                if (back.C is not null) GuiCursorTo(ctl, back.X, back.Y, cause);
            }
            // the way back waits a poll too: the pick may have rescaled the page (Interface Size), whose Bounds the next draw sets
            _guiListBack = open.List is null && _guiListOpen;
            if (open.List is null) _guiListPlaced = false;
            _guiListOpen = open.List is not null;
        }

        // The list scrolled (its scroll bar's WheelUp / WheelDown, one item each) until item _guiListItem is a shown row, then
        // the cursor onto that row.
        void GuiListShow(UEObject ctl, IUE2GuiScript script, UEObject list, Func<int, InputAction, float, bool> cause)
        {
            for (int guard = 0; guard < 256 && list.GetProp("MyScrollBar") is UEObject sb; guard++)
            {
                int top = UEValue.ToInt(list.GetProp("Top")), per = UEValue.ToInt(list.GetProp("ItemsPerPage"));
                if (per <= 0 || (_guiListItem >= top && _guiListItem < top + per)) break;
                script.Event(sb, _guiListItem < top ? "WheelUp" : "WheelDown");
                if (UEValue.ToInt(list.GetProp("Top")) == top) break;
            }
            if (UE2Gui.PadListRow(list, _guiListItem) is var (x, y)) GuiCursorTo(ctl, x, y, cause);
        }

        // A d-pad step onto a control: the cursor onto a target (the nearest one when the last target is gone), moved by
        // MouseX / MouseY axis events of Delta = distance / MenuMouseSens; the direction is taken from the last target's centre
        // while the cursor is on it (a slider's cursor sits on its thumb), else from the cursor. A slider gets the cursor on
        // its thumb (PadSliderPoint), where its Left / Right steps show.
        void GuiNavStep(UEObject ctl, IUE2GuiScript script, int dir, Func<int, InputAction, float, bool> cause)
        {
            List<(UEObject C, float X, float Y)> found = UE2Gui.PadTargets(ctl, script);
            float cx = UEValue.AsFloat(ctl.GetProp("MouseX")), cy = UEValue.AsFloat(ctl.GetProp("MouseY"));
            int pick = -1;
            int last = _navTarget is null ? -1 : found.FindIndex(c => ReferenceEquals(c.C, _navTarget));
            if (last >= 0 && UE2Gui.PadInside(found[last].C, cx, cy)) (cx, cy) = (found[last].X, found[last].Y);
            if (last < 0)
            {
                float best = float.MaxValue;
                for (int i = 0; i < found.Count; i++)
                {
                    float dx = found[i].X - cx, dy = found[i].Y - cy, d = dx * dx + dy * dy;
                    if (d < best) { best = d; pick = i; }
                }
            }
            else pick = PickInDirection(found, cx, cy, dir);
            Log($"pad_nav dir={dir} targets={found.Count} pick={(pick < 0 ? "none" : found[pick].C.GetProp("Name"))}");
            if (pick < 0) return;
            _navTarget = found[pick].C;
            var (tx, ty) = UEInterpreter.ClassIsA(_navTarget.Class, "GUISlider") ? UE2Gui.PadSliderPoint(_navTarget) : (found[pick].X, found[pick].Y);
            GuiCursorTo(ctl, tx, ty, cause);
        }

        // The menu cursor to a GUI point, as a mouse moves it: the device's axis events (NativeKeyEvent: MouseX += Delta *
        // MenuMouseSens, MouseY -= Delta * MenuMouseSens, then LookUnderCursor there) and the OS cursor (Hp3PadCursor), which
        // the next frames read.
        void GuiCursorTo(UEObject ctl, float x, float y, Func<int, InputAction, float, bool> cause)
        {
            float sens = UEValue.AsFloat(ctl.GetProp("MenuMouseSens"));
            if (sens == 0f) return;
            float ax = (x - UEValue.AsFloat(ctl.GetProp("MouseX"))) / sens, ay = (UEValue.AsFloat(ctl.GetProp("MouseY")) - y) / sens;
            if (ax != 0f) cause(0xe4, InputAction.Axis, ax);
            if (ay != 0f) cause(0xe5, InputAction.Axis, ay);
            // ...and the move's end, as a mouse's last small delta: an axis event past JoyDeadZone is the GUI's press of that axis
            // with a key repeat (GUIController::NativeKeyEvent: RepeatKey / RepeatDelta, NativeTick repeats it after
            // ButtonRepeatDelay * 3); one inside it releases the repeat. Without it the d-pad's one jump repeated by itself
            // (the hover went to the neighbour, the next press and A from there; pad audit 2026-12-16).
            if (ax != 0f) cause(0xe4, InputAction.Axis, 0f);
            if (ay != 0f) cause(0xe5, InputAction.Axis, 0f);
            Hp3PadCursor?.Invoke(x, y);
        }
    }
}
