// HP3 (D-93, stage 5 audio): Engine->Audio of the HP3 game — the HP3 ALAudio device (UEALAudio.Hp3.cs) over the running
// level. Core owns it: UEngine::InitAudio's device from the System ini, the game reads the device reads (IHp3World over the
// level's objects), USound -> UEALAudio.Sound, and the engine calls that reach it (UGameEngine::Init's SetViewport, Draw's
// Update, ULevel::DestroyActor's NoteDestroy, execClientHearSound, UAnimNotify_Sound::Notify, the music execs,
// UGUIController::PlayInterfaceSound, Exec ENABLESOUND / DISABLESOUND). The frontend executes the device's OpenAL calls.
// The device's ids are UEObject.ObjectId (0 is None).
using System;
using System.Collections.Generic;
using System.IO;

namespace HP1.UEScript
{
    public sealed class UEHp3Audio : UEALAudio.IHp3World
    {
        public readonly UEALAudio Device;
        readonly UEHp3Level _lvl;
        readonly UEObject _viewport;               // the UViewport (Device +0x30 when set)
        public Func<double> ViewportTime = () => 0; // Viewport +0x13c (UViewport::CurrentTime, set by Draw)
        readonly Dictionary<int, UEObject> _actors = new();
        readonly Dictionary<string, UEALAudio.Sound> _sounds = new(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, (string Package, int Export)> _where = new(StringComparer.OrdinalIgnoreCase);

        UEHp3Audio(UEALAudio device, UEHp3Level lvl, UEObject viewport)
        {
            Device = device; _lvl = lvl; _viewport = viewport;
            device.Hp3World = this;
            device.StreamFileOpens = UEMusicCatalog.Shared.OggFileExists;
            device.Hp3StreamInfo = StreamInfo;
        }

        // Original: Engine.dll ?InitAudio@UEngine@@QAEXXZ (UGameEngine::Init [HP3 0x1041c1c8 region]: after the viewport,
        // before SpawnPlayActor) with ini:Engine.Engine.AudioDevice = ALAudio.ALAudioSubsystem; no -nosound. Another device
        // class is refused. Null: Channels 0 (Init fails, Engine->Audio stays NULL).
        public static UEHp3Audio Init(UEHp3Level lvl, UEObject viewport, string root, Func<string, string, string> systemIni)
        {
            string cls = systemIni("Engine.Engine", "AudioDevice");
            if (!string.Equals(cls, "ALAudio.ALAudioSubsystem", StringComparison.OrdinalIgnoreCase))
                throw new NotSupportedException($"HP3 InitAudio: AudioDevice={cls ?? "(absent)"} (only ALAudio.ALAudioSubsystem is ported)");
            UEMusicCatalog.Shared.SetSource(root);
            UEHp3Sound.WarmHeaders(root);
            var d = UEALAudio.FromConfigHp3(k => systemIni("ALAudio.ALAudioSubsystem", k));
            return d is null ? null : new UEHp3Audio(d, lvl, viewport);
        }

        // A level travel: Engine->Audio goes on (UGameEngine::Init made it once); this view of it reads the new level. The sounds
        // registered stay registered (the device keeps their buffers).
        public static UEHp3Audio Carry(UEHp3Audio old, UEHp3Level lvl)
        {
            var a = new UEHp3Audio(old.Device, lvl, old._viewport) { _drainedClock = old._drainedClock };
            foreach (var kv in old._sounds)
            {
                a._sounds[kv.Key] = kv.Value;
                if (kv.Value.Hp3Lip is { } lip) { lip.ActorOf = a.LipActor; lip.LevelLeft(); }   // else a line heard before the travel moves no mouth after it
            }
            foreach (var kv in old._where) a._where[kv.Key] = kv.Value;
            return a;
        }

        UEObject Pc => _viewport.GetProp("Actor") as UEObject;   // Viewport->Actor (+0x34)
        public void Known(UEObject a) { if (a is not null) _actors[a.ObjectId] = a; }
        UEObject Obj(int id)
        {
            if (id == 0) return null;
            if (_actors.TryGetValue(id, out UEObject a)) return a;
            foreach (UEObject x in _lvl.Actors) if (x is not null) _actors[x.ObjectId] = x;
            return _actors.GetValueOrDefault(id);
        }
        (UEObject, UEInterpreter) LipActor(int id) => (Obj(id), _lvl.Interp);
        static int Id(object o) => (o as UEObject)?.ObjectId ?? 0;
        static object A(UEObject a, string n) => a.GetProp(UEObject.PropKey(a.Class, "Actor", n));   // AActor's slot

        // ── IHp3World ─────────────────────────────────────────────────────────────────────────────────────────────────────
        public UEALAudio.Hp3Actor Actor(int id)
        {
            UEObject a = Obj(id);   // already the table's entry for id (ObjectId is readonly): no Known() write
            if (a is null) return null;
            var shadow = UEObject.ShadowMap(a.Class);   // A's key lookup, made once for the ten reads below
            string K(string n) => UEObject.ShadowKey(shadow, "Actor", n);
            object A(UEObject a, string n) => a.GetProp(K(n));
            // NOT ORIGINAL, allocation only: one record per actor id, written anew by every call (the device reads the fields at
            // once and keeps no record; the original reads the actor's own memory at each use)
            if (!_views.TryGetValue(id, out UEALAudio.Hp3Actor v)) _views[id] = v = new UEALAudio.Hp3Actor();
            v.Owner = Id(A(a, "Owner"));
            v.Level = Id(A(a, "Level"));
            v.XLevel = 1;   // every actor of the level: XLevel this level
            v.Location = a.GetV(K("Location"));
            v.Velocity = a.GetV(K("Velocity"));
            v.AmbientSound = SoundOf(A(a, "AmbientSound"));
            v.SoundRadius = a.GetF(K("SoundRadius"));
            v.SoundPitch = UEValue.AsByte(A(a, "SoundPitch"));
            v.SoundOcclusion = UEValue.AsByte(A(a, "SoundOcclusion"));
            v.B2f = UEValue.AsByte(A(a, "LightType"));
            v.F34 = a.GetF(K("LightBrightness"));   // +0x2f, +0x34
            return v;
        }
        readonly Dictionary<int, UEALAudio.Hp3Actor> _views = new();
        public bool AmbientSound(int id, out UEALAudio.Sound sound)
        {
            UEObject a = Obj(id);   // already the table's entry for id: no Known() write
            if (a is null) { sound = null; return false; }
            sound = SoundOf(a.GetProp(UEObject.ShadowKey(UEObject.ShadowMap(a.Class), "Actor", "AmbientSound")));   // as Actor reads it
            return true;
        }
        public int ViewActor => Id(Pc);
        public uint ShowFlags => (uint)Convert.ToInt64(Pc?.GetProp("ShowFlags") ?? 0);
        public int ViewPawn => Id(Pc?.GetProp("ViewTarget"));                          // PlayerController +0x5d8
        public double Time => ViewportTime();
        public int GetViewTarget() => Id(((UEHp3PlayerControllerActor)_lvl.Views.Octree(Pc)).GetViewTarget(_lvl.World)?.Obj);
        public IReadOnlyList<int> LevelActors(int xlevel)
        {
            // NOT ORIGINAL, allocation only: the list of the call before is written anew (the device reads it inside the call
            // that asked for it: SetViewport, Update)
            _ids.Clear();
            var actors = _lvl.Actors;
            for (int i = 0; i < actors.Count; i++) _ids.Add(Id(actors[i]));
            return _ids;
        }
        readonly List<int> _ids = new();
        public int FirstDynamicActor(int xlevel) => _lvl.FirstDynamicActor;
        public bool IsAudibleAt(int xlevel, UEVector sound, UEVector listener, int actor, byte occlusion)
            => UEHp3Hearing.IsAudibleAt(_lvl.World, sound, listener, actor == 0 ? null : _lvl.Views.Octree(Obj(actor)), occlusion);
        public double CalculateRadiusMultiplier(int xlevel, int zone, int listenerZone) => UEHp3Hearing.CalculateRadiusMultiplier(_lvl.World, zone, listenerZone);
        public byte ZoneNumber(int xlevel, int levelInfo, UEVector loc) => _lvl.World.PointRegionZoneNumber(loc);

        // Original: Engine.dll ?GetAmbientVolume@AActor@@UAEMM@Z [HP3 0x103da2b0] (AActor vtable +0x10c; no class overrides it)
        // bFullVolume (+0x2cc bit 0): SoundVolume (+0x2c8) * (1/255.0f); else SoundVolume * Amb * (1/255.0f); st0.
        public double GetSoundVolume(int actor, float amb)
        {
            UEObject a = Obj(actor);
            double v = UEValue.AsByte(A(a, "SoundVolume"));
            return UEValue.ToBool(A(a, "bFullVolume")) ? v * (double)Inv255 : v * amb * (double)Inv255;
        }
        const float Inv255 = 0.003921569f;   // [0x106521b8]

        // ── USound -> device sound ────────────────────────────────────────────────────────────────────────────────────────
        // A package Sound (a USound export: FileType BIK or WAV, Serialize sets +0x64 = 0): RegisterSound's buffer branch
        // [HP3 0x100077e0]: BIK (FBinkModInfo::GetInfo) or WAV (ReadWaveInfo), else "unsupported format" (+0x60 = 0); the
        // buffer's handle flags 2 when the WAV has sample loops. Length (the OpenAL model's play length): the data's period
        // (USound::Decompress stores GetPeriod into +0x5c: UEHp3Sound.GetDuration). Hp3Lip: Serialize's FLipGenLipSync (+0x6c),
        // one per USound (every source of the sound drives the same object).
        // A map's own Sound (a UEMapRef): its full path, the map file, the export index (the boot's reader).
        public Func<UEMapRef, (string Path, string Package)> MapSound;
        public UEALAudio.Sound SoundOf(object r)
        {
            if (r is null) return null;
            string path, package = null; int export = 0;
            if (r is UEMapRef m) { (path, package) = (MapSound ?? throw new InvalidOperationException("HP3 audio: no map sound resolver"))(m); if (package is not null) export = m.Index; }
            // a package object by its path: a Sound'...' literal of the bytecode (the script package's object), or a reference of
            // any declared class (an Object-typed value); the path must name a single Sound export (UEHp3Sound: else it throws)
            else if (r is UEResourceRef { ObjectPath: { } p }) path = p;
            else if (r is UELib.Core.UObject u) path = HP1.UEScript.Render.ShippedLayout.FullPath(u);
            else throw new NotSupportedException($"HP3 audio: {r} ({r.GetType().Name}) is not a package Sound");
            if (_sounds.TryGetValue(path, out var s)) return s;
            var (type, loops, lip) = UEHp3Sound.RegisterInfo(path, package, export);
            _where[path] = (package, export);
            s = Device.NewSound(path, 0);
            s.Flags = 0;
            s.RegisterFails = type is not ("BIK" or "WAV");
            s.HandleFlags = loops ? 2u : 0u;
            if (lip is { } g) s.Hp3Lip = new UEHp3LipGen(path, g.F1c, g.Fps, g.First, g.Last, g.Weights, LipActor);
            if (!s.RegisterFails) s.Length = package is null ? UEHp3Sound.GetDuration(path) : UEHp3Sound.GetDuration(path, package, export);
            return _sounds[path] = s;
        }

        // The tick's hand-off to the frontend (as HP2's DrainALCommands): the OpenAL calls made since the last drain and the
        // span (s) the device clock advanced before them.
        long _drainedClock;
        public (UEALAudio.Command[] Calls, double Dt) Drain()
        {
            var calls = Device.Commands.ToArray();
            Device.Commands.Clear();
            double dt = (Device.Clock - _drainedClock) * (1.0 / 4294967296.0);
            _drainedClock = Device.Clock;
            return (calls, dt);
        }

        // The data of a device sound the frontend mixes (a Command's Sound path): read only.
        public UEPcm Pcm(string path) => PcmDecoder(path)?.Whole();
        // ... in two parts (UEHp3Sound.PcmDecoder): what Core holds is read now, on Core's side; the returned decode reads nothing
        // of Core's and may run on another thread. Null: no such sound.
        public UEHp3Sound.PcmDecode PcmDecoder(string path) => _movieWav.TryGetValue(path, out byte[] wav)
                ? new UEHp3Sound.PcmDecode { FileType = "WAV", Whole = () => UESoundPcm.Decode(wav, "WAV", "HP3 movie sound " + path) }
            : _where.TryGetValue(path, out var w) ? UEHp3Sound.PcmDecoder(path, w.Package, w.Export) : null;

        // ... of a Sound of the level's reach list, by its place (no device sound yet: registering is the play's)
        public UEHp3Sound.PcmDecode PcmDecoderAt(string path, string package, int export) => UEHp3Sound.PcmDecoder(path, package, export);

        // A movie's soundtrack (FBinkMovie's constructor, UEHp3Movie): a new USound of the transient package, NAME_None, FileType
        // "WAV", the GetWavSoundTrack bytes; one per constructed movie. Registered as RegisterSound's WAV branch takes it
        // [HP3 ALAudio 0x100077e0, the format at ALAudio.dll.c:7918..7923]: 8 bits -> AL_FORMAT_MONO8 / STEREO8 (0x1100 / 0x1102:
        // unsigned bytes, EAG_800.bik only), else MONO16 / STEREO16; the PCM the frontend mixes is UESoundPcm's (8-bit as
        // (b - 128) << 8, OpenAL's widening). Length: USound::GetDuration = FSoundData::GetPeriod of the WAV.
        readonly Dictionary<string, byte[]> _movieWav = new(StringComparer.OrdinalIgnoreCase);
        int _movieSounds;
        public UEALAudio.Sound MovieSound(string movie, byte[] wav)
        {
            if (BitConverter.ToUInt16(wav, 34) is not (8 or 16) || BitConverter.ToUInt16(wav, 22) is not (1 or 2))
                throw new NotSupportedException($"HP3 movie sound {movie}: a {BitConverter.ToUInt16(wav, 34)}-bit {BitConverter.ToUInt16(wav, 22)}-channel track (RegisterSound's other buffer formats are not ported)");
            string path = $"Transient.MovieSound{_movieSounds++}";   // the label of the transient USound (its name is NAME_None)
            _movieWav[path] = wav;
            var s = Device.NewSound(path, 0);
            s.Flags = 0;
            s.RegisterFails = false;
            s.HandleFlags = 0;
            s.Length = UEHp3Sound.GetPeriod("WAV", wav, wav.Length, "HP3 movie sound " + movie);
            return _sounds[path] = s;
        }

        // RegisterSound's OGG branch [HP3 0x10007960..]: ov_info's channels (1 MONO16, 2 STEREO16, else GError) and rate;
        // the PCM size ov_pcm_total x channels x 2: the chunk (0x10000 bytes) the data ends in. A looping stream never ends.
        void StreamInfo(UEALAudio.Sound s, bool loops)
        {
            var ogg = UEMusicCatalog.Shared.OggInfo(s.Path);
            if (ogg.Channels is not (1 or 2)) throw new NotSupportedException($"HP3 RegisterSound {s.Path}: {ogg.Channels} channels (GError 'Invalid sound data')");
            s.Hp3ChunkSeconds = 0x10000 / (2.0 * ogg.Channels * ogg.SampleRate);
            s.Hp3EofChunk = loops ? long.MaxValue : ogg.PcmTotal * ogg.Channels * 2 / 0x10000;
        }

        // ── engine calls ──────────────────────────────────────────────────────────────────────────────────────────────────
        // Original: Engine.dll ?execClientHearSound@APlayerController@@QAEXAAUFFrame@@QAX@Z [HP3 0x104d3800]
        // After the local-player / Audio / Sound tests (the caller's): a bDeleteMe Actor is None [0x104d3961..0x104d3972];
        // flags 0 unless not Attenuate with an Actor: then Audio->GetViewport (+0xb0) — No3D: 0x10; else with a viewport,
        // Actor->IsOwnedBy(Viewport->Actor->GetViewTarget()) [0x104d39ac..0x104d39bf]: 0x10. Radius Parameters.Y, 0 ->
        // GAudioDefaultRadius; PlaySound(Actor, Id, Sound, SoundLocation, Parameters.X * 0.001, radius, Parameters.Z * 0.001,
        // flags, 0, 0) [0x104d3a28].
        public void ClientHearSound(UEObject actor, int id, object sound, UEVector location, UEVector parameters, bool attenuate, bool no3D)
        {
            if (actor is not null && actor.GetZ("bDeleteMe")) actor = null;
            float vol = (float)((double)parameters.x * Milli), pitch = (float)((double)parameters.z * Milli);
            uint flags = 0;
            if (!attenuate && actor is not null)
            {
                if (no3D) flags = 0x10;
                else if (Device.HasViewport && IsOwnedBy(actor, GetViewTarget())) flags = 0x10;
            }
            float radius = parameters.y == 0f ? UEHp3Hearing.GAudioDefaultRadius : parameters.y;
            Known(actor);
            Device.PlaySound3(Id(actor), id, SoundOf(sound), location, vol, radius, pitch, flags, 0f, 0f);
        }
        const float Milli = 0.001f;   // [0x10667aa0]

        // Original: Engine.dll ?IsOwnedBy@AActor@@QBEHPBV1@@Z [HP3 0x1033b5c0] (thunk 0x1030bdf2): this or an Owner up the chain.
        bool IsOwnedBy(UEObject a, int owner)
        {
            for (UEObject x = a; x is not null; x = A(x, "Owner") as UEObject) if (x.ObjectId == owner) return true;
            return false;
        }

        // Original: Engine.dll ?Notify@UAnimNotify_Sound@@UAEXPAVUMeshInstance@@PAVAActor@@@Z [HP3 0x104e9440]
        // Sound (+0x3c) and the actor: PlaySound(actor, 0, Sound, actor Location, Volume (+0x40), Radius (+0x44, an int, fild)
        // or GAudioDefaultRadius when 0, 1.0, 0, 0, 0).
        public void AnimNotifySound(UEObject notify, UEObject actor)
        {
            object snd = notify.GetProp("Sound");
            if (snd is null || actor is null) return;
            int r = notify.GetI("Radius");
            Known(actor);
            Device.PlaySound3(actor.ObjectId, 0, SoundOf(snd), UEValue.AsVector3(A(actor, "Location")), notify.GetF("Volume"),
                r != 0 ? r : UEHp3Hearing.GAudioDefaultRadius, 1f, 0, 0f, 0f);
        }

        // Original: GUI.dll ?PlayInterfaceSound@UGUIController@@QAEXPAVUSound@@@Z [HP3 0x10016e20]
        // PlaySound(None, 0, Sound, (0,0,0), 1.0, 4096.0, 1.0, 0x10, 0, 0).
        public void InterfaceSound(object sound) => Device.PlaySound3(0, 0, SoundOf(sound), default, 1f, 4096f, 1f, 0x10, 0f, 0f);

        // AActor::execStopSound's Audio->StopSound(this, Sound) (UEHp3Level: the native).
        public void StopSound(UEObject actor, object sound) { Known(actor); Device.StopSound3(Id(actor), SoundOf(sound)); }

        // ULevel::DestroyActor [HP3 0x1042fc71..0x1042fc81]: Engine->Audio->NoteDestroy(actor) (vtable +0xac), after the slot is
        // cleared and bDeleteMe set.
        public void NoteDestroy(UEObject a) { Known(a); Device.NoteDestroy3(a.ObjectId); }

        // Original: Engine.dll ?execPlayMusic@AActor@@QAEXAAUFFrame@@QAX@Z [HP3 0x104d5390]
        // (Song, FadeInTime, optional bool (default 1) -> Flags 1, optional bool (default 0) -> Flags 2); PlayMusic(Song,
        // FadeInTime, Flags) (Audio vtable +0x8c): the handle. The device reads Viewport->Actor->Level +0x58c
        // (LevelInfo.MusicVolumeOverride).
        public int PlayMusic(string song, float fade, bool flag1, bool flag2)
        {
            UEObject level = Pc?.GetProp("Level") as UEObject ?? throw new InvalidOperationException("HP3 PlayMusic: Viewport->Actor has no Level");
            return Device.PlayMusic3(song ?? "", fade, (flag1 ? 1 : 0) | (flag2 ? 2 : 0), level.GetF("MusicVolumeOverride"), out _);
        }

        // Original: Engine.dll ?SetViewport@UALAudioSubsystem@@UAEXPAVUViewport@@@Z [HP3 0x10009600] (UGameEngine::Init's two
        // calls [0x1041c1c8 region]: after InitAudio, and after SpawnPlayActor)
        public void SetViewport() => Device.SetViewport3(true);

        // Draw's Audio->Update(&SceneNode) [HP3 0x10418057]: the scene node's ViewOrigin (+0x194) and CameraToWorld (+0x54).
        public void Update(UEVector origin, float[] cameraToWorld) => Device.Update3(origin, cameraToWorld);
    }
}
