// ONE PARSED COPY OF A PACKAGE FOR THE "FACTS" READERS (perf C1, 2026-11-28). The texture readers (UETextureSource,
// UEProceduralTextureData, UETextureAnim, UETextureMetrics, UETextureFactsReader.Package) each opened and fully
// initialised the same .u/.utx files — every System/*.u about seven times per process (~1.1 s of repeat opens on HP1
// HogFront and HP2 Entryhall_hub). They only read package data, so they share one UnrealPackage per (file, variant):
//   Plain — InitializePackage(All);
//   Typed — every given texture class mapped to UTexture (AddClassType) before InitializePackage(All); the key carries
//           the class set, so two readers share only an identical mapping.
// NOT here: UEClassRegistry, UEActorGraphLoader, UEBspCollision, UESoundCatalog, UEInterpreter.ResourceExportFromDisk —
// they own UClass identity, import stubs or objects script can reach.
//
// THREADS. The window thread (frontend readers) and the Core thread read the same instance: every reader holds
// lock(package) while it touches the package's objects (BeginDeserializing re-reads an object through the package's
// one stream), one package at a time. The boot census (UEProceduralTextureData) runs before any other thread reads.
//
// LIFETIME. .u and .utx stay for the process: the frontend's UETextureSource already kept every System and Textures
// package (its font index opens them all) for the process, so the cache holds no file that was not held before, and one
// copy where there were up to four. Maps (.unr) are not shared: the boot census reads each once and the readers keep
// theirs as before (a level's map is dropped with the reader that holds it).
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UELib;

namespace HP1.UEScript
{
    public static class UEPackageCache
    {
        static readonly ConcurrentDictionary<string, Lazy<UnrealPackage>> _entries = new(StringComparer.Ordinal);

        public static UnrealPackage Plain(string path) => Get(path, "P", null);

        public static UnrealPackage Typed(string path, IEnumerable<string> textureClasses)
            => Get(path, "T" + string.Join(",", textureClasses.OrderBy(c => c, StringComparer.Ordinal)), textureClasses);

        static bool Shared(string path)
            => path.EndsWith(".u", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".utx", StringComparison.OrdinalIgnoreCase);

        static UnrealPackage Get(string path, string variant, IEnumerable<string> textureClasses)
        {
            if (!Shared(path)) return Open(path, textureClasses);
            // The file's size and write time are part of the key: a file rewritten in place (a test's package) is read again.
            string physical = HP1.Core.UEClassRegistry.PhysicalPath(path);
            var info = new FileInfo(physical);
            string key = $"{physical}|{info.Length}|{info.LastWriteTimeUtc.Ticks}|{variant}";
            var lazy = _entries.GetOrAdd(key, _ => new Lazy<UnrealPackage>(() => Open(path, textureClasses)));
            try { return lazy.Value; }
            catch
            {
                // A failed open is not kept: the next reader gets the same failure from its own attempt, as before.
                _entries.TryRemove(new KeyValuePair<string, Lazy<UnrealPackage>>(key, lazy));
                throw;
            }
        }

        static UnrealPackage Open(string path, IEnumerable<string> textureClasses)
        {
            UnrealPackage pkg = UEPackageOpen.Load(path, FileAccess.Read);
            if (textureClasses is not null)
                foreach (string tc in textureClasses) pkg.AddClassType(tc, typeof(UELib.Engine.UTexture));
            pkg.InitializePackage(UnrealPackage.InitFlags.All);
            return pkg;
        }
    }
}
