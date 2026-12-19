// HP3 (UE2) projector shadows: UShadowBitmapMaterial::Get renders its ShadowActor into a texture during the frame. Core
// owns it (CLAUDE.md §2): the render-to-texture pass is recorded into the frame's UE2RenderList (SetRenderTarget, the
// actor's draw through FShadowRenderInterface, the 3x3 blur) and the frontend only executes it into its render targets.
// All addresses HP3 Engine.dll (ru_ea).
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HP1.Core;
using Vector3 = HP1.UEScript.UEVector;

namespace HP1.UEScript.Render
{
    // FAuxRenderTarget [vtable 0x10677730; ctor FUN_104b6760 (Width, Height, Format)]: GetWidth +0x10, GetHeight +0x14,
    // GetFormat +0x18, U / V clamp mode 0. The frontend draws into it and binds it as a stage texture (by identity).
    public sealed class UE2RenderTarget
    {
        public readonly int Width, Height; public readonly byte Format;
        public UE2RenderTarget(int width, int height, byte format) { Width = width; Height = height; Format = format; }
        // what the frame hands the frontend: a target of this size (no pixels: the frontend's draws fill it)
        public UE2TextureImage Image()
        {
            if (Format != UE2TextureData.TEXF_RGBA8) throw new NotSupportedException($"FAuxRenderTarget with TEXF {Format}: only RGBA8 is made by the frontend");
            return new UE2TextureImage { D3DFormat = UE2TextureData.D3DFMT_A8R8G8B8, Width = Width, Height = Height, Mips = Array.Empty<byte[]>(), RenderTarget = true };
        }
        public override string ToString() => $"FAuxRenderTarget {Width}x{Height}";
    }

    // FShadowRenderInterface [vtable 0x10679650; ctor FUN_104e0080 (RI, darkness byte)]: in front of the scene's interface
    // while the shadow actor draws (UE2RenderList.Shadow).
    public sealed class UE2ShadowInterface
    {
        public byte Darkness;                       // +0x4
        // the process-wide UConstantColor [0x1094ae1c] and UShader [0x1094ae18] (StaticConstructObject: class defaults)
        static UEMaterialNode s_color, s_shader;
        public static void ResetStatics() { s_color = s_shader = null; }

        // Original: Engine.dll not exported: FUN_104e0400 [HP3 0x104e0400] (FShadowRenderInterface vtable +0x3c, SetMaterial):
        // a material that is not a UShader counts as none; the constant colour's Color (+0x3c) = FColor(0x80, 0x80, 0x80,
        // 0xff - darkness); a shader gets the static UShader with Diffuse (+0x3c) = the colour and Opacity (+0x40) = the
        // shader's; the interface's SetMaterial(static shader or colour, 0, 0, 0).
        public object Substitute(object material, UE2MaterialBinder binder)
        {
            UEMaterialNode m = material is null ? null
                : (binder ?? throw new NotSupportedException("FShadowRenderInterface::SetMaterial without a binder (IsA of the material)")).Node(material);
            if (m != null && !m.IsA("Shader")) m = null;
            s_color ??= UE2BspLightPass.ClassDefaults("ConstantColor");
            s_color.V["Color.B"] = 0x80; s_color.V["Color.G"] = 0x80; s_color.V["Color.R"] = 0x80; s_color.V["Color.A"] = (uint)(byte)(0xff - Darkness);
            if (m is null) return s_color;
            s_shader ??= UE2BspLightPass.ClassDefaults("Shader");
            s_shader.R["Diffuse"] = s_color;
            if (m.O("Opacity") is { } op) s_shader.R["Opacity"] = op; else s_shader.R.Remove("Opacity");
            return s_shader;
        }
    }

    // The viewport a frame draws: what Get reads and restores around its render.
    public sealed class UE2ShadowScene
    {
        public UEInterpreter Interp;
        public UEObject Pc;                         // Viewport->Actor (+0x34)
        public UE2LevelFrame Frame;                 // the frame being drawn (Viewport fields, the level's lists)
        public Func<UEMaterialNode, UEObject> ObjectOf;   // the material node's object (script fields)
        public Func<object, UEMaterialNode> Node;   // a property value (BlobShadow) to its node
    }

    public static class UE2ShadowBitmap
    {
        static readonly ConditionalWeakTable<UEObject, UE2RenderTarget[]> s_targets = new();   // TextureInterfaces[2] (+0x54)
        static UEMaterialNode s_proxy;                                                         // UProxyBitmapMaterial [0x1094ae24]
        static UE2CanvasFinalBlend s_blend;                                                    // UFinalBlend [0x1094ae20]
        public static void ResetStatics() { s_proxy = null; s_blend = null; s_tiles.Clear(); UE2ShadowInterface.ResetStatics(); }

        static bool Bit(UEObject o, string n) => UEValue.ToBool(o.GetProp(n));
        static float Fl(UEObject o, string n) => UEValue.AsFloat(o.GetProp(n));
        static int Int(UEObject o, string n) => Convert.ToInt32(o.GetProp(n) ?? 0);
        static X87Ext X(float v) => X87Ext.From(v);

        // Original: Engine.dll ?Get@UShadowBitmapMaterial@@UAEPAVUBitmapMaterial@@NPAVUViewport@@@Z [HP3 thunk 0x103027f2, body 0x104e0580]
        // (vtable +0xa0, called by D3DDrv's SetStageTexture). Returns BlobShadow (+0x80) when Invalid or bBlobShadow (+0x74
        // bits 2 / 4; GIsOpenGL / GIsPixomatic are 0 on D3D), else the material, whose GetRenderInterface is TextureInterfaces[0].
        // With Dirty (bit 1) and a ShadowActor (+0x5c) it first renders:
        //  - saved: ShadowActor +0xbc (LastRenderTime), the PlayerController's Location / Rotation / ShowFlags (+0x5c4), the
        //    viewport's +0x8c..+0x98 and +0x120;
        //  - eventPlayerCalcView(ViewActor, CameraLocation, CameraRotation) from the controller's, and tan(FovAngle * PI/360);
        //  - the shadow origin: the root bone's (DT_Mesh, a USkeletalMeshInstance) or Location + (0, 0, 5);
        //  - the controller moves to origin + LightDirection * LightDistance, Rotation = (-LightDirection).Rotation(); the
        //    viewport scale (+0x94 / +0x98) 1, +0x120 0, ShowFlags bit 0x20000000 cleared;
        //  - PushState; SetRenderTarget(TextureInterfaces[1], made once: FAuxRenderTarget(USize, VSize, Format)):
        //    the fade 1 - Clamp(((|origin - CameraLocation| * tan) / CullDistance)^2, 0, 1) when a ViewActor and CullDistance > 0;
        //    FShadowRenderInterface(RI, ftol(ShadowDarkness * fade)): PushState, EnableLighting(0, 0, 0, 0, 0, FSphere 0);
        //    FShadowSceneNode(Viewport, the target, ShadowActor, the controller, its new Location / Rotation, LightFOV);
        //    Clear(1, 0xff808080, 1, 1.0, 1, ~(IsDepthComplexity ? 0xf : 0)); FActorSceneNode::Render through the shadow
        //    interface; PopState; PushState (the shadow interface's destructor pops it at the end);
        //    SetRenderTarget(TextureInterfaces[0], made once) then Clear(1, 0xff000000, 1, 1.0, 1, 0); the proxy
        //    (UProxyBitmapMaterial, SetTextureInterface(TextureInterfaces[1])) under the FinalBlend (FrameBufferBlending 8,
        //    ZWrite and ZTest cleared); EnableLighting(0, 1, 0, 0, 0, FSphere 0); nine FCanvasUtil tiles (one canvas each)
        //    with the weights 1 / 9 of a 3x3 kernel of ones: DrawTile(0, 0, USize, VSize, 1.5 - 1.5 j, 1.5 - 1.5 i,
        //    USize - 1.5 j + 1.5, VSize - 1.5 i + 1.5, 1.0, FinalBlend, FColor(FPlane(1, 1, 1, weight))); SetMaterial(NULL);
        //    Invalid cleared (set when a SetRenderTarget fails);
        //  - PopState; everything saved restored; Dirty cleared.
        public static UEMaterialNode Get(UE2ShadowScene sc, UE2RenderList ri, UEMaterialNode node)
        {
            using var perf = UEHp3Perf.Enter(UEHp3Perf.Phase.Shadows);
            UEObject m = sc.ObjectOf(node) ?? throw new NotSupportedException("UShadowBitmapMaterial::Get: a node without its object");
            UEMaterialNode Blob() => m.GetProp("BlobShadow") is { } b ? sc.Node(b) : null;
            if (Bit(m, "Invalid") || Bit(m, "bBlobShadow")) return Blob();
            if (Bit(m, "Dirty") && m.GetProp("ShadowActor") is UEObject actor)
            {
                var F = sc.Frame; var pc = sc.Pc;
                var actors = F.Actors ?? throw new NotSupportedException("UShadowBitmapMaterial::Get: the frame has no actor render");
                object savedLrt = actor.GetProp("LastRenderTime"), savedLoc = pc.GetProp("Location"), savedRot = pc.GetProp("Rotation"), savedShow = pc.GetProp("ShowFlags");
                UEObject savedViewActor = actors.ViewActor;
                // [0x104e0674..0x104e06ee]
                X87Ext tan = UEX87Transcendental.AppTan(X87Ext.From((double)Fl(pc, "FovAngle") * 0.008726646259971648));
                float tanF = tan.ToFloat();
                var fn = sc.Interp.FindEventFunction(pc, "PlayerCalcView") ?? throw new NotSupportedException("no PlayerCalcView");
                var args = new object[] { pc, savedLoc, savedRot };
                sc.Interp.Invoke(pc, fn, args);
                var viewActor = args[0] as UEObject;
                Vector3 cam = UEValue.AsVector3(args[1]);
                // [0x104e06f3..0x104e0754]
                Vector3 o;
                if (actors.RootBoneOrigin(actor) is { } bone) o = bone;
                else { var l = UEValue.AsVector3(actor.GetProp("Location")); o = new Vector3(l.x, l.y, (X(l.z) + X(5f)).ToFloat()); }
                // [0x104e0757..0x104e07f4]
                Vector3 dir = UEValue.AsVector3(m.GetProp("LightDirection"));
                float dist = Fl(m, "LightDistance");
                float dz = (X(dist) * X(dir.z)).ToFloat(), dy = (X(dist) * X(dir.y)).ToFloat(), dx = (X(dist) * X(dir.x)).ToFloat();
                var loc = new Vector3((X(o.x) + X(dx)).ToFloat(), (X(o.y) + X(dy)).ToFloat(), (X(o.z) + X(dz)).ToFloat());
                var rot = UE2Math.Rotation(new Vector3(-dir.x, -dir.y, -dir.z));
                pc.Props["Location"] = loc; pc.Props["Rotation"] = rot;
                uint show = (uint)Convert.ToInt64(savedShow ?? 0) & 0xdfffffffu;
                pc.Props["ShowFlags"] = show;
                try
                {
                    ri.PushState();                                                           // [0x104e0823]
                    var t = s_targets.GetValue(m, _ => new UE2RenderTarget[2]);
                    int usize = Int(m, "USize"), vsize = Int(m, "VSize"); byte format = (byte)Int(m, "Format");
                    t[1] ??= new UE2RenderTarget(usize, vsize, format);
                    if (!ri.SetRenderTarget(t[1])) m.Props["Invalid"] = true;
                    else
                    {
                        // [0x104e0873..0x104e090a]: the fade, then the darkness
                        double fade = 1.0;
                        float cull = Fl(m, "CullDistance");
                        if (viewActor != null && cull > 0f)
                        {
                            float ex = (X(o.x) - X(cam.x)).ToFloat(), ey = (X(o.y) - X(cam.y)).ToFloat(), ez = (X(o.z) - X(cam.z)).ToFloat();
                            double size = Math.Sqrt((double)ex * ex + (double)ey * ey + (double)ez * ez);   // Core FVector::Size
                            double p = Math.Pow(size * tanF / cull, 2.0);                                   // appPow(x, 2.0)
                            fade = 1.0 - (p < 0.0 ? 0.0 : p < 1.0 ? p : 1.0);                           // FUN_104dffa0 (Clamp)
                        }
                        byte darkness = (byte)(int)Math.Truncate(Int(m, "ShadowDarkness") * fade);        // _ftol
                        // FShadowRenderInterface's constructor [0x104e0080]
                        ri.PushState();
                        ri.EnableLighting(false, false, false, null, false, new FSphere4(0, 0, 0, 0));
                        // FShadowSceneNode [0x104e0120] = FActorSceneNode [0x1049acf0] (+0x1e8 the actor) over FCameraSceneNode
                        // (Viewport, target, the controller as view actor, Location, Rotation, LightFOV); its matrices take the
                        // target's size (UpdateMatrices: RenderTarget vtable +0x1c / +0x20 [0x10498460]).
                        var f2 = F.Clone();
                        f2.Width = usize; f2.Height = vsize; f2.ViewportScaleX = 1f; f2.ViewportScaleY = 1f; f2.ShowFlags = show;
                        f2.ViewActor = pc; f2.ShadowNode = true;
                        int zone = f2.NoVisibility ? 0 : (F.ZoneNumberAt ?? throw new NotSupportedException("FShadowSceneNode: no PointRegion"))(loc);
                        var shadowNode = UE2LevelSceneNode.Camera(f2, loc, rot, Fl(m, "LightFOV"), zone);
                        ri.Clear(true, 0xff808080, true, 1f, true, F.RendMap == 8 ? ~0xf : ~0);   // [0x104e09af]
                        actors.ViewActor = pc;
                        ri.Shadow = new UE2ShadowInterface { Darkness = darkness };
                        try { actors.RenderActorNode(ri, shadowNode, actor); }               // [0x104e09bc]
                        finally { ri.Shadow = null; actors.ViewActor = savedViewActor; }
                        ri.PopState();                                                       // [0x104e09c5]
                        ri.PushState();                                                      // [0x104e09cc]
                        t[0] ??= new UE2RenderTarget(usize, vsize, format);
                        if (!ri.SetRenderTarget(t[0])) m.Props["Invalid"] = true;
                        else
                        {
                            ri.Clear(true, 0xff000000, true, 1f, true, 0);                    // [0x104e0a41]
                            Blur(ri, t, usize, vsize);
                            ri.SetMaterial(null);                                            // [0x104e0d06]
                            m.Props["Invalid"] = false;
                        }
                        ri.PopState();                                                       // the shadow interface's destructor
                    }
                    ri.PopState();                                                           // [0x104e0d46]
                }
                finally
                {
                    pc.Props["Location"] = savedLoc; pc.Props["Rotation"] = savedRot; pc.Props["ShowFlags"] = savedShow;
                    m.Props["Dirty"] = false;
                    actor.Props["LastRenderTime"] = savedLrt;
                }
            }
            if (Bit(m, "Invalid")) return Blob();
            // GetRenderInterface [0x104dffe0]: Invalid -> a grey FSolidColorTexture (not reached: Get returned BlobShadow), else TextureInterfaces[0]
            node.RenderInterface = s_targets.TryGetValue(m, out var tt) ? tt[0] : null;
            return node;
        }

        // Original: Engine.dll not exported: the blur of ?Get@UShadowBitmapMaterial@@UAEPAVUBitmapMaterial@@NPAVUViewport@@@Z [HP3 body 0x104e0580, part 0x104e0a44..0x104e0d06]
        static readonly float[] BlurKernel = { 1, 1, 1, 1, 1, 1, 1, 1, 1 };   // [ebp-0xc4..-0xa4] (read only)
        static void Blur(UE2RenderList ri, UE2RenderTarget[] t, int usize, int vsize)
        {
            if (s_proxy is null)
            {
                // a native class (no script class in the shipped packages): the fields below are all SetTextureInterface writes;
                // the UMaterial ones (FallbackMaterial, UseFallback) stay 0 as StaticConstructObject leaves them
                s_proxy = new UEMaterialNode { Id = "ProxyBitmapMaterial (shadow)", Classes = new[] { "ProxyBitmapMaterial", "BitmapMaterial", "RenderedMaterial", "Material" } };
            }
            // Original: Engine.dll ?SetTextureInterface@UProxyBitmapMaterial@@QAEXPAVFBaseTexture@@@Z [HP3 thunk 0x1030cf81, body 0x1031e740]
            // +0x54 the texture, Format / UClampMode / VClampMode from its vtable +0x2c / +0x30 / +0x34, USize = UClamp =
            // +0x1c, VSize = VClamp = +0x20, UBits / VBits = appCeilLogTwo of them
            var tex = t[1];
            s_proxy.RenderInterface = tex;
            s_proxy.V["Format"] = tex.Format; s_proxy.V["UClampMode"] = 0; s_proxy.V["VClampMode"] = 0;
            s_proxy.V["USize"] = s_proxy.V["UClamp"] = (uint)tex.Width; s_proxy.V["VSize"] = s_proxy.V["VClamp"] = (uint)tex.Height;
            s_proxy.V["UBits"] = CeilLogTwo(tex.Width); s_proxy.V["VBits"] = CeilLogTwo(tex.Height);
            if (s_blend is null)
            {
                var d = UE2BspLightPass.ClassDefaults("FinalBlend");
                uint flags = (d.B("ZWrite") ? 1u : 0) | (d.B("ZTest") ? 2u : 0) | (d.B("AlphaTest") ? 4u : 0) | (d.B("TwoSided") ? 8u : 0);
                s_blend = new UE2CanvasFinalBlend { FrameBufferBlending = 8, Material = s_proxy, Flags44 = flags & ~3u, AlphaRef = (byte)d.U("AlphaRef") };
            }
            ri.EnableLighting(false, true, false, null, false, new FSphere4(0, 0, 0, 0));   // [0x104e0bce]
            // Render scheduling only: each tile's draw is DrawTile into a new FCanvasUtil and its Flush, whose vertices are a
            // function of (USize, VSize, the proxied target's size) alone (the kernel's weights are constants, the material
            // the static FinalBlend, no anchor, no nudge); they are made once per key (TileVertices) and every tile's Flush
            // (FCanvasUtil.Emit) records them as a new array, in the same tile order. Every tile's FCanvasUtil is still its
            // own object (the stream's owner), sharing the first one's ScreenToClip (the same target's, never written).
            float[][] tiles = TileVertices(ri, usize, vsize, tex.Width, tex.Height);
            UE2CanvasUtil first = null;
            for (int k = 0; k < 9; k++)
            {
                var cu = first is null ? first = new UE2CanvasUtil(t[0].Width, t[0].Height, ri) : new UE2CanvasUtil(first, 0);
                cu.Emit(0, s_blend, (float[])tiles[k].Clone(), 2);                            // DrawTile, then ~FCanvasUtil's Flush
            }
        }

        // The nine tiles' vertices per (USize, VSize, the proxied target's width and height): DrawTile's of each tile as the
        // loop [0x104e0a44..0x104e0d06] makes them (into a scratch FCanvasUtil that never flushes: its first BeginPrimitive
        // has nothing to flush), in tile order.
        static readonly Dictionary<(int, int, int, int), float[][]> s_tiles = new();
        static float[][] TileVertices(UE2RenderList ri, int usize, int vsize, int texW, int texH)
        {
            if (s_tiles.TryGetValue((usize, vsize, texW, texH), out var kept)) return kept;
            var kernel = BlurKernel;
            X87Ext sum = X(0f);
            float total = 0f;
            for (int i = 0; i < 3; i++) for (int j = 0; j < 3; j++) { sum = X(total) + X(kernel[i + 2 * j + j]); total = sum.ToFloat(); }
            float fu = usize, fv = vsize;
            var tiles = new float[9][];
            for (int i = 0; i < 3; i++)
                for (int j = 0; j < 3; j++)
                {
                    var cu = new UE2CanvasUtil(1, 1, ri, vertexFloats: 36);
                    float w = X87Ext.Div53(X(kernel[i + 2 * j + j]), X(total)).ToFloat();
                    uint color = UE2Canvas.FColorFromPlane(1f, 1f, 1f, w);
                    X87Ext si = X87Ext.From((double)i) * X(1.5f), sj = X87Ext.From((double)j) * X(1.5f);
                    cu.DrawTile(0f, 0f, fu, fv, (X(1.5f) - sj).ToFloat(), (X(1.5f) - si).ToFloat(), (X(fu) - sj + X(1.5f)).ToFloat(), (X(fv) - si + X(1.5f)).ToFloat(),
                        1f, s_blend, color, mt => (texW, texH));
                    if (cu.NumPrimitives != 2 || cu.PrimitiveType != 0) throw new InvalidOperationException("shadow blur tile: DrawTile did not leave one quad");
                    tiles[3 * i + j] = cu.Vertices.ToArray();
                }
            s_tiles[(usize, vsize, texW, texH)] = tiles;
            return tiles;
        }

        static uint CeilLogTwo(int v) { uint r = 0; while ((1L << (int)r) < v) r++; return r; }
    }
}
