// HP3 (UE2 WinDrv) device side of UWindowsViewport: UpdateInput, the poll UViewport::ReadInput makes before UInput::ReadInput.
// Unlike HP1's WinDrv, the HP3 game reads the mouse only through DirectInput here (its WM_MOUSEMOVE / button / wheel cases
// post no input event outside the editor, WndProc body [HP3 WinDrv 0x11108580]), so mouse axes, buttons and the wheel reach
// UInput inside the PlayerController's tick, in the device's buffered order. Keys come from the window procedure
// (WM_KEYDOWN / WM_KEYUP -> CauseInputEvent) between ticks; the final loop releases a key the device reports up.
using System;
using System.Collections.Generic;

namespace HP1.UEScript
{
    public sealed partial class UEInput
    {
        // One DIDEVICEOBJECTDATA of the mouse (DIMOUSESTATE offsets): dwOfs 0 X, 4 Y, 8 Z (wheel), 0xc..0x13 buttons 0..7 (dwData
        // bit 7 = down); dwData the relative count (axes) — the device's own units, no OS acceleration.
        public struct DIMouseData { public int Ofs, Data; }
        // IDirectInputDevice8::GetDeviceData(sizeof, &data, &count = 1): false when the buffer is empty (count 0). The frontend's
        // buffer; null = no mouse device (headless).
        public delegate bool DIMouseRead(out DIMouseData data);
        public DIMouseRead Hp3Mouse;
        // UWindowsClient MouseXMultiplier (+200) / MouseYMultiplier (+0xcc), config [WinDrv.WindowsClient]; 0 reads as 1.0.
        public float Hp3MouseXMultiplier, Hp3MouseYMultiplier;

        // UWindowsViewport::UpdateInput(Reset, DeltaSeconds). cause: CauseInputEvent (Client->Engine->InputEvent). Not here: the
        // IME context check (+0x1b8), the Reset's SetKeyboardState of the toggle keys (OS state, no input event), and the
        // DirectInput joystick block: it runs only with UseJoystick (Client +0xc0), False in the shipped Default.ini — the host
        // refuses a True loudly.
        // Original: WinDrv.dll ?UpdateInput@UWindowsViewport@@UAEXHM@Z [HP3 WinDrv thunk 0x11101064, body 0x11105f00]
        // delta: the poll's DeltaSeconds (UViewport::ReadInput's; 0 for the Reset call), for the gamepad's rates only.
        public void UpdateInputHp3(bool reset, Func<int, InputAction, float, bool> cause, float delta = 0f)
        {
            var handled = new bool[256];
            // improvement D-75 for HP3 (UEInput.Hp3Gamepad.cs): the pad at the DirectInput joystick block's place [0x11106024]
            if (_gamepad is not null)
            {
                _pollDelta = delta;
                _inPadPoll = true;   // which device the input comes from (PadView, NoteDevice)
                try { PollGamepadHp3(cause, handled); } finally { _inPadPoll = false; }
            }
            // [0x111062e6..]: MouseX/YMultiplier, 0 -> 1.0
            float mx = Hp3MouseXMultiplier == 0f ? 1f : Hp3MouseXMultiplier, my = Hp3MouseYMultiplier == 0f ? 1f : Hp3MouseYMultiplier;
            // GetDeviceData one element at a time until the count comes back 0 (a failure re-acquires and ends the loop)
            while (Hp3Mouse is not null && Hp3Mouse(out DIMouseData d))
            {
                switch (d.Ofs)
                {
                    // fild dwData; fmul Multiplier (; fchs for Y); fstp dword [0x11106373..0x111063a2]
                    case 0: cause(0xe4, InputAction.Axis, (float)((double)d.Data * mx)); break;
                    case 4: cause(0xe5, InputAction.Axis, (float)-((double)d.Data * my)); break;
                    case 8:
                        cause(0xe7, InputAction.Axis, d.Data);
                        int wheel = d.Data < 0 ? 0xed : d.Data > 0 ? 0xec : 0;
                        if (wheel != 0) { cause(wheel, InputAction.Press, 0f); cause(wheel, InputAction.Release, 0f); }
                        break;
                    default:
                        // 0xc: GetSystemMetrics(SM_SWAPBUTTON) ? 2 : 1; 0xd: the other; 0xe: IK_MiddleMouse 4; 0xf..0x13: 0xc1..0xc5.
                        // The host's mouse is not swapped (SDL reports the buttons as pressed).
                        int key = d.Ofs switch { 0xc => 1, 0xd => 2, 0xe => 4, >= 0xf and <= 0x13 => 0xc1 + d.Ofs - 0xf, _ => -1 };
                        if (key >= 0) cause(key, (sbyte)d.Data < 0 ? InputAction.Press : InputAction.Release, 0f);
                        break;
                }
            }
            // [0x11106563]: the mouse buttons are the mouse device's, never the final loop's
            handled[1] = handled[2] = handled[4] = true;
            for (int k = 0xc1; k <= 0xc5; k++) handled[k] = true;
            bool focused = reset && DeviceFocused;   // GetFocus() == the viewport window
            IReadOnlyList<string> names = KeyNamesByIndex();
            // keys 0..0xff: KeyDown and GetKeyState up -> Release; else on Reset with focus GetKeyState down -> Press. Key 0xff:
            // KeyDownTable has 0xff entries and Process asserts a key below 0xff, so it is never down here (not walked).
            for (int k = 0; DeviceDown is not null && k < names.Count && k < 0xff; k++)
            {
                if (handled[k]) continue;
                if (_down.Contains(names[k])) { if (!DeviceDown(names[k])) cause(k, InputAction.Release, 0f); }
                else if (focused && DeviceDown(names[k])) cause(k, InputAction.Press, 0f);
            }
            _padConnected = _gamepad is not null && _padRead;   // improvement D-75: pad defaults end after the releases
        }

        // Key index -> EInputKey name (no IK_), the frontend's device names; -1 when the loaded enum has no such name.
        public static int KeyIndex(string name)
        {
            IReadOnlyList<string> names = KeyNamesByIndex();
            for (int i = 0; i < names.Count; i++) if (string.Equals(names[i], name, StringComparison.OrdinalIgnoreCase)) return i;
            return -1;
        }
    }
}
