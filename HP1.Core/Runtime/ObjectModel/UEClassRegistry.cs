using System;
using HP1.UEScript;
using System.Collections.Generic;
using UELib;
using UELib.Core;

namespace HP1.Core
{
    // Pure package/object-model slice shared by every frontend. It intentionally
    // has no frontend dependency.
    public sealed class UEClassRegistry
    {
        // The process-wide registry the Core object model resolves classes
        // through (UEObject.LoadDefaults and its decoders). Set once at
        // frontend bootstrap (UEScriptRuntime / the headless smoke) before
        // any defaults load.
        public static UEClassRegistry Shared;

        readonly Dictionary<string, UClass> _classByName =
            new Dictionary<string, UClass>(UEPropNameComparer.Instance);
        readonly Dictionary<int, UFunction> _functionByNativeIndex =
            new Dictionary<int, UFunction>();
        readonly List<UnrealPackage> _packages = new List<UnrealPackage>();
        // Package CATALOGUE by canonical name. It is the single owner of the "package loaded"
        // state; no loader may have its own answer to that question.
        readonly Dictionary<string, UnrealPackage> _packageByName =
            new Dictionary<string, UnrealPackage>(UEPropNameComparer.Instance);

        public IReadOnlyList<UnrealPackage> Packages => _packages;
        // Bumped whenever the package catalogue changes (RegisterPackage of a new package, ReleaseLevelPackage): caches
        // of answers read from the catalogue outside the registry compare it.
        public int Generation { get; private set; }

        // Whether the registry knows a package with this name. Needed for an honest
        // DynamicLoadObject answer: "no object" and "package not loaded" are different facts,
        // and the second must not pose as the first (the script registry does not load
        // resource .utx/.uax, while the original reads them).
        public bool KnowsPackage(string packageName)
        {
            if (string.IsNullOrEmpty(packageName)) return false;
            foreach (var p in _packages)
                if (string.Equals(p.PackageName, packageName, StringComparison.OrdinalIgnoreCase))
                    return true;
            return false;
        }

        // Canonical package name = file name without extension, as UELib computes it
        // (UnrealPackage.PackageName). A separate method because the catalogue must answer
        // both for a PATH (before the file is read) and for a parsed package, with the same key.
        public static string CanonicalName(string pathOrName)
            => string.IsNullOrEmpty(pathOrName) ? null
             : System.IO.Path.GetFileNameWithoutExtension(pathOrName);

        public bool HasPackage(string name)
            => !string.IsNullOrEmpty(name)
            && _packageByName.ContainsKey(CanonicalName(name));

        public UnrealPackage FindPackage(string name)
            => string.IsNullOrEmpty(name) ? null
             : (_packageByName.TryGetValue(CanonicalName(name), out var p) ? p : null);

        // Intrinsic engine classes (UViewport, ...) are registered by C++ in
        // shipped (IMPLEMENT_CLASS) and never serialized as UClass exports —
        // their on-disk witness is the IMPORT tables of the script packages
        // that reference them (e.g. HPMenu.u imports Engine.Viewport for
        // Viewport.WindowsMouseX and PlayerPawn.PreRender's Viewport(...)
        // cast). UELib materialises an imported class lazily; expose it so
        // an intrinsic-classed runtime object (the headless viewport) can
        // carry the class the shipped dynamic-cast bytecode expects.
        public UClass FindImportedClass(string name)
        {
            foreach (var package in _packages)
            {
                if (package?.Imports == null) continue;
                foreach (var import in package.Imports)
                {
                    if (!string.Equals(import.ObjectName.ToString(), name,
                            StringComparison.OrdinalIgnoreCase)) continue;
                    if (!string.Equals(import.ClassName.ToString(), "Class",
                            StringComparison.OrdinalIgnoreCase)) continue;
                    if (import.Object is UClass cls) return cls;
                }
            }
            return null;
        }

        // ── THE ONLY PACKAGE LOAD ENTRY ─────────────────────────────────────
        //
        // The catalogue is consulted BEFORE the file is read: a repeated `LoadPackage` +
        // `InitializePackage` builds a SECOND full object graph of the same package (measured:
        // 12 -> 24 -> 36 packages over three world loads; the registry never shrinks). Besides
        // memory, that is a silent identity split: `Find` returned the class from the LAST
        // instance while already built UEObjects held the class from the FIRST.
        //
        // A name match alone is NOT sufficient: the name is only the catalogue key. A different
        // PATH under the same name means different files, and silently picking one is
        // forbidden: loud STOP. The GUID is checked where the package is already parsed
        // (RegisterPackage): before reading the file there is no GUID, and reading it to check
        // would bring back exactly the work this method removes.
        // The same file reached through a symlinked directory (an install behind a link) is the same file: compare the
        // physical path, every link component resolved, not the spelling.
        // Memo by spelling: a link is not re-pointed while the process runs.
        static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> _physical =
            new(StringComparer.Ordinal);

        public static string PhysicalPath(string path)
            => _physical.GetOrAdd(System.IO.Path.GetFullPath(path), p => ResolvePhysical(p, 0));

        static string ResolvePhysical(string path, int depth)
        {
            string full = System.IO.Path.GetFullPath(path);
            string root = System.IO.Path.GetPathRoot(full) ?? "";
            string cur = root;
            foreach (string part in full.Substring(root.Length).Split(System.IO.Path.DirectorySeparatorChar,
                         StringSplitOptions.RemoveEmptyEntries))
            {
                cur = System.IO.Path.Combine(cur, part);
                System.IO.FileSystemInfo info = System.IO.Directory.Exists(cur) ? new System.IO.DirectoryInfo(cur)
                    : new System.IO.FileInfo(cur);
                if (info.Exists && info.LinkTarget is not null && depth < 32
                    && info.ResolveLinkTarget(true) is System.IO.FileSystemInfo target)
                    cur = ResolvePhysical(target.FullName, depth + 1);
            }
            return cur;
        }

        public UnrealPackage GetOrLoadPackage(string path,
            UnrealPackage.InitFlags flags = UnrealPackage.InitFlags.All)
        {
            if (string.IsNullOrEmpty(path)) throw new ArgumentNullException(nameof(path));
            string name = CanonicalName(path);
            if (_packageByName.TryGetValue(name, out UnrealPackage existing))
            {
                string had = existing.FullPackageName, want = System.IO.Path.GetFullPath(path);
                if (!string.Equals(PhysicalPath(had), PhysicalPath(want),
                        StringComparison.OrdinalIgnoreCase))
                    throw new System.IO.InvalidDataException(
                        $"package name collision: '{name}' is already loaded from '{had}', "
                        + $"refusing to also load '{want}' — two different files cannot share "
                        + "one linker name");
                return existing;                       // the file is NOT reopened
            }
            var package = HP1.UEScript.UEPackageOpen.Load(path, System.IO.FileAccess.Read);
            package.InitializePackage(flags);
            RegisterPackage(package);
            return package;
        }

        // Idempotent by CATALOGUE, not by instance identity (a reference comparison let a
        // second parse of the same file through).
        //
        // The FIRST registered wins: its classes are already handed out to live objects. A
        // second instance with the same name is accepted as a duplicate ONLY if GUID and path
        // match; a mismatch in either means two different packages under one linker name,
        // which is a STOP, not a silent choice.
        //
        // Returns true if the package was actually accepted.
        public bool RegisterPackage(UnrealPackage package)
        {
            if (package == null || _packages.Contains(package)) return false;
            string name = CanonicalName(package.PackageName);
            if (_packageByName.TryGetValue(name, out UnrealPackage had))
            {
                if (!string.Equals(had.GUID, package.GUID, StringComparison.OrdinalIgnoreCase))
                    throw new System.IO.InvalidDataException(
                        $"package identity conflict: '{name}' already registered with GUID "
                        + $"{had.GUID} from '{had.FullPackageName}', now offered GUID "
                        + $"{package.GUID} from '{package.FullPackageName}'");
                if (!string.Equals(had.FullPackageName, package.FullPackageName,
                        StringComparison.OrdinalIgnoreCase))
                    throw new System.IO.InvalidDataException(
                        $"package path conflict: '{name}' (GUID {had.GUID}) already registered "
                        + $"from '{had.FullPackageName}', now offered from "
                        + $"'{package.FullPackageName}'");
                return false;                          // same package, already catalogued
            }
            _packageByName[name] = package;
            _packages.Add(package);
            // A new package may resolve an import that did not resolve before.
            _childCache.Clear(); Array.Clear(_childMemo); _importPaths.Clear(); Generation++;
            foreach (var export in package.Exports)
            {
                if (!(export.Object is UClass cls)) continue;

                // A cross-package `class X;` declaration is an import stub:
                // unlike a real exported subclass it has no Super. Data-only
                // real classes may legitimately declare zero functions.
                if (_classByName.TryGetValue(cls.Name, out UClass previous)
                    && !IsImportStub(previous) && IsImportStub(cls))
                {
                    // Keep the already registered real export.
                }
                else
                {
                    _classByName[cls.Name] = cls;
                }

                foreach (UFunction function in cls.EnumerateFields<UFunction>())
                {
                    int index = function.NativeToken;
                    if (index > 0 && !_functionByNativeIndex.ContainsKey(index))
                        _functionByNativeIndex[index] = function;
                }
            }
            return true;
        }

        // A MAP PACKAGE THAT DEFINES ITS OWN CLASSES (D-85a, community maps) is catalogued for the level's lifetime only:
        // UGameEngine::LoadMap resets the old level's loaders and collects it (ResetLoaders, Engine.dll.c:246663;
        // CollectGarbage(RF_Native), :247126), so its classes do not outlive the level. Without the release a later level
        // saw the old map's classes by short name (Find) and in ANY_PACKAGE lookups (GetNextInt: "classes in several
        // packages"). The level teardown (UELevelRuntime.ResetWorld) releases by the level's package name.
        readonly List<UnrealPackage> _levelPackages = new List<UnrealPackage>();

        public void RegisterLevelPackage(UnrealPackage package)
        {
            if (RegisterPackage(package)) _levelPackages.Add(package);
        }

        // The one release routine of the registry: every table that can hold the package's objects or an answer computed
        // through them goes. Returns the released classes (null: nothing released) so the owners of per-class state outside
        // the registry (the interpreter's default bags and ClassUnique, the frame producer's parent defaults) drop theirs.
        // Identity-keyed pure layout caches (UEProps, ShippedLayout, param descriptors) only keep the dead objects alive:
        // a released object is never looked up again, so they cannot answer wrongly.
        public HashSet<UClass> ReleaseLevelPackage(string packageName)
        {
            int i = _levelPackages.FindIndex(p => string.Equals(CanonicalName(p.PackageName), CanonicalName(packageName), StringComparison.OrdinalIgnoreCase));
            if (i < 0) return null;
            UnrealPackage gone = _levelPackages[i];
            _levelPackages.RemoveAt(i);
            var classes = new HashSet<UClass>(HP1.UEScript.UERefComparer<UClass>.Instance);
            foreach (var export in gone.Exports)
                if (export.Object is UClass cls) classes.Add(cls);
            _packages.Remove(gone);
            _packageByName.Remove(CanonicalName(gone.PackageName));
            // The short-name and native-index tables as if the package had never been registered: the same pass over
            // the remaining packages in their registration order.
            var rest = new List<UnrealPackage>(_packages);
            _packages.Clear(); _packageByName.Clear(); _classByName.Clear(); _functionByNativeIndex.Clear();
            foreach (UnrealPackage p in rest) RegisterPackage(p);
            // Answers that went through the catalogue (enum by name, IsA / IsChildOf along CanonicalSuper) are recomputed.
            _enumNames.Clear(); _childCache.Clear(); Array.Clear(_childMemo); _isACache.Clear(); Array.Clear(_isAMemo); _importPaths.Clear(); Generation++;
            // A released class's load rank goes with it; a later class of the same name ranks as newly loaded.
            foreach (UClass cls in classes)
                if (_rankOwner.TryGetValue(cls.Name, out UClass owner) && ReferenceEquals(owner, cls))
                { _loadRank.Remove(cls.Name); _rankOwner.Remove(cls.Name); }
            return classes;
        }

        public UClass Find(string name)
        {
            UECoreOwner.Check("UEClassRegistry.Find");
            return string.IsNullOrEmpty(name) ? null : (_classByName.TryGetValue(name, out UClass cls) ? cls : null);
        }

        // Class by PACKAGE and name, as the linker resolves an import (ULinkerLoad by Outer
        // package and name). A short name is ambiguous: HagridHutRock, LevShadow,
        // SavePointFloatBook exist both in HPModels (Actor) and in HProps (HProps); Find(name)
        // returns the last registered. Package not catalogued or class not in it: short lookup.
        public UClass Find(string packageName, string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            // ExactClass: the first export of the package that is a class of that name, no import stub (kept per catalogue)
            return (string.IsNullOrEmpty(packageName) ? null : ExactClass(packageName, name)) ?? Find(name);
        }

        // Import package = root of its Outer chain (ULinkerLoad::CreateImport).
        public static string ImportPackageName(UnrealPackage package, UELib.UImportTableItem import)
        {
            string pkg = null;
            int outer = (int)import.OuterIndex;
            while (outer < 0 && -outer - 1 < package.Imports.Count)
            {
                var o = package.Imports[-outer - 1];
                pkg = o.ObjectName.ToString();
                outer = (int)o.OuterIndex;
            }
            return pkg;
        }

        // Import stub -> real class of the SAME package (the stub's Outer).
        // Port (CPU only, 2026-12-21 perf/hp3-script): the answer per stub while the catalogue is the same (Generation; a
        // pure function of the stub and the catalogue). Find(package, name) scans the package's whole export table, and
        // CanonicalSuper asks it at every cross-package hop of every class-chain walk.
        public UClass FindForStub(UClass stub)
        {
            if (stub is null) return null;
            lock (_stubCanon)
            {
                if (_stubCanonGen != Generation) { _stubCanon.Clear(); _stubCanonGen = Generation; }
                if (_stubCanon.TryGetValue(stub, out UClass known)) return known;
            }
            string package = stub.Outer is UClass ? null : stub.Outer?.Name?.ToString();
            UClass found = Find(package, stub.Name);
            // kept once the stub's package has no raw class left (a raw class reads as a stub: the scan could still change)
            if (PackageClassesLoaded(package)) lock (_stubCanon) if (_stubCanonGen == Generation) _stubCanon[stub] = found;
            return found;
        }
        readonly Dictionary<UClass, UClass> _stubCanon = new(HP1.UEScript.UERefComparer<UClass>.Instance);
        // every UClass export of the package deserialized (monotonic: a deserialized class stays so); a package not catalogued: true
        bool PackageClassesLoaded(string packageName)
        {
            if (string.IsNullOrEmpty(packageName) || !_packageByName.TryGetValue(packageName, out UnrealPackage package)) return true;
            lock (_classesLoaded) if (_classesLoaded.Contains(package)) return true;
            foreach (var export in package.Exports)
                if (export.Object is UClass cls && (cls.DeserializationState & UObject.ObjectState.Deserialized) == 0) return false;
            lock (_classesLoaded) _classesLoaded.Add(package);
            return true;
        }
        readonly HashSet<UnrealPackage> _classesLoaded = new(HP1.UEScript.UERefComparer<UnrealPackage>.Instance);
        int _stubCanonGen = -1;

        // ── ENUM VALUE NAMES BY INDEX ───────────────────────────────────────
        //
        // Needed where shipped reads an engine table: `UInput::GetKeyName`
        // (Engine.dll.c:72765) takes a key name as `EInputKey->Names(key)`, and
        // `UInput::StaticConstructor` (:251065) builds Aliases and RawKeys the same way,
        // iterating the same enum 0..0xFE. So the key name table IS package data, not a list
        // one may make up.
        //
        // Returns null if no enum with that name is in the catalogue: the caller decides
        // what to do next, not this method.
        //
        // `outer` names the declaring class when the name is not unique: Engine.u declares EInputKey TWICE, in Actor
        // (240..243 = IK_JoyPovUp/Down/Left/Right) and in Console (240..243 = IK_UnknownF0..F3). UInput::UInput takes
        // Actor's: StaticFindObjectChecked(UEnum, AActor::StaticClass(), "EInputKey") (Engine.dll.c:84290-84292).
        readonly Dictionary<string, IReadOnlyList<string>> _enumNames =
            new Dictionary<string, IReadOnlyList<string>>(UEPropNameComparer.Instance);

        public IReadOnlyList<string> EnumNames(string name, string outer = null)
        {
            if (string.IsNullOrEmpty(name)) return null;
            string cacheKey = outer is null ? name : outer + "." + name;
            if (_enumNames.TryGetValue(cacheKey, out IReadOnlyList<string> cached)) return cached;
            foreach (UnrealPackage package in _packages)
                foreach (var export in package.Exports)
                {
                    if (export.Object is not UEnum found) continue;
                    if (!string.Equals(found.Name, name, StringComparison.OrdinalIgnoreCase)) continue;
                    if (outer is not null && !string.Equals(found.Outer?.Name, outer, StringComparison.OrdinalIgnoreCase)) continue;
                    var names = new List<string>();
                    foreach (var value in found.Names) names.Add(value.ToString());
                    _enumNames[cacheKey] = names;
                    return names;
                }
            return null;
        }

        public UFunction FindByNativeIndex(int index)
            => _functionByNativeIndex.TryGetValue(index, out UFunction function)
                ? function : null;

        // Stitch the class inheritance chain across HP1's package split: a
        // cross-package Super may resolve to an import STUB (no body). Replace
        // it with the real exported class of the same FName when one exists,
        // otherwise keep the direct Super. This is the single hop the VM's
        // parent-walks use (defaults loading, IsA, state/field lookup).
        public UClass CanonicalSuper(UClass cls)
        {
            if (cls?.Super is not UClass sup) return null;
            if (IsImportStub(sup))
            {
                UClass canon = FindForStub(sup);
                if (canon != null && !ReferenceEquals(canon, sup) && !IsImportStub(canon))
                    return canon;
            }
            return sup;
        }

        // UObject::IsA — true if cls or any canonical ancestor matches
        // targetName (case-insensitive). Name-based IsA is exactly UObject::execIsA
        // (native 303, Core.dll.c:44651): comparing the FName index along the SuperField chain
        // (FName, case-insensitive). DynamicCast/MetaCast go by class identity (IsChildOfClass).
        // The result is a function of (class, name) and does not change after packages load;
        // the tick asks it for every actor (ParticleFX, PlayerPawn, BaseCam...), so it is cached.
        readonly Dictionary<UClass, Dictionary<string, bool>> _isACache = new(HP1.UEScript.UERefComparer<UClass>.Instance);

        // UClass::IsChildOf by class IDENTITY (Core.dll execDynamicCast
        // 0x10134330..0x10134398: walk Class/SuperField, `cmp eax, esi` on the pointer at
        // 0x1013436c; execClassIsChildOf 0x10141b50 likewise).
        // Import stubs are canonicalised by the (package, name) pair: HPModels.LevShadow and
        // HProps.LevShadow are DIFFERENT classes; matching names mean nothing. Name-based
        // IsA(name) (ClassIsA below) is a separate semantics.
        // The answer for a class pair does not change while the catalogue is the same: the
        // chain walk with import canonicalisation allocated name strings at every step
        // (AllActors iterators call this per actor). Reset in RegisterPackage.
        readonly Dictionary<UClass, Dictionary<UClass, bool>> _childCache = new(HP1.UEScript.UERefComparer<UClass>.Instance);

        public bool IsChildOfClass(UClass test, UClass parent)
        {
            if (test is null || parent is null) return false;
            int h = (System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(test) * 31
                     + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(parent)) & (ChildMemoSize - 1);
            ref ChildHit m = ref _childMemo[h];
            if (ReferenceEquals(m.T, test) && ReferenceEquals(m.P, parent)) return m.R;
            if (!_childCache.TryGetValue(test, out var byParent))
                _childCache[test] = byParent = new Dictionary<UClass, bool>(HP1.UEScript.UERefComparer<UClass>.Instance);
            if (!byParent.TryGetValue(parent, out bool r)) byParent[parent] = r = IsChildOfClassUncached(test, parent);
            m = new ChildHit { T = test, P = parent, R = r };
            return r;
        }

        // Port (CPU only): direct-mapped memo in front of _childCache by reference identity of the two classes (AllActors
        // and the actor walks ask per actor); cleared wherever _childCache is. Single-threaded like _childCache.
        struct ChildHit { public UClass T, P; public bool R; }
        const int ChildMemoSize = 4096;
        readonly ChildHit[] _childMemo = new ChildHit[ChildMemoSize];

        bool IsChildOfClassUncached(UClass test, UClass parent)
        {
            UClass Canon(UClass c) => IsImportStub(c) ? (FindForStub(c) ?? c) : c;
            UClass target = Canon(parent);
            for (UClass c = Canon(test); c != null; c = CanonicalSuper(c))
                if (ReferenceEquals(Canon(c), target)) return true;
            return false;
        }

        public bool ClassIsA(UClass cls, string targetName)
        {
            if (string.IsNullOrEmpty(targetName) || cls is null) return false;
            int h = (System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(cls) * 31
                     + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(targetName)) & (IsAMemoSize - 1);
            IsAHit m = System.Threading.Volatile.Read(ref _isAMemo[h]);
            if (m is not null && ReferenceEquals(m.C, cls) && ReferenceEquals(m.T, targetName)) return m.R;
            bool r;
            lock (_isACache) r = ClassIsASlow(cls, targetName);
            System.Threading.Volatile.Write(ref _isAMemo[h], new IsAHit(cls, targetName, r));
            return r;
        }

        // Port (CPU only): direct-mapped memo in front of _isACache by reference identity of the class and the target string
        // (call sites pass literals). Both caches are invalidated only by ReleaseLevelPackage (a class's ancestry does not
        // change while the catalogue does not). An entry is one immutable object and the slow path takes a lock: the frame
        // projection asks from several threads (WorldFrameProjector.FreshMemos).
        sealed class IsAHit
        {
            public readonly UClass C; public readonly string T; public readonly bool R;
            public IsAHit(UClass c, string t, bool r) { C = c; T = t; R = r; }
        }
        const int IsAMemoSize = 8192;
        readonly IsAHit[] _isAMemo = new IsAHit[IsAMemoSize];

        bool ClassIsASlow(UClass cls, string targetName)
        {
            if (!_isACache.TryGetValue(cls, out var byName))
                _isACache[cls] = byName = new Dictionary<string, bool>(UEPropNameComparer.Instance);
            if (byName.TryGetValue(targetName, out bool known)) return known;
            bool result = false;
            for (UClass c = cls; c != null; c = CanonicalSuper(c))
                if (string.Equals(c.Name, targetName, StringComparison.OrdinalIgnoreCase))
                { result = true; break; }
            byName[targetName] = result;
            return result;
        }

        // Find a NON-class export object by name across all registered packages
        // (RegisterPackage only caches UClass exports). Used to resolve data
        // objects like the native UGesture instances ('FlipPattern' etc.) whose
        // serialized Points feed the gesture-lesson scorer. Accessing e.Object
        // makes UELib deserialize the object (and its Properties).
        //
        // A query WITH DOTS is a FULL path ('HPParticle.hp_fx.General.les_spellbackgrnd'):
        // it is compared by canonical identity PackageName + '.' + GetPath() (UELib GetPath
        // builds only the Outer chain, without the package name). There is no fallback from a
        // full path to the leaf: leaves of the two catalogues have 110 collisions (see the
        // measurement in HP1TextureBank), so a leaf would pick a foreign object.
        // ULinkerLoad::FindExportIndex with OuterIndex = INDEX_NONE (-1), as StaticLoadObject
        // calls it via ULinkerLoad::Create (Core 0x1014a2f0 -> 0x1014a120; the outer compare is
        // skipped at -1, 0x1014a1cb..1d8): the export is looked up in the package by NAME and
        // EXACT class name, the path group does not participate. Returns all matches IN TABLE
        // ORDER; shipped returns the first in the hash chain = the last by index (see
        // VerifyImportPath).
        public List<UObject> FindExportsByNameAndClass(string packageName, string leaf, string className)
        {
            var hits = new List<UObject>();
            var pkg = FindPackage(packageName);
            if (pkg is null || string.IsNullOrEmpty(leaf)) return hits;
            foreach (var e in pkg.Exports)
            {
                if (!string.Equals(e.ObjectName.ToString(), leaf, StringComparison.OrdinalIgnoreCase)) continue;
                string cls = e.Class?.ObjectName.ToString() ?? "Class";
                if (className is not null && !string.Equals(cls, className, StringComparison.OrdinalIgnoreCase)) continue;
                var o = e.Object;
                if (o != null) hits.Add(o);
            }
            return hits;
        }

        // THE SAME RULE FOR A RESOURCE PACKAGE (.utx/.uax/.umx/...) that the script registry
        // does not load: the export table is read from disk once, a match is NAME + EXACT class,
        // the group does not participate (FindExportIndex with OuterIndex=-1). Install root =
        // parent of the directory of any loaded .u (System/). Returns full match paths
        // "Package.Group....Name", built along the outer chain of the export table.
        readonly Dictionary<string, UnrealPackage> _resourcePackages =
            new Dictionary<string, UnrealPackage>(StringComparer.OrdinalIgnoreCase);
        // The file of a package name: HP1.UEScript.UEInstallPath.PackageFile (the [Core.System] path order).
        // Distinguishable on "Editor": System/Editor.u and Textures/Editor.utx; shipped takes Editor.u.

        public List<string> FindResourceExportPaths(string packageName, string leaf, string className)
        {
            var hits = new List<string>();
            if (string.IsNullOrEmpty(packageName) || string.IsNullOrEmpty(leaf) || _packages.Count == 0) return hits;
            UnrealPackage pkg = ResourceExportTable(packageName);
            if (pkg is null) return hits;
            foreach (var e in pkg.Exports)
            {
                if (!string.Equals(e.ObjectName.ToString(), leaf, StringComparison.OrdinalIgnoreCase)) continue;
                string cls = e.Class?.ObjectName.ToString() ?? "Class";
                if (className is not null && !string.Equals(cls, className, StringComparison.OrdinalIgnoreCase)) continue;
                var parts = new List<string> { e.ObjectName.ToString() };
                for (UObjectTableItem o = e.Outer; o is not null; o = o.Outer) parts.Insert(0, o.ObjectName.ToString());
                hits.Add(packageName + "." + string.Join(".", parts));
            }
            return hits;
        }

        // HP3 UObject::StaticLoadObject(ObjectClass, NULL, Name, NULL, Flags, NULL) as execDynamicLoadObject calls it, up to the
        // object it hands back: the package table, the export index (from 1) and the export's full path; null = None.
        // ResolveName(&Outer, &Name, Create 1, Throw 1) [HP3 Core 0x10148440]: an "ini:"/"usr:" name is a config lookup (not
        // ported: loud); every part before the last '.' becomes a package (CreatePackage), the last is the object's name.
        // The top-level Outer's linker (GetPackageLinker with LOAD_Throw [0x10149ea3]): no package file -> the throw is caught
        // and SafeLoadError (Catch_10149fa1) only logs under LOAD_NoWarn -> None. Linker->Create (FUN_101320f0, Checked 0):
        // FindExportIndex(ObjectClass->Name, ObjectClass->Outer->Name, Name, INDEX_NONE) -> CreateExport, which makes nothing
        // for an export whose flags miss the client/server context (LOAD_Verify 0x10 is not passed). Not found: StaticFindObject
        // (ObjectClass, Outer, Name) [0x10149f1f]: the objects of a package with a file are made only by its one linker, so a
        // file package's object the linker did not find is not in memory either -> ObjectNotFound throw, caught -> None.
        // The catch's GObjPackageRemap retry (only UnrealI -> UnrealShare) is not ported: loud.
        // Original: Core.dll ?StaticLoadObject@UObject@@SAPAV1@PAVUClass@@PAV1@PBG2KPAVUPackageMap@@@Z [HP3 0x10149e40]
        // Original: Core.dll ?ResolveName@UObject@@CAHAAPAV1@AAPBGHH@Z [HP3 0x10148440]
        // Original: not exported: FUN_101320f0 [HP3 Core 0x101320f0] (ULinkerLoad::Create; UnwindF "ULinkerLoad::Create" in Catch_101321d5)
        public (UnrealPackage Table, int Export, string Path)? Hp3StaticLoadObject(string name, string classPackage, string className)
        {
            name ??= "";
            if (name.StartsWith("ini:", StringComparison.OrdinalIgnoreCase) || name.StartsWith("usr:", StringComparison.OrdinalIgnoreCase))
                throw new NotSupportedException($"HP3 StaticLoadObject '{name}': a config-key name (ResolveName's GConfig lookup) is not ported");
            string[] parts = name.Split('.');
            if (parts.Length < 2) return null;   // Outer NULL: GetPackageLinker throws PackageResolveFailed [HP3 Core 0x10149920 body] -> None
            if (Array.Exists(parts[..^1], p => p.Length == 0)) throw new NotSupportedException($"HP3 StaticLoadObject '{name}': an empty package name part is not ported");
            // An empty object name ("AllDialog." $ "", harry's GlaciusSounds_Talk_String[1]): FName::FName(L"", FNAME_Add)
            // is NAME_None (`cmp word ptr [ebx], 0` -> Index 0 at 0x1013ae71), the name Linker->Create looks for; a miss then
            // ends in StaticFindObject's FName(Name, FNAME_Find) == NAME_None -> NULL [0x1013ed57] -> ObjectNotFound -> None.
            string leaf = parts[^1].Length == 0 ? "None" : parts[^1];
            if (string.Equals(parts[0], "UnrealI", StringComparison.OrdinalIgnoreCase))
                throw new NotSupportedException("HP3 StaticLoadObject: package UnrealI (the GObjPackageRemap retry) is not ported");
            UnrealPackage table = FindPackage(parts[0]) ?? ResourceExportTable(parts[0]);
            // no file: GetPackageLinker returns NULL without a throw only for a package with a DLL handle (+0x2c, LOAD_AllowDll),
            // then StaticFindObject looks among its native objects (not ported: loud); otherwise PackageNotFound -> None
            if (table?.Exports is null && _packages.Count > 0 && UEInstallPath.File(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(_packages[0].FullPackageName), parts[0] + ".dll")) is not null)
                throw new NotSupportedException($"HP3 StaticLoadObject '{name}': a package with a DLL and no file is not ported");
            if (table?.Exports is null) return null;
            if (ResourcePackageFile(parts[0]) is { } file && file.EndsWith(".unr", StringComparison.OrdinalIgnoreCase))
                throw new NotSupportedException($"HP3 StaticLoadObject '{name}': an object of a map package is not ported");
            int k = Hp3FindExportIndex(table, parts[0], className, classPackage, leaf, -1);
            if (k < 0) return null;
            UExportTableItem e = table.Exports[k];
            if ((e.ObjectFlags & 0x30000) == 0) return null;   // CreateExport: RF_LoadForClient | RF_LoadForServer missing
            var chain = new List<string> { e.ObjectName.ToString() };
            for (UObjectTableItem o = e.Outer; o is not null; o = o.Outer) chain.Insert(0, o.ObjectName.ToString());
            return (table, k + 1, parts[0] + "." + string.Join(".", chain));
        }

        // ObjectClass->GetOuter()->Name and ObjectClass->Name. A class with no script export (Core.Class) is an import stub of the
        // package whose bytecode named it; its Outer is the import of its own package.
        public (string Package, string Name) Hp3ClassPath(UClass objectClass)
        {
            UClass cls = Canonical(objectClass ?? throw new InvalidOperationException("HP3 StaticLoadObject: ObjectClass NULL (appFailAssert UnObj.cpp 0x9ad)"));
            return ((IsImportStub(cls) ? cls.Outer?.Name : cls.Package?.PackageName) ?? throw new System.IO.InvalidDataException($"class {cls.Name}: no package"), cls.Name);
        }

        // ULinkerLoad::FindExportIndex(ClassName, ClassPackage, ObjectName, PackageIndex), index from 0 or -1. The hash walk: an
        // export of that name, outer (any at INDEX_NONE), class package and class name; the chain is built head-first in export
        // order (ULinkerLoad ctor FUN_10132200, the ExportHash loop after appMD5Final), so the LAST such export wins. HP3 only (not
        // in HP2's 0x1014b9b0): then every export in table order of that name and outer whose class (IndexToObject FUN_10131630;
        // a UClass) has ClassName on its SuperField chain. Neither: ClassName Mesh is retried once as LodMesh.
        // Original: not exported: FUN_10131f10 [HP3 Core 0x10131f10] (ULinkerLoad::FindExportIndex; UnwindF "ULinkerLoad::FindExportIndex" in Catch_101320d0, called by ULinkerLoad::Create 0x101320f0)
        public int Hp3FindExportIndex(UnrealPackage table, string packageName, string className, string classPackage, string objectName, int packageIndex)
        {
            bool Eq(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
            bool Here(UExportTableItem e) => packageIndex == -1 || (int)e.OuterIndex == packageIndex;
            // Port (CPU only): the exports of that name in table order, from an index of the table made once
            List<int> named = _exportsNamed.GetValue(table, static t =>
            {
                var by = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);
                for (int k = 0; k < t.Exports.Count; k++)
                {
                    string n = t.Exports[k].ObjectName.ToString();
                    if (by.TryGetValue(n, out var at)) at.Add(k); else by[n] = new() { k };
                }
                return by;
            }).GetValueOrDefault(objectName);
            if (named is null) return -1;
            while (true)
            {
                for (int i = named.Count - 1; i >= 0; i--)
                {
                    int k = named[i];
                    var e = table.Exports[k];
                    if (Here(e) && Eq(ExportClassPackage(e, packageName), classPackage) && Eq(e.Class?.ObjectName.ToString() ?? "Class", className)) return k;
                }
                foreach (int k in named)
                {
                    var e = table.Exports[k];
                    if (!Here(e) || e.Class is null) continue;   // ClassIndex 0: IndexToObject(0) is NULL
                    string cp = ExportClassPackage(e, packageName), cn = e.Class.ObjectName.ToString();
                    UClass c;
                    // a native class with no script export: its static UClass's SuperField (Hp3NativeSuper)
                    while ((c = ExactClass(cp, cn)) is null)
                    {
                        if (Eq(cn, className)) return k;
                        string sup = Hp3NativeSuper.GetValueOrDefault(cp + "." + cn)
                            ?? throw new NotSupportedException($"HP3 FindExportIndex: class {cp}.{cn} of {packageName}.{objectName} has no script export and no native super here (asked {classPackage}.{className})");
                        (cp, cn) = (sup[..sup.IndexOf('.')], sup[(sup.IndexOf('.') + 1)..]);
                    }
                    for (; c is not null; c = CanonicalSuper(c))
                        if (Eq(c.Name, className)) return k;
                }
                if (!Eq(className, "Mesh")) return -1;
                className = "LodMesh";
            }
        }

        readonly System.Runtime.CompilerServices.ConditionalWeakTable<UnrealPackage, Dictionary<string, List<int>>> _exportsNamed = new();

        // HP3 Engine classes with no script export, as the export classes of the packages DynamicLoadObject reads: the SuperClass
        // argument of each IMPLEMENT_CLASS UClass::UClass call (IAT [0x10965460], this in ecx) in Engine.dll's static
        // initializers; UObject::StaticClass() where the push is eax.
        static readonly Dictionary<string, string> Hp3NativeSuper = new(StringComparer.OrdinalIgnoreCase)
        {
            ["Engine.SkeletalMesh"] = "Engine.LodMesh",    // push 0x107edb08 at 0x10649f1b, call 0x10649f2e
            ["Engine.VertMesh"] = "Engine.LodMesh",        // push 0x107edb08 at 0x1064b56b, call 0x1064b57e
            ["Engine.LodMesh"] = "Engine.Mesh",            // push 0x107f94d0 at 0x1064561b, call 0x1064562e
            ["Engine.Mesh"] = "Engine.Primitive",          // push 0x109313a0 at 0x1064705b, call 0x1064706b
            ["Engine.StaticMesh"] = "Engine.Primitive",    // push 0x109313a0 at 0x1064a9ca, call 0x1064a9e0
            ["Engine.Primitive"] = "Core.Object",          // UObject::StaticClass(), call 0x10647ccd
            ["Engine.Sound"] = "Core.Object",              // UObject::StaticClass(), call 0x1063ecbc
            ["Engine.MeshAnimation"] = "Core.Object",      // UObject::StaticClass(), call 0x10649d6d
        };

        // UObject::IsA(Class) for an object whose class has no script export (a SkeletalMesh DynamicLoadObject returned): the
        // Class (+0x24) / SuperField (+0x2c) walk by pointer identity of execDynamicCast [HP3 Core 0x10121ed0, the loop
        // 0x10121f0d..], here by (package, name) along Hp3NativeSuper until a class with a script export, then IsChildOfClass.
        // A native class missing from Hp3NativeSuper is refused (its super is not read from the disassembly yet).
        public bool Hp3IsA(string classPackage, string className, UClass target)
        {
            if (target is null) return false;
            var (tp, tn) = Hp3ClassPath(target);
            string cp = classPackage, cn = className;
            UClass c;
            while ((c = ExactClass(cp, cn)) is null)
            {
                if (string.Equals(cp, tp, StringComparison.OrdinalIgnoreCase) && string.Equals(cn, tn, StringComparison.OrdinalIgnoreCase)) return true;
                string sup = Hp3NativeSuper.GetValueOrDefault(cp + "." + cn)
                    ?? throw new NotSupportedException($"HP3 IsA: class {cp}.{cn} has no script export and no native super here (asked {tp}.{tn})");
                (cp, cn) = (sup[..sup.IndexOf('.')], sup[(sup.IndexOf('.') + 1)..]);
            }
            return IsChildOfClass(c, target);
        }

        // The package of an export's class as ULinkerLoad names it (ClassIndex 0: Core.Class; an export class: this package).
        public static string Hp3ExportClassPackage(UExportTableItem e, string sourcePackage) => ExportClassPackage(e, sourcePackage);

        // Port (CPU only, 2026-12-21 perf/hp3-script): the answer (a miss too) per (package, name), case-insensitive like the
        // comparison, while the catalogue is the same (Generation) and once every class of the package is deserialized (a raw
        // class reads as an import stub, so before that the answer could still change): DynamicLoadObject's
        // FindExportIndex and the IsA of a mesh it returns asked it per export, each a scan of the package's export table.
        UClass ExactClass(string packageName, string name)
        {
            var key = (packageName ?? "", name ?? "");
            lock (_exactClass)
            {
                if (_exactClassGen != Generation) { _exactClass.Clear(); _exactClassGen = Generation; }
                if (_exactClass.TryGetValue(key, out UClass known)) return known;
            }
            UClass found = null;
            bool final = true;
            if (FindPackage(packageName) is { } package)
                foreach (var export in package.Exports)
                    if (export.Object is UClass cls)
                    {
                        if ((cls.DeserializationState & UObject.ObjectState.Deserialized) == 0) final = false;
                        if (found is null && !IsImportStub(cls) && string.Equals(cls.Name, name, StringComparison.OrdinalIgnoreCase)) found = cls;
                    }
            if (final) lock (_exactClass) if (_exactClassGen == Generation) _exactClass[key] = found;
            return found;
        }
        readonly Dictionary<(string, string), UClass> _exactClass = new(PairIgnoreCase.Instance);
        int _exactClassGen = -1;
        sealed class PairIgnoreCase : IEqualityComparer<(string, string)>
        {
            public static readonly PairIgnoreCase Instance = new();
            public bool Equals((string, string) a, (string, string) b)
                => string.Equals(a.Item1, b.Item1, StringComparison.OrdinalIgnoreCase) && string.Equals(a.Item2, b.Item2, StringComparison.OrdinalIgnoreCase);
            public int GetHashCode((string, string) k)
                => HashCode.Combine(StringComparer.OrdinalIgnoreCase.GetHashCode(k.Item1), StringComparer.OrdinalIgnoreCase.GetHashCode(k.Item2));
        }

        // EXACT resource resolution by full path "Package.Group....Name" and class: package,
        // the whole outer chain of the export table, export name and class must all match. No
        // "first by leaf" or other heuristics: no unique match means null. Returns the package
        // file path and the 1-based export index.
        // The answer is kept per (class, path): it is computed only from the package's export table (read once, kept in
        // _resourcePackages, a missing package too) and its file under the install root (_packages[0]'s, which a level
        // release never removes). The HUD asks it every tick (ExistingTextureProxy -> ResourceExportFromDisk): each ask
        // walked the table and the install directories (UEInstallPath stat/scans). Install files do not change in a run.
        readonly Dictionary<string, (string PackagePath, int ExportIndex)?> _resourceExports = new(StringComparer.OrdinalIgnoreCase);

        public (string PackagePath, int ExportIndex)? ResolveResourceExport(string objectPath, string className)
        {
            if (string.IsNullOrEmpty(objectPath) || _packages.Count == 0) return null;
            string key = (className ?? "\0") + "|" + objectPath;   // null: any class
            lock (_resourceExports)
                if (_resourceExports.TryGetValue(key, out var known)) return known;
            var at = ResolveResourceExportUncached(objectPath, className);
            lock (_resourceExports) _resourceExports[key] = at;
            return at;
        }

        (string PackagePath, int ExportIndex)? ResolveResourceExportUncached(string objectPath, string className)
        {
            string[] parts = objectPath.Split('.');
            if (parts.Length < 2) return null;
            UnrealPackage pkg = ResourceExportTable(parts[0]);
            if (pkg is null) return null;
            int found = 0, hits = 0;
            for (int i = 0; i < pkg.Exports.Count; i++)
            {
                var e = pkg.Exports[i];
                string cls = e.Class?.ObjectName.ToString() ?? "Class";
                if (className is not null && !string.Equals(cls, className, StringComparison.OrdinalIgnoreCase)) continue;
                var chain = new List<string> { e.ObjectName.ToString() };
                for (UObjectTableItem o = e.Outer; o is not null; o = o.Outer) chain.Insert(0, o.ObjectName.ToString());
                if (chain.Count != parts.Length - 1) continue;
                bool same = true;
                for (int k = 0; k < chain.Count && same; k++)
                    same = string.Equals(chain[k], parts[k + 1], StringComparison.OrdinalIgnoreCase);
                if (same) { found = i + 1; hits++; }
            }
            if (hits != 1) return null;
            return (ResourcePackageFile(parts[0]), found);
        }

        // A save's package object no catalogued package exports (UELevelRuntime.SaveGame, V.PackageObject): a bytecode
        // literal of a package the script registry does not load (hgame SpellCursor.GetGestureTexture's
        // WetTexture'SpellShapes.SpellFX.FlipendoWet1', a .utx). The original's save is a level package importing it, and
        // the load's linker opens the import's package from the search paths (GetPackageLinker) and takes the export by its
        // outer chain and name (VerifyImport) — no matter whether the running game had loaded it. Same here: that package's
        // table from disk, the exact path, one match; the reference form a path-bearing resource takes everywhere else
        // (defaults, DynamicLoadObject). null: no such package or no single export at that path.
        public UEResourceRef ResourceObjectRef(string objectPath)
        {
            if (ResolveResourceExport(objectPath, null) is not { } at) return null;
            var e = ResourceExportTable(objectPath.Substring(0, objectPath.IndexOf('.'))).Exports[at.ExportIndex - 1];
            return new UEResourceRef(e.Class?.ObjectName.ToString() ?? "Class", e.ObjectName.ToString(), objectPath);
        }

        string ResourcePackageFile(string packageName)
        {
            string systemDir = System.IO.Path.GetDirectoryName(_packages[0].FullPackageName);
            string root = systemDir is null ? null : System.IO.Path.GetDirectoryName(systemDir);
            return root is null ? null : HP1.UEScript.UEInstallPath.PackageFile(root, packageName);
        }

        // Export table of a resource package from disk (once per package).
        // Resource package found on disk via the search paths (its table is readable).
        public bool HasResourcePackage(string packageName)
            => !string.IsNullOrEmpty(packageName) && _packages.Count > 0 && ResourceExportTable(packageName) is not null;

        UnrealPackage ResourceExportTable(string packageName)
        {
            if (_resourcePackages.TryGetValue(packageName, out UnrealPackage pkg)) return pkg;
            string systemDir = System.IO.Path.GetDirectoryName(_packages[0].FullPackageName);
            string root = systemDir is null ? null : System.IO.Path.GetDirectoryName(systemDir);
            string path = root is null ? null : HP1.UEScript.UEInstallPath.PackageFile(root, packageName);
            // Tables only (UELib reads them in LoadPackage): objects are not materialised;
            // the registry need not know the import classes of a resource package.
            if (path is not null) pkg = HP1.UEScript.UEPackageOpen.Load(path, System.IO.FileAccess.Read);
            _resourcePackages[packageName] = pkg;
            return pkg;
        }

        // ── ULinkerLoad::VerifyImport: WHICH EXPORT ANSWERS AN IMPORT ─────────
        //
        // ONE BODY for all import readers (map, binary defaults, text defaults, mesh textures).
        // An import path is not necessarily the path of an existing object: shipped
        // (Core.dll.c:111780-111880, FUN_10149590) searches the export table of the source
        // package along the hash chain (object name, class name, class package) and accepts an
        // export if
        //   * object name and class name match (class package if the caller knows it; the
        //     UnrealI->UnrealShare alias 0x4c/0x50 does not affect HP1);
        //   * the outer import is RESOLVED (SourceIndex != -1):
        //       Export.OuterIndex == SourceIndex + 1  OR  Export.OuterIndex == 0;
        //     the outer is the root package (SourceIndex == -1):
        //       Export.OuterIndex == 0.
        //     So a TOP-level export passes for any outer.
        // The first match in the hash chain wins. The chain is built by inserting at the HEAD
        // in increasing export index (Core.dll.c:29644-29688:
        // `Export.HashNext = Hash[h]; Hash[h] = i`), so among several matches the export with
        // the LARGEST index wins. Class `Mesh` not found: retry with `LodMesh` (111866-111871).
        // An export without RF_Public (flag 4) is rejected by shipped with FailedImportPrivate;
        // here null.
        //
        // Measured: HPBase.u imports HPEdit.Icons.Icons.station/flash, while HPEdit.utx holds
        // Icons.station; the live original 1.53 yields HPEdit.Icons.station
        // (baseStation/SneakBaseStation/TriggeredViewFlash, 85 actors). Lev3_Troll imports
        // HPSounds.Hub3_sfx.Hub5_sfx...., while group Hub5_sfx sits at the top level of HPSounds.
        //
        // chain is from the root: [0] root package, then (name, class, class package | null).
        // Returns the path of the FOUND export; null if the package is unknown or the chain did
        // not resolve (the consumer refuses loudly).
        public string VerifyImportPath(IReadOnlyList<(string Name, string ClassName, string ClassPackage)> chain)
            => VerifyImport(chain, out _);

        // ── AN IMPORT VerifyImport CANNOT RESOLVE: None OR A FAILED LOAD ─────
        //
        // Shipped (Core 0x10149bc8..0x10149d28, decompile Core.dll.c:31652-31700): when no export answers the import,
        // the import's class is tested for CLASS_SafeReplace (`test byte [class+0x488], 0x40` at 0x10149bc8). Set:
        // XObject stays null and VerifyImport returns at 0x10149d28 with no error — the reference loads as None
        // (CreateImport hands back the null XObject). The only trace is GLog "Missing %s %s" (0x101b30fc: class name,
        // import full name), written only when [0x101dc430] is set = ParseParam(cmdline, "CONFLICTS")
        // (Core.dll.c:3747). Not set: GLog line (0x10149d7b) and appThrowf(FailedImport "Can't find %s in file '%s'")
        // — the package load fails.
        // Here: the found export's path; null (None) when every outer resolved and only the leaf, of a SafeReplace
        // class, did not; otherwise the literal chain path, which the consumer refuses loudly.
        // HP3 (Core FUN_10130be0, named by its appUnwindf "ULinkerLoad::VerifyImport" [HP3 0x10130be0]): no SafeReplace
        // test. A miss with a SourceLinker (0x10130fc2..0x1013106e) looks the import's class up by name in memory
        // (StaticFindObject UPackage, then UClass) and the object in the root package; no object -> GLog "Missing %s %s",
        // XObject null, return: None, whatever the class. A missed outer (a group) is such a None too, and its inner
        // import is still matched, with SourceIndex -1 (top-level exports only, 0x10130e5a..0x10130e73) - VerifyImport
        // continues past it. The in-memory lookup finds what no file holds: a native class (a Class import, kept as its
        // literal path: the registry's class) - any other object of a file package is made only by its linker, so a miss is
        // None. Not distinguished: a class not in memory (0x10131119: "Failed import", appThrowf FailedImport unless the
        // linker's LoadFlags 0x1000) also answers None here. Proven for static mesh materials by tools/hp3/smmaterials_judge.py.
        public string ResolveImportPath(IReadOnlyList<(string Name, string ClassName, string ClassPackage)> chain)
        {
            string path = VerifyImport(chain, out int failedLevel);
            if (path is not null) return path;
            string literal = string.Join(".", System.Linq.Enumerable.Select(chain, c => c.Name));
            bool hp3 = HP1.UEScript.UEGameProfile.Current.Game == HP1.UEScript.UEEdition.Game.HP3
                && !string.Equals(chain[^1].ClassName, "Class", StringComparison.OrdinalIgnoreCase);
            if (failedLevel != chain.Count - 1 || !(hp3 || IsSafeReplace(chain[failedLevel].ClassPackage, chain[failedLevel].ClassName)))
                return literal;
            if (_missingSafeReplace.Add(literal))
                HP1.Core.UETrace.Info(hp3 ? $"Missing {chain[failedLevel].ClassName} {literal} — import loads as None (HP3 VerifyImport 0x1013106e)"
                    : $"Missing {chain[failedLevel].ClassName} {literal} — CLASS_SafeReplace import, loads as None "
                    + "(VerifyImport 0x10149bc8; the original writes this line only under -CONFLICTS)");
            return null;
        }

        readonly HashSet<string> _missingSafeReplace = new(StringComparer.OrdinalIgnoreCase);

        // VerifyImport's answer per (package, import index), as UEActorGraphLoader.ResolveImportObjectPath asks it; valid while
        // the catalogue is unchanged, so RegisterPackage and ReleaseLevelPackage clear it. Keyed weakly: a map package
        // the actor-graph loader opens per load is no catalogue package, and a strong key kept every loaded world's
        // package (~9 MB per map/save load, audit/memory_growth.sh --travel).
        readonly System.Runtime.CompilerServices.ConditionalWeakTable<UnrealPackage, Dictionary<int, string>> _importPaths = new();
        internal Dictionary<int, string> ImportPaths(UnrealPackage package) => _importPaths.GetValue(package, _ => new Dictionary<int, string>());

        // ClassFlags (Class+0x488) as VerifyImport reads them. The class is found BY NAME — the original's own key:
        // StaticFindObject(UPackage, NULL, *Import.ClassPackage) (Core 0x10149b52), then StaticFindObject(UClass, that
        // package, *Import.ClassName) (0x10149b7a), both FName lookups (case-insensitive); no class -> not SafeReplace
        // (je 0x10149c89). A class with a script export: the package's own value — UClass::Serialize reads ClassFlags
        // straight from the .u (Core 0x1012b3c5..0x1012b3d0, Core.dll.c:4199). Otherwise the static flags of the native
        // UClass ctor stand (NativeSafeReplace).
        bool IsSafeReplace(string classPackage, string className)
        {
            if (string.IsNullOrEmpty(className)) return false;
            if (classPackage is not null && FindPackage(classPackage) is { } pkg)
                foreach (var e in pkg.Exports)
                    if (e.Object is UClass c && !IsImportStub(c) && string.Equals(c.Name, className, StringComparison.OrdinalIgnoreCase))
                        return (c.ClassFlags & 0x40) != 0;
            return classPackage is not null && NativeSafeReplace.Contains(classPackage + "." + className);
        }

        // Native classes whose static ClassFlags carry CLASS_SafeReplace (0x40): every IMPLEMENT_CLASS ctor call in
        // Engine.dll (112 calls of UClass::UClass via the IAT slot 0x10608f7c) whose InClassFlags immediate has bit 0x40,
        // name = the InNameStr literal: Sound `push 0x40` 0x1038064b (name 0x104d53c6), Music 0x1038184b (0x104d53f6),
        // Texture 0x1042229f (0x104dbb2e), Palette 0x10423cab (0x104dbbbe); package literal "Engine" (0x104d36b0).
        // Texture and Palette also have Engine.u script exports, whose serialized flags win above.
        static readonly HashSet<string> NativeSafeReplace = new(StringComparer.OrdinalIgnoreCase)
            { "Engine.Sound", "Engine.Music", "Engine.Texture", "Engine.Palette" };

        // Original: Core.dll not exported: FUN_10130be0 [HP3 0x10130be0] (ULinkerLoad::VerifyImport: its appUnwindf string, Catch_101312bb)
        string VerifyImport(IReadOnlyList<(string Name, string ClassName, string ClassPackage)> chain, out int failedLevel)
        {
            failedLevel = 0;
            if (chain is null || chain.Count < 2 || _packages.Count == 0) return null;
            string root = chain[0].Name;
            UnrealPackage source = FindPackage(root) ?? ResourceExportTable(root);
            if (source?.Exports is null) return null;
            int sourceIndex = -1;                       // SourceIndex of the outer import
            for (int level = 1; level < chain.Count; level++)
            {
                var want = chain[level];
                UExportTableItem hit = FindImportExport(source, want.Name, want.ClassName, want.ClassPackage, sourceIndex, root);
                if (hit is null && string.Equals(want.ClassName, "Mesh", StringComparison.OrdinalIgnoreCase))
                    hit = FindImportExport(source, want.Name, "LodMesh", want.ClassPackage, sourceIndex, root);
                // HP3: a missed group is None and the next level is matched at the top level (ResolveImportPath)
                if (hit is null && level < chain.Count - 1 && HP1.UEScript.UEGameProfile.Current.Game == HP1.UEScript.UEEdition.Game.HP3) { sourceIndex = -1; continue; }
                if (hit is null) { failedLevel = level; return null; }
                // not public: FailedImportPrivate is thrown (Core.dll.c:31600) — never None
                if ((hit.ObjectFlags & 0x4) == 0) { failedLevel = -1; return null; }
                sourceIndex = hit.Index;
            }
            var parts = new List<string>();
            for (UObjectTableItem o = source.Exports[sourceIndex]; o is not null; o = o.Outer)
                parts.Insert(0, o.ObjectName.ToString());
            return root + "." + string.Join(".", parts);
        }

        static UExportTableItem FindImportExport(UnrealPackage source, string name, string className,
            string classPackage, int outerSourceIndex, string sourcePackage)
        {
            UExportTableItem best = null;
            foreach (var e in source.Exports)
            {
                if (!string.Equals(e.ObjectName?.ToString(), name, StringComparison.OrdinalIgnoreCase)) continue;
                string cls = e.Class?.ObjectName.ToString() ?? "Class";
                if (!string.Equals(cls, className, StringComparison.OrdinalIgnoreCase)) continue;
                if (classPackage is not null
                    && !string.Equals(ExportClassPackage(e, sourcePackage), classPackage, StringComparison.OrdinalIgnoreCase))
                    continue;
                int outer = (int)e.OuterIndex;
                bool outerOk = outer == 0 || (outerSourceIndex != -1 && outer == outerSourceIndex + 1);
                if (!outerOk) continue;
                if (best is null || e.Index > best.Index) best = e;   // head of the hash chain
            }
            return best;
        }

        // Class package of an export as shipped computes it (29645-29656): class import ->
        // root of its outer chain, class export -> the package itself, no class (a UClass) -> Core.
        static string ExportClassPackage(UExportTableItem e, string sourcePackage)
        {
            UObjectTableItem c = e.Class;
            if (c is null) return "Core";
            if (c is UExportTableItem) return sourcePackage;
            while (c.Outer is not null) c = c.Outer;
            return c.ObjectName.ToString();
        }

        // The answer (a miss too) per name, case-insensitive like every comparison below: it is a function of the
        // catalogue (_packages in order, their export tables and the objects UELib constructed at registration), which
        // only RegisterPackage / ReleaseLevelPackage change, and both move Generation. The HUD asks it every tick
        // (DrawTile -> PolyFlagsOfResource -> ExistingTextureProxy -> TextureExportOf): each ask walked every export.
        readonly Dictionary<string, UObject> _exportByName = new(StringComparer.OrdinalIgnoreCase);
        int _exportByNameGen = -1;

        public UObject FindExport(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            lock (_exportByName)
            {
                if (_exportByNameGen != Generation) { _exportByName.Clear(); _exportByNameGen = Generation; }
                if (_exportByName.TryGetValue(name, out UObject known)) return known;
            }
            UObject found = FindExportUncached(name);
            lock (_exportByName) if (_exportByNameGen == Generation) _exportByName[name] = found;
            return found;
        }

        UObject FindExportUncached(string name)
        {
            int lastDot = name.LastIndexOf('.');
            string leaf = lastDot >= 0 ? name.Substring(lastDot + 1) : name;
            foreach (var pkg in _packages)
                foreach (var e in pkg.Exports)
                {
                    // The leaf is compared BY TABLE, before materialising the object:
                    // e.Object deserialises the export; doing that for every object of every
                    // package costs multiples of memory and time.
                    if (!string.Equals(e.ObjectName.ToString(), leaf, StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (lastDot >= 0 && !string.Equals(
                            pkg.PackageName + "." + e.GetPath(), name,
                            StringComparison.OrdinalIgnoreCase))
                        continue;
                    var o = e.Object;
                    if (o != null) return o;
                }
            return null;
        }

        // The REAL Object is ONLY Core.Object. `class Object;` in Engine.u/HPBase.u/... is also
        // a Super-less class named Object; treating every class named Object as the hierarchy
        // root made CanonicalSuper(Actor) stop at an import stub, so all Core.u Object script
        // bodies (PlaneV, PlaneC, PlaneF, Plane operators) were unreachable by virtual dispatch
        // ("Virtual function 'PlaneV' not found on Harry"). Natives were unaffected (they go
        // by index).
        // ── THE CLASS LOAD ORDER (DrawFrame sprite sort key, UESpriteSort) ──
        //
        // The original keys the sort by the UClass address, which follows the moment StaticConstructObject allocated the
        // class. The port ranks a heap class at its CreateExport in the linker walk (UELinkerSim, D-79-a; HP1 and HP2 run
        // the same linker bodies, only SerializeExpr differs). RF_Native classes (static objects in a DLL) take no rank:
        // they sort after every heap class.
        readonly Dictionary<string, int> _loadRank = new(UEPropNameComparer.Instance);
        // Which class took each rank (ReleaseLevelPackage drops only its own), and the next rank: ranks stay unique and
        // increasing after a release.
        readonly Dictionary<string, UClass> _rankOwner = new(UEPropNameComparer.Instance);
        int _nextRank;
        public IReadOnlyDictionary<string, int> LoadRanks => _loadRank;
        public int ClassLoadRank(UClass cls) => cls is not null && _loadRank.TryGetValue(cls.Name, out int r) ? r : -1;

        public void NoteClassLoaded(UClass cls)
        {
            // HP3: no rank. The rank's only reader is UESpriteSort (the UE1 Render.dll DrawFrame sprite key), and HP3 has no
            // Render.dll; nothing in level load, spawn or script reads class load order. What the UE2 renderer sorts by
            // is read at the frame stage.
            if (UEGameProfile.Current.Game == UEEdition.Game.HP3) return;
            UClass c = Canonical(cls);
            if (c is null || _loadRank.ContainsKey(c.Name) || IsNativeClass(c)) return;
            if (Linker is { } sim)
            {
                // D-79-a: a class is ranked when the linker walk creates it (UELinkerSim; HP1 and HP2 run the same linker
                // bodies). A class the walk has not created yet is loaded here as the original's StaticLoadClass at this
                // moment would load it (its closure with it).
                sim.StaticLoadObject(c.Package?.PackageName, c.Name, "Class");
                if (_loadRank.ContainsKey(c.Name)) return;
                UnsimulatedClasses.Add(c.Name);
            }
            RankClass(c.Name, c);
        }

        void RankClass(string name, UClass owner)
        {
            if (_loadRank.ContainsKey(name)) return;
            _loadRank[name] = _nextRank++;
            if (owner is not null) _rankOwner[name] = owner;
        }

        // Classes ranked outside the linker walk (no export found for them): the judge prints them.
        public readonly List<string> UnsimulatedClasses = new();

        // The linker walk (D-79-a), created at the first map load: the three ini classes UGameEngine's startup loads
        // before Entry (launch: StaticLoadClass "ini:Engine.Engine.GameEngine" [HP2 Game.exe InitEngine 0x1090fa51];
        // UGameEngine::Init [HP1 Engine 0x103985e0] [HP2 0x103a0fa0]: "ini:Engine.Engine.ViewportManager",
        // "ini:Engine.Engine.Render", then Entry; HP1 Engine.dll.c:38200-38216, the same three loads in the HP2 body), then
        // each LoadMap.
        UELinkerSim _linker;
        public UELinkerSim Linker
        {
            get
            {
                if (_linker is not null || _packages.Count == 0) return _linker;
                string systemDir = System.IO.Path.GetDirectoryName(_packages[0].FullPackageName);
                string root = systemDir is null ? null : System.IO.Path.GetDirectoryName(systemDir);
                if (root is null) return null;
                _linker = new UELinkerSim(root) { RecordRefs = true };   // the level's reach list (UELevelRuntime.Reach.cs)
                _linker.ClassCreated += (pkg, name, native) => { if (!native) RankClass(name, Find(pkg, name)); };
                foreach (string key in new[] { "GameEngine", "ViewportManager", "Render" })
                    if (UEConfig.Global?.Get(UEConfig.ScopeSystem, "Engine.Engine", key) is string v && v.IndexOf('.') is int dot and > 0)
                        _linker.StaticLoadObject(v.Substring(0, dot), v.Substring(dot + 1), "Class");
                return _linker;
            }
        }

        public void LinkerLoadMap(string mapPath) => Linker?.LoadMap(mapPath);

        UClass Canonical(UClass c)
        {
            if (c is null || !IsImportStub(c)) return c;
            UClass real = Find(c.Name);
            return real is not null && !IsImportStub(real) ? real : c;
        }

        // RF_Native (0x04000000) on the class export: a C++ static UClass. Agrees with the live address split for 350 of
        // 358 classes; the 8 others are Fire/Editor classes whose DLLs loaded below 0x10000000 (no actor classes).
        public bool IsNativeClass(UClass cls)
            => Canonical(cls)?.ExportTable is { } e && ((ulong)e.ObjectFlags & 0x04000000UL) != 0;

        // int32 sort key: heap rank * sizeof(UClass) (0x4fc), native classes the address of
        // ?PrivateStaticClass@A<Name>@@0VUClass@@A in Engine.dll (preferred image base, as in the live captures).
        public int SpriteSortKey(UClass cls)
        {
            UClass c = Canonical(cls);
            if (IsNativeClass(c)) return NativeClassAddress(c);
            int r = ClassLoadRank(c);
            if (r < 0) throw new NotSupportedException($"DrawFrame sprite sort: class {c?.Name} has no load rank (its defaults were never materialised)");
            return checked(r * 0x4fc);
        }

        Dictionary<string, uint> _engineExports;
        int NativeClassAddress(UClass c)
        {
            if (_engineExports is null)
            {
                string dir = FindPackage("Engine")?.PackageDirectory
                    ?? throw new InvalidOperationException("DrawFrame sprite sort: Engine package not loaded (Engine.dll location)");
                _engineExports = PeExports(System.IO.Path.Combine(dir, "Engine.dll"));
            }
            string sym = "?PrivateStaticClass@A" + c.Name + "@@0VUClass@@A";
            if (_engineExports.TryGetValue(sym, out uint addr)) return unchecked((int)addr);
            throw new NotSupportedException($"DrawFrame sprite sort: native class {c.Name} has no {sym} in Engine.dll");
        }

        // PE export table: name -> ImageBase + RVA.
        static Dictionary<string, uint> PeExports(string path)
        {
            byte[] b = System.IO.File.ReadAllBytes(path);
            int pe = BitConverter.ToInt32(b, 0x3c);
            int nsec = BitConverter.ToUInt16(b, pe + 6), optSize = BitConverter.ToUInt16(b, pe + 20), opt = pe + 24;
            uint imageBase = BitConverter.ToUInt32(b, opt + 28), expRva = BitConverter.ToUInt32(b, opt + 96);
            int sec = opt + optSize;
            int Off(uint rva)
            {
                for (int k = 0; k < nsec; k++)
                {
                    int h = sec + 40 * k;
                    uint va = BitConverter.ToUInt32(b, h + 12), size = Math.Max(BitConverter.ToUInt32(b, h + 8), BitConverter.ToUInt32(b, h + 16));
                    if (rva >= va && rva < va + size) return (int)(rva - va + BitConverter.ToUInt32(b, h + 20));
                }
                throw new System.IO.InvalidDataException($"{path}: RVA 0x{rva:x} outside the sections");
            }
            int ed = Off(expRva);
            int nNames = BitConverter.ToInt32(b, ed + 24);
            int funcs = Off(BitConverter.ToUInt32(b, ed + 28)), names = Off(BitConverter.ToUInt32(b, ed + 32)), ords = Off(BitConverter.ToUInt32(b, ed + 36));
            var r = new Dictionary<string, uint>(StringComparer.Ordinal);
            for (int k = 0; k < nNames; k++)
            {
                int no = Off(BitConverter.ToUInt32(b, names + 4 * k)), e = no;
                while (b[e] != 0) e++;
                ushort ord = BitConverter.ToUInt16(b, ords + 2 * k);
                r[System.Text.Encoding.ASCII.GetString(b, no, e - no)] = imageBase + BitConverter.ToUInt32(b, funcs + 4 * ord);
            }
            return r;
        }

        public static bool IsImportStub(UClass cls)
            => cls != null && cls.Super == null
            && !(string.Equals(cls.Name, "Object", StringComparison.OrdinalIgnoreCase)
                 && string.Equals(cls.Package?.PackageName, "Core", StringComparison.OrdinalIgnoreCase));
    }
}
