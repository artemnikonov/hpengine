// HP3 (D-93, stage 3): ULevel::MultiLineCheck and ULevel::SingleLineCheck, ported from the HP3 Engine.dll disassembly.
// The BSP model, the terrains, the zone lookup and the octree are IUEHp3LineHost (the level wiring's seam; the BSP and
// terrain line checks belong to the collision line). x87 runs at 53 bits in HP3: a register operation is a C# double
// operation, a store to a dword is a cast to float.
// Not ported: the debug line batcher at the head of MultiLineCheck (ULevel 0x1154 / 0x1158 with GTempLineBatcher).
// Judge: tools/hp3/move_judge.py (the real bodies under unicorn; the sort is the real msvcr70 qsort).
using System;
using System.Collections.Generic;
using Vector3 = HP1.UEScript.UEVector;

namespace HP1.UEScript
{
    public interface IUEHp3LineHost
    {
        UEOctreeActor LevelInfo { get; }                                   // ULevel Actors(0)
        // ULevel +0xdc (GMem, End, Start, Extent, LevelInfo, TraceFlags, SourceActor): UEHp3LineCheck.MultiLineCheck
        UEOctreeCheckResult MultiLineCheck(Vector3 end, Vector3 start, Vector3 extent, UEOctreeActor levelInfo, uint traceFlags, UEOctreeActor source);
        // LevelInfo->XLevel->Model, UPrimitive +0x70 (Result, Owner NULL, End, Start, Extent, ExtraNodeFlags 0, TraceFlags); true = hit
        bool ModelLineCheck(UEOctreeCheckResult r, Vector3 end, Vector3 start, Vector3 extent, uint traceFlags);
        UEOctreeActor ZoneActor(int zone);                                 // Model->Zones[zone].ZoneActor (UModel 0x120 + zone * 0x18)
        bool IsTerrainZone(UEOctreeActor zoneInfo);                        // AZoneInfo bTerrainZone (0x414 bit 0x2)
        IReadOnlyList<UEOctreeActor> Terrains(UEOctreeActor zoneInfo);     // AZoneInfo Terrains (0x418)
        // ?LineCheck@ATerrainInfo@@QAEHAAUFCheckResult@@VFVector@@11KH@Z (Result, End, Start, Extent, TraceFlags, 0); true = hit
        bool TerrainLineCheck(UEOctreeActor terrain, UEOctreeCheckResult r, Vector3 end, Vector3 start, Vector3 extent, uint traceFlags);
        UEOctreeActor PointRegionZone(Vector3 location);                   // ?PointRegion@UModel@@...(LevelInfo, Location).Zone
        bool HasHash { get; }                                              // ULevel +0xf0 not null
        // Hash vtable +0x10 (GMem, End, Start, Extent, TraceFlags, ExtraNodeFlags 0, SourceActor): FCollisionOctree::ActorLineCheck
        UEOctreeCheckResult HashActorLineCheck(Vector3 end, Vector3 start, Vector3 extent, uint traceFlags, UEOctreeActor source);
        uint NodeSurfPolyFlags(int iNode);
        // LevelInfo->XLevel->Model, UPrimitive +0x6c (Result, Owner NULL, Location, Extent, ExtraNodeFlags 0); true = hit
        bool ModelPointCheck(UEOctreeCheckResult r, Vector3 location, Vector3 extent);
        // ?PointCheck@ATerrainInfo@@QAEHAAUFCheckResult@@VFVector@@1H@Z (Result, Location, Extent, 0); true = hit
        bool TerrainPointCheck(UEOctreeActor terrain, UEOctreeCheckResult r, Vector3 location, Vector3 extent);
        // Hash vtable +0x14 (GMem, Location, Extent, TraceFlags, ExtraNodeFlags, bSingleResult): FCollisionOctree::ActorPointCheck
        UEOctreeCheckResult HashActorPointCheck(Vector3 location, Vector3 extent, uint traceFlags, uint extraNodeFlags, bool bSingleResult);                                 // Model->Surfs(Model->Nodes(iNode).iSurf).PolyFlags
    }

    public static class UEHp3LineCheck
    {
        static float F(double v) => (float)v;

        // (Hit.Location - Start).Size() as FVector::Size returns it (the register), and the fraction of the line kept:
        // ((dist + pad) * Time) / (dist + 0.0001), taken when it is below 1 [HP3 0x10434850, 0x10434a7c].
        static float Dilation(UEOctreeCheckResult r, Vector3 start, double pad)
        {
            float x = F((double)r.Location.x - start.x), y = F((double)r.Location.y - start.y), z = F((double)r.Location.z - start.z);
            double dist = Math.Sqrt(((double)x * x + (double)y * y) + (double)z * z);
            double q = ((dist + pad) * r.Time) / (dist + 0.0001f);
            return 1.0 > q || double.IsNaN(q) ? F(q) : 1f;
        }

        // Original: Engine.dll not exported: FUN_1042dea0 [HP3 0x1042dea0] (thunk 0x10308d1e; the appQsort callback of
        // MultiLineCheck): by Time.
        static int CompareHits(UEOctreeCheckResult a, UEOctreeCheckResult b) => a.Time < b.Time ? -1 : a.Time > b.Time ? 1 : 0;

        // Original: Engine.dll ?MultiLineCheck@ULevel@@UAEPAUFCheckResult@@AAVFMemStack@@VFVector@@11PAVALevelInfo@@KPAVAActor@@@Z [HP3 0x10434600]
        // (ULevel vtable +0xdc)
        public static UEOctreeCheckResult MultiLineCheck(IUEHp3LineHost h, Vector3 end, Vector3 start, Vector3 extent, UEOctreeActor levelInfo,
            uint traceFlags, UEOctreeActor source)
        {
            UEHp3Perf.Add(UEHp3Perf.Count.MultiLineCheck);
            using var perf = UEHp3Perf.Enter(UEHp3Perf.Phase.LineCheck);
            var hits = t_hits ?? new List<UEOctreeCheckResult>(); t_hits = null;   // taken (a nested call makes its own)
            Vector3 fullEnd = end;
            float dilation = 1f;
            // the BSP first; a hit shortens the line for everything after it
            if ((traceFlags & 4) != 0 && levelInfo != null)
            {
                var r = Fresh();
                if (!h.ModelLineCheck(r, end, start, extent, traceFlags)) Spare(r);
                else
                {
                    r.Actor = levelInfo;
                    dilation = Dilation(r, start, 5.0);
                    hits.Add(r);
                    float dx = F((double)fullEnd.x - start.x);
                    double dy = (double)fullEnd.y - start.y, dz = (double)fullEnd.z - start.z;
                    end = new Vector3(F((double)F((double)dx * dilation) + start.x), F((double)start.y + F(dy * dilation)), F((double)start.z + F(dz * dilation)));
                }
            }
            if (hits.Count == 0 || (traceFlags & 0x200) == 0)
            {
                if ((traceFlags & 4) != 0)
                    for (int zone = 0; zone < 64; zone++)
                    {
                        UEOctreeActor zi = h.ZoneActor(zone) ?? h.LevelInfo;
                        if (zi == null || !h.IsTerrainZone(zi)) continue;
                        // The zone's Terrains read once per zone (the loop body writes no zone or terrain property).
                        IReadOnlyList<UEOctreeActor> terrains = h.Terrains(zi);
                        for (int t = 0; t < terrains.Count; t++)
                        {
                            UEOctreeActor terrain = terrains[t];
                            var r = Fresh();
                            if (!h.TerrainLineCheck(terrain, r, end, start, extent, traceFlags)) { Spare(r); continue; }
                            if (h.PointRegionZone(r.Location) != zi) { Spare(r); continue; }
                            r.Time = F((double)dilation * r.Time);
                            r.Actor = terrain;
                            dilation = Dilation(r, start, 20.0);
                            hits.Add(r);
                            double dx = (double)fullEnd.x - start.x, dy = (double)fullEnd.y - start.y;
                            float dz = F((double)fullEnd.z - start.z);
                            end = new Vector3(F((double)F(dx * dilation) + start.x), F(dy * dilation + start.y), F((double)dz * dilation + start.z));
                        }
                    }
                if ((hits.Count == 0 || (traceFlags & 0x200) == 0) && (traceFlags & 0x9b) != 0 && h.HasHash)
                    for (UEOctreeCheckResult c = h.HashActorLineCheck(end, start, extent, traceFlags, source); c != null && hits.Count < 64; c = c.Next)
                    {
                        c.Time = F((double)dilation * c.Time);
                        hits.Add(c);
                    }
            }
            if (hits.Count == 0) { t_hits = hits; return null; }
            HP1.Core.MsvcQsort.Sort(hits, CompareHits);   // Core appQsort [HP3 0x10118ee0] = msvcr70 qsort
            for (int i = 0; i < hits.Count; i++) hits[i].Next = i + 1 < hits.Count ? hits[i + 1] : null;
            var first = hits[0];
            hits.Clear(); t_hits = hits;
            return first;
        }

        // Allocation only: MultiLineCheck's hit list and a result a missed check filled (never returned), reused per thread.
        [ThreadStatic] static List<UEOctreeCheckResult> t_hits;
        [ThreadStatic] static UEOctreeCheckResult t_spare;
        // A level travel (UEHp3Travel.LoadMap): the spare is a result a missed check filled; Fresh resets it when it is taken.
        internal static void LevelGone() { if (t_spare is { } r) { r.Next = null; r.Actor = null; r.Primitive = null; r.Material = null; } UEOctreeCheckResult.LevelGone(); }
        // a missed check's result: the spare outside a tick (a tick's results are the tick store's)
        static void Spare(UEOctreeCheckResult r) { if (Render.UE2TickScratch.Tick == 0) t_spare = r; }
        static readonly int ResultFields = typeof(UEOctreeCheckResult).GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic).Length;
        // a new result's values (the spare taken, or a new one)
        static UEOctreeCheckResult Fresh()
        {
            if (Render.UE2TickScratch.Tick != 0) return UEOctreeCheckResult.Take();   // in a tick: the tick's store
            var r = t_spare;
            if (r is null) return new UEOctreeCheckResult();
            if (ResultFields != 8) throw new InvalidOperationException($"UEHp3LineCheck.Fresh resets 8 fields, UEOctreeCheckResult has {ResultFields}");
            t_spare = null;
            r.Next = null; r.Actor = null; r.Location = default; r.Normal = default; r.Primitive = null; r.Time = 0f; r.Item = -1; r.Material = null;
            return r;
        }

        // Original: Engine.dll ?MultiPointCheck@ULevel@@UAEPAUFCheckResult@@AAVFMemStack@@VFVector@@1KPAVALevelInfo@@HHH@Z [HP3 0x104340b0]
        // (ULevel vtable +0xd8). New hits go to the head of the list. With bActors and a hash the hash's list REPLACES what
        // the BSP and the terrains gave (0x10434486 stores the call's result over the list). The model is asked with
        // ExtraNodeFlags 0, not with the caller's. Not ported: the debug box (ULevel 0x115c with GTempLineBatcher).
        public static UEOctreeCheckResult MultiPointCheck(IUEHp3LineHost h, Vector3 location, Vector3 extent, uint extraNodeFlags, UEOctreeActor levelInfo,
            bool bActors, bool bOnlyWorldGeometry, bool bSingleResult)
        {
            UEOctreeCheckResult result = null;
            if (levelInfo != null)
            {
                var r = UEOctreeCheckResult.Take();
                if (h.ModelPointCheck(r, location, extent))
                {
                    r.Next = null; r.Actor = levelInfo; result = r;
                    if (bSingleResult) return result;
                }
            }
            for (int zone = 0; zone < 64; zone++)
            {
                UEOctreeActor zi = h.ZoneActor(zone) ?? h.LevelInfo;
                if (zi == null || !h.IsTerrainZone(zi)) continue;
                IReadOnlyList<UEOctreeActor> terrains = h.Terrains(zi);   // once per zone, as in MultiLineCheck
                for (int t = 0; t < terrains.Count; t++)
                {
                    UEOctreeActor terrain = terrains[t];
                    var r = UEOctreeCheckResult.Take();
                    if (!h.TerrainPointCheck(terrain, r, location, extent)) continue;
                    if (h.PointRegionZone(r.Location) != zi) continue;
                    r.Next = result; r.Actor = terrain; result = r;
                    if (bSingleResult) return result;
                }
            }
            if (bActors && h.HasHash) result = h.HashActorPointCheck(location, extent, bOnlyWorldGeometry ? 0x86u : 0x9fu, extraNodeFlags, bSingleResult);
            return result;
        }

        // Original: Engine.dll ?SingleLineCheck@ULevel@@UAEHAAUFCheckResult@@PAVAActor@@ABVFVector@@2KV3@@Z [HP3 0x10433690]
        // True = nothing hit. A BSP hit on a surface with PolyFlags 0x80 is passed over when TraceFlags has 0x100.
        public static bool SingleLineCheck(IUEHp3LineHost h, UEOctreeCheckResult hit, UEOctreeActor source, Vector3 end, Vector3 start, uint traceFlags, Vector3 extent)
        {
            UEHp3Perf.Add(UEHp3Perf.Count.SingleLineCheck);
            using var perf = UEHp3Perf.Enter(UEHp3Perf.Phase.LineCheck);
            traceFlags |= 0x400;
            UEOctreeCheckResult c = h.MultiLineCheck(end, start, extent, (traceFlags & 4) != 0 ? h.LevelInfo : null, traceFlags, source);
            for (; c != null; c = c.Next)
            {
                if (c.Actor == h.LevelInfo && (traceFlags & 0x100) != 0 && (h.NodeSurfPolyFlags(c.Item) & 0x80) != 0) continue;
                hit.Next = c.Next; hit.Actor = c.Actor; hit.Location = c.Location; hit.Normal = c.Normal; hit.Primitive = c.Primitive;
                hit.Time = c.Time; hit.Item = c.Item; hit.Material = c.Material;
                return false;
            }
            hit.Time = 1f; hit.Actor = null;
            return true;
        }
    }
}
