// NOT ORIGINAL, render scheduling only (CLAUDE.md §1: allocation, not what is drawn): buffers a finished frame carries to the
// frontend reused once no frame that may carry them is held any more. Core owns the decision (CLAUDE.md §2): the frontend
// only tells Core, through its tick's input (UEHp3Game.FramesReleased, run on the Core thread before the tick), the
// sequence number below which it holds no finished frame; Core never reads a buffer back from a frame, the frontend never
// writes one. Without that message (every headless judge but the frame-file boot, the single-thread tools) nothing is kept
// for reuse and every buffer is a new array, as before. A reused buffer is written whole by its producer before it goes into
// a frame (UE2SkeletalSkin.Skin: every float up to the length it returns), so the frame carries the same values.
// State is per thread: the Core thread of the frontend, the main thread of a headless run.
using System;
using System.Collections.Generic;

namespace HP1.UEScript.Render
{
    public static class UE2FrameRecycle
    {
        // the sequence number the next finished frame gets (UEHp3FrameHost.Finish), from 1; frames below `released` are no
        // longer held by the frame's consumer; 0: no consumer has said so (nothing is kept)
        [ThreadStatic] static long t_next, t_released;
        // retired float buffers by length, oldest first: (buffer, the sequence number of the frame being built when it was
        // retired: no frame after that one carries it)
        [ThreadStatic] static Dictionary<int, Queue<(float[] A, long Tag)>> t_floats;
        // a bound on the buffers kept per length while the consumer holds frames (a consumer that stops releasing does not
        // grow the queue past it; the rest are left to the collector)
        const int KeepPerLength = 16;
        [ThreadStatic] static long t_reused, t_retired;

        public static long Reused => t_reused;
        public static long Retired => t_retired;

        // UEHp3FrameHost.Finish: the finished frame's sequence number
        public static long Finished()
        {
            long seq = t_next == 0 ? (t_next = 2) - 1 : t_next++;
            if (t_rents is { } r)
            {
                // What an earlier, longer frame left behind the commands this one took keeps nothing alive.
                for (int i = r.CmdUsed; i < r.CmdDirty; i++) Clear(r.Cmds[i]);
                r.CmdDirty = r.CmdUsed;
                r.Tag = seq;
                t_held ??= new Queue<Rents>();
                if (t_held.Count >= KeepFrames) t_held.Dequeue();   // the consumer stopped releasing: left to the collector
                t_held.Enqueue(r);
                t_rents = null;
            }
            return seq;
        }

        // The consumer holds no finished frame with a sequence number below `before` (monotonic; a smaller one is ignored).
        public static void Released(long before)
        {
            if (before > t_released) t_released = before;
            while (t_held is { Count: > 0 } && t_held.Peek().Tag < t_released)
            {
                Rents r = t_held.Dequeue();
                if (r.Tag <= t_levelGone) Empty(r);
                (t_free ??= new Stack<Rents>()).Push(r);
            }
        }

        // ── The commands of a frame's render list and their argument arrays (UE2RenderList.Add) ──
        // Each is made for one frame and goes to the frontend inside it. What a frame took stays together (Rents), in the
        // order taken; Finished gives the set the frame's sequence number; once the consumer holds no frame up to it
        // (Released) the whole set serves a later frame, which takes the objects in the same order (no per-object hand-back:
        // that pass and the pools' pushes and pops cost more tick time than the allocations they saved, Steam Deck
        // 2026-12-24). A command taken here has every field but Slot / I / F / Ref empty; an argument array is written
        // whole by the caller. Nothing is kept until a consumer has released a frame (every headless judge: a new object
        // each time, as before).
        sealed class Rents
        {
            public long Tag;
            public readonly List<UE2RenderCommand> Cmds = new();
            public int CmdUsed, CmdDirty;   // taken by the frame being built; the leading commands that may hold references
            public readonly List<int[]>[] Ints = new List<int[]>[MaxInts + 1];
            public readonly int[] IntUsed = new int[MaxInts + 1];
            public readonly List<float[]>[] Floats = new List<float[]>[MaxCmdFloats + 1];
            public readonly int[] FloatUsed = new int[MaxCmdFloats + 1];
            public Rents()
            {
                for (int i = 0; i <= MaxInts; i++) Ints[i] = new List<int[]>();
                for (int i = 0; i <= MaxCmdFloats; i++) Floats[i] = new List<float[]>();
            }
        }
        const int KeepFrames = 8, MaxInts = 6, MaxCmdFloats = 16;
        [ThreadStatic] static Rents t_rents;
        [ThreadStatic] static Queue<Rents> t_held;
        [ThreadStatic] static Stack<Rents> t_free;

        // A level travel, on the thread that builds the frames (UEHp3Travel.LoadMap, after the level left drew its last frame).
        // A set keeps what its last frame put in its commands until a frame takes it again, and the sets are taken from the
        // top of a stack: the ones under it are never taken, so a set of a frame of the level left kept that level's
        // materials, and through them the level, for the rest of the session. The free sets are emptied here, and a set of a
        // frame built before the travel is emptied when the consumer releases it (no one reads a released set's commands).
        [ThreadStatic] static long t_levelGone;
        public static void LevelGone()
        {
            t_levelGone = t_next == 0 ? 0 : t_next - 1;
            if (t_free is not null) foreach (Rents r in t_free) Empty(r);
        }
        static void Empty(Rents r)
        {
            for (int i = Math.Max(r.CmdUsed, r.CmdDirty) - 1; i >= 0; i--) Clear(r.Cmds[i]);
            r.CmdDirty = 0;
        }

        static void Clear(UE2RenderCommand c)
        { c.I = null; c.F = null; c.Ref = null; c.Streams = null; c.Passes = null; c.Light = null; c.InterpKey = null; c.InterpShadow = null; }
        static Rents Current()
        {
            if (t_rents is { } r) return r;
            r = t_free is { Count: > 0 } ? t_free.Pop() : new Rents();
            r.CmdUsed = 0; Array.Clear(r.IntUsed); Array.Clear(r.FloatUsed);
            return t_rents = r;
        }

        public static UE2RenderCommand RentCommand()
        {
            if (t_released == 0) return new UE2RenderCommand();
            Rents r = t_rents ?? Current();
            List<UE2RenderCommand> l = r.Cmds;
            int k = r.CmdUsed++;
            if (k < l.Count)
            {
                UE2RenderCommand c = l[k];
                c.Streams = null; c.Passes = null; c.Light = null; c.InterpKey = null; c.InterpShadow = null;
                if (k >= r.CmdDirty) r.CmdDirty = k + 1;
                return c;
            }
            UE2RenderCommand n = new UE2RenderCommand();
            l.Add(n); r.CmdDirty = k + 1;
            return n;
        }
        static int[] RentInts(int n)
        {
            if (t_released == 0) return new int[n];
            Rents r = t_rents ?? Current();
            List<int[]> l = r.Ints[n];
            int k = r.IntUsed[n]++;
            if (k < l.Count) return l[k];
            int[] a = new int[n];
            l.Add(a);
            return a;
        }
        static float[] RentCmdFloats(int n)
        {
            if (t_released == 0 || n > MaxCmdFloats) return new float[n];
            Rents r = t_rents ?? Current();
            List<float[]> l = r.Floats[n];
            int k = r.FloatUsed[n]++;
            if (k < l.Count) return l[k];
            float[] a = new float[n];
            l.Add(a);
            return a;
        }
        public static int[] Ints(int a) { int[] r = RentInts(1); r[0] = a; return r; }
        public static int[] Ints(int a, int b) { int[] r = RentInts(2); r[0] = a; r[1] = b; return r; }
        public static int[] Ints(int a, int b, int c, int d) { int[] r = RentInts(4); r[0] = a; r[1] = b; r[2] = c; r[3] = d; return r; }
        public static int[] Ints(int a, int b, int c, int d, int e) { int[] r = RentInts(5); r[0] = a; r[1] = b; r[2] = c; r[3] = d; r[4] = e; return r; }
        public static int[] Ints(int a, int b, int c, int d, int e, int f) { int[] r = RentInts(6); r[0] = a; r[1] = b; r[2] = c; r[3] = d; r[4] = e; r[5] = f; return r; }
        public static float[] Floats(float a) { float[] r = RentCmdFloats(1); r[0] = a; return r; }
        public static float[] Floats(float a, float b) { float[] r = RentCmdFloats(2); r[0] = a; r[1] = b; return r; }
        public static float[] Floats(float a, float b, float c, float d) { float[] r = RentCmdFloats(4); r[0] = a; r[1] = b; r[2] = c; r[3] = d; return r; }
        // (float[])source.Clone()
        public static float[] FloatsCopy(float[] source) { float[] r = RentCmdFloats(source.Length); Array.Copy(source, r, r.Length); return r; }

        // A consumer that reads the frame Core just drew at once and keeps nothing of it (a headless run drawing without Finish):
        // the frame gets its sequence number and is released with every frame before it.
        public static void Consumed() => Released(Finished() + 1);

        // A float buffer of exactly `length` no held frame carries, or null (the caller makes a new one).
        public static float[] RentFloats(int length)
        {
            if (t_released == 0 || t_floats is null || !t_floats.TryGetValue(length, out var q) || q.Count == 0) return null;
            if (q.Peek().Tag >= t_released) return null;
            t_reused++;
            return q.Dequeue().A;
        }

        // A float buffer Core no longer references (only finished frames up to the one being built may carry it).
        public static void RetireFloats(float[] a)
        {
            if (t_released == 0 || a is null || a.Length == 0) return;
            t_floats ??= new Dictionary<int, Queue<(float[], long)>>();
            if (!t_floats.TryGetValue(a.Length, out var q)) t_floats[a.Length] = q = new Queue<(float[], long)>();
            if (q.Count >= KeepPerLength) return;
            q.Enqueue((a, t_next == 0 ? 1 : t_next));
            t_retired++;
        }
    }
}
