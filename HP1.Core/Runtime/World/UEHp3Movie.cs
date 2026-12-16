// HP3 movies (D-93, stage 9 "bink"): Engine's UMovie / FBinkMovie over the ported Bink decoder (UEBinkVideo, UEBinkAudio),
// D3DDrv's movie (its FBinkMovie subclass: RenderToNative) and UGameEngine::Draw's RenderMovie, owned by Core. Source: HP3
// Engine.dll / D3DDrv.dll disassembly with the matching decompiles.
//
// Who plays what in the shipped game: AHUD's C++ constructor gives every HUD a UMovie (HUD.Movie) and a MovieTexture with its
// own UMovie (HUD.TextureMovie); KWGame MovieTrigger / ResolutionBasedMovieTrigger call myHUD.Movie.Play(name, true, false)
// (HP_Preamble: eag.bik, wb.bik, KWLogo.bik with bMatchResolution -> "<name>_<ViewportX>.bik"); KWHeroController's exec
// StopMoviePlayback calls Movie.StopNow (no shipped ini binds it). The frame: after Draw's Unlock, GRenDev->RenderMovie
// (Viewport) — when myHUD.Movie plays, D3DDrv zeroes the whole back buffer and copies the movie into it (centred for
// MoviePosX / MoviePosY -1). The movie's frame follows the platform clock (appSeconds), not the level's time; a movie only
// advances while frames are drawn (PreRender is called from RenderToNative).
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;

namespace HP1.UEScript
{
    // FBinkMovie (0x30 bytes, D3DDrv's subclass: vtable 0x10079dc8 = Engine's FBinkMovie with RenderToNative 0x100243b0).
    public sealed class UEHp3Movie
    {
        public UEObject Owner;          // +0x04 the UMovie (execPlay sets it)
        public int Playing;             // +0x08 (FMovie::IsPlaying)
        public readonly int UseSound;   // +0x0c
        public readonly UEBinkVideo Bink;   // +0x10 BinkOpen's handle (null: the open failed)
        public int StopAtEnd;           // +0x14 1: the end stops (else the movie loops)
        public int Paused;              // +0x18
        public double StartTime;        // +0x1c appSeconds of the start (moved on by a pause)
        public double PauseTime;        // +0x24 appSeconds of the pause
        public UEALAudio.Sound Sound;   // +0x2c the soundtrack USound (transient), null when none
        public readonly string Path;    // the file BinkOpen got (log only)
        public bool SkipBlack;          // NOT ORIGINAL (the intro skip): the next RenderMovie gives a zeroed surface (SkipEndsWait)

        UEHp3Movie(UEBinkVideo bink, int useSound, string path) { Bink = bink; UseSound = useSound; Path = path; }

        // The platform clock: appSeconds() = rdtsc * GSecondsPerCycle + 16777216.0 (inlined in Play [0x1045a2b0..]; the
        // thunk FUN_103f0c90 elsewhere). A check may replace it.
        public static Func<double> AppSeconds = () => System.Diagnostics.Stopwatch.GetTimestamp() / (double)System.Diagnostics.Stopwatch.Frequency + 16777216.0;

        // UMovie +0x2c (FMovie*), per UMovie object
        static readonly ConditionalWeakTable<UEObject, UEHp3Movie> Of = new();
        public static UEHp3Movie Get(UEObject movie) => movie is not null && Of.TryGetValue(movie, out var m) ? m : null;
        internal static void Set(UEObject movie, UEHp3Movie m) { Of.Remove(movie); if (m is not null) Of.Add(movie, m); }

        // Original: Engine.dll ??0FBinkMovie@@QAE@VFString@@H@Z [HP3 thunk 0x1030af92, body 0x10459f60]
        // (via D3DDrv's FUN_10021de0, which then sets its own vtable). FMovie part: +8 = 0, +0xc = UseSound; +0x14 = +0x18 = 0;
        // +0x10 = BinkOpen(appToAnsi(path), 0); +0x2c = 0; when UseSound and Engine->Audio (+0x54): GetWavSoundTrack into a
        // TArray<BYTE>, then a USound of the transient package, NAME_None, constructed USound(Data, FileType "WAV").
        static UEHp3Movie Open(string path, int useSound, UEHp3Level lvl)
        {
            string file = UEInstallPath.File(path);
            UEBinkVideo bink = null;
            byte[] bik = null;
            if (file is not null) { bik = System.IO.File.ReadAllBytes(file); bink = new UEBinkVideo(bik, path); }   // BinkOpen: NULL when the file does not open
            var m = new UEHp3Movie(bink, useSound, path);
            if (useSound != 0 && lvl?.Audio is { } audio && bink is not null)
            {
                byte[] wav = GetWavSoundTrack(bik, bink, path);
                m.Sound = audio.MovieSound(path, wav);
            }
            return m;
        }

        // Original: Engine.dll ?GetWavSoundTrack@FBinkMovie@@UAEHAAV?$TArray@E@@@Z [HP3 thunk 0x10308459, body 0x10459750]
        // BinkOpenTrack(bink, 0); a 0x2c-byte header, then BinkGetTrackData per frame (Frames of them, BinkNextFrame after each;
        // the whole track, as UEBinkAudio.Decompress(bik, -1) gives it, PROVEN by tools/hp3/bink_video_judge.py's audio rows):
        // "RIFF", size - 8, "WAVE", "fmt ", 16, PCM 1, channels, rate, rate * (bits >> 3) * channels, (bits >> 3) * channels, bits,
        // "data", the data size. A movie without an audio track: BinkOpenTrack's NULL is read through in the original (not
        // shipped with UseSound: every shipped Play passes UseSound true, and only the 256x256 / 128x128 movies have no track,
        // which no UMovie plays) - refused here.
        static byte[] GetWavSoundTrack(byte[] bik, UEBinkVideo bink, string what)
        {
            if (bink.Tracks == 0) throw new NotSupportedException($"FBinkMovie::GetWavSoundTrack {what}: no audio track (BinkOpenTrack NULL is read through in the original)");
            var pcm = UEBinkAudio.Decompress(bik, -1, what);
            int bits = pcm.Bits, ch = pcm.Channels, rate = pcm.Rate;
            var w = new byte[0x2c + pcm.Data.Length];
            void U32(int at, uint v) => BitConverter.TryWriteBytes(new Span<byte>(w, at, 4), v);
            void U16(int at, ushort v) => BitConverter.TryWriteBytes(new Span<byte>(w, at, 2), v);
            U32(0, 0x46464952); U32(4, (uint)(w.Length - 8)); U32(8, 0x45564157); U32(12, 0x20746d66); U32(16, 0x10);
            U16(20, 1); U16(22, (ushort)ch); U32(24, (uint)rate); U32(28, (uint)((bits >> 3) * ch * rate));
            U16(32, (ushort)((bits >> 3) * ch)); U16(34, (ushort)bits); U32(36, 0x61746164); U32(40, (uint)pcm.Data.Length);
            Buffer.BlockCopy(pcm.Data, 0, w, 0x2c, pcm.Data.Length);
            return w;
        }

        // Original: Engine.dll ??1FBinkMovie@@UAE@XZ [HP3 thunk 0x103013a7, body 0x10458700]: BinkClose; +0x2c = 0 (the sound is
        // not stopped here).
        void Delete() => Sound = null;

        // Original: Engine.dll ?Play@FBinkMovie@@UAEHH@Z [HP3 thunk 0x1030a042, body 0x1045a130]
        // With a handle: BinkGoto(1) unless at frame 1, BinkDoFrame; +8 = 1; +0x14 = !Loop; IsPaused -> Pause(0); with a sound,
        // Engine->Audio->PlaySound(None, 0, Sound, (0,0,0), 1.0, 1600.0, 1.0, 0x10, 0, 0) (vtable +0x84); StartTime = appSeconds.
        // Returns whether there is a handle.
        public bool Play(bool loop, UEHp3Level lvl)
        {
            if (Bink is null) return false;
            if (Bink.Frame != 1) Bink.GotoFirst();
            Bink.DoFrame();
            Playing = 1;
            StopAtEnd = loop ? 0 : 1;
            if (Paused != 0) Pause(false);
            if (Sound is not null && lvl?.Audio is { } audio) audio.Device.PlaySound3(0, 0, Sound, default, 1f, 1600f, 1f, 0x10, 0f, 0f);
            StartTime = AppSeconds();
            return true;
        }

        // Original: Engine.dll ?Pause@FBinkMovie@@UAEXH@Z [HP3 thunk 0x10309a39, body 0x10458750]
        // BinkPause(handle, b) (the decoder's frames do not depend on it); not paused: a pause notes appSeconds (+0x24); paused:
        // an unpause moves StartTime on by the paused span; then +0x18 = b.
        public void Pause(bool b)
        {
            if (Paused == 0) { if (b) PauseTime = AppSeconds(); }
            else if (!b) StartTime = AppSeconds() - PauseTime + StartTime;
            Paused = b ? 1 : 0;
        }

        // Original: Engine.dll ?StopNow@FBinkMovie@@UAEXXZ [HP3 thunk 0x103014ec, body 0x1045a2f0]
        // +8 = 0; with a handle: a sound is stopped (Engine->Audio->StopSound(None, Sound), vtable +0x88) and dropped; BinkPause(1).
        public void StopNow(UEHp3Level lvl)
        {
            Playing = 0;
            if (Bink is null) return;
            if (Sound is not null)
            {
                if (lvl?.Audio is { } audio) audio.Device.StopSound3(0, Sound);
                Sound = null;
            }
        }

        // Original: Engine.dll ?FrameRate@FBinkMovie@@UAEMXZ [HP3 thunk 0x10308a6c, body 0x104588b0]: fps num / fps den (x87
        // fild of the two unsigned ints, fdivp); 0 handle: the float at 0x1065202c.
        double FrameRate() => (double)Bink.FpsNum / Bink.FpsDen;

        // Original: Engine.dll ?PreRender@FBinkMovie@@UAEXPAXHH@Z [HP3 thunk 0x10306172, body 0x104595e0]
        // target = ftol(FrameRate * (appSeconds - StartTime)) + 1 (unsigned compares): past the last frame - a looping movie
        // restarts (StartTime = appSeconds, BinkGoto(1), BinkDoFrame), else StopNow and UMovie::eventMovieEnded; otherwise
        // BinkNextFrame + BinkDoFrame until the handle's frame reaches target (every frame is decoded, none skipped).
        public void PreRender(UEInterpreter interp, UEHp3Level lvl)
        {
            if (Bink is null) return;
            double now = AppSeconds();
            uint target = unchecked((uint)(int)(FrameRate() * (now - StartTime)) + 1u);
            if ((uint)Bink.Frames < target)
            {
                if (StopAtEnd == 0) { StartTime = AppSeconds(); Bink.GotoFirst(); Bink.DoFrame(); return; }
                StopNow(lvl);
                MovieEnded(interp, Owner);
                return;
            }
            while ((uint)Bink.Frame < target) { Bink.NextFrame(); Bink.DoFrame(); }
        }

        // PreRender(data, 0, 0) (vtable +0x24), then with the FMovie playing, data and a handle: BinkCopyToBuffer(handle, data,
        // Width * 4, Height, 0, 0, 5) - BINKSURFACE32 without BINKCOPYALL: only the 16x16 cells the last BinkDoFrame wrote.
        // UMovieTexture::ConstantTimeTick passes Mips(0)'s bytes (UE2MovieTextures).
        // Original: Engine.dll ?RenderToRGBAArray@FBinkMovie@@UAEXPAE@Z [HP3 thunk 0x1030c24d, body 0x10458840]
        public void RenderToRGBAArray(byte[] data, UEInterpreter interp, UEHp3Level lvl)
        {
            PreRender(interp, lvl);
            if (Playing != 0 && data is not null && Bink is not null) Bink.CopyToBuffer(data, Bink.Width * 4, false);
        }

        // Original: Engine.dll ?eventMovieEnded@UMovie@@QAEXXZ [HP3 thunk 0x1030a22c, body 0x1033e270]
        // ProcessEvent(FindFunctionChecked('MovieEnded'), NULL).
        static void MovieEnded(UEInterpreter interp, UEObject movie)
        {
            if (movie is null || movie.Destroyed || !UEInterpreter.IsProbing(movie, "MovieEnded")) return;
            var fn = interp.FindEventFunction(movie, "MovieEnded") ?? throw new InvalidOperationException("UMovie::eventMovieEnded: FindFunctionChecked('MovieEnded') failed");
            interp.Invoke(movie, fn);
        }

        // ---- the intro skip (NOT ORIGINAL) ----------------------------------------------------------------------------------
        // Author 2026-12-12 (DECISIONS "HP3: the intro movies skip by key", improvement, not original): Enter, Escape, Space and
        // the left mouse button skip a HUD movie. The shipped ini binds KWHeroController's exec StopMoviePlayback to no key; the
        // port issues that exec when one of these keys goes down (UEHp3Map.CauseInputEvent, after the key's own processing).
        // The exec is `KWHud(PlayerController(Level.PlayerHeroActor.Controller).myHUD).Movie.StopNow()` (HP3 KWGame.u bytecode),
        // so the gate is that movie's FMovie playing: a stopped or ended movie is never stopped again (StopNow would raise
        // MovieEnded a second time). Story cutscenes (KWCutScene) and in-world MovieTextures are not the HUD's movie: untouched.
        // The pad's A is not here: the HP3 port has no joystick path (UseJoystick False, UpdateInput's joystick block unported).
        static int[] skipKeys;
        public static bool IsSkipKey(int key)
        {
            skipKeys ??= new[] { "Enter", "Escape", "Space", "LeftMouse" }.Select(n => UEInput.KeyIndex(n) is int k and >= 0 ? k
                : throw new InvalidOperationException($"HP3 movie skip: EInputKey has no {n}")).ToArray();
            return Array.IndexOf(skipKeys, key) >= 0;
        }
        public static bool SkippableMoviePlays(UEObject levelInfo)
            => levelInfo?.GetProp("PlayerHeroActor") is UEObject hero && hero.GetProp("Controller") is UEObject pc
               && pc.GetProp("myHUD") is UEObject hud && hud.GetProp("Movie") is UEObject movie && Get(movie) is { Playing: not 0 };

        // Author 2026-12-13 (DECISIONS "HP3: a skipped intro logo also ends its wait", improvement, not original): HP_Preamble's
        // HPScriptedSequence waits fixed timers (0.3 s, eag; 3.2 s, wb; 6.68 s, GotoMenu; eag_*.bik lasts 3.2 s, wb_*.bik 9.72 s),
        // so a skipped logo left the rest of its wait on screen: the frame under the movie. The skip also makes the pending
        // ACTION_WaitForTimer of every ScriptedController due (TimerCounter = TimerRate): the level's next AActor::UpdateTimers
        // calls its Timer, and state Scripting's Timer completes the action (CompleteWhenTimer) by the script's own path.
        public static bool EndTimerWaits(IEnumerable<UEObject> actors)
        {
            bool ended = false;
            foreach (UEObject a in actors)
                if (a is { Destroyed: false } && UEInterpreter.ClassIsA(a.Class, "ScriptedController") && a.TimerRate > 0f
                    && a.GetProp("CurrentAction") is UEObject act && UEInterpreter.ClassIsA(act.Class, "ACTION_WaitForTimer"))
                { a.TimerCounter = a.TimerRate; ended = true; }
            return ended;
        }

        // Author 2026-12-13 (DECISIONS "HP3: a skipped intro logo hands over without the menu's frame", improvement, not original):
        // a skip that ended a wait leaves one tick whose frame has no movie - the Timer completes the action in that tick's
        // UpdateTimers, the sequence's next action (the next logo's trigger, GotoMenu) runs in the next tick's state code - so the
        // level under the logos (the main menu's background) showed for a frame, kept on screen while the next logo opens. That
        // frame gets the zeroed back buffer RenderToNative gives a playing movie's frame. A skip that ended no wait (the menu is
        // already up under the WB logo) shows the frame under it at once.
        public static void SkipEndsWait(UEObject levelInfo)
        {
            if (levelInfo?.GetProp("PlayerHeroActor") is UEObject hero && hero.GetProp("Controller") is UEObject pc
                && pc.GetProp("myHUD") is UEObject hud && hud.GetProp("Movie") is UEObject movie && Get(movie) is { } m)
                m.SkipBlack = true;
        }

        // ---- natives -------------------------------------------------------------------------------------------------------
        public static readonly string[] NativeNames = { "Play", "Pause", "IsPaused", "StopNow", "StopAtEnd", "IsPlaying", "GetWidth", "GetHeight" };

        public static void Register(Action<int, string, UENativeHandler> pair, UEHp3Level lvl)
        {
            static UEObject Self(UEFrame f) => f.Context ?? f.Object;
            static bool Bool(object[] a, int i) => a.Length > i && UEInterpreter.ToBool(a[i]);
            // (string MovieFilename, bool UseSound, bool LoopMovie) and a fourth, int, P_GET_INT_OPTX(30) that the script
            // declaration does not have (it always reads EX_EndFunctionParms: 30). The old FMovie is deleted (vtable +0); the
            // codec from Right(4).Caps(): ".BIK" 0, ".ROQ" 1, else 2; with Engine->GRenDev (+0x58): GRenDev->GetNewMovie(codec,
            // "..\Movies\" + name, UseSound, 30) (vtable +0xb0) into +0x2c; when made: FMovie->Owner (+4) = this, FMovie->Play(Loop).
            // Original: Engine.dll ?execPlay@UMovie@@QAEXAAUFFrame@@QAX@Z [HP3 thunk 0x10305e11, body 0x10459bb0]
            pair(0, "Play", (interp, frame, args) =>
            {
                UEObject self = Self(frame);
                string name = args.Length > 0 ? args[0] as string ?? args[0]?.ToString() ?? "" : "";
                bool useSound = Bool(args, 1), loop = Bool(args, 2);
                Get(self)?.Delete();
                Set(self, null);
                string ext = name.Length >= 4 ? name.Substring(name.Length - 4).ToUpperInvariant() : name.ToUpperInvariant();
                int codec = ext == ".BIK" ? 0 : ext == ".ROQ" ? 1 : 2;
                UEHp3Movie m = GetNewMovie(codec, name, useSound ? 1 : 0, lvl);
                Set(self, m);
                if (m is not null) { m.Owner = self; m.Play(loop, lvl); }
                return null;
            });
            // Original: Engine.dll ?execPause@UMovie@@QAEXAAUFFrame@@QAX@Z [HP3 thunk 0x1030a169, body 0x10458ca0]
            pair(0, "Pause", (interp, frame, args) => { Get(Self(frame))?.Pause(Bool(args, 0)); return null; });
            // Original: Engine.dll ?execIsPaused@UMovie@@QAEXAAUFFrame@@QAX@Z [HP3 thunk 0x103077c0, body 0x10458dd0]
            pair(0, "IsPaused", (interp, frame, args) => UEInterpreter.Box(Get(Self(frame)) is { Paused: not 0 }));
            // FMovie->StopNow (vtable +0x10), then eventMovieEnded's ProcessEvent - only when there is an FMovie.
            // Original: Engine.dll ?execStopNow@UMovie@@QAEXAAUFFrame@@QAX@Z [HP3 thunk 0x1030aa1a, body 0x10458ef0]
            pair(0, "StopNow", (interp, frame, args) =>
            {
                UEObject self = Self(frame);
                if (Get(self) is { } m) { m.StopNow(lvl); MovieEnded(interp, self); }
                return null;
            });
            // Original: Engine.dll ?execStopAtEnd@UMovie@@QAEXAAUFFrame@@QAX@Z [HP3 thunk 0x10303341, body 0x10459030]
            // -> ?StopAtEnd@FBinkMovie@@UAEXXZ [HP3 0x104587e0]: +0x14 = 1
            pair(0, "StopAtEnd", (interp, frame, args) => { if (Get(Self(frame)) is { } m) m.StopAtEnd = 1; return null; });
            // no FMovie: the result is not written (the caller's zeroed return value)
            // Original: Engine.dll ?execIsPlaying@UMovie@@QAEXAAUFFrame@@QAX@Z [HP3 thunk 0x10306ed3, body 0x10459140]
            pair(0, "IsPlaying", (interp, frame, args) => UEInterpreter.Box(Get(Self(frame)) is { Playing: not 0 }));
            // Original: Engine.dll ?execGetWidth@UMovie@@QAEXAAUFFrame@@QAX@Z [HP3 thunk 0x1030d495, body 0x10459260]
            // -> ?GetWidth@FBinkMovie@@UAEHXZ [HP3 0x10458800]: the handle's width, 0 without one
            pair(0, "GetWidth", (interp, frame, args) => Get(Self(frame)) is { } m ? m.Bink?.Width ?? 0 : 0);
            // Original: Engine.dll ?execGetHeight@UMovie@@QAEXAAUFFrame@@QAX@Z [HP3 thunk 0x103019d3, body 0x10459380]
            // -> ?GetHeight@FBinkMovie@@UAEHXZ [HP3 0x10458820]
            pair(0, "GetHeight", (interp, frame, args) => Get(Self(frame)) is { } m ? m.Bink?.Height ?? 0 : 0);
        }

        // GRenDev->GetNewMovie. Engine's URenderDevice body [HP3 0x1031d430] returns NULL (UNullRenderDevice keeps it: vtable
        // 0x10669510 +0xb0); D3DDrv's: codec 0 -> its FBinkMovie(path, UseSound), 1 -> FRoQMovie (not shipped: no .roq file,
        // refused), else NULL. The path is relative to the process directory (System).
        // Original: D3DDrv.dll ?GetNewMovie@UD3DRenderDevice@@UAEPAVFMovie@@W4ECodecType@@VFString@@HH@Z [HP3 thunk 0x10001267, body 0x10011690]
        internal static UEHp3Movie GetNewMovie(int codec, string name, int useSound, UEHp3Level lvl)
        {
            string dev = UEHp3ActorNatives.RenderDevice ?? throw new NotSupportedException("HP3 UMovie::execPlay: the run's RenderDevice is not set");
            if (dev.Equals("Engine.NullRenderDevice", StringComparison.OrdinalIgnoreCase)) return null;
            if (!dev.Equals("D3DDrv.D3DRenderDevice", StringComparison.OrdinalIgnoreCase))
                throw new NotSupportedException($"HP3 UMovie::execPlay with RenderDevice={dev}: that device's GetNewMovie is not read");
            if (codec == 1) throw new NotSupportedException($"HP3 UMovie::execPlay {name}: a RoQ movie (FRoQMovie is not ported; none is shipped)");
            if (codec != 0) return null;
            string system = UELocalization.SystemDir ?? throw new InvalidOperationException("HP3 UMovie::execPlay: no System directory (UELocalization.SystemDir)");
            string path = System.IO.Path.Combine(system, "..", "Movies", name.Replace('\\', System.IO.Path.DirectorySeparatorChar));
            return Open(path, useSound, lvl);
        }

        // AHUD's C++ constructor, its movie part (GIsEditor 0): HUD.Movie (+0x47c) = StaticConstructObject(UMovie, transient
        // package), its FMovie 0; HUD.TextureMovie (+0x49c) = StaticConstructObject(UMovieTexture, transient package) - whose
        // constructor [HP3 0x1045a770] sets Movie (+0xcc) 0 and Format (+0x3c) 5 - and TextureMovie.Movie = another UMovie.
        // Original: Engine.dll ??0AHUD@@QAE@XZ [HP3 thunk 0x1030cec8, body 0x104ddb40]: the StaticConstructObject calls after the FStringNoInit members
        public static void ConstructHud(UEObject hud, UEInterpreter interp)
        {
            var reg = HP1.Core.UEClassRegistry.Shared;
            UELib.Core.UClass movieCls = reg.Find("Engine", "Movie") ?? throw new InvalidOperationException("AHUD::AHUD: no Engine.Movie class");
            UELib.Core.UClass texCls = reg.Find("Engine", "MovieTexture") ?? throw new InvalidOperationException("AHUD::AHUD: no Engine.MovieTexture class");
            hud.Props["Movie"] = interp.NewObject(movieCls, null, null);
            UEObject tex = interp.NewObject(texCls, null, null);
            hud.Props["TextureMovie"] = tex;
            if (tex is not null)
            {
                tex.Props["Format"] = (byte)5;
                tex.Props["Movie"] = interp.NewObject(movieCls, null, null);
            }
        }

        // UGameEngine::Draw [HP3 0x104182b2..0x104182bb]: after the viewport's Unlock, Viewport->RenDev->RenderMovie(Viewport).
        // D3DDrv's body: Viewport->Actor (+0x34) -> myHUD (+0x6d8) -> Movie (+0x47c) -> FMovie (+0x2c) playing: the render target
        // (GetRenderTarget; failure logged, nothing drawn) and FMovie->RenderToNative(surface, HUD MoviePosX (+0x480), MoviePosY
        // (+0x484)). Returns the whole back buffer as X8R8G8B8 rows (width x height x 4 bytes) when the movie replaced it, else null.
        // Original: D3DDrv.dll ?RenderMovie@UD3DRenderDevice@@UAEXPAVUViewport@@@Z [HP3 thunk 0x100015af, body 0x10014c80]
        public static byte[] RenderMovie(UEObject viewportActor, int width, int height, UEInterpreter interp, UEHp3Level lvl)
        {
            string dev = UEHp3ActorNatives.RenderDevice;
            if (dev is null || !dev.Equals("D3DDrv.D3DRenderDevice", StringComparison.OrdinalIgnoreCase)) return null;   // URenderDevice's RenderMovie: nothing
            if (viewportActor?.GetProp("myHUD") is not UEObject hud || hud.GetProp("Movie") is not UEObject movie || Get(movie) is not { } m) return null;
            if (m.Playing == 0)
            {
                if (!m.SkipBlack) return null;
                m.SkipBlack = false;   // NOT ORIGINAL (SkipEndsWait): the skip's frame, black
                return new byte[width * height * 4];
            }
            return m.RenderToNative(width, height, UEValue.ToInt(hud.GetProp("MoviePosX")), UEValue.ToInt(hud.GetProp("MoviePosY")), interp, lvl);
        }

        // NOT ORIGINAL (DECISIONS 2026-12-12 "HP3 display"): where a w x h movie surface goes on a frameW x frameH frame - the
        // largest rect of the surface's aspect, centred (the frame's size: the whole frame).
        public static (int X, int Y, int W, int H) FitRect(int w, int h, int frameW, int frameH)
        {
            if (w == frameW && h == frameH) return (0, 0, frameW, frameH);
            int rw = frameW, rh = (int)((long)frameW * h / w);
            if (rh > frameH) { rh = frameH; rw = (int)((long)frameH * w / h); }
            return ((frameW - rw) / 2, (frameH - rh) / 2, rw, rh);
        }

        // D3DDrv's FBinkMovie::RenderToNative(surface, x, y) [HP3 D3DDrv 0x100243b0]: Engine's FBinkMovie::PreRender first; then
        // with a handle, playing and a surface: the surface's desc; x == -1 -> (SurfaceWidth - MovieWidth) >> 1 (unsigned), y ==
        // -1 likewise with the heights; LockRect (failure logged); the whole surface zeroed (pitch x height bytes); when the movie
        // fits (width and height each <= the surface's), BinkCopyToBuffer(handle, bits, pitch, MovieHeight, x, y,
        // BINKCOPYALL | (Format == D3DFMT_X8R8G8B8 ? 5 : 10)); UnlockRect. The port's back buffer is X8R8G8B8 (type 5; the 16-bit
        // copy, type 10, is not ported - a 16-bit display mode has no port).
        // Original: not exported: D3DDrv FUN_100243b0 [HP3 0x100243b0] (vtable 0x10079dc8 +0x2c; found by the BinkCopyToBuffer import call at 0x100244e1)
        byte[] RenderToNative(int width, int height, int x, int y, UEInterpreter interp, UEHp3Level lvl)
        {
            PreRender(interp, lvl);
            if (Bink is null || Playing == 0) return null;
            if (x == -1) x = (int)((uint)(width - Bink.Width) >> 1);
            if (y == -1) y = (int)((uint)(height - Bink.Height) >> 1);
            var surface = new byte[width * height * 4];
            if (Bink.Width <= width && Bink.Height <= height)
            {
                if (x < 0 || y < 0 || x + Bink.Width > width || y + Bink.Height > height)
                    throw new NotSupportedException($"HP3 RenderToNative {Path}: a movie position ({x},{y}) that leaves the {width}x{height} surface (BinkCopyToBuffer writes outside it)");
                var rows = new byte[Bink.Width * Bink.Height * 4];
                Bink.CopyToBuffer(rows, Bink.Width * 4, true);
                for (int r = 0; r < Bink.Height; r++) Buffer.BlockCopy(rows, r * Bink.Width * 4, surface, ((y + r) * width + x) * 4, Bink.Width * 4);
            }
            return surface;
        }
    }
}
