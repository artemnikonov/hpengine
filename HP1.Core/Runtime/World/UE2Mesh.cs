// HP3 (UE2, package 129) native data of ULodMesh, USkeletalMesh and UVertMesh: what the class's Serialize body reads
// after the object's tags (none of the three has a script class: the tags are UObject's). Ported from the HP3 Engine.dll
// bodies named above each reader; offsets noted (+0x..). No symbol names the members, so they are called by their
// offset; the struct names that exist are the ones exported symbols carry (FRawIndexBuffer, FSkinVertexStream, FBox).
// Object references are the package's raw compact index.
// LAZY ARRAYS: the bodies read their TLazyArray members with GLazyLoad = 1, so the original attaches a lazy loader and
// seeks past the data; the loader later runs the same TArray operator<< on the same bytes. The port reads the elements
// at load (ReadLazy). The judge sets GUglyHackFlags bit 8, which makes the real body read them at once with the real
// element bodies.
// Judge: tools/hp3/assets_judge.py (the real bodies under unicorn over every shipped object).
using System;
using HP1.UEScript;

namespace HP1.Core
{
    public struct FLodMeshItemAC { public ushort Word00, Word02, Word04, Word06; }          // 8 bytes
    public struct FLodMeshItemC4 { public ushort Word00; public float Float04, Float08; }   // 0xc bytes
    public struct FLodMeshItemD0 { public uint Dword00; public int Int04; }                 // 8 bytes

    // The struct at ULodMesh +0xf8 (0x38 bytes), in the order the body reads it
    public sealed class FLodMeshBlockF8
    {
        public int Object00;
        public float Float1C, Float20, Float24;
        public int Int10, Int14, Int18;
        public float Float04, Float08, Float0C;
        public byte Byte2A, Byte29, Byte28, Byte2B;
        public int Int2C, Int30, Int34;
    }

    public class UE2LodMesh
    {
        public FBox BoundingBox;                     // +0x2c (UPrimitive)
        public FSphere BoundingSphere;               // +0x48
        public int Int5C;                            // +0x5c: the mesh format version the body branches on
        public int Int60;                            // +0x60
        public uint[] Dwords64;                      // +0x64
        public int[] Objects70;                      // +0x70 (objects)
        public float Float7C, Float80, Float84, Float88, Float8C, Float90;   // +0x7c..+0x90
        public int Int94, Int98, Int9C;              // +0x94..+0x9c
        public ushort[] WordsA0;                     // +0xa0
        public FLodMeshItemAC[] ItemsAC;             // +0xac
        public ushort[] WordsB8;                     // +0xb8
        public FLodMeshItemC4[] ItemsC4;             // +0xc4
        public FLodMeshItemD0[] ItemsD0;             // +0xd0
        public float FloatDC, FloatF0, FloatE0;      // +0xdc, +0xf0, +0xe0 (read in this order)
        public int IntE4;                            // +0xe4
        public float FloatE8, FloatEC;               // +0xe8, +0xec
        public int IntF4;                            // +0xf4 (Int5C > 2)
        public FLodMeshBlockF8 BlockF8;              // +0xf8 (Int5C > 2)
        public float Float130;                       // +0x130 (Int5C > 3)
    }

    // A bone of the array at USkeletalMesh +0x1e0, 0x40 bytes
    public struct FSkelBone
    {
        public UEName Name00; public uint Dword04;
        public float Float08, Float0C, Float10, Float14, Float18, Float1C, Float20, Float24;
        public float Float28;                        // the body reads two floats into +0x28: the second stays
        public float Float30;
        public int Int38, Int34;                     // read in this order
    }
    public sealed class FSkelItem208 { public ushort[] Words00; public int Int0C; }             // 0x10 bytes
    public struct FSkelItem214 { public ushort Word00, Word02; }                                // 4 bytes
    public struct FSkelCoords { public UEVector V0, V1, V2, V3; }                               // 0x30 bytes, twelve floats
    public struct FSkelLodItem0C { public float Float00, Float04, Float08; public uint Dword0C; }   // 0x10 bytes
    public struct FSkelLodSection { public ushort Word00, Word02, Word04, Word06, Word08, Word0C, Word0E, Word10, Word12; }   // 0x14 bytes
    public struct FAnimMeshVertex { public float F00, F04, F08, F0C, F10, F14, F18, F1C; }      // 0x20 bytes, eight floats
    // FSkinVertexStream: three ints +0x18..+0x20, the vertices +0x24
    public sealed class FSkinVertexStream { public int Int18, Int1C, Int20; public FAnimMeshVertex[] Vertices; }
    public struct FSkelItemA8 { public float Float00; public ushort Word04, Word06; }           // 8 bytes
    public struct FSkelFace { public ushort Word00, Word02, Word04; public byte Byte06, Byte07; public uint Dword08; }   // 0xc bytes

    // An element of the array at USkeletalMesh +0x1f0, 0x120 bytes
    public sealed class FSkelLodModel
    {
        public uint[] Dwords00;                      // +0
        public FSkelLodItem0C[] Items0C;             // +0xc
        public int Int18;                            // +0x18
        [NonSerialized] public int SkinFloats;                       // NOT ORIGINAL, allocation only: the floats UE2SkeletalSkin.Skin last wrote for this LOD (0: not skinned yet)
        public FSkelLodSection[] Sections1C, Sections28;   // +0x1c, +0x28
        public FRawIndexBuffer IndexBuffer34, IndexBuffer50;   // +0x34, +0x50
        public FSkinVertexStream VertexStream6C;     // +0x6c
        public FSkelItemA8[] LazyA8;                 // +0xa8 (TLazyArray)
        public FLodMeshItemC4[] LazyC0;              // +0xc0 (TLazyArray)
        public FLodMeshItemAC[] LazyD8;              // +0xd8 (TLazyArray)
        public UEVector[] LazyF0;                    // +0xf0 (TLazyArray)
        public float Float108, Float10C;             // +0x108, +0x10c
        public int Int110, Int114, Int118, Int11C;   // +0x110..+0x11c
    }
    public struct FSkelItem314 { public UEName Name00; public float Float04, Float08, Float0C, Float10; }   // 0x14 bytes
    public struct FSkelItem320 { public UEName Name00; public float Float04, Float08, Float0C, Float10, Float14, Float18; }   // 0x1c bytes

    public sealed class UE2SkeletalMesh : UE2LodMesh
    {
        public UEVector[] Vectors1FC;                // +0x1fc
        public FSkelBone[] Bones1E0;                 // +0x1e0
        public int Object220;                        // +0x220 (object)
        public int Int1EC;                           // +0x1ec
        public FSkelItem208[] Items208;              // +0x208
        public FSkelItem214[] Items214;              // +0x214
        public UEName[] Names2F0, Names2FC;          // +0x2f0, +0x2fc
        public FSkelCoords[] Coords308;              // +0x308
        public FSkelLodModel[] LodModels1F0;         // +0x1f0
        public int Object224;                        // +0x224 (object)
        public UEVector[] Lazy138;                   // +0x138 (TLazyArray)
        public FLodMeshItemC4[] Lazy168;             // +0x168 (TLazyArray)
        public FSkelFace[] Lazy180;                  // +0x180 (TLazyArray)
        public FSkelItemA8[] Lazy198;                // +0x198 (TLazyArray)
        public ushort[] Lazy1B0, Lazy1C8;            // +0x1b0, +0x1c8 (TLazyArray)
        public uint Dword134;                        // +0x134 (Ver > 0x77)
        public int Object338;                        // +0x338 (Ver > 0x7b, object)
        public FSkelItem314[] Items314;              // +0x314 (Ver > 0x7b)
        public FSkelItem320[] Items320;              // +0x320 (Ver > 0x7b)
        public int[] Objects32C;                     // +0x32c (Ver > 0x7c, objects)
        [NonSerialized] public HP1.UEScript.Render.FCoords[] RefPoseInverse2D8;   // +0x2d8: not serialized, built by the first GetFrame (UE2SkeletalSkin.RefPoseInverse)
    }

    // An animation sequence of UVertMesh +0x15c (and of UMeshAnimation +0x48), 0x2c bytes
    // Obj: a notify AActor::execAddNotify made at run time (Object08 is then -1); package notifies keep the index only.
    // [NonSerialized]: run-time state, not package data (the --hp3-assets dump skips it).
    public struct FMeshAnimNotify { public float Float00; public UEName Name04; public int Object08; [NonSerialized] public object Obj; }   // 0xc bytes
    public sealed class FMeshAnimSeq
    {
        public float Float28;                        // +0x28 (Ver >= 0x73), read first
        public UEName Name00;                        // +0
        public UEName[] Names04;                     // +4
        public int Int10, Int14;                     // +0x10, +0x14
        public FMeshAnimNotify[] Notifys1C;          // +0x1c
        public float Float18;                        // +0x18
    }

    public sealed class UE2VertMesh : UE2LodMesh
    {
        public FAnimMeshVertex[] Vertices194;        // +0x194
        public int Int1A8;                           // +0x1a8
        public uint[] Dwords138;                     // +0x138
        public float[] Floats150;                    // +0x150
        public FMeshAnimSeq[] AnimSeqs15C;           // +0x15c
        public uint[] Dwords144;                     // +0x144
        public int Int180, Int184;                   // +0x180, +0x184
        public FBox[] Boxes168;                      // +0x168
        public FSphere[] Spheres174;                 // +0x174
        [NonSerialized] public System.Collections.Generic.List<FVertMeshSection> Sections1D8;   // +0x1d8: not serialized, built by RenderPreProcess
    }

    public static class UE2MeshReader
    {
        // Every package-version test in these bodies compares with 0x7d or less; the branches for an archive that is not
        // persistent (a package is) and for a mesh format version below 2 are not ported.
        const int MinVer = 0x7d, MaxVer = 129;

        // Original: Engine.dll ?Serialize@USkeletalMesh@@UAEXAAVFArchive@@@Z [HP3 0x104fa080]
        public static UE2SkeletalMesh ReadSkeletalMesh(RawReader r, int ver)
        {
            RequireVer(ver);
            var m = new UE2SkeletalMesh();
            ReadLodMesh(r, m);
            m.Vectors1FC = A(r, UE2StaticMeshReader.ReadVector);              // [HP3 0x1035e130]
            m.Bones1E0 = A(r, ReadBone);                                      // [HP3 0x104ebda0]
            m.Object220 = r.CompactIndex();
            m.Int1EC = r.Int32();
            m.Items208 = A(r, rr => new FSkelItem208 { Words00 = A(rr, x => x.UInt16()), Int0C = rr.Int32() });   // [HP3 0x104f51c0]
            m.Items214 = A(r, rr => new FSkelItem214 { Word00 = rr.UInt16(), Word02 = rr.UInt16() });             // [HP3 0x104ebfc0]
            m.Names2F0 = A(r, ReadName);                                      // [HP3 0x104463c0]
            m.Names2FC = A(r, ReadName);
            m.Coords308 = A(r, ReadCoords);                                   // [HP3 0x104eb540]
            m.LodModels1F0 = A(r, ReadLodModel);                              // [HP3 0x104f9930]
            m.Object224 = r.CompactIndex();
            m.Lazy138 = ReadLazy(r, UE2StaticMeshReader.ReadVector);          // [HP3 0x104ed260]
            m.Lazy168 = ReadLazy(r, ReadItemC4);                              // [HP3 0x104f59a0]
            m.Lazy180 = ReadLazy(r, ReadFace);                                // [HP3 0x104f4f60]
            m.Lazy198 = ReadLazy(r, ReadItemA8);                              // [HP3 0x104f5750]
            m.Lazy1B0 = ReadLazy(r, rr => rr.UInt16());                       // [HP3 0x104ebb50]
            m.Lazy1C8 = ReadLazy(r, rr => rr.UInt16());
            m.Dword134 = r.UInt32();                                          // Ver > 0x77
            m.Object338 = r.CompactIndex();                                   // Ver > 0x7b
            m.Items314 = A(r, rr => new FSkelItem314 { Name00 = ReadName(rr), Float04 = rr.Single(), Float08 = rr.Single(), Float0C = rr.Single(), Float10 = rr.Single() });   // [HP3 0x104ec2a0]
            m.Items320 = A(r, rr => new FSkelItem320
            {
                Name00 = ReadName(rr),
                Float04 = rr.Single(),
                Float08 = rr.Single(),
                Float0C = rr.Single(),
                Float10 = rr.Single(),
                Float14 = rr.Single(),
                Float18 = rr.Single()
            });   // [HP3 0x104ec4c0, element 0x104e3890]
            m.Objects32C = A(r, rr => rr.CompactIndex());                     // Ver > 0x7c [HP3 0x104ec640]
            return m;
        }

        // Original: Engine.dll ?Serialize@UVertMesh@@UAEXAAVFArchive@@@Z [HP3 0x1054c570]
        public static UE2VertMesh ReadVertMesh(RawReader r, int ver)
        {
            RequireVer(ver);
            var m = new UE2VertMesh();
            ReadLodMesh(r, m);
            m.Vertices194 = A(r, ReadAnimMeshVertex);                         // [HP3 0x103640e0]
            m.Int1A8 = r.Int32();
            m.Dwords138 = A(r, rr => rr.UInt32());                            // [HP3 0x10440d30]
            m.Floats150 = A(r, rr => rr.Single());                            // [HP3 0x103eac40]
            m.AnimSeqs15C = A(r, rr => ReadAnimSeq(rr));                      // [HP3 0x104f95e0]
            m.Dwords144 = A(r, rr => rr.UInt32());                            // [HP3 0x103772f0]
            m.Int180 = r.Int32(); m.Int184 = r.Int32();
            m.Boxes168 = A(r, UE2StaticMeshReader.ReadBox);                   // [HP3 0x1044aa20]
            m.Spheres174 = A(r, UE2StaticMeshReader.ReadSphere);              // [HP3 0x1054ace0], Ver > 0x3d: four floats
            return m;
        }

        // Original: Engine.dll ?Serialize@ULodMesh@@UAEXAAVFArchive@@@Z [HP3 0x10441230]
        // Original: Engine.dll ?Serialize@UMesh@@UAEXAAVFArchive@@@Z [HP3 0x10446120] (a persistent archive: UPrimitive's only)
        // Original: Engine.dll ?Serialize@UPrimitive@@UAEXAAVFArchive@@@Z [HP3 0x1048c6c0]
        static void ReadLodMesh(RawReader r, UE2LodMesh m)
        {
            m.BoundingBox = UE2StaticMeshReader.ReadBox(r);
            m.BoundingSphere = UE2StaticMeshReader.ReadSphere(r);
            m.Int5C = r.Int32();
            if (m.Int5C < 2) throw new NotSupportedException($"UE2 mesh reader: mesh format version {m.Int5C} (below 2) is not ported");
            m.Int60 = r.Int32();
            m.Dwords64 = A(r, rr => rr.UInt32());                             // [HP3 0x10440d30]
            m.Objects70 = A(r, rr => rr.CompactIndex());                      // [HP3 0x10440bf0]
            m.Float7C = r.Single(); m.Float80 = r.Single(); m.Float84 = r.Single();
            m.Float88 = r.Single(); m.Float8C = r.Single(); m.Float90 = r.Single();
            m.Int94 = r.Int32(); m.Int98 = r.Int32(); m.Int9C = r.Int32();
            m.WordsA0 = A(r, rr => rr.UInt16());                              // [HP3 0x1034be60]
            m.ItemsAC = A(r, ReadItemAC);                                     // [HP3 0x10376e80]
            m.WordsB8 = A(r, rr => rr.UInt16());
            m.ItemsC4 = A(r, ReadItemC4);                                     // [HP3 0x10376bf0]
            m.ItemsD0 = A(r, rr => new FLodMeshItemD0 { Dword00 = rr.UInt32(), Int04 = rr.Int32() });   // [HP3 0x10440e90]
            m.FloatDC = r.Single(); m.FloatF0 = r.Single(); m.FloatE0 = r.Single();
            m.IntE4 = r.Int32();
            m.FloatE8 = r.Single(); m.FloatEC = r.Single();
            if (m.Int5C > 2)
            {
                m.IntF4 = r.Int32();
                m.BlockF8 = ReadBlockF8(r);
            }
            else m.BlockF8 = new FLodMeshBlockF8();
            if (m.Int5C > 3) m.Float130 = r.Single();
        }

        // Original: not exported: FUN_104409e0 [HP3 0x104409e0] (ULodMesh::Serialize's callee for +0xf8)
        static FLodMeshBlockF8 ReadBlockF8(RawReader r) => new FLodMeshBlockF8
        {
            Object00 = r.CompactIndex(),
            Float1C = r.Single(),
            Float20 = r.Single(),
            Float24 = r.Single(),
            Int10 = r.Int32(),
            Int14 = r.Int32(),
            Int18 = r.Int32(),
            Float04 = r.Single(),
            Float08 = r.Single(),
            Float0C = r.Single(),
            Byte2A = r.Byte(),
            Byte29 = r.Byte(),
            Byte28 = r.Byte(),
            Byte2B = r.Byte(),
            Int2C = r.Int32(),
            Int30 = r.Int32(),
            Int34 = r.Int32(),
        };

        // Original: not exported: FUN_10376fc0 [HP3 0x10376fc0] (element of FUN_10376e80: four words)
        static FLodMeshItemAC ReadItemAC(RawReader r) => new FLodMeshItemAC { Word00 = r.UInt16(), Word02 = r.UInt16(), Word04 = r.UInt16(), Word06 = r.UInt16() };

        // Original: not exported: FUN_10376d50 [HP3 0x10376d50] (element of FUN_10376bf0: a word, two floats)
        static FLodMeshItemC4 ReadItemC4(RawReader r) => new FLodMeshItemC4 { Word00 = r.UInt16(), Float04 = r.Single(), Float08 = r.Single() };

        // Original: not exported: FUN_104e34c0 [HP3 0x104e34c0] (the bone's floats at +8: the ninth and the tenth float both
        // go to +0x28, so the ninth is lost; then +0x30)
        static FSkelBone ReadBone(RawReader r)
        {
            var b = new FSkelBone { Name00 = ReadName(r), Dword04 = r.UInt32() };
            b.Float08 = r.Single(); b.Float0C = r.Single(); b.Float10 = r.Single(); b.Float14 = r.Single();
            b.Float18 = r.Single(); b.Float1C = r.Single(); b.Float20 = r.Single(); b.Float24 = r.Single();
            r.Single();
            b.Float28 = r.Single();
            b.Float30 = r.Single();
            b.Int38 = r.Int32(); b.Int34 = r.Int32();
            return b;
        }

        // Original: not exported: FUN_104e2080 [HP3 0x104e2080] (twelve floats in memory order)
        static FSkelCoords ReadCoords(RawReader r) => new FSkelCoords
        {
            V0 = UE2StaticMeshReader.ReadVector(r),
            V1 = UE2StaticMeshReader.ReadVector(r),
            V2 = UE2StaticMeshReader.ReadVector(r),
            V3 = UE2StaticMeshReader.ReadVector(r),
        };

        // Original: not exported: FUN_104f94a0 [HP3 0x104f94a0] (element of FUN_104f9930)
        // Original: not exported: FUN_104ecf00 [HP3 0x104ecf00], FUN_104ed100 / FUN_104e31b0 [HP3 0x104ed100, 0x104e31b0]
        // Original: Engine.dll ??6@YAAAVFArchive@@AAV0@AAVFSkinVertexStream@@@Z [HP3 0x10373340]
        static FSkelLodModel ReadLodModel(RawReader r)
        {
            var l = new FSkelLodModel();
            l.Dwords00 = A(r, rr => rr.UInt32());                             // [HP3 0x104b68c0]
            l.Items0C = A(r, rr => new FSkelLodItem0C { Float00 = rr.Single(), Float04 = rr.Single(), Float08 = rr.Single(), Dword0C = rr.UInt32() });
            l.Int18 = r.Int32();
            l.Sections1C = A(r, ReadLodSection);
            l.Sections28 = A(r, ReadLodSection);
            l.IndexBuffer34 = UE2StaticMeshReader.ReadIndexBuffer(r);
            l.IndexBuffer50 = UE2StaticMeshReader.ReadIndexBuffer(r);
            l.VertexStream6C = new FSkinVertexStream { Int18 = r.Int32(), Int1C = r.Int32(), Int20 = r.Int32(), Vertices = A(r, ReadAnimMeshVertex) };
            l.LazyA8 = ReadLazy(r, ReadItemA8);                               // [HP3 0x104f5750]
            l.LazyC0 = ReadLazy(r, ReadItemC4);                               // [HP3 0x104f59a0]
            l.LazyD8 = ReadLazy(r, ReadItemAC);                               // [HP3 0x104f5c00]
            l.LazyF0 = ReadLazy(r, UE2StaticMeshReader.ReadVector);           // [HP3 0x104ed260]
            l.Float108 = r.Single(); l.Float10C = r.Single();
            l.Int110 = r.Int32(); l.Int114 = r.Int32(); l.Int118 = r.Int32(); l.Int11C = r.Int32();
            return l;
        }

        static FSkelLodSection ReadLodSection(RawReader r) => new FSkelLodSection
        {
            Word00 = r.UInt16(),
            Word02 = r.UInt16(),
            Word04 = r.UInt16(),
            Word06 = r.UInt16(),
            Word08 = r.UInt16(),
            Word0C = r.UInt16(),
            Word0E = r.UInt16(),
            Word10 = r.UInt16(),
            Word12 = r.UInt16(),
        };

        // Original: not exported: FUN_10339fa0 [HP3 0x10339fa0] (element of FUN_103640e0: eight floats)
        static FAnimMeshVertex ReadAnimMeshVertex(RawReader r) => new FAnimMeshVertex
        {
            F00 = r.Single(),
            F04 = r.Single(),
            F08 = r.Single(),
            F0C = r.Single(),
            F10 = r.Single(),
            F14 = r.Single(),
            F18 = r.Single(),
            F1C = r.Single(),
        };

        // Original: not exported: FUN_10376960 [HP3 0x10376960] (a float, two words)
        static FSkelItemA8 ReadItemA8(RawReader r) => new FSkelItemA8 { Float00 = r.Single(), Word04 = r.UInt16(), Word06 = r.UInt16() };

        // Original: not exported: FUN_10377690 [HP3 0x10377690] (element of FUN_10377530: three words, two bytes, a dword)
        static FSkelFace ReadFace(RawReader r) => new FSkelFace { Word00 = r.UInt16(), Word02 = r.UInt16(), Word04 = r.UInt16(), Byte06 = r.Byte(), Byte07 = r.Byte(), Dword08 = r.UInt32() };

        // Original: not exported: FUN_104468b0 [HP3 0x104468b0] (the sequence), FUN_10446720 / FUN_10446340 [HP3 0x10446720,
        // 0x10446340] (its notifies, Ver >= 0x70: a float, a name, an object)
        internal static FMeshAnimSeq ReadAnimSeq(RawReader r)
        {
            var s = new FMeshAnimSeq();
            s.Float28 = r.Single();                                           // Ver >= 0x73
            s.Name00 = ReadName(r);
            s.Names04 = A(r, ReadName);
            s.Int10 = r.Int32(); s.Int14 = r.Int32();
            s.Notifys1C = A(r, rr => new FMeshAnimNotify { Float00 = rr.Single(), Name04 = ReadName(rr), Object08 = rr.CompactIndex() });
            s.Float18 = r.Single();
            return s;
        }

        // A TLazyArray loading at Ver > 0x3d: the end position, then (read here at load, see the file header) the array;
        // the body then seeks to the end position. A different end is a format error, loud.
        internal static T[] ReadLazy<T>(RawReader r, Func<RawReader, T> elem)
        {
            int end = r.Int32();
            T[] a = A(r, elem);
            if (r.Position != end) throw new System.IO.InvalidDataException($"lazy array: read to {r.Position}, its end is {end}");
            return a;
        }

        // The same for a TLazyArray<BYTE> (a texture's mip): the elements are the bytes themselves, copied at once.
        internal static byte[] ReadLazyBytes(RawReader r)
        {
            int end = r.Int32(), n = r.CompactIndex();
            if (n < 0) throw new System.IO.InvalidDataException($"negative array count {n}");
            byte[] a = r.Bytes(n);
            if (r.Position != end) throw new System.IO.InvalidDataException($"lazy array: read to {r.Position}, its end is {end}");
            return a;
        }

        // The archive's operator<<(FName&): a compact index into the package's name table.
        internal static UEName ReadName(RawReader r)
            => new UEName((r.Names ?? throw new InvalidOperationException("UE2 mesh reader: the reader has no name table"))[r.CompactIndex()]);

        static T[] A<T>(RawReader r, Func<RawReader, T> elem) => UE2StaticMeshReader.Array(r, elem);

        static void RequireVer(int ver)
        {
            if (ver < MinVer || ver > MaxVer) throw new NotSupportedException($"UE2 mesh reader: package version {ver}, only {MinVer}..{MaxVer} is ported");
        }
    }
}
