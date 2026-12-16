// HP3 (UE2) finished frames for the frontend (CLAUDE.md §2: Core decides, the frontend executes). A frame is a recorded
// UE2RenderList as Core finished it: every command with its arguments, the pass lists Core's binder compiled at
// SetMaterial, the vertex / index data with their cache ids and revisions, the cache ids the scene flushed, and the
// texture pixels Core decoded (UE2TextureData: the bytes FD3DTexture::Cache uploads) for every texture a pass binds.
// The writer runs where Core runs (the frame owner's host); the reader only rebuilds that data, so the frontend executes
// a frame without calling a Core body that records, compiles or decodes. Object identity is kept across the frames of
// one file (the device's caches are keyed by identity, as D3DDrv's are by cache id).
// A SetLight carries the FDynamicLight's fields at the call (UE2RenderCommand.Light), the light data D3DDrv's SetLight
// turns into the device light.
// Format (BinaryWriter, little endian): "UE2FRAME" 5, then per frame: 'F', name, commands, flushed ids; 'E' ends.
using System;
using System.Collections.Generic;
using System.IO;

namespace HP1.UEScript.Render
{
    // The pixels of one texture as the D3D device holds them (Core: UE2TextureData). A cube texture has Faces 6 and its
    // levels face by face: Mips[face * levels + level], faces in D3DCUBEMAP_FACES order (+X, -X, +Y, -Y, +Z, -Z).
    // RenderTarget: no pixels; the frontend makes a target of this size that SetRenderTarget draws into (UE2RenderTarget).
    public sealed class UE2TextureImage { public int D3DFormat; public int Width, Height; public byte[][] Mips; public int Faces = 1; public bool RenderTarget; }

    // An object of a read frame: what the writer's object was called, and its pixels when a pass binds it as a texture
    // (null: the writer had none).
    public sealed class UE2FrameObject
    {
        public string Label; public UE2TextureImage Image;
        public override string ToString() => Label;
    }

    public sealed class UE2FrameFileWriter : IDisposable
    {
        readonly BinaryWriter _w;
        readonly Func<object, string> _label;
        readonly Func<object, UE2TextureImage> _image;
        readonly Dictionary<object, int> _ids = new(ReferenceEqualityComparer.Instance);

        // label: an object's name in the frontend's log; image: the pixels of an object a pass binds as a stage texture
        // (null for any other object; a stage texture without pixels is refused by the frontend).
        public UE2FrameFileWriter(Stream s, Func<object, string> label, Func<object, UE2TextureImage> image)
        {
            _w = new BinaryWriter(s); _label = label; _image = image;
            _w.Write("UE2FRAME"); _w.Write(5);
        }

        public void Write(string name, UE2RenderList list)
        {
            _w.Write('F'); _w.Write(name);
            _w.Write(list.Commands.Count);
            foreach (var c in list.Commands)
            {
                _w.Write((int)c.Slot);
                _w.Write(c.I.Length); foreach (int v in c.I) _w.Write(v);
                _w.Write(c.F.Length); foreach (float v in c.F) _w.Write(v);
                if (c.Ref is UE2IndexBuffer ib) { _w.Write((byte)2); Index(ib); }
                else { _w.Write((byte)1); Obj(c.Ref); }
                _w.Write(c.Streams?.Length ?? -1);
                if (c.Streams != null) foreach (var s in c.Streams) Stream(s);
                _w.Write(c.Passes?.Length ?? -1);
                if (c.Passes != null)
                    foreach (var p in c.Passes)
                    {
                        foreach (uint v in p.W) _w.Write(v);
                        foreach (object t in p.Tex) Obj(t);
                    }
                Light(c.Light);
            }
            _w.Write(list.FlushedResources.Count);
            foreach (object id in list.FlushedResources) Obj(id);
        }

        // An object: 0 null, -1 the lightmap sentinel, else its id, followed the first time by its label and pixels; -2 and
        // the id of a known object whose pixels changed since they were written (a procedural texture), then the pixels. A
        // render target keeps its object (SetRenderTarget and the stages that sample it must name the same target), so its
        // size-only image, made anew per call, is written once.
        readonly Dictionary<object, UE2TextureImage> _written = new(ReferenceEqualityComparer.Instance);
        void Obj(object o)
        {
            if (o is null) { _w.Write(0); return; }
            if (ReferenceEquals(o, UEMaterialPass.LightmapTexture)) { _w.Write(-1); return; }
            if (_ids.TryGetValue(o, out int id))
            {
                var now = _written[o] is null or { RenderTarget: true } ? null : _image(o);
                if (now is null || ReferenceEquals(now, _written[o])) { _w.Write(id); return; }
                _w.Write(-2); _w.Write(id); Image(_written[o] = now);
                return;
            }
            _ids[o] = id = _ids.Count + 1;
            _w.Write(id); _w.Write(_label(o));
            var img = _written[o] = _image(o);
            _w.Write(img != null);
            if (img != null) Image(img);
        }

        void Image(UE2TextureImage img)
        {
            _w.Write(img.D3DFormat); _w.Write(img.Width); _w.Write(img.Height); _w.Write(img.Faces); _w.Write(img.RenderTarget); _w.Write(img.Mips.Length);
            foreach (var m in img.Mips) { _w.Write(m.Length); _w.Write(m); }
        }

        void Light(UE2SmLight l)
        {
            _w.Write(l != null);
            if (l is null) return;
            _w.Write(l.LightEffect); _w.Write(l.LightCone);
            foreach (float v in new[] { l.R, l.G, l.B, l.Position.x, l.Position.y, l.Position.z, l.Direction.x, l.Direction.y, l.Direction.z, l.Radius, l.Float40 }) _w.Write(v);
            _w.Write(l.Int34); _w.Write(l.Int38);
        }

        void Floats(float[] a) { _w.Write(a?.Length ?? -1); if (a != null) foreach (float f in a) _w.Write(f); }

        void Stream(UE2VertexStream s)
        {
            if (_ids.TryGetValue(s, out int id)) { _w.Write(id); return; }
            _ids[s] = id = _ids.Count + 1;
            _w.Write(id);
            Obj(s.Owner); _w.Write(s.Kind ?? ""); _w.Write(s.Stride); Floats(s.Data);
            _w.Write(s.Components?.Length ?? -1);
            if (s.Components != null) foreach (var c in s.Components) { _w.Write(c.Type); _w.Write(c.Function); }
            _w.Write(s.Revision); Obj(s.CacheId); _w.Write(s.CacheSize); Floats(s.Upload);
        }

        void Index(UE2IndexBuffer b)
        {
            if (_ids.TryGetValue(b, out int id)) { _w.Write(id); return; }
            _ids[b] = id = _ids.Count + 1;
            _w.Write(id);
            Obj(b.Owner); _w.Write(b.Kind ?? "");
            _w.Write(b.Indices?.Length ?? -1);
            if (b.Indices != null) foreach (ushort v in b.Indices) _w.Write(v);
            Obj(b.CacheId); _w.Write(b.Revision); _w.Write(b.IndexSize);
        }

        public void Dispose() { _w.Write('E'); _w.Dispose(); }
    }

    public static class UE2FrameFile
    {
        // The frames of a file in order: (name, the list as Core finished it). Builds data only.
        public static IEnumerable<(string Name, UE2RenderList List)> Read(Stream s)
        {
            using var r = new BinaryReader(s);
            if (r.ReadString() != "UE2FRAME" || r.ReadInt32() != 5) throw new InvalidDataException("not a UE2 frame file (version 5)");
            var objs = new Dictionary<int, object>();
            object Obj()
            {
                int id = r.ReadInt32();
                if (id == 0) return null;
                if (id == -1) return UEMaterialPass.LightmapTexture;
                if (id == -2)   // new pixels of a known object: a new object from here on (earlier frames keep theirs)
                {
                    int known = r.ReadInt32();
                    return objs[known] = new UE2FrameObject { Label = ((UE2FrameObject)objs[known]).Label, Image = ReadImage() };
                }
                if (objs.TryGetValue(id, out object o)) return o;
                var fo = new UE2FrameObject { Label = r.ReadString() };
                objs[id] = fo;
                if (r.ReadBoolean()) fo.Image = ReadImage();
                return fo;
            }
            UE2TextureImage ReadImage()
            {
                var img = new UE2TextureImage { D3DFormat = r.ReadInt32(), Width = r.ReadInt32(), Height = r.ReadInt32(), Faces = r.ReadInt32(), RenderTarget = r.ReadBoolean() };
                img.Mips = new byte[r.ReadInt32()][];
                for (int m = 0; m < img.Mips.Length; m++) img.Mips[m] = r.ReadBytes(r.ReadInt32());
                return img;
            }
            float[] Floats() { int n = r.ReadInt32(); if (n < 0) return null; var a = new float[n]; for (int i = 0; i < n; i++) a[i] = r.ReadSingle(); return a; }
            UE2VertexStream Stream()
            {
                int id = r.ReadInt32();
                if (objs.TryGetValue(id, out object o)) return (UE2VertexStream)o;
                var st = new UE2VertexStream();
                objs[id] = st;
                st.Owner = Obj(); st.Kind = r.ReadString(); st.Stride = r.ReadInt32(); st.Data = Floats();
                int nc = r.ReadInt32();
                if (nc >= 0) { st.Components = new UE2VertexComponent[nc]; for (int i = 0; i < nc; i++) st.Components[i] = new UE2VertexComponent(r.ReadInt32(), r.ReadInt32()); }
                st.Revision = r.ReadInt32(); st.CacheId = Obj(); st.CacheSize = r.ReadInt32(); st.Upload = Floats();
                return st;
            }
            UE2IndexBuffer Index()
            {
                int id = r.ReadInt32();
                if (objs.TryGetValue(id, out object o)) return (UE2IndexBuffer)o;
                var b = new UE2IndexBuffer();
                objs[id] = b;
                b.Owner = Obj(); b.Kind = r.ReadString();
                int n = r.ReadInt32();
                if (n >= 0) { b.Indices = new ushort[n]; for (int i = 0; i < n; i++) b.Indices[i] = r.ReadUInt16(); }
                b.CacheId = Obj(); b.Revision = r.ReadInt32(); b.IndexSize = r.ReadInt32();
                return b;
            }
            for (char tag = r.ReadChar(); tag == 'F'; tag = r.ReadChar())
            {
                string name = r.ReadString();
                var list = new UE2RenderList();
                for (int n = r.ReadInt32(); n > 0; n--)
                {
                    var c = new UE2RenderCommand { Slot = (UE2RenderSlot)r.ReadInt32() };
                    c.I = new int[r.ReadInt32()]; for (int i = 0; i < c.I.Length; i++) c.I[i] = r.ReadInt32();
                    c.F = new float[r.ReadInt32()]; for (int i = 0; i < c.F.Length; i++) c.F[i] = r.ReadSingle();
                    c.Ref = r.ReadByte() == 2 ? Index() : Obj();
                    int ns = r.ReadInt32();
                    if (ns >= 0) { c.Streams = new UE2VertexStream[ns]; for (int i = 0; i < ns; i++) c.Streams[i] = Stream(); }
                    int np = r.ReadInt32();
                    if (np >= 0)
                    {
                        c.Passes = new UEMaterialPass[np];
                        for (int i = 0; i < np; i++)
                        {
                            var p = c.Passes[i] = new UEMaterialPass();
                            for (int k = 0; k < UEMaterialPass.Words; k++) p.W[k] = r.ReadUInt32();
                            for (int k = 0; k < p.Tex.Length; k++) p.Tex[k] = Obj();
                        }
                    }
                    if (r.ReadBoolean())
                    {
                        var l = c.Light = new UE2SmLight { LightEffect = r.ReadByte(), LightCone = r.ReadByte() };
                        l.R = r.ReadSingle(); l.G = r.ReadSingle(); l.B = r.ReadSingle();
                        l.Position = new UEVector(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                        l.Direction = new UEVector(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                        l.Radius = r.ReadSingle(); l.Float40 = r.ReadSingle(); l.Int34 = r.ReadInt32(); l.Int38 = r.ReadInt32();
                    }
                    list.Commands.Add(c);
                }
                for (int n = r.ReadInt32(); n > 0; n--) list.FlushedResources.Add(Obj());
                yield return (name, list);
            }
        }
    }
}
