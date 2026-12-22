// WHAT ELSE THE MACHINE IS DOING (run log only, NOT ORIGINAL). Frames held outside the game look the same in the log whatever
// holds them (issue #21); every 10 s one line says how busy the whole machine was next to the game itself. Numbers only: no
// name of another program is read or written. Read on a pool thread, so a slow answer never holds a frame.
using System.Globalization;
using System.Runtime.InteropServices;

namespace HPEngine
{
    static class SystemLoad
    {
        const int EverySeconds = 10;
        static Timer _timer;
        static (double Busy, double Total) _cpu;
        static double _own; static long _at;

        public static void Start()
        {
            if (_timer is not null || OperatingSystem.IsIOS()) return;
            try { _cpu = Cpu(); _own = OwnSeconds(); _at = System.Diagnostics.Stopwatch.GetTimestamp(); }
            catch (Exception e) { Console.WriteLine($"[Machine] not available: {e.GetType().Name}"); return; }
            _timer = new Timer(_ => Line(), null, EverySeconds * 1000, Timeout.Infinite);
        }

        // Shares of the whole processor (all cores = 100 %).
        internal static string Text(double busy, double total, double ownSeconds, double wallSeconds, int cores)
        {
            double all = total > 0 ? 100 * busy / total : 0, own = wallSeconds > 0 ? 100 * ownSeconds / (wallSeconds * cores) : 0;
            return FormattableString.Invariant($"processor {all:F0} % busy, the game {own:F0} %, others {Math.Max(0, all - own):F0} %");
        }

        static void Line()
        {
            try
            {
                var cpu = Cpu(); double own = OwnSeconds(); long at = System.Diagnostics.Stopwatch.GetTimestamp();
                Console.WriteLine("[Machine] " + Text(cpu.Busy - _cpu.Busy, cpu.Total - _cpu.Total, own - _own,
                    System.Diagnostics.Stopwatch.GetElapsedTime(_at, at).TotalSeconds, Environment.ProcessorCount) + (OperatingSystem.IsMacOS() ? Mac.Text() : ""));
                _cpu = cpu; _own = own; _at = at;
                _timer.Change(EverySeconds * 1000, Timeout.Infinite);   // after the answer: two never overlap
            }
            catch (Exception e) { Console.WriteLine($"[Machine] stopped: {e.GetType().Name}"); }
        }

        static double OwnSeconds() => Environment.CpuUsage.TotalTime.TotalSeconds;

        // Busy and total processor time since the start of the machine, in the system's own unit.
        static (double Busy, double Total) Cpu()
        {
            if (OperatingSystem.IsWindows())
            {
                if (!GetSystemTimes(out long idle, out long kernel, out long user)) throw new InvalidOperationException("GetSystemTimes");
                return (kernel + user - idle, kernel + user);   // kernel time includes the idle time
            }
            if (OperatingSystem.IsLinux())
            {
                using var f = new StreamReader("/proc/stat");
                string[] v = f.ReadLine().Split(' ', StringSplitOptions.RemoveEmptyEntries);   // cpu user nice system idle iowait irq softirq steal
                double all = 0; for (int i = 1; i <= 8 && i < v.Length; i++) all += double.Parse(v[i], CultureInfo.InvariantCulture);
                double idle = double.Parse(v[4], CultureInfo.InvariantCulture) + double.Parse(v[5], CultureInfo.InvariantCulture);
                return (all - idle, all);
            }
            return Mac.Cpu();
        }

        [DllImport("kernel32.dll")][return: MarshalAs(UnmanagedType.Bool)] static extern bool GetSystemTimes(out long idle, out long kernel, out long user);

        static class Mac
        {
            const string Sys = "/usr/lib/libSystem.dylib", Objc = "/usr/lib/libobjc.dylib",
                CG = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics",
                CF = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation", IOKit = "/System/Library/Frameworks/IOKit.framework/IOKit";
            [DllImport(Sys)] static extern uint mach_host_self();
            [DllImport(Sys)] static extern int host_statistics(uint host, int flavor, uint[] info, ref uint count);
            [DllImport(Objc)] static extern IntPtr objc_getClass(string name);
            [DllImport(Objc)] static extern IntPtr sel_registerName(string name);
            [DllImport(Objc, EntryPoint = "objc_msgSend")] static extern IntPtr Send(IntPtr o, IntPtr sel);
            [DllImport(CG)] static extern int CGGetActiveDisplayList(uint max, uint[] ids, out uint count);
            [DllImport(IOKit)] static extern IntPtr IOServiceMatching(string name);
            [DllImport(IOKit)] static extern uint IOServiceGetMatchingService(uint port, IntPtr matching);
            [DllImport(IOKit)] static extern IntPtr IORegistryEntryCreateCFProperty(uint entry, IntPtr key, IntPtr allocator, uint options);
            [DllImport(IOKit)] static extern int IOObjectRelease(uint o);
            [DllImport(CF)] static extern IntPtr CFStringCreateWithCString(IntPtr allocator, string s, uint encoding);
            [DllImport(CF)] static extern IntPtr CFDictionaryGetValue(IntPtr dict, IntPtr key);
            [DllImport(CF)][return: MarshalAs(UnmanagedType.I1)] static extern bool CFNumberGetValue(IntPtr number, nint type, out long value);
            [DllImport(CF)] static extern void CFRelease(IntPtr o);

            static readonly uint Host = mach_host_self();   // one port right for the run, not one per line

            public static (double, double) Cpu()
            {
                var t = new uint[4]; uint n = 4;   // HOST_CPU_LOAD_INFO: user, system, idle, nice
                if (host_statistics(Host, 3, t, ref n) != 0) throw new InvalidOperationException("host_statistics");
                double all = (double)t[0] + t[1] + t[2] + t[3];
                return (all - t[2], all);
            }

            public static string Text()
            {
                IntPtr info = Send(objc_getClass("NSProcessInfo"), sel_registerName("processInfo"));
                long heat = Send(info, sel_registerName("thermalState")).ToInt64();
                bool saving = ((long)Send(info, sel_registerName("isLowPowerModeEnabled")) & 0xff) != 0;
                CGGetActiveDisplayList(0, null, out uint displays);
                long gpu = Gpu();
                return FormattableString.Invariant($"; graphics {(gpu < 0 ? "?" : gpu.ToString(CultureInfo.InvariantCulture))} % busy (all programs); heat {heat switch { 0 => "nominal", 1 => "fair", 2 => "serious", 3 => "critical", _ => "?" }}{(saving ? ", Low Power Mode" : "")}; displays {displays}");
            }

            // IOAccelerator's own statistics (what Activity Monitor shows); -1: this machine has no such number.
            static long Gpu()
            {
                uint s = IOServiceGetMatchingService(0, IOServiceMatching("IOAccelerator"));   // consumes the matching dictionary
                if (s == 0) return -1;
                IntPtr key = Name("PerformanceStatistics"), field = Name("Device Utilization %"), stats = IORegistryEntryCreateCFProperty(s, key, IntPtr.Zero, 0);
                try { return stats != IntPtr.Zero && CFDictionaryGetValue(stats, field) is var v && v != IntPtr.Zero && CFNumberGetValue(v, 4, out long p) ? p : -1; }
                finally { if (stats != IntPtr.Zero) CFRelease(stats); CFRelease(key); CFRelease(field); IOObjectRelease(s); }
            }
            static IntPtr Name(string s) => CFStringCreateWithCString(IntPtr.Zero, s, 0x08000100);   // UTF-8
        }
    }
}
