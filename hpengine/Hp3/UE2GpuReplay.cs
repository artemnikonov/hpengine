// HPEngine --hp3-gpu <frames file> <png dir> [standins] [max images] [only=<n>,<n>...]: finished HP3 frames (HP1.Core UE2FrameFile: the
// command lists as Core recorded them, Core's material passes, Core's decoded texture pixels) executed by UE2Executor on the
// GPU device (UE2GpuDevice) and drawn offscreen, one PNG per frame that reached the device. No window. The frontend reads
// the data and executes it; it records, compiles and decodes nothing (CLAUDE.md §2, lock in verify_architecture.py).
// Writers: runtime_poc --hp3-boot with HP3_BOOT_FRAME_BIN (a booted map's frames from the Core frame owner), --hp3-exec
// with a frames file (the judges' recorded lists; "standins": their objects have no pixels and draw as a magenta checker,
// a list with no view uses a debug camera, "_debugcam" in the file name), --hp3-texdump (shipped textures through
// Core's canvas and a terrain test material). Without "standins" a texture without pixels or a draw without a view is
// refused. PNGs are opaque (alpha ignored). Images are for looking at, not a judge (the frame judge is the live
// original's drawlog). Summary: <png dir>/summary.txt. only=: just these frames (1-based, in the file's order) are executed,
// their PNGs named by that number. A frame that draws a cascade the device's count had not seen (UE2GpuDevice.CascadesSeen:
// with HP3_PERM_CENSUS=1 every cascade, else those the general entries draw) is printed: "hp3-gpu: frame <n> ...".
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HP1.UEScript.Render;

namespace HPEngine.Hp3
{
    static class UE2GpuReplay
    {
        public static int Run(string frames, string dir, bool standIns, int max, HashSet<int> only = null)
        {
            Directory.CreateDirectory(dir);
            using var dev = UE2GpuDevice.Create(640, 480, o => (o as UE2FrameObject)?.Image, standIns);
            if (dev is null) { Console.Error.WriteLine(UE2GpuDevice.Error); return 2; }
            var refused = new SortedDictionary<string, int>(StringComparer.Ordinal);
            int count = 0, images = 0, failed = 0;
            using var sum = new StreamWriter(Path.Combine(dir, "summary.txt"));
            using var f = File.OpenRead(frames);
            foreach (var (name, list) in UE2FrameFile.Read(f))
            {
                count++;
                if (only is not null && !only.Contains(count)) continue;
                int seen = dev.CascadesSeen;
                var ex = new UE2Executor(dev, o => o.ToString());
                int before = dev.Draws;
                try { ex.Execute(list); }
                catch (UE2ExecutorException e) { failed++; sum.WriteLine($"ERROR {name}: {e.Message}"); }
                foreach (var kv in ex.Refused) refused[kv.Key] = refused.GetValueOrDefault(kv.Key) + kv.Value;
                int n = dev.Draws - before;
                if (dev.CascadesSeen != seen) Console.WriteLine($"hp3-gpu: frame {count} ({name}): {dev.CascadesSeen - seen} cascade(s) first drawn");
                byte[] px = dev.EndFrame(0x000000ff, out bool debugCam);
                if (images >= max) continue;
                string png = $"{(only is null ? images : count):D3}_{string.Concat(name.Select(ch => char.IsLetterOrDigit(ch) ? ch : '-'))}{(debugCam ? "_debugcam" : "")}.png";
                if (n == 0 && standIns) continue;   // a judge list that reached no device draw: no image
                Png.WriteOpaque(Path.Combine(dir, png), dev.Width, dev.Height, px);
                sum.WriteLine($"{png}: {n} device draws, executor refusals {string.Join(", ", ex.Refused.Select(kv => $"{kv.Value}x {kv.Key}"))}");
                images++;
            }
            foreach (var kv in dev.Refused) refused["device: " + kv.Key] = kv.Value;
            string head = $"hp3-gpu: frames={count} device-draws={dev.Draws} images={images} failed-frames={failed} stand-in texture stages={dev.StandInStages} fixed-cascade draws={dev.FixedCascadeDraws} list-hit+gather frames={dev.MixedFrames}";
            sum.WriteLine(head); Console.WriteLine(head);
            foreach (var kv in refused) { sum.WriteLine($"  refused {kv.Value}x {kv.Key}"); Console.WriteLine($"  refused {kv.Value}x {kv.Key}"); }
            return failed > 0 ? 1 : dev.Draws == 0 ? 3 : refused.Count > 0 ? 3 : 0;
        }
    }
}
