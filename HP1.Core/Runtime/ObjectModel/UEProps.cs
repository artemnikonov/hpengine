// VM OBJECT PROPERTIES: CELLS BY SLOT, NOT A DICTIONARY BY NAME.
//
// In UE1 a property is a UProperty offset into object memory: bytecode
// (InstanceVariable) carries the UProperty and a read is one indexing. A
// Dictionary<string,object> with a key computed per bytecode read (PropKey: class
// ShadowMap under a lock) plus string hashing cost 21% (ShadowMap) and 12% (PropKey)
// of headless Tut1 time.
//
// Layout:
//   * UEPropKeys: global key ids (property name, case-insensitive like FName). A string
//     key becomes an id via a memoised string REFERENCE: literals and names from the
//     package name table are the same objects, so chars are never read;
//   * UEPropLayout: class (or struct) layout, key -> slot. Keys are the same strings as
//     the former dictionary keys (simple name; "Class.Name" for a shadowed declaration,
//     see UEObject.PropKey), so the string API answers exactly like a dictionary.
//     Bytecode addresses a slot by UProperty id: a shadowed declaration gets its own
//     slot, like its own offset in shipped;
//   * UEProps: values of one object: an array by slot plus insertion order
//     (enumeration follows it, like a dictionary without removals).
//
// Dictionary semantics are kept: a missing key is distinct from a key holding null
// (ContainsKey/TryGetValue), indexer-read of a missing key throws KeyNotFoundException,
// a null key throws ArgumentNullException, modification during enumeration throws
// InvalidOperationException.
//
// Threads: layouts and the key table are shared by all objects, so reads are lock-free
// (arrays are published whole) and writes take a lock. Values of one object are
// single-threaded.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using UELib.Core;

namespace HP1.UEScript
{
    public static class UEPropKeys
    {
        sealed class Entry
        {
            public readonly string Key; public readonly int Hash; public readonly int Id;
            public Entry(string k, int h, int id) { Key = k; Hash = h; Id = id; }
        }
        sealed class Memo
        {
            public readonly string S; public readonly int Id;
            public Memo(string s, int id) { S = s; Id = id; }
        }

        static readonly object _lock = new object();
        static Entry[] _table = new Entry[4096];          // open addressing, power of two
        static int _used;
        static string[] _names = new string[1024];         // id -> first spelling
        static int _count;
        static readonly Memo[] _memo = new Memo[8192];     // string reference -> id

        // The keys the tick reads on most actors, most read first (counted on three HP2 hubs and HP1 Lev_Tut1b: 32 keys are
        // 61 % of the object/key pairs a tick touches, 96 keys 91 %). They get the first key ids and the first slots of every
        // class layout, so one actor's reads fall into a few neighbouring cache lines instead of a line each. Storage only:
        // ids and slots are not observable (enumeration follows insertion order), a name not listed works the same.
        internal static readonly string[] HotKeys =
        {
            "Brush", "bHidden", "bHighDetail", "LightType", "AmbientSound", "bStatic", "Owner", "bDynamicLight",
            "Location", "Velocity", "AnimBone", "AnimRate", "AnimSequence", "bAnimMove", "LifeSpan", "Physics", "Role",
            "TweenRate", "bTicked", "bInSpecialPause", "bStasis", "RemoteRole", "bOnlyOwnerSee", "VisibilityHeight",
            "VisibilityRadius", "bOwnerNoSee", "DrawType", "Shadow", "TickParent", "TickParent2", "DrawScale", "Rotation",
            "SpriteProjForward", "Texture", "AuxAnims", "Mesh", "TweenAlpha", "AnimFrame", "SkelAnim", "CollisionHeight",
            "CollideType", "bCollideWorld", "PrePivot", "bAdvancedTactics", "bIsPlayer", "PainTime", "Weapon",
            "SightCounter", "SpeechTime", "bAlignBottom", "Wideness", "nextPawn", "fCurrTime", "SavedPrePivotZ",
            "bAlignBottomAlways", "bInterpolating", "Name", "Region", "bCorona", "SoundPitch", "SoundRadius",
            "PendingTouch", "SoundVolume", "LightBrightness", "Style", "Opacity", "bMovable", "Level", "Skin", "LightHue",
            "LightSaturation", "bNoSmooth", "Base", "Acceleration", "AmbientGlow", "Fatness", "SpecularGlow",
            "SpecularWidth", "bDarkLight", "bMeshEnviroMap", "bNoDelete", "bSpecialLit", "bUnlit", "LightCone",
            "LightEffect", "LightPeriod", "LightPhase", "LightRadius", "LightRadiusInner", "LightSource", "MultiSkins",
            "PhysAlpha", "ScaleGlow", "VolumeBrightness", "VolumeFog", "VolumeRadius", "bCollideActors", "LatentFloat",
            "CollisionRadius", "RotationRate", "ExportIndex", "CollisionWidth", "MoveTimer", "ViewRotation",
            "DesiredRotation", "AvgPhysicsTime", "bRotateToDesired", "GroundSpeed", "AccelRate", "Tag", "StandingCount",
            "CutName"
        };
        internal static readonly int[] HotIds = Array.ConvertAll(HotKeys, Id);

        public static int Count => Volatile.Read(ref _count);
        public static string Name(int id) => Volatile.Read(ref _names)[id];

        // Key id; a new key is registered.
        public static int Id(string key)
        {
            if (key is null) throw new ArgumentNullException(nameof(key));
            int ms = RuntimeHelpers.GetHashCode(key) & (8192 - 1);
            Memo m = Volatile.Read(ref _memo[ms]);
            if (m is not null && ReferenceEquals(m.S, key)) return m.Id;
            int id = Probe(key, true);
            Volatile.Write(ref _memo[ms], new Memo(key, id));
            return id;
        }

        // Key id, or -1 if no object has had this key yet.
        public static int Find(string key)
        {
            if (key is null) throw new ArgumentNullException(nameof(key));
            int ms = RuntimeHelpers.GetHashCode(key) & (8192 - 1);
            Memo m = Volatile.Read(ref _memo[ms]);
            if (m is not null && ReferenceEquals(m.S, key)) return m.Id;
            int id = Probe(key, false);
            if (id >= 0) Volatile.Write(ref _memo[ms], new Memo(key, id));
            return id;
        }

        static int Probe(string key, bool create)
        {
            int h = UEPropNameComparer.Compute(key);
            int id = Lookup(Volatile.Read(ref _table), key, h);
            if (id >= 0 || !create) return id;
            lock (_lock)
            {
                Entry[] t = _table;
                id = Lookup(t, key, h);
                if (id >= 0) return id;
                if ((_used + 1) * 2 > t.Length)
                {
                    var nt = new Entry[t.Length * 2];
                    foreach (Entry e in t) if (e is not null) Insert(nt, e);
                    t = nt;
                }
                id = _count;
                if (id == _names.Length)
                {
                    var nn = new string[id * 2];
                    Array.Copy(_names, nn, id);
                    Volatile.Write(ref _names, nn);
                }
                _names[id] = key;
                Volatile.Write(ref _count, id + 1);
                Insert(t, new Entry(key, h, id));
                _used++;
                Volatile.Write(ref _table, t);
                return id;
            }
        }

        static int Lookup(Entry[] t, string key, int h)
        {
            int mask = t.Length - 1;
            for (int i = h & mask; ; i = (i + 1) & mask)
            {
                Entry e = Volatile.Read(ref t[i]);
                if (e is null) return -1;
                if (e.Hash == h && UEPropNameComparer.Instance.Equals(e.Key, key)) return e.Id;
            }
        }

        static void Insert(Entry[] t, Entry e)
        {
            int mask = t.Length - 1;
            int i = e.Hash & mask;
            while (t[i] is not null) i = (i + 1) & mask;
            Volatile.Write(ref t[i], e);
        }

        // UProperty id (bytecode addresses a slot by declaration, not by name).
        static readonly Dictionary<UProperty, int> _propIds = new(UERefComparer<UProperty>.Instance);
        static UProperty[] _props = new UProperty[1024];
        public static int PropId(UProperty p)
        {
            lock (_propIds)
            {
                if (_propIds.TryGetValue(p, out int id)) return id;
                id = _propIds.Count;
                if (id == _props.Length)
                {
                    var np = new UProperty[id * 2];
                    Array.Copy(_props, np, id);
                    Volatile.Write(ref _props, np);
                }
                _props[id] = p;
                _propIds[p] = id;
                return id;
            }
        }
        public static UProperty Prop(int propId) => Volatile.Read(ref _props)[propId];
    }

    public sealed class UEPropLayout
    {
        public readonly UClass Class;      // class layout; null for a struct
        public readonly string Label;      // for diagnostics

        readonly object _lock = new object();
        string[] _keys = new string[16];   // slot -> key
        int[] _keyIds = new int[16];       // slot -> key id
        byte[] _marks = new byte[16];      // slot -> VersionBlind (its key is in UEProps.VersionBlindKeys) | Link (in UEProps.LinkKeys)
        internal const byte VersionBlind = 1, Link = 2;
        int _count;
        int[] _slotByKey = Array.Empty<int>();    // key id -> slot+1
        int[] _slotByProp = Array.Empty<int>();   // UProperty id -> slot+1

        public int SlotCount => Volatile.Read(ref _count);
        public string KeyAt(int slot) => Volatile.Read(ref _keys)[slot];
        public int KeyIdAt(int slot) => Volatile.Read(ref _keyIds)[slot];
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal byte MarksAt(int slot) => Volatile.Read(ref _marks)[slot];

        // Static arrays of a struct layout (function locals `local T X[N]`): slot and
        // declaration. UE1 zeroes the whole frame memory, which for an array means ArrayDim
        // elements; UEProps.MaterializeStaticArrays creates them.
        public (int Slot, UProperty Prop)[] StaticArrays = Array.Empty<(int, UProperty)>();
        // Struct locals other than Vector/Rotator (`local Region R`): slot and the (resolved) struct. UE1 zeroes the
        // frame, so the first member write lands in a zero struct of the DECLARED type; a null local made
        // UEValue.SetStructMember guess the type from the member name (R.X -> Vector, R.W -> Plane, R.H lost: every
        // UWindowFramedWindow client area got height 0). Vector/Rotator stay null: a read coerces to zero and the
        // member-name guess is exact for them. UEProps.MaterializeStaticArrays creates the zero structs.
        public (int Slot, UStruct Struct)[] StructLocals = Array.Empty<(int, UStruct)>();

        // Shadowed-name map of the class (UEObject.ShadowMap); null if nothing is shadowed.
        public readonly System.Collections.Generic.Dictionary<string, string> Shadow;

        UEPropLayout(UClass cls, string label) { Class = cls; Label = label; Shadow = UEObject.ShadowMap(cls); }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int FindSlot(int keyId)
        {
            int[] a = Volatile.Read(ref _slotByKey);
            return (uint)keyId < (uint)a.Length ? a[keyId] - 1 : -1;
        }

        public int SlotForKey(int keyId)
        {
            int s = FindSlot(keyId);
            if (s >= 0) return s;
            lock (_lock) return AddKeyLocked(keyId);
        }

        int AddKeyLocked(int keyId)
        {
            int[] a = _slotByKey;
            if ((uint)keyId < (uint)a.Length && a[keyId] != 0) return a[keyId] - 1;
            int slot = _count;
            if (slot == _keys.Length)
            {
                var nk = new string[slot * 2]; Array.Copy(_keys, nk, slot);
                var ni = new int[slot * 2]; Array.Copy(_keyIds, ni, slot);
                var nb = new byte[slot * 2]; Array.Copy(_marks, nb, slot);
                Volatile.Write(ref _keys, nk);
                Volatile.Write(ref _keyIds, ni);
                Volatile.Write(ref _marks, nb);
            }
            _keys[slot] = UEPropKeys.Name(keyId);
            _keyIds[slot] = keyId;
            bool In(string[] set) => Array.Exists(set, k => UEPropNameComparer.Instance.Equals(k, _keys[slot]));
            _marks[slot] = (byte)((In(UEProps.VersionBlindKeys) ? VersionBlind : 0) | (In(UEProps.LinkKeys) ? Link : 0));
            Volatile.Write(ref _count, slot + 1);
            if (keyId >= a.Length)
            {
                var na = new int[Math.Max(UEPropKeys.Count, keyId + 1) + 64];
                Array.Copy(a, na, a.Length);
                a = na;
            }
            a[keyId] = slot + 1;
            Volatile.Write(ref _slotByKey, a);
            return slot;
        }

        // Slot of the property declared by UProperty `p` (id propId). The key is the same
        // one UEObject.PropKey would give for an object of this class.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int SlotForProp(int propId)
        {
            int[] a = Volatile.Read(ref _slotByProp);
            if ((uint)propId < (uint)a.Length && a[propId] != 0) return a[propId] - 1;
            return ResolveProp(propId);
        }

        int ResolveProp(int propId)
        {
            UProperty p = UEPropKeys.Prop(propId);
            string name = p.Name.ToString();
            string key = UEObject.ShadowKey(Shadow, UEObject.PropDeclClassName(p), name);
            int keyId = UEPropKeys.Id(key);
            lock (_lock)
            {
                int slot = AddKeyLocked(keyId);
                int[] a = _slotByProp;
                if (propId >= a.Length)
                {
                    var na = new int[propId + 256];
                    Array.Copy(a, na, a.Length);
                    a = na;
                }
                a[propId] = slot + 1;
                Volatile.Write(ref _slotByProp, a);
                return slot;
            }
        }

        // ── Layout registry ───────────────────────────────────────────────
        static readonly object _regLock = new object();
        static readonly Dictionary<UClass, UEPropLayout> _byClass = new(UERefComparer<UClass>.Instance);
        // Read without the lock (locals layout of a function's first call); written under it. Not a published copy: that
        // copied every known struct for each new one, most of the VM's cost in a tick that calls much new script.
        static readonly System.Collections.Concurrent.ConcurrentDictionary<UStruct, UEPropLayout> _byStruct = new(UERefComparer<UStruct>.Instance);
        static readonly Dictionary<string, UEPropLayout> _byName = new(StringComparer.OrdinalIgnoreCase);

        // Shared layout for objects with no class and no known struct.
        public static readonly UEPropLayout Loose = new UEPropLayout(null, "<loose>");

        public static UEPropLayout ForClass(UClass cls)
        {
            if (cls is null) return Loose;
            lock (_regLock)
            {
                if (_byClass.TryGetValue(cls, out var l)) return l;
                l = new UEPropLayout(cls, cls.Name);
                // Declarations become slots in chain order from the root, like offsets in
                // object memory, after the hot keys the class has (UEPropKeys.HotKeys); a slot's key is what the
                // string API sees.
                var chain = new List<UClass>();
                for (var c = cls; c != null; c = HP1.Core.UEClassRegistry.Shared.CanonicalSuper(c)) chain.Add(c);
                var props = new List<int>();
                var keys = new HashSet<int>();
                for (int i = chain.Count - 1; i >= 0; i--)
                    foreach (var p in chain[i].EnumerateFields<UProperty>())
                        if (p?.Name != null)
                        {
                            props.Add(UEPropKeys.PropId(p));
                            keys.Add(UEPropKeys.Id(UEObject.ShadowKey(l.Shadow, UEObject.PropDeclClassName(p), p.Name.ToString())));
                        }
                foreach (int id in UEPropKeys.HotIds) if (keys.Contains(id)) l.SlotForKey(id);
                foreach (int id in props) l.SlotForProp(id);
                _byClass[cls] = l;
                return l;
            }
        }

        public static UEPropLayout ForStruct(UStruct st)
        {
            if (st is null) return Loose;
            if (_byStruct.TryGetValue(st, out var hit)) return hit;
            lock (_regLock) return BuildStructLocked(st);
        }

        // ForStruct of many structs (UELevelRuntime.WarmFirstUseCaches: function locals at level load).
        public static void WarmStructs(IEnumerable<UStruct> structs)
        {
            lock (_regLock)
                foreach (UStruct st in structs) if (st is not null) BuildStructLocked(st);
        }

        static UEPropLayout BuildStructLocked(UStruct st)
        {
            if (_byStruct.TryGetValue(st, out var l)) return l;
            l = new UEPropLayout(null, st.Name?.ToString());
            var chain = new List<UStruct>();
            for (UStruct s = st; s != null; s = s.Super as UStruct) chain.Add(s);
            var arrays = new List<(int, UProperty)>();
            var structs = new List<(int, UStruct)>();
            bool isFunc = st is UFunction;
            for (int i = chain.Count - 1; i >= 0; i--)
                foreach (var p in chain[i].EnumerateFields<UProperty>())
                    if (p?.Name != null)
                    {
                        int slot = l.SlotForProp(UEPropKeys.PropId(p));
                        if (p.ArrayDim > 1 && !p.PropertyFlags.HasFlag(UELib.Flags.PropertyFlag.Parm))
                            arrays.Add((slot, p));
                        else if (isFunc && p.ArrayDim == 1 && !p.PropertyFlags.HasFlag(UELib.Flags.PropertyFlag.Parm)
                                 && p is UStructProperty { Struct: UStruct ps }
                                 && !string.Equals(ps.Name, "Vector", StringComparison.OrdinalIgnoreCase)
                                 && !string.Equals(ps.Name, "Rotator", StringComparison.OrdinalIgnoreCase))
                            structs.Add((slot, HP1.UEScript.Render.ShippedLayout.ResolveStruct(ps).Struct ?? ps));
                    }
            if (arrays.Count > 0) l.StaticArrays = arrays.ToArray();
            if (structs.Count > 0) l.StructLocals = structs.ToArray();
            _byStruct[st] = l;
            return l;
        }

        // Struct known only by name (bags the port builds itself: Color, FloatParams,
        // PointRegion...). Members are registered on write.
        public static UEPropLayout ForStructName(string name)
        {
            lock (_regLock)
            {
                if (_byName.TryGetValue(name, out var l)) return l;
                l = new UEPropLayout(null, name);
                _byName[name] = l;
                return l;
            }
        }
    }

    public sealed class UEProps : IEnumerable<KeyValuePair<string, object>>
    {
        // A null value that is PRESENT (the key exists). An empty array cell means the key
        // is absent.
        static readonly object PresentNull = new object();
        static readonly object[] NoValues = Array.Empty<object>();
        static readonly int[] NoOrder = Array.Empty<int>();

        // A float, int, vector or rotator written by a typed Put (below) is kept in the slot's cell, not in a box: _v holds
        // Unboxed for it until someone asks for the value as an object (GetSlot makes the box once and keeps it in _v; the
        // cell stays equal to it). A typed read (F / I / V / R) of such a slot reads the cell. Whatever _v holds that is
        // not Unboxed is the slot's value and the cell is not read. No allocation for a value that only typed code touches.
        static readonly object Unboxed = new object();
        const byte KFloat = 1, KInt = 2, KVector = 3, KRotator = 4;
        struct Cell { public int A, B, C; public byte Kind; }
        Cell[] _c;                 // slot -> cell (null until the first typed write; as long as _v from then on)

        UEPropLayout _layout;
        object[] _v = NoValues;    // slot -> value
        int[] _order = NoOrder;    // present slots in insertion order
        int _n;
        int _version;        // every write: the enumerator's modification check
        int _valueVersion;   // writes that change a value (see Version)

        internal UEObject Of;   // the object these are the values of (null: a call frame, a snapshot)

        public UEProps(UEPropLayout layout) { _layout = layout ?? UEPropLayout.Loose; }

        public UEPropLayout Layout => _layout;
        internal object SlotArray => _v;   // UEPrefetch: its address only

        // Frame-local static arrays (`local float L[3]`): zeroed lists of ArrayDim elements,
        // like object fields (UEObject.ZeroStaticArray). Without them a write `L[i] = x`
        // found no array and was lost (Fluffy.PostBeginPlay: heads got ListenTime = 0).
        internal void MaterializeStaticArrays()
        {
            var arrays = _layout.StaticArrays;
            for (int i = 0; i < arrays.Length; i++)
                SetSlot(arrays[i].Slot, UEObject.ZeroStaticArray(arrays[i].Prop));
            var structs = _layout.StructLocals;
            for (int i = 0; i < structs.Length; i++)
                SetSlot(structs[i].Slot, UEObject.ZeroStructValue(structs[i].Struct));
        }
        public int Count => _n;
        // Bumped by every write that changes a value (SetSlot unless it stores the same value, see SameValue; Remove,
        // Clear, CopyFrom, Rebind always): a cache keyed by it is exact for anything computed from this bag's own values,
        // except SetUnversioned slots. What a value refers to (another bag, an array) is not covered.
        internal int Version => _valueVersion;
        // A value this bag holds changed inside itself (a struct value written in place: UEObject.StoreRegion).
        internal void Touch() => _valueVersion++;

        // Layout change (the object was assigned a class): values move over by key in the
        // previous insertion order.
        internal void Rebind(UEPropLayout layout)
        {
            layout ??= UEPropLayout.Loose;
            if (ReferenceEquals(layout, _layout)) return;
            if (_n == 0) { _layout = layout; _v = NoValues; _c = null; return; }
            var old = _layout; var ov = _v; var oo = _order; int on = _n; var oc = _c;
            _layout = layout; _v = NoValues; _c = null; _order = NoOrder; _n = 0; _version++; _valueVersion++;
            for (int i = 0; i < on; i++)
            {
                int s = oo[i];
                object v = ov[s];
                if (ReferenceEquals(v, Unboxed)) v = BoxOf(oc[s]);
                SetSlot(layout.SlotForKey(old.KeyIdAt(s)), ReferenceEquals(v, PresentNull) ? null : v);
            }
        }

        static object BoxOf(in Cell c) => c.Kind switch
        {
            KFloat => BitConverter.Int32BitsToSingle(c.A),
            KInt => UEInterpreter.Box(c.A),
            KVector => new UEVector(BitConverter.Int32BitsToSingle(c.A), BitConverter.Int32BitsToSingle(c.B), BitConverter.Int32BitsToSingle(c.C)),
            KRotator => new UERotator(c.A, c.B, c.C),
            _ => throw new InvalidOperationException("UEProps: an unboxed slot without a cell"),
        };
        // the slot's value as an object: the box of an unboxed cell is made here, once, and kept
        [MethodImpl(MethodImplOptions.NoInlining)]
        object Materialize(object[] v, int slot)
        {
            object box = BoxOf(_c[slot]);
            v[slot] = box;
            return box;
        }
        // _v[slot] for the bag's own walks (never Unboxed; PresentNull and null as stored)
        object Raw(int slot)
        {
            object o = _v[slot];
            return ReferenceEquals(o, Unboxed) ? Materialize(_v, slot) : o;
        }

        // ── By slot of the current layout ─────────────────────────────────
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool TryGetSlot(int slot, out object value)
        {
            object[] v = _v;
            object o = (uint)slot < (uint)v.Length ? v[slot] : null;
            if (o is null) { value = null; return false; }
            if (ReferenceEquals(o, Unboxed)) o = Materialize(v, slot);
            value = ReferenceEquals(o, PresentNull) ? null : o;
            return true;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public object GetSlot(int slot)
        {
            object[] v = _v;
            object o = (uint)slot < (uint)v.Length ? v[slot] : null;
            if (ReferenceEquals(o, Unboxed)) return Materialize(v, slot);
            return ReferenceEquals(o, PresentNull) ? null : o;
        }

        public void SetSlot(int slot, object value) => SetSlot(slot, value, versioned: true);

        void SetSlot(int slot, object value, bool versioned)
        {
            object[] v = _v;
            if ((uint)slot >= (uint)v.Length)
            {
                var nv = new object[Math.Max(slot + 1, _layout.SlotCount)];
                Array.Copy(v, nv, v.Length);
                _v = v = nv;
                if (_c is not null) Array.Resize(ref _c, nv.Length);
            }
            if (v[slot] is null) Present(slot);
            object old = v[slot], stored = value ?? PresentNull;
            v[slot] = stored;
            _version++;
            if (!versioned) return;
            if (ReferenceEquals(old, Unboxed) ? SameCell(_c[slot], stored) : SameValue(old, stored)) return;
            byte marks = _layout.MarksAt(slot);
            if ((marks & UEPropLayout.VersionBlind) == 0) _valueVersion++;
            if ((marks & UEPropLayout.Link) != 0 && Of is not null)
            {
                if (value is UEObject held) held.HeldBy(Of);
                else if (value is UEObject[] list) foreach (UEObject t in list) t?.HeldBy(Of);
            }
        }

        // a slot becomes present: its place in the insertion order
        void Present(int slot)
        {
            if (_n == _order.Length)
            {
                var no = new int[_n == 0 ? Math.Max(8, _layout.SlotCount) : _n * 2];   // first growth: the layout's size (allocation only)
                Array.Copy(_order, no, _n);
                _order = no;
            }
            _order[_n++] = slot;
        }

        // SameValue of an unboxed cell and a stored object
        static bool SameCell(in Cell c, object b) => c.Kind switch
        {
            KFloat => b is float g && c.A == BitConverter.SingleToInt32Bits(g),
            KInt => b is int j && c.A == j,
            KVector => b is UEVector w && c.A == BitConverter.SingleToInt32Bits(w.x) && c.B == BitConverter.SingleToInt32Bits(w.y) && c.C == BitConverter.SingleToInt32Bits(w.z),
            KRotator => b is UERotator t && c.A == t.Pitch && c.B == t.Yaw && c.C == t.Roll,
            _ => false,
        };
        // SameValue of what a slot holds (a box or an unboxed cell) and a typed value's cell
        bool SameAs(object old, int slot, byte kind, int a, int b, int c)
        {
            if (ReferenceEquals(old, Unboxed)) { ref Cell o = ref _c[slot]; return o.Kind == kind && o.A == a && o.B == b && o.C == c; }
            switch (kind)
            {
                case KFloat: return old is float g && BitConverter.SingleToInt32Bits(g) == a;
                case KInt: return old is int j && j == a;
                case KVector: return old is UEVector w && BitConverter.SingleToInt32Bits(w.x) == a && BitConverter.SingleToInt32Bits(w.y) == b && BitConverter.SingleToInt32Bits(w.z) == c;
                default: return old is UERotator t && t.Pitch == a && t.Yaw == b && t.Roll == c;
            }
        }

        // The typed SetSlot: the same presence, order, Version and write count as SetSlot of the value's box, without the
        // box. Every write drops the slot's box (SetSlot stored a new one each time: the next object read makes a new one).
        void SetCell(int slot, byte kind, int a, int b, int c, bool versioned = true)
        {
            object[] v = _v;
            if ((uint)slot >= (uint)v.Length)
            {
                var nv = new object[Math.Max(slot + 1, _layout.SlotCount)];
                Array.Copy(v, nv, v.Length);
                _v = v = nv;
                if (_c is not null) Array.Resize(ref _c, nv.Length);
            }
            object old = v[slot];
            if (old is null) Present(slot);
            _version++;
            bool same = old is not null && SameAs(old, slot, kind, a, b, c);
            Cell[] cells = _c ??= new Cell[v.Length];
            ref Cell cell = ref cells[slot];
            cell.A = a; cell.B = b; cell.C = c; cell.Kind = kind;
            v[slot] = Unboxed;
            if (!same && versioned && (_layout.MarksAt(slot) & UEPropLayout.VersionBlind) == 0) _valueVersion++;
        }

        // ── Typed access: Put(key, value) is this[key] = value, and F / I / Z / V / R (key) are UEValue.AsFloat / ToInt /
        // ToBool / AsVector3 / AsRotator of Get(key), for every value - without a box where the slot holds a cell.
        // The overloads for the other primitive types keep C#'s choice from converting them (a char or a short would
        // otherwise go to Put(int), a long to Put(float)): they store the value's own box, as this[key] = value does.
        public void Put(int keyId, float v) => SetCell(_layout.SlotForKey(keyId), KFloat, BitConverter.SingleToInt32Bits(v), 0, 0);
        public void Put(int keyId, int v) => SetCell(_layout.SlotForKey(keyId), KInt, v, 0, 0);
        public void Put(int keyId, UEVector v) => SetCell(_layout.SlotForKey(keyId), KVector, BitConverter.SingleToInt32Bits(v.x), BitConverter.SingleToInt32Bits(v.y), BitConverter.SingleToInt32Bits(v.z));
        public void Put(int keyId, UERotator v) => SetCell(_layout.SlotForKey(keyId), KRotator, v.Pitch, v.Yaw, v.Roll);
        public void Put(int keyId, bool v) => SetSlot(_layout.SlotForKey(keyId), UEInterpreter.Box(v));
        public void Put(int keyId, byte v) => SetSlot(_layout.SlotForKey(keyId), UEInterpreter.Box(v));
        public void Put(int keyId, object v) => SetSlot(_layout.SlotForKey(keyId), v);
        public void Put(int keyId, double v) => Put(keyId, (object)v);
        public void Put(int keyId, long v) => Put(keyId, (object)v);
        public void Put(int keyId, ulong v) => Put(keyId, (object)v);
        public void Put(int keyId, uint v) => Put(keyId, (object)v);
        public void Put(int keyId, short v) => Put(keyId, (object)v);
        public void Put(int keyId, ushort v) => Put(keyId, (object)v);
        public void Put(int keyId, sbyte v) => Put(keyId, (object)v);
        public void Put(int keyId, char v) => Put(keyId, (object)v);
        public void Put(string key, float v) => Put(UEPropKeys.Id(key), v);
        public void Put(string key, int v) => Put(UEPropKeys.Id(key), v);
        public void Put(string key, UEVector v) => Put(UEPropKeys.Id(key), v);
        public void Put(string key, UERotator v) => Put(UEPropKeys.Id(key), v);
        public void Put(string key, bool v) => Put(UEPropKeys.Id(key), v);
        public void Put(string key, byte v) => Put(UEPropKeys.Id(key), v);
        public void Put(string key, object v) => Put(UEPropKeys.Id(key), v);
        public void Put(string key, double v) => Put(UEPropKeys.Id(key), (object)v);
        public void Put(string key, long v) => Put(UEPropKeys.Id(key), (object)v);
        public void Put(string key, ulong v) => Put(UEPropKeys.Id(key), (object)v);
        public void Put(string key, uint v) => Put(UEPropKeys.Id(key), (object)v);
        public void Put(string key, short v) => Put(UEPropKeys.Id(key), (object)v);
        public void Put(string key, ushort v) => Put(UEPropKeys.Id(key), (object)v);
        public void Put(string key, sbyte v) => Put(UEPropKeys.Id(key), (object)v);
        public void Put(string key, char v) => Put(UEPropKeys.Id(key), (object)v);
        // The slot's value as the VM's tagged value (UEVal): a cell is read as it is, without making its box (GetSlot makes
        // and keeps one); any other stored value is the same value GetSlot returns. An absent slot and a present null: Null.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public UEVal GetSlotVal(int slot)
        {
            object[] v = _v;
            object o = (uint)slot < (uint)v.Length ? v[slot] : null;
            if (ReferenceEquals(o, Unboxed))
            {
                ref Cell c = ref _c[slot];
                return new UEVal { T = c.Kind == KFloat ? UEValTag.Float : c.Kind == KInt ? UEValTag.Int : c.Kind == KVector ? UEValTag.Vector : UEValTag.Rotator, A = c.A, B = c.B, C = c.C };
            }
            if (o is null || ReferenceEquals(o, PresentNull)) return default;
            return UEVal.FromObject(o);
        }
        // SetSlot(slot, v.ToObject()) without the box: an int / float / vector / rotator goes to the slot's cell (the typed
        // write above: the same presence, order, Version and write count), a bool / byte is its shared box, a reference
        // is stored as it is.
        public void SetSlotVal(int slot, in UEVal v)
        {
            switch (v.T)
            {
                case UEValTag.Null: SetSlot(slot, null); break;
                case UEValTag.Ref: SetSlot(slot, v.O); break;
                case UEValTag.Bool: SetSlot(slot, UEInterpreter.Box(v.A != 0)); break;
                case UEValTag.Byte: SetSlot(slot, UEInterpreter.Box((byte)v.A)); break;
                case UEValTag.Int: SetCell(slot, KInt, v.A, 0, 0); break;
                case UEValTag.Float: SetCell(slot, KFloat, v.A, 0, 0); break;
                case UEValTag.Vector: SetCell(slot, KVector, v.A, v.B, v.C); break;
                default: SetCell(slot, KRotator, v.A, v.B, v.C); break;
            }
        }
        // Get(keyId) / Get(key) / Set(keyId, value) / this[key] = value with a tagged value.
        public UEVal GetVal(int keyId) { int s = _layout.FindSlot(keyId); return s < 0 ? default : GetSlotVal(s); }
        public UEVal GetVal(string key) { int id = UEPropKeys.Find(key); return id < 0 ? default : GetVal(id); }
        public void SetVal(int keyId, in UEVal v) => SetSlotVal(_layout.SlotForKey(keyId), v);
        public void SetVal(string key, in UEVal v) => SetSlotVal(_layout.SlotForKey(UEPropKeys.Id(key)), v);
        // SetUnversioned of an int (the octree's CollisionTag)
        internal void PutUnversioned(int keyId, int v) => SetCell(_layout.SlotForKey(keyId), KInt, v, 0, 0, versioned: false);

        // the slot's cell when the slot holds one of that kind
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        bool CellAt(int keyId, byte kind, out int slot)
        {
            slot = _layout.FindSlot(keyId);
            object[] v = _v;
            return (uint)slot < (uint)v.Length && ReferenceEquals(v[slot], Unboxed) && _c[slot].Kind == kind;
        }
        public float F(int keyId) => CellAt(keyId, KFloat, out int s) ? BitConverter.Int32BitsToSingle(_c[s].A) : s < 0 ? UEValue.AsFloat(null) : UEValue.AsFloat(GetSlot(s));
        public int I(int keyId) => CellAt(keyId, KInt, out int s) ? _c[s].A : s < 0 ? UEValue.ToInt(null) : UEValue.ToInt(GetSlot(s));
        public bool Z(int keyId) { int s = _layout.FindSlot(keyId); return s < 0 ? UEValue.ToBool(null) : UEValue.ToBool(GetSlot(s)); }
        public UEVector V(int keyId)
        {
            if (!CellAt(keyId, KVector, out int s)) return s < 0 ? UEValue.AsVector3(null) : UEValue.AsVector3(GetSlot(s));
            ref Cell c = ref _c[s];
            return new UEVector(BitConverter.Int32BitsToSingle(c.A), BitConverter.Int32BitsToSingle(c.B), BitConverter.Int32BitsToSingle(c.C));
        }
        public UERotator R(int keyId)
        {
            if (!CellAt(keyId, KRotator, out int s)) return s < 0 ? UEValue.AsRotator(null) : UEValue.AsRotator(GetSlot(s));
            ref Cell c = ref _c[s];
            return new UERotator(c.A, c.B, c.C);
        }
        // by name: a name that is no key reads as an absent slot (Get(string) returns null)
        public float F(string key) { int id = UEPropKeys.Find(key); return id < 0 ? UEValue.AsFloat(null) : F(id); }
        public int I(string key) { int id = UEPropKeys.Find(key); return id < 0 ? UEValue.ToInt(null) : I(id); }
        public bool Z(string key) { int id = UEPropKeys.Find(key); return id < 0 ? UEValue.ToBool(null) : Z(id); }
        public UEVector V(string key) { int id = UEPropKeys.Find(key); return id < 0 ? UEValue.AsVector3(null) : V(id); }
        public UERotator R(string key) { int id = UEPropKeys.Find(key); return id < 0 ? UEValue.AsRotator(null) : R(id); }

        // Keys whose value changes do not move Version (every write of them is SetUnversioned): Version's only reader is
        // the frame projection memo (WorldFrameProjector.MemoValid: the actor, its Region and its scale bags), and neither
        // Project nor its helpers read these keys (no PK id, no literal for them in WorldFrame.cs/UESpriteSort/
        // UEGalaxyVoiceMix.AmbientRadius; nothing there enumerates a bag). They change on every tick for most actors
        // (counters of sight, latent sleep, particle age, HP2's script timer; the render's per-frame light tags), which
        // made ~70% of the HP2 hub's projection misses re-project an identical snapshot. Exact names (as keys: a
        // shadowed duplicate's key is not matched and stays versioned). HP1_FRAME_CACHE_VERIFY=1 re-projects every hit.
        internal static readonly string[] VersionBlindKeys =
            { "SightCounter", "LatentFloat", "Age", "fCurrTime", "ExtraTag", "LightingTag", "SpecialTag" };

        // The references ULevel::DestroyActor's level pass looks for: writing one notes the holder on the object (UEObject.HeldBy).
        internal static readonly string[] LinkKeys = { "Owner", "TickParent", "TickParent2", "Touching" };

        // A rewrite of the same value: the same reference (not an array or list: one re-stored after an in-place change
        // is a change), or a boxed scalar/vector/rotator with the same bits (so 0 and -0, or two NaN payloads, are
        // different values). An absent slot (null) never equals a stored one.
        static bool SameValue(object a, object b)
        {
            if (ReferenceEquals(a, b)) return a is not IList;
            if (a is null) return false;
            switch (a)
            {
                case float f: return b is float g && BitConverter.SingleToInt32Bits(f) == BitConverter.SingleToInt32Bits(g);
                case int i: return b is int j && i == j;
                case bool x: return b is bool y && x == y;
                case byte p: return b is byte q && p == q;
                case UEVector u:
                    return b is UEVector w && BitConverter.SingleToInt32Bits(u.x) == BitConverter.SingleToInt32Bits(w.x)
                        && BitConverter.SingleToInt32Bits(u.y) == BitConverter.SingleToInt32Bits(w.y)
                        && BitConverter.SingleToInt32Bits(u.z) == BitConverter.SingleToInt32Bits(w.z);
                case UERotator r: return b is UERotator t && r.Pitch == t.Pitch && r.Yaw == t.Yaw && r.Roll == t.Roll;
                default: return false;
            }
        }

        // ── By key id (C# hot paths keep the id in a static) ──────────────
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public object Get(int keyId)
        {
            int s = _layout.FindSlot(keyId);
            return s < 0 ? null : GetSlot(s);
        }
        public bool TryGetValue(int keyId, out object value)
        {
            int s = _layout.FindSlot(keyId);
            if (s < 0) { value = null; return false; }
            return TryGetSlot(s, out value);
        }
        public void Set(int keyId, object value) => SetSlot(_layout.SlotForKey(keyId), value);
        // A write that does not move Version: only for a value no Version-keyed cache reads (AActor.bTicked, the tick
        // pass guard, which the frame projection does not read; HP1_FRAME_CACHE_VERIFY=1 re-projects every memo hit).
        internal void SetUnversioned(int keyId, object value) => SetSlot(_layout.SlotForKey(keyId), value, versioned: false);

        // ── String API (dictionary-compatible) ────────────────────────────
        public bool TryGetValue(string key, out object value)
        {
            int id = UEPropKeys.Find(key);
            if (id < 0) { value = null; return false; }
            return TryGetValue(id, out value);
        }

        public object Get(string key)
        {
            int id = UEPropKeys.Find(key);
            return id < 0 ? null : Get(id);
        }

        public object this[string key]
        {
            get
            {
                if (!TryGetValue(key, out object v)) throw new KeyNotFoundException($"The given key '{key}' was not present in the dictionary.");
                return v;
            }
            set => SetSlot(_layout.SlotForKey(UEPropKeys.Id(key)), value);
        }

        public bool ContainsKey(string key) => TryGetValue(key, out _);

        public bool Remove(string key)
        {
            int id = UEPropKeys.Find(key);
            if (id < 0) return false;
            int s = _layout.FindSlot(id);
            object[] v = _v;
            if (s < 0 || (uint)s >= (uint)v.Length || v[s] is null) return false;
            v[s] = null;
            int i = Array.IndexOf(_order, s, 0, _n);
            Array.Copy(_order, i + 1, _order, i, _n - i - 1);
            _n--;
            _version++; _valueVersion++;
            return true;
        }

        // Call-frame pool (UEVmPool): the locals bag of a returned call, emptied for the next call's layout. Same
        // observable state as `new UEProps(layout)` (every slot absent, insertion order empty); the arrays are kept,
        // their lengths only decide when SetSlot allocates. Present slots are exactly the first _n of _order.
        internal void ResetForReuse(UEPropLayout layout)
        {
            object[] v = _v;
            for (int i = 0; i < _n; i++) v[_order[i]] = null;
            _n = 0;
            _layout = layout ?? UEPropLayout.Loose;
            _version++; _valueVersion++;
        }

        public void Clear()
        {
            if (_n == 0) return;
            Array.Clear(_v, 0, _v.Length);
            _n = 0;
            _version++; _valueVersion++;
        }

        // Copy of values from another object with the same layout (CloneStruct).
        internal void CopyFrom(UEProps src, Func<object, object> map)
        {
            _layout = src._layout;
            _v = src._v.Length == 0 ? NoValues : new object[src._v.Length];
            _order = src._n == 0 ? NoOrder : new int[src._n];
            _n = src._n;
            for (int i = 0; i < _n; i++)
            {
                int s = src._order[i];
                _order[i] = s;
                object o = src.Raw(s);
                _v[s] = ReferenceEquals(o, PresentNull) ? o : (map(o) ?? PresentNull);
            }
            _c = null;
            _version++; _valueVersion++;
        }

        // `this[key] = map(value)` for every value of `src` in its order; between bags of one layout slot to slot, with no name lookup.
        // `next`: the bag the caller applies right after this one; a value it overwrites is not mapped here, only its place in the order is taken.
        internal void SetAll(UEProps src, Func<object, object> map, UEProps next = null)
        {
            if (!ReferenceEquals(src._layout, _layout))
            {
                foreach (KeyValuePair<string, object> kv in src) this[kv.Key] = map(kv.Value);
                return;
            }
            object[] over = next is not null && ReferenceEquals(next._layout, _layout) ? next._v : NoValues;
            for (int i = 0; i < src._n; i++)
            {
                int s = src._order[i];
                object o = src.Raw(s);
                SetSlot(s, ReferenceEquals(o, PresentNull) || (uint)s < (uint)over.Length && over[s] is not null ? null : map(o));
            }
        }

        public KeyCollection Keys => new KeyCollection(this);

        public Enumerator GetEnumerator() => new Enumerator(this);
        IEnumerator<KeyValuePair<string, object>> IEnumerable<KeyValuePair<string, object>>.GetEnumerator() => GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        public struct Enumerator : IEnumerator<KeyValuePair<string, object>>
        {
            readonly UEProps _p; readonly int _ver; int _i;
            KeyValuePair<string, object> _cur;
            internal Enumerator(UEProps p) { _p = p; _ver = p._version; _i = 0; _cur = default; }
            public bool MoveNext()
            {
                if (_ver != _p._version) throw new InvalidOperationException("Collection was modified; enumeration operation may not execute.");
                if (_i >= _p._n) { _cur = default; return false; }
                int s = _p._order[_i++];
                object o = _p.Raw(s);
                _cur = new KeyValuePair<string, object>(_p._layout.KeyAt(s), ReferenceEquals(o, PresentNull) ? null : o);
                return true;
            }
            public KeyValuePair<string, object> Current => _cur;
            object IEnumerator.Current => _cur;
            public void Reset() { _i = 0; }
            public void Dispose() { }
        }

        public readonly struct KeyCollection : IEnumerable<string>
        {
            readonly UEProps _p;
            internal KeyCollection(UEProps p) { _p = p; }
            public int Count => _p._n;
            public IEnumerator<string> GetEnumerator()
            {
                foreach (var kv in _p) yield return kv.Key;
            }
            IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        }
    }
}

namespace HP1.UEScript
{
    // UEValue.AsFloat / ToInt / ToBool / AsVector3 / AsRotator of o?.GetProp(key): a null object reads as an absent value.
    public static class UEP
    {
        public static float F(UEObject o, int k) => o is null ? UEValue.AsFloat(null) : o.GetF(k);
        public static float F(UEObject o, string k) => o is null ? UEValue.AsFloat(null) : o.GetF(k);
        public static int I(UEObject o, int k) => o is null ? UEValue.ToInt(null) : o.GetI(k);
        public static int I(UEObject o, string k) => o is null ? UEValue.ToInt(null) : o.GetI(k);
        public static bool Z(UEObject o, int k) => o is null ? UEValue.ToBool(null) : o.GetZ(k);
        public static bool Z(UEObject o, string k) => o is null ? UEValue.ToBool(null) : o.GetZ(k);
        public static UEVector V(UEObject o, int k) => o is null ? UEValue.AsVector3(null) : o.GetV(k);
        public static UEVector V(UEObject o, string k) => o is null ? UEValue.AsVector3(null) : o.GetV(k);
        public static UERotator R(UEObject o, int k) => o is null ? UEValue.AsRotator(null) : o.GetR(k);
        public static UERotator R(UEObject o, string k) => o is null ? UEValue.AsRotator(null) : o.GetR(k);
    }
}
