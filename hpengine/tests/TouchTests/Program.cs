using HP1.UEScript;
using HPEngine.Hud;
using HPEngine.Input;
using SDL;
using static SDL.SDL_EventType;

if (OperatingSystem.IsIOS())
{
    Console.WriteLine("REFUSED: desktop touch mode branches are unavailable on iOS");
    return 3;
}

const int width = 1280, height = 720;
const uint menu = 1u << UEInput.PadStart, cast = 1u << UEInput.PadWest, jump = 1u << UEInput.PadSouth;
var quads = new List<HudQuad>();
var pointer = new List<(float X, float Y, bool? Down)>();
var motion = new List<(float X, float Y)>();
bool physical = false;
int physicalReads = 0;
TouchControls.MenuPointer = (x, y, down) => pointer.Add((x, y, down));
TouchControls.MouseMotion = (x, y) => motion.Add((x, y));

void Check(bool ok, string description)
{
    if (!ok) throw new InvalidOperationException(description);
    Console.WriteLine($"PASS: {description}");
}

bool PhysicalPad()
{
    physicalReads++;
    return physical;
}

unsafe void Send(SDL_EventType type, ulong finger = 1, float x = 0, float y = 0, ulong device = 1)
{
    SDL_Event e = default;
    e.tfinger.type = type;
    e.tfinger.touchID = (SDL_TouchID)device;
    e.tfinger.fingerID = (SDL_FingerID)finger;
    e.tfinger.x = x;
    e.tfinger.y = y;
    TouchControls.Feed(e, PhysicalPad);
}

bool Read(out UEInput.GamepadState state)
{
    state = physical ? new UEInput.GamepadState { LeftX = 1200, RightY = -300, Buttons = jump } : default;
    return TouchControls.MergeGamepad(physical, ref state);
}

int Overlay(bool tracing = false, bool control = false)
{
    quads.Clear();
    TouchControls.AppendOverlay(quads, width, height, tracing, control);
    return quads.Count;
}

TouchControls.UpdateContext(width, height, tracing: false, control: false);
Send(SDL_EVENT_FINGER_DOWN, x: 0.5f, y: 0.5f);
Check(pointer.Count == 0 && physicalReads == 0 && !Read(out _) && Overlay() == 0, "desktop without touch opt-in");

TouchControls.LinuxEnabled = true;
Send(SDL_EVENT_FINGER_DOWN, x: 0.5f, y: 0.5f, device: ulong.MaxValue);
Check(pointer.Count == 0 && physicalReads == 0 && !Read(out _) && Overlay() == 0, "mouse-generated touch does not create a virtual pad");

physical = true;
Send(SDL_EVENT_FINGER_DOWN, x: 50f / width, y: 50f / height);
Check(pointer.Count == 1 && pointer[0].Down == true && MathF.Abs(pointer[0].X - 50) < 0.01f
    && MathF.Abs(pointer[0].Y - 50) < 0.01f && Read(out var pad) && pad.Buttons == jump && Overlay() == 0,
    "physical pad in menu: former Menu zone routes to pointer and the overlay and virtual button are absent");
Send(SDL_EVENT_FINGER_DOWN, x: 0.8f, y: 0.8f, device: 2);
Send(SDL_EVENT_FINGER_UP, device: 2);
Send(SDL_EVENT_FINGER_MOTION, x: 0.5f, y: 0.25f);
Send(SDL_EVENT_FINGER_CANCELED);
Check(pointer.Count == 3 && pointer[1] == (width * 0.5f, height * 0.25f, (bool?)null)
    && pointer[2].Down == false, "owner alone drags and releases a menu tap, even with the same finger ID on another device");

TouchControls.UpdateContext(width, height, tracing: true, control: false);
Send(SDL_EVENT_FINGER_DOWN, x: 50f / width, y: 50f / height);
Send(SDL_EVENT_FINGER_DOWN, finger: 2, x: 0.2f, y: 0.2f);
Send(SDL_EVENT_FINGER_MOTION, finger: 2, x: 0.3f, y: 0.3f);
Send(SDL_EVENT_FINGER_MOTION, x: 0.13f, y: 0.25f);
Check(motion.Count == 1 && motion[0].X > 0 && motion[0].Y > 0 && Read(out pad) && pad.Buttons == (jump | cast)
    && Overlay(tracing: true) == 0, "physical pad in lesson: one drawing finger holds Cast and moves the mouse without virtual Menu");
Send(SDL_EVENT_FINGER_UP);
Check(Read(out pad) && pad.Buttons == jump, "lifting the drawing finger releases Cast");
Send(SDL_EVENT_FINGER_DOWN);
Send(SDL_EVENT_WINDOW_FOCUS_LOST);
Check(Read(out pad) && pad.Buttons == jump, "focus loss releases Cast");

TouchControls.UpdateContext(width, height, tracing: false, control: true);
physical = false;
Check(Read(out pad) && Overlay(control: true) > 0, "disconnect restores the virtual pad and its overlay");
Send(SDL_EVENT_FINGER_DOWN, x: (width - 0.14f * height) / width, y: 0.85f);
Send(SDL_EVENT_FINGER_DOWN, finger: 2, x: 0.2f, y: 0.5f);
Send(SDL_EVENT_FINGER_MOTION, finger: 2, x: 0.25f, y: 0.5f);
Send(SDL_EVENT_FINGER_DOWN, finger: 3, x: 50f / width, y: 50f / height);
Check(Read(out pad) && pad.Buttons == (jump | menu) && pad.LeftX > 0,
    "touch-only gameplay: visible virtual buttons and stick feed the pad");
physical = true;
Check(Read(out pad) && pad.LeftX == 1200 && pad.RightY == -300 && pad.Buttons == jump && Overlay(control: true) == 0,
    "reconnect releases virtual controls and preserves physical axes and buttons");
Send(SDL_EVENT_FINGER_DOWN, finger: 4, x: 50f / width, y: 50f / height);
Check(Read(out pad) && pad.Buttons == jump, "physical pad in gameplay: a touch in the hidden Menu zone does not send Start");
Send(SDL_EVENT_WINDOW_FOCUS_LOST);

TouchControls.UpdateContext(width, height, tracing: false, control: false);
Send(SDL_EVENT_FINGER_DOWN, x: 0.5f, y: 0.5f);
TouchControls.UpdateContext(width, height, tracing: false, control: true);
Send(SDL_EVENT_FINGER_MOTION, x: 0.6f, y: 0.5f);
Check(pointer.Count == 5 && pointer[3].Down == true && pointer[4].Down == false,
    "leaving the menu releases an active touch before the next input tick");
return 0;
