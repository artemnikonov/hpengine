// HP3 static mesh collision with an extent (D-93): UStaticMesh::PointCheck through the collision tree, the box-against-
// triangle separating-axis test and UStaticMesh::GetCollisionBoundingBox, with the Core.dll helpers they call.
// Source: HP3 Engine.dll / Core.dll disassembly (Russian EA release). x87 at PC53 (control word 0x027F, measured in the live game) like UEHp3StaticMeshCollision.cs.
// The original keeps the owner's matrices and the world-space vertices and triangle planes in an FMemCache item
// (FCachedCollisionData [HP3 0x1050fc00]); the matrices are not refreshed on a cache hit while the owner's flag
// 0x100 at +0x70 is set. The port computes them per check: the same values as long as such an owner does not move.
// Judge: tools/hp3/collide_judge.py.
using System;
using HP1.Core;
using Vector3 = HP1.UEScript.UEVector;
using X53 = HP1.Core.X53;

namespace HP1.UEScript
{
    public static partial class UEHp3CoreMath
    {
        static X53 X(float v) => X53.From(v);
        static X53 R(X53 v) => X53.Round53(v);
        static float F(X53 v) => X53.Round53(v).ToFloat();

        // Original: Core.dll ??0FPlane@@QAE@VFVector@@00@Z [HP3 0x10104920]: the normal is SafeNormal of (B - A) x (C - A)
        // with part of the differences still in the register; W is A . SafeNormal of the same cross product made again
        // from the differences as floats.
        public static (Vector3 n, float w) Plane(Vector3 a, Vector3 b, Vector3 c)
        {
            X53 cx = R(X(c.x) - X(a.x)), cy = R(X(c.y) - X(a.y)), cz = R(X(c.z) - X(a.z)), bz = R(X(b.z) - X(a.z));
            float bx = F(X(b.x) - X(a.x)), by = F(X(b.y) - X(a.y));
            Vector3 n = UEOctreeCylinderPrimitive.SafeNormal(new Vector3(F(R(X(by) * cz) - R(bz * cy)), F(R(bz * cx) - R(cz * X(bx))), F(R(cy * X(bx)) - R(X(by) * cx))));
            float cxf = cx.ToFloat(), cyf = cy.ToFloat(), czf = cz.ToFloat(), bzf = bz.ToFloat();
            Vector3 m = UEOctreeCylinderPrimitive.SafeNormal(new Vector3(F(R(X(by) * X(czf)) - R(X(bzf) * X(cyf))),
                F(R(X(bzf) * X(cxf)) - R(X(czf) * X(bx))), F(R(X(cyf) * X(bx)) - R(X(by) * X(cxf)))));
            return (n, F(R(R(X(a.y) * X(m.y)) + R(X(a.z) * X(m.z))) + R(X(a.x) * X(m.x))));
        }

        // Original: Core.dll ?UnsafeNormal@FVector@@QBE?AV1@XZ [HP3 0x101043a0] (x and y use the stored reciprocal, z the register)
        public static Vector3 UnsafeNormal(Vector3 v)
        {
            X53 m = R(R(R(X(v.x) * X(v.x)) + R(X(v.y) * X(v.y))) + R(X(v.z) * X(v.z)));
            X53 inv = X53.Div53(X(1f), R(X53.Sqrt53(X53.From(m.ToDouble()))));
            float invF = inv.ToFloat();
            return new Vector3(F(X(invF) * X(v.x)), F(X(invF) * X(v.y)), F(inv * X(v.z)));
        }

        public static float Determinant(float[] m) => DeterminantX(m).ToFloat();   // as a caller stores it: a float

        // Original: Core.dll ?Determinant@FMatrix@@QBEMXZ [HP3 0x10108790] (the value as it returns: in the register)
        public static X53 DeterminantX(float[] m)
        {
            X53 M(int r, int c) => X(m[r * 4 + c]);
            X53 a = R(R(M(2, 2) * M(3, 3)) - R(M(3, 2) * M(2, 3))), b = R(R(M(3, 3) * M(1, 2)) - R(M(3, 2) * M(1, 3)));
            X53 c = R(R(M(2, 3) * M(1, 2)) - R(M(2, 2) * M(1, 3))), d = R(R(M(3, 3) * M(0, 2)) - R(M(3, 2) * M(0, 3)));
            X53 e = R(R(M(2, 3) * M(0, 2)) - R(M(2, 2) * M(0, 3)));
            X53 f = X(F(R(M(1, 3) * M(0, 2)) - R(M(1, 2) * M(0, 3))));   // fstp dword
            X53 t = R(R(R(R(a * M(1, 1)) - R(b * M(2, 1))) + R(c * M(3, 1))) * M(0, 0));
            t = R(t - R(R(R(R(a * M(0, 1)) - R(d * M(2, 1))) + R(e * M(3, 1))) * M(1, 0)));
            t = R(t + R(R(R(R(b * M(0, 1)) - R(d * M(1, 1))) + R(f * M(3, 1))) * M(2, 0)));
            return R(t - R(R(R(R(c * M(0, 1)) - R(e * M(1, 1))) + R(f * M(2, 1))) * M(3, 0)));
        }

        // Original: Core.dll ?TransformBy@FBox@@QBE?AV1@ABVFMatrix@@@Z [HP3 0x1010cf70]: the eight corners (x outer, z inner)
        public static UEOctreeBox TransformBy(Vector3 min, Vector3 max, float[] m)
        {
            var r = new UEOctreeBox();
            for (int i = 0; i < 2; i++)
                for (int j = 0; j < 2; j++)
                    for (int k = 0; k < 2; k++)
                        r.Add(UEHp3Matrix.Transform(new Vector3(i == 0 ? min.x : max.x, j == 0 ? min.y : max.y, k == 0 ? min.z : max.z), 1f, m));
            return r;
        }

        // Original: Core.dll ?GetExtent@FBox@@QBE?AVFVector@@XZ [HP3 0x10106040]
        public static Vector3 GetExtent(UEOctreeBox b) =>
            new Vector3(F(R(X(b.Max.x) - X(b.Min.x)) * X(0.5f)), F(R(X(b.Max.y) - X(b.Min.y)) * X(0.5f)), F(X(F(X(b.Max.z) - X(b.Min.z))) * X(0.5f)));

        // Original: Core.dll ??YFBox@@QAEAAV0@ABV0@@Z [HP3 0x1010ccc0]: when either box is not valid the other one is copied whole
        public static UEOctreeBox Add(UEOctreeBox a, UEOctreeBox o)
        {
            if (!a.IsValid || !o.IsValid) return o;
            return new UEOctreeBox(new Vector3(Lo(a.Min.x, o.Min.x), Lo(a.Min.y, o.Min.y), Lo(a.Min.z, o.Min.z)),
                new Vector3(Hi(a.Max.x, o.Max.x), Hi(a.Max.y, o.Max.y), Hi(a.Max.z, o.Max.z)));
            static float Lo(float t, float v) => t <= v ? t : v;
            static float Hi(float t, float v) => t >= v ? t : v;
        }
    }

    public sealed partial class UEHp3StaticMeshPrimitive
    {
        // The box the triangle is tested against and the best answer so far (the 0x28-byte block the walks build on
        // their stack): Location +0, Extent +0xc, Normal +0x18, the smallest overlap +0x24.
        struct BoxCheck
        {
            public Vector3 Location, Extent, Normal;
            public float Best;
        }

        // FBoxCollisionCheck [HP3 0x10510860]: Result +0, Owner +4, Mesh +8, Location +0xc, Extent +0x18, local Location
        // +0x24, local extent +0x30, best overlap +0x3c (starts at 100000), the cache item +0x40 / +0x44.
        sealed class BoxContext
        {
            public UEOctreeCheckResult Result;
            public UEOctreeActor Owner;
            public Vector3 Location, Extent, LocalLocation, LocalExtent;
            public float Best = 100000f;
            public float[] LocalToWorld, WorldToLocal;   // the cache item's +8 and +0x48
            public readonly float[] L2W = new float[16], W2L = new float[16];   // their storage
            public float Determinant;                    // +0x88
        }

        // Original: Engine.dll not exported: FUN_10510860 [HP3 0x10510860] (thunk 0x10301cfd, called by UStaticMesh::PointCheck)
        // with the cache item's matrices [HP3 0x1050fb70]
        // c: the context to fill (allocation only: every field is written; its matrices live as long as the check)
        static BoxContext MakeBoxContext(BoxContext c, UEOctreeCheckResult r, UEOctreeActor o, Vector3 location, Vector3 extent)
        {
            c.Result = r; c.Owner = o; c.Location = location; c.Extent = extent; c.Best = 100000f;
            c.LocalToWorld = UEHp3Matrix.LocalToWorld(o, c.L2W); c.WorldToLocal = UEHp3Matrix.WorldToLocal(o, c.W2L);
            c.Determinant = UEHp3CoreMath.Determinant(c.LocalToWorld);
            c.LocalLocation = UEHp3Matrix.Transform(location, 1f, c.WorldToLocal);
            c.LocalExtent = UEHp3CoreMath.GetExtent(UEHp3CoreMath.TransformBy(new Vector3(-extent.x, -extent.y, -extent.z), extent, c.WorldToLocal));
            return c;
        }

        // Original: Engine.dll ?GetCollisionBoundingBox@UStaticMesh@@UBE?AVFBox@@PBVAActor@@@Z [HP3 0x10510360]
        public override UEOctreeBox GetCollisionBoundingBox(UEOctreeActor owner)
        {
            UEOctreeBox box;
            if (owner.bUseCylinderCollision) box = UEOctreeCylinderPrimitive.Instance.GetCollisionBoundingBox(owner);
            else
            {
                box = UEHp3CoreMath.TransformBy(Mesh.BoundingBox.Min, Mesh.BoundingBox.Max, UEHp3Matrix.LocalToWorld(owner, Render.UE2TickScratch.M16()));
                if (CollisionModel != null) box = UEHp3CoreMath.Add(box, CollisionModel.GetCollisionBoundingBox(owner));
            }
            // 0x1051042d: with the owner's flag 0x800 at +0x2ec and a Karma body (AActor vtable +0x148 not null) the body's
            // box is added [HP3 0x105833e0]. Not ported; no shipped map places a Karma actor.
            if (owner.bBlockKarma && owner.HasKarmaBody)
                throw new NotSupportedException("HP3 UStaticMesh::GetCollisionBoundingBox: the Karma body's box [0x105833e0] is not ported");
            return box;
        }

        // Original: Engine.dll not exported: FUN_10510780 [HP3 0x10510780] (thunk 0x10305f24): one separating axis of the
        // point check. The overlap along the plane's normal; the smallest one and its normal are kept.
        static bool PointAxis(Vector3 n, float w, ref BoxCheck c)
        {
            float a0 = MathF.Abs(F(X(c.Extent.x) * X(n.x))), a1 = MathF.Abs(F(X(c.Extent.y) * X(n.y))), a2 = MathF.Abs(F(X(c.Extent.z) * X(n.z)));
            X53 push = R(R(X(a2) + X(a1)) + X(a0));
            X53 dist = R(R(R(R(X(c.Location.y) * X(n.y)) + R(X(c.Location.z) * X(n.z))) + R(X(n.x) * X(c.Location.x))) - X(w));
            X53 d = R(push - dist);
            if ((X53.Fcom(d, X(c.Best)) & 5) == 1) { c.Normal = n; c.Best = d.ToFloat(); }
            return (X53.Fcom(d, X(0f)) & 0x41) == 0;
        }

        delegate bool AxisTest<T>(Vector3 n, float w, ref T check);

        // Original: Engine.dll not exported: FUN_10511290 [HP3 0x10511290] (thunk 0x1030a0ab, point check) and FUN_10511580
        // [HP3 0x10511580] (thunk 0x10308cce, sweep), the same body before the axis test: the plane through `p` whose
        // normal is `a` x `e` (the box axis and the triangle's edge), turned towards `t`.
        static Vector3 EdgeAxisNormal(Vector3 p, Vector3 e, Vector3 t, Vector3 a, out float w)
        {
            Vector3 n = UEHp3CoreMath.UnsafeNormal(new Vector3(F(R(X(a.y) * X(e.z)) - R(X(a.z) * X(e.y))), F(R(X(a.z) * X(e.x)) - R(X(a.x) * X(e.z))),
                F(R(X(a.x) * X(e.y)) - R(X(a.y) * X(e.x)))));
            X53 dot = R(R(R(X(n.z) * X(t.z)) + R(X(n.y) * X(t.y))) + R(X(n.x) * X(t.x)));
            if ((X53.Fcom(dot, X(0f)) & 5) == 1) n = new Vector3(F(X(n.x) * X(-1f)), F(X(n.y) * X(-1f)), F(X(n.z) * X(-1f)));
            w = F(R(R(X(p.z) * X(n.z)) + R(X(p.y) * X(n.y))) + R(X(p.x) * X(n.x)));
            return n;
        }

        Vector3 World(BoxContext c, int vertex) => UEHp3Matrix.Transform(Mesh.Vertices[vertex].Position, 1f, c.LocalToWorld);

        // The triangle's plane as the cache item holds it (+4 of its 0x18-byte triangle entry) and its corners in world
        // space, turned over when the owner's matrix mirrors [HP3 0x10512f72..0x10513782].
        void WorldTriangle(BoxContext c, FStaticMeshCollisionTriangle tri, out Vector3 n, out float w, out Vector3 v0, out Vector3 v1, out Vector3 v2)
        {
            v0 = World(c, tri.Word00); v1 = World(c, tri.Word02); v2 = World(c, tri.Word04);
            (n, w) = UEHp3CoreMath.Plane(v2, v1, v0);
            if (c.Determinant < 0f)
            {
                n = new Vector3(-n.x, -n.y, -n.z); w = -w;   // Core ?Flip@FPlane@@QBE?AV1@XZ [HP3 0x10104a60]
                (v0, v2) = (v2, v0);
            }
        }

        // Original: Engine.dll not exported: FUN_10512f40 [HP3 0x10512f40] (thunk 0x10307ab3, called by the point walk)
        // and FUN_10513e70 [HP3 0x10513e70] (thunk 0x10306c85, called by the sweep walk), the same body around their axis
        // test: the three axes of the box through the triangle's bounds ([HP3 0x105110e0] / [HP3 0x105113d0]), the
        // triangle's plane and its opposite, then each edge against each box axis.
        bool TriangleAxes<T>(BoxContext c, FStaticMeshCollisionTriangle tri, ref T k, AxisTest<T> axis)
        {
            WorldTriangle(c, tri, out Vector3 n, out float w, out Vector3 v0, out Vector3 v1, out Vector3 v2);
            var box = new UEOctreeBox();
            box.Add(v0); box.Add(v1); box.Add(v2);
            if (!axis(new Vector3(-1f, 0f, 0f), -box.Min.x, ref k) || !axis(new Vector3(1f, 0f, 0f), box.Max.x, ref k)
                || !axis(new Vector3(0f, -1f, 0f), -box.Min.y, ref k) || !axis(new Vector3(0f, 1f, 0f), box.Max.y, ref k)
                || !axis(new Vector3(0f, 0f, -1f), -box.Min.z, ref k) || !axis(new Vector3(0f, 0f, 1f), box.Max.z, ref k)) return false;
            if (!axis(n, w, ref k) || !axis(new Vector3(-n.x, -n.y, -n.z), -w, ref k)) return false;
            for (int i = 0; i < 3; i++)
            {
                Vector3 p = i == 0 ? v0 : i == 1 ? v1 : v2, q = i == 0 ? v1 : i == 1 ? v2 : v0;
                var e = new Vector3(F(X(q.x) - X(p.x)), F(X(q.y) - X(p.y)), F(X(q.z) - X(p.z)));
                var t = new Vector3(F(R(X(n.y) * X(e.z)) - R(X(n.z) * X(e.y))), F(R(X(n.z) * X(e.x)) - R(X(n.x) * X(e.z))), F(R(X(n.x) * X(e.y)) - R(X(n.y) * X(e.x))));
                if ((e.y != 0f || e.z != 0f) && !axis(EdgeAxisNormal(p, e, t, new Vector3(1f, 0f, 0f), out float wx), wx, ref k)) return false;
                if ((e.x != 0f || e.z != 0f) && !axis(EdgeAxisNormal(p, e, t, new Vector3(0f, 1f, 0f), out float wy), wy, ref k)) return false;
                if ((e.x != 0f || e.y != 0f) && !axis(EdgeAxisNormal(p, e, t, new Vector3(0f, 0f, 1f), out float wz), wz, ref k)) return false;
            }
            return true;
        }

        object TriangleMaterial(UEOctreeActor owner, FStaticMeshCollisionTriangle tri) => owner.GetSkin(tri.Index08) ?? Materials[tri.Index08] ?? DefaultMaterial;

        // The node's box grown by the local extent [HP3 0x10514def..0x10514eb1]; the last component is not rounded before the sum.
        void NodeBox(FStaticMeshCollisionNode node, Vector3 e, out Vector3 min, out Vector3 max)
        {
            float B(int k, float scale) => F(X53.From((int)node.Box[k]) * X(scale));
            min = new Vector3(F(X(B(0, Mesh.Float12C)) - X(e.x)), F(X(B(1, Mesh.Float130)) - X(e.y)), F(X(B(2, Mesh.Float134)) - X(e.z)));
            max = new Vector3(F(X(B(3, Mesh.Float12C)) + X(e.x)), F(X(B(4, Mesh.Float130)) + X(e.y)), F(R(X53.From((int)node.Box[5]) * X(Mesh.Float134)) + X(e.z)));
        }

        // Original: Engine.dll not exported: FUN_10514da0 [HP3 0x10514da0] (thunk 0x10302207, called by UStaticMesh::PointCheck
        // with node 0): the tree walk of the point check. Every triangle the box can reach is tested; the one with the
        // smallest overlap stays in the result.
        bool PointWalk(BoxContext c, int index)
        {
            bool found = false;
            while (index != NoNode)
            {
                FStaticMeshCollisionNode node = Mesh.CollisionNodes[index];
                FStaticMeshCollisionTriangle tri = Mesh.CollisionTriangles[node.Word00];
                NodeBox(node, c.LocalExtent, out Vector3 min, out Vector3 max);
                Vector3 l = c.LocalLocation;
                if (!(l.x >= min.x) || !(l.x <= max.x) || !(l.y >= min.y) || !(l.y <= max.y) || !(l.z >= min.z) || !(l.z <= max.z)) return found;

                // 0x10514f21: the triangle's plane in mesh space, not normalised; only its Z stays in the register.
                Vector3 v0 = Mesh.Vertices[tri.Word00].Position, v1 = Mesh.Vertices[tri.Word02].Position, v2 = Mesh.Vertices[tri.Word04].Position;
                X53 ax = R(X(v0.x) - X(v2.x)), ay = R(X(v0.y) - X(v2.y)), az = R(X(v0.z) - X(v2.z)), bz = R(X(v1.z) - X(v2.z));
                float bx = F(X(v1.x) - X(v2.x)), by = F(X(v1.y) - X(v2.y));
                float nx = F(R(X(by) * az) - R(bz * ay)), ny = F(R(bz * ax) - R(az * X(bx)));
                X53 nz = R(R(ay * X(bx)) - R(X(by) * ax));
                float dist = F(R(R(R(nz * X(l.z)) + R(X(ny) * X(l.y))) + R(X(nx) * X(l.x)))
                    - R(R(R(X(ny) * X(v0.y)) + R(nz * X(v0.z))) + R(X(nx) * X(v0.x))));
                float a0 = MathF.Abs(F(X(nx) * X(c.LocalExtent.x))), a1 = MathF.Abs(F(X(ny) * X(c.LocalExtent.y))), a2 = MathF.Abs(F(nz * X(c.LocalExtent.z)));
                X53 reach = R(R(X(a2) + X(a1)) + X(a0));
                if ((X53.Fcom(-reach, X(dist)) & 1) == 0) { index = node.Word04; continue; }
                if ((X53.Fcom(X(dist), reach) & 1) == 0) { index = node.Word06; continue; }
                bool front = dist > 0f;
                if (PointWalk(c, front ? node.Word06 : node.Word04) || PointWalk(c, node.Word02)) found = true;

                var k = new BoxCheck { Location = c.Location, Extent = c.Extent, Normal = c.Result.Normal, Best = c.Best };
                if (TriangleAxes(c, tri, ref k, PointAxis))
                {
                    // 0x1051516c: pushed out along the normal by the overlap; the Z product is rounded before the sum.
                    c.Result.Location = new Vector3(F(R(X(k.Normal.x) * X(k.Best)) + X(c.Location.x)), F(R(X(k.Normal.y) * X(k.Best)) + X(c.Location.y)),
                        F(X(F(X(k.Normal.z) * X(k.Best))) + X(c.Location.z)));
                    c.Result.Normal = k.Normal;
                    c.Result.Item = node.Word00;
                    c.Result.Material = TriangleMaterial(c.Owner, tri);
                    c.Best = k.Best;
                    found = true;
                }
                index = front ? node.Word04 : node.Word06;
            }
            return found;
        }
    }
}
