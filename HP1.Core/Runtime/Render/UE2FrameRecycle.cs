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
        public static long Finished() => t_next == 0 ? (t_next = 2) - 1 : t_next++;

        // The consumer holds no finished frame with a sequence number below `before` (monotonic; a smaller one is ignored).
        public static void Released(long before) { if (before > t_released) t_released = before; }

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
