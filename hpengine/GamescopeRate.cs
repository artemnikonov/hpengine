// GAMESCOPE PRESENT RATE (NOT ORIGINAL; render scheduling only, CLAUDE.md §1). Under gamescope (Steam Deck Game Mode) the
// window's display mode is the Xwayland mode (90 Hz on the OLED Deck) whatever Steam's frame limit or refresh setting is,
// and gamescope does not hold the app's FIFO swapchain at the limit (Deck A/B 2026-12-12: 87-90 frames/s drawn with
// the 60 Hz limit on, acquire wait 0.12 ms, so PresentClock sees nothing). Steam publishes the settings on the Xwayland root
// window of gamescope's Xwayland server 0 — Steam's, not the game's (round 2: on the game's DISPLAY=:1 they are absent):
// GAMESCOPE_FPS_LIMIT (the frame limit, 0 = none) and GAMESCOPE_DISPLAY_REFRESH_RATE_FEEDBACK (the panel's current
// refresh). The rate frames are shown at is the lower of the two. Read through libX11, only when GAMESCOPE_WAYLAND_DISPLAY
// is set: the server is the X display in /tmp/.X11-unix whose root says GAMESCOPE_XWAYLAND_SERVER_ID 0 and the same
// GAMESCOPE_PID as the window's DISPLAY; polled once a second by the window loop (Steam's quick menu changes them
// while the game runs). Anything missing (no libX11, no display, no atom) -> 0: the caller keeps the other sources.
using System.Runtime.InteropServices;

namespace HPEngine
{
    static unsafe class GamescopeRate
    {
        static bool _tried;
        static nint _dpy, _root, _limitAtom, _refreshAtom;
        static delegate* unmanaged<nint, nint, nint, nint, nint, int, nint, nint*, int*, nuint*, nuint*, byte**, int> _getProp;
        static delegate* unmanaged<void*, int> _free;

        public static string Server = "";   // the X display read (for the log)

        // GAMESCOPE_LIMITER_FILE's 4 bytes (uint32) as the Gamescope WSI layer reads them; -1 if absent. Logged only (round 3
        // evidence: 1 at Steam idle, meaning unknown).
        public static long LimiterFile()
        {
            try { byte[] b = File.ReadAllBytes(Environment.GetEnvironmentVariable("GAMESCOPE_LIMITER_FILE") ?? ""); return b.Length >= 4 ? BitConverter.ToUInt32(b, 0) : -1; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return -1; }
        }

        public static bool Active => OperatingSystem.IsLinux() && Environment.GetEnvironmentVariable("GAMESCOPE_WAYLAND_DISPLAY") is { Length: > 0 };

        // (frame limit, panel refresh) as Steam published them; 0 where absent. Raw values, for the log.
        public static (uint Limit, uint Refresh) Read()
        {
            if (!Open()) return (0, 0);
            return (Cardinal(_limitAtom), Cardinal(_refreshAtom));
        }

        // The rate gamescope shows the window's frames at: min(limit, refresh) over the values present; 0 if neither is.
        public static double Hz(uint limit, uint refresh)
            => limit > 0 && refresh > 0 ? Math.Min(limit, refresh) : Math.Max(limit, refresh);

        static bool Open()
        {
            if (_tried) return _dpy != 0;
            _tried = true;
            if (!Active || !NativeLibrary.TryLoad("libX11.so.6", out nint x11)) return false;
            var open = (delegate* unmanaged<byte*, nint>)NativeLibrary.GetExport(x11, "XOpenDisplay");
            var root = (delegate* unmanaged<nint, nint>)NativeLibrary.GetExport(x11, "XDefaultRootWindow");
            var atom = (delegate* unmanaged<nint, byte*, int, nint>)NativeLibrary.GetExport(x11, "XInternAtom");
            _getProp = (delegate* unmanaged<nint, nint, nint, nint, nint, int, nint, nint*, int*, nuint*, nuint*, byte**, int>)NativeLibrary.GetExport(x11, "XGetWindowProperty");
            _free = (delegate* unmanaged<void*, int>)NativeLibrary.GetExport(x11, "XFree");
            nint pidAtom;
            nint own = open(null);   // $DISPLAY, the game's Xwayland
            if (own == 0) return false;
            fixed (byte* a = "GAMESCOPE_PID\0"u8) pidAtom = atom(own, a, 0);
            uint pid = Cardinal(own, root(own), pidAtom);
            if (pid == 0) return false;
            string[] sockets;
            try { sockets = Directory.GetFiles("/tmp/.X11-unix", "X*"); } catch (IOException) { return false; } catch (UnauthorizedAccessException) { return false; }
            foreach (string sock in sockets)
            {
                if (!int.TryParse(Path.GetFileName(sock).AsSpan(1), out int n)) continue;
                byte[] name = System.Text.Encoding.ASCII.GetBytes($":{n}\0");
                nint d;
                fixed (byte* nm = name) d = open(nm);
                if (d == 0) continue;
                nint r = root(d);
                nint pa, ia;
                fixed (byte* a = "GAMESCOPE_PID\0"u8) pa = atom(d, a, 0);
                fixed (byte* a = "GAMESCOPE_XWAYLAND_SERVER_ID\0"u8) ia = atom(d, a, 0);
                if (Cardinal(d, r, pa) == pid && Cardinal(d, r, ia, out bool present) == 0 && present)
                {
                    _dpy = d; _root = r; Server = $":{n}";
                    fixed (byte* l = "GAMESCOPE_FPS_LIMIT\0"u8) _limitAtom = atom(d, l, 0);
                    fixed (byte* rr = "GAMESCOPE_DISPLAY_REFRESH_RATE_FEEDBACK\0"u8) _refreshAtom = atom(d, rr, 0);
                    break;
                }
                // ponytail: other displays stay open (at most a few sockets, once per process)
            }
            if (_dpy == 0) return false;
            return true;
        }

        static uint Cardinal(nint property) => Cardinal(_dpy, _root, property);
        static uint Cardinal(nint dpy, nint win, nint property) => Cardinal(dpy, win, property, out _);
        static uint Cardinal(nint dpy, nint win, nint property, out bool present)
        {
            present = false;
            if (property == 0) return 0;
            nint type; int format; nuint n, after; byte* data = null;
            // XA_CARDINAL = 6; format 32 items are C longs (8 bytes on x64)
            if (_getProp(dpy, win, property, 0, 1, 0, 6, &type, &format, &n, &after, &data) != 0 || data == null) return 0;
            present = format == 32 && n >= 1;
            uint v = present ? (uint)*(long*)data : 0;
            _free(data);
            return v;
        }
    }
}
