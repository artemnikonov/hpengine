// HP3 (UE2) frame executor, GPU side: an IUE2Device over SDL_GPU that draws each device draw of UE2Executor (one per
// material pass) into an offscreen target, as the D3D8 device HP3's D3DDrv drives would: the pass's render / texture-stage
// states (UE2PassState, from SetMaterialBlending [HP3 D3DDrv 0x10019eb0]) become pipeline state and the fixed-function
// emulation of Hp3/shaders/ue2ff.hlsl; terrain passes (pass dword 0 = EPixelShader 1 / 2) run D3DDrv's terrain pixel
// shaders in the same blob. Texture pixels come from Core (UE2TextureData: the bytes FD3DTexture::Cache uploads) through
// the host's resolver; a lightmap stage samples EnableLighting's lightmap, whose texels Core composed (UE2LightMaps). The
// device never writes Core state (CLAUDE.md §2); it only reads the executor's state and the pass.
// D3D lighting: the executor's device lights (UE2D3DLight, D3DDrv's SetLight) through ue2ff.hlsl's fixed-function vertex
// lighting. Not drawn, counted in Refused (CLAUDE.md §4: no stand-in behaviour): a lit draw with a light set from an
// object without FDynamicLight data, more than one cube texture in a pass, a projected cube stage, texture ops 17/22/23, vertex
// components other than Float3 / Float2 / Color. Device states from the SetRes body FUN_100162b0 [HP3 D3DDrv 0x100162b0]:
// ZENABLE 1, fog table mode LINEAR, per stage MAGFILTER / MINFILTER LINEAR (LevelOfAnisotropy=1), MIPFILTER LINEAR
// (UseTrilinear=True), mip bias = the pass's (device +0x4150 DefaultTexMipBias for "default").
// Not judged here: the frame judge is the live original's drawlog; these images are for the author to look at.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using HP1.Core;
using HP1.UEScript;
using HP1.UEScript.Render;
using SDL;
using static SDL.SDL3;

namespace HPEngine.Hp3
{
    public sealed unsafe class UE2GpuDevice : IUE2Device, IDisposable
    {
        const int VFloats = 46;   // pos 3, normal 3, diffuse 4, specular 4, 8 texcoord sets x 4 (ue2ff.hlsl VIn)
        SDL_GPUDevice* _dev;   // null after Dispose
        readonly SDL_GPUShader* _vs;
        readonly SDL_GPUComputePipeline* _gather;   // the vertex cache's gather (null: the cache is off)
        // the fragment entry points of ue2ff.hlsl by [two stages at most, alpha test]: fs_main, fs_noat, fs_two, fs_twonoat, then
        // the fixed cascade (FastWords) by alpha test: fs_fastnoat, fs_fast
        // then the cascade permutations (fs_perm, one blob per line of ue2ff.perms.txt), see Perm
        readonly SDL_GPUShader*[] _fsVariant = new SDL_GPUShader*[6 + PermNames.Length];
        readonly SDL_GPUTexture* _black, _blackCube, _standIn;
        SDL_GPUTexture* _color, _depth;
        SDL_GPUTransferBuffer* _download;
        public int Width { get; private set; }
        public int Height { get; private set; }
        readonly Func<object, UE2TextureImage> _textures;
        readonly Dictionary<object, nint> _texCache = new(ReferenceEqualityComparer.Instance);
        readonly Dictionary<object, UE2TextureImage> _texImage = new(ReferenceEqualityComparer.Instance);   // the pixels uploaded per object
        readonly HashSet<nint> _cubes = new();   // the uploaded cube textures
        readonly Dictionary<object, (UE2TextureImage Img, nint Gt)> _bled = new(ReferenceEqualityComparer.Instance);   // canvas copies, see Bled (Gt 0: nothing to bleed)
        readonly Dictionary<(uint, uint, uint, int), nint> _samplers = new();
        // a pipeline per its state (the key's fields as Pipeline takes them)
        readonly record struct PipeKey(int PrimClass, bool Blend, uint Src, uint Dst, uint ZFunc, uint ZWrite, uint Cull, uint Fill, int ZBias, int FsVariant);
        readonly Dictionary<PipeKey, nint> _pipes = new();
        // dyn: the id's data changed after its first upload (a skin's pose, a replayed unit's pool): not kept by the vertex cache
        readonly Dictionary<object, (int rev, float[] data, bool dyn)> _streamCache = new();
        readonly Dictionary<object, (int rev, ushort[] idx)> _indexCache = new();
        public readonly SortedDictionary<string, int> Refused = new(StringComparer.Ordinal);
        public int Draws, StandInStages;
        public int FixedCascadeDraws;   // draws given the fixed cascade's fragment entry (ue2ff.hlsl ShadeFast)
        public long PermDraws;          // draws given a cascade permutation's fragment entry (ue2ff.hlsl fs_perm)
        public long GeneralDraws;       // draws whose cascade ue2ff.perms.txt does not list: the general entries
        public int GeneralCascades;     // distinct cascades among them
        public int CascadesSeen => _permSeen.Count;   // the cascades counted so far (HP3_PERM_CENSUS: every cascade drawn; else GeneralCascades)
        // NOT ORIGINAL (D-53 for HP3, DECISIONS 2026-12-13 "HP3: HP1/HP2 improvements"): anisotropic filtering of the 3D world's
        // textures ([HPEngine] Anisotropy, UEConfig.Anisotropy: 16 by default, 0 off). The shipped device samples LINEAR
        // (LevelOfAnisotropy=1); like HP1's, not on canvas draws (HUD, GUI, movies), lightmaps, render targets or cube maps.
        public int Anisotropy;
        // The SDL GPU backend SDL picked (vulkan / direct3d12 / metal), for the log; Label: Core's name of a frame object for a
        // refusal (the frame's Labels; null: the object's own ToString), so a refused stage names its texture.
        public string Driver { get; private set; }
        // the adapter and driver SDL reports (Renderer.AdapterInfo), for the "[HP3] GPU:" startup line
        public string Adapter { get; private set; }
        public Func<object, string> Label;

        // One recorded draw: expanded vertices (triangle / line / point list), its states and its uniforms.
        sealed class Pending
        {
            // VOff: the draw's first float in the frame's vertex buffer (-1: a Clear)
            public int VOff = -1; public int Count; public nint Pipe; public nint[] Tex = new nint[9]; public nint[] Smp = new nint[9];
            public byte[] VU, FU; public float[] World, View, Proj; public bool DebugCamera;
            public int ClearFlags; public uint ClearColor; public float ClearZ;   // a Clear between draws (Count 0)
            public object Target;                                                // SetRenderTarget's target (null: the frame's)
            public bool Canvas;                                                  // a canvas draw (FCanvasUtil's stream: HUD, GUI, movies)
            public int SX, SY, SW, SH;                                           // a shadow projector's scissor (SW 0: none), see ProjectorScissor
            public VEntry Cache; public int IOff, GOff, GChunk;                  // a cached draw (VOff -1): its stream set's vertices, its first index in _idx, its first vertex in its gather buffer, that buffer (EndFrame)
            public int LBuf = -1, LOff;                                          // a cached draw drawn from the list cache: its list buffer, its first vertex there (ListDraw)
            public bool Drawn => VOff >= 0 || Cache != null;                     // a draw (else a Clear)
        }
        // Core's render targets (UE2TextureImage.RenderTarget): a colour texture that is also sampled, and its depth buffer;
        // kept across frames by the target object's identity, as D3DDrv keeps the render target texture.
        readonly Dictionary<object, (nint color, nint depth)> _targets = new(ReferenceEqualityComparer.Instance);
        object _target;
        public void SetRenderTarget(object target) => _target = target;
        (nint color, nint depth) Target(object t)
        {
            if (_targets.TryGetValue(t, out var r)) return r;
            var img = _textures(t);
            if (img is not { RenderTarget: true }) throw new InvalidOperationException("SetRenderTarget of an object that is not a render target from Core: " + t);
            var color = Tex(SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_R8G8B8A8_UNORM, img.Width, img.Height, 1,
                SDL_GPUTextureUsageFlags.SDL_GPU_TEXTUREUSAGE_COLOR_TARGET | SDL_GPUTextureUsageFlags.SDL_GPU_TEXTUREUSAGE_SAMPLER);
            var depth = Tex(SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_D32_FLOAT, img.Width, img.Height, 1, SDL_GPUTextureUsageFlags.SDL_GPU_TEXTUREUSAGE_DEPTH_STENCIL_TARGET);
            return _targets[t] = ((nint)color, (nint)depth);
        }
        readonly List<Pending> _frame = new();
        // the frame's draws' Pending objects and their uniform byte arrays, reused from frame to frame (SDL copies a draw's
        // uniform data when EndFrame pushes it); _rented of them handed out since the last frame's end
        readonly List<Pending> _pendingPool = new();
        int _rented;
        // The frame's end: the pooled records drop the frame's matrices and target, so an old record does not keep the
        // frame's young arrays alive past a garbage collection (each would be promoted, and every collection became gen 1)
        void ReturnPending()
        {
            for (int i = 0; i < _rented; i++) { var p = _pendingPool[i]; p.World = p.View = p.Proj = null; p.Target = null; p.Cache = null; }
            _frame.Clear(); _order.Clear(); _vertsUsed = 0; _rented = 0; _idxUsed = 0;
            VCacheFrameEnd();
        }
        Pending Rent()
        {
            if (_rented == _pendingPool.Count) _pendingPool.Add(new Pending());
            var p = _pendingPool[_rented++];
            p.VOff = -1; p.Count = 0; p.Pipe = 0; Array.Clear(p.Tex); Array.Clear(p.Smp);
            p.World = p.View = p.Proj = null; p.DebugCamera = false; p.ClearFlags = 0; p.ClearColor = 0; p.ClearZ = 0; p.Target = null; p.Canvas = false; p.SW = 0; p.LBuf = -1;
            p.Cache = null; p.IOff = 0;
            return p;
        }
        // The frame's expanded vertices, the draws' in order: written straight into the mapped upload buffer _vtb (render
        // scheduling only: the bytes a CPU array and its copy at EndFrame held; one copy of the frame's vertices less). Mapped
        // at the frame's first draw (with cycling: a frame still in flight keeps the buffer its upload read), unmapped at
        // EndFrame; a frame that needs more makes a bigger one and moves what is written (VertexRoom).
        float* _verts;
        int _vertsUsed, _vertsCap;   // floats written / the mapped buffer's floats
        // The frame's GPU vertex buffer and its upload buffer, kept across frames and grown when a frame needs more (render
        // scheduling only): mapped and uploaded with cycling, so a frame still in flight keeps the buffer it read and the new
        // frame writes another (SDL_GPU's own rotation), as a buffer made per frame would.
        SDL_GPUBuffer* _vb; SDL_GPUTransferBuffer* _vtb; uint _vbCap, _vtbCap;
        const uint ShrinkFloor = 16u << 20;   // buffers up to this size are kept whatever the frame needs (EndFrame)
        // room for `need` floats of the frame's vertices in the mapped upload buffer (maps it at the frame's first draw)
        void VertexRoom(int need)
        {
            if (_verts != null && need <= _vertsCap) return;
            if ((uint)need * 4u > _vtbCap || need < 0)
            {
                uint cap = Math.Max((uint)need * 4u, Math.Max(2 * _vtbCap, 1u << 18));
                var tci = new SDL_GPUTransferBufferCreateInfo { usage = SDL_GPUTransferBufferUsage.SDL_GPU_TRANSFERBUFFERUSAGE_UPLOAD, size = cap };
                var ntb = SDL_CreateGPUTransferBuffer(_dev, &tci);
                if (ntb == null) throw new InvalidOperationException("frame vertex upload buffer: " + SDL_GetError());
                float* nv = (float*)SDL_MapGPUTransferBuffer(_dev, ntb, false);
                if (nv == null) throw new InvalidOperationException("frame vertex upload buffer map: " + SDL_GetError());
                if (_verts != null)
                {
                    Buffer.MemoryCopy(_verts, nv, (long)cap, (long)_vertsUsed * 4);
                    SDL_UnmapGPUTransferBuffer(_dev, _vtb);
                }
                if (_vtb != null) SDL_ReleaseGPUTransferBuffer(_dev, _vtb);
                _vtb = ntb; _vtbCap = cap; _verts = nv;
            }
            else
            {
                _verts = (float*)SDL_MapGPUTransferBuffer(_dev, _vtb, true);
                if (_verts == null) throw new InvalidOperationException("frame vertex upload buffer map: " + SDL_GetError());
            }
            _vertsCap = (int)(_vtbCap / 4);
        }
        // the end of the frame's vertex writes (EndFrame; also Dispose)
        void VertexUnmap()
        {
            if (_verts == null) return;
            SDL_UnmapGPUTransferBuffer(_dev, _vtb);
            _verts = null; _vertsCap = 0;
        }

        public static string Error;
        // standIns: the judges' lists (their objects have no pixels: a labelled checker, and a debug camera for a list with no
        // view); false for a game frame, where a texture without pixels and a draw without a view are refused.
        public static UE2GpuDevice Create(int w, int h, Func<object, UE2TextureImage> textures, bool standIns)
        {
            var dev = SDL_CreateGPUDevice(Shaders.Supported, false, (byte*)null);
            if (dev == null) { Error = "SDL_CreateGPUDevice: " + SDL_GetError(); return null; }
            return new UE2GpuDevice(dev, w, h, textures, standIns);
        }
        readonly bool _standIns;

        UE2GpuDevice(SDL_GPUDevice* dev, int w, int h, Func<object, UE2TextureImage> textures, bool standIns)
        {
            _dev = dev; Width = w; Height = h; _textures = textures; _standIns = standIns;
            Driver = SDL_GetGPUDeviceDriver(dev);
            Adapter = Renderer.AdapterInfo(dev);
            var fmt = Shaders.Pick(SDL_GetGPUShaderFormats(dev));
            _vs = Shader(fmt, "vs_main", SDL_GPUShaderStage.SDL_GPU_SHADERSTAGE_VERTEX, 0, 1);
            string[] fe = { "fs_noat", "fs_main", "fs_twonoat", "fs_two", "fs_fastnoat", "fs_fast" }, fb = { "fragnoat", "frag", "fragtwonoat", "fragtwo", "fragfastnoat", "fragfast" };
            bool missing = _vs == null;
            // The fragment entries are made on the pool's threads (Metal compiles each from source: ~54 ms each on a first launch,
            // 2.7-2.9 s in a row); the constructor waits for all of them, so nothing about them is left for a frame.
            // HP3_PIPE_WARM=0: in a row, as before (a bench's before).
            long sh0 = System.Diagnostics.Stopwatch.GetTimestamp();
            int fsN = 6 + (PermOff ? 0 : PermNames.Length);
            var fsMade = new nint[fsN]; var fsErr = new string[fsN];
            void MakeFs(int i)
            {
                fsMade[i] = (nint)(i < 6 ? Shader(fmt, fe[i], SDL_GPUShaderStage.SDL_GPU_SHADERSTAGE_FRAGMENT, 9, 1, fb[i]) : Shader(fmt, "fs_perm", SDL_GPUShaderStage.SDL_GPU_SHADERSTAGE_FRAGMENT, 9, 1, PermNames[i - 6]));
                if (fsMade[i] == 0) fsErr[i] = SDL_GetError();
            }
            if (PipeWarmOff) for (int i = 0; i < fsN; i++) MakeFs(i); else System.Threading.Tasks.Parallel.For(0, fsN, MakeFs);
            for (int i = 0; i < fsN; i++) _fsVariant[i] = (SDL_GPUShader*)fsMade[i];
            for (int i = 0; i < 6; i++) if (fsMade[i] == 0) { missing = true; Error = fsErr[i]; }
            if (missing) throw new InvalidOperationException("ue2ff shaders: " + (Error ?? SDL_GetError()));
            // the cascade permutations, all made here (a first draw does not wait for one); a refused one leaves its passes
            // to the entries above (said once)
            for (int i = 6; i < fsN; i++)
                if (fsMade[i] == 0 && !_permFailSaid)
                { _permFailSaid = true; Console.Error.WriteLine($"[HP3] cascade permutation {PermNames[i - 6]} refused (its passes use the general cascade): " + fsErr[i]); }
            Console.WriteLine(FormattableString.Invariant($"[HP3] fragment entries made: {fsN} in {System.Diagnostics.Stopwatch.GetElapsedTime(sh0).TotalMilliseconds:F0} ms"));
            WarmPipelines();
            // the vertex cache's gather; a device that refuses it draws every draw by Vertices' per-draw path (said once), as
            // does HP3_VCACHE=0 (a measurement aid: the same frames without the cache, for byte comparisons)
            byte[] gc = Shaders.Load("ue2gather", "comp", fmt);
            byte[] ge = System.Text.Encoding.UTF8.GetBytes("cs_main\0");
            if (Environment.GetEnvironmentVariable("HP3_VCACHE") == "0") Console.WriteLine("[HP3] GPU vertex cache off (HP3_VCACHE=0)");
            else fixed (byte* c = gc) fixed (byte* pe = ge)
            {
                var ci = new SDL_GPUComputePipelineCreateInfo
                {
                    code_size = (nuint)gc.Length,
                    code = c,
                    entrypoint = pe,
                    format = fmt,
                    num_readonly_storage_buffers = 1 + GatherSlots,
                    num_readwrite_storage_buffers = 1,
                    num_uniform_buffers = 1,
                    threadcount_x = 64,
                    threadcount_y = 1,
                    threadcount_z = 1,
                };
                _gather = SDL_CreateGPUComputePipeline(_dev, &ci);
                // the gather's filler buffers (never read: a slot no entry of the dispatch uses)
                var fci = new SDL_GPUBufferCreateInfo { usage = SDL_GPUBufferUsageFlags.SDL_GPU_BUFFERUSAGE_COMPUTE_STORAGE_READ, size = 16 };
                for (int k = 0; k < GatherSlots && _gather != null; k++)
                    if ((_gfill[k] = (nint)SDL_CreateGPUBuffer(_dev, &fci)) == 0) { SDL_ReleaseGPUComputePipeline(_dev, _gather); _gather = null; }
            }
            if (_gather == null && Environment.GetEnvironmentVariable("HP3_VCACHE") != "0") Console.WriteLine("[HP3] GPU vertex cache off (the gather's compute pipeline refused): " + SDL_GetError());
            Surfaces(w, h);
            // A NULL stage texture: opaque black (what D3D8 drivers return for a stage without a texture).
            _black = Upload(new UE2TextureImage { D3DFormat = UE2TextureData.D3DFMT_A8R8G8B8, Width = 1, Height = 1, Mips = new[] { new byte[] { 0, 0, 0, 255 } } });
            // the cube slot (sampler 8) of a pass without a cube stage: bound, never sampled (Misc.w 0)
            _blackCube = Upload(new UE2TextureImage { D3DFormat = UE2TextureData.D3DFMT_A8R8G8B8, Width = 1, Height = 1, Faces = 6, Mips = System.Linq.Enumerable.Repeat(new byte[] { 0, 0, 0, 255 }, 6).ToArray() });
            // A stage whose texture has no pixels in the replayed list (a judge's stand-in object): a magenta / black checker,
            // so it cannot be taken for a game texture. Counted in StandInStages.
            var ck = new byte[8 * 8 * 4];
            for (int y = 0; y < 8; y++) for (int x = 0; x < 8; x++) { int i = (y * 8 + x) * 4; bool m = ((x / 2 + y / 2) & 1) == 0; ck[i] = (byte)(m ? 255 : 0); ck[i + 1] = 0; ck[i + 2] = (byte)(m ? 255 : 0); ck[i + 3] = 255; }
            _standIn = Upload(new UE2TextureImage { D3DFormat = UE2TextureData.D3DFMT_A8R8G8B8, Width = 8, Height = 8, Mips = new[] { ck } });
        }

        // The frame's colour and depth targets and the download buffer at w x h (the viewport's size).
        void Surfaces(int w, int h)
        {
            Width = w; Height = h;
            _color = Tex(SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_R8G8B8A8_UNORM, w, h, 1, SDL_GPUTextureUsageFlags.SDL_GPU_TEXTUREUSAGE_COLOR_TARGET | SDL_GPUTextureUsageFlags.SDL_GPU_TEXTUREUSAGE_SAMPLER);
            _depth = Tex(SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_D32_FLOAT, w, h, 1, SDL_GPUTextureUsageFlags.SDL_GPU_TEXTUREUSAGE_DEPTH_STENCIL_TARGET);
            var tb = new SDL_GPUTransferBufferCreateInfo { usage = SDL_GPUTransferBufferUsage.SDL_GPU_TRANSFERBUFFERUSAGE_DOWNLOAD, size = (uint)(w * h * 4) };
            _download = SDL_CreateGPUTransferBuffer(_dev, &tb);
        }

        // The viewport resized (Core's ResizeViewport: Alt+Enter): the frame's targets are made again at the new size, as D3D's
        // Reset makes the back buffer at the new mode; textures, render targets and pipelines stay. Between frames only.
        public void Resize(int w, int h)
        {
            if (w == Width && h == Height) return;
            if (_frame.Count != 0) throw new InvalidOperationException("UE2GpuDevice.Resize inside a frame");
            SDL_WaitForGPUIdle(_dev);
            SDL_ReleaseGPUTexture(_dev, _color); SDL_ReleaseGPUTexture(_dev, _depth); SDL_ReleaseGPUTransferBuffer(_dev, _download);
            _movie = null;
            Surfaces(w, h);
        }

        SDL_GPUShader* Shader(SDL_GPUShaderFormat fmt, string entry, SDL_GPUShaderStage stage, uint samplers, uint uniforms, string blob = null)
        {
            byte[] code = Shaders.Load("ue2ff", blob ?? (stage == SDL_GPUShaderStage.SDL_GPU_SHADERSTAGE_VERTEX ? "vert" : "frag"), fmt);
            byte[] e = System.Text.Encoding.UTF8.GetBytes(entry + "\0");
            fixed (byte* c = code) fixed (byte* pe = e)
            {
                var ci = new SDL_GPUShaderCreateInfo { code_size = (nuint)code.Length, code = c, entrypoint = pe, format = fmt, stage = stage, num_samplers = SetSamplers(samplers), num_uniform_buffers = uniforms };
                return SDL_CreateGPUShader(_dev, &ci);
            }
        }

        // Direct3D 12: every fragment sampler set has SetSize = 16 slots (the most a stage may have, D3D12's and SDL's), the last
        // binding repeated in the ones the shader does not read. SDL's D3D12 backend (3.5.0: ea7a2da and b733aef; upstream main
        // 2026-12-21) writes a set (a draw after a pipeline bind or a changed texture / sampler) into the command buffer's
        // sampler heap of 2048 and takes new heaps only when the index has reached 2048 (D3D12_INTERNAL_WriteGPUDescriptors):
        // the 228th set of 9 wrote 4 descriptors past the heap's end (debug layer #646), which on WARP lost parts of frames.
        // 2048 = 128 x 16, so sets of 16 end exactly there. One size for all of a command buffer's sets: another moves those
        // after it off that end, so SDL_BlitGPUTexture (a set of 1) gives way to RampPass there. The new heaps are both new
        // (the texture view heap of 65536 too: at most the gather's views and 128 sets in one). Metal and Vulkan: as the shader has.
        const uint SetSize = 16;
        uint SetSamplers(uint n) => n > 0 && Driver == "direct3d12" ? SetSize : n;
        void BindSamplers(SDL_GPURenderPass* pass, SDL_GPUTextureSamplerBinding* samplers, uint n)
        {
            var set = stackalloc SDL_GPUTextureSamplerBinding[(int)SetSize];
            uint count = SetSamplers(n);
            for (uint i = 0; i < count; i++) set[i] = samplers[Math.Min(i, n - 1)];
            SDL_BindGPUFragmentSamplers(pass, 0, set, count);
        }

        SDL_GPUTexture* Tex(SDL_GPUTextureFormat f, int w, int h, int levels, SDL_GPUTextureUsageFlags usage, bool cube = false)
        {
            var ci = new SDL_GPUTextureCreateInfo { type = cube ? SDL_GPUTextureType.SDL_GPU_TEXTURETYPE_CUBE : SDL_GPUTextureType.SDL_GPU_TEXTURETYPE_2D, format = f, usage = usage, width = (uint)w, height = (uint)h, layer_count_or_depth = cube ? 6u : 1u, num_levels = (uint)levels, sample_count = SDL_GPUSampleCount.SDL_GPU_SAMPLECOUNT_1 };
            return SDL_CreateGPUTexture(_dev, &ci);
        }

        static SDL_GPUTextureFormat Fmt(int d3d) => d3d switch
        {
            UE2TextureData.D3DFMT_A8R8G8B8 => SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_B8G8R8A8_UNORM,
            UE2TextureData.D3DFMT_DXT1 => SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_BC1_RGBA_UNORM,
            UE2TextureData.D3DFMT_DXT3 => SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_BC2_RGBA_UNORM,
            UE2TextureData.D3DFMT_DXT5 => SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_BC3_RGBA_UNORM,
            _ => throw new NotSupportedException($"D3D texture format 0x{d3d:x}"),
        };

        // A copy of an A8R8G8B8 image whose every alpha-0 texel next to (8-neighbourhood, edges clamped) a texel with alpha
        // takes those neighbours' mean colour, per mip; alpha unchanged. Cached per object and pixel array; 0 when no texel
        // changes (the draw keeps the plain upload). NOT ORIGINAL, canvas draws only (Draw).
        nint Bled(object tex, UE2TextureImage img)
        {
            if (_bled.TryGetValue(tex, out var b) && ReferenceEquals(b.Img, img)) return b.Gt;
            if (b.Gt != 0) SDL_ReleaseGPUTexture(_dev, (SDL_GPUTexture*)b.Gt);
            bool any = false;
            var mips = new byte[img.Mips.Length][];
            for (int i = 0; i < mips.Length; i++)
            {
                byte[] a = img.Mips[i], o = mips[i] = (byte[])a.Clone();
                int w = Math.Max(1, img.Width >> i), h = Math.Max(1, img.Height >> i);
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                    {
                        if (a[(y * w + x) * 4 + 3] != 0) continue;
                        int n = 0, sb = 0, sg = 0, sr = 0;
                        for (int dy = -1; dy <= 1; dy++)
                            for (int dx = -1; dx <= 1; dx++)
                            {
                                int q = (Math.Clamp(y + dy, 0, h - 1) * w + Math.Clamp(x + dx, 0, w - 1)) * 4;
                                if (a[q + 3] == 0) continue;
                                n++; sb += a[q]; sg += a[q + 1]; sr += a[q + 2];
                            }
                        if (n == 0) continue;
                        int z = (y * w + x) * 4;
                        o[z] = (byte)(sb / n); o[z + 1] = (byte)(sg / n); o[z + 2] = (byte)(sr / n);
                        any |= o[z] != a[z] || o[z + 1] != a[z + 1] || o[z + 2] != a[z + 2];
                    }
            }
            nint gt = any ? (nint)Upload(new UE2TextureImage { D3DFormat = img.D3DFormat, Width = img.Width, Height = img.Height, Mips = mips }) : 0;
            _bled[tex] = (img, gt);
            return gt;
        }

        string UploadError;   // why the last Upload returned null
        string UploadName;    // PlayBudget: what the next Upload is for (null: its size and format)
        SDL_GPUTexture* Upload(UE2TextureImage img)
        {
            var f = Fmt(img.D3DFormat);
            bool cube = img.Faces == 6;
            long up0 = System.Diagnostics.Stopwatch.GetTimestamp();
            string what = UploadName; UploadName = null;
            // a line of text drawn through the native font (UE2NativeTextChunk: its pixels are the text's, made when the text is
            // first shown) is its own kind: no list can name it before the game writes the text
            string kind = what is not null && what.StartsWith("nativetext(", StringComparison.Ordinal) ? "text lines" : "texture uploads";   // UE2NativeTextChunk.ToString
            try { return UploadNow(img, f, cube); } finally { if (what != "") HPEngine.PlayBudget.WindowFirst(kind, 1, System.Diagnostics.Stopwatch.GetElapsedTime(up0).TotalMilliseconds, what ?? $"{img.Width}x{img.Height} fmt {img.D3DFormat}"); }
        }
        SDL_GPUTexture* UploadNow(UE2TextureImage img, SDL_GPUTextureFormat f, bool cube)
        {
            if (!SDL_GPUTextureSupportsFormat(_dev, f, cube ? SDL_GPUTextureType.SDL_GPU_TEXTURETYPE_CUBE : SDL_GPUTextureType.SDL_GPU_TEXTURETYPE_2D, SDL_GPUTextureUsageFlags.SDL_GPU_TEXTUREUSAGE_SAMPLER))
                throw new NotSupportedException($"the GPU has no {f}{(cube ? " cube" : "")}");
            int levels = img.Mips.Length / img.Faces;
            var tex = Tex(f, img.Width, img.Height, levels, SDL_GPUTextureUsageFlags.SDL_GPU_TEXTUREUSAGE_SAMPLER, cube);
            // the backend refused it (issue #23: nothing said so): null to the caller, which refuses the stage with the reason
            if (tex == null) { UploadError = $"{f} {img.Width}x{img.Height} levels {levels}{(cube ? " cube" : "")}: {SDL_GetError()}"; return null; }
            int total = 0; foreach (var m in img.Mips) total += m.Length;
            var tci = new SDL_GPUTransferBufferCreateInfo { usage = SDL_GPUTransferBufferUsage.SDL_GPU_TRANSFERBUFFERUSAGE_UPLOAD, size = (uint)total };
            var tb = SDL_CreateGPUTransferBuffer(_dev, &tci);
            byte* map = tb == null ? null : (byte*)SDL_MapGPUTransferBuffer(_dev, tb, false);
            // out of memory for its upload buffer: refused with SDL's reason (it was written through a null map)
            if (map == null)
            {
                UploadError = $"{f} {img.Width}x{img.Height} levels {levels}{(cube ? " cube" : "")} upload buffer: {SDL_GetError()}";
                if (tb != null) SDL_ReleaseGPUTransferBuffer(_dev, tb);
                SDL_ReleaseGPUTexture(_dev, tex);
                return null;
            }
            int off = 0;
            foreach (var m in img.Mips) { m.CopyTo(new Span<byte>(map + off, m.Length)); off += m.Length; }
            SDL_UnmapGPUTransferBuffer(_dev, tb);
            var cmd = SDL_AcquireGPUCommandBuffer(_dev);
            var cp = SDL_BeginGPUCopyPass(cmd);
            off = 0;
            // Issue #23: D3D12 wants a block-compressed copy footprint in whole blocks (4x4), and this SDL's D3D12 backend
            // passes the region as the footprint; a DXT mip below 4 texels on a side (each DXT chain ends at 2x2 / 1x1) made
            // the command list's Close fail (E_INVALIDARG), so none of the texture's copies ran: the texture stayed zero
            // (hair alpha 0, alpha-tested away; cloaks black). On D3D12 the region is rounded up to whole blocks, as SDL does
            // itself since libsdl-org/SDL 487c3ce6c (issue 15348); Metal and Vulkan take the mip's own size. Each such mip's
            // data is one block row by one block column already (UE2TextureData.CacheMips).
            bool blocks = Driver == "direct3d12" && f is SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_BC1_RGBA_UNORM
                or SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_BC2_RGBA_UNORM or SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_BC3_RGBA_UNORM;
            for (int i = 0; i < img.Mips.Length; i++)
            {
                int w = Math.Max(1, img.Width >> i % levels), h = Math.Max(1, img.Height >> i % levels);
                if (blocks) { w = (w + 3) & ~3; h = (h + 3) & ~3; }
                var info = new SDL_GPUTextureTransferInfo { transfer_buffer = tb, offset = (uint)off };
                var reg = new SDL_GPUTextureRegion { texture = tex, mip_level = (uint)(i % levels), layer = (uint)(i / levels), w = (uint)w, h = (uint)h, d = 1 };
                SDL_UploadToGPUTexture(cp, &info, &reg, false);
                off += img.Mips[i].Length;
            }
            SDL_EndGPUCopyPass(cp);
            bool sent = SDL_SubmitGPUCommandBuffer(cmd);
            SDL_ReleaseGPUTransferBuffer(_dev, tb);
            // the copies did not run (the texture would draw as zero texels): refused with SDL's reason, as a texture not created
            if (!sent) { UploadError = $"{f} {img.Width}x{img.Height} levels {levels}{(cube ? " cube" : "")} upload: {SDL_GetError()}"; SDL_ReleaseGPUTexture(_dev, tex); return null; }
            return tex;
        }

        // counted for the run's end summary; the first of each reason also in the journal when it happens (issue #23: a
        // texture the backend refused showed nowhere during play)
        void Refuse(string why)
        {
            int n = Refused.GetValueOrDefault(why);
            Refused[why] = n + 1;
            if (n == 0 && Refused.Count <= 100) Console.WriteLine("[HP3] GPU device refused: " + why);
        }

        // D3DTADDRESS 1 WRAP, 2 MIRROR, 3 CLAMP (4 BORDER, 5 MIRRORONCE refused by the caller)
        static SDL_GPUSamplerAddressMode Addr(uint a) => a switch
        {
            1 => SDL_GPUSamplerAddressMode.SDL_GPU_SAMPLERADDRESSMODE_REPEAT,
            2 => SDL_GPUSamplerAddressMode.SDL_GPU_SAMPLERADDRESSMODE_MIRRORED_REPEAT,
            _ => SDL_GPUSamplerAddressMode.SDL_GPU_SAMPLERADDRESSMODE_CLAMP_TO_EDGE,
        };

        nint Sampler(uint u, uint v, uint bias, int anisotropy = 0)
        {
            if (_samplers.TryGetValue((u, v, bias, anisotropy), out nint s)) return s;
            var ci = new SDL_GPUSamplerCreateInfo
            {
                min_filter = SDL_GPUFilter.SDL_GPU_FILTER_LINEAR,
                mag_filter = SDL_GPUFilter.SDL_GPU_FILTER_LINEAR,
                mipmap_mode = SDL_GPUSamplerMipmapMode.SDL_GPU_SAMPLERMIPMAPMODE_LINEAR,
                address_mode_u = Addr(u),
                address_mode_v = Addr(v),
                address_mode_w = Addr(u),
                mip_lod_bias = BitConverter.UInt32BitsToSingle(bias),
                min_lod = 0,
                max_lod = 1000,
                enable_anisotropy = anisotropy > 1,
                max_anisotropy = anisotropy > 1 ? anisotropy : 0,
            };
            var made = SDL_CreateGPUSampler(_dev, &ci);
            if (made == null && anisotropy > 1)
            {
                // a device that refuses anisotropy: said once, the plain sampler instead (as HP1's renderer)
                Console.Error.WriteLine("[HP3] anisotropic sampler refused: " + SDL_GetError());
                Anisotropy = 0;
                return Sampler(u, v, bias);
            }
            return _samplers[(u, v, bias, anisotropy)] = (nint)made;
        }

        // D3DBLEND 1..10 (SRCALPHASAT and the BOTH* factors refused by the caller)
        static SDL_GPUBlendFactor Factor(uint d) => d switch
        {
            1 => SDL_GPUBlendFactor.SDL_GPU_BLENDFACTOR_ZERO,
            2 => SDL_GPUBlendFactor.SDL_GPU_BLENDFACTOR_ONE,
            3 => SDL_GPUBlendFactor.SDL_GPU_BLENDFACTOR_SRC_COLOR,
            4 => SDL_GPUBlendFactor.SDL_GPU_BLENDFACTOR_ONE_MINUS_SRC_COLOR,
            5 => SDL_GPUBlendFactor.SDL_GPU_BLENDFACTOR_SRC_ALPHA,
            6 => SDL_GPUBlendFactor.SDL_GPU_BLENDFACTOR_ONE_MINUS_SRC_ALPHA,
            7 => SDL_GPUBlendFactor.SDL_GPU_BLENDFACTOR_DST_ALPHA,
            8 => SDL_GPUBlendFactor.SDL_GPU_BLENDFACTOR_ONE_MINUS_DST_ALPHA,
            9 => SDL_GPUBlendFactor.SDL_GPU_BLENDFACTOR_DST_COLOR,
            10 => SDL_GPUBlendFactor.SDL_GPU_BLENDFACTOR_ONE_MINUS_DST_COLOR,
            _ => throw new NotSupportedException("D3DBLEND " + d),
        };

        // Pipeline per (primitive class, blending, Z, cull, fill, z-bias). D3D culls by screen winding: D3DCULL_CW (2) removes
        // clockwise triangles, D3DCULL_CCW (3) counter-clockwise ones; SDL_GPU's front face is the winding in the same
        // (D3D-like, y-up NDC) convention, so "cull CW" = front face CCW + cull back.
        const int ZBiasStep = 16;
        // THE PIPELINES ARE MADE BEFORE PLAY (DECISIONS 2026-12-23, rule 3). A pipeline is a function of its key alone, so the
        // states the game draws with are a table (Hp3/shaders/ue2ff.pipes.txt, the keys every map's census run asked for) and
        // the device makes all of them when it is created, on the pool's threads (tested on Metal and on the Deck's Vulkan;
        // SDL's header is silent on it and its Direct3D 12 code was only read: the DECISIONS entry). A key the table does not
        // hold is a MISS: made at its first draw, counted, and named in the run's "[First]" line in the table's own form, so
        // a player's log says which line to add. HP3_PIPE_WARM=0: nothing made ahead (a bench's before; every key a miss).
        static readonly bool PipeWarmOff = Environment.GetEnvironmentVariable("HP3_PIPE_WARM") == "0";
        static readonly PipeKey[] PipeTable;
        public int PipeMisses;
        static string PipeLine(PipeKey k) => $"{k.PrimClass} {(k.Blend ? 1 : 0)} {k.Src} {k.Dst} {k.ZFunc} {k.ZWrite} {k.Cull} {k.Fill} {k.ZBias} {(k.FsVariant < 6 ? "g" + k.FsVariant : PermNames[k.FsVariant - 6])}";
        static PipeKey[] ReadPipeTable()
        {
            var keys = new List<PipeKey>();
            using var st = typeof(UE2GpuDevice).Assembly.GetManifestResourceStream("HPEngine.shaders.ue2ff.pipes.txt")
                ?? throw new InvalidOperationException("no embedded table HPEngine.shaders.ue2ff.pipes.txt");
            using var rd = new System.IO.StreamReader(st);
            for (string line; (line = rd.ReadLine()) != null;)
            {
                var f = line.Split('#')[0].Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (f.Length == 0) continue;
                int fs = f.Length == 10 ? f[9].Length == 2 && f[9][0] == 'g' && f[9][1] is >= '0' and <= '5' ? f[9][1] - '0' : Array.IndexOf(PermNames, f[9]) is >= 0 and var pi ? 6 + pi : -1 : -1;
                if (fs < 0) throw new InvalidOperationException("ue2ff.pipes.txt: ten fields, the last g0..g5 or a line of ue2ff.perms.txt: " + line);
                var key = new PipeKey(int.Parse(f[0]), f[1] == "1", uint.Parse(f[2]), uint.Parse(f[3]), uint.Parse(f[4]), uint.Parse(f[5]), uint.Parse(f[6]), uint.Parse(f[7]), int.Parse(f[8]), fs);
                if (keys.Contains(key)) throw new InvalidOperationException("ue2ff.pipes.txt: a key listed twice: " + line);
                keys.Add(key);
            }
            return keys.ToArray();
        }
        void WarmPipelines()
        {
            if (PipeWarmOff) return;
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            var made = new nint[PipeTable.Length];
            System.Threading.Tasks.Parallel.For(0, PipeTable.Length, i => { if (_fsVariant[PipeTable[i].FsVariant] != null) made[i] = CreatePipeline(PipeTable[i]); });
            int n = 0;
            for (int i = 0; i < made.Length; i++) if (made[i] != 0) { _pipes[PipeTable[i]] = made[i]; n++; }
            Console.WriteLine(FormattableString.Invariant($"[HP3] pipelines made before play: {n} of the table's {PipeTable.Length} in {System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds:F0} ms"));
        }
        // A state the table does not hold is made here, inside the frame (counted, and named in the log as a table line): a
        // pipeline carries the blend, depth and cull state, so no pipeline made ahead can draw in its place.
        // The miss is named with the draw that asked for it (its vertex stream's kind and its first stage's texture): the
        // state of a pipeline is the compiled pass of that draw's material, so the name says which material the table lacks.
        nint Pipeline(PipeKey key, UE2ExecState s, UE2PassState ps)
        {
            if (_pipes.TryGetValue(key, out nint p)) return p;
            object tex0 = ps.Texture[0];
            string by = (s.Streams.Length > 0 ? s.Streams[0].Kind : "no stream") + " " + (tex0 is null ? "no texture" : ReferenceEquals(tex0, UEMaterialPass.LightmapTexture) ? "lightmap" : Label?.Invoke(tex0) ?? tex0.ToString());
            _pipeBy[key] = by;
            long pipe0 = System.Diagnostics.Stopwatch.GetTimestamp();
            p = CreatePipeline(key);
            if (p == 0) throw new InvalidOperationException("pipeline " + key + ": " + SDL_GetError());
            PipeMisses++;
            _pipesNew++; _pipesMs += System.Diagnostics.Stopwatch.GetElapsedTime(pipe0).TotalMilliseconds;
            HPEngine.PlayBudget.WindowFirst("pipelines", 1, System.Diagnostics.Stopwatch.GetElapsedTime(pipe0).TotalMilliseconds, PipeLine(key) + " # " + by);
            return _pipes[key] = p;
        }
        // The pipeline of a key (0: the device refused it, SDL_GetError). Reads only the device and the shaders: any thread.
        nint CreatePipeline(PipeKey key)
        {
            int primClass = key.PrimClass, zbias = key.ZBias, fsVariant = key.FsVariant; bool blend = key.Blend, zwrite = key.ZWrite != 0;
            uint src = key.Src, dst = key.Dst, zfunc = key.ZFunc, cull = key.Cull, fill = key.Fill;
            var attrs = stackalloc SDL_GPUVertexAttribute[12];
            int[] sizes = { 3, 3, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4 };
            uint off = 0;
            for (int i = 0; i < 12; i++)
            {
                attrs[i] = new SDL_GPUVertexAttribute
                {
                    location = (uint)i,
                    buffer_slot = 0,
                    offset = off,
                    format = sizes[i] switch { 2 => SDL_GPUVertexElementFormat.SDL_GPU_VERTEXELEMENTFORMAT_FLOAT2, 3 => SDL_GPUVertexElementFormat.SDL_GPU_VERTEXELEMENTFORMAT_FLOAT3, _ => SDL_GPUVertexElementFormat.SDL_GPU_VERTEXELEMENTFORMAT_FLOAT4 }
                };
                off += (uint)sizes[i] * 4;
            }
            var vbd = new SDL_GPUVertexBufferDescription { slot = 0, pitch = VFloats * 4, input_rate = SDL_GPUVertexInputRate.SDL_GPU_VERTEXINPUTRATE_VERTEX };
            var bs = new SDL_GPUColorTargetBlendState();
            if (blend)
            {
                bs.enable_blend = true;
                bs.color_blend_op = bs.alpha_blend_op = SDL_GPUBlendOp.SDL_GPU_BLENDOP_ADD;
                bs.src_color_blendfactor = bs.src_alpha_blendfactor = Factor(src);
                bs.dst_color_blendfactor = bs.dst_alpha_blendfactor = Factor(dst);
            }
            var ctd = new SDL_GPUColorTargetDescription { format = SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_R8G8B8A8_UNORM, blend_state = bs };
            var ci = new SDL_GPUGraphicsPipelineCreateInfo
            {
                vertex_shader = _vs,
                fragment_shader = _fsVariant[fsVariant],
                vertex_input_state = new SDL_GPUVertexInputState { vertex_buffer_descriptions = &vbd, num_vertex_buffers = 1, vertex_attributes = attrs, num_vertex_attributes = 12 },
                primitive_type = primClass switch { 1 => SDL_GPUPrimitiveType.SDL_GPU_PRIMITIVETYPE_LINELIST, 2 => SDL_GPUPrimitiveType.SDL_GPU_PRIMITIVETYPE_POINTLIST, _ => SDL_GPUPrimitiveType.SDL_GPU_PRIMITIVETYPE_TRIANGLELIST },
                rasterizer_state = new SDL_GPURasterizerState
                {
                    fill_mode = fill == 2 ? SDL_GPUFillMode.SDL_GPU_FILLMODE_LINE : SDL_GPUFillMode.SDL_GPU_FILLMODE_FILL,
                    front_face = cull == 2 ? SDL_GPUFrontFace.SDL_GPU_FRONTFACE_COUNTER_CLOCKWISE : SDL_GPUFrontFace.SDL_GPU_FRONTFACE_CLOCKWISE,
                    cull_mode = cull is 2 or 3 ? SDL_GPUCullMode.SDL_GPU_CULLMODE_BACK : SDL_GPUCullMode.SDL_GPU_CULLMODE_NONE,
                    // D3DRS_ZBIAS 0..16 pulls toward the viewer (D3D8: coplanar polygons with the higher value appear in front);
                    // what one step moves is the D3D8 driver's, not in HP3's binaries. NOT ORIGINAL, device-defined (DECISIONS
                    // 2026-12-22 "HP3 ZBIAS step"): ZBiasStep depth units a step. One unit a step lost a projector batch's
                    // shadow to the floor under it in whole frames (the two are transformed on different float paths).
                    enable_depth_bias = zbias != 0,
                    depth_bias_constant_factor = -zbias * ZBiasStep,
                },
                depth_stencil_state = new SDL_GPUDepthStencilState
                {
                    enable_depth_test = true,
                    enable_depth_write = zwrite,
                    compare_op = zfunc == 8 ? SDL_GPUCompareOp.SDL_GPU_COMPAREOP_ALWAYS : SDL_GPUCompareOp.SDL_GPU_COMPAREOP_LESS_OR_EQUAL,
                },
                target_info = new SDL_GPUGraphicsPipelineTargetInfo { color_target_descriptions = &ctd, num_color_targets = 1, depth_stencil_format = SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_D32_FLOAT, has_depth_stencil_target = true },
            };
            return (nint)SDL_CreateGPUGraphicsPipeline(_dev, &ci);
        }
        // Run log: the pipelines created since the last call and their time (the hitch line: a first draw waits for the driver).
        int _pipesNew; double _pipesMs;
        readonly Dictionary<PipeKey, string> _pipeBy = new();   // a state made in play -> the draw that asked for it
        public (int Count, double Ms) TakeNewPipelines() { var r = (_pipesNew, _pipesMs); _pipesNew = 0; _pipesMs = 0; return r; }

        static readonly HashSet<uint> Ops = new() { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 18, 19, 20, 21, 24, 25, 26 };

        public void Draw(UE2ExecState s, UE2PassState ps, in UE2DrawCall call)
        {
            uint R(int k, uint d = 0) => ps.RS.TryGetValue(k, out uint v) ? v : d;
            bool blend = R(UE2PassState.ALPHABLENDENABLE) != 0;
            uint src = R(UE2PassState.SRCBLEND, 2), dst = R(UE2PassState.DESTBLEND, 1);
            if (blend && (src is < 1 or > 10 || dst is < 1 or > 10)) { Refuse($"D3DBLEND {src}/{dst}"); return; }
            if (ps.PixelShader is not (0 or 1 or 2)) { Refuse("EPixelShader " + ps.PixelShader); return; }

            // stages: textures, samplers, ops
            var p = Rent();
            var fu = _fu; Array.Clear(fu);
            int stages = 0, cubeStage = -1;
            bool stage0Target = false;
            bool world = !(s.Streams.Length == 1 && s.Streams[0].Kind == "CanvasUtil");
            p.Canvas = !world;
            for (int k = 0; k < 8; k++)
            {
                var t = ps.TSS[k];
                uint cop = t.GetValueOrDefault(UE2PassState.COLOROP, 1u), aop = t.GetValueOrDefault(UE2PassState.ALPHAOP, 1u);
                if (ps.PixelShader == 0 && cop == 1) break;
                if (ps.PixelShader == 0 && (!Ops.Contains(cop) || !Ops.Contains(aop))) { Refuse($"texture op {cop}/{aop}"); return; }
                uint au = t.GetValueOrDefault(UE2PassState.ADDRESSU, 1u), av = t.GetValueOrDefault(UE2PassState.ADDRESSV, 1u);
                if (au is < 1 or > 3 || av is < 1 or > 3) { Refuse($"D3DTADDRESS {au}/{av}"); return; }
                object tex = ps.Texture[k];
                bool lightmap = ReferenceEquals(tex, UEMaterialPass.LightmapTexture), target = false;
                // the lightmap stage samples EnableLighting's lightmap (its texels Core composed into the frame)
                if (lightmap && (tex = s.Lightmap) is null) { Refuse("lightmap stage without an EnableLighting lightmap"); return; }
                nint gt;
                if (tex is null) gt = (nint)_black;
                else if (!_texCache.TryGetValue(tex, out gt) || !ReferenceEquals(_textures(tex), _texImage.GetValueOrDefault(tex)))
                {
                    // first use, or Core handed new pixels for the object (a procedural texture's tick): upload them
                    if (gt != 0 && gt != (nint)_standIn) { _cubes.Remove(gt); SDL_ReleaseGPUTexture(_dev, (SDL_GPUTexture*)gt); }
                    _texCache.Remove(tex);   // a refusal below must not leave the released texture cached (released again by Dispose)
                    UE2TextureImage img = _textures(tex);
                    if (img is { RenderTarget: true }) { gt = Target(tex).color; target = true; goto bound; }
                    UploadName = gt != 0 ? "" : Label?.Invoke(tex) ?? tex.ToString();   // "": new pixels of a texture already made (a procedural texture's tick), no first time
                    _texImage[tex] = img;
                    if (img is null && !_standIns) { Refuse("stage texture without pixels from Core: " + (Label?.Invoke(tex) ?? tex.ToString())); return; }
                    gt = img is null ? (nint)_standIn : (nint)Upload(img);
                    if (gt == 0) { _texImage.Remove(tex); Refuse("GPU texture not created: " + (Label?.Invoke(tex) ?? tex.ToString()) + " " + UploadError); return; }
                    if (img?.Faces == 6) _cubes.Add(gt);
                    _texCache[tex] = gt;
                }
            bound:
                if (k == 0) stage0Target = tex is not null && _textures(tex) is { RenderTarget: true };
                if (gt == (nint)_standIn) StandInStages++;
                if (_cubes.Contains(gt))
                {
                    // a cube texture: sampled through the cube slot with the stage's 3D coordinate (the face by the
                    // coordinate's major axis, D3D's rule, which SDL_GPU's backends share)
                    if (cubeStage >= 0) { Refuse("two cube textures in one pass"); return; }
                    if ((t.GetValueOrDefault(UE2PassState.TEXTURETRANSFORMFLAGS, 0u) & 0x100) != 0) { Refuse("a projected cube stage"); return; }
                    cubeStage = k; p.Tex[8] = gt; p.Smp[8] = Sampler(au, av, t.GetValueOrDefault(UE2PassState.MIPMAPLODBIAS, 0u));
                    gt = (nint)_black;
                }
                p.Tex[k] = gt;
                p.Smp[k] = Sampler(au, av, t.GetValueOrDefault(UE2PassState.MIPMAPLODBIAS, 0u), world && !lightmap && !target && tex is not null && k != cubeStage ? Anisotropy : 0);
                fu[4 * k] = cop; fu[4 * k + 1] = aop; fu[4 * k + 2] = t.GetValueOrDefault(UE2PassState.RESULTARG, 1u);
                fu[32 + 4 * k] = t.GetValueOrDefault(UE2PassState.COLORARG0, 1u); fu[32 + 4 * k + 1] = t.GetValueOrDefault(UE2PassState.COLORARG1, 2u); fu[32 + 4 * k + 2] = t.GetValueOrDefault(UE2PassState.COLORARG2, 1u);
                fu[64 + 4 * k] = t.GetValueOrDefault(UE2PassState.ALPHAARG0, 1u); fu[64 + 4 * k + 1] = t.GetValueOrDefault(UE2PassState.ALPHAARG1, 2u); fu[64 + 4 * k + 2] = t.GetValueOrDefault(UE2PassState.ALPHAARG2, 1u);
                stages = k + 1;
            }
            for (int k = stages; k < 8; k++) { fu[4 * k] = 1; fu[4 * k + 1] = 1; p.Tex[k] = (nint)_black; p.Smp[k] = Sampler(1, 1, 0); }
            if (cubeStage < 0) { p.Tex[8] = (nint)_blackCube; p.Smp[8] = Sampler(1, 1, 0); }
            bool fast = FastWords(ps.PixelShader, stages, fu);   // before the words are copied into the uniforms
            var fuf = _fuf; Array.Clear(fuf);
            Color(R(UE2PassState.TEXTUREFACTOR), fuf, 0);
            Color(R(UE2PassState.FOGCOLOR), fuf, 4);
            fuf[8] = s.FogStart; fuf[9] = s.FogEnd; fuf[10] = R(UE2PassState.FOGENABLE) != 0 ? 1 : 0;
            var fub = p.FU is { Length: var fl } && fl == fu.Length * 4 ? p.FU : new byte[fu.Length * 4];
            Buffer.BlockCopy(fu, 0, fub, 0, 96 * 4);
            Buffer.BlockCopy(fuf, 0, fub, 96 * 4, 12 * 4);
            var misc = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(fub.AsSpan(108 * 4, 16));
            misc[0] = (uint)ps.PixelShader; misc[1] = R(UE2PassState.ALPHATESTENABLE); misc[2] = R(UE2PassState.ALPHAREF); misc[3] = (uint)(cubeStage + 1);
            p.FU = fub;

            // vertex uniforms: world / view / projection, texture matrices, texcoord index and transform flags, lighting
            var vu = _vu; Array.Clear(vu);
            if (!Lighting(s, ps, vu, out string lwhy)) { Refuse(lwhy); return; }
            p.World = s.World; p.View = s.View; p.Proj = s.Projection;
            p.DebugCamera = IsIdentity(s.View) && IsIdentity(s.Projection);
            if (p.DebugCamera && !_standIns) { Refuse("draw with no view / projection set"); return; }
            for (int k = 0; k < 8; k++)
            {
                float[] m = ps.TexMatrix[k] ?? Identity;
                Array.Copy(m, 0, vu, 48 + 16 * k, 16);
                var t = ps.TSS[k];
                uint tci = t.GetValueOrDefault(UE2PassState.TEXCOORDINDEX, (uint)k), ttff = t.GetValueOrDefault(UE2PassState.TEXTURETRANSFORMFLAGS, 0u);
                if (k < stages && (tci >> 16) > 3) { Refuse("TEXCOORDINDEX generation " + (tci >> 16)); return; }
                vu[176 + 4 * k] = BitConverter.UInt32BitsToSingle(tci); vu[176 + 4 * k + 1] = BitConverter.UInt32BitsToSingle(ttff);
                vu[176 + 4 * k + 2] = BitConverter.UInt32BitsToSingle(k == cubeStage ? 1u : 0u);
            }
            if (p.VU is not { Length: var vl } || vl != vu.Length * 4) p.VU = new byte[vu.Length * 4];
            Buffer.BlockCopy(vu, 0, p.VU, 0, p.VU.Length);

            // vertices: the draw's primitives expanded into a list
            if (!Vertices(s, call, p, out int primClass, out string why)) { Refuse(why); return; }
            // NOT ORIGINAL (author 2026-12-13, DECISIONS "HP3 canvas tiles: CLAMP inside the texture"): a canvas batch
            // (FCanvasUtil's stream) samples a WRAP axis with CLAMP when every vertex's coordinate on it lies in [0,1] (no
            // repetition), so a magnified tile's edge pixel does not blend the opposite texture edge in. Sampling only.
            // And a one-stage SRCALPHA/INVSRCALPHA canvas draw whose alpha is the texture's (MODULATE / SELECTARG1 TEXTURE)
            // samples a copy whose transparent texels carry their opaque neighbours' colour (Bled), so bilinear filtering at
            // a masked tile's alpha edge does not blend the transparent texels' black in (the dark outline of the menu logo).
            if (s.Streams.Length == 1 && s.Streams[0].Kind == "CanvasUtil")
                for (int k = 0; k < stages; k++)
                {
                    var t = ps.TSS[k];
                    uint tci = t.GetValueOrDefault(UE2PassState.TEXCOORDINDEX, (uint)k);
                    if (k == cubeStage || tci > 7 || ps.TexMatrix[k] != null || t.GetValueOrDefault(UE2PassState.TEXTURETRANSFORMFLAGS, 0u) != 0) continue;
                    uint au = t.GetValueOrDefault(UE2PassState.ADDRESSU, 1u), av = t.GetValueOrDefault(UE2PassState.ADDRESSV, 1u);
                    bool inU = true, inV = true;
                    for (int i = 0, o = 14 + 4 * (int)tci; i < p.Count; i++) { float* v = Vert(p, i); inU &= v[o] is >= 0f and <= 1f; inV &= v[o + 1] is >= 0f and <= 1f; }
                    if (au == 1 && inU) au = 3;
                    if (av == 1 && inV) av = 3;
                    p.Smp[k] = Sampler(au, av, t.GetValueOrDefault(UE2PassState.MIPMAPLODBIAS, 0u));
                    uint aop = fu[4 * k + 1], aa1 = fu[64 + 4 * k + 1], aa2 = fu[64 + 4 * k + 2];
                    if (stages == 1 && blend && src == 5 && dst == 6 && ps.PixelShader == 0 && (aop == 4 && (aa1 == 2 || aa2 == 2) || aop == 2 && aa1 == 2)
                        && ps.Texture[k] is { } tex && _texImage.GetValueOrDefault(tex) is { D3DFormat: UE2TextureData.D3DFMT_A8R8G8B8, Faces: 1, RenderTarget: false } img
                        && Bled(tex, img) is var bt and not 0)
                        p.Tex[k] = bt;
                }
            p.Target = _target;
            if (_target is null && blend && src == 9 && dst == 3 && primClass == 0 && ps.PixelShader == 0 && stage0Target && !p.DebugCamera)
            { if (!ScissorOff && R(UE2PassState.FOGENABLE) == 0 && R(UE2PassState.TEXTUREFACTOR) == 0x7f7f7f) ProjectorScissor(p, ps, stages); }
            int fsv = (fast ? 4 : ps.PixelShader != 0 || stages <= 2 ? 2 : 0) + (misc[1] != 0 ? 1 : 0);   // the fragment entry (_fsVariant)
            int perm = Perm(ps.PixelShader, stages, fu, cubeStage + 1, misc[1] != 0, out var permKey);
            bool special = perm >= 0 && _fsVariant[6 + perm] != null;
            if (special) { fsv = 6 + perm; PermDraws++; } else GeneralDraws++;
            if (!special || PermCensus)
            {
                ref var seen = ref CollectionsMarshal.GetValueRefOrAddDefault(_permSeen, permKey, out bool known);
                if (!known) { seen.FU = fu[..96]; if (!special) GeneralCascades++; }
                seen.Draws++; seen.Vertices += p.Count;
            }
            var pk = new PipeKey(primClass, blend, src, dst, R(UE2PassState.ZFUNC, 4), R(UE2PassState.ZWRITEENABLE, 1), R(UE2PassState.CULLMODE, 1), R(UE2PassState.FILLMODE, 3), s.ZBias, fsv);
            p.Pipe = Pipeline(pk, s, ps);
            _frame.Add(p);
            if (fast) FixedCascadeDraws++;
            Draws++;
        }

        // NOT ORIGINAL in its scheduling only (render scheduling, CLAUDE.md §1; DECISIONS 2026-12-23 "HP3 cascade
        // permutations"): the fragment entry compiled for exactly this pass's cascade (ue2ff.hlsl fs_perm), when
        // ue2ff.perms.txt lists it: the same Arg / Combine expressions as the general entries with the pass's words as
        // compile-time constants, so a pixel does not walk the interpreter. A cascade's key: the terrain pixel shader, or the
        // stage count and per stage the two ops, the arguments those ops read (an argument an op does not read does not
        // tell two cascades apart) and the result register; the cube stage; the alpha test. HP3_PERM=0 (a measurement aid):
        // every pass through the general entries. Every run counts the draws either way and the distinct cascades the general
        // entries drew, and says so at exit ("[HP3] cascades: ..."; per window in the "[HP3perf]" lines). HP3_PERM_CENSUS=1
        // (the aid that fills the table, and what a player's log needs to tell which cascades to add): at exit one "[HP3perm]"
        // line per cascade the run drew - its draws, its vertices, its permutation or "-", then the table's line for it.
        readonly record struct PermKey(ulong S0, ulong S1, ulong S2, ulong S3, int Misc);
        static readonly bool PermOff = Environment.GetEnvironmentVariable("HP3_PERM") == "0";
        static readonly bool PermCensus = Environment.GetEnvironmentVariable("HP3_PERM_CENSUS") == "1";
        static readonly string[] PermNames;
        static readonly Dictionary<PermKey, int> PermIndex = new();
        readonly Dictionary<PermKey, (long Draws, long Vertices, uint[] FU)> _permSeen = new();   // the cascades the general entries drew; with HP3_PERM_CENSUS every cascade
        bool _permFailSaid;
        const int PermStages = 4;   // the most stages a permutation's key holds

        // which of ARG0 / ARG1 / ARG2 (bits 0..2) a D3DTEXTUREOP reads (ue2ff.hlsl Combine)
        static int ArgsRead(uint op) => op switch { 1 => 0, 2 => 2, 3 => 4, 25 or 26 => 7, _ => 6 };

        // the cascade's key from the stage words (fu as Draw fills it: Op at 4k, CArg at 32 + 4k, AArg at 64 + 4k); false
        // when no permutation can hold it (more than PermStages stages)
        static bool PermKeyOf(int pixelShader, int stages, uint[] fu, int cube, bool alphaTest, out PermKey key)
        {
            key = default;
            int misc = pixelShader | cube << 2 | (alphaTest ? 1 << 6 : 0);
            if (pixelShader != 0) { key = new PermKey(0, 0, 0, 0, misc); return true; }
            if (stages is < 1 or > PermStages) return false;
            Span<ulong> w = stackalloc ulong[PermStages];
            w.Clear();
            for (int k = 0; k < stages; k++)
            {
                uint cop = fu[4 * k], aop = fu[4 * k + 1];
                int cr = ArgsRead(cop), ar = ArgsRead(aop);
                ulong v = (cop & 0xff) | (ulong)(aop & 0xff) << 32;
                for (int j = 0; j < 3; j++)
                {
                    if ((cr >> j & 1) != 0) v |= (ulong)(fu[32 + 4 * k + j] & 0xff) << (8 + 8 * j);
                    if ((ar >> j & 1) != 0) v |= (ulong)(fu[64 + 4 * k + j] & 0xff) << (40 + 8 * j);
                }
                w[k] = v;
                if (fu[4 * k + 2] == 5) misc |= 1 << (11 + k);   // D3DTA_TEMP as the result register
            }
            key = new PermKey(w[0], w[1], w[2], w[3], misc | stages << 7);
            return true;
        }
        // the pass's permutation (an index into PermNames), -1 when the table has none for its cascade
        static int Perm(int pixelShader, int stages, uint[] fu, int cube, bool alphaTest, out PermKey key)
            => PermKeyOf(pixelShader, stages, fu, cube, alphaTest, out key) && !PermOff && PermIndex.TryGetValue(key, out int i) ? i : -1;

        // The table (Hp3/shaders/ue2ff.perms.txt, the one build.sh compiles the blobs from): a line is
        // "<name> <EPixelShader> <cube stage + 1> <alpha test> <stage> ...", a stage "COLOROP,COLORARG0,COLORARG1,COLORARG2,
        // ALPHAOP,ALPHAARG0,ALPHAARG1,ALPHAARG2,RESULTARG"; '#' starts a comment.
        static UE2GpuDevice()
        {
            var names = new List<string>();
            using (var st = typeof(UE2GpuDevice).Assembly.GetManifestResourceStream("HPEngine.shaders.ue2ff.perms.txt")
                ?? throw new InvalidOperationException("no embedded table HPEngine.shaders.ue2ff.perms.txt"))
            using (var rd = new System.IO.StreamReader(st))
                for (string line; (line = rd.ReadLine()) != null;)
                {
                    var f = line.Split('#')[0].Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    if (f.Length == 0) continue;
                    var fu = new uint[96];
                    int stages = f.Length - 4;
                    for (int k = 0; k < stages; k++)
                    {
                        var o = Array.ConvertAll(f[4 + k].Split(','), uint.Parse);
                        if (o.Length != 9) throw new InvalidOperationException("ue2ff.perms.txt: a stage has nine numbers: " + line);
                        fu[4 * k] = o[0]; fu[4 * k + 1] = o[4]; fu[4 * k + 2] = o[8];
                        for (int j = 0; j < 3; j++) { fu[32 + 4 * k + j] = o[1 + j]; fu[64 + 4 * k + j] = o[5 + j]; }
                    }
                    if (!PermKeyOf(int.Parse(f[1]), stages, fu, int.Parse(f[2]), f[3] == "1", out var key) || !PermIndex.TryAdd(key, names.Count))
                        throw new InvalidOperationException("ue2ff.perms.txt: a cascade no permutation can hold, or one listed twice: " + line);
                    names.Add(f[0]);
                }
            PermNames = names.ToArray();
            PipeTable = ReadPipeTable();
        }
        // the table's line for a cascade (without its name): the arguments its ops do not read as 0
        static string PermLine(PermKey key, uint[] fu)
        {
            int ps = key.Misc & 3, stages = key.Misc >> 7 & 15;
            var sb = new System.Text.StringBuilder($"{ps} {key.Misc >> 2 & 15} {key.Misc >> 6 & 1}");
            for (int k = 0; k < (ps != 0 ? 0 : stages); k++)
            {
                uint cop = fu[4 * k], aop = fu[4 * k + 1];
                int cr = ArgsRead(cop), ar = ArgsRead(aop);
                sb.Append($" {cop}");
                for (int j = 0; j < 3; j++) sb.Append($",{((cr >> j & 1) != 0 ? fu[32 + 4 * k + j] : 0)}");
                sb.Append($",{aop}");
                for (int j = 0; j < 3; j++) sb.Append($",{((ar >> j & 1) != 0 ? fu[64 + 4 * k + j] : 0)}");
                sb.Append($",{fu[4 * k + 2]}");
            }
            return sb.ToString();
        }

        // The fixed cascade (ue2ff.hlsl ShadeFast) when the pass's stages allow it: no terrain pixel shader, one to four stages,
        // each stage's result into CURRENT and its colour / alpha op SELECTARG1 (2), SELECTARG2 (3), MODULATE (4), MODULATE2X (5),
        // MODULATE4X (6), BLENDTEXTUREALPHA (13) (alpha also DISABLE, 1) of the sources DIFFUSE / CURRENT / TEXTURE / TFACTOR
        // (D3DTA 0..3) without COMPLEMENT / ALPHAREPLICATE. Then each stage's words (FU CArg[k].w / AArg[k].w): argument,
        // argument (4 = one), log2 of the scale, bit 8 BLENDTEXTUREALPHA. Which entry runs is render scheduling: the value is the
        // one Stage computes (ue2ff.hlsl).
        static bool FastWords(int pixelShader, int stages, uint[] fu)
        {
            if (pixelShader != 0 || stages is < 1 or > 4) return false;
            for (int k = 0; k < stages; k++)
                if (fu[4 * k + 2] != 1 || FastWord(fu[4 * k], fu, 32 + 4 * k) is not uint cw
                    || (fu[4 * k + 1] == 1 ? 0u : FastWord(fu[4 * k + 1], fu, 64 + 4 * k)) is not uint aw) return false;
                else { fu[32 + 4 * k + 3] = cw; fu[64 + 4 * k + 3] = aw; }
            return true;
        }
        // one op's word from its arguments at fu[at + 0..2] (ARG0, ARG1, ARG2); null when the op or an argument it reads is not
        // in the fixed cascade
        static uint? FastWord(uint op, uint[] fu, int at)
        {
            uint a1 = fu[at + 1], a2 = fu[at + 2];
            return op switch
            {
                2 when a1 <= 3 => a1 | 4u << 3,
                3 when a2 <= 3 => 4u | a2 << 3,
                4 or 5 or 6 when a1 <= 3 && a2 <= 3 => a1 | a2 << 3 | (op - 4) << 6,
                13 when a1 <= 3 && a2 <= 3 => a1 | a2 << 3 | 0x100u,
                _ => null,
            };
        }

        // The lighting part of the vertex uniforms (ue2ff.hlsl LitCtl..LCos, from float 208): D3DRS_LIGHTING / COLORVERTEX /
        // AMBIENT and the material sources from the pass state, the enabled device lights in camera space (View), and the
        // normal matrix (inverse transpose of World * View). A lit draw with a light whose SetLight carried no FDynamicLight
        // data is refused.
        bool Lighting(UE2ExecState s, UE2PassState ps, float[] vu, out string why)
        {
            why = null;
            uint R(int k) => ps.RS.TryGetValue(k, out uint v) ? v : 0;
            bool on = R(UE2PassState.LIGHTING) != 0;
            void U(int at, uint v) => vu[at] = BitConverter.UInt32BitsToSingle(v);
            float[] wv = _wv; Mul(s.World, s.View, wv);
            InverseTranspose3(wv, vu.AsSpan(208, 16));
            U(224, on ? 1u : 0u); U(225, R(UE2PassState.COLORVERTEX)); U(226, R(UE2PassState.DIFFUSEMATERIALSOURCE)); U(227, R(UE2PassState.AMBIENTMATERIALSOURCE));
            bool hasDif = false, hasSpe = false;
            foreach (var st in s.Streams) if (st.Components != null) foreach (var c in st.Components) { hasDif |= c.Function == 2; hasSpe |= c.Function == 3; }
            uint mask = 0;
            if (on)
                foreach (var (i, l) in s.Lights)
                {
                    if (l is null) { why = $"lit draw: device light {i} was set from an object without FDynamicLight data"; return false; }
                    mask |= 1u << i;
                    U(236 + 4 * i, (uint)l.Type);
                    vu[268 + 4 * i] = l.R; vu[268 + 4 * i + 1] = l.G; vu[268 + 4 * i + 2] = l.B; vu[268 + 4 * i + 3] = l.A;
                    Xf(s.View, l.PosX, l.PosY, l.PosZ, 1, vu.AsSpan(300 + 4 * i, 3)); vu[300 + 4 * i + 3] = l.Range;
                    Xf(s.View, l.DirX, l.DirY, l.DirZ, 0, vu.AsSpan(332 + 4 * i, 3)); vu[332 + 4 * i + 3] = l.Falloff;
                    vu[364 + 4 * i] = l.Att0; vu[364 + 4 * i + 1] = l.Att1; vu[364 + 4 * i + 2] = l.Att2; vu[364 + 4 * i + 3] = l.Theta;
                    vu[396 + 4 * i] = l.Phi;
                }
            U(228, R(UE2PassState.EMISSIVEMATERIALSOURCE)); U(229, hasDif ? 1u : 0u); U(230, hasSpe ? 1u : 0u); U(231, mask);
            Color(R(UE2PassState.AMBIENT), vu, 232);
            return true;
        }
        readonly float[] _wv = new float[16];   // Lighting's World * View (reused)
        static void Mul(float[] a, float[] b, float[] r)
        {
            for (int i = 0; i < 4; i++) for (int j = 0; j < 4; j++) { float v = 0; for (int k = 0; k < 4; k++) v += a[4 * i + k] * b[4 * k + j]; r[4 * i + j] = v; }
        }
        static void Xf(float[] m, float x, float y, float z, float w, Span<float> o)
        {
            o[0] = x * m[0] + y * m[4] + z * m[8] + w * m[12]; o[1] = x * m[1] + y * m[5] + z * m[9] + w * m[13]; o[2] = x * m[2] + y * m[6] + z * m[10] + w * m[14];
        }
        // the upper 3x3 of m inverted and transposed, as a 4x4 for row vectors (a singular matrix gives zeros), into o (16 floats)
        static void InverseTranspose3(float[] m, Span<float> o)
        {
            double a = m[0], b = m[1], c = m[2], d = m[4], e = m[5], f = m[6], g = m[8], h = m[9], k = m[10];
            double det = a * (e * k - f * h) - b * (d * k - f * g) + c * (d * h - e * g);
            double q = det == 0 ? 0 : 1 / det;
            // cofactor matrix / det = (inverse)^T
            o[0] = (float)((e * k - f * h) * q); o[1] = (float)(-(d * k - f * g) * q); o[2] = (float)((d * h - e * g) * q); o[3] = 0;
            o[4] = (float)(-(b * k - c * h) * q); o[5] = (float)((a * k - c * g) * q); o[6] = (float)(-(a * h - b * g) * q); o[7] = 0;
            o[8] = (float)((b * f - c * e) * q); o[9] = (float)(-(a * f - c * d) * q); o[10] = (float)((a * e - b * d) * q); o[11] = 0;
            o[12] = 0; o[13] = 0; o[14] = 0; o[15] = 1;
        }

        static readonly float[] Identity = { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1 };
        static bool IsIdentity(float[] m) { for (int i = 0; i < 16; i++) if (m[i] != Identity[i]) return false; return true; }
        static void Color(uint c, Span<float> o, int at) { o[at] = (c >> 16 & 0xff) / 255f; o[at + 1] = (c >> 8 & 0xff) / 255f; o[at + 2] = (c & 0xff) / 255f; o[at + 3] = (c >> 24) / 255f; }

        // A texture of the level's precache list (UE2RenderList.PrecacheTextures), made now as its first draw would make it.
        // One Core has no pixels for, a render target, or one already made: nothing (its draw decides, as before).
        public bool Precache(object tex)
        {
            if (tex is null || _texCache.ContainsKey(tex)) return false;
            UE2TextureImage img = _textures(tex);
            if (img is null || img.RenderTarget) return false;
            UploadName = Label?.Invoke(tex) ?? tex.ToString();
            nint gt = (nint)Upload(img);
            if (gt == 0) return false;
            _texImage[tex] = img;
            if (img.Faces == 6) _cubes.Add(gt);
            _texCache[tex] = gt;
            return true;
        }

        public void Flush(object cacheId)
        {
            _streamCache.Remove(cacheId); _indexCache.Remove(cacheId);
            // the vertex cache's entries built from it: released after the frame (a draw recorded this frame may use one)
            foreach (var list in _vcache.Values)
                for (int i = list.Count - 1; i >= 0; i--)
                    if (Array.IndexOf(list[i].Ids, cacheId) >= 0) { _vretire.Add(list[i]); list.RemoveAt(i); VStat[(int)VS.EvictFlush]++; }
        }
        // The level the frames came from is gone (between two frames): everything kept per object of Core's goes, on the GPU and
        // here. A texture, stream or target still in use is uploaded again by its next draw (the frame carries its data). Kept,
        // each level left its textures and vertices on the card and, through the keys, itself in memory (~200 MB a level).
        // The [Mem] line (LoadSettle.Run): what the device keeps per object of Core's, read at a level load.
        public string TextureMemory() => $"device textures {_texCache.Count}, targets {_targets.Count}, streams {_streamCache.Count}, vertex lists {_vcache.Count}";
        public void LevelGone()
        {
            foreach (nint t in _texCache.Values) if (t != (nint)_standIn) SDL_ReleaseGPUTexture(_dev, (SDL_GPUTexture*)t);
            foreach (var (_, t) in _bled.Values) if (t != 0) SDL_ReleaseGPUTexture(_dev, (SDL_GPUTexture*)t);
            foreach (var (c, d) in _targets.Values) { SDL_ReleaseGPUTexture(_dev, (SDL_GPUTexture*)c); SDL_ReleaseGPUTexture(_dev, (SDL_GPUTexture*)d); }
            _texCache.Clear(); _texImage.Clear(); _cubes.Clear(); _bled.Clear(); _targets.Clear(); _target = null;
            _streamCache.Clear(); _indexCache.Clear();
            foreach (var list in _vcache.Values) _vretire.AddRange(list);
            _vcache.Clear();
        }
        // The movie surface of the frame (D3DDrv's RenderToNative after the list: Core's UE2RenderList.MovieSurface, w x h
        // X8R8G8B8 rows) that EndFrame writes over the drawn frame: at the frame's size it replaces the frame as given; another
        // size is scaled into Core's rect (UE2RenderList.MovieRect, the 4:3 region) over black. Executed as given.
        byte[] _movie; int _movieW, _movieH; (int X, int Y, int W, int H) _movieRect;
        public void ReplaceFrame(byte[] x8r8g8b8, int w, int h, (int X, int Y, int W, int H) rect)
        {
            if (x8r8g8b8.Length != w * h * 4) throw new InvalidOperationException($"movie surface of {x8r8g8b8.Length} bytes for {w}x{h}");
            if ((w != Width || h != Height || rect != (0, 0, Width, Height)) && (rect.W <= 0 || rect.H <= 0 || rect.X < 0 || rect.Y < 0 || rect.X + rect.W > Width || rect.Y + rect.H > Height))
                throw new InvalidOperationException($"movie rect {rect} outside the {Width}x{Height} frame");
            _movie = x8r8g8b8; _movieW = w; _movieH = h; _movieRect = rect;
        }
        public void Clear(int flags, uint color, float z)
        {
            var p = Rent();
            p.ClearFlags = flags; p.ClearColor = color; p.ClearZ = z; p.Target = _target;
            _frame.Add(p);
        }

        // stable: a cached stream whose data has not changed since its first upload (the vertex cache may keep it)
        float[] StreamData(UE2VertexStream st, out bool stable)
        {
            stable = false;
            if (st.CacheId is null) return st.Data;
            // a cached stream: the device keeps what it uploaded at the last revision change (FD3DVertexStream::Cache)
            // (a new Upload array is a new upload too: the replay's ordinals restart when a judge unit resets its pool)
            bool had = _streamCache.TryGetValue(st.CacheId, out var c);
            if (!had || c.rev != st.Revision || (st.Upload != null && !ReferenceEquals(st.Upload, c.data)))
                _streamCache[st.CacheId] = c = (st.Revision, st.Upload ?? st.Data, had);
            stable = !c.dyn;
            return c.data;
        }
        ushort[] IndexData(UE2IndexBuffer ib)
        {
            if (ib.CacheId is null) return ib.Indices;
            if (!_indexCache.TryGetValue(ib.CacheId, out var c) || c.rev != ib.Revision || (ib.Indices != null && !ReferenceEquals(ib.Indices, c.idx)))
                _indexCache[ib.CacheId] = c = (ib.Revision, ib.Indices);
            return c.idx;
        }

        // A vertex before its streams: no diffuse component is opaque white, and D3D expands a texture coordinate of n < 4
        // components with 1 after the last and 0 after that: a set starts as (0, 0, 1, 0), a Float2 leaves (u, v, 1, 0), a
        // Float3 (the projector batch's projective (u, v, q)) gets w = 1
        static readonly float[] VertexStart = MakeVertexStart();
        static float[] MakeVertexStart()
        {
            var v = new float[VFloats];
            v[6] = v[7] = v[8] = v[9] = 1;
            for (int t = 0; t < 8; t++) v[14 + 4 * t + 2] = 1;
            return v;
        }
        int[] _vtx = new int[256];   // the draw's vertex indices in list order (reused)
        int[] _cDst = new int[8], _cType = new int[8];   // a stream's component destinations and types (reused)
        // a draw's uniform words before they are copied into its Pending (reused, cleared per draw)
        readonly uint[] _fu = new uint[8 * 4 * 3 + 4 * 4];
        readonly float[] _fuf = new float[16];
        readonly float[] _vu = new float[16 * 11 + 32 + 16 + 12 + 8 * 4 * 6];

        // primitive -> vertex sequence in list order (D3DPT 4 list, 5 strip with alternating winding, 6 fan, 1 points, 2 lines)
        static int SeqAt(int type, int i)
        {
            int t = i / 3, j = i % 3;
            return type switch
            {
                5 => (t & 1) == 0 ? t + j : t + (j == 0 ? 1 : j == 1 ? 0 : 2),
                6 => j == 0 ? 0 : t + j,
                _ => i,
            };
        }

        bool Vertices(UE2ExecState s, in UE2DrawCall call, Pending p, out int primClass, out string why)
        {
            p.VOff = -1; p.Count = 0; primClass = 0; why = null;
            int n = call.PrimCount;
            int len = call.Type switch { 4 or 5 or 6 => 3 * n, 1 => n, 2 => 2 * n, _ => -1 };
            if (len < 0) { why = "D3DPRIMITIVETYPE " + call.Type; return false; }
            primClass = call.Type == 2 ? 1 : call.Type == 1 ? 2 : 0;
            if (_vtx.Length < len) _vtx = new int[Math.Max(len, 2 * _vtx.Length)];
            int[] vtx = _vtx;
            if (call.Indexed)
            {
                ushort[] idx = s.IndexBuffer is null ? null : IndexData(s.IndexBuffer);
                if (idx is null) { why = "index buffer without indices"; return false; }
                int first = call.Start - s.IndexStart, bas = s.IndexBase - s.StreamBase;
                for (int i = 0; i < len; i++)
                {
                    int k = first + SeqAt(call.Type, i);
                    if ((uint)k >= (uint)idx.Length) { why = "index past the index buffer"; return false; }
                    vtx[i] = idx[k] + bas;
                }
            }
            else for (int i = 0; i < len; i++) vtx[i] = call.Start - s.StreamBase + SeqAt(call.Type, i);

            // a draw of cached streams: the stream set's vertices from the vertex cache, the draw's list as indices into them
            switch (CachedSet(s, vtx, len, out VEntry e, out why))
            {
                case -1: return false;
                case 1:
                    if ((long)len * VFloats * 4 > GatherLimit) break;   // more than one gather buffer holds: per-draw path
                    if (ListDraw(e, vtx, len, p)) return true;
                    if (_idx.Length < _idxUsed + len) Array.Resize(ref _idx, Math.Max(_idxUsed + len, 2 * _idx.Length));
                    Array.Copy(vtx, 0, _idx, _idxUsed, len);
                    p.Cache = e; p.IOff = _idxUsed; p.Count = len; _idxUsed += len;
                    return true;
            }

            // the draw's vertices at the end of the frame's buffer (kept only when the draw is not refused)
            VertexRoom(_vertsUsed + len * VFloats);
            float* verts = _verts + _vertsUsed;
            for (int i = 0; i < len; i++) VertexStart.CopyTo(new Span<float>(verts + i * VFloats, VFloats));
            foreach (var st in s.Streams)
            {
                float[] d = StreamData(st, out _);
                if (d is null) { why = $"stream {st.Kind} without data"; return false; }
                if (st.Components is null) { why = $"stream {st.Kind} without components"; return false; }
                int sf = st.Stride / 4;
                // the components' destinations, decided once per stream (the first one the per-vertex walk would refuse ends it
                // at the first vertex in range, with the same reason)
                string bad = Destinations(st.Components, out int nc);
                for (int i = 0; i < len; i++)
                {
                    int b = vtx[i] * sf;
                    if (b < 0 || b + sf > d.Length) { why = $"vertex {vtx[i]} past stream {st.Kind}"; return false; }
                    if (bad is not null) { why = bad; return false; }
                    PutVertex(verts + i * VFloats, d, b, nc, _cDst, _cType);
                }
            }
            p.Count = len;
            p.VOff = _vertsUsed; _vertsUsed += len * VFloats;
            return true;
        }

        // A stream's components' destinations in a vertex (_cDst) and types (_cType): the first nc of them, and the refusal of
        // the one after (null: every component is drawn)
        string Destinations(UE2VertexComponent[] comps, out int nc)
        {
            nc = comps.Length;
            if (_cDst.Length < nc) { _cDst = new int[nc]; _cType = new int[nc]; }
            for (int j = 0; j < nc; j++)
            {
                var c = comps[j];
                int dst = c.Function switch { 0 => 0, 1 => 3, 2 => 6, 3 => 10, >= 4 and < 12 => 14 + 4 * (c.Function - 4), _ => -1 };
                if (dst < 0) { nc = j; return "vertex component function " + c.Function; }
                if (c.Type is not (1 or 2 or 4)) { nc = j; return "vertex component type " + c.Type; }
                _cDst[j] = dst; _cType[j] = c.Type;
            }
            return null;
        }
        // one stream's components of one vertex (its floats in d from `at`) into the vertex's VFloats floats at o
        static void PutVertex(float* o, float[] d, int at, int nc, int[] cDst, int[] cType)
        {
            for (int j = 0; j < nc; j++)
            {
                float* dst = o + cDst[j];
                switch (cType[j])
                {
                    case 1: dst[0] = d[at]; dst[1] = d[at + 1]; dst[2] = d[at + 2]; if (cDst[j] >= 14) dst[3] = 1; at += 3; break;
                    case 2: dst[0] = d[at]; dst[1] = d[at + 1]; at += 2; break;
                    default:
                        {
                            uint col = BitConverter.SingleToUInt32Bits(d[at]); at++;
                            Color(col, new Span<float>(dst, 4), 0);
                            break;
                        }
                }
            }
        }
        // The draw's i-th vertex in list order, VFloats floats (a cached draw's through its index list)
        float* Vert(Pending p, int i) => p.Cache is { } c ? c.Cpu + (long)_idx[p.IOff + i] * VFloats : _verts + p.VOff + (long)i * VFloats;

        // The vertex cache (render scheduling only, CLAUDE.md §1; DECISIONS 2026-12-21 "HP3 executor GPU vertex cache"): a draw
        // whose every stream is a cached one (a cache id, data unchanged since its first upload) takes its vertices from the
        // stream set's, expanded once - the same VFloats floats per vertex Vertices writes - and kept in a GPU buffer across
        // frames (with the CPU copy the readers of a draw's vertices use, Vert), as D3D keeps a cached stream's vertex buffer.
        // The draw itself is unchanged: its list vertices are drawn non-indexed like every other draw, from the list cache
        // (ListDraw: kept from an earlier frame, or copied on the CPU from the entry) or else from the frame's gather buffer,
        // into which EndFrame's gather (ue2gather.hlsl, a compute pass) copies their words from the entry by its index list (_idx). (Drawn indexed from the entry, the shared vertices' single vertex-shader run moved terrain edge
        // pixels on Metal: not identical, see DECISIONS.) Any draw that would be refused, or whose streams are not all such, takes Vertices' per-draw path (the same
        // refusals in the same order). An entry is keyed by its streams' cache ids, data arrays, revisions, strides and
        // components; released when one of its ids is flushed, after VCacheAge frames unused, and the least recently used ones
        // first while the cache holds more than VCacheBudget bytes.
        // The list cache (render scheduling only; DECISIONS 2026-12-21 "HP3 vertex cache: list cache, batched gather"): a
        // cached draw's list vertices - the bytes the gather writes for it - kept across frames in list buffers, by the entry
        // and the draw's index list (compared whole), so a list drawn again is drawn from there with no gather: most of a
        // frame's cached draws repeat the last frame's lists (GroundsHub 89 % of the vertices, Adv1Express 99 %), and a compute
        // pass costs the GPU tens of microseconds however little it copies. A list not in the cache is copied on the CPU from
        // the entry's CPU copy into the frame's vertex upload buffer and drawn from there like a per-draw draw; when the last
        // frame drew it too, the same bytes are also uploaded into a list buffer region and it is kept. Past ListFrameLimit
        // bytes of such copies in a frame (the level's precache frame) the rest go to the gather, unkept. List buffers are
        // ListBufBytes each, at most ListBuffers; when they are full the cache is dropped at the frame's end and filled again.
        sealed class LEntry { public int[] Idx; public int Buf, Off, LastFrame; }
        // HP3_VLIST_ROOM=<bytes> (a test hook, inert unset): one list buffer of that many bytes (at most 4 MB) instead of 8 of 4 MB,
        // so that the list cache fills and is dropped (tools/hp3/vcache_campaign.sh: the drop path executes)
        static readonly int ListRoom = int.TryParse(Environment.GetEnvironmentVariable("HP3_VLIST_ROOM"), out int lr) && lr > 0 ? Math.Min(lr, 4 << 20) : 0;
        static readonly int ListBufBytes = ListRoom > 0 ? ListRoom : 4 << 20, ListBuffers = ListRoom > 0 ? 1 : 8;
        // HP3_VLIST_LIMIT=<bytes> (a test hook, inert unset): another ListFrameLimit, so that a replay's frames have list cache hits
        // and gathered draws together (the check of the gather's run tables in such frames: MixedFrames)
        static readonly int ListFrameLimit = int.TryParse(Environment.GetEnvironmentVariable("HP3_VLIST_LIMIT"), out int vl) && vl >= 0 ? vl : 4 << 20;
        public int MixedFrames;   // frames whose gather ran with list cache hits in the same frame
        // Branch counters (HP3_VCACHE_STATS=1 prints them at Dispose; vcache_campaign.sh refuses a verdict on a branch that did not
        // execute): entry hits / builds, list hits / CPU copies / kept copies, gathered draws, gather frames, evictions (flushed,
        // aged, over the budget), list cache drops (full) and forgotten lists
        enum VS { EntryHit, EntryBuild, ListHit, ListCopy, ListKept, Gathered, GatherFrame, EvictFlush, EvictAge, EvictBudget, ListDrop, ListForget, N }
        readonly long[] VStat = new long[(int)VS.N];
        readonly Dictionary<(VEntry, int, long), LEntry> _lists = new();
        HashSet<(VEntry, int, long)> _lseen = new(), _lseenNext = new();   // the lists copied in the last frame / this one
        readonly List<nint> _lb = new();   // the list buffers
        int _lbUsed;                       // bytes used in the last one
        long _listFrame; bool _listFull;
        readonly List<(int VOff, int Bytes, int Buf, int Off)> _lup = new();   // the frame's kept lists: upload buffer floats -> list buffer bytes
        bool ListDraw(VEntry e, int[] vtx, int len, Pending p)
        {
            int bytes = len * VFloats * 4;
            if (bytes > ListBufBytes) return false;
            bool copy = _listFrame + bytes <= ListFrameLimit;
            if (!copy && _lists.Count == 0) return false;   // nothing to find, no room to copy: the gather
            ulong h = 14695981039346656037UL;
            for (int i = 0; i < len; i++) h = (h ^ (uint)vtx[i]) * 1099511628211UL;
            var key = (e, len, (long)h);
            if (_lists.TryGetValue(key, out var l))
            {
                if (!vtx.AsSpan(0, len).SequenceEqual(l.Idx)) return false;   // another list with the same hash: the gather
                l.LastFrame = _vframe;
                if (_idx.Length < _idxUsed + len) Array.Resize(ref _idx, Math.Max(_idxUsed + len, 2 * _idx.Length));
                Array.Copy(vtx, 0, _idx, _idxUsed, len);   // for Vert's readers
                p.Cache = e; p.IOff = _idxUsed; p.Count = len; _idxUsed += len;
                p.LBuf = l.Buf; p.LOff = l.Off;
                VStat[(int)VS.ListHit]++;
                return true;
            }
            if (!copy) return false;
            // this frame: the list's vertices copied from the entry into the frame's upload buffer (a per-draw draw of the
            // same bytes); kept (uploaded from there into a list buffer region, EndFrame) when the last frame copied it too
            bool keep = false;
            if (!_listFull && _lseen.Contains(key))
            {
                if (_lb.Count == 0 || _lbUsed + bytes > ListBufBytes)
                {
                    if (_lb.Count == ListBuffers) _listFull = true;
                    else
                    {
                        var bci = new SDL_GPUBufferCreateInfo { usage = SDL_GPUBufferUsageFlags.SDL_GPU_BUFFERUSAGE_VERTEX, size = (uint)ListBufBytes };
                        var lb = SDL_CreateGPUBuffer(_dev, &bci);
                        if (lb == null) _listFull = true; else { _lb.Add((nint)lb); _lbUsed = 0; }
                    }
                }
                keep = !_listFull;
            }
            else _lseenNext.Add(key);
            VertexRoom(_vertsUsed + len * VFloats);
            float* verts = _verts + _vertsUsed;
            for (int i = 0; i < len; i++) Buffer.MemoryCopy(e.Cpu + (long)vtx[i] * VFloats, verts + (long)i * VFloats, VFloats * 4, VFloats * 4);
            p.Count = len; p.VOff = _vertsUsed; _vertsUsed += len * VFloats;
            _listFrame += bytes;
            VStat[(int)VS.ListCopy]++;
            if (keep)
            {
                VStat[(int)VS.ListKept]++;
                _lists[key] = new LEntry { Idx = vtx.AsSpan(0, len).ToArray(), Buf = _lb.Count - 1, Off = _lbUsed / (VFloats * 4), LastFrame = _vframe };
                _lup.Add((p.VOff, bytes, _lb.Count - 1, _lbUsed));
                _lbUsed += bytes;
            }
            return true;
        }
        // At the frame's end (after its submission): a full cache is dropped (SDL keeps a released buffer until the frames
        // using it finish); every 64 frames the lists of released entries and those unused for VCacheAge frames are forgotten
        // (their bytes stay used until the next drop).
        void ListFrameEnd()
        {
            _lup.Clear(); _listFrame = 0;
            (_lseen, _lseenNext) = (_lseenNext, _lseen); _lseenNext.Clear();
            if (_listFull)
            {
                foreach (nint b in _lb) SDL_ReleaseGPUBuffer(_dev, (SDL_GPUBuffer*)b);
                _lb.Clear(); _lists.Clear(); _lbUsed = 0; _listFull = false;
                VStat[(int)VS.ListDrop]++;
            }
            else if (_vframe % 64 == 0 && _lists.Count > 0)
            {
                List<(VEntry, int, long)> gone = null;
                foreach (var (k, l) in _lists) if (k.Item1.Cpu == null || _vframe - l.LastFrame > VCacheAge) (gone ??= new()).Add(k);
                if (gone is not null) foreach (var k in gone) { _lists.Remove(k); VStat[(int)VS.ListForget]++; }
            }
        }

        internal sealed class VEntry
        {
            public object[] Ids; public float[][] Data; public int[] Revs, Strides; public UE2VertexComponent[][] Comps;
            public float* Cpu; public SDL_GPUBuffer* Gpu; public long Bytes; public int LastFrame;
        }
        // HP3_VCACHE_BUDGET=<bytes> (a test hook, inert unset): another VCacheBudget, so that the least recently used entries are
        // released every frame (vcache_campaign.sh: the eviction path executes)
        static readonly long VCacheBudget = long.TryParse(Environment.GetEnvironmentVariable("HP3_VCACHE_BUDGET"), out long vb) && vb > 0 ? vb : 384L << 20;
        const int VCacheAge = 1800;
        readonly Dictionary<object, List<VEntry>> _vcache = new(ReferenceEqualityComparer.Instance);   // by the first stream's cache id
        readonly List<VEntry> _vretire = new();   // released at the frame's end (a draw of this frame may use them)
        long _vcacheBytes; int _vframe;
        int[] _idx = new int[1024]; int _idxUsed;   // the frame's index lists of cached draws
        // The bytes a storage buffer may have (SDL binds the whole buffer; Vulkan guarantees maxStorageBufferRange >= 2^27 and
        // lavapipe has exactly that): an entry and a gather buffer (EndFrame) stay within it; a cached draw whose list would
        // not fit one gather buffer takes the per-draw path.
        const long GatherLimit = 1L << 27;
        float[][] _sd = new float[8][];   // the draw's streams' data (reused)
        // NOT ORIGINAL bookkeeping of the frontend: arrays rewritten in place between frames (UE2Interp's slot buffers): never kept
        public Func<float[], bool> Volatile;

        // 1: the draw is cached (e: its entry), 0: not (Vertices' per-draw path), -1: refused (why: the GPU refused the entry's buffer)
        int CachedSet(UE2ExecState s, int[] vtx, int len, out VEntry e, out string why)
        {
            e = null; why = null;
            var sts = s.Streams;
            int ns = sts.Length;
            if (len == 0 || ns == 0 || _gather == null) return 0;
            int vmin = int.MaxValue, vmax = int.MinValue;
            for (int i = 0; i < len; i++) { int v = vtx[i]; if (v < vmin) vmin = v; if (v > vmax) vmax = v; }
            if (vmin < 0) return 0;
            if (_sd.Length < ns) _sd = new float[ns][];
            long nv = long.MaxValue;
            // per stream in Vertices' order (StreamData is asked for no stream that Vertices would not reach)
            for (int j = 0; j < ns; j++)
            {
                var st = sts[j];
                if (st.CacheId is null) return 0;
                float[] d = StreamData(st, out bool stable);
                if (!stable || d is null || st.Components is null || Volatile?.Invoke(d) == true) return 0;
                int sf = st.Stride / 4;
                if (sf <= 0 || Destinations(st.Components, out int nc) is not null) return 0;
                int floats = 0;
                for (int k = 0; k < nc; k++) floats += _cType[k] switch { 1 => 3, 2 => 2, _ => 1 };
                if (floats > sf || ((long)vmax + 1) * sf > d.Length) return 0;
                nv = Math.Min(nv, d.Length / sf);
                _sd[j] = d;
            }
            if (nv * VFloats * 4 > GatherLimit) return 0;
            if (!_vcache.TryGetValue(sts[0].CacheId, out var list)) _vcache[sts[0].CacheId] = list = new List<VEntry>(1);
            foreach (var c in list)
                if (Same(c, sts))
                {
                    c.LastFrame = _vframe; e = c;
                    VStat[(int)VS.EntryHit]++;
                    return 1;
                }
            e = Build(sts, (int)nv, out why);
            if (e is null) return -1;
            list.Add(e);
            VStat[(int)VS.EntryBuild]++;
            return 1;
        }
        bool Same(VEntry c, UE2VertexStream[] sts)
        {
            if (c.Ids.Length != sts.Length) return false;
            for (int j = 0; j < sts.Length; j++)
            {
                var st = sts[j];
                if (!ReferenceEquals(c.Ids[j], st.CacheId) || !ReferenceEquals(c.Data[j], _sd[j]) || c.Revs[j] != st.Revision || c.Strides[j] != st.Stride
                    || !(ReferenceEquals(c.Comps[j], st.Components) || c.Comps[j].AsSpan().SequenceEqual(st.Components))) return false;
            }
            return true;
        }
        // The stream set's nv vertices expanded (VertexStart, then each stream's components in stream order, as Vertices), and
        // uploaded into a GPU vertex buffer of their own; null with why when the GPU refuses a buffer or the upload.
        VEntry Build(UE2VertexStream[] sts, int nv, out string why)
        {
            why = null;
            int ns = sts.Length;
            long bytes = (long)nv * VFloats * 4;
            float* cpu = (float*)NativeMemory.Alloc((nuint)bytes);
            for (int v = 0; v < nv; v++) VertexStart.CopyTo(new Span<float>(cpu + (long)v * VFloats, VFloats));
            var e = new VEntry { Ids = new object[ns], Data = new float[ns][], Revs = new int[ns], Strides = new int[ns], Comps = new UE2VertexComponent[ns][], Cpu = cpu, Bytes = bytes, LastFrame = _vframe };
            for (int j = 0; j < ns; j++)
            {
                var st = sts[j];
                float[] d = _sd[j];
                e.Ids[j] = st.CacheId; e.Data[j] = d; e.Revs[j] = st.Revision; e.Strides[j] = st.Stride; e.Comps[j] = st.Components;
                int sf = st.Stride / 4;
                Destinations(st.Components, out int nc);
                for (int v = 0; v < nv; v++) PutVertex(cpu + (long)v * VFloats, d, v * sf, nc, _cDst, _cType);
            }
            var bci = new SDL_GPUBufferCreateInfo { usage = SDL_GPUBufferUsageFlags.SDL_GPU_BUFFERUSAGE_COMPUTE_STORAGE_READ, size = (uint)bytes };
            e.Gpu = SDL_CreateGPUBuffer(_dev, &bci);
            if (e.Gpu == null) { why = "GPU vertex cache buffer not created: " + SDL_GetError(); NativeMemory.Free(cpu); return null; }
            var tci = new SDL_GPUTransferBufferCreateInfo { usage = SDL_GPUTransferBufferUsage.SDL_GPU_TRANSFERBUFFERUSAGE_UPLOAD, size = (uint)bytes };
            var tb = SDL_CreateGPUTransferBuffer(_dev, &tci);
            void* map = tb == null ? null : (void*)SDL_MapGPUTransferBuffer(_dev, tb, false);
            var cmd = map == null ? null : SDL_AcquireGPUCommandBuffer(_dev);
            if (cmd == null)
            {
                why = "GPU vertex cache upload: " + SDL_GetError();
                if (map != null) SDL_UnmapGPUTransferBuffer(_dev, tb);
                if (tb != null) SDL_ReleaseGPUTransferBuffer(_dev, tb);
                SDL_ReleaseGPUBuffer(_dev, e.Gpu); NativeMemory.Free(cpu);
                return null;
            }
            Buffer.MemoryCopy(cpu, map, bytes, bytes);
            SDL_UnmapGPUTransferBuffer(_dev, tb);
            var cp = SDL_BeginGPUCopyPass(cmd);
            var sl = new SDL_GPUTransferBufferLocation { transfer_buffer = tb };
            var dr = new SDL_GPUBufferRegion { buffer = e.Gpu, size = (uint)bytes };
            SDL_UploadToGPUBuffer(cp, &sl, &dr, false);
            SDL_EndGPUCopyPass(cp);
            bool ok = SDL_SubmitGPUCommandBuffer(cmd);
            SDL_ReleaseGPUTransferBuffer(_dev, tb);
            if (!ok) { why = "GPU vertex cache upload: " + SDL_GetError(); SDL_ReleaseGPUBuffer(_dev, e.Gpu); NativeMemory.Free(cpu); return null; }
            _vcacheBytes += bytes;
            return e;
        }
        void Release(VEntry e)
        {
            if (e.Cpu == null) return;
            NativeMemory.Free(e.Cpu); e.Cpu = null;
            SDL_ReleaseGPUBuffer(_dev, e.Gpu); e.Gpu = null;
            _vcacheBytes -= e.Bytes;
        }
        // After the frame's submission (SDL releases a buffer once the GPU is done with it): the flushed entries, then those
        // unused for VCacheAge frames, then the least recently used while over VCacheBudget.
        readonly List<VEntry> _vall = new();
        void VCacheFrameEnd()
        {
            foreach (var r in _vretire) Release(r);
            _vretire.Clear();
            _vframe++;
            ListFrameEnd();
            if (_vframe % 64 != 0 && _vcacheBytes <= VCacheBudget) return;
            _vall.Clear();
            foreach (var list in _vcache.Values)
                for (int i = list.Count - 1; i >= 0; i--)
                    if (_vframe - list[i].LastFrame > VCacheAge) { Release(list[i]); list.RemoveAt(i); VStat[(int)VS.EvictAge]++; }
                    else _vall.Add(list[i]);
            if (_vcacheBytes > VCacheBudget)
            {
                _vall.Sort((a, b) => a.LastFrame.CompareTo(b.LastFrame));
                foreach (var r in _vall)
                {
                    if (_vcacheBytes <= VCacheBudget) break;
                    _vcache[r.Ids[0]].Remove(r); Release(r); VStat[(int)VS.EvictBudget]++;
                }
            }
            List<object> empty = null;
            foreach (var (k, list) in _vcache) if (list.Count == 0) (empty ??= new()).Add(k);
            if (empty is not null) foreach (var k in empty) _vcache.Remove(k);
            _vall.Clear();
        }

        // Debug camera for lists that never set a view / projection (an emitter's or a mesh's list alone: the scene sets the
        // camera, not the list): looks at the bounds of the frame's world-space positions. Not the game's camera.
        (float[] view, float[] proj) DebugCamera()
        {
            float[] lo = { float.MaxValue, float.MaxValue, float.MaxValue }, hi = { float.MinValue, float.MinValue, float.MinValue };
            foreach (var p in _frame)
                if (p.DebugCamera && p.Drawn)
                    for (int i = 0; i < p.Count; i++)
                    {
                        float* q = Vert(p, i);
                        float x = q[0], y = q[1], z = q[2], w = p.World[3] * x + p.World[7] * y + p.World[11] * z + p.World[15];
                        for (int a = 0; a < 3; a++)
                        {
                            float v = (x * p.World[a] + y * p.World[4 + a] + z * p.World[8 + a] + p.World[12 + a]) / (w == 0 ? 1 : w);
                            if (float.IsFinite(v)) { lo[a] = Math.Min(lo[a], v); hi[a] = Math.Max(hi[a], v); }
                        }
                    }
            float[] c = { (lo[0] + hi[0]) / 2, (lo[1] + hi[1]) / 2, (lo[2] + hi[2]) / 2 };
            float r = MathF.Max(1, MathF.Sqrt((hi[0] - lo[0]) * (hi[0] - lo[0]) + (hi[1] - lo[1]) * (hi[1] - lo[1]) + (hi[2] - lo[2]) * (hi[2] - lo[2])) / 2);
            float[] f = Norm(new[] { 1f, 0.6f, -0.5f });
            float[] eye = { c[0] - f[0] * 2.2f * r, c[1] - f[1] * 2.2f * r, c[2] - f[2] * 2.2f * r };
            float[] up = { 0, 0, 1 };
            float[] xa = Norm(Cross(up, f)), ya = Cross(f, xa);
            float[] view = { xa[0], ya[0], f[0], 0, xa[1], ya[1], f[1], 0, xa[2], ya[2], f[2], 0, -Dot(xa, eye), -Dot(ya, eye), -Dot(f, eye), 1 };
            float zn = r * 0.05f, zf = r * 10f, ys = 1f /* 90-degree debug fov: cot(45) */, xs = ys * Height / Width;
            float[] proj = { xs, 0, 0, 0, 0, ys, 0, 0, 0, 0, zf / (zf - zn), 1, 0, 0, -zn * zf / (zf - zn), 0 };
            return (view, proj);
        }
        static float[] Cross(float[] a, float[] b) => new[] { a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0] };
        static float Dot(float[] a, float[] b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2];
        static float[] Norm(float[] a) { float l = MathF.Sqrt(Dot(a, a)); return new[] { a[0] / l, a[1] / l, a[2] / l }; }

        // The game window: the finished frame is blitted (scaled) onto its swapchain; VSYNC, so presenting paces the caller at
        // the display rate.
        SDL_Window* _window;
        public bool ClaimWindow(SDL_Window* window)
        {
            if (!SDL_ClaimWindowForGPUDevice(_dev, window)) { Error = "SDL_ClaimWindowForGPUDevice: " + SDL_GetError(); return false; }
            SDL_SetGPUSwapchainParameters(_dev, window, SDL_GPUSwapchainComposition.SDL_GPU_SWAPCHAINCOMPOSITION_SDR, SDL_GPUPresentMode.SDL_GPU_PRESENTMODE_VSYNC);
            _window = window;
            return true;
        }
        // The swapchain acquire's wait (FramePacing.cs PresentClock, as HP1/HP2's renderer times it): on a VSYNC swapchain the
        // acquire holds the window thread until the display frees an image.
        public readonly HPEngine.PresentClock Presents = new();
        // HPENGINE_TEST_ACQUIRE_MS=<ms> (a test hook for hidden runs, which have no swapchain; inert unset): every frame's
        // acquire holds the thread that long, as the author's Steam Deck did for minutes (2026-12-22: end+present 5 ms a
        // frame instead of 1.2). It shows what the loop does while it is held, nothing about a display.
        static readonly double TestAcquireMs = double.TryParse(Environment.GetEnvironmentVariable("HPENGINE_TEST_ACQUIRE_MS"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double v) && v > 0 ? v : 0;
        void Blit(SDL_GPUCommandBuffer* cmd)
        {
            SDL_GPUTexture* sc; uint sw, sh;
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            double At(long t) => t / (double)System.Diagnostics.Stopwatch.Frequency;
            Presents.Logging = _window != null || TestAcquireMs > 0;
            if (_window == null)
            {
                if (TestAcquireMs <= 0) return;
                while (System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds < TestAcquireMs)
                    if (TestAcquireMs - System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds > 2) System.Threading.Thread.Sleep(1); else System.Threading.Thread.SpinWait(200);
                Presents.Acquired(At(t0), At(System.Diagnostics.Stopwatch.GetTimestamp()));
                return;
            }
            // The GPU probe (a measurement): had the GPU finished the previous frame by now?
            if (_newestFence && _inFlight.Count > 0)
            {
                nint newest = 0; foreach (nint f in _inFlight) newest = f;
                if (newest != 0) Presents.Gpu(SDL_QueryGPUFence(_dev, (SDL_GPUFence*)newest), (t0 - _newestSubmit) / (double)System.Diagnostics.Stopwatch.Frequency);
                t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            }
            if (!SDL_WaitAndAcquireGPUSwapchainTexture(cmd, _window, &sc, &sw, &sh) || sc == null) return;   // minimized: nothing to show
            Presents.Acquired(At(t0), At(System.Diagnostics.Stopwatch.GetTimestamp()));
            Present(cmd, sc, sw, sh, SDL_GetGPUSwapchainTextureFormat(_dev, _window));
        }

        // The device gamma ramp the display shows (Core's UEHp3Map.PresentedGammaRamp: 256 entries, the same for R, G and B),
        // null for none. It changes only what is presented, never the frame (EndFrame's pixels: the back buffer the original's
        // SHOT and ReadPixels read).
        public ushort[] GammaRamp;
        ushort[] _rampShown;
        readonly float[] _rampUniform = new float[256];
        SDL_GPUShader* _gammaVs, _gammaFs;
        SDL_GPUSampler* _gammaSampler;
        readonly Dictionary<SDL_GPUTextureFormat, nint> _gammaPipes = new();
        bool _gammaFailSaid;

        // The finished frame onto dst (w x h, stretched, linear): a plain blit, or with a gamma ramp (on Direct3D 12 always:
        // IdentityRamp) the ue2gamma pass, which maps each channel of the stretched frame through the ramp
        // (hpengine/Hp3/shaders/ue2gamma.hlsl).
        void Present(SDL_GPUCommandBuffer* cmd, SDL_GPUTexture* dst, uint w, uint h, SDL_GPUTextureFormat fmt)
        {
            if (RampPass(cmd, GammaRamp ?? BlitRamp, _color, dst, fmt, SDL_GPULoadOp.SDL_GPU_LOADOP_DONT_CARE, null)) return;
            var bi = new SDL_GPUBlitInfo
            {
                source = new SDL_GPUBlitRegion { texture = _color, w = (uint)Width, h = (uint)Height },
                destination = new SDL_GPUBlitRegion { texture = dst, w = w, h = h },
                load_op = SDL_GPULoadOp.SDL_GPU_LOADOP_DONT_CARE,
                filter = SDL_GPUFilter.SDL_GPU_FILTER_LINEAR,
            };
            SDL_BlitGPUTexture(cmd, &bi);
        }

        // The ramp SDL's plain linear blit is replaced with on Direct3D 12 (SetSamplers): entry i is i / 255, the same 8-bit
        // colours; null elsewhere.
        static readonly ushort[] IdentityRamp = Array.ConvertAll(System.Linq.Enumerable.ToArray(System.Linq.Enumerable.Range(0, 256)), i => (ushort)(i * 257));
        ushort[] BlitRamp => Driver == "direct3d12" ? IdentityRamp : null;

        // src stretched (linear) over dst, or over the viewport vp of it, through the ramp; false when there is no ramp or the
        // device refuses the pipeline.
        bool RampPass(SDL_GPUCommandBuffer* cmd, ushort[] ramp, SDL_GPUTexture* src, SDL_GPUTexture* dst, SDL_GPUTextureFormat fmt, SDL_GPULoadOp load, SDL_GPUViewport* vp)
        {
            nint pipe = ramp is null ? 0 : GammaPipe(fmt);
            if (pipe == 0) return false;
            if (!ReferenceEquals(ramp, _rampShown))
            {
                for (int i = 0; i < 256; i++) _rampUniform[i] = ramp[i] / 65535f;
                _rampShown = ramp;
            }
            var ct = new SDL_GPUColorTargetInfo { texture = dst, load_op = load, store_op = SDL_GPUStoreOp.SDL_GPU_STOREOP_STORE };
            var pass = SDL_BeginGPURenderPass(cmd, &ct, 1, null);
            if (vp != null) SDL_SetGPUViewport(pass, vp);
            SDL_BindGPUGraphicsPipeline(pass, (SDL_GPUGraphicsPipeline*)pipe);
            var tsb = new SDL_GPUTextureSamplerBinding { texture = src, sampler = _gammaSampler };
            BindSamplers(pass, &tsb, 1);
            fixed (float* u = _rampUniform) SDL_PushGPUFragmentUniformData(cmd, 0, (nint)u, 256 * 4);
            SDL_DrawGPUPrimitives(pass, 3, 1, 0, 0);
            SDL_EndGPURenderPass(pass);
            return true;
        }

        // The ue2gamma pipeline for a target format (made once per format); 0 when the device refuses it (said once: the
        // ramp is then not shown).
        nint GammaPipe(SDL_GPUTextureFormat fmt)
        {
            if (_gammaPipes.TryGetValue(fmt, out nint p)) return p;
            if (_gammaVs == null)
            {
                var sf = Shaders.Pick(SDL_GetGPUShaderFormats(_dev));
                _gammaVs = GammaShader(sf, "vert", SDL_GPUShaderStage.SDL_GPU_SHADERSTAGE_VERTEX, 0, 0);
                _gammaFs = GammaShader(sf, "frag", SDL_GPUShaderStage.SDL_GPU_SHADERSTAGE_FRAGMENT, 1, 1);
                var sci = new SDL_GPUSamplerCreateInfo
                {
                    min_filter = SDL_GPUFilter.SDL_GPU_FILTER_LINEAR,
                    mag_filter = SDL_GPUFilter.SDL_GPU_FILTER_LINEAR,
                    mipmap_mode = SDL_GPUSamplerMipmapMode.SDL_GPU_SAMPLERMIPMAPMODE_NEAREST,
                    address_mode_u = SDL_GPUSamplerAddressMode.SDL_GPU_SAMPLERADDRESSMODE_CLAMP_TO_EDGE,
                    address_mode_v = SDL_GPUSamplerAddressMode.SDL_GPU_SAMPLERADDRESSMODE_CLAMP_TO_EDGE,
                    address_mode_w = SDL_GPUSamplerAddressMode.SDL_GPU_SAMPLERADDRESSMODE_CLAMP_TO_EDGE,
                };
                _gammaSampler = SDL_CreateGPUSampler(_dev, &sci);
            }
            if (_gammaVs != null && _gammaFs != null && _gammaSampler != null)
            {
                var ctd = new SDL_GPUColorTargetDescription { format = fmt };
                var ci = new SDL_GPUGraphicsPipelineCreateInfo
                {
                    vertex_shader = _gammaVs,
                    fragment_shader = _gammaFs,
                    primitive_type = SDL_GPUPrimitiveType.SDL_GPU_PRIMITIVETYPE_TRIANGLELIST,
                    target_info = new SDL_GPUGraphicsPipelineTargetInfo { color_target_descriptions = &ctd, num_color_targets = 1 },
                };
                p = (nint)SDL_CreateGPUGraphicsPipeline(_dev, &ci);
            }
            if (p == 0 && !_gammaFailSaid) { _gammaFailSaid = true; Console.Error.WriteLine("[HP3] gamma pass refused (the device gamma ramp is not shown): " + SDL_GetError()); }
            return _gammaPipes[fmt] = p;
        }
        SDL_GPUShader* GammaShader(SDL_GPUShaderFormat fmt, string stage, SDL_GPUShaderStage st, uint samplers, uint uniforms)
        {
            byte[] code = Shaders.Load("ue2gamma", stage, fmt);
            byte[] e = System.Text.Encoding.UTF8.GetBytes((st == SDL_GPUShaderStage.SDL_GPU_SHADERSTAGE_VERTEX ? "vs_main" : "fs_main") + "\0");
            fixed (byte* c = code) fixed (byte* pe = e)
            {
                var ci = new SDL_GPUShaderCreateInfo { code_size = (nuint)code.Length, code = c, entrypoint = pe, format = fmt, stage = st, num_samplers = SetSamplers(samplers), num_uniform_buffers = uniforms };
                return SDL_CreateGPUShader(_dev, &ci);
            }
        }

        // The last finished frame as the display shows it (Present into a frame-sized target, GammaRamp applied), RGBA8 rows:
        // the check of the presented picture (--hp3-present-shot-at). Call after EndFrame.
        public byte[] PresentedPixels()
        {
            var t = Tex(SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_R8G8B8A8_UNORM, Width, Height, 1, SDL_GPUTextureUsageFlags.SDL_GPU_TEXTUREUSAGE_COLOR_TARGET);
            var cmd = SDL_AcquireGPUCommandBuffer(_dev);
            Present(cmd, t, (uint)Width, (uint)Height, SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_R8G8B8A8_UNORM);
            var cp = SDL_BeginGPUCopyPass(cmd);
            var reg = new SDL_GPUTextureRegion { texture = t, w = (uint)Width, h = (uint)Height, d = 1 };
            var info = new SDL_GPUTextureTransferInfo { transfer_buffer = _download };
            SDL_DownloadFromGPUTexture(cp, &reg, &info);
            SDL_EndGPUCopyPass(cp);
            var fence = SDL_SubmitGPUCommandBufferAndAcquireFence(cmd);
            SDL_WaitForGPUFences(_dev, true, &fence, 1);
            SDL_ReleaseGPUFence(_dev, fence);
            var rgba = new byte[Width * Height * 4];
            new ReadOnlySpan<byte>((void*)SDL_MapGPUTransferBuffer(_dev, _download, false), rgba.Length).CopyTo(rgba);
            SDL_UnmapGPUTransferBuffer(_dev, _download);
            SDL_ReleaseGPUTexture(_dev, t);
            return rgba;
        }
        // Waits until the GPU has finished every submitted command buffer (HP3_PERF: the frame's GPU time).
        public void WaitIdle() => SDL_WaitForGPUIdle(_dev);
        // The last finished frame again (between Core frames: the display's rate).
        public void PresentLast()
        {
            if (_window == null) return;
            var cmd = SDL_AcquireGPUCommandBuffer(_dev);
            Blit(cmd);
            SDL_SubmitGPUCommandBuffer(cmd);
        }

        // Draws the recorded frame into the target (cleared to clearRgba, depth 1.0), presents it on the claimed window and
        // returns its RGBA8 rows when download (else null); true when any draw used the debug camera.
        // HPENGINE_TEST_GPU_LOAD=<n> (a test hook, inert unset): n full-frame passes per frame into a scratch target no one reads
        // (the gamma pass's shader over the frame), a GPU-bound present on a fast GPU for the frame pacing check
        static readonly int TestGpuLoad = int.TryParse(Environment.GetEnvironmentVariable("HPENGINE_TEST_GPU_LOAD"), out int tl) ? tl : 0;
        SDL_GPUTexture* _loadTex; int _loadW, _loadH;
        void TestLoad(SDL_GPUCommandBuffer* cmd)
        {
            if (TestGpuLoad <= 0) return;
            const SDL_GPUTextureFormat f = SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_R8G8B8A8_UNORM;
            if (_loadTex == null || _loadW != Width || _loadH != Height)
            {
                if (_loadTex != null) SDL_ReleaseGPUTexture(_dev, _loadTex);
                _loadTex = Tex(f, Width, Height, 1, SDL_GPUTextureUsageFlags.SDL_GPU_TEXTUREUSAGE_COLOR_TARGET); _loadW = Width; _loadH = Height;
            }
            nint pipe = GammaPipe(f);
            if (pipe == 0) return;
            for (int i = 0; i < TestGpuLoad; i++)
            {
                var ct = new SDL_GPUColorTargetInfo { texture = _loadTex, load_op = SDL_GPULoadOp.SDL_GPU_LOADOP_DONT_CARE, store_op = SDL_GPUStoreOp.SDL_GPU_STOREOP_STORE };
                var pass = SDL_BeginGPURenderPass(cmd, &ct, 1, null);
                SDL_BindGPUGraphicsPipeline(pass, (SDL_GPUGraphicsPipeline*)pipe);
                var tsb = new SDL_GPUTextureSamplerBinding { texture = _color, sampler = _gammaSampler };
                BindSamplers(pass, &tsb, 1);
                fixed (float* u = _rampUniform) SDL_PushGPUFragmentUniformData(cmd, 0, (nint)u, 256 * 4);
                SDL_DrawGPUPrimitives(pass, 3, 1, 0, 0);
                SDL_EndGPURenderPass(pass);
            }
        }
        // NOT ORIGINAL in its pixels' scheduling only (render scheduling, CLAUDE.md §1; DECISIONS 2026-12-17 "HP3 shadow projector
        // scissor"): a shadow projector's modulate-2x draw (D3DBLEND DESTCOLOR / SRCCOLOR, SetProjectorMaterial [HP3 D3DDrv
        // 0x1000a420]) is limited to the screen rectangle that holds every point of its triangles whose projected stage-0
        // coordinate lies in [0,1]^2. Stage 0 samples the shadow bitmap (a render target Core cleared to 0xff808080,
        // UShadowBitmapMaterial::Get [HP3 Engine 0x104e09af]) with D3DTADDRESS_CLAMP (the material's UClampMode / VClampMode
        // TC_Clamp -> 3 in FUN_10004790 [HP3 D3DDrv 0x10004815 / 0x1000482d]), camera-space position through the stage matrix,
        // COUNT3 | PROJECTED, one mip level; outside the rectangle it reads the bitmap's edge texels and the later stages only
        // lerp toward TFACTOR 0x7f7f7f (checked: the stage ops, no fog): the pixel there stays as it was within the §1
        // tolerance as long as the edge texels are the clear's grey. That holds while the actor's blurred silhouette stays
        // ~3 texels inside the 128x128 bitmap (LightFOV framing; not provable from the code, checked on shots only, see
        // DECISIONS). Both signs of the projective divisor are kept (a point behind the projector divides into [0,1] too);
        // 2 pixels of margin. Blob shadows (Engine.BlobTexture) are NOT scissored: their low mips' edges are not neutral
        // (mip 5-7 edge 0x73..0x7d), and a far receiver samples them.
        void ProjectorScissor(Pending p, UE2PassState ps, int stages)
        {
            var t = ps.TSS[0];
            if (t.GetValueOrDefault(UE2PassState.ADDRESSU, 1u) != 3 || t.GetValueOrDefault(UE2PassState.ADDRESSV, 1u) != 3) return;
            if (t.GetValueOrDefault(UE2PassState.TEXCOORDINDEX, 0u) != 0x20000 || t.GetValueOrDefault(UE2PassState.TEXTURETRANSFORMFLAGS, 0u) != 0x103) return;
            // stage 0 SELECTARG1 TEXTURE; every later stage BLENDTEXTUREALPHA (CURRENT, TFACTOR): only lerps toward the grey
            if (t.GetValueOrDefault(UE2PassState.COLOROP, 1u) != 2 || t.GetValueOrDefault(UE2PassState.COLORARG1, 2u) != 2) return;
            for (int k = 1; k < stages; k++)
            {
                var tk = ps.TSS[k];
                if (tk.GetValueOrDefault(UE2PassState.COLOROP, 1u) != 13 || tk.GetValueOrDefault(UE2PassState.COLORARG1, 2u) != 1 || tk.GetValueOrDefault(UE2PassState.COLORARG2, 1u) != 3) return;
            }
            float[] tm = ps.TexMatrix[0], w = p.World, v = p.View, pr = p.Proj;
            if (tm is null || w is null || v is null || pr is null || p.Count % 3 != 0) return;
            double minX = double.PositiveInfinity, minY = double.PositiveInfinity, maxX = double.NegativeInfinity, maxY = double.NegativeInfinity;
            // a triangle cut by six planes has at most nine corners: the two polygons live on the stack (x, y, z per corner)
            Span<double> tri = stackalloc double[12];
            Span<double> a = stackalloc double[3 * 12], b = stackalloc double[3 * 12];
            for (int i = 0; i < p.Count; i += 3)
            {
                for (int k = 0; k < 3; k++)
                {
                    float* q = Vert(p, i + k);
                    double x = q[0], y = q[1], z = q[2];
                    double wx = x * w[0] + y * w[4] + z * w[8] + w[12], wy = x * w[1] + y * w[5] + z * w[9] + w[13], wz = x * w[2] + y * w[6] + z * w[10] + w[14];
                    tri[4 * k] = wx * v[0] + wy * v[4] + wz * v[8] + v[12];
                    tri[4 * k + 1] = wx * v[1] + wy * v[5] + wz * v[9] + v[13];
                    tri[4 * k + 2] = wx * v[2] + wy * v[6] + wz * v[10] + v[14];
                    tri[4 * k + 3] = 1;
                }
                for (int sign = -1; sign <= 1; sign += 2)
                {
                    int na = 3, nb;
                    for (int k = 0; k < 3; k++) { a[3 * k] = tri[4 * k]; a[3 * k + 1] = tri[4 * k + 1]; a[3 * k + 2] = tri[4 * k + 2]; }
                    // the stage coordinate t = (P, 1) * TexM: u = t.x / t.z, v = t.y / t.z in [0,1] <=> sign*t.x, sign*(t.z - t.x),
                    // sign*t.y, sign*(t.z - t.y), sign*t.z all >= 0 for one sign; then in front of the camera (clip w > 0)
                    for (int plane = 0; plane < 6 && na > 0; plane++)
                    {
                        nb = 0;
                        for (int e = 0; e < na; e++)
                        {
                            int e1 = (e + 1) % na;
                            double c00 = a[3 * e], c01 = a[3 * e + 1], c02 = a[3 * e + 2], c10 = a[3 * e1], c11 = a[3 * e1 + 1], c12 = a[3 * e1 + 2];
                            double f0 = Plane(c00, c01, c02, plane, sign), f1 = Plane(c10, c11, c12, plane, sign);
                            if (f0 >= 0) { b[3 * nb] = c00; b[3 * nb + 1] = c01; b[3 * nb + 2] = c02; nb++; }
                            if (f0 >= 0 != f1 >= 0)
                            {
                                double q = f0 / (f0 - f1);
                                b[3 * nb] = c00 + (c10 - c00) * q; b[3 * nb + 1] = c01 + (c11 - c01) * q; b[3 * nb + 2] = c02 + (c12 - c02) * q; nb++;
                            }
                        }
                        Span<double> t2 = a; a = b; b = t2; na = nb;
                    }
                    for (int e = 0; e < na; e++)
                    {
                        double c0 = a[3 * e], c1 = a[3 * e + 1], c2 = a[3 * e + 2];
                        double cx = c0 * pr[0] + c1 * pr[4] + c2 * pr[8] + pr[12], cy = c0 * pr[1] + c1 * pr[5] + c2 * pr[9] + pr[13];
                        double cw = c0 * pr[3] + c1 * pr[7] + c2 * pr[11] + pr[15];
                        double sx = (cx / cw * 0.5 + 0.5) * Width, sy = (0.5 - cy / cw * 0.5) * Height;
                        minX = Math.Min(minX, sx); maxX = Math.Max(maxX, sx); minY = Math.Min(minY, sy); maxY = Math.Max(maxY, sy);
                    }
                }
            }
            double Plane(double c0, double c1, double c2, int plane, int sign)
            {
                double tx = c0 * tm[0] + c1 * tm[4] + c2 * tm[8] + tm[12], ty = c0 * tm[1] + c1 * tm[5] + c2 * tm[9] + tm[13];
                double tz = c0 * tm[2] + c1 * tm[6] + c2 * tm[10] + tm[14];
                return plane switch
                {
                    0 => sign * tx,
                    1 => sign * (tz - tx),
                    2 => sign * ty,
                    3 => sign * (tz - ty),
                    4 => sign * tz,
                    _ => c0 * pr[3] + c1 * pr[7] + c2 * pr[11] + pr[15] - 1e-6,
                };
            }
            if (double.IsPositiveInfinity(minX)) { p.SX = p.SY = 0; p.SW = p.SH = -1; return; }   // nothing reaches [0,1]^2: no pixel
            int x0 = (int)Math.Max(0, Math.Floor(Math.Max(-1e9, minX)) - 2), y0 = (int)Math.Max(0, Math.Floor(Math.Max(-1e9, minY)) - 2);
            int x1 = (int)Math.Min(Width, Math.Ceiling(Math.Min(1e9, maxX)) + 2), y1 = (int)Math.Min(Height, Math.Ceiling(Math.Min(1e9, maxY)) + 2);
            if (x1 <= x0 || y1 <= y0) { p.SX = p.SY = 0; p.SW = p.SH = -1; return; }
            p.SX = x0; p.SY = y0; p.SW = x1 - x0; p.SH = y1 - y0;
        }
        // HP3_SCISSOR=0 (a measurement aid): no projector scissor
        static readonly bool ScissorOff = Environment.GetEnvironmentVariable("HP3_SCISSOR") == "0";
        static readonly bool PassLog = Environment.GetEnvironmentVariable("HP3_PASS_LOG") == "1";
        // HP3_PASS_ORDER=0 (a measurement aid): the draws in recorded order
        static readonly bool PassOrderOff = Environment.GetEnvironmentVariable("HP3_PASS_ORDER") == "0";

        // NOT ORIGINAL in its scheduling only (render scheduling, CLAUDE.md §1; DECISIONS 2026-12-21 "HP3 render target runs
        // drawn early"): the frame's items in the order EndFrame draws them. A run (the items one after another on one target,
        // its Clears included) on a Core render target moves before the runs ahead of it as far as no data passes between
        // them: not past a run on the same target (that target's draws and Clears keep their order), a run that samples its
        // target (that draw keeps the texels it saw) or a run on a target it samples (it keeps the texels it saw). Every draw
        // then reads the same texels and blends onto the same pixels as in the recorded order, so every target ends with the
        // same bytes; the frame's own target is never sampled. A shadow projector's bitmap is drawn (128x128, and its blur)
        // between the frame's draws (UShadowBitmapMaterial::Get as the projector is drawn); moved ahead, the frame's runs
        // between them join into one pass instead of a store and load of the whole frame (colour and depth: 47 MB at
        // 3024x1964) around each shadow.
        readonly List<Pending> _order = new();
        readonly List<(int Start, int End)> _runs = new(), _placed = new();
        List<Pending> PassOrder()
        {
            if (PassOrderOff) return _frame;
            _runs.Clear(); _placed.Clear(); _order.Clear();
            for (int i = 0; i < _frame.Count;)
            {
                int j = i + 1;
                while (j < _frame.Count && ReferenceEquals(_frame[j].Target, _frame[i].Target)) j++;
                _runs.Add((i, j)); i = j;
            }
            foreach (var x in _runs)
            {
                int at = _placed.Count;
                if (_frame[x.Start].Target is { } xt)
                {
                    nint xc = Target(xt).color;
                    for (; at > 0; at--)
                    {
                        var y = _placed[at - 1];
                        object yt = _frame[y.Start].Target;
                        if (ReferenceEquals(yt, xt) || Samples(y, xc) || yt is not null && Samples(x, Target(yt).color)) break;
                    }
                }
                _placed.Insert(at, x);
            }
            foreach (var (s, e) in _placed) for (int i = s; i < e; i++) _order.Add(_frame[i]);
            return _order;
        }
        // a draw of the run samples the texture
        bool Samples((int Start, int End) run, nint tex)
        {
            for (int i = run.Start; i < run.End; i++)
            {
                var p = _frame[i];
                if (p.Drawn) for (int k = 0; k < 9; k++) if (p.Tex[k] == tex) return true;
            }
            return false;
        }
        // The gather's dispatches (ue2gather.hlsl): per gather buffer (chunk), the runs of cached draws (consecutive draws of one
        // entry whose index lists and gather ranges follow each other), their entries GatherSlots at a time in order of first
        // use, a dispatch per such group with its run table appended to _idx. An entry keeps its slot while it stays bound
        // within the compute pass and never sits in two slots (SDL's D3D12 backend moves a buffer's resource state per slot it
        // enters and leaves); an unused slot holds its own filler buffer (_gfill). Render scheduling only.
        const int GatherSlots = 7;
        readonly nint[] _gfill = new nint[GatherSlots];
        struct GDisp { public int Chunk, Table, Runs; public uint Words; }
        readonly List<GDisp> _gdisp = new();
        readonly List<VEntry> _gslots = new();   // GatherSlots per dispatch (null: the slot's filler)
        readonly List<(VEntry E, int IOff, int Out, int Count)> _gruns = new();
        readonly List<VEntry> _gents = new();
        readonly VEntry[] _gbound = new VEntry[GatherSlots];
        void GatherPlan(int chunks)
        {
            _gdisp.Clear(); _gslots.Clear();
            for (int c = 0; c < chunks; c++)
            {
                _gruns.Clear(); _gents.Clear(); Array.Clear(_gbound);
                foreach (var p in _frame)
                {
                    if (p.Cache is null || p.LBuf >= 0 || p.GChunk != c) continue;   // a list cache hit has no gather slot (GChunk / GOff unset)
                    if (_gruns.Count > 0 && _gruns[^1] is var r && r.E == p.Cache && r.IOff + r.Count == p.IOff && r.Out + r.Count * VFloats == p.GOff * VFloats)
                        _gruns[^1] = (r.E, r.IOff, r.Out, r.Count + p.Count);
                    else _gruns.Add((p.Cache, p.IOff, p.GOff * VFloats, p.Count));
                    if (!_gents.Contains(p.Cache)) _gents.Add(p.Cache);
                }
                for (int b = 0; b < _gents.Count; b += GatherSlots)
                {
                    int n = Math.Min(GatherSlots, _gents.Count - b);
                    // the group's entries already bound keep their slots, the others take slots whose entry is not in the group
                    var slots = new int[n];
                    for (int j = 0; j < n; j++) slots[j] = Array.IndexOf(_gbound, _gents[b + j]);
                    for (int j = 0; j < n; j++)
                    {
                        if (slots[j] >= 0) continue;
                        int k = 0;
                        while (_gbound[k] is { } o && _gents.IndexOf(o, b, n) >= 0) k++;
                        _gbound[k] = _gents[b + j]; slots[j] = k;
                    }
                    int table = _idxUsed, runs = 0; uint words = 0;
                    foreach (var (e, ioff, o, count) in _gruns)
                    {
                        int j = _gents.IndexOf(e, b, n);
                        if (j < 0) continue;
                        if (_idx.Length < _idxUsed + 4) Array.Resize(ref _idx, Math.Max(_idxUsed + 4, 2 * _idx.Length));
                        _idx[_idxUsed] = (int)words; _idx[_idxUsed + 1] = ioff; _idx[_idxUsed + 2] = o; _idx[_idxUsed + 3] = slots[j - b];
                        _idxUsed += 4; runs++; words += (uint)(count * VFloats);
                    }
                    _gdisp.Add(new GDisp { Chunk = c, Table = table, Runs = runs, Words = words });
                    for (int k = 0; k < GatherSlots; k++) _gslots.Add(_gbound[k]);
                }
            }
        }
        // The frame's index lists (the gather's storage buffer I) and their upload buffer, kept across frames and grown as the
        // vertex ones (cycled, so a frame in flight keeps the buffer it read; given back as they are when a frame needs less
        // than a quarter of one over ShrinkFloor): _idx written into the mapped upload buffer; the reason when the GPU refuses one.
        SDL_GPUBuffer* _ib; SDL_GPUTransferBuffer* _itb; uint _ibCap;
        // the frame's gather buffers (EndFrame): the cached draws' vertices in draw order, a new buffer where the next draw's
        // would pass GatherLimit; grown and given back as the vertex buffer
        readonly List<nint> _gb = new(); readonly List<uint> _gbCap = new();
        string IndexUpload()
        {
            uint need = (uint)_idxUsed * 4u;
            bool shrink = _ibCap > ShrinkFloor && need < _ibCap / 4;
            if (need > _ibCap || shrink)
            {
                uint cap = shrink ? Math.Max(2 * need, 1u << 16) : Math.Max(need, Math.Max(2 * _ibCap, 1u << 16));
                if (_ib != null) SDL_ReleaseGPUBuffer(_dev, _ib);
                if (_itb != null) SDL_ReleaseGPUTransferBuffer(_dev, _itb);
                _itb = null; _ibCap = 0;
                var bci = new SDL_GPUBufferCreateInfo { usage = SDL_GPUBufferUsageFlags.SDL_GPU_BUFFERUSAGE_COMPUTE_STORAGE_READ, size = cap };
                _ib = SDL_CreateGPUBuffer(_dev, &bci);
                if (_ib == null) return "frame index list buffer not created: " + SDL_GetError();
                var tci = new SDL_GPUTransferBufferCreateInfo { usage = SDL_GPUTransferBufferUsage.SDL_GPU_TRANSFERBUFFERUSAGE_UPLOAD, size = cap };
                _itb = SDL_CreateGPUTransferBuffer(_dev, &tci);
                if (_itb == null) { SDL_ReleaseGPUBuffer(_dev, _ib); _ib = null; return "frame index list upload buffer not created: " + SDL_GetError(); }
                _ibCap = cap;
            }
            int* m = (int*)SDL_MapGPUTransferBuffer(_dev, _itb, true);
            if (m == null) return "frame index list upload buffer map: " + SDL_GetError();
            new ReadOnlySpan<int>(_idx, 0, _idxUsed).CopyTo(new Span<int>(m, _idxUsed));
            SDL_UnmapGPUTransferBuffer(_dev, _itb);
            return null;
        }
        int _endFrames;
        const int MaxFramesInFlight = 2;
        readonly Queue<nint> _inFlight = new();   // the fences of the frames submitted by EndFrame, oldest first
        bool _newestFence; long _newestSubmit;   // the newest of them is the previous frame's, for the GPU probe (PresentClock.Gpu)
        public byte[] EndFrame(uint clearRgba, out bool debugCamera, bool download = true)
        {
            debugCamera = _frame.Exists(p => p.DebugCamera);
            var (dv, dp) = debugCamera ? DebugCamera() : (null, null);
            int total = 0; foreach (var p in _frame) if (p.Cache is null) total += p.Count * VFloats * 4;
            float* written = _verts;   // the mapped upload buffer (null: no draw this frame mapped it)
            VertexUnmap();
            // the cached draws' vertices, in draw order, in the frame's gather buffers (vertex buffers of their own, each bound
            // whole by a compute pass, so at most GatherLimit bytes: GChunk, GOff), and the gather's dispatches (GatherPlan)
            var gNeed = new List<long>();
            foreach (var p in _frame)
                if (p.Cache is not null && p.LBuf < 0)
                {
                    long bytes = (long)p.Count * VFloats * 4;
                    if (gNeed.Count == 0 || gNeed[^1] + bytes > GatherLimit) gNeed.Add(0);
                    p.GChunk = gNeed.Count - 1; p.GOff = (int)(gNeed[^1] / (VFloats * 4)); gNeed[^1] += bytes;
                }
            GatherPlan(gNeed.Count);
            if (gNeed.Count > 0 && _frame.Exists(p => p.LBuf >= 0)) MixedFrames++;
            if (gNeed.Count > 0) { VStat[(int)VS.GatherFrame]++; foreach (var p in _frame) if (p.Cache is not null && p.LBuf < 0) VStat[(int)VS.Gathered]++; }
            // the gathered draws' index lists and the run tables (_idx) into the frame's index upload buffer; a buffer the GPU
            // refuses refuses them
            if (gNeed.Count > 0 && IndexUpload() is string iwhy)
            {
                foreach (var p in _frame) if (p.Cache is not null && p.LBuf < 0) { Refuse(iwhy); p.Cache = null; }
                gNeed.Clear(); _gdisp.Clear();
            }
            _frame.RemoveAll(p => p.ClearFlags == 0 && !p.Drawn);
            bool gather = gNeed.Count > 0;
            // A frame far smaller than the buffers (the frames after a level's precache frame: Adv1Express 265 MB, then a few
            // MB) gives them back: SDL cycles each per frame in flight, so their size is held once per frame in flight for
            // as long as they live (issue #23's WARP run ran out of memory). The upload buffer is made again at the next
            // frame's first draw (VertexRoom) once this frame's upload is recorded, the vertex and gather buffers below (the
            // index list buffer in IndexUpload; a gather buffer this frame does not use counts as needing nothing). Render
            // scheduling only.
            bool shrink = _vbCap > ShrinkFloor && (uint)total < _vbCap / 4, shrinkUpload = _vtbCap > ShrinkFloor && (uint)total < _vtbCap / 4;
            _target = null;   // each frame starts on the viewport (UD3DRenderDevice::Lock)
            SDL_GPUBuffer* vb = null;
            var cmd = SDL_AcquireGPUCommandBuffer(_dev);
            if (total > 0)
            {
                if ((uint)total > _vbCap || shrink)
                {
                    if (_vb != null) SDL_ReleaseGPUBuffer(_dev, _vb);
                    _vbCap = shrink ? 2 * (uint)total : Math.Max((uint)total, 2 * _vbCap);
                    var bci = new SDL_GPUBufferCreateInfo { usage = SDL_GPUBufferUsageFlags.SDL_GPU_BUFFERUSAGE_VERTEX, size = _vbCap };
                    _vb = SDL_CreateGPUBuffer(_dev, &bci);
                    if (_vb == null) throw new InvalidOperationException("frame vertex buffer: " + SDL_GetError());
                }
                vb = _vb;
            }
            for (int c = 0; c < Math.Max(gNeed.Count, _gb.Count); c++)
            {
                long need = c < gNeed.Count ? gNeed[c] : 0;
                if (c == _gb.Count) { _gb.Add(0); _gbCap.Add(0); }
                bool shrinkGather = _gbCap[c] > ShrinkFloor && need < _gbCap[c] / 4;
                if (need > _gbCap[c] || shrinkGather)
                {
                    uint cap = (uint)Math.Min(GatherLimit, shrinkGather ? 2 * need : Math.Max(need, 2L * _gbCap[c]));
                    if (_gb[c] != 0) SDL_ReleaseGPUBuffer(_dev, (SDL_GPUBuffer*)_gb[c]);
                    _gb[c] = 0; _gbCap[c] = 0;
                    if (need == 0) continue;
                    // written by the gather's compute pass, read as the cached draws' vertex buffer
                    var bci = new SDL_GPUBufferCreateInfo { usage = SDL_GPUBufferUsageFlags.SDL_GPU_BUFFERUSAGE_VERTEX | SDL_GPUBufferUsageFlags.SDL_GPU_BUFFERUSAGE_COMPUTE_STORAGE_WRITE, size = cap };
                    var gb = SDL_CreateGPUBuffer(_dev, &bci);
                    if (gb == null) throw new InvalidOperationException("frame gather buffer: " + SDL_GetError());
                    _gb[c] = (nint)gb; _gbCap[c] = cap;
                }
            }
            if (total > 0 || gather)
            {
                var cp = SDL_BeginGPUCopyPass(cmd);
                if (total > 0)
                {
                    int off = 0;
                    foreach (var p in _frame) if (p.VOff >= 0) { if (p.VOff != off) throw new InvalidOperationException("frame vertices not contiguous"); off += p.Count * VFloats; }
                    if (written == null) throw new InvalidOperationException("frame vertices without a mapped upload buffer");
                    // the draws' vertices, in draw order from 0 (Vertices wrote them into the mapped upload buffer)
                    var sl = new SDL_GPUTransferBufferLocation { transfer_buffer = _vtb };
                    var dr = new SDL_GPUBufferRegion { buffer = vb, size = (uint)total };
                    SDL_UploadToGPUBuffer(cp, &sl, &dr, true);
                    // the frame's new lists into their list buffer regions (not cycled: the regions other frames draw from stay)
                    foreach (var (voff, bytes, buf, loff) in _lup)
                    {
                        var lsl = new SDL_GPUTransferBufferLocation { transfer_buffer = _vtb, offset = (uint)voff * 4 };
                        var ldr = new SDL_GPUBufferRegion { buffer = (SDL_GPUBuffer*)_lb[buf], offset = (uint)loff, size = (uint)bytes };
                        SDL_UploadToGPUBuffer(cp, &lsl, &ldr, false);
                    }
                }
                if (gather)
                {
                    var isl = new SDL_GPUTransferBufferLocation { transfer_buffer = _itb };
                    var idr = new SDL_GPUBufferRegion { buffer = _ib, size = (uint)_idxUsed * 4 };
                    SDL_UploadToGPUBuffer(cp, &isl, &idr, true);
                }
                SDL_EndGPUCopyPass(cp);
            }
            if (shrinkUpload) { SDL_ReleaseGPUTransferBuffer(_dev, _vtb); _vtb = null; _vtbCap = 0; }
            // the gather (ue2gather.hlsl): each cached draw's list vertices copied from its entry into its gather buffer at
            // GOff, before the render passes read them; a compute pass per gather buffer (cycled: a frame in flight keeps the
            // one it reads), GatherPlan's dispatches
            var ro = stackalloc SDL_GPUBuffer*[1 + GatherSlots];
            var gu = stackalloc uint[4];
            ro[0] = _ib;
            for (int c = 0, d = 0; c < gNeed.Count; c++)
            {
                var rw = new SDL_GPUStorageBufferReadWriteBinding { buffer = (SDL_GPUBuffer*)_gb[c], cycle = true };
                var cpass = SDL_BeginGPUComputePass(cmd, null, 0, &rw, 1);
                SDL_BindGPUComputePipeline(cpass, _gather);
                for (; d < _gdisp.Count && _gdisp[d].Chunk == c; d++)
                {
                    var g = _gdisp[d];
                    for (int k = 0; k < GatherSlots; k++) ro[1 + k] = _gslots[d * GatherSlots + k] is { } se ? se.Gpu : (SDL_GPUBuffer*)_gfill[k];
                    SDL_BindGPUComputeStorageBuffers(cpass, 0, ro, 1 + GatherSlots);
                    uint groups = Math.Min((g.Words + 63) / 64, 65535u);
                    gu[0] = (uint)g.Table; gu[1] = (uint)g.Runs; gu[2] = g.Words; gu[3] = groups * 64;
                    SDL_PushGPUComputeUniformData(cmd, 0, (nint)gu, 16);
                    SDL_DispatchGPUCompute(cpass, groups, 1, 1);
                }
                SDL_EndGPUComputePass(cpass);
            }
            // the pass's attachments (on the stack: Begin / End below reach them through their pointers)
            var color = stackalloc SDL_GPUColorTargetInfo[1];
            *color = new SDL_GPUColorTargetInfo
            {
                texture = _color,
                load_op = SDL_GPULoadOp.SDL_GPU_LOADOP_CLEAR,
                store_op = SDL_GPUStoreOp.SDL_GPU_STOREOP_STORE,
                clear_color = new SDL_FColor { r = (clearRgba >> 24) / 255f, g = (clearRgba >> 16 & 0xff) / 255f, b = (clearRgba >> 8 & 0xff) / 255f, a = (clearRgba & 0xff) / 255f },
            };
            var depth = stackalloc SDL_GPUDepthStencilTargetInfo[1];
            *depth = new SDL_GPUDepthStencilTargetInfo { texture = _depth, clear_depth = 1, load_op = SDL_GPULoadOp.SDL_GPU_LOADOP_CLEAR, store_op = SDL_GPUStoreOp.SDL_GPU_STOREOP_STORE, stencil_load_op = SDL_GPULoadOp.SDL_GPU_LOADOP_DONT_CARE, stencil_store_op = SDL_GPUStoreOp.SDL_GPU_STOREOP_DONT_CARE };
            // The render passes (render scheduling only, no pixel changes): a pass begins at the first draw after a target
            // change or a Clear, with the Clears since then folded into its load ops (a Clear between draws, or a target set
            // and left with no draw, no longer costs an empty pass - each a load and store of the whole target on a tiled
            // GPU; Clears one after another fold into one); Clears not followed by a draw on their target are still
            // executed by a pass of their own, except the frame's own target's: they wait for its next run (nothing samples
            // the frame's colour or depth). The draws run in PassOrder's order. The frame's depth is not stored by its last
            // pass: no later pass or read uses it (the next frame clears it, and the download, PresentLast and the movie
            // read the colour only); nor is a frame pass's colour or depth that a Clear before the frame's next draw clears.
            var draws = PassOrder();
            SDL_GPURenderPass* pass = null;
            bool clearPending = true;   // the load ops hold a Clear not yet executed (at first: the frame's own clear)
            object cur = null;
            // the frame target's Clears held while another target's run is drawn (see above)
            bool held = false; var heldColorOp = SDL_GPULoadOp.SDL_GPU_LOADOP_LOAD; var heldDepthOp = heldColorOp; var heldColor = default(SDL_FColor); float heldZ = 0;
            // frameAfter[i]: an item at i or later is on the frame's own target
            var frameAfter = new bool[draws.Count + 1];
            for (int i = draws.Count - 1; i >= 0; i--) frameAfter[i] = frameAfter[i + 1] || draws[i].Target is null;
            // HP3_PASS_LOG=1 (a measurement aid): every 300th frame, one line per render pass - why it began, its target, its
            // world / canvas draws and vertices (the GPU trace's encoders in order: Metal System Trace names them by index only)
            var passLog = PassLog && _endFrames++ % 300 == 0 ? new System.Text.StringBuilder() : null;
            int plWorld = 0, plCanvas = 0, plVerts = 0, plIndex = 0;
            string plWhy = "frame";
            var bind = stackalloc SDL_GPUTextureSamplerBinding[9];
            // what the render pass has bound (a bind repeating it is skipped; render scheduling only): reset with each new pass
            nint boundPipe = 0; bool smpBound = false, scissored = false;
            SDL_GPUBuffer* boundVb = null;
            var boundTex = stackalloc nint[9]; var boundSmp = stackalloc nint[9];
            // begins the pass at item i (its run of draws ends at the next Clear or target change, item j)
            void Begin(int i)
            {
                int j = i;
                while (j < draws.Count && draws[j].Drawn && ReferenceEquals(draws[j].Target, cur)) j++;
                // the frame's own target: what its next draw finds cleared (by the Clears before it), or its depth with no draw
                // after this pass, is not stored
                int dead = 0;
                if (cur is null)
                {
                    int k = j;
                    for (; k < draws.Count && !(draws[k].Target is null && draws[k].Drawn); k++) if (draws[k].Target is null) dead |= draws[k].ClearFlags;
                    if (k == draws.Count) dead |= 2;
                }
                color->store_op = (dead & 1) != 0 ? SDL_GPUStoreOp.SDL_GPU_STOREOP_DONT_CARE : SDL_GPUStoreOp.SDL_GPU_STOREOP_STORE;
                depth->store_op = (dead & 2) != 0 ? SDL_GPUStoreOp.SDL_GPU_STOREOP_DONT_CARE : SDL_GPUStoreOp.SDL_GPU_STOREOP_STORE;
                pass = SDL_BeginGPURenderPass(cmd, color, 1, depth);
                color->load_op = SDL_GPULoadOp.SDL_GPU_LOADOP_LOAD; depth->load_op = SDL_GPULoadOp.SDL_GPU_LOADOP_LOAD;
                clearPending = false;
                boundPipe = 0; boundVb = null; smpBound = false; scissored = false;
            }
            void End(int i, string next)
            {
                if (pass == null && clearPending) Begin(i);
                if (pass == null) return;
                SDL_EndGPURenderPass(pass);
                pass = null;
                if (passLog is not null)
                {
                    var ti = cur is null ? null : _textures(cur);
                    passLog.Append(FormattableString.Invariant($"  pass {plIndex++} {plWhy} target={(cur is null ? $"frame {Width}x{Height}" : $"rt {ti?.Width}x{ti?.Height} {cur}")} world={plWorld} canvas={plCanvas} verts={plVerts}\n"));
                }
                plWorld = plCanvas = plVerts = 0; plWhy = next;
            }
            // D3D8 rasterizes with pixel centres on integer screen coordinates; SDL's GPU backends (Metal, Vulkan, D3D12) put
            // them at +0.5. Core's matrices are D3D's (FCanvasUtil's ScreenToClip already carries D3D's -0.5 texel shift), so
            // every draw is moved half a pixel right and down in its target: clip.x += w / W, clip.y -= w / H, folded into
            // the projection (row vectors: Proj * T). Without it a full-target tile (the shadow bitmap's blur) leaves the
            // target's last row and column uncovered: black texels the shadow projectors then multiply into the floor.
            float hx = 1f / Width, hy = -1f / Height;
            var projHalf = new float[16];
            for (int pi = 0; pi < draws.Count; pi++)
            {
                var p = draws[pi];
                if (!ReferenceEquals(p.Target, cur))
                {
                    // another render target: its pass keeps what it holds
                    if (cur is null && pass == null && clearPending && frameAfter[pi])
                    {
                        held = true; clearPending = false;
                        heldColorOp = color->load_op; heldColor = color->clear_color; heldDepthOp = depth->load_op; heldZ = depth->clear_depth;
                    }
                    End(pi, "target");
                    cur = p.Target;
                    var (tc, td) = cur is null ? ((nint)_color, (nint)_depth) : Target(cur);
                    var ti = cur is null ? null : _textures(cur);
                    hx = 1f / (ti?.Width ?? Width); hy = -1f / (ti?.Height ?? Height);
                    color->texture = (SDL_GPUTexture*)tc; depth->texture = (SDL_GPUTexture*)td;
                    color->load_op = SDL_GPULoadOp.SDL_GPU_LOADOP_LOAD; depth->load_op = SDL_GPULoadOp.SDL_GPU_LOADOP_LOAD;
                    if (cur is null && held)
                    {
                        held = false; clearPending = true;
                        color->load_op = heldColorOp; color->clear_color = heldColor; depth->load_op = heldDepthOp; depth->clear_depth = heldZ;
                    }
                }
                if (!p.Drawn)
                {
                    // a Clear: the next pass on the target clears it (D3DCLEAR_TARGET) and / or the depth (ZBUFFER) and keeps the rest
                    if (pass != null) End(pi, "clear");
                    uint c = p.ClearColor;   // D3DCOLOR: A R G B from the high byte
                    if ((p.ClearFlags & 1) != 0)
                    {
                        color->load_op = SDL_GPULoadOp.SDL_GPU_LOADOP_CLEAR;
                        color->clear_color = new SDL_FColor { r = (c >> 16 & 0xff) / 255f, g = (c >> 8 & 0xff) / 255f, b = (c & 0xff) / 255f, a = (c >> 24) / 255f };
                    }
                    if ((p.ClearFlags & 2) != 0) { depth->load_op = SDL_GPULoadOp.SDL_GPU_LOADOP_CLEAR; depth->clear_depth = p.ClearZ; }
                    clearPending |= (p.ClearFlags & 3) != 0;
                    continue;
                }
                if (pass == null) Begin(pi);
                if (p.DebugCamera) { Buffer.BlockCopy(dv, 0, p.VU, 64, 64); Buffer.BlockCopy(dp, 0, p.VU, 128, 64); }
                Buffer.BlockCopy(p.World, 0, p.VU, 0, 64);
                if (!p.DebugCamera)
                {
                    for (int r = 0; r < 4; r++)
                    {
                        projHalf[r * 4] = p.Proj[r * 4] + p.Proj[r * 4 + 3] * hx;
                        projHalf[r * 4 + 1] = p.Proj[r * 4 + 1] + p.Proj[r * 4 + 3] * hy;
                        projHalf[r * 4 + 2] = p.Proj[r * 4 + 2]; projHalf[r * 4 + 3] = p.Proj[r * 4 + 3];
                    }
                    Buffer.BlockCopy(p.View, 0, p.VU, 64, 64); Buffer.BlockCopy(projHalf, 0, p.VU, 128, 64);
                }
                if (p.Pipe != boundPipe) { SDL_BindGPUGraphicsPipeline(pass, (SDL_GPUGraphicsPipeline*)p.Pipe); boundPipe = p.Pipe; }
                // a cached draw's vertices are in its list buffer or its gather buffer
                var dvb = p.LBuf >= 0 ? (SDL_GPUBuffer*)_lb[p.LBuf] : p.Cache is not null ? (SDL_GPUBuffer*)_gb[p.GChunk] : vb;
                if (dvb != boundVb) { var vbb = new SDL_GPUBufferBinding { buffer = dvb, offset = 0 }; SDL_BindGPUVertexBuffers(pass, 0, &vbb, 1); boundVb = dvb; }
                bool sameSmp = smpBound;
                for (int k = 0; k < 9 && sameSmp; k++) sameSmp = boundTex[k] == p.Tex[k] && boundSmp[k] == p.Smp[k];
                if (!sameSmp)
                {
                    for (int k = 0; k < 9; k++) { bind[k] = new SDL_GPUTextureSamplerBinding { texture = (SDL_GPUTexture*)p.Tex[k], sampler = (SDL_GPUSampler*)p.Smp[k] }; boundTex[k] = p.Tex[k]; boundSmp[k] = p.Smp[k]; }
                    BindSamplers(pass, bind, 9);
                    smpBound = true;
                }
                fixed (byte* v = p.VU) SDL_PushGPUVertexUniformData(cmd, 0, (nint)v, (uint)p.VU.Length);
                fixed (byte* f = p.FU) SDL_PushGPUFragmentUniformData(cmd, 0, (nint)f, (uint)p.FU.Length);
                if (p.SW != 0 || scissored)
                {
                    if (p.SW < 0) continue;   // a shadow projector whose [0,1]^2 region is off the screen
                    var r = p.SW > 0 ? new SDL_Rect { x = p.SX, y = p.SY, w = p.SW, h = p.SH } : new SDL_Rect { x = 0, y = 0, w = Width, h = Height };
                    SDL_SetGPUScissor(pass, &r);
                    scissored = p.SW > 0;
                }
                SDL_DrawGPUPrimitives(pass, (uint)p.Count, 1, p.LBuf >= 0 ? (uint)p.LOff : p.Cache is not null ? (uint)p.GOff : (uint)(p.VOff / VFloats), 0);
                if (p.Canvas) plCanvas++; else plWorld++;
                plVerts += p.Count;
            }
            End(draws.Count, null);
            if (passLog is not null) Console.Write($"[HP3pass] frame {_endFrames - 1} {Width}x{Height}:\n{passLog}");
            SDL_GPUTransferBuffer* mtb = null;
            SDL_GPUTexture* mtex = null;
            if (_movie != null)
            {
                // Core's movie surface (UE2RenderList.MovieSurface: X8R8G8B8 rows, B G R x) replaces the whole frame
                bool same = _movieW == Width && _movieH == Height && _movieRect == (0, 0, Width, Height);
                int n = _movieW * _movieH * 4;
                var mci = new SDL_GPUTransferBufferCreateInfo { usage = SDL_GPUTransferBufferUsage.SDL_GPU_TRANSFERBUFFERUSAGE_UPLOAD, size = (uint)n };
                mtb = SDL_CreateGPUTransferBuffer(_dev, &mci);
                byte* m = (byte*)SDL_MapGPUTransferBuffer(_dev, mtb, false);
                for (int i = 0; i < n; i += 4) { m[i] = _movie[i + 2]; m[i + 1] = _movie[i + 1]; m[i + 2] = _movie[i]; m[i + 3] = 0xff; }
                SDL_UnmapGPUTransferBuffer(_dev, mtb);
                if (!same) mtex = Tex(SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_R8G8B8A8_UNORM, _movieW, _movieH, 1, SDL_GPUTextureUsageFlags.SDL_GPU_TEXTUREUSAGE_SAMPLER);
                var mcp = SDL_BeginGPUCopyPass(cmd);
                var mti = new SDL_GPUTextureTransferInfo { transfer_buffer = mtb };
                var mreg = new SDL_GPUTextureRegion { texture = same ? _color : mtex, w = (uint)_movieW, h = (uint)_movieH, d = 1 };
                SDL_UploadToGPUTexture(mcp, &mti, &mreg, false);
                SDL_EndGPUCopyPass(mcp);
                if (!same)
                {
                    // the frame black, then the surface scaled into the rect (the port's 4:3 movie region, NOT ORIGINAL)
                    var black = new SDL_GPUColorTargetInfo { texture = _color, load_op = SDL_GPULoadOp.SDL_GPU_LOADOP_CLEAR, store_op = SDL_GPUStoreOp.SDL_GPU_STOREOP_STORE, clear_color = new SDL_FColor { r = 0, g = 0, b = 0, a = 1 } };
                    SDL_EndGPURenderPass(SDL_BeginGPURenderPass(cmd, &black, 1, null));
                    var mb = new SDL_GPUBlitInfo
                    {
                        source = new SDL_GPUBlitRegion { texture = mtex, w = (uint)_movieW, h = (uint)_movieH },
                        destination = new SDL_GPUBlitRegion { texture = _color, x = (uint)_movieRect.X, y = (uint)_movieRect.Y, w = (uint)_movieRect.W, h = (uint)_movieRect.H },
                        load_op = SDL_GPULoadOp.SDL_GPU_LOADOP_LOAD,
                        filter = SDL_GPUFilter.SDL_GPU_FILTER_LINEAR,
                    };
                    var mvp = new SDL_GPUViewport { x = _movieRect.X, y = _movieRect.Y, w = _movieRect.W, h = _movieRect.H, max_depth = 1 };
                    if (!RampPass(cmd, BlitRamp, mtex, _color, SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_R8G8B8A8_UNORM, SDL_GPULoadOp.SDL_GPU_LOADOP_LOAD, &mvp)) SDL_BlitGPUTexture(cmd, &mb);
                }
                _movie = null;
            }
            TestLoad(cmd);
            Blit(cmd);
            if (!download)
            {
                // At most MaxFramesInFlight frames the GPU has not finished: the bound a window's swapchain gives (SDL's
                // default two frames), also for a run that presents nothing (a hidden run: issue #23's WARP run queued
                // frames faster than the GPU drew them, each holding its cycled copy of the frame buffers, until an
                // allocation failed and SDL wrote through it). Render scheduling only.
                _inFlight.Enqueue((nint)SDL_SubmitGPUCommandBufferAndAcquireFence(cmd));
                _newestSubmit = System.Diagnostics.Stopwatch.GetTimestamp(); _newestFence = true;
                while (_inFlight.Count > MaxFramesInFlight)
                {
                    var old = (SDL_GPUFence*)_inFlight.Dequeue();
                    if (old == null) continue;
                    SDL_WaitForGPUFences(_dev, true, &old, 1);
                    SDL_ReleaseGPUFence(_dev, old);
                }
                if (mtb != null) SDL_ReleaseGPUTransferBuffer(_dev, mtb);
                if (mtex != null) SDL_ReleaseGPUTexture(_dev, mtex);
                ReturnPending();
                return null;
            }
            var dcp = SDL_BeginGPUCopyPass(cmd);
            var reg = new SDL_GPUTextureRegion { texture = _color, w = (uint)Width, h = (uint)Height, d = 1 };
            var info = new SDL_GPUTextureTransferInfo { transfer_buffer = _download };
            SDL_DownloadFromGPUTexture(dcp, &reg, &info);
            SDL_EndGPUCopyPass(dcp);
            var fence = SDL_SubmitGPUCommandBufferAndAcquireFence(cmd);
            SDL_WaitForGPUFences(_dev, true, &fence, 1);
            SDL_ReleaseGPUFence(_dev, fence);
            var rgba = new byte[Width * Height * 4];
            new ReadOnlySpan<byte>((void*)SDL_MapGPUTransferBuffer(_dev, _download, false), rgba.Length).CopyTo(rgba);
            SDL_UnmapGPUTransferBuffer(_dev, _download);
            if (mtb != null) SDL_ReleaseGPUTransferBuffer(_dev, mtb);
            if (mtex != null) SDL_ReleaseGPUTexture(_dev, mtex);
            ReturnPending();
            return rgba;
        }

        public void Dispose()
        {
            // Once: Hp3Game disposes the device before it destroys the window (the swapchain belongs to the window; Vulkan's
            // instance teardown on a Wayland/gamescope display touched the destroyed surface: SIGSEGV at exit on the Steam Deck),
            // and the `using` at the end of Run comes back here.
            if (_dev == null) return;
            Console.WriteLine($"[HP3] cascades: {PermDraws} draws specialised, {GeneralDraws} general ({GeneralCascades} distinct{(GeneralCascades > 0 && !PermCensus ? "; HP3_PERM_CENSUS=1 lists them" : "")})");
            // the pipeline states this run drew with that ue2ff.pipes.txt does not list, in the table's form (HP3_PIPE_CENSUS=1: every state)
            {
                var table = new HashSet<PipeKey>(PipeTable); int outside = 0;
                foreach (PipeKey k in _pipes.Keys) if (!table.Contains(k)) outside++;
                Console.WriteLine($"[HP3] pipelines: {_pipes.Count} states drawn or made ahead, {outside} outside the table, {PipeMisses} made in play");
                bool all = Environment.GetEnvironmentVariable("HP3_PIPE_CENSUS") == "1";
                foreach (PipeKey k in _pipes.Keys) if (all || !table.Contains(k)) Console.WriteLine("[HP3pipe] " + PipeLine(k) + (_pipeBy.TryGetValue(k, out string by) ? " # " + by : ""));
            }
            // and the cascades it drew that ue2ff.perms.txt does not list, as that table's stages (tools/hp3_pipes.py reads both)
            if (!PermCensus)
                foreach (var (key, v) in _permSeen)
                    if (!PermIndex.ContainsKey(key) && !((key.Misc & 3) == 0 && (key.Misc >> 7 & 15) == 0))
                        Console.WriteLine($"[HP3perm] draws={v.Draws} vertices={v.Vertices} - {PermLine(key, v.FU)}");
            if (PermCensus)
                foreach (var (key, v) in System.Linq.Enumerable.OrderByDescending(_permSeen, kv => kv.Value.Vertices))
                    Console.WriteLine($"[HP3perm] draws={v.Draws} vertices={v.Vertices} {(PermIndex.TryGetValue(key, out int pi) ? PermNames[pi] : "-")} {((key.Misc & 3) == 0 && (key.Misc >> 7 & 15) == 0 ? "(over " + PermStages + " stages)" : PermLine(key, v.FU))}");
            if (Environment.GetEnvironmentVariable("HP3_VLIST_LIMIT") is not null) Console.WriteLine($"[HP3] vertex cache: list-hit+gather frames={MixedFrames}");
            if (Environment.GetEnvironmentVariable("HP3_VCACHE_STATS") == "1")
            {
                var sb = new System.Text.StringBuilder("[HP3] vertex cache branches:");
                for (int i = 0; i < (int)VS.N; i++) sb.Append($" {(VS)i}={VStat[i]}");
                Console.WriteLine(sb.Append($" Mixed={MixedFrames}").ToString());
            }
            SDL_WaitForGPUIdle(_dev);
            foreach (nint f in _inFlight) if (f != 0) SDL_ReleaseGPUFence(_dev, (SDL_GPUFence*)f);
            _inFlight.Clear();
            if (_window != null) { SDL_ReleaseWindowFromGPUDevice(_dev, _window); _window = null; }
            foreach (nint t in _texCache.Values) if (t != (nint)_standIn) SDL_ReleaseGPUTexture(_dev, (SDL_GPUTexture*)t);
            foreach (var (_, t) in _bled.Values) if (t != 0) SDL_ReleaseGPUTexture(_dev, (SDL_GPUTexture*)t);
            foreach (var (c, d) in _targets.Values) { SDL_ReleaseGPUTexture(_dev, (SDL_GPUTexture*)c); SDL_ReleaseGPUTexture(_dev, (SDL_GPUTexture*)d); }
            foreach (nint s in _samplers.Values) SDL_ReleaseGPUSampler(_dev, (SDL_GPUSampler*)s);
            foreach (nint p in _pipes.Values) SDL_ReleaseGPUGraphicsPipeline(_dev, (SDL_GPUGraphicsPipeline*)p);
            if (_loadTex != null) SDL_ReleaseGPUTexture(_dev, _loadTex);
            SDL_ReleaseGPUTexture(_dev, _color); SDL_ReleaseGPUTexture(_dev, _depth); SDL_ReleaseGPUTexture(_dev, _black); SDL_ReleaseGPUTexture(_dev, _blackCube); SDL_ReleaseGPUTexture(_dev, _standIn);
            SDL_ReleaseGPUTransferBuffer(_dev, _download);
            VertexUnmap();
            if (_vb != null) SDL_ReleaseGPUBuffer(_dev, _vb);
            if (_vtb != null) SDL_ReleaseGPUTransferBuffer(_dev, _vtb);
            foreach (var list in _vcache.Values) foreach (var e in list) Release(e);
            foreach (var e in _vretire) Release(e);
            _vcache.Clear(); _vretire.Clear();
            foreach (nint g in _gb) if (g != 0) SDL_ReleaseGPUBuffer(_dev, (SDL_GPUBuffer*)g);
            _gb.Clear(); _gbCap.Clear();
            if (_ib != null) SDL_ReleaseGPUBuffer(_dev, _ib);
            if (_itb != null) SDL_ReleaseGPUTransferBuffer(_dev, _itb);
            if (_gather != null) SDL_ReleaseGPUComputePipeline(_dev, _gather);
            foreach (nint f in _gfill) if (f != 0) SDL_ReleaseGPUBuffer(_dev, (SDL_GPUBuffer*)f);
            foreach (nint b in _lb) SDL_ReleaseGPUBuffer(_dev, (SDL_GPUBuffer*)b);
            _lb.Clear(); _lists.Clear(); _lseen.Clear(); _lseenNext.Clear();
            SDL_ReleaseGPUShader(_dev, _vs); foreach (var f in _fsVariant) if (f != null) SDL_ReleaseGPUShader(_dev, f);
            foreach (nint p in _gammaPipes.Values) if (p != 0) SDL_ReleaseGPUGraphicsPipeline(_dev, (SDL_GPUGraphicsPipeline*)p);
            if (_gammaVs != null) SDL_ReleaseGPUShader(_dev, _gammaVs);
            if (_gammaFs != null) SDL_ReleaseGPUShader(_dev, _gammaFs);
            if (_gammaSampler != null) SDL_ReleaseGPUSampler(_dev, _gammaSampler);
            SDL_DestroyGPUDevice(_dev);
            _dev = null;
        }
    }
}
