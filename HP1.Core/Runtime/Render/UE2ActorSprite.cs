// HP3 (D-93) DT_Sprite actor draw: the FDynamicActor::Render sprite branch's body, from the HP3 Engine.dll disassembly
// [0x1049c3c0..0x1049ca2d] (decompile Engine.dll.c:516810; the decompiler lost the four vertex writes, read from the
// disassembly). Output is the FRenderInterface command list (UE2RenderList).
using System;
using HP1.Core;

namespace HP1.UEScript.Render
{
    public static class UE2ActorSprite
    {
        // The game-path inputs: the scene node's screen axes (+0x1a0 / +0x1ac, UE2SceneMatrices.View.ScreenX / ScreenY), the
        // actor's DrawScale (+0x268), DrawScale3D X / Y (+0x26c / +0x270), Location (+0x150), Style (+0x2bc) and Texture (+0x25c,
        // non-null: the caller tests it [0x1049cefd]) as its material node.
        public struct Inputs
        {
            public float[] ScreenX, ScreenY;
            public float DrawScale, DrawScale3DX, DrawScale3DY;
            public UEVector Location;
            public int Style;
            public UEMaterialNode Texture;
        }

        // DAT_109332ac: the one UFinalBlend the sprite draw makes on its first textured call (StaticConstructObject in the
        // transient package: the class defaults) and rewrites per call; a Style the switch does not name leaves the last
        // call's FrameBufferBlending / flags / AlphaRef in place. Process-wide, as the original's static.
        static UE2CanvasFinalBlend s_blend;

        // FDynamicActor's sprite vertex stream [vtable 0x10675f84, built on the stack]: GetRevision 1 [0x10499090], GetSize 0x60
        // [0x104990b0], GetStride 0x18 [0x104990d0], GetComponents [0x104990f0]: Float3 Position, Color Diffuse, Float2 TexCoord0.
        static readonly UE2VertexComponent[] Components = { new(1, 0), new(4, 2), new(2, 4) };

        // Original: not exported: FUN_1049c3c0 [HP3 0x1049c3c0] (FLevelSceneNode this; called by FDynamicActor::Render
        // [HP3 0x1049cf1a] for DT_Sprite with a Texture outside RendMap 0x1e, and by the editor paths 0x1049cf81 / FUN_1049d4b0)
        public static void Render(UE2RenderList ri, in Inputs v, Func<string, UEMaterialNode> classDefaults)
        {
            // [0x1049c3e3..0x1049c47a]: R = (DrawScale * SafeNormal(ScreenX) * DrawScale3D.X * MaterialUSize) / 2; DrawScale * x is
            // stored as float before the DrawScale3D product, y and z stay in the register
            UEVector rn = UE2Math.SafeNormal(new UEVector(v.ScreenX[0], v.ScreenX[1], v.ScreenX[2]));
            double ds = v.DrawScale, sx = v.DrawScale3DX, sy = v.DrawScale3DY;
            float rx = (float)((double)(float)(ds * rn.x) * sx), ry = (float)(ds * rn.y * sx), rz = (float)(ds * rn.z * sx);
            float us = UEMaterialCompiler.MaterialSize(v.Texture, "USize");    // vtable +0x7c, fild -> float
            UEVector r = UE2Math.Div(new UEVector((float)((double)rx * us), (float)((double)ry * us), (float)((double)rz * us)), 2f);
            // [0x1049c480..0x1049c50e]: U = (-SafeNormal(ScreenY) * DrawScale * DrawScale3D.Y * MaterialUSize) / 2 (USize again:
            // the second call is vtable +0x7c too [0x1049c4db]); -z * DrawScale is stored as float, x and y stay in the register
            UEVector un = UE2Math.SafeNormal(new UEVector(v.ScreenY[0], v.ScreenY[1], v.ScreenY[2]));
            float ux = (float)(-(double)un.x * ds * sy), uy = (float)(-(double)un.y * ds * sy), uz = (float)((double)(float)(-(double)un.z * ds) * sy);
            UEVector u = UE2Math.Div(new UEVector((float)((double)ux * us), (float)((double)uy * us), (float)((double)uz * us)), 2f);

            // [0x1049c514..0x1049c5cd]: colour FPlane(1, 1, 1, 1) on the game path (the GIsEditor branches are editor-only);
            // FColor(FPlane) [0x1049c62d]
            uint color = UE2Canvas.FColorFromPlane(1f, 1f, 1f, 1f);

            // [0x1049c632..0x1049c7f3]: a UTexture goes through the static FinalBlend; any other material is drawn as it is
            object material = v.Texture;
            if (v.Texture is not null && v.Texture.IsA("Texture"))
            {
                if (s_blend is null)
                {
                    var d = (classDefaults ?? throw new NotSupportedException("sprite FUN_1049c3c0: no FinalBlend class defaults"))("FinalBlend");
                    s_blend = new UE2CanvasFinalBlend
                    {
                        FrameBufferBlending = (byte)d.U("FrameBufferBlending"),
                        AlphaRef = (byte)d.U("AlphaRef"),
                        Flags44 = (d.B("ZWrite") ? 1u : 0) | (d.B("ZTest") ? 2u : 0) | (d.B("AlphaTest") ? 4u : 0) | (d.B("TwoSided") ? 8u : 0),
                    };
                }
                var fb = s_blend;
                fb.Material = v.Texture;                                      // +0x3c
                fb.Flags44 |= 8;                                              // TwoSided
                bool masked = v.Texture.B("bMasked"), alpha = v.Texture.B("bAlphaTexture");   // +0x80 bit 0 / bit 1
                if (masked || v.Style == 2)                                   // STY_Masked
                { fb.FrameBufferBlending = 0; fb.Flags44 |= 1 | 2 | 4; fb.AlphaRef = 0x7f; }
                else if (alpha)
                { fb.FrameBufferBlending = 2; fb.Flags44 &= ~1u; fb.Flags44 |= 2 | 4; fb.AlphaRef = 0; }
                else
                {
                    int fbb = v.Style switch { 3 => 4, 4 => 1, 6 => 6, 7 => 5, _ => -1 };
                    if (fbb >= 0) { fb.FrameBufferBlending = (byte)fbb; fb.Flags44 &= ~1u; fb.Flags44 |= 2; fb.Flags44 &= ~4u; }
                }
                // the device reads the FinalBlend at SetMaterial; the static changes on the next sprite, so the list keeps a copy
                material = new UE2CanvasFinalBlend { Material = fb.Material, FrameBufferBlending = fb.FrameBufferBlending, Flags44 = fb.Flags44, AlphaRef = fb.AlphaRef };
                fb.Material = null;   // written before every use; kept, it held the texture's level in memory
            }

            // [0x1049c7f3..0x1049c98f]: A = L - R and B = L + R (stored floats), then (A - U, UV 0 0), (B - U, 1 0), (B + U, 1 1),
            // (A + U, 0 1)
            UEVector l = v.Location;
            float ax = l.x - r.x, ay = l.y - r.y, az = l.z - r.z, bx = r.x + l.x, by = r.y + l.y, bz = r.z + l.z;
            float cf = BitConverter.UInt32BitsToSingle(color);
            float[] data =
            {
                ax - u.x, ay - u.y, az - u.z, cf, 0f, 0f,
                bx - u.x, by - u.y, bz - u.z, cf, 1f, 0f,
                u.x + bx, u.y + by, u.z + bz, cf, 1f, 1f,
                u.x + ax, u.y + ay, u.z + az, cf, 0f, 1f,
            };
            // [0x1049c992..0x1049ca1a]: SetDynamicStream(0, stream) -> base; SetTransform(TT_LocalToWorld, FMatrix::Identity);
            // EnableLighting(0, 1, 0, 0, 0, FSphere(0)); SetMaterial; SetIndexBuffer(NULL, 0); DrawPrimitive(PT_TriangleFan, base,
            // 2, -1, -1). No PushState / PopState.
            ri.SetDynamicStream(0, new UE2VertexStream { Owner = v.Texture, Kind = "SpriteVertexStream", Stride = 0x18, Data = data, Components = Components, Revision = 1 });
            ri.SetTransform(0, Identity);
            ri.EnableLighting(false, true, false, null, false, new FSphere4(0f, 0f, 0f, 0f));
            ri.SetMaterial(material);
            ri.SetIndexBuffer(null, 0);
            ri.DrawPrimitive(2, UE2RenderList.DynamicBase, 2, -1, -1);
        }

        static readonly float[] Identity = { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1 };
    }
}
