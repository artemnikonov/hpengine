// HP3 (UE2) GUI drawing: the GUI.dll virtuals the controller's render pass runs (UGUIController::NativePreRender /
// NativePostRender, the components' PreDraw / Draw, UpdateBounds, the canvas state save/restore, UGUIStyles::Draw).
// Source: HP3 GUI.dll disassembly with the decompile (see UE2Gui.cs). The GUI draws only through UCanvas VIRTUALS and
// canvas field writes; the virtual calls are recorded in order into the canvas journal (UE2GuiCanvas.Journal) for the
// canvas implementation to execute (the frontend never decides), the field writes go to the Canvas object's properties.
// Script is entered through IUE2GuiScript (UObject::ProcessDelegate / ProcessEvent): the VM in the game, a recorder in the
// judge's runner.
using System;
using HP1.UEScript.Render;
using System.Collections;
using System.Collections.Generic;
using HP1.Core;
using UELib.Core;

namespace HP1.UEScript
{
    // UObject::ProcessDelegate (vtable +0x14) and ProcessEvent (+0x10) as GUI.dll raises them.
    public interface IUE2GuiScript
    {
        // ProcessDelegate(Name, &Delegate, Parms) [HP3 Core 0x10120b30]: the bound object's function (an object that
        // IsPendingKill clears the delegate first), else this object's own function of that name. Returns the
        // function's return value (null for none).
        object Delegate(UEObject self, string name, params object[] args);
        // ProcessEvent(FindFunctionChecked(Name), Parms): a script event. Out parameters are written back into args.
        object Event(UEObject self, string name, params object[] args);
        // UObject::IsProbing as GUI.dll inlines it for Timer: no state frame, or the frame's ProbeMask bit.
        bool IsProbing(UEObject self, string name);
        // UGUIController::PlayInterfaceSound's Audio->PlaySound for the viewport's actor: the host walks Actor->XLevel->Engine->Audio
        // and plays nothing when a link is missing [HP3 GUI 0x10016e52..0x10016e68].
        void InterfaceSound(UEObject actor, object sound);
        // appSeconds() [HP3 GUI 0x10016d60]: rdtsc x GSecondsPerCycle + 16777216.0, the platform clock.
        double AppSeconds();
    }

    // One UCanvas virtual call the GUI made (UCanvas vftable [HP3 Engine 0x10654e78] slot): its arguments, and the canvas
    // fields the call reads at that moment (Style +0x54, DrawColor +0x5c as the FColor dword, Font +0x2c, CurX/CurY
    // +0x48/+0x4c). The canvas owner executes the list.
    public sealed class UE2GuiCanvasCall
    {
        public string Op; public object[] Args;
        public byte Style; public uint DrawColor; public object Font; public float CurX, CurY;
        public override string ToString() => $"{Op}({string.Join(", ", Array.ConvertAll(Args, a => a is float f ? f.ToString("R") : a?.ToString() ?? "None"))}) style={Style} color={DrawColor:x8}";
    }

    // The canvas a GUI render pass draws on: the Canvas object (script fields) and the journal of its virtual calls.
    public sealed class UE2GuiCanvas
    {
        public readonly UEObject Canvas;
        public readonly List<UE2GuiCanvasCall> Journal = new();
        public UE2GuiCanvas(UEObject canvas) { Canvas = canvas; }
        // The canvas owner's body for each call, run when the GUI makes it (a frame: UE2ScriptCanvas.Execute); null: journal only.
        public Action<UE2GuiCanvasCall> Execute;

        void Rec(string op, params object[] args)
        {
            var c = new UE2GuiCanvasCall
            {
                Op = op,
                Args = args,
                Style = UEValue.AsByte(Canvas.GetProp("Style")),
                DrawColor = UE2Gui.ColorBits(Canvas, "DrawColor"),
                Font = Canvas.GetProp("Font"),
                CurX = UEValue.AsFloat(Canvas.GetProp("CurX")),
                CurY = UEValue.AsFloat(Canvas.GetProp("CurY")),
            };
            Journal.Add(c);
            Execute?.Invoke(c);
        }
        // +0x74 DrawTile(Material, X, Y, XL, YL, U, V, UL, VL, Z, Color, Fog)
        public void DrawTile(object mat, float x, float y, float xl, float yl, float u, float v, float ul, float vl, float z, UEPlane color, UEPlane fog)
            => Rec("DrawTile", mat, x, y, xl, yl, u, v, ul, vl, z, color, fog);
        // +0x9c DrawTileStretched(Material, Left, Top, AWidth, AHeight)
        public void DrawTileStretched(object mat, float l, float t, float w, float h) => Rec("DrawTileStretched", mat, l, t, w, h);
        // +0xa4 DrawTileBound(Material, Left, Top, Width, Height)
        public void DrawTileBound(object mat, float l, float t, float w, float h) => Rec("DrawTileBound", mat, l, t, w, h);
        // +0xa8 DrawTileJustified(Material, Left, Top, Width, Height, Justification)
        public void DrawTileJustified(object mat, float l, float t, float w, float h, byte just) => Rec("DrawTileJustified", mat, l, t, w, h, just);
        // +0xac DrawTileScaleBound(Material, Left, Top, Width, Height)
        public void DrawTileScaleBound(object mat, float l, float t, float w, float h) => Rec("DrawTileScaleBound", mat, l, t, w, h);
        // +0xb0 DrawTextJustified(Justification, X1, Y1, X2, Y2, Fmt, ...) (cdecl varargs): the GUI's format is always "%s"
        // with one string, recorded as the string.
        public void DrawTextJustified(byte just, float x1, float y1, float x2, float y2, string text) => Rec("DrawTextJustified", just, x1, y1, x2, y2, text);
        // The text measures GUILabel's bMultiLine reads back: answered by Measure / Wrap (Font None: the canvas's Font);
        // UseCanvasText sets them to the ported UCanvas bodies (UE2CanvasText.cs). Unset: a loud stop.
        public Func<object, float, float, string, (int xl, int yl)> Measure;
        public Func<string, float, object, char, List<string>> Wrap;
        // +0x94 ClippedStrLen(Font, ScaleX, ScaleY, XL&, YL&, Text)
        public (int xl, int yl) ClippedStrLen(object font, float sx, float sy, string text)
        {
            Rec("ClippedStrLen", font, sx, sy, text);
            return (Measure ?? throw new NotSupportedException("UCanvas::ClippedStrLen: no text measurer set (UseCanvasText)"))(font ?? Canvas.GetProp("Font"), sx, sy, text);
        }
        // Measure / Wrap through UCanvas::ClippedStrLen / WrapStringToArray with the Canvas's SpaceX / SpaceY and the
        // script fonts resolved by UE2Fonts (bitmap UFonts from the install at `root`, native fonts by the substitute).
        public UE2GuiCanvas UseCanvasText(string root)
        {
            UE2Canvas Text() => new UE2Canvas { SpaceX = UEValue.AsFloat(Canvas.GetProp("SpaceX")), SpaceY = UEValue.AsFloat(Canvas.GetProp("SpaceY")), Font = UE2Fonts.Of(Canvas.GetProp("Font"), root) };
            Measure = (f, sx, sy, t) => { Text().ClippedStrLen(UE2Fonts.Of(f, root), sx, sy, out int xl, out int yl, t); return (xl, yl); };
            Wrap = (t, w, f, eol) => { var l = new List<string>(); Text().WrapStringToArray(t, l, w, UE2Fonts.Of(f, root), eol); return l; };
            return this;
        }
        // +0x90 WrapStringToArray(Text, OutArray&, Width, Font, EOL)
        public void WrapStringToArray(string text, List<string> outArray, float width, object font, char eol)
        {
            Rec("WrapStringToArray", text, width, font, eol);
            outArray.AddRange((Wrap ?? throw new NotSupportedException("UCanvas::WrapStringToArray: no text measurer set (UseCanvasText)"))(text, width, font ?? Canvas.GetProp("Font"), eol));
        }
    }

    public static partial class UE2Gui
    {
        // FColor in memory is B, G, R, A: the dword the original copies.
        public static uint ColorBits(UEObject o, string name) => ColorBitsOf(o.GetProp(name));
        static uint ColorBitsOf(object v) => v is UEObject c
            ? UEValue.AsByte(c.GetProp("B")) | (uint)UEValue.AsByte(c.GetProp("G")) << 8 | (uint)UEValue.AsByte(c.GetProp("R")) << 16 | (uint)UEValue.AsByte(c.GetProp("A")) << 24
            : 0u;
        static UEObject ColorOf(uint bits)
        {
            var c = new UEObject { IsStruct = true };
            c.Props["B"] = (byte)bits; c.Props["G"] = (byte)(bits >> 8); c.Props["R"] = (byte)(bits >> 16); c.Props["A"] = (byte)(bits >> 24);
            return c;
        }
        public static void SetColor(UEObject o, string name, uint bits) => o.SetProp(name, ColorOf(bits));

        // A static array element (`var T X[N]`: the port keeps a list of N).
        internal static object Elem(UEObject o, string name, int i) => o.GetProp(name) is IList l && i < l.Count ? l[i] : null;
        internal static void SetElem(UEObject o, string name, int i, int dim, object v)
        {
            if (o.GetProp(name) is not IList l) { var n = new List<object>(); for (int k = 0; k < dim; k++) n.Add(null); o.SetProp(name, l = n); }
            while (l.Count < dim) l.Add(null);
            l[i] = v;
        }
        static byte Byte(UEObject o, string n) => UEValue.AsByte(o.GetProp(n));
        static void SetF(UEObject o, string n, float v) => o.SetProp(n, v);

        // The C++ class of a GUI object: the nearest GUI.dll class up its script chain (every HGame page / control is a
        // script subclass of one). Names are the GUI.dll classes with a vftable (??_7UGUI...@@6B@).
        static readonly HashSet<string> NativeClasses = new(StringComparer.Ordinal)
        {
            "GUIComponent", "GUIMultiComponent", "GUIPage", "GUIButton", "GUIGFXButton", "GUIImage", "GUILabel", "GUIPanel",
            "GUIEditBox", "GUINumericEdit", "GUIFloatEdit", "GUIListBase", "GUIList", "GUIVertList", "GUIHorzList", "GUICircularList",
            "GUIListBoxBase", "GUIMultiColumnList", "GUIMultiColumnListBox", "GUIMultiColumnListHeader", "GUIScrollText",
            "GUISlider", "GUISplitter", "GUITabButton", "GUITabControl", "GUITabPanel", "GUITitleBar", "GUIProgressBar",
            "GUIComboBox", "GUIMenuOption", "GUIHorzScrollBar", "GUIVertScrollBar", "GUIHorzScrollZone", "GUIVertScrollZone",
        };
        public static string NativeClassOf(UEObject o)
        {
            for (UClass c = o?.Class; c != null; c = UEClassRegistry.Shared?.CanonicalSuper(c))
                if (NativeClasses.Contains(c.Name)) return c.Name;
            throw new InvalidOperationException($"GUI: {o?.Class?.Name ?? "None"} has no GUI.dll class");
        }
        static bool IsMulti(string nc) => nc is "GUIMultiComponent" or "GUIPage" or "GUIPanel" or "GUITabPanel" or "GUIListBoxBase"
            or "GUIMultiColumnListBox" or "GUIComboBox" or "GUIMenuOption" or "GUIHorzScrollBar" or "GUIVertScrollBar" or "GUISplitter" or "GUITabControl" or "GUITitleBar";

        // Original: GUI.dll ?SaveCanvasState@UGUIComponent@@UAEXPAVUCanvas@@@Z [HP3 thunk 0x100014ec]
        public static void SaveCanvasState(UEObject c, UE2GuiCanvas cv)
        {
            UEObject k = cv.Canvas;
            c.SetProp("SaveX", k.GetProp("CurX")); c.SetProp("SaveY", k.GetProp("CurY"));
            SetColor(c, "SaveColor", ColorBits(k, "DrawColor"));
            c.SetProp("SaveStyle", Byte(k, "Style")); c.SetProp("SaveFont", k.GetProp("Font"));
        }
        // Original: GUI.dll ?RestoreCanvasState@UGUIComponent@@UAEXPAVUCanvas@@@Z [HP3 thunk 0x10001253]
        public static void RestoreCanvasState(UEObject c, UE2GuiCanvas cv)
        {
            UEObject k = cv.Canvas;
            k.SetProp("CurX", UEValue.AsFloat(c.GetProp("SaveX"))); k.SetProp("CurY", UEValue.AsFloat(c.GetProp("SaveY")));
            SetColor(k, "DrawColor", ColorBits(c, "SaveColor"));
            k.SetProp("Style", Byte(c, "SaveStyle")); k.SetProp("Font", c.GetProp("SaveFont"));
        }

        // Bounds = left, top, left(float) + width, top(float) + height; ClientBounds = Bounds inset by the style's
        // BorderOffsets (ints at +0x9c..+0xa8), the last one from the unrounded top + height still in st0.
        // Original: GUI.dll ?UpdateBounds@UGUIComponent@@UAEXXZ [HP3 thunk 0x100015be, body 0x10016f90]
        public static void UpdateBounds(UEObject c)
        {
            float left = ActualLeft(c).ToFloat();
            SetElem(c, "Bounds", 0, 4, left);
            float top = ActualTop(c).ToFloat();
            SetElem(c, "Bounds", 1, 4, top);
            float l2 = ActualLeft(c).ToFloat();
            float right = X87Ext.Round53(ActualWidth(c) + X87Ext.From(l2)).ToFloat();
            SetElem(c, "Bounds", 2, 4, right);
            float t2 = ActualTop(c).ToFloat();
            X87Ext bottom = X87Ext.Round53(ActualHeight(c) + X87Ext.From(t2));
            SetElem(c, "Bounds", 3, 4, bottom.ToFloat());
            if (O(c, "Style") is { } st)
            {
                int B(int i) => Elem(st, "BorderOffsets", i) is { } v ? Convert.ToInt32(v) : 0;
                SetElem(c, "ClientBounds", 0, 4, X87Ext.Round53(X87Ext.From(B(0)) + X87Ext.From(left)).ToFloat());
                SetElem(c, "ClientBounds", 1, 4, X87Ext.Round53(X87Ext.From(B(1)) + X87Ext.From(top)).ToFloat());
                SetElem(c, "ClientBounds", 2, 4, X87Ext.Round53(X87Ext.From(right) - X87Ext.From(B(2))).ToFloat());
                SetElem(c, "ClientBounds", 3, 4, X87Ext.Round53(bottom - X87Ext.From(B(3))).ToFloat());
            }
            else
            {
                SetElem(c, "ClientBounds", 3, 4, bottom.ToFloat());
                SetElem(c, "ClientBounds", 0, 4, left);
                SetElem(c, "ClientBounds", 1, 4, top);
                SetElem(c, "ClientBounds", 2, 4, right);
            }
        }

        // ProcessDelegate is raised only for a bound delegate whose object is not pending kill (the check is here, before
        // the call: unlike every other delegate GUI.dll raises).
        static bool DelegateBound(UEObject c, string field) => c.GetProp(field) is UEDelegate { Object: UEObject o } && !o.Destroyed;

        // Original: GUI.dll ?PreDraw@UGUIComponent@@UAEXPAVUCanvas@@@Z [HP3 thunk 0x100011fe, body 0x1001a3b0]
        static void ComponentPreDraw(UEObject c, UE2GuiCanvas cv, IUE2GuiScript script)
        {
            UpdateBounds(c);   // vtable +0x78: no GUI.dll class overrides it
            if (DelegateBound(c, "__OnPreDraw__Delegate")) script.Delegate(c, "OnPreDraw", cv.Canvas);
        }

        // vtable +0x6c.
        public static void PreDraw(UEObject c, UE2GuiCanvas cv, IUE2GuiScript script)
        {
            string nc = NativeClassOf(c);
            switch (nc)
            {
                case "GUIComponent":
                case "GUIButton":
                case "GUIGFXButton":
                case "GUIImage":
                case "GUILabel":
                    ComponentPreDraw(c, cv, script); return;
                case "GUIEditBox": case "GUISlider": case "GUIVertScrollZone": ComponentPreDraw(c, cv, script); return;
                case "GUIMultiComponent": case "GUIPage": MultiPreDraw(c, cv, script); return;
                case "GUIMenuOption": MenuOptionPreDraw(c, cv, script); return;
                case "GUIComboBox": ComboBoxPreDraw(c, cv, script); return;
                case "GUIListBoxBase": ListBoxBasePreDraw(c, cv, script); return;
                case "GUIVertList": case "GUIList": VertListPreDraw(c, cv, script); return;   // GUIList's vtable +0x6c is GUIVertList's
                case "GUIVertScrollBar": VertScrollBarPreDraw(c, cv, script); return;
                default: throw new NotSupportedException($"GUI PreDraw of {nc} ({c.Class?.Name}) is not ported");
            }
        }

        // Original: GUI.dll ?PreDraw@UGUIMultiComponent@@UAEXPAVUCanvas@@@Z [HP3 thunk 0x100010d7]
        static void MultiPreDraw(UEObject c, UE2GuiCanvas cv, IUE2GuiScript script)
        {
            ComponentPreDraw(c, cv, script);
            for (int i = 0; c.GetProp("Controls") is List<object> l && i < l.Count; i++)
                if (l[i] is UEObject k) PreDraw(k, cv, script);
        }

        // CurX/CurY = the component's float left/top; with a Style: DrawColor = FontColors[MenuState], Style =
        // RStyles[MenuState], and with Fonts[MenuState] Font = that font's GetFont(Canvas, Viewports(0).SizeX) (the chain
        // Controller -> Master -> Client -> Viewports(0) is read unchecked).
        // Original: GUI.dll ?Draw@UGUIComponent@@UAEXPAVUCanvas@@@Z [HP3 thunk 0x100016ae, body 0x1001a490]
        static void ComponentDraw(UEObject c, UE2GuiCanvas cv, IUE2GuiScript script)
        {
            if (!B(c, "bVisible")) return;
            UEObject k = cv.Canvas;
            k.SetProp("CurX", ActualLeft(c).ToFloat());
            k.SetProp("CurY", ActualTop(c).ToFloat());
            if (O(c, "Style") is not { } st) return;
            int ms = Byte(c, "MenuState");
            SetColor(k, "DrawColor", ColorBitsOf(Elem(st, "FontColors", ms)));
            k.SetProp("Style", UEValue.AsByte(Elem(st, "RStyles", ms)));
            if (Elem(st, "Fonts", ms) is UEObject font)
            {
                UEObject vp = (UEObject)((List<object>)O(O(O(c, "Controller"), "Master"), "Client").GetProp(UE2GuiViewport.ClientViewports))[0];
                k.SetProp("Font", script.Event(font, "GetFont", k, GuiSize(vp, UE2GuiViewport.SizeX)));
            }
        }

        // vtable +0x70.
        public static void Draw(UEObject c, UE2GuiCanvas cv, IUE2GuiScript script)
        {
            string nc = NativeClassOf(c);
            switch (nc)
            {
                case "GUIComponent": ComponentDraw(c, cv, script); return;
                case "GUIImage": ImageDraw(c, cv, script); return;
                case "GUIButton": ButtonDraw(c, cv, script); return;
                case "GUIGFXButton": GfxButtonDraw(c, cv, script); return;
                case "GUILabel": LabelDraw(c, cv, script); return;
                case "GUIMultiComponent": case "GUIComboBox": case "GUIMenuOption": case "GUIVertScrollBar": MultiDraw(c, cv, script); return;
                case "GUIListBoxBase": MultiDraw(c, cv, script); return;   // UGUIListBoxBase::Draw [HP3 thunk 0x10001348, body 0x1001d540] calls only this
                case "GUIEditBox": EditBoxDraw(c, cv, script); return;
                case "GUISlider": SliderDraw(c, cv, script); return;
                case "GUIVertScrollZone": VertScrollZoneDraw(c, cv, script); return;
                case "GUIPage": PageDraw(c, cv, script); return;
                case "GUIVertList": case "GUIList": VertListDraw(c, cv, script); return;   // GUIList's vtable +0x70 is GUIVertList's
                default: throw new NotSupportedException($"GUI Draw of {nc} ({c.Class?.Name}) is not ported");
            }
        }

        // Every control but the focused one: save the canvas state, draw, restore; the focused control (its last index in
        // Controls) last. Controls is read again before every call (script run by a draw may change it).
        // Original: GUI.dll ?Draw@UGUIMultiComponent@@UAEXPAVUCanvas@@@Z [HP3 thunk 0x10001019, body 0x1001b4f0]
        static void MultiDraw(UEObject c, UE2GuiCanvas cv, IUE2GuiScript script)
        {
            if (!B(c, "bVisible")) return;
            ComponentDraw(c, cv, script);
            int focus = -1;
            List<object> Controls() => c.GetProp("Controls") as List<object> ?? new List<object>();
            for (int i = 0; i < Controls().Count; i++)
            {
                if (Controls()[i] is not UEObject k) continue;
                if (ReferenceEquals(k, O(c, "FocusedControl"))) { focus = i; continue; }
                SaveCanvasState(k, cv);
                Draw((UEObject)Controls()[i], cv, script);
                RestoreCanvasState((UEObject)Controls()[i], cv);
            }
            if (focus != -1 && focus < Controls().Count && Controls()[focus] is UEObject f)
            {
                SaveCanvasState(f, cv);
                Draw((UEObject)Controls()[focus], cv, script);
                RestoreCanvasState((UEObject)Controls()[focus], cv);
            }
        }

        // Original: Core.dll ?appRound@@YAHM@Z [HP3 Core 0x10118cb0]   _ftol2(floor((double)f + 0.5))
        static int AppRound(float f) => HP1.UEScript.Render.UE2Math.Ftol(Math.Floor((double)f + 0.5));

        // GUI.dll's Min(float, float) [HP3 GUI 0x10017f90, thunk 0x10001c26]: fcomp A, B; A when A < B or A == B, else B
        // (B for NaN).
        static float MinF(float a, float b) => a < b || a == b ? a : b;

        static string Str(UEObject o, string n) => o.GetProp(n) as string ?? "";

        // Image (+0x1d0) drawn in the component's box: DrawColor = ImageColor, Style = ImageRenderStyle, then by
        // ImageStyle: 0 (ISTY_Normal) the sub-image (X1, Y1)-(X2, Y2) (-1: 0 / the material size, the box's size the
        // limit) at its own size, centred on the box's corner for ImageAlign 1; 1 (ISTY_Stretched) DrawTileStretched of
        // the box when every bound is negative, else the sub-image stretched over the box; 2 DrawTileScaleBound, 3
        // DrawTileBound, 4 DrawTileJustified(ImageAlign). A missing bound -1 reads 0 for the start and X2 - X1 uses the
        // stored -1 as is.
        // Original: GUI.dll ?Draw@UGUIImage@@UAEXPAVUCanvas@@@Z [HP3 thunk 0x10001375, body 0x1001c330]
        static void ImageDraw(UEObject c, UE2GuiCanvas cv, IUE2GuiScript script)
        {
            if (!B(c, "bVisible") || c.GetProp("Image") is not { } img) return;
            ComponentDraw(c, cv, script);
            UEObject k = cv.Canvas;
            k.SetProp("Style", Byte(c, "ImageRenderStyle"));
            SetColor(k, "DrawColor", ColorBits(c, "ImageColor"));
            int x1 = I(c, "X1"), y1 = I(c, "Y1"), x2 = I(c, "X2"), y2 = I(c, "Y2");
            byte align = Byte(c, "ImageAlign");
            float Sub(int start, int end, int startField, bool u)
                => end == -1 ? MinF(u ? ActualWidth(c).ToFloat() : ActualHeight(c).ToFloat(), u ? MaterialUSize(img) : MaterialVSize(img)) : end - startField;
            UEPlane zero = new(0f, 0f, 0f, 0f);
            switch (Byte(c, "ImageStyle"))
            {
                case 0:
                    {
                        float u0 = x1 == -1 ? 0f : x1, v0 = y1 == -1 ? 0f : y1;
                        float ul = Sub(x1, x2, x1, true), vl = Sub(y1, y2, y1, false);
                        UEPlane color = ColorPlane(ColorBits(k, "DrawColor"));
                        float top = ActualTop(c).ToFloat(), left = ActualLeft(c).ToFloat();
                        if (align == 1) { top = Half(top, vl); left = Half(left, ul); }
                        cv.DrawTile(img, left, top, ul, vl, u0, v0, ul, vl, 0f, color, zero);
                        return;
                    }
                case 1:
                    {
                        if (x1 < 0 && x2 < 0 && y1 < 0 && y2 < 0)
                        {
                            float h = ActualHeight(c).ToFloat(), w = ActualWidth(c).ToFloat(), t = ActualTop(c).ToFloat(), l = ActualLeft(c).ToFloat();
                            cv.DrawTileStretched(img, l, t, w, h);
                            return;
                        }
                        float u0 = x1 == -1 ? 0f : x1, v0 = y1 == -1 ? 0f : y1;
                        float ul = Sub(x1, x2, x1, true), vl = Sub(y1, y2, y1, false);
                        UEPlane color = ColorPlane(ColorBits(k, "DrawColor"));
                        float hh = ActualHeight(c).ToFloat(), ww = ActualWidth(c).ToFloat(), top = ActualTop(c).ToFloat(), left = ActualLeft(c).ToFloat();
                        if (align == 1) { top = Half(top, vl); left = Half(left, ul); }
                        cv.DrawTile(img, left, top, ww, hh, u0, v0, ul, vl, 0f, color, zero);
                        return;
                    }
                case 2:
                case 3:
                case 4:
                    {
                        float h = ActualHeight(c).ToFloat(), w = ActualWidth(c).ToFloat(), t = ActualTop(c).ToFloat(), l = ActualLeft(c).ToFloat();
                        switch (Byte(c, "ImageStyle"))
                        {
                            case 2: cv.DrawTileScaleBound(img, l, t, w, h); break;
                            case 3: cv.DrawTileBound(img, l, t, w, h); break;
                            default: cv.DrawTileJustified(img, l, t, w, h, align); break;
                        }
                        return;
                    }
            }
        }
        // pos - size * 0.5 (fld size; fmul 0.5; fsubr pos; fstp)
        static float Half(float pos, float size) => X87Ext.Round53(X87Ext.From(pos) - X87Ext.From(size) * X87Ext.From(0.5f)).ToFloat();

        // Visible with a Style, ActualWidth then ActualHeight (st0 of the virtual) each above 1.0 or unordered (fcomp [0x10035474];
        // test ah, 0x41; jnp skips): the component's Draw, then the style's image in the box (Height, Width, Top, Left fstp'd
        // in that order) at MenuState. A list longer than its combo's MaxVisibleItems draws its scroll bar's zone.
        // Original: GUI.dll ?Draw@UGUIVertScrollZone@@UAEXPAVUCanvas@@@Z [HP3 thunk 0x1000138e, body 0x1001d120]
        static void VertScrollZoneDraw(UEObject c, UE2GuiCanvas cv, IUE2GuiScript script)
        {
            if (!B(c, "bVisible") || O(c, "Style") is not { } st) return;
            static bool Above1(X87Ext v) => (X87Ext.Fcom(v, X87Ext.From(1.0f)) & (X87Ext.C0 | X87Ext.C3)) is 0 or (X87Ext.C0 | X87Ext.C3);
            if (!Above1(ActualWidth(c)) || !Above1(ActualHeight(c))) return;
            ComponentDraw(c, cv, script);
            float h = ActualHeight(c).ToFloat(), w = ActualWidth(c).ToFloat(), t = ActualTop(c).ToFloat(), l = ActualLeft(c).ToFloat();
            StyleDraw(st, cv, script, Byte(c, "MenuState"), l, t, w, h);
        }

        // The style's image and the caption, both in the component's box.
        // Original: GUI.dll ?Draw@UGUIButton@@UAEXPAVUCanvas@@@Z [HP3 thunk 0x10001366, body 0x100235f0]
        static void ButtonDraw(UEObject c, UE2GuiCanvas cv, IUE2GuiScript script)
        {
            if (!B(c, "bVisible") || O(c, "Style") is not { } st) return;
            ComponentDraw(c, cv, script);
            float h = ActualHeight(c).ToFloat(), w = ActualWidth(c).ToFloat(), t = ActualTop(c).ToFloat(), l = ActualLeft(c).ToFloat();
            StyleDraw(st, cv, script, Byte(c, "MenuState"), l, t, w, h);
            string caption = Str(c, "Caption");
            h = ActualHeight(c).ToFloat(); w = ActualWidth(c).ToFloat(); t = ActualTop(c).ToFloat(); l = ActualLeft(c).ToFloat();
            StyleDrawText(O(c, "Style"), cv, script, Byte(c, "MenuState"), l, t, w, h, 1, caption);
        }

        // The button, then Graphic (+0x1dc) unless a check box that is not checked: a check box draws white (0xc8c8c8c8 when
        // disabled) in alpha style; the box is the client bounds (bClientBound) or the component's; the graphic is clipped
        // to the box (Min of the sizes) and placed by Position: 1 centred, 3 DrawTileStretched, 2 DrawTileScaleBound,
        // 4 DrawTileBound, else at the box's corner.
        // Original: GUI.dll ?Draw@UGUIGFXButton@@UAEXPAVUCanvas@@@Z [HP3 thunk 0x10002239, body 0x100237a0]
        static void GfxButtonDraw(UEObject c, UE2GuiCanvas cv, IUE2GuiScript script)
        {
            if (!B(c, "bVisible")) return;
            ButtonDraw(c, cv, script);
            if (c.GetProp("Graphic") is not { } g) return;
            if (B(c, "bCheckBox") && !B(c, "bChecked")) return;
            UEObject k = cv.Canvas;
            float gw = MaterialUSize(g), gh = MaterialVSize(g);
            if (B(c, "bCheckBox"))
            {
                SetColor(k, "DrawColor", Byte(c, "MenuState") == 4 ? 0xc8c8c8c8u : 0xffffffffu);
                k.SetProp("Style", (byte)5);
            }
            float x, y, w, h;
            if (B(c, "bClientBound"))
            {
                float Cb(int i) => Elem(c, "ClientBounds", i) is { } v ? UEValue.AsFloat(v) : 0f;
                x = Cb(0); w = X87Ext.Round53(X87Ext.From(Cb(2)) - X87Ext.From(Cb(0))).ToFloat();
                y = Cb(1); h = X87Ext.Round53(X87Ext.From(Cb(3)) - X87Ext.From(Cb(1))).ToFloat();
            }
            else
            {
                w = ActualWidth(c).ToFloat(); h = ActualHeight(c).ToFloat(); x = ActualLeft(c).ToFloat(); y = ActualTop(c).ToFloat();
            }
            float uw = MinF(w, gw), uh = MinF(h, gh);
            UEPlane zero = new(0f, 0f, 0f, 0f);
            static float HalfDiff(float a, float b) => X87Ext.Round53(X87Ext.Round53(X87Ext.From(a) - X87Ext.From(b)) * X87Ext.From(0.5f)).ToFloat();
            static float HalfDiffAdd(float a, float b, float p)
                => X87Ext.Round53(X87Ext.Round53(X87Ext.Round53(X87Ext.From(a) - X87Ext.From(b)) * X87Ext.From(0.5f)) + X87Ext.From(p)).ToFloat();
            switch (Byte(c, "Position"))
            {
                case 1:
                    {
                        UEPlane color = ColorPlane(ColorBits(k, "DrawColor"));
                        cv.DrawTile(g, HalfDiffAdd(w, uw, x), HalfDiffAdd(h, uh, y), uw, uh, HalfDiff(gw, uw), HalfDiff(gh, uh), uw, uh, 0f, color, zero);
                        return;
                    }
                case 3: cv.DrawTileStretched(g, x, y, w, h); return;
                case 2: cv.DrawTileScaleBound(g, x, y, w, h); return;
                case 4: cv.DrawTileBound(g, x, y, w, h); return;
                default:
                    {
                        UEPlane color = ColorPlane(ColorBits(k, "DrawColor"));
                        cv.DrawTile(g, x, y, uw, uh, 0f, 0f, uw, uh, 0f, color, zero);
                        return;
                    }
            }
        }

        // The box rounded to whole pixels (appRound); with Fonts[MenuState] (MenuState < 6) the OnDrawText delegate, and
        // unless it returned true: Style = RStyles, DrawColor = FontColors, Font = that font's GetFont(Canvas,
        // Canvas.SizeX), DrawTextJustified of the rounded box when a font came back; Style, DrawColor and Font restored.
        // Original: GUI.dll ?DrawText@UGUIStyles@@QAEXPAVUCanvas@@EMMMMEPBG@Z [HP3 thunk 0x10001dc5, body 0x10022940]
        public static void StyleDrawText(UEObject style, UE2GuiCanvas cv, IUE2GuiScript script, byte menuState, float left, float top, float width, float height, byte just, string text)
        {
            UEObject k = cv.Canvas;
            byte savedStyle = Byte(k, "Style"); object savedFont = k.GetProp("Font"); uint savedColor = ColorBits(k, "DrawColor");
            float l = AppRound(left), t = AppRound(top);
            int w = AppRound(width), h = AppRound(height);
            if (menuState > 5) return;
            if (Elem(style, "Fonts", menuState) is not UEObject font) return;
            if (UEValue.ToBool(script.Delegate(style, "OnDrawText", k, menuState, l, t, (float)w, (float)h, just, text))) return;
            k.SetProp("Style", UEValue.AsByte(Elem(style, "RStyles", menuState)));
            SetColor(k, "DrawColor", ColorBitsOf(Elem(style, "FontColors", menuState)));
            object f = script.Event(font, "GetFont", k, I(k, "SizeX"));
            k.SetProp("Font", f);
            if (f is not null)
                cv.DrawTextJustified(just, l, t, X87Ext.Round53(X87Ext.From(l) + X87Ext.From((float)w)).ToFloat(), X87Ext.Round53(X87Ext.From(t) + X87Ext.From((float)h)).ToFloat(), text);
            k.SetProp("Style", savedStyle); SetColor(k, "DrawColor", savedColor); k.SetProp("Font", savedFont);
        }

        // The controller's menu font TextFont: Font = its GetFont(Canvas, Canvas.SizeX) (nothing drawn without one); unless
        // bTransparent, DefaultPens[0] tiled (32x32 texels) over the box in BackColor; then the caption: through the style's
        // DrawText (TextAlign) with a Style, else in TextColor (FocusedTextColor when MenuState is MSAT_Focused, 2) and
        // TextStyle, DrawTextJustified of the box rounded to whole pixels. bMultiLine: LabelDrawLines.
        // Original: GUI.dll ?Draw@UGUILabel@@UAEXPAVUCanvas@@@Z [HP3 thunk 0x10001118, body 0x100265b0]
        static void LabelDraw(UEObject c, UE2GuiCanvas cv, IUE2GuiScript script)
        {
            if (!B(c, "bVisible")) return;
            ComponentDraw(c, cv, script);
            UEObject k = cv.Canvas;
            if (script.Event(O(c, "Controller"), "GetMenuFont", Str(c, "TextFont")) is not UEObject menuFont) return;
            if (script.Event(menuFont, "GetFont", k, I(k, "SizeX")) is not { } f) return;
            k.SetProp("Font", f);
            if (!B(c, "bTransparent"))
            {
                UEPlane color = ColorPlane(ColorBits(c, "BackColor"));
                float h = ActualHeight(c).ToFloat(), w = ActualWidth(c).ToFloat(), t = ActualTop(c).ToFloat(), l = ActualLeft(c).ToFloat();
                cv.DrawTile(Elem(O(c, "Controller"), "DefaultPens", 0), l, t, w, h, 0f, 0f, 32f, 32f, 0f, color, new UEPlane(0f, 0f, 0f, 0f));
            }
            if (B(c, "bMultiLine")) { LabelDrawLines(c, cv, script); return; }
            if (O(c, "Style") is { } st)
            {
                string text = Str(c, "Caption");
                float h = ActualHeight(c).ToFloat(), w = ActualWidth(c).ToFloat(), t = ActualTop(c).ToFloat(), l = ActualLeft(c).ToFloat();
                StyleDrawText(st, cv, script, Byte(c, "MenuState"), l, t, w, h, Byte(c, "TextAlign"), text);
                return;
            }
            SetColor(k, "DrawColor", ColorBits(c, Byte(c, "MenuState") == 2 ? "FocusedTextColor" : "TextColor"));
            k.SetProp("Style", Byte(c, "TextStyle"));
            string caption = Str(c, "Caption");
            float Sum(float a, float b) => X87Ext.Round53(X87Ext.From(a) + X87Ext.From(b)).ToFloat();
            float top0 = ActualTop(c).ToFloat(), hgt = ActualHeight(c).ToFloat();
            int y2 = AppRound(Sum(top0, hgt));
            float left0 = ActualLeft(c).ToFloat(), wid = ActualWidth(c).ToFloat();
            int x2 = AppRound(Sum(left0, wid));
            int y1 = AppRound(ActualTop(c).ToFloat());
            int x1 = AppRound(ActualLeft(c).ToFloat());
            cv.DrawTextJustified(Byte(c, "TextAlign"), x1, y1, x2, y2, caption);
        }

        // GUILabel::Draw's bMultiLine branch (0x10026852..0x10026aa1): the line height is ClippedStrLen("W")'s YL with the
        // label font (the style's font for MenuState, set on the canvas around a second measure, when there is a Style);
        // the Caption is wrapped at the ClientBounds width ('|' the EOL; the style's font, else None = the canvas's); with
        // bVerticalAllignment the block is centred when it is lower than the box. Each line: through the style's DrawText
        // (X1, y, width, YL) or, without a Style, in TextColor (never FocusedTextColor) and TextStyle, DrawTextJustified of
        // the line's box rounded; y advances by YL and the loop ends once the next line's bottom is not above ClientBounds[3].
        // Original: GUI.dll ?Draw@UGUILabel@@UAEXPAVUCanvas@@@Z [HP3 thunk 0x10001118, body 0x100265b0] (branch at 0x100266b5)
        static void LabelDrawLines(UEObject c, UE2GuiCanvas cv, IUE2GuiScript script)
        {
            UEObject k = cv.Canvas;
            float x1 = ElemF(c, "ClientBounds", 0), y = ElemF(c, "ClientBounds", 1), y2 = ElemF(c, "ClientBounds", 3);
            float w = (float)((double)ElemF(c, "ClientBounds", 2) - x1);
            var (_, yl) = cv.ClippedStrLen(null, 1f, 1f, "W");
            object wrapFont = null;
            UEObject st = O(c, "Style");
            if (st is not null)
            {
                if (Elem(st, "Fonts", Byte(c, "MenuState")) is not UEObject sf)
                    throw new NotSupportedException("GUILabel::Draw bMultiLine: the style has no font for the MenuState (the original calls GetFont on None)");
                wrapFont = script.Event(sf, "GetFont", k, I(k, "SizeX"));
                object saved = k.GetProp("Font");
                k.SetProp("Font", wrapFont);
                (_, yl) = cv.ClippedStrLen(null, 1f, 1f, "W");
                k.SetProp("Font", saved);
            }
            var lines = new List<string>();
            cv.WrapStringToArray(Str(c, "Caption"), lines, w, wrapFont, '|');
            if (B(c, "bVerticalAllignment"))
            {
                int t = lines.Count * yl;
                double d = (double)y2 - y;
                if (!(d <= t) && !double.IsNaN(d)) y = (float)((d - t) * 0.5 + y);
            }
            if (st is null)
            {
                SetColor(k, "DrawColor", ColorBits(c, "TextColor"));
                k.SetProp("Style", Byte(c, "TextStyle"));
            }
            for (int i = 0; i < lines.Count; i++)
            {
                if (st is null)
                {
                    int a = AppRound((float)((double)yl + y)), b = AppRound((float)((double)w + x1)), cc = AppRound(y), d = AppRound(x1);
                    cv.DrawTextJustified(Byte(c, "TextAlign"), d, cc, b, a, lines[i]);
                }
                else StyleDrawText(st, cv, script, Byte(c, "MenuState"), x1, y, w, yl, Byte(c, "TextAlign"), lines[i]);
                double s1 = (double)y + yl;
                y = (float)s1;
                double s2 = s1 + yl;
                if (!(s2 < y2) && !double.IsNaN(s2) && !float.IsNaN(y2)) break;
            }
        }

        // Original: GUI.dll ?Draw@UGUIPage@@UAEXPAVUCanvas@@@Z [HP3 thunk 0x100017ad, body 0x1001be10]
        static void PageDraw(UEObject c, UE2GuiCanvas cv, IUE2GuiScript script)
        {
            if (!B(c, "bVisible")) return;
            UEObject k = cv.Canvas;
            SaveCanvasState(c, cv);
            if (c.GetProp("Background") is { } bg && bg is not null)
            {
                SetColor(k, "DrawColor", ColorBits(c, "BackgroundColor"));
                k.SetProp("Style", Byte(c, "BackgroundRStyle"));
                float h = ActualHeight(c).ToFloat(), w = ActualWidth(c).ToFloat(), t = ActualTop(c).ToFloat(), l = ActualLeft(c).ToFloat();
                cv.DrawTileScaleBound(bg, l, t, w, h);
            }
            MultiDraw(c, cv, script);
            script.Delegate(c, "OnDraw", k);
            RestoreCanvasState(c, cv);
        }

        // MenuState < 6 and the OnDraw delegate returned false: with Images[MenuState], DrawColor = white (0xff808080 for
        // MSAT_Disabled, 4), Style = RStyles[MenuState], DrawColor = ImgColors[MenuState], then by ImgStyle: 0 the image at
        // its own size (DrawTile with a white color and a zero fog), 1 DrawTileStretched, 2 DrawTileScaleBound; others
        // draw nothing.
        // Original: GUI.dll ?Draw@UGUIStyles@@QAEXPAVUCanvas@@EMMMM@Z [HP3 thunk 0x10001a64, body 0x10019fe0]
        public static void StyleDraw(UEObject style, UE2GuiCanvas cv, IUE2GuiScript script, byte menuState, float left, float top, float width, float height)
        {
            if (menuState > 5) return;
            if (UEValue.ToBool(script.Delegate(style, "OnDraw", cv.Canvas, menuState, left, top, width, height))) return;
            if (Elem(style, "Images", menuState) is not { } img) return;
            UEObject k = cv.Canvas;
            SetColor(k, "DrawColor", menuState == 4 ? 0xff808080u : 0xffffffffu);
            float u = MaterialUSize(img), v = MaterialVSize(img);
            k.SetProp("Style", UEValue.AsByte(Elem(style, "RStyles", menuState)));
            SetColor(k, "DrawColor", ColorBitsOf(Elem(style, "ImgColors", menuState)));
            switch (UEValue.AsByte(Elem(style, "ImgStyle", menuState)))
            {
                case 0: cv.DrawTile(img, left, top, u, v, 0f, 0f, u, v, 0f, new UEPlane(1f, 1f, 1f, 1f), new UEPlane(0f, 0f, 0f, 0f)); break;
                case 1: cv.DrawTileStretched(img, left, top, width, height); break;
                case 2: cv.DrawTileScaleBound(img, left, top, width, height); break;
            }
        }

        // FColor::Plane: (R, G, B, A) each (float)(byte * 1/255.f [0x106521b8]).
        // Original: Engine.dll ?Plane@FColor@@QBE?AVFPlane@@XZ [HP3 thunk 0x10303c83, body 0x1031c0c0]
        public static UEPlane ColorPlane(uint bits)
        {
            static float C(uint b) => X87Ext.Round53(X87Ext.From((int)b) * X87Ext.From(BitConverter.UInt32BitsToSingle(0x3b808081))).ToFloat();
            return new UEPlane(C(bits >> 16 & 0xff), C(bits >> 8 & 0xff), C(bits & 0xff), C(bits >> 24));
        }

        // GUI.dll's statically linked _ftol [0x100280dc]: fistp (round to nearest) corrected to truncation toward zero; the
        // low dword is the result. Values outside the int64 range and NaN are not modelled (none reaches the GUI).
        static int Ftol(X87Ext v)
        {
            double d = v.ToDouble();
            if (double.IsNaN(d) || Math.Abs(d) >= 9.2e18) throw new NotSupportedException($"GUI _ftol of {d}: outside the modelled range");
            return unchecked((int)(long)Math.Truncate(d));
        }

        static UEObject Viewport0Of(UEObject controller)
        {
            UEObject client = O(controller, "Master") is { } m ? O(m, "Client") : null;
            return client?.GetProp(UE2GuiViewport.ClientViewports) is List<object> { Count: > 0 } vps ? vps[0] as UEObject : null;
        }

        // With the viewport's windows mouse (Player.bWindowsMouseAvailable): LastMouse = Mouse, Mouse = the viewport's
        // WindowsMouseX/Y, bShowWindowsMouse set; without it bShowWindowsMouse cleared. Then every page's PreDraw (None
        // entries skipped).
        // Original: GUI.dll ?NativePreRender@UGUIController@@UAEXPAVUCanvas@@@Z [HP3 thunk 0x10001708]
        public static void NativePreRender(UEObject gc, UE2GuiCanvas cv, IUE2GuiScript script)
        {
            UEObject vp = Viewport0Of(gc);
            if (cv is null || vp is null) return;
            if (!B(vp, "bWindowsMouseAvailable")) vp.SetProp("bShowWindowsMouse", false);
            else
            {
                gc.SetProp("LastMouseY", F(gc, "MouseY")); gc.SetProp("LastMouseX", F(gc, "MouseX"));
                gc.SetProp("MouseX", F(vp, "WindowsMouseX")); gc.SetProp("MouseY", F(vp, "WindowsMouseY"));
                vp.SetProp("bShowWindowsMouse", true);
            }
            for (int i = 0; gc.GetProp("MenuStack") is List<object> l && i < l.Count; i++)
                if (l[i] is UEObject page) PreDraw(page, cv, script);
        }

        // CurX = 0, Style = 1, every page's Draw (a None entry: a warning, and no later page is drawn). Then the software
        // cursor unless bHideMouseCursor or the viewport's windows mouse: MouseCursors / MouseCursorOffset at the active
        // control's MouseCursorIndex (else 0); with a material: LastMouse = the viewport's mouse, Mouse = the cursor's
        // clamped integer position, white alpha (Style 5) DrawTile at (pos - offset * size), size = material size *
        // (SizeX / 640, 1 below 640). Otherwise an active control sets the viewport owner's SelectedCursor.
        // Original: GUI.dll ?NativePostRender@UGUIController@@UAEXPAVUCanvas@@@Z [HP3 thunk 0x10001e60, body 0x10021a70]
        public static void NativePostRender(UEObject gc, UE2GuiCanvas cv, IUE2GuiScript script)
        {
            UEObject vp = Viewport0Of(gc);
            if (cv is null || vp is null) return;
            UEObject k = cv.Canvas;
            k.SetProp("CurX", 0f);
            k.SetProp("Style", (byte)1);
            for (int i = 0; gc.GetProp("MenuStack") is List<object> l && i < l.Count; i++)
            {
                if (l[i] is not UEObject page) { UETrace.Info("GUIController::NativePostRender: a None page in MenuStack"); break; }
                Draw(page, cv, script);
            }
            UEObject active = O(gc, "ActiveControl");
            if (!B(gc, "bHideMouseCursor") && !B(vp, "bWindowsMouseAvailable"))
            {
                int idx = active is null ? 0 : I(active, "MouseCursorIndex");
                List<object> cursors = gc.GetProp("MouseCursors") as List<object>, offsets = gc.GetProp("MouseCursorOffset") as List<object>;
                object mat = (cursors ?? throw new InvalidOperationException("NativePostRender: MouseCursors is empty (the original reads element 0)"))[idx];
                (float offX, float offY) = offsets is not null && idx < offsets.Count ? offsets[idx] switch
                {
                    UEVector v => (v.x, v.y),
                    UEObject b => (F(b, "X"), F(b, "Y")),
                    _ => throw new InvalidOperationException($"NativePostRender: MouseCursorOffset[{idx}] is {offsets[idx]}"),
                } : throw new InvalidOperationException($"NativePostRender: no MouseCursorOffset[{idx}] (the original reads it)");
                if (mat is not null)
                {
                    gc.SetProp("LastMouseX", F(gc, "MouseX")); gc.SetProp("LastMouseY", F(gc, "MouseY"));
                    gc.SetProp("MouseX", F(vp, "WindowsMouseX")); gc.SetProp("MouseY", F(vp, "WindowsMouseY"));
                    vp.SetProp("bShowWindowsMouse", true);
                    int sx = I(k, "SizeX");
                    SetColor(k, "DrawColor", 0xffffffffu);
                    k.SetProp("Style", (byte)5);
                    float scale = sx < 640 ? 1f : (float)(sx / 640);
                    int mx = Ftol(X87Ext.From(F(gc, "MouseX"))); mx = mx < 0 ? 0 : mx >= sx ? sx : mx;
                    int sy = I(k, "SizeY");
                    int my = Ftol(X87Ext.From(F(gc, "MouseY"))); my = my < 0 ? 0 : my >= sy ? sy : my;
                    float w = X87Ext.Round53(X87Ext.From(MaterialUSize(mat)) * X87Ext.From(scale)).ToFloat();
                    float h = X87Ext.Round53(X87Ext.From(MaterialVSize(mat)) * X87Ext.From(scale)).ToFloat();
                    int x = Ftol(X87Ext.Round53(X87Ext.From(mx) - X87Ext.Round53(X87Ext.From(offX) * X87Ext.From(w))));
                    int y = Ftol(X87Ext.Round53(X87Ext.From(my) - X87Ext.Round53(X87Ext.From(offY) * X87Ext.From(h))));
                    gc.SetProp("LastMouseX", F(gc, "MouseX")); gc.SetProp("MouseX", (float)mx);
                    gc.SetProp("LastMouseY", F(gc, "MouseY")); gc.SetProp("MouseY", (float)my);
                    UEPlane color = ColorPlane(ColorBits(k, "DrawColor"));
                    float vl = MaterialVSize(mat), ul = MaterialUSize(mat);
                    cv.DrawTile(mat, x, y, w, h, 0f, 0f, ul, vl, F(k, "Z"), color, new UEPlane(0f, 0f, 0f, 0f));
                }
            }
            else if (active is not null)
                O(gc, "ViewportOwner").SetProp("SelectedCursor", (byte)I(active, "MouseCursorIndex"));
            if (B(gc, "bDesignMode"))
                throw new NotSupportedException("GUIController::NativePostRender: the design-mode overlay (bDesignMode) is not ported");
        }

        // UMaterial::MaterialUSize / MaterialVSize (vtable +0x7c / +0x80) on the material objects the GUI holds: a bitmap
        // material's USize / VSize, a modifier's material's, a shader's diffuse (else self-illumination), a combiner's
        // larger, 0 otherwise. The same rule as UEMaterialCompiler.MaterialSize, which works on the compiler's own nodes.
        // Original: Engine.dll ?MaterialUSize@UMaterial@@UAEHXZ [HP3 0x1031dda0] (0), UBitmapMaterial [HP3 0x1031e400],
        // UModifier [HP3 0x1032a490], UShader [HP3 0x10441890], UCombiner [HP3 0x1034a470]; VSize alike
        // A material reference as the VM holds it (a script object, a UEResourceRef by path, a package's import / export
        // object) -> its loaded object (class and tagged properties): the host's loader (the boot: the package loader).
        public static Func<object, UEObject> MaterialObject;
        public static int MaterialUSize(object m) => MaterialSize(m, "USize");
        public static int MaterialVSize(object m) => MaterialSize(m, "VSize");
        static int MaterialSize(object r, string field)
        {
            if (r is null) return 0;
            UEObject m = r as UEObject ?? (MaterialObject ?? throw new InvalidOperationException($"GUI material {r}: no material loader"))(r)
                ?? throw new InvalidOperationException($"GUI material {r}: not loaded");
            if (UEInterpreter.ClassIsA(m.Class, "BitmapMaterial")) return I(m, field);
            if (UEInterpreter.ClassIsA(m.Class, "Modifier")) return MaterialSize(m.GetProp("Material"), field);
            if (UEInterpreter.ClassIsA(m.Class, "Shader")) return MaterialSize(m.GetProp("Diffuse") ?? m.GetProp("SelfIllumination"), field);
            if (UEInterpreter.ClassIsA(m.Class, "Combiner")) return Math.Max(MaterialSize(m.GetProp("Material1"), field), MaterialSize(m.GetProp("Material2"), field));
            return 0;
        }
    }
}
