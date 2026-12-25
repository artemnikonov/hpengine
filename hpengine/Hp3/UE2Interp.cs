// HP3 display interpolation (NOT ORIGINAL, render only; D-93 "HP3 display interpolation", design
// in DECISIONS.md). Logic ticks follow the pacer (at most 90 a second,
// UEHp3Map.MinTickSeconds); the display frames between two ticks draw the current tick's finished frame with its tagged
// transforms placed between the previous tick's and the current one's: the camera's and the scene nodes' views
// (UE2RenderCommand.InterpKey a string) and the actors' root transforms (an actor object: skeletal, vertex and static meshes);
// skinned poses (the skin stream's positions and normals between the two ticks' streams of one mesh instance); sprite
// particles (moved back along their last tick's move); projections (a material stage generating coordinates from the camera
// space position or normal re-aimed at the interpolated camera; a blob shadow's projector moved between its own places at the
// two ticks (a rendered shadow: the actor in its bitmap is placed and posed between the ticks), in its material stages and in a projector batch's coordinates). Everything else
// Phase 3: the projection (SetTransform 2, FOV) with its view; an emitter's own transform (CoordinateSystem 1, by its owner's
// placement); mesh particles' transforms (a slot whose OldLocation is the previous tick's Location: the same particle); spark
// particles (moved back along their last move, as sprites); beam / ribbon / vertex-mesh vertices (between the previous tick's
// stream under the same UE2VertexStream.InterpKey and this one); actor lights' position, direction and radius (SetLight's
// FDynamicLight copy); a view cut Core marks (UE2FinishedFrame.ViewCut: the cutscene camera's instant moves) keeps every
// view and projection the tick's. Material time (2026-12-23): a pass stage whose matrix Core compiled from modifiers that read
// Level.TimeSeconds (TexPanner, TexRotator, TexOscillator), and a pass's TFACTOR from a FadeColor, are Core's own functions of the
// time (UEMaterialPass.TimeStage / TimeColor) evaluated at the time between the two ticks' (UE2FinishedFrame.LevelTime), as HP1's
// panning surfaces are (Interp.Lerp of the level clock). Everything else (the HUD, what is drawn at all, BSP dynamic light passes) is the current tick's.
// alpha = 1 is the tick's own list, untouched. Core's list is never written: a display frame is a copy of the command list
// with new SetTransform commands in place of the interpolated ones. Window thread only.
using HP1.UEScript;
using HP1.UEScript.Render;

namespace HPEngine.Hp3
{
    sealed class UE2Interp
    {
        // A tagged transform's identity across ticks: its key (an actor by reference, a scene node key by value) and the how-many-th
        // transform of that key in the frame (outside render targets).
        // Type: 0 a world transform, 1 a view, 2 a projection, 3 a vertex stream, 4 a skin stream; 5 / 6 a world transform / a skin stream
        // of an actor drawn into its shadow bitmap. A tag is a string (a scene node), a UE2InterpPart
        // (by value) or an actor (by reference).
        readonly struct Key : IEquatable<Key>
        {
            public readonly object Tag; public readonly int Type, Nth;
            public Key(object tag, int type, int nth) { Tag = tag; Type = type; Nth = nth; }
            public bool Equals(Key o) => Nth == o.Nth && Type == o.Type
                && (Tag is string s ? o.Tag is string t && s == t : Tag is UE2InterpPart p ? p.Equals(o.Tag as UE2InterpPart) : ReferenceEquals(Tag, o.Tag));
            public override bool Equals(object o) => o is Key k && Equals(k);
            public override int GetHashCode() => HashCode.Combine(Tag is string or UE2InterpPart ? Tag.GetHashCode() : System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(Tag), Type, Nth);
        }

        sealed class Table
        {
            // Frame: the tick's frame while it is the current one; HasFrame / ViewCut: what an older table still answers. An older
            // table drops the frame and what it no longer reads (Retire), so the history does not keep whole frames alive
            // across garbage collections (render scheduling only: the same values are read)
            public UE2FinishedFrame Frame;
            public bool HasFrame; public int ViewCut;
            public float LevelTime;
            // outside render targets: SetMaterial commands with a pass that depends on the time, and per such pass what of it
            // the display frames evaluate (bit k: stage k's matrix, bit 8: TFACTOR; checked against the tick's words, Timed)
            public readonly List<int> Time = new();
            public readonly Dictionary<UEMaterialPass, int> TimeOf = new(ReferenceEqualityComparer.Instance);
            public long Seq = long.MaxValue;   // the frame's sequence number (none: MaxValue); its arrays are held while the table is
            public void Retire(bool keepPoses)
            {
                Frame = null;
                At.Clear(); Tex.Clear(); SkinAt.Clear(); ShadowSkinAt.Clear(); Dyn.Clear(); VertAt.Clear(); LightAt.Clear(); Time.Clear(); TimeOf.Clear();
                // Follow is kept in both older tables (the jerk test)
                if (!keepPoses) { Skin.Clear(); Part.Clear(); Vert.Clear(); Light.Clear(); }
            }
            public readonly Dictionary<Key, float[]> M = new();
            public readonly List<(int Index, Key Key)> At = new();   // the tagged commands of the frame's list, in order
            // outside render targets: SetMaterial commands with a stage generating coordinates from camera space (and the index of
            // the view transform in effect, -1 none); skin streams by instance; dynamic streams with interpolation data
            public readonly List<(int Index, int View)> Tex = new();
            public readonly Dictionary<Key, float[]> Skin = new();
            public readonly List<(int Index, Key Key)> SkinAt = new(), ShadowSkinAt = new();
            public readonly List<int> Dyn = new();
            // a mesh particle's tag (its Location); vertex streams by their InterpKey; the first SetLight copy of each light
            public readonly Dictionary<Key, UE2InterpPart> Part = new();
            public readonly Dictionary<Key, float[]> Vert = new();
            public readonly List<(int Index, Key Key)> VertAt = new();
            public readonly Dictionary<object, UE2SmLight> Light = new(ReferenceEqualityComparer.Instance);
            public readonly List<int> LightAt = new();
            // where each projector following an actor was
            public readonly Dictionary<object, UEVector> Follow = new(ReferenceEqualityComparer.Instance);
            public void Note(UE2InterpFollow p) => Follow[p.Projector] = p.Location;
            // The table of a new tick's frame, in the object of the table the history dropped (allocation only: emptied
            // collections read as new ones).
            public void Begin(UE2FinishedFrame f)
            {
                Frame = f; HasFrame = f is not null; ViewCut = f?.ViewCut ?? 0; Seq = f?.Seq ?? long.MaxValue; LevelTime = f?.LevelTime ?? 0f;
                Time.Clear(); TimeOf.Clear(); M.Clear(); At.Clear(); Tex.Clear(); Skin.Clear(); SkinAt.Clear(); ShadowSkinAt.Clear(); Dyn.Clear();
                Part.Clear(); Vert.Clear(); VertAt.Clear(); Light.Clear(); LightAt.Clear(); Follow.Clear();
            }
        }

        Table _prev2, _prev, _cur;
        // Render scheduling only (the same values are drawn): a display frame's list and its posed / moved vertex streams are
        // built into buffers reused from the last display frame of the same stream (a display frame's list is executed before
        // the next one is built, and the device copies a draw's vertices at the draw); dropped with the tick frames' keys.
        sealed class StreamSlot { public float[] Buf; public readonly UE2VertexStream S = new(); public UE2VertexStream[] Arr; public readonly UE2RenderCommand Cmd = new(); }
        readonly Dictionary<Key, StreamSlot> _slots = new(), _slotsNext = new();
        readonly List<UE2RenderCommand> _copy = new();
        readonly Dictionary<float[], float[]> _posed = new(ReferenceEqualityComparer.Instance);   // a display frame's: a tick's skin stream -> its pose there
        public long Lerped, Cuts, Unmatched, InterpFrames;   // the run's counts: transforms placed between ticks, cut, without a previous one
        // the run's counts: skin streams posed between ticks, sprite streams moved, projections following an actor (material
        // passes and batch ranges), material passes re-aimed at an interpolated camera
        public long Poses, ShadowPoses, Particles, Projectors, Texgen;   // ShadowPoses: the poses drawn into an actor's shadow bitmap
        public int LastPoses, LastShadowPoses, LastParticles, LastProjectors, LastTexgen;   // the same, of the last display frame
        public int LastLerped;                                // the last display frame's interpolated transforms
        public int LastViews;                                 // of them views (SetTransform 1)
        // phase 3 (the run's / the last display frame's): mesh particles' transforms, emitters' own transforms, spark streams,
        // beam / ribbon streams, vertex-mesh frames, lights, projections; ViewCuts: tick frames whose view Core marked as a cut
        public long MeshParticles, EmitterTransforms, Sparks, EmitterStreams, VertFrames, Lights, Fovs, ViewCuts;
        public int LastMeshParticles, LastEmitterTransforms, LastSparks, LastEmitterStreams, LastVertFrames, LastLights, LastFovs;
        public bool LastViewCut;
        public long SweptCuts;          // view cuts the thresholds alone would have swept
        // material time (the run's): stage matrices and TFACTOR colours evaluated at a display frame's time; per tick frame,
        // stages left the tick's because the camera is in their matrix or they have none (TimeNotPlain) or because Core's
        // function at the tick's time is not the tick's words (TimeMismatch: a compile step the function does not know);
        // display frames whose tick pair's time ran backwards (TimeBackward: the tick's)
        public long TimeStages, TimeColors, TimeNotPlain, TimeMismatch, TimeBackward;
        public int LastTimeStages, LastTimeColors;
        public float LastTime = float.NaN;   // the last display frame's material time (NaN: the tick's)

        // HP3_MATERIAL_TIME_LOG=1 (a check aid, tools/hp3/material_time_check.py): of the list a shown frame executes (cmds; null:
        // the tick's own), the matrix translation (words 8, 9: a panner's offset) and TFACTOR of every pass stage Core gave
        // a function of the time (the current tick frame's, by its texture's label), and the frame's material time.
        public string TimeProbe(UE2FinishedFrame f, IReadOnlyList<UE2RenderCommand> cmds, Func<object, string> label)
        {
            if (_cur is null || !ReferenceEquals(_cur.Frame, f)) return null;
            var sb = new System.Text.StringBuilder();
            var seen = new HashSet<string>();
            sb.Append(System.Globalization.CultureInfo.InvariantCulture, $"time={(cmds is null || float.IsNaN(LastTime) ? f.LevelTime : LastTime):R} tick-time={f.LevelTime:R}");
            foreach (int i in _cur.Time)
            {
                UEMaterialPass[] core = f.List.Commands[i].Passes, shown = (cmds ?? f.List.Commands)[i].Passes;
                for (int p = 0; p < core.Length; p++)
                {
                    if (!_cur.TimeOf.TryGetValue(core[p], out int mask)) continue;
                    for (int k = 0; k < 8; k++)
                    {
                        if ((mask >> k & 1) == 0) continue;
                        string name = label(core[p].Tex[k]);
                        if (!seen.Add(name)) continue;
                        int at = 14 + 33 * k + 17;
                        sb.Append(System.Globalization.CultureInfo.InvariantCulture, $" | {name} use={shown[p].W[at - 1]} u={BitConverter.UInt32BitsToSingle(shown[p].W[at + 8]):R} v={BitConverter.UInt32BitsToSingle(shown[p].W[at + 9]):R}");
                    }
                    if ((mask & 0x100) != 0 && seen.Add("tfactor@" + i + "." + p)) sb.Append($" | tfactor {i}.{p}={shown[p].W[8]:x8}");
                }
            }
            return sb.ToString();
        }
        UE2FinishedFrame _sweptNoted;

        // Extract's counters, emptied per call (the window thread's scratch).
        readonly Dictionary<Key, int> _nth = new();
        readonly Dictionary<object, int> _skinNth = new(ReferenceEqualityComparer.Instance);
        readonly Stack<(bool, bool, int)> _saved = new();

        // spare: a table nothing reads any more (the one Advance dropped from the history), or null.
        Table Extract(UE2FinishedFrame f, Table spare)
        {
            Table t = spare ?? new Table();
            t.Begin(f);
            if (f?.List is null || f.List.MovieSurface is not null) return t;
            Dictionary<Key, int> nth = _nth; nth.Clear();
            Dictionary<object, int> skinNth = _skinNth; skinNth.Clear();
            Stack<(bool, bool, int)> saved = _saved; saved.Clear();
            bool inShadow = false;   // in a target an actor's shadow is drawn into
            bool inTarget = false;
            int view = -1;
            var cmds = f.List.Commands;
            for (int i = 0; i < cmds.Count; i++)
            {
                var c = cmds[i];
                switch (c.Slot)
                {
                    case UE2RenderSlot.PushState: saved.Push((inTarget, inShadow, view)); break;
                    case UE2RenderSlot.PopState: if (saved.Count > 0) (inTarget, inShadow, view) = saved.Pop(); break;
                    case UE2RenderSlot.SetRenderTarget: inTarget = c.Ref is not null; inShadow = false; break;
                    case UE2RenderSlot.SetTransform when inTarget && c.InterpShadow is { } sk && c.I[0] == 0 && c.F.Length == 16:
                        {
                            inShadow = true;
                            var k0 = new Key(sk, 5, -1);
                            int n = nth.GetValueOrDefault(k0);
                            nth[k0] = n + 1;
                            var k = new Key(sk, 5, n);
                            t.M[k] = c.F;
                            t.At.Add((i, k));
                            break;
                        }
                    case UE2RenderSlot.SetVertexStreams when inShadow && c.Streams is { Length: > 0 } hs && hs[0].Kind == "SkinStream"
                                                            && hs[0].Owner is not null && hs[0].Upload is not null && hs[0].Stride == 32:
                        {
                            var k0 = new Key(hs[0].Owner, 6, -1);
                            int n = nth.GetValueOrDefault(k0);
                            nth[k0] = n + 1;
                            var k = new Key(hs[0].Owner, 6, n);
                            t.Skin[k] = hs[0].Upload;
                            t.ShadowSkinAt.Add((i, k));
                            break;
                        }
                    case UE2RenderSlot.SetMaterial when !inTarget && c.Passes is not null:
                        if (CameraSpace(c.Passes))
                        {
                            t.Tex.Add((i, view));
                            if (c.InterpKey is UE2InterpFollow follow) t.Note(follow);
                        }
                        if (Timed(t, c.Passes)) t.Time.Add(i);
                        break;
                    case UE2RenderSlot.SetVertexStreams when !inTarget && c.Streams is { Length: > 0 } ss && ss[0].Kind == "SkinStream"
                                                            && ss[0].Owner is not null && ss[0].Upload is not null && ss[0].Stride == 32:
                        {
                            int n = skinNth.GetValueOrDefault(ss[0].Owner);
                            skinNth[ss[0].Owner] = n + 1;
                            var k = new Key(ss[0].Owner, 4, n);
                            t.Skin[k] = ss[0].Upload;
                            t.SkinAt.Add((i, k));
                            break;
                        }
                    case UE2RenderSlot.SetDynamicStream when !inTarget && c.Streams is { Length: > 0 } ds
                                                            && (ds[0].InterpDelta is not null || ds[0].InterpProjected is not null):
                        t.Dyn.Add(i);
                        if (ds[0].InterpProjected is { } projected) foreach (var r in projected) t.Note(r.Owner);
                        break;
                    case UE2RenderSlot.SetDynamicStream when !inTarget && c.Streams is { Length: > 0 } vs && vs[0].InterpKey is { } vk && vs[0].Data is not null:
                        {
                            var k0 = new Key(vk, 3, -1);
                            int n = nth.GetValueOrDefault(k0);
                            nth[k0] = n + 1;
                            var k = new Key(vk, 3, n);
                            t.Vert[k] = vs[0].Data;
                            t.VertAt.Add((i, k));
                            break;
                        }
                    case UE2RenderSlot.SetLight when !inTarget && c.Light is not null && c.Ref is not null:
                        t.Light.TryAdd(c.Ref, c.Light);
                        t.LightAt.Add(i);
                        break;
                    case UE2RenderSlot.SetTransform when !inTarget && c.InterpKey is not null && c.I.Length > 0 && c.I[0] is 0 or 1 or 2 && c.F.Length == 16:
                        {
                            var k0 = new Key(c.InterpKey, c.I[0], -1);   // views, projections and world transforms counted apart
                            int n = nth.GetValueOrDefault(k0);
                            nth[k0] = n + 1;
                            var k = new Key(c.InterpKey, c.I[0], n);
                            t.M[k] = c.F;
                            t.At.Add((i, k));
                            if (c.InterpKey is UE2InterpPart { HasLocation: true } part) t.Part[k] = part;
                            if (c.I[0] == 1) view = i;
                            break;
                        }
                    case UE2RenderSlot.SetTransform when !inTarget && c.I.Length > 0 && c.I[0] == 1:
                        view = i;
                        break;
                }
            }
            return t;
        }

        // A pass stage whose texture matrix holds the camera (UEMaterialPass.CameraStage, set by Core's compiler) and transforms
        // coordinates generated from camera space (D3DTSS_TEXCOORDINDEX high word 1 normal, 2 position, 3 reflection vector;
        // UseTransform set; words 14 + 33 k, UEMaterialCompiler's layout).
        static bool CameraSpace(UEMaterialPass[] passes)
        {
            foreach (var p in passes) for (int k = 0; k < (int)p.W[13] && k < 8; k++) if (Generated(p, k) != 0) return true;
            return false;
        }
        static uint Generated(UEMaterialPass p, int k) =>
            p.CameraStage[k] != 0 && p.W[14 + 33 * k + 16] != 0 ? p.W[14 + 33 * k + 14] >> 16 : 0u;

        // Whether a display frame evaluates any of the passes at its own time; per pass (once per tick frame) what of it:
        // a stage whose matrix is the modifiers' alone (Plain) and a TFACTOR, each only when Core's function at the tick's
        // time gives the tick's words bit for bit (so the function is the compile's, whatever the compile did after it).
        bool Timed(Table t, UEMaterialPass[] passes)
        {
            bool any = false;
            foreach (var p in passes)
            {
                if (p.TimeStage is null && p.TimeColor is null) continue;
                if (!t.TimeOf.TryGetValue(p, out int mask))
                {
                    for (int k = 0; p.TimeStage is not null && k < (int)p.W[13] && k < 8; k++)
                    {
                        if (p.TimeStage[k] is not { } ts) continue;
                        if (!ts.Plain || p.CameraStage[k] != 0) { TimeNotPlain++; continue; }
                        float[] m = ts.Matrix(t.LevelTime, presented: false);
                        int at = 14 + 33 * k;
                        bool same = true;
                        if (p.W[at + 16] != 0) for (int e = 0; same && e < 16; e++) same = p.W[at + 17 + e] == BitConverter.SingleToUInt32Bits(m[e]);
                        else for (int e = 0; same && e < 16; e++) same = m[e] == (e % 5 == 0 ? 1f : 0f);   // the transform off: the identity
                        if (same) mask |= 1 << k; else TimeMismatch++;
                    }
                    if (p.TimeColor is { } tc) { if (tc.Color(t.LevelTime) == p.W[8]) mask |= 0x100; else TimeMismatch++; }
                    t.TimeOf[p] = mask;
                }
                any |= mask != 0;
            }
            return any;
        }

        // A new tick's frame (the one the next display frames end at). A frame of another map, a refused one or a movie forgets
        // the history: the first display frames after it are the tick's own.
        public void Advance(UE2FinishedFrame f)
        {
            if (_cur is not null && ReferenceEquals(_cur.Frame, f)) return;
            Table dropped = _prev2;
            _prev2 = _prev; _prev = _cur; _cur = Extract(f, dropped);
            foreach (var (_, k) in _cur.SkinAt) if (_slots.Remove(k, out var sl)) _slotsNext[k] = sl;
            foreach (var (_, k) in _cur.ShadowSkinAt) if (_slots.Remove(k, out var sl)) _slotsNext[k] = sl;
            foreach (var (_, k) in _cur.VertAt) if (_slots.Remove(k, out var sl)) _slotsNext[k] = sl;
            // a dropped slot's buffer is forgotten with it (nothing rewrites it again: a frame still holding it draws fixed values)
            foreach (var sl in _slots.Values) if (sl.Buf is not null) _slotBufs.Remove(sl.Buf);
            _slots.Clear();
            foreach (var kv in _slotsNext) _slots[kv.Key] = kv.Value;
            _slotsNext.Clear();
            _prev2?.Retire(false);   // only its world transforms are read (the jerk test)
            _prev?.Retire(true);
            if (_prev is { HasFrame: true } && f is not null && f.ViewCut != _prev.ViewCut) { ViewCuts++; Console.WriteLine($"[HP3] view cut: frame {f.Name}"); }
        }
        // _timedPass: one Build's copies (cleared at its start), _sweptNoted: the last frame a swept cut was logged for; kept past
        // a travel each held that frame's level (its binder, frame owner and level) until a timed frame / the next such cut came
        public void Reset() { _prev2 = _prev = _cur = null; _slots.Clear(); _slotBufs.Clear(); _timedPass.Clear(); _sweptNoted = null; }
        // the pose arrays the history holds (HP3_OVERLAP_CHECK)
        public void HeldPoses(List<float[]> into) { foreach (var t in new[] { _prev2, _prev, _cur }) if (t is not null) into.AddRange(t.Skin.Values); }
        // the lowest sequence number of the tick frames whose arrays the history still reads (UE2FrameRecycle; MaxValue: none)
        public long OldestSeq => Math.Min(_prev2?.Seq ?? long.MaxValue, Math.Min(_prev?.Seq ?? long.MaxValue, _cur?.Seq ?? long.MaxValue));

        // The command list of the display frame at alpha (0 < alpha < 1) between the previous tick's frame and f; null: f's own
        // list (alpha 1, no previous frame, nothing tagged moved).
        public IReadOnlyList<UE2RenderCommand> Build(UE2FinishedFrame f, float alpha)
        {
            LastLerped = LastViews = LastPoses = LastShadowPoses = LastParticles = LastProjectors = LastTexgen = LastTimeStages = LastTimeColors = 0;
            LastTime = float.NaN;
            long p0 = Poses, sp0 = ShadowPoses, q0 = Particles, r0 = Projectors, t0 = Texgen;
            long m0 = MeshParticles, e0 = EmitterTransforms, s0 = Sparks, b0 = EmitterStreams, v0 = VertFrames, l0 = Lights, f0 = Fovs;
            var built = BuildCore(f, alpha);
            LastPoses = (int)(Poses - p0); LastShadowPoses = (int)(ShadowPoses - sp0); LastParticles = (int)(Particles - q0); LastProjectors = (int)(Projectors - r0); LastTexgen = (int)(Texgen - t0);
            LastMeshParticles = (int)(MeshParticles - m0); LastEmitterTransforms = (int)(EmitterTransforms - e0); LastSparks = (int)(Sparks - s0);
            LastEmitterStreams = (int)(EmitterStreams - b0); LastVertFrames = (int)(VertFrames - v0); LastLights = (int)(Lights - l0); LastFovs = (int)(Fovs - f0);
            return built;
        }

        IReadOnlyList<UE2RenderCommand> BuildCore(UE2FinishedFrame f, float alpha)
        {
            if (alpha >= 1f || _cur is null || !ReferenceEquals(_cur.Frame, f) || _prev is null) return null;
            var cmds = f.List.Commands;
            // Core marked this tick's view a cut (the cutscene camera's instant move): views and projections stay the tick's
            bool viewCut = LastViewCut = _prev.HasFrame && f.ViewCut != _prev.ViewCut;
            var cutViews = new HashSet<string>();
            List<UE2RenderCommand> copy = null;
            var cut = new HashSet<object>(ReferenceEqualityComparer.Instance);
            foreach (var (i, k) in _cur.At)
            {
                var c = cmds[i];
                if (!_prev.M.TryGetValue(k, out float[] m0)) { Unmatched++; continue; }
                float[] m1 = c.F;
                if (k.Type is 1 or 2 && viewCut)
                {
                    if (k.Tag is string vs) cutViews.Add(vs);
                    // the camera's view the distance / angle thresholds alone would have swept (once per tick frame)
                    if (k.Type == 1 && k.Tag is "view" && k.Nth == 0 && !Same(m0, m1) && LerpView(m0, m1, alpha) is not null && !ReferenceEquals(_sweptNoted, f))
                    {
                        _sweptNoted = f; SweptCuts++;
                        Console.WriteLine($"[HP3] view cut: frame {f.Name}: within the distance / angle thresholds (Core's mark only)");
                    }
                    continue;
                }
                if (Same(m0, m1)) continue;
                // a mesh particle: only the same particle (this tick's OldLocation is the previous tick's Location)
                if (_cur.Part.TryGetValue(k, out var part)
                    && !(_prev.Part.TryGetValue(k, out var was) && was.Location.x == part.OldLocation.x && was.Location.y == part.OldLocation.y && was.Location.z == part.OldLocation.z))
                    continue;
                // a projection (FOV) follows its view: not when that view was cut
                if (k.Type == 2)
                {
                    if (k.Tag is string ps && cutViews.Contains(ps)) continue;
                    copy ??= Copy(cmds);
                    var pm = new float[16];
                    for (int e = 0; e < 16; e++) pm[e] = m0[e] + (m1[e] - m0[e]) * alpha;
                    copy[i] = new UE2RenderCommand { Slot = c.Slot, I = c.I, F = pm, Ref = c.Ref, InterpKey = c.InterpKey };
                    Fovs++;
                    continue;
                }
                // JERK (HP1's rule, HPEngine.Interp.IsJerk): the step this tick differs from the last one's by more than CutJerk
                if (_prev2 is not null && _prev2.M.TryGetValue(k, out float[] mm) && k.Type is 0 or 5
                    && Interp.IsJerk(T(mm), T(m0), T(m1))) { Cuts++; Cut(k, cut, cutViews); continue; }
                float[] m = k.Type == 1 ? LerpView(m0, m1, alpha) : LerpWorld(m0, m1, alpha);
                if (m is null) { Cuts++; Cut(k, cut, cutViews); continue; }
                copy ??= Copy(cmds);
                copy[i] = new UE2RenderCommand { Slot = c.Slot, I = c.I, F = m, Ref = c.Ref, InterpKey = c.InterpKey };
                if (k.Tag is UE2InterpPart ip) { if (ip.HasLocation) MeshParticles++; else EmitterTransforms++; }
                if (k.Type == 1) LastViews++;
                LastLerped++;
            }
            float b = 1f - alpha;
            // beam / ribbon / vertex-mesh vertices between the previous tick's stream under the same key and this one's
            foreach (var (i, k) in _cur.VertAt)
            {
                var part = (UE2InterpPart)k.Tag;
                if (part.Actor is not null && cut.Contains(part.Actor) || !_prev.Vert.TryGetValue(k, out float[] s0)) continue;
                var c = cmds[i];
                UE2VertexStream st = c.Streams[0];
                float[] s1 = st.Data;
                if (s0.Length != s1.Length || ReferenceEquals(s0, s1)) continue;
                bool normals = st.Kind == "VertStream" && st.Stride == 32;
                if (!normals && st.Stride / 4 < 3) continue;
                var sl = Slot(k, s1.Length);
                if (!(normals ? LerpSkin(s0, s1, alpha, sl.Buf) : LerpPositions(s0, s1, st.Stride / 4, alpha, sl.Buf))) continue;
                copy ??= Copy(cmds);
                var nc = SlotCommand(sl, c, st); sl.S.Data = sl.Buf;
                copy[i] = nc;
                if (normals) VertFrames++; else EmitterStreams++;
            }
            // lights: an FDynamicLight's position, direction and radius between the previous tick's copy and this one's
            foreach (int i in _cur.LightAt)
            {
                var c = cmds[i];
                if (!_prev.Light.TryGetValue(c.Ref, out var l0) || c.Light is not { } l1) continue;
                if (l0.Position.Equals(l1.Position) && l0.Direction.Equals(l1.Direction) && l0.Radius == l1.Radius) continue;
                float dx = l1.Position.x - l0.Position.x, dy = l1.Position.y - l0.Position.y, dz = l1.Position.z - l0.Position.z;
                if (dx * dx + dy * dy + dz * dz > Interp.CutDistance * Interp.CutDistance) continue;
                var nl = l1.Snapshot();
                nl.Position = new UEVector(l0.Position.x + dx * alpha, l0.Position.y + dy * alpha, l0.Position.z + dz * alpha);
                nl.Radius = l0.Radius + (l1.Radius - l0.Radius) * alpha;
                if (!l0.Direction.Equals(l1.Direction))
                {
                    double x = l0.Direction.x + (l1.Direction.x - l0.Direction.x) * alpha, y = l0.Direction.y + (l1.Direction.y - l0.Direction.y) * alpha,
                           z = l0.Direction.z + (l1.Direction.z - l0.Direction.z) * alpha, n = Math.Sqrt(x * x + y * y + z * z),
                           n1 = Math.Sqrt((double)l1.Direction.x * l1.Direction.x + (double)l1.Direction.y * l1.Direction.y + (double)l1.Direction.z * l1.Direction.z);
                    if (n > 0) nl.Direction = new UEVector((float)(x / n * n1), (float)(y / n * n1), (float)(z / n * n1));
                }
                copy ??= Copy(cmds);
                copy[i] = new UE2RenderCommand { Slot = c.Slot, I = c.I, F = c.F, Ref = c.Ref, Light = nl };
                Lights++;
            }
            // poses: the skin stream's positions and normals between the previous tick's stream of the instance and this one's
            // (an actor's shadow draws the same stream: the display frame's pose of it is used again)
            _posed.Clear();
            for (int at = 0; at < _cur.SkinAt.Count + _cur.ShadowSkinAt.Count; at++)
            {
                var (i, k) = at < _cur.SkinAt.Count ? _cur.SkinAt[at] : _cur.ShadowSkinAt[at - _cur.SkinAt.Count];
                if (cut.Contains(k.Tag) || !_prev.Skin.TryGetValue(k, out float[] s0)) continue;
                var c = cmds[i];
                UE2VertexStream st = c.Streams[0];
                float[] s1 = st.Upload;
                if (s0.Length != s1.Length || ReferenceEquals(s0, s1)) continue;
                StreamSlot sl;
                float[] buf;
                if (k.Type == 6 && _posed.TryGetValue(s1, out buf))
                {
                    if (!_slots.TryGetValue(k, out sl)) _slots[k] = sl = new StreamSlot();
                    sl.Arr ??= new[] { sl.S };
                }
                else
                {
                    sl = Slot(k, s1.Length); buf = sl.Buf;
                    if (!LerpSkin(s0, s1, alpha, buf)) continue;
                    _posed[s1] = buf;
                }
                copy ??= Copy(cmds);
                // the same cache id: an upload of its own (the device compares the data's identity: the slot's buffer differs from
                // the tick's array, and a display frame drawing the slot's buffer again copies its new values at the draw)
                var nc = SlotCommand(sl, c, st); sl.S.Upload = buf;
                copy[i] = nc;
                Poses++;
                if (k.Type == 6) ShadowPoses++;
            }
            // sprite particles moved back along their last move; projector batch coordinates moved with the projector
            foreach (int i in _cur.Dyn)
            {
                var c = cmds[i];
                UE2VertexStream st = c.Streams[0];
                float[] data = null;
                if (st.InterpDelta is { } dl && dl.Length * st.Stride == st.Data.Length * 12)
                {
                    data = (float[])st.Data.Clone();
                    int fl = st.Stride / 4;
                    for (int v = 0, o = 0; v < dl.Length / 3; v++, o += fl)
                    {
                        float dx = dl[3 * v], dy = dl[3 * v + 1], dz = dl[3 * v + 2];
                        if (dx * dx + dy * dy + dz * dz > Interp.CutDistance * Interp.CutDistance) continue;
                        data[o] -= b * dx; data[o + 1] -= b * dy; data[o + 2] -= b * dz;
                    }
                    if (st.Kind == "SparkParticleVertexStream") Sparks++; else Particles++;   // the spark emitter's stream kind
                }
                if (st.InterpProjected is { } pr && st.Stride >= 28)
                    foreach (var r in pr)
                    {
                        if (Back(r.Owner, alpha) is not { } back) continue;
                        data ??= (float[])st.Data.Clone();
                        int fl = st.Stride / 4;
                        for (int v = r.First, o = r.First * fl; v < r.First + r.Count && o + 6 < data.Length; v++, o += fl)
                        {
                            double x = data[o], y = data[o + 1], z = data[o + 2];
                            double px = x * back[0] + y * back[4] + z * back[8] + back[12];
                            double py = x * back[1] + y * back[5] + z * back[9] + back[13];
                            double pz = x * back[2] + y * back[6] + z * back[10] + back[14];
                            float[] mx = r.Matrix;
                            data[o + 4] = (float)(px * mx[0] + py * mx[4] + pz * mx[8] + mx[12]);
                            data[o + 5] = (float)(px * mx[1] + py * mx[5] + pz * mx[9] + mx[13]);
                            data[o + 6] = (float)(px * mx[2] + py * mx[6] + pz * mx[10] + mx[14]);
                        }
                        Projectors++;
                    }
                if (data is null) continue;
                copy ??= Copy(cmds);
                var ns = Clone(st); ns.Data = data;
                copy[i] = new UE2RenderCommand { Slot = c.Slot, I = c.I, F = c.F, Ref = c.Ref, Streams = new[] { ns } };
            }
            // material time: Core's functions of Level.TimeSeconds at the time between the two ticks' (the alpha every other
            // interpolation here uses). The same time on both ticks (a pause) or a time that ran backwards: the tick's.
            if (_cur.Time.Count > 0 && _prev.HasFrame)
            {
                float t0 = _prev.LevelTime, t1 = _cur.LevelTime;
                if (t1 < t0) TimeBackward++;
                else if (t1 > t0)
                {
                    float time = LastTime = Math.Clamp(t0 + (t1 - t0) * alpha, t0, t1);
                    _timedPass.Clear();
                    foreach (int i in _cur.Time)
                    {
                        var c = cmds[i];
                        var passes = new UEMaterialPass[c.Passes.Length];
                        for (int p = 0; p < passes.Length; p++)
                        {
                            UEMaterialPass src = c.Passes[p];
                            if (!_cur.TimeOf.TryGetValue(src, out int mask) || mask == 0) { passes[p] = src; continue; }
                            if (_timedPass.TryGetValue(src, out UEMaterialPass np)) { passes[p] = np; continue; }
                            np = new UEMaterialPass();
                            Array.Copy(src.W, np.W, src.W.Length); Array.Copy(src.Tex, np.Tex, src.Tex.Length);
                            Array.Copy(src.CameraStage, np.CameraStage, np.CameraStage.Length);
                            for (int k = 0; k < 8; k++)
                            {
                                if ((mask >> k & 1) == 0) continue;
                                float[] m = src.TimeStage[k].Matrix(time, presented: true);
                                int at = 14 + 33 * k;
                                for (int e = 0; e < 16; e++) np.W[at + 17 + e] = BitConverter.SingleToUInt32Bits(m[e]);
                                np.W[at + 16] = 1;   // UseTransform (off at the tick only when its matrix was the identity)
                                TimeStages++; LastTimeStages++;
                            }
                            if ((mask & 0x100) != 0) { np.W[8] = src.TimeColor.Color(time); TimeColors++; LastTimeColors++; }
                            _timedPass[src] = passes[p] = np;
                        }
                        copy ??= Copy(cmds);
                        copy[i] = new UE2RenderCommand { Slot = c.Slot, I = c.I, F = c.F, Ref = c.Ref, Passes = passes, InterpKey = c.InterpKey };
                    }
                }
            }
            // camera space coordinates (V the tick's view, V' the display frame's, back the inverse of a projector's move,
            // identity otherwise): S = inverse(V) * M becomes inverse(V') * back * V * S (a direction: no translation);
            // S = transpose(V * M) (the reflection cube) becomes S * transpose(V' * inverse(V))
            foreach (var (i, vi) in _cur.Tex)
            {
                var c = copy is not null ? copy[i] : cmds[i];   // with its material time, if any
                float[] v1 = vi >= 0 ? cmds[vi].F : null, vn = vi >= 0 && copy is not null ? copy[vi].F : v1;
                float[] back = c.InterpKey is UE2InterpFollow follow ? Back(follow, alpha) : null;
                if (back is null && ReferenceEquals(vn, v1)) continue;
                if (v1 is null || InverseAffine(vn) is not { } ivn || InverseAffine(v1) is not { } iv1) continue;
                float[] x = Mul4(back is null ? ivn : Mul4(ivn, back), v1);
                float[] xr = (float[])x.Clone(); xr[12] = xr[13] = xr[14] = 0f;
                float[] y = Mul4(vn, iv1), yt = new float[16];
                for (int r0 = 0; r0 < 4; r0++) for (int c0 = 0; c0 < 4; c0++) yt[r0 * 4 + c0] = y[c0 * 4 + r0];
                var passes = new UEMaterialPass[c.Passes.Length];
                for (int p = 0; p < passes.Length; p++)
                {
                    UEMaterialPass src = c.Passes[p], np = new UEMaterialPass();
                    Array.Copy(src.W, np.W, src.W.Length); Array.Copy(src.Tex, np.Tex, src.Tex.Length);
                    for (int k = 0; k < (int)src.W[13] && k < 8; k++)
                    {
                        uint g = Generated(src, k);
                        if (g == 0) continue;
                        int at = 14 + 33 * k + 17;
                        var sm = new float[16];
                        for (int e = 0; e < 16; e++) sm[e] = BitConverter.UInt32BitsToSingle(src.W[at + e]);
                        float[] r = src.CameraStage[k] == 2 ? Mul4(sm, yt) : Mul4(g == 2 ? x : xr, sm);   // 2: the position; 1, 3: a direction
                        for (int e = 0; e < 16; e++) np.W[at + e] = BitConverter.SingleToUInt32Bits(r[e]);
                    }
                    passes[p] = np;
                }
                copy ??= Copy(cmds);
                copy[i] = new UE2RenderCommand { Slot = c.Slot, I = c.I, F = c.F, Ref = c.Ref, Passes = passes, InterpKey = c.InterpKey };
                if (back is not null) Projectors++; else Texgen++;
            }
            Lerped += LastLerped;
            if (copy is not null) InterpFrames++;
            return copy;
        }

        // The translation from a following projector's place in the display frame at alpha to the tick's (a ShadowProjector never
        // turns by itself: its LightDirection is fixed); null: it did not move, it is new, or the move is a cut.
        float[] Back(UE2InterpFollow p, float alpha)
        {
            if (!_prev.Follow.TryGetValue(p.Projector, out var p0)) return null;
            UEVector p1 = _cur.Follow[p.Projector];
            float dx = p1.x - p0.x, dy = p1.y - p0.y, dz = p1.z - p0.z;
            if (dx == 0f && dy == 0f && dz == 0f || dx * dx + dy * dy + dz * dz > Interp.CutDistance * Interp.CutDistance) return null;
            if (_prev2 is not null && _prev2.Follow.TryGetValue(p.Projector, out var pp) && Interp.IsJerk(pp, p0, p1)) return null;
            float b = 1f - alpha;
            return new[] { 1f, 0, 0, 0, 0, 1f, 0, 0, 0, 0, 1f, 0, b * dx, b * dy, b * dz, 1f };
        }
        readonly Dictionary<UEMaterialPass, UEMaterialPass> _timedPass = new(ReferenceEqualityComparer.Instance);

        List<UE2RenderCommand> Copy(IReadOnlyList<UE2RenderCommand> cmds)
        {
            _copy.Clear();
            if (cmds is List<UE2RenderCommand> l) _copy.AddRange(l); else for (int i = 0; i < cmds.Count; i++) _copy.Add(cmds[i]);
            return _copy;
        }
        // The slot buffers: rewritten in place by every display frame under the same cache id and revision, so the device must
        // not keep what it built from one (UE2GpuDevice.Volatile)
        readonly HashSet<float[]> _slotBufs = new(ReferenceEqualityComparer.Instance);
        public bool SlotBuffer(float[] a) => _slotBufs.Contains(a);
        // the key's reused stream slot, its buffer at n floats
        StreamSlot Slot(Key k, int n)
        {
            if (!_slots.TryGetValue(k, out var sl)) _slots[k] = sl = new StreamSlot();
            if (sl.Buf is null || sl.Buf.Length != n) { if (sl.Buf is not null) _slotBufs.Remove(sl.Buf); _slotBufs.Add(sl.Buf = new float[n]); }
            sl.Arr ??= new[] { sl.S };
            return sl;
        }
        // the command of a slot: c's arguments with the slot's stream (a copy of st with Data / Upload set by the caller)
        static UE2RenderCommand SlotCommand(StreamSlot sl, UE2RenderCommand c, UE2VertexStream st)
        {
            CopyInto(st, sl.S);
            var nc = sl.Cmd;
            nc.Slot = c.Slot; nc.I = c.I; nc.F = c.F; nc.Ref = c.Ref; nc.Streams = sl.Arr;
            nc.Passes = null; nc.Light = null; nc.InterpKey = null;
            return nc;
        }

        static void Cut(Key k, HashSet<object> cut, HashSet<string> cutViews)
        {
            if (k.Tag is string v) cutViews.Add(v);
            else if (k.Tag is UE2InterpPart p) { if (p.Slot < 0 && p.Actor is not null) cut.Add(p.Actor); }
            else cut.Add(k.Tag);
        }

        // Positions (floats 0..2 of each `fl`-float vertex) between the two ticks; a vertex moving more than CutDistance keeps the
        // whole stream the tick's (null).
        // d: the output (s1's length), false: cut (d's contents then undefined).
        static bool LerpPositions(float[] s0, float[] s1, int fl, float a, float[] d)
        {
            if (fl < 3) return false;
            Array.Copy(s1, d, s1.Length);
            for (int o = 0; o + 2 < d.Length; o += fl)
            {
                float dx = s1[o] - s0[o], dy = s1[o + 1] - s0[o + 1], dz = s1[o + 2] - s0[o + 2];
                if (dx * dx + dy * dy + dz * dz > Interp.CutDistance * Interp.CutDistance) return false;
                d[o] = s0[o] + dx * a; d[o + 1] = s0[o + 1] + dy * a; d[o + 2] = s0[o + 2] + dz * a;
            }
            return true;
        }

        // Positions (floats 0..2) and normals (3..5) of a 32-byte skin vertex between the two ticks; the normal renormalized. A
        // vertex moving more than CutDistance (an animation cut) keeps the whole stream the tick's (null).
        static bool LerpSkin(float[] s0, float[] s1, float a, float[] d)
        {
            Array.Copy(s1, d, s1.Length);
            for (int o = 0; o + 7 < d.Length; o += 8)
            {
                float dx = s1[o] - s0[o], dy = s1[o + 1] - s0[o + 1], dz = s1[o + 2] - s0[o + 2];
                if (dx * dx + dy * dy + dz * dz > Interp.CutDistance * Interp.CutDistance) return false;
                d[o] = s0[o] + dx * a; d[o + 1] = s0[o + 1] + dy * a; d[o + 2] = s0[o + 2] + dz * a;
                double nx = s0[o + 3] + (s1[o + 3] - s0[o + 3]) * a, ny = s0[o + 4] + (s1[o + 4] - s0[o + 4]) * a, nz = s0[o + 5] + (s1[o + 5] - s0[o + 5]) * a;
                double n = Math.Sqrt(nx * nx + ny * ny + nz * nz);
                if (n > 0) { d[o + 3] = (float)(nx / n); d[o + 4] = (float)(ny / n); d[o + 5] = (float)(nz / n); }
            }
            return true;
        }

        static UE2VertexStream Clone(UE2VertexStream s) { var n = new UE2VertexStream(); CopyInto(s, n); return n; }
        // n = a copy of s's device fields (the interpolation data left empty)
        static void CopyInto(UE2VertexStream s, UE2VertexStream n)
        {
            n.Owner = s.Owner; n.Kind = s.Kind; n.Stride = s.Stride; n.Data = s.Data; n.Components = s.Components;
            n.Revision = s.Revision; n.CacheId = s.CacheId; n.CacheSize = s.CacheSize; n.Upload = s.Upload;
            n.InterpDelta = null; n.InterpProjected = null; n.InterpKey = null;
        }

        // The log's counts (the run's, and the last display frame's).
        public string RunSummary() =>
            $"{Poses} poses ({ShadowPoses} in a shadow bitmap), {Particles} sprite streams, {Projectors} projections following an actor, {Texgen} camera-space stages re-aimed; "
            + $"{MeshParticles} mesh particles, {EmitterTransforms} emitter transforms, {Sparks} spark streams, {EmitterStreams} beam/ribbon streams, "
            + $"{VertFrames} vertex-mesh frames, {Lights} lights, {Fovs} projections; {ViewCuts} view cuts ({SweptCuts} within the thresholds); "
            + $"material time: {TimeStages} stage matrices, {TimeColors} colours ({TimeNotPlain} stages not plain, {TimeMismatch} not the tick's words, {TimeBackward} frames of a time running backwards)";
        public string LastSummary() =>
            $"{LastLerped} transforms interpolated ({LastViews} views), {LastPoses} poses ({LastShadowPoses} in a shadow bitmap), {LastParticles} sprite streams, {LastProjectors} projections following an actor, {LastTexgen} camera-space stages; "
            + $"{LastMeshParticles} mesh particles, {LastEmitterTransforms} emitter transforms, {LastSparks} spark streams, {LastEmitterStreams} beam/ribbon streams, "
            + $"{LastVertFrames} vertex-mesh frames, {LastLights} lights, {LastFovs} projections; view cut {(LastViewCut ? 1 : 0)}; "
            + $"material time: {LastTimeStages} stage matrices, {LastTimeColors} colours";

        // 4x4 product a * b (row vectors), float storage, double sums
        static float[] Mul4(float[] a, float[] b)
        {
            var r = new float[16];
            for (int i = 0; i < 4; i++)
                for (int j = 0; j < 4; j++)
                    r[i * 4 + j] = (float)((double)a[i * 4] * b[j] + (double)a[i * 4 + 1] * b[4 + j] + (double)a[i * 4 + 2] * b[8 + j] + (double)a[i * 4 + 3] * b[12 + j]);
            return r;
        }

        const double CosHalfCutAngle = 0.92387953251128674;   // cos(pi / 8): Interp.CutAngle (8192) is a quarter of pi
        static bool Same(float[] a, float[] b) { for (int i = 0; i < 16; i++) if (a[i] != b[i]) return false; return true; }
        static UEVector T(float[] m) => new(m[12], m[13], m[14]);
        static bool Affine(float[] m) => m[3] == 0f && m[7] == 0f && m[11] == 0f && m[15] == 1f;

        // A view (WorldToCamera): its inverse, the camera's placement, interpolated as a world transform, inverted back.
        static float[] LerpView(float[] w0, float[] w1, float a)
        {
            if (!Affine(w0) || !Affine(w1) || InverseAffine(w0) is not { } c0 || InverseAffine(w1) is not { } c1) return null;
            float[] c = LerpWorld(c0, c1, a);
            return c is null ? null : InverseAffine(c);
        }

        // A world transform (row vectors: v * M, the translation in row 3): the translation lerped; the 3x3 part as L0 * Rel^a
        // with Rel = L0^-1 * L1, a rotation when only the actor's rotation changed (a mesh's own scale and origin are the same
        // factor on the left of both): its quaternion nlerped from the identity. Rel not a rotation (DrawScale changed): the 3x3 lerped.
        // A cut (HPEngine.Interp: a step over CutDistance, a turn over CutAngle, a mirror flip) returns null: the tick's.
        static float[] LerpWorld(float[] m0, float[] m1, float a)
        {
            if (!Affine(m0) || !Affine(m1)) return null;
            float dx = m1[12] - m0[12], dy = m1[13] - m0[13], dz = m1[14] - m0[14];
            if (dx * dx + dy * dy + dz * dz > Interp.CutDistance * Interp.CutDistance) return null;
            var r = new float[16];
            D9 l0 = L(m0), l1 = L(m1);
            double d0 = Det(l0), d1 = Det(l1);
            if (d0 == 0 || d1 == 0 || (d0 < 0) != (d1 < 0)) return null;
            D9 rel = Mul(Inv(l0, d0), l1);
            D9 la;
            if (IsRotation(rel))
            {
                (double qw, double qx, double qy, double qz) = Quat(rel);
                // a turn over CutAngle (45 degrees, 8192 of 65536): qw = cos(turn / 2) below cos(22.5 degrees)
                if (qw < CosHalfCutAngle) return null;
                // nlerp from the identity (no trigonometry on render data in the frontend; at most 45 degrees per tick the
                // in-between angle is within 1.2 degrees of a slerp's)
                double w = 1 - a + a * qw, x = a * qx, y = a * qy, z = a * qz, n = Math.Sqrt(w * w + x * x + y * y + z * z);
                la = Mul(l0, FromQuat(w / n, x / n, y / n, z / n));
            }
            else
            {
                la = default;
                for (int i = 0; i < 9; i++) la[i] = l0[i] + (l1[i] - l0[i]) * a;
            }
            for (int row = 0; row < 3; row++) for (int col = 0; col < 3; col++) r[row * 4 + col] = (float)la[row * 3 + col];
            r[12] = m0[12] + dx * a; r[13] = m0[13] + dy * a; r[14] = m0[14] + dz * a; r[15] = 1f;
            return r;
        }

        static D9 L(float[] m) { D9 r = default; r[0] = m[0]; r[1] = m[1]; r[2] = m[2]; r[3] = m[4]; r[4] = m[5]; r[5] = m[6]; r[6] = m[8]; r[7] = m[9]; r[8] = m[10]; return r; }
        static double Det(in D9 m) => m[0] * (m[4] * m[8] - m[5] * m[7]) - m[1] * (m[3] * m[8] - m[5] * m[6]) + m[2] * (m[3] * m[7] - m[4] * m[6]);
        static D9 Inv(in D9 m, double d) => D9.Of(

            (m[4] * m[8] - m[5] * m[7]) / d, (m[2] * m[7] - m[1] * m[8]) / d, (m[1] * m[5] - m[2] * m[4]) / d,
            (m[5] * m[6] - m[3] * m[8]) / d, (m[0] * m[8] - m[2] * m[6]) / d, (m[2] * m[3] - m[0] * m[5]) / d,
            (m[3] * m[7] - m[4] * m[6]) / d, (m[1] * m[6] - m[0] * m[7]) / d, (m[0] * m[4] - m[1] * m[3]) / d);
        static D9 Mul(in D9 a, in D9 b)
        {
            D9 r = default;
            for (int i = 0; i < 3; i++) for (int j = 0; j < 3; j++) r[i * 3 + j] = a[i * 3] * b[j] + a[i * 3 + 1] * b[3 + j] + a[i * 3 + 2] * b[6 + j];
            return r;
        }
        static bool IsRotation(in D9 m)
        {
            for (int i = 0; i < 3; i++)
                for (int j = 0; j < 3; j++)
                {
                    double dot = m[i * 3] * m[j * 3] + m[i * 3 + 1] * m[j * 3 + 1] + m[i * 3 + 2] * m[j * 3 + 2];
                    if (Math.Abs(dot - (i == j ? 1 : 0)) > 1e-3) return false;
                }
            return Det(m) > 0;
        }
        // the rotation's unit quaternion (w >= 0: the shorter arc)
        static (double, double, double, double) Quat(in D9 m)
        {
            double tr = m[0] + m[4] + m[8], w, x, y, z;
            if (tr > 0) { double s = Math.Sqrt(tr + 1) * 2; w = s / 4; x = (m[5] - m[7]) / s; y = (m[6] - m[2]) / s; z = (m[1] - m[3]) / s; }
            else if (m[0] > m[4] && m[0] > m[8]) { double s = Math.Sqrt(1 + m[0] - m[4] - m[8]) * 2; w = (m[5] - m[7]) / s; x = s / 4; y = (m[1] + m[3]) / s; z = (m[6] + m[2]) / s; }
            else if (m[4] > m[8]) { double s = Math.Sqrt(1 + m[4] - m[0] - m[8]) * 2; w = (m[6] - m[2]) / s; x = (m[1] + m[3]) / s; y = s / 4; z = (m[5] + m[7]) / s; }
            else { double s = Math.Sqrt(1 + m[8] - m[0] - m[4]) * 2; w = (m[1] - m[3]) / s; x = (m[6] + m[2]) / s; y = (m[5] + m[7]) / s; z = s / 4; }
            double n = Math.Sqrt(w * w + x * x + y * y + z * z);
            if (w < 0) n = -n;
            return (w / n, x / n, y / n, z / n);
        }
        // the inverse of Quat (row-vector convention, as Quat reads it)
        static D9 FromQuat(double w, double x, double y, double z) => D9.Of(

            1 - 2 * (y * y + z * z), 2 * (x * y + w * z), 2 * (x * z - w * y),
            2 * (x * y - w * z), 1 - 2 * (x * x + z * z), 2 * (y * z + w * x),
            2 * (x * z + w * y), 2 * (y * z - w * x), 1 - 2 * (x * x + y * y));
        static float[] InverseAffine(float[] m)
        {
            D9 l = L(m);
            double d = Det(l);
            if (d == 0) return null;
            D9 li = Inv(l, d);
            var r = new float[16];
            for (int row = 0; row < 3; row++) for (int col = 0; col < 3; col++) r[row * 4 + col] = (float)li[row * 3 + col];
            for (int col = 0; col < 3; col++) r[12 + col] = (float)-(m[12] * li[col] + m[13] * li[3 + col] + m[14] * li[6 + col]);
            r[15] = 1f;
            return r;
        }
        // nine doubles (a 3x3) on the stack: the interpolation's temporaries allocate nothing (render scheduling only)
        [System.Runtime.CompilerServices.InlineArray(9)]
        struct D9
        {
            double _e;
            public static D9 Of(double a, double b, double c, double d, double e, double f, double g, double h, double i)
            { D9 r = default; r[0] = a; r[1] = b; r[2] = c; r[3] = d; r[4] = e; r[5] = f; r[6] = g; r[7] = h; r[8] = i; return r; }
        }
    }
}
