// HP3 (D-93) save file: what UGameEngine::SaveGame's SavePackage(GLevel->GetOuter(), GLevel) [HP3 0x104193d7] keeps, in the
// port's own format (D-01: no .usa compatibility; the original's package writer is not ported). The record is the level's
// state as the port holds it, the semantics of a level package save:
// - every object of the level package the level reaches through non-transient properties (UProperty::ShouldSerializeValue
//   skips CPF_Transient in a persistent archive): ULevel::Actors with its empty slots, the map's other exports and the
//   objects made in play (spawned actors, their instanced subobjects); a map object is named by its export index (the load
//   builds the map first and overwrites it), an object made in play by its class;
// - per object: the Destroyed flag, the state (name, state frame: code offset, probe mask, latent action, the frame's
//   locals), timers, the non-transient properties (the value encoding of the HP1/HP2 save,
//   UELevelRuntime.WriteValue / ReadValue).
// Which objects the original writes (HP3 Core): the export tagger [Core.dll.c:65280..] takes an object inside the package
// unless RF_Transient (0x4000) or already tagged; the import tagger [Core.dll.c:65360..] skips a pending-kill object and a
// transient one that is not RF_Public; a tagged import that is not RF_Public makes SavePackage throw FailedSavePrivate
// [Core.dll.c:76680..76712], which SavePackage's and SaveGame's handlers rethrow. StaticAllocateObject adds RF_Transient for a
// CLASS_Transient class [Core 0x10146bc7]. So a transient object (ShadowProjector, its pool's ShadowBitmapMaterial is not
// reached then) is neither saved nor imported: its references, the Actors slot included, load as None. The port knows an
// object's RF_Transient only from its class (script `new` with explicit flags is not tracked); a reference to any other
// object outside the level package (the engine's GWorldInfo, the viewport, the GUI) is taken as the original's
// FailedSavePrivate: a loud refusal here, except an RF_Public object a native made (UEHp3Assets.NativeMadeFlags), an import
// the load cannot resolve: saved as None.
// An object of another package (a mesh's skin the skin natives put in a ColorModifier, a class default's emitter a spawned
// Emitter shares) is an import: written by its path, not serialized; SavePackage refuses it only when it is not RF_Public
// (the linker's flags, UEHp3Assets.MadeByLinker).
// Layout (BinaryWriter): "HP3SAV", int32 version, string map, int32 N, N x (byte kind, kind 0: string package, string
// class; kind 1: int32 export index; kind 2: the level package; kind 3 / 4: string import path, a package object / a class
// default's subobject), N x record (none for kinds 2..4), int32 S, S x int32 table index (-1: empty slot).
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UELib.Core;

namespace HP1.UEScript
{
    public static class UEHp3Save
    {
        const string Magic = "HP3SAV";
        const int Version = 1;
        static readonly Action<UClass> NoDeps = _ => { };

        // The port's body of the original's <SavePath>\<stem>.usa (D-01 naming, as HP1/HP2: UELevelRuntime.SaveBodyPath).
        public static string BodyPath(string saveDir, string stem) => UELevelRuntime.SaveBodyPath(saveDir, stem);

        // UObject::IsIn(the level package): the Outer chain reaches it (`new(Self)` objects: CheatManager, PlayerInput)
        static bool InPackage(UEHp3Level lvl, UEObject o)
        {
            for (int depth = 0; o is not null && depth < 64; depth++)
            {
                if (ReferenceEquals(o, lvl.Package) || string.Equals(o.OuterPath, lvl.PackageName, StringComparison.OrdinalIgnoreCase)) return true;
                o = o.GetProp("Outer") as UEObject;
            }
            return false;
        }

        // UELevelRuntime.TransientPropsOf, once per class for a level's saves (UEHp3Level.SaveTransients) or one load
        // (it walks every field of the class chain)
        static HashSet<string> Transient(Dictionary<UClass, HashSet<string>> of, UClass cls)
            => cls is null ? UELevelRuntime.TransientPropsOf(null) : of.TryGetValue(cls, out var set) ? set : of[cls] = UELevelRuntime.TransientPropsOf(cls);

        public static byte[] Serialize(UEHp3Level lvl)
        {
            var transients = lvl.SaveTransients;
            var exportOf = new Dictionary<UEObject, int>(UERefComparer<UEObject>.Instance);
            foreach (var kv in lvl.MapObjects ?? throw new InvalidOperationException("HP3 save: the level has no map objects (UEHp3Level.MapObjects)"))
                if (kv.Value is not null) exportOf[kv.Value] = kv.Key;
            var table = new List<UEObject>();
            var index = new Dictionary<UEObject, int>(UERefComparer<UEObject>.Instance);
            var importPath = new Dictionary<UEObject, (string Path, bool Subobject)>(UERefComparer<UEObject>.Instance);
            void Add(UEObject o, UESaveChunks.Ref from)
            {
                if (o is null || o.IsStruct || index.ContainsKey(o)) return;
                if (!o.IsPackage && ((UEObjectConfig.ClassFlags(o.Class) & 8) != 0 || lvl.NativeTransient.Contains(o))) return;   // RF_Transient: saved as None
                if (!ReferenceEquals(o, lvl.Package) && !exportOf.ContainsKey(o) && !InPackage(lvl, o))
                {
                    // an object of another package its linker made (a mesh's skin Shader or Texture, a class default's emitter
                    // SwirlyBlob.SpriteEmitter22): FArchiveSaveTagImports FUN_1013f150 tags it RF_TagImp (unless RF_Transient and
                    // not RF_Public) and walks only its Outer chain (classes, groups, packages; CreatePackage allocates RF_Public
                    // [HP3 Core 0x10148350]); SavePackage refuses a tagged import that is not RF_Public (FailedSavePrivate)
                    // A public object a native made (CreateNativeFont's UFont, Outer the class Engine.Font) is tagged as an import
                    // too, but no load resolves it: VerifyImport [HP3 Core FUN_10130be0] finds no linker export of that name and
                    // its in-memory fallback takes only an RF_Public|RF_Native|RF_Transient object (0x1013104b..0x1013105e);
                    // else it logs "Missing" and the import, so the reference, loads as None. Written as None here.
                    if (!UEHp3Assets.MadeByLinker(o, out string path, out uint flags, out bool sub) && (UEHp3Assets.NativeMadeFlags(o) & 4u) != 0) return;
                    if (!UEHp3Assets.MadeByLinker(o, out path, out flags, out sub) || (flags & 4u) == 0)
                        throw new NotSupportedException($"HP3 SaveGame: {(from.Owner is { } by ? $"{by.Class?.Name} {by.GetProp("Name")}.{from.Key}{(from.Local ? " (state local)" : "")}" : "ULevel::Actors")} references {o.Class?.Name} {o.GetProp("Name") ?? path}, a private object outside the level package: the original's SavePackage throws FailedSavePrivate [HP3 Core 0x1014a9..] and the exception leaves UGameEngine::SaveGame");
                    importPath[o] = (path, sub);
                }
                index[o] = table.Count; table.Add(o);
            }
            foreach (UEObject a in lvl.Actors) Add(a, default);
            // an import is not serialized: its properties are not walked
            UESaveChunks.WalkReferences(table, o => o.IsPackage || importPath.ContainsKey(o), c => Transient(transients, c),
                r => Collect(r.Value, r));
            static bool Holds(object v) => v is UEObject or UEObject[] || v is System.Collections.IList && v is not string;
            void Collect(object v, UESaveChunks.Ref from)
            {
                switch (v)
                {
                    case UEObject u when u.IsStruct: foreach (var kv in u.Props) if (Holds(kv.Value)) Collect(kv.Value, from); return;
                    case UEObject u: Add(u, from); return;
                    case UEObject[] arr: foreach (UEObject e in arr) Collect(e, from); return;
                    case System.Collections.IList list when v is not string: foreach (object e in list) Collect(e, from); return;
                }
            }

            using var ms = new MemoryStream();
            using var w = new BinaryWriter(ms, Encoding.UTF8);
            w.Write(Magic); w.Write(Version); w.Write(lvl.PackageName ?? "");
            w.Write(table.Count);
            foreach (UEObject o in table)
            {
                if (ReferenceEquals(o, lvl.Package)) w.Write((byte)2);
                else if (exportOf.TryGetValue(o, out int e)) { w.Write((byte)1); w.Write(e); }
                else if (importPath.TryGetValue(o, out var ip)) { w.Write((byte)(ip.Subobject ? 4 : 3)); w.Write(ip.Path); }
                else { w.Write((byte)0); w.Write(o.Class?.Package?.PackageName ?? ""); w.Write(o.Class?.Name?.ToString() ?? ""); }
            }
            var keptOf = new List<KeyValuePair<string, object>>[UESaveChunks.Chunks];
            UESaveChunks.Write(w, table.Count, (w, i, chunk) =>
            {
                UEObject o = table[i];
                if (o.IsPackage || importPath.ContainsKey(o)) return;
                w.Write(o.Destroyed);
                w.Write(o.CurrentStateName ?? "");
                w.Write(o.TimerRate); w.Write(o.TimerCounter); w.Write(o.TimerLoop);
                WriteFrame(w, lvl, o, index);
                var kept = keptOf[chunk] ??= new List<KeyValuePair<string, object>>();
                kept.Clear();
                HashSet<string> transient = Transient(transients, o.Class);
                foreach (var kv in o.Props) if (!transient.Contains(kv.Key)) kept.Add(kv);
                UELevelRuntime.WriteProps(w, kept.Count, kept, index, o, "Props", NoDeps);
            });
            w.Write(lvl.Actors.Count);
            foreach (UEObject a in lvl.Actors) w.Write(a is not null && index.TryGetValue(a, out int t) ? t : -1);   // a transient actor's slot: None
            // ULevel::URL (+0x48, serialized with the level): what Browse ?load sets LastURL to (UEHp3Travel); "": none (a level
            // the host booted without a URL)
            w.Write(lvl.Url?.String() ?? "");
            w.Flush();
            return ms.ToArray();
        }

        // FStateFrame as UObject::Serialize writes it for an object with a stack: the state node, the code position (the
        // bytecode offset of the next token, -1 past the end), the probe mask, LatentAction; the port adds the frame's
        // locals (UEFrame.Variables). Sleep's count is the LatentFloat property (UEFrame.SleepTimeLeft), saved with the rest.
        static void WriteFrame(BinaryWriter w, UEHp3Level lvl, UEObject o, Dictionary<UEObject, int> index)
        {
            UEFrame sf = o.StateFrame;
            if (sf is null) { w.Write((byte)0); return; }
            if (sf.IteratorStack.Count > 0) throw new NotSupportedException($"HP3 SaveGame: {o.GetProp("Name")} has an open iterator in its state frame");
            if (sf.Func is not UState st)
            {
                if (sf.Func is not null) throw new NotSupportedException($"HP3 SaveGame: the state frame of {o.GetProp("Name")} runs {sf.Func.Name}, not a state");
                w.Write((byte)1); w.Write(sf.ProbeMask);
                return;
            }
            w.Write((byte)2);
            w.Write(st.Name.ToString());
            w.Write((st.Outer as UClass)?.Name?.ToString() ?? "");
            int codeOffset = sf.Cursor == sf.Tokens.Count ? -1 : sf.Tokens[sf.Cursor].Position;
            if (codeOffset >= 0 && !(sf.OffsetToIndex is { } o2i && o2i.TryGetValue(codeOffset, out int back) && back == sf.Cursor))
                throw new NotSupportedException($"HP3 SaveGame: {o.GetProp("Name")} state {st.Name}: token #{sf.Cursor} at offset {codeOffset} does not map back to itself");
            w.Write(codeOffset);
            w.Write(sf.ProbeMask);
            w.Write(sf.LatentState.ToString());
            w.Write(sf.LatentState == LatentRunState.Hp3Latent ? lvl.LatentActionOf(o) : 0);
            UELevelRuntime.WriteProps(w, sf.Variables.Count, sf.Variables, index, o, "StateFrame.Variables", NoDeps);
        }

        public static string MapOf(byte[] data)
        {
            using var r = new BinaryReader(new MemoryStream(data), Encoding.UTF8);
            ReadHeader(r);
            return r.ReadString();
        }

        static void ReadHeader(BinaryReader r)
        {
            if (r.ReadString() != Magic) throw new InvalidDataException("not an HP3 port save (magic)");
            int ver = r.ReadInt32();
            if (ver != Version) throw new InvalidDataException($"HP3 port save version {ver}: this build reads {Version}");
        }

        // LoadMap of a save, the port's way: the map was loaded as for play (UEHp3Boot.Load: its objects, the linker replay, the
        // collision world); the save's state is written over it. A map object keeps what the load gave its transient properties
        // (the original's load of the save package runs the same constructors and PostLoads); its other properties, its state
        // and timers are the save's. Objects made in play are constructed again from their class defaults. ULevel::Actors
        // becomes the save's slot list; a map actor the save does not hold is gone (its name is free again).
        //
        // The original's EndLoad over the save package (LoadMap of Save<n>.usa?load), when the host passes the hooks (UEHp3Travel):
        // ULinkerLoad::LoadAllObjects [HP3 Core FUN_10131e70] CreateExports the exports in table order; CreateExport [HP3 Core
        // FUN_101312e0] resolves the export's class first (an import: the class package's linker creates and Preloads it, so
        // a class not yet loaded makes its default subobjects then) and appends the object to GObjLoaded; EndLoad [HP3 Core
        // 0x101425c0] Preloads GObjLoaded in order (an object import a property names is created then, after every export) and
        // ConditionalPostLoads the whole list in that order, unsorted. loadClass(package, class): that class import's load when
        // the process has not made the class (the host's linker replay); postLoad(o): a UParticleEmitter export's PostLoad
        // (draws from the game stream), both called in that order. Export order: NOT ORIGINAL — the original's SavePackage
        // [HP3 Core 0x1014a510; the export loop and appQsort Core.dll.c:76371..76545, appQsort with the comparator at 0x1014b463, the linker in 0x10268918 at 0x1014b032] builds the export map in GObjObjects slot order and appQsorts it by
        // descending usage count (comparator LAB_1013e1b0: Linker->MapObject(B) - Linker->MapObject(A), the counts the import
        // tagger left in ObjectIndices); the slot order is the process's allocation history, so the port keeps its table order
        // (this save's BFS from ULevel::Actors). The set of exports, so the number of draws, is the table's.
        public static void Restore(UEHp3Level lvl, byte[] data, Action<UEObject> postLoad = null, Action<string, string> loadClass = null)
        {
            UEInterpreter interp = lvl.Interp;
            var reg = HP1.Core.UEClassRegistry.Shared;
            using var r = new BinaryReader(new MemoryStream(data), Encoding.UTF8);
            ReadHeader(r);
            string map = r.ReadString();
            if (!string.Equals(map, lvl.PackageName, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"HP3 load: the save was made on {map}, the level is {lvl.PackageName}");
            UClass ClassIn(string pkg, string name) => reg.Find(pkg, name) is { } c && string.Equals(c.Package?.PackageName, pkg, StringComparison.OrdinalIgnoreCase)
                ? c : throw new InvalidDataException($"HP3 load: class {pkg}.{name} is not loaded");
            int n = r.ReadInt32();
            var table = new UEObject[n];
            var made = new bool[n];
            var import = new bool[n];
            var importClasses = new List<(string, string)>();
            for (int i = 0; i < n; i++)
            {
                byte kind = r.ReadByte();
                switch (kind)
                {
                    case 0:
                        string cp = r.ReadString(), cn = r.ReadString();
                        loadClass?.Invoke(cp, cn);
                        table[i] = new UEObject { Class = ClassIn(cp, cn), Interp = interp };
                        table[i].LoadDefaults();
                        made[i] = true;
                        break;
                    case 1:
                        int e = r.ReadInt32();
                        table[i] = lvl.MapObjects.TryGetValue(e, out UEObject mo) && mo is not null ? mo
                            : throw new InvalidDataException($"HP3 load: the save names map export {e}, which the map load did not make");
                        break;
                    case 2: table[i] = lvl.Package; break;
                    case 3:
                    case 4:
                        // the import by path, from the loader that made it (the process's object of that path); the linker loads
                        // the save package's imports would trigger are not replayed (no PostLoad, no game-stream draw here)
                        string path = r.ReadString();
                        // a class default's subobject <package>.<class>.<name>: its class is what the import loads
                        if (kind == 4 && path.Split('.') is { Length: 3 } sp) importClasses.Add((sp[0], sp[1]));
                        else if (kind == 4 && loadClass is not null) throw new InvalidDataException($"HP3 load: the save imports {path}, not <package>.<class>.<subobject>");
                        table[i] = (kind == 4 ? Render.UE2EmitterViews.LoadSubobject(path)
                            : (lvl.World ?? throw new InvalidOperationException("HP3 load: no level loader")).LoadedObject(new UEResourceRef("Object", null, path)))
                            ?? throw new InvalidDataException($"HP3 load: the save imports {path}, which does not load");
                        import[i] = true;
                        break;
                    default: throw new InvalidDataException("HP3 load: unknown object kind");
                }
                if (postLoad is not null && !import[i] && kind != 2 && UEInterpreter.ClassIsA(table[i].Class, "ParticleEmitter")) postLoad(table[i]);
            }
            var transients = new Dictionary<UClass, HashSet<string>>(UERefComparer<UClass>.Instance);
            // EndLoad's Preload pass: the object imports the exports name, after every export
            if (loadClass is not null) foreach (var (ip, ic) in importClasses) loadClass(ip, ic);
            for (int i = 0; i < n; i++)
            {
                UEObject o = table[i];
                if (o.IsPackage || import[i]) continue;
                string where = $"{o.Class?.Name}#{i}";
                o.Destroyed = r.ReadBoolean();
                string state = r.ReadString();
                o.CurrentStateName = state.Length == 0 ? null : state;
                o.TimerRate = r.ReadSingle(); o.TimerCounter = r.ReadSingle(); o.TimerLoop = r.ReadBoolean();
                Action frame = ReadFrame(r, lvl, o, table, ClassIn, where);
                var props = UELevelRuntime.ReadProps(r, table, interp, where, ClassIn, false);
                HashSet<string> transient = Transient(transients, o.Class);
                if (!made[i])
                    foreach (string k in new List<string>(o.Props.Keys)) if (!transient.Contains(k)) o.Props.Remove(k);
                foreach (var kv in props) o.Props.Put(kv.Key, kv.Value);
                // an object made in play was saved only inside the level package (InPackage): without an Outer object its outer
                // was the package itself (OuterPath, e.g. the skin natives' StaticConstructObject into XLevel->GetOuter())
                if (made[i] && (o.GetProp("Outer") is not UEObject outer || ReferenceEquals(outer, lvl.Package))) o.OuterPath = lvl.PackageName;
                frame();
            }
            int slots = r.ReadInt32();
            var before = new HashSet<UEObject>(lvl.Actors, UERefComparer<UEObject>.Instance);
            lvl.Actors.Clear();
            for (int s = 0; s < slots; s++) { int t = r.ReadInt32(); lvl.Actors.Add(t < 0 ? null : table[t]); }
            string url = r.BaseStream.Position != r.BaseStream.Length ? r.ReadString() : "";   // older saves end at the slot list
            lvl.Url = url.Length > 0 ? UEUrl.Parse(null, url, UEUrl.Absolute) : null;
            if (r.BaseStream.Position != r.BaseStream.Length) throw new InvalidDataException("HP3 load: bytes after the level URL");
            foreach (UEObject a in lvl.Actors) before.Remove(a);
            foreach (UEObject gone in before) if (gone?.GetProp("Name") is { } gn) lvl.ObjectNames.Remove(gn.ToString());
            lvl.NamedMadeObjects.Clear();
            for (int i = 0; i < n; i++)
                if (made[i] && table[i].GetProp("Name") is { } nm) { lvl.ObjectNames.Add(nm.ToString()); lvl.NamedMadeObjects[nm.ToString()] = table[i]; }
        }

        static Action ReadFrame(BinaryReader r, UEHp3Level lvl, UEObject o, UEObject[] table, Func<string, string, UClass> classIn, string where)
        {
            switch (r.ReadByte())
            {
                case 0: return () => o.StateFrame = null;
                case 1:
                    {
                        ulong probe = r.ReadUInt64();
                        return () => o.StateFrame = new UEFrame { Object = o, Context = o, ProbeMask = probe };
                    }
                case 2:
                    {
                        string st = r.ReadString(), owner = r.ReadString();
                        int offset = r.ReadInt32();
                        ulong probe = r.ReadUInt64();
                        string latentName = r.ReadString();
                        LatentRunState latent = Enum.TryParse(latentName, false, out LatentRunState l) && latentName == l.ToString()
                            ? l : throw new InvalidDataException($"HP3 load: {where}: unknown latent action {latentName}");
                        int hp3Latent = r.ReadInt32();
                        var vars = UELevelRuntime.ReadProps(r, table, lvl.Interp, where + ".StateFrame", classIn, false);
                        return () =>
                        {
                            // the frame's sleep slot is the LatentFloat property, already restored (absent stays absent)
                            bool had = o.Props.TryGetValue("LatentFloat", out object lf);
                            lvl.Interp.RestoreStateFrame(o, st, owner, offset, probe, latent, had ? UEInterpreter.AsFloat(lf) : 0f, vars, cursorIsCodeOffset: true);
                            if (!had) o.Props.Remove("LatentFloat");
                            if (latent == LatentRunState.Hp3Latent)
                                (lvl.RestoreHp3Latent ?? throw new InvalidOperationException("HP3 load: no level tick takes the latent action"))(o, hp3Latent);
                        };
                    }
            }
            throw new InvalidDataException($"HP3 load: {where}: unknown state frame kind");
        }
    }
}
