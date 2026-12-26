// HP3 static mesh collision (D-93): UStaticMesh::LineCheck with a non-zero extent - the swept box against the
// collision tree. Source: HP3 Engine.dll disassembly (Russian EA release); x87 at PC53 (control word 0x027F, measured in the live game). The box-against-triangle test
// is the point check's (UEHp3StaticMeshBoxCollision.cs) with the swept axis test in place of the static one.
// Judge: tools/hp3/collide_judge.py.
using System.Collections.Generic;
using HP1.Core;
using Vector3 = HP1.UEScript.UEVector;
using X53 = HP1.Core.X53;

namespace HP1.UEScript
{
    public sealed partial class UEHp3StaticMeshPrimitive
    {
        // The 0x3c-byte block [HP3 0x1050fe80] builds: Start +0, End +0xc, Extent +0x18, Normal +0x24, the time the box
        // enters the triangle +0x30 (starts at -1), the time it leaves +0x34 (starts at the result's Time), entered +0x38.
        struct SweepCheck
        {
            public Vector3 Start, End, Extent, Normal;
            public float Enter, Exit;
            public bool Hit;
        }

        // FBoxLineCheck [HP3 0x10510df0]: the point context plus Start +0x48, End +0x54, local Start +0x60, local End +0x6c,
        // Dir +0x78, 1 / Dir +0x84. The cache item's query counter (+0x94) marks a triangle as tested in this check.
        sealed class SweepContext
        {
            public BoxContext Box;
            public Vector3 Start, End, LocalStart, LocalEnd, LocalDir, OneOverDir;
            public readonly HashSet<int> Tested = new();
        }

        // Original: Engine.dll not exported: FUN_10510df0 [HP3 0x10510df0] (thunk 0x10303af8, called by UStaticMesh::LineCheck)
        // c: the context to fill (allocation only: every field is written, the tested set emptied)
        static SweepContext MakeSweepContext(SweepContext c, UEOctreeCheckResult r, UEOctreeActor o, Vector3 start, Vector3 end, Vector3 extent)
        {
            c.Box = MakeBoxContext(c.Box ?? new BoxContext(), r, o, start, extent); c.Start = start; c.End = end;
            c.Tested.Clear();
            c.LocalStart = c.Box.LocalLocation;
            c.LocalEnd = UEHp3Matrix.Transform(end, 1f, c.Box.WorldToLocal);
            c.LocalDir = new Vector3(F(X(c.LocalEnd.x) - X(c.LocalStart.x)), F(X(c.LocalEnd.y) - X(c.LocalStart.y)), F(X(c.LocalEnd.z) - X(c.LocalStart.z)));
            c.OneOverDir = new Vector3(X53.Div53(X(1f), X(c.LocalDir.x)).ToFloat(), X53.Div53(X(1f), X(c.LocalDir.y)).ToFloat(),
                X53.Div53(X(1f), X(c.LocalDir.z)).ToFloat());
            return c;
        }

        // Original: Engine.dll not exported: FUN_10510c60 [HP3 0x10510c60] (thunk 0x1030c540): one separating axis of the
        // sweep. The interval of times in which the box overlaps the triangle along the axis narrows [Enter, Exit].
        static bool SweepAxis(Vector3 n, float w, ref SweepCheck c)
        {
            const float eps = 1e-5f;   // [HP3 0x106799c8], and -1e-5 [HP3 0x1067bb50]
            float a0 = System.MathF.Abs(F(X(n.x) * X(c.Extent.x))), a1 = System.MathF.Abs(F(X(c.Extent.y) * X(n.y))), a2 = System.MathF.Abs(F(X(c.Extent.z) * X(n.z)));
            X53 push = R(R(X(a2) + X(a1)) + X(a0));
            X53 ds = R(R(R(R(X(c.Start.y) * X(n.y)) + R(X(c.Start.z) * X(n.z))) + R(X(n.x) * X(c.Start.x))) - X(w));
            X53 de = R(R(R(R(X(c.End.y) * X(n.y)) + R(X(c.End.z) * X(n.z))) + R(X(n.x) * X(c.End.x))) - X(w));
            X53 deF = X(de.ToFloat());   // fst dword: the end distance is used again as a float
            X53 diff = R(ds - de);
            if ((X53.Fcom(diff, X(eps)) & 0x41) == 0)
            {
                X53 t = X53.Div53(R(push - ds), R(deF - ds));
                if ((X53.Fcom(t, X(c.Enter)) & 0x41) == 0) { c.Enter = t.ToFloat(); c.Normal = n; c.Hit = true; }
            }
            else if ((X53.Fcom(diff, X(-eps)) & 5) == 1)
            {
                X53 t = X53.Div53(R(push - ds), R(deF - ds));
                if ((X53.Fcom(t, X(c.Exit)) & 5) == 1) c.Exit = t.ToFloat();
            }
            else if ((X53.Fcom(ds, push) & 0x41) == 0 && (X53.Fcom(deF, push) & 0x41) == 0) return false;
            if ((X53.Fcom(X(c.Enter), X(c.Exit)) & 5) != 1) return false;
            return (X53.Fcom(X(c.Exit), X(0f)) & 0x41) == 0;
        }

        // The distance from the triangle's plane (mesh space) of the place the result's Time puts the box at
        // [HP3 0x1051578f, 0x10515998]; the X product stays in the register.
        static X53 HitDistance(SweepContext c, Vector3 n, float w)
        {
            float t = c.Box.Result.Time;
            X53 px = R(R(X(t) * X(c.LocalDir.x)) + X(c.LocalStart.x)), py = R(X(F(X(t) * X(c.LocalDir.y))) + X(c.LocalStart.y)),
                pz = R(X(F(X(t) * X(c.LocalDir.z))) + X(c.LocalStart.z));
            return R(R(R(R(py * X(n.y)) + R(pz * X(n.z))) + R(px * X(n.x))) - X(w));
        }

        // Original: Engine.dll not exported: FUN_10515400 [HP3 0x10515400] (thunk 0x1030c5e5, called by UStaticMesh::LineCheck
        // with node 0): the tree walk of the swept box. The side the start is on goes first; the far side is skipped when
        // the hit found so far lies beyond the reach of the node's plane.
        bool SweepWalk(SweepContext c, int index)
        {
            bool found = false;
            BoxContext b = c.Box;
            while (index != NoNode)
            {
                FStaticMeshCollisionNode node = Mesh.CollisionNodes[index];
                FStaticMeshCollisionTriangle tri = Mesh.CollisionTriangles[node.Word00];
                NodeBox(node, b.LocalExtent, out Vector3 min, out Vector3 max);
                if (!LineBox(min, max, c.LocalStart, c.LocalDir, c.OneOverDir)) return found;

                // 0x1051553d: the triangle's plane in mesh space, normalised.
                Vector3 v0 = Mesh.Vertices[tri.Word00].Position, v1 = Mesh.Vertices[tri.Word02].Position, v2 = Mesh.Vertices[tri.Word04].Position;
                X53 ax = R(X(v0.x) - X(v2.x)), ay = R(X(v0.y) - X(v2.y)), az = R(X(v0.z) - X(v2.z)), bz = R(X(v1.z) - X(v2.z));
                float bx = F(X(v1.x) - X(v2.x)), by = F(X(v1.y) - X(v2.y));
                Vector3 n = UEOctreeCylinderPrimitive.SafeNormal(new Vector3(F(R(X(by) * az) - R(bz * ay)), F(R(bz * ax) - R(az * X(bx))), F(R(ay * X(bx)) - R(X(by) * ax))));
                float w = F(R(R(X(v0.y) * X(n.y)) + R(X(v0.z) * X(n.z))) + R(X(v0.x) * X(n.x)));
                float Dist(Vector3 p) => F(R(R(R(X(n.y) * X(p.y)) + R(X(n.z) * X(p.z))) + R(X(n.x) * X(p.x))) - X(w));
                float ds = Dist(c.LocalStart), de = Dist(c.LocalEnd);
                float a0 = System.MathF.Abs(F(X(n.x) * X(b.LocalExtent.x))), a1 = System.MathF.Abs(F(X(n.y) * X(b.LocalExtent.y))), a2 = System.MathF.Abs(F(X(n.z) * X(b.LocalExtent.z)));
                float reach = F(R(X(a2) + X(a1)) + X(a0)), back = -reach;
                if (ds <= back && de <= back) { index = node.Word04; continue; }
                if (ds >= reach && de >= reach) { index = node.Word06; continue; }
                bool startInFront = ds >= de;
                if (SweepWalk(c, startInFront ? node.Word06 : node.Word04))
                {
                    found = true;
                    X53 at = HitDistance(c, n, w);
                    if (startInFront ? (X53.Fcom(at, X(reach)) & 0x41) == 0 : (X53.Fcom(at, X(back)) & 5) == 1) return true;
                }
                if (SweepWalk(c, node.Word02)) found = true;

                // 0x1051582f: a triangle is tested once per check.
                if (c.Tested.Add(node.Word00))
                {
                    var k = new SweepCheck { Start = c.Start, End = c.End, Extent = b.Extent, Enter = -1f, Exit = b.Result.Time };
                    if (TriangleAxes(b, tri, ref k, SweepAxis) && k.Hit)
                    {
                        b.Result.Normal = k.Normal;
                        b.Result.Time = k.Enter;
                        b.Result.Item = node.Word00;
                        b.Result.Material = TriangleMaterial(b.Owner, tri);
                        found = true;
                    }
                }
                if (found)
                {
                    // 0x10515998: is the far side still within reach of the start or of the hit.
                    X53 at = HitDistance(c, n, w);
                    bool go = startInFront
                        ? ds <= reach || (X53.Fcom(at, X(reach)) & 0x41) is 0x01 or 0x40
                        : ds >= back || (X53.Fcom(at, X(back)) & 1) == 0;
                    if (!go) return true;
                }
                index = startInFront ? node.Word04 : node.Word06;
            }
            return found;
        }
    }
}
