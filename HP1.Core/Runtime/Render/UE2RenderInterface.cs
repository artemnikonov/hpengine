// HP3 (UE2) frame contract: the FRenderInterface calls Core's drawing bodies make, recorded in order. Core owns this list
// (CLAUDE.md §2); the frontend executes it (fixed-function state, the material's passes from UEMaterialCompiler, the
// streams, DrawPrimitive) and decides nothing. The slots and their argument layout are D3DDrv's FD3DRenderInterface
// [HP3 D3DDrv vtable 0x10078100] (stage_probe.md, slot table); a command carries what the slot receives, with object
// references (material, light, stream owner) instead of addresses, so the live drawlog (tools/hp3/hp3drawlog.c) and the
// unicorn judges compare against the same text (`Line()`).
// Shared by the stage-4 tracks (mesh, bsp, terrain): the minimum the mesh track needed; add slots, do not fork.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using HP1.UEScript;

namespace HP1.UEScript.Render
{
    public enum UE2RenderSlot
    {
        PushState = 0, PopState = 1, SetRenderTarget = 2, Clear = 4, SetCullMode = 7, SetAmbientLight = 8, EnableLighting = 9, SetLight = 10,
        SetNPatchTesselation = 11, SetDistanceFog = 12, SetGlobalColor = 13, SetTransform = 14, SetMaterial = 15, SetZBias = 18, SetVertexStreams = 19,
        SetDynamicStream = 20, SetIndexBuffer = 21, SetDynamicIndexBuffer = 22, DrawPrimitive = 23,
    }

    // FVertexComponent, 8 bytes: Type (0 Float4, 1 Float3, 2 Float2, 3 Float1, 4 Color) and Function (0 Position, 1 Normal,
    // 2 Diffuse, 3 Specular, 4 + n TexCoord n) as the streams' GetComponents bodies write them (vtable +0x18).
    public readonly record struct UE2VertexComponent(int Type, int Function);

    // A vertex stream as the interface sees it: what owns the data (a mesh LOD, an instance's skinned stream, ...), the
    // stride and the vertices. Data is the stream's GetStreamData result (floats; packed colours are float bit patterns).
    public sealed class UE2VertexStream
    {
        public object Owner;          // the object whose data this is (e.g. the UE2SkeletalMeshInstance for its skin stream)
        public string Kind;           // the original's stream class, e.g. "SkinStream"
        public int Stride;            // bytes per vertex
        public float[] Data;          // Stride / 4 floats per vertex
        public int Size => Data is null ? 0 : Data.Length * 4;
        // What D3DDrv's SetVertexStreams [HP3 D3DDrv 0x1001bdd0] / SetDynamicStream [0x1001c140] ask the stream object:
        public UE2VertexComponent[] Components;   // GetComponents (vtable +0x18): the vertex declaration
        public int Revision;          // GetRevision (vtable +4)
        // A cached (SetVertexStreams) stream only; SetDynamicStream never reads the cache id.
        public object CacheId;        // GetCacheId (vtable +0): the device's resource key. The original's QWORD is a global
                                      // counter << 8 | 0xE1; only its identity is observable, so this is the keyed object.
        public int CacheSize;         // GetSize (vtable +0xc): the bytes the device's vertex buffer holds and SetVertexStreams
                                      // adds to its result when the cached revision (0 for a new resource) differs
        public float[] Upload;        // GetStreamData (vtable +0x1c) as of the last revision change: what that upload writes
        // NOT ORIGINAL, render only (D-93 "HP3 display interpolation"; no judge reads them): what the frontend needs to draw this
        // stream between two ticks. InterpDelta: per vertex the position's move over the last tick (3 floats; a sprite's
        // particle Location - OldLocation). InterpProjected: vertex ranges whose TexCoord0 (floats 4..6) is a moving projector's
        // projection of the position (a dynamic projector's item in an FProjectorRenderBatch).
        public float[] InterpDelta;
        public UE2InterpProjected[] InterpProjected;
        // InterpKey: the stream's identity across ticks (a vertex mesh's animated frame, a beam's or a ribbon sheet's vertices):
        // the frontend places each vertex's position (and a "VertStream"'s normal) between the previous tick's stream under the
        // same key and this one when both have the same length.
        public UE2InterpPart InterpKey;
    }

    // NOT ORIGINAL, render only (D-93 "HP3 display interpolation"): a part of an actor's drawing across ticks - Actor the actor
    // drawn (its script object), Part the emitter / mesh instance, Slot a particle's index (a mesh particle), a sheet or a drawn
    // count (-1: the part's own transform). Equal by Actor, Part (by reference) and Slot. A mesh particle's tag also carries its
    // Location and OldLocation (UpdateParticles sets OldLocation to Location before the move): the frontend places the particle's
    // transform between two ticks only when this tick's OldLocation is the previous tick's Location (the same particle went
    // on; a slot spawned again or a bounce does not match).
    public sealed class UE2InterpPart : IEquatable<UE2InterpPart>
    {
        public readonly object Actor, Part;
        public readonly int Slot;
        public bool HasLocation;
        public UEVector Location, OldLocation;
        public UE2InterpPart(object actor, object part, int slot) { Actor = actor; Part = part; Slot = slot; }
        public bool Equals(UE2InterpPart o) => o is not null && ReferenceEquals(Actor, o.Actor) && ReferenceEquals(Part, o.Part) && Slot == o.Slot;
        public override bool Equals(object o) => Equals(o as UE2InterpPart);
        public override int GetHashCode() => HashCode.Combine(Actor is null ? 0 : System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(Actor),
                                                              Part is null ? 0 : System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(Part), Slot);
    }

    // NOT ORIGINAL, render only (D-93): vertices First .. First + Count - 1 of a projector batch stream carry (P, 1) * Matrix in
    // TexCoord0, Matrix the RenderInfo's at the tick; Owner the projector and its place.
    public sealed class UE2InterpProjected
    {
        public int First, Count;
        public UE2InterpFollow Owner;
        public float[] Matrix;
    }

    // NOT ORIGINAL, render only (D-93): a projector following an actor (a ShadowProjector) and its Location at the tick.
    public sealed class UE2InterpFollow
    {
        public readonly object Projector; public readonly UEVector Location;
        public UE2InterpFollow(object projector, UEVector location) { Projector = projector; Location = location; }
    }

    public sealed class UE2IndexBuffer
    {
        public object Owner; public string Kind; public ushort[] Indices;
        public int Size => Indices is null ? 0 : Indices.Length * 2;
        // What D3DDrv's SetIndexBuffer [HP3 D3DDrv 0x1001c480] asks: GetCacheId (+0), GetRevision (+4), GetIndexSize (+0x10);
        // GetSize (+8) is Size, GetContents (+0xc) is Indices. CacheId as UE2VertexStream's (type byte 0xE2).
        public object CacheId; public int Revision; public int IndexSize = 2;
    }

    public sealed class UE2RenderCommand
    {
        public UE2RenderSlot Slot;
        public int[] I = System.Array.Empty<int>();       // integer / enum / bool arguments in slot order
        public float[] F = System.Array.Empty<float>();   // float arguments (a matrix: 16, a sphere: 4)
        public object Ref;                                // material, light or stream / index buffer object
        public UE2VertexStream[] Streams;                 // SetVertexStreams
        public UEMaterialPass[] Passes;                   // SetMaterial: the pass list Core compiled (null: the list has no binder)
        public UE2SmLight Light;                          // SetLight: the FDynamicLight's fields at the call (null: Ref is not one)
        // NOT ORIGINAL, render only (D-93 "HP3 display interpolation"): on a SetTransform, what the matrix places - the actor
        // (UEObject) of a world transform, a scene node's key (string) of a view transform - so the frontend can draw display
        // frames between two ticks (a scene node's key also on its projection, SetTransform 2; a UE2InterpPart for an emitter's
        // own transform and a mesh particle's); on a SetMaterial, a projector material's projector that follows an actor
        // (a UE2InterpFollow). null: not interpolated. Not a slot argument (no Line(), no judge reads it).
        public object InterpKey;
        // The same for a world transform (SetTransform 0) of an actor drawn into its shadow bitmap (FShadowRenderInterface).
        public object InterpShadow;
    }

    // The FD3DRenderState fields SetMaterial [HP3 D3DDrv 0x1001e3d0] reads, as the recorded slots leave them. Values right
    // after Lock = the state constructor's: UD3DRenderDevice::Lock [HP3 D3DDrv 0x10012bd0] -> FD3DRenderInterface::Locked
    // [0x100176b0] writes only the viewport / surfaces into state[0] and pushes; state[0] is otherwise never written (every
    // slot writes the current state, Unlock pops back to state[0] and asserts SavedStateIndex == 0), so each frame starts
    // from the constructor's values.
    public sealed class UE2MaterialState
    {
        // Original: D3DDrv.dll not exported: FUN_100196c0 [HP3 0x100196c0] (FD3DRenderState constructor; vector-constructed
        // 0x80 times by FD3DRenderInterface::FD3DRenderInterface [HP3 0x1001e2e0]): +0x18c 1, +0x190 0, +0x194 1, +0x198 0,
        // +0x19c 0, +0x1a0 0, +0x78 FMatrix::Identity
        public bool DetailEnable = true, UseDynamicLighting, UseStaticLighting = true, Modulate2X, LightingOnly, Lightmap;
        public float[] View = { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1 };
        // View is shared with the copy: it is never written in place (SetTransform 1 stores a new array, Compile only reads it)
        public UE2MaterialState Clone() => (UE2MaterialState)MemberwiseClone();
        public UE2MaterialState CopyFrom(UE2MaterialState o)
        {
            DetailEnable = o.DetailEnable; UseDynamicLighting = o.UseDynamicLighting; UseStaticLighting = o.UseStaticLighting;
            Modulate2X = o.Modulate2X; LightingOnly = o.LightingOnly; Lightmap = o.Lightmap; View = o.View;
            return this;
        }
    }

    // Core's SetMaterial: compiles the material with UEMaterialCompiler under the recorded interface state, the device caps
    // and the viewport's time / fallback flag, so the command carries the pass list the original leaves in the interface.
    public sealed class UE2MaterialBinder
    {
        readonly UEMaterialConfig _cfg;
        UEMaterialCompiler _compiler;
        readonly UEMaterialNode _defaultMaterial;
        readonly Func<object, UEMaterialNode> _resolve;
        public Func<float> Time = () => 0f;               // Viewport->Actor->Level->TimeSeconds (level +0x488)
        public Func<bool> UseFallbacks = () => true;      // Viewport->Actor +0x5c4 bit 30 clear
        public Action<UEMaterialNode> UpdateTexture;      // UTexture::Update(Viewport CurrentTime) before Get (UE2ProceduralTextures)

        // caps: the device part of UEMaterialConfig (its state fields are overwritten per bind). resolve: the material
        // object -> its node, the same node for the same object every time (the bodies write into the nodes).
        public UE2MaterialBinder(UEMaterialConfig caps, UEMaterialNode defaultMaterial, Func<object, UEMaterialNode> resolve)
        { _cfg = caps; _compiler = new UEMaterialCompiler(caps, defaultMaterial); _resolve = resolve; _defaultMaterial = defaultMaterial; }
        // A material object's node (FBspLightDrawList::Render reads the surface material's class and fields).
        public UEMaterialNode Node(object material) => _resolve(material);

        // The capture device's caps (tools/hp3/material_judge.py JUDGED: probe_runs/caps.txt, GeForce 8800 GTX under CrossOver,
        // and the shipped Default.ini [D3DDrv.D3DRenderDevice] DetailTextures / UseCubemaps / DetailTexMipBias).
        public static UEMaterialConfig CaptureDeviceCaps() => new()
        {
            MaxTextureBlendStages = 8,
            MaxSimultaneousTextures = 8,
            TextureOpCaps = 0x3feffff,
            DetailTextures = true,
            UseCubemaps = true,
            NoCubeHardware = false,
            CubeAddress = 1,
            DetailTexMipBias = BitConverter.SingleToUInt32Bits(0.8f),
            Modulate2XOp = 5,
            PrimitiveMiscCaps = 0xff2,
        };

        // Nodes of the material objects Core's drawing code makes itself; any other object goes to `other` (package
        // materials: the owner's object model). The canvas FinalBlend copy (UE2Canvas.cs) is a UFinalBlend: its +0x44 bits
        // ZWrite 1, ZTest 2, AlphaTest 4, TwoSided 8 are the script bools in declaration order (UStruct::Link packing).
        public static UEMaterialNode CoreNode(object m, Func<object, UEMaterialNode> other)
        {
            if (m is UEMaterialNode node) return node;   // a node Core's drawing code made or wrote (UE2BspLightPass)
            if (m is UE2CanvasFinalBlend fb) return CanvasBlendNode(fb, fb.Material != null ? CoreNode(fb.Material, other) : null);
            if (m is UE2SolidColorProxy sp) return sp.Node;   // the screen flash's proxy (UE2ScriptCanvas.cs)
            if (m is UE2ParticleMaterial pm)
            {
                // The emitter's UParticleMaterial as RenderParticles left it (UE2SpriteRender.cs; fields: stage_material.md
                // "particle material"). NumProjectors / Projectors: AEmitter::CheckForProjectors' (UE2ParticleProjectors).
                var n = new UEMaterialNode { Id = "ParticleMaterial", Classes = new[] { "ParticleMaterial", "RenderedMaterial", "Material" } };
                n.V["AcceptsProjectors"] = pm.AcceptsProjectors ? 1u : 0; n.V["NumProjectors"] = (uint)pm.NumProjectors;
                for (int k = 0; k < pm.Projectors.Length; k++)
                {
                    var e = pm.Projectors[k];
                    if (e.Matrix is null) continue;   // never written (UpdateParticleMaterial writes all four members)
                    if (e.BitmapMaterial != null) n.R[$"Projectors[{k}].BitmapMaterial"] = other(e.BitmapMaterial);
                    for (int i = 0; i < 16; i++) n.SetF($"Projectors[{k}].Matrix.{"XYZW"[i / 4]}Plane.{"XYZW"[i % 4]}", e.Matrix[i]);
                    n.V[$"Projectors[{k}].Projected"] = (uint)e.Projected; n.V[$"Projectors[{k}].BlendMode"] = (uint)e.BlendMode;
                }
                n.V["ParticleBlending"] = (uint)pm.ParticleBlending; n.V["BlendBetweenSubdivisions"] = (uint)pm.BlendBetweenSubdivisions;
                n.V["RenderTwoSided"] = (uint)pm.RenderTwoSided; n.V["UseTFactor"] = (uint)pm.UseTFactor; n.V["AlphaTest"] = (uint)pm.AlphaTest;
                n.V["AlphaRef"] = (uint)pm.AlphaRef; n.V["ZTest"] = (uint)pm.ZTest; n.V["ZWrite"] = (uint)pm.ZWrite; n.V["Wireframe"] = (uint)pm.Wireframe;
                if (pm.BitmapMaterial != null) n.R["BitmapMaterial"] = other(pm.BitmapMaterial);
                return n;
            }
            if (m is HP1.Core.UE2TerrainMaterial tm)
            {
                // ATerrainInfo::Render's static UTerrainMaterial [HP3 Engine 0x109522bc] (one object for every batch: what the
                // compiler writes into it, UseFallback, stays): Layers (TArray of 0x48: Texture, AlphaWeight, TextureMatrix),
                // RenderMethod, FirstPass, rewritten before each SetMaterial (UE2TerrainDraw.Render). The layer textures
                // and weight maps go to `other`.
                var n = TerrainMaterialNode;
                foreach (string k in n.V.Keys.Where(k => k.StartsWith("Layers#", StringComparison.Ordinal)).ToList()) n.V.Remove(k);
                n.R.Clear();
                n.V["Layers"] = (uint)tm.Layers.Length; n.V["RenderMethod"] = tm.RenderMethod; n.V["FirstPass"] = tm.FirstPass ? 1u : 0;
                for (int i = 0; i < tm.Layers.Length; i++)
                {
                    var L = tm.Layers[i];
                    if (other(L.Texture) is { } tx) n.R[$"Layers#{i}.Texture"] = tx;
                    if (other(L.AlphaWeight) is { } aw) n.R[$"Layers#{i}.AlphaWeight"] = aw;
                    for (int j = 0; j < 16; j++) n.SetF($"Layers#{i}.TextureMatrix.{"XYZW"[j / 4]}Plane.{"XYZW"[j % 4]}", L.TextureMatrix[j]);
                }
                return n;
            }
            return other(m);
        }
        // The canvas FinalBlend copy's node, its material's node already resolved (CoreNode of fb.Material; a Core material
        // inside: the flash proxy). A new node per call.
        static UEMaterialNode CanvasBlendNode(UE2CanvasFinalBlend fb, UEMaterialNode material)
        {
            var n = new UEMaterialNode { Id = "FinalBlend", Classes = new[] { "FinalBlend", "Modifier", "Material" } };
            n.V["FrameBufferBlending"] = fb.FrameBufferBlending; n.V["AlphaRef"] = fb.AlphaRef;
            n.V["ZWrite"] = fb.Flags44 & 1; n.V["ZTest"] = fb.Flags44 >> 1 & 1; n.V["AlphaTest"] = fb.Flags44 >> 2 & 1; n.V["TwoSided"] = fb.Flags44 >> 3 & 1;
            if (fb.Material != null) n.R["Material"] = material;
            return n;
        }
        // A new level: the layers the last batch wrote (rewritten before each use) and its kept compile held the level before in memory.
        // The same for every material node of the process (the original's are objects of the transient package, each made
        // once; here a level's material graph makes the nodes of that level's materials): the references its last use wrote
        // (each rewritten before the next use: the cited bodies) and its kept compile, whose passes and read marks are that
        // graph's nodes, kept the graph - and through it the frame owner and the level - for the rest of the session.
        internal static void LevelGone()
        {
            TerrainMaterialNode.R.Clear(); TerrainMaterialNode.BindMemo = null;
            if (HP1.Core.UELevelRelease.Hold("material")) return;
            Forget(UE2SolidColorProxy.White.Node);
            UE2ProjectorRenderInfo.LevelGone(); UE2ProjectorBatch.LevelGone(); UEMaterialCompiler.LevelGone();
        }
        internal static void Forget(UEMaterialNode n, params string[] written)
        {
            foreach (string k in written) n.R.Remove(k);
            n.BindMemo = null;
        }
        static readonly UEMaterialNode TerrainMaterialNode = new() { Id = "TerrainMaterial", Classes = new[] { "TerrainMaterial", "RenderedMaterial", "Material" } };

        // UShadowBitmapMaterial::Get (UE2ShadowBitmap.Get): the list SetMaterial records on and the material's node
        public Func<UE2RenderList, UEMaterialNode, UEMaterialNode> ShadowGet;
        // A ShadowBitmapMaterial's Get renders through the same interface while SetMaterial compiles (D3DDrv's SetStageTexture
        // calls it [HP3 D3DDrv 0x10004790]): the nested SetMaterial gets its own compiler, and the outer compile's interface
        // state comes back after it (the original's state stack: PushState gives the nested calls a new state slot).
        readonly List<UEMaterialCompiler> _nested = new();
        int _depth;
        public UEMaterialPass[] Bind(object material, UE2MaterialState s, UE2RenderList list = null)
        {
            if (_depth > 0)
            {
                var saved = (_cfg.DetailEnable, _cfg.UseDynamicLighting, _cfg.UseStaticLighting, _cfg.Modulate2X, _cfg.LightingOnly, _cfg.Lightmap,
                             UE2TickScratch.Copy(_cfg.Camera), _cfg.UseFallbacks, _cfg.Time, _cfg.ShadowGet);
                while (_nested.Count < _depth) _nested.Add(new UEMaterialCompiler(_cfg, _defaultMaterial));
                var outer = _compiler;
                _compiler = _nested[_depth - 1];
                try { return BindOne(material, s, list); }
                finally
                {
                    _compiler = outer;
                    (_cfg.DetailEnable, _cfg.UseDynamicLighting, _cfg.UseStaticLighting, _cfg.Modulate2X, _cfg.LightingOnly, _cfg.Lightmap,
                     uint[] cam, _cfg.UseFallbacks, _cfg.Time, _cfg.ShadowGet) = saved;
                    cam.CopyTo(_cfg.Camera, 0);
                }
            }
            return BindOne(material, s, list);
        }

        UEMaterialPass[] BindOne(object material, UE2MaterialState s, UE2RenderList list)
        {
            _depth++;
            try { return Compile(material, s, list); } finally { _depth--; }
        }

        UEMaterialPass[] Compile(object material, UE2MaterialState s, UE2RenderList list)
        {
            _cfg.ShadowGet = ShadowGet is null || list is null ? null : ShadowGetFor(list);
            _cfg.DetailEnable = s.DetailEnable; _cfg.UseDynamicLighting = s.UseDynamicLighting; _cfg.UseStaticLighting = s.UseStaticLighting;
            _cfg.Modulate2X = s.Modulate2X; _cfg.LightingOnly = s.LightingOnly; _cfg.Lightmap = s.Lightmap;
            uint[] camera = _cfg.CameraRaw;
            for (int i = 0; i < 16; i++) camera[i] = BitConverter.SingleToUInt32Bits(s.View[i]);
            _cfg.UseFallbacks = UseFallbacks(); _cfg.Time = Time(); _cfg.UpdateTexture = UpdateTexture;
            UEMaterialNode node;
            if (MemoOn && TextureTicks is not null && material is UE2CanvasFinalBlend cfb && cfb.Material is not null)
            {
                // a canvas FinalBlend copy: its kept list is looked up before its node is made (a new node per bind, unused on a
                // hit). The material's node is the call CoreNode makes for it (the binder's resolve is CoreNode over the owner's
                // objects: UEHp3FrameHost, HeadlessHp3ListReplay), so the refresh it runs is the same.
                UEMaterialNode inner = _resolve(cfb.Material);
                if (inner is not null && !MemoVerify && Lookup(inner, CanvasKey(cfb)) is { } early) { MemoHits++; return early.Passes; }
                node = CanvasBlendNode(cfb, inner);
                if (MemoVerify && _resolve(material) is var viaCopy && !ReferenceEquals(viaCopy.O("Material"), inner))
                    throw new InvalidOperationException($"HP3_BIND_MEMO_VERIFY: the canvas FinalBlend's material resolves to {inner?.Id} alone, {viaCopy.O("Material")?.Id} in the copy");
            }
            else node = material is null ? null : _resolve(material);
            // the bind memo, at any depth (a nested bind runs inside a ShadowGet of the outer compile, which is then not kept: its
            // read marks are kept across the nested one below)
            // the slot: a Texture / Shader root's own node, or a Modifier / Combiner root's that the material graph reads (a
            // package object's node, kept for the run); a canvas FinalBlend (a new node per bind, a function of the copy's
            // fields and its material's node: CoreNode) the node of its material, keyed by those fields
            UEMaterialNode slot = null; uint canvasKey = 0;
            if (MemoOn && node is not null && TextureTicks is not null)
            {
                if (material is UE2CanvasFinalBlend fb) { if (node.O("Material") is { } inner) { slot = inner; canvasKey = CanvasKey(fb); } }
                else if (node.IsA("Texture") || node.IsA("Shader") || node.GraphRead is not null && (node.IsA("Modifier") || node.IsA("Combiner"))) slot = node;
            }
            bool memo = slot is not null;
            BindMemo hit = memo ? Lookup(slot, canvasKey) : null;
            if (hit is not null && !MemoVerify) { MemoHits++; return hit.Passes; }
            UEMaterialPass[] p;
            if (memo)
            {
                var outer = (_cfg.CameraRead, _cfg.TimeRead, _cfg.ShadowGetRead, _ticked);
                _cfg.CameraRead = _cfg.TimeRead = _cfg.ShadowGetRead = false;
                _ticked = false; _cfg.UpdateTexture = _noteUpdate;
                int writes = UEMaterialNode.Writes;
                p = CompileNode(node);
                bool cacheable = !_cfg.ShadowGetRead && !_ticked && UEMaterialNode.Writes == writes;
                var mine = (_cfg.CameraRead, _cfg.TimeRead, _cfg.ShadowGetRead, _ticked);
                if (hit is not null) { MemoVerified++; CheckHit(node, hit, p, cacheable); }
                else if (cacheable) { MemoStores++; Store(slot, canvasKey, p); }
                else { MemoRefused++; slot.BindMemo = null; }
                // an enclosing compile (depth > 1) sees its own marks and this one's
                (_cfg.CameraRead, _cfg.TimeRead, _cfg.ShadowGetRead, _ticked)
                    = (outer.CameraRead | mine.CameraRead, outer.TimeRead | mine.TimeRead, outer.ShadowGetRead | mine.ShadowGetRead, outer._ticked | mine._ticked);
            }
            else p = CompileNode(node);
            return p;
        }

        // the compile's ShadowGet of a list: one delegate per list while the list is the same (allocation only; each delegate
        // keeps its own list, as a new one per compile did, and reads ShadowGet when called)
        Func<UEMaterialNode, UEMaterialNode> ShadowGetFor(UE2RenderList list)
        {
            if (_sgFn is null || !ReferenceEquals(_sgList, list)) { _sgList = list; _sgFn = NewShadowGet(list); }
            return _sgFn;
        }
        // apart: a lambda's captured variable makes its holder object at the method's entry, on every call
        Func<UEMaterialNode, UEMaterialNode> NewShadowGet(UE2RenderList list) => n => ShadowGet(list, n);
        UE2RenderList _sgList; Func<UEMaterialNode, UEMaterialNode> _sgFn;

        UEMaterialPass[] CompileNode(UEMaterialNode node)
        {
            int n = _compiler.SetMaterial(node);
            _compiler.ErrorString = ""; _compiler.ErrorMaterial = null;   // the callers pass no error outputs
            var p = new UEMaterialPass[n];
            for (int i = 0; i < n; i++) p[i] = Freeze(_compiler.Passes[i]);
            return p;
        }

        // Port (CPU only), on unless HP3_BIND_MEMO=0: the pass list of a Texture or Shader root kept on the node and given again
        // while every input of its compile is unchanged; likewise a canvas FinalBlend copy's (FCanvasUtil::Flush: the shadow
        // bitmap's nine blur tiles, the HUD), kept on its material's node under the copy's fields. Inputs: the interface state (the six bools) and UseFallbacks always;
        // the camera words and the time when the compile read them (UEMaterialConfig marks the reads); every node reachable
        // from the root through R and the default material, by Version (UEMaterialFields: every write that changes a field,
        // the graph's re-reads included); this binder's frozen pass table (a pass list is the table's objects). Not kept: a
        // compile that read ShadowGet (it renders), wrote any node (UseFallback, a sequence's time, a modifier's matrix: the
        // writes are behaviour and a kept list would skip them), or updated a texture that ticks (TextureTicks: procedural and
        // movie textures; UpdateTexture of any other texture does nothing, so a kept list may skip it).
        // HP3_BIND_MEMO_VERIFY=1: a kept list is compiled again anyway and must be the same objects, with no write and no tick
        // (the cache-on / cache-off check of every hit, frame by frame); a difference stops the run.
        public static readonly bool MemoOn = Environment.GetEnvironmentVariable("HP3_BIND_MEMO") != "0";
        public static readonly bool MemoVerify = Environment.GetEnvironmentVariable("HP3_BIND_MEMO_VERIFY") == "1";
        public static long MemoHits, MemoStores, MemoRefused, MemoVerified;
        // Procedural and movie textures (UTexture::Update does something for them); null: no list is kept.
        public Func<UEMaterialNode, bool> TextureTicks;
        bool _ticked;
        Action<UEMaterialNode> _noteUpdateCache;
        Action<UEMaterialNode> _noteUpdate => _noteUpdateCache ??= n => { if (TextureTicks(n)) _ticked = true; UpdateTexture?.Invoke(n); };
        int _frozenEpoch;

        // A slot keeps up to MemoEntries lists, one per (binder, canvas key, interface state bools, UseFallbacks), newest first:
        // a texture drawn both with and without a lightmap, or as a root and inside a canvas FinalBlend, keeps both.
        const int MemoEntries = 4;
        static long s_ids;
        readonly long _id = System.Threading.Interlocked.Increment(ref s_ids);
        sealed class BindMemo
        {
            public BindMemo Next;
            public long Binder;   // UE2MaterialBinder._id: a reference kept the binder's level through a node of the process
            public bool DetailEnable, UseDynamicLighting, UseStaticLighting, Modulate2X, LightingOnly, Lightmap, UseFallbacks;
            public uint CanvasKey;    // CanvasKey of the canvas FinalBlend, 0: the slot's node is the root
            public uint[] Camera;     // null: not read
            public bool TimeRead; public float Time;
            public UEMaterialNode[] Nodes; public int[] Versions;
            public int FrozenEpoch;
            public UEMaterialPass[] Passes;
        }

        // FrameBufferBlending, the +0x44 flags and AlphaRef of a canvas FinalBlend (CoreNode's fields), never 0
        static uint CanvasKey(UE2CanvasFinalBlend fb) => 1u << 31 | (uint)fb.FrameBufferBlending << 16 | (fb.Flags44 & 0xffu) << 8 | fb.AlphaRef;

        // the entry of this binder, epoch, canvas key, state bools and UseFallbacks (at most one: Store replaces it)
        bool SameKey(BindMemo m, uint canvasKey)
            => m.Binder == _id && m.FrozenEpoch == _frozenEpoch && m.CanvasKey == canvasKey
               && m.DetailEnable == _cfg.DetailEnable && m.UseDynamicLighting == _cfg.UseDynamicLighting && m.UseStaticLighting == _cfg.UseStaticLighting
               && m.Modulate2X == _cfg.Modulate2X && m.LightingOnly == _cfg.LightingOnly && m.Lightmap == _cfg.Lightmap && m.UseFallbacks == _cfg.UseFallbacks;

        BindMemo Lookup(UEMaterialNode node, uint canvasKey)
        {
            BindMemo m = node.BindMemo as BindMemo;
            while (m is not null && !SameKey(m, canvasKey)) m = m.Next;
            if (m is null) return null;
            if (m.TimeRead && BitConverter.SingleToUInt32Bits(m.Time) != BitConverter.SingleToUInt32Bits(_cfg.TimeRaw)) return null;
            if (m.Camera is not null && !m.Camera.AsSpan().SequenceEqual(_cfg.CameraRaw)) return null;
            for (int i = 0; i < m.Nodes.Length; i++) if (m.Nodes[i].Version != m.Versions[i]) return null;
            return m;
        }

        // slot: the node the memo is kept on (the root, or a canvas FinalBlend's material, whose new root is not tracked: it is
        // a function of the key and the slot)
        void Store(UEMaterialNode slot, uint canvasKey, UEMaterialPass[] p)
        {
            List<UEMaterialNode> nodes = _walkNodes; nodes.Clear(); _walkSeen.Clear();
            Walk(slot); Walk(_defaultMaterial);
            // the slot's other entries of this binder and epoch, newest first, without the one of this key; at most MemoEntries
            BindMemo head = null, tail = null, replaced = null; int kept = 1;
            for (BindMemo e = slot.BindMemo as BindMemo, next; e is not null && kept < MemoEntries; e = next)
            {
                next = e.Next;
                if (e.Binder != _id || e.FrozenEpoch != _frozenEpoch) continue;
                if (SameKey(e, canvasKey)) { replaced ??= e; continue; }
                e.Next = null;
                if (tail is null) head = e; else tail.Next = e;
                tail = e; kept++;
            }
            // allocation only: the entry of this key that the new one replaces (a material whose compile reads the time or the
            // camera is stored again every frame) is written over, with its arrays where their lengths fit; nothing but the
            // slot's chain refers to an entry (Lookup's caller takes Passes, an array this never writes into)
            BindMemo m = replaced ?? new BindMemo();
            m.Next = head;
            m.Binder = _id;
            m.DetailEnable = _cfg.DetailEnable; m.UseDynamicLighting = _cfg.UseDynamicLighting; m.UseStaticLighting = _cfg.UseStaticLighting;
            m.Modulate2X = _cfg.Modulate2X; m.LightingOnly = _cfg.LightingOnly; m.Lightmap = _cfg.Lightmap; m.UseFallbacks = _cfg.UseFallbacks;
            if (!_cfg.CameraRead) m.Camera = null;
            else if (m.Camera is { Length: 16 } cam) Array.Copy(_cfg.CameraRaw, cam, 16);
            else m.Camera = (uint[])_cfg.CameraRaw.Clone();
            m.TimeRead = _cfg.TimeRead; m.Time = _cfg.TimeRaw;
            if (m.Nodes is null || m.Nodes.Length != nodes.Count) { m.Nodes = new UEMaterialNode[nodes.Count]; m.Versions = new int[nodes.Count]; }
            for (int i = 0; i < m.Nodes.Length; i++) { m.Nodes[i] = nodes[i]; m.Versions[i] = nodes[i].Version; }
            m.FrozenEpoch = _frozenEpoch; m.Passes = p; m.CanvasKey = canvasKey;
            slot.BindMemo = m;
            nodes.Clear(); _walkSeen.Clear();
        }
        // Store's walk (no compile runs inside it)
        readonly List<UEMaterialNode> _walkNodes = new();
        readonly HashSet<UEMaterialNode> _walkSeen = new(ReferenceEqualityComparer.Instance);
        void Walk(UEMaterialNode x)
        {
            if (x is null || !_walkSeen.Add(x)) return;
            _walkNodes.Add(x);
            foreach (UEMaterialNode c in x.R.Values) Walk(c);
        }

        static void CheckHit(UEMaterialNode node, BindMemo hit, UEMaterialPass[] p, bool cacheable)
        {
            bool same = cacheable && p.Length == hit.Passes.Length;
            // a pass that depends on the time is never the table's object (Freeze): the same words, textures and camera stages
            for (int i = 0; same && i < p.Length; i++)
                same = ReferenceEquals(p[i], hit.Passes[i]) || (p[i].TimeStage is not null || p[i].TimeColor is not null) && PassContent.Instance.Equals(p[i], hit.Passes[i]);
            if (!same)
                throw new InvalidOperationException($"HP3_BIND_MEMO_VERIFY: the kept pass list of {node.Id} differs from its compile "
                    + $"(passes {hit.Passes.Length} -> {p.Length}, cacheable {cacheable})");
        }

        // The compiler's passes are its scratch (UEMaterialCompiler.NewPass); a command keeps an immutable pass. Equal passes
        // (every word, the same texture objects, the same camera stages) are the same object: every reader of a command's
        // passes only reads them (the frontend copies a pass it changes), so sharing one is the same frame. Bounded: the
        // table starts over past MaxFrozen distinct passes.
        const int MaxFrozen = 4096;
        readonly Dictionary<UEMaterialPass, UEMaterialPass> _frozen = new(PassContent.Instance);
        UEMaterialPass Freeze(UEMaterialPass scratch)
        {
            // a pass that depends on the time (NOT ORIGINAL, render only: UEMaterialPass.TimeStage / TimeColor) is its own
            // object: equal words do not make two materials' functions of the time equal, and its words change every tick
            bool timed = scratch.TimeStage is not null || scratch.TimeColor is not null;
            if (!timed && _frozen.TryGetValue(scratch, out UEMaterialPass kept)) return kept;
            if (!timed && _frozen.Count >= MaxFrozen) { _frozen.Clear(); _frozenEpoch++; }
            var copy = new UEMaterialPass();
            Array.Copy(scratch.W, copy.W, UEMaterialPass.Words);
            Array.Copy(scratch.Tex, copy.Tex, copy.Tex.Length);
            Array.Copy(scratch.CameraStage, copy.CameraStage, copy.CameraStage.Length);
            copy.TimeStage = scratch.TimeStage; copy.TimeColor = scratch.TimeColor;
            if (!timed) _frozen.Add(copy, copy);
            return copy;
        }

        sealed class PassContent : IEqualityComparer<UEMaterialPass>
        {
            public static readonly PassContent Instance = new();
            public bool Equals(UEMaterialPass a, UEMaterialPass b)
            {
                if (ReferenceEquals(a, b)) return true;
                if (a is null || b is null) return false;
                if (!a.W.AsSpan().SequenceEqual(b.W) || !a.CameraStage.AsSpan().SequenceEqual(b.CameraStage)) return false;
                for (int i = 0; i < a.Tex.Length; i++) if (!ReferenceEquals(a.Tex[i], b.Tex[i])) return false;
                return true;
            }
            // Only the table's bucket choice depends on the hash (Equals decides); a multiply-xor over the words read two at a
            // time replaces the per-word HashCode.Add mixing (278 words per pass, every bound pass of the frame).
            public int GetHashCode(UEMaterialPass p)
            {
                const ulong K = 0x9E3779B97F4A7C15UL;
                ulong h = 0;
                foreach (ulong w in System.Runtime.InteropServices.MemoryMarshal.Cast<uint, ulong>(p.W)) h = (h ^ w) * K;
                if ((p.W.Length & 1) != 0) h = (h ^ p.W[^1]) * K;
                foreach (object t in p.Tex) h = (h ^ (uint)(t is null ? 0 : System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(t))) * K;
                foreach (byte c in p.CameraStage) h = (h ^ c) * K;
                return (int)(h ^ (h >> 32));
            }
        }
    }

    // A running game's material objects as the binder's nodes: one node per object, made once (the compiler writes into
    // the node, as the original writes into the UMaterial: UseFallback, the terrain statics). The node carries the class
    // chain (most derived first) and every property of it by its script name: bytes / ints / bools / floats as their
    // dword, structs as "<name>.<member>", dynamic arrays as the count and "<name>#<k>", static arrays "<name>[k]";
    // object properties become node references (`resolve`: a property value to its object, null for None).
    // The original's SetMaterial reads the UMaterial's fields as they stand at the call, so a field script or a native wrote
    // after the node was made reaches it: every Node() call re-reads each object reachable from the asked one whose values
    // changed since its last read (its bag's Version, the struct bags' Versions, the arrays' elements) and writes the fields
    // that changed into the node; the others keep what the compiler wrote. AActor::SetOpacity / CheckColorModifier
    // rewrite a ColorModifier's Color while the actor is drawn (FadeActorDelegate: the Salamanders of HP3_CH3GLACIUS drawn
    // at the alpha of their first frame, 4 of 255, before this), MaterialSwitch.Trigger its Material.
    // Gap (listed in stage4_first_picture.md): the compiler's writes stay in the node and do not reach the UObject's
    // script-visible properties (so a script write of the value the object already held does not undo a compiler write).
    public sealed class UE2MaterialGraph
    {
        // a property value to its object; settable: a frame owner adopting a level's graph resolves with its own loads
        public Func<object, UEObject> Resolve;
        readonly Dictionary<UEObject, UEMaterialNode> _nodes = new(ReferenceEqualityComparer.Instance);
        public readonly Dictionary<UEMaterialNode, UEObject> Objects = new(ReferenceEqualityComparer.Instance);
        public Func<UEObject, string> Label = o => o.Class.Name.ToString();   // the node's Id (messages, the frontend's log)
        public UE2MaterialGraph(Func<object, UEObject> resolve) { Resolve = resolve; }

        // What a node was last read from: the object's values flattened as the node's fields, and what the read depended on.
        sealed class Read
        {
            public readonly UE2MaterialGraph Owner;
            public Read(UE2MaterialGraph owner) { Owner = owner; }
            public readonly Dictionary<string, uint> V = new(StringComparer.Ordinal);
            public readonly Dictionary<string, UEMaterialNode> R = new(StringComparer.Ordinal);
            public readonly List<(UEProps Bag, int Version)> Bags = new();
            // ListVersion: a script array's List<object> mutation count at the snapshot (ListVersions), -1 for any other list
            public readonly List<(System.Collections.IList List, object[] Items, int ListVersion)> Lists = new();
            public int Stamp;
            // the node's R values in order as of the node's Version KidsVersion (allocation and lookup only: R changes only
            // through UEMaterialFields, which bumps Version on every change; -1: not taken)
            public UEMaterialNode[] Kids; public int KidsVersion = -1;
            // allocation only: the read this one replaced, emptied and filled again by the node's next re-read (an object
            // script writes every tick is read again every frame); the snapshots of its lists by length, for Watch
            public Read Spare;
            public readonly List<object[]> FreeItems = new();
            public void Reset()
            {
                V.Clear(); R.Clear(); Bags.Clear();
                FreeItems.Clear();
                foreach (var w in Lists) FreeItems.Add(w.Items);
                Lists.Clear();
                KidsVersion = -1; Spare = null;
            }
            public bool Changed()
            {
                foreach (var (bag, ver) in System.Runtime.InteropServices.CollectionsMarshal.AsSpan(Bags)) if (bag.Version != ver) return true;
                foreach (ref var w in System.Runtime.InteropServices.CollectionsMarshal.AsSpan(Lists))
                {
                    var (list, items) = (w.List, w.Items);
                    if (list.Count != items.Length) return true;
                    // a script array is a List<object>: its elements read without the IList interface call per element
                    if (list is List<object> typed)
                    {
                        // unchanged mutation count: no element was stored since the snapshot (every List<T> store, Add,
                        // Insert, Remove, Clear and indexer set, counts; nothing writes a script array through its span),
                        // so every element is the snapshot's object and the compare below would find them all equal
                        if (w.ListVersion >= 0 && ListVersions.Of(typed) == w.ListVersion) continue;
                        ReadOnlySpan<object> now = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(typed);
                        for (int i = 0; i < items.Length; i++) if (!Equals(now[i], items[i])) return true;
                        if (w.ListVersion >= 0) w.ListVersion = ListVersions.Of(typed);   // stores of equal values: the same snapshot
                        continue;
                    }
                    for (int i = 0; i < items.Length; i++) if (!Equals(list[i], items[i])) return true;
                }
                return false;
            }
        }
        // a node's last read is kept on the node (UEMaterialNode.GraphRead, this graph's Read): what a dictionary by node held
        int _stamp;
        public int Rereads;   // nodes read again because their object changed (a check's proof the branch ran)

        // The graph's level was left (UEHp3FrameHost.Release): the poison check's mark (HP1.Core.UELevelRelease).
        internal string ReleasedLevel;
        public UEMaterialNode Node(object r)
        {
            if (HP1.Core.UELevelRelease.Poison && ReleasedLevel is not null) HP1.Core.UELevelRelease.Used(ReleasedLevel, "material graph Node()");
            UEObject o = r as UEObject ?? Resolve(r);
            if (o is null) return null;
            UEMaterialNode n = NodeOf(o);
            _stamp++;
            Refresh(n);
            return n;
        }

        // the object's node, made and read on first use (no re-read of an existing one: Refresh walks the graph)
        UEMaterialNode NodeOf(UEObject o)
        {
            if (_nodes.TryGetValue(o, out var n)) return n;
            var chain = new List<string>();
            // interned: IsA's queries are literals, so a match is found by reference before any character compare
            for (UELib.Core.UClass c = o.Class; c != null; c = UEInterpreter.CanonicalSuper(c)) chain.Add(string.Intern(c.Name.ToString()));
            n = _nodes[o] = new UEMaterialNode { Id = Label(o), Classes = chain.ToArray() };
            Objects[n] = o;
            Read rd = ReadObject(o);
            n.GraphRead = rd;
            foreach (var kv in rd.V) n.V[kv.Key] = kv.Value;
            foreach (var kv in rd.R) n.R[kv.Key] = kv.Value;
            return n;
        }

        // n and every node reachable from it, once per Node() call: a changed object is read again and the fields whose read
        // value changed are written into the node (a field the compiler wrote and the object did not change keeps the write)
        void Refresh(UEMaterialNode n)
        {
            if (n.GraphRead is not Read old || !ReferenceEquals(old.Owner, this) || old.Stamp == _stamp) return;
            old.Stamp = _stamp;
            Read cur = old;
            if (old.Changed())
            {
                Rereads++;
                Read now = ReadObject(Objects[n], old.Spare);
                old.Spare = null; now.Spare = old;
                n.GraphRead = cur = now;
                now.Stamp = _stamp;
                foreach (var kv in now.V) if (!old.V.TryGetValue(kv.Key, out uint was) || was != kv.Value) n.V[kv.Key] = kv.Value;
                foreach (string k in old.V.Keys) if (!now.V.ContainsKey(k)) n.V.Remove(k);
                foreach (var kv in now.R) if (!old.R.TryGetValue(kv.Key, out var was) || !ReferenceEquals(was, kv.Value)) n.R[kv.Key] = kv.Value;
                foreach (string k in old.R.Keys) if (!now.R.ContainsKey(k)) n.R.Remove(k);
            }
            // n.R is not written while its children are walked: a node is written only at its first visit of this Node() call,
            // before its own children (the stamp), so the walk reads the values in place, in the same order
            if (cur.KidsVersion != n.Version || cur.Kids is null)
            {
                var kids = n.R.Count == 0 ? Array.Empty<UEMaterialNode>() : cur.Kids is { } was && was.Length == n.R.Count ? was : new UEMaterialNode[n.R.Count];
                int k = 0; foreach (UEMaterialNode c in n.R.Values) kids[k++] = c;
                cur.Kids = kids; cur.KidsVersion = n.Version;
            }
            foreach (UEMaterialNode c in cur.Kids) Refresh(c);
        }

        // reuse: a read no node holds any more, filled again (null: a new one)
        Read ReadObject(UEObject o, Read reuse = null)
        {
            Read rd = reuse ?? new Read(this);
            if (reuse is not null) rd.Reset();
            rd.Bags.Add((o.Props, o.Props.Version));
            foreach (var (p, name, propKey) in PlanOf(o.Class))
            {
                object v = o.Props.TryGetValue(propKey, out object x) ? x : null;
                if (p.ArrayDim <= 1) { Put(rd, name, p, v); continue; }
                var list = v as System.Collections.IList;
                if (list != null) Watch(rd, list);
                for (int k = 0; k < p.ArrayDim; k++) Put(rd, Key(name, '[', k), p, list != null && k < list.Count ? list[k] : null);
            }
            return rd;
        }

        // An object class's properties as ReadObject walks them - the class's own, then each super's (FieldsOf) - with the
        // key of each in the object's bag (UEObject.PropKey: a function of the object's class, the declaring class and the
        // name), made once per class.
        readonly Dictionary<UELib.Core.UClass, (UELib.Core.UProperty P, string Name, string PropKey)[]> _plans = new(ReferenceEqualityComparer.Instance);
        (UELib.Core.UProperty P, string Name, string PropKey)[] PlanOf(UELib.Core.UClass cls)
        {
            if (_plans.TryGetValue(cls, out var plan)) return plan;
            var l = new List<(UELib.Core.UProperty, string, string)>();
            for (UELib.Core.UClass c = cls; c != null; c = UEInterpreter.CanonicalSuper(c))
                foreach (var (p, name, outer) in FieldsOf(c)) l.Add((p, name, UEObject.PropKey(cls, outer, name)));
            return _plans[cls] = l.ToArray();
        }

        // The field keys "<name>[k]" (sep '['), "<name>#k" ('#') and "<name>.<member>", each text made once
        readonly Dictionary<(string, char, int), string> _indexKeys = new();
        readonly Dictionary<(string, string), string> _memberKeys = new();
        string Key(string name, char sep, int k)
        {
            if (_indexKeys.TryGetValue((name, sep, k), out string s)) return s;
            return _indexKeys[(name, sep, k)] = sep == '[' ? $"{name}[{k}]" : $"{name}#{k}";
        }
        string Key(string name, string member)
        {
            if (_memberKeys.TryGetValue((name, member), out string s)) return s;
            return _memberKeys[(name, member)] = $"{name}.{member}";
        }
        // A struct's fields in UStruct::SerializeBin's order with their names, read once per struct (as FieldsOf)
        readonly Dictionary<UELib.Core.UStruct, (UELib.Core.UProperty P, string Name)[]> _structFields = new(ReferenceEqualityComparer.Instance);
        (UELib.Core.UProperty P, string Name)[] StructFieldsOf(UELib.Core.UStruct def)
        {
            if (_structFields.TryGetValue(def, out var f)) return f;
            var l = new List<(UELib.Core.UProperty, string)>();
            foreach (UELib.Core.UProperty p in UEObject.SerializeBinFields(def)) l.Add((p, p.Name.ToString()));
            return _structFields[def] = l.ToArray();
        }

        // A class's own properties in declaration order with their names, read once per class (a loaded class's field list
        // does not change; a material object that changes is read again every frame it changes)
        readonly Dictionary<UELib.Core.UClass, (UELib.Core.UProperty P, string Name, string Outer)[]> _fields = new(ReferenceEqualityComparer.Instance);
        (UELib.Core.UProperty P, string Name, string Outer)[] FieldsOf(UELib.Core.UClass c)
        {
            if (_fields.TryGetValue(c, out var f)) return f;
            var l = new List<(UELib.Core.UProperty, string, string)>();
            foreach (UELib.Core.UProperty p in c.EnumerateFields<UELib.Core.UProperty>()) l.Add((p, p.Name.ToString(), p.Outer?.Name?.ToString()));
            return _fields[c] = l.ToArray();
        }

        static void Watch(Read rd, System.Collections.IList list)
        {
            object[] items = null;
            for (int i = rd.FreeItems.Count - 1; i >= 0 && items is null; i--)
                if (rd.FreeItems[i].Length == list.Count) { items = rd.FreeItems[i]; rd.FreeItems.RemoveAt(i); }
            items ??= new object[list.Count];
            list.CopyTo(items, 0);
            rd.Lists.Add((list, items, list is List<object> typed ? ListVersions.Of(typed) : -1));
        }

        // List<T>'s private mutation count (_version), read to skip comparing a script array's elements while it is unchanged
        // (lookup only). Without the field (another runtime's List<T>) every read answers -1 and the elements are compared.
        static class ListVersions
        {
            [System.Runtime.CompilerServices.UnsafeAccessor(System.Runtime.CompilerServices.UnsafeAccessorKind.Field, Name = "_version")]
            static extern ref int Field(List<object> list);
            static readonly bool s_on = Probe();
            static bool Probe()
            {
                try { var l = new List<object>(); int a = Field(l); l.Add(null); int b = Field(l); l[0] = null; return b != a && Field(l) != b; }
                catch (MissingFieldException) { return false; }
            }
            public static int Of(List<object> l) => s_on ? Field(l) & int.MaxValue : -1;
        }

        void Put(Read n, string key, UELib.Core.UProperty p, object v)
        {
            switch (p)
            {
                case UELib.Core.UByteProperty: case UELib.Core.UIntProperty: if (v != null) n.V[key] = unchecked((uint)Convert.ToInt64(v)); return;
                case UELib.Core.UBoolProperty: n.V[key] = v is true ? 1u : 0u; return;
                case UELib.Core.UFloatProperty: if (v != null) n.V[key] = BitConverter.SingleToUInt32Bits(Convert.ToSingle(v)); return;
                case UELib.Core.UClassProperty: return;
                // an actor is not walked (UShadowBitmapMaterial's ShadowActor: the compiler reads no actor, and its graph is the world's),
                // nor a package (Object.Outer of a map export with outer 0, UEHp3Boot: HP3_CH1CARPERETRACTUM's ColorModifier1/2, Poxie13's
                // Skins; tools/hp3/package_outer_check.sh). A UPackage has no script class, and no material body reads Outer (+0x18):
                // e.g. UModifier::RequiresSorting [HP3 thunk 0x10307c39, body 0x1032a430] reads only Material (+0x3c)
                case UELib.Core.UObjectProperty:
                    if (v != null && Resolve(v) is { IsPackage: false } o && !(o.Class is { } c && UEInterpreter.ClassIsA(c, "Actor"))) n.R[key] = NodeOf(o);
                    return;
                case UELib.Core.UArrayProperty ap:
                    {
                        var list = v as System.Collections.IList;
                        n.V[key] = (uint)(list?.Count ?? 0);
                        if (list != null) { Watch(n, list); for (int k = 0; k < list.Count; k++) Put(n, Key(key, '#', k), ap.InnerProperty, list[k]); }
                        return;
                    }
                case UELib.Core.UStructProperty sp:
                    {
                        if (v is null) return;
                        if (v is UEObject sb) n.Bags.Add((sb.Props, sb.Props.Version));
                        var (def, _) = ShippedLayout.ResolveStruct(sp.Struct);
                        foreach (var (f, fn) in StructFieldsOf(def))
                            Put(n, Key(key, fn), f, v is UEObject bag ? bag.GetProp(fn) : UEValue.GetStructMember(v, fn));
                        return;
                    }
                default: return;   // names, strings, delegates, classes: the compiler reads none of a material's
            }
        }
    }

    // The recorder: one method per slot, the original's argument order.
    public sealed class UE2RenderList
    {
        public readonly List<UE2RenderCommand> Commands;
        // commands: an empty list to record into (the frame owner's kept one); null: a new list
        public UE2RenderList(List<UE2RenderCommand> commands = null) { Commands = commands ?? new(); }
        // Cache ids the render device flushes after this list's commands (URenderDevice vtable +0x80 with the id, from the
        // vertex pool's tick: UE2SkeletalRender.EndScene). The frontend drops its cached resource for each.
        public readonly List<object> FlushedResources = new();
        // The texture nodes of LevelInfo.PrecacheMaterials as the level's precache Draw left them (UE2PlayerSceneNode
        // .Precache: the original precaches each of those materials on the device, RI vtable +0x3c): the frontend makes
        // their GPU textures with this frame, so that the first draw of one in play makes nothing (DECISIONS 2026-12-23,
        // rule 3). Empty in every other frame; not part of the frame file (a replay draws without it, the same pixels).
        public readonly List<object> PrecacheTextures = new();
        // NOT ORIGINAL (rule 3, DECISIONS 2026-12-24): the materials of the level's reach list (UEHp3Map.ReachMaterials: what the
        // loaded classes reference beyond the placed actors' Skins), added to the list above by the same precache Draw.
        // Null in every other frame.
        public Func<IEnumerable<object>> ReachMaterials;
        // UGameEngine::Draw's RenderMovie after the list (UEHp3Movie.RenderMovie): the whole back buffer as X8R8G8B8 rows (B, G, R,
        // 0; Width x Height x 4 bytes) that replace what the list drew; null when no movie plays.
        public byte[] MovieSurface;
        // the surface's size and where the frontend puts it on the frame (equal to the frame: replaced as is; else scaled into
        // the rect over black, the port's 4:3 movie region, NOT ORIGINAL: UEHp3Movie.RenderMovie)
        public int MovieWidth, MovieHeight;
        public (int X, int Y, int W, int H) MovieRect;
        // Core's SetMaterial (null: SetMaterial records the material only). The interface state it reads is tracked here
        // from the recorded slots, with the state stack: PushState copies, PopState restores [HP3 D3DDrv 0x10019a30 / 0x1001dc10].
        public UE2MaterialBinder Binder;
        UE2MaterialState _ms = new();
        readonly Stack<UE2MaterialState> _msSaved = new();
        // Called with each command as it is recorded (judges read mutable objects, e.g. a reused static material, at the call).
        public Action<UE2RenderCommand> OnCommand;
        // Test aid (the frame census journal, runtime_poc HP3_BOOT_DRAWLOG): (command index, scope, object) at a traced render
        // function's entry and (index, null, null) at its exit, the live probe's "> scope" / "< scope" lines; null: not recorded.
        public List<(int At, string Scope, object Obj)> Scopes;
        // Test aid (the same journal): a text the recorder attaches to a command at its call (a projector material's Projected
        // and its ShadowActor, read before the reused static material is rewritten); null: not recorded.
        public Dictionary<UE2RenderCommand, string> Notes;
        public void EnterScope(string scope, object obj) => Scopes?.Add((Commands.Count, scope, obj));
        public void LeaveScope() => Scopes?.Add((Commands.Count, null, null));
        UE2RenderCommand Add(UE2RenderSlot s, int[] i = null, float[] f = null, object r = null)
        {
            // the command and the argument arrays its callers pass: UE2FrameRecycle (new objects, or a released frame's)
            UE2RenderCommand c = UE2FrameRecycle.RentCommand();
            c.Slot = s; c.I = i ?? System.Array.Empty<int>(); c.F = f ?? System.Array.Empty<float>(); c.Ref = r;
            Commands.Add(c); OnCommand?.Invoke(c); return c;
        }
        public void PushState()
        {
            Add(UE2RenderSlot.PushState); _msSaved.Push(_ms);
            _ms = t_freeStates is { Count: > 0 } free ? free.Pop().CopyFrom(_ms) : _ms.Clone();
        }
        // allocation only: the state a PopState left (nothing but the list's _ms refers to a state) is the copy of a later PushState
        [ThreadStatic] static Stack<UE2MaterialState> t_freeStates;
        // An empty stack: the original stops with GError "PopState stack underflow" [HP3 D3DDrv 0x1001dc62].
        public void PopState()
        {
            if (_msSaved.Count == 0) throw new InvalidOperationException("PopState stack underflow");
            Add(UE2RenderSlot.PopState);
            if ((t_freeStates ??= new()).Count < 64) t_freeStates.Push(_ms);
            _ms = _msSaved.Pop();
        }
        // SetRenderTarget(FRenderTarget*) (slot 2): the frontend draws into the target object (UE2RenderTarget) until a
        // PopState restores the saved one. D3DDrv's answer (false when it cannot make the target) is not modelled: true.
        public bool SetRenderTarget(object target) { Add(UE2RenderSlot.SetRenderTarget, null, null, target); return true; }

        // FShadowRenderInterface [HP3 Engine vtable 0x10679650] in front of this list while UShadowBitmapMaterial::Get draws
        // its actor (null: none): slots 7..13 return at once [0x104dfd80..0x104dfe40], SetMaterial substitutes
        // [0x104e0400]; every other slot goes on to this list.
        public UE2ShadowInterface Shadow;

        public void SetCullMode(int mode) { if (Shadow is null) Add(UE2RenderSlot.SetCullMode, UE2FrameRecycle.Ints(mode)); }
        // Clear(UseColor, Color, UseDepth, Depth, UseStencil, StencilValue) (added by the bsp track's frame owner)
        public void Clear(bool useColor, uint color, bool useDepth, float depth, bool useStencil, int stencil)
            => Add(UE2RenderSlot.Clear, UE2FrameRecycle.Ints(useColor ? 1 : 0, (int)color, useDepth ? 1 : 0, useStencil ? 1 : 0, stencil), UE2FrameRecycle.Floats(depth));
        public void SetAmbientLight(uint color) { if (Shadow is null) Add(UE2RenderSlot.SetAmbientLight, UE2FrameRecycle.Ints((int)color)); }
        // EnableLighting(UseDynamic, UseStatic, Modulate2X, Lightmap, LightingOnly, LitSphere)
        // Original: D3DDrv.dll not exported: FUN_1001af80 [HP3 0x1001af80] (slot 9): +0x1a0 the lightmap's FD3DTexture (0 without
        // one), +0x19c LightingOnly, +0x190 UseDynamic, +0x194 UseStatic, +0x198 Modulate2X, +0x1a4 the sphere
        public void EnableLighting(bool dynamic, bool stat, bool mod2x, object lightmap, bool lightingOnly, in FSphere4 sphere)
        {
            if (Shadow != null) return;
            Add(UE2RenderSlot.EnableLighting, UE2FrameRecycle.Ints(dynamic ? 1 : 0, stat ? 1 : 0, mod2x ? 1 : 0, lightingOnly ? 1 : 0),
                UE2FrameRecycle.Floats(sphere.X, sphere.Y, sphere.Z, sphere.W), lightmap);
            _ms.Lightmap = lightmap != null; _ms.LightingOnly = lightingOnly; _ms.UseDynamicLighting = dynamic;
            _ms.UseStaticLighting = stat; _ms.Modulate2X = mod2x;
        }
        public void SetLight(int index, object light, float scale)
        {
            if (Shadow is null) Add(UE2RenderSlot.SetLight, UE2FrameRecycle.Ints(index), UE2FrameRecycle.Floats(scale), light).Light = (light as UE2SmLight ?? (light as UE2DynamicLight)?.Sm)?.Snapshot();
        }
        // SetGlobalColor(FColor) (slot 13, UMeshEmitter::RenderParticles per particle): the colour as its dword
        public void SetGlobalColor(uint color) { if (Shadow is null) Add(UE2RenderSlot.SetGlobalColor, UE2FrameRecycle.Ints((int)color)); }
        public void SetNPatchTesselation(float level) { if (Shadow is null) Add(UE2RenderSlot.SetNPatchTesselation, null, UE2FrameRecycle.Floats(level)); }
        // Original: D3DDrv.dll not exported: FUN_10017d80 [HP3 0x10017d80] (slot 14): type 1 copies the matrix to +0x78
        public void SetTransform(int type, float[] matrix16)
        {
            Add(UE2RenderSlot.SetTransform, UE2FrameRecycle.Ints(type), UE2FrameRecycle.FloatsCopy(matrix16));
            if (type == 1) _ms.View = UE2TickScratch.Copy(matrix16);   // read by the SetMaterial compiles of this list's recording only
        }
        // NOT ORIGINAL, render only (D-93 "HP3 display interpolation"): SetTransform with UE2RenderCommand.InterpKey; inside
        // an FShadowRenderInterface only a world transform's, as InterpShadow (the bitmap's own view stays the tick's). InterpActor: the actor
        // FDynamicActor::Render is drawing (UE2ActorRender), the key of its root transform.
        public object InterpActor;
        public void SetTransform(int type, float[] matrix16, object interpKey)
        {
            SetTransform(type, matrix16);
            if (Shadow is null) Commands[^1].InterpKey = interpKey;
            else if (type == 0) Commands[^1].InterpShadow = interpKey;
        }
        public void SetMaterial(object material, object interpKey)
        {
            SetMaterial(material);
            if (Shadow is null) Commands[^1].InterpKey = interpKey;
        }
        public void SetMaterial(object material)
        {
            if (Shadow != null) material = Shadow.Substitute(material, Binder);
            // compiled first: a ShadowBitmapMaterial's Get records its render while the original compiles (before the stages are set)
            UEMaterialPass[] passes = Binder?.Bind(material, _ms, this);
            var c = Add(UE2RenderSlot.SetMaterial, null, null, material);
            if (Binder != null) c.Passes = passes;
        }
        public void SetZBias(int bias) => Add(UE2RenderSlot.SetZBias, UE2FrameRecycle.Ints(bias));
        public void SetVertexStreams(int shader, UE2VertexStream[] streams) { var c = Add(UE2RenderSlot.SetVertexStreams, UE2FrameRecycle.Ints(shader)); c.Streams = streams; }
        public void SetIndexBuffer(UE2IndexBuffer buffer, int baseIndex) => Add(UE2RenderSlot.SetIndexBuffer, UE2FrameRecycle.Ints(baseIndex), null, buffer);
        public void SetDistanceFog(bool enable, float start, float end, uint color)
        {
            if (Shadow is null) Add(UE2RenderSlot.SetDistanceFog, UE2FrameRecycle.Ints(enable ? 1 : 0, (int)color), UE2FrameRecycle.Floats(start, end));
        }
        // The device places a dynamic stream / index buffer and returns where it starts; the list keeps that symbolic:
        // DrawPrimitive's index arguments taken from those returns are DynamicBase.
        public const int DynamicBase = -1;
        public void SetDynamicStream(int shader, UE2VertexStream stream) { var c = Add(UE2RenderSlot.SetDynamicStream, UE2FrameRecycle.Ints(shader)); c.Streams = new[] { stream }; }
        // The dynamic index buffer's start is symbolic too: DrawPrimitive's first index taken from its return is DynamicIndexBase.
        public const int DynamicIndexBase = -2;
        // (sm track, additive) a first index `offset` past that start: DynamicIndexBase - offset (offset 0 is DynamicIndexBase).
        public static int DynamicIndex(int offset) => DynamicIndexBase - offset;
        public void SetDynamicIndexBuffer(UE2IndexBuffer buffer, int baseVertexIndex) => Add(UE2RenderSlot.SetDynamicIndexBuffer, UE2FrameRecycle.Ints(baseVertexIndex), null, buffer);
        public void DrawPrimitive(int type, int firstIndex, int numPrimitives, int minIndex, int maxIndex)
            => Add(UE2RenderSlot.DrawPrimitive, UE2FrameRecycle.Ints(type, firstIndex, numPrimitives, minIndex, maxIndex));
        // A first index past the dynamic index buffer's start, DynamicIndexBase + indexOffset (I[5] = indexOffset).
        public void DrawPrimitiveAtDynamicIndex(int type, int indexOffset, int numPrimitives, int minIndex, int maxIndex)
            => Add(UE2RenderSlot.DrawPrimitive, UE2FrameRecycle.Ints(type, DynamicIndexBase, numPrimitives, minIndex, maxIndex, indexOffset));

        static string Fx(float f) => System.BitConverter.SingleToUInt32Bits(f).ToString("x8");
        // One comparable line per command: slot, integers, float bit patterns, the object's label (the caller names objects).
        public static string Line(UE2RenderCommand c, System.Func<object, string> label)
        {
            var sb = new StringBuilder(c.Slot.ToString());
            foreach (int v in c.I) sb.Append(' ').Append(v.ToString(CultureInfo.InvariantCulture));
            foreach (float v in c.F) sb.Append(' ').Append(Fx(v));
            if (c.Ref != null || c.Slot is UE2RenderSlot.SetMaterial or UE2RenderSlot.SetLight or UE2RenderSlot.SetIndexBuffer)
                sb.Append(" @").Append(label(c.Ref));
            if (c.Streams != null)
                foreach (var s in c.Streams)
                {
                    sb.Append(" [").Append(label(s.Owner)).Append(' ').Append(s.Kind);
                    if (s.Data != null) { sb.Append(' '); foreach (float f in s.Data) sb.Append(Fx(f)); }
                    sb.Append(']');
                }
            return sb.ToString();
        }
    }

    public struct FSphere4 { public float X, Y, Z, W; public FSphere4(float x, float y, float z, float w) { X = x; Y = y; Z = z; W = w; } }
}
