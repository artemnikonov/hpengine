// MultiLineCheck answer reuse (perf, 2026-12-18; port only, no shipped counterpart). On the HP2 hubs ~92 % of the
// MultiLineCheck queries of a tick repeat a query of the previous tick bit for bit (resting Jellybeans' falling sweeps,
// the floor probes of standing walkers) and get the same answer. The answer is a function of: the query (start, end,
// extent bits, checkActors, the level sentinel, the x87 window), the world model (HeadlessBspModel.CollisionVersion),
// the ordered candidate walk of the collision hash over the actor box, and per candidate exactly the fields its
// primitive's LineCheck and the MultiLineCheck filter read. An entry keeps all of these and is reused only when every
// one is unchanged at the moment of the query; the walk and the per-candidate reads are re-done (the same Dense reads
// as the full path), so membership, order and field changes are seen however they happened. MultiLineCheck runs no
// script and draws no random number, so skipping its work changes no order of side effects.
// HP1_MLC_REUSE_VERIFY=1 recomputes every reused answer and throws on any bit of difference.
using System;
using System.Collections.Generic;
using UELib.Core;
using Vector3 = HP1.UEScript.UEVector;

namespace HP1.UEScript
{
    public sealed partial class UELevelRuntime
    {
        static readonly bool MlcReuseVerify = Environment.GetEnvironmentVariable("HP1_MLC_REUSE_VERIFY") == "1";
        public static long MlcReused, MlcComputed, MlcReuseVerified;   // counters (MlcReuseVerified under the verify switch)

        readonly struct MlcKey : IEquatable<MlcKey>
        {
            readonly int _sx, _sy, _sz, _ex, _ey, _ez, _xx, _xy, _xz, _flags;
            readonly UEObject _level;
            public MlcKey(Vector3 s, Vector3 e, Vector3 x, bool checkActors, UEObject level, bool pc24)
            {
                _sx = BitConverter.SingleToInt32Bits(s.x); _sy = BitConverter.SingleToInt32Bits(s.y);
                _sz = BitConverter.SingleToInt32Bits(s.z); _ex = BitConverter.SingleToInt32Bits(e.x);
                _ey = BitConverter.SingleToInt32Bits(e.y); _ez = BitConverter.SingleToInt32Bits(e.z);
                _xx = BitConverter.SingleToInt32Bits(x.x); _xy = BitConverter.SingleToInt32Bits(x.y);
                _xz = BitConverter.SingleToInt32Bits(x.z);
                _flags = (checkActors ? 1 : 0) | (pc24 ? 2 : 0);
                _level = level;
            }
            public bool Equals(MlcKey o) => _sx == o._sx && _sy == o._sy && _sz == o._sz && _ex == o._ex && _ey == o._ey
                && _ez == o._ez && _xx == o._xx && _xy == o._xy && _xz == o._xz && _flags == o._flags
                && ReferenceEquals(_level, o._level);
            public override bool Equals(object obj) => obj is MlcKey k && Equals(k);
            public override int GetHashCode()
            {
                int h = HashCode.Combine(_sx, _sy, _sz, _ex, _ey, _ez);
                return HashCode.Combine(h, _xx, _xy, _xz, _flags);
            }
        }

        // One candidate of the walk as the full path read it.
        struct MlcCand
        {
            public int Handle;
            public UEObject Actor;
            public UClass Class;
            public bool Destroyed, CollideActors;
            public UEPrimitiveKind Prim;
            public Vector3 Loc;
            public float R, W, H;
            public UERotator Rot;
            public int Version;                       // mesh and brush primitives: the bag Version
            public UEObject Main, Post;               // brush: the scale bags and their Versions
            public int MainVersion, PostVersion;
        }

        // An entry: one slot of the preallocated entry array, found by index through the key dictionary.
        struct MlcEntry
        {
            public MlcKey Key;
            public HeadlessBspModel Bsp;
            public int BspVersion;
            public CollisionHashReplica Hash;
            public object MeshHook, BrushHook;   // the frontend's mesh-field and brush-model overrides at fill
            public bool ActorPhase;
            public Vector3 QMin, QMax;
            public int CandOff, CandCount;   // the candidates: _mlcCands.Items[CandOff ..] (CandOff -1: none kept)
            public int HitOff, HitCount;     // the answer: _mlcHits.Items[HitOff ..] (HitOff -1: none kept)
            public int Coincident;
            public int ActorHits;   // ActorLineCheck's hit count (its list before MultiLineCheck's filter)
            public long LastUse;
        }

        // Storage. Everything the cache keeps lives in arrays made once (MlcStoragePrepare, behind the load screen): the entry
        // slots, the key dictionary at its full capacity, and two arenas for the candidates and the hits. They are large-object
        // arrays, so filling the cache after a map load allocates nothing and promotes nothing (the cache's objects and
        // per-entry arrays were ~13-17 MB promoted by the first gen1 collections of play). Storage only: the keys, the
        // validity checks and every reuse decision are unchanged.
        const int MlcCacheCap = 8192, MlcCacheKeep = 4096;
        const int MlcCandArena0 = 1 << 17, MlcHitArena0 = 1 << 14;   // initial slots; an arena doubles when compaction is not enough
        Dictionary<MlcKey, int> _mlcCache;
        MlcEntry[] _mlcEnt;
        int[] _mlcFree;
        int _mlcFreeCount;
        List<MlcKey> _mlcDrop;
        MlcArena<MlcCand> _mlcCands;
        MlcArena<MoveHit> _mlcHits;
        long _mlcUse;
        int _mlcRecording = -1;   // the entry ActorLineCheck records its candidates into (-1: none)
        MlcCand[] _mlcCandScratch = new MlcCand[64];   // a fill records here; the entry keeps a copy in the arena
        int _mlcCandScratchCount;

        // A bump arena of blocks, one per entry. A block is live while its owner's offset still names it; when the arena is
        // full the live blocks slide down in order (offsets rewritten), and the arena doubles if that frees too little.
        sealed class MlcArena<T> where T : struct
        {
            public T[] Items;
            int[] _owner, _len;   // per block start: the owning entry and the block length
            public int Top;
            public MlcArena(int n) { Items = new T[n]; _owner = new int[n]; _len = new int[n]; }

            public int Alloc(int n, int owner, MlcEntry[] ents, bool hits)
            {
                if (Top + n > Items.Length)
                {
                    Compact(ents, hits);
                    if (Top + n > Items.Length || Top > Items.Length / 4 * 3)
                    {
                        int size = Items.Length * 2;
                        while (size < Top + n) size *= 2;
                        Array.Resize(ref Items, size); Array.Resize(ref _owner, size); Array.Resize(ref _len, size);
                    }
                }
                int off = Top;
                _owner[off] = owner; _len[off] = n;
                Top += n;
                return off;
            }

            void Compact(MlcEntry[] ents, bool hits)
            {
                int w = 0;
                for (int r = 0; r < Top;)
                {
                    int len = _len[r], o = _owner[r];
                    ref int off = ref hits ? ref ents[o].HitOff : ref ents[o].CandOff;
                    if (off == r)
                    {
                        if (w != r) { Array.Copy(Items, r, Items, w, len); _owner[w] = o; _len[w] = len; off = w; }
                        w += len;
                    }
                    r += len;
                }
                Array.Clear(Items, w, Top - w);
                Top = w;
            }

            public void Reset() { Array.Clear(Items, 0, Top); Top = 0; }
        }

        // Makes the storage, once per runtime: behind the load screen (WarmFirstUseCaches), else at the first query.
        void MlcStoragePrepare()
        {
            if (_mlcEnt is not null) return;
            _mlcCache = new Dictionary<MlcKey, int>(MlcCacheCap);
            _mlcEnt = new MlcEntry[MlcCacheCap];
            _mlcFree = new int[MlcCacheCap];
            for (int i = 0; i < MlcCacheCap; i++) _mlcFree[i] = MlcCacheCap - 1 - i;
            _mlcFreeCount = MlcCacheCap;
            _mlcDrop = new List<MlcKey>(MlcCacheCap);
            _mlcCands = new MlcArena<MlcCand>(MlcCandArena0);
            _mlcHits = new MlcArena<MoveHit>(MlcHitArena0);
        }

        // The level is torn down: no entry can be valid for the next one (the hash is new), and none keeps its actors.
        void MlcStorageReset()
        {
            if (_mlcEnt is null) return;
            _mlcCache.Clear();
            Array.Clear(_mlcEnt);
            for (int i = 0; i < MlcCacheCap; i++) _mlcFree[i] = MlcCacheCap - 1 - i;
            _mlcFreeCount = MlcCacheCap;
            _mlcCands.Reset(); _mlcHits.Reset();
        }

        // A reusable entry for this query: the world and every candidate as recorded. Re-does the candidate walk.
        bool MlcValid(ref MlcEntry en, UEObject levelInfo, bool actorPhase)
        {
            if (!ReferenceEquals(en.Bsp, levelInfo is not null ? Bsp : null)) return false;
            if (en.Bsp is not null && en.Bsp.CollisionVersion != en.BspVersion) return false;
            if (actorPhase != en.ActorPhase || !ReferenceEquals(en.Hash, CollisionHash)
                || !ReferenceEquals(en.MeshHook, MeshHashFieldsHook) || !ReferenceEquals(en.BrushHook, BrushModelHook)) return false;
            if (!actorPhase) return true;
            List<int> walk = CollisionHash.EncroachmentCandidates(en.QMin, en.QMax, t_candidateScratch ??= new List<int>());
            if (walk.Count != en.CandCount) return false;
            MlcCand[] cands = _mlcCands.Items;
            int c0 = en.CandOff;
            for (int i = 0; i < walk.Count; i++)
            {
                int handle = walk[i], j = i;
                // A rehash moves an actor's links to the chain heads, so the walk can visit the same candidates in another
                // order. With at most one actor hit the order reaches nothing: ActorLineCheck's list (hits prepended in
                // walk order), MultiLineCheck's 0x40 cap and the sort see the same one hit. The walk visits each handle
                // once and the counts are equal, so finding every handle among the recorded ones is set equality.
                if (handle != cands[c0 + i].Handle)
                {
                    if (en.ActorHits > 1) return false;
                    j = -1;
                    for (int k = 0; k < en.CandCount; k++)
                        if (cands[c0 + k].Handle == handle) { j = k; break; }
                    if (j < 0) return false;
                }
                ref MlcCand c = ref cands[c0 + j];
                ref CollDense d = ref Dense(handle);
                UEObject a = d.Actor;
                if (!ReferenceEquals(a, c.Actor) || !ReferenceEquals(a.Class, c.Class) || a.Destroyed != c.Destroyed) return false;
                if (c.Destroyed) continue;
                if (d.CollideActors != c.CollideActors) return false;
                if (!c.CollideActors) continue;
                UEPrimitiveKind prim = DensePrim(handle);
                if (prim != c.Prim) return false;
                switch (prim)
                {
                    case UEPrimitiveKind.Cylinder:
                        if (!SameBits(d.Loc, c.Loc) || !SameBits(d.R, c.R) || !SameBits(d.W, c.W) || !SameBits(d.H, c.H)) return false;
                        break;
                    case UEPrimitiveKind.Box:
                    case UEPrimitiveKind.OrientedCylinder:
                        if (!SameBits(d.Loc, c.Loc) || !SameBits(d.R, c.R) || !SameBits(d.W, c.W) || !SameBits(d.H, c.H)
                            || d.Rot.Pitch != c.Rot.Pitch || d.Rot.Yaw != c.Rot.Yaw || d.Rot.Roll != c.Rot.Roll) return false;
                        break;
                    case UEPrimitiveKind.Mesh:
                        if (d.Version != c.Version) return false;
                        break;
                    default:   // Brush
                        if (d.Version != c.Version) return false;
                        UEObject main = a.GetProp(K_MainScale) as UEObject, post = a.GetProp(K_PostScale) as UEObject;
                        if (!ReferenceEquals(main, c.Main) || !ReferenceEquals(post, c.Post)
                            || (main?.Props.Version ?? 0) != c.MainVersion || (post?.Props.Version ?? 0) != c.PostVersion) return false;
                        break;
                }
            }
            return true;
        }

        // ActorLineCheck's candidate as it was read (the entry being filled), into the scratch.
        void MlcRecord(int handle, ref CollDense d, UEPrimitiveKind kind)
        {
            var c = new MlcCand
            {
                Handle = handle,
                Actor = d.Actor,
                Class = d.Actor.Class,
                Destroyed = d.Actor.Destroyed,
                CollideActors = d.CollideActors,
                Prim = kind,
                Loc = d.Loc,
                R = d.R,
                W = d.W,
                H = d.H,
                Rot = d.Rot,
                Version = d.Version,
            };
            if (!c.Destroyed && c.CollideActors && kind == UEPrimitiveKind.Brush)
            {
                c.Main = d.Actor.GetProp(K_MainScale) as UEObject; c.Post = d.Actor.GetProp(K_PostScale) as UEObject;
                c.MainVersion = c.Main?.Props.Version ?? 0; c.PostVersion = c.Post?.Props.Version ?? 0;
            }
            if (_mlcCandScratchCount == _mlcCandScratch.Length) Array.Resize(ref _mlcCandScratch, _mlcCandScratchCount * 2);
            _mlcCandScratch[_mlcCandScratchCount++] = c;
        }

        // A fresh entry slot for a new key, or -1 (none free: the fill is not kept).
        int MlcRent(in MlcKey key)
        {
            if (_mlcCache.Count >= MlcCacheCap)
            {
                // Drop the entries not used in the last MlcCacheKeep queries (their slots are reused).
                long cut = _mlcUse - MlcCacheKeep;
                _mlcDrop.Clear();
                foreach (KeyValuePair<MlcKey, int> kv in _mlcCache)
                    if (_mlcEnt[kv.Value].LastUse < cut) _mlcDrop.Add(kv.Key);
                foreach (MlcKey k in _mlcDrop) { _mlcCache.Remove(k, out int d); MlcFreeSlot(d); }
            }
            if (_mlcFreeCount == 0) return -1;
            int e = _mlcFree[--_mlcFreeCount];
            _mlcEnt[e].Key = key;
            return e;
        }

        // A slot leaves the cache: its blocks become dead (compaction reclaims them).
        void MlcFreeSlot(int e)
        {
            _mlcEnt[e] = default;
            _mlcEnt[e].CandOff = -1; _mlcEnt[e].HitOff = -1;
            _mlcFree[_mlcFreeCount++] = e;
        }

        // The filled entry keeps its candidates (from the scratch) and its answer in the arenas.
        void MlcKeep(int e, List<MoveHit> results)
        {
            ref MlcEntry en = ref _mlcEnt[e];
            int n = _mlcCandScratchCount;
            en.CandCount = n;
            if (n > 0)
            {
                int off = _mlcCands.Alloc(n, e, _mlcEnt, hits: false);
                Array.Copy(_mlcCandScratch, 0, _mlcCands.Items, off, n);
                Array.Clear(_mlcCandScratch, 0, n);
                en.CandOff = off;
            }
            _mlcCandScratchCount = 0;
            en.HitCount = results.Count;
            if (results.Count > 0)
            {
                int off = _mlcHits.Alloc(results.Count, e, _mlcEnt, hits: true);
                for (int i = 0; i < results.Count; i++) _mlcHits.Items[off + i] = results[i];
                en.HitOff = off;
            }
        }

        static bool SameHit(in MoveHit a, in MoveHit b)
            => SameBits(a.Fraction, b.Fraction) && SameBits(a.Normal, b.Normal) && ReferenceEquals(a.Actor, b.Actor)
               && a.Blocking == b.Blocking && a.Node == b.Node && SameBits(a.Location, b.Location);
    }
}
