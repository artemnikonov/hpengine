// HP3 AUDIO DEVICE — the HP3 UALAudioSubsystem (HP3 ALAudio.dll, the UE2 ALAudio with KnowWonder changes): the source
// table and every script-visible decision. One class with HP2's (UEALAudio): the shared parts are the Sound/Source records,
// the OpenAL call log and its source model (Al), the engine Sort; the HP3 bodies are different functions in a different
// DLL (other layout, other priority, no FindLeastImportantSound), so they are their own methods here. Core owns the table;
// the frontend only executes the logged OpenAL calls (CLAUDE.md §2).
//
// x87 at 53 bits (HP3 FPCW 0x027F): a register value is a double; a store to a float rounds.
// Device layout (HP3): +0x30 Viewport, +0x38 double the viewport time of the last Update, +0x40 double the HW-update stamp,
// +0x48 listener location, +0x54 gameplay flag, +0x68..+0x70 the listener's FPointRegion (+0x70 ZoneNumber), +0x74 the
// static ambient actors (SetViewport), +0x80/+0x84 Sources (0x58 bytes), +0x8c buffers (0x14), +0x98 streams (0x44),
// config +0xb4 DopplerFactor, +0xb8 MusicVolume, +0xbc AmbientVolume, +0xc0 SoundVolume, +0xc4 TimeBetweenHWUpdates,
// +0xc8 RollOff, +0xcc Channels, +0xd4 ReverseStereo, +0xd8 UsePrecache, +0xdc UseEAX, +0xec DisablePitch, +0xf4 sound on.
// Source (0x58): +0 Sound, +4 AL source, +8 Actor, +0xc Location, +0x18 Priority, +0x1c Radius, +0x20/+0x24/+0x28 radii,
// +0x2c double time stamp, +0x34 raw volume, +0x38 volume, +0x3c FadeTime, +0x40 FadeElapsed, +0x44 FadeState, +0x48 Flags,
// +0x4c Id, +0x50 started, +0x54 paused.
// Judge: tools/hp3/alaudio_judge.py (the real HP3 ALAudio.dll bodies under unicorn).
// The lip-sync object of a sound (USound +0x6c, UEHp3LipGen): start / stop / tick / pause at the original's call sites,
// with appSeconds (Hp3Seconds). Not ported (loud): EAX (DAT_10018314 present).
// The stream refill is modelled with the decoder never late (FFileStream's thread reads a requested chunk at once): the
// queue counts, the chunk that meets the end of the data, DestroyStream — so a song played without Flags & 1 ends.
// Frontend's (no script-visible effect): the decoded data itself, the TimeBetweenHWUpdates alcProcessContext /
// alcSuspendContext pair, buffer/stream resource bookkeeping.
using System;
using System.Collections.Generic;
using HP1.UEScript.Render;

namespace HP1.UEScript
{
    public sealed partial class UEALAudio
    {
        // The actor fields the HP3 device reads (HP3 AActor: +0x48 Owner, +0x94 AmbientSound, +0x9c Level, +0xa0 XLevel,
        // +0x150 Location, +0x168 Velocity, +0x2c4 SoundRadius, +0x2c9 SoundPitch, +0x2ca SoundOcclusion, +0x2f a byte and
        // +0x34 a float the ambient volume reads).
        public sealed class Hp3Actor
        {
            public int Owner, Level, XLevel;
            public UEVector Location, Velocity;
            public Sound AmbientSound;
            public float SoundRadius, F34;
            public byte SoundPitch, SoundOcclusion, B2f;
        }

        // What the HP3 device reads of the game. Ids are object indices (UObject+4; 0 is None).
        public interface IHp3World
        {
            Hp3Actor Actor(int id);              // null: not a valid actor (UObject::IsValid 0)
            // Actor(id)'s AmbientSound alone (the per-frame ambient scan reads nothing else); false: not a valid actor
            bool AmbientSound(int id, out Sound sound) { Hp3Actor a = Actor(id); sound = a?.AmbientSound; return a is not null; }
            int ViewActor { get; }               // Viewport->Actor (+0x34)
            uint ShowFlags { get; }              // Viewport->Actor +0x5c4
            int ViewPawn { get; }                // Viewport->Actor +0x5d8 (the owner chain test of UpdateAmbientSounds)
            double Time { get; }                 // Viewport +0x13c (double)
            // Viewport->Actor vtable +0x1a0 (APlayerController::GetViewTarget): game code with side effects; every call
            // the original makes goes through here.
            int GetViewTarget();
            IReadOnlyList<int> LevelActors(int xlevel);   // ULevel Actors (+0x30/+0x34)
            int FirstDynamicActor(int xlevel);            // ULevel +0x108
            bool IsAudibleAt(int xlevel, UEVector sound, UEVector listener, int actor, byte occlusion);   // ULevel vtable +0x100
            double CalculateRadiusMultiplier(int xlevel, int zone, int listenerZone);                      // ULevel vtable +0x104 (st0)
            byte ZoneNumber(int xlevel, int levelInfo, UEVector loc);    // UModel::PointRegion(XLevel->Model) .ZoneNumber (+8)
            double GetSoundVolume(int actor, float ambientVolume);       // AActor vtable +0x10c (st0: each caller stores or keeps it)
        }

        public IHp3World Hp3World;
        public bool Hp3;                   // the HP3 device (its bodies below; Al's stream loop rule)
        public float AmbientVolume;        // +0xbc
        public bool DisablePitch;          // +0xec
        public bool SoundEnabled = true;   // +0xf4 (Exec ENABLESOUND / DISABLESOUND)
        public bool Hp3Gameplay;           // +0x54
        public double Hp3Time;             // +0x38
        public UEVector Hp3Listener;       // +0x48
        public byte Hp3ListenerZone;       // +0x70
        public readonly List<int> Hp3StaticAmbient = new();   // +0x74
        static int _hp3Counter;            // DAT_10018a08 (static)
        public static void ResetHp3Counter() => _hp3Counter = 0;
        // RegisterSound's OGG branch for a stream sound (its file opened): ov_info / ov_pcm_total of the file as
        // Sound.Hp3ChunkSeconds and Sound.Hp3EofChunk read them (type 2, looping: no end).
        public Action<Sound, bool> Hp3StreamInfo;
        // appSeconds as ALAudio reads it for the lip-sync calls (FUN_100045e0 [HP3 ALAudio 0x100045e0] and the same code inline
        // in Update [0x1000b500..0x1000b552]): rdtsc cycles * GSecondsPerCycle + 16777216.0, a double. The cycles are the
        // device clock (DeviceNow: Clock, or the product's wall clock), as HP2's lip sync reads them.
        double Hp3Seconds => DeviceNow * (1.0 / 4294967296.0) + 16777216.0;

        // Original: ALAudio.dll ?Init@UALAudioSubsystem@@UAEHXZ [HP3 0x10008ed0]
        // The config properties (StaticConstructor: MusicVolume +0xb8, AmbientVolume +0xbc, SoundVolume +0xc0, DopplerFactor
        // +0xb4, RollOff +0xc8, Channels +0xcc, ReverseStereo +0xd4, UseEAX +0xdc, DisablePitch +0xec) as GConfig answers
        // them (`key`: [ALAudio.ALAudioSubsystem] of the run's System ini; a missing key is a loud failure). Channels 0: no
        // device (null). min(Channels, 32) sources (alGenSources until an error: the model's device makes them all), each
        // alSourcef(AL_ROLLOFF_FACTOR, RollOff) before RollOff <= 0 becomes 1; alDistanceModel is the frontend's device setup,
        // alDopplerFactor a listener call; +0x54 = 0. UseEAX with an EAX extension sets DAT_10018314 (PlaySound refuses it).
        public static UEALAudio FromConfigHp3(Func<string, string> key)
        {
            string Key(string k) => key(k) ?? throw new System.IO.InvalidDataException($"[ALAudio.ALAudioSubsystem] has no {k}");
            float Float(string k) => float.Parse(Key(k), System.Globalization.CultureInfo.InvariantCulture);
            bool Bool(string k) => bool.Parse(Key(k));
            int channels = int.Parse(Key("Channels"), System.Globalization.CultureInfo.InvariantCulture);
            if (channels == 0) return null;
            if (channels < 0) throw new NotSupportedException($"HP3 ALAudio Init: Channels {channels} (no source: 'couldn't allocate sources', Init fails)");
            var d = new UEALAudio(Math.Min(channels, MaxSources))
            {
                Hp3 = true,
                MusicVolume = Float("MusicVolume"),
                AmbientVolume = Float("AmbientVolume"),
                SoundVolume = Float("SoundVolume"),
                DopplerFactor = Float("DopplerFactor"),
                Rolloff = Float("RollOff"),
                ReverseStereo = Bool("ReverseStereo"),
                UseEAX = Bool("UseEAX"),
                DisablePitch = Bool("DisablePitch"),
            };
            for (int i = 0; i < d.Sources.Length; i++) d.Al(i, "Rolloff", d.Rolloff);
            if (!(d.Rolloff > 0f) && !float.IsNaN(d.Rolloff)) d.Rolloff = 1f;   // fcomp 0; test ah, 0x41; jnp: <= 0
            d.Al(-1, "DopplerFactor", d.DopplerFactor);
            return d;
        }

        const float S127 = 0.0127f;        // [0x10012da4]
        static float Clamp3(float v, float lo, float hi) => !(v >= lo) ? lo : v < hi ? v : hi;   // FUN_10005ef0
        Hp3Actor A3(int id) => Hp3World.Actor(id) ?? throw new InvalidOperationException($"HP3 ALAudio: actor {id} is not valid");
        Sound AmbientOf3(int id) => Hp3World.AmbientSound(id, out Sound s) ? s : throw new InvalidOperationException($"HP3 ALAudio: actor {id} is not valid");

        // Original: ALAudio.dll ?SoundPriority@UALAudioSubsystem@@QAEMPAVUViewport@@VFVector@@MMH@Z [HP3 0x10008730]
        // Radius 0 (fcomp; test ah,0x44; jnp: equal only) -> 1.0; else GetViewTarget's Location, appSqrt of
        // (dz² + dy²) + dx² over (Radius * GAudioMaxRadiusMultiplier), 1 - that clamped [0.01 (below or NaN), 1]; times
        // (volume below 0 / NaN-free 0 -> 0, not below 1 -> 1.0*0.15+0.85, else v*0.15+0.85); plus the flag bits. st0.
        public double SoundPriority3(UEVector loc, float volume, float radius, uint flags)
        {
            double p;
            if (radius == 0f) p = 1.0;
            else
            {
                UEVector l = A3(Hp3World.GetViewTarget()).Location;
                double dx = (double)l.x - loc.x, dy = (double)l.y - loc.y, dz = (double)l.z - loc.z;
                double d = Math.Sqrt(dz * dz + dy * dy + dx * dx);
                p = 1.0 - d / ((double)radius * Multiplier);
                if (!(p >= 0.01f)) p = 0.01f;
                else if (!(p < 1.0)) p = 1.0;
            }
            double vf = !(volume >= 0f) ? 0.0 : !(volume < 1f) ? 1.0 * 0.15f + 0.85f : volume == 0f ? 0.0 : volume * (double)0.15f + 0.85f;
            int ints = (int)((flags >> 4) & 1) + (int)((flags >> 2) & 2) + (int)((flags >> 2) & 1);
            return ints + vf * p;
        }

        // Original: ALAudio.dll ?PlaySoundW@UALAudioSubsystem@@UAEHPAVAActor@@HPAVUSound@@VFVector@@MMMHMM@Z [HP3 0x100098c0]
        public bool PlaySound3(int actor, int id, Sound sound, UEVector loc, float volume, float radius, float pitch,
            uint flags, float fadeTime, float priority)
        {
            if (radius == 0f) throw new InvalidOperationException("HP3 ALAudio PlaySound: assertion Radius failed (ALAudioSubsystem.cpp:0x32c)");
            if (!HasViewport || sound is null || !SoundEnabled) return false;
            if (!sound.Registered && !RegisterSound3(sound)) return false;
            float raw = volume;
            if ((flags & 8) == 0) volume = (float)((double)volume * SoundVolume);
            pitch = Clamp3(pitch, 0.5f, 2f);
            volume = Clamp3(volume, 0f, 1f);
            int kind = id & 0xe;
            double p;
            if (kind == 10) p = 100.0;
            else if (priority == 0f || kind != 8)
            {
                float pr = radius;
                if ((flags & 0x10) == 0 && actor != 0 && A3(actor) is { XLevel: not 0 } a
                    && !Hp3World.IsAudibleAt(a.XLevel, loc, Hp3Listener, actor, a.SoundOcclusion))
                {
                    double m = Hp3World.CalculateRadiusMultiplier(a.XLevel, Hp3World.ZoneNumber(a.XLevel, a.Level, loc), Hp3ListenerZone);
                    pr = (float)(m * radius * 0.35f);
                }
                p = SoundPriority3(loc, volume, pr, flags);
            }
            else p = priority;
            float stored = (float)p;
            if (kind == 0) { _hp3Counter--; id = _hp3Counter * 16; }
            int slot = -1;
            double cur = p;
            for (int i = 0; i < Sources.Length; i++)
            {
                Source s = Sources[i];
                if (((s.Id ^ id) & ~1) == 0)
                {
                    if ((id & 1) != 0) return false;   // "bailing - current sound uninterruptable" (Logf)
                    slot = i;
                    break;
                }
                if (s.Priority < cur) { cur = s.Priority; slot = i; }
            }
            if (slot == -1) return false;
            StopSound3(slot);
            Source src = Sources[slot];
            src.Radius20 = radius;
            src.Radius24 = radius < 1f ? 1f : radius;
            src.Radius28 = radius;
            if ((flags & 0x10) == 0 && actor != 0 && A3(actor) is { XLevel: not 0 } b
                && !Hp3World.IsAudibleAt(b.XLevel, loc, Hp3Listener, actor, b.SoundOcclusion))
            {
                double m = Hp3World.CalculateRadiusMultiplier(b.XLevel, Hp3World.ZoneNumber(b.XLevel, b.Level, loc), Hp3ListenerZone);
                src.Radius20 = (float)(m * radius);
                src.Radius24 = src.Radius28 = (float)(m * radius * 0.35f);
            }
            src.Sound = sound; src.Id = id; src.Actor = actor; src.Priority = stored;
            src.Location = (flags & 0x10) == 0 ? loc : default;
            src.Radius = radius == 0f ? 10f : radius;
            src.Time = Hp3World.Time;
            src.FadeTime = fadeTime; src.FadeElapsed = 0f; src.FadeState = 0f < fadeTime ? 1 : 0;
            src.Volume = volume; src.RawVolume = raw;
            src.F50 = 1; src.F54 = 0;
            bool streamed = (sound.Flags & 4) != 0;
            src.HandleFlags = streamed ? sound.Flags : sound.HandleFlags;
            src.Flags = src.HandleFlags | flags;
            src.StreamAlive = streamed; src.StreamRestart = false;
            if (UseEAX) throw new NotSupportedException("HP3 ALAudio PlaySound: the EAX path (DAT_10018314) is not ported");
            Al(slot, "ReferenceDistance", (float)(src.Radius24 * (double)S127));
            Al(slot, "Gain", src.FadeState == 1 ? 0f : Clamp01(src.Volume));
            if (!DisablePitch) Al(slot, "Pitch", pitch);
            Al(slot, "Looping", (src.Flags >> 1) & 1);
            Al(slot, "Position", (float)(src.Location.x * (double)S127), (float)(src.Location.y * (double)S127),
                (float)(src.Location.z * (double)S127 * -1.0));
            UEVector v = actor != 0 ? A3(actor).Velocity : default;
            if ((flags & 0x10) != 0 || (float)UE2Math.Size(v) > 300f)
                Al(slot, "Velocity");
            else Al(slot, "Velocity", (float)(v.x * (double)S127), (float)(v.y * (double)S127), (float)(v.z * (double)S127));
            Al(slot, "Rolloff", Rolloff);
            Al(slot, "Relative", (flags & 0x10) != 0 ? 1 : 0);
            Al(slot, streamed ? "QueueBuffers" : "Buffer", 1);
            Al(slot, "Play");
            sound.Hp3Lip?.Start(actor, Hp3Seconds);   // +0x6c vtable +4 (Sources(i).Actor, appSeconds)
            return true;
        }
        static float Clamp01(float v) => !(v >= 0f) ? 0f : v >= 1f ? 1f : v;

        // RegisterSound (vtable +0x7c) as PlaySound sees it: +0x60 set, or 0 when the sound does not register (a stream
        // whose file does not open: CreateStream < 0; a buffer GetInfo refuses: Sound.RegisterFails).
        bool RegisterSound3(Sound s)
        {
            if ((s.Flags & 4) != 0 ? StreamFileOpens is { } opens && !opens(s.Path) : s.RegisterFails) return false;
            if ((s.Flags & 4) != 0)
                (Hp3StreamInfo ?? throw new InvalidOperationException($"HP3 ALAudio RegisterSound {s.Path}: no stream reader (Hp3StreamInfo)"))(s, (s.Flags & 0x108) == 8);
            s.Registered = true;
            return true;
        }

        // Original: ALAudio.dll ?StopSound@UALAudioSubsystem@@QAEXH@Z [HP3 0x10006c20]
        // A source with an Id: (stream: FFileStream::DestroyStream), alSourceStop, AL_BUFFER 0, the lip-sync stop (+0x6c
        // vtable +8, appSeconds), cleared.
        public void StopSound3(int slot)
        {
            Source s = Sources[slot];
            if (s.Id == 0) return;
            Al(slot, "Stop");
            Al(slot, "Buffer", 0);
            s.Sound?.Hp3Lip?.Stop(Hp3Seconds);
            s.Sound = null; s.Actor = 0; s.Flags = 0; s.Priority = 0f; s.Id = 0; s.F50 = 0; s.F54 = 0;
        }

        // Original: ALAudio.dll ?UnregisterSound@UALAudioSubsystem@@UAEXPAVUSound@@@Z [HP3 0x10007f90]
        // StopSound(i) for every source of the sound, then (registered) the buffer / stream release and +0x60 = 0.
        public void UnregisterSound3(Sound sound)
        {
            for (int i = 0; i < Sources.Length; i++)
                if (ReferenceEquals(Sources[i].Sound, sound)) StopSound3(i);
            sound.Registered = false;
        }

        // Original: ALAudio.dll ?StopSound@UALAudioSubsystem@@UAEHPAVAActor@@PAVUSound@@@Z [HP3 0x100081b0]
        // Both None: every source WITHOUT the music flag (+0x48 & 8) stops, answer 1 [0x100081c8..0x1000820b]. Else the
        // matching sources stop (sound given: its sources, of the actor when one is given; only an actor: its sources);
        // answer whether one matched.
        public bool StopSound3(int actor, Sound sound)
        {
            if (actor == 0 && sound is null)
            {
                for (int i = 0; i < Sources.Length; i++) if ((Sources[i].Flags & 8) == 0) StopSound3(i);
                return true;
            }
            bool any = false;
            for (int i = 0; i < Sources.Length; i++)
            {
                Source s = Sources[i];
                bool hit = sound is null ? actor == s.Actor
                    : (actor == 0 || actor == s.Actor) && ReferenceEquals(sound, s.Sound);
                if (hit) { StopSound3(i); any = true; }
            }
            return any;
        }

        // Original: ALAudio.dll ?NoteDestroy@UALAudioSubsystem@@UAEXPAVAActor@@@Z [HP3 0x100082c0]
        public void NoteDestroy3(int actor)
        {
            if (actor == 0) throw new InvalidOperationException("HP3 ALAudio NoteDestroy: assertion Actor failed");
            if (Hp3World.Actor(actor) is null) throw new InvalidOperationException("HP3 ALAudio NoteDestroy: assertion Actor->IsValid() failed");
            for (int i = 0; i < Sources.Length; i++)
            {
                Source s = Sources[i];
                if (s.Actor != actor) continue;
                if ((s.Id & 0xe) == 8) StopSound3(i);
                else s.Actor = 0;
            }
        }

        // Original: ALAudio.dll ?PauseSounds@UALAudioSubsystem@@QAEX_N@Z [HP3 0x10006920]
        // A source with an Id pauses (+0x54 = 1, alSourcePause) unless it is music (+0x48 & 8) without 0x100 and the
        // argument is false.
        public void PauseSounds3(bool all)
        {
            for (int i = 0; i < Sources.Length; i++)
            {
                Source s = Sources[i];
                bool go = (s.Flags & 8) == 0 || (s.Flags & 0x100) != 0 || all;
                if (s.Id != 0 && go) { s.F54 = 1; Al(i, "Pause"); }
            }
        }

        // Original: ALAudio.dll ?UnpauseSounds@UALAudioSubsystem@@QAEXXZ [HP3 0x100069f0]
        public void UnpauseSounds3()
        {
            for (int i = 0; i < Sources.Length; i++)
            {
                Source s = Sources[i];
                if (s.Id == 0) continue;
                s.F54 = 0;
                if (s.F50 != 0) Al(i, "Play");
            }
        }

        // Original: ALAudio.dll ?PostEditChange@UALAudioSubsystem@@UAEXXZ [HP3 thunk 0x10001267, body 0x100076c0]
        // SoundVolume (+0xc0) then MusicVolume (+0xb8): fcom 0.0 / test ah,5 / jp: below 0 -> 0.0; fcom 1.0 / test ah,5 / jnp:
        // not below 1 (or unordered) -> 1.0; then SetVolumes (HP2's SetVolumes is empty, HP3's sets every source's gain).
        public void PostEditChange3()
        {
            static float C(float v) => v < 0f ? 0f : v < 1f ? v : 1f;
            SoundVolume = C(SoundVolume);
            MusicVolume = C(MusicVolume);
            SetVolumes3();
        }

        // Original: ALAudio.dll ?SetVolumes@UALAudioSubsystem@@QAEXXZ [HP3 0x10006a70]
        // Every source (Id or not): music -> clamp(MusicVolume), else clamp(raw * SoundVolume) (x87 product, compared
        // unrounded, stored float) into +0x38, then AL_GAIN.
        public void SetVolumes3()
        {
            for (int i = 0; i < Sources.Length; i++)
            {
                Source s = Sources[i];
                s.Volume = (s.Flags & 8) != 0 ? Clamp01(MusicVolume) : Clamp01Product((double)s.RawVolume * SoundVolume);
                Al(i, "Gain", s.Volume);
            }
        }

        // Original: ALAudio.dll ?PlayMusic@UALAudioSubsystem@@UAEHVFString@@MH@Z [HP3 0x10006120]
        // Song "" -> 0. Volume: Viewport->Actor->Level +0x58c (not below 1 or NaN -> 1; below 0 -> MusicVolume), clamped
        // [0, 1]; Flags & 2 clear -> StopAllMusic(FadeInTime); a transient USound "..\Music\" + Song + ".ogg" with flags
        // (Flags & 1 ? 0 : 0x100) | 0xc (| 4 by USound::USound), played as PlaySound(None, 1, it, 0, vol, 1000, 1,
        // (Flags & 1 ? 0 : 0x100) | 0x1c, FadeInTime, 0): its source + 1, else 0 (the USound destroyed).
        public int PlayMusic3(string song, float fadeTime, int flags, float levelMusicVolume, out Sound music)
        {
            music = null;
            if (string.IsNullOrEmpty(song)) return 0;
            float v = levelMusicVolume;
            if (float.IsNaN(v) || !(v < 1f)) v = 1f;
            else if (v < 0f) v = MusicVolume;
            if ((flags & 2) == 0) StopAllMusic3(fadeTime);
            uint loop = (flags & 1) != 0 ? 0u : 0x100u;
            music = NewSound(@"..\Music\" + song + ".ogg", loop | 0xc | 4);
            music.Flags = loop | 0xc | 4; music.Ogg = true;
            v = !(v >= 0f) ? 0f : !(v < 1f) ? 1f : v;
            if (!PlaySound3(0, 1, music, default, v, 1000f, 1f, loop | 0x1c, fadeTime, 0f)) { music = null; return 0; }
            for (int i = 0; i < Sources.Length; i++)
                if (ReferenceEquals(Sources[i].Sound, music)) return i + 1;
            return 0;
        }

        // Original: ALAudio.dll ?StopMusic@UALAudioSubsystem@@UAEHHM@Z [HP3 0x10006510]
        // A source (handle - 1 in range) with a Sound: fade > 0 -> fade out, else UnregisterSound (vtable +0x80: every
        // source of that sound); 1. Otherwise 0.
        public int StopMusic3(int handle, float fadeTime)
        {
            int i = handle - 1;
            if (!(i < Sources.Length && i > -1) || Sources[i].Sound is not { } snd) return 0;
            if (0f < fadeTime) { Source s = Sources[i]; s.FadeElapsed = 0f; s.FadeTime = fadeTime; s.FadeState = 2; return 1; }
            UnregisterSound3(snd);
            return 1;
        }

        // Original: ALAudio.dll ?StopAllMusic@UALAudioSubsystem@@UAEHM@Z [HP3 0x10006670]
        public int StopAllMusic3(float fadeTime)
        {
            for (int i = 0; i < Sources.Length; i++)
                if ((Sources[i].Flags & 8) != 0) StopMusic3(i + 1, fadeTime);
            return 0;
        }

        // Original: ALAudio.dll ?FindCurrentMusic@UALAudioSubsystem@@UAE?AVFString@@V2@@Z [HP3 0x10006750]
        // The LAST source with the music flag: its Sound's +0x4c (the file name), else "".
        public string FindCurrentMusic3()
        {
            string r = "";
            foreach (Source s in Sources) if ((s.Flags & 8) != 0) r = s.Sound.Path;
            return r;
        }

        // Original: ALAudio.dll ?SetViewport@UALAudioSubsystem@@UAEXPAVUViewport@@@Z [HP3 0x10009600]
        // A started (+0x50) non-music source stops; the static ambient list +0x74 is rebuilt from the view target's level
        // (actors below iFirstDynamicActor with an AmbientSound; GetViewTarget called twice); a new viewport clears the zone
        // +0x68..+0x70 (and UsePrecache registers every USound: resource bookkeeping).
        public void SetViewport3(bool viewport)
        {
            for (int i = 0; i < Sources.Length; i++)
                if (Sources[i].F50 != 0 && (Sources[i].Flags & 8) == 0) StopSound3(i);
            Hp3StaticAmbient.Clear();
            if (viewport && Hp3World.ViewActor != 0 && Hp3World.GetViewTarget() != 0
                && A3(Hp3World.GetViewTarget()).XLevel is int lv and not 0)
            {
                IReadOnlyList<int> list = Hp3World.LevelActors(lv);
                int first = Hp3World.FirstDynamicActor(lv);
                if (list.Count < first) throw new InvalidOperationException("HP3 ALAudio SetViewport: assertion Level->iFirstDynamicActor <= Level->Actors.Num()");
                for (int k = 0; k < first; k++)
                    if (list[k] != 0 && A3(list[k]).AmbientSound is not null) Hp3StaticAmbient.Add(list[k]);
            }
            if (viewport != HasViewport) { HasViewport = viewport; Hp3ListenerZone = 0; }
        }

        struct Amb3 { public int Actor; public float Priority; public uint Flags; public int Id; }
        // Update's working lists (allocation only: kept between calls, emptied at each use)
        readonly List<Amb3> _amb3 = new(); readonly List<int> _amb3Static = new(); Amb3[] _amb3Sorted = new Amb3[16];

        // Original: ALAudio.dll ?UpdateAmbientSounds@UALAudioSubsystem@@QAEXAAV?$TArray@UALAmbient@@@@PAVAActor@@PAVULevel@@AAVFVector@@@Z [HP3 0x1000a680]
        // Nothing when a source has the actor's ambient Id (Index*16 + 8). Owned by the viewport actor's +0x5d8 (Owner
        // chain): an entry with flags 0x32 and SoundRadius. Else the radius multiplier (1, or CalculateRadiusMultiplier when
        // not IsAudibleAt) and, within SoundRadius * 100 * multiplier ((dz²+dy²)+dx² not above R²), flags 0x22 with
        // multiplier * SoundRadius. Priority: SoundPriority(Location, GetSoundVolume(AmbientVolume), radius, flags).
        void UpdateAmbientSounds3(List<Amb3> list, int id, int xlevel, UEVector listener)
        {
            Hp3Actor a = A3(id);
            int amb = id * 16 + 8;
            foreach (Source s in Sources) if (s.Id == amb) return;
            for (int k = id; k != 0; k = A3(k).Owner)
                if (k == Hp3World.ViewPawn)
                {
                    float v = (float)Hp3World.GetSoundVolume(id, AmbientVolume);   // fstp [0x1000a744]
                    list.Add(new Amb3 { Actor = id, Priority = (float)SoundPriority3(a.Location, v, a.SoundRadius, 0x32), Flags = 0x32, Id = amb });
                    return;
                }
            float mult = 1f;
            if (!Hp3World.IsAudibleAt(xlevel, a.Location, listener, id, a.SoundOcclusion))
                mult = (float)Hp3World.CalculateRadiusMultiplier(xlevel, Hp3World.ZoneNumber(xlevel, a.Level, a.Location), Hp3ListenerZone);   // fstp [0x1000a868]
            double dx = (double)a.Location.x - listener.x, dy = (double)a.Location.y - listener.y, dz = (double)a.Location.z - listener.z;
            double r = (double)a.SoundRadius * Multiplier * mult;
            if (r * r < dz * dz + dy * dy + dx * dx) return;
            float vol = (float)Hp3World.GetSoundVolume(id, AmbientVolume);   // fstp [0x1000a923]
            list.Add(new Amb3 { Actor = id, Priority = (float)SoundPriority3(a.Location, vol, (float)((double)mult * a.SoundRadius), 0x22), Flags = 0x22, Id = amb });
        }

        // Original: ALAudio.dll ?Update@UALAudioSubsystem@@UAEXPAVFSceneNode@@@Z [HP3 0x1000aab0]
        // `origin`: FSceneNode +0x194; `m`: the 16 floats at +0x54 (row r, column c at m[4r + c]).
        public void Update3(UEVector origin, float[] m)
        {
            if (!HasViewport) return;
            IHp3World w = Hp3World;
            // The listener axes: at = 1000 * row 1, side = (ReverseStereo ? -1000 : 1000) * row 0, fwd = side x at;
            // each FVector::Normalize'd.
            float sgn = ReverseStereo ? -1000f : 1000f;
            float atx = (float)(m[4] * 1000.0), aty = (float)(m[5] * 1000.0), atz = (float)(m[6] * 1000.0);
            float sx = (float)((double)sgn * m[0]), sy = (float)((double)sgn * m[1]), sz = (float)((double)sgn * m[2]);
            float cz = (float)((double)sx * aty - (double)sy * atx), cy = (float)((double)sz * atx - (double)sx * atz),
                cx = (float)((double)sy * atz - (double)sz * aty);
            var at = new UEVector(atx, aty, atz); UE2Math.Normalize(ref at); (atx, aty, atz) = (at.x, at.y, at.z);
            var fw = new UEVector(cx, cy, cz); UE2Math.Normalize(ref fw); (cx, cy, cz) = (fw.x, fw.y, fw.z);
            int vt = w.GetViewTarget();
            int level = A3(vt).XLevel;
            if (level == 0) throw new InvalidOperationException("HP3 ALAudio Update: the view target has no XLevel (the original reads NULL->Model)");
            int vt2 = w.GetViewTarget();
            Hp3ListenerZone = w.ZoneNumber(level, A3(vt2).Level, origin);
            double now = w.Time;
            float dt = (float)(now - Hp3Time);
            Hp3Time = now;
            if (!(dt >= 0.0001f)) dt = 0.0001f;
            else if (!(dt < 1f)) dt = 1f;
            // [0x1000ae2f..0x1000ae6d]: dy, dx stored as floats; dz stays in the register (times the unrounded 1/dt).
            double dzl = (double)origin.z - Hp3Listener.z;
            float dyl = origin.y - Hp3Listener.y, dxl = origin.x - Hp3Listener.x;
            double inv = 1.0 / dt;
            float invf = (float)inv;
            float lvx = (float)((double)invf * dxl), lvy = (float)((double)invf * dyl), lvz = (float)(inv * dzl);
            bool gameplay = w.ViewActor != 0 && (w.ShowFlags & 0x4800) != 0;
            if (!gameplay && Hp3Gameplay) StopSound3(0, null);   // vtable +0x88 with (None, None)
            Hp3Gameplay = gameplay;
            // End of play: AL_SOURCE_STATE == AL_STOPPED, not looping (+0x48 & 2).
            for (int i = 0; i < Sources.Length; i++)
            {
                Source s = Sources[i];
                if (s.Id == 0 || s.Sound is null || (s.Flags & 2) != 0) continue;
                AlAdvance(s);
                if (s.AlState != AlStopped) continue;
                if ((s.Flags & 4) == 0) StopSound3(i);
                else if (s.StreamAlive) s.StreamRestart = true;
                else UnregisterSound3(s.Sound);
            }
            if (gameplay)
            {
                List<Amb3> list = _amb3; list.Clear();
                IReadOnlyList<int> acts = w.LevelActors(level);
                for (int k = w.FirstDynamicActor(level); k < acts.Count; k++)
                    if (acts[k] != 0 && AmbientOf3(acts[k]) is not null) UpdateAmbientSounds3(list, acts[k], level, origin);
                _amb3Static.Clear(); _amb3Static.AddRange(Hp3StaticAmbient);
                foreach (int k in _amb3Static)
                    if (k != 0 && AmbientOf3(k) is not null) UpdateAmbientSounds3(list, k, level, origin);
                if (list.Count != 0)
                {
                    int count = list.Count;
                    if (_amb3Sorted.Length < count) _amb3Sorted = new Amb3[Math.Max(count, _amb3Sorted.Length * 2)];
                    Amb3[] e = _amb3Sorted;
                    list.CopyTo(e);
                    Sort(e, 0, count, static (x, y) => y.Priority >= x.Priority ? 1 : -1);   // FUN_10007370
                    for (int ei = 0; ei < count; ei++)
                    {
                        Amb3 en = e[ei];
                        Hp3Actor a = A3(en.Actor);
                        float pitch = Clamp3((float)(a.SoundPitch * (double)Inv64), 0.5f, 2f);
                        float vol = (float)w.GetSoundVolume(en.Actor, AmbientVolume);   // fstp [0x1000b079]
                        float rad = a.SoundRadius == 0f ? UEHp3Hearing.GAudioDefaultRadius : a.SoundRadius;
                        if (!PlaySound3(en.Actor, en.Id, a.AmbientSound, a.Location, vol, rad, pitch, en.Flags, 0f, 0f)) break;
                    }
                }
            }
            // An ambient source out of range (SoundRadius +0x20 * 100, squared) or whose actor's AmbientSound changed stops.
            for (int i = 0; i < Sources.Length; i++)
            {
                Source s = Sources[i];
                if ((s.Id & 0xe) != 8 || s.Actor == 0) continue;
                Hp3Actor a = A3(s.Actor);
                double dx = (double)a.Location.x - origin.x, dy = (double)a.Location.y - origin.y, dz = (double)a.Location.z - origin.z;
                double r = (double)s.Radius20 * Multiplier;
                if (r * r < dx * dx + dy * dy + dz * dz || !ReferenceEquals(a.AmbientSound, s.Sound)) StopSound3(i);
            }
            for (int i = 0; i < Sources.Length; i++)
            {
                Source s = Sources[i];
                if (s.Actor != 0 && w.Actor(s.Actor) is null)
                    throw new InvalidOperationException("HP3 ALAudio Update: assertion Sources(i).Actor->IsValid() failed");
                if (s.Id != 0 && s.F54 != 0) s.Sound?.Hp3Lip?.Pause(dt);   // +0x6c vtable +0x14 (dt as double) [0x1000b29b..0x1000b2c1]
                if (s.Id == 0 || s.F54 != 0) continue;
                if ((s.Flags & 4) != 0)
                {
                    // [0x1000b2f7..0x1000b477] alGetSourcei(AL_BUFFERS_PROCESSED); a live stream asks QueryStream (more data:
                    // the end of the data not met; nothing pending: the decoder is never late); a processed buffer with
                    // nothing pending: a live stream refills one buffer (the chunk read last) and requests the next; no more
                    // data: DestroyStream, +0x28 = 0. Then the restart flag (+0x2c): alSourcePlay.
                    int processed = AlProcessed(s);
                    bool more = s.StreamAlive && 4L + s.Hp3Unqueued < s.Sound.Hp3EofChunk;
                    if (processed != 0)
                    {
                        if (s.StreamAlive) Al(i, "Refill", 1);
                        if (!more) s.StreamAlive = false;
                    }
                    if (s.StreamRestart) { Al(i, "Play"); s.StreamRestart = false; }
                }
                s.Sound.Hp3Lip?.Update(Hp3Seconds);   // +0x6c vtable +0xc [0x1000b4f2..0x1000b55f]
                double vol = s.Volume;
                float svx = 0f, svy = 0f, svz = 0f;
                if (s.Actor != 0 && (s.Flags & 0x40) == 0)
                {
                    Hp3Actor a = A3(s.Actor);
                    s.Location = a.Location;
                    if ((s.Flags & 0x10) == 0)
                    {
                        svx = (float)((double)(float)((double)a.Velocity.x - lvx) * S127);
                        svy = (float)((double)(float)((double)a.Velocity.y - lvy) * S127);
                        svz = (float)(((double)a.Velocity.z - lvz) * S127);
                    }
                    if ((s.Flags & 0x20) != 0 && !DisablePitch)
                        Al(i, "Pitch", Clamp3((float)(a.SoundPitch * (double)Inv64), 0.5f, 2f));
                    if ((s.Id & 0xe) == 8)
                    {
                        vol = w.GetSoundVolume(s.Actor, AmbientVolume) * SoundVolume;   // fst; fmul: the register value [0x1000b72b]
                        s.Volume = (float)vol;
                        if (a.B2f != 0) vol = vol * a.F34 * 0.003921569f;
                    }
                }
                if (s.FadeState == 1)
                {
                    if (dt < 1f) s.FadeElapsed = (float)((double)dt + s.FadeElapsed);
                    if (s.FadeElapsed < s.FadeTime) vol = (double)s.FadeElapsed / s.FadeTime * vol;
                    else s.FadeState = 0;
                }
                if (s.FadeState == 2)
                {
                    if (dt < 1f) s.FadeElapsed = (float)((double)dt + s.FadeElapsed);
                    if (!(s.FadeElapsed < s.FadeTime))
                    {
                        if ((s.Flags & 4) == 0) StopSound3(i); else UnregisterSound3(s.Sound);
                        continue;
                    }
                    vol = (1.0 - (double)s.FadeElapsed / s.FadeTime) * vol;
                }
                Al(i, "Gain", !(vol >= 0.0) ? 0f : !(vol < 1.0) ? 1f : (float)vol);
                if ((s.Flags & 0x10) == 0)
                {
                    float rad = s.Radius;
                    Hp3Actor oa = s.Actor != 0 ? A3(s.Actor) : null;
                    if (!w.IsAudibleAt(level, s.Location, origin, s.Actor, oa?.SoundOcclusion ?? 0))
                    {
                        double mm = w.CalculateRadiusMultiplier(level, w.ZoneNumber(level, A3(w.ViewActor).Level, s.Location), Hp3ListenerZone);
                        s.Radius20 = (float)(mm * rad);
                        rad = (float)(mm * rad * 0.35f);
                    }
                    else s.Radius20 = rad;
                    if (s.Radius28 != rad) { s.Time = w.Time; s.Radius28 = rad; }
                    double d = w.Time - s.Time;
                    if (!(d < 1.0)) s.Radius24 = rad;
                    else rad = (float)(((double)rad - s.Radius24) * d + s.Radius24);
                    if (rad < 1f) rad = 1f;
                    Al(i, "ReferenceDistance", (float)(rad * (double)S127));
                }
                s.Priority = (float)SoundPriority3(s.Location, s.Volume, s.Radius20, s.Flags);
                if ((s.Flags & 0x10) == 0)
                {
                    float px = (float)(s.Location.x * (double)S127), py = (float)(s.Location.y * (double)S127),
                        pz = (float)(s.Location.z * (double)S127 * -1.0);
                    float size = (float)UE2Math.Size(new UEVector(svx, svy, svz));
                    if (size <= 300f) { svx = (float)(svx * (double)S127); svy = (float)(svy * (double)S127); svz = (float)(svz * (double)S127); }
                    else svx = svy = svz = 0f;
                    Al(i, "Position", px, py, pz);
                    Al(i, "Velocity", svx, svy, svz);
                }
            }
            Hp3Listener = origin;
            Al(-1, "ListenerPosition", (float)(origin.x * (double)S127), (float)(origin.y * (double)S127), (float)(origin.z * (double)S127 * -1.0));
            Al(-1, "ListenerOrientation", cx, cy, -cz, atx, aty, -atz);
            Al(-1, "ListenerVelocity");
        }

        // alGetSourcei(AL_BUFFERS_PROCESSED) of a stream source in the OpenAL model: the queued buffers played through (all of
        // them once the source stopped) less those unqueued.
        int AlProcessed(Source s)
        {
            AlAdvance(s);
            long done = s.AlState == AlStopped ? s.Hp3Queued : Math.Min((long)Math.Floor(s.AlPos / s.Sound.Hp3ChunkSeconds), s.Hp3Queued);
            return (int)(done - s.Hp3Unqueued);
        }
    }
}
