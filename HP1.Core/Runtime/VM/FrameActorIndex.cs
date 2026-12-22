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
        readonly int[] _ids, _exports;
        readonly byte[] _lightTypes;
        readonly Dictionary<int, int> _slotOfId = new(), _slotOfExport = new(), _idOfExport = new();
        readonly int[] _lights;

        // Slot in the frame's list of the first snapshot with this ObjectId.
        public bool SlotOfId(int objectId, out int slot) => _slotOfId.TryGetValue(objectId, out slot);
        // Slot of the last snapshot with this ExportIndex (> 0), and that snapshot's ObjectId.
        public bool SlotOfExport(int export, out int slot) => _slotOfExport.TryGetValue(export, out slot);
        public Dictionary<int, int> IdOfExport => _idOfExport;
        // ExportIndex per slot; slots of the snapshots with a LightType, in slot order.
        public ReadOnlySpan<int> Exports => _exports;
        public ReadOnlySpan<int> Lights => _lights;

        FrameActorIndex(int[] ids, int[] exports, byte[] lightTypes)
        {
            _ids = ids; _exports = exports; _lightTypes = lightTypes;
            var lights = new List<int>();
            for (int i = 0; i < ids.Length; i++)
            {
                _slotOfId.TryAdd(ids[i], i);
                if (exports[i] > 0) { _slotOfExport[exports[i]] = i; _idOfExport[exports[i]] = ids[i]; }
                if (lightTypes[i] != 0) lights.Add(i);
            }
            _lights = lights.ToArray();
        }

        sealed class Published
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

        // ProjectWorld has filled `actors`, whose ids, exports and light types are these: the previous index if they are the same.
        internal static void Publish(IReadOnlyList<ActorSnapshot> actors, ReadOnlySpan<int> ids, ReadOnlySpan<int> exports, ReadOnlySpan<byte> lightTypes)
        {
            FrameActorIndex x = Volatile.Read(ref _last)?.Index;
            if (x is null || !ids.SequenceEqual(x._ids) || !exports.SequenceEqual(x._exports) || !lightTypes.SequenceEqual(x._lightTypes))
                x = new FrameActorIndex(ids.ToArray(), exports.ToArray(), lightTypes.ToArray());
            Volatile.Write(ref _last, new Published(actors, x));
        }

        internal static byte LightTypeOf(in ActorSnapshot a) => a.Light.Type == 0 ? (byte)0 : (byte)1;
    }
}
