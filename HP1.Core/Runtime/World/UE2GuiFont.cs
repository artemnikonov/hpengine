// HP3 (UE2) GUI fonts: UGUIFont::execGetFont (the font for a resolution, cached in FontArrayFonts) and, on the SAP path
// (GLanguage not "INT": the Russian release), the viewport's native font. Source: HP3 GUI.dll / Core.dll / WinDrv.dll
// disassembly with the decompile.
using System;
using System.Collections.Generic;
using HP1.Core;

namespace HP1.UEScript
{
    // The native fields of a font UWindowsViewport::CreateNativeFont made (UFont +0x60 face, +0x6c size, +0x70 the HFONT,
    // +0x74 = 1): Core keeps the face, height and charset; the OS font (CreateFontW(-Size, 0, 0, 0, FW_NORMAL 400, 0, 0, 0,
    // CharSet, 0, 0, PROOF_QUALITY 3, 0, Face)) is the frontend's to make from them.
    public static class UE2NativeFont
    {
        public const string Face = "NativeFontFace", Size = "NativeFontSize", CharSet = "NativeFontCharSet";
    }

    public static partial class UE2Gui
    {
        // Original: Core.dll ?NeedSAPFont@UObject@@SAHXZ [HP3 0x1013e3c0]   _wcsicmp(GLanguage, L"INT") != 0
        public static bool NeedSAPFont() => UEHp3PersistentStore.Wcsicmp(UELocalization.Language ?? "", "INT") != 0;

        // StaticLoadObject(UFont, name, LOAD_NoWarn) of the running level (UEHp3Level), null = None; set by the level.
        public static Func<string, object> LoadFont;
        // The warning log (GWarn->Logf).
        public static Action<string> Warn;

        // The index: unless bFixedSize, the count of FontArrayResolutions entries <= XRes; at most FontArrayNames.Num - 1.
        // FontArrayFonts grows (zeroed) to hold it; a font already there is the result. Otherwise, without NeedSAPFont or
        // without a Canvas, FontArrayFonts[i] = Cast<UFont>(StaticLoadObject(UFont, *FontArrayNames(i), NULL, NULL,
        // LOAD_NoWarn 2, NULL)) [0x10019e00..0x10019e52] (the INT release); with them, the SAP font: Tiny/Small/Med/BigFont for
        // index 0/1/2/more, face = Localize("All", <that>"Name", "SAPFont"), size = appAtoi(Localize("All", <that>"Size",
        // "SAPFont")), FontArrayFonts[i] = Canvas.Viewport->CreateNativeFont (vtable +200). Still None after either path:
        // GWarn->Logf("Warning: %s could not load font %s", GetName(), *FontArrayNames(i)) [0x10019e66..0x10019e97]; the
        // result is FontArrayFonts[i] (None then). An empty FontArrayNames (index -1) reads FontArrayFonts[-1] in the original:
        // no shipped GUIFont has one, it stops here.
        // Original: GUI.dll ?execGetFont@UGUIFont@@QAEXAAUFFrame@@QAX@Z [HP3 body 0x10019b40]
        public static object GetFont(UEObject font, UEObject canvas, int xres)
        {
            var names = font.GetProp("FontArrayNames") as List<object> ?? new List<object>();
            if (canvas?.GetProp("Viewport") is UEObject screen) xres = StandardStepWidth(xres, I(screen, UE2GuiViewport.SizeY));
            int i = 0;
            if (!B(font, "bFixedSize") && font.GetProp("FontArrayResolutions") is List<object> res)
                while (i < res.Count && UEValue.ToInt(res[i]) <= xres) i++;
            if (names.Count - 1 < i) i = names.Count - 1;
            if (i < 0) throw new NotSupportedException($"UGUIFont::execGetFont {font.GetProp("Name")}: no FontArrayNames (the original reads FontArrayFonts[-1])");
            if (font.GetProp("FontArrayFonts") is not List<object> fonts) font.SetProp("FontArrayFonts", fonts = new List<object>());
            while (fonts.Count < i + 1) fonts.Add(null);
            if (fonts[i] is not null) return fonts[i];
            if (!NeedSAPFont() || canvas is null)
                fonts[i] = (LoadFont ?? throw new InvalidOperationException("UGUIFont::execGetFont: no running level to load a font"))(names[i] as string ?? "");
            else
            {
                string key = i switch { 0 => "TinyFont", 1 => "SmallFont", 2 => "MedFont", _ => "BigFont" };
                string face = UELocalization.Localize("All", key + "Name", "SAPFont");
                int size = UEValue.LeadingAtoi(UELocalization.Localize("All", key + "Size", "SAPFont"));
                UEObject vp = canvas.GetProp("Viewport") as UEObject ?? throw new NullReferenceException("UGUIFont::execGetFont: Canvas.Viewport is None (read unchecked)");
                fonts[i] = CreateNativeFont(vp, face, size);
            }
            if (fonts[i] is null) Warn?.Invoke($"Warning: {font.GetProp("Name")} could not load font {names[i] as string ?? ""}");
            return fonts[i];
        }

        // NOT ORIGINAL (D-44 Interface Size, DECISIONS 2026-12-13 "Interface Size steps"): the width GetFont picks the font by.
        // The callers pass a canvas width (the GUI's 4:3 region), which shrinks as the step grows: picked by it, Larger took a
        // smaller font and Smaller a bigger one, and the steps looked alike (5120x2880, HPGUIFont: 60 / 72 / 70 px). The
        // width is the Standard step's (xres * s / Standard's s), so a step scales the text by its scale, but at most 4/3 of
        // the step's own width (Larger: the font the original picks for a screen a third wider than the canvas, at most a
        // third larger than the canvas's own; with the Standard step's font the Deck's Larger, 2x on a 400-row canvas, ran
        // the menu text out of its boxes). Without the interface scale (headless, judges) the original's width.
        static int StandardStepWidth(int xres, int screenY)
        {
            int s = InterfaceScale(screenY), standard = InterfaceScaleOn ? UEConfig.UIScaleFor(screenY, 0) : 1;
            return s == standard ? xres : Math.Min((xres * s + standard / 2) / standard, xres * 4 / 3);
        }

        // A new UFont, `new(UFont::StaticClass(), NAME_None, RF_Public) UFont` (UFont::operator new(0x78, UFont::StaticClass(),
        // FName(0), 4) [HP3 WinDrv 0x1110404c..0x11104066]: the Outer is the class Engine.Font, the name minted) with the face,
        // the height and the charset by the language: Caps(GetLanguage()) containing JAP 0x80, else KOR 0x82, THA 0xde,
        // CHI 0x88, TRA 0x88, SIM 0x81 (checked in that order), else DEFAULT_CHARSET 1. The HFONT is the frontend's.
        // Original: WinDrv.dll ?CreateNativeFont@UWindowsViewport@@UAEPAVUFont@@PBGH@Z [HP3 thunk 0x11101019, body 0x11104030]
        sealed class Counter { public int N; }
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<UEInterpreter, Counter> FontUnique = new();
        // A level travel gives the viewport the new level's VM (UEHp3Boot.RehomeSession): UFont's ClassUnique is the process's,
        // so the count goes on from where it stood.
        internal static void CarryFontUnique(UEInterpreter from, UEInterpreter to)
        {
            lock (FontUnique) if (FontUnique.TryGetValue(from, out var box)) FontUnique.AddOrUpdate(to, new Counter { N = box.N });
        }
        public static UEObject CreateNativeFont(UEObject viewport, string face, int size)
        {
            UEInterpreter interp = viewport.Interp ?? throw new InvalidOperationException("CreateNativeFont: the viewport has no VM");
            // UFont is intrinsic (not in Engine.u): the object gets the nearest script class, Core.Object, and the name
            // MakeUniqueObjectName gives in its Outer: "Font" + UFont's ClassUnique (counted per VM here)
            var f = new UEObject { Class = UEClassRegistry.Shared.Find("Core", "Object") ?? throw new InvalidOperationException("no Core.Object class"), Interp = interp };
            f.LoadDefaults();
            f.OuterPath = "Engine.Font";
            UEHp3Assets.MadeByNative(f, 4u);   // RF_Public
            int n;
            lock (FontUnique) { n = FontUnique.TryGetValue(interp, out var box) ? box.N : 0; FontUnique.AddOrUpdate(interp, new Counter { N = n + 1 }); }
            f.Props.Put("Name", new UEName("Font" + n));
            string lang = (UELocalization.Language ?? "").ToUpperInvariant();
            int cs = lang.Contains("JAP") ? 0x80 : lang.Contains("KOR") ? 0x82 : lang.Contains("THA") ? 0xde : lang.Contains("CHI") ? 0x88
                : lang.Contains("TRA") ? 0x88 : lang.Contains("SIM") ? 0x81 : 1;
            f.Props.Put(UE2NativeFont.Face, face); f.Props.Put(UE2NativeFont.Size, size); f.Props.Put(UE2NativeFont.CharSet, cs);
            return f;
        }
    }

    // The UFont behind a script Font value, as UCanvas's text bodies read it (UE2CanvasText.cs). A font made by
    // CreateNativeFont (the GUI's SAP path: a UEObject with the native fields; Canvas.CreateNativeFont: the shared
    // UENativeFonts reference) is a native font served by the shared substitute (UENativeFonts.Create / Of, NOT ORIGINAL,
    // the same code path as HP1 / HP2); a Font reference (Package[.Group].Name) is the package's bitmap UFont, read by
    // UE2TextureReader.ReadFont after its tags, its pages the package's texture exports. One per script value.
    public static class UE2Fonts
    {
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<object, UE2Font> Memo = new();

        public static UE2Font Of(object font, string root)
        {
            if (font is null) return null;
            lock (Memo) if (Memo.TryGetValue(font, out UE2Font m)) return m;
            UE2Font f = font switch
            {
                UEObject o when o.Props.ContainsKey(UE2NativeFont.Face) =>
                    Native(UENativeFonts.Of(UENativeFonts.Create(o.Props[UE2NativeFont.Face] as string, UEValue.ToInt(o.Props[UE2NativeFont.Size]), page: false))),
                UEResourceRef r when UENativeFonts.Of(r) is UENativeFont nf => Native(nf),
                UEResourceRef r => Bitmap(r, root),
                _ => throw new NotSupportedException($"canvas font: a {font.GetType().Name} is not a Font"),
            };
            lock (Memo) Memo.AddOrUpdate(font, f);
            return f;
        }

        static UE2Font Native(UENativeFont nf) => new UE2Font
        {
            Native = nf,
            Characters = Array.Empty<UE2FontCharacter>(),
            Textures = Array.Empty<int>(),
            Pages = Array.Empty<object>(),
            CharRemap = Array.Empty<UE2FontRemap>(),
        };

        static UE2Font Bitmap(UEResourceRef r, string root)
        {
            string[] path = (r.ObjectPath ?? throw new NotSupportedException($"canvas font {r.Name}: no package path")).Split('.');
            string file = UEInstallPath.PackageFile(root, path[0]) ?? throw new System.IO.FileNotFoundException($"canvas font {r.ObjectPath}: no package {path[0]}");
            var reader = UEPackageReader.Shared(file);
            PackageExport e = Array.Find(reader.Exports, x => string.Equals(x.Name, path[^1], StringComparison.OrdinalIgnoreCase)
                && string.Equals(reader.ClassName(x), "Font", StringComparison.OrdinalIgnoreCase))
                ?? throw new NotSupportedException($"canvas font {r.ObjectPath}: no Font export {path[^1]} in {file}");
            var d = UETaggedProperties.Export(reader, e, UEClassRegistry.Shared.Find("Core", "Object"), idx => idx);
            UE2Font f = UE2TextureReader.ReadFont(new RawReader(reader.Data) { Position = e.Offset + d.End, Names = reader.NameTable }, reader.Version);
            f.Pages = Array.ConvertAll(f.Textures, t => t == 0 ? null : t > 0 ? (object)new UEResourceRef("Texture", reader.Exports[t - 1].Name, reader.ObjectFullPath(t))
                : throw new NotSupportedException($"canvas font {r.ObjectPath}: an imported page is not resolved (no shipped font has one)"));
            return f;
        }
    }
}
