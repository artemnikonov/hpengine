using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using HP1.UEScript;

namespace HP1.Core
{
    // NOT ORIGINAL (DECISIONS 2026-12-13 "HP3 gap journal"): the HP3 product's journal of what the port does not do yet, for
    // the author's playthrough. AN OBSERVER: it reads Core state (counted seams, unported natives, refused frames and
    // images, the VM's warnings, the map and its time) and writes lines; nothing it does feeds back into the simulation.
    // Off (Current null) unless the product installs it (hpengine Hp3/Hp3Game.Run), so runtime_poc, the census and every
    // judge run without it.
    // Lines ("[Gap] " prefix, into the product's console and so into its run log, flushed per line):
    //   [Gap] first <kind> | <key> | map=<map> t=<game s> wall=<hh:mm:ss> [| at <Class.Function>] [| <context>]
    //   [Gap] event <what> | map=<map> t=<game s> wall=<hh:mm:ss>       (run start, saves, exit / stop / crash)
    //   [Gap] event level <from> -> <to> (<start map | travel URL | load SaveN>) | ...   (each LoadMap, when it starts)
    //   [Gap] summary <map> distinct=<n> total=<n> / [Gap]   <count> <kind> | <key>   (on a level change and on exit)
    // A gap is keyed per map by (kind, key with digit runs as '#', HP1..HP3 kept); its first occurrence is a line, later ones only counted.
    // Bounded: at most MaxPerKind distinct keys per map and kind (more are counted under "(more)").
    public sealed class UEGapJournal
    {
        public static UEGapJournal Current;   // null: off

        // The map gaps are booked to: the start map, then each LoadMap's (set when it starts loading, LevelChange). The game time
        // and the running script are read through these.
        public string Map = "?";
        public Func<double> GameTime = () => 0;
        public Func<UEInterpreter> Interp = () => null;

        const int MaxPerKind = 200, MaxRaw = 4096;
        readonly Action<string> write;
        readonly Stopwatch wall = Stopwatch.StartNew();
        readonly DateTime start = DateTime.Now;
        readonly object gate = new();
        // Per map visit, in route order: (kind, normalized key) -> its counter; the distinct keys per kind; and the raw keys
        // already seen (-> the same counter), so a repeat costs one lookup and no normalization.
        sealed class Visit
        {
            public string Map;
            public readonly Dictionary<(string, string), int[]> Gaps = new();
            public readonly Dictionary<string, int> PerKind = new(StringComparer.Ordinal);
            public readonly Dictionary<(string, string), int[]> Raw = new();
        }
        readonly List<Visit> visits = new();

        public UEGapJournal(Action<string> write) { this.write = write; }

        static string Norm(string s)
        {
            if (s is null) return "";
            var b = new StringBuilder(Math.Min(s.Length, 240));
            for (int i = 0; i < s.Length && b.Length < 240; i++)
            {
                char c = s[i];
                // a number (an actor's index, a position, a count) is '#'; "HP1".."HP3" (a game's name in a message or a map's) stays
                if (char.IsDigit(c) && !(i >= 2 && s[i - 2] == 'H' && s[i - 1] == 'P')) { if (b.Length == 0 || b[^1] != '#') b.Append('#'); }
                else if (c == '\n' || c == '\r' || c == '|') b.Append(' ');
                else b.Append(c);
            }
            return b.ToString();
        }

        string Where()
        {
            double t;
            try { t = GameTime(); } catch { t = 0; }
            return $"map={Map} t={t:F1} wall={start.AddMilliseconds(wall.ElapsedMilliseconds):HH:mm:ss}";
        }

        string Script()
        {
            try
            {
                var it = Interp();
                if (it is null || it.RunDepth <= 0) return null;
                var f = it.FrameAt(it.RunDepth - 1);
                return f?.Func is null ? null : $"{f.Object?.Class?.Name}.{f.Func.Name}";
            }
            catch { return null; }
        }

        Visit Cur()
        {
            if (visits.Count == 0 || visits[^1].Map != Map) visits.Add(new Visit { Map = Map });
            return visits[^1];
        }

        // One occurrence of a gap: its first in this map visit is a line, the rest are counted. script: the running script
        // function is read (only on the Core thread; a frontend note passes false).
        public void Note(string kind, string key, string context = null, int count = 1, bool script = true)
        {
            key ??= "";
            lock (gate)
            {
                var v = Cur();
                if (v.Raw.TryGetValue((kind, key), out int[] c)) { c[0] += count; return; }
                string k = Norm(key);
                if (!v.Gaps.TryGetValue((kind, k), out c))
                {
                    int distinct = v.PerKind.GetValueOrDefault(kind);
                    if (distinct >= MaxPerKind)
                    {
                        if (!v.Gaps.TryGetValue((kind, "(more)"), out c)) v.Gaps[(kind, "(more)")] = c = new int[1];
                    }
                    else
                    {
                        v.PerKind[kind] = distinct + 1;
                        v.Gaps[(kind, k)] = c = new int[1];
                        string at = script ? Script() : null;
                        write($"[Gap] first {kind} | {k} | {Where()}{(at is null ? "" : " | at " + at)}{(string.IsNullOrEmpty(context) ? "" : " | " + Norm(context))}");
                    }
                }
                c[0] += count;
                if (v.Raw.Count < MaxRaw) v.Raw[(kind, key)] = c;
            }
        }

        public void Event(string what) { lock (gate) write($"[Gap] event {what} | {Where()}"); }

        // A level change (LoadMap starts): the summary of the map left (its gaps so far), the event line; then gaps go to the
        // new map.
        public void LevelChange(string to, string how)
        {
            lock (gate)
            {
                string from = Map;
                if (visits.Count > 0 && visits[^1].Map == from) Summary(visits[^1]);
                write($"[Gap] event level {from} -> {to} ({how}) | {Where()}");
                Map = to;
            }
        }
        public static void Level(string to, string how) => Current?.LevelChange(to, how);

        void Summary(Visit v, bool detail = true)
        {
            write($"[Gap] summary {v.Map} distinct={v.Gaps.Count} total={v.Gaps.Values.Sum(c => (long)c[0])}");
            if (!detail) return;
            foreach (var kv in v.Gaps.OrderBy(x => x.Key.Item1, StringComparer.Ordinal).ThenByDescending(x => x.Value[0]))
                write($"[Gap]   {kv.Value[0]} {kv.Key.Item1} | {kv.Key.Item2}");
        }

        // The run's end (or stop, or crash; the first call only): the map left last in full, then one line per map visit in
        // route order (the earlier visits' detail was written at their level change).
        bool closed;
        public void Close(string why)
        {
            lock (gate)
            {
                if (closed) return;
                closed = true;
                write($"[Gap] event exit ({why}) | {Where()}");
                if (visits.Count > 0) Summary(visits[^1]);
                write($"[Gap] run summary: {visits.Count} map visits in route order");
                foreach (var v in visits) Summary(v, false);
            }
        }

        // The VM's diagnostic sinks (UETrace.Info / Error / Warn: Accessed None, failed writes, runaway loops ...) also go here.
        // The original sink still prints the line; the journal adds its first occurrence per map with the place.
        public void HookTrace()
        {
            var info = UETrace.Info; var err = UETrace.Error; var warn = UETrace.Warn;
            UETrace.Info = s => { info(s); Trace("vm-info", s); };
            UETrace.Error = s => { err(s); Trace("vm-error", s); };
            UETrace.Warn = s => { warn(s); Trace("vm-warn", s); };
        }

        void Trace(string kind, string s)
        {
            // the music block's load lines are information, not gaps
            if (s is null || s.StartsWith("[Music] Load music", StringComparison.Ordinal)) return;
            Note(kind, s);
        }

        // Static entry points for Core's counting sites (no-ops while off).
        public static void Gap(string kind, string key, string context = null) => Current?.Note(kind, key, context);
        public static void Mark(string what) => Current?.Event(what);
    }
}
