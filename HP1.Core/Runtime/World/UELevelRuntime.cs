// The ONE owner of the actor/world lifecycle: actor list and spawn
// order, the level clock, the per-actor tick skeleton (events → state →
// Timer → LifeSpan → physics), spawn/destroy, owner/base, zones. Ported from
// the shipped HP1 Engine.dll decompile (citations inline). Frontends supply
// what is genuinely frontend-specific through the hook fields: BSP queries
// (FindSpot/PointRegion), the animation layer, the physics mode dispatch,
// the collision hash, and the error policy.
// Every frontend (headless smoke included) drives THIS skeleton, so the lifecycle has one owner.
using System;
using System.Collections.Generic;
using System.IO;
using UELib.Core;
using Vector3 = HP1.UEScript.UEVector;
using X87Ext = HP1.Core.X87Ext;

namespace HP1.UEScript
{
    public sealed partial class UELevelRuntime
    {
        // ── Actor list (ULevel::Actors) ──
        public readonly List<UEObject> Actors = new();

        // Level paths are WORLD data, like the actor list and BSP: read from the .unr,
        // unrelated to presentation. Core owns them so the game runs on the same data
        // the level data matches an independent parser byte for byte.
        public IReadOnlyList<LevelReachSpecRef> ReachSpecs { get; private set; }
            = System.Array.Empty<LevelReachSpecRef>();

        public void SetReachSpecs(IReadOnlyList<LevelReachSpecRef> reachSpecs)
            => ReachSpecs = reachSpecs
               ?? throw new System.ArgumentNullException(nameof(reachSpecs));

        // Input is Core state for the same reason as the actor list and the hash: every
        // frontend must share ONE key layout, key edges and command execution order.
        // The frontend only supplies UE1 key names.
        public readonly UEInput Input = new();
        public UELevelRuntime() { Input.Level = this; }

        // Mutable game config state: `get ini:` and `set ini:` both work on this ONE
        // object, and consumers (music/sound volume) read values from here, not from
        // constants. Loaded together with key bindings (LoadInputBindingsFromInstall),
        // one "read the install" entry point.
        UEConfig _config;
        public UEConfig Config { get { HP1.Core.UECoreOwner.Check("UELevelRuntime.Config"); return _config; } private set => _config = value; }

        // ── Collision world ────────────────────────────────────────────────
        // The BSP model and the FCollisionHash replica are Core state: all
        // frontends must query the SAME world. The orchestration that consumes
        // them (MoveActor, SingleLineCheck, CheckEncroachment) is in the next layer.
        public HeadlessBspModel Bsp;
        public CollisionHashReplica CollisionHash;
        public readonly Dictionary<int, UEObject> ActorsByExport = new();

        // ObjectId -> ACTOR index.
        //
        // The frontend receives the world as a FRAME in which each actor is named by its
        // ObjectId and must find the live Core object by it. ExportIndex does not work:
        // only PLACED actors have one, runtime spawns have no export.
        //
        // The index is maintained in EXACTLY the four places where `Actors` changes
        // (SetActors, spawn, sweep of destroyed actors, world teardown). There is no
        // separate "update index" step, otherwise it would drift from the list.
        public readonly Dictionary<int, UEObject> ActorsById = new();

        // Live actor by ObjectId. A destroyed one is not returned: shipped removes
        // it from Level.Actors in DestroyActor, and the index must answer the same.
        public UEObject FindActorById(int objectId)
            => ActorsById.TryGetValue(objectId, out UEObject a) && a is not null && !a.Destroyed
                ? a : null;

        // NAMES OCCUPIED IN THE MAP PACKAGE — input of the MakeUniqueObjectName loop.
        //
        // Shipped (Core.dll.c:41354-41362) bumps the class counter while
        // StaticFindObject(NULL, Outer, name) finds an object. The Outer of a spawned
        // actor is the level's outer (ULevel::SpawnActor, Engine.dll.c:20124,
        // `*(this+0x18)`), i.e. the map package: it holds ALL .unr exports
        // (all have outer = 0 — measured on Lev2_Quid1, 637/637). StaticFindObject ignores
        // flags (disasm 0x1015ba1d..0x1015ba67: name +0x20, outer +0x18, class) — a
        // destroyed actor's name stays taken while the object is in the hash: until CleanupDestroyed
        // deletes the FirstDeleted list (FreeFirstDeleted) or garbage collection.
        // FName comparison is case-insensitive.
        readonly HashSet<string> _occupiedObjectNames = new(StringComparer.OrdinalIgnoreCase);

        internal void SeedPackageObjectNames(IEnumerable<string> names)
        {
            foreach (string n in names)
                if (!string.IsNullOrEmpty(n)) _occupiedObjectNames.Add(n);
        }

        // UObject::MakeUniqueObjectName (Core.dll.c:41313). Base = class name without
        // TRAILING DIGITS (loop over `'0' <= c <= '9'`: Ring1 -> "Ring",
        // Spawn_flash_1 -> "Spawn_flash_"); truncated to 0x3f − number length − 1 chars
        // (appStrncpy), then ClassUnique++ is appended, repeated until the first name
        // not present in the package.
        // The counter is UClass::ClassUnique, SESSION state (interp.ClassUnique):
        // a map change does not reset it, and the Entry world, loaded first, uses up
        // the zero numbers (GameInfo0/Mutator0/GameReplicationInfo0).
        internal string MakeUniqueSpawnName(UEInterpreter interp, UClass cls)
            => MintName(cls.Name, () =>
            {
                int number = interp.ClassUnique.TryGetValue(cls, out int old) ? old : 0;
                interp.ClassUnique[cls] = number + 1;
                return number;
            });

        // The naming rule (Core.dll.c:41313-41362), separate from the counter owner.
        internal string MintName(string className, Func<int> nextNumber)
            => MintObjectName(className, nextNumber, _occupiedObjectNames);

        // Same rule over the name set of ANOTHER outer (Transient package for
        // `new` without Outer — UEInterpreter.NewObject).
        internal static string MintObjectName(string className, Func<int> nextNumber, HashSet<string> occupied)
        {
            int end = className.Length;
            while (end > 0 && className[end - 1] >= '0' && className[end - 1] <= '9') end--;
            string stem = className.Substring(0, end);
            string name;
            do
            {
                string digits = nextNumber().ToString(System.Globalization.CultureInfo.InvariantCulture);
                // appStrncpy(dst, base, 0x3f - len(number)) (0x10161575-0x1016158e) writes 0 at [n-1]
                // (0x101262da): the base is at most 0x3e - len(number) long.
                int keep = Math.Min(stem.Length, 0x3e - digits.Length);
                name = stem.Substring(0, keep) + digits;
            }
            while (!occupied.Add(name));
            return name;
        }

        public void SetActors(IEnumerable<UEObject> actors)
        {
            _firstDeleted.Clear();   // new world = new Level, FirstDeleted empty
            Actors.Clear();
            Actors.AddRange(actors);
            ActorsArrayLoaded();
            ActorsByExport.Clear();
            ActorsById.Clear();
            foreach (UEObject actor in Actors)
            {
                int exportIndex = actor.GetI(PK.ExportIndex);
                // One actor can occupy two Actors slots (shipped data of five maps,
                // see UEActorGraphLoader) — the export index then maps to the same
                // object, not a conflict.
                if (exportIndex > 0)
                {
                    if (ActorsByExport.TryGetValue(exportIndex, out UEObject prior) && !ReferenceEquals(prior, actor))
                        throw new InvalidDataException(
                            $"ULevel::Actors: two DIFFERENT actors with ExportIndex {exportIndex}");
                    ActorsByExport[exportIndex] = actor;
                }
                if (actor is not null) ActorsById[actor.ObjectId] = actor;
            }
        }

        // Sweep of destroyed actors — ONE place for both lists, so the index never
        // keeps dead actors that the list has already dropped. Internal: fixture seam (selftest coronas_core_drawframe).
        internal void SweepDestroyed()
        {
            int num = Actors.Count, first = -1;
            for (int i = 0; i < num && first < 0; i++)
            {
                UEPrefetch.Objects(Actors, i);
                if (Actors[i] is null || Actors[i].Destroyed) first = i;
            }
            if (first < 0) return;
            // CompactActors leaves Data[NewNum..OldNum) as they were (DestroyActor nulled a destroyed actor's slot).
            var tail = new UEObject[num];
            for (int i = 0; i < num; i++) tail[i] = Actors[i] is UEObject t && !t.Destroyed ? t : null;
            for (int i = Actors.Count - 1; i >= 0; i--)
            {
                UEObject a = Actors[i];
                if (a is not null && !a.Destroyed) continue;
                if (a is not null) ActorsById.Remove(a.ObjectId);
                Actors.RemoveAt(i);
            }
            ActorsArrayRemoved(tail, num);
        }

        // ── ULevel::Actors as the TArray the original keeps: ArrayMax (+0x34) and the memory of the slack ──
        //
        // The corona block reads Actors.Data[Num] (UECoronas), so Core keeps what the slack [Num, Max) last held. Known
        // slack is a prefix of [Num, Max): `_actorsSlack[k]` is Data[Num + k]; past it the memory is heap residue (a fresh
        // allocation's tail or past the block). Writers, both games:
        //   load — ULevelBase::Serialize [HP1 Engine 0x103adce0]: Empty(n) (Num 0, Max n [HP1 0x1034bc50]) then Add(n): Max = Num.
        //   LoadMap rebuild (SortActorsForPlay) [HP1 Engine.dll.c:247590..]: Empty() (Max 0) then Add(n): Max = n + 3n/8 + 32,
        //     a new block: no known slack.
        //   SpawnActor — Actors.Add(1) [HP1 0x103a682a -> FArray::Add 0x10319d50]: Num+1 > Max -> Max = Num + 3·Num/8 + 32
        //     (Num the new count, sar 3 after the cdq/and 7 rounding), realloc; then Data[old Num] = the actor.
        //   DestroyActor [HP1 0x103a77c8]: Data[i] = NULL.
        //   CompactActors [HP1 0x103a7b20] [HP2 Engine.dll.c:53664]: live actors moved down, Remove(NewNum, OldNum - NewNum)
        //     moves no bytes, then (NewNum·3 < Max·2 || (Max − NewNum)·4 > 0x3fff) && (Max − NewNum > 0x40 || NewNum == 0)
        //     -> Max = NewNum, realloc (the slack is gone).
        // The port's compaction is SweepDestroyed (every destroyed slot); this follows the port's list.
        public int ActorsMax { get; private set; }
        readonly List<UEObject> _actorsSlack = new();

        // Original: Engine.dll ?Serialize@ULevelBase@@UAEXAAVFArchive@@@Z [HP1 0x103adce0] (Empty(n) + Add(n))
        void ActorsArrayLoaded() { ActorsMax = Actors.Count; _actorsSlack.Clear(); }

        // Original: not exported: the Actors rebuild of UGameEngine::LoadMap [HP1 Engine.dll.c:247590..247600] (Empty + Add(n))
        void ActorsArrayRebuilt()
        {
            int n = Actors.Count;
            ActorsMax = n > 0 ? n + 3 * n / 8 + 32 : 0;
            _actorsSlack.Clear();
        }

        // Original: not exported: FArray::Add [HP1 Engine 0x10319d50], called by ULevel::SpawnActor [HP1 0x103a682f]
        void ActorsArrayAdding()
        {
            int num = Actors.Count + 1;
            if (num > ActorsMax) { ActorsMax = num + 3 * num / 8 + 32; _actorsSlack.Clear(); }   // Num == Max: no slack to copy
            else if (_actorsSlack.Count > 0) _actorsSlack.RemoveAt(0);                          // Data[old Num] is written
        }

        // Original: Engine.dll ?CompactActors@ULevel@@UAEXXZ [HP1 0x103a7b20] [HP2 Engine.dll.c:53664]
        void ActorsArrayRemoved(UEObject[] before, int oldNum)
        {
            int num = Actors.Count;
            var slack = new List<UEObject>(oldNum - num + _actorsSlack.Count);
            for (int i = num; i < oldNum; i++) slack.Add(before[i]);
            slack.AddRange(_actorsSlack);
            _actorsSlack.Clear();
            _actorsSlack.AddRange(slack);
            int free = ActorsMax - num;
            if ((num * 3 < ActorsMax * 2 || free * 4 > 0x3fff) && (free > 0x40 || num == 0)) { ActorsMax = num; _actorsSlack.Clear(); }
        }

        // Actors.Data[Num] as the memory holds it: (false, null) — heap residue.
        public (bool Known, UEObject Value) ActorsDataAtNum() => _actorsSlack.Count > 0 ? (true, _actorsSlack[0]) : (false, null);

        // ── Frontend hooks ──
        // Journal sink (headless: the pinned journal; otherwise null).
        public Action<string> Journal;
        public bool DetailedJournal;
        // Frontend-supplied journal context, same kind as the two above: some
        // physics journal lines widen for the local player specifically. Core
        // identifies players by CLASS everywhere else (ClassIsA "PlayerPawn"),
        // the shipped idiom — but that is a class test, not an identity test, so
        // it cannot stand in here without changing WHICH lines are emitted.
        // Journal verbosity only, never behaviour.
        public UEObject LocalPlayer;
        // HP1_TRACE_EVENTS diagnostic switch, mirrored from the frontend exactly
        // like DetailedJournal — it only widens the journal, never gameplay.
        public bool TraceEvents;
        // HP1_TRACE_TIES=1: report every equal-time pair MultiLineCheck produces
        // (diagnostic; the ported MsvcQsort decides the order of equal times).
        static readonly bool TraceTies =
            Environment.GetEnvironmentVariable("HP1_TRACE_TIES") == "1";
        // Snapshot of the MultiLineCheck array BEFORE sorting — for the fixture that
        // pins the order of equal times (enabled by flag, off by default).
        public static bool CaptureLineCheckPreSort;
        public static List<MoveHit> LastLineCheckPreSort;
        // WorldFrame producer — owns the AParticleFX::Tick prelude. The render pass
        // is bound when the producer is handed out, not on one of the frame paths:
        // Build is called by both RunEngineFrame and headless BuildWorldFrame.
        UEWorldFrameProducer _frameProducer;
        public UEWorldFrameProducer FrameProducer
        {
            get { HP1.Core.UECoreOwner.Check("UELevelRuntime.FrameProducer"); return _frameProducer; }
            set
            {
                _frameProducer = value;
                // Mesh branch of DrawActorSprite on the direct frame path — a Core body.
                if (value is not null) value.DrawMesh = DrawMeshActor;
                if (value is not null) value.MeshRenderBoundingBox = MeshRenderBoundingBox;
                if (value is not null) value.MeshLodOf = MeshLodOf;
                // Brush tracker (records mover SavedPos/SavedRot) and Client.ParticleDensity.
                if (value is not null) value.UpdateMovingBrush = UpdateBrushTracker;
                if (value is not null) value.ParticleDensityNow = () => ReadClientParticleDensity(Config);
                // Frame occlusion (URender::OccludeBsp): level model, zones, viewer and device flags, Generate.
                if (value is not null) value.OcclusionWorldFor = OcclusionWorld;
                // Texture flag word of a HUD tile (UCanvas::DrawTile) — a world reader.
                if (value is not null) value.TexturePolyFlags = TextureFacts.PolyFlagsOfResource;
                // The Precache bits by path as of the frame (WorldFrame.PrecacheBits).
                if (value is not null) value.PrecacheBits = () => TextureFacts.PrecacheSnapshot;
                // Slot textures of a drawn mesh (DrawMesh/DrawLodMesh Update each): the frame's texture uses.
                if (value is not null) value.MeshSlotTextures = p => MeshSource?.SlotTextures(p);
                // Actors.Data[Num] for the corona block (UECoronas).
                if (value is not null) value.ActorsDataAtNum = ActorsDataAtNum;
            }
        }

        // ── ENGINE FRAME PHASE ───────────────────────────────────────────────
        //
        // UEWorldFrameProducer.Build ports UGameEngine::Draw: it runs the view actor's
        // PreRender/PostRender and Update(0) of DRAWN ParticleFX (render pass RenderLevelPass),
        // and both halves draw from the SHARED MSVCRT stream. Shipped has no frame in which
        // they did not run and no frame in which they ran twice.
        //
        // So the phase has one owner and lives here. The frontend only supplies the frame
        // NUMBER (headless uses the tick number so the journal stays the same) and a label.
        WorldFrame _latestFrame;
        public WorldFrame LatestFrame { get { HP1.Core.UECoreOwner.Check("UELevelRuntime.LatestFrame"); return _latestFrame; } private set => _latestFrame = value; }
        public int EngineFrameCount { get; private set; }

        // Numbers of the frames built outside a game tick (the post-load frame, LoadMap fade, save progress): one strictly
        // decreasing negative sequence, so no two of them and no game tick share a number. The producer cache holds the last
        // frame keyed on its number (a post-load frame and a fade frame of the same tick must not collide); the audio gap
        // detector judges only game ticks (AudioSystem.NoteFrameTick).
        int _insideTickFrameSeq;
        public int NextInsideTickFrameNumber() => --_insideTickFrameSeq;

        // ONLY THE FIRST WORLD IS DRAWN BEFORE ITS FIRST TICK. UGameEngine::Init browses the start
        // map (Engine.dll.c:38312) and only then opens the viewport window (38365); a NEW window ends
        // UWindowsViewport::OpenWindow with Repaint(1) (WinDrv.dll.c:4857, 4927-4929) — one Draw of
        // the start level before its first ULevel::Tick, and its PlayerPawn.PreRender lazily creates
        // myHUD (PlayerPawn.uc:2280), so intro cutscenes that freeze Harry on the first tick
        // (CutScene.uc:849, `baseHud(PlayerHarry.myHUD).bCutSceneMode = true`) find the HUD alive.
        // A later travel or save load has no window to open, and the engine frame that browses
        // returns right after Browse (UEGameEngineNatives.TickWorld): the new level ticks once,
        // THEN draws. Live original: the first frame after a travel or load has
        // TimeSeconds = start + 0.1, the slot 99 save holds 0.1, and Lumos -> Lev2_fire1 shows
        // the health bar on that first frame (myHUD was None on the first tick).
        //
        // The debt is raised by the first world bring-up of this runtime (ArmFirstWindowFrame) and
        // cleared by any RunEngineFrame.
        // HP2: no such frame. UGameEngine::Draw returns at once while GIsRunning is 0 [HP2 0x103a8aa0; HP1 the same test,
        // 0x1039fa5e..0x1039fa76], and Game.exe's EnterMainLoop sets GIsRunning only after InitEngine [HP2 Game.exe
        // 0x1091ce18]: OpenWindow's Repaint(1) inside Init draws nothing, the first Draw is frame 1's, after its level tick
        // (SwARc level host; live Game.log: the first mesh warnings and "Creating root window" after "Startup time").
        // HP1's EnterMainLoop is in the packed HP.exe: STOP (DECISIONS.md "SwARc findings: first boot frame").
        public bool EngineFrameOwedAfterLoad { get; private set; }
        bool _viewportWindowOpened;
        // The world LatestFrame was built from (its zones, movers, lightmap tiles); null for the held loading screen,
        // which draws no world. A frontend builds a new level's scene from the first frame of THAT level: after a travel
        // or load the browsing tick only holds the screen, the new world's first frame comes after its first tick.
        WorldStatic _latestFrameWorld;
        public WorldStatic LatestFrameWorld { get { HP1.Core.UECoreOwner.Check("UELevelRuntime.LatestFrameWorld"); return _latestFrameWorld; } private set => _latestFrameWorld = value; }
        void ArmFirstWindowFrame()
        {
            if (UEGameProfile.Current.Game != UEEdition.Game.HP2) EngineFrameOwedAfterLoad = !_viewportWindowOpened;
            _viewportWindowOpened = true;
        }

        // The browsing engine frame: no Draw; what the screen keeps is LoadMap's loading screen.
        public WorldFrame HoldLoadMapScreen(int tick)
        {
            if (LastLoadMapScreen is not null) { LatestFrame = LastLoadMapScreen; LatestFrameWorld = null; }
            LastLoadMapScreen = null;
            PresentAudioNoDrawNow?.Invoke(tick);   // no Galaxy Update this tick (UELevelRuntime.PresentAudioNoDrawNow)
            return LatestFrame;
        }

        // Static level contract — what the frontend binds ONCE, not every frame.
        // Built where the model is loaded and ONLY from it: the `.unr` is never handed
        // to the frontend or read again. null until a world is loaded.
        public WorldStatic LatestWorldStatic { get; private set; }

        // PRESENTED FRAME — what the frontend reads (frame on a separate thread).
        // Until the frontend takes over publishing (ManualPresent), the presented frame
        // is the last built one. When Core steps on its own thread, the frontend calls
        // Present() in the sync window (Core stopped) and reads an unchanged frame
        // until the next Present() while Core builds a new one.
        public bool ManualPresent;
        WorldFrame _presentedFrame;
        public WorldFrame PresentedFrame => ManualPresent ? _presentedFrame : LatestFrame;
        // Level time (LevelInfo.TimeSeconds), captured in the same window as the frame.
        float _presentedLevelTime;
        public float PresentedLevelTime { get { HP1.Core.UECoreOwner.Check("UELevelRuntime.PresentedLevelTime"); return ManualPresent ? _presentedLevelTime : LiveLevelTime(); } }
        float LiveLevelTime()
        {
            UEObject lvl = Actors.Count > 0 ? Actors[0] : null;
            return lvl is null ? 0f : lvl.GetF(PK.TimeSeconds);
        }
        public void Present() => Present(LatestFrame);

        // Present a SPECIFIC frame (the save-progress frame before the step's frame).
        public void Present(WorldFrame frame)
        {
            _presentedFrame = frame;
            _presentedLevelTime = LiveLevelTime();
        }

        // The single publishing point. Called from LoadWorldGeometry and from world
        // teardown: an artefact of the previous level surviving a map change is exactly
        // the defect class the teardown contract catches.
        // Diagnostics (headless HP1_SURF_LM): the runner loads the model via SetBsp,
        // not LoadWorldGeometry, and does not publish world statics.
        public void PublishWorldStaticForDiagnostics() => PublishWorldStatic(LoadedMapPath);

        void PublishWorldStatic(string mapPath) =>
            LatestWorldStatic = mapPath is null
                ? null
                : new WorldStatic(mapPath, Bsp?.BuildStaticGeometry());

        // viewportDelta — viewport clock delta (UConsole::PreRender ticks the console
        // with it, Engine.dll.c:91467): real time between engine frames, without
        // TimeDilation and pause. The frontend knows it as the frame duration.
        public WorldFrame RunEngineFrame(UEInterpreter interp, int frameNumber, string label)
            => RunEngineFrame(interp, frameNumber, label, 0f);

        // Time spent on per-frame surface lightmaps in the last frame (player fps line).
        public double LastLightmapMs;

        // UGameEngine+0x108: set by UGameEngine::Draw for its duration (0x1039fa8a, cleared at 0x103a001c);
        // a nested Draw and PaintProgress do nothing while it is set (UELevelRuntime.PaintProgress).
        bool _inEngineFrame;

        // Script run as the shipped one runs inside UGameEngine::Draw (a save then paints no progress frame).
        internal void RunAsInsideFrame(Action body)
        {
            bool was = _inEngineFrame;
            _inEngineFrame = true;
            try { body(); } finally { _inEngineFrame = was; }
        }

        // Original: Engine.dll ?Draw@UGameEngine@@UAEXPAVUViewport@@HPAEPAH@Z [HP1 0x1039fa40] [HP2 0x103a8aa0]
        public WorldFrame RunEngineFrame(UEInterpreter interp, int frameNumber, string label, float viewportDelta)
        {
            // HP2: UGameEngine::Draw's own calls are HP1's (a filtered side-by-side read: register and stack allocation,
            // fields by name) but Audio->Update, which takes only the master frame [HP2 0x103a8e20..0x103a8e47] (HP1:
            // Update(Actor->Region, Frame->Coords) [HP1 0x1039fdd7..0x1039fe22]): UEWorldFrameProducer.BuildFrame's HP2 branch.
            if (FrameProducer is null) return LatestFrame;
            FrameProducer.Console = ViewportConsole;
            FrameProducer.ViewportDelta = viewportDelta;
            EngineFrameCount++;
            EngineFrameOwedAfterLoad = false;
            // Device values are supplied HERE, not when the producer is handed out:
            // each frontend assigns FrameProducer itself, and setting this there would
            // give one decision two owners.
            BindFrameProducerHooks(interp);
            _inEngineFrame = true;
            WorldFrame prev = LatestFrame;
            long buildT0 = System.Diagnostics.Stopwatch.GetTimestamp();
            try
            {
                LatestFrame = FrameProducer.Build(frameNumber, label, Actors, interp,
                    LocalPlayer ?? interp?.PlayerHarry);
                LatestFrameWorld = LatestWorldStatic;
            }
            finally { _inEngineFrame = false; }
            // A new frame ran a Galaxy Update; the producer's cached frame (same number) did not.
            if (!ReferenceEquals(LatestFrame, prev)) PresentAudioFrameNow?.Invoke(LatestFrame);
            // Per-frame surface lightmaps are part of the Core frame, not a frontend call
            // from its own Update (the frontend only uploads finished tiles). Headless
            // neither draws nor requests them.
            LastLightmapMs = 0;
            if (ComputeSurfaceLightmapsInFrame)
            {
                long lm0 = System.Diagnostics.Stopwatch.GetTimestamp();
                // The level surface lightmaps (the largest part) build on a worker while the rest runs here: disjoint
                // state, presentation only, no game RNG (BeginSurfaceLightmaps). Joined before the frame is returned.
                BeginSurfaceLightmaps(out Action level);
                System.Threading.Tasks.Task worker = level is null ? null : System.Threading.Tasks.Task.Run(level);
                try
                {
                    if (level is not null) UpdateMoverSurfaceLightmaps();
                    UpdateFogMaps();
                    UpdateActorLights(interp);
                    MoverCoplanarOfTick = MoverCoplanarPieces();
                }
                catch
                {
                    try { worker?.Wait(); } catch (AggregateException) { }
                    throw;
                }
                worker?.GetAwaiter().GetResult();
                if (_surfLightmaps is { } slr)
                {
                    // Rule 3's counter (PlayBudget "[First]"): a static part a frame fills itself (every part of a level
                    // without the load's fill; a zone a back-drawn node adds in play).
                    if (level is not null && slr.StaticFilledThisFrame > 0) UESlow.Note("lightmap static parts", "x" + slr.StaticFilledThisFrame, lm0);
                    if (slr.TakeAheadReport() is string ahead)
                        Console.WriteLine($"[Prepare] map={System.IO.Path.GetFileNameWithoutExtension(LoadedMapPath)} {ahead}");
                }
                VerifySurfaceLightmapsSerial();
                long lmDt = System.Diagnostics.Stopwatch.GetTimestamp() - lm0;
                LastLightmapMs = lmDt * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                PhaseLightmapTicks += lmDt;
                if (ProfileTicks) ProfileLightmapTicks += lmDt;
            }
            UEWorldFrameProducer.AllocNote("lightmaps");
            FrameBuildTicks += System.Diagnostics.Stopwatch.GetTimestamp() - buildT0;
            return LatestFrame;
        }
        // Wall time of RunEngineFrame (frame build + lightmaps), accumulated: the window's hitch record and --frame-trace.
        public long FrameBuildTicks;

        // Producer bindings to the world (mesh catalog, alignment, decals, particle
        // queries). Anyone who builds a frame or steps particles outside RunEngineFrame
        // (the original-comparison probe) needs the same set.
        public void BindFrameProducerHooks(UEInterpreter interp)
        {
            FrameProducer.HighDetailActors = HighDetailActors;
            FrameProducer.RenderDeviceCoronas = RenderDeviceCoronas;
            FrameProducer.RenderDeviceVolumetricLighting = RenderDeviceVolumetricLighting;
            FrameProducer.CoronaLevel = CoronaGeometry();
            FrameProducer.CoronaActorsByExport = ActorsByExport;
            FrameProducer.MeshCatalog = MeshCatalog;
            FrameProducer.DecalSnapshot = SnapshotDecals;
            FrameProducer.DrawDecals = DrawFrameDecals;
            FrameProducer.BeginDecalFrame = BeginDecalFrame;
            FrameProducer.AudioRuntime = this;
            FrameProducer.DrawPrecache = DrawPrecacheBranch;
            BindParticleLineChecks(interp);
        }

        // Level queries for particle bounce (UParticle::Update 93921-93978):
        // FastLineCheck — pure BSP check of the level model; SingleLineCheck — a trace
        // without source with TraceFlags=6 (Movers|Level). Rebound every frame because
        // the interpreter is a frame argument, not a world field.
        UEInterpreter _particleHookInterp;
        void BindParticleLineChecks(UEInterpreter interp)
        {
            if (ReferenceEquals(_particleHookInterp, interp)
                && FrameProducer.ParticleFastLineCheckClear is not null) return;
            _particleHookInterp = interp;
            FrameProducer.PosePoints = EvaluatePosePoints;
            FrameProducer.TotalWind = TotalWind;
            FrameProducer.WindSourceCount = WindSourceCount;
            FrameProducer.ParticleFastLineCheckClear = (end, start) =>
                Bsp is null
                    ? throw new InvalidOperationException("particle bounce: the level model has no BSP")
                    : Bsp.FastLineCheckClear(end, start);
            FrameProducer.ParticleSingleLineCheck = (start, end) =>
            {
                LineCheckHit hit = SingleLineCheck(interp, null, null, start, end, Vector3.zero, 6);
                bool world = hit.Actor is not null && !hit.Actor.Destroyed
                    && UEInterpreter.ClassIsA(hit.Actor.Class, "LevelInfo");
                return new UEWorldFrameProducer.ParticleLineHit(world, hit.Location, hit.Normal);
            };
            // Corona ray (FUN_10b26f10): XLevel->SingleLineCheck(Hit, NULL, End = lamp, Start = Frame->Coords.Origin,
            // TraceFlags 6, Extent 0) — nothing hit.
            FrameProducer.CoronaLineClear = (start, end) => !SingleLineCheck(interp, null, null, start, end, Vector3.zero, 6).Blocked;
            FrameProducer.CoronaPawnClear = CoronaPawnClear;
        }

        // NOT ORIGINAL (improvement, coronas hidden by pawns): shipped traces the corona ray with TraceFlags 6 (Level|Movers), so Harry and other pawns between the
        // camera and the lamp do not hide it. Enhanced only (UEWorldFrameProducer.DirectRenderStep): a visible, drawn, opaque pawn
        // whose collision primitive the ray crosses blocks the corona. TraceFlags 1 cannot be used here: with Source
        // NULL shipped maps every non-world actor to bit 0x10 (SingleLineCheckBody), so this is a direct pawn pass over
        // the collision hash. A pawn whose cylinder holds the ray start never blocks (the camera is inside it: first
        // person, or a camera at its view target), nor does one whose cylinder holds the lamp (the lamp's own housing). Pure query: no touch, no RNG, no writes (the hash visit tag only
        // dedups within one query).
        const int StyleModulated = 4;   // ERenderStyle STY_Modulated
        public bool CoronaPawnClear(Vector3 start, Vector3 end)
        {
            if (CollisionHash is null)
                throw new InvalidOperationException("corona pawn trace: the level has no collision hash");
            foreach (MoveHit hit in ActorLineCheck(start, end, Vector3.zero))
            {
                UEObject p = hit.Actor;
                if (!UEInterpreter.ClassIsA(p.Class, "Pawn") || p.GetZ(PK.bHidden)) continue;
                // A pawn that is not drawn (DT_None: VenTent2Head, the tentacula's head hit box) hides nothing.
                if (p.GetI(PK.DrawType) == 0) continue;
                // A see-through pawn (Harry under the cloak, Opacity 0.15; the ghosts, STY_Translucent) lets the lamp show
                // through, so its corona stays: blending as the mesh draw resolves it, plus STY_Modulated.
                int style = p.GetI(PK.Style);
                float opacity = p.GetProp(PK.Opacity) is { } op ? UEValue.AsFloat(op) : 1f;
                if (MeshTriangleOrder.ActorPolyFlags(style, opacity) != 0 || style == StyleModulated) continue;
                Vector3 loc = p.GetV(PK.Location);
                float r = p.GetF(PK.CollisionRadius), h = p.GetF(PK.CollisionHeight);
                Vector3 d = start - loc, e = end - loc;
                if (d.x * d.x + d.y * d.y <= r * r && Math.Abs(d.z) <= h) continue;
                // A pawn whose cylinder holds the lamp is its housing, not something in front of it: HP2's lamp props are
                // pawns (Entryhall_hub LampEntrance, a Pawn with its corona Light382/393 inside the cylinder), so without
                // this every such corona was hidden under Enhanced (author 2026-11-17, "the lanterns have no coronas").
                if (e.x * e.x + e.y * e.y <= r * r && Math.Abs(e.z) <= h) continue;
                // HP2: its props are pawns too (HProp -> HPawn -> Pawn: lamps, candles, furniture, trees, statues), and a prop's
                // cylinder does not follow what is drawn (Entryhall_hub: LampEntrance0's 22x95 cylinder around a lantern on a
                // thin post hid the corona of the lantern behind it, in plain view). There the ray must also cross a triangle
                // the pawn was drawn with in this frame (audit 2026-11-17, DECISIONS "HP2 corona pawn rule").
                if (UEGameProfile.Current.Game == UEEdition.Game.HP2 && !DrawnMeshCrosses(p, start, end)) continue;
                return false;
            }
            return true;
        }

        // NOT ORIGINAL (HP2 corona pawn rule): the segment start..end crosses a face of the pose DrawFrame drew pawn p with in
        // the corona's frame (no pose: p was not drawn there and hides nothing). Faces whose flags (material | actor) are
        // see-through (invisible, translucent, modulated) let the lamp show through, as the actor rule above. Möller–Trumbore,
        // both sides. ponytail: a masked face counts whole (leaves, grates); its texels are not sampled.
        bool DrawnMeshCrosses(UEObject p, Vector3 start, Vector3 end)
        {
            if (FrameProducer?.CoronaFramePose(p.ObjectId) is not MeshPose mp) return false;
            UEMeshSource src = MeshSource;
            string cls = src?.Find(mp.MeshPath)?.Class;
            int[] wv, tri, mat, mflags;
            if (string.Equals(cls, "SkeletalMesh", StringComparison.OrdinalIgnoreCase))
            { UERawSkeletalMesh m = src.Skeletal(mp.MeshPath); (wv, tri, mat, mflags) = (m.wedgeVertex, m.triWedge, m.triMaterial, m.materialFlags); }
            else if (src?.Vertex(mp.MeshPath) is UERawVertexMesh m)
            { (wv, tri, mat, mflags) = (m.wedgeVertex, m.triWedge, m.triMaterial, m.materialFlags); }
            else throw new InvalidOperationException($"corona pawn trace: mesh {mp.MeshPath} of class {cls ?? "?"} has no faces to test");
            int actorFlags = MeshTriangleOrder.ActorPolyFlags(p.GetI(PK.Style),
                p.GetProp(PK.Opacity) is { } op ? UEValue.AsFloat(op) : 1f);
            const int SeeThrough = 0x1 | 0x4 | 0x40;   // PF_Invisible | PF_Translucent | PF_Modulated
            UEVector[] pts = mp.Points;
            Vector3 d = end - start;
            for (int t = 0; t + 2 < tri.Length; t += 3)
            {
                int mi = mat is not null && t / 3 < mat.Length ? mat[t / 3] : 0;
                if ((((mflags is not null && mi >= 0 && mi < mflags.Length ? mflags[mi] : 0) | actorFlags) & SeeThrough) != 0) continue;
                Vector3 v0 = pts[wv[tri[t]]], e1 = pts[wv[tri[t + 1]]] - v0, e2 = pts[wv[tri[t + 2]]] - v0;
                Vector3 pv = Vector3.Cross(d, e2);
                float det = Vector3.Dot(e1, pv);
                if (det == 0f) continue;
                Vector3 tv = start - v0;
                float u = Vector3.Dot(tv, pv) / det;
                if (u < 0f || u > 1f) continue;
                Vector3 q = Vector3.Cross(tv, e1);
                float v = Vector3.Dot(d, q) / det;
                if (v < 0f || u + v > 1f) continue;
                float k = Vector3.Dot(e2, q) / det;
                if (k > 0f && k < 1f) return true;
            }
            return false;
        }

        // Model->Leaves / Model->Lights of the current level for the corona block: the published static geometry, or
        // (runners that load the model with SetBsp and publish no WorldStatic) one built from the model.
        StaticGeometry _coronaGeometry; object _coronaGeometryBsp;
        StaticGeometry CoronaGeometry()
        {
            if (LatestWorldStatic?.Geometry is StaticGeometry g) return g;
            if (Bsp is null) return null;
            if (!ReferenceEquals(_coronaGeometryBsp, Bsp)) { _coronaGeometryBsp = Bsp; _coronaGeometry = Bsp.BuildStaticGeometry(); }
            return _coronaGeometry;
        }

        // GALAXY UPDATE WRITES INTO THE VIEW ACTOR (music). Galaxy writes them itself; in the
        // port Core does it from the audio report (hpengine/Audio/MusicPlayer.Update, same Update, same order).
        //
        // bSongFinished loop (Galaxy.dll.c:7284-7311, disasm 0x10608ecc-0x10608f6a) — EVERY
        // Update, before the music block: a channel whose Sound == +0x784 (the song USound) found ->
        // bSongFinished = "stream exhausted" (0x10608f2c), and if 1 — Transition = MTRAN_Instant,
        // Song = None (0x10608f41 and 7301); no channel -> bSongFinished = 1 (0x10608f6a), Song and
        // Transition untouched. +0x564 is written nowhere else in Galaxy (disasm: only
        // 0x10608f2c and 0x10608f6a). An exhausted one-shot stream still playing under a fade
        // towards a new request erases that request: Lev2_RemChase, live original
        // (hp1ledger, D3D) — Song = JS_Rememberall_Chase_mx with Transition 3 at frame 239,
        // one-shot JS_HogwartsDark_17 ends, Song = None at frame 254, no chase music.
        //
        // Which stream is "the song" is decided by audio (+0x784 is its field, not Core's).
        // +0x784 survives a map change (LoadMap -> SetViewport(same viewport) returns before
        // UnregisterMusic, Galaxy.dll.c:5095-5105).
        public bool ReportMusicFinished(string songPath)
        {
            UEObject player = LocalPlayer;
            if (player is null || player.Destroyed) return false;
            player.Props.Put("bSongFinished", true);
            player.Props.Put("Song", null);
            player.Props.Put("Transition", (byte)1); // MTRAN_Instant
            return true;
        }

        public void ReportSongFinishedFlag(bool finished)
        {
            UEObject player = LocalPlayer;
            if (player is null || player.Destroyed) return;
            player.Props.Put("bSongFinished", finished);
        }

        // Start block of Galaxy UpdateMusic (Galaxy.dll.c:7385-7451): at its end `ViewActor+0x55a = 0`
        // (Transition = MTRAN_None, 0x1060948b — the only write of zero). Until then the request
        // lives: the fade follows the current Transition, a repeated ClientSetMusic does not reset
        // the counter. The start block does NOT write bSongFinished — the loop above does in the next Update.
        public void ReportMusicStarted()
        {
            UEObject player = LocalPlayer;
            if (player is null || player.Destroyed) return;
            player.Props.Put("Transition", (byte)0);
        }

        // Galaxy SetViewport(viewport) after SetViewport(NULL) (window focus lost/regained):
        // `if (Actor.Song != None && Actor.Transition == 0) Actor.Transition = 1`
        // (Galaxy.dll.c:5222-5225, disasm 0x10606250-0x1060626a). The song is restarted by the music
        // block of the next Update: +0x708 is zeroed by UnregisterMusic on loss.
        public void NoteAudioViewportRestored()
        {
            UEObject player = LocalPlayer;
            if (player is null || player.Destroyed) return;
            if (player.GetProp("Song") is not null && UEInterpreter.AsByte(player.GetProp("Transition")) == 0)
                player.Props.Put("Transition", (byte)1);
        }
        // TickAnimation slot (mesh/anim layer).
        public Action<UEInterpreter, UEObject, float> AnimationHook;
        // The state slot is executed by Core itself (ProcessState, port of AActor::ProcessState);
        // per-actor physics is run by PerformPhysics; root motion is executed by Core, the frontend
        // only supplies track DATA (RootTrackSampleHook and MeshCoordsHook in
        // UELevelRuntime.RootMotion.cs); zone and leaf come from Core's own level model
        // (ResolveRegion). The frontend gets no slot inside the actor pass: pose and render state
        // go ONLY through the frame (WorldFrame.ActorSnapshot -> HP1ActorFrameSink, after
        // RunEngineFrame); verify_architecture.py, stage frame-sink, forbids bringing one back.
        // Collision-hash + frontend bookkeeping teardown inside DestroyActor
        // (runs at the shipped hash-removal point, before the Destroyed event).
        public Action<UEObject> DestroyCleanupHook;
        // Final frontend teardown, after the actor is fully dead (bDeleteMe
        // set) — the frontend tears down its proxy here, so EVERY
        // destroy path (the Destroy native, LifeSpan expiry, cascade destroys)
        // tears the proxy down.
        public Action<UEObject> DestroyTeardownHook;
        // The spawn FindSpot probe. A frontend that owns its own world geometry
        // may supply it here and Core defers; currently no frontend sets it.
        // Left null, Core runs its OWN FindSpot against its own Bsp,
        // which is the headless path; null Bsp too means no world is loaded, so
        // no probe runs at all. Fixtures also use this slot to force a
        // deterministic accept/refuse without geometry
        // (stage3_spawn_findspot_refusal_no_side_effects, whose subject is the
        // SpawnActor construction ORDER rather than the probe itself).
        // The post-PostBeginPlay encroachment re-check is Core's own CheckEncroachment
        // over its own collision hash.
        public delegate bool? FindSpotDelegate(Vector3 extent, ref Vector3 spot, bool tryCurrent);
        public FindSpotDelegate SpawnFindSpotHook;
        // The ONLY frontend part of the hash-extent box: reading a UMesh's
        // serialized bound/scale/origin fields out of the .u package. The box
        // FORMULAS and the hash maintenance are Core — this hook is
        // the package layer, not a collision decision.
        public Func<UEResourceRef, Hp1MeshHashFields> MeshHashFieldsHook;
        // Bone lookup for a skeletal mesh: name -> (index, subtree span). Same
        // split as MeshHashFieldsHook — reading the RefSkeleton out of the .u
        // package is the frontend's, the channel decisions built on it are Core's.
        // Index < 0 means "no such bone". NumChildren is the serialized subtree
        // span the shipped range test uses (Engine.dll.c:27809-27874).
        public Func<UEResourceRef, string, (int Index, int NumChildren)> BoneLookupHook;
        // Same shape for a brush actor's own serialized UModel: the package
        // read stays with the frontend, the trace/overlap decisions are Core.
        public Func<UEObject, HeadlessBspModel> BrushModelHook;
        // Frontend visual/collision prep for a fresh spawn — runs after the
        // transform/identity fields are set and the actor joined the list,
        // BEFORE the Spawned event (the frontend attaches its visual
        // proxy here).
        public Action<UEObject> SpawnPrepareHook;
        // Diagnostic describe for the spawn_event journal lines (headless).
        public Func<UFunction, string> DescribeCandidates;
        // Error policy for script event bodies driven from the tick skeleton:
        // default runs directly (an exception is a loud stop); a frontend may
        // install a log-and-continue policy.
        static readonly Action<Action, string> DefaultGuard = UELifecycle.DefaultGuard;
        Action<Action, string> _guard = DefaultGuard;
        public Action<Action, string> Guard
        {
            get => _guard;
            // Keep the lifecycle helpers' policy in step: Touch/UnTouch/
            // EncroachedBy are dispatched from inside UELifecycle, so a frontend
            // that installs a log-and-continue policy here must get it there too
            // — otherwise the lifecycle helpers would ignore the declared policy.
            set
            {
                _guard = value ?? DefaultGuard;
                UELifecycle.Guard = _guard;
            }
        }
        // Return-aware variant for a script event whose RESULT drives collision:
        // EncroachingOn's nonzero return is what refuses the move, so a plain
        // Action guard would swallow the decision. Default runs the body
        // directly, exactly like Guard's.
        public Func<Func<bool>, string, bool> GuardResult = (body, what) => body();
        // (Frontends have no EVENT/STATE slot: the tick skeleton runs for EVERY actor,
        //  including the player in Cut* states.)

        void Log(string line) => Journal?.Invoke(line);

        // ── Level clock (ULevel::Tick, Engine.dll.c:262612-262641): raw delta
        // clamped to 0.005..0.1, scaled by TimeDilation, accumulated in 32.32
        // fixed point; TimeSeconds published before actor ticks. ──
        UEObject _clockLevel;
        long _clockFixed;

        public void InitializeLevelClock(UEInterpreter interp)
        {
            UEObject level = interp.GetLevelInfo();
            _clockLevel = level;
            _clockFixed = 0;
            level.Props.Put("TimeSeconds", 0f);
            // UGameEngine::LoadMap: GLevel->UpdateTime(Info) (vtable +0xe4,
            // call 0x1039d868) — at level bring-up, before GameInfo/BeginPlay.
            UpdateTime(level);
        }

        // ── ULevel::UpdateTime (Engine.dll 0x103b2400) ─────────────────────
        // appSystemTime(Year +0x3b8, Month +0x3bc, DayOfWeek +0x3c4, Day +0x3c0,
        // Hour +0x3c8, Minute +0x3cc, Second +0x3d0, Millisecond +0x3d4) —
        // GetLocalTime (Core.dll.c:66772..66790), SYSTEMTIME fields as is
        // (wDayOfWeek: 0 = Sunday). Called by LoadMap (0x1039d868) and every
        // ULevel::Tick right after TimeSeconds (0x103b70e4). The clock is a platform
        // boundary: the host supplies the local-time source (default: the process
        // clock, as in shipped).
        public Func<DateTime> LocalTimeSource = () => DateTime.Now;

        internal void UpdateTime(UEObject level)
        {
            if (level is null) return;
            DateTime t = LocalTimeSource();
            level.Props.Put("Year", t.Year);
            level.Props.Put("Month", t.Month);
            level.Props.Put("DayOfWeek", (int)t.DayOfWeek);
            level.Props.Put("Day", t.Day);
            level.Props.Put("Hour", t.Hour);
            level.Props.Put("Minute", t.Minute);
            level.Props.Put("Second", t.Second);
            level.Props.Put("Millisecond", t.Millisecond);
        }

        // SLOWED FIRST FRAMES AFTER A LOAD (ticks 2-3 only: NOT ORIGINAL, author decision 2026-11-23,
        // option 3; replaces the 2026-10-01 three-tick floor).
        //
        // The original's rule (D-31, live captures 2026-10-30c/e): HP.exe MainLoop passes the raw clock
        // difference, ULevel::Tick clamps it to 0.005..0.1. So the new level's FIRST tick needs no help here:
        // at launch the map loads before the loop starts its clock (dt ~1e-6 -> 0.005), after a travel or a
        // save load the next dt carries the whole load (0.82 s -> 0.1) — the window passes it as is
        // (hpengine/HPEngineProgram.cs keeps the loading-screen hold in that dt). Ticks 2.. are real frame
        // times; in the original the first world frames also pay Render->Precache and the first texture
        // uploads (0.046-0.376 s on the captured runs): hardware cost, not code.
        // Game data depends on that cost: in Lev_Tut1b/Lev_Tut3/Lev3_Intro Harry stands inside Trigger16
        // (Event=MU1, ReTriggerDelay 0.25) and touches it on the new level's 8th tick; Trigger.Touch rejects
        // it while Level.TimeSeconds < 0.25, so the original plays the start music only at <= ~47 fps after a
        // load (captured original: plays; the original's rule at 60 Hz: lost).
        // Rule: ticks 2..LoadStutterTicks after world bring-up get a delta of at least shipped's upper clamp
        // (0.1), standing in for the original's first-frame cost. Enabled by a host with real frame pacing;
        // fixed-step headless only with HP1_AS_PLAYER=1; a replay of the original's real dts turns it off.
        public const int LoadStutterTicks = 3;
        public bool EmulateLoadStutter { get; internal set; }   // UEGameEngine.SetRealFramePacing
        int _loadStutterTicksLeft;
        internal void ArmLoadStutter() => _loadStutterTicksLeft = LoadStutterTicks;

        public float AdvanceLevelClock(UEInterpreter interp, float realDelta)
        {
            UEInterpreter.InitRunaway();   // GInitRunaway at the start of ULevel::Tick (Engine.dll.c:262584)
            if (_loadStutterTicksLeft > 0)
            {
                bool firstTick = _loadStutterTicksLeft == LoadStutterTicks;   // the original's rule as is
                _loadStutterTicksLeft--;
                if (EmulateLoadStutter && !firstTick && realDelta < 0.1f) realDelta = 0.1f;
            }
            // ULevel::Tick, disasm 0x103b7062..0x103b70dc: fcom clamp against 0.005f
            // (0x10477bcc; less OR unordered -> 0.005f), then against 0.1f
            // (0x104737fc; not less -> 0.1f); fmul TimeDilation — the product stays in
            // the register; fst into DeltaSeconds (float); fmul 2^32 and MSVCRT _ftol
            // (import 0x1060956c) — TRUNCATION toward zero of the UNrounded product.
            // With TimeDilation = 1 (the only value in the campaign) the product is integral.
            float clamped = realDelta;
            if (!(clamped >= 0.005f)) clamped = 0.005f;
            else if (!(clamped < 0.1f)) clamped = 0.1f;
            UEObject level = interp.GetLevelInfo();
            float dilation = level.GetF(PK.TimeDilation);
            float levelDelta = clamped * dilation;
            const double fixedScale = 4294967296.0;
            if (!ReferenceEquals(_clockLevel, level))
                InitializeLevelClock(interp);
            _clockFixed = checked(_clockFixed + (long)((double)clamped * dilation * fixedScale));
            level.Props.Put("TimeSeconds", (float)(_clockFixed / fixedScale));
            UpdateTime(level);   // ULevel::Tick 0x103b70e4, right after TimeSeconds
            return levelDelta;
        }

        // ULevel::TimeSeconds (FTime, XLevel+0xdc) in seconds: shipped reads
        // `(float)(__int64)Time * 2^-32` (CheckEnemyVisible, 13478).
        internal float LevelClockSeconds => (float)(_clockFixed / 4294967296.0);

        // FTime ULevel+0xdc as is (32.32) and its override: loading a save
        // (LoadSavedWorld) and fixtures that need a level at a given clock.
        public long LevelClockFixed => _clockFixed;
        public void RestoreLevelClock(UEObject level, long clockFixed)
        {
            _clockLevel = level;
            _clockFixed = clockFixed;
        }

        // ── One actor pass of ULevel::Tick: re-reads Actors.Count, so actors
        // appended during the tick are reached later in that same tick; dead
        // entries are dropped after the pass.
        // Gating (shipped ULevel::Tick): pause is decided HERE from LevelInfo.Pauser
        // (shipped 262651: non-empty string = paused); the menu writes Pauser through real
        // bytecode (FEBook.OpenBook -> LaunchUWindow -> SetPause(true) under NM_Standalone;
        // CloseUWindow -> SetPause(false)), so there is no second owner of the signal.
        // While paused only bAlwaysTick actors run their full tick (262744, actor flag
        // 0x200000); the shipped paused path also gives the local player
        // ReadInput+PlayerInput for menu navigation — that half lives HERE, in the pass
        // itself, as in shipped (262703-262712, details at the branch below).
        // bPlayersOnly is read from LevelInfo by the pass itself: TickType 1 for the pass
        // (ULevel::Tick 0x103b70ea), Tick on ALL actors, the cut-offs inside AActor::Tick
        // (TickActorBody: 0x103b41e5, 0x103b4504; AParticleFX::Tick 0x103c3c89).
        // XLevel+0x111c / flag2&2 (0x103b3899..0x103b38b4) is the special pause
        // (bCanMoveInSpecialPause / bInSpecialPause), not bPlayersOnly. ──

        // TICK PROFILE: TickActor time per actor class and frame build time; enabled by
        // the host (HP1_TICK_PROF=1 in headless). Zero by default — zero cost (one if per actor).
        public static bool ProfileTicks;
        public static readonly Dictionary<string, (long ticks, int calls)> ProfileByClass = new(StringComparer.Ordinal);
        // Always booked (a few timestamps a tick; 2026-12-21, issue #21): the window's hitch record splits a slow tick into the
        // actor pass, and in the frame build occlusion (OccludeWorld), projection (ProjectWorld) and the surface lightmaps.
        public static long PhaseActorsTicks, PhaseOccludeTicks, PhaseProjectTicks, PhaseLightmapTicks;
        public static long ProfileActorsTicks, ProfileFrameTicks, ProfileProjectTicks, ProfileLightmapTicks;   // Project — the ProjectWorld share inside Frame

        readonly HashSet<UEObject> _passVisiting = new();

        // ── ULevel::Ticked (ULevel+0x10c) and AActor.bTicked (AActor+0x28 bit 11,
        // `var transient const bool bTicked`, Engine.u) ───────────────────────────
        // The once-per-tick guard of the original is a parity bit, not a per-pass set:
        //   AActor::Tick 0x103b387c..0x103b3893: after Owner->Tick, `(flags>>11)&1 ==
        //     XLevel->Ticked` -> return 1 (0x103b430c) — the actor does not tick;
        //   0x103b393c..0x103b395e: bTicked = Ticked, then the body;
        //   ULevel::Tick tail 0x103b74cc..0x103b74db: Ticked = !Ticked (every path);
        //   SpawnActor (Engine.dll.c:20191-20193): bTicked = !Ticked (ticks this pass).
        // Ticked is not serialized (ULevel::Serialize) and no constructor/LoadMap writes
        // it: a new ULevel comes from StaticAllocateObject [HP1 0x101618e0] -> InitProperties
        // [HP1 0x1015bc70] (class defaults from +0x28, the rest zero-filled), then ULevel::ULevel()
        // [HP1 0x1034c9b0], which never touches +0x10c. The same path serves the first LoadMap,
        // a travel and a save load (live: Ticked 0 at the first tick in all three,
        // audit/captures_2026-10-30e §8; D-17 closed). A new level starts at 0, and bTicked is transient, so every PLACED actor
        // starts at 0 too — the FIRST ULevel::Tick after LoadMap skips all of them
        // (live original: positions and CutScene nCurAction
        // unchanged after tick 0); actors spawned during load (bTicked = 1) do tick.
        public bool LevelTicked { get; private set; }
        static readonly object BoxFalse = false, BoxTrue = true;

        // ULevel+0x111c: the special pause (AActor::Tick's gate, TickActorGates). HP1 has no writer; HP2's
        // UGameEngine::InputEvent toggles GLevel's on a Delete press with [HGame.baseConsole] bDebugMode=True
        // (UEInput.InputEvent). Not serialized by the port's save.
        public bool SpecialPause { get; internal set; }

        // The special-pause gate of AActor::Tick, after the bTicked test: (input: a PlayerPawn with a Player reads its
        // input first — HP2 only [HP2 0x103c0ea3..0x103c0f0f]; tick: false = AActor::Tick returns 1; inPause: the
        // bInSpecialPause written when it goes on) [HP1 0x103b3899..0x103b38b4] [HP2 0x103c0e99..0x103c0f26].
        internal static (bool input, bool tick, bool inPause) SpecialPauseGate(bool hp2, bool pause, bool playerWithPlayer, bool canMove)
            => !pause ? (false, true, false) : (hp2 && playerWithPlayer, canMove, true);

        // AActor::Tick head (0x103b3840..0x103b395e): Owner->Tick first, then the
        // bTicked == ULevel::Ticked guard, then bTicked = Ticked and the body.
        readonly HashSet<UEObject> _ownersOutsideWarned = new();

        // The simulated pawn branch (Pawn && Role == ROLE_SimulatedProxy,
        // disasm 0x103b3d87..0x103b3f80: trace under the feet, zone gravity,
        // moveSmooth(Velocity·dt), Tick event) is NOT PORTED — STOP. Such a pawn ticks
        // through the common branch; the divergence is reported loudly, once per actor.
        readonly HashSet<UEObject> _simulatedPawnWarned = new();
        // One destroy delegate per interpreter instead of a closure per call (allocation only; called synchronously).
        UEInterpreter _fxDestroyInterp;
        Action<UEObject> _fxDestroy;
        // Measurement taps: AParticleFX::Tick's prelude and
        // AParticleFX::InitExecution, observed at entry and exit; null in production.
        public static Action<UELevelRuntime, UEObject, float, bool> ParticleTickTap;
        public static Action<UEObject, bool> ParticleInitTap;

        // ── ULevel::DestroyActor (Engine.dll.c:252940). Every event below runs
        // on a LIVE actor — the script-visible bDeleteMe (our Destroyed flag)
        // flips only at the END (253087); the bDeleteMe re-check after each
        // event handles a recursive Destroy completing first. ──
        // Length of the Level->FirstDeleted list (ULevel+0x100): actors destroyed since
        // the last CleanupDestroyed: their names, as the list's actors are named in the level package.
        readonly List<string> _firstDeleted = new();
        public int FirstDeletedCount => _firstDeleted.Count;

        // The FirstDeleted list freed by CleanupDestroyed: `delete` of every actor on it (the virtual destructor, slot +0xc
        // with 1 [HP2 0x103b191f..0x103b1925]; HP1 the same body, Engine.dll.c:23740) -> ~UObject -> UnhashObject: the
        // names leave the package, so MakeUniqueObjectName can hand them out again (PrivetDr's CreatureGenerator crowd:
        // a GFemSly3 spawn takes GFemSly17 once the destroyed GFemSly17 is freed).
        void FreeFirstDeleted()
        {
            foreach (string n in _firstDeleted) if (n is not null) _occupiedObjectNames.Remove(n);
            _firstDeleted.Clear();
        }

        // ── ULevel::SetActorZone (vtable 0xb0, Engine.dll.c FUN_103acdd0): the
        // full shipped lifecycle. On a zone change (old Region.Zone != new):
        // with !bTest the OLD zone gets ActorLeaving and the actor gets
        // ZoneChange(new) BEFORE the Region write, the NEW zone gets
        // ActorEntered after it (256399-256414). Same zone → silent iLeaf/
        // ZoneNumber refresh (256393). A Pawn then re-derives FootRegion
        // (Location - (0,0,CollisionHeight)) and HeadRegion (Location +
        // (0,0,EyeHeight)) with FootZoneChange/HeadZoneChange fired BEFORE
        // each write (256416-256464), and mirrors Region.Zone into
        // PlayerReplicationInfo.PlayerZone (256465-256468; the NetMode check is
        // always true standalone). Water/pain/destructive behaviour lives in
        // the SCRIPT bodies these events reach via the VM — not here. ──
        // Test probe: (actor, the location SetActorZone was given, whether the actor is linked in the collision hash).
        internal Action<UEObject, Vector3, bool> SetActorZoneProbe;

        // ── The walking/falling GEOMETRY hooks (the physics state machines
        // below are Core and identical on every frontend). WalkMoveHook commits
        // a swept move of `delta` (rotation
        // unchanged) and reports the shipped FCheckResult essentials.
        // LineTraceHook is the NON-committing ULevel::Trace/SingleLineCheck
        // (vtable +0xc4): start→end with an explicit extent and the shipped
        // ETraceFlags (Pawns=1, Movers=2, Level=4, ...) — unpadded, unlike
        // the MoveActor sweep; a world/BSP hit reports the LevelInfo actor.
        // FarMoveHook is ULevel::FarMoveActor (vtable +0x90, bNoCheck=0) —
        // the walking ledge-stop restores OldLocation through it (136406).
        public delegate (float Fraction, Vector3 Normal, UEObject HitActor) WalkSweepDelegate(
            UEInterpreter interp, UEObject pawn, Vector3 delta);
        public WalkSweepDelegate WalkMoveHook;
        // Returns the full LineCheckHit (Location/Node too): the physWalking trace writes
        // the call's shared FCheckResult entirely (see WalkTrace). The tuple
        // (Blocked, Time, Normal, Actor) converts into it implicitly — Location zero,
        // Node −1.
        public delegate LineCheckHit
            LineTraceDelegate(UEInterpreter interp, UEObject actor, Vector3 start, Vector3 end,
                Vector3 extent, int traceFlags);
        public LineTraceDelegate LineTraceHook;
        public Func<UEInterpreter, UEObject, Vector3, bool> FarMoveHook;

        // Diagnostic gates for the walking trace lines (headless: TraceMovesNow).
        public Func<bool> TraceMovesHook;

        // Measurement tap: PerformPhysics entry (true) and exit
        // (false) of one actor. Observes only; null in production.
        public static Action<UELevelRuntime, UEObject, int, float, bool> PerformPhysicsTap;

        // ── UInput::ReadInput(-1.0) (Engine.dll.c:52558-52613): the input
        // layer walks the viewport actor's properties once (cached per class),
        // collecting the CPF_Input entries (+0x3c bit 4 = 0x4), and on the
        // -1.0 reset multiplies every FLOAT one by zero (52607-52608 with
        // fVar2=0). Only floats — the property's class chain is tested
        // against UFloatProperty (52601-52605); input BYTES/BOOLS survive.
        // Shipped calls this right after the PlayerTick event (128696). ──
        static readonly Dictionary<UClass, List<string>> _inputFloatProps = new(UERefComparer<UClass>.Instance);

        // The shared MSVCRT stream (shipped appFrand) for the physics bodies
        // that consume RNG (processLanded's Carcass slide, 34122). Frontends
        // wire it to the ONE global stream; a reached consumer without the
        // hook is a loud modelling error, never a silent skip.
        // The VALUE is st0 of appFrand(): rand()·C in a 64-bit mantissa, NOT rounded
        // to float. Shipped gameplay bodies (PC64) compare it with `fcomp` and build
        // 2f−1 from it before any memory store; only a consumer whose disasm has
        // `fstp dword` rounds it.
        public Func<HP1.Core.X87Ext> FrandHook;

        // ── Collision hash maintenance ─────────────────────────────────────
        // The hash STATE is Core state; the MAINTENANCE follows it
        // here, so the shipped call sites (SpawnActor, DestroyActor,
        // MoveActor, FarMoveActor, SetCollision) drive Core code directly
        // instead of calling out to a frontend delegate and back. The handle
        // maps are the replica's actor↔handle identity — they belong to the
        // same owner as the replica itself.
        readonly Dictionary<UEObject, int> _hashHandle = new Dictionary<UEObject, int>();
        // handle -> actor: _coll[handle].Actor (UELevelRuntime.CollisionHash.cs, the dense collision data)
        int _nextHashHandle;

        // Serialized UPrimitive bounds (FBox + FSphere) per Model export, read
        // from the .unr by the frontend's package layer — the data source for
        // the brush extent box and the brush trace gates.
        public Dictionary<int, BrushBounds> BrushBoundsByExport = new Dictionary<int, BrushBounds>();

        string _brushMapPath;
        readonly Dictionary<int, HeadlessBspModel> _brushModels =
            new Dictionary<int, HeadlessBspModel>();

        // The whole collision world in ONE call, in the order the parts depend
        // on each other. A frontend must not re-derive the steps and their order:
        // skipping them leaves a null Bsp and an InitCollisionHash that throws on
        // the first brush or mesh actor.
        //
        // Actor population stays with the frontend (each builds actors its own
        // way); call this BEFORE it, then InitCollisionHash() after.
        // Diagnostic only: the frontend's rendering of a function's native
        // candidates for the lifecycle journal. Never affects what runs.
        public Func<UFunction, string> LifecycleCandidatesHook;

        // The level bound by the LOAD OF THIS world. Written next to the binding itself
        // (UEActorGraphLoader) so "bound" and "owned" cannot diverge; read only by teardown.
        UEObject _boundLevel;

        // And WHICH interpreter holds the binding: teardown must know not only WHAT to
        // release but from WHOM; releasing via a foreign interpreter would waste the token
        // and leave the real owner bound.
        UEInterpreter _boundInterp;

        // The whole world in one call: geometry, brush source, actor graph. Either
        // all of it is loaded from the SAME map, or none of it is.
        //
        // The pieces were reachable individually, and that is exactly how a
        // frontend ends up with one map's BSP next to another's actors — each
        // step looked fine on its own. Actor population stays the caller's (it
        // decides what to do with the entries); InitCollisionHash comes after.
        // Level package name = the Outer of its actors (UObject::GetPathName). Shipped
        // LoadMap loads the package by URL.Map, and the package name is the base of the file
        // name built from the URL (case as in the URL). A travel request puts it into
        // _pendingLevelPackage (TryTakeLevelTravel) and the load takes it; without a request
        // (first map, Entry world, fixtures) — the file name base.
        public string LevelPackageName { get; internal set; }
        string _pendingLevelPackage;

        UEMeshBounds _meshBounds;

        readonly Dictionary<UEObject, List<AnimChannelEntry>> _animChannels =
            new Dictionary<UEObject, List<AnimChannelEntry>>();

        // Texture object the native hands to script. The cache is not an optimisation:
        // shipped returns THE SAME UTexture for one texture, and a fresh object per step
        // would break reference comparison in script.
        private readonly Dictionary<string, UEObject> _traceTextureObjects =
            new(UEPropNameComparer.Instance);

        // The single texture-data reader for all frontends.
        public UETextureFactsReader TextureFacts { get; } = new UETextureFactsReader();

        // ── ULevel::MultiLineCheck (thunk 72338 -> body FUN_103ac620, 255981) ──
        // THE query every sweep and trace goes through. Ported whole, because the
        // parts are not separable: the world hit SHORTENS the actor ray, that
        // shortening rescales every actor time back to the full span, and the
        // mover/world coincident-face dedup only exists inside that composition.
        //
        //   checkActors — shipped param_11. MoveActor passes 0x1dc & 1
        //                 (bCollideActors); SingleLineCheck passes flags & 0x17.
        //                 When false, ONLY Mover hits survive the walk.
        //   levelInfo   — shipped param_12: non-null runs the world phase and
        //                 becomes the world hit's Actor. The world hit is NOT a
        //                 special "Actor == null" case: shipped puts it in the
        //                 same list and recognises it later as Actor == Level
        //                 (0x7c, 123958), whose block flag is bCollideWorld —
        //                 exactly IsBlockedBy's world leg.
        //
        // Blocking is deliberately NOT decided here: shipped leaves it to the
        // caller, which tests IsBlockedBy against the MOVING actor.
        //
        // Shipped execTrace COPIES FCheckResult.Location (156122-156125) instead
        // of rebuilding it from the fraction, and the two genuinely differ:
        // ActorBoxTrace.LineCheck sets `Location = ray(Time) - Normal*(Normal|Extent)`
        // (UEBspCollision), so ANY non-zero-extent box trace lands off the
        // ray by the support distance (they coincide only for a ZERO extent against a
        // cylinder). Pinned end-to-end by trace_copies_result_location_box_extent.
        // Execution counter of the coincident-face branch (fixture --moverspot).
        public int CoincidentFaceHits;

        // DIAGNOSTIC CAPTURE OF TRACE QUERIES. Needed by exactly one consumer — the
        // comparison with the shipped body under unicorn:
        // the oracle must be fed THE SAME trace answers and the port must present the query
        // SEQUENCE, otherwise only the result would be compared and a wrongly built probe
        // would pass unnoticed (check the order, not just the return). Always null in production.
        public Action<Vector3, Vector3, Vector3, int, float> LineCheckProbe;
        // Measurement tap:
        // the query and the port's answer of every SingleLineCheck. Observes only; null in production.
        public static Action<UELevelRuntime, UEObject, UEObject, Vector3, Vector3, Vector3, int, LineCheckHit> SingleLineCheckTap;
        // Judge seam (audit/hp2_actor_judge.sh): the level about to run the GameInfo event (InitGame: its actors as LoadMap
        // left them; Login: after BeginPlay, right before SpawnPlayActor's Login), the probe's pevent= point;
        // ScreenActorsByGameState: at that body's entry (tools/hp2/progress_judge.py's pre-screen start state).
        public static Action<UELevelRuntime, string> EventTap;
    }
}
