// HP3 (UE2, package 129) native data of UMeshAnimation: what UMeshAnimation::Serialize reads after the object's tags
// (no script class: the tags are UObject's). Ported from the HP3 Engine.dll bodies named above each reader; offsets
// noted (+0x..). Names: MotionChunk and the FlexTrack classes are the exported symbols' (MotionChunk's constructor,
// the FlexTrack vtables); the members are called by their offset. The second track class has no exported name: it is
// called by its type number.
// Judge: tools/hp3/assets_judge.py (the real bodies under unicorn over every shipped MeshAnimation).
using System;
using HP1.UEScript;

namespace HP1.Core
{
    public struct FAnimRefBone { public UEName Name00; public uint Dword04; public int Int08; }   // 0xc bytes
    public struct FAnimQuat { public float X, Y, Z, W; }                                          // FQuat, four floats in memory order
    // An element of MotionChunk +0x24, 0x28 bytes
    public sealed class FAnalogTrack { public uint Dword00; public FAnimQuat[] Quats04; public UEVector[] Vectors10; public float[] Floats1C; }

    // NOT ACTIVATED: no shipped MotionChunk has Int14 > 2, so no FlexTrack reader below has been run or judged.
    // FlexTrackBase*: the type number the body reads decides the class (FUN_10373de0); 0 or an unknown number is a null
    // pointer, held here as a FlexTrackBase with that Type.
    public class FlexTrackBase { public int Type; }
    public struct FFlexShort3 { public ushort Word00, Word02, Word04; }                           // 6 bytes
    // type 1, 0x1c bytes: six floats +4..+0x18
    public sealed class FlexTrackStatic : FlexTrackBase { public float Float04, Float08, Float0C, Float10, Float14, Float18; }
    // type 2, 0x28 bytes (vtable 0x106576a8, no exported name)
    public sealed class FlexTrackType2 : FlexTrackBase { public UEVector[] Vectors04; public UEVector[] Vectors10; public ushort[] Words1C; }
    // type 3, 0x28 bytes
    public sealed class FlexTrack48 : FlexTrackBase { public FFlexShort3[] Shorts04; public UEVector[] Vectors1C; public ushort[] Words10; }
    // type 4, 0x28 bytes
    public sealed class FlexTrack48RotOnly : FlexTrackBase { public FFlexShort3[] Shorts04; public ushort[] Words10; public float Float1C, Float20, Float24; }

    // MotionChunk, 100 bytes
    public sealed class MotionChunk
    {
        public float Float00, Float04, Float08, Float0C;   // +0..+0xc
        public int Int10;                                  // +0x10
        public int Int14;                                  // +0x14: the chunk format version (flex tracks when above 2)
        public int[] Ints18;                               // +0x18
        public FAnalogTrack[] Tracks24;                    // +0x24
        public uint Dword30;                               // +0x30
        public FAnimQuat[] Quats34;                        // +0x34
        public UEVector[] Vectors40;                       // +0x40
        public float[] Floats4C;                           // +0x4c
        public FlexTrackBase[] FlexTracks58;               // +0x58 (Int14 > 2)
    }

    public sealed class UE2MeshAnimation
    {
        public int Int2C;                                  // +0x2c
        public FAnimRefBone[] RefBones30;                  // +0x30
        public MotionChunk[] Chunks3C;                     // +0x3c
        public FMeshAnimSeq[] AnimSeqs48;                  // +0x48

        // The index of the first sequence named `name` (-1: none), as the linear scans of GetAnimSeq / GetMovement /
        // GetAnimNamed find it: FName equality, exact and case-insensitive, a null name being None. A table per sequence
        // array, built on the first lookup and rebuilt if AnimSeqs48 is replaced; published as one object (no torn pair).
        sealed class NameIndex { public FMeshAnimSeq[] Of; public System.Collections.Generic.Dictionary<string, int> First; }
        NameIndex _names;
        public int IndexOf(UEName name)
        {
            NameIndex x = _names;
            if (x is null || !ReferenceEquals(x.Of, AnimSeqs48))
            {
                var first = new System.Collections.Generic.Dictionary<string, int>(AnimSeqs48.Length, StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < AnimSeqs48.Length; i++) first.TryAdd(AnimSeqs48[i].Name00?.Value ?? "None", i);
                _names = x = new NameIndex { Of = AnimSeqs48, First = first };
            }
            return x.First.TryGetValue(name?.Value ?? "None", out int k) ? k : -1;
        }
    }

    public static class UE2MeshAnimationReader
    {
        const int MinVer = 0x73, MaxVer = 129;             // FMeshAnimSeq tests Ver < 0x73 and < 0x70

        // Original: Engine.dll ?Serialize@UMeshAnimation@@UAEXAAVFArchive@@@Z [HP3 0x104f9f50]
        public static UE2MeshAnimation Read(RawReader r, int ver)
        {
            if (ver < MinVer || ver > MaxVer) throw new NotSupportedException($"UE2 mesh animation reader: package version {ver}, only {MinVer}..{MaxVer} is ported");
            var a = new UE2MeshAnimation { Int2C = r.Int32() };
            a.RefBones30 = A(r, rr => new FAnimRefBone { Name00 = UE2MeshReader.ReadName(rr), Dword04 = rr.UInt32(), Int08 = rr.Int32() });   // [HP3 0x104ec780]
            a.Chunks3C = A(r, ReadChunk);                  // [HP3 0x104f9d10]
            a.AnimSeqs48 = A(r, UE2MeshReader.ReadAnimSeq);   // [HP3 0x104f95e0]
            return a;
        }

        // Original: not exported: FUN_104f9aa0 [HP3 0x104f9aa0] (MotionChunk operator<<: the element body of FUN_104f9d10,
        // which constructs each element with the exported ??0MotionChunk@@QAE@XZ)
        static MotionChunk ReadChunk(RawReader r)
        {
            var c = new MotionChunk { Float00 = r.Single(), Float04 = r.Single(), Float08 = r.Single(), Float0C = r.Single(), Int10 = r.Int32(), Int14 = r.Int32() };
            c.Ints18 = A(r, rr => rr.Int32());             // [HP3 0x1035de40]
            c.Tracks24 = A(r, rr => new FAnalogTrack       // [HP3 0x104f9750]
            { Dword00 = rr.UInt32(), Quats04 = A(rr, ReadQuat), Vectors10 = A(rr, UE2StaticMeshReader.ReadVector), Floats1C = A(rr, x => x.Single()) });
            c.Dword30 = r.UInt32();
            c.Quats34 = A(r, ReadQuat);                    // [HP3 0x104ecd00]
            c.Vectors40 = A(r, UE2StaticMeshReader.ReadVector);
            c.Floats4C = A(r, rr => rr.Single());          // [HP3 0x103eac40]
            c.FlexTracks58 = c.Int14 > 2 ? A(r, ReadFlexTrack) : System.Array.Empty<FlexTrackBase>();   // [HP3 0x104f55f0]
            return c;
        }

        static FAnimQuat ReadQuat(RawReader r) => new FAnimQuat { X = r.Single(), Y = r.Single(), Z = r.Single(), W = r.Single() };

        // Original: not exported: FUN_104f5530 [HP3 0x104f5530] (the type number, the object, its virtual Serialize)
        // Original: not exported: FUN_10373de0 [HP3 0x10373de0] (the class by type number: 1..4, anything else null)
        // Original: Engine.dll FlexTrackStatic vtable +0x14 [HP3 0x1033aca0], element body FUN_1033ac30 [HP3 0x1033ac30]
        // Original: not exported: FUN_103736e0 [HP3 0x103736e0] (type 2, vtable 0x106576a8 +0x14)
        // Original: Engine.dll FlexTrack48 vtable +0x14 [HP3 0x103739a0], FlexTrack48RotOnly vtable +0x14 [HP3 0x10373c40]
        static FlexTrackBase ReadFlexTrack(RawReader r)
        {
            int type = r.Int32();
            switch (type)
            {
                case 1:
                    return new FlexTrackStatic { Type = type, Float04 = r.Single(), Float08 = r.Single(), Float0C = r.Single(), Float10 = r.Single(), Float14 = r.Single(), Float18 = r.Single() };
                case 2:
                    return new FlexTrackType2 { Type = type, Vectors04 = A(r, UE2StaticMeshReader.ReadVector), Vectors10 = A(r, UE2StaticMeshReader.ReadVector), Words1C = A(r, rr => rr.UInt16()) };
                case 3:
                    return new FlexTrack48 { Type = type, Shorts04 = A(r, ReadShort3), Vectors1C = A(r, UE2StaticMeshReader.ReadVector), Words10 = A(r, rr => rr.UInt16()) };
                case 4:
                    return new FlexTrack48RotOnly { Type = type, Shorts04 = A(r, ReadShort3), Words10 = A(r, rr => rr.UInt16()), Float1C = r.Single(), Float20 = r.Single(), Float24 = r.Single() };
                default:
                    return new FlexTrackBase { Type = type };   // no object: nothing more is read
            }
        }

        // Original: not exported: FUN_10364a20 [HP3 0x10364a20] (three words per element)
        static FFlexShort3 ReadShort3(RawReader r) => new FFlexShort3 { Word00 = r.UInt16(), Word02 = r.UInt16(), Word04 = r.UInt16() };

        static T[] A<T>(RawReader r, Func<RawReader, T> elem) => UE2StaticMeshReader.Array(r, elem);
    }
}
