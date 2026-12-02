// HPEngine WINDOW DEVICE FOR CORE (IViewportDevice). Resolution "fits the monitor" (NOT ORIGINAL).
//
// Viewport size is window pixels (3D draws straight at swapchain size), ColorBytes is 4 (no 16/32 depth in the menu).
// Fullscreen covers the whole desktop without a monitor mode change: its size is always native, so the fullscreen
// mode list is the single native mode. Windowed: monitor modes that fit the largest window client area (WindowMax),
// plus that area itself.
//
// WHY NOT THE DESKTOP (seen on a MacBook, 3024x1964 px / 1512x982 pt): a window cannot be as large as the desktop —
// the OS keeps it inside the usable area (macOS visibleFrame: minus the menu bar and the Dock) together with its title
// bar. A listed 3024x1890 or 3024x1964 was set, macOS shrank the window to the 1512x824 pt that fit (3024x1648 px), the
// device honestly reported the applied size, and every larger choice showed the confirm dialog with nothing changed.
// The original never meets this: its windowed GetRes is the constant list up to 800x600 (WinDrv.dll.c:5126,
// UEConsoleCommand.WindowedResolutions); UWindowsViewport::ResizeViewport neither clamps nor refuses a window size
// (WinDrv.dll.c:15322-15342: AdjustWindowRect + MoveWindow of the requested size, viewport size = the request,
// :15297-15300). Offering monitor modes in a window is the port's own list (NOT ORIGINAL), so the
// list must offer only sizes a window can take.
// The script canvas (Canvas.SizeX/Y) is still set by PrepareStep: window / interface scale.
using System;
using HP1.UEScript;
using SDL;
using static SDL.SDL3;

namespace HPEngine
{
    public unsafe sealed class SdlViewportDevice : IViewportDevice
    {
        readonly SDL_Window* _w;
        // hostIndependentModes (--offscreen-window: judges and benches): the windowed list is the original's constant
        // windowed GetRes list (UEConsoleCommand.WindowedResolutions), not the host monitor's modes, so a scripted menu
        // route picks the same entry on every machine and display layout (core_thread_judge's Resolution pick).
        readonly bool _hostIndependentModes;
        public SdlViewportDevice(SDL_Window* window, bool hostIndependentModes = false)
        { _w = window; _hostIndependentModes = hostIndependentModes; PlatformFullscreen = PlatformFullscreenFlag; }

        (int W, int H) Pixels() { int w, h; SDL_GetWindowSizeInPixels(_w, &w, &h); return (w, h); }
        bool PlatformFullscreenFlag() => (SDL_GetWindowFlags(_w) & SDL_WindowFlags.SDL_WINDOW_FULLSCREEN) != 0;
        // The window's own fullscreen state; ViewportTests replace it to model a switch the platform defers.
        internal Func<bool> PlatformFullscreen;

        // The viewport state is the last ACCEPTED request until the window reaches it, as the original's viewport fields
        // (ResizeViewport stores the request: WinDrv disasm 0x1110eb25-0x1110eb4f, SizeX/SizeY = NewX/NewY at +0x70/+0x74,
        // BlitFlags = flags & ~0x20 at +0x190, then saves; it does not read the window back). SDL applies a request later
        // on some platforms (macOS animates fullscreen; X11/Wayland window managers may defer it): the device does not wait
        // for that inside the Core tick, it reports the request and reads the window again once the window is in the
        // requested mode (Settle, every window-loop iteration and every read).
        // ponytail: a request the window has not reached after 3 s (wall clock) is dropped and the window is read again
        // — the only end for a request the platform silently ignores (SDL reports no asynchronous failure); a live
        // X11/Wayland check (author) decides whether ENTER/LEAVE_FULLSCREEN events should end it instead.
        (int W, int H, bool Full)? _target;
        (int W, int H, bool Full) _before;
        long _targetAt;
        const long TargetMaxMs = 3000;

        // Called by the window loop each iteration and by every read: ends a request the window has reached (or one too
        // old), and signals the switch (ModeApplied) once.
        public void Settle()
        {
            if (_target is not { } t) return;
            var now = (Pixels(), PlatformFullscreen());
            // The request is whole logical units rounded to pixels; at a fractional scale (Windows 125%) the window manager's
            // size is up to one logical unit (ceil(scale) pixels) from it, so that much is the same size. A whole scale is exact.
            float d = SDL_GetWindowPixelDensity(_w);
            int tol = d > 0 && d != MathF.Floor(d) ? (int)MathF.Ceiling(d) : 0;
            bool reached = now.Item2 == t.Full && (t.Full || (Math.Abs(now.Item1.W - t.W) <= tol && Math.Abs(now.Item1.H - t.H) <= tol));
            if (!reached && Environment.TickCount64 - _targetAt < TargetMaxMs) return;
            _target = null;
            ModeApplied?.Invoke((now.Item1.Item1, now.Item1.Item2, now.Item2) != _before);
        }

        // Startup only (UGameEngine::Init, before the first tick and frame): the warm-up ticks read the window's pixel
        // size, so the startup mode is waited for here (bounded), not inside a tick.
        public void AwaitStartupMode()
        {
            while (_target is not null) { SDL_PumpEvents(); Settle(); if (_target is not null) SDL_Delay(10); }
        }

        (int W, int H, bool Full) State() { Settle(); return _target ?? (Pixels().W, Pixels().H, PlatformFullscreen()); }
        public int SizeX => State().W;
        public int SizeY => State().H;
        public int ColorBytes => 4;
        public bool Fullscreen => State().Full;

        (int W, int H) Desktop()
        {
            SDL_DisplayMode* d = SDL_GetDesktopDisplayMode(SDL_GetDisplayForWindow(_w));
            return d == null ? Pixels() : ((int)MathF.Round(d->w * d->pixel_density), (int)MathF.Round(d->h * d->pixel_density));
        }

        // Largest window client area in PIXELS: the display's usable bounds (points; SDL_GetDisplayUsableBounds excludes
        // the menu bar and the Dock/taskbar) minus the window decorations (points), times the window pixel density.
        (int W, int H) WindowMax()
        {
            SDL_Rect u;
            if (!SDL_GetDisplayUsableBounds(SDL_GetDisplayForWindow(_w), &u)) return Desktop();
            int top, left, bottom, right;
            if (!SDL_GetWindowBordersSize(_w, &top, &left, &bottom, &right))
            {
                if (!_bordersUnknownNoted) { _bordersUnknownNoted = true; Console.Error.WriteLine("[Viewport] window decoration size unknown (" + SDL_GetError() + "); window sizes limited by the usable display area only"); }
                top = left = bottom = right = 0;
            }
            return WindowLimit((u.w, u.h), (top, left, bottom, right), SDL_GetWindowPixelDensity(_w));
        }
        bool _bordersUnknownNoted;

        // Pure part of WindowMax (tested in hpengine/tests/ViewportTests): usable points minus borders, to pixels (floor:
        // a size that does not fit by a fraction of a point is not offered).
        public static (int W, int H) WindowLimit((int W, int H) usablePoints, (int Top, int Left, int Bottom, int Right) borders, float density)
        {
            if (!(density > 0)) density = 1f;
            return ((int)MathF.Floor((usablePoints.W - borders.Left - borders.Right) * density),
                    (int)MathF.Floor((usablePoints.H - borders.Top - borders.Bottom) * density));
        }

        public string DisplayModes
        {
            get
            {
                if (OperatingSystem.IsIOS()) return ModeList(Array.Empty<(int, int)>(), Pixels(), true);
                if (_hostIndependentModes && !Fullscreen) return UEConsoleCommand.WindowedResolutions;
                var modes = new List<(int, int)>();
                int n;
                SDL_DisplayMode** list = SDL_GetFullscreenDisplayModes(SDL_GetDisplayForWindow(_w), &n);
                if (list != null)
                {
                    for (int i = 0; i < n; i++)
                        modes.Add(((int)MathF.Round(list[i]->w * list[i]->pixel_density), (int)MathF.Round(list[i]->h * list[i]->pixel_density)));
                    SDL_free(list);
                }
                return Fullscreen ? ModeList(modes, Desktop(), true) : ModeList(modes, WindowMax(), false);
            }
        }

        // "WxH" space-separated by ascending area (as GetRes): fullscreen has only the desktop (`limit`); windowed has
        // modes that fit `limit` (WindowMax), without repeats, plus `limit` itself.
        public static string ModeList(IEnumerable<(int W, int H)> modes, (int W, int H) limit, bool fullscreen)
        {
            if (fullscreen) return $"{limit.W}x{limit.H}";
            var set = new HashSet<(int, int)> { limit };
            foreach (var (w, h) in modes) if (w > 0 && h > 0 && w <= limit.W && h <= limit.H) set.Add((w, h));
            return string.Join(" ", set.OrderBy(m => (long)m.Item1 * m.Item2).ThenBy(m => m.Item1).Select(m => $"{m.Item1}x{m.Item2}"));
        }

        // Startup window (UGameEngine::Init -> OpenWindow): Core's chain UEViewportStartup.Open picks the mode, falls back
        // from fullscreen to windowed (WinDrv.dll.c:4909-4921) and saves the APPLIED size into the mode's key pair
        // (WinDrv.dll.c:15366-15379). debugSize (--size) is a debug window outside the shipped chain: not saved.
        public static void OpenStartup(IViewportDevice vp, UEConfig config, string commandLine, (int W, int H)? debugSize)
        {
            if (OperatingSystem.IsIOS()) return;   // UIKit has already sized the fullscreen drawable.
            if (debugSize is { } s) vp.Resize(s.W, s.H, 0, false);
            else UEViewportStartup.Process.Open(config, commandLine, vp);
        }

        // Called after a switch the window really reached, with whether the mode differs from before (the frontend
        // re-applies the mouse capture only then).
        public Action<bool> ModeApplied;

        // Returns at once, as the original ResizeViewport: Applied once the platform has accepted the request (the state
        // above then reports it), Rejected only when SDL refuses the call.
        public ViewportResizeOutcome Resize(int sizeX, int sizeY, int colorBytes, bool fullscreen)
        {
            if (OperatingSystem.IsIOS())
                return fullscreen && (sizeX, sizeY) == Pixels() ? ViewportResizeOutcome.Applied : ViewportResizeOutcome.Rejected;
            Settle();
            var before = _target ?? (Pixels().W, Pixels().H, PlatformFullscreen());
            (int W, int H) size;
            if (fullscreen)
            {
                // The startup window is created hidden; a hidden window may defer the fullscreen switch.
                if (!_hostIndependentModes && (SDL_GetWindowFlags(_w) & SDL_WindowFlags.SDL_WINDOW_HIDDEN) != 0) SDL_ShowWindow(_w);
                if (!SDL_SetWindowFullscreenMode(_w, null) || !SDL_SetWindowFullscreen(_w, true)) return ViewportResizeOutcome.Rejected;
                size = Desktop();
            }
            else
            {
                // Also cancels a fullscreen request the window has not reached yet.
                if ((PlatformFullscreen() || before.Full) && !SDL_SetWindowFullscreen(_w, false)) return ViewportResizeOutcome.Rejected;
                float d = SDL_GetWindowPixelDensity(_w);
                if (!(d > 0)) d = 1f;
                // A judge window (hostIndependentModes: hidden, never on screen) takes the request as is, like the original's
                // ResizeViewport (no clamp, WinDrv.dll.c:15322-15342): limited by the host's usable display area, the canvas
                // (and script state read from it, HP2 CutSceneManager.fCurrBorderHeight) followed the Dock and menu bar.
                var (mw, mh) = _hostIndependentModes ? (sizeX, sizeY) : WindowMax();
                int pw = (int)MathF.Round(Math.Min(sizeX, mw) / d), ph = (int)MathF.Round(Math.Min(sizeY, mh) / d);
                if (!SDL_SetWindowSize(_w, pw, ph)) return ViewportResizeOutcome.Rejected;
                size = ((int)MathF.Round(pw * d), (int)MathF.Round(ph * d));   // the pixels the window takes
            }
            if (_target is null) _before = before;
            _target = (size.W, size.H, fullscreen);
            _targetAt = Environment.TickCount64;
            Settle();
            return ViewportResizeOutcome.Applied;
        }
    }
}
