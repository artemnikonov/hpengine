// HP3_PERF=1: a measurement aid of the HP3 engine tick (no behaviour; off, every call is one static bool test). Wall time per
// phase, EXCLUSIVE: a phase entered inside another one books its own time, the outer phase only the rest (script run from
// physics is script). Core thread only. The frontend reads the running totals and takes differences (HPEngine Hp3Game,
// tools/hp3/perf_harness.py).
// HP3_PERF_DETAIL=1|2 (with HP3_PERF=1; research perf/hp3-actorloop-research): the actor loop and the script dispatch split
// into sub-phases (EnterD: level 1, EnterD2: level 2 = the VM's own calls and natives), per-phase allocated bytes and GC pause
// booked apart (phase Gc), extra call counters and per-name tables (Note*). HP3_PERF_OPS=1: VM tokens counted by type.
using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace HP1.UEScript
{
    public static class UEHp3Perf
    {
        public static readonly bool On = Environment.GetEnvironmentVariable("HP3_PERF") == "1";
        // The base phases: booked in every HP3 run (2026-12-21, issue #21: a player's log must say what a slow tick spent its
        // time on, without a profiler; Hp3Game sets it, HP3_PHASES=0 leaves it off); HP3_PERF=1 adds the per-window lines,
        // counters and detail. Off for HP1/HP2 (UELifecycle enters the dispatch phase for every game).
        public static bool Phases = On;
        public static readonly int DetailLevel = On && int.TryParse(Environment.GetEnvironmentVariable("HP3_PERF_DETAIL"), out int dl) ? dl : 0;
        public static readonly bool Detail = DetailLevel >= 1, Detail2 = DetailLevel >= 2;
        public static readonly bool Ops = On && Environment.GetEnvironmentVariable("HP3_PERF_OPS") == "1";
        // Other: the engine tick outside every named phase. LevelTick: ULevel::Tick outside script, physics, animation and
        // emitters. FrameBuild: the viewport frame (PlayerCalcView, BSP walk, actor draws) outside the named render phases.
        // Move: ULevel::MoveActor / FarMoveActor outside the line checks and the events they send; LineCheck: SingleLineCheck /
        // MultiLineCheck. Script also takes every actor event sent through UELifecycle (AActor::ProcessEvent: Touch, Bump, ...
        // from physics or moves), as the original-timing probe books AActor::ProcessEvent (tools/hp3/orig_timing.sh).
        // Detail phases (0 unless HP3_PERF_DETAIL): LtHead ULevel::Tick before the actor loop (clock, UpdateTime, pause test);
        // LtActor the virtual AActor::Tick bodies (UEHp3Tick.Tick: stasis, CheckOwnerUpdated, ticked bit, role branches,
        // TickAuthoritative's own part, LifeSpan) outside what they call; LtProbe IsProbing of the tick bodies; LtTimers
        // UpdateTimers; LtSpecial APawn::TickSpecial (and the other TickSpecial bodies); LtCleanup CleanupDestroyed; ScDispatch
        // an actor event's ProcessEvent gate, probe test, function lookup and argument array (UELifecycle.CallEvent*) outside
        // Invoke; ScState ProcessState outside the state code (the latent poll); ScNative (level 2) native bodies called by the
        // VM; ScCall (level 2) Invoke's frame set-up / parameter binding / out-param write-back around Run; EtRest
        // UGameEngine::Tick after the level ticks outside the frame (first-tick event, queued save, travel, end); FrameOuter
        // the frame callback outside FrameBuild / FrameCopy; Gc the GC pauses (taken out of whichever phase they hit).
        public enum Phase
        {
            Other, Script, Physics, Anim, EmitterTick, LevelTick, Gui, FrameBuild, Shadows, Particles, FrameCopy, Move, LineCheck,
            LtHead, LtActor, LtProbe, LtTimers, LtSpecial, LtCleanup, ScDispatch, ScState, ScNative, ScCall, EtRest, FrameOuter, Gc
        }
        public const Phase FirstDetail = Phase.LtHead;
        // an actor event's own phase: Script, or with detail ScDispatch (the event's script then enters Script)
        public static readonly Phase DispatchPhase = Detail ? Phase.ScDispatch : Phase.Script;
        // Calls per tick of the functions the original-timing probe counts (its "n:ULevel::<name>" columns); after them the
        // detail counters (0 unless HP3_PERF_DETAIL): actor ticks (UEHp3Tick.Tick), IsProbing calls of the tick bodies, actor
        // events entering UELifecycle.CallEvent* / the host's Event, events that reached Invoke, ProcessState calls, Invoke of a
        // script body (not native, not empty), Invoke of an empty body, native calls (Invoke's native path + native tokens),
        // VM tokens evaluated (level 2), perf scopes entered (the instrumentation's own cost: scopes x calib).
        public enum Count
        {
            MoveActor, FarMoveActor, SingleLineCheck, MultiLineCheck,
            ActorTick, Probe, Event, EventRun, ProcessState, ScriptCall, EmptyCall, NativeCall, Token, Scope
        }
        public const Count FirstDetailCount = Count.ActorTick;
        public static readonly string[] CountNames = Enum.GetNames<Count>();
        static readonly long[] counts = new long[CountNames.Length];
        public static void Add(Count c) { if (On) counts[(int)c]++; }
        public static void AddD(Count c) { if (Detail) counts[(int)c]++; }
        public static long[] CountTotals() => (long[])counts.Clone();
        public static readonly string[] Names = Enum.GetNames<Phase>();
        static readonly long[] ticks = new long[Names.Length];
        static readonly long[] allocs = new long[Names.Length];
        static readonly Phase[] stack = new Phase[256];
        static int depth;
        static long last, lastAlloc, lastPause;

        // the time since the last boundary to the phase open now; detail: its allocated bytes, and a GC pause in between to Gc
        static void Book(long now)
        {
            long t = now - last;
            if (Detail)
            {
                long al = GC.GetAllocatedBytesForCurrentThread();
                allocs[(int)stack[depth]] += al - lastAlloc; lastAlloc = al;
                long p = GC.GetTotalPauseDuration().Ticks;
                if (p != lastPause)
                {
                    long gp = (long)((p - lastPause) * (Stopwatch.Frequency / (double)TimeSpan.TicksPerSecond));
                    lastPause = p;
                    if (gp > t) gp = t;
                    ticks[(int)Phase.Gc] += gp; t -= gp;
                }
            }
            ticks[(int)stack[depth]] += t;
            last = now;
        }

        public readonly struct Scope : IDisposable
        {
            readonly int at;
            internal Scope(int at) { this.at = at; }
            // back to the depth the phase was entered at (an exception through nested scopes unwinds them all)
            public void Dispose()
            {
                if (at < 0) return;
                Book(Stopwatch.GetTimestamp());
                depth = at;
            }
        }

        public static Scope Enter(Phase p)
        {
            if (!Phases || depth + 1 >= stack.Length) return new Scope(-1);
            Book(Stopwatch.GetTimestamp());
            if (Detail) counts[(int)Count.Scope]++;
            stack[++depth] = p;
            return new Scope(depth - 1);
        }
        public static Scope EnterD(Phase p) => Detail ? Enter(p) : new Scope(-1);
        public static Scope EnterD2(Phase p) => Detail2 ? Enter(p) : new Scope(-1);

        // The running totals in ms (read between ticks: the phase open now has not booked its time yet; Other counts idle time
        // too, the reader takes the tick's own time for it).
        public static double[] Totals() => Array.ConvertAll(ticks, t => t * 1000.0 / Stopwatch.Frequency);
        // The running totals in Stopwatch ticks into the caller's array (no allocation: read once per Core tick).
        public static void CopyTicks(long[] into) => Array.Copy(ticks, into, ticks.Length);
        // detail: bytes allocated on the Core thread per phase (running totals)
        public static long[] AllocTotals() => (long[])allocs.Clone();

        // The cost of one Enter + Dispose pair (ns), measured once on the calling thread into a scratch phase (its time is booked
        // back out): the reader multiplies it by n:Scope.
        public static double CalibNs()
        {
            if (!On) return 0;
            long[] saved = (long[])ticks.Clone(), savedA = (long[])allocs.Clone(); long sc = counts[(int)Count.Scope], la = lastAlloc, lp = lastPause;
            const int N = 200000;
            long t0 = Stopwatch.GetTimestamp();
            for (int i = 0; i < N; i++) { using var s = Enter(Phase.Other); }
            long t1 = Stopwatch.GetTimestamp();
            Array.Copy(saved, ticks, ticks.Length); Array.Copy(savedA, allocs, allocs.Length); counts[(int)Count.Scope] = sc; lastAlloc = la; lastPause = lp;
            return (t1 - t0) * 1e9 / Stopwatch.Frequency / N;
        }

        // ── per-name tables (detail): calls, inclusive time and inclusive allocation by key; the frontend prints and clears them ──
        public sealed class Stat { public long N, Ticks, Alloc; }
        static readonly Dictionary<(object, object), Stat>[] tables = { new(), new(), new(), new(), new() };
        public enum Table { Event, ScriptCall, Native, Token, Probe }
        public readonly struct Note : IDisposable
        {
            readonly Stat s; readonly long t0, a0;
            internal Note(Stat s) { this.s = s; t0 = Stopwatch.GetTimestamp(); a0 = GC.GetAllocatedBytesForCurrentThread(); }
            public void Dispose()
            {
                if (s is null) return;
                s.Ticks += Stopwatch.GetTimestamp() - t0; s.Alloc += GC.GetAllocatedBytesForCurrentThread() - a0;
            }
        }
        static Stat Get(Table t, object a, object b)
        {
            var d = tables[(int)t];
            if (!d.TryGetValue((a, b), out Stat s)) d[(a, b)] = s = new Stat();
            s.N++;
            return s;
        }
        // level 1: an actor event (class, name), inclusive of its script
        public static Note NoteEvent(object cls, string name) => Detail ? new Note(Get(Table.Event, cls, name)) : default;
        // level 2: a script function call (UFunction), a native (name)
        public static Note NoteCall(Table t, object key) => Detail2 ? new Note(Get(t, key, null)) : default;
        // a count only (no time): IsProbing by event name, VM tokens by type
        public static void Tally(Table t, object a, object b = null) { if (Detail || Ops) Get(t, a, b); }
        public static void CountToken(Type t) { if (Detail2) counts[(int)Count.Token]++; if (Ops) Get(Table.Token, t, null); }
        // a table key's text: a function as Outer.Name, a class or type by name
        public static string KeyName(object o) => o switch
        {
            null => "-",
            UELib.Core.UFunction f => $"{f.Outer?.Name}.{f.Name}",
            UELib.Core.UClass c => c.Name?.ToString(),
            Type t => t.Name,
            _ => o.ToString(),
        };
        public static IEnumerable<(string Table, string Key, Stat S)> TakeTables(Func<object, string> name)
        {
            var r = new List<(string, string, Stat)>();
            for (int i = 0; i < tables.Length; i++)
            {
                foreach (var kv in tables[i])
                    r.Add((((Table)i).ToString(), kv.Key.Item2 is null ? name(kv.Key.Item1) : name(kv.Key.Item1) + "." + name(kv.Key.Item2), kv.Value));
                tables[i].Clear();
            }
            return r;
        }
    }
}
