// WHERE A FRAME'S SNAPSHOTS ARE, BY ObjectId, BY ExportIndex AND BY "IS A LIGHT" (port scheduling, no counterpart).
//
// The tick's presentation passes (actor lights, fog, mover and surface lightmaps, texture uses) each walked the frame's
// ~3000 snapshots of several hundred bytes to find a few of them, most to fill a dictionary of their own. The ids, exports
// and light types of a level change only when an actor comes, goes or is relit, so one index serves all passes and every
// frame until then.
using System;
using System.Collections.Generic;
using System.Threading;

namespace HP1.UEScript
{
    public sealed class FrameActorIndex
    {
        // _n entries of _ids / _exports / _lightTypes and _nLights of _lights are the index (the arrays only grow).
        int[] _ids = Array.Empty<int>(), _exports = Array.Empty<int>(), _lights = Array.Empty<int>();
        byte[] _lightTypes = Array.Empty<byte>();
        int _n, _nLights;
        readonly Dictionary<int, int> _slotOfId = new(), _slotOfExport = new(), _idOfExport = new();

        // Slot in the frame's list of the first snapshot with this ObjectId.
        public bool SlotOfId(int objectId, out int slot) => _slotOfId.TryGetValue(objectId, out slot);
        // Slot of the last snapshot with this ExportIndex (> 0), and that snapshot's ObjectId.
        public bool SlotOfExport(int export, out int slot) => _slotOfExport.TryGetValue(export, out slot);
        public Dictionary<int, int> IdOfExport => _idOfExport;
        // ExportIndex per slot; slots of the snapshots with a LightType, in slot order.
        public ReadOnlySpan<int> Exports => new(_exports, 0, _n);
        public ReadOnlySpan<int> Lights => new(_lights, 0, _nLights);

        internal FrameActorIndex() { }
        FrameActorIndex(ReadOnlySpan<int> ids, ReadOnlySpan<int> exports, ReadOnlySpan<byte> lightTypes) => Fill(ids, exports, lightTypes);

        bool Same(ReadOnlySpan<int> ids, ReadOnlySpan<int> exports, ReadOnlySpan<byte> lightTypes)
            => ids.SequenceEqual(new ReadOnlySpan<int>(_ids, 0, _n)) && exports.SequenceEqual(new ReadOnlySpan<int>(_exports, 0, _n))
               && lightTypes.SequenceEqual(new ReadOnlySpan<byte>(_lightTypes, 0, _n));

        void Fill(ReadOnlySpan<int> ids, ReadOnlySpan<int> exports, ReadOnlySpan<byte> lightTypes)
        {
            int n = ids.Length;
            if (_ids.Length < n)
            {
                int cap = Math.Max(n, _ids.Length * 2);
                _ids = new int[cap]; _exports = new int[cap]; _lightTypes = new byte[cap];
            }
            ids.CopyTo(_ids); exports.CopyTo(_exports); lightTypes.CopyTo(_lightTypes);
            _n = n; _nLights = 0;
            _slotOfId.Clear(); _slotOfExport.Clear(); _idOfExport.Clear();
            _slotOfId.EnsureCapacity(n);
            for (int i = 0; i < n; i++)
            {
                _slotOfId.TryAdd(ids[i], i);
                if (exports[i] > 0) { _slotOfExport[exports[i]] = i; _idOfExport[exports[i]] = ids[i]; }
                if (lightTypes[i] != 0)
                {
                    if (_nLights == _lights.Length) Array.Resize(ref _lights, Math.Max(16, _lights.Length * 2));
                    _lights[_nLights++] = i;
                }
            }
        }

        // One of ProjectWorld's three snapshot buffers with its index (WorldFrameProjector.ProjectScratch): the index is
        // rewritten in place when the buffer is, so it lives exactly as long as the list it describes (the WorldFrame.Actors
        // contract: nobody keeps a list, or its index, across three frames).
        internal sealed class Published
        {
            public readonly IReadOnlyList<ActorSnapshot> Actors; public readonly FrameActorIndex Index;
            public Published(IReadOnlyList<ActorSnapshot> a, FrameActorIndex i) { Actors = a; Index = i; }
        }
        static Published _last;

        // The index of a frame's list: ProjectWorld's for the list it filled last, else built from the snapshots.
        public static FrameActorIndex Of(IReadOnlyList<ActorSnapshot> actors)
        {
            if (Volatile.Read(ref _last) is { } p && ReferenceEquals(p.Actors, actors)) return p.Index;
            ReadOnlySpan<ActorSnapshot> s = WorldFrame.SnapshotSpan(actors);
            int[] ids = new int[s.Length], exports = new int[s.Length]; var types = new byte[s.Length];
            for (int i = 0; i < s.Length; i++) { ids[i] = s[i].ObjectId; exports[i] = s[i].ExportIndex; types[i] = LightTypeOf(in s[i]); }
            return new FrameActorIndex(ids, exports, types);
        }

        // ProjectWorld has filled the buffer `of` describes, whose ids, exports and light types are these: its index is
        // refilled when they differ from what it holds.
        internal static void Publish(Published of, ReadOnlySpan<int> ids, ReadOnlySpan<int> exports, ReadOnlySpan<byte> lightTypes)
        {
            if (!of.Index.Same(ids, exports, lightTypes)) of.Index.Fill(ids, exports, lightTypes);
            Volatile.Write(ref _last, of);
        }

        internal static byte LightTypeOf(in ActorSnapshot a) => a.Light.Type == 0 ? (byte)0 : (byte)1;
    }
}
