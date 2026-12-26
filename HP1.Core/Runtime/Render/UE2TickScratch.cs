// NOT ORIGINAL, allocation only (CLAUDE.md §1: not what is drawn, not logic; DECISIONS 2026-12-25 "HP3 rule 1"): working
// arrays and lists that live no longer than the engine tick that took them (UEHp3Game.Tick: the level ticks and the frame
// built after them). A tick takes them in order from the thread's store and the next tick takes the same objects again, so a
// steady tick allocates none. An array comes zeroed and a list empty, as `new` gives them.
//
// The rule for a caller: what it takes here must not be reachable after the tick ends. Not stored in an object that
// outlives the tick, not put into the finished frame (the window reads the frame while later ticks run: UE2FrameRecycle's
// Frame* arrays are for that), not returned to a caller that keeps it. Outside a tick (level load at boot, a headless tool
// that never calls Begin, another thread) every call is a plain `new`.
//
// HP3_SCRATCH_VERIFY=1 (a check aid): nothing is reused; every array and list is new, and when the next tick begins the
// ones of the tick before are overwritten (floats: NaN, other values: 0xDD bytes, references: null, lists: emptied). A
// reader that kept one past its tick then reads that, and the run's state and frame digests differ from a run without the
// variable; a run where nothing is kept past the tick has the same digests.
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace HP1.UEScript.Render
{
    public static class UE2TickScratch
    {
        public static readonly bool Verify = Environment.GetEnvironmentVariable("HP3_SCRATCH_VERIFY") == "1";
        // the tick being run on this thread (0: none: every call allocates); a new number per Begin
        [ThreadStatic] static int t_tick;
        [ThreadStatic] static int t_serial;
        [ThreadStatic] static List<Action> t_poison;   // Verify: what overwrites the running tick's arrays when the next begins
        [ThreadStatic] static long t_taken, t_made;
        // arrays and lists handed out / of them newly made, on this thread
        public static long Taken => t_taken;
        public static long Made => t_made;
        public static bool Active => t_tick != 0;
        public static int Tick => t_tick;   // the running tick's number on this thread (0: none), for a caller's own tick store

        // UEHp3Game.Tick, around the engine tick. Not re-entrant (a Begin inside a tick is ignored, with its End).
        public static bool Begin()
        {
            if (t_tick != 0) return false;
            if (Verify && t_poison is { Count: > 0 }) { foreach (Action a in t_poison) a(); t_poison.Clear(); }
            t_tick = ++t_serial == 0 ? ++t_serial : t_serial;
            return true;
        }
        public static void End(bool began) { if (began) t_tick = 0; }

        // A level travel, on the thread that ticks (UEHp3Travel.LoadMap, with UE2FrameRecycle.LevelGone): the stores of
        // references are dropped, so that nothing of the level left stays reachable through an array or list no tick takes again.
        [ThreadStatic] static List<Action> t_drop;
        public static void LevelGone() { if (t_drop is not null) foreach (Action a in t_drop) a(); }

        // ── arrays of values, exact length, zeroed ──
        static class Values<T> where T : unmanaged
        {
            internal sealed class Slot { public T[][] A = new T[4][]; public int Used, Tick; }
            [ThreadStatic] internal static Dictionary<int, Slot> ByLength;
            // one length asked for far more often than any other gets its own slot without the table lookup
            [ThreadStatic] internal static Slot Last; [ThreadStatic] internal static int LastLength;
        }
        const int MaxPerLength = 1 << 16;

        public static T[] Array<T>(int n) where T : unmanaged
        {
            int tick = t_tick;
            if (tick == 0 || n <= 0) return n == 0 ? System.Array.Empty<T>() : new T[n];
            t_taken++;
            if (Verify)
            {
                T[] v = new T[n]; t_made++;
                (t_poison ??= new List<Action>()).Add(() => Poison<T>(v));
                return v;
            }
            Values<T>.Slot s = Values<T>.Last;
            if (s is null || Values<T>.LastLength != n)
            {
                var d = Values<T>.ByLength ??= new Dictionary<int, Values<T>.Slot>();
                if (!d.TryGetValue(n, out s)) d[n] = s = new Values<T>.Slot();
                Values<T>.Last = s; Values<T>.LastLength = n;
            }
            if (s.Tick != tick) { s.Tick = tick; s.Used = 0; }
            int k = s.Used;
            if (k < s.A.Length && s.A[k] is { } a) { s.Used = k + 1; System.Array.Clear(a); return a; }
            if (k >= MaxPerLength) { t_made++; return new T[n]; }   // a runaway caller: left to the collector
            if (k >= s.A.Length) System.Array.Resize(ref s.A, s.A.Length * 2);
            t_made++;
            s.Used = k + 1;
            return s.A[k] = new T[n];
        }
        static void Poison<T>(T[] a) where T : unmanaged
        {
            if (typeof(T) == typeof(float)) MemoryMarshal.Cast<T, float>(a.AsSpan()).Fill(float.NaN);
            else if (typeof(T) == typeof(double)) MemoryMarshal.Cast<T, double>(a.AsSpan()).Fill(double.NaN);
            else MemoryMarshal.AsBytes(a.AsSpan()).Fill(0xDD);
        }
        // a 4x4 matrix (or any 16 floats), zeroed
        [MethodImpl(MethodImplOptions.AggressiveInlining)] public static float[] M16() => Array<float>(16);
        public static float[] Floats(int n) => Array<float>(n);
        // (T[])source.Clone() with the tick's lifetime
        public static T[] Copy<T>(T[] source) where T : unmanaged
        {
            T[] r = Array<T>(source.Length);
            System.Array.Copy(source, r, r.Length);
            return r;
        }

        // ── arrays of references, exact length, all null ──
        static class Refs<T> where T : class
        {
            internal sealed class Slot { public T[][] A = new T[4][]; public int Used, Tick; }
            [ThreadStatic] internal static Dictionary<int, Slot> ByLength;
        }
        public static T[] RefArray<T>(int n) where T : class
        {
            int tick = t_tick;
            if (tick == 0 || n <= 0) return n == 0 ? System.Array.Empty<T>() : new T[n];
            t_taken++;
            if (Verify)
            {
                T[] v = new T[n]; t_made++;
                (t_poison ??= new List<Action>()).Add(() => System.Array.Clear(v));
                return v;
            }
            var d = Refs<T>.ByLength;
            if (d is null) { Refs<T>.ByLength = d = new Dictionary<int, Refs<T>.Slot>(); (t_drop ??= new List<Action>()).Add(static () => Refs<T>.ByLength.Clear()); }
            if (!d.TryGetValue(n, out Refs<T>.Slot s)) d[n] = s = new Refs<T>.Slot();
            if (s.Tick != tick)
            {
                // what the tick before left in them keeps nothing alive
                for (int i = 0; i < s.Used; i++) System.Array.Clear(s.A[i]);
                s.Tick = tick; s.Used = 0;
            }
            int k = s.Used;
            if (k < s.A.Length && s.A[k] is { } a) { s.Used = k + 1; System.Array.Clear(a); return a; }
            if (k >= MaxPerLength) { t_made++; return new T[n]; }
            if (k >= s.A.Length) System.Array.Resize(ref s.A, s.A.Length * 2);
            t_made++;
            s.Used = k + 1;
            return s.A[k] = new T[n];
        }

        // ── lists, empty ──
        static class Lists<T>
        {
            [ThreadStatic] internal static List<T>[] A;
            [ThreadStatic] internal static int Used, Tick;
        }
        public static List<T> List<T>()
        {
            int tick = t_tick;
            if (tick == 0) return new List<T>();
            t_taken++;
            if (Verify)
            {
                var v = new List<T>(); t_made++;
                (t_poison ??= new List<Action>()).Add(() => { v.Clear(); v.TrimExcess(); });
                return v;
            }
            List<T>[] a = Lists<T>.A;
            if (a is null)
            {
                Lists<T>.A = a = new List<T>[8];
                if (RuntimeHelpers.IsReferenceOrContainsReferences<T>())
                    (t_drop ??= new List<Action>()).Add(static () => { System.Array.Clear(Lists<T>.A); Lists<T>.Used = 0; });
            }
            if (Lists<T>.Tick != tick) { Lists<T>.Tick = tick; Lists<T>.Used = 0; }
            int k = Lists<T>.Used;
            if (k < a.Length && a[k] is { } l) { Lists<T>.Used = k + 1; l.Clear(); return l; }
            if (k >= MaxPerLength) { t_made++; return new List<T>(); }
            if (k >= a.Length) { System.Array.Resize(ref a, a.Length * 2); Lists<T>.A = a; }
            t_made++;
            Lists<T>.Used = k + 1;
            return a[k] = new List<T>();
        }
        // new List<T>(source) with the tick's lifetime
        public static List<T> List<T>(List<T> source)
        {
            List<T> l = List<T>();
            l.AddRange(source);
            return l;
        }
    }
}
