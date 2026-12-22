// HP3 map data read from the shipped packages (moved from runtime_poc for the product's HP3 frame, UEHp3FrameHost):
// one package reader per package name, an object reference resolved to its package's export, an export's tags flattened
// over its class chain (UEHp3Props.Dump's form), the terrain's textures and a TerrainInfo export as loaded.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using HP1.Core;
using HP1.UEScript.Render;
using UELib.Core;

namespace HP1.UEScript;

public static class UEHp3TerrainLoad
{
    public sealed class Ctx
    {
        public string Root; public UEClassRegistry Reg;
        public readonly Dictionary<string, UEPackageReader> Readers = new(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<(string, int), UE2TerrainTexture> Textures = new();
        public readonly Dictionary<UE2TerrainTexture, (string Pkg, int Export)> Keys = new();
    }

    public static UEPackageReader Open(Ctx c, string pkg)
    {
        if (c.Readers.TryGetValue(pkg, out var r)) return r;
        // The file the linker loaded the package from: appFindPackageFile [HP3 Core 0x1013a2f0] through Default.ini's
        // [Core.System] Paths (UEInstallPath.PackageFile). Not "the first file of that name in a directory listing": the
        // listing's order is the file system's, and System holds Engine.dll / Engine.int next to Engine.u (NTFS lists
        // Engine.dll first: every Engine.* texture was read from the DLL on Windows, issue #23).
        string f = UEInstallPath.PackageFile(c.Root, pkg) ?? throw new FileNotFoundException($"package {pkg} not in the release");
        return c.Readers[pkg] = UEPackageReader.Shared(f);
    }

    // An object reference of reader -> (its package's reader, export index 1-based)
    public static (UEPackageReader R, int E) Resolve(Ctx c, UEPackageReader r, int idx)
    {
        if (idx > 0) return (r, idx);
        string full = r.ObjectFullPath(idx) ?? throw new InvalidDataException($"{r.PackageName}: import {idx} does not resolve");
        var pr = Open(c, full.Split('.')[0]);
        return (pr, ObjectExport(pr, full));
    }

    // The export of an object (not a class) at a package path, the one UEHp3Assets.PackageObjectLoader makes: a package may
    // hold a class and an object of the same name (kwGame's class CompanionTrigger and its Texture CompanionTrigger, the
    // class's default sprite; HP3_Adv5Shack's frame read the class export as the texture). The linker matches an import by
    // name, outer AND class name (a UClass export's class name is "Class", ClassIndex 0), so an object import never resolves
    // to a class export. All callers here ask for objects (textures, palettes, meshes, volumes), never a class.
    // Original: Core.dll not exported: FUN_10131f10 [HP3 0x10131f10] (ULinkerLoad::FindExportIndex: unwind string
    // "ULinkerLoad::FindExportIndex" in its catch 0x101320d0; caller ULinkerLoad::Create FUN_101320f0)
    public static int ObjectExport(UEPackageReader r, string path)
        => r.ExportsAt(path).Where(x => r.ClassName(r.Exports[x - 1]) != "None").DefaultIfEmpty(0).First() is int i and > 0 ? i
            : throw new InvalidDataException($"{path}: no such export");

    public static UClass ClassOf(Ctx c, UEPackageReader r, PackageExport e)
    {
        string full = r.ObjectFullPath(e.ClassIndex);
        int dot = full.IndexOf('.');
        return c.Reg.Find(full[..dot], full[(dot + 1)..]) ?? throw new InvalidDataException($"no script class {full}");
    }

    // flattened tags (the props dump's form): class defaults of every class in the chain from Object down, then the object
    public static (Dictionary<string, string> Tags, int End) Flat(UEPackageReader r, PackageExport e, UClass cls)
    {
        var writes = new List<UETaggedProperties.Write>();
        var chain = new List<UClass>();
        for (UClass k = cls; k != null; k = UEInterpreter.CanonicalSuper(k)) chain.Add(k);
        chain.Reverse();
        foreach (UClass k in chain) writes.AddRange(UETaggedProperties.ClassDefaults(k, i => new UEMapRef(i)).Writes);
        var d = UETaggedProperties.Export(r, e, cls, i => new UEMapRef(i));
        writes.AddRange(d.Writes);
        var sw = new StringWriter();
        UEHp3Props.Dump(sw, cls, writes);
        var tags = new Dictionary<string, string>();
        foreach (string l in sw.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries)) { var f = l.TrimEnd('\r').Split('\t'); tags[f[0]] = f[1]; }
        return (tags, d.End);
    }
    public static int I(Dictionary<string, string> t, string k) => t.TryGetValue(k, out var v) ? int.Parse(v[2..]) : 0;
    // a float tag (the dump omits zeros): F:<bits hex>
    public static float F(Dictionary<string, string> t, string k)
        => t.TryGetValue(k, out var v) ? BitConverter.Int32BitsToSingle(int.Parse(v[2..], NumberStyles.HexNumber)) : 0f;

    public static UE2TerrainTexture Texture(Ctx c, UEPackageReader r, int idx, bool mips)
    {
        if (idx == 0) return null;
        var (pr, ei) = Resolve(c, r, idx);
        if (c.Textures.TryGetValue((pr.PackageName, ei), out var t)) { if (mips && t.Mip0 == null) throw new InvalidDataException("texture mips asked late"); return t; }
        PackageExport e = pr.Exports[ei - 1];
        UClass cls = ClassOf(c, pr, e);
        var (tags, end) = Flat(pr, e, cls);
        bool isTex = false;
        for (UClass k = cls; k != null; k = UEInterpreter.CanonicalSuper(k)) if (k.Name.ToString() == "Texture") isTex = true;
        t = new UE2TerrainTexture
        {
            Name = $"{pr.PackageName}.{e.Name}",
            IsTexture = isTex,
            Flags80 = (tags.ContainsKey("Texture.bMasked") ? 1u : 0) | (tags.ContainsKey("Texture.bAlphaTexture") ? 2u : 0),
            Format = (byte)I(tags, "BitmapMaterial.Format"),
            USize = I(tags, "BitmapMaterial.USize"),
            VSize = I(tags, "BitmapMaterial.VSize"),
        };
        if (mips && isTex)
        {
            var tx = UE2TextureReader.ReadTexture(new RawReader(pr.Data) { Position = e.Offset + end, Names = pr.NameTable }, pr.Version, false, false);
            t.Mip0 = tx.Mips.Length > 0 ? tx.Mips[0].DataArray : null;
            if (t.Format == 0) throw new NotSupportedException($"{t.Name}: a P8 terrain texture (palette not read by this runner)");
        }
        c.Textures[(pr.PackageName, ei)] = t; c.Keys[t] = (pr.PackageName, ei);
        return t;
    }

    // A TerrainInfo export as loaded (its flattened tags and the end of them): the native body and its sectors', the layers'
    // Texture / AlphaMap and the TerrainMap resolved with their first mips. The render data is built at the first Render.
    public static (UE2TerrainRenderData T, UE2TerrainInfo Ti, UE2TerrainSector[] Secs) Load(Ctx c, UEPackageReader r, PackageExport e,
        Dictionary<string, string> tags, int end, UClass objCls, string tid)
    {
        var ti = UE2TerrainReader.ReadTerrainInfo(new RawReader(r.Data) { Position = e.Offset + end, Names = r.NameTable }, r.Version);
        var t = new UE2TerrainRenderData
        {
            HeightmapX = ti.HeightmapX,
            HeightmapY = ti.HeightmapY,
            SectorsX = ti.SectorsX,
            SectorsY = ti.SectorsY,
            TerrainSectorSize = I(tags, "TerrainInfo.TerrainSectorSize"),
            Inverted = tags.ContainsKey("TerrainInfo.Inverted"),
            Vertices = ti.Vertices,
            FaceNormals = ti.FaceNormals,
            VertexColors = ti.VertexColors,
            TerrainMap = Texture(c, r, I(tags, "TerrainInfo.TerrainMap"), true),
            DecoLayerOffset = F(tags, "TerrainInfo.DecoLayerOffset"),
        };
        t.DecoLayers = new UE2DecorationLayer[I(tags, "TerrainInfo.DecoLayers")];
        for (int k = 0; k < t.DecoLayers.Length; k++)
        {
            string D = $"TerrainInfo.DecoLayers#{k}.";
            FRange Rg(string m) => new FRange(F(tags, D + m + ".Min"), F(tags, D + m + ".Max"));
            t.DecoLayers[k] = new UE2DecorationLayer
            {
                ShowOnTerrain = I(tags, D + "ShowOnTerrain"),
                ScaleMap = Texture(c, r, I(tags, D + "ScaleMap"), true),
                DensityMap = Texture(c, r, I(tags, D + "DensityMap"), true),
                ColorMap = Texture(c, r, I(tags, D + "ColorMap"), true),
                StaticMesh = I(tags, D + "StaticMesh"),
                ScaleMultiplier = new FRangeVector { X = Rg("ScaleMultiplier.X"), Y = Rg("ScaleMultiplier.Y"), Z = Rg("ScaleMultiplier.Z") },
                FadeoutRadius = Rg("FadeoutRadius"),
                DensityMultiplier = Rg("DensityMultiplier"),
                MaxPerQuad = I(tags, D + "MaxPerQuad"),
                Seed = I(tags, D + "Seed"),
                AlignToTerrain = I(tags, D + "AlignToTerrain"),
                DrawOrder = (byte)I(tags, D + "DrawOrder"),
                ShowOnInvisibleTerrain = I(tags, D + "ShowOnInvisibleTerrain"),
                LitDirectional = I(tags, D + "LitDirectional"),
                DisregardTerrainLighting = I(tags, D + "DisregardTerrainLighting"),
                RandomYaw = I(tags, D + "RandomYaw"),
                DisplayInSoftwareMode = tags.ContainsKey(D + "DisplayInSoftwareMode"),
            };
        }
        uint[] Bits(string k) => Enumerable.Range(0, I(tags, $"TerrainInfo.{k}")).Select(i => unchecked((uint)I(tags, $"TerrainInfo.{k}#{i}"))).ToArray();
        t.QuadVisibilityBitmap = Bits("QuadVisibilityBitmap"); t.EdgeTurnBitmap = Bits("EdgeTurnBitmap");
        int hxy = ti.HeightmapX * ti.HeightmapY / 32;
        if (t.QuadVisibilityBitmap.Length != hxy || t.EdgeTurnBitmap.Length != hxy)
            throw new NotSupportedException($"{tid}: bitmaps of {t.QuadVisibilityBitmap.Length}/{t.EdgeTurnBitmap.Length} words; PostLoad resets them (not ported)");
        for (int k = 0; k < 32; k++)
        {
            int tx = I(tags, $"TerrainInfo.Layers[{k}].Texture"), am = I(tags, $"TerrainInfo.Layers[{k}].AlphaMap");
            if (tx == 0 && am == 0) continue;
            string L = $"TerrainInfo.Layers[{k}].";
            var ls = t.Layers[k] = new UE2TerrainLayerState
            {
                Texture = Texture(c, r, tx, false),
                AlphaMap = Texture(c, r, am, true),
                UScale = F(tags, L + "UScale"),
                VScale = F(tags, L + "VScale"),
                UPan = F(tags, L + "UPan"),
                VPan = F(tags, L + "VPan"),
                TextureMapAxis = (byte)I(tags, L + "TextureMapAxis"),
                TextureRotation = F(tags, L + "TextureRotation"),
                LayerRotation = new UERotator(I(tags, L + "LayerRotation.Pitch"), I(tags, L + "LayerRotation.Yaw"), I(tags, L + "LayerRotation.Roll")),
            };
            string[] planes = { "XPlane", "YPlane", "ZPlane", "WPlane" }, comps = { "X", "Y", "Z", "W" };
            for (int m = 0; m < 16; m++) ls.TerrainMatrix[m] = F(tags, $"{L}TerrainMatrix.{planes[m / 4]}.{comps[m % 4]}");
        }
        FCoords Coords(UEVector[] v) => new FCoords { Origin = v[0], X = v[1], Y = v[2], Z = v[3] };
        t.ToWorld = Coords(ti.ToWorld); t.ToHeightmap = Coords(ti.ToHeightmap);
        t.Sectors = new UE2TerrainSectorState[ti.Sectors.Length];
        var secs = new UE2TerrainSector[ti.Sectors.Length];
        for (int k = 0; k < ti.Sectors.Length; k++)
        {
            PackageExport se = r.Exports[ti.Sectors[k] - 1];
            var sd = UETaggedProperties.Export(r, se, objCls, i => i);
            var sec = secs[k] = UE2TerrainReader.ReadTerrainSector(new RawReader(r.Data) { Position = se.Offset + sd.End, Names = r.NameTable }, r.Version);
            t.Sectors[k] = new UE2TerrainSectorState { QuadsX = sec.Int64, QuadsY = sec.Int68, OffsetX = sec.Int6C, OffsetY = sec.Int70, LightInfos = sec.LightInfos38 };
        }
        return (t, ti, secs);
    }
}

// An export's tags as text lines (<Declarer>.<Property>[k]#i.Member <tab> <kind>:<value>), defaults omitted.
public static class UEHp3Props
{
    public static void Dump(TextWriter w, UClass cls, List<UETaggedProperties.Write> writes)
    {
        var o = new UEObject { Class = cls };
        foreach (var x in writes) UETaggedProperties.Apply(o, x);
        for (UClass c = cls; c is not null; c = UEInterpreter.CanonicalSuper(c))
            foreach (UProperty p in c.EnumerateFields<UProperty>())
            {
                string decl = p.Outer?.Name?.ToString(), name = p.Name?.ToString();
                Prop(w, $"{decl}.{name}", p, o.Props.TryGetValue(UEObject.PropKey(cls, decl, name), out object v) ? v : null);
            }
    }

    static void Prop(TextWriter w, string path, UProperty p, object v)
    {
        if (p.ArrayDim <= 1) { Elem(w, path, p, v); return; }
        var list = v as IList;
        for (int k = 0; k < p.ArrayDim; k++) Elem(w, $"{path}[{k}]", p, list is not null && k < list.Count ? list[k] : null);
    }

    static void Elem(TextWriter w, string path, UProperty p, object v)
    {
        switch (p)
        {
            case UByteProperty: { int n = v is byte b ? b : 0; if (n != 0) w.WriteLine($"{path}\tI:{n}"); return; }
            case UIntProperty: { int n = v is int i ? i : 0; if (n != 0) w.WriteLine($"{path}\tI:{n}"); return; }
            case UBoolProperty: if (v is true) w.WriteLine($"{path}\tB:1"); return;
            case UFloatProperty: { int bits = v is float f ? BitConverter.SingleToInt32Bits(f) : 0; if (bits != 0) w.WriteLine($"{path}\tF:{bits:x8}"); return; }
            case UNameProperty: { string n = v?.ToString() ?? "None"; if (!n.Equals("None", StringComparison.OrdinalIgnoreCase)) w.WriteLine($"{path}\tN:{n.ToLowerInvariant()}"); return; }
            case UStrProperty: if (v is string s && s.Length > 0) w.WriteLine($"{path}\tS:{Esc(s)}"); return;
            case UDelegateProperty:
                if (v is UEDelegate dg)
                {
                    int oi = (dg.Object as UEMapRef)?.Index ?? 0; string fn = dg.FunctionName.ToLowerInvariant();
                    if (oi != 0 || fn != "none") w.WriteLine($"{path}\tD:{oi}:{fn}");
                }
                return;
            case UObjectProperty: if (v is UEMapRef r && r.Index != 0) w.WriteLine($"{path}\tO:{r.Index}"); return;
            case UArrayProperty ap:
                {
                    var list = v as IList;
                    if (list is null || list.Count == 0) return;
                    w.WriteLine($"{path}\tL:{list.Count}");
                    for (int k = 0; k < list.Count; k++) Elem(w, $"{path}#{k}", ap.InnerProperty, list[k]);
                    return;
                }
            case UStructProperty sp:
                {
                    if (v is null) return;
                    var (def, _) = HP1.UEScript.Render.ShippedLayout.ResolveStruct(sp.Struct);
                    foreach (UProperty f in UEObject.SerializeBinFields(def))
                    {
                        string fn = f.Name?.ToString();
                        object m = v is UEObject bag ? bag.GetProp(fn) : UEValue.GetStructMember(v, fn);
                        Prop(w, $"{path}.{fn}", f, m);
                    }
                    return;
                }
            default: throw new NotSupportedException($"dump: {p.GetType().Name} {path}");
        }
    }

    static string Esc(string s) => s.Replace("\\", "\\\\").Replace("\t", "\\t").Replace("\n", "\\n").Replace("\r", "\\r");
}
