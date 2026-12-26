// HP3 (UE2, D-93 stage 2): the level's actor list and the engine sequences that run script on it — bringing a loaded
// level up for play, SpawnActor, DestroyActor, SetBase, SetZone, SetVolumes, the player login, the actor iterators.
// Ported from the HP3 Engine.dll bodies named in the origin tags (decompile + disassembly; report
// the stage notes (stage2_level.md)). Offsets in comments are HP3 AActor / ALevelInfo offsets.
//
// The UE1 games keep their own sequences (UELevelRuntime): the UE2 bodies differ in order and content, so this is a
// module next to them, not a branch inside them. Events go through the shared ProcessEvent gate (UELifecycle).
//
// Collision, movement and the zone walk are direct calls into the level's world (UEHp3World: the octree, the BSP
// model, MoveActor / FindSpot / CheckEncroachment / FindBase over the actors' views, UEHp3ActorView.cs). What belongs to
// a later stage (anim notifies, Karma, the native Spawned / PostBeginPlay of classes not carried here) is a COUNTED
// seam in Seams, named after the original's body.
using System;
using System.Collections.Generic;
using UELib.Core;
using HP1.UEScript.Render;
using Vector3 = HP1.UEScript.UEVector;

namespace HP1.UEScript
{
    public sealed class UEHp3Level
    {
        public readonly List<UEObject> Actors = new();       // ULevel::Actors (+0x30); null = a destroyed actor's slot
        public readonly UEInterpreter Interp;
        // The level was left (UEHp3Map.Release; its name): the poison check's mark (HP1.Core.UELevelRelease), read by nothing else.
        internal string ReleasedLevel;
        void Poisoned(string what) { if (HP1.Core.UELevelRelease.Poison && ReleasedLevel is not null) HP1.Core.UELevelRelease.Used(ReleasedLevel, what); }
        public UEInput Input;   // the viewport's UInput (UViewport +0x70): the level tick's, its bindings from the user ini
        public readonly UEHp3ActorViews Views = new();       // the octree and tick views of the actors (one owner: the object)
        // FStateFrame.LatentAction (+0x28) of an object: the level tick owns the latent ids (UEHp3LevelTick.LatentId)
        public Func<UEObject, int> LatentActionOf = o => throw new NotSupportedException("HP3: no level tick gives LatentAction");
        public UEHp3World World;
        internal readonly Dictionary<UClass, HashSet<string>> SaveTransients = new(UERefComparer<UClass>.Instance);   // UEHp3Save: the transient property names per class
        public string SaveDir;                               // the port's own HP3 save directory (host-given): GSys SavePath (+0x88) and its copy +0x94
        public Dictionary<int, UEObject> MapObjects;         // the map's exports as loaded (export index -> object; the save names them so)
        public Action<UEObject, int> RestoreHp3Latent;       // a loaded save's LatentAction of a state frame (the level tick takes it)
        // Host stand-ins whose native class is CLASS_Transient while their script stand-in class is not (the save skips them):
        // the viewport, a UWindowsViewport (IMPLEMENT_CLASS flags 8, HP3 WinDrv.dll.c:15077; UViewport 9, UPlayer 0xd, Engine.dll.c:764891 / 767528)
        public readonly HashSet<UEObject> NativeTransient = new(UERefComparer<UEObject>.Instance);
        public System.Func<int> Rand;                        // msvcr70 rand(): the game's one stream (UEHp3Natives sets it; physics' appFrand)
        public readonly Dictionary<string, int> Seams = new(StringComparer.Ordinal);   // counted: bodies of later stages
        // The level's outer, a UPackage: Outer of the map's objects and of spawned actors (ULevel::SpawnActor constructs into
        // Level->GetOuter()), what script reads as `Level.Outer`. Its objects' names are ObjectNames.
        public readonly UEObject Package;
        public string PackageName { get => Package.GetProp("Name")?.ToString(); set => Package.Props.Put("Name", new UEName(value)); }
        public readonly HashSet<string> ObjectNames = new(StringComparer.OrdinalIgnoreCase);   // names taken in that outer
        // The objects of that outer the skin natives look up by name (StaticFindObject(class, ANY_PACKAGE, name) in
        // AActor::CheckColorModifier / SetOpacity): what they constructed, and after a load the save's objects made in play.
        public readonly Dictionary<string, UEObject> NamedMadeObjects = new(StringComparer.OrdinalIgnoreCase);
        public double TimeSeconds;                           // +0xd4 (ULevel::Serialize [HP3 0x10440320] writes it as a float and does not store it back on load)
        public bool InTick;                                  // +0xfc
        public bool Ticked;                                  // +0x100
        // +0xf8 NewlySpawned: the tick's list (UEHp3TickLevel.NewlySpawned); SpawnActor pushes through this (UEHp3LevelTick sets it)
        public Action<UEObject> PushNewlySpawned;
        // SpawnActor binds the new actor to this level (UEHp3LevelTick sets it): an emitter gets its World (the game stream
        // AEmitter::Initialize draws from) at its spawn, so AEmitter::Render [HP3 0x10469960] initializes one spawned after the
        // level tick (a spell's wand emitter spawned by PlayerCalcView's cursor Touch) in that frame, as the original does.
        public Action<UEObject> BindSpawned;
        public int FirstNetRelevantActor, FirstDynamicActor; // +0x10c, +0x108
        public bool HasHash;                                 // +0xf0 != NULL (the octree; made by SetActorCollision)
        public UEHp3Audio Audio;                             // XLevel->Engine->Audio (+0x44, +0x54): null before InitAudio / none
        public UEHp3Projectors Projectors;                   // the level's projector table (its natives); null: none registered

        // GIsRequestingExit: the exe's main loop ends after the iteration that sets it (hppoa 0x1090f2b0); Log is GLog (the host's).
        public bool RequestingExit;
        public Action<string> Log;
        // Original: Core.dll ?appRequestExit@@YAXH@Z [HP3 0x10151770] with Force 0: Logf "appRequestExit(%i)", PostQuitMessage(0)
        // (the exe's message loop then sets GIsRequestingExit too), GIsRequestingExit = 1.
        public void RequestExit()
        {
            Log?.Invoke("appRequestExit(0)");
            RequestingExit = true;
        }

        // Observation only (the boot journal compared with the live original): "S+ class", "S- name", "D+ name", "D- result".
        public Action<string> Journal;
        // An object load in play (execDynamicLoadObject -> StaticLoadObject): the boot runs the linker replay (UELinkerSim), so
        // the emitter objects the load creates are PostLoaded on the game stream at this moment. (package, object name, class name)
        public Action<string, string, string> ObjectLoad;

        // UObject::StaticLoadObject(ObjectClass, NULL, path, NULL, LOAD_NoWarn [| LOAD_Quiet], NULL) as the port holds its result
        // (see execDynamicLoadObject); null = None. Also UObjectProperty::ImportText's fallback (UEObjectConfig.Hp3StaticLoadObject).
        // Original: Core.dll ?StaticLoadObject@UObject@@SAPAV1@PAVUClass@@PAV1@PBG2KPAVUPackageMap@@@Z [HP3 0x10149e40]
        public object StaticLoadObject(string path, UClass objectClass)
        {
            var (cp, cn) = HP1.Core.UEClassRegistry.Shared.Hp3ClassPath(objectClass);
            return StaticLoadObject(path, cp, cn);
        }

        // The same load for a class named by its package and name (an intrinsic class with no script export: UFont).
        public object StaticLoadObject(string path, string cp, string cn)
        {
            var reg = HP1.Core.UEClassRegistry.Shared;
            var got = reg.Hp3StaticLoadObject(path, cp, cn);
            Journal?.Invoke($"# DynamicLoadObject\t{path}\t{cp}\t{cn}\t{(got is { } g ? g.Path + "#" + g.Export : "None")}");   // not compared; tools/hp3/loader_judge.py
            if (got is not { } hit) return null;
            UELib.UExportTableItem e = hit.Table.Exports[hit.Export - 1];
            string pkg = path[..path.IndexOf('.')], name = e.ObjectName.ToString(), cls = e.Class?.ObjectName.ToString() ?? "Class";
            ObjectLoad?.Invoke(pkg, name, cls);
            if (e.Class is null) return reg.Find(pkg, name) is { } c && string.Equals(c.Package?.PackageName, pkg, StringComparison.OrdinalIgnoreCase) ? c
                : throw new System.IO.InvalidDataException($"HP3 DynamicLoadObject: class {hit.Path} is not in the registry");
            var r = new UEResourceRef(cls, name, hit.Path, classPackage: HP1.Core.UEClassRegistry.Hp3ExportClassPackage(e, pkg));
            return string.Equals(cls, "MeshAnimation", StringComparison.OrdinalIgnoreCase) ? UEHp3AnimNatives.MeshAnimationOf(r) : r;
        }

        public UEHp3Level(UEInterpreter interp)
        {
            UEObjectConfig.Hp3StaticLoadObject = StaticLoadObject;   // ponytail: the last level made owns it (one running level per boot)
            UE2Gui.LoadFont = path => StaticLoadObject(path, "Engine", "Font");   // the same owner
            HP1.UEScript.UEPortScriptOverrides.Hp3TouchKept = (mover, touched) => World is null || World.TouchKept(mover, touched);   // the same owner
            Interp = interp;
            Package = new UEObject { Interp = interp, IsPackage = true };
            interp._namesInOuter.Add(Package, ObjectNames);
        }

        public UEObject Info => Actors[0];

        UEHp3World W => World ?? throw new NotSupportedException("HP3 level: no collision world (the loader makes it)");
        public void Seam(string body) { Seams[body] = Seams.GetValueOrDefault(body) + 1; HP1.Core.UEGapJournal.Gap("seam", body); }
        UEOctreeActor View(UEObject a) => Views.Octree(a);
        // The actor light selection's visibility test (FUN_104baae0 [HP3 0x104baf73]): XLevel->SingleLineCheck(Hit, source, end,
        // start, TraceFlags 0x304, no extent) found nothing.
        public bool LightLineClear(UEObject source, Vector3 end, Vector3 start)
            => UEHp3LineCheck.SingleLineCheck(W, UEOctreeCheckResult.Take(1f), View(source), end, start, 0x304, default);

        static bool B(UEObject a, string prop) => a.GetZ(prop);
        static int I(UEObject a, string prop) => a.GetI(prop);
        static bool B(UEObject a, int key) => a.GetZ(key);   // by key id (PK), for the per-tick paths
        static int I(UEObject a, int key) => a.GetI(key);
        static Vector3 Loc(UEObject a) => a.GetV(PK.Location);
        static bool IsA(UEObject a, string cls) => a is not null && UEInterpreter.ClassIsA(a.Class, cls);
        internal static bool NameIsNone(object v)
        {
            string s = v is UEName n ? n.Value : v?.ToString();
            return string.IsNullOrEmpty(s) || s.Equals("None", StringComparison.OrdinalIgnoreCase);
        }
        internal static bool NameEq(object a, object b) =>
            string.Equals(NameIsNone(a) ? "None" : a is UEName x ? x.Value : a.ToString(),
                          NameIsNone(b) ? "None" : b is UEName y ? y.Value : b.ToString(), StringComparison.OrdinalIgnoreCase);
        // a script dynamic array of object references (Touching +0xf0, Attached +0x1dc)
        static List<object> Arr(UEObject a, string prop)
        {
            if (a.GetProp(prop) is List<object> l) return l;
            l = new List<object>();
            a.Props.Put(prop, l);
            return l;
        }
        object Ev(UEObject a, string name, params object[] args) => UELifecycle.CallEventResult(Interp, a, name, args);

        // Original: Engine.dll ?InitExecution@AActor@@UAEXXZ [HP3 0x104d2d30] (UObject::InitExecution + asserts): a fresh
        // state frame, probe mask all ones.
        static void InitExecution(UEObject a) => a.StateFrame = new UEFrame { Object = a, Context = a };

        // Original: Engine.dll ?GetDefaultPhysicsVolume@ALevelInfo@@QAEPAVAPhysicsVolume@@XZ [HP3 0x104339f0]
        public UEObject GetDefaultPhysicsVolume()
        {
            if (Info.GetProp("PhysicsVolume") is UEObject have) return have;
            UClass cls = HP1.Core.UEClassRegistry.Shared.Find("Engine", "DefaultPhysicsVolume");
            UEObject v = SpawnActor(cls, default, default, null, null, false);
            if (!IsA(v, "PhysicsVolume")) throw new InvalidOperationException("PhysicsVolume (UnLevAct.cpp 0x8cf)");
            Info.Props.Put("PhysicsVolume", v);
            v.Props.Put("Priority", -1000000);
            v.Props.Put("bNoDelete", true);
            return v;
        }

        // Original: Engine.dll ?GetPhysicsVolume@ALevelInfo@@QAEPAVAPhysicsVolume@@VFVector@@PAVAActor@@H@Z [HP3 0x10433bb0]
        UEObject GetPhysicsVolume(Vector3 loc, UEObject a, bool useTouch)
        {
            UEObject best = GetDefaultPhysicsVolume();
            if (a.GetProp(PK.Base) is UEObject b && !NameIsNone(a.GetProp(PK.AttachmentBone)) && UEHp3AnimNatives.SkeletalMeshOf(b.GetProp(PK.Mesh)) is not null)
                return b.GetProp(PK.PhysicsVolume) as UEObject ?? best;   // Base->Mesh IsA SkeletalMesh: Base.PhysicsVolume (+0x14c), else the default
            if (!useTouch)
            {
                if (HasHash)
                    // Hash->ActorPointCheck(Mem, Location, extent 0, TraceFlags 8, 0, 0)
                    for (UEOctreeCheckResult c = W.Octree.ActorPointCheck(loc, default, 8, 0, false); c != null; c = c.Next)
                        if (c.Actor.Obj is { } v && IsA(v, "PhysicsVolume") && I(best, PK.Priority) < I(v, PK.Priority)) best = v;
            }
            else
                foreach (object o in Arr(a, "Touching"))
                    if (o is UEObject v && IsA(v, "PhysicsVolume") && I(best, PK.Priority) < I(v, PK.Priority)
                        && Encompasses(v, loc)) best = v;
            return best;
        }

        // Original: Engine.dll ?SetZone@AActor@@UAEXHH@Z [HP3 0x10434f60]
        // Original: Engine.dll ?SetZone@APawn@@UAEXHH@Z [HP3 0x104351b0]
        // Original: Engine.dll ?SetZone@APhysicsVolume@@UAEXHH@Z [HP3 0x1042ebf0]
        // Original: Engine.dll ?SetZone@ALevelInfo@@UAEXHH@Z [HP3 0x1042ed80]
        public void SetZone(UEObject a, bool test, bool forceRefresh)
        {
            if (IsA(a, "LevelInfo")) { a.StoreRegion("Region", Info, -1, 0); return; }
            bool pawn = IsA(a, "Pawn");
            if (!pawn && B(a, PK.bDeleteMe)) return;
            if (forceRefresh) a.StoreRegion("Region", Info, -1, 0);
            var (zone, leaf, number) = W.PointRegion(Loc(a));
            UEObject old = (a.GetProp(PK.Region) as UEObject)?.GetProp(PK.Zone) as UEObject;
            if (!ReferenceEquals(zone, old))
            {
                if (!test) { Ev(old, "ActorLeaving", a); Ev(a, "ZoneChange", zone); }
                a.StoreRegion("Region", zone, leaf, number);
                if (!test) Ev(zone, "ActorEntered", a);
            }
            else a.StoreRegion("Region", zone, leaf, number);
            if (IsA(a, "PhysicsVolume")) { a.Props.Put("PhysicsVolume", a); return; }

            bool useTouch = B(a, PK.bCollideActors) && !test && !forceRefresh;
            UEObject nv = GetPhysicsVolume(Loc(a), a, useTouch);
            UEObject ov = a.GetProp(PK.PhysicsVolume) as UEObject;
            if (!pawn)
            {
                if (test) { a.Props.Put("PhysicsVolume", nv); return; }
                if (ReferenceEquals(nv, ov)) return;
                if (ov is not null) { Ev(ov, "ActorLeavingVolume", a); Ev(a, "PhysicsVolumeChange", nv); }
                a.Props.Put("PhysicsVolume", nv);
                Ev(nv, "ActorEnteredVolume", a);
                return;
            }
            Vector3 head = Loc(a); head.z += Convert.ToSingle(a.GetProp(PK.BaseEyeHeight));
            UEObject nh = GetPhysicsVolume(head, a, useTouch);
            UEObject c = a.GetProp(PK.Controller) as UEObject;
            if (!ReferenceEquals(nv, ov))
            {
                if (!test)
                {
                    if (ov is not null) Ev(ov, "PawnLeavingVolume", a);
                    Ev(a, "PhysicsVolumeChange", nv);
                    if (c is not null) Ev(c, "NotifyPhysicsVolumeChange", nv);
                }
                a.Props.Put("PhysicsVolume", nv);
                if (!test) Ev(nv, "PawnEnteredVolume", a);
            }
            if (!ReferenceEquals(nh, a.GetProp(PK.HeadVolume)))
            {
                if (!test && (c is null || !UEInterpreter.ToBool(Ev(c, "NotifyHeadVolumeChange", nh)))) Ev(a, "HeadVolumeChange", nh);
                a.Props.Put("HeadVolume", nh);
            }
        }

        // Original: Engine.dll ?SetVolumes@AActor@@UAEXXZ [HP3 0x10433860]
        // (ALevelInfo::SetVolumes [HP3 0x1042ddd0] and AVolume::SetVolumes [HP3 0x1042ddb0] are empty.)
        // volumes: the level's Volume actors in the array's order, when the caller asks for many actors at once (BeginPlay's
        // pass: nothing in it spawns or destroys); null: found here.
        public void SetVolumes(UEObject a, List<UEObject> volumes = null)
        {
            if (IsA(a, "LevelInfo") || IsA(a, "Volume")) return;
            foreach (UEObject v in volumes ?? Volumes())
            {
                if (!Encompasses(v, Loc(a))) continue;
                if (B(a, "bCollideActors") && B(v, "bCollideActors")) { Arr(v, "Touching").Add(a); Arr(a, "Touching").Add(v); }
                if (IsA(v, "PhysicsVolume") && I(v, "Priority") > I((UEObject)a.GetProp("PhysicsVolume"), "Priority"))
                    a.Props.Put("PhysicsVolume", v);
            }
        }

        List<UEObject> Volumes()
        {
            var l = new List<UEObject>();
            for (int i = 0; i < Actors.Count; i++) if (IsA(Actors[i], "Volume")) l.Add(Actors[i]);
            return l;
        }

        // Original: Engine.dll ?Encompasses@AVolume@@QAEHVFVector@@@Z [HP3 0x1047cc50]: Brush (+0x264) null -> 0; else
        // Brush->PointCheck (UPrimitive +0x6c) of a fresh FCheckResult (Time 1, Item -1) at the point, extent 0, flags 0,
        // owner the volume; inside when it hits.
        bool Encompasses(UEObject volume, Vector3 point)
        {
            UEOctreeActor v = View(volume);
            if (!v.HasBrush) return false;
            if (v.GetPrimitive() is not { } brush) { Seam("AVolume::Encompasses: brush without a loaded model -> outside"); return false; }
            return brush.PointCheck(UEOctreeCheckResult.Take(1f), v, point, default, 0);
        }

        // Original: Engine.dll ?SetOwner@AActor@@UAEXPAV1@@Z [HP3 0x103e2840]
        public void SetOwner(UEObject a, UEObject owner)
        {
            if (a.GetProp("Owner") is UEObject old) Ev(old, "LostChild", a);
            a.Props.Put("Owner", owner);
            if (owner is not null) Ev(owner, "GainedChild", a);
            a.Props.Put("bNetDirty", true);
        }

        // Original: Engine.dll ?SetBase@AActor@@UAEXPAV1@VFVector@@H@Z [HP3 0x103e5540]
        // Original: Engine.dll ?SetBase@APawn@@UAEXPAVAActor@@VFVector@@H@Z [HP3 0x103e5a40]: Floor (+0x4c8) = NewFloor, then the
        // common body. NewFloor is 0,0,1 at every caller here (execSetBase's default [0x104d10c2..], setPhysics, DestroyActor);
        // AActor::FindBase passes the hit normal.
        public void SetBase(UEObject a, UEObject newBase, bool notifyActor, Vector3? floor = null)
        {
            if (IsA(a, "Pawn")) a.Props.Put("Floor", floor ?? new Vector3(0f, 0f, 1f));
            for (UEObject b = newBase; b is not null; b = b.GetProp(PK.Base) as UEObject)
                if (ReferenceEquals(b, a)) return;                       // a base loop: nothing
            UEObject old = a.GetProp(PK.Base) as UEObject;
            if (!ReferenceEquals(newBase, old))
            {
                if (old is not null && !B(old, PK.bWorldGeometry)) { Arr(old, "Attached").Remove(a); Ev(old, "Detach", a); }
                a.Props.Put("Base", newBase);
                if (newBase is not null && !B(newBase, PK.bWorldGeometry) && NameIsNone(a.GetProp(PK.AttachmentBone)) && !B(a, PK.bOnlyDrawIfAttached))
                {
                    bool hard = B(a, PK.bHardAttach);
                    if (!hard || I(a, PK.Role) == 4)
                    {
                        Vector3 l = Loc(a), bl = Loc(newBase);
                        a.Props.Put("RelativeLocation", new Vector3(l.x - bl.x, l.y - bl.y, l.z - bl.z));
                        UEHp3MoveActor.UpdateRelativeRotation(View(a));
                    }
                    if (hard) View(a).HardRelMatrix = UEHp3MoveActor.HardAttachMatrix(View(a), View(newBase));
                }
                if (a.GetProp(PK.Base) is UEObject nb && !B(nb, PK.bWorldGeometry)) { Arr(nb, "Attached").Add(a); Ev(nb, "Attach", a); }
                if (notifyActor) Ev(a, "BaseChange");
            }
            if ((a.GetProp(PK.Base) is not UEObject cur || B(cur, PK.bWorldGeometry)) && I(Info, PK.NetMode) != 3)
                a.Props.Put("AttachmentBone", new UEName("None"));
        }

        // Original: Engine.dll ?setPhysics@AActor@@UAEXEPAV1@VFVector@@@Z [HP3 0x1047f6e0] (execSetPhysics [HP3 0x1047ab80]
        // passes NewFloor NULL and the normal 0,0,1). A walking-class physics with a NewFloor: SetBase(NewFloor, NewFloorV, 1)
        // (vtable +0xcc) when the base differs, FindBase without one. Physics 12 with a skeletal mesh (LockRootMotion) is
        // refused. Into or out of the Karma physics 13/14 (Karma bodies: the old physics' term FUN_103d4010 / FUN_103d4d70,
        // then KInitActorKarma FUN_103d5e10 [HP3 0x103d5e10]) is refused: no shipped content reaches it (stage6_cutkarma.md census) and SetCollision's Karma part
        // below relies on no actor ever being a Karma body.
        public void SetPhysics(UEObject a, byte newPhysics, UEObject newFloor = null, Vector3 newFloorV = default)
        {
            int old = I(a, "Physics");
            if (old == newPhysics) return;
            if ((old == 12 || newPhysics == 12) && a.GetProp("Mesh") is not null)
                throw new NotSupportedException("HP3 setPhysics into or out of PHYS_RootMotion with a mesh: USkeletalMeshInstance::LockRootMotion is not ported");
            a.Props.Put("Physics", newPhysics);
            if (old is 13 or 14 || newPhysics is 13 or 14) throw new NotSupportedException($"HP3 setPhysics {old} -> {newPhysics}: Karma bodies (KInitActorKarma FUN_103d5e10 and the term FUN_103d4010 / FUN_103d4d70) are not ported");
            if (newPhysics is 1 or 0 or 12 or 5 or 9)
            {
                if (newFloor is null) UEHp3MoveActor.FindBase(W, View(a));
                else if (!ReferenceEquals(a.GetProp("Base"), newFloor)) SetBase(a, newFloor, true, newFloorV);
            }
            else if (a.GetProp("Base") is not null) SetBase(a, null, true);
            if (newPhysics is 0 or 5) { a.Props.Put("Velocity", default(Vector3)); a.Props.Put("Acceleration", default(Vector3)); }
            if (a.GetProp("PhysicsVolume") is UEObject v) Ev(v, "PhysicsChangedFor", a);
        }

        // Original: Engine.dll ?SetCollision@AActor@@QAEXHHH@Z [HP3 0x103e5e00]
        public void SetCollision(UEObject a, bool collide, bool blockActors, bool blockPlayers)
        {
            bool old = B(a, "bCollideActors");
            if (old && HasHash) W.HashRemoveActor(View(a));
            if (old && !collide)
            {
                List<object> touching = Arr(a, "Touching");
                for (int i = 0; i < touching.Count;)
                    if (touching[i] is UEObject t) EndTouch(t, a, false); else i++;
            }
            a.Props.Put("bCollideActors", collide); a.Props.Put("bBlockActors", blockActors); a.Props.Put("bBlockPlayers", blockPlayers);
            if (collide && HasHash) W.HashAddActor(View(a));
            // 0x103e5ee0..: Hash->ActorEncroachmentCheck(Mem, this, Location, Rotation, 0x9f, 0) and BeginTouch of every result
            // that is not the actor, not joined to it (result->IsJoinedTo(this)), not the actor's Level and does not block it
            if (collide && !old && HasHash)
            {
                UEOctreeActor v = View(a);
                for (UEOctreeCheckResult c = W.EncroachingCheck(v, v.Location, v.Rotation, 0x9f); c != null; c = c.Next)
                    if (c.Actor != v && !c.Actor.IsJoinedTo(v) && c.Actor != v.Level && !v.IsBlockedBy(c.Actor)) UEHp3MoveActor.BeginTouch(W, v, c.Actor);
            }
            a.Props.Put("bNetDirty", true);
            // [0x103e5f9a..0x103e6000] bBlockKarma (+0x2ec 0x800), not GIsEditor: switched on under PHYS_Karma / KarmaRagDoll,
            // FUN_103d3e60(this, 1) adds the actor to XLevel's Karma actor list (+0x1188); switched off, FUN_103d3e60(this, 0)
            // removes it and FUN_103bf730 (KFarfield.cpp) drops the contact pairs of its models (KGetActorModels FUN_103bdee0:
            // vtable +0x148 getKModel = KParams->KarmaData, or a ragdoll's skeletal instance +0x2fc; KGoodbyeAffectedPairs).
            // The list holds only PHYS_Karma / KarmaRagDoll actors (FUN_103d3e60 asserts it) and pairs are made only for its
            // members (KUpdateContacts over +0x1188 in FUN_103d34d0); the port refuses every way into those physics (LoadMap,
            // SpawnActor, setPhysics), so the list and the pairs are empty: switching off changes nothing, switching on cannot
            // happen. The bBlockKarma collision models themselves (KInitActorCollision FUN_103d5a50) are Karma-internal.
            if (B(a, "bBlockKarma") && collide && !old && I(a, "Physics") is 13 or 14)
                throw new NotSupportedException("HP3 SetCollision: a Karma body into the Karma actor list (FUN_103d3e60) is not ported");
        }

        // Original: Engine.dll ?SetCollisionSize@AActor@@QAEXMM@Z [HP3 0x103e2330]
        public void SetCollisionSize(UEObject a, float radius, float height)
        {
            bool hashed = B(a, "bCollideActors") && HasHash;
            if (hashed) W.HashRemoveActor(View(a));
            a.Props.Put("CollisionRadius", radius); a.Props.Put("CollisionHeight", height);
            if (hashed) W.HashAddActor(View(a));
            a.Props.Put("bNetDirty", true);
        }

        // The writes of USkeletalMesh::SetAttachmentLocation [HP3 0x104eaac7..0x104eaba0] (the render's, for an actor attached
        // to a bone): out of the collision hash (bCollideActors +0x2ec bit 4 and XLevel->Hash: vtable +0xc), Location (+0x150),
        // Rotation (+0x15c), back in (vtable +8). No touch, encroachment or zone update.
        public void SetAttachmentLocation(UEObject a, Vector3 location, UERotator rotation)
        {
            if (B(a, "bCollideActors") && HasHash) W.HashRemoveActor(View(a));
            a.Props.Put("Location", location);
            a.Props.Put("Rotation", rotation);
            if (B(a, "bCollideActors") && HasHash) W.HashAddActor(View(a));
        }

        // AActor::EndTouch [HP3 0x103e5230]: the body of UEHp3MoveActor.EndTouch, on the views.
        public void EndTouch(UEObject a, UEObject other, bool noNotifySelf)
        {
            if (ReferenceEquals(a, other)) throw new InvalidOperationException("Other!=this (UnActor.cpp 0x74d)");
            UEHp3MoveActor.EndTouch(W, View(a), View(other), noNotifySelf);
        }

        // Original: Engine.dll ?SetAnimNotifys@AActor@@QAEXXZ [HP3 0x1042edd0]
        void SetAnimNotifys(UEObject a)
        {
            if (a.GetProp("AnimNotifys") is List<object> { Count: > 0 } notifies)
                foreach (object n in notifies.ToArray()) UEHp3AnimNatives.AddNotifyObj(a, n is null or UEObject ? (UEObject)n : W.LoadedObject(n), Interp);
            Ev(a, "AddAnimNotifys");
        }

        // The native Spawned() bodies (vtbl+0x94).
        // Original: Engine.dll ?Spawned@AActor@@UAEXXZ [HP3 0x10321430] (empty)
        // Original: Engine.dll ?Spawned@AEmitter@@UAEXXZ [HP3 0x10468e50]
        // Original: Engine.dll ?Spawned@AMover@@UAEXXZ [HP3 0x104570d0]
        // Original: Engine.dll ?Spawned@ANavigationPoint@@UAEXXZ [HP3 0x1045a8d0]
        void NativeSpawned(UEObject a)
        {
            if (IsA(a, "Emitter")) a.Props.Put("DeleteParticleEmitters", true);
            else if (IsA(a, "Mover")) { a.Props.Put("BasePos", a.GetProp("Location")); a.Props.Put("BaseRot", a.GetProp("Rotation")); }
            else if (IsA(a, "NavigationPoint")) { Info.Props.Put("bPathsRebuilt", false); a.Props.Put("bPathsChanged", true); }
            else if (IsA(a, "FluidSurfaceInfo")) FluidInit(a);
            else if (IsA(a, "KActor")) Seam($"native Spawned of {a.Class.Name}");
        }

        // AFluidSurfaceInfo's native state (the grid buffers, origin, box: UE2FluidSurface) by actor. The script-declared
        // members the bodies read or write stay on the object: read in before each body, written back after.
        public readonly Dictionary<UEObject, UE2FluidSurface> Fluids = new();

        // Original: Engine.dll ?GetPrimitive@AFluidSurfaceInfo@@UAEPAVUPrimitive@@XZ [HP3 0x104116c0]: its own
        // UFluidSurfacePrimitive, made on the first call
        readonly Dictionary<UEObject, UEHp3FluidSurfacePrimitive> _fluidPrimitives = new(ReferenceEqualityComparer.Instance);
        public UEOctreePrimitive FluidPrimitive(UEObject a)
            => _fluidPrimitives.TryGetValue(a, out var p) ? p : _fluidPrimitives[a] = new UEHp3FluidSurfacePrimitive(a, () => Fluids.GetValueOrDefault(a));

        // Original: Engine.dll ?PostLoad@AFluidSurfaceInfo@@UAEXXZ [HP3 0x10411460] (AActor::PostLoad, then Init)
        // The boot calls it for the map's loaded fluid actors (Init reads only the actor's own members: no order to keep).
        public void FluidPostLoad() { foreach (UEObject a in Actors) if (IsA(a, "FluidSurfaceInfo")) FluidInit(a); }

        // Original: Engine.dll ?Spawned@AFluidSurfaceInfo@@UAEXXZ [HP3 0x10411630] (Init)
        void FluidInit(UEObject a)
        {
            if (!Fluids.TryGetValue(a, out var f)) Fluids[a] = f = new UE2FluidSurface();
            FluidIn(f, a);
            UE2FluidSurface.Init(f);
            a.Props.Put("FluidXSize", f.FluidXSize); a.Props.Put("FluidYSize", f.FluidYSize);
            a.Props.Put("ClampBitmap", new List<object>(Array.ConvertAll(f.ClampBitmap, x => (object)x)));
        }

        static void FluidIn(UE2FluidSurface f, UEObject a)
        {
            static float Fl(UEObject o, int k) => UEInterpreter.AsFloat(o?.GetProp(k) ?? 0f);
            f.FluidGridType = (byte)I(a, PK.FluidGridType); f.FluidGridSpacing = Fl(a, PK.FluidGridSpacing);
            f.FluidXSize = I(a, PK.FluidXSize); f.FluidYSize = I(a, PK.FluidYSize);
            // FillVertexBuffer's inputs (+0x408 height scale, +0x430..+0x43c texture tiling, +0x48c FluidColor as the dword B, G, R, A)
            f.FluidHeightScale = Fl(a, PK.FluidHeightScale);
            f.UTiles = Fl(a, PK.UTiles); f.UOffset = Fl(a, PK.UOffset); f.VTiles = Fl(a, PK.VTiles); f.VOffset = UEInterpreter.AsFloat(a.GetProp("VOffset") ?? 0f);   // by name: HP2 hgame.u spells it vOffset, a PK id would respell that key
            uint C(string k) => (a.GetProp(PK.FluidColor) as UEObject)?.GetProp(k) is { } v ? (uint)UEInterpreter.ToInt(v) & 0xff : 0;
            f.FluidColor = C("B") | C("G") << 8 | C("R") << 16 | C("A") << 24;
            f.FluidSpeed = Fl(a, PK.FluidSpeed); f.FluidDamping = Fl(a, PK.FluidDamping); f.FluidNoiseFrequency = Fl(a, PK.FluidNoiseFrequency);
            var ns = a.GetProp(PK.FluidNoiseStrength) as UEObject;
            f.FluidNoiseStrength = new FRange(Fl(ns, PK.Min), Fl(ns, PK.Max));
            f.AlphaCurveScale = Fl(a, PK.AlphaCurveScale); f.AlphaHeightScale = Fl(a, PK.AlphaHeightScale); f.AlphaMax = (byte)I(a, PK.AlphaMax);
            if (a.GetProp(PK.ClampBitmap) is not List<object> cb) f.ClampBitmap = Array.Empty<int>();
            else
            {   // refilled in place when the length holds (FluidIn runs every tick; nothing else keeps the array)
                if (f.ClampBitmap.Length != cb.Count) f.ClampBitmap = new int[cb.Count];
                for (int i = 0; i < cb.Count; i++) f.ClampBitmap[i] = UEInterpreter.ToInt(cb[i]);
            }
            f.UpdateRate = Fl(a, PK.UpdateRate); f.RippleVelocityFactor = Fl(a, PK.RippleVelocityFactor); f.WarmUpTime = Fl(a, PK.WarmUpTime);
            f.TimeRollover = Fl(a, PK.TimeRollover); f.bHasWarmedUp = B(a, PK.bHasWarmedUp);
        }

        // IsA(o, "FluidSurfaceOscillator") of the actor in Actors slot i: the answer depends only on the actor's class and the
        // catalogue, so each slot keeps it for the class it was taken for (dropped when the catalogue's Generation moves).
        // FluidTick asks it of every actor of the level for every fluid each tick; ClassIsA's memo hashes two references
        // per question.
        UClass[] _oscClass = Array.Empty<UClass>(); bool[] _oscIs = Array.Empty<bool>();
        HP1.Core.UEClassRegistry _oscReg; int _oscGen;
        bool IsOscillatorAt(int i, UEObject o)
        {
            UClass c = o.Class;
            if (c is null) return false;
            HP1.Core.UEClassRegistry reg = HP1.Core.UEClassRegistry.Shared;
            if (!ReferenceEquals(reg, _oscReg) || reg.Generation != _oscGen) { Array.Clear(_oscClass); _oscReg = reg; _oscGen = reg.Generation; }
            if (i >= _oscClass.Length) { Array.Resize(ref _oscClass, Math.Max(i + 1, Actors.Count)); Array.Resize(ref _oscIs, _oscClass.Length); }
            if (!ReferenceEquals(_oscClass[i], c)) { _oscIs[i] = IsA(o, "FluidSurfaceOscillator"); _oscClass[i] = c; }
            return _oscIs[i];
        }

        // AFluidSurfaceInfo::Tick's own part (UEHp3Tick runs AActor::Tick first). Its rain draws from the game's appRand
        // stream (UpdateSimulation [HP3 0x10412866]: Core appRand, FRange::GetRand): game state, not presentation.
        public void FluidTick(UEObject a, float dt, int tickType, HP1.Core.MsvcRandom rng)
        {
            var f = Fluids.TryGetValue(a, out var s) ? s : throw new InvalidOperationException($"{a.GetProp("Name")}: a FluidSurfaceInfo never PostLoaded / Spawned");
            FluidIn(f, a);
            f.Actor = View(a);
            // UpdateOscillatorList [HP3 0x10410920]: the XLevel's live FluidSurfaceOscillators whose FluidInfo is this
            int osc = 0;
            for (int i = 0; i < Actors.Count; i++)
            {
                UEObject o = Actors[i];
                if (o is not null && IsOscillatorAt(i, o) && !B(o, "bDeleteMe") && ReferenceEquals(o.GetProp("FluidInfo"), a)) osc++;
            }
            // [0x1041322e..0x10413249]: XLevel->Actors(0)->PhysicsDetailLevel (+0x4cc); TimeSeconds of the actor's Level (+0x9c)
            var lv = new UE2FluidLevel
            {
                PhysicsDetail = Info is null ? null : I(Info, "PhysicsDetailLevel"),
                Rng = rng,
                Oscillators = osc,
                TimeSeconds = UEInterpreter.AsFloat((a.GetProp("Level") as UEObject)?.GetProp("TimeSeconds") ?? 0f)
            };
            UE2FluidSurface.Tick(f, dt, tickType, lv);
            a.Props.Put("TimeRollover", f.TimeRollover); a.Props.Put("bHasWarmedUp", f.bHasWarmedUp);
        }

        // The native PostBeginPlay() bodies (vtbl+0x118).
        // Original: Engine.dll ?PostBeginPlay@AActor@@UAEXXZ [HP3 0x1042dd90] (empty)
        // Original: Engine.dll ?PostBeginPlay@AVolume@@UAEXXZ [HP3 0x1054c820] (does nothing with a null DecoList)
        void NativePostBeginPlay(UEObject a)
        {
            if (IsA(a, "Volume")) { if (a.GetProp("DecoList") is not null) Seam("AVolume::PostBeginPlay DecoList"); }
            else if (IsA(a, "SceneManager")) PreparePath(a);   // ?PostBeginPlay@ASceneManager@@UAEXXZ [HP3 0x104cd7b0]: AActor's, then PreparePath
            else if (IsA(a, "SVehicle")) Seam($"native PostBeginPlay of {a.Class.Name}");
        }

        // Original: Engine.dll ?PreparePath@ASceneManager@@QAEXXZ [HP3 0x104cce00]
        // SampleLocations (+0x438) emptied; per action: its SampleLocations (+0x74) emptied, GetSamples of the previous action
        // into the manager's and into the action's; bConstantPathVelocity (+0x68 bit 0) with PathVelocity (+0x6c) != 0
        // (fcomp; test ah, 0x44; jnp: unordered counts as nonzero): Duration (+0x3c) = PathLength (+0x70) / PathVelocity.
        // The editor's SetSceneStartTime (GIsEditor) is not reached in the game.
        static void PreparePath(UEObject sm)
        {
            sm.Props.Put("SampleLocations", new List<object>());
            var actions = sm.GetProp("Actions") as List<object> ?? new List<object>();
            for (int i = 0; i < actions.Count; i++)
            {
                UEObject act = (UEObject)actions[i] ?? throw new InvalidOperationException("PreparePath: a None action (the original faults)");
                act.Props.Put("SampleLocations", new List<object>());
                GetSamples(actions, GetPrevAction(actions, act));
                GetSamples(actions, GetPrevAction(actions, act));
                if (B(act, "bConstantPathVelocity"))
                {
                    float v = act.GetF("PathVelocity");
                    if (v != 0f || float.IsNaN(v)) act.Props.Put("Duration", (float)((double)act.GetF("PathLength") / v));
                }
            }
        }

        // Original: Engine.dll ?GetActionIdx@FMatineeTools@@QAEHPAVASceneManager@@PAVUMatAction@@@Z [HP3 0x10445250]
        static int GetActionIdx(List<object> actions, UEObject act) { for (int i = 0; i < actions.Count; i++) if (ReferenceEquals(actions[i], act)) return i; return -1; }
        // Original: Engine.dll ?GetPrevAction@FMatineeTools@@QAEPAVUMatAction@@PAVASceneManager@@PAV2@@Z [HP3 0x104453f0]
        static UEObject GetPrevAction(List<object> actions, UEObject act) { int i = GetActionIdx(actions, act); return (UEObject)actions[(i < 1 ? actions.Count : i) - 1]; }
        // Original: Engine.dll ?GetNextAction@FMatineeTools@@QAEPAVUMatAction@@PAVASceneManager@@PAV2@@Z [HP3 0x104452e0]
        static UEObject GetNextAction(List<object> actions, UEObject act) { int i = GetActionIdx(actions, act); return (UEObject)actions[i < actions.Count - 1 ? i + 1 : 0]; }

        // Original: Engine.dll ?GetSamples@FMatineeTools@@QAEXPAVASceneManager@@PAVUMatAction@@PAV?$TArray@VFVector@@@@@Z [HP3 0x10445d10]
        // Samples only between two different actions that both have an IntPoint (+0x2c): the Bezier of their points
        // (GetPathStyle, FBezier::Evaluate 100 steps, the next action's PathLength) - not ported: every shipped scene
        // manager's actions have no IntPoint (stage6_cutkarma.md), so nothing is written. The target array is not needed
        // until that branch is.
        static void GetSamples(List<object> actions, UEObject act)
        {
            UEObject next = GetNextAction(actions, act);
            if (act is null || next is null || ReferenceEquals(act, next) || act.GetProp("IntPoint") is null || next.GetProp("IntPoint") is null) return;
            throw new NotSupportedException("FMatineeTools::GetSamples [HP3 0x10445d10]: the Bezier path between two InterpolationPoints is not ported");
        }

        static bool Uninit(UEObject a) => a is not null && !B(a, "bScriptInitialized");

        // The part of LoadMap that brings a loaded level up for play: from the GameInfo spawn to the last per-actor pass.
        // `gameClass` is LoadMap's choice (URL GAME=, LevelInfo.DefaultGameType, the ini's DefaultGame, GameInfo);
        // `detailMode` is LoadMap's too [0x1042095c..]: 2, unless the client's first viewport has a render device, then
        // that device's (+0x40 set: 2, else +0x3c != 0); `login` runs where LoadMap walks the client's viewports (none at
        // game start: the viewport is made after LoadMap, then SpawnPlayActor); `entry` is the "Entry" map test.
        // Original: Engine.dll ?LoadMap@UGameEngine@@UAEPAVULevel@@ABVFURL@@PAVUPendingLevel@@PBV?$TMap@VFString@@V1@@@AAVFString@@@Z [HP3 0x1041c7f0]
        public void BeginPlay(UClass gameClass, string options, byte detailMode, bool entry, Action login)
        {
            if (Info.GetProp("Game") is null)                                             // 0x10420920..0x104209f7
                Info.Props.Put("Game", SpawnActor(gameClass, default, default, null, null, false));
            Info.Props.Put("DetailMode", detailMode);
            bool wasBegun = B(Info, "bBegunPlay");
            if (!wasBegun)
            {
                Info.Props.Put("TimeSeconds", 0f);
                GetDefaultPhysicsVolume().Props.Put("bNoDelete", true);
                for (int i = 0; i < Actors.Count; i++)
                    if (Actors[i] is { } a)
                    {
                        a.Props.Put("LastRenderTime", 0f);
                        Arr(a, "Touching").Clear();
                        a.Props.Put("PhysicsVolume", GetDefaultPhysicsVolume());
                    }
                for (int i = 0; i < Actors.Count; i++) if (Actors[i] is { } a) InitExecution(a);
                Info.Props.Put("bBegunPlay", true);
                Info.Props.Put("bStartup", true);
                Ev((UEObject)Info.GetProp("Game"), "InitGame", options ?? "", "");        // 0x10420e56
                // seven whole-array passes over the live array, each skipping empty slots and bScriptInitialized actors
                for (int i = 0; i < Actors.Count; i++) if (Uninit(Actors[i])) Ev(Actors[i], "PreBeginPlay");
                for (int i = 0; i < Actors.Count; i++) if (Uninit(Actors[i])) Ev(Actors[i], "BeginPlay");
                for (int i = 0; i < Actors.Count; i++) if (Uninit(Actors[i])) SetZone(Actors[i], true, true);
                List<UEObject> volumes = Volumes();
                for (int i = 0; i < Actors.Count; i++) if (Uninit(Actors[i])) SetVolumes(Actors[i], volumes);
                for (int i = 0; i < Actors.Count; i++)
                    if (Uninit(Actors[i]))
                    {
                        Ev(Actors[i], "PostBeginPlay");
                        if (Actors[i] is { } a) NativePostBeginPlay(a);                   // the slot is read again
                    }
                for (int i = 0; i < Actors.Count; i++) if (Uninit(Actors[i])) Ev(Actors[i], "PostNetBeginPlay");
                for (int i = 0; i < Actors.Count; i++) if (Uninit(Actors[i])) Ev(Actors[i], "SetInitialState");
                for (int i = 0; i < Actors.Count; i++)                                    // the attach pass
                {
                    if (Actors[i] is not { } a) continue;
                    if (!NameIsNone(a.GetProp("AttachTag")))
                    {
                        for (int j = 0; j < Actors.Count; j++)
                            if (j != i && Actors[j] is { } o && (NameEq(o.GetProp("Tag"), a.GetProp("AttachTag")) || NameEq(o.GetProp("Name"), a.GetProp("AttachTag"))))
                            { SetBase(a, o, false); break; }
                        continue;
                    }
                    if (B(a, "bCollideWorld") && B(a, "bShouldBaseAtStartup") && I(a, "Physics") is 0 or 5) UEHp3MoveActor.FindBase(W, View(a));
                }
                for (int i = 0; i < Actors.Count; i++)
                    if (Actors[i] is { } a && I(a, "Physics") == 13) throw new NotSupportedException("HP3 LoadMap: Karma init of a PHYS_Karma actor is not ported");
                Info.Props.Put("bStartup", false);
            }
            // A level that has begun play (a ?load save) skips the begin-play passes and takes the level clock from the
            // LevelInfo [0x10420c56 -> 0x104212f2..0x10421303]: TimeSeconds (+0xd4, a double) = Level.TimeSeconds (+0x488)
            else TimeSeconds = Info.GetF("TimeSeconds");
            SortActors();
            login?.Invoke();
            if (!entry) ScreenActorsByGameState();
            foreach (string ev in new[] { "PrePersistentDataRestored", "RestorePersistentData", "PostPersistentDataRestored" })
                for (int i = 0; i < Actors.Count; i++) if (Actors[i] is { } a) Ev(a, ev);
            DetailChange((byte)I(Info, "DetailMode"));                                   // 0x104216fb
            PostLoadGameArg = wasBegun;                                                  // 0x10421805: byte 0x107e9cc9
            for (int i = 0; i < Actors.Count; i++)
                if (Actors[i] is { } a) { Ev(a, "PostLoadGame", wasBegun); SetAnimNotifys(a); }
            FirstTickPending = true;                                                     // 0x10421863: byte 0x107e9cc8 = 1
        }

        // Engine globals LoadMap sets for UGameEngine::Tick's first-tick event: the PostLoadGame argument (bBegunPlay before
        // LoadMap) and "the first engine tick after LoadMap is pending".
        public bool PostLoadGameArg, FirstTickPending;

        // UGameEngine::Tick after the level ticks (GLevel, then GEntry): the first tick after LoadMap raises the viewport
        // actor's OnEnginePreFirstTick(PostLoadGameArg) (0x104233c5..0x104233ed); then, with a viewport, a set
        // PlayerController.bQueuedToSaveGame (+0x85c bit 0x20) is cleared and SaveGame(iSaveSlotID) runs (0x10423407..0x104234b7).
        // After the save: a non-empty AdditionalSaveGameCommand (+0x864) goes to Exec and is emptied, Exec("RestartSounds"),
        // Flush(1), and the engine tick returns (0x104234bd..0x10423531): no client tick, no GTicks++ in that frame.
        // Returns true when the tick returned there. The first-tick byte is cleared at the tick's start (0x10423043); nothing
        // between reads it. Not ported: the "Saving game...(before call)" log line and the save directory's MakeDirectory.
        // Original: Engine.dll ?Tick@UGameEngine@@UAEXM@Z [HP3 thunk 0x1030336e, body 0x10423000]
        public bool EngineTickAfterLevels(UEObject viewportActor)
        {
            bool first = FirstTickPending;
            FirstTickPending = false;
            if (viewportActor is null) return false;
            if (first) Ev(viewportActor, "OnEnginePreFirstTick", PostLoadGameArg);
            if (!B(viewportActor, "bQueuedToSaveGame")) return false;
            viewportActor.Props.Put("bQueuedToSaveGame", false);
            SaveGame(I(viewportActor, "iSaveSlotID"));
            if (viewportActor.GetProp("AdditionalSaveGameCommand") is string cmd && cmd.Length > 0)
            {
                // The only command the script queues (HPHeroController.SaveSlottedGame) is "CopySavedGame <from> <to>".
                if (!UEConsoleCommand.ParseCommand(cmd, "COPYSAVEDGAME", out string rest))
                    throw new NotSupportedException($"HP3 UGameEngine::Tick: Exec of AdditionalSaveGameCommand \"{cmd}\" is not ported");
                CopySavedGame(rest);
                viewportActor.Props.Put("AdditionalSaveGameCommand", "");
            }
            // Exec(L"RestartSounds" [0x10741564], GLog) through the FExec at +0x2c [0x10423510]: UGameEngine::Exec's chain; no HP3
            // executor parses the word (the string is in no other HP3 module and no script package names it), so nothing runs
            UEHp3ActorNatives.EngineExec(Interp, this, "RestartSounds");
            return true;
        }

        // MakeDirectory of SavePath (+0x88) and +0x94 (the same directory without a SAVESLOT= command line: appInit copies
        // +0x88 into +0x94 [HP3 Core 0x10139a3c..]; the port has one, SaveDir), stem "Save"+slot [0x10419215..0x10419242]; the
        // level's script sees LevelAction (+0x5ac) LEVACT_Saving, PreSaveGame then SavePersistentData over the actor array,
        // CleanupDestroyed(1); SavePackage(GLevel->GetOuter(), GLevel, 0, "<SavePath>\<stem>.usa") [0x104193d7] writes the port's
        // body instead (UEHp3Save, D-01); after a write: the hub copies Copy(Dest "<SavePath>\Game<i>.usa", Src
        // "<SavePath>\Save<slot><i>.usa") for i < LevelInfo.HubStackLevel (+0x5a8) [0x10419460..0x104194e6: Dest pushed last],
        // then from that i on every existing Save<slot><i>.usa is deleted [0x104194f0..]; every Mover's SavedPos (+0x788) =
        // (-1,-1,-1), LevelAction back to 0, PostSaveGame over the array. Not ported (no game reader): GConfig->SetInt
        // ("LevelLoadingData", stem, -1) [0x1041944a] into the system ini (no module reads the section; the port does not write the
        // install's ini) and the log lines; PaintProgress (vtbl+0xd8), GWarn's slow task and GCache.Flush draw or cache only.
        // Original: Engine.dll ?SaveGame@UGameEngine@@UAEXH@Z [HP3 thunk 0x10308549, body 0x104191e0]
        public void SaveGame(int slot)
        {
            string dir = SaveDir ?? throw new InvalidOperationException("HP3 SaveGame: no port save directory was given (UEHp3Level.SaveDir)");
            System.IO.Directory.CreateDirectory(dir);
            Info.Props.Put("LevelAction", (byte)2);
            // the run log only (the save line and the slow-tick line): what each part of the save took
            long t = System.Diagnostics.Stopwatch.GetTimestamp();
            var parts = new System.Text.StringBuilder();
            void Phase(string name)
            {
                UESlow.Note("save", name, t);
                parts.Append(parts.Length > 0 ? ", " : "").Append(name).Append(' ').Append(System.Diagnostics.Stopwatch.GetElapsedTime(t).TotalMilliseconds.ToString("F1", System.Globalization.CultureInfo.InvariantCulture));
                t = System.Diagnostics.Stopwatch.GetTimestamp();
            }
            for (int i = 0; i < Actors.Count; i++) if (Actors[i] is { } a) Ev(a, "PreSaveGame");
            for (int i = 0; i < Actors.Count; i++) if (Actors[i] is { } a) Ev(a, "SavePersistentData");
            Phase("events");
            CleanupDestroyed(true);
            Phase("cleanup");
            byte[] body = UEHp3Save.Serialize(this);
            Phase("encode");
            System.IO.File.WriteAllBytes(UEHp3Save.BodyPath(dir, "Save" + slot), body);
            Phase("file");
            Saved?.Invoke(slot, body);
            HP1.Core.UEGapJournal.Mark($"save slot {slot} ({body.Length} bytes; ms: {parts})");
            t = System.Diagnostics.Stopwatch.GetTimestamp();
            int hub = 0;
            for (; hub < I(Info, "HubStackLevel"); hub++)
                CopyFile(UEHp3Save.BodyPath(dir, $"Game{hub}"), UEHp3Save.BodyPath(dir, $"Save{slot}{hub}"));
            for (; ; hub++)
            {
                var stale = new System.IO.FileInfo(UEHp3Save.BodyPath(dir, $"Save{slot}{hub}"));
                if (!stale.Exists || stale.Length < 1) break;
                stale.Delete();
            }
            for (int i = 0; i < Actors.Count; i++)
                if (Actors[i] is { } a && IsA(a, "Mover")) a.Props.Put("SavedPos", new UEVector(-1f, -1f, -1f));
            Info.Props.Put("LevelAction", (byte)0);
            Phase("hub copies");
            for (int i = 0; i < Actors.Count; i++) if (Actors[i] is { } a) Ev(a, "PostSaveGame");
            Phase("events after");
        }

        // Observation: a save's slot and body as written (the save round trip judge, --hp3-boot HP3_SAVE_ROUNDTRIP).
        public Action<int, byte[]> Saved;

        // FFileManager::Copy(Dest, Src, Replace 1, ...) of the port's bodies; a missing source copies nothing (Copy fails).
        static void CopyFile(string dest, string src)
        {
            if (System.IO.File.Exists(src)) System.IO.File.Copy(src, dest, true);
        }

        // UGameEngine::Exec COPYSAVEDGAME [HP3 0x1041a176..0x1041a2fd], after the word: the rest must start with a digit
        // (0x1030c9b9, else nothing), MakeDirectory of +0x88 and +0x94, from = appAtoi(rest), to = appAtoi after the first
        // " " (0x1073a9f0) when a digit follows it (else a log line only); Copy(Dest "<+0x94>\Save<to>.usa", Src
        // "<+0x94>\Save<from>.usa", Replace 1, EvenIfReadOnly 1) [0x1041a2c1..0x1041a2d9]. The log lines are not written.
        // Original: Engine.dll ?Exec@UGameEngine@@UAEHPBGAAVFOutputDevice@@@Z [HP3 0x10419c00]
        public void CopySavedGame(string rest)
        {
            if (rest.Length == 0 || !char.IsAsciiDigit(rest[0])) return;
            string dir = SaveDir ?? throw new InvalidOperationException("HP3 CopySavedGame: no port save directory was given (UEHp3Level.SaveDir)");
            System.IO.Directory.CreateDirectory(dir);
            int from = UEValue.LeadingAtoi(rest), sp = rest.IndexOf(' ');
            if (sp < 0 || sp + 1 >= rest.Length || !char.IsAsciiDigit(rest[sp + 1])) return;
            CopyFile(UEHp3Save.BodyPath(dir, $"Save{UEValue.LeadingAtoi(rest[(sp + 1)..])}"), UEHp3Save.BodyPath(dir, $"Save{from}"));
        }

        // The body's first call (FUN_10496e60, no argument) is not read.
        // Original: Engine.dll ?DetailChange@ULevel@@UAEXW4EDetailMode@@@Z [HP3 0x1043c0b0]
        // Also called by UGameEngine::Init [0x1041c217..0x1041c241] on GLevel after the viewport's SpawnPlayActor and window:
        // mode 2 when the render device's SuperHighDetailActors (+0x40) is set, else 1 when HighDetailActors (+0x3c) is, else 0.
        public void DetailChange(byte mode)
        {
            Info.Props.Put("DetailMode", mode);
            if (Info.GetProp("Game") is UEObject game) Ev(game, "DetailChange");
            for (int i = 0; i < Actors.Count; i++) if (Actors[i] is { } a) a.Props.Put("StaticFilterState", (byte)0);
        }

        // LoadMap's re-sort [HP3 0x104212c0..]: [0], [1], static and not bAlwaysRelevant, static and bAlwaysRelevant,
        // the rest; empty slots dropped; each group keeps its order.
        void SortActors()
        {
            var live = new List<UEObject>();
            for (int i = 2; i < Actors.Count; i++) if (Actors[i] is not null) live.Add(Actors[i]);
            UEObject a0 = Actors[0], a1 = Actors.Count > 1 ? Actors[1] : null;
            Actors.Clear();
            Actors.Add(a0); Actors.Add(a1);
            Actors.AddRange(live.FindAll(a => B(a, "bStatic") && !B(a, "bAlwaysRelevant")));
            FirstNetRelevantActor = Actors.Count;
            Actors.AddRange(live.FindAll(a => B(a, "bStatic") && B(a, "bAlwaysRelevant")));
            FirstDynamicActor = Actors.Count;
            Actors.AddRange(live.FindAll(a => !B(a, "bStatic")));
        }

        // Original: Engine.dll ?ScreenActorsByGameState@ULevel@@QAEXXZ [HP3 0x1043bd60]
        public void ScreenActorsByGameState()
        {
            for (int i = 0; i < Actors.Count; i++) if (Actors[i] is { } a) Ev(a, "FilterForCurrentGameState");
        }

        // AActor::GetCylinderExtent [HP3 0x103218c0] of the class default (SpawnActor's Template, UClass::GetDefaultActor)
        static Vector3 DefaultCylinderExtent(UClass cls)
        {
            float r = UEValue.AsFloat(UEObject.ClassDefaultScalar(cls, "CollisionRadius")), w = UEValue.AsFloat(UEObject.ClassDefaultScalar(cls, "CollisionWidth"));
            bool box = UEInterpreter.ToInt(UEObject.ClassDefaultScalar(cls, "CollideType")) == 1 && w != 0f;
            return new Vector3(r, box ? w : r, UEValue.AsFloat(UEObject.ClassDefaultScalar(cls, "CollisionHeight")));
        }

        // SetActorCollision(1), as LoadMap calls it before play [HP3 0x1041c7f0]: a new octree, then every actor of the list with
        // bCollideActors (0x2ec bit 0x4) added in list order (Hash vtbl+0x8). The editor's DefaultPhysicsVolume purge
        // (GIsEditor) does not run in the game.
        // Original: Engine.dll ?SetActorCollision@ULevel@@UAEXHH@Z [HP3 0x1043c1c0]
        public void SetActorCollision()
        {
            if (HasHash) throw new InvalidOperationException("HP3 SetActorCollision: the octree exists already");
            HasHash = true;
            for (int i = 0; i < Actors.Count; i++)
                if (Actors[i] is { } a && B(a, "bCollideActors")) W.HashAddActor(View(a));
        }

        // Template NULL, bRemoteOwned 0 (what execSpawn and LoadMap pass).
        // Original: Engine.dll ?SpawnActor@ULevel@@QAEPAVAActor@@PAVUClass@@VFName@@VFVector@@VFRotator@@PAV2@HH22@Z [HP3 0x1042f000]
        public UEObject SpawnActor(UClass cls, Vector3 location, UERotator rotation, UEObject owner, UEObject instigator, bool noCollisionFail)
        {
            Poisoned($"SpawnActor {cls?.Name}");
            Journal?.Invoke($"S+ {cls?.Name}");
            UEObject r = SpawnActorBody(cls, location, rotation, owner, instigator, noCollisionFail);
            Journal?.Invoke($"S- {r?.GetProp("Name") ?? "None"}");
            return r;
        }

        UEObject SpawnActorBody(UClass cls, Vector3 location, UERotator rotation, UEObject owner, UEObject instigator, bool noCollisionFail)
        {
            if (cls is null) return null;
            if (HP1.Core.UEClassRegistry.IsImportStub(cls)) cls = HP1.Core.UEClassRegistry.Shared.FindForStub(cls) ?? cls;
            object Def(string n) => UEObject.ClassDefaultScalar(cls, n);
            bool DefB(string n) => UEInterpreter.ToBool(Def(n));
            if ((UEObjectConfig.ClassFlags(cls) & 1u) != 0 || !UEInterpreter.ClassIsA(cls, "Actor")) return null;
            if (DefB("bStatic") || DefB("bNoDelete")) return null;
            if (DefB("bHighDetail") && (I(Info, "DetailMode") == 0 || B(Info, "bDropDetail") || I(Info, "NetMode") == 1)) return null;
            if ((DefB("bCollideWorld") || DefB("bCollideWhenPlacing") && I(Info, "NetMode") != 3) && !noCollisionFail
                && !W.FindSpot(DefaultCylinderExtent(cls), ref location)) return null;

            int slot = Actors.Count;
            var a = new UEObject { Class = cls, Interp = Interp };
            Actors.Add(a);
            a.LoadDefaults();
            a.Props["Name"] = new UEName(UELevelRuntime.MintObjectName(cls.Name, () =>
            {
                int n = Interp.ClassUnique.TryGetValue(cls, out int old) ? old : 0;
                Interp.ClassUnique[cls] = n + 1;
                return n;
            }, ObjectNames));
            a.OuterPath = PackageName;
            a.Props.Put("Outer", Package);
            // Original: Core.dll ?InitProperties@UObject@@SAXPAEHPAVUClass@@0HPAV1@2@Z [HP3 0x10141200] (the ConstructorLink pass, SubobjectRoot = the actor)
            Interp.InstanceSubobjects(a, r => Render.UE2EmitterViews.LoadSubobject(r.ObjectPath));
            // the class's C++ constructor (StaticConstructObject runs it after InitProperties): AHUD's makes the HUD's movies
            if (UEInterpreter.ClassIsA(cls, "HUD")) UEHp3Movie.ConstructHud(a, Interp);
            a.Props.Put("Tag", new UEName(cls.Name));
            a.Props.Put("Region", UEObject.MakeRegion(Info ?? a, -1, 0));
            a.Props.Put("Level", Info ?? a);
            BindSpawned?.Invoke(a);
            a.Props.Put("bTicked", !Ticked);
            if (I(a, "Role") != 4) throw new InvalidOperationException("Actor->Role==ROLE_Authority");
            a.Props.Put("Brush", null);
            a.Props.Put("Location", location);
            a.Props.Put("Rotation", rotation);
            if (B(a, "bCollideActors") && HasHash) W.HashAddActor(View(a));
            a.Props.Put("PhysicsVolume", Info.GetProp("PhysicsVolume"));
            SetOwner(a, owner);
            a.Props.Put("Instigator", instigator);
            if (I(a, "Physics") == 13) throw new NotSupportedException("HP3 SpawnActor: Karma init is not ported");
            InitExecution(a);
            NativeSpawned(a);
            Ev(a, "Spawned");
            Ev(a, "PreBeginPlay");
            if (B(a, "bDeleteMe")) return null;
            Ev(a, "BeginPlay");
            if (B(a, "bDeleteMe")) return null;
            SetZone(a, slot == 0, true);
            if (!noCollisionFail)
            {
                bool hashed = B(a, "bCollideActors") && HasHash;
                if (hashed) W.HashRemoveActor(View(a));
                // ULevel::CheckEncroachment (vtbl+0xc8) at the actor's Location and Rotation, bTouchNotify 1 [0x1042f2b1..]
                if (W.CheckEncroachment(View(a), Loc(a), a.GetR("Rotation"), true)) { DestroyActor(a, false); return null; }
                if (B(a, "bCollideActors") && HasHash) W.HashAddActor(View(a));
            }
            Ev(a, "PostBeginPlay");
            if (B(a, "bDeleteMe")) return null;
            NativePostBeginPlay(a);
            SetAnimNotifys(a);
            Ev(a, "SetInitialState");
            if (a.GetProp("Base") is null && B(a, "bCollideWorld") && B(a, "bShouldBaseAtStartup") && I(a, "Physics") is 0 or 5)
                UEHp3MoveActor.FindBase(W, View(a));
            // InTick (+0xfc): NewlySpawned = new FActorLink(Actor, NewlySpawned) [HP3 0x1042f48c..0x1042f4b8], so the tick's
            // deferred pass ticks an actor spawned after the main loop passed (or during the deferred pass) in the same tick
            if (InTick) (PushNewlySpawned ?? throw new InvalidOperationException("SpawnActor in a tick without the tick's NewlySpawned list"))(a);
            Ev(a, "PostNetBeginPlay");
            return a;
        }

        // Standalone play: the network refusals of step 1 (Role != Authority, a PlayerController with a connection) and the
        // net-driver and demo notifies are not ported; a non-authority actor stops loudly.
        // Original: Engine.dll ?DestroyActor@ULevel@@QAEHPAVAActor@@H@Z [HP3 0x1042f7e0]
        public bool DestroyActor(UEObject a, bool netForce)
        {
            Poisoned($"DestroyActor {a.Class?.Name}");
            Journal?.Invoke($"D+ {a.GetProp("Name")}");
            bool r = DestroyActorBody(a);
            Journal?.Invoke($"D- {(r ? 1 : 0)}");
            return r;
        }

        bool DestroyActorBody(UEObject a)
        {
            if (B(a, "bStatic") || B(a, "bNoDelete")) return false;
            if (B(a, "bDeleteMe")) return true;
            if (I(a, "Role") != 4) throw new NotSupportedException("HP3 DestroyActor: the non-authority branches are not ported");
            int slot = Actors.IndexOf(a);
            a.Props.Put("bPendingDelete", true);
            // [HP3 0x1042f94d..0x1042f96a] GetStateFrame() && StateFrame->StateNode (+0x1c) -> eventEndState. Every object
            // gets a StateFrame in UObject::InitExecution [HP3 Core 0x10140cfd] and FStateFrame::FStateFrame [HP3 Core
            // 0x10103788] sets StateNode = the class, so StateNode is never null: the gate is the probe mask alone (CallEvent).
            Ev(a, "EndState");
            if (B(a, "bDeleteMe")) return true;
            Ev(a, "Destroyed");
            if (a.GetProp("Base") is not null)
            {
                SetBase(a, null, true);
                if (B(a, "bDeleteMe")) return true;
            }
            foreach (object o in Arr(a, "Attached").ToArray())
                if (o is UEObject att)
                {
                    SetBase(att, null, true);
                    if (B(a, "bDeleteMe")) return true;
                }
            foreach (object o in Arr(a, "Touching").ToArray()) if (o is UEObject t && Arr(a, "Touching").Contains(t)) EndTouch(a, t, true);
            if (a.GetProp("Owner") is UEObject owner)
            {
                Ev(owner, "LostChild", a);
                if (B(a, "bDeleteMe")) return true;
            }
            if (B(a, "bCollideActors") && HasHash) W.HashRemoveActor(View(a));
            if (slot < 0 || !ReferenceEquals(Actors[slot], a)) throw new InvalidOperationException("Actors(iActor)==ThisActor");
            Actors[slot] = null;
            a.Props.Put("bDeleteMe", true);
            Audio?.NoteDestroy(a);   // [0x1042fc71..0x1042fc81] Engine->Audio->NoteDestroy (vtable +0xac)
            // [0x1042fc8a] ConditionalDestroy -> the virtual Destroy (UObject vtable +0x28 [HP3 Core 0x10140364]): of the class
            // overrides only AProjector's is ported here (its Detach(1): the projector's render info leaves the surfaces)
            Projectors?.Destroy(a);
            a.Destroyed = true;
            // Outside the editor the actor only joins FirstDeleted (0x1042fc90..0x1042fcb9); CleanupDestroyed(1) is the
            // editor's branch (0x1042fcbe), so references to it stay until a cleanup frees it.
            _deleted.Add(a);
            return true;
        }

        readonly List<UEObject> _deleted = new();            // FirstDeleted (+0xf4)

        // bForce = 0 (ULevel::Tick's call, 0x1043a2d9): CompactActors first, then nothing while fewer than 0x80 actors are
        // pending (0x1042e0a0..0x1042e0c3): until then every reference to a deleted actor stays (Pawn.Controller, Owner).
        // Then every live actor's references to deleted actors become None (UStruct::CleanupDestroyed [HP3 Core 0x1011ebf0]
        // over the class's reference properties) and the deleted objects are freed, which releases their names.
        // Original: Engine.dll ?CleanupDestroyed@ULevel@@UAEXH@Z [HP3 0x1042e050]
        public void CleanupDestroyed(bool force)
        {
            if (!CleanupDestroyedStep(Actors, FirstDynamicActor, _deleted.Count, force, a => B(a, PK.bDeleteMe))) return;
            for (int i = 0; i < Actors.Count; i++)
                if (Actors[i] is { } a) UELevelRuntime.CleanupDestroyedStruct(a, a.Class);
            foreach (UEObject d in _deleted) ObjectNames.Remove(d.GetProp(PK.Name)?.ToString() ?? "");
            _deleted.Clear();
        }

        // The part of CleanupDestroyed outside the editor that decides: CompactActors when !force, then whether the
        // reference cleanup and the frees run (`deleted` actors on FirstDeleted). Shared with tools/hp3/cleanup_judge.py.
        internal static bool CleanupDestroyedStep<T>(List<T> actors, int firstDynamic, int deleted, bool force, Func<T, bool> deleteMe) where T : class
        {
            if (!force) CompactActors(actors, firstDynamic, deleteMe);
            return deleted != 0 && (force || deleted >= 0x80);
        }

        // From iFirstDynamicActor (+0x108) the live actors move down in order; empty slots and bDeleteMe actors (the "Undeleted
        // %s" log line, not written) are dropped, then the tail is removed. The GUndo records are the editor's.
        // Original: Engine.dll ?CompactActors@ULevel@@UAEXXZ [HP3 thunk 0x10302248, body 0x10433ea0]
        static void CompactActors<T>(List<T> actors, int firstDynamic, Func<T, bool> deleteMe) where T : class
        {
            int to = firstDynamic;
            for (int from = firstDynamic; from < actors.Count; from++)
                if (actors[from] is { } a && !deleteMe(a)) actors[to++] = a;
            if (to != actors.Count) actors.RemoveRange(to, actors.Count - to);
        }

        // `player` is the UPlayer (`viewport`: it is a UViewport, a native class with no script declaration); `options` the URL
        // options ("?" + each option); `nameOption` the URL's NAME= option (null: none).
        // Travel [0x104359a0..0x10435f12]: when Login spawned an actor (ULevel Actors.Num() before Login != after SetPlayer), the
        // level's TravelInfo (LoadMap's, UEHp3Travel) entry of GetOption(NAME=, FURL::DefaultName), else in a standalone game
        // (LevelInfo +0x5b4 NetMode 0) the first entry, is accepted (UELevelRuntime.AcceptTravelRecords, shared with HP1/HP2):
        // a Pawn record is the controller's Pawn (+0x3f8), any other is spawned at the pawn's Location / Rotation with it as
        // Owner, bNoCollisionFail; then TravelPreAccept over the accepted actors from the last, Game.AcceptInventory(Pawn),
        // TravelPostAccept from the last, the controller's TravelPostAccept. FURL::DefaultName is not modelled: with no NAME=
        // option and one entry the standalone fallback takes that entry either way; more than one entry stops.
        // Original: Engine.dll ?SpawnPlayActor@ULevel@@QAEPAVAPlayerController@@PAVUPlayer@@W4ENetRole@@ABVFURL@@AAVFString@@@Z [HP3 0x104356a0]
        // Original: Engine.dll ?Init@UGameEngine@@UAEXXZ [HP3 thunk 0x10306037, body not exported: FUN_1041b6f0], the part
        // 0x1041b9c0..0x1041bcea: after Browse("Entry") and the GLevel/GEntry swap, if the engine's loading controller
        // (+0x140) is unset, a PlayerController is spawned in GEntry by ULevel::SpawnActor at the Location/Rotation of the
        // first ALevelLoadingView object (TObjectIterator), or at the origin with a zero rotation when there is none.
        // Called on the Entry level. Template, bNoCollisionFail, bRemoteOwned, Owner, Instigator are all pushed as 0.
        public UEObject SpawnLoadingController()
        {
            // ponytail: Actors order stands in for GObjObjects order; they differ only with two views in Entry (shipped: none)
            UEObject view = Actors.Find(a => IsA(a, "LevelLoadingView"));
            return SpawnActor(HP1.Core.UEClassRegistry.Shared.Find("Engine", "PlayerController"),
                              view is null ? default : Loc(view),
                              view is null ? default : view.GetR("Rotation"), null, null, false);
        }

        // Original: Engine.dll ?Init@UGameEngine@@UAEXXZ [HP3 thunk 0x10306037, body not exported: FUN_1041b6f0], the part
        // 0x1041bcef..0x1041bde3, right after the loading controller: GWorldInfo (engine +0x1a8) = StaticConstructObject of the
        // class StaticLoadClass("ini:Engine.Engine.WorldInfo") (assert "GWorldInfo", UnGame.cpp 0x129); its
        // strDefaultGameState (+0x2c) = Caps(the command line's GAMESTATE=), else Caps(GConfig [URL] DefaultGameState) when
        // the key exists, else untouched ("GameState - no default game state specified"); then GLevel's (still Entry's)
        // LevelInfo.WorldInfo (+0x670) = GWorldInfo. The log lines are not written.
        public static UEObject CreateWorldInfo(UClass worldInfoClass, UEInterpreter interp, string cmdGameState, string iniDefaultGameState, UEObject entryInfo)
        {
            var wi = new UEObject { Class = worldInfoClass ?? throw new System.IO.InvalidDataException("GWorldInfo: no Engine.Engine WorldInfo class"), Interp = interp };
            wi.LoadDefaults();
            if ((cmdGameState ?? iniDefaultGameState) is { } gs) wi.Props.Put("strDefaultGameState", gs.ToUpperInvariant());
            if (entryInfo is not null) entryInfo.Props.Put("WorldInfo", wi);
            return wi;
        }

        // LoadMap right after the new GLevel is set (GIsLoadingLevel back to 0) [HP3 0x1041cdc3..0x1041cdf5]: an empty
        // LevelInfo.LevelEnterText (+0x4e8) becomes URL.Map (not done here: the caller has no URL), and LevelInfo.WorldInfo
        // (+0x670) = GWorldInfo — Entry included (None there while Init has not made it yet).
        // Original: Engine.dll ?LoadMap@UGameEngine@@UAEPAVULevel@@ABVFURL@@PAVUPendingLevel@@PBV?$TMap@VFString@@V1@@@AAVFString@@@Z [HP3 0x1041c7f0]
        public void SetWorldInfo(UEObject worldInfo) => Info.Props.Put("WorldInfo", worldInfo);

        public UEObject SpawnPlayActor(UEObject player, bool viewport, byte remoteRole, string portal, string options, string nameOption = null)
        {
            UEObject game = (UEObject)Info.GetProp("Game");
            int before = Actors.Count;
            if (Ev(game, "Login", portal ?? "", options ?? "", "") is not UEObject pc) return null;
            SetPlayer(pc, player, viewport);
            pc.Props.Put("Role", (byte)4);
            pc.Props.Put("RemoteRole", remoteRole);
            pc.Props.Put("ShowFlags", 0x334cc80c);
            pc.Props.Put("RendMap", 5);
            Ev(game, "PostLogin", pc);
            UEObject pawn = pc.GetProp("Pawn") as UEObject;
            if (pawn is not null) { Ev(pc, "TravelPreAccept"); Ev(pawn, "TravelPreAccept"); }
            var accepted = new List<UEObject>();
            if (pawn is not null && before != Actors.Count && TravelInfo is { Count: > 0 } ti)
            {
                List<UELevelRuntime.TravelActor> records = null;
                if (nameOption is not null) ti.TryGetValue(nameOption, out records);
                if (records is null && nameOption is null && ti.Count > 1)
                    throw new NotSupportedException($"HP3 SpawnPlayActor: {ti.Count} travel entries and no NAME= option (FURL::DefaultName is not modelled)");
                if (records is null && I(Info, "NetMode") == 0) foreach (var kv in ti) { records = kv.Value; break; }
                if (records is not null)
                    accepted = UELevelRuntime.AcceptTravelRecords(records, pawn, "Pawn",
                        rec => SpawnActor(rec.Class, Loc(pawn), pawn.GetR("Rotation"), pawn, null, true),
                        l => Log?.Invoke(l));
            }
            for (int i = accepted.Count - 1; i >= 0; i--) Ev(accepted[i], "TravelPreAccept");
            Ev(game, "AcceptInventory", pawn);
            for (int i = accepted.Count - 1; i >= 0; i--) Ev(accepted[i], "TravelPostAccept");
            Ev(pc, "TravelPostAccept");
            return pc;
        }

        // ULevel::URL (+0x48): LoadMap's URL (not for a ?load: the save's); ULevel::TravelInfo (+0xdc TMap): what LoadMap was
        // given (UEHp3Travel); SetClientTravel: UGameEngine::SetClientTravel of the first viewport (the host's; null: OPEN stops).
        public UEUrl Url;
        public Dictionary<string, List<UELevelRuntime.TravelActor>> TravelInfo;
        public Action<string, bool, int> SetClientTravel;

        // Standalone: no net driver (the net speed lines) and NetMode != NM_Client.
        // Original: Engine.dll ?SetPlayer@APlayerController@@QAEXPAVUPlayer@@@Z [HP3 0x103e3980]
        void SetPlayer(UEObject pc, UEObject player, bool viewport)
        {
            if (player is null) throw new InvalidOperationException("InPlayer!=NULL (UnActor.cpp 0x4d7)");
            if (player.GetProp("Actor") is UEObject prev) prev.Props.Put("Player", null);
            pc.Props.Put("Player", player);
            player.Props.Put("Actor", pc);
            if (viewport) Ev(pc, "InitInputSystem");
        }

        // ── natives ─────────────────────────────────────────────────────────────────────────────────────────────────

        // The actor iterators: one live walk of a list from `start`, class test, then the iterator's own test.
        internal sealed class Walk : UEIterator
        {
            readonly Func<int> _count; readonly Func<int, object> _at; readonly UClass _cls; readonly Func<UEObject, bool> _test;
            int _i;
            public Walk(Func<int> count, Func<int, object> at, int start, UClass cls, Func<UEObject, bool> test)
            { _count = count; _at = at; _i = start; _cls = cls; _test = test; }
            public override bool MoveNext(UEInterpreter interp, UEFrame frame)
            {
                while (_i < _count())
                {
                    if (_at(_i++) is not UEObject o || o.Class is null) continue;
                    if (_cls is not null && !HP1.Core.UEClassRegistry.Shared.IsChildOfClass(o.Class, _cls)) continue;
                    if (_test is not null && !_test(o)) continue;
                    interp.WriteLValue(frame, LoopVar, o);
                    return true;
                }
                interp.WriteLValue(frame, LoopVar, null);
                return false;
            }
        }

        // execTraceActors' loop [HP3 0x104d80b0..0x104d8151]: EVERY result runs the body; Actor / HitLoc / HitNorm are written
        // only when the result's actor IsA(BaseClass) [0x104d80c4] (a non-matching result keeps the previous values); the
        // end of the list writes Actor = None only [0x104d8164]. Out parameters in argument order (Actor, HitLoc, HitNorm).
        sealed class TraceWalk : UEIterator
        {
            readonly List<(UEObject Actor, Vector3 Loc, Vector3 Norm)> _hits; readonly UClass _cls; int _i;
            public TraceWalk(List<(UEObject, Vector3, Vector3)> hits, UClass cls) { _hits = hits; _cls = cls; }
            public override bool MoveNext(UEInterpreter interp, UEFrame frame)
            {
                UELValueRef? a = LoopVar, l = null, n = null;
                if (OutRefs != null)
                {
                    int seen = 0;
                    foreach (UELValueRef? r in OutRefs)
                    {
                        if (!r.HasValue) continue;
                        if (seen == 0) a = r; else if (seen == 1) l = r; else if (seen == 2) n = r;
                        seen++;
                    }
                }
                if (_i < _hits.Count)
                {
                    var h = _hits[_i++];
                    if (h.Actor?.Class is not null && HP1.Core.UEClassRegistry.Shared.IsChildOfClass(h.Actor.Class, _cls))
                    {
                        if (a.HasValue) interp.WriteLValue(frame, a.Value, h.Actor);
                        if (l.HasValue) interp.WriteLValue(frame, l.Value, h.Loc);
                        if (n.HasValue) interp.WriteLValue(frame, n.Value, h.Norm);
                    }
                    return true;
                }
                if (a.HasValue) interp.WriteLValue(frame, a.Value, null);
                return false;
            }
        }

        // The names this module binds for the HP3 profile (UEGameProfile.Natives). GotoState, Enable, Disable, IsA and
        // ClassIsChildOf are the shared Core handlers (UENativesCore): their HP3 Core.dll bodies (execGotoState 0x10127bd0,
        // execEnable 0x10127d00, execDisable 0x10127df0, execIsA 0x101209e0, execClassIsChildOf 0x10127b20) read the same
        // once the probe names are HP3's (UEProbe).
        // execSetRelativeLocation's target [HP3 0x104d6442..0x104d6535]: C = GMath.UnitCoords / BaseRotation, then the x87 order
        // at PC53 (products exact in double, each fstp a float rounding). Judge: tools/hp3/relative_judge.py.
        public static Vector3 RelativeLocationTarget(Vector3 n, Vector3 bl, UERotator br)
        {
            FCoords c = UEHp3MoveActor.Div(UE2Math.Unit, br);
            double nx = n.x, ny = n.y, nz = n.z;
            float x = (float)((float)((float)(c.X.x * nx + bl.x) + c.Y.x * ny) + c.Z.x * nz);
            float y = (float)(c.X.y * nx + bl.y + c.Y.y * ny + c.Z.y * nz);
            float z = (float)((float)((float)((float)(c.X.z * nx) + bl.z) + (float)(c.Y.z * ny)) + (float)(c.Z.z * nz));
            return new Vector3(x, y, z);
        }

        // execSetRelativeRotation's non-hard Base branch [HP3 0x104d6b3f..0x104d6bc9]:
        // ((UnitCoords / NewRotation) * (UnitCoords / BaseRotation).Transpose()).OrthoRotation. Judge: tools/hp3/relative_judge.py.
        // Original: Core.dll ?Transpose@FCoords@@QBE?AV1@XZ [HP3 0x101068c0] (axes; the origin is zero here)
        // Original: Core.dll ??DFCoords@@QBE?AV0@ABV0@@Z [HP3 0x10106db0] (a copy, then *=)
        public static UERotator RelativeRotationTarget(UERotator nr, UERotator br)
        {
            FCoords bc = UEHp3MoveActor.Div(UE2Math.Unit, br);
            var t = new FCoords { X = new Vector3(bc.X.x, bc.Y.x, bc.Z.x), Y = new Vector3(bc.X.y, bc.Y.y, bc.Z.y), Z = new Vector3(bc.X.z, bc.Y.z, bc.Z.z) };
            FCoords r = UE2Math.Mul(UEHp3MoveActor.Div(UE2Math.Unit, nr), t);
            return X87.OrthoRotation(r.X, r.Y, r.Z);
        }

        // GConfig->GetString(Section, Key, ..., file) of the game's ini files ("System", "User"); null when the key is absent.
        public Func<string, string, string, string> Config;

        // The "ini:" / "usr:" prefix of a name StaticLoadObject resolves: the rest up to its last '.' is the section, after
        // it the key, read from the System ini ("ini:") or the User ini ("usr:"); a missing key gives 0 (null here; the
        // throwing caller's ConfigNotFound is not this one's). Names of 0x400 characters and more, and names without '.',
        // are left as they are. The package walk after it is the caller's.
        // Original: Core.dll ?ResolveName@UObject@@CAHAAPAV1@AAPBGHH@Z [HP3 0x10148440] (0x10148490..0x10148573)
        string ResolveConfigName(string name)
        {
            bool ini = name.StartsWith("ini:", StringComparison.OrdinalIgnoreCase), usr = name.StartsWith("usr:", StringComparison.OrdinalIgnoreCase);
            if (!(ini || usr) || name.Length >= 0x400 || !name.Contains('.')) return name;
            string rest = name.Substring(4, Math.Min(name.Length - 4, 0xff));   // appStrncpy(.., 0x100)
            int dot = rest.LastIndexOf('.');
            if (dot <= 0) throw new System.IO.InvalidDataException($"ResolveName: Key && Section ({name})");
            return (Config ?? throw new InvalidOperationException("ResolveName: no game config"))(rest[..dot], rest[(dot + 1)..], ini ? "System" : "User");
        }

        // UGameEngine::Init after the map's LoadMap (Browse), with a client (0x1041bfca..0x1041c187): the InteractionMaster
        // (StaticLoadClass "engine.InteractionMaster", constructed in the transient package), the viewport (the caller's
        // `viewport`: Client->NewViewport), the GUIController and the Console added by the master's script AddInteraction
        // ("ini:Engine.Engine.GUIController", "ini:Engine.Engine.Console", no player), then both interactions' ViewportOwner =
        // the viewport and Viewport.Console = GlobalInteractions(0). A BaseGUIController gets InitializeController
        // (vtbl+0x84: ?InitializeController@UBaseGUIController@@UAEXXZ [HP3 thunk 0x10303edb, body 0x1042c5e0], the script event;
        // GUI.dll's UGUIController imports it and has no override) and becomes Viewport.GUIController.
        // Right after the master is constructed, Client->InteractionMaster (native) = it and InteractionMaster.Client = the
        // engine's Client (0x1041c052..0x1041c061): `client` is the platform's (UGameEngine::Init made it earlier from the
        // ViewportManager class; its Viewports hold `viewport`).
        // Not script state, not ported: UInput::StaticInitInput, DisplayCopyright (empty body), the "no GUIController" log line.
        // Original: Engine.dll ?Init@UGameEngine@@UAEXXZ [HP3 thunk 0x10306037, body not exported: FUN_1041b6f0]
        public UEObject InitInteractionMaster(UClass masterClass, UEObject viewport, UEObject client)
        {
            var im = new UEObject { Class = masterClass ?? throw new System.IO.InvalidDataException("UGameEngine::Init: no engine.InteractionMaster class"), Interp = Interp };
            im.LoadDefaults();
            im.Props.Put("Client", client ?? throw new ArgumentNullException(nameof(client), "UGameEngine::Init: no Client (0x1041c061 reads Engine->Client)"));
            object gc = Ev(im, "AddInteraction", "ini:Engine.Engine.GUIController", null);
            if (gc is UEObject g && IsA(g, "BaseGUIController"))
            {
                Ev(g, "InitializeController");
                viewport.Props.Put("GUIController", g);
            }
            object con = Ev(im, "AddInteraction", "ini:Engine.Engine.Console", null);
            if (con is UEObject c) im.Props.Put("Console", c);
            ((gc as UEObject) ?? throw new NullReferenceException("UGameEngine::Init: no GUIController interaction (0x1041c170 writes through it)")).Props.Put("ViewportOwner", viewport);
            ((con as UEObject) ?? throw new NullReferenceException("UGameEngine::Init: no Console interaction (0x1041c176 writes through it)")).Props.Put("ViewportOwner", viewport);
            viewport.Props.Put("Console", Arr(im, "GlobalInteractions") is { Count: > 0 } gi ? gi[0] : throw new InvalidOperationException("UGameEngine::Init: GlobalInteractions is empty (0x1041c182 reads its first element)"));
            return im;
        }

        public static readonly string[] NativeNames =
        {
            "Spawn", "Destroy", "SetOwner", "AllActors", "DynamicActors", "ChildActors", "BasedActors", "TouchingActors", "TraceActors",
            "AddController", "RemoveController", "AddPawn", "RemovePawn", "SetDrawScale", "SetDrawScale3D", "SetDrawType",
            "Trace", "SetPhysics", "SetBase", "SetCollision", "SetCollisionSize", "Move", "MoveSmooth", "SetLocation", "SetRotation", "SetRelativeLocation", "SetRelativeRotation", "OnlyAffectPawns", "GotoState", "Enable", "Disable", "DynamicLoadObject", "Initialize", "IsA", "ClassIsChildOf", "Copy",
            "PlaySound", "PlayOwnedSound", "ClientHearSound", "GetSoundDuration", "Encompasses", "SaveGameExists", "NeedSAPFont",
            "PlayMusic", "StopMusic", "StopAllMusic", "FindCurrentMusic", "StopSound",
            "FastTrace", "LineOfSightTo", "ReachedDestination", "Pling", "KWDeleteSaveGame", "AddSpecialPawn", "RemoveSpecialPawn", "DetailChange",
        };

        // pairV: the registration of a native written over the VM's tagged values (UENativesCore.PairV).
        public void Register(Action<int, string, UENativeHandler> pair, Action<int, string, UENativeFn> pairV)
        {
            static UEObject Self(UEFrame f) => f.Context ?? f.Object;
            static UClass Cls(object[] args) => args.Length > 0 ? args[0] as UClass : null;
            object ActorsWalk(UEInterpreter interp, object[] args, int start, Func<UEObject, bool> test)
            {
                interp.PendingIterator = new Walk(() => Actors.Count, i => Actors[i], start, Cls(args), test);
                return null;
            }
            // Original: Core.dll ?execCopy@UObject@@QAEXAAUFFrame@@QAX@Z [HP3 0x101206a0]
            // *Result = StaticConstructObject(this->Class, Outer, NAME_None, RF_Public, Template = this, GError, NULL)
            // [HP3 0x10146d20]: StaticAllocateObject [HP3 0x101467b0] (a None Outer is "NotPackaged", an Outer that is not
            // the class's ClassWithin "NotWithin", an abstract class "Abstract" — all to GError, fatal; the name is
            // MakeUniqueObjectName in the Outer; InitProperties from the template; a PerObjectConfig class loads its config),
            // then the class constructor. Not modelled: ObjectFlags (RF_Public, RF_Transient of a CLASS_Transient class)
            // and ClassWithin (the port's VM objects carry neither).
            pair(0, "Copy", (interp, frame, args) =>
            {
                UEObject self = Self(frame);
                if (args.Length == 0 || args[0] is not UEObject outer) throw new InvalidOperationException($"Copy of {self.Class?.Name}: Outer None (NotPackaged, GError)");
                return interp.NewObject(self.Class, outer, null, self)
                    ?? throw new InvalidOperationException($"Copy of {self.Class?.Name}: StaticConstructObject failed (GError)");
            });
            // Original: Engine.dll ?execSpawn@AActor@@QAEXAAUFFrame@@QAX@Z [HP3 0x104d6fa0]
            pair(278, "Spawn", (interp, frame, args) =>
            {
                UEObject self = Self(frame);
                UClass cls = Cls(args);
                Vector3 loc = args.Length > 3 && args[3] is not null ? UEInterpreter.AsVector3(args[3]) : Loc(self);
                UERotator rot = args.Length > 4 && args[4] is not null ? UEInterpreter.AsRotator(args[4]) : self.GetR("Rotation");
                if (cls is null) return null;
                UEObject a = SpawnActor(cls, loc, rot, args.Length > 1 ? args[1] as UEObject : null, self.GetProp("Instigator") as UEObject, false);
                if (a is not null && args.Length > 2 && !NameIsNone(args[2])) a.Props.Put("Tag", args[2] is UEName n ? n : new UEName(args[2].ToString()));
                return a;
            });
            // Original: Engine.dll ?execSetPhysics@AActor@@QAEXAAUFFrame@@QAX@Z [HP3 0x1047ab80]
            pair(3970, "SetPhysics", (interp, frame, args) => { SetPhysics(Self(frame), (byte)UEInterpreter.ToInt(args[0])); return null; });
            // Original: Engine.dll ?execSetBase@AActor@@QAEXAAUFFrame@@QAX@Z [HP3 0x104d1090] (NewFloor defaults to 0,0,1; only APawn::SetBase uses it)
            pair(298, "SetBase", (interp, frame, args) => { SetBase(Self(frame), args.Length > 0 ? args[0] as UEObject : null, true, args.Length > 1 && args[1] is not null ? UEInterpreter.AsVector3(args[1]) : null); return null; });
            // Original: Engine.dll ?execSetCollision@AActor@@QAEXAAUFFrame@@QAX@Z [HP3 0x104d0d60]: an omitted flag keeps its value
            pair(262, "SetCollision", (interp, frame, args) =>
            {
                UEObject self = Self(frame);
                bool Opt(int i, string prop) => args.Length > i && args[i] is not null ? UEInterpreter.ToBool(args[i]) : B(self, prop);
                SetCollision(self, Opt(0, "bCollideActors"), Opt(1, "bBlockActors"), Opt(2, "bBlockPlayers"));
                return null;
            });
            // Original: Engine.dll ?execSetCollisionSize@AActor@@QAEXAAUFFrame@@QAX@Z [HP3 0x104d0f80]: CollisionWidth is written
            // first (before the hash removal), an omitted NewWidth keeps it; the result is always true
            pair(283, "SetCollisionSize", (interp, frame, args) =>
            {
                UEObject self = Self(frame);
                if (args.Length > 2 && args[2] is not null) self.Props.Put("CollisionWidth", UEValue.AsFloat(args[2]));
                SetCollisionSize(self, UEValue.AsFloat(args[0]), UEValue.AsFloat(args[1]));
                return UEInterpreter.Box(true);
            });
            // The movement natives: the ported ULevel bodies on the actor's view (UEHp3MoveActor, UEHp3Physics).
            UEOctreeCheckResult Fresh() => UEOctreeCheckResult.Take(1f);
            // Original: Engine.dll ?execMove@AActor@@QAEXAAUFFrame@@QAX@Z [HP3 0x104d6190]: MoveActor(this, Delta, Rotation, Hit, 0, 0, 0, 0)
            pairV(266, "Move", (interp, frame, args) =>
            {
                UEOctreeActor v = View(Self(frame));
                return UEHp3MoveActor.MoveActor(W, v, UEInterpreter.AsVector3(args[0]), v.Rotation, Fresh(), false, false, false, false);
            });
            // Original: Engine.dll ?execSetLocation@AActor@@QAEXAAUFFrame@@QAX@Z [HP3 0x104d62d0]: FarMoveActor(this, NewLocation, 0, 0, 0)
            pairV(267, "SetLocation", (interp, frame, args) =>
                UEHp3MoveActor.FarMoveActor(W, View(Self(frame)), UEInterpreter.AsVector3(args[0]), false, false, false));
            // Original: Engine.dll ?execSetRotation@AActor@@QAEXAAUFFrame@@QAX@Z [HP3 0x104d6640]: MoveActor(this, 0, NewRotation, Hit, 0, 0, 0, 0)
            pairV(299, "SetRotation", (interp, frame, args) =>
                UEHp3MoveActor.MoveActor(W, View(Self(frame)), default, UEInterpreter.AsRotator(args[0]), Fresh(), false, false, false, false));
            // Original: Engine.dll ?execMoveSmooth@AActor@@QAEXAAUFFrame@@QAX@Z [HP3 0x10486390]: bJustTeleported cleared, moveSmooth
            pairV(3969, "MoveSmooth", (interp, frame, args) =>
            {
                UEOctreeActor v = View(Self(frame));
                v.bJustTeleported = false;
                return UEHp3Physics.MoveSmooth(W, v, UEInterpreter.AsVector3(args[0]));
            });
            // Original: Engine.dll ?execOnlyAffectPawns@AActor@@QAEXAAUFFrame@@QAX@Z [HP3 0x104d0e70]: only with bCollideActors and a
            // changed value: SetCollision(0, ...), bOnlyAffectPawns = B, SetCollision(1, ...); otherwise nothing is written
            pair(0, "OnlyAffectPawns", (interp, frame, args) =>
            {
                UEObject self = Self(frame);
                bool b = UEInterpreter.ToBool(args[0]);
                if (B(self, "bCollideActors") && b != B(self, "bOnlyAffectPawns"))
                {
                    SetCollision(self, false, B(self, "bBlockActors"), B(self, "bBlockPlayers"));
                    self.Props.Put("bOnlyAffectPawns", b);
                    SetCollision(self, true, B(self, "bBlockActors"), B(self, "bBlockPlayers"));
                }
                return null;
            });
            // Original: Engine.dll ?execSetRelativeLocation@AActor@@QAEXAAUFFrame@@QAX@Z [HP3 0x104d6390]
            // AttachmentBone != None: RelativeLocation = NewLocation, true. No Base: nothing (false). Otherwise
            // C = GMath.UnitCoords / Base.Rotation, FarMoveActor(this, Base.Location + C-transformed NewLocation, 0, 0, 1) is the
            // result, then (Base still set) RelativeLocation = Location - Base.Location. No bHardAttach branch in HP3.
            pair(0, "SetRelativeLocation", (interp, frame, args) =>
            {
                UEObject self = Self(frame);
                Vector3 n = UEInterpreter.AsVector3(args[0]);
                if (!NameIsNone(self.GetProp("AttachmentBone"))) { self.Props.Put("RelativeLocation", n); return UEInterpreter.Box(true); }
                if (self.GetProp("Base") is not UEObject b) return UEInterpreter.Box(false);
                Vector3 target = RelativeLocationTarget(n, Loc(b), b.GetR("Rotation"));
                bool r = UEHp3MoveActor.FarMoveActor(W, View(self), target, false, false, true);
                if (self.GetProp("Base") is UEObject b2)
                {
                    Vector3 l = Loc(self), l2 = Loc(b2);
                    self.Props.Put("RelativeLocation", new Vector3(l.x - l2.x, l.y - l2.y, l.z - l2.z));
                }
                return UEInterpreter.Box(r);
            });
            // Original: Engine.dll ?execSetRelativeRotation@AActor@@QAEXAAUFFrame@@QAX@Z [HP3 0x104d67b0]
            // AttachmentBone != None: RelativeRotation = NewRotation, true. A Base (not bHardAttach, or bBlockActors /
            // bBlockPlayers set: +0x2ec & 0x30): NewRotation = ((UnitCoords / NewRotation) * (UnitCoords / Base.Rotation).Transpose()).OrthoRotation.
            // Then MoveActor(this, 0, NewRotation, Hit, 0, 0, 0, 0) is the result (no Base: NewRotation as given).
            pair(0, "SetRelativeRotation", (interp, frame, args) =>
            {
                UEObject self = Self(frame);
                UERotator nr = UEInterpreter.AsRotator(args[0]);
                if (!NameIsNone(self.GetProp("AttachmentBone"))) { self.Props.Put("RelativeRotation", nr); return UEInterpreter.Box(true); }
                if (self.GetProp("Base") is UEObject b)
                {
                    if (B(self, "bHardAttach") && !B(self, "bBlockActors") && !B(self, "bBlockPlayers"))
                        throw new NotSupportedException("HP3 SetRelativeRotation: the bHardAttach matrix branch [0x104d6896..0x104d6b3a] is not ported");
                    nr = RelativeRotationTarget(nr, b.GetR("Rotation"));
                }
                UEOctreeActor v = View(self);
                return UEInterpreter.Box(UEHp3MoveActor.MoveActor(W, v, default, nr, Fresh(), false, false, false, false));
            });
            // Original: Engine.dll ?execDestroy@AActor@@QAEXAAUFFrame@@QAX@Z [HP3 0x104d7250]
            pair(279, "Destroy", (interp, frame, args) => UEInterpreter.Box(DestroyActor(Self(frame), false)));
            // Original: Engine.dll ?execSetOwner@AActor@@QAEXAAUFFrame@@QAX@Z [HP3 0x104d1520]
            pair(272, "SetOwner", (interp, frame, args) => { SetOwner(Self(frame), args.Length > 0 ? args[0] as UEObject : null); return null; });
            // Original: Engine.dll ?execAllActors@AActor@@QAEXAAUFFrame@@QAX@Z [HP3 0x104d72c0]
            pair(304, "AllActors", (interp, frame, args) =>
            {
                object tag = args.Length > 2 ? args[2] : null;
                return ActorsWalk(interp, args, 0, NameIsNone(tag) ? null : a => NameEq(a.GetProp("Tag"), tag));
            });
            // Original: Engine.dll ?execDynamicActors@AActor@@QAEXAAUFFrame@@QAX@Z [HP3 0x104d7530]
            pair(313, "DynamicActors", (interp, frame, args) =>
            {
                object tag = args.Length > 2 ? args[2] : null;
                return ActorsWalk(interp, args, FirstDynamicActor, NameIsNone(tag) ? null : a => NameEq(a.GetProp("Tag"), tag));
            });
            // Original: Engine.dll ?execChildActors@AActor@@QAEXAAUFFrame@@QAX@Z [HP3 0x104d77b0]
            pair(305, "ChildActors", (interp, frame, args) =>
            {
                UEObject self = Self(frame);
                return ActorsWalk(interp, args, 0, a =>
                {
                    for (UEObject o = a; o is not null; o = o.GetProp("Owner") as UEObject) if (ReferenceEquals(o, self)) return true;
                    return false;
                });
            });
            // Original: Engine.dll ?execBasedActors@AActor@@QAEXAAUFFrame@@QAX@Z [HP3 0x104d79e0]
            pair(306, "BasedActors", (interp, frame, args) =>
            {
                UEObject self = Self(frame);
                return ActorsWalk(interp, args, 0, a => ReferenceEquals(a.GetProp("Base"), self));
            });
            // Original: Engine.dll ?execTouchingActors@AActor@@QAEXAAUFFrame@@QAX@Z [HP3 0x104d7c00]
            pair(307, "TouchingActors", (interp, frame, args) =>
            {
                List<object> t = Arr(Self(frame), "Touching");
                interp.PendingIterator = new Walk(() => t.Count, i => t[i], 0, Cls(args), null);
                return null;
            });
            // Original: Engine.dll ?execTraceActors@AActor@@QAEXAAUFFrame@@QAX@Z [HP3 0x104d7e10]
            // (BaseClass, out Actor, out HitLoc, out HitNorm, End, optional Start = Location, optional Extent = 0, optional
            // 8th dword): BaseClass None -> Actor [0x104d802a]; flags 0x93 when the 8th is non-zero, else 0x9f [0x104d8003..18];
            // XLevel->MultiLineCheck(GMem, End, Start, Extent, Level, flags, this) [0x104d8094]; then the walk below.
            pairV(309, "TraceActors", (interp, frame, args) =>
            {
                UEObject self = Self(frame);
                UClass cls = (args.Length > 0 ? args[0].O as UClass : null) ?? HP1.Core.UEClassRegistry.Shared.Find("Engine", "Actor");
                Vector3 end = UEInterpreter.AsVector3(args.Length > 4 ? args[4] : default(UEVal));
                Vector3 start = args.Length > 5 && !args[5].IsNull ? UEInterpreter.AsVector3(args[5]) : Loc(self);
                Vector3 extent = args.Length > 6 && !args[6].IsNull ? UEInterpreter.AsVector3(args[6]) : default;
                uint flags = args.Length > 7 && !args[7].IsNull && UEInterpreter.ToBool(args[7]) ? 0x93u : 0x9fu;
                // the tick's list: the script loop that walks it ends inside this call's tick (a foreach body is not latent)
                List<(UEObject Actor, Vector3 Loc, Vector3 Norm)> hits = Render.UE2TickScratch.List<(UEObject Actor, Vector3 Loc, Vector3 Norm)>();
                for (UEOctreeCheckResult c = W.MultiLineCheck(end, start, extent, View((UEObject)self.GetProp("Level")), flags, View(self)); c != null; c = c.Next)
                    hits.Add((c.Actor?.Obj, c.Location, c.Normal));
                interp.PendingIterator = new TraceWalk(hits, cls);
                return default;
            });
            // Original: Engine.dll ?execTrace@AActor@@QAEXAAUFFrame@@QAX@Z [HP3 0x104dba40]
            // (out HitLocation, out HitNormal, End, optional Start = Location, optional bTraceActors = bCollideActors (+0x2ec bit 2),
            // optional Extent = 0, optional out Material, optional iTraceFlags): TraceFlags iTraceFlags, or 0xbf / 0x86 by
            // bTraceActors [0x104dbc9e..0x104dbcab]; 0x1000 always (the Material pointer is the out parameter's or a local, never
            // null [0x104dbcb1]). A Controller with a Pawn traces as the Pawn [0x104dbcbd..0x104dbcda]. XLevel->SingleLineCheck
            // (+0xd4) into a FCheckResult(Time 1, Item -1); the outs copied whether hit or not; the result is Hit.Actor.
            pairV(277, "Trace", (interp, frame, args) =>
            {
                UEObject self = Self(frame);
                Vector3 end = UEInterpreter.AsVector3(args.Length > 2 ? args[2] : default(UEVal));
                Vector3 start = args.Length > 3 && !args[3].IsNull ? UEInterpreter.AsVector3(args[3]) : Loc(self);
                bool traceActors = args.Length > 4 && !args[4].IsNull ? UEInterpreter.ToBool(args[4]) : View(self).bCollideActors;
                Vector3 extent = args.Length > 5 && !args[5].IsNull ? UEInterpreter.AsVector3(args[5]) : default;
                int iFlags = args.Length > 7 && !args[7].IsNull ? UEInterpreter.ToInt(args[7]) : 0;
                uint flags = (iFlags != 0 ? (uint)iFlags : traceActors ? 0xbfu : 0x86u) | 0x1000u;
                UEOctreeActor source = View(self);
                if (UEInterpreter.ClassIsA(self.Class, "Controller") && ((UEHp3ControllerActor)source).Pawn is { } pawn) source = pawn;
                var hit = UEOctreeCheckResult.Take(1f);
                UEHp3LineCheck.SingleLineCheck(W, hit, source, end, start, flags, extent);
                if (args.Length > 0) args[0] = hit.Location;
                if (args.Length > 1) args[1] = hit.Normal;
                // Hit.Material as script reads it (KWPawn.TraceMaterial: Material.MaterialType): the object itself, whether the hit
                // gave a BSP surface's, a skin, a static mesh's Materials(i).Material or the Material class's DefaultMaterial
                if (args.Length > 6) args[6] = UEVal.FromObject(hit.Material is null or UEObject ? hit.Material : W.LoadedObject(hit.Material));
                return UEVal.FromObject(hit.Actor?.Obj);
            });
            // Original: Engine.dll ?execFastTrace@AActor@@QAEXAAUFFrame@@QAX@Z [HP3 0x104d6df0]
            // (End, optional Start = Location (+0x150, copied before the argument is read)): XLevel->SingleLineCheck (+0xd4) from
            // this actor (no Controller -> Pawn substitution, unlike Trace) into a FCheckResult(Time 1, Item -1), TraceFlags 0x286,
            // zero extent [0x104d6e73..0x104d6f11]; the result is Hit.Actor == NULL [0x104d6f17..0x104d6f29].
            pair(548, "FastTrace", (interp, frame, args) =>
            {
                UEObject self = Self(frame);
                Vector3 end = UEInterpreter.AsVector3(args.Length > 0 ? args[0] : null);
                Vector3 start = args.Length > 1 && args[1] is not null ? UEInterpreter.AsVector3(args[1]) : Loc(self);
                var hit = UEOctreeCheckResult.Take(1f);
                UEHp3LineCheck.SingleLineCheck(W, hit, View(self), end, start, 0x286, default);
                return hit.Actor == null;
            });
            // Original: Engine.dll ?execLineOfSightTo@AController@@QAEXAAUFFrame@@QAX@Z [HP3 0x10402ba0]
            // (Other): AController::LineOfSightTo(Other, bUseLOSFlag 0) [HP3 0x10402bf9 -> 0x103ffb00] (UEHp3Controller.LineOfSightTo).
            pair(514, "LineOfSightTo", (interp, frame, args) =>
                UEHp3Controller.LineOfSightTo(W, (UEHp3ControllerActor)View(Self(frame)), View(args.Length > 0 ? args[0] as UEObject : null), false));
            // Original: Engine.dll ?execReachedDestination@APawn@@QAEXAAUFFrame@@QAX@Z [HP3 0x10474da0]
            // (Goal): Goal None -> 0 [0x10474df6]; else APawn::ReachedDestination(Goal->Location - Location, each component an fsub
            // stored as a float, Goal) [HP3 0x10474e46 -> 0x10471db0] (UEHp3Physics.ReachedDestination).
            pair(0, "ReachedDestination", (interp, frame, args) =>
            {
                if (args.Length == 0 || args[0] is not UEObject goal) return false;
                var p = (UEHp3PawnActor)View(Self(frame));
                UEOctreeActor g = View(goal);
                var dir = new Vector3((float)((double)g.Location.x - p.Location.x), (float)((double)g.Location.y - p.Location.y), (float)((double)g.Location.z - p.Location.z));
                return UEHp3Physics.ReachedDestination(W, p, dir, g);
            });
            // Original: Engine.dll ?execPling@AFluidSurfaceInfo@@QAEXAAUFFrame@@QAX@Z [HP3 0x10412610]
            // (Position, Strength, optional Radius = 0): AFluidSurfaceInfo::Pling(Position, Strength, Radius) [HP3 0x104126cb ->
            // 0x10411910] (UE2FluidSurface.Pling) on the actor's native fluid state; PhysicsDetailLevel of XLevel->Actors(0), as the tick reads it.
            pair(0, "Pling", (interp, frame, args) =>
            {
                UEObject self = Self(frame);
                var f = Fluids.TryGetValue(self, out var s) ? s : throw new InvalidOperationException($"{self.GetProp("Name")}: Pling on a FluidSurfaceInfo never PostLoaded / Spawned");
                FluidIn(f, self);
                f.Actor = View(self);
                UE2FluidSurface.Pling(f, UEInterpreter.AsVector3(args.Length > 0 ? args[0] : null), UEInterpreter.AsFloat(args.Length > 1 ? args[1] ?? 0f : 0f),
                    UEInterpreter.AsFloat(args.Length > 2 ? args[2] ?? 0f : 0f), Info is null ? null : I(Info, "PhysicsDetailLevel"));
                return null;
            });
            // Original: Engine.dll ?execAddController@AController@@QAEXAAUFFrame@@QAX@Z [HP3 0x103fc190]
            pair(529, "AddController", (interp, frame, args) =>
            {
                UEObject c = Self(frame), info = (UEObject)c.GetProp("Level");
                c.Props.Put("nextController", info.GetProp("ControllerList"));
                info.Props.Put("ControllerList", c);
                return null;
            });
            // Original: Engine.dll ?execRemoveController@AController@@QAEXAAUFFrame@@QAX@Z [HP3 0x103fc200]
            pair(530, "RemoveController", (interp, frame, args) =>
            {
                UEObject c = Self(frame), info = (UEObject)c.GetProp("Level");
                UEObject n = info.GetProp("ControllerList") as UEObject;
                if (ReferenceEquals(n, c)) { info.Props.Put("ControllerList", c.GetProp("nextController")); return null; }
                for (; n is not null; n = n.GetProp("nextController") as UEObject)
                    if (ReferenceEquals(n.GetProp("nextController"), c)) { n.Props.Put("nextController", c.GetProp("nextController")); break; }
                return null;
            });
            // StaticLoadObject(ObjectClass, NULL, Name, NULL, LOAD_NoWarn | (bMayFail ? LOAD_Quiet : 0), NULL)
            // (UEClassRegistry.Hp3StaticLoadObject); the flags change only the log of a miss. The object as the port holds it:
            // a class is the registry's UClass, a MeshAnimation the loader's one object per export (LinkSkelAnim reads it),
            // anything else a reference by its full path (as a class default's). The load runs through the linker replay
            // (ObjectLoad), which creates what the original's linker creates.
            // InitExecution (vtbl+0x3c, Core ?InitExecution@UObject@@UAEXXZ), then the script event Initialized.
            // Original: Engine.dll ?execInitialize@UInteraction@@QAEXAAUFFrame@@QAX@Z [HP3 thunk 0x10304b33, body 0x1042c350]
            pair(0, "Initialize", (interp, frame, args) => { UEObject o = Self(frame); InitExecution(o); Ev(o, "Initialized"); return null; });
            // Original: Core.dll ?execDynamicLoadObject@UObject@@QAEXAAUFFrame@@QAX@Z [HP3 0x1012afd0]
            pair(0, "DynamicLoadObject", (interp, frame, args) =>
            {
                string path = args.Length > 0 ? args[0]?.ToString() ?? "" : "";
                path = ResolveConfigName(path);   // the "ini:" / "usr:" step of ResolveName, before the package walk
                if (path is null) return null;
                return StaticLoadObject(path, args.Length > 1 ? args[1] as UClass : null);
            });
            // P_FINISH, *(UBOOL*)Result = NeedSAPFont() (UE2Gui.NeedSAPFont: GLanguage is not INT)
            // Original: Core.dll ?execNeedSAPFont@UObject@@QAEXAAUFFrame@@QAX@Z [HP3 0x10120720]
            pair(0, "NeedSAPFont", (interp, frame, args) => UE2Gui.NeedSAPFont());
            // AActor::ClearRenderData [HP3 0x103e54a0]: the render revision (UE2RenderRevision), bumped after the set.
            void DrawSetter(int idx, string name, Action<UEObject, object[]> set) => pair(idx, name, (interp, frame, args) =>
            {
                UEObject a = Self(frame);
                bool hashed = B(a, "bCollideActors") && HasHash;
                if (hashed) W.HashRemoveActor(View(a));
                set(a, args);
                if (hashed) W.HashAddActor(View(a));
                HP1.UEScript.Render.UE2RenderRevision.Clear(a);
                a.Props.Put("bNetDirty", true);
                return null;
            });
            // Original: Engine.dll ?SetDrawScale@AActor@@QAEXM@Z [HP3 0x103e60f0]
            DrawSetter(0, "SetDrawScale", (a, args) => a.Props.Put("DrawScale", Convert.ToSingle(args[0])));
            // Original: Engine.dll ?SetDrawScale3D@AActor@@QAEXVFVector@@@Z [HP3 0x103e6420]
            DrawSetter(0, "SetDrawScale3D", (a, args) => a.Props.Put("DrawScale3D", UEInterpreter.AsVector3(args[0])));
            // Original: Engine.dll ?SetDrawType@AActor@@QAEXW4EDrawType@@@Z [HP3 0x103e6310]
            pair(0, "SetDrawType", (interp, frame, args) => { W.SetDrawType(View(Self(frame)), (byte)UEInterpreter.ToInt(args[0])); return null; });
            // Original: Engine.dll ?execEncompasses@AVolume@@QAEXAAUFFrame@@QAX@Z [HP3 0x104d1f80]
            // P_GET_ACTOR(Other), P_FINISH; Encompasses(Other->Location): no None test (the original reads NULL +0x150)
            pair(0, "Encompasses", (interp, frame, args) => args.Length > 0 && args[0] is UEObject other ? Encompasses(Self(frame), Loc(other))
                : throw new NotSupportedException("HP3 AVolume::execEncompasses(None): the original reads Location from NULL"));
            // Original: Engine.dll ?execSaveGameExists@AActor@@QAEXAAUFFrame@@QAX@Z [HP3 0x104d15b0]
            // P_GET_INT(Slot), P_FINISH; GFileManager->FileSize(Printf("%s\Save%i.usa", GSys->SavePath (+0x94), Slot)) > 0.
            // The directory is the port's own HP3 save directory (SaveDir, given by the host), never the install's Save; the
            // file is the port's body of Save<slot> (UEHp3Save.BodyPath, D-01).
            pair(3972, "SaveGameExists", (interp, frame, args) =>
            {
                string dir = SaveDir ?? throw new InvalidOperationException("HP3 SaveGameExists: no port save directory was given (UEHp3Level.SaveDir)");
                var f = new System.IO.FileInfo(UEHp3Save.BodyPath(dir, $"Save{(args.Length > 0 ? UEInterpreter.ToInt(args[0]) : 0)}"));
                return f.Exists && f.Length > 0;
            });

            // Original: Engine.dll ?execAddSpecialPawn@APawn@@QAEXAAUFFrame@@QAX@Z [HP3 0x104749c0]
            // nextSpecialPawn (+0x61c) = XLevel->Actors(0).SpecialPawnList (+0x608); that list = this (XLevel's first actor, not Level).
            pair(0, "AddSpecialPawn", (interp, frame, args) =>
            {
                UEObject self = Self(frame);
                self.Props.Put("nextSpecialPawn", Info.GetProp("SpecialPawnList"));
                Info.Props.Put("SpecialPawnList", self);
                return null;
            });
            // Original: Engine.dll ?execRemoveSpecialPawn@APawn@@QAEXAAUFFrame@@QAX@Z [HP3 0x10474aa0]
            // XLevel->Actors(0).SpecialPawnList == this: the list = this.nextSpecialPawn; else the first pawn of the list whose
            // nextSpecialPawn is this takes this.nextSpecialPawn. This pawn's own nextSpecialPawn is left as it was.
            pair(0, "RemoveSpecialPawn", (interp, frame, args) =>
            {
                UEObject self = Self(frame);
                UEObject n = Info.GetProp("SpecialPawnList") as UEObject;
                if (ReferenceEquals(n, self)) { Info.Props.Put("SpecialPawnList", self.GetProp("nextSpecialPawn")); return null; }
                for (; n is not null; n = n.GetProp("nextSpecialPawn") as UEObject)
                    if (ReferenceEquals(n.GetProp("nextSpecialPawn"), self)) { n.Props.Put("nextSpecialPawn", self.GetProp("nextSpecialPawn")); break; }
                return null;
            });
            // Original: Engine.dll ?execDetailChange@ALevelInfo@@QAEXAAUFFrame@@QAX@Z [HP3 0x104cf460]
            // P_GET_BYTE(NewDetailMode), P_FINISH; XLevel->DetailChange(mode) through ULevel's vtable +0xe0 [HP3 vtable 0x10665318 + 0xe0
            // -> 0x1030cf40 -> 0x1043c0b0] (DetailChange above).
            pair(0, "DetailChange", (interp, frame, args) =>
            {
                DetailChange((byte)(args.Length > 0 && args[0] is not null ? UEInterpreter.ToInt(args[0]) : 0));
                return null;
            });
            // Original: Core.dll ?execKWDeleteSaveGame@UObject@@QAEXAAUFFrame@@QAX@Z [HP3 0x10127ac0]
            // Original: Core.dll ?KWDeleteSaveGame@@YAXH@Z [HP3 0x10138d10]
            // P_GET_INT(Slot), P_FINISH; GFileManager->Delete(Printf("%s\Save%i.usa", GSys->SavePath (+0x94), Slot), RequireExists 0,
            // EvenReadOnly 0) (vtable +0x10): a missing file is no error. The port's body of Save<slot> in its own save directory
            // (as SaveGameExists).
            pair(2004, "KWDeleteSaveGame", (interp, frame, args) =>
            {
                string dir = SaveDir ?? throw new InvalidOperationException("HP3 KWDeleteSaveGame: no port save directory was given (UEHp3Level.SaveDir)");
                var f = new System.IO.FileInfo(UEHp3Save.BodyPath(dir, $"Save{(args.Length > 0 ? UEInterpreter.ToInt(args[0]) : 0)}"));
                if (f.Exists && !f.IsReadOnly) f.Delete();
                return null;
            });

            // Sound hearing (UEHp3Hearing.cs). The arguments in order with their defaults: Slot 1 (SLOT_Misc), Volume
            // TransientSoundVolume (+0x2d0), bNoOverride 0, Radius TransientSoundRadius (+0x2d4); then PlaySound: Pitch
            // TransientSoundPitch (+0x2d8), Attenuate 1, No3D 0 [HP3 0x104d58e1..0x104d59b2]; PlayOwnedSound: Pitch 1.0,
            // Attenuate 0, No3D 0 [HP3 0x104db62a..0x104db66c]. Sound None returns before anything else.
            object Sound(UEFrame frame, object[] args, bool owned)
            {
                UEObject self = Self(frame);
                bool Has(int i) => args.Length > i && args[i] is not null;
                float Fl(int i, string def) => Has(i) ? UEInterpreter.AsFloat(args[i]) : self.GetF(def);
                bool simulated = frame.Func is UFunction caller && caller.FunctionFlags.HasFlag(UELib.Flags.FunctionFlag.Simulated);   // Cast<UFunction>(Stack.Node) +0x84 & 0x100
                UEHp3Hearing.PlaySound(W, View(self), owned, simulated, ViewportActor(), self.ObjectId, Has(0) ? args[0] : null,
                    Has(1) ? (byte)UEInterpreter.ToInt(args[1]) : (byte)1, Fl(2, "TransientSoundVolume"), Has(3) && UEInterpreter.ToBool(args[3]),
                    Fl(4, "TransientSoundRadius"), owned ? (Has(5) ? UEInterpreter.AsFloat(args[5]) : 1f) : Fl(5, "TransientSoundPitch"),
                    Has(6) ? UEInterpreter.ToBool(args[6]) : !owned, Has(7) && UEInterpreter.ToBool(args[7]));
                return null;
            }
            // Original: Engine.dll ?execPlaySound@AActor@@QAEXAAUFFrame@@QAX@Z [HP3 0x104d58b0]
            pair(264, "PlaySound", (interp, frame, args) => Sound(frame, args, false));
            // (optional Sound): XLevel->Engine->Audio (+0xa0, +0x44, +0x54), none -> nothing; else Audio->StopSound(this, Sound)
            // (vtable +0x88: UALAudioSubsystem::StopSound(AActor*, USound*), slot 0x100120a8 of the vtable at 0x10012020), its
            // answer not read [0x104d5d30..0x104d5d48].
            // Original: Engine.dll ?execStopSound@AActor@@QAEXAAUFFrame@@QAX@Z [HP3 thunk 0x103021da, body 0x104d5ce0]
            pair(265, "StopSound", (interp, frame, args) =>
            {
                Audio?.StopSound(Self(frame), args.Length > 0 ? args[0] : null);
                return null;
            });
            // Original: Engine.dll ?execPlayOwnedSound@AActor@@QAEXAAUFFrame@@QAX@Z [HP3 0x104db570]
            pair(0, "PlayOwnedSound", (interp, frame, args) => Sound(frame, args, true));
            pair(0, "GetSoundDuration", (interp, frame, args) => UEHp3Sound.GetSoundDuration(args.Length > 0 ? args[0] : null));
            // Original: Engine.dll ?execClientHearSound@APlayerController@@QAEXAAUFFrame@@QAX@Z [HP3 0x104d3800]
            // (Actor, Id, Sound, SoundLocation, Parameters, Attenuate, No3D): only a local player controller (vtable +0x1b0),
            // with XLevel->Engine->Audio and a Sound; the rest is UEHp3Audio.ClientHearSound (the device's PlaySound).
            pair(0, "ClientHearSound", (interp, frame, args) =>
            {
                var pc = (UEHp3PlayerControllerActor)View(Self(frame));
                if (!pc.LocalPlayerController() || Audio is null || args.Length < 3 || args[2] is null) return null;
                Audio.ClientHearSound(args[0] as UEObject, UEInterpreter.ToInt(args[1]), args[2], UEInterpreter.AsVector3(args[3]),
                    UEInterpreter.AsVector3(args[4]), args.Length > 5 && UEInterpreter.ToBool(args[5]), args.Length > 6 && UEInterpreter.ToBool(args[6]));
                return null;
            });
            // The music execs: XLevel->Engine->Audio, none -> nothing (PlayMusic 0; -nomusic is not on the port's command line).
            // Original: Engine.dll ?execPlayMusic@AActor@@QAEXAAUFFrame@@QAX@Z [HP3 0x104d5390]
            pair(0, "PlayMusic", (interp, frame, args) => Audio is null ? 0 : Audio.PlayMusic(args.Length > 0 ? args[0] as string : "",
                args.Length > 1 && args[1] is not null ? UEInterpreter.AsFloat(args[1]) : 0f,
                args.Length <= 2 || args[2] is null || UEInterpreter.ToBool(args[2]), args.Length > 3 && args[3] is not null && UEInterpreter.ToBool(args[3])));
            // Original: Engine.dll ?execStopMusic@AActor@@QAEXAAUFFrame@@QAX@Z [HP3 0x104d55c0]   (Handle, optional FadeOutTime 0)
            pair(0, "StopMusic", (interp, frame, args) =>
            {
                Audio?.Device.StopMusic3(UEInterpreter.ToInt(args[0]), args.Length > 1 && args[1] is not null ? UEInterpreter.AsFloat(args[1]) : 0f);
                return null;
            });
            // Original: Engine.dll ?execStopAllMusic@AActor@@QAEXAAUFFrame@@QAX@Z [HP3 0x104d5690]   (optional FadeOutTime 0)
            pair(0, "StopAllMusic", (interp, frame, args) =>
            {
                Audio?.Device.StopAllMusic3(args.Length > 0 && args[0] is not null ? UEInterpreter.AsFloat(args[0]) : 0f);
                return null;
            });
            // Original: Engine.dll ?execFindCurrentMusic@AActor@@QAEXAAUFFrame@@QAX@Z [HP3 0x104d5730]
            // P_GET_STR_REF (the out string) gets Audio->FindCurrentMusic(a copy of it) (vtable +0x98); no Audio: unchanged.
            pair(0, "FindCurrentMusic", (interp, frame, args) =>
            {
                if (Audio is not null) args[0] = Audio.Device.FindCurrentMusic3();
                return null;
            });
        }

        // Client->Viewports(i)->Actor with XLevel == this level: the port's one viewport is the level's player controller whose
        // Player is set (every Player the port makes is the local viewport, UEHp3PlayerControllerActor.LocalPlayerController).
        UEHp3PlayerControllerActor ViewportActor()
        {
            for (UEHp3ControllerActor c = ((UEHp3LevelInfoActor)View(Info)).ControllerList; c != null; c = c.nextController)
                if (c is UEHp3PlayerControllerActor pc && pc.HasPlayer) return pc;
            return null;
        }
    }

    // The HP3 native table as far as it is ported: the Core natives matched against HP3 Core.dll (UENativesCore.HP3Matched)
    // and the level natives of UEHp3Level. Every other native is OnUnknownNative's stop.
    public class UEHp3Natives : UENativesCore
    {
        // appRandInit(0) (srand) between the boot and the first level tick: measured, not read — the live capture's stream
        // restarts at srand(0)'s first value right before tick 1 (stage2_level.md part 10); of appRandInit's importers
        // (Core appInit, Engine UEngine::Init [HP3 Engine.dll.c:199274], the exe) only the encrypted hppoa.exe runs there,
        // and the value is 0 as for -BENCHMARK (UEngine::Init: GIsBenchmarking ? 0 : rdtsc).
        public void AppRandInit(uint seed) => SeedRandom(seed);

        public static IReadOnlySet<string> Names => new HashSet<string>(System.Linq.Enumerable.Concat(System.Linq.Enumerable.Concat(System.Linq.Enumerable.Concat(System.Linq.Enumerable.Concat(HP3Matched, UEHp3Level.NativeNames), UEHp3PersistentStore.NativeNames), System.Linq.Enumerable.Concat(System.Linq.Enumerable.Concat(UEHp3LevelTick.NativeNames, UEHp3GameNatives.NativeNames), System.Linq.Enumerable.Concat(System.Linq.Enumerable.Concat(UEHp3AnimNatives.NativeNames, UEHp3ActorNatives.NativeNames), UE2Gui.NativeNames))), System.Linq.Enumerable.Concat(System.Linq.Enumerable.Concat(HP1.UEScript.Render.UE2ScriptCanvas.NativeNames, UEHp3Projectors.NativeNames), UEHp3Movie.NativeNames)));

        public readonly UEHp3LevelTick Ticker;   // ULevel::Tick over the level (its latent natives are in this table)

        // One game random stream, as the original has one msvcr70 rand() state per thread: the script natives and the
        // engine bodies of the tick draw from it. Seed: -BENCHMARK runs (the live captures) seed 0 — appInit srand(0)
        // [HP3 Core.dll.c:87480] and the exe's appRandInit(0); a normal run seeds time(NULL) (not ported: no HP3 product yet).
        public UEHp3Natives(UEHp3Level level, uint seed = 0) : base(seed)
        {
            RegisterBoolOps(); RegisterIntOps(); RegisterByteOps(); RegisterFloatOps(); RegisterStringOpsPure();
            RegisterMathOps(); RegisterVectorOps(); RegisterTypeOpsPure();
            RegisterStateOpsPure(); RegisterActorTimerAndPawnListOps(); RegisterEngineSelfContainedOps();
            level.Register(Pair, PairV);
            UEHp3PersistentStore.Register(Pair);
            UEHp3GameNatives.Register(Pair);
            UE2Gui.Register(Pair, GetByName);
            HP1.UEScript.Render.UE2ScriptCanvas.Register(Pair);   // the Canvas natives (UE2 bodies)
            UEHp3AnimNatives.Register(Pair, level);
            (Ticker = new UEHp3LevelTick(level, NextRandomInt15)).Register(Pair);
            Ticker.EmitterWorld = new UEHp3LevelTick.EmitterLevel(Ticker, GameRandom);
            UEHp3ActorNatives.Register(Pair, level, Ticker);
            new UEHp3Projectors(level).Register(Pair);   // the Projector natives (bound by name)
            UEHp3Movie.Register(Pair, level);            // the Movie natives (UMovie / FBinkMovie)
            level.Rand = NextRandomInt15;
        }
    }
}
