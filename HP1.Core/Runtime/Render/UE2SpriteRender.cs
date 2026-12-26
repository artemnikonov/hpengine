// HP3 (UE2) sprite emitter frame output: USpriteEmitter::RenderParticles and its vertex fill, from the HP3 Engine.dll
// disassembly. Output is the FRenderInterface command list (UE2RenderList): the emitter's transform, the owner's
// UParticleMaterial as RenderParticles sets it, one dynamic vertex stream (4 vertices of 32 bytes per live particle:
// position, colour, two UV pairs) and one dynamic index buffer (0,1,2, 2,1,3 per particle), one triangle list.
// USparkEmitter::RenderParticles: a line list of the sparks' paths (UE2SparkRender below).
// Judge: tools/hp3/particle_judge.py (the real RenderParticles under unicorn at the emitter judge's render steps, with a
// recording FRenderInterface whose dynamic stream / index buffer slots call the real GetStreamData / GetContents).
using System;
using System.Collections.Generic;
using HP1.Core;

namespace HP1.UEScript.Render
{
    // The FSceneNode / UViewport inputs a particle draw reads.
    public sealed class UE2ParticleDrawView
    {
        public float[] ScreenToWorld = new float[16];   // FSceneNode +0x154 (row-major FMatrix)
        public UEVector ViewOrigin;                     // FSceneNode +0x194
        public int RendMap;                             // Viewport->Actor +0x5d0
        public bool IsWire;                             // UViewport::IsWire (UE2ViewportModes.IsWire)
        public bool IsLit;                              // UViewport::IsLit [HP3 0x103360f0]: RendMap 5, 7, 8, 0x1e, or 0x10 with Actor +0x5c8
        public bool IsOpenGL;                           // Core GIsOpenGL (0 in the shipped D3D game)
    }

    // AEmitter::ParticleMaterial (+0x468), a UParticleMaterial AEmitter::Initialize constructs; the fields RenderParticles
    // writes before SetMaterial. The command list keeps a copy per SetMaterial (the object is shared by every emitter
    // of the owner and rewritten by the next draw).
    public sealed class UE2ParticleMaterial
    {
        public int ParticleBlending;          // +0x3c  the emitter's DrawStyle
        public int BlendBetweenSubdivisions;  // +0x40  BlendBetweenSubdivisions && !UseRandomSubdivision
        public int RenderTwoSided = 1;        // +0x44  1
        public int UseTFactor;                // +0x48  0
        public object BitmapMaterial;         // +0x4c  the emitter's Texture; null under RendMap 7
        public int AlphaTest;                 // +0x50
        public int AlphaRef;                  // +0x54
        public int ZTest;                     // +0x58
        public int ZWrite;                    // +0x5c
        public int Wireframe;                 // +0x60  UViewport::IsWire
        public bool AcceptsProjectors;        // +0x64 bit 0
        public int NumProjectors;             // +0x68  AEmitter::CheckForProjectors (at most 4)
        public UE2ParticleProjectorInfo[] Projectors = new UE2ParticleProjectorInfo[8];   // +0x6c, 0x4c each
        public UE2ParticleMaterial Snapshot()
        {
            var c = (UE2ParticleMaterial)MemberwiseClone();
            c.Projectors = (UE2ParticleProjectorInfo[])Projectors.Clone();
            return c;
        }
    }

    // ParticleProjectorInfo (0x4c), written by AProjector::UpdateParticleMaterial
    public struct UE2ParticleProjectorInfo
    {
        public object BitmapMaterial;         // +0x0   the projector's ProjTexture when it is a UBitmapMaterial
        public float[] Matrix;                // +0x4   the projector's Matrix (+0x538), copied
        public int Projected;                 // +0x44  FOV != 0
        public int BlendMode;                 // +0x48  FrameBufferBlendingOp
    }

    public static class UE2SpriteRender
    {
        public const string StreamKind = "SpriteParticleVertexStream", IndexKind = "SpriteParticleIndexBuffer";
        static float F(double d) => (float)d;

        // Original: Engine.dll not exported: FUN_10496d20 [HP3 0x10496d20] (thunk 0x10307004; FSceneNode::Deproject: the
        // three calls at the start of USpriteEmitter's vertex fill [0x10503f57..0x10503fc6]). (x·w, y·w, z·w, w) stored as
        // floats, times ScreenToWorld (+0x154): ((x·m0j + y·m1j) + z·m2j) + w·m3j per column, stored.
        public static UEVector Deproject(float[] m, float x, float y, float z, float w)
        {
            float px = F((double)x * w), py = F((double)y * w), pz = F((double)z * w);
            float C(int j) => F((((double)px * m[j] + (double)py * m[4 + j]) + (double)pz * m[8 + j]) + (double)w * m[12 + j]);
            return new UEVector(C(0), C(1), C(2));
        }

        // Original: Core.dll ?GetNonParallel@FVector@@QAE?AV1@XZ [HP3 Core 0x1010baa0]
        // |x| > 0.57 -> (0,1,0); else |y| > 0.57 -> (0,0,1); else (1,0,0) (NaN compares as not greater).
        public static UEVector GetNonParallel(in UEVector v)
        {
            if (Math.Abs(v.x) > 0.57f) return new UEVector(0, 1, 0);
            if (Math.Abs(v.y) > 0.57f) return new UEVector(0, 0, 1);
            return new UEVector(1, 0, 0);
        }

        // Original: Core.dll ??KFCoords@@QBE?AV0@ABVFVector@@@Z [HP3 Core 0x10107540]   a copy, Origin += V (float adds)
        public static FCoords Div(in FCoords c, in UEVector v)
        {
            var r = c; r.Origin = new UEVector(F((double)c.Origin.x + v.x), F((double)c.Origin.y + v.y), F((double)c.Origin.z + v.z));
            return r;
        }

        // Original: Core.dll ?appRound@@YAHM@Z [HP3 Core 0x10118cb0]   _ftol2(floor((double)f + 0.5))
        static int AppRound(float f) => UE2Math.Ftol(Math.Floor((double)f + 0.5));

        static UEVector Scale(in UEVector v, float s) => new UEVector(F((double)v.x * s), F((double)v.y * s), F((double)v.z * s));

        // FSpriteParticleVertexStream (vtable 0x1067b348): Float3 position, colour diffuse, Float2 texcoord 0 and 1; revision 1
        // [HP3 0x10505770], stride 0x20 [0x105057b0]. Its index buffer (vtable 0x1067b304): revision 1 [0x10503e20], index size 2 [0x10503e60].
        // Original: Engine.dll not exported: FUN_105057d0 [HP3 0x105057d0] (vtable 0x1067b348 + 0x18; fills through FUN_105057f0, whose eax 4 is the count)
        static readonly UE2VertexComponent[] StreamComponents = { new(1, 0), new(4, 2), new(2, 4), new(2, 5) };

        // Original: Engine.dll ?RenderParticles@USpriteEmitter@@UAEHPAVFDynamicActor@@PAVFLevelSceneNode@@PAV?$TList@PAVFDynamicLight@@@@PAVFRenderInterface@@@Z [HP3 0x10505950]
        // Returns the number of particles drawn.
        public static int RenderParticles(UE2SpriteEmitter e, UE2ParticleDrawView view, UE2RenderList ri)
        {
            e.MarkRendered();                                  // UParticleEmitter::RenderParticles [0x10464780]
            if (e.Texture == null) return 0;
            int n = 0;
            for (int i = 0; i < e.ActiveParticles; i++) if ((e.Particles[i].Flags & 1) != 0) n++;
            if (n == 0) return 0;
            Begin(e, view, ri, e.BlendBetweenSubdivisions && !e.UseRandomSubdivision);
            ri.SetDynamicStream(0, new UE2VertexStream { Owner = e, Kind = StreamKind, Stride = 32, Data = FillVertexBuffer(e, view), Components = StreamComponents, Revision = 1, InterpDelta = InterpDelta(e, 4) });
            var ib = new UE2IndexBuffer { Owner = e, Kind = IndexKind, Indices = UE2FrameRecycle.FrameUShorts(6 * n, false), Revision = 1 };
            for (int i = 0; i < n; i++)                         // FSpriteParticleIndexBuffer::GetContents [0x10503e80]
            {
                int b = 4 * i; var x = ib.Indices;
                x[6 * i] = (ushort)b; x[6 * i + 1] = (ushort)(b + 1); x[6 * i + 2] = (ushort)(b + 2);
                x[6 * i + 3] = (ushort)(b + 2); x[6 * i + 4] = (ushort)(b + 1); x[6 * i + 5] = (ushort)(b + 3);
            }
            ri.SetDynamicIndexBuffer(ib, UE2RenderList.DynamicBase);
            ri.DrawPrimitive(0, UE2RenderList.DynamicIndexBase, 2 * n, 0, 4 * n - 1);
            return n;
        }

        // NOT ORIGINAL, render only (D-93 "HP3 display interpolation"): per vertex of FillVertexBuffer (`verts` per live particle,
        // in its order: a sprite's four, a spark's 2 NumSegments) the particle's move over the last tick, Location - OldLocation
        // (UpdateParticles sets OldLocation before the move; a spawn or a bounce sets it to Location: no move). Read only.
        internal static float[] InterpDelta(UE2ParticleEmitter e, int verts)
        {
            int live = 0;
            for (int i = 0; i < e.ActiveParticles; i++) if ((e.Particles[i].Flags & 1) != 0) live++;
            var d = UE2FrameRecycle.FrameFloats(3 * verts * live, false); int w = 0;   // every element written below
            for (int i = 0; i < e.ActiveParticles; i++)
            {
                ref FParticle p = ref e.Particles[i];
                if ((p.Flags & 1) == 0) continue;
                float dx = p.Location.x - p.OldLocation.x, dy = p.Location.y - p.OldLocation.y, dz = p.Location.z - p.OldLocation.z;
                for (int k = 0; k < verts; k++) { d[w++] = dx; d[w++] = dy; d[w++] = dz; }
            }
            return d;
        }

        static readonly float[] Identity = { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1 };   // FMatrix::Identity

        // The part the sprite [0x10505a52..0x10505d3c] and spark [0x105035e6..0x105038a2] RenderParticles share: the
        // transform (the owner's rotation then translation for CoordinateSystem 1, else FMatrix::Identity), the owner's
        // ParticleMaterial fields, EnableLighting(0, 1, 0, null, 0, FSphere(0, 0)), SetMaterial.
        internal static void Begin(UE2ParticleEmitter e, UE2ParticleDrawView view, UE2RenderList ri, bool blend)
        {
            Transform(e, ri);
            Material(e, view, ri, blend);
        }

        // `o`: the actor whose rotation and location place the emitter (the Owner; URibbonEmitter's may pass the Owner's Owner).
        internal static void Transform(UE2ParticleEmitter e, UE2RenderList ri, UE2Actor o = null)
        {
            o ??= e.Owner;
            // NOT ORIGINAL, render only (D-93): the owner's placement tagged as this emitter's own transform of that actor
            if (e.CoordinateSystem == 1)
                ri.SetTransform(0, UE2Math.MatMul(UE2Math.RotationMatrix(o.Rotation, UE2TickScratch.M16()), UE2Math.TranslationMatrix(o.Location.x, o.Location.y, o.Location.z, UE2TickScratch.M16()), UE2TickScratch.M16()),
                                new UE2InterpPart(o.Obj ?? (object)o, e, -1));   // SetTransform copies the matrix
            else ri.SetTransform(0, Identity);
        }

        internal static void Material(UE2ParticleEmitter e, UE2ParticleDrawView view, UE2RenderList ri, bool blend)
        {
            UE2ParticleMaterial pm = e.Owner.ParticleMaterial;
            pm.ParticleBlending = e.DrawStyle;
            pm.BitmapMaterial = view.RendMap == 7 ? null : e.Texture;
            pm.BlendBetweenSubdivisions = blend ? 1 : 0;
            pm.RenderTwoSided = 1; pm.UseTFactor = 0;
            pm.AlphaTest = e.AlphaTest ? 1 : 0; pm.AlphaRef = e.AlphaRef;
            pm.AcceptsProjectors = e.AcceptsProjectors;
            pm.ZTest = e.ZTest ? 1 : 0; pm.ZWrite = e.ZWrite ? 1 : 0;
            pm.Wireframe = view.IsWire ? 1 : 0;                // UViewport::IsWire
            ri.EnableLighting(false, true, false, null, false, new FSphere4(0, 0, 0, 0));
            ri.SetMaterial(pm.Snapshot());
        }

        // Original: Engine.dll ?RenderColor@FColor@@QAE?AV1@XZ [HP3 thunk 0x10301e10, body 0x1031c140]   GIsOpenGL: R and B swapped
        public static uint RenderColor(uint c, bool openGL) => openGL ? (c & 0xff00ff00u) | (c >> 16 & 0xff) | (c & 0xff) << 16 : c;

        // Original: Engine.dll not exported: FUN_10503f00 [HP3 0x10503f00] (USpriteEmitter vtable +0x94, called by
        // FSpriteParticleVertexStream::GetStreamData [0x10505900]): the vertices of every live particle, 8 floats each.
        public static float[] FillVertexBuffer(UE2SpriteEmitter e, UE2ParticleDrawView view)
        {
            float[] m = view.ScreenToWorld;
            UEVector a = Deproject(m, 0, 0, 0, 1), b = Deproject(m, 0, -1000, 0, 1);
            var up = new UEVector(F((double)b.x - a.x), F((double)b.y - a.y), F((double)b.z - a.z));
            UEVector c = Deproject(m, 1000, 0, 0, 1);
            double ry = (double)c.y - a.y, rz = (double)c.z - a.z;
            var right = new UEVector(F((double)c.x - a.x), F(ry), F(rz));
            var facing = new UEVector(F(up.z * ry - up.y * rz), F(rz * up.x - (double)up.z * right.x), F((double)up.y * right.x - ry * up.x));
            UEVector cam = view.ViewOrigin;
            UE2Emitter o = e.Owner;
            if (e.CoordinateSystem == 1)
            {
                FCoords inv = UE2Math.Div(UE2Math.Unit, o.Rotation);
                cam = UE2Math.TransformPointBy(cam, Div(inv, o.Location));
                up = UE2Math.TransformVectorBy(up, inv);
                right = UE2Math.TransformVectorBy(right, inv);
                facing = UE2Math.TransformVectorBy(facing, inv);
            }
            UEVector proj = e.RealProjectionNormal;
            if (e.UseRotationFrom == 1 && o != null) proj = UE2Math.TransformVectorBy(proj, UE2Math.Mul(UE2Math.Unit, o.Rotation));
            UE2Math.Normalize(ref up); UE2Math.Normalize(ref right); UE2Math.Normalize(ref facing);

            int live = 0;
            for (int i = 0; i < e.ActiveParticles; i++) if ((e.Particles[i].Flags & 1) != 0) live++;
            var v = UE2FrameRecycle.FrameFloats(32 * live); int w = 0;
            int us = e.TextureUSubdivisions, vs = e.TextureVSubdivisions;
            var scale = e.SubdivisionScale;
            for (int i = 0; i < e.ActiveParticles; i++)
            {
                ref FParticle p = ref e.Particles[i];
                if ((p.Flags & 1) == 0) continue;
                uint color = p.Color;
                float rel = 0;
                if (!(p.MaxLifetime == 0))
                {
                    double r = (double)p.Time / p.MaxLifetime;
                    rel = r < 0 ? 0 : r < 1 ? F(r) : 1;
                }
                byte uda = e.UseDirectionAs;
                UEVector dir, side = default;
                if (uda == 4) dir = proj;
                else
                {
                    dir = new UEVector(F((double)p.Location.x - p.OldLocation.x), F((double)p.Location.y - p.OldLocation.y), F((double)p.Location.z - p.OldLocation.z));
                    UE2Math.Normalize(ref dir);
                    if (uda == 5 || uda == 6)
                        side = new UEVector(F((double)dir.y * proj.z - (double)dir.z * proj.y), F((double)dir.z * proj.x - (double)dir.x * proj.z),
                                            F((double)dir.x * proj.y - (double)dir.y * proj.x));
                    else if (uda != 3)
                    {
                        double dx = (double)p.Location.x - cam.x, dy = (double)p.Location.y - cam.y, dz = (double)p.Location.z - cam.z;
                        side = new UEVector(F(dir.y * dz - dir.z * dy), F(dir.z * dx - dz * dir.x), F(dy * dir.x - dir.y * dx));
                        UE2Math.Normalize(ref side);
                    }
                }
                UEVector axis = facing, U, R;
                switch (uda)
                {
                    case 0: U = Scale(up, p.Size.x); R = Scale(right, p.Size.x); break;
                    case 7: U = Scale(up, p.Size.y); R = Scale(right, p.Size.x); break;
                    case 1: case 5: U = Scale(dir, p.Size.y); R = Scale(side, p.Size.x); break;
                    case 2: case 6: U = Scale(side, p.Size.y); R = Scale(dir, p.Size.x); break;
                    case 3:
                    case 4:
                        {
                            UEVector g = GetNonParallel(dir);
                            double cx = (double)dir.y * g.z - (double)dir.z * g.y, cy = (double)dir.z * g.x - (double)dir.x * g.z;
                            float cz = F((double)dir.x * g.y - (double)dir.y * g.x);
                            U = new UEVector(F(cx * p.Size.y), F(cy * p.Size.y), F((double)cz * p.Size.y));
                            var t = new UEVector(F((double)U.z * dir.y - (double)U.y * dir.z), F((double)dir.z * U.x - (double)U.z * dir.x),
                                                 F((double)U.y * dir.x - (double)dir.y * U.x));
                            UEVector s = UE2Math.SafeNormal(t);
                            R = new UEVector(F((double)p.Size.x * s.x), F((double)p.Size.x * s.y), F((double)p.Size.x * s.z));
                            axis = dir;
                            break;
                        }
                    default: U = default; R = default; break;
                }
                if (e.SpinParticles)
                {
                    double t = (double)p.Time * p.SpinsPerSecond.x;
                    int ang = p.SpinsPerSecond.x < 0 ? 0xffff - (AppRound(F(p.StartSpin.x - t)) & 0xffff) : AppRound(F(t + p.StartSpin.x)) & 0xffff;
                    U = UE2Math.RotateAngleAxis(U, ang, axis);
                    R = UE2Math.RotateAngleAxis(R, ang, axis);
                }

                float u0 = 0, v0 = 0, v1 = 1, u0b = 0, u1b = 1, v0b = 0, v1b = 1;
                double u1 = 1.0;
                if (us != 0 && vs != 0)
                {
                    float du = F(1.0 / us), dv = F(1.0 / vs);
                    if (p.Subdivision != -1)
                        Cell(p.Subdivision, vs, du, dv, out u0, out u1, out v0, out v1);
                    else if (!(p.MaxLifetime == 0))
                    {
                        int total = vs * us, idx;
                        if (e.UseSubdivisionScale) { idx = 0; while (idx < scale.Count && !(rel <= scale[idx])) idx++; }
                        else if (e.SubdivisionEnd != 0)
                        {
                            int k = e.SubdivisionEnd - e.SubdivisionStart; total = k > 1 ? k : 1;
                            idx = UE2Math.Floor(F(total * (double)rel)) + e.SubdivisionStart;
                        }
                        else idx = UE2Math.Floor(F(total * (double)rel));
                        int max = us * vs - 1;
                        if (idx < 0) idx = 0; else if (idx >= max) idx = max;
                        Cell(idx, vs, du, dv, out u0, out u1, out v0, out v1);
                        if (e.BlendBetweenSubdivisions)
                        {
                            double u1bReg;
                            if (idx + 1 == total) { v0b = v0; v1b = v1; u0b = u0; u1bReg = u1; }
                            else
                            {
                                int q = (idx + 1) / vs, rr = (idx + 1) % vs;
                                v0b = F(rr * (double)dv); v1b = F((double)dv + v0b);
                                u0b = F(q * (double)du); u1bReg = (double)du + u0b;
                            }
                            u1b = F(u1bReg);
                            double wt;
                            if (e.UseSubdivisionScale && scale.Count > total)
                            {
                                double s0 = idx != 0 ? scale[idx - 1] : 0.0, s1 = scale[idx];
                                if (1.0 <= s1) s1 = 1.0;
                                wt = ((double)rel - s0) / (s1 - s0);
                            }
                            else
                            {
                                float tt = F(total * (double)rel);
                                wt = (double)tt - UE2Math.Floor(tt);
                            }
                            color = (color & 0x00ffffffu) | (uint)(byte)UE2Math.Ftol(wt * 255.0) << 24;
                        }
                    }
                }
                if (view.IsOpenGL) color = RenderColor(color, true);   // the same swap, inline [0x10504de4..0x10504e13]
                float U1 = F(u1);
                UEVector P = p.Location;
                double ax = (double)P.x - U.x, ay = (double)P.y - U.y, az = (double)P.z - U.z;
                float axf = F(ax), azf = F(az);
                Vert(v, ref w, F(axf - (double)R.x), F(ay - R.y), F(az - R.z), color, u0, v1, u0b, v1b);
                Vert(v, ref w, F(axf + (double)R.x), F(ay + R.y), F(azf + (double)R.z), color, U1, v1, u1b, v1b);
                double bx = (double)P.x + U.x, by = (double)P.y + U.y, bz = (double)P.z + U.z;
                float bxf = F(bx), bzf = F(bz);
                Vert(v, ref w, F(bxf - (double)R.x), F(by - R.y), F(bz - R.z), color, u0, v0, u0b, v0b);
                Vert(v, ref w, F(bxf + (double)R.x), F(by + R.y), F(bzf + (double)R.z), color, U1, v0, u1b, v0b);
            }
            return v;
        }

        // The texture cell of a subdivision index: column idx / VSub, row idx % VSub; the far edges clamp at 1 (> 1 or NaN).
        static void Cell(int idx, int vs, float du, float dv, out float u0, out double u1, out float v0, out float v1)
        {
            int q = idx / vs, r = idx % vs;
            v0 = F(r * (double)dv);
            double s = (double)dv + v0; v1 = s <= 1 ? F(s) : 1f;
            u0 = F(q * (double)du);
            double s2 = (double)du + u0; u1 = s2 <= 1 ? s2 : 1.0;
        }

        static void Vert(float[] v, ref int w, float x, float y, float z, uint color, float u, float vv, float u2, float v2)
        {
            v[w++] = x; v[w++] = y; v[w++] = z; v[w++] = BitConverter.UInt32BitsToSingle(color);
            v[w++] = u; v[w++] = vv; v[w++] = u2; v[w++] = v2;
        }
    }
    public static class UE2EmitterRender
    {
        static readonly int K_Emitters = UEHp3View.Key("Emitters");

        // Original: Engine.dll ?Render@AEmitter@@QAEXPAVFDynamicActor@@PAVFLevelSceneNode@@PAV?$TList@PAVFDynamicLight@@@@PAVFRenderInterface@@@Z [HP3 thunk 0x103046fb, body 0x10469960]
        // FDynamicActor::Render's DT_Particle branch [0x1049cf27..0x1049cf61]. Not yet Initialized (+0x428): Initialize
        // (vtable +0x19c, AEmitter::Initialize: two game-stream draws) and nothing drawn. bDeleteMe (+0x70 bit 0x1000):
        // nothing. UseParticleProjectors (+0x464 bit 0): CheckForProjectors (vtable +0x1a0). Then per Emitters slot that is
        // not null: Owner (+0x40c) = this, PushState, RenderParticles (vtable +0x90) when !Disabled (+0x120 bit 8) and the
        // viewport actor's ShowFlags (+0x5c4) has 0x1000000, PopState. The drawn count only feeds GStats; the bounding-box
        // lines behind Viewport +0x108 [0x10469a51] are not modelled (as FDynamicActor::Render's [0x1049cca1]).
        // The beam's render draws (FRange::GetRand in UBeamEmitter::RenderParticles) take the render stream: the original's
        // one time-seeded rand() stream is shared by game and render; the port keeps the game stream to the game (CLAUDE.md
        // section 2, as HP1 / HP2 particles). Returns null when drawn, else the reason the actor is left undrawn (before any
        // draw: one emitter class without a ported RenderParticles leaves the whole actor out, never a part of it).
        // projectorCheck: the level hash's point check CheckForProjectors makes (UEHp3Projectors.ParticlePointCheck; null: no hash).
        public static string Render(UE2Emitter a, UE2ParticleDrawView view, uint showFlags, UE2RenderList ri, MsvcRandom renderRandom, UE2MeshEmitterInputs mesh,
                                    Func<UEVector, UEVector, uint, IEnumerable<UE2Projector>> projectorCheck = null)
        {
            if (a.Initialized == 0)
            {
                if (a.World is null) return "AEmitter::Render of an emitter bound to no level (SpawnActor or the level tick binds it; Initialize's game stream)";
                a.Initialize();
                return null;
            }
            if (a.bDeleteMe) return null;
            if (UEHp3View.Get(a.Obj, K_Emitters) is System.Collections.IList l)
                foreach (object o in l)
                {
                    UELib.Core.UClass c = o is UEObject eo ? eo.Class : o is UEResourceRef er ? UEClassRegistry.Shared.Find("Engine", er.Class) : null;
                    if (o is null) continue;
                    if (!(UEInterpreter.ClassIsA(c, "SpriteEmitter") || UEInterpreter.ClassIsA(c, "SparkEmitter") || UEInterpreter.ClassIsA(c, "BeamEmitter")
                          || UEInterpreter.ClassIsA(c, "MeshEmitter") || UEInterpreter.ClassIsA(c, "RibbonEmitter")))
                        return $"{c?.Name ?? o.ToString()}::RenderParticles (vtable +0x90) not ported";
                }
            if (a.UseParticleProjectors) UE2ParticleProjectors.CheckForProjectors(a, projectorCheck);   // vtable +0x1a0 [0x104699d0]
            for (int i = 0; i < a.Emitters.Count; i++)
            {
                UE2ParticleEmitter e = a.Emitters[i];
                if (e == null) continue;
                e.Owner = a;
                ri.PushState();
                if (!e.Disabled && (showFlags & 0x1000000) != 0)
                    _ = e switch
                    {
                        UE2SpriteEmitter s => UE2SpriteRender.RenderParticles(s, view, ri),
                        UE2SparkEmitter s => UE2SparkRender.RenderParticles(s, view, ri),
                        UE2BeamEmitter s => UE2BeamRender.RenderParticles(s, view, ri, renderRandom ?? throw new InvalidOperationException("AEmitter::Render: the frame has no render stream")),
                        UE2MeshEmitter s => UE2MeshEmitterRender.RenderParticles(s, view, ri, mesh),
                        UE2RibbonEmitter s => UE2RibbonRender.RenderParticles(s, view, ri),
                        _ => throw new InvalidOperationException($"AEmitter::Render: {e.GetType().Name} passed the class check"),
                    };
                ri.PopState();
            }
            return null;
        }
    }

    public static class UE2SparkRender
    {
        public const string StreamKind = "SparkParticleVertexStream";
        static float F(double d) => (float)d;

        // FSparkParticleVertexStream (vtable 0x1067b1c0): Float3 position, colour diffuse, Float2 texcoord 0; revision 1
        // [HP3 0x10503060], stride 0x18 [0x105030a0].
        // Original: Engine.dll not exported: FUN_105030c0 [HP3 0x105030c0] (vtable 0x1067b1c0 + 0x18)
        static readonly UE2VertexComponent[] StreamComponents = { new(1, 0), new(4, 2), new(2, 4) };

        // Original: Engine.dll ?RenderParticles@USparkEmitter@@UAEHPAVFDynamicActor@@PAVFLevelSceneNode@@PAV?$TList@PAVFDynamicLight@@@@PAVFRenderInterface@@@Z [HP3 0x10503530]
        // A line list: VerticesPerParticle vertices of 24 bytes per live particle, no index buffer.
        public static int RenderParticles(UE2SparkEmitter e, UE2ParticleDrawView view, UE2RenderList ri)
        {
            e.MarkRendered();                                  // UParticleEmitter::RenderParticles [0x10464780]
            if (e.Texture == null) return 0;
            int n = 0;
            for (int i = 0; i < e.ActiveParticles; i++) if ((e.Particles[i].Flags & 1) != 0) n++;
            if (n == 0) return 0;
            UE2SpriteRender.Begin(e, view, ri, false);
            ri.SetDynamicStream(0, new UE2VertexStream
            {
                Owner = e,
                Kind = StreamKind,
                Stride = 24,
                Data = FillVertexBuffer(e, view),
                Components = StreamComponents,
                Revision = 1,
                InterpDelta = UE2SpriteRender.InterpDelta(e, 2 * e.NumSegments)
            });
            ri.SetIndexBuffer(null, 0);
            ri.DrawPrimitive(4, UE2RenderList.DynamicBase, e.PrimitivesPerParticle * n, -1, -1);
            return n;
        }

        // Original: Engine.dll not exported: FUN_105031d0 [HP3 0x105031d0] (FSparkParticleVertexStream::GetStreamData, vtable
        // 0x1067b1c0 + 0x1c): per live particle and segment j < NumSegments a line from the spark's path at
        // t = max(Time - j·TimeBetweenSegments, 0) to the one at j + 1: StartLocation + t·StartVelocity + t·t·Acceleration;
        // colour = FColor::RenderColor, U 0 / 1, V = j / NumSegments. Which sums are stored as floats differs per axis.
        public static float[] FillVertexBuffer(UE2SparkEmitter e, UE2ParticleDrawView view)
        {
            int segs = e.NumSegments;
            float inv = F(1.0 / segs);
            int live = 0;
            for (int i = 0; i < e.ActiveParticles; i++) if ((e.Particles[i].Flags & 1) != 0) live++;
            var v = UE2FrameRecycle.FrameFloats(Math.Max(0, 12 * segs * live)); int w = 0;
            UEVector acc = e.Acceleration;
            for (int i = 0; i < e.ActiveParticles; i++)
            {
                ref FParticle p = ref e.Particles[i];
                if ((p.Flags & 1) == 0) continue;
                ref ParticleSparkData d = ref e.SparkData[i];
                float color = BitConverter.UInt32BitsToSingle(UE2SpriteRender.RenderColor(p.Color, view.IsOpenGL));
                for (int j = 0; j < segs; j++)
                {
                    float jf = j;
                    UEVector a = At(p.Time - (double)jf * d.TimeBetweenSegments, acc, d);
                    UEVector b = At(p.Time - (double)(j + 1) * d.TimeBetweenSegments, acc, d);
                    float vv = F((double)jf * inv);
                    v[w++] = a.x; v[w++] = a.y; v[w++] = a.z; v[w++] = color; v[w++] = 0f; v[w++] = vv;
                    v[w++] = b.x; v[w++] = b.y; v[w++] = b.z; v[w++] = color; v[w++] = 1f; v[w++] = vv;
                }
            }
            return v;
        }

        // [0x10503270..0x10503312] / [0x1050331a..0x105033c2]: t clamped at 0 (`fld 0; fcomp t; test ah,1`: NaN stays).
        static UEVector At(double t, in UEVector acc, in ParticleSparkData d)
        {
            if (t <= 0) t = 0;
            float ax = F(t * acc.x * t), az = F((double)F(t * acc.z) * t);
            double ay = t * acc.y * t;
            float vx = F(t * d.StartVelocity.x + d.StartLocation.x), vz = F((double)F(t * d.StartVelocity.z) + d.StartLocation.z);
            double vy = t * d.StartVelocity.y + d.StartLocation.y;
            return new UEVector(F((double)vx + ax), F(vy + ay), F((double)vz + az));
        }
    }

    public static class UE2BeamRender
    {
        public const string StreamKind = "BeamParticleVertexStream", IndexKind = "RawIndexBuffer";
        // the beam's vertex stream [ctor 0x103edfc0, vtable 0x1066b068]: GetRevision 1 [0x103ee060], GetComponents [0x103ee0c0]
        // Float3 Position, Color Diffuse, Float2 TexCoord0
        static readonly UE2VertexComponent[] StreamComponents = { new(1, 0), new(4, 2), new(2, 4) };
        static float F(double d) => (float)d;

        // Original: Engine.dll ?RenderParticles@UBeamEmitter@@UAEHPAVFDynamicActor@@PAVFLevelSceneNode@@PAV?$TList@PAVFDynamicLight@@@@PAVFRenderInterface@@@Z [HP3 0x103ee160]
        // Per live particle: one draw of DynamicTimeBetweenNoiseRange (when not 0: n = TimeSinceLastDynamicNoise / it, and
        // TimeSinceLastDynamicNoise wraps by it); per sheet and high-frequency point: the dynamic noise (n times a draw of
        // DynamicHFNoiseRange, added INTO the particle's HFPoints, for points strictly inside DynamicHFNoisePointsRange), a
        // side vector = segment x (previous point - camera), normalized, rotated about the segment by 0x8000 / SheetsUsed per
        // sheet, times Size.X; two vertices of 24 bytes (point +/- side, RenderColor, U = BeamTextureUScale * V, V 0 /
        // BeamTextureVScale) and six indices per segment. The transform is set even when nothing is drawn; one triangle list
        // per sheet. The vertex and index arrays are sized for MaxParticles (+0x110), not the drawn particles:
        // FArray::Add(VerticesPerParticle * MaxParticles, 0x18) and TArray<WORD>::Add(IndicesPerParticle * MaxParticles)
        // [0x103ee25e..0x103ee292], so the stream's GetSize [0x103ee080] (Num * 24) and the index buffer's are the whole
        // arrays and GetStreamData [0x103ee100] copies all of it. The tail past the drawn particles is never written (heap
        // memory in the original, zeros here) and no draw reads it (indices and MaxIndex cover the drawn particles only). rand: the stream FRange::GetRand draws from (appFrand; the original's one C rand() stream, the frame
        // owner passes the render stream, CLAUDE.md section 2). Returns the number of particles drawn.
        public static int RenderParticles(UE2BeamEmitter e, UE2ParticleDrawView view, UE2RenderList ri, MsvcRandom rand)
        {
            e.MarkRendered();                                  // UParticleEmitter::RenderParticles [0x10464780]
            if (e.Texture == null) return 0;
            UEVector cam = view.ViewOrigin;
            UE2Emitter o = e.Owner;
            if (e.CoordinateSystem == 1) cam = UE2Math.TransformPointBy(cam, UE2SpriteRender.Div(UE2Math.Div(UE2Math.Unit, o.Rotation), o.Location));
            int hfp = e.HighFrequencyPoints, sheets = e.SheetsUsed, vpp = e.VerticesPerParticle;
            if (hfp < 2) throw new UE2EmitterStop($"BeamEmitter.HighFrequencyPoints = {hfp}: the extrapolated first point reads the next particle's [HP3 0x103ee3a4]");
            var v = UE2FrameRecycle.FrameFloats(6 * vpp * e.MaxParticles);
            var idx = UE2FrameRecycle.FrameUShorts(e.IndicesPerParticle * e.MaxParticles);
            int c = 0, vn = 0, inx = 0;
            for (int i = 0; i < e.ActiveParticles; i++)
            {
                ref FParticle p = ref e.Particles[i];
                if ((p.Flags & 1) == 0) continue;
                int n = 1;
                float t = F(UE2Math.GetRand(rand, e.DynamicTimeBetweenNoiseRange));
                if (!(t == 0))                                 // `fcomp 0; test ah,0x44; jnp`: NaN goes on
                {
                    float ts = e.TimeSinceLastDynamicNoise;
                    n = UE2Math.Ftol((double)ts / t);
                    e.TimeSinceLastDynamicNoise = F(UE2Math.Fmod(ts, t));
                }
                float color = BitConverter.UInt32BitsToSingle(UE2SpriteRender.RenderColor(p.Color, view.IsOpenGL));
                FRange pr = e.DynamicHFNoisePointsRange;
                for (int s = 0; s < sheets; s++)
                {
                    int b = hfp * i;
                    UEVector p0 = e.HFPoints[b].Location, p1 = e.HFPoints[b + 1].Location;
                    var prev = new UEVector(F((double)F(2.0 * p0.x) - p1.x), F((double)F(2.0 * p0.y) - p1.y), F(2.0 * p0.z - p1.z));
                    for (int j = 0; j < hfp; j++)
                    {
                        ref BeamHFPoint h = ref e.HFPoints[b + j];
                        // `fcom Min; test ah,0x41; jne` / `fcomp Max; test ah,5; jp`: Min < j < Max
                        if (n != 0 && j > pr.Min && j < pr.Max)
                        {
                            UEVector r = UE2Math.GetRand(rand, e.DynamicHFNoiseRange);
                            double nf = n;
                            h.Location = new UEVector(F(nf * r.x + h.Location.x), F(nf * r.y + h.Location.y), F(nf * r.z + h.Location.z));
                        }
                        UEVector P = h.Location;
                        var d = new UEVector(F((double)P.x - prev.x), F((double)P.y - prev.y), F((double)P.z - prev.z));
                        var cv = new UEVector(F((double)prev.x - cam.x), F((double)prev.y - cam.y), F((double)prev.z - cam.z));
                        var w = new UEVector(F((double)cv.z * d.y - (double)cv.y * d.z), F((double)cv.x * d.z - (double)cv.z * d.x),
                                             F((double)cv.y * d.x - (double)cv.x * d.y));
                        UE2Math.Normalize(ref w);
                        if (s != 0)
                        {
                            UE2Math.Normalize(ref d);
                            w = UE2Math.RotateAngleAxis(w, 0x8000 / sheets * s, d);
                        }
                        float sz = p.Size.x;
                        w = new UEVector(F((double)w.x * sz), F((double)w.y * sz), F((double)w.z * sz));
                        float u = F((double)e.BeamTextureUScale * h.V);
                        v[vn++] = F((double)w.x + P.x);
                        v[vn++] = F((double)w.y + P.y); v[vn++] = F((double)w.z + P.z); v[vn++] = color; v[vn++] = u; v[vn++] = 0f;
                        v[vn++] = F((double)P.x - w.x); v[vn++] = F((double)P.y - w.y); v[vn++] = F((double)P.z - w.z); v[vn++] = color; v[vn++] = u; v[vn++] = e.BeamTextureVScale;
                        prev = P;
                    }
                    for (int j = 0; j < hfp - 1; j++)             // 16-bit arithmetic [0x103ee64a..0x103ee741]
                    {
                        int q = vpp * c + 2 * (hfp * s + j);
                        foreach (int k in Quad) idx[inx++] = (ushort)(q + k);
                    }
                }
                c++;
            }
            UE2SpriteRender.Transform(e, ri);
            if (c <= 0) return c;
            UE2SpriteRender.Material(e, view, ri, e.BlendBetweenSubdivisions && !e.UseRandomSubdivision);
            // InterpKey: NOT ORIGINAL, render only (D-93): the beam's vertices across ticks (the same drawn count)
            ri.SetDynamicStream(0, new UE2VertexStream
            {
                Owner = e,
                Kind = StreamKind,
                Stride = 24,
                Data = v,
                Components = StreamComponents,
                Revision = 1,
                InterpKey = new UE2InterpPart(o.Obj ?? (object)o, e, c)
            });
            ri.SetDynamicIndexBuffer(new UE2IndexBuffer { Owner = e, Kind = IndexKind, Indices = idx }, UE2RenderList.DynamicBase);
            for (int s = 0; s < sheets; s++)
                ri.DrawPrimitiveAtDynamicIndex(0, e.IndicesPerParticle * c / sheets * s, e.PrimitivesPerParticle * c / sheets, 0, vpp * c - 1);
            return c;
        }

        static readonly int[] Quad = { 0, 1, 2, 1, 3, 2 };
    }
}
