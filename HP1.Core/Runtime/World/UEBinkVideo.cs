// HP3 BINK VIDEO (D-93) — the frames HP3's 20 Movies/*.bik decode to: the YUV 4:2:0 planes binkw32.dll keeps for the
// frame BinkDoFrame decoded, and the per-16x16 "changed" mask BinkCopyToBuffer reads.
//
// Path in the original (HP3 RU EA release; addresses are HP3's):
//   Engine FBinkMovie (ctor 0x10459f60: _BinkOpen@8(file name, 0); PreRender 0x104595e0: the frame wanted from the
//   clock, then _BinkNextFrame@4 + _BinkDoFrame@4 until bink+0x0c reaches it, _BinkGoto@12(1) at the end when looping;
//   RenderToRGBAArray 0x10458840: _BinkCopyToBuffer@28(bink, dest, width * 4, height, 0, 0, 5)); D3DDrv calls
//   _BinkCopyToBuffer@28 itself with 0x80000000 | (format == D3DFMT_X8R8G8B8 ? 5 : 10) [D3DDrv 0x100244c3].
//   Engine never calls BinkWait: which frame is shown is Engine's clock arithmetic, not Bink's.
//   binkw32 _BinkDoFrame@4 [0x30013f30] skips the frame's audio packets and calls the frame decoder (not exported:
//   FUN_3001f260, the only call at 0x300144aa), which runs the plane decoder (FUN_3001d2c0) for Y, then for the two
//   chroma planes. The decoder is scalar integer code (the DLL's MMX flag [0x30058460] only selects colour converters).
//
// Only what the shipped movies use is ported: revision 'i' ("BIKi"), no alpha plane (flag 0x100000), no scaling
// (flags 0x70000000); grey movies (flag 0x20000: SiriusPhoto.bik) decode Y only. Anything else is refused loudly.
// Exactness: every plane byte of every frame of every shipped movie against the real binkw32 bodies under unicorn
// (tools/hp3/bink_video_judge.py).
using System;
using T = HP1.UEScript.UEBinkVideoTables;

namespace HP1.UEScript
{
    public sealed class UEBinkVideo
    {
        public readonly int Width, Height, Frames;
        public readonly uint FpsNum, FpsDen, Flags;
        public readonly int Stride, PaddedHeight;        // bink+0xcc, +0xd0: luma pitch and plane height
        public readonly int ChromaStride, ChromaHeight;  // bink+0xd4, +0xd8
        public readonly int MaskStride;                  // Stride / 16
        public readonly byte[] Mask;                     // bink+0xdc: 1 = a block of this 16x16 luma cell was written this frame
        public int Frame { get; private set; }           // bink+0x0c, 1-based
        public int Decoded { get; private set; }         // bink+0x2ec: the frame the planes hold (0: none yet)
        public bool Grey => (Flags & 0x20000) != 0;
        public int Tracks => _f.Tracks;                  // audio tracks (bink+0x250); Engine opens track 0 only
        // a check's record of the binkw32 calls Engine makes (tools/hp3/movietex_judge.py): G<frame>, N, D<frame>, C<pitch>,<flags>
        public Action<string> Trace;

        readonly UEBinkAudio.BinkFile _f;
        readonly string _what;
        readonly byte[][] _planes = new byte[2][];       // bink+0xbc, +0xc0 (one buffer when every frame is a key frame)
        int _cur;                                        // bink+0xb8: the buffer the last decoded frame is in
        readonly byte[][] _bundleBuf = new byte[9][];    // bink+0x310..: shared by all planes and frames

        /// The planes of the last decoded frame: Y at 0 (Stride x PaddedHeight), then two chroma planes of
        /// ChromaStride x ChromaHeight each (the first at Stride * PaddedHeight).
        public byte[] Planes => _planes[_cur];

        // Original: binkw32.dll _BinkOpen@8 [HP3 0x300122e0] (sizes 0x300124a0.., buffers 0x30012880..)
        public UEBinkVideo(byte[] bik, string what)
        {
            _what = what;
            _f = new UEBinkAudio.BinkFile(bik, what);
            if (_f.U32(0) != 0x694b4942) throw new NotSupportedException($"{what}: Bink revision '{(char)bik[3]}' (only 'i' is shipped and ported)");
            Width = _f.Width; Height = _f.Height; Frames = _f.Frames; FpsNum = _f.FpsNum; FpsDen = _f.FpsDen; Flags = _f.VideoFlags;
            if ((Flags & 0x100000) != 0) throw new NotSupportedException($"{what}: alpha plane (not shipped, not ported)");
            if ((Flags & 0x70000000) != 0) throw new NotSupportedException($"{what}: scaled/interlaced Bink (flags {Flags:x8}; not shipped, not ported)");
            ChromaStride = (((Width + 1) >> 1) + 7) & ~7; Stride = ChromaStride * 2;
            ChromaHeight = (((Height + 1) >> 1) + 7) & ~7; PaddedHeight = ChromaHeight * 2;
            MaskStride = Stride >> 4;
            Mask = new byte[(PaddedHeight >> 4) * (Stride >> 4)];
            // FUN_300120f0 [HP3 0x300120f0]: when every frame is a key frame the two plane pointers are one buffer.
            bool allKey = true;
            for (int i = 0; i < Frames && allKey; i++) allKey = _f.FrameIsKey(i);
            // The DLL's planes are radmalloc memory it never clears; here they start zeroed (as under the judge's allocator).
            _planes[0] = new byte[Stride * PaddedHeight + 2 * ChromaStride * ChromaHeight];
            _planes[1] = allKey ? _planes[0] : new byte[_planes[0].Length];
            // FUN_3001d220 [HP3 0x3001d220]: the nine bundle buffers, sized from the luma pitch
            int u = Stride >> 3;
            int a = (u + 0x203) & ~3, d = (u * 2 + 0x403) & ~3;
            int[] sizes = { a, ((Stride >> 4) + 0x203) & ~3, u * 64 + 0x200, u * 8 + 0x200, a, a, d, d, u * 48 + 0x200 };
            for (int i = 0; i < 9; i++) _bundleBuf[i] = new byte[sizes[i] + 64];
            Frame = 1;
        }

        // Original: binkw32.dll _BinkNextFrame@4 [HP3 0x30014550] (frame counter only; wraps to 1 after the last frame)
        public void NextFrame() { Trace?.Invoke("N"); Frame = Frame >= Frames ? 1 : Frame + 1; }

        // Original: binkw32.dll _BinkGoto@12 [HP3 0x30014800]; only what Engine uses: BinkGoto(bink, 1, 0)
        public void GotoFirst() { Trace?.Invoke("G1"); Frame = 1; }

        // Original: binkw32.dll _BinkDoFrame@4 [HP3 0x30013f30] + the frame decoder (not exported: FUN_3001f260 [HP3
        // 0x3001f260], the call at 0x300144aa)
        public void DoFrame()
        {
            Trace?.Invoke("D" + Frame);
            if (Decoded == Frame) return;                                     // bink+0x2ec == bink+0x0c: nothing to do
            Array.Clear(Mask, 0, Mask.Length);
            int p = _f.FrameStart(Frame - 1);
            for (int t = 0; t < _f.Tracks; t++) p += 4 + (int)_f.U32(p);      // the frame's audio packets: [size][data]
            int dst = _cur ^ 1;
            byte[] cur = _planes[dst], prev = _planes[_cur];
            p += 4;                                                           // revision 'i' (no flag 0x8000): [luma size]
            int lumaStart = p;
            DecodePlane(p, cur, prev, 0, (Width + 7) & ~7, (Height + 7) & ~7, Stride, 1);
            int chroma = lumaStart + (int)_f.U32(lumaStart - 4) - 4;
            if (!Grey)
            {
                int cw = (((Width + 1) >> 1) + 7) & ~7, ch = (((Height + 1) >> 1) + 7) & ~7, cs = Stride >> 1;
                int off = Stride * PaddedHeight;
                chroma = DecodePlane(chroma, cur, prev, off, cw, ch, cs, 2);
                DecodePlane(chroma, cur, prev, off + cs * (PaddedHeight >> 1), cw, ch, cs, 2);
            }
            _cur = dst;
            Decoded = Frame;
        }

        // ── YUV -> X8R8G8B8 ──────────────────────────────────────────────────────────────────────────────────────────
        // The MMX converters (binkw32 picks them when cpuid reports MMX: [0x30058460] = 1, FUN_30001220 [HP3 0x30001220]);
        // the scalar C converters of a CPU without MMX round differently and are not ported.
        // Chroma tables of _YUV_init@4 [HP3 0x30019f00]: k * (c - 128) / 32768 rounded toward zero.
        static readonly short[] GreenCr = new short[256], GreenCb = new short[256], RedCr = new short[256], BlueCb = new short[256];
        static UEBinkVideo()
        {
            for (int i = 0; i < 256; i++)
            {
                GreenCr[i] = (short)(26639 * (128 - i) / 32768); GreenCb[i] = (short)(12837 * (128 - i) / 32768);
                RedCr[i] = (short)(52299 * (i - 128) / 32768); BlueCb[i] = (short)(66101 * (i - 128) / 32768);
            }
        }

        /// What Engine and D3DDrv get from _BinkCopyToBuffer@28 for surface type 5 (bytes B, G, R, 0). Without
        /// `copyAll` (Engine's FBinkMovie::RenderToRGBAArray) only the 16x16 cells this frame wrote are converted,
        /// so `dest` must be the buffer of the previous call; D3DDrv passes BINKCOPYALL (0x80000000).
        // Original: binkw32.dll _BinkCopyToBufferRect@44 [HP3 0x30013220] (via _BinkCopyToBuffer@28 [HP3 0x300131e0]);
        // not exported: FUN_300195f0 [HP3 0x300195f0] (masked blit) and FUN_300191c0 [HP3 0x300191c0] (full blit), the
        // callees of _YUV_blit_32bpp_mask@56 / _YUV_blit_32bpp@48
        public void CopyToBuffer(byte[] dest, int pitch, bool copyAll)
        {
            Trace?.Invoke($"C{pitch},{(copyAll ? 0x80000005u : 5u):x}");
            bool all = copyAll || Array.IndexOf(Mask, (byte)0) < 0;
            if (all) { Convert(dest, pitch, 0, 0, Width, Height); return; }
            for (int cy = 0; cy < Height >> 4; cy++)
                for (int cx = 0; cx < Width >> 4; cx++)
                    if (Mask[cy * MaskStride + cx] != 0) Convert(dest, pitch, cx * 16, cy * 16, 16, 16);
            if ((Width & 15) != 0) Convert(dest, pitch, Width & ~15, 0, Width & 15, Height);
            if ((Height & 15) != 0) Convert(dest, pitch, 0, Height & ~15, Width, Height & 15);
        }

        // Original: not exported: the 32-bit MMX kernels [HP3 0x30028d40] (colour; _YUV_init@4 puts it in [0x30057f68])
        // and BINK32M [HP3 0x30031000] (grey movies, flag 0x20000). One chroma sample per 2x2 pixels, no filtering.
        void Convert(byte[] dest, int pitch, int x0, int y0, int w, int h)
        {
            if (((x0 | y0 | w | h) & 1) != 0 || (w & 3) != 0)
                throw new NotSupportedException($"{_what}: odd movie size (the DLL's edge kernels are not ported)");
            byte[] src = Planes;
            int cr = Stride * PaddedHeight, cb = cr + ChromaStride * ChromaHeight;
            bool grey = Grey;
            for (int y = y0; y < y0 + h; y++)
            {
                int d = y * pitch + x0 * 4, sy = y * Stride + x0, sc = (y >> 1) * ChromaStride + (x0 >> 1);
                for (int x = 0; x < w; x++, d += 4)
                {
                    int lum = src[sy + x];
                    lum = lum <= 16 ? 0 : (lum - 16) * 4 * 0x4a85 >> 16;
                    int r = lum, g = lum, b = lum;
                    if (!grey)
                    {
                        int v = src[cr + sc + (x >> 1)], u = src[cb + sc + (x >> 1)];
                        r += RedCr[v]; g += GreenCr[v] + GreenCb[u]; b += BlueCb[u];
                    }
                    dest[d] = (byte)(b < 0 ? 0 : b > 255 ? 255 : b);
                    dest[d + 1] = (byte)(g < 0 ? 0 : g > 255 ? 255 : g);
                    dest[d + 2] = (byte)(r < 0 ? 0 : r > 255 ? 255 : r);
                    dest[d + 3] = 0;
                }
            }
        }

        // ── bit reader: 32-bit little-endian words, least significant bit first (inlined everywhere in the DLL) ──────
        struct Bits
        {
            public byte[] B; public int Pos; public uint Acc; public int N;

            uint Word()
            {
                // A read past the end of the file is heap memory in the DLL; only a peek of a valid stream gets there.
                return Pos + 4 <= B.Length ? BitConverter.ToUInt32(B, Pos) : 0;
            }
            public uint Read(int n)
            {
                uint mask = n == 32 ? 0xFFFFFFFFu : (1u << n) - 1;
                if (N < n)
                {
                    uint w = Word(); Pos += 4;
                    uint v = (Acc | (w << N)) & mask;
                    Acc = n - N == 32 ? 0 : w >> (n - N); N += 32 - n;
                    return v;
                }
                uint r = Acc & mask; Acc >>= n; N -= n; return r;
            }
            // one symbol of tree `tree` (TreeLookup: low nibble = slot, high nibble = code length)
            public int Symbol(int tree, byte[] sym, int symOff)
            {
                int max = T.TreeMaxBits[tree]; uint mask = (1u << max) - 1;
                byte e; int len;
                if (N < max)
                {
                    uint w = Word();
                    e = T.TreeLookup[T.TreeOffset[tree] + (int)((Acc | (w << N)) & mask)]; len = e >> 4;
                    if (N < len) { Acc = w >> (len - N); N += 32 - len; Pos += 4; }
                    else { Acc >>= len; N -= len; }
                }
                else { e = T.TreeLookup[T.TreeOffset[tree] + (int)(Acc & mask)]; len = e >> 4; Acc >>= len; N -= len; }
                return sym[symOff + (e & 15)];
            }
        }

        sealed class Bundle
        {
            public byte[] Buf; public int Cur, End, LenBits, Tree;
            public readonly byte[] Sym = new byte[16];
        }

        // count bits of a bundle: the bit length of (n + 0x1ff) [HP3 0x3001d2f0..: one compare ladder per bundle]
        static int LenBits(int n)
        {
            uint v = (uint)n + 0x1ff;
            if (v < 0x81) throw new NotSupportedException("Bink bundle length table (unreachable: n + 0x1ff >= 0x1ff)");
            if (v < 0x800) return v < 0x200 ? (v < 0x100 ? 8 : 9) : (v < 0x400 ? 10 : 11);
            if (v < 0x2000) return v < 0x1000 ? 12 : 13;
            return v < 0x4000 ? 14 : 15;
        }

        // Original: not exported: FUN_3001bbd0 [HP3 0x3001bbd0] (the merge step of FUN_3001bc70)
        static void Merge(ref Bits r, byte[] dst, int d, byte[] src, int a, int b, int size)
        {
            int na = size, nb = size;
            while (true)
            {
                if (r.Read(1) == 0) { dst[d++] = src[a++]; na--; }
                else { dst[d++] = src[b++]; nb--; }
                if (na == 0) break;
                if (nb == 0) { while (na-- != 0) dst[d++] = src[a++]; return; }
            }
            while (nb-- != 0) dst[d++] = src[b++];
        }

        // Original: not exported: FUN_3001bc70 [HP3 0x3001bc70] (called from the plane decoder, 0x3001d760..)
        static int ReadTree(ref Bits r, byte[] sym, int o)
        {
            int tree = (int)r.Read(4);
            if (tree == 0) { for (int i = 0; i < 16; i++) sym[o + i] = (byte)i; return 0; }
            if (r.Read(1) != 0)
            {
                int len = (int)r.Read(3); uint left = 0xffff;
                for (int i = 0; i <= len; i++) { int s = (int)r.Read(4); left &= ~(1u << s); sym[o + i] = (byte)s; }
                int p = o + len;
                for (int v = 0; left != 0; v++, left >>= 1) if ((left & 1) != 0) sym[++p] = (byte)v;
                return tree;
            }
            int depth = (int)r.Read(2);
            var t1 = new byte[16]; var t2 = new byte[16];
            byte[] pairs = depth == 0 ? sym : t1; int po = depth == 0 ? o : 0;
            for (int i = 0; i < 16; i += 2)
                if (r.Read(1) == 0) { pairs[po + i] = (byte)i; pairs[po + i + 1] = (byte)(i + 1); }
                else { pairs[po + i] = (byte)(i + 1); pairs[po + i + 1] = (byte)i; }
            if (depth == 0) return tree;
            if (depth == 1) { for (int i = 0; i < 16; i += 4) Merge(ref r, sym, o + i, t1, i, i + 2, 2); return tree; }
            for (int i = 0; i < 16; i += 4) Merge(ref r, t2, i, t1, i, i + 2, 2);
            if (depth == 2) { Merge(ref r, sym, o, t2, 0, 4, 4); Merge(ref r, sym, o + 8, t2, 8, 12, 4); return tree; }
            Merge(ref r, t1, 0, t2, 0, 4, 4); Merge(ref r, t1, 8, t2, 8, 12, 4);
            Merge(ref r, sym, o, t1, 0, 8, 8);
            return tree;
        }

        // An exhausted row count: the DLL sets cur = base + 4, end = base, so the bundle is never refilled in this plane.
        static bool Refill(ref Bits r, Bundle b, out int n)
        {
            n = 0;
            if (b.Cur != b.End) return false;
            n = (int)r.Read(b.LenBits);
            if (n == 0) { b.Cur = 4; b.End = 0; return false; }
            b.Cur = 0; b.End = n;
            return true;
        }

        // Original: not exported: FUN_3001c0a0 [HP3 0x3001c0a0] (block types and 16x16 sub-types)
        static void ReadTypes(ref Bits r, Bundle b)
        {
            if (!Refill(ref r, b, out int n)) return;
            int p = 0;
            if (r.Read(1) != 0) { byte v = (byte)r.Read(4); while (n-- != 0) b.Buf[p++] = v; return; }
            byte last = 0; uint left = (uint)n;
            do
            {
                int s = r.Symbol(b.Tree, b.Sym, 0);
                if (s < 12) { b.Buf[p++] = (byte)s; left--; last = (byte)s; }
                else { int run = T.TypeRunLength[s - 12]; left -= (uint)run; while (run-- != 0) b.Buf[p++] = last; }
                if (p > b.Buf.Length - 40) throw new NotSupportedException("Bink block-type run past its bundle (corrupt stream)");
            } while (left != 0);
        }

        // Original: not exported: FUN_3001c5e0 [HP3 0x3001c5e0] (colours; the variant for streams without flag 0x8000)
        void ReadColours(ref Bits r, Bundle b)
        {
            if (!Refill(ref r, b, out int n)) return;
            int hi = _colLast, p = 0;
            bool single = r.Read(1) != 0;
            int left = single ? -n - 0x14 : n;
            do
            {
                hi = r.Symbol(_colTree[hi], _colSym, hi * 16);
                int lo = r.Symbol(b.Tree, b.Sym, 0);
                b.Buf[p++] = (byte)(hi << 4 | lo);
                left--;
            } while (left > 0);
            if (left < -0x16) { int c = -left - 0x15; byte v = b.Buf[0]; for (int i = 0; i < c; i++) b.Buf[i] = v; }
            _colLast = hi;
        }
        readonly int[] _colTree = new int[16]; readonly byte[] _colSym = new byte[256]; int _colLast;

        // Original: not exported: FUN_3001ca80 [HP3 0x3001ca80] (pattern bytes: two symbols, low nibble first)
        static void ReadPattern(ref Bits r, Bundle b)
        {
            if (!Refill(ref r, b, out int n)) return;
            for (int p = 0; p < n; p++) { int lo = r.Symbol(b.Tree, b.Sym, 0); int hi = r.Symbol(b.Tree, b.Sym, 0); b.Buf[p] = (byte)(hi << 4 | lo); }
        }

        // Original: not exported: FUN_3001cc80 [HP3 0x3001cc80] (motion offsets, signed bytes)
        static void ReadMotion(ref Bits r, Bundle b)
        {
            if (!Refill(ref r, b, out int n)) return;
            if (r.Read(1) != 0)
            {
                int v = (int)r.Read(4);
                if (v != 0 && r.Read(1) != 0) v = -v;
                for (int p = 0; p < n; p++) b.Buf[p] = (byte)v;
                return;
            }
            for (int p = 0; p < n; p++)
            {
                int v = r.Symbol(b.Tree, b.Sym, 0);
                if (v != 0 && r.Read(1) != 0) v = -v;
                b.Buf[p] = (byte)v;
            }
        }

        // Original: not exported: FUN_3001cef0 [HP3 0x3001cef0] (DC values, 16-bit; `signed`: the inter bundle)
        static void ReadDc(ref Bits r, Bundle b, bool signed)
        {
            if (b.Cur != b.End) return;
            int n = (int)r.Read(b.LenBits);
            if (n == 0) { b.Cur = 4; b.End = 0; return; }
            uint v;
            if (!signed) v = r.Read(11);
            else { v = r.Read(10); if ((short)v != 0 && r.Read(1) != 0) v = (uint)-(int)v; }
            int p = 0;
            void Put(uint x) { b.Buf[p++] = (byte)x; b.Buf[p++] = (byte)(x >> 8); }
            Put(v);
            b.Cur = 0; b.End = n * 2;
            for (int left = n - 1; left != 0;)
            {
                int g = left < 9 ? left : 8;
                int bs = (int)r.Read(4);
                if (bs == 0) for (int i = 0; i < g; i++) Put(v);
                else
                    for (int i = 0; i < g; i++)
                    {
                        uint dlt = r.Read(bs);
                        if ((short)dlt != 0 && r.Read(1) != 0) dlt = (uint)-(int)dlt;
                        v += dlt; Put(v);
                    }
                left -= g;
            }
        }

        // Original: not exported: FUN_3001c890 [HP3 0x3001c890] (run lengths)
        static void ReadRuns(ref Bits r, Bundle b)
        {
            if (!Refill(ref r, b, out int n)) return;
            if (r.Read(1) != 0) { byte v = (byte)r.Read(4); for (int p = 0; p < n; p++) b.Buf[p] = v; return; }
            for (int p = 0; p < n; p++) b.Buf[p] = (byte)r.Symbol(b.Tree, b.Sym, 0);
        }

        // scan position pair -> raster position pair of an 8x8 block: the fixed copies that end FUN_30020b80 [HP3
        // 0x3002136c..0x30021472] and FUN_300219a0 [HP3 0x300219a0]
        static readonly byte[] PairOrder =
        {
            0, 2, 4, 6, 1, 3, 5, 7, 12, 22, 8, 10, 13, 23, 9, 11, 14, 16, 24, 26, 15, 17, 25, 27, 18, 20, 28, 30, 19, 21, 29, 31,
        };

        readonly short[] _scan = new short[80], _blk = new short[64];
        readonly byte[] _list = new byte[192];
        readonly int[] _col = new int[64], _pix = new int[64];
        readonly byte[] _tmp = new byte[64 + 200];
        readonly sbyte[] _res = new sbyte[80];
        readonly byte[] _nz = new byte[80];

        // Original: not exported: FUN_30020b80 [HP3 0x30020b80] (DCT coefficients 1..63 into _blk; _blk[0] is the caller's DC)
        void ReadCoefficients(ref Bits r)
        {
            Array.Clear(_scan, 0, _scan.Length);
            int bits = (int)r.Read(4);
            const int Base = 96;
            int start = Base, end = Base + 6;
            _list[Base] = 0x10; _list[Base + 1] = 0x60; _list[Base + 2] = 0xb0; _list[Base + 3] = 7; _list[Base + 4] = 0xb; _list[Base + 5] = 0xf;
            // planes bits-1 .. 1 carry a value of `plane` low bits under the top bit; the last pass carries a sign only
            for (int pass = bits - 1; pass >= 0 && bits != 0; pass--)
            {
                int plane = pass; ushort top = (ushort)(pass == 0 ? 0 : 1 << pass);
                int p = start;
                while (p < end)
                {
                    byte e = _list[p];
                    if (e == 0 || r.Read(1) == 0) { p++; continue; }
                    int c = e >> 2;
                    switch (e & 3)
                    {
                        case 0: _list[p] = (byte)((e & 0xfc) + 0x11); break;
                        case 1:
                            _list[p] = (byte)((e & 0xfc) + 2);
                            if (end + 3 > _list.Length) throw new NotSupportedException("Bink coefficient list overflow (corrupt stream)");
                            _list[end] = (byte)((e & 0xfc) + 0x12); _list[end + 1] = (byte)((e & 0xfc) + 0x22); _list[end + 2] = (byte)((e & 0xfc) + 0x32);
                            end += 3;
                            continue;
                        case 2: _list[p] = 0; p++; break;
                        default:
                            _scan[c] = Coefficient(ref r, plane, top);
                            _list[p] = 0; p++;
                            continue;
                    }
                    for (int i = 0; i < 4; i++)
                    {
                        byte ci = (byte)(c + i);
                        if (r.Read(1) == 0) _scan[ci & 0x7f] = Coefficient(ref r, plane, top);
                        else
                        {
                            if (start == 0) throw new NotSupportedException("Bink coefficient list underflow (corrupt stream)");
                            _list[--start] = (byte)(ci * 4 + 3);
                        }
                    }
                }
            }
            _blk[1] = _scan[1];
            for (int k = 1; k < 32; k++) { _blk[2 * k] = _scan[2 * PairOrder[k]]; _blk[2 * k + 1] = _scan[2 * PairOrder[k] + 1]; }
        }

        static short Coefficient(ref Bits r, int plane, ushort top)
        {
            ushort v = plane == 0 ? (ushort)1 : (ushort)(r.Read(plane) | top);
            return (short)(r.Read(1) != 0 ? -v : v);
        }

        // Original: not exported: FUN_300214a0 [HP3 0x300214a0] (the residue block, scan order, into _res)
        void ReadResidue(ref Bits r, int masks)
        {
            Array.Clear(_res, 0, _res.Length);
            int b3 = (int)r.Read(3);
            sbyte mask = (sbyte)(1 << b3);
            const int Base = 96;
            int start = Base, end = Base + 4, nz = 0, events = 0;
            _list[Base] = 0x10; _list[Base + 1] = 0x60; _list[Base + 2] = 0xb0; _list[Base + 3] = 2;
            for (int planes = b3 + 1; planes != 0; planes--, mask >>= 1)
            {
                for (int i = 0; i < nz; i++)
                    if (r.Read(1) != 0)
                    {
                        sbyte t = _res[_nz[i]];
                        _res[_nz[i]] = (sbyte)(t + (t < 0 ? -mask : mask));
                        if (events == masks) return;
                        events++;
                    }
                int p = start;
                while (p < end)
                {
                    byte e = _list[p];
                    if (e == 0 || r.Read(1) == 0) { p++; continue; }
                    int c = e >> 2;
                    switch (e & 3)
                    {
                        case 0: _list[p] = (byte)((e & 0xfc) + 0x11); break;
                        case 1:
                            _list[p] = (byte)((e & 0xfc) + 2);
                            if (end + 3 > _list.Length) throw new NotSupportedException("Bink residue list overflow (corrupt stream)");
                            _list[end] = (byte)((e & 0xfc) + 0x12); _list[end + 1] = (byte)((e & 0xfc) + 0x22); _list[end + 2] = (byte)((e & 0xfc) + 0x32);
                            end += 3;
                            continue;
                        case 2: _list[p] = 0; p++; break;
                        default:
                            if (nz >= _nz.Length) throw new NotSupportedException("Bink residue: more than 80 coefficients (corrupt stream)");
                            _nz[nz++] = (byte)c;
                            _res[c] = (sbyte)(r.Read(1) != 0 ? -mask : mask);
                            if (events == masks) return;
                            _list[p] = 0; events++; p++;
                            continue;
                    }
                    for (int i = 0; i < 4; i++)
                    {
                        byte ci = (byte)(c + i);
                        if (r.Read(1) == 0)
                        {
                            if (nz >= _nz.Length || ci >= _res.Length) throw new NotSupportedException("Bink residue coefficient out of the block (corrupt stream)");
                            _nz[nz++] = ci;
                            _res[ci] = (sbyte)(r.Read(1) != 0 ? -mask : mask);
                            if (events == masks) return;
                            events++;
                        }
                        else
                        {
                            if (start == 0) throw new NotSupportedException("Bink residue list underflow (corrupt stream)");
                            _list[--start] = (byte)(ci * 4 + 3);
                        }
                    }
                }
            }
        }

        // The inverse DCT of _blk with quantiser table q[qo..]: _pix = (value + 0x7f) >> 8 per pixel, raster order.
        // Original: not exported: FUN_3001f3e0 [HP3 0x3001f3e0] (intra), FUN_3001fa90 [HP3 0x3001fa90] (intra, pixels
        // doubled), FUN_30020410 [HP3 0x30020410] (inter, added to the motion block): one transform, three stores.
        void Idct(int[] q, int qo)
        {
            unchecked
            {
                for (int i = 0; i < 8; i++)
                {
                    int a0 = _blk[i] * q[qo + i] >> 11;
                    if (_blk[i + 8] == 0 && _blk[i + 16] == 0 && _blk[i + 24] == 0 && _blk[i + 32] == 0 && _blk[i + 40] == 0 && _blk[i + 48] == 0 && _blk[i + 56] == 0)
                    {
                        for (int k = 0; k < 64; k += 8) _col[i + k] = a0;
                        continue;
                    }
                    int a4 = q[qo + i + 32] * _blk[i + 32] >> 11;
                    int e0 = a4 + a0, e1 = a0 - a4;
                    int a2 = q[qo + i + 16] * _blk[i + 16] >> 11, a6 = q[qo + i + 48] * _blk[i + 48] >> 11;
                    int s26 = a6 + a2;
                    int f0 = s26 + e0, f3 = e0 - s26;
                    int d26 = ((a2 - a6) * 0xb50 >> 11) - s26;
                    int f1 = d26 + e1, f2 = e1 - d26;
                    int a3 = q[qo + i + 24] * _blk[i + 24] >> 11, a5 = q[qo + i + 40] * _blk[i + 40] >> 11;
                    int s35 = a3 + a5;
                    int a7 = q[qo + i + 56] * _blk[i + 56] >> 11;
                    int d53 = a5 - a3;
                    int a1 = q[qo + i + 8] * _blk[i + 8] >> 11;
                    int s17 = a1 + a7, d17 = a1 - a7;
                    int g0 = s35 + s17;
                    int z = (d17 + d53) * 0xec8 >> 11;
                    int g1 = ((d53 * -0x14e8 >> 11) - g0) + z;
                    int g2 = ((s17 - s35) * 0xb50 >> 11) - g1;
                    int g3 = ((d17 * 0x8a9 >> 11) - z) + g2;
                    _col[i] = g0 + f0; _col[i + 56] = f0 - g0;
                    _col[i + 48] = f1 - g1; _col[i + 40] = f2 - g2;
                    _col[i + 16] = g2 + f2; _col[i + 8] = g1 + f1;
                    _col[i + 32] = g3 + f3; _col[i + 24] = f3 - g3;
                }
                for (int o = 0; o < 64; o += 8)
                {
                    int e0 = _col[o] + _col[o + 4], e1 = _col[o] - _col[o + 4];
                    int s26 = _col[o + 2] + _col[o + 6];
                    int d26 = ((_col[o + 2] - _col[o + 6]) * 0xb50 >> 11) - s26;
                    int f0 = s26 + e0, f3 = e0 - s26, f1 = d26 + e1, f2 = e1 - d26;
                    int s35 = _col[o + 3] + _col[o + 5], d53 = _col[o + 5] - _col[o + 3];
                    int s17 = _col[o + 1] + _col[o + 7], d17 = _col[o + 1] - _col[o + 7];
                    int g0 = s17 + s35;
                    int z = (d17 + d53) * 0xec8 >> 11;
                    int g1 = ((d53 * -0x14e8 >> 11) - g0) + z;
                    int g2 = ((s17 - s35) * 0xb50 >> 11) - g1;
                    int g3 = ((d17 * 0x8a9 >> 11) - z) + g2;
                    _pix[o] = g0 + 0x7f + f0 >> 8; _pix[o + 7] = f0 - g0 + 0x7f >> 8;
                    _pix[o + 6] = f1 - g1 + 0x7f >> 8; _pix[o + 2] = f2 + 0x7f + g2 >> 8;
                    _pix[o + 5] = f2 - g2 + 0x7f >> 8; _pix[o + 4] = g3 + 0x7f + f3 >> 8;
                    _pix[o + 1] = g1 + 0x7f + f1 >> 8; _pix[o + 3] = f3 - g3 + 0x7f >> 8;
                }
            }
        }

        static short S16(byte[] b, int p) => (short)(b[p] | b[p + 1] << 8);

        // Original: not exported: FUN_3001d2c0 [HP3 0x3001d2c0] (one plane; `kind` 1 = luma, 2 = chroma). Returns the
        // offset of the next unread 32-bit word (where the next plane starts).
        int DecodePlane(int data, byte[] cur, byte[] prev, int plane, int w8, int h8, int stride, int kind)
        {
            var r = new Bits { B = _f.B, Pos = data };
            int bw = w8 >> 3;
            var types = new Bundle { Buf = _bundleBuf[0], LenBits = LenBits(bw) };
            var sub = new Bundle { Buf = _bundleBuf[1], LenBits = LenBits(w8 >> 4) };
            var col = new Bundle { Buf = _bundleBuf[2], LenBits = LenBits(bw * 64) };
            var pat = new Bundle { Buf = _bundleBuf[3], LenBits = LenBits(bw * 8) };
            var xo = new Bundle { Buf = _bundleBuf[4], LenBits = LenBits(bw) };
            var yo = new Bundle { Buf = _bundleBuf[5], LenBits = LenBits(bw) };
            var dcI = new Bundle { Buf = _bundleBuf[6], LenBits = LenBits(bw) };
            var dcP = new Bundle { Buf = _bundleBuf[7], LenBits = LenBits(bw) };
            var run = new Bundle { Buf = _bundleBuf[8], LenBits = LenBits(bw * 48) };
            types.Tree = ReadTree(ref r, types.Sym, 0);
            sub.Tree = ReadTree(ref r, sub.Sym, 0);
            for (int i = 0; i < 16; i++) _colTree[i] = ReadTree(ref r, _colSym, i * 16);     // FUN_3001c030 [HP3 0x3001c030]
            col.Tree = ReadTree(ref r, col.Sym, 0); _colLast = 0;
            pat.Tree = ReadTree(ref r, pat.Sym, 0);
            xo.Tree = ReadTree(ref r, xo.Sym, 0);
            yo.Tree = ReadTree(ref r, yo.Sym, 0);
            run.Tree = ReadTree(ref r, run.Sym, 0);

            int maskRow = 0, maskStep = stride / (16 / kind);
            for (int y = 0; y < h8; y += 8)
            {
                ReadTypes(ref r, types); ReadTypes(ref r, sub); ReadColours(ref r, col); ReadPattern(ref r, pat);
                ReadMotion(ref r, xo); ReadMotion(ref r, yo); ReadDc(ref r, dcI, false); ReadDc(ref r, dcP, true); ReadRuns(ref r, run);
                int m = 0;
                for (int x = 0; x < w8; x += 8, m += kind)
                {
                    int d = plane + y * stride + x;
                    int type = types.Buf[types.Cur++];
                    if (type != 0) Mask[maskRow + (m >> 1)] = 1;
                    switch (type)
                    {
                        case 0:
                            if (!ReferenceEquals(cur, prev)) for (int j = 0; j < 8; j++) Buffer.BlockCopy(prev, d + j * stride, cur, d + j * stride, 8);
                            break;
                        case 1:
                            if ((y & 8) == 0) Scaled(ref r, sub.Buf[sub.Cur++], cur, d, stride, col, pat, dcI, run);
                            x += 8; m += kind; Mask[maskRow + (m >> 1)] = 1;
                            break;
                        case 2:
                            Motion(prev, d + (sbyte)xo.Buf[xo.Cur++] + (sbyte)yo.Buf[yo.Cur++] * stride, stride);
                            Store(cur, d, stride);
                            break;
                        case 3:
                            RunBlock(ref r, col, run);
                            Store(cur, d, stride);
                            break;
                        case 4:
                            {
                                Motion(prev, d + (sbyte)xo.Buf[xo.Cur++] + (sbyte)yo.Buf[yo.Cur++] * stride, stride);
                                ReadResidue(ref r, (int)r.Read(7));
                                for (int k = 0; k < 32; k++)
                                {
                                    _tmp[2 * k] = (byte)(_tmp[2 * k] + _res[2 * PairOrder[k]]);
                                    _tmp[2 * k + 1] = (byte)(_tmp[2 * k + 1] + _res[2 * PairOrder[k] + 1]);
                                }
                                Store(cur, d, stride);
                                break;
                            }
                        case 5:
                            _blk[0] = S16(dcI.Buf, dcI.Cur); dcI.Cur += 2;
                            ReadCoefficients(ref r);
                            Idct(T.IntraQuant, (int)r.Read(4) * 64);
                            for (int j = 0; j < 8; j++) for (int i = 0; i < 8; i++) cur[d + j * stride + i] = (byte)_pix[j * 8 + i];
                            break;
                        case 6:
                            {
                                byte c = col.Buf[col.Cur++];
                                for (int j = 0; j < 8; j++) for (int i = 0; i < 8; i++) cur[d + j * stride + i] = c;
                                break;
                            }
                        case 7:
                            Motion(prev, d + (sbyte)xo.Buf[xo.Cur++] + (sbyte)yo.Buf[yo.Cur++] * stride, stride);
                            _blk[0] = S16(dcP.Buf, dcP.Cur); dcP.Cur += 2;
                            ReadCoefficients(ref r);
                            Idct(T.InterQuant, (int)r.Read(4) * 64);
                            for (int j = 0; j < 8; j++) for (int i = 0; i < 8; i++) cur[d + j * stride + i] = (byte)(_pix[j * 8 + i] + _tmp[j * 8 + i]);
                            break;
                        case 8:
                            {
                                byte c0 = col.Buf[col.Cur++], c1 = col.Buf[col.Cur++];
                                for (int j = 0; j < 8; j++)
                                {
                                    int pb = pat.Buf[pat.Cur++];
                                    for (int i = 0; i < 8; i++) cur[d + j * stride + i] = (pb >> i & 1) != 0 ? c1 : c0;
                                }
                                break;
                            }
                        case 9:
                            for (int j = 0; j < 8; j++) Buffer.BlockCopy(col.Buf, col.Cur + j * 8, cur, d + j * stride, 8);
                            col.Cur += 64;
                            break;
                    }
                }
                if (kind != 1 || (y & 8) != 0) maskRow += maskStep;
            }
            return r.Pos;
        }

        // the 8x8 block of the previous frame at `s` into _tmp (the DLL reads it whole before it writes: types 2, 4, 7)
        void Motion(byte[] prev, int s, int stride)
        {
            if (s < 0 || s + 7 * stride + 8 > prev.Length)
                throw new NotSupportedException($"{_what}: motion block outside the frame buffer (the DLL reads foreign memory there)");
            for (int j = 0; j < 8; j++) Buffer.BlockCopy(prev, s + j * stride, _tmp, j * 8, 8);
        }

        void Store(byte[] cur, int d, int stride)
        {
            for (int j = 0; j < 8; j++) Buffer.BlockCopy(_tmp, j * 8, cur, d + j * stride, 8);
        }

        // block type 3 (and 16x16 sub-type 3): runs of colours along one of 16 scan orders, into _tmp
        void RunBlock(ref Bits r, Bundle col, Bundle run)
        {
            int scan = (int)r.Read(4) * 64, i = 0;
            do
            {
                bool same = r.Read(1) != 0;
                int n = run.Buf[run.Cur++] + 1;
                if (i + n > 64) throw new NotSupportedException($"{_what}: run block overruns its 64 pixels (corrupt stream)");
                if (!same) while (n-- != 0) _tmp[T.Scan[scan + i++]] = col.Buf[col.Cur++];
                else { byte c = col.Buf[col.Cur++]; while (n-- != 0) _tmp[T.Scan[scan + i++]] = c; }
            } while (i < 63);
            if (i == 63) _tmp[T.Scan[scan + 63]] = col.Buf[col.Cur++];
        }

        // block type 1: a 16x16 block coded as an 8x8 block with every pixel doubled (the switch at 0x3001d8xx)
        void Scaled(ref Bits r, int subType, byte[] cur, int d, int stride, Bundle col, Bundle pat, Bundle dcI, Bundle run)
        {
            switch (subType)
            {
                case 3: RunBlock(ref r, col, run); break;
                case 5:
                    _blk[0] = S16(dcI.Buf, dcI.Cur); dcI.Cur += 2;
                    ReadCoefficients(ref r);
                    Idct(T.IntraQuant, (int)r.Read(4) * 64);
                    for (int i = 0; i < 64; i++) _tmp[i] = (byte)_pix[i];
                    break;
                case 6: { byte c = col.Buf[col.Cur++]; for (int i = 0; i < 64; i++) _tmp[i] = c; break; }
                case 8:
                    {
                        byte c0 = col.Buf[col.Cur++], c1 = col.Buf[col.Cur++];
                        for (int j = 0; j < 8; j++)
                        {
                            int pb = pat.Buf[pat.Cur++];
                            for (int i = 0; i < 8; i++) _tmp[j * 8 + i] = (pb >> i & 1) != 0 ? c1 : c0;
                        }
                        break;
                    }
                case 9: Buffer.BlockCopy(col.Buf, col.Cur, _tmp, 0, 64); col.Cur += 64; break;
                default: return;                                               // no other case in the DLL's switch: nothing drawn
            }
            for (int j = 0; j < 16; j++)
                for (int i = 0; i < 16; i++) cur[d + j * stride + i] = _tmp[(j >> 1) * 8 + (i >> 1)];
        }
    }
}
