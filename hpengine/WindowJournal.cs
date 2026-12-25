// THE WINDOW'S STATE IN THE RUN LOG (run log only, NOT ORIGINAL; reads the OS window, decides nothing). A frame the swapchain
// holds looks the same in the log whether the display held it or the player switched to another program (the author's
// journals of 2026-12-21/22: every ~530 ms wait on macOS sits next to a mouse-capture line, i.e. Cmd+Tab). So: one line per
// change of the window's focus, visibility or display, with a wall clock, and the state on every hitch line.
using SDL;
using static SDL.SDL3;

namespace HPEngine
{
    static unsafe class WindowJournal
    {
        // "[Window] <what> wall=HH:mm:ss.fff <state>" for the events that change who shows the frames; nothing for the others.
        public static void Event(SDL_EventType t, SDL_Window* w)
        {
            string what = t switch
            {
                SDL_EventType.SDL_EVENT_WINDOW_FOCUS_GAINED => "focus gained",
                SDL_EventType.SDL_EVENT_WINDOW_FOCUS_LOST => "focus lost",
                SDL_EventType.SDL_EVENT_WINDOW_OCCLUDED => "occluded",
                SDL_EventType.SDL_EVENT_WINDOW_MINIMIZED => "minimized",
                SDL_EventType.SDL_EVENT_WINDOW_RESTORED => "restored",
                SDL_EventType.SDL_EVENT_WINDOW_HIDDEN => "hidden",
                SDL_EventType.SDL_EVENT_WINDOW_SHOWN => "shown",
                SDL_EventType.SDL_EVENT_WINDOW_DISPLAY_CHANGED => "display changed",
                SDL_EventType.SDL_EVENT_WINDOW_ENTER_FULLSCREEN => "fullscreen entered",
                SDL_EventType.SDL_EVENT_WINDOW_LEAVE_FULLSCREEN => "fullscreen left",
                SDL_EventType.SDL_EVENT_DISPLAY_CURRENT_MODE_CHANGED => "display mode changed",
                SDL_EventType.SDL_EVENT_DISPLAY_ADDED => "display added",
                SDL_EventType.SDL_EVENT_DISPLAY_REMOVED => "display removed",
                _ => null,
            };
            if (what is not null) Console.WriteLine($"[Window] {what} wall={DateTime.Now:HH:mm:ss.fff}{State(w)}");
        }

        // " win=<focus|nofocus>[+occluded][+minimized][+hidden][+fullscreen] hz=<the window's display's current rate>"; "" without a window.
        public static string State(SDL_Window* w)
        {
            if (w == null) return "";
            SDL_WindowFlags f = SDL_GetWindowFlags(w);
            SDL_DisplayMode* m = SDL_GetCurrentDisplayMode(SDL_GetDisplayForWindow(w));
            return Text((f & SDL_WindowFlags.SDL_WINDOW_INPUT_FOCUS) != 0, (f & SDL_WindowFlags.SDL_WINDOW_OCCLUDED) != 0, (f & SDL_WindowFlags.SDL_WINDOW_MINIMIZED) != 0,
                (f & SDL_WindowFlags.SDL_WINDOW_HIDDEN) != 0, (f & SDL_WindowFlags.SDL_WINDOW_FULLSCREEN) != 0, m != null ? m->refresh_rate : 0);
        }

        internal static string Text(bool focus, bool occluded, bool minimized, bool hidden, bool fullscreen, float hz)
            => FormattableString.Invariant($" win={(focus ? "focus" : "nofocus")}{(occluded ? "+occluded" : "")}{(minimized ? "+minimized" : "")}{(hidden ? "+hidden" : "")}{(fullscreen ? "+fullscreen" : "")} hz={hz:F0}");
    }
}
