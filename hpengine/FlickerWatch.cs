// FLICKER WATCH (a check aid, tools/visual_census.py): off unless HPE_FLICKER=<dir> is set; a hidden run only. It reads back
// every presented frame of the watched time window and looks for what changes on the screen while nothing should:
//   live    three consecutive presented frames a, b, c: a pixel of b is an OUTLIER when it differs from a and from c by more
//           than T while a and c agree within t (a one-frame flash: depth fighting, a cache serving alternating data, an
//           unstable order). Counted whole and by 16x16 cells holding at least a quarter of outliers ("solid": a region, not
//           scattered sparks). The scene runs, so one-frame game effects (sparks, a blinking light) are counted too.
//           The picture of an event is kept only when the frame is otherwise still (under 2 % of the pixels moved from a
//           to c): in a moving shot a fast object is an outlier too.
//   replay  every R-th frame is drawn again from the same finished frame data (HP1/HP2: SdlRenderer.RenderOffscreen again;
//           HP3: the same command list executed again), nothing of the game moving in between. Draw 1 is the same camera and
//           is compared exactly: any difference is the frontend drawing one frame's data two ways (uninitialised state, a
//           wall clock in the draw, a race with Core). Draws 2..N-1 move the camera by 1/256 unit (Offset): a sound picture
//           changes at a few edge pixels; a region that changes by more than T is decided by float noise (depth fighting).
// Files in <dir>: live.tsv (one row per frame), replay.tsv (one row per replayed frame), and for the strongest events
// live_<n>_{a,b,c}.png, replay_<n>_{0,1}.png, jitter_<n>_{0,k}.png. It changes no game state; the extra draws and readbacks cost frame time.
//   HPE_FLICKER_FROM / HPE_FLICKER_TO   the watched window, seconds of the caller's clock (HP1/HP2 tick / 60, HP3 level time)
//   HPE_FLICKER_REPLAY=<R>:<N>          default 60:8; 0 turns the replay off
//   HPE_FLICKER_T / _t / _MIN / _KEEP   thresholds T (10) and t (4), the solid-pixel count that saves an event (512), events kept (6)
//   HPE_FLICKER_STILL=<percent>         a live event's picture is kept when less than this share of the pixels moved (2)
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace HPEngine
{
    static class FlickerWatch
    {
        static readonly string Dir = Environment.GetEnvironmentVariable("HPE_FLICKER") is { Length: > 0 } d ? d : null;
        public static bool On => Dir is not null;
        static readonly double From = Num("HPE_FLICKER_FROM", 0), To = Num("HPE_FLICKER_TO", double.MaxValue);
        static readonly int T = (int)Num("HPE_FLICKER_T", 10), Tq = (int)Num("HPE_FLICKER_t", 4), Min = (int)Num("HPE_FLICKER_MIN", 512), Keep = (int)Num("HPE_FLICKER_KEEP", 6), Still = (int)Num("HPE_FLICKER_STILL", 2);
        static readonly int Every, Times;
        static StreamWriter _live, _replay;
        static byte[] _a, _b; static string _tagB; static double _timeB;
        static int _n, _w, _h;
        static readonly List<(int Score, string Stem)> _kept = new(), _keptReplay = new(), _keptJitter = new();
        const int Cell = 16;

        static FlickerWatch()
        {
            string[] r = (Environment.GetEnvironmentVariable("HPE_FLICKER_REPLAY") ?? "60:8").Split(':');
            Every = int.Parse(r[0], CultureInfo.InvariantCulture); Times = r.Length > 1 ? int.Parse(r[1], CultureInfo.InvariantCulture) : 8;
            if (Dir is null) return;
            Directory.CreateDirectory(Dir);
            _live = new StreamWriter(Path.Combine(Dir, "live.tsv")) { AutoFlush = true }; _live.WriteLine("n\ttime\ttag\toutliers\tsolid\tmoved\tbox");
            _replay = new StreamWriter(Path.Combine(Dir, "replay.tsv")) { AutoFlush = true }; _replay.WriteLine("n\ttime\ttag\tdraws\tsame_differ\tsame_differ8\tjitter_px\tjitter_solid\tjitter_k");
            Console.WriteLine($"[Flicker] watching {From}..{To} s into {Dir}: T={T} t={Tq} min={Min} replay every {Every} x{Times}");
        }

        static double Num(string key, double dflt) => double.TryParse(Environment.GetEnvironmentVariable(key), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : dflt;

        public static bool Wants(double time) => Dir is not null && time >= From && time < To;

        // One presented frame (RGBA8 rows; the array is kept, the caller must not write it again). redraw: the same frame's
        // data drawn once more.
        public static void Frame(byte[] rgba, int w, int h, double time, string tag, Func<int, byte[]> redraw)
        {
            if (rgba is null) return;
            if (w != _w || h != _h) { _a = _b = null; _w = w; _h = h; }
            int n = _n++;
            if (_a is not null && _b is not null) Live(n - 1, _a, _b, rgba);
            _a = _b; _b = rgba; _tagB = tag; _timeB = time;
            if (Every > 0 && n % Every == 0 && redraw is not null)
            {
                // draw 1: the same data again, exactly; draws 2..: the camera moved by Step in a direction of Offsets
                int same = 0, same8 = 0, worst = 0, worstSolid = 0, worstK = 0; byte[] worstPx = null, samePx = null;
                int cw = (w + Cell - 1) / Cell, ch = (h + Cell - 1) / Cell;
                ushort[] cells = new ushort[cw * ch];
                for (int k = 1; k < Times; k++)
                {
                    byte[] again = redraw(k - 1);
                    if (again is null || again.Length != rgba.Length) continue;
                    int differ = 0, big = 0;
                    Array.Clear(cells);
                    for (int y = 0, i = 0; y < h; y++)
                        for (int x = 0; x < w; x++, i += 4)
                        {
                            int dd = Math.Max(Math.Abs(rgba[i] - again[i]), Math.Max(Math.Abs(rgba[i + 1] - again[i + 1]), Math.Abs(rgba[i + 2] - again[i + 2])));
                            if (dd > 0) differ++;
                            if (dd > (k == 1 ? 8 : T)) { big++; cells[y / Cell * cw + x / Cell]++; }
                        }
                    if (k == 1) { same = differ; same8 = big; samePx = again; continue; }
                    int solid = 0; foreach (ushort c in cells) if (c >= Cell * Cell / 4) solid += c;
                    if (solid > worstSolid || solid == worstSolid && big > worst) { worst = big; worstSolid = solid; worstPx = again; worstK = k; }
                }
                _replay.WriteLine(FormattableString.Invariant($"{n}\t{time:F3}\t{tag}\t{Times}\t{same}\t{same8}\t{worst}\t{worstSolid}\t{worstK - 1}"));
                if (same > 0 && Better(_keptReplay, same, $"replay_{n:D6}", 2))
                {
                    Png.WriteOpaque(Path.Combine(Dir, $"replay_{n:D6}_0.png"), w, h, (byte[])rgba.Clone());
                    Png.WriteOpaque(Path.Combine(Dir, $"replay_{n:D6}_1.png"), w, h, samePx);
                }
                if (worstSolid >= Min && Better(_keptJitter, worstSolid, $"jitter_{n:D6}", 2))
                {
                    Png.WriteOpaque(Path.Combine(Dir, $"jitter_{n:D6}_0.png"), w, h, (byte[])rgba.Clone());
                    Png.WriteOpaque(Path.Combine(Dir, $"jitter_{n:D6}_{worstK - 1}.png"), w, h, worstPx);
                }
            }
        }

        // The camera offset of redraw k (k = 0: none), in world units: 1/256 of a unit, less than 1/16 pixel for anything
        // farther than 4 units from the eye at 1280 wide, but hundreds of float steps at world coordinates of a few thousand.
        public const float Step = 1f / 256f;
        static readonly (int X, int Y, int Z)[] Offsets = { (0, 0, 0), (1, 0, 0), (0, 1, 0), (0, 0, 1), (-1, 0, 0), (0, -1, 0), (0, 0, -1), (1, 1, 1) };
        public static (float X, float Y, float Z) Offset(int k) { var o = Offsets[k % Offsets.Length]; return (o.X * Step, o.Y * Step, o.Z * Step); }

        // A camera cut, a load or a size change: the next frame starts a new triple.
        public static void Break() { _a = _b = null; }

        static void Live(int n, byte[] a, byte[] b, byte[] c)
        {
            int cw = (_w + Cell - 1) / Cell, ch = (_h + Cell - 1) / Cell;
            Span<ushort> cells = cw * ch <= 16384 ? stackalloc ushort[cw * ch] : new ushort[cw * ch];
            cells.Clear();
            int outliers = 0, moved = 0;
            for (int y = 0, i = 0; y < _h; y++)
            {
                int row = y / Cell * cw;
                for (int x = 0; x < _w; x++, i += 4)
                {
                    int ac = Math.Max(Math.Abs(a[i] - c[i]), Math.Max(Math.Abs(a[i + 1] - c[i + 1]), Math.Abs(a[i + 2] - c[i + 2])));
                    if (ac > T) { moved++; continue; }
                    if (ac > Tq) continue;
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
            string box = solid > 0 ? $"{x0 * Cell},{y0 * Cell},{(x1 + 1) * Cell},{(y1 + 1) * Cell}" : "-";
            _live.WriteLine(FormattableString.Invariant($"{n}\t{_timeB:F3}\t{_tagB}\t{outliers}\t{solid}\t{moved}\t{box}"));
            if (solid >= Min && moved < (long)_w * _h * Still / 100 && Better(_kept, solid, $"live_{n:D6}", 3))
            {
                Png.WriteOpaque(Path.Combine(Dir, $"live_{n:D6}_a.png"), _w, _h, (byte[])a.Clone());
                Png.WriteOpaque(Path.Combine(Dir, $"live_{n:D6}_b.png"), _w, _h, (byte[])b.Clone());
                Png.WriteOpaque(Path.Combine(Dir, $"live_{n:D6}_c.png"), _w, _h, (byte[])c.Clone());
            }
        }

        // Keeps the `Keep` strongest events' pictures: true when this one is to be saved (a weaker one's files are removed).
        static bool Better(List<(int Score, string Stem)> kept, int score, string stem, int files)
        {
            if (kept.Count >= Keep)
            {
                int lo = 0; for (int i = 1; i < kept.Count; i++) if (kept[i].Score < kept[lo].Score) lo = i;
                if (kept[lo].Score >= score) return false;
                foreach (string f in Directory.GetFiles(Dir, kept[lo].Stem + "_*.png")) File.Delete(f);
                kept.RemoveAt(lo);
            }
            kept.Add((score, stem));
            return true;
        }
    }
}
