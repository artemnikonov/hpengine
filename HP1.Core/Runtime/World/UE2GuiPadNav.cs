// HP3 GAMEPAD IN THE GUI MENUS — IMPROVEMENT, NOT ORIGINAL (D-75 extended to HP3, author 2026-12-13; DECISIONS.md and
// audit/DEFERRED_DEBT_2026-10-04.md D-75 "HP3"). Read-only helpers for UEInput.Hp3Gamepad.cs: which GUI controller takes the
// keys now, and the controls a d-pad press may move the menu cursor to. Nothing here writes Core state; the cursor moves only
// through MouseX / MouseY axis events on the shipped path (UGUIController::NativeKeyEvent: MouseX += Delta * MenuMouseSens,
// MouseY -= Delta * MenuMouseSens, then LookUnderCursor).
using System;
using System.Collections.Generic;
using UELib.Core;

namespace HP1.UEScript
{
    public static partial class UE2Gui
    {
        // The controller MasterProcessKeyEvent hands every key to (a GlobalInteractions GUIController with bNativeEvents and
        // bActive): while one is there a menu takes the keys (its NativeKeyEvent answers 1 for every key), else the bindings do.
        public static UEObject ActiveController(UEObject master)
        {
            if (master?.GetProp("GlobalInteractions") is not List<object> g) return null;
            foreach (object o in g)
                if (o is UEObject it && UEInterpreter.ClassIsA(it.Class, "GUIController") && B(it, "bNativeEvents") && B(it, "bActive"))
                    return it;
            return null;
        }

        // The d-pad's targets on the controller's ActivePage, centres in the cursor's space (Bounds, as the hit test reads them):
        // a shown component that takes a click — bVisible, bAcceptsInput, not MSAT_Disabled (4), its OnClick or OnMousePressed
        // delegate bound (UGUIComponent::MouseReleased calls OnClick, GUIButton and the input page's key buttons bind it;
        // UGUIComponent::MousePressed calls OnMousePressed, the only handler of the Load / New Game pages' save slots,
        // HPPageLoadGame.InitComponent: btnGame0..5Mask.OnMousePressed = GameButtonOnPressed) — and that the click's own hit
        // test reaches at its centre (UnderCursor of the page, the body LookUnderCursor uses), so covered and pass-through
        // controls drop out. Tree order (the page's Controls, depth first).
        public static List<(UEObject C, float X, float Y)> PadTargets(UEObject ctl, IUE2GuiScript script)
            => PadWalk(ctl, script, c => DelegateBound(c, "__OnClick__Delegate") || DelegateBound(c, "__OnMousePressed__Delegate"));

        // A check's aid (tools/hp3/pad_menu_check.py, read only): the same walk with every mouse handler a component may bind
        // (OnClick, OnMousePressed, OnMouseRelease, OnDblClick), so a control the d-pad cannot reach shows as one missing
        // from PadTargets.
        public static List<(UEObject C, float X, float Y)> PadMouseControls(UEObject ctl, IUE2GuiScript script)
            => PadWalk(ctl, script, c => DelegateBound(c, "__OnClick__Delegate") || DelegateBound(c, "__OnMousePressed__Delegate")
                || DelegateBound(c, "__OnMouseRelease__Delegate") || DelegateBound(c, "__OnDblClick__Delegate"));

        static List<(UEObject C, float X, float Y)> PadWalk(UEObject ctl, IUE2GuiScript script, Func<UEObject, bool> handles)
        {
            var found = new List<(UEObject, float, float)>();
            if (ctl is null || O(ctl, "ActivePage") is not UEObject page) return found;
            void Walk(UEObject c, int depth)
            {
                if (c is null || depth > 32) return;
                if (B(c, "bVisible") && B(c, "bAcceptsInput") && Byte(c, "MenuState") != 4 && handles(c))
                {
                    float l = UEValue.AsFloat(Elem(c, "Bounds", 0)), t = UEValue.AsFloat(Elem(c, "Bounds", 1));
                    float r = UEValue.AsFloat(Elem(c, "Bounds", 2)), b = UEValue.AsFloat(Elem(c, "Bounds", 3));
                    float x = (l + r) / 2f, y = (t + b) / 2f;
                    if (r > l && b > t && ReferenceEquals(UnderCursor(page, x, y, script), c)) found.Add((c, x, y));
                }
                if (c.GetProp("Controls") is List<object> kids)
                    foreach (object k in kids) Walk(k as UEObject, depth + 1);
            }
            Walk(page, 0);
            return found;
        }

        // The combo box on the active page whose list is open (GUIComboBox.ShowListBox: MyListBox shown, List focused), and its
        // list; none: (null, null). While it is open the pad treats it as modal (UEInput.Hp3Gamepad.cs).
        public static (UEObject Combo, UEObject List) PadOpenList(UEObject ctl)
        {
            (UEObject, UEObject) hit = default;
            void Walk(UEObject c, int depth)
            {
                if (c is null || depth > 32 || hit.Item1 is not null || !B(c, "bVisible")) return;
                if (UEInterpreter.ClassIsA(c.Class, "GUIComboBox") && O(c, "MyListBox") is UEObject lb && B(lb, "bVisible")
                    && O(c, "List") is UEObject list) { hit = (c, list); return; }
                if (c.GetProp("Controls") is List<object> kids)
                    foreach (object k in kids) Walk(k as UEObject, depth + 1);
            }
            if (ctl is not null && O(ctl, "ActivePage") is UEObject page) Walk(page, 0);
            return hit;
        }

        // A slider's point for its current Value: the cursor x a click maps back to it (GUISlider.InternalCapturedMouseMove:
        // Perc = (MouseX - ActualLeft()) / ActualWidth(), Value = (MaxValue - MinValue) * Perc + MinValue, int() for
        // bIntSlider), +0.5 so the int slider's truncation keeps the value, inside Bounds (the hit test misses the right edge); y the vertical centre.
        public static (float X, float Y) PadSliderPoint(UEObject s)
        {
            float min = UEValue.AsFloat(s.GetProp("MinValue")), max = UEValue.AsFloat(s.GetProp("MaxValue")), v = UEValue.AsFloat(s.GetProp("Value"));
            float perc = max > min ? Math.Clamp((v - min) / (max - min), 0f, 1f) : 0f;
            float x = ActualLeft(s).ToFloat() + ActualWidth(s).ToFloat() * perc + 0.5f;
            float l = UEValue.AsFloat(Elem(s, "Bounds", 0)), r = UEValue.AsFloat(Elem(s, "Bounds", 2));
            return (Math.Clamp(x, l, Math.Max(l, r - 1f)), (UEValue.AsFloat(Elem(s, "Bounds", 1)) + UEValue.AsFloat(Elem(s, "Bounds", 3))) / 2f);
        }

        // The centre of a shown list's row of item `item` (GUIVertList.InternalOnClick: row = int(MouseY - ClientBounds[1]),
        // item = Top + row / ItemHeight, so a click there picks that item); null while the list has no drawn rows (ItemsPerPage 0)
        // or the item is out of view.
        public static (float X, float Y)? PadListRow(UEObject list, int item)
        {
            int per = UEValue.ToInt(list.GetProp("ItemsPerPage")), h = UEValue.ToInt(list.GetProp("ItemHeight"));
            int row = item - UEValue.ToInt(list.GetProp("Top"));
            if (per <= 0 || h <= 0 || row < 0 || row >= per) return null;
            float l = UEValue.AsFloat(Elem(list, "ClientBounds", 0)), t = UEValue.AsFloat(Elem(list, "ClientBounds", 1));
            float r = UEValue.AsFloat(Elem(list, "ClientBounds", 2));
            return ((l + r) / 2f, t + row * h + h / 2f);
        }

        // The cursor's point is inside the control's Bounds.
        public static bool PadInside(UEObject c, float x, float y)
            => x >= UEValue.AsFloat(Elem(c, "Bounds", 0)) && x <= UEValue.AsFloat(Elem(c, "Bounds", 2))
               && y >= UEValue.AsFloat(Elem(c, "Bounds", 1)) && y <= UEValue.AsFloat(Elem(c, "Bounds", 3));

        // A key the control's own keyboard path takes (GUIComponent::NativeKeyEvent's OnKeyEvent(Key, IST_Press, 0), the call a
        // focused control gets): IK_Left / IK_Right step a GUISlider (InternalOnKeyEvent -> Adjust -> OnChange).
        public static bool PadKey(UEObject c, byte key, IUE2GuiScript script)
            => DelegateBound(c, "__OnKeyEvent__Delegate") && UEValue.ToBool(script.Delegate(c, "OnKeyEvent", new object[] { key, (byte)1, 0f }));
    }
}
