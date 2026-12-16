// HP3 (D-93 stage 10, render2): a projector on a bStatic static mesh actor - the static mesh projector object AProjector::Attach
// builds on its stack per accepting actor [HP3 0x10494a45..0x10494a56]: per section of the mesh one FStaticProjectorInfo
// (vertices with attenuation, the mesh's first UV stream, indices; clipped to the projector's frustum under bClipStaticMesh)
// appended to the actor's StaticMeshProjectors (+0x250). Ported from the HP3 Engine.dll disassembly (bodies named below).
// x87 at PC53: a register value is a double, a dword store a float.
using System;
using System.Collections.Generic;
using HP1.Core;

namespace HP1.UEScript.Render
{
    // What the body reads of the accepting actor, gathered before Attach writes anything.
    public sealed class UE2StaticMeshProjectorTarget
    {
        public UE2StaticMesh Mesh;                         // AActor +0x44
        public float[] LocalToWorld, WorldToLocal;         // GetActorRenderData +0x8 / +0x48
        public float Determinant;                          // GetActorRenderData +0x88
        // section i's material: GetSkin(i) (vtable +0xa4), else StaticMesh Materials[i].Material (+0x108, 0xc each), else the
        // Material class default object's +0x30
        public Func<int, UEMaterialNode> SectionMaterial;
        public List<UE2StaticProjectorInfo> Projectors;    // AActor +0x250 StaticMeshProjectors
    }

    public static class UE2StaticMeshProjector
    {
        // One vertex of the object's +4 array (0x20 bytes) or of its clip array +0x10 (0x2c bytes; +0x20 / +0x24 / +0x28 the
        // edge's two handles and the plane bit, never read back): world position +0, projector space +0xc (Matrix (+0x24) times
        // (P, 1), w dropped), attenuation +0x18, outcode +0x1c.
        sealed class Vert { public UEVector P; public float Px, Py, Pz, Att; public byte Oc; }

        sealed class Clipper
        {
            public readonly List<Vert> Verts = new(), ClipVerts = new();   // +0x4, +0x10
            public readonly List<int> Map = new();                          // +0x1c: -1 - mesh vertex, or a clip vertex index
            public float Near, Far;                                         // +0x2c, +0x30
            public Vert Get(int h) => h < 0 ? Verts[-(h + 1)] : ClipVerts[h];
            public int Find(int h) { int i = Map.IndexOf(h); if (i != -1) return i; Map.Add(h); return Map.Count - 1; }
        }

        // FMatrix::TransformFPlane: out[j] = ((x M[j] + y M[4 + j]) + z M[8 + j]) + w M[12 + j], each stored.
        static float Col(float x, float y, float z, float w, float[] m, int j)
            => (float)((((double)x * m[j] + (double)y * m[4 + j]) + (double)z * m[8 + j]) + (double)w * m[12 + j]);

        // Original: Engine.dll not exported: FUN_10493560 [HP3 0x10493560] (thunk 0x103084d1; the static mesh projector object's
        //   constructor (AActor*, FProjectorRenderInfo*), only caller AProjector::Attach 0x10494a4b; its destructor FUN_104934e0
        //   [thunk 0x1030991c] frees the three arrays)
        // Dir = RenderInfo->Projector's Rotation.Vector(); the local direction SafeNormal(WorldToLocal * (-Dir, 0)); Near =
        // DrawScale / appTan(FOV * 0.5 * pi / 180) * MaterialUSize(RenderInfo->Material) * 0.5, Far = MaxTraceDistance + Near.
        // Per mesh vertex: P = LocalToWorld * (V, 1), the projector space, the outcode (FUN_1048e760), attenuation = fade *
        // facing as UTerrainSector::AttachProjector's (facing from the vertex normal and the local direction). Per section a
        // new info; per triangle, skipped when its three outcodes share a bit or its attenuations sum to 0; under
        // bClipStaticMesh (+0x408 0x80) with an outcode set, clipped (FUN_10493050), else its three vertices through the map,
        // wound by the determinant's sign (< 0 reversed). No index: the info is freed (the map is kept). Else its vertices
        // (position, attenuation) from the map; Material / TwoSided as UModel::AttachProjector's (MaterialBlendingOp set: the
        // section material); with a material, the UVs of the mesh's first UV stream (a clip vertex, or no UV stream: 0, 0);
        // a RenderInfo reference; appended to the actor's StaticMeshProjectors; the map emptied.
        public static void Attach(UE2StaticMeshProjectorTarget t, UE2ProjectorRenderInfo ri)
        {
            UE2Projector p = ri.Projector ?? throw new InvalidOperationException("RenderInfo->Projector");   // appFailAssert line 0x34c
            if (ri.Material == null) throw new InvalidOperationException("RenderInfo->Material");              // line 0x34d
            UE2StaticMesh mesh = t.Mesh;
            var c = new Clipper();
            UEVector dir = UE2Math.Div(UE2Math.Unit, p.Actor.Rotation).X;   // Core ?Vector@FRotator@@QAE?AVFVector@@XZ
            float[] w2l = t.WorldToLocal, l2w = t.LocalToWorld;
            float nx = -dir.x, ny = -dir.y, nz = -dir.z;
            UEVector ld = UE2Math.SafeNormal(new UEVector(Col(nx, ny, nz, 0f, w2l, 0), Col(nx, ny, nz, 0f, w2l, 1), Col(nx, ny, nz, 0f, w2l, 2)));
            float det = t.Determinant;
            float inv = (float)(1.0 / p.MaxTraceDistance);
            double tan = UEX87Transcendental.AppTan(X87Ext.From((double)p.FOV * 0.5 * 0.017453292519943295)).ToDouble();   // Core ?appTan@@YANN@Z
            c.Near = (float)((double)p.Actor.DrawScale / tan * p.ProjUSize * 0.5);
            c.Far = (float)((double)p.MaxTraceDistance + c.Near);
            UEVector L = p.Actor.Location;
            foreach (FStaticMeshVertex mv in mesh.Vertices)
            {
                UEVector v = mv.Position;
                var x = new Vert { P = new UEVector(Col(v.x, v.y, v.z, 1f, l2w, 0), Col(v.x, v.y, v.z, 1f, l2w, 1), Col(v.x, v.y, v.z, 1f, l2w, 2)) };
                x.Px = Col(x.P.x, x.P.y, x.P.z, 1f, ri.Matrix, 0); x.Py = Col(x.P.x, x.P.y, x.P.z, 1f, ri.Matrix, 1); x.Pz = Col(x.P.x, x.P.y, x.P.z, 1f, ri.Matrix, 2);
                Outcode(c, x);
                double facing = 1.0;
                if ((ri.Flags & 0x10) == 0)
                {
                    UEVector n = mv.Normal;
                    facing = ((double)ld.y * n.y + (double)ld.z * n.z) + (double)ld.x * n.x;
                    if (facing < 0.0 || double.IsNaN(facing)) facing = 0.0;
                }
                double fade = 1.0;
                if ((ri.Flags & 4) != 0)
                {
                    double d = (((double)x.P.x - L.x) * dir.x + ((double)x.P.y - L.y) * dir.y) + ((double)x.P.z - L.z) * dir.z;
                    fade = 1.0 - d * inv;
                    fade = fade < 0.0 ? 0.0 : (fade < 1.0 ? fade : 1.0);
                }
                x.Att = (float)(fade * facing);
                c.Verts.Add(x);
            }
            bool clip = (p.Flags408 & 0x80) != 0;
            ushort[] ib = mesh.IndexBuffer.Indices;
            for (int s = 0; s < mesh.Sections.Length; s++)
            {
                FStaticMeshSection sec = mesh.Sections[s];
                var info = new UE2StaticProjectorInfo();
                for (int k = 0; k < sec.Word10; k++)
                {
                    int i0 = ib[sec.Word08 + 3 * k], i1 = ib[sec.Word08 + 3 * k + 1], i2 = ib[sec.Word08 + 3 * k + 2];
                    Vert v0 = c.Verts[i0], v1 = c.Verts[i1], v2 = c.Verts[i2];
                    if ((v1.Oc & v0.Oc & v2.Oc) != 0) continue;
                    if (((double)v0.Att + v1.Att) + v2.Att == 0.0) continue;
                    if (clip && (v0.Oc | v1.Oc | v2.Oc) != 0)
                    {
                        if (det >= 0f || float.IsNaN(det)) Clip(c, info.Indices, -1 - i0, -1 - i1, -1 - i2);
                        else Clip(c, info.Indices, -1 - i2, -1 - i1, -1 - i0);
                        continue;
                    }
                    if (det >= 0f || float.IsNaN(det))
                    {
                        info.Indices.Add((ushort)c.Find(-1 - i0)); info.Indices.Add((ushort)c.Find(-1 - i1)); info.Indices.Add((ushort)c.Find(-1 - i2));
                    }
                    else
                    {
                        info.Indices.Add((ushort)c.Find(-1 - i2)); info.Indices.Add((ushort)c.Find(-1 - i1)); info.Indices.Add((ushort)c.Find(-1 - i0));
                    }
                }
                if (info.Indices.Count == 0) continue;
                foreach (int h in c.Map) { Vert x = c.Get(h); info.Vertices.Add((x.P, x.Att)); }
                info.Material = null; info.Int2C = 0;
                UEMaterialNode mat = t.SectionMaterial(s);
                if (ri.MaterialBlendingOp != 0) info.Material = mat;
                else if (mat != null) info.Material = UE2ProjectorAttach.ProjectedBase(mat, out info.Int2C);
                if (info.Material != null)
                {
                    FStaticMeshUV[] uv = mesh.UVStreams.Length != 0 ? mesh.UVStreams[0].UVs : null;
                    foreach (int h in c.Map) info.UVs.Add(uv != null && h < 0 ? (uv[-(h + 1)].U, uv[-(h + 1)].V) : (0f, 0f));
                }
                ri.RefCount++;
                info.RenderInfo = ri;
                t.Projectors.Add(info);
                c.Map.Clear();
            }
        }

        // Original: Engine.dll not exported: FUN_1048e760 [HP3 0x1048e760] (thunk 0x10305e07; ecx the object, the vertex)
        // 1 px < -0.001, 2 px > pz + 0.001, 4 py < -0.001, 8 py > pz + 0.001 (pz + 0.001 kept in the register), 0x10 Near -
        // 0.001 > pz, 0x20 Far + 0.001 < pz; an unordered compare sets no bit.
        static void Outcode(Clipper c, Vert v)
        {
            const float e = 0.001f;   // [0x10667aa0]; -0.001 [0x106759e0]
            int o = 0;
            if (v.Px < -e) o |= 1;
            double z = (double)v.Pz + e;
            if (z < v.Px) o |= 2;
            if (v.Py < -e) o |= 4;
            if (z < v.Py) o |= 8;
            if ((double)c.Near - e > v.Pz) o |= 0x10;
            if ((double)c.Far + e < v.Pz) o |= 0x20;
            v.Oc = (byte)o;
        }

        // Original: Engine.dll not exported: FUN_10493050 [HP3 0x10493050] (thunk 0x103049ee; ecx the object, (indices, h0, h1, h2))
        // Returns when the three outcodes share a bit. The triangle as a polygon of handles, cut by each plane bit 1, 2, 4, 8,
        // 0x10, 0x20 in turn (stopping when nothing is left): per edge (previous, current) the current kept when inside, and
        // the intersection (FUN_10492350) added when exactly one end is outside, before the current. Then a fan (h[0], h[k - 1],
        // h[k]), every handle through the map.
        static void Clip(Clipper c, List<ushort> indices, int h0, int h1, int h2)
        {
            if ((c.Get(h0).Oc & c.Get(h1).Oc & c.Get(h2).Oc) != 0) return;
            var src = new List<int> { h0, h1, h2 };
            var dst = new List<int>();
            for (int b = 0; b < 6; b++)
            {
                byte bit = (byte)(1 << b);
                dst.Clear();
                int prev = src.Count > 0 ? src[^1] : 0;
                foreach (int cur in src)
                {
                    bool curOut = (c.Get(cur).Oc & bit) != 0, prevOut = (c.Get(prev).Oc & bit) != 0;
                    if (curOut) { if (!prevOut) dst.Add(Intersect(c, prev, cur, bit)); }
                    else { if (prevOut) dst.Add(Intersect(c, prev, cur, bit)); dst.Add(cur); }
                    prev = cur;
                }
                (src, dst) = (dst, src);
                if (src.Count == 0) break;
            }
            if (src.Count == 0) return;
            int a = c.Find(src[0]), last = c.Find(src[1]);
            for (int k = 2; k < src.Count; k++)
            {
                indices.Add((ushort)a); indices.Add((ushort)last);
                last = c.Find(src[k]);
                indices.Add((ushort)last);
            }
        }

        // Original: Engine.dll not exported: FUN_10492350 [HP3 0x10492350] (thunk 0x1030cc93; ecx the object, (h0, h1, bit))
        // A new clip vertex: the plane of the bit (1: SafeNormal(-1, 0, 0), 2: SafeNormal(1, 0, -1), 4: SafeNormal(0, -1, 0), 8:
        // SafeNormal(0, 1, -1), all W 0; 0x10: (0, 0, -1, -Near); 0x20: (0, 0, 1, Far)), the distances d = (Y y + Z z) + X x - W
        // of both ends' projector space, t = d0 * (-1 / (d1 - d0)) in the register; the differences end - start stored as floats;
        // position and projector space x, y = delta * t + start, z = (stored delta * t) + start; attenuation delta * t + start;
        // then its outcode. Returns its index.
        static int Intersect(Clipper c, int h0, int h1, byte bit)
        {
            Vert s = c.Get(h0), e = c.Get(h1);
            UEVector n; float W = 0f;
            switch (bit)
            {
                case 1: n = UE2Math.SafeNormal(new UEVector(-1f, 0f, 0f)); break;
                case 2: n = UE2Math.SafeNormal(new UEVector(1f, 0f, -1f)); break;
                case 4: n = UE2Math.SafeNormal(new UEVector(0f, -1f, 0f)); break;
                case 8: n = UE2Math.SafeNormal(new UEVector(0f, 1f, -1f)); break;
                case 0x10: n = new UEVector(0f, 0f, -1f); W = -c.Near; break;
                case 0x20: n = new UEVector(0f, 0f, 1f); W = c.Far; break;
                default: throw new InvalidOperationException($"FUN_10492350: plane bit {bit}");
            }
            float dx = (float)((double)e.P.x - s.P.x), dy = (float)((double)e.P.y - s.P.y), dz = (float)((double)e.P.z - s.P.z);
            float dpx = (float)((double)e.Px - s.Px), dpy = (float)((double)e.Py - s.Py), dpz = (float)((double)e.Pz - s.Pz);
            float da = (float)((double)e.Att - s.Att);
            double d0 = (((double)n.y * s.Py + (double)n.z * s.Pz) + (double)n.x * s.Px) - W;
            double d1 = (((double)n.y * e.Py + (double)n.z * e.Pz) + (double)n.x * e.Px) - W;
            double t = d0 * (-1.0 / (d1 - d0));
            var x = new Vert
            {
                P = new UEVector((float)(dx * t + s.P.x), (float)(dy * t + s.P.y), (float)((double)(float)(dz * t) + s.P.z)),
                Px = (float)(dpx * t + s.Px),
                Py = (float)(dpy * t + s.Py),
                Pz = (float)((double)(float)(dpz * t) + s.Pz),
                Att = (float)(t * da + s.Att),
            };
            int idx = c.ClipVerts.Count;
            c.ClipVerts.Add(x);
            Outcode(c, x);
            return idx;
        }
    }
}
