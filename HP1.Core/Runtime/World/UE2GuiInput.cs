// HP3 (UE2) GUI input: UEngine::InputEvent / Key, the InteractionMaster's key / type / tick passes, and GUI.dll's native
// input bodies (UGUIController::NativeKeyEvent / NativeKeyType / NativeTick / LookUnderCursor / MousePressed /
// MouseReleased, the component / multi-component / page key, mouse, hit-test and X-controller virtuals, UGUIPage::
// UpdateTimers). Source: HP3 GUI.dll / Engine.dll disassembly with the decompile (the decompiler drops the XControllerEvent
// codes of NativeKeyEvent's switch: read from the jump tables 0x100194a0 / 0x100194b0).
// x87 at 53 bits (FPCW 0x027F): register values are X87Ext rounded to 53 bits; comparisons test the status-word bits the
// disassembly tests.
using System;
using System.Collections;
using System.Collections.Generic;
using HP1.Core;
using UELib.Core;

namespace HP1.UEScript
{
    // A by-reference byte the original passes as a pointer (BYTE& iKey, BYTE& State): a local, or an element of an object's
    // array (UGUIController::NativeTick passes &RepeatKey[i], so NativeKeyEvent's key writes land in that array).
    public sealed class UE2Ref<T>
    {
        readonly Func<T> get; readonly Action<T> set;
        public UE2Ref(Func<T> get, Action<T> set) { this.get = get; this.set = set; }
        public T V { get => get(); set => set(value); }
        public static UE2Ref<T> Box(T v) { var b = new T[] { v }; return new UE2Ref<T>(() => b[0], x => b[0] = x); }
    }

    // UInput's side of UEngine::InputEvent (the key bindings): vtable +0x74 PreProcess, +0x78 Process.
    public interface IUE2Input
    {
        bool PreProcess(byte key, byte action, float delta);
        bool Process(byte key, byte action, float delta);
    }

    public static partial class UE2Gui
    {
        public const string EngineOfClient = "Engine";      // UClient::Engine (+0x2c): the engine object (ActiveControllerId +0xa8)

        static bool Jp(int ah, int mask) => (System.Numerics.BitOperations.PopCount((uint)(ah & mask)) & 1) == 0;   // jp: parity even
        static int Fcom(X87Ext a, X87Ext b) => X87Ext.Fcom(a, b);
        static X87Ext X(float f) => X87Ext.From(f);
        static X87Ext X(int i) => X87Ext.From(i);
        static X87Ext R(X87Ext v) => X87Ext.Round53(v);
        static List<object> List(UEObject o, string n) => o.GetProp(n) as List<object> ?? new List<object>();
        static int Count(UEObject o, string n) => o.GetProp(n) is IList l ? l.Count : 0;
        static UEObject At(UEObject o, string n, int i)
        {
            if (o.GetProp(n) is not IList l || i >= l.Count || i < 0)
                throw new NotSupportedException($"GUI: {n}({i}) past the array's end (the original reads stale memory)");
            return l[i] as UEObject;
        }
        static UEObject NotNull(UEObject o, string what) => o ?? throw new NullReferenceException($"GUI: {what} is None (read unchecked)");
        static void SetBit(UEObject o, string n, bool v) => o.SetProp(n, v);
        static byte ElemB(UEObject o, string n, int i) => UEValue.AsByte(Elem(o, n, i));
        static float ElemF(UEObject o, string n, int i) => UEValue.AsFloat(Elem(o, n, i));
        static int Ftol(float f) => Ftol(X(f));

        // The body a GUI.dll virtual resolves to for an object: the nearest class up its script chain that has one of the
        // overriding bodies (the GUI.dll exports of that method); a body not ported throws.
        static string Body(UEObject o, string method, params string[] overriders)
        {
            for (UClass c = o?.Class; c != null; c = UEClassRegistry.Shared?.CanonicalSuper(c))
                if (Array.IndexOf(overriders, c.Name) >= 0) return c.Name;
            throw new InvalidOperationException($"GUI {method}: {o?.Class?.Name ?? "None"} has no GUI.dll body");
        }
        static NotSupportedException NotPorted(string method, string cls) => new($"GUI {method} of {cls} is not ported");

        // ------------------------------------------------------------------------------------------- Engine / master

        // GIsRunning [import 0x109657d4] set and Client->InteractionMaster: MasterProcessKeyEvent; consumed and (the action is
        // IST_Release or the master's bRequireRawJoystick (+0x44 bit 1)): Viewport->Input->PreProcess (vtable +0x74), 1;
        // consumed otherwise: 1 with no Input call. Not consumed (or no master): PreProcess, then on success Process
        // (vtable +0x78, with GExec). `input` is the viewport's Input (null: not ported, the call throws when reached).
        // Original: Engine.dll ?InputEvent@UEngine@@UAEHPAVUViewport@@W4EInputKey@@W4EInputAction@@M@Z [HP3 thunk 0x1030b073, body 0x10404b70]
        public static bool InputEvent(UEObject master, byte key, byte action, float delta, IUE2GuiScript script, IUE2Input input)
        {
            if (master is not null)
            {
                var k = UE2Ref<byte>.Box(key); var a = UE2Ref<byte>.Box(action);
                if (MasterProcessKeyEvent(master, k, a, delta, script))
                {
                    if (action == 3 || B(master, "bRequireRawJoystick"))
                        (input ?? throw new NotSupportedException("UEngine::InputEvent: UInput::PreProcess is not ported")).PreProcess(key, action, delta);
                    return true;
                }
            }
            if (input is null) throw new NotSupportedException("UEngine::InputEvent: UInput::PreProcess / Process is not ported");
            return input.PreProcess(key, action, delta) && input.Process(key, action, delta);
        }

        // Original: Engine.dll ?Key@UEngine@@UAEHPAVUViewport@@W4EInputKey@@G@Z [HP3 thunk 0x10304467, body 0x10404a90]
        public static bool Key(UEObject master, byte key, char unicode, IUE2GuiScript script)
            => master is not null && MasterProcessKeyType(master, UE2Ref<byte>.Box(key), unicode, script);

        // Process_KeyEvent(a copy of GlobalInteractions, Key, Action, Delta) (Key / Action out); then every global interaction
        // with bNativeEvents and bActive (+0x2c bits 8 and 1): NativeKeyEvent (vtable +0x74); then for each of Client->
        // Viewports, Process_KeyEvent(a copy of its LocalInteractions). The first that returns true: 1.
        // Original: Engine.dll ?MasterProcessKeyEvent@UInteractionMaster@@QAEHW4EInputKey@@W4EInputAction@@M@Z [HP3 thunk 0x1030cf5e, body 0x1042d100]
        public static bool MasterProcessKeyEvent(UEObject master, UE2Ref<byte> key, UE2Ref<byte> action, float delta, IUE2GuiScript script)
        {
            if (ProcessKeyEvent(master, master.GetProp("GlobalInteractions"), key, action, delta, script)) return true;
            for (int i = 0; i < Count(master, "GlobalInteractions"); i++)
            {
                UEObject it = NotNull(At(master, "GlobalInteractions", i), $"GlobalInteractions({i})");
                if (!B(it, "bNativeEvents") || !B(it, "bActive")) continue;
                if (UEInterpreter.ClassIsA(it.Class, "GUIController") && NativeKeyEvent(it, key, action, delta, script)) return true;   // UInteraction's: 0
            }
            UEObject client = NotNull(O(master, "Client"), "InteractionMaster.Client");
            for (int i = 0; i < Viewports(client).Count; i++)
                if (ProcessKeyEvent(master, NotNull(Viewports(client)[i] as UEObject, $"Viewports({i})").GetProp("LocalInteractions"), key, action, delta, script)) return true;
            return false;
        }

        static bool ProcessKeyEvent(UEObject master, object list, UE2Ref<byte> key, UE2Ref<byte> action, float delta, IUE2GuiScript script)
        {
            object[] args = { CopyList(list), key.V, action.V, delta };
            bool r = UEValue.ToBool(script.Event(master, "Process_KeyEvent", args));
            key.V = UEValue.AsByte(args[1]); action.V = UEValue.AsByte(args[2]);
            return r;
        }

        // As MasterProcessKeyEvent with Process_KeyType(.., Key, FString::Printf("%c", Unicode)) and NativeKeyType (+0x70).
        // Original: Engine.dll ?MasterProcessKeyType@UInteractionMaster@@QAEHW4EInputKey@@G@Z [HP3 thunk 0x10304f2a, body 0x1042cf30]
        public static bool MasterProcessKeyType(UEObject master, UE2Ref<byte> key, char unicode, IUE2GuiScript script)
        {
            if (ProcessKeyType(master, master.GetProp("GlobalInteractions"), key, unicode, script)) return true;
            for (int i = 0; i < Count(master, "GlobalInteractions"); i++)
            {
                UEObject it = NotNull(At(master, "GlobalInteractions", i), $"GlobalInteractions({i})");
                if (!B(it, "bNativeEvents") || !B(it, "bActive")) continue;
                if (UEInterpreter.ClassIsA(it.Class, "GUIController") && NativeKeyType(it, key, unicode, script)) return true;
            }
            UEObject client = NotNull(O(master, "Client"), "InteractionMaster.Client");
            for (int i = 0; i < Viewports(client).Count; i++)
                if (ProcessKeyType(master, NotNull(Viewports(client)[i] as UEObject, $"Viewports({i})").GetProp("LocalInteractions"), key, unicode, script)) return true;
            return false;
        }

        static bool ProcessKeyType(UEObject master, object list, UE2Ref<byte> key, char unicode, IUE2GuiScript script)
        {
            object[] args = { CopyList(list), key.V, unicode.ToString() };
            bool r = UEValue.ToBool(script.Event(master, "Process_KeyType", args));
            key.V = UEValue.AsByte(args[1]);
            return r;
        }

        // Process_Tick(a copy of GlobalInteractions, dt); every global interaction with bNativeEvents and bRequiresTick (+0x2c
        // bits 8 and 4): NativeTick (+0x78: UGUIController's, the only override in the HP3 DLLs; UInteraction's [Engine
        // 0x1042c2f0] is an empty ret 4); each viewport's Process_Tick(LocalInteractions copy, dt). UGameEngine::Tick calls
        // it after the level ticks, when Client and Client->InteractionMaster exist [HP3 0x10423378..0x1042338d].
        // Original: Engine.dll ?MasterProcessTick@UInteractionMaster@@QAEXM@Z [HP3 thunk 0x10308dcd, body 0x1042d2b0]
        public static void MasterProcessTick(UEObject master, float dt, IUE2GuiScript script)
        {
            script.Event(master, "Process_Tick", CopyList(master.GetProp("GlobalInteractions")), dt);
            for (int i = 0; i < Count(master, "GlobalInteractions"); i++)
            {
                UEObject it = NotNull(At(master, "GlobalInteractions", i), $"GlobalInteractions({i})");
                if (!B(it, "bNativeEvents") || !B(it, "bRequiresTick")) continue;
                if (UEInterpreter.ClassIsA(it.Class, "GUIController")) NativeTick(it, dt, script);
            }
            UEObject client = NotNull(O(master, "Client"), "InteractionMaster.Client");
            for (int i = 0; i < Viewports(client).Count; i++)
                script.Event(master, "Process_Tick", CopyList(NotNull(Viewports(client)[i] as UEObject, $"Viewports({i})").GetProp("LocalInteractions")), dt);
        }

        // ------------------------------------------------------------------------------------------- GUIController

        static UEObject EngineOf(UEObject ctl)
            => NotNull(O(NotNull(O(NotNull(O(ctl, "Master"), "Master"), "Client"), "Master.Client"), EngineOfClient), "Client.Engine");

        static void CheckId(int id, string what)
        {
            if (id >= 4) throw new NotSupportedException($"GUIController {what}: ControllerId {id} indexes past a 4-element array (no shipped trigger)");
        }

        // dt / Level.TimeDilation (ViewportOwner->Actor->Level; any link missing: nothing); each of the 4 repeat slots with a
        // RepeatKey: RepeatTime -= t, at <= 0: Engine.ActiveControllerId = slot, NativeKeyEvent(&RepeatKey[slot], IST 5,
        // RepeatDelta[slot]), RepeatTime = ButtonRepeatDelay; the two cursor fades; the active page's timers with t (the body
        // stores t over its own argument [0x10025e1c] and passes that slot to UpdateTimers [0x10025f42]).
        // Original: GUI.dll ?NativeTick@UGUIController@@UAEXM@Z [HP3 thunk 0x100016ef, body 0x10025de0]
        public static void NativeTick(UEObject ctl, float dt, IUE2GuiScript script)
        {
            UEObject vo = O(ctl, "ViewportOwner"); UEObject actor = vo is null ? null : O(vo, "Actor"); UEObject level = actor is null ? null : O(actor, "Level");
            if (vo is null || actor is null || level is null) return;
            float t = X87Ext.Div53(X(dt), X(F(level, "TimeDilation"))).ToFloat();
            for (int i = 0; i < 4; i++)
            {
                if (ElemB(ctl, "RepeatKey", i) == 0) continue;
                X87Ext rt = R(X(ElemF(ctl, "RepeatTime", i)) - X(t));
                SetElem(ctl, "RepeatTime", i, 4, rt.ToFloat());
                if (Jp(Fcom(rt, X(0f)), 0x41)) continue;   // > 0 (or NaN): not yet
                EngineOf(ctl).SetProp("ActiveControllerId", i);
                int slot = i;
                var key = new UE2Ref<byte>(() => ElemB(ctl, "RepeatKey", slot), v => SetElem(ctl, "RepeatKey", slot, 4, v));
                NativeKeyEvent(ctl, key, UE2Ref<byte>.Box(5), ElemF(ctl, "RepeatDelta", i), script);
                SetElem(ctl, "RepeatTime", i, 4, F(ctl, "ButtonRepeatDelay"));
            }
            Fade(ctl, "CursorFade", "CursorStep", t, 255f);
            Fade(ctl, "FastCursorFade", "FastCursorStep", t, 8192f);
            if (O(ctl, "ActivePage") is { } page) UpdateTimers(page, t, script);
        }

        // Fade += Step * t * rate; <= 0.0: 0 and Step 1; >= 255.0: 255 and Step -1 (the unrounded sum is compared).
        static void Fade(UEObject ctl, string fade, string step, float t, float rate)
        {
            X87Ext v = R(R(R(X(I(ctl, step)) * X(t)) * X(rate)) + X(F(ctl, fade)));
            ctl.SetProp(fade, v.ToFloat());
            if (!Jp(Fcom(v, X87Ext.From(0.0)), 0x41)) { ctl.SetProp(fade, 0f); ctl.SetProp(step, 1); }
            else if ((Fcom(v, X87Ext.From(255.0)) & 1) == 0) { ctl.SetProp(fade, 255f); ctl.SetProp(step, -1); }
        }

        // Every timer of the page's Timers in order (the count read once, less one per removal): TimerIndex = i, TimerCountdown
        // -= dt; when it is <= 0 and TimerInterval > 0: the Timer event (when the object has no state frame or probes Timer),
        // then a repeating timer adds its interval (still <= 0: the interval itself), a single one zeroes interval and
        // countdown. A timer whose interval is <= 0 afterwards leaves the list with TimerIndex -1.
        // Original: GUI.dll ?UpdateTimers@UGUIPage@@QAEXM@Z [HP3 thunk 0x10002090, body 0x10023420]
        public static void UpdateTimers(UEObject page, float dt, IUE2GuiScript script)
        {
            int n = Count(page, "Timers");
            for (int i = 0; i < n; i++)
            {
                UEObject c = NotNull(At(page, "Timers", i), $"Timers({i})");
                c.SetProp("TimerIndex", i);
                X87Ext cd = R(X(F(c, "TimerCountdown")) - X(dt));
                c.SetProp("TimerCountdown", cd.ToFloat());
                if (!Jp(Fcom(cd, X87Ext.From(0.0)), 0x41) && (Fcom(X(F(c, "TimerInterval")), X87Ext.From(0.0)) & 0x41) == 0)
                {
                    if (script.IsProbing(c, "Timer")) script.Event(c, "Timer");
                    if (B(c, "bTimerRepeat"))
                    {
                        X87Ext next = R(X(F(c, "TimerInterval")) + X(F(c, "TimerCountdown")));
                        c.SetProp("TimerCountdown", next.ToFloat());
                        if (!Jp(Fcom(next, X87Ext.From(0.0)), 0x41)) c.SetProp("TimerCountdown", F(c, "TimerInterval"));
                    }
                    else { c.SetProp("TimerInterval", 0f); c.SetProp("TimerCountdown", 0f); }
                }
                if (!Jp(Fcom(X(F(c, "TimerInterval")), X87Ext.From(0.0)), 0x41))
                {
                    c.SetProp("TimerIndex", -1);
                    List(page, "Timers").RemoveAt(i);
                    i--; n--;
                }
            }
        }

        static readonly Dictionary<byte, byte> JoypadKeys = new()
        {
            [0x26] = 0xD0,
            [0x28] = 0xD1,
            [0x25] = 0xD2,
            [0x27] = 0xD3,
            [0x41] = 0xC8,
            [0x42] = 0xC9,
            [0x58] = 0xCA,
            [0x59] = 0xCB,
            [0x4B] = 0xCC,
            [0x57] = 0xCD,
            [0xDB] = 0xCE,
            [0xDD] = 0xCF,
            [0xBA] = 0xD6,
            [0xDE] = 0xD7,
            [0x0D] = 0xD4,
            [0x1B] = 0xD5,
        };
        // Jump table 0x100194b0 (keys 0xC8..0xD7 pressed / repeated): the eXControllerCodes; 0 = none.
        static readonly byte[] ButtonCodes = { 0x10, 0x11, 6, 7, 8, 9, 0xA, 0xB, 0, 0, 0, 0, 0x10, 0x11, 0x12, 0x13 };

        // Original: GUI.dll ?NativeKeyEvent@UGUIController@@UAEHAAE0M@Z [HP3 thunk 0x100016db, body 0x10018a80]
        public static bool NativeKeyEvent(UEObject ctl, UE2Ref<byte> key, UE2Ref<byte> action, float delta, IUE2GuiScript script)
        {
            UEObject master = O(ctl, "Master"); UEObject client = master is null ? null : O(master, "Client");
            if (master is null || client is null || Viewports(client).Count == 0 || Viewports(client)[0] is not UEObject) return false;
            byte cid = Byte(ctl, "ControllerId");
            if ((Byte(ctl, "ControllerMask") & cid) != cid) return true;
            cid = (byte)I(NotNull(O(client, EngineOfClient), "Client.Engine"), "ActiveControllerId");
            ctl.SetProp("ControllerId", cid);
            // Viewports(0)'s SizeX / SizeY are read here for MoveFocused (design mode only).
            if (DelegateBound(ctl, "__OnNeedRawKeyPress__Delegate"))
            {
                if (action.V == 3) script.Delegate(ctl, "OnNeedRawKeyPress", key.V);
                return true;
            }
            if (O(ctl, "FocusedControl") is { } fc && RawXController(fc, cid, key, action, delta, script)) return true;
            if (key.V == 0x0D && B(ctl, "AltPressed")) return true;
            if (key.V == 0x10) SetBit(ctl, "ShiftPressed", action.V == 1);
            if (key.V == 0x12) SetBit(ctl, "AltPressed", action.V == 1);
            if (key.V == 0x11) SetBit(ctl, "CtrlPressed", action.V == 1);
            if (key.V is 0xF0 or 0xF1 or 0xE8 or 0xE9) CheckId(cid, "joystick axis");
            if (key.V == 0xF0) SetElem(ctl, "JoyLeftXAxis", cid, 4, delta);
            if (key.V == 0xF1) SetElem(ctl, "JoyLeftYAxis", cid, 4, delta);
            if (key.V == 0xE8) SetElem(ctl, "JoyRightXAxis", cid, 4, delta);
            if (key.V == 0xE9) SetElem(ctl, "JoyRightYAxis", cid, 4, delta);
            if (key.V >= 0xC8 && key.V <= 0xD7)
            {
                int j = key.V - 0xC8 + cid * 4;
                if (j >= 64) throw new NotSupportedException($"GUIController::NativeKeyEvent: JoyButtons({j}) past the array (ControllerId {cid})");
                SetElem(ctl, "JoyButtons", j, 64, action.V == 3 ? (byte)0 : action.V);
            }
            if (B(ctl, "bModAuthor") && B(ctl, "CtrlPressed") && B(ctl, "AltPressed") && key.V == 0x44 && action.V == 1)
            { SetBit(ctl, "bDesignMode", !B(ctl, "bDesignMode")); ctl.SetProp("MoveControl", null); }
            if (B(ctl, "bDesignMode"))
                throw new NotSupportedException("GUIController::NativeKeyEvent: design mode (bModAuthor, config, never set by the shipped ini) is not ported");
            if (B(ctl, "bEmulatedJoypad") && JoypadKeys.TryGetValue(key.V, out byte jk)) key.V = jk;
            if (B(ctl, "bJoyMouse"))
            {
                X87Ext dz = X(F(ctl, "JoyDeadZone")), d = X(delta);
                if (action.V == 4 && ((Fcom(R(dz * X87Ext.From(-1.0)), d) & 1) == 0 || (Fcom(d, dz) & 1) == 0) && (key.V == 0xE8 || key.V == 0xE9))
                {
                    key.V = key.V == 0xE8 ? (byte)0xE4 : (byte)0xE5;
                    delta = Jp(Fcom(d, X(0f)), 5) ? 1.5f : -1.5f;
                }
                if (key.V is 0xD6 or 0xD7) key.V = 1;
            }
            if (action.V == 2) return true;
            if (key.V == 0xE4 || key.V == 0xE5 || B(ctl, "bForceMouseCheck"))
            {
                SetBit(ctl, "bForceMouseCheck", false);
                float dx = 0f, dy = 0f;
                if (key.V == 0xE4)
                {
                    dx = delta;
                    ctl.SetProp("MouseX", R(R(X(delta) * X(F(ctl, "MenuMouseSens"))) + X(F(ctl, "MouseX"))).ToFloat());
                }
                else if (key.V == 0xE5)
                {
                    dy = delta;
                    ctl.SetProp("MouseY", R(X(F(ctl, "MouseY")) - R(X(delta) * X(F(ctl, "MenuMouseSens")))).ToFloat());
                }
                LookUnderCursor(ctl, dx, dy, script);
            }
            CheckId(cid, "RepeatKey");
            if (action.V == 4)
            {
                X87Ext dz = X(F(ctl, "JoyDeadZone")), d = X(delta);
                bool outside = Jp(Fcom(R(dz * X87Ext.From(-1.0)), d), 5) || Jp(Fcom(d, dz), 5);
                byte rk = ElemB(ctl, "RepeatKey", cid);
                if (outside)
                {
                    if (rk == key.V || rk is 0xF0 or 0xF1 or 0xE8 or 0xE9) return true;
                    action.V = 1;
                }
                else
                {
                    if (rk != key.V) return true;
                    action.V = 3;
                }
            }
            if (key.V == ElemB(ctl, "RepeatKey", cid))
            {
                if (action.V == 3) { SetElem(ctl, "RepeatKey", cid, 4, (byte)0); SetElem(ctl, "RepeatTime", cid, 4, 0f); SetElem(ctl, "RepeatDelta", cid, 4, 0f); }
            }
            else if (action.V == 1)
            {
                byte k = key.V;
                SetElem(ctl, "RepeatKey", cid, 4, k);
                SetElem(ctl, "RepeatDelta", cid, 4, delta);
                SetElem(ctl, "RepeatTime", cid, 4, R(X(F(ctl, "ButtonRepeatDelay")) * X(3f)).ToFloat());
            }
            UEObject Page() => NotNull(O(ctl, "ActivePage"), "GUIController.ActivePage");
            if (key.V is 0xF1 or 0xE9) XControllerEvent(Page(), cid, (Fcom(X(delta), X(0f)) & 0x41) != 0 ? (byte)0xD : (byte)0xC, script);
            if (key.V is 0xF0 or 0xE8) XControllerEvent(Page(), cid, (Fcom(X(delta), X(0f)) & 0x41) != 0 ? (byte)0xF : (byte)0xE, script);
            if (key.V >= 0xD0 && key.V <= 0xD3 && action.V != 3) XControllerEvent(Page(), cid, (byte)(0xC + key.V - 0xD0), script);
            else if (key.V >= 0xC8 && key.V <= 0xD7 && (action.V == 1 || action.V == 5) && ButtonCodes[key.V - 0xC8] != 0)
                XControllerEvent(Page(), cid, ButtonCodes[key.V - 0xC8], script);
            if (key.V == 1)
            {
                if (action.V == 1 || action.V == 5) MousePressed(ctl, false, script);
                else if (action.V == 3)
                {
                    if (!B(ctl, "bIgnoreNextRelease")) MouseReleased(ctl, script);
                    SetBit(ctl, "bIgnoreNextRelease", false);
                }
                return true;
            }
            action.V = 1;   // every other key reaches the pages as IST_Press [0x10019437]
            if (O(ctl, "ActivePage") is { } ap && CompNativeKeyEvent(ap, key, action, delta, script)) return true;
            for (int i = Count(ctl, "MenuStack") - 1; i >= 0; i--)
            {
                UEObject p = NotNull(At(ctl, "MenuStack", i), $"MenuStack({i})");
                if (ReferenceEquals(p, O(ctl, "ActivePage"))) continue;
                if (CompNativeKeyEvent(p, key, action, delta, script)) return true;
            }
            return true;
        }

        // Original: GUI.dll ?NativeKeyType@UGUIController@@UAEHAAEG@Z [HP3 thunk 0x1000134d, body 0x10019790]
        public static bool NativeKeyType(UEObject ctl, UE2Ref<byte> key, char unicode, IUE2GuiScript script)
        {
            if (O(ctl, "ActivePage") is not { } ap) return true;
            if (CompNativeKeyType(ap, key, unicode, script)) return true;
            for (int i = Count(ctl, "MenuStack") - 1; i >= 0; i--)
            {
                UEObject p = NotNull(At(ctl, "MenuStack", i), $"MenuStack({i})");
                if (ReferenceEquals(p, O(ctl, "ActivePage"))) continue;
                if (CompNativeKeyType(p, key, unicode, script)) return true;
            }
            return true;
        }

        // The control under (MouseX, MouseY) (ActivePage->UnderCursor) becomes ActiveControl: the old one, if it is pressed and
        // captures the mouse, gets MouseMove(ftol dX, ftol dY) instead; a watched old one is un-watched, a normal new one
        // watched (MouseOverSound with bMouseOverSound), the page's hint changes, the new ActiveControl hovers.
        // Original: GUI.dll ?LookUnderCursor@UGUIController@@UAEXMM@Z [HP3 thunk 0x1000114a, body 0x100224e0]
        public static void LookUnderCursor(UEObject ctl, float dX, float dY, IUE2GuiScript script)
        {
            float mx = F(ctl, "MouseX"), my = F(ctl, "MouseY");
            UEObject under = O(ctl, "ActivePage") is { } page ? UnderCursor(page, mx, my, script) : null;
            UEObject active = O(ctl, "ActiveControl");
            if (active is not null)
            {
                byte st = Byte(active, "MenuState");
                if (st == 3 && B(active, "bCaptureMouse")) { MouseMove(active, Ftol(dX), Ftol(dY), script); return; }
                if (!ReferenceEquals(active, under) && st == 1) script.Event(active, "MenuStateChange", (byte)0);
                if (under is not null && Byte(under, "MenuState") == 0)
                {
                    script.Event(under, "MenuStateChange", (byte)1);
                    if (B(under, "bMouseOverSound") && !ReferenceEquals(O(ctl, "ActiveControl"), under)) PlayInterfaceSound(ctl, ctl.GetProp("MouseOverSound"), script);
                }
                ctl.SetProp("ActiveControl", under);
                if (O(ctl, "ActivePage") is { } p2) script.Event(p2, "ChangeHint", under is null ? "" : Str(under, "Hint"));
            }
            else
            {
                if (under is null) return;
                ctl.SetProp("ActiveControl", under);
                if (Byte(under, "MenuState") == 0)
                {
                    script.Event(under, "MenuStateChange", (byte)1);
                    if (B(NotNull(O(ctl, "ActiveControl"), "ActiveControl"), "bMouseOverSound")) PlayInterfaceSound(ctl, ctl.GetProp("MouseOverSound"), script);
                }
                if (O(ctl, "ActivePage") is { } p2) script.Event(p2, "ChangeHint", O(ctl, "ActiveControl") is { } ac2 ? Str(ac2, "Hint") : "");
            }
            if (O(ctl, "ActiveControl") is { } ac) MouseHover(ac);
        }

        // Original: GUI.dll ?MousePressed@UGUIController@@UAEHH@Z [HP3 thunk 0x100015c8, body 0x10019880]
        public static bool MousePressed(UEObject ctl, bool repeat, IUE2GuiScript script)
        {
            SetBit(ctl, "bIgnoreUntilPress", false);
            if (O(ctl, "ActiveControl") is { } ac && B(ac, "bCaptureMouse")) { CompMousePressed(ac, repeat, script); return true; }
            int n = Count(ctl, "MenuStack");
            if (n < 1) return false;
            return CompMousePressed(NotNull(At(ctl, "MenuStack", n - 1), "MenuStack top"), repeat, script);
        }

        // Original: GUI.dll ?MouseReleased@UGUIController@@UAEHXZ [HP3 thunk 0x10002103, body 0x100199b0]
        public static bool MouseReleased(UEObject ctl, IUE2GuiScript script)
        {
            if (B(ctl, "bIgnoreUntilPress")) return false;
            if (O(ctl, "ActiveControl") is { } ac && Byte(ac, "MenuState") == 3 && B(ac, "bCaptureMouse")) { CompMouseReleased(ac, script); return true; }
            int n = Count(ctl, "MenuStack");
            for (int i = n - 1; i >= 0; i--)
                if (CompMouseReleased(NotNull(At(ctl, "MenuStack", i), $"MenuStack({i})"), script)) return true;
            return false;
        }

        // ViewportOwner->Actor (ViewportOwner read unchecked) ->XLevel->Engine->Audio->PlaySound(None, 0, Sound, (0,0,0), 1.0,
        // 4096.0, 1.0, 0x10, 0, 0) when that chain exists: the host's audio device (IUE2GuiScript.InterfaceSound gets the actor;
        // the XLevel / Engine / Audio links are the host's).
        // Original: GUI.dll ?PlayInterfaceSound@UGUIController@@QAEXPAVUSound@@@Z [HP3 thunk 0x100015f5, body 0x10016e20]
        static void PlayInterfaceSound(UEObject ctl, object sound, IUE2GuiScript script)
        {
            UEObject actor = O(NotNull(O(ctl, "ViewportOwner"), "GUIController.ViewportOwner"), "Actor");
            if (actor is not null) script.InterfaceSound(actor, sound);
        }

        // 1 ClickSound, 2 EditSound, 3 UpSound, 4 DownSound; None or another value: nothing.
        // Original: GUI.dll ?PlayClickSound@UGUIController@@QAEXE@Z [HP3 thunk 0x10001f87, body 0x10019ad0]
        static void PlayClickSound(UEObject ctl, byte which, IUE2GuiScript script)
        {
            string f = which switch { 1 => "ClickSound", 2 => "EditSound", 3 => "UpSound", 4 => "DownSound", _ => null };
            if (f is not null && ctl.GetProp(f) is { } s) PlayInterfaceSound(ctl, s, script);
        }

        // ------------------------------------------------------------------------------------------- components

        static bool IsMultiObj(UEObject o) => o is not null && UEInterpreter.ClassIsA(o.Class, "GUIMultiComponent");

        // vtable +0xac.
        static bool CompNativeKeyEvent(UEObject c, UE2Ref<byte> key, UE2Ref<byte> action, float delta, IUE2GuiScript script)
        {
            switch (Body(c, "NativeKeyEvent", "GUIPage", "GUIMultiComponent", "GUIComponent"))
            {
                // Original: GUI.dll ?NativeKeyEvent@UGUIPage@@UAEHAAE0M@Z [HP3 thunk 0x100018e8, body 0x1001bf90]
                case "GUIPage":
                    if (!MultiNativeKeyEvent(c, key, action, delta, script) && key.V == 0x1B && action.V == 3
                        && UEValue.ToBool(script.Delegate(c, "OnCanClose", true)))
                        script.Event(NotNull(O(c, "Controller"), "Controller"), "CloseMenu", true);
                    return true;
                case "GUIMultiComponent": return MultiNativeKeyEvent(c, key, action, delta, script);
                default: return ComponentNativeKeyEvent(c, key, action, delta, script);
            }
        }

        // Original: GUI.dll ?NativeKeyEvent@UGUIMultiComponent@@UAEHAAE0M@Z [HP3 thunk 0x10001974, body 0x1001b670]
        static bool MultiNativeKeyEvent(UEObject c, UE2Ref<byte> key, UE2Ref<byte> action, float delta, IUE2GuiScript script)
        {
            if (O(c, "FocusedControl") is { } f && CompNativeKeyEvent(f, key, action, delta, script)) return true;
            return Byte(c, "MenuState") == 2 && ComponentNativeKeyEvent(c, key, action, delta, script);
        }

        // Tab with Ctrl held, pressed or held: Shift -> PrevPage, else NextPage; true ends it. Then OnKeyEvent (Key / State out).
        // Original: GUI.dll ?NativeKeyEvent@UGUIComponent@@UAEHAAE0M@Z [HP3 thunk 0x10001852, body 0x1001b000]
        static bool ComponentNativeKeyEvent(UEObject c, UE2Ref<byte> key, UE2Ref<byte> action, float delta, IUE2GuiScript script)
        {
            if (key.V == 9)
            {
                UEObject ctl = NotNull(O(c, "Controller"), "Controller");
                if (B(ctl, "CtrlPressed") && (action.V == 1 || action.V == 2)
                    && UEValue.ToBool(script.Event(c, B(ctl, "ShiftPressed") ? "PrevPage" : "NextPage"))) return true;
            }
            object[] args = { key.V, action.V, delta };
            bool r = UEValue.ToBool(script.Delegate(c, "OnKeyEvent", args));
            key.V = UEValue.AsByte(args[0]); action.V = UEValue.AsByte(args[1]);
            return r;
        }

        // vtable +0xa8.
        static bool CompNativeKeyType(UEObject c, UE2Ref<byte> key, char unicode, IUE2GuiScript script)
        {
            switch (Body(c, "NativeKeyType", "GUIMultiComponent", "GUIComponent"))
            {
                // Original: GUI.dll ?NativeKeyType@UGUIMultiComponent@@UAEHAAEG@Z [HP3 thunk 0x10002063, body 0x10023310]
                case "GUIMultiComponent":
                    if (O(c, "FocusedControl") is { } f && CompNativeKeyType(f, key, unicode, script)) return true;
                    return Byte(c, "MenuState") == 2 && ComponentNativeKeyType(c, key, unicode, script);
                default: return ComponentNativeKeyType(c, key, unicode, script);
            }
        }

        // Tab without bCaptureTabs: Shift -> PrevControl(None) else NextControl(None), 1; anything else: OnKeyType(Key out,
        // FString::Printf("%c", Unicode)).
        // Original: GUI.dll ?NativeKeyType@UGUIComponent@@UAEHAAEG@Z [HP3 thunk 0x10001807, body 0x10022e10]
        static bool ComponentNativeKeyType(UEObject c, UE2Ref<byte> key, char unicode, IUE2GuiScript script)
        {
            if (key.V != 9 || B(c, "bCaptureTabs"))
            {
                object[] args = { key.V, unicode.ToString() };
                bool r = UEValue.ToBool(script.Delegate(c, "OnKeyType", args));
                key.V = UEValue.AsByte(args[0]);
                return r;
            }
            script.Event(c, B(NotNull(O(c, "Controller"), "Controller"), "ShiftPressed") ? "PrevControl" : "NextControl", (UEObject)null);
            return true;
        }

        // vtable +0xc0.
        static bool XControllerEvent(UEObject c, byte id, byte code, IUE2GuiScript script)
        {
            switch (Body(c, "XControllerEvent", "GUIPage", "GUIMultiComponent", "GUIComponent"))
            {
                // Original: GUI.dll ?XControllerEvent@UGUIPage@@UAEHHW4eXControllerCodes@@@Z [HP3 body 0x1001c070]
                case "GUIPage":
                    MultiXControllerEvent(c, id, code, script);
                    if (code == 0x11) script.Event(NotNull(O(c, "Controller"), "Controller"), "CloseMenu", true);
                    return true;
                case "GUIMultiComponent": return MultiXControllerEvent(c, id, code, script);
                default: return ComponentXControllerEvent(c, id, code, script);
            }
        }

        // Original: GUI.dll ?XControllerEvent@UGUIComponent@@UAEHHW4eXControllerCodes@@@Z [HP3 thunk 0x10001f23, body 0x1001b110]
        static bool ComponentXControllerEvent(UEObject c, byte id, byte code, IUE2GuiScript script)
            => Byte(c, "MenuState") == 2 && DelegateBound(c, "__OnXControllerEvent__Delegate")
               && UEValue.ToBool(script.Delegate(c, "OnXControllerEvent", id, code));

        // Its own component body, then every control in order; none: the focused control's Links[code - 12] (a byte index;
        // Links has 4 entries, the rest reads past it) gets SetFocus(None).
        // Original: GUI.dll ?XControllerEvent@UGUIMultiComponent@@UAEHHW4eXControllerCodes@@@Z [HP3 thunk 0x10001faf, body 0x1001b790]
        static bool MultiXControllerEvent(UEObject c, byte id, byte code, IUE2GuiScript script)
        {
            if (ComponentXControllerEvent(c, id, code, script)) return true;
            for (int i = 0; i < Count(c, "Controls"); i++)
                if (XControllerEvent(NotNull(At(c, "Controls", i), $"Controls({i})"), id, code, script)) return true;
            if (O(c, "FocusedControl") is not { } f) return false;
            int li = (byte)(code - 12);
            if (li >= 4) throw new NotSupportedException($"GUIMultiComponent::XControllerEvent: code {code} reads Links({li}) past the array (gamepad only)");
            if (Elem(f, "Links", li) is not UEObject link) return false;
            script.Event(link, "SetFocus", (UEObject)null);
            return true;
        }

        // Original: GUI.dll ?RawXController@UGUIComponent@@UAEHHAAE0M@Z [HP3 thunk 0x100016e0, body 0x1001b1f0]
        static bool RawXController(UEObject c, byte id, UE2Ref<byte> key, UE2Ref<byte> action, float axis, IUE2GuiScript script)
        {
            Body(c, "RawXController", "GUIComponent");
            if (!DelegateBound(c, "__OnRawXController__Delegate")) return false;
            object[] args = { id, key.V, action.V, axis };
            bool r = UEValue.ToBool(script.Delegate(c, "OnRawXController", args));
            key.V = UEValue.AsByte(args[1]); action.V = UEValue.AsByte(args[2]);   // Axis is the body's own copy
            return r;
        }

        // vtable +0x94.
        static UEObject UnderCursor(UEObject c, float x, float y, IUE2GuiScript script)
        {
            switch (Body(c, "UnderCursor", "GUITabControl", "GUIMultiComponent", "GUIComponent"))
            {
                // Original: GUI.dll ?UnderCursor@UGUIMultiComponent@@UAEPAVUGUIComponent@@MM@Z [HP3 thunk 0x10001668, body 0x1001b8f0]
                case "GUIMultiComponent":
                    {
                        if (O(c, "FocusedControl") is { } f && UnderCursor(f, x, y, script) is { } r) return r;
                        for (int i = Count(c, "Controls"); i >= 1; i--)
                        {
                            UEObject k = NotNull(At(c, "Controls", i - 1), $"Controls({i - 1})");
                            if (B(k, "bVisible") && Byte(k, "MenuState") != 4 && UnderCursor(k, x, y, script) is { } r2) return r2;
                        }
                        return ComponentUnderCursor(c, x, y, script);
                    }
                case "GUIComponent": return ComponentUnderCursor(c, x, y, script);
                default: throw NotPorted("UnderCursor", c.Class?.Name);
            }
        }

        // Original: GUI.dll ?UnderCursor@UGUIComponent@@UAEPAV1@MM@Z [HP3 thunk 0x10002009, body 0x10017780]
        static UEObject ComponentUnderCursor(UEObject c, float x, float y, IUE2GuiScript script)
            => B(c, "bVisible") && Byte(c, "MenuState") != 4 && PerformHitTest(c, Ftol(x), Ftol(y), script) ? c : null;

        // vtable +0x74.
        static bool PerformHitTest(UEObject c, int x, int y, IUE2GuiScript script)
        {
            switch (Body(c, "PerformHitTest", "GUIPanel", "GUIPage", "GUIMultiComponent", "GUIComponent"))
            {
                // Original: GUI.dll ?PerformHitTest@UGUIPage@@UAEHHH@Z [HP3 body 0x1001bd70]
                case "GUIPage": return ComponentPerformHitTest(c, x, y, script);
                // Original: GUI.dll ?PerformHitTest@UGUIMultiComponent@@UAEHHH@Z [HP3 thunk 0x10002207, body 0x1001b310]
                case "GUIMultiComponent":
                    if (!B(c, "bVisible")) return false;
                    for (int i = 0; i < Count(c, "Controls"); i++)
                        if (PerformHitTest(NotNull(At(c, "Controls", i), $"Controls({i})"), x, y, script)) return true;
                    return ComponentPerformHitTest(c, x, y, script);
                case "GUIComponent": return ComponentPerformHitTest(c, x, y, script);
                default: throw NotPorted("PerformHitTest", c.Class?.Name);
            }
        }

        // bVisible, bAcceptsInput, not disabled: OnHitTest((float)x, (float)y) when bound; then Bounds[0] <= x <= Bounds[2] and
        // Bounds[1] <= y <= Bounds[3] (int against float, exact; a NaN bound fails).
        // Original: GUI.dll ?PerformHitTest@UGUIComponent@@UAEHHH@Z [HP3 thunk 0x100012e4, body 0x1001a5d0]
        static bool ComponentPerformHitTest(UEObject c, int x, int y, IUE2GuiScript script)
        {
            if (!B(c, "bVisible") || !B(c, "bAcceptsInput") || Byte(c, "MenuState") == 4) return false;
            if (DelegateBound(c, "__OnHitTest__Delegate")) script.Delegate(c, "OnHitTest", (float)x, (float)y);
            X87Ext xs = X(x), ys = X(y);
            if ((Fcom(xs, X(ElemF(c, "Bounds", 0))) & 1) != 0 || Jp(Fcom(xs, X(ElemF(c, "Bounds", 2))), 0x41)) return false;
            if ((Fcom(ys, X(ElemF(c, "Bounds", 1))) & 1) != 0 || Jp(Fcom(ys, X(ElemF(c, "Bounds", 3))), 0x41)) return false;
            return true;
        }

        // vtable +0x98: pressed and capturing the mouse: OnCapturedMouseMove((float)dx, (float)dy), else 0.
        // Original: GUI.dll ?MouseMove@UGUIComponent@@UAEHHH@Z [HP3 thunk 0x1000201d, body 0x1001af20]
        static bool MouseMove(UEObject c, int dx, int dy, IUE2GuiScript script)
        {
            string b = Body(c, "MouseMove", "GUISplitter", "GUIMultiColumnListHeader", "GUIComponent");
            if (b != "GUIComponent") throw NotPorted("MouseMove", b);
            return Byte(c, "MenuState") == 3 && B(c, "bCaptureMouse") && UEValue.ToBool(script.Delegate(c, "OnCapturedMouseMove", (float)dx, (float)dy));
        }

        // vtable +0xa4: UGUIComponent's returns 0.
        // Original: GUI.dll ?MouseHover@UGUIComponent@@UAEHXZ [HP3 thunk 0x10001965, body 0x10017580]
        static bool MouseHover(UEObject c)
        {
            string b = Body(c, "MouseHover", "GUISplitter", "GUIMultiColumnListHeader", "GUIComponent");
            if (b != "GUIComponent") throw NotPorted("MouseHover", b);
            return false;
        }

        static readonly string[] MouseOverriders = { "GUITabButton", "GUITabControl", "GUISplitter", "GUIMultiColumnListHeader", "GUIPage", "GUIMultiComponent", "GUIComponent" };

        // vtable +0x9c.
        static bool CompMousePressed(UEObject c, bool repeat, IUE2GuiScript script)
        {
            switch (Body(c, "MousePressed", MouseOverriders))
            {
                // Original: GUI.dll ?MousePressed@UGUIPage@@UAEHH@Z [HP3 thunk 0x1000223e, body 0x1001c130]
                case "GUIPage":
                    {
                        if (MultiMousePressed(c, repeat, script)) return true;
                        UEObject ctl = NotNull(O(c, "Controller"), "Controller");
                        if (!PerformHitTest(c, Ftol(F(ctl, "MouseX")), Ftol(F(ctl, "MouseY")), script)) return false;
                        if (O(NotNull(O(c, "Controller"), "Controller"), "FocusedControl") is { } fc) NativeInvalidate(fc, c, script);
                        return true;
                    }
                case "GUIMultiComponent": return MultiMousePressed(c, repeat, script);
                case "GUIComponent": return ComponentMousePressed(c, repeat, script);
                default: throw NotPorted("MousePressed", c.Class?.Name);
            }
        }

        // Original: GUI.dll ?MousePressed@UGUIMultiComponent@@UAEHH@Z [HP3 thunk 0x100018a2, body 0x1001bb40]
        static bool MultiMousePressed(UEObject c, bool repeat, IUE2GuiScript script)
        {
            if (O(c, "FocusedControl") is { } f && CompMousePressed(f, repeat, script)) return true;
            int n = Count(c, "Controls");
            for (int i = n - 1; i >= 0; i--)
            {
                UEObject k = NotNull(At(c, "Controls", i), $"Controls({i})");
                if (ReferenceEquals(k, O(c, "FocusedControl"))) continue;
                if (CompMousePressed(k, repeat, script)) return true;
            }
            return false;
        }

        // Hit at (ftol MouseX, ftol MouseY) of the controller: SetFocus(None), MenuStateChange(MSAT_Pressed), OnMousePressed
        // (bound), and with bRepeatClick the click sound and OnClick (bound).
        // Original: GUI.dll ?MousePressed@UGUIComponent@@UAEHH@Z [HP3 thunk 0x10001212, body 0x1001ad70]
        static bool ComponentMousePressed(UEObject c, bool repeat, IUE2GuiScript script)
        {
            UEObject ctl = NotNull(O(c, "Controller"), "Controller");
            if (!PerformHitTest(c, Ftol(F(ctl, "MouseX")), Ftol(F(ctl, "MouseY")), script)) return false;
            script.Event(c, "SetFocus", (UEObject)null);
            script.Event(c, "MenuStateChange", (byte)3);
            if (DelegateBound(c, "__OnMousePressed__Delegate")) script.Delegate(c, "OnMousePressed", c, repeat);
            if (B(c, "bRepeatClick"))
            {
                PlayClickSound(NotNull(O(c, "Controller"), "Controller"), Byte(c, "OnClickSound"), script);
                if (DelegateBound(c, "__OnClick__Delegate")) script.Delegate(c, "OnClick", c);
            }
            return true;
        }

        // vtable +0xa0.
        static bool CompMouseReleased(UEObject c, IUE2GuiScript script)
        {
            switch (Body(c, "MouseReleased", MouseOverriders))
            {
                // Original: GUI.dll ?MouseReleased@UGUIPage@@UAEHXZ [HP3 thunk 0x10001fff, body 0x1001c250]
                case "GUIPage":
                    {
                        if (MultiMouseReleased(c, script)) return true;
                        UEObject ctl = NotNull(O(c, "Controller"), "Controller");
                        return PerformHitTest(c, Ftol(F(ctl, "MouseX")), Ftol(F(ctl, "MouseY")), script);
                    }
                case "GUIMultiComponent": return MultiMouseReleased(c, script);
                case "GUIComponent": return ComponentMouseReleased(c, script);
                default: throw NotPorted("MouseReleased", c.Class?.Name);
            }
        }

        // Original: GUI.dll ?MouseReleased@UGUIMultiComponent@@UAEHXZ [HP3 thunk 0x10001c12, body 0x1001bc60]
        static bool MultiMouseReleased(UEObject c, IUE2GuiScript script)
        {
            if (O(c, "FocusedControl") is { } f && CompMouseReleased(f, script)) return true;
            int n = Count(c, "Controls");
            for (int i = n - 1; i >= 0; i--)
            {
                UEObject k = NotNull(At(c, "Controls", i), $"Controls({i})");
                if (ReferenceEquals(k, O(c, "FocusedControl"))) continue;
                if (CompMouseReleased(k, script)) return true;
            }
            return false;
        }

        // A pressed visible control goes back to focused (its multi-component owner's FocusedControl) or normal; without
        // bRequireReleaseClick it must still be hit; without bRepeatClick: the click sound, a double click (OnDblClick bound,
        // appSeconds() < LastClickTime + DblClickWindow, the click at the same ftol'd mouse position) or OnClick (raised
        // unconditionally) and the controller's LastClickX / Y / Time.
        // Original: GUI.dll ?MouseReleased@UGUIComponent@@UAEHXZ [HP3 thunk 0x100012c1, body 0x10022b60]
        static bool ComponentMouseReleased(UEObject c, IUE2GuiScript script)
        {
            if (Byte(c, "MenuState") == 3 && B(c, "bVisible"))
            {
                UEObject mo = O(c, "MenuOwner");
                if (!IsMultiObj(mo)) script.Event(c, "MenuStateChange", (byte)0);
                else script.Event(c, "MenuStateChange", ReferenceEquals(O(mo, "FocusedControl"), c) ? (byte)2 : (byte)0);
            }
            if (!B(c, "bRequireReleaseClick"))
            {
                UEObject ctl = NotNull(O(c, "Controller"), "Controller");
                if (!PerformHitTest(c, Ftol(F(ctl, "MouseX")), Ftol(F(ctl, "MouseY")), script)) return false;
            }
            if (B(c, "bRepeatClick")) return true;
            if (O(c, "Controller") is { } k) PlayClickSound(k, Byte(c, "OnClickSound"), script);
            if (DelegateBound(c, "__OnDblClick__Delegate"))
            {
                UEObject ctl = NotNull(O(c, "Controller"), "Controller");
                X87Ext now = X87Ext.From(script.AppSeconds());
                X87Ext until = R(X(F(ctl, "LastClickTime")) + X(F(ctl, "DblClickWindow")));
                if ((Fcom(until, now) & 0x41) == 0
                    && !Jp(Fcom(X(I(ctl, "LastClickX")), X(F(ctl, "MouseX"))), 0x44)
                    && !Jp(Fcom(X(I(ctl, "LastClickY")), X(F(ctl, "MouseY"))), 0x44))
                {
                    script.Delegate(c, "OnDblClick", c);
                    if (O(c, "Controller") is { } k2) { k2.SetProp("LastClickX", -1); k2.SetProp("LastClickY", -1); k2.SetProp("LastClickTime", 0f); }
                    return true;
                }
            }
            script.Delegate(c, "OnClick", c);
            if (O(c, "Controller") is { } k3)
            {
                k3.SetProp("LastClickX", Ftol(F(k3, "MouseX")));
                UEObject k4 = O(c, "Controller");
                k4.SetProp("LastClickY", Ftol(F(k4, "MouseY")));
                O(c, "Controller").SetProp("LastClickTime", (float)script.AppSeconds());
            }
            return true;
        }

        // vtable +0xbc: OnInvalidate(Who) (ProcessDelegate, unconditional); a multi-component passes it to its FocusedControl.
        // Original: GUI.dll ?NativeInvalidate@UGUIComponent@@UAEXPAV1@@Z [HP3 thunk 0x1000141f, body 0x1001b2d0]
        // Original: GUI.dll ?NativeInvalidate@UGUIMultiComponent@@UAEXPAVUGUIComponent@@@Z [HP3 thunk 0x10001a69, body 0x1001ba00]
        static void NativeInvalidate(UEObject c, UEObject who, IUE2GuiScript script)
        {
            string b = Body(c, "NativeInvalidate", "GUIMultiComponent", "GUIComponent");
            script.Delegate(c, "OnInvalidate", who);
            if (b == "GUIMultiComponent" && O(c, "FocusedControl") is { } f) NativeInvalidate(f, who, script);
        }
    }
}
