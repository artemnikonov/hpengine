// HP3 (UE2) frame executor: runs Core's recorded FRenderInterface command list (UE2RenderList, HP1.Core
// UE2RenderInterface.cs) the way the original's D3DDrv FD3DRenderInterface [HP3 D3DDrv vtable 0x10078100] drives its
// Direct3D 8 device: a state stack, transforms, cull / z-bias / fog / lighting state, vertex streams and index buffers
// (dynamic ones placed in the device's rings), and per DrawPrimitive one device draw per material pass with the pass's
// fixed-function state. Core decides everything (CLAUDE.md §2): the executor never writes a Core object and never
// compiles a material — the passes of each SetMaterial come from Core (the `passes` source; UEMaterialCompiler output).
// No SDL here: the GPU backend is an IUE2Device; runtime_poc links this file for the headless check
// (tools/hp3/exec_check.sh).
// Log: the HP3 live drawlog's interface lines (tools/hp3/hp3drawlog.c IfaceLine, its "-> N" results and its
// "  D3D ..." device-draw lines), so the morning probe's orig.tsv compares with the port's log.
// Notes, open STOPs: the stage notes (stage4_exec.md).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using HP1.UEScript;
using HP1.UEScript.Render;

namespace HPEngine.Hp3
{
    // One device draw: IDirect3DDevice8::DrawPrimitive (Indexed false: Start = start vertex) or DrawIndexedPrimitive
    // (MinIndex, NumVertices, Start = start index; the index buffer's base vertex index is State.IndexBase).
    public readonly record struct UE2DrawCall(int Type, bool Indexed, int MinIndex, int NumVertices, int Start, int PrimCount);

    // The GPU side. Called once per material pass of a DrawPrimitive; everything it needs is read-only here.
    public interface IUE2Device
    {
        void Draw(UE2ExecState state, UE2PassState pass, in UE2DrawCall call);   // pass: valid during the call only (refilled for the next)
        void Clear(int flags, uint color, float z);              // IDirect3DDevice8::Clear(0, NULL, flags, color, z, stencil): D3DCLEAR_TARGET 1, ZBUFFER 2, STENCIL 4
        void Flush(object cacheId);                             // the device's cached resource of that id is gone (UE2RenderList.FlushedResources)
        void SetRenderTarget(object target);                    // the draws and clears that follow go to this target (null: the frame's)
        bool Precache(object texture) => false;                 // make the texture's device resource now (UE2RenderList.PrecacheTextures); true: made
    }

    // FD3DRenderInterface's per-slot state (0x554 bytes at RI +0x2aa0c; PushState copies it, PopState restores the copy
    // [HP3 D3DDrv 0x10019a30 / 0x1001dc10]). A new state is the one right after Lock: the state constructor's values
    // (Lock -> Locked [0x100176b0] writes only the viewport / surfaces into state[0], which no slot writes, then pushes).
    // Original: D3DDrv.dll not exported: FUN_100196c0 [HP3 0x100196c0] (FD3DRenderState constructor): +0x18 0, matrices
    // FMatrix::Identity, +0x188 1 (D3DCULL_NONE), +0x190 0, +0x194 1, +0x198 0, +0x19c 0, +0x1a0 0, +0x1b4 FColor(0,0,0,0),
    // fog +0x518 0 / +0x51c 0 / +0x520 0 / +0x524 FColor(0,0,0,0), +0x528 1.0, +0x54c 0 passes, no streams / index buffer.
    public sealed class UE2ExecState
    {
        static float[] Identity() => new float[] { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1 };
        public float[] World = Identity(), View = Identity(), Projection = Identity();   // +0x38 / +0x78 / +0xb8
        public int Cull = 1;                                    // +0x188, the D3DCULL value
        public int ZBias;                                       // +0x18 (D3DRS_ZBIAS value)
        public bool Fog; public float FogStart, FogEnd; public uint FogColor;   // +0x518 / +0x51c / +0x520 / +0x524
        public uint Ambient;                                    // +0x1b4
        public bool LightDynamic, LightStatic = true, Modulate2X, LightingOnly; public object Lightmap; public FSphere4 LitSphere;
        // the device lights SetLight set (+0x1b8, 0x68 each) whose enable flag (+0x4f8) is on; a light whose SetLight had no
        // FDynamicLight data (UE2RenderCommand.Light null) is kept as null: the GPU device refuses a lit draw with it.
        public Dictionary<int, UE2D3DLight> Lights = new();
        bool _lightsShared;                                     // Lights is also a saved state's (Clone): copied before a write
        public float NPatch = 1f;
        public int VertexShader;                                // EVertexShader of the last SetVertexStreams / SetDynamicStream
        public UE2VertexStream[] Streams = Array.Empty<UE2VertexStream>();   // +0xfc.., count +0x17c
        public int StreamBase;                                  // a dynamic stream's start vertex (SetDynamicStream's result)
        public UE2IndexBuffer IndexBuffer; public int IndexBase; // +0x180 / +0x184
        public int IndexStart;                                  // a dynamic index buffer's first index in the ring (SetDynamicIndexBuffer's result), else 0
        public object RenderTarget;                             // SetRenderTarget's target (null: the viewport's)
        public object Material; public IReadOnlyList<UEMaterialPass> Passes = Array.Empty<UEMaterialPass>();   // +0x52c.., count +0x54c (null: a SetMaterial without Core's passes)

        // PushState's copy. The matrices are shared: SetTransform replaces a matrix, never writes into one. The lights are
        // shared until either state writes them (LightsForWrite).
        public UE2ExecState Clone()
        {
            _lightsShared = true;
            return (UE2ExecState)MemberwiseClone();
        }
        // Clone into a state the executor reuses (one popped before): every field as MemberwiseClone copies it. A field added
        // to the class must be added here (FieldCount fails the first use otherwise).
        public UE2ExecState CloneInto(UE2ExecState n)
        {
            if (FieldCount != 28) throw new InvalidOperationException($"UE2ExecState.CloneInto copies 28 fields, the class has {FieldCount}");
            _lightsShared = true;
            n.World = World; n.View = View; n.Projection = Projection; n.Cull = Cull; n.ZBias = ZBias;
            n.Fog = Fog; n.FogStart = FogStart; n.FogEnd = FogEnd; n.FogColor = FogColor; n.Ambient = Ambient;
            n.LightDynamic = LightDynamic; n.LightStatic = LightStatic; n.Modulate2X = Modulate2X; n.LightingOnly = LightingOnly;
            n.Lightmap = Lightmap; n.LitSphere = LitSphere; n.Lights = Lights; n._lightsShared = _lightsShared; n.NPatch = NPatch;
            n.VertexShader = VertexShader; n.Streams = Streams; n.StreamBase = StreamBase; n.IndexBuffer = IndexBuffer;
            n.IndexBase = IndexBase; n.IndexStart = IndexStart; n.RenderTarget = RenderTarget; n.Material = Material; n.Passes = Passes;
            return n;
        }
        static readonly int FieldCount = typeof(UE2ExecState).GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic).Length;
        public Dictionary<int, UE2D3DLight> LightsForWrite()
        {
            if (_lightsShared) { Lights = new Dictionary<int, UE2D3DLight>(Lights); _lightsShared = false; }
            return Lights;
        }
    }

    // D3DLIGHT8 as D3DDrv's SetLight fills it (0x68 bytes; Ambient / Specular stay 0).
    public sealed class UE2D3DLight
    {
        public int Type;                                        // +0x00: 1 point, 2 spot, 3 directional
        public float R, G, B, A;                                // +0x04 Diffuse
        public float PosX, PosY, PosZ, DirX, DirY, DirZ;        // +0x34 Position, +0x40 Direction (world space)
        public float Range, Falloff, Att0, Att1, Att2, Theta, Phi;   // +0x4c .. +0x64

        static readonly float MaxRange = (float)Math.Sqrt(3.4028234663852886e+38);   // static [0x100938c0] = appSqrt(FLT_MAX)

        // Original: D3DDrv.dll not exported: FUN_1001b0e0 [HP3 0x1001b0e0] (FD3DRenderInterface::SetLight, vtable 0x10078100
        //   slot 10; the light part after the index / NULL checks): l = the FDynamicLight's fields, sphere = the state's lit
        //   sphere (+0x1a4, EnableLighting), mod2x = state +0x198. x87 extended intermediates kept in double; every value the
        //   body stores as a float is rounded where it stores it.
        // Original: D3DDrv.dll not exported: FUN_10017c50 [HP3 0x10017c50] (attenuation of distance a for radius b)
        // Original: D3DDrv.dll not exported: FUN_10019600 [HP3 0x10019600] (max), FUN_10019630 [HP3 0x10019630] (fabs),
        //   FUN_10019660 [HP3 0x10019660] (clamp)
        public static UE2D3DLight FromDynamicLight(UE2SmLight l, float scale, FSphere4 sphere, bool mod2x)
        {
            var d = new UE2D3DLight();
            if (l.LightEffect == 0x13)
            {
                // LE_Sunlight: directional, colour * 1.75 [0x100798f0], diffuse alpha left 0 (0x1001b195..0x1001b1f2)
                d.Type = 3;
                d.DirX = l.Direction.x; d.DirY = l.Direction.y; d.DirZ = l.Direction.z;
                d.R = (float)((double)l.Float40 * l.R * scale * 1.75);
                d.G = (float)((double)l.Float40 * l.G * scale * 1.75);
                d.B = (float)((double)l.Float40 * l.B * scale * 1.75);
            }
            else
            {
                float R = l.Radius;
                if (l.LightEffect == 0x14 || sphere.W == -1f)
                {
                    // effect 0x14, or the lit sphere's W == -1 [0x100798ec]: point, Att2 = 8 / R^2 [0x100798e8], Range = R
                    d.Type = 1;
                    d.PosX = l.Position.x; d.PosY = l.Position.y; d.PosZ = l.Position.z;
                    d.Att2 = (float)(8.0 / ((double)R * R));
                    d.Range = R;
                }
                else
                {
                    d.PosX = l.Position.x; d.PosY = l.Position.y; d.PosZ = l.Position.z;
                    bool spot = l.LightEffect is 8 or 0xc;
                    if (spot)
                    {
                        // spot: Phi = acos((1 - LightCone / 256)^2) * 1.15 (double [0x100798d8]), Theta = Phi * 0.05, Falloff 1
                        d.Type = 2;
                        d.DirX = l.Direction.x; d.DirY = l.Direction.y; d.DirZ = l.Direction.z;
                        double x = 1.0 - l.LightCone * (double)0.00390625f;
                        double phi = Math.Acos(x * x) * 1.149999976158142;
                        d.Falloff = 1f;
                        d.Phi = (float)phi;
                        d.Theta = (float)(phi * (double)0.05f);
                    }
                    else d.Type = 1;
                    // distance from the lit sphere's centre (FPlane - FPlane, FVector::Size), at least 0.1
                    float dx = sphere.X - l.Position.x, dy = sphere.Y - l.Position.y, dz = sphere.Z - l.Position.z;
                    double size = Math.Sqrt((double)dx * dx + (double)dy * dy + (double)dz * dz);   // Core FVector::Size (PC53)
                    float dist = spot ? (float)size : 0.1f < size ? (float)size : 0.1f;  // the point body compares before rounding
                    if (!(0.1f < dist)) dist = 0.1f;
                    float far = Clamp((float)((double)dist + sphere.W), (float)((double)R * 0.05f), (float)((double)R * 0.9f));
                    float near = Clamp((float)((double)dist - sphere.W), (float)((double)R * 0.1f), (float)((double)R * 0.95f));
                    float nearInv = (float)(1.0 / Atten(near, R)), farInv = (float)(1.0 / Atten(far, R));
                    if (Math.Abs((double)(float)((double)nearInv - farInv)) < 1e-08)
                    { d.Att0 = nearInv; d.Att1 = 0f; }
                    else
                    {
                        // the line through (near, 1/F(near)) and (far, 1/F(far)) as Att0 + Att1 * d
                        double slope = ((double)farInv - nearInv) / ((double)far - near);
                        d.Att0 = Max(0.01f, (float)(nearInv - slope * near));
                        d.Att1 = Max(0f, (float)(((double)nearInv - d.Att0) / near));
                    }
                    d.Att2 = 0f;
                    // Range = (256 - Att0) / max(Att1, 0.01): the spot body rounds 256 - Att0 to a float first (0x1001b475)
                    float m = 0.01f < d.Att1 ? d.Att1 : 0.01f;
                    d.Range = spot ? (float)((double)(float)(256.0 - d.Att0) / m) : (float)((256.0 - d.Att0) / m);
                }
                d.R = (float)((double)l.Float40 * l.R * scale);
                d.G = (float)((double)l.Float40 * l.G * scale);
                d.B = (float)((double)l.Float40 * l.B * scale);
                d.A = 1f;
            }
            d.Range = d.Range < 0f || float.IsNaN(d.Range) ? (float.IsNaN(d.Range) ? MaxRange : 0f) : d.Range < MaxRange ? d.Range : MaxRange;
            d.Att0 = 0f < d.Att0 ? d.Att0 : 0f;
            d.Att1 = 0f < d.Att1 ? d.Att1 : 0f;
            d.Att2 = 0f < d.Att2 ? d.Att2 : 0f;
            if (mod2x) { d.R *= 0.5f; d.G *= 0.5f; d.B *= 0.5f; }
            return d;
        }

        // a > b (or unordered): 0; else t = a / b, 2 * ((2t^3 - 3t^2 + 1) / t * t)
        static double Atten(float a, float b)
        {
            if (!(a <= b)) return 0.0;
            double t = (double)a / b, t2 = t * t, t3 = t2 * t;
            return (t3 + t3 - t2 * 3.0 + 1.0) / t * t * 2.0;
        }
        static float Max(float a, float b) => a < b ? b : a;
        static float Clamp(float x, float lo, float hi) => x < lo ? lo : x < hi ? x : hi;
    }

    // A pass's device state as SetMaterialBlending sets it.
    // Original: D3DDrv.dll not exported: FUN_10019eb0 [HP3 0x10019eb0] (thunk; called per pass by DrawPrimitive
    // [HP3 0x1001c970] before the device draw; render-state / stage-state slots of the deferred cache [device +0x2f6b0]
    // mapped to D3DRS / D3DTSS by the commit FUN_1001fe80 [HP3 0x1001fe80])
    public sealed class UE2PassState
    {
        public int PixelShader;                                 // pass dword 0 (EPixelShader; 0 = none)
        public readonly UE2StateMap RS = new(EMISSIVEMATERIALSOURCE + 1);   // D3DRENDERSTATETYPE -> value
        public readonly UE2StateMap[] TSS = new UE2StateMap[8];   // per stage D3DTSS -> value
        public readonly object[] Texture = new object[8];
        public readonly float[][] TexMatrix = new float[8][];   // when the stage's UseTransform is set
        public UEMaterialPass Pass;
        readonly float[][] _matrices = new float[8][];          // TexMatrix's arrays, kept by a reused state
        public UE2PassState() { for (int k = 0; k < 8; k++) TSS[k] = new UE2StateMap(RESULTARG + 1); }

        // D3DRS ids the commit writes (FUN_1001fe80): cache slot -> D3D render state
        public const int FILLMODE = 8, ZWRITEENABLE = 14, ALPHATESTENABLE = 15, SRCBLEND = 19, DESTBLEND = 20, CULLMODE = 22,
            ZFUNC = 23, ALPHAREF = 24, ALPHAFUNC = 25, ALPHABLENDENABLE = 27, FOGENABLE = 28, FOGCOLOR = 34, ZBIAS = 47,
            TEXTUREFACTOR = 60, LIGHTING = 137, AMBIENT = 139, COLORVERTEX = 141, DIFFUSEMATERIALSOURCE = 145,
            SPECULARMATERIALSOURCE = 146, AMBIENTMATERIALSOURCE = 147, EMISSIVEMATERIALSOURCE = 148;
        // D3DTSS ids
        public const int COLOROP = 1, COLORARG1 = 2, COLORARG2 = 3, ALPHAOP = 4, ALPHAARG1 = 5, ALPHAARG2 = 6, TEXCOORDINDEX = 11,
            ADDRESSU = 13, ADDRESSV = 14, MIPMAPLODBIAS = 19, TEXTURETRANSFORMFLAGS = 24, ADDRESSW = 25, COLORARG0 = 26,
            ALPHAARG0 = 27, RESULTARG = 28;

        // maxStages: device MaxTextureBlendStages (+0x41f8); defaultMipBias: device +0x4150 (float bits) for a stage whose
        // bias is below -100; cull: the interface's current cull (+0x188).
        // into: a state to fill again (render scheduling: the executor's one state per pass, which the device reads during its
        // Draw only and never keeps), cleared first; null: a new one
        public static UE2PassState From(UEMaterialPass p, int cull, int maxStages, uint defaultMipBias, UE2PassState into = null)
        {
            uint[] w = p.W;
            var s = into ?? new UE2PassState();
            s.Pass = p; s.PixelShader = (int)w[0];
            s.RS.Clear();
            for (int k = 0; k < 8; k++) { s.TSS[k].Clear(); s.Texture[k] = null; s.TexMatrix[k] = null; }
            s.RS[ALPHABLENDENABLE] = w[1] != 0 ? 1u : 0u;
            s.RS[ALPHAREF] = w[3] & 0xff;
            s.RS[ALPHAFUNC] = 5;                                // D3DCMP_GREATER
            s.RS[ALPHATESTENABLE] = w[2] != 0 ? 1u : 0u;
            switch (w[7])                                       // FillMode
            {
                case 1: s.TSS[0][COLOROP] = 3; s.RS[FILLMODE] = 3; break;
                case 0: case 2: s.RS[FILLMODE] = w[7] != 0 ? 3u : 2u; s.TSS[0][COLOROP] = 4; break;
            }
            s.RS[ZFUNC] = w[4] == 0 ? 8u : 4u;                  // ALWAYS / LESSEQUAL
            s.RS[ZWRITEENABLE] = w[5] != 0 ? 1u : 0u;
            s.RS[CULLMODE] = w[6] != 0 ? 1u : (uint)cull;       // two-sided: D3DCULL_NONE
            s.RS[SRCBLEND] = w[9];
            s.RS[DESTBLEND] = w[10];
            s.RS[TEXTUREFACTOR] = w[8];
            int used = (int)w[13];
            for (int k = 0; k < used; k++)
            {
                int b = 14 + 33 * k;
                var t = s.TSS[k];
                s.Texture[k] = p.Tex[k];
                t[ADDRESSU] = w[b + 1]; t[ADDRESSV] = w[b + 2]; t[ADDRESSW] = w[b + 3];
                t[MIPMAPLODBIAS] = BitConverter.UInt32BitsToSingle(w[b + 4]) < -100f ? defaultMipBias : w[b + 4];
                t[COLOROP] = w[b + 5]; t[ALPHAOP] = w[b + 6];
                t[COLORARG0] = w[b + 7]; t[COLORARG1] = w[b + 8]; t[COLORARG2] = w[b + 9];
                t[ALPHAARG0] = w[b + 10]; t[ALPHAARG1] = w[b + 11]; t[ALPHAARG2] = w[b + 12];
                t[RESULTARG] = w[b + 13]; t[TEXCOORDINDEX] = w[b + 14];
                t[TEXTURETRANSFORMFLAGS] = w[b + 16] != 0 ? w[b + 15] : 0;
                if (w[b + 16] != 0)
                {
                    var m = s._matrices[k] ??= new float[16];
                    for (int i = 0; i < 16; i++) m[i] = BitConverter.UInt32BitsToSingle(w[b + 17 + i]);
                    s.TexMatrix[k] = m;
                }
            }
            for (int k = used; k < maxStages && k < 8; k++) { s.TSS[k][COLOROP] = 1; s.TSS[k][ALPHAOP] = 1; s.Texture[k] = null; }
            return s;
        }
    }

    // A D3D render-state / texture-stage-state table: a value per state id below the size, set or not (GetValueOrDefault: the
    // value when set, else the default). Was a SortedDictionary per table; an array is the same table without its per-pass
    // allocations (render scheduling only).
    public sealed class UE2StateMap
    {
        readonly uint[] _v;
        readonly bool[] _set;
        public UE2StateMap(int size) { _v = new uint[size]; _set = new bool[size]; }
        public uint this[int k]
        {
            get => _set[k] ? _v[k] : throw new KeyNotFoundException("D3D state " + k + " not set");
            set { _v[k] = value; _set[k] = true; }
        }
        public bool TryGetValue(int k, out uint v)
        {
            bool has = (uint)k < (uint)_set.Length && _set[k];
            v = has ? _v[k] : 0;
            return has;
        }
        public uint GetValueOrDefault(int k, uint d) => (uint)k < (uint)_set.Length && _set[k] ? _v[k] : d;
        public void Clear() => Array.Clear(_set);
    }

    // UD3DRenderDevice values the interface reads (the capture device: probe_runs/caps.txt, GeForce 8800 GTX under CrossOver).
    public sealed class UE2DeviceCaps
    {
        public int MaxTextureBlendStages = 8;                   // D3DCAPS8 +0x94 (device +0x41f8)
        public uint MaxVertexIndex = 0xffffff;                  // D3DCAPS8 +0xb8 (device +0x421c)
        public bool WFog = true;                                // RasterCaps (device +0x4188) & 0x100000 D3DPRASTERCAPS_WFOG
        public bool Device411C;                                 // device +0x411c (name UNKNOWN; set: fog distances unscaled)
        // Offsets from ?StaticConstructor@UD3DRenderDevice@@QAEXXZ [HP3 D3DDrv]: UseNPatches UBoolProperty +0x4128,
        // DefaultTexMipBias UFloatProperty +0x4150; values from the shipped Default.ini [D3DDrv.D3DRenderDevice].
        public bool Device4128;                                 // device +0x4128 UseNPatches (False)
        public uint DefaultMipBias = BitConverter.SingleToUInt32Bits(-0.5f);   // device +0x4150 DefaultTexMipBias (-0.5)
        public float FarClippingPlane = 65536f;                 // Engine FAR_CLIPPING_PLANE (read only without WFog)
        // URenderDevice::StaticConstructor [HP3 Engine]: UseStencil UBoolProperty +0x58 (shipped Default.ini
        // [D3DDrv.D3DRenderDevice] UseStencil=False)
        public bool UseStencil;                                 // device +0x58
        // D3DCAPS8 VertexProcessingCaps (device +0x4200) & D3DVTXPCAPS_MATERIALSOURCE7 (capture device 0x3b). The commit
        // sets lights below min(8, MaxActiveLights +0x4204): 8 on the capture device, SetLight's own limit.
        public bool MaterialSource7 = true;
    }

    public sealed class UE2ExecutorException : Exception { public UE2ExecutorException(string m) : base(m) { } }

    public sealed class UE2Executor
    {
        // HPE_FLICKER (a check aid, FlickerWatch.cs): the view of a frame executed again, moved by this much in view space;
        // an identity view (the canvas) stays. Null in every other run.
        public static (float X, float Y, float Z)? ViewJitter;
        static float[] Jittered(float[] m, (float X, float Y, float Z) j)
        {
            bool id = true; for (int i = 0; i < 16; i++) if (m[i] != (i % 5 == 0 ? 1 : 0)) { id = false; break; }
            if (!id) { m[12] += j.X; m[13] += j.Y; m[14] += j.Z; }
            return m;
        }
        readonly IUE2Device _device;
        readonly Func<object, string> _name;
        readonly UE2DeviceCaps _caps;
        public TextWriter Log;
        UE2ExecState _s = new();
        readonly Stack<UE2ExecState> _saved = new();
        readonly Stack<UE2ExecState> _freeStates = new();   // PushState copies popped again (render scheduling only: allocation)

        // dynamic vertex ring [D3DDrv FUN_10022e30] and the two dynamic index rings (16 / 32-bit) [FUN_10023740]:
        // capacity (+0x28) and position (+0x2c) in bytes; created at 0x10000 / 0x4000 bytes [FUN_10025de0 / FUN_10026420].
        int _vbCap = 0x10000, _vbPos, _ib16Cap = 0x4000, _ib16Pos;
        int _lastDynamicStream, _lastDynamicIndex;
        // DynamicBase / DynamicIndexBase stand for the result of the caller's SetDynamicStream / SetDynamicIndexBuffer, which
        // the original keeps in a local. A SetMaterial can record a nested render between those calls and their draw
        // (UShadowBitmapMaterial::Get, inside PushState / PopState), so the results come back with the state they belong to.
        readonly Stack<(int, int)> _savedDynamic = new();

        // What ran: per slot, and the refusals (a draw whose material has no passes from Core, a missing stream, ...).
        readonly UE2PassState _ps = new();   // the state of the pass being drawn (filled again per pass; IUE2Device.Draw does not keep it)
        public readonly SortedDictionary<UE2RenderSlot, int> Executed = new();
        public readonly SortedDictionary<string, int> Refused = new(StringComparer.Ordinal);
        public int DeviceDraws;

        public UE2Executor(IUE2Device device, Func<object, string> name, UE2DeviceCaps caps = null)
        { _device = device; _name = name; _caps = caps ?? new UE2DeviceCaps(); }

        public UE2ExecState State => _s;

        // commands: a display frame's copy of the list's commands (UE2Interp), else the list's own
        public void Execute(UE2RenderList list, IReadOnlyList<UE2RenderCommand> commands = null)
        {
            foreach (var c in commands ?? list.Commands) Execute(c);
            foreach (object id in list.FlushedResources) { _cachedRevision.Remove(id); _device?.Flush(id); }
            if (list.PrecacheTextures.Count > 0 && _device is not null)
            {
                long t0 = System.Diagnostics.Stopwatch.GetTimestamp(); int made = 0;
                foreach (object t in list.PrecacheTextures) if (_device.Precache(t)) made++;
                Console.WriteLine(FormattableString.Invariant($"[HP3] precache: {made} textures made of the level's {list.PrecacheTextures.Count} in {System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds:F0} ms"));
            }
        }

        static string G(float v)   // C printf "%.6g"
        {
            if (v == 0f) return BitConverter.SingleToInt32Bits(v) < 0 ? "-0" : "0";
            return ((double)v).ToString("G6", CultureInfo.InvariantCulture).Replace("E", "e");
        }
        string N(object o) => o is null ? "None" : _name(o);
        string StreamDesc(UE2VertexStream s) => s is null ? "None"
            : $"{s.Kind} size={(s.Data is null ? "?" : s.Size.ToString(CultureInfo.InvariantCulture))} stride={s.Stride} owner={(s.Owner is null ? "-" : _name(s.Owner))}";
        string IndexDesc(UE2IndexBuffer b) => b is null ? "None"
            : $"{b.Kind} size={(b.Indices is null ? "?" : b.Size.ToString(CultureInfo.InvariantCulture))} isize=2 owner={(b.Owner is null ? "-" : _name(b.Owner))}";
        // The device's cached resources (FD3DResource +0x10, 0 from the constructor [HP3 D3DDrv 0x100217b0]): true when the
        // revision differs, i.e. the resource is (re)uploaded [FD3DVertexStream::Cache 0x100228b0 / FD3DIndexBuffer::Cache 0x100232c0].
        readonly Dictionary<object, int> _cachedRevision = new(ReferenceEqualityComparer.Instance);
        bool Cached(object id, int revision)
        {
            bool differs = _cachedRevision.GetValueOrDefault(id) != revision;
            _cachedRevision[id] = revision; return differs;
        }
        void Refuse(string why, string detail = "") { Refused[why] = Refused.GetValueOrDefault(why) + 1; Log?.WriteLine("  STOP " + why + detail); }

        public void Execute(UE2RenderCommand c)
        {
            int[] I = c.I; float[] F = c.F;
            switch (c.Slot)
            {
                case UE2RenderSlot.PushState:
                    // Original: D3DDrv.dll not exported: FUN_10019a30 [HP3 0x10019a30] (vtable 0x10078100 slot 0)
                    if (_saved.Count + 1 > 0x7f) throw new UE2ExecutorException("PushState: SavedStateIndex+1 < MAX_STATESTACKDEPTH");
                    Log?.WriteLine("PushState");
                    _saved.Push(_s); _s = _freeStates.Count > 0 ? _s.CloneInto(_freeStates.Pop()) : _s.Clone();
                    _savedDynamic.Push((_lastDynamicStream, _lastDynamicIndex));
                    break;
                case UE2RenderSlot.PopState:
                    // Original: D3DDrv.dll not exported: FUN_1001dc10 [HP3 0x1001dc10] (slot 1)
                    if (_saved.Count == 0) throw new UE2ExecutorException("PopState stack underflow");
                    Log?.WriteLine("PopState");
                    {
                        object target = _s.RenderTarget;
                        _freeStates.Push(_s);   // the popped copy: no one else holds it (the device reads a state during its Draw only)
                        _s = _saved.Pop();
                        (_lastDynamicStream, _lastDynamicIndex) = _savedDynamic.Pop();
                        // the restored state's render target goes back to the device when it differs
                        if (!ReferenceEquals(target, _s.RenderTarget)) _device?.SetRenderTarget(_s.RenderTarget);
                    }
                    break;
                case UE2RenderSlot.SetRenderTarget:
                    Log?.WriteLine("SetRenderTarget " + N(c.Ref));
                    _s.RenderTarget = c.Ref;
                    _device?.SetRenderTarget(c.Ref);
                    break;
                case UE2RenderSlot.Clear:
                    {
                        // Original: D3DDrv.dll not exported: FUN_1001a590 [HP3 0x1001a590] (slot 4): D3DCLEAR_TARGET with UseColor,
                        // ZBUFFER with UseDepth, STENCIL with UseStencil only when the device's +0x58 or GIsEditor is set (the game:
                        // GIsEditor 0); the colour through FColor::operator DWORD, the stencil value's low byte.
                        Log?.WriteLine($"Clear color={I[0]} {(uint)I[1]:x8} depth={I[2]} {G(F[0])} stencil={I[3]} {(uint)I[4]}");
                        int flags = (I[0] != 0 ? 1 : 0) | (I[2] != 0 ? 2 : 0) | (_caps.UseStencil && I[3] != 0 ? 4 : 0);
                        _device?.Clear(flags, (uint)I[1], F[0]);
                        break;
                    }
                case UE2RenderSlot.SetCullMode:
                    // Original: D3DDrv.dll not exported: FUN_10017a90 [HP3 0x10017a90] (slot 7): 0 -> CW, 1 -> CCW, else NONE
                    Log?.WriteLine($"SetCullMode {I[0]}");
                    _s.Cull = I[0] switch { 0 => 2, 1 => 3, _ => 1 };
                    break;
                case UE2RenderSlot.SetAmbientLight:
                    // Original: D3DDrv.dll not exported: FUN_10017b80 [HP3 0x10017b80] (slot 8)
                    Log?.WriteLine($"SetAmbientLight {(uint)I[0]:x8}");
                    _s.Ambient = (uint)I[0];
                    break;
                case UE2RenderSlot.EnableLighting:
                    // Original: D3DDrv.dll not exported: FUN_1001af80 [HP3 0x1001af80] (slot 9)
                    Log?.WriteLine($"EnableLighting dyn={I[0]} static={I[1]} mod2x={I[2]} lightmap={N(c.Ref)} only={I[3]} sphere={G(F[0])},{G(F[1])},{G(F[2])},{G(F[3])}");
                    _s.LightDynamic = I[0] != 0; _s.LightStatic = I[1] != 0; _s.Modulate2X = I[2] != 0; _s.LightingOnly = I[3] != 0;
                    _s.Lightmap = c.Ref; _s.LitSphere = new FSphere4(F[0], F[1], F[2], F[3]);
                    break;
                case UE2RenderSlot.SetLight:
                    Log?.WriteLine($"SetLight {I[0]} light={N(c.Ref)} scale={G(F[0])}");
                    if (I[0] >= 8) break;                                       // index > 7: nothing (signed compare)
                    if (c.Ref is null) { _s.LightsForWrite().Remove(I[0]); break; }   // enable 0 (state +0x4f8, cache +0x908)
                    _s.LightsForWrite()[I[0]] = c.Light is null ? null : UE2D3DLight.FromDynamicLight(c.Light, F[0], _s.LitSphere, _s.Modulate2X);
                    break;
                case UE2RenderSlot.SetNPatchTesselation:
                    // Original: D3DDrv.dll not exported: FUN_1001b9c0 [HP3 0x1001b9c0] (slot 11): level < 1, device +0x4128 clear
                    // or level * device +0x4154 <= 1 -> 1
                    Log?.WriteLine($"SetNPatchTesselation {G(F[0])}");
                    if (F[0] >= 1f && _caps.Device4128) throw new UE2ExecutorException("SetNPatchTesselation with device +0x4128 set: N-patch scale +0x4154 not read");
                    _s.NPatch = 1f;
                    break;
                case UE2RenderSlot.SetDistanceFog:
                    {
                        // Original: D3DDrv.dll not exported: FUN_1001bad0 [HP3 0x1001bad0] (slot 12)
                        bool on = I[0] != 0; float start = F[0], end = F[1];
                        Log?.WriteLine($"SetDistanceFog {I[0]} {G(start)} {G(end)} {(uint)I[1]:x8}");
                        _s.Fog = on;
                        if (on)
                        {
                            _s.FogColor = (uint)I[1];
                            float d = start - end; if (d < 0f) d = -d;
                            if (d < 1f) { start = end - 1f; if (start <= 0f) start = 0f; }
                            _s.FogStart = start; _s.FogEnd = end;
                            if (!_caps.Device411C && !_caps.WFog)
                                throw new UE2ExecutorException("SetDistanceFog: non-w fog scaling by 1/FAR_CLIPPING_PLANE (no WFOG cap) not used on the capture device");
                        }
                        break;
                    }
                case UE2RenderSlot.SetGlobalColor:
                    {
                        // Original: D3DDrv.dll not exported: FUN_10017ca0 [HP3 0x10017ca0] (slot 13): FColor::operator DWORD into the
                        // TFactor dword (+0x20) of the current state's pass [+0x528 + 4 * NumPasses] (the last one; passes from
                        // +0x52c) and the TEXTUREFACTOR state cache (0x17); the draw's commit sets TEXTUREFACTOR from that dword.
                        // The pass is Core's: the executor keeps its own copy with the dword replaced.
                        Log?.WriteLine($"SetGlobalColor {(uint)I[0]:x8}");
                        if (_s.Passes is null) break;
                        if (_s.Passes.Count == 0) throw new UE2ExecutorException("SetGlobalColor with no material pass (the dword before the pass list)");
                        var ps = new List<UEMaterialPass>(_s.Passes);
                        var last = new UEMaterialPass();
                        Array.Copy(ps[^1].W, last.W, UEMaterialPass.Words); Array.Copy(ps[^1].Tex, last.Tex, last.Tex.Length);
                        last.W[8] = (uint)I[0];
                        ps[^1] = last; _s.Passes = ps;
                        break;
                    }
                case UE2RenderSlot.SetTransform:
                    {
                        // Original: D3DDrv.dll not exported: FUN_10017d80 [HP3 0x10017d80] (slot 14): 0 world, 1 view, 2 projection, other ignored
                        if (Log != null)
                        {
                            var sb = new StringBuilder("SetTransform ").Append(I[0].ToString(CultureInfo.InvariantCulture));
                            for (int i = 0; i < 16; i++) sb.Append(i == 0 ? ' ' : ',').Append(G(F[i]));
                            Log.WriteLine(sb.ToString());
                        }
                        float[] m = (float[])F.Clone();
                        if (I[0] == 0) _s.World = m; else if (I[0] == 1) _s.View = ViewJitter is { } vj ? Jittered(m, vj) : m; else if (I[0] == 2) _s.Projection = m;
                        break;
                    }
                case UE2RenderSlot.SetMaterial:
                    // Original: D3DDrv.dll not exported: FUN_1001e3d0 [HP3 0x1001e3d0] (slot 15): the pass list is Core's
                    // (UE2MaterialBinder -> UEMaterialCompiler, carried by the command); the executor only takes it.
                    Log?.WriteLine($"SetMaterial {N(c.Ref)} passes={(c.Passes is null ? "?" : c.Passes.Length.ToString(CultureInfo.InvariantCulture))}");
                    _s.Material = c.Ref; _s.Passes = c.Passes;
                    break;
                case UE2RenderSlot.SetZBias:
                    {
                        // Original: D3DDrv.dll not exported: FUN_1001bcf0 [HP3 0x1001bcf0] (slot 18): bias * 5, < 0 -> 0, > 14 -> 15
                        Log?.WriteLine($"SetZBias {I[0]}");
                        int z = I[0] * 5; z = z < 0 ? 0 : z > 0xe ? 0xf : z;
                        _s.ZBias = z;
                        break;
                    }
                case UE2RenderSlot.SetVertexStreams:
                    {
                        // Original: D3DDrv.dll not exported: FUN_1001bdd0 [HP3 0x1001bdd0] (slot 19). Result: the GetSize bytes of
                        // every stream whose revision differs from its cached resource's ("?" for a stream without a cache id).
                        var sb = Log is null ? null : new StringBuilder($"SetVertexStreams shader={I[0]} n={c.Streams.Length}");
                        int up = 0; bool known = true;
                        foreach (var st in c.Streams)
                        {
                            sb?.Append(" [").Append(StreamDesc(st)).Append(']');
                            if (st.CacheId is null) known = false; else if (Cached(st.CacheId, st.Revision)) up += st.CacheSize;
                        }
                        Log?.WriteLine(sb.Append(" -> ").Append(known ? up.ToString(CultureInfo.InvariantCulture) : "?").ToString());
                        _s.VertexShader = I[0]; _s.Streams = c.Streams; _s.StreamBase = 0;
                        break;
                    }
                case UE2RenderSlot.SetDynamicStream:
                    {
                        // Original: D3DDrv.dll not exported: FUN_1001c140 [HP3 0x1001c140] (slot 20) -> FUN_10022e30 [HP3 0x10022e30]
                        UE2VertexStream st = c.Streams[0];
                        if (st.Data is null) throw new UE2ExecutorException("SetDynamicStream: a dynamic stream without data");
                        int start = PlaceDynamicVertices(st.Size, st.Stride);
                        Log?.WriteLine($"SetDynamicStream shader={I[0]} [{StreamDesc(st)}] -> {start}");
                        _s.VertexShader = I[0]; _s.Streams = c.Streams; _s.StreamBase = start;
                        _lastDynamicStream = start;
                        break;
                    }
                case UE2RenderSlot.SetIndexBuffer:
                    {
                        // Original: D3DDrv.dll not exported: FUN_1001c480 [HP3 0x1001c480] (slot 21): NULL clears the index buffer.
                        // Result: the buffer's GetSize when its revision differs from the cached resource's, else 0.
                        var ib = c.Ref as UE2IndexBuffer;
                        if (c.Ref != null && ib is null) throw new UE2ExecutorException("SetIndexBuffer: not an index buffer: " + c.Ref.GetType().Name);
                        Log?.WriteLine($"SetIndexBuffer [{IndexDesc(ib)}] base={I[0]} -> {(ib is null ? "0" : ib.CacheId is null ? "?" : Cached(ib.CacheId, ib.Revision) ? ib.Size.ToString(CultureInfo.InvariantCulture) : "0")}");
                        _s.IndexBuffer = ib; _s.IndexBase = ib is null ? 0 : ResolveVertexBase(I[0]); _s.IndexStart = 0;
                        break;
                    }
                case UE2RenderSlot.SetDynamicIndexBuffer:
                    {
                        // Original: D3DDrv.dll not exported: FUN_1001c6f0 [HP3 0x1001c6f0] (slot 22) -> FUN_10023740 [HP3 0x10023740]
                        var ib = c.Ref as UE2IndexBuffer ?? throw new UE2ExecutorException("SetDynamicIndexBuffer without an index buffer");
                        if (ib.Indices is null) throw new UE2ExecutorException("SetDynamicIndexBuffer: a dynamic index buffer without indices");
                        int bas = ResolveVertexBase(I[0]);
                        int first = PlaceDynamicIndices(ib.Size, 2);
                        Log?.WriteLine($"SetDynamicIndexBuffer [{IndexDesc(ib)}] base={bas} -> {first}");
                        _s.IndexBuffer = ib; _s.IndexBase = bas; _s.IndexStart = first;
                        _lastDynamicIndex = first;
                        break;
                    }
                case UE2RenderSlot.DrawPrimitive:
                    // A first index past the dynamic index buffer's start comes in Core's two forms: DynamicIndex(offset)
                    // (DynamicIndexBase - offset) and DrawPrimitiveAtDynamicIndex (DynamicIndexBase, I[5] = offset); the
                    // original adds the offset to SetDynamicIndexBuffer's result (FStaticMeshBatchList::Render [HP3 0x104a4bf0]:
                    // first = result + sum NumTriangles * 3).
                    DrawPrimitive(I[0], I[1] == UE2RenderList.DynamicBase ? _lastDynamicStream
                        : I[1] <= UE2RenderList.DynamicIndexBase ? _lastDynamicIndex + (UE2RenderList.DynamicIndexBase - I[1]) + (I.Length > 5 ? I[5] : 0) : I[1],
                        I[2], I[3], I[4]);
                    break;
                default:
                    throw new UE2ExecutorException($"command {c.Slot} ({(int)c.Slot}) has no executor body");
            }
            Executed[c.Slot] = Executed.GetValueOrDefault(c.Slot) + 1;
        }

        int ResolveVertexBase(int v) => v == UE2RenderList.DynamicBase ? _lastDynamicStream : v;

        // Original: D3DDrv.dll not exported: FUN_10022e30 [HP3 0x10022e30] (FD3DDynamicVertexStream::AddVertices):
        // grow to the stream's size when larger (position 0); restart at 0 when pos + stride + size passes the capacity or
        // (pos + stride + size) / stride passes MaxVertexIndex; start = pos rounded up to the stride; pos = start + size;
        // result start / stride.
        int PlaceDynamicVertices(int size, int stride)
        {
            if (stride <= 0) throw new UE2ExecutorException("dynamic stream stride " + stride);
            if (_vbCap < size) { _vbCap = size; _vbPos = 0; }
            uint end = (uint)(_vbPos + stride + size);
            if ((int)end > _vbCap || _caps.MaxVertexIndex < end / (uint)stride) _vbPos = 0;
            int start = (_vbPos - 1 + stride) / stride * stride;
            _vbPos = start + size;
            return start / stride;
        }

        // Original: D3DDrv.dll not exported: FUN_10023740 [HP3 0x10023740] (FD3DDynamicIndexBuffer::AddIndices; the 16-bit
        // ring, device +0x40d4): grow to the size when larger; restart at 0 when pos + size passes the capacity; result pos / isize.
        int PlaceDynamicIndices(int size, int isize)
        {
            if (_ib16Cap < size) { _ib16Cap = size; _ib16Pos = 0; }
            if (_ib16Cap < _ib16Pos + size) _ib16Pos = 0;
            int start = _ib16Pos;
            _ib16Pos = start + size;
            return start / isize;
        }

        // Original: D3DDrv.dll not exported: FUN_1001c970 [HP3 0x1001c970] (slot 23) and its pass-loop tail FUN_1001ccfc:
        // per pass SetMaterialBlending (pixel shader, pass state), the fog colour overridden while the pass asks for it,
        // then one device draw: EPrimitiveType 0..4 -> D3DPT 4, 5, 6, 1, 2; no index buffer -> DrawPrimitive(type, first, n),
        // else DrawIndexedPrimitive(type, min, max - min + 1, first, n); another type draws nothing. No pass: nothing.
        void DrawPrimitive(int prim, int first, int n, int min, int max)
        {
            Log?.WriteLine($"DrawPrimitive prim={prim} first={first} n={n} min={min} max={max} scope=-");
            int d3d = 0;
            var passes = _s.Passes;
            if (passes is null) { Refuse("DrawPrimitive: the material has no pass list from Core", $" (SetMaterial {N(_s.Material)})"); Log?.WriteLine("  d3d=0"); return; }
            int type = prim switch { 0 => 4, 1 => 5, 2 => 6, 3 => 1, 4 => 2, _ => 0 };
            for (int k = 0; k < passes.Count; k++)
            {
                var ps = UE2PassState.From(passes[k], _s.Cull, _caps.MaxTextureBlendStages, _caps.DefaultMipBias, _ps);
                ps.RS[UE2PassState.FOGENABLE] = _s.Fog ? 1u : 0u;
                if (_s.Fog) ps.RS[UE2PassState.FOGCOLOR] = passes[k].W[11] != 0 ? passes[k].W[12] : _s.FogColor;
                // the lighting states the commit [0x1001fe80] sets from the interface's cache slots: 0x18 UseDynamic ->
                // D3DRS_LIGHTING, 0x19 the ambient colour -> D3DRS_AMBIENT, 0x1a UseStatic -> D3DRS_COLORVERTEX
                ps.RS[UE2PassState.LIGHTING] = _s.LightDynamic ? 1u : 0u;
                ps.RS[UE2PassState.AMBIENT] = _s.Ambient;
                ps.RS[UE2PassState.COLORVERTEX] = _s.LightStatic ? 1u : 0u;
                // set once by SetRes [0x100162b0]: material diffuse / ambient (1,1,1,1), specular 0, emissive 0;
                // DIFFUSE- and AMBIENTMATERIALSOURCE COLOR2 when the caps have D3DVTXPCAPS_MATERIALSOURCE7 (device +0x4200
                // & 2), else MATERIAL; SPECULARMATERIALSOURCE MATERIAL, EMISSIVEMATERIALSOURCE COLOR1; SPECULARENABLE 0
                uint src = _caps.MaterialSource7 ? 2u : 0u;
                ps.RS[UE2PassState.DIFFUSEMATERIALSOURCE] = src; ps.RS[UE2PassState.AMBIENTMATERIALSOURCE] = src;
                ps.RS[UE2PassState.SPECULARMATERIALSOURCE] = 0; ps.RS[UE2PassState.EMISSIVEMATERIALSOURCE] = 1;
                if (type == 0) continue;
                UE2DrawCall call = _s.IndexBuffer is null
                    ? new UE2DrawCall(type, false, 0, 0, first, n)
                    : new UE2DrawCall(type, true, min, max - min + 1, first, n);
                Log?.WriteLine(call.Indexed
                    ? $"  D3D DrawIndexedPrimitive type={type} minv={min} nv={max - min + 1} start={first} n={n}"
                    : $"  D3D DrawPrimitive type={type} start={first} n={n}");
                _device?.Draw(_s, ps, call);
                d3d++;
            }
            DeviceDraws += d3d;
            Log?.WriteLine($"  d3d={d3d}");
        }
    }
}
