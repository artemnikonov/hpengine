// FRAME ARRAYS REUSED IN WHOLE-FRAME SETS (port scheduling, no counterpart in the original; DECISIONS 2026-12-23 rule 1).
//
// A frame Core hands to its reader (the window thread) carries arrays that used to be allocated new per frame: pose
// points, decal records and pieces, the particle list. Core fills them, the reader only reads them, nobody else.
// They now come from a set that belongs to one frame at a time:
//   * UEWorldFrameProducer.BuildFrame takes a free set (Begin) and builds the frame's arrays from it; the frame names
//     its set (WorldFrame.Arrays);
//   * the reader says which frames it still reads: Hold(a, b), called while Core is idle, before it posts the next tick.
//     Every other set but the latest built one is free from that moment, and only from that moment;
//   * a set nobody named in Hold is reused whole by a later Begin: no per-object hand-back, no clearing pass.
// Without a reader that calls Hold the sets are off (Current is null) and every array is allocated as before: the
// single-thread loop, the headless runners and the judges keep frames as long as they like.
//
// HP1_POOL_VERIFY=1 (a check aid, as UEVmPool's): a set is checksummed when its frame is published and checked when
// it is let go (nobody wrote into a held frame); a set let go is poisoned (NaN points, int.MinValue ids), marked
// Released and never handed out again, so a reader that still reads it shows as a broken picture and trips
// CheckLive, which the window calls for every frame it draws from.
using System;
using System.Collections.Generic;

namespace HP1.UEScript
{
    public sealed class UEFrameSet
    {
        sealed class Bucket<T> { public readonly List<T[]> L = new(); public int N; }
        // Arrays by exact length (a reader takes Length as the count): the frame's k-th array of a length is the set's k-th.
        sealed class Bank<T>
        {
            readonly Dictionary<int, Bucket<T>> _byLength = new();
            readonly List<Bucket<T>> _all = new();
            public T[] Rent(int n, bool clear)
            {
                if (n == 0) return Array.Empty<T>();
                if (!_byLength.TryGetValue(n, out Bucket<T> b)) { _byLength[n] = b = new Bucket<T>(); _all.Add(b); }
                if (b.N < b.L.Count) { T[] a = b.L[b.N++]; if (clear) Array.Clear(a); return a; }
                var x = new T[n]; b.L.Add(x); b.N++;
                return x;
            }
            public void Reset() { for (int i = 0; i < _all.Count; i++) _all[i].N = 0; }
            // The arrays handed out for the current frame.
            public void Each(Action<T[]> f) { foreach (Bucket<T> b in _all) for (int i = 0; i < b.N; i++) f(b.L[i]); }
        }

        readonly Bank<UEVector> _points = new();
        readonly Bank<float> _floats = new();
        readonly Bank<int> _ints = new();
        readonly Bank<DecalPiece> _pieces = new();
        readonly List<ParticleInstance> _particles = new();
        readonly List<DecalInstance> _decals = new();
        readonly List<List<DecalPiece>> _pieceLists = new();
        int _nPieceLists;

        internal bool Held;
        // HP1_POOL_VERIFY: the set was let go (poisoned, never reused).
        public bool Released { get; private set; }
        internal ulong Sum;

        // clear: the array reads as a new one; false — the caller writes every entry before anything reads one.
        public UEVector[] Points(int n, bool clear) => _points.Rent(n, clear);
        public float[] Floats(int n, bool clear) => _floats.Rent(n, clear);
        public int[] Ints(int n, bool clear) => _ints.Rent(n, clear);
        public DecalPiece[] Pieces(int n) => _pieces.Rent(n, clear: false);
        // The frame's lists, empty.
        public List<ParticleInstance> Particles() { _particles.Clear(); return _particles; }
        public List<DecalInstance> Decals() { _decals.Clear(); return _decals; }
        public List<DecalPiece> PieceList()
        {
            if (_nPieceLists == _pieceLists.Count) _pieceLists.Add(new List<DecalPiece>());
            List<DecalPiece> l = _pieceLists[_nPieceLists++];
            l.Clear();
            return l;
        }

        internal void Reset()
        {
            _points.Reset(); _floats.Reset(); _ints.Reset(); _pieces.Reset(); _nPieceLists = 0;
            _particles.Clear(); _decals.Clear();
        }

        // Everything the frame was given (verify / digest only): FNV-1a per array, the arrays added up, so the value does
        // not depend on which set, or which array of a set, a frame got — a reused set and a new one give the same value.
        internal ulong Checksum()
        {
            ulong total = 0;
            static ulong Fnv(ReadOnlySpan<byte> s, ulong h) { foreach (byte b in s) { h ^= b; h *= 1099511628211UL; } return h; }
            const ulong Seed = 14695981039346656037UL;
            _points.Each(a => total += Fnv(System.Runtime.InteropServices.MemoryMarshal.AsBytes<UEVector>(a), Seed ^ 1));
            _floats.Each(a => total += Fnv(System.Runtime.InteropServices.MemoryMarshal.AsBytes<float>(a), Seed ^ 2));
            _ints.Each(a => total += Fnv(System.Runtime.InteropServices.MemoryMarshal.AsBytes<int>(a), Seed ^ 3));
            _pieces.Each(a =>
            {
                ulong h = Seed ^ 4;
                foreach (DecalPiece p in a) { h ^= (ulong)(uint)p.Node; h *= 1099511628211UL; h ^= (ulong)(uint)(p.Points?.Length ?? -1); h *= 1099511628211UL; }
                total += h;
            });
            ulong l = Seed ^ 5;
            foreach (ParticleInstance p in _particles) { l ^= (ulong)(uint)p.EmitterId ^ ((ulong)(uint)p.Serial << 32); l *= 1099511628211UL; l ^= (ulong)BitConverter.SingleToUInt32Bits(p.Pos.x) ^ ((ulong)BitConverter.SingleToUInt32Bits(p.Pos.y) << 32); l *= 1099511628211UL; }
            foreach (DecalInstance d in _decals) { l ^= (ulong)(uint)d.DecalId ^ ((ulong)(uint)d.Surf << 32); l *= 1099511628211UL; l ^= (ulong)BitConverter.SingleToUInt32Bits(d.V0.x); l *= 1099511628211UL; }
            l ^= (ulong)_particles.Count ^ ((ulong)_decals.Count << 32); l *= 1099511628211UL;
            return total + l;
        }

        internal void Poison()
        {
            Released = true;
            _points.Each(a => Array.Fill(a, new UEVector(float.NaN, float.NaN, float.NaN)));
            _floats.Each(a => Array.Fill(a, float.NaN));
            _ints.Each(a => Array.Fill(a, int.MinValue));
            _pieces.Each(a => Array.Fill(a, new DecalPiece(int.MinValue, null, null, null, int.MinValue)));
            for (int i = 0; i < _particles.Count; i++) _particles[i] = new ParticleInstance(int.MinValue, new UEVector(float.NaN, float.NaN, float.NaN), float.NaN, float.NaN, float.NaN, default, float.NaN, null, default, float.NaN);
            for (int i = 0; i < _decals.Count; i++) _decals[i] = default;
            for (int i = 0; i < _nPieceLists; i++) _pieceLists[i].Clear();
        }
    }

    public sealed class UEFrameSets
    {
        public static readonly bool Verify = Environment.GetEnvironmentVariable("HP1_POOL_VERIFY") == "1";
        // HP1_FRAMESET_DIGEST=1 (and under Verify): Digest chains the checksum of every frame built from a set. A run with
        // reused sets and a Verify run of the same ticks (every frame from a new set) must print the same value: a reused
        // array that kept anything of its previous frame shows here.
        public static readonly bool Digests = Verify || Environment.GetEnvironmentVariable("HP1_FRAMESET_DIGEST") == "1";
        public ulong Digest;
        readonly List<UEFrameSet> _sets = new();
        bool _enabled;
        // The set of the frame being built or built last; null while the sets are off.
        public UEFrameSet Current { get; private set; }
        // The set of the frame being built right now (between Begin and Built), else null: what a frame-array site asks.
        public UEFrameSet Building { get; private set; }
        // Counters for the run log and the checks: sets made, frames built from a set, sets let go under Verify.
        public int Made, Begun, Checked;

        // Core, at the start of a frame build.
        internal UEFrameSet Begin()
        {
            if (!_enabled) return Current = Building = null;
            if (Verify && Current is not null && Current.Sum == 0) Current.Sum = Current.Checksum() | 1;   // a frame replaced before any Hold
            UEFrameSet s = null;
            for (int i = 0; i < _sets.Count; i++) if (!_sets[i].Held) { s = _sets[i]; break; }
            if (s is null) { _sets.Add(s = new UEFrameSet()); Made++; }
            s.Held = true; s.Sum = 0;
            s.Reset();
            Begun++;
            return Current = Building = s;
        }

        // Core, when the frame build ends (also by an exception). Verify: what the reader will see.
        internal void Built()
        {
            if (Building is null) return;
            if (Digests)
            {
                ulong c = Building.Checksum();
                Digest = (Digest ^ c) * 1099511628211UL;
                if (Verify) Building.Sum = c | 1;
            }
            Building = null;
        }

        // The reader, while Core is idle: a and b (either may be null) are the sets of the only frames it still reads.
        // Every other set but Current is free from here on. The first call turns the sets on.
        public void Hold(UEFrameSet a, UEFrameSet b)
        {
            _enabled = true;
            for (int i = _sets.Count - 1; i >= 0; i--)
            {
                UEFrameSet s = _sets[i];
                if (!s.Held || ReferenceEquals(s, a) || ReferenceEquals(s, b) || ReferenceEquals(s, Current)) continue;
                if (Verify)
                {
                    if (s.Sum != 0 && s.Sum != (s.Checksum() | 1))
                        throw new InvalidOperationException("HP1_POOL_VERIFY: a frame's arrays changed while a reader held the frame");
                    s.Poison(); Checked++;
                    _sets.RemoveAt(i);   // never handed out again
                    continue;
                }
                s.Held = false;
            }
            // A tick that built many frames (a LoadMap fade) took a set for each: no more than three free ones are kept.
            for (int i = _sets.Count - 1, free = 0; i >= 0; i--)
                if (!_sets[i].Held && ++free > 3) _sets.RemoveAt(i);
            if (Verify)
            {
                if (a is { Released: true } || b is { Released: true })
                    throw new InvalidOperationException("HP1_POOL_VERIFY: the reader holds a frame whose arrays were let go");
                foreach (UEFrameSet s in _sets)
                    if (s.Held && s.Sum != 0 && s.Sum != (s.Checksum() | 1))
                        throw new InvalidOperationException("HP1_POOL_VERIFY: a frame's arrays changed while a reader held the frame");
            }
        }

        // The reader, for a frame it is about to read (verify only).
        public static void CheckLive(WorldFrame f, string where)
        {
            if (Verify && f?.Arrays is { Released: true })
                throw new InvalidOperationException($"HP1_POOL_VERIFY: {where} reads frame {f.Tick} after its arrays were let go");
        }
    }
}
