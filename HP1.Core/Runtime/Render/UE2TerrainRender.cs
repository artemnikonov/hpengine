// HP3 (UE2) terrain: the data ATerrainInfo::Render draws, built the way the first render builds it
// (ATerrainInfo::CheckComputeDataOnLoad -> Update): the layers' weight maps, the per-sector vertex streams, the sectors'
// render passes (which layers one pass blends, with which render method) and their index lists, the decoration layers'
// instances (UpdateDecorations, which reseeds Core's appSRand stream), the render combinations
// and the combined weight maps of the pixel-shader method, the layers' TerrainMatrix. Ported from the HP3 Engine.dll bodies named above each method
// (decompile read together with the disassembly of the same range); members keep the script class's names where it
// declares them (Engine.TerrainInfo, TerrainLayer), the rest are named by offset.
// Not here (not reached in the game or not ported yet, each says so where it would run): the editor branches (GIsEditor),
// StaticLight (UpdateTriangles' last argument is 0 on the load path), UpdateDecorations' ScaleMap / ColorMap texel branch,
// UpdateVertices (the serialized Vertices are what it rebuilds: tools/hp3/terrain_judge.py checks that).
// Judge: tools/hp3/terrain_render_judge.py (the real bodies under unicorn over every shipped TerrainInfo).
using System;
using System.Collections.Generic;
using HP1.UEScript;
using HP1.UEScript.Render;

namespace HP1.Core
{
    // A UTexture the terrain bodies read (layer Texture, AlphaMap, TerrainMap) or create (LayerWeightMap, the combined
    // weight maps). RGBA8 texels are 4 bytes B, G, R, A (FColor in memory).
    public sealed class UE2TerrainTexture
    {
        public string Name;
        public bool IsTexture = true;     // UObject::IsA(UTexture::StaticClass)
        public uint Flags80;              // Texture +0x80: bMasked 1, bAlphaTexture 2
        public byte Format;               // +0x3c (TEXF_P8 0, TEXF_RGBA8 5, TEXF_L8 9, TEXF_G16 10)
        public int USize, VSize;          // +0x44, +0x48
        public byte[] Mip0;               // Mips(0).DataArray; null = no mip (GetRawTextureData returns null)
        public byte[][] Mips = Array.Empty<byte[]>();   // Mips(1..) as CreateMips made them (the bodies' textures only)
        public uint[] Palette;            // Palette (+0x54) Colors, for P8

        // Original: Engine.dll ?IsTransparent@UTexture@@UAEHXZ [HP3 0x1031f200]   (+0x80 & 3) != 0
        public bool IsTransparent => (Flags80 & 3) != 0;
        public uint Texel(int i) => BitConverter.ToUInt32(Mip0, i * 4);
    }

    public sealed class UE2TerrainLayerState
    {
        public UE2TerrainTexture Texture, AlphaMap;   // +0x0, +0x4
        public UE2TerrainTexture LayerWeightMap;      // +0x74 (built here)
        public float UScale, VScale, UPan, VPan;   // +0x8, +0xc, +0x10, +0x14
        public byte TextureMapAxis;                   // +0x18
        public float TextureRotation;                 // +0x1c
        public UERotator LayerRotation;               // +0x20
        public float[] TerrainMatrix = new float[16]; // +0x2c FMatrix (row * 4 + col): as serialized, rebuilt by CalcLayerTexCoords
    }

    // FTerrainRenderCombination, 0x14 bytes: TArray<INT> Layers +0, RenderMethod +0xc, the combined weight map +0x10
    public sealed class UE2TerrainCombination
    {
        public int[] Layers; public int RenderMethod; public UE2TerrainTexture CombinedWeightMaps;
    }

    // FTerrainVertex, 0x24 bytes: Position, Normal, Color (FColor dword), U, V
    public struct UE2TerrainVertex { public UEVector Position, Normal; public uint Color; public float U, V; }

    // FTerrainVertexStream, 0x20 bytes: vtable, TArray<FTerrainVertex> +8, cache id +0x14, Revision +0x1c
    public sealed class UE2TerrainVertexStream
    {
        public readonly List<UE2TerrainVertex> Vertices = new(); public int Revision;
        internal UE2VertexStream Interface;   // UE2TerrainDraw.Stream: the device's view of the current revision
    }

    // FTerrainSectorRenderPass, 0x24 bytes: RenderCombinationNum +4, TArray<WORD> Indices +8, NumTriangles +0x14,
    // NumIndices +0x18, MinIndex +0x1c, MaxIndex +0x20
    public sealed class UE2TerrainPass
    {
        public int RenderCombinationNum = -1; public readonly List<ushort> Indices = new();
        public int NumTriangles, NumIndices, MinIndex, MaxIndex;
    }

    public sealed class UE2TerrainSectorState
    {
        public int QuadsX, QuadsY, OffsetX, OffsetY;   // +0x64, +0x68, +0x6c, +0x70 (UE2TerrainSector.Int64..Int70)
        public int StreamIndex = -1;                   // +0x90 (-1 on load)
        public ushort FirstVertex;                     // +0x94
        public FBox Box;                               // +0x48
        public readonly List<UE2TerrainPass> Passes = new();   // +0x2c
        public readonly List<ushort> Indices = new();  // +0x9c: every visible quad, both triangles
        public int NumTriangles, NumIndices, MinIndex, MaxIndex, Revision;   // +0xb4, +0xb8, +0xbc, +0xc0, +0xb0
        public UEVector Center; public float Radius;   // +0x74, +0x80
        public readonly List<UE2StaticProjectorInfo> Projectors = new();   // +0x84: UTerrainSector::AttachProjector's list
        public FTerrainSectorLightInfo[] LightInfos = Array.Empty<FTerrainSectorLightInfo>();   // +0x38 (serialized; RenderDecorations reads the actors)
    }

    // FRenderCaps of the render device (UD3DRenderDevice::GetRenderCaps) and the device members GenerateTriangles reads.
    public sealed class UE2TerrainDevice
    {
        public bool Present = true;            // Level->Engine->GRenDev (+0x58) != null
        public int PixelShaderVersion = 14;    // device +0x468c: major*10+minor, capped by MaxPixelShaderVersion [D3DDrv 0x1001531d]
        public int MaxSimultaneousTextures = 8;// device +0x41fc
        public bool Flag4114;                  // device +0x4114 (name UNKNOWN; 0 on the NVIDIA path [D3DDrv 0x10015905])
        public bool UseHardwareTL = true;      // device +0x40ec
        public bool Flag64;                    // device +0x64 (name UNKNOWN; 1 only on the old-card path [D3DDrv 0x100159db])
        public bool IsOpenGL, IsPixomatic;     // GIsOpenGL, GIsPixomatic (Core)

        // Original: D3DDrv.dll ?GetRenderCaps@UD3DRenderDevice@@UAEPAUFRenderCaps@@XZ [HP3 0x10013a90]
        // MaxTerrainLayers: 3 with pixel shader 1.1 or newer, else 3 / 2 / 1 by simultaneous textures (7+ and +0x4114,
        // 4+ without it, 2+); then PixelShaderVersion and HardwareTL copied.
        public (int MaxTerrainLayers, int PixelShaderVersion, int HardwareTL) Caps
        {
            get
            {
                int n = 1;
                if (PixelShaderVersion >= 0xe || PixelShaderVersion >= 0xb) n = 3;
                else if (MaxSimultaneousTextures >= 7 && Flag4114) n = 3;
                else if (MaxSimultaneousTextures >= 4 && !Flag4114) n = 2;
                else if (MaxSimultaneousTextures >= 2) n = 1;
                return (n, PixelShaderVersion, UseHardwareTL ? 1 : 0);
            }
        }
    }

    public sealed class UE2TerrainRenderData
    {
        // inputs (the TerrainInfo as loaded)
        public int HeightmapX, HeightmapY;
        public int TerrainSectorSize;           // +0x3f8
        public int SectorsX, SectorsY;          // +0x1350, +0x1354
        public bool Inverted;                   // +0x131c bit 0
        public UE2TerrainTexture TerrainMap;
        public UEVector[] Vertices; public FTerrainNormalPair[] FaceNormals; public uint[] VertexColors;
        public FCoords ToWorld, ToHeightmap;   // +0x1368, +0x1398
        public uint[] QuadVisibilityBitmap, EdgeTurnBitmap;
        public readonly UE2TerrainLayerState[] Layers = new UE2TerrainLayerState[32];
        public UE2TerrainSectorState[] Sectors;
        public UE2TerrainTexture CollapsedLayers;   // +0x142c (native const, editor-built; Render's path B)
        public UE2DecorationLayer[] DecoLayers = Array.Empty<UE2DecorationLayer>();   // +0x130c (0x60-byte DecorationLayer entries)
        public int NumDecoLayers => DecoLayers.Length;   // +0x1310: DecoLayers.Num
        public float DecoLayerOffset;           // +0x1318
        public bool ComputeDataOnLoad = true;       // +0x1320 (JustLoaded): set to 1 unconditionally by ATerrainInfo::PostLoad [HP3 0x10528350, write 0x105285ec]; CheckComputeDataOnLoad runs Update once and clears it
        // +0x1324 DecoLayerData (native, not serialized: empty on load): per layer, per sector (Sectors' index) the block
        // UpdateDecorations fills; null until its first call sizes it
        public UE2DecoSectorInfo[][] DecoLayerData;
        // Core's GSRandSeed [HP3 Core 0x101d8b54]: the process stream appSRand draws from, shared with the particle emitters
        // (IUE2EmitterWorld.SRand); UpdateDecorations reseeds it. Set by whoever owns the level (UEHp3FrameHost.Terrain).
        public UE2SRand SRand;
        // built
        public readonly List<UE2TerrainCombination> RenderCombinations = new();   // +0x13fc
        public readonly List<UE2TerrainVertexStream> VertexStreams = new();       // +0x1408
        public readonly List<UE2TerrainTexture> CreatedTextures = new();          // every texture the bodies constructed, in order
    }

    // Engine.TerrainInfo.DecorationLayer, 0x60 bytes (the script struct's members in declaration order at these offsets)
    public sealed class UE2DecorationLayer
    {
        public int ShowOnTerrain;                                  // +0x0
        public UE2TerrainTexture ScaleMap, DensityMap, ColorMap;   // +0x4, +0x8, +0xc
        public int StaticMesh;                                     // +0x10: the package's raw object reference (0 = None)
        public FRangeVector ScaleMultiplier;                       // +0x14 (X, Y, Z ranges)
        public FRange FadeoutRadius, DensityMultiplier;            // +0x2c, +0x34
        public int MaxPerQuad, Seed, AlignToTerrain;               // +0x3c, +0x40, +0x44
        public byte DrawOrder;                                     // +0x48 (ESortOrder)
        public int ShowOnInvisibleTerrain, LitDirectional, DisregardTerrainLighting, RandomYaw;   // +0x4c, +0x50, +0x54, +0x58
        public bool DisplayInSoftwareMode;                         // +0x5c
    }

    // Engine.TerrainInfo.DecoInfo, 0x38 bytes: Location +0, Rotation +0xc, Scale +0x18, TempScale +0x24, Color +0x30 (FColor
    // dword as in memory), Distance +0x34 (UpdateDecorations stores the instance's index in its sector there)
    public struct UE2DecoInfo
    {
        public UEVector Location; public UERotator Rotation; public UEVector Scale, TempScale; public uint Color; public int Distance;
    }

    // Engine.TerrainInfo.DecoSectorInfo, 0x1c bytes: DecoInfo +0, Location +0xc, Radius +0x18
    public sealed class UE2DecoSectorInfo
    {
        public readonly List<UE2DecoInfo> DecoInfo = new(); public UEVector Location; public float Radius;
    }

    // One FDynamicLight as ATerrainInfo::Render reads it (members named by offset: their names are not established).
    public sealed class UE2TerrainDynamicLight
    {
        public object Light;                 // what SetLight receives
        public UEVector Position;            // +0x18
        public float Radius;                 // +0x30 (FBox::ExpandBy of the sector box)
        public int Int34, Int38;             // +0x34, +0x38: the light is tested only when one is nonzero
    }

    // What ATerrainInfo::Render reads from its scene node, viewport and the other arguments.
    public sealed class UE2TerrainView
    {
        public int RendMap;                  // viewport actor +0x5d0
        public uint ShowFlags;               // viewport actor +0x5c4
        public bool EngineFlag60 = true;     // UViewport::IsWire input: actor -> XLevel -> +0x90 -> +0x60 (nonzero in the game)
        public bool HitTesting;              // viewport +0x160 (editor hit proxies)
        public bool Viewport74_6C;           // viewport +0x74 -> +0x6c nonzero (with CollapsedLayers: path B)
        public UEVector ViewOrigin;          // scene node +0x194
        public Func<UE2TerrainSectorState, bool> IsVisible;   // FVisibilityInterface slot +0x8 on &Sector.Box; null = no interface
        public readonly List<UE2TerrainDynamicLight> Lights = new();
        public IReadOnlyList<UE2ProjectorRenderInfo> Projectors = Array.Empty<UE2ProjectorRenderInfo>();   // RenderLevel's collected infos (args +0x1c / +0x20)
        public UE2ProjectorBatches ProjectorBatches;         // the scene node's projector batch list (null: none supplied)
        public Func<float> Time;             // Level.TimeSeconds (terrain +0x9c -> +0x488) for FProjectorRenderInfo::Render (null: none)
        public bool EngineRenders = true;    // FProjectorRenderInfo::Render's gate (UE2ProjectorWorld.EngineRenders)
    }

    // The static UTerrainMaterial [HP3 Engine 0x109522bc] Render fills before each batch's SetMaterial; the list gets a copy.
    public sealed class UE2TerrainMaterial
    {
        public bool FirstPass;               // +0x4c bit 0: the batch's first record has field 0 == 0
        public byte RenderMethod;            // +0x48
        public UE2TerrainMaterialLayer[] Layers;   // +0x3c, 0x48 bytes each
    }
    public struct UE2TerrainMaterialLayer
    {
        public UE2TerrainTexture Texture;    // +0x0: the layer's Texture
        public UE2TerrainTexture AlphaWeight;// +0x4: by method: 0 LayerWeightMap, 1 the combination's CombinedWeightMaps (first layer only, else null), 2 AlphaMap
        public float[] TextureMatrix;        // +0x8: the layer's TerrainMatrix
    }

    public static class UE2TerrainRender
    {
        // Original: Engine.dll ?CheckComputeDataOnLoad@ATerrainInfo@@QAEXXZ [HP3 0x10530110]
        // +0x1320 set: Update(0, 0, 0, 0, 0, 0) and clear it.
        public static void CheckComputeDataOnLoad(UE2TerrainRenderData t, UE2TerrainDevice dev)
        {
            if (!t.ComputeDataOnLoad) return;
            Update(t, dev);
            t.ComputeDataOnLoad = false;
        }

        // The first render's data build: CheckComputeDataOnLoad's Update(0, 0, 0, 0, 0, 0) outside the editor.
        // Original: Engine.dll ?Update@ATerrainInfo@@QAEXMHHHHH@Z [HP3 0x1052fa70]
        // Update: PrecomputeLayerWeights; CalcLayerTexCoords;
        // UpdateVertices (NOT PORTED here: rebuilds Vertices / FaceNormals; the serialized ones are what it builds, checked
        // by terrain_judge); UpdateTriangles(0, 0, HeightmapX, HeightmapY, 0); CombineLayerWeights; then for each of the 32
        // layers with a LayerWeightMap ArithOp(itself, 9) and CreateMips(1, 1).
        public static void Update(UE2TerrainRenderData t, UE2TerrainDevice dev)
        {
            PrecomputeLayerWeights(t);
            CalcLayerTexCoords(t);
            UpdateTriangles(t, dev, 0, 0, t.HeightmapX, t.HeightmapY);
            CombineLayerWeights(t);
            for (int u = 0; u < 32; u++)
                if (t.Layers[u]?.LayerWeightMap is { } w)
                {
                    ArithOp(w, w, 9);   // [0x1052fb2c]: its own R into A
                    CreateMips(w);      // [0x1052fb3d]
                }
        }

        // Each layer with a Texture and an AlphaMap: its TerrainMatrix (world position -> texture coordinates).
        // A P8 alpha map first gets every palette colour's A = its R [0x10524f0b..0x10524f32].
        // Coords = GMath.UnitCoords / FRotator(0, ftol(TextureRotation), 0); Coords *= ToHeightmap.Transpose();
        // XAxis /= UScale; YAxis /= VScale; Origin += FVector(UPan * UScale, VPan * VScale, 0).TransformVectorBy(ToWorld)
        // (component adds, each stored); TextureMapAxis 1 / 2 permute components [0x10524ff9..0x1052505e]; then
        // TerrainMatrix = (Coords * (GMath.UnitCoords / LayerRotation)).Matrix() [0x10525061..0x105250bd].
        // Original: Engine.dll ?CalcLayerTexCoords@ATerrainInfo@@QAEXXZ [HP3 0x10524eb0]
        static void CalcLayerTexCoords(UE2TerrainRenderData t)
        {
            for (int i = 0; i < 32; i++)
            {
                var l = t.Layers[i];
                if (l?.Texture == null || l.AlphaMap == null) continue;
                if (l.AlphaMap.Format == 0)
                {
                    var pal = l.AlphaMap.Palette ?? throw new NotSupportedException($"{l.AlphaMap.Name}: a P8 alpha map without its palette");
                    for (int k = 0; k < 0x100; k++) pal[k] = (pal[k] & 0x00ffffffu) | (((pal[k] >> 16) & 0xff) << 24);
                }
                var c = UE2Math.Div(UE2Math.Unit, new UERotator(0, UE2Math.Ftol(l.TextureRotation), 0));
                c = UE2Math.Mul(c, Transpose(t.ToHeightmap));
                c.X = DivScalar(c.X, l.UScale);
                c.Y = DivScalar(c.Y, l.VScale);
                var pan = new UEVector((float)((double)l.UPan * l.UScale), (float)((double)l.VPan * l.VScale), 0f);
                var tw = UE2Math.TransformVectorBy(pan, t.ToWorld);
                c.Origin = new UEVector((float)((double)c.Origin.x + tw.x), (float)((double)c.Origin.y + tw.y), (float)((double)c.Origin.z + tw.z));
                switch (l.TextureMapAxis)
                {
                    case 1:   // [0x10525029]
                        c.Origin = new UEVector(c.Origin.y, c.Origin.z, c.Origin.x);
                        (c.X.x, c.X.z) = (c.X.z, c.X.x);
                        (c.Y.x, c.Y.y) = (c.Y.y, c.Y.x);
                        (c.Z.y, c.Z.z) = (c.Z.z, c.Z.y);
                        break;
                    case 2:   // [0x10525009]
                        (c.Origin.x, c.Origin.z) = (c.Origin.z, c.Origin.x);
                        (c.X.x, c.X.z) = (c.X.z, c.X.x);
                        (c.Z.x, c.Z.z) = (c.Z.z, c.Z.x);
                        break;
                }
                // ??DFCoords@@QBE?AV0@ABV0@@Z [HP3 Core 0x10106db0]: a copy, then *= (UE2Math.Mul)
                c = UE2Math.Mul(c, UE2Math.Div(UE2Math.Unit, l.LayerRotation));
                l.TerrainMatrix = Matrix(c);
            }
        }

        // Original: Core.dll ?Transpose@FCoords@@QBE?AV1@XZ [HP3 0x101068c0]
        // Axes transposed; Origin = -(Origin.TransformVectorBy(*this)), the transform stored to float, then negated.
        static FCoords Transpose(in FCoords c)
        {
            var o = UE2Math.TransformVectorBy(c.Origin, c);
            return new FCoords
            {
                Origin = new UEVector(-o.x, -o.y, -o.z),
                X = new UEVector(c.X.x, c.Y.x, c.Z.x),
                Y = new UEVector(c.X.y, c.Y.y, c.Z.y),
                Z = new UEVector(c.X.z, c.Y.z, c.Z.z),
            };
        }

        // Original: Core.dll ??_0FVector@@QAE?AV0@M@Z [HP3 0x10104070]   RV = 1.0f / V in the register; each component RV * c
        static UEVector DivScalar(in UEVector v, float d)
        {
            double rv = 1.0 / d;
            return new UEVector((float)(rv * v.x), (float)(rv * v.y), (float)(rv * v.z));
        }

        // Original: Core.dll ?Matrix@FCoords@@QBE?AVFMatrix@@XZ [HP3 0x101336c0]
        // Rows 0..2: (X.k, Y.k, Z.k, 0); row 3: ((-O.z * A.z) + (-O.y * A.y)) + (-O.x * A.x) for A = X, Y, Z, then 1.
        static float[] Matrix(in FCoords c)
        {
            double ox = -c.Origin.x, oy = -c.Origin.y, oz = -c.Origin.z;
            float W(in UEVector a) => (float)((oz * a.z + oy * a.y) + ox * a.x);
            return new float[]
            {
                c.X.x, c.Y.x, c.Z.x, 0f,
                c.X.y, c.Y.y, c.Z.y, 0f,
                c.X.z, c.Y.z, c.Z.z, 0f,
                W(c.X), W(c.Y), W(c.Z), 1f,
            };
        }

        static UE2TerrainTexture NewTexture(UE2TerrainRenderData t, string why)
        {
            var x = new UE2TerrainTexture { Name = why, Format = 5 };
            t.CreatedTextures.Add(x);
            return x;
        }

        // UTexture::Init(USize, VSize) for TEXF_RGBA8: one mip of USize * VSize zeroed texels.
        // Original: Engine.dll ?Init@UTexture@@UAEXHH@Z [HP3 0x1053cfb0]
        static void Init(UE2TerrainTexture x, int u, int v) { x.USize = u; x.VSize = v; x.Mip0 = new byte[u * v * 4]; }

        // Original: Engine.dll ?CreateMips@UTexture@@QAEXHH@Z [HP3 0x1053d1c0] (thunk 0x1030c5c2), called (1, 1) on the RGBA8
        // textures the terrain bodies make. The average colour of mip 0 (+0x60, not frame data) is not kept. Not P8: bMasked
        // (+0x80 bit 0) cleared [0x1053d401]. Mips 1.. removed, then while UBits or VBits (+0x3f / +0x40) >= Mips.Num a mip
        // of 1 << max(bits - n, 0) per side; each texel the mean of a 2x2 block of the previous mip (the second column /
        // row only when that side is even, else the same texel again): per channel byte * 0.003921569f [0x106521b8] summed in float
        // (FPlane +=, top-left, right, below, below-right), * (1 / 4.0f) (FPlane::operator/ [Core 0x10104b90]), then
        // FColor(FPlane) [Engine 0x10347870]: clamp(appFloor(c * 255.0f), 0, 255) per channel. Every step is stored as a
        // float in the original (x87 results stored to dword locals), so float arithmetic here is the same.
        static readonly float C255 = BitConverter.Int32BitsToSingle(0x3b808081);   // [0x106521b8] 0.003921569f
        static void CreateMips(UE2TerrainTexture x)
        {
            if (x.Format != 5) throw new NotSupportedException($"UE2 terrain: CreateMips of format {x.Format} (only the RGBA8 path is ported)");
            x.Flags80 &= ~1u;
            int ub = Bits(x.USize), vb = Bits(x.VSize);
            var mips = new List<byte[]>();
            byte[] prev = x.Mip0; int pu = x.USize, pv = x.VSize;
            for (int n = 1; ub - n >= 0 || vb - n >= 0; n++)
            {
                int cu = 1 << Math.Max(ub - n, 0), cv = 1 << Math.Max(vb - n, 0);
                var d = new byte[cu * cv * 4];
                int dx = (pu - 1) & 1, dy = ((pv - 1) & 1) * pu;
                for (int y = 0; y < cv; y++)
                    for (int xx = 0; xx < cu; xx++)
                    {
                        int i = (y * pu + xx) * 2;
                        for (int c = 0; c < 4; c++)
                        {
                            float sum = prev[i * 4 + c] * C255;
                            sum += prev[(i + dx) * 4 + c] * C255;
                            sum += prev[(i + dy) * 4 + c] * C255;
                            sum += prev[(i + dy + dx) * 4 + c] * C255;
                            float m = sum * (1f / 4f);
                            d[(y * cu + xx) * 4 + c] = (byte)Math.Clamp((int)MathF.Floor(m * 255f), 0, 255);
                        }
                    }
                mips.Add(d); prev = d; pu = cu; pv = cv;
            }
            x.Mips = mips.ToArray();
        }

        // UTexture::Init's UBits / VBits for the power-of-two sizes the terrain maps have (another size is refused)
        static int Bits(int size)
        {
            if (size < 1 || (size & (size - 1)) != 0) throw new NotSupportedException($"UE2 terrain: CreateMips of a {size}-texel side (UBits of a non-power-of-two size not read)");
            return System.Numerics.BitOperations.Log2((uint)size);
        }

        // Original: Engine.dll ?Clear@UTexture@@UAEXVFColor@@@Z [HP3 0x10539340]   RGBA8 only: every texel of mip 0 = Color
        static void Clear(UE2TerrainTexture x, uint color)
        {
            if (x.Format != 5) return;
            for (int i = 0; i < x.USize * x.VSize; i++) BitConverter.TryWriteBytes(x.Mip0.AsSpan(i * 4), color);
        }

        // Original: Engine.dll ?ArithOp@UTexture@@UAEXPAV1@W4ETextureArithOp@@@Z [HP3 0x10539400]
        // Only for an RGBA8 destination. The source texel of (x, y): (ftol(y * float(Src.VSize / VSize)),
        // ftol(x * float(Src.USize / USize))) [0x1053943d..0x105394cc]; a source that is not RGBA8 reads as 0.
        // Ops (jump table 0x1053963c): 0 Assign, 1 Add (whole dwords, clamped at 0xff), 2 Subtract (0 below zero),
        // 3 Multiply (dwords / 255), 4 AssignAlpha (RGB = A of source, A = 255), 5 MultiplyOneMinusAlpha (each RGB channel
        // * (255 - A) / 255, A = 255), 6..9 the source's R channel into R, G, B, A.
        static void ArithOp(UE2TerrainTexture dst, UE2TerrainTexture src, int op)
        {
            if (dst.Format != 5) return;
            float fu = (float)((double)src.USize / dst.USize), fv = (float)((double)src.VSize / dst.VSize);
            for (int y = 0; y < dst.VSize; y++)
                for (int x = 0; x < dst.USize; x++)
                {
                    int di = dst.USize * y + x;
                    uint d = dst.Texel(di), s = 0;
                    if (src.Format == 5)
                        s = src.Texel(UE2Math.Ftol(y * (double)fv) * src.USize + UE2Math.Ftol(x * (double)fu));
                    uint sa = s >> 24, sr = (s >> 16) & 0xff, r;
                    switch (op)
                    {
                        case 0: r = s; break;
                        case 1: r = d + s; if ((int)r > 0xff) r = 0xff; break;
                        case 2: r = (int)(d - s) < 0 ? 0 : d - s; break;
                        case 3: r = s * d / 0xff; break;
                        case 4: r = 0xff000000u | (sa << 16) | (sa << 8) | sa; break;
                        case 5:
                            {
                                int k = 0xff - (int)sa;
                                uint b = (uint)((int)(d & 0xff) * k / 0xff) & 0xff, g = (uint)((int)((d >> 8) & 0xff) * k / 0xff) & 0xff,
                                     rr = (uint)((int)((d >> 16) & 0xff) * k / 0xff) & 0xff;
                                r = 0xff000000u | (rr << 16) | (g << 8) | b; break;
                            }
                        case 6: r = (d & 0xff00ffffu) | (sr << 16); break;
                        case 7: r = (d & 0xffff00ffu) | (sr << 8); break;
                        case 8: r = (d & 0xffffff00u) | sr; break;
                        case 9: r = (d & 0x00ffffffu) | (sr << 24); break;
                        default: r = d; break;
                    }
                    BitConverter.TryWriteBytes(dst.Mip0.AsSpan(di * 4), r);
                }
        }

        // Original: Engine.dll ?PrecomputeLayerWeights@ATerrainInfo@@QAEXXZ [HP3 0x10527d10]
        // The leading run of layers with a Texture and an AlphaMap whose Texture is an opaque UTexture: each gets an RGBA8
        // LayerWeightMap of its AlphaMap's size (kept when it already is one). Layer 0's map is cleared to white; each
        // later layer i takes AssignAlpha of its AlphaMap and multiplies every earlier map by one minus that alpha.
        // Then CreateMips(1, 1) on each map [0x10527ee0..0x10527efd].
        public static void PrecomputeLayerWeights(UE2TerrainRenderData t)
        {
            int n = 0;
            for (; n < 32; n++)
            {
                var l = t.Layers[n];
                if (l?.Texture == null || l.AlphaMap == null || l.Texture.IsTransparent || !l.Texture.IsTexture) break;
                var w = l.LayerWeightMap;
                if (w == null || w.USize != l.AlphaMap.USize || w.VSize != l.AlphaMap.VSize || w.Format != 5)
                {
                    w = l.LayerWeightMap = NewTexture(t, $"LayerWeightMap[{n}]");   // ConstructObject<UTexture>(Level) [0x10527ddf]
                    w.Format = 5;
                    Init(w, l.AlphaMap.USize, l.AlphaMap.VSize);   // then PostLoad (slot 9) and LODSet = 0
                }
            }
            if (n == 0) return;
            Clear(t.Layers[0].LayerWeightMap, 0xffffffffu);
            for (int i = 1; i < n; i++)
            {
                ArithOp(t.Layers[i].LayerWeightMap, t.Layers[i].AlphaMap, 4);
                for (int j = 0; j < i; j++) ArithOp(t.Layers[j].LayerWeightMap, t.Layers[i].AlphaMap, 5);
            }
            for (int i = 0; i < n; i++) CreateMips(t.Layers[i].LayerWeightMap);
        }

        // Original: Engine.dll ?CombineLayerWeights@ATerrainInfo@@QAEXXZ [HP3 0x10527ff0]
        // For each render combination of method 1: an RGBA8 texture of the first layer's AlphaMap size, cleared to 0,
        // the layers' weight maps' R into R, G, B (and A for a fourth layer: cases 4 and 5 fall through), CreateMips
        // [0x10528211]. Then every DecoLayer's ScaleMap, DensityMap and ColorMap (+4, +8, +0xc) are set to None
        // (not modelled here: decorations are not ported). Another layer count logs "CombineLayerWeights: invalid num".
        public static void CombineLayerWeights(UE2TerrainRenderData t)
        {
            foreach (var c in t.RenderCombinations)
            {
                if (c.RenderMethod != 1) continue;
                var x = c.CombinedWeightMaps = NewTexture(t, "CombinedWeightMaps");
                x.Format = 5;
                var a = t.Layers[c.Layers[0]].AlphaMap;
                Init(x, a.USize, a.VSize);   // then PostLoad (slot 9), Clear(0), LODSet = 0
                Clear(x, 0);
                int k = c.Layers.Length;
                if (k < 1 || k > 5) throw new NotSupportedException($"UE2 terrain: CombineLayerWeights: invalid num {k}");
                if (k >= 4) ArithOp(x, t.Layers[c.Layers[3]].LayerWeightMap, 9);
                if (k >= 3) ArithOp(x, t.Layers[c.Layers[2]].LayerWeightMap, 8);
                if (k >= 2) ArithOp(x, t.Layers[c.Layers[1]].LayerWeightMap, 7);
                ArithOp(x, t.Layers[c.Layers[0]].LayerWeightMap, 6);
                CreateMips(x);
            }
        }

        // Original: Engine.dll ?UpdateTriangles@ATerrainInfo@@QAEXHHHHH@Z [HP3 0x1052ecf0]
        // Every sector overlapping [MinX..MaxX] x [MinY..MaxY] (the sector's own range, inclusive): StaticLight(1) when the
        // last argument is set (0 on the load path, not ported), then GenerateTriangles.
        public static void UpdateTriangles(UE2TerrainRenderData t, UE2TerrainDevice dev, int minX, int minY, int maxX, int maxY)
        {
            foreach (var s in t.Sectors)
                if (s.OffsetX <= maxX && s.OffsetY <= maxY && minX <= s.QuadsX + s.OffsetX && minY <= s.QuadsY + s.OffsetY)
                    GenerateTriangles(t, s, dev);
        }

        static bool Bit(uint[] b, int i) => (b[i >> 5] & (1u << (i & 31))) != 0;

        // Original: Engine.dll ?GenerateTriangles@UTerrainSector@@QAEXXZ [HP3 0x1052dbf0]
        public static void GenerateTriangles(UE2TerrainRenderData t, UE2TerrainSectorState s, UE2TerrainDevice dev)
        {
            if (t.TerrainMap == null) return;
            int hx = t.HeightmapX;
            if (s.StreamIndex == -1)
            {
                int n = (s.QuadsY + 1) * (s.QuadsX + 1);
                for (int i = 0; i < t.VertexStreams.Count; i++)
                    if (t.VertexStreams[i].Vertices.Count + n < 0xffff) { s.StreamIndex = i; break; }
                if (s.StreamIndex == -1) { t.VertexStreams.Add(new UE2TerrainVertexStream()); s.StreamIndex = t.VertexStreams.Count - 1; }
                var st = t.VertexStreams[s.StreamIndex];
                s.FirstVertex = (ushort)st.Vertices.Count;
                for (int i = 0; i < n; i++) st.Vertices.Add(default);
            }
            s.Box = default;
            var vs = t.VertexStreams[s.StreamIndex];
            int p = s.FirstVertex;
            for (int y = 0; y <= s.QuadsY; y++)
                for (int x = 0; x <= s.QuadsX; x++)
                {
                    int vi = (s.OffsetY + y) * hx + s.OffsetX + x;
                    UE2Math.Add(ref s.Box, t.Vertices[vi]);
                    vs.Vertices[p++] = new UE2TerrainVertex
                    {
                        Position = t.Vertices[vi],
                        Normal = GetVertexNormal(t, s.OffsetX + x, s.OffsetY + y),
                        Color = t.VertexColors[vi],
                        // fild; fadd 0.5f; fidiv HeightmapX; fstp dword [0x1052dde3..0x1052de19]
                        U = (float)(((double)(s.OffsetX + x) + 0.5) / hx),
                        V = (float)(((double)(s.OffsetY + y) + 0.5) / t.HeightmapY),
                    };
                }
            vs.Revision++;

            // the layers this sector shows: not all zero here and not covered by a later opaque layer that is all 255 here
            var shown = new List<int>();
            for (int u = 0; u < 32 && t.Layers[u]?.AlphaMap != null && t.Layers[u].Texture != null; u++)
            {
                bool all = IsSectorAll(t, s, u, 0);
                int v = u;
                while (!all)
                {
                    bool transparent;
                    do
                    {
                        v++;
                        if (v > 31 || t.Layers[v]?.AlphaMap == null || t.Layers[v].Texture == null) { shown.Add(u); goto next; }
                        transparent = t.Layers[v].Texture.IsTransparent;   // virtual slot 0x22 [0x1052deda]
                    } while (transparent);
                    all = IsSectorAll(t, s, v, 0xff);
                }
            next:;
            }

            var caps = dev.Caps;
            int maxLayers = dev.Present ? caps.MaxTerrainLayers : 1;
            bool single = !dev.Present || dev.Flag64;   // || GIsEditor
            s.Passes.Clear();
            var cur = new List<int>();
            for (int i = 0; i < shown.Count;)
            {
                var tex = t.Layers[shown[i]].Texture is { IsTexture: true } tx ? tx : null;
                if (!single && tex != null && !tex.IsTransparent && !dev.IsOpenGL && !dev.IsPixomatic)
                {
                    for (; i < shown.Count; i++)
                    {
                        var l = t.Layers[shown[i]].Texture;
                        if (l == null || !l.IsTexture || l.IsTransparent) { i--; break; }
                        cur.Add(shown[i]);
                        if (maxLayers <= cur.Count) break;
                    }
                    if (cur.Count == 0) { i++; continue; }
                    var pass = new UE2TerrainPass();
                    s.Passes.Add(pass);
                    int method = cur.Count < 3 || caps.PixelShaderVersion == 0 ? 0 : 1;
                    pass.RenderCombinationNum = GetRenderCombinationNum(t, cur, method);
                    cur.Clear();
                    i++;
                }
                else
                {
                    cur.Add(shown[i]);
                    var pass = new UE2TerrainPass();
                    s.Passes.Add(pass);
                    pass.RenderCombinationNum = GetRenderCombinationNum(t, cur, 2);
                    cur.Clear();
                    single = true;
                    i++;
                }
            }

            int fv = s.FirstVertex, w = s.QuadsX + 1;
            for (int pi = 0; pi < s.Passes.Count; pi++)
            {
                var pass = s.Passes[pi];
                pass.Indices.Clear(); pass.NumTriangles = 0;
                for (int y = 0; y < s.QuadsY; y++)
                    for (int x = 0; x < s.QuadsX; x++)
                    {
                        int q = hx * (s.OffsetY + y) + s.OffsetX + x;
                        if (!Bit(t.QuadVisibilityBitmap, q)) continue;
                        int v0 = w * y + fv + x, v1 = v0 + 1, v3 = (y + 1) * w + fv + 1 + x, v2 = v3 - 1;
                        bool turn = Bit(t.EdgeTurnBitmap, q);
                        if (pi == 0 || PassShouldRenderTriangle(t, s, pi, x, y, 0, turn ? 1 : 0))
                        {
                            if (!turn) Add3(pass, v0, v2, v3); else Add3(pass, v0, v2, v1);
                            pass.NumTriangles++;
                        }
                        if (pi != 0 && !PassShouldRenderTriangle(t, s, pi, x, y, 1, turn ? 1 : 0)) continue;
                        if (!turn) Add3(pass, v0, v3, v1); else Add3(pass, v2, v3, v1);
                        pass.NumTriangles++;
                    }
                pass.NumIndices = pass.Indices.Count;
                if (pass.NumIndices == 0) { s.Passes.RemoveAt(pi); pi--; continue; }
                pass.MinIndex = 0x7fffffff; pass.MaxIndex = 0;
                foreach (ushort ix in pass.Indices) { if (ix < (uint)pass.MinIndex) pass.MinIndex = ix; if ((uint)pass.MaxIndex < ix) pass.MaxIndex = ix; }
            }

            s.Indices.Clear(); s.NumTriangles = 0;
            for (int y = 0; y < s.QuadsY; y++)
                for (int x = 0; x < s.QuadsX; x++)
                {
                    int q = hx * (s.OffsetY + y) + s.OffsetX + x;
                    if (!Bit(t.QuadVisibilityBitmap, q)) continue;
                    int v0 = w * y + fv + x, v1 = v0 + 1, v3 = (y + 1) * w + fv + 1 + x, v2 = v3 - 1;
                    if (!Bit(t.EdgeTurnBitmap, q)) { s.Indices.Add((ushort)v0); s.Indices.Add((ushort)v2); s.Indices.Add((ushort)v3); s.Indices.Add((ushort)v0); s.Indices.Add((ushort)v3); }
                    else { s.Indices.Add((ushort)v0); s.Indices.Add((ushort)v2); s.Indices.Add((ushort)v1); s.Indices.Add((ushort)v2); s.Indices.Add((ushort)v3); }
                    s.Indices.Add((ushort)v1);
                    s.NumTriangles += 2;
                }
            s.NumIndices = s.Indices.Count; s.MinIndex = 0x7fffffff; s.MaxIndex = 0;
            foreach (ushort ix in s.Indices) { if (ix < (uint)s.MinIndex) s.MinIndex = ix; if ((uint)s.MaxIndex < ix) s.MaxIndex = ix; }
            s.Revision++;

            // centre and radius [0x1052e7b0..0x1052e8ec]: p00 + (pY - p00) / 2 + (pX - p00) / 2, each sum stored to float;
            // FVector::operator/(2) is an exact halving. Radius: sqrt((dx*dx + dz*dz) + dy*dy) in the register.
            UEVector p00 = t.Vertices[hx * s.OffsetY + s.OffsetX], pY = t.Vertices[(s.QuadsY + s.OffsetY) * hx + s.OffsetX],
                     pX = t.Vertices[s.QuadsX + hx * s.OffsetY + s.OffsetX];
            UEVector dX = new(pX.x - p00.x, pX.y - p00.y, pX.z - p00.z), dY = new(pY.x - p00.x, pY.y - p00.y, pY.z - p00.z);
            UEVector c = new(p00.x + dY.x * 0.5f, p00.y + dY.y * 0.5f, p00.z + dY.z * 0.5f);
            s.Center = new UEVector(c.x + dX.x * 0.5f, c.y + dX.y * 0.5f, c.z + dX.z * 0.5f);
            double ddx = (double)p00.x - s.Center.x, ddy = (double)p00.y - s.Center.y, ddz = (double)p00.z - s.Center.z;
            s.Radius = (float)Math.Sqrt(ddx * ddx + ddz * ddz + ddy * ddy);
            // the sector's index in the terrain's Sectors, then UpdateDecorations(it) [0x1052e8f0..0x1052e913]
            int si = Array.IndexOf(t.Sectors, s);
            if (si != -1) UpdateDecorations(t, si);
        }

        // Every decoration layer's block of sector `si` rebuilt. First call (DecoLayerData.Num == 0): DecoLayerData sized
        // DecoLayers.Num x Sectors.Num [0x1052bef5..0x1052bf30]. Per layer: the block emptied, its Location / Radius the
        // sector's Center / Radius; a layer with a StaticMesh and a DensityMap then reseeds Core's stream:
        // appSRandInit(Seed + si) [0x1052c045], and for each quad of the sector (y outer, x inner) that is visible
        // (QuadVisibilityBitmap) or ShowOnInvisibleTerrain, MaxPerQuad candidates: alpha = GetLayerAlpha(x, y, 0, DensityMap)
        // * (1/255) stored, r = appSRand, accepted when DensityMultiplier.GetSRand (in the register) * alpha > r. An
        // accepted one appends a zeroed DecoInfo and draws r1, r2 (appSRand, stored): a point of the quad's triangle
        // (r1 > r2: vertices (x,y) (x+1,y) (x+1,y+1) round (x+1,y); else (x,y) (x,y+1) (x+1,y+1) round (x,y+1)) and that
        // triangle's normal (SafeNormal, flipped up, flipped again for Inverted); AlignToTerrain picks the normal, else
        // (0,0,1) / (0,0,-1) for Inverted; Rotation = that vector's Rotation() with Pitch - 0x4000, RandomYaw: Yaw =
        // ftol(appSRand * 65535); Location = point + vector * DecoLayerOffset; Scale = ScaleMultiplier.GetSRand (Y, X, Z
        // draws); Distance = the instance's index in the sector; Color = the sector's terrain vertex colour (x,y) of its
        // vertex stream, or 0xff7f7f7f with DisregardTerrainLighting. The x87 chains follow [0x1052c0de..0x1052c62f].
        // ScaleMap / ColorMap (+0x4 / +0xc: FStaticTexture::GetRawTextureData texel scaling Scale / Color [0x1052c650..
        // 0x1052c87c]) are set on no shipped layer: refused loudly.
        // Original: Engine.dll ?UpdateDecorations@ATerrainInfo@@QAEXH@Z [HP3 0x1052bec0]
        // Original: Core.dll ?appSRandInit@@YAXH@Z [HP3 0x10118c60]   GSRandSeed = Seed
        public static void UpdateDecorations(UE2TerrainRenderData t, int si)
        {
            if (t.DecoLayerData == null || t.DecoLayerData.Length == 0)
            {
                t.DecoLayerData = new UE2DecoSectorInfo[t.DecoLayers.Length][];
                for (int l = 0; l < t.DecoLayers.Length; l++)
                {
                    t.DecoLayerData[l] = new UE2DecoSectorInfo[t.Sectors.Length];
                    for (int k = 0; k < t.Sectors.Length; k++) t.DecoLayerData[l][k] = new UE2DecoSectorInfo();
                }
            }
            var s = t.Sectors[si];
            int hx = t.HeightmapX;
            for (int l = 0; l < t.DecoLayers.Length; l++)
            {
                var blk = t.DecoLayerData[l][si];
                blk.DecoInfo.Clear();
                blk.Location = s.Center; blk.Radius = s.Radius;
                var d = t.DecoLayers[l];
                int index = 0;
                if (d.StaticMesh == 0 || d.DensityMap == null) continue;
                if (d.ScaleMap != null || d.ColorMap != null)
                    throw new NotSupportedException($"UpdateDecorations: DecoLayers[{l}] has a ScaleMap / ColorMap (FStaticTexture texel branch [0x1052c650..0x1052c87c], no shipped layer sets one) - not ported");
                var rand = t.SRand ?? throw new InvalidOperationException("UpdateDecorations: the terrain has no appSRand stream (UE2TerrainRenderData.SRand)");
                rand.Seed = unchecked((uint)(d.Seed + si));
                for (int y = 0; y < s.QuadsY; y++)
                    for (int x = 0; x < s.QuadsX; x++)
                    {
                        int gx = s.OffsetX + x, gy = s.OffsetY + y;
                        if (d.ShowOnInvisibleTerrain == 0 && !Bit(t.QuadVisibilityBitmap, hx * gy + gx)) continue;
                        for (int c = 0; c < d.MaxPerQuad; c++)
                        {
                            float alpha = (float)(GetLayerAlpha(t, gx, gy, 0, d.DensityMap) * (double)Inv255);
                            float r = (float)UE2Math.SRand(rand);
                            double g = GetSRand(rand, d.DensityMultiplier);
                            if (!(g * alpha > r)) continue;   // fcomp; test ah, 0x41 [0x1052c108]
                            float r1 = (float)UE2Math.SRand(rand), r2 = (float)UE2Math.SRand(rand);
                            UEVector P, N;
                            if (r1 > r2)   // [0x1052c184]: (x,y) (x+1,y) (x+1,y+1) round B = (x+1,y)
                            {
                                UEVector A = t.Vertices[hx * gy + gx], B = t.Vertices[hx * gy + gx + 1], C = t.Vertices[hx * (gy + 1) + gx + 1];
                                float az = Sub(A.z, B.z), ay = Sub(A.y, B.y), ax = Sub(A.x, B.x);
                                float cz = Sub(C.z, B.z), cy = Sub(C.y, B.y), cx = Sub(C.x, B.x);
                                double zr = (double)cz * r2;
                                float yr = (float)((double)cy * r2), xr = (float)((double)cx * r2);
                                double w = 1.0 - r1;
                                double zt = az * w;
                                float yt = (float)(w * ay), xt = (float)(w * ax);
                                zt += B.z;
                                yt = (float)((double)yt + B.y);
                                float xb = (float)((double)xt + B.x);
                                P = new UEVector((float)((double)xb + xr), (float)((double)yt + yr), (float)(zr + zt));
                                N = new UEVector(Cross(cz, ay, cy, az), Cross(cx, az, cz, ax), Cross(cy, ax, cx, ay));
                            }
                            else           // [0x1052c2f3]: (x,y) (x,y+1) (x+1,y+1) round D = (x,y+1)
                            {
                                UEVector A = t.Vertices[hx * gy + gx], D = t.Vertices[hx * (gy + 1) + gx], C = t.Vertices[hx * (gy + 1) + gx + 1];
                                float az = Sub(A.z, D.z), ay = Sub(A.y, D.y), ax = Sub(A.x, D.x);
                                float cz = Sub(C.z, D.z), cy = Sub(C.y, D.y), cx = Sub(C.x, D.x);
                                double w = 1.0 - r2;
                                float zt = (float)(cz * w), yt = (float)(cy * w), xt = (float)(cx * w);
                                double zr = (double)az * r1, yr = (double)ay * r1;
                                float xr = (float)((double)ax * r1);
                                float zd = (float)(zr + D.z), yd = (float)(yr + D.y), xd = (float)((double)xr + D.x);
                                P = new UEVector((float)((double)xd + xt), (float)((double)yd + yt), (float)((double)zd + zt));
                                N = new UEVector(Cross(cz, ay, cy, az), Cross(cx, az, cz, ax), Cross(cy, ax, cx, ay));
                            }
                            N = UE2Math.SafeNormal(N);
                            if (N.z < 0f) N = Neg(N);   // fcomp 0; test ah, 5; jp: C0 alone [0x1052c480]
                            if (t.Inverted) N = Neg(N);
                            UEVector v = d.AlignToTerrain != 0 ? N : new UEVector(0f, 0f, t.Inverted ? -1f : 1f);
                            UERotator rot = UE2Math.Rotation(v);
                            rot.Pitch = unchecked(rot.Pitch - 0x4000);
                            if (d.RandomYaw != 0) rot.Yaw = UE2Math.Ftol(UE2Math.SRand(rand) * (double)YawScale);
                            float ox = (float)((double)v.x * t.DecoLayerOffset), oy = (float)((double)v.y * t.DecoLayerOffset), oz = (float)((double)v.z * t.DecoLayerOffset);
                            var di = new UE2DecoInfo
                            {
                                Location = new UEVector((float)((double)P.x + ox), (float)((double)P.y + oy), (float)((double)P.z + oz)),
                                Rotation = rot,
                            };
                            di.Scale = GetSRand(rand, d.ScaleMultiplier);
                            di.Distance = index++;
                            di.Color = d.DisregardTerrainLighting != 0 ? 0xff7f7f7fu
                                : t.VertexStreams[s.StreamIndex].Vertices[s.FirstVertex + x + (s.QuadsX + 1) * y].Color;
                            blk.DecoInfo.Add(di);
                        }
                    }
            }
        }

        static readonly float Inv255 = BitConverter.Int32BitsToSingle(0x3b808081);     // [HP3 Engine 0x106521b8]
        static readonly float YawScale = BitConverter.Int32BitsToSingle(0x477fff00);   // 65535.0 [HP3 Engine 0x10673e44]
        static float Sub(float a, float b) => (float)((double)a - b);
        // fld a; fmul b; fld c; fmul d; fsubp: both products exact at PC53, one rounding, stored
        static float Cross(float a, float b, float c, float d) => (float)((double)a * b - (double)c * d);
        // fmul -1.0 [HP3 Engine 0x10667370], stored
        static UEVector Neg(UEVector v) => new UEVector(-v.x, -v.y, -v.z);

        // Original: Core.dll ?GetSRand@FRange@@QBEMXZ [HP3 0x101057f0]   appSRand * (Min - Max) + Max, st0
        static double GetSRand(UE2SRand s, in FRange g) => UE2Math.SRand(s) * ((double)g.Min - g.Max) + g.Max;

        // Original: Core.dll ?GetSRand@FRangeVector@@QBE?AVFVector@@XZ [HP3 0x10105d10]   draws Y, X, Z; each stored
        static UEVector GetSRand(UE2SRand s, in FRangeVector g)
        {
            float y = (float)GetSRand(s, g.Y), x = (float)GetSRand(s, g.X), z = (float)GetSRand(s, g.Z);
            return new UEVector(x, y, z);
        }

        static void Add3(UE2TerrainPass p, int a, int b, int c) { p.Indices.Add((ushort)a); p.Indices.Add((ushort)b); p.Indices.Add((ushort)c); }

        // Original: Engine.dll ?GetRenderCombinationNum@ATerrainInfo@@QAEHAAV?$TArray@H@@W4ETerrainRenderMethod@@@Z [HP3 0x1052d790]
        public static int GetRenderCombinationNum(UE2TerrainRenderData t, List<int> layers, int method)
        {
            for (int i = 0; i < t.RenderCombinations.Count; i++)
            {
                var c = t.RenderCombinations[i];
                if (c.RenderMethod != method || c.Layers.Length != layers.Count) continue;
                int k = 0;
                while (k < layers.Count && layers[k] == c.Layers[k]) k++;
                if (k == layers.Count) return i;
            }
            t.RenderCombinations.Add(new UE2TerrainCombination { Layers = layers.ToArray(), RenderMethod = method });
            return t.RenderCombinations.Count - 1;
        }

        // Original: Engine.dll ?GetLayerAlpha@ATerrainInfo@@QAEEHHHPAVUTexture@@@Z [HP3 0x10524910]
        // Texture null: the layer's AlphaMap (layer -1: TerrainMap), none -> 0. Layer != -2 scales X, Y from heightmap to
        // texture size (integer division). P8: R of the palette colour; RGBA8: A; L8 (9): the byte; other formats 0.
        public static byte GetLayerAlpha(UE2TerrainRenderData t, int x, int y, int layer, UE2TerrainTexture tex)
        {
            if (tex == null)
            {
                tex = layer == -1 ? t.TerrainMap : t.Layers[layer]?.AlphaMap;
                if (tex == null) return 0;
            }
            if (layer != -2) { x = tex.USize * x / t.HeightmapX; y = tex.VSize * y / t.HeightmapY; }
            if (tex.Mip0 == null) return 0;
            switch (tex.Format)
            {
                case 0: return (byte)(tex.Palette[tex.Mip0[x + tex.USize * y]] >> 16);
                case 5: return tex.Mip0[(tex.USize * y + x) * 4 + 3];
                case 9: return tex.Mip0[x + tex.USize * y];
                default: return 0;
            }
        }

        // Original: Engine.dll ?GetTextureColor@ATerrainInfo@@QAE?AVFColor@@HHPAVUTexture@@@Z [HP3 0x10524ad0]
        // Heightmap X, Y scaled to the texture by integer division; RGBA8 with a mip only, else 0.
        public static uint GetTextureColor(UE2TerrainRenderData t, int x, int y, UE2TerrainTexture tex)
        {
            int u = tex.USize * x / t.HeightmapX, v = tex.VSize * y / t.HeightmapY;
            if (tex.Mip0 == null || tex.Format != 5) return 0;
            return tex.Texel(tex.USize * v + u);
        }

        // Original: Engine.dll ?IsSectorAll@UTerrainSector@@QAEHHE@Z [HP3 0x10526f80]
        // f = float(AlphaMap.USize / HeightmapX); the alpha texels floor(OffsetX*f)..ceil((QuadsX+OffsetX)*f) (clamped to
        // USize-1) by floor(OffsetY*f)..ceil((QuadsY+OffsetY)*f) (clamped to VSize-1) all equal Value. Each product is
        // stored to float for appFloor / appCeil.
        public static bool IsSectorAll(UE2TerrainRenderData t, UE2TerrainSectorState s, int layer, byte value)
        {
            var a = t.Layers[layer].AlphaMap;
            float f = (float)((double)a.USize / t.HeightmapX);
            int x0 = UE2Math.Floor((float)(s.OffsetX * (double)f)), x1 = Ceil((float)((s.QuadsX + s.OffsetX) * (double)f));
            int y0 = UE2Math.Floor((float)(s.OffsetY * (double)f)), y1 = Ceil((float)((s.QuadsY + s.OffsetY) * (double)f));
            if (a.USize - 1 < x1) x1 = a.USize - 1;
            if (a.VSize - 1 < y1) y1 = a.VSize - 1;
            for (int x = x0; x <= x1; x++)
                for (int y = y0; y <= y1; y++)
                    if (GetLayerAlpha(t, x, y, -2, a) != value) return false;
            return true;
        }

        // Original: Core.dll ?appCeil@@YAHM@Z [HP3 0x10118c90]   msvcr70 ceil of the float as a double, then _ftol2
        static int Ceil(float v) => UE2Math.Ftol(Math.Ceiling((double)v));

        // Original: Engine.dll ?IsTriangleAll@UTerrainSector@@QAEHHHHHHE@Z [HP3 0x10527140]
        // The layer's alpha over one triangle of quad (X, Y) all equal Value. Tri 0/1 and Turn select the triangle as
        // GenerateTriangles builds it. An alpha map of the heightmap's size reads the three corner texels; another size
        // reads the texels of the scaled quad on the triangle's side of the diagonal.
        public static bool IsTriangleAll(UE2TerrainRenderData t, UE2TerrainSectorState s, int layer, int x, int y, int tri, int turn, byte value)
        {
            var a = t.Layers[layer].AlphaMap ?? throw new InvalidOperationException("IsTriangleAll: AlphaMap assertion [0x10527185]");
            if (a.USize != a.VSize) throw new InvalidOperationException("IsTriangleAll: AlphaMap->USize == AlphaMap->VSize assertion");
            bool Is(int px, int py) => GetLayerAlpha(t, px, py, -2, a) == value;
            if ((float)a.USize == (float)t.HeightmapX)
            {
                x += s.OffsetX; y += s.OffsetY;
                if (turn == 0)
                {
                    if (tri == 0) { if (!Is(x, y)) return false; y++; if (!Is(x, y)) return false; }
                    else { if (!Is(x, y)) return false; if (!Is(x + 1, y + 1)) return false; }
                }
                else if (tri == 0) { if (!Is(x, y)) return false; if (!Is(x, y + 1)) return false; }
                else { if (!Is(x, y + 1)) return false; if (!Is(x + 1, y + 1)) return false; }
                return Is(x + 1, y);
            }
            float f = (float)((double)a.USize / t.HeightmapX);
            int x0 = UE2Math.Floor((float)((s.OffsetX + x) * (double)f));
            int n = Ceil((float)((s.OffsetX + 1 + x) * (double)f));
            int y0 = UE2Math.Floor((float)((s.OffsetY + y) * (double)f));
            n -= x0;
            for (int i = 0; i <= n; i++)
            {
                if (turn == 0 && tri == 0) { for (int j = n; i <= j; j--) if (!Is(i + x0, j + y0)) return false; }
                else if (turn == 0) { for (int j = 0; j <= i; j++) if (!Is(i + x0, j + y0)) return false; }
                else if (tri == 0) { for (int j = 0; j <= n - i; j++) if (!Is(i + x0, j + y0)) return false; }
                else { for (int j = n; n - i <= j; j--) if (!Is(i + x0, j + y0)) return false; }
            }
            return true;
        }

        // Original: Engine.dll ?PassShouldRenderTriangle@UTerrainSector@@QAEHHHHHH@Z [HP3 0x105275f0]
        // Single-layer pass (method 2): no if every layer of the pass is all 0 over the triangle, or a layer of a later pass
        // with an opaque Texture is all 255 over it; else yes. Other methods: pass 0 yes; else yes unless every layer's
        // LayerWeightMap is 0xff000000 at the quad's four corners (Tri and Turn not read).
        public static bool PassShouldRenderTriangle(UE2TerrainRenderData t, UE2TerrainSectorState s, int pass, int x, int y, int tri, int turn)
        {
            var c = t.RenderCombinations[s.Passes[pass].RenderCombinationNum];
            if (c.RenderMethod == 2)
            {
                bool any = false;
                foreach (int l in c.Layers) if (!IsTriangleAll(t, s, l, x, y, tri, turn, 0)) { any = true; break; }
                if (!any) return false;
                for (int q = pass + 1; q < s.Passes.Count; q++)
                    foreach (int l in t.RenderCombinations[s.Passes[q].RenderCombinationNum].Layers)
                        if (!t.Layers[l].Texture.IsTransparent && IsTriangleAll(t, s, l, x, y, tri, turn, 0xff)) return false;
                return true;
            }
            if (pass == 0) return true;
            int qx = s.OffsetX + x, qy = s.OffsetY + y;
            foreach (int l in c.Layers)
            {
                var w = t.Layers[l].LayerWeightMap;
                if (GetTextureColor(t, qx, qy, w) != 0xff000000u || GetTextureColor(t, qx + 1, qy, w) != 0xff000000u ||
                    GetTextureColor(t, qx + 1, qy + 1, w) != 0xff000000u || GetTextureColor(t, qx, qy + 1, w) != 0xff000000u) return true;
            }
            return false;
        }

        // Original: Engine.dll ?GetVertexNormal@ATerrainInfo@@QAE?AVFVector@@HH@Z [HP3 0x10524cd0]
        // Sum of the face normal pairs of the (up to) four quads around the vertex, then SafeNormal (negated when Inverted).
        // Rounding as the body stores [0x10524cfa..0x10524de2]: each pair sum (Normal1 + Normal2) of the own quad is stored;
        // a neighbour's x and y pair sums stay in the register and are added to the stored total; its z pair sum is
        // stored first.
        public static UEVector GetVertexNormal(UE2TerrainRenderData t, int x, int y)
        {
            int hx = t.HeightmapX;
            var n = t.FaceNormals;
            var e = n[hx * y + x];
            float sx = e.Normal2.x + e.Normal1.x, sy = e.Normal2.y + e.Normal1.y, sz = e.Normal2.z + e.Normal1.z;
            void Neighbour(in FTerrainNormalPair p)
            {
                double px = (double)p.Normal2.x + p.Normal1.x, py = (double)p.Normal2.y + p.Normal1.y;
                float pz = p.Normal2.z + p.Normal1.z;
                sx = (float)(px + sx); sy = (float)(sy + py); sz = sz + pz;
            }
            if (x > 0) Neighbour(n[hx * y + x - 1]);
            if (y > 0)
            {
                Neighbour(n[(y - 1) * hx + x]);
                if (x > 0) Neighbour(n[(y - 1) * hx + x - 1]);
            }
            var r = UE2Math.SafeNormal(new UEVector(sx, sy, sz));
            return t.Inverted ? new UEVector(-r.x, -r.y, -r.z) : r;
        }
    }
}
