// HP3 natives of the game layer outside the level/tick/store files: Core's localization pair, KWGame.dll's bodies and
// the scene manager. Source: HP3 Core.dll / Engine.dll / KWGame.dll disassembly
// with the matching decompiles.
using System;

namespace HP1.UEScript
{
    public static class UEHp3GameNatives
    {
        public static readonly string[] NativeNames = { "Localize", "GetLanguage", "GetTotalSceneTime", "LoadStringArray", "SaveConfig", "StaticSaveConfig", "GetIniEntry" };

        public static void Register(Action<int, string, UENativeHandler> pair)
        {
            static string S(object[] a, int i) => a.Length > i ? a[i] as string ?? a[i]?.ToString() ?? "" : "";
            // execLocalize: three FStrings, then Localize(Section, Key, Package, NULL, 0) [0x101374b0] — the same body as
            // HP1's (key when !GIsStarted || !GConfig; "%s.%s" file per language with the "int" retry; the
            // "<?%s?%s.%s.%s?>" marker on a miss), so the one UELocalization.Localize serves it. The shipped cutscene
            // scripts are read through it: Localize("CutScene", "line_N", "Cutscenes\\" $ ScriptFileName) until the marker.
            // Original: Core.dll ?execLocalize@UObject@@QAEXAAUFFrame@@QAX@Z [HP3 0x1012aad0]
            pair(0, "Localize", (interp, frame, args) => UELocalization.Localize(S(args, 0), S(args, 1), S(args, 2)));
            // (array<string> StringArray, string Filename): the array by its address (UEInterpreter.IsAddressParam), then
            // LoadStringArray(Array, Filename); the Result is not written (the caller's zeroed string).
            // Original: Core.dll ?execLoadStringArray@UObject@@QAEXAAUFFrame@@QAX@Z [HP3 0x1012c890]
            pair(2001, "LoadStringArray", (interp, frame, args) =>
            {
                args[0] = LoadStringArray(S(args, 1));
                return "";
            });
            // execGetIniEntry: three FStrings (Section, Key, Filename; an empty one passed as L"" [0x101d7ba8]), then
            // GetIniEntry(Section, Key, Filename) and the Result string set from its answer. GetIniEntry [HP3 0x10137690]:
            // Value = appStaticString1024() (its first character cleared), appSprintf(buf, "%s" [0x1019d290], Filename),
            // GConfig->GetString(Section, Key, Value, 1024, buf) (vtable +0x10): the file's value, or "" when the file, section
            // or key is missing. The file by its name as FConfigCacheIni::Find takes it (hppoa.exe, HP1's template: "User.ini" /
            // "System.ini" the process inis, any other name the file in System): UEConfig.ScopeForFile. Tab_OptionsInput's
            // RestoreOriginalMapping reads "DefUser.ini", the shipped file the original's User.ini was copied from (the
            // port's saved keys are the User scope's, never that file's).
            // Original: Core.dll ?execGetIniEntry@UObject@@QAEXAAUFFrame@@QAX@Z [HP3 0x1012aca0]
            // Original: Core.dll ?GetIniEntry@@YAPBGPBG00@Z [HP3 0x10137690]
            pair(0, "GetIniEntry", (interp, frame, args) => GetIniEntry(S(args, 0), S(args, 1), S(args, 2)));
            // Original: Core.dll ?execGetLanguage@UObject@@QAEXAAUFFrame@@QAX@Z [HP3 0x10128090]
            pair(0, "GetLanguage", (interp, frame, args) => UELocalization.Language);
            // execSaveConfig: SaveConfig(this, CPF_Config 0x4000, NULL); execStaticSaveConfig: the same of Class->Defaults
            // (+0x24 -> +0x4ec, after the Defaults.Num() == GetPropertiesSize() assert). UObject::SaveConfig [HP3 Core 0x10147ab0]
            // is HP1's body (each config property's ExportTextItem into GConfig, the topmost config class's subclasses'
            // defaults LoadConfig'd again after the Flush) with a UMapProperty branch (refused by the shared body:
            // UEObjectConfig.RefuseMap): UEObjectConfig.SaveConfig, as SET's SaveConfig already uses (UEHp3Settings.StaticSet).
            // Original: Core.dll ?execSaveConfig@UObject@@QAEXAAUFFrame@@QAX@Z [HP3 0x10120560]
            pair(536, "SaveConfig", (interp, frame, args) =>
            {
                UEObjectConfig.SaveConfig(UEConfig.Global, frame.Context ?? frame.Object, interp);
                return null;
            });
            // Original: Core.dll ?execStaticSaveConfig@UObject@@QAEXAAUFFrame@@QAX@Z [HP3 0x10127ea0]
            pair(0, "StaticSaveConfig", (interp, frame, args) =>
            {
                UELib.Core.UClass cls = (frame.Context ?? frame.Object)?.Class ?? throw new InvalidOperationException("HP3 StaticSaveConfig without a class");
                UEObjectConfig.SaveConfig(UEConfig.Global, interp.ClassDefaultsBag(cls), interp, isInstance: false);
                return null;
            });
            // execGetTotalSceneTime [0x104cafb0] -> the body: 0.0 [0x1065202c] plus every Actions[i]->Duration (MatAction
            // +0x3c), summed on the x87 stack (53-bit precision, FPCW 0x027F) and stored as a float once. A None action
            // is read through in the original (a fault), so it is one here.
            // Original: Engine.dll ?GetTotalSceneTime@ASceneManager@@QAEMXZ [HP3 thunk 0x103010fa, body 0x104caf70]
            pair(0, "GetTotalSceneTime", (interp, frame, args) =>
            {
                double t = 0.0;
                if ((frame.Context ?? frame.Object).GetProp("Actions") is System.Collections.Generic.List<object> actions)
                    foreach (object a in actions)
                        t += UEValue.AsFloat(((UEObject)a ?? throw new InvalidOperationException("GetTotalSceneTime: a None action (the original faults)")).GetProp("Duration"));
                return (float)t;
            });
        }

        public static string GetIniEntry(string section, string key, string filename)
        {
            UEConfig config = UEConfig.Global ?? throw new InvalidOperationException("HP3 GetIniEntry without the process GConfig");
            if (!config.TryGetIni(UEConfig.ScopeForFile(filename), section, key, out string value) || value is null) return "";
            return value.Length > 1023 ? value[..1023] : value;   // appStrncpy(Value, *Pair, 1024)
        }

        // The array emptied; appLoadFileToString(Text, Filename) (its answer not read: a file that does not open leaves Text
        // empty), Text += the empty string at 0x101e0694 (zero-initialised data, no writer in Core); then each piece of
        // Text before a "\r\n" [0x1019d270] is added and the search goes on 2 characters (appStrlen [0x1019d278]) past it:
        // text after the last "\r\n" is not added. The path is relative to the process's directory, System.
        // Original: Core.dll ?LoadStringArray@@YAXAAV?$TArray@VFString@@@@PBG@Z [HP3 0x1013a100]
        public static System.Collections.Generic.List<object> LoadStringArray(string filename)
        {
            var list = new System.Collections.Generic.List<object>();
            string dir = UELocalization.SystemDir ?? throw new InvalidOperationException("HP3 LoadStringArray: no System directory (UELocalization.SystemDir)");
            string path = UEInstallPath.File(System.IO.Path.Combine(dir, filename.Replace('\\', System.IO.Path.DirectorySeparatorChar)));
            string text = path is null ? "" : UELocalization.LoadFileToString(path);
            int nul = text.IndexOf('\0');   // FString is NUL-terminated: appStrstr stops at the first NUL
            if (nul >= 0) text = text.Substring(0, nul);
            int p = 0, q;
            while ((q = text.IndexOf("\r\n", p, StringComparison.Ordinal)) >= 0) { list.Add(text.Substring(p, q - p)); p = q + 2; }
            return list;
        }
    }
}
