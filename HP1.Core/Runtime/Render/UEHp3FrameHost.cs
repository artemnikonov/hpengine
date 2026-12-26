// HP3 stage 4 (D-93): a booted map's frame - the Core frame owner (UE2PlayerSceneNode / UE2LevelSceneNode) fed from the
// running level's objects after a tick, the way UGameEngine::Draw renders the viewport (UEHp3Boot: the product's HP3 game
// and runtime_poc --hp3-boot with HP3_BOOT_FRAME).
// The map data the walk reads that is not level state (surface materials' RequiresSorting, brush FPolys) is read from the
// shipped packages; the brush matrices and zone actors come from the live objects. What is not collected yet is listed
// in UE2LevelFrame.NotPorted; what cannot be supplied stops the frame (REFUSED).
// The list is finished here for the frontend: SetMaterial compiles through Core's binder over the material objects
// (UE2MaterialGraph), and Image gives the pixels Core decodes for a texture node (UE2TextureData), so the frames can be
// written as UE2FrameFile (HP3_BOOT_FRAME_BIN) and executed by HPEngine --hp3-gpu, or handed in memory to the product's
// executor (UE2FinishedFrame). Each asset path is resolved once.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HP1.Core;
using HP1.UEScript;
using HP1.UEScript.Render;
using UELib.Core;

namespace HP1.UEScript;

public sealed class UEHp3FrameHost : IUE2ActorAssets
{
    readonly UEPackageReader reader; readonly UE2Model model; readonly UClass objCls;
    readonly Func<string, UEObject> load; readonly Func<int, UEObject> mapObject; readonly Func<int, bool> eliminated; readonly string root;
    readonly Dictionary<int, FPolyRecord[]> polysOfModel = new();
    readonly Dictionary<int, bool> sorting = new();
    readonly Dictionary<UEObject, string> paths = new(ReferenceEqualityComparer.Instance);
    readonly Dictionary<UEMaterialNode, UE2TextureImage> images = new(ReferenceEqualityComparer.Instance);
    readonly Dictionary<string, int> brushExports = new(StringComparer.OrdinalIgnoreCase);
    readonly UEHp3TerrainLoad.Ctx assets;
    readonly UE2MaterialGraph graph;
    readonly UE2MaterialBinder binder;
    readonly UE2ProceduralTextures procedural;   // Fire.dll's textures: ticked by UTexture::Get's Update, pixels per change
    public UE2ProceduralTextures ProceduralTextures => procedural;
    readonly UE2MovieTextures movies;            // UMovieTexture: ticked by the same Update, its mip from the FMovie
    public UE2MovieTextures MovieTextures => movies;
    public readonly SortedDictionary<string, int> ImageRefused = new(StringComparer.Ordinal);   // texture nodes without pixels, why
    readonly UEMaterialNode defaultMaterial;
    readonly bool useStaticMeshBatching, showLightStats, statsOn;
    UE2LevelRender actorRender;                     // the running level's render data (ULevel::BuildRenderData at the first frame)
    UEObject levelInfoNow;
    public SortedDictionary<string, int> ActorsSkipped => actorRender?.Skipped;   // actors left undrawn this frame, why

    // eliminated: the map exports LoadMap's CollectGarbage removed (UEHp3Boot.Eliminated; null: none, the Entry map)
    public UEHp3FrameHost(string root, UEClassRegistry reg, UEPackageReader reader, UE2Model model, Func<int, UEObject> mapObject, Func<int, bool> eliminated = null)
    {
        this.root = root; this.reader = reader; this.model = model; this.mapObject = mapObject; this.eliminated = eliminated;
        objCls = reg.Find("Core", "Object");
        var loadPath = UEHp3Assets.PackageObjectLoader(root, reg);
        load = p => { var o = loadPath(p); paths.TryAdd(o, p); return o; };
        assets = new UEHp3TerrainLoad.Ctx { Root = root, Reg = reg };
        // the level's material graph, made by its projector natives before the first frame (a projector attached at
        // BeginPlay keeps its surface material's node for the frame): one node per material object, the frame's loads from here
        graph = UEHp3Projectors.Current?.SurfaceGraph ?? new UE2MaterialGraph(Resolve);
        graph.Resolve = Resolve;
        graph.Label = o => paths.TryGetValue(o, out string p) ? p : o.Class.Name.ToString();
        // the Material class default object's DefaultMaterial (UMaterialCompiler's default; UE2StaticMeshDraw reads the same)
        var matDefault = new UEObject { Class = reg.Find("Engine", "Material") ?? throw new InvalidDataException("no Engine.Material class") };
        matDefault.LoadDefaults();
        defaultMaterial = graph.Node(matDefault.GetProp("DefaultMaterial"));
        UE2BspLightPass.DefaultMaterial = defaultMaterial;
        // Engine +0xa0 bit 2: the GameEngine class default (no shipped ini sets UseStaticMeshBatching)
        var engDefault = new UEObject { Class = reg.Find("Engine", "GameEngine") ?? throw new InvalidDataException("no Engine.GameEngine class") };
        engDefault.LoadDefaults();
        useStaticMeshBatching = engDefault.GetZ("UseStaticMeshBatching");
        showLightStats = engDefault.GetZ("bShowLightStats");
        // FStats::Render [HP3 0x1051a5e0] draws only when Engine +0x5c/+0x60/+0x68/+0x6c/+0x80/+0x88/+0x8c or GStats +0x114/+0x118
        // is set. All are written only by UEngine::Exec STAT [HP3 0x10409660] (refused: StopOnWords), so they keep the
        // class defaults (none is config); GStats' two start at 0.
        statsOn = new[] { "bShowFrameRate", "bShowRenderStats", "bShowGameStats", "bShowNetStats", "bShowAudioStats", "bShowKWStats", "bLogFrameRate" }
            .Any(n => Convert.ToInt32(engDefault.GetProp(n) ?? 0) != 0);
        binder = new UE2MaterialBinder(UE2MaterialBinder.CaptureDeviceCaps(), defaultMaterial,
            o => UE2MaterialBinder.CoreNode(o, x => x switch
            {
                UEMaterialNode mn => mn,
                UE2ModelRef r => graph.Node(r.Index == 0 ? null : load(reader.ObjectFullPath(r.Index))),
                UE2TerrainTexture tt => TerrainTextureNode(tt),
                UE2NativeTextChunk ch => NativeTextNode(ch),
                UE2VectorFontPage vp => VectorPageNode(vp),
                _ => graph.Node(x),
            }));
        textureClass = reg.Find("Engine", "Texture") ?? throw new InvalidDataException("no Engine.Texture class");
        procedural = new UE2ProceduralTextures(n => Decode(n), FractalRandom.Shared);
        procedural.LoadTime = ViewportClock();
        if (Environment.GetEnvironmentVariable("HP3_PROCTEX_CASES") is { } pcf) procedural.CaseLog = new StreamWriter(pcf) { AutoFlush = true };
        movies = new UE2MovieTextures(n => graph.Objects.GetValueOrDefault(n)) { LoadTime = procedural.LoadTime };
        if (Environment.GetEnvironmentVariable("HP3_MOVIETEX_CASES") is { } mcf) movies.CaseLog = new StreamWriter(mcf) { AutoFlush = true };
        binder.UpdateTexture = n =>
        {
            try { procedural.Update(n, viewportTime); movies.Update(n, viewportTime); }
            catch (Exception x) when (x is NotSupportedException or InvalidDataException or ArgumentException) { ImageRefused[$"{n.Id}: {x.Message}"] = 1; }
        };
        // the textures the update above does something for (both Update bodies return at once for any other)
        binder.TextureTicks = n => UE2ProceduralTextures.Is(n) || UE2MovieTextures.Is(n);
        // FBspLightDrawList::Render's process-wide UFinalBlend / UCombiner and UMeshEmitter::RenderParticles' ColorModifier / Shader: StaticConstructObject of the class (its defaults)
        UE2BspLightPass.ResetStatics();
        UE2ShadowBitmap.ResetStatics();
        UE2MeshEmitterRender.ResetStatics();
        UE2TerrainDecorations.ResetStatics();
        UE2BspLightPass.ClassDefaults = cls =>
        {
            var o = new UEObject { Class = reg.Find("Engine", cls) ?? throw new InvalidDataException($"no Engine.{cls} class") };
            o.LoadDefaults();
            return graph.Node(o);
        };
    }

    // The map's TerrainInfo actors as loaded (UEHp3TerrainLoad.Load over the export of the live object), one render
    // data per actor for the whole run (its first Render builds it: CheckComputeDataOnLoad).
    readonly UClass textureClass;
    readonly Dictionary<UEObject, UE2TerrainRenderData> terrains = new(ReferenceEqualityComparer.Instance);
    Dictionary<UEObject, int> exportOf;
    public UE2TerrainRenderData Terrain(UEObject zoneActor, int k)
    {
        var to = (zoneActor.GetProp("Terrains") as System.Collections.IList)?[k] as UEObject ?? throw new NotSupportedException($"zone Terrains[{k}] is not an object");
        if (terrains.TryGetValue(to, out var t)) return t;
        if (exportOf is null)
        {
            exportOf = new(ReferenceEqualityComparer.Instance);
            for (int i = 1; i <= reader.Exports.Length; i++) if (mapObject(i) is { } o) exportOf.TryAdd(o, i);
        }
        if (!exportOf.TryGetValue(to, out int ei)) throw new NotSupportedException("a TerrainInfo that is not a map export (spawned) is not read");
        PackageExport e = reader.Exports[ei - 1];
        var (tags, end) = UEHp3TerrainLoad.Flat(reader, e, UEHp3TerrainLoad.ClassOf(assets, reader, e));
        if (tags.ContainsKey("TerrainInfo.CollapsedLayers")) throw new NotSupportedException("TerrainInfo.CollapsedLayers (Render path B input) is not read");
        var made = UEHp3TerrainLoad.Load(assets, reader, e, tags, end, objCls, $"{reader.PackageName}:{ei}").T;
        made.SRand = SRand;
        return terrains[to] = made;
    }
    // Core's appSRand stream (the level's IUE2EmitterWorld.SRand): the terrains' UpdateDecorations reseed it
    public UE2SRand SRand { get; init; }

    // A terrain texture as a material node: a package texture is its object's node (pixels through Image); a texture the
    // terrain bodies made (LayerWeightMap, CombinedWeightMaps: ConstructObject<UTexture>, then Init) is a Texture object of
    // the class defaults with the Format / USize / VSize Init left, its pixels the bodies' mip 0 and CreateMips' mips.
    readonly Dictionary<UE2TerrainTexture, UEMaterialNode> madeTextures = new(ReferenceEqualityComparer.Instance);
    readonly Dictionary<UEMaterialNode, UE2TextureImage> madeImages = new(ReferenceEqualityComparer.Instance);
    UEMaterialNode TerrainTextureNode(UE2TerrainTexture tt)
    {
        if (tt is null) return null;
        if (assets.Keys.TryGetValue(tt, out var key)) return graph.Node(load(UEHp3TerrainLoad.Open(assets, key.Pkg).ObjectFullPath(key.Export)));
        if (madeTextures.TryGetValue(tt, out var n)) return n;
        if (tt.Format != UE2TextureData.TEXF_RGBA8 || tt.Mip0 is null) throw new NotSupportedException($"terrain texture {tt.Name}: format {tt.Format}");
        var o = new UEObject { Class = textureClass };
        o.LoadDefaults();
        n = madeTextures[tt] = graph.Node(o);
        n.Id = tt.Name;
        n.V["Format"] = tt.Format; n.V["USize"] = (uint)tt.USize; n.V["VSize"] = (uint)tt.VSize;
        madeImages[n] = new UE2TextureImage { D3DFormat = UE2TextureData.D3DFMT_A8R8G8B8, Width = tt.USize, Height = tt.VSize, Mips = tt.Mips.Prepend(tt.Mip0).ToArray() };
        return n;
    }

    // A native-font text chunk's texture as the original makes it (FUN_103fa050 [HP3 0x103fa050]): a transient UTexture,
    // Format TEXF_RGBA8 (+0x3c = 5), Init(256, 256) (USize / VSize / UClamp / VClamp 256, UBits / VBits 8, one zeroed mip),
    // bMasked (+0x80 |= 1), the byte +0x84 = 0 (LODSet, as the terrain textures' same write); +0x80 |= 0x80 once written
    // (a change mark for the upload, not carried). Its texels are UWindowsViewport::BltOSSurfaceToTexture's: 0xffffffff
    // where the OS surface's 8-bit pixel is non-zero, else 0, for the chunk's columns. The atlas slot (U, V) and the rdtsc LRU of the chunk cache are render scheduling: each chunk is its own texture at (0, 0), kept per (font,
    // text, x0) as the original's cache key (font, text, x0) [FUN_103f7b20].
    // Original: Engine.dll not exported: FUN_103fa050 [HP3 0x103fa050] (called from DrawStringZ 0x103fa7b4, thunk 0x10307946)
    // Original: WinDrv.dll ?BltOSSurfaceToTexture@UWindowsViewport@@UAEXPAXPAVUTexture@@HHHHHH@Z [HP3 thunk 0x111010f5, body 0x11107a80]
    // NOT ORIGINAL (D-44 Interface Size): a chunk at an interface scale above 1 is its own Width·Scale x Height·Scale texture
    // (UE2NativeTextChunk.Scale; USize / VSize as the image), the glyphs rastered at that size.
    // NOT ORIGINAL (UE2Canvas.SmoothText): a Smooth chunk's texels are white with the glyphs' coverage as alpha
    // (UENativeFont.Smooth), the texture bAlphaTexture instead of bMasked, so its edges blend instead of the alpha test's cut.
    readonly Dictionary<(UENativeFont, string, int, int, bool), UEMaterialNode> nativeText = new();
    UEMaterialNode NativeTextNode(UE2NativeTextChunk ch)
    {
        var key = (ch.Font, ch.Text, ch.X0, ch.Scale, ch.Smooth);
        if (nativeText.TryGetValue(key, out var n)) return n;
        // ponytail: the cache is dropped whole past 1024 strings (the original evicts single slots by rdtsc age); at an interface
        // scale the texels grow by scale², so the limit shrinks with it (not below 128: a GUI page's strings).
        if (nativeText.Count >= Math.Max(128, 1024 / (ch.Scale * ch.Scale))) { foreach (var old in nativeText.Values) madeImages.Remove(old); nativeText.Clear(); }
        if (ch.Height > 64) throw new NotSupportedException($"{ch}: a line taller than the original's 64-row OS surface (CreateOSSurface(SizeX, 0x40) at 0x103fa659) is not ported");
        int k = ch.Scale, tw = ch.USize * k, th = ch.VSize * k, w = ch.Width * k, h = ch.Height * k;
        var o = new UEObject { Class = textureClass };
        o.LoadDefaults();
        n = nativeText[key] = graph.Node(o);
        n.Id = ch.ToString();
        n.V["Format"] = UE2TextureData.TEXF_RGBA8; n.V["USize"] = n.V["UClamp"] = (uint)tw; n.V["VSize"] = n.V["VClamp"] = (uint)th;
        n.V["UBits"] = (uint)CeilLog2(tw); n.V["VBits"] = (uint)CeilLog2(th); n.V[ch.Smooth ? "bAlphaTexture" : "bMasked"] = 1; n.V["LODSet"] = 0;
        byte[] on = ch.Smooth ? ch.Font.Smooth(ch.Text, ch.X0, ch.Width, ch.Height, k) : ch.Font.Aliased(ch.Text, ch.X0, ch.Width, ch.Height, k);
        var mip = new byte[tw * th * 4];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                if (on[y * w + x] != 0)
                {
                    mip.AsSpan((y * tw + x) * 4, 3).Fill(0xff);
                    mip[(y * tw + x) * 4 + 3] = ch.Smooth ? on[y * w + x] : (byte)0xff;
                }
        madeImages[n] = new UE2TextureImage { D3DFormat = UE2TextureData.D3DFMT_A8R8G8B8, Width = tw, Height = th, Mips = new[] { mip } };
        return n;
    }
    static int CeilLog2(int v) { int b = 0; while ((1 << b) < v) b++; return b; }

    // NOT ORIGINAL (UE2Canvas.SmoothText; DECISIONS 2026-12-13 "HP3 text in the bundled font"): a bitmap font page drawn with
    // the bundled font. The texture is the page's size times Scale (A8R8G8B8, bAlphaTexture: its edges blend). Each character
    // of the page gets, in its cell scaled by Scale, the bundled font's glyph for that character code (no shipped font has a
    // remap): its alpha the outline's coverage, its colour the page's texel under it where that one is opaque, else the
    // mean of the cell's opaque texels (white without any), so a coloured page keeps its colours. The glyph's size and
    // baseline come from the page's own ink (VectorFontMetrics); its advance is centred in the cell, narrowed to the cell
    // when wider. A character the bundled font has no glyph for, or one below 0x21, keeps the page's own texels (each
    // repeated Scale x Scale). A page whose pixels are not A8R8G8B8 or DXT1 / DXT3 / DXT5 is drawn as it is (the original page's node).
    readonly Dictionary<UE2VectorFontPage, UEMaterialNode> vectorPages = new(ReferenceEqualityComparer.Instance);
    readonly Dictionary<UE2Font, (double PxPerUnit, double Baseline)> vectorMetrics = new(ReferenceEqualityComparer.Instance);
    UEMaterialNode VectorPageNode(UE2VectorFontPage vp)
    {
        if (vectorPages.TryGetValue(vp, out var n)) return n;
        UEMaterialNode orig = graph.Node(vp.Original);
        UE2TextureImage src = Image(orig);
        int k = vp.Scale, tw = (src?.Width ?? 0) * k, th = (src?.Height ?? 0) * k;
        if (src is null || src.Faces != 1 || src.Mips.Length == 0) return vectorPages[vp] = orig;
        // Port (CPU only): the finished pages outlive the level (a frame host is a level's), keyed by everything they are made
        // from: the page's pixels, the font's characters, the scale. Made again for every level, they cost the first menu of
        // each level ~20 ms of its tick on a Steam Deck.
        var key = VectorPageKey(vp, src);
        byte[] mip;
        lock (FinishedPages) FinishedPages.TryGetValue(key, out mip);
        if (mip is null)
        {
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            mip = VectorPagePixels(vp, src);
            UESlow.Note("font pages", vp.ToString(), t0);
            if (mip is null) return vectorPages[vp] = orig;
            lock (FinishedPages) FinishedPages[key] = mip;
        }
        var o = new UEObject { Class = textureClass };
        o.LoadDefaults();
        n = vectorPages[vp] = graph.Node(o);
        n.Id = vp.ToString();
        n.V["Format"] = UE2TextureData.TEXF_RGBA8; n.V["USize"] = n.V["UClamp"] = (uint)tw; n.V["VSize"] = n.V["VClamp"] = (uint)th;
        n.V["UBits"] = (uint)CeilLog2(tw); n.V["VBits"] = (uint)CeilLog2(th); n.V["bAlphaTexture"] = 1; n.V["LODSet"] = 0;
        madeImages[n] = new UE2TextureImage { D3DFormat = UE2TextureData.D3DFMT_A8R8G8B8, Width = tw, Height = th, Mips = new[] { mip } };
        return n;
    }

    static readonly Dictionary<string, byte[]> FinishedPages = new();   // a font page per (font, scale) of the game: a few MB
    static string VectorPageKey(UE2VectorFontPage vp, UE2TextureImage src)
    {
        using var sha = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
        sha.AppendData(src.Mips[0]);
        // the metrics come from the letters H, 0 and x of any page of the font (VectorFontMetrics): its other pages count too
        sha.AppendData(System.Text.Encoding.UTF8.GetBytes(string.Join("|", vp.Font.Pages.Select(p => p?.ToString() ?? "-"))));
        foreach (UE2FontCharacter c in vp.Font.Characters)
            sha.AppendData(System.Runtime.InteropServices.MemoryMarshal.AsBytes<int>(new[] { c.StartU, c.StartV, c.USize, c.VSize, (int)c.TextureIndex }));
        return $"{Convert.ToHexString(sha.GetHashAndReset())} {vp.Page} x{vp.Scale} {src.Width}x{src.Height} f{src.D3DFormat}";
    }

    // The pixels of VectorPageNode's texture (B, G, R, A); null: a page whose format has no decoder here.
    byte[] VectorPagePixels(UE2VectorFontPage vp, UE2TextureImage src)
    {
        byte[] sp = Bgra(src);
        if (sp is null) return null;
        int k = vp.Scale, sw = src.Width, sh = src.Height, tw = sw * k, th = sh * k;
        byte[] mip = new byte[tw * th * 4];
        UETrueType tt = UENativeFonts.Bundled;
        var (ppu, baseline) = VectorFontMetrics(vp.Font, tt);
        UE2FontCharacter[] chars = vp.Font.Characters;
        // CPU only: the glyphs' coverages, computed together on the pool threads (a page of 200 glyphs took 100 ms on the Deck in
        // the tick that first draws the font); the cells are written below, in the characters' order
        var covs = new byte[chars.Length][];
        System.Threading.Tasks.Parallel.For(0x21, Math.Max(0x21, chars.Length), c =>
        {
            UE2FontCharacter fc = chars[c];
            int g = tt.GlyphIndex(c);
            if (g == 0 || fc.TextureIndex != vp.Page || fc.USize <= 0 || fc.VSize <= 0) return;
            int cw = fc.USize * k;
            double adv = tt.Advance(g) * ppu * k, xs = adv > cw ? cw / adv : 1.0, pen = adv > cw ? 0 : (cw - adv) / 2;
            covs[c] = UENativeFont.CellCoverage(tt, g, ppu * k, xs, pen, baseline * k, cw, fc.VSize * k);
        });
        for (int c = 0; c < chars.Length; c++)
        {
            UE2FontCharacter fc = chars[c];
            if (fc.TextureIndex != vp.Page || fc.USize <= 0 || fc.VSize <= 0) continue;
            int u0 = Math.Max(0, fc.StartU), v0 = Math.Max(0, fc.StartV), u1 = Math.Min(sw, fc.StartU + fc.USize), v1 = Math.Min(sh, fc.StartV + fc.VSize);
            if (u1 <= u0 || v1 <= v0) continue;
            if (covs[c] is not { } cov)   // no glyph
            {
                for (int y = v0 * k; y < v1 * k; y++)
                    for (int x = u0 * k; x < u1 * k; x++)
                        Array.Copy(sp, ((y / k) * sw + x / k) * 4, mip, (y * tw + x) * 4, 4);
                continue;
            }
            long mb = 0, mg = 0, mr = 0; int opaque = 0;
            for (int y = v0; y < v1; y++)
                for (int x = u0; x < u1; x++)
                {
                    int i = (y * sw + x) * 4;
                    if (sp[i + 3] < 0x80) continue;
                    mb += sp[i]; mg += sp[i + 1]; mr += sp[i + 2]; opaque++;
                }
            byte b0 = opaque > 0 ? (byte)(mb / opaque) : (byte)0xff, g0 = opaque > 0 ? (byte)(mg / opaque) : (byte)0xff, r0 = opaque > 0 ? (byte)(mr / opaque) : (byte)0xff;
            int cw = fc.USize * k, chh = fc.VSize * k;
            for (int y = 0; y < chh; y++)
            {
                int py = fc.StartV * k + y;
                if (py < v0 * k || py >= v1 * k) continue;
                for (int x = 0; x < cw; x++)
                {
                    int px = fc.StartU * k + x;
                    byte a = cov[y * cw + x];
                    if (a == 0 || px < u0 * k || px >= u1 * k) continue;
                    int si = ((py / k) * sw + px / k) * 4, di = (py * tw + px) * 4;
                    bool own = sp[si + 3] >= 0x80;
                    mip[di] = own ? sp[si] : b0; mip[di + 1] = own ? sp[si + 1] : g0; mip[di + 2] = own ? sp[si + 2] : r0; mip[di + 3] = a;
                }
            }
        }
        return mip;
    }

    // Mip 0 of a 2D texture's pixels as B, G, R, A bytes: A8R8G8B8 as it is, DXT1 / DXT3 / DXT5 decoded (the shipped font pages
    // are DXT5); null for any other format. Kept per image.
    readonly Dictionary<UE2TextureImage, byte[]> bgra = new(ReferenceEqualityComparer.Instance);
    byte[] Bgra(UE2TextureImage img)
    {
        if (img is null || img.Faces != 1 || img.Mips.Length == 0) return null;
        if (img.D3DFormat == UE2TextureData.D3DFMT_A8R8G8B8) return img.Mips[0];
        if (bgra.TryGetValue(img, out byte[] done)) return done;
        int f = img.D3DFormat, w = img.Width, h = img.Height;
        if (f != UE2TextureData.D3DFMT_DXT1 && f != UE2TextureData.D3DFMT_DXT3 && f != UE2TextureData.D3DFMT_DXT5) return null;
        byte[] d = img.Mips[0], o = new byte[w * h * 4];
        int bs = f == UE2TextureData.D3DFMT_DXT1 ? 8 : 16, p = 0;
        Span<uint> col = stackalloc uint[4];
        Span<byte> alpha = stackalloc byte[8];
        for (int by = 0; by < (h + 3) / 4; by++)
            for (int bx = 0; bx < (w + 3) / 4; bx++, p += bs)
            {
                if (p + bs > d.Length) return bgra[img] = null;
                int c = p + bs - 8;
                int c0 = d[c] | d[c + 1] << 8, c1 = d[c + 2] | d[c + 3] << 8;
                static uint Rgb(int v) { uint r = (uint)(v >> 11 & 31), g = (uint)(v >> 5 & 63), b = (uint)(v & 31); return (r << 3 | r >> 2) << 16 | (g << 2 | g >> 4) << 8 | (b << 3 | b >> 2) | 0xff000000u; }
                static uint Mix(uint a, uint b, int wa, int wb, int div)
                {
                    uint m = 0xff000000u;
                    for (int sh = 0; sh < 24; sh += 8) m |= (uint)((((a >> sh) & 0xff) * wa + ((b >> sh) & 0xff) * wb) / div) << sh;
                    return m;
                }
                col[0] = Rgb(c0); col[1] = Rgb(c1);
                if (bs == 16 || c0 > c1) { col[2] = Mix(col[0], col[1], 2, 1, 3); col[3] = Mix(col[0], col[1], 1, 2, 3); }
                else { col[2] = Mix(col[0], col[1], 1, 1, 2); col[3] = 0; }
                if (f == UE2TextureData.D3DFMT_DXT5)
                {
                    alpha[0] = d[p]; alpha[1] = d[p + 1];
                    for (int i = 2; i < 8; i++)
                        alpha[i] = alpha[0] > alpha[1] ? (byte)(((8 - i) * alpha[0] + (i - 1) * alpha[1]) / 7)
                            : i < 6 ? (byte)(((6 - i) * alpha[0] + (i - 1) * alpha[1]) / 5) : i == 6 ? (byte)0 : (byte)255;
                }
                ulong abits = 0;
                for (int i = 0; i < 6; i++) abits |= (ulong)d[p + 2 + i] << (8 * i);
                uint cbits = (uint)(d[c + 4] | d[c + 5] << 8 | d[c + 6] << 16 | d[c + 7] << 24);
                for (int t = 0; t < 16; t++)
                {
                    int x = bx * 4 + (t & 3), y = by * 4 + (t >> 2);
                    if (x >= w || y >= h) continue;
                    uint v = col[(int)(cbits >> (2 * t) & 3)];
                    byte a = f == UE2TextureData.D3DFMT_DXT5 ? alpha[(int)(abits >> (3 * t) & 7)]
                        : f == UE2TextureData.D3DFMT_DXT3 ? (byte)(((d[p + t / 2] >> (4 * (t & 1))) & 15) * 17) : (byte)(v >> 24);
                    int o4 = (y * w + x) * 4;
                    o[o4] = (byte)v; o[o4 + 1] = (byte)(v >> 8); o[o4 + 2] = (byte)(v >> 16); o[o4 + 3] = a;
                }
            }
        return bgra[img] = o;
    }

    // The bundled font's scale (pixels per font unit, page texels) and baseline (rows below a cell's top) for a bitmap font:
    // the first of 'H', '0', 'x' that has ink on its page (texels with alpha >= 0x80) is matched to the same glyph's outline,
    // the ink's top and bottom rows to the outline's highest and lowest on-curve point (fonts put one at each extreme). Without such a character: the bundled font's
    // ascent + descent fills the tallest cell (HP1's native font rule).
    (double, double) VectorFontMetrics(UE2Font f, UETrueType tt)
    {
        if (vectorMetrics.TryGetValue(f, out var m)) return m;
        foreach (int c in new[] { 'H', '0', 'x' })
        {
            int g = tt.GlyphIndex(c);
            if (c >= f.Characters.Length || g == 0) continue;
            UE2FontCharacter fc = f.Characters[c];
            if (fc.TextureIndex >= f.Pages.Length || f.Pages[fc.TextureIndex] is not { } page) continue;
            UE2TextureImage img = Image(graph.Node(page));
            byte[] px = Bgra(img);
            if (px is null) continue;
            int top = int.MaxValue, bottom = -1;
            for (int y = Math.Max(0, fc.StartV); y < Math.Min(img.Height, fc.StartV + fc.VSize); y++)
                for (int x = Math.Max(0, fc.StartU); x < Math.Min(img.Width, fc.StartU + fc.USize); x++)
                    if (px[(y * img.Width + x) * 4 + 3] >= 0x80) { top = Math.Min(top, y - fc.StartV); bottom = Math.Max(bottom, y - fc.StartV); }
            double yMax = double.MinValue, yMin = double.MaxValue;
            foreach (var ct in tt.Outline(g)) foreach (var p in ct) if (p.On) { yMax = Math.Max(yMax, p.Y); yMin = Math.Min(yMin, p.Y); }
            if (bottom < 0 || !(yMax > yMin)) continue;
            double ppu = (bottom + 1 - top) / (yMax - yMin);
            return vectorMetrics[f] = (ppu, bottom + 1 + yMin * ppu);
        }
        int tallest = 1;
        foreach (UE2FontCharacter fc in f.Characters) tallest = Math.Max(tallest, fc.VSize);
        double s = (double)tallest / (tt.WinAscent + tt.WinDescent);
        return vectorMetrics[f] = (s, tt.WinAscent * s);
    }

    // A test aid (the census drawlog, runtime_poc): a material node's object and, for a map export, its path in the map
    // package (a map-local material such as a FluidSurfaceInfo's TexEnvMap); read only.
    public (UEObject Obj, string MapPath) MaterialOf(UEMaterialNode n) => graph.Objects.TryGetValue(n, out UEObject o) ? (o, MapExportPath(o)) : (null, null);

    // An object a frame names, for the frontend's log.
    public string Label(object o) => o switch
    {
        UE2ModelRef r => modelLabels.TryGetValue(r.Index, out string p) ? p : modelLabels[r.Index] = reader.ObjectFullPath(r.Index),
        UEMaterialNode n => n.Id,
        UE2BspLightmap l => madeLabels.TryGetValue(l, out string p) ? p : madeLabels[l] = $"lightmap {l.Index}{(l.Static ? " static" : "")}",
        UE2BspLightPass.AttenuationTexture t => t.ToString(),
        FBspSection s => madeLabels.TryGetValue(s, out string p) ? p : madeLabels[s] = $"bsp section {Array.IndexOf(model.Sections, s)}",
        _ => o.ToString(),
    };
    // the texts above, made once (allocation only): a lightmap's Index / Static and a section's place in the model do not
    // change while the frame owner lives; a model reference's path is the map package's
    readonly Dictionary<object, string> madeLabels = new(ReferenceEqualityComparer.Instance);
    readonly Dictionary<int, string> modelLabels = new();

    // The pixels of a texture node as FD3DTexture::Cache uploads them (UE2TextureReader + UE2TextureData over the export's
    // native body), decoded once; null for any other object, or a texture Core cannot decode (the reason in ImageRefused).
    // A texture object's package path: the frame owner's loads, else the shared package cache (a projector's texture the
    // level's natives loaded); an object of neither has no export to read (refused).
    // A map export the level loaded (a map-local material, e.g. a FluidSurfaceInfo's TexEnvMap and its Cubemap's faces) is
    // its export in the map package: found through the map's object table (refreshed on a miss: the level loads lazily).
    string PathOf(UEObject o) => paths.TryGetValue(o, out string p) ? p
        : UEHp3Assets.LoadedPath(o) ?? MapExportPath(o) ?? throw new NotSupportedException("a texture object with no package path (not loaded by path)");
    readonly Dictionary<UEObject, string> mapPaths = new(ReferenceEqualityComparer.Instance);
    string MapExportPath(UEObject o)
    {
        if (mapPaths.TryGetValue(o, out string p)) return p;
        for (int i = 1; i <= reader.Exports.Length; i++)
            if (mapObject(i) is { } m && !mapPaths.ContainsKey(m)) mapPaths[m] = reader.ObjectFullPath(i);
        return mapPaths.GetValueOrDefault(o);
    }

    public UE2TextureImage Image(object o)
    {
        if (o is UE2BspLightmap l) return Lightmap(l);
        if (o is UE2BspLightPass.AttenuationTexture at) return at.Image;
        if (o is UE2RenderTarget rt) return rt.Image();
        if (o is UEMaterialPass.AttenuationCube cube) return cube.Image;
        if (UE2SolidColorProxy.ImageOf(o) is { } solid) return solid;   // Core's solid colour proxy (the screen flash)
        if (o is not UEMaterialNode n || !n.IsA("Texture")) return null;
        if (madeImages.TryGetValue(n, out var made)) return made;
        if (UE2MovieTextures.Is(n) && movies.Image(n) is { } movieImage) return movieImage;   // after InitMovie: its mip
        if (images.TryGetValue(n, out var img)) return img;
        if (n.IsA("Cubemap")) { TexCacheDump(n, images[n] = Cubemap(n)); return images[n]; }
        if (UE2ProceduralTextures.Is(n))
            try { return procedural.Image(n); }
            catch (Exception x) when (x is NotSupportedException or InvalidDataException or ArgumentException)
            { ImageRefused[$"{n.Id}: {x.Message}"] = 1; return images[n] = null; }
        try
        {
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            img = TextureJob(n)();
            UESlow.Note("textures", n.Id, t0);
        }
        catch (Exception x) when (x is NotSupportedException or InvalidDataException)
        {
            ImageRefused[$"{n.Id}: {x.Message}"] = 1;
            img = null;
        }
        TexCacheDump(n, img);
        return images[n] = img;
    }

    // CPU only: the plain textures a finished frame names for the first time, decoded at once on the pool threads (a level's
    // first frame names a few hundred). What reads Core's objects and the packages' tables runs here first, the pixels'
    // copy on the pool; a texture that fails either is left to Image, which refuses it as always.
    void DecodeAhead(UE2RenderList ri)
    {
        List<UEMaterialNode> todo = null;
        HashSet<UEMaterialNode> seen = null;
        void Take(object t)
        {
            if (t is UEMaterialNode n && !images.ContainsKey(n) && n.IsA("Texture") && !n.IsA("Cubemap") && !madeImages.ContainsKey(n)
                && !UE2MovieTextures.Is(n) && !UE2ProceduralTextures.Is(n) && UE2SolidColorProxy.ImageOf(n) is null
                && (seen ??= new(ReferenceEqualityComparer.Instance)).Add(n)) (todo ??= new()).Add(n);
        }
        foreach (var c in ri.Commands)
            if (c.Passes != null)
                foreach (var p in c.Passes)
                    foreach (object t in p.Tex) Take(t);
        foreach (object t in ri.PrecacheTextures) Take(t);
        if (todo is null || todo.Count < 4) return;
        var jobs = todo.ConvertAll(n =>
        {
            try { return TextureJob(n); }
            catch (Exception x) when (x is NotSupportedException or InvalidDataException) { return null; }
        });
        var got = new UE2TextureImage[jobs.Count];
        System.Threading.Tasks.Parallel.For(0, jobs.Count, i =>
        {
            try { got[i] = jobs[i]?.Invoke(); }
            catch (Exception x) when (x is NotSupportedException or InvalidDataException) { }
        });
        for (int i = 0; i < got.Length; i++)
            if (got[i] is not null) { TexCacheDump(todo[i], got[i]); images[todo[i]] = got[i]; }
    }

    // HP3_TEXCACHE=<file>|<substring>,<substring>: the levels Core uploads for a texture or cubemap whose path contains one
    // of the substrings, in the lines of the live original's probe (tools/hp3/hp3drawlog.c tex=, orig.texcache.tsv): per
    // level (and face) the D3D format, size, pitch, bytes, non-zero bytes, FNV-1a hash and the first 64 bytes. Test aid
    // (tools/hp3/texcache_check.sh).
    static void TexCacheDump(UEMaterialNode n, UE2TextureImage img)
    {
        if (Environment.GetEnvironmentVariable("HP3_TEXCACHE") is not { } spec || spec.Split('|') is not [var file, var subs]) return;
        if (!subs.Split(',').Any(k => k.Length > 0 && n.Id.Contains(k, StringComparison.OrdinalIgnoreCase))) return;
        using var w = new StreamWriter(file, append: true);
        bool cube = n.IsA("Cubemap");
        w.WriteLine($"TEX {(cube ? "Cubemap" : "Texture")} {n.Id} cubesrc={(cube ? 1 : 0)}{(img == null ? " REFUSED" : "")}");
        if (img == null) return;
        int levels = img.Mips.Length / img.Faces;
        for (int f = 0; f < img.Faces; f++)
            for (int l = 0; l < levels; l++)
            {
                byte[] b = img.Mips[f * levels + l];
                int wd = Math.Max(img.Width >> l, 1), ht = Math.Max(img.Height >> l, 1);
                bool dxt = img.D3DFormat != UE2TextureData.D3DFMT_A8R8G8B8;
                int pitch = dxt ? Math.Max(wd, 4) / 4 * (img.D3DFormat == UE2TextureData.D3DFMT_DXT1 ? 8 : 16) : wd * 4;
                uint h = 2166136261u; int nz = 0;
                foreach (byte x in b) { if (x != 0) nz++; h = (h ^ x) * 16777619u; }
                w.WriteLine($"  {(cube ? "cube" : "2d")} face={f} level={l} format=0x{img.D3DFormat:x} {wd}x{ht} pitch={pitch} bytes={b.Length} nonzero={nz} fnv={h:x8} first={Convert.ToHexString(b, 0, Math.Min(b.Length, 64)).ToLowerInvariant()}");
            }
    }

    // A plain texture's pixels: Core's objects and the package tables are read by this call, the rest by the function it
    // returns, which touches nothing shared (DecodeAhead runs it on a pool thread).
    Func<UE2TextureImage> TextureJob(UEMaterialNode n)
    {
        var read = TextureSource(n);
        bool masked = n.B("bMasked");
        return () =>
        {
            var (tx, texf, pal, _) = read();
            if (tx.Mips.Length == 0) throw new NotSupportedException("no mips");
            // From mip 0: FStaticTexture::GetFirstMip [HP3 Engine 0x1030c865 thunk] clamps NormalLOD + the LODSet's bias to
            // MaxLOD, which is 0 on every shipped texture, so it answers 0 under every ETextureDetail the menus offer
            // (census --hp3-texlod-census over both releases, DECISIONS.md 2026-12-14 "HP3 GetFirstMip").
            return new UE2TextureImage
            {
                D3DFormat = UE2TextureData.Format(texf).d3d,
                Width = tx.Mips[0].USize,
                Height = tx.Mips[0].VSize,
                Mips = UE2TextureData.CacheMips(tx, texf, pal, masked),
            };
        };
    }

    // A texture node's export as UTexture::Serialize leaves it (UE2TextureReader), its format, its palette (P8), and the
    // reader after the mips (a subclass's Serialize continues there).
    (UE2Texture, byte, UE2Palette, RawReader) Decode(UEMaterialNode n) => TextureSource(n)();
    Func<(UE2Texture, byte, UE2Palette, RawReader)> TextureSource(UEMaterialNode n)
    {
        var (rd, e) = Export(PathOf(graph.Objects[n]));
        int end = UETaggedProperties.Export(rd, e, ClassOf(rd, e), i => i).End;
        var r = new RawReader(rd.Data) { Position = e.Offset + end, Names = rd.NameTable };
        bool parametric = n.B("bParametric"), hasComp = n.B("bHasComp");
        byte texf = (byte)n.U("Format");
        UE2Palette pal = null;
        if (texf == UE2TextureData.TEXF_P8)
        {
            var (pr, pe) = Export(PathOf(graph.Objects[n.O("Palette") ?? throw new NotSupportedException("P8 texture without a Palette")]));
            int pend = UETaggedProperties.Export(pr, pe, ClassOf(pr, pe), i => i).End;
            pal = UE2TextureReader.ReadPalette(new RawReader(pr.Data) { Position = pe.Offset + pend, Names = pr.NameTable }, pr.Version);
        }
        return () => (UE2TextureReader.ReadTexture(r, rd.Version, parametric, hasComp), texf, pal, r);
    }

    // A UCubemap as FD3DTexture::Cache uploads it on the capture device (UseCubemaps +0x4c set, TextureCaps CUBEMAP and
    // MIPCUBEMAP, so device +0x40f8 = 1 [HP3 D3DDrv 0x10015290..]): CreateCubeTexture(edge, NumMips levels, format) and per
    // level, per face 0..5 (D3DCUBEMAP_FACE_POSITIVE_X..NEGATIVE_Z) FStaticCubemap::GetFace(face) -> the face texture's
    // GetTextureData(level, format asked) [HP3 D3DDrv 0x10024ea1..0x1002509a]. FStaticCubemap's width, height, format and
    // mip count are face 0's FStaticTexture's [HP3 Engine 0x1053b950..0x1053ba77]; GetFace(i) = Faces[i] (+0xcc) ->
    // Get(Time, Viewport) (vtable +0xa0: AnimCurrent or itself) -> GetRenderInterface [HP3 Engine 0x1053b100]. As the 2D path,
    // every mip from 0 (FStaticCubemap::GetFirstMip = face 0's FStaticTexture's: 0 for every shipped texture, DECISIONS.md
    // 2026-12-14 "HP3 GetFirstMip"). Layout: Mips[face * levels + level].
    // Every face is asked for face 0's format (the cube's asked format, [ebp-0x24], pushed for each face at
    // [HP3 D3DDrv 0x10025118..0x1002512f]). A face whose source format that pair converts into nothing
    // (UE2TextureData.WritesNothing: HP3_Gameplay.Stars.StarCubeMap, three DXT5 faces asked as RGBA8, the Specular of the
    // BoggartWardrobe Shader) keeps what CreateCubeTexture's managed pool gave: zeros in the live original (StarCubeMap faces
    // 1..3 read back after Cache, probe_runs/render_judges_2026-12-16, tools/hp3/texcache_check.sh; DECISIONS.md 2026-12-16
    // "HP3 texture levels Cache leaves unwritten"), so such a face is uploaded as zeros.
    // Refused (no stand-in): a None face (GetFace 0: that face is left as CreateCubeTexture made it; face 0 None: the
    // defaults 4 x 4 RGBA8), a non-square face 0 (GError "Cubemaps must be square"), a written face whose size, format or
    // mip count differs from face 0's (GetTextureData would convert or overrun), a face with fewer mips than face 0
    // (GetTextureData reads its Mips past the end).
    // Original: D3DDrv.dll not exported: FUN_100248b0 [HP3 0x100248b0] (FD3DTexture::Cache, the cubemap branch 0x10024e05..0x1002509a)
    // Original: Engine.dll ?GetFace@FStaticCubemap@@UAEPAVFTexture@@H@Z [HP3 thunk 0x103011d1, body 0x1053b100]
    UE2TextureImage Cubemap(UEMaterialNode n)
    {
        try
        {
            var nodes = new UEMaterialNode[6];
            for (int k = 0; k < 6; k++)
                nodes[k] = UEMaterialCompiler.Get(n.O($"Faces[{k}]") ?? throw new NotSupportedException($"cubemap face {k} is None (the face keeps what CreateCubeTexture left)"));
            var f0 = Image(nodes[0]) ?? throw new NotSupportedException($"cubemap face 0 ({nodes[0].Id}) has no pixels");
            if (f0.Width != f0.Height) throw new NotSupportedException("Cubemaps must be square (GError in the original)");
            byte asked = UE2TextureData.Format((byte)nodes[0].U("Format")).asked;
            var faces = new UE2TextureImage[6];
            for (int k = 0; k < 6; k++)
            {
                if (UE2TextureData.WritesNothing((byte)nodes[k].U("Format"), asked))
                {
                    if (Decode(nodes[k]).Item1.Mips.Length < f0.Mips.Length) throw new NotSupportedException($"cubemap face {k} has fewer mips than face 0");
                    faces[k] = new UE2TextureImage { D3DFormat = f0.D3DFormat, Width = f0.Width, Height = f0.Height, Mips = f0.Mips.Select(m => new byte[m.Length]).ToArray() };
                    UnwrittenCubeFaces++;
                    continue;
                }
                var f = faces[k] = Image(nodes[k]) ?? throw new NotSupportedException($"cubemap face {k} ({nodes[k].Id}) has no pixels");
                if (f.Faces != 1 || f.D3DFormat != f0.D3DFormat || f.Width != f0.Width || f.Height != f0.Height || f.Mips.Length < f0.Mips.Length)
                    throw new NotSupportedException("a cubemap face differs from face 0 in size, format or mip count");
            }
            return new UE2TextureImage
            {
                D3DFormat = f0.D3DFormat,
                Width = f0.Width,
                Height = f0.Height,
                Faces = 6,
                Mips = faces.SelectMany(f => f.Mips.Take(f0.Mips.Length)).ToArray(),
            };
        }
        catch (NotSupportedException x)
        {
            ImageRefused[$"{n.Id}: {x.Message}"] = 1;
            return null;
        }
    }
    public int UnwrittenCubeFaces;   // cubemap faces uploaded as zeros (Cubemap above): a check's proof the branch ran
    public int MaterialRereads => graph.Rereads;   // material nodes read again after their object changed (UE2MaterialGraph)

    // The texels of an EnableLighting lightmap as Core composes them (UE2LightMaps over the running level's objects), once
    // per (texture, revision); the static DXT lightmap (FStaticLightMapTexture) is not ported (refused).
    UEObject drawLevelInfo;
    readonly Dictionary<UE2BspLightmap, UE2TextureImage> lightmaps = new(ReferenceEqualityComparer.Instance);
    UE2TextureImage Lightmap(UE2BspLightmap l)
    {
        if (lightmaps.TryGetValue(l, out var img)) return img;
        try
        {
            if (l.Static) throw new NotSupportedException("the static lightmap texture (FStaticLightMapTexture, DXT) is not ported");
            var lv = new UE2LightMapLevel
            {
                Object = mapObject,
                LevelInfo = drawLevelInfo,
                Light = a => (actorRender ?? throw new InvalidOperationException("lightmap before the level's render data")).GetLightRenderData(a)
            };
            img = UE2LightMaps.Texture(l.Model, l.Index, lv);
            if (Environment.GetEnvironmentVariable("HP3_LIGHTMAP_CASES") is { } cf) DumpCases(cf, l.Model, l.Index, lv);
        }
        catch (NotSupportedException x)
        {
            ImageRefused[$"lightmap {l.Index}: {x.Message}"] = 1;
            img = null;
        }
        return lightmaps[l] = img;
    }

    // HP3_LIGHTMAP_CASES=<file>: per light of the texture's lightmaps, the inputs and the port's result of each step, for
    // tools/hp3/lightmap_judge.py (the real bodies under unicorn). Floats as bits hex.
    static void DumpCases(string file, UE2Model model, int index, UE2LightMapLevel lv)
    {
        static string H(float f) => unchecked((uint)BitConverter.SingleToInt32Bits(f)).ToString("x8");
        static string V(UEVector v) => $"{H(v.x)},{H(v.y)},{H(v.z)}";
        static string X(byte[] b) => Convert.ToHexString(b);
        static string T(uint[] t) { var b = new byte[t.Length * 4]; Buffer.BlockCopy(t, 0, b, 0, b.Length); return Convert.ToHexString(b); }
        using var w = File.AppendText(file);
        foreach (int li in model.LightMapTextures[index].Ints08)
        {
            FLightMap lm = model.LightMaps[li];
            int za = lm.Index10 >= 0 && lm.Index10 < model.Zones.Length ? model.Zones[lm.Index10].ZoneActor : 0;
            UEObject zone = (za != 0 ? lv.Object(za) : null) ?? lv.LevelInfo;
            byte zh = UEValue.AsByte(zone.GetProp("AmbientHue")), zs = UEValue.AsByte(zone.GetProp("AmbientSaturation")), zb = UEValue.AsByte(zone.GetProp("AmbientBrightness"));
            var amb = UE2LightMaps.FGetHSV(zh, zs, zb);
            var texels = new uint[lm.Index1C * lm.Index20];
            Array.Fill(texels, UE2LightMaps.FColor(amb.X * 0.5f, amb.Y * 0.5f, amb.Z * 0.5f, amb.W * 0.5f));
            w.WriteLine($"Z\t{li}\t{zh}\t{zs}\t{zb}\t{H(amb.X)},{H(amb.Y)},{H(amb.Z)},{H(amb.W)}\t{texels.FirstOrDefault():x8}");
            FBspSurf surf = model.Surfs[lm.Index0C];
            for (int i = 0; i < lm.Lights8C.Length; i++)
            {
                FLightMapLight e = lm.Lights8C[i];
                UEObject a = e.Object00 == 0 ? null : lv.Object(e.Object00);
                if (a is null || a.Destroyed || a.GetZ("bDeleteMe")) continue;
                var dl = lv.Light(a); var L = dl.Sm;
                UERotator r = a.GetR("Rotation");
                uint fl = (a.GetZ("bLightChanged") ? 0x40u : 0) | (a.GetZ("bDeleteMe") ? 0x1000u : 0) | (a.GetZ("bDynamicLight") ? 0x4000u : 0);
                w.WriteLine($"L\t{li}\t{i}\t{UEValue.AsByte(a.GetProp("LightType"))}\t{L.LightEffect}\t{UEValue.AsByte(a.GetProp("LightHue"))}\t{UEValue.AsByte(a.GetProp("LightSaturation"))}"
                    + $"\t{H(a.GetF("LightBrightness"))}\t{H(a.GetF("LightRadius"))}\t{V(a.GetV("Location"))}\t{r.Pitch},{r.Yaw},{r.Roll}"
                    + $"\t{H(lv.LevelInfo.GetF("Brightness"))}\t{fl:x}\t{UEValue.AsByte(a.GetProp("LightCone"))}"
                    + $"\t{H(L.R)},{H(L.G)},{H(L.B)}\t{V(L.Position)}\t{H(L.Radius)}\t{V(L.Direction)}\t{L.Int34}\t{L.Int38}"
                    + $"\t{UEValue.AsByte(a.GetProp("LightPeriod"))}\t{UEValue.AsByte(a.GetProp("LightPhase"))}\t{H(dl.UpdateTime)}");
                byte[] bits = UE2LightMaps.SmoothLightBitmap(e, e.Int18, e.Int1C, e.Int20, e.Int24);
                w.WriteLine($"B\t{li}\t{i}\t{e.Int14}\t{e.Int30}\t{e.Int18}\t{e.Int1C}\t{e.Int20}\t{e.Int24}\t{X(e.Bytes04)}\t{X(bits)}");
                byte[] lit = UE2LightMaps.ApplyLight(bits, surf, lm, e, e.Int18, e.Int1C, e.Int20, e.Int24, L, a);
                w.WriteLine($"A\t{li}\t{i}\t{lm.Index1C}\t{lm.Index20}\t{V(lm.Vector68)}\t{V(lm.Vector74)}\t{V(lm.Vector80)}\t{H(surf.Plane.X)},{H(surf.Plane.Y)},{H(surf.Plane.Z)},{H(surf.Plane.W)}\t{surf.PolyFlags:x}\t{X(lit)}");
                string before = T(texels);
                UE2LightMaps.MergeLightMap(lit, e.Int18, e.Int1C, e.Int20, e.Int24, L, texels, lm.Index1C);
                w.WriteLine($"M\t{li}\t{i}\t{before}\t{T(texels)}");
            }
            w.WriteLine($"T\t{li}\t{T(UE2LightMaps.GetTextureData(model, li, lv))}\t{T(texels)}");
        }
    }

    // A package path's export, through the package's path index (built once), one reader per package (UEHp3TerrainLoad.Open).
    (UEPackageReader, PackageExport) Export(string path)
    {
        var rd = UEHp3TerrainLoad.Open(assets, path[..path.IndexOf('.')]);
        return (rd, rd.Exports[UEHp3TerrainLoad.ObjectExport(rd, path) - 1]);
    }

    UClass ClassOf(UEPackageReader r, PackageExport e) => UEHp3TerrainLoad.ClassOf(assets, r, e);

    UEObject Resolve(object r) => r switch
    {
        null => null,
        UEObject o => o,
        UEResourceRef { ObjectPath: { } p } => load(p),
        UEMapRef x when x.Index != 0 => load(reader.ObjectFullPath(x.Index)),
        int i when i != 0 => load(reader.ObjectFullPath(i)),       // a map mesh's material (UEHp3Assets.MeshResolver)
        // a script package's object (a class default's import, e.g. a GUIPage Background): the linker made it when the class's
        // defaults loaded (ULinkerLoad::CreateImport, no lazy load and no DynamicLoadObject); the port loads it by its full path
        UELib.Core.UObject u => load(ShippedLayout.FullPath(u)),
        _ => throw new NotSupportedException($"material reference {r}"),
    };
    bool IsNative(UClass c) => UEInstallPath.File(Path.Combine(root, "System", c.Package.PackageName + ".dll")) is { } dll && File.Exists(dll);

    // UMaterial::RequiresSorting of the surface's material (UE2MaterialSorting; judged by bsp_judge.py frame / sorting)
    public bool Sorting(int surf)
    {
        int mt = model.Surfs[surf].Material;
        if (!sorting.TryGetValue(mt, out bool v)) sorting[mt] = v = UE2MaterialSorting.RequiresSorting(load(reader.ObjectFullPath(mt)), Resolve, IsNative);
        return v;
    }

    int ExportOf(object brush)
    {
        switch (brush)
        {
            case UEMapRef x: return x.Index;
            case UEResourceRef { ObjectPath: { } p }:
                if (brushExports.Count == 0)   // the map's export paths, indexed once
                    for (int i = 0; i < reader.Exports.Length; i++) brushExports.TryAdd(reader.ObjectFullPath(i + 1), i + 1);
                return brushExports.TryGetValue(p, out int k) ? k : 0;
            default: throw new NotSupportedException($"brush actor's Brush {brush}");
        }
    }

    // The surface's brush FPoly [iBrushPoly] of its actor's Brush model's Polys (UE2ModelReader.ReadPolys)
    public FPolyRecord BrushPoly(UEObject actor, int surf)
    {
        int bm = ExportOf(actor.GetProp("Brush"));
        if (bm <= 0) throw new NotSupportedException("brush actor without a Brush model in the map");
        if (!polysOfModel.TryGetValue(bm, out var polys))
        {
            PackageExport be = reader.Exports[bm - 1];
            var m = UE2ModelReader.Read(new RawReader(reader.Data) { Position = be.Offset + UETaggedProperties.Export(reader, be, objCls, i => i).End, Names = reader.NameTable }, reader.Version);
            PackageExport pe = reader.Exports[m.Polys - 1];
            polysOfModel[bm] = polys = UE2ModelReader.ReadPolys(new RawReader(reader.Data) { Position = pe.Offset + UETaggedProperties.Export(reader, pe, objCls, i => i).End, Names = reader.NameTable }, reader.Version);
        }
        return polys[model.Surfs[surf].iBrushPoly];
    }

    // AActor::LocalToWorld of an actor's current Location / Rotation / DrawScale / DrawScale3D / PrePivot
    // (the object's own fields: no actor view is made)
    public static float[] LocalToWorld(UEObject a) => UEHp3Matrix.LocalToWorld(a.GetV("Location"),
        a.GetR("Rotation"), a.GetF("DrawScale"), a.GetV("DrawScale3D"),
        a.GetV("PrePivot"));

    // A drawn frame finished for the frontend in memory (the product): the list as Core recorded and compiled it, the pixels
    // Core decoded or composed for every object that has them (textures, lightmaps), and a name for every object it holds (the executor's log): the
    // data a UE2FrameFile carries, without the file. A frame Core refused carries no list.
    public UE2FinishedFrame Finish(string name, UE2RenderList ri, UE2LevelFrame f, string refused)
    {
        using var perf = UEHp3Perf.Enter(UEHp3Perf.Phase.FrameCopy);
        // the list Draw made with a kept command list gets that set's tables (FrameTables)
        FrameTables tables = drawTables is { } dt && refused is null && ReferenceEquals(dt.Commands, ri.Commands) ? dt : null;
        drawTables = null;
        var ff = tables is null ? new UE2FinishedFrame() : new UE2FinishedFrame(tables.Images, tables.Labels);
        ff.Name = name; ff.List = refused is null ? ri : null; ff.Refused = refused;
        ff.NotPorted = f.NotPorted.Count == 0 ? Array.Empty<string>() : f.NotPorted.Distinct().ToArray();
        ff.ViewCut = UEHp3ViewCut.Count; ff.Seq = UE2FrameRecycle.Finished();
        if (tables is not null)
        {
            tables.Seq = ff.Seq;
            if (heldTables.Count >= KeepTables) heldTables.Dequeue();   // the consumer stopped releasing: left to the collector
            heldTables.Enqueue(tables);
        }
        if (drawLevelInfo is not null) ff.LevelTime = drawLevelInfo.GetF(PK.TimeSeconds);
        if (ff.List is null) return ff;
        // the tables sized as the last frame's at once (allocation only: no removals, so the order stays the insertion order)
        ff.Labels.EnsureCapacity(lastLabels); ff.Images.EnsureCapacity(lastImages);
        // every object as the frame file's writer sees it: its name, and its pixels when it has any (a stage texture, a
        // lightmap, a solid colour proxy)
        void Obj(object o)
        {
            if (o is null || ReferenceEquals(o, UEMaterialPass.LightmapTexture) || ff.Labels.ContainsKey(o)) return;
            ff.Labels[o] = Label(o);
            if (Image(o) is { } img) ff.Images[o] = img;
        }
        DecodeAhead(ri);
        foreach (var c in ri.Commands)
        {
            if (c.Ref is UE2IndexBuffer ib) { Obj(ib.Owner); Obj(ib.CacheId); } else Obj(c.Ref);
            if (c.Streams != null) foreach (var st in c.Streams) { Obj(st.Owner); Obj(st.CacheId); }
            if (c.Passes != null)
                foreach (var p in c.Passes)
                    foreach (object t in p.Tex) Obj(t);
        }
        foreach (object id in ri.FlushedResources) Obj(id);
        // the level's precache list (UE2RenderList.PrecacheTextures): their pixels go with this frame, for the device to make
        // them now. A procedural or movie texture is left to its first draw (its pixels are a tick's, UpdateTexture).
        foreach (object t in ri.PrecacheTextures)
            if (t is UEMaterialNode n && !UE2ProceduralTextures.Is(n) && !UE2MovieTextures.Is(n)) Obj(t);
        lastLabels = ff.Labels.Count; lastImages = ff.Images.Count; lastCommands = ri.Commands.Count;
        return ff;
    }
    int lastLabels, lastImages, lastCommands;

    // NOT ORIGINAL, allocation only (UE2FrameRecycle's rule): the command list and the Labels / Images tables of a finished
    // frame serve a later frame once the consumer holds no frame up to it (UE2FrameRecycle.ReleasedBefore); emptied when
    // taken, so the later frame's tables fill in its own order. Without a consumer that releases frames nothing is kept
    // (new objects per frame, as before). A list Draw made that never reached Finish is not taken again.
    sealed class FrameTables
    {
        public long Seq;
        public readonly List<UE2RenderCommand> Commands = new();
        public readonly Dictionary<object, UE2TextureImage> Images = new(ReferenceEqualityComparer.Instance);
        public readonly Dictionary<object, string> Labels = new(ReferenceEqualityComparer.Instance);
    }
    const int KeepTables = 8;
    readonly Queue<FrameTables> heldTables = new();
    FrameTables drawTables;
    FrameTables TakeTables()
    {
        long released = UE2FrameRecycle.ReleasedBefore;
        if (released == 0) return null;
        if (heldTables.Count > 0 && heldTables.Peek().Seq < released)
        {
            FrameTables t = heldTables.Dequeue();
            t.Commands.Clear(); t.Images.Clear(); t.Labels.Clear();
            return t;
        }
        return new FrameTables();
    }

    // ---- IUE2ActorAssets: the mesh data and objects the actor render reads
    UE2Model IUE2ActorAssets.Model => model;
    UEObject IUE2ActorAssets.LevelInfo => levelInfoNow;
    UEObject IUE2ActorAssets.MapObject(int index) => mapObject(index);
    UEMaterialNode IUE2ActorAssets.Material(object r) => r is null ? null : graph.Node(Resolve(r));
    UEMaterialNode IUE2ActorAssets.DefaultMaterial => defaultMaterial;
    bool IUE2ActorAssets.UseStaticMeshBatching => useStaticMeshBatching;
    // Viewport +0x13c CurrentTime: appSeconds at the frame (the process clock; only its differences and its sign are read)
    public Func<double> ViewportClock = () => System.Diagnostics.Stopwatch.GetTimestamp() / (double)System.Diagnostics.Stopwatch.Frequency;
    // Test aids of the frame census (runtime_poc HP3_BOOT_CAM / HP3_BOOT_DRAWLOG): the camera substitution (UE2LevelFrame
    // .CameraOverride) and the render list's scope record (UE2RenderList.Scopes); unset in the game.
    public (UEVector Loc, UERotator Rot, float Fov)? CameraOverride;
    public bool RecordScopes;
    double IUE2ActorAssets.ViewportTime => viewportTime;
    public double ViewportTime => viewportTime;   // Viewport +0x13c of the last Draw (the audio device reads it)
    double viewportTime;
    bool IUE2ActorAssets.ShowLightStats => showLightStats;
    bool IUE2ActorAssets.LightLineClear(UEObject source, UEVector end, UEVector start) => drawLevel.LightLineClear(source, end, start);
    UEHp3Level drawLevel;
    UE2FluidSurface IUE2ActorAssets.Fluid(UEObject a) => drawLevel.Fluids.GetValueOrDefault(a);
    void IUE2ActorAssets.SetOpacity(UEObject a, float opacity) => UEHp3ActorNatives.SetOpacity(a, opacity, drawInterp, drawLevel);
    void IUE2ActorAssets.SetAttachmentLocation(UEObject a, UEVector location, UERotator rotation) => drawLevel.SetAttachmentLocation(a, location, rotation);
    string PathOf(object r) => r switch
    {
        UEResourceRef { ObjectPath: { } p } => p,
        UEMapRef x when x.Index != 0 => reader.ObjectFullPath(x.Index),
        UEObject o when paths.TryGetValue(o, out string p) => p,
        _ => throw new NotSupportedException($"mesh reference {r}"),
    };
    bool IUE2ActorAssets.StaticMeshHasKarmaProps(object r) { ((IUE2ActorAssets)this).StaticMesh(r); return karma[PathOf(r)]; }
    readonly Dictionary<string, UE2SmMesh> meshes = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, bool> karma = new(StringComparer.OrdinalIgnoreCase);
    UClass smCls;
    // UStaticMesh: the native body after the tagged properties (UE2StaticMeshReader), Materials[i].Material, UseVertexColor
    UE2SmMesh IUE2ActorAssets.StaticMesh(object r)
    {
        if (r is null) return null;
        string path = PathOf(r);
        if (meshes.TryGetValue(path, out var m)) return m;
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        try { return ReadMesh(path); } finally { UESlow.Note("meshes", path, t0); }
    }
    UE2SmMesh ReadMesh(string path)
    {
        // the tagged properties applied onto an object of the native StaticMesh class (the script loader does not load it)
        var (rd, e) = Export(path);
        var o = new UEObject { Class = smCls ??= UE2NativeDeclarations.StaticMesh(objCls) };
        var d = UETaggedProperties.Export(rd, e, o.Class, i => i);
        foreach (var w in d.Writes) UETaggedProperties.Apply(o, w);
        karma[path] = o.GetProp("KarmaProps") is int k && k != 0;
        UEObject Mat(object x) => x is int i && i != 0 ? load(rd.ObjectFullPath(i)) : null;
        var ml = o.GetProp("Materials") as System.Collections.IList ?? Array.Empty<object>();
        return meshes[path] = new UE2SmMesh
        {
            Key = path,
            Data = UE2StaticMeshReader.ReadStaticMesh(new RawReader(rd.Data) { Position = e.Offset + d.End }, rd.Version),
            Materials = ml.Cast<object>().Select(x => x is UEObject el && el.Props.TryGetValue("Material", out object mo) && Mat(mo) is { } mm ? graph.Node(mm) : null).ToArray(),
            UseVertexColor = o.GetZ("UseVertexColor"),
        };
    }
    // a map StaticMeshInstance: its native body (LightInfos, ColorStream)
    // Mesh->MeshGetInstance(actor): the instance the animation natives keep for the actor (made here when it has none, as the
    // original's render does)
    UEInterpreter drawInterp;
    IUE2MeshInstance IUE2ActorAssets.MeshInstance(UEObject a)
    {
        object mesh = a.GetProp("Mesh");
        return UEHp3AnimNatives.SkeletalMeshOf(mesh) is { } sk ? UEHp3AnimNatives.MeshGetInstance(a, sk, drawInterp)
            : UEHp3AnimNatives.VertMeshOf(mesh) is { } vm ? UEHp3AnimNatives.MeshGetInstance(a, vm, drawInterp) : null;
    }
    // ULodMesh Materials (+0x70): the loader's references (the map's by index, another package's by path), as nodes
    UEMaterialNode[] IUE2ActorAssets.MeshMaterials(UEObject a)
    {
        object mesh = a.GetProp("Mesh");
        object[] refs = UEHp3AnimNatives.SkeletalMeshOf(mesh) is { } sk ? sk.Materials
            : UEHp3AnimNatives.VertMeshOf(mesh) is { } vm && UEHp3Assets.VertMeshMaterials.TryGetValue(vm, out var vr) ? vr
            : throw new NotSupportedException($"the Materials of a Mesh that is neither a SkeletalMesh nor a VertMesh ({mesh})");
        // the tick's array (allocation only): read by the actor's draw only (UE2ActorRender)
        UEMaterialNode[] nodes = UE2TickScratch.RefArray<UEMaterialNode>(refs.Length);
        for (int i = 0; i < refs.Length; i++) nodes[i] = refs[i] is null ? null : graph.Node(Resolve(refs[i]));
        return nodes;
    }
    UE2StaticMeshInstance IUE2ActorAssets.StaticMeshInstance(object r)
    {
        if (r is null) return null;
        var (rd, e) = Export(PathOf(r));
        int end = UETaggedProperties.Export(rd, e, objCls, i => i).End;
        var si = UE2StaticMeshReader.ReadStaticMeshInstance(new RawReader(rd.Data) { Position = e.Offset + end }, rd.Version);
        // LoadMap's CollectGarbage [HP3 Engine 0x1042063d] tags through UStaticMeshInstance::Serialize, which hands each light
        // info's object to the archive (vtable +0x18 at 0x1050b927, no IsLoading test; Ver 129 >= 0x6e at 0x1050ccde);
        // FArchiveTagUsed's operator<< [HP3 Core 0x10142bd0] writes None back for an object with RF_EliminateObject (0x400,
        // 0x10142c1e..0x10142c34): a light actor outside ULevel::Actors (Ch1CarpeRetractum Light217). The draw then removes
        // that info (UE2StaticMeshDraw). Only the map's own instances (UEMapRef): their indices are this map's exports.
        if (eliminated is not null && r is UEMapRef)
            foreach (var li in si.LightInfos) if (li.Object00 > 0 && eliminated(li.Object00)) li.Object00 = 0;
        return si;
    }

    // a ConvexVolume object (an AntiPortal): its native body, read once
    readonly Dictionary<string, UE2ConvexVolume> volumes = new(StringComparer.OrdinalIgnoreCase);
    UE2ConvexVolume IUE2ActorAssets.ConvexVolume(object r)
    {
        string path = PathOf(r);
        if (volumes.TryGetValue(path, out var v)) return v;
        var (rd, e) = Export(path);
        int end = UETaggedProperties.Export(rd, e, objCls, i => i).End;
        return volumes[path] = UE2StaticMeshReader.ReadConvexVolume(new RawReader(rd.Data) { Position = e.Offset + end }, rd.Version);
    }

    // The paths of the level's reach list that name a material (UEHp3Map.ReachMaterials), set by the level's owner; the
    // objects as the frame's own loads make them (a path that does not load is left to the draw that asks for it).
    public Func<IReadOnlyList<string>> ReachMaterials;
    IEnumerable<object> ReachObjects(IReadOnlyList<string> pathsOf)
    {
        foreach (string p in pathsOf)
        {
            UEObject o;
            try { o = load(p); }
            catch (Exception e) when (e is InvalidDataException or NotSupportedException or IOException or KeyNotFoundException) { continue; }
            if (o is not null) yield return o;
        }
    }

    // One viewport frame of the running level after a tick: the frame's inputs read here, then the Core's
    // UE2PlayerSceneNode.GameDraw (PlayerCalcView, the scene node frame, the PlayerController's fog blend state).
    // precache: RenDev->PrecacheOnFlip was set (UEHp3Map.PrecacheOnFlip): Draw's precache branch instead of the frame.
    // movieSize: the size the movie's surface is made at (null: the viewport's) - the port's viewport can be larger than the
    // mode the client asked for (UEHp3Map.AskedSizeX/Y, the desktop-size fullscreen); the surface is then scaled to the frame.
    // The level was left (UEHp3Map.Release): the poison check's mark on the frame owner and its material graph.
    internal void Release(string level) => graph.ReleasedLevel = level;
    public (UE2RenderList Ri, UE2LevelFrame F, string Refused) Draw(UEHp3Level lvl, UEInterpreter interp, UEObject pc, UEObject levelInfo, int width, int height, UE2ViewportCanvas vc,
        (int W, int H)? movieSize = null, bool precache = false)
    {
        using var perf = UEHp3Perf.Enter(UEHp3Perf.Phase.FrameBuild);
        if (HP1.Core.UELevelRelease.Poison && graph.ReleasedLevel is { } gone) HP1.Core.UELevelRelease.Used(gone, "frame owner Draw");
        drawLevelInfo = levelInfo; drawInterp = interp;
        drawLevel = lvl; viewportTime = ViewportClock();
        movies.Interp = interp; movies.Level = lvl;
        binder.Time = () => levelInfo.GetF(PK.TimeSeconds);                       // Level +0x488
        binder.UseFallbacks = () => ((uint)Convert.ToInt64(pc.GetProp(PK.ShowFlags) ?? 0) & 0x40000000) == 0;   // Actor +0x5c4 bit 30
        drawTables = TakeTables();
        var ri = new UE2RenderList(drawTables?.Commands) { Binder = binder, Scopes = RecordScopes ? new() : null, Notes = RecordScopes ? new() : null };
        if (precache && ReachMaterials is { } reach) ri.ReachMaterials = () => ReachObjects(reach());
        ri.Commands.EnsureCapacity(lastCommands);   // sized as the last frame's list at once (allocation only)
        if (RecordScopes)
            ri.OnCommand = c =>
            {
                if (c.Slot != UE2RenderSlot.SetMaterial || c.Ref is not UEMaterialNode { } pm || !pm.IsA("ProjectorMaterial")) return;
                UEObject t = pm.O("Projected") is { } pn ? graph.Objects.GetValueOrDefault(pn) : null;
                ri.Notes[c] = t is null ? "None None" : $"{t.Class.Name} {(t.GetProp("ShadowActor") is UEObject sa ? sa.GetProp("Name") : t.GetProp("Name"))}";
            };
        var scene = new UE2LevelScene
        {
            ZoneObject = z => mapObject(model.Zones[z].ZoneActor),
            LevelInfo = levelInfo,
            Sorting = Sorting,
            Poly = s =>
            {
                var a = mapObject(model.Surfs[s].Actor);
                if (a is null) return null;
                var p = BrushPoly(a, s);
                return new UE2Poly { Normal = p.Normal, V = p.Vertices.ToList() };
            },
            Matrix = s => LocalToWorld(mapObject(model.Surfs[s].Actor)),
        };
        string dev = UEHp3ActorNatives.RenderDevice ?? "";
        scene.IsSoftwareRendering = dev.Equals("D3DDrv.D3DRenderDevice", StringComparison.OrdinalIgnoreCase) || dev.Equals("Engine.NullRenderDevice", StringComparison.OrdinalIgnoreCase)
            ? false : throw new NotSupportedException($"IsSoftwareRendering of RenderDevice {dev} is not read");

        float F(string n) => pc.GetF(n);
        var f = new UE2LevelFrame
        {
            Model = model,
            Scene = scene,
            Width = width,
            Height = height,
            RendMap = Convert.ToInt32(pc.GetProp("RendMap") ?? 0),
            ShowFlags = (uint)Convert.ToInt64(pc.GetProp("ShowFlags") ?? 0),
            ActorMisc1 = Convert.ToInt32(pc.GetProp("Misc1") ?? 0) != 0,
            // ?Lock@UViewport@@UAEHPAEPAH@Z [HP3 0x103f1b20] at 0x103f1c24..0x103f1c3b: Viewport +0x154 = 1 << (RendMap 8 ? 4 : 0)
            Stencil = (byte)(Convert.ToInt32(pc.GetProp("RendMap") ?? 0) == 8 ? 0x10 : 1),
            ViewActorFov = F("FovAngle"),
            UseFixedVisibility = pc.GetZ("UseFixedVisibility"),
            DynamicAntiPortals = Array.Empty<UE2WalkAntiPortal>(),
            StatsOn = statsOn,
            CameraOverride = CameraOverride,
            // UClient +0x58: the client's DecoLayers, config [WinDrv.WindowsClient] (the ViewportManager the boot makes) of the run's ini
            DecoLayers = UEHp3ActorNatives.SystemIni?.Invoke("WinDrv.WindowsClient", "DecoLayers") switch
            {
                { } v when v.Equals("True", StringComparison.OrdinalIgnoreCase) => true,
                { } v when v.Equals("False", StringComparison.OrdinalIgnoreCase) => false,
                var v => throw new NotSupportedException($"[WinDrv.WindowsClient] DecoLayers={v ?? "(absent)"} is not True/False"),
            },
        };
        f.Terrain = (z, k) => Terrain(mapObject(model.Zones[z].ZoneActor) ?? levelInfo, k);
        f.ProjectorWorld = UEHp3Projectors.Current?.World;   // XLevel +0x1138 (the projector natives' level table)
        f.LevelTime = () => levelInfo.GetF(PK.TimeSeconds);
        // the render bodies' appFrand (UBeamEmitter::RenderParticles' FRange::GetRand [HP3 0x103ee160]): the original's one
        // C rand() stream; the port draws them from the Core render stream, never the game's (CLAUDE.md section 2)
        f.RenderRandom = (interp.Natives as UENativesCore)?.RenderStream
            ?? throw new InvalidOperationException("UEHp3FrameHost.Draw: the interpreter has no UENativesCore (no render stream)");
        f.AudioUpdate = lvl.Audio is { } audio ? audio.Update : null;
        levelInfoNow = levelInfo;
        if (actorRender is null) { actorRender = new UE2LevelRender(this); actorRender.BuildRenderData(lvl.Actors); }
        actorRender.LevelActors = lvl.Actors; actorRender.FirstDynamicActor = lvl.FirstDynamicActor;
        actorRender.ViewportActor = pc; actorRender.Skipped.Clear();
        actorRender.ActorProjectors = UEHp3Projectors.Current is { } pt ? pt.ActorProjectors : null;   // AActor +0x244
        actorRender.StaticMeshProjectors = UEHp3Projectors.Current is { } pt2 ? pt2.StaticMeshProjectors : null;   // AActor +0x250
        actorRender.ParticleProjectorCheck = UEHp3Projectors.Current is { } pt3 ? pt3.ParticlePointCheck : null;   // XLevel +0xf0 (AEmitter::CheckForProjectors)
        // UClient +0x4c: the client's NoDynamicLights, config [WinDrv.WindowsClient] of the run's ini
        actorRender.NoDynamicLights = UEHp3ActorNatives.SystemIni?.Invoke("WinDrv.WindowsClient", "NoDynamicLights") switch
        {
            { } v when v.Equals("True", StringComparison.OrdinalIgnoreCase) => true,
            { } v when v.Equals("False", StringComparison.OrdinalIgnoreCase) => false,
            var v => throw new NotSupportedException($"[WinDrv.WindowsClient] NoDynamicLights={v ?? "(absent)"} is not True/False"),
        };
        f.Actors = actorRender;
        scene.AntiPortalsOf = z => actorRender.AntiPortals(z, f.NotPorted);   // Level +0x112c [zone]
        // UShadowBitmapMaterial::Get, called by SetMaterial's compile (UE2ShadowBitmap)
        var shadowScene = new UE2ShadowScene { Interp = interp, Pc = pc, Frame = f, ObjectOf = n => graph.Objects.GetValueOrDefault(n), Node = graph.Node };
        binder.ShadowGet = (list, n) => UE2ShadowBitmap.Get(shadowScene, list, n);
        var r = (ri, f, UE2PlayerSceneNode.GameDraw(ri, f, interp, pc, v => lvl.World.PointRegion(v).ZoneNumber, vc, precache, levelInfo, lvl.Log));
        // Draw's end [HP3 0x104182b2..0x104182bb]: GRenDev->RenderMovie(Viewport), after the Unlock
        if (r.Item3 is null)
        {
            // NOT ORIGINAL (DECISIONS 2026-12-12 "HP3 display"): the surface at the asked mode's size (the original's back buffer
            // at that mode: the script picked the movie for it), shown scaled to fit the frame with black bars
            var (mw, mh) = movieSize ?? (width, height);
            ri.MovieSurface = UEHp3Movie.RenderMovie(pc, mw, mh, interp, lvl);
            ri.MovieWidth = mw; ri.MovieHeight = mh;
            ri.MovieRect = UEHp3Movie.FitRect(mw, mh, width, height);
        }
        if (Environment.GetEnvironmentVariable("HP3_AP_DUMP") is { } dump && !File.Exists(dump)) DumpAntiPortals(dump);
        return r;
    }

    // HP3_AP_DUMP=<file> (diagnostic, the anti-portal check tools/hp3/antiportal_judge.py): after the first drawn frame, Level
    // +0x112c per zone (AP <zone> <actor name> <FDynamicActor +8> <+0x8c min/max> <CullDistance pair>) and each actor's volume
    // (AF <name> <plane> <vertices>, AE <name> <f0,f1,v0,v1>), floats as little-endian bytes hex - bsp_judge.py's line format.
    void DumpAntiPortals(string path)
    {
        static string H(params float[] v) => Convert.ToHexString(v.SelectMany(BitConverter.GetBytes).ToArray()).ToLowerInvariant();
        using var w = new StreamWriter(path);
        var done = new HashSet<UEObject>(ReferenceEqualityComparer.Instance);
        for (int z = 0; z < actorRender.ZoneAntiPortals.Length; z++)
            foreach (var a in actorRender.ZoneAntiPortals[z])
            {
                string n = $"{a.GetProp("Name")}".ToLowerInvariant();
                var d = actorRender.GetActorRenderData(a, null);
                w.WriteLine($"AP\t{z}\t{n}\t{H(d.LocalToWorld)}\t{H(d.Box.Min.x, d.Box.Min.y, d.Box.Min.z, d.Box.Max.x, d.Box.Max.y, d.Box.Max.z)}\t{H(a.GetF("CullDistance"), a.GetF("CullDistanceSW"))}");
                if (!done.Add(a)) continue;
                var cv = ((IUE2ActorAssets)this).ConvexVolume(a.GetProp("AntiPortal"));
                for (int i = 0; i < cv.FacePlanes.Length; i++)
                    w.WriteLine($"AF\t{n}\t{H(cv.FacePlanes[i].X, cv.FacePlanes[i].Y, cv.FacePlanes[i].Z, cv.FacePlanes[i].W)}\t{H(cv.FaceVertices[i].SelectMany(v => new[] { v.x, v.y, v.z }).ToArray())}");
                foreach (var e in cv.Edges) w.WriteLine($"AE\t{n}\t{e.Face0},{e.Face1},{e.Vertex0},{e.Vertex1}");
            }
    }
}

// A finished frame handed to the frontend in memory (UEHp3FrameHost.Finish): the objects are Core's own, so the device's
// caches keyed by identity work across frames as with a frame file's ids.
public sealed class UE2FinishedFrame
{
    public string Name;
    public UE2RenderList List;           // null: Core refused the frame (Refused)
    public string Refused;
    public int Width, Height;            // the viewport's size the frame was drawn at (UViewport SizeX / SizeY)
    public string ShotFile;              // UViewport::Exec SHOT's file (UEHp3Map.Shot): the frontend writes this frame's pixels there (UEHp3Shot.Bitmap)
    public IReadOnlyList<string> NotPorted;
    // NOT ORIGINAL, render only (D-93 "HP3 display interpolation"): the count of view cuts Core saw up to this frame (the
    // cutscene camera's instant moves, UEHp3ViewCut); a frame whose count differs from the previous frame's starts a new shot:
    // the frontend draws no view between the two. Read by no judge.
    public int ViewCut;
    // NOT ORIGINAL, render only (D-93 "HP3 display interpolation", material time): Level.TimeSeconds (+0x488) as this frame's
    // SetMaterial calls read it (UE2MaterialBinder.Time). The frontend evaluates the passes' functions of the time
    // (UEMaterialPass.TimeStage / TimeColor) at a display frame's time between the previous frame's and this one. Read by no judge.
    public float LevelTime;
    // NOT ORIGINAL, render scheduling only: the frame's sequence number (UE2FrameRecycle): the frontend tells Core the lowest one
    // it still holds, so Core reuses the buffers of frames below it. Read by no judge.
    public long Seq;
    public readonly Dictionary<object, UE2TextureImage> Images;
    public readonly Dictionary<object, string> Labels;
    public UE2FinishedFrame() { Images = new(ReferenceEqualityComparer.Instance); Labels = new(ReferenceEqualityComparer.Instance); }
    // the frame owner's kept tables, empty (UEHp3FrameHost.FrameTables)
    internal UE2FinishedFrame(Dictionary<object, UE2TextureImage> images, Dictionary<object, string> labels) { Images = images; Labels = labels; }
}
