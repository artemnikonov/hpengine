// Actor collision primitives: cylinder, oriented-cylinder and box traces, the collision hash replica,
// primitive kinds, mesh hash fields and boxes, cylinder extents and FindSpot math.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UELib;
using UELib.Core;
using UELib.Types;
// Script vectors are the Core value type (UEVector).
using Vector3 = HP1.UEScript.UEVector;
using X87Ext = HP1.Core.X87Ext;

namespace HP1.UEScript
{
    // Shipped UPrimitive::LineCheck (Engine.dll.c:35132, VA 0x103fa760): the swept
    // box/cylinder-vs-actor-cylinder line check behind every actor trace (each
    // per-actor test FCollisionHash::ActorLineCheck runs via the primitive's vtable
    // slot 0x5c). It Minkowski-expands the actor cylinder by the tracer's extent
    // (R' = Extent.X + Radius, H' = Extent.Z + Height), AABB-rejects, clips the Z
    // slab with top/bottom endcap normals, then solves a quadratic ray-vs-infinite-
    // cylinder in XY. Axis-aligned actor cylinders only — creatures and pawns never
    // rotate their collision cylinder; UOrientedCylinder re-bases into this body.
    //
    // x87 written from the disassembly 0x103fa79c..0x103fadae: the body sets no control word. Game logic runs
    // PC64: a value stays in the register (64-bit mantissa) until an fst/fstp dword rounds it to float. Inside the
    // render window (UEWorldFrameProducer.FastMathWindow: ActorShadow.Update and HUD script traces) PC24 rounds every
    // operation to 24 bits. Judge: the real body under unicorn (both control
    // words), compared bit for bit.
    public static class ActorCylinderTrace
    {
        static HP1.Core.X87Ext X(float v) => HP1.Core.X87Ext.From(v);
        // The body's two status-word tests with st0 = a, src = b [HP1 0x103fa79c..0x103fad4d] [HP2 0x10406a60..0x1040703f,
        // the same masks and jumps]: `test ah,1` (C0: below or unordered) and `test ah,0x41` clear (above, ordered only).
        static bool Below(HP1.Core.X87Ext a, HP1.Core.X87Ext b) => (HP1.Core.X87Ext.Fcom(a, b) & HP1.Core.X87Ext.C0) != 0;
        static bool Above(HP1.Core.X87Ext a, HP1.Core.X87Ext b) => (HP1.Core.X87Ext.Fcom(a, b) & (HP1.Core.X87Ext.C0 | HP1.Core.X87Ext.C3)) == 0;

        // .rdata constants: 0x1047a77c (9.99999905e-09f), 0x10475a78 (1e-8f); 0x10473814 0.001f, 0x1047a780 -0.1f.
        static readonly float VerticalA = BitConverter.Int32BitsToSingle(0x322bcc76);
        static readonly float NormalMin = BitConverter.Int32BitsToSingle(0x322bcc77);

        // The body (PC64) on doubles where every register value is exact: with every input finite, a sum checked exact
        // (TwoSum error zero) and a product checked exact (fused multiply-add residue zero) fit 53 bits, so Round64 leaves
        // them, ToFloat is the one rounding (float)d, and the ordered compares are the Fcom answers. Decided here: the six
        // AABB rejects, the misses of the quadratic (disc < 0; a vertical sweep that does not start inside the radius) and
        // the start-inside push-out (hit or miss); `hit` is then the body's result. Not decided (an inexact step, the
        // square-root path, a vertical sweep that blocks): false, the register body runs from the top.
        static bool ExactDecide(Vector3 s, Vector3 e, Vector3 ext, float cx, float cy, float cz, float zoff, float radius, float height,
            out ActorHit hit)
        {
            hit = default;
            if (!float.IsFinite(s.x) || !float.IsFinite(s.y) || !float.IsFinite(s.z) || !float.IsFinite(e.x) || !float.IsFinite(e.y)
                || !float.IsFinite(e.z) || !float.IsFinite(ext.x) || !float.IsFinite(ext.y) || !float.IsFinite(ext.z) || !float.IsFinite(cx)
                || !float.IsFinite(cy) || !float.IsFinite(cz) || !float.IsFinite(zoff) || !float.IsFinite(radius) || !float.IsFinite(height))
                return false;
            static bool Sum(double a, double b, out double r)
            {
                r = a + b;
                double bb = r - a;
                return (a - (r - bb)) + (b - bb) == 0;
            }
            static bool Mul(double a, double b, out double r)
            {
                r = a * b;
                return Math.FusedMultiplyAdd(a, b, -r) == 0 && double.IsFinite(r);
            }
            if (!Sum(ext.x, radius, out double rpReg)) return false;
            float rp = (float)rpReg;
            if (!Sum(rpReg, cx, out double b)) return false;
            if (!(s.x < b) && !(e.x < b)) return true;
            if (!Sum(cx, -(double)rp, out b)) return false;
            if (!(s.x > b) && !(e.x > b)) return true;
            if (!Sum(ext.y, radius, out double ryd)) return false;
            float ry = (float)ryd;
            if (!Sum(ry, cy, out b)) return false;
            if (!(s.y < b) && !(e.y < b)) return true;
            if (!Sum(cy, -(double)ry, out b)) return false;
            if (!(s.y > b) && !(e.y > b)) return true;
            if (!Sum(ext.z, height, out double hpd) || !Sum(zoff, cz, out double zc)) return false;
            float hp = (float)hpd;
            if (!Sum(zc, hp, out b)) return false;
            float top = (float)b;
            if (!(s.z < top) && !(e.z < top)) return true;
            if (!Sum(zc, -(double)hp, out b)) return false;
            float bottom = (float)b;
            if (!(s.z > bottom) && !(e.z > bottom)) return true;

            // XY quadratic (0x103fa9ff..): rel and dir in the register, a, b, c, disc stored as floats.
            if (!Sum(s.x, -(double)cx, out double relx) || !Sum(s.y, -(double)cy, out double rely)
                || !Sum(e.x, -(double)s.x, out double dxr) || !Sum(e.y, -(double)s.y, out double dyr))
                return false;
            float dirx = (float)dxr, diry = (float)dyr;
            if (!Mul(dyr, dyr, out double p1) || !Mul(dxr, dxr, out double p2) || !Sum(p1, p2, out double ad)) return false;
            float a = (float)ad;
            if (!Mul(dyr, rely, out p1) || !Mul(dxr, relx, out p2) || !Sum(p1, p2, out double bs)) return false;
            float bf = (float)(bs + bs);   // doubling: exact
            if (!Mul(rely, rely, out p1) || !Mul(relx, relx, out p2) || !Sum(p1, p2, out double cs)
                || !Mul(rp, rp, out double rr) || !Sum(cs, -rr, out double cd)) return false;
            float c = (float)cd;
            if (!Mul(bf, bf, out p1) || !Mul(c, a, out p2) || !Sum(p1, -(p2 * 4.0), out double dd)) return false;
            float disc = (float)dd;
            if (!(c < 1f) || !(s.z > bottom) || !(s.z < top))
            {
                if (disc < 0f) return true;                     // miss
                if (!(a < VerticalA)) return false;             // the square-root path: the register body
                return !(c < 0f);                               // vertical: a miss unless it starts inside the radius
            }
            // Start inside, moving toward the centre: the push-out (float dir, register rel) against -0.1f.
            if (!Mul(diry, rely, out p1) || !Mul(dirx, relx, out p2) || !Sum(p1, p2, out double dot)) return false;
            if (dot < -0.1f)
                hit = new ActorHit(true, 0f, s, new Vector3((float)relx, (float)rely, 0f).normalized);
            return true;
        }

        // start/end = the tracer sweep, extent = its half-extents; cx/cy/cz = the
        // target actor's Location, zoff = its collision Z-offset (field 0x1d0, zero
        // for stock cylinders), radius/height = its CollisionRadius/CollisionHeight.
        public static ActorHit LineCheck(Vector3 start, Vector3 end, Vector3 extent,
            float cx, float cy, float cz, float zoff, float radius, float height)
        {
            // One register rounding: 64 bits, or 24 in the render window (sums and products of floats, quotients and roots
            // of floats never sit within 2^-64 of a 24-bit midpoint, so rounding at 64 first is innocuous there).
            bool pc24 = UEWorldFrameProducer.FastMathWindow;
            if (!pc24 && ExactDecide(start, end, extent, cx, cy, cz, zoff, radius, height, out ActorHit decided)) return decided;
            HP1.Core.X87Ext R(HP1.Core.X87Ext v) => pc24 ? X(HP1.Core.X87Ext.Round64(v).ToFloat()) : HP1.Core.X87Ext.Round64(v);
            // GetCylinderExtent(Owner) → (radius, radius, height) for a stock cylinder.
            HP1.Core.X87Ext sx = X(start.x), sy = X(start.y), sz = X(start.z), ex = X(end.x), ey = X(end.y), ez = X(end.z);
            float hp = R(X(extent.z) + X(height)).ToFloat();        // fstp [ebp-0x28]
            float ry = R(X(extent.y) + X(radius)).ToFloat();        // fstp [ebp+0xc]: Y uses Extent.Y
            HP1.Core.X87Ext rpReg = R(X(extent.x) + X(radius));
            float rp = rpReg.ToFloat();                             // fst [ebp-0x1c]: the register keeps rpReg
                                                                    // AABB reject (returns miss). 0x103fa7b6: rpReg + Loc.X stays in the register; the other three bounds
                                                                    // read the stored floats.
            HP1.Core.X87Ext bound = R(rpReg + X(cx));
            if (!Below(sx, bound) && !Below(ex, bound)) return default;
            bound = R(X(cx) - X(rp));
            if (!Above(sx, bound) && !Above(ex, bound)) return default;
            bound = R(X(ry) + X(cy));
            if (!Below(sy, bound) && !Below(ey, bound)) return default;
            bound = R(X(cy) - X(ry));
            if (!Above(sy, bound) && !Above(ey, bound)) return default;
            HP1.Core.X87Ext zc = R(X(zoff) + X(cz));                // 0x103fa8a7: zoff + Loc.Z in the register
            float top = R(zc + X(hp)).ToFloat();
            if (!Below(sz, X(top)) && !Below(ez, X(top))) return default;
            float bottom = R(zc - X(hp)).ToFloat();
            if (!Above(sz, X(bottom)) && !Above(ez, X(bottom))) return default; // fully below → miss

            float tmin = 0f, tmax = 1f;   // [ebp-0x14] / [ebp-0x18]
            var normal = Vector3.zero;
            // Z slab: (plane − S.z) / (E.z − S.z) in the register, one fstp.
            float Slab(float plane) => HP1.Core.X87Ext.Div64(R(X(plane) - sz), R(ez - sz)).ToFloat();
            if (Below(sz, X(top))) { if (Above(ez, X(top))) tmax = Slab(top); }
            else if (Below(ez, X(top))) { tmin = Slab(top); normal = new Vector3(0f, 0f, 1f); }
            if (Above(sz, X(bottom))) { if (Below(ez, X(bottom))) tmax = Slab(bottom); }
            else if (Above(ez, X(bottom))) { tmin = Slab(bottom); normal = new Vector3(0f, 0f, -1f); }

            // XY quadratic 0x103fa9ff..0x103faa6a: rel and dir stay in the register (dir is also stored, fst);
            // a, b, c and disc are each stored once as float, and everything after reads those floats.
            HP1.Core.X87Ext relx = R(sx - X(cx)), rely = R(sy - X(cy));
            HP1.Core.X87Ext dxr = R(ex - sx), dyr = R(ey - sy);
            float dirx = dxr.ToFloat(), diry = dyr.ToFloat();
            float a = R(R(dyr * dyr) + R(dxr * dxr)).ToFloat();
            HP1.Core.X87Ext bs = R(R(dyr * rely) + R(dxr * relx));
            float b = R(bs + bs).ToFloat();
            float c = R(R(R(rely * rely) + R(relx * relx)) - R(X(rp) * X(rp))).ToFloat();
            float disc = R(R(X(b) * X(b)) - R(R(X(c) * X(a)) * X(4f))).ToFloat();

            if (!Below(X(c), X(1f)) || !Above(sz, X(bottom)) || !Below(sz, X(top)))   // 0x103faa6d reads the float c
            {
                if (Below(X(disc), X(0f))) return default;
                bool blocked;
                if (!Below(X(a), X(VerticalA)))
                {
                    // sq = appSqrt(disc) (fst qword keeps the register); half = 0.5f / a; both times in the register.
                    HP1.Core.X87Ext sq = R(HP1.Core.X87Ext.Sqrt64(HP1.Core.X87Ext.From((double)disc)));
                    HP1.Core.X87Ext half = R(HP1.Core.X87Ext.Div64(X(0.5f), X(a)));
                    HP1.Core.X87Ext texit = R(R(sq - X(b)) * half);
                    if (Above(X(tmax), texit)) tmax = texit.ToFloat();   // `fld tmax; fcomp texit; test ah,0x41`
                    HP1.Core.X87Ext tenter = HP1.Core.X87Ext.From(0) - R(R(sq + X(b)) * half);
                    if (!Below(tenter, X(tmin)))
                    {
                        tmin = tenter.ToFloat();   // fst: the register keeps tenter
                                                   // 0x103fac20..0x103facf0: hit point x/y = float(float(dir·t) + S); the normal is the point minus
                                                   // Location with z forced to 0 (0x103fac92), scaled by 1.0 (qword) / appSqrt (fstp qword).
                        float px = R(X(R(X(dirx) * tenter).ToFloat()) + sx).ToFloat();
                        float py = R(X(R(X(diry) * tenter).ToFloat()) + sy).ToFloat();
                        float nx = R(X(px) - X(cx)).ToFloat(), ny = R(X(py) - X(cy)).ToFloat();
                        HP1.Core.X87Ext m = R(R(X(nx) * X(nx)) + R(X(ny) * X(ny)));
                        if (!Below(m, X(NormalMin)))
                        {
                            double s = R(HP1.Core.X87Ext.Sqrt64(HP1.Core.X87Ext.From(m.ToDouble()))).ToDouble();
                            HP1.Core.X87Ext inv = R(HP1.Core.X87Ext.Div64(HP1.Core.X87Ext.From(1.0), HP1.Core.X87Ext.From(s)));
                            nx = R(inv * X(nx)).ToFloat(); ny = R(inv * X(ny)).ToFloat();
                        }
                        normal = new Vector3(nx, ny, 0f);
                    }
                    blocked = Below(X(tmin), X(tmax));
                }
                else
                {
                    blocked = Below(X(c), X(0f)); // vertical sweep, start inside the radius
                }
                if (!blocked) return default;
                // 0x103fad22..0x103fadae: t = tmin − 0.001f clamped to [0, 1] in the register; Time is an fst of it,
                // the location reads the register t.
                HP1.Core.X87Ext t = R(X(tmin) - X(0.001f));
                if (Below(t, X(0f))) t = X(0f); else if (!Below(t, X(1f))) t = X(1f);
                float dyf = R(ey - sy).ToFloat(), dzf = R(ez - sz).ToFloat();
                var loc = new Vector3(R(X(R(X(dirx) * t).ToFloat()) + sx).ToFloat(),
                    R(X(R(X(dyf) * t).ToFloat()) + sy).ToFloat(),
                    R(R(t * X(dzf)) + sz).ToFloat());
                return new ActorHit(true, t.ToFloat(), loc, normal);
            }
            // Start already inside and moving toward the centre → penetration push-out (0x103faaa3..0x103fab7d):
            // (dir.x·rel.x + dir.y·rel.y) + 0·rel.z with the float dir and the register rel, against -0.1f.
            if (Below(R(R(X(diry) * rely) + R(X(dirx) * relx)), X(-0.1f)))
                return new ActorHit(true, 0f, start, new Vector3(relx.ToFloat(), rely.ToFloat(), 0f).normalized);
            return default;
        }

    }

    // Shipped UBox::LineCheck (Engine.dll.c:118460) delegates to the engine FBox
    // line worker (FUN_103fc980). CollideType=2 actors use a local box with
    // half-extents (CollisionRadius, CollisionWidth-or-Radius, CollisionHeight),
    // transformed by the actor's full Rotation. The moving world AABB is first
    // conservatively transformed into that local frame, then the worker performs
    // a slab sweep with the shipped 0.001 entry-time backoff. This is the live
    // Lev_Tut1 path for BlockAll/BlockPlayer and box-shaped Trigger/CutScene actors.
    // UOrientedCylinder::PointCheck (export thunk 0x10303350 -> body 0x103FB7A0):
    // transforms the point and the extent into the actor's LOCAL frame
    // (AActor::ToLocal via vtable +0x98) and delegates to UPrimitive::PointCheck —
    // the z slab plus the XY CIRCLE, confirmed against the real body (hit at radius
    // 49.50, miss at 50.91 for R=40 extent=10, where a box test would still hit).
    //
    // ONLY the hit decision is ported, and deliberately so: the shipped body also
    // writes a Location, but probing the real body shows it is independent of the
    // query point (`ext=(25,5,7)` returns (-25,0,0) for points at 30 AND 45 along
    // X), i.e. an offset rather than a position. Its meaning is not established, no
    // consumer reads it — ActorEncroachmentOverlaps uses the boolean alone — so it
    // is left unclaimed rather than invented.
    public static class ActorOrientedCylinder
    {
        // THE WIDTH IS REQUIRED HERE: not symmetry with the cylinder, but the disasm.
        //
        // The oracle corpus must write a non-zero CollisionWidth to +0x1d0: a corpus with zero width
        // only proves the `CollisionWidth == 0` case. With width in the corpus, the port WITHOUT it
        // gives 176 mismatches per 2000 queries.
        //
        // The body (0x103FB7A0) transforms the POINT into the owner's local frame and IMMEDIATELY
        // ADDS BACK its Location (`param_2[0x3f..0x41]`, i.e. 0xfc/0x100/0x104), then delegates to
        // UPrimitive::PointCheck with THE SAME Owner. So it compares
        //     fVar1 = (Owner+0x1d0 + Owner+0x104) - pz
        // where `pz` is the already re-based coordinate. The offset lies along the tilted cylinder's
        // LOCAL Z axis, not the world one.
        //
        // Operation order is kept verbatim (re-base, then subtract): in float this is NOT the same as
        // `width - lp.z`, and the question is decided exactly at the slab boundary.
        public static bool PointCheckHit(Vector3 point, Vector3 extent, Vector3 centre,
            float radius, float width, float height, UERotator rotation)
        {
            BrushCoords local = BrushCoords.Identity;
            local.DivRotator(rotation.Pitch, rotation.Yaw, rotation.Roll);
            Vector3 lp = local.TransformVector(point - centre);
            Vector3 le = new(
                Math.Abs(local.X.x) * extent.x + Math.Abs(local.X.y) * extent.y + Math.Abs(local.X.z) * extent.z,
                Math.Abs(local.Y.x) * extent.x + Math.Abs(local.Y.y) * extent.y + Math.Abs(local.Y.z) * extent.z,
                Math.Abs(local.Z.x) * extent.x + Math.Abs(local.Z.y) * extent.y + Math.Abs(local.Z.z) * extent.z);
            // Re-basing the point onto the owner's Location is a step of
            // UOrientedCylinder::PointCheck itself (Engine.dll.c:94547-94549).
            float px = lp.x + centre.x, py = lp.y + centre.y, pz = lp.z + centre.z;
            // UPrimitive::PointCheck (Engine.dll.c:24204-24210): z slab then XY
            // circle, both with the <= clear edges.
            float dx = centre.x - px, dy = centre.y - py;
            float dz = (width + centre.z) - pz;
            float hz = le.z + height;
            float rr = le.x + radius;
            return hz * hz > dz * dz && rr * rr > dx * dx + dy * dy;
        }
    }

    public static class ActorBoxTrace
    {
        // THE BODY'S BOX IS THE PRIMITIVE'S ANSWER, NOT AN ACTOR FIELD. UBox::LineCheck/PointCheck
        // (0x103fe620/0x103fe590) obtain it via this->vtable[+0x60](Box, Owner, 0) (call [edx+0x60]
        // at 0x103fe67d/0x103fe5e2) and pass it to the worker. For UBox that is
        // GetCollisionBoundingBox 0x103fe130: local (±R, ±(W or R), ±H); UMesh/USkeletalMesh have their
        // own slot (0x103b84d0/0x1041b8b0): a local box from the mesh bounds
        // (CylinderExtent.MeshLocalBox). Checked by executing the real body with this = mesh.
        public static ActorHit LineCheck(Vector3 start, Vector3 end, Vector3 extent,
            Vector3 centre, float radius, float width, float height, UERotator rotation)
        {
            Vector3 half = new(radius, width != 0f ? width : radius, height);
            return LineCheck(start, end, extent, centre, -half, half, rotation);
        }

        // The worker's owner branch [HP1 0x103fc980..0x103fcd8e]: C = Owner->ToLocal() (vtable +0x98, AActor::ToLocal
        // 0x1031bac0: the inverse rotator coords, Origin = Location); the extent box FBox(−Extent, Extent).TransformBy(C)
        // (Core, x outer / z inner corners through the inline TransformPointBy), local Extent = (Max − Min)·0.5 (Core
        // FVector operator− and operator*(float), each component stored); End and Start through the inline
        // TransformPointBy (0x103fca63..0x103fcac3, 0x103fcaf0..0x103fcb50); then the worker again on the local line with
        // no owner, and the hit back to the world (MakeHit). The worker's two branches are one function in both games:
        // HP2's body runs the same x87 operations (it inlines one 0.001·N product the HP1 body calls; fadd operands commuted).
        // Original: Engine.dll ?LineCheck@UBox@@UAEHAAUFCheckResult@@PAVAActor@@VFVector@@22K@Z [HP1 0x103FE620] [HP2 0x1040BCE0]
        // Original: Engine.dll ?LineCheck@UCollBox@@UAEHAAUFCheckResult@@PAVAActor@@VFVector@@22KK@Z [HP3 0x1048E1A0] (the class is UCollBox in HP3)
        // Original: not exported: FUN_1048dbe0 [HP3 0x1048DBE0] (thunk 0x1030825b, called by UCollBox::LineCheck at 0x1048e20e and by itself)
        // Original: not exported: FUN_103fc980 [HP1 0x103FC980] [HP2 0x1040A170] (UBox::LineCheck's worker: its only call, HP1 0x103fe68b via thunk 0x10303166, HP2 0x1040bd4b via 0x10303152)
        public static ActorHit LineCheck(Vector3 start, Vector3 end, Vector3 extent,
            Vector3 centre, Vector3 boxLo, Vector3 boxHi, UERotator rotation)
            => LineCheck(start, end, extent, ToLocal(centre, rotation), boxLo, boxHi);

        // The same with C given: rotCoords = Identity.DivRotator(Rotation) (any Origin), the Origin set to the centre here.
        internal static ActorHit LineCheck(Vector3 start, Vector3 end, Vector3 extent,
            Vector3 centre, in BrushCoords rotCoords, Vector3 boxLo, Vector3 boxHi)
        {
            BrushCoords local = rotCoords;
            local.Origin = centre;
            return LineCheck(start, end, extent, local, boxLo, boxHi);
        }

        static ActorHit LineCheck(Vector3 start, Vector3 end, Vector3 extent,
            in BrushCoords local, Vector3 boxLo, Vector3 boxHi)
        {
            if (UEGameProfile.Current.Game != UEEdition.Game.HP3 && ProvablyApart(start, end, extent, local, boxLo, boxHi))
                return default;
            Vector3 localExtent = LocalExtent(extent, local);
            Vector3 localEnd = PointBy64(end, local);
            Vector3 localStart = PointBy64(start, local);
            if (!LocalLineCheck(localStart, localEnd, localExtent, boxLo, boxHi,
                    out float time, out Vector3 localLocation, out Vector3 localNormal))
                return default;
            return MakeHit(time, localLocation, localNormal, local);
        }

        // Not original: a miss decided before the worker, with the worker's own result. Every hit of the worker needs a
        // point of the local swept box near the box: the Start overlap (FUN_103fc1d0) needs Start ± Extent to overlap
        // [Lo, Hi] (less a 0.003 gap), and a face needs PointAt(t) − 0.001·N, t in [0, 1], strictly inside
        // [Lo − Extent, Hi + Extent]; PointAt(t) lies between Start and End up to a few float ulps. The local Start/End
        // and Extent are computed here on doubles from the same axes; with every input finite and world coordinates and
        // extents below 2^16 (local values below 2^19, float ulp <= 2^-5) the worker's floats differ from these by far less than
        // MissMargin, so a swept box more than MissMargin outside [Lo, Hi] on one axis cannot hit. Not decided -> false,
        // the worker runs as before.
        const double MissMargin = 1.0;
        const float CoordLimit = 65536f, ExtentLimit = 65536f;

        static bool ProvablyApart(Vector3 start, Vector3 end, Vector3 extent, in BrushCoords local, Vector3 lo, Vector3 hi)
        {
            static bool In(float v, float limit) => v > -limit && v < limit;   // false for NaN
            Vector3 o = local.Origin;
            if (!In(start.x, CoordLimit) || !In(start.y, CoordLimit) || !In(start.z, CoordLimit) || !In(end.x, CoordLimit)
                || !In(end.y, CoordLimit) || !In(end.z, CoordLimit) || !In(o.x, CoordLimit) || !In(o.y, CoordLimit)
                || !In(o.z, CoordLimit) || !In(extent.x, ExtentLimit) || !In(extent.y, ExtentLimit) || !In(extent.z, ExtentLimit)
                || !In(lo.x, CoordLimit) || !In(lo.y, CoordLimit) || !In(lo.z, CoordLimit) || !In(hi.x, CoordLimit)
                || !In(hi.y, CoordLimit) || !In(hi.z, CoordLimit))
                return false;
            double sx = (double)start.x - o.x, sy = (double)start.y - o.y, sz = (double)start.z - o.z;
            double ex = (double)end.x - o.x, ey = (double)end.y - o.y, ez = (double)end.z - o.z;
            double ax = Math.Abs((double)extent.x), ay = Math.Abs((double)extent.y), az = Math.Abs((double)extent.z);
            return Apart(local.X, lo.x, hi.x) || Apart(local.Y, lo.y, hi.y) || Apart(local.Z, lo.z, hi.z);

            bool Apart(Vector3 row, float boxLo, float boxHi)
            {
                if (!In(row.x, 2f) || !In(row.y, 2f) || !In(row.z, 2f)) return false;
                double ls = sx * row.x + sy * row.y + sz * row.z;
                double le = ex * row.x + ey * row.y + ez * row.z;
                double e = Math.Abs((double)row.x) * ax + Math.Abs((double)row.y) * ay + Math.Abs((double)row.z) * az;
                return Math.Min(ls, le) - e > boxHi + MissMargin || Math.Max(ls, le) + e < boxLo - MissMargin;
            }
        }

        // AActor::ToLocal [HP1 0x1031bac0]: GMath.UnitCoords / Rotation, Origin = Location.
        static BrushCoords ToLocal(Vector3 centre, UERotator rotation)
        {
            BrushCoords local = BrushCoords.Identity;
            local.DivRotator(rotation.Pitch, rotation.Yaw, rotation.Roll);
            local.Origin = centre;
            return local;
        }

        // FBox(−Extent, Extent).TransformBy(C), then (Max − Min)·0.5 [HP1 0x103fc9bb..0x103fca2c, the same in FUN_103fc1d0
        // 0x103fc20b..0x103fc279]. The corners go through C WITH its origin (the actor's world Location), so the box sides
        // carry the float rounding at world scale: not the |axis|·Extent sum.
        static Vector3 LocalExtent(Vector3 extent, in BrushCoords local)
        {
            (Vector3 min, Vector3 max) = HashBoxes.TransformedBox(new Vector3(-extent.x, -extent.y, -extent.z), extent, local);
            return new Vector3((max.x - min.x) * 0.5f, (max.y - min.y) * 0.5f, (max.z - min.z) * 0.5f);
        }

        // The worker's no-owner branch [HP1 0x103fcd8f..0x103fdbbe], on the local line. FUN_103fc1d0 at Start: a trace
        // which begins overlapped blocks (Time 0, the Start check's Location and Normal) only when End overlaps too and its
        // penetration is strictly greater (fld End's; fcomp Start's; test ah,0x41). Otherwise the six-face test: expanded
        // box Max' = Max + Extent, Min' = Min − Extent (FVector ctors: each stored), Time = 1.0; faces −X, +X, −Y, +Y, −Z, +Z,
        // each passing face OVERWRITING Time/Location/Normal, later faces comparing against the new Time; a hit is
        // Time != 1.0 bitwise (0x103fdba6).
        static bool LocalLineCheck(Vector3 start, Vector3 end, Vector3 extent, Vector3 boxLo, Vector3 boxHi,
            out float time, out Vector3 location, out Vector3 normal)
        {
            if (LocalPointCheck(start, extent, boxLo, boxHi, out float startPenetration, out location, out normal))
            {
                time = 0f;
                return LocalPointCheck(end, extent, boxLo, boxHi, out float endPenetration, out _, out _)
                       && endPenetration > startPenetration;
            }
            Vector3 boxMax = new(extent.x + boxHi.x, extent.y + boxHi.y, extent.z + boxHi.z);
            Vector3 boxMin = new(boxLo.x - extent.x, boxLo.y - extent.y, boxLo.z - extent.z);
            time = 1f;
            location = normal = Vector3.zero;
            // Face arguments: (a, b) are the operands of distance dist = a − b, (c, d) the operands of
            // Δ = c − d, then the face's outward normal.
            BoxFace(boxMin.x, start.x, end.x, start.x, new Vector3(-1f, 0f, 0f), start, end, extent, boxMin, boxMax, ref time, ref location, ref normal);
            BoxFace(start.x, boxMax.x, start.x, end.x, new Vector3(1f, 0f, 0f), start, end, extent, boxMin, boxMax, ref time, ref location, ref normal);
            BoxFace(boxMin.y, start.y, end.y, start.y, new Vector3(0f, -1f, 0f), start, end, extent, boxMin, boxMax, ref time, ref location, ref normal);
            BoxFace(start.y, boxMax.y, start.y, end.y, new Vector3(0f, 1f, 0f), start, end, extent, boxMin, boxMax, ref time, ref location, ref normal);
            BoxFace(boxMin.z, start.z, end.z, start.z, new Vector3(0f, 0f, -1f), start, end, extent, boxMin, boxMax, ref time, ref location, ref normal);
            BoxFace(start.z, boxMax.z, start.z, end.z, new Vector3(0f, 0f, 1f), start, end, extent, boxMin, boxMax, ref time, ref location, ref normal);
            return time != 1f;
        }

        static X87Ext F(float v) => X87Ext.From(v);
        static X87Ext R(X87Ext v) => X87Ext.Round64(v);
        static bool Less(int fcom) => (fcom & X87Ext.C0) != 0;                          // test ah,1: below or unordered
        static bool Above(int fcom) => (fcom & (X87Ext.C0 | X87Ext.C3)) == 0;           // test ah,0x41 clear: above

        // One face of the boundary test (block −X: 0x103fceb9-0x103fd0c7; the other five are the same sequence with other
        // fields). dist = Min' − Start for "−" faces, Start − Max' for "+" faces, in the register (fst float, fcomp on the
        // register); Δ the same axis pointing into the face, stored (fstp [ebp+0xc]).
        private static void BoxFace(float distA, float distB, float deltaA, float deltaB, Vector3 n,
            Vector3 start, Vector3 end, Vector3 extent, Vector3 boxMin, Vector3 boxMax,
            ref float time, ref Vector3 location, ref Vector3 hitNormal)
        {
            if (UEGameProfile.Current.Game == UEEdition.Game.HP3)
            {
                BoxFaceHp3(R(F(distA) - F(distB)).ToFloat(), R(F(deltaA) - F(deltaB)).ToFloat(), n, start, end, extent, boxMin, boxMax, ref time, ref location, ref hitNormal);
                return;
            }
            float delta = deltaA - deltaB;
            X87Ext dist87 = R(F(distA) - F(distB));
            float dist = dist87.ToFloat();
            if (!Above(X87Ext.Fcom(dist87, F(-0.003f)))) return;                       // fcomp [0x1047a784]
            // max(dist, 0): `fld 0; fcomp dist; test ah,1`: takes dist when 0 < dist.
            float clamped = Less(X87Ext.Fcom(F(0f), F(dist))) ? dist : 0f;
            // `fld Δ; fmul Time; fxch; fcompp; test ah,1; je`: passes when clamped < Δ·Time.
            if (!Less(X87Ext.Fcom(F(clamped), R(F(delta) * F(time))))) return;
            X87Ext q = X87Ext.Div64(F(dist), F(delta));                                // fdiv, fst [ebp+0x10]
            float t = Less(X87Ext.Fcom(q, F(0f))) ? 0f : q.ToFloat();
            // Point at t: End·t + Start·(1−t) (FVector::operator* ×2, operator+), shifted inward by
            // 0.001·N (FUN_103f2a40 with 0x3a83126f, operator-=).
            Vector3 p = PointAt(start, end, t);
            float px = p.x - 0.001f * n.x, py = p.y - 0.001f * n.y, pz = p.z - 0.001f * n.z;
            // Strictly inside the expanded box on all three axes: `fcomp Min'; test ah,0x41` and `fcomp Max'; test ah,1`.
            if (!(px > boxMin.x && !(px >= boxMax.x) && py > boxMin.y && !(py >= boxMax.y)
                  && pz > boxMin.z && !(pz >= boxMax.z)))
                return;
            X87Ext t87 = R(F(t) - F(0.001f));                                          // fsub [0x10473814]; fst
            t = Less(X87Ext.Fcom(t87, F(0f))) ? 0f : t87.ToFloat();
            time = t;                                                                  // [esi+0x24]
            // Location = point at the new t − N·(N|Extent); the face normal always.
            Vector3 loc = PointAt(start, end, t);
            float support = n.x * extent.x + n.y * extent.y + n.z * extent.z;          // axis normal: exact
            location = new Vector3(loc.x - n.x * support, loc.y - n.y * support, loc.z - n.z * support);
            hitNormal = n;
        }

        // HP3's face test: the same steps as BoxFace, compiled otherwise - the distance and Δ arrive as floats, 1 − t and
        // the pulled-back t stay in the register, and of each point's three products only some are stored before the sum.
        // Original: Engine.dll not exported: FUN_1048d930 [HP3 0x1048d930] (thunk 0x1030b302; the six calls of the UCollBox
        // line worker FUN_1048dbe0, 0x1048de99..0x1048dfcc)
        private static void BoxFaceHp3(float dist, float delta, Vector3 n, Vector3 start, Vector3 end, Vector3 extent,
            Vector3 boxMin, Vector3 boxMax, ref float time, ref Vector3 location, ref Vector3 hitNormal)
        {
            static float S(X87Ext v) => R(v).ToFloat();
            static bool Lt(X87Ext a, X87Ext b) => (X87Ext.Fcom(a, b) & 5) == 1;
            if (!Above(X87Ext.Fcom(F(dist), F(-0.003f)))) return;                          // [HP3 0x106758a4]
            float clamped = Less(X87Ext.Fcom(F(0f), F(dist))) ? dist : 0f;
            if (!Lt(F(clamped), R(F(delta) * F(time)))) return;
            X87Ext q = X87Ext.Div53(F(dist), F(delta));
            float t = Lt(q, F(0f)) ? 0f : q.ToFloat();
            X87Ext tex = R(F(t) * F(end.x)), tey = R(F(t) * F(end.y)), s = R(F(1f) - F(t)), ssx = R(s * F(start.x));
            float tez = S(F(t) * F(end.z)), ssy = S(s * F(start.y)), ssz = S(s * F(start.z));
            X87Ext nx = R(F(n.x) * F(0.001f)), ny = R(F(n.y) * F(0.001f));
            float px = S(F(S(ssx + tex)) - nx), py = S(R(F(ssy) + tey) - ny), pz = S(R(F(ssz) + F(tez)) - F(S(F(n.z) * F(0.001f))));
            // FUN_1048c440 [HP3 0x1048c440] with a zero gap: strictly inside the widened box
            if (!(Lt(F(boxMin.x), F(px)) && Above(X87Ext.Fcom(F(boxMax.x), F(px))) && Lt(F(boxMin.y), F(py)) && Above(X87Ext.Fcom(F(boxMax.y), F(py)))
                  && Lt(F(boxMin.z), F(pz)) && Above(X87Ext.Fcom(F(boxMax.z), F(pz)))))
                return;
            X87Ext t2 = R(F(t) - F(0.001f));
            if (Lt(t2, F(0f))) t2 = F(0f);
            time = t2.ToFloat();
            X87Ext s2 = R(F(1f) - t2);
            float lx = S(R(s2 * F(start.x)) + F(S(t2 * F(end.x)))), ly = S(F(S(s2 * F(start.y))) + F(S(t2 * F(end.y)))), lz = S(F(S(s2 * F(start.z))) + F(S(t2 * F(end.z))));
            X87Ext sup = R(R(R(F(extent.y) * F(n.y)) + R(F(extent.z) * F(n.z))) + R(F(n.x) * F(extent.x)));
            location = new Vector3(S(F(lx) - R(sup * F(n.x))), S(F(ly) - F(S(sup * F(n.y)))), S(F(lz) - F(S(sup * F(n.z)))));
            hitNormal = n;
        }

        private static Vector3 PointAt(Vector3 start, Vector3 end, float t)
        {
            float s = 1f - t;                                    // fld 1; fsub t; fstp
            return new Vector3(start.x * s + end.x * t, start.y * s + end.y * t, start.z * s + end.z * t);
        }

        // UBox::PointCheck: the box through GetCollisionBoundingBox, then the worker FUN_103fc1d0, whose owner branch is
        // LineCheck's: C = ToLocal, the extent box through C, the point through the inline TransformPointBy
        // (0x103fc2aa..0x103fc30a), the no-owner check on the local point, the hit back through MakeHit's inverse coords
        // (0x103fc383..0x103fc502).
        // Original: Engine.dll ?PointCheck@UBox@@UAEHAAUFCheckResult@@PAVAActor@@VFVector@@2K@Z [HP1 0x103FE590] [HP2 0x1040BC50]
        // Original: Engine.dll ?PointCheck@UCollBox@@UAEHAAUFCheckResult@@PAVAActor@@VFVector@@2K@Z [HP3 0x1048E100]
        // Original: not exported: FUN_1048d410 [HP3 0x1048D410] (thunk 0x10307bbc, called by UCollBox::PointCheck at 0x1048e163, by itself and by FUN_1048dbe0)
        // Original: not exported: FUN_103fc1d0 [HP1 0x103FC1D0] [HP2 0x10409A00] (UBox::PointCheck's worker: its call HP1 0x103fe5f0 via thunk 0x10302d6f, HP2 0x1040bcb0 via 0x10302d6a; also FUN_103fc980's start/end overlap checks)
        public static (bool Hit, Vector3 Location, Vector3 Normal) PointCheck(
            Vector3 point, Vector3 extent, Vector3 centre, float radius, float width,
            float height, UERotator rotation)
        {
            Vector3 half = new(radius, width != 0f ? width : radius, height);
            return PointCheck(point, extent, centre, -half, half, rotation);
        }

        public static (bool Hit, Vector3 Location, Vector3 Normal) PointCheck(
            Vector3 point, Vector3 extent, Vector3 centre, Vector3 boxLo, Vector3 boxHi,
            UERotator rotation)
        {
            ActorHit hit = PointCheckDepth(point, extent, centre, boxLo, boxHi, rotation);
            return (hit.Blocked, hit.Location, hit.Normal);
        }

        // The same check with what the worker leaves in the result's Time: the depth along the chosen normal.
        public static ActorHit PointCheckDepth(Vector3 point, Vector3 extent, Vector3 centre, Vector3 boxLo, Vector3 boxHi, UERotator rotation)
        {
            BrushCoords local = ToLocal(centre, rotation);
            Vector3 localExtent = LocalExtent(extent, local);
            Vector3 localPoint = PointBy64(point, local);
            if (!LocalPointCheck(localPoint, localExtent, boxLo, boxHi, out float depth, out Vector3 location, out Vector3 normal))
                return default;
            return MakeHit(depth, location, normal, local);
        }

        // FUN_103fc1d0's no-owner branch [HP1 0x103fc525..0x103fc7ee]: P ± Extent stored; overlap unless a side is within
        // 0.003 — the sums Min + 0.003 / Max − 0.003 stay in the register (fadd/fsub [0x1047a5e8], fcomp). Location = P
        // clamped into the box (P < Min, unordered included -> Min; else P < Max -> P; else Max). Penetration starts at
        // Max.z − Pmin.z (stored, Normal +Z); each later candidate is compared in the register against the stored value
        // (fcom; test ah,1) and stored when below: −Z, +Y, −Y, +X, −X.
        static bool LocalPointCheck(Vector3 p, Vector3 e, Vector3 lo, Vector3 hi,
            out float penetration, out Vector3 location, out Vector3 normal)
        {
            penetration = 0f;
            location = normal = Vector3.zero;
            Vector3 pMax = new(e.x + p.x, e.y + p.y, e.z + p.z);
            Vector3 pMin = new(p.x - e.x, p.y - e.y, p.z - e.z);
            X87Ext gap = F(0.003f);
            if (!Less(X87Ext.Fcom(R(F(lo.x) + gap), F(pMax.x))) || !Above(X87Ext.Fcom(R(F(hi.x) - gap), F(pMin.x)))
                || !Less(X87Ext.Fcom(R(F(lo.y) + gap), F(pMax.y))) || !Above(X87Ext.Fcom(R(F(hi.y) - gap), F(pMin.y)))
                || !Less(X87Ext.Fcom(R(F(lo.z) + gap), F(pMax.z))) || !Above(X87Ext.Fcom(R(F(hi.z) - gap), F(pMin.z))))
                return false;
            location = new Vector3(Clamp(p.x, lo.x, hi.x), Clamp(p.y, lo.y, hi.y), Clamp(p.z, lo.z, hi.z));
            penetration = hi.z - pMin.z;
            normal = new Vector3(0f, 0f, 1f);
            Choose(R(F(pMax.z) - F(lo.z)), new Vector3(0f, 0f, -1f), ref penetration, ref normal);
            Choose(R(F(hi.y) - F(pMin.y)), new Vector3(0f, 1f, 0f), ref penetration, ref normal);
            Choose(R(F(pMax.y) - F(lo.y)), new Vector3(0f, -1f, 0f), ref penetration, ref normal);
            Choose(R(F(hi.x) - F(pMin.x)), new Vector3(1f, 0f, 0f), ref penetration, ref normal);
            Choose(R(F(pMax.x) - F(lo.x)), new Vector3(-1f, 0f, 0f), ref penetration, ref normal);
            return true;
        }

        static float Clamp(float v, float min, float max) => !(v >= min) ? min : !(v >= max) ? v : max;

        private static void Choose(X87Ext candidate, Vector3 candidateNormal,
            ref float penetration, ref Vector3 normal)
        {
            if (!Less(X87Ext.Fcom(candidate, F(penetration)))) return;
            penetration = candidate.ToFloat();
            normal = candidateNormal;
        }

        // The worker's hit back to the world, both workers (0x103fcbc9-0x103fcd5d, Engine.dll.c 300101-300146): shipped
        // builds the inverse FCoords — axes transposed (FVector ctors), Origin = −(Origin.TransformVectorBy(local)) (Core
        // TransformVectorBy, unary operator-) — then Location = TransformPointBy(inverse) and Normal = TransformVectorBy(inverse),
        // both inlined. Not centre + Rᵀ·v: that is the same algebra with other roundings (1 ulp on rotated boxes, E1).
        private static ActorHit MakeHit(float time, Vector3 localLocation, Vector3 localNormal,
            in BrushCoords local)
        {
            Vector3 o = VectorBy64(local.Origin, local);
            BrushCoords inv = new()
            {
                Origin = new Vector3(-o.x, -o.y, -o.z),
                X = new Vector3(local.X.x, local.Y.x, local.Z.x),
                Y = new Vector3(local.X.y, local.Y.y, local.Z.y),
                Z = new Vector3(local.X.z, local.Y.z, local.Z.z),
            };
            return new ActorHit(true, time, PointBy64(localLocation, inv), VectorBy64(localNormal, inv));
        }

        // PC64 register chains of TransformPointBy / TransformVectorBy (game logic: appEnableFastMath(0)): each difference,
        // product and sum rounds at 64 bits, ((x·A.x + y·A.y) + z·A.z), one fstp dword per component — the PC64 rows of
        // BrushCoords (same chain; exact double paths first, the register otherwise).
        static Vector3 PointBy64(Vector3 p, in BrushCoords c)
            => new(BrushCoords.PointRow64(p, c.Origin, c.X), BrushCoords.PointRow64(p, c.Origin, c.Y),
                   BrushCoords.PointRow64(p, c.Origin, c.Z));
        static Vector3 VectorBy64(Vector3 v, in BrushCoords c)
            => new(BrushCoords.VectorRow64(v, c.X), BrushCoords.VectorRow64(v, c.Y), BrushCoords.VectorRow64(v, c.Z));
    }

    // FCollisionHash replica (Engine.dll FCollisionHash, UnActCol.cpp): the exact
    // candidate ORDER machinery of the shipped collision hash, minus the random
    // bucket tables. Shipped buckets = HashX[ix]^HashY[iy]^HashZ[iz] where the
    // tables are appRand()-shuffled permutations (ctor, Engine.dll.c:70909) —
    // runtime-random, so no ORDER-visible behavior can depend on them: chain
    // membership is filtered by the exact packed cell id, so keying chains by the
    // (ix,iy,iz) triple is order-equivalent (the only shipped deviation is a
    // bucket collision between two ALIASING packed ids — indices ≥ 0x100, i.e.
    // |coord| beyond ~32k, unreachable in real maps and geometry-filtered anyway).
    // Order-relevant semantics, all from the shipped bodies:
    //   AddActor (49171): one link PREPENDED per extent cell, x outer / y middle
    //     / z inner; skips bDeleteMe actors.
    //   RemoveActor (7832): unlinks the actor from the extent cells at its
    //     CURRENT location (remaining links keep chain order).
    //   ActorEncroachmentCheck (12460): visits the query extent cells x outer /
    //     y middle / z inner, walks each chain head-first, and dedups actors via
    //     CollisionTag — the tag is set on FIRST sight, before any filtering.
    // Cells: index = clamp(ROUND((v+32768)/256), 0, 0x3fff) per axis
    // (GetHashIndices, 11660; fistp = round-half-to-even).
    public sealed class CollisionHashReplica
    {
        private sealed class Link
        {
            public int Handle;
            public Link Next;
        }

        private readonly Dictionary<long, Link> _cells = new();
        private readonly List<long> _occupied = new();   // scratch: the occupied cells of one walk, x/y/z order
        private int[] _visit = new int[64];   // handle -> tag of its last sight (CollisionTag)
        private readonly Dictionary<int, int> _linkCount = new();
        private int _tag;

        public static int CellIndex(float v)
        {
            // fadd/fmul -> fstp dword -> fistp (disasm 0x10364036-0x1036404b): the quotient is first
            // rounded to float and only then to an integer. fistp of NaN, ±inf or a value outside int32 stores the integer
            // indefinite 0x80000000, which the signed `jge` (0x10364053) clamps to 0 (.NET's cast would saturate +inf to
            // int.MaxValue -> 0x3fff).
            double r = Math.Round((float)(((double)v + 32768.0) * 0.00390625), MidpointRounding.ToEven);
            int i = r >= -2147483648.0 && r < 2147483648.0 ? (int)r : int.MinValue;
            return i < 0 ? 0 : i > 0x3fff ? 0x3fff : i;
        }

        private static long Key(int ix, int iy, int iz) => ((long)iz << 28) | ((long)iy << 14) | (uint)ix;

        public int LinkCount(int handle) => _linkCount.TryGetValue(handle, out int n) ? n : 0;

        public void Add(int handle, Vector3 boxMin, Vector3 boxMax)
        {
            int x0 = CellIndex(boxMin.x), x1 = CellIndex(boxMax.x);
            int y0 = CellIndex(boxMin.y), y1 = CellIndex(boxMax.y);
            int z0 = CellIndex(boxMin.z), z1 = CellIndex(boxMax.z);
            for (int ix = x0; ix <= x1; ix++)
                for (int iy = y0; iy <= y1; iy++)
                    for (int iz = z0; iz <= z1; iz++)
                    {
                        long key = Key(ix, iy, iz);
                        _cells.TryGetValue(key, out Link head);
                        _cells[key] = new Link { Handle = handle, Next = head };
                        _linkCount.TryGetValue(handle, out int n);
                        _linkCount[handle] = n + 1;
                    }
        }

        public void Remove(int handle, Vector3 boxMin, Vector3 boxMax)
        {
            int x0 = CellIndex(boxMin.x), x1 = CellIndex(boxMax.x);
            int y0 = CellIndex(boxMin.y), y1 = CellIndex(boxMax.y);
            int z0 = CellIndex(boxMin.z), z1 = CellIndex(boxMax.z);
            for (int ix = x0; ix <= x1; ix++)
                for (int iy = y0; iy <= y1; iy++)
                    for (int iz = z0; iz <= z1; iz++)
                    {
                        long key = Key(ix, iy, iz);
                        if (!_cells.TryGetValue(key, out Link head)) continue;
                        Link prev = null;
                        for (Link link = head; link is not null; link = link.Next)
                        {
                            if (link.Handle != handle) { prev = link; continue; }
                            if (prev is null) head = link.Next; else prev.Next = link.Next;
                            _linkCount[handle] = _linkCount[handle] - 1;
                        }
                        if (head is null) _cells.Remove(key); else _cells[key] = head;
                    }
        }

        // FCollisionHash::RemoveActor's bSweepAll=TRUE branch: walk EVERY bucket and
        // unlink every link for this handle, regardless of where the actor's current
        // extent says it should be. Shipped sweeps all 0x4000 buckets; the replica's
        // cell dictionary IS that bucket set, so "all cells" is the same walk.
        //
        // This variant exists because the extent-based Remove above can only find
        // links the CURRENT extent covers — an actor moved without a rehash leaves
        // links behind, and shipped's destroy path cleans them up silently rather
        // than failing. Used by destroy and by tearing the whole hash down.
        public void RemoveAll(int handle)
        {
            // Iterate a key SNAPSHOT: the loop both rewrites and drops cells, and
            // mutating the dictionary under its own enumerator is not portable
            // across the runtimes this package targets (netstandard2.1).
            var keys = new List<long>(_cells.Keys);
            foreach (long key in keys)
            {
                if (!_cells.TryGetValue(key, out Link head)) continue;
                Link prev = null;
                for (Link link = head; link is not null; link = link.Next)
                {
                    if (link.Handle != handle) { prev = link; continue; }
                    if (prev is null) head = link.Next; else prev.Next = link.Next;
                    _linkCount[handle] = _linkCount[handle] - 1;
                }
                if (head is null) _cells.Remove(key); else _cells[key] = head;
            }
        }

        // The encroachment cell walk: ordered, first-visit-deduped handles. The
        // caller applies the shipped per-candidate filters (brush/static skip,
        // self skip, geometry) IN this order — they drop entries, never reorder.
        public List<int> EncroachmentCandidates(Vector3 boxMin, Vector3 boxMax)
            => EncroachmentCandidates(boxMin, boxMax, new List<int>());

        // The same walk into the caller's list (cleared first): a caller that finishes with the list before the next
        // walk reuses one list instead of a new one per call.
        public List<int> EncroachmentCandidates(Vector3 boxMin, Vector3 boxMax, List<int> ordered)
        {
            ordered.Clear();
            int x0 = CellIndex(boxMin.x), x1 = CellIndex(boxMax.x);
            int y0 = CellIndex(boxMin.y), y1 = CellIndex(boxMax.y);
            int z0 = CellIndex(boxMin.z), z1 = CellIndex(boxMax.z);
            _tag++;
            // A box of more cells than are occupied: visit the occupied cells inside it in the same x/y/z order. Empty
            // cells add nothing, so the list is the same, and the cost no longer grows with the box: a script Move of
            // millions of units (HP1 ChocolateFrog.PickingUp, Jellybean.killbean: distance / (time left / delta), with
            // about 1e-8 s left on the 15th tick at 60 Hz) spans up to 0x4000 cells per axis and froze the game.
            if ((long)(x1 - x0 + 1) * (y1 - y0 + 1) * (z1 - z0 + 1) > _cells.Count)
            {
                _occupied.Clear();
                foreach (long key in _cells.Keys)
                {
                    int ix = (int)(key & 0x3fff), iy = (int)(key >> 14 & 0x3fff), iz = (int)(key >> 28);
                    if (ix >= x0 && ix <= x1 && iy >= y0 && iy <= y1 && iz >= z0 && iz <= z1)
                        _occupied.Add(((long)ix << 28) | ((long)iy << 14) | (uint)iz);
                }
                _occupied.Sort();
                foreach (long cell in _occupied)
                    VisitCell(_cells[Key((int)(cell >> 28), (int)(cell >> 14 & 0x3fff), (int)(cell & 0x3fff))], ordered);
                return ordered;
            }
            for (int ix = x0; ix <= x1; ix++)
                for (int iy = y0; iy <= y1; iy++)
                    for (int iz = z0; iz <= z1; iz++)
                        if (_cells.TryGetValue(Key(ix, iy, iz), out Link head)) VisitCell(head, ordered);
            return ordered;
        }

        // One cell's chain, head first; a handle already seen in this walk is skipped.
        private void VisitCell(Link head, List<int> ordered)
        {
            for (Link link = head; link is not null; link = link.Next)
            {
                int h = link.Handle;
                if ((uint)h >= (uint)_visit.Length)
                    Array.Resize(ref _visit, Math.Max(h + 1, _visit.Length * 2));
                if (_visit[h] == _tag) continue;
                _visit[h] = _tag;
                ordered.Add(h);
            }
        }
    }

    // Which shipped UPrimitive an actor collides with — the faithful model of the
    // VIRTUAL GetPrimitive. Every collision consumer resolves IDENTITY here (hash
    // extent box, the MoveActor sweep, both trace paths, encroachment); the
    // ad-hoc tests ("Brush != null", "IsA(Mover)", "CollideType == 3")
    // would disagree with each other and with shipped.
    // Operations: UBox::PointCheck (ActorBoxTrace.PointCheck) and
    // UOrientedCylinder::PointCheck (ActorOrientedCylinder.PointCheckHit) are
    // ported and used by the encroachment path (UELevelRuntime, ocyl_point_oracle).
    //   ABrush::GetPrimitive (Engine.dll.c:34623-34627): a non-NULL Brush wins
    //     REGARDLESS of CollideType; only a NULL Brush falls back to AActor's.
    //   AActor::GetPrimitive (113093-113104): CollideType 3 prefers Mesh, THEN
    //     Brush; otherwise (and when CollideType 3 has neither) it returns the
    //     engine singleton — 1 = UOrientedCylinder, 2 = UBox, anything else the
    //     plain UPrimitive cylinder. Note CollideType 3 without mesh/brush lands
    //     on the cylinder, because 3 is neither 1 nor 2.
    public enum UEPrimitiveKind { Cylinder, OrientedCylinder, Box, Mesh, Brush }

    public static class UEPrimitive
    {
        public static UEPrimitiveKind Resolve(UEObject actor)
        {
            // ABrush::GetPrimitive overrides the whole CollideType dispatch.
            if (UEBlocking.IsBrush(actor)) return UEPrimitiveKind.Brush;
            int collideType = actor.GetI(PK.CollideType);
            if (collideType == 3)
            {
                if (actor.GetProp(PK.Mesh) is UEResourceRef) return UEPrimitiveKind.Mesh;
                if (actor.GetProp(PK.Brush) is not null) return UEPrimitiveKind.Brush;
            }
            if (collideType == 1) return UEPrimitiveKind.OrientedCylinder;
            if (collideType == 2) return UEPrimitiveKind.Box;
            // HP2 adds CT_AlignedOvalCylinder (4) and CT_OrientedOvalCylinder (5): AActor::GetPrimitive's jump table
            // [HP2 0x10381614..0x10381654] returns UEngine+0x48 / +0x4c, the UAlignedOvalCylinder / UOrientedOvalCylinder
            // UEngine::Init creates [HP2 0x1039b4b9 / 0x1039b513] (UBox moves to +0x50); HP1 takes both as the cylinder.
            if (collideType is 4 or 5)
                UEGameProfile.Stop(UEEdition.Game.HP2, $"the oval cylinder primitive of CollideType {collideType} (UAlignedOvalCylinder / UOrientedOvalCylinder: HP2-only bodies)");
            return UEPrimitiveKind.Cylinder;
        }
    }

    // The UMesh fields feeding the collision-hash extent box (read from the .u by
    // the frontend's package layer, consumed by HashBoxes.Mesh). Plain class, not
    // a positional record: the netstandard2.1 profile lacks IsExternalInit;
    // ToString keeps the record rendering byte-for-byte.
    public sealed class Hp1MeshHashFields
    {
        public Vector3 BoundMin { get; }
        public Vector3 BoundMax { get; }
        public Vector3 Scale { get; }
        public Vector3 Origin { get; }
        public int RotPitch { get; }
        public int RotYaw { get; }
        public int RotRoll { get; }

        public Hp1MeshHashFields(Vector3 BoundMin, Vector3 BoundMax, Vector3 Scale,
            Vector3 Origin, int RotPitch, int RotYaw, int RotRoll)
        {
            this.BoundMin = BoundMin;
            this.BoundMax = BoundMax;
            this.Scale = Scale;
            this.Origin = Origin;
            this.RotPitch = RotPitch;
            this.RotYaw = RotYaw;
            this.RotRoll = RotRoll;
        }

        public override string ToString()
            => $"Hp1MeshHashFields {{ BoundMin = {BoundMin}, BoundMax = {BoundMax}, "
                + $"Scale = {Scale}, Origin = {Origin}, RotPitch = {RotPitch}, "
                + $"RotYaw = {RotYaw}, RotRoll = {RotRoll} }}";
    }

    // The hash-extent bounding boxes (GetActorExtent → GetPrimitive vtable +0xa4
    // → GetCollisionBoundingBox vtable +0x60), per shipped primitive:
    //   UPrimitive (24136-ish, body 92136): the cylinder AABB — every actor whose
    //     CollideType (+0x1d8) is not 3-with-mesh/brush, including the CT 1/2
    //     UOrientedCylinder/UBox engine singletons (neither overrides the box).
    //   UModel (Ghidra's "UBoxPrim", 14613): the serialized brush FBox corners
    //     through the actor's ToWorld coords (vtable +0x9c), re-AABBed.
    //   UMesh (33473): (Bound − MeshOrigin) · DrawScale·MeshScale per axis, then
    //     FBox::TransformBy((GMath.Unit /= RotOrigin /= Rotation, Origin =
    //     Location + PrePivot).Transpose()).
    public static class HashBoxes
    {
        public static (Vector3 Min, Vector3 Max) Cylinder(Vector3 location, float radius, float height, float zoff)
        {
            float z = location.z + zoff;
            return (new Vector3(location.x - radius, location.y - radius, z - height),
                    new Vector3(location.x + radius, location.y + radius, z + height));
        }

        // FBox::TransformBy(FCoords): the 8 corners (x outer, z inner) through the inline TransformPointBy (the differences
        // and the rows in the register: BrushCoords.TransformPoint), accumulated by FBox::operator+= [HP1 Core
        // 0x1011c0aa..0x1011c138]: the first corner is Min and Max; then Min takes a corner only when greater than it
        // (fcomp; test ah,0x41), Max when less than it or unordered (test ah,1), so of two equal values (+0 and −0) the
        // first stays.
        // Original: Core.dll ?TransformBy@FBox@@QBE?AV1@ABVFCoords@@@Z [HP1 0x1011BFA0]
        public static (Vector3 Min, Vector3 Max) TransformedBox(Vector3 boxMin, Vector3 boxMax, in BrushCoords coords)
        {
            Vector3 min = default, max = default;
            bool first = true;
            for (int cx = 0; cx < 2; cx++)
                for (int cy = 0; cy < 2; cy++)
                    for (int cz = 0; cz < 2; cz++)
                    {
                        var corner = new Vector3(cx == 0 ? boxMin.x : boxMax.x,
                            cy == 0 ? boxMin.y : boxMax.y, cz == 0 ? boxMin.z : boxMax.z);
                        Vector3 p = coords.TransformPoint(corner);
                        if (first) { min = p; max = p; first = false; continue; }
                        min = new Vector3(Lo(min.x, p.x), Lo(min.y, p.y), Lo(min.z, p.z));
                        max = new Vector3(Hi(max.x, p.x), Hi(max.y, p.y), Hi(max.z, p.z));
                    }
            return (min, max);
        }

        static float Lo(float min, float p) => min > p ? p : min;
        static float Hi(float max, float p) => !(max >= p) ? p : max;

        // FCoords::Transpose (Core): axes become columns, the origin becomes
        // -Origin.TransformVectorBy(this) — UMesh::GetCollisionBoundingBox builds
        // exactly this inline (0x103bb0e0 tail) before FBox::TransformBy.
        public static BrushCoords Transpose(in BrushCoords c)
        {
            Vector3 o = c.TransformVector(c.Origin);
            return new BrushCoords
            {
                Origin = new Vector3(-o.x, -o.y, -o.z),
                X = new Vector3(c.X.x, c.Y.x, c.Z.x),
                Y = new Vector3(c.X.y, c.Y.y, c.Z.y),
                Z = new Vector3(c.X.z, c.Y.z, c.Z.z),
            };
        }

        // The base AActor::ToWorld (body 0x1031be20, non-brush actors): the GMath
        // identity translated by -Location and rotated by the FULL Rotation
        // (pitch/yaw/roll from the sin table; the body reads +0xfc..+0x110 and
        // nothing else — no PrePivot). UOrientedCylinder/UBox::
        // GetCollisionBoundingBox push their local ±(R, W, H) box corners through
        // these coords (checked by running the real bodies against this).
        public static (Vector3 Min, Vector3 Max) OrientedLocalBox(float rx, float ry, float h,
            Vector3 location, int pitch, int yaw, int roll)
        {
            BrushCoords c = BrushCoords.Identity;
            c.Origin -= location;
            c.MulRotator(pitch, yaw, roll);
            return TransformedBox(new Vector3(-rx, -ry, -h), new Vector3(rx, ry, h), c);
        }

        // UMesh::GetCollisionBoundingBox(Owner, 1), the world branch [HP1 0x103b85ce..0x103b873f]: the local box
        // (CylinderExtent.MeshLocalBox), C = GMath.UnitCoords /= RotOrigin /= Owner.Rotation (Core operator/=(FRotator)),
        // C.Origin = Location + PrePivot (fadd, stored), then FBox::TransformBy(C.Transpose()) — the transposed axes by three
        // FVector constructors, the origin −(C.Origin.TransformVectorBy(C)). The slot of UMesh and ULodMesh (image vtables).
        // Original: Engine.dll ?GetCollisionBoundingBox@UMesh@@UBE?AVFBox@@PBVAActor@@_N@Z [HP1 0x103B84D0]
        public static (Vector3 Min, Vector3 Max) Mesh(Vector3 boundMin, Vector3 boundMax,
            Vector3 meshScale, Vector3 meshOrigin, int rotPitch, int rotYaw, int rotRoll,
            float drawScale, Vector3 location, Vector3 prePivot, int pitch, int yaw, int roll)
        {
            (Vector3 localMin, Vector3 localMax) = CylinderExtent.MeshLocalBox(boundMin, boundMax, meshScale, meshOrigin, drawScale);
            BrushCoords c = BrushCoords.Identity;
            c.DivRotator(rotPitch, rotYaw, rotRoll);
            c.DivRotator(pitch, yaw, roll);
            c.Origin = new Vector3(location.x + prePivot.x, location.y + prePivot.y, location.z + prePivot.z);
            return TransformedBox(localMin, localMax, Transpose(c));
        }

        // FBox::FBox(const FBox&, const FCoords&): the box's sides along C's axes — d = Max − Min in the register, d·A stored —
        // and the origin ((Min.y·Y.x + Min.x·X.x) + Min.z·Z.x) + O.x, ((X.y·Min.x + Z.y·Min.z) + Y.y·Min.y) + O.y,
        // ((X.z·Min.x + Z.z·Min.z) + Y.z·Min.y) + O.z in the register, one fstp each [HP1 Core 0x1014f189..0x1014f234];
        // Origin.x is ((Min.z·Z.x + Min.y·Y.x) + Min.x·X.x) + O.x in RU EA [RU Core 0x1014eaf2..0x1014eb09] and HP2 [HP2 Core
        // 0x101509c2..0x101509d7]. Then FBox::FBox(const FCoords&) [HP1 Core 0x1014f0c0]: Min = Max = Origin, each axis
        // component (X, Y, Z in turn) added to Max when >= 0, else (and NaN: fcomp 0; test ah,1) to Min. The body sets no
        // control word: the PC64 register in game logic, 24-bit steps inside the render window (whose caller,
        // UEWorldFrameProducer.BoxTransform24, is the same body).
        // Original: Core.dll ??0FBox@@QAE@ABV0@ABVFCoords@@@Z [HP1 0x1014F170] [HP2 0x10150950]
        public static (Vector3 Min, Vector3 Max) BoxByCoords(Vector3 min, Vector3 max, in BrushCoords c)
        {
            bool ruX = UEEdition.RuOrder || UEGameProfile.Current.Game == UEEdition.Game.HP2;
            bool pc24 = UEWorldFrameProducer.FastMathWindow;
            static X87Ext F(float v) => X87Ext.From(v);
            X87Ext R(X87Ext v) => pc24 ? X87Ext.Round24(v) : X87Ext.Round64(v);
            X87Ext dz = R(F(max.z) - F(min.z)), dy = R(F(max.y) - F(min.y)), dx = R(F(max.x) - F(min.x));
            float P(X87Ext d, float a) => R(d * F(a)).ToFloat();
            float S(float a1, float b1, float a2, float b2, float a3, float b3, float o)
                => R(R(R(R(F(a1) * F(b1)) + R(F(a2) * F(b2))) + R(F(a3) * F(b3))) + F(o)).ToFloat();
            var o = new Vector3(ruX ? S(min.z, c.Z.x, min.y, c.Y.x, min.x, c.X.x, c.Origin.x)
                    : S(min.y, c.Y.x, min.x, c.X.x, min.z, c.Z.x, c.Origin.x),
                S(c.X.y, min.x, c.Z.y, min.z, c.Y.y, min.y, c.Origin.y),
                S(c.X.z, min.x, c.Z.z, min.z, c.Y.z, min.y, c.Origin.z));
            Vector3[] axes =
            {
            new(P(dx, c.X.x), P(dx, c.X.y), P(dx, c.X.z)),
            new(P(dy, c.Y.x), P(dy, c.Y.y), P(dy, c.Y.z)),
            new(P(dz, c.Z.x), P(dz, c.Z.y), P(dz, c.Z.z)),
        };
            float nx = o.x, ny = o.y, nz = o.z, xx = o.x, xy = o.y, xz = o.z;
            static void Add(float v, ref float mx, ref float mn) { if (v >= 0f) mx = v + mx; else mn = v + mn; }
            foreach (Vector3 a in axes) { Add(a.x, ref xx, ref nx); Add(a.y, ref xy, ref ny); Add(a.z, ref xz, ref nz); }
            return (new Vector3(nx, ny, nz), new Vector3(xx, xy, xz));
        }
    }

    // AActor::GetCylinderExtent (body 0x1037a900, thunk 0x103028d3; Engine.dll.c:67016-67062):
    // the ACTOR EXTENT for probes, FindSpot and encroachment candidates. Non-virtual, with its own
    // dispatch:
    //   CollideType 3 and Mesh (+0x164) -> Mesh->vtable[+0x64] = GetCollisionExtent;
    //   CollideType 3, Mesh NULL, Brush (+0x168) -> Brush->vtable[+0x64];
    //   CollideType 2 -> (R, W != 0 ? W : R, H)   (W = CollisionWidth +0x1d0);
    //   otherwise (including CT 3 with neither mesh nor brush) -> (R, R, H).
    // Slot +0x64 per the shipped image vtable: UMesh/ULodMesh/USkeletalMesh ->
    // UMesh::GetCollisionExtent 0x103b8820; UModel -> "UBoxPrim"::GetCollisionExtent 0x103fea90
    // (the slots were checked against the shipped image).
    // Both bodies take componentwise max(−Min, Max) of the LOCAL box:
    //   UMesh: box = GetCollisionBoundingBox(Owner, bVisual=0) (vtable +0x60, `push 0` @0x103b882b),
    //     the branch without rotation and Location; UMesh 0x103b84d0 and USkeletalMesh 0x1041b8b0
    //     are the same machine code (Bound − Origin)·DrawScale·Scale, see MeshLocalBox;
    //   UModel: box = the model's own UPrimitive::BoundingBox (+0x28..+0x3c) untransformed
    //     (0x103fea93-0x103feae4).
    // The max choice is `fcom` with a C0 test: when −Min < Max (or unordered) Max is taken,
    // otherwise −Min.
    public static class CylinderExtent
    {
        static float Pick(float min, float max)
        {
            float neg = -min;
            return !(neg >= max) ? max : neg;
        }

        public static Vector3 FromLocalBox(Vector3 min, Vector3 max)
            => new(Pick(min.x, max.x), Pick(min.y, max.y), Pick(min.z, max.z));

        // GetCollisionBoundingBox(Owner, 0), the local box: UMesh [HP1 0x103b84e1..0x103b85c6] (UMesh and ULodMesh) and
        // USkeletalMesh [HP1 0x1041b8fc..0x1041b9f2] are the same instructions (the decompile of the skeletal one misorders
        // its products): sx = f32(DS·Scale.x), sy = f32(DS·Scale.y), DS·Scale.z kept in the register; Bound.x − Origin.x
        // kept in the register, .y and .z stored to float; every product stored. The box UBox::LineCheck/PointCheck get from
        // a mesh primitive, UMesh::GetCollisionExtent's input, and GetRenderExtent's for a vertex mesh. The body sets no
        // control word: the PC64 register in game logic, 24-bit steps inside the render window.
        // Original: Engine.dll ?GetCollisionBoundingBox@UMesh@@UBE?AVFBox@@PBVAActor@@_N@Z [HP1 0x103B84D0]
        // Original: Engine.dll ?GetCollisionBoundingBox@USkeletalMesh@@UBE?AVFBox@@PBVAActor@@_N@Z [HP1 0x1041B8B0]
        public static (Vector3 Min, Vector3 Max) MeshLocalBox(Vector3 boundMin, Vector3 boundMax,
            Vector3 scale, Vector3 origin, float drawScale)
        {
            float sx = drawScale * scale.x, sy = drawScale * scale.y;
            if (UEWorldFrameProducer.FastMathWindow)
            {
                float sz24 = drawScale * scale.z;
                Vector3 C24(Vector3 b) => new((b.x - origin.x) * sx, (b.y - origin.y) * sy, (b.z - origin.z) * sz24);
                return (C24(boundMin), C24(boundMax));
            }
            static X87Ext F(float v) => X87Ext.From(v);
            X87Ext sz = X87Ext.Round64(F(drawScale) * F(scale.z));
            Vector3 C(Vector3 b) => new(X87Ext.Round64(X87Ext.Round64(F(b.x) - F(origin.x)) * F(sx)).ToFloat(),
                (b.y - origin.y) * sy, X87Ext.Round64(F(b.z - origin.z) * sz).ToFloat());
            return (C(boundMin), C(boundMax));
        }
    }

    // ULevel::FindSpot (vtable 0xb4, body 0x103a9690) + the AdjustSpot push math
    // (vtable 0xb8, body 0x103a9570) — the spawn/teleport "slide out of solid"
    // orchestration, ported from the Engine.dll disasm (RE notes:
    // checked by running the
    // REAL bodies with scripted probe stubs against this class). The probes are
    // injected: pointFree = SinglePointCheck==1 (world-only at both shipped call
    // sites — bActors=0), adjustSpot = AdjustSpot (probe + push). Doubles mirror
    // the x87-extended intermediates; (float) casts sit exactly where the shipped
    // code spills to a dword slot.
    public static class FindSpotMath
    {
        public delegate void AdjustProc(ref Vector3 spot, Vector3 tryPoint, float adjust);

        // AdjustSpot push (0x103a95d3-0x103a963a), applied when Hit.Time < 1.0f:
        // spot += Normal * Adjust * (1.05f - Time). X/Y round (1.05-T)*N and then
        // *Adjust to float at each step (fstp dword); the Z chain stays on the
        // x87 stack and rounds ONCE at the final add.
        public static Vector3 AdjustSpotPush(Vector3 spot, float hitTime, Vector3 hitNormal, float adjust)
        {
            double c = 1.05f - (double)hitTime;
            float tx = (float)(c * hitNormal.x);
            float ty = (float)(c * hitNormal.y);
            float ux = (float)(tx * (double)adjust);
            float uy = (float)(ty * (double)adjust);
            return new Vector3(
                (float)(ux + (double)spot.x),
                (float)(uy + (double)spot.y),
                (float)(c * hitNormal.z * adjust + spot.z));
        }

        // FindSpot orchestration. Returns true = spot found (location updated to
        // the possibly-nudged spot); false = will not fit. tryCurrent is the 4th
        // shipped arg: SpawnActor passes 1 (direct probe first), FarMoveActor 0.
        public static bool FindSpot(Vector3 extent, ref Vector3 location, bool tryCurrent,
            Func<Vector3, bool> pointFree, AdjustProc adjustSpot)
        {
            if (extent.x == 0f && extent.y == 0f && extent.z == 0f)
                return pointFree(location);
            if (tryCurrent && pointFree(location))
                return true;

            Vector3 spot = location;
            // size = appSqrt((Ez²+Ey²)+Ex²) — appSqrt is a bare fsqrt; the +2.0f
            // add runs on the still-extended root before the float store
            // (0x103a98b5-0x103a98cc).
            double size = Math.Sqrt(((double)extent.z * extent.z + (double)extent.y * extent.y)
                + (double)extent.x * extent.x);
            float diagAdjust = (float)(size + 2.0f);

            for (int i = -1; i < 2; i += 2)
            {
                // X/Y spill i*E to float before the add (fstp @0x103a98f2 /
                // 0x103a993e); Z keeps the product extended — one rounding
                // (fmul @0x103a9977, no spill). spot is re-read after every call:
                // AdjustSpot mutates it in place.
                adjustSpot(ref spot, new Vector3(
                    (float)((float)(i * (double)extent.x) + (double)spot.x), spot.y, spot.z), extent.x);
                adjustSpot(ref spot, new Vector3(
                    spot.x, (float)((float)(i * (double)extent.y) + (double)spot.y), spot.z), extent.y);
                adjustSpot(ref spot, new Vector3(
                    spot.x, spot.y, (float)(i * (double)extent.z + spot.z)), extent.z);
            }
            if (pointFree(spot))
            {
                location = spot;
                return true;
            }

            // Corner diagonals (0x103a9ac3-0x103a9af2): a separate compilation
            // site — ALL THREE components are extended products with a single
            // rounding. x sign outer, z sign inner; Adjust = float(size + 2.0f).
            for (int i = -1; i < 2; i += 2)
                for (int j = -1; j < 2; j += 2)
                    for (int k = -1; k < 2; k += 2)
                        adjustSpot(ref spot, new Vector3(
                            (float)(i * (double)extent.x + spot.x),
                            (float)(spot.y + j * (double)extent.y),
                            (float)(spot.z + k * (double)extent.z)), diagAdjust);

            // Distance gate (0x103a9b42-0x103a9ba7): per-component float subs,
            // SizeSquared = (x²+y²)+z² extended with one rounding each, then
            // ext2 * 1.5 (DOUBLE constant @0x104770e0, extended mul) vs dist2.
            float dx = (float)((double)spot.x - location.x);
            float dy = (float)((double)spot.y - location.y);
            float dz = (float)((double)spot.z - location.z);
            float dist2 = (float)(((double)dx * dx + (double)dy * dy) + (double)dz * dz);
            float ext2 = (float)(((double)extent.x * extent.x + (double)extent.y * extent.y)
                + (double)extent.z * extent.z);
            // `fcompp; test ah,1; je` go on (0x103a9ba0..0x103a9ba7) [HP2 0x103b3615, same mask]: below or unordered
            // (a NaN location) returns 0.
            if (!((double)ext2 * 1.5 >= dist2))
                return false;
            if (pointFree(spot))
            {
                location = spot;
                return true;
            }
            return false;
        }
    }
}
