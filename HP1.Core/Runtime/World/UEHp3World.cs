// HP3 (D-93): the level's collision world — the one host of the ported collision, movement and physics bodies over a
// loaded level: its octree (ULevel +0xf0, made by SetActorCollision), its BSP model (LevelInfo->XLevel->Model), the
// actors as views of their script objects (UEHp3ActorView.cs) and the script events through the VM.
// What is not ported either answers as a COUNTED seam (Seams, named after the original's function; a diagnostic answer, not
// a port) or, for a movement body (the Karma / root-motion / push-pull physics, the APawn swimming / spider / ladder physics,
// Crouch / UnCrouch), stops loudly (Refuse).
using System;
using System.Collections.Generic;
using HP1.UEScript.Render;
using Vector3 = HP1.UEScript.UEVector;

namespace HP1.UEScript
{
    public sealed class UEHp3World : IUEHp3PhysHost
    {
        readonly UEHp3Level _level;
        public readonly UEHp3CollisionOctree Octree = new();
        public readonly UEHp3ModelPrimitive Model;          // the level's UModel
        readonly Func<int, UEObject> _zoneObject;            // Model->Zones[zone].ZoneActor (object index -> actor)
        public readonly Dictionary<string, int> Seams = new(StringComparer.Ordinal);

        public UEHp3World(UEHp3Level level, HP1.Core.UE2Model model, Func<int, UEObject> zoneObject)
        {
            _level = level; Model = new UEHp3ModelPrimitive { Model = model }; _zoneObject = zoneObject;
        }

        // The object a collision result's Material refers to (a BSP surface's object index, a skin's or a static mesh material's
        // reference), loaded with its properties by the level's loader; a reference it cannot load stops.
        public Func<object, UEObject> LoadedObject = r => throw new NotSupportedException($"UEHp3World.LoadedObject({r}): no loader");

        void Seam(string name) { Seams[name] = Seams.GetValueOrDefault(name) + 1; HP1.Core.UEGapJournal.Gap("seam", name); }
        // A movement body that is not ported stops the run (CLAUDE.md §4): the pawn would otherwise stand still in that mode
        // with nothing printed. Which shipped data reaches each one: tools/hp3/movement_census.py (stage7_movement.md).
        static void Refuse(UEOctreeActor a, string original)
            => throw new NotSupportedException($"HP3 Engine.dll {original} is not ported (actor {a?.Name}, Physics {a?.Physics})");
        UEHp3ActorViews V => _level.Views;
        UEInterpreter Interp => _level.Interp;
        object Ev(UEOctreeActor a, string name, params object[] args) => UELifecycle.CallEventResult(Interp, a.Obj, name, args);

        // ?PointRegion@UModel@@... (LevelInfo, Location): the zone actor (the LevelInfo where the zone has none), leaf, zone
        public (UEObject Zone, int Leaf, byte ZoneNumber) PointRegion(Vector3 location)
        {
            var (leaf, zone) = UEHp3ModelPrimitive.PointRegion(Model.Model, location);
            return (Model.Model.Nodes.Length == 0 || _zoneObject(Model.Model.Zones[zone].ZoneActor) is not { } z ? _level.Info : z, leaf, zone);
        }

        // ── IUEHp3LineHost ──
        public UEOctreeActor LevelInfo => V.Octree(_level.Info);
        public bool HasHash => _level.HasHash;
        public UEOctreeCheckResult MultiLineCheck(Vector3 end, Vector3 start, Vector3 extent, UEOctreeActor levelInfo, uint traceFlags, UEOctreeActor source)
            => UEHp3LineCheck.MultiLineCheck(this, end, start, extent, levelInfo, traceFlags, source);
        public bool ModelLineCheck(UEOctreeCheckResult r, Vector3 end, Vector3 start, Vector3 extent, uint traceFlags)
            => Model.LineCheck(r, null, end, start, extent, 0, traceFlags);
        // UModel's Zones is a fixed array of 64 (+0x120); past NumZones the entries are zero: no zone actor
        // The object an index resolves to is fixed once the loader made it (it only adds absent exports), so a found zone
        // actor is kept per zone; an unresolved one is asked again (MultiLineCheck / MultiPointCheck ask all 64 per call).
        public UEOctreeActor ZoneActor(int zone)
        {
            var zones = Model.Model.Zones;
            if (zone >= zones.Length) return null;
            if (zone >= _zoneObjects.Length) return V.Octree(_zoneObject(zones[zone].ZoneActor));
            return V.Octree(_zoneObjects[zone] ??= _zoneObject(zones[zone].ZoneActor));
        }
        readonly UEObject[] _zoneObjects = new UEObject[64];
        public bool IsTerrainZone(UEOctreeActor zoneInfo) => UEHp3View.Z(zoneInfo.Obj, PK.bTerrainZone);
        // The zone's Terrains array as views, read through on each access (Count, element): no list built per call (the line
        // and point checks ask it per terrain of every terrain zone).
        public IReadOnlyList<UEOctreeActor> Terrains(UEOctreeActor zoneInfo)
        {
            if (UEHp3View.Get(zoneInfo.Obj, PK.Terrains) is not List<object> t) return Array.Empty<UEOctreeActor>();
            if (!_terrainViews.TryGetValue(t, out var view)) _terrainViews[t] = view = new TerrainList(t, this);
            return view;
        }
        readonly Dictionary<List<object>, TerrainList> _terrainViews = new(ReferenceEqualityComparer.Instance);
        sealed class TerrainList(List<object> items, UEHp3World world) : IReadOnlyList<UEOctreeActor>
        {
            public int Count => items.Count;
            public UEOctreeActor this[int i] => world.V.Octree(items[i] as UEObject);
            public IEnumerator<UEOctreeActor> GetEnumerator() { for (int i = 0; i < items.Count; i++) yield return this[i]; }
            System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
        }
        // ATerrainInfo::LineCheck / PointCheck (UEHp3TerrainCollision; MultiLineCheck's call 0x104349fe, MultiPointCheck's
        // 0x10434328). bDeleteMe and Owner are read live from the actor.
        UEHp3Terrain Terrain(UEOctreeActor a)
        {
            UEHp3Terrain t = V.TerrainOf(a.Obj) ?? throw new InvalidOperationException($"{a.Name}: no terrain data");
            t.DeleteMe = a.bDeleteMe; t.HasOwner = a.Owner is not null;
            return t;
        }
        public bool TerrainLineCheck(UEOctreeActor terrain, UEOctreeCheckResult r, Vector3 end, Vector3 start, Vector3 extent, uint traceFlags)
            => UEHp3TerrainCollision.LineCheck(Terrain(terrain), terrain, r, end, start, extent, traceFlags, 0);
        public UEOctreeActor PointRegionZone(Vector3 location) => V.Octree(PointRegion(location).Zone);
        public UEOctreeCheckResult HashActorLineCheck(Vector3 end, Vector3 start, Vector3 extent, uint traceFlags, UEOctreeActor source)
            => Octree.ActorLineCheck(end, start, extent, traceFlags, 0, source);
        public uint NodeSurfPolyFlags(int iNode) => Model.Model.Surfs[Model.Model.Nodes[iNode].iSurf].PolyFlags;
        public bool ModelPointCheck(UEOctreeCheckResult r, Vector3 location, Vector3 extent) => Model.PointCheck(r, null, location, extent, 0);
        public bool TerrainPointCheck(UEOctreeActor terrain, UEOctreeCheckResult r, Vector3 location, Vector3 extent)
            => UEHp3TerrainCollision.PointCheck(Terrain(terrain), terrain, r, location, extent, 0);
        public UEOctreeCheckResult HashActorPointCheck(Vector3 location, Vector3 extent, uint traceFlags, uint extraNodeFlags, bool bSingleResult)
            => Octree.ActorPointCheck(location, extent, traceFlags, extraNodeFlags, bSingleResult);

        // ── IUEHp3MoveHost ──
        public bool IsEditor => false;
        // Hash vtable +0x8 / +0xc. An actor whose AActor::GetPrimitive object has no port (terrain, fluid
        // surface, anti-portal) is not added: counted.
        public void HashAddActor(UEOctreeActor a)
        {
            if (a.GetPrimitive() is null) { Seam($"Hash->AddActor of an actor without a ported primitive ({a.Obj.Class.Name})"); return; }
            Octree.AddActor(a);
        }
        public void HashRemoveActor(UEOctreeActor a)
        {
            if (a.GetPrimitive() is null) return;   // never added (HashAddActor)
            Octree.RemoveActor(a);
        }
        public bool CheckEncroachment(UEOctreeActor a, Vector3 testLocation, UERotator testRotation, bool touchNotify)
            => UEHp3MoveActor.CheckEncroachment(this, a, testLocation, testRotation, touchNotify);
        public bool TouchKept(UEObject mover, UEObject touched) => UEHp3MoveActor.TouchKept(this, V.Octree(mover), V.Octree(touched));
        public bool IsProbing(UEOctreeActor a, string name) => UEInterpreter.IsProbing(a.Obj, name);
        public bool IsProbing(UEOctreeActor a, string name, bool inRange, int bit) => UEInterpreter.IsProbing(a.Obj, inRange, bit);
        public bool Event(UEOctreeActor a, string name, UEOctreeActor other) => UEInterpreter.ToBool(Ev(a, name, UEHp3View.Obj(other)));
        public void NotifyBump(UEOctreeActor a, UEOctreeActor other) => UEHp3MoveActor.NotifyBump(this, a, other);
        public void SetZone(UEOctreeActor a, bool bTest, bool bForceRefresh) => _level.SetZone(a.Obj, bTest, bForceRefresh);
        public byte NetMode => UEHp3View.B(_level.Info, UEHp3View.Key("NetMode"));
        public bool FindSpot(Vector3 extent, ref Vector3 location) => UEHp3FindSpot.FindSpot(this, extent, ref location);
        public void SetBase(UEOctreeActor a, UEOctreeActor newBase, Vector3 newFloor, bool bNotifyActor) => _level.SetBase(a.Obj, UEHp3View.Obj(newBase), bNotifyActor, newFloor);
        public void ClearRenderData(UEOctreeActor a) { if (a.Obj is { } o) HP1.UEScript.Render.UE2RenderRevision.Clear(o); }   // ?ClearRenderData@AActor@@QAEXXZ [HP3 0x103e54a0]
        public bool CollBoxOverlap(UEOctreeActor a, UEOctreeActor box, float tolerance) => UEHp3MoveActor.CollBoxOverlap(a, box, tolerance);
        public UEOctreeCheckResult EncroachingCheck(UEOctreeActor a, Vector3 location, UERotator rotation, uint traceFlags)
        {
            if (a.GetPrimitive() is null) { Seam($"Hash->ActorEncroachmentCheck of an actor without a ported primitive ({a.Obj.Class.Name}) -> nothing"); return null; }
            return Octree.ActorEncroachmentCheck(a, location, rotation, traceFlags, 0);
        }
        public UEOctreeCheckResult MultiPointCheck(Vector3 location, Vector3 extent, uint extraNodeFlags, UEOctreeActor levelInfo, bool bActors, bool bOnlyWorldGeometry, bool bSingleResult)
            => UEHp3LineCheck.MultiPointCheck(this, location, extent, extraNodeFlags, levelInfo, bActors, bOnlyWorldGeometry, bSingleResult);
        public void MoveSmooth(UEOctreeActor a, Vector3 delta) => UEHp3Physics.MoveSmooth(this, a, delta);

        // ── IUEHp3PhysHost ──
        public bool MoveActor(UEOctreeActor a, Vector3 delta, UERotator newRotation, UEOctreeCheckResult hit, bool bTest, bool bIgnorePawns, bool bIgnoreBases, bool bNoFail)
            => UEHp3MoveActor.MoveActor(this, a, delta, newRotation, hit, bTest, bIgnorePawns, bIgnoreBases, bNoFail);
        public void DestroyActor(UEOctreeActor a) => _level.DestroyActor(a.Obj, false);
        public object CallEvent(UEOctreeActor a, string name, params object[] args) => Ev(a, name, args);
        // Original: Engine.dll ?SetDrawType@AActor@@QAEXW4EDrawType@@@Z [HP3 0x103e6310]: out of the hash and back in around
        // the change for a colliding actor, then bNetDirty, then ClearRenderData (call 0x10301280 at 0x103e638b: an anti-portal
        // leaves the zone lists here, so a mover's opened door stops occluding) (the script native SetDrawType is this body too)
        public void SetDrawType(UEOctreeActor a, byte drawType)
        {
            bool hashed = a.bCollideActors && HasHash;
            if (hashed) HashRemoveActor(a);
            a.DrawType = drawType;
            if (hashed) HashAddActor(a);
            a.bNetDirty = true;
            ClearRenderData(a);
        }
        public void Notify(UEOctreeActor a, string name, Vector3 v, UEOctreeActor other)
        {
            if (name == "Landed") Ev(a, name, v); else Ev(a, name, v, UEHp3View.Obj(other));
        }
        public void FellOutOfWorld(UEOctreeActor a, byte killType) => Ev(a, "FellOutOfWorld", killType);
        // APawn overrides physFalling (vtable +0x130) and FindSlopeRotation (+0x138); physFalling is not ported: AActor's body
        // runs for a pawn, counted as a seam. processHitWall, processLanded and SmoothHitWall go to APawn's bodies.
        public void PhysFalling(UEOctreeActor a, float deltaTime, int iterations)
        {
            if (a is UEHp3PawnActor p) UEHp3Physics.PawnPhysFalling(this, p, deltaTime, iterations); else UEHp3Physics.PhysFalling(this, a, deltaTime, iterations);
        }
        public void PhysPushPulled(UEOctreeActor a, float deltaTime, int iterations) => Refuse(a, "?physPushPulled@AActor@@UAEXMH@Z [HP3 0x10485870]");
        public void PhysKarma(UEOctreeActor a, float deltaTime) => Refuse(a, "?physKarma@AActor@@UAEXM@Z");
        public void PhysKarmaRagDoll(UEOctreeActor a, float deltaTime) => Refuse(a, "?physKarmaRagDoll@AActor@@QAEXM@Z [HP3 0x103ca000]");
        public void PhysRootMotion(UEOctreeActor a, float deltaTime) => Refuse(a, "?physRootMotion@AActor@@QAEXM@Z [HP3 0x10485670]");
        public bool FarMoveActor(UEOctreeActor a, Vector3 dest, bool bTest, bool bNoCheck, bool bAttachedMove)
            => UEHp3MoveActor.FarMoveActor(this, a, dest, bTest, bNoCheck, bAttachedMove);
        public void SetPhysics(UEOctreeActor a, byte newPhysics, UEOctreeActor newFloor, Vector3 newFloorV)
            => _level.SetPhysics(a.Obj, newPhysics, UEHp3View.Obj(newFloor), newFloorV);
        public UERotator FindSlopeRotation(UEOctreeActor a, Vector3 floorNormal, UERotator newRotation)
            => a is UEHp3PawnActor p ? UEHp3Physics.PawnFindSlopeRotation(p, floorNormal, newRotation) : UEHp3Physics.FindSlopeRotation(floorNormal, newRotation);
        public void ProcessHitWall(UEOctreeActor a, Vector3 hitNormal, UEOctreeActor hitActor) { if (a is UEHp3PawnActor p) UEHp3Physics.PawnProcessHitWall(this, p, hitNormal, hitActor); else UEHp3Physics.ProcessHitWall(this, a, hitNormal, hitActor); }
        public void ProcessLanded(UEOctreeActor a, Vector3 hitNormal, UEOctreeActor hitActor, float remainingTime, int iterations)
        {
            if (a is UEHp3PawnActor p) UEHp3Physics.PawnProcessLanded(this, p, hitNormal, hitActor, remainingTime, iterations);
            else if (a is UEHp3DecorationActor d) UEHp3Physics.DecorationProcessLanded(this, d, hitNormal, hitActor, remainingTime, iterations);   // ADecoration's override
            else UEHp3Physics.ProcessLanded(this, a, hitNormal, hitActor, remainingTime, iterations);
        }
        public UEHp3PhysicsVolumeActor DefaultPhysicsVolume(UEOctreeActor levelInfo) => (UEHp3PhysicsVolumeActor)V.Octree(_level.GetDefaultPhysicsVolume());
        public void BoundProjectileVelocity(UEOctreeActor a)
        { if (a is UEHp3ProjectileActor p) UEHp3Physics.ProjectileBoundProjectileVelocity(p); else UEHp3Physics.BoundProjectileVelocity(a); }
        public bool ShrinkCollision(UEOctreeActor a, UEOctreeActor hitActor) => UEHp3Physics.ShrinkCollision(this, a, hitActor);
        public void SmoothHitWall(UEOctreeActor a, Vector3 hitNormal, UEOctreeActor hitActor) { if (a is UEHp3PawnActor p) UEHp3Physics.PawnSmoothHitWall(this, p, hitNormal, hitActor); else UEHp3Physics.SmoothHitWall(this, a, hitNormal, hitActor); }
        public void StepUp(UEOctreeActor a, Vector3 gravDir, Vector3 desiredDir, Vector3 delta, UEOctreeCheckResult hit)
        {
            if (a is UEHp3PawnActor p) UEHp3Physics.PawnStepUp(this, p, gravDir, desiredDir, delta, hit);   // APawn vtable +0x140
            else UEHp3Physics.StepUp(this, a, gravDir, desiredDir, delta, hit);
        }
        public void SetCollisionSize(UEOctreeActor a, float radius, float height) => _level.SetCollisionSize(a.Obj, radius, height);
        public void PhysWalking(UEHp3PawnActor a, float deltaTime, int iterations) => UEHp3Physics.PhysWalking(this, a, deltaTime, iterations);
        public void PhysFlying(UEHp3PawnActor a, float deltaTime, int iterations) => UEHp3Physics.PawnPhysFlying(this, a, deltaTime, iterations);
        public void PhysSwimming(UEHp3PawnActor a, float deltaTime, int iterations) => Refuse(a, "?physSwimming@APawn@@QAEXMH@Z [HP3 0x104889a0]");
        public void PhysSpider(UEHp3PawnActor a, float deltaTime, int iterations) => Refuse(a, "?physSpider@APawn@@QAEXMH@Z [HP3 0x10489b90]");
        public void PhysLadder(UEHp3PawnActor a, float deltaTime, int iterations) => Refuse(a, "?physLadder@APawn@@QAEXMH@Z [HP3 0x1047cdd0]");
        public void Crouch(UEHp3PawnActor a, int bTest) => Refuse(a, "?Crouch@APawn@@QAEXH@Z [HP3 0x10471700]");
        public void UnCrouch(UEHp3PawnActor a, int bTest) => Refuse(a, "?UnCrouch@APawn@@QAEXH@Z [HP3 0x10471a90]");
        public void PawnPhysicsRotation(UEHp3PawnActor a, float deltaTime, Vector3 oldVelocity) => UEHp3Physics.PawnPhysicsRotation(this, a, deltaTime, oldVelocity);
        public void ModifyVelocity(UEHp3PawnActor a, float deltaTime, Vector3 oldVelocity) => Ev(a, "ModifyVelocity", deltaTime, oldVelocity);
        public Vector3 CheckForLedges(UEHp3PawnActor a, Vector3 accelDir, Vector3 delta, Vector3 gravDir, ref int bCheckedFall, ref int bMustJump)
            => UEHp3Physics.CheckForLedges(this, a, accelDir, delta, gravDir, ref bCheckedFall, ref bMustJump);
        public void StartSwimming(UEHp3PawnActor a, Vector3 oldLocation, Vector3 oldVelocity, float timeTick, float remainingTime, int iterations) => Refuse(a, "?startSwimming@APawn@@QAEXVFVector@@0MMH@Z [HP3 0x10489760]");
        public bool NotifyHitWall(UEHp3ControllerActor c, Vector3 hitNormal, UEOctreeActor wall)
            => IsProbing(c, "NotifyHitWall") && UEInterpreter.ToBool(Ev(c, "NotifyHitWall", hitNormal, UEHp3View.Obj(wall)));
        public void NotifyJumpApex(UEHp3ControllerActor c) => Ev(c, "NotifyJumpApex");
        public bool NotifyLanded(UEHp3ControllerActor c, Vector3 hitNormal) => IsProbing(c, "NotifyLanded") && UEInterpreter.ToBool(Ev(c, "NotifyLanded", hitNormal));
        // AController's AdjustFromWall is empty; AAIController's [HP3 0x10403ad0] reads the state frame's LatentAction
        public void AdjustFromWall(UEHp3ControllerActor c, Vector3 hitNormal, UEOctreeActor wall)
        {
            if (UEInterpreter.ClassIsA(c.Obj.Class, "AIController")) UEHp3Physics.AIControllerAdjustFromWall(this, c, _level.LatentActionOf(c.Obj), hitNormal, wall);
        }
        public int Rand() => _level.Rand();
        public bool Mount(UEHp3PawnActor a, Vector3 up, UEOctreeCheckResult hit) => UEHp3Physics.PawnMount(this, a, up, hit);
        public bool MountEvent(UEHp3PawnActor a, Vector3 delta, UEOctreeActor actor) => UEInterpreter.ToBool(Ev(a, "Mount", delta, UEHp3View.Obj(actor)));
        public bool WantsLedgeCheck(UEHp3ControllerActor c) => UEHp3Physics.ControllerWantsLedgeCheck(c, _level.LatentActionOf(c.Obj));
        public int LatentAction(UEHp3ControllerActor c) => _level.LatentActionOf(c.Obj);
        // sound hearing
        public bool ModelFastLineCheck(Vector3 end, Vector3 start) => UEHp3ModelPrimitive.FastLineCheck(Model.Model, end, start);
        public byte PointRegionZoneNumber(Vector3 location) => PointRegion(location).ZoneNumber;
        // LoadMap [HP3 0x10420699..0x1042082d]: the UE1 LoadMap's table (the same loops over Model->Zones[i].Connectivity,
        // +0x128 = Zones +0x120 + 8), built here on first use: the model does not change after the load.
        byte[] _zoneDist;
        public byte ZoneDist(int zone1, int zone2)
        {
            if (_zoneDist == null)
            {
                var conn = new ulong[Model.Model.Zones.Length];
                for (int i = 0; i < conn.Length; i++) conn[i] = Model.Model.Zones[i].Connectivity;
                int bad = UELevelRuntime.ZoneConnectivityReferencesUnloadedZone(conn);
                if (bad >= 0) throw new NotSupportedException($"ZoneDist: Zones[{bad}].Connectivity references a zone past NumZones ({conn.Length}): the table would read unloaded entries");
                _zoneDist = UELevelRuntime.BuildZoneDist(conn);
            }
            return _zoneDist[zone1 * 64 + zone2];
        }
        public double AppPow(double x, double y) => HP1.Core.Msvcr70PowSse2.Pow(x, y);
        public void HearEvent(UEHp3ControllerActor c, string name, UEOctreeActor actor, int id, object sound, Vector3 location, Vector3 parameters, bool attenuate, bool no3D)
            => Ev(c, name, UEHp3View.Obj(actor), id, sound, location, parameters, attenuate, no3D);
    }
}
