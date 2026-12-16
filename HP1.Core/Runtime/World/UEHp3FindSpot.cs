// HP3 (D-93, stage 3): ULevel::FindSpot with CheckSlice and EncroachingWorldGeometry, ported from the HP3 Engine.dll
// disassembly. ULevel::MultiPointCheck (ULevel +0xd8) is the host's seam. x87 runs at 53 bits (FPCW 0x027F).
// Judge: tools/hp3/move_judge.py (the real bodies under unicorn).
using Vector3 = HP1.UEScript.UEVector;

namespace HP1.UEScript
{
    public static class UEHp3FindSpot
    {
        static float F(double v) => (float)v;

        // Original: Engine.dll ?EncroachingWorldGeometry@ULevel@@UAEHAAUFCheckResult@@VFVector@@1KPAVALevelInfo@@@Z [HP3 0x1042dc30]
        public static bool EncroachingWorldGeometry(IUEHp3MoveHost h, UEOctreeCheckResult hit, Vector3 location, Vector3 extent, uint extraNodeFlags, UEOctreeActor levelInfo)
        {
            UEOctreeCheckResult c = h.MultiPointCheck(location, extent, extraNodeFlags, levelInfo, true, true, true);
            if (c == null) return false;
            hit.Next = c.Next; hit.Actor = c.Actor; hit.Location = c.Location; hit.Normal = c.Normal; hit.Primitive = c.Primitive;
            hit.Time = c.Time; hit.Item = c.Item; hit.Material = c.Material;
            return true;
        }

        // Original: Engine.dll ?CheckSlice@ULevel@@UAEHAAVFVector@@V2@AAH@Z [HP3 0x104302a0]
        public static bool CheckSlice(IUEHp3MoveHost h, ref Vector3 adjusted, Vector3 extent, out bool nonZeroExtentBlocked)
        {
            nonZeroExtentBlocked = false;
            UEOctreeActor li = h.LevelInfo;
            var hit = new UEOctreeCheckResult { Time = 1f, Item = -1 };
            var flat = new Vector3(extent.x, extent.y, 1f);   // 0x10430312: the trace down uses the flat extent too
            if (EncroachingWorldGeometry(h, hit, adjusted, flat, 0, li)) { nonZeroExtentBlocked = true; return false; }
            UEHp3LineCheck.SingleLineCheck(h, hit, null, new Vector3(adjusted.x, adjusted.y, F(adjusted.z - ((double)extent.z + extent.z))), adjusted, 0x86, flat);
            Vector3 normal = hit.Normal;
            if (hit.Actor == null) adjusted = new Vector3(adjusted.x, adjusted.y, F((double)adjusted.z - extent.z));
            else if (hit.Time > 0.5f)
            {
                // 0x1043054f
                double t = ((double)hit.Time + hit.Time) - 1.0;
                float v = F(0.0 * t), vz = F(t * extent.z);
                float z = F((double)adjusted.z - vz);
                adjusted = new Vector3(F((double)adjusted.x - v), F((double)adjusted.y - v), F(z + 1.0));
            }
            else
            {
                // 0x104303d7
                double t = (0.5 - hit.Time) * 2.0;
                float v = F(0.0 * t), vz = F(t * extent.z);
                float z = F((double)vz + adjusted.z);
                adjusted = new Vector3(F((double)v + adjusted.x), F((double)v + adjusted.y), F(z + 1.0));
                if (!EncroachingWorldGeometry(h, hit, adjusted, extent, 0, li)) return true;
                return Slide(h, hit, ref adjusted, extent, normal, li);
            }
            // 0x104305b9
            if (EncroachingWorldGeometry(h, hit, adjusted, extent, 0, li)) return Slide(h, hit, ref adjusted, extent, normal, li);
            UEHp3LineCheck.SingleLineCheck(h, hit, null, new Vector3(adjusted.x, adjusted.y, F((double)extent.z + adjusted.z)), adjusted, 0x86, extent);
            if (hit.Actor != null) adjusted = hit.Location;
            return true;
        }

        // 0x1043048a and 0x10430676: along the first trace's normal by Extent.X
        static bool Slide(IUEHp3MoveHost h, UEOctreeCheckResult hit, ref Vector3 adjusted, Vector3 extent, Vector3 normal, UEOctreeActor li)
        {
            adjusted = new Vector3(F((double)normal.x * extent.x + adjusted.x), F((double)normal.y * extent.x + adjusted.y), F((double)F(extent.x * 0.0) + adjusted.z));
            return !EncroachingWorldGeometry(h, hit, adjusted, extent, 0, li);
        }

        // Original: Engine.dll ?FindSpot@ULevel@@UAEHVFVector@@AAV2@@Z [HP3 0x10430860]
        public static bool FindSpot(IUEHp3MoveHost h, Vector3 extent, ref Vector3 location)
        {
            UEOctreeActor li = h.LevelInfo;
            var hit = new UEOctreeCheckResult { Time = 1f, Item = -1 };
            if (!EncroachingWorldGeometry(h, hit, location, extent, 0, li)) return true;
            if (extent.x == 0f && extent.y == 0f && extent.z == 0f) return false;   // Core ??8FVector
            Vector3 start = location;
            if (CheckSlice(h, ref location, extent, out bool keepTrying)) return true;
            if (!keepTrying) return false;
            // 0x10430993: the four quarter slices
            var slice = new Vector3(F(extent.x * 0.5), F(extent.y * 0.5), 1f);
            location = start;
            int numFit = 0;
            for (int i = -1; i < 2; i += 2)
                for (int j = -1; j < 2; j += 2)
                {
                    if (numFit >= 2) continue;
                    float oy = F(j * (double)extent.y * 0.55f), ox = F(i * (double)extent.x * 0.55f);
                    if (EncroachingWorldGeometry(h, hit, new Vector3(F((double)start.x + ox), F((double)start.y + oy), start.z), slice, 0, li)) continue;
                    numFit++;
                    if (h.IsEditor) { location.x = F((double)ox * 1.1f + location.x); location.y = F((double)oy * 1.1f + location.y); }
                    else { location.x = F((double)ox + location.x); location.y = F((double)oy + location.y); }
                }
            if (numFit == 0) return false;
            if (numFit == 1)
                location = new Vector3(F((double)F((double)location.x + location.x) - start.x), F((double)F((double)location.y + location.y) - start.y),
                                       F(((double)location.z + location.z) - start.z));
            UEHp3LineCheck.SingleLineCheck(h, hit, null, location, start, 0x86, default);
            if (hit.Actor != null) return false;
            if (EncroachingWorldGeometry(h, hit, location, extent, 0, li)) return false;
            // 0x10430bcf: a fifth of the way back towards the start, with the full extent
            double dz = (double)start.z - location.z, dy = (double)start.y - location.y;
            float dx = F((double)start.x - location.x);
            var end = new Vector3(F((double)F((double)dx * 0.2f) + start.x), F((double)start.y + F(dy * 0.2f)), F((double)start.z + F(dz * 0.2f)));
            UEHp3LineCheck.SingleLineCheck(h, hit, null, end, location, 0x86, extent);
            if (hit.Actor != null) location = hit.Location;
            return true;
        }
    }
}
