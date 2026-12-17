// Water kernel of UWaterTexture::CalculateWater (Fire.dll FUN_1050ee60 -> 0x10516550 for
// even WaterParity, 0x10516dc0 for odd; Fire.dll.c:2556-2568). The shipped kernel is
// self-modifying assembly the decompiler cannot read; the closed form below was
// derived by sensitivity probing (which input affects which output, table indices
// with identity RT/WT) and checked byte-for-byte against the real body under unicorn
// (random
// fields and tables, sizes 8..256, both parities; plus a full WetTexture tick).
//
// src — two W/2 × H fields interleaved by rows. p = parity & 1:
// * the field of rows with parity p is updated (in place; only rows of the other
//   parity and the cell itself are read):
//     new = WT[0x200 + n(y-1,x0) + n(y-1,x1) + n(y+1,x0) + n(y+1,x1) − 2·old],
//     x0 = x − 1 + p, x1 = x0 + 1 (rows and columns wrap);
// * the W × H mip is built from the field that is NOT updated (rows r of parity 1 − p):
//     h_k = S(r, k+1) − S(r, k−1)                         -> mip row r − 1,
//     h_k = (S(r,k+1) − S(r,k−1) + S(r+2,k+1) − S(r+2,k−1)) >> 1  -> mip row r,
//   in the row pixel (2k + 2 − p) = RT[0x200 + 2·h_k], the next = RT[0x200 + h_k + h_{k+1}]
//   (pixel columns wrap by W). The >> 1 shift is arithmetic (sar).
namespace HP1.UEScript
{
    public static class WaterKernel
    {
        // mip — W×H (output: refraction table indices), src — SourceFields W/2×H,
        // rt — RenderTable (0x404), wt — WaterTable (0x600), parity — WaterParity.
        public static void Calculate(byte[] mip, byte[] src, byte[] rt, byte[] wt, int w, int h, int parity)
        {
            int w2 = w >> 1, p = parity & 1, wm = w - 1;
            // HP3 Fire.dll's CalculateWater [HP3 Fire ?CalculateWater@UWaterTexture@@QAEXXZ] is compiled C (unrolled, not
            // HP1's self-modifying code); the field step and the single row are HP1's, the pair row is not halved first:
            //   d_k = S(r,k+1) - S(r,k-1) + S(r+2,k+1) - S(r+2,k-1); pixel (2k+2-p) = RT[0x200 + d_k],
            //   the next = RT[0x200 + (d_k + d_{k+1}) / 2] (a signed C division: toward zero)
            // (read from its decompile; checked against the real body under unicorn on random fields and tables, 256 x 256,
            // both parities, 3 seeds; tools/hp3/proctex_judge.py judges it inside the shipped ticks)
            bool hp3 = UEGameProfile.Current.Game == UEEdition.Game.HP3;
            System.Span<int> hs = w2 <= 512 ? stackalloc int[w2] : new int[w2];
            System.Span<int> hp = w2 <= 512 ? stackalloc int[w2] : new int[w2];
            for (int r = 1 - p; r < h; r += 2)
            {
                int a = r * w2, b = ((r + 2) % h) * w2;
                // the neighbour columns wrap by a compare, not a division: k + 1 <= w2 and k - 1 >= -1 (the same index as % w2)
                for (int k = 0; k < w2; k++)
                {
                    int kn = k + 1 == w2 ? 0 : k + 1, kp = k == 0 ? w2 - 1 : k - 1;
                    hs[k] = src[a + kn] - src[a + kp];
                    hp[k] = hp3 ? hs[k] + src[b + kn] - src[b + kp] : (hs[k] + src[b + kn] - src[b + kp]) >> 1;
                }
                int single = ((r - 1 + h) % h) * w, pair = r * w;
                for (int k = 0; k < w2; k++)
                {
                    int kn = k + 1 == w2 ? 0 : k + 1, x = (2 * k + 2 - p) & wm, x1 = (x + 1) & wm;
                    mip[single + x] = rt[0x200 + 2 * hs[k]]; mip[single + x1] = rt[0x200 + hs[k] + hs[kn]];
                    if (hp3) { mip[pair + x] = rt[0x200 + hp[k]]; mip[pair + x1] = rt[0x200 + (hp[k] + hp[kn]) / 2]; }
                    else { mip[pair + x] = rt[0x200 + 2 * hp[k]]; mip[pair + x1] = rt[0x200 + hp[k] + hp[kn]]; }
                }
            }
            for (int y = p; y < h; y += 2)
            {
                int c = y * w2, u = ((y - 1 + h) % h) * w2, d = ((y + 1) % h) * w2;
                for (int x = 0; x < w2; x++)
                {
                    // x - 1 + p is in [-1, w2] (p is 0 or 1): one compare wraps it, as % w2 did
                    int x0 = x - 1 + p, x1;
                    if (x0 < 0) x0 += w2; else if (x0 >= w2) x0 -= w2;
                    x1 = x0 + 1 == w2 ? 0 : x0 + 1;
                    src[c + x] = wt[0x200 + src[u + x0] + src[u + x1] + src[d + x0] + src[d + x1] - 2 * src[c + x]];
                }
            }
        }
    }
}
