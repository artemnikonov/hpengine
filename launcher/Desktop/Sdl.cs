// The launcher's gamepad: the SDL3 library HPEngine ships beside it (HPEngine/SDL3.dll, libSDL3.so; no copy of its own),
// loaded at run time and polled by MainWindow.StartGamepad. No library or no pad: the window works by mouse and keyboard.
// Buttons in SDL_GamepadButton order (SOUTH 0 = A, EAST 1 = B, NORTH 3 = Y, START 6, LEFT/RIGHT_SHOULDER 9/10, DPAD 11..14:
// Logic.cs PadMap numbers); the left stick past half way counts as the d-pad (PadMap.Stick).
using System.Runtime.InteropServices;

namespace HPEngine.Launcher;

public static unsafe class Gamepad
{
    static delegate* unmanaged[Cdecl]<uint, byte> _init;
    static delegate* unmanaged[Cdecl]<void> _pump;
    static delegate* unmanaged[Cdecl]<uint, uint, void> _flush;
    static delegate* unmanaged[Cdecl]<int*, uint*> _list;
    static delegate* unmanaged[Cdecl]<void*, void> _free;
    static delegate* unmanaged[Cdecl]<uint, nint> _open;
    static delegate* unmanaged[Cdecl]<nint, byte> _connected;
    static delegate* unmanaged[Cdecl]<nint, void> _close;
    static delegate* unmanaged[Cdecl]<nint, int, byte> _button;
    static delegate* unmanaged[Cdecl]<nint, int, short> _axis;
    static readonly Dictionary<uint, nint> _pads = new();   // SDL instance id -> the open pad

    public static bool Load(string dir)
    {
        foreach (var n in new[] { "SDL3.dll", "libSDL3.so", "libSDL3.so.0", "libSDL3.dylib" })
            if (NativeLibrary.TryLoad(Path.Combine(dir, n), out var lib))
            {
                try
                {
                    _init = (delegate* unmanaged[Cdecl]<uint, byte>)NativeLibrary.GetExport(lib, "SDL_InitSubSystem");
                    _pump = (delegate* unmanaged[Cdecl]<void>)NativeLibrary.GetExport(lib, "SDL_PumpEvents");
                    _flush = (delegate* unmanaged[Cdecl]<uint, uint, void>)NativeLibrary.GetExport(lib, "SDL_FlushEvents");
                    _list = (delegate* unmanaged[Cdecl]<int*, uint*>)NativeLibrary.GetExport(lib, "SDL_GetGamepads");
                    _free = (delegate* unmanaged[Cdecl]<void*, void>)NativeLibrary.GetExport(lib, "SDL_free");
                    _open = (delegate* unmanaged[Cdecl]<uint, nint>)NativeLibrary.GetExport(lib, "SDL_OpenGamepad");
                    _connected = (delegate* unmanaged[Cdecl]<nint, byte>)NativeLibrary.GetExport(lib, "SDL_GamepadConnected");
                    _close = (delegate* unmanaged[Cdecl]<nint, void>)NativeLibrary.GetExport(lib, "SDL_CloseGamepad");
                    _button = (delegate* unmanaged[Cdecl]<nint, int, byte>)NativeLibrary.GetExport(lib, "SDL_GetGamepadButton");
                    _axis = (delegate* unmanaged[Cdecl]<nint, int, short>)NativeLibrary.GetExport(lib, "SDL_GetGamepadAxis");
                }
                catch (EntryPointNotFoundException) { return false; }
                return _init(0x2000u) != 0;   // SDL_INIT_GAMEPAD
            }
        return false;
    }

    // The pressed buttons of every connected pad together, as bits (1 << button): a Steam Deck's own controls are always
    // connected, and can be listed before a controller used beside them. null: no pad connected.
    public static uint? Read()
    {
        // SDL_UpdateGamepads alone reads the known pads, but on Linux does not find one connected later. The events are not used.
        _pump(); _flush(0, 0xFFFF);
        foreach (var (id, pad) in _pads)
            if (_connected(pad) == 0) { _close(pad); _pads.Remove(id); }
        int n; uint* ids = _list(&n);
        if (ids != null)
        {
            for (int i = 0; i < n; i++)
                if (!_pads.ContainsKey(ids[i]) && _open(ids[i]) is var pad && pad != 0) _pads[ids[i]] = pad;
            _free(ids);
        }
        if (_pads.Count == 0) return null;
        uint bits = 0;
        foreach (var pad in _pads.Values)
        {
            for (int b = 0; b <= PadMap.Right; b++) if (_button(pad, b) != 0) bits |= 1u << b;
            bits |= PadMap.Stick(_axis(pad, 0) / 32767.0, _axis(pad, 1) / 32767.0);
        }
        return bits;
    }
}
