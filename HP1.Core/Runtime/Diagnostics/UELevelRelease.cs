// HP3: a level left is let go (DECISIONS 2026-12-24 "HP3: a level left leaves the memory"). The session's objects that
// outlive a level (UEHp3Boot.RehomeSession and the hand-overs beside it) are given the new level's; nothing of the session
// may reach the level left after LoadMap. Two check aids, inert unset:
//   HPENGINE_TEST_LEVEL_POISON=1  a released level's interpreter, natives, level, frame owner and material graph report any
//                                 use after the release ("[Poison] ..." with the call stack; the count at the run's end);
//   HPENGINE_TEST_LEVEL_HOLD=<chain>  the mutant of one hand-over (session, material, lip, emitter, scratch): that chain holds the
//                                 levels left again, and the [Mem] line's "levels in memory" rises.
using System;

namespace HP1.Core
{
    public static class UELevelRelease
    {
        public static readonly bool Poison = Environment.GetEnvironmentVariable("HPENGINE_TEST_LEVEL_POISON") == "1";
        static readonly string s_hold = Environment.GetEnvironmentVariable("HPENGINE_TEST_LEVEL_HOLD") ?? "";
        public static bool Hold(string chain) => s_hold.Length != 0 && Array.IndexOf(s_hold.Split(','), chain) >= 0;

        // Uses of a released level seen (HPENGINE_TEST_LEVEL_POISON).
        public static int Uses;
        public static void Used(string level, string what)
        {
            int n = System.Threading.Interlocked.Increment(ref Uses);
            if (n > 40) return;   // the first ones name the holder; the count says the rest
            Console.WriteLine($"[Poison] use #{n} of the released level {level}: {what}\n{Environment.StackTrace}");
        }
        // A reference the hand-over found and left in place: a session object's property that is an actor of a level left.
        public static int Held;
        public static void Holds(string what)
        {
            int n = System.Threading.Interlocked.Increment(ref Held);
            if (n <= 40) Console.WriteLine($"[Poison] held #{n}: {what}");
        }
    }
}
