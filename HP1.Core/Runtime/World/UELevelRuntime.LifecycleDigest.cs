// LIFECYCLE DIGEST (port only, check aid; audit/lifecycle_check.sh). The load-derived presentation data Core keeps per world:
// the surface-lightmap runtime, the zone fog maps and the mover lightmaps, each only if it was built for the CURRENT world
// (read from the fields, never through the lazy getters, so printing builds nothing and changes no Core state). A world
// entered again (same-map reload, return from another map, save load) must print what a fresh process that boots the same
// map prints: a cache built from a frame of another world, or kept from a previous world, shows here.
using System.Text;

namespace HP1.UEScript
{
    public sealed partial class UELevelRuntime
    {
        public string LifecycleDigest()
        {
            HP1.Core.UECoreOwner.Check("UELevelRuntime.LifecycleDigest");
            WorldStatic w = LatestWorldStatic;
            var sb = new StringBuilder();
            sb.Append(System.IO.Path.GetFileNameWithoutExtension(LoadedMapPath ?? "")).Append(':');
            sb.Append(" frame-world ").Append(ReferenceEquals(_latestFrameWorld, w) ? "current" : _latestFrameWorld is null ? "none" : "other");
            sb.Append("; surface-lightmaps ").Append(_surfLightmaps is null ? "none" : ReferenceEquals(_surfLightmapsWorld, w) ? "current" : "stale");
            sb.Append("; fog ").Append(_fogMaps is null ? "none" : !ReferenceEquals(_fogMapsWorld, w) ? "stale" : _fogMaps.LifecycleDigest());
            sb.Append("; mover-lightmaps ").Append(_moverLightmaps is null ? "none" : !ReferenceEquals(_moverLightmapsWorld, w) ? "stale"
                : "built-from " + _moverLightmapsFrom + " frame, " + _moverLightmaps.LifecycleDigest());
            return sb.ToString();
        }
    }

    // FNV-1a over 32-bit values (check output only).
    public sealed class LifecycleHash
    {
        ulong _h = 14695981039346656037UL;
        public void Add(int v) { for (int i = 0; i < 4; i++) { _h ^= (byte)(v >> (8 * i)); _h *= 1099511628211UL; } }
        public override string ToString() => _h.ToString("x16");
    }
}
