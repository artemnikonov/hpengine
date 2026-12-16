// HP3 (UE2, package 129) native data of ATerrainInfo and UTerrainSector: what the class's Serialize body reads after the
// object's tags. Ported from the HP3 Engine.dll bodies named above each reader; offsets noted (+0x..).
// Names: ATerrainInfo's members are the script class's native variables (Engine.TerrainInfo declares them in the order
// and with the sizes of the offsets the body uses: DecoLayers +0x130c ... Sectors +0x1330 ... OldHeightmap +0x1434);
// UTerrainSector has no script class and no symbol names its members: they are called by their offset.
// Object references are the package's raw compact index.
// What is NOT here because it is not native data: the heightmap is the texture TerrainMap (a tag of the TerrainInfo, a
// G16 texture), the layers' textures and alpha maps are the tagged Layers[32] (TerrainLayer.Texture / AlphaMap), and
// QuadVisibilityBitmap / EdgeTurnBitmap / QuadDomMaterialBitmap are tagged arrays (UETaggedProperties reads all of them).
// UTerrainPrimitive [HP3 0x10524850] has no shipped object and is not ported.
// Judge: tools/hp3/assets_judge.py (the real bodies under unicorn over every shipped TerrainInfo and TerrainSector).
using System;
using HP1.UEScript;

namespace HP1.Core
{
    // Engine.TerrainInfo.NormalPair, 0x18 bytes
    public struct FTerrainNormalPair { public UEVector Normal1, Normal2; }

    public sealed class UE2TerrainInfo
    {
        public int[] Sectors;                        // +0x1330 (TerrainSector objects)
        public UEVector[] Vertices;                  // +0x133c
        public int HeightmapX, HeightmapY;           // +0x1348, +0x134c
        public int SectorsX, SectorsY;               // +0x1350, +0x1354
        public FTerrainNormalPair[] FaceNormals;     // +0x135c
        public UEVector[] ToWorld, ToHeightmap;      // +0x1368, +0x1398: four vectors each (twelve floats in member order)
        public uint[] VertexColors;                  // +0x1414 (FColor as the dword in memory)
    }

    // The sector's element at +0x38, 0x10 bytes: an object +0, a byte array +4
    public sealed class FTerrainSectorLightInfo { public int Object00; public byte[] Bytes04; }

    public sealed class UE2TerrainSector
    {
        public FTerrainSectorLightInfo[] LightInfos38;   // +0x38
        public int Object44;                             // +0x44 (object)
        public FBox Box48;                               // +0x48
        public int Int64, Int68, Int6C, Int70;           // +0x64..+0x70
        public int Int90;                                // +0x90: set to -1 by the body on load, not read
    }

    public static class UE2TerrainReader
    {
        // The branches for older packages (Ver < 0x53, < 0x4c, 0x4b..0x51, 0x56/0x57, < 0x75) are not ported.
        const int MinVer = 0x77, MaxVer = 129;

        // The native body of a TerrainInfo export whose tags end at the reader's position. On load the body also copies
        // TerrainMap (+0x3fc, a tagged property) into OldTerrainMap (+0x1430): that is the object loader's, not read here.
        // For Ver < 0x73 / < 0x77 the body zeroes three members of every DecoLayer; not reached at the shipped versions.
        // Original: Engine.dll ?Serialize@ATerrainInfo@@UAEXAAVFArchive@@@Z [HP3 0x10534d30]
        // Original: Engine.dll ?Serialize@AActor@@UAEXAAVFArchive@@@Z [HP3 0x103e5370] (loading: UObject::Serialize only)
        public static UE2TerrainInfo ReadTerrainInfo(RawReader r, int ver)
        {
            RequireVer(ver);
            var t = new UE2TerrainInfo();
            t.Sectors = UE2StaticMeshReader.Array(r, rr => rr.CompactIndex());        // [HP3 0x1052cd70]
            t.Vertices = UE2StaticMeshReader.Array(r, UE2StaticMeshReader.ReadVector); // [HP3 0x1035e130]
            t.SectorsX = r.Int32(); t.SectorsY = r.Int32();
            t.FaceNormals = UE2StaticMeshReader.Array(r, rr => new FTerrainNormalPair   // [HP3 0x1052ceb0]: six floats
            { Normal1 = UE2StaticMeshReader.ReadVector(rr), Normal2 = UE2StaticMeshReader.ReadVector(rr) });
            t.ToWorld = ReadCoords(r);
            t.ToHeightmap = ReadCoords(r);
            t.HeightmapX = r.Int32(); t.HeightmapY = r.Int32();
            t.VertexColors = UE2StaticMeshReader.Array(r, UE2StaticMeshReader.ReadColor);   // Ver > 0x74 [HP3 0x104b7320]
            return t;
        }

        // Original: not exported: FUN_104e2080 [HP3 0x104e2080] (twelve floats in memory order; called twice in a row by
        // ATerrainInfo::Serialize at 0x10534dee / 0x10534dfe)
        static UEVector[] ReadCoords(RawReader r)
        {
            var c = new UEVector[4];
            for (int i = 0; i < 4; i++) c[i] = UE2StaticMeshReader.ReadVector(r);
            return c;
        }

        // Original: Engine.dll ?Serialize@UTerrainSector@@UAEXAAVFArchive@@@Z [HP3 0x1052f200]
        // Original: not exported: FUN_1052ede0 [HP3 0x1052ede0] (the array at +0x38; UTerrainSector::Serialize's callee
        // after the FBox)
        public static UE2TerrainSector ReadTerrainSector(RawReader r, int ver)
        {
            RequireVer(ver);
            var s = new UE2TerrainSector();
            s.Object44 = r.CompactIndex();
            s.Int64 = r.Int32(); s.Int68 = r.Int32(); s.Int6C = r.Int32(); s.Int70 = r.Int32();
            s.Box48 = UE2StaticMeshReader.ReadBox(r);     // Ver >= 0x75
            s.LightInfos38 = UE2StaticMeshReader.Array(r, rr => new FTerrainSectorLightInfo
            { Object00 = rr.CompactIndex(), Bytes04 = UE2StaticMeshReader.ReadBytes(rr) });
            s.Int90 = -1;
            return s;
        }

        static void RequireVer(int ver)
        {
            if (ver < MinVer || ver > MaxVer) throw new NotSupportedException($"UE2 terrain reader: package version {ver}, only {MinVer}..{MaxVer} is ported");
        }
    }
}
