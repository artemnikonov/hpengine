// HP3 (UE2, D3DDrv fixed function) MATERIAL-TO-PASS COMPILER — port of FD3DRenderInterface::SetMaterial and its helpers
// (D-93, stage 4). Input: a material object graph (UEMaterialNode), the device cap set and render state
// (UEMaterialConfig, a parameter: the pass list depends on it), Level.TimeSeconds. Output: the pass list the original
// leaves in the render interface: per pass the FD3DMaterialState words (blending header + 8 texture stages), which
// SetMaterialBlending [HP3 D3DDrv 0x10019eb0] later turns into device state (not ported here: drawing).
//
// A pass is kept as the original's 0x458 bytes (278 dwords, UEMaterialPass.W) so the judge compares it dword for dword
// (tools/hp3/material_judge.py: the real SetMaterial under unicorn over every shipped material). Field map (H* header
// index, S* index inside a 33-dword stage): see the constants below; defaults = the template the render interface
// constructor builds [HP3 D3DDrv 0x10005670].
//
// The bodies write into the material objects (UseFallback, a TexEnvMap's TexCoordSource, a modifier's cached matrix):
// those writes are part of the behaviour and are made on the nodes.
//
// NOT ported (UEMaterialUnported is thrown, never a guess): MaterialSequence::PreSetMaterial [HP3 Engine 0x10444db0],
// TexRotator / TexOscillator(Triggered) GetMatrix [HP3 Engine 0x10442f00 / 0x104423a0 / 0x104434d0], FadeColor::GetColor
// [HP3 Engine 0x10443e60], a non-identity modifier matrix combined with the camera matrix (D3DX SSE2 multiply [HP3
// D3DDrv 0x10038ed0]) where not ported, and the projector stages of particle [0x10006238] (no shipped material reaches
// them).
using System;
using System.Collections.Generic;
using System.Numerics;
using HP1.Core;

namespace HP1.UEScript
{
    public sealed class UEMaterialUnported : Exception { public UEMaterialUnported(string what) : base(what) { } }

    /// <summary>A material object: its class chain (most derived first) and its script-declared fields by name
    /// (struct members as "Color.R", "M.XPlane.X"); an object field is a node reference.</summary>
    public sealed class UEMaterialNode
    {
        public string Id;
        public string[] Classes;
        public readonly UEMaterialFields<uint> V;
        public readonly UEMaterialFields<UEMaterialNode> R;
        public UEMaterialNode() { V = new(this); R = new(this); }
        // Port (CPU only): bumped by every write that changes a field of V or R or RenderInterface (UEMaterialFields), so a
        // pass list compiled from this node is known to be stale (UE2MaterialBinder's bind memo). Writes counts them all.
        public int Version;
        public static int Writes;
        internal void Touched() { Version++; Writes++; }
        // The binder's last compile of this node as a root (UE2MaterialBinder.BindMemo), null: none.
        internal object BindMemo;
        // The material graph's last read of this node's object (UE2MaterialGraph.Read, with the graph that made it), null:
        // a node no graph reads (Core's own nodes).
        internal object GraphRead;
        // string.Equals is the ordinal test Array.IndexOf's default comparer makes, without its comparer dispatch per element
        public bool IsA(string c)
        {
            foreach (string x in Classes) if (string.Equals(x, c)) return true;
            return false;
        }
        public uint U(string k) => V.TryGetValue(k, out uint v) ? v : 0;
        public float F(string k) => BitConverter.UInt32BitsToSingle(U(k));
        public bool B(string k) => U(k) != 0;
        public UEMaterialNode O(string k) => R.TryGetValue(k, out UEMaterialNode n) ? n : null;
        public void SetF(string k, float f) => V[k] = BitConverter.SingleToUInt32Bits(f);
        // GetRenderInterface (vtable) of a material whose texture is a render target (UProxyBitmapMaterial,
        // UShadowBitmapMaterial: UE2ShadowBitmap.cs): the object a stage binds instead of the node's pixels; null: the node.
        public object RenderInterface
        {
            get => _renderInterface;
            set { if (!ReferenceEquals(_renderInterface, value)) { _renderInterface = value; Touched(); } else _renderInterface = value; }
        }
        object _renderInterface;
        // FColor in memory is B, G, R, A (the script struct declares them in that order): the dword the original copies.
        public uint Color(string k)
        {
            if (!s_colorKeys.TryGetValue(k, out string[] c)) s_colorKeys.TryAdd(k, c = new[] { k + ".B", k + ".G", k + ".R", k + ".A" });
            return U(c[0]) | U(c[1]) << 8 | U(c[2]) << 16 | U(c[3]) << 24;
        }
        static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string[]> s_colorKeys = new();   // a colour field's four keys
    }

    // A node's V or R: the dictionary as before (same order, same answers), every write that changes a value or removes a key
    // reported to the owner (UEMaterialNode.Touched). A write of the value a key already holds changes nothing and is not
    // reported.
    public sealed class UEMaterialFields<T> : IEnumerable<KeyValuePair<string, T>>
    {
        readonly Dictionary<string, T> _d = new(StringComparer.Ordinal);
        readonly UEMaterialNode _owner;
        internal UEMaterialFields(UEMaterialNode owner) { _owner = owner; }
        public T this[string k]
        {
            get => _d[k];
            set
            {
                bool same = _d.TryGetValue(k, out T old) && EqualityComparer<T>.Default.Equals(old, value);
                _d[k] = value;
                if (!same) _owner.Touched();
            }
        }
        public bool TryGetValue(string k, out T v) => _d.TryGetValue(k, out v);
        public bool ContainsKey(string k) => _d.ContainsKey(k);
        public bool Remove(string k) { bool r = _d.Remove(k); if (r) _owner.Touched(); return r; }
        public void Clear() { if (_d.Count > 0) { _d.Clear(); _owner.Touched(); } }
        public int Count => _d.Count;
        public Dictionary<string, T>.KeyCollection Keys => _d.Keys;
        public Dictionary<string, T>.ValueCollection Values => _d.Values;
        public Dictionary<string, T>.Enumerator GetEnumerator() => _d.GetEnumerator();
        IEnumerator<KeyValuePair<string, T>> IEnumerable<KeyValuePair<string, T>>.GetEnumerator() => _d.GetEnumerator();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => _d.GetEnumerator();
    }

    /// <summary>Device caps, device configuration and the render-interface state SetMaterial reads.</summary>
    public sealed class UEMaterialConfig
    {
        // UD3DRenderDevice [HP3 D3DDrv]: D3DCAPS8 at +0x4164
        public int MaxTextureBlendStages;        // +0x41f8
        public int MaxSimultaneousTextures;      // +0x41fc
        public uint TextureOpCaps;               // +0x41f4 (bit 0x20000 D3DTEXOPCAPS_MODULATEALPHA_ADDCOLOR is read)
        public bool DetailTextures;              // +0x44 (URenderDevice config)
        public bool UseCubemaps;                 // +0x4c
        public bool NoCubeHardware;              // +0x68 (set for 3dfx: env-map sources 10/11 become 8, Specular is dropped)
        public uint CubeAddress;                 // +0x4680 (1 for NVIDIA [0x10015a5f]): AddressW, and U/V of a cube texture
        public uint DetailTexMipBias;            // +0x414c (float bits)
        public uint Modulate2XOp;                // global [HP3 D3DDrv 0x100875ec]: 5 (D3DTOP_MODULATE2X), 4 for 3dfx
        public uint PrimitiveMiscCaps;           // +0x4184 (bit 0x400 D3DPMISCCAPS_TSSARGTEMP is read by the terrain handler)
        public bool NvidiaTwoTextures;           // +0x4118: 1 for an NVIDIA card with 2 simultaneous textures, which also
                                                 // gets 3 blend stages [HP3 D3DDrv 0x10015a55]; drops the static projector's
                                                 // attenuation stage [HP3 D3DDrv 0x1000ac7e]
                                                 // FD3DRenderInterface current state [RI +0x2aa0c]
        public bool DetailEnable;                // +0x18c
        public bool UseDynamicLighting;          // +0x190
        public bool UseStaticLighting;           // +0x194
        public bool Modulate2X;                  // +0x198
        public bool LightingOnly;                // +0x19c
        public bool Lightmap;                    // +0x1a0 (an FD3DTexture*: only its presence matters here)
        public uint[] Camera                     // +0x78 (16 float bits): the matrix env-map sources use
        { get { CameraRead = true; return _camera; } set => _camera = value; }
        uint[] _camera = new uint[16];
        // Viewport->Actor +0x5c4 bit 30 clear
        public bool UseFallbacks;
        public float Time                        // Viewport->Actor->Level->TimeSeconds (+0x488)
        { get { TimeRead = true; return _time; } set => _time = value; }
        float _time;
        // UTexture::Update(Viewport +0x13c CurrentTime) [HP3 Engine 0x10538d50], which UTexture::Get runs before it answers
        // (UE2ProceduralTextures.Update with the viewport clock); null: no texture ticks (judges of the bind alone)
        public Action<UEMaterialNode> UpdateTexture;
        // UShadowBitmapMaterial::Get (Core's UE2ShadowBitmap.Get: it renders into the interface SetMaterial runs on); null: a
        // ShadowBitmapMaterial stage is refused
        public Func<UEMaterialNode, UEMaterialNode> ShadowGet
        { get { ShadowGetRead = true; return _shadowGet; } set => _shadowGet = value; }
        Func<UEMaterialNode, UEMaterialNode> _shadowGet;
        // Port (CPU only): whether a compile read Camera / Time / ShadowGet since the binder cleared them (UE2MaterialBinder's
        // bind memo keys a pass list by what its compile read); the raw values without marking a read.
        internal bool CameraRead, TimeRead, ShadowGetRead;
        internal uint[] CameraRaw => _camera;
        internal float TimeRaw => _time;
    }

    public sealed class UEMaterialPass
    {
        public const int Words = 278;
        public static readonly object LightmapTexture = new();
        /// <summary>The directional attenuation cube SetProjectorMaterial binds (D3DDrv's process-wide procedural texture
        /// [HP3 D3DDrv 0x100930f0], constructed by FUN_10009d50 [HP3 D3DDrv 0x10009d50] with size 0x20).</summary>
        public static readonly AttenuationCube DirectionalAttenuation = new(0x20);

        // Original: D3DDrv.dll not exported: FUN_10009d50 [HP3 D3DDrv 0x10009d50] (the cube's constructor, called once at
        //   0x1000b6f9 with 0x20; vtable 0x100784d0: GetWidth / GetHeight +0x10c, FirstMip 0, NumMips 2, TEXF_RGBA8 (5),
        //   GetFace(i) [0x1000a3a0] = the face objects at +4 + 0x2c i, vtable 0x10078418): per face an origin, a U and a V
        //   vector (cube corner (1, 1, 1), edges of length 2), in D3DCUBEMAP_FACES order.
        // Original: D3DDrv.dll not exported: FUN_10009a50 [HP3 D3DDrv 0x10009a50] (the face's GetTextureData, vtable
        //   0x10078418 +0x3c; asserts TEXF_RGBA8): n = Size >> mip; du = U / float(n - 1), dv = V / float(n - 1) (Core
        //   FVector::operator/: the components times float(1 / d)); row y starts at float(float(dv * (y + 0.5)) + Origin)
        //   + float(du * 0.5) (z kept in the register); per texel c = Clamp(appFloor(float(P.SafeNormal().Z * 255)), 0, 255),
        //   FColor(c, c, c, c), then P += du. x87 at PC53 (UE2BspLightPass's convention): the extended steps are doubles.
        public sealed class AttenuationCube
        {
            static readonly (float x, float y, float z)[] s_faces =   // Origin, U, V per face [0x10009d5e..0x1000a10a]
            {
                (1, 1, 1), (0, 0, -2), (0, -2, 0),
                (-1, 1, -1), (0, 0, 2), (0, -2, 0),
                (-1, 1, -1), (2, 0, 0), (0, 0, 2),
                (-1, -1, 1), (2, 0, 0), (0, 0, -2),
                (-1, 1, 1), (2, 0, 0), (0, -2, 0),
                (1, 1, -1), (-2, 0, 0), (0, -2, 0),
            };
            public readonly HP1.UEScript.Render.UE2TextureImage Image;
            public AttenuationCube(int size)
            {
                var mips = new byte[12][];
                for (int f = 0; f < 6; f++) for (int m = 0; m < 2; m++) mips[f * 2 + m] = Texels(f, size >> m);
                Image = new HP1.UEScript.Render.UE2TextureImage { D3DFormat = UE2TextureData.D3DFMT_A8R8G8B8, Width = size, Height = size, Faces = 6, Mips = mips };
            }
            static byte[] Texels(int face, int n)
            {
                var (o, u, v) = (s_faces[face * 3], s_faces[face * 3 + 1], s_faces[face * 3 + 2]);
                float rv = (float)(1.0 / (float)(n - 1));
                float dux = (float)((double)u.x * rv), duy = (float)((double)u.y * rv), duz = (float)((double)u.z * rv);
                float dvx = (float)((double)v.x * rv), dvy = (float)((double)v.y * rv), dvz = (float)((double)v.z * rv);
                float hx = (float)(dux * 0.5), hy = (float)(duy * 0.5);
                double hz = duz * 0.5;
                var px = new byte[n * n * 4];
                for (int y = 0, at = 0; y < n; y++)
                {
                    double t = y + 0.5;
                    float ry = (float)((double)(float)(dvy * t) + o.y), rx = (float)((double)(float)(dvx * t) + o.x);
                    float pz = (float)(dvz * t + o.z + hz), py = (float)((double)ry + hy), pxx = (float)((double)rx + hx);
                    for (int x = 0; x < n; x++, at += 4)
                    {
                        double sq = ((double)pxx * pxx + (double)py * py) + (double)pz * pz;
                        float nz = sq < 1e-08 ? 0f : (float)(1.0 / Math.Sqrt(sq) * pz);   // Core SafeNormal's Z [Core 0x101337f0]
                        int c = HP1.UEScript.Render.UE2Math.Floor((float)((double)nz * 255.0));
                        byte b = (byte)(c < 0 ? 0 : c < 0xff ? c : 0xff);
                        px[at] = px[at + 1] = px[at + 2] = px[at + 3] = b;
                        pxx = (float)((double)pxx + dux); py = (float)((double)py + duy); pz = (float)((double)pz + duz);
                    }
                }
                return px;
            }
            public override string ToString() => "D3DDrv directional attenuation cube [HP3 D3DDrv 0x100930f0]";
        }
        public readonly uint[] W = new uint[Words];
        public readonly object[] Tex = new object[8];   // UEMaterialNode (the bitmap), LightmapTexture or null
        // NOT ORIGINAL, render only (D-93 "HP3 display interpolation"; no judge reads it): per stage, how its texture matrix
        // holds the camera (the state's View when compiled): 1 inverse(Camera) * M on the left (camera space back to world),
        // 2 transpose(Camera * M) (the reflection's cube map, ApplyTexModifier source 10); 0 none. The frontend re-aims such a
        // stage at a display frame's interpolated camera.
        public readonly byte[] CameraStage = new byte[8];
        // NOT ORIGINAL, render only (D-93 "HP3 display interpolation", material time; no judge reads it): how the pass depends
        // on Level.TimeSeconds, null: it does not. TimeStage[k]: stage k's modifier matrix (ApplyTexModifier's Info.Matrix) as
        // a function of the time; TimeColor: the pass's TFACTOR (a FadeColor). The frontend evaluates them at a display
        // frame's time between two ticks; a tick's own frame keeps the words compiled here.
        public UEMaterialTimeStage[] TimeStage;
        public UEMaterialTimeColor TimeColor;
    }

    /// <summary>NOT ORIGINAL, render only: one factor of a stage's modifier matrix, its inputs copied at the compile (the
    /// material objects are not read again). Value is the body the compile itself ran (the original's GetMatrix).</summary>
    public abstract class UEMaterialTimeStep
    {
        internal abstract float[] Value(float time);
        // the same at a display frame's time between two ticks (a triggered panner is not shown before its trigger)
        internal virtual float[] Presented(float time) => Value(time);
        // info' = info * Value (Check's FMatrix::operator*=)
        internal virtual float[] Apply(float[] info, float time, bool presented) => UEMaterialCompiler.MulMatrix(info, presented ? Presented(time) : Value(time));
    }

    /// <summary>NOT ORIGINAL, render only: a pass's TFACTOR as a function of Level.TimeSeconds: a FadeColor's inputs copied at
    /// the compile (AlphaOnly: its alpha in all four bytes, the shader's specular mask).</summary>
    public sealed class UEMaterialTimeColor
    {
        internal readonly uint Type, Color1, Color2; internal readonly float Phase, Period; readonly bool _alphaOnly;
        internal UEMaterialTimeColor(uint type, uint c1, uint c2, float phase, float period, bool alphaOnly)
        { Type = type; Color1 = c1; Color2 = c2; Phase = phase; Period = period; _alphaOnly = alphaOnly; }
        internal UEMaterialTimeColor Alpha() => new(Type, Color1, Color2, Phase, Period, alphaOnly: true);
        public uint Color(float time)
        {
            uint c = UEMaterialCompiler.FadeValue(Type, Color1, Color2, Phase, Period, time);
            return _alphaOnly ? (c >> 24) * 0x01010101 : c;
        }
    }

    /// <summary>NOT ORIGINAL, render only: a stage's Info.Matrix as a function of Level.TimeSeconds: Base, then every step the
    /// compile applied after it, in its order.</summary>
    public sealed class UEMaterialTimeStage
    {
        readonly float[] _base; readonly UEMaterialTimeStep[] _steps;
        /// <summary>The stage's texture matrix is Info.Matrix itself (ApplyTexModifier's sources 0..7, 9 and 11; the transform
        /// is off while a non-projected one is the identity). False: the camera is in it too, or the stage has no matrix.</summary>
        public readonly bool Plain;
        internal UEMaterialTimeStage(float[] @base, UEMaterialTimeStep[] steps, bool plain) { _base = @base; _steps = steps; Plain = plain; }
        /// <summary>Info.Matrix at `time`: exact (the compile's own arithmetic) or as presented between two ticks.</summary>
        public float[] Matrix(float time, bool presented)
        {
            float[] m = _base;
            foreach (UEMaterialTimeStep st in _steps) m = st.Apply(m, time, presented);
            return m;
        }
    }

    public sealed class UEMaterialCompiler
    {
        // header dwords
        const int HAlphaBlending = 1, HAlphaTest = 2, HAlphaRef = 3, HZTest = 4, HZWrite = 5, HTwoSided = 6, HFillMode = 7,
            HTFactor = 8, HSrc = 9, HDest = 10, HOverrideFog = 11, HFogColor = 12, HStagesUsed = 13;
        // stage dwords (stage k starts at 14 + 33 k); S0 is the texture pointer (UEMaterialPass.Tex)
        const int SAddressU = 1, SAddressV = 2, SAddressW = 3, SMipBias = 4, SColorOp = 5, SAlphaOp = 6, SColorArg0 = 7,
            SColorArg1 = 8, SColorArg2 = 9, SAlphaArg1 = 11, SAlphaArg2 = 12, STexCoordIndex = 14, STTFF = 15,
            SUseTransform = 16, SMatrix = 17;
        const uint One = 0x3f800000;
        const uint Gray = 0x007f7f7f;   // FColor(0x7f, 0x7f, 0x7f, 0)

        // Original: D3DDrv.dll not exported: FUN_10005670 [HP3 0x10005670] (FD3DMaterialState init; called by the
        // FD3DRenderInterface constructor [HP3 0x1001e2e0] for the template at RI +0x2aa10)
        static readonly uint[] s_template = Template();
        static uint[] Template()
        {
            var w = new uint[UEMaterialPass.Words];
            w[HZTest] = 1; w[HZWrite] = 1; w[HFillMode] = 2; w[HSrc] = 2; w[HDest] = 1;
            for (int k = 0; k < 8; k++)
            {
                int b = 14 + 33 * k;
                w[b + SAddressU] = w[b + SAddressV] = w[b + SAddressW] = 3;
                w[b + SMipBias] = 0xc47a0000;   // -1000.0f
                w[b + SColorOp] = w[b + SAlphaOp] = 2;
                for (int a = SColorArg0; a <= 13; a++) w[b + a] = 1;
                for (int d = 0; d < 4; d++) w[b + SMatrix + 5 * d] = One;
            }
            return w;
        }

        // The passes of one SetMaterial are the compiler's own scratch objects, reset to the template and reused by the next
        // SetMaterial (Fresh): Passes is valid until then. A caller that keeps passes copies them (UE2MaterialBinder.Freeze).
        readonly List<UEMaterialPass> _scratch = new();
        int _scratchUsed;
        UEMaterialPass NewPass()
        {
            if (_scratchUsed == _scratch.Count) _scratch.Add(new UEMaterialPass());
            UEMaterialPass p = _scratch[_scratchUsed++];
            Array.Copy(s_template, p.W, UEMaterialPass.Words);
            Array.Clear(p.Tex);
            Array.Clear(p.CameraStage);
            p.TimeStage = null; p.TimeColor = null;
            return p;
        }

        // Original: D3DDrv.dll not exported: FUN_10003ff0 [HP3 0x10003ff0] (FD3DModifierInfo init; first call of the
        // SetMaterial loop [HP3 0x1001e626])
        sealed class Info
        {
            public bool ModifyTextureTransforms, ModifyFramebufferBlending, ModifyColor, ModifyOpacity;
            public float[] Matrix;
            // NOT ORIGINAL, allocation only: an Info is the compiler's own object, taken again by a later SetMaterial
            // (NewInfo / CloneInfo); Own is its matrix until a modifier's product replaces it, Steps its TimeSteps list
            readonly float[] Own = new float[16];
            List<UEMaterialTimeStep> Steps;
            public int TexCoordSource, TexCoordCount;
            public bool TexCoordProjected;
            public int FrameBufferBlending;
            public bool ZWrite = true, ZTest = true, AlphaTest, TwoSided;
            public uint AlphaRef, TFactorColor;
            public bool AlphaBlend;
            public UEMaterialNode BestFallbackPoint, Opacity;
            public bool OverrideTexModifier;
            // NOT ORIGINAL, render only (UEMaterialPass.TimeStage): Matrix's factors from the first one that reads the time
            // on (TimeBase: Matrix before it); null: Matrix does not depend on the time
            public float[] TimeBase;
            public List<UEMaterialTimeStep> TimeSteps;
            public List<UEMaterialTimeStep> NewSteps() { (Steps ??= new()).Clear(); return Steps; }
            // the constructor's state
            public Info Init()
            {
                ModifyTextureTransforms = ModifyFramebufferBlending = ModifyColor = ModifyOpacity = false;
                Array.Clear(Own); Own[0] = Own[5] = Own[10] = Own[15] = 1f; Matrix = Own;
                TexCoordSource = TexCoordCount = 0; TexCoordProjected = false; FrameBufferBlending = 0;
                ZWrite = ZTest = true; AlphaTest = TwoSided = false; AlphaRef = TFactorColor = 0; AlphaBlend = false;
                BestFallbackPoint = Opacity = null; OverrideTexModifier = false; TimeBase = null; TimeSteps = null;
                return this;
            }
            // a copy of o (its matrix and its list of steps copied)
            public Info Copy(Info o)
            {
                ModifyTextureTransforms = o.ModifyTextureTransforms; ModifyFramebufferBlending = o.ModifyFramebufferBlending;
                ModifyColor = o.ModifyColor; ModifyOpacity = o.ModifyOpacity;
                Array.Copy(o.Matrix, Own, 16); Matrix = Own;
                TexCoordSource = o.TexCoordSource; TexCoordCount = o.TexCoordCount; TexCoordProjected = o.TexCoordProjected;
                FrameBufferBlending = o.FrameBufferBlending; ZWrite = o.ZWrite; ZTest = o.ZTest; AlphaTest = o.AlphaTest; TwoSided = o.TwoSided;
                AlphaRef = o.AlphaRef; TFactorColor = o.TFactorColor; AlphaBlend = o.AlphaBlend;
                BestFallbackPoint = o.BestFallbackPoint; Opacity = o.Opacity; OverrideTexModifier = o.OverrideTexModifier;
                TimeBase = o.TimeBase; TimeSteps = null;
                if (o.TimeSteps is not null) { TimeSteps = NewSteps(); TimeSteps.AddRange(o.TimeSteps); }
                return this;
            }
        }
        // The Infos of one SetMaterial (none outlives it; a nested compile has its own compiler)
        readonly List<Info> _infos = new();
        int _infosUsed;
        Info TakeInfo() { if (_infosUsed == _infos.Count) _infos.Add(new Info()); return _infos[_infosUsed++]; }
        Info NewInfo() => TakeInfo().Init();
        Info CloneInfo(Info o) => TakeInfo().Copy(o);
        // 16 floats, zeroed, of the tick's lifetime (allocation only): for a matrix nothing keeps after the compile
        static float[] T16() => HP1.UEScript.Render.UE2TickScratch.M16();
        internal static float[] MulMatrix(float[] a, float[] b) => Mul(a, b);

        static float[] Identity() => new float[] { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1 };
        // Original: Core.dll ??9FMatrix@@QBEHAAV0@@Z [HP3 0x10108420] against FMatrix::Identity (float compares)
        static bool IsIdentity(float[] m)
        {
            for (int i = 0; i < 16; i++) if (!(m[i] == (i % 5 == 0 ? 1f : 0f))) return false;
            return true;
        }

        readonly UEMaterialConfig C;
        readonly UEMaterialNode _default;
        readonly List<UEMaterialPass> _p = new();
        public int NumPasses;                   // state +0x54c
        public string ErrorString = "";
        public UEMaterialNode ErrorMaterial;
        public IReadOnlyList<UEMaterialPass> Passes => _p;

        /// <param name="defaultMaterial">the Material class default object's DefaultMaterial</param>
        public UEMaterialCompiler(UEMaterialConfig config, UEMaterialNode defaultMaterial) { C = config; _default = defaultMaterial; }

        int MaxTex => C.MaxSimultaneousTextures;
        int Extra => C.MaxTextureBlendStages - C.MaxSimultaneousTextures;
        ref uint H(int pass, int f) => ref _p[pass].W[f];
        ref uint S(int pass, int stage, int f)
        {
            if ((uint)stage >= 8) throw new UEMaterialUnported($"stage {stage}: the original writes past the pass here");
            return ref _p[pass].W[14 + 33 * stage + f];
        }

        bool Fail(string error, UEMaterialNode material) { ErrorString = error; ErrorMaterial = material; return false; }

        void Fresh() { _p.Clear(); _scratchUsed = 0; _p.Add(NewPass()); NumPasses = 1; }

        // ---------------------------------------------------------------- Engine virtuals of the material classes
        // Original: Engine.dll ?CheckFallback@UMaterial@@UAEPAV1@XZ [HP3 0x104415e0]
        // Original: Engine.dll ?CheckFallback@UShader@@UAEPAVUMaterial@@XZ [HP3 0x10441a10]
        // Original: Engine.dll ?CheckFallback@UTerrainMaterial@@UAEPAVUMaterial@@XZ [HP3 0x10523e80] (itself)
        static UEMaterialNode CheckFallback(UEMaterialNode m)
        {
            while (true)
            {
                if (m.IsA("TerrainMaterial")) return m;
                UEMaterialNode fb = m.O("FallbackMaterial");
                if (m.IsA("Shader"))
                {
                    if (!m.B("UseFallback")) return m;
                    m = fb ?? m.O("Diffuse");
                    if (m is null) return null;
                }
                else
                {
                    if (fb is null || !m.B("UseFallback")) return m;
                    m = fb;
                }
            }
        }

        // Original: Engine.dll ?HasFallback@UMaterial@@UAEHXZ [HP3 0x1031de60]; UShader's [HP3 0x104419e0]
        // Original: Engine.dll ?HasFallback@UTerrainMaterial@@UAEHXZ [HP3 0x1052b950] (not yet falling back, and layer 0
        // is a Shader that has a fallback)
        static bool HasFallback(UEMaterialNode m)
        {
            if (m.IsA("TerrainMaterial"))
                return !m.B("UseFallback") && m.U("Layers") != 0 && m.O("Layers#0.Texture") is { } t && t.IsA("Shader") && HasFallback(t);
            return m.O("FallbackMaterial") is not null || (m.IsA("Shader") && m.O("Diffuse") is not null);
        }

        // The two objects UMaterialSequence::PreSetMaterial constructs once per process for MSA_FadeToMaterial
        // ([HP3 Engine 0x107f8f9c] a Combiner, CombineOperation 5 (CO_AlphaBlendWithMask), Mask = [0x107f8fa0] a ConstantColor)
        // and rewrites at every fading sequence's PreSetMaterial: process globals in the original, statics here.
        public static readonly UEMaterialNode FadeColor = new() { Id = "@FadeColor", Classes = new[] { "ConstantColor", "ConstantMaterial", "RenderedMaterial", "Material" } };
        public static readonly UEMaterialNode FadeCombiner = NewFadeCombiner();
        // A new level (UE2MaterialBinder.LevelGone): the two materials PreSetMaterial wrote for the last fading sequence and
        // the terrain layer's (SetTerrainMaterial), each written again before the node is next compiled.
        internal static void LevelGone()
        {
            Render.UE2MaterialBinder.Forget(FadeColor); Render.UE2MaterialBinder.Forget(FadeCombiner, "Material1", "Material2");
            Render.UE2MaterialBinder.Forget(TerrainLayerMatrix, "Material"); Render.UE2MaterialBinder.Forget(TerrainWeightMatrix, "Material"); Render.UE2MaterialBinder.Forget(TerrainOpacity);
        }
        static UEMaterialNode NewFadeCombiner()
        {
            var c = new UEMaterialNode { Id = "@FadeCombiner", Classes = new[] { "Combiner", "Material" } };
            c.V["CombineOperation"] = 5; c.R["Mask"] = FadeColor;
            return c;
        }

        // Original: Engine.dll ?PreSetMaterial@UMaterialSequence@@UAEXM@Z [HP3 0x10444db0]
        // Advances CurrentTime by Time - LastTime (a Time before LastTime restarts), wraps it by TotalTime when looping, and
        // points Material at the item CurrentTime falls into: MSA_ShowMaterial the item's; MSA_FadeToMaterial, while inside
        // the item, the shared Combiner of the previous item's and this item's material with alpha = elapsed / item time.
        static void AdvanceSequence(UEMaterialNode m, float time)
        {
            if (m.B("Paused")) return;
            float last = m.F("LastTime"), cur = m.F("CurrentTime"), total = m.F("TotalTime");
            if (last > time) cur = 0f;
            else if (last > 0f) cur = R64(R64(X(time) - X(last)) + X(cur)).ToFloat();
            m.SetF("LastTime", time);
            bool loop = m.B("Loop");
            if (loop && total > 0f && cur > total)
            {
                int n = (int)Math.Floor((double)X87Ext.Div64(X(cur), X(total)).ToFloat());
                cur = R64(X(cur) - R64(X87Ext.From(n) * X(total))).ToFloat();
                while (cur > total) cur = R64(X(cur) - X(total)).ToFloat();
            }
            m.SetF("CurrentTime", cur);
            int num = (int)m.U("SequenceItems");
            float t = 0f;
            for (int i = 0; i < num; i++)
            {
                float itemTime = m.F($"SequenceItems#{i}.Time");
                float next = R64(X(t) + X(itemTime)).ToFloat();
                if (cur < t || (!(cur < next) && (loop || i != num - 1))) { t = next; continue; }
                UEMaterialNode item = m.O($"SequenceItems#{i}.Material");
                uint action = m.U($"SequenceItems#{i}.Action");
                if (action == 1 && cur < next)
                {
                    float x = R64(X87Ext.Div64(R64(X(cur) - X(t)), X(itemTime)) * X(255f)).ToFloat();
                    int alpha = Math.Clamp((int)Math.Floor(R64(X(x) + X87Ext.From(0.5)).ToDouble()), 0, 255);   // appRound [HP3 Core 0x10118cb0]
                    FadeColor.V["Color.B"] = FadeColor.V["Color.G"] = FadeColor.V["Color.R"] = 255; FadeColor.V["Color.A"] = (uint)alpha;
                    SetRef(FadeCombiner, "Material1", m.O($"SequenceItems#{(i - 1 < 0 ? num - 1 : i - 1)}.Material"));
                    SetRef(FadeCombiner, "Material2", item);
                    SetRef(m, "Material", FadeCombiner);
                }
                else if (action <= 1) SetRef(m, "Material", item);
                return;
            }
        }
        static void SetRef(UEMaterialNode n, string field, UEMaterialNode to) { if (to is null) n.R.Remove(field); else n.R[field] = to; }

        // Original: Engine.dll ?PreSetMaterial@UMaterial@@UAEXM@Z [HP3 0x1031dd80] (empty), UModifier's [HP3 0x1032a4e0],
        // UShader's [HP3 0x10441b00], UCombiner's [HP3 0x10441d50]; UMaterialSequence's then goes on as UModifier's.
        static void PreSetMaterial(UEMaterialNode m, UEMaterialConfig c)
        {
            if (m.IsA("MaterialSequence")) AdvanceSequence(m, c.Time);
            if (m.IsA("Modifier")) Pre(m.O("Material"));
            else if (m.IsA("Shader"))
                foreach (string f in new[] { "Diffuse", "Opacity", "Specular", "SpecularityMask", "SelfIllumination", "SelfIlluminationMask", "Detail" })
                    Pre(m.O(f));
            else if (m.IsA("Combiner"))
            {
                UEMaterialNode m1 = m.O("Material1"), m2 = m.O("Material2"), mask = m.O("Mask");
                Pre(m1); Pre(m2);
                if (mask is not null && mask != m1 && mask != m2) Pre(mask);
            }
            void Pre(UEMaterialNode x) { if (x is not null) PreSetMaterial(CheckFallback(x), c); }
        }

        // Original: Engine.dll ?MaterialUSize@UMaterial@@UAEHXZ [HP3 0x1031dda0] (0), UBitmapMaterial/UTexture [HP3 0x1031e400],
        // UModifier [HP3 0x1032a490], UShader [HP3 0x10441890], UCombiner [HP3 0x1034a470]; VSize alike (+0x80 slots)
        internal static int MaterialSize(UEMaterialNode m, string field)
        {
            if (m is null) return 0;
            if (m.IsA("BitmapMaterial")) return (int)m.U(field);
            if (m.IsA("Modifier")) return MaterialSize(m.O("Material"), field);
            if (m.IsA("Shader")) return MaterialSize(m.O("Diffuse") ?? m.O("SelfIllumination"), field);
            if (m.IsA("Combiner")) return Math.Max(MaterialSize(m.O("Material1"), field), MaterialSize(m.O("Material2"), field));
            return 0;
        }

        static readonly string[] Planes = { "XPlane", "YPlane", "ZPlane", "WPlane" };
        static readonly string[] Axes = { "X", "Y", "Z", "W" };
        static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string[]> matrixKeys = new();   // a matrix field's 16 keys
        static string[] MatrixKeys(string field) => matrixKeys.TryGetValue(field, out string[] keys) ? keys
            : matrixKeys.GetOrAdd(field, static f => { var k = new string[16]; for (int i = 0; i < 16; i++) k[i] = $"{f}.{Planes[i / 4]}.{Axes[i % 4]}"; return k; });
        static void StoreMatrix(UEMaterialNode m, string field, float[] v)
        {
            string[] keys = MatrixKeys(field);
            for (int i = 0; i < 16; i++) m.SetF(keys[i], v[i]);
        }
        static float[] LoadMatrix(UEMaterialNode m, string field)
        {
            var v = T16();
            string[] keys = MatrixKeys(field);
            for (int i = 0; i < 16; i++) v[i] = m.F(keys[i]);
            return v;
        }

        // UTexModifier::GetMatrix(FLOAT TimeSeconds) (vtable +0x9c): null = no matrix.
        // Original: Engine.dll ?GetMatrix@UTexModifier@@UAEPAVFMatrix@@M@Z [HP3 0x1032a7e0] (null)
        // Original: Engine.dll ?GetMatrix@UTexEnvMap@@UAEPAVFMatrix@@M@Z [HP3 0x10442a50]
        // Original: Engine.dll ?GetMatrix@UTexMatrix@@UAEPAVFMatrix@@M@Z [HP3 0x1032b020]
        // step (NOT ORIGINAL, render only): the matrix as a function of the time when it reads the time, else null.
        static float[] GetMatrix(UEMaterialNode m, float time, out UEMaterialTimeStep step)
        {
            step = null;
            if (m.IsA("TexEnvMap"))
            {
                uint t = m.U("EnvMapType");
                if (t == 0) m.V["TexCoordSource"] = 10; else if (t == 1) m.V["TexCoordSource"] = 11;
                return null;
            }
            if (m.IsA("TexPanner")) return Stored(m, step = new PannerStep(m, m.IsA("TexPannerTriggered")), time);
            if (m.IsA("TexScaler")) return ScalerMatrix(m);
            if (m.IsA("TexMatrix")) return LoadMatrix(m, "Matrix");
            if (m.IsA("TexRotator"))
            {
                var r = new RotatorStep(m);
                if (r.Type is 1 or 2) step = r;
                return Stored(m, r, time);
            }
            if (m.IsA("TexOscillatorTriggered")) throw new UEMaterialUnported("TexOscillatorTriggered.GetMatrix");
            if (m.IsA("TexOscillator")) return Stored(m, step = new OscillatorStep(m), time);
            return null;
        }
        // the matrix is cached in the object (M)
        static float[] Stored(UEMaterialNode m, UEMaterialTimeStep s, float time)
        {
            float[] v = s.Value(time);
            StoreMatrix(m, "M", v);
            return v;
        }

        // Original: Engine.dll ?GetMatrix@UTexPanner@@UAEPAVFMatrix@@M@Z [HP3 0x10442060]
        // d = PanDirection.Vector(); for X then Y: a = f32(d * PanRate * Time * (1/1024)) (one x87 register chain, PC64),
        // then f32((a - appFloor(a)) * 1024) into M[2][0] / M[2][1] of an identity; the matrix is cached in the object (M).
        sealed class PannerStep : UEMaterialTimeStep
        {
            readonly float _dx, _dy, _rate;
            readonly bool _isTriggered, _reverse; readonly float _triggered, _max;
            public PannerStep(UEMaterialNode m, bool triggered)
            {
                var d = UEValue.RotatorToVector(new UERotator((int)m.U("PanDirection.Pitch"), (int)m.U("PanDirection.Yaw"), (int)m.U("PanDirection.Roll")));
                _dx = d.x; _dy = d.y; _rate = m.F("PanRate");
                if (!(_isTriggered = triggered)) return;
                _triggered = m.F("TriggeredTime");
                if (_triggered < 0f) return;
                _max = (float)((double)m.F("StopAfterPeriod") / m.F("PanRate")); _reverse = m.B("Reverse");
            }
            internal override float[] Value(float time)
            {
                if (_isTriggered) time = TriggeredTime(time);
                float[] v = Identity();
                v[8] = Wrap(_dx); v[9] = Wrap(_dy);
                return v;
                float Wrap(float dir)
                {
                    float a = X87Ext.Round64(X87Ext.Round64(X87Ext.From(dir) * X87Ext.From(_rate)) * X87Ext.From(time)).ToFloat() * (1f / 1024f);
                    return (float)(((double)a - (int)Math.Floor((double)a)) * 1024.0);   // fild of appFloor's int: +0 for a = -0
                }
            }
            // a display frame's time before the trigger's (the trigger fell between the two ticks) is shown at the trigger's
            internal override float[] Presented(float time) => Value(_isTriggered && _triggered >= 0f && time < _triggered ? _triggered : time);

            // Original: Engine.dll ?GetMatrix@UTexPannerTriggered@@UAEPAVFMatrix@@M@Z [HP3 0x10442dd0] (GIsEditor is 0 in the game)
            float TriggeredTime(float time)
            {
                if (_triggered < 0f) return 0f;
                X87Ext t = X87Ext.Round64(X87Ext.From(time) - X87Ext.From(_triggered));
                if (_reverse)
                {
                    t = X87Ext.Round64(X87Ext.From(_max) - t);
                    if ((X87Ext.Fcom(t, X87Ext.From(0f)) & (X87Ext.C0 | X87Ext.C2)) == X87Ext.C0) return 0f;   // t < 0
                }
                else if ((X87Ext.Fcom(t, X87Ext.From(_max)) & (X87Ext.C0 | X87Ext.C3)) == 0) return _max;        // t > max
                return t.ToFloat();
            }
        }

        static X87Ext R64(X87Ext v) => X87Ext.Round64(v);
        static X87Ext X(float v) => X87Ext.From(v);

        // FRotationMatrix(FRotator): rows from the GMath sine table, x87 chains as written.
        // Original: Engine.dll not exported: FUN_103da7a0 [HP3 0x103da7a0] (called by UTexRotator::GetMatrix with the rotator by value)
        static float[] RotationMatrix(int pitch, int yaw, int roll)
        {
            float sr = BrushCoords.SinAngle(roll), sp = BrushCoords.SinAngle(pitch), sy = BrushCoords.SinAngle(yaw);
            float cr = BrushCoords.CosAngle(roll), cp = BrushCoords.CosAngle(pitch), cy = BrushCoords.CosAngle(yaw);
            var v = new float[16];
            v[0] = (X(cy) * X(cp)).ToFloat(); v[1] = (X(cp) * X(sy)).ToFloat(); v[2] = sp;
            float t = (X(cr) * X(sy)).ToFloat();
            X87Ext cycr = R64(X(cy) * X(cr));
            v[4] = R64(R64(R64(X(cy) * X(sp)) * X(sr)) - X(t)).ToFloat();
            v[5] = R64(R64(R64(X(sy) * X(sp)) * X(sr)) + cycr).ToFloat();
            v[6] = (-(X(cp) * X(sr))).ToFloat();
            v[8] = (-R64(R64(cycr * X(sp)) + R64(X(sy) * X(sr)))).ToFloat();
            v[9] = R64(R64(X(cy) * X(sr)) - R64(X(t) * X(sp))).ToFloat();
            v[10] = (X(cp) * X(cr)).ToFloat();
            v[15] = 1f;
            return v;
        }

        // Original: Engine.dll ?GetMatrix@UTexRotator@@UAEPAVFMatrix@@M@Z [HP3 0x10442f00]
        // TexRotationType 1: Rotation * Time (FRotator::operator*(FLOAT) [HP3 Core 0x10105150]: truncation by msvcr70-style
        // _ftol2 [HP3 Core 0x10159950]: fistp into 64 bits, corrected toward zero, eax = the low 32 bits), each & 0xffff;
        // 2: Rotation + (trunc of Amplitude * appSin(2pi * (frac(Rate * Time / 65535) + Phase))) per component; else Rotation.
        // With an offset the matrix becomes Translate(-o) * R * Translate(o) (o in row 2, divided by the material size).
        sealed class RotatorStep : UEMaterialTimeStep
        {
            public readonly uint Type;
            readonly int _p, _y, _r;
            readonly int[] _rate, _phase, _amplitude;   // Pitch, Yaw, Roll (type 2)
            readonly Offset _offset;
            public RotatorStep(UEMaterialNode m)
            {
                _p = (int)m.U("Rotation.Pitch"); _y = (int)m.U("Rotation.Yaw"); _r = (int)m.U("Rotation.Roll");
                Type = m.U("TexRotationType");
                if (Type == 2)
                {
                    int[] Of(string f) => new[] { (int)m.U(f + ".Pitch"), (int)m.U(f + ".Yaw"), (int)m.U(f + ".Roll") };
                    _rate = Of("OscillationRate"); _phase = Of("OscillationPhase"); _amplitude = Of("OscillationAmplitude");
                }
                _offset = new Offset(m);
            }
            internal override float[] Value(float time)
            {
                int Trunc(X87Ext x)
                {
                    var b = x.TruncateToInteger();
                    if (b < long.MinValue || b > long.MaxValue) throw new NotSupportedException("UTexRotator::GetMatrix: _ftol2 of a value outside 64 bits (not ported)");
                    return unchecked((int)(long)b);
                }
                int p = _p, y = _y, r = _r;
                if (Type == 1)
                {
                    int Scaled(int c) => Trunc(R64(X87Ext.From(c) * X(time))) & 0xffff;
                    p = Scaled(p); y = Scaled(y); r = Scaled(r);
                }
                else if (Type == 2)
                {
                    X87Ext Osc(int c)
                    {
                        float t = R64(R64(X87Ext.From(_rate[c]) * X(time)) * X(BitConverter.Int32BitsToSingle(0x37800080))).ToFloat();
                        int n = (int)Math.Floor((double)t);
                        double a = R64(R64(R64(X(t) - X87Ext.From(n)) + X87Ext.From(_phase[c])) * X87Ext.From(6.283185307179586)).ToDouble();
                        return R64(UEX87Transcendental.Fsin(X87Ext.From(a)) * X87Ext.From(_amplitude[c]));
                    }
                    float pf = Osc(0).ToFloat(), yf = Osc(1).ToFloat();
                    r += Trunc(Osc(2)); y += Trunc(X(yf)); p += Trunc(X(pf));
                }
                return _offset.Around(RotationMatrix(p, y, r));
            }
        }

        // The shared tail of UTexRotator / UTexOscillator::GetMatrix [HP3 Engine 0x10443144 / 0x10442679]: with UOffset or
        // VOffset set, M = Translate(-o) * M * Translate(o), o = offset / material size in row 2; M is kept in the object.
        readonly struct Offset
        {
            readonly bool _set; readonly float _du, _dv;
            public Offset(UEMaterialNode m)
            {
                float uo = m.F("UOffset"), vo = m.F("VOffset");
                _du = _dv = 0f;
                if (!(_set = uo != 0f || vo != 0f)) return;
                _du = X87Ext.Div64(X(uo), X87Ext.From(MaterialSize(m, "USize"))).ToFloat();
                _dv = X87Ext.Div64(X(vo), X87Ext.From(MaterialSize(m, "VSize"))).ToFloat();
            }
            public float[] Around(float[] v)
            {
                if (!_set) return v;
                float[] to = Identity(), back = Identity();
                to[8] = _du; to[9] = _dv; back[8] = -_du; back[9] = -_dv;
                return Mul(Mul(back, v), to);
            }
        }

        // Original: Engine.dll ?GetMatrix@UTexOscillator@@UAEPAVFMatrix@@M@Z [HP3 0x104423a0]
        // s = Time * Rate; OT_Pan: M[2][0|1] = Amplitude * sin(2pi * (frac(s) + Phase)); OT_Stretch: M[0][0] | M[1][1] =
        // 1 + the same; OT_StretchRepeat: 1 + Amplitude * sin(frac(s) * pi/2 + Phase * 2pi). OT_Jitter [HP3 0x10442408 /
        // 0x10442557] draws appFrand (the CRT rand stream the game shares) and keeps LastSu / LastSv / Current*Jitter; no
        // shipped oscillator uses it, so it is refused here.
        sealed class OscillatorStep : UEMaterialTimeStep
        {
            readonly float[] _rate = new float[2], _phase = new float[2], _amplitude = new float[2];   // U, V
            readonly uint[] _type = new uint[2];
            readonly Offset _offset;
            public OscillatorStep(UEMaterialNode m)
            {
                for (int i = 0; i < 2; i++)
                {
                    string a = i == 0 ? "U" : "V";
                    _rate[i] = m.F(a + "OscillationRate"); _phase[i] = m.F(a + "OscillationPhase");
                    _type[i] = m.U(a + "OscillationType"); _amplitude[i] = m.F(a + "OscillationAmplitude");
                }
                _offset = new Offset(m);
            }
            internal override float[] Value(float time)
            {
                float[] v = Identity();
                for (int i = 0; i < 2; i++)
                {
                    float s = (X(time) * X(_rate[i])).ToFloat(), phase = _phase[i];
                    uint type = _type[i];
                    if (type > 3) continue;
                    if (type == 3) throw new UEMaterialUnported("TexOscillator OT_Jitter (appFrand on the shared rand stream)");
                    X87Ext frac = R64(X(s) - X87Ext.From((int)Math.Floor((double)s)));
                    X87Ext arg = type == 2 ? R64(R64(frac * X87Ext.From(1.5707963267948966)) + R64(X(phase) * X87Ext.From(6.283185307179586)))
                                           : R64(R64(frac + X(phase)) * X87Ext.From(6.283185307179586));
                    X87Ext w = R64(UEX87Transcendental.Fsin(X87Ext.From(arg.ToDouble())) * X(_amplitude[i]));
                    if (type == 0) v[i == 0 ? 8 : 9] = w.ToFloat();
                    else v[i == 0 ? 0 : 5] = R64(w + X87Ext.From(1)).ToFloat();
                }
                return _offset.Around(v);
            }
        }

        // Original: Engine.dll ?GetMatrix@UTexScaler@@UAEPAVFMatrix@@M@Z [HP3 0x104421d0]
        static float[] ScalerMatrix(UEMaterialNode m)
        {
            var v = T16();
            v[0] = (float)(1.0 / m.F("UScale"));
            v[5] = (float)(1.0 / m.F("VScale"));
            v[8] = (float)((double)m.F("UOffset") / MaterialSize(m, "USize"));
            v[9] = (float)((double)m.F("VOffset") / MaterialSize(m, "VSize"));
            v[10] = 1f; v[15] = 1f;
            StoreMatrix(m, "M", v);
            return v;
        }

        // UConstantMaterial::GetColor(FLOAT TimeSeconds) (vtable +0x9c)
        // Original: Engine.dll ?GetColor@UConstantMaterial@@UAE?AVFColor@@M@Z [HP3 0x10329850] (0)
        // Original: Engine.dll ?GetColor@UConstantColor@@UAE?AVFColor@@M@Z [HP3 0x10329dc0]
        // fade (NOT ORIGINAL, render only): a FadeColor's colour as a function of the time, else null.
        uint GetColor(UEMaterialNode m, out UEMaterialTimeColor fade)
        {
            fade = null;
            if (m.IsA("ConstantColor")) return m.Color("Color");
            if (!m.IsA("FadeColor")) return 0;
            fade = new UEMaterialTimeColor(m.U("ColorFadeType"), m.Color("Color1"), m.Color("Color2"), m.F("FadePhase"), m.F("FadePeriod"), alphaOnly: false);
            return FadeValue(fade.Type, fade.Color1, fade.Color2, fade.Phase, fade.Period, C.Time);
        }
        // Original: Engine.dll ?GetColor@UFadeColor@@UAE?AVFColor@@M@Z [HP3 0x10443e60]
        // x = (Time + FadePhase) / FadePeriod; FC_Linear: a triangle wave of x; FC_Sinusoidal: (cos(x * pi/2) + 1) / 2;
        // result = FColor(Color1.Plane() * a + Color2.Plane() * (1 - a)) (floor of each channel * 255, clamped).
        internal static uint FadeValue(uint type, uint c1, uint c2, float phase, float period, float time)
        {
            float x = X87Ext.Div64(R64(X(time) + X(phase)), X(period)).ToFloat(), a;
            if (type == 1)
            {
                double arg = R64(X(x) * X87Ext.From(1.5707963267948966)).ToDouble();
                a = R64(R64(UEX87Transcendental.Fcos(X87Ext.From(arg)) + X87Ext.From(1)) * X87Ext.From(0.5)).ToFloat();
            }
            else if (type == 0)
            {
                int n = (int)Math.Floor((double)x);
                X87Ext f = R64(X(x) - X87Ext.From(n));
                a = (n % 2 == 0 ? R64(X87Ext.From(1) - f) : f).ToFloat();
            }
            else return c1;
            float b = R64(X87Ext.From(1) - X(a)).ToFloat();
            uint result = 0;
            for (int k = 0; k < 4; k++)   // byte k of the FColor dword (B, G, R, A)
            {
                // FColor::Plane [HP3 Engine 0x1031c0c0]: channel * (1/255f); FPlane * FLOAT and + [HP3 Core 0x10104bd0 / 0x10104b30]
                float Ch(uint c) => (X87Ext.From((int)(c >> 8 * k & 0xff)) * X(BitConverter.Int32BitsToSingle(0x3b808081))).ToFloat();
                float sum = R64(X((X(b) * X(Ch(c2))).ToFloat()) + X((X(a) * X(Ch(c1))).ToFloat())).ToFloat();
                // FColor(FPlane) [HP3 Engine 0x10347870]: Clamp(appFloor(channel * 255f), 0, 255)
                int q = (int)Math.Floor((double)(X(sum) * X(255f)).ToFloat());
                result |= (uint)Math.Clamp(q, 0, 255) << 8 * k;
            }
            return result;
        }

        // UBitmapMaterial::Get(DOUBLE Time, UViewport*) (vtable +0xa0): UTexture's [HP3 Engine 0x1031f1a0] first runs
        // UTexture::Update(Time) [HP3 Engine 0x10538d50] (the caller runs it: UEMaterialConfig.UpdateTexture; the procedural
        // tick is UE2ProceduralTextures, UTexture's own AnimNext animation is not ported) and returns AnimCurrent if set,
        // else itself; UBitmapMaterial's [HP3 Engine 0x1031e3e0] returns itself.
        internal static UEMaterialNode Get(UEMaterialNode bitmap) => bitmap.IsA("Texture") ? bitmap.O("AnimCurrent") ?? bitmap : bitmap;

        // ---------------------------------------------------------------- CheckMaterial<T>
        // Original: D3DDrv.dll not exported: FUN_10006fd0 [HP3 0x10006fd0] (the UBitmapMaterial instance; UShader 0x10007ae0,
        // UCombiner 0x10007380, UConstantMaterial 0x10006c20, UVertexColor 0x10006870, UTexture 0x10007730,
        // UTerrainMaterial 0x1001cf20, UParticleMaterial 0x1001d2d0, UProjectorMaterial 0x1001d680: the calls of the
        // SetMaterial loop [HP3 0x1001e667..0x1001e7d8])
        UEMaterialNode Check(string cls, UEMaterialNode material, Info info, bool useFallbacks)
        {
            UEMaterialNode Fb(UEMaterialNode x) => useFallbacks && x is not null ? CheckFallback(x) : x;
            UEMaterialNode m = Fb(material);
            if (m is not null && m.IsA(cls)) return m;
            m = Fb(material);
            if (m is null || !m.IsA("Modifier")) return null;
            UEMaterialNode result;
            do
            {
                result = Fb(m.O("Material"));
                if (result is not null && !result.IsA(cls)) result = null;
                m = Fb(m.O("Material"));
            } while (m is not null && m.IsA("Modifier"));
            if (result is null || info is null) return result;
            bool first = true;
            m = material;
            if (useFallbacks) { if (m is null) return result; m = CheckFallback(m); }
            while (m is not null && m.IsA("Modifier"))
            {
                if (HasFallback(m) && useFallbacks) info.BestFallbackPoint = m;
                if (m.IsA("TexModifier"))
                {
                    float[] mm = GetMatrix(m, C.Time, out UEMaterialTimeStep step);
                    if (mm is not null)
                    {
                        info.ModifyTextureTransforms = true;
                        // (a pass keeps TimeBase and a ConstantStep's matrix: their own arrays, not the compile's)
                        if (step is not null && info.TimeSteps is null) { info.TimeBase = (float[])info.Matrix.Clone(); info.TimeSteps = info.NewSteps(); }
                        info.TimeSteps?.Add(step ?? new ConstantStep((float[])mm.Clone()));
                        info.Matrix = Mul(info.Matrix, mm, T16());
                    }
                    if (first && m.U("TexCoordSource") != 13)
                    {
                        info.ModifyTextureTransforms = true;
                        info.TexCoordSource = (int)m.U("TexCoordSource"); info.TexCoordCount = (int)m.U("TexCoordCount");
                        info.TexCoordProjected = m.B("TexCoordProjected");
                        first = false;
                    }
                }
                if (m.IsA("FinalBlend"))
                {
                    info.ModifyFramebufferBlending = true;
                    info.FrameBufferBlending = (int)m.U("FrameBufferBlending");
                    info.ZWrite = m.B("ZWrite"); info.ZTest = m.B("ZTest"); info.AlphaTest = m.B("AlphaTest");
                    info.TwoSided = m.B("TwoSided"); info.AlphaRef = m.U("AlphaRef");
                }
                if (m.IsA("ColorModifier"))
                {
                    info.ModifyColor = true;
                    info.AlphaBlend |= m.B("AlphaBlend"); info.TwoSided |= m.B("RenderTwoSided");
                    info.TFactorColor = m.Color("Color");
                }
                if (m.IsA("OpacityModifier"))
                {
                    info.ModifyOpacity = true; info.Opacity = m.O("Opacity"); info.OverrideTexModifier = m.B("bOverrideTexModifier");
                }
                m = Fb(m.O("Material"));
            }
            return result;
        }

        // Original: Core.dll ??XFMatrix@@QAEXV0@@Z [HP3 0x10108130] (this = a, Other = b; result[r][c] = sum a[r][k] b[k][c]).
        // One x87 register chain per element (PC64, a rounding at each faddp, one fstp dword); the terms are summed in the
        // order k = 1, 0, 3, 2 in row 0 and k = 3, 2, 0, 1 in rows 1..3 [HP3 0x1010813b.. / 0x101081d4..].
        static float[] Mul(float[] a, float[] b, float[] o = null)
        {
            o ??= new float[16];
            for (int r = 0; r < 4; r++)
                for (int c = 0; c < 4; c++)
                {
                    X87Ext T(int k) => X87Ext.From(b[4 * k + c]) * X87Ext.From(a[4 * r + k]);
                    int k0 = r == 0 ? 1 : 3, k1 = r == 0 ? 0 : 2, k2 = r == 0 ? 3 : 0, k3 = r == 0 ? 2 : 1;
                    o[4 * r + c] = X87Ext.Round64(X87Ext.Round64(X87Ext.Round64(T(k0) + T(k1)) + T(k2)) + T(k3)).ToFloat();
                }
            return o;
        }

        // ---------------------------------------------------------------- stage helpers
        // Original: D3DDrv.dll not exported: FUN_10004790 [HP3 0x10004790] (called first by the BitmapMaterial branch of
        // HandleCombinedMaterial [HP3 0x10007f00])
        void SetStageTexture(int pass, int stage, UEMaterialNode bitmap)
        {
            S(pass, stage, 0) = 0;
            if (bitmap is null) { _p[pass].Tex[stage] = null; return; }
            UEMaterialNode t = StageGet(bitmap);
            _p[pass].Tex[stage] = t.RenderInterface ?? t;
            if (t.IsA("Cubemap") && C.UseCubemaps)
                S(pass, stage, SAddressU) = S(pass, stage, SAddressV) = S(pass, stage, SAddressW) = C.CubeAddress;
            else
            {
                uint u = bitmap.U("UClampMode"), v = bitmap.U("VClampMode");
                if (u == 0) S(pass, stage, SAddressU) = 1; else if (u == 1) S(pass, stage, SAddressU) = 3;
                if (v == 0) S(pass, stage, SAddressV) = 1; else if (v == 1) S(pass, stage, SAddressV) = 3;
                S(pass, stage, SAddressW) = C.CubeAddress;
            }
        }

        // The bitmap's Get (vtable +0xa0, Viewport +0x13c CurrentTime) whose GetRenderInterface (+0x9c) the stage caches
        UEMaterialNode StageGet(UEMaterialNode bitmap)
        {
            if (bitmap.IsA("Texture")) C.UpdateTexture?.Invoke(bitmap);   // Get(Viewport +0x13c CurrentTime): Update first
            return bitmap.IsA("ShadowBitmapMaterial")
                ? (C.ShadowGet ?? throw new UEMaterialUnported("ShadowBitmapMaterial.Get without the scene (UE2ShadowBitmap)"))(bitmap)
                : Get(bitmap);
        }

        void SetLightmap(int pass, int stage) { S(pass, stage, 0) = 0; _p[pass].Tex[stage] = C.Lightmap ? UEMaterialPass.LightmapTexture : null; }

        // Original: D3DDrv.dll not exported: FUN_100044d0 [HP3 0x100044d0] (the lightmap stage; SetSimpleMaterial [HP3 0x1000ebd0])
        void LightmapStage(int pass, int stage)
        {
            S(pass, stage, SAlphaArg1) = 1; S(pass, stage, SColorArg1) = 2; S(pass, stage, SColorArg2) = 1; S(pass, stage, SAlphaOp) = 2;
            S(pass, stage, SColorOp) = !C.Modulate2X || C.UseStaticLighting ? 4 : C.Modulate2XOp;
            SetLightmap(pass, stage);
            S(pass, stage, SAddressU) = S(pass, stage, SAddressV) = 3;
            S(pass, stage, STexCoordIndex) = 1; S(pass, stage, SUseTransform) = 0;
        }

        // Original: D3DDrv.dll not exported: FUN_100046f0 [HP3 0x100046f0] (first stage of a separate lighting pass)
        void LightingPassStage(int pass, int stage, bool lighting)
        {
            S(pass, stage, SAlphaArg1) = 0; S(pass, stage, SColorArg1) = 2; S(pass, stage, SColorArg2) = 0; S(pass, stage, SAlphaOp) = 2;
            S(pass, stage, SColorOp) = !C.Lightmap ? 3 : !lighting ? 2 : C.Modulate2X ? C.Modulate2XOp : 4;
            SetLightmap(pass, stage);
            S(pass, stage, SAddressU) = S(pass, stage, SAddressV) = 1;
            S(pass, stage, STexCoordIndex) = 1; S(pass, stage, SUseTransform) = 0;
        }

        // Original: D3DDrv.dll not exported: FUN_10004560 [HP3 0x10004560] (vertex lighting folded into stage 0)
        void DiffuseLitStage(int pass, int stage)
        {
            S(pass, stage, SColorArg2) = 0; S(pass, stage, SAlphaArg2) = 0;
            S(pass, stage, SAlphaOp) = 4; S(pass, stage, SColorOp) = C.Modulate2X ? C.Modulate2XOp : 4;
        }

        // Original: D3DDrv.dll not exported: FUN_10004630 [HP3 0x10004630] (a vertex lighting stage of its own)
        void VertexLightStage(int pass, int stage)
        {
            S(pass, stage, SColorArg1) = 0; S(pass, stage, SColorArg2) = 1;
            S(pass, stage, SColorOp) = C.Modulate2X ? C.Modulate2XOp : 4;
            S(pass, stage, SAlphaArg2) = 1; S(pass, stage, SAlphaOp) = 3;
        }

        // Original: D3DDrv.dll not exported: FUN_10004680 [HP3 0x10004680] (the ColorModifier stage)
        void ColorModifierStage(int pass, int stage)
        {
            S(pass, stage, SAlphaArg1) = 1; S(pass, stage, SAlphaArg2) = 3; S(pass, stage, SColorArg1) = 1; S(pass, stage, SColorArg2) = 3;
            S(pass, stage, SAlphaOp) = 4; S(pass, stage, SColorOp) = C.Modulate2X ? C.Modulate2XOp : 4;
            S(pass, stage, 0) = 0; _p[pass].Tex[stage] = null;
        }

        // Original: D3DDrv.dll not exported: FUN_10004e90 [HP3 0x10004e90] (the specular stage of SetShaderMaterial)
        void SpecularStage(int pass, int stage, UEMaterialNode bitmap, bool hasMask, bool constMask)
        {
            SetStageTexture(pass, stage, bitmap);
            S(pass, stage, SAlphaArg1) = 1; S(pass, stage, SAlphaOp) = 2; S(pass, stage, SColorArg2) = 2;
            if (!hasMask) { S(pass, stage, SColorArg1) = 1; S(pass, stage, SColorOp) = 7; }
            else if (constMask) { S(pass, stage, SColorArg1) = 3; S(pass, stage, SColorArg0) = 1; S(pass, stage, SColorOp) = 0x19; }
            else { S(pass, stage, SColorArg1) = 1; S(pass, stage, SColorOp) = (C.TextureOpCaps & 0x20000) != 0 ? 0x12 : C.Modulate2XOp; }
        }

        // the "mask bitmap" stage several branches write: its alpha selected, the colour passed through
        void MaskStage(int pass, int stage, UEMaterialNode bitmap, Info info)
        {
            SetStageTexture(pass, stage, bitmap);
            S(pass, stage, SAlphaArg1) = 2; S(pass, stage, SAlphaOp) = 2; S(pass, stage, SColorOp) = 3;
            S(pass, stage, SAlphaArg2) = 1; S(pass, stage, SColorArg2) = 1;
            ApplyTexModifier(pass, stage, info);
        }

        // Original: D3DDrv.dll not exported: FUN_100048a0 [HP3 0x100048a0] (FinalBlend onto pass 0; SetSimpleMaterial [HP3 0x1000ebd0])
        void ApplyFinalBlend(Info info)
        {
            switch (info.FrameBufferBlending)
            {
                case 0: H(0, HSrc) = 2; H(0, HDest) = 1; H(0, HAlphaBlending) = 0; break;
                case 1: Blend(9, 3, true, Gray); break;
                case 2: H(0, HSrc) = 5; H(0, HDest) = 6; H(0, HAlphaBlending) = 1; break;
                case 3: Blend(2, 6, true, 0); break;
                case 4: Blend(2, 2, true, 0); break;
                case 5: Blend(1, 4, true, 0); break;
                case 6: Blend(2, 4, true, 0); break;
                case 7: Blend(1, 2, true, 0); break;
                case 8: Blend(5, 2, true, 0); break;
            }
            H(0, HZWrite) = info.ZWrite ? 1u : 0; H(0, HZTest) = info.ZTest ? 1u : 0; H(0, HTwoSided) = info.TwoSided ? 1u : 0;
            H(0, HAlphaTest) = info.AlphaTest ? 1u : 0; H(0, HAlphaRef) = info.AlphaRef;
            void Blend(uint src, uint dest, bool fog, uint color)
            {
                H(0, HSrc) = src; H(0, HDest) = dest; H(0, HAlphaBlending) = 1; H(0, HOverrideFog) = 1; H(0, HFogColor) = color;
            }
        }

        // Original: D3DDrv.dll not exported: FUN_10005760 [HP3 0x10005760] (called after every SetStageTexture of a
        // modified bitmap, first in the BitmapMaterial branch of HandleCombinedMaterial [HP3 0x10007f00])
        void ApplyTexModifier(int pass, int stage, Info info)
        {
            if (!info.ModifyTextureTransforms) return;
            uint ttff = info.TexCoordCount switch
            {
                0 => 2,
                1 => 3,
                2 => 4,
                _ => throw new UEMaterialUnported($"Unknown TexCoordCount {info.TexCoordCount} (GError in the original)"),
            };
            if (info.TexCoordProjected) ttff |= 0x100;
            S(pass, stage, STTFF) = ttff;
            // [HP3 0x100057f4..0x10005810]: the 2-component flags for any non-projected source, not only the remapped
            // sphere / reflection sources
            if (C.NoCubeHardware)
            {
                if (info.TexCoordSource is 10 or 11) info.TexCoordSource = 8;
                if (!info.TexCoordProjected) S(pass, stage, STTFF) = 2;
            }
            bool identity = IsIdentity(info.Matrix);
            if (info.TimeSteps is not null)
                (_p[pass].TimeStage ??= new UEMaterialTimeStage[8])[stage] = new UEMaterialTimeStage(info.TimeBase, info.TimeSteps.ToArray(),
                    plain: info.TexCoordSource is >= 0 and <= 7 or 9 or 11);
            switch (info.TexCoordSource)
            {
                case >= 0 and <= 7:
                    S(pass, stage, STexCoordIndex) = (uint)info.TexCoordSource;
                    if (!info.TexCoordProjected && identity) S(pass, stage, SUseTransform) = 0;
                    else SetTransform(info.Matrix);
                    break;
                case 8:
                    {
                        // [HP3 D3DDrv 0x100058a4]: D3DXMatrixInverse(Camera), times the modifier matrix unless it is identity;
                        // camera-space position as the coordinate.
                        float[] inv = D3DXInverse(CameraMatrix());
                        SetTransform(identity ? inv : D3DXMultiply(inv, info.Matrix));
                        S(pass, stage, STexCoordIndex) = 0x20000;
                        _p[pass].CameraStage[stage] = 1;
                        break;
                    }
                case 9:
                case 11:
                    if (!identity) SetTransform(info.Matrix); else S(pass, stage, SUseTransform) = 0;
                    S(pass, stage, STexCoordIndex) = info.TexCoordSource == 9 ? 0x20000u : 0x30000u;
                    break;
                case 10:
                    {
                        // [HP3 D3DDrv 0x10005977]: with a modifier matrix first D3DXMatrixMultiply(Camera, Matrix) (the SSE2
                        // body [HP3 D3DDrv 0x10038ed0]: single precision, row by row, terms 0..3 added left to right), then
                        // D3DXMatrixTranspose (the generic body: the SSE2 table does not replace slot +0x94).
                        float[] cam = CameraMatrix();
                        if (!identity) cam = D3DXMultiply(cam, info.Matrix);
                        for (int r = 0; r < 4; r++)
                            for (int c = 0; c < 4; c++) S(pass, stage, SMatrix + 4 * r + c) = BitConverter.SingleToUInt32Bits(cam[4 * c + r]);
                        S(pass, stage, SUseTransform) = 1;
                        S(pass, stage, STexCoordIndex) = 0x30000;
                        _p[pass].CameraStage[stage] = 2;
                        break;
                    }
                case 13:
                    S(pass, stage, STexCoordIndex) = 0; S(pass, stage, SUseTransform) = 0;
                    break;
                default:
                    throw new UEMaterialUnported($"Unknown TexCoordSource {info.TexCoordSource} (GError in the original)");
            }
            void SetTransform(float[] m)
            {
                for (int i = 0; i < 16; i++) S(pass, stage, SMatrix + i) = BitConverter.SingleToUInt32Bits(m[i]);
                S(pass, stage, SUseTransform) = 1;
            }
            float[] CameraMatrix()
            {
                var cam = T16();
                for (int i = 0; i < 16; i++) cam[i] = BitConverter.UInt32BitsToSingle(C.Camera[i]);
                return cam;
            }
        }

        // Original: D3DDrv.dll not exported: FUN_10038ed0 [HP3 0x10038ed0] (D3DXMatrixMultiply, the SSE2 body of the
        // statically linked D3DX8 [table HP3 0x10031a00]; reached through 0x100277fd from ApplyTexModifier [HP3 0x100058da]):
        // single precision, row by row, the terms k = 0..3 added left to right.
        static float[] D3DXMultiply(float[] a, float[] b)
        {
            var o = T16();
            for (int r = 0; r < 4; r++)
                for (int c = 0; c < 4; c++)
                {
                    float acc = (float)(a[4 * r] * b[c]);
                    for (int k = 1; k < 4; k++) acc = (float)(acc + (float)(a[4 * r + k] * b[4 * k + c]));
                    o[4 * r + c] = acc;
                }
            return o;
        }

        // rcpss is the CPU's own approximate reciprocal (relative error up to 1.5 * 2^-12; Intel's and AMD's tables give
        // different bits, an emulator has its own). Modelled as the correctly rounded 1/x, which is what the judge's
        // emulator (unicorn / QEMU) computes; after the body's Newton step a real CPU differs from this in the last bits
        // of the inverse. Those feed a texture-coordinate matrix only (CLAUDE.md section 1, presentation-only numbers).
        static float Rcpss(float x) => 1f / x;

        // Original: D3DDrv.dll not exported: FUN_10039270 [HP3 0x10039270] (D3DXMatrixInverse, the SSE2 body of the
        // statically linked D3DX8 [table HP3 0x10031a00]; reached through 0x10027d2f from ApplyTexModifier [HP3 0x100058b3]).
        // Cramer's rule on four-float registers; the statements below are the body's instructions in order (x0..x7 the
        // xmm registers, sNN the stack slot [esp + 0xNN]), so every product and sum rounds where the original's does.
        static float[] D3DXInverse(float[] m)
        {
            static Vector4 Sh(Vector4 a, Vector4 b, int i) => new(a[i & 3], a[i >> 2 & 3], b[i >> 4 & 3], b[i >> 6 & 3]);   // shufps
            var o = T16();
            Vector4 x0 = default, x1 = default, x2, x3 = default, x4 = default, x5, x6, x7, s10, s20, s30, s40, s50, s60, s70, s80, s90, sa0, sb0, sc0, sd0, se0;
            x0 = new(m[2], m[3], x0.Z, x0.W); x4 = new(m[10], m[11], x4.Z, x4.W); x0 = new(x0.X, x0.Y, m[6], m[7]);
            x4 = new(x4.X, x4.Y, m[14], m[15]); x3 = new(m[8], m[9], x3.Z, x3.W); x1 = new(m[0], m[1], x1.Z, x1.W);
            x3 = new(x3.X, x3.Y, m[12], m[13]); x1 = new(x1.X, x1.Y, m[4], m[5]); x5 = x0; x0 = Sh(x0, x4, 0x88); x4 = Sh(x4, x5, 0xdd);
            x5 = x4; x5 *= x0; x5 = Sh(x5, x5, 0xb1); x6 = x5; x5 = Sh(x5, x5, 0x4e); x7 = x3; x3 = Sh(x3, x1, 0xdd); x1 = Sh(x1, x7, 0x88);
            x7 = x3; x3 *= x5; x2 = default; x5 *= x1; s30 = x5; x5 = x7; x7 *= x6; x6 *= x1; x3 -= x7; x7 = x5; x5 *= x0;
            x0 = Sh(x0, x0, 0x4e); x5 = Sh(x5, x5, 0xb1); s40 = x6; x6 = x4; x6 *= x5; x6 += x3; x3 = x5; x5 = Sh(x5, x5, 0x4e); x3 *= x1;
            s50 = x3; x3 = x4; x3 *= x5; x5 *= x1; x6 -= x3; x3 = x7; x7 = Sh(x7, x7, 0x4e); x7 *= x4; x7 = Sh(x7, x7, 0xb1); s60 = x5;
            x5 = x0; x0 *= x7; x0 += x6; x6 = x7; x7 = Sh(x7, x7, 0x4e); x6 *= x1; s70 = x4; x4 = x5; x5 *= x7; x7 *= x1; x0 -= x5;
            x7 -= x6; x5 = x1; x1 *= x0; x7 = Sh(x7, x7, 0x4e); x6 = x1; x1 = Sh(x1, x1, 0x4e); s20 = x0; x1 += x6; x0 = x1;
            x1 = Sh(x1, x1, 0xb1); x1.X += x0.X; s10 = x1; x0 = x5; x5 *= x3; x5 = Sh(x5, x5, 0xb1); x6 = x5; x5 = Sh(x5, x5, 0x4e);
            s80 = x4; x4 = s70; s90 = x3; x3 = x4; x3 *= x6; x3 += x7; x7 = x4; x7 *= x5; x7 -= x3; x3 = x4; x3 *= x0;
            x3 = Sh(x3, x3, 0xb1); sa0 = x5; x5 = s90; sb0 = x6; x6 = x5; x5 *= x3; x5 += x7; x7 = x3; x3 = Sh(x3, x3, 0x4e); sc0 = x4;
            x4 = x6; x4 *= x3; sd0 = x6; x6 = x5; x6 -= x4; x4 = s30; x5 = s40; x4 -= x5; x4 = Sh(x4, x4, 0x4e); x5 = s80; x7 *= x5;
            x3 *= x5; x4 -= x7; x0 *= x5; x4 += x3; x0 = Sh(x0, x0, 0xb1); x3 = x0; x0 = Sh(x0, x0, 0x4e); x7 = sc0; se0 = x6; x6 = x7;
            x7 *= x3; x6 *= x0; x4 += x7; x4 -= x6; x6 = s60; x7 = s50; x6 -= x7; x6 = Sh(x6, x6, 0x4e); x7 = sb0; x7 *= x5; x7 -= x6;
            x6 = sa0; x5 *= x6; x7 -= x5; x5 = sd0; x3 *= x5; x5 *= x0; x7 -= x3; x0 = x2; x2 = x5; x2 += x7;
            bool singular = !(x1.X < x0.X || x1.X > x0.X); x6 = se0;
            if (singular) throw new UEMaterialUnported("D3DXMatrixInverse of a singular camera matrix (it returns NULL; the original then copies an unset stack matrix)");
            x0 = x1; x1 = s20; x3 = x0; x0.X = Rcpss(x0.X); x5 = x0; x0.X *= x0.X; x3.X *= x0.X; x5.X += x5.X; x5.X -= x3.X;
            x5 = Sh(x5, x5, 0); x1 *= x5; o[0] = x1.X; o[1] = x1.Y; o[2] = x1.Z; o[3] = x1.W; x4 *= x5; o[4] = x4.X; o[5] = x4.Y;
            o[6] = x4.Z; o[7] = x4.W; x6 *= x5; o[8] = x6.X; o[9] = x6.Y; o[10] = x6.Z; o[11] = x6.W; x5 *= x2; o[12] = x5.X; o[13] = x5.Y;
            o[14] = x5.Z; o[15] = x5.W;
            return o;
        }

        // Original: D3DDrv.dll not exported: FUN_100040d0 [HP3 0x100040d0] (detail scale: Info.Matrix * Scale(s, s, 1, 1),
        // inlined x87; called before the detail handler in SetSimpleMaterial [HP3 0x1000ebd0])
        static void ScaleDetail(Info info, float s)
        {
            info.ModifyTextureTransforms = true;
            info.TimeSteps?.Add(new DetailStep(s));
            info.Matrix = ScaleDetail(info.Matrix, s);
        }
        sealed class ConstantStep : UEMaterialTimeStep   // a modifier that does not read the time (TexScaler, TexMatrix, a fixed TexRotator)
        {
            readonly float[] _m;
            public ConstantStep(float[] m) { _m = m; }
            internal override float[] Value(float time) => _m;
        }
        sealed class DetailStep : UEMaterialTimeStep
        {
            readonly float _s;
            public DetailStep(float s) { _s = s; }
            internal override float[] Value(float time) => throw new NotSupportedException();
            internal override float[] Apply(float[] info, float time, bool presented) => ScaleDetail(info, _s);
        }
        static float[] ScaleDetail(float[] m, float s)
        {
            float[] o = new float[16];
            for (int r = 0; r < 4; r++)
            {
                double m0 = m[4 * r], m1 = m[4 * r + 1], m2 = m[4 * r + 2], m3 = m[4 * r + 3];
                double a = m2 * 0.0, b = m1 * 0.0, c = m3 * 0.0;
                float t = (float)(m0 * 0.0);
                o[4 * r] = (float)((double)s * m0 + c + b + a);
                o[4 * r + 1] = (float)((double)s * m1 + t + c + a);
                o[4 * r + 2] = (float)(t + m2 + c + b);
                o[4 * r + 3] = (float)(t + b + a + m3);
            }
            return o;
        }

        // Original: D3DDrv.dll not exported: FUN_1000c390 [HP3 0x1000c390] (the detail texture: a stage of the current pass
        // while a texture slot is free, else a pass of its own unless the material blends or is projected)
        void HandleDetail(UEMaterialNode bitmap, ref int passes, ref int stages, ref int third, Info info, bool invert)
        {
            if (stages < third + MaxTex)
            {
                SetStageTexture(passes, stages, bitmap);
                S(passes, stages, SColorArg1) = 2; S(passes, stages, SColorArg2) = 1; S(passes, stages, SAlphaArg1) = 1;
                S(passes, stages, SColorOp) = C.Modulate2XOp; S(passes, stages, SAlphaOp) = 2;
                S(passes, stages, SMipBias) = C.DetailTexMipBias;
                ApplyTexModifier(passes, stages, info);
                stages++;
                return;
            }
            if ((info.ModifyFramebufferBlending && info.FrameBufferBlending != 0) || invert) return;
            H(passes, HStagesUsed) = (uint)stages;
            passes++; stages = 0;
            _p.Add(NewPass());
            H(passes, HZWrite) = 0;
            SetStageTexture(passes, stages, bitmap);
            S(passes, stages, SColorArg1) = 2; S(passes, stages, SColorOp) = 2; S(passes, stages, SAlphaOp) = 2; S(passes, stages, SAlphaArg1) = 0;
            S(passes, stages, SMipBias) = C.DetailTexMipBias;
            ApplyTexModifier(passes, stages, info);
            stages++;
            H(passes, HSrc) = 9; H(passes, HDest) = 3; H(passes, HAlphaBlending) = 1;
            H(passes, HZWrite) = 0; H(passes, HZTest) = 1; H(passes, HOverrideFog) = 1; H(passes, HFogColor) = Gray;
            H(passes, HTwoSided) = info.TwoSided ? 1u : 0;
        }

        // ---------------------------------------------------------------- HandleCombinedMaterial
        // Original: D3DDrv.dll not exported: FUN_10007f00 [HP3 0x10007f00] (FD3DRenderInterface::HandleCombinedMaterial;
        // first call of SetSimpleMaterial [HP3 0x1000ebd0])
        bool HandleCombined(UEMaterialNode material, int passes, ref int stages, ref int third, Info info, bool invert)
        {
            if (material is null) return true;
            UEMaterialNode x;
            if ((x = Check("VertexColor", material, null, false)) is not null)
            {
                if (stages >= Extra + MaxTex) return Fail("No stages left for vertex color", material);
                S(passes, stages, SAlphaArg2) = 1; S(passes, stages, SAlphaOp) = 3; S(passes, stages, SColorArg1) = 0; S(passes, stages, SColorOp) = 2;
                stages++;
                if (Extra != 0) third++;
                return true;
            }
            if ((x = Check("ConstantMaterial", material, null, false)) is not null)
            {
                uint col = GetColor(x, out UEMaterialTimeColor fade);
                if (H(passes, HTFactor) != 0 && H(passes, HTFactor) != col) return Fail("Only one ConstantMaterial may be used per material.", material);
                if (stages >= Extra + MaxTex) return Fail("No stages left for constant color", material);
                H(passes, HTFactor) = col; _p[passes].TimeColor = fade;
                S(passes, stages, SAlphaArg1) = 3; S(passes, stages, SAlphaOp) = 2; S(passes, stages, SColorArg1) = 3; S(passes, stages, SColorOp) = 2;
                if (Extra != 0) third++;
                stages++;
                return true;
            }
            if ((x = Check("BitmapMaterial", material, info, false)) is not null)
            {
                if (stages >= third + MaxTex) return Fail("No stages left for BitmapMaterial", material);
                SetStageTexture(passes, stages, x);
                S(passes, stages, SAlphaArg1) = invert ? 0x12u : 2; S(passes, stages, SAlphaOp) = 2;
                S(passes, stages, SColorArg1) = 2; S(passes, stages, SColorOp) = 2;
                ApplyTexModifier(passes, stages, info);
                stages++;
                return true;
            }
            UEMaterialNode c = Check("Combiner", material, null, false);
            if (c is null) return true;
            UEMaterialNode m1 = c.O("Material1"), m2 = c.O("Material2"), mask = c.O("Mask");
            bool invertMask = c.B("InvertMask");
            UEMaterialNode b1 = m1 is null ? null : Check("BitmapMaterial", m1, null, false);
            UEMaterialNode b2 = m2 is null ? null : Check("BitmapMaterial", m2, null, false);
            if (m1 is null) return Fail("Combiner must specify Material1", material);
            if (b1 is null && b2 is null) return Fail("Either Material1 or Material2 must be a simple bitmap material.", material);
            UEMaterialNode firstMat, bitmapMat; bool swapped;
            if (b1 is not null && b2 is null) { firstMat = m2; bitmapMat = m1; swapped = true; }
            else if (invertMask && b1 is not null && mask == m2) { bitmapMat = m1; firstMat = m2; swapped = true; }
            else { bitmapMat = m2; firstMat = m1; swapped = false; }
            if (!HandleCombined(firstMat, passes, ref stages, ref third, CloneInfo(info), mask == firstMat && invertMask)) return false;
            bool maskIsBitmapAlpha = false, maskIsConstant = false, maskIsVertex = false;
            if (mask is not null && mask != firstMat)
            {
                UEMaterialNode mb;
                if (mask == bitmapMat)
                {
                    if (invertMask)
                    {
                        if (stages >= third + MaxTex)
                            return Fail(swapped ? "No stages left for inverted Mask which is the same as Material1" : "No stages left for inverted Mask which is the same as Material2", material);
                        Info i2 = CloneInfo(info);
                        mb = Check("BitmapMaterial", mask, i2, false);
                        SetStageTexture(passes, stages, mb);
                        ApplyTexModifier(passes, stages, i2);
                        S(passes, stages, SAlphaArg1) = 0x12; S(passes, stages, SAlphaOp) = 2; S(passes, stages, SColorArg1) = 1; S(passes, stages, SColorOp) = 2;
                        stages++;
                        S(passes, stages, SAlphaArg1) = invert ? 0x11u : 1; S(passes, stages, SAlphaOp) = 2;
                    }
                    else
                    {
                        S(passes, stages, SAlphaArg1) = invert ? 0x12u : 2; S(passes, stages, SAlphaOp) = 2;
                        maskIsBitmapAlpha = true;
                    }
                }
                else if (Check("BitmapMaterial", mask, null, false) is not null)
                {
                    if (stages >= third + MaxTex) return Fail("No stages left for Mask bitmap", material);
                    Info i2 = CloneInfo(info);
                    mb = Check("BitmapMaterial", mask, i2, false);
                    SetStageTexture(passes, stages, mb);
                    ApplyTexModifier(passes, stages, i2);
                    S(passes, stages, SAlphaArg1) = (invertMask ? 0x10u : 0) | 2; S(passes, stages, SAlphaOp) = 2;
                    S(passes, stages, SColorArg2) = 1; S(passes, stages, SColorOp) = 3;
                    stages++;
                    S(passes, stages, SAlphaArg1) = invert ? 0x11u : 1; S(passes, stages, SAlphaOp) = 2;
                }
                else if (Check("VertexColor", mask, null, false) is not null)
                {
                    S(passes, stages, SAlphaArg1) = 0; S(passes, stages, SAlphaOp) = 2; maskIsVertex = true;
                }
                else if ((mb = Check("ConstantMaterial", mask, null, false)) is not null)
                {
                    uint col = GetColor(mb, out UEMaterialTimeColor fade);
                    if (H(passes, HTFactor) != 0 && H(passes, HTFactor) != col) return Fail("Only one ConstantMaterial may be used per material.", material);
                    H(passes, HTFactor) = col; _p[passes].TimeColor = fade;
                    S(passes, stages, SAlphaArg1) = 3; S(passes, stages, SAlphaOp) = 2; maskIsConstant = true;
                }
                else return Fail("Combiner Mask must be a bitmap material, a vertex color, a constant color, Material1 or Material2.", material);
            }
            if (stages >= third + MaxTex) return Fail(swapped ? "No stages left for Bitmap Material1" : "No stages left for Bitmap Material2", material);
            Info i3 = CloneInfo(info);
            UEMaterialNode bm = Check("BitmapMaterial", bitmapMat, i3, false);
            SetStageTexture(passes, stages, bm);
            ApplyTexModifier(passes, stages, i3);
            switch (c.U("CombineOperation"))
            {
                case 0: S(passes, stages, SColorArg1) = 2; S(passes, stages, SColorArg2) = 1; S(passes, stages, SColorOp) = swapped ? 2u : 3; break;
                case 1: S(passes, stages, SColorArg1) = 2; S(passes, stages, SColorArg2) = 1; S(passes, stages, SColorOp) = swapped ? 3u : 2; break;
                case 2: S(passes, stages, SColorArg1) = 2; S(passes, stages, SColorArg2) = 1; S(passes, stages, SColorOp) = c.B("Modulate4X") ? 6 : c.B("Modulate2X") ? C.Modulate2XOp : 4; break;
                case 3: S(passes, stages, SColorArg1) = 2; S(passes, stages, SColorArg2) = 1; S(passes, stages, SColorOp) = 7; break;
                case 4: S(passes, stages, SColorArg1) = swapped ? 1u : 2; S(passes, stages, SColorArg2) = swapped ? 2u : 1; S(passes, stages, SColorOp) = 0xa; break;
                case 5: S(passes, stages, SColorArg1) = swapped ? 1u : 2; S(passes, stages, SColorArg2) = swapped ? 2u : 1; S(passes, stages, SColorOp) = maskIsBitmapAlpha ? 0xdu : maskIsConstant ? 0xeu : maskIsVertex ? 0xcu : 0x10; break;
                case 6: S(passes, stages, SColorArg1) = swapped ? 1u : 2; S(passes, stages, SColorArg2) = swapped ? 2u : 1; S(passes, stages, SColorOp) = (C.TextureOpCaps & 0x20000) != 0 ? 0x12u : 7; break;
            }
            uint ao = c.U("AlphaOperation");
            if (ao is >= 1 and <= 4)
            {
                if (mask is not null && mask != m1 && mask != m2)
                    return Fail("Combiner Mask must be Material1, or Material2 or None when using Alpha Operation "
                        + (ao == 1 ? "AO_Multiply." : ao == 2 ? "AO_Add." : ao == 3 ? "AO_Use_Alpha_From_Material1." : "AO_Use_Alpha_From_Material2."), material);
                if (ao == 1) { S(passes, stages, SAlphaArg1) = 2; S(passes, stages, SAlphaArg2) = 1; S(passes, stages, SAlphaOp) = 4; }
                else if (ao == 2) { S(passes, stages, SAlphaArg1) = 2; S(passes, stages, SAlphaArg2) = 1; S(passes, stages, SAlphaOp) = 7; }
                else if (ao == 3) { S(passes, stages, SAlphaArg1) = 2; S(passes, stages, SAlphaArg2) = 1; S(passes, stages, SAlphaOp) = swapped ? 2u : 3; }
                else { S(passes, stages, SAlphaArg1) = 2; S(passes, stages, SAlphaArg2) = 1; S(passes, stages, SAlphaOp) = swapped ? 3u : 2; }
                if (invert)
                {
                    stages++;
                    S(passes, stages, SColorArg1) = 1; S(passes, stages, SColorOp) = 2; S(passes, stages, SAlphaArg1) = 0x11; S(passes, stages, SAlphaOp) = 2;
                }
            }
            stages++;
            return true;
        }

        // ---------------------------------------------------------------- SetSimpleMaterial
        // Original: D3DDrv.dll not exported: FUN_1000ebd0 [HP3 0x1000ebd0] (FD3DRenderInterface::SetSimpleMaterial; called
        // by the SetMaterial loop for Combiner, ConstantMaterial and BitmapMaterial [HP3 0x1001e6df])
        bool SetSimpleMaterial(UEMaterialNode material, Info info)
        {
            UEMaterialNode detail = null; float detailScale = 8f;
            if (!info.ModifyFramebufferBlending)
            {
                UEMaterialNode tex = material;
                if (tex.IsA("Texture"))
                {
                    if (tex.B("bMasked"))
                    {
                        info.ModifyFramebufferBlending = true;
                        info.FrameBufferBlending = info.ModifyColor && info.AlphaBlend ? 2 : 0;
                        info.ZWrite = info.ZTest = info.AlphaTest = true; info.AlphaRef = 0x7f;
                    }
                    else if (tex.B("bAlphaTexture"))
                    {
                        info.ModifyFramebufferBlending = true; info.FrameBufferBlending = 2;
                        info.ZWrite = info.ZTest = info.AlphaTest = true; info.AlphaRef = 0;
                    }
                    if (!info.ModifyColor) info.TwoSided = tex.B("bTwoSided");
                    detail = tex.O("Detail"); detailScale = tex.F("DetailScale");
                }
            }
            int passes = 0, stages = 0, third = 0;
            if (!HandleCombined(material, passes, ref stages, ref third, CloneInfo(info), false)) return false;
            if (C.UseStaticLighting || C.UseDynamicLighting) DiffuseLitStage(passes, 0);
            if (C.Lightmap)
            {
                if (stages < MaxTex) { LightmapStage(passes, stages); stages++; }
                else
                {
                    H(passes, HStagesUsed) = (uint)stages; passes++; stages = 0;
                    _p.Add(NewPass());
                    H(passes, HZWrite) = 0;
                    LightingPassStage(passes, 0, C.UseStaticLighting);
                    stages++;
                    H(passes, HSrc) = 9; H(passes, HDest) = 3; H(passes, HFogColor) = Gray; H(passes, HOverrideFog) = 1;
                    H(passes, HTwoSided) = info.TwoSided ? 1u : 0; H(passes, HAlphaBlending) = 1;
                }
            }
            if (info.ModifyFramebufferBlending) ApplyFinalBlend(info);
            if (info.ModifyColor)
            {
                if (stages >= Extra + MaxTex) return Fail("No stages left for constant color modifier.", material);
                if (info.AlphaBlend && H(passes, HSrc) == 2 && H(passes, HDest) == 1) { H(passes, HSrc) = 5; H(passes, HDest) = 6; }
                ColorModifierStage(passes, stages);
                H(passes, HTFactor) = info.TFactorColor;
                H(passes, HAlphaBlending) |= info.AlphaBlend ? 1u : 0; H(passes, HTwoSided) |= info.TwoSided ? 1u : 0;
                stages++;
                if (Extra != 0) third++;
            }
            if (C.DetailTextures && C.DetailEnable && detail is not null)
            {
                Info i2 = CloneInfo(info);
                ScaleDetail(i2, detailScale);
                UEMaterialNode b = Check("BitmapMaterial", detail, i2, false);
                if (b is not null) HandleDetail(b, ref passes, ref stages, ref third, i2, false);
            }
            H(passes, HStagesUsed) = (uint)stages;
            NumPasses = passes + 1;
            return true;
        }

        // ---------------------------------------------------------------- SetShaderMaterial
        void NewLightingPass(ref int passes, ref int stages, UEMaterialNode shader, bool lighting)
        {
            H(passes, HStagesUsed) = (uint)stages; passes++; stages = 0;
            _p.Add(NewPass());
            H(passes, HZWrite) = 0;
            LightingPassStage(passes, 0, lighting);
            stages = 1;
            if (lighting && !C.Lightmap && !shader.B("ModulateStaticLighting2X")) { H(passes, HSrc) = 9; H(passes, HDest) = 1; }
            else { H(passes, HSrc) = 9; H(passes, HDest) = 3; H(passes, HFogColor) = Gray; H(passes, HOverrideFog) = 1; }
            H(passes, HTwoSided) = shader.B("TwoSided") ? 1u : 0; H(passes, HAlphaBlending) = 1;
        }

        void NewPassAfter(ref int passes, ref int stages, UEMaterialNode shader)
        {
            H(passes, HStagesUsed) = (uint)stages; passes++; stages = 0;
            _p.Add(NewPass());
            H(passes, HZWrite) = 0; H(passes, HTwoSided) = shader.B("TwoSided") ? 1u : 0;
        }

        // Original: D3DDrv.dll not exported: FUN_1000c680 [HP3 0x1000c680] (FD3DRenderInterface::SetShaderMaterial; called
        // by the SetMaterial loop [HP3 0x1001e696])
        bool SetShaderMaterial(UEMaterialNode shader, Info info)
        {
            UEMaterialNode diffuse = shader.O("Diffuse");
            bool useLightmap = C.Lightmap, useLighting = C.UseStaticLighting || C.UseDynamicLighting, selfIllumOnly = false;
            UEMaterialNode selfIllum = shader.O("SelfIllumination"), selfIllumMask = shader.O("SelfIlluminationMask");
            if (selfIllum is not null && selfIllumMask is null) { diffuse = selfIllum; selfIllumOnly = true; useLighting = useLightmap = false; }
            UEMaterialNode opacity = shader.O("Opacity");
            bool infoForOpacity = true;
            if (info.ModifyOpacity) { opacity = info.Opacity; infoForOpacity = !info.OverrideTexModifier; }
            if (C.NoCubeHardware) { shader.R.Remove("Specular"); shader.R.Remove("SpecularityMask"); }
            UEMaterialNode specular = shader.O("Specular"), specMask = shader.O("SpecularityMask");
            bool mod2x = shader.B("ModulateStaticLighting2X");
            int passes = 0, stages = 0, third = 0;
            bool singlePassSelfIllum = false;
            if (!HandleCombined(diffuse, passes, ref stages, ref third, CloneInfo(info), false)) return false;
            if (opacity is null)
            {
                if (stages == 1)
                {
                    if (useLighting) DiffuseLitStage(passes, 0);
                    if (useLightmap) { LightmapStage(passes, stages); stages++; }
                }
                else if (stages < MaxTex)
                {
                    if (useLightmap && useLighting) NewLightingPass(ref passes, ref stages, shader, useLighting);
                    else if (useLightmap) { LightmapStage(passes, stages); stages++; }
                    else if (useLighting && stages > 0) { VertexLightStage(passes, stages); stages++; }
                }
                else if (useLighting || useLightmap) NewLightingPass(ref passes, ref stages, shader, useLighting);

                if (!selfIllumOnly && selfIllum is not null)
                {
                    Info ia = CloneInfo(info), ib = CloneInfo(info);
                    UEMaterialNode si = Check("BitmapMaterial", selfIllum, ia, false);
                    UEMaterialNode sim = selfIllumMask is null ? null : Check("BitmapMaterial", selfIllumMask, ib, false);
                    if (passes == 0 && stages < MaxTex - 1 && si is not null && sim is not null)
                    {
                        MaskStage(passes, stages, sim, ib); stages++;
                        // Original: D3DDrv.dll not exported: FUN_10004e10 [HP3 0x10004e10] (self-illumination blended by the mask alpha)
                        SetStageTexture(passes, stages, si);
                        S(passes, stages, SAlphaArg1) = 1; S(passes, stages, SAlphaOp) = 2;
                        S(passes, stages, SColorArg1) = 2; S(passes, stages, SColorArg2) = 1; S(passes, stages, SColorOp) = 0x10;
                        ApplyTexModifier(passes, stages, ia); stages++;
                        singlePassSelfIllum = true;
                    }
                    else
                    {
                        NewPassAfter(ref passes, ref stages, shader);
                        if (!HandleCombined(selfIllum, passes, ref stages, ref third, CloneInfo(info), false)) return false;
                        if (selfIllumMask != selfIllum)
                        {
                            if (sim is null) return Fail("SelfIllimunationMask must be a simple bitmap", shader);
                            if (stages >= MaxTex) return Fail($"No room for SelfIllimunationMask in multipass SelfIllumination (StagesUsed was {stages})", shader);
                            MaskStage(passes, stages, sim, ib); stages++;
                        }
                        H(passes, HSrc) = 5; H(passes, HDest) = 6; H(passes, HAlphaBlending) = 1;
                    }
                }
                Detail(ref passes, ref stages, ref third);
                if (specular is not null)
                {
                    Info ib = CloneInfo(info), ia = CloneInfo(info);
                    UEMaterialNode specB = Check("BitmapMaterial", specular, ib, false);
                    UEMaterialNode maskB = specMask is null ? null : Check("BitmapMaterial", specMask, ia, false);
                    UEMaterialNode maskC = specMask is null ? null : Check("ConstantMaterial", specMask, ia, false);
                    bool oneStage = passes == 0 && stages < MaxTex && specB is not null
                        && (specMask is null || (specMask == shader.O("Diffuse") && !singlePassSelfIllum) || maskC is not null);
                    if (oneStage)
                    {
                        if (maskC is not null) { uint a = GetColor(maskC, out UEMaterialTimeColor fade) >> 24; H(passes, HTFactor) = a * 0x01010101; _p[passes].TimeColor = fade?.Alpha(); }
                        SpecularStage(passes, stages, specB, specMask is not null, maskC is not null);
                        ApplyTexModifier(passes, stages, ib); stages++;
                    }
                    else if (passes == 0 && stages < MaxTex - 1 && specB is not null && maskB is not null)
                    {
                        MaskStage(passes, stages, maskB, ia); stages++;
                        SpecularStage(passes, stages, specB, true, false);
                        ApplyTexModifier(passes, stages, ib); stages++;
                    }
                    else if (!SpecularPass(ref passes, ref stages, ref third, maskB, maskC, ia)) return false;
                }
            }
            else
            {
                if (useLighting)
                {
                    if (stages == 1) DiffuseLitStage(passes, 0);
                    else
                    {
                        if (stages >= Extra + MaxTex) return Fail("No stages left for vertex lighting stage", shader);
                        VertexLightStage(passes, stages); stages++;
                        if (Extra != 0) third++;
                    }
                }
                if (useLightmap)
                {
                    if (stages >= third + MaxTex) return Fail("No stages left for lightmap", shader);
                    LightmapStage(passes, stages); stages++;
                }
                if (opacity != diffuse)
                {
                    Info ia = infoForOpacity ? CloneInfo(info) : NewInfo();
                    UEMaterialNode o;
                    if ((o = Check("BitmapMaterial", opacity, ia, false)) is not null)
                    {
                        if (stages >= third + MaxTex) return Fail("No stages left for opacity bitmap", shader);
                        MaskStage(passes, stages, o, ia); stages++;
                    }
                    else if ((o = Check("ConstantMaterial", opacity, ia, false)) is not null)
                    {
                        if (stages >= Extra + MaxTex) return Fail("No stages left for constant opacity", shader);
                        uint col = GetColor(o, out UEMaterialTimeColor fade);
                        if (H(passes, HTFactor) != 0 && H(passes, HTFactor) != col) return Fail("Only one ConstantMaterial may be used per material.", shader);
                        H(passes, HTFactor) = col; _p[passes].TimeColor = fade;
                        S(passes, stages, SAlphaArg1) = 3; S(passes, stages, SAlphaOp) = 2; S(passes, stages, SColorArg1) = 1; S(passes, stages, SColorOp) = 2;
                        stages++;
                    }
                    else if (Check("VertexColor", opacity, ia, false) is not null)
                    {
                        if (stages >= Extra + MaxTex) return Fail("No stages left for vertex opacity", shader);
                        // Original: D3DDrv.dll not exported: FUN_10004dd0 [HP3 0x10004dd0]
                        S(passes, stages, SAlphaArg1) = 0; S(passes, stages, SAlphaOp) = 2; S(passes, stages, SColorArg2) = 1; S(passes, stages, SColorOp) = 3;
                        stages++;
                    }
                    else return Fail("Cannot handle complex opacity which is not the same as diffuse material", opacity);
                }
                if (!selfIllumOnly && selfIllum is not null)
                {
                    NewPassAfter(ref passes, ref stages, shader);
                    Info ib = infoForOpacity ? CloneInfo(info) : NewInfo();
                    UEMaterialNode o2 = Check("BitmapMaterial", opacity, ib, false);
                    if (o2 is null) return Fail("Opacity must be a simple bitmap when using SelfIllumination", opacity);
                    Info ia = CloneInfo(info);
                    UEMaterialNode sim = Check("BitmapMaterial", selfIllumMask, ia, false);
                    if (!HandleCombined(selfIllum, passes, ref stages, ref third, CloneInfo(info), false)) return false;
                    if (sim is null) return Fail("SelfIllimunationMask must be a simple bitmap", shader);
                    if (stages >= MaxTex - 1) return Fail($"No room for SelfIllimunationMask in multipass SelfIllumination (StagesUsed was {stages})", shader);
                    MaskStage(passes, stages, sim, ia); stages++;
                    SetStageTexture(passes, stages, o2);
                    S(passes, stages, SAlphaArg1) = 2; S(passes, stages, SAlphaArg2) = 1; S(passes, stages, SAlphaOp) = 4;
                    S(passes, stages, SColorArg2) = 1; S(passes, stages, SColorOp) = 3;
                    ApplyTexModifier(passes, stages, ib); stages++;
                    H(passes, HSrc) = 5; H(passes, HDest) = 6; H(passes, HAlphaBlending) = 1;
                }
                if (specular is not null)
                {
                    Info ia = CloneInfo(info);
                    UEMaterialNode maskB = specMask is null ? null : Check("BitmapMaterial", specMask, ia, false);
                    UEMaterialNode maskC = specMask is null ? null : Check("ConstantMaterial", specMask, ia, false);
                    if (!SpecularPass(ref passes, ref stages, ref third, maskB, maskC, ia)) return false;
                }
            }
            if (info.ModifyFramebufferBlending) ApplyFinalBlend(info);
            else
            {
                switch (shader.U("OutputBlending"))
                {
                    case 0:
                        if (opacity is not null) { Out(5, 6, 1, 0); H(0, HAlphaTest) = 1; }
                        else { Out(2, 1, 0, 1); H(0, HAlphaTest) = 0; }
                        break;
                    case 1: Out(2, 1, 0, 1); H(0, HAlphaTest) = 1; H(0, HAlphaRef) = 0x7f; break;
                    case 2: Out(9, 3, 1, 0); H(0, HOverrideFog) = 1; H(0, HFogColor) = Gray; break;
                    case 3: Out(2, 2, 1, 0); H(0, HOverrideFog) = 1; H(0, HFogColor) = 0; break;
                    case 4: Out(1, 2, 1, 0); break;
                    case 5: Out(2, 4, 1, 0); H(0, HOverrideFog) = 1; H(0, HFogColor) = 0; break;
                    case 6: Out(1, 4, 1, 0); H(0, HOverrideFog) = 1; H(0, HFogColor) = 0; break;
                }
                H(0, HTwoSided) = shader.B("TwoSided") ? 1u : 0;
            }
            H(0, HFillMode) = shader.B("Wireframe") ? 0u : 2;
            if (info.ModifyColor)
            {
                if (info.AlphaBlend && H(0, HSrc) == 2 && H(0, HDest) == 1) { H(0, HSrc) = 5; H(0, HDest) = 6; }
                // pass 0 at the CURRENT pass's stage counter, and no stage-limit check [HP3 0x1000e33d..0x1000e3a7]
                ColorModifierStage(0, stages);
                H(0, HTFactor) = info.TFactorColor;
                H(0, HAlphaBlending) |= info.AlphaBlend ? 1u : 0; H(0, HTwoSided) |= info.TwoSided ? 1u : 0;
                stages++;
            }
            H(passes, HStagesUsed) = (uint)stages;
            NumPasses = passes + 1;
            return true;

            void Out(uint src, uint dest, uint blend, uint zwrite) { H(0, HSrc) = src; H(0, HDest) = dest; H(0, HAlphaBlending) = blend; H(0, HZWrite) = zwrite; }

            void Detail(ref int ps, ref int st, ref int th)
            {
                UEMaterialNode detail; float scale;
                if (!(C.DetailTextures && C.DetailEnable)) return;
                detail = shader.O("Detail"); scale = shader.F("DetailScale");
                if (detail is null)
                {
                    UEMaterialNode t = diffuse is null ? null : Check("Texture", diffuse, null, false);
                    if (t is null) return;
                    detail = t.O("Detail"); scale = t.F("DetailScale");
                    if (detail is null) return;
                }
                Info i2 = CloneInfo(info);
                ScaleDetail(i2, scale);
                UEMaterialNode b = Check("BitmapMaterial", detail, i2, false);
                if (b is not null) HandleDetail(b, ref ps, ref st, ref th, i2, false);
            }

            bool SpecularPass(ref int ps, ref int st, ref int th, UEMaterialNode maskB, UEMaterialNode maskC, Info maskInfo)
            {
                NewPassAfter(ref ps, ref st, shader);
                if (!HandleCombined(specular, ps, ref st, ref th, CloneInfo(info), false)) return false;
                if (specMask is not null)
                {
                    if (maskC is not null) return Fail("TODO: constant SpecularityMask with multipass specular", shader);
                    if (maskB is null) return Fail("SpecularityMask must be a simple bitmap", shader);
                    if (st >= MaxTex) return Fail($"No room for SpecularityMask in multipass specular (StagesUsed was {st})", shader);
                    MaskStage(ps, st, maskB, maskInfo); st++;
                }
                H(ps, HSrc) = specMask is not null ? 5u : 2; H(ps, HDest) = 2; H(ps, HAlphaBlending) = 1; H(ps, HOverrideFog) = 1; H(ps, HFogColor) = 0;
                return true;
            }
        }

        // ---------------------------------------------------------------- SetParticleMaterial
        // Original: D3DDrv.dll not exported: FUN_10005b70 [HP3 0x10005b70] (FD3DRenderInterface::SetParticleMaterial; called
        // by the SetMaterial loop [HP3 0x1001e7c1] with the FD3DModifierInfo by value, which the body never reads).
        // The projector stages [HP3 0x10006230..0x1000647e]: NumProjectors (AEmitter::CheckForProjectors) clamped to the limit.
        bool SetParticleMaterial(UEMaterialNode pm)
        {
            int projectors = pm.B("AcceptsProjectors") ? (int)pm.U("NumProjectors") : 0;
            if (pm.B("BlendBetweenSubdivisions") && projectors != 0 && MaxTex == 2) pm.V["BlendBetweenSubdivisions"] = 0;
            bool brighten = false;   // [ebp-0x1c]: set by the modulate case only
            switch (pm.U("ParticleBlending"))
            {
                case 0: H(0, HSrc) = 2; H(0, HDest) = 1; H(0, HAlphaBlending) = 0; break;
                case 1: H(0, HSrc) = 5; H(0, HDest) = 6; H(0, HAlphaBlending) = 1; break;
                case 2: Blend(9, 3, Gray); brighten = true; break;
                case 3: Blend(2, 2, 0); break;
                case 4: Blend(2, 6, 0); break;
                case 5: Blend(1, 4, 0); break;
                case 6: Blend(2, 4, 0); break;
            }
            // the stage texture as SetStageTexture [HP3 0x10004790] sets it, but AddressW is written for no bitmap too
            UEMaterialNode bitmap = pm.O("BitmapMaterial");
            SetStageTexture(0, 0, bitmap); S(0, 0, SAddressW) = C.CubeAddress;
            S(0, 0, SColorArg1) = 2; S(0, 0, SAlphaArg1) = 2;
            int stages, limit;
            if (!pm.B("BlendBetweenSubdivisions"))
            {
                S(0, 0, SColorArg2) = S(0, 0, SAlphaArg2) = pm.B("UseTFactor") ? 3u : 0;
                S(0, 0, SColorOp) = S(0, 0, SAlphaOp) = brighten ? 0xcu : 4;
                stages = 1; limit = MaxTex - 1;
            }
            else
            {
                S(0, 0, SColorOp) = S(0, 0, SAlphaOp) = 2;
                S(0, 1, SColorArg1) = 2; S(0, 1, SColorArg2) = 1; S(0, 1, SAlphaArg1) = 2; S(0, 1, SAlphaArg2) = 1;
                S(0, 1, SColorOp) = S(0, 1, SAlphaOp) = 0xc;
                S(0, 2, SColorArg1) = 0; S(0, 2, SColorArg2) = 1; S(0, 2, SColorOp) = 4; S(0, 2, SAlphaArg2) = 1; S(0, 2, SAlphaOp) = 3;
                SetStageTexture(0, 1, bitmap); S(0, 1, SAddressW) = C.CubeAddress;
                S(0, 1, STexCoordIndex) = 1;
                stages = 3; limit = (int)Math.Min((uint)(MaxTex - 2), (uint)(C.MaxTextureBlendStages - 3));   // unsigned [HP3 0x10006213]
            }
            int count = projectors < 0 ? 0 : projectors < limit ? projectors : limit;
            // per projector entry i (Projectors +0x6c + 0x4c i) the stage after the last: its BitmapMaterial's Get / render interface
            // as the texture (none: 0), and that bitmap's UClampMode / VClampMode into STAGE 1's AddressU / AddressV (the absolute
            // +0xc0 / +0xc4 of the pass, not the projector's stage) [0x1000624c..0x100062f2]; ColorArg1 / AlphaArg1 2, ColorArg2 /
            // AlphaArg2 1, AlphaOp 3 (SELECTARG2); ColorOp by BlendMode (+0xb4): 2 -> 0xd, 3 -> the Modulate2X op, else 4
            // [0x1000636e..0x100063ac]; the matrix D3DXMatrixInverse(Camera +0x78) * Matrix (+0x70), UseTransform 1, TexCoordIndex
            // 0x20000 (camera-space position), TTFF 3, | 0x100 when Projected (+0xb0) [0x100063b4..0x10006466].
            for (int i = 0; i < count; i++, stages++)
            {
                string e = $"Projectors[{i}].";
                UEMaterialNode bm = pm.O(e + "BitmapMaterial");
                S(0, stages, 0) = 0; _p[0].Tex[stages] = null;
                if (bm is not null)
                {
                    UEMaterialNode t = StageGet(bm);
                    _p[0].Tex[stages] = t.RenderInterface ?? t;
                    uint u = bm.U("UClampMode"), v = bm.U("VClampMode");
                    if (u == 0) S(0, 1, SAddressU) = 1; else if (u == 1) S(0, 1, SAddressU) = 3;
                    if (v == 0) S(0, 1, SAddressV) = 1; else if (v == 1) S(0, 1, SAddressV) = 3;
                }
                S(0, stages, SColorArg1) = 2; S(0, stages, SAlphaArg1) = 2; S(0, stages, SColorArg2) = 1; S(0, stages, SAlphaArg2) = 1;
                S(0, stages, SAlphaOp) = 3;
                uint mode = pm.U(e + "BlendMode");
                S(0, stages, SColorOp) = mode == 2 ? 0xdu : mode == 3 ? C.Modulate2XOp : 4u;
                var cam = T16();
                for (int k = 0; k < 16; k++) cam[k] = BitConverter.UInt32BitsToSingle(C.Camera[k]);
                float[] m = D3DXMultiply(D3DXInverse(cam), LoadMatrix(pm, e + "Matrix"));
                for (int k = 0; k < 16; k++) S(0, stages, SMatrix + k) = BitConverter.SingleToUInt32Bits(m[k]);
                S(0, stages, SUseTransform) = 1; S(0, stages, STexCoordIndex) = 0x20000; S(0, stages, STTFF) = 3;
                _p[0].CameraStage[stages] = 1;
                if (pm.U(e + "Projected") != 0) S(0, stages, STTFF) |= 0x100;
            }
            H(0, HZWrite) = pm.U("ZWrite"); H(0, HZTest) = pm.U("ZTest"); H(0, HTwoSided) = pm.U("RenderTwoSided");
            H(0, HAlphaTest) = pm.U("AlphaTest"); H(0, HAlphaRef) = pm.U("AlphaRef") & 0xff;   // a byte store [HP3 0x100064dd]
            H(0, HFillMode) = pm.B("Wireframe") ? 0u : 2;
            H(0, HStagesUsed) = (uint)stages;
            NumPasses = 1;
            return true;
            void Blend(uint src, uint dest, uint fog)
            {
                H(0, HSrc) = src; H(0, HDest) = dest; H(0, HAlphaBlending) = 1; H(0, HOverrideFog) = 1; H(0, HFogColor) = fog;
            }
        }

        // ---------------------------------------------------------------- SetProjectorMaterial
        // Original: D3DDrv.dll not exported: FUN_1000a420 [HP3 0x1000a420] (FD3DRenderInterface::SetProjectorMaterial: the
        // unwind text [HP3 0x1000bbaa]; called through 0x1000150f by the SetMaterial loop [HP3 0x1001e80b] with the
        // FD3DModifierInfo by value when CheckMaterial<UProjectorMaterial> [HP3 0x1001d680] answers).
        // One pass, its stages after whatever HandleCombinedMaterial puts first. A Shader BaseMaterial stands for its
        // Diffuse (and its Opacity); a masked / alpha Texture is its own opacity.
        //   bStaticProjector: the projected texture on the second UV set as a projective coordinate (TexCoordSource 0,
        //     three components), the base material on UV set 1, then the base opacity and a texture-less attenuation stage.
        //   otherwise: camera-space position through inverse(Camera) * Matrix, the gradient through
        //     inverse(Camera) * GradientMatrix, the base opacity, and the directional attenuation cube (camera-space
        //     normal through the normalized axes of inverse(Camera) * Matrix) unless bProjectOnBackfaces.
        bool SetProjectorMaterial(UEMaterialNode pm, Info info)
        {
            int stages = 0, third = 0;
            const int pass = 0;
            uint bmb = pm.U("BaseMaterialBlending") & 0xff, fbb = pm.U("FrameBufferBlending") & 0xff;
            UEMaterialNode baseM = pm.O("BaseMaterial"), opacity = null;
            UEMaterialNode shader = baseM is not null && baseM.IsA("Shader") ? baseM : null;
            UEMaterialNode texture = baseM is not null && baseM.IsA("Texture") ? baseM : null;
            if (texture is not null && (texture.B("bMasked") || texture.B("bAlphaTexture"))) opacity = texture;
            else if (shader is not null)
            {
                baseM = shader.O("Diffuse"); opacity = shader.O("Opacity");
                H(0, HTwoSided) = shader.B("TwoSided") ? 1u : 0;
            }
            void Ops(uint cop, uint carg1, uint carg2, uint aop, uint aarg1, uint aarg2)
            {
                S(pass, stages, SColorOp) = cop; S(pass, stages, SColorArg1) = carg1; S(pass, stages, SColorArg2) = carg2;
                S(pass, stages, SAlphaOp) = aop; S(pass, stages, SAlphaArg1) = aarg1; S(pass, stages, SAlphaArg2) = aarg2;
            }
            // the template's ColorArg1 / ColorArg2 / AlphaArg1 / AlphaArg2 where a case leaves one unwritten
            uint Arg(int f) => S(pass, stages, f);
            // FrameBufferBlending decides how a stage after the projected texture folds in (the opacity and attenuation
            // stages; 2 = alpha-blended pass, 3 = modulated pass, else the brighten pass over Gray).
            void OpacityOps()
            {
                if (fbb == 2) Ops(3, Arg(SColorArg1), 1, 4, 2, 1);
                else if (fbb == 3) Ops(4, 0x22, 1, 3, Arg(SAlphaArg1), 1);
                else { Ops(0xd, 1, 3, 2, 1, Arg(SAlphaArg2)); H(0, HTFactor) = Gray; }
            }
            int Free() => third + MaxTex;
            if (pm.B("bStaticProjector"))
            {
                var pi = NewInfo();
                UEMaterialNode proj = Check("BitmapMaterial", pm.O("Projected"), pi, false);
                if (proj is not null)
                {
                    if (bmb != 0 && baseM is not null)
                    {
                        Info ib = CloneInfo(info); ib.ModifyTextureTransforms = true; ib.TexCoordSource = 1;
                        if (!HandleCombined(baseM, pass, ref stages, ref third, ib, false)) return false;
                    }
                    if (stages >= Free()) return Fail("No stages left for projected texture", pm);
                    SetStageTexture(pass, stages, proj);
                    pi.ModifyTextureTransforms = true; pi.TexCoordCount = 1; pi.TexCoordProjected = true; pi.TexCoordSource = 0;
                    ApplyTexModifier(pass, stages, pi);
                    if (bmb == 1) Ops(5, 2, 1, 2, 2, Arg(SAlphaArg2));
                    else if (bmb == 2) Ops(0xd, 2, 1, 2, 2, Arg(SAlphaArg2));
                    else if (fbb == 2) Ops(3, Arg(SColorArg1), 2, 4, 0, 2);
                    else if (fbb == 3) Ops(4, 0x20, 2, 3, Arg(SAlphaArg1), 2);
                    else { Ops(0xc, 2, 3, 2, 2, Arg(SAlphaArg2)); H(0, HTFactor) = Gray; }
                    stages++;
                }
                else
                {
                    pi.ModifyTextureTransforms = true; pi.TexCoordCount = 1; pi.TexCoordProjected = true; pi.TexCoordSource = 0;
                    if (!HandleCombined(pm.O("Projected"), pass, ref stages, ref third, pi, false)) return false;
                    if (bmb != 0 && baseM is not null)
                    {
                        Info ib = CloneInfo(info);
                        UEMaterialNode b = Check("BitmapMaterial", baseM, ib, false);
                        if (b is null) return Fail("Either projected texture or base material must be simple.", pm);
                        if (stages >= Free()) return Fail("No stages left for base material", baseM);
                        SetStageTexture(pass, stages, b);
                        ApplyTexModifier(pass, stages, ib);
                        S(pass, stages, STexCoordIndex) = 1;
                        if (bmb == 1 || bmb == 2) { uint op = bmb == 1 ? 5u : 0xd; Ops(op, 2, 1, op, 2, 1); }
                        else Ops(2, 2, Arg(SColorArg2), 2, 2, Arg(SAlphaArg2));
                        stages++;
                    }
                }
                if (opacity is not null)
                {
                    if (stages >= Free()) return Fail("No stages left for base opacity", pm);
                    Info ib = CloneInfo(info);
                    UEMaterialNode o = Check("BitmapMaterial", opacity, null, false);
                    if (o is null) return Fail("Base opacity isn't bitmap", opacity);
                    SetStageTexture(pass, stages, o);
                    ApplyTexModifier(pass, stages, ib);
                    S(pass, stages, STexCoordIndex) = 1;
                    OpacityOps();
                    stages++;
                }
                // the attenuation stage has no texture [HP3 0x1000acb5]; device +0x4118 skips it
                if (!C.NvidiaTwoTextures && (bmb != 0 || proj is null) && (pm.B("bGradient") || !pm.B("bProjectOnBackfaces")))
                {
                    if (stages >= C.MaxTextureBlendStages) return Fail("No stages left for attenuation", pm);
                    if (fbb == 2) Ops(3, Arg(SColorArg1), 1, 4, 0, 1);
                    else if (fbb == 3) Ops(4, 0x20, 1, 3, Arg(SAlphaArg1), 1);
                    else { Ops(0xc, 1, 3, 2, 1, Arg(SAlphaArg2)); H(0, HTFactor) = Gray; }
                    stages++;
                    if (C.MaxTextureBlendStages > MaxTex) third++;
                }
            }
            else
            {
                // D3DXMatrixInverse(Camera) [0x1000ae8c], then D3DXMatrixMultiply(inverse, Matrix) [0x1000aea6]
                var cam = T16();
                for (int i = 0; i < 16; i++) cam[i] = BitConverter.UInt32BitsToSingle(C.Camera[i]);
                float[] inv = D3DXInverse(cam);
                float[] toProj = D3DXMultiply(inv, LoadMatrix(pm, "Matrix"));
                var pi = NewInfo();
                UEMaterialNode proj = Check("BitmapMaterial", pm.O("Projected"), pi, false);
                if (proj is not null)
                {
                    if (bmb != 0 && baseM is not null && !HandleCombined(baseM, pass, ref stages, ref third, CloneInfo(info), false)) return false;
                    if (stages >= Free()) return Fail("No stages left for projected texture", pm);
                    SetStageTexture(pass, stages, proj);
                    SetMatrix(D3DXMultiply(toProj, pi.Matrix));
                    S(pass, stages, STTFF) = 3; S(pass, stages, STexCoordIndex) = 0x20000; S(pass, stages, SUseTransform) = 1;
                    _p[pass].CameraStage[stages] = 1;
                    if (pm.B("bProjected")) S(pass, stages, STTFF) |= 0x100;
                    if (bmb == 1 || bmb == 2) Ops(bmb == 1 ? C.Modulate2XOp : 0xd, 2, 1, 2, 2, Arg(SAlphaArg2));
                    else Ops(2, 2, Arg(SColorArg2), 2, 2, Arg(SAlphaArg2));
                    stages++;
                }
                else
                {
                    pi.TexCoordProjected = pm.B("bProjected"); pi.ModifyTextureTransforms = true; pi.TexCoordSource = 8; pi.TexCoordCount = 1;
                    pi.Matrix = LoadMatrix(pm, "Matrix"); pi.TimeSteps = null;
                    if (!HandleCombined(pm.O("Projected"), pass, ref stages, ref third, pi, false)) return false;
                    if (bmb != 0 && baseM is not null)
                    {
                        Info ib = CloneInfo(info);
                        UEMaterialNode b = Check("BitmapMaterial", baseM, ib, false);
                        if (b is null) return Fail("Either projected texture or base material must be simple.", pm);
                        if (stages >= Free()) return Fail("No stages left for base material", baseM);
                        SetStageTexture(pass, stages, b);
                        ApplyTexModifier(pass, stages, ib);
                        if (bmb == 1 || bmb == 2) { uint op = bmb == 1 ? C.Modulate2XOp : 0xd; Ops(op, 2, 1, op, 2, 1); }
                        else Ops(2, 2, Arg(SColorArg2), 2, 2, Arg(SAlphaArg2));
                        stages++;
                    }
                }
                if (pm.B("bGradient"))
                {
                    float[] g = D3DXMultiply(inv, LoadMatrix(pm, "GradientMatrix"));   // [0x1000b0a0]
                    if (stages >= Free()) return Fail("No stages left for gradient texture", pm);
                    SetStageTexture(pass, stages, pm.O("Gradient"));
                    S(pass, stages, SUseTransform) = 1; S(pass, stages, STexCoordIndex) = 0x20000; S(pass, stages, STTFF) = 3;
                    _p[pass].CameraStage[stages] = 1;
                    for (int i = 0; i < 16; i++) S(pass, stages, SMatrix + i) = BitConverter.SingleToUInt32Bits(g[i]);
                    OpacityOps();
                    stages++;
                }
                if (pm.B("bProjectOnAlpha") && opacity is not null)
                {
                    if (stages >= Free()) return Fail("No stages left for base opacity", pm);
                    Info ib = CloneInfo(info);
                    UEMaterialNode o = Check("BitmapMaterial", opacity, null, false);
                    if (o is null) return Fail("Base opacity isn't bitmap", opacity);
                    SetStageTexture(pass, stages, o);
                    ApplyTexModifier(pass, stages, ib);
                    OpacityOps();
                    stages++;
                }
                if (!pm.B("bProjectOnBackfaces"))
                {
                    if (stages >= Free()) return Fail("No stages left for directional attenuation", pm);
                    // the process-wide attenuation cube [HP3 0x100930f0] (constructed once, FUN_10009d50(0x20)), through
                    // the device's resource cache FUN_100180b0 [HP3 0x100180b0]
                    S(pass, stages, 0) = 0; _p[pass].Tex[stages] = UEMaterialPass.DirectionalAttenuation;
                    S(pass, stages, SUseTransform) = 1; S(pass, stages, STexCoordIndex) = 0x10000; S(pass, stages, STTFF) = 3;
                    _p[pass].CameraStage[stages] = 1;
                    S(pass, stages, SAddressU) = S(pass, stages, SAddressV) = S(pass, stages, SAddressW) = C.CubeAddress;
                    // Original: Core.dll ?Coords@FMatrix@@QAE?AVFCoords@@XZ [HP3 0x10108d00] (the axes are the columns), then
                    // ?Normalize@FVector@@QAEHXZ on each axis; the matrix takes X, Y and -Z as its first three columns,
                    // its rows 3 (0, 0, 0, 1) and M[2][3] = 0; M[0][3] and M[1][3] stay as they were.
                    var x = new UEVector(toProj[0], toProj[4], toProj[8]);
                    var y = new UEVector(toProj[1], toProj[5], toProj[9]);
                    var z = new UEVector(toProj[2], toProj[6], toProj[10]);
                    Render.UE2Math.Normalize(ref x); Render.UE2Math.Normalize(ref y); Render.UE2Math.Normalize(ref z);
                    S(pass, stages, SMatrix + 0) = Bits(x.x); S(pass, stages, SMatrix + 4) = Bits(x.y); S(pass, stages, SMatrix + 8) = Bits(x.z);
                    S(pass, stages, SMatrix + 1) = Bits(y.x); S(pass, stages, SMatrix + 5) = Bits(y.y); S(pass, stages, SMatrix + 9) = Bits(y.z);
                    S(pass, stages, SMatrix + 2) = Bits(-z.x); S(pass, stages, SMatrix + 6) = Bits(-z.y); S(pass, stages, SMatrix + 10) = Bits(-z.z);
                    S(pass, stages, SMatrix + 12) = S(pass, stages, SMatrix + 13) = S(pass, stages, SMatrix + 14) = 0;
                    S(pass, stages, SMatrix + 11) = 0; S(pass, stages, SMatrix + 15) = One;
                    if (fbb == 2) Ops(3, Arg(SColorArg1), 1, 4, 2, 1);
                    else if (fbb == 3) Ops(4, 2, 1, 3, Arg(SAlphaArg1), 1);
                    else { Ops(0xd, 1, 3, 2, 1, Arg(SAlphaArg2)); H(0, HTFactor) = Gray; }
                    stages++;
                }
            }
            H(0, HTwoSided) = pm.B("bTwoSided") ? 1u : 0; H(0, HAlphaBlending) = 1; H(0, HZWrite) = 0;
            if (fbb == 2) { H(0, HSrc) = 5; H(0, HDest) = 6; }
            else
            {
                H(0, HOverrideFog) = 1;
                if (fbb == 3) { H(0, HSrc) = 2; H(0, HDest) = 2; H(0, HFogColor) = 0; }
                else { H(0, HSrc) = 9; H(0, HDest) = 3; H(0, HFogColor) = Gray; }
            }
            H(pass, HStagesUsed) = (uint)stages;
            NumPasses = pass + 1;
            return true;

            void SetMatrix(float[] m) { for (int i = 0; i < 16; i++) S(pass, stages, SMatrix + i) = BitConverter.SingleToUInt32Bits(m[i]); }
            static uint Bits(float f) => BitConverter.SingleToUInt32Bits(f);
        }

        // ---------------------------------------------------------------- SetTerrainMaterial
        // The three objects SetTerrainMaterial constructs once per process for a layer that is not a bitmap: a TexMatrix
        // over the layer texture [HP3 D3DDrv 0x10093250], a TexMatrix over the weight map [0x1009324c] and an
        // OpacityModifier (bOverrideTexModifier) of the two [0x10093248]; rewritten at every such bind. Process globals
        // in the original, statics here. TexCoordCount / TexCoordProjected stay at the TexModifier class defaults (0).
        public static readonly UEMaterialNode TerrainLayerMatrix = new() { Id = "@TerrainLayerMatrix", Classes = new[] { "TexMatrix", "TexModifier", "Modifier", "Material" } };
        public static readonly UEMaterialNode TerrainWeightMatrix = new() { Id = "@TerrainWeightMatrix", Classes = new[] { "TexMatrix", "TexModifier", "Modifier", "Material" } };
        public static readonly UEMaterialNode TerrainOpacity = NewTerrainOpacity();
        static UEMaterialNode NewTerrainOpacity()
        {
            var o = new UEMaterialNode { Id = "@TerrainOpacity", Classes = new[] { "OpacityModifier", "Modifier", "Material" } };
            o.V["bOverrideTexModifier"] = 1;
            return o;
        }

        // Original: Engine.dll ?IsTransparent@UTexture@@UAEHXZ [HP3 0x1031f200]; UMaterial's [HP3 0x1031de00] (0) for the
        // other bitmap classes (vtable +0x88)
        static bool IsTransparent(UEMaterialNode bitmap) => bitmap.IsA("Texture") && (bitmap.B("bMasked") || bitmap.B("bAlphaTexture"));

        // Original: D3DDrv.dll not exported: FUN_1000f290 [HP3 0x1000f290] (FD3DRenderInterface::SetTerrainMaterial; called
        // by the SetMaterial loop [HP3 0x1001e3d0] when CheckMaterial<UTerrainMaterial> [HP3 0x1001cf20] answers; its
        // error string "Terrain layers must be Shaders or a BitmapMaterials." [HP3 0x10086368] finds it again)
        // One pass. A layer texture's coordinates are TexCoordSource 8 (camera-space position through the inverse camera
        // matrix and the layer's TextureMatrix), a weight map's are stream 0.
        //   RenderMethod 2: one layer per draw: a bitmap layer in stage 0, its weight map's alpha in stage 1; a layer that
        //     is not a bitmap goes through SetShaderMaterial under the static modifiers above.
        //   RenderMethod 1: weight map in stage 0, the layers in stages 1.., blended by the pixel shader named in header
        //     dword 0: 1 for three layers, 2 for four (UD3DRenderDevice::GetPixelShader [HP3 0x100114c0] turns the number
        //     into a shader when SetMaterialBlending [HP3 0x10019eb0] commits the pass).
        //   other RenderMethods: fixed function; with D3DPMISCCAPS_TSSARGTEMP the layers are summed in the TEMP register
        //     (two stages a layer), without it by MODULATEALPHA_ADDCOLOR and a last diffuse stage.
        // The stage count is not compared with the device's: ATerrainInfo picks the method and the layers per pass.
        bool SetTerrainMaterial(UEMaterialNode tm)
        {
            const int SResultArg = 13;
            int num = (int)tm.U("Layers");
            if (num < 1) throw new UEMaterialUnported("TerrainMaterial without layers (the original reads Layers[0] of an empty array)");
            UEMaterialNode Tex(int i) => tm.O($"Layers#{i}.Texture");
            UEMaterialNode Weight(int i) => tm.O($"Layers#{i}.AlphaWeight");
            Info LayerInfo(int i) { Info x = NewInfo(); x.ModifyTextureTransforms = true; x.Matrix = LoadMatrix(tm, $"Layers#{i}.TextureMatrix"); x.TexCoordSource = 8; return x; }
            Info WeightInfo() { Info x = NewInfo(); x.ModifyTextureTransforms = true; return x; }
            bool first = tm.B("FirstPass");
            uint method = tm.U("RenderMethod");
            if (method == 2)
            {
                if (tm.B("UseFallback"))
                {
                    UEMaterialNode t = Tex(0);
                    if (t is null) throw new UEMaterialUnported("TerrainMaterial.UseFallback with no layer texture (a null read in the original)");
                    t.V["UseFallback"] = 1;
                    SetRef(tm, "Layers#0.Texture", CheckFallback(t));
                    tm.V["UseFallback"] = 0;
                }
                Info li = LayerInfo(0);
                UEMaterialNode bitmap = Check("BitmapMaterial", Tex(0), li, false);
                if (bitmap is null)
                {
                    SetRef(TerrainLayerMatrix, "Material", Tex(0));
                    StoreMatrix(TerrainLayerMatrix, "Matrix", LoadMatrix(tm, "Layers#0.TextureMatrix"));
                    TerrainLayerMatrix.V["TexCoordSource"] = 8;
                    SetRef(TerrainWeightMatrix, "Material", Weight(0));
                    StoreMatrix(TerrainWeightMatrix, "Matrix", Identity());
                    TerrainWeightMatrix.V["TexCoordSource"] = 0;
                    SetRef(TerrainOpacity, "Material", TerrainLayerMatrix); SetRef(TerrainOpacity, "Opacity", TerrainWeightMatrix);
                    var si = NewInfo();
                    UEMaterialNode shader = Check("Shader", first ? TerrainLayerMatrix : TerrainOpacity, si, false);
                    if (shader is null) return Fail("Terrain layers must be Shaders or a BitmapMaterials.", Tex(0));
                    if (!SetShaderMaterial(shader, si)) return false;
                    NumPasses = 1;   // whatever the shader needed [HP3 0x1000fe19]
                    return true;
                }
                if (first) { H(0, HSrc) = 2; H(0, HDest) = 1; H(0, HAlphaBlending) = 0; H(0, HAlphaTest) = 0; }
                else { H(0, HSrc) = 5; H(0, HDest) = 6; H(0, HAlphaBlending) = 1; H(0, HAlphaTest) = 1; }
                H(0, HOverrideFog) = 0; H(0, HZWrite) = 1; H(0, HZTest) = 1; H(0, HTwoSided) = 0; H(0, HAlphaRef) &= ~0xffu;
                SetStageTexture(0, 0, bitmap);
                S(0, 0, SColorArg1) = 2; S(0, 0, SColorArg2) = 0; S(0, 0, SAlphaArg1) = 2; S(0, 0, SAlphaOp) = 2;
                S(0, 0, SColorOp) = C.UseStaticLighting || C.UseDynamicLighting ? C.Modulate2XOp : 2;
                ApplyTexModifier(0, 0, li);
                SetStageTexture(0, 1, Weight(0));
                S(0, 1, SColorArg1) = 1; S(0, 1, SColorOp) = 2; S(0, 1, SAlphaArg1) = 2; S(0, 1, SAlphaOp) = IsTransparent(bitmap) ? 4u : 2;
                ApplyTexModifier(0, 1, WeightInfo());
                H(0, HStagesUsed) = 2;
                NumPasses = 1;
                return true;
            }
            H(0, HSrc) = 2; H(0, HAlphaTest) = 0; H(0, HZTest) = 1; H(0, HTwoSided) = 0; H(0, HAlphaRef) &= ~0xffu;
            if (first) { H(0, HDest) = 1; H(0, HOverrideFog) = 0; H(0, HZWrite) = 1; H(0, HAlphaBlending) = 0; }
            else { H(0, HDest) = 2; H(0, HOverrideFog) = 1; H(0, HFogColor) = 0; H(0, HZWrite) = 0; H(0, HAlphaBlending) = 1; }
            int stages;
            if (method == 1)
            {
                SetStageTexture(0, 0, Weight(0));
                ApplyTexModifier(0, 0, WeightInfo());
                for (stages = 1; stages <= Math.Min(num, 4); stages++)
                {
                    Info li = LayerInfo(stages - 1);
                    SetStageTexture(0, stages, Check("BitmapMaterial", Tex(stages - 1), li, false));
                    ApplyTexModifier(0, stages, li);
                }
                if (num != 3 && num != 4) throw new UEMaterialUnported($"TerrainMaterial RenderMethod 1 with {num} layers (GError \"too many layers at once\" in the original)");
                H(0, 0) = num == 3 ? 1u : 2;
            }
            else if ((C.PrimitiveMiscCaps & 0x400) == 0)
            {
                S(0, 0, SColorArg2) = 0; S(0, 0, SColorArg1) = 2; S(0, 0, SColorOp) = num == 1 ? C.Modulate2XOp : 2;
                S(0, 0, SAlphaArg1) = 0; S(0, 0, SAlphaOp) = 2;
                Info li = LayerInfo(0);
                SetStageTexture(0, 0, Check("BitmapMaterial", Tex(0), li, false));
                ApplyTexModifier(0, 0, li);
                SetStageTexture(0, 1, Weight(0));
                S(0, 1, SColorArg1) = 1; S(0, 1, SColorArg2) = 0x22; S(0, 1, SColorOp) = 4; S(0, 1, SAlphaArg1) = 1; S(0, 1, SAlphaOp) = 2;
                ApplyTexModifier(0, 1, WeightInfo());
                stages = 2;
                if (num > 1)
                {
                    for (int i = 1; i < num; i++, stages += 2)
                    {
                        S(0, stages, SColorOp) = 2; S(0, stages, SAlphaArg1) = 2; S(0, stages, SAlphaOp) = 2; S(0, stages, SColorArg1) = 1;
                        SetStageTexture(0, stages, Weight(i));
                        ApplyTexModifier(0, stages, WeightInfo());
                        // CheckMaterial is handed the previous layer's info, and a fresh one is applied to the stage
                        // [HP3 0x1000fce9 / 0x1000fd2f]: modifiers over this layer's texture do not reach its stage.
                        UEMaterialNode bitmap = Check("BitmapMaterial", Tex(i), li, false);
                        SetStageTexture(0, stages + 1, bitmap);
                        S(0, stages + 1, SColorArg1) = 1; S(0, stages + 1, SAlphaArg1) = 1; S(0, stages + 1, SColorArg2) = 2;
                        S(0, stages + 1, SColorOp) = 0x12; S(0, stages + 1, SAlphaOp) = 2;
                        li = LayerInfo(i);
                        ApplyTexModifier(0, stages + 1, li);
                    }
                    S(0, stages, SColorArg1) = 0; S(0, stages, SColorArg2) = 1; S(0, stages, SColorOp) = C.Modulate2XOp;
                    S(0, stages, SAlphaArg1) = 1; S(0, stages, SAlphaOp) = 2; S(0, stages, STexCoordIndex) = 0; S(0, stages, SUseTransform) = 0;
                    stages++;
                }
            }
            else
            {
                for (int i = 0; i < num; i++)
                {
                    int s = 2 * i;
                    S(0, s, SColorArg1) = 2; S(0, s, SColorArg2) = 0; S(0, s, SColorOp) = C.Modulate2XOp;
                    Info li = LayerInfo(i);
                    SetStageTexture(0, s, Check("BitmapMaterial", Tex(i), li, false));
                    ApplyTexModifier(0, s, li);
                    SetStageTexture(0, s + 1, Weight(i));
                    S(0, s + 1, SColorArg1) = i == 0 ? 1u : 2; S(0, s + 1, SColorArg2) = i == 0 ? 2u : 1; S(0, s + 1, SColorOp) = i == 0 ? 4u : 0x19;
                    if (i != 0) S(0, s + 1, SColorArg0) = 5;
                    S(0, s + 1, SResultArg) = i != num - 1 ? 5u : 1;
                    ApplyTexModifier(0, s + 1, WeightInfo());
                }
                stages = 2 * num;
            }
            H(0, HStagesUsed) = (uint)stages;
            NumPasses = 1;
            return true;
        }

        // ---------------------------------------------------------------- SetMaterial
        // Original: D3DDrv.dll not exported: FUN_10004f50 [HP3 0x10004f50] (the LightingOnly path of SetMaterial [HP3 0x1001e5f8])
        void SetLightingOnlyMaterial()
        {
            // Original: D3DDrv.dll not exported: FUN_100045b0 [HP3 0x100045b0]
            S(0, 0, SColorArg1) = 0;
            if (C.Modulate2X) S(0, 0, SColorArg2) = 0;
            S(0, 0, SColorOp) = C.Modulate2X ? 7u : 2; S(0, 0, SAlphaArg1) = 0; S(0, 0, SAlphaOp) = 2;
            if (C.Lightmap) { LightmapStage(0, 1); H(0, HStagesUsed) = 2; }
            else H(0, HStagesUsed) = 1;
        }

        /// <summary>The pass list of a material. Returns NumPasses.</summary>
        // Original: D3DDrv.dll ?SetMaterial@FD3DRenderInterface@@UAEXPAVUMaterial@@PAVFString@@PAPAV2@PAH@Z [HP3 0x1001e3d0]
        // (vtable 0x10078100 slot 15). The slot-17 flag (RI +0x2ae7c, 1 from the constructor; 0 = every material replaced
        // by the default) and the GIsEditor circular-reference check are not modelled: the game leaves them 1 and 0.
        public int SetMaterial(UEMaterialNode material)
        {
            Fresh(); _infosUsed = 0;
            material ??= _default;
            if (C.LightingOnly) { SetLightingOnlyMaterial(); return NumPasses; }
            for (int guard = 0; ; guard++)
            {
                if (guard > 64) throw new UEMaterialUnported("SetMaterial: the fallback loop does not end (the original would hang)");
                var info = NewInfo();
                PreSetMaterial(CheckFallback(material), C);   // the time is read where a sequence uses it
                UEMaterialNode r; bool ok;
                if ((r = Check("Shader", material, info, C.UseFallbacks)) is not null) ok = SetShaderMaterial(r, CloneInfo(info));
                else if ((r = Check("Combiner", material, info, C.UseFallbacks)) is not null
                    || (r = Check("ConstantMaterial", material, info, C.UseFallbacks)) is not null
                    || (r = Check("BitmapMaterial", material, info, C.UseFallbacks)) is not null) ok = SetSimpleMaterial(r, CloneInfo(info));
                else if ((r = Check("TerrainMaterial", material, info, C.UseFallbacks)) is not null) ok = SetTerrainMaterial(r);
                else if ((r = Check("ParticleMaterial", material, info, C.UseFallbacks)) is not null) ok = SetParticleMaterial(r);
                else if ((r = Check("ProjectorMaterial", material, info, C.UseFallbacks)) is not null) ok = SetProjectorMaterial(r, CloneInfo(info));
                else return NumPasses;
                if (ok) return NumPasses;
                if (!C.UseFallbacks) { Fresh(); return NumPasses; }
                if (info.BestFallbackPoint is not null) info.BestFallbackPoint.V["UseFallback"] = 1;
                else if (HasFallback(r)) { r.V["UseFallback"] = 1; ErrorMaterial = null; ErrorString = ""; }
                else material = _default;
                Fresh();
            }
        }
    }
}
