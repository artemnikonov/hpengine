// HP3 (D-93): the emitter objects' state has one owner, the script object (UEObject) — the AEmitter actor and each
// UParticleEmitter object (a level's own, or a class's default subobject: InitProperties copies an object array by pointer
// [HP3 Core UArrayProperty::CopyCompleteValue 0x1014d550, inner without CPF_NeedCtorLink], so every actor that keeps its
// class's Emitters shares those objects). UE2Actor / UE2Emitter / UE2ParticleEmitter are views over it once bound (Obj
// set): a property read or write goes to the object's slot, so what script wrote is what the simulation reads.
// Unbound, a view keeps its fields itself (the emitter judge's standalone objects).
// Kept on the view only (no shipped script reads them; the frame reads them in stage 4): the transient arrays Particles,
// SparkData, HFPoints, LFPoints, HitActors, MeshVertsAndNormals, RibbonPoints and LastSampledPoint (seeded from the object's
// loaded value), and BoundingBox.
// Bound views are made only here (verify_architecture.py), one per object for the object's lifetime.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace HP1.UEScript.Render
{
    public static class UE2EmitterViews
    {
        static readonly ConditionalWeakTable<UEObject, UE2Actor> _actors = new();
        static readonly ConditionalWeakTable<UEObject, UE2ParticleEmitter> _emitters = new();

        // An actor object's view: an AEmitter view for an Emitter, else the plain AActor view.
        public static UE2Actor Actor(UEObject o) => o is null ? null : _actors.GetValue(o, x =>
        {
            UE2Actor v = UEInterpreter.ClassIsA(x.Class, "Emitter") ? new UE2Emitter() : new UE2Actor();
            v.Obj = x;
            return v;
        });
        public static UE2Emitter Emitter(UEObject o) => (UE2Emitter)Actor(o);

        // The emitter classes whose bodies are ported (UE2EmitterLoader.Create)
        public static bool Ported(UELib.Core.UClass c) => c is not null && UEInterpreter.ClassIsA(c, "SpriteEmitter") || UEInterpreter.ClassIsA(c, "MeshEmitter")
            || UEInterpreter.ClassIsA(c, "SparkEmitter") || UEInterpreter.ClassIsA(c, "BeamEmitter") || UEInterpreter.ClassIsA(c, "RibbonEmitter");

        // A UParticleEmitter object's view (by its native class: the five classes with shipped instances).
        public static UE2ParticleEmitter Particle(UEObject o) => o is null ? null : _emitters.GetValue(o, x =>
        {
            UE2ParticleEmitter v = UE2EmitterLoader.Create(x.Class.Name);
            v.Obj = x;
            return v;
        });

        // Original: Engine.dll ?PostLoad@UParticleEmitter@@UAEXXZ [HP3 0x10468ab0] (UObject::PostLoad, then
        // Initialize(MaxParticles) through vtable +0x6c; Initialize's Reset draws InitialDelayRange and AutoResetTimeRange
        // from the game stream [HP3 0x10464540])
        // Original: Engine.dll ?PostLoad@URibbonEmitter@@UAEXXZ [HP3 0x104c1230] (MaxParticles (+0x110) = 1, then the base's)
        public static void PostLoad(UEObject o, IUE2EmitterWorld world)
        {
            UE2ParticleEmitter e = Particle(o);
            e.Env = world;
            if (e is UE2RibbonEmitter) e.MaxParticles = 1;
            e.Initialize(e.MaxParticles);
        }

        // A class's default emitter subobject (its defaults parse to a reference: HGame.SaveBookFX.SpriteEmitter12): one
        // object per path for the process, as the original's loaded object, which InitProperties hands every actor of the
        // class by pointer. The original creates it when the linker loads its class and PostLoads it in that load's EndLoad:
        // the boot replays the load (HP1.Core.UELinkerSim), makes the object at its PostLoad (LoadSubobject, from its
        // package through Load) and draws its PostLoad on the game stream there. An actor that names a subobject no load
        // created stops.
        public static Func<UEResourceRef, UEObject> Load;
        // An emitter's UStaticMesh reference as the vertex stream and box the bodies read (the boot's level assets).
        public static Func<object, IUE2EmitterMesh> MeshOf;
        static readonly Dictionary<string, UEObject> _subobjects = new(StringComparer.OrdinalIgnoreCase);
        public static UEObject Subobject(UEResourceRef r)
        {
            string path = r.ObjectPath ?? throw new UE2EmitterStop($"{r}: an emitter reference without its path");
            lock (_subobjects)
                return _subobjects.TryGetValue(path, out UEObject o) ? o
                    : throw new UE2EmitterStop($"{path}: a class-default emitter object no replayed load created (UELinkerSim)");
        }
        // The linker replay created the object at `path` (the caller PostLoads it on the game stream).
        public static UEObject LoadSubobject(string path)
        {
            lock (_subobjects)
                return _subobjects.TryGetValue(path, out UEObject o) ? o
                    : _subobjects[path] = (Load ?? throw new UE2EmitterStop($"{path}: no loader for class-default emitter objects"))(new UEResourceRef("Object", null, path));
        }
        // `o` is a loaded class-default object (LoadSubobject's), not one made from it
        public static bool IsLoadedSubobject(UEObject o) { lock (_subobjects) return _subobjects.ContainsValue(o); }
        // A new level: the process's class-default emitter objects outlive the levels, so the ones that were given a level's
        // environment (PostLoad, a tick) are given the new one's. The game's one rand() moved there with the load, and a kept
        // environment held the whole old level in memory (~200 MB for every HP3 level left; DECISIONS 2026-12-22).
        public static void Rehome(IUE2EmitterWorld world)
        {
            lock (_subobjects)
                foreach (UEObject o in _subobjects.Values)
                    if (_emitters.TryGetValue(o, out UE2ParticleEmitter e) && e.Env is not null) e.Env = world;
            if (HP1.Core.UELevelRelease.Hold("emitter")) return;
            // ... and the actor that ticked each last (UE2ParticleEmitter.LevelLeft). The same for an emitter object of a
            // package that is not a class default's (the linker's, UEHp3Assets: an actor's Emitters entry of a saved game)
            lock (_subobjects) foreach (UEObject o in _subobjects.Values) UE2ParticleEmitter.LevelLeft(o);
            foreach (UEObject o in UEHp3Assets.Objects())
            {
                if (!UEInterpreter.ClassIsA(o.Class, "ParticleEmitter")) continue;
                if (_emitters.TryGetValue(o, out UE2ParticleEmitter e) && e.Env is not null) e.Env = world;
                UE2ParticleEmitter.LevelLeft(o);
            }
        }
        // The class-default emitter objects, for the poison check's walk (UEHp3Boot.CheckSession).
        internal static UEObject[] Subobjects() { lock (_subobjects) return System.Linq.Enumerable.ToArray(_subobjects.Values); }
        // A new process (the census boots each map from the state after Entry).
        public static void ResetSubobjects() { lock (_subobjects) _subobjects.Clear(); }
        // The linker replay purged the object at `path` and creates it again (UELinkerSim.Recreated): the next load makes a new one.
        public static void ForgetSubobject(string path) { lock (_subobjects) _subobjects.Remove(path); }
    }

    // Property access of a bound emitter view (UEHp3View for the scalars; the struct and array types of the emitter classes).
    public static class UE2EmitterView
    {
        static readonly Func<object, string, object> Member = (v, n) => (v as UEObject)?.Props.Get(n);
        static object Get(UEObject o, int k) => o.Props.Get(k);
        // FRange / FRangeVector as UE2EmitterLoader.ConvertValue reads them (Range: null -> default, else Min and Max as
        // Member reads them, a missing member 0; RangeVector: the Range of each of X, Y, Z), with the member keys held as
        // ids instead of a name lookup per read (the emitters read these per tick).
        static object MemberId(object v, int k) => (v as UEObject)?.Props.Get(k);
        static FRange RangeOf(object v) => v == null ? default : new FRange(UE2EmitterLoader.Fl(MemberId(v, PK.Min)), UE2EmitterLoader.Fl(MemberId(v, PK.Max)));
        public static FRange Range(UEObject o, int k) => RangeOf(Get(o, k));
        public static FRangeVector RangeVector(UEObject o, int k)
        {
            object v = Get(o, k);
            return new FRangeVector { X = RangeOf(MemberId(v, PK.X)), Y = RangeOf(MemberId(v, PK.Y)), Z = RangeOf(MemberId(v, PK.Z)) };
        }
        public static RibbonPoint Ribbon(UEObject o, int k) => UE2EmitterLoader.ConvertValue<RibbonPoint>(Get(o, k), Member);
        public static UEPlane Plane(UEObject o, int k) => UE2EmitterLoader.ConvertValue<UEPlane>(Get(o, k), Member);
        public static List<T> List<T>(UEObject o, int k) => Get(o, k) is null ? new List<T>() : UE2EmitterLoader.ConvertValue<List<T>>(Get(o, k), Member);
        public static string Name(UEObject o, int k) => Get(o, k) is { } v ? v.ToString() : "None";
        public static int Count(UEObject o, int k) => (Get(o, k) as IList)?.Count ?? 0;
        public static UEObject Obj(UE2Actor v) => v is null ? null : v.Obj ?? throw new InvalidOperationException("an unbound emitter view stored into a bound object");
        public static UEObject Obj(UE2ParticleEmitter v) => v is null ? null : v.Obj ?? throw new InvalidOperationException("an unbound emitter view stored into a bound object");
        public static T NotWritten<T>(string what) => throw new NotSupportedException($"HP3 emitter: a write of {what} to a bound object (no ported body writes it)");
        // UStaticMesh data of an emitter's mesh reference (MeshSpawning, UMeshEmitter.StaticMesh): not ported in the level
        public static IUE2EmitterMesh Mesh(UEObject o, int k) => Get(o, k) is not { } r ? null
            : (UE2EmitterViews.MeshOf ?? throw new UE2EmitterStop($"{o.GetProp("Name")}: a UStaticMesh reference and no mesh loader"))(r);
    }

    // AEmitter.Emitters: the object's array seen as views; unbound, a list of its own.
    public sealed class UE2EmitterList : IReadOnlyList<UE2ParticleEmitter>
    {
        readonly UE2Emitter _owner;
        readonly List<UE2ParticleEmitter> _own = new();
        static readonly int K_Emitters = UEHp3View.Key("Emitters");
        public UE2EmitterList(UE2Emitter owner) => _owner = owner;
        IList Store => UEHp3View.Get(_owner.Obj, K_Emitters) as IList;
        public int Count => _owner.Obj is null ? _own.Count : Store?.Count ?? 0;
        public UE2ParticleEmitter this[int i]
        {
            get
            {
                if (_owner.Obj is null) return _own[i];
                IList s = Store;
                // the class-default subobject the defaults name: the loaded object itself, in the actor's array as the original's pointer
                if (s[i] is UEResourceRef r) s[i] = UE2EmitterViews.Subobject(r);
                return UE2EmitterViews.Particle(s[i] as UEObject
                    ?? (s[i] is null ? null : throw new UE2EmitterStop($"{_owner.Obj.GetProp("Name")}.Emitters[{i}]: {s[i].GetType().Name}, not a loaded emitter object")));
            }
        }
        public void Add(UE2ParticleEmitter e) { if (_owner.Obj is null) _own.Add(e); else throw new NotSupportedException("HP3 emitter: Emitters.Add on a bound actor"); }
        public IEnumerator<UE2ParticleEmitter> GetEnumerator() { for (int i = 0; i < Count; i++) yield return this[i]; }
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
