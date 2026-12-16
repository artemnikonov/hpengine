// HP3 (UE2) BSP lightmap texels: what FD3DTexture::Cache uploads for an FLightMapTexture (the composite of a model's
// FLightMaps) - each child FLightMap composed by FLightMap::GetTextureData from the level's stored light data: the zone
// ambient, then per static light of the lightmap its shadow bitmap smoothed (SmoothLightBitmap), the light's attenuation
// over the lightmap's texels (the light effect body), and the light's colour added (MergeLightMap). Ported from the HP3
// Engine.dll / D3DDrv.dll disassembly (decompile read alongside; it drops the arguments of the three helpers and the
// ambient's 0.5 scale). Core owns it: the texels are frame data (UE2FrameFile image of the EnableLighting lightmap).
// Not ported (each refuses loudly): light types other than LT_None / LT_Steady, light effects other than the default
// attenuation body, LE_Sunlight and the spot body (LE_Spotlight / LE_StaticSpot), the editor-only paths (dynamic lights of the lightmap, bLightChanged lights), the
// static DXT lightmap (FStaticLightMapTexture), and the GCache item's eviction (the port keeps the composed texels for
// as long as the original keeps its cache item valid, without memory pressure).
// Precision: the bodies run x87 at 53 bits (FPCW 0x027F, stage_probe.md); double arithmetic with the float stores where
// the original stores. The texels are presentation-only numbers (CLAUDE.md §1 tolerance).
using System;
using System.Runtime.CompilerServices;
using HP1.Core;

namespace HP1.UEScript.Render
{
    // What the lightmap composition reads of the running level.
    public sealed class UE2LightMapLevel
    {
        public Func<int, UEObject> Object;     // a map object by its package index (light actors, zone actors); null: none
        public UEObject LevelInfo;              // Level->Actors(0): the ambient of zone 0 / no zone actor
        public Func<UEObject, UE2DynamicLight> Light;   // AActor::GetLightRenderData of the running level (UE2LevelRender)
    }

    public static class UE2LightMaps
    {
        public const int TextureSize = 0x200;  // FLightMapTexture::GetWidth / GetHeight [HP3 0x103020a4 / 0x10307095]

        // The FLightMapTexture [index] of the model as the device holds it: 512 x 512 A8R8G8B8, one mip; each child FLightMap
        // composed at its offset (+0x14, +0x18). Texels no child covers keep what CreateTexture gave: zero here (D3D8 does
        // not define them; the lightmap UVs of the BSP vertices address the children's texels only).
        // Original: D3DDrv.dll not exported: FUN_100248b0 [HP3 0x100248b0] (FD3DTexture::Cache, the composite path 0x10024e22..:
        // the children's GetTextureData into the locked texture at GetChild's offsets, non-editor: every child each upload)
        // Original: Engine.dll ?GetChild@FLightMapTexture@@UAEPAVFTexture@@HPAH0@Z [HP3 thunk 0x10302b8a]
        public static UE2TextureImage Texture(UE2Model model, int index, UE2LightMapLevel level)
        {
            FLightMapTexture t = model.LightMapTextures[index];
            var px = new byte[TextureSize * TextureSize * 4];
            foreach (int child in t.Ints08)
            {
                FLightMap lm = model.LightMaps[child];
                if (lm.Index14 < 0 || lm.Index18 < 0 || lm.Index14 + lm.Index1C > TextureSize || lm.Index18 + lm.Index20 > TextureSize)
                    throw new InvalidOperationException($"lightmap {child}: {lm.Index1C}x{lm.Index20} at {lm.Index14},{lm.Index18} outside the {TextureSize} texture (the original writes past the locked rect)");
                uint[] texels = GetTextureData(model, child, level);
                for (int y = 0; y < lm.Index20; y++)
                    Buffer.BlockCopy(texels, y * lm.Index1C * 4, px, ((lm.Index18 + y) * TextureSize + lm.Index14) * 4, lm.Index1C * 4);
            }
            return new UE2TextureImage { D3DFormat = UE2TextureData.D3DFMT_A8R8G8B8, Width = TextureSize, Height = TextureSize, Mips = new[] { px } };
        }

        // The GCache item of a lightmap [cache id (model index << 32) + ((lightmap * 256 + zone) * 256 + 0x18)]: the composed
        // texels (+0x00), SizeX / SizeY / light count (+0x08..+0x10) and per light "composed" (+0x04).
        sealed class Item { public int SizeX, SizeY, NumLights; public uint[] Texels; public int[] Lit; }
        static readonly ConditionalWeakTable<FLightMap, Item> Cache = new();

        // FLightMap::GetTextureData outside the editor: the cache item is reused when its sizes match; the texels are
        // composed again when the item is new or a light's "composed" flag is 0 (a light without an actor or with bDeleteMe
        // is never composed, so such a lightmap composes on every call). Dynamic lights (+0x98) are composed in the editor
        // only (GIsEditor), as are lights with bLightChanged.
        // Original: Engine.dll ?GetTextureData@FLightMap@@UAEXHPAXHW4ETextureFormat@@H@Z [HP3 0x104ae4c0] (thunk 0x1030c482)
        public static uint[] GetTextureData(UE2Model model, int index, UE2LightMapLevel level)
        {
            FLightMap lm = model.LightMaps[index];
            int n = lm.Lights8C.Length;
            if (!Cache.TryGetValue(lm, out Item c) || c.SizeX != lm.Index1C || c.SizeY != lm.Index20 || c.NumLights != n)
            {
                c = new Item { SizeX = lm.Index1C, SizeY = lm.Index20, NumLights = n, Texels = new uint[lm.Index1C * lm.Index20], Lit = new int[n] };
                Cache.AddOrUpdate(lm, c);
                Compose(model, lm, c, level);
                return c.Texels;
            }
            for (int i = 0; i < n; i++)
                if (c.Lit[i] == 0) { Compose(model, lm, c, level); break; }
            return c.Texels;
        }

        static void Compose(UE2Model model, FLightMap lm, Item c, UE2LightMapLevel level)
        {
            // 0x104ae678: the zone actor of FZoneProperties[lm +0x10] (Actors(0) when none), its AmbientHue (+0x431),
            // AmbientSaturation (+0x432), AmbientBrightness (+0x430) -> FGetHSV * 0.5 -> FColor, every texel.
            int za = lm.Index10 >= 0 && lm.Index10 < model.Zones.Length ? model.Zones[lm.Index10].ZoneActor : 0;
            UEObject zone = (za != 0 ? level.Object(za) : null) ?? level.LevelInfo ?? throw new InvalidOperationException("lightmap: no zone actor and no LevelInfo");
            var amb = FGetHSV(UEValue.AsByte(zone.GetProp("AmbientHue")), UEValue.AsByte(zone.GetProp("AmbientSaturation")), UEValue.AsByte(zone.GetProp("AmbientBrightness")));
            uint ambient = FColor(amb.X * 0.5f, amb.Y * 0.5f, amb.Z * 0.5f, amb.W * 0.5f);
            Array.Fill(c.Texels, ambient);
            FBspSurf surf = model.Surfs[lm.Index0C];
            for (int i = 0; i < lm.Lights8C.Length; i++)
            {
                FLightMapLight e = lm.Lights8C[i];
                UEObject a = e.Object00 == 0 ? null : level.Object(e.Object00);
                if (a is null || a.Destroyed || UEValue.ToBool(a.GetProp("bDeleteMe"))) { c.Lit[i] = 0; continue; }
                UE2SmLight light = level.Light(a).Sm;
                byte[] bits = SmoothLightBitmap(e, e.Int18, e.Int1C, e.Int20, e.Int24);
                byte[] lit = ApplyLight(bits, surf, lm, e, e.Int18, e.Int1C, e.Int20, e.Int24, light, a);
                MergeLightMap(lit, e.Int18, e.Int1C, e.Int20, e.Int24, light, c.Texels, lm.Index1C);
                c.Lit[i] = 1;
            }
        }

        const double C_1over255 = 0.003921568859368563;   // [HP3 0x106521b8] float 1/255

        // FGetHSV: brightness b = V * (1.4/255); b = b / (sqrt(b) + 0.01) * 0.7 clamped to [0, 1]; the hue's base colour
        // in thirds of 85 (the last third over 84); + S / 255 * (1 - base); * b; W 1.
        // Original: Engine.dll ?FGetHSV@@YA?AVFPlane@@EEE@Z [HP3 0x10538af0] (thunk 0x1030d4b8)
        public static (float X, float Y, float Z, float W) FGetHSV(byte h, byte s, byte v)
        {
            double x = v * (double)0.0054901959374547005f;                           // [0x1067d4c4]
            double b = x / (Math.Sqrt(x) + 0.009999999776482582) * 0.699999988079071; // [0x1067d4b8] [0x1067d4a8]
            if (b < 0) b = 0; else if (!(b < 1.0)) b = 1.0;
            const double k85 = 0.0117647061124444, k84 = 0.011904762126505375;       // [0x106760fc] [0x106760f8]
            float r, g, bl;
            if (h < 0x56) { r = (float)((85 - h) * k85); g = (float)(h * k85); bl = 0; }
            else if (h < 0xab) { r = 0; g = (float)((170 - h) * k85); bl = (float)((h - 85) * k85); }
            else { r = (float)((h - 170) * k85); g = 0; bl = (float)((255 - h) * k84); }
            float sat = (float)(s * C_1over255);
            float rr = (float)((float)((1.0 - r) * sat) + r);
            float gg = (float)((1.0 - g) * sat + g);
            double bb = (float)(1.0 - bl) * (double)sat + bl;
            return ((float)(rr * b), (float)(gg * b), (float)(bb * b), 1f);
        }

        // FColor(FPlane): each channel clamp(appFloor(c * 255), 0, 255); memory B, G, R, A (the dword returned).
        // Original: Engine.dll ??0FColor@@QAE@ABVFPlane@@@Z [HP3 0x10347870] (thunk 0x10305664)
        public static uint FColor(float x, float y, float z, float w)
        {
            static uint C(float f) { int i = AppFloor((float)(f * 255.0)); return (uint)(i < 0 ? 0 : i >= 255 ? 255 : i); }
            return C(z) | C(y) << 8 | C(x) << 16 | C(w) << 24;
        }

        // Core ?appFloor@@YAHM@Z / ?appRound@@YAHM@Z [HP3 Core 0x10118c70 / 0x10118cb0]: floor((double)f [+ 0.5]) through _ftol.
        static int AppFloor(float f) => Ftol(Math.Floor((double)f));
        static int AppRound(float f) => Ftol(Math.Floor((double)f + 0.5));
        // _ftol2 [HP3 Engine 0x105f8858]: truncation to 64 bits, eax = the low dword (0x80000000 for NaN / out of range).
        static int Ftol(double d) => d is >= -9.2e18 and <= 9.2e18 ? unchecked((int)(long)d) : int.MinValue;

        // The attenuation table [HP3 Engine 0x10938400], 4096 floats: D = sqrt((i + 1) / 4096), (2D^3 - 3D^2 + 1) / D.
        // Original: not exported: FUN_104aabf0 [HP3 0x104aabf0] (the static object's constructor, called from the
        // initializer 0x106480f0; thunk 0x1030c5ef), first loop
        static readonly float[] Attenuation = BuildAttenuation();
        static float[] BuildAttenuation()
        {
            var t = new float[0x1000];
            for (int i = 0; i < t.Length; i++)
            {
                double d = Math.Sqrt((i + 1) * 0.000244140625), d2 = d * d, d3 = d2 * d;
                t[i] = (float)((d3 + d3 - d2 * 3.0 + 1.0) / d);
            }
            return t;
        }

        // The smoothing table [HP3 Engine 0x1093c400 = the same object +0x4000], 128 x 4 dwords: for a 7-bit pattern and
        // kernel row r, byte j = sum over the pattern's bits j+1..j+3 of the 3x3 kernel {24,40,24 / 40,64,40 / 24,40,24}
        // row r, * 255 / 320 (rows 0..2; row 3 is zero).
        // Original: not exported: FUN_104aabf0 [HP3 0x104aabf0] (third loop, 0x104aad14..0x104aaf42)
        static readonly uint[] Smooth = BuildSmooth();
        static uint[] BuildSmooth()
        {
            int[,] k = { { 0, 24, 40, 24, 0, 0, 0, 0 }, { 0, 40, 64, 40, 0, 0, 0, 0 }, { 0, 24, 40, 24, 0, 0, 0, 0 }, { 0, 0, 0, 0, 0, 0, 0, 0 } };
            const int total = 320;
            var t = new uint[128 * 4];
            for (int p = 0; p < 128; p++)
                for (int r = 0; r < 4; r++)
                    for (int j = 0; j < 4; j++)
                    {
                        int s = 0;
                        for (int d = 0; d < 8; d++) if ((p & (1 << (d + j))) != 0) s += k[r, d];
                        t[p * 4 + r] += (uint)(s * 255 / total) << (8 * j);
                    }
            return t;
        }

        // The light's shadow bitmap (1 bit per texel, rows of +0x30 bytes, +0x14 rows) smoothed into one byte per texel
        // through the 3x3 kernel, edges clamped; a light without an entry or of one row: all 0xff.
        // Original: not exported: FUN_104ab340 [HP3 0x104ab340] ("SmoothLightBitmap"; thunk 0x10303314)
        public static byte[] SmoothLightBitmap(FLightMapLight e, int minX, int minY, int maxX, int maxY)
        {
            if (e is null || maxY == minY)
            {
                var full = new byte[(maxX - minX + 1) * (maxY - minY + 1)];
                Array.Fill(full, (byte)0xff);
                return full;
            }
            int rowBytes = e.Int30, rows = e.Int14, rowInts = rowBytes * 2;
            var o = new uint[rows * rowInts];
            int top = 0, mid = 0, bot = rowInts, src = 0;
            for (int y = 0; y < rows; y++)
            {
                int s = src;
                uint bits = (uint)Bit(e, s++) << 10;
                if ((bits & 0x400) != 0) bits |= 0x300;
                for (int x = 0; x < rowBytes; x++)
                {
                    bits >>= 8;
                    uint next = x < rowBytes - 1 ? (uint)Bit(e, s++) << 10 : (bits & 0x200) != 0 ? 0xc00u : 0;
                    bits += next;
                    uint p = (bits & 0x7f) * 4;
                    o[top] += Smooth[p]; o[mid] += Smooth[p + 1]; o[bot] += Smooth[p + 2];
                    p = ((bits >> 4) & 0x7f) * 4;
                    o[top + 1] += Smooth[p]; o[mid + 1] += Smooth[p + 1]; o[bot + 1] += Smooth[p + 2];
                    top += 2; mid += 2; bot += 2;
                }
                src += rowBytes;
                if (y == 0) top -= rowInts;
                if (y == rows - 2) bot -= rowInts;
            }
            var b = new byte[o.Length * 4];
            Buffer.BlockCopy(o, 0, b, 0, b.Length);
            return b;
        }
        static byte Bit(FLightMapLight e, int i) => i < e.Bytes04.Length ? e.Bytes04[i] : throw new InvalidOperationException($"light bitmap read {i} past its {e.Bytes04.Length} bytes");

        // The light's attenuation over the rect [minX..maxX] x [minY..maxY] of the lightmap, one byte per texel (rows of the
        // rect's width), from the smoothed bitmap (rows of +0x30 * 8 bytes). LE_Sunlight: bitmap * max(-(dir . N), 0) (abs
        // for PF 0x100 surfaces) over SizeX x SizeY. 0xc / 8: Spot. Other effects (none of 4, 0x12, 5, 6, 9, 0xa, 0x11, 0x10,
        // 0xd, 0x14, 0xe): the distance D from the light to the texel centre walked by forward differences in fixed point,
        // byte = bitmap * table[|D|^2 / r^2 * 4093] * |plane distance / r| rounded through + 2^23 (the low byte kept).
        // Original: not exported: FUN_104ab5f0 [HP3 0x104ab5f0] (thunk 0x1030c856)
        public static byte[] ApplyLight(byte[] bits, FBspSurf surf, FLightMap lm, FLightMapLight e, int minX, int minY, int maxX, int maxY, UE2SmLight light, UEObject actor)
        {
            int w = maxX - minX + 1, h = maxY - minY + 1;
            var o = new byte[w * h];
            int stride = e is null ? w : e.Int30 << 3;
            int src = 0, dst = 0;
            FPlane n = surf.Plane;
            if (light.LightEffect == 0x13)
            {
                // 0x104ab703: -dz*Nz.. in the order ((-dy*Ny + -dz*Nz) + -dx*Nx)
                double dot = (double)-light.Direction.y * n.Y + (double)-light.Direction.z * n.Z + (double)-light.Direction.x * n.X;
                float f = (float)((surf.PolyFlags & 0x100) != 0 ? Math.Abs(dot) : dot > 0 ? dot : 0);
                for (int y = 0; y < lm.Index20; y++)
                {
                    for (int x = 0; x < lm.Index1C; x++) o[dst++] = (byte)AppFloor((float)(bits[src++] * (double)f));
                    dst += w - lm.Index1C; src += stride - lm.Index1C;
                }
                return o;
            }
            if (light.LightEffect is 4 or 0x12 or 5 or 6 or 9 or 0xa or 0x11 or 0x10 or 0xd or 0x14 or 0xe)
                throw new NotSupportedException($"light effect 0x{light.LightEffect:x} (0x104ab8ff..0x104acd5b) is not ported");

            // 0x104ab7fc: 1 / max(radius, 1); (1/r)^2 * 4093
            double rc = 1.0 < light.Radius ? light.Radius : 1.0, inv = 1.0 / rc;
            float k60 = (float)(inv * inv * 4093.0);
            // 0x104ab86f: the light-to-texel vector at the rect's first texel centre
            double fy = minY + 0.5, fx = minX + 0.5;
            float t74 = (float)(fy * lm.Vector80.z), t28 = (float)(fy * lm.Vector80.y), t40 = (float)(fy * lm.Vector80.x);
            double z = (double)lm.Vector68.z - light.Position.z + fx * lm.Vector74.z;
            float t4c = (float)(fx * lm.Vector74.y), t5c = (float)(fx * lm.Vector74.x);
            float py = (float)((double)lm.Vector68.y - light.Position.y), px = (float)((double)lm.Vector68.x - light.Position.x);
            py = (float)((double)py + t4c); px = (float)((double)px + t5c);
            z += t74;
            float X = (float)((double)px + t40), Y = (float)((double)py + t28), Z = (float)z;
            // 0x104acd60: |plane distance / radius|
            double dd = ((double)light.Position.x - lm.Vector68.x) * n.X + (((double)light.Position.y - lm.Vector68.y) * n.Y + ((double)light.Position.z - lm.Vector68.z) * n.Z);
            float pd = Math.Abs((float)(dd / light.Radius));
            if (light.LightEffect is 0xc or 8) return Spot(bits, lm, stride, minX, minY, maxX, maxY, light, actor, k60, pd, X, Y, Z);
            float k = k60 * 4096f;
            UEVector u = lm.Vector74, v = lm.Vector80;
            float R(double s) => AppRound((float)(s * k));
            float a44 = R((double)X * X + (double)Y * Y + (double)Z * Z);
            float a74 = R((double)Z * u.z + (double)Y * u.y + (double)X * u.x);
            float a4c = R((double)Z * v.z + (double)Y * v.y + (double)X * v.x);
            float a24 = R((double)u.z * u.z + (double)u.y * u.y + (double)u.x * u.x);
            float a28 = R((double)v.z * v.z + (double)v.y * v.y + (double)v.x * v.x);
            int uv = AppRound((float)(((double)v.z * u.z + (double)v.y * u.y + (double)v.x * u.x) * k));
            int g88 = Ftol(a44), g84 = Ftol((double)a4c + a4c + a28), g80 = Ftol((double)a28 + a28);
            int g7c = Ftol((double)a74 + a74 + a24), g78 = Ftol((double)uv + uv), g74 = Ftol((double)a24 + a24);
            unchecked
            {
                for (int y = minY; y <= maxY; y++)
                {
                    int e70 = g88, e6c = g7c;
                    for (int x = minX; x <= maxX; x++)
                    {
                        byte b = bits[src];
                        if (b != 0 && (uint)e70 < 0x1000000u)
                            o[dst] = (byte)BitConverter.SingleToInt32Bits((float)((double)b * Attenuation[(uint)e70 >> 12] * pd + 8388608.0));
                        src++; dst++;
                        e70 += e6c; e6c += g74;
                    }
                    g88 += g84; g84 += g80; g7c += g78;
                    src += stride - w;
                }
            }
            return o;
        }

        // LE_Spotlight (0xc) and LE_StaticSpot (8), one body: the cone around the light actor's view direction
        // (GetViewRotation().Vector()), Sine = 1 - LightCone / 256; per texel of the rect, with D the light-to-texel vector
        // walked by float steps (Vector74 per texel, back by width * Vector74 and on by Vector80 per row): index =
        // appRound(|D|^2 * (1/r)^2 * 4093), and when the bitmap byte is set, index < 0x1000, V = D . View > 0 and
        // |D|^2 * Sine^2 < V^2: byte = appFloor(bitmap * table[index] * (V * InvSqrt(|D|^2) * RSine - Sine * RSine)^2 * |plane
        // distance / r|), else 0.
        // Original: not exported: FUN_104ab5f0 [HP3 0x104ab5f0] (the 0xc / 8 branch 0x104ac92f -> 0x104ad03c..0x104ad228)
        // Original: Engine.dll ?GetViewRotation@AActor@@QAE?AVFRotator@@XZ [HP3 0x1033b6b0] (thunk 0x10308a94)
        // Original: Core.dll ?SizeSquared@FVector@@QBEMXZ [HP3 Core 0x101041c0]
        static byte[] Spot(byte[] bits, FLightMap lm, int stride, int minX, int minY, int maxX, int maxY, UE2SmLight light, UEObject actor,
            float k60, float pd, float X, float Y, float Z)
        {
            int w = maxX - minX + 1;
            var o = new byte[w * (maxY - minY + 1)];
            // GetViewRotation: a Pawn with a Controller (+0x3f8) looks along the Controller's Rotation (+0x15c), else its own
            UEObject va = UEHp3View.IsA(actor, "Pawn") && actor.GetProp("Controller") is UEObject ctl ? ctl : actor;
            UEVector view = UE2Math.Div(UE2Math.Unit, UEValue.AsRotator(va.GetProp("Rotation"))).X;   // Core ?Vector@FRotator [HP3 0x10107830]
            float vx = view.x, vy = view.y, vz = view.z;
            // 0x104ad062: LightCone (+0x40) * (1/256); Sine stays in the register
            double sine = 1.0 - UEValue.AsByte(actor.GetProp("LightCone")) * 0.00390625;
            double rsine = 1.0 / (1.0 - sine);
            float rsineF = (float)rsine, sineRsine = (float)(rsine * sine), sineSq = (float)(sine * sine);
            UEVector u = lm.Vector74, v = lm.Vector80;
            int src = 0, dst = 0;
            for (int y = minY; y <= maxY; y++)
            {
                for (int x = minX; x <= maxX; x++)
                {
                    double sz = ((double)X * X + (double)Y * Y) + (double)Z * Z;          // SizeSquared, unrounded
                    int idx = AppRound((float)(sz * k60));
                    byte b = bits[src];
                    if (b != 0 && (uint)idx < 0x1000u)
                    {
                        float size = (float)sz;                                           // [ebp-0x28], recomputed inline: same order
                        double dot = ((double)Z * vz + (double)vy * Y) + (double)X * vx;
                        float dotF = (float)dot;
                        if (dot > 0.0 && (double)size * sineSq < (double)dotF * dotF)
                        {
                            double s = (double)InvSqrt(size) * dotF * rsineF - sineRsine;
                            o[dst] = unchecked((byte)AppFloor((float)((double)b * Attenuation[idx] * (s * s) * pd)));
                        }
                    }
                    src++; dst++;
                    X = (float)((double)X + u.x); Y = (float)((double)Y + u.y); Z = (float)((double)Z + u.z);
                }
                // 0x104ad1b8: back by width * Vector74 (x unrounded, y and z through a float), on by Vector80
                double wd = w;
                float ny = (float)((double)Y - (float)(wd * u.y) + v.y);
                float zr = (float)((double)Z - (float)(wd * u.z));
                X = (float)((double)X - wd * u.x + v.x); Y = ny; Z = (float)((double)zr + v.z);
                src += stride - w;
            }
            return o;
        }

        // The table inverse square root: (float)(mantissa table[(bits >> 13) & 0x3ff] * exponent table[bits >> 23]).
        // Original: not exported: FUN_104aa160 [HP3 0x104aa160] (thunk 0x1030c22a)
        static float InvSqrt(float f)
        {
            uint bitsF = (uint)BitConverter.SingleToInt32Bits(f);
            return (float)((double)InvSqrtMantissa[(bitsF >> 13) & 0x3ff] * InvSqrtExponent[bitsF >> 23]);
        }
        // The tables FUN_104aabf0 fills through FUN_104aaa90 (0x10935400 mantissas, 0x10933c00 exponents, power -0.5): exponent
        // entry i = pow(|float with bits i << 23|, -0.5) for i < 0x200, mantissa entry j = pow(float bits 0x3f800000 + j * 0x2000,
        // -0.5) for j < 0x400; each stored as a float, NaN -> 0.
        // Original: not exported: FUN_104aaa90 [HP3 0x104aaa90] (called through its thunk from FUN_104aabf0 with
        // (0x10935400, 0x10933c00, -0.5f)); appPow is Core.dll's import [Engine IAT 0x10965ac8]
        static readonly float[] InvSqrtExponent = PowTable(0x200, i => i << 23);
        static readonly float[] InvSqrtMantissa = PowTable(0x400, j => 0x3f800000 + (j << 13));
        static float[] PowTable(int n, Func<int, int> bitsOf)
        {
            var t = new float[n];
            for (int i = 0; i < n; i++)
            {
                double p = Math.Pow(Math.Abs((double)BitConverter.Int32BitsToSingle(bitsOf(i))), -0.5);
                t[i] = double.IsNaN(p) ? 0f : (float)p;
            }
            return t;
        }

        // The light's colour added to the texels of its rect: per channel a 256-entry ramp i * colour in fixed point (shift
        // 32 - appCeilLogTwo(colour * 256), saturated at 255; alpha 0xff), FColor::operator+= (per byte, saturating).
        // Original: not exported: FUN_104ab080 [HP3 0x104ab080] ("MergeLightMap"; thunk 0x1030bf32)
        // Original: Core.dll ?appCeilLogTwo@@YAEK@Z [HP3 Core 0x101347b0]
        // Original: Engine.dll ??YFColor@@QAEXV0@@Z [HP3 0x1031bf00] (thunk 0x10308d9b)
        public static void MergeLightMap(byte[] lit, int minX, int minY, int maxX, int maxY, UE2SmLight light, uint[] texels, int sizeX)
        {
            static int Shift(float c) => 32 - CeilLogTwo(unchecked((uint)Ftol(c * 256.0)));
            int sr = Shift(light.R), sg = Shift(light.G), sb = Shift(light.B);
            static uint Step(int shift, float c) => unchecked((uint)AppFloor((float)((double)(1 << (shift & 31)) * c)));
            uint dr = Step(sr, light.R), dg = Step(sg, light.G), db = Step(sb, light.B);
            var ramp = new uint[256];
            uint ar = 0, ag = 0, ab = 0;
            unchecked
            {
                for (int i = 0; i < 256; i++)
                {
                    uint r = Math.Min(ar >> (sr & 31), 255u), g = Math.Min(ag >> (sg & 31), 255u), b = Math.Min(ab >> (sb & 31), 255u);
                    ramp[i] = b | g << 8 | r << 16 | 0xff000000u;
                    ar += dr; ag += dg; ab += db;
                }
            }
            int w = maxX - minX + 1;
            for (int y = minY; y <= maxY; y++)
                for (int x = minX; x <= maxX; x++)
                {
                    uint a = texels[y * sizeX + x], b = ramp[lit[(y - minY) * w + (x - minX)]], s = 0;
                    for (int c = 0; c < 32; c += 8) s |= Math.Min(((a >> c) & 0xff) + ((b >> c) & 0xff), 255u) << c;
                    texels[y * sizeX + x] = s;
                }
        }

        // appCeilLogTwo: 0 for 0, else the bit length of n - 1 (the 257-entry table appInit fills [HP3 Core 0x10138ecf]).
        static int CeilLogTwo(uint n) => n == 0 ? 0 : 32 - System.Numerics.BitOperations.LeadingZeroCount(n - 1);
    }
}
