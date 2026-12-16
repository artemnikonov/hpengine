// HP3 (UE2) GUI drawing, the composite controls of the option / list pages: UGUIMenuOption, UGUIComboBox, UGUIListBoxBase,
// UGUIVertList, UGUIVertScrollBar PreDraw (they lay out their children through SetDims / Win* writes) and the GUIEditBox /
// GUISlider Draw bodies, with UGUIStyles::TextSize. Source: HP3 GUI.dll disassembly (ru_ea, the same image as EN) with the
// decompile; x87 at 53-bit precision: Actual* results stay unrounded in st0 where the body does not fstp them.
using System;
using System.Collections.Generic;
using HP1.Core;
using UELib.Core;

namespace HP1.UEScript
{
    public static partial class UE2Gui
    {
        static float R53(X87Ext v) => X87Ext.Round53(v).ToFloat();
        static X87Ext Fx(float v) => X87Ext.From(v);
        static float Add(float a, float b) => R53(Fx(a) + Fx(b));
        static float Sub(float a, float b) => R53(Fx(a) - Fx(b));

        // Core ?appFloor@@YAHM@Z [HP3 Core 0x10118c70]: _ftol(floor((double)f)).
        static int AppFloor(float f) => HP1.UEScript.Render.UE2Math.Ftol(Math.Floor((double)f));

        static UEObject Child(UEObject c, string field)
            => O(c, field) ?? throw new NotSupportedException($"GUI {c.Class?.Name}.{field} is None: the original calls through it (access violation)");

        // vtable +0xb0: WinWidth = a1, WinHeight = a2, WinLeft = a3, WinTop = a4 (no GUI.dll class overrides it).
        // Original: GUI.dll ?SetDims@UGUIComponent@@UAEXMMMM@Z [HP3 thunk 0x10002045, body 0x10017690]
        static void SetDims(UEObject c, float width, float height, float left, float top)
        {
            SetF(c, "WinWidth", width); SetF(c, "WinHeight", height); SetF(c, "WinLeft", left); SetF(c, "WinTop", top);
        }

        // fcomp 1.0; `test ah, 0x41; jp`: the value is copied when above 1.0 or unordered, else scaled (Absolute's test).
        static float ScaledOrCopied(float v, Func<X87Ext> extent) => Absolute(v) ? v : R53(extent() * Fx(v));

        // MyLabel / MyComponent (+0x230 / +0x234, both set) laid out in the option's box. bVerticalLayout: the label on top
        // (WinHeight = CaptionWidth, scaled by the height when <= 1), the component below, both the full width; else side by
        // side: the label's width from CaptionWidth (scaled by the width when <= 1), the component the rest (bSquare: its
        // height), bFlipped swaps the sides, ComponentJustification != 0 puts the component at the far edge, and
        // ComponentWidth >= 0 scales the component's width at the end.
        // Original: GUI.dll ?PreDraw@UGUIMenuOption@@UAEXPAVUCanvas@@@Z [HP3 thunk 0x100019c4, body 0x1001f050]
        static void MenuOptionPreDraw(UEObject c, UE2GuiCanvas cv, IUE2GuiScript script)
        {
            MultiPreDraw(c, cv, script);
            if (O(c, "MyLabel") is not { } lab || O(c, "MyComponent") is not { } comp) return;
            float cw = F(c, "CaptionWidth");
            if (B(c, "bVerticalLayout"))
            {
                SetF(lab, "WinHeight", ScaledOrCopied(cw, () => ActualHeight(c)));
                SetF(lab, "WinTop", ActualTop(c).ToFloat());
                SetF(lab, "WinLeft", ActualLeft(c).ToFloat());
                SetF(lab, "WinWidth", ActualWidth(c).ToFloat());
                SetF(comp, "WinHeight", Sub(ActualHeight(c).ToFloat(), F(lab, "WinHeight")));
                SetF(comp, "WinTop", Add(ActualTop(c).ToFloat(), F(lab, "WinHeight")));
                SetF(comp, "WinLeft", F(lab, "WinLeft"));
                SetF(comp, "WinWidth", F(lab, "WinWidth"));
                return;
            }
            SetF(lab, "WinWidth", ScaledOrCopied(cw, () => ActualWidth(c)));
            SetF(lab, "WinHeight", ActualHeight(c).ToFloat());
            SetF(lab, "WinTop", ActualTop(c).ToFloat());
            SetF(comp, "WinHeight", ActualHeight(c).ToFloat());
            if (!B(c, "bSquare")) SetF(comp, "WinWidth", Sub(ActualWidth(c).ToFloat(), F(lab, "WinWidth")));
            else SetF(comp, "WinWidth", F(comp, "WinHeight"));
            SetF(comp, "WinTop", ActualTop(c).ToFloat());
            bool farEdge = Byte(c, "ComponentJustification") != 0;
            if (B(c, "bFlipped"))
            {
                SetF(lab, "WinLeft", Add(ActualLeft(c).ToFloat(), F(comp, "WinWidth")));
                if (!farEdge) SetF(comp, "WinLeft", ActualLeft(c).ToFloat());
                else SetF(comp, "WinLeft", Sub(F(lab, "WinLeft"), F(comp, "WinWidth")));
            }
            else
            {
                SetF(lab, "WinLeft", ActualLeft(c).ToFloat());
                if (!farEdge) SetF(comp, "WinLeft", Add(ActualLeft(c).ToFloat(), F(lab, "WinWidth")));
                else
                {
                    float l = ActualLeft(c).ToFloat(), w = ActualWidth(c).ToFloat();
                    SetF(comp, "WinLeft", R53(X87Ext.Round53(Fx(w) + Fx(l)) - Fx(F(comp, "WinWidth"))));
                }
            }
            // fcomp 0.0; `test ah, 1; jne`: below zero or unordered leaves the width
            float cmpw = F(c, "ComponentWidth");
            if ((X87Ext.Fcom(Fx(cmpw), Fx(0f)) & X87Ext.C0) != 0) return;
            SetF(comp, "WinWidth", R53(Fx(F(comp, "WinWidth")) * Fx(cmpw)));
        }

        // Visible: Edit (+0x1f0) the box less a square at the right, MyShowListBtn (+0x1f4) that square (the first
        // ActualHeight as its width), and with a List (+0x1fc) of min(ItemCount, MaxVisibleItems) rows (negative: 8; none:
        // stop) and a list Style, MyListBox (+0x1f8) below the box, rows * ItemHeight + the style's BorderOffsets[2] +
        // BorderOffsets[0] high, moved above the box when its bottom passes the canvas's ClipY.
        // Original: GUI.dll ?PreDraw@UGUIComboBox@@UAEXPAVUCanvas@@@Z [HP3 thunk 0x10001f28, body 0x1001e1d0]
        static void ComboBoxPreDraw(UEObject c, UE2GuiCanvas cv, IUE2GuiScript script)
        {
            MultiPreDraw(c, cv, script);
            if (!B(c, "bVisible")) return;
            float w1 = ActualWidth(c).ToFloat(), h1 = ActualHeight(c).ToFloat(), t = ActualTop(c).ToFloat(), l = ActualLeft(c).ToFloat();
            float h2 = ActualHeight(c).ToFloat();
            UEObject edit = Child(c, "Edit");
            SetDims(edit, Sub(w1, h1), h2, l, t);
            float t2 = ActualTop(c).ToFloat(), l2 = ActualLeft(c).ToFloat(), ew = ActualWidth(edit).ToFloat(), h3 = ActualHeight(c).ToFloat();
            SetDims(Child(c, "MyShowListBtn"), h1, h3, Add(ew, l2), t2);
            if (O(c, "List") is not { } list) return;
            int n = I(list, "ItemCount"), max = I(c, "MaxVisibleItems");
            if (n > max) n = max;
            if (n < 0) n = 8;
            else if (n == 0) return;
            if (O(list, "Style") is not { } st) return;
            int B4(int i) => Elem(st, "BorderOffsets", i) is { } v ? Convert.ToInt32(v) : 0;
            int height = unchecked(I(list, "ItemHeight") * n + B4(2) + B4(0));
            float t3 = ActualTop(c).ToFloat();
            int y = Ftol(X87Ext.Round53(ActualHeight(c) + Fx(t3)));
            float clipY = UEValue.AsFloat(cv.Canvas.GetProp("ClipY"));
            if ((X87Ext.Fcom(X87Ext.From(unchecked(y + height)), Fx(clipY)) & (X87Ext.C0 | X87Ext.C3)) == 0)
            {
                float t4 = ActualTop(c).ToFloat();
                y = Ftol(X87Ext.Round53(X87Ext.Round53(Fx(t4) - X87Ext.From(height)) - Fx(1.0f)));
            }
            float l5 = ActualLeft(c).ToFloat(), w5 = ActualWidth(c).ToFloat();
            SetDims(Child(c, "MyListBox"), w5, height, l5, y);
        }

        // Visible: MyScrollBar (+0x1f0) shown (event SetVisibility) when the list (+0x1f4, CastChecked<UGUIListBase>) has
        // more items than ItemsPerPage > 0, else hidden; MyList the box less the bar's width (0 while hidden), the bar at
        // the list's right edge.
        // Original: GUI.dll ?PreDraw@UGUIListBoxBase@@UAEXPAVUCanvas@@@Z [HP3 thunk 0x10001389, body 0x10024210]
        static void ListBoxBasePreDraw(UEObject c, UE2GuiCanvas cv, IUE2GuiScript script)
        {
            MultiPreDraw(c, cv, script);
            if (!B(c, "bVisible")) return;
            UEObject list = Child(c, "MyList");
            if (!IsA(list, "GUIListBase")) throw new NotSupportedException($"GUI CastChecked<UGUIListBase>({list.Class?.Name}): the original's fatal error");
            int ipp = I(list, "ItemsPerPage");
            UEObject bar = O(c, "MyScrollBar");
            script.Event(bar ?? throw new NotSupportedException("GUIListBoxBase.MyScrollBar is None: the original calls through it"),
                "SetVisibility", ipp > 0 && I(list, "ItemCount") > ipp);
            float bw = B(bar, "bVisible") ? ActualWidth(bar).ToFloat() : 0f;
            float t = ActualTop(c).ToFloat(), l = ActualLeft(c).ToFloat(), h = ActualHeight(c).ToFloat(), w = ActualWidth(c).ToFloat();
            SetDims(list, Sub(w, bw), h, l, t);
            float t2 = ActualTop(c).ToFloat(), l2 = ActualLeft(c).ToFloat(), lw = ActualWidth(list).ToFloat(), h2 = ActualHeight(c).ToFloat();
            float sw = ActualWidth(bar).ToFloat();
            SetDims(bar, sw, h2, Add(lw, l2), t2);
        }

        static bool IsA(UEObject o, string className)
        {
            for (UClass c = o?.Class; c != null; c = UEClassRegistry.Shared?.CanonicalSuper(c))
                if (string.Equals(c.Name, className, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        // Visible with a Style: UGUIComponent::PreDraw, then Canvas.Font = the style's Fonts[MenuState].GetFont(Canvas,
        // Canvas.SizeX); with a font, ItemHeight = the height of "WQ,2" and ItemsPerPage = appFloor((ClientBounds[3] -
        // ClientBounds[1]) / ItemHeight).
        // Original: GUI.dll ?PreDraw@UGUIVertList@@UAEXPAVUCanvas@@@Z [HP3 thunk 0x100019e7, body 0x1001d830]
        static void VertListPreDraw(UEObject c, UE2GuiCanvas cv, IUE2GuiScript script)
        {
            if (!B(c, "bVisible") || O(c, "Style") is not { } st) return;
            ComponentPreDraw(c, cv, script);
            UEObject k = cv.Canvas;
            object font = script.Event(StyleFont(st, Byte(c, "MenuState")), "GetFont", k, I(k, "SizeX"));
            k.SetProp("Font", font);
            if (font is null) return;
            var (_, yl) = cv.ClippedStrLen(font, 1f, 1f, "WQ,2");
            c.SetProp("ItemHeight", yl);
            float cb3 = UEValue.AsFloat(Elem(c, "ClientBounds", 3)), cb1 = UEValue.AsFloat(Elem(c, "ClientBounds", 1));
            c.SetProp("ItemsPerPage", AppFloor(R53(X87Ext.Div53(X87Ext.Round53(Fx(cb3) - Fx(cb1)), X87Ext.From(yl)))));
        }

        // Visible with a Style, and items (ItemCount) or bVisibleWhenEmpty: the style's box over the component (Style.Draw
        // with MenuState); bHotTrack and the controller's mouse moved (HasMouseMoved) over the list (PerformHitTest, vtable
        // +0x74, at the truncated mouse point): Index = Top + appFloor((MouseY - ClientBounds[1]) / ItemHeight). Then for each
        // of ItemsPerPage rows from the int y = _ftol(ClientBounds[1]) (+ItemHeight per row, the MenuState saved before and
        // restored after the row) whose item Top + row < ItemCount: a bound OnDrawItem delegate (object set, not pending
        // kill) draws it alone (Canvas, item, ClientBounds[0], y, ClientBounds[2] - ClientBounds[0], ItemHeight, item ==
        // Index); otherwise the selected row (item == Index) gets, while MenuState is 2 or 3, the highlight (no
        // SelectedImage: DrawTile of Controller.DefaultPens[0] over the row, UV 0,0 32x32, SelectedBKColor.Plane(), zero
        // fog; else DrawColor = SelectedBKColor and DrawTileStretched of SelectedImage) and MenuState 3; an unselected row
        // at MenuState 3 is drawn at 2; then DrawItem (vtable +0xc8) of the row's box.
        // Original: GUI.dll ?Draw@UGUIVertList@@UAEXPAVUCanvas@@@Z [HP3 thunk 0x1000107d, body 0x1001d970]
        // Original: GUI.dll ?HasMouseMoved@UGUIController@@QAEHXZ [HP3 thunk 0x1000168b, body 0x10016f50]
        static void VertListDraw(UEObject c, UE2GuiCanvas cv, IUE2GuiScript script)
        {
            if (!B(c, "bVisible") || O(c, "Style") is not { } st) return;
            if (I(c, "ItemCount") == 0 && !B(c, "bVisibleWhenEmpty")) return;
            float h = ActualHeight(c).ToFloat(), w = ActualWidth(c).ToFloat(), t = ActualTop(c).ToFloat(), l = ActualLeft(c).ToFloat();
            StyleDraw(st, cv, script, Byte(c, "MenuState"), l, t, w, h);
            float Cb(int i) => UEValue.AsFloat(Elem(c, "ClientBounds", i));
            int y = Ftol(Fx(Cb(1)));
            if (B(c, "bHotTrack"))
            {
                UEObject gc = Child(c, "Controller");
                float mx = F(gc, "MouseX"), my = F(gc, "MouseY");
                // fcomp; `test ah, 0x44; jp`: not equal or unordered is a move
                bool moved = !(mx == F(gc, "LastMouseX")) || !(my == F(gc, "LastMouseY"));
                if (moved && PerformHitTest(c, Ftol(Fx(mx)), Ftol(Fx(my)), script))
                    c.SetProp("Index", I(c, "Top") + AppFloor(R53(X87Ext.Div53(X87Ext.Round53(Fx(F(gc, "MouseY")) - Fx(Cb(1))), X87Ext.From(I(c, "ItemHeight"))))));
            }
            for (int row = 0; row < I(c, "ItemsPerPage"); row++)
            {
                byte saved = Byte(c, "MenuState");
                int item = I(c, "Top") + row;
                if (item < I(c, "ItemCount"))
                {
                    bool selected = item == I(c, "Index");
                    float rowW = Sub(Cb(2), Cb(0)), rowH = I(c, "ItemHeight");
                    if (DelegateBound(c, "__OnDrawItem__Delegate"))
                        script.Delegate(c, "OnDrawItem", cv.Canvas, item, Cb(0), (float)y, rowW, rowH, selected);
                    else
                    {
                        if (selected)
                        {
                            byte ms = Byte(c, "MenuState");
                            if (ms == 2 || ms == 3)
                            {
                                if (c.GetProp("SelectedImage") is not { } img)
                                {
                                    UEObject pen = Elem(Child(c, "Controller"), "DefaultPens", 0) as UEObject;
                                    cv.DrawTile(pen, Cb(0), y, rowW, rowH, 0f, 0f, 32f, 32f, 0f, ColorPlane(ColorBits(c, "SelectedBKColor")), new UEPlane(0f, 0f, 0f, 0f));
                                }
                                else
                                {
                                    SetColor(cv.Canvas, "DrawColor", ColorBits(c, "SelectedBKColor"));
                                    cv.DrawTileStretched(img, Cb(0), y, Sub(Cb(2), Cb(0)), I(c, "ItemHeight"));
                                }
                            }
                            c.SetProp("MenuState", (byte)3);
                        }
                        else if (Byte(c, "MenuState") == 3) c.SetProp("MenuState", (byte)2);
                        DrawItem(c, cv, script, item, Cb(0), y, Sub(Cb(2), Cb(0)), I(c, "ItemHeight"));
                    }
                }
                y += I(c, "ItemHeight");
                c.SetProp("MenuState", saved);
            }
        }

        // vtable +0xc8: GUIListBase / GUIVertList draw nothing [HP3 thunk 0x10001cf8 -> 0x10007590, ret 0x18]; GUIList draws
        // Elements(Item).Item by the style at MenuState with TextAlign (Elements read unchecked).
        // Original: GUI.dll ?DrawItem@UGUIList@@UAEXPAVUCanvas@@HMMMM@Z [HP3 thunk 0x100021df, body 0x10024440]
        static void DrawItem(UEObject c, UE2GuiCanvas cv, IUE2GuiScript script, int item, float x, float y, float w, float h)
        {
            switch (NativeClassOf(c))
            {
                case "GUIVertList": case "GUIListBase": return;
                case "GUIList":
                    var elems = c.GetProp("Elements") as List<object>;
                    if (elems is null || item < 0 || item >= elems.Count)
                        throw new NotSupportedException($"UGUIList::DrawItem: Elements({item}) outside {elems?.Count ?? 0} (read unchecked in the original)");
                    StyleDrawText(O(c, "Style"), cv, script, Byte(c, "MenuState"), x, y, w, h, Byte(c, "TextAlign"), Str((UEObject)elems[item], "item"));
                    return;
                default: throw new NotSupportedException($"GUI DrawItem of {NativeClassOf(c)} ({c.Class?.Name}) is not ported");
            }
        }

        static UEObject StyleFont(UEObject style, byte menuState)
            => Elem(style, "Fonts", menuState) as UEObject
               ?? throw new NotSupportedException($"GUI: the style {style.Class?.Name} has no font for MenuState {menuState} (the original calls GetFont on None)");

        // Visible with a List (+0x1f0) holding items: MyScrollZone (+0x1f4) between the two square buttons, MyUpButton
        // (+0x1f8) at the top, MyDownButton (+0x1fc) at the bottom; GripHeight = ItemsPerPage / ItemCount of the zone's
        // height (at least 12), MyGripButton (+0x200) at appFloor((zone height - GripHeight) * GripTop) below the zone's top.
        // Original: GUI.dll ?PreDraw@UGUIVertScrollBar@@UAEXPAVUCanvas@@@Z [HP3 thunk 0x10001726, body 0x1001d290]
        static void VertScrollBarPreDraw(UEObject c, UE2GuiCanvas cv, IUE2GuiScript script)
        {
            MultiPreDraw(c, cv, script);
            if (!B(c, "bVisible") || O(c, "MyList") is not { } list || I(list, "ItemCount") == 0) return;
            float w = ActualWidth(c).ToFloat(), h = ActualHeight(c).ToFloat(), t = ActualTop(c).ToFloat(), l = ActualLeft(c).ToFloat();
            UEObject zone = Child(c, "MyScrollZone");
            SetDims(zone, w, R53(Fx(h) - X87Ext.Round53(Fx(w) + Fx(w))), l, Add(t, w));
            float t2 = ActualTop(c).ToFloat(), l2 = ActualLeft(c).ToFloat();
            SetDims(Child(c, "MyUpButton"), w, w, l2, t2);
            float t3 = ActualTop(c).ToFloat(), l3 = ActualLeft(c).ToFloat();
            SetDims(Child(c, "MyDownButton"), w, w, l3, R53(X87Ext.Round53(Fx(t3) + Fx(h)) - Fx(w)));
            X87Ext zh = ActualHeight(zone);
            X87Ext gh = X87Ext.Round53(X87Ext.Div53(X87Ext.From(I(list, "ItemsPerPage")), X87Ext.From(I(list, "ItemCount"))) * zh);
            SetF(c, "GripHeight", gh.ToFloat());
            // fcomp 12.0; `test ah, 5; jp` keeps the value unless below 12 (unordered keeps it)
            if ((X87Ext.Fcom(gh, Fx(12f)) & (X87Ext.C0 | X87Ext.C2)) == X87Ext.C0) SetF(c, "GripHeight", 12f);
            float d = R53(zh - Fx(F(c, "GripHeight")));
            float zt = ActualTop(zone).ToFloat();
            int fl = AppFloor(R53(Fx(d) * Fx(F(c, "GripTop"))));
            float y = R53(X87Ext.From(fl) + Fx(zt));
            float l4 = ActualLeft(c).ToFloat();
            SetDims(Child(c, "MyGripButton"), w, F(c, "GripHeight"), l4, y);
        }

        // Canvas.Font = Fonts[MenuState].GetFont(Canvas, Canvas.SizeX); without a font nothing is measured (XL / YL kept);
        // an empty text measures "W" and returns XL 0.
        // Original: GUI.dll ?TextSize@UGUIStyles@@QAEXPAVUCanvas@@EPBGAAH2@Z [HP3 thunk 0x10002211, body 0x1001a240]
        public static bool StyleTextSize(UEObject style, UE2GuiCanvas cv, IUE2GuiScript script, byte menuState, string text, ref int xl, ref int yl)
        {
            UEObject k = cv.Canvas;
            object font = script.Event(StyleFont(style, menuState), "GetFont", k, I(k, "SizeX"));
            k.SetProp("Font", font);
            if (font is null) return false;
            if (text.Length == 0) { (_, yl) = cv.ClippedStrLen(font, 1f, 1f, "W"); xl = 0; return true; }
            (xl, yl) = cv.ClippedStrLen(font, 1f, 1f, text);
            return true;
        }

        // Visible with a Style and a range (MinValue or MaxValue not 0): the component, the bar (style, MSAT_Blurry) inset by
        // half of 2.5% of the canvas width, the button (ButtonStyle, else Style; MenuState) at Value's place, and with a
        // CaptionStyle the OnDrawCaption text centred under the slider, one "WQ," line high.
        // Original: GUI.dll ?Draw@UGUISlider@@UAEXPAVUCanvas@@@Z [HP3 thunk 0x10001d4d, body 0x100247d0]
        static void SliderDraw(UEObject c, UE2GuiCanvas cv, IUE2GuiScript script)
        {
            if (O(c, "Style") is not { } st || !B(c, "bVisible")) return;
            float min = F(c, "MinValue"), max = F(c, "MaxValue");
            // fcomp 0.0; `test ah, 0x44; jp`: not equal (or unordered) draws
            static bool Zero(float v) => (X87Ext.Fcom(Fx(v), Fx(0f)) & (X87Ext.C3 | X87Ext.C2)) == X87Ext.C3;
            if (Zero(min) && Zero(max)) return;
            ComponentDraw(c, cv, script);
            UEObject k = cv.Canvas;
            float g = R53(X87Ext.From(I(k, "SizeX")) * Fx(BitConverter.UInt32BitsToSingle(0x3ccccccd)));   // 0.025f [0x100366e4]
            float h1 = ActualHeight(c).ToFloat(), w1 = ActualWidth(c).ToFloat(), t1 = ActualTop(c).ToFloat(), h2 = ActualHeight(c).ToFloat(), l1 = ActualLeft(c).ToFloat();
            float hg = R53(Fx(g) * Fx(0.5f));
            StyleDraw(st, cv, script, 0, Add(hg, l1), R53(X87Ext.Round53(Fx(h2) * Fx(0.25f)) + Fx(t1)), Sub(w1, g), R53(Fx(h1) * Fx(0.5f)));
            float l2 = ActualLeft(c).ToFloat(), w2 = ActualWidth(c).ToFloat();
            X87Ext q = X87Ext.Div53(X87Ext.Round53(Fx(F(c, "Value")) - Fx(min)), X87Ext.Round53(Fx(max) - Fx(min)));
            X87Ext x = X87Ext.Round53(X87Ext.Round53(Fx(w2) - Fx(g)) * q);
            x = X87Ext.Round53(x + Fx(hg)); x = X87Ext.Round53(x + Fx(l2));
            float bx = R53(x - Fx(hg));
            float t3 = ActualTop(c).ToFloat(), h3 = ActualHeight(c).ToFloat();
            StyleDraw(O(c, "ButtonStyle") ?? st, cv, script, Byte(c, "MenuState"), bx, t3, g, h3);
            if (O(c, "CaptionStyle") is not { } cs) return;
            int xl = 0, yl = 0;
            if (!StyleTextSize(cs, cv, script, 0, "WQ,", ref xl, ref yl))
                throw new NotSupportedException("GUISlider::Draw: the caption style has no font (the original draws with an unset line height)");
            string caption = script.Delegate(c, "OnDrawCaption") as string ?? "";
            float w4 = ActualWidth(c).ToFloat(), l4 = ActualLeft(c).ToFloat();
            StyleDrawText(cs, cv, script, 0, l4, Add(h3, t3), w4, yl, 1, caption);
        }

        // Visible with a Style: the button, UpdateBounds, the text (bMaskText: '#' for every character) scrolled so the
        // caret's prefix fits the client width (FirstVis, recomputed when the length or the caret moved; bReadOnly: from
        // the start); focused and editable: a 3-pixel caret tile (DefaultPens[0], white at alpha CursorFade; bAllSelected:
        // the selected prefix at alpha CursorFade / 2); the text drawn by the style clipped to the client box (ClipX /
        // ClipY restored after).
        // Original: GUI.dll ?Draw@UGUIEditBox@@UAEXPAVUCanvas@@@Z [HP3 thunk 0x100012f8, body 0x10023bb0]
        static void EditBoxDraw(UEObject c, UE2GuiCanvas cv, IUE2GuiScript script)
        {
            if (!B(c, "bVisible") || O(c, "Style") is not { } st) return;
            ButtonDraw(c, cv, script);
            UpdateBounds(c);
            string t = Str(c, "TextStr");
            if (B(c, "bMaskText") && t.Length > 0) t = new string('#', t.Length);
            UEObject k = cv.Canvas;
            int oldClipX = Ftol(Fx(UEValue.AsFloat(k.GetProp("ClipX")))), oldClipY = Ftol(Fx(UEValue.AsFloat(k.GetProp("ClipY"))));
            byte ms = Byte(c, "MenuState");
            SetColor(k, "DrawColor", ColorBitsOf(Elem(st, "FontColors", ms)));
            float Cb(int i) => UEValue.AsFloat(Elem(c, "ClientBounds", i));
            float Bd(int i) => UEValue.AsFloat(Elem(c, "Bounds", i));
            int width = Ftol(X87Ext.Round53(Fx(Cb(2)) - Fx(Cb(0))));
            // FString::Mid [HP3 Core ?Mid@FString@@QBE?AV1@HH@Z 0x101139d0]: the same unsigned clamps as UENativesCore.ShippedMid
            int len = t.Length, caret = I(c, "CaretPos");
            int xl = 0, yl = 0;
            if (len != I(c, "LastLength") || caret != I(c, "LastCaret"))
            {
                int first = I(c, "FirstVis");
                if (caret > first)
                {
                    while (true)
                    {
                        string vis = UENativesCore.ShippedMid(t, first, caret - first);
                        if (!StyleTextSize(st, cv, script, ms, vis, ref xl, ref yl))
                            throw new NotSupportedException("GUIEditBox::Draw: the style has no font (the original compares an unset width)");
                        if (xl <= width || first >= len) break;
                        c.SetProp("FirstVis", ++first);
                    }
                }
                else c.SetProp("FirstVis", caret - 1 > 0 ? caret - 1 : 0);
            }
            c.SetProp("LastLength", len);
            if (B(c, "bReadOnly")) c.SetProp("FirstVis", 0);
            int fv = I(c, "FirstVis");
            string shown = UENativesCore.ShippedMid(t, fv, len - fv);
            if (!B(c, "bReadOnly") && B(c, "bHasFocus"))
            {
                object font = k.GetProp("Font");
                if (fv == caret || shown.Length == 0)
                {
                    (_, yl) = cv.ClippedStrLen(font, 1f, 1f, "W");
                    xl = 0;
                    c.SetProp("bAllSelected", false);
                }
                else (xl, yl) = cv.ClippedStrLen(font, 1f, 1f, UENativesCore.ShippedMid(shown, 0, caret - fv));
                float top = ActualTop(c).ToFloat();
                X87Ext yy = X87Ext.Round53(X87Ext.Round53(ActualHeight(c) * Fx(0.5f)) + Fx(top));
                float y = R53(yy - X87Ext.From(yl / 2));
                k.SetProp("Style", (byte)5);
                UEObject pen = Elem(Child(c, "Controller"), "DefaultPens", 0) as UEObject;
                float fade = F(Child(c, "Controller"), "CursorFade");
                UEPlane zero = new(0f, 0f, 0f, 0f);
                if (B(c, "bAllSelected"))
                {
                    uint a = (uint)Ftol(X87Ext.Round53(Fx(fade) * Fx(0.5f))) & 0xff;
                    cv.DrawTile(pen, Cb(0), y, xl, yl, 0f, 0f, 3f, 1f, 0f, ColorPlane(a << 24 | 0xffffffu), zero);
                }
                else
                {
                    uint a = (uint)Ftol(Fx(fade)) & 0xff;
                    cv.DrawTile(pen, R53(X87Ext.From(xl) + Fx(Cb(0))), y, 3f, yl, 0f, 0f, 3f, 1f, 0f, ColorPlane(a << 24 | 0xffffffu), zero);
                }
            }
            k.SetProp("CurX", Cb(0)); k.SetProp("CurY", Bd(1)); k.SetProp("ClipX", Cb(2)); k.SetProp("ClipY", Bd(3));
            StyleDrawText(st, cv, script, ms, Cb(0), Bd(1), Sub(Cb(2), Cb(0)), Sub(Bd(3), Bd(1)), 0, shown);
            k.SetProp("ClipX", (float)oldClipX); k.SetProp("ClipY", (float)oldClipY);
        }
    }
}
