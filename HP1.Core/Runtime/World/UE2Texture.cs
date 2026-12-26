// HP3 (UE2, package 129) native data of UTexture and UPalette: what the class's Serialize body reads after the object's
// tags (both have a script class: Engine.Texture, Engine.Palette). Ported from the HP3 Engine.dll bodies named above each
// reader; offsets noted (+0x..). Names: Mips and Colors are the script classes' native variables; FMipmap is an exported
// symbol and its members keep the HP1 port's UE1 names (same members, same serialization order).
// The mip bytes are in the texture's Format (a tagged property: P8, RGBA8, DXT1/3/5, G16 in the shipped data); the body
// reads them as bytes whatever the format.
// LAZY: each mip's bytes are a TLazyArray<BYTE>. In the game every mip is attached lazily (FUN_1053cae0 sets GLazyLoad = 1
// for a mip unless GUglyHackFlags bit 0x20 is set, and no shipped binary sets it); the port reads the bytes at load.
// Every other material class (Shader, Combiner, FinalBlend, TexPanner, MaterialSwitch, MaterialSequence, ...) has no
// native data: UMaterial::Serialize [HP3 0x104415b0] and UMaterialSequence::Serialize [HP3 0x10442c10] only call
// UObject::Serialize on load. Not ported: Fire.dll's textures (UFireTexture::Serialize; WetTexture / IceTexture are
// bParametric).
// Judge: tools/hp3/assets_judge.py (the real bodies under unicorn over every shipped Texture, Cubemap, Palette and Font).
using System;
using System.IO;
using HP1.UEScript;

namespace HP1.Core
{
    // FMipmap, 0x28 bytes: USize +4, VSize +8, UBits +0xc, VBits +0xd, TLazyArray<BYTE> +0x10
    public sealed class FMipmap { public byte[] DataArray; public int USize, VSize; public byte UBits, VBits; }

    public sealed class UE2Texture { public FMipmap[] Mips; }      // +0xb0
    public sealed class UE2Palette { public uint[] Colors; }       // +0x2c (FColor as the dword in memory)
    public sealed class UE2TaggedOnly { }                          // a class whose Serialize reads nothing after the tags

    // FFontCharacter, 0x14 bytes: StartU +0, StartV +4, USize +8, VSize +0xc, TextureIndex +0x10 (a byte)
    public sealed class UE2FontCharacter { public int StartU, StartV, USize, VSize; public byte TextureIndex; }
    // a TMap<WORD, WORD> pair (8 bytes: the hash link +0, Key +4, Value +6)
    public sealed class UE2FontRemap { public ushort Key, Value; }

    // UFont (no script class): the bitmap font the canvas text draws with.
    public sealed class UE2Font
    {
        public UE2FontCharacter[] Characters;  // +0x2c
        public int[] Textures;                 // +0x38 (the page textures, object references)
        public int Kerning;                    // +0x5c
        public UE2FontRemap[] CharRemap;       // +0x44 (TMap<WORD, WORD>; +0x50 / +0x54 its hash, rebuilt on load)
        public int IsRemapped;                 // +0x58
        // run time: the page objects Textures refers to (the canvas draws them), set by the owner that resolves the references
        [NonSerialized] public object[] Pages;
        // A native font (UFont +0x74 set: UWindowsViewport::CreateNativeFont): measured and drawn by the OS in the original,
        // served here by the shared substitute (UENativeFont, NOT ORIGINAL, DECISIONS 2026-11-03 / 11-15 / 11-20).
        [NonSerialized] public UENativeFont Native;
    }

    public static class UE2TextureReader
    {
        const int MinVer = 0x54, MaxVer = 129;   // below 0x54 the body reads a second mip array for bHasComp

        // bParametric (Texture +0x80 bit 0x40, a tagged property): after reading the mips the body replaces each mip's
        // bytes by that mip's USize * VSize zero bytes (FArray::Empty, FArray::AddZeroed [0x1053eb09..0x1053eb24]); the
        // pixels come from the texture's tick (UE2ProceduralTextures). bHasComp (bit 0x100) at Ver >= 0x54 is an assertion
        // failure in the original [0x1053ea88]: not ported (no shipped texture has it).
        // Original: Engine.dll ?Serialize@UTexture@@UAEXAAVFArchive@@@Z [HP3 0x1053e9a0]
        // Original: not exported: FUN_1053cae0 [HP3 0x1053cae0] (TArray<FMipmap> for a texture; the callee at 0x1053eaa9)
        // Original: not exported: FUN_1053bb40 [HP3 0x1053bb40] (FMipmap operator<<), FUN_1034da40 [HP3 0x1034da40]
        // (TLazyArray<BYTE> operator<<)
        public static UE2Texture ReadTexture(RawReader r, int ver, bool bParametric, bool bHasComp)
        {
            if (ver < MinVer || ver > MaxVer) throw new NotSupportedException($"UE2 texture reader: package version {ver}, only {MinVer}..{MaxVer} is ported");
            if (bHasComp) throw new NotSupportedException("UE2 texture reader: bHasComp is not ported");
            var tx = new UE2Texture
            {
                Mips = UE2StaticMeshReader.Array(r, rr =>
                {
                    var m = new FMipmap { DataArray = UE2MeshReader.ReadLazyBytes(rr) };
                    m.USize = rr.Int32(); m.VSize = rr.Int32(); m.UBits = rr.Byte(); m.VBits = rr.Byte();
                    return m;
                }),
            };
            if (bParametric) foreach (var m in tx.Mips) m.DataArray = new byte[m.USize * m.VSize];
            return tx;
        }

        // Original: Engine.dll ?Serialize@UPalette@@UAEXAAVFArchive@@@Z [HP3 0x1053bca0] (Ver < 0x42 sets every alpha to 255)
        public static UE2Palette ReadPalette(RawReader r, int ver)
        {
            if (ver < 0x42 || ver > MaxVer) throw new NotSupportedException($"UE2 palette reader: package version {ver}, only 0x42..{MaxVer} is ported");
            return new UE2Palette { Colors = UE2StaticMeshReader.Array(r, UE2StaticMeshReader.ReadColor) };
        }

        // Ver >= 0x7a: Characters (StartU, StartV, USize, VSize ints, TextureIndex byte), then Textures. Below 0x7a the
        // package has pages (TArray of {Texture, TArray of {StartU, StartV, USize, VSize}}) and an int after them (read,
        // unused): each page's texture is appended to Textures and its characters to Characters with TextureIndex = the
        // page number. Ver > 0x76: Kerning (else 0). GLazyLoad is 1 around these reads, so no page mip is loaded here.
        // Ver >= 0x45: CharRemap (count, then Key, Value words; the hash is rebuilt) and IsRemapped; below, IsRemapped = 0.
        // Original: Engine.dll ?Serialize@UFont@@UAEXAAVFArchive@@@Z [HP3 thunk 0x1030231a, body 0x104145b0]
        // Original: not exported: FUN_10413ab0 [HP3 0x10413ab0] (TArray<FFontCharacter><<, element FUN_10413750),
        // FUN_10413c10 [HP3 0x10413c10] (TArray<UTexture*><<), FUN_10413860 [HP3 0x10413860] (TMap<WORD,WORD><<),
        // FUN_10414440 [HP3 0x10414440] (the old pages, element FUN_10413fd0, its characters FUN_10413d90 / FUN_104133c0),
        // all called from the body above
        public static UE2Font ReadFont(RawReader r, int ver)
        {
            if (ver > MaxVer) throw new NotSupportedException($"UE2 font reader: package version {ver}, only up to {MaxVer} is ported");
            var f = new UE2Font { CharRemap = System.Array.Empty<UE2FontRemap>() };
            if (ver < 0x7a)
            {
                var pages = UE2StaticMeshReader.Array(r, rr => (Tex: rr.CompactIndex(),
                    Chars: UE2StaticMeshReader.Array(rr, x => new UE2FontCharacter { StartU = x.Int32(), StartV = x.Int32(), USize = x.Int32(), VSize = x.Int32() })));
                r.Int32();
                f.Textures = new int[pages.Length];
                var chars = new System.Collections.Generic.List<UE2FontCharacter>();
                for (int p = 0; p < pages.Length; p++)
                {
                    f.Textures[p] = pages[p].Tex;
                    foreach (var c in pages[p].Chars) { c.TextureIndex = (byte)p; chars.Add(c); }
                }
                f.Characters = chars.ToArray();
            }
            else
            {
                f.Characters = UE2StaticMeshReader.Array(r, rr => new UE2FontCharacter { StartU = rr.Int32(), StartV = rr.Int32(), USize = rr.Int32(), VSize = rr.Int32(), TextureIndex = rr.Byte() });
                f.Textures = UE2StaticMeshReader.Array(r, rr => rr.CompactIndex());
            }
            if (ver > 0x76) f.Kerning = r.Int32();
            if (ver < 0x45) return f;
            f.CharRemap = UE2StaticMeshReader.Array(r, rr => new UE2FontRemap { Key = rr.UInt16(), Value = rr.UInt16() });
            f.IsRemapped = r.Int32();
            return f;
        }
    }
    // The bytes the device's texture holds for one mip: what FD3DTexture::Cache asks the texture interface for. The D3D
    // format is chosen by the source format; GetTextureData converts into it. Pixels are the D3D texture's memory: for
    // A8R8G8B8 4 bytes B, G, R, A per texel, rows of USize texels; for DXT1/3/5 the source's blocks (rows of
    // max(USize, 4) / 4 blocks).
    public static class UE2TextureData
    {
        public const byte TEXF_P8 = 0, TEXF_RGBA7 = 1, TEXF_DXT1 = 3, TEXF_RGBA8 = 5, TEXF_DXT3 = 7, TEXF_DXT5 = 8, TEXF_G16 = 10;
        public const int D3DFMT_A8R8G8B8 = 0x15, D3DFMT_DXT1 = 0x31545844, D3DFMT_DXT3 = 0x33545844, D3DFMT_DXT5 = 0x35545844;

        // Source format -> (the format GetTextureData is asked for, the D3D format): P8, RGBA7 and G16 are asked as RGBA8;
        // RGBA8 -> A8R8G8B8 when the device supports it (UD3DRenderDevice::SupportsTextureFormat(5) = device +0x60 == 0,
        // A4R4G4B4 otherwise: not ported, the capture device supports it); DXT1/3/5 -> 'DXT1'/'DXT3'/'DXT5'; any other
        // format -> D3D format 0, CreateTexture fails and the original stops with GError "CreateTexture failed".
        // Original: D3DDrv.dll not exported: FUN_100248b0 [HP3 0x100248b0] (FD3DTexture::Cache, the format choice after the upload log)
        // Original: D3DDrv.dll ?SupportsTextureFormat@UD3DRenderDevice@@UAEHW4ETextureFormat@@@Z [HP3 0x100112F0] (thunk 0x10001316)
        public static (byte asked, int d3d) Format(byte texf) => texf switch
        {
            TEXF_P8 or TEXF_RGBA7 or TEXF_G16 or TEXF_RGBA8 => (TEXF_RGBA8, D3DFMT_A8R8G8B8),
            TEXF_DXT1 => (TEXF_DXT1, D3DFMT_DXT1),
            TEXF_DXT3 => (TEXF_DXT3, D3DFMT_DXT3),
            TEXF_DXT5 => (TEXF_DXT5, D3DFMT_DXT5),
            _ => throw new NotSupportedException($"texture format {texf}: D3D format 0, the original stops (CreateTexture failed)"),
        };

        // The (source, asked) pairs FStaticTexture::GetTextureData writes nothing for: an asked format other than DXT1/3/5 that
        // differs from the source, except P8 and G16 asked as RGBA8 [HP3 Engine 0x1053ac75 -> 0x1053ad1d: source 0 and asked 5
        // converts, else 0x1053adb5: source 10 and asked 5 converts, else 0x1053acaf, the unload and return]. An asked DXT
        // format that differs from the source fails the assert "SourceFormat == DestFormat" [0x1053ae2d]: not such a pair.
        // Original: Engine.dll ?GetTextureData@FStaticTexture@@UAEXHPAXHW4ETextureFormat@@H@Z [HP3 0x1053A890] (thunk 0x10309DC2)
        public static bool WritesNothing(byte source, byte asked) =>
            asked is not (TEXF_DXT1 or TEXF_DXT3 or TEXF_DXT5) && source != asked && !(asked == TEXF_RGBA8 && source is TEXF_P8 or TEXF_G16);

        // The levels FD3DTexture::Cache creates and fills for a texture (2D and cube alike): from GetFirstMip (0 for every
        // shipped texture) to NumMips clamped to the levels of the smaller side, log2(min(USize, VSize)) + 1
        // [HP3 D3DDrv 0x100249a4..0x100249c6]: a non-square texture's mips below a 1-texel side are never uploaded (HP3_Walls
        // RunHogTrans 128 x 256: 9 mips, 8 levels; live original 2026-12-16, probe_runs/render_judges_2026-12-16). A
        // level GetTextureData writes nothing into (a mip without data: "WARNING: Texture [%s] is corrupt" in the game log)
        // keeps what CreateTexture's managed pool gave: zeros in the live original (HP3_GroundsDada SkyBox.Up, all 11
        // levels; same probe), so such a level is uploaded as zeros (UnwrittenLevels counts them: a check's proof).
        // Original: D3DDrv.dll not exported: FUN_100248b0 [HP3 0x100248b0] (FD3DTexture::Cache: the level count, CreateTexture
        // with local_40 - local_1c levels [0x100255d5], the fill loop [0x10025605..])
        public static int CacheLevels(UE2Texture t)
        {
            int side = Math.Min(t.Mips[0].USize, t.Mips[0].VSize), bits = 0;
            for (; side > 0; side >>= 1) bits++;
            return Math.Min(t.Mips.Length, bits);
        }
        public static int UnwrittenLevels;
        // recycled (allocation only, NOT ORIGINAL): a level's bytes are written into a buffer no held frame carries
        // (UE2FrameRecycle.RentBytes) when there is one; the caller retires the levels it replaces.
        public static byte[][] CacheMips(UE2Texture t, byte texf, UE2Palette palette, bool masked, bool recycled = false)
        {
            var mips = new byte[CacheLevels(t)][];
            for (int i = 0; i < mips.Length; i++)
            {
                mips[i] = GetTextureData(t, i, texf, palette, masked, recycled);
                if (mips[i] != null) continue;
                FMipmap m = t.Mips[i];
                int d3d = Format(texf).d3d;
                mips[i] = new byte[d3d == D3DFMT_A8R8G8B8 ? m.USize * m.VSize * 4 : Math.Max(m.USize, 4) / 4 * (Math.Max(m.VSize, 4) / 4) * (d3d == D3DFMT_DXT1 ? 8 : 16)];
                System.Threading.Interlocked.Increment(ref UnwrittenLevels);
            }
            return mips;
        }

        // FStaticTexture::GetTextureData without the mip-colouring debug path (its last argument is 0 from FD3DTexture::Cache):
        // same format -> the mip's bytes; P8 -> RGBA8 through the palette (FColor dwords, B G R A in memory; index 0 -> 0
        // when bMasked, Texture +0x80 bit 0); G16 -> RGBA8 = the high byte in B, G and R, alpha 0xff; other pairs write
        // nothing (the texture keeps whatever the lock gave). A mip without data writes nothing either: null (CacheMips). The palette goes through a 256-entry static table
        // [Engine 0x10954e58] filled with the palette's Num entries: a palette of another size would leave earlier
        // textures' entries in it (history, not ported: refused).
        // Original: Engine.dll ?GetTextureData@FStaticTexture@@UAEXHPAXHW4ETextureFormat@@H@Z [HP3 0x1053A890] (thunk 0x10309DC2)
        public static byte[] GetTextureData(UE2Texture t, int mip, byte texf, UE2Palette palette, bool masked, bool recycled = false)
        {
            FMipmap m = t.Mips[mip];
            if (m.DataArray is null || m.DataArray.Length == 0) return null;   // "is corrupt": logs and writes nothing [0x1053a8f1]
            byte asked = Format(texf).asked;
            if (texf == asked) return (byte[])m.DataArray.Clone();
            if (texf == TEXF_RGBA7) throw new NotSupportedException("GetTextureData: RGBA7 asked as RGBA8 writes nothing (no shipped texture)");
            int n = m.USize * m.VSize;
            // every byte of o is written below
            var o = (recycled ? HP1.UEScript.Render.UE2FrameRecycle.RentBytes(n * 4) : null) ?? new byte[n * 4];
            if (texf == TEXF_P8)
            {
                if (palette?.Colors is not { Length: 256 }) throw new NotSupportedException($"GetTextureData: P8 with a palette of {palette?.Colors?.Length.ToString() ?? "none"} entries (the static table's history is not ported)");
                for (int i = 0; i < n; i++)
                {
                    int x = m.DataArray[i];
                    uint c = masked && x == 0 ? 0u : palette.Colors[x];
                    o[4 * i] = (byte)c; o[4 * i + 1] = (byte)(c >> 8); o[4 * i + 2] = (byte)(c >> 16); o[4 * i + 3] = (byte)(c >> 24);
                }
            }
            else   // TEXF_G16
                for (int i = 0; i < n; i++) { byte h = m.DataArray[2 * i + 1]; o[4 * i] = o[4 * i + 1] = o[4 * i + 2] = h; o[4 * i + 3] = 0xff; }
            return o;
        }
    }
}
