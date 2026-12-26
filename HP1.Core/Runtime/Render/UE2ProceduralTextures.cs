// HP3 (D-93) procedural textures (Fire.dll UFractalTexture subclasses) in Core: the texture tick UTexture::Get runs before
// it answers, and the pixels the device uploads after it.
//   UTexture::Get(Time, Viewport) [HP3 Engine 0x1031f1a0] calls Update(Time) (vtable +0xc0) first; D3DDrv's stage texture
//   [HP3 D3DDrv 0x10004790] passes Viewport +0x13c CurrentTime (the viewport clock). Update [HP3 Engine 0x10538d50] ticks
//   once per new time: LastUpdateTime (+0xc4, a double: appSeconds at UTexture::PostLoad) < Time -> Tick((float)(Time - LastUpdateTime)); then
//   LastUpdateTime = Time either way. Tick (vtable +0xb0) is UTexture::Tick [HP3 Engine ?Tick@UTexture@@UAEXM@Z]: Prime
//   (PrimeCount ConstantTimeTicks once) and the MinFrameRate / MaxFrameRate accumulator, the same body as the UE1 one the
//   HP1 ports carry (FireTexture.Tick, WaterTexture.Tick); UIceTexture::Tick [HP3 Fire 0x1050eec0] runs RenderIce(dt)
//   when TimeMethod (+0xed) is set, else UTexture::Tick (the accumulator -> UIceTexture::ConstantTimeTick: RenderIce(1/120)).
// The simulation bodies are the HP1 ports (one core: HP1.UEScript.FireTexture / IceTexture / WaterTexture), judged against
// the HP3 Fire.dll bodies by tools/hp3/proctex_judge.py. Their random numbers come from Fire.dll's byte ring
// (FractalRandom.Shared, seeded once from the game stream by the first UFractalTexture constructor: UEHp3Boot); no tick
// draws from the game stream (HP3 Fire.dll calls appRand only in that seeding loop, FUN_10505d30).
// The pixels: Mips(0) of the texture (P8 indices of the texture's own palette) through FStaticTexture::GetTextureData, as
// for any texture; the other mips stay as UTexture::Serialize left them (zeros, UE2TextureReader).
// Refused (NotSupportedException, the frame host lists it): WaterTexture / WaveTexture / FluidTexture (no HP3 shipped
// carrier reaches a frame in the census), a source / glass texture that is not P8 or not the texture's size.
// Not here: UTexture's own ConstantTimeTick (AnimNext animation) for a non-procedural texture (unchanged: Get answers
// AnimCurrent as loaded).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HP1.Core;
using HP1.UEScript;

namespace HP1.UEScript.Render
{
    public sealed class UE2ProceduralTextures
    {
        // a texture node's export as UTexture::Serialize leaves it: the mips, the format, the palette, and the reader after
        // the mips (UFireTexture::Serialize continues there with its sparks)
        public delegate (UE2Texture Tx, byte Texf, UE2Palette Palette, RawReader After) Decoder(UEMaterialNode n);

        sealed class Tex
        {
            public double LastUpdateTime;                    // +0xc4 (__LastUpdateTime: UTexture::PostLoad's appSeconds)
            public FireTexture Fire; public WaterTexture Wet; public IceTexture Ice;
            public UE2Texture Tx; public byte Texf; public UE2Palette Palette; public bool Masked;
            public byte[] Shown; public UE2TextureImage Image;
            public int IceCalls;
            public byte[] Mip0 => Fire?.Mip0 ?? Wet?.Mip0 ?? Ice.Mip0;
        }

        readonly Decoder _decode;
        readonly FractalRandom _ring;
        readonly Dictionary<UEMaterialNode, Tex> _live = new(ReferenceEqualityComparer.Instance);
        readonly Dictionary<UEMaterialNode, string> _refused = new(ReferenceEqualityComparer.Instance);   // decoded once
        public int Ticks;                                    // Tick calls (a census number)
        // the cases of tools/hp3/proctex_judge.py: per Update the texture, the time and the ring before ("U"), then Mips(0)
        // and the ring after ("M"), hex
        public TextWriter CaseLog;
        // appSeconds when the textures were loaded, on the viewport clock: UTexture::PostLoad [HP3 Engine 0x1053cd10] sets
        // LastUpdateTime (+0xc4) to appSeconds() (rdtsc * GSecondsPerCycle + 16777216.0, inlined) and Accumulator to 0, so
        // the first Get ticks with the time since the load. The frame host sets it when it is made (map load).
        public double LoadTime;

        public UE2ProceduralTextures(Decoder decode, FractalRandom ring) { _decode = decode; _ring = ring; }

        public static bool Is(UEMaterialNode n) => n is not null && n.IsA("FractalTexture");

        // Original: Engine.dll not exported: FUN_10538d50 [HP3 0x10538d50] (UTexture::Update; UTexture::Get's vtable +0xc0)
        public void Update(UEMaterialNode n, double time)
        {
            if (!Is(n)) return;
            Tex t = Live(n);
            CaseLog?.WriteLine($"U\t{n.Id}\t{BitConverter.DoubleToInt64Bits(time):x16}\t{Convert.ToHexString(_ring.Ring)}\t{_ring.Index}");
            if (t.LastUpdateTime < time)
            {
                float dt = (float)(time - t.LastUpdateTime);
                Ticks++;
                if (t.Fire is not null) t.Fire.Tick(dt, _ring);
                else if (t.Wet is not null) t.Wet.Tick(dt, _ring);
                else t.Ice.Update(time, ++t.IceCalls);       // UIceTexture::Tick: TimeMethod 1 -> RenderIce(dt), 0 -> UTexture::Tick
            }
            t.LastUpdateTime = time;
            // an ice's floats as UIceTexture holds them at +0xf8..+0x108 (MasterCount, the pan, the offsets)
            if (CaseLog is null) return;
            string st = t.Ice is { } i ? string.Join(",", new[] { i.MasterCount, i.UPosition, i.VPosition, i.UDisplace, i.VDisplace }.Select(f => BitConverter.SingleToUInt32Bits(f).ToString("x8"))) : "";
            CaseLog.WriteLine($"M\t{n.Id}\t{Convert.ToHexString(t.Mip0)}\t{Convert.ToHexString(_ring.Ring)}\t{_ring.Index}\t{st}");
        }

        // The texture's pixels now: a new image whenever Mips(0) changed since the last one (the device re-uploads it).
        public UE2TextureImage Image(UEMaterialNode n)
        {
            Tex t = Live(n);
            byte[] m = t.Mip0;
            if (t.Image is not null && m.AsSpan().SequenceEqual(t.Shown)) return t.Image;
            // NOT ORIGINAL, allocation only: Shown is Core's own copy (no frame carries it; GetTextureData converts P8 into
            // other bytes), rewritten in place; the replaced image's levels are the next image's once no held frame carries them
            if (t.Shown is { } shown && shown.Length == m.Length && ReferenceEquals(t.Tx.Mips[0].DataArray, shown)) m.CopyTo(shown, 0);
            else t.Shown = (byte[])m.Clone();
            t.Tx.Mips[0].DataArray = t.Shown;
            if (t.Image is { Mips: { } old }) foreach (byte[] level in old) UE2FrameRecycle.RetireBytes(level);
            t.Image = new UE2TextureImage
            {
                D3DFormat = UE2TextureData.Format(t.Texf).d3d,
                Width = t.Tx.Mips[0].USize,
                Height = t.Tx.Mips[0].VSize,
                Mips = BuildMips(t),
            };
            return t.Image;
        }

        static byte[][] BuildMips(Tex t) => UE2TextureData.CacheMips(t.Tx, t.Texf, t.Palette, t.Masked, recycled: true);

        Tex Live(UEMaterialNode n)
        {
            if (_live.TryGetValue(n, out Tex t)) return t;
            if (_refused.TryGetValue(n, out string why)) throw new NotSupportedException(why);
            try { return _live[n] = Make(n); }
            catch (Exception x) when (x is NotSupportedException or InvalidDataException or ArgumentException) { _refused[n] = x.Message; throw; }
        }

        Tex Make(UEMaterialNode n)
        {
            Tex t;
            if (!_ring.Seeded) throw new NotSupportedException("procedural texture before Fire.dll's ring was seeded (the first UFractalTexture constructor)");
            var (tx, texf, pal, rest) = _decode(n);
            if (texf != UE2TextureData.TEXF_P8) throw new NotSupportedException($"procedural texture of format {texf} (Fire.dll draws P8)");
            if (tx.Mips.Length == 0) throw new NotSupportedException("procedural texture without mips");
            int u = (int)n.U("USize"), v = (int)n.U("VSize");
            if (tx.Mips[0].USize != u || tx.Mips[0].VSize != v) throw new NotSupportedException($"procedural texture: mip 0 is {tx.Mips[0].USize}x{tx.Mips[0].VSize}, USize/VSize {u}x{v}");
            t = new Tex { Tx = tx, Texf = texf, Palette = pal, Masked = n.B("bMasked"), LastUpdateTime = LoadTime };
            CaseLog?.WriteLine($"L\t{n.Id}\t{BitConverter.DoubleToInt64Bits(LoadTime):x16}");
            float minRate = n.F("MinFrameRate"), maxRate = n.F("MaxFrameRate");
            byte prime = (byte)n.U("PrimeCount");
            if (n.IsA("FireTexture"))
            {
                if (n.B("bRising")) throw new NotSupportedException("HP3 rising fire (kernel FUN_10501bb0) is not ported");
                // UFireTexture::Serialize: after UTexture's body the spark array (compact count, 8 bytes a spark)
                int count = rest.CompactIndex();
                var sparks = new byte[count * 8];
                for (int i = 0; i < sparks.Length; i++) sparks[i] = rest.Byte();
                t.Fire = new FireTexture(u, v, (byte)n.U("RenderHeat"), n.B("bRising"), (int)n.U("SparksLimit"), sparks, (byte)n.U("FX_Frequency"))
                { MinFrameRate = minRate, MaxFrameRate = maxRate, PrimeCount = prime };
            }
            else if (n.IsA("WetTexture"))
            {
                var w = new WaterTexture(u, v)
                {
                    DropType = (byte)n.U("DropType"),
                    WaveAmp = (byte)n.U("WaveAmp"),
                    FX_Frequency = (byte)n.U("FX_Frequency"),
                    FX_Phase = (byte)n.U("FX_Phase"),
                    FX_Amplitude = (byte)n.U("FX_Amplitude"),
                    FX_Speed = (byte)n.U("FX_Speed"),
                    FX_Radius = (byte)n.U("FX_Radius"),
                    FX_Size = (byte)n.U("FX_Size"),
                    FX_Depth = (byte)n.U("FX_Depth"),
                    FX_Time = (byte)n.U("FX_Time"),
                    NumDrops = (int)n.U("NumDrops"),
                    MinFrameRate = minRate,
                    MaxFrameRate = maxRate,
                    PrimeCount = prime,
                };
                for (int k = 0; k < w.Drops.Length / 8; k++)
                {
                    string d = $"Drops[{k}].";
                    w.Drops[k * 8] = (byte)n.U(d + "type"); w.Drops[k * 8 + 1] = (byte)n.U(d + "depth");
                    w.Drops[k * 8 + 2] = (byte)n.U(d + "X"); w.Drops[k * 8 + 3] = (byte)n.U(d + "Y");
                    w.Drops[k * 8 + 4] = (byte)n.U(d + "ByteA"); w.Drops[k * 8 + 5] = (byte)n.U(d + "ByteB");
                    w.Drops[k * 8 + 6] = (byte)n.U(d + "ByteC"); w.Drops[k * 8 + 7] = (byte)n.U(d + "ByteD");
                }
                var src = n.O("SourceTexture");
                if (src is not null)
                {
                    var s = SourceP8(src, null);
                    w.SourceMip0 = s.Mips[0].DataArray; w.SourceUBits = s.Mips[0].UBits; w.SourceVBits = s.Mips[0].VBits;
                }
                w.PostLoad();
                t.Wet = w;
            }
            else if (n.IsA("IceTexture"))
            {
                var src = n.O("SourceTexture") ?? throw new NotSupportedException("IceTexture without a SourceTexture (RenderIce draws nothing)");
                var glass = n.O("GlassTexture") ?? throw new NotSupportedException("IceTexture without a GlassTexture (RenderIce draws nothing)");
                // HP3 MoveIcePosition [HP3 Fire 0x10502870] pans +0xfc / +0x100 (script UDisplace / VDisplace) and writes the
                // offsets to +0x104 / +0x108 (script UPosition / VPosition): the port's UPosition (pan) / UDisplace (offset).
                t.Ice = new IceTexture(u, v, SourceP8(src, (u, v)).Mips[0].DataArray, SourceP8(glass, (u, v)).Mips[0].DataArray,
                    (int)n.U("PanningStyle"), (int)n.U("Frequency"), (int)n.U("Amplitude"), (int)n.U("HorizPanSpeed"), (int)n.U("VertPanSpeed"),
                    n.F("UDisplace"), n.F("VDisplace"), n.F("MasterCount"), n.B("MoveIce"), (int)n.U("TimeMethod"), minRate, maxRate, prime)
                { UDisplace = n.F("UPosition"), VDisplace = n.F("VPosition"), LastUpdateTime = LoadTime, EveryUpdate = true };
                // UIceTexture::PostLoad: ForceRefresh (+0x124) = 1 when the source / glass is not the one last drawn
                t.Ice.SetRefresh((int)n.U("OldUDisplace"), (int)n.U("OldVDisplace"),
                    n.B("ForceRefresh") || !ReferenceEquals(n.O("OldSourceTex"), src) || !ReferenceEquals(n.O("OldGlassTex"), glass));
            }
            else throw new NotSupportedException($"procedural texture class {n.Classes[0]} is not ported for HP3");
            return t;
        }

        UE2Texture SourceP8(UEMaterialNode s, (int u, int v)? size)
        {
            var (tx, texf, _, _) = _decode(s);
            if (texf != UE2TextureData.TEXF_P8 || tx.Mips.Length == 0) throw new NotSupportedException($"procedural source {s.Id}: format {texf} (Fire.dll reads P8 bytes)");
            if (size is { } z && (tx.Mips[0].USize != z.u || tx.Mips[0].VSize != z.v))
                throw new NotSupportedException($"procedural source {s.Id}: {tx.Mips[0].USize}x{tx.Mips[0].VSize}, the texture is {z.u}x{z.v} (UIceTexture::PostLoad's local source is not ported)");
            return tx;
        }
    }
}
