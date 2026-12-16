// HP3 (D-93): UFluidSurfacePrimitive, the collision primitive AFluidSurfaceInfo::GetPrimitive [HP3 0x104116c0] hands out:
// the fluid's local bounding box (AFluidSurfaceInfo +0x4b8, UE2FluidSurface.FluidBoundingBox) in the actor's frame.
// Source: HP3 Engine.dll / Core.dll disassembly (Russian EA release), x87 at PC53 like the other HP3 primitives.
using System;
using System.Collections.Generic;
using HP1.Core;
using HP1.UEScript.Render;
using Vector3 = HP1.UEScript.UEVector;
using X53 = HP1.Core.X53;

namespace HP1.UEScript
{
    public sealed class UEHp3FluidSurfacePrimitive : UEOctreePrimitive, IUEHp3UseCylinderCollision
    {
        readonly Func<UE2FluidSurface> _fluid;   // this+0x58 FluidInfo's native state (PostLoad / Spawned made it)
        readonly UEObject _info;
        public UEHp3FluidSurfacePrimitive(UEObject info, Func<UE2FluidSurface> fluid) { _info = info; _fluid = fluid; }

        static X53 X(float v) => X53.From(v);
        static X53 R(X53 v) => X53.Round53(v);
        static float F(X53 v) => X53.Round53(v).ToFloat();
        static FBox Box(Vector3 min, Vector3 max) => new FBox { Min = min, Max = max, IsValid = 1 };   // Core ??0FBox@@QAE@ABVFVector@@0@Z

        // Original: Engine.dll ?UseCylinderCollision@UFluidSurfacePrimitive@@UAEHPBVAActor@@@Z [HP3 0x1040e100]
        public bool UseCylinderCollision(UEOctreeActor owner) => false;

        // Original: Engine.dll ?ToLocal@AActor@@UBE?AVFCoords@@XZ [HP3 0x10321470] (AActor vtable +0xac): GMath.UnitCoords /
        // Rotation / Location (Core ??KFCoords@@QBE?AV0@ABVFVector@@@Z [HP3 0x10107540]: Origin + Point).
        static FCoords ToLocal(UEOctreeActor a)
        {
            FCoords c = UE2Math.Div(UE2Math.Unit, a.Rotation);
            c.Origin = new Vector3(F(X(c.Origin.x) + X(a.Location.x)), F(X(c.Origin.y) + X(a.Location.y)), F(X(c.Origin.z) + X(a.Location.z)));
            return c;
        }

        // Original: Engine.dll ?ToWorld@AActor@@UBE?AVFCoords@@XZ [HP3 0x103214c0] (AActor vtable +0xb0): GMath.UnitCoords *
        // Location (Core ??DFCoords@@QBE?AV0@ABVFVector@@@Z [HP3 0x10107170]: Origin - Point) * Rotation.
        static FCoords ToWorld(UEOctreeActor a)
        {
            FCoords c = UE2Math.Unit;
            c.Origin = new Vector3(F(X(0f) - X(a.Location.x)), F(X(0f) - X(a.Location.y)), F(X(0f) - X(a.Location.z)));
            return UE2Math.Mul(c, a.Rotation);
        }

        FBox FluidBox => (_fluid() ?? throw new InvalidOperationException($"{_info.GetProp("Name")}: a FluidSurfaceInfo never PostLoaded / Spawned")).FluidBoundingBox;

        // Original: Engine.dll ?GetCollisionBoundingBox@UFluidSurfacePrimitive@@UBE?AVFBox@@PBVAActor@@@Z [HP3 0x1040e120]
        // FluidInfo->FluidBoundingBox.TransformBy(Owner->ToWorld()).
        public override UEOctreeBox GetCollisionBoundingBox(UEOctreeActor owner)
        {
            FBox b = UE2Math.TransformBy(FluidBox, ToWorld(owner));
            return new UEOctreeBox { Min = b.Min, Max = b.Max, IsValid = b.IsValid != 0 };
        }

        // Original: Engine.dll ?PointCheck@UFluidSurfacePrimitive@@UAEHAAUFCheckResult@@PAVAActor@@VFVector@@2K@Z [HP3 0x1040de30]
        // The box (Location - Extent, Location + Extent) through Owner->ToLocal() against the fluid's box (FBox::Intersect,
        // fluid box first). A hit: Actor = FluidInfo, Normal (0, 0, 1), Location (X, Y, Z - Extent.Z); Time is not written.
        public override bool PointCheck(UEOctreeCheckResult r, UEOctreeActor owner, Vector3 l, Vector3 e, uint extraNodeFlags)
        {
            var max = new Vector3(F(X(l.x) + X(e.x)), F(X(l.y) + X(e.y)), F(X(l.z) + X(e.z)));
            var min = new Vector3(F(X(l.x) - X(e.x)), F(X(l.y) - X(e.y)), F(X(l.z) - X(e.z)));
            if (!UE2Math.Intersect(FluidBox, UE2Math.TransformBy(Box(min, max), ToLocal(owner)))) return false;
            r.Actor = owner;
            r.Normal = new Vector3(0f, 0f, 1f);
            r.Location = new Vector3(l.x, l.y, min.z);
            return true;
        }

        // Original: Engine.dll ?LineCheck@UFluidSurfacePrimitive@@UAEHAAUFCheckResult@@PAVAActor@@VFVector@@22KK@Z [HP3 0x1040ea30]
        // Start, End and the extent's box through Owner->WorldToLocal() (vtable +0xb8), FLineExtentBoxIntersection against the
        // fluid's box; a hit's Location back through Owner->LocalToWorld() (vtable +0xb4), its Normal stays the local one.
        // Item (+0x28) = 0, Material (+0x2c) = the FluidInfo's Skins(0) (+0x284) or NULL.
        public override bool LineCheck(UEOctreeCheckResult r, UEOctreeActor owner, Vector3 end, Vector3 start, Vector3 extent, uint extraNodeFlags, uint traceFlags)
        {
            if (owner.Obj is not null && !ReferenceEquals(owner.Obj, _info)) throw new InvalidOperationException("FluidInfo==Owner (UnFluidSurface.cpp 0x30)");
            float[] w2l = UEHp3Matrix.WorldToLocal(owner);
            Vector3 localExtent = default;
            if (extent.x != 0f || extent.y != 0f || extent.z != 0f)   // Core ?IsZero@FVector@@QBEHXZ
            {
                var neg = new Vector3(F(X(extent.x) * X(-1f)), F(X(extent.y) * X(-1f)), F(X(extent.z) * X(-1f)));
                localExtent = UEHp3CoreMath.GetExtent(UEHp3CoreMath.TransformBy(neg, extent, w2l));
            }
            Vector3 ls = UEHp3Matrix.Transform(start, 1f, w2l), le = UEHp3Matrix.Transform(end, 1f, w2l);
            if (!LineExtentBoxIntersection(FluidBox, ls, le, localExtent, out Vector3 hitLocation, out Vector3 hitNormal, out float hitTime)) return false;
            r.Actor = owner;
            r.Item = 0;
            r.Location = UEHp3Matrix.Transform(hitLocation, 1f, UEHp3Matrix.LocalToWorld(owner));
            r.Material = owner.Obj?.GetProp("Skins") is List<object> { Count: > 0 } skins ? skins[0] : null;
            r.Normal = hitNormal;
            r.Time = hitTime;
            return true;
        }

        // Original: Core.dll ?FLineExtentBoxIntersection@@YAHABVFBox@@ABVFVector@@11AAV2@2AAM@Z [HP3 0x10133a10]
        // The box grown by the extent and the direction are stored floats; the x and z entry times stay in the register, the
        // y one is stored. The normal starts (1, 1, 1) and an axis entered from below gets -1.
        public static bool LineExtentBoxIntersection(FBox box, Vector3 s, Vector3 e, Vector3 ext, out Vector3 hitLocation, out Vector3 hitNormal, out float hitTime)
        {
            hitLocation = default; hitNormal = default; hitTime = 0f;
            Vector3 max = new(F(X(box.Max.x) + X(ext.x)), F(X(box.Max.y) + X(ext.y)), F(X(box.Max.z) + X(ext.z)));
            Vector3 min = new(F(X(box.Min.x) - X(ext.x)), F(X(box.Min.y) - X(ext.y)), F(X(box.Min.z) - X(ext.z)));
            Vector3 d = new(F(X(e.x) - X(s.x)), F(X(e.y) - X(s.y)), F(X(e.z) - X(s.z)));
            // fcomp + test ah: Below = C0 alone (ordered less), AtMost = C0 or C3 or unordered (ah & 0x41 != 0)
            static bool Below(X53 a, X53 b) => (X53.Fcom(a, b) & 5) == 1;
            static bool AtMost(X53 a, X53 b) => (X53.Fcom(a, b) & 0x41) != 0;
            static bool Greater(X53 a, X53 b) => (X53.Fcom(a, b) & 0x41) == 0;
            bool inside = true;
            float nx = 1f, ny = 1f, nz = 1f;
            X53 tx;
            if (Below(X(s.x), X(min.x)))
            {
                if (!Greater(X(d.x), X(0f)) && (X53.Fcom(X(d.x), X(0f)) & 0x41) != 0x41) return false;   // jnp: d <= 0 (ordered)
                inside = false; nx = -1f; tx = X53.Div53(R(X(min.x) - X(s.x)), X(d.x));
            }
            else if (AtMost(X(s.x), X(max.x))) tx = X(0f);
            else
            {
                if ((X53.Fcom(X(d.x), X(0f)) & 1) == 0) return false;   // d >= 0 (ordered)
                inside = false; tx = X53.Div53(R(X(max.x) - X(s.x)), X(d.x));
            }
            float ty;
            if (Below(X(s.y), X(min.y)))
            {
                if (!Greater(X(d.y), X(0f)) && (X53.Fcom(X(d.y), X(0f)) & 0x41) != 0x41) return false;
                inside = false; ny = -1f; ty = X53.Div53(R(X(min.y) - X(s.y)), X(d.y)).ToFloat();
            }
            else if (AtMost(X(s.y), X(max.y))) ty = 0f;
            else
            {
                if ((X53.Fcom(X(d.y), X(0f)) & 1) == 0) return false;
                inside = false; ty = X53.Div53(R(X(max.y) - X(s.y)), X(d.y)).ToFloat();
            }
            X53 tz;
            if (Below(X(s.z), X(min.z)))
            {
                if (!Greater(X(d.z), X(0f)) && (X53.Fcom(X(d.z), X(0f)) & 0x41) != 0x41) return false;
                nz = -1f; tz = X53.Div53(R(X(min.z) - X(s.z)), X(d.z));
            }
            else if (AtMost(X(s.z), X(max.z)))
            {
                if (inside)
                {
                    hitLocation = s; hitNormal = new Vector3(0f, 0f, 1f); hitTime = 0f;
                    return true;
                }
                tz = X(0f);
            }
            else
            {
                if ((X53.Fcom(X(d.z), X(0f)) & 1) == 0) return false;
                tz = X53.Div53(R(X(max.z) - X(s.z)), X(d.z));
            }
            // [0x10133bc5]: ty against tz (ty <= tz or unordered: z), then tx against the stored time (tx greater: x)
            X53 t;
            if (AtMost(X(ty), tz)) { t = tz; hitNormal = new Vector3(0f, 0f, nz); }
            else { t = X(ty); hitNormal = new Vector3(0f, ny, 0f); }
            hitTime = t.ToFloat();
            if (Greater(tx, X(hitTime))) { hitTime = tx.ToFloat(); hitNormal = new Vector3(nx, 0f, 0f); }
            if ((X53.Fcom(X(hitTime), X(0f)) & 1) != 0) return false;                  // time < 0 or unordered
            if ((X53.Fcom(X(hitTime), X(1f)) & 0x41) is 0 or 0x41) return false;     // jp: greater or unordered
            hitLocation = new Vector3(F(R(X(d.x) * X(hitTime)) + X(s.x)), F(X(F(X(hitTime) * X(d.y))) + X(s.y)), F(X(F(X(hitTime) * X(d.z))) + X(s.z)));
            const float Slack = 0.1f;   // [HP3 Core 0x1016a4a4]
            return Below(R(X(min.x) - X(Slack)), X(hitLocation.x)) && Greater(R(X(max.x) + X(Slack)), X(hitLocation.x))
                && Below(R(X(min.y) - X(Slack)), X(hitLocation.y)) && Greater(R(X(max.y) + X(Slack)), X(hitLocation.y))
                && Below(R(X(min.z) - X(Slack)), X(hitLocation.z)) && Greater(R(X(max.z) + X(Slack)), X(hitLocation.z));
        }
    }
}
