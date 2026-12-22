// LINUX: THE GC HEAP IN 2 MB PAGES (process setting; nothing in the game depends on it).
//
// Core's tick walks ~3000 actors spread over a heap of about 1 GB, and with 4 KB pages most of its cache misses miss the TLB
// too. The kernel gives a page fault a huge page only when the whole 2 MB are mapped, and the GC commits its regions in
// smaller steps; what is left khugepaged collects at 16 MB per 10 s. On the Steam Deck (transparent_hugepage=always) 366 MB
// of a 1130 MB heap were huge, MADV_HUGEPAGE on the GC's range changed nothing. So a background thread asks for the rest
// (MADV_COLLAPSE, Linux 6.1) after collections, which is when the heap has moved: about 0.7 ms per new 2 MB, a huge page
// again costs nothing. An older kernel, or transparent_hugepage=never: off.
using System;
using System.Globalization;
using System.IO;
using System.Threading;

namespace HPEngine
{
    static class HugePages
    {
        const int MADV_COLLAPSE = 25, EINVAL = 22, ENOMEM = 12;
        const long Huge = 2L << 20;
        const int CheckMs = 5000;

        [System.Runtime.InteropServices.DllImport("libc", SetLastError = true)] static extern int madvise(nint address, nint length, int advice);

        public static void Start()
        {
            if (!OperatingSystem.IsLinux() || !Environment.Is64BitProcess) return;
            try { if (File.ReadAllText("/sys/kernel/mm/transparent_hugepage/enabled").Contains("[never]")) return; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return; }
            new Thread(Run) { Name = "HugePages", IsBackground = true, Priority = ThreadPriority.BelowNormal }.Start();
        }

        static void Run()
        {
            int seen = 0;
            try
            {
                while (true)
                {
                    Thread.Sleep(CheckMs);
                    int now = GC.CollectionCount(0);
                    if (now == seen) continue;
                    seen = now;
                    if (!Pass()) return;
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException or DllNotFoundException or EntryPointNotFoundException) { }
        }

        // The private writable memory without a file, 2 MB at a time. false: the kernel does not know the advice.
        static bool Pass()
        {
            int done = 0;
            foreach (string line in File.ReadAllLines("/proc/self/maps"))
            {
                // "7f0000000000-7f0000400000 rw-p 00000000 00:00 0"
                string[] p = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (p.Length != 5 || p[1] != "rw-p") continue;
                int dash = p[0].IndexOf('-');
                long at = long.Parse(p[0].AsSpan(0, dash), NumberStyles.HexNumber), end = long.Parse(p[0].AsSpan(dash + 1), NumberStyles.HexNumber);
                for (at = (at + Huge - 1) & -Huge; at + Huge <= end; at += Huge)
                {
                    if (madvise((nint)at, (nint)Huge, MADV_COLLAPSE) == 0) { done++; continue; }
                    int error = System.Runtime.InteropServices.Marshal.GetLastPInvokeError();
                    if (error == ENOMEM) return true;   // no free huge page now
                    if (error != EINVAL) break;         // the GC gave the region back meanwhile
                }
            }
            return done > 0;
        }
    }
}
