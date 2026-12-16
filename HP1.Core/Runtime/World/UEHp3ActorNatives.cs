// HP3 (D-93, stage 2): actor and engine script natives of the boot census — execLog, ALevelInfo::execIsSoftwareRendering,
// APlayerController::execSetViewTarget, AActor::execMakeNoise / execRadiusActors, UParticleEmitter::execTrigger, the two
// execConsoleCommand, AActor::execGetRenderBoundingSphere, execSetSkinColor / execSetOpacity — ported
// from the HP3 Core.dll / Engine.dll disassembly with the matching decompiles.
// Report: the stage notes (wf_actornat.md). Judges: tools/hp3/actornat_judge.py, tools/hp3/sphere_judge.py.
using System;
using System.Collections.Generic;
using System.Linq;
using HP1.UEScript.Render;
using FSphere = HP1.Core.FSphere;
using UE2SkeletalMeshInstance = HP1.Core.UE2SkeletalMeshInstance;
using UE2VertMeshInstance = HP1.Core.UE2VertMeshInstance;
using IUE2MeshInstance = HP1.Core.IUE2MeshInstance;
using Vector3 = HP1.UEScript.UEVector;

namespace HP1.UEScript
{
    // appCreateBitmap [HP3 Core] for UViewport::Exec SHOT: the file name Core decides at the Exec (the static index), the bytes the
    // frontend writes from the frame's pixels (a pure function of them).
    public static class UEHp3Shot
    {
        static int next = -1;   // DAT_1019d2ec (initially -1)

        // Original: Core.dll ?appCreateBitmap@@YAHPBGHHPAKPAVFFileManager@@@Z [HP3 Core 0x10134a10], its naming part
        // The first call: the first i in 0..0xffff whose "<Pattern>%05i.bmp" FileSize is negative (no file); later calls the static
        // index. The index after the name is kept (+1); a name whose file exists: return 0, nothing written. null: nothing written.
        // dir: where the file goes (the original's current directory, System; the port never writes the install: see UEHp3Map.Shot).
        public static string NextName(string dir, string pattern)
        {
            string Name(int i) => System.IO.Path.Combine(dir, $"{pattern}{i:D5}.bmp");
            int i = next;
            if (i == -1)
                for (i = 0; i < 0x10000 && System.IO.File.Exists(Name(i)); i++) { }
            if (i == 0x10000) throw new NotSupportedException($"appCreateBitmap: {pattern}00000..65535.bmp all exist (the original then names {pattern}-0001)");
            next = i + 1;
            return System.IO.File.Exists(Name(i)) ? null : Name(i);
        }

        // appCreateBitmap's file [0x10134a8a..0x10134b3d]: BITMAPFILEHEADER (0x4d42, size w*h*3 + 0x36, 0, 0, offset 0x36), then
        // BITMAPINFOHEADER (0x28, w, h, planes 1, 24 bits, BI_RGB, w*h*3, 0, 0, 0, 0), then the rows from the last up, each pixel
        // the first 3 bytes of its FColor (B, G, R) with no row padding. rgba: the frame's rows from the top, R G B A bytes
        // (ReadPixels' FColor of the X8R8G8B8 back buffer).
        public static byte[] Bitmap(byte[] rgba, int w, int h)
        {
            if (rgba.Length != w * h * 4) throw new ArgumentException($"appCreateBitmap: {rgba.Length} bytes for {w}x{h}");
            var b = new byte[0x36 + w * h * 3];
            void W16(int at, int v) { b[at] = (byte)v; b[at + 1] = (byte)(v >> 8); }
            void W32(int at, int v) { W16(at, v); W16(at + 2, v >> 16); }
            W16(0, 0x4d42); W32(2, w * h * 3 + 0x36); W32(10, 0x36);
            W32(14, 0x28); W32(18, w); W32(22, h); W16(26, 1); W16(28, 0x18); W32(34, w * h * 3);
            int o = 0x36;
            for (int y = h - 1; y >= 0; y--)
                for (int x = 0; x < w; x++)
                {
                    int p = (y * w + x) * 4;
                    b[o++] = rgba[p + 2]; b[o++] = rgba[p + 1]; b[o++] = rgba[p];
                }
            return b;
        }
    }

    public static class UEHp3ActorNatives
    {
        public static readonly string[] NativeNames = { "Log", "IsSoftwareRendering", "SetViewTarget", "MakeNoise", "RadiusActors", "Trigger", "ConsoleCommand", "GetRenderBoundingSphere", "SetSkinColor", "SetOpacity", "StopFeedbackEffect", "ClientTravel", "PlayFeedbackEffect", "Warn", "Kill", "PlayerCanSeeMe" };

        // GRenDev's class: UGameEngine::Init [HP3 0x1041b7f4..0x1041b862] StaticLoadClass("ini:Engine.Engine.RenderDevice") of the
        // run's ini (GIsClient). The boot sets it from the ini it runs with.
        public static string RenderDevice;

        public static void Register(Action<int, string, UENativeHandler> pair, UEHp3Level level, UEHp3LevelTick ticker)
        {
            static UEObject Self(UEFrame f) => f.Context ?? f.Object;
            UEHp3World W() => level.World ?? throw new NotSupportedException("HP3 level: no collision world (the loader makes it)");

            // Original: Core.dll ?execLog@UObject@@QAEXAAUFFrame@@QAX@Z [HP3 0x1012a900]
            // GLog->Logf(Tag (default NAME_ScriptLog 0x302), "%s", S): the log file only, nothing the game reads.
            pair(231, "Log", (interp, frame, args) =>
            {
                string tag = args.Length > 1 && args[1] is { } t && !UEHp3Level.NameEq(t, "None") ? t.ToString() : "ScriptLog";
                HP1.Core.UETrace.Log($"{tag}: {(args.Length > 0 ? args[0]?.ToString() : "")}");
                return null;
            });

            // Original: Engine.dll ?execIsSoftwareRendering@ALevelInfo@@QAEXAAUFFrame@@QAX@Z [HP3 0x104d3590]
            // -> XLevel vtable +0xe4: ?IsSoftwareRendering@ULevel@@UAEHXZ [HP3 0x1043ae10]: Engine (+0x44) NULL -> 0 (with a GError
            // line); Engine->GRenDev (+0x58) NULL -> 0; else GRenDev vtable +0xa8. The devices whose +0xa8 slot is read:
            // D3DDrv's UD3DRenderDevice (vtable 0x10078020, slot 0x100780c8 -> ?IsSoftwareRendering@UD3DRenderDevice@@UAEHXZ thunk
            // 0x100013b1 -> 0x100021e0 `xor eax, eax; ret`) and Engine's UNullRenderDevice (vtable 0x10669510, slot 0x106695b8 ->
            // [HP3 0x103d6500] `xor eax, eax; ret`): both 0. Any other device (PixoDrv, OpenGLDrv: shipped but commented out in
            // Default.ini) is not read here and stops.
            pair(0, "IsSoftwareRendering", (interp, frame, args) =>
            {
                string dev = RenderDevice ?? throw new NotSupportedException("HP3 IsSoftwareRendering: the run's RenderDevice is not set");
                if (dev.Equals("D3DDrv.D3DRenderDevice", StringComparison.OrdinalIgnoreCase) || dev.Equals("Engine.NullRenderDevice", StringComparison.OrdinalIgnoreCase))
                    return UEInterpreter.Box(false);
                throw new NotSupportedException($"HP3 IsSoftwareRendering with RenderDevice={dev}: that device's IsSoftwareRendering (vtable +0xa8) is not read");
            });

            // Original: Engine.dll ?execSetViewTarget@APlayerController@@QAEXAAUFFrame@@QAX@Z [HP3 0x104016f0]
            pair(0, "SetViewTarget", (interp, frame, args) =>
            {
                var pc = (UEHp3PlayerControllerActor)level.Views.Octree(Self(frame));
                SetViewTarget(W(), pc, level.Views.Octree(args.Length > 0 ? args[0] as UEObject : null));
                return null;
            });

            // Original: Engine.dll ?execConsoleCommand@AActor@@QAEXAAUFFrame@@QAX@Z [HP3 0x104d2ef0]
            // Original: Engine.dll ?execConsoleCommand@APlayerController@@QAEXAAUFFrame@@QAX@Z [HP3 0x103fd600]
            // Both: Result = the text an FStringOutputDevice (vtable 0x1066b724) collects from an Exec of the command — the
            // actor's XLevel->Engine (+0x44, FExec at +0x2c: UGameEngine::Exec); the player controller's Player (+0x574, FExec at
            // +0x30: UWindowsViewport::Exec) when it has one, else the engine.
            // Original: Engine.dll ?execConsoleCommand@UInteraction@@QAEXAAUFFrame@@QAX@Z [HP3 thunk 0x1030aad8, body 0x1042c480]
            // Original: Engine.dll ?Exec@UInteractionMaster@@QAEHPBGAAVFOutputDevice@@@Z [HP3 0x1042cde0]
            // Interaction.ConsoleCommand (bool): no Master (+0x34): a GWarn line, the result left false; else Master->Exec(S, the
            // output device of ViewportOwner (+0x30) or of the Master's Client's first viewport): Client (+0x2c) with no Viewports
            // (+0x34) -> 0, else Viewports(0)'s FExec (+0x30) UWindowsViewport::Exec, its taken flag the result.
            pair(0, "ConsoleCommand", (interp, frame, args) =>
            {
                UEObject self = Self(frame);
                string cmd = args.Length > 0 ? args[0]?.ToString() ?? "" : "";
                // an unported route is the unported-native stop (counted, the Result left empty)
                try
                {
                    if (UEHp3View.IsA(self, "Interaction"))
                    {
                        if (self.GetProp("Master") is not UEObject master) { HP1.Core.UETrace.Log("Attempt to execute a console command for an interaction without a master"); return UEInterpreter.Box(false); }
                        if ((master.GetProp("Client") as UEObject)?.GetProp(UE2GuiViewport.ClientViewports) is not List<object> { Count: > 0 } vps) return UEInterpreter.Box(false);
                        return UEInterpreter.Box(ViewportExec(interp, level, vps[0] as UEObject ?? throw new NotSupportedException("UInteractionMaster::Exec: Viewports(0) is null"), cmd) != null);
                    }
                    if (UEHp3View.IsA(self, "PlayerController") && self.GetProp("Player") is UEObject)
                        return ViewportExec(interp, level, self.GetProp("Player") as UEObject, cmd) ?? "";
                    return EngineExec(interp, level, cmd);
                }
                catch (NotSupportedException e)
                {
                    interp.Natives.OnUnknownNative(0, "ConsoleCommand: " + e.Message, self.Class?.Name);
                    return UEHp3View.IsA(self, "Interaction") ? UEInterpreter.Box(false) : "";
                }
            });

            // Original: Engine.dll ?execStopFeedbackEffect@AActor@@QAEXAAUFFrame@@QAX@Z [HP3 0x104d2250]
            // (optional string EffectName, unset: "@#$%!" = every effect): a non-empty name goes to FUN_1054d0b0 [HP3 0x1054d0b0],
            // CImmProject::Stop(name, or NULL for "@#$%!") on the Immersion force-feedback project DAT_10957970, only when it
            // exists. Only FUN_1054d1d0 [HP3 0x1054d1d0] makes it, after CImmDevice::CreateDevice (IFC23.DLL) found a TouchSense
            // force-feedback device; HPEngine drives no such device, so the project is NULL and the call does nothing (the
            // original on a PC without one). PlayerController.Destroyed calls it on the window's close.
            pair(567, "StopFeedbackEffect", (interp, frame, args) => null);

            // Original: Engine.dll ?execClientTravel@APlayerController@@QAEXAAUFFrame@@QAX@Z [HP3 0x104d3160]
            // (URL, TravelType, bItems): with a Player (+0x574) the PreClientTravel event, then XLevel->Engine->SetClientTravel(Player,
            // URL, bItems, TravelType) (UGameEngine::SetClientTravel [HP3 0x104189e0]: the viewport's TravelURL +300, TravelType
            // +0x128, bTravelItems +0x138; UEHp3Travel takes them in the next engine tick). The port's one viewport is the Player.
            pair(0, "ClientTravel", (interp, frame, args) =>
            {
                UEObject self = Self(frame);
                if (self.GetProp("Player") is not UEObject) return null;
                UELifecycle.CallEventArgs(interp, self, "PreClientTravel", Array.Empty<object>());
                (level.SetClientTravel ?? throw new NotSupportedException("HP3 ClientTravel: the host set no SetClientTravel"))(
                    args[0]?.ToString() ?? "", args.Length > 2 && UEInterpreter.ToBool(args[2]), UEInterpreter.ToInt(args[1]));
                return null;
            });

            // Original: Engine.dll ?execPlayFeedbackEffect@AActor@@QAEXAAUFFrame@@QAX@Z [HP3 0x104d2110]
            // (string EffectName): its ANSI copy goes to FUN_1054d080 [HP3 0x1054d080], CImmProject::Start(name, 0x80000000, 0, 0)
            // on DAT_10957970 only when that project exists — the same NULL project as StopFeedbackEffect's: nothing happens.
            pair(566, "PlayFeedbackEffect", (interp, frame, args) => null);

            // Original: Core.dll ?execWarn@UObject@@QAEXAAUFFrame@@QAX@Z [HP3 0x1012aa00]
            // Stack.Logf("%s", S) [0x1012aa7d]: FFrame::Serialize [HP3 0x101210d0] writes "<Object full name> (<Node full name>:<code
            // offset>) <S>" to GLog under NAME_ScriptWarning (0x301), or to GError (fatal) when the command line had -STRICT
            // (ParseParam "STRICT" [HP3 0x10139061] -> 0x101a6a7c). The port's runs never pass -STRICT: a log line, nothing the game reads.
            pair(232, "Warn", (interp, frame, args) =>
            {
                UEObject self = Self(frame);
                HP1.Core.UETrace.Log($"ScriptWarning: {self?.Class?.Name} {self?.GetProp("Name")} ({frame.Func?.Name}) {(args.Length > 0 ? args[0]?.ToString() : "")}");
                return null;
            });

            // Original: Engine.dll ?execKill@AEmitter@@QAEXAAUFFrame@@QAX@Z [HP3 0x10468e00]
            // P_FINISH, then this->Kill() through the vtable (+0x1a4) [0x10468e2c]: AEmitter's slot [HP3 vtable 0x1065c1f8 + 0x1a4 ->
            // 0x10304a7f -> 0x10468f70] (UE2Emitter.Kill); no other native class overrides Kill.
            pair(0, "Kill", (interp, frame, args) =>
            {
                Render.UE2EmitterViews.Emitter(Self(frame)).Kill();
                return null;
            });

            var noise = new NoiseHost(level, ticker);
            // Original: Engine.dll ?execMakeNoise@AActor@@QAEXAAUFFrame@@QAX@Z [HP3 0x10471120]
            pair(512, "MakeNoise", (interp, frame, args) =>
            {
                UEHp3Noise.MakeNoise(noise, level.Views.Octree(Self(frame)), UEInterpreter.AsFloat(args[0]));
                return null;
            });

            // Original: Engine.dll ?execSetSkinColor@AActor@@QAEXAAUFFrame@@QAX@Z [HP3 0x104d9ea0]
            // Four bytes, each defaulting to the member it replaces: SkinColorModifier (+0x378) = (B: the third, G: the second,
            // R: the first, A: the fourth) as one dword, bUseSkinColorMod (+0x374 bit 0x10) set, then CheckColorModifier.
            pair(2006, "SetSkinColor", (interp, frame, args) =>
            {
                UEObject self = Self(frame);
                UEObject c = SkinColor(self);
                c.Props["R"] = ArgByte(args, 0, c, "R"); c.Props["G"] = ArgByte(args, 1, c, "G");
                c.Props["B"] = ArgByte(args, 2, c, "B"); c.Props["A"] = ArgByte(args, 3, c, "A");
                self.Props["bUseSkinColorMod"] = true;
                try { CheckColorModifier(self, interp, level); }
                catch (NotSupportedException e) { interp.Natives.OnUnknownNative(0, "SetSkinColor: " + e.Message, self.Class?.Name); }
                return null;
            });
            // Original: Engine.dll ?execSetOpacity@AActor@@QAEXAAUFFrame@@QAX@Z [HP3 0x104d2880]
            pair(2000, "SetOpacity", (interp, frame, args) =>
            {
                UEObject self = Self(frame);
                try { SetOpacity(self, args.Length > 0 && args[0] is not null ? UEValue.AsFloat(args[0]) : 0f, interp, level); }
                catch (NotSupportedException e) { interp.Natives.OnUnknownNative(0, "SetOpacity: " + e.Message, self.Class?.Name); }
                return null;
            });

            // Original: Engine.dll ?execGetRenderBoundingSphere@AActor@@QAEXAAUFFrame@@QAX@Z [HP3 0x104d9b40]
            // The matrix: DrawType (+0x42) DT_Mesh with a Mesh (+0xb8) -> Mesh->MeshGetInstance(this) (vtable +0x94) ->MeshToWorld
            // (+0x128); else LocalToWorld (vtable +0xb4). The sphere: GetPrimitive (vtable +0xc4) ->GetRenderBoundingSphere(this)
            // (+0x78); then FSphere::TransformBy (Sphere.TransformBy). An unported primitive or mesh is the unported-native stop.
            pair(0, "GetRenderBoundingSphere", (interp, frame, args) =>
            {
                UEObject self = Self(frame);
                try
                {
                    FSphere s = RenderBoundingSphere(level.Views.Octree(self), interp);
                    var r = new UEObject(UEPropLayout.ForStructName("Sphere")) { IsStruct = true };
                    r.Props["X"] = s.X; r.Props["Y"] = s.Y; r.Props["Z"] = s.Z; r.Props["W"] = s.W;
                    return r;
                }
                catch (NotSupportedException e) { interp.Natives.OnUnknownNative(0, "GetRenderBoundingSphere: " + e.Message, self.Class?.Name); return null; }
            });

            // Original: Engine.dll ?execRadiusActors@AActor@@QAEXAAUFFrame@@QAX@Z [HP3 0x104d8270]
            // (BaseClass (None: Actor), out Actor, Radius, optional Loc = Location): XLevel->Actors from index 0, each non-null
            // IsA(BaseClass) with SizeSquared(A.Location - Loc) (the components stored to floats; the register value) strictly below
            // (Radius + A.CollisionRadius)^2 (the sum stored to a float, the square in the register: `fcompp; test ah, 0x41; jne`).
            pair(310, "RadiusActors", (interp, frame, args) =>
            {
                UEObject self = Self(frame);
                UELib.Core.UClass cls = (args.Length > 0 ? args[0] as UELib.Core.UClass : null) ?? HP1.Core.UEClassRegistry.Shared.Find("Engine", "Actor");
                float radius = UEInterpreter.AsFloat(args[2]);
                Vector3 loc = args.Length > 3 && args[3] is not null ? UEInterpreter.AsVector3(args[3]) : UEInterpreter.AsVector3(self.GetProp("Location"));
                interp.PendingIterator = new UEHp3Level.Walk(() => level.Actors.Count, i => level.Actors[i], 0, cls, a => InRadius(level.Views.Octree(a), loc, radius));
                return null;
            });

            // Original: Engine.dll ?execTrigger@UParticleEmitter@@QAEXAAUFFrame@@QAX@Z [HP3 0x104641d0] (the body: UE2ParticleEmitter.Trigger)
            // The draw (SpawnOnTriggerRange, Reset's ranges) is the game's one rand(); the view reaches it through Env, which
            // PostLoad (the loaded objects) and AEmitter.Tick give. An emitter InitProperties made at the spawn from a class
            // default (the instanced Emitters, StaticConstructObject with the loaded object as template: never PostLoaded, in
            // the original too) is triggered before its actor's first tick (SalamanderBase.PreBeginPlay -> Freeze ->
            // SetActive): it gets the level's emitter world here. A loaded class-default object without one (created outside
            // the linker replay, no PostLoad draws) stays the unported-native stop.
            pair(0, "Trigger", (interp, frame, args) =>
            {
                UEObject self = Self(frame);
                Render.UE2ParticleEmitter e = Render.UE2EmitterViews.Particle(self);
                if (e.Env is null && Render.UE2EmitterViews.IsLoadedSubobject(self)) { interp.Natives.OnUnknownNative(0, "ParticleEmitter.Trigger(an emitter never PostLoaded)", self.Class?.Name); return null; }
                e.Env ??= ticker.EmitterWorld ?? throw new InvalidOperationException("HP3 ParticleEmitter.Trigger: the level has no emitter world");
                e.Trigger();
                return null;
            });

            // Original: Engine.dll ?execPlayerCanSeeMe@AActor@@QAEXAAUFFrame@@QAX@Z [HP3 thunk 0x10302eeb, body 0x10474be0]
            pair(532, "PlayerCanSeeMe", (interp, frame, args) =>
            {
                UEObject self = Self(frame);
                byte netMode = UEHp3View.B(self.GetProp("Level") as UEObject ?? throw new NotSupportedException("AActor::execPlayerCanSeeMe of an actor without a Level"), K_NetMode);
                return UEInterpreter.Box(PlayerCanSeeMe(netMode, level.TimeSeconds, UEValue.AsFloat(self.GetProp("LastRenderTime"))));
            });
        }

        static readonly int K_NetMode = UEHp3View.Key("NetMode");

        // execPlayerCanSeeMe's body [HP3 0x10474c2e..0x10474ce5]: Level (+0x9c) NetMode (+0x5b4) NM_Standalone (0) or NM_Client (3):
        // XLevel (+0xa0) TimeSeconds (+0xd4, a double) minus LastRenderTime (+0xbc, a float) below 1.0 (qword [0x1066c0f8]):
        // `fld [+0xbc]; fsubr qword [+0xd4]; fcomp qword; test ah, 5; jnp` (unordered: false; the FPU at 53-bit precision, as a
        // C# double subtraction). Any other NetMode walks Level->ControllerList (+0x600, next +0x420) for a player controller's
        // TestCanSeeMe: a network game, not the shipped standalone one.
        public static bool PlayerCanSeeMe(byte netMode, double levelTime, float lastRenderTime)
        {
            if (netMode != 0 && netMode != 3)
                throw new NotSupportedException($"AActor::execPlayerCanSeeMe with NetMode {netMode}: the ControllerList / TestCanSeeMe walk is not ported");
            return levelTime - lastRenderTime < 1.0;
        }

        // ── ConsoleCommand: the Exec chains ─────────────────────────────────────────────────────────────────────────────
        // The words each executor of the chain parses (ParseCommand: leading blanks skipped, case-insensitive, the word not
        // followed by [A-Za-z0-9]), from the HP3 disassembly (no judge: ConsoleCommand is PORTED/ACTIVATED; DIR of USystem::Exec
        // [Core 0x101554e0] is not in the list yet). A word the port does not answer stops loudly, naming the executor; a command no executor
        // takes leaves the output empty (Result "").
        // GIsServer && !GIsClient words (SAY) and the NetMode == NM_Client SET/SUMMON test of UGameEngine::Exec do not run in a
        // standalone game.
        internal static readonly (string Exec, string[] Words)[] EngineChainBeforeScript =
        {
            // Original: Engine.dll ?Exec@UGameEngine@@UAEHPBGAAVFOutputDevice@@@Z [HP3 0x10419c00]
            ("UGameEngine::Exec", new[] { "OPEN", "START", "SERVERTRAVEL", "DISCONNECT", "RECONNECT", "EXIT", "QUIT", "GETCURRENTTICKRATE",
                                          "GETMAXTICKRATE", "GSPYLITE", "SAVEGAME", "COPYSAVEDGAME", "CANCEL", "SOUND_REBOOT" }),
            // Original: Engine.dll ?Exec@ULevel@@UAEHPBGAAVFOutputDevice@@@Z [HP3 0x1043e720] (NetDriver +0x40, DemoRecDriver +0x8c:
            // none standalone), its tail not exported: FUN_103cdca0 [HP3 0x103cdca0] (KExecCommand, the Karma words)
            ("ULevel::Exec", new[] { "DEMOREC", "DEMOPLAY", "SHOWEXTENTLINECHECK", "SHOWLINECHECK", "SHOWPOINTCHECK", "KDRAW", "KSTEP", "KSTOP", "KSAFETIME" }),
        };
        internal static readonly (string Exec, string[] Words)[] EngineChainAfterScript =
        {
            // Original: Engine.dll ?Exec@UEngine@@UAEHPBGAAVFOutputDevice@@@Z [HP3 0x10409660]: GSys, UObject::StaticExec, GCache, GExec,
            // Client, Audio, GStatGraph, then its own words
            // Original: Core.dll ?Exec@USystem@@UAEHPBGAAVFOutputDevice@@@Z [HP3 0x101554e0]
            ("USystem::Exec", new[] { "MEMSTAT", "CONFIGHASH", "EXIT", "QUIT", "RELAUNCH", "DEBUG" }),
            // Original: Core.dll ?StaticExec@UObject@@SAHPBGAAVFOutputDevice@@@Z [HP3 0x10148bb0] (GET is answered: StaticGet)
            ("UObject::StaticExec", new[] { "MEM", "DUMPNATIVES", "GET", "SET", "OBJ", "GTIME" }),
            // Original: Core.dll ?Exec@FMemCache@@QAEHPBGAAVFOutputDevice@@@Z [HP3 0x1011a0a0]
            ("FMemCache::Exec", new[] { "DUMPCACHE" }),
            // GExec: hppoa.exe's exec hook, not exported: FUN_1090c660 [HP3 hppoa 0x1090c660] (GExec = &DAT_1095f264 in WinMain)
            ("GExec", new[] { "SHOWLOG", "HardwareRenderer", "SoftwareRenderer", "TakeFocus", "EditDefault", "CopyActor", "EditActor",
                              "CopyToClipboard", "HideLog", "Preferences" }),
            // Original: WinDrv.dll ?Exec@UWindowsClient@@UAEHPBGAAVFOutputDevice@@@Z [HP3 WinDrv 0x11101750] -> Engine.dll ?Exec@UClient@@UAEHPBGAAVFOutputDevice@@@Z [HP3 0x103f02f0]
            ("UClient::Exec", new[] { "BRIGHTNESS", "CONTRAST", "GAMMA" }),
            // Original: ALAudio.dll ?Exec@UALAudioSubsystem@@UAEHPBGAAVFOutputDevice@@@Z [HP3 ALAudio 0x100083f0]
            // (ENABLESOUND / DISABLESOUND / PAUSESOUNDS / UNPAUSESOUNDS / SETVOLUMES / STOPSOUNDS are answered: AudioExec)
            ("UALAudioSubsystem::Exec", new[] { "PAUSESOUNDS", "UNPAUSESOUNDS", "STOPSOUNDS", "WEAPONRADIUS", "ROLLOFF", "ENABLESOUND",
                                                "DISABLESOUND", "LISTSOUNDS", "SETVOLUMES" }),
            // Original: Engine.dll ?Exec@FStatGraph@@QAEHPBGAAVFOutputDevice@@@Z [HP3 0x10506e10]
            ("FStatGraph::Exec", new[] { "GRAPH", "BARGRAPH" }),
            ("UEngine::Exec", new[] { "FLUSH", "STAT", "CRACKURL" }),
        };
        // The viewport chain: UWindowsViewport::Exec [HP3 WinDrv 0x11107bb0] calls UViewport::Exec [HP3 0x103f20a0] first, which
        // asks Input (+0x70, UInput::Exec: its words, then the [Engine.Input] key aliases: InputAliases) and RenDev (+0x74,
        // UD3DRenderDevice::Exec) before its own words (ISFULLSCREEN, GETPING answered; ViewportOwnWords stop), then the
        // Console's ScriptConsoleExec and UPlayer::Exec [HP3 0x1048bc30]; then UWindowsViewport's own words.
        internal static readonly (string Exec, string[] Words)[] ViewportChain =
        {
            // Original: Engine.dll ?Exec@UInput@@UAEHPBGAAVFOutputDevice@@@Z [HP3 0x1042aae0]
            ("UInput::Exec", new[] { "BUTTON", "PULSE", "TOGGLE", "AXIS", "COUNT", "KEYNAME", "LOCALIZEDKEYNAME", "KEYBINDING" }),
            // Original: D3DDrv.dll ?Exec@UD3DRenderDevice@@UAEHPBGAAVFOutputDevice@@@Z [HP3 D3DDrv 0x10012700]
            ("UD3DRenderDevice::Exec", new[] { "DUMPRESOURCEHASH", "FIRSTCOLOREDMIP", "NEARCLIP", "D3DRESOURCES", "SUPPORTEDRESOLUTION" }),
        };
        // UViewport::Exec's top-level words after GETPING [HP3 0x103f218b..0x103f2d0e] (REND and SHOW parse their sub-words
        // only after matching); a command none takes goes on at 0x103f2d48
        static readonly (string Exec, string[] Words)[] ViewportOwnWords =
        {
            ("UViewport::Exec", new[] { "INJECT", "NETSPEED", "LANSPEED", "SHOWALL", "REPORT", "SHOT", "SHOWACTORS", "HIDEACTORS", "RMODE",
                                        "REND", "SHOW", "CINEMATICS", "CINEMATICSRATIO", "FIXEDVISIBILITY", "TOGGLEREFRAST", "EXEC" }),
        };
        // Original: WinDrv.dll ?Exec@UWindowsViewport@@UAEHPBGAAVFOutputDevice@@@Z [HP3 WinDrv 0x11107bb0]: its words before
        // GETCURRENTRES, and after it (SETMOUSE is parsed only when TEMPSETRES is not)
        static readonly (string Exec, string[] Words)[] WindowsViewportWords =
        {
            ("UWindowsViewport::Exec", new[] { "GETSYSTEMLANGUAGE", "ENDFULLSCREEN", "TOGGLEFULLSCREEN", "TOGGLEIME" }),
        };
        static readonly (string Exec, string[] Words)[] WindowsViewportWordsAfter =
        {
            ("UWindowsViewport::Exec", new[] { "GETCURRENTCOLORDEPTH", "GETCOLORDEPTHS", "GETCURRENTRENDERDEVICE", "SETRES", "TEMPSETRES", "SETMOUSE" }),
        };

        // The run's System ini (GConfig GetString: the value, null when absent) and its user ini's [Engine.Input] alias names
        // (UInput's 40 Aliases, FName at +4 of each 0x10 entry). The host sets both from the ini files it runs with.
        public static Func<string, string, string> SystemIni;
        public static string[] InputAliases;
        // UWindowsViewport::IsFullscreen [HP3 WinDrv 0x111036c0]: the viewport's +0x1ac & 1, the BLIT_Fullscreen the window was
        // opened with; the host derives it from its run's ini (HeadlessHp3Level.BootMap: StartupFullscreen) (null: the host
        // gives none, ISFULLSCREEN stops).
        public static Func<bool> ViewportFullscreen;
        // UWindowsViewport::Exec TOGGLEFULLSCREEN (true) / ENDFULLSCREEN (false) on the game viewport (UEHp3Boot.Load binds it to
        // the map's UEHp3Map.ToggleFullscreen / EndFullscreen); the desktop's bit depth (D3D Init's GetDeviceCaps(BITSPIXEL),
        // +0x46c4: a platform input the host gives; null: a windowed SetRes stops).
        internal static Action<bool> WindowModeExec;
        internal static Action<string> SetResExec;   // UWindowsViewport::Exec SETRES on the game viewport (UEHp3Map.SetResExec)
        internal static Action ShotExec;   // UViewport::Exec SHOT on the game viewport (UEHp3Map.Shot)
        internal static Action<string> TempSetResExec;   // UWindowsViewport::Exec TEMPSETRES on the game viewport (UEHp3Map.TempSetResExec)
        internal static Action RenDevFlush;   // the game viewport's RenDev->Flush (UEHp3Map.RenDevFlush); null: no client
        public static Func<int> DesktopBits;
        // The desktop's size in pixels (a platform input the host gives; null: none - a hidden check run). NOT ORIGINAL (DECISIONS
        // 2026-12-12 "HP3 display"): a fullscreen viewport takes it instead of the asked mode (UEHp3Boot.ViewportSizeFor).
        public static Func<(int W, int H)> DesktopSize;

        static bool Word(string cmd, string w) => UEConsoleCommand.ParseCommand(cmd, w, out _);
        static bool Run(Action a) { a(); return true; }

        static void StopOnWords((string Exec, string[] Words)[] chain, string cmd, Func<string, bool> answered = null)
        {
            foreach (var (exec, words) in chain)
            {
                foreach (string w in words)
                    if (Word(cmd, w))
                    {
                        if (answered?.Invoke(w) == true) return;
                        throw new NotSupportedException($"HP3 ConsoleCommand(\"{cmd}\"): {exec} takes {w}, not ported");
                    }
            }
        }

        // Original: WinDrv.dll ?Exec@UWindowsViewport@@UAEHPBGAAVFOutputDevice@@@Z [HP3 WinDrv 0x11107bb0]
        // Original: Engine.dll ?Exec@UViewport@@UAEHPBGAAVFOutputDevice@@@Z [HP3 0x103f20a0]
        // Original: Engine.dll ?Exec@UPlayer@@UAEHPBGAAVFOutputDevice@@@Z [HP3 0x1048bc30]
        // viewport: the PlayerController's Player (UViewport; SizeX / SizeY are the window's, set by the frame owner's host). Returns the
        // output device's text of a taken line, null when no executor took it (UWindowsViewport::Exec returned 0).
        internal static string ViewportExec(UEInterpreter interp, UEHp3Level level, UEObject viewport, string cmd)
        {
            // UViewport::Exec [0x103f20a0]: Input (+0x70) first: UInput::Exec with IST_None (no key event: Action / Delta are 0)
            if (level.Input is UEInput input)
            {
                var ar = new System.Text.StringBuilder();
                if (input.ExecOutsideKeyEvent(interp, viewport.GetProp("Actor") as UEObject, cmd, l => ar.Append(l))) return ar.ToString();
            }
            else
            {
                StopOnWords(ViewportChain[..1], cmd);
                int pos = 0;
                string token = UEExecChain.ParseToken(cmd, ref pos, 0x100, useEscape: false);
                if (token.Length > 0 && Array.Exists(InputAliases ?? throw new NotSupportedException("HP3 ConsoleCommand: the host did not set InputAliases"),
                        a => string.Equals(a, token, StringComparison.OrdinalIgnoreCase)))
                    throw new NotSupportedException($"HP3 ConsoleCommand(\"{cmd}\"): UInput::Exec runs the key alias {token}, and the level has no UInput");
            }
            return ViewportExecAfterInput(interp, level, viewport, cmd);
        }

        // UViewport::Exec after its Input (RenDev, its own words), then the console, UPlayer::Exec and UWindowsViewport's words: where
        // a line a key binding passes on goes (UInput::ExecInputCommands -> Viewport->Exec, whose Input step UEInput ran already).
        internal static string ViewportExecAfterInput(UEInterpreter interp, UEHp3Level level, UEObject viewport, string cmd)
        {
            string r = ViewportExecUpToPlayer(cmd);
            if (r != null) return r;
            UEObject actor = viewport.GetProp("Actor") as UEObject;
            UEObject executor = actor?.GetProp("Pawn") as UEObject;
            // [0x103f2d48]: Console (+0x38) vtable +0x54 ScriptConsoleExec(Cmd, Ar, Actor->Pawn)
            if (ScriptConsoleExec(interp, viewport.GetProp("Console") as UEObject, cmd, executor)) return "";
            // UPlayer::Exec [0x1048bc30]: no Actor (+0x34) -> 0; the first executor that takes the line ends it
            if (actor is UEObject pc)
            {
                // XLevel (+0xa0) vtable +0x8c: ULevel::Exec [HP3 0x1043e720] (ULevel vtable 0x10665318)
                StopOnWords(EngineChainBeforeScript[1..], cmd);
                // ScriptConsoleExec (vtable +0x54, the executor Actor->Pawn) of Level->Game (+0x9c, +0x5f4), myHUD (+0x6d8),
                // CheatManager (+0x814), the controller, PlayerInput (+0x81c), Pawn (+0x3f8, itself the executor),
                // Pawn->Weapon (+0x4b4), Pawn->SelectedItem (+0x4bc)
                if (ScriptConsoleExec(interp, (pc.GetProp("Level") as UEObject)?.GetProp("Game") as UEObject, cmd, executor)
                    || ScriptConsoleExec(interp, pc.GetProp("myHUD") as UEObject, cmd, executor)
                    || ScriptConsoleExec(interp, pc.GetProp("CheatManager") as UEObject, cmd, executor)
                    || ScriptConsoleExec(interp, pc, cmd, executor)
                    || ScriptConsoleExec(interp, pc.GetProp("PlayerInput") as UEObject, cmd, executor))
                    return "";
                if (pc.GetProp("Pawn") is UEObject pawn
                    && (ScriptConsoleExec(interp, pawn, cmd, pawn)
                        || ScriptConsoleExec(interp, pawn.GetProp("Weapon") as UEObject, cmd, pawn)
                        || ScriptConsoleExec(interp, pawn.GetProp("SelectedItem") as UEObject, cmd, pawn)))
                    return "";
                // XLevel->Engine (+0x44) FExec (+0x2c): UGameEngine::Exec; of its words only GET, EN/DISABLESOUND and EXIT/QUIT answer
                string e = EngineExec(interp, level, cmd);
                if (Word(cmd, "GET") || Word(cmd, "SET") || Word(cmd, "FLUSH") || Word(cmd, "ENABLESOUND") || Word(cmd, "DISABLESOUND") || Word(cmd, "EXIT") || Word(cmd, "QUIT")) return e;
            }
            // TOGGLEIME [0x11107cff..]: the IME work runs only with +0x1b8 set, and UWindowsViewport::OpenWindow ends with +0x1b8 = 0
            // [HP3 WinDrv 0x11107204] (no writer sets it again): taken (return 1), nothing done, nothing logged to Ar.
            // ENDFULLSCREEN [0x11107ca8..]: only a fullscreen viewport (+0x1ac & 1) EndFullscreen's; TOGGLEFULLSCREEN: ToggleFullscreen
            StopOnWords(WindowsViewportWords, cmd, w => w == "TOGGLEIME"
                || (w is "ENDFULLSCREEN" or "TOGGLEFULLSCREEN"
                    && Run(() => (WindowModeExec ?? throw new NotSupportedException($"HP3 ConsoleCommand(\"{cmd}\"): no game viewport window"))(w == "TOGGLEFULLSCREEN"))));
            // GETCURRENTRES: Logf("%ix%i" (0x11153de4), SizeX (+0x8c), SizeY (+0x90))
            if (Word(cmd, "GETCURRENTRES"))
            {
                if (viewport.GetProp(UE2GuiViewport.SizeX) is null || viewport.GetProp(UE2GuiViewport.SizeY) is null)
                    throw new NotSupportedException("HP3 ConsoleCommand(\"GETCURRENTRES\"): the viewport has no size (no frame host set SizeX / SizeY)");
                return $"{UEValue.ToInt(viewport.GetProp(UE2GuiViewport.SizeX))}x{UEValue.ToInt(viewport.GetProp(UE2GuiViewport.SizeY))}";
            }
            StopOnWords(WindowsViewportWordsAfter, cmd, w => (w == "SETRES" && UEConsoleCommand.ParseCommand(cmd, "SETRES", out string tail)
                    && Run(() => (SetResExec ?? throw new NotSupportedException($"HP3 ConsoleCommand(\"{cmd}\"): no game viewport window"))(tail)))
                || (w == "TEMPSETRES" && UEConsoleCommand.ParseCommand(cmd, "TEMPSETRES", out string ttail)
                    && Run(() => (TempSetResExec ?? throw new NotSupportedException($"HP3 ConsoleCommand(\"{cmd}\"): no game viewport window"))(ttail))));
            return null;   // no executor took it: return 0 (null: not taken), the Result stays empty
        }

        // Original: Core.dll ?ScriptConsoleExec@UObject@@UAEHPBGAAVFOutputDevice@@PAV1@@Z [HP3 0x10140d80]: ParseToken(0x40, escape); the
        // function of that name in the state, then the class; a UFunction (ClassCastFlags) with FUNC_Exec (+0x84 & 0x200) runs
        // with the parsed parameters (the first object parameter the executor is a kind of gets the executor): HP1's body
        // (UEExecChain.ScriptConsoleExec, the same 0x40 token); else 0. A parameter that does not parse is Logged to the output
        // device (BadProperty) [0x10140f79..: Logf(Ar, LocalizeError("BadProperty", "Core"), function, property)], and the line
        // is taken. That line is ConsoleCommand's result text, not ported: refused. (CLASS_IsAUFunction is +0x49c & 0x80000.)
        static bool ScriptConsoleExec(UEInterpreter interp, UEObject obj, string cmd, UEObject executor)
            => obj is not null && UEExecChain.ScriptConsoleExec(interp, obj, cmd, executor,
                m => throw new NotSupportedException($"HP3 ConsoleCommand(\"{cmd}\"): ScriptConsoleExec's BadProperty line into the result ({m}), not ported"));

        // UViewport::Exec after Input, up to its own words: the answer, or null when none took the command
        static string ViewportExecUpToPlayer(string cmd)
        {
            string supported = null;
            StopOnWords(ViewportChain[1..], cmd, w => w == "SUPPORTEDRESOLUTION" && (supported = SupportedResolution(cmd)) != null);
            if (supported != null) return supported;
            // ISFULLSCREEN: Log(IsFullscreen() (vtable +0x80) ? "true" (0x107339e4) : "false" (0x107339f0))
            if (Word(cmd, "ISFULLSCREEN"))
                return (ViewportFullscreen ?? throw new NotSupportedException("HP3 ConsoleCommand(\"ISFULLSCREEN\"): the host gives no viewport fullscreen state (UWindowsViewport +0x1ac & 1)"))()
                    ? "true" : "false";
            // GETPING: Logf(Out, L"0" (0x10733a0c))
            if (Word(cmd, "GETPING")) return "0";
            // SHOT [0x103f2584..0x103f25d6]: SizeX * SizeY FColors on GMem, RenDev (+0x74) ReadPixels(this, them) (vtable +0x9c),
            // appCreateBitmap("Shot", SizeX, SizeY, them, GFileManager); taken, nothing logged (UEHp3Map.Shot: Core names the file
            // now, the frontend writes the next frame's pixels there, UE2FinishedFrame.ShotFile)
            if (Word(cmd, "SHOT")) { (ShotExec ?? throw new NotSupportedException("HP3 ConsoleCommand(\"SHOT\"): no game viewport window"))(); return ""; }
            StopOnWords(ViewportOwnWords, cmd);
            return null;
        }

        // The render device's display modes (UD3DRenderDevice +0x4640 / +0x4644, 0x10 per mode: width, height, D3DFORMAT). The
        // port's source is the host display's modes (DECISIONS.md D-93.s9: SDL's fullscreen modes, the SDL pixel format named as
        // its D3DFORMAT); null: the host gives none, SUPPORTEDRESOLUTION stops.
        public static Func<IReadOnlyList<(int Width, int Height, int D3DFormat)>> DisplayModes;

        // The bit depth of a D3DFORMAT [HP3 D3DDrv FUN_10011d20, not exported; called from the SUPPORTEDRESOLUTION loop at
        // UD3DRenderDevice::Exec]: the cases below 0x33 as read; the others are not ported (the host names none of them).
        internal static int D3DFormatBits(int f) => f switch
        {
            0x14 => 24,
            0x15 or 0x16 or 0x1f or 0x22 => 32,
            0x17 or 0x18 or 0x19 or 0x1a or 0x1d or 0x1e or 0x28 => 16,
            0x1b or 0x1c or 0x29 or 0x32 => 8,
            < 0x33 => 0,
            _ => throw new NotSupportedException($"D3D format {f:x}: FUN_10011d20's cases from 0x33 are not ported"),
        };

        // UD3DRenderDevice::Exec SUPPORTEDRESOLUTION [HP3 D3DDrv 0x10012700, branch from ParseCommand 0x100899ec]: Parse "WIDTH=",
        // "HEIGHT=", "BITDEPTH=" (each needed, else the answer stays 0); the first mode with that width and height whose format's
        // bit depth (FUN_10011d20) equals BITDEPTH answers 1; Logf("%i") of the answer; the line is taken.
        // Original: Core.dll ?Parse@@YAHPBG0AAH@Z [HP3 0x10136cd0]: appStrfind (UEValue.AppStrfind), then appAtoi of the tail, 1
        static string SupportedResolution(string cmd)
        {
            UEConsoleCommand.ParseCommand(cmd, "SUPPORTEDRESOLUTION", out string tail);
            static bool ParseInt(string s, string key, out int v)
            {
                int at = UEValue.AppStrfind(s, key);
                v = at < 0 ? 0 : AppAtoi(s[(at + key.Length)..]);
                return at >= 0;
            }
            int answer = 0;
            if (ParseInt(tail, "WIDTH=", out int w) && ParseInt(tail, "HEIGHT=", out int h) && ParseInt(tail, "BITDEPTH=", out int bits))
                foreach (var m in (DisplayModes ?? throw new NotSupportedException($"HP3 ConsoleCommand(\"{cmd}\"): the host gives no display modes"))())
                    if (m.Width == w && m.Height == h && D3DFormatBits(m.D3DFormat) == bits) { answer = 1; break; }
            return answer.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        // Original: Engine.dll ?Exec@UGameEngine@@UAEHPBGAAVFOutputDevice@@@Z [HP3 0x10419c00]
        internal static string EngineExec(UEInterpreter interp, UEHp3Level level, string cmd)
            => EngineExec(cmd, level.Info.GetProp("Game") as UEObject, (game, name) => interp.FindEventFunction(game, name), level.Seam,
                level.Audio is { } au ? w => AudioExec(au.Device, w) : null, level.RequestExit, level.SetClientTravel,
                (cls, prop) => ScriptClassGet(interp, cls, prop), c => UEHp3Settings.StaticSet(c, interp, level),
                // Client->Viewports(0)->Actor: the player controller the viewport is attached to
                c => UEHp3Settings.ClientExec(c, interp, level.Actors.FirstOrDefault(a => a is not null && UEHp3View.IsA(a, "PlayerController") && a.GetProp("Player") is UEObject)));

        // Original: ALAudio.dll ?Exec@UALAudioSubsystem@@UAEHPBGAAVFOutputDevice@@@Z [HP3 ALAudio 0x100083f0], the words the game sends:
        // PAUSESOUNDS -> PauseSounds(true) [0x10008436], UNPAUSESOUNDS -> UnpauseSounds() [0x1000846a], STOPSOUNDS; ENABLESOUND sets +0xf4 (FExec
        // this +0xc8) = 1, DISABLESOUND = 0.
        static void AudioExec(UEALAudio d, string w)
        {
            switch (w)
            {
                case "PAUSESOUNDS": d.PauseSounds3(true); break;
                case "UNPAUSESOUNDS": d.UnpauseSounds3(); break;
                // SETVOLUMES [0x100085d8..0x100085f2]: SetVolumes(), taken
                case "SETVOLUMES": d.SetVolumes3(); break;
                // STOPSOUNDS [0x10008477..0x100084ad]: StopSound(i) for every source without the music flag (+0x48 & 8), taken
                case "STOPSOUNDS": for (int i = 0; i < d.Sources.Length; i++) if ((d.Sources[i].Flags & 8) == 0) d.StopSound3(i); break;
                default: d.SoundEnabled = w == "ENABLESOUND"; break;
            }
        }

        // the chain with its two world reads as arguments (no game in a judge run)
        internal static string EngineExec(string cmd, UEObject game, Func<UEObject, string, UELib.Core.UFunction> findFunction, Action<string> seam,
            Action<string> audioExec = null, Action requestExit = null, Action<string, bool, int> setClientTravel = null,
            Func<UELib.Core.UClass, string, string> scriptGet = null, Func<string, string> set = null, Func<string, bool> clientExec = null)
        {
            string result = "";
            bool exited = false;
            // OPEN [HP3 0x10419c2c..0x10419c84]: with Client and Client->Viewports.Num(): SetClientTravel(Viewports(0), the rest of
            // the line, bItems 0, TRAVEL_Partial) (engine vtable +0xa0); the line is taken (1). No viewport: the START-like Browse
            // branch [0x10419c86] (not ported: the host always has the one viewport).
            if (setClientTravel is not null && UEConsoleCommand.ParseCommand(cmd, "OPEN", out string openTail))
            {
                setClientTravel(openTail, false, UEUrl.Partial);
                return "";
            }
            // EXIT / QUIT [HP3 0x1041a05b..0x1041a081 -> 0x1041a5ad]: GLevel (+0x108 of the FExec) and GPendingLevel (+0x110) each with a
            // NetDriver (+0x40) and a ServerConnection (+0x3c) flush it first (standalone: no net driver, skipped); then
            // Ar.Log("Closing by request") [0x1041a62a] and appRequestExit(0) [0x1041a636]; the line is taken.
            StopOnWords(EngineChainBeforeScript, cmd, w =>
            {
                if (w is not ("EXIT" or "QUIT") || requestExit is null) return false;
                result = "Closing by request";
                requestExit();
                return exited = true;
            });
            if (exited) return result;
            // GLevel->GetLevelInfo()->Game (+0x5f4) vtable +0x54: Core ?ScriptConsoleExec@UObject@@UAEHPBGAAVFOutputDevice@@PAV1@@Z
            // [HP3 0x10140d80]: ParseToken(0x40, escape); the function of that name in the state, then the class (FindFunction);
            // FUNC_Exec (+0x84 & 0x200) -> it runs with the parsed parameters (not ported on this path, a judge run has no VM:
            // stops; through UPlayer::Exec the game's exec functions ran already); else 0
            int pos = 0;
            string token = UEExecChain.ParseToken(cmd, ref pos, 0x40, useEscape: true);
            if (game is not null && token.Length > 0 && findFunction(game, token) is UELib.Core.UFunction f && f.FunctionFlags.HasFlag(UELib.Flags.FunctionFlag.Exec))
                throw new NotSupportedException($"HP3 ConsoleCommand(\"{cmd}\"): {game.Class?.Name}'s exec function {f.Name} (UGameEngine::Exec's ScriptConsoleExec), not ported");
            StopOnWords(EngineChainAfterScript, cmd, w =>
            {
                if (w == "GET") { result = StaticGet(cmd, scriptGet); return true; }
                if (w == "SET" && set is not null) { result = set(cmd); return true; }
                if (w is "BRIGHTNESS" or "CONTRAST" or "GAMMA" && clientExec is not null) return clientExec(cmd);
                // UEngine::Exec FLUSH [HP3 Engine.dll.c:37656]: Flush(1) (UEngine::Flush: GCache and Client->Flush -> each viewport's
                // RenDev->Flush: Core's part is PrecacheOnFlip, UEHp3Map.RenDevFlush), Log("Flushed engine caches") [0x10736f9c]
                if (w == "FLUSH") { RenDevFlush?.Invoke(); result = "Flushed engine caches"; return true; }
                if (w is "ENABLESOUND" or "DISABLESOUND" or "PAUSESOUNDS" or "UNPAUSESOUNDS" or "SETVOLUMES" or "STOPSOUNDS")
                {
                    // UALAudioSubsystem::Exec (AudioExec; no device: a seam)
                    if (audioExec is not null) audioExec(w);
                    else seam($"UALAudioSubsystem::Exec {w} (no Engine->Audio)");
                    return true;
                }
                return false;
            });
            return result;
        }

        // UClient::StaticConstructor [HP3 Engine ?StaticConstructor@UClient@@QAEXXZ] and UWindowsClient::StaticConstructor [HP3
        // WinDrv ?StaticConstructor@UWindowsClient@@QAEXXZ]: the class's native properties (all CPF_Config), 'i' int, 'b' UBOOL
        // (mask 1), 'f' float, 'e' the ETextureDetail byte.
        internal static readonly (string Name, char Kind)[] WindowsClientProps =
        {
            ("WindowedViewportX", 'i'), ("WindowedViewportY", 'i'), ("FullscreenViewportX", 'i'), ("FullscreenViewportY", 'i'),
            ("Brightness", 'f'), ("Contrast", 'f'), ("Gamma", 'f'), ("CaptureMouse", 'b'),
            ("TextureDetailWorld", 'e'), ("TextureDetailPlayerSkin", 'e'), ("TextureDetailWeaponSkin", 'e'), ("TextureDetailTerrain", 'e'),
            ("TextureDetailInterface", 'e'), ("TextureDetailRenderMap", 'e'), ("TextureDetailLightmap", 'e'),
            ("ScreenFlashes", 'b'), ("NoLighting", 'b'), ("MinDesiredFrameRate", 'f'), ("MinReinstateDetailFrameRate", 'f'),
            ("Decals", 'b'), ("NoDynamicLights", 'b'), ("NoFractalAnim", 'b'), ("Coronas", 'b'), ("DecoLayers", 'b'), ("Projectors", 'b'),
            ("SimpleShadows", 'b'), ("NoShadows", 'b'), ("ReportDynamicUploads", 'b'),
            ("UseJoystick", 'b'), ("StartupFullscreen", 'b'), ("MouseXMultiplier", 'f'), ("MouseYMultiplier", 'f'),
        };

        // Original: Core.dll ?StaticExec@UObject@@SAHPBGAAVFOutputDevice@@@Z [HP3 0x10148bb0], the GET branch: ParseToken(0x100,
        // escape) of the class; StaticFindObject(UClass, ANY_PACKAGE) whose ResolveName [HP3 0x10148440] replaces "ini:Sec.Key"
        // by GConfig GetString(Sec, Key, "System"); ParseToken of the property; FindField; ExportText(0, Temp, Defaults, Defaults)
        // of the class defaults; Log(Temp). Only the client class the shipped scripts ask is held (WinDrv.WindowsClient): its
        // defaults are the zeroed CDO (UClient / UWindowsClient constructors write none of these fields) with LoadConfig of
        // [WinDrv.WindowsClient] over them — UIntProperty::ImportText [HP3 0x1014bfc0] (a leading '-' or digit: appAtoi),
        // UBoolProperty::ImportText [HP3 0x1014e630] ("1", "True", GTrue set; "0", "False", GFalse clear; else unchanged) —
        // exported by UIntProperty::ExportTextItem ("%i") and UBoolProperty::ExportTextItem [HP3 0x1014c1f0] ("True"/"False").
        // The other config classes the shipped scripts GET (the Options page): the native properties of their
        // StaticConstructors (CPF_Config). ALAudio.ALAudioSubsystem [HP3 ALAudio ?StaticConstructor@UALAudioSubsystem@@QAEXXZ,
        // thunk 0x100010c3]; D3DDrv.D3DRenderDevice inherits these bools from URenderDevice [HP3 Engine
        // ?StaticConstructor@URenderDevice@@QAEXXZ]. Their CDO constructors are not read: a key absent from the ini stops.
        // ETextureDetail, the UEnum UClient::StaticConstructor builds (Client +0xb4) [HP3 Engine thunk 0x103097eb, the FName
        // strings 0x10732d78..0x10732df0]
        internal static readonly string[] TextureDetailNames = { "UltraHigh", "VeryHigh", "High", "Higher", "Normal", "Lower", "Low", "VeryLow", "UltraLow" };

        internal static readonly Dictionary<string, (string Name, char Kind)[]> HeldConfigClasses = new(StringComparer.OrdinalIgnoreCase)
        {
            ["ALAudio.ALAudioSubsystem"] = new[]
            {
                ("Use3DSound", 'b'), ("UseEAX", 'b'), ("CompatibilityMode", 'b'), ("UsePrecache", 'b'), ("ReverseStereo", 'b'),
                ("UseDefaultDriver", 'b'), ("Channels", 'i'), ("MaxEAXVersion", 'i'), ("MusicVolume", 'f'), ("SoundVolume", 'f'),
                ("AmbientVolume", 'f'), ("DopplerFactor", 'f'),
            },
            ["D3DDrv.D3DRenderDevice"] = new[]
            {
                ("HighDetailActors", 'b'), ("SuperHighDetailActors", 'b'), ("DetailTextures", 'b'), ("UseCompressedLightmaps", 'b'),
                ("UseStencil", 'b'), ("Use16bit", 'b'), ("Use16bitTextures", 'b'), ("LowQualityTerrain", 'b'), ("SkyboxHack", 'b'),
                // UIntProperty "VendorId" +0x415c / "DeviceId" +0x4160, CPF_Config [HP3 D3DDrv ?StaticConstructor@UD3DRenderDevice@@QAEXXZ,
                // D3DDrv.dll.c:2667-2678]; read by HGame.VideoChangeOK.Execute (VendorID != 4634)
                ("VendorId", 'i'), ("DeviceId", 'i'),
            },
        };
        // Held config keys whose class default is known when the ini has no key: VendorId / DeviceId are written only by the
        // copy constructors [HP3 D3DDrv 0x100037bb..0x100037cd, 0x10003ce7..0x10003cf9] (capstone scan of the .text for +0x415c /
        // +0x4160: no other access) - not by UD3DRenderDevice::UD3DRenderDevice [D3DDrv.dll.c:3086] or its StaticConstructor - so
        // the zero-filled class defaults keep 0. Their only ini writer is the exe's first-run ReadVideoCardSpecifics [HP3
        // hppoa_nocd.exe.c:11736-11744, GConfig SetString of the adapter's PCI ids], which the port does not run (the shipped
        // Default.ini configuration is pinned: hp3_render_seam.md section 2).
        static readonly HashSet<string> ZeroClassDefault = new(StringComparer.OrdinalIgnoreCase) { "D3DDrv.D3DRenderDevice.VendorId", "D3DDrv.D3DRenderDevice.DeviceId" };

        // A script class (StaticFindObject(UClass, ANY_PACKAGE) finds it among the loaded packages): FindField over the class
        // chain, then ExportText(0, Temp, Defaults, Defaults, PPF 1) of the class default object, whose config properties
        // UClass::Serialize's LoadConfig filled (the port's ClassDefaultsBag: defaults, then LoadConfig per class). No such
        // field: "Unrecognized property" is the original's answer, not reached by a shipped GET: loud.
        static string ScriptClassGet(UEInterpreter interp, UELib.Core.UClass cls, string propName)
        {
            UELib.Core.UProperty prop = null; UELib.Core.UClass owner = null;
            for (UELib.Core.UClass c = cls; c is not null && prop is null; c = HP1.Core.UEClassRegistry.Shared.CanonicalSuper(c))
                foreach (UELib.Core.UProperty f in c.EnumerateFields<UELib.Core.UProperty>())
                    if (string.Equals(f.Name?.ToString(), propName, StringComparison.OrdinalIgnoreCase)) { prop = f; owner = c; break; }
            if (prop is null || propName.Length == 0) throw new NotSupportedException($"HP3 GET {cls.Name} {propName}: Unrecognized property (not reached by a shipped GET)");
            object v = interp.ClassDefaultsBag(cls).GetProp(UEObject.PropKey(cls, owner.Name, prop.Name.ToString()));
            if (prop.ArrayDim > 1) v = v is System.Collections.IList l && l.Count > 0 ? l[0] : null;
            string text = UEObjectConfig.ExportTextItem(prop, v, portFlags: 1);
            if (text.Length >= 256) throw new NotSupportedException($"HP3 GET {cls.Name} {propName}: {text.Length} chars overrun StaticExec's 256-TCHAR Temp");
            return text;
        }

        static string StaticGet(string cmd, Func<UELib.Core.UClass, string, string> scriptGet = null)
        {
            UEConsoleCommand.ParseCommand(cmd, "GET", out string tail);
            int pos = 0;
            string clsTok = UEExecChain.ParseToken(tail, ref pos, 0x100, useEscape: true);
            string propTok = UEExecChain.ParseToken(tail, ref pos, 0x100, useEscape: true);
            Func<string, string, string> ini = SystemIni ?? throw new NotSupportedException("HP3 ConsoleCommand GET: the host did not set SystemIni");
            string cls = clsTok;
            if (cls.StartsWith("ini:", StringComparison.OrdinalIgnoreCase))
            {
                int dot = cls.LastIndexOf('.');
                cls = dot > 4 ? ini(cls[4..dot], cls[(dot + 1)..]) : null;
            }
            bool client = string.Equals(cls, "WinDrv.WindowsClient", StringComparison.OrdinalIgnoreCase);
            if (!client && cls is not null && !HeldConfigClasses.ContainsKey(cls) && scriptGet is not null
                && UEObjectConfig.FindClassAnyPackage(cls) is { } scriptClass)
                return scriptGet(scriptClass, propTok);
            if (!client && (cls is null || !HeldConfigClasses.ContainsKey(cls)))
                throw new NotSupportedException($"HP3 ConsoleCommand(\"{cmd}\"): GET of class {cls ?? clsTok} (only WinDrv.WindowsClient's, ALAudio's and D3DDrv's config defaults are held)");
            var props = client ? WindowsClientProps : HeldConfigClasses[cls];
            int k = Array.FindIndex(props, p => string.Equals(p.Name, propTok, StringComparison.OrdinalIgnoreCase));
            if (k < 0) throw new NotSupportedException($"HP3 ConsoleCommand(\"{cmd}\"): {cls} has no held property {propTok}, not ported");
            string v = ini(client ? "WinDrv.WindowsClient" : cls, props[k].Name);
            if (v is null && !client && ZeroClassDefault.Contains(cls + "." + props[k].Name)) v = "0";
            if (v is null && !client)
                throw new NotSupportedException($"HP3 ConsoleCommand(\"{cmd}\"): [{cls}] {props[k].Name} is absent from the ini (the CDO constructor's value is not read)");
            switch (props[k].Kind)
            {
                case 'i':
                    return (v is { Length: > 0 } && (v[0] == '-' || char.IsAsciiDigit(v[0])) ? AppAtoi(v) : 0).ToString(System.Globalization.CultureInfo.InvariantCulture);
                case 'b':
                    string t = v?.Trim() ?? "";
                    return t == "1" || t.Equals("True", StringComparison.OrdinalIgnoreCase) ? "True" : "False";
                case 'f':
                    // UFloatProperty::ImportText [HP3 Core 0x1014c5e0]: appAtof (msvcr70 atof of the ANSI text) stored as a float;
                    // ExportTextItem [HP3 Core 0x1014c530]: appSprintf("%f" [0x101a2374], (double)value)
                    return ((double)(float)AppAtof(v)).ToString("F6", System.Globalization.CultureInfo.InvariantCulture);
                case 'e':
                    {
                        // UByteProperty::ImportText [HP3 Core 0x1014fd80] with an Enum: ReadToken, FName(token, FNAME_Find), the
                        // Enum's Names.FindItem -> the byte; ExportTextItem [HP3 Core 0x1014fca0]: Names(byte) ("(INVALID)" past
                        // Num). An absent key leaves the zeroed CDO byte. The numeric fallback (a digit after the token) is not ported.
                        int idx = 0;
                        if (v is not null)
                        {
                            string tok = v.Trim();
                            idx = Array.FindIndex(TextureDetailNames, n => string.Equals(n, tok, StringComparison.OrdinalIgnoreCase));
                            if (idx < 0) throw new NotSupportedException($"HP3 ConsoleCommand(\"{cmd}\"): [{cls}] {props[k].Name}={v} names no ETextureDetail entry (ImportText's numeric path not ported)");
                        }
                        return TextureDetailNames[idx];
                    }
                default:
                    throw new NotSupportedException($"HP3 ConsoleCommand(\"{cmd}\"): GET of the {props[k].Kind} property {propTok}, its ImportText/ExportText not ported");
            }
        }

        // atof in the "C" locale: leading blanks, a sign, digits with one '.', an exponent; the longest such prefix (none: 0)
        internal static double AppAtof(string s)
        {
            var m = System.Text.RegularExpressions.Regex.Match(s ?? "", @"^[ \t\n\v\f\r]*([+-]?(\d+\.?\d*|\.\d+)([eE][+-]?\d+)?)");
            return m.Success ? double.Parse(m.Groups[1].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture) : 0.0;
        }

        // appAtoi (msvcr70 _wtoi): leading blanks, a sign, the digits
        internal static int AppAtoi(string s)
        {
            int i = 0; while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
            bool neg = i < s.Length && s[i] == '-'; if (i < s.Length && (s[i] == '-' || s[i] == '+')) i++;
            long n = 0; while (i < s.Length && char.IsAsciiDigit(s[i])) n = n * 10 + (s[i++] - '0');
            return (int)(neg ? -n : n);
        }

        static FSphere RenderBoundingSphere(UEOctreeActor a, UEInterpreter interp)
        {
            UEObject o = a.Obj;
            if (UEHp3View.IsA(o, "FluidSurfaceInfo") || UEHp3View.IsA(o, "Projector") || UEHp3View.IsA(o, "TerrainInfo") || UEHp3View.IsA(o, "Brush"))
                throw new NotSupportedException($"the primitive of a {o.Class?.Name} (its own GetPrimitive) is not ported");
            object mesh = o.GetProp("Mesh");
            if (mesh is UELib.Core.UClass) throw new NotSupportedException("Mesh holds a class (loader resolves a mesh reference to a class)");
            // DrawType == DT_Mesh (2) and Mesh set: Mesh->MeshGetInstance(this) and its MeshToWorld; otherwise LocalToWorld
            // [HP3 0x104d9b91..0x104d9bc1]
            // Mesh->MeshGetInstance(this) (vtable +0x94): a USkeletalMesh's or a UVertMesh's instance
            IUE2MeshInstance Inst() => (UEHp3AnimNatives.SkeletalMeshOf(mesh) is { } sk ? (IUE2MeshInstance)UEHp3AnimNatives.MeshGetInstance(o, sk, interp)
                : UEHp3AnimNatives.VertMeshOf(mesh) is { } vm ? UEHp3AnimNatives.MeshGetInstance(o, vm, interp) : null)
                ?? throw new NotSupportedException($"the instance of a Mesh that is neither a SkeletalMesh nor a VertMesh ({mesh})");
            IUE2MeshInstance inst = UEInterpreter.ToInt(o.GetProp("DrawType")) == 2 && mesh is not null ? Inst() : null;
            float[] m = inst switch
            {
                UE2SkeletalMeshInstance sk => sk.MeshToWorldMatrix(sk.Owner.PoseActor),
                UE2VertMeshInstance vi => vi.MeshToWorldMatrix(vi.Owner.PoseActor),
                _ => UEHp3Matrix.LocalToWorld(a),
            };
            // AActor::GetPrimitive [HP3 0x103e27c0] (UEHp3ActorPrimitive.Kind); the engine's UPrimitive (+0x48) and UCollBox (+0x4c)
            // hold UPrimitive's GetRenderBoundingSphere
            FSphere s = UEHp3ActorPrimitive.Kind(o, true, false) switch
            {
                // Original: Engine.dll ?GetRenderBoundingSphere@USkeletalMesh@@UAE?AVFSphere@@PBVAActor@@@Z [HP3 0x104e14c0]
                // -> ?GetRenderBoundingSphere@USkeletalMeshInstance@@UAE?AVFSphere@@PBVAActor@@@Z [HP3 0x104e1540]: GetMesh()'s BoundingSphere (+0x48)
                // Original: Engine.dll ?GetRenderBoundingSphere@UVertMesh@@UAE?AVFSphere@@PBVAActor@@@Z [HP3 thunk 0x10307243, body 0x10547ee0]
                // -> MeshGetInstance(Actor) (vtable +0x94) ->GetRenderBoundingSphere (+0x78): UE2VertMeshInstance.GetRenderBoundingSphere
                UEHp3PrimitiveKind.Mesh => (inst ?? Inst()) switch
                {
                    UE2SkeletalMeshInstance sk => sk.Mesh.BoundingSphere,
                    UE2VertMeshInstance vi => vi.GetRenderBoundingSphere(),
                    var x => throw new NotSupportedException($"GetRenderBoundingSphere of a {x.GetType().Name}"),
                },
                // Original: Engine.dll ?GetRenderBoundingSphere@UStaticMesh@@UAE?AVFSphere@@PBVAActor@@@Z [HP3 0x10508ae0]: BoundingSphere (+0x48)
                UEHp3PrimitiveKind.StaticMesh => (a.Primitive as UEHp3StaticMeshPrimitive ?? throw new NotSupportedException("a StaticMesh the loader gave no primitive")).Mesh.BoundingSphere,
                UEHp3PrimitiveKind.Cylinder or UEHp3PrimitiveKind.CollBox => PrimitiveSphere(a.CollisionRadius, a.CollisionHeight),
                var k => throw new NotSupportedException($"GetRenderBoundingSphere of a {k} primitive is not ported"),
            };
            return TransformBy(s, m);
        }

        // Original: Engine.dll ?GetRenderBoundingSphere@UPrimitive@@UAE?AVFSphere@@PBVAActor@@@Z [HP3 0x1048c790] (an actor given):
        // (0, 0, 0, sqrt(H * H + R * R)): the sum in the register, msvcr70 sqrt (0x109653e8), stored to a float
        internal static FSphere PrimitiveSphere(float radius, float height)
            => new FSphere { W = (float)Math.Sqrt((double)height * height + (double)radius * radius) };

        // Original: Core.dll ?TransformBy@FSphere@@QBE?AV1@ABVFMatrix@@@Z [HP3 0x10109360]
        // The centre: (X, Y, Z, 1) times the rows, each component ((X m[j] + Y m[4+j]) + Z m[8+j]) + m[12+j] in the register, stored.
        // The axes' squared lengths, each ((a2^2 + a1^2) + a0^2) stored to a float: Z (m[8..10]), Y (m[4..6]), X (m[0..2]); the
        // largest by an unsigned compare of the bits (Y kept when Y >= Z, then X when not below); W = appSqrt(that) * W, stored.
        internal static FSphere TransformBy(FSphere s, float[] m)
        {
            float C(int j) => (float)((((double)s.X * m[j] + (double)s.Y * m[4 + j]) + (double)s.Z * m[8 + j]) + m[12 + j]);
            static float Sq(float a0, float a1, float a2) => (float)(((double)a2 * a2 + (double)a1 * a1) + (double)a0 * a0);
            static uint B(float f) => BitConverter.SingleToUInt32Bits(f);
            float z2 = Sq(m[8], m[9], m[10]), y2 = Sq(m[4], m[5], m[6]), x2 = Sq(m[0], m[1], m[2]);
            float mx = B(y2) >= B(z2) ? y2 : z2;
            if (B(x2) >= B(mx)) mx = x2;
            return new FSphere { X = C(0), Y = C(1), Z = C(2), W = (float)(Math.Sqrt(mx) * s.W) };
        }

        // StaticFindObject(class, ANY_PACKAGE, name) over the objects these bodies construct: no shipped package holds a
        // "_TGCM_" or "_TGFB_" object, so the level's own record (UEHp3Level.NamedMadeObjects, refilled by a load) is the whole set.

        static UEObject SkinColor(UEObject self)
        {
            if (self.GetProp("SkinColorModifier") is UEObject c) return c;
            var z = new UEObject(UEPropLayout.ForStructName("Color")) { IsStruct = true };
            self.Props["SkinColorModifier"] = z;
            return z;
        }
        static byte ArgByte(object[] args, int i, UEObject c, string m) => (byte)UEInterpreter.ToInt(i < args.Length && args[i] is not null ? args[i] : c.GetProp(m) ?? 0);
        static UEObject CopyColor(UEObject c)
        {
            var z = new UEObject(UEPropLayout.ForStructName("Color")) { IsStruct = true };
            foreach (string m in new[] { "B", "G", "R", "A" }) z.Props[m] = (byte)UEInterpreter.ToInt(c.GetProp(m) ?? 0);
            return z;
        }

        // StaticConstructObject(class, XLevel->GetOuter(), name, 0x80004) [FUN_103e3470 / FUN_103e3530]: the class defaults
        static UEObject Construct(UEInterpreter interp, UEHp3Level level, string cls, string name)
        {
            UELib.Core.UClass c = HP1.Core.UEClassRegistry.Shared.Find("Engine", cls) ?? throw new NotSupportedException($"class Engine.{cls} not loaded");
            UEObject o = interp.NewObject(c, null, name) ?? throw new NotSupportedException($"{cls} {name}: not constructed");
            o.OuterPath = level.PackageName;
            return level.NamedMadeObjects[name] = o;
        }
        static UEObject Find(UEHp3Level level, string cls, string name)
            => level.NamedMadeObjects.TryGetValue(name, out UEObject o) && UEHp3View.IsA(o, cls) ? o : null;

        static List<object> Skins(UEObject self)
        {
            if (self.GetProp("Skins") is List<object> l) return l;
            if (self.GetProp("Skins") is System.Collections.IList other) { l = new List<object>(other.Cast<object>()); }
            else l = new List<object>();
            self.Props["Skins"] = l;
            return l;
        }
        // a skin as an object: the loader keeps a map actor's references unresolved
        static object Material(UEHp3Level level, object v) => v is null or UEObject ? v : level.World.LoadedObject(v);

        // Original: Engine.dll ?MakeSkins@AActor@@QAEXXZ [HP3 0x103e4880]
        // DT_Mesh (2): the count is Mesh +0x74 (0 without a Mesh); Skins grows to it with Mesh's materials (+0x70) from Skins.Num on.
        // DT_StaticMesh (8) [0x103e48ca..0x103e4918, 0x103e497a..0x103e49cf]: no StaticMesh (+0x44): a GLog line, return; else
        // the count is the mesh's Materials.Num (+0x10c) and each slot i from Skins.Num on gets GetSkin(i) (vtable +0xa4: AActor's
        // in every shipped class, Skins(i) or None, so None past Skins.Num), else Materials[i].Material (+0x108, 0xc each), else
        // CastChecked<UMaterial>(UMaterial's default object)->DefaultMaterial (+0x30). A Lumos on a gargoyle (PortraitPassword_B,
        // tools/hp3/event_sweep.py) reaches it through SetOpacity. Any other DrawType: a GLog line, return.
        static void MakeSkins(UEObject self, UEHp3Level level, UEInterpreter interp)
        {
            int dt = UEInterpreter.ToInt(self.GetProp("DrawType"));
            if (dt == 8)
            {
                if (self.GetProp("StaticMesh") is null) { HP1.Core.UETrace.Log($"AActor::MakeSkins -- no static mesh for {self.GetProp("Name")}"); return; }
                UEHp3StaticMeshPrimitive sm = UEHp3Projectors.StaticMeshOf?.Invoke(self) ?? throw new NotSupportedException("AActor::MakeSkins: the actor's StaticMesh (no loader)");
                List<object> slots = Skins(self);
                for (int i = slots.Count; i < sm.Materials.Length; i++) slots.Add(Material(level, sm.Materials[i] ?? UEHp3StaticMeshPrimitive.DefaultMaterial));
                return;
            }
            if (dt != 2) { HP1.Core.UETrace.Log($"AActor::MakeSkins: DrawType {dt} ({self.GetProp("Name")})"); return; }
            object mesh = self.GetProp("Mesh");
            if (mesh is null) return;
            UEHp3SkeletalMeshAsset sk = mesh is UELib.Core.UClass ? null : UEHp3AnimNatives.SkeletalMeshOf(mesh);
            object[] mats = sk?.Materials ?? throw new NotSupportedException("MakeSkins: a Mesh that is not a loaded SkeletalMesh");
            List<object> skins = Skins(self);
            for (int i = skins.Count; i < mats.Length; i++) skins.Add(Material(level, mats[i]));
        }

        // Original: Engine.dll ?CheckColorModifier@AActor@@QAEXXZ [HP3 0x103e5b10]
        static void CheckColorModifier(UEObject self, UEInterpreter interp, UEHp3Level level)
        {
            if (!UEInterpreter.ToBool(self.GetProp("bUseSkinColorMod"))) return;
            UEObject color = SkinColor(self);
            byte alpha = (byte)UEInterpreter.ToInt(color.GetProp("A") ?? 0);
            if (alpha != 0xff) { SetOpacity(self, (float)(alpha * (double)0.003921569f), interp, level); return; }
            MakeSkins(self, level, interp);
            List<object> skins = Skins(self);
            int n = skins.Count;
            for (int i = 0; i < n; i++)
            {
                object skin = Material(level, skins[i]);
                if (skin is null) continue;
                string name = $"{self.GetProp("Name")}_TGCM_{i}";
                UEObject cm = Find(level, "ColorModifier", name);
                if (cm is null) { cm = Construct(interp, level, "ColorModifier", name); cm.Props["Material"] = skin; }
                skins[i] = cm;
                cm.Props["Color"] = CopyColor(color);
            }
        }

        // Original: Engine.dll ?SetOpacity@AActor@@QAEXM@Z [HP3 0x103e4a60]
        // Per skin i (GetSkin, vtable +0xa4: AActor's in every shipped class, Skins(i) or None): a FinalBlend "<Name>_TGFB_<i>"
        // made on the first call (FrameBufferBlending 2, AlphaTest, AlphaRef 0) holding a ColorModifier "<Name>_TGCM_<i>"
        // (found, or made with Material = the skin; RenderTwoSided off, AlphaBlend on) becomes Skins(i); a found FinalBlend is put
        // back and its Material used when it is a ColorModifier. The modifier's Color = SkinColorModifier, its alpha byte (+0x43)
        // = clamp(appRound(op * 255), 0, 255). ActorRenderData (+0x50, the renderer's; the port's Core has none) ->+0xbc = op < 1;
        // OpacityInitted set.
        internal static void SetOpacity(UEObject self, float op, UEInterpreter interp, UEHp3Level level)
        {
            MakeSkins(self, level, interp);
            List<object> skins = Skins(self);
            int n = skins.Count;
            for (int i = 0; i < n; i++)
            {
                object skin = Material(level, i < skins.Count ? skins[i] : null);
                if (skin is null) continue;
                string fbName = $"{self.GetProp("Name")}_TGFB_{i}", cmName = $"{self.GetProp("Name")}_TGCM_{i}";
                UEObject cm;
                UEObject fb = Find(level, "FinalBlend", fbName);
                if (fb is null)
                {
                    fb = Construct(interp, level, "FinalBlend", fbName);
                    fb.Props["FrameBufferBlending"] = (byte)2;
                    fb.Props["AlphaTest"] = true;
                    fb.Props["AlphaRef"] = (byte)0;
                    cm = Find(level, "ColorModifier", cmName);
                    if (cm is null) { cm = Construct(interp, level, "ColorModifier", cmName); cm.Props["Material"] = skin; }
                    cm.Props["RenderTwoSided"] = false;
                    cm.Props["AlphaBlend"] = true;
                    fb.Props["Material"] = cm;
                    skins[i] = fb;
                }
                else
                {
                    skins[i] = fb;
                    cm = fb.GetProp("Material") is UEObject m && UEHp3View.IsA(m, "ColorModifier") ? m : null;
                }
                if (cm is null) continue;
                UEObject c = CopyColor(SkinColor(self));
                // appRound [Core HP3 0x10118cb0]: (double)f + 0.5 through msvcr70 floor
                int r = (int)Math.Floor((double)(op * 255.0f) + 0.5);
                c.Props["A"] = (byte)(r < 0 ? 0 : r > 254 ? 255 : r);
                cm.Props["Color"] = c;
            }
            // the pointer is a struct of one int here; the Core never makes the render data, so it is NULL (zero)
            if (self.GetProp("ActorRenderData") is UEObject rd && UEInterpreter.ToInt(rd.GetProp("Ptr") ?? 0) != 0)
                throw new NotSupportedException("ActorRenderData set: the renderer's object is not modelled");
            self.Props["OpacityInitted"] = true;
        }

        public static bool InRadius(UEOctreeActor a, Vector3 loc, float radius)
        {
            Vector3 l = a.Location;
            var d = new Vector3((float)((double)l.x - loc.x), (float)((double)l.y - loc.y), (float)((double)l.z - loc.z));
            float r = (float)((double)radius + a.CollisionRadius);
            return (double)r * r > UE2Math.SizeSquared(d);
        }

        // Original: Engine.dll ?execSetViewTarget@APlayerController@@QAEXAAUFFrame@@QAX@Z [HP3 0x104016f0]
        // ViewTarget (+0x5d8) = NewViewTarget; RealViewTarget (+0x5dc) = None for itself, else NewViewTarget when it IsA(AController)
        // (0x107d15c8), else None; GetViewTarget (vtable +0x1a0: APlayerController's); RealViewTarget = None again when ViewTarget
        // is the controller itself.
        public static void SetViewTarget(IUEHp3MoveHost h, UEHp3PlayerControllerActor pc, UEOctreeActor target)
        {
            pc.ViewTarget = target;
            pc.RealViewTarget = target == pc ? null : target != null && UEHp3View.IsA(target.Obj, "Controller") ? target : null;
            pc.GetViewTarget(h);
            if (pc.ViewTarget == pc) pc.RealViewTarget = null;
        }

        sealed class NoiseHost : IUEHp3NoiseHost
        {
            readonly UEHp3Level _level; readonly UEHp3LevelTick _ticker;
            public NoiseHost(UEHp3Level level, UEHp3LevelTick ticker) { _level = level; _ticker = ticker; }
            UEHp3World W => _level.World ?? throw new NotSupportedException("HP3 level: no collision world (the loader makes it)");
            public double TimeSeconds => _ticker.Tick.TimeSeconds;
            public bool IsProbing(UEOctreeActor a, string name) => W.IsProbing(a, name);
            // ?eventHearNoise@AController@@QAEXMPAVAActor@@@Z [HP3 0x10326640]: IsProbing(NAME_HearNoise 0x156) again, then
            // ProcessEvent(ENGINE_HearNoise, {Loudness, NoiseMaker})
            public void HearNoise(UEHp3ControllerActor c, float loudness, UEOctreeActor maker)
            {
                if (W.IsProbing(c, "HearNoise")) W.CallEvent(c, "HearNoise", loudness, UEHp3View.Obj(maker));
            }
            public void SingleLineCheck(UEOctreeCheckResult hit, UEOctreeActor source, Vector3 end, Vector3 start, uint traceFlags)
                => UEHp3LineCheck.SingleLineCheck(W, hit, source, end, start, traceFlags, default);
            public bool FastLineCheck(Vector3 end, Vector3 start) => W.ModelFastLineCheck(end, start);
            public ulong ZoneConnectivity(int zone) => zone < W.Model.Model.Zones.Length ? W.Model.Model.Zones[zone].Connectivity
                : throw new NotSupportedException($"CanHear: zone {zone} past the model's {W.Model.Model.Zones.Length} zones");
        }
    }
}
