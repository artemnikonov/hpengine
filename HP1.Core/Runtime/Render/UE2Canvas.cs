// HP3 (UE2) canvas primitives: UCanvas::DrawTile and the FCanvasUtil batcher behind it (ScreenToClip, DrawTile,
// BeginPrimitive, Flush), recording the FRenderInterface calls into Core's UE2RenderList (UE2RenderInterface.cs). The
// batched vertices are the canvas util's own vertex stream (GetStreamData: 0x18 bytes per vertex, X Y Z, FColor, U V).
// Ported from the HP3 Engine.dll / Core.dll bodies named above each function (disassembly read). x87 at control word
// 0x027F: a register value is a double, a store to a float rounds once.
// Judge: tools/hp3/canvas_judge.py (the real bodies under unicorn with a recording FRenderInterface).
using System;
using System.Collections.Generic;
using HP1.UEScript;

namespace HP1.UEScript.Render
{
    // How UCanvas::DrawTile classifies its material (UObject::IsA against the classes named).
    public enum UE2CanvasMaterialKind { Texture, CombinerShaderOrFinalBlend, Other }

    // The UFinalBlend UCanvas::DrawTile draws textures through ([HP3 0x107e4718], constructed once on the first texture
    // tile; its starting fields are the class defaults of Engine.FinalBlend, the owner passes them in).
    public sealed class UE2CanvasFinalBlend
    {
        public object Material;              // +0x3c (UModifier.Material)
        public byte FrameBufferBlending;     // +0x40
        public uint Flags44;                 // +0x44: ZWrite 1, ZTest 2, AlphaTest 4, TwoSided 8
        public byte AlphaRef;                // +0x48
        public override string ToString()
        {
            ulong key = (ulong)Flags44 << 16 | (ulong)FrameBufferBlending << 8 | AlphaRef;
            if (!s_texts.TryGetValue(key, out string t)) s_texts.TryAdd(key, t = $"FinalBlend({FrameBufferBlending},{Flags44:x},{AlphaRef})");
            return t;
        }
        // the text per (flags, blending, alpha ref), made once (a copy is made per canvas flush and named in every frame)
        static readonly System.Collections.Concurrent.ConcurrentDictionary<ulong, string> s_texts = new();
    }

    // FCanvasUtil: one per canvas frame. The vertex stream it hands SetDynamicStream is itself.
    public sealed class UE2CanvasUtil
    {
        public readonly float[] ScreenToClip;       // +0x58
        public int PrimitiveType;                   // +0x8
        public object Material;                     // +0xc
        public int NumPrimitives;                   // +0x10
        public readonly UE2RenderList RI;           // +0x14
        public readonly List<float> Vertices;           // +0x98: X, Y, Z, FColor bits, U, V per vertex
        public readonly bool OpenGL;                // GIsOpenGL [Core export]: FColor channel order and the half-pixel offset
        // NOT ORIGINAL (UE2HudAnchor, DECISIONS 2026-12-12 "HP3 HUD on wide screens"): the HUD's wide-screen layout holds each
        // group's batches and places them when the group ends; null in the original.
        public UE2HudAnchor Anchor;
        // NOT ORIGINAL (DECISIONS 2026-12-13 "HP3 HUD shadow text: 1 screen pixel"): added to every vertex x / y DrawTile writes,
        // in canvas units; set only around the shadow copy of Canvas.DrawShadowText (UEPortScriptOverrides), 0 otherwise.
        public float Nudge;

        // Original: Engine.dll ??0FCanvasUtil@@QAE@PAVFRenderTarget@@PAVFRenderInterface@@@Z [HP3 thunk 0x1030bf6e, body 0x104b78d0]
        // sizeX / sizeY: the render target's vtable +0x1c / +0x20. ScreenToClip = T * S, T the translation (-W/2 - 0.5,
        // -H/2 - 0.5) (D3D; OpenGL without the 0.5), S = diag(2/W, -2/H, 1, 1) (FMatrix::operator* [Core]).
        // originX (NOT ORIGINAL, 0 in the original): the canvas's x origin on the target, the port's 4:3 GUI region (UE2GuiRegion).
        // scale (NOT ORIGINAL, 1 in the original; D-44 Interface Size, UE2Gui.InterfaceScale): a canvas unit is `scale` target
        // pixels, ScreenToClip = diag(scale, scale, 1, 1) * T * S; the target size and originX stay in pixels.
        public readonly int Scale;
        // vertexFloats (allocation only): the vertex list's initial capacity
        public UE2CanvasUtil(int sizeX, int sizeY, UE2RenderList ri, bool openGL = false, int originX = 0, int scale = 1, int vertexFloats = 0)
        {
            RI = ri; OpenGL = openGL; Scale = scale; Vertices = new List<float>(vertexFloats);
            float w = sizeX, h = sizeY;
            float[] s = { (float)(2.0 / w), 0, 0, 0, 0, (float)(-2.0 / h), 0, 0, 0, 0, 1, 0, 0, 0, 0, 1 };
            float tx = openGL ? (float)((double)w * -0.5) : (float)((double)w * -0.5 - 0.5 + originX);
            float ty = openGL ? (float)((double)h * -0.5) : (float)((double)h * -0.5 - 0.5);
            if (openGL) throw new NotSupportedException("FCanvasUtil: the OpenGL ScreenToClip branch is not read");
            float[] t = { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, tx, ty, 0, 1 };
            ScreenToClip = UE2Math.MatMul(t, s);
            if (scale != 1) ScreenToClip = UE2Math.MatMul(new float[] { scale, 0, 0, 0, 0, scale, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1 }, ScreenToClip);
        }

        // Allocation only: a canvas util as the constructor above makes it for the same target and list as `like`, sharing its
        // ScreenToClip (never written after the constructor), the vertex list sized for vertexFloats at once
        public UE2CanvasUtil(UE2CanvasUtil like, int vertexFloats)
        {
            RI = like.RI; OpenGL = like.OpenGL; Scale = like.Scale; ScreenToClip = like.ScreenToClip; Vertices = new List<float>(vertexFloats);
        }

        // Original: Engine.dll ?BeginPrimitive@FCanvasUtil@@QAEXW4EPrimitiveType@@PAVUMaterial@@@Z [HP3 thunk 0x10304bb0, body 0x104b6bd0]
        public void BeginPrimitive(int type, object material)
        {
            if (PrimitiveType != type || !ReferenceEquals(Material, material))
            {
                Flush();
                PrimitiveType = type; Material = material;
            }
        }

        // Float3 position, colour diffuse, Float2 texcoord 0; GetRevision answers 1 [HP3 0x104b4000], GetStride 0x18 [0x104b4040]
        // Original: Engine.dll ?GetComponents@FCanvasUtil@@UAEHPAUFVertexComponent@@@Z [HP3 thunk 0x10308887, body 0x104b4060]
        static readonly UE2VertexComponent[] StreamComponents = { new(1, 0), new(4, 2), new(2, 4) };

        // Original: Engine.dll ?Flush@FCanvasUtil@@QAEXXZ [HP3 thunk 0x103069bf, body 0x104b6a00]
        public void Flush()
        {
            if (NumPrimitives <= 0) return;
            if (Anchor != null && Anchor.Hold(this)) { Vertices.Clear(); NumPrimitives = 0; return; }
            Emit(PrimitiveType, Material, Vertices.ToArray(), NumPrimitives);
            Vertices.Clear();
            NumPrimitives = 0;
        }

        // Flush's draw of one batch (the vertices, its material and primitive type).
        internal void Emit(int primitiveType, object material, float[] data, int numPrimitives)
        {
            RI.PushState();
            RI.SetDistanceFog(false, 0f, 0f, 0xff000000u);
            RI.SetTransform(0, Identity);
            RI.SetTransform(1, Identity);
            RI.SetTransform(2, ScreenToClip);
            var stream = new UE2VertexStream { Owner = this, Kind = "CanvasUtil", Stride = 0x18, Data = data, Components = StreamComponents, Revision = 1 };
            RI.SetDynamicStream(0, stream);
            RI.EnableLighting(false, true, false, null, false, new FSphere4(0, 0, 0, 0));
            // the device reads the material's fields here; the canvas FinalBlend changes after this call, so the list keeps a copy
            RI.SetMaterial(CopyOf(material));
            RI.SetIndexBuffer(null, 0);
            RI.SetCullMode(2);
            RI.DrawPrimitive(primitiveType, UE2RenderList.DynamicBase, numPrimitives, 0, data.Length / 6 - 1);
            RI.PopState();
        }

        internal static object CopyOf(object material) => material is UE2CanvasFinalBlend fb
            ? new UE2CanvasFinalBlend { Material = fb.Material, FrameBufferBlending = fb.FrameBufferBlending, Flags44 = fb.Flags44, AlphaRef = fb.AlphaRef }
            : material;

        // The material's vtable +0x7c / +0x80. The canvas FinalBlend's are UModifier's [HP3 thunks 0x10309e21 / 0x1030af5b,
        // bodies 0x1032a490 / 0x1032a4b0]: the modified material's size, 0 without one.
        // Original: Engine.dll ?MaterialUSize@UModifier@@UAEHXZ [HP3 thunk 0x10309e21, body 0x1032a490]
        // Original: Engine.dll ?MaterialVSize@UModifier@@UAEHXZ [HP3 thunk 0x1030af5b, body 0x1032a4b0]
        internal static (int, int) MaterialSize(object m, Func<object, (int u, int v)> materialSize)
            => m is UE2CanvasFinalBlend fb ? (fb.Material != null ? MaterialSize(fb.Material, materialSize) : (0, 0)) : materialSize(m);

        static readonly float[] Identity = { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1 };

        // Original: Engine.dll ?DrawTile@FCanvasUtil@@QAEXMMMMMMMMMPAVUMaterial@@VFColor@@@Z [HP3 thunk 0x1030a844, body 0x104b6c90]
        // materialSize: the material's vtable +0x7c / +0x80 (MaterialUSize / MaterialVSize); a null material counts as 1 x 1.
        public void DrawTile(float x1, float y1, float x2, float y2, float u1, float v1, float u2, float v2, float z,
            object material, uint color, Func<object, (int u, int v)> materialSize)
        {
            if (OpenGL) color = (color & 0xff00ff00u) | ((color >> 16) & 0xff) | ((color & 0xff) << 16);
            Anchor?.Enter(this);
            BeginPrimitive(0, material);
            Anchor?.Added(Vertices.Count, x1, y1, x2, y2);
            (int us, int vs) = material != null ? MaterialSize(material, materialSize) : (1, 1);
            float iu = (float)(1.0 / us), iv = (float)(1.0 / vs);
            void V(float x, float y, float u, float v)
            {
                Vertices.Add(x + Nudge); Vertices.Add(y + Nudge); Vertices.Add(z); Vertices.Add(BitConverter.UInt32BitsToSingle(color));
                Vertices.Add((float)((double)iu * u)); Vertices.Add((float)((double)iv * v));
            }
            V(x1, y1, u1, v1); V(x2, y1, u2, v1); V(x2, y2, u2, v2);
            V(x1, y1, u1, v1); V(x2, y2, u2, v2); V(x1, y2, u1, v2);
            NumPrimitives += 2;
        }
    }

    // UCanvas's state UCanvas::DrawTile reads, and the statics it keeps across calls.
    public sealed partial class UE2Canvas
    {
        public float SpaceX, SpaceY;                // +0x30, +0x34
        public float OrgX, OrgY, ClipX, ClipY;      // +0x38, +0x3c, +0x40, +0x44
        public float CurX, CurY, Z;                 // +0x48, +0x4c, +0x50
        public byte Style;                          // +0x54
        public float CurYL;                         // +0x58
        public uint DrawColor;                      // +0x5c (FColor bits: B, G, R, A)
        public UE2CanvasUtil Util;                  // +0xa0 pCanvasUtil
        // statics [HP3 0x107e4718 / 0x107e4714 / 0x107e4710]: process-wide in the original (one canvas at a time)
        public static UE2CanvasFinalBlend TileBlend;
        static byte s_lastStyle; static object s_lastTexture;
        public static void ResetStatics(UE2CanvasFinalBlend initial) { TileBlend = initial; s_lastStyle = 0; s_lastTexture = null; }

        // Original: Engine.dll ??0FColor@@QAE@ABVFPlane@@@Z [HP3 thunk 0x10305664, body 0x10347870] (per channel
        // Clamp(appFloor(float(c * 255)), 0, 255); bytes B, G, R, A)
        public static uint FColorFromPlane(float r, float g, float b, float a)
        {
            static uint C(float c) { int v = UE2Math.Floor((float)((double)c * 255.0)); return (uint)(v < 0 ? 0 : v >= 0xff ? 0xff : v); }
            return C(b) | C(g) << 8 | C(r) << 16 | C(a) << 24;
        }

        // Original: Engine.dll ?Plane@FColor@@QBE?AVFPlane@@XZ [HP3 thunk 0x10303c83, body 0x1031c0c0] (each channel
        // float(c * [0x106521b8]), the float nearest 1/255)
        public static (float r, float g, float b, float a) PlaneFromFColor(uint c)
        {
            const float k = 0.003921568859368563f;
            return ((float)((double)((c >> 16) & 0xff) * k), (float)((double)((c >> 8) & 0xff) * k),
                    (float)((double)(c & 0xff) * k), (float)((double)(c >> 24) * k));
        }

        // Original: Engine.dll ?execDrawTile@UCanvas@@QAEXAAUFFrame@@QAX@Z [HP3 thunk 0x103044e4, body 0x103f5b80]
        // (the parameters already read; a null material logs "DrawTile: Missing Material" and draws nothing)
        public void ExecDrawTile(object material, float xl, float yl, float u, float v, float ul, float vl,
            Func<object, UE2CanvasMaterialKind> kind, Func<object, (int u, int v)> materialSize)
        {
            if (material == null) return;
            if (Style != 0)
                DrawTile(material, OrgX + CurX, OrgY + CurY, xl, yl, u, v, ul, vl, Z, PlaneFromFColor(DrawColor), kind, materialSize);
            CurX = (float)(((double)SpaceX + CurX) + xl);
            if (CurYL < yl) CurYL = yl;
        }

        // Original: Engine.dll ?execDrawTileClipped@UCanvas@@QAEXAAUFFrame@@QAX@Z [HP3 thunk 0x10301aa0, body 0x103f63d0]
        // (the parameters already read). The tile is cut at the canvas's left / top (Cur < 0) and at ClipX / ClipY - Cur,
        // the texture window shrinking with it; nothing happens unless XL > 0 and YL > 0.
        public void ExecDrawTileClipped(object material, float xl, float yl, float u, float v, float ul, float vl,
            Func<object, UE2CanvasMaterialKind> kind, Func<object, (int u, int v)> materialSize)
        {
            if (material == null) return;                        // "DrawTileClipped: Missing Material"
            if (!(xl > 0f) || !(yl > 0f)) return;
            if (CurX < 0f)
            {
                double t = (double)CurX / xl * ul;
                u = (float)(u - t); ul = (float)(t + ul);
                xl = (float)((double)xl + CurX); CurX = 0f;
            }
            if (CurY < 0f)
            {
                double t = (double)vl / yl * CurY;
                v = (float)(v - t); vl = (float)(t + vl);
                yl = (float)((double)yl + CurY); CurY = 0f;
            }
            double cw = (double)ClipX - CurX;
            if (xl > cw) { ul = (float)(((cw - xl) / xl + 1.0) * ul); xl = (float)cw; }
            double ch = (double)ClipY - CurY;
            if (yl > ch) { vl = (float)(((ch - yl) / yl + 1.0) * vl); yl = (float)ch; }
            if (Style != 0)
                DrawTile(material, OrgX + CurX, OrgY + CurY, xl, yl, u, v, ul, vl, Z, PlaneFromFColor(DrawColor), kind, materialSize);
            CurX = (float)(((double)SpaceX + CurX) + xl);
            if (CurYL < yl) CurYL = yl;
        }

        // The colour the tile virtuals pass to DrawTile: FColor::operator FPlane [HP3 thunk 0x10303189, body 0x1031c190],
        // the same instructions as FColor::Plane [0x1031c0c0].
        (float, float, float, float) TileColor() => PlaneFromFColor(DrawColor);

        // Original: Engine.dll ?DrawTileBound@UCanvas@@UAEXPAVUMaterial@@MMMM@Z [HP3 thunk 0x103073ab, body 0x103f7480]
        // A null material is logged ("DrawTileBound: Missing Material") and the call goes on; drawn when Style != 0.
        public void DrawTileBound(object material, float left, float top, float width, float height,
            Func<object, UE2CanvasMaterialKind> kind, Func<object, (int u, int v)> materialSize)
        {
            if (Style == 0) return;
            DrawTile(material, left, top, width, height, 0, 0, width, height, 0, TileColor(), kind, materialSize);
        }

        // Original: Engine.dll ?DrawTileScaleBound@UCanvas@@UAEXPAVUMaterial@@MMMM@Z [HP3 thunk 0x103013bb, body 0x103f75a0]
        // The whole material (UL, VL = its size as floats) into the box.
        public void DrawTileScaleBound(object material, float left, float top, float width, float height,
            Func<object, UE2CanvasMaterialKind> kind, Func<object, (int u, int v)> materialSize)
        {
            if (Style == 0) return;
            (int us, int vs) = UE2CanvasUtil.MaterialSize(material, materialSize);   // MaterialUSize / VSize (vt +0x7c / +0x80)
            DrawTile(material, left, top, width, height, 0, 0, us, vs, 0, TileColor(), kind, materialSize);
        }

        // Original: Engine.dll ?DrawTileJustified@UCanvas@@UAEXPAVUMaterial@@MMMME@Z [HP3 thunk 0x10308db4, body 0x103f76e0]
        // The whole material at its aspect inside the box: the box's aspect H/W against the material's V/U decides which
        // side shrinks; justification 1 centres, 2 aligns to the far edge, others to the near edge. Nothing when the
        // material's U or V size is <= 0.
        public void DrawTileJustified(object material, float left, float top, float width, float height, byte just,
            Func<object, UE2CanvasMaterialKind> kind, Func<object, (int u, int v)> materialSize)
        {
            if (Style == 0) return;
            (int ui, int vi) = UE2CanvasUtil.MaterialSize(material, materialSize);
            float mu = ui, mv = vi;
            if (mu <= 0 || mv <= 0) return;                    // `fcomp 0.0; test ah,0x41; jnp` (NaN goes on)
            double a = (double)mv / mu, b = (double)height / width;
            if (a == b) { DrawTile(material, left, top, width, height, 0, 0, mu, mv, 0, TileColor(), kind, materialSize); return; }
            if (a > b)
            {
                float w = (float)(b / a * width), x = left;
                if (just == 1) x = (float)(((double)width - w) * 0.5 + left);
                else if (just == 2) x = (float)(((double)width - w) + left);
                DrawTile(material, x, top, w, height, 0, 0, mu, mv, 0, TileColor(), kind, materialSize);
            }
            else
            {
                float h = (float)(a / b * height), y = top;
                if (just == 1) y = (float)(((double)height - h) * 0.5 + top);
                else if (just == 2) y = (float)(((double)height - h) + top);
                DrawTile(material, left, y, width, h, 0, 0, mu, mv, 0, TileColor(), kind, materialSize);
            }
        }

        // Original: Engine.dll ?SetClip@UCanvas@@UAEXHHHH@Z [HP3 thunk 0x1030c9a0, body 0x103f4d80]
        public void SetClip(int x, int y, int xl, int yl)
        {
            CurX = 0; CurY = 0;
            OrgX = x; OrgY = y; ClipX = xl; ClipY = yl;
        }

        // Original: Engine.dll ?DrawTileScaled@UCanvas@@UAEXPAVUMaterial@@MMMM@Z [HP3 thunk 0x1030643d, body 0x103f79b0]
        // The whole material at (Left, Top), its size times the scales; a null material is logged ("DrawTileScaled: Missing
        // Material") and nothing drawn; the cursor is not touched.
        public void DrawTileScaled(object material, float left, float top, float xScale, float yScale,
            Func<object, UE2CanvasMaterialKind> kind, Func<object, (int u, int v)> materialSize)
        {
            if (material == null || Style == 0) return;
            (int ui, int vi) = UE2CanvasUtil.MaterialSize(material, materialSize);
            float mu = ui, mv = vi;
            DrawTile(material, left, top, (float)((double)mu * xScale), (float)((double)mv * yScale), 0, 0, mu, mv, 0, TileColor(), kind, materialSize);
        }

        // Original: Engine.dll ?execDrawTileScaled@UCanvas@@QAEXAAUFFrame@@QAX@Z [HP3 thunk 0x103056b9, body 0x103f5190]
        // (the parameters Material, XScale, YScale already read): DrawTileScaled (vtable +0xa0) at the cursor, Org not added.
        public void ExecDrawTileScaled(object material, float xScale, float yScale,
            Func<object, UE2CanvasMaterialKind> kind, Func<object, (int u, int v)> materialSize)
            => DrawTileScaled(material, CurX, CurY, xScale, yScale, kind, materialSize);

        // Original: Engine.dll ?execDrawTileJustified@UCanvas@@QAEXAAUFFrame@@QAX@Z [HP3 thunk 0x1030700e, body 0x103f5300]
        // (the parameters Material, Justification, XL, YL already read): DrawTileJustified (vtable +0xa8) at the cursor.
        public void ExecDrawTileJustified(object material, byte just, float xl, float yl,
            Func<object, UE2CanvasMaterialKind> kind, Func<object, (int u, int v)> materialSize)
            => DrawTileJustified(material, CurX, CurY, xl, yl, just, kind, materialSize);

        // Original: Engine.dll ?execDrawTileStretched@UCanvas@@QAEXAAUFFrame@@QAX@Z [HP3 thunk 0x10306e7e, body 0x103f5020]
        // (the parameters Material, XL, YL already read): DrawTileStretched (vtable +0x9c) at the cursor, Org not added.
        public void ExecDrawTileStretched(object material, float xl, float yl,
            Func<object, UE2CanvasMaterialKind> kind, Func<object, (int u, int v)> materialSize)
            => DrawTileStretched(material, CurX, CurY, xl, yl, kind, materialSize);

        // Original: Engine.dll ?DrawTileStretched@UCanvas@@UAEXPAVUMaterial@@MMMM@Z [HP3 thunk 0x103070fe, body 0x103f6e70]
        // Nine-slice: the cursor moves to (Left, Top) first (also when nothing is drawn); a null material is logged
        // ("DrawTileStretched: Missing Material") and nothing drawn. Corners are half the material (appFloor(size * 0.5)),
        // or half the box when the box is not larger than the material on that axis; the edges stretch one texel row /
        // column, the centre one texel; edges and centre only on the axes where the box is larger. Order of the DrawTile
        // calls: top, bottom edge; left, right edge; centre; corners TL, TR, BL, BR.
        public void DrawTileStretched(object material, float left, float top, float width, float height,
            Func<object, UE2CanvasMaterialKind> kind, Func<object, (int u, int v)> materialSize)
        {
            CurX = left; CurY = top;
            if (material == null || Style == 0) return;
            (int ui, int vi) = UE2CanvasUtil.MaterialSize(material, materialSize);
            float mu = ui, mv = vi;
            float hu = UE2Math.Floor((float)((double)mu * 0.5)), hv = UE2Math.Floor((float)((double)mv * 0.5));
            float dw = (float)((double)width - mu), dh = (float)((double)height - mv);
            var c = TileColor();
            float cw, ch;
            float Far(float size, float cur, float corner) => (float)(((double)size + cur) - corner);
            if (mu < width)
            {
                cw = hu;
                ch = mv > height ? (float)((double)height * 0.5) : hv;
                float x = (float)((double)hu + CurX);
                DrawTile(material, x, CurY, dw, ch, hu, 0, 1, ch, 0, c, kind, materialSize);
                DrawTile(material, x, Far(height, CurY, ch), dw, ch, hu, (float)((double)mv - ch), 1, ch, 0, c, kind, materialSize);
            }
            else cw = (float)((double)width * 0.5);
            if (mv < height)
            {
                ch = hv;
                float y = (float)((double)hv + CurY);
                DrawTile(material, CurX, y, cw, dh, 0, hv, cw, 1, 0, c, kind, materialSize);
                DrawTile(material, Far(width, CurX, cw), y, cw, dh, (float)((double)mu - cw), hv, cw, 1, 0, c, kind, materialSize);
            }
            else ch = (float)((double)height * 0.5);
            if (mv < height && mu < width)
                DrawTile(material, (float)((double)cw + CurX), (float)((double)ch + CurY), dw, dh, cw, ch, 1, 1, 0, c, kind, materialSize);
            float ur = (float)((double)mu - cw), vr = (float)((double)mv - ch);
            DrawTile(material, CurX, CurY, cw, ch, 0, 0, cw, ch, 0, c, kind, materialSize);
            DrawTile(material, Far(width, CurX, cw), CurY, cw, ch, ur, 0, cw, ch, 0, c, kind, materialSize);
            DrawTile(material, CurX, Far(height, CurY, ch), cw, ch, 0, vr, cw, ch, 0, c, kind, materialSize);
            DrawTile(material, Far(width, CurX, cw), Far(height, CurY, ch), cw, ch, ur, vr, cw, ch, 0, c, kind, materialSize);
        }

        // Original: Engine.dll ?DrawTile@UCanvas@@UAEXPAVUMaterial@@MMMMMMMMMVFPlane@@1@Z [HP3 thunk 0x1030a9b6, body 0x103f8940]
        // color: the FPlane (R, G, B, A); fog is not read. kind / materialSize: the material's class and size (IsA, vtable).
        public void DrawTile(object material, float x, float y, float xl, float yl, float u, float v, float ul, float vl,
            float z, (float r, float g, float b, float a) color, Func<object, UE2CanvasMaterialKind> kind,
            Func<object, (int u, int v)> materialSize)
        {
            if (Util == null || material == null) return;
            object draw = material;
            if (kind(material) == UE2CanvasMaterialKind.Texture)
            {
                if (TileBlend == null) throw new InvalidOperationException("UCanvas::DrawTile: the canvas FinalBlend was not created (ResetStatics)");
                if (Style != s_lastStyle || !ReferenceEquals(material, s_lastTexture))
                {
                    Util.Flush();
                    s_lastStyle = Style; s_lastTexture = material;
                }
                UE2CanvasFinalBlend fb = TileBlend;
                fb.Material = material;
                fb.Flags44 &= ~8u; fb.Flags44 &= ~1u; fb.Flags44 &= ~2u;
                switch (Style)
                {
                    case 2: fb.FrameBufferBlending = 0; fb.Flags44 |= 4; fb.AlphaRef = 0x7f; break;
                    case 3: fb.FrameBufferBlending = 4; fb.Flags44 &= ~4u; break;
                    case 4: fb.FrameBufferBlending = 1; fb.Flags44 &= ~4u; break;
                    case 5: fb.FrameBufferBlending = 2; fb.Flags44 |= 4; fb.AlphaRef = 0; break;
                    case 6: fb.FrameBufferBlending = 6; fb.Flags44 |= 4; fb.AlphaRef = 0; break;
                    case 7: fb.FrameBufferBlending = 5; fb.Flags44 &= ~4u; break;
                }
                // only the styles 2..7 (the jump table [HP3 0x103f8ba4]) load the FinalBlend into the drawn material; any
                // other style (and 255 explicitly) draws the texture itself (a texture is never a Combiner / Shader / FinalBlend)
                draw = Style >= 2 && Style <= 7 ? fb : material;
            }
            Util.DrawTile(x, y, x + xl, y + yl, u, v, u + ul, v + vl, 0f, draw, FColorFromPlane(color.r, color.g, color.b, color.a), materialSize);
        }
    }
}
