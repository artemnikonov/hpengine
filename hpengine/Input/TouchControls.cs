// NOT ORIGINAL (iOS and opt-in Linux): on-screen touch controls. They are a virtual gamepad: touches become the raw pad state
// SdlGamepad reports (sticks, South/West/Start buttons), merged with a connected physical pad, and Core's gamepad support
// (HP1.Core UEInput.Gamepad.cs) turns that into the game's input exactly as for a real pad. Nothing here reads or
// writes Core state; the overlay is frontend drawing only.
//
//   left part of the screen   floating movement stick (left stick) where the finger lands
//   right part of the screen  Linux: floating camera stick (right stick); in menus it moves the cursor, as a pad's does.
//                             Touch and hold still for a moment, then drag (in a spell lesson, any touch at once): the finger is the PC mouse with its left
//                             button held (DefUser.ini LeftMouse=AltFire, Cast): the spell lesson's wand follows the finger,
//                             so the pattern can be traced by dragging along it.
//                             A phone (PhoneLook, from PR #49): the finger turns the camera directly, its travel sent as
//                             mouse counts; there is no hold-then-drag there (it cast by accident under a resting
//                             finger): the mouse with Cast held is a drag that starts on the Cast button, and a drag
//                             from Jump turns the camera too. In a spell lesson any touch draws, as on Linux.
//   bottom right              Jump (South / A) and Cast (West / X); in menus A clicks
//   top right                 Menu (Start / Escape), inside the device's safe area; in both hands (TouchLayout.cs). A
//                             phone does not show it over a menu that needs no Escape (WorldFrame.MenuExit; HP3:
//                             UEHp3TouchState; author 2026-12-30): a finger there is the menu's.
//
//   below Menu                Skip, only while there is something to skip (WorldFrame.SkipButton; HP3: UEHp3TouchState):
//                             a cut-scene of HP2 / HP3, HP1's story-book page and picked-up letter, HP3's creature (leave
//                             it). It presses the pad button Core names (B = Enter in HP2 / HP3; Space: A on the story
//                             book, B on the letter). It has
//                             Menu's size and follows its place (TouchLayout.Circle; author 2026-12-29).
//
// HP2's duel (WorldFrame.DuelSpells is not 0; author 2026-12-29, design C): Jump and Cast give way to one button per duel
// spell Core names: attack (Rictusempra) in Jump's place, the shield (Expelliarmus) in Cast's, the second spell
// (Mimblewimble) above and between them (default places, derived from Jump's and Cast's, so a moved or mirrored layout
// carries them along until the player places them in the editor: TouchLayout's Attack, Second, Shield). A touch picks that spell and casts it: hold = charge,
// lift = fire, the shield in one tap. What is sent and in which order: TouchDuel.cs. They return to Jump and Cast when
// the duel ends. Each shows the game's own picture of its spell, the one the duel's spell selector draws (WorldFrame.DuelIcons,
// drawn as the frame's HUD tile of that texture is; nothing of the game is bundled) over a tinted disc.
//
// HP2's spell lesson (WorldFrame.LessonArrows; author 2026-12-30), a phone's: its lesson reads only the four direction
// keys, so four arrow buttons stand in a cross (TouchLayout's Lesson part: where the stick stands until moved, moved and
// sized as one control in the editor, kept inside the safe area) and nothing else is shown but Menu. A held arrow is the
// pad's d-pad direction held, which HP2's pad defaults bind to Button bSpellLesson* (UEInput.Gamepad.cs); two fingers are
// two keys.
//
// The controls' look (glass, metal, one tone per game) is TouchLook.cs. The buttons carry symbols (GlyphPixels: an arc
// with an arrow head for Jump, a wand for Cast, a next-track sign for Skip, an open book for Menu; no text, the same in
// every language), on Linux too (author 2026-12-29). A duel button without its spell's picture shows its number.
// On a phone's broom (HP1 and HP2; WorldFrame.PlayerOnBroom, author 2026-12-29) the two right-hand buttons
// keep place, size and look and are HP1's mouse buttons there (its DefUser.ini RightMouse=jump | Button
// bBroomBoost, LeftMouse=AltFire | Button bBroomBrake): Jump's is Boost — the pad's Boost key (RB) with Jump still
// held under it, because the Jump alias carries Button bBroomAction (the Snitch grab, the bump of Malfoy); Cast's
// is Brake — the pad's Brake key (LB), without AltFire, as on a pad. Their symbols are two chevrons right and two left (faster, slower).
// HP2's BroomHarry reads the same three bytes; its shipped mouse has no boost or brake, the pad defaults have.
//
// A phone's buttons and stick are where the player's TouchLayout puts them (the start screen's editor, TouchEditor.cs); its
// defaults are TouchLayout's, and Linux keeps the positions it had. A phone's floating stick is tethered: its origin follows a
// finger that went further than the stick's radius, so pulling back reverses at once; Linux's stays where the finger landed.
//
// A phone with a keyboard (an iPad's keyboard case; author 2026-12-29): the last input wins. A keyboard key pressed in
// play (KeyboardKey: not the system's Back, volume, media or other system keys; not a held key's repeats) puts the
// on-screen controls away: no stick or button is drawn or sent, a finger taps menus and draws the spell lesson (the state
// Linux has with a physical gamepad, VirtualControls). A finger that lands in play brings them back and already acts as
// what it landed on, as a finger does with a gamepad connected to a phone. A gamepad changes none of this. A mouse's or
// trackpad's motion or button in play does what the key does (author 2026-12-30); SDL's own mouse made from a finger or a
// pen (SDL_TOUCH_MOUSEID, SDL_PEN_MOUSEID) does not.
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
// TouchPointer=Trackpad (NOT ORIGINAL, author 2026-12-30; the idea of FTello31, PR #32): a finger does not put the pointer
// under itself. On a menu its travel moves the cursor from where it stands (nothing until it leaves HoldSlop, so a tap does
// not move it), and a tap (lifted within HoldSeconds without leaving HoldSlop) clicks at the cursor. In HP1's spell lesson
// the finger's travel moves the wand from where it is (no "under the finger" jump on Linux); a phone's lesson is that
// already. Linux with a gamepad: a finger never clicks, the pad's buttons do (A on a menu, X or the right trigger in the
// lesson: AltFire), and a drawing finger holds no Cast.
//
// All on the window thread: Feed from the event loop, Read through the pad read, AppendOverlay while building the frame.
using System;
using System.Collections.Generic;
using System.Threading;
using HP1.UEScript;
using HPEngine.Hud;
using SDL;

namespace HPEngine.Input
{
    public static partial class TouchControls
    {
        // A phone build (iOS, Android); a test turns it on in a desktop build.
        internal static bool Phone { get; set; } = UEHandheld.Device;
        internal static bool LinuxEnabled { get; set; }
        public static bool Enabled => Phone || LinuxEnabled;
        // PR #49's touch scheme, a phone's only (author 2026-12-29): the Steam Deck / Linux --touch-controls behaviour the
        // author accepted stays as it was, every difference below is behind this.
        static bool PhoneLook => !LinuxEnabled;
        // Texture key of the controls' look (TouchLook.Levels of the running game), one cell per TouchLook.Look in a row
        // (SdlHudPass.HudTexture).
        public const string LookTexture = "$touch-look";
        // Texture key of the buttons' symbols (GlyphPixels), one cell per Glyph in a row.
        public const string GlyphTexture = "$touch-glyphs";
        internal enum Glyph { None = -1, Jump, Cast, Menu, Boost, Brake, Skip, Wing, ArrowUp, ArrowDown, ArrowLeft, ArrowRight, Duel1, Duel2, Duel3 }
        internal const int GlyphCount = 14;

        enum Role { Move, Look, Draw, Jump, Cast, Menu, Skip, Spell, Arrow, Pointer, Trackpad, None }
        sealed class Finger { public Role Role; public float OX, OY, X, Y; public long Down; public bool Moved; public int Spell, Arrow; }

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
        // A phone's camera finger (PhoneLook): its travel in pixels becomes mouse counts, the game's default look speed for a
        // pad (Core's UEInput.DefaultLookSpeed, per game) x PhoneLookCountsPerHeight for a drag as long as the screen is
        // high, x the layout's Sensitivity (0.25 .. 3, the editor's slider). The game scales the counts as a mouse's
        // (MouseSensitivity, the field of view).
        // NOT ORIGINAL, the contributor's value (PR #49: "28f", no derivation given), TO BE TUNED ON DEVICES by the author;
        // the one place the number lives.
        const float PhoneLookCountsPerHeight = 28f;
        static float LookPerPixel => UEInput.DefaultLookSpeed * PhoneLookCountsPerHeight / Unit * Layout.Sensitivity;
        static float HoldSlop => 0.02f * Unit;
        const float WandPerCountAtDefault = 6.0f * 0.01f * 20f * 3f * (90f * 0.01111f) * 30f / 64000f;   // = 0.0016873
        static float MousePerPixel => 1f / (0.8f * 0.5f / 0.75f * Unit * WandPerCountAtDefault);
        public static Action<float, float> MouseMotion;
        // HP3 in flight (NOT ORIGINAL, author 2026-12-30): the movement stick's sideways is the original's Left / Right arrow
        // keys (defuser.ini TURNLEFT / TURNRIGHT, a held key: one turn rate, no analog), not the pad's strafe, which the
        // flight script overwrites. (right, down); the entry point sends the key. Held past the pad's stick dead zone
        // (Core UEInput.JoystickAxis, 0.2), as the stick's directions are keys for a pad.
        public static Action<bool, bool> ArrowKey;
        const float StickKeyZone = 0.2f;
        static int _turn;   // the arrow held: -1 Left, 1 Right, 0 none
        // Without direct control (a menu, a cut-scene): a finger is the menu's mouse at that point (InputStage.OnMenuTouch ->
        // Core UEInput.MenuTap, which does nothing when no menu is open): down, moved (null), up. Window pixels.
        public static Action<float, float, bool?> MenuPointer;
        // [HPEngine] TouchPointer=Trackpad, set by the entry point when the game starts (the comment at the top).
        internal static bool Trackpad { get; set; }
        // Trackpad's menu route (InputStage.OnMenuTrackpad -> Core UEInput.MenuTrackpad; HP3: its own cursor): the finger's
        // travel in window pixels (down null), or a press / release where the cursor stands.
        public static Action<float, float, bool?> MenuTrackpad;
        static bool PadClicks => LinuxEnabled && _physicalPad;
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
        // (not in a cut-scene, menu, pause or lesson). Menu stays usable everywhere but over a menu with a way out of its own
        // (MenuHidden): without a pad it is the only way to the menu.
        static bool _control;
        // The frame's WorldFrame.MenuExit (HP3: UEHp3TouchState.MenuExit): a menu that needs no Escape. A phone's only.
        static bool _menuExit;
        static bool MenuHidden => PhoneLook && _menuExit;
        // The frame's WorldFrame.PlayerOnBroom: Core says the player flies the broom. A phone's Jump and Cast are then
        // Boost and Brake (the comment at the top); Linux keeps its buttons.
        static bool _broom;
        static bool Broom => PhoneLook && _broom;
        // UEHp3TouchState.Flying / CanFire (HP3, Buckbeak or the Draconifors dragon; DECISIONS 2026-12-30): a phone's Jump
        // is the flap key with a wing on it; Linux keeps its buttons.
        static bool _flying, _canFire;
        static bool Flying => PhoneLook && _flying;
        static bool NoCast => Flying && !_canFire;   // Buckbeak: Cast does nothing there, so it is not there
        // The frame's WorldFrame.LessonArrows (HP2's spell lesson): a phone shows the four arrows in place of the stick.
        static bool _arrows;
        static bool Arrows => PhoneLook && _arrows;
        // ELessonKey's order (up, down, left, right): the d-pad bit each sends and its symbol (an arrow pointing that way).
        static readonly int[] ArrowPad = { UEInput.PadDPadUp, UEInput.PadDPadDown, UEInput.PadDPadLeft, UEInput.PadDPadRight };
        static readonly Glyph[] ArrowGlyph = { Glyph.ArrowUp, Glyph.ArrowDown, Glyph.ArrowLeft, Glyph.ArrowRight };
        // The frame's WorldFrame.SkipButton (HP3: UEHp3TouchState.SkipButton): the pad button that skips now, -1 none.
        static int _skip = -1;
        // The frame's WorldFrame.DuelSpells / DuelSpell / DuelAiming (HP2's duel), and the three buttons' sequencer.
        static int _duelSpells, _duelSpell = -1;
        static bool _duelAiming;
        static readonly TouchDuel _duel = new();
        static bool Duel => _duelSpells != 0;
        static IReadOnlyList<string> _duelIcons = Array.Empty<string>();   // the frame's WorldFrame.DuelIcons
        static bool _loading;   // the frame is a load's: nothing is drawn, nothing acts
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
        // Trackpad's followed press: where and when it went down, whether it has left HoldSlop, and whether its button was
        // kept from the game.
        static (float X, float Y) _pointerStart;
        static long _pointerAt;
        static bool _pointerMoved, _pointerEaten;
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
        // A phone: the last input in play was a keyboard key or a mouse (the comment at the top).
        static bool _putAway;
        static bool VirtualControls => LinuxEnabled ? LinuxVirtualPad && !_physicalPad : !_putAway;

        // Layout in pixels from the screen size; the unit is the screen height.
        static float Unit => _h;
        // The player's layout (a phone: the entry point loads the saved one, MobileShell.LoadTouchLayout / IosEntry); Linux never sets it: the defaults, the positions so far.
        internal static TouchLayout Layout { get; set; } = new();
        static float MoveZoneRight => _w * 0.4f;
        static float StickRadius => MoveRest.R;
        static (float X, float Y, float R) JumpButton => Layout.Circle(TouchPart.Jump, _w, _h);
        static (float X, float Y, float R) CastButton => Layout.Circle(TouchPart.Cast, _w, _h);
        static (float X, float Y, float R) MenuButton => Layout.Circle(TouchPart.Pause, _w, _h);
        static (float X, float Y, float R) MoveRest => Layout.Circle(TouchPart.Move, _w, _h);
        // A duel spell's button: 0 attack, 1 the second spell, 2 the shield (TouchLayout: by default in Jump's place, above and
        // between, in Cast's).
        static (float X, float Y, float R) SpellButton(int spell) => Layout.Circle(TouchPart.Attack + spell, _w, _h);
        static int SpellAt(float x, float y)
        {
            for (int k = 0; k < 3; k++) if ((_duelSpells & 1 << k) != 0 && Inside(SpellButton(k), x, y)) return k;
            return -1;
        }
        static (float X, float Y, float R) SkipButton => Layout.Circle(TouchPart.Skip, _w, _h);
        // The lesson's arrows (0 up, 1 down, 2 left, 3 right): around the cross's centre, a stick radius (at the cross's
        // size) out (TouchLayout.Circle keeps the whole cross inside the safe area).
        static (float X, float Y, float R) ArrowButton(int arrow)
        {
            var (x, y, cross) = Layout.Circle(TouchPart.Lesson, _w, _h);
            float arm = cross / (1 + TouchLayout.ArrowSize), r = TouchLayout.ArrowSize * arm;
            return (x + (arrow == 2 ? -arm : arrow == 3 ? arm : 0f), y + (arrow == 0 ? -arm : arrow == 1 ? arm : 0f), r);
        }
        static int ArrowAt(float x, float y)
        {
            for (int k = 0; k < 4; k++) if (Inside(ArrowButton(k), x, y)) return k;
            return -1;
        }

        // The window's safe area for the default places (TouchLayout.SafeInsets). SDL reports it in window
        // coordinates; it is kept as fractions, so it holds for the pixel size the overlay is laid out in.
        internal static bool SafeAreaGiven;   // a check's --touch-safe-area
        internal static unsafe void ReadSafeArea(SDL_Window* window)
        {
            if (window == null || SafeAreaGiven) return;
            SDL_Rect safe; int ww, wh;
            if (!SDL3.SDL_GetWindowSafeArea(window, &safe) || !SDL3.SDL_GetWindowSize(window, &ww, &wh) || ww <= 0 || wh <= 0) return;
            var insets = ((float)safe.x / ww, (float)safe.y / wh, (float)(ww - safe.x - safe.w) / ww, (float)(wh - safe.y - safe.h) / wh);
            if (insets == TouchLayout.SafeInsets) return;
            TouchLayout.SafeInsets = insets;
            Log?.Invoke(FormattableString.Invariant($"[Touch] safe area of the window {ww}x{wh}: left {safe.x}, top {safe.y}, right {ww - safe.x - safe.w}, bottom {wh - safe.y - safe.h}"));
        }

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
            if (type == SDL_EventType.SDL_EVENT_MOUSE_MOTION && (e.motion.xrel != 0f || e.motion.yrel != 0f)) PhoneMouse((uint)e.motion.which, "motion");
            else if (type == SDL_EventType.SDL_EVENT_MOUSE_BUTTON_DOWN) PhoneMouse((uint)e.button.which, "button");
            if (type == SDL_EventType.SDL_EVENT_MOUSE_MOTION)
                return LinuxEnabled && PointerMotion((uint)e.motion.which, e.motion.x, e.motion.y, e.motion.xrel, e.motion.yrel);
            if (type is SDL_EventType.SDL_EVENT_MOUSE_BUTTON_DOWN or SDL_EventType.SDL_EVENT_MOUSE_BUTTON_UP)
                return LinuxEnabled && PointerButton((uint)e.button.which, e.button.button, type == SDL_EventType.SDL_EVENT_MOUSE_BUTTON_DOWN, e.button.x, e.button.y);
            if (type == SDL_EventType.SDL_EVENT_KEY_DOWN)
            {
                if (!e.key.repeat && KeyboardKey(e.key.scancode)) PutAway($"keyboard key {e.key.scancode}");
                return false;
            }
            if (type == SDL_EventType.SDL_EVENT_WINDOW_FOCUS_LOST)
            {
                foreach (var g in _fingers.Values) if (g.Role == Role.Pointer) MenuPointer?.Invoke(g.X, g.Y, false);   // no stuck click
                _fingers.Clear();
                _pointerEaten = false;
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
                    else if (_putAway && _control && !_tracing)
                    {
                        _putAway = false;
                        Log("[Touch] on-screen controls back: a finger in play");
                    }
                    Role role = _loading ? Role.None
                        : VirtualControls && !MenuHidden && Inside(MenuButton, x, y) ? Role.Menu
                        : VirtualControls && _skip >= 0 && Inside(SkipButton, x, y) ? Role.Skip
                        : _tracing ? Role.Draw
                        : !_control ? (Trackpad ? Role.Trackpad : Role.Pointer)
                        : !VirtualControls ? Role.None
                        : Arrows ? ArrowAt(x, y) >= 0 ? Role.Arrow : Role.None
                        : Duel && SpellAt(x, y) >= 0 ? Role.Spell
                        : !Duel && Inside(JumpButton, x, y) ? Role.Jump
                        : !Duel && !NoCast && Inside(CastButton, x, y) ? Role.Cast
                        : (PhoneLook ? Layout.IsMovement(x, y, _w, _h) : x < MoveZoneRight) ? Role.Move : Role.Look;
                    if (LinuxEnabled && (role == Role.None || _fingers.ContainsKey(id)
                        || ((role is Role.Pointer or Role.Draw or Role.Trackpad) && (Held(Role.Pointer) || Held(Role.Draw) || Trackpad && Held(Role.Trackpad))))) break;
                    if (role == Role.Trackpad && Held(Role.Trackpad)) role = Role.None;   // one finger owns the pointer
                    bool anchored = PhoneLook && role == Role.Move && !Layout.Floating;
                    _fingers[id] = new Finger { Role = role, OX = anchored ? MoveRest.X : x, OY = anchored ? MoveRest.Y : y, X = x, Y = y, Down = System.Diagnostics.Stopwatch.GetTimestamp(), Spell = role == Role.Spell ? SpellAt(x, y) : -1, Arrow = role == Role.Arrow ? ArrowAt(x, y) : -1 };
                    if (role == Role.Spell) _duel.Touch(_fingers[id].Spell);
                    if (role == Role.Pointer) MenuPointer?.Invoke(x, y, true);
                    Note(role, "down", x, y);
                    if (Phone && role == Role.Draw) StrokeFinger(e, _fingers[id], x, y, down: true, cancel: false);
                    if (LinuxEnabled && role == Role.Draw && _tracing)
                    {
                        if (!_loggedFinger) { _loggedFinger = true; Log($"[Touch] lesson: the first touch arrived as finger events (touch device {device}) at {x:F0},{y:F0}; wand {(_wandValid ? $"at {_wandX:F0},{_wandY:F0}" : "not placed yet")}"); }
                        LessonTouchKind = "finger";
                        if (!Trackpad) WandUnder(x, y);
                    }
                    break;
                case SDL_EventType.SDL_EVENT_FINGER_MOTION:
                    if (_fingers.TryGetValue(id, out var f))
                    {
                        if (Phone && f.Role == Role.Draw) StrokeFinger(e, f, x, y, down: false, cancel: false);
                        if (f.Role == Role.Trackpad) TrackpadTravel(ref f.Moved, (f.OX, f.OY), (f.X, f.Y), (x, y));
                        else if (!PhoneLook)
                        {
                            if (f.Role == Role.Look && !f.Moved && HeldStill(f) && !Held(Role.Draw)) f.Role = Role.Draw;
                            if (f.Role == Role.Draw) MouseMotion?.Invoke((x - f.X) * MousePerPixel, (y - f.Y) * MousePerPixel);
                            else if (f.Role == Role.Pointer) MenuPointer?.Invoke(x, y, null);
                            else if (MathF.Abs(x - f.OX) > HoldSlop || MathF.Abs(y - f.OY) > HoldSlop) f.Moved = true;
                        }
                        else if (f.Role == Role.Draw)
                        {
                            // The stroke is one finger's: the first that travels past HoldSlop. Until then every drawing
                            // finger sends its travel; after, the others send nothing (a resting thumb does not count,
                            // whether it landed before the drawing finger or after).
                            f.Moved |= !DrawOwned && (MathF.Abs(x - f.OX) > HoldSlop || MathF.Abs(y - f.OY) > HoldSlop);
                            if (f.Moved || !DrawOwned) MouseMotion?.Invoke((x - f.X) * MousePerPixel, (y - f.Y) * MousePerPixel);
                        }
                        else if (f.Role == Role.Look) MouseMotion?.Invoke((x - f.X) * LookPerPixel, (y - f.Y) * LookPerPixel);
                        else if (f.Role is Role.Cast or Role.Jump)
                        {
                            if (!f.Moved && (MathF.Abs(x - f.OX) > HoldSlop || MathF.Abs(y - f.OY) > HoldSlop)) f.Moved = true;
                            if (f.Moved) MouseMotion?.Invoke((x - f.X) * LookPerPixel, (y - f.Y) * LookPerPixel);
                        }
                        else if (f.Role == Role.Move && Layout.Floating)
                        {
                            // Tether the floating origin to StickRadius behind the finger so pulling back stops or reverses immediately.
                            float dx = x - f.OX, dy = y - f.OY;
                            float dist = MathF.Sqrt(dx * dx + dy * dy);
                            if (dist > StickRadius)
                            {
                                float pull = (dist - StickRadius) / dist;
                                f.OX += dx * pull;
                                f.OY += dy * pull;
                            }
                        }
                        else if (f.Role == Role.Pointer) MenuPointer?.Invoke(x, y, null);
                        f.X = x; f.Y = y;
                    }
                    break;
                default:
                    if (_fingers.TryGetValue(id, out var up) && up.Role == Role.Pointer) MenuPointer?.Invoke(x, y, false);
                    if (up is { Role: Role.Spell }) _duel.Lift(up.Spell);
                    bool cancel = type == SDL_EventType.SDL_EVENT_FINGER_CANCELED;
                    if (up is { Role: Role.Trackpad } && !cancel) TrackpadTap(up.Moved, up.Down);
                    if (up is not null) Note(up.Role, cancel ? "cancel" : "up", x, y);
                    if (Phone && up is { Role: Role.Draw }) StrokeFinger(e, up, x, y, down: false, cancel);
                    _fingers.Remove(id);
                    // the stroke's finger is gone: the others stop holding Cast, so the stroke ends with it
                    if (up is { Role: Role.Draw, Moved: true })
                        foreach (var g in _fingers.Values) if (g.Role == Role.Draw) g.Role = Role.None;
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

        // Trackpad: the cursor's travel for a finger now at `to`, that landed at `landed` and was at `last`: nothing while it
        // stays within HoldSlop of where it landed, then all of it.
        static void TrackpadTravel(ref bool moved, (float X, float Y) landed, (float X, float Y) last, (float X, float Y) to)
        {
            if (!moved)
            {
                if (MathF.Abs(to.X - landed.X) <= HoldSlop && MathF.Abs(to.Y - landed.Y) <= HoldSlop) return;
                moved = true; last = landed;
            }
            MenuTrackpad?.Invoke(to.X - last.X, to.Y - last.Y, null);
        }

        // Trackpad: a lifted finger that neither left HoldSlop nor rested for HoldSeconds is a click at the cursor.
        static void TrackpadTap(bool moved, long down)
        {
            if (moved || PadClicks || HeldSince(down)) return;
            MenuTrackpad?.Invoke(0f, 0f, true);
            MenuTrackpad?.Invoke(0f, 0f, false);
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
                consumed = _pointerMenu || _pointerEaten;
                _pointerEaten = false;
                if (Trackpad && _pointerMenu) TrackpadTap(_pointerMoved, _pointerAt);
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
                    verdict = !touch ? "a mouse, left to the game's mouse path"
                        : Trackpad ? "a touch handed over as a mouse: the wand moves by the pointer's travel (Trackpad)" : "a touch handed over as a mouse: the wand goes under the pointer and follows it";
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
                        + (!touch ? "a mouse, the game's own click"
                            : Trackpad ? "a touch handed over as a mouse: its travel moves the menu cursor (Trackpad)" : "a touch handed over as a mouse: a tap there, the menu cursor goes under it ([MenuTap] has the menu's units)"));
                }
                if (touch)
                {
                    _pointerLast = p;
                    if (Trackpad) { _pointerStart = p; _pointerAt = System.Diagnostics.Stopwatch.GetTimestamp(); _pointerMoved = false; }
                    if (_tracing)
                    {
                        _pointerDraw = true;
                        if (!Trackpad) WandUnder(p.X, p.Y);
                        else if (PadClicks) _pointerEaten = consumed = true;
                    }
                    else if (!_control)
                    {
                        _pointerMenu = consumed = true;
                        if (!Trackpad) MenuPointer?.Invoke(p.X, p.Y, true);
                    }
                }
            }
            if (!logged) Record(down ? "button down" : "button up", which, button, x, y, 0f, 0f, verdict);
            return consumed;
        }

        static void EndPointerPress()
        {
            if (_pointerMenu && !Trackpad) MenuPointer?.Invoke(_pointerLast.X, _pointerLast.Y, false);
            _pointerMenu = _pointerDraw = false;
        }

        // The followed press goes where the pointer went since it was last read.
        static void FollowPointer()
        {
            if (!(_pointerDraw || _pointerMenu) || Pointer?.Invoke() is not { } p || (p.X == _pointerLast.X && p.Y == _pointerLast.Y)) return;
            if (_pointerDraw) MouseMotion?.Invoke((p.X - _pointerLast.X) * MousePerPixel, (p.Y - _pointerLast.Y) * MousePerPixel);
            else if (Trackpad) TrackpadTravel(ref _pointerMoved, _pointerStart, _pointerLast, p);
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

        static bool HeldSince(long down) =>
            (System.Diagnostics.Stopwatch.GetTimestamp() - down) >= HoldSeconds * System.Diagnostics.Stopwatch.Frequency;
        static bool HeldStill(Finger f) => HeldSince(f.Down);

        // Linux: a right-side finger that has not moved becomes a drawing finger once held long enough, also without a motion event.
        static void PromoteHeld()
        {
            foreach (var f in _fingers.Values)
                if (f.Role == Role.Look && !f.Moved && HeldStill(f) && !Held(Role.Draw)) f.Role = Role.Draw;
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

        // A phone's drawing finger that has travelled: the stroke is its own.
        static bool DrawOwned
        {
            get
            {
                foreach (var f in _fingers.Values) if (f.Role == Role.Draw && f.Moved) return true;
                return false;
            }
        }

        static bool Held(Role role)
        {
            foreach (var f in _fingers.Values) if (f.Role == role) return true;
            return false;
        }

        static short Axis(float v) => (short)Math.Clamp((int)MathF.Round(v * 32767f), -32767, 32767);

        // The keys of a keyboard, by SDL's scancode as the OS sent it: letters, digits, punctuation, Escape, Enter, F1..F12,
        // the navigation block, the arrows and the keypad (A .. NONUSBACKSLASH), Ctrl, Shift and Alt. Not Android's Back
        // (AC_BACK; SdlKeyMap makes it Escape for the game), volume, media, power and the other system keys, which a
        // phone sends with no keyboard attached, nor the GUI (Command / Windows) key of the system's own shortcuts.
        static bool KeyboardKey(SDL_Scancode sc) =>
            sc is (>= SDL_Scancode.SDL_SCANCODE_A and <= SDL_Scancode.SDL_SCANCODE_NONUSBACKSLASH)
                or (>= SDL_Scancode.SDL_SCANCODE_LCTRL and <= SDL_Scancode.SDL_SCANCODE_RALT and not SDL_Scancode.SDL_SCANCODE_LGUI);

        // The last input in play is a keyboard's or a mouse's: a phone's on-screen controls go away until a finger lands in play.
        static void PutAway(string what)
        {
            if (!PhoneLook || !_control || _putAway) return;
            _putAway = true;
            ReleaseVirtual();
            Log($"[Touch] on-screen controls put away: {what}");
        }

        const uint PenMouse = uint.MaxValue - 1;   // SDL_PEN_MOUSEID: SDL's own synthesis from a pen
        static void PhoneMouse(uint which, string what)
        {
            if (which is not (TouchMouse or PenMouse)) PutAway("mouse " + what);
        }

        // The on-screen controls went away under held fingers: the sticks and buttons let go.
        static void ReleaseVirtual()
        {
            foreach (var f in _fingers.Values)
                if (f.Role is Role.Move or Role.Look or Role.Jump or Role.Cast or Role.Menu or Role.Skip or Role.Arrow || (f.Role == Role.Draw && !_tracing))
                    f.Role = Role.None;
        }

        static void SetPhysicalPad(bool connected)
        {
            if (LinuxEnabled && connected && !_physicalPad) ReleaseVirtual();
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
            if (!_physicalPad) { s = default; s.Type = UEInput.PadTypeTouch; s.Faces = "A B X Y"; }
            var (mx, my) = Stick(Role.Move);
            if (mx != 0f || my != 0f) { s.LeftX = Flying ? (short)0 : Axis(mx); s.LeftY = Axis(my); }   // SDL axes: +Y is down, as the screen
            int turn = !Flying ? 0 : mx < -StickKeyZone ? -1 : mx > StickKeyZone ? 1 : 0;
            if (turn != _turn)   // a lifted finger, control taken and landing leave the stick at 0, so the key comes up
            {
                if (_turn != 0) ArrowKey?.Invoke(_turn > 0, false);
                if (turn != 0) ArrowKey?.Invoke(turn > 0, true);
                _turn = turn;
            }
            if (!PhoneLook)   // a phone's camera finger is mouse travel (Feed), not the right stick
            {
                PromoteHeld();
                var (lx, ly) = Stick(Role.Look);
                if (lx != 0f || ly != 0f) { s.RightX = Axis(lx); s.RightY = Axis(ly); }
            }
            if (Held(Role.Jump)) s.Buttons |= 1u << UEInput.PadSouth | (Broom ? 1u << UEInput.PadRightShoulder : 0u);   // the broom: Boost too
            if (Held(Role.Cast)) s.Buttons |= 1u << (Broom ? UEInput.PadLeftShoulder : UEInput.PadWest);   // the broom: Brake
            if (Held(Role.Draw) && !(Trackpad && PadClicks)) s.Buttons |= 1u << UEInput.PadWest;   // drawing holds Cast
            if (Held(Role.Menu)) s.Buttons |= 1u << UEInput.PadStart;
            if (_skip >= 0 && Held(Role.Skip)) s.Buttons |= 1u << _skip;
            foreach (var f in _fingers.Values) if (f.Role == Role.Arrow) s.Buttons |= 1u << ArrowPad[f.Arrow];
            if (Duel && _control) s.Buttons |= _duel.Step(_duelSpell, _duelAiming);   // one step a pad read
            return true;
        }

        // Look: how it is drawn (TouchLook.cs), at Alpha. Glyph: the symbol over it, at GlyphAlpha.
        internal readonly record struct OverlayDisc(float X, float Y, float R, TouchLook.Look Look, float Alpha,
            Glyph Glyph = Glyph.None, float GlyphAlpha = 0f, string Icon = null);   // Icon: a game texture's path drawn on the disc (a duel spell's), null none

        // part: whose opacity the player set (TouchLayout.OpacityOf), the defaults' .7 being the look's own alpha.
        static float Fade(TouchPart part) => Layout.OpacityOf(part) / .7f;
        // 0.9 at rest, 1 pressed, 0.5 for the stick's resting place: pale until a finger is on it (it was 0.75; author 2026-12-31;
        // by eye on the rendered picture, NOT ORIGINAL).
        const float Rest = 0.9f, Down = 1f, Waiting = 0.5f;
        static float Opaque(TouchPart part, float a) => MathF.Min(1f, a * Fade(part));
        static void AddDisc(List<OverlayDisc> discs, TouchPart part, float x, float y, float r, TouchLook.Look look, float a = Rest) =>
            discs.Add(new OverlayDisc(x, y, r, look, Opaque(part, a)));

        // A button at its circle: its look and its symbol (or icon), both at the part's Opacity.
        static void AddButton(List<OverlayDisc> discs, TouchPart part, (float X, float Y, float R) at, Glyph glyph, bool held, string icon = null)
        {
            float a = Opaque(part, held ? Down : Rest);
            discs.Add(new OverlayDisc(at.X, at.Y, at.R, held ? TouchLook.Look.Pressed : TouchLook.Look.Button, a, glyph, a, icon));
        }
        static void AddButton(List<OverlayDisc> discs, TouchPart part, Glyph glyph, bool held) => AddButton(discs, part, Layout.Circle(part, _w, _h), glyph, held);

        static void AddMenu(List<OverlayDisc> discs)
        {
            if (!MenuHidden) AddButton(discs, TouchPart.Pause, Glyph.Menu, Held(Role.Menu));
        }

        static void AddSkip(List<OverlayDisc> discs)
        {
            if (_skip >= 0) AddButton(discs, TouchPart.Skip, Glyph.Skip, Held(Role.Skip));
        }

        // Linux updates this before polling events, while the Core thread is idle, so a release can be queued safely.
        internal static void UpdateContext(int w, int h, bool tracing, bool control, HP1.UEScript.TracePoint wand = default, float fovAngle = 0f, bool broom = false, int skip = -1,
            int duelSpells = 0, int duelSpell = -1, bool duelAiming = false, bool loading = false, IReadOnlyList<string> duelIcons = null,
            bool flying = false, bool canFire = false, bool arrows = false, bool menuExit = false)
        {
            Resize(w, h);
            if (Phone && !loading && menuExit != _menuExit)
                Log?.Invoke(menuExit ? "[Touch] Menu button hidden: the menu on the screen needs no Escape" : "[Touch] Menu button shown");
            if (!loading) _menuExit = menuExit;
            _duelIcons = duelIcons ?? Array.Empty<string>();
            // A frame of a load (WorldFrame.Loading; HP3: UEHp3TouchState.Loading): no input is read until it ends. Every
            // finger lets go, and one that lands meanwhile is nothing (it must touch again when the level runs).
            _loading = loading;
            if (loading)
                foreach (var f in _fingers.Values)
                {
                    if (f.Role == Role.Pointer) MenuPointer?.Invoke(f.X, f.Y, false);
                    f.Role = Role.None;
                }
            _broom = broom;
            _flying = flying; _canFire = canFire;
            if (NoCast)   // the button went away under its finger: it lets go
                foreach (var f in _fingers.Values) if (f.Role == Role.Cast) f.Role = Role.None;
            if (duelSpells != _duelSpells || !control)   // the duel began or ended, a spell came or went, control lost: nothing stays held
            {
                foreach (var f in _fingers.Values) if (f.Role is Role.Spell || (duelSpells != _duelSpells && f.Role is Role.Jump or Role.Cast)) f.Role = Role.None;
                _duel.Reset();
            }
            _duelSpells = duelSpells; _duelSpell = duelSpell; _duelAiming = duelAiming;
            if (duelSpells == 0) { TouchLayout.DuelStickAside = 0; _duelAsideSet = false; }
            if (arrows != _arrows)   // the lesson's arrows came or went: what a finger held under the other set lets go
                foreach (var f in _fingers.Values)
                    if (f.Role == Role.Arrow || (PhoneLook && f.Role is Role.Move or Role.Jump or Role.Cast)) f.Role = Role.None;
            _arrows = arrows;
            _skip = skip;
            if (skip < 0)   // nothing to skip any more: a held Skip lets go
                foreach (var f in _fingers.Values) if (f.Role == Role.Skip) f.Role = Role.None;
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
                    else if (f.Role == Role.Trackpad && (tracing || control)) f.Role = Role.None;
                    else if (f.Role == Role.Draw && _tracing != tracing) f.Role = Role.None;
                }
            _tracing = tracing; _control = control;
            PollPointer();
            // Control lost (a cut-scene started, the menu opened): a held stick or button lets go.
            if (!control)
                foreach (var g in _fingers.Values)
                    if (g.Role is Role.Move or Role.Look or Role.Jump or Role.Cast or Role.Arrow) g.Role = Role.None;
        }

        // Shared overlay disc geometry for HP1/HP2 (HudQuad) and HP3 (iOS: UIKit views; Android: UE2GpuDevice.Touch.cs).
        internal static void CollectOverlay(List<OverlayDisc> discs, int w, int h, bool tracing, bool control, bool broom = false, int skip = -1,
            int duelSpells = 0, int duelSpell = -1, bool duelAiming = false, bool loading = false, IReadOnlyList<string> duelIcons = null,
            bool editing = false, bool flying = false, bool canFire = false, bool arrows = false, bool menuExit = false)
        {
            discs.Clear();
            if (!LinuxEnabled) UpdateContext(w, h, tracing, control, broom: broom, skip: skip, duelSpells: duelSpells, duelSpell: duelSpell, duelAiming: duelAiming, loading: loading, duelIcons: duelIcons, flying: flying, canFire: canFire, arrows: arrows, menuExit: menuExit);
            if (loading) return;
            if (!editing && (!Enabled || !VirtualControls || (LinuxEnabled ? !_touchUsed : _physicalPad && _fingers.Count == 0))) return;
            if (tracing || !control)
            {
                foreach (var g in _fingers.Values)
                    if (g.Role == Role.Draw) AddDisc(discs, TouchPart.Cast, g.X, g.Y, 0.05f * Unit, TouchLook.Look.Field);
                AddMenu(discs);
                AddSkip(discs);
                return;
            }
            if (Arrows)
            {
                for (int k = 0; k < 4; k++)
                {
                    var b = ArrowButton(k);
                    bool held = false;
                    foreach (var g in _fingers.Values) if (g.Role == Role.Arrow && g.Arrow == k) held = true;
                    AddButton(discs, TouchPart.Lesson, b, ArrowGlyph[k], held);
                }
                AddMenu(discs);
                AddSkip(discs);
                return;
            }
            for (Role role = Role.Move; role <= (PhoneLook ? Role.Move : Role.Look); role++)   // a phone has no camera stick to draw
            {
                Finger f = null;
                foreach (var g in _fingers.Values) if (g.Role == role) { f = g; break; }
                if (f is null)
                {
                    // where to touch; the editor shows it as under a finger resting in its middle, disc and knob
                    if (role == Role.Move) AddDisc(discs, TouchPart.Move, MoveRest.X, MoveRest.Y, StickRadius, TouchLook.Look.Field, editing ? Rest : Waiting);
                    if (role == Role.Move && editing) AddDisc(discs, TouchPart.Move, MoveRest.X, MoveRest.Y, StickRadius * 0.45f, TouchLook.Look.Knob);
                    continue;
                }
                var (sx, sy) = Stick(role);
                AddDisc(discs, TouchPart.Move, f.OX, f.OY, StickRadius, TouchLook.Look.Field);
                AddDisc(discs, TouchPart.Move, f.OX + sx * StickRadius, f.OY + sy * StickRadius, StickRadius * 0.45f, TouchLook.Look.Knob);
            }
            foreach (var g in _fingers.Values)   // a drawing finger: a ring under it (Cast is held)
                if (g.Role == Role.Draw) AddDisc(discs, TouchPart.Cast, g.X, g.Y, 0.05f * Unit, TouchLook.Look.Field);
            if (Duel)
            {
                // Each with the game's own picture of its spell (WorldFrame.DuelIcons); the button behind it is the pressable
                // place and shows the press.
                for (int k = 0; k < 3; k++)
                    if ((_duelSpells & 1 << k) != 0)
                    {
                        string icon = k < _duelIcons.Count ? _duelIcons[k] : null;
                        AddButton(discs, TouchPart.Attack + k, SpellButton(k), icon is null ? Glyph.Duel1 + k : Glyph.None, _duel.Held(k), icon);
                    }
            }
            else
            {
                AddButton(discs, TouchPart.Jump, Broom ? Glyph.Boost : Flying ? Glyph.Wing : Glyph.Jump, Held(Role.Jump));
                if (!NoCast)
                    AddButton(discs, TouchPart.Cast, Broom ? Glyph.Brake : Glyph.Cast, Held(Role.Cast));
            }
            AddMenu(discs);
            AddSkip(discs);
        }

        // A phone's touch journal: each control finger's role as it goes down and lifts, taken by the game's tick, which
        // prints it with what the pawn did ("[Touch] tick N Move down at ...: pawn at ..."). A journal line only.
        static string _notes;
        static void Note(Role role, string what, float x, float y)
        {
            if (!Phone || role == Role.None) return;
            string line = FormattableString.Invariant($"{role} {what} at {x:F0},{y:F0}");
            string was;
            do was = Volatile.Read(ref _notes); while (Interlocked.CompareExchange(ref _notes, was is null ? line : was + "; " + line, was) != was);
        }
        internal static string TakeNotes() => Volatile.Read(ref _notes) is null ? null : Interlocked.Exchange(ref _notes, null);

        // A phone's journal of a drawing stroke (the spell lesson; the author's "the touch hung" of 2026-12-29, whose journal
        // had only the stroke's first and last point). One line a second while a drawing finger is down and one at the
        // stroke's end. Counters only, nothing allocated between the lines. Feed (window thread, between ticks) fills the
        // fingers' half, DrawTick (the thread that ran the tick) the game's; Feed never runs during a tick.
        //   events, longest gap   the drawing fingers' events, the longest time between two: by SDL's time stamps (when the
        //                         system reported them) and as they were taken from the queue;
        //   wand ticks            ticks of the stroke whose frame has the lesson's wand (the lesson in Draw: a sample each);
        //   wand still            the longest run of such ticks in which the finger moved and the wand did not;
        //   drift                 the finger's travel less the wand's on the screen, both since the stroke's first tick with
        //                         the wand (not since the down: the script spawns the wand off its place for one frame).
        struct Stroke
        {
            public bool Open;
            public Finger Who;   // whose travel the drift is: the stroke's first finger (or the next one, once that is gone)
            public int Events, Ticks, WandTicks, Still, MaxStill, Cancels, Fingers;
            public ulong Stamp;
            public long Taken;
            public double GapMs, TakenGapMs, MaxTickMs, Seconds, Printed, Drift, MaxDrift;
            public float X, Y, TickX, TickY, FromX, FromY, WandFromX, WandFromY, WandX, WandY;
            public bool HasFrom;
            public int CancelTick, FingerTick, EdgeTick, LimitTick, LeftTick;   // the first of each, 0: none
            public bool NewCancel, NewFinger, NewEdge;
        }
        static Stroke _stroke;

        static void StrokeFinger(in SDL_Event e, Finger finger, float x, float y, bool down, bool cancel)
        {
            long now = System.Diagnostics.Stopwatch.GetTimestamp();
            if (!_stroke.Open)
            {
                if (!down) return;
                _stroke = new Stroke { Open = true, Who = finger, Stamp = e.common.timestamp, Taken = now, TickX = x, TickY = y };
            }
            else
            {
                if (e.common.timestamp > _stroke.Stamp) _stroke.GapMs = Math.Max(_stroke.GapMs, (e.common.timestamp - _stroke.Stamp) / 1e6);
                _stroke.TakenGapMs = Math.Max(_stroke.TakenGapMs, (now - _stroke.Taken) * 1000.0 / System.Diagnostics.Stopwatch.Frequency);
                _stroke.Stamp = e.common.timestamp; _stroke.Taken = now;
            }
            _stroke.Events++;
            int drawing = 0;
            foreach (var f in _fingers.Values) if (f.Role == Role.Draw) drawing++;
            if (down && drawing > 1) { _stroke.Fingers++; _stroke.NewFinger = true; }
            if (cancel) { _stroke.Cancels++; _stroke.NewCancel = true; }
            if (x <= 2 || y <= 2 || x >= _w - 2 || y >= _h - 2) _stroke.NewEdge = true;
            if (finger != _stroke.Who && !finger.Moved && _fingers.ContainsValue(_stroke.Who)) return;
            _stroke.Who = finger; _stroke.X = x; _stroke.Y = y;
        }

        // After a tick, with its frame's wand (WorldFrame.PointerTracePoint and the camera's field).
        internal static void DrawTick(int tick, float dt, int width, HP1.UEScript.TracePoint wand, float fovAngle)
        {
            if (!Phone) return;
            bool valid = wand.Valid && fovAngle > 0f && fovAngle < 180f;
            float wx = 0f, wy = 0f;
            if (valid)
            {
                float perTangent = UESceneNode.ProjZOf(width, fovAngle, false);
                wx = wand.X * perTangent; wy = -wand.Y * perTangent;
            }
            if (!_stroke.Open) return;
            _stroke.Ticks++;
            _stroke.Seconds += dt;
            _stroke.MaxTickMs = Math.Max(_stroke.MaxTickMs, dt * 1000.0);
            if (_stroke.NewCancel && _stroke.CancelTick == 0) _stroke.CancelTick = tick;
            if (_stroke.NewFinger && _stroke.FingerTick == 0) _stroke.FingerTick = tick;
            if (_stroke.NewEdge && _stroke.EdgeTick == 0) _stroke.EdgeTick = tick;
            bool held = Held(Role.Draw);
            if (valid)
            {
                _stroke.WandTicks++;
                // the lesson's limit: WandX/Y in -1 .. 1, drawn at x FOVRatio .8 (the shipped value, as MousePerPixel)
                if (_stroke.LimitTick == 0 && (MathF.Abs(wand.X) > 0.7999f || MathF.Abs(wand.Y) > 0.7999f)) _stroke.LimitTick = tick;
                bool moved = MathF.Abs(_stroke.X - _stroke.TickX) > 1f || MathF.Abs(_stroke.Y - _stroke.TickY) > 1f;
                bool still = _stroke.HasFrom && MathF.Abs(wx - _stroke.WandX) < 0.01f && MathF.Abs(wy - _stroke.WandY) < 0.01f;
                _stroke.Still = moved && still ? _stroke.Still + 1 : 0;
                _stroke.MaxStill = Math.Max(_stroke.MaxStill, _stroke.Still);
                _stroke.WandX = wx; _stroke.WandY = wy;
                if (!_stroke.HasFrom) { _stroke.HasFrom = true; _stroke.FromX = _stroke.X; _stroke.FromY = _stroke.Y; _stroke.WandFromX = wx; _stroke.WandFromY = wy; }
                float ex = (_stroke.X - _stroke.FromX) - (wx - _stroke.WandFromX), ey = (_stroke.Y - _stroke.FromY) - (wy - _stroke.WandFromY);
                _stroke.Drift = Math.Sqrt(ex * ex + ey * ey);
                _stroke.MaxDrift = Math.Max(_stroke.MaxDrift, _stroke.Drift);
            }
            else if (held && _stroke.WandTicks > 0 && _stroke.LeftTick == 0) _stroke.LeftTick = tick;
            _stroke.TickX = _stroke.X; _stroke.TickY = _stroke.Y;
            if (held && _stroke.Seconds - _stroke.Printed < 1.0) return;
            _stroke.Printed = _stroke.Seconds;
            _stroke.Open = held;
            static string At(string what, int at) => at == 0 ? "" : $", {what} at tick {at}";
            Log?.Invoke(FormattableString.Invariant($"[Touch] draw{(held ? "" : " end")}: tick {tick}, {_stroke.Seconds:F1} s, events {_stroke.Events}, longest gap {_stroke.GapMs:F0} ms (taken {_stroke.TakenGapMs:F0} ms), ticks {_stroke.Ticks} (longest {_stroke.MaxTickMs:F0} ms), wand ticks {_stroke.WandTicks}, wand still while the finger moved {_stroke.MaxStill} ticks, drift {_stroke.Drift:F0} px (max {_stroke.MaxDrift:F0}), cancels {_stroke.Cancels}, other fingers {_stroke.Fingers}")
                + At("cancel", _stroke.CancelTick) + At("second finger", _stroke.FingerTick) + At("finger at the screen's edge", _stroke.EdgeTick)
                + At("wand at its limit", _stroke.LimitTick) + At("lesson left Draw with the finger down", _stroke.LeftTick));
        }

        // The buttons' symbols: GlyphCount cells of GlyphCell x GlyphCell in a row, RGBA rows, drawn over a button
        // (the cell is its circle's square): a flat white silhouette, tinted where it is drawn (TouchLook.Symbol). No font:
        // the project's own art (hpengine/TouchIcons/LICENSE.md, author 2026-12-31), rasterised by tools/touch_icons.py into
        // distance fields (the embedded touch_icons.sdf.z), one per Glyph in its order; filled from the distance to the
        // shape's edge.
        const int GlyphCell = 256;
        // tools/touch_icons.py's output: GlyphCount fields of GlyphCell x GlyphCell bytes, round(128 + 16 x distance to the
        // shape's edge in pixels), negative inside.
        static byte[] IconFields()
        {
            using var res = typeof(TouchControls).Assembly.GetManifestResourceStream("HPEngine.TouchIcons.touch_icons.sdf.z")
                ?? throw new InvalidOperationException("the touch buttons' icons are not embedded (hpengine/TouchIcons/touch_icons.sdf.z)");
            using var z = new System.IO.Compression.ZLibStream(res, System.IO.Compression.CompressionMode.Decompress);
            var data = new byte[GlyphCount * GlyphCell * GlyphCell];
            z.ReadExactly(data);
            if (z.ReadByte() != -1) throw new InvalidOperationException("touch_icons.sdf.z is not GlyphCount cells of GlyphCell");
            return data;
        }

        internal static byte[] GlyphPixels(out int width, out int height)
        {
            width = GlyphCell * GlyphCount; height = GlyphCell;
            var px = new byte[width * height * 4];
            byte[] icons = IconFields();
            for (int g = 0; g < GlyphCount; g++)
                for (int y = 0; y < GlyphCell; y++)
                    for (int x = 0; x < GlyphCell; x++)
                    {
                        float d = (icons[(g * GlyphCell + y) * GlyphCell + x] - 128) / 16f;   // to the shape's edge, negative inside
                        int o = (y * width + g * GlyphCell + x) * 4;
                        px[o] = px[o + 1] = px[o + 2] = 255;
                        px[o + 3] = (byte)MathF.Round(255f * Math.Clamp(0.5f - d, 0f, 1f));
                    }
            return px;
        }

        // GlyphPixels and its halvings (a small Menu button shows a cell at a quarter of its size), for the GPU's sampler.
        internal static (int W, int H, byte[] Rgba)[] GlyphLevels()
        {
            var levels = new (int W, int H, byte[] Rgba)[4];
            levels[0].Rgba = GlyphPixels(out levels[0].W, out levels[0].H);
            for (int l = 1; l < levels.Length; l++)
            {
                var (uw, uh, up) = levels[l - 1];
                int w = uw / 2, h = uh / 2;
                var px = new byte[w * h * 4];
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                    {
                        int o = (y * w + x) * 4, u = (2 * y * uw + 2 * x) * 4 + 3;
                        px[o] = px[o + 1] = px[o + 2] = 255;
                        px[o + 3] = (byte)((up[u] + up[u + 4] + up[u + uw * 4] + up[u + uw * 4 + 4] + 2) / 4);
                    }
                levels[l] = (w, h, px);
            }
            return levels;
        }

        static readonly List<OverlayDisc> _overlayDiscs = new();

        // The controls' boxes, screen pixels, as the last drawn frame shows them (the player's own places too): the input of
        // UEWorldFrameProducer.SetScreen, the games' HUD elements stand clear of them. The stick is its resting place also while a
        // finger holds it elsewhere (Floating), so the HUD does not follow the thumb. None: nothing drawn, or not a phone.
        internal static UETouchBoxes ControlBoxes()
        {
            UETouchBoxes boxes = default;
            if (!Phone || _overlayDiscs.Count == 0) return boxes;
            foreach (var d in _overlayDiscs)
                if (d.Glyph != Glyph.None || d.Icon is not null) boxes.Add(new(d.X - d.R, d.Y - d.R, d.X + d.R, d.Y + d.R));
            if (_control && !_tracing && !Arrows) { var m = MoveRest; boxes.Add(new(m.X - m.R, m.Y - m.R, m.X + m.R, m.Y + m.R)); }
            return boxes;
        }

        // The editor's controls (TouchEditor.cs): CollectOverlay's, as in play, with Skip there to be placed; broom or duel:
        // that set of HP1's / HP2's; flight: HP3's, with the dragon's Cast.
        internal static void CollectLayout(List<OverlayDisc> discs, int w, int h, bool broom, bool duel, bool flight = false, bool lesson = false) =>
            CollectOverlay(discs, w, h, false, true, broom, lesson ? -1 : UEInput.PadEast, duel ? 7 : 0, editing: true, flying: flight, canFire: flight, arrows: lesson);

        // HP1's or HP2's look (HP3 has its own drawers): the game that runs.
        internal static int LookGame => UEGameProfile.Current.Game == UEEdition.Game.HP2 ? 2 : 1;

        // Drawn over the frame's 2D layer.
        public static void AppendOverlay(List<HudQuad> quads, int w, int h, bool tracing, bool control, bool broom = false, int skip = -1,
            int duelSpells = 0, int duelSpell = -1, bool duelAiming = false, bool loading = false,
            IReadOnlyList<string> duelIcons = null, IReadOnlyList<HudQuad> hud = null, bool arrows = false, bool menuExit = false)
        {
            if (duelSpells != 0 && hud is not null && !_duelAsideSet && !LinuxEnabled) SetDuelStickAside(hud, w, h, duelIcons);
            CollectOverlay(_overlayDiscs, w, h, tracing, control, broom, skip, duelSpells, duelSpell, duelAiming, loading, duelIcons, arrows: arrows, menuExit: menuExit);
            var tint = TouchLook.Symbol(LookGame);
            foreach (var d in _overlayDiscs)
            {
                float reach = d.R * TouchLook.Reach;
                quads.Add(new HudQuad(d.X - reach, d.Y - reach, d.X + reach, d.Y + reach, (float)d.Look / TouchLook.LookCount, 0, ((float)d.Look + 1) / TouchLook.LookCount, 1,
                    1, 1, 1, d.Alpha, HudBlend.AlphaBlend, false, LookTexture, HudQuadSource.Fill, -1, smooth: true));
                if (d.Glyph != Glyph.None)
                    quads.Add(new HudQuad(d.X - d.R, d.Y - d.R, d.X + d.R, d.Y + d.R, (float)d.Glyph / GlyphCount, 0, ((float)d.Glyph + 1) / GlyphCount, 1,
                        tint.R, tint.G, tint.B, d.GlyphAlpha, HudBlend.AlphaBlend, false, GlyphTexture, HudQuadSource.Fill, -1, smooth: true));
                if (d.Icon is not null && hud is not null)
                    // The game's picture as this frame's HUD draws it (hud: the frame's built 2D quads): the tile of that
                    // texture gives the texels' window, colour, blending and filter; only the place and size are the
                    // button's. No such tile in the frame (the HUD is off): the disc alone.
                    foreach (HudQuad q in hud)
                        if (q.Source == HudQuadSource.Tile && q.Texture == d.Icon && q.X1 > q.X0 && q.Y1 > q.Y0)
                        {
                            float qw = q.X1 - q.X0, qh = q.Y1 - q.Y0, k = DuelIconSize * 2 * d.R / MathF.Max(qw, qh);
                            quads.Add(new HudQuad(d.X - qw * k / 2, d.Y - qh * k / 2, d.X + qw * k / 2, d.Y + qh * k / 2, q.U0, q.V0, q.U1, q.V1,
                                q.R, q.G, q.B, q.A, q.Blend, q.AlphaClip, q.Texture, HudQuadSource.Fill, -1, smooth: q.Smooth));
                            break;
                        }
            }
        }
        // HP2's duel, a phone: the default stick moves inward until its disc is clear of the game's own pictures that begin on
        // its outer side (the spell selector's column, the wand): TouchLayout.DuelStickAside. Taken once a duel, from the first
        // frame whose HUD draws a spell's picture, so the stick does not move while the selection changes; at most a quarter of
        // the height. A stick the player placed stays. NOT ORIGINAL (author 2026-12-31).
        static bool _duelAsideSet;
        static void SetDuelStickAside(IReadOnlyList<HudQuad> hud, int w, int h, IReadOnlyList<string> duelIcons)
        {
            bool drawn = false;
            if (duelIcons is not null)
                foreach (HudQuad q in hud)
                    foreach (string icon in duelIcons) if (q.Source == HudQuadSource.Tile && q.Texture == icon) drawn = true;
            if (!drawn) return;
            _duelAsideSet = true;
            if (!Layout.AtDefault(TouchPart.Move)) return;
            var c = Layout.Circle(TouchPart.Move, w, h);
            bool right = c.X > w / 2f;   // a left-handed layout: mirrored
            float cx = right ? w - c.X : c.X, gap = .015f * h, aside = 0;
            foreach (HudQuad q in hud)
            {
                if (q.Source != HudQuadSource.Tile || q.X1 <= q.X0 || q.Y1 <= q.Y0 || q.X1 - q.X0 > .5f * h || q.Y1 - q.Y0 > .5f * h) continue;
                float x0 = right ? w - q.X1 : q.X0, x1 = right ? w - q.X0 : q.X1;
                if (x0 >= cx || x1 >= w / 2f) continue;
                float dy = c.Y - Math.Clamp(c.Y, q.Y0 - gap, q.Y1 + gap);
                if (MathF.Abs(dy) < c.R) aside = MathF.Max(aside, x1 + gap + MathF.Sqrt(c.R * c.R - dy * dy) - cx);
            }
            TouchLayout.DuelStickAside = MathF.Min(aside, .25f * h) / h;
        }

        // The last overlay's discs, for a snapshot's journal ([TouchHud], --shot with --touch-controls).
        internal static void PrintOverlay()
        {
            foreach (var d in _overlayDiscs)
                Console.WriteLine(FormattableString.Invariant($"[TouchHud] control {d.Glyph} {d.X:0.#},{d.Y:0.#} r {d.R:0.#} alpha {d.Alpha:0.###}"));
        }
        // The same journal: every part's place as this frame's size and safe area give it, the sets the frame does not show too
        // (the editor's check holds its own places against these).
        internal static void PrintLayout(int w, int h)
        {
            foreach (var (set, parts) in new[] { ("foot", TouchLayout.PlayParts), ("duel", TouchLayout.DuelParts), ("lesson", TouchLayout.LessonParts) })
                foreach (var part in parts)
                {
                    var c = Layout.Circle(part, w, h);
                    Console.WriteLine(FormattableString.Invariant($"[TouchHud] layout {set} {part} {c.X:0.#},{c.Y:0.#} r {c.R:0.#}"));
                }
        }
        // A duel spell's picture: its longer side, of the disc's diameter (by eye, NOT ORIGINAL).
        const float DuelIconSize = 0.8f;
    }
}
