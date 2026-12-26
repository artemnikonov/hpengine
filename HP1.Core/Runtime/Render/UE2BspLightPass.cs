// HP3 (UE2) BSP per-light pass: FBspLightDrawList::Render, the additive pass FBspDrawList::Render draws for each dynamic
// light touching its nodes (after the section's own draw, inside its PushState / PopState). The light's footprint is the
// attenuation texture (process-wide, 64x64) projected on each node's plane by the light vertex stream's second texture
// coordinate; the vertex colour is the light's colour scaled by the plane's distance; the surface material is drawn
// through a process-wide UFinalBlend (FB_Translucent, or FB_Brighten with a mask) so the pass adds light.
// Ported from the HP3 Engine.dll / Core.dll disassembly (Russian EA release) read with the Ghidra decompile.
// Loud refusals (NotSupportedException, CLAUDE.md §4): RendMap 7 (the lighting-only ProxyBitmapMaterial over an
// FSolidColorTexture), a section without a material (the default-material path), a list without a material binder.
using System;
using System.Collections.Generic;
using HP1.Core;

namespace HP1.UEScript.Render
{
    public static class UE2BspLightPass
    {
        // FBspLightAttenuationTexture [ctor HP3 0x104a0cf0, vtable 0x10676338] and FBspQuadraticLightAttenuationTexture
        // [ctor 0x104a1120, vtable 0x10676400]: Size x Size A8R8G8B8 (TEXF_RGBA8), one mip; the pixels are what their
        // GetTextureData writes (Core composes them: the frame carries them as the EnableLighting lightmap's image).
        public sealed class AttenuationTexture
        {
            public readonly bool Quadratic; public readonly int Size; public readonly UE2TextureImage Image;
            public AttenuationTexture(bool quadratic, int size)
            {
                Quadratic = quadratic; Size = size;
                Image = new UE2TextureImage { D3DFormat = UE2TextureData.D3DFMT_A8R8G8B8, Width = size, Height = size, Mips = new[] { Texels(quadratic, size) } };
            }
            public override string ToString() => Quadratic ? "FBspQuadraticLightAttenuationTexture" : "FBspLightAttenuationTexture";
        }

        // Original: Engine.dll not exported: FUN_104a0ef0 [HP3 0x104a0ef0] (FBspLightAttenuationTexture::GetTextureData, the
        //   unwind text; vtable 0x10676338): c = (Size - 1) * 0.5, r = (Size - 2) - c (floats); per texel (x, y) d =
        //   appSqrt((x - c)^2 + (y - c)^2); d >= r: 0, else FColor(FPlane(0.5, 0.5, 0.5, 1) * float(1 - d / r)).
        // Original: Engine.dll not exported: FUN_104a1320 [HP3 0x104a1320] (FBspQuadraticLightAttenuationTexture::
        //   GetTextureData): r2 = float(((Size - 2) - c)^2); f = (x - c)^2 + (y - c)^2; f >= r2: 0, else
        //   FColor(FPlane(1, 1, 1, 1) * float(1.0 - appSqrt(f / r2))).
        // x87 at PC53: the extended intermediates are doubles. FPlane * float [Core] rounds each component to a float.
        static byte[] Texels(bool quadratic, int size)
        {
            var o = new byte[size * size * 4];
            float c = (float)((size - 1) * 0.5), r = (float)((size - 2) - (double)c), r2 = (float)(((size - 2) - (double)c) * ((size - 2) - (double)c));
            int at = 0;
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++, at += 4)
                {
                    double dx = x - (double)c, dy = y - (double)c, f = dx * dx + dy * dy;
                    uint col;
                    if (quadratic)
                    {
                        if (!(f < r2)) col = 0;
                        else { float s = (float)(1.0 - Math.Sqrt(f / r2)); col = UE2Canvas.FColorFromPlane(s, s, s, s); }
                    }
                    else
                    {
                        double d = Math.Sqrt(f);
                        if (!(d < r)) col = 0;
                        else { float s = (float)(1.0 - d / r); float h = (float)(0.5 * s); col = UE2Canvas.FColorFromPlane(h, h, h, s); }
                    }
                    o[at] = (byte)col; o[at + 1] = (byte)(col >> 8); o[at + 2] = (byte)(col >> 16); o[at + 3] = (byte)(col >> 24);
                }
            return o;
        }

        // Process statics of the original: the two textures (constructed on the first call, Size 0x40, guard bits 1 / 2 of
        // [0x1093339c]: [0x10933388] linear, [0x10933374] quadratic), the UFinalBlend [0x10933370] and the UCombiner
        // [0x10933350] (constructed once from their class defaults; the owner supplies those: ClassDefaults).
        static AttenuationTexture s_linear, s_quadratic;
        static UEMaterialNode s_finalBlend, s_combiner;
        // A fresh material node of an Engine class's defaults ("FinalBlend", "Combiner"), as StaticConstructObject makes it.
        public static Func<string, UEMaterialNode> ClassDefaults;
        // the Material class default object's DefaultMaterial (the frame host's; null: none read yet)
        public static UEMaterialNode DefaultMaterial;
        public static void ResetStatics() { s_linear = s_quadratic = null; s_finalBlend = s_combiner = null; }

        // Original: Engine.dll not exported: FUN_104a1c30 [HP3 0x104a1c30] (FBspLightDrawList::Render, the unwind text;
        //   thunk 0x1030a37b, called per light draw list by FBspDrawList::Render at 0x104a2b30)
        // list: the light draw list (its model, section, nodes, triangle count, light); rendMap: Viewport->Actor +0x5d0.
        public static void Render(UE2RenderList ri, UE2Model model, int section, UE2BspLightDrawList list, int rendMap)
        {
            s_linear ??= new AttenuationTexture(false, 0x40);
            s_quadratic ??= new AttenuationTexture(true, 0x40);
            if (list.NumTriangles <= 0) return;
            ri.PushState();
            UE2WalkLight light = list.Light;
            if (light.Effect is 0 or 0xd or 0x14)
            {
                if (ri.Binder is null) throw new NotSupportedException("FBspLightDrawList::Render: the list has no material binder (the FinalBlend's material is read)");
                if (s_finalBlend is null)
                {
                    s_finalBlend = Defaults("FinalBlend");
                    s_finalBlend.V["ZWrite"] = 0;                                    // +0x44 &= ~1
                }
                UEMaterialNode fb = s_finalBlend;
                fb.V["AlphaTest"] = 0; fb.V["AlphaRef"] = 0;                         // +0x44 &= ~4, +0x48 = 0
                if (rendMap == 7) throw new NotSupportedException("FBspLightDrawList::Render: RendMap 7 (the ProxyBitmapMaterial over an FSolidColorTexture, 0x104a1d8b) is not ported");
                object surfMaterial = model.Sections[section].Material24 == 0 ? null : new UE2ModelRef(model, model.Sections[section].Material24);
                UEMaterialNode m = surfMaterial is null ? null : ri.Binder.Node(surfMaterial);
                UEMaterialNode mask = null, material;
                if (m is not null && m.IsA("Shader"))
                {
                    material = m.O("Diffuse");                                       // +0x3c
                    UEMaterialNode opacity = m.O("Opacity");                         // +0x40
                    if (opacity is null) fb.V["FrameBufferBlending"] = 4;
                    else { fb.V["FrameBufferBlending"] = 6; mask = opacity; }
                    if (m.U("OutputBlending") == 1) fb.V["FrameBufferBlending"] = 4; // +0x5c OB_Masked
                }
                else if (m is not null && m.IsA("Texture"))
                {
                    material = m;
                    if (m.B("bAlphaTexture")) { fb.V["FrameBufferBlending"] = 6; mask = m; }          // +0x80 bit 1
                    else if (m.B("bMasked"))                                                           // +0x80 bit 0
                    { fb.V["AlphaTest"] = 1; fb.V["AlphaRef"] = 0x7f; fb.V["FrameBufferBlending"] = 4; mask = m; }
                    else fb.V["FrameBufferBlending"] = 4;
                }
                else if (m is not null && m.IsA("FinalBlend"))
                {
                    material = m.O("Material");                                      // +0x3c
                    if (m.U("FrameBufferBlending") == 2) { fb.V["FrameBufferBlending"] = 6; mask = material; }
                    else fb.V["FrameBufferBlending"] = 4;
                    fb.V["AlphaTest"] = m.U("AlphaTest"); fb.V["AlphaRef"] = m.U("AlphaRef");
                }
                else
                {
                    // no material [0x104a1f6b..0x104a1f95]: CastChecked<UBitmapMaterial>(Cast<UMaterial>(UMaterial::StaticClass()->
                    // GetDefaultObject())->DefaultMaterial (+0x30))
                    material = m ?? (DefaultMaterial is { } dm && dm.IsA("BitmapMaterial") ? dm
                        : throw new NotSupportedException("FBspLightDrawList::Render: the Material default's DefaultMaterial is not a BitmapMaterial (CastChecked fails)"));
                }
                fb.R.Remove("Material");
                if (material is not null) fb.R["Material"] = material;
                if (mask is not null && mask != material)
                {
                    if (s_combiner is null) s_combiner = Defaults("Combiner");
                    SetRef(s_combiner, "Material1", material); SetRef(s_combiner, "Mask", mask);
                    s_combiner.V["CombineOperation"] = 0; s_combiner.V["AlphaOperation"] = 0;
                    fb.R["Material"] = s_combiner;
                }
                ri.EnableLighting(false, true, true, light.Effect == 0x14 ? s_quadratic : s_linear, false, new FSphere4(0, 0, 0, 0));
                ri.SetMaterial(fb);
                ri.SetDynamicStream(0, Stream(model, section, list));
                ri.SetIndexBuffer(null, 0);
                ri.DrawPrimitive(0, UE2RenderList.DynamicBase, list.NumTriangles, -1, -1);
            }
            ri.PopState();
        }

        static UEMaterialNode Defaults(string cls)
            => (ClassDefaults ?? throw new NotSupportedException($"FBspLightDrawList::Render: no {cls} class defaults (UE2BspLightPass.ClassDefaults)"))(cls);
        static void SetRef(UEMaterialNode n, string k, UEMaterialNode v) { if (v is null) n.R.Remove(k); else n.R[k] = v; }

        // FBspLightVertexStream [ctor HP3 0x104a1570, vtable 0x106764d8]: GetSize = NumTriangles * 3 * 0x20 [0x104a1630],
        // GetStride 0x20 [0x104a1650], GetComponents [0x104a1690] (Float3 Position, Color Diffuse, Float2 TexCoord0,
        // Float2 TexCoord1), revision 1.
        static readonly UE2VertexComponent[] Components = { new(1, 0), new(4, 2), new(2, 4), new(2, 5) };

        // Original: Engine.dll not exported: FUN_104a16e0 [HP3 0x104a16e0] (FBspLightVertexStream::GetStreamData)
        // Original: Engine.dll not exported: FUN_104a1b20 [HP3 0x104a1b20] (one vertex)
        // Per node: d = plane . light position - W; r = appSqrt(R^2 - d^2) (the light's circle on the plane); colour =
        // FColor(light colour * s) with alpha 0xff, s = appSqrt(1 - d^2 / R^2) for effect 0x14 else appSqrt(1 - |d| / R);
        // the plane's FindBestAxisVectors; the node's fan as triangles (v0, v2, v1), (v0, v3, v2), ...; a vertex: the
        // section vertex's position and (U, V), the attenuation coordinate ((p - L) . axis * (1 / r) + 1) * 0.5 per axis.
        public static UE2VertexStream Stream(UE2Model model, int section, UE2BspLightDrawList list)
        {
            UE2WalkLight l = list.Light;
            var src = l.Source as UE2DynamicLight ?? throw new NotSupportedException("FBspLightVertexStream: the walk light has no FDynamicLight (Source)");
            FBspVertex[] sv = model.Sections[section].Vertices;
            float[] data = UE2FrameRecycle.FrameFloats(list.NumTriangles * 3 * 8);   // carried by the frame's dynamic stream
            float R2 = (float)((double)l.Radius * l.Radius);
            int o = 0;
            foreach (int iNode in list.Nodes)
            {
                ref FBspNode n = ref model.Nodes[iNode];
                FPlane p = n.Plane;
                double dx = (double)l.Position.z * p.Z + (double)l.Position.y * p.Y + (double)p.X * l.Position.x - p.W;
                float d = (float)dx, d2 = (float)(dx * d);   // fst d, then fmul d on the unrounded st0
                float r = (float)Math.Sqrt((double)R2 - d2);
                float s = l.Effect == 0x14 ? (float)Math.Sqrt(1.0 - (double)d2 / R2) : (float)Math.Sqrt(1.0 - (double)Math.Abs(d) / l.Radius);
                // FPlane(s * +8, s * +0xc, s * +0x10) through FColor, alpha byte 0xff; GIsOpenGL ([0x10965294]) swaps R / B (D3D: 0)
                uint col = UE2Canvas.FColorFromPlane((float)((double)s * src.R), (float)((double)s * src.G), (float)((double)s * src.B), 0f) | 0xff000000u;
                var (ax, ay) = FindBestAxisVectors(new UEVector(p.X, p.Y, p.Z));
                int first = n.Int64, nv = n.NumVertices;
                for (int k = 1; k < nv - 1; k++)
                {
                    // the first triangle (v0, v2, v1); then (v0, v[k+1], v[k]) with v0 and the previous middle vertex copied
                    Vertex(data, o, sv[first], l, ax, ay, r, col); o += 8;
                    Vertex(data, o, sv[first + k + 1], l, ax, ay, r, col); o += 8;
                    Vertex(data, o, sv[first + k], l, ax, ay, r, col); o += 8;
                }
            }
            return new UE2VertexStream { Owner = list, Kind = "BspLightVertexStream", Stride = 0x20, Data = data, Components = Components };
        }

        static void Vertex(float[] o, int at, in FBspVertex v, UE2WalkLight l, UEVector ax, UEVector ay, float r, uint col)
        {
            float inv = (float)(1.0 / r);
            double px = (double)v.Position.x - l.Position.x, py = (double)v.Position.y - l.Position.y, pz = (double)v.Position.z - l.Position.z;
            o[at] = v.Position.x; o[at + 1] = v.Position.y; o[at + 2] = v.Position.z;
            o[at + 3] = BitConverter.UInt32BitsToSingle(col);
            o[at + 4] = v.U; o[at + 5] = v.V;
            o[at + 6] = (float)(((pz * ax.z + py * ax.y + px * ax.x) * inv + 1.0) * 0.5);
            o[at + 7] = (float)(((pz * ay.z + py * ay.y + px * ay.x) * inv + 1.0) * 0.5);
        }

        // Original: Core.dll ?FindBestAxisVectors@FVector@@QAEXAAV1@0@Z [HP3 Core 0x10134030]
        // Original: Core.dll ?SafeNormal@FVector@@QBE?AV1@XZ [HP3 Core 0x101337f0]
        // Axis1 = (1,0,0) when |Z| > |X| and |Z| > |Y|, else (0,0,1); Axis1 = (Axis1 - this * (Axis1 . this)).SafeNormal();
        // Axis2 = Axis1 ^ this. SafeNormal: size^2 < 1e-8: 0, else each * 1 / appSqrt(size^2).
        public static (UEVector X, UEVector Y) FindBestAxisVectors(UEVector n)
        {
            float ax = Math.Abs(n.x), ay = Math.Abs(n.y), az = Math.Abs(n.z);
            UEVector a = az > ax && az > ay ? new UEVector(1, 0, 0) : new UEVector(0, 0, 1);
            double dot = (double)a.z * n.z + (double)a.x * n.x + (double)a.y * n.y;
            var t = new UEVector((float)(a.x - (double)(float)(dot * n.x)), (float)(a.y - (double)(float)(dot * n.y)), (float)(a.z - (double)(float)(dot * n.z)));
            double sq = (double)t.x * t.x + (double)t.y * t.y + (double)t.z * t.z;
            UEVector x;
            if (sq < 1e-08) x = new UEVector(0, 0, 0);
            else
            {
                // fst keeps st0 unrounded for Z; X and Y reload the stored float
                double inv = 1.0 / Math.Sqrt(sq); float sc = (float)inv;
                x = new UEVector((float)((double)sc * t.x), (float)((double)sc * t.y), (float)(inv * t.z));
            }
            var y = new UEVector((float)((double)x.y * n.z - (double)x.z * n.y), (float)((double)x.z * n.x - (double)x.x * n.z), (float)((double)x.x * n.y - (double)x.y * n.x));
            return (x, y);
        }
    }
}
