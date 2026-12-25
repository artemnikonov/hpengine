// HP3 (D-93): one owner of actor state. The actor's script object (UEObject) holds every AActor field; UEOctreeActor
// (collision, movement, physics) and UEHp3TickActor (the tick) are views over it once bound (Obj set): a field read or
// write goes to the object's property slot, so what a script, a native or another body wrote is what the next body
// reads. Unbound, a view keeps its fields itself — the judges' standalone actors, which no script object stands behind.
// Kept on the view only: octree membership (OctreeNodes, OctreeBox, centre, radii), the resolved primitive, the latent
// poll id and the tick kind; no script reads them.
using System;
using System.Collections;
using System.Collections.Generic;
using HP1.UEScript.Render;
using UELib.Core;
using Vector3 = HP1.UEScript.UEVector;

namespace HP1.UEScript
{
    // The views of one level's actors: one octree view and one tick view per object, made on first use.
    public sealed class UEHp3ActorViews
    {
        readonly Dictionary<UEObject, UEOctreeActor> _octree = new(ReferenceEqualityComparer.Instance);
        readonly Dictionary<UEObject, UEHp3TickActor> _tick = new(ReferenceEqualityComparer.Instance);
        // AActor::GetPrimitive's object for an actor (null: no ported primitive) and a brush's UModel, resolved by the
        // level's loader from the loaded package data.
        public Func<UEObject, UEOctreePrimitive> PrimitiveOf = _ => null;
        public Func<UEObject, UEOctreePrimitive> BrushModelOf = _ => null;
        public Func<UEObject, UEHp3Terrain> TerrainOf = _ => null;          // a TerrainInfo's collision data

        public UEOctreeActor Octree(UEObject o)
        {
            if (o is null) return null;
            if (o.Hp3Octree is { } m && ReferenceEquals(m.Views, this)) return m;   // the object's own memo of this map
            if (_octree.TryGetValue(o, out var v)) return o.Hp3Octree = v;
            bool Is(string c) => UEInterpreter.ClassIsA(o.Class, c);
            // the native class's vtable (UEHp3ShouldTrace.cs, UEHp3Physics.cs): the nearest class with a view of its own
            v = Is("PlayerController") ? new UEHp3PlayerControllerActor() : Is("Controller") ? new UEHp3ControllerActor()
                : Is("Pawn") ? new UEHp3PawnActor() : Is("Mover") ? new UEHp3MoverActor() : Is("Projector") ? new UEHp3ProjectorActor()
                : Is("PhysicsVolume") ? new UEHp3PhysicsVolumeActor() : Is("Volume") ? new UEHp3VolumeActor() : Is("Brush") ? new UEHp3BrushActor()
                : Is("Projectile") ? new UEHp3ProjectileActor() : Is("LevelInfo") ? new UEHp3LevelInfoActor() : Is("ZoneInfo") ? new UEHp3ZoneInfoActor()
                : Is("Decoration") ? new UEHp3DecorationActor() : Is("LineOfSightTrigger") ? new UEHp3LineOfSightTriggerActor()
                : Is("InterpolationManager") ? new UEHp3InterpManagerActor() : Is("KWInterpolationPoint") ? new UEHp3InterpPointActor() : new UEOctreeActor();
            v.Obj = o; v.Views = this;
            return _octree[o] = o.Hp3Octree = v;
        }

        // the tick view's kind and the rest of what is the view's own (UEHp3LevelTick sets it)
        public Func<UEObject, UEHp3TickActor> MakeTick = _ => new UEHp3TickActor();
        public UEHp3TickActor Tick(UEObject o)
        {
            if (o is null) return null;
            if (o.Hp3Tick is { } m && ReferenceEquals(m.Views, this)) return m;   // the object's own memo of this map
            if (_tick.TryGetValue(o, out var v)) return o.Hp3Tick = v;
            v = MakeTick(o);
            v.Obj = o; v.Views = this;
            return _tick[o] = o.Hp3Tick = v;
        }
    }

    // Property access of a bound view (key ids of UEPropKeys, the VM's boxed value types).
    public static class UEHp3View
    {
        public static int Key(string name) => UEPropKeys.Id(name);
        public static object Get(UEObject o, int k) => o.Props.Get(k);
        // typed reads and writes of the bag (UEProps.F / I / V / R / Put): no box for a value only typed code touches
        public static Vector3 V(UEObject o, int k) => o.Props.V(k);
        public static UERotator R(UEObject o, int k) => o.Props.R(k);
        public static float F(UEObject o, int k) => o.Props.F(k);
        public static int I(UEObject o, int k) => o.Props.I(k);
        public static byte B(UEObject o, int k) => (byte)I(o, k);
        public static bool Z(UEObject o, int k) => Get(o, k) is { } v && UEValue.ToBool(v);
        public static bool NotNone(UEObject o, int k) => Get(o, k) is { } v && !(v is UEName n && (string.IsNullOrEmpty(n.Value) || n.Value.Equals("None", StringComparison.OrdinalIgnoreCase)));
        public static void Set(UEObject o, int k, object v) => o.Props.Set(k, v);
        public static void Set(UEObject o, int k, float v) => o.Props.Put(k, v);
        public static void Set(UEObject o, int k, int v) => o.Props.Put(k, v);
        public static void Set(UEObject o, int k, Vector3 v) => o.Props.Put(k, v);
        public static void Set(UEObject o, int k, UERotator v) => o.Props.Put(k, v);
        public static void Set(UEObject o, int k, byte v) => o.Props.Put(k, v);
        // the other primitive types keep their own box (C# would otherwise convert them to one of the overloads above)
        public static void Set(UEObject o, int k, double v) => o.Props.Set(k, v);
        public static void Set(UEObject o, int k, long v) => o.Props.Set(k, v);
        public static void Set(UEObject o, int k, ulong v) => o.Props.Set(k, v);
        public static void Set(UEObject o, int k, uint v) => o.Props.Set(k, v);
        public static void Set(UEObject o, int k, short v) => o.Props.Set(k, v);
        public static void Set(UEObject o, int k, ushort v) => o.Props.Set(k, v);
        public static void Set(UEObject o, int k, sbyte v) => o.Props.Set(k, v);
        public static void Set(UEObject o, int k, char v) => o.Props.Set(k, v);
        // a bool field: the shared boxes (UEProps compares values, not boxes)
        public static void Set(UEObject o, int k, bool v) => o.Props.Set(k, v ? UEInterpreter.BoxTrue : UEInterpreter.BoxFalse);
        public static UEObject Obj(UEOctreeActor v) => v is null ? null : v.Obj ?? throw new InvalidOperationException($"{v.Name}: an unbound view stored into a bound actor");
        public static UEObject Obj(UEHp3TickActor v) => v is null ? null : v.Obj ?? throw new InvalidOperationException("an unbound tick record stored into a bound actor");

        // A packed bool dword of the native class (its UBoolProperty fields at one offset, ShippedLayout of the class).
        // Keyed by the class's identity: UELib's UObject.GetHashCode is its PackageIndex, which classes of different packages
        // share, so a default-hashed key collided into long chains (the HP3 tick's top cost, perf probe 2026-12-11). No lock:
        // only the Core thread runs the HP3 bodies (hpengine CoreThread; no HP3 body is called from another thread).
        static readonly Dictionary<(UClass, int), (int Key, uint Mask)[]> _words = new(ClassOffset.Instance);
        sealed class ClassOffset : IEqualityComparer<(UClass C, int O)>
        {
            public static readonly ClassOffset Instance = new();
            public bool Equals((UClass C, int O) a, (UClass C, int O) b) => ReferenceEquals(a.C, b.C) && a.O == b.O;
            public int GetHashCode((UClass C, int O) k) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(k.C) * 397 ^ k.O;
        }
        static (int, uint)[] Bits(UClass cls, int offset)
        {
            if (_words.TryGetValue((cls, offset), out var b)) return b;
            var l = new List<(int, uint)>();
            foreach (ShippedField f in ShippedLayout.ForClass(cls).Fields)
                if (f.Offset == offset && f.Type == "UBoolProperty") l.Add((Key(f.Name), f.BitMask));
            return _words[(cls, offset)] = l.ToArray();
        }
        public static uint Word(UEObject o, int offset) => Word(o, Bits(o.Class, offset));
        public static void SetWord(UEObject o, int offset, uint w) => SetWord(o, Bits(o.Class, offset), w);
        public static uint Word(UEObject o, (int Key, uint Mask)[] bits)
        {
            uint w = 0;
            foreach (var (k, m) in bits) if (Z(o, k)) w |= m;
            return w;
        }
        public static void SetWord(UEObject o, (int Key, uint Mask)[] bits, uint w)
        {
            foreach (var (k, m) in bits)
                if (Z(o, k) != ((w & m) != 0)) Set(o, k, (w & m) != 0);
        }
        // (Word & mask) != 0, reading only the bools under the mask.
        public static bool Any(UEObject o, (int Key, uint Mask)[] bits, uint mask)
        {
            foreach (var (k, m) in bits) if ((m & mask) != 0 && Z(o, k)) return true;
            return false;
        }
        // SetWord(on ? Word | mask : Word & ~mask), writing only the bools under the mask.
        public static void SetBits(UEObject o, (int Key, uint Mask)[] bits, uint mask, bool on)
        {
            foreach (var (k, m) in bits)
                if ((m & mask) != 0 && Z(o, k) != on) Set(o, k, on);
        }
        // A view's memo of Bits for one offset, kept while the object's class is the same (UEObject.Class can be rebound).
        public struct WordBits
        {
            UClass _cls; (int Key, uint Mask)[] _bits; int[] _keyOfBit;
            public (int Key, uint Mask)[] For(UEObject o, int offset)
            {
                UClass c = o.Class;
                if (_bits is null || !ReferenceEquals(c, _cls)) { _bits = Bits(c, offset); _cls = c; _keyOfBit = null; }
                return _bits;
            }
            // The key of each single bit (-1: no field; null: a field spans several bits or two fields share one: use the loop).
            int[] KeyOfBit(UEObject o, int offset)
            {
                var b = For(o, offset);
                if (_keyOfBit is null)
                {
                    var k = new int[32]; Array.Fill(k, -1);
                    foreach (var (key, m) in b)
                    {
                        if (System.Numerics.BitOperations.PopCount(m) != 1) { _keyOfBit = Array.Empty<int>(); return null; }
                        int i = System.Numerics.BitOperations.TrailingZeroCount(m);
                        if (k[i] != -1) { _keyOfBit = Array.Empty<int>(); return null; }
                        k[i] = key;
                    }
                    _keyOfBit = k;
                }
                return _keyOfBit.Length == 0 ? null : _keyOfBit;
            }
            // UEHp3View.Any / SetBits with this offset's bits: a single-bit mask reads or writes its one key directly (the same
            // field the loop would pick, since no other field has that bit), any other mask runs the loop.
            public bool Any(UEObject o, int offset, uint mask)
            {
                if (System.Numerics.BitOperations.PopCount(mask) == 1 && KeyOfBit(o, offset) is { } k)
                {
                    int key = k[System.Numerics.BitOperations.TrailingZeroCount(mask)];
                    return key >= 0 && Z(o, key);
                }
                return UEHp3View.Any(o, For(o, offset), mask);
            }
            public void SetBits(UEObject o, int offset, uint mask, bool on)
            {
                if (System.Numerics.BitOperations.PopCount(mask) == 1 && KeyOfBit(o, offset) is { } k)
                {
                    int key = k[System.Numerics.BitOperations.TrailingZeroCount(mask)];
                    if (key >= 0 && Z(o, key) != on) Set(o, key, on);
                    return;
                }
                UEHp3View.SetBits(o, For(o, offset), mask, on);
            }
        }

        // Matrix (XPlane, YPlane, ZPlane, WPlane of X, Y, Z, W), row-major as the bodies keep it.
        static readonly string[] Planes = { "XPlane", "YPlane", "ZPlane", "WPlane" }, Axes = { "X", "Y", "Z", "W" };
        public static float[] Matrix(UEObject o, int k)
        {
            if (Get(o, k) is not UEObject m) return null;
            var v = new float[16];
            for (int i = 0; i < 16; i++) v[i] = (m.Props.Get(Planes[i / 4]) as UEObject)?.Props.Get(Axes[i % 4]) is { } x ? UEValue.AsFloat(x) : 0f;
            return v;
        }
        public static void SetMatrix(UEObject o, int k, float[] v)
        {
            var m = new UEObject(UEPropLayout.ForStructName("Matrix")) { IsStruct = true };
            for (int p = 0; p < 4; p++)
            {
                var plane = new UEObject(UEPropLayout.ForStructName("Plane")) { IsStruct = true };
                for (int a = 0; a < 4; a++) plane.Props.Put(Axes[a], v is null ? 0f : v[p * 4 + a]);
                m.Props.Put(Planes[p], plane);
            }
            Set(o, k, m);
        }

        public static bool IsA(UEObject o, string cls) => UEInterpreter.ClassIsA(o.Class, cls);
    }

    // A script array of actor references (Touching, Attached) seen as views; unbound, a list of its own.
    public sealed class UEHp3ActorList : IEnumerable<UEOctreeActor>
    {
        readonly UEOctreeActor _owner;
        readonly int _key;
        readonly List<UEOctreeActor> _own = new();
        public UEHp3ActorList(UEOctreeActor owner, string prop) { _owner = owner; _key = UEHp3View.Key(prop); }

        List<object> Store()
        {
            UEObject o = _owner.Obj;
            if (UEHp3View.Get(o, _key) is List<object> l) return l;
            l = new List<object>();
            UEHp3View.Set(o, _key, l);
            return l;
        }
        UEOctreeActor At(object e) => e is UEObject u ? _owner.Views.Octree(u) : null;

        public int Count => _owner.Obj is null ? _own.Count : Store().Count;
        public UEOctreeActor this[int i] => _owner.Obj is null ? _own[i] : At(Store()[i]);
        public bool Contains(UEOctreeActor a) => _owner.Obj is null ? _own.Contains(a) : Store().Contains(UEHp3View.Obj(a));
        public void Add(UEOctreeActor a) { if (_owner.Obj is null) _own.Add(a); else Store().Add(UEHp3View.Obj(a)); }
        public void AddRange(IEnumerable<UEOctreeActor> a) { foreach (var x in a) Add(x); }
        public void Clear() { if (_owner.Obj is null) _own.Clear(); else Store().Clear(); }
        // TArray::RemoveItem: every element equal to it
        public int RemoveAll(UEOctreeActor a) =>
            _owner.Obj is null ? _own.RemoveAll(x => x == a) : Store().RemoveAll(x => ReferenceEquals(x, UEHp3View.Obj(a)));
        public IEnumerator<UEOctreeActor> GetEnumerator() { for (int i = 0; i < Count; i++) yield return this[i]; }
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
