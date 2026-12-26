// HP3 (UE2) actor light selection: the light set FDynamicActor::Render lights an actor with. Per actor a cache of up to 16
// lights (GCache, FMemCache item of 0x204 bytes: 16 entries of 0x20 and the count at +0x200) keeps each light's visibility
// and its fade (0.35 s) across frames; each light's +0x3c is its brightness at the actor's bounding sphere. Ported from the
// HP3 Engine.dll disassembly (Russian EA release) read with the Ghidra decompile ("UnRenderVisibility.cpp").
// Not ported (loud): the light stats overlay (Engine.bShowLightStats, the canvas text 0x104bb145..). The cache is never
// evicted here (FMemCache flushes under memory pressure: not modelled).
using System;
using System.Collections.Generic;
using HP1.Core;

namespace HP1.UEScript.Render
{
    // What Select asks of the level's render data (UE2LevelRender): lineClear(source, end, start): XLevel->SingleLineCheck
    // (TraceFlags 0x304, no extent) found nothing; Light(a): AActor::GetLightRenderData.
    public interface IUE2LightSelectHost
    {
        bool LightLineClear(UEObject source, UEVector end, UEVector start);
        UE2DynamicLight GetLightRenderData(UEObject a);
    }

    public sealed class UE2LightSelect
    {
        // a cache entry (0x20 bytes): +0 the light actor, +4 its index, +8 its class (the validity check: the port keeps the
        // object), +0xc the time of the last visibility update (double), +0x14 seen this frame, +0x18 visible, +0x1c visible
        // at the previous update
        sealed class Entry { public UEObject Actor; public double Time; public bool Seen; public int Vis, PrevVis; }
        static int IntOr0(object v) => v is null ? 0 : Convert.ToInt32(v);   // an unset byte / int property: 0 (without boxing one)
        sealed class Cache { public readonly List<Entry> E = new(); }
        readonly Dictionary<UEObject, Cache> _caches = new(ReferenceEqualityComparer.Instance);

        // Original: Engine.dll not exported: FUN_104ba250 [HP3 0x104ba250] (ESI = the light; the actor's sphere): +0x3c =
        //   0x13 (directional): 0x7ffffffe; 0xc / 8 (spot): outside the cone 0; else (and inside the cone)
        //   appRound(float((1 - SizeSquared(Position - C) / (R * R)) * LightBrightness * 1024)), R = float(W + Radius).
        //   The cone: D = (C - Position).SafeNormal(); Direction . D > 0 and > (1 - LightCone * 1/256)^2.
        public static void Brightness(UE2DynamicLight l, FSphere s, byte effect, float lightBrightness, byte lightCone)
        {
            if (effect == 0x13) { l.Int3C = 0x7ffffffe; return; }
            if (effect is 0xc or 8)
            {
                var d = new UEVector((float)((double)s.X - l.Position.x), (float)((double)s.Y - l.Position.y), (float)((double)s.Z - l.Position.z));   // FPlane::operator-, floats
                var n = SafeNormal(d);
                double dot = (double)l.Direction.z * n.z + (double)l.Direction.y * n.y + (double)l.Direction.x * n.x;
                double c = 1.0 - lightCone * 0.00390625;
                if (!(dot > 0) || !(dot > c * c)) { l.Int3C = 0; return; }
            }
            var v = new UEVector((float)((double)l.Position.x - s.X), (float)((double)l.Position.y - s.Y), (float)((double)l.Position.z - s.Z));
            float r = (float)((double)s.W + l.Radius);
            double sq = UE2Math.SizeSquared(v);
            l.Int3C = UE2Math.AppRound((float)((1.0 - sq / ((double)r * r)) * lightBrightness * 1024.0));
        }

        // Original: Core.dll ?SafeNormal@FVector@@QBE?AV1@XZ [HP3 Core 0x101337f0] (see UE2BspLightPass.FindBestAxisVectors)
        static UEVector SafeNormal(UEVector t)
        {
            double sq = ((double)t.x * t.x + (double)t.y * t.y) + (double)t.z * t.z;
            if (sq < 1e-08) return new UEVector(0, 0, 0);
            double inv = 1.0 / Math.Sqrt(sq); float sc = (float)inv;
            return new UEVector((float)((double)sc * t.x), (float)((double)sc * t.y), (float)(inv * t.z));
        }

        // Original: Engine.dll not exported: FUN_104ba580 [HP3 0x104ba580] (Sort of FDynamicLight*) and FUN_104ba750
        //   [HP3 0x104ba750] (Sort of the cache entries by their light's +0x3c): Compare(A, B) = B.+0x3c - A.+0x3c (brightest
        //   first); the template's sort: an explicit stack, a selection sort for 8 or fewer, else the middle as pivot.
        // (the key as a struct and the explicit stack on the machine stack: no allocation; the larger part is pushed and the
        // smaller one continued, so the stack holds at most log2(count) ranges)
        interface IKey<T> { int Of(T x); }
        readonly struct LightKey : IKey<UE2DynamicLight> { public int Of(UE2DynamicLight l) => l.Int3C; }
        readonly struct EntryKey : IKey<Entry>
        {
            readonly IUE2LightSelectHost host;
            public EntryKey(IUE2LightSelectHost host) { this.host = host; }
            public int Of(Entry x) => host.GetLightRenderData(x.Actor).Int3C;
        }
        static void Sort<T, TKey>(List<T> a, TKey key) where TKey : struct, IKey<T>
        {
            if (a.Count < 2) return;
            int Cmp(int i, int j) => key.Of(a[j]) - key.Of(a[i]);
            void Swap(int i, int j) { (a[i], a[j]) = (a[j], a[i]); }
            Span<(int Min, int Max)> stack = stackalloc (int, int)[64];
            int depth = 0;
            stack[depth++] = (0, a.Count - 1);
            while (depth > 0)
            {
                var (min, max) = stack[--depth];
                for (; ; )
                {
                    int count = max - min + 1;
                    if (count <= 8)
                    {
                        while (max > min)
                        {
                            int m = min;
                            for (int it = min + 1; it <= max; it++) if (Cmp(it, m) > 0) m = it;
                            Swap(m, max--);
                        }
                        break;
                    }
                    Swap(min + count / 2, min);
                    int lo = min, hi = max + 1;
                    for (; ; )
                    {
                        while (++lo <= max && Cmp(lo, min) <= 0) { }
                        while (--hi > min && Cmp(hi, min) >= 0) { }
                        if (lo > hi) break;
                        Swap(lo, hi);
                    }
                    Swap(min, hi);
                    if (hi - 1 - min >= max - lo)
                    {
                        if (min + 1 < hi) stack[depth++] = (min, hi - 1);
                        if (max > lo) { min = lo; continue; }
                    }
                    else
                    {
                        if (max > lo) stack[depth++] = (lo, max);
                        if (min + 1 < hi) { max = hi - 1; continue; }
                    }
                    break;
                }
            }
        }

        // Original: Engine.dll not exported: FUN_104baae0 [HP3 0x104baae0] (thunk 0x10302149; called by FUN_104bb6b0 at
        //   0x104bbc87 with the actor's lights picked from its leaves)
        // actor: the lit actor; sphere: its bounding sphere as the caller left it; picked: the lights; now: Viewport +0x13c
        // CurrentTime; host: the line check with the actor as its source and AActor::GetLightRenderData. Returns the TList
        // the original builds, head first: a list of the running tick (UE2TickScratch), not to be kept past it.
        public List<UE2DynamicLight> Select(UEObject actor, FSphere sphere, List<UE2DynamicLight> picked, double now,
            IUE2LightSelectHost host, bool showLightStats)
        {
            static bool B(UEObject o, string n) => o.GetZ(n);
            static void Bright(UE2DynamicLight l, in FSphere sphere)
                => Brightness(l, sphere, (byte)IntOr0(l.Actor.GetProp(PK.LightEffect)), l.Actor.GetF(PK.LightBrightness),
                              (byte)IntOr0(l.Actor.GetProp(PK.LightCone)));
            int transition = B(actor, "bNoLightTransitionEffect") ? 1 : 0;   // +0x70 bit 0x80
            if (!_caches.TryGetValue(actor, out var cache)) { _caches[actor] = cache = new Cache(); transition = 1; }
            var e = cache.E;
            // the cached lights still valid (not bDeleteMe) with a positive brightness, compacted [0x104babc0..]
            int kept = 0;
            for (int i = 0; i < e.Count; i++)
            {
                var x = e[i];
                if (x.Actor is null || B(x.Actor, "bDeleteMe")) continue;
                if (kept != i) e[kept] = x;
                x.Seen = false;
                var l = host.GetLightRenderData(x.Actor);
                Bright(l, sphere);
                if (l.Int3C > 0) kept++;
            }
            e.RemoveRange(kept, e.Count - kept);
            foreach (var l in picked) Bright(l, sphere);
            List<UE2DynamicLight> sorted = UE2TickScratch.List(picked);
            Sort(sorted, default(LightKey));
            foreach (var l in sorted)
            {
                int at = -1;
                for (int i = 0; i < e.Count; i++) if (e[i].Actor == l.Actor) { at = i; break; }
                if (at == -1)
                {
                    if (l.Int3C <= 0) continue;
                    if (e.Count < 0x10) { e.Add(null); at = e.Count - 1; }
                    else
                    {
                        int min = l.Int3C, w = -1;
                        for (int i = 0; i < e.Count; i++) { int b = host.GetLightRenderData(e[i].Actor).Int3C; if (b < min) { min = b; w = i; } }
                        if (w == -1) continue;
                        at = w;
                    }
                    e[at] = new Entry { Actor = l.Actor, Time = -0.3499999940395355 };   // 0xbfd6666660000000
                }
                e[at].Seen = true;
            }
            Sort(e, new EntryKey(host));
            // the visibility update, at most every 0.35 s per light [0x104bae6e..]
            foreach (var x in e)
            {
                var l = host.GetLightRenderData(x.Actor);
                if (now - 0.3499999940395355 < x.Time) continue;
                UEVector end = l.Position;
                if (IntOr0(x.Actor.GetProp(PK.LightEffect)) == 0x13)
                {
                    // 65536 units back along the direction: x, y stored floats, z the unrounded product [0x104baece..]
                    float fx = (float)((double)l.Direction.x * 65536f), fy = (float)((double)l.Direction.y * 65536f);
                    end = new UEVector((float)((double)sphere.X - fx), (float)((double)sphere.Y - fy), (float)((double)sphere.Z - (double)l.Direction.z * 65536f));
                }
                x.PrevVis = x.Vis;
                x.Vis = x.Seen && (!B(actor, "bLightingVisibility") || !B(x.Actor, "bStatic") || host.LightLineClear(actor, end, new UEVector(sphere.X, sphere.Y, sphere.Z))) ? 1 : 0;
                x.Time = now - transition * (double)0.35f;
            }
            // the list: the first min(MaxLights, 8) lights visible now or before, each with its fade in +0x40 [0x104bb03c..]
            int max = Math.Min(IntOr0(actor.GetProp(PK.MaxLights)), 8), n = 0;
            List<UE2DynamicLight> list = UE2TickScratch.List<UE2DynamicLight>();
            foreach (var x in e)
            {
                var l = host.GetLightRenderData(x.Actor);
                if (n >= max || (x.Vis == 0 && x.PrevVis == 0)) continue;
                l.Float40 = (float)((now - x.Time) * 2.857142905799711 * ((double)x.Vis - x.PrevVis) + x.PrevVis);
                l.Sm.Float40 = l.Float40;
                list.Insert(0, l);
                n++;
            }
            if (showLightStats) throw new NotSupportedException("FUN_104baae0: Engine.bShowLightStats (the light stats canvas text) is not ported");
            return list;
        }
    }
}
