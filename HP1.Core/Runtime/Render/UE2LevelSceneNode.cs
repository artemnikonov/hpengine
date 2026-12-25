// HP3 stage 4 (D-93): the Core frame owner - FLevelSceneNode::Render [HP3 Engine 0x1049d650] and the parts of RenderLevel
// [0x104be510] around the BSP walk (the view / projection transforms, the walk, the sky scene nodes, the BSP draw lists, the
// sorted surfaces), the sky scene node [0x1049ad80] and the child FLevelSceneNode constructor [0x104970a0], ported from the
// HP3 Engine.dll disassembly (Russian EA release). x87 at PC53. Judge: tools/hp3/bsp_judge.py frame.
// What RenderLevel calls and this port does not draw yet is listed, in call order, in UE2LevelFrame.NotPorted (never
// silently): the dynamic actors (collection 0x104be760.., render 0x104bb6b0), FStaticMeshBatchList::Render 0x104a4bf0,
// ATerrainInfo::RenderDecorations (ATerrainInfo::Render runs through UE2LevelFrame.Terrain), the coronas 0x1049b1c0, temp lines.
// Paths with no shipped game trigger stop loudly (editor, Pixomatic, device stencil masks, hit testing).
// Rendering uses no random numbers here; a renderer this frame calls that needs them takes UE2LevelFrame.RenderRandom,
// never the game stream (CLAUDE.md §2).
using System;
using System.Collections.Generic;
using System.Linq;
using HP1.Core;
using Vector3 = HP1.UEScript.UEVector;

namespace HP1.UEScript.Render
{
    // One frame's inputs: what the original reads of the viewport, its actor, the render device and the level while it renders.
    public sealed class UE2LevelFrame
    {
        public UE2Model Model;                      // Level->Model
        public IUE2WalkScene Scene;                 // zone actors, brush polys, sorting, anti-portals
        public int Width, Height;                   // Viewport +0x8c / +0x90
        public float ViewportScaleX = 1f, ViewportScaleY = 1f;   // Viewport +0x94 / +0x98
        public int RendMap;                         // Viewport->Actor +0x5d0
        public uint ShowFlags;                      // Viewport->Actor +0x5c4
        public bool ActorMisc1;                     // Viewport->Actor +0x5c8 (RendMap 16's lighting)
        public byte Stencil;                        // Viewport +0x154: the next free stencil bit (each child node takes one)
        public bool NoVisibility;                   // Viewport +0x158
        public bool HitTesting;                     // Viewport +0x160
        public float ViewActorFov;                  // Viewport->Actor FovAngle (+0x404)
        // Test aid (the frame census, runtime_poc HP3_BOOT_CAM): replaces the FPlayerSceneNode constructor's Location, Rotation
        // and FOV after PlayerCalcView, as the live probe's CAM= does (tools/hp3/hp3drawlog.c K_CTOR); null in the game.
        public (Vector3 Loc, UERotator Rot, float Fov)? CameraOverride;
        public (Vector3 Loc, UERotator Rot, float Fov)? Camera;   // the camera this frame was drawn from (read by the census only)
        public bool DeviceFlag54, DeviceFlag58;     // the render device +0x54 (static lightmap texture), +0x58 (stencil masks)
        public bool UseFixedVisibility;             // PlayerController +0x578 bit 0x800000
        public float[] RenderWorldToCamera;         // PlayerController +0x630
        public bool DecoLayers;                     // Viewport->GetOuter() (UClient) +0x58
        public bool LevelHas1160;                   // ULevel +0x1160 != 0 (FUN_103cfec0's list; not identified)
        public bool HasLineBatcher; public int TempLines;   // GTempLineBatcher != NULL, its line count
        public bool StatsOn;                        // any toggle FStats::Render reads (Engine +0x5c..+0x8c, GStats +0x114/+0x118)
        public UE2FogSource FogVolume;              // the top view's fog volume (UE2LevelFog.Apply step 1), null: none
        public UE2FogState FogState = new();        // PlayerController LastDistanceFog* .. LastZone (+0x698..+0x6ac)
        public IList<UE2WalkLight> Lights = Array.Empty<UE2WalkLight>();             // RenderLevel's collected root lights
        public IList<UE2WalkProjector> Projectors = Array.Empty<UE2WalkProjector>(); // and projectors
        // the level's projector list (XLevel +0x1138, UE2ProjectorWorld.LevelProjectors) and the gate of FProjectorRenderInfo::Render;
        // null: not supplied (RenderLevel then collects none and lists it)
        public UE2ProjectorWorld ProjectorWorld;
        public IReadOnlyList<UE2ProjectorRenderInfo> ProjectorInfos = Array.Empty<UE2ProjectorRenderInfo>();   // RenderLevel's collected infos (ebp-0xd4c), Projectors' order
        public Func<float> LevelTime;               // Level.TimeSeconds (+0x488)
        public UEObject ViewActor;                  // the scene node's view actor (+0x1c4): PlayerCalcView's ViewActor
        public UEObject ViewportActor;              // Viewport->Actor (+0x34): the player controller
        public IList<UE2WalkAntiPortal> DynamicAntiPortals = Array.Empty<UE2WalkAntiPortal>();
        public Action WorldSpaceOverlays;           // myHUD.WorldSpaceOverlays (script), null: no HUD
        // The level's actor render data and the actor half of RenderLevel (collection, the leaf body, the visible and sorted
        // actors, FStaticMeshBatchList::Render); null: listed in NotPorted.
        public UE2LevelRender Actors;
        public Action<Vector3, float[]> AudioUpdate;   // Engine->Audio->Update(&SceneNode): ViewOrigin, CameraToWorld; null: no Audio
        // The ATerrainInfo of zone z's Terrains[k] (zone actor +0x418) as loaded (UE2TerrainRenderData; its first Render runs
        // CheckComputeDataOnLoad), the same object every frame; null hook: ATerrainInfo::Render listed in NotPorted.
        public Func<int, int, UE2TerrainRenderData> Terrain;
        public UE2TerrainDevice TerrainDevice = new();   // the render device's caps ATerrainInfo reads (GetRenderCaps)
        public HP1.Core.MsvcRandom RenderRandom;    // the render stream (never the game's)
        public readonly List<string> NotPorted = new();
        internal UE2LevelSceneNode Current;         // [0x109422f0]: the RenderLevel that collected the frame's lists
        public UE2LevelSceneNode LodNode;           // Viewport +0x150: the player scene node UGameEngine::Draw made [0x10417fd2]
        public Func<Vector3, int> ZoneNumberAt;     // PointRegion(location).ZoneNumber of the level
        public bool ShadowNode;                     // the frame of an FShadowSceneNode (UE2ShadowBitmap): its FilterAttachment
        // the frame a nested scene node draws with (UShadowBitmapMaterial::Get): the same level, lists and inputs
        public UE2LevelFrame Clone() => (UE2LevelFrame)MemberwiseClone();
        readonly Dictionary<int, UE2VertexStream> streams = new();
        public UE2VertexStream StreamOf(int section)
            => streams.TryGetValue(section, out var s) ? s : streams[section] = UE2BspDrawList.SectionStream(Model, section);
    }

    public sealed class UE2LevelSceneNode
    {
        static X87Ext X(float v) => X87Ext.From(v);
        static readonly float[] Identity = { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1 };   // Core ?Identity@FMatrix@@2V1@A

        public readonly UE2LevelFrame F;
        public readonly UE2LevelSceneNode Parent;   // +0x0c
        public readonly int Depth;                  // +0x10
        public UE2SceneMatrices.View View;          // +0x14 .. +0x1b8
        public Vector3 ViewOrigin;                  // +0x194
        public int ViewZone, ExcludeZone = -1;      // +0x1c8, +0x1cc
        public byte StencilBit;                     // +0x1d0
        // NOT ORIGINAL, render only (D-93 "HP3 display interpolation"): the node's view across ticks - the camera's node, a
        // child by its parent and zone (the sky, a portal) - the key of its view transform (UE2RenderCommand.InterpKey)
        public string InterpKey => Parent is null ? "view" : Parent.InterpKey + "/" + ViewZone;
        public UE2BspWalk Walk;                     // this frame's walk (after Render)
        UE2ProjectorBatches Batches;                // this RenderLevel's batch list (made in Render); ATerrainInfo::Render adds to it too
        internal UE2ProjectorBatches ProjectorBatches => Batches;   // the static mesh draws add to it too

        UE2LevelSceneNode(UE2LevelFrame f, UE2LevelSceneNode parent)
        {
            F = f; Parent = parent; Depth = parent == null ? 0 : parent.Depth + 1;
        }

        // Original: Engine.dll ??0FCameraSceneNode@@QAE@PAVUViewport@@PAVFRenderTarget@@PAVAActor@@VFVector@@VFRotator@@M@Z [HP3 0x1049aa90]
        // (with ??0FLevelSceneNode@@QAE@PAVUViewport@@PAVFRenderTarget@@@Z [HP3 0x10496fb0]: Parent 0, Depth 0, ViewZone and
        // +0x1cc -1, +0x1d0 0): ViewOrigin, ViewZone (the caller's PointRegion of the origin), UpdateMatrices.
        public static UE2LevelSceneNode Camera(UE2LevelFrame f, Vector3 origin, UERotator rotation, float fov, int viewZone)
        {
            var n = new UE2LevelSceneNode(f, null) { ViewOrigin = origin, ViewZone = viewZone };
            n.View = UE2SceneMatrices.ComputeAll(origin, rotation, fov, f.Width, f.Height, f.ViewportScaleX, f.ViewportScaleY, f.RendMap);
            return n;
        }

        // Original: Engine.dll ??0FSkySceneNode@@QAE@PAVFLevelSceneNode@@H@Z [HP3 0x1049ad80]: the zone actor Z of the zone
        // (Model Zones[zone].ZoneActor, LevelInfo when none: the scene's ZoneActor); Local = (Translation(-Z.Location) *
        // InverseRotation(Z.Rotation)) * Translation(Parent.ViewOrigin) [two FMatrix::operator*, 0x1049afc6 / 0x1049aff1].
        static UE2LevelSceneNode Sky(UE2LevelSceneNode parent, int zone)
        {
            var z = parent.F.Scene.ZoneActor(zone);
            var t = new float[] { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, -z.Location.x, -z.Location.y, -z.Location.z, 1 };
            var o = parent.ViewOrigin;
            var back = new float[] { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, o.x, o.y, o.z, 1 };
            var local = UEHp3Matrix.Mul(UEHp3Matrix.Mul(t, UEHp3Matrix.InverseRotation(z.Rotation)), back);
            return Child(parent, zone, local);
        }

        // Original: Engine.dll ??0FLevelSceneNode@@QAE@PAV0@HVFMatrix@@@Z [HP3 0x104970a0] (after ??0FSceneNode@@QAE@PAV0@@Z
        // [HP3 0x10496960]: the parent's matrices copied, Depth + 1): ViewZone = zone, +0x1cc -1, +0x1c4 0; +0x1d0 = the
        // viewport's stencil byte, which then shifts left one; +0x14 = Local * Parent.+0x14; +0x54 = Parent.+0x54 *
        // Inverse(Local); +0x114 = +0x14 * +0x94; +0x154 = +0xd4 * +0x54; +0x1b8 = Determinant(+0x114); ViewOrigin =
        // (Parent.ViewOrigin, 1) * Inverse(Local); +0x1a0 / +0x1ac = (2 / SizeX, 0, 0, 0) / (0, 2 / SizeY, 0, 0) * +0x154.
        static UE2LevelSceneNode Child(UE2LevelSceneNode parent, int zone, float[] local)
        {
            var f = parent.F;
            var n = new UE2LevelSceneNode(f, parent) { ViewZone = zone, StencilBit = f.Stencil };
            f.Stencil = (byte)(f.Stencil << 1);
            float[] inv = UE2SceneMatrices.Inverse(local);
            var p = parent.View;
            var v = new UE2SceneMatrices.View { Projection = p.Projection, InvProjection = p.InvProjection };
            v.WorldToCamera = UEHp3Matrix.Mul(local, p.WorldToCamera);
            v.CameraToWorld = UEHp3Matrix.Mul(p.CameraToWorld, inv);
            v.WorldToScreen = UEHp3Matrix.Mul(v.WorldToCamera, v.Projection);
            v.ScreenToWorld = UEHp3Matrix.Mul(v.InvProjection, v.CameraToWorld);
            v.Determinant = UEHp3CoreMath.Determinant(v.WorldToScreen);
            n.ViewOrigin = UEHp3Matrix.Transform(parent.ViewOrigin, 1f, inv);
            v.ScreenX = UE2SceneMatrices.ScreenAxis(true, f.Width, v.ScreenToWorld);
            v.ScreenY = UE2SceneMatrices.ScreenAxis(false, f.Height, v.ScreenToWorld);
            n.View = v;
            return n;
        }

        static UE2FogSource Fog(UE2WalkZoneActor z)
            => new() { DistanceFog = (z.Flags414 & 4) != 0, Color = z.FogColor, Start = z.FogStart, End = z.FogEnd, BlendTime = z.BlendTime };

        bool Lit => F.RendMap is 5 or 7 or 8 or 0x1e || (F.RendMap == 0x10 && F.ActorMisc1);   // RenderLevel 0x104be6f5
        UE2BspView BspView => new() { RendMap = F.RendMap, ShowFlags = F.ShowFlags, ActorFlag5C8 = F.ActorMisc1, HitTesting = F.HitTesting, DeviceFlag54 = F.DeviceFlag54 };

        // Original: Engine.dll ?Render@FLevelSceneNode@@UAEXPAVFRenderInterface@@@Z [HP3 0x1049d650] (game path: GIsEditor 0)
        public void Render(UE2RenderList ri)
        {
            ri.PushState();
            // 0x1049d7fb / 0x1049dc28: a node with a stencil bit masks itself with a full-screen tile when GIsEditor or the
            // device's +0x58 is set (the live D3D device draws none)
            if (StencilBit != 0 && F.DeviceFlag58)
                throw new NotSupportedException("FLevelSceneNode::Render: the stencil mask tile (render device +0x58) [0x1049d809] is not ported");
            bool wire = UE2BspDrawList.IsWire(F.Model, F.RendMap);
            UE2LevelFog.Apply(ri, Parent != null, F.FogVolume, Fog(F.Scene.ZoneActor(ViewZone)), ViewZone, F.ShowFlags, wire, F.FogState);
            RenderLevel(ri);
            // 0x1049dc08: the top node of a level with +0x1160 calls FUN_103cfec0 (not identified)
            if (Parent == null && F.LevelHas1160) F.NotPorted.Add("FUN_103cfec0 (ULevel +0x1160) [0x1049dc23]");
            // 0x1049dcc1: GTempLineBatcher in this node's view
            if (F.HasLineBatcher)
            {
                ri.PushState();
                ri.SetTransform(1, View.WorldToCamera, InterpKey);
                ri.SetTransform(2, View.Projection, InterpKey);
                if (F.TempLines != 0) F.NotPorted.Add("FTempLineBatcher::Render lines [0x1049dcf6]");
                ri.PopState();
            }
            F.WorldSpaceOverlays?.Invoke();            // 0x1049dd02: myHUD (+0x6d8) ProcessEvent(ENGINE_WorldSpaceOverlays)
            ri.PopState();                             // (GStatGraph [0x10950bd8]: the stats display, not created in play)
        }

        // Original: Engine.dll not exported: FUN_104be510 [HP3 0x104be510] (RenderLevel; called by FLevelSceneNode::Render
        // 0x1049dc03), the game path (GIsEditor 0, GIsPixomatic 0, render device +0x58 0).
        void RenderLevel(UE2RenderList ri)
        {
            var model = F.Model;
            var Actors = F.Actors;
            Actors?.NextStamp();
            // 0x104be627: the view transform (the actor's fixed RenderWorldToCamera with UseFixedVisibility), the projection,
            // and the cull mode by the sign of +0x1b8 (fcomp 0; test ah, 5; jp: 1 only below zero)
            ri.SetTransform(1, F.UseFixedVisibility ? F.RenderWorldToCamera : View.WorldToCamera, F.UseFixedVisibility ? null : InterpKey);
            ri.SetTransform(2, View.Projection, F.UseFixedVisibility ? null : InterpKey);
            ri.SetCullMode((X87Ext.Fcom(X(View.Determinant), X(0f)) & 5) == 1 ? 1 : 0);
            if (F.Current == null)
            {
                // 0x104be6a0..0x104bea96: the first RenderLevel of the frame collects the dynamic actors, the lights and the
                // projectors (inputs here: F.DynamicActors, F.Lights, F.Projectors); a lit top view then bumps the revisions
                // of the lightmaps in Model +0x100 (FLightMap +0x24, its FLightMapTexture +0x68) and empties the list.
                if (Parent == null && Lit)
                {
                    foreach (int i in model.DirtyLightMaps)
                    {
                        model.LightMaps[i].Int24++;
                        model.LightMapTextures[model.LightMaps[i].Index08].Int68++;
                    }
                    model.DirtyLightMaps.Clear();
                }
                if (F.ProjectorWorld != null)
                {
                    var taken = UE2FrameProjectors.Collect(F.ProjectorWorld.LevelProjectors, F.LevelTime(), F.ProjectorWorld.EngineRenders, FilterProjector);
                    var walk = new UE2WalkProjector[taken.Count];
                    for (int i = 0; i < walk.Length; i++) walk[i] = new UE2WalkProjector { Id = i, Center = taken[i].BoxCenter, Extent = taken[i].BoxExtent };
                    F.Projectors = walk;
                    F.ProjectorInfos = taken;
                }
                else F.NotPorted.Add("RenderLevel: the level projector list [0x104be8d1..0x104bea04] is not supplied");
                F.Current = this;
                if (Actors != null) F.Lights = Actors.Collect(this, Lit);
                else F.NotPorted.Add("root lights / dynamic actors not collected [0x104be6a0..0x104be8d1]");
            }
            var za = F.Scene.ZoneActor(ViewZone);
            bool wire = UE2BspDrawList.IsWire(model, F.RendMap);
            float far = UE2SceneMatrices.FarDistance((int)za.Flags414, za.FogEnd, F.ShowFlags, F.FogState.CurrentDistanceFogEnd);
            var frustum = UE2SceneMatrices.Frustum(View, ViewOrigin, F.RendMap, wire, far);
            byte stencilAtWalk = F.Stencil;
            // [0x104bec83]: this RenderLevel's FProjectorRenderBatch list (the head saved, cleared; restored at 0x104c0469). Without
            // a projector world (listed above: the walk's projectors then have no infos) none: AddNode's projector part not run.
            var batches = F.ProjectorWorld == null ? null : new UE2ProjectorBatches
            {
                Time = F.LevelTime?.Invoke() ?? 0f,
                EngineRenders = F.ProjectorWorld.EngineRenders,
                Infos = F.ProjectorInfos,
                Resolve = ri.Binder is { } bd ? bd.Node : null,
            };
            Batches = batches;
            Walk = UE2BspWalk.Run(model, F.Scene, ViewOrigin, View.ScreenToWorld, frustum, ViewZone, ExcludeZone, Parent != null, Depth,
                F.ShowFlags, F.Stencil != 0, F.NoVisibility, F.ViewActorFov, F.Lights, F.Projectors, F.DynamicAntiPortals, ri, F.StreamOf,
                Actors == null ? null : (w, leaf) => Actors.Leaf(this, w, leaf), batches);
            Actors?.GlobalList(this, Walk);
            // the sky scene nodes ProcessNode made [0x104bd069], in creation order; each takes the next stencil bit
            var children = new List<UE2LevelSceneNode>();
            foreach (int zone in Walk.SkyNodes)
            {
                if (F.Stencil == 0) throw new NotSupportedException("RenderLevel: the viewport's stencil bits ran out during the walk (the original stops making sky nodes)");
                children.Add(Sky(this, zone));
            }
            // 0x104bf8b6: the child scene nodes (list head first: the last made first) render, then a depth clear
            if (F.HitTesting) throw new NotSupportedException("RenderLevel: hit testing (Viewport +0x160) is an editor path, not ported");
            // 0x104bf876..0x104bf8a9: neither the children nor the depth clear when GIsPixomatic && device +0x70, GIsEditor,
            // or device +0x58 (the game path has GIsPixomatic 0 and GIsEditor 0; the device's +0x58 is the input)
            if (!F.DeviceFlag58)
            {
                for (int k = children.Count - 1; k >= 0; k--) children[k].Render(ri);
                if (children.Count != 0) ri.Clear(false, 0xff000000, true, 1f, false, 0);
            }
            // 0x104bf914: terrain zones (ShowFlags 0x40000)
            if ((F.ShowFlags & 0x40000) != 0)
                foreach (int z in TerrainZones())
                {
                    var inv = F.Scene.ZoneActor(z).TerrainInverted;
                    for (int k = 0; k < inv.Length; k++)
                    {
                        // per terrain [0x104bfe71..0x104bfeed] (the Pixomatic branch 0x104bf9d3 not taken): PushState, an
                        // inverted terrain's cull mode (1 unless the determinant compares below zero), Render, PopState
                        ri.PushState();
                        if (inv[k]) ri.SetCullMode((X87Ext.Fcom(X(View.Determinant), X(0f)) & 5) == 1 ? 0 : 1);
                        var t = F.Terrain?.Invoke(z, k);
                        if (t == null) F.NotPorted.Add($"ATerrainInfo::Render zone {z} [0x104bfee4]");
                        else if (t.CollapsedLayers != null) throw new NotSupportedException("ATerrainInfo::Render with CollapsedLayers: path B reads the viewport's +0x74 -> +0x6c (not read)");
                        else UE2TerrainDraw.Render(t, F.TerrainDevice, TerrainView(z), ri);
                        ri.PopState();
                    }
                }
            // 0x104bff2a: the draw lists (list head first: the last made first) in the identity transform
            ri.PushState();
            ri.SetTransform(0, Identity);
            for (int k = Walk.DrawListOrder.Count - 1; k >= 0; k--)
            {
                var dl = Walk.DrawLists[Walk.DrawListOrder[k]];
                dl.Render(ri, BspView, model);
            }
            if (Actors != null) Actors.RenderVisible(ri, this, Walk);
            else F.NotPorted.Add("the visible actors 0x104bb6b0, FStaticMeshBatchList::Render [0x104bff93]");
            batches?.RenderAndClear(ri);                                // [0x104bffa5]
            ri.PopState();
            // 0x104c0335: the sorted list head first (the walk inserted at the head: back to front); a surface is drawn
            // through a one-node draw list on the stack (AddNode, Render) inside PushState / PopState
            var deferred = new List<object>();                          // [ebp-0x34] (0x104c032c): AlphaSortLayer > 0 actors
            for (int k = Walk.Sorted.Count - 1; k >= 0; k--)
            {
                var (node, lights, proj, actor) = Walk.Sorted[k];
                if (actor != null) Actors.RenderSorted(ri, this, Walk, actor, deferred);
                else
                {
                    int sec = model.Nodes[node].Int60;
                    var dl = new UE2BspDrawList(model, sec, F.StreamOf(sec));
                    ri.PushState();
                    dl.AddNode(node, lights, proj, batches);
                    dl.Render(ri, BspView, model);
                    ri.PopState();
                }
                batches?.RenderAndClear(ri);                            // [0x104c042e], after every entry
            }
            // 0x104c0478: terrain decorations (the client's DecoLayers and ShowFlags 0x40000)
            if (F.DecoLayers && (F.ShowFlags & 0x40000) != 0)
            {
                ri.PushState();
                foreach (int z in TerrainZones())
                {
                    var inv = F.Scene.ZoneActor(z).TerrainInverted;
                    for (int k = 0; k < inv.Length; k++)
                    {
                        // [0x104c0548..0x104c05e6]: an inverted terrain flips the cull mode around RenderDecorations
                        bool below = (X87Ext.Fcom(X(View.Determinant), X(0f)) & 5) == 1;
                        if (inv[k]) ri.SetCullMode(below ? 0 : 1);
                        var t = F.Terrain?.Invoke(z, k);
                        if (t == null || F.Actors == null) F.NotPorted.Add($"ATerrainInfo::RenderDecorations zone {z} [0x104c05a3]");
                        else UE2TerrainDecorations.Render(t, F.TerrainDevice, DecoView(z), ri);
                        if (inv[k]) ri.SetCullMode(below ? 1 : 0);
                    }
                }
                ri.PopState();
            }
            // 0x104c061c: the deferred AlphaSortLayer actors, in the order the sorted list gave them (no sort, no batch list)
            foreach (object a in deferred) Actors.RenderDeferred(ri, this, Walk, a);
            // 0x104c063e: the top node's coronas (ShowFlags 0x400000)
            if (Parent == null && (F.ShowFlags & 0x400000) != 0)
            {
                ri.PushState();
                UE2Coronas.Render(ri);
                ri.PopState();
            }
            // 0x104c0784: ShowFlags 0x1000 (actor editor info) - no shipped player sets it
            if ((F.ShowFlags & 0x1000) != 0) throw new NotSupportedException("RenderLevel: ShowFlags 0x1000 actors' vtable +0x1a0 [0x104c07e9] is not ported");
            if (F.Current == this) F.Current = null;                   // 0x104c0830
        }

        // FLevelSceneNode::FilterProjector [HP3 0x10497d80] (UE2FrameProjectors.Filter) on this node: its view actor (+0x1c4),
        // the viewport's actor, the projector's Level (+0x9c) DetailMode (+0x524).
        internal bool FilterProjector(UE2Projector p)
        {
            UEObject o = p.Actor.Obj;
            bool owned = false;
            for (UEObject a = o; a != null; a = a.GetProp(PK.Owner) as UEObject) if (ReferenceEquals(a, F.ViewActor)) { owned = true; break; }
            byte detail = (o.GetProp(PK.Level) as UEObject)?.GetProp(PK.DetailMode) is { } d ? Convert.ToByte(d) : (byte)0;
            return UE2FrameProjectors.Filter(UE2BspDrawList.IsWire(F.Model, F.RendMap), owned, o.GetZ(PK.bOwnerNoSee),
                F.ViewportActor != null && F.ViewportActor.GetZ(PK.bBehindView), o.GetZ(PK.bOnlyOwnerSee),
                o.GetZ(PK.bHighDetail), o.GetZ(PK.bSuperHighDetail), detail);
        }

        // ATerrainInfo::Render's arguments at 0x104bfec9..0x104bfee4: this scene node, the zone's FVisibilityInterface (the
        // walk's zone entry, entry 0 when ViewZone is 0 [0x104bfeaa]), RenderLevel's collected light list and count
        // (ebp-0x94c / ebp-0x50) and projector list and count (ebp-0xd4c / ebp-0x5c). What Render reads of the viewport:
        // its actor's RendMap / ShowFlags, +0x160 (refused above), XLevel->Model->Nodes.Num (UViewport::IsWire).
        UE2TerrainView TerrainView(int zone)
        {
            int vis = ViewZone != 0 ? zone : 0;
            var w = Walk;
            var v = new UE2TerrainView
            {
                RendMap = F.RendMap,
                ShowFlags = F.ShowFlags,
                EngineFlag60 = F.Model.Nodes.Length != 0,
                HitTesting = F.HitTesting,
                ViewOrigin = ViewOrigin,
                IsVisible = s => w.BoxVisible(vis, s.Box),
                Projectors = F.ProjectorInfos,
                ProjectorBatches = Batches,
                Time = F.LevelTime,
                EngineRenders = F.ProjectorWorld?.EngineRenders ?? true,
            };
            // the root lights as the FDynamicLight the terrain reads (+0x18 position, +0x30 radius, +0x34 / +0x38); SetLight gets
            // the light itself (its UE2SmLight view). One object per light, so the record merge compares the same light.
            foreach (var wl in F.Lights)
            {
                var dl = wl.Source as UE2DynamicLight ?? throw new NotSupportedException("ATerrainInfo::Render: a root light without its FDynamicLight");
                if (!TerrainLights.TryGetValue(dl, out var tl)) TerrainLights.Add(dl, tl = new UE2TerrainDynamicLight { Light = dl.Sm });
                tl.Position = dl.Position; tl.Radius = dl.Radius; tl.Int34 = dl.Int34; tl.Int38 = dl.Int38;
                v.Lights.Add(tl);
            }
            return v;
        }
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<UE2DynamicLight, UE2TerrainDynamicLight> TerrainLights = new();

        // RenderDecorations' arguments at 0x104c0574..0x104c05a3: this scene node and the zone's FVisibilityInterface (as
        // Render's); what it reads of the viewport (IsWire, RendMap), the terrain's XLevel (IsSoftwareRendering), the layers'
        // meshes and the sectors' light actors (the map package's references).
        UE2DecoDrawView DecoView(int zone)
        {
            int vis = ViewZone != 0 ? zone : 0;
            var w = Walk;
            var a = F.Actors;
            return new UE2DecoDrawView
            {
                ViewOrigin = ViewOrigin,
                IsWire = UE2BspDrawList.IsWire(F.Model, F.RendMap),
                RendMap = F.RendMap,
                IsSoftwareRendering = F.Scene.IsSoftwareRendering,
                IsVisible = b => w.BoxVisible(vis, b),
                Mesh = a.DecorationMesh,
                LightEffect = r => (byte)Convert.ToInt32(a.MapActor(r).GetProp(PK.LightEffect) ?? 0),
                NewLight = r => a.NewDynamicLight(a.MapActor(r)).Sm,
            };
        }

        // The terrain zones the terrain passes visit [0x104bf92b / 0x104c04a8]: bTerrainZone (+0x414 bit 2), visible (any zone
        // when ViewZone is 0, else in the walk's mask), not the excluded zone, with terrains.
        IEnumerable<int> TerrainZones()
        {
            for (int z = 0; z < F.Model.NumZones; z++)
            {
                var a = F.Scene.ZoneActor(z);
                if ((a.Flags414 & 2) == 0) continue;
                if (ViewZone != 0 && (Walk.VisibleMask & (1UL << z)) == 0) continue;
                if (z == ExcludeZone) continue;
                yield return z;
            }
        }
    }
}

namespace HP1.UEScript.Render
{
    // The top of a game frame: UGameEngine::Draw's scene part and FPlayerSceneNode::Render up to the level.
    public static class UE2PlayerSceneNode
    {
        // Original: Engine.dll ?Draw@UGameEngine@@UAEXPAVUViewport@@HPAEPAH@Z [HP3 0x10417450..] the game path's scene part
        // [0x10417f85..0x1041808b]: FPlayerSceneNode(Viewport, RenderTarget, ViewActor, the PlayerCalcView location and
        // rotation, Viewport->Actor FovAngle +0x404), Clear(no colour, black, depth 1.0, stencil ~(RendMap 8 ? 0xf : 0)),
        // then FPlayerSceneNode::Render.
        // Original: Engine.dll ?Render@FPlayerSceneNode@@UAEXPAVFRenderInterface@@@Z [HP3 0x1049e720] up to the level
        // [..0x1049e92b]: PushState; RendMap 8's SetStencilOp (refused: no slot in the frame contract); the wireframe Clear;
        // the canvas update + Flush and MasterProcessPreRender; the letterbox (Viewport +0x120, refused);
        // CameraEffects PreRender (PlayerController +0x600, refused when any); FLevelSceneNode::Render; after the level the
        // canvas pass (Flush, the screen flash, myHUD PostRender, MasterProcessPostRender; FStats listed), then PopState
        // [0x1049f476].
        // Original: Engine.dll ??0FCameraSceneNode@@QAE@PAVUViewport@@PAVFRenderTarget@@PAVAActor@@VFVector@@VFRotator@@M@Z [HP3 0x1049aa90]
        // ViewZone [0x1049ab46..0x1049ab9b]: 0 with Viewport +0x158 (NoVisibility), else PointRegion(Location).ZoneNumber.
        public static UE2LevelSceneNode Render(UE2RenderList ri, UE2LevelFrame f, Vector3 location, UERotator rotation, float fov,
            Func<Vector3, int> zoneNumberAt, bool letterbox, int cameraEffects, UE2ViewportCanvas vc, bool precache = false)
        {
            int viewZone = f.NoVisibility ? 0 : zoneNumberAt(location);
            // NOT ORIGINAL (UEWideScreen, DECISIONS 2026-12-12 "HP3 display"): Hor+ - a frame wider than 4:3 keeps the 4:3
            // vertical view (the original's node takes FovAngle over the whole width); a 4:3 frame is the original's.
            var node = UE2LevelSceneNode.Camera(f, location, rotation, UEWideScreen.HorPlusFov(fov, f.Width, f.Height), viewZone);
            // NOT ORIGINAL (same decision): with a GUI page open on a frame wider than 4:3 the canvas passes (the interactions,
            // myHUD's PostRender) draw into the centred 4:3 region and black bars cover the sides after them (UE2GuiRegion).
            // NOT ORIGINAL (D-44 Interface Size, DECISIONS 2026-12-12 "HP3 Interface Size"): the canvas passes run on a canvas of
            // the frame / ui (UE2Gui.InterfaceScale, 1 outside the product), drawn scaled up.
            int ui = UE2Gui.InterfaceScale(f.Height);
            var region = UE2GuiRegion.Of(vc.Master, f.Width, f.Height, ui);
            f.LodNode = node; f.ZoneNumberAt = zoneNumberAt;
            // Draw's normal path [0x10417fc4..0x10418057] (not its precache branch): the Clear, then the audio update
            if (!precache)
            {
                ri.Clear(false, 0xff000000, true, 1f, true, f.RendMap == 8 ? ~0xf : ~0);
                f.AudioUpdate?.Invoke(node.ViewOrigin, node.View.CameraToWorld);   // Engine +0x54 (Audio) vtable +0x78(scene node) [0x10418057]
            }
            ri.PushState();
            if (f.RendMap == 8) throw new NotSupportedException("FPlayerSceneNode::Render: RendMap 8's SetStencilOp [0x1049e7a7] (slot 16) is not in the frame contract");
            if (UE2BspDrawList.IsWire(f.Model, f.RendMap)) ri.Clear(true, 0xff000000, true, 1f, true, 0);   // 0x1049e7ea (GIsEditor 0)
            // 0x1049e7f8: Viewport->Canvas (+0x6c) vtable +0x70 (UCanvas::Update), its util's Flush; Viewport +0x58 (the
            // InteractionMaster) MasterProcessPreRender(Canvas)
            UE2ScriptCanvas.Update(vc.Interp, vc.Canvas, f.Width, f.Height, ri, ui);
            UE2ScriptCanvas.Flush(vc.Canvas);
            if (vc.Master != null) using (region.Enter(vc.Canvas, ri)) UE2Gui.MasterProcessPreRender(vc.Master, vc.Gui(), vc.GuiScript);
            if (letterbox) throw new NotSupportedException("FPlayerSceneNode::Render: the letterbox (Viewport +0x120) [0x1049e869] is not ported");
            if (cameraEffects != 0) throw new NotSupportedException("FPlayerSceneNode::Render: CameraEffects PreRender (PlayerController +0x600) [0x1049e910] is not ported");
            node.Render(ri);
            // 0x1049e930: the canvas util's Flush; the letterbox's restore and CameraEffects PostRender (both refused above);
            // ri vtable +0x60 PixoSetHint(2): FRenderInterface's empty default on D3D [HP3 Engine 0x10302293 body]
            UE2ScriptCanvas.Flush(vc.Canvas);
            // 0x1049e9b6..: Client (Viewport's outer) +0x40 ScreenFlashes ? Actor FlashScale (+0x670) / FlashFog (+0x67c) :
            // (1,1,1) / (0,0,0), each clamped to [0, 1]; FlashScale.X below 1 draws the flash tile (a FinalBlend over a white
            // FSolidColorTexture proxy, colour FlashFog with alpha 1 - FlashScale.X) over the viewport
            float scale = 1f, fogR = 0f, fogG = 0f, fogB = 0f;
            if (vc.ScreenFlashes)
            {
                scale = vc.Actor.GetV(PK.FlashScale).x;
                var fog = vc.Actor.GetV(PK.FlashFog);
                fogR = fog.x; fogG = fog.y; fogB = fog.z;
            }
            static float Clamp01(float v) => v >= 0f ? (v >= 1f ? 1f : v) : 0f;   // `0 <= v` else 0 (NaN: 0), then `1 <= v`
            scale = Clamp01(scale);
            if (!(scale >= 1f)) UE2ScriptCanvas.DrawScreenFlash(ri, f.Width, f.Height, scale, Clamp01(fogR), Clamp01(fogG), Clamp01(fogB));
            // 0x1049edb8: Actor ShowFlags (+0x5c4) bit 8 (GIsEditor 0): GUglyHackFlags |= 1 around myHUD (+0x6d8)
            // ProcessEvent(PostRender, Canvas) and the canvas util's Flush (no reader of bit 0 is ported)
            if (((uint)Convert.ToInt64(vc.Actor.GetProp(PK.ShowFlags) ?? 0) & 8) != 0)
            {
                // NOT ORIGINAL (DECISIONS 2026-12-12 "HP3 HUD and loading screen on wide screens"): without an open GUI page the
                // HUD lays out at one scale from the height, its items anchored to the screen's edges, a full-screen picture in 4:3
                // with bars (UE2HudAnchor); with a page open it is in the page's region (above)
                if (vc.Actor.GetProp(PK.myHUD) is UEObject hud)
                    using (region.Active ? region.Enter(vc.Canvas, ri) : UE2HudAnchor.Enter(vc.Interp, hud, "PostRender", vc.Canvas, f.Width, f.Height, ui, ri))
                        UELifecycle.CallEventResult(vc.Interp, hud, "PostRender", vc.Canvas);
                UE2ScriptCanvas.Flush(vc.Canvas);
            }
            // 0x1049ee55: MasterProcessPostRender(Canvas)
            if (vc.Master != null) using (region.Enter(vc.Canvas, ri)) UE2Gui.MasterProcessPostRender(vc.Master, vc.Gui(), vc.GuiScript);
            region.DrawBars(ri);
            // 0x1049eeb9: FStats::Render [HP3 0x1051a5e0] draws nothing with every toggle off
            if (f.StatsOn) f.NotPorted.Add("FStats::Render [HP3 0x1051a5e0]: a stat toggle is on (Engine +0x5c..+0x8c), the stats text is not ported");
            // 0x1049f451: the vertex pool's tick (thunk 0x10308ae4 -> FUN_104af190) before the FStats draw and PopState
            UE2SkeletalRender.EndScene(ri);
            // 0x1049f456..0x1049f46c: Viewport->Canvas (+0x6c) util (+0xa0): Flush (what MasterProcessPostRender drew: an open GUI page)
            UE2ScriptCanvas.Flush(vc.Canvas);
            ri.PopState();
            return node;
        }

        // Original: Engine.dll ?Draw@UGameEngine@@UAEXPAVUViewport@@HPAEPAH@Z [HP3 0x10417450..] the game path around the
        // scene: eventPlayerCalcView(ViewActor = Actor, its Location, Rotation) [0x104174e3]; the Level +0x1138 expiry loop
        // [0x10417efb..0x10417f7c] (listed); FPlayerSceneNode [0x10417fc4], the Clear and FPlayerSceneNode::Render
        // [0x1041808b] (Render above); between them Engine +0x54 (Audio) vtable +0x78(scene node) [0x10418057] (listed).
        // precache: RenDev->PrecacheOnFlip (Viewport +0x74 -> +0x48) was set, the precache branch below (Precache) instead of
        // the frame. The other path of Draw (0x10417b6b..0x10417ef6, the PlayerController +0x578 bit 0x800000 one with its own
        // Clear) is not ported.
        // FLevelSceneNode::Render's fog blend state is read from the PlayerController (+0x698..+0x6ac) and written back;
        // myHUD (+0x6d8) WorldSpaceOverlays runs from FLevelSceneNode::Render. Returns the refusal, or null.
        public static string GameDraw(UE2RenderList ri, UE2LevelFrame f, UEInterpreter interp, UEObject pc, Func<Vector3, int> zoneNumberAt, UE2ViewportCanvas vc,
            bool precache = false, UEObject levelInfo = null, Action<string> log = null)
        {
            float F(string n) => pc.GetF(n);
            f.FogState = new UE2FogState
            {
                LastDistanceFogColor = ColorOf(pc.GetProp(PK.LastDistanceFogColor)),
                LastDistanceFogStart = F("LastDistanceFogStart"),
                LastDistanceFogEnd = F("LastDistanceFogEnd"),
                CurrentDistanceFogEnd = F("CurrentDistanceFogEnd"),
                TimeSinceLastFogChange = F("TimeSinceLastFogChange"),
                LastZone = Convert.ToInt32(pc.GetProp(PK.LastZone) ?? 0),
            };
            f.WorldSpaceOverlays = pc.GetProp(PK.myHUD) is UEObject hud ? () => UELifecycle.CallEventResult(interp, hud, "WorldSpaceOverlays") : null;
            try
            {
                if (f.UseFixedVisibility) throw new NotSupportedException("UseFixedVisibility's RenderWorldToCamera is not read");
                // the fog volume [0x1049d8e6..0x1049d929]: GetViewTarget's (vtable +0x1a0) PhysicsVolume, the ViewTarget Pawn's HeadVolume
                f.FogVolume = Fog(VolumeOf(pc));
                object viewActor = pc; object loc = pc.GetProp(PK.Location); object rot = pc.GetProp(PK.Rotation);
                var fn = interp.FindEventFunction(pc, "PlayerCalcView") ?? throw new NotSupportedException("no PlayerCalcView");
                var args = new[] { viewActor, loc, rot };
                interp.Invoke(pc, fn, args);
                if (f.Actors != null) f.Actors.ViewActor = args[0] as UEObject;   // the camera node's ViewActor (+0x1c4)
                f.ViewActor = args[0] as UEObject; f.ViewportActor = pc;
                if (!precache) UEHp3ViewCut.Resolve(f.ViewActor);   // NOT ORIGINAL, render only (D-93): the frame's view cut
                int effects = (pc.GetProp(PK.CameraEffects) as System.Collections.IList)?.Count ?? 0;
                if (precache)
                {
                    var pcam = f.CameraOverride ?? (UEValue.AsVector3(args[1]), UEValue.AsRotator(args[2]), F("FovAngle"));
                    f.Camera = pcam;
                    Precache(ri, f, pcam, zoneNumberAt, effects, vc, levelInfo ?? throw new ArgumentNullException(nameof(levelInfo)), interp, log);
                    return WriteFogState(pc, f.FogState);
                }
                // [0x10417efb..0x10417f7c]: the Level +0x1138 list, every expired info (FUN_10416580) swapped with the last and removed
                if (f.ProjectorWorld != null) UE2FrameProjectors.Expire(f.ProjectorWorld.LevelProjectors, f.LevelTime(), f.ProjectorWorld.EngineRenders);
                else f.NotPorted.Add("UGameEngine::Draw: the Level +0x1138 expiry loop [0x10417efb..0x10417f7c]: no level projector list supplied");
                var cam = f.CameraOverride ?? (UEValue.AsVector3(args[1]), UEValue.AsRotator(args[2]), F("FovAngle"));
                f.Camera = cam;
                Render(ri, f, cam.Loc, cam.Rot, cam.Fov, zoneNumberAt, false, effects, vc);
            }
            catch (NotSupportedException e) { return e.Message; }
            return WriteFogState(pc, f.FogState);
        }

        // FLevelSceneNode::Render's blend state back into the PlayerController; null (no refusal)
        static string WriteFogState(UEObject pc, UE2FogState s)
        {
            pc.Props.Put("LastDistanceFogColor", ColorObject(s.LastDistanceFogColor)); pc.Props.Put("LastDistanceFogStart", s.LastDistanceFogStart);
            pc.Props.Put("LastDistanceFogEnd", s.LastDistanceFogEnd); pc.Props.Put("CurrentDistanceFogEnd", s.CurrentDistanceFogEnd);
            pc.Props.Put("TimeSinceLastFogChange", s.TimeSinceLastFogChange); pc.Props.Put("LastZone", s.LastZone);
            return null;
        }

        // Original: Engine.dll ?Draw@UGameEngine@@UAEXPAVUViewport@@HPAEPAH@Z [HP3 0x10417450] the precache branch [0x104175a6..0x10417ad3],
        // after eventPlayerCalcView. LevelInfo (Actor +0x9c) LevelAction (+0x5ac) is saved, set to 4 (LEVACT_Precaching) while
        // PrecacheOnFlip is set, and restored at Draw's end [0x1041829d..0x104182ac]. Log "Precaching: <LevelInfo path>"
        // [0x104175f7]; PrecacheOnFlip = 0 (the caller took it); ProcessEvent FillPrecacheMaterialsArray then
        // FillPrecacheStaticMeshesArray (no parms) [0x1041761c..0x10417660; the order of the live journal]; Viewport +0x158
        // (NoVisibility) = 1 [0x10417666]. Then twice, inside Lock / Unlock (vtable +0x70 / +0x74): an FPlayerSceneNode at the
        // PlayerCalcView camera [0x104176db / 0x104179af], RI vtable +0x44 (slot 17, the D3D interface's precache mode +0x2ae7c
        // = 0 / 1: device state, not in the frame contract) and FPlayerSceneNode::Render [0x104176ec / 0x104179ec] unless
        // local_24 (the device's +0x68, 0 on a non-3dfx card, and Actor.XLevel "ut2-intro.mylevel": never in HP3). After the
        // first render the PrecacheStaticMeshes (+0x640) loop precaches each mesh on the device (RI +0x4c / +0x54) and adds
        // its Materials[i].Material to PrecacheMaterials (+0x634), then Empty(+0x640); after the second the PrecacheMaterials
        // loop precaches each on the device (RI +0x3c), then Empty(+0x634). The added materials only feed the device's
        // precache and are emptied in this Draw (no script reads PrecacheMaterials but Fill/AddPrecacheMaterial): not kept.
        // Log "Finished precaching geometry in %f seconds"; Viewport +0x158 = 0, +0x15c = 0 (not modelled: its only reader is
        // Draw's vtable +0x78 call [0x104175b7..0x104175cb] when PrecacheOnFlip is clear), XLevel +0x104 = 1 (readers seen
        // only under a stat flag, Engine +0x44 +0x84: not modelled); no frame of the normal path. The FPlayerSceneNode::Render
        // here is the normal path's without Draw's Clear and the audio update (Render's precache).
        // NOT ORIGINAL (render scheduling, CLAUDE.md section 1): the original presents both renders (two Locks); the port's
        // frame carries the second (the one left on screen), the first is rendered into a list the frontend never gets.
        static readonly bool PrecacheMaterialsOn = Environment.GetEnvironmentVariable("HP3_PRECACHE_MATERIALS") != "0";
        static void Precache(UE2RenderList ri, UE2LevelFrame f, (Vector3 Loc, UERotator Rot, float Fov) cam, Func<Vector3, int> zoneNumberAt, int effects,
            UE2ViewportCanvas vc, UEObject levelInfo, UEInterpreter interp, Action<string> log)
        {
            object action = levelInfo.GetProp(PK.LevelAction);
            levelInfo.Props.Put("LevelAction", (byte)4);
            try
            {
                log?.Invoke($"Precaching: {UEInterpreter.ObjectPathName(levelInfo)}");
                var sw = System.Diagnostics.Stopwatch.StartNew();
                UELifecycle.CallEventResult(interp, levelInfo, "FillPrecacheMaterialsArray");
                UELifecycle.CallEventResult(interp, levelInfo, "FillPrecacheStaticMeshesArray");
                f.NoVisibility = true;
                Render(new UE2RenderList { Binder = ri.Binder }, f, cam.Loc, cam.Rot, cam.Fov, zoneNumberAt, false, effects, vc, precache: true);
                (levelInfo.GetProp(PK.PrecacheStaticMeshes) as List<object>)?.Clear();
                Render(ri, f, cam.Loc, cam.Rot, cam.Fov, zoneNumberAt, false, effects, vc, precache: true);
                // The original's loop over PrecacheMaterials precaches each on the device (RI +0x3c, the header above). The set
                // is the script's (the FillPrecacheMaterialsArray event above; HP3_Adv1Express: 292 materials, 125 textures,
                // 66 of them drawn by neither precache render). Which of a material's textures the original's device
                // uploads there is not read from D3DDrv: the port takes every texture node the material's graph reaches
                // (render scheduling, CLAUDE.md section 1: a texture made early draws the same).
                // HP3_PRECACHE_MATERIALS=0: without (a bench's before).
                if (PrecacheMaterialsOn && levelInfo.GetProp(PK.PrecacheMaterials) is List<object> pm)
                {
                    var seen = new HashSet<UEMaterialNode>(ReferenceEqualityComparer.Instance);
                    void Walk(UEMaterialNode n)
                    {
                        if (n is null || !seen.Add(n)) return;
                        if (n.IsA("Texture")) ri.PrecacheTextures.Add(n);
                        foreach (var kv in n.R) Walk(kv.Value);
                    }
                    foreach (object m in pm) if (m is not null) Walk(ri.Binder.Node(m));
                    int ofScript = ri.PrecacheTextures.Count, reach = 0;
                    // NOT ORIGINAL: the reach list's materials (UE2RenderList.ReachMaterials), by the same walk
                    if (ri.ReachMaterials is { } more) foreach (object m in more()) { reach++; Walk(ri.Binder.Node(m)); }
                    log?.Invoke($"Precache materials: {pm.Count}, their textures {ofScript}; the reach list's {reach}, textures added {ri.PrecacheTextures.Count - ofScript}");
                }
                (levelInfo.GetProp(PK.PrecacheMaterials) as List<object>)?.Clear();
                log?.Invoke($"Finished precaching geometry in {sw.Elapsed.TotalSeconds.ToString("F3", System.Globalization.CultureInfo.InvariantCulture)} seconds");
                f.NoVisibility = false;
            }
            finally { levelInfo.Props.Put("LevelAction", action); }
        }

        // APlayerController::GetViewTarget [HP3 0x103ff930] (PlayerController vtable 0x10661598 +0x1a0), its RealViewTarget-None
        // path [0x103ff962 -> 0x103ffa48]: a set ViewTarget is returned unchanged; a None one [0x103ffa52..0x103ffa78] becomes the
        // Pawn (+0x3f8) unless it is None, bDeleteMe (+0x70 bit 0x1000) or bPendingDelete (+0x2c0 bit 0x1000), else the controller
        // itself (as UEHp3PlayerControllerActor.GetViewTarget); a RealViewTarget (ClientSetViewTarget) is refused. Then [0x1049d8f4..0x1049d929]: the ViewTarget's PhysicsVolume, or, when the ViewTarget
        // is a Pawn (vtable +0x190: AActor 0, APawn 1 [0x10323a80]) and Cast<APawn> holds, its HeadVolume.
        static UEObject VolumeOf(UEObject pc)
        {
            if (pc.GetProp(PK.RealViewTarget) is UEObject) throw new NotSupportedException("GetViewTarget with a RealViewTarget [0x103ff968] is not ported");
            if (pc.GetProp(PK.ViewTarget) is not UEObject vt)
            {
                vt = pc.GetProp(PK.Pawn) is UEObject p && !p.GetZ(PK.bDeleteMe) && !p.GetZ(PK.bPendingDelete) ? p : pc;
                pc.Props.Put("ViewTarget", vt);
            }
            var vol = vt.GetProp(PK.PhysicsVolume) as UEObject;
            if (UEInterpreter.ClassIsA(vt.Class, "Pawn")) vol = vt.GetProp(PK.HeadVolume) as UEObject;
            return vol;
        }

        static UE2FogSource Fog(UEObject v) => v is null ? null : new UE2FogSource
        {
            DistanceFog = v.GetZ(PK.bDistanceFog),
            Color = ColorOf(v.GetProp(PK.DistanceFogColor)),
            Start = v.GetF(PK.DistanceFogStart),
            End = v.GetF(PK.DistanceFogEnd),
        };

        static uint ColorOf(object c)
        {
            if (c is not UEObject o) return 0;
            uint B(string k) => Convert.ToUInt32(o.GetProp(k) ?? 0) & 0xff;
            return B("B") | B("G") << 8 | B("R") << 16 | B("A") << 24;
        }

        static UEObject ColorObject(uint c)
        {
            var z = new UEObject(UEPropLayout.ForStructName("Color")) { IsStruct = true };
            z.Props.Put("B", (byte)c); z.Props.Put("G", (byte)(c >> 8)); z.Props.Put("R", (byte)(c >> 16)); z.Props.Put("A", (byte)(c >> 24));
            return z;
        }
    }

    // The engine's corona renderer [HP3 0x10942300] (vtable 0x10675f20: +0 the visibility test 0x10305ffb, +4 the pending-list
    // add 0x10303657 -> 0x10496f20 (called by the dynamic actor render FUN_104bb6b0 at 0x104bc4fa / 0x104bc830), +8 the
    // slot update 0x10307752 -> 0x10499190, +0xc the render below). Its 64 pending light actors (+0x604) are filled only by
    // the dynamic actor render, which the port does not run yet (UE2LevelFrame.DynamicActors is counted, not drawn): the
    // list is empty, every +8 call gets None and returns at once, no slot (+0x4 + 0x18 i) is ever taken.
    public static class UE2Coronas
    {
        // Original: Engine.dll not exported: FUN_1049b1c0 [HP3 0x1049b1c0] (thunk 0x10303490, vtable 0x10675f20 +0xc; called by
        // RenderLevel 0x104c066a with ECX 0x10942300, inside PushState / PopState, ShowFlags 0x400000, top node only)
        // With no pending actor and no slot: a cache id from GMakeCacheIDIndex (device bookkeeping, not kept); the fade step
        // +0x70c = min((Viewport +0x13c CurrentTime - +0x704) * 3.0, 1.0) and +0x704 / +0x708 = CurrentTime (read only by the
        // slots' fade [0x1049b2c2]: not kept while no slot exists); the 64 slot-update calls (+8 with None: nothing);
        // +0x710 = 0; SetDistanceFog(0, 0.0, 0.0, 0) [0x1049b335]; SetTransform(0, FMatrix::Identity) [0x1049b345]; the slot
        // loop [0x1049b350..0x1049c00c] draws nothing. A pending actor or a taken slot (the visibility test, the fade, the
        // corona tiles) stops here: not ported.
        public static int Pending;   // pending light actors (+0x604): set by the dynamic actor render when it is ported
        static readonly float[] Identity = { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1 };
        public static void Render(UE2RenderList ri)
        {
            if (Pending != 0) throw new NotSupportedException("coronas FUN_1049b1c0: a pending light actor (the slot update 0x10499190, the visibility test, the fade and the corona draw 0x1049b350..0x1049c00c) is not ported");
            ri.SetDistanceFog(false, 0f, 0f, 0u);
            ri.SetTransform(0, Identity);
        }
    }

    // What FPlayerSceneNode::Render's canvas pass reads of the viewport: Viewport->Actor (the PlayerController), the
    // Canvas (+0x6c, UE2ScriptCanvas), the InteractionMaster (+0x58, null: none) with the GUI's script entry, and the
    // client's ScreenFlashes (+0x40, config [WinDrv.WindowsClient]).
    public sealed class UE2ViewportCanvas
    {
        public UEInterpreter Interp; public UEObject Actor, Canvas, Master; public IUE2GuiScript GuiScript; public bool ScreenFlashes;
        // the canvas the GUI's virtual calls draw on: each call runs on the canvas when made
        public UE2GuiCanvas Gui()
        {
            var g = new UE2GuiCanvas(Canvas).UseCanvasText(UE2ScriptCanvas.Root);
            g.Execute = c => UE2ScriptCanvas.Execute(Canvas, c);
            return g;
        }
    }

    // The walk's scene read from a running level's objects (IUE2WalkScene), for UE2PlayerSceneNode on a booted map.
    public sealed class UE2LevelScene : IUE2WalkScene
    {
        public Func<int, UEObject> ZoneObject;      // Model Zones[z].ZoneActor's object (null: none)
        public UEObject LevelInfo;
        public Func<int, UE2Poly> Poly;             // the surface's brush FPoly (local)
        public Func<int, float[]> Matrix;           // that brush actor's LocalToWorld (FDynamicActor +8)
        public Func<int, bool> Sorting;             // the surface material's RequiresSorting
        public Func<int, IReadOnlyList<UE2WalkAntiPortal>> AntiPortalsOf = _ => throw new NotSupportedException("anti-portal actors of a running level are not read");
        public bool IsSoftwareRendering { get; set; }
        readonly Dictionary<UEObject, int> ids = new(ReferenceEqualityComparer.Instance);
        readonly Dictionary<int, UE2WalkZoneActor> zones = new();
        public void NewFrame() => zones.Clear();
        int Id(UEObject o) => o == null ? 0 : ids.TryGetValue(o, out int i) ? i : ids[o] = ids.Count + 1;

        static bool Bit(UEObject o, int k) => o.GetZ(k);
        static float Float(UEObject o, int k) => o.GetF(k);
        static uint Color(UEObject o, string n)   // FColor as a dword: B, G, R, A bytes
        {
            if (o.GetProp(n) is not UEObject c) return 0;
            uint B(string k) => Convert.ToUInt32(c.GetProp(k) ?? 0) & 0xff;
            return B("B") | B("G") << 8 | B("R") << 16 | B("A") << 24;
        }

        public UE2WalkZoneActor ZoneActor(int zone)
        {
            if (zones.TryGetValue(zone, out var z)) return z;
            var o = ZoneObject(zone) ?? LevelInfo;
            var sky = o.GetProp(PK.SkyZone) as UEObject;
            var region = sky?.GetProp(PK.Region) as UEObject;
            var excludes = o.GetProp(PK.ManualExcludes) as System.Collections.IList;
            var terrains = o.GetProp(PK.Terrains) as System.Collections.IList;
            z = new UE2WalkZoneActor
            {
                Id = Id(o),
                Flags414 = (Bit(o, PK.bSoftKillZ) ? 1u : 0) | (Bit(o, PK.bTerrainZone) ? 2u : 0) | (Bit(o, PK.bDistanceFog) ? 4u : 0) | (Bit(o, PK.bHWDistanceFog) ? 8u : 0)
                         | (Bit(o, PK.bSWDistanceFog) ? 16u : 0) | (Bit(o, PK.bClearToFogColor) ? 32u : 0),
                FogColor = Color(o, "DistanceFogColor"),
                FogStart = Float(o, PK.DistanceFogStart),
                FogEnd = Float(o, PK.DistanceFogEnd),
                BlendTime = Float(o, PK.DistanceFogBlendTime),
                Flags474 = Bit(o, PK.bLonelyZone) ? 1u : 0,
                Excludes = excludes == null ? Array.Empty<int>() : excludes.Cast<object>().Select(x => Id(x as UEObject)).ToArray(),
                SkyZone = Id(sky),
                SkyZoneNumber = region == null ? 0 : Convert.ToByte(region.GetProp(PK.ZoneNumber) ?? (byte)0),
                Warp = UEInterpreter.ClassIsA(o.Class, "WarpZoneInfo"),
                Location = o.GetV(PK.Location),
                Rotation = o.GetR(PK.Rotation),
                TerrainInverted = terrains == null ? Array.Empty<bool>() : terrains.Cast<object>().Select(t => t is UEObject to && Bit(to, PK.Inverted)).ToArray(),
            };
            return zones[zone] = z;
        }
        public UE2Poly BrushPoly(int surf) => Poly(surf);
        public float[] BrushLocalToWorld(int surf) => Matrix(surf);
        public bool RequiresSorting(int surf) => Sorting(surf);
        public IReadOnlyList<UE2WalkAntiPortal> AntiPortals(int zone) => AntiPortalsOf(zone);
        // ProcessNode [0x104bd008..0x104bd016]: SkyZone +0xbc (LastRenderTime) = Level +0x488 (TimeSeconds)
        public void SkyZoneRendered(int skyZoneActor)
        {
            var o = ids.First(p => p.Value == skyZoneActor).Key;
            o.Props.Put("LastRenderTime", LevelInfo.GetF(PK.TimeSeconds));
        }
    }
}
