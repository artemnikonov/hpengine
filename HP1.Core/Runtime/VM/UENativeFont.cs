// OS fonts of UConsole.CreateNativeFont (RU edition) — NOT ORIGINAL substitution (see
// HP1.Core/Fonts/README.md). The original creates a transient UFont with only a face name (+0x50) and a height (+0x5c)
// (WinDrv UWindowsViewport::CreateNativeFont: CreateFont(-Height, 0,0,0, 400, 0,0,0, charset, 0,0,
// NONANTIALIASED_QUALITY, 0, Face)), and UCanvas::WrappedPrint hands such a font to UViewport::DrawString, which
// measures and draws with GDI DrawText (DT_WORDBREAK). The port has no GDI: "MS Sans Serif" is served by the bundled
// Philosopher (author 2026-11-20; Liberation Sans before). The layout (advances, line height, wrap points — what TextSize/StrLen give the script) is the
// font at Height pixels with whole-pixel advances; glyph shapes, advances and therefore wrap points differ from the
// Windows bitmap font sserife.fon. The glyph page is drawn antialiased (unhinted outlines, coverage), and the frontend
// draws it from Coverage(scale) at the interface scale, so the drawn text is sharp at any window size (author
// 2026-11-16, NOT ORIGINAL: the original draws aliased NONANTIALIASED_QUALITY pixels at the canvas resolution).
// Every other face gets the same font (author 2026-11-15, see Create). Since 2026-12-15 (DECISIONS "HP3 fonts") a font is a
// chain: Philosopher then the bundled Belleza for the Latin Extended-A letters Philosopher lacks; a CJK language puts a font of
// this computer first (UESystemFonts: the face asked for when installed, else the platform's Chinese font).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HP1.Core;

namespace HP1.UEScript
{
    // The minimum of a TrueType / OpenType file the rasteriser needs: one face of a file or of a collection (ttcf), the
    // Unicode cmap (format 12 or 4), hmtx advances, glyf outlines (simple and composite) or CFF outlines (UECff), head / hhea /
    // OS/2 metrics.
    public sealed class UETrueType
    {
        readonly byte[] _b;
        readonly int _glyf, _loca, _hmtx, _cmap4, _cmap12, _numHMetrics;
        readonly bool _longLoca;
        readonly UECff _cff;
        public readonly int UnitsPerEm, WinAscent, WinDescent;

        public UETrueType(byte[] ttf) : this(ttf, 0) { }

        // `face`: the face of a collection (0 for a single font).
        public UETrueType(byte[] ttf, int face)
        {
            _b = ttf;
            int dir = 0;
            if (System.Text.Encoding.ASCII.GetString(ttf, 0, 4) == "ttcf")
            {
                int faces = (int)U32(8);
                if (face < 0 || face >= faces) throw new InvalidDataException($"TrueType collection: no face {face} of {faces}");
                dir = (int)U32(12 + 4 * face);
            }
            else if (face != 0) throw new InvalidDataException($"TrueType: face {face} of a single font");
            int n = U16(dir + 4);
            var tables = new Dictionary<string, int>();
            for (int i = 0; i < n; i++)
            {
                int r = dir + 12 + 16 * i;
                tables[System.Text.Encoding.ASCII.GetString(ttf, r, 4)] = (int)U32(r + 8);
            }
            int T(string tag) => tables.TryGetValue(tag, out int o) ? o : throw new InvalidDataException($"TrueType: no '{tag}' table");
            int head = T("head");
            UnitsPerEm = U16(head + 18);
            _longLoca = S16(head + 50) == 1;
            _numHMetrics = U16(T("hhea") + 34);
            int os2 = T("OS/2");
            WinAscent = U16(os2 + 74); WinDescent = U16(os2 + 76);
            _hmtx = T("hmtx");
            if (tables.ContainsKey("glyf")) { _glyf = T("glyf"); _loca = T("loca"); }
            else if (tables.TryGetValue("CFF ", out int cff)) _cff = new UECff(ttf, cff);
            else throw new InvalidDataException("TrueType: neither 'glyf' nor 'CFF ' outlines");
            // The Unicode cmap: format 12 (3,10) / (0,4) / (0,6) for the code points past the BMP, else format 4 (3,1) / (0,0..3).
            int cmap = T("cmap");
            _cmap4 = _cmap12 = -1;
            for (int i = 0, m = U16(cmap + 2); i < m; i++)
            {
                int r = cmap + 4 + 8 * i, pid = U16(r), eid = U16(r + 2), sub = cmap + (int)U32(r + 4), fmt = U16(sub);
                if (fmt == 12 && _cmap12 < 0 && (pid == 3 && eid == 10 || pid == 0 && (eid == 4 || eid == 6))) _cmap12 = sub;
                if (fmt == 4 && (pid == 3 && eid == 1 || pid == 0 && eid <= 3) && (_cmap4 < 0 || pid == 3)) _cmap4 = sub;
            }
            if (_cmap4 < 0 && _cmap12 < 0) throw new InvalidDataException("TrueType: no Unicode cmap (format 4 or 12)");
        }

        int U16(int p) => (_b[p] << 8) | _b[p + 1];
        int S16(int p) => (short)U16(p);
        uint U32(int p) => (uint)((_b[p] << 24) | (_b[p + 1] << 16) | (_b[p + 2] << 8) | _b[p + 3]);

        // 0 = .notdef (no glyph for the character).
        public int GlyphIndex(int c)
        {
            if (_cmap12 >= 0)
            {
                int lo = 0, hi = (int)U32(_cmap12 + 12) - 1;
                while (lo <= hi)
                {
                    int mid = (lo + hi) >> 1, gr = _cmap12 + 16 + 12 * mid;
                    if (c < U32(gr)) hi = mid - 1;
                    else if (c > U32(gr + 4)) lo = mid + 1;
                    else return (int)(U32(gr + 8) + (uint)(c - (int)U32(gr)));
                }
                return 0;
            }
            int segX2 = U16(_cmap4 + 6), ends = _cmap4 + 14, starts = ends + segX2 + 2, deltas = starts + segX2, ranges = deltas + segX2;
            for (int s = 0; s < segX2; s += 2)
            {
                if (c > U16(ends + s)) continue;
                if (c < U16(starts + s)) return 0;
                int ro = U16(ranges + s);
                if (ro == 0) return (c + U16(deltas + s)) & 0xFFFF;
                int g = U16(ranges + s + ro + 2 * (c - U16(starts + s)));
                return g == 0 ? 0 : (g + U16(deltas + s)) & 0xFFFF;
            }
            return 0;
        }

        public int Advance(int g) => U16(_hmtx + 4 * Math.Min(g, _numHMetrics - 1));

        // Contours of (x, y, onCurve) in font units, y up.
        public List<List<(double X, double Y, bool On)>> Outline(int g)
        {
            if (_cff != null) return _cff.Outline(g);
            var result = new List<List<(double, double, bool)>>();
            AddOutline(g, 1, 0, 0, 1, 0, 0, result, 0);
            return result;
        }

        void AddOutline(int g, double a, double b, double c, double d, double dx, double dy,
                        List<List<(double, double, bool)>> into, int depth)
        {
            if (depth > 8) throw new InvalidDataException("TrueType: composite glyph nesting too deep");
            int start = _longLoca ? (int)U32(_loca + 4 * g) : 2 * U16(_loca + 2 * g);
            int end = _longLoca ? (int)U32(_loca + 4 * g + 4) : 2 * U16(_loca + 2 * g + 2);
            if (end <= start) return;                                   // empty glyph (space)
            int p = _glyf + start;
            int contours = S16(p);
            if (contours < 0)
            {
                int q = p + 10;
                while (true)
                {
                    int flags = U16(q), sub = U16(q + 2); q += 4;
                    double ex, ey;
                    if ((flags & 1) != 0) { ex = S16(q); ey = S16(q + 2); q += 4; }
                    else { ex = (sbyte)_b[q]; ey = (sbyte)_b[q + 1]; q += 2; }
                    if ((flags & 2) == 0) throw new NotSupportedException("TrueType: composite point matching not supported");
                    double sa = 1, sb = 0, sc = 0, sd = 1;
                    if ((flags & 8) != 0) { sa = sd = S16(q) / 16384.0; q += 2; }
                    else if ((flags & 0x40) != 0) { sa = S16(q) / 16384.0; sd = S16(q + 2) / 16384.0; q += 4; }
                    else if ((flags & 0x80) != 0) { sa = S16(q) / 16384.0; sb = S16(q + 2) / 16384.0; sc = S16(q + 4) / 16384.0; sd = S16(q + 6) / 16384.0; q += 8; }
                    // child point (x, y) -> parent: (sa·x + sc·y + ex, sb·x + sd·y + ey), then this glyph's transform.
                    AddOutline(sub, a * sa + c * sb, b * sa + d * sb, a * sc + c * sd, b * sc + d * sd,
                        a * ex + c * ey + dx, b * ex + d * ey + dy, into, depth + 1);
                    if ((flags & 0x20) == 0) break;
                }
                return;
            }
            int endPts = p + 10;
            int nPts = U16(endPts + 2 * (contours - 1)) + 1;
            int ins = endPts + 2 * contours;
            int f = ins + 2 + U16(ins);
            var fl = new byte[nPts];
            for (int i = 0; i < nPts;)
            {
                byte v = _b[f++];
                fl[i++] = v;
                if ((v & 8) != 0) for (int r = _b[f++]; r > 0; r--) fl[i++] = v;
            }
            var xs = new int[nPts]; var ys = new int[nPts];
            int acc = 0;
            for (int i = 0; i < nPts; i++)
            {
                if ((fl[i] & 2) != 0) { acc += (fl[i] & 0x10) != 0 ? _b[f] : -_b[f]; f++; }
                else if ((fl[i] & 0x10) == 0) { acc += S16(f); f += 2; }
                xs[i] = acc;
            }
            acc = 0;
            for (int i = 0; i < nPts; i++)
            {
                if ((fl[i] & 4) != 0) { acc += (fl[i] & 0x20) != 0 ? _b[f] : -_b[f]; f++; }
                else if ((fl[i] & 0x20) == 0) { acc += S16(f); f += 2; }
                ys[i] = acc;
            }
            int first = 0;
            for (int k = 0; k < contours; k++)
            {
                int last = U16(endPts + 2 * k);
                var contour = new List<(double, double, bool)>();
                for (int i = first; i <= last; i++)
                    contour.Add((a * xs[i] + c * ys[i] + dx, b * xs[i] + d * ys[i] + dy, (fl[i] & 1) != 0));
                if (contour.Count > 0) into.Add(contour);
                first = last + 1;
            }
        }
    }

    // CFF outlines (the 'CFF ' table of an OpenType font: system CJK fonts such as Noto Sans CJK / Source Han, Hiragino): the
    // Type 2 charstrings of a glyph (CFF spec, Adobe TN 5176; Type 2 charstrings, TN 5177), name-keyed or CID-keyed (FDArray /
    // FDSelect, local subroutines per font DICT). Curves are flattened into 8 lines each; hints are skipped. Not supported
    // (thrown): the arithmetic / storage operators and seac-style endchar, which the fonts read so far do not use.
    sealed class UECff
    {
        readonly byte[] _b;
        readonly List<(int Off, int Len)> _charStrings, _gsubrs;
        readonly List<(int Off, int Len)>[] _lsubrs;   // per font DICT (one for a name-keyed font)
        readonly byte[] _fdOf;                          // glyph -> font DICT, null when name-keyed

        public UECff(byte[] b, int cff)
        {
            _b = b;
            int p = cff + b[cff + 2];                                    // hdrSize
            p = Index(p, out _);                                         // Name INDEX
            p = Index(p, out var top);                                   // Top DICT INDEX
            p = Index(p, out _);                                         // String INDEX
            Index(p, out _gsubrs);                                       // Global Subr INDEX
            var td = Dict(top[0].Off, top[0].Len);
            if (td.TryGetValue(1206, out var cst) && cst[0] != 2) throw new NotSupportedException($"CFF: charstring type {cst[0]}");
            Index(cff + (int)td[17][0], out _charStrings);
            if (td.TryGetValue(1236, out var fda))
            {
                Index(cff + (int)fda[0], out var fds);
                _lsubrs = new List<(int, int)>[fds.Count];
                for (int i = 0; i < fds.Count; i++) _lsubrs[i] = Subrs(cff, Dict(fds[i].Off, fds[i].Len));
                _fdOf = new byte[_charStrings.Count];
                int s = cff + (int)td[1237][0];
                if (b[s] == 0) Array.Copy(b, s + 1, _fdOf, 0, _fdOf.Length);
                else if (b[s] == 3)
                {
                    int ranges = U16(s + 1);
                    for (int r = 0; r < ranges; r++)
                    {
                        int first = U16(s + 3 + 3 * r), fd = b[s + 5 + 3 * r], next = U16(s + 6 + 3 * r);
                        for (int g = first; g < next && g < _fdOf.Length; g++) _fdOf[g] = (byte)fd;
                    }
                }
                else throw new NotSupportedException($"CFF: FDSelect format {b[s]}");
            }
            else _lsubrs = new[] { Subrs(cff, td) };
        }

        int U16(int p) => (_b[p] << 8) | _b[p + 1];

        // A font DICT's local subroutines: its Private DICT (size, offset from the CFF start) and that DICT's Subrs (offset
        // from the Private DICT).
        List<(int, int)> Subrs(int cff, Dictionary<int, List<double>> d)
        {
            var subrs = new List<(int, int)>();
            if (!d.TryGetValue(18, out var priv)) return subrs;
            int at = cff + (int)priv[1];
            var pd = Dict(at, (int)priv[0]);
            if (pd.TryGetValue(19, out var so)) Index(at + (int)so[0], out subrs);
            return subrs;
        }

        // An INDEX at p: its items (absolute offset, length); returns the position after it.
        int Index(int p, out List<(int Off, int Len)> items)
        {
            items = new List<(int, int)>();
            int count = U16(p);
            if (count == 0) return p + 2;
            int os = _b[p + 2];
            int Off(int i) { int v = 0; for (int k = 0; k < os; k++) v = (v << 8) | _b[p + 3 + i * os + k]; return v; }
            int data = p + 3 + (count + 1) * os - 1;
            for (int i = 0; i < count; i++) items.Add((data + Off(i), Off(i + 1) - Off(i)));
            return data + Off(count);
        }

        // A DICT: operator (12 x as 1200 + x) -> operands.
        Dictionary<int, List<double>> Dict(int p, int len)
        {
            var d = new Dictionary<int, List<double>>();
            var ops = new List<double>();
            for (int end = p + len; p < end;)
            {
                int v = _b[p++];
                if (v <= 21) { int op = v == 12 ? 1200 + _b[p++] : v; d[op] = ops; ops = new List<double>(); }
                else if (v == 28) { ops.Add((short)U16(p)); p += 2; }
                else if (v == 29) { ops.Add((_b[p] << 24) | (_b[p + 1] << 16) | (_b[p + 2] << 8) | _b[p + 3]); p += 4; }
                else if (v == 30)
                {
                    var sb = new System.Text.StringBuilder();
                    for (bool done = false; !done; p++)
                        foreach (int nib in new[] { _b[p] >> 4, _b[p] & 15 })
                        {
                            if (nib == 15) { done = true; break; }
                            sb.Append(nib switch { 10 => ".", 11 => "E", 12 => "E-", 14 => "-", 13 => "", _ => nib.ToString() });
                        }
                    ops.Add(double.Parse(sb.ToString(), System.Globalization.CultureInfo.InvariantCulture));
                }
                else if (v >= 32 && v <= 246) ops.Add(v - 139);
                else if (v >= 247 && v <= 250) ops.Add((v - 247) * 256 + _b[p++] + 108);
                else if (v >= 251 && v <= 254) ops.Add(-(v - 251) * 256 - _b[p++] - 108);
                else throw new InvalidDataException($"CFF: DICT byte {v}");
            }
            return d;
        }

        static int Bias(int n) => n < 1240 ? 107 : n < 33900 ? 1131 : 32768;

        // Contours of (x, y, on) in font units, y up: every point on the outline (curves flattened).
        public List<List<(double X, double Y, bool On)>> Outline(int g)
        {
            var contours = new List<List<(double, double, bool)>>();
            if (g < 0 || g >= _charStrings.Count) return contours;
            var lsubrs = _lsubrs[_fdOf == null ? 0 : _fdOf[g]];
            var st = new double[64];
            int sp = 0, stems = 0;
            bool width = false, done = false;
            double x = 0, y = 0;
            List<(double, double, bool)> cur = null;
            void Shift() { Array.Copy(st, 1, st, 0, sp - 1); sp--; }
            void MoveTo(double dx, double dy) { x += dx; y += dy; cur = new List<(double, double, bool)> { (x, y, true) }; contours.Add(cur); }
            void LineTo(double dx, double dy) { x += dx; y += dy; cur?.Add((x, y, true)); }
            void CurveTo(double a, double b, double c, double d, double e, double f)
            {
                double x0 = x, y0 = y, x1 = x0 + a, y1 = y0 + b, x2 = x1 + c, y2 = y1 + d, x3 = x2 + e, y3 = y2 + f;
                for (int i = 1; i <= 8; i++)
                {
                    double t = i / 8.0, u = 1 - t;
                    cur?.Add((u * u * u * x0 + 3 * u * u * t * x1 + 3 * u * t * t * x2 + t * t * t * x3,
                              u * u * u * y0 + 3 * u * u * t * y1 + 3 * u * t * t * y2 + t * t * t * y3, true));
                }
                x = x3; y = y3;
            }
            void Run(int off, int len, int depth)
            {
                if (depth > 10) throw new InvalidDataException("CFF: subroutines nested too deep");
                for (int p = off, end = off + len; p < end && !done;)
                {
                    int v = _b[p++];
                    if (v >= 32 || v == 28)
                    {
                        if (sp >= st.Length) throw new InvalidDataException("CFF: charstring stack overflow");
                        if (v == 28) { st[sp++] = (short)U16(p); p += 2; }
                        else if (v <= 246) st[sp++] = v - 139;
                        else if (v <= 250) st[sp++] = (v - 247) * 256 + _b[p++] + 108;
                        else if (v <= 254) st[sp++] = -(v - 251) * 256 - _b[p++] - 108;
                        else { st[sp++] = ((_b[p] << 24) | (_b[p + 1] << 16) | (_b[p + 2] << 8) | _b[p + 3]) / 65536.0; p += 4; }
                        continue;
                    }
                    switch (v)
                    {
                        case 1:
                        case 3:
                        case 18:
                        case 23:                                  // h/vstem(hm)
                            if (!width && sp % 2 == 1) Shift();
                            width = true; stems += sp / 2; sp = 0; break;
                        case 19:
                        case 20:                                                  // hintmask, cntrmask
                            if (!width && sp % 2 == 1) Shift();
                            width = true; stems += sp / 2; sp = 0; p += (stems + 7) / 8; break;
                        case 21:                                                           // rmoveto
                            if (!width && sp > 2) Shift();
                            width = true; MoveTo(st[0], st[1]); sp = 0; break;
                        case 22:                                                           // hmoveto
                            if (!width && sp > 1) Shift();
                            width = true; MoveTo(st[0], 0); sp = 0; break;
                        case 4:                                                            // vmoveto
                            if (!width && sp > 1) Shift();
                            width = true; MoveTo(0, st[0]); sp = 0; break;
                        case 5: for (int i = 0; i + 1 < sp; i += 2) LineTo(st[i], st[i + 1]); sp = 0; break;   // rlineto
                        case 6:
                        case 7:                                                    // hlineto, vlineto
                            for (int i = 0; i < sp; i++) { if ((i % 2 == 0) == (v == 6)) LineTo(st[i], 0); else LineTo(0, st[i]); }
                            sp = 0; break;
                        case 8: for (int i = 0; i + 5 < sp; i += 6) CurveTo(st[i], st[i + 1], st[i + 2], st[i + 3], st[i + 4], st[i + 5]); sp = 0; break;
                        case 24:                                                           // rcurveline
                            {
                                int i = 0;
                                for (; i + 7 < sp; i += 6) CurveTo(st[i], st[i + 1], st[i + 2], st[i + 3], st[i + 4], st[i + 5]);
                                LineTo(st[i], st[i + 1]); sp = 0; break;
                            }
                        case 25:                                                           // rlinecurve
                            {
                                int i = 0;
                                for (; i + 7 < sp; i += 2) LineTo(st[i], st[i + 1]);
                                CurveTo(st[i], st[i + 1], st[i + 2], st[i + 3], st[i + 4], st[i + 5]); sp = 0; break;
                            }
                        case 26:                                                           // vvcurveto
                            {
                                int i = 0; double dx1 = 0;
                                if (sp % 2 == 1) dx1 = st[i++];
                                for (; i + 3 < sp; i += 4) { CurveTo(dx1, st[i], st[i + 1], st[i + 2], 0, st[i + 3]); dx1 = 0; }
                                sp = 0; break;
                            }
                        case 27:                                                           // hhcurveto
                            {
                                int i = 0; double dy1 = 0;
                                if (sp % 2 == 1) dy1 = st[i++];
                                for (; i + 3 < sp; i += 4) { CurveTo(st[i], dy1, st[i + 1], st[i + 2], st[i + 3], 0); dy1 = 0; }
                                sp = 0; break;
                            }
                        case 30:
                        case 31:                                                  // vhcurveto, hvcurveto
                            {
                                bool h = v == 31;
                                for (int i = 0; i + 3 < sp; i += 4, h = !h)
                                {
                                    double last = sp - i == 5 ? st[i + 4] : 0;
                                    if (h) CurveTo(st[i], 0, st[i + 1], st[i + 2], last, st[i + 3]);
                                    else CurveTo(0, st[i], st[i + 1], st[i + 2], st[i + 3], last);
                                }
                                sp = 0; break;
                            }
                        case 10:
                        case 29:                                                  // callsubr, callgsubr
                            {
                                var subrs = v == 10 ? lsubrs : _gsubrs;
                                int k = (int)st[--sp] + Bias(subrs.Count);
                                if (k < 0 || k >= subrs.Count) throw new InvalidDataException($"CFF: subroutine {k} of {subrs.Count}");
                                Run(subrs[k].Off, subrs[k].Len, depth + 1);
                                break;
                            }
                        case 11: return;                                                   // return
                        case 14:                                                           // endchar
                            if (!width && (sp == 1 || sp == 5)) Shift();
                            if (sp >= 4) throw new NotSupportedException("CFF: endchar with accent operands (seac) not supported");
                            done = true; return;
                        case 12:
                            {
                                int e = _b[p++];
                                double[] a = st;
                                switch (e)
                                {
                                    case 35:                                                   // flex
                                        CurveTo(a[0], a[1], a[2], a[3], a[4], a[5]); CurveTo(a[6], a[7], a[8], a[9], a[10], a[11]); break;
                                    case 34:                                                   // hflex
                                        CurveTo(a[0], 0, a[1], a[2], a[3], 0); CurveTo(a[4], 0, a[5], -a[2], a[6], 0); break;
                                    case 36:                                                   // hflex1
                                        CurveTo(a[0], a[1], a[2], a[3], a[4], 0); CurveTo(a[5], 0, a[6], a[7], a[8], -(a[1] + a[3] + a[7])); break;
                                    case 37:                                                   // flex1
                                        {
                                            double dx = a[0] + a[2] + a[4] + a[6] + a[8], dy = a[1] + a[3] + a[5] + a[7] + a[9];
                                            CurveTo(a[0], a[1], a[2], a[3], a[4], a[5]);
                                            if (Math.Abs(dx) > Math.Abs(dy)) CurveTo(a[6], a[7], a[8], a[9], a[10], -dy);
                                            else CurveTo(a[6], a[7], a[8], a[9], -dx, a[10]);
                                            break;
                                        }
                                    default: throw new NotSupportedException($"CFF: charstring operator 12 {e} not supported");
                                }
                                sp = 0; break;
                            }
                        default: throw new NotSupportedException($"CFF: charstring operator {v} not supported");
                    }
                }
            }
            Run(_charStrings[g].Off, _charStrings[g].Len, 0);
            return contours;
        }
    }

    public readonly struct UENativeGlyph
    {
        public readonly int U, V, W, H, OffX, OffY, Advance;   // OffY from the line top
        public UENativeGlyph(int u, int v, int w, int h, int ox, int oy, int adv)
        { U = u; V = v; W = w; H = h; OffX = ox; OffY = oy; Advance = adv; }
    }

    public sealed class UENativeFont
    {
        const int PageWidth = 512;

        public readonly string Name, Face, PagePath;
        public readonly int Height, Ascent, LineHeight;
        // The page's glyphs and their (font, glyph) in the chain: the repertoire's from construction, then every other character
        // a font of the chain has once a string of HP1 / HP2's page path holds it (EnsureOnPage). Guarded by _offPage.
        readonly Dictionary<int, UENativeGlyph> _glyphs = new();
        readonly Dictionary<int, (int F, int G)> _src = new();
        // Characters outside the page that a font of the chain has (CJK): measured on first use, not on the page (U = V = -1);
        // HP3 rasters strings from the outlines (Raster), HP1 / HP2's page path places them on the page first (EnsureOnPage).
        readonly Dictionary<int, (UENativeGlyph Box, int F, int G)> _offPage = new();
        readonly HashSet<int> _missing = new();
        readonly UENativeGlyph _notdef;
        readonly UETrueType[] _fonts;
        readonly double[] _s;
        int _pageH;
        readonly List<(int F, int G, UENativeGlyph Box)> _placed = new();
        // Shelf packing state (the next free texel and the current shelf's height), the page's palette, and each placed glyph's
        // coverage per scale (Coverage copies them; a glyph is filled once per scale).
        int _packX, _packY, _shelf;
        readonly byte[] _pal = new byte[256 * 4];
        readonly Dictionary<(int Index, int Scale), byte[]> _cov = new();
        public readonly string Chain;   // the fonts, for the log
        internal readonly bool HasPage;

        // The characters rasterised into the page: Latin-1, Latin Extended-A, Cyrillic, general punctuation, № and ™.
        static IEnumerable<int> Repertoire()
        {
            for (int c = 0x20; c < 0x180; c++) yield return c;
            for (int c = 0x400; c < 0x460; c++) yield return c;
            for (int c = 0x2010; c < 0x2040; c++) yield return c;
            yield return 0x2116; yield return 0x2122;
        }

        // `fonts`: the chain, first the font whose metrics make the line (Ascent, LineHeight) and whose .notdef stands for a
        // missing character; a character is drawn with the first font that has a glyph for it (NOT ORIGINAL, DECISIONS
        // 2026-12-15 "HP3 fonts": the bundled Philosopher then Belleza for Latin Extended-A; a system CJK font first for Chinese).
        // `page` false (HP3, which rasters strings from the outlines and never reads the page): no repertoire and no page; every
        // character is measured on first use (Glyph), to the same box. The page of ~500 glyphs cost the first subtitle's tick
        // 60 ms on a Steam Deck.
        internal UENativeFont(string name, string face, int height, UETrueType[] fonts, string chain, bool page)
        {
            Name = name; Face = face; Height = height; _fonts = fonts; Chain = chain; HasPage = page;
            PagePath = "Transient." + name + "Page";
            _s = Array.ConvertAll(fonts, f => (double)height / f.UnitsPerEm);
            UETrueType tt = fonts[0];
            double s = _s[0];
            Ascent = (int)Math.Round(tt.WinAscent * s);
            LineHeight = Ascent + (int)Math.Round(tt.WinDescent * s);
            if (!page) { _pageH = 1; _notdef = Measure(0, 0); return; }
            // The .notdef then the repertoire's characters a font of the chain has, in order; their boxes measured in parallel
            // (a pure function of the outline: the same boxes, kept in this order)
            var keys = new List<(int Key, int F, int G)> { (-1, 0, 0) };
            foreach (int c in Repertoire())
            {
                var (f, g) = Find(c);
                if (g != 0) keys.Add((c, f, g));
            }
            var boxes = new UENativeGlyph[keys.Count];
            System.Threading.Tasks.Parallel.For(0, keys.Count, k => boxes[k] = Measure(keys[k].F, keys[k].G));
            var bitmaps = new List<(int Key, int F, int G, int W, int H, int Ox, int Oy, int Adv)>(keys.Count);
            for (int k = 0; k < keys.Count; k++)
            {
                var b = boxes[k];
                bitmaps.Add((keys[k].Key, keys[k].F, keys[k].G, b.W, b.H, b.OffX, b.OffY, b.Advance));
            }
            // Shelf packing in repertoire order, 1 texel gap.
            _pageH = 1;
            foreach (var bm in bitmaps)
            {
                var gl = Place(new UENativeGlyph(-1, -1, bm.W, bm.H, bm.Ox, bm.Oy, bm.Adv), bm.F, bm.G);
                if (bm.Key < 0) _notdef = gl; else { _glyphs[bm.Key] = gl; _src[bm.Key] = (bm.F, bm.G); }
            }
            // Index = coverage 0..255, palette entry i grey i: the frontend's glyph rule takes alpha = max(R, G, B).
            for (int i = 0; i < 256; i++) { _pal[i * 4] = _pal[i * 4 + 1] = _pal[i * 4 + 2] = (byte)i; _pal[i * 4 + 3] = 255; }
            UERuntimeTextures.Publish(PagePath, PageWidth, _pageH, Coverage(1), _pal, masked: false);
        }

        // The next shelf position for a box (a new shelf when the row is full), the page grown to a power of two that holds it.
        UENativeGlyph Place(UENativeGlyph b, int f, int g)
        {
            if (_packX + b.W > PageWidth) { _packX = 0; _packY += _shelf + 1; _shelf = 0; }
            var gl = new UENativeGlyph(_packX, _packY, b.W, b.H, b.OffX, b.OffY, b.Advance);
            _packX += b.W + 1; _shelf = Math.Max(_shelf, b.H);
            while (_pageH < _packY + _shelf) _pageH <<= 1;
            _placed.Add((f, g, gl));
            return gl;
        }

        // NOT ORIGINAL (DECISIONS 2026-12-15 "HP2 disc editions", fonts): HP1 / HP2's page path draws glyphs from the page, so
        // every character of `text` that a font of the chain has and the page does not (CJK: thousands, not in the repertoire)
        // is placed on it before the string is drawn, and the page is published again (a new version, taller when it has to
        // be; the glyphs already on it keep their place). Measuring (Glyph, Width, Lines) is unchanged: a placed glyph has the
        // box it had off the page.
        public void EnsureOnPage(string text)
        {
            bool added = false;
            lock (_offPage)
            {
                foreach (char c in text)
                {
                    if (_glyphs.ContainsKey(c)) continue;
                    var (f, g) = Find(c);
                    if (g == 0) continue;
                    _glyphs[c] = Place(Measure(f, g), f, g);
                    _src[c] = (f, g);
                    _offPage.Remove(c);
                    added = true;
                }
            }
            if (added) UERuntimeTextures.Publish(PagePath, PageWidth, _pageH, Coverage(1), _pal, masked: false);
        }

        // The glyph page at `scale` times its size (PageWidth·scale × page height·scale, rows top-down): coverage 0..255
        // of every glyph's outline drawn at Height·scale pixels into its box scaled by `scale`, so a glyph quad stretched
        // by the interface scale samples it texel for pixel. The page as it is now (the frontend keeps a texture per
        // published version); each glyph is filled once per scale.
        public byte[] Coverage(int scale)
        {
            lock (_offPage)
            {
                int pw = PageWidth * scale;
                var page = new byte[pw * _pageH * scale];
                // The glyphs not filled at this scale yet, filled in parallel (each is a pure function of its outline and box:
                // the same bytes in any order; the first page of a font is ~500 glyphs, a 50-100 ms Core tick when one thread
                // filled them - the menu's first open, issue #21)
                var todo = new List<int>();
                for (int i = 0; i < _placed.Count; i++) if (_placed[i].Box.W != 0 && !_cov.ContainsKey((i, scale))) todo.Add(i);
                var filled = new byte[todo.Count][];
                System.Threading.Tasks.Parallel.For(0, todo.Count, k =>
                {
                    var (f, g, b) = _placed[todo[k]];
                    filled[k] = Fill(Edges(_fonts[f].Outline(g), _s[f], scale), b.OffX * scale, (b.OffY - Ascent) * scale, b.W * scale, b.H * scale);
                });
                for (int k = 0; k < todo.Count; k++) _cov[(todo[k], scale)] = filled[k];
                for (int i = 0; i < _placed.Count; i++)
                {
                    var (f, g, b) = _placed[i];
                    if (b.W == 0) continue;
                    byte[] px = _cov[(i, scale)];
                    for (int r = 0; r < b.H * scale; r++)
                        Array.Copy(px, r * b.W * scale, page, (b.V * scale + r) * pw + b.U * scale, b.W * scale);
                }
                return page;
            }
        }

        // The glyph box of glyph g of chain font f at Height: whole-pixel box, offsets from the pen and the line top, advance.
        UENativeGlyph Measure(int f, int g)
        {
            var (w, h, ox, oy) = Bounds(Edges(_fonts[f].Outline(g), _s[f], 1));
            return new UENativeGlyph(-1, -1, w, h, ox, oy + Ascent, (int)Math.Round(_fonts[f].Advance(g) * _s[f]));
        }

        // The first font of the chain with a glyph for c, else (0, 0) (.notdef).
        (int F, int G) Find(int c)
        {
            for (int f = 0; f < _fonts.Length; f++)
            {
                int g = _fonts[f].GlyphIndex(c);
                if (g != 0) return (f, g);
            }
            return (0, 0);
        }

        // The (font, glyph) Raster draws for c: the page's, else the off-page one, else .notdef.
        (int F, int G) Source(char c)
        {
            lock (_offPage) if (_src.TryGetValue(c, out var fg)) return fg;
            Glyph(c);
            lock (_offPage) return _src.TryGetValue(c, out var p) ? p : _offPage.TryGetValue(c, out var o) ? (o.F, o.G) : (0, 0);
        }

        // A character without a glyph in any font of the chain draws the first font's .notdef box, as GDI does with the
        // default character; from U+0020 on it is counted and logged once per font (UENativeFonts.MissingGlyphs).
        public UENativeGlyph Glyph(char c)
        {
            lock (_offPage)
            {
                if (_glyphs.TryGetValue(c, out var g)) return g;
                if (_offPage.TryGetValue(c, out var o)) return o.Box;
                var (f, gi) = Find(c);
                if (gi != 0) { var box = Measure(f, gi); _offPage[c] = (box, f, gi); return box; }
                if (c >= 0x20) UENativeFonts.Missing(this, c, _missing.Add(c));
                return _notdef;
            }
        }

        public int Width(string s)
        {
            int w = 0;
            foreach (char c in s) w += Glyph(c).Advance;
            return w;
        }

        // The string as GDI TextOutW(hdc, 0, 0) draws it with this font in white on black into an 8-bit OS surface
        // (UWindowsViewport::DrawTextToOSSurface; the HP3 native font is CreateFont(.., NONANTIALIASED_QUALITY, ..)), the
        // columns [x0, x0 + w) x rows [0, h) of it: 1 where a glyph pixel is set, else 0 (row-major, w x h). Pens at the
        // whole-pixel advances of Width, glyph tops at the line top (TA_TOP); overlapping glyphs OR. NOT ORIGINAL shapes:
        // the substitute's outlines, filled at pixel centres (DECISIONS 2026-11-20 font; the layout is Width / LineHeight).
        // Original: WinDrv.dll ?DrawTextToOSSurface@UWindowsViewport@@UAEXPAXPBGPAVUFont@@@Z [HP3 thunk 0x111010fa, body 0x11103f90]
        // scale (NOT ORIGINAL, D-44 Interface Size; 1 = the above): the same columns at `scale` times the size (w·scale x h·scale),
        // the outlines filled at Height·scale pixels into the glyph boxes scaled by `scale` (as Coverage).
        public byte[] Aliased(string text, int x0, int w, int h, int scale = 1) => Raster(text, x0, w, h, scale, true);

        // NOT ORIGINAL (HP3 smooth text, DECISIONS 2026-12-13; HP1 / HP2's antialiased native text, 2026-11-16): the columns of
        // Aliased, each pixel the glyph outlines' coverage 0..255 (the antialiased fill of Coverage) instead of 0 / 1;
        // overlapping glyphs keep the larger coverage.
        public byte[] Smooth(string text, int x0, int w, int h, int scale = 1) => Raster(text, x0, w, h, scale, false);

        // The filled boxes of Raster by (font, glyph, scale, aliased): a pure function of these, kept for the next string.
        // Guarded by itself.
        readonly Dictionary<(int F, int G, int Scale, bool Aliased), byte[]> _cells = new();

        // The cells of these characters; the ones not filled yet are filled in parallel (a subtitle's first draw filled its
        // letters one after another inside the tick's frame build: 12-24 ms on a Steam Deck).
        byte[][] Cells(string text, int scale, bool aliased)
        {
            var keys = new (int F, int G, int Scale, bool Aliased)[text.Length];
            for (int i = 0; i < text.Length; i++) { var (f, g) = Source(text[i]); keys[i] = (f, g, scale, aliased); }
            var result = new byte[text.Length][];
            UENativeFonts.WarmFrom(scale, aliased);
            lock (_cells)
            {
                var todo = new List<((int F, int G, int Scale, bool Aliased) Key, UENativeGlyph Box)>();
                var asked = new HashSet<(int, int, int, bool)>();
                for (int i = 0; i < text.Length; i++)
                    if (!_cells.ContainsKey(keys[i]) && asked.Add(keys[i])) todo.Add((keys[i], Glyph(text[i])));
                var filled = new byte[todo.Count][];
                System.Threading.Tasks.Parallel.For(0, todo.Count, k =>
                {
                    var (key, b) = todo[k];
                    filled[k] = Fill(Edges(_fonts[key.F].Outline(key.G), _s[key.F], scale), b.OffX * scale, (b.OffY - Ascent) * scale, b.W * scale, b.H * scale, aliased);
                });
                for (int k = 0; k < todo.Count; k++) _cells[todo[k].Key] = filled[k];
                for (int i = 0; i < text.Length; i++) result[i] = _cells[keys[i]];
            }
            return result;
        }

        // The repertoire's letters measured and filled ahead of their first string (UENativeFonts.WarmFrom, on its thread): the
        // cells Cells would fill, one at a time outside the lock.
        internal void Warm(int scale, bool aliased)
        {
            foreach (int c in Repertoire())
            {
                if (Find(c).G == 0) continue;
                UENativeGlyph b = Glyph((char)c);
                var (f, g) = Source((char)c);
                var key = (f, g, scale, aliased);
                lock (_cells) if (_cells.ContainsKey(key)) continue;
                byte[] cell = Fill(Edges(_fonts[f].Outline(g), _s[f], scale), b.OffX * scale, (b.OffY - Ascent) * scale, b.W * scale, b.H * scale, aliased);
                lock (_cells) _cells.TryAdd(key, cell);
            }
        }

        byte[] Raster(string text, int x0, int w, int h, int scale, bool aliased)
        {
            byte[][] cells = Cells(text, scale, aliased);
            int at = 0;
            int sw = w * scale, sh = h * scale;
            var px = new byte[sw * sh];
            int pen = 0;
            foreach (char c in text)
            {
                byte[] m = cells[at++];
                UENativeGlyph b = Glyph(c);
                int gx = (pen + b.OffX - x0) * scale, oy = b.OffY * scale, bw = b.W * scale, bh = b.H * scale;
                pen += b.Advance;
                if (b.W == 0 || gx >= sw || gx + bw <= 0) continue;
                for (int r = 0; r < bh && oy + r < sh; r++)
                    for (int i = 0; i < bw; i++)
                        if (m[r * bw + i] != 0 && gx + i >= 0 && gx + i < sw && oy + r >= 0)
                        {
                            ref byte p = ref px[(oy + r) * sw + gx + i];
                            p = aliased ? (byte)1 : Math.Max(p, m[r * bw + i]);
                        }
            }
            return px;
        }

        // NOT ORIGINAL (HP3 smooth text, DECISIONS 2026-12-13): the coverage 0..255 of the bundled font's glyph g in a w x h
        // pixel cell: the outline at pxPerUnit pixels per font unit, its x scaled by xScale, its pen at penX and its baseline
        // at row `baseline` of the cell (y down); what falls outside the cell is cut.
        public static byte[] CellCoverage(UETrueType tt, int g, double pxPerUnit, double xScale, double penX, double baseline, int w, int h)
        {
            var edges = Edges(tt.Outline(g), pxPerUnit, 1);
            for (int i = 0; i < edges.Count; i++)
            {
                var e = edges[i];
                edges[i] = (e.X0 * xScale + penX, e.Y0 + baseline, e.X1 * xScale + penX, e.Y1 + baseline);
            }
            return Fill(edges, 0, 0, w, h);
        }

        // DrawText line breaking with DT_WORDBREAK and without DT_NOPREFIX (formats 0x410 / 0x10 / 0x11 of WinDrv
        // DrawString): '&' prefixes are removed ("&&" -> "&"; the underline of the mnemonic is not drawn — ponytail:
        // no shipped RU string measured for it), CR/LF break lines, words wrap greedily at spaces within `width`, the
        // breaking space is not part of either line, and a word wider than the rectangle stays whole on its own line.
        public List<string> Lines(string text, int width)
        {
            var plain = new System.Text.StringBuilder(text.Length);
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '&') { if (i + 1 < text.Length && text[i + 1] == '&') { plain.Append('&'); i++; } continue; }
                plain.Append(c);
            }
            var lines = new List<string>();
            foreach (string para in plain.ToString().Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
            {
                string[] words = para.Split(' ');
                string line = words[0];
                for (int k = 1; k < words.Length; k++)
                {
                    string candidate = line + " " + words[k];
                    if (Width(candidate) <= width) line = candidate;
                    else { lines.Add(line); line = words[k]; }
                }
                lines.Add(line);
            }
            return lines;
        }

        // Outline edges in device space at `scale` times the font size: x right, y down from the baseline. Quadratic
        // segments are flattened into 8 lines.
        static List<(double X0, double Y0, double X1, double Y1)> Edges(List<List<(double X, double Y, bool On)>> contours, double s, int scale)
        {
            var edges = new List<(double X0, double Y0, double X1, double Y1)>();
            foreach (var ct in contours)
            {
                int n = ct.Count;
                // Start at an on-curve point (or the midpoint of the first two off-curve points).
                (double X, double Y) start;
                int k0 = ct.FindIndex(p => p.On);
                if (k0 < 0) { start = ((ct[0].X + ct[1 % n].X) / 2, (ct[0].Y + ct[1 % n].Y) / 2); k0 = 0; }
                else start = (ct[k0].X, ct[k0].Y);
                (double X, double Y) cur = start;
                (double X, double Y)? ctrl = null;
                for (int i = 1; i <= n; i++)
                {
                    var p = ct[(k0 + i) % n];
                    if (p.On)
                    {
                        if (ctrl is { } q) Quad(edges, cur, q, (p.X, p.Y)); else edges.Add((cur.X, cur.Y, p.X, p.Y));
                        cur = (p.X, p.Y); ctrl = null;
                    }
                    else if (ctrl is { } q)
                    {
                        var mid = ((q.X + p.X) / 2, (q.Y + p.Y) / 2);
                        Quad(edges, cur, q, mid);
                        cur = mid; ctrl = (p.X, p.Y);
                    }
                    else ctrl = (p.X, p.Y);
                }
                if (ctrl is { } last) Quad(edges, cur, last, start);
                else if (cur != start) edges.Add((cur.X, cur.Y, start.X, start.Y));
            }
            double k = s * scale;
            for (int i = 0; i < edges.Count; i++)
            {
                var e = edges[i];
                edges[i] = (e.X0 * k, -e.Y0 * k, e.X1 * k, -e.Y1 * k);
            }
            return edges;
        }

        // The whole-pixel box of the edges: size and offset from the pen (x) and from the baseline (y down).
        static (int W, int H, int Ox, int Oy) Bounds(List<(double X0, double Y0, double X1, double Y1)> edges)
        {
            if (edges.Count == 0) return (0, 0, 0, 0);
            double minX = double.MaxValue, maxX = double.MinValue, minY = double.MaxValue, maxY = double.MinValue;
            foreach (var e in edges)
            {
                minX = Math.Min(minX, Math.Min(e.X0, e.X1)); maxX = Math.Max(maxX, Math.Max(e.X0, e.X1));
                minY = Math.Min(minY, Math.Min(e.Y0, e.Y1)); maxY = Math.Max(maxY, Math.Max(e.Y0, e.Y1));
            }
            int ox = (int)Math.Floor(minX), oy = (int)Math.Floor(minY);
            return ((int)Math.Ceiling(maxX) - ox, (int)Math.Ceiling(maxY) - oy, ox, oy);
        }

        // Coverage 0..255 of the w × h pixels whose top-left is (ox, oy), nonzero winding: SubRows scanlines per pixel
        // row, each adding the exact horizontal extent of its inside spans. Aliased: 255 where the pixel's centre is
        // inside, else 0 (GDI's NONANTIALIASED_QUALITY fill rule).
        static byte[] Fill(List<(double X0, double Y0, double X1, double Y1)> edges, int ox, int oy, int w, int h, bool aliased = false)
        {
            int SubRows = aliased ? 1 : 8;
            var acc = new double[w];
            var px = new byte[w * h];
            var cross = new List<(double X, int Dir)>();
            for (int r = 0; r < h; r++)
            {
                Array.Clear(acc);
                for (int j = 0; j < SubRows; j++)
                {
                    double yc = oy + r + (j + 0.5) / SubRows;
                    cross.Clear();
                    foreach (var e in edges)
                    {
                        if (e.Y0 == e.Y1) continue;
                        bool down = e.Y1 > e.Y0;
                        double ya = down ? e.Y0 : e.Y1, yb = down ? e.Y1 : e.Y0;
                        if (yc < ya || yc >= yb) continue;
                        cross.Add((e.X0 + (yc - e.Y0) * (e.X1 - e.X0) / (e.Y1 - e.Y0) - ox, down ? 1 : -1));
                    }
                    cross.Sort((p, q) => p.X.CompareTo(q.X));
                    int wind = 0;
                    for (int ci = 0; ci + 1 < cross.Count; ci++)
                    {
                        wind += cross[ci].Dir;
                        if (wind == 0) continue;
                        double a = Math.Max(0, cross[ci].X), b = Math.Min(w, cross[ci + 1].X);
                        if (aliased)
                            for (int c = (int)Math.Ceiling(a - 0.5); c + 0.5 < b; c++) acc[c] = 1;
                        else
                            for (int c = (int)Math.Floor(a); c < b && c < w; c++)
                                acc[c] += Math.Min(b, c + 1) - Math.Max(a, c);
                    }
                }
                for (int c = 0; c < w; c++)
                    px[r * w + c] = (byte)Math.Min(255, (int)Math.Round(acc[c] * 255 / SubRows));
            }
            return px;
        }

        static void Quad(List<(double, double, double, double)> edges, (double X, double Y) a, (double X, double Y) b, (double X, double Y) c)
        {
            const int Steps = 8;
            (double X, double Y) prev = a;
            for (int i = 1; i <= Steps; i++)
            {
                double t = (double)i / Steps, u = 1 - t;
                var p = (u * u * a.X + 2 * u * t * b.X + t * t * c.X, u * u * a.Y + 2 * u * t * b.Y + t * t * c.Y);
                edges.Add((prev.X, prev.Y, p.Item1, p.Item2));
                prev = p;
            }
        }
    }

    // Process registry of native fonts. A UFont in the transient package in the original (UObject::GetTransientPackage,
    // never saved); here the VM object carries the name by which the canvas natives and the frontend find the font.
    public static class UENativeFonts
    {
        static readonly Dictionary<string, UENativeFont> _byName = new(StringComparer.OrdinalIgnoreCase);
        static readonly HashSet<(string, int)> _logged = new();
        static UETrueType _tt;
        static UETrueType[] _latin;
        static readonly Dictionary<(string, string), (UETrueType[] Fonts, string Desc, string Tag)> _chains = new();

        // The bundled font (HP3 smooth text draws the bitmap fonts' glyphs with it, UEHp3FrameHost).
        public static UETrueType Bundled => Substitute();

        static UETrueType Substitute() => _tt ??= Embedded("Philosopher-Regular.ttf");

        static UETrueType Embedded(string file)
        {
            using var s = typeof(UENativeFonts).Assembly.GetManifestResourceStream("HP1.Core.Fonts." + file)
                ?? throw new InvalidOperationException($"bundled font HP1.Core.Fonts.{file} missing from HP1.Core");
            var ms = new MemoryStream();
            s.CopyTo(ms);
            return new UETrueType(ms.ToArray());
        }

        // NOT ORIGINAL (DECISIONS 2026-12-15 "HP3 fonts"): the bundled chain, Philosopher, then Belleza (SIL OFL 1.1, unmodified)
        // for the Latin Extended-A letters Philosopher lacks (Polish ą ć ę ł ń ś ź ż, Czech č ď ě ň ř ť ů, ...): every code point
        // of the shipped HP3 localizations outside CJK (tools/hp3/font_coverage.py).
        static UETrueType[] Latin() => _latin ??= new[] { Substitute(), Embedded("Belleza-Regular.ttf") };
        // The bundled chain for a caller that fills glyph cells itself (CellCoverage): the phone's start screen (hpengine/MobileShell.cs).
        public static UETrueType[] BundledLatin => Latin();

        // The script of the language as the original's CreateNativeFont tests it (WinDrv UWindowsViewport::CreateNativeFont
        // [HP3 body 0x11104030]: Caps(GetLanguage()) containing JAP, KOR, THA, CHI, TRA, SIM in that order picks the GDI
        // charset 0x80, 0x82, 0xde, 0x88, 0x88, 0x81): null for every other language (the bundled chain). HP2 tests the same
        // way (WinDrv not exported: FUN_1110a870 [HP2 0x1110a870], the body behind the CreateNativeFont thunk [HP2 0x11101037];
        // the strings at [HP2 0x1111e4b4..]; DECISIONS 2026-12-15 "HP2 disc editions"). HP1's EA build (Engine.dll 4f7c99a6: the RU
        // disc and EA's JA, KO, TH, EN-FR-NL discs) the same (not exported: FUN_1110a380 [HP1 EA 0x1110a380], called by the
        // CreateNativeFont body [HP1 EA 0x1110a6a0]); HP1 US 1.53 passes DEFAULT_CHARSET for every language [HP1 0x1110a497].
        public static string ScriptOf(string language)
        {
            string l = (language ?? "").ToUpperInvariant();
            return l.Contains("JAP") ? "ja" : l.Contains("KOR") ? "ko" : l.Contains("THA") ? "th"
                : l.Contains("CHI") || l.Contains("TRA") ? "zh-Hant" : l.Contains("SIM") ? "zh-Hans" : null;
        }

        // The fonts for a face in the current language. A language of the bundled chain (every Latin and Cyrillic one): the
        // bundled chain whatever the face (author 2026-11-15). A CJK language (NOT ORIGINAL, author 2026-12-15: CJK
        // through the system font): a font of this computer first — the face the game asks for when it is installed (the same
        // font as the original), else the platform's font for the script (UESystemFonts) — then the bundled chain; with none
        // found the bundled chain and one WARNING line (the text draws as .notdef boxes).
        static (UETrueType[] Fonts, string Desc, string Tag) ChainFor(string face)
        {
            string script = ScriptOf(UELocalization.Language);
            if (script == null) return (Latin(), "bundled Philosopher", "");
            var key = (script, (face ?? "").ToUpperInvariant());
            if (_chains.TryGetValue(key, out var c)) return c;
            var found = UESystemFonts.Find(face, script);
            if (found is { } f)
            {
                string same = string.Equals(f.Family, face, StringComparison.OrdinalIgnoreCase) ? "the face asked for" : $"'{face}' is not installed";
                c = (new[] { f.Font }.Concat(Latin()).ToArray(), $"system font '{f.Name}' ({f.Path} #{f.Face}; {same}), then bundled Philosopher, Belleza",
                     "_" + new string(f.Name.Where(char.IsLetterOrDigit).ToArray()));
            }
            else
            {
                string[] alt = UESystemFonts.Candidates(script);
                UETrace.Warn($"[Font] WARNING: no {UESystemFonts.ScriptName(script)} font on this computer: '{face}'"
                    + (alt.Length > 0 ? $" and the fonts that stand in for it ({string.Join(", ", alt)})" : "") + $" not found, so the game's "
                    + $"{UESystemFonts.ScriptName(script)} text draws as boxes. Install a font for it (e.g. Noto Sans CJK) and start the game again.");
                c = (Latin(), $"bundled Philosopher (no {UESystemFonts.ScriptName(script)} font found)", "");
            }
            return _chains[key] = c;
        }

        // Characters without a glyph in their font's chain (Glyph from U+0020 on): the count of lookups, for checks.
        public static int MissingGlyphs;

        internal static void Missing(UENativeFont font, char c, bool first)
        {
            System.Threading.Interlocked.Increment(ref MissingGlyphs);
            if (first) UETrace.Info($"[Font] no glyph for U+{(int)c:X4} in {font.Name} ({font.Chain}): drawn as .notdef");
        }

        // UConsole.CreateNativeFont(FontName, Height). Every call makes a new font object (the original constructs a
        // new UFont per call); the glyph page is built once per height and chain.
        // Any face (author 2026-11-15, NOT ORIGINAL): the original hands the face to GDI CreateFontW (WinDrv
        // UWindowsViewport::CreateNativeFont), whose font mapper substitutes a face that is not installed from the
        // user's Windows (FontSubstitutes), not from any shipped binary. The port serves every face of a Latin or Cyrillic
        // language with the bundled chain, a CJK language's with the system font first (ChainFor), and says so once per
        // (face, height). Characters no font of the chain has draw as its .notdef.
        // page: UENativeFont's (one frontend per process, so a name is always asked for with the same one).
        public static UEResourceRef Create(string face, int height, bool page = true)
        {
            if (height <= 0)
                throw new NotSupportedException($"CreateNativeFont('{face}', {height}): a non-positive height is not ported");
            UENativeFont font;
            string name;
            lock (_byName)
            {
                var chain = ChainFor(face);
                name = "NativeFont" + height + chain.Tag;
                if (!_byName.TryGetValue(name, out font))
                {
                    font = new UENativeFont(name, face, height, chain.Fonts, chain.Desc, page);
                    _byName[name] = font;
                    QueueWarm(font);
                }
                if (_logged.Add(((face ?? "").ToUpperInvariant(), height)))
                    UETrace.Info($"[Font] CreateNativeFont('{face}', {height}) -> {chain.Desc} (NOT ORIGINAL), line {font.LineHeight}");
            }
            // A Font is a native class without script state: the VM carries it as a resource reference, the form a
            // Font literal has on the defaults path.
            return new UEResourceRef("Font", name, "Transient." + name);
        }

        // NOT ORIGINAL (UEPadPrompts): a bundled icon font with a glyph page, its characters placed at once.
        internal static UENativeFont CreateIcons(string file, int height, string chars)
        {
            string name = "NativeFont" + height + "_" + Path.GetFileNameWithoutExtension(file);
            bool page = UEGameProfile.Current.Game != UEEdition.Game.HP3;   // HP3 rasters from the outlines
            var font = new UENativeFont(name, file, height, new[] { Embedded(file) }, file, page);
            if (page) font.EnsureOnPage(chars);
            lock (_byName) _byName[name] = font;
            return font;
        }

        // HP3's fonts (page: false) get their letters filled in the background from the first string drawn on, at its scale: the
        // first page of the menu or subtitle in a font otherwise fills them inside its tick (the in-game menu's first open on a
        // Steam Deck: ~30 ms of an 80-ms tick). A font made later follows. Port scheduling: the cells are the same.
        static (int Scale, bool Aliased)? _warm;
        static readonly Queue<(UENativeFont Font, int Scale, bool Aliased)> _toWarm = new();   // guarded by _byName
        static bool _warming;

        internal static void WarmFrom(int scale, bool aliased)
        {
            lock (_byName)
            {
                if (_warm is { } w && w.Scale == scale && w.Aliased == aliased) return;
                _warm = (scale, aliased);
                foreach (UENativeFont f in _byName.Values) QueueWarm(f);
            }
        }

        static void QueueWarm(UENativeFont f)
        {
            if (_warm is not { } w || f.HasPage) return;
            _toWarm.Enqueue((f, w.Scale, w.Aliased));
            if (_warming) return;
            _warming = true;
            new System.Threading.Thread(WarmQueued) { IsBackground = true, Name = "FontWarm", Priority = System.Threading.ThreadPriority.BelowNormal }.Start();
        }

        static void WarmQueued()
        {
            while (true)
            {
                (UENativeFont Font, int Scale, bool Aliased) next;
                lock (_byName) if (!_toWarm.TryDequeue(out next)) { _warming = false; return; }
                // A failure here must not end the process (an unhandled exception on a thread does): the page stays unmade and
                // the first draw of this font makes it on the Core thread, where the failure is reported as before the warm-up.
                try { next.Font.Warm(next.Scale, next.Aliased); }
                catch (Exception e) { Console.WriteLine($"[Font] WARNING: warm-up of {next.Font.Name} failed, left to its first draw: {e.GetType().Name}: {e.Message}"); }
            }
        }

        // The native font behind a Canvas.Font value (a VM object made by Create), or null.
        public static UENativeFont Of(object font)
        {
            if (font is not UEResourceRef r || r.ObjectPath is null || !r.ObjectPath.StartsWith("Transient.", StringComparison.Ordinal)) return null;
            lock (_byName) return _byName.TryGetValue(r.Name, out var f) ? f : null;
        }

        // Frontend: the native font whose glyph page has this texture path, or null.
        public static UENativeFont OfPage(string pagePath)
        {
            lock (_byName)
                foreach (UENativeFont f in _byName.Values)
                    if (string.Equals(f.PagePath, pagePath, StringComparison.Ordinal)) return f;
            return null;
        }

        // Frontend: the glyph page of every native font that has one (HP1 / HP2), in the order the fonts were made: their
        // device textures are made behind a loading picture, not by the first frame that draws text in the font.
        public static string[] AllPagePaths()
        {
            lock (_byName)
            {
                var pages = new List<string>(_byName.Count);
                foreach (UENativeFont f in _byName.Values) if (f.HasPage) pages.Add(f.PagePath);
                return pages.ToArray();
            }
        }

        // Frontend: glyph pages of a font by its leaf name (HudCommand.FontPath), or null.
        public static string[] PagePaths(string name)
        {
            lock (_byName) return _byName.TryGetValue(name ?? "", out var f) ? new[] { f.PagePath } : null;
        }
    }
}
