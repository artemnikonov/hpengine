// HP3 (D-93) movie textures in the world (UMovieTexture: the Fat Lady portrait HPCharTextures.CutSceneProps.PinkLady and the
// other CutSceneProps / HP3_LoadLevel movies) in Core: the texture tick UTexture::Get runs before it answers, and the
// pixels the device uploads after it.
//   UTexture::Get(Time, Viewport) [HP3 Engine 0x1031f1a0] calls Update(Time) (vtable +0xc0) first: UTexture::Update
//   [HP3 Engine 0x10538d50] (UMovieTexture keeps it: vtable 0x10664db0 +0xc0 -> 0x10538d50) ticks once per new time:
//   LastUpdateTime (+0xc4, UTexture::PostLoad's appSeconds) < Time -> bRealtime (+0x80 bit 0x20) sets bRealtimeChanged
//   (bit 0x80), Tick((float)(Time - LastUpdateTime)) (vtable +0xb0: UTexture::Tick, kept); LastUpdateTime = Time either way.
//   UTexture::Tick: Prime (vtable +0xc4: PrimeCount ConstantTimeTicks once), then the MinFrameRate / MaxFrameRate
//   accumulator -> ConstantTimeTick (vtable +0xb4: UMovieTexture's).
//   UMovieTexture::ConstantTimeTick: without a UMovie (+0xcc), its FMovie (+0x2c) or a mip -> InitMovie (vtable +0xcc);
//   else bRealtimeChanged and FMovie->RenderToRGBAArray(Mips(0) data) (FBinkMovie: PreRender on the platform clock, then
//   BinkCopyToBuffer of the cells the last decoded frame wrote, UEHp3Movie).
//   InitMovie: a UMovie in the transient package, GRenDev->GetNewMovie(codec, "..\Movies\" + MovieFilename, UseSound 0,
//   FrameRate) (UEHp3Movie.GetNewMovie: D3DDrv's FBinkMovie over the ported decoder), then UTexture::Init(Width, Width)
//   (one zeroed RGBA8 mip) and FMovie->Play(1) (looping).
// So the first tick only opens the movie (the texture is black, alpha 0, until the next tick copies a frame); the movie's
// frame follows appSeconds, the copies follow the texture's own Update / accumulator, both as the original.
// Proof: tools/hp3/movietex_judge.py (the real bodies under unicorn over the port's cases, HP3_MOVIETEX_CASES); the
// pixels of each copy are the decoder's (tools/hp3/bink_video_judge.py, the masked surface-5 copy).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HP1.Core;

namespace HP1.UEScript.Render
{
    public sealed class UE2MovieTextures
    {
        sealed class Tex
        {
            public UEObject Obj;
            public double LastUpdateTime;       // +0xc4
            public float Accumulator;           // +0xac
            public byte PrimeCurrent;           // +0xa1
            public byte[] Mip0;                 // Mips(0) after UTexture::Init (null: the loaded mips, Init not run)
            public int Size;                    // USize = VSize after Init
            public bool Changed;                // +0x80 bit 0x80 bRealtimeChanged: the device uploads again
            public UE2TextureImage Image;
        }

        readonly Func<UEMaterialNode, UEObject> _object;
        readonly Dictionary<UEMaterialNode, Tex> _live = new(ReferenceEqualityComparer.Instance);
        public double LoadTime;                 // UTexture::PostLoad's appSeconds on the viewport clock (as UE2ProceduralTextures)
        public UEInterpreter Interp;            // the drawing frame's (StaticConstructObject of the UMovie)
        public UEHp3Level Level;
        // the cases of tools/hp3/movietex_judge.py: per Update the inputs (time, the appSeconds values read) and what it did
        public TextWriter CaseLog;
        List<string> _events;

        public UE2MovieTextures(Func<UEMaterialNode, UEObject> obj) { _object = obj; }

        public static bool Is(UEMaterialNode n) => n is not null && n.IsA("MovieTexture");

        // Original: Engine.dll ?Update@UTexture@@UAEXN@Z [HP3 thunk 0x10309d9a, body 0x10538d50] (UTexture::Get's vtable +0xc0)
        public void Update(UEMaterialNode n, double time)
        {
            if (!Is(n)) return;
            if (!_live.TryGetValue(n, out Tex t))
            {
                t = _live[n] = new Tex { Obj = _object(n) ?? throw new NotSupportedException("a movie texture node without its object"), LastUpdateTime = LoadTime };
                CaseLog?.WriteLine($"L\t{n.Id}\t{BitConverter.DoubleToInt64Bits(LoadTime):x16}");
            }
            if (CaseLog is not null) { UpdateLogged(n, t, time); return; }
            bool changedBefore = t.Changed; t.Changed = false;
            if (t.LastUpdateTime < time)
            {
                if (n.B("bRealtime")) t.Changed = true;
                Tick(n, t, (float)(time - t.LastUpdateTime));
            }
            t.LastUpdateTime = time;
            t.Changed |= changedBefore;
        }
        // Update with the case log (apart: its lambda's captured variables make an object at the method's entry)
        void UpdateLogged(UEMaterialNode n, Tex t, double time)
        {
            List<double> secs = new(); Func<double> clock = UEHp3Movie.AppSeconds;
            _events = new();
            UEHp3Movie.AppSeconds = () => { double v = clock(); secs.Add(v); return v; };
            try
            {
                bool changedBefore = t.Changed; t.Changed = false;
                if (t.LastUpdateTime < time)
                {
                    if (n.B("bRealtime")) t.Changed = true;
                    Tick(n, t, (float)(time - t.LastUpdateTime));
                }
                t.LastUpdateTime = time;
                CaseLog.WriteLine(Case(n, t, time, secs));
                t.Changed |= changedBefore;
            }
            finally { UEHp3Movie.AppSeconds = clock; _events = null; }
        }

        // Original: Engine.dll ?Tick@UTexture@@UAEXM@Z [HP3 thunk 0x103074d7, body 0x10538ef0]
        // Original: Engine.dll ?Prime@UTexture@@UAEXXZ [HP3 thunk 0x1030484a, body 0x105385b0] (vtable +0xc4, the call at 0x10538f1f)
        void Tick(UEMaterialNode n, Tex t, float dt)
        {
            byte primeCount = (byte)n.U("PrimeCount");
            while (t.PrimeCurrent < primeCount) { t.PrimeCurrent++; ConstantTimeTick(n, t); }
            float maxRate = n.F("MaxFrameRate"), minRate = n.F("MinFrameRate");
            if (maxRate == 0f) { ConstantTimeTick(n, t); return; }
            float max = maxRate < 0.1f ? 0.1f : maxRate >= 100f ? 100f : maxRate;
            float min = minRate < 0.1f ? 0.1f : minRate >= 100f ? 100f : minRate;
            float minTime = (float)(1.0 / max), maxTime = (float)(1.0 / min);
            double sum = (double)dt + t.Accumulator;      // x87: the unrounded sum is compared, the float stored
            t.Accumulator = (float)sum;
            if (sum < minTime) return;
            if (sum < maxTime) { ConstantTimeTick(n, t); t.Accumulator = 0f; return; }
            ConstantTimeTick(n, t);
            double rest = (double)t.Accumulator - maxTime;
            t.Accumulator = (float)rest;
            if (rest > maxTime) t.Accumulator = maxTime;
        }

        // Original: Engine.dll ?ConstantTimeTick@UMovieTexture@@UAEXXZ [HP3 thunk 0x10309c82, body 0x10459930]
        void ConstantTimeTick(UEMaterialNode n, Tex t)
        {
            // Mips.Num (+0xb4) >= 1 whenever the FMovie exists: only InitMovie makes one, and it always runs Init after
            UEHp3Movie fm = UEHp3Movie.Get(t.Obj.GetProp("Movie") as UEObject);
            if (fm is null) { InitMovie(n, t); return; }
            t.Changed = true;
            fm.RenderToRGBAArray(t.Mip0, Interp, Level);
        }

        // Original: Engine.dll ?InitMovie@UMovieTexture@@UAEXXZ [HP3 thunk 0x1030a11e, body 0x1045a380]
        // Original: Engine.dll ?Init@UTexture@@UAEXHH@Z [HP3 thunk 0x10303e6d, body 0x1053cfb0] (vtable +0xac, the call at 0x1045a620)
        void InitMovie(UEMaterialNode n, Tex t)
        {
            if (t.Obj.GetProp("Movie") is not UEObject movie)
            {
                var cls = UEClassRegistry.Shared.Find("Engine", "Movie") ?? throw new InvalidOperationException("UMovieTexture::InitMovie: no Engine.Movie class");
                movie = (Interp ?? throw new InvalidOperationException("UMovieTexture::InitMovie outside a drawn frame")).NewObject(cls, null, null);
                t.Obj.Props.Put("Movie", movie);
            }
            // an old FMovie is deleted (vtable +0) and +0x2c cleared; not reached from ConstantTimeTick (it calls InitMovie only without one)
            UEHp3Movie.Set(movie, null);
            string name = t.Obj.GetProp("MovieFilename") as string ?? "";
            string ext = name.Length >= 4 ? name.Substring(name.Length - 4).ToUpperInvariant() : name.ToUpperInvariant();
            int codec = ext == ".BIK" ? 0 : ext == ".ROQ" ? 1 : 2;
            _events?.Add($"M{codec},..\\Movies\\{name},0,{t.Obj.GetI("FrameRate")}");
            UEHp3Movie fm = UEHp3Movie.GetNewMovie(codec, name, 0, Level);
            UEHp3Movie.Set(movie, fm);
            if (fm is null) return;
            if (fm.Bink is null) throw new NotSupportedException($"UMovieTexture {n.Id}: {name} did not open (an FBinkMovie without a handle: GetWidth 0, Init(0, 0))");
            if (CaseLog is not null) fm.Bink.Trace = e => _events?.Add(e);
            int w = fm.Bink.Width, h = fm.Bink.Height;
            if ((w & (w - 1)) != 0 || (h & (h - 1)) != 0)
                throw new NotSupportedException($"UMovieTexture {n.Id}: {w}x{h} is not a power of two (the original logs, then Init(0, 0) and copies into an empty mip)");
            // UTexture::Init(GetWidth, GetWidth) - the width twice (two calls of vtable +0x1c, 0x1045a612 / 0x1045a61a): USize /
            // UClamp = VSize / VClamp = Width, UBits / VBits = their log2, Mips emptied, one FMipmap of USize * VSize * 4
            // bytes (Format 5), cleared. Every shipped movie texture is already that size and format (else the node's
            // values would change: refused).
            if (n.U("Format") != UE2TextureData.TEXF_RGBA8 || n.U("USize") != w || n.U("VSize") != w || n.U("UClamp") != w || n.U("VClamp") != w)
                throw new NotSupportedException($"UMovieTexture {n.Id}: UTexture::Init({w}, {w}) would change its Format {n.U("Format")} / size {n.U("USize")}x{n.U("VSize")} (not ported)");
            _events?.Add($"I{w},{w}");
            t.Size = w; t.Mip0 = new byte[w * w * 4];
            fm.Play(true, Level);
        }

        // The texture's pixels: null until InitMovie made its mip (the loaded mips: the caller's path); a new image after
        // each change (bRealtimeChanged: FStaticTexture::GetRevision [HP3 Engine 0x103037f1] bumps the revision, the device
        // uploads Mips(0) again). InitMovie itself sets no bRealtimeChanged: the original shows Init's zeroed mip only when the
        // texture is first uploaded after it (as here: Get's Update runs before the first upload); a texture the device had
        // uploaded before (not in the port: no upload without Get) would keep its loaded mips until the next tick's copy.
        public UE2TextureImage Image(UEMaterialNode n)
        {
            if (!_live.TryGetValue(n, out Tex t) || t.Mip0 is null) return null;
            if (t.Image is null || t.Changed)
            {
                // NOT ORIGINAL, allocation only: the replaced image's pixels are a later image's once no held frame carries them
                if (t.Image is { Mips: { Length: 1 } old }) UE2FrameRecycle.RetireBytes(old[0]);
                byte[] px = UE2FrameRecycle.RentBytes(t.Mip0.Length) ?? new byte[t.Mip0.Length];
                t.Mip0.CopyTo(px, 0);
                t.Image = new UE2TextureImage { D3DFormat = UE2TextureData.D3DFMT_A8R8G8B8, Width = t.Size, Height = t.Size, Mips = new[] { px } };
                t.Changed = false;
            }
            return t.Image;
        }

        string Case(UEMaterialNode n, Tex t, double time, List<double> secs)
        {
            static string D(double d) => BitConverter.DoubleToInt64Bits(d).ToString("x16");
            UEHp3Movie fm = UEHp3Movie.Get(t.Obj.GetProp("Movie") as UEObject);
            string movie = fm is null ? "-" : $"{fm.Playing},{fm.StopAtEnd},{fm.Paused},{D(fm.StartTime)},{fm.Bink?.Frame ?? 0}";
            string tex = t.Mip0 is null ? "-" : $"{t.Size},{t.Size},{t.Mip0.Length}";
            return $"C\t{n.Id}\t{D(time)}\t{string.Join(",", secs.Select(D))}\t{string.Join(";", _events)}\t"
                 + $"{(t.Changed ? 1 : 0)},{BitConverter.SingleToUInt32Bits(t.Accumulator):x8},{t.PrimeCurrent},{D(t.LastUpdateTime)}\t{(t.Obj.GetProp("Movie") is UEObject ? 1 : 0)}\t{movie}\t{tex}";
        }
    }
}
