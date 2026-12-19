// HP3 (UE2) script Canvas: the viewport's UCanvas object as the VM holds it (Engine.Canvas, script fields) and the
// UCanvas natives the script calls on it (Canvas.uc 464..470 and the name-bound ones), run by the ported bodies of
// UE2Canvas.cs / UE2CanvasText.cs. A native reads the Canvas fields into the body's UE2Canvas, runs the body and writes
// back the fields a body moves (Org, Clip, Cur, CurYL); the canvas util (+0xa0) is the canvas's own across calls and
// records into the frame's UE2RenderList (UCanvas::Update gives it the frame's render interface). One code path for
// the HUD (myHUD.PostRender), the interactions' script and the GUI's virtual calls (UE2GuiCanvas.Execute).
// Not registered (a call is the loud unknown-native stop): DrawActor (467), DrawPortal (480), DrawActorOnHud: a second
// scene into the canvas, not ported.
using System;
using System.Collections.Generic;
using HP1.Core;

namespace HP1.UEScript.Render
{
    public static class UE2ScriptCanvas
    {
        // The install the canvas fonts are read from (UE2Fonts: bitmap UFonts by package path), set by the host.
        public static string Root;
        // GLog / GWarn lines the bodies raise ("DrawText: No font", ...)
        public static Action<string> Log;

        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<UEObject, UE2Canvas> State = new();
        static UE2Canvas Of(UEObject canvas) { lock (State) return State.GetValue(canvas, _ => new UE2Canvas()); }
        // The canvas util of this frame (null outside a frame).
        public static UE2CanvasUtil UtilOf(UEObject canvas) => Of(canvas).Util;

        public static readonly string[] NativeNames = { "StrLen", "DrawText", "DrawTile", "DrawTileClipped", "DrawTextClipped", "TextSize",
            "WrapStringToArray", "DrawTileStretched", "DrawTileJustified", "DrawTileScaled", "DrawTextJustified", "CreateNativeFont" };

        // Original: Engine.dll ?Init@UCanvas@@UAEXPAVUViewport@@@Z [HP3 thunk 0x103068de, body 0x103f8170]
        // Viewport (+0x9c); TinyFont / SmallFont / MedFont (+0x6c / +0x70 / +0x74) = StaticLoadObject(UFont, the *FontName
        // string, LOAD_NoWarn). A font that does not load falls back to StaticFindObjectChecked "DefaultFont" with a warning:
        // not ported (the shipped names, WarfareFonts.FontMono / FontMono800x600, load), it stops here.
        public static void Init(UEObject canvas, UEObject viewport)
        {
            canvas.Props["Viewport"] = viewport;
            foreach (string f in new[] { "TinyFont", "SmallFont", "MedFont" })
            {
                string path = canvas.GetProp(f + "Name") as string ?? "";
                var r = new UEResourceRef("Font", path[(path.LastIndexOf('.') + 1)..], path);
                if (UE2Fonts.Of(r, Root) == null) throw new NotSupportedException($"UCanvas::Init: {f}Name '{path}' does not load (the DefaultFont fallback is not ported)");
                canvas.Props[f] = r;
            }
        }

        // Original: Engine.dll ?Update@UCanvas@@UAEXXZ [HP3 thunk 0x1030854e, body 0x103f99d0]
        // FUN_103f87c0 over [0x107e40b8] (the native-font chunk cache's per-frame marks: render scheduling, not kept); the
        // script event Reset; ClipX / ClipY = float(Viewport SizeX / SizeY), SizeX / SizeY = those ints; the canvas util made
        // once, its ScreenToClip (and the inverse) from the viewport size, its render interface Viewport +0x14c (the frame's).
        // The port's util is remade each frame with the frame's list: equal, as the util is empty after every frame's Flush.
        // scale (NOT ORIGINAL, D-44 Interface Size, UE2Gui.InterfaceScale; 1 = the original): the canvas is the viewport / scale
        // (rounded up), drawn scaled up by its util.
        public static void Update(UEInterpreter interp, UEObject canvas, int sizeX, int sizeY, UE2RenderList ri, int scale = 1)
        {
            UELifecycle.CallEventResult(interp, canvas, "Reset");
            int cx = UE2Gui.Scaled(sizeX, scale), cy = UE2Gui.Scaled(sizeY, scale);
            canvas.Props["ClipX"] = (float)cx; canvas.Props["SizeX"] = cx;
            canvas.Props["ClipY"] = (float)cy; canvas.Props["SizeY"] = cy;
            var c = Of(canvas);
            if (c.Util is { NumPrimitives: > 0 }) throw new InvalidOperationException("UCanvas::Update: the canvas util holds primitives of the last frame");
            c.Util = new UE2CanvasUtil(sizeX, sizeY, ri, scale: scale);
        }

        // The canvas's util replaced (the port's 4:3 GUI region, UE2GuiRegion); returns the one it had.
        public static UE2CanvasUtil SwapUtil(UEObject canvas, UE2CanvasUtil util) { var c = Of(canvas); var old = c.Util; c.Util = util; return old; }

        // NOT ORIGINAL (UE2GuiRegion): the black side bars of the 4:3 GUI region, opaque tiles (corners x1, y1, x2, y2) over the frame's sides drawn as the
        // screen flash's tile (the white proxy under an alpha-blend FinalBlend, colour black with alpha 1), on a util of their own.
        static UE2CanvasFinalBlend s_bars;
        public static void DrawRegionBars(UE2RenderList ri, int sizeX, int sizeY, int offsetX, int width)
        {
            if (s_bars == null)
            {
                var d = FinalBlendDefault ?? throw new InvalidOperationException("the region bars: the FinalBlend class defaults were not set");
                s_bars = new UE2CanvasFinalBlend { FrameBufferBlending = 2, Material = UE2SolidColorProxy.White, Flags44 = d.Flags44 & ~1u, AlphaRef = d.AlphaRef };
            }
            var util = new UE2CanvasUtil(sizeX, sizeY, ri);
            uint black = UE2Canvas.FColorFromPlane(0f, 0f, 0f, 1f);
            (int, int) size(object m) => m is UE2SolidColorProxy ? (1, 1) : Size(m);
            util.DrawTile(0f, 0f, offsetX, sizeY, 0f, 0f, 0f, 0f, 0f, s_bars, black, size);
            util.DrawTile(offsetX + width, 0f, sizeX, sizeY, 0f, 0f, 0f, 0f, 0f, s_bars, black, size);
            util.Flush();
        }

        // FCanvasUtil::Flush of the canvas's util (Canvas +0xa0; nothing without one).
        public static void Flush(UEObject canvas) { lock (State) if (State.TryGetValue(canvas, out var c)) c.Util?.Flush(); }

        // Engine.FinalBlend's class defaults (a FinalBlend's +0x44 bits: ZWrite 1, ZTest 2, AlphaTest 4, TwoSided 8): what
        // StaticConstructObject gives the FinalBlends the engine makes (UCanvas::DrawTile's [HP3 0x107e4718], the screen
        // flash's [HP3 0x10933318]). Sets them and resets UCanvas::DrawTile's statics.
        public static UE2CanvasFinalBlend FinalBlendDefault { get; private set; }
        public static void UseFinalBlendDefaults(UEObject finalBlendDefaults)
        {
            FinalBlendDefault = FinalBlendDefaults(finalBlendDefaults);
            UE2Canvas.ResetStatics(FinalBlendDefaults(finalBlendDefaults));
            s_flash = null; s_bars = null;
        }
        static UE2CanvasFinalBlend FinalBlendDefaults(UEObject finalBlendDefaults) => new()
        {
            FrameBufferBlending = UEValue.AsByte(finalBlendDefaults.GetProp("FrameBufferBlending")),
            AlphaRef = UEValue.AsByte(finalBlendDefaults.GetProp("AlphaRef")),
            Flags44 = (UEValue.ToBool(finalBlendDefaults.GetProp("ZWrite")) ? 1u : 0) | (UEValue.ToBool(finalBlendDefaults.GetProp("ZTest")) ? 2u : 0)
                | (UEValue.ToBool(finalBlendDefaults.GetProp("AlphaTest")) ? 4u : 0) | (UEValue.ToBool(finalBlendDefaults.GetProp("TwoSided")) ? 8u : 0),
        };

        // FPlayerSceneNode::Render's screen flash [HP3 0x1049ea2b..0x1049ed89]: once, a UProxyBitmapMaterial [0x1093331c]
        // over FSolidColorTexture(0xffffffff) [0x10933320] and a UFinalBlend [0x10933318] (FrameBufferBlending 2, Material
        // the proxy, ZWrite cleared); then a FCanvasUtil of its own on the viewport's render target and the scene's render
        // interface, DrawTile(0, 0, SizeX, SizeY, 0, 0, 0, 0, 0, the FinalBlend, FColor(FPlane(fog R, G, B, 1 - scale))),
        // flushed by ~FCanvasUtil [HP3 thunk 0x1030ac72, body 0x104b7e00].
        static UE2CanvasFinalBlend s_flash;
        public static void DrawScreenFlash(UE2RenderList ri, int sizeX, int sizeY, float scale, float fogR, float fogG, float fogB)
        {
            if (s_flash == null)
            {
                var d = FinalBlendDefault ?? throw new InvalidOperationException("the screen flash: the FinalBlend class defaults were not set");
                s_flash = new UE2CanvasFinalBlend { FrameBufferBlending = 2, Material = UE2SolidColorProxy.White, Flags44 = d.Flags44 & ~1u, AlphaRef = d.AlphaRef };
            }
            var util = new UE2CanvasUtil(sizeX, sizeY, ri);
            util.DrawTile(0f, 0f, sizeX, sizeY, 0f, 0f, 0f, 0f, 0f, s_flash,
                UE2Canvas.FColorFromPlane(fogR, fogG, fogB, (float)(1.0 - scale)), m => m is UE2SolidColorProxy ? (1, 1) : Size(m));
            util.Flush();
        }

        // UObject::IsA of the material's class, as UCanvas::DrawTile asks it.
        public static UE2CanvasMaterialKind Kind(object m)
        {
            UEObject o = m as UEObject ?? UE2Gui.MaterialObject?.Invoke(m) ?? throw new InvalidOperationException($"canvas material {m}: no object");
            if (UEInterpreter.ClassIsA(o.Class, "Texture")) return UE2CanvasMaterialKind.Texture;
            if (UEInterpreter.ClassIsA(o.Class, "Combiner") || UEInterpreter.ClassIsA(o.Class, "Shader") || UEInterpreter.ClassIsA(o.Class, "FinalBlend"))
                return UE2CanvasMaterialKind.CombinerShaderOrFinalBlend;
            return UE2CanvasMaterialKind.Other;
        }
        public static (int, int) Size(object m) => (UE2Gui.MaterialUSize(m), UE2Gui.MaterialVSize(m));

        // The body's view of the Canvas object's fields.
        public static UE2Canvas Load(UEObject canvas)
        {
            var c = Of(canvas);
            float F(string n) => UEValue.AsFloat(canvas.GetProp(n));
            c.SpaceX = F("SpaceX"); c.SpaceY = F("SpaceY"); c.OrgX = F("OrgX"); c.OrgY = F("OrgY"); c.ClipX = F("ClipX"); c.ClipY = F("ClipY");
            c.CurX = F("CurX"); c.CurY = F("CurY"); c.Z = F("Z"); c.Style = UEValue.AsByte(canvas.GetProp("Style")); c.CurYL = F("CurYL");
            c.DrawColor = UE2Gui.ColorBits(canvas, "DrawColor"); c.bCenter = UEValue.ToBool(canvas.GetProp("bCenter"));
            c.Font = UE2Fonts.Of(canvas.GetProp("Font"), Root);
            c.ViewportSizeY = canvas.GetProp("Viewport") is UEObject vp ? UE2Gui.Scaled(UEValue.ToInt(vp.GetProp(UE2GuiViewport.SizeY)), c.Util?.Scale ?? 1) : 0;
            c.MaterialKind = Kind; c.MaterialSize = Size; c.Warn = Log;
            return c;
        }

        // The fields a body moves, back into the Canvas object.
        public static void Store(UEObject canvas, UE2Canvas c)
        {
            canvas.Props["OrgX"] = c.OrgX; canvas.Props["OrgY"] = c.OrgY; canvas.Props["ClipX"] = c.ClipX; canvas.Props["ClipY"] = c.ClipY;
            canvas.Props["CurX"] = c.CurX; canvas.Props["CurY"] = c.CurY; canvas.Props["CurYL"] = c.CurYL;
        }

        static void Run(UEObject canvas, Action<UE2Canvas> body)
        {
            var c = Load(canvas);
            if (c.Util == null) throw new NotSupportedException("UCanvas native outside a frame: the canvas has no util (UCanvas::Update not run)");
            body(c);
            Store(canvas, c);
        }

        // The HP3 Canvas natives (exec bodies with their parameters read: UE2Canvas / UE2CanvasText).
        public static void Register(Action<int, string, UENativeHandler> pair)
        {
            static UEObject Self(UEFrame f) => f.Context ?? f.Object;
            static string S(object[] a, int i) => a.Length > i ? a[i]?.ToString() ?? "" : "";
            static float Fl(object[] a, int i) => a.Length > i && a[i] != null ? UEValue.AsFloat(a[i]) : 0f;
            static object M(object[] a) => a.Length > 0 ? a[0] : null;
            // execStrLen [HP3 0x103f4dc0]
            pair(464, "StrLen", (interp, frame, args) =>
            {
                float xl = 0, yl = 0;
                Run(Self(frame), c => c.ExecStrLen(S(args, 0), out xl, out yl));
                if (args.Length > 1) args[1] = xl;
                if (args.Length > 2) args[2] = yl;
                return null;
            });
            // execDrawText [HP3 0x103fb7d0]: the optional CR local is pre-set to 1 (0x103fb82e mov [ebp-0x1c], ebx = 1)
            pair(465, "DrawText", (interp, frame, args) =>
            {
                bool cr = args.Length <= 1 || args[1] == null || UEValue.ToBool(args[1]);
                Run(Self(frame), c => UE2HudAnchor.Text(c, () => c.ExecDrawText(S(args, 0), cr)));
                return null;
            });
            pair(466, "DrawTile", (interp, frame, args) =>
            { Run(Self(frame), c => c.ExecDrawTile(M(args), Fl(args, 1), Fl(args, 2), Fl(args, 3), Fl(args, 4), Fl(args, 5), Fl(args, 6), Kind, Size)); return null; });
            pair(468, "DrawTileClipped", (interp, frame, args) =>
            { Run(Self(frame), c => c.ExecDrawTileClipped(M(args), Fl(args, 1), Fl(args, 2), Fl(args, 3), Fl(args, 4), Fl(args, 5), Fl(args, 6), Kind, Size)); return null; });
            // execDrawTextClipped [HP3 0x103fba00]: the optional bCheckHotKey local is pre-set to 0 (0x103fba58 mov [ebp-0x14], ebx = 0)
            pair(469, "DrawTextClipped", (interp, frame, args) =>
            {
                bool hot = args.Length > 1 && args[1] != null && UEValue.ToBool(args[1]);
                Run(Self(frame), c => UE2HudAnchor.Text(c, () => c.ExecDrawTextClipped(S(args, 0), hot)));
                return null;
            });
            pair(470, "TextSize", (interp, frame, args) =>
            {
                float xl = args.Length > 1 && args[1] != null ? UEValue.AsFloat(args[1]) : 0f, yl = args.Length > 2 && args[2] != null ? UEValue.AsFloat(args[2]) : 0f;
                Run(Self(frame), c => c.ExecTextSize(S(args, 0), ref xl, ref yl));
                if (args.Length > 1) args[1] = xl;
                if (args.Length > 2) args[2] = yl;
                return null;
            });
            pair(0, "WrapStringToArray", (interp, frame, args) =>
            {
                var lines = new List<string>();
                Run(Self(frame), c => c.ExecWrapStringToArray(S(args, 0), lines, Fl(args, 2), S(args, 3)));
                var outArr = args.Length > 1 && args[1] is List<object> l ? l : new List<object>();
                foreach (string s in lines) outArr.Add(s);
                if (args.Length > 1) args[1] = outArr;
                return null;
            });
            pair(0, "DrawTileStretched", (interp, frame, args) =>
            { Run(Self(frame), c => c.ExecDrawTileStretched(M(args), Fl(args, 1), Fl(args, 2), Kind, Size)); return null; });
            pair(0, "DrawTileJustified", (interp, frame, args) =>
            { Run(Self(frame), c => c.ExecDrawTileJustified(M(args), args.Length > 1 ? UEValue.AsByte(args[1]) : (byte)0, Fl(args, 2), Fl(args, 3), Kind, Size)); return null; });
            pair(0, "DrawTileScaled", (interp, frame, args) =>
            { Run(Self(frame), c => c.ExecDrawTileScaled(M(args), Fl(args, 1), Fl(args, 2), Kind, Size)); return null; });
            pair(0, "DrawTextJustified", (interp, frame, args) =>
            { Run(Self(frame), c => UE2HudAnchor.Text(c, () => c.ExecDrawTextJustified(S(args, 0), args.Length > 1 ? UEValue.AsByte(args[1]) : (byte)0, Fl(args, 2), Fl(args, 3), Fl(args, 4), Fl(args, 5)))); return null; });
            // execCreateNativeFont [HP3 0x103f5680]: Viewport (+0x9c) ? Viewport->CreateNativeFont(FontName, Height) (vtable +200) : None
            pair(0, "CreateNativeFont", (interp, frame, args) =>
                Self(frame).GetProp("Viewport") is UEObject vp ? UE2Gui.CreateNativeFont(vp, S(args, 0), args.Length > 1 ? UEValue.ToInt(args[1]) : 0) : null);
        }

        // A GUI virtual call (UE2GuiCanvas journal entry) run on the canvas when the GUI makes it, with the fields the call
        // read at that moment (Style, DrawColor, Font, Cur). The measuring calls draw nothing.
        public static void Execute(UEObject canvas, UE2GuiCanvasCall g)
        {
            if (g.Op is "ClippedStrLen" or "WrapStringToArray") return;
            var c = Load(canvas);
            if (c.Util == null) throw new NotSupportedException($"GUI canvas call {g.Op} outside a frame: the canvas has no util");
            c.Style = g.Style; c.DrawColor = g.DrawColor; c.Font = UE2Fonts.Of(g.Font, Root); c.CurX = g.CurX; c.CurY = g.CurY;
            object[] a = g.Args;
            float F(int i) => UEValue.AsFloat(a[i]);
            switch (g.Op)
            {
                case "DrawTile":
                    var col = (UEPlane)a[10];
                    c.DrawTile(a[0], F(1), F(2), F(3), F(4), F(5), F(6), F(7), F(8), F(9), (col.X, col.Y, col.Z, col.W), Kind, Size);
                    break;
                case "DrawTileStretched": c.DrawTileStretched(a[0], F(1), F(2), F(3), F(4), Kind, Size); break;
                case "DrawTileBound": c.DrawTileBound(a[0], F(1), F(2), F(3), F(4), Kind, Size); break;
                case "DrawTileJustified": c.DrawTileJustified(a[0], F(1), F(2), F(3), F(4), (byte)a[5], Kind, Size); break;
                case "DrawTileScaleBound": c.DrawTileScaleBound(a[0], F(1), F(2), F(3), F(4), Kind, Size); break;
                case "DrawTextJustified": c.DrawTextJustified((byte)a[0], F(1), F(2), F(3), F(4), (string)a[5]); break;
                default: throw new NotSupportedException($"GUI canvas call {g.Op} has no canvas body");
            }
            Store(canvas, c);
        }
    }

    // A UProxyBitmapMaterial over an FSolidColorTexture, as the engine builds it [HP3 0x1049ea2b..0x1049eaf1]: the proxy's
    // Format / UClampMode / VClampMode (+0x3c..+0x3e) from the texture's vtable +0x2c / +0x30 / +0x34, USize / VSize
    // (+0x44 / +0x48, +0x4c / +0x50) from +0x1c / +0x20, UBits / VBits (+0x3f / +0x40) = appCeilLogTwo of them.
    // FSolidColorTexture [HP3 ctor thunk 0x10307b30, body 0x104b72a0]: GetFormat 5 (TEXF_RGBA8), GetUClamp / GetVClamp 0, GetWidth /
    // GetHeight 1, one mip; GetTextureData(0, dest, , TEXF_RGBA8) writes the colour dword (+0x4) [HP3 thunk 0x103097d2, body 0x104b43b0].
    public sealed class UE2SolidColorProxy
    {
        public static readonly UE2SolidColorProxy White = new(0xffffffffu);
        public readonly uint Color;
        public readonly UEMaterialNode Node;
        public readonly UE2TextureImage Image;
        UE2SolidColorProxy(uint color)
        {
            Color = color;
            Node = new UEMaterialNode { Id = $"ProxyBitmapMaterial(SolidColor {color:x8})", Classes = new[] { "ProxyBitmapMaterial", "BitmapMaterial", "RenderedMaterial", "Material" } };
            Node.V["Format"] = UE2TextureData.TEXF_RGBA8; Node.V["UClampMode"] = 0; Node.V["VClampMode"] = 0;
            Node.V["USize"] = 1; Node.V["VSize"] = 1; Node.V["UBits"] = 0; Node.V["VBits"] = 0;
            Image = new UE2TextureImage { D3DFormat = UE2TextureData.Format(UE2TextureData.TEXF_RGBA8).d3d, Width = 1, Height = 1, Mips = new[] { BitConverter.GetBytes(color) } };
        }
        public override string ToString() => Node.Id;
        // the pixels of a node this class made (null for any other)
        public static UE2TextureImage ImageOf(object node) => ReferenceEquals(node, White.Node) ? White.Image : null;
    }
}
