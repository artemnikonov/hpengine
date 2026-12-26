// HP3 brush collision (D-93): UModel as a collision primitive - what a brush actor (ABrush::GetPrimitive: AVolume and
// its subclasses) is checked through. Source: HP3 Engine.dll / Core.dll disassembly (Russian EA release); x87 at PC53 (control word 0x027F, measured in the live game).
// Ported: PointCheck with a zero extent (is a point inside the brush - what AVolume::Encompasses asks) and
// GetCollisionBoundingBox; LineCheck; PointCheck with an extent (the box against the convex leaves). Judge: tools/hp3/collide_judge.py (MPOINT, MBOX, MLINE lines).
using System;
using HP1.Core;
using Vector3 = HP1.UEScript.UEVector;
using X53 = HP1.Core.X53;

namespace HP1.UEScript
{
    public static partial class UEHp3CoreMath
    {
        // Original: Core.dll ?TransposeAdjoint@FMatrix@@QBE?AV1@XZ [HP3 0x10108b80]
        // into (allocation only, NOT ORIGINAL): the array the result is written to, every element (not m); null: a new one.
        public static float[] TransposeAdjoint(float[] m, float[] into = null)
        {
            float D(int a, int b, int c, int d) => F(R(X(m[a]) * X(m[b])) - R(X(m[c]) * X(m[d])));
            return UEHp3Matrix.Set(into,
                D(5, 10, 9, 6), D(8, 6, 4, 10), D(9, 4, 8, 5), 0f,
                D(9, 2, 1, 10), D(0, 10, 8, 2), D(8, 1, 9, 0), 0f,
                D(1, 6, 2, 5), D(4, 2, 0, 6), D(5, 0, 4, 1), 0f,
                0f, 0f, 0f, 1f);
        }

        // Original: Core.dll ?TransformByUsingAdjointT@FPlane@@QBE?AV1@ABVFMatrix@@0@Z [HP3 0x10109100]: the normal goes
        // through the transpose adjoint and is turned over when the matrix mirrors; W is the moved point on the plane
        // against the new normal.
        public static FPlane TransformByUsingAdjointT(FPlane p, float[] m, float[] ta) => TransformByUsingAdjointT(p, m, ta, Mirrors(m));

        // Whether m's determinant is below zero (the turn-over test of TransformByUsingAdjointT): a pure function of m, so
        // a walk that moves many planes by one matrix asks it once.
        public static bool Mirrors(float[] m) => (X53.Fcom(DeterminantX(m), X(0f)) & 5) == 1;

        public static FPlane TransformByUsingAdjointT(FPlane p, float[] m, float[] ta, bool mirrors)
        {
            Vector3 n = UEOctreeCylinderPrimitive.SafeNormal(UEHp3Matrix.Transform(new Vector3(p.X, p.Y, p.Z), 0f, ta));
            if (mirrors) n = new Vector3(-n.x, -n.y, -n.z);
            Vector3 q = UEHp3Matrix.Transform(new Vector3(F(X(p.W) * X(p.X)), F(X(p.W) * X(p.Y)), F(X(p.W) * X(p.Z))), 1f, m);
            return new FPlane { X = n.x, Y = n.y, Z = n.z, W = F(R(R(X(q.z) * X(n.z)) + R(X(q.y) * X(n.y))) + R(X(q.x) * X(n.x))) };
        }
    }

    public sealed class UEHp3ModelPrimitive : UEOctreePrimitive
    {
        public UE2Model Model;

        static X53 X(float v) => X53.From(v);
        static X53 R(X53 v) => X53.Round53(v);

        // Original: Engine.dll ?GetEncroachExtent@UModel@@UAE?AVFVector@@PAVAActor@@@Z [HP3 0x1053ee40]
        public override Vector3 GetEncroachExtent(UEOctreeActor owner) => BoxEncroachExtent(owner);
        // Original: Engine.dll ?GetEncroachCenter@UModel@@UAE?AVFVector@@PAVAActor@@@Z [HP3 0x1053ee80]
        public override Vector3 GetEncroachCenter(UEOctreeActor owner) => BoxEncroachCenter(owner);

        // Node planes moved by an owner's matrix, kept while the matrix (bit for bit) stays the same: the move
        // (TransformByUsingAdjointT) is a pure function of the plane and the matrix (ta and mirrors are m's), and a brush
        // that does not move asks the same moves on every check.
        float[] _movedM;
        FPlane[] _moved;
        bool[] _movedHave;
        FPlane MovedPlane(int node, float[] m, float[] ta, bool mirrors)
        {
            if (_movedM is null || !System.MemoryExtensions.SequenceEqual(System.Runtime.InteropServices.MemoryMarshal.Cast<float, int>(_movedM),
                    System.Runtime.InteropServices.MemoryMarshal.Cast<float, int>(m)))
            {
                if (_movedM is null) _movedM = (float[])m.Clone(); else Array.Copy(m, _movedM, 16);   // its own array: no new one per owner
                _moved ??= new FPlane[Model.Nodes.Length];
                if (_movedHave is null) _movedHave = new bool[Model.Nodes.Length]; else Array.Clear(_movedHave);
            }
            if (!_movedHave[node]) { _moved[node] = UEHp3CoreMath.TransformByUsingAdjointT(Model.Nodes[node].Plane, m, ta, mirrors); _movedHave[node] = true; }
            return _moved[node];
        }

        // Original: Engine.dll ?PointCheck@UModel@@UAEHAAUFCheckResult@@PAVAActor@@VFVector@@2K@Z [HP3 0x10541960]
        // The walk goes down the BSP by the side of each node's plane (moved by the owner's matrix) the point is on; the
        // point is outside when the last node that takes part in CSG (has vertices, flags 0x21 clear) had it in front.
        public override bool PointCheck(UEOctreeCheckResult r, UEOctreeActor o, Vector3 location, Vector3 extent, uint extraNodeFlags)
        {
            r.Normal = default;
            r.Location = location;
            r.Primitive = this;
            r.Actor = o;
            r.Time = 0f;
            bool outside = Model.RootOutside != 0;
            if (Model.Nodes.Length == 0) return !outside;
            if (extent.x != 0f || extent.y != 0f || extent.z != 0f)   // Core ??9FVector [HP3 import 0x109651ec]
            {
                // 0x10541a11: ExtraNodeFlags goes through a float (fild, ftol) on its way to the context [0x1053f530];
                // exact below 2^24, and only the low byte is read.
                var c = LeafCheck.Begin(ref t_point, r, o, extent, extraNodeFlags); c.Loc = location; c.Best = 100000f;
                return !PointBoxWalk(c, 0, 0, outside);
            }
            float[] m = o != null ? UEHp3Matrix.LocalToWorld(o, Render.UE2TickScratch.M16()) : Identity;
            float[] ta = UEHp3CoreMath.TransposeAdjoint(m, Render.UE2TickScratch.M16());
            bool mirrors = UEHp3CoreMath.Mirrors(m);
            int node = 0, last, front;
            do
            {
                last = node;
                FBspNode n = Model.Nodes[node];
                FPlane p = MovedPlane(node, m, ta, mirrors);
                X53 d = R(R(R(R(X(location.y) * X(p.Y)) + R(X(location.z) * X(p.Z))) + R(X(location.x) * X(p.X))) - X(p.W));
                front = (X53.Fcom(d, X(0f)) & 0x41) == 0 ? 1 : 0;
                bool csg = n.NumVertices > 0 && (n.NodeFlags & 0x21) == 0;
                outside = front == 1 ? outside || csg : outside && !csg;
                node = front == 1 ? n.iFront : n.iBack;
            } while (node != -1);
            r.Item = front + 2 * last;
            return !outside;
        }

        static float F(X53 v) => X53.Round53(v).ToFloat();
        static bool Gt(X53 a, X53 b) => (X53.Fcom(a, b) & 0x41) == 0;   // fcom; test ah, 0x41; jne = not greater
        static bool Lt(X53 a, X53 b) => (X53.Fcom(a, b) & 5) == 1;      // fcom; test ah, 5; jp = not less
        static readonly float[] Identity = { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1 };

        // [HP3 Engine 0x10955364]: UModel::LineCheck clears it, the zero-extent walk sets it at the first leaf that is outside.
        static bool _lineSawOutside;

        // A node takes part in CSG: it has vertices and none of the masked flags. The two forms differ in bit 0x10 of
        // ExtraNodeFlags: the both-sides tests drop it (and al, -0x11), the split tests keep it.
        static bool Csg(in FBspNode n, uint mask) => n.NumVertices > 0 && ((byte)mask & n.NodeFlags) == 0;

        // Original: Engine.dll ?PointRegion@UModel@@QBE?AUFPointRegion@@PAVAZoneInfo@@VFVector@@@Z [HP3 0x105404e0]
        // The leaf and zone number of a point; Zone 0 with Leaf -1 for a model without nodes. The zone ACTOR is
        // Zones[ZoneNumber].ZoneActor, or the caller's Zone argument when that is NULL (0x1054062a): the caller's part.
        // No owner matrix here (the level's own model). The side test is `test ah, 1`: a NaN distance goes to the back.
        public static (int Leaf, byte ZoneNumber) PointRegion(UE2Model model, Vector3 location)
        {
            if (model.Nodes.Length == 0) return (-1, 0);
            bool outside = model.RootOutside != 0;
            int node = 0, last, front;
            do
            {
                last = node;
                FBspNode n = model.Nodes[node];
                X53 d = R(R(R(R(X(location.y) * X(n.Plane.Y)) + R(X(location.z) * X(n.Plane.Z))) + R(X(location.x) * X(n.Plane.X))) - X(n.Plane.W));
                front = (X53.Fcom(d, X(0f)) & X53.C0) == 0 ? 1 : 0;
                bool csg = Csg(n, 0x21);
                outside = front == 1 ? outside || csg : outside && !csg;
                node = front == 1 ? n.iFront : n.iBack;
            } while (node != -1);
            FBspNode l = model.Nodes[last];
            return (front == 1 ? l.iLeaf1 : l.iLeaf0, model.NumZones == 0 ? (byte)0 : front == 1 ? l.iZone1 : l.iZone0);
        }

        // Original: Engine.dll ?FastLineCheck@UModel@@QAEEVFVector@@0@Z [HP3 0x1053f7a0]
        // No nodes: RootOutside (+0x10c). Else the walk FastLine from node 0 with V1 = End, V2 = Start, Outside = RootOutside.
        // Nonzero: the line is clear.
        public static bool FastLineCheck(UE2Model model, Vector3 end, Vector3 start)
            => model.Nodes.Length == 0 ? (model.RootOutside & 0xff) != 0 : FastLine(model, 0, end, start, model.RootOutside & 0xff) != 0;

        // Original: Engine.dll not exported: FUN_1053ef60 [HP3 0x1053ef60] (FastLineCheck's walk; its callers: FastLineCheck
        // [0x1053f811] and itself [0x1053f076]). Per node: the plane distances of V2 and V1 ((Z + Y) + X products, W subtracted,
        // stored to float), the side by the float's sign bit. Sides differ: the crossing point V2 + (V1 - V2) * D2 / (D2 - D1)
        // (the ratio stays in the register), V1's child walked with (point, V1) and Outside from V1's side — its 0 is the
        // answer — then V1 = the point. Outside takes the far side on a CSG node (NodeFlags bit 0 clear), else stays; the walk
        // goes on to V2's child; at -1 the answer is Outside.
        static int FastLine(UE2Model model, int iNode, Vector3 v1, Vector3 v2, int outside)
        {
            static int Side(float d) => BitConverter.SingleToInt32Bits(d) >= 0 ? 1 : 0;
            while (iNode != -1)
            {
                FBspNode n = model.Nodes[iNode];
                float Dist(Vector3 v) => R(R(R(R(X(v.z) * X(n.Plane.Z)) + R(X(v.y) * X(n.Plane.Y))) + R(X(v.x) * X(n.Plane.X))) - X(n.Plane.W)).ToFloat();
                float d2 = Dist(v2), d1 = Dist(v1);
                int f2 = Side(d2), f1 = Side(d1), notCsg = n.NodeFlags & 1;
                if (f1 != f2)
                {
                    X53 t = X53.Div53(X(d2), R(X(d2) - X(d1)));
                    float M(float a, float b) => R(R(R(X(a) - X(b)) * t) + X(b)).ToFloat();
                    var mid = new Vector3(M(v1.x, v2.x), M(v1.y, v2.y), M(v1.z, v2.z));
                    if (FastLine(model, f1 == 1 ? n.iFront : n.iBack, mid, v1, ((f1 ^ outside) & notCsg) ^ f1) == 0) return 0;
                    v1 = mid;
                }
                outside = ((f2 ^ outside) & notCsg) ^ f2;
                iNode = f2 == 1 ? n.iFront : n.iBack;
            }
            return outside;
        }

        // Original: Engine.dll ?LineCheck@UModel@@UAEHAAUFCheckResult@@PAVAActor@@VFVector@@22KK@Z [HP3 0x10542d60]
        // Zero extent only: the walk [0x1053f8c0], the Time pull-back by 0.5 units, the hit node for the material
        // [0x10540260] (TraceFlags 0x1000), the normal through the owner's transpose adjoint, turned against the line.
        // With an extent: the context [0x1053ff30], the walk over the convex leaves [0x10541d00], Time pulled back by
        // 0.1 units (at most by 4 / length), no hit node and no material.
        public override bool LineCheck(UEOctreeCheckResult r, UEOctreeActor o, Vector3 end, Vector3 start, Vector3 extent, uint extraNodeFlags, uint traceFlags)
        {
            if (Model.Nodes.Length == 0) return Model.RootOutside == 0;
            if (extent.x != 0f || extent.y != 0f || extent.z != 0f)   // Core ??8FVector [HP3 import 0x10965600]
            {
                r.Time = 2f;
                var c = LeafCheck.Begin(ref t_line, r, o, extent, extraNodeFlags); c.End = end; c.Start = start;
                var dir = new Vector3(F(X(end.x) - X(start.x)), F(X(end.y) - X(start.y)), F(X(end.z) - X(start.z)));
                float len = F(X53.Sqrt53(R(R(R(X(dir.x) * X(dir.x)) + R(X(dir.y) * X(dir.y))) + R(X(dir.z) * X(dir.z)))));
                LineBoxWalk(c, 0, 0, Model.RootOutside != 0);
                if (!c.Hit) return false;
                X53 inv = X53.Div53(X(1f), X(len)), tenth = R(inv * X(0.1f));
                float four = F(X(4f) * inv);
                X53 pull = Lt(X(0.1f), tenth) ? tenth : Lt(X(0.1f), X(four)) ? X(0.1f) : X(four);
                X53 tt = R(X(r.Time) - pull);
                float tm = r.Time = Lt(tt, X(0f)) ? 0f : Lt(tt, X(1f)) ? F(tt) : 1f;
                X53 ez = R(X(end.z) - X(start.z)), ey = R(X(end.y) - X(start.y));
                float ex = F(X(end.x) - X(start.x)), oz = F(ez * X(tm)), oy = F(ey * X(tm)), ox = F(X(ex) * X(tm));
                r.Location = new Vector3(F(X(ox) + X(start.x)), F(X(start.y) + X(oy)), F(X(start.z) + X(oz)));
                return tm != 1f;
            }
            _lineSawOutside = false;
            float[] m = o != null ? UEHp3Matrix.LocalToWorld(o, Render.UE2TickScratch.M16()) : null;
            if (LineWalk(r, m, 0, 0, end, start, Model.RootOutside != 0, extraNodeFlags)) return false;
            X53 dzr = R(X(end.z) - X(start.z)), dyr = R(X(end.y) - X(start.y));
            float dx = F(X(end.x) - X(start.x)), dy = F(dyr), dz = F(dzr);
            X53 num = R(R(R(R(X(r.Location.x) - X(start.x)) * X(dx)) + R(R(X(r.Location.y) - X(start.y)) * dyr)) + R(R(X(r.Location.z) - X(start.z)) * dzr));
            X53 den = R(R(R(X(dx) * X(dx)) + R(dyr * dyr)) + R(dzr * dzr));
            float time = X53.Div53(num, den).ToFloat();
            // Core ?Size@FVector [HP3 0x10104190]: fsqrt of ((x*x + y*y) + z*z), stored as a float by the caller
            float size = F(X53.Sqrt53(R(R(R(X(dx) * X(dx)) + R(X(dy) * X(dy))) + R(X(dz) * X(dz)))));
            X53 t = R(X(time) - X53.Div53(X(0.5f), X(size)));
            r.Time = time = Lt(t, X(0f)) ? 0f : Lt(t, X(1f)) ? F(t) : 1f;
            r.Location = new Vector3(F(X(F(X(dx) * X(time))) + X(start.x)), F(X(start.y) + X(F(X(dy) * X(time)))), F(X(start.z) + X(F(X(dz) * X(time)))));
            r.Actor = o;
            if ((traceFlags & 0x1000) != 0)
            {
                r.Item = HitNode(r.Item, r.Location);
                r.Material = r.Item == -1 ? null : Model.Surfs[Model.Nodes[r.Item].iSurf].Material;
            }
            if (o != null)
            {
                r.Normal = UEHp3Matrix.Transform(r.Normal, 0f, UEHp3CoreMath.TransposeAdjoint(m, Render.UE2TickScratch.M16()));
                if (o.DrawScale != 1f || o.DrawScale3D.x != 1f || o.DrawScale3D.y != 1f || o.DrawScale3D.z != 1f)
                    r.Normal = UEOctreeCylinderPrimitive.Normalize(r.Normal);
            }
            Vector3 n = r.Normal;
            if (Lt(R(R(R(X(-dy) * X(n.y)) + R(X(-dz) * X(n.z))) + R(X(-dx) * X(n.x))), X(0f))) r.Normal = new Vector3(-n.x, -n.y, -n.z);
            return true;
        }

        // The context of the two extent checks (0x6d4 bytes on the callers' stack): the base part
        // [not exported: FUN_1053f150, HP3 0x1053f150, thunk 0x1030301c; called by the line context's constructor
        // 0x1053ff30 and the point one's 0x1053f530] plus the line's or the point's own members.
        // One context per thread and kind, reset by Begin to a new one's values (the checks do not nest).
        [ThreadStatic] static LeafCheck t_line, t_point;
        // A level travel, on the thread that ran the level (UEHp3Travel.LoadMap): the last check's result and owner (Begin
        // writes both before any read) kept an actor of the level left, and its level, until a check of that kind came.
        internal static void LevelGone()
        {
            if (t_line is { } l) { l.R = null; l.Owner = null; l.M = l.TA = null; }
            if (t_point is { } p) { p.R = null; p.Owner = null; p.M = p.TA = null; }
        }
        sealed class LeafCheck
        {
            public UEOctreeCheckResult R;                   // +0x00
            public UEOctreeActor Owner;                     // +0x08
            public float[] M, TA;                           // +0x0c LocalToWorld or identity, +0x90 its transpose adjoint
            readonly float[] _m = new float[16], _ta = new float[16];   // their storage (allocation only)
            public bool Mirrors;                            // UEHp3CoreMath.Mirrors(M), asked once per check
            public Vector3 Extent;                          // +0x4c
            public uint Flags;                              // +0x58 ExtraNodeFlags
            public int Count, Hull;                         // +0x5c planes of the leaf, +0x5d0 where its list starts in LeafHulls
            public Vector3 Normal;                          // +0x60
            public readonly float[] Box = new float[6];     // +0x6c the leaf's box
            public float T0, T1;                            // +0x88, +0x8c
            public readonly FPlane[] Planes = new FPlane[64];   // +0xd0
            public readonly int[] Signs = new int[64];      // +0x4d0
            public Vector3 End, Start;                      // line: +0x5d4, +0x5e0
            public bool Hit;                                // line: +0x5fc
            public Vector3 Loc; public float Best;          // point: +0x5d4, +0x5e0
            public static LeafCheck Begin(ref LeafCheck slot, UEOctreeCheckResult r, UEOctreeActor o, Vector3 extent, uint flags)
            {
                var c = slot ??= new LeafCheck();
                c.R = r; c.Owner = o; c.Extent = extent; c.Flags = flags;
                c.M = o != null ? UEHp3Matrix.LocalToWorld(o, c._m) : Identity;
                c.TA = UEHp3CoreMath.TransposeAdjoint(c.M, c._ta);
                c.Mirrors = o != null && UEHp3CoreMath.Mirrors(c.M);   // read only with an owner
                c.Count = c.Hull = 0; c.Normal = default; c.T0 = c.T1 = 0f; c.End = c.Start = c.Loc = default; c.Hit = false; c.Best = 0f;
                Array.Clear(c.Box); Array.Clear(c.Planes); Array.Clear(c.Signs);
                return c;
            }
        }

        static FPlane Pl(float x, float y, float z, float w) => new FPlane { X = x, Y = y, Z = z, W = w };

        // Original: Engine.dll not exported: FUN_1053f2d0 [HP3 0x1053f2d0] (thunk 0x103050f1; called by both leaf walks):
        // the leaf's planes from LeafHulls at the node's iCollisionBound - node indices up to -1 (at most 64), bit
        // 0x40000000 = the plane turned over - each moved by the owner's matrix, with the signs of its normal; then the
        // leaf's box, six floats after the -1.
        void SetupHull(LeafCheck c, in FBspNode node)
        {
            c.Hull = node.iCollisionBound;
            c.Count = 0;
            while (Model.LeafHulls[c.Hull + c.Count] != -1 && c.Count < 64)
            {
                int idx = Model.LeafHulls[c.Hull + c.Count];
                FPlane p = c.Owner != null ? MovedPlane(idx & ~0x40000000, c.M, c.TA, c.Mirrors) : Model.Nodes[idx & ~0x40000000].Plane;
                if ((idx & 0x40000000) != 0) p = Pl(-p.X, -p.Y, -p.Z, -p.W);   // Core ?Flip@FPlane [HP3 0x10104a60]
                c.Planes[c.Count] = p;
                c.Signs[c.Count] = (Lt(X(p.X), X(0f)) ? 1 : Gt(X(p.X), X(0f)) ? 2 : 0) | (Lt(X(p.Y), X(0f)) ? 4 : Gt(X(p.Y), X(0f)) ? 8 : 0)
                    | (Lt(X(p.Z), X(0f)) ? 0x10 : Gt(X(p.Z), X(0f)) ? 0x20 : 0);
                c.Count++;
            }
            for (int k = 0; k < 6; k++) c.Box[k] = BitConverter.Int32BitsToSingle(Model.LeafHulls[c.Hull + c.Count + 1 + k]);
        }

        // The six planes of the leaf's box, 0.1 out - except +X and +Y, which the original moves 0.1 in (fsub where the
        // others add). Moved by the owner's matrix like the hull planes.
        // point: each plane against the point walk's PointPlane (item -1), else the line walk's ClipLine
        bool BoxPlanes(LeafCheck c, bool point)
        {
            X53 tenth = X53.From(0.1);   // [HP3 0x10675058], a double
            for (int k = 0; k < 6; k++)
            {
                FPlane p = k switch
                {
                    0 => Pl(0f, 0f, -1f, F(tenth - X(c.Box[2]))),
                    1 => Pl(0f, 0f, 1f, F(X(c.Box[5]) + tenth)),
                    2 => Pl(-1f, 0f, 0f, F(tenth - X(c.Box[0]))),
                    3 => Pl(1f, 0f, 0f, F(X(c.Box[3]) - tenth)),
                    4 => Pl(0f, -1f, 0f, F(tenth - X(c.Box[1]))),
                    _ => Pl(0f, 1f, 0f, F(X(c.Box[4]) - tenth)),
                };
                if (!Clip(c, c.Owner != null ? UEHp3CoreMath.TransformByUsingAdjointT(p, c.M, c.TA, c.Mirrors) : p, point)) return false;
            }
            return true;
        }
        bool Clip(LeafCheck c, FPlane p, bool point) => point ? PointPlane(c, p, -1) : ClipLine(c, p);

        static X53 Dot(Vector3 a, Vector3 b, int i, int j, int k)
        {
            X53 T(int q) => q == 0 ? R(X(a.x) * X(b.x)) : q == 1 ? R(X(a.y) * X(b.y)) : R(X(a.z) * X(b.z));
            return R(R(T(i) + T(j)) + T(k));
        }

        // Original: Engine.dll not exported: FUN_10540860 [HP3 0x10540860] (thunk 0x10304994; called by both leaf walks):
        // the line two planes meet in - a point on it and its direction; both zero when the planes are parallel.
        static void PlanesLine(FPlane a, FPlane b, out Vector3 point, out Vector3 dir)
        {
            var c = new Vector3(F(R(X(a.Y) * X(b.Z)) - R(X(a.Z) * X(b.Y))), F(R(X(a.Z) * X(b.X)) - R(X(b.Z) * X(a.X))), F(R(X(a.X) * X(b.Y)) - R(X(a.Y) * X(b.X))));
            X53 sq = R(R(R(X(c.x) * X(c.x)) + R(X(c.y) * X(c.y))) + R(X(c.z) * X(c.z)));   // Core ?SizeSquared@FVector [HP3 0x101041c0]
            if (Lt(sq, X(1.0000001e-06f))) { point = dir = default; return; }                // [HP3 0x1067b828]
            X53 z1 = R(R(X(a.Y) * X(c.x)) - R(X(c.y) * X(a.X))), y1 = R(R(X(a.X) * X(c.z)) - R(X(c.x) * X(a.Z)));
            float x1 = F(R(X(c.y) * X(a.Z)) - R(X(a.Y) * X(c.z)));
            float az = F(z1 * X(b.W)), ay = F(y1 * X(b.W)), ax = F(X(x1) * X(b.W));
            X53 z2 = R(R(X(c.y) * X(b.X)) - R(X(c.x) * X(b.Y))), y2 = R(R(X(c.x) * X(b.Z)) - R(X(b.X) * X(c.z)));
            float x2 = F(R(X(c.z) * X(b.Y)) - R(X(c.y) * X(b.Z)));
            float bz = F(z2 * X(a.W)), by = F(y2 * X(a.W)), bx = F(X(x2) * X(a.W));
            float sx = F(X(bx) + X(ax)), sy = F(X(by) + X(ay)), sz = F(X(bz) + X(az));
            X53 inv = X53.Div53(X(1f), X(F(sq)));   // Core ??KFVector@@QBE?AV0@M@Z [HP3 0x10103eb0]: x and y by the stored reciprocal
            float invF = F(inv);
            point = new Vector3(F(X(invF) * X(sx)), F(X(invF) * X(sy)), F(inv * X(sz)));
            dir = UEOctreeCylinderPrimitive.Normalize(c);
        }

        // The bevel planes of both leaf walks (line 0x105423af, point 0x10541076): for two planes of the leaf whose
        // normals have opposite signs along an axis, the plane through their common line that holds the axis. The two
        // bodies sum the turn test and W in different orders.
        bool Bevels(LeafCheck c, bool point)
        {
            static X53 Z(float v) => R(X(v) * X(0f));
            for (int i = 0; i < c.Count; i++)
                for (int j = 0; j < i; j++)
                {
                    int or = c.Signs[i] | c.Signs[j];
                    FPlane a = c.Planes[i], b = c.Planes[j];
                    for (int axis = 0; axis < 3; axis++)
                    {
                        if ((or >> 2 * axis & 3) != 3) continue;
                        X53 ux, uy, uz, vx, vz, t; float vy;
                        if (axis == 0)
                        {
                            ux = R(Z(a.Z) - Z(a.Y)); t = Z(a.X); uy = R(t - X(a.Z)); uz = R(X(a.Y) - t);
                            vx = R(Z(b.Z) - Z(b.Y)); t = Z(b.X); vy = F(t - X(b.Z)); vz = R(X(b.Y) - t);
                        }
                        else if (axis == 1)
                        {
                            t = Z(a.Y); ux = R(X(a.Z) - t); uy = R(Z(a.X) - Z(a.Z)); uz = R(t - X(a.X));
                            t = Z(b.Y); vx = R(X(b.Z) - t); vy = F(Z(b.X) - Z(b.Z)); vz = R(t - X(b.X));
                        }
                        else
                        {
                            t = Z(a.Z); ux = R(t - X(a.Y)); uy = R(X(a.X) - t); uz = R(Z(a.Y) - Z(a.X));
                            t = Z(b.Z); vx = R(t - X(b.Y)); vy = F(X(b.X) - t); vz = R(Z(b.Y) - Z(b.X));
                        }
                        if (!Gt(R(R(R(vz * uz) + R(X(vy) * uy)) + R(vx * ux)), X(0.001f))) continue;
                        PlanesLine(a, b, out Vector3 on, out Vector3 d);
                        Vector3 n;
                        if (axis == 0) n = new Vector3(F(Z(d.z) - Z(d.y)), F(Z(d.x) - X(d.z)), F(X(d.y) - Z(d.x)));
                        else if (axis == 1) { t = Z(d.y); n = new Vector3(F(X(d.z) - t), F(Z(d.x) - Z(d.z)), F(t - X(d.x))); }
                        else { t = Z(d.z); n = new Vector3(F(t - X(d.y)), F(X(d.x) - t), F(Z(d.y) - Z(d.x))); }
                        n = UEHp3CoreMath.UnsafeNormal(n);
                        var an = new Vector3(a.X, a.Y, a.Z);
                        X53 turn = point ? (axis == 2 ? Dot(n, an, 2, 0, 1) : Dot(n, an, 0, 2, 1)) : axis == 2 ? Dot(n, an, 1, 2, 0) : Dot(n, an, 0, 1, 2);
                        if (Lt(turn, X(0f))) n = new Vector3(-n.x, -n.y, -n.z);
                        float w = F(!point && axis == 2 ? Dot(n, on, 2, 0, 1) : Dot(n, on, 1, 2, 0));
                        if (!Clip(c, Pl(n.x, n.y, n.z, w), point)) return false;
                    }
                }
            return true;
        }

        static float PushOut(Vector3 e, FPlane p, out float ax, out float ay) { ax = MathF.Abs(F(X(p.X) * X(e.x))); ay = MathF.Abs(F(X(e.y) * X(p.Y))); return MathF.Abs(F(X(e.z) * X(p.Z))); }

        // Original: Engine.dll not exported: FUN_10540050 [HP3 0x10540050] (thunk 0x1030bff5; called by the line leaf walk):
        // the swept box against one plane of the leaf - the entry time T0 (with the plane's normal) or the exit time T1.
        // False when the box stays in front of the plane or the interval is empty.
        static bool ClipLine(LeafCheck c, FPlane p)
        {
            float az = PushOut(c.Extent, p, out float ax, out float ay);
            float push = F(R(X(az) + X(ay)) + X(ax));
            float D(Vector3 v) => F(R(R(R(X(v.y) * X(p.Y)) + R(X(v.z) * X(p.Z))) + R(X(p.X) * X(v.x))) - X(p.W));
            float d1 = D(c.Start), d2 = D(c.End);
            X53 num = R(X(d1) - X(push));
            if (Gt(X(d1), X(d2)) && (X53.Fcom(num, X(-push)) & 1) == 0 && Lt(num, X(0f))) num = X(0f);
            float diff = F(X(d1) - X(d2));
            X53 t = X53.Div53(num, X(diff));
            if (Lt(X(diff), X(-1e-5f))) { if (Lt(t, X(c.T1))) c.T1 = F(t); }                     // [HP3 0x1067bb50]
            else if (Gt(X(diff), X(1e-5f))) { if (Gt(t, X(c.T0))) { c.T0 = F(t); c.Normal = new Vector3(p.X, p.Y, p.Z); } }   // [HP3 0x106799c8]
            else if (Gt(X(d1), X(push)) && Gt(X(d2), X(push))) return false;
            return Lt(X(c.T0), X(c.T1));
        }

        // Original: Engine.dll not exported: FUN_10541d00 [HP3 0x10541d00] (thunk 0x10307414; called by UModel::LineCheck
        // at 0x10543256 and by itself): the swept box down the BSP - each side its box can reach (extent x 1.1), the
        // start's side first - and, where the walk ends inside, against the convex leaf of the last node.
        void LineBoxWalk(LeafCheck c, int parent, int node, bool outside)
        {
            while (node != -1)
            {
                FBspNode n = Model.Nodes[node];
                FPlane p = c.Owner != null ? MovedPlane(node, c.M, c.TA, c.Mirrors) : n.Plane;
                X53 d1 = R(R(R(R(X(p.Y) * X(c.Start.y)) + R(X(p.Z) * X(c.Start.z))) + R(X(p.X) * X(c.Start.x))) - X(p.W));
                X53 d2 = R(R(R(R(X(p.X) * X(c.End.x)) + R(X(p.Y) * X(c.End.y))) + R(X(p.Z) * X(c.End.z))) - X(p.W));
                float ax = MathF.Abs(F(R(X(c.Extent.x) * X(1.1f)) * X(p.X))), ay = MathF.Abs(F(X(p.Y) * R(X(c.Extent.y) * X(1.1f)))), az = MathF.Abs(F(X(p.Z) * R(X(c.Extent.z) * X(1.1f))));
                X53 push = R(R(X(az) + X(ay)) + X(ax));
                static bool Le(X53 a, X53 b) { int k = X53.Fcom(a, b) & 0x41; return k == 1 || k == 0x40; }
                bool back = Le(d1, push) || Le(d2, push);
                bool front = (X53.Fcom(d1, -push) & 1) == 0 || (X53.Fcom(d2, -push) & 1) == 0;
                bool frontFirst = (X53.Fcom(d1, d2) & 1) == 0;
                bool csg = Csg(n, 0x21);
                if (frontFirst ? front : back) LineBoxWalk(c, node, frontFirst ? n.iFront : n.iBack, frontFirst ? outside || csg : outside && !csg);
                if (!(frontFirst ? back : front)) return;
                parent = node;
                outside = frontFirst ? outside && !csg : outside || csg;
                node = frontFirst ? n.iBack : n.iFront;
            }
            if (outside) return;
            FBspNode leaf = Model.Nodes[parent];
            if (leaf.iCollisionBound == -1) return;
            SetupHull(c, leaf);
            c.T0 = -1f;
            c.T1 = c.R.Time;
            c.Normal = default;
            for (int i = 0; i < c.Count; i++) if (!ClipLine(c, c.Planes[i])) return;
            if (!BoxPlanes(c, false) || !Bevels(c, false)) return;
            if (Gt(X(c.T0), X(-1f)) && Lt(X(c.T0), X(c.T1)) && Gt(X(c.T1), X(0f)))
            {
                c.R.Time = c.T0;
                c.R.Normal = c.Normal;
                c.R.Actor = c.Owner;
                c.R.Primitive = this;
                c.Hit = true;
            }
        }

        // Original: Engine.dll not exported: FUN_1053f5c0 [HP3 0x1053f5c0] (thunk 0x10308f26; called by the point leaf walk):
        // is the box behind the plane (moved out by its reach). The nearest plane the centre is in front of gives the
        // result: the centre pushed out along it by 1.02 of the depth.
        bool PointPlane(LeafCheck c, FPlane p, int item)
        {
            float az = PushOut(c.Extent, p, out float ax, out float ay);
            X53 push = R(R(X(az) + X(ay)) + X(ax));
            X53 dist = R(R(R(R(X(c.Loc.y) * X(p.Y)) + R(X(c.Loc.z) * X(p.Z))) + R(X(p.X) * X(c.Loc.x))) - X(p.W));
            if (Gt(dist, X(0f)) && Lt(dist, X(c.Best)))
            {
                if (!Lt(dist, push)) return false;
                c.Best = F(dist);
                X53 px = R(X(p.X) * X(1.02f)), py = R(X(p.Y) * X(1.02f));   // [HP3 0x10668fac]
                float pz = F(X(p.Z) * X(1.02f)), delta = F(push - dist), ox = F(px * X(delta));
                X53 oy = R(X(delta) * py), oz = R(X(pz) * X(delta));
                c.R.Location = new Vector3(F(X(ox) + X(c.Loc.x)), F(oy + X(c.Loc.y)), F(oz + X(c.Loc.z)));
                c.R.Normal = new Vector3(p.X, p.Y, p.Z);
                c.R.Actor = c.Owner;
                c.R.Primitive = this;
                c.R.Item = item;
                c.R.Time = 0f;
            }
            return Lt(dist, push);
        }

        // Original: Engine.dll not exported: FUN_10540ad0 [HP3 0x10540ad0] (thunk 0x10302315; called by UModel::PointCheck
        // at 0x10541a75 and by itself): the box down the BSP. Returns false when a convex leaf holds it.
        bool PointBoxWalk(LeafCheck c, int parent, int node, bool outside)
        {
            bool clear = true;
            while (node != -1)
            {
                FBspNode n = Model.Nodes[node];
                FPlane p = c.Owner != null ? MovedPlane(node, c.M, c.TA, c.Mirrors) : n.Plane;
                float ax = MathF.Abs(F(X(p.X) * R(X(c.Extent.x) * X(1.1f)))), ay = MathF.Abs(F(X(p.Y) * R(X(c.Extent.y) * X(1.1f)))), az = MathF.Abs(F(X(p.Z) * R(X(c.Extent.z) * X(1.1f))));
                float push = F(R(X(az) + X(ay)) + X(ax));
                float dist = F(R(R(R(X(p.Z) * X(c.Loc.z)) + R(X(p.Y) * X(c.Loc.y))) + R(X(p.X) * X(c.Loc.x))) - X(p.W));
                bool csg = Csg(n, c.Flags | 0x21);
                if (Lt(X(-push), X(dist)) && !PointBoxWalk(c, node, n.iFront, outside || csg)) clear = false;
                parent = node;
                node = n.iBack;
                outside = outside && !csg;
                if (Gt(X(dist), X(push))) return clear;
            }
            if (outside) return clear;
            FBspNode leaf = Model.Nodes[parent];
            if (leaf.iCollisionBound == -1) return clear;
            SetupHull(c, leaf);
            for (int i = 0; i < c.Count; i++) if (!PointPlane(c, c.Planes[i], Model.LeafHulls[c.Hull + i] & ~0x40000000)) return clear;
            if (!BoxPlanes(c, true) || !Bevels(c, true)) return clear;
            return false;
        }

        // Original: Engine.dll not exported: FUN_1053f8c0 [HP3 0x1053f8c0] (thunk 0x1030335a; called by UModel::LineCheck
        // at 0x10542e43 / 0x10542e91 and by itself). Returns true when the line stays outside (no hit). `start` is the end
        // of the piece the walk is on, `end` the other one; a split walks the start's side first.
        bool LineWalk(UEOctreeCheckResult r, float[] m, int hit, int node, Vector3 end, Vector3 start, bool outside, uint flags)
        {
            float[] ta = m != null ? UEHp3CoreMath.TransposeAdjoint(m, Render.UE2TickScratch.M16()) : Identity;
            bool mirrors = m != null && UEHp3CoreMath.Mirrors(m);
            while (node != -1)
            {
                FBspNode n = Model.Nodes[node];
                float d1; X53 d2;
                if (m != null)
                {
                    FPlane p = MovedPlane(node, m, ta, mirrors);
                    d1 = F(R(R(R(X(start.y) * X(p.Y)) + R(X(start.z) * X(p.Z))) + R(X(start.x) * X(p.X))) - X(p.W));
                    d2 = R(R(R(R(X(end.y) * X(p.Y)) + R(X(end.z) * X(p.Z))) + R(X(end.x) * X(p.X))) - X(p.W));
                }
                else
                {
                    FPlane p = n.Plane;
                    d1 = F(R(R(R(X(start.x) * X(p.X)) + R(X(start.y) * X(p.Y))) + R(X(start.z) * X(p.Z))) - X(p.W));
                    d2 = R(R(R(R(X(end.x) * X(p.X)) + R(X(end.y) * X(p.Y))) + R(X(end.z) * X(p.Z))) - X(p.W));
                }
                if (Gt(X(d1), X(-0.001f)) && Gt(d2, X(-0.001f)))
                {
                    outside |= Csg(n, flags & ~0x10u | 0x21);
                    node = n.iFront;
                    continue;
                }
                if (Lt(X(d1), X(0.001f)) && Lt(d2, X(0.001f)))
                {
                    outside &= !Csg(n, flags & ~0x10u | 0x21);
                    node = n.iBack;
                    continue;
                }
                X53 az = R(X(start.z) - X(end.z)), ay = R(X(start.y) - X(end.y));
                float ax = F(X(start.x) - X(end.x));
                float t = X53.Div53(X(d1), R(d2 - X(d1))).ToFloat();
                float oz = F(az * X(t)), oy = F(ay * X(t)), ox = F(X(ax) * X(t));
                var mid = new Vector3(F(X(ox) + X(start.x)), F(X(start.y) + X(oy)), F(X(start.z) + X(oz)));
                bool front = Gt(X(d1), X(0f)), csg = Csg(n, flags | 0x21);
                if (!LineWalk(r, m, hit, front ? n.iFront : n.iBack, mid, start, front ? outside || csg : outside && !csg, flags)) return false;
                outside = front ? outside && !csg : outside || csg;
                hit = node;
                node = front ? n.iBack : n.iFront;
                start = mid;
            }
            if (outside) { _lineSawOutside = true; return true; }
            if (!_lineSawOutside && (flags & 0x10) != 0) return true;
            r.Location = start;
            FPlane h = Model.Nodes[hit].Plane;
            r.Normal = new Vector3(h.X, h.Y, h.Z);
            r.Primitive = this;
            r.Item = hit;
            return false;
        }

        // Original: Engine.dll not exported: FUN_10540260 [HP3 0x10540260] (thunk 0x103064e7; called by UModel::LineCheck
        // at 0x10542fcd): the node of the coplanar chain (iPlane) whose polygon holds the point - every edge's
        // (surface normal x edge) side has one sign, zero taken as either; -1 when none.
        int HitNode(int node, Vector3 loc)
        {
            for (; node != -1; node = Model.Nodes[node].iPlane)
            {
                FBspNode n = Model.Nodes[node];
                if (n.NumVertices == 0) return node;   // the original reads the vertex before the pool here and never uses it
                FPlane sn = Model.Surfs[n.iSurf].Plane;
                Vector3 prev = Model.Points[Model.Verts[n.iVertPool + n.NumVertices - 1].pVertex];
                X53 was = X(0f);
                int i = 0;
                for (; i < n.NumVertices; i++)
                {
                    Vector3 v = Model.Points[Model.Verts[n.iVertPool + i].pVertex];
                    X53 sx = R(X(v.x) - X(prev.x)), sy = R(X(v.y) - X(prev.y)), sz = R(X(v.z) - X(prev.z));
                    float cx = F(R(X(sn.Y) * sz) - R(X(sn.Z) * sy)), cy = F(R(X(sn.Z) * sx) - R(sz * X(sn.X)));
                    X53 cz = R(R(sy * X(sn.X)) - R(X(sn.Y) * sx));
                    X53 a = R(R(R(X(v.z) * cz) + R(X(v.y) * X(cy))) + R(X(v.x) * X(cx)));
                    X53 b = R(R(R(cz * X(loc.z)) + R(X(loc.y) * X(cy))) + R(X(loc.x) * X(cx)));
                    X53 d = R(b - a);
                    if (Lt(d, X(0f)) ? Gt(was, X(0f)) : Gt(d, X(0f)) && Lt(was, X(0f))) break;
                    prev = v;
                    was = X(F(d));
                }
                if (i == n.NumVertices) return node;
            }
            return -1;
        }

        // Original: Engine.dll ?GetCollisionBoundingBox@UModel@@UBE?AVFBox@@PBVAActor@@@Z [HP3 0x1053ed00]
        public override UEOctreeBox GetCollisionBoundingBox(UEOctreeActor o)
        {
            FBox b = Model.BoundingBox;
            return o != null ? UEHp3CoreMath.TransformBy(b.Min, b.Max, UEHp3Matrix.LocalToWorld(o, Render.UE2TickScratch.M16())) : new UEOctreeBox { Min = b.Min, Max = b.Max, IsValid = b.IsValid != 0 };
        }
    }
}
