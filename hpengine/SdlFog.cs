// ZONE FOG ON SURFACES (C4): the fog maps are Core's (HP1.Core LevelFogMaps — which surfaces, which lights, the frame's
// camera and frustum, colour, FogMap.Build), one set per frame of the occlusion tree, one map per draw record. Here only
// the atlas: layout of the records Core builds fog maps for (shelves of 512 px, gap 2, 1 px border by edge repeat), one atlas per Core frame,
// bytes ×2 (D3DDrv RGBA7 converter, 0x100022c0), BGRA -> RGBA. Shader: light·(1 − a) + rgb (D3DDrv :6260-6300).
// Mover polygons (MoverScene) have their slots in the same atlases: Core's LevelFogMaps.MoverTiles per frame.
// Actor vertex fog is a separate pass: Core ActorFogFrame (HP1.Core/Runtime/Render, LightAndFog over FogMap.VertexFog).
using HP1.UEScript;

namespace HPEngine
{
    public sealed class FogSurf
    {
        public int Record, LightMap, UClamp, VClamp, TileX, TileY;   // Record: Core's LevelFogMaps.Records key; a mover's: MoverScene.FogKeys index
        public bool Mover;   // a mover polygon's slot (Core LevelFogMaps.MoverTiles)
        public readonly List<(int first, int count)> Pieces = new();   // vertices of pieces reading this tile
    }

    public sealed class FogScene
    {
        public const int W = 512;
        public int H = 1;
        public readonly List<FogSurf> Surfaces;
        // Atlas per Core frame of the last Fill (index 0 master, i + 1 WorldFrame.Views[i]); a tile Core did not rebuild
        // this tick (the surface was not drawn by that frame) keeps its last bytes.
        public readonly List<byte[]> Atlases = new();
        // Per Core frame of the last Fill: the draw records SetupForSurf gave a fog map this tick (Core's
        // LevelFogMaps.RecordPolys keys: a record with volumetric lights, Render.dll.c:19944-19947); an HP2 Lumos carrier
        // gets its fog map pass only then (SdlRenderer.DrawLumos).
        public readonly List<HashSet<int>> Built = new();
        // Mover polygons (MoverScene.FogKeys: slot Record -> (mover ObjectId, FPoly)) and, per Core frame of the last Fill,
        // the polygons whose record has a fog map (Core LevelFogMaps.MoverBuilt: the journal's fogmap=1).
        readonly IReadOnlyList<(int MoverId, int Poly)> _moverKeys;
        public readonly List<HashSet<(int MoverId, int Poly)>> MoverBuilt = new();
        // Per atlas: how many Fills wrote to it, and the rows [Y0, Y1) the last of them wrote (render scheduling only: the
        // renderer uploads an atlas when its count moved, and only those rows when it moved by one; RowsToUpload).
        public readonly List<(int Version, int Y0, int Y1)> Written = new();
        // The rows [Y0, Y1) of atlas f that a texture holding its bytes as of count `uploaded` (-1: nothing yet) lacks;
        // null: none. Every row unless exactly one Fill wrote since.
        public (int Y0, int Y1)? RowsToUpload(int f, int uploaded)
        {
            var (version, y0, y1) = Written[f];
            if (version == uploaded) return null;
            return uploaded < 0 || version != uploaded + 1 ? (0, H) : (Math.Max(0, y0), Math.Min(H, y1));
        }

        // Layout: shelves by descending VClamp, start (2,2), gap 2; vertex UV3 -> atlas. movers: the mover mesh, whose
        // FogSurfaces share the atlas (their slots after the level's in the input order of the layout).
        public FogScene(WorldMesh mesh, WorldMesh movers = null, IReadOnlyList<(int MoverId, int Poly)> moverKeys = null)
        {
            Surfaces = movers is null ? mesh.FogSurfaces : mesh.FogSurfaces.Concat(movers.FogSurfaces).ToList();
            _moverKeys = moverKeys;
            var order = Enumerable.Range(0, Surfaces.Count).OrderByDescending(i => Surfaces[i].VClamp).ToList();
            int x = 2, y = 2, shelf = 0;
            foreach (int i in order)
            {
                int w = Surfaces[i].UClamp, h = Surfaces[i].VClamp;
                if (x + w + 2 > W) { x = 2; y += shelf + 2; shelf = 0; }
                Surfaces[i].TileX = x; Surfaces[i].TileY = y;
                x += w + 2; if (h > shelf) shelf = h;
            }
            int used = y + shelf + 2;
            while (H < used) H <<= 1;
            foreach (FogSurf s in Surfaces)
            {
                WorldMesh of = s.Mover ? movers : mesh;
                foreach (var (first, count) in s.Pieces)
                    for (int k = 0; k < count; k++)
                    {
                        Vertex v = of.Vertices[first + k];
                        v.U3 = (s.TileX + v.U3) / W; v.V3 = (s.TileY + v.V3) / H;
                        of.Vertices[first + k] = v;
                    }
            }
        }

        // Core's tiles of this tick into the per-frame atlases.
        public void Fill(LevelFogMaps fm)
        {
            foreach (HashSet<int> b in Built) b.Clear();
            foreach (var b in MoverBuilt) b.Clear();
            if (fm is null || Surfaces.Count == 0) return;
            for (int f = 0; f < fm.Tiles.Count; f++)
            {
                if (Built.Count <= f) Built.Add(new HashSet<int>());
                if (MoverBuilt.Count <= f) MoverBuilt.Add(new HashSet<(int, int)>());
                if (f < fm.RecordPolys.Count) Built[f].UnionWith(fm.RecordPolys[f].Keys);
                if (f < fm.MoverBuilt.Count) MoverBuilt[f].UnionWith(fm.MoverBuilt[f]);
                if (Atlases.Count <= f) { Atlases.Add(new byte[W * H * 4]); Written.Add((0, 0, 0)); }
                byte[] rgba = Atlases[f];
                int y0 = int.MaxValue, y1 = 0;
                foreach (FogSurf s in Surfaces)
                {
                    byte[] src;
                    if (s.Mover)
                    {
                        // Core's tile of a drawn mover polygon; null — no fog-zone record this frame: the slot is emptied.
                        if (f >= fm.MoverTiles.Count || !fm.MoverTiles[f].TryGetValue(_moverKeys[s.Record], out src)) continue;
                        if (src is null) { Clear(rgba, s); y0 = Math.Min(y0, s.TileY - 1); y1 = Math.Max(y1, s.TileY + s.VClamp + 1); continue; }
                    }
                    else if (!fm.Tiles[f].TryGetValue(s.Record, out src) || src is null) continue;
                    int w = s.UClamp, h = s.VClamp;
                    y0 = Math.Min(y0, s.TileY - 1); y1 = Math.Max(y1, s.TileY + h + 1);
                    for (int yy = -1; yy <= h; yy++)
                    {
                        int sy = Math.Clamp(yy, 0, h - 1), ay2 = s.TileY + yy;
                        for (int xx = -1; xx <= w; xx++)
                        {
                            int sx = Math.Clamp(xx, 0, w - 1), ax2 = s.TileX + xx;
                            int o = (sy * w + sx) * 4, d = (ay2 * W + ax2) * 4;
                            rgba[d] = (byte)(src[o + 2] * 2); rgba[d + 1] = (byte)(src[o + 1] * 2);
                            rgba[d + 2] = (byte)(src[o] * 2); rgba[d + 3] = (byte)(src[o + 3] * 2);
                        }
                    }
                }
                if (y1 > y0) Written[f] = (Written[f].Version + 1, y0, y1);
            }
        }

        // The slot with its 1 px border, all zero.
        static void Clear(byte[] rgba, FogSurf s)
        {
            for (int yy = -1; yy <= s.VClamp; yy++)
                Array.Clear(rgba, ((s.TileY + yy) * W + s.TileX - 1) * 4, (s.UClamp + 2) * 4);
        }
    }
}
