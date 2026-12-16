// HP3 (UE2, package 129) native data of UStaticMesh and UStaticMeshInstance: what the class's Serialize body reads after
// the object's tags (UETaggedProperties ends there). Each reader is ported from the HP3 Engine.dll body named above it;
// the data structures hold what the original's object holds, at the offsets noted (+0x..), with these names:
//  - a name from an exported symbol (a struct's operator<< / accessor: FStaticMeshSection, Revision = GetRevision's field)
//    is the original's;
//  - a member no symbol names is called by its offset (Int04, Word08 ...): the binary does not carry its name.
// An object reference is the package's raw compact index (the original holds a UObject*; resolving it is the loader's).
// Judge: tools/hp3/assets_judge.py runs the real bodies under unicorn over every shipped object.
using System;
using System.Collections.Generic;
using HP1.UEScript;

namespace HP1.Core
{
    public struct FBox { public UEVector Min, Max; public byte IsValid; }
    public struct FSphere { public float X, Y, Z, W; }
    // UConvexVolume (UPrimitive: BoundingBox +0x2c, BoundingSphere +0x48): Faces +0x58 (0x1c each: FPlane, vertex TArray
    // +0x10), Edges +0x64 (0x10 each: two faces, a vertex index in each), BoundingBox +0x70
    public sealed class UE2ConvexVolume
    {
        public FBox PrimitiveBox; public FSphere PrimitiveSphere;
        public FPlane[] FacePlanes; public UEVector[][] FaceVertices;
        public (int Face0, int Face1, int Vertex0, int Vertex1)[] Edges;
        public FBox BoundingBox;
    }

    // FStaticMeshSection, 0x14 bytes (+0 is not serialized at v >= 0x70)
    public struct FStaticMeshSection { public int Int04; public ushort Word08, Word0A, Word0C, Word0E, Word10; }
    // FStaticMeshVertex, 0x18 bytes
    public struct FStaticMeshVertex { public UEVector Position, Normal; }
    public struct FStaticMeshUV { public float U, V; }
    // FStaticMeshUVStream, 0x24 bytes: UVs +8, +0x14, Revision +0x20
    public sealed class FStaticMeshUVStream { public FStaticMeshUV[] UVs; public int Int14; public int Revision; }
    // FRawColorStream: Colors +8 (FColor as the dword in memory: the first serialized byte lands at +2), Revision +0x1c
    public sealed class FRawColorStream { public uint[] Colors; public int Revision; }
    // FRawIndexBuffer: Indices +4, Revision +0x18
    public sealed class FRawIndexBuffer { public ushort[] Indices; public int Revision; }
    // FStaticMeshCollisionTriangle, 0x10 bytes: three words, a compact index at +8
    public struct FStaticMeshCollisionTriangle { public ushort Word00, Word02, Word04; public int Index08; }
    // FStaticMeshCollisionNode, 0x14 bytes: four words, a CBox (six shorts) at +8
    public struct FStaticMeshCollisionNode { public ushort Word00, Word02, Word04, Word06; public short[] Box; }
    // TLazyArray<FStaticMeshTriangle> (element 0x104): loaded lazily; the archive keeps where its data starts and ends
    public struct FLazyArrayRef { public int DataPos, EndPos; }
    // FStaticMeshLightInfo, 0x14 bytes: an object +0, a byte array +4, an int +0x10
    public sealed class FStaticMeshLightInfo { public int Object00; public byte[] Bytes04; public int Int10; }

    public sealed class UE2StaticMesh
    {
        public FBox BoundingBox;                          // +0x2c (UPrimitive's, read again after the sections)
        public FSphere BoundingSphere;                    // +0x48
        public FStaticMeshSection[] Sections;             // +0x58
        public FStaticMeshVertex[] Vertices;              // +0x6c (the vertex stream's)
        public int VertexStreamRevision;                  // +0x80 (FStaticMeshVertexStream::GetRevision)
        public FRawColorStream ColorStream, AlphaStream;  // +0x84, +0xa4 (the first and the second FRawColorStream)
        public FStaticMeshUVStream[] UVStreams;           // +0xc4
        public FRawIndexBuffer IndexBuffer, WireframeIndexBuffer; // +0xd0, +0xec (the first and the second FRawIndexBuffer)
        public int Object138;                             // +0x138
        public FStaticMeshCollisionTriangle[] CollisionTriangles; // +0x114
        public FStaticMeshCollisionNode[] CollisionNodes; // +0x120
        public float Float12C, Float130, Float134;        // +0x12c..+0x134
        public FLazyArrayRef Triangles;                   // +0x150
        public int InternalVersion;                       // +0x168
        public int Object17C;                             // +0x17c
        public uint Dword16C;                             // +0x16c
    }

    public sealed class UE2StaticMeshInstance
    {
        public FStaticMeshLightInfo[] LightInfos;         // +0x2c
        public FRawColorStream ColorStream;               // +0x38
    }

    public static class UE2StaticMeshReader
    {
        // Shipped versions: 129, and 128 (HP3_Particles_SM.usx). Every version test in the bodies below compares with
        // 0x7e or less, so both take the same branches.
        const int MinVer = 0x7e, MaxVer = 129;

        // The native body of a StaticMesh export whose tags end at `pos` (absolute in the package bytes).
        // Original: Engine.dll ?Serialize@UStaticMesh@@UAEXAAVFArchive@@@Z [HP3 0x1050cf30]
        public static UE2StaticMesh ReadStaticMesh(RawReader r, int ver)
        {
            RequireVer(ver);
            var m = new UE2StaticMesh();
            ReadPrimitive(r, m);                          // Ver >= 0x55: UPrimitive::Serialize
            m.Sections = Array(r, ReadSection);           // [HP3 0x1050cd80]
            m.BoundingBox = ReadBox(r);
            m.Vertices = Array(r, ReadVertex);            // [HP3 0x10367890]
            m.VertexStreamRevision = r.Int32();
            m.ColorStream = ReadColorStream(r);
            m.AlphaStream = ReadColorStream(r);
            m.UVStreams = Array(r, ReadUVStream);         // [HP3 0x103a7680]
            m.IndexBuffer = ReadIndexBuffer(r);
            m.WireframeIndexBuffer = ReadIndexBuffer(r);
            m.Object138 = r.CompactIndex();
            m.CollisionTriangles = Array(r, ReadCollisionTriangle);   // Ver >= 0x7e [HP3 0x1050a870]
            m.CollisionNodes = Array(r, ReadCollisionNode);           // [HP3 0x1050aa50]
            m.Float12C = r.Single(); m.Float130 = r.Single(); m.Float134 = r.Single();
            m.Triangles = ReadLazyArray(r);               // Ver >= 0x61, under GLazyLoad = 1
            m.InternalVersion = r.Int32();                // Ver >= 0x51
            m.Object17C = r.CompactIndex();               // Ver > 99
            m.Dword16C = r.UInt32();                      // Ver > 0x77
            return m;
        }

        // Original: Engine.dll ?Serialize@UStaticMeshInstance@@UAEXAAVFArchive@@@Z [HP3 0x1050cc60]
        public static UE2StaticMeshInstance ReadStaticMeshInstance(RawReader r, int ver)
        {
            RequireVer(ver);
            var s = new UE2StaticMeshInstance();
            s.ColorStream = ReadColorStream(r);           // Ver >= 0x70
            s.LightInfos = Array(r, ReadLightInfo);       // Ver >= 0x6e [HP3 0x1050b850]
            return s;
        }

        // Original: Engine.dll ?Serialize@UConvexVolume@@UAEXAAVFArchive@@@Z [HP3 thunk 0x1030d161, body 0x10404630]: UPrimitive::Serialize,
        // Faces (+0x58) [FUN_104043a0: per face 4 floats (the plane), then its vertices FUN_1035e130 (compact count, 3 floats
        // each)], Edges (+0x64) [FUN_10404130: 4 ints each], BoundingBox (+0x70) [FUN_10404040]. No version test.
        public static UE2ConvexVolume ReadConvexVolume(RawReader r, int ver)
        {
            RequireVer(ver);
            var m = new UE2StaticMesh();
            ReadPrimitive(r, m);
            var faces = Array(r, x => (P: new FPlane { X = x.Single(), Y = x.Single(), Z = x.Single(), W = x.Single() }, V: Array(x, ReadVector)));
            return new UE2ConvexVolume
            {
                PrimitiveBox = m.BoundingBox,
                PrimitiveSphere = m.BoundingSphere,
                FacePlanes = System.Array.ConvertAll(faces, f => f.P),
                FaceVertices = System.Array.ConvertAll(faces, f => f.V),
                Edges = Array(r, x => (x.Int32(), x.Int32(), x.Int32(), x.Int32())),
                BoundingBox = ReadBox(r),
            };
        }

        // The bodies above are ported for the shipped versions only; their branches for older packages are not.
        static void RequireVer(int ver)
        {
            if (ver < MinVer || ver > MaxVer) throw new NotSupportedException($"UE2 static mesh reader: package version {ver}, only {MinVer}..{MaxVer} is ported");
        }

        // Original: Engine.dll ?Serialize@UPrimitive@@UAEXAAVFArchive@@@Z [HP3 0x1048c6c0]
        static void ReadPrimitive(RawReader r, UE2StaticMesh m)
        {
            m.BoundingBox = ReadBox(r);
            m.BoundingSphere = ReadSphere(r);
        }

        // Original: not exported: FUN_10404040 [HP3 0x10404040] (FBox operator<<; UPrimitive::Serialize's first callee)
        internal static FBox ReadBox(RawReader r)
            => new FBox { Min = ReadVector(r), Max = ReadVector(r), IsValid = r.Byte() };

        // Original: not exported: FUN_10449180 [HP3 0x10449180] (FSphere operator<<, Ver > 0x3d: four floats)
        internal static FSphere ReadSphere(RawReader r)
            => new FSphere { X = r.Single(), Y = r.Single(), Z = r.Single(), W = r.Single() };

        internal static UEVector ReadVector(RawReader r) => new UEVector(r.Single(), r.Single(), r.Single());

        // TArray operator<< loading: a compact count, then each element (the per-type bodies named at the callers).
        internal static T[] Array<T>(RawReader r, Func<RawReader, T> elem)
        {
            int n = r.CompactIndex();
            if (n < 0) throw new System.IO.InvalidDataException($"negative array count {n}");
            var a = new T[n];
            for (int i = 0; i < n; i++) a[i] = elem(r);
            return a;
        }

        // Original: Engine.dll ??6@YAAAVFArchive@@AAV0@AAVFStaticMeshSection@@@Z [HP3 0x103a9210]
        static FStaticMeshSection ReadSection(RawReader r)
            => new FStaticMeshSection { Int04 = r.Int32(), Word08 = r.UInt16(), Word0A = r.UInt16(), Word0C = r.UInt16(), Word0E = r.UInt16(), Word10 = r.UInt16() };

        // Original: Engine.dll ??6@YAAAVFArchive@@AAV0@AAUFStaticMeshVertex@@@Z [HP3 0x1033d5d0]
        static FStaticMeshVertex ReadVertex(RawReader r)
            => new FStaticMeshVertex { Position = ReadVector(r), Normal = ReadVector(r) };

        // Original: Engine.dll ??6@YAAAVFArchive@@AAV0@AAVFRawColorStream@@@Z [HP3 0x104b8ad0]
        // Original: not exported: FUN_104b7320 [HP3 0x104b7320] (its TArray<FColor>: bytes into +2, +1, +0, +3)
        static FRawColorStream ReadColorStream(RawReader r)
        {
            return new FRawColorStream { Colors = Array(r, ReadColor), Revision = r.Int32() };
        }

        internal static uint ReadColor(RawReader r)
        {
            byte a2 = r.Byte(), a1 = r.Byte(), a0 = r.Byte(), a3 = r.Byte();
            return (uint)(a0 | a1 << 8 | a2 << 16 | a3 << 24);
        }

        // Original: Engine.dll ??6@YAAAVFArchive@@AAV0@AAVFStaticMeshUVStream@@@Z [HP3 0x10374fa0]
        static FStaticMeshUVStream ReadUVStream(RawReader r)
            => new FStaticMeshUVStream { UVs = Array(r, rr => new FStaticMeshUV { U = rr.Single(), V = rr.Single() }), Int14 = r.Int32(), Revision = r.Int32() };

        // Original: Engine.dll ??6@YAAAVFArchive@@AAV0@AAVFRawIndexBuffer@@@Z [HP3 0x104b71a0]
        internal static FRawIndexBuffer ReadIndexBuffer(RawReader r)
            => new FRawIndexBuffer { Indices = Array(r, rr => rr.UInt16()), Revision = r.Int32() };

        // Original: Engine.dll ??6@YAAAVFArchive@@AAV0@AAUFStaticMeshCollisionTriangle@@@Z [HP3 0x1033d9f0]
        static FStaticMeshCollisionTriangle ReadCollisionTriangle(RawReader r)
            => new FStaticMeshCollisionTriangle { Word00 = r.UInt16(), Word02 = r.UInt16(), Word04 = r.UInt16(), Index08 = r.CompactIndex() };

        // Original: Engine.dll ??6@YAAAVFArchive@@AAV0@AAUFStaticMeshCollisionNode@@@Z [HP3 0x1033da80]
        // Original: Core.dll ??6@YAAAVFArchive@@AAV0@AAVCBox@@@Z [HP3 0x101062b0]
        static FStaticMeshCollisionNode ReadCollisionNode(RawReader r)
        {
            var n = new FStaticMeshCollisionNode { Word00 = r.UInt16(), Word02 = r.UInt16(), Word04 = r.UInt16(), Word06 = r.UInt16(), Box = new short[6] };
            for (int k = 0; k < 6; k++) n.Box[k] = r.Int16();
            return n;
        }

        // TLazyArray operator<< loading, Ver > 0x3d, GUglyHackFlags bit 8 clear: the end position, AttachLazyLoader
        // (the data starts here), Seek to the end. The elements are not read at load.
        // Original: not exported: FUN_1050b4d0 [HP3 0x1050b4d0] (UStaticMesh::Serialize's callee at 0x1050d2d9)
        static FLazyArrayRef ReadLazyArray(RawReader r)
        {
            int end = r.Int32();
            var a = new FLazyArrayRef { DataPos = r.Position, EndPos = end };
            r.Position = end;
            return a;
        }

        // Original: Engine.dll ??6@YAAAVFArchive@@AAV0@AAVFStaticMeshLightInfo@@@Z [HP3 0x1035dc20]
        // Original: not exported: FUN_1034c1f0 [HP3 0x1034c1f0] (TArray<BYTE> operator<<: count, then the bytes in bulk)
        static FStaticMeshLightInfo ReadLightInfo(RawReader r)
        {
            return new FStaticMeshLightInfo { Object00 = r.CompactIndex(), Bytes04 = ReadBytes(r), Int10 = r.Int32() };
        }

        // Original: not exported: FUN_1034c1f0 [HP3 0x1034c1f0] (TArray<BYTE> operator<<; see ReadLightInfo)
        internal static byte[] ReadBytes(RawReader r)
        {
            int n = r.CompactIndex();
            if (n < 0) throw new System.IO.InvalidDataException($"negative byte array count {n}");
            var b = new byte[n];
            for (int i = 0; i < n; i++) b[i] = r.Byte();
            return b;
        }
    }
}
