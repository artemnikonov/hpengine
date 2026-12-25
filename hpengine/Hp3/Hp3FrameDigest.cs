// HP3_FRAME_DIGEST=<file> (a check aid, inert unset): one line per tick - a SHA-256 of everything the executor and the device
// read of the tick's finished frame - and the viewport clock reads the tick count x the step (as the headless
// HP3_BOOT_FRAME_CLOCK=ticks), so two runs of the same input compare line by line whatever their speed. An object (a cache
// id, a texture, a command's Ref) enters as its first-seen number of the run, so a change of identity changes the digest as
// it changes a UE2FrameFile. One map only: a travel's new frame host starts on the wall clock inside its tick.
// HP3_FRAME_DIGEST_DRAWN=1: what is drawn, whenever its pixels were handed over - a texture a pass draws enters as its label
// and the hash of the pixels last carried for it, and the frame's image table itself does not enter. Two runs that differ
// only in the frame a texture's pixels travel with (the level's precache list) then compare equal.
using System;
using System.Collections.Generic;
using System.IO;
using HP1.UEScript;
using HP1.UEScript.Render;

namespace HPEngine.Hp3
{
    sealed class Hp3FrameDigest : IDisposable
    {
        public static Hp3FrameDigest FromEnv() => Environment.GetEnvironmentVariable("HP3_FRAME_DIGEST") is { Length: > 0 } f ? new Hp3FrameDigest(f) : null;
        readonly StreamWriter _out;
        readonly Dictionary<object, int> _ids = new(ReferenceEqualityComparer.Instance);
        object _host; int _clock;
        static readonly bool Drawn = Environment.GetEnvironmentVariable("HP3_FRAME_DIGEST_DRAWN") == "1";
        readonly Dictionary<object, string> _label = new(ReferenceEqualityComparer.Instance);
        readonly Dictionary<object, byte[]> _pixels = new(ReferenceEqualityComparer.Instance);
        Hp3FrameDigest(string file) { _out = new StreamWriter(file); }
        public void Dispose() => _out.Dispose();

        // before a tick is posted (Core idle): the clocks of the map's frame host read the tick count
        public void BeforeTick(UEHp3Game game, int tick)
        {
            _clock = tick;
            if (ReferenceEquals(_host, game.Map.Frames)) return;
            var h = game.Map.Frames; _host = h;
            h.ViewportClock = () => _clock * (double)UEHp3Map.BenchmarkStep;
            h.ProceduralTextures.LoadTime = h.MovieTextures.LoadTime = -UEHp3Map.BenchmarkStep;
            UEHp3Movie.AppSeconds = () => _clock * (double)UEHp3Map.BenchmarkStep + 16777216.0;
        }

        // after the tick (Core idle, read-only)
        public void Frame(int tick, UE2FinishedFrame f)
        {
            if (f?.List is null) { _out.WriteLine($"{tick} {(f is null ? "noframe" : "refused")}"); return; }
            using var h = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
            byte[] b = new byte[4];
            void N(int v) { System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(b, v); h.AppendData(b); }
            void X(float v) => N(BitConverter.SingleToInt32Bits(v));
            void A<T>(T[] a) where T : unmanaged
            {
                if (a is null) { N(-1); return; }
                N(a.Length); h.AppendData(System.Runtime.InteropServices.MemoryMarshal.AsBytes(a.AsSpan()));
            }
            void Id(object o)
            {
                if (o is null) { N(0); return; }
                if (!_ids.TryGetValue(o, out int id)) _ids[o] = id = _ids.Count + 1;
                N(id);
            }
            if (Drawn)
            {
                foreach (var kv in f.Labels) _label[kv.Key] = kv.Value;
                foreach (var kv in f.Images)
                {
                    if (kv.Value is not { } img) continue;
                    using var ih = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
                    ih.AppendData(BitConverter.GetBytes(img.D3DFormat)); ih.AppendData(BitConverter.GetBytes(img.Width)); ih.AppendData(BitConverter.GetBytes(img.Height));
                    ih.AppendData(BitConverter.GetBytes(img.Faces)); ih.AppendData(BitConverter.GetBytes(img.RenderTarget));
                    if (img.Mips != null) foreach (var m in img.Mips) if (m != null) ih.AppendData(m);
                    _pixels[kv.Key] = ih.GetHashAndReset();
                }
            }
            void Tex(object t)
            {
                if (!Drawn || t is null || !_label.TryGetValue(t, out string label)) { Id(t); return; }
                h.AppendData(System.Text.Encoding.UTF8.GetBytes(label));
                if (_pixels.TryGetValue(t, out byte[] px)) h.AppendData(px);
            }
            foreach (var c in f.List.Commands)
            {
                N((int)c.Slot); A(c.I); A(c.F);
                if (c.Light is { } l)
                {
                    N(l.LightEffect); N(l.LightCone); X(l.R); X(l.G); X(l.B); X(l.Position.x); X(l.Position.y); X(l.Position.z);
                    X(l.Direction.x); X(l.Direction.y); X(l.Direction.z); X(l.Radius); N(l.Int34); N(l.Int38); X(l.Float40);
                }
                if (c.Streams != null)
                    foreach (var st in c.Streams)
                    {
                        N(st.Stride); N(st.Revision); N(st.CacheSize); Id(st.CacheId); A(st.Data); A(st.Upload);
                        if (st.Components != null) foreach (var k in st.Components) { N(k.Type); N(k.Function); }
                    }
                if (c.Ref is UE2IndexBuffer ib) { N(ib.Revision); N(ib.IndexSize); Id(ib.CacheId); A(ib.Indices); }
                else if (c.Ref is not UE2VertexStream) Id(c.Ref);
                if (c.Passes != null)
                    foreach (var p in c.Passes) { A(p.W); foreach (object t in p.Tex) Tex(t); }
            }
            if (!Drawn) foreach (var kv in f.Images)
            {
                Id(kv.Key);
                if (kv.Value is not { } img) continue;
                N(img.D3DFormat); N(img.Width); N(img.Height); N(img.Faces); N(img.RenderTarget ? 1 : 0);
                if (img.Mips != null) foreach (var m in img.Mips) A(m);
            }
            A(f.List.MovieSurface);
            N(f.Width); N(f.Height); N(f.ViewCut); X(f.LevelTime);
            _out.WriteLine($"{tick} {Convert.ToHexString(h.GetHashAndReset()).ToLowerInvariant()}");
        }
    }
}
