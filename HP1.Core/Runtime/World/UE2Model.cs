// HP3 (UE2, package 128/129) native data of UModel: what UModel::Serialize reads after the object's tags (UModel has no
// script class: its tags are UObject's). Each reader is ported from the HP3 Engine.dll body named above it; the structures
// hold what the original's object holds, offsets noted (+0x..). Names: a struct name from an exported symbol is the
// original's; a member that the HP1 port's UE1 UModel reader names, read at the same place of the same serialization
// order, keeps that name (Vectors, Points, Nodes, Surfs, Verts, NumSharedSides, NumZones, Zones, Polys, Bounds,
// LeafHulls, Leaves, Lights, RootOutside, Linked, the FBspNode/FBspSurf/FLeaf members); a member no symbol and no UE1
// counterpart names is called by its offset. Object references are the package's raw compact index.
// Judge: tools/hp3/assets_judge.py (the real bodies under unicorn over every shipped Model).
using System;
using HP1.UEScript;

namespace HP1.Core
{
    public struct FPlane { public float X, Y, Z, W; }

    // FBspNode, 0x78 bytes (+0x6c is a TArray the load does not serialize)
    public struct FBspNode
    {
        public FPlane Plane;                 // +0x00
        public ulong ZoneMask;               // +0x10
        public int iVertPool, iSurf, iBack, iFront, iPlane;   // +0x18..+0x28
        public FSphere Sphere2C, Sphere3C;   // +0x2c, +0x3c
        public int iCollisionBound, iRenderBound;              // +0x4c, +0x50
        public byte iZone0, iZone1, NumVertices, NodeFlags;    // +0x54..+0x57 (NodeFlags &= 0x1f on load)
        public int iLeaf0, iLeaf1;           // +0x58, +0x5c
        public int Int60, Int64, Int68;      // +0x60..+0x68
    }

    // FBspSurf, 0x40 bytes (+0x20 is a TArray the load does not serialize)
    public struct FBspSurf
    {
        public int Material;                 // +0x00 (object)
        public uint PolyFlags;               // +0x04
        public int pBase, vNormal, vTextureU, vTextureV, iBrushPoly;   // +0x08..+0x18
        public int Actor;                    // +0x1c (object)
        public FPlane Plane;                 // +0x2c
        public float Float3C;                // +0x3c
    }

    public struct FVert { public int pVertex, iSide; }                       // 8 bytes
    // FZoneProperties, 0x18 bytes
    public sealed class FPolyRecord
    {
        public UEVector Base, Normal, TextureU, TextureV; public UEVector[] Vertices; public uint PolyFlags;
        public int Actor, Material, ItemName, iLink, iBrushPoly; public float LightMapScale = 32f;
    }
    public struct FZoneProperties { public int ZoneActor; public float Float04; public ulong Connectivity, Visibility; }
    public struct FLeaf { public int iZone, iPermeating, iVolumetric; public ulong VolumetricMask; }   // 0x14 bytes

    // FBspVertex, 0x28 bytes
    public struct FBspVertex { public UEVector Position, Normal; public float U, V, U2, V2; }
    // FBspSection, 0x30 bytes: its FBspVertexStream (+0: Vertices +8, Revision +0x1c), then +0x20..+0x2c
    public sealed class FBspSection
    {
        public FBspVertex[] Vertices; public int VertexStreamRevision;
        public int Int20; public int Material24; public uint Dword28; public int Int2C;
    }

    // An element of FLightMap's array at +0x8c, 0x34 bytes
    public sealed class FLightMapLight
    {
        public int Object00; public byte[] Bytes04; public int Int10, Int14, Int18, Int1C, Int20, Int24, Int30;
    }
    // FLightMap, 0xa4 bytes
    public sealed class FLightMap
    {
        public int Object04;                 // +0x04
        public int Index08, Index0C, Index10, Index14, Index18, Index1C, Index20;   // +0x08..+0x20 (compact indices)
        public int Int24;                    // +0x24
        public float[] Matrix28;             // +0x28, sixteen floats
        public UEVector Vector68, Vector74, Vector80;   // +0x68, +0x74, +0x80
        public FLightMapLight[] Lights8C;    // +0x8c
    }
    // FStaticLightMapTexture (at +0x14 of FLightMapTexture): two TLazyArray<BYTE> (+0x04, +0x1c), +0x34..+0x48
    public sealed class FStaticLightMapTexture
    {
        public byte[] Data04, Data1C;        // the lazy arrays' bytes
        public byte Byte34; public int Int38, Int3C, Int48;
    }
    // FLightMapTexture, 0x6c bytes
    public sealed class FLightMapTexture
    {
        public int Object04; public int[] Ints08; public FStaticLightMapTexture StaticTexture;
        public ulong Qword60; public int Int68;
    }

    public sealed class UE2Model
    {
        public FBox BoundingBox; public FSphere BoundingSphere;   // UPrimitive's
        public UEVector[] Vectors, Points;  // +0x7c, +0x8c
        public FBspNode[] Nodes;            // +0x5c
        public FBspSurf[] Surfs;            // +0x9c
        public FVert[] Verts;               // +0x6c
        public int NumSharedSides, NumZones;// +0x118, +0x11c
        public FZoneProperties[] Zones;     // +0x120, NumZones of them
        public int Polys;                   // +0x58 (object)
        public FBox[] Bounds;               // +0xac
        public int[] LeafHulls;             // +0xb8
        public FLeaf[] Leaves;              // +0xc4
        public int[] Lights;                // +0xd0 (objects)
        public int RootOutside, Linked;     // +0x10c, +0x110
        // FBspNode +0x6c (not serialized): the projectors attached to a node (UModel::AttachProjector), per node index
        public System.Collections.Generic.List<HP1.UEScript.Render.UE2StaticProjectorInfo>[] NodeProjectors;
        public FBspSection[] Sections;      // +0xdc
        public FLightMap[] LightMaps;       // +0xf4
        public FLightMapTexture[] LightMapTextures;   // +0xe8
        public readonly System.Collections.Generic.List<int> DirtyLightMaps = new();   // +0x100 (runtime): lightmaps RenderLevel bumps the revision of (writer not traced)
    }

    public static class UE2ModelReader
    {
        // Shipped Models are in version 128/129 packages; every version test in these bodies compares with 0x74 or less.
        const int MinVer = 0x74, MaxVer = 129;

        // Original: Engine.dll ?Serialize@UModel@@UAEXAAVFArchive@@@Z [HP3 0x1044f4c0]
        public static UE2Model Read(RawReader r, int ver)
        {
            if (ver < MinVer || ver > MaxVer) throw new NotSupportedException($"UE2 model reader: package version {ver}, only {MinVer}..{MaxVer} is ported");
            var m = new UE2Model();
            m.BoundingBox = UE2StaticMeshReader.ReadBox(r);       // UPrimitive::Serialize [HP3 0x1048c6c0]
            m.BoundingSphere = UE2StaticMeshReader.ReadSphere(r);
            m.Vectors = Arr(r, ReadVector);         // [HP3 0x1044c7a0 -> 0x1035e130]
            m.Points = Arr(r, ReadVector);
            m.Nodes = Arr(r, ReadNode);             // [HP3 0x1044e760 -> 0x1044daa0]
            m.Surfs = Arr(r, ReadSurf);             // [HP3 0x1044d870 -> 0x1044ca60]
            m.Verts = Arr(r, rr => new FVert { pVertex = rr.CompactIndex(), iSide = rr.CompactIndex() });  // [HP3 0x1044aba0 -> 0x1044a1d0], FVert<< 0x1031b640
            m.NumSharedSides = r.Int32();
            m.NumZones = r.Int32();
            if (m.NumZones < 0 || m.NumZones > 64) throw new System.IO.InvalidDataException($"NumZones {m.NumZones}");
            m.Zones = new FZoneProperties[m.NumZones];
            for (int i = 0; i < m.NumZones; i++) m.Zones[i] = ReadZone(r);
            m.Polys = r.CompactIndex();             // then Ar.Preload(Polys): no bytes
            m.Bounds = Arr(r, UE2StaticMeshReader.ReadBox);       // [HP3 0x1044aa20]
            m.LeafHulls = Arr(r, rr => rr.Int32()); // [HP3 0x1035de40]
            m.Leaves = Arr(r, ReadLeaf);            // [HP3 0x1044ac60]
            m.Lights = Arr(r, rr => rr.CompactIndex());           // [HP3 0x1043d840]
            m.RootOutside = r.Int32();
            m.Linked = r.Int32();
            m.Sections = Arr(r, ReadSection);       // Ver >= 0x69 [HP3 0x1044e820]
            m.LightMaps = Arr(r, ReadLightMap);     // Ver >= 0x69 [HP3 0x1044f350]
            m.LightMapTextures = Arr(r, ReadLightMapTexture);     // Ver >= 0x6e [HP3 0x1044d930]
            return m;
        }

        static T[] Arr<T>(RawReader r, Func<RawReader, T> elem)
        {
            int n = r.CompactIndex();
            if (n < 0) throw new System.IO.InvalidDataException($"negative array count {n}");
            var a = new T[n];
            for (int i = 0; i < n; i++) a[i] = elem(r);
            return a;
        }

        static ulong U64(RawReader r) { ulong lo = r.UInt32(); return lo | (ulong)r.UInt32() << 32; }

        static UEVector ReadVector(RawReader r) => new UEVector(r.Single(), r.Single(), r.Single());

        // Original: Engine.dll ?Serialize@UPolys@@UAEXAAVFArchive@@@Z [HP3 0x10379f40] (after UObject::Serialize, the reader's
        // position): int Num, int Max [??6@YAAAVFArchive@@AAV0@AAH@Z, 0x10379fc3 / 0x10379fcd], then Num FPolys
        // Original: Engine.dll ??6@YAAAVFArchive@@AAV0@AAVFPoly@@@Z [HP3 0x10449cf0] (thunk 0x10309340): compact NumVertices (+0x100), Base,
        // Normal, TextureU, TextureV, the vertices, PolyFlags (+0xf0), Actor, Material (objects), ItemName (name), compact iLink
        // (+0x104), compact iBrushPoly (+0x108); Ver < 0x4e: two shorts PanU / PanV (refused); Ver > 0x69: LightMapScale (+0x144).
        public static FPolyRecord[] ReadPolys(RawReader r, int ver)
        {
            if (ver < 0x4e) throw new NotSupportedException($"FPoly: package version {ver} < 0x4e (PanU/PanV rebase) is not ported");
            int num = r.Int32(); r.Int32();
            var polys = new FPolyRecord[num];
            for (int i = 0; i < num; i++)
            {
                int nv = r.CompactIndex();
                var p = new FPolyRecord { Base = ReadVector(r), Normal = ReadVector(r), TextureU = ReadVector(r), TextureV = ReadVector(r), Vertices = new UEVector[nv] };
                for (int k = 0; k < nv; k++) p.Vertices[k] = ReadVector(r);
                p.PolyFlags = r.UInt32(); p.Actor = r.CompactIndex(); p.Material = r.CompactIndex(); p.ItemName = r.CompactIndex();
                p.iLink = r.CompactIndex(); p.iBrushPoly = r.CompactIndex();
                if (ver > 0x69) p.LightMapScale = r.Single();
                polys[i] = p;
            }
            return polys;
        }
        static FPlane ReadPlane(RawReader r) => new FPlane { X = r.Single(), Y = r.Single(), Z = r.Single(), W = r.Single() };

        // Original: Engine.dll ??6@YAAAVFArchive@@AAV0@AAVFBspNode@@@Z [HP3 0x1044af00]
        static FBspNode ReadNode(RawReader r)
        {
            var n = new FBspNode { Plane = ReadPlane(r), ZoneMask = U64(r) };
            n.NodeFlags = r.Byte();
            n.iVertPool = r.CompactIndex(); n.iSurf = r.CompactIndex(); n.iBack = r.CompactIndex(); n.iFront = r.CompactIndex();
            n.iPlane = r.CompactIndex(); n.iCollisionBound = r.CompactIndex(); n.iRenderBound = r.CompactIndex();
            n.Sphere2C = UE2StaticMeshReader.ReadSphere(r);    // Ver >= 0x46
            n.Sphere3C = UE2StaticMeshReader.ReadSphere(r);
            n.iZone0 = r.Byte(); n.iZone1 = r.Byte(); n.NumVertices = r.Byte();
            n.iLeaf0 = r.Int32(); n.iLeaf1 = r.Int32();
            n.Int60 = r.Int32(); n.Int64 = r.Int32(); n.Int68 = r.Int32();   // Ver >= 0x65
            n.NodeFlags &= 0x1f;                                               // on load [HP3 0x1044b10c]
            return n;
        }

        // Original: Engine.dll ??6@YAAAVFArchive@@AAV0@AAVFBspSurf@@@Z [HP3 0x10449ae0]
        static FBspSurf ReadSurf(RawReader r)
        {
            var s = new FBspSurf { Material = r.CompactIndex(), PolyFlags = r.UInt32() };
            s.pBase = r.CompactIndex(); s.vNormal = r.CompactIndex(); s.vTextureU = r.CompactIndex(); s.vTextureV = r.CompactIndex();
            s.iBrushPoly = r.CompactIndex();        // Ver >= 0x65: no iLightMap before it
            s.Actor = r.CompactIndex();
            s.Plane = ReadPlane(r);                 // Ver > 0x56
            s.Float3C = r.Single();                 // Ver >= 0x6a
            return s;
        }

        // Original: not exported: FUN_10449270 [HP3 0x10449270] (FZoneProperties operator<<; UModel::Serialize's callee at 0x1044f571)
        static FZoneProperties ReadZone(RawReader r)
        {
            var z = new FZoneProperties { ZoneActor = r.CompactIndex() };
            z.Connectivity = U64(r); z.Visibility = U64(r); z.Float04 = r.Single();
            return z;
        }

        // Original: not exported: FUN_10449360 [HP3 0x10449360] (FLeaf operator<<; called by the array body 0x1044ac60)
        static FLeaf ReadLeaf(RawReader r)
            => new FLeaf { iZone = r.CompactIndex(), iPermeating = r.CompactIndex(), iVolumetric = r.CompactIndex(), VolumetricMask = U64(r) };

        // Original: Engine.dll ??6@YAAAVFArchive@@AAV0@AAUFBspVertex@@@Z [HP3 0x1031f4a0]
        static FBspVertex ReadBspVertex(RawReader r)
        {
            var v = new FBspVertex { Position = ReadVector(r), U = r.Single(), V = r.Single(), U2 = r.Single(), V2 = r.Single() };
            v.Normal = ReadVector(r);               // Ver >= 0x6d
            return v;
        }

        // Original: Engine.dll ??6@YAAAVFArchive@@AAV0@AAVFBspSection@@@Z [HP3 0x1036ca10]
        // Original: not exported: FUN_1035ff00 [HP3 0x1035ff00] (TArray<FBspVertex> operator<<)
        static FBspSection ReadSection(RawReader r)
        {
            var s = new FBspSection { Vertices = Arr(r, ReadBspVertex), VertexStreamRevision = r.Int32() };
            s.Material24 = r.CompactIndex(); s.Int20 = r.Int32(); s.Dword28 = r.UInt32(); s.Int2C = r.Int32();
            return s;
        }

        // Original: Engine.dll ??6@YAAAVFArchive@@AAV0@AAVFLightMap@@@Z [HP3 0x103a2f60]
        static FLightMap ReadLightMap(RawReader r)
        {
            var l = new FLightMap
            {
                Index08 = r.CompactIndex(),
                Index0C = r.CompactIndex(),
                Index10 = r.CompactIndex(),
                Index14 = r.CompactIndex(),
                Index18 = r.CompactIndex(),
                Index1C = r.CompactIndex(),
                Index20 = r.CompactIndex(),
                Matrix28 = new float[16],
            };
            for (int k = 0; k < 16; k++) l.Matrix28[k] = r.Single();   // FMatrix<< not exported: FUN_1031a4b0 [HP3 0x1031a4b0]
            l.Vector68 = ReadVector(r); l.Vector74 = ReadVector(r); l.Vector80 = ReadVector(r);
            l.Lights8C = Arr(r, ReadLightMapLight); // Ver >= 0x6b [HP3 0x1039fd60]
            l.Object04 = r.CompactIndex();          // Ver >= 0x6e
            l.Int24 = r.Int32();
            return l;
        }

        // Original: not exported: FUN_1035c990 [HP3 0x1035c990] (the element of FLightMap's array; called by 0x1039fd60)
        static FLightMapLight ReadLightMapLight(RawReader r)
        {
            var e = new FLightMapLight { Object00 = r.CompactIndex(), Bytes04 = Bytes(r) };
            e.Int10 = r.Int32(); e.Int14 = r.Int32();
            e.Int30 = r.Int32();                    // Ver >= 0x5b
            e.Int18 = r.Int32(); e.Int1C = r.Int32(); e.Int20 = r.Int32(); e.Int24 = r.Int32();   // Ver >= 0x6b
            return e;
        }

        // Original: not exported: FUN_1034c1f0 [HP3 0x1034c1f0] (TArray<BYTE> operator<<: a count, the bytes in bulk)
        static byte[] Bytes(RawReader r)
        {
            int n = r.CompactIndex();
            if (n < 0) throw new System.IO.InvalidDataException($"negative byte array count {n}");
            var b = new byte[n];
            for (int i = 0; i < n; i++) b[i] = r.Byte();
            return b;
        }

        // Original: Engine.dll ??6@YAAAVFArchive@@AAV0@AAVFLightMapTexture@@@Z [HP3 0x1036c960]
        static FLightMapTexture ReadLightMapTexture(RawReader r)
        {
            var t = new FLightMapTexture { Object04 = r.CompactIndex(), Ints08 = Arr(r, rr => rr.Int32()) };
            t.Qword60 = U64(r); t.Int68 = r.Int32();
            t.StaticTexture = ReadStaticLightMapTexture(r);   // Ver >= 0x74
            return t;
        }

        // Original: Engine.dll ??6@YAAAVFArchive@@AAV0@AAVFStaticLightMapTexture@@@Z [HP3 0x1035ca50]
        static FStaticLightMapTexture ReadStaticLightMapTexture(RawReader r)
        {
            var s = new FStaticLightMapTexture { Data04 = LazyBytes(r), Data1C = LazyBytes(r) };
            s.Byte34 = r.Byte(); s.Int38 = r.Int32(); s.Int3C = r.Int32(); s.Int48 = r.Int32();
            return s;
        }

        // TLazyArray<BYTE> operator<< loading, Ver > 0x3d: the end position; the bytes (a TArray<BYTE> at the archive's
        // position: what the lazy loader reads when the data is first used, or the load itself with GUglyHackFlags bit 8);
        // Seek to the end. The port reads the bytes at load: the same bytes, earlier.
        // Original: not exported: FUN_1034da40 [HP3 0x1034da40] (called twice by FStaticLightMapTexture<<)
        static byte[] LazyBytes(RawReader r)
        {
            int end = r.Int32();
            byte[] b = Bytes(r);
            r.Position = end;
            return b;
        }
    }
}
