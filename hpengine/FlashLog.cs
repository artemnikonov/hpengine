// FLASH LOG (a check aid, tools/flash_check.py): off unless HPE_FLASH_LOG=<file> is set. One row per display frame the
// window draws from a pair of ticks: the pair, the fraction, both ticks' cameras and the camera drawn. It reads the
// frames the window already holds and changes nothing.
using System;
using System.Globalization;
using System.IO;
using System.Linq;
using HP1.UEScript;

namespace HPEngine
{
    static class FlashLog
    {
        static readonly StreamWriter _w = Environment.GetEnvironmentVariable("HPE_FLASH_LOG") is { Length: > 0 } p ? new StreamWriter(p) { AutoFlush = false } : null;
        static FlashLog() { if (Dir is not null) Directory.CreateDirectory(Dir); }
        public static bool On => _w is not null;
        static int _n;
        static string C(in CameraSnapshot c) => string.Create(CultureInfo.InvariantCulture, $"{c.Location.x:F2},{c.Location.y:F2},{c.Location.z:F2}\t{c.Rotation.Pitch},{c.Rotation.Yaw},{c.Rotation.Roll}\t{c.FovAngle:F2}\t{c.ViewActorId}\t{c.Cut}");
        public static void Frame(int posted, WorldFrame prev, WorldFrame cur, WorldFrame shown, float alpha, double lateMs, string extra = "")
        {
            if (_n == 0) _w.WriteLine("n\tposted\tprev\tcur\talpha\tlate_ms\tp_loc\tp_rot\tp_fov\tp_view\tp_cut\tc_loc\tc_rot\tc_fov\tc_view\tc_cut\ts_loc\ts_rot\ts_fov\ts_view\ts_cut\textra");
            _w.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{_n++}\t{posted}\t{prev?.Tick ?? -1}\t{cur?.Tick ?? -1}\t{alpha:F3}\t{lateMs:F1}\t{(prev is null ? "-\t-\t-\t-\t-" : C(prev.Camera))}\t{(cur is null ? "-\t-\t-\t-\t-" : C(cur.Camera))}\t{C(shown.Camera)}\t{extra}"));
        }
        public static void Close() => _w?.Flush();

        // THE IMAGE JUDGE (HPE_FLASH_IMAGES=<dir>, a hidden run): a display frame b drawn between ticks N and N+1 is compared
        // with the two ticks' own frames a and c (each drawn from its tick's data at its tick's camera). A pixel is an
        // OUTLIER when a and c agree within Tq and b differs from both by more than T: something on the screen for a display
        // frame that neither tick shows. Counted by 16x16 cells holding at least a quarter of outliers (a region). The sizes
        // are the check's; the product decides nothing by them.
        static readonly string Dir = Environment.GetEnvironmentVariable("HPE_FLASH_IMAGES") is { Length: > 0 } d ? d : null;
        public static bool Images => On && Dir is not null;
        static readonly int T = Int("HPE_FLASH_T", 24), Tq = Int("HPE_FLASH_t", 8), Min = Int("HPE_FLASH_MIN", 2000), Keep = Int("HPE_FLASH_KEEP", 40),
            KeepMin = Int("HPE_FLASH_KEEP_MIN", 0);   // pictures are kept of the first Keep flagged frames with at least KeepMin solid pixels
        static int Int(string k, int v) => int.TryParse(Environment.GetEnvironmentVariable(k), out int x) ? x : v;
        static byte[] _imgPrev, _imgCur; static int _tickPrev = int.MinValue, _tickCur = int.MinValue, _kept;
        public static int Judged, Flagged, NoTickImage;
        // HPE_FLASH_ALPHAS=0.25,0.5,0.75 (THE SWEEP): every pair of ticks the window takes is drawn at these fractions and each
        // judged, instead of the frames the pacer happened to present: the same frames in every run of the same ticks, so
        // two builds or two switches compare row by row.
        public static readonly float[] Alphas = (Environment.GetEnvironmentVariable("HPE_FLASH_ALPHAS") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(x => float.Parse(x, CultureInfo.InvariantCulture)).ToArray();
        static int _sweptPrev = int.MinValue, _sweptCur = int.MinValue; public static int Pairs, PairsMissed;
        public static bool NewPair(int prev, int cur)
        {
            if (prev == _sweptPrev && cur == _sweptCur) return false;
            if (_sweptCur != int.MinValue && prev != _sweptCur) PairsMissed++;
            _sweptPrev = prev; _sweptCur = cur; Pairs++;
            return true;
        }
        const int Cell = 16;

        // The tick's own frame, drawn once per tick (render: draws it and reads it back).
        public static byte[] TickImage(int tick, Func<byte[]> render)
        {
            if (tick == _tickCur) return _imgCur;
            _imgPrev = _imgCur; _tickPrev = _tickCur;
            _imgCur = render(); _tickCur = tick;
            return _imgCur;
        }

        // b: the display frame; c: the newer tick's frame; the older tick's is the one TickImage drew before. Returns the
        // row's extra column. report: what the frontend interpolates in this frame (asked only for a flagged frame).
        public static string Judge(int prevTick, int curTick, float alpha, byte[] b, byte[] c, int w, int h, Func<string> report)
        {
            if (_tickPrev != prevTick || _imgPrev is null || _imgPrev.Length != b.Length || c is null || c.Length != b.Length) { NoTickImage++; return "noimage"; }
            byte[] a = _imgPrev;
            int cw = (w + Cell - 1) / Cell, ch = (h + Cell - 1) / Cell;
            ushort[] cells = new ushort[cw * ch];
            int outliers = 0, moved = 0;
            for (int y = 0, i = 0; y < h; y++)
            {
                int row = y / Cell * cw;
                for (int x = 0; x < w; x++, i += 4)
                {
                    int ac = Math.Max(Math.Abs(a[i] - c[i]), Math.Max(Math.Abs(a[i + 1] - c[i + 1]), Math.Abs(a[i + 2] - c[i + 2])));
                    if (ac > Tq) { if (ac > T) moved++; continue; }
                    int ab = Math.Max(Math.Abs(a[i] - b[i]), Math.Max(Math.Abs(a[i + 1] - b[i + 1]), Math.Abs(a[i + 2] - b[i + 2])));
                    if (ab <= T) continue;
                    int bc = Math.Max(Math.Abs(c[i] - b[i]), Math.Max(Math.Abs(c[i + 1] - b[i + 1]), Math.Abs(c[i + 2] - b[i + 2])));
                    if (bc <= T) continue;
                    outliers++; cells[row + x / Cell]++;
                }
            }
            int solid = 0, x0 = int.MaxValue, y0 = int.MaxValue, x1 = -1, y1 = -1;
            for (int k = 0; k < cw * ch; k++)
                if (cells[k] >= Cell * Cell / 4) { solid += cells[k]; int cx = k % cw, cy = k / cw; x0 = Math.Min(x0, cx); x1 = Math.Max(x1, cx); y0 = Math.Min(y0, cy); y1 = Math.Max(y1, cy); }
            Judged++;
            // the pictures' digests (FNV-1a): two runs of the same ticks compare frame by frame
            static ulong Fnv(byte[] p) { ulong h = 14695981039346656037UL; foreach (byte x in p) { h ^= x; h *= 1099511628211UL; } return h; }
            string r = string.Create(CultureInfo.InvariantCulture, $"outliers={outliers} solid={solid} moved={moved} frame={Fnv(b):x16} tick={Fnv(c):x16}");
            if (solid < Min) return r;
            Flagged++;
            r += $" box={x0 * Cell},{y0 * Cell},{(x1 + 1) * Cell},{(y1 + 1) * Cell} FLASH {report?.Invoke()}";
            if (solid >= KeepMin && _kept++ < Keep)
            {
                string stem = Path.Combine(Dir, string.Create(CultureInfo.InvariantCulture, $"flash_{prevTick}_{curTick}_a{alpha:F3}"));
                Png.WriteOpaque(stem + "_a.png", w, h, (byte[])a.Clone());
                Png.WriteOpaque(stem + "_b.png", w, h, (byte[])b.Clone());
                Png.WriteOpaque(stem + "_c.png", w, h, (byte[])c.Clone());
            }
            return r;
        }
        public static void Summary()
        {
            if (Images) Console.WriteLine($"[Flash] display frames judged {Judged}, flagged {Flagged}, without both tick images {NoTickImage} (T={T} t={Tq} min={Min}){(Alphas.Length > 0 ? $"; sweep at {string.Join(",", Alphas)}: tick pairs {Pairs}, pairs not swept {PairsMissed}" : "")}; facing: tick pairs with a turning polygon {Interp.FacingPairs}, display frames that dropped one {Interp.FacingDropped}");
        }
    }
}
