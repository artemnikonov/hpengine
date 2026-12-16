// HP3_PERF=1: a measurement aid of the HP3 engine tick (no behaviour; off, every call is one static bool test). Wall time per
// phase, EXCLUSIVE: a phase entered inside another one books its own time, the outer phase only the rest (script run from
// physics is script). Core thread only. The frontend reads the running totals and takes differences (HPEngine Hp3Game,
// tools/hp3/perf_harness.py).
using System;
using System.Diagnostics;

namespace HP1.UEScript
{
    public static class UEHp3Perf
    {
        public static readonly bool On = Environment.GetEnvironmentVariable("HP3_PERF") == "1";
        // Other: the engine tick outside every named phase. LevelTick: ULevel::Tick outside script, physics, animation and
        // emitters. FrameBuild: the viewport frame (PlayerCalcView, BSP walk, actor draws) outside the named render phases.
        public enum Phase { Other, Script, Physics, Anim, EmitterTick, LevelTick, Gui, FrameBuild, Shadows, Particles, FrameCopy }
        public static readonly string[] Names = Enum.GetNames<Phase>();
        static readonly long[] ticks = new long[Names.Length];
        static readonly Phase[] stack = new Phase[256];
        static int depth;
        static long last;

        public readonly struct Scope : IDisposable
        {
            readonly int at;
            internal Scope(int at) { this.at = at; }
            // back to the depth the phase was entered at (an exception through nested scopes unwinds them all)
            public void Dispose()
            {
                if (at < 0) return;
                long now = Stopwatch.GetTimestamp();
                ticks[(int)stack[depth]] += now - last;
                last = now; depth = at;
            }
        }

        public static Scope Enter(Phase p)
        {
            if (!On || depth + 1 >= stack.Length) return new Scope(-1);
            long now = Stopwatch.GetTimestamp();
            ticks[(int)stack[depth]] += now - last;
            last = now;
            stack[++depth] = p;
            return new Scope(depth - 1);
        }

        // The running totals in ms (read between ticks: the phase open now has not booked its time yet; Other counts idle time
        // too, the reader takes the tick's own time for it).
        public static double[] Totals() => Array.ConvertAll(ticks, t => t * 1000.0 / Stopwatch.Frequency);
    }
}
