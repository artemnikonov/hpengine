// HP3 stage 4 (D-93): the BSP part of FLevelSceneNode's RenderLevel [HP3 Engine 0x104be510] - the zone visibility set
// up, the front-to-back node walk with its light / projector partition, the leaves, and ProcessNode [0x104bce50] (the
// node's surfaces: sky, zone portals, anti-portal surfaces, the draw lists and the sorted list) - ported from the HP3
// Engine.dll disassembly (Russian EA release). x87 at PC53. Judge: tools/hp3/bsp_judge.py walk.
// Not ported here (loud NotSupportedException): mirror and warp-zone surfaces, the editor paths, the portal scene-node
// list (only mirror / warp reach it).
// The leaf body FUN_104bbf60 (dynamic actors, static mesh batches) is recorded as an event with the light / projector
// lists the walk leaves for it; its port belongs to the static mesh batch piece.
using System;
using System.Collections.Generic;
using System.Linq;
using HP1.Core;
using Vector3 = HP1.UEScript.UEVector;

namespace HP1.UEScript.Render
{
    // FDynamicLight: its actor's LightEffect (+0x30 byte of [+0]), +0x18 Position, +0x24 Direction, +0x30 Radius, +0x34 set
    public sealed class UE2WalkLight
    {
        public int Id; public byte Effect; public Vector3 Position, Direction; public float Radius; public bool Field34;
        public object Source;           // the frame owner's FDynamicLight (UE2DynamicLight), null in the judges' harness
        public bool Directional => Effect == 0x13;
    }
    public sealed class UE2WalkProjector { public int Id; public Vector3 Center, Extent; }                                       // FProjectorRenderInfo +0xa4, +0xb0

    // FPoly: Normal +0xc, Vertex[16] +0x30, NumVertices +0x100 (the fields the walk reads)
    public sealed class UE2Poly
    {
        public Vector3 Normal; public List<Vector3> V = new();
        public UE2Poly Clone() => new UE2Poly { Normal = Normal, V = new List<Vector3>(V) };
    }

    // GetZoneActor(i) [HP3 Engine ?GetZoneActor@ULevel@@QAEPAVAZoneInfo@@H@Z]: Model Zones[i].ZoneActor, else LevelInfo.
    public sealed class UE2WalkZoneActor
    {
        public int Id;                  // object identity (the exclusion list compares actors)
        public uint Flags414;           // bit 4 distance fog, 0x20 clear to fog colour
        public uint FogColor;           // +0x434
        public float FogEnd;            // +0x43c
        public uint Flags474;           // bit 1: no portal / sky through this zone
        public int[] Excludes = Array.Empty<int>();   // +0x478 / +0x47c: zone actors not seen through portals
        public int SkyZone;             // +0x3f8: the sky zone actor's id, 0 none
        public int SkyZoneNumber;       // that actor's +0xb0 byte (its zone number)
        public bool Warp;               // a WarpZoneInfo [FUN_104baaa0]
        // read by FLevelSceneNode::Render's fog and the sky scene node (UE2LevelSceneNode)
        public float FogStart, BlendTime;            // +0x438 DistanceFogStart, +0x440 DistanceFogBlendTime
        public Vector3 Location; public UERotator Rotation;   // Actor +0x150, +0x15c
        public bool[] TerrainInverted = Array.Empty<bool>();   // Terrains (+0x418 / +0x41c): each ATerrainInfo's +0x131c bit 0
    }

    // An anti-portal actor of a zone (Level +0x112c [zone]): its FDynamicActor (+8 LocalToWorld, +0x8c bounding box),
    // its actor's CullDistance pair (+0x2a0, +0x2a4) and its AntiPortal UConvexVolume (+0x29c): Faces +0x58 (0x1c each:
    // FPlane, vertex TArray +0x10), Edges +0x64 (0x10 each: two faces, a vertex index in each).
    public sealed class UE2WalkAntiPortal
    {
        public int Id;
        public float[] LocalToWorld;
        public FBox Box;
        public float CullDistance, CullDistance2A4;
        public FPlane[] FacePlanes; public Vector3[][] FaceVertices;
        public (int Face0, int Face1, int Vertex0, int Vertex1)[] Edges;
    }

    public interface IUE2WalkScene
    {
        UE2WalkZoneActor ZoneActor(int zone);
        UE2Poly BrushPoly(int surf);        // the surface's brush FPoly [iBrushPoly] (local), null when actor / brush / polys are missing
        float[] BrushLocalToWorld(int surf);// that actor's FDynamicActor +8
        bool RequiresSorting(int surf);     // the surface's material: UMaterial vtable +0x84
        IReadOnlyList<UE2WalkAntiPortal> AntiPortals(int zone);   // Level +0x112c [zone], in order
        bool IsSoftwareRendering { get; }   // the anti-portal's XLevel: ULevel vtable +0xe4 [HP3 export thunk 0x103042fa]
        // ProcessNode's sky surface stores Level.TimeSeconds into the sky zone actor's LastRenderTime (+0xbc) [0x104bd016]
        void SkyZoneRendered(int skyZoneActor) { }
    }

    public sealed class UE2BspWalk
    {
        static X53 X(float v) => X53.From(v);
        static X53 R(X53 v) => X53.Round53(v);

        // The walk's event log for the BSP judge (runtime_poc HeadlessHp3Bsp); recorded only when Run is asked to (recordEvents):
        // the product's frame never reads it, and formatting it cost every frame's walk its strings.
        public readonly List<string> Events = new();
        bool Record;
        readonly UE2Model M; readonly IUE2WalkScene S;
        readonly Vector3 O; readonly float[] ScreenToWorld;
        readonly int ViewZone, ExcludeZone, Depth; readonly uint ShowFlags; readonly bool Stencil, NoVisibility; readonly float Fov;
        readonly HashSet<int> FrameStamped = new();                                               // FDynamicActor +0xc0 == GFrameNumber
        // FUN_104b9910: +4, +8 (head first). A zone's pair is made when the walk first touches the zone; the pairs' lists, the
        // leaf arrays and the partitions' arrays are the running tick's (UE2TickScratch: the walk ends with its tick).
        sealed class ZoneVis { public readonly List<UEHp3ConvexVolume> A = UE2TickScratch.List<UEHp3ConvexVolume>(), B = UE2TickScratch.List<UEHp3ConvexVolume>(); }
        readonly ZoneVis[] ZoneLists = UE2TickScratch.RefArray<ZoneVis>(64);
        ZoneVis Zv(int zone) => ZoneLists[zone] ??= new ZoneVis();
        readonly List<int> Visible = UE2TickScratch.List<int>(); ulong Mask;                                           // ctx +0x31c, +0x320
        public ulong VisibleMask => Mask;
        readonly byte[] SurfDone;                                                                 // ctx +0x328
        readonly UE2WalkLight[][] LeafL; readonly UE2WalkProjector[][] LeafP;                      // ctx +0x19c / +0x198 arrays, by leaf
        public readonly SortedDictionary<int, UE2BspDrawList> DrawLists = new();                 // ctx +0x354 by section
        public readonly List<int> SkyNodes = UE2TickScratch.List<int>();                                             // ctx +0x32c, in creation order
        public readonly List<int> DrawListOrder = UE2TickScratch.List<int>();                                       // ctx +0x358, in creation order
        // ctx +0x33c (param_1[0xcf]): the sorted list, here in reverse (the list head is the last element). A BSP node entry
        // has Node >= 0; an actor entry (the original's +0 == 0) has Node -1 and its FDynamicActor (+0x18) in Actor.
        public readonly List<(int Node, UE2WalkLight[] L, UE2WalkProjector[] P, object Actor)> Sorted = UE2TickScratch.List<(int Node, UE2WalkLight[] L, UE2WalkProjector[] P, object Actor)>();
        Action<UE2BspWalk, int> LeafBody;                                                           // FUN_104bbf60 (the frame owner's)
        UE2RenderList Ri; Func<int, UE2VertexStream> StreamOf;
        UE2ProjectorBatches Batches;                                                             // the scene node's batch list (null: no draw recorded)

        UE2BspWalk(UE2Model m, IUE2WalkScene s, Vector3 o, float[] screenToWorld, int viewZone, int excludeZone, int depth, uint showFlags,
            bool stencil, bool noVisibility, float fov)
        {
            M = m; S = s; O = o; ScreenToWorld = screenToWorld; ViewZone = viewZone; ExcludeZone = excludeZone; Depth = depth;
            ShowFlags = showFlags; Stencil = stencil; NoVisibility = noVisibility; Fov = fov;
            SurfDone = UE2TickScratch.Array<byte>((m.Surfs.Length + 7) / 8 + 1);
            LeafL = UE2TickScratch.RefArray<UE2WalkLight[]>(m.Leaves.Length); LeafP = UE2TickScratch.RefArray<UE2WalkProjector[]>(m.Leaves.Length);
        }

        // Original: Engine.dll not exported: FUN_104be510 [HP3 0x104be510] (RenderLevel), the part from the zone
        // visibility [0x104bed01] through the BSP walk [..0x104bf7b0], plus the opening Clear calls [0x104beee4..0x104bef67]
        // as events. noVisibility: the viewport's +0x158; stencil: its +0x154 byte; depth: the scene node's +0x10.
        // lights / projectors: RenderLevel's collected lists (the root element's), in order. fov: the viewport actor's
        // FovAngle (+0x404). Each walk is one frame (GFrameNumber differs from every anti-portal's stamp at the start).
        static readonly int WatchWalk = UEHp3AllocWatch.Site("LevelWalk");   // inclusive of the leaf body (the actors' render data)
        public static UE2BspWalk Run(UE2Model m, IUE2WalkScene s, Vector3 origin, float[] screenToWorld, UEHp3ConvexVolume frustum,
            int viewZone, int excludeZone, bool child, int depth, uint showFlags, bool stencil, bool noVisibility, float fov,
            IList<UE2WalkLight> lights, IList<UE2WalkProjector> projectors, IList<UE2WalkAntiPortal> dynamicAntiPortals,
            UE2RenderList ri = null, Func<int, UE2VertexStream> streamOf = null, Action<UE2BspWalk, int> leafBody = null,
            UE2ProjectorBatches batches = null, bool recordEvents = false)
        {
            using var watch = UEHp3AllocWatch.Enter(WatchWalk);
            var w = new UE2BspWalk(m, s, origin, screenToWorld, viewZone, excludeZone, depth, showFlags, stencil, noVisibility, fov) { Ri = ri, StreamOf = streamOf, LeafBody = leafBody, Batches = batches, Record = recordEvents };
            if (noVisibility)
            {
                for (int i = 1; i < m.NumZones; i++) w.Visible.Insert(0, i);
                w.Mask = (m.NumZones >= 64 ? 0 : 1UL << m.NumZones) - 1;
                for (int i = 0; i < m.NumZones; i++) w.Zv(i).A.Insert(0, new UEHp3ConvexVolume());
            }
            else
            {
                w.Zv(viewZone).A.Insert(0, frustum);
                w.Visible.Insert(0, viewZone);
                w.Mask = 1UL << viewZone;
            }
            w.AntiPortalZone(viewZone);
            // [0x104beee4 / 0x104bef67]: Clear(1, colour, 0, 0.0, 0, 0)
            if (!child && viewZone == 0) { if (w.Record) w.Events.Add("CLEAR 00000000"); ri?.Clear(true, 0, false, 0f, false, 0); }
            var za = s.ZoneActor(viewZone);
            if (!child && (za.Flags414 & 0x20) != 0 && (za.Flags414 & 4) != 0) { if (w.Record) w.Events.Add($"CLEAR {za.FogColor:x8}"); ri?.Clear(true, za.FogColor, false, 0f, false, 0); }
            // the dynamic actor list's anti-portals [0x104bf02c..0x104bf120] (DrawType 0xb with an AntiPortal volume, in list
            // order): with ShowFlags 0x800, seen by zone 0 and kept by the cull distance, a volume in zone 0's list B
            if ((showFlags & 0x800) != 0)
                foreach (var ap in dynamicAntiPortals)
                    if (w.BoxVisible(0, ap.Box) && w.CullVisible(ap)) { w.Zv(0).B.Insert(0, w.AntiPortalVolume(ap)); w.Events.Add($"APLIST {ap.Id:x}"); }
            if (m.Nodes.Length != 0) w.WalkTree(Arr(lights), Arr(projectors), m.RootOutside != 0);
            if (w.Record)
                foreach (var (sec, dl) in w.DrawLists)
                    foreach (var ld in dl.Lights) w.Events.Add($"LDL {sec} light={ld.Light.Id} nodes={string.Join(",", ld.Nodes)} tris={ld.NumTriangles}");
            return w;
        }

        // Original: Engine.dll not exported: FUN_104ba040 [HP3 0x104ba040] (called by RenderLevel 0x104bee5e and ProcessNode
        // 0x104bd791): the zone's anti-portal actors not yet taken this frame whose box the zone sees and that the cull
        // distance keeps get a volume [FUN_104b9b10] in the zone's list B; with ShowFlags 0x800000 the actor also joins
        // the dynamic list (+0x338).
        void AntiPortalZone(int zone)
        {
            if (NoVisibility) return;
            foreach (var ap in S.AntiPortals(zone))
            {
                if (FrameStamped.Contains(ap.Id) || !BoxVisible(zone, ap.Box) || !CullVisible(ap)) continue;
                Zv(zone).B.Insert(0, AntiPortalVolume(ap));
                if (Record) Events.Add($"APACTOR {ap.Id:x} zone={zone}");
                if (Record && (ShowFlags & 0x800000) != 0) Events.Add($"APDYNAMIC {ap.Id:x}");
                FrameStamped.Add(ap.Id);
            }
        }

        static bool IsZero(float v) => (X53.Fcom(X(v), X(0f)) & 0x44) == 0x40;

        // Original: Engine.dll not exported: FUN_104b9700 [HP3 0x104b9700] (the cull distance; called by FUN_104ba040
        // 0x104ba0e4 and RenderLevel 0x104bf0a1): both distances 0 -> kept; the +0x2a4 one when set and the level renders in
        // software, else +0x2a0 (0 -> kept); kept unless d^2 < |box - O|^2 tan^2(FOV pi/360) (the compare's sense flips
        // when d <= 0: the status of d against 0 is still in the register).
        bool CullVisible(UE2WalkAntiPortal ap) => CullVisible(ap.Box, ap.CullDistance, ap.CullDistance2A4);
        bool CullVisible(FBox box, float d, float d2)
        {
            float use;
            if (IsZero(d) && IsZero(d2)) return true;
            if (IsZero(d2) || !S.IsSoftwareRendering)
            {
                if (IsZero(d)) return true;
                use = d;
            }
            else use = d2;
            // tan(FOV * [0x10675f78] = 0.008726646259971648 (pi/360, a double)) through Core appTan; both stored as doubles
            X53 t = X53.From(UEX87Transcendental.AppTan(X87Ext.From(R(X(Fov) * X53.From(0.008726646259971648)).ToDouble())).ToDouble());
            X53 v = R(R(SquaredDistance(box) * t) * t);
            int s1 = X53.Fcom(X(use), X(0f)), s2 = X53.Fcom(R(X(use) * X(use)), v);
            if ((s1 & 0x41) == 0) return (s2 & 1) == 0;
            int q = s2 & 0x41;
            return q == 1 || q == 0x40;
        }

        // Original: Engine.dll not exported: FUN_104b8e50 [HP3 0x104b8e50]: the box's squared distance to the view origin,
        // the sum stored as a float per axis.
        X53 SquaredDistance(FBox b)
        {
            float acc = 0f;
            for (int i = 0; i < 3; i++)
            {
                float p = i == 0 ? O.x : i == 1 ? O.y : O.z, mn = i == 0 ? b.Min.x : i == 1 ? b.Min.y : b.Min.z, mx = i == 0 ? b.Max.x : i == 1 ? b.Max.y : b.Max.z;
                X53 dd;
                if ((X53.Fcom(X(p), X(mn)) & 0x45) == 1) dd = R(X(p) - X(mn));
                else if (Gt(X(p), X(mx))) dd = R(X(p) - X(mx));
                else continue;
                acc = R(R(dd * dd) + X(acc)).ToFloat();
            }
            return X(acc);
        }

        // Original: Engine.dll not exported: FUN_104b9b10 [HP3 0x104b9b10] (thunk 0x103084c7): the faces turned to the
        // view origin (FPlane::TransformBy the FDynamicActor's matrix) and the silhouette edges' FPlane(O, B, A), up to 32.
        UEHp3ConvexVolume AntiPortalVolume(UE2WalkAntiPortal ap)
        {
            var cv = new UEHp3ConvexVolume();
            var ta = UEHp3CoreMath.TransposeAdjoint(ap.LocalToWorld);
            var facing = new float[ap.FacePlanes.Length];
            for (int i = 0; i < ap.FacePlanes.Length && cv.NumPlanes < 0x20; i++)
            {
                FPlane p = UEHp3CoreMath.TransformByUsingAdjointT(ap.FacePlanes[i], ap.LocalToWorld, ta);
                X53 d = R(R(R(R(X(O.z) * X(p.Z)) + R(X(O.y) * X(p.Y))) + R(X(O.x) * X(p.X))) - X(p.W));
                if (Gt(d, X(0f))) { int k = cv.NumPlanes++ * 4; cv.Planes[k] = p.X; cv.Planes[k + 1] = p.Y; cv.Planes[k + 2] = p.Z; cv.Planes[k + 3] = p.W; }
                facing[i] = d.ToFloat();
            }
            foreach (var e in ap.Edges)
            {
                if (cv.NumPlanes >= 0x20) break;
                float f0 = facing[e.Face0], f1 = facing[e.Face1];
                if ((X53.Fcom(R(X(f0) * X(f1)), X(0f)) & 0x45) != 1) continue;
                bool b1 = Gt(X(f1), X(0f));
                Vector3 a = UEHp3Matrix.Transform(b1 ? ap.FaceVertices[e.Face0][e.Vertex0] : ap.FaceVertices[e.Face1][e.Vertex1], 1f, ap.LocalToWorld);
                Vector3 b = UEHp3Matrix.Transform(b1 ? ap.FaceVertices[e.Face1][e.Vertex1] : ap.FaceVertices[e.Face0][e.Vertex0], 1f, ap.LocalToWorld);
                var (n, w) = UEHp3CoreMath.Plane(O, b, a);
                int k = cv.NumPlanes++ * 4; cv.Planes[k] = n.x; cv.Planes[k + 1] = n.y; cv.Planes[k + 2] = n.z; cv.Planes[k + 3] = w;
            }
            return cv;
        }

        sealed class Elem
        {
            public Elem Next; public int Node; public bool Outside; public int FarChild; public bool FarOutside; public int FarLeaf; public int State;
            public UE2WalkLight[] Lights; public UE2WalkProjector[] Projectors;
        }

        // FUN_104b9940 / FUN_104b9a20: any volume of A with bit 1, then every volume of B with bit 2.
        // FUN_104b9940 is slot +0x8 of the zone's FVisibilityInterface (vtable 0x106779e8, ctor FUN_104b9910): the one
        // ATerrainInfo::Render receives from RenderLevel [0x104bfeb4..0x104bfec3].
        internal bool BoxVisible(int zone, FBox b)
        {
            Vector3 c = UE2Math.GetCenter(b);
            var e = new Vector3(R(X(b.Max.x) - X(c.x)).ToFloat(), R(X(b.Max.y) - X(c.y)).ToFloat(), R(X(b.Max.z) - X(c.z)).ToFloat());
            foreach (var v in Zv(zone).A) if ((v.BoxCheck(c, e) & 1) != 0) goto inA;   // Any, then All (no closure per call)
            return false;
        inA:
            foreach (var v in Zv(zone).B) if ((v.BoxCheck(c, e) & 2) == 0) return false;
            return true;
        }

        bool SphereVisible(int zone, FSphere s)
        {
            var c = new Vector3(s.X, s.Y, s.Z);
            foreach (var v in Zv(zone).A) if ((v.SphereCheck(c, s.W) & 1) != 0) goto inA;
            return false;
        inA:
            foreach (var v in Zv(zone).B) if ((v.SphereCheck(c, s.W) & 2) == 0) return false;
            return true;
        }

        // ((a.z n.z + a.y n.y) + n.x a.x) - W, the operand order of [0x104bf389] and [0x104bce9a]
        X53 PlaneDot(in FBspNode n, Vector3 a) =>
            R(R(R(R(X(n.Plane.Z) * X(a.z)) + R(X(n.Plane.Y) * X(a.y))) + R(X(n.Plane.X) * X(a.x))) - X(n.Plane.W));

        static bool Gt(X53 a, X53 b) => (X53.Fcom(a, b) & 0x41) == 0;   // fcom; test ah,0x41; je
        static bool Lt(X53 a, X53 b) => (X53.Fcom(a, b) & 0x45) == 1;   // fcom; test ah,5; jp not taken

        string Ids(UE2WalkLight[] l) => l == null ? "-" : string.Join(",", l.Select(x => x.Id));
        string Ids(UE2WalkProjector[] p) => p == null ? "-" : string.Join(",", p.Select(x => x.Id));

        // the partitions' lists of one node (read into arrays before the walk goes on) and the free stack elements (render
        // scheduling only: allocation; the same arrays and order are produced)
        readonly List<UE2WalkLight> _lf = new(), _lb = new();
        readonly List<UE2WalkProjector> _pf = new(), _pb = new();
        Elem _free;
        Elem NewElem(Elem next, int node, bool outside, UE2WalkLight[] lights, UE2WalkProjector[] projectors)
        {
            var e = _free;
            if (e is null) e = new Elem(); else _free = e.Next;
            e.Next = next; e.Node = node; e.Outside = outside; e.FarChild = 0; e.FarOutside = false; e.FarLeaf = 0; e.State = 0;
            e.Lights = lights; e.Projectors = projectors;
            return e;
        }
        Elem Pop(Elem top)
        {
            var next = top.Next;
            top.Lights = null; top.Projectors = null; top.Next = _free; _free = top;
            return next;
        }

        // a list's elements in an array of the running tick (exact length, as ToArray gives)
        static T[] Arr<T>(IList<T> l) where T : class
        {
            T[] a = UE2TickScratch.RefArray<T>(l.Count);
            l.CopyTo(a, 0);
            return a;
        }

        void WalkTree(UE2WalkLight[] rootLights, UE2WalkProjector[] rootProj, bool rootOutside)
        {
            var top = NewElem(null, 0, rootOutside, rootLights, rootProj);
            while (top != null)
            {
                ref FBspNode n = ref M.Nodes[top.Node];
                if (top.State != 0)
                {
                    ProcessNode(top.Node, top.Lights, top.Projectors);
                    if (top.FarChild != -1) { top.Node = top.FarChild; top.Outside = top.FarOutside; top.State = 0; continue; }
                    if (top.FarLeaf != -1) Leaf(top.FarLeaf, top.Lights, top.Projectors);
                    top = Pop(top); continue;
                }
                if (ViewZone != 0 && (n.ZoneMask & Mask) == 0) { top = Pop(top); continue; }
                if (n.iRenderBound != -1)
                {
                    FBox b = M.Bounds[n.iRenderBound]; bool vis = false;
                    if (ViewZone == 0) vis = BoxVisible(0, b);
                    else foreach (int z in Visible) if ((n.ZoneMask & (1UL << z)) != 0 && BoxVisible(z, b)) { vis = true; break; }
                    if (!vis) { top = Pop(top); continue; }
                }
                // the light partition [0x104bf243]: front = dist > -r, back = dist < r; directional lights in both
                var lf = _lf; var lb = _lb; lf.Clear(); lb.Clear();
                foreach (var l in top.Lights)
                {
                    if (l.Directional) { lf.Add(l); lb.Add(l); continue; }
                    X53 d = R(R(R(R(X(n.Plane.Z) * X(l.Position.z)) + R(X(n.Plane.Y) * X(l.Position.y))) + R(X(l.Position.x) * X(n.Plane.X))) - X(n.Plane.W));
                    if (Gt(d, -X(l.Radius))) lf.Add(l);
                    if (Lt(d, X(l.Radius))) lb.Add(l);
                }
                // the projector partition [0x104bf2c3]: push = (|ez nz| + |ey ny|) + |ex nx| (each product stored)
                var pf = _pf; var pb = _pb; pf.Clear(); pb.Clear();
                foreach (var p in top.Projectors)
                {
                    float ax = Math.Abs(R(X(p.Extent.x) * X(n.Plane.X)).ToFloat()), ay = Math.Abs(R(X(p.Extent.y) * X(n.Plane.Y)).ToFloat()),
                          az = Math.Abs(R(X(p.Extent.z) * X(n.Plane.Z)).ToFloat());
                    X53 push = R(R(X(az) + X(ay)) + X(ax));
                    X53 d = R(R(R(R(X(p.Center.y) * X(n.Plane.Y)) + R(X(p.Center.z) * X(n.Plane.Z))) + R(X(p.Center.x) * X(n.Plane.X))) - X(n.Plane.W));
                    if (Gt(d, -push)) pf.Add(p);
                    if (Lt(d, push)) pb.Add(p);
                }
                int side = Gt(R(R(R(R(X(n.Plane.Z) * X(O.z)) + R(X(n.Plane.Y) * X(O.y))) + R(X(O.x) * X(n.Plane.X))) - X(n.Plane.W)), X(0f)) ? 1 : 0;
                bool solid = n.NumVertices != 0 && (n.NodeFlags & 0x21) == 0;
                bool frontOutside = top.Outside || solid, backOutside = top.Outside && !solid;
                top.State = 1;
                top.FarChild = side == 1 ? n.iBack : n.iFront;
                top.FarOutside = side == 1 ? backOutside : frontOutside;
                top.FarLeaf = side == 1 ? n.iLeaf0 : n.iLeaf1;
                var nearL = side == 1 ? lf : lb; var nearP = side == 1 ? pf : pb;
                top.Lights = Arr(side == 1 ? lb : lf); top.Projectors = Arr(side == 1 ? pb : pf);
                int near = side == 1 ? n.iFront : n.iBack;
                if (near != -1)
                    top = NewElem(top, near, side == 1 ? frontOutside : backOutside, Arr(nearL), Arr(nearP));
                else
                {
                    int leaf = side == 1 ? n.iLeaf1 : n.iLeaf0;
                    if (leaf != -1) Leaf(leaf, Arr(nearL), Arr(nearP));
                }
            }
        }

        // The per-leaf arrays are written only for a non-empty list [0x104bf5a8, 0x104bf6d3], then FUN_104bbf60(leaf).
        void Leaf(int leaf, UE2WalkLight[] l, UE2WalkProjector[] p)
        {
            if (l.Length != 0) LeafL[leaf] = l;
            if (p.Length != 0) LeafP[leaf] = p;
            if (Record) Events.Add($"LEAF {leaf} L={Ids(LeafL[leaf])} P={Ids(LeafP[leaf])}");
            LeafBody?.Invoke(this, leaf);
        }

        // The leaf's arrays FUN_104bb6b0 reads (ctx +0x330 / +0x334 [leaf]): null when the walk never wrote them.
        internal (UE2WalkLight[] L, UE2WalkProjector[] P) LeafList(int leaf) => (LeafL[leaf], LeafP[leaf]);
        internal int ViewZoneOf => ViewZone;
        internal int ExcludeZoneOf => ExcludeZone;
        internal Vector3 Origin => O;
        // FUN_104b9700 for an actor: its FDynamicActor box (+0x8c) and CullDistance / CullDistanceSW (+0x2a0 / +0x2a4)
        internal bool ActorVisible(int zone, FBox box, float cull, float cullSW)
            => BoxVisible(zone, box) && CullVisible(box, cull, cullSW);
        internal bool CullOnly(FBox box, float cull, float cullSW) => CullVisible(box, cull, cullSW);
        internal bool BoxOnly(int zone, FBox box) => BoxVisible(zone, box);

        // Original: Engine.dll not exported: FUN_104bce50 [HP3 0x104bce50] (ProcessNode; called from RenderLevel 0x104bf6ae)
        void ProcessNode(int iNode, UE2WalkLight[] lights, UE2WalkProjector[] proj)
        {
            while (iNode != -1)
            {
                ref FBspNode n = ref M.Nodes[iNode];
                Surface(iNode, ref n, lights, proj);
                iNode = n.iPlane;     // the coplanar node, the tail call [0x104bd0c9]
            }
        }

        void Surface(int iNode, ref FBspNode n, UE2WalkLight[] lights, UE2WalkProjector[] proj)
        {
            ref FBspSurf surf = ref M.Surfs[n.iSurf];
            X53 dist = PlaneDot(n, O);
            float distF = dist.ToFloat();                                   // fst [ebp-0x28]
            int side;
            if (Gt(dist, X(0f))) side = 1;
            else
            {
                side = 0;
                if ((surf.PolyFlags & 0x4000100) == 0 && ViewZone != 0) return;
            }
            int sideZone = side == 1 ? n.iZone1 : n.iZone0, otherZone = side == 1 ? n.iZone0 : n.iZone1;
            if (!SphereVisible(ViewZone == 0 ? 0 : sideZone, n.Sphere2C)) return;
            uint pf = surf.PolyFlags;
            bool draw = false;
            if ((pf & 0x80) != 0)
            {
                // sky [0x104bcf39]
                draw = (pf & 1) == 0;
                if ((ShowFlags & 4) != 0 && Depth < 3 && Stencil)
                {
                    var zs = S.ZoneActor(sideZone); var zc = S.ZoneActor(ViewZone);
                    if (zs.SkyZone != 0 && (zc.Flags474 & 1) == 0)
                    {
                        if (Record) Events.Add($"SKYZONE {zs.SkyZone:x}");          // SkyZone +0xbc = its LevelInfo +0x488 [0x104bd008]
                        S.SkyZoneRendered(zs.SkyZone);
                        if (!SkyNodes.Contains(zs.SkyZoneNumber)) { SkyNodes.Add(zs.SkyZoneNumber); if (Record) Events.Add($"SKYNODE {zs.SkyZoneNumber}"); }
                        return;
                    }
                }
                if (!draw) return;
            }
            else if ((pf & 0x20000000) != 0)
            {
                if (Depth > 2 || !Stencil) { Draw(iNode, ref n, sideZone, lights, proj); return; }
                throw new NotSupportedException("HP3 ProcessNode: mirror surface (FMirrorSceneNode) [0x104bd148] is not ported");
            }
            else if (ViewZone == 0 || (pf & 0x4000000) == 0)
            {
                if ((pf & 0x8000000) == 0)
                {
                    if ((pf & 1) != 0 && (ShowFlags & 0x800) != 0) return;   // [0x104bdcca]: an invisible surface is skipped only with ShowFlags 0x800
                }
                else
                {
                    // anti-portal surface [0x104bd9xx]: its brush poly's volume goes into the side zone's list B
                    var poly = WorldPoly(n.iSurf);
                    if (poly != null && !Done(n.iSurf))
                    {
                        // ((Ny dy + Nz dz) + dx Nx), d = O - V0 in the register [0x104bdbfc..0x104bdc44]
                        X53 dx = R(X(O.x) - X(poly.V[0].x)), dy = R(X(O.y) - X(poly.V[0].y)), dz = R(X(O.z) - X(poly.V[0].z));
                        X53 f = R(R(R(X(poly.Normal.y) * dy) + R(X(poly.Normal.z) * dz)) + R(dx * X(poly.Normal.x)));
                        if (Lt(f, X(0f))) Reverse(poly);
                        Zv(sideZone).B.Insert(0, PortalVolume(poly, false));
                        MarkDone(n.iSurf);
                        if (Record) Events.Add($"ANTIPORTAL {n.iSurf} zone={sideZone}");
                    }
                    if ((pf & 1) != 0) return;
                }
            }
            else
            {
                // zone portal [0x104bd25c]
                draw = true;
                var poly = WorldPoly(n.iSurf);
                if (poly != null)
                {
                    if (Done(n.iSurf) || n.iZone0 == n.iZone1) draw = false;
                    else
                    {
                        if (side == 0) Reverse(poly);
                        if (S.ZoneActor(otherZone).Warp)
                            throw new NotSupportedException("HP3 ProcessNode: warp zone portal (FWarpZoneSceneNode) [0x104bd7b3] is not ported");
                        draw = false;
                        Portal(poly, distF, sideZone, otherZone);
                        MarkDone(n.iSurf);
                    }
                }
                if ((pf & 1) != 0 && !draw) return;
            }
            Draw(iNode, ref n, sideZone, lights, proj);
        }

        void Portal(UE2Poly poly, float distF, int sideZone, int otherZone)
        {
            var za = S.ZoneActor(otherZone); var zc = S.ZoneActor(ViewZone);
            if ((za.Flags474 & 1) != 0 || (zc.Flags474 & 1) != 0) return;
            if (zc.Excludes.Contains(za.Id)) return;
            float area = Area(poly);
            foreach (var v in UE2TickScratch.List(Zv(sideZone).B))
            {
                X53 a2 = AreaX(Clip(v, poly));
                if ((X53.Fcom(a2, X(area)) & 1) == 0) return;        // fully behind an anti-portal
                if (Gt(a2, X(0f))) Zv(otherZone).B.Insert(0, v);
            }
            foreach (var v in UE2TickScratch.List(Zv(sideZone).A))
            {
                bool clip = Gt(X(distF), X(1f)) || (X53.Fcom(X(distF), X(-1f)) & 5) == 1;
                if (!clip) { Zv(otherZone).A.Insert(0, v); continue; }
                var c = Clip(v, poly);
                if (c.V.Count != 0) Zv(otherZone).A.Insert(0, PortalVolume(c, true));
            }
            if ((Mask & (1UL << otherZone)) == 0)
            {
                Visible.Insert(0, otherZone); Mask |= 1UL << otherZone;
                if (Record) Events.Add($"ZONE {otherZone}");
                AntiPortalZone(otherZone);
            }
        }

        void Draw(int iNode, ref FBspNode n, int sideZone, UE2WalkLight[] lights, UE2WalkProjector[] proj)
        {
            // [0x104bd8d4]: the excluded zone, no section, or no ShowFlags 0x2000000: nothing drawn
            if (sideZone == ExcludeZone || n.Int60 == -1 || (ShowFlags & 0x2000000) == 0) return;
            ref FBspSurf surf = ref M.Surfs[n.iSurf];
            if ((surf.PolyFlags & 0x20000000) != 0 && (surf.PolyFlags & 1) != 0) return;
            if (surf.Material == 0 || !S.RequiresSorting(n.iSurf))
            {
                if (!DrawLists.TryGetValue(n.Int60, out var dl)) { DrawLists[n.Int60] = dl = new UE2BspDrawList(M, n.Int60, StreamOf?.Invoke(n.Int60)); DrawListOrder.Add(n.Int60); }
                if (Record) Events.Add($"ADD {n.Int60} {iNode} L={Ids(lights)} P={Ids(proj)}");
                dl.AddNode(iNode, lights, proj, Batches);
            }
            else { if (Record) Events.Add($"SORT {iNode} L={Ids(lights)} P={Ids(proj)}"); Sorted.Add((iNode, lights, proj, null)); }
        }

        bool Done(int s) => (SurfDone[s >> 3] & (1 << (s & 7))) != 0;
        void MarkDone(int s) => SurfDone[s >> 3] |= (byte)(1 << (s & 7));

        // The brush poly in world space [0x104bd310..0x104bd4d0]: (Normal, 0) and (Vertex, 1) through FDynamicActor +8
        UE2Poly WorldPoly(int iSurf)
        {
            var p = S.BrushPoly(iSurf);
            if (p == null) return null;
            float[] m = S.BrushLocalToWorld(iSurf);
            var w = new UE2Poly { Normal = UEHp3Matrix.Transform(p.Normal, 0f, m) };
            foreach (var v in p.V) w.V.Add(UEHp3Matrix.Transform(v, 1f, m));
            return w;
        }

        // Original: Engine.dll ?Reverse@FPoly@@QAEXXZ [HP3 0x1040b310]
        static void Reverse(UE2Poly p)
        {
            p.Normal = new Vector3(-p.Normal.x, -p.Normal.y, -p.Normal.z);
            p.V.Reverse();
        }

        static float Area(UE2Poly p) => AreaX(p).ToFloat();

        // Original: Engine.dll ?Area@FPoly@@QAEMXZ [HP3 0x1040b3f0]: the sum, stored as a float per step, of
        // |(Vi-1 - V0) x (Vi - V0)| (FVector::Size in the register); returns the stored float.
        static X53 AreaX(UE2Poly p)
        {
            if (p.V.Count < 3) return X(0f);
            Vector3 v0 = p.V[0];
            float ax = R(X(p.V[1].x) - X(v0.x)).ToFloat(), ay = R(X(p.V[1].y) - X(v0.y)).ToFloat(), az = R(X(p.V[1].z) - X(v0.z)).ToFloat();
            float acc = 0f;
            for (int i = 2; i < p.V.Count; i++)
            {
                float bz = R(X(p.V[i].z) - X(v0.z)).ToFloat(), by = R(X(p.V[i].y) - X(v0.y)).ToFloat(), bx = R(X(p.V[i].x) - X(v0.x)).ToFloat();
                float cz = R(R(X(ax) * X(by)) - R(X(ay) * X(bx))).ToFloat();
                float cy = R(R(X(az) * X(bx)) - R(X(ax) * X(bz))).ToFloat();
                float cx = R(R(X(ay) * X(bz)) - R(X(az) * X(by))).ToFloat();
                X53 size = X(UEHp3StaticMeshPrimitive.Size(new Vector3(cx, cy, cz)));
                acc = R(size + X(acc)).ToFloat();
                ax = bx; ay = by; az = bz;
            }
            return X(acc);
        }

        // Original: Engine.dll ?ClipPolygon@FConvexVolume@@QAE?AVFPoly@@V2@@Z [HP3 0x104b3e40]: per plane
        // FPoly::Split(-N, N * W, 1) [0x1040cfb0]; a poly wholly clipped comes back with no vertices.
        static UE2Poly Clip(UEHp3ConvexVolume v, UE2Poly src)
        {
            var p = new UE2Poly { Normal = src.Normal, V = UE2TickScratch.List(src.V) };
            for (int i = 0; i < v.NumPlanes; i++)
            {
                float nx = v.Planes[4 * i], ny = v.Planes[4 * i + 1], nz = v.Planes[4 * i + 2], w = v.Planes[4 * i + 3];
                var normal = new Vector3(-nx, -ny, -nz);
                var b = new Vector3(R(X(nx) * X(w)).ToFloat(), R(X(ny) * X(w)).ToFloat(), R(X(nz) * X(w)).ToFloat());   // FPlane::operator*(W)
                if (!Split(p, normal, b)) { p.V.Clear(); break; }
            }
            return p;
        }

        // Original: Engine.dll ?Split@FPoly@@QAEHABVFVector@@0H@Z [HP3 0x1040cfb0] with bNoOverflow 1: plane (N, B.N) as
        // (By Ny + Bz Nz) + Bx Nx; 14 or more vertices: SplitWithPlaneFast without output polys (the poly stays unless all
        // back); otherwise SplitWithPlaneFast and, when split, the front part kept. False when the poly is all behind.
        // spare (null: a new list): the list a split writes the front part into, cleared first; p.V becomes it (the caller
        // takes p's previous list back as its next spare when p.V changed).
        internal static bool Split(UE2Poly p, Vector3 n, Vector3 b, List<Vector3> spare = null)
        {
            float w = R(R(R(X(b.y) * X(n.y)) + R(X(b.z) * X(n.z))) + R(X(b.x) * X(n.x))).ToFloat();
            int r = SplitWithPlaneFast(p, n, w, p.V.Count < 14, spare);
            return r != 2;
        }

        // Original: Engine.dll ?SplitWithPlaneFast@FPoly@@QBEHVFPlane@@PAV1@1@Z [HP3 0x1040c9a0]: 0 coplanar, 1 front,
        // 2 back, 3 split (the front part written into p when keepFront). The edge point [FUN_1040beb0] as ported below.
        static int SplitWithPlaneFast(UE2Poly p, Vector3 n, float w, bool keepFront, List<Vector3> spare = null)
        {
            int cnt = p.V.Count; Span<int> side = cnt <= 64 ? stackalloc int[64] : new int[cnt]; bool f = false, bk = false;
            for (int i = 0; i < cnt; i++)
            {
                Vector3 v = p.V[i];
                X53 d = R(R(R(R(X(n.y) * X(v.y)) + R(X(n.x) * X(v.x))) + R(X(n.z) * X(v.z))) - X(w));
                if ((X53.Fcom(d, X(0f)) & 1) != 0) { side[i] = 1; if ((X53.Fcom(d, X(-0.25f)) & 0x45) == 1) bk = true; }
                else { side[i] = 0; if (Gt(d, X(0.25f))) f = true; }
            }
            if (!f) return bk ? 2 : 0;
            if (!bk) return 1;
            if (!keepFront) return 3;
            var front = spare ?? new List<Vector3>();
            front.Clear();
            int prevSide = side[cnt - 1]; Vector3 prev = p.V[cnt - 1];
            for (int i = 0; i < cnt; i++)
            {
                Vector3 cur = p.V[i];
                if (side[i] == prevSide) { if (side[i] == 0) front.Add(cur); }
                else
                {
                    front.Add(EdgePoint(prev, cur, n, w));
                    if (prevSide != 0) front.Add(cur);
                }
                prevSide = side[i]; prev = cur;
            }
            p.V = front;
            return 3;
        }

        // Original: Engine.dll not exported: FUN_1040beb0 [HP3 0x1040beb0] (called by SplitWithPlaneFast 0x1040cb05):
        // t = (W - ((Px Nx + Nz Pz) + Ny Py)) / ((dz Nz + dy Ny) + dx Nx) with dx in the register and dy, dz stored;
        // x = dx t stored + Px, y likewise, z = t dz in the register + Pz.
        static Vector3 EdgePoint(Vector3 a, Vector3 c, Vector3 n, float w)
        {
            X53 dx = R(X(c.x) - X(a.x));
            float dxf = dx.ToFloat(), dyf = R(X(c.y) - X(a.y)).ToFloat(), dzf = R(X(c.z) - X(a.z)).ToFloat();
            X53 num = R(X(w) - R(R(R(X(a.x) * X(n.x)) + R(X(n.z) * X(a.z))) + R(X(n.y) * X(a.y))));
            X53 den = R(R(R(X(dzf) * X(n.z)) + R(X(dyf) * X(n.y))) + R(dx * X(n.x)));
            X53 t = X53.Div53(num, den);
            float tx = R(X(dxf) * t).ToFloat(), ty = R(X(dyf) * t).ToFloat();
            return new Vector3(R(X(tx) + X(a.x)).ToFloat(), R(X(ty) + X(a.y)).ToFloat(), R(R(t * X(dzf)) + X(a.z)).ToFloat());
        }

        // Original: Engine.dll not exported: FUN_104bcae0 [HP3 0x104bcae0] (a portal's view volume): the poly's plane
        // (N, (V0y Ny + V0z Nz) + V0x Nx), FPlane(O, Vi, Vi+1) per edge while NumPlanes < 31, and with farPlane the far
        // plane of the view zone's distance fog (zone flag 4, ShowFlags 0x80000, the zone's fog end).
        UEHp3ConvexVolume PortalVolume(UE2Poly p, bool farPlane)
        {
            var cv = new UEHp3ConvexVolume();
            Vector3 v0 = p.V[0], nn = p.Normal;
            float w0 = R(R(R(X(v0.y) * X(nn.y)) + R(X(v0.z) * X(nn.z))) + R(X(v0.x) * X(nn.x))).ToFloat();
            cv.Planes[0] = nn.x; cv.Planes[1] = nn.y; cv.Planes[2] = nn.z; cv.Planes[3] = w0; cv.NumPlanes = 1;
            for (int i = 0; i < p.V.Count && cv.NumPlanes < 0x1f; i++)
            {
                var (pn, pw) = UEHp3CoreMath.Plane(O, p.V[i], p.V[(i + 1) % p.V.Count]);
                int k = cv.NumPlanes++ * 4;
                cv.Planes[k] = pn.x; cv.Planes[k + 1] = pn.y; cv.Planes[k + 2] = pn.z; cv.Planes[k + 3] = pw;
            }
            if (farPlane)
            {
                var z = S.ZoneActor(ViewZone);
                if ((z.Flags414 & 4) != 0 && (ShowFlags & 0x80000) != 0)
                {
                    var (fn, fw) = UE2SceneMatrices.FarPlane(ScreenToWorld, O, z.FogEnd);
                    int k = cv.NumPlanes++ * 4;
                    cv.Planes[k] = fn.x; cv.Planes[k + 1] = fn.y; cv.Planes[k + 2] = fn.z; cv.Planes[k + 3] = fw;
                }
            }
            return cv;
        }
    }
}
