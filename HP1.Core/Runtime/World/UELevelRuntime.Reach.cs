// THE LEVEL'S REACH LIST (HP1/HP2; DECISIONS 2026-12-24 "Rule 3, stage 2": nothing happens for the first time in play).
//
// What the level can need in play beyond the actors placed in it, as data for the frontend to prepare behind the
// loading picture. NOT ORIGINAL in form: the original has no list, its loader creates every object a loaded object
// references (ULinkerLoad::CreateExport / CreateImport through IndexToObject, replayed by HP1.Core.UELinkerSim), and
// URender::Precache [HP1 Render.dll 0x10b1d900] then takes every loaded UTexture. The port reads a resource at its
// first use, so Core names here the set the original has loaded at that moment:
//   Textures, Sounds, Meshes   every object of those classes the loads hold (UELinkerSim.Reach);
//   ClassLooks                 every loaded Actor class as its class defaults draw it (a spawn starts from the defaults:
//                              ULevel::SpawnActor copies them), so the frontend derives a spawned actor's textures by
//                              the rules it draws level actors with. Class defaults only; no object is made, no id spent.
// The list is a superset of nothing and decides nothing: a resource it does not name is made at its first use, counted
// and logged by the frontend (PlayBudget "[First]"). It writes no Core state and draws no random number; the caches
// warmed from it here (WarmReach) are the pure by-key caches of UELevelRuntime.LoadWarm.cs.
using System;
using System.Collections.Generic;
using UELib.Core;

namespace HP1.UEScript
{
    public sealed class LevelReach
    {
        public IReadOnlyList<ActorSnapshot> ClassLooks = Array.Empty<ActorSnapshot>();
        public IReadOnlyList<ActorSnapshot> DecalLooks = Array.Empty<ActorSnapshot>();   // the Decal classes among them (attached to surfaces)
        public IReadOnlyList<string> Textures = Array.Empty<string>();
        // of them, by who holds the reference (UELinkerSim.ReachUse): an Actor class's script (set on an actor or a particle
        // in play: drawn in the world), a HUD class's (drawn on the canvas in play), a Font's pages, any other class's
        // (windows and menus). An Actor class's default properties are its ClassLook; its other default textures (card
        // faces, icons) are in Textures only.
        public IReadOnlyList<string> WorldTextures = Array.Empty<string>(), CanvasTextures = Array.Empty<string>(), FontPages = Array.Empty<string>(), OtherTextures = Array.Empty<string>();
        public IReadOnlyList<string> Sounds = Array.Empty<string>();
        public IReadOnlyList<string> Meshes = Array.Empty<string>();
        public double BuildMs;
    }

    public sealed partial class UELevelRuntime
    {
        /// <summary>The reach list of the level that is up (null: not built - the validation harness, HP3).</summary>
        public LevelReach Reach { get; private set; }

        static readonly HashSet<string> ReachTextureClasses = new(StringComparer.OrdinalIgnoreCase)
            { "Texture", "FireTexture", "WaterTexture", "WetTexture", "IceTexture", "WaveTexture", "ScriptedTexture" };
        static readonly HashSet<string> ReachMeshClasses = new(StringComparer.OrdinalIgnoreCase) { "Mesh", "LodMesh", "SkeletalMesh" };

        // The loaded Actor classes of the list, for the Core caches warmed with it (UELevelRuntime.LoadWarm.cs).
        readonly List<UClass> ReachClasses = new();

        void BuildReach()
        {
            Reach = null; ReachClasses.Clear();
            if (UEGameProfile.Current.Game == UEEdition.Game.HP3) return;
            var reg = HP1.Core.UEClassRegistry.Shared;
            if (reg?.Linker is not { } sim) return;
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            var textures = new List<string>(); var sounds = new List<string>(); var meshes = new List<string>();
            var looks = new List<ActorSnapshot>(); var decalLooks = new List<ActorSnapshot>();
            var world = new List<string>(); var canvas = new List<string>(); var fonts = new List<string>(); var others = new List<string>();
            foreach (var (path, cls, use) in sim.Reach(static c => c == "Class" || c == "Sound" || ReachTextureClasses.Contains(c) || ReachMeshClasses.Contains(c), static c => ReachTextureClasses.Contains(c)))
            {
                if (cls == "Sound") sounds.Add(path);
                else if (ReachMeshClasses.Contains(cls)) meshes.Add(path);
                else if (cls != "Class")
                {
                    textures.Add(path);
                    if ((use & HP1.Core.UELinkerSim.ReachUse.ActorScript) != 0) world.Add(path);
                    if ((use & HP1.Core.UELinkerSim.ReachUse.Hud) != 0) canvas.Add(path);
                    if ((use & HP1.Core.UELinkerSim.ReachUse.Other) != 0) others.Add(path);
                    if ((use & HP1.Core.UELinkerSim.ReachUse.Font) != 0) fonts.Add(path);
                }
                else
                {
                    int dot = path.IndexOf('.');
                    UClass c = dot > 0 && path.IndexOf('.', dot + 1) < 0 ? reg.Find(path.Substring(0, dot), path.Substring(dot + 1)) : null;
                    if (c is not null && !HP1.Core.UEClassRegistry.IsImportStub(c) && UEInterpreter.ClassIsA(c, "Actor")) { (UEInterpreter.ClassIsA(c, "Decal") ? decalLooks : looks).Add(ClassLook(c)); ReachClasses.Add(c); }
                }
            }
            Reach = new LevelReach { ClassLooks = looks, DecalLooks = decalLooks, Textures = textures, WorldTextures = world, CanvasTextures = canvas, FontPages = fonts, OtherTextures = others, Sounds = sounds, Meshes = meshes, BuildMs = System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds };
        }

        // An actor of the class as ULevel::SpawnActor leaves its drawn properties: the class defaults.
        static ActorSnapshot ClassLook(UClass c)
        {
            static string Res(UClass c, string n) => UEObject.ClassDefaultResource(c, n) is UEResourceRef r ? (string.IsNullOrEmpty(r.ObjectPath) ? r.Name : r.ObjectPath) : null;
            static int I(UClass c, string n, int d) => UEObject.ClassDefaultScalar(c, n) is { } v ? UEValue.ToInt(v) : d;
            static float F(UClass c, string n, float d) => UEObject.ClassDefaultScalar(c, n) is { } v ? UEValue.AsFloat(v) : d;
            static bool Z(UClass c, string n) => UEObject.ClassDefaultScalar(c, n) is { } v && UEInterpreter.ToBool(v);
            ParticleState emitter = default;
            if (UEInterpreter.ClassIsA(c, "ParticleFX"))
                emitter = new ParticleState(valid: true, particlesPerSec: default, lifetime: default, renderPrimitive: I(c, "RenderPrimitive", 0),
                    texturePaths: UEObject.ClassDefaultResourcePaths(c, "Textures") ?? Array.Empty<string>());
            return new ActorSnapshot(
                objectId: -1, baseId: -1, ownerId: -1, name: c.Name, @class: c.Name, placed: false,
                location: default, rotation: default, velocity: default, acceleration: default, physics: 0, zoneNumber: 0, leaf: 0,
                @base: "-", owner: "-", state: "-", latent: "-", moveTimer: 0, animSequence: "-", animFrame: 0, animRate: 0, tweenRate: 0,
                rootMotionDriven: false, tweenAlpha: 0, timerRate: 0, timerCounter: 0, lifeSpan: 0, touching: Array.Empty<string>(), destroyed: false,
                drawType: I(c, "DrawType", 0), meshPath: Res(c, "Mesh"), texturePath: Res(c, "Texture"), drawScale: F(c, "DrawScale", 1f),
                style: I(c, "Style", 0), hidden: Z(c, "bHidden"), unlit: Z(c, "bUnlit"), meshEnviroMap: Z(c, "bMeshEnviroMap"),
                ambientGlow: I(c, "AmbientGlow", 0), scaleGlow: F(c, "ScaleGlow", 1f),
                skin: Res(c, "Skin"), multiSkins: UEObject.ClassDefaultResourcePaths(c, "MultiSkins") ?? Array.Empty<string>(),
                light: default, mover: default, ambient: default, emitter: emitter, exportIndex: 0,
                opacity: F(c, "Opacity", 1f), noSmooth: Z(c, "bNoSmooth"));
        }
    }
}
