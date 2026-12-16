// HP3 (D-93) settings: the SET branch of UObject::StaticExec and GlobalSetProperty for the config objects the Options pages
// set (the client, the audio device, the render device, PlayerInput, UInput), UClient::Exec's BRIGHTNESS / CONTRAST / GAMMA,
// and the session's two copies of each native config object (the live one and the class defaults). Saved through the process
// GConfig (UEConfig.Global) into the port's settings overlay, the same FileStore HP1 and HP2 use (DECISIONS 2026-12-12, D-93
// settings): the install's inis are never written.
using System;
using System.Collections.Generic;
using System.Linq;
using HP1.Core;
using UELib.Core;

namespace HP1.UEScript
{
    public static class UEHp3Settings
    {
        // The run's System ini (UEHp3Boot.Load sets it): the file whose value a held key has until something writes it.
        public static string Ini;

        // The original keeps two copies of a native config class's values: the live object (the client UGameEngine made, the
        // audio device, GRenDev) and the class defaults (Class->Defaults, what GET exports and SET's SaveConfig writes). Both are
        // loaded from the ini when the class loads; then SET writes both, BRIGHTNESS / CONTRAST / GAMMA (UClient::Exec) and
        // UClient::PostEditChange only the live client, and each SaveConfig writes every config property of the object it is
        // called on. So a key holds the file's value in both copies until a SaveConfig changes the file: then the copy that
        // was not written keeps the old value (recorded here first). Keyed by (section, key), the section the class's.
        static readonly Dictionary<(string, string), string> live = new(new KeyCmp()), defaults = new(new KeyCmp());
        sealed class KeyCmp : IEqualityComparer<(string, string)>
        {
            public bool Equals((string, string) a, (string, string) b) => string.Equals(a.Item1, b.Item1, StringComparison.OrdinalIgnoreCase) && string.Equals(a.Item2, b.Item2, StringComparison.OrdinalIgnoreCase);
            public int GetHashCode((string, string) k) => StringComparer.OrdinalIgnoreCase.GetHashCode(k.Item1) ^ StringComparer.OrdinalIgnoreCase.GetHashCode(k.Item2);
        }
        public static string Live(string section, string key) => live.TryGetValue((section, key), out string v) ? v : null;
        public static string Default(string section, string key) => defaults.TryGetValue((section, key), out string v) ? v : null;
        static string File(string section, string key) => UEHp3Boot.FileKey(Ini ?? throw new InvalidOperationException("HP3 settings before the boot set the ini"), section, key);

        // UObject::SaveConfig(CPF_Config) of the live object or the defaults: every config property of the class to the file.
        // A property neither copy changed this session holds the file's value: rewriting it changes nothing, so only the
        // recorded ones are written. Before the file changes, the other copy records the value it still holds.
        static void SaveConfig(bool ofLive, string section)
        {
            var src = ofLive ? live : defaults;
            foreach (var kv in src.Where(e => string.Equals(e.Key.Item1, section, StringComparison.OrdinalIgnoreCase)).ToList())
            {
                string old = File(kv.Key.Item1, kv.Key.Item2);
                live.TryAdd(kv.Key, old);
                defaults.TryAdd(kv.Key, old);
                UEConfig.Global.Set(UEConfig.ScopeSystem, kv.Key.Item1, kv.Key.Item2, kv.Value);
            }
        }

        // The property's ImportText into the object's current value, exported again (the text SaveConfig writes): null when
        // ImportText refuses the text (the value stays). Kinds as UEHp3ActorNatives' tables: 'i' UIntProperty::ImportText
        // [HP3 Core 0x1014bfc0] (a leading '-' or digit: appAtoi; else refused) / ExportTextItem "%i"; 'b' UBoolProperty::ImportText
        // [HP3 Core 0x1014e630] ("1" / "True" set, "0" / "False" clear, else unchanged) / "True" "False"; 'f' UFloatProperty
        // [HP3 Core 0x1014c5e0] appAtof / "%f" [0x1014c530]; 'e' UByteProperty with Enum [HP3 Core 0x1014fd80] (the name; the
        // numeric fallback is refused loudly).
        internal static string Import(char kind, string text, string what)
        {
            string t = text ?? "";
            switch (kind)
            {
                case 'i': return t.Length > 0 && (t[0] == '-' || char.IsAsciiDigit(t[0])) ? UEHp3ActorNatives.AppAtoi(t).ToString(System.Globalization.CultureInfo.InvariantCulture) : null;
                case 'b':
                    {
                        string w = t.Trim();
                        return w == "1" || w.Equals("True", StringComparison.OrdinalIgnoreCase) ? "True"
                            : w == "0" || w.Equals("False", StringComparison.OrdinalIgnoreCase) ? "False" : null;
                    }
                case 'f': return Export((float)UEHp3ActorNatives.AppAtof(t));
                case 'e':
                    {
                        int idx = Array.FindIndex(UEHp3ActorNatives.TextureDetailNames, n => string.Equals(n, t.Trim(), StringComparison.OrdinalIgnoreCase));
                        if (idx < 0) throw new NotSupportedException($"HP3 SET {what} {t}: names no ETextureDetail entry (ImportText's numeric path not ported)");
                        return UEHp3ActorNatives.TextureDetailNames[idx];
                    }
                default: throw new NotSupportedException($"HP3 SET {what}: the {kind} property's ImportText is not ported");
            }
        }
        static string Export(float f) => ((double)f).ToString("F6", System.Globalization.CultureInfo.InvariantCulture);
        static float Float(string text) => (float)UEHp3ActorNatives.AppAtof(text);

        const string Client = "WinDrv.WindowsClient";
        const string UnrecognizedClass = "Unrecognized class ", UnrecognizedProperty = "Unrecognized property ";

        // Original: Core.dll ?StaticExec@UObject@@SAHPBGAAVFOutputDevice@@@Z [HP3 0x10148bb0], the SET branch [0x10148d84..0x10148e62]:
        // ParseToken(0x100, escape) of the class -> StaticFindObject(UClass, ANY_PACKAGE) (ResolveName: "ini:Sec.Key" -> GConfig
        // GetString(Sec, Key, System)); ParseToken of the property -> FindField; spaces skipped, the rest is the value ->
        // GlobalSetProperty(value, Class, Property, Property->Offset, 1). A missing class or property is Logged to the output
        // ("Unrecognized class %s" 0x101a0504 / "Unrecognized property %s" 0x101a04d0); the line is taken either way.
        internal static string StaticSet(string cmd, UEInterpreter interp, UEHp3Level level)
        {
            UEConsoleCommand.ParseCommand(cmd, "SET", out string tail);
            int pos = 0;
            string clsTok = UEExecChain.ParseToken(tail, ref pos, 0x100, useEscape: true);
            string cls = clsTok;
            if (cls.StartsWith("ini:", StringComparison.OrdinalIgnoreCase))
            {
                int dot = cls.LastIndexOf('.');
                cls = dot > 4 ? File(cls[4..dot], cls[(dot + 1)..]) : null;
            }
            if (string.IsNullOrEmpty(cls)) return UnrecognizedClass + clsTok;
            string propTok = UEExecChain.ParseToken(tail, ref pos, 0x100, useEscape: true);
            while (pos < tail.Length && tail[pos] == ' ') pos++;
            string value = tail[pos..];
            bool client = string.Equals(cls, Client, StringComparison.OrdinalIgnoreCase);
            if (client || UEHp3ActorNatives.HeldConfigClasses.ContainsKey(cls))
            {
                var props = client ? UEHp3ActorNatives.WindowsClientProps : UEHp3ActorNatives.HeldConfigClasses[cls];
                int k = Array.FindIndex(props, p => string.Equals(p.Name, propTok, StringComparison.OrdinalIgnoreCase));
                if (k < 0 || propTok.Length == 0) return UnrecognizedProperty + propTok;
                NativeSet(client ? Client : cls, props[k].Name, props[k].Kind, value, level);
                return "";
            }
            // UInput (Engine.Input): one UStrProperty per key, named as the key (UInput::StaticConstructor), User config
            if (string.Equals(cls, "Input", StringComparison.OrdinalIgnoreCase) || string.Equals(cls, "Engine.Input", StringComparison.OrdinalIgnoreCase))
            {
                if (propTok.Length == 0 || UEConsoleCommand.FindKeyName(propTok) < 0) return UnrecognizedProperty + propTok;
                // GlobalSetProperty: the live UInput (the viewport's) ImportText + UObject::PostEditChange, then the defaults and
                // SaveConfig into [Engine.Input] of the user ini (the other bindings hold the file's values in both copies)
                UEInput input = level.Input ?? throw new NotSupportedException($"HP3 ConsoleCommand(\"{cmd}\"): the level has no UInput");
                input.KeepPadDefaults(UEConfig.Global, propTok);   // improvement D-75 (not original): pad defaults become bindings first
                input.SetBinding(propTok, value);
                UEConfig.Global.Set(UEConfig.ScopeUser, "Engine.Input", propTok, value);
                return "";
            }
            if (UEObjectConfig.FindClassAnyPackage(cls) is not { } scriptClass) return UnrecognizedClass + clsTok;
            var reg = UEClassRegistry.Shared;
            // GObjObjects' objects of the class: the shipped Options page sets PlayerInput, whose objects are the PlayerInput each
            // PlayerController makes (InitInputSystem); the default bindings NumPad0/1/3/5 (defuser.ini) set PlayerController's
            // bZeroRoll and Rotation: the level's actors of the class (the Entry level's Cameras, PlayerControllers too, are not
            // enumerated: the Entry level never ticks or draws). Another class is not enumerated: loud
            bool actor = reg.IsChildOfClass(scriptClass, reg.Find("Engine", "Actor"));
            if (!actor && !reg.IsChildOfClass(scriptClass, reg.Find("Engine", "PlayerInput")))
                throw new NotSupportedException($"HP3 ConsoleCommand(\"{cmd}\"): SET of {scriptClass.Name}: its live objects are not enumerated (only actors' and PlayerInput's)");
            var liveObjects = actor ? level.Actors.Where(a => a is not null && reg.IsChildOfClass(a.Class, scriptClass)).ToList()
                : level.Actors.Where(a => a is not null && UEHp3View.IsA(a, "PlayerController"))
                    .Select(a => a.GetProp("PlayerInput") as UEObject).Where(o => o is not null).ToList();
            // UObject::PostEditChange [HP3 Core 0x101445f0]: vtable +0x20 (Modify) only, no PlayerInput override
            return UEConsoleCommand.ExecSet(cmd, interp, liveObjects, actor ? ActorPostEditChange : _ => { },
                d => UEObjectConfig.SaveConfig(UEConfig.Global, d, interp, isInstance: false), nonActorLive: !actor);
        }

        // Original: Engine.dll ?PostEditChange@AActor@@UAEXXZ [HP3 0x103e5d20] (thunk 0x1030443f): UObject::PostEditChange
        // (Modify: nothing in the game), every NULL entry of Attached (+0x1dc) removed (FArray::Remove(i, 1), i re-checked),
        // bLightChanged (+0x70 |= 0x40) only under GIsEditor, then ClearRenderData [HP3 0x103e54a0].
        internal static void ActorPostEditChange(UEObject a)
        {
            if (a.GetProp("Attached") is System.Collections.IList att)
                for (int i = 0; i < att.Count; i++)
                    if (att[i] is null) att.RemoveAt(i--);
            Render.UE2RenderRevision.Clear(a);
        }

        // Original: Core.dll ?GlobalSetProperty@UObject@@SAXPBGPAVUClass@@PAVUProperty@@HH@Z [HP3 0x10147ec0]: every GObjObjects
        // object IsA the class: ImportText(Value, obj + Offset, 1) (vtable +0xa0) and PostEditChange (+0x44); then ImportText into
        // Class->Defaults (+0x4ec) and SaveConfig(Defaults, CPF_Config 0x4000, NULL) [0x10147fcd].
        static void NativeSet(string section, string prop, char kind, string value, UEHp3Level level)
        {
            string what = $"{section} {prop}";
            if (section == Client)
            {
                // the client (UGameEngine's): UWindowsClient::PostEditChange [HP3 WinDrv 0x11101810] -> UClient::PostEditChange
                if (Import(kind, value, what) is { } v) live[(section, prop)] = v;
                ClientPostEditChange();
            }
            else if (section.StartsWith("ALAudio.", StringComparison.OrdinalIgnoreCase))
            {
                if (level.Audio?.Device is { } d)   // Engine->Audio (no device: no object in GObjObjects)
                {
                    string cur = prop switch
                    {
                        "MusicVolume" => Export(d.MusicVolume),
                        "SoundVolume" => Export(d.SoundVolume),
                        "AmbientVolume" => Export(d.AmbientVolume),
                        "DopplerFactor" => Export(d.DopplerFactor),
                        "ReverseStereo" => d.ReverseStereo ? "True" : "False",
                        _ => throw new NotSupportedException($"HP3 SET {what}: the live ALAudio device's {prop} is not modelled"),
                    };
                    string v = Import(kind, value, what) ?? cur;
                    switch (prop)
                    {
                        case "MusicVolume": d.MusicVolume = Float(v); break;
                        case "SoundVolume": d.SoundVolume = Float(v); break;
                        case "AmbientVolume": d.AmbientVolume = Float(v); break;
                        case "DopplerFactor": d.DopplerFactor = Float(v); break;
                        default: d.ReverseStereo = v == "True"; break;
                    }
                    d.PostEditChange3();
                    // the device is the live copy (UEHp3Boot.IniKey answers the port's readers from it)
                    live[(section, "MusicVolume")] = Export(d.MusicVolume); live[(section, "SoundVolume")] = Export(d.SoundVolume);
                    live[(section, "AmbientVolume")] = Export(d.AmbientVolume); live[(section, "DopplerFactor")] = Export(d.DopplerFactor);
                    live[(section, "ReverseStereo")] = d.ReverseStereo ? "True" : "False";
                }
            }
            else if (Import(kind, value, what) is { } v)
                live[(section, prop)] = v;   // GRenDev (D3DDrv): UObject::PostEditChange (Modify) only, no D3D override
            if (Import(kind, value, what) is { } dv) defaults[(section, prop)] = dv;
            else defaults.TryAdd((section, prop), File(section, prop));
            SaveConfig(false, section);
        }

        // Original: Engine.dll ?PostEditChange@UClient@@UAEXXZ [HP3 thunk 0x10304304, body 0x103f0a90]: UObject::PostEditChange;
        // Brightness (+0x7c) clamped to [0, 1], Contrast (+0x80) to [0, 2], Gamma (+0x84) to [0.5, 2.5]; Engine->UpdateGamma
        // (vtable +0x78: the device gamma ramp, DeviceGammaRamp from the live values); every UTexture's +0x80 |= 0x80
        // (re-upload, the device's caches: none in Core); SaveConfig(CPF_Config) of the client.
        static void ClientPostEditChange()
        {
            foreach (var (key, lo, hi) in new[] { ("Brightness", 0f, 1f), ("Contrast", 0f, 2f), ("Gamma", 0.5f, 2.5f) })
            {
                string cur = Live(Client, key) ?? File(Client, key);
                float f = Float(cur), c = f >= lo ? (f >= hi ? hi : f) : lo;
                if (c != f) live[(Client, key)] = Export(c);
            }
            SaveConfig(true, Client);
            UEHp3Projectors.Current?.SyncClient();   // the projector gate reads the live client's Projectors (+0x5c)
        }

        // UWindowsViewport::ResizeViewport's tail with bSaveSize [HP3 WinDrv FUN_11106f60]: a non-zero applied size goes to the live
        // client's WindowedViewportX / Y (+0x6c / +0x70) or FullscreenViewportX / Y (+0x74 / +0x78), then the client's
        // SaveConfig(CPF_Config) (UEHp3Map.ResizeViewport).
        internal static void ClientViewportResized(bool fullscreen, int x, int y)
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            if (x != 0 && y != 0)
            {
                live[(Client, fullscreen ? "FullscreenViewportX" : "WindowedViewportX")] = x.ToString(inv);
                live[(Client, fullscreen ? "FullscreenViewportY" : "WindowedViewportY")] = y.ToString(inv);
            }
            SaveConfig(true, Client);
        }

        // A native write into a live config object's field, no SaveConfig (D3D SetRes's Use16bit, UEHp3Map.D3DSetRes).
        internal static void SetLive(string section, string key, string value) => live[(section, key)] = value;

        // The device gamma ramp of the live client: UD3DRenderDevice::UpdateGamma's (UE2DeviceGamma.Ramp) of Brightness, Contrast
        // and Gamma, null when it is the identity (i * 257). Every writer of the three values calls Engine->UpdateGamma right
        // after (UClient::PostEditChange, UClient::Exec), and SetRes calls the device's at every mode set (startup included)
        // [HP3 D3DDrv 0x1001703d], so the ramp the device holds is always this function of the live values.
        static (string, string, string) gammaKey;
        static ushort[] gammaRamp;
        public static ushort[] DeviceGammaRamp()
        {
            string b = Live(Client, "Brightness") ?? File(Client, "Brightness"), c = Live(Client, "Contrast") ?? File(Client, "Contrast"),
                g = Live(Client, "Gamma") ?? File(Client, "Gamma");
            if (gammaKey != (b, c, g))
            {
                var r = HP1.UEScript.Render.UE2DeviceGamma.Ramp(Float(b), Float(c), Float(g));
                gammaRamp = HP1.UEScript.Render.UE2DeviceGamma.IsIdentity(r) ? null : r;
                gammaKey = (b, c, g);
            }
            return gammaRamp;
        }

        // Original: Engine.dll ?Exec@UClient@@UAEHPBGAAVFOutputDevice@@@Z [HP3 0x103f02f0] (UWindowsClient::Exec [HP3 WinDrv
        // 0x11101750] first): BRIGHTNESS / CONTRAST / GAMMA. "+": below 0.9 (Gamma: 2.4) +0.1, else 0 (Gamma: 0.5); empty: 0.5
        // (Gamma 1.7); else appAtof clamped (Brightness [0, 1] inline, Contrast Clamp(0, 2), Gamma Clamp(0.5, 2.5)
        // [0x10345050]). Then Engine->UpdateGamma (vtable +0x78: DeviceGammaRamp from the live values), SaveConfig of the
        // client, and with Viewports(0)->Actor its ClientMessage(Printf("Brightness %i" / "Contrast %i", ftol(v * 10)) /
        // Printf("Gamma %1.1f", v), NAME_None). Taken: 1, nothing logged.
        internal static bool ClientExec(string cmd, UEInterpreter interp, UEObject viewportActor)
        {
            foreach (var (word, key, plusBelow, plusElse, empty, lo, hi, fmt) in new[]
            {
                ("BRIGHTNESS", "Brightness", 0.9f, 0f, 0.5f, 0f, 1f, "Brightness"),
                ("CONTRAST", "Contrast", 0.9f, 0f, 0.5f, 0f, 2f, "Contrast"),
                ("GAMMA", "Gamma", 2.4f, 0.5f, 1.7f, 0.5f, 2.5f, "Gamma"),
            })
            {
                if (!UEConsoleCommand.ParseCommand(cmd, word, out string arg)) continue;
                float cur = Float(Live(Client, key) ?? File(Client, key)), v;
                if (arg.Length > 0 && arg[0] == '+') v = cur < plusBelow ? (float)((double)cur + 0.1f) : plusElse;
                else if (arg.Length == 0) v = empty;
                else { float a = Float(arg); v = a < lo ? lo : a < hi ? a : hi; }
                live[(Client, key)] = Export(v);
                SaveConfig(true, Client);
                if (viewportActor is not null)
                {
                    string msg = word == "GAMMA" ? "Gamma " + ((double)v).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)
                        : $"{fmt} {(int)((double)v * 10.0)}";
                    UELifecycle.CallEventArgs(interp, viewportActor, "ClientMessage", new object[] { msg, new UEName("None") });
                }
                return true;
            }
            return false;
        }
    }
}
