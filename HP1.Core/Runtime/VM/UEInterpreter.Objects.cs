// Objects and resources: texture proxies for resource references, class default bags and config
// reload, ObjectPathName and NewObject. Fields live in UEInterpreter.cs.
using System;
using System.Collections.Generic;
using UELib;
using UELib.Core;
using Tok = UELib.Core.UStruct.UByteCodeDecompiler;
using UELib.Tokens;  // CastToken enum (UnrealTokens.cs)
using HP1.Core;      // UETrace sinks + UEClassRegistry
// Script vectors ARE the Core value type: prop-bag storage, struct decode,
// literals and the As*-surface all use HP1.UEScript.UEVector.
using Vector3 = HP1.UEScript.UEVector;

namespace HP1.UEScript
{
    public partial class UEInterpreter
    {
        static string TextureIdentity(UELib.Core.UObject exp)
            => HP1.Core.UEClassRegistry.PhysicalPath(exp.Package.FullPackageName) + "#" + exp.ExportTable.Index;

        // A reference that names its full object path ("Package.Group.Name") resolves by that path only.
        static bool HasFullPath(UEResourceRef r)
            => r.ObjectPath is { } p && p.Contains('.') && !p.StartsWith("export:", StringComparison.Ordinal);

        static string RefSpelling(object refVal) => refVal switch
        {
            string s => "s|" + s,
            UEResourceRef r => r.Spelling ??= "r|" + r.Class + "|" + r.ObjectPath + "|" + r.Name + "|" + r.IdentityKey,
            _ => null,
        };

        static bool TryCachedProxy(object refVal, out UEObject proxy)
        {
            proxy = null;
            if (refVal is UELib.Core.UObject) return _proxyByRef.TryGetValue(refVal, out proxy);
            return RefSpelling(refVal) is string k && _proxyByRefSpelling.TryGetValue(k, out proxy);
        }

        static void RememberProxy(object refVal, UEObject proxy)
        {
            if (refVal is UELib.Core.UObject) _proxyByRef[refVal] = proxy;
            else if (RefSpelling(refVal) is string k) _proxyByRefSpelling[k] = proxy;
        }
        // The UE name of a resource reference (string / UEResourceRef / UELib
        // export). Verbatim HP1TextureBank.NameOf — inlined so the Core needs
        // no frontend bank for the pure name extraction.
        static string NameOfResourceRef(object texRef)
        {
            if (texRef == null) return null;
            if (texRef is string s) return s;
            if (texRef is UEResourceRef rr) return rr.Name;
            if (texRef is UELib.Core.UObject uo) return uo.Name?.ToString();
            return null;
        }

        // Texture size for Core owners that need it as a NUMBER, not as a
        // member-access context. The first such owner is AttachDecal: the shipped
        // decal radius is sqrt(DrawScale^2 * USize^2 * 0.5) (Engine.dll 0x10410f2c,
        // `Texture->USize` at offset +0x34). Goes through the same resolver as
        // `Tex.USize` from bytecode, so no second source of sizes appears in the tree.
        public static bool TryTextureSize(object refVal, out int uSize, out int vSize)
        {
            uSize = vSize = 0;
            if (TextureProxyFor(refVal) is not UEObject proxy) return false;
            uSize = ToInt(proxy.GetProp(PK.USize));
            vSize = ToInt(proxy.GetProp(PK.VSize));
            return uSize > 0 && vSize > 0;
        }

        static UELib.Core.UObject ResourceExportFromDisk(string objectPath, string className)
        {
            var at = UEClassRegistry.Shared?.ResolveResourceExport(objectPath, className);
            if (at is null || at.Value.PackagePath is null) return null;
            // Keyed by the PHYSICAL file: the same package through a symlinked directory is one parse.
            string key = UEClassRegistry.PhysicalPath(at.Value.PackagePath);
            if (!_resourcePackagesByPath.TryGetValue(key, out UELib.UnrealPackage pkg))
            {
                pkg = HP1.UEScript.UEPackageOpen.Load(at.Value.PackagePath, System.IO.FileAccess.Read);
                // Objects constructed, not deserialized: the callers load the one export they ask for (as
                // UETextureFactsReader.PolyFlagsOfResource); every mip of HP2_Menu.utx was read on the first menu frame.
                pkg.InitializePackage(UELib.UnrealPackage.InitFlags.RegisterClasses | UELib.UnrealPackage.InitFlags.Construct);
                _resourcePackagesByPath[key] = pkg;
            }
            return pkg.Exports[at.Value.ExportIndex - 1].Object;
        }

        // The proxy bytecode has already written to (`Tex.bMasked = true` in
        // FEBook.Created) — WITHOUT creating a new one. Shipped holds one UTexture:
        // a script write changes a bit in the same PolyFlags word (+0x80) that
        // UCanvas::DrawTile reads, so the tile flag reader must see the write
        // (UETextureFactsReader.PolyFlagsOfResource).
        public static UEObject ExistingTextureProxy(object refVal)
        {
            if (refVal is null || refVal is UEObject) return null;
            if (TryCachedProxy(refVal, out UEObject hit)) return hit;
            string name = NameOfResourceRef(refVal);
            if (string.IsNullOrEmpty(name) || name == "None") return null;
            var exp = TextureExportOf(refVal, name);
            if (exp is null || exp is UClass || exp.ExportTable is null) return null;
            return _texProxies.TryGetValue(TextureIdentity(exp), out UEObject p) ? p : null;
        }

        // Texture export by reference — shared path of TextureProxyFor and TryTextureDrawScale:
        // import -> export by full path (leaf as fallback), a path-bearing reference -> by that path only
        // (registry, otherwise the resource package from disk); a leaf-only reference -> by leaf.
        static UELib.Core.UObject TextureExportOf(object refVal, string name)
        {
            if (refVal is UEResourceRef full && HasFullPath(full))
                return UEClassRegistry.Shared.FindExport(full.ObjectPath)
                    ?? ResourceExportFromDisk(full.ObjectPath, full.Class);
            var exp = refVal as UELib.Core.UObject;
            if (exp is not null && exp.Table is UELib.UImportTableItem)
            {
                // A reference through another package's IMPORT table (HPMenu.BroomHud →
                // Texture'HPBase.Icons.TimerBarEmpty'): an import has neither tags nor
                // mips, they must be read from the EXPORT — found by full path, leaf
                // as fallback (otherwise all 9 Quidditch maps crash headless on the
                // first BroomHud frame).
                exp = UEClassRegistry.Shared.FindExport(exp.GetPath()) ?? UEClassRegistry.Shared.FindExport(name);
            }
            exp ??= UEClassRegistry.Shared.FindExport(name);
            // A resource package outside the script registry (DynamicLoadObject(
            // "MenuArt.MoonTitle1") in FEBook): ResolveDynamicLoad returned a ref
            // with the FULL path from the on-disk export table — the export is read
            // by the same exact rule (package, outer chain, name, class) as HUD
            // flags (UETextureFacts) and the render pass. Without it the startup
            // menu crashed headless on the first USize read.
            if (exp is null && refVal is UEResourceRef pathRef && pathRef.ObjectPath is not null)
                exp = ResourceExportFromDisk(pathRef.ObjectPath, pathRef.Class);
            return exp;
        }

        // Texture.DrawScale (+0x6c): the export tag, otherwise the class default (no object
        // creation — no ObjectId spent). Needed for decal U/V normalization (D3DDrv SetTexture).
        public static bool TryTextureDrawScale(object refVal, out float drawScale)
        {
            drawScale = 0f;
            string name = NameOfResourceRef(refVal);
            if (string.IsNullOrEmpty(name) || name == "None") return false;
            var exp = TextureExportOf(refVal, name);
            if (exp is null || exp is UClass) return false;
            exp.BeginDeserializing();
            if (exp.Properties != null)
                foreach (var dp in exp.Properties)
                    if (dp?.Name != null && dp.ArrayIndex == 0 && dp.Type == UELib.Types.PropertyType.FloatProperty
                        && dp.Name.ToString().Equals("DrawScale", StringComparison.OrdinalIgnoreCase)
                        && float.TryParse(dp.Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float v))
                    { drawScale = v; return true; }
            UClass cls = HP1.Core.UEClassRegistry.Shared.Find(exp.Class?.Name ?? "Texture") ?? HP1.Core.UEClassRegistry.Shared.Find("Texture");
            object d = cls is null ? null : UEObject.ClassDefaultScalar(cls, "DrawScale");
            if (d is null) return false;
            drawScale = AsFloat(d);
            return true;
        }

        // HP3: a texture reference of a script package is its package object (tagged USize / VSize included), loaded by its full
        // path (UEHp3Assets.PackageObjectLoader): the original's linker made the real UTexture when the referencing class loaded.
        public static Func<object, UEObject> PackageObject;

        // HP3: the loaders keep a reference to an object that is not a class as a handle: a map's raw index (UEMapRef: an
        // import such as a material of a texture package) or a package object's path (UEResourceRef, the references inside
        // a loaded package object); in the original it is the object the linker made (ULinkerLoad::CreateImport). Used as an
        // object by script (a member access, a cast) it is that package object (PackageObject: the same object for every
        // use, the one the frame reads). The 5 maps' MaterialTrigger.MaterialsToTrigger (MaterialSwitch.Current, Reset and
        // its Materials[0].Reset()).
        internal static object MapObject(object v)
            => v is not UEObject && (v is UEMapRef || v is UEResourceRef { ObjectPath: not null }) && PackageObject is { } po ? po(v) : v;

        static UEObject TextureProxyFor(object refVal)
        {
            if (refVal == null || refVal is UEObject) return null;
            // Only texture-family refs get a proxy. Every UE1 texture class name
            // ends in "Texture" (Texture/Fire/Ice/Water/Wave/Wet/Scripted);
            // class refs and other resource kinds (e.g. Class'Tut1Fred', sounds)
            // must fall through to the Accessed-None path exactly as before.
            if (refVal is UClass) return null;   // a class ref is never a texture
            string kind = refVal is UEResourceRef rr ? rr.Class
                        : (refVal as UELib.Core.UObject)?.Class?.Name;
            if (kind != null && !kind.EndsWith("Texture", StringComparison.OrdinalIgnoreCase))
                return null;
            string name = NameOfResourceRef(refVal);
            if (string.IsNullOrEmpty(name) || name == "None") return null;
            if (PackageObject is { } po) return po(refVal);
            if (TryCachedProxy(refVal, out UEObject known)) return known;
            UEObject proxy = null;
            // Origin-of-truth path first: the texture EXPORT's serialized
            // USize/VSize int tags from the original package. Works with no
            // render backend (headless); the extracted PNG
            // is derived data of these same ints.
            var exp = TextureExportOf(refVal, name);
            if (exp is UClass) return null;  // name resolved to a class
            string identity = exp?.ExportTable is null ? null : TextureIdentity(exp);
            if (identity is not null && _texProxies.TryGetValue(identity, out UEObject same))
            {
                RememberProxy(refVal, same);
                return same;
            }
            if (exp != null)
            {
                exp.BeginDeserializing();
                int u = 0, v = 0;
                if (exp.Properties != null)
                    foreach (var dp in exp.Properties)
                    {
                        if (dp?.Name == null || dp.Type != UELib.Types.PropertyType.IntProperty) continue;
                        string pn = dp.Name.ToString();
                        if (pn.Equals("USize", StringComparison.OrdinalIgnoreCase)) int.TryParse(dp.Value, out u);
                        else if (pn.Equals("VSize", StringComparison.OrdinalIgnoreCase)) int.TryParse(dp.Value, out v);
                    }
                // The export may have no USize/VSize tags at all
                // (HPBase.Icons.TimerBarEmpty — BroomHud/baseHud): shipped
                // UTexture::Serialize takes the size from the FIRST mip (FMipmap
                // USize/VSize, UELib LegacyMipMap) — the same source as the
                // texture exporter (BspDiffProgram.DumpTextureMips).
                if ((u <= 0 || v <= 0) && exp is UELib.Engine.UTexture ut
                    && ut.Mips is not null && ut.Mips.Count > 0)
                {
                    u = ut.Mips[0].USize;
                    v = ut.Mips[0].VSize;
                }
                if (u > 0 && v > 0)
                {
                    proxy = new UEObject();
                    proxy.Props.Put("USize", u);
                    proxy.Props.Put("VSize", v);
                    proxy.Props.Put("Name", new UEName(name));
                }
            }
            if (proxy == null || identity is null)
                throw new NotSupportedException(
                    $"texture '{RefSpelling(refVal) ?? name}' unresolvable headless: no USize/VSize tags among registered package exports");
            _texProxies[identity] = proxy;
            _proxyPaths.AddOrUpdate(proxy, HP1.UEScript.UETextureSource.FullPathOf(
                System.IO.Path.GetFileNameWithoutExtension(exp.Package.FullPackageName), exp.ExportTable));
            RememberProxy(refVal, proxy);
            return proxy;
        }

        // The full object path of the texture a proxy stands for (null: not a texture proxy).
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<UEObject, string> _proxyPaths = new();
        public static string TexturePathOfProxy(UEObject proxy)
            => proxy is not null && _proxyPaths.TryGetValue(proxy, out string p) ? p : null;
        internal UEObject ClassDefaultsBag(UClass cls)
        {
            // A class reached through another package's import (`Class'HPParticle.Cauldron_Neutral'` in HGame bytecode) is
            // the import stub; the linker hands script the real export (ULinkerLoad::CreateImport), so `X.default.Y` reads
            // the export's Defaults. Without this the stub's empty bag answered None: CauldronMixing.CreateAttachedParticleFX
            // SetRotation(attachedParticleClass.default.Rotation) set (0,0,0) instead of Cauldron_Neutral's Pitch 16323.
            if (UEClassRegistry.IsImportStub(cls) && UEClassRegistry.Shared.FindForStub(cls) is { } real
                && !UEClassRegistry.IsImportStub(real)) cls = real;
            if (!_classDefaults.TryGetValue(cls, out var d))
            {
                d = new UEObject { Class = cls, Interp = this };
                d.LoadDefaults();
                _classDefaults[cls] = d;
            }
            return d;
        }
        internal UEObject BuiltClassDefaults(UClass cls) => cls is not null && _classDefaults.TryGetValue(cls, out var d) ? d : null;
        // A level package's classes were released (UEClassRegistry.ReleaseLevelPackage): their default bags and
        // ClassUnique counters go with them (a reload makes a new UClass), and the lookups that walked the catalogue
        // (event/global function, stub declaration) are recomputed.
        internal void ForgetReleasedClasses(HashSet<UClass> released)
        {
            foreach (UClass cls in released) { _classDefaults.Remove(cls); ClassUnique.Remove(cls); }
            _eventFnCache.Clear(); Array.Clear(_eventFnMemo); _globalFnCache.Clear(); _declaredFns.Clear(); _superState.Clear(); _stubDecl.Clear(); _fnMemo.Clear(); Array.Clear(_fnMemoHit); _fnMemoEpoch++;
        }

        // Tail of UObject::SaveConfig (Core.dll.c:63720-63760): for each loaded
        // class with IsChildOf(BaseClass) — LoadConfig(Defaults, 1).
        // The port's default objects are the `default.X` cache; those already
        // built are re-read (not-yet-built ones read the ini when built).
        public void ReloadConfigOfClassDefaults(UClass baseClass, UEConfig config)
        {
            foreach (var kv in _classDefaults)
                if (UEClassRegistry.Shared.IsChildOfClass(kv.Key, baseClass))
                    UEObjectConfig.LoadConfig(config, kv.Value, kv.Key, kv.Key, propagate: true, isInstance: false);
        }

        // Class default WITHOUT building the bag: a built bag holds the live
        // defaults (script may have written default.X; in shipped this is the same
        // class Defaults array), otherwise static parsing of class data.
        public object ClassDefaultVectorNoAlloc(UClass cls, string name)
        {
            if (cls == null || string.IsNullOrEmpty(name)) return null;
            return _classDefaults.TryGetValue(cls, out var d) ? d.GetProp(name) : UEObject.ClassDefaultVector(cls, name);
        }
        public object ClassDefaultScalarNoAlloc(UClass cls, string name)
        {
            if (cls == null || string.IsNullOrEmpty(name)) return null;
            return _classDefaults.TryGetValue(cls, out var d) ? d.GetProp(name) : UEObject.ClassDefaultScalar(cls, name);
        }

        public object GetClassDefault(UClass cls, string name)
        {
            if (cls == null || string.IsNullOrEmpty(name)) return null;
            return ClassDefaultsBag(cls).GetProp(name);
        }

        // UE1 EX_Context on a CLASS value (UnScript.cpp EX_Context works on any
        // UObject, and a UClass's property block IS its instance-default block
        // plus the UObject intrinsics). Reached by Engine Pawn.TakeDamage —
        // `InstigatedBy.IsA(Class.Name) || self.IsA(InstigatedBy.Class.Name)`
        // (decompiled bytecode; the Context must not be null here). Model: the cached class-defaults
        // bag, seeded once with the intrinsic Name (the class object's own
        // FName — reads as the class name).
        public UEObject ClassContextObject(UClass cls)
        {
            if (cls == null) return null;
            var d = ClassDefaultsBag(cls);
            if (!d.Props.ContainsKey("Name")) d.Props.Put("Name", new UEName(cls.Name));
            return d;
        }


        // ── UObject::execObjectToString (Core.dll.c:59379, body 0x10135470) ──
        //
        // None -> "None" (0x101b29a8); otherwise UObject::GetPathName(NULL)
        // (disasm 0x101596c0..0x1015975c): if Outer (+0x18) is not NULL —
        // Outer->GetPathName, then "." (0x101bf708), then GetName() (FName
        // +0x20). I.e. the full path along the Outer chain, with no special
        // status for the root package: a package has Outer = NULL and its name is
        // the first segment.
        //
        // Outer is a VM object (Props["Outer"], `new(Outer)`) or a package
        // (UEObject.OuterPath: the map package for an actor, "Transient" for `new`
        // without Outer). An object whose outer is NOT MODELLED (engine objects:
        // viewport, console, canvas — created by C++ with outers the port lacks)
        // gets no invented path: a loud warning and a string tagged STOP (§8)
        // that makes the divergence visible in the log.
        public static string ObjectPathName(object v)
        {
            switch (v)
            {
                case null: return "None";
                case UEObject o:
                    {
                        object n = o.GetProp(PK.Name);
                        string name = n?.ToString();
                        string outer = o.GetProp(PK.Outer) is UEObject ou && !ReferenceEquals(ou, o)
                            ? ObjectPathName(ou) : o.OuterPath;
                        if (o.IsPackage && !string.IsNullOrEmpty(name)) return name;   // Outer NULL: the first segment
                        if (string.IsNullOrEmpty(name) || name == "None" || outer is null)
                        {
                            HP1.Core.UETrace.Warn($"ObjectToString: object path {o.Class?.Name}:{name ?? "?"} "
                                + "not modelled (no name or outer) — STOP, §8");
                            return $"<STOP:path:{o.Class?.Name}:{name ?? "?"}>";
                        }
                        return outer + "." + name;
                    }
                case UELib.Core.UObject uo: return HP1.UEScript.Render.ShippedLayout.FullPath(uo);
                case UEResourceRef rr:
                    if (rr.ObjectPath is null || rr.ObjectPath.StartsWith("export:", StringComparison.Ordinal))
                    {
                        HP1.Core.UETrace.Warn($"ObjectToString: resource {rr} has no full path — STOP, §8");
                        return $"<STOP:path:{rr.Class}:{rr.Name}>";
                    }
                    return rr.ObjectPath;
                default: return v.ToString();
            }
        }

        // UE1 `new` operator (NewToken). Constructs a non-actor UObject of the
        // given class. Unlike SpawnActor this creates no frontend object and runs
        // NO actor spawn lifecycle — UWindow windows extend Object (not Actor), are
        // plain VM objects, and the framework calls BeginPlay()/Created() on them
        // itself (UWindowWindow.CreateWindow). Just instantiate + apply class
        // defaults, like the bare construction the HUD/cutscene drivers already do.
        public UEObject NewObject(UClass cls, UEObject outer, string objName, UEObject template = null, UEObject subobjectRoot = null)
        {
            if (cls == null) return null;
            // Cross-package declarations bind to import stubs. The original
            // linker resolves those to the real same-FName export even when the
            // real class is data-only and declares no functions.
            if (UEClassRegistry.IsImportStub(cls))
            {
                var real = UEClassRegistry.Shared.FindForStub(cls);
                if (real != null && !UEClassRegistry.IsImportStub(real)) cls = real;
            }
            // UObject::StaticAllocateObject (Core.dll.c:57713-57720): a class with
            // CLASS_Abstract (UClass+0x488 & 1) — LocalizeError("Abstract") to the
            // log and NULL, no object is created; StaticConstructObject on NULL
            // does not call the constructor and returns NULL.
            if ((UEObjectConfig.ClassFlags(cls) & 0x1u) != 0)
            {
                UETrace.Warn($"[VM] new: class {cls.Name} is abstract — None (StaticAllocateObject)");
                return null;
            }
            var obj = new UEObject { Class = cls, Interp = this };
            if (template is null) obj.LoadDefaults();
            else InitPropertiesFromTemplate(obj, template, subobjectRoot);
            if (outer != null) obj.Props.Put("Outer", outer);
            // execNew (Core.dll.c:25126-25131): Outer == None -> package Transient.
            else obj.OuterPath = "Transient";
            if (!string.IsNullOrEmpty(objName) && objName != "None")
                obj.Props.Put("Name", new UEName(objName));
            // Name None -> StaticConstructObject -> MakeUniqueObjectName(Outer,
            // Class) (Core.dll.c:41313): class-name base + ClassUnique++,
            // while StaticFindObject(NULL, Outer, name) finds an object in THIS
            // outer (Transient or a VM outer object).
            else
                obj.Props["Name"] = new UEName(UELevelRuntime.MintObjectName(cls.Name, () =>
                {
                    int number = ClassUnique.TryGetValue(cls, out int old) ? old : 0;
                    ClassUnique[cls] = number + 1;
                    return number;
                }, outer == null ? TransientObjectNames : _namesInOuter.GetValue(outer, _ => new HashSet<string>(StringComparer.OrdinalIgnoreCase))));
            if (obj.GetProp(PK.Name) is UEName minted)
                (outer == null ? TransientObjectNames
                    : _namesInOuter.GetValue(outer, _ => new HashSet<string>(StringComparer.OrdinalIgnoreCase))).Add(minted.ToString());
            // UE2: InitProperties' ConstructorLink pass with SubobjectRoot = the new object (StaticAllocateObject passes it when
            // no SubobjectRoot is given [HP3 Core 0x1014136a..0x10141385]), after the name is made: a class default's instanced
            // subobject (GUIController.FontStack's `export editinline` fonts) becomes a new object made from the loaded one.
            // With a template InitPropertiesFromTemplate already ran it. HP1/HP2: nothing.
            if (template is null && UEGameProfile.Current?.Game == UEEdition.Game.HP3)
                InstanceSubobjects(obj, r => HP1.UEScript.Render.UE2EmitterViews.LoadSubobject(r.ObjectPath));
            // StaticConstructObject (Core.dll.c:57880-57883): an instance of a class
            // with CLASS_PerObjectConfig immediately reads ITS OWN section (object
            // name) from the Outer's package file, then the instance's LoadLocalized.
            if ((UEObjectConfig.ClassFlags(cls) & UEObjectConfig.CLASS_PerObjectConfig) != 0)
            {
                if (UEConfig.Global is { } gconfig)
                    UEObjectConfig.LoadConfig(gconfig, obj, cls, cls, propagate: false, isInstance: true);
                UEObjectConfig.LoadLocalized(obj, cls, propagate: false, isInstance: true,
                    outerName: outer?.GetProp(PK.Name)?.ToString(), objName: objName);
            }
            return obj;
        }

        // Original: Core.dll ?InitProperties@UObject@@SAXPAEHPAVUClass@@0HPAV1@2@Z [HP3 0x10141200]
        // StaticAllocateObject [HP3 0x101467b0] with a Template (UObject::execCopy; an instanced subobject): the template's
        // property block past the UObject header (+0x2c) is copied whole, then every ConstructorLink property (Class +0x70,
        // CPF_NeedCtorLink 0x400000) is zeroed and CopyCompleteValue'd (vtable +0xac) from the template with
        // SubobjectRoot = the root (the new object itself at the top). For a subobject (SubobjectRoot given) the CPF_Transient
        // (0x2000) properties are first reset from the class defaults; the ConstructorLink ones are then copied from the
        // template all the same. The class constructor (Class +0x510) follows in StaticConstructObject [HP3 0x10146d20].
        // CPF_Native (0x1000) strings, arrays and structs get no CPF_NeedCtorLink (Link [HP3 0x1014ed38 / 0x1014f3e4 /
        // 0x1014f79b]): the original copies their raw bytes, so an array's buffer is shared — stops here, no shipped Copy
        // meets one. UE2 only: HP1/HP2 pass no template.
        void InitPropertiesFromTemplate(UEObject obj, UEObject template, UEObject subobjectRoot)
        {
            foreach (var kv in template.Props)
                if (kv.Key is not ("Name" or "Outer" or "Class" or "ObjectFlags" or "ObjectInternal"))
                    obj.Props.Put(kv.Key, UEValue.CopyValue(kv.Value));
            UEObject root = subobjectRoot ?? obj;
            for (UClass c = obj.Class; c is not null; c = CanonicalSuper(c))
                foreach (UProperty p in c.EnumerateFields<UProperty>())
                {
                    if (p?.Name is null) continue;
                    string key = UEObject.PropKey(obj.Class, c.Name, p.Name.ToString());
                    uint flags = PropertyFlagBits(p);
                    if (key is "Name" or "Outer" or "Class" or "ObjectFlags" or "ObjectInternal") continue;
                    if ((flags & 0x1000) != 0 && p is UArrayProperty or UStructProperty)
                        throw new NotSupportedException($"Copy of {obj.Class.Name}: {p.Name} is a native array/struct (raw byte copy shares its buffers) — STOP, §4");
                    if (subobjectRoot is not null && (flags & 0x2000) != 0 && !NeedCtorLink(p))
                        obj.Props.Put(key, UEValue.CopyValue(ClassDefaultsBag(obj.Class).GetProp(key)));
                    else if (obj.Props.TryGetValue(key, out object v))
                        obj.Props.Put(key, CopyCompleteValue(p, v, root));
                }
        }

        // InitProperties' ConstructorLink pass for an object made from its class defaults with SubobjectRoot = itself: the
        // StaticAllocateObject of a spawn passes DestObject = the object (RF_NeedLoad clear) and InitProperties takes it as the
        // root when no SubobjectRoot is given [HP3 Core 0x1014136a..0x10141385], so every instanced default (an AEmitter's
        // `export editinline` Emitters) becomes a new object made from it as template. A default that is still a reference
        // (a class-default subobject the VM keeps as UEResourceRef) is first resolved to its loaded object by `template`.
        // UE2 only: HP1/HP2 call nothing here.
        internal void InstanceSubobjects(UEObject obj, Func<UEResourceRef, UEObject> template)
        {
            for (UClass c = obj.Class; c is not null; c = CanonicalSuper(c))
                foreach (UProperty p in c.EnumerateFields<UProperty>())
                {
                    if (p?.Name is null || !NeedCtorLink(p)) continue;
                    string key = UEObject.PropKey(obj.Class, c.Name, p.Name.ToString());
                    if (!obj.Props.TryGetValue(key, out object v)) continue;
                    UProperty e = p is UArrayProperty ap ? ap.InnerProperty : p;
                    if (Instanced(e))
                    {
                        if (v is UEResourceRef r) v = template(r);
                        else if (v is List<object> l) for (int i = 0; i < l.Count; i++) if (l[i] is UEResourceRef ri) l[i] = template(ri);
                    }
                    obj.Props.Put(key, CopyCompleteValue(p, v, obj));
                }
        }

        // UProperty::PropertyFlags (+0x40) as its 32 bits (the sign bit is a flag)
        static uint PropertyFlagBits(UProperty p) => unchecked((uint)Convert.ToInt64(p.PropertyFlags));

        // Original: Core.dll ?Link@UObjectProperty@@UAEXAAVFArchive@@PAVUProperty@@@Z [HP3 0x1014e860]
        // CPF_NeedCtorLink of an object property: (CPF_EditInline 0x4000000 and CPF_ExportObject 0x8) or the sign bit.
        // (UObjectProperty::Serialize [HP3 0x1014e9d0] adds both flags for a CLASS_EditInlineNew PropertyClass when saving, so
        // the package carries them.) Judged with CopyCompleteValue by tools/hp3/copy_judge.py.
        static bool Instanced(UProperty p)
        {
            uint f = PropertyFlagBits(p);
            return p is UObjectProperty && ((f & 0x4000008) == 0x4000008 || (f & 0x80000000) != 0);
        }

        // CPF_NeedCtorLink as the Link bodies set it: strings and arrays, delegates, instanced objects, structs with a
        // ConstructorLink (Struct +0x70) — none of the first and last when CPF_Native.
        static bool NeedCtorLink(UProperty p)
        {
            bool native = (PropertyFlagBits(p) & 0x1000) != 0;
            switch (p)
            {
                case UStrProperty or UArrayProperty: return !native;
                case UDelegateProperty: return true;
                case UStructProperty sp:
                    if (native) return false;
                    for (UStruct s = HP1.UEScript.Render.ShippedLayout.ResolveStruct(sp.Struct).Struct; s is not null; s = s.Super as UStruct)
                        foreach (UProperty m in s.EnumerateFields<UProperty>()) if (NeedCtorLink(m)) return true;
                    return false;
                default: return Instanced(p);
            }
        }

        // Original: Core.dll ?CopyCompleteValue@UObjectProperty@@UBEXPAX0PAVUObject@@@Z [HP3 0x1014e920]
        // Original: Core.dll ?CopyCompleteValue@UArrayProperty@@UBEXPAX0PAVUObject@@@Z [HP3 0x1014d550]
        // Original: Core.dll ?CopySingleValue@UStructProperty@@UBEXPAX0PAVUObject@@@Z [HP3 0x101515b0]
        // The value is already a copy (UEValue.CopyValue: arrays and structs by value, references as they are); what is left
        // is the object property's own rule — CPF_NeedCtorLink, a SubobjectRoot and (not GIsEditor): each non-null element
        // becomes StaticConstructObject(its Class, SubobjectRoot->Outer, NAME_None, 0, Template = it, GError, SubobjectRoot).
        // An array walks its elements with Inner's CopyCompleteValue when Inner has CPF_NeedCtorLink, a struct every member.
        internal object CopyCompleteValue(UProperty p, object v, UEObject root)
        {
            switch (v)
            {
                case List<object> l:
                    UProperty e = p is UArrayProperty ap ? ap.InnerProperty : p;
                    for (int i = 0; i < l.Count; i++) l[i] = CopyCompleteValue(e, l[i], root);
                    return l;
                case UEObject s when s.IsStruct && p is UStructProperty sp:
                    for (UStruct st = HP1.UEScript.Render.ShippedLayout.ResolveStruct(sp.Struct).Struct; st is not null; st = st.Super as UStruct)
                        foreach (UProperty m in st.EnumerateFields<UProperty>())
                            if (m?.Name is not null && s.Props.TryGetValue(m.Name.ToString(), out object mv))
                                s.Props.Put(m.Name.ToString(), CopyCompleteValue(m, mv, root));
                    return s;
                // Original: Core.dll ?CopyCompleteValue@UDelegateProperty@@UBEXPAX0PAVUObject@@@Z [HP3 0x1014e150]
                // With a SubobjectRoot: FunctionName copied; Object = SubobjectRoot when the source's Object is a UClass
                // (Cast<UClass>: its Class chain reaches UClass::StaticClass [0x1014e170..0x1014e183]) and SubobjectRoot->IsA it
                // [0x1014e198], else the source's Object. A subobject template's `OnClick=Page.InternalOnClick` names the page's
                // class, so the instanced control is bound to the page that instanced it. A static array walks its elements
                // alike [0x1014e1b2..] (the List case above, element by element).
                case UEDelegate d when p is UDelegateProperty:
                    {
                        UClass dc = d.Object as UClass;
                        if (dc is null && d.Object is UEResourceRef { ObjectPath: string op } && op.Split('.') is [string pkg, string nm])
                            dc = UEClassRegistry.Shared.Find(pkg, nm) is { } fc && string.Equals(fc.Package?.PackageName, pkg, StringComparison.OrdinalIgnoreCase)
                                && string.Equals(fc.Name, nm, StringComparison.OrdinalIgnoreCase) ? fc : null;
                        if (dc is not null)
                            for (UClass c = root.Class; c is not null; c = CanonicalSuper(c))
                                if (ReferenceEquals(c, dc)) return new UEDelegate(root, d.FunctionName);
                        return d;
                    }
                case UEObject o when !o.IsStruct && Instanced(p):
                    return NewObject(o.Class, root.GetProp(PK.Outer) as UEObject, null, o, root)
                        ?? throw new InvalidOperationException($"instanced subobject {o.Class?.Name}: StaticConstructObject failed (GError)");
                case null: return null;
                // a template's instanced subobject the template still holds as a reference by path (a script package's
                // class-default subobject: GUIComboBox.EditBox1 of an Options page's combo box) is the loaded object the
                // original's pointer names; it is instanced as such
                case UEResourceRef r when Instanced(p) && r.ObjectPath is not null:
                    return CopyCompleteValue(p, HP1.UEScript.Render.UE2EmitterViews.LoadSubobject(r.ObjectPath), root);
                default:
                    if (Instanced(p)) throw new NotSupportedException($"instanced subobject {p.Name}: the template {v} is not a script object — STOP, §4");
                    return v;
            }
        }
    }
}
