// HP3 (UE2) skeletal mesh skinning: the vertices a USkeletalMeshInstance hands to the frame (position, normal, UV per
// vertex, 0x20 bytes), from the pose (BoneCoords, +0xbc) and the mesh's inverse reference pose (mesh +0x2d8).
// Ported from the HP3 Engine.dll / Core.dll bodies named above each function (disassembly read; the decompile loses which
// partial sums stay in the x87 registers). x87 at control word 0x027F (53-bit precision, measured live): a register value
// is a double, every store to a float rounds once; which partial sums are stored differs per branch and is followed here.
// Judge: tools/hp3/mesh_judge.py (the real skinning body under unicorn after the real GetFrame).
using System;
using System.Collections.Generic;
using HP1.UEScript;
using HP1.UEScript.Render;

namespace HP1.Core
{
    public static class UE2SkeletalSkin
    {
        // [HP3 Engine 0x1067a6b8]: the weight scale of a skin-stream influence word (bits 12..27 weight, 0..11 bone field)
        const float WeightScale = 3.725347e-09f;

        // Original: Core.dll ?PivotInverse@FCoords@@QBE?AV1@XZ [HP3 0x101333d0]
        public static FCoords PivotInverse(in FCoords c)
        {
            UEVector X = c.X, Y = c.Y, Z = c.Z;
            double det = ((double)Z.y * Y.x - (double)Y.y * Z.x) * X.z;
            det += ((double)Z.x * Y.z - (double)Y.x * Z.z) * X.y;
            det += ((double)Y.y * Z.z - (double)Z.y * Y.z) * X.x;
            double r = 1.0 / det;
            // per output axis: two cofactors in the register, the third stored as a float before the multiply
            static UEVector Row(double a, double b, float c3, double r) => new UEVector((float)(a * r), (float)(b * r), (float)(c3 * r));
            var o = new FCoords
            {
                X = Row((double)Y.y * Z.z - (double)Y.z * Z.y, (double)X.z * Z.y - (double)Z.z * X.y, (float)((double)Y.z * X.y - (double)Y.y * X.z), r),
                Y = Row((double)Y.z * Z.x - (double)Z.z * Y.x, (double)X.x * Z.z - (double)X.z * Z.x, (float)((double)Y.x * X.z - (double)X.x * Y.z), r),
                Z = Row((double)Y.x * Z.y - (double)Y.y * Z.x, (double)X.y * Z.x - (double)X.x * Z.y, (float)((double)Y.y * X.x - (double)Y.x * X.y), r),
            };
            var neg = new UEVector(-c.Origin.x, -c.Origin.y, -c.Origin.z);
            o.Origin = UE2Math.TransformVectorBy(neg, o);
            return o;
        }

        // The mesh's inverse reference pose (mesh +0x2d8), built once by the first GetFrame of any instance of the mesh:
        // per bone the reference rotation / position as FCoords, pivoted by the parent's (bones after the first), inverted.
        // Original: Engine.dll ?GetFrame@USkeletalMeshInstance@@UAEXPAVAActor@@PAVFLevelSceneNode@@PAVFVector@@HAAHK@Z [HP3 0x104f63d0] (inline 0x104f6912..0x104f6a21)
        public static FCoords[] RefPoseInverse(UE2SkeletalMesh mesh)
        {
            if (mesh.RefPoseInverse2D8 != null) return mesh.RefPoseInverse2D8;
            FSkelBone[] bones = mesh.Bones1E0;
            var tmp = new FCoords[bones.Length];
            var inv = new FCoords[bones.Length];
            for (int b = 0; b < bones.Length; b++)
            {
                tmp[b] = UE2SkeletalMeshInstance.QuatCoords(new FAnimQuat { X = bones[b].Float08, Y = bones[b].Float0C, Z = bones[b].Float10, W = bones[b].Float14 },
                                                            new UEVector(bones[b].Float18, bones[b].Float1C, bones[b].Float20));
                if (b > 0) tmp[b] = UE2SkeletalMeshInstance.ApplyPivot(tmp[b], tmp[bones[b].Int34]);
                inv[b] = PivotInverse(tmp[b]);
            }
            return mesh.RefPoseInverse2D8 = inv;
        }

        // A bone's term of a position: ((m.z * z + m.y * y) + m.x * x) + origin, in the register.
        static double P(float[] m, int o, int axis, in FSkelLodItem0C v)
            => ((double)m[o + 3 + axis * 3 + 2] * v.Float08 + (double)m[o + 3 + axis * 3 + 1] * v.Float04) + (double)v.Float00 * m[o + 3 + axis * 3] + m[o + axis];
        // A bone's term of a normal: (nz * m.z + ny * m.y) + nx * m.x.
        static double N(float[] m, int o, int axis, double nx, double ny, double nz)
            => (nz * m[o + 3 + axis * 3 + 2] + ny * m[o + 3 + axis * 3 + 1]) + nx * m[o + 3 + axis * 3];

        // The skinning core: every vertex of LOD `lod` of the stream (until the terminator 0xffffffff) as eight floats
        // (position, normal, U, V bits). The bone field of an influence word is the byte offset of the bone's matrix / 8.
        // Original: Engine.dll not exported: FUN_104edb60 [HP3 0x104edb60] (callers: USkeletalMeshInstance::Render's
        // dynamic stream (instance +0x80, GetStreamData), GetMeshVerts 0x104f5f60, GetMeshVertsAndNormals 0x104f6120,
        // MeshSkinVertsCallback 0x104f6390)
        [ThreadStatic] static Dictionary<int, float[]>[] t_scratch;
        static float[] Scratch(int n, int which = 0)
        {
            var d = (t_scratch ??= new[] { new Dictionary<int, float[]>(), new Dictionary<int, float[]>() })[which];
            if (!d.TryGetValue(n, out float[] a)) d[n] = a = new float[n];
            return a;
        }
        // into: a buffer to write the output into when it is exactly the floats the LOD's stream wrote the last time
        // (SkinFloats; before that the LOD's vertex count x 8) (UE2FrameRecycle: every float of it is written below, as a new
        // array's would be, or it is trimmed / grown into a new array as before); null or another length: a new array
        public static float[] Skin(UE2SkeletalMesh mesh, FCoords[] boneCoords, int lod, float[] into = null)
        {
            FSkelLodModel L = mesh.LodModels1F0[lod];
            FCoords[] refInv = RefPoseInverse(mesh);
            // per bone: bone FCoords (+0xbc) times the inverse reference pose, 12 floats (origin, X, Y, Z)
            // m and cache are scratch of this call (never returned): reused per thread by exact length (the same bounds as a new
            // array), cache cleared to a new array's zeros; m is written whole below
            var m = Scratch(boneCoords.Length * 12);
            for (int b = 0; b < boneCoords.Length; b++)
            {
                FCoords C = boneCoords[b], R = refInv[b];
                int o = b * 12;
                m[o + 0] = (float)((((double)C.X.z * R.Origin.z + (double)C.X.y * R.Origin.y) + (double)R.Origin.x * C.X.x) + C.Origin.x);
                m[o + 1] = (float)((((double)C.Y.z * R.Origin.z + (double)C.Y.y * R.Origin.y) + (double)R.Origin.x * C.Y.x) + C.Origin.y);
                m[o + 2] = (float)((((double)C.Z.z * R.Origin.z + (double)C.Z.y * R.Origin.y) + (double)R.Origin.x * C.Z.x) + C.Origin.z);
                for (int a = 0; a < 3; a++)
                {
                    UEVector c = a == 0 ? C.X : a == 1 ? C.Y : C.Z;
                    m[o + 3 + a * 3 + 0] = (float)((double)(float)((double)(float)((double)c.x * R.X.x) + (float)((double)c.y * R.Y.x)) + (float)((double)c.z * R.Z.x));
                    m[o + 3 + a * 3 + 1] = (float)((double)(float)((double)(float)((double)c.x * R.X.y) + (float)((double)c.y * R.Y.y)) + (float)((double)c.z * R.Z.y));
                    m[o + 3 + a * 3 + 2] = (float)(((double)c.y * R.Y.z + (float)((double)c.x * R.X.z)) + (float)((double)c.z * R.Z.z));
                }
            }
            uint[] s = L.Dwords00;
            FSkelLodItem0C[] vd = L.Items0C;
            int cacheLen = Math.Max(0, L.Int110) * 6 + 6;
            var cache = Scratch(cacheLen, 1);
            Array.Clear(cache);
            int cacheAt = 0, si = 0, vi = 0;
            // the output written in place (the LOD's vertex count, grown if the stream emits more; trimmed at the end)
            int outLen = Math.Max(0, L.Int18) * 8;
            var outv = into is not null && into.Length == (L.SkinFloats > 0 ? L.SkinFloats : outLen) ? into : new float[outLen];
            int outAt = 0;
            double nx = 0, ny = 0, nz = 0;
            void Normal(in FSkelLodItem0C v)
            {
                uint p = v.Dword0C;
                nx = (int)((p & 0x3ff) - 0x1ff); ny = (int)((p >> 10 & 0x3ff) - 0x1ff); nz = (int)((p >> 20 & 0x3ff) - 0x1ff);
            }
            void Emit(float px, float py, float pz, float qx, float qy, float qz, uint u, uint w, bool toCache)
            {
                if (outAt + 8 > outv.Length) Array.Resize(ref outv, Math.Max(8, outv.Length * 2));
                outv[outAt] = px; outv[outAt + 1] = py; outv[outAt + 2] = pz; outv[outAt + 3] = qx; outv[outAt + 4] = qy; outv[outAt + 5] = qz;
                outv[outAt + 6] = BitConverter.UInt32BitsToSingle(u); outv[outAt + 7] = BitConverter.UInt32BitsToSingle(w);
                outAt += 8;
                if (toCache) { cache[cacheAt] = px; cache[cacheAt + 1] = py; cache[cacheAt + 2] = pz; cache[cacheAt + 3] = qx; cache[cacheAt + 4] = qy; cache[cacheAt + 5] = qz; cacheAt += 6; }
            }
            while (si < s.Length && s[si] != 0xffffffffu)
            {
                uint h = s[si];
                uint top = h & 0xf0000000u;
                if (top == 0 || top == 0x80000000u)
                {   // one bone, weight 1 (0x8: also into the cache)                                           [0x104edf50 / 0x104ee2eb]
                    FSkelLodItem0C v = vd[vi++]; Normal(v);
                    int o = (int)(h & 0xfff) * 2;
                    Emit((float)P(m, o, 0, v), (float)P(m, o, 1, v), (float)P(m, o, 2, v),
                         (float)N(m, o, 0, nx, ny, nz), (float)N(m, o, 1, nx, ny, nz), (float)N(m, o, 2, nx, ny, nz), s[si + 1], s[si + 2], top != 0);
                    si += 3;
                }
                else if (h >= 0xf0000000u)
                {   // a vertex already skinned: the cache entry (float index); no vertex data consumed             [0x104ee05a]
                    int c = (int)(h & 0xfffffff);
                    Emit(cache[c], cache[c + 1], cache[c + 2], cache[c + 3], cache[c + 4], cache[c + 5], s[si + 1], s[si + 2], false);
                    si += 3;
                }
                else if ((h & 0xe0000000u) == 0)
                {   // two bones (0x1)                                                                              [0x104ee0b8]
                    uint h1 = s[si + 1];
                    double wa = (double)(int)(h & 0xfffffff) * WeightScale, wb = (double)(int)(h1 & 0xfffffff) * WeightScale;
                    FSkelLodItem0C v = vd[vi++]; Normal(v);
                    int a = (int)(h & 0xfff) * 2, b = (int)(h1 & 0xfff) * 2;
                    double ax = P(m, a, 0, v) * wa;
                    float ay = (float)(P(m, a, 1, v) * wa), az = (float)(P(m, a, 2, v) * wa);
                    float nax = (float)(N(m, a, 0, nx, ny, nz) * wa), nay = (float)(N(m, a, 1, nx, ny, nz) * wa), naz = (float)(N(m, a, 2, nx, ny, nz) * wa);
                    Emit((float)(P(m, b, 0, v) * wb + ax), (float)(P(m, b, 1, v) * wb + ay), (float)(P(m, b, 2, v) * wb + az),
                         (float)(N(m, b, 0, nx, ny, nz) * wb + nax), (float)(N(m, b, 1, nx, ny, nz) * wb + nay), (float)(N(m, b, 2, nx, ny, nz) * wb + naz),
                         s[si + 2], s[si + 3], false);
                    si += 4;
                }
                else if (top == 0x90000000u)
                {   // two bones, into the cache: the second weight and the normal integers stored as floats        [0x104ee44c]
                    uint h1 = s[si + 1];
                    double wa = (double)(int)(h & 0xfffffff) * WeightScale;
                    float wb = (float)((double)(int)(h1 & 0xfffffff) * WeightScale);
                    FSkelLodItem0C v = vd[vi++]; Normal(v);
                    int a = (int)(h & 0xfff) * 2, b = (int)(h1 & 0xfff) * 2;
                    float ax = (float)(P(m, a, 0, v) * wa), ay = (float)(P(m, a, 1, v) * wa), az = (float)(P(m, a, 2, v) * wa);
                    float naz = (float)(N(m, a, 2, nx, ny, nz) * wa), nax = (float)(N(m, a, 0, nx, ny, nz) * wa);
                    double nay = N(m, a, 1, nx, ny, nz) * wa;
                    Emit((float)(P(m, b, 0, v) * wb + ax), (float)(P(m, b, 1, v) * wb + ay), (float)(P(m, b, 2, v) * wb + az),
                         (float)(N(m, b, 0, nx, ny, nz) * wb + nax), (float)(N(m, b, 1, nx, ny, nz) * wb + nay), (float)(N(m, b, 2, nx, ny, nz) * wb + naz),
                         s[si + 2], s[si + 3], true);
                    si += 4;
                }
                else if ((h & 0x70000000u) > 0x10000000u)
                {   // n + 1 bones (n = bits 28..30, 2..7; bit 31: into the cache)                                   [0x104ee6ed]
                    int n = (int)(h >> 28 & 7);
                    FSkelLodItem0C v = vd[vi++]; Normal(v);
                    float w0 = (float)((double)(int)(h & 0xfffffff) * WeightScale);
                    int b0 = (int)(h & 0xfff) * 2;
                    float an0 = (float)(N(m, b0, 0, nx, ny, nz) * w0);
                    double x = P(m, b0, 0, v) * w0;
                    float px = (float)x;
                    float an1 = (float)(N(m, b0, 1, nx, ny, nz) * w0), py = (float)(P(m, b0, 1, v) * w0);
                    float an2 = (float)(N(m, b0, 2, nx, ny, nz) * w0), pz = (float)(P(m, b0, 2, v) * w0);
                    int k = 1;
                    if (n >= 4)
                    {   // unrolled by four [0x104ee85f..0x104eec97]: the weight stored as a float; the accumulators move
                        // between the register and the stack frame by position within the four
                        for (int idx = 4; ;)
                        {
                            float w; int bb;
                            // bone a
                            w = (float)((double)(int)(s[si + k] & 0xfffffff) * WeightScale); bb = (int)(s[si + k] & 0xfff) * 2;
                            x = P(m, bb, 0, v) * w + x;
                            double yReg = P(m, bb, 1, v) * w + py;
                            pz = (float)(P(m, bb, 2, v) * w + pz);
                            an0 = (float)(N(m, bb, 0, nx, ny, nz) * w + an0); an1 = (float)(N(m, bb, 1, nx, ny, nz) * w + an1); an2 = (float)(N(m, bb, 2, nx, ny, nz) * w + an2);
                            // bone b
                            w = (float)((double)(int)(s[si + k + 1] & 0xfffffff) * WeightScale); bb = (int)(s[si + k + 1] & 0xfff) * 2;
                            px = (float)(P(m, bb, 0, v) * w + x);
                            yReg = P(m, bb, 1, v) * w + yReg;
                            double zReg = P(m, bb, 2, v) * w + pz;
                            an0 = (float)(N(m, bb, 0, nx, ny, nz) * w + an0); an1 = (float)(N(m, bb, 1, nx, ny, nz) * w + an1); an2 = (float)(N(m, bb, 2, nx, ny, nz) * w + an2);
                            // bone c
                            w = (float)((double)(int)(s[si + k + 2] & 0xfffffff) * WeightScale); bb = (int)(s[si + k + 2] & 0xfff) * 2;
                            px = (float)(P(m, bb, 0, v) * w + px);
                            py = (float)(P(m, bb, 1, v) * w + yReg);
                            pz = (float)(P(m, bb, 2, v) * w + zReg);
                            an0 = (float)(N(m, bb, 0, nx, ny, nz) * w + an0); an1 = (float)(N(m, bb, 1, nx, ny, nz) * w + an1); an2 = (float)(N(m, bb, 2, nx, ny, nz) * w + an2);
                            // bone d
                            w = (float)((double)(int)(s[si + k + 3] & 0xfffffff) * WeightScale); bb = (int)(s[si + k + 3] & 0xfff) * 2;
                            x = P(m, bb, 0, v) * w + px; px = (float)x;
                            py = (float)(P(m, bb, 1, v) * w + py);
                            pz = (float)(P(m, bb, 2, v) * w + pz);
                            an0 = (float)(N(m, bb, 0, nx, ny, nz) * w + an0); an1 = (float)(N(m, bb, 1, nx, ny, nz) * w + an1); an2 = (float)(N(m, bb, 2, nx, ny, nz) * w + an2);
                            k += 4;
                            idx += 4;
                            if (idx >= n + 1) break;
                        }
                    }
                    if (k < n + 1)
                    {   // the rest one by one [0x104eecb0]: the weight in the register
                        for (; k < n + 1; k++)
                        {
                            double w = (double)(int)(s[si + k] & 0xfffffff) * WeightScale; int bb = (int)(s[si + k] & 0xfff) * 2;
                            x = P(m, bb, 0, v) * w + x;
                            py = (float)(P(m, bb, 1, v) * w + py);
                            pz = (float)(P(m, bb, 2, v) * w + pz);
                            an0 = (float)(N(m, bb, 0, nx, ny, nz) * w + an0); an1 = (float)(N(m, bb, 1, nx, ny, nz) * w + an1); an2 = (float)(N(m, bb, 2, nx, ny, nz) * w + an2);
                        }
                        px = (float)x;
                    }
                    Emit(px, py, pz, an0, an1, an2, s[si + n + 1], s[si + n + 2], (h & 0x80000000u) != 0);
                    si += n + 3;
                }
                else
                    throw new InvalidOperationException($"UE2SkeletalSkin: influence word {h:x8} matches no branch of FUN_104edb60 (unreachable: every top nibble has one)");
            }
            if (outAt != outv.Length) Array.Resize(ref outv, outAt);
            L.SkinFloats = outAt;
            return outv;
        }
    }
}
