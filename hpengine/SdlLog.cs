using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using SDL;
using static SDL.SDL3;

namespace HPEngine
{
    // SDL's own log (errors and warnings of the GPU backends: a texture, shader or pipeline Direct3D 12 / Vulkan / Metal refused)
    // goes to the process's stderr, not the run journal: a player's log never showed it (issue #23, 2026-12-21). Every message
    // of priority WARN or higher, and the GPU category from WARN, is written to the journal as "[SDL] <category> <priority>:
    // <message>"; a repeated message only counts (the first 300 distinct ones are written, the totals at exit).
    static unsafe class SdlLog
    {
        static readonly Dictionary<string, int> Seen = new();
        static int _dropped;

        public static void Install()
        {
            SDL_SetLogPriority((int)SDL_LogCategory.SDL_LOG_CATEGORY_GPU, SDL_LogPriority.SDL_LOG_PRIORITY_WARN);
            SDL_SetLogOutputFunction(&Output, 0);
            AppDomain.CurrentDomain.ProcessExit += (_, _) => Summary();
        }

        [UnmanagedCallersOnly(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvCdecl) })]
        static void Output(nint userdata, int category, SDL_LogPriority priority, byte* message)
        {
            try
            {
                if (priority < SDL_LogPriority.SDL_LOG_PRIORITY_WARN) return;
                string text = Marshal.PtrToStringUTF8((nint)message) ?? "";
                string line = $"[SDL] {Category(category)} {priority.ToString().Replace("SDL_LOG_PRIORITY_", "").ToLowerInvariant()}: {text}";
                lock (Seen)
                {
                    if (Seen.TryGetValue(line, out int n)) { Seen[line] = n + 1; return; }
                    if (Seen.Count >= 300) { _dropped++; return; }
                    Seen[line] = 1;
                }
                Console.Error.WriteLine(line);
            }
            catch (Exception) { }   // a native callback must not throw back into SDL
        }

        static string Category(int c) => c switch
        {
            (int)SDL_LogCategory.SDL_LOG_CATEGORY_GPU => "gpu",
            (int)SDL_LogCategory.SDL_LOG_CATEGORY_RENDER => "render",
            (int)SDL_LogCategory.SDL_LOG_CATEGORY_VIDEO => "video",
            (int)SDL_LogCategory.SDL_LOG_CATEGORY_AUDIO => "audio",
            (int)SDL_LogCategory.SDL_LOG_CATEGORY_INPUT => "input",
            (int)SDL_LogCategory.SDL_LOG_CATEGORY_SYSTEM => "system",
            (int)SDL_LogCategory.SDL_LOG_CATEGORY_ERROR => "error",
            _ => "category " + c,
        };

        static void Summary()
        {
            var sb = new StringBuilder();
            lock (Seen)
                foreach (var kv in Seen)
                    if (kv.Value > 1) sb.Append($"[SDL] repeated {kv.Value}x: {kv.Key}\n");
            if (_dropped > 0) sb.Append($"[SDL] {_dropped} more messages not written (300 distinct written)\n");
            if (sb.Length > 0) Console.Error.Write(sb.ToString());
        }
    }
}
