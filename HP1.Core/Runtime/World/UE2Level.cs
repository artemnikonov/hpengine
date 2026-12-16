// HP3 (UE2, package 129) native data of ULevel: what ULevel::Serialize reads after the object's tags (ULevel has no script
// class: its tags are UObject's). Ported from the HP3 Engine.dll bodies named above each reader; offsets noted (+0x..).
// Names: FURL's members keep the HP1 port's UE1 names (same members in the same serialization order); others by offset.
// Object references are the package's raw compact index. Reach specs are not here: HP3 ships them as ReachSpec objects
// with a script class (their tags, judged by tools/hp3/props_judge.py).
// Judge: tools/hp3/assets_judge.py (the real bodies under unicorn over every shipped Level).
using System;
using System.Collections.Generic;
using HP1.UEScript;

namespace HP1.Core
{
    public sealed class FURL
    {
        public string Protocol, Host, Map, Portal;   // +0x00, +0x0c, +0x1c, +0x34
        public string[] Op;                          // +0x28
        public int Port, Valid;                      // +0x18, +0x40
    }

    public sealed class UE2Level
    {
        public int[] Actors;                         // +0x30 (objects)
        public FURL URL;                             // +0x48
        public int Model;                            // +0x90 (object)
        public int Object0F4;                        // +0xf4 (object)
        public int[] Objects094;                     // +0x94, sixteen objects
        public List<KeyValuePair<string, string>> Map0DC;   // +0xdc, TMap<FString,FString> pairs in file order
    }

    public static class UE2LevelReader
    {
        // Every version test in these bodies compares with 0x62 or less.
        const int MinVer = 0x62, MaxVer = 129;

        // Original: Engine.dll ?Serialize@ULevel@@UAEXAAVFArchive@@@Z [HP3 0x10440320]
        public static UE2Level Read(RawReader r, int ver)
        {
            if (ver < MinVer || ver > MaxVer) throw new NotSupportedException($"UE2 level reader: package version {ver}, only {MinVer}..{MaxVer} is ported");
            var l = new UE2Level();
            ReadLevelBase(r, l);
            l.Model = r.CompactIndex();
            r.Single();                              // read into a local only (the load does not store it) [HP3 0x104403a3]
            l.Object0F4 = r.CompactIndex();
            l.Objects094 = new int[16];
            for (int i = 0; i < 16; i++) l.Objects094[i] = r.CompactIndex();
            l.Map0DC = ReadStringMap(r);             // Ver > 0x3e [HP3 0x1043d980]; then Rehash: no bytes
            return l;                                // then Ar.Preload(Model): no bytes
        }

        // A non-transacting archive: the actor count, a second int the load reads into a local only, the actors; the URL.
        // Original: Engine.dll ?Serialize@ULevelBase@@UAEXAAVFArchive@@@Z [HP3 0x1043e090]
        static void ReadLevelBase(RawReader r, UE2Level l)
        {
            int n = r.Int32();
            r.Int32();
            if (n < 0) throw new System.IO.InvalidDataException($"negative actor count {n}");
            l.Actors = new int[n];
            for (int i = 0; i < n; i++) l.Actors[i] = r.CompactIndex();
            l.URL = ReadURL(r);
        }

        // Original: Engine.dll ??6@YAAAVFArchive@@AAV0@AAVFURL@@@Z [HP3 0x10546900]
        static FURL ReadURL(RawReader r)
        {
            var u = new FURL { Protocol = r.FString(), Host = r.FString(), Map = r.FString(), Portal = r.FString() };
            int n = r.CompactIndex();                // TArray<FString> operator<< [HP3 0x1043d460]
            if (n < 0) throw new System.IO.InvalidDataException($"negative URL option count {n}");
            u.Op = new string[n];
            for (int i = 0; i < n; i++) u.Op[i] = r.FString();
            u.Port = r.Int32(); u.Valid = r.Int32();
            return u;
        }

        // TMap<FString,FString> operator<< loading: a count, then each pair's key and value.
        // Original: not exported: FUN_1043d980 [HP3 0x1043d980] (ULevel::Serialize's callee at 0x104403ea)
        static List<KeyValuePair<string, string>> ReadStringMap(RawReader r)
        {
            int n = r.CompactIndex();
            if (n < 0) throw new System.IO.InvalidDataException($"negative map count {n}");
            var m = new List<KeyValuePair<string, string>>(n);
            for (int i = 0; i < n; i++) { string k = r.FString(); m.Add(new KeyValuePair<string, string>(k, r.FString())); }
            return m;
        }
    }
}
