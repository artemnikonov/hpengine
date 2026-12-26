// HP3 static mesh collision (D-93): the actor matrices and UStaticMesh::LineCheck with its zero-extent path through the
// mesh's collision tree. Source: HP3 Engine.dll / Core.dll disassembly (Russian EA release). x87 at PC53 (control word 0x027F, measured in the live game) like the octree
// (UEHp3CollisionOctree.cs): a value in a register keeps a 53-bit mantissa (control word 0x027F, measured in the live game) until an fst/fstp dword rounds it to float.
// PointCheck's tree walk, the non-zero-extent line check and GetCollisionBoundingBox: UEHp3StaticMeshBoxCollision.cs.
// Judge: tools/hp3/collide_judge.py (the real bodies under unicorn over shipped meshes and placements).
using System;
using HP1.Core;
using Vector3 = HP1.UEScript.UEVector;
using X53 = HP1.Core.X53;

namespace HP1.UEScript
{
    // FMatrix as the original holds it: M[row * 4 + column], a point is a row vector (x, y, z, w) * M.
    public static class UEHp3Matrix
    {
        static X53 X(float v) => X53.From(v);
        static X53 R(X53 v) => X53.Round53(v);
        static float F(X53 v) => X53.Round53(v).ToFloat();
        static float[] Tab => BrushCoords.SinTabHp3;   // GMath's table, [HP3 Core GMath + 0x8c]

        // Original: Core.dll ??DFMatrix@@QBE?AV0@V0@@Z [HP3 0x10107e80] (the first row adds its products in another
        // order than the other three)
        // into (here and below; allocation only, NOT ORIGINAL): the array the result is written to, every element (not one of
        // the operands); null: a new one. A caller whose result does not outlive the tick passes UE2TickScratch.M16().
        public static float[] Mul(float[] t, float[] o, float[] into = null)
        {
            var r = into ?? new float[16];
            for (int c = 0; c < 4; c++)
            {
                r[c] = F(R(R(R(X(o[4 + c]) * X(t[1])) + R(X(o[c]) * X(t[0]))) + R(X(o[12 + c]) * X(t[3]))) + R(X(o[8 + c]) * X(t[2])));
                for (int k = 4; k < 16; k += 4)
                    r[k + c] = F(R(R(R(X(o[12 + c]) * X(t[k + 3])) + R(X(o[8 + c]) * X(t[k + 2]))) + R(X(o[c]) * X(t[k]))) + R(X(o[4 + c]) * X(t[k + 1])));
            }
            return r;
        }

        // `new float[] { m0 .. m15 }` written into `into` (null: a new array)
        internal static float[] Set(float[] into, float m0, float m1, float m2, float m3, float m4, float m5, float m6, float m7,
            float m8, float m9, float m10, float m11, float m12, float m13, float m14, float m15)
        {
            var r = into ?? new float[16];
            r[0] = m0; r[1] = m1; r[2] = m2; r[3] = m3; r[4] = m4; r[5] = m5; r[6] = m6; r[7] = m7;
            r[8] = m8; r[9] = m9; r[10] = m10; r[11] = m11; r[12] = m12; r[13] = m13; r[14] = m14; r[15] = m15;
            return r;
        }

        // (v, w) * M, the three first columns; inlined in the collision bodies (e.g. [HP3 0x1051003d]).
        public static Vector3 Transform(Vector3 v, float w, float[] m)
        {
            float C(int c) => F(R(R(R(X(v.x) * X(m[c])) + R(X(v.y) * X(m[4 + c]))) + R(X(v.z) * X(m[8 + c]))) + R(X(w) * X(m[12 + c])));
            return new Vector3(C(0), C(1), C(2));
        }

        // Original: Engine.dll ?LocalToWorld@AActor@@UBE?AVFMatrix@@XZ [HP3 0x10321510] (export thunk 0x10306c80)
        public static float[] LocalToWorld(UEOctreeActor a, float[] into = null) => LocalToWorld(a.Location, a.Rotation, a.DrawScale, a.DrawScale3D, a.PrePivot, into);
        // The same body over the five actor fields it reads (an actor object's own values: no view of the actor is made)
        public static float[] LocalToWorld(Vector3 location, UERotator rotation, float drawScale, Vector3 drawScale3D, Vector3 prePivot, float[] into = null)
        {
            float[] tab = Tab;
            float SR = tab[(rotation.Roll >> 2) & 0x3fff], SP = tab[(rotation.Pitch >> 2) & 0x3fff], SY = tab[(rotation.Yaw >> 2) & 0x3fff];
            float CR = tab[((rotation.Roll + 0x4000) >> 2) & 0x3fff], CP = tab[((rotation.Pitch + 0x4000) >> 2) & 0x3fff], CY = tab[((rotation.Yaw + 0x4000) >> 2) & 0x3fff];
            float sx = F(X(drawScale3D.x) * X(drawScale)), sy = F(X(drawScale3D.y) * X(drawScale)), sz = F(X(drawScale3D.z) * X(drawScale));
            var m = into;
            if (m is null) m = new float[16]; else { m[3] = 0; m[7] = 0; m[11] = 0; }
            m[0] = F(R(X(sx) * X(CY)) * X(CP));
            m[1] = F(R(X(sx) * X(CP)) * X(SY));
            m[2] = F(X(sx) * X(SP));
            float crsy = F(X(CR) * X(SY));
            m[4] = F(R(R(R(X(CY) * X(SP)) * X(SR)) - X(crsy)) * X(sy));
            float cycr = F(X(CY) * X(CR));
            m[5] = F(R(R(R(X(SY) * X(SP)) * X(SR)) + X(cycr)) * X(sy));
            m[6] = F(-R(R(X(sy) * X(CP)) * X(SR)));
            m[8] = F(-R(R(R(X(cycr) * X(SP)) + R(X(SY) * X(SR))) * X(sz)));
            m[9] = F(R(R(X(CY) * X(SR)) - R(X(crsy) * X(SP))) * X(sz));
            m[10] = F(R(X(sz) * X(CP)) * X(CR));
            // 0x103216ee: the scaled PrePivot; its Y stays in the register for the next product.
            float px = F(X(sx) * X(prePivot.x)), pz = F(X(sz) * X(prePivot.z));
            X53 pyReg = R(X(sy) * X(prePivot.y));
            float py = pyReg.ToFloat();
            float q = F(R(pyReg * X(CR)) + R(X(pz) * X(SR)));
            m[12] = F(R(R(R(X(location.x) - R(R(X(px) * X(CY)) * X(CP))) + R(R(R(X(pz) * X(CY)) * X(CR)) * X(SP)))
                        - R(R(R(X(py) * X(CY)) * X(SP)) * X(SR))) + R(X(q) * X(SY)));
            m[13] = F(X(location.y) - R(R(R(R(R(X(px) * X(CP)) * X(SY)) + R(X(q) * X(CY))) - R(R(R(X(pz) * X(CR)) * X(SY)) * X(SP)))
                        + R(R(R(X(py) * X(SY)) * X(SP)) * X(SR))));
            m[14] = F(X(location.z) - R(R(R(R(X(pz) * X(CP)) * X(CR)) + R(X(px) * X(SP))) - R(R(X(py) * X(CP)) * X(SR))));
            m[15] = 1f;
            return m;
        }

        // Original: Engine.dll not exported: FUN_1031a600 [HP3 0x1031a600] (thunk 0x103081f7, called by
        // AActor::WorldToLocal with the actor's Rotation): yaw * pitch * roll of the negated angles.
        internal static float[] InverseRotation(UERotator rot, float[] into = null)
        {
            float[] tab = Tab;
            float C(int a) => tab[((0x4000 - a) >> 2) & 0x3fff];
            float S(int a) => tab[(unchecked(-a) >> 2) & 0x3fff];
            float c = C(rot.Roll), s = S(rot.Roll);
            var roll = Set(HP1.UEScript.Render.UE2TickScratch.M16(), 1, 0, 0, 0, 0, c, -s, 0, 0, s, c, 0, 0, 0, 0, 1);
            c = C(rot.Pitch); s = S(rot.Pitch);
            var pitch = Set(HP1.UEScript.Render.UE2TickScratch.M16(), c, 0, s, 0, 0, 1, 0, 0, -s, 0, c, 0, 0, 0, 0, 1);
            c = C(rot.Yaw); s = S(rot.Yaw);
            var yaw = Set(HP1.UEScript.Render.UE2TickScratch.M16(), c, s, 0, 0, -s, c, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1);
            return Mul(Mul(yaw, pitch, HP1.UEScript.Render.UE2TickScratch.M16()), roll, into);
        }

        // Original: Engine.dll ?WorldToLocal@AActor@@UBE?AVFMatrix@@XZ [HP3 0x103482b0] (export thunk 0x1030c7e3):
        // Translate(-Location) * InverseRotation * Scale((1 / DrawScale3D) / DrawScale) * Translate(PrePivot).
        public static float[] WorldToLocal(UEOctreeActor a, float[] into = null)
        {
            var pre = Set(HP1.UEScript.Render.UE2TickScratch.M16(), 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, a.PrePivot.x, a.PrePivot.y, a.PrePivot.z, 1);
            float ix = X53.Div53(X(1f), X(a.DrawScale3D.x)).ToFloat(), iy = X53.Div53(X(1f), X(a.DrawScale3D.y)).ToFloat(),
                  iz = X53.Div53(X(1f), X(a.DrawScale3D.z)).ToFloat();
            // Original: Core.dll ??KFVector@@QBE?AV0@M@Z [HP3 0x10103eb0]: X and Y use the stored reciprocal, Z the register.
            X53 inv = X53.Div53(X(1f), X(a.DrawScale));
            float invF = inv.ToFloat();
            var scale = Set(HP1.UEScript.Render.UE2TickScratch.M16(), F(X(invF) * X(ix)), 0, 0, 0, 0, F(X(invF) * X(iy)), 0, 0, 0, 0, F(inv * X(iz)), 0, 0, 0, 0, 1);
            var loc = Set(HP1.UEScript.Render.UE2TickScratch.M16(), 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, -a.Location.x, -a.Location.y, -a.Location.z, 1);
            return Mul(Mul(Mul(loc, InverseRotation(a.Rotation, HP1.UEScript.Render.UE2TickScratch.M16()), HP1.UEScript.Render.UE2TickScratch.M16()), scale, HP1.UEScript.Render.UE2TickScratch.M16()), pre, into);
        }
    }

    // UStaticMesh as a collision primitive. The mesh's native data is the proven reader's (UE2StaticMesh); what the
    // object's tags and references hold is given by the level wiring.
    public sealed partial class UEHp3StaticMeshPrimitive : UEOctreePrimitive
    {
        public UE2StaticMesh Mesh;
        public object[] Materials;                 // +0x108, element.Material (StaticMeshMaterial, 0xc bytes)
        public UEOctreePrimitive CollisionModel;   // +0x138 (the UModel of the simplified collision), may be null
        public bool UseSimpleLineCollision, UseSimpleBoxCollision;   // +0x140, +0x144
        // UMaterial's default object, field +0x30: the material of a triangle with no skin and no mesh material
        // [HP3 0x1051256e]. Set by the wiring.
        public static object DefaultMaterial;

        static X53 X(float v) => X53.From(v);
        static X53 R(X53 v) => X53.Round53(v);
        static float F(X53 v) => X53.Round53(v).ToFloat();
        const int NoNode = 0xffff;

        // The context [HP3 0x1050ff40] builds for the zero-extent check (0x94 bytes): Result +0, Owner +4, Mesh +8,
        // Start +0xc, End +0x18, LocalStart +0x24, LocalEnd +0x30, LocalDir +0x3c, OneOverDir +0x48, WorldToLocal +0x54.
        sealed class LineContext
        {
            public UEOctreeCheckResult Result;
            public UEOctreeActor Owner;
            public Vector3 LocalStart, LocalEnd, LocalDir, OneOverDir;
        }
        // NOT ORIGINAL, allocation only: the contexts of the check before, free between checks
        [ThreadStatic] static LineContext t_line;
        [ThreadStatic] static BoxContext t_box;
        [ThreadStatic] static SweepContext t_sweep;

        // Original: Engine.dll ?GetEncroachExtent@UStaticMesh@@UAE?AVFVector@@PAVAActor@@@Z [HP3 0x10508b10]
        public override Vector3 GetEncroachExtent(UEOctreeActor owner) => BoxEncroachExtent(owner);
        // Original: Engine.dll ?GetEncroachCenter@UStaticMesh@@UAE?AVFVector@@PAVAActor@@@Z [HP3 0x10508b50]
        public override Vector3 GetEncroachCenter(UEOctreeActor owner) => BoxEncroachCenter(owner);

        // Original: Engine.dll ?UseCylinderCollision@UStaticMesh@@UAEHPBVAActor@@@Z [HP3 0x10510330]
        public static bool UseCylinderCollision(UEOctreeActor owner) => owner.bUseCylinderCollision;

        // Original: Engine.dll ?PointCheck@UStaticMesh@@UAEHAAUFCheckResult@@PAVAActor@@VFVector@@2K@Z [HP3 0x10516110]
        public override bool PointCheck(UEOctreeCheckResult r, UEOctreeActor o, Vector3 location, Vector3 extent, uint extraNodeFlags)
        {
            if (o.bUseCylinderCollision) return UEOctreeCylinderPrimitive.Instance.PointCheck(r, o, location, extent, extraNodeFlags);
            if (CollisionModel != null && UseSimpleBoxCollision) return CollisionModel.PointCheck(r, o, location, extent, extraNodeFlags);
            if (Mesh.CollisionNodes.Length == 0) return false;
            // 0x10516234: the walk [HP3 0x10514da0, UEHp3StaticMeshBoxCollision.cs]
            BoxContext bc = t_box ?? new BoxContext(); t_box = null;   // taken (allocation only; a nested check makes its own)
            bool any = PointWalk(MakeBoxContext(bc, r, o, location, extent), 0);
            bc.Result = null; bc.Owner = null; t_box = bc;
            if (!any) return false;
            r.Actor = o;
            r.Primitive = this;
            r.Normal = UEOctreeCylinderPrimitive.Normalize(r.Normal);
            return true;
        }

        // Original: Engine.dll ?LineCheck@UStaticMesh@@UAEHAAUFCheckResult@@PAVAActor@@VFVector@@22KK@Z [HP3 0x10515c20]
        public override bool LineCheck(UEOctreeCheckResult r, UEOctreeActor o, Vector3 end, Vector3 start, Vector3 extent, uint extraNodeFlags, uint traceFlags)
        {
            bool zeroExtent = extent.x == 0f && extent.y == 0f && extent.z == 0f;   // Core ??8FVector [HP3 0x10103f10]
            if (o.bUseCylinderCollision) return UEOctreeCylinderPrimitive.Instance.LineCheck(r, o, end, start, extent, extraNodeFlags, traceFlags);
            if (CollisionModel != null && ((UseSimpleBoxCollision && !zeroExtent) || (UseSimpleLineCollision && zeroExtent)) && (traceFlags & 0x100) == 0)
                return CollisionModel.LineCheck(r, o, end, start, extent, extraNodeFlags, traceFlags);
            if (Mesh.CollisionNodes.Length == 0) return false;
            r.Time = 1f;
            if (!zeroExtent)
            {
                // 0x10515df7: the swept box [HP3 0x10510df0, 0x10515400, UEHp3StaticMeshSweep.cs]
                SweepContext sc = t_sweep ?? new SweepContext(); t_sweep = null;   // taken (allocation only)
                bool any = SweepWalk(MakeSweepContext(sc, r, o, start, end, extent), 0);
                sc.Box.Result = null; sc.Box.Owner = null; t_sweep = sc;
                if (!any) return false;
            }
            else
            {
                LineContext c = t_line ?? new LineContext(); t_line = null;   // taken (allocation only)
                c.Result = r; c.Owner = o;
                // 0x1050ff40
                float[] w2l = UEHp3Matrix.WorldToLocal(o, Render.UE2TickScratch.M16());
                c.LocalStart = UEHp3Matrix.Transform(start, 1f, w2l);
                c.LocalEnd = UEHp3Matrix.Transform(end, 1f, w2l);
                c.LocalDir = new Vector3(F(X(c.LocalEnd.x) - X(c.LocalStart.x)), F(X(c.LocalEnd.y) - X(c.LocalStart.y)), F(X(c.LocalEnd.z) - X(c.LocalStart.z)));
                c.OneOverDir = new Vector3(X53.Div53(X(1f), X(c.LocalDir.x)).ToFloat(), X53.Div53(X(1f), X(c.LocalDir.y)).ToFloat(),
                    X53.Div53(X(1f), X(c.LocalDir.z)).ToFloat());
                bool any = LineWalk(c, 0);
                c.Result = null; c.Owner = null; t_line = c;
                if (!any) return false;
            }

            // 0x10515e74
            r.Actor = o;
            r.Primitive = this;
            var d = new Vector3(F(X(end.x) - X(start.x)), F(X(end.y) - X(start.y)), F(X(end.z) - X(start.z)));
            float size = Size(d);
            float hi = X53.Div53(X(1f), X(size)).ToFloat(), lo = X53.Div53(X(0.1f), X(size)).ToFloat();
            X53 t = R(X(r.Time) - X(UEOctreeCylinderPrimitive.Clamp(0.1f, lo, hi)));
            int cmp = X53.Fcom(t, X(0f)) & 5;
            if (cmp == 1) r.Time = 0f;
            else r.Time = (X53.Fcom(t, X(1f)) & 5) == 1 ? t.ToFloat() : 1f;
            float zf = F(R(X(end.z) - X(start.z)) * X(r.Time)), yf = F(R(X(end.y) - X(start.y)) * X(r.Time)), xf = F(X(d.x) * X(r.Time));
            r.Location = new Vector3(F(X(xf) + X(start.x)), F(X(start.y) + X(yf)), F(X(start.z) + X(zf)));
            r.Normal = UEOctreeCylinderPrimitive.Normalize(r.Normal);
            return true;
        }

        // Original: Core.dll ?Size@FVector@@QBEMXZ [HP3 0x10104190] (the sum goes to appSqrt as a double)
        internal static float Size(Vector3 v)
        {
            X53 m = R(R(R(X(v.x) * X(v.x)) + R(X(v.y) * X(v.y))) + R(X(v.z) * X(v.z)));
            return R(X53.Sqrt53(X53.From(m.ToDouble()))).ToFloat();
        }

        // Original: Engine.dll not exported: FUN_105116c0 [HP3 0x105116c0] (thunk 0x10309ea3, called by the tree walks
        // [HP3 0x10511f60] and [HP3 0x10515400]): does the segment reach the box. The Z slab time stays in the register.
        public static bool LineBox(Vector3 min, Vector3 max, Vector3 start, Vector3 dir, Vector3 oneOverDir)
        {
            bool inside = true;
            float tx = 0f, ty = 0f;
            if (start.x < min.x)
            {
                if (dir.x <= 0f) return false;
                inside = false; tx = F(R(X(min.x) - X(start.x)) * X(oneOverDir.x));
            }
            else if (start.x > max.x)
            {
                if (dir.x >= 0f) return false;
                inside = false; tx = F(R(X(max.x) - X(start.x)) * X(oneOverDir.x));
            }
            if (start.y < min.y)
            {
                if (dir.y <= 0f) return false;
                inside = false; ty = F(R(X(min.y) - X(start.y)) * X(oneOverDir.y));
            }
            else if (start.y > max.y)
            {
                if (dir.y >= 0f) return false;
                inside = false; ty = F(R(X(max.y) - X(start.y)) * X(oneOverDir.y));
            }
            X53 m;
            if (start.z < min.z)
            {
                if (dir.z <= 0f) return false;
                m = R(R(X(min.z) - X(start.z)) * X(oneOverDir.z));
            }
            else if (start.z > max.z)
            {
                if (dir.z >= 0f) return false;
                m = R(R(X(max.z) - X(start.z)) * X(oneOverDir.z));
            }
            else
            {
                if (inside) return true;
                m = X(0f);
            }
            // 0x105117d7: the largest of the three; a time stays when the next one is below it or unordered.
            if ((X53.Fcom(X(ty), m) & 1) == 0) m = X(ty);
            if ((X53.Fcom(X(tx), m) & 1) == 0) m = X(tx);
            if ((X53.Fcom(m, X(0f)) & 1) != 0) return false;
            int c1 = X53.Fcom(m, X(1f)) & 0x41;
            if (c1 == 0 || c1 == 0x41) return false;
            float hx = F(R(m * X(dir.x)) + X(start.x)), hy = F(R(m * X(dir.y)) + X(start.y)), hz = F(X(F(m * X(dir.z))) + X(start.z));
            const float pad = 0.1f;   // [HP3 0x106688dc]
            static bool Below(X53 a, float b) => (X53.Fcom(a, X53.From(b)) & 5) == 1;
            static bool Above(X53 a, float b) => (X53.Fcom(a, X53.From(b)) & 0x41) == 0;
            return Below(R(X(min.x) - X(pad)), hx) && Above(R(X(max.x) + X(pad)), hx)
                && Below(R(X(min.y) - X(pad)), hy) && Above(R(X(max.y) + X(pad)), hy)
                && Below(R(X(min.z) - X(pad)), hz) && Above(R(X(max.z) + X(pad)), hz);
        }

        // Original: Engine.dll not exported: FUN_10511f60 [HP3 0x10511f60] (thunk 0x10309165, called by
        // UStaticMesh::LineCheck with node 0): the zero-extent walk of the collision tree. A node holds one triangle
        // (Word00), the node of the triangles in its plane (Word02) and the nodes behind (Word04) and in front (Word06).
        bool LineWalk(LineContext c, int index)
        {
            const float eps = 0.001f;   // [HP3 0x10667aa0], and -0.001 [HP3 0x106759e0]
            while (index != NoNode)
            {
                FStaticMeshCollisionNode node = Mesh.CollisionNodes[index];
                FStaticMeshCollisionTriangle tri = Mesh.CollisionTriangles[node.Word00];
                float B(int k, float scale) => F(X53.From((int)node.Box[k]) * X(scale));
                var min = new Vector3(B(0, Mesh.Float12C), B(1, Mesh.Float130), B(2, Mesh.Float134));
                var max = new Vector3(B(3, Mesh.Float12C), B(4, Mesh.Float130), B(5, Mesh.Float134));
                if (!LineBox(min, max, c.LocalStart, c.LocalDir, c.OneOverDir)) return false;

                Vector3 v0 = Mesh.Vertices[tri.Word00].Position, v1 = Mesh.Vertices[tri.Word02].Position, v2 = Mesh.Vertices[tri.Word04].Position;
                // 0x105120e7: the two edges from the third vertex; only the second edge's X stays in the register.
                float e0z = F(X(v0.z) - X(v2.z)), e0y = F(X(v0.y) - X(v2.y)), e0x = F(X(v0.x) - X(v2.x));
                float e1z = F(X(v1.z) - X(v2.z)), e1y = F(X(v1.y) - X(v2.y));
                X53 e1xReg = R(X(v1.x) - X(v2.x));
                float e1x = e1xReg.ToFloat();
                float nz = F(R(e1xReg * X(e0y)) - R(X(e1y) * X(e0x)));
                float ny = F(R(X(e1z) * X(e0x)) - R(X(e1x) * X(e0z)));
                float nx = F(R(X(e1y) * X(e0z)) - R(X(e1z) * X(e0y)));
                var normal = new Vector3(nx, ny, nz);
                Vector3 n = UEOctreeCylinderPrimitive.SafeNormal(normal);
                X53 w = R(R(R(X(v0.y) * X(n.y)) + R(X(v0.z) * X(n.z))) + R(X(v0.x) * X(n.x)));
                float Dist(Vector3 p) => F(R(R(R(X(n.y) * X(p.y)) + R(X(n.z) * X(p.z))) + R(X(n.x) * X(p.x))) - w);
                float d0 = Dist(c.LocalStart), d1 = Dist(c.LocalEnd);
                if (d0 > -eps && d1 > -eps) { index = node.Word06; continue; }
                if (d0 < eps && d1 < eps) { index = node.Word04; continue; }
                bool front = d0 > -eps;
                if (LineWalk(c, front ? node.Word06 : node.Word04)) return true;
                if (LineWalk(c, node.Word02)) return true;

                // 0x105122a5: where the segment meets the triangle's plane, then the three edge planes.
                float time = F(R(X53.Div53(X(-1f), R(X(d1) - X(d0))) * X(d0)));
                float tx = F(X(time) * X(c.LocalDir.x));
                float pz = F(R(X(time) * X(c.LocalDir.z)) + X(c.LocalStart.z)), py = F(R(X(time) * X(c.LocalDir.y)) + X(c.LocalStart.y));
                float px = F(X(tx) + X(c.LocalStart.x));
                bool inside = true;
                for (int i = 0; i < 3 && inside; i++)
                {
                    Vector3 vi = i == 0 ? v0 : i == 1 ? v1 : v2, vj = i == 0 ? v1 : i == 1 ? v2 : v0;
                    X53 ez = R(X(vj.z) - X(vi.z)), ey = R(X(vj.y) - X(vi.y)), ex = R(X(vj.x) - X(vi.x));
                    float cz = F(R(ey * X(nx)) - R(X(ny) * ex));
                    float cy = F(R(X(nz) * ex) - R(ez * X(nx)));
                    X53 cx = R(R(ez * X(ny)) - R(X(nz) * ey));
                    X53 edge = R(R(R(X(cy) * X(vi.y)) + R(cx * X(vi.x))) + R(X(cz) * X(vi.z)));
                    X53 point = R(R(R(cx * X(px)) + R(X(cy) * X(py))) + R(X(cz) * X(pz)));
                    if ((X53.Fcom(R(point - edge), X(0f)) & 1) == 0) inside = false;
                }
                if (inside)
                {
                    // 0x10512409: the normal in world space ((n, 0) * LocalToWorld), not normalised here.
                    c.Result.Normal = UEHp3Matrix.Transform(UEOctreeCylinderPrimitive.SafeNormal(normal), 0f, UEHp3Matrix.LocalToWorld(c.Owner, Render.UE2TickScratch.M16()));
                    c.Result.Time = time;
                    c.Result.Item = node.Word00;
                    c.Result.Material = c.Owner.GetSkin(tri.Index08) ?? Materials[tri.Index08] ?? DefaultMaterial;
                    return true;
                }
                index = front ? node.Word04 : node.Word06;
            }
            return false;
        }
    }
}
