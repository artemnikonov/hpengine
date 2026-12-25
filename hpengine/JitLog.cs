using System;
using System.Collections.Generic;
using System.Diagnostics.Tracing;
using System.Globalization;

namespace HPEngine
{
    /// <summary>
    /// HPE_JIT_LOG=1 (a measurement, off by default; needs HPE_BUDGET=1): the names behind PlayBudget's `jit=` count. An
    /// in-process listener on the runtime's own events keeps every method the just-in-time compiler compiled, with the OS thread it
    /// ran on, and prints one "[Jit]" line for each at the end of the run: play=1 if it fell into an interval of play (0: before
    /// the first frame or in a load), the thread (core, window or its number), the tier, the kind and the full name.
    /// </summary>
    sealed class JitLog : EventListener
    {
        public static readonly bool On = PlayBudget.On && Environment.GetEnvironmentVariable("HPE_JIT_LOG") == "1";
        const EventKeywords Jit = (EventKeywords)0x10;
        const int MethodLoadVerbose = 143, MethodJittingStarted = 145;

        static JitLog s_listener;
        static Marker s_marker;
        readonly record struct Method(DateTime At, long Thread, string Name, uint Flags, int Size);
        readonly record struct Interval(DateTime End, bool Load, int Tick, string Map);
        readonly List<Method> _methods = new();
        readonly Dictionary<ulong, DateTime> _started = new();   // a method's compilation start, by its id
        static readonly List<Interval> s_intervals = new();       // window thread only
        static long s_core, s_window;

        // Its event carries the OS thread it was written on, as the runtime's events do.
        [EventSource(Name = "HPEngine-JitLog")]
        sealed class Marker : EventSource
        {
            [Event(1)] public void Core() => WriteEvent(1);
            [Event(2)] public void Window() => WriteEvent(2);
        }

        public static void Start()
        {
            if (!On) return;
            s_listener = new JitLog();
            s_marker = new Marker();
        }

        [ThreadStatic] static bool t_marked;
        public static void Core() { if (On && !t_marked) { t_marked = true; s_marker.Core(); } }

        // the window thread, at each presented frame: the interval that ended with it
        public static void Presented(bool load, int tick, string map)
        {
            if (!On) return;
            if (!t_marked) { t_marked = true; s_marker.Window(); }
            s_intervals.Add(new Interval(DateTime.UtcNow, load || s_intervals.Count == 0, tick, map));
        }

        protected override void OnEventSourceCreated(EventSource source)
        {
            if (source.Name == "Microsoft-Windows-DotNETRuntime") EnableEvents(source, EventLevel.Verbose, Jit);
            else if (source.Name == "HPEngine-JitLog") EnableEvents(source, EventLevel.Informational);
        }

        protected override void OnEventWritten(EventWrittenEventArgs e)
        {
            if (e.EventSource.Name == "HPEngine-JitLog")
            {
                if (e.EventId == 1) s_core = e.OSThreadId; else if (e.EventId == 2) s_window = e.OSThreadId;
                return;
            }
            var p = e.Payload;
            if (e.EventId == MethodJittingStarted) { lock (_methods) _started[(ulong)p[0]] = e.TimeStamp; return; }
            if (e.EventId != MethodLoadVerbose) return;
            // MethodID, ModuleID, start address, size, token, flags, namespace, name, signature, ...
            var m = new Method(e.TimeStamp, e.OSThreadId, p[6] + "::" + p[7] + " " + p[8], (uint)p[5], (int)(uint)p[3]);
            lock (_methods)
            {
                if (_started.Remove((ulong)p[0], out DateTime at)) m = m with { At = at };
                _methods.Add(m);
            }
        }

        // MethodFlags: 1 dynamic, 2 generic, 8 jitted; the optimization tier from bit 7 (MethodLoadVerbose_V1/V2)
        static string Tier(uint flags) => ((flags >> 7) & 7) switch { 1 => "minopt", 2 => "optimized", 3 => "tier0", 4 => "tier1", 5 => "osr", 6 => "tier0i", 7 => "tier1i", _ => "unknown" };

        public static void Close()
        {
            if (!On) return;
            System.Threading.Thread.Sleep(1500);   // the runtime hands its events over on a thread of its own
            Method[] all;
            lock (s_listener._methods) all = s_listener._methods.ToArray();
            DateTime start = System.Diagnostics.Process.GetCurrentProcess().StartTime.ToUniversalTime();
            foreach (var m in all)
            {
                int lo = 0, hi = s_intervals.Count;
                while (lo < hi) { int mid = (lo + hi) / 2; if (s_intervals[mid].End < m.At) lo = mid + 1; else hi = mid; }
                Interval i = lo < s_intervals.Count ? s_intervals[lo] : default;
                bool play = lo < s_intervals.Count && !i.Load;
                string thread = m.Thread == s_core ? "core" : m.Thread == s_window ? "window" : m.Thread.ToString(CultureInfo.InvariantCulture);
                string kind = (m.Flags & 1) != 0 ? "dynamic" : (m.Flags & 2) != 0 ? "generic" : "plain";
                Console.WriteLine(FormattableString.Invariant($"[Jit] play={(play ? 1 : 0)} thread={thread} t={(m.At - start).TotalSeconds:F3} tick={i.Tick} map={i.Map ?? "-"} tier={Tier(m.Flags)} jitted={(m.Flags >> 3) & 1} kind={kind} size={m.Size} | {m.Name}"));
            }
        }
    }
}
