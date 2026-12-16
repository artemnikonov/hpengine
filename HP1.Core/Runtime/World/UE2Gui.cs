// HP3 (UE2) GUI: the native half of GUI.u that GUI.dll implements (UGUIComponent, UGUIController, UGUIStyles, ...).
// Source: HP3 GUI.dll disassembly with the GUI.dll decompile.
// Image base 0x10000000; every exported name below is a `jmp` thunk, the address after
// "body" is the code. Field offsets are the shipped layout (layout_judge): GUI.Controller +0x2c, GUIComponent.MenuOwner
// +0x30, flags word +0x5c (bBoundToParent 1, bScaleToParent 2, bHasFocus 4, bVisible 8, ...), WinTop/Left/Width/Height
// +0x70/+0x74/+0x78/+0x7c. The objects are the VM's UEObjects; the C++-only fields the bodies read (the client's viewport
// list and the viewport's size) are Core state named in UE2GuiViewport.
// x87: the live original runs at control word 0x027F (PC53): a register value is a 53-bit double, a store to a float
// rounds once. The virtual Actual* return their value in st0 unrounded; the callers below keep or round it exactly where
// the disassembly stores it.
// Judge: tools/hp3/gui_judge.py (the real GUI.dll bodies under unicorn).
using System;
using System.Collections.Generic;
using HP1.Core;

namespace HP1.UEScript
{
    // UGUIComponent::Actual* walk Controller->Master (Interaction +0x34) -> Client (InteractionMaster +0x2c) ->
    // Viewports(0) (UClient +0x30/+0x34) and read UViewport::SizeX/SizeY (+0x8c/+0x90). Client and the viewport's size are
    // native C++ state; the port keeps them on the objects under these names (Core writes them, never the frontend).
    public static class UE2GuiViewport
    {
        public const string ClientViewports = "Viewports";   // UClient::Viewports (TArray<UViewport*>), a List<object>
        public const string SizeX = "SizeX", SizeY = "SizeY"; // UViewport::SizeX / SizeY (ints)
    }

    public static partial class UE2Gui
    {
        static UEObject O(UEObject o, string n) => o.GetProp(n) as UEObject;
        static float F(UEObject o, string n) => UEValue.AsFloat(o.GetProp(n));
        static bool B(UEObject o, string n) => UEValue.ToBool(o.GetProp(n));
        static int I(UEObject o, string n) => o.GetProp(n) is { } v ? Convert.ToInt32(v) : 0;

        // The common prologue of the four Actual* bodies: Controller, its Master, the master's Client, a nonempty Viewports
        // and a non-null Viewports(0); any link missing returns 0.0 (fld [0x10035218]).
        internal static UEObject Viewport0(UEObject c)
        {
            UEObject client = O(c, "Controller") is { } ctl && O(ctl, "Master") is { } m ? O(m, "Client") : null;
            if (client?.GetProp(UE2GuiViewport.ClientViewports) is not List<object> { Count: > 0 } vps) return null;
            return vps[0] as UEObject;
        }

        // fcomp [0x10035474] (1.0); `test ah, 0x41; jp` takes the absolute branch when the value is above 1.0 or unordered.
        static bool Absolute(float v) => (X87Ext.Fcom(X87Ext.From(v), X87Ext.From(1.0f)) & (X87Ext.C0 | X87Ext.C3)) is 0 or (X87Ext.C0 | X87Ext.C3);

        // Width / height: absolute -> the value; relative -> parent's Actual (st0, unrounded) * value when bScaleToParent and
        // a MenuOwner, else fild viewport size * value.
        // Original: GUI.dll ?ActualWidth@UGUIComponent@@UAEMXZ [HP3 thunk 0x1000174e, body 0x1001a730]
        public static X87Ext ActualWidth(UEObject c) => Extent(c, "WinWidth", UE2GuiViewport.SizeX, ActualWidth);
        // Original: GUI.dll ?ActualHeight@UGUIComponent@@UAEMXZ [HP3 thunk 0x1000159b, body 0x1001a8a0]
        public static X87Ext ActualHeight(UEObject c) => Extent(c, "WinHeight", UE2GuiViewport.SizeY, ActualHeight);

        static X87Ext Extent(UEObject c, string field, string size, Func<UEObject, X87Ext> parentExtent)
        {
            UEObject vp = Viewport0(c);
            if (vp is null) return X87Ext.From(0.0f);
            float v = F(c, field);
            if (Absolute(v)) return X87Ext.From(v);
            if (B(c, "bScaleToParent") && O(c, "MenuOwner") is { } owner)
                return X87Ext.Round53(parentExtent(owner) * X87Ext.From(v));   // fst [ebp-0x14] keeps st0; fmul
            return X87Ext.Round53(X87Ext.From(GuiSize(vp, size)) * X87Ext.From(v));
        }

        // NOT ORIGINAL (D-44 Interface Size, HP1/HP2's rule; HP3 since DECISIONS 2026-12-12 "HP3 Interface Size"): the product's
        // HP3 game (UEHp3Game.Start sets InterfaceScaleOn) lays the canvas and the GUI out at screen / scale, scale =
        // UEConfig.UIScaleFor(screen height, [HPEngine] UIScaleStep), and draws them scaled up (UE2CanvasUtil scale), so text
        // drawn at the fonts' fixed pixel sizes grows with the screen. Off (scale 1, the original's layout) in the headless
        // checks and judges.
        public static bool InterfaceScaleOn;
        public static int InterfaceScale(int screenY) => InterfaceScaleOn ? UEConfig.UIScaleFor(screenY, UEConfig.Global?.UIScaleStep ?? 0) : 1;
        // A screen size in canvas units: rounded up (HP1's UEWorldFrameProducer.SetScreen), so the canvas covers the screen.
        public static int Scaled(int n, int scale) => (n + scale - 1) / scale;

        // NOT ORIGINAL (DECISIONS 2026-12-12 "HP3 display", item 3): the product's HP3 game (UEHp3Game.Start sets
        // GuiRegionOn) lays the GUI out in the centred 4:3 region of a screen wider than 4:3 and draws it there (UE2GuiRegion).
        // Off (the original's layout over the whole viewport) in the headless checks and judges, as InterfaceScaleOn.
        public static bool GuiRegionOn;
        // The width of the GUI's 4:3 region of a w x h canvas: UEWideScreen.Region43Width while GuiRegionOn, else 0 (none).
        public static int GuiRegionWidth(int w, int h) => GuiRegionOn ? UEWideScreen.Region43Width(w, h) : 0;

        // The viewport size the GUI lays out against: SizeY, and SizeX, except on a screen wider than 4:3 where it is the width
        // of the centred 4:3 region (NOT ORIGINAL: GuiRegionOn, UE2GuiRegion; the original reads Viewports(0).SizeX); both in
        // canvas units (NOT ORIGINAL: the interface scale above).
        public static int GuiSize(UEObject vp, string size)
        {
            int s = InterfaceScale(I(vp, UE2GuiViewport.SizeY));
            int n = Scaled(I(vp, size), s);
            if (size != UE2GuiViewport.SizeX) return n;
            int w = GuiRegionWidth(n, Scaled(I(vp, UE2GuiViewport.SizeY), s));
            return w > 0 ? w : n;
        }

        // Left / top: absolute -> parent's position (st0, unrounded: `fst`) + value when bBoundToParent and a MenuOwner, else
        // the value; relative -> parent's extent (st0) * value + parent's position stored as a float (`fstp [ebp-0x18]`, read
        // back by fadd) when bBoundToParent and a MenuOwner, else fild viewport size * value. Note: both left/top branches
        // test bBoundToParent (bit 1), never bScaleToParent.
        // Original: GUI.dll ?ActualLeft@UGUIComponent@@UAEMXZ [HP3 thunk 0x1000198d, body 0x1001aa10]
        public static X87Ext ActualLeft(UEObject c) => Position(c, "WinLeft", UE2GuiViewport.SizeX, ActualLeft, ActualWidth);
        // Original: GUI.dll ?ActualTop@UGUIComponent@@UAEMXZ [HP3 thunk 0x10001a00, body 0x1001abc0]
        public static X87Ext ActualTop(UEObject c) => Position(c, "WinTop", UE2GuiViewport.SizeY, ActualTop, ActualHeight);

        static X87Ext Position(UEObject c, string field, string size, Func<UEObject, X87Ext> parentPos, Func<UEObject, X87Ext> parentExtent)
        {
            UEObject vp = Viewport0(c);
            if (vp is null) return X87Ext.From(0.0f);
            float v = F(c, field);
            UEObject owner = B(c, "bBoundToParent") ? O(c, "MenuOwner") : null;
            if (Absolute(v))
                return owner is null ? X87Ext.From(v) : X87Ext.Round53(parentPos(owner) + X87Ext.From(v));
            if (owner is null) return X87Ext.Round53(X87Ext.From(GuiSize(vp, size)) * X87Ext.From(v));
            float pos = parentPos(owner).ToFloat();
            X87Ext ext = parentExtent(owner);
            return X87Ext.Round53(X87Ext.Round53(ext * X87Ext.From(v)) + X87Ext.From(pos));
        }

        // FString::operator== [HP3 Core]: appStricmp == 0 (msvcr70 _wcsicmp, C locale); an empty FString reads as L"".
        static bool FStrEq(string a, object b) => UEHp3PersistentStore.Wcsicmp(a ?? "", b as string ?? "") == 0;

        // The first object of the array whose KeyName (+0x30, GUIStyles and GUIFont alike) equals the name, else None.
        static UEObject FindByKey(UEObject self, string array, string name)
        {
            if (self.GetProp(array) is List<object> l)
                foreach (object o in l)
                    if (FStrEq(name, ((UEObject)o ?? throw new NullReferenceException($"{array}: a None element (the original reads its KeyName)")).GetProp("KeyName")))
                        return (UEObject)o;
            return null;
        }

        // Original: GUI.dll ?execGetStyle@UGUIController@@QAEXAAUFFrame@@QAX@Z [HP3 thunk 0x10001460, body 0x10018920]
        public static UEObject GetStyle(UEObject controller, string name) => FindByKey(controller, "StyleStack", name);
        // Original: GUI.dll ?execGetMenuFont@UGUIController@@QAEXAAUFFrame@@QAX@Z [HP3 thunk 0x10001fe6, body 0x100187c0]
        public static UEObject GetMenuFont(UEObject controller, string name) => FindByKey(controller, "FontStack", name);

        // "%ix%i" of Viewports(0)'s SizeX / SizeY through Master (+0x34) -> Client (+0x2c); any link missing -> "".
        // Original: GUI.dll ?execGetCurrentRes@UGUIController@@QAEXAAUFFrame@@QAX@Z [HP3 thunk 0x10001dbb, body 0x10018540]
        public static string GetCurrentRes(UEObject controller)
        {
            UEObject client = O(controller, "Master") is { } m ? O(m, "Client") : null;
            if (client?.GetProp(UE2GuiViewport.ClientViewports) is not List<object> { Count: > 0 } vps || vps[0] is not UEObject vp) return "";
            return $"{I(vp, UE2GuiViewport.SizeX)}x{I(vp, UE2GuiViewport.SizeY)}";
        }

        // Only on a console controller (BaseGUIController.bIsConsole): bJoyMouse = On, bHideMouseCursor = !On, and with On the
        // mouse goes to the viewport's centre, (float)(Size / 2) in integer division. The chain Master -> Client ->
        // Viewports(0) is read without a check (a missing link faults in the original, and here).
        // Original: GUI.dll ?execMouseEmulation@UGUIController@@QAEXAAUFFrame@@QAX@Z [HP3 thunk 0x1000227a, body 0x100183c0]
        public static void MouseEmulation(UEObject controller, bool on)
        {
            if (!B(controller, "bIsConsole")) return;
            controller.SetProp("bJoyMouse", on);
            controller.SetProp("bHideMouseCursor", !on);
            if (!on) return;
            UEObject vp = (UEObject)((List<object>)O(O(controller, "Master"), "Client").GetProp(UE2GuiViewport.ClientViewports))[0];
            controller.SetProp("MouseX", (float)(GuiSize(vp, UE2GuiViewport.SizeX) / 2));
            controller.SetProp("MouseY", (float)(GuiSize(vp, UE2GuiViewport.SizeY) / 2));
        }

        // The page at the top of the MenuOwner chain (CastChecked<UGUIPage>: a non-page is the original's fatal error) keeps
        // the timer list: a component without a slot (TimerIndex < 0) gets one when the interval is positive. Then
        // TimerCountdown = TimerInterval = Interval and bTimerRepeat = bRepeat only for a positive interval (NaN is not).
        // Original: GUI.dll ?execSetTimer@UGUIComponent@@QAEXAAUFFrame@@QAX@Z [HP3 thunk 0x10002086, body 0x10022f40]
        public static void SetTimer(UEObject c, float interval, bool repeat)
        {
            UEObject root = c;
            while (O(root, "MenuOwner") is { } up) root = up;
            if (!UEInterpreter.ClassIsA(root.Class, "GUIPage"))
                throw new InvalidOperationException($"SetTimer: Cast of {root.Class?.Name ?? "?"} to GUIPage failed (the original's GError)");
            if (I(c, "TimerIndex") < 0 && interval > 0f)
            {
                if (root.GetProp("Timers") is not List<object> timers) root.SetProp("Timers", timers = new List<object>());
                timers.Add(c);
                c.SetProp("TimerIndex", timers.Count - 1);
            }
            c.SetProp("TimerCountdown", interval);
            c.SetProp("bTimerRepeat", false);
            c.SetProp("TimerInterval", interval);
            if (interval > 0f) c.SetProp("bTimerRepeat", repeat);
        }

        // Original: GUI.dll ?execKillTimer@UGUIComponent@@QAEXAAUFFrame@@QAX@Z [HP3 thunk 0x10001636, body 0x10017860]
        public static void KillTimer(UEObject c)
        {
            c.SetProp("TimerInterval", 0f);
            c.SetProp("TimerCountdown", 0f);
            c.SetProp("bTimerRepeat", false);
        }

        // With Controls empty: every property of the object's class (TFieldIterator<UProperty>: the class's fields, then each
        // super's) that is a UObjectProperty (UClassProperty too) with flag bit 31 and a GUIComponent PropertyClass, its first
        // element when not None, goes into Controls before the first control whose RenderWeight (+0x90) it does not exceed
        // (fld new; fcomp old: new < old or new == old), else at the end. A non-empty Controls is left as it is.
        // Original: GUI.dll ?InitializeControls@UGUIMultiComponent@@UAEXXZ [HP3 thunk 0x10001a8c, body 0x10023110]
        public static void InitializeControls(UEObject c)
        {
            if (c.GetProp("Controls") is List<object> { Count: > 0 }) return;
            InitializeControls(c, Fields(c));
        }

        // A field TFieldIterator<UProperty> stops at, as InitializeControls reads it: UObjectProperty (or a subclass),
        // PropertyFlags, PropertyClass a GUIComponent, the value at Offset (the first element).
        public readonly record struct ControlField(bool ObjectProperty, uint Flags, bool ComponentClass, object Value);

        static IEnumerable<ControlField> Fields(UEObject c)
        {
            for (UELib.Core.UClass k = c.Class; k is not null; k = UEClassRegistry.Shared.CanonicalSuper(k))
                foreach (UELib.Core.UProperty p in k.EnumerateFields<UELib.Core.UProperty>())
                {
                    if (p?.Name is null) continue;
                    bool comp = false;
                    if (p is UELib.Core.UObjectProperty { Object: UELib.Core.UClass pc })
                    {
                        if (UEClassRegistry.IsImportStub(pc)) pc = UEClassRegistry.Shared.FindForStub(pc) ?? pc;   // another package's class: the linker's real one
                        comp = UEClassRegistry.Shared.ClassIsA(pc, "GUIComponent");
                    }
                    object v = p is UELib.Core.UObjectProperty ? c.GetProp(UEObject.PropKey(c.Class, k.Name, p.Name.ToString())) : null;
                    if (v is System.Collections.IList l) v = l.Count > 0 ? l[0] : null;   // a static array: its first element
                    yield return new ControlField(p is UELib.Core.UObjectProperty, unchecked((uint)Convert.ToInt64(p.PropertyFlags)), comp, v);
                }
        }

        // The selection and the sorted insert over the fields in iteration order (the judge drives this with its own).
        public static void InitializeControls(UEObject c, IEnumerable<ControlField> fields)
        {
            if (c.GetProp("Controls") is List<object> { Count: > 0 }) return;
            var controls = new List<object>();
            foreach (ControlField f in fields)
            {
                if (!f.ObjectProperty || (f.Flags & 0x80000000u) == 0 || !f.ComponentClass || f.Value is not UEObject comp) continue;
                float rw = F(comp, "RenderWeight");
                int at = -1;
                for (int i = 0; i < controls.Count; i++)
                {
                    float old = F((UEObject)controls[i], "RenderWeight");
                    if (rw < old || rw == old) { at = i; break; }
                }
                if (at == -1) controls.Add(comp); else controls.Insert(at, comp);
            }
            c.SetProp("Controls", controls);
        }

        public static readonly string[] NativeNames = { "ActualWidth", "ActualHeight", "ActualLeft", "ActualTop", "GetStyle", "GetMenuFont",
            "GetCurrentRes", "MouseEmulation", "SetTimer", "KillTimer", "InitializeControls", "GetFont" };

        // byName: the table's handler already registered under a name (a GUI native whose name another class's native also
        // has — Actor.SetTimer (280) — dispatches on the object's class: name-bound natives are looked up by name only).
        public static void Register(Action<int, string, UENativeHandler> pair, Func<string, UENativeHandler> byName = null)
        {
            static UEObject Self(UEFrame f) => f.Context ?? f.Object;
            // exec: P_FINISH, the virtual (vtable +0x7c/+0x80/+0x84/+0x88; no GUI.dll class overrides them), fstp to the float result.
            // Original: GUI.dll ?execActualWidth@UGUIComponent@@QAEXAAUFFrame@@QAX@Z [HP3 thunk 0x10002036, body 0x10017160]
            pair(0, "ActualWidth", (interp, frame, args) => ActualWidth(Self(frame)).ToFloat());
            // Original: GUI.dll ?execActualHeight@UGUIComponent@@QAEXAAUFFrame@@QAX@Z [HP3 thunk 0x10001c9e, body 0x10017240]
            pair(0, "ActualHeight", (interp, frame, args) => ActualHeight(Self(frame)).ToFloat());
            // Original: GUI.dll ?execActualLeft@UGUIComponent@@QAEXAAUFFrame@@QAX@Z [HP3 thunk 0x10001f73, body 0x10017320]
            pair(0, "ActualLeft", (interp, frame, args) => ActualLeft(Self(frame)).ToFloat());
            // Original: GUI.dll ?execActualTop@UGUIComponent@@QAEXAAUFFrame@@QAX@Z [HP3 thunk 0x100021f8, body 0x10017400]
            pair(0, "ActualTop", (interp, frame, args) => ActualTop(Self(frame)).ToFloat());
            static string S(object[] a, int i) => a.Length > i ? a[i] as string ?? "" : "";
            pair(0, "GetStyle", (interp, frame, args) => GetStyle(Self(frame), S(args, 0)));
            pair(0, "GetMenuFont", (interp, frame, args) => GetMenuFont(Self(frame), S(args, 0)));
            pair(0, "GetCurrentRes", (interp, frame, args) => GetCurrentRes(Self(frame)));
            pair(0, "MouseEmulation", (interp, frame, args) => { MouseEmulation(Self(frame), UEValue.ToBool(args.Length > 0 ? args[0] : null)); return null; });
            UENativeHandler actorSetTimer = byName?.Invoke("SetTimer");
            pair(0, "SetTimer", (interp, frame, args) =>
            {
                if (!UEInterpreter.ClassIsA(Self(frame).Class, "GUIComponent"))
                    return (actorSetTimer ?? throw new InvalidOperationException($"SetTimer by name on {Self(frame).Class?.Name}: not a GUIComponent and no other SetTimer"))(interp, frame, args);
                SetTimer(Self(frame), UEValue.AsFloat(args.Length > 0 ? args[0] : null), UEValue.ToBool(args.Length > 1 ? args[1] : null));
                return null;
            });
            pair(0, "KillTimer", (interp, frame, args) => { KillTimer(Self(frame)); return null; });
            // P_FINISH, then the virtual (vtable +0xc8; only UGUIMultiComponent has a body).
            // Original: GUI.dll ?execInitializeControls@UGUIMultiComponent@@QAEXAAUFFrame@@QAX@Z [HP3 thunk 0x10001730, body 0x10017940]
            pair(0, "InitializeControls", (interp, frame, args) => { InitializeControls(Self(frame)); return null; });
            UENativeHandler otherGetFont = byName?.Invoke("GetFont");
            pair(0, "GetFont", (interp, frame, args) =>
            {
                if (!UEClassRegistry.Shared.ClassIsA(Self(frame).Class, "GUIFont"))
                    return (otherGetFont ?? throw new InvalidOperationException($"GetFont by name on {Self(frame).Class?.Name}: not a GUIFont and no other GetFont"))(interp, frame, args);
                return GetFont(Self(frame), args.Length > 0 ? args[0] as UEObject : null, args.Length > 1 ? UEValue.ToInt(args[1]) : 0);
            });
        }
    }
}
