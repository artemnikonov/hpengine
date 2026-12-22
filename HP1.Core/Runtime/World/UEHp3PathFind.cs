// HP3 (D-93, stage 2 part 19): the path search behind Controller.FindPathToward - AController::FindPath,
// APawn::findPathToward with FSortedPathList (addPath / findStartAnchor / findEndAnchor), breadthPathTo, CheckDetour,
// SetRouteCache, SetPath, HandleSpecial, ANavigationPoint::ClearForPathFinding / GetReachSpecTo, UReachSpec::supports,
// APawn::calcMoveFlags - ported from the HP3 Engine.dll disassembly. The path network (NavigationPoint.PathList, the
// ReachSpec objects) is the map's own; the judge's unbound records carry a copy of it (UEHp3UnboundReachSpec).
// Judge: tools/hp3/nav_judge.py.
using System;
using System.Collections;
using HP1.UEScript.Render;
using Vector3 = HP1.UEScript.UEVector;

namespace HP1.UEScript
{
    public partial class UEOctreeActor
    {
        // NavigationPoint (Engine 1148): PathList 0x3f8, visitedWeight 0x41c, nextNavigationPoint 0x424, nextOrdered 0x428,
        // prevOrdered 0x42c, previousPath 0x430, cost 0x434, ExtraCost 0x438, TransientCost 0x43c, FearCost 0x440,
        // the bit word 0x444, bQuerySpecialCost 0x46c bit 0
        // Unbound (the judge's records, tools/hp3/nav_judge.py) the record keeps the field itself.
        IList _pathList; public IList PathList { get => Obj is null ? _pathList : UEHp3View.Get(Obj, K_PathList) as IList; set => Unbound(_pathList = value); }
        int _visitedWeight; public int VisitedWeight { get => Obj is null ? _visitedWeight : UEHp3View.I(Obj, K_visitedWeight); set { if (Obj is null) _visitedWeight = value; else UEHp3View.Set(Obj, K_visitedWeight, value); } }
        int _navCost; public int NavCost { get => Obj is null ? _navCost : UEHp3View.I(Obj, K_cost); set { if (Obj is null) _navCost = value; else UEHp3View.Set(Obj, K_cost, value); } }
        int _extraCost; public int ExtraCost { get => Obj is null ? _extraCost : UEHp3View.I(Obj, K_ExtraCost); set => Unbound(_extraCost = value); }
        int _transientCost; public int TransientCost { get => Obj is null ? _transientCost : UEHp3View.I(Obj, K_TransientCost); set { if (Obj is null) _transientCost = value; else UEHp3View.Set(Obj, K_TransientCost, value); } }
        int _fearCost; public int FearCost { get => Obj is null ? _fearCost : UEHp3View.I(Obj, K_FearCost); set => Unbound(_fearCost = value); }
        bool _bQuerySpecialCost; public bool bQuerySpecialCost { get => Obj is null ? _bQuerySpecialCost : (UEHp3View.Word(Obj, 0x46c) & 1) != 0; set => Unbound(_bQuerySpecialCost = value); }
        UEOctreeActor _nextNav, _nextOrdered, _prevOrdered, _previousPath, _navList;
        public UEOctreeActor NextNavigationPoint { get => Obj is null ? _nextNav : NavRef(K_nextNavigationPoint); set => Unbound(_nextNav = value); }
        public UEOctreeActor NextOrdered { get => Obj is null ? _nextOrdered : NavRef(K_nextOrdered); set { if (Obj is null) _nextOrdered = value; else UEHp3View.Set(Obj, K_nextOrdered, UEHp3View.Obj(value)); } }
        public UEOctreeActor PrevOrdered { get => Obj is null ? _prevOrdered : NavRef(K_prevOrdered); set { if (Obj is null) _prevOrdered = value; else UEHp3View.Set(Obj, K_prevOrdered, UEHp3View.Obj(value)); } }
        public UEOctreeActor PreviousPath { get => Obj is null ? _previousPath : NavRef(K_previousPath); set { if (Obj is null) _previousPath = value; else UEHp3View.Set(Obj, K_previousPath, UEHp3View.Obj(value)); } }
        UEOctreeActor NavRef(int k) => Views.Octree(UEHp3View.Get(Obj, k) as UEObject);
        // ReachSpec (Engine 96): Distance 0x2c, Start 0x30, End 0x34, CollisionRadius 0x38, CollisionHeight 0x3c, reachFlags 0x40,
        // MaxLandingVelocity 0x44, bForced 0x4c bit 0
        public UEOctreeActor SpecStart(object spec) => spec is UEHp3UnboundReachSpec u ? u.Start : Views.Octree(UEHp3View.Get((UEObject)spec, K_Start) as UEObject);
        public UEOctreeActor SpecEnd(object spec) => spec is UEHp3UnboundReachSpec u ? u.End : Views.Octree(UEHp3View.Get((UEObject)spec, K_End) as UEObject);
        public static int SpecInt(object spec, int k) => spec is UEHp3UnboundReachSpec u ? u.Ints[k] : UEHp3View.I((UEObject)spec, k);
        public static bool SpecForced(object spec) => spec is UEHp3UnboundReachSpec u ? u.bForced : UEHp3View.Z((UEObject)spec, K_bForced);
        // LevelInfo.NavigationPointList 0x5fc
        public UEOctreeActor NavigationPointList { get => Obj is null ? _navList : Views.Octree(UEHp3View.Get(Obj, K_NavigationPointList) as UEObject); set => Unbound(_navList = value); }
        static readonly int K_PathList = UEHp3View.Key("PathList"), K_visitedWeight = UEHp3View.Key("visitedWeight"), K_cost = UEHp3View.Key("cost"),
            K_ExtraCost = UEHp3View.Key("ExtraCost"), K_TransientCost = UEHp3View.Key("TransientCost"), K_FearCost = UEHp3View.Key("FearCost"),
            K_nextNavigationPoint = UEHp3View.Key("nextNavigationPoint"), K_nextOrdered = UEHp3View.Key("nextOrdered"), K_prevOrdered = UEHp3View.Key("prevOrdered"),
            K_previousPath = UEHp3View.Key("previousPath"), K_Start = UEHp3View.Key("Start"), K_End = UEHp3View.Key("End"), K_bForced = UEHp3View.Key("bForced"),
            K_NavigationPointList = UEHp3View.Key("NavigationPointList");
        public static readonly int K_Distance = UEHp3View.Key("Distance"), K_SpecRadius = UEHp3View.Key("CollisionRadius"), K_SpecHeight = UEHp3View.Key("CollisionHeight"),
            K_reachFlags = UEHp3View.Key("reachFlags"), K_MaxLandingVelocity = UEHp3View.Key("MaxLandingVelocity");
    }

    // A ReachSpec of the judge's unbound records: Ints by the K_ keys of UEOctreeActor (Distance, CollisionRadius, CollisionHeight,
    // reachFlags, MaxLandingVelocity).
    public sealed class UEHp3UnboundReachSpec
    {
        public string Name;
        public UEOctreeActor Start, End;
        public readonly System.Collections.Generic.Dictionary<int, int> Ints = new();
        public bool bForced;
        public override string ToString() => Name;
    }

    public partial class UEHp3PawnActor
    {
        float _findAnchorFailedTime; public float FindAnchorFailedTime { get => Obj is null ? _findAnchorFailedTime : UEHp3View.F(Obj, K_FindAnchorFailedTime); set { if (Obj is null) _findAnchorFailedTime = value; else UEHp3View.Set(Obj, K_FindAnchorFailedTime, value); } }   // 0x444
        static readonly int K_FindAnchorFailedTime = UEHp3View.Key("FindAnchorFailedTime");
    }

    public partial class UEHp3ControllerActor
    {
        // GoalList[4] 0x454, RouteCache[16] 0x4a8, CurrentPathDir 0x4ec, RouteDist 0x4fc, LastRouteFind 0x500
        readonly UEOctreeActor[] _goalList = new UEOctreeActor[4], _routeCache = new UEOctreeActor[16];
        IList Arr(int k) => UEHp3View.Get(Obj, k) as IList ?? throw new InvalidOperationException("static array not materialized");
        public UEOctreeActor GoalList(int i) => Obj is null ? _goalList[i] : Views.Octree(Arr(K_GoalList)[i] as UEObject);
        public void SetGoalList(int i, UEOctreeActor a) { if (Obj is null) _goalList[i] = a; else Arr(K_GoalList)[i] = UEHp3View.Obj(a); }
        public UEOctreeActor RouteCache(int i) => Obj is null ? _routeCache[i] : Views.Octree(Arr(K_RouteCache)[i] as UEObject);
        public void SetRouteCache(int i, UEOctreeActor a) { if (Obj is null) _routeCache[i] = a; else Arr(K_RouteCache)[i] = UEHp3View.Obj(a); }
        Vector3 _currentPathDir; public Vector3 CurrentPathDir { get => Obj is null ? _currentPathDir : UEHp3View.V(Obj, K_CurrentPathDir); set { if (Obj is null) _currentPathDir = value; else UEHp3View.Set(Obj, K_CurrentPathDir, value); } }
        public UEOctreeActor SpecStartOf(object spec) => SpecStart(spec);
        float _routeDist; public float RouteDist { get => Obj is null ? _routeDist : UEHp3View.F(Obj, K_RouteDist); set { if (Obj is null) _routeDist = value; else UEHp3View.Set(Obj, K_RouteDist, value); } }
        float _lastRouteFind; public float LastRouteFind { get => Obj is null ? _lastRouteFind : UEHp3View.F(Obj, K_LastRouteFind); set { if (Obj is null) _lastRouteFind = value; else UEHp3View.Set(Obj, K_LastRouteFind, value); } }
        static readonly int K_GoalList = UEHp3View.Key("GoalList"), K_RouteCache = UEHp3View.Key("RouteCache"), K_CurrentPathDir = UEHp3View.Key("CurrentPathDir"),
            K_RouteDist = UEHp3View.Key("RouteDist"), K_LastRouteFind = UEHp3View.Key("LastRouteFind");
    }

    public static partial class UEHp3Physics
    {
        const uint bEndPoint = 0x1, bTransientEndPoint = 0x2, bBlocked = 0x8, bSpecialForced = 0x10000;
        static int AppFloor(float f) => UE2Math.Ftol(Math.Floor(f));
        // An event's actor argument and actor result: the bound object; the judge's unbound records pass as themselves.
        static object EvArg(UEOctreeActor a) => a?.Obj ?? (object)a;
        static UEOctreeActor EvActor(UEOctreeActor ctx, object o) => o is UEOctreeActor u ? u : o is UEObject x ? ctx.Views.Octree(x) : null;

        // Original: Engine.dll ?execFindPathToward@AController@@QAEXAAUFFrame@@QAX@Z [HP3 0x103fe820]
        public static UEOctreeActor ExecFindPathToward(IUEHp3PhysHost h, UEHp3ControllerActor c, UEOctreeActor goal, bool bWeightDetours)
            => goal == null ? null : FindPath(h, c, default, goal, bWeightDetours);   // no goal: debugf "Warning: No goal for FindPathToward ..." (not kept)

        // Original: Engine.dll ?FindPath@AController@@QAEPAVAActor@@VFVector@@PAV2@H@Z [HP3 0x103fe5a0]
        public static UEOctreeActor FindPath(IUEHp3PhysHost h, UEHp3ControllerActor c, Vector3 point, UEOctreeActor goal, bool bWeightDetours)
        {
            if (c.Pawn is not UEHp3PawnActor p) return null;   // debugf "Warning: No pawn for FindPath ..." (not kept)
            c.LastRouteFind = Time(h, c);
            c.PendingMover = null;
            c.CtrlFlags &= ~bPreparingMove;
            return 0f < FindPathToward(h, p, goal, point, null, 0f, bWeightDetours) ? SetPath(h, c, true) : null;
        }

        // Original: Engine.dll not exported: FUN_104c4db0 [HP3 0x104c4db0] (findPathToward's weight function without one given;
        // the code address findPathToward loads): 1 at a bEndPoint, else 0
        static double FindEndPoint(UEOctreeActor n, UEHp3PawnActor p, float best) => (n.NavFlags & bEndPoint) != 0 ? 1.0 : 0.0;

        // Original: Engine.dll not exported: FUN_103fbd10 [HP3 0x103fbd10] (execFindRandomDest's weight function, thunk 0x10307563):
        // appFrand() + 1000.0f at a node with NavFlags (+0x444) bit 0, else appFrand(), left in st0 (breadthPathTo compares the
        // register value with BestWeight [HP3 0x104c5acc fcom] before storing it as a float).
        static double FindRandom(IUEHp3PhysHost h, UEOctreeActor n) => (n.NavFlags & bEndPoint) != 0 ? NavFrand(h) + 1000.0 : NavFrand(h);

        // Original: Engine.dll ?execFindRandomDest@AController@@QAEXAAUFFrame@@QAX@Z [HP3 0x10402a30]
        // No Pawn (+0x3f8): None. Else PendingMover (+0x450) = None, bPreparingMove (+0x40c bit 0x80) cleared, findPathToward(None,
        // (0,0,0), FindRandom, 0, 0) [0x10402ae6]; a result above 0 (fcomp 0.0; test ah, 0x41) gives RouteGoal (+0x4f8) when it IsA
        // NavigationPoint, else None. (LastRouteFind is not written, unlike FindPath.)
        public static UEOctreeActor ExecFindRandomDest(IUEHp3PhysHost h, UEHp3ControllerActor c)
        {
            if (c.Pawn is not UEHp3PawnActor p) return null;
            c.PendingMover = null;
            c.CtrlFlags &= ~bPreparingMove;
            if (!(0f < FindPathToward(h, p, null, default, (n, _, _) => FindRandom(h, n), 0f, false))) return null;
            UEOctreeActor g = c.RouteGoal;
            return g != null && g.IsA("NavigationPoint") ? g : null;
        }

        // Original: Engine.dll ?findPathToward@APawn@@QAEMPAVAActor@@VFVector@@P6AMPAVANavigationPoint@@PAV1@M@ZMH@Z [HP3 0x104c62e0]
        static float FindPathToward(IUEHp3PhysHost h, UEHp3PawnActor p, UEOctreeActor goal, Vector3 dest, Func<UEOctreeActor, UEHp3PawnActor, float, double> weightFn, float bestWeight, bool bWeightDetours)
        {
            p.NextPathRadius = 0f;
            var info = (UEHp3LevelInfoActor)p.Level;
            if (info.NavigationPointList == null) return 0f;
            float now = Time(h, p);
            if (p.FindAnchorFailedTime == now) return 0f;
            if (p.Controller is not UEHp3ControllerActor c) return 0f;
            bool noFn = weightFn == null;
            Vector3 realLoc = p.Location;
            UEOctreeActor goalNav = goal != null && goal.IsA("NavigationPoint") ? goal : null;
            bool bOnlyCheckVisible = false;
            float goalDist = 0f, startDist = 0f;
            if (goal != null)
            {
                dest = goal.Location;
                if (goalNav == null)
                {
                    if (goal.IsA("Pawn"))   // vtable +0x190 IsAPawn
                    {
                        var gp = (UEHp3PawnActor)goal;
                        bool anchored = ValidAnchor(h, gp);
                        if (anchored) { goalNav = gp.Anchor; goalDist = F(UE2Math.Size(Sub(goalNav.Location, dest))); }
                        else
                        {
                            // [HP3 0x104c642c..0x104c6468]: Cast<AAIController>(goal's Controller) [0x1047f010] polling MoveToward
                            // (GetStateFrame()->LatentAction == 503): Cast<ANavigationPoint>(its MoveTarget, +0x42c) [0x104012c0] is
                            // the goal node, goalDist left 0
                            if (gp.Controller is UEHp3ControllerActor ac && ac.IsA("AIController") && h.LatentAction(ac) == 503
                                && ac.MoveTarget is { } mt && mt.IsA("NavigationPoint"))
                                goalNav = mt;
                        }
                        if (goalNav == null && !anchored)
                        {
                            UEOctreeActor la = gp.LastAnchor;
                            if (la != null && p.Anchor != la && (double)now - gp.LastValidAnchorTime < 0.25 && gp.Controller is UEHp3ControllerActor gc && UEHp3Controller.LineOfSightTo(h, gc, la, false))
                            { goalNav = la; goalDist = F(UE2Math.Size(Sub(la.Location, dest))); }
                            if (goalNav == null)
                            {
                                if (gp.Physics == 2)
                                {
                                    la = gp.LastAnchor;
                                    if (la != null && p.Anchor != la && (double)now - gp.LastValidAnchorTime < 1.0 && gp.Controller is UEHp3ControllerActor gc2 && UEHp3Controller.LineOfSightTo(h, gc2, la, false))
                                    { goalNav = la; goalDist = F(UE2Math.Size(Sub(la.Location, dest))); }
                                    else bOnlyCheckVisible = true;
                                }
                                // [HP3 0x104c65a8..0x104c65d9]: Cast<APlayerController>(goal's Controller) [0x103450b0]; the goal standing
                                // exactly at its FailedPathStart (+0x824, FVector::operator==) looks only for a visible end anchor
                                if (goalNav == null && gp.Controller is UEHp3ControllerActor gpc && gpc.IsAPlayerController())
                                {
                                    Vector3 fs = gpc.FailedPathStart, gl = gp.Location;
                                    if (gl.x == fs.x && gl.y == fs.y && gl.z == fs.z) bOnlyCheckVisible = true;
                                }
                            }
                        }
                    }
                    else if (goal.IsA("CarriedObject")) Unported("APawn::findPathToward toward a CarriedObject");
                    else if (goal.Physics == 2) bOnlyCheckVisible = true;
                }
            }
            if (!ValidAnchor(h, p)) p.Anchor = null;
            if (p.Anchor != null && (goalNav != null || !noFn))
            {
                for (var n = info.NavigationPointList; n != null; n = n.NextNavigationPoint) ClearForPathFinding(n);
            }
            else
            {
                var startList = new SortedPathList();
                var goalList = new SortedPathList();
                for (var n = info.NavigationPointList; n != null; n = n.NextNavigationPoint)
                {
                    ClearForPathFinding(n);
                    if ((n.NavFlags & bBlocked) != 0) continue;
                    if (p.Anchor == null)
                    {
                        int d = AppRound(F(UE2Math.SizeSquared(Sub(p.Location, n.Location))));
                        if (d < UEHp3GSys.MAXPATHDISTSQ) startList.AddPath(n, d);
                    }
                    if (goalNav == null && noFn)
                    {
                        int d = AppRound(F(UE2Math.SizeSquared(Sub(dest, n.Location))));
                        if (d < UEHp3GSys.MAXPATHDISTSQ) goalList.AddPath(n, d);
                    }
                }
                if (p.Anchor == null)
                {
                    if (startList.Num > 0) p.Anchor = startList.FindStartAnchor(h, p);
                    if (p.Anchor == null) { p.FindAnchorFailedTime = now; return 0f; }
                    p.LastValidAnchorTime = now;
                    p.LastAnchor = p.Anchor;
                    UEOctreeActor a = p.Anchor;
                    startDist = F(UE2Math.Size(Sub(a.Location, p.Location)));
                    double dz = Math.Abs((double)a.Location.z - p.Location.z);
                    float maxH = p.CollisionHeight < a.CollisionHeight ? a.CollisionHeight : p.CollisionHeight;
                    if (dz < maxH && !((double)a.CollisionRadius + p.CollisionRadius < F(Size2D(Sub(a.Location, p.Location))))) startDist = 0f;
                }
                if (goalNav == null && noFn)
                {
                    if (goalList.Num <= 0) return 0f;
                    bool anyNetwork = goal != null && AcceptNearbyPath(c, goal);
                    UEOctreeActor end = goalList.FindEndAnchor(h, p, goal, dest, anyNetwork, bOnlyCheckVisible);
                    goalNav = end;
                    if (end == null) return 0f;
                    if (goal != null)
                    {
                        if (goal.IsA("Pawn")) { ((UEHp3PawnActor)goal).LastValidAnchorTime = now; ((UEHp3PawnActor)goal).LastAnchor = end; }
                        else if (goal.IsA("CarriedObject")) Unported("APawn::findPathToward toward a CarriedObject");
                    }
                    goalDist = F(UE2Math.Size(Sub(end.Location, dest)));
                }
                if (goalNav == p.Anchor)
                {
                    UEOctreeActor a = p.Anchor;
                    if (ReachedDestination(h, p, Sub(a.Location, p.Location), goal))
                    {
                        if (goal == null) return 0f;
                        c.SetRouteCache(0, goal);
                    }
                    else
                    {
                        Vector3 ga = UE2Math.SafeNormal(Sub(dest, a.Location));
                        Vector3 pa = UE2Math.SafeNormal(Sub(p.Location, a.Location));
                        double dot = (double)pa.x * ga.x + (double)pa.z * ga.z + (double)pa.y * ga.y;
                        c.SetRouteCache(0, dot <= 0.9 ? a : goal);
                    }
                    return F(UE2Math.Size(Sub(dest, p.Location)));
                }
            }
            // the search proper
            if (goalNav != null) goalNav.NavFlags |= bEndPoint;
            h.FarMoveActor(p, realLoc, true, true, false);
            p.Anchor.VisitedWeight = AppRound(startDist);
            UEOctreeActor best = BreadthPathTo(h, p, noFn ? FindEndPoint : weightFn, p.Anchor, CalcMoveFlags(p), ref bestWeight, bWeightDetours);
            if (best == null) return 0f;
            SetRouteCache(h, c, best, startDist, goalDist);
            return bestWeight;
        }

        // AController vtable +0x1a4. Original: Engine.dll ?AcceptNearbyPath@AAIController@@UAEHPAVAActor@@@Z [HP3 0x104010f0]
        // (a pawn or a falling goal); ?AcceptNearbyPath@AController@@UAEHPAVAActor@@@Z [HP3 0x103fcb30] (0; APlayerController's too)
        static bool AcceptNearbyPath(UEHp3ControllerActor c, UEOctreeActor goal)
            => c.IsA("AIController") && goal != null && (goal.IsA("Pawn") || goal.Physics == 2);

        // FSortedPathList: Path[32] +0, Dist[32] +0x80, numPoints +0x100
        internal sealed class SortedPathList
        {
            readonly UEOctreeActor[] Path = new UEOctreeActor[32];
            public UEOctreeActor this[int i] => Path[i];
            readonly int[] Dist = new int[32];
            public int Num;

            // Original: Engine.dll not exported: FUN_104c4de0 [HP3 0x104c4de0] (FSortedPathList::addPath; findPathToward's calls)
            public void AddPath(UEOctreeActor node, int dist)
            {
                int start = 0;
                if (Num > 8)
                {
                    int mid = Num / 2;
                    if (dist > Dist[mid]) { start = mid; if (Num > 16) { int q = Num / 4 + mid; if (dist > Dist[q]) start = q; } }
                    else if (Num > 16) { int q = Num / 4; if (dist > Dist[q]) start = q; }
                }
                while (start < Num && dist > Dist[start]) start++;
                if (start >= 32) return;
                UEOctreeActor carried = Path[start];
                float carriedDist = Dist[start];   // fild / fstp float: the move down the list rounds it through a float
                Path[start] = node; Dist[start] = dist;
                if (Num < 32) Num++;
                for (int i = start + 1; i < Num; i++)
                {
                    UEOctreeActor nextPath = Path[i];
                    float nextDist = Dist[i];
                    Path[i] = carried;
                    Dist[i] = AppRound(carriedDist);
                    carried = nextPath; carriedDist = nextDist;
                }
            }

            // Original: Engine.dll not exported: FUN_104c4f90 [HP3 0x104c4f90] (FSortedPathList::findStartAnchor; findPathToward's call)
            public UEOctreeActor FindStartAnchor(IUEHp3PhysHost h, UEHp3PawnActor p)
            {
                for (int i = 0; i < Num; i++)
                {
                    UEOctreeActor n = Path[i];
                    var hit = NewHit();
                    UEHp3LineCheck.SingleLineCheck(h, hit, p, n.Location, p.Location, 0x286, default);
                    if (hit.Actor != null)
                    {
                        hit = NewHit();
                        UEHp3LineCheck.SingleLineCheck(h, hit, p, new Vector3(n.Location.x, n.Location.y, F((double)n.CollisionHeight + n.Location.z)),
                            new Vector3(p.Location.x, p.Location.y, F((double)p.CollisionHeight + p.Location.z)), 0x286, default);
                        if (hit.Actor != null) continue;
                    }
                    if (PawnActorReachable(h, p, n, true, false)) return n;
                }
                return null;
            }

            // Original: Engine.dll not exported: FUN_104c5200 [HP3 0x104c5200] (FSortedPathList::findEndAnchor; findPathToward's call)
            public UEOctreeActor FindEndAnchor(IUEHp3PhysHost h, UEHp3PawnActor p, UEOctreeActor goal, Vector3 goalLoc, bool bAnyNetwork, bool bOnlyCheckVisible)
            {
                if (bOnlyCheckVisible && !bAnyNetwork) return null;
                Vector3 realLoc = p.Location;
                UEOctreeActor nearestVisible = null;
                for (int i = 0; i < Num; i++)
                {
                    UEOctreeActor n = Path[i];
                    var hit = NewHit();
                    UEHp3LineCheck.SingleLineCheck(h, hit, p, goalLoc, n.Location, 0x286, default);
                    if (hit.Actor != null)
                    {
                        Vector3 nTop = new Vector3(n.Location.x, n.Location.y, F((double)n.CollisionHeight + n.Location.z));
                        Vector3 end = goal != null ? new Vector3(goalLoc.x, goalLoc.y, F((double)goal.CollisionHeight + goalLoc.z)) : goalLoc;
                        hit = NewHit();
                        UEHp3LineCheck.SingleLineCheck(h, hit, p, end, nTop, 0x286, default);
                        if (hit.Actor != null) continue;
                    }
                    if (bOnlyCheckVisible) return n;
                    Vector3 test = new Vector3(n.Location.x, n.Location.y, F((double)n.Location.z + p.CollisionHeight - n.CollisionHeight));
                    if (!h.FarMoveActor(p, test, true, true, false)) continue;
                    bool reach = goal != null ? PawnActorReachable(h, p, goal, true, false) : PawnPointReachable(h, p, goalLoc, true);
                    if (reach) { h.FarMoveActor(p, realLoc, true, true, false); return n; }
                    if (bAnyNetwork && nearestVisible == null) nearestVisible = n;
                }
                if (p.Location.x != realLoc.x || p.Location.y != realLoc.y || p.Location.z != realLoc.z) h.FarMoveActor(p, realLoc, true, true, false);
                return nearestVisible;
            }
        }

        // APawn vtable +0x1a4: AVehicle overrides it [HP3 0x10547740] (not ported)
        public static bool PawnPointReachable(IUEHp3PhysHost h, UEHp3PawnActor p, Vector3 dest, bool bKnowVisible)
        {
            if (p.IsA("Vehicle")) Unported("AVehicle::pointReachable");
            return PointReachable(h, p, dest, bKnowVisible);
        }

        // Original: Engine.dll ?pointReachable@APawn@@UAEHVFVector@@H@Z [HP3 0x1047a8c0]
        // Not the editor: the 2D distance (z = 0) squared, stored as a float, against (int) MAXPATHDISTSQ (fild; fcomp; test ah,5;
        // jp: only "MAXPATHDISTSQ < dist" leaves). Not bKnowVisible: XLevel +0xd4 SingleLineCheck from the eye (Location.z +
        // BaseEyeHeight +0x4c0, stored float) to the point, TraceFlags 0x286, no extent; any Hit.Actor -> 0. Then FarMoveActor
        // (+0xa4) to the point (test 1, noCheck 0): when it fits, the point becomes where the pawn stood and the pawn goes back
        // (test 1, noCheck 1). Reachable(point, NULL).
        static bool PointReachable(IUEHp3PhysHost h, UEHp3PawnActor p, Vector3 dest, bool bKnowVisible)
        {
            if (!h.IsEditor)
            {
                float distSq = F(UE2Math.SizeSquared(new Vector3(F((double)dest.x - p.Location.x), F((double)dest.y - p.Location.y), 0f)));
                if ((double)UEHp3GSys.MAXPATHDISTSQ < distSq) return false;
            }
            if (!bKnowVisible)
            {
                var hit = NewHit();
                Vector3 eye = new Vector3(p.Location.x, p.Location.y, F((double)p.Location.z + p.BaseEyeHeight));
                UEHp3LineCheck.SingleLineCheck(h, hit, p, dest, eye, 0x286, default);
                if (hit.Actor != null) return false;
            }
            Vector3 start = p.Location;
            if (h.FarMoveActor(p, dest, true, false, false))
            {
                dest = p.Location;
                h.FarMoveActor(p, start, true, true, false);
            }
            return Reachable(h, p, dest, null) != 0;
        }

        // Original: Engine.dll ?ClearForPathFinding@ANavigationPoint@@UAEXXZ [HP3 0x1045b230] (vtable +0x1c4; no shipped override)
        static void ClearForPathFinding(UEOctreeActor n)
        {
            uint f = n.NavFlags;
            n.NavFlags = (f & ~(bEndPoint | bTransientEndPoint)) | ((f >> 1) & 1);
            int cost = n.FearCost + n.ExtraCost + n.TransientCost;
            n.VisitedWeight = 10000000;
            n.NextOrdered = null; n.PrevOrdered = null; n.PreviousPath = null;
            n.NavCost = cost;
            n.TransientCost = 0;
        }

        // Original: Engine.dll ?GetReachSpecTo@ANavigationPoint@@QAEPAVUReachSpec@@PAV1@@Z [HP3 0x1045bbc0]
        static object GetReachSpecTo(UEOctreeActor n, UEOctreeActor nav)
        {
            if (n.PathList is not IList l) return null;
            foreach (object s in l)
            {
                if (s == null) throw new InvalidOperationException($"{n.Name}: a None ReachSpec in PathList (the original reads through it)");
                if (n.SpecEnd(s) == nav) return s;
            }
            return null;
        }

        // Original: Engine.dll ?supports@UReachSpec@@QAEHHHHH@Z [HP3 0x10333e80]
        static bool Supports(object s, int iRadius, int iHeight, int moveFlags, int iMaxFallVelocity)
        {
            int flags = UEOctreeActor.SpecInt(s, UEOctreeActor.K_reachFlags);
            return UEOctreeActor.SpecInt(s, UEOctreeActor.K_SpecRadius) >= iRadius && UEOctreeActor.SpecInt(s, UEOctreeActor.K_SpecHeight) >= iHeight
                && (flags & moveFlags) == flags
                && (UEOctreeActor.SpecInt(s, UEOctreeActor.K_MaxLandingVelocity) <= iMaxFallVelocity || UEOctreeActor.SpecForced(s));
        }
        // the callers' supports(ftol(CollisionRadius), ftol(CollisionHeight), calcMoveFlags(), ftol(MaxFallSpeed))
        static bool PawnSupports(UEHp3PawnActor p, object s)
            => Supports(s, UEHp3Tick.Ftol(p.CollisionRadius), UEHp3Tick.Ftol(p.CollisionHeight), CalcMoveFlags(p), UEHp3Tick.Ftol(p.MaxFallSpeed));

        // Original: Engine.dll ?calcMoveFlags@APawn@@QAEHXZ [HP3 0x10470bc0]: R_WALK 1 | R_FLY 2 | R_SWIM 4 | R_JUMP 8 | R_DOOR 16 |
        // R_SPECIAL 32 | R_LADDER 64 | 256 (always) | R_PLAYERONLY 512
        static int CalcMoveFlags(UEHp3PawnActor p)
        {
            uint pf = p.PawnFlags, cf = ((UEHp3ControllerActor)p.Controller).CtrlFlags;
            int b(uint w, int bit) => (int)((w >> bit) & 1);
            return b(pf, 14) | b(pf, 16) << 1 | b(pf, 15) << 2 | b(pf, 12) << 3 | b(cf, 4) << 4 | b(cf, 5) << 5 | b(pf, 17) << 6 | 256 | b(cf, 0) << 9;
        }

        // Original: Engine.dll ?breadthPathTo@APawn@@QAEPAVANavigationPoint@@P6AMPAV2@PAV1@M@Z0HPAMH@Z [HP3 0x104c59e0]
        static UEOctreeActor BreadthPathTo(IUEHp3PhysHost h, UEHp3PawnActor p, Func<UEOctreeActor, UEHp3PawnActor, float, double> weightFn, UEOctreeActor start, int moveFlags, ref float bestWeight, bool bWeightDetours)
        {
            UEOctreeActor bestDest = null, lastAdd = start;
            int iRadius = AppFloor(p.CollisionRadius), iHeight = AppFloor(p.CollisionHeight), iMaxFallSpeed = AppFloor(p.MaxFallSpeed);
            float crouchMultiplier = F(UEHp3GSys.CROUCHCOSTMULTIPLIER / (double)p.WalkingPct);
            if ((p.PawnFlags & bCanCrouch) != 0) { iHeight = AppFloor(p.CrouchHeight); iRadius = AppFloor(p.CrouchRadius); }
            int moved = 0, n = 0, addCount = 1;
            if (p.Controller != null) h.CallEvent(p.Controller, "SetupSpecialPathAbilities");
            float defaultHeight = p.DefaultCollisionHeight;
            for (UEOctreeActor cur = start; cur != null; cur = cur.NextOrdered)
            {
                double w = weightFn(cur, p, bestWeight);   // st0, compared before the float store [HP3 0x104c5acc..0x104c5adb]
                if (w > bestWeight) { bestWeight = (float)w; bestDest = cur; }
                if (bestWeight >= 1f) return CheckDetour(h, p, bestDest, start, bWeightDetours);
                if (n++ > 250)
                {
                    if (bestWeight > 0f) return CheckDetour(h, p, bestDest, start, bWeightDetours);
                    n = 200;
                }
                if ((cur.NavFlags & bBlocked) == 0 && !HurtByVolume(p, cur))
                {
                    IList paths = cur.PathList;
                    for (int i = 0; i < (paths?.Count ?? 0); i++)
                    {
                        object spec = paths[i];
                        if (spec == null) continue;
                        if (UEOctreeActor.SpecInt(spec, UEOctreeActor.K_SpecRadius) < iRadius || UEOctreeActor.SpecInt(spec, UEOctreeActor.K_SpecHeight) < iHeight) continue;
                        int rf = UEOctreeActor.SpecInt(spec, UEOctreeActor.K_reachFlags);
                        if ((rf & moveFlags) != rf) continue;
                        if (UEOctreeActor.SpecInt(spec, UEOctreeActor.K_MaxLandingVelocity) > iMaxFallSpeed && !UEOctreeActor.SpecForced(spec)) continue;
                        UEOctreeActor end = cur.SpecEnd(spec);
                        if (end == null) continue;
                        int dist = UEOctreeActor.SpecInt(spec, UEOctreeActor.K_Distance), cost;
                        if (!end.bQuerySpecialCost && !(UEOctreeActor.SpecForced(spec) && (end.NavFlags & bSpecialForced) != 0))
                        {
                            int sh = UEOctreeActor.SpecInt(spec, UEOctreeActor.K_SpecHeight);
                            cost = sh < defaultHeight ? UEHp3Tick.Ftol((double)dist * crouchMultiplier + end.NavCost) : end.NavCost + dist;
                        }
                        else cost = UEValue.ToInt(h.CallEvent(end, "SpecialCost", EvArg(p), spec)) + dist;
                        int newVisit = cur.VisitedWeight + cost;
                        if (end.VisitedWeight <= newVisit) continue;
                        end.PreviousPath = cur;
                        if (end.PrevOrdered != null)
                        {
                            UEOctreeActor po = end.PrevOrdered;
                            po.NextOrdered = end.NextOrdered;
                            if (end.NextOrdered != null) end.NextOrdered.PrevOrdered = po;
                            if (lastAdd == end) { if (end.PrevOrdered.VisitedWeight > newVisit) lastAdd = end.PrevOrdered; }
                            else if (end.VisitedWeight > lastAdd.VisitedWeight && newVisit < lastAdd.VisitedWeight) addCount--;
                        }
                        else if (newVisit > lastAdd.VisitedWeight) addCount++;
                        else addCount--;
                        end.VisitedWeight = newVisit;
                        UEOctreeActor at = lastAdd.VisitedWeight < newVisit ? lastAdd : cur;
                        int k = 0;
                        while (at.NextOrdered is { } nx && nx.VisitedWeight < end.VisitedWeight)
                        {
                            if (k++ > 500) return null;
                            at = nx;
                        }
                        if (at.NextOrdered != end)
                        {
                            if (at.NextOrdered != null) at.NextOrdered.PrevOrdered = end;
                            end.NextOrdered = at.NextOrdered;
                            at.NextOrdered = end;
                            end.PrevOrdered = at;
                        }
                    }
                }
                addCount++;
                int target = AppFloor(addCount * 0.5f);
                while (moved < target) { moved++; if (lastAdd.NextOrdered != null) lastAdd = lastAdd.NextOrdered; }
            }
            return CheckDetour(h, p, bestDest, start, bWeightDetours);
        }

        // Original: Engine.dll ?CheckDetour@APawn@@QAEPAVANavigationPoint@@PAV2@0H@Z [HP3 0x104c5720]
        static UEOctreeActor CheckDetour(IUEHp3PhysHost h, UEHp3PawnActor p, UEOctreeActor bestDest, UEOctreeActor start, bool bWeightDetours)
        {
            if (!bWeightDetours || start == null || bestDest == null || start == bestDest || p.Anchor == null) return bestDest;
            UEOctreeActor detourDest = null;
            for (int i = 0; ; i++)
            {
                UEOctreeActor a = p.Anchor;
                IList l = a.PathList;
                if (i >= (l?.Count ?? 0)) break;
                UEOctreeActor end = a.SpecEnd(l[i]);
                if (!(2.0 * UEHp3GSys.MAXPATHDIST > end.VisitedWeight)) continue;
                object back = GetReachSpecTo(end, a);
                if (back == null || UEOctreeActor.SpecForced(back)) continue;
                // the weight is compared with the detour weight the body never raises from 0
                if (UEValue.AsFloat(h.CallEvent(end, "DetourWeight", EvArg(p), (float)end.VisitedWeight)) > 0f) detourDest = end;
            }
            if (detourDest == null) return bestDest;
            UEOctreeActor first = bestDest;
            for (UEOctreeActor n = bestDest; n != null; n = n.PreviousPath) { if (n == detourDest) return bestDest; first = n; }
            if (p.Controller is not UEHp3ControllerActor c) return bestDest;
            c.RouteGoal = bestDest;
            c.RouteDist = bestDest.VisitedWeight;
            if (!UEInterpreter.ToBool(h.CallEvent(c, "AllowDetourTo", EvArg(detourDest)))) return bestDest;
            if (first != p.Anchor)
            {
                first.PreviousPath = p.Anchor;
                p.Anchor.PreviousPath = detourDest;
                detourDest.PreviousPath = null;
                return bestDest;
            }
            for (UEOctreeActor n = bestDest; n != null; n = n.PreviousPath)
                if (n.PreviousPath == p.Anchor) { n.PreviousPath = detourDest; detourDest.PreviousPath = p.Anchor; break; }
            return bestDest;
        }

        // Original: Engine.dll ?SetRouteCache@AController@@QAEXPAVANavigationPoint@@MM@Z [HP3 0x104c5ee0]
        static void SetRouteCache(IUEHp3PhysHost h, UEHp3ControllerActor c, UEOctreeActor endPath, float startDist, float goalDist)
        {
            c.RouteGoal = endPath;
            if (endPath == null) return;
            c.RouteDist = F(endPath.VisitedWeight + (double)goalDist);
            endPath.NextOrdered = null;
            UEOctreeActor n = endPath;
            while (n.PreviousPath != null) { n.PreviousPath.NextOrdered = n; n = n.PreviousPath; }
            var p = c.Pawn as UEHp3PawnActor;
            if (p != null && startDist > 0f)
            {
                UEOctreeActor next = n.NextOrdered;
                if (next != null)
                {
                    float d1 = F(UE2Math.Size(Sub(p.Location, next.Location)));
                    float d2 = F(UE2Math.Size(Sub(n.Location, next.Location)));
                    if (UEHp3GSys.MAXPATHDIST * 0.75 > d1 && d1 < d2
                        && (h.NetMode != 0 || (double)Time(h, c) - p.LastRenderTime < 5.0 || startDist > 250f))
                    {
                        var hit = NewHit();
                        UEHp3LineCheck.SingleLineCheck(h, hit, c, next.Location, p.Location, 0x286, default);
                        if (hit.Actor == null && PawnActorReachable(h, p, next, true, true)) n = next;
                    }
                }
            }
            else if (n.NextOrdered != null) n = n.NextOrdered;
            for (int i = 0; i < 16; i++)
            {
                c.SetRouteCache(i, n);
                if (n != null) n = n.NextOrdered;
            }
            if (p != null && c.RouteCache(1) != null)
            {
                UEOctreeActor r0 = c.RouteCache(0), r1 = c.RouteCache(1);
                object s = r0 != null && r0.IsA("NavigationPoint") && r1.IsA("NavigationPoint") ? GetReachSpecTo(r0, r1) : null;
                p.NextPathRadius = s != null ? UEOctreeActor.SpecInt(s, UEOctreeActor.K_SpecRadius) : 0f;
            }
        }

        // the static Visited[4] SetPath keeps between calls (DAT_107e539c [HP3])
        static readonly UEOctreeActor[] SetPathVisited = new UEOctreeActor[4];
        // A new level: a kept actor of the level before stays a taken slot that equals nothing, without holding that level in memory.
        static readonly UEOctreeActor GoneActor = (UEOctreeActor)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(UEOctreeActor));
        internal static void LevelGone() { for (int i = 0; i < 4; i++) if (SetPathVisited[i] is not null) SetPathVisited[i] = GoneActor; }

        // Original: Engine.dll ?SetPath@AController@@QAEPAVAActor@@H@Z [HP3 0x103fc810]
        static UEOctreeActor SetPath(IUEHp3PhysHost h, UEHp3ControllerActor c, bool bInitialPath)
        {
            UEOctreeActor bestPath = c.RouteCache(0);
            var p = (UEHp3PawnActor)c.Pawn;
            if (!ValidAnchor(h, p)) return bestPath;
            if (bInitialPath)
            {
                Array.Clear(SetPathVisited);
                if (c.RouteGoal != c.GoalList(0))
                {
                    c.SetGoalList(0, c.RouteGoal);
                    for (int i = 1; i < 4; i++) c.SetGoalList(i, null);
                }
                else if (c.GoalList(1) != null)
                {
                    int i = 1;
                    while (c.GoalList(i) != null) if (++i == 4) Unported("AController::SetPath with GoalList full (the original reads past it)");
                    UEOctreeActor next = c.GoalList(i - 1);
                    if (PawnActorReachable(h, p, next, false, false))
                    {
                        c.SetGoalList(i - 1, null);
                        c.CtrlFlags &= ~bPreparingMove;
                        c.PendingMover = null;
                        return next;
                    }
                    uint saved = c.CtrlFlags; UEOctreeActor savedMover = c.PendingMover;
                    c.CtrlFlags &= ~bPreparingMove; c.PendingMover = null;
                    if (0f < FindPathToward(h, p, next, next.Location, null, 0f, false)) bestPath = SetPath(h, c, false);
                    else { c.PendingMover = savedMover; c.CtrlFlags = c.CtrlFlags & ~bPreparingMove | saved & bPreparingMove; }
                }
            }
            else
                for (int i = 0; i < 4; i++)
                {
                    if (c.GoalList(i) == c.RouteGoal) break;
                    if (c.GoalList(i) == null) { c.SetGoalList(i, c.RouteGoal); break; }
                }
            for (int i = 0; i < 4; i++)
            {
                if (SetPathVisited[i] == null) { SetPathVisited[i] = bestPath; break; }
                if (SetPathVisited[i] == bestPath) return bestPath;
            }
            if (bestPath != null && h.IsProbing(bestPath, "SpecialHandling")) bestPath = HandleSpecial(h, c, bestPath);
            return bestPath;
        }

        // Original: Engine.dll ?HandleSpecial@AController@@QAEPAVAActor@@PAV2@@Z [HP3 0x10400f10]
        static UEOctreeActor HandleSpecial(IUEHp3PhysHost h, UEHp3ControllerActor c, UEOctreeActor bestPath)
        {
            if ((c.CtrlFlags & 0x20) == 0 || c.GoalList(3) != null) return bestPath;   // bCanDoSpecial
            var p = (UEHp3PawnActor)c.Pawn;
            UEOctreeActor newGoal = EvActor(c, h.CallEvent(bestPath, "SpecialHandling", EvArg(p)));
            if (newGoal == null || newGoal == bestPath) return bestPath;
            uint saved = c.CtrlFlags; UEOctreeActor savedMover = c.PendingMover;
            c.CtrlFlags &= ~bPreparingMove; c.PendingMover = null;
            if (PawnActorReachable(h, p, newGoal, false, false)) return newGoal;
            if (0f < FindPathToward(h, p, newGoal, newGoal.Location, null, 0f, false)) return SetPath(h, c, false);
            c.PendingMover = savedMover; c.CtrlFlags = c.CtrlFlags & ~bPreparingMove | saved & bPreparingMove;
            return bestPath;
        }
    }
}
