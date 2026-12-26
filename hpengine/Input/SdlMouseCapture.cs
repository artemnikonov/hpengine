// OS half of SetMouseCapture for the SDL window (InputStage.OsCapture). WinDrv FUN_11109280 (WinDrv.dll.c:11541-11600):
// capture = SetForegroundWindow, cursor to the client centre, SetCapture, ShowCursor(0), ClipCursor(client);
// release = ShowCursor(1), cursor back, ClipCursor(NULL). SDL relative mode is that set (hidden, confined, centred,
// deltas); SDL_RaiseWindow is SetForegroundWindow. It executes InputStage's decision, decides nothing.
using System;
using System.Runtime.InteropServices;
using SDL;
using static SDL.SDL3;

namespace HPEngine.Input
{
    public static unsafe class SdlMouseCapture
    {
        public static Action<string> Log = Console.WriteLine;

        // Windows delivers the click that activates an inactive window (WM_MOUSEACTIVATE -> MA_ACTIVATE); macOS swallows
        // it unless the view accepts the first mouse. Set before the window gets mouse events.
        public static void Init() => SDL_SetHint(SDL_HINT_MOUSE_FOCUS_CLICKTHROUGH, "1");

        public static void Apply(SDL_Window* w, bool captured)
        {
            if (captured)
            {
                SDL_RaiseWindow(w);
                // SDL skips a mode it already has; off -> on runs the platform capture again (macOS: warp to the centre,
                // CGAssociateMouseAndMouseCursorPosition(NO), [NSCursor hide]) after a mode switch or a focus return.
                SDL_SetWindowRelativeMouseMode(w, false);
                if (OperatingSystem.IsMacOS()) MacReleaseStuckMove(w);
                if (!SDL_SetWindowRelativeMouseMode(w, true)) Log($"[Mouse] relative mode refused: {SDL_GetError()}");
            }
            else SDL_SetWindowRelativeMouseMode(w, false);
            Log($"[Mouse] capture {(captured ? "on" : "off")}: relative {SDL_GetWindowRelativeMouseMode(w)}, focus {(SDL_GetWindowFlags(w) & SDL_WindowFlags.SDL_WINDOW_INPUT_FOCUS) != 0}");
        }

        // SDL 3 cocoa (SDL_cocoawindow.m windowWillMove / sendEvent): any NSWindowWillMoveNotification sets the listener's
        // isMoving, and only a left mouse-up clears it; while it is set Cocoa_SetRelativeMouseMode returns early (no
        // confinement, no hide) yet SDL reports relative mode on. A mode switch moves the window, so the cursor stayed
        // free and visible next to the drawn one until a click. With no button held there is no user drag: finish it.
        static void MacReleaseStuckMove(SDL_Window* w)
        {
            IntPtr nswindow = SDL_GetPointerProperty(SDL_GetWindowProperties(w), SDL_PROP_WINDOW_COCOA_WINDOW_POINTER, IntPtr.Zero);
            if (nswindow == IntPtr.Zero) return;
            IntPtr listener = Msg(nswindow, Sel("delegate"));
            if (listener == IntPtr.Zero || MsgBool(listener, Sel("respondsToSelector:"), Sel("isMoving")) == 0) return;
            if (MsgBool(listener, Sel("isMoving")) == 0) return;
            float x, y;
            if (SDL_GetGlobalMouseState(&x, &y) != 0) return;
            Msg(listener, Sel("windowDidFinishMoving"));
            Log("[Mouse] macOS: window stuck in a move (SDL isMoving) released");
        }

        // NOT ORIGINAL (platform, macOS 14+ cooperative activation; author 2026-11-27). The game is the launcher's child
        // process, so nothing activates it; the launcher (active at Play) only yields to it (Launcher.handFocus,
        // NSApp.yieldActivation(to:)) and the game asks itself, ONCE its window loop runs and pumps events: an activation
        // delivered while the startup load blocked the window thread went to another app when the thread resumed (HP2:
        // launcher focus log, GoLand frontmost). NSApp.activate (macOS 14+) is the request; SDL_RaiseWindow then
        // makeKeyAndOrderFront's the window (and on macOS 13 activates through activateIgnoringOtherApps).
        public static void MacActivate(SDL_Window* w)
        {
            IntPtr app = Msg(ObjcClass("NSApplication"), Sel("sharedApplication"));
            if (app != IntPtr.Zero && MsgBool(app, Sel("respondsToSelector:"), Sel("activate")) != 0) Msg(app, Sel("activate"));
            SDL_RaiseWindow(w);
            Log("[Focus] activation requested: " + MacActivation(w));
        }

        // Whether the frontmost app is this process's parent (the launcher that started the game) and this app is not active.
        public static bool MacFrontmostIsParent()
        {
            IntPtr app = Msg(ObjcClass("NSApplication"), Sel("sharedApplication"));
            if (app == IntPtr.Zero || MsgBool(app, Sel("isActive")) != 0) return false;
            IntPtr front = Msg(Msg(ObjcClass("NSWorkspace"), Sel("sharedWorkspace")), Sel("frontmostApplication"));
            return front != IntPtr.Zero && (int)Msg(front, Sel("processIdentifier")) == getppid();
        }

        // Whether this process is the frontmost app. With the window still without input focus that is the state the run
        // log of 2026-12-25 shows for the first 10 s of a start (launcher focus log: "game active" at 1.7 s; the window:
        // nofocus until a second request): activation arrived after the one SDL_RaiseWindow, so nothing made the window key.
        public static bool MacFrontmostIsSelf()
        {
            IntPtr front = Msg(Msg(ObjcClass("NSWorkspace"), Sel("sharedWorkspace")), Sel("frontmostApplication"));
            return front != IntPtr.Zero && (int)Msg(front, Sel("processIdentifier")) == Environment.ProcessId;
        }
        [DllImport("libc")] static extern int getppid();

        // Diagnostics only (author 2026-11-27): who holds activation when the game asks for it.
        public static string MacActivation(SDL_Window* w)
        {
            IntPtr app = Msg(ObjcClass("NSApplication"), Sel("sharedApplication"));
            IntPtr front = Msg(Msg(ObjcClass("NSWorkspace"), Sel("sharedWorkspace")), Sel("frontmostApplication"));
            string Str(IntPtr ns) => ns == IntPtr.Zero ? null : Marshal.PtrToStringUTF8(Msg(ns, Sel("UTF8String")));
            string who = front == IntPtr.Zero ? "none" : (Str(Msg(front, Sel("bundleIdentifier"))) ?? Str(Msg(front, Sel("localizedName"))) ?? "?")
                + $" (pid {(int)Msg(front, Sel("processIdentifier"))})";
            return $"app active {app != IntPtr.Zero && MsgBool(app, Sel("isActive")) != 0}, window focus {(SDL_GetWindowFlags(w) & SDL_WindowFlags.SDL_WINDOW_INPUT_FOCUS) != 0}, frontmost {who}, own pid {Environment.ProcessId}";
        }

        const string ObjC = "/usr/lib/libobjc.A.dylib";
        [DllImport(ObjC, EntryPoint = "objc_getClass")] static extern IntPtr ObjcClass(string name);
        [DllImport(ObjC, EntryPoint = "sel_registerName")] static extern IntPtr Sel(string name);
        [DllImport(ObjC, EntryPoint = "objc_msgSend")] static extern IntPtr Msg(IntPtr self, IntPtr sel);
        [DllImport(ObjC, EntryPoint = "objc_msgSend")] static extern byte MsgBool(IntPtr self, IntPtr sel);
        [DllImport(ObjC, EntryPoint = "objc_msgSend")] static extern byte MsgBool(IntPtr self, IntPtr sel, IntPtr arg);
    }
}
