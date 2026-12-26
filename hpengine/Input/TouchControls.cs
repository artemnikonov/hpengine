// NOT ORIGINAL (iOS and opt-in Linux): on-screen touch controls. They are a virtual gamepad: touches become the raw pad state
// SdlGamepad reports (sticks, South/West/Start buttons), merged with a connected physical pad, and Core's gamepad support
// (HP1.Core UEInput.Gamepad.cs) turns that into the game's input exactly as for a real pad. Nothing here reads or
// writes Core state; the overlay is frontend drawing only.
//
//   left part of the screen   floating movement stick (left stick) where the finger lands
//   right part of the screen  floating camera stick (right stick); in menus it moves the cursor, as a pad's does.
//                             Touch and hold still for a moment, then drag (in a spell lesson, any touch at once): the finger is the PC mouse with its left
//                             button held (DefUser.ini LeftMouse=AltFire, Cast): the spell lesson's wand follows the finger,
//                             so the pattern can be traced by dragging along it.
//   bottom right              Jump (South / A) and Cast (West / X); in menus A clicks
//   top left                  Menu (Start / Escape)
//
// Linux (--touch-controls, or by itself when SDL reports a touch screen and a gamepad is connected at start — a Steam Deck):
// with a physical gamepad no stick or button is drawn or sent; a finger taps menus and draws the spell lesson. In the lesson
// the wand is first brought under the finger (WorldFrame.PointerTracePoint: where Core says the wand is on the screen), so
// the figure on the screen is traced where it is drawn. A compositor may hand the screen over as a mouse instead (gamescope's
// default for a game: it moves its pointer to the finger and presses the left button). Under Xwayland that motion comes
// from the device "xwayland-pointer", the pointer's absolute position, which SDL's relative mode turns into "relative"
// motion in the device's 0..65535 units (about 51 per pixel across 1280): as mouse travel it throws the wand to the edge.
// So that device's motion never reaches the game's mouse path; a press that follows it is a touch and is followed by the
// pointer's position (PointerButton / FollowPointer): the wand under it in the lesson (the left button is the game's own
// AltFire, which draws), a tap in a menu (also a menu opened during the lesson: the frame then says no tracing). A mouse's
// motion comes from another device and is left alone.
//
// All on the window thread: Feed from the event loop, Read through the pad read, AppendOverlay while building the frame.
using System;
using System.Collections.Generic;
using HP1.UEScript;
using HPEngine.Hud;
using SDL;

namespace HPEngine.Input
{
    public static class TouchControls
    {
        static readonly bool Ios = OperatingSystem.IsIOS();
        internal static bool LinuxEnabled { get; set; }
        public static bool Enabled => Ios || LinuxEnabled;
        // Texture key the HUD pass resolves to its generated anti-aliased disc (SdlHudPass.HudTexture).
        public const string CircleTexture = "$touch-circle";

        enum Role { Move, Look, Draw, Jump, Cast, Menu, Pointer, None }
        sealed class Finger { public Role Role; public float OX, OY, X, Y; public long Down; public bool Moved; }

        // Draw: a right-side finger that stayed within HoldSlop of where it landed for HoldSeconds. Its motion is sent as
        // mouse counts (MouseMotion -> InputStage.OnMouseMotion -> the MouseX/MouseY axes), so the game scales it exactly as
        // it scales a mouse, MouseSensitivity included. Counts per screen pixel are chosen so that at the shipped default
        // sensitivity the lesson wand stays under the finger; a player's other MouseSensitivity then moves the wand faster
        // or slower than the finger, as it does with a mouse. One count moves the wand, per frame (dt cancels):
        //   DefUser.ini MouseX/MouseY=Axis aMouseX/aMouseY Speed=6.0     x 6.0
        //   UInput::Exec AXIS, action Axis: += Delta*Speed*0.01            x 0.01   (UEInput.cs; Engine.dll.c:251629..251662)
        //   UInput::ReadInput: input floats x 20/dt                        x 20/dt  (UEInput.ReadInput, HP1 0x103A5BA0)
        //   PlayerPawn.PlayerInput: x MouseSensitivity x DesiredFOV x 0.01111 (default 3, 90), SmoothMouseX ~ aMouseX
        //   SpellLearnTrigger.uc:604-605: WandX/Y += SmoothMouseX/Y x 30 x dt / 64000
        // and the wand is drawn at WandX x FOVRatio (0.8) x WandDist at FOV 90 with the 4:3 vertical field kept (Hor+), so
        // one wand unit is 0.8 x (H/2) / 0.75 = 0.533 H pixels.
        // ponytail: the defaults (Speed 6, MouseSensitivity 3, DesiredFOV 90, FOVRatio 0.8) are the shipped values, not read
        // from the player's ini or the lesson actor; a mod that changes them shifts the finger-to-wand ratio at the default.
        const double HoldSeconds = 0.2;
        static float HoldSlop => 0.02f * Unit;
        const float WandPerCountAtDefault = 6.0f * 0.01f * 20f * 3f * (90f * 0.01111f) * 30f / 64000f;   // = 0.0016873
        static float MousePerPixel => 1f / (0.8f * 0.5f / 0.75f * Unit * WandPerCountAtDefault);
        public static Action<float, float> MouseMotion;
        // Without direct control (a menu, a cut-scene): a finger is the menu's mouse at that point (InputStage.OnMenuTouch ->
        // Core UEInput.MenuTap, which does nothing when no menu is open): down, moved (null), up. Window pixels.
        public static Action<float, float, bool?> MenuPointer;
        // Linux: the OS pointer in window pixels, read when asked (SDL_GetGlobalMouseState less the window's corner); null
        // when it cannot be read. Only for a screen that arrives as a mouse.
        public static Func<(float X, float Y)?> Pointer;
        // Linux: SDL's name of a mouse device (SDL_GetMouseNameForID); null when there is none.
        public static Func<uint, string> MouseName;
        public static Action<string> Log = Console.WriteLine;
        // How the lesson's touches arrived, for the run log and the tests: "finger", "pointer" (a touch as a mouse, followed by
        // the pointer's position), "mouse" (a mouse with relative motion: left to the game's mouse path).
        internal static string LessonTouchKind { get; private set; }
        // The frame's WorldFrame.PointerTracing (a spell lesson): every touch but Menu draws at once, and no sticks or
        // buttons are drawn over the lesson.
        static bool _tracing;
        // The frame's WorldFrame.PlayerControl: the sticks and Jump/Cast work only while the player directly controls Harry
        // (not in a cut-scene, menu, pause or lesson). Menu stays usable everywhere: without a pad it is the only way to the menu.
        static bool _control;
        // The frame's WorldFrame.PointerTracePoint in window pixels: where the lesson's wand is drawn.
        static bool _wandValid;
        static float _wandX, _wandY;
        // A touch that arrives as a mouse (Linux): where the last mouse motion came from, the pointer when the left button is
        // up, and the press being followed (the lesson's stroke or a menu tap; its last pointer position).
        enum Origin { Unknown, Compositor, Mouse }
        static Origin _lastMotion;
        static (float X, float Y)? _pointerIdle;
        static bool _leftDown, _pointerDraw, _pointerMenu, _loggedFinger, _pressLogged;
        static (float X, float Y) _pointerLast;
        static readonly Dictionary<uint, bool> _compositorPointer = new();
        // The run log's record of the first lesson presses that arrive as a mouse: every raw mouse event of the press and
        // the three before it.
        const int LoggedPresses = 3, LoggedEventsPerPress = 30;
        static int _lessonPresses, _menuPresses, _pressEventsLeft, _pressEventsUnprinted;
        static readonly Queue<string> _recentEvents = new();

        static readonly Dictionary<(ulong Device, ulong Finger), Finger> _fingers = new();
        static int _w = 1, _h = 1;
        static bool _physicalPad;
        static bool _touchUsed;
        // Linux, turned on by itself (not by --touch-controls): never an on-screen gamepad, also if the gamepad goes away.
        internal static bool LinuxVirtualPad { get; set; } = true;
        static bool VirtualControls => !LinuxEnabled || (LinuxVirtualPad && !_physicalPad);

        // Layout in pixels from the screen size; the unit is the screen height.
        static float Unit => _h;
        static float StickRadius => 0.12f * Unit;
        static (float X, float Y, float R) JumpButton => (_w - 0.14f * Unit, _h - 0.15f * Unit, 0.085f * Unit);
        static (float X, float Y, float R) CastButton => (_w - 0.34f * Unit, _h - 0.13f * Unit, 0.075f * Unit);
        static (float X, float Y, float R) MenuButton => (0.07f * Unit, 0.07f * Unit, 0.045f * Unit);
        static (float X, float Y) MoveRest => (0.22f * Unit, _h - 0.24f * Unit);
        static float MoveZoneRight => _w * 0.4f;

        public static void Resize(int w, int h) { if (w > 0 && h > 0) { _w = w; _h = h; } }

        static bool Inside((float X, float Y, float R) b, float x, float y)
        {
            float dx = x - b.X, dy = y - b.Y, r = b.R * 1.25f;   // a little larger than drawn: fingers are imprecise
            return dx * dx + dy * dy <= r * r;
        }

        // True: the event is the touch path's alone and must not reach the game's own input (InputStage).
        public static bool Feed(in SDL_Event e) => Feed(e, SdlGamepad.IsConnected);

        internal static unsafe bool Feed(in SDL_Event e, Func<bool> physicalPadConnected)
        {
            if (!Enabled) return false;
            var type = (SDL_EventType)e.type;
            if (type == SDL_EventType.SDL_EVENT_MOUSE_MOTION)
                return LinuxEnabled && PointerMotion((uint)e.motion.which, e.motion.x, e.motion.y, e.motion.xrel, e.motion.yrel);
            if (type is SDL_EventType.SDL_EVENT_MOUSE_BUTTON_DOWN or SDL_EventType.SDL_EVENT_MOUSE_BUTTON_UP)
                return LinuxEnabled && PointerButton((uint)e.button.which, e.button.button, type == SDL_EventType.SDL_EVENT_MOUSE_BUTTON_DOWN, e.button.x, e.button.y);
            if (type == SDL_EventType.SDL_EVENT_WINDOW_FOCUS_LOST)
            {
                foreach (var g in _fingers.Values) if (g.Role == Role.Pointer) MenuPointer?.Invoke(g.X, g.Y, false);   // no stuck click
                _fingers.Clear();
                EndPointerPress();
                return false;
            }
            if (type is not (SDL_EventType.SDL_EVENT_FINGER_DOWN or SDL_EventType.SDL_EVENT_FINGER_MOTION
                or SDL_EventType.SDL_EVENT_FINGER_UP or SDL_EventType.SDL_EVENT_FINGER_CANCELED)) return false;
            ulong device = LinuxEnabled ? (ulong)e.tfinger.touchID : 0;
            if (LinuxEnabled && device == ulong.MaxValue) return false;   // SDL_MOUSE_TOUCHID: generated by a mouse
            var id = (device, (ulong)e.tfinger.fingerID);
            float x = e.tfinger.x * _w, y = e.tfinger.y * _h;   // SDL gives the touch in window fractions
            switch (type)
            {
                case SDL_EventType.SDL_EVENT_FINGER_DOWN:
                    if (LinuxEnabled)
                    {
                        _touchUsed = true;
                        SetPhysicalPad(physicalPadConnected());
                    }
                    Role role = VirtualControls && Inside(MenuButton, x, y) ? Role.Menu
                        : _tracing ? Role.Draw
                        : !_control ? Role.Pointer
                        : !VirtualControls ? Role.None
                        : Inside(JumpButton, x, y) ? Role.Jump
                        : Inside(CastButton, x, y) ? Role.Cast
                        : x < MoveZoneRight ? Role.Move : Role.Look;
                    if (LinuxEnabled && (role == Role.None || _fingers.ContainsKey(id)
                        || ((role is Role.Pointer or Role.Draw) && (Held(Role.Pointer) || Held(Role.Draw))))) break;
                    _fingers[id] = new Finger { Role = role, OX = x, OY = y, X = x, Y = y, Down = System.Diagnostics.Stopwatch.GetTimestamp() };
                    if (role == Role.Pointer) MenuPointer?.Invoke(x, y, true);
                    if (LinuxEnabled && role == Role.Draw && _tracing)
                    {
                        if (!_loggedFinger) { _loggedFinger = true; Log($"[Touch] lesson: the first touch arrived as finger events (touch device {device}) at {x:F0},{y:F0}; wand {(_wandValid ? $"at {_wandX:F0},{_wandY:F0}" : "not placed yet")}"); }
                        LessonTouchKind = "finger";
                        WandUnder(x, y);
                    }
                    break;
                case SDL_EventType.SDL_EVENT_FINGER_MOTION:
                    if (_fingers.TryGetValue(id, out var f))
                    {
                        if (f.Role == Role.Look && !f.Moved && HeldStill(f) && (!LinuxEnabled || !Held(Role.Draw))) f.Role = Role.Draw;
                        if (f.Role == Role.Draw) MouseMotion?.Invoke((x - f.X) * MousePerPixel, (y - f.Y) * MousePerPixel);
                        else if (f.Role == Role.Pointer) MenuPointer?.Invoke(x, y, null);
                        else if (MathF.Abs(x - f.OX) > HoldSlop || MathF.Abs(y - f.OY) > HoldSlop) f.Moved = true;
                        f.X = x; f.Y = y;
                    }
                    break;
                default:
                    if (_fingers.TryGetValue(id, out var up) && up.Role == Role.Pointer) MenuPointer?.Invoke(x, y, false);
                    _fingers.Remove(id);
                    break;
            }
            return false;
        }

        // The lesson's wand goes under the point (window pixels): its distance from the wand as mouse motion, so the game's
        // mouse path moves it there in the next tick. Without a wand in the frame nothing is sent (the drag is then relative).
        static void WandUnder(float x, float y)
        {
            if (_wandValid) MouseMotion?.Invoke((x - _wandX) * MousePerPixel, (y - _wandY) * MousePerPixel);
        }

        // Xwayland's device of the pointer's absolute position (xserver hw/xwayland/xwayland-input.c: "xwayland-pointer", with
        // the seat's number after a colon in SDL's list; a mouse's travel comes from "xwayland-relative-pointer"). Motion a
        // compositor makes by placing its pointer (a touch handed over as a mouse) arrives from it alone.
        static bool CompositorPointer(uint which)
        {
            if (_compositorPointer.TryGetValue(which, out bool known)) return known;
            string name = MouseName?.Invoke(which);
            return _compositorPointer[which] = name == "xwayland-pointer" || (name?.StartsWith("xwayland-pointer:", StringComparison.Ordinal) ?? false);
        }

        const uint TouchMouse = uint.MaxValue;   // SDL_TOUCH_MOUSEID: SDL's own synthesis from a finger

        // Linux, mouse motion. From the compositor's pointer device it is the pointer being placed, not travel: kept from the
        // game's mouse path (true), and a followed press moves with the pointer. From a mouse: the game's, and a followed
        // press is a mouse's after all.
        static bool PointerMotion(uint which, float x, float y, float xrel, float yrel)
        {
            if (which == TouchMouse) return false;
            bool compositor = CompositorPointer(which);
            if (compositor) { _lastMotion = Origin.Compositor; FollowPointer(); }
            else if (xrel != 0f || yrel != 0f)
            {
                _lastMotion = Origin.Mouse;
                if (_pointerDraw) { _pointerDraw = false; LessonTouchKind = "mouse"; }
            }
            Record("motion", which, 0, x, y, xrel, yrel, compositor ? "the compositor's pointer, kept from the game's mouse path" : "a mouse, the game's");
            return compositor;
        }

        // Linux, the left button. A press is a touch when the last motion came from the compositor's pointer device, or,
        // before any motion at all, when the pointer is not where it rested. In the lesson the wand goes under the pointer and
        // follows it until the button is up (the button itself stays the game's: it draws); in a menu the press is a tap at
        // the pointer (true: the game's own click at its menu cursor would be a second one); with direct control nothing.
        static bool PointerButton(uint which, int button, bool down, float x, float y)
        {
            if (which == TouchMouse || button != 1) return false;
            bool consumed = false, logged = false;
            string verdict = "the game's";
            _leftDown = down;
            if (!down)
            {
                consumed = _pointerMenu;
                if (_pressLogged)
                {
                    if (_pressEventsUnprinted > 0) Log($"[Touch] lesson press {_lessonPresses}: {_pressEventsUnprinted} more events not printed");
                    _pressEventsLeft = 1;
                    Record("button up", which, button, x, y, 0f, 0f, _pointerDraw ? "the stroke ends" : verdict);
                    _pressLogged = false;
                    logged = true;
                }
                EndPointerPress();
            }
            else if (Pointer?.Invoke() is { } p && !Held(Role.Draw) && !Held(Role.Pointer))
            {
                bool touch = _lastMotion == Origin.Compositor
                    || (_lastMotion == Origin.Unknown && _pointerIdle is { } idle && (idle.X != p.X || idle.Y != p.Y));
                if (_tracing)
                {
                    LessonTouchKind = touch ? "pointer" : "mouse";
                    verdict = touch ? "a touch handed over as a mouse: the wand goes under the pointer and follows it" : "a mouse, left to the game's mouse path";
                    if (_lessonPresses < LoggedPresses)
                    {
                        _lessonPresses++;
                        Log($"[Touch] lesson press {_lessonPresses}: last motion from {_lastMotion}, pointer rested at {(_pointerIdle is { } q ? $"{q.X:F0},{q.Y:F0}" : "?")}; the events before it:");
                        while (_recentEvents.Count > 0) Log($"[Touch] lesson press {_lessonPresses}:   earlier {_recentEvents.Dequeue()}");
                        _pressLogged = true; _pressEventsLeft = LoggedEventsPerPress; _pressEventsUnprinted = 0;
                    }
                }
                if (!_tracing && !_control && _menuPresses < LoggedPresses)
                {
                    _menuPresses++;
                    Log($"[Touch] menu press {_menuPresses}: button down which={which} '{MouseName?.Invoke(which) ?? "?"}', last motion from {_lastMotion}, "
                        + $"pointer rested at {(_pointerIdle is { } q ? $"{q.X:F0},{q.Y:F0}" : "?")}, pointer {p.X:F0},{p.Y:F0} (window pixels): "
                        + (touch ? "a touch handed over as a mouse: a tap there, the menu cursor goes under it ([MenuTap] has the menu's units)" : "a mouse, the game's own click"));
                }
                if (touch)
                {
                    _pointerLast = p;
                    if (_tracing) { _pointerDraw = true; WandUnder(p.X, p.Y); }
                    else if (!_control) { _pointerMenu = consumed = true; MenuPointer?.Invoke(p.X, p.Y, true); }
                }
            }
            if (!logged) Record(down ? "button down" : "button up", which, button, x, y, 0f, 0f, verdict);
            return consumed;
        }

        static void EndPointerPress()
        {
            if (_pointerMenu) MenuPointer?.Invoke(_pointerLast.X, _pointerLast.Y, false);
            _pointerMenu = _pointerDraw = false;
        }

        // The followed press goes where the pointer went since it was last read.
        static void FollowPointer()
        {
            if (!(_pointerDraw || _pointerMenu) || Pointer?.Invoke() is not { } p || (p.X == _pointerLast.X && p.Y == _pointerLast.Y)) return;
            if (_pointerDraw) MouseMotion?.Invoke((p.X - _pointerLast.X) * MousePerPixel, (p.Y - _pointerLast.Y) * MousePerPixel);
            else MenuPointer?.Invoke(p.X, p.Y, null);
            _pointerLast = p;
        }

        // Before the events are polled: a followed press's travel; with the left button up, where the pointer rests.
        static void PollPointer()
        {
            if (!LinuxEnabled) return;
            if (_pointerDraw && !_tracing) _pointerDraw = false;
            if (_pointerMenu && (_tracing || _control)) EndPointerPress();
            if (_pointerDraw || _pointerMenu) FollowPointer();
            else if (!_leftDown) _pointerIdle = Pointer?.Invoke();
        }

        // The run log of a lesson press that arrives as a mouse (the first LoggedPresses of a run): the raw event as SDL
        // gave it, the device, the OS pointer and the wand at that moment, and what was done with it.
        static void Record(string kind, uint which, int button, float x, float y, float xrel, float yrel, string verdict)
        {
            if (!_tracing || (!_pressLogged && _lessonPresses >= LoggedPresses)) return;
            if (_pressLogged && _pressEventsLeft == 0) { _pressEventsUnprinted++; return; }
            var p = Pointer?.Invoke();
            string line = $"{kind} which={which} '{MouseName?.Invoke(which) ?? "?"}'{(button != 0 ? $" button={button}" : "")} at {x:F1},{y:F1} rel {xrel:F1},{yrel:F1}; "
                + $"pointer {(p is { } g ? $"{g.X:F0},{g.Y:F0}" : "?")}, wand {(_wandValid ? $"{_wandX:F0},{_wandY:F0}" : "?")}: {verdict}";
            if (_pressLogged) { _pressEventsLeft--; Log($"[Touch] lesson press {_lessonPresses}: {line}"); }
            else { _recentEvents.Enqueue(line); if (_recentEvents.Count > 3) _recentEvents.Dequeue(); }
        }

        static bool HeldStill(Finger f) =>
            (System.Diagnostics.Stopwatch.GetTimestamp() - f.Down) >= HoldSeconds * System.Diagnostics.Stopwatch.Frequency;

        // A right-side finger that has not moved becomes a drawing finger once held long enough, also without a motion event.
        static void PromoteHeld()
        {
            foreach (var f in _fingers.Values)
                if (f.Role == Role.Look && !f.Moved && HeldStill(f) && (!LinuxEnabled || !Held(Role.Draw))) f.Role = Role.Draw;
        }

        static (float X, float Y) Stick(Role role)
        {
            foreach (var f in _fingers.Values)
            {
                if (f.Role != role) continue;
                float dx = (f.X - f.OX) / StickRadius, dy = (f.Y - f.OY) / StickRadius;
                float len = MathF.Sqrt(dx * dx + dy * dy);
                if (len > 1f) { dx /= len; dy /= len; }
                return (dx, dy);
            }
            return (0f, 0f);
        }

        static bool Held(Role role)
        {
            foreach (var f in _fingers.Values) if (f.Role == role) return true;
            return false;
        }

        static short Axis(float v) => (short)Math.Clamp((int)MathF.Round(v * 32767f), -32767, 32767);

        static void SetPhysicalPad(bool connected)
        {
            if (LinuxEnabled && connected && !_physicalPad)
                foreach (var f in _fingers.Values)
                    if (f.Role is Role.Move or Role.Look or Role.Jump or Role.Cast or Role.Menu || (f.Role == Role.Draw && !_tracing))
                        f.Role = Role.None;
            _physicalPad = connected;
        }

        // The pad read Core polls: a physical pad's state with the touches merged in (a touched stick replaces that pad
        // stick, buttons add). The virtual pad keeps Core polling menu taps even with no physical gamepad.
        public static bool Read(out UEInput.GamepadState s)
        {
            bool connected = SdlGamepad.Read(out s);
            return MergeGamepad(connected, ref s);
        }

        internal static bool MergeGamepad(bool connected, ref UEInput.GamepadState s)
        {
            SetPhysicalPad(connected);
            if (!Enabled || (LinuxEnabled && (!_touchUsed || (!LinuxVirtualPad && !_physicalPad && !Held(Role.Draw))))) return _physicalPad;
            if (!_physicalPad) { s = default; s.Type = "SDL_GAMEPAD_TYPE_STANDARD"; s.Faces = "A B X Y"; }
            var (mx, my) = Stick(Role.Move);
            if (mx != 0f || my != 0f) { s.LeftX = Axis(mx); s.LeftY = Axis(my); }   // SDL axes: +Y is down, as the screen
            PromoteHeld();
            var (lx, ly) = Stick(Role.Look);
            if (lx != 0f || ly != 0f) { s.RightX = Axis(lx); s.RightY = Axis(ly); }
            if (Held(Role.Jump)) s.Buttons |= 1u << UEInput.PadSouth;
            if (Held(Role.Cast) || Held(Role.Draw)) s.Buttons |= 1u << UEInput.PadWest;   // drawing holds Cast
            if (Held(Role.Menu)) s.Buttons |= 1u << UEInput.PadStart;
            return true;
        }

        static void Disc(List<HudQuad> quads, float x, float y, float r, float red, float green, float blue, float a) =>
            quads.Add(new HudQuad(x - r, y - r, x + r, y + r, 0, 0, 1, 1, red, green, blue, a,
                HudBlend.AlphaBlend, false, CircleTexture, HudQuadSource.Fill, -1, smooth: true));

        // Linux updates this before polling events, while the Core thread is idle, so a release can be queued safely.
        internal static void UpdateContext(int w, int h, bool tracing, bool control, HP1.UEScript.TracePoint wand = default, float fovAngle = 0f)
        {
            Resize(w, h);
            // The wand on the screen: the frame camera's horizontal field over the window's width (square pixels).
            _wandValid = wand.Valid && fovAngle > 0f && fovAngle < 180f;
            if (_wandValid)
            {
                float perTangent = UESceneNode.ProjZOf(_w, fovAngle, false);   // Core's projection distance for this width and field
                _wandX = _w * 0.5f + wand.X * perTangent; _wandY = _h * 0.5f - wand.Y * perTangent;
            }
            if (LinuxEnabled)
                foreach (var f in _fingers.Values)
                {
                    if (f.Role == Role.Pointer && (tracing || control))
                    {
                        MenuPointer?.Invoke(f.X, f.Y, false);
                        f.Role = Role.None;
                    }
                    else if (f.Role == Role.Draw && _tracing != tracing) f.Role = Role.None;
                }
            _tracing = tracing; _control = control;
            PollPointer();
            // Control lost (a cut-scene started, the menu opened): a held stick or button lets go.
            if (!control)
                foreach (var g in _fingers.Values)
                    if (g.Role is Role.Move or Role.Look or Role.Jump or Role.Cast) g.Role = Role.None;
        }

        // Drawn over the frame's 2D layer.
        public static void AppendOverlay(List<HudQuad> quads, int w, int h, bool tracing, bool control)
        {
            if (!LinuxEnabled) UpdateContext(w, h, tracing, control);
            if (!Enabled || (LinuxEnabled ? !_touchUsed || !VirtualControls : _physicalPad && _fingers.Count == 0)) return;
            if (tracing || !control)
            {
                foreach (var g in _fingers.Values)
                    if (g.Role == Role.Draw) Disc(quads, g.X, g.Y, 0.05f * Unit, 0.45f, 0.6f, 1f, 0.45f);
                var m = MenuButton;
                Disc(quads, m.X, m.Y, m.R, 1, 1, 1, Held(Role.Menu) ? 0.5f : 0.2f);
                return;
            }
            foreach (var role in new[] { Role.Move, Role.Look })
            {
                Finger f = null;
                foreach (var g in _fingers.Values) if (g.Role == role) { f = g; break; }
                if (f is null)
                {
                    if (role == Role.Move) Disc(quads, MoveRest.X, MoveRest.Y, StickRadius, 1, 1, 1, 0.12f);   // where to touch
                    continue;
                }
                var (sx, sy) = Stick(role);
                Disc(quads, f.OX, f.OY, StickRadius, 1, 1, 1, 0.15f);
                Disc(quads, f.OX + sx * StickRadius, f.OY + sy * StickRadius, StickRadius * 0.45f, 1, 1, 1, 0.35f);
            }
            foreach (var g in _fingers.Values)   // a drawing finger: a blue ring under it (Cast is held)
                if (g.Role == Role.Draw) Disc(quads, g.X, g.Y, 0.05f * Unit, 0.45f, 0.6f, 1f, 0.45f);
            var jump = JumpButton; var cast = CastButton; var menu = MenuButton;
            Disc(quads, jump.X, jump.Y, jump.R, 0.35f, 0.85f, 0.45f, Held(Role.Jump) ? 0.6f : 0.3f);   // Jump: green
            Disc(quads, cast.X, cast.Y, cast.R, 0.45f, 0.6f, 1f, Held(Role.Cast) ? 0.6f : 0.3f);      // Cast: blue
            Disc(quads, menu.X, menu.Y, menu.R, 1, 1, 1, Held(Role.Menu) ? 0.5f : 0.2f);              // Menu
        }
    }
}
