// HP3 FConvexVolume (D-93): the box and sphere tests against a set of planes, ported from the HP3 Engine.dll
// disassembly (Russian EA release). Each test has two bodies in the original: with Core's GIsSSE set and four or more
// planes the planes go four at a time through single-precision SSE arithmetic and only the remaining ones through the
// x87; otherwise all go through the x87 (PC53). The two answer differently near a plane (tools/hp3/convex_sse_x87.py),
// so both are ported. GIsSSE is set at startup when the CPU has SSE and the command line has no NOSSE.
// Judge: tools/hp3/convex_judge.py.
using HP1.Core;
using Vector3 = HP1.UEScript.UEVector;
using X53 = HP1.Core.X53;

namespace HP1.UEScript
{
    // FConvexVolume: FPlane Planes[32] at +0 (X, Y, Z, W), NumPlanes at +0x200.
    public sealed class UEHp3ConvexVolume
    {
        public float[] Planes = new float[4 * 32];
        public int NumPlanes;
        public static bool GIsSSE = true;   // Core ?GIsSSE@@3HA

        static X53 X(float v) => X53.From(v);
        static X53 R(X53 v) => X53.Round53(v);
        static X53 Abs(X53 v) => v.IsNegative ? -v : v;

        // Result bits: 1 = no plane has the shape wholly in front of it, 2 = some plane is reached.
        // Original: Engine.dll ?BoxCheck@FConvexVolume@@QAEEABVFVector@@0@Z [HP3 0x104b3a60]
        public byte BoxCheck(Vector3 o, Vector3 e)
        {
            int result = 1, i = 0;
            if (GIsSSE && NumPlanes >= 4)
            {
                int rest = NumPlanes % 4, grouped = NumPlanes - rest;
                for (; i < grouped; i += 4)
                {
                    bool reached = false, outside = false;
                    for (int k = i; k < i + 4; k++)
                    {
                        float px = Planes[4 * k], py = Planes[4 * k + 1], pz = Planes[4 * k + 2];
                        float dist = (float)((float)((float)((float)(px * o.x) + (float)(py * o.y)) + (float)(pz * o.z)) - Planes[4 * k + 3]);
                        float push = (float)((float)(System.MathF.Abs((float)(px * e.x)) + System.MathF.Abs((float)(py * e.y))) + System.MathF.Abs((float)(pz * e.z)));
                        if (-push < dist) reached = true;
                        if (push < dist) outside = true;
                    }
                    if (!reached) continue;
                    result |= 2;
                    if (outside) { result &= ~1; break; }
                }
                if (rest == 0 || (result & 1) == 0) return (byte)result;
                i = grouped;
            }
            for (; i < NumPlanes; i++)
            {
                float px = Planes[4 * i], py = Planes[4 * i + 1], pz = Planes[4 * i + 2];
                X53 dist = R(R(R(R(X(o.x) * X(px)) + R(X(py) * X(o.y))) + R(X(o.z) * X(pz))) - X(Planes[4 * i + 3]));
                X53 push = R(R(Abs(R(X(px) * X(e.x))) + Abs(R(X(pz) * X(e.z)))) + Abs(R(X(e.y) * X(py))));
                if ((X53.Fcom(dist, -push) & 0x41) != 0) continue;
                result |= 2;
                if ((X53.Fcom(dist, push) & 0x41) == 0) return (byte)(result & ~1);
            }
            return (byte)result;
        }

        // Original: Engine.dll ?SphereCheck@FConvexVolume@@QAEEABVFSphere@@@Z [HP3 0x104b3760]
        public byte SphereCheck(Vector3 s, float radius)
        {
            int result = 1, i = 0;
            if (GIsSSE && NumPlanes >= 4)
            {
                int rest = NumPlanes % 4, grouped = NumPlanes - rest;
                float back = (float)(0f - radius);
                for (; i < grouped; i += 4)
                {
                    bool reached = false, outside = false;
                    for (int k = i; k < i + 4; k++)
                    {
                        float dist = (float)((float)((float)((float)(Planes[4 * k] * s.x) + (float)(Planes[4 * k + 1] * s.y)) + (float)(Planes[4 * k + 2] * s.z)) - Planes[4 * k + 3]);
                        if (back < dist) reached = true;
                        if (radius < dist) outside = true;
                    }
                    if (!reached) continue;
                    result |= 2;
                    if (outside) { result &= ~1; break; }
                }
                if (rest == 0 || (result & 1) == 0) return (byte)result;
                i = grouped;
            }
            for (; i < NumPlanes; i++)
            {
                X53 dist = R(R(R(R(X(Planes[4 * i + 2]) * X(s.z)) + R(X(Planes[4 * i]) * X(s.x))) + R(X(s.y) * X(Planes[4 * i + 1]))) - X(Planes[4 * i + 3]));
                if ((X53.Fcom(dist, X(-radius)) & 0x41) != 0) continue;
                result |= 2;
                if ((X53.Fcom(dist, X(radius)) & 0x41) == 0) return (byte)(result & ~1);
            }
            return (byte)result;
        }
    }
}
