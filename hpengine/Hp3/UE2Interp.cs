// HP3 display interpolation (NOT ORIGINAL, render only; D-93 "HP3 display interpolation", design
// in DECISIONS.md). Logic ticks follow the pacer (at most 90 a second,
// UEHp3Map.MinTickSeconds); the display frames between two ticks draw the current tick's finished frame with its tagged
// transforms placed between the previous tick's and the current one's: the camera's and the scene nodes' views
// (UE2RenderCommand.InterpKey a string) and the actors' root transforms (an actor object: skeletal, vertex and static meshes);
// skinned poses (the skin stream's positions and normals between the two ticks' streams of one mesh instance); sprite
// particles (moved back along their last tick's move); projections (a material stage generating coordinates from the camera
// space position or normal re-aimed at the interpolated camera; a projector following an actor - a ShadowProjector - moved
// with that actor's interpolated transform, in its material stages and in a projector batch's coordinates). Everything else
// Phase 3: the projection (SetTransform 2, FOV) with its view; an emitter's own transform (CoordinateSystem 1, by its owner's
// placement); mesh particles' transforms (a slot whose OldLocation is the previous tick's Location: the same particle); spark
// particles (moved back along their last move, as sprites); beam / ribbon / vertex-mesh vertices (between the previous tick's
// stream under the same UE2VertexStream.InterpKey and this one); actor lights' position, direction and radius (SetLight's
// FDynamicLight copy); a view cut Core marks (UE2FinishedFrame.ViewCut: the cutscene camera's instant moves) keeps every
// view and projection the tick's. Everything else (the HUD, what is drawn at all, BSP dynamic light passes) is the current tick's.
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
        // Type: 0 a world transform, 1 a view, 2 a projection, 3 a vertex stream, 4 a skin stream. A tag is a string (a scene node), a UE2InterpPart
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
            public long Seq = long.MaxValue;   // the frame's sequence number (none: MaxValue); its arrays are held while the table is
            public void Retire(bool keepPoses)
            {
                Frame = null;
                At.Clear(); Tex.Clear(); SkinAt.Clear(); Dyn.Clear(); VertAt.Clear(); LightAt.Clear();
                if (!keepPoses) { Skin.Clear(); Part.Clear(); Vert.Clear(); Light.Clear(); }
            }
            public readonly Dictionary<Key, float[]> M = new();
            public readonly List<(int Index, Key Key)> At = new();   // the tagged commands of the frame's list, in order
            // outside render targets: SetMaterial commands with a stage generating coordinates from camera space (and the index of
            // the view transform in effect, -1 none); skin streams by instance; dynamic streams with interpolation data
            public readonly List<(int Index, int View)> Tex = new();
            public readonly Dictionary<Key, float[]> Skin = new();
            public readonly List<(int Index, Key Key)> SkinAt = new();
            public readonly List<int> Dyn = new();
            // a mesh particle's tag (its Location); vertex streams by their InterpKey; the first SetLight copy of each light
            public readonly Dictionary<Key, UE2InterpPart> Part = new();
            public readonly Dictionary<Key, float[]> Vert = new();
            public readonly List<(int Index, Key Key)> VertAt = new();
            public readonly Dictionary<object, UE2SmLight> Light = new(ReferenceEqualityComparer.Instance);
            public readonly List<int> LightAt = new();
        }

        Table _prev2, _prev, _cur;
        // Render scheduling only (the same values are drawn): a display frame's list and its posed / moved vertex streams are
        // built into buffers reused from the last display frame of the same stream (a display frame's list is executed before
        // the next one is built, and the device copies a draw's vertices at the draw); dropped with the tick frames' keys.
        sealed class StreamSlot { public float[] Buf; public readonly UE2VertexStream S = new(); public UE2VertexStream[] Arr; public readonly UE2RenderCommand Cmd = new(); }
        readonly Dictionary<Key, StreamSlot> _slots = new(), _slotsNext = new();
        readonly List<UE2RenderCommand> _copy = new();
        public long Lerped, Cuts, Unmatched, InterpFrames;   // the run's counts: transforms placed between ticks, cut, without a previous one
        // the run's counts: skin streams posed between ticks, sprite streams moved, projections following an actor (material
        // passes and batch ranges), material passes re-aimed at an interpolated camera
        public long Poses, Particles, Projectors, Texgen;
        public int LastPoses, LastParticles, LastProjectors, LastTexgen;   // the same, of the last display frame
        public int LastLerped;                                // the last display frame's interpolated transforms
        public int LastViews;                                 // of them views (SetTransform 1)
        // phase 3 (the run's / the last display frame's): mesh particles' transforms, emitters' own transforms, spark streams,
        // beam / ribbon streams, vertex-mesh frames, lights, projections; ViewCuts: tick frames whose view Core marked as a cut
        public long MeshParticles, EmitterTransforms, Sparks, EmitterStreams, VertFrames, Lights, Fovs, ViewCuts;
        public int LastMeshParticles, LastEmitterTransforms, LastSparks, LastEmitterStreams, LastVertFrames, LastLights, LastFovs;
        public bool LastViewCut;
        public long SweptCuts;          // view cuts the thresholds alone would have swept
        UE2FinishedFrame _sweptNoted;

        static Table Extract(UE2FinishedFrame f)
        {
            var t = new Table { Frame = f, HasFrame = f is not null, ViewCut = f?.ViewCut ?? 0, Seq = f?.Seq ?? long.MaxValue };
            if (f?.List is null || f.List.MovieSurface is not null) return t;
            var nth = new Dictionary<Key, int>();
            var skinNth = new Dictionary<object, int>(ReferenceEqualityComparer.Instance);
            var saved = new Stack<(bool, int)>();
            bool inTarget = false;
            int view = -1;
            var cmds = f.List.Commands;
            for (int i = 0; i < cmds.Count; i++)
            {
                var c = cmds[i];
                switch (c.Slot)
                {
                    case UE2RenderSlot.PushState: saved.Push((inTarget, view)); break;
                    case UE2RenderSlot.PopState: if (saved.Count > 0) (inTarget, view) = saved.Pop(); break;
                    case UE2RenderSlot.SetRenderTarget: inTarget = c.Ref is not null; break;
                    case UE2RenderSlot.SetMaterial when !inTarget && c.Passes is not null && CameraSpace(c.Passes):
                        t.Tex.Add((i, view));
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

        // A new tick's frame (the one the next display frames end at). A frame of another map, a refused one or a movie forgets
        // the history: the first display frames after it are the tick's own.
        public void Advance(UE2FinishedFrame f)
        {
            if (_cur is not null && ReferenceEquals(_cur.Frame, f)) return;
            _prev2 = _prev; _prev = _cur; _cur = Extract(f);
            foreach (var (_, k) in _cur.SkinAt) if (_slots.Remove(k, out var sl)) _slotsNext[k] = sl;
            foreach (var (_, k) in _cur.VertAt) if (_slots.Remove(k, out var sl)) _slotsNext[k] = sl;
            _slots.Clear();
            foreach (var kv in _slotsNext) _slots[kv.Key] = kv.Value;
            _slotsNext.Clear();
            _prev2?.Retire(false);   // only its world transforms are read (the jerk test)
            _prev?.Retire(true);
            if (_prev is { HasFrame: true } && f is not null && f.ViewCut != _prev.ViewCut) { ViewCuts++; Console.WriteLine($"[HP3] view cut: frame {f.Name}"); }
        }
        public void Reset() { _prev2 = _prev = _cur = null; _slots.Clear(); }
        // the pose arrays the history holds (HP3_OVERLAP_CHECK)
        public void HeldPoses(List<float[]> into) { foreach (var t in new[] { _prev2, _prev, _cur }) if (t is not null) into.AddRange(t.Skin.Values); }
        // the lowest sequence number of the tick frames whose arrays the history still reads (UE2FrameRecycle; MaxValue: none)
        public long OldestSeq => Math.Min(_prev2?.Seq ?? long.MaxValue, Math.Min(_prev?.Seq ?? long.MaxValue, _cur?.Seq ?? long.MaxValue));

        // The command list of the display frame at alpha (0 < alpha < 1) between the previous tick's frame and f; null: f's own
        // list (alpha 1, no previous frame, nothing tagged moved).
        public IReadOnlyList<UE2RenderCommand> Build(UE2FinishedFrame f, float alpha)
        {
            LastLerped = LastViews = LastPoses = LastParticles = LastProjectors = LastTexgen = 0;
            long p0 = Poses, q0 = Particles, r0 = Projectors, t0 = Texgen;
            long m0 = MeshParticles, e0 = EmitterTransforms, s0 = Sparks, b0 = EmitterStreams, v0 = VertFrames, l0 = Lights, f0 = Fovs;
            var built = BuildCore(f, alpha);
            LastPoses = (int)(Poses - p0); LastParticles = (int)(Particles - q0); LastProjectors = (int)(Projectors - r0); LastTexgen = (int)(Texgen - t0);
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
            // an actor's first root transform: the tick's and the display frame's (an owner the projector moves with)
            var moved = new Dictionary<object, (float[] Tick, float[] Now)>(ReferenceEqualityComparer.Instance);
            var cut = new HashSet<object>(ReferenceEqualityComparer.Instance);
            foreach (var (i, k) in _cur.At)
            {
                var c = cmds[i];
                if (!_prev.M.TryGetValue(k, out float[] m0)) { Unmatched++; continue; }
                float[] m1 = c.F;
                if (k.Type != 0 && viewCut)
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
                if (_prev2 is not null && _prev2.M.TryGetValue(k, out float[] mm) && k.Type == 0
                    && Interp.IsJerk(T(mm), T(m0), T(m1))) { Cuts++; Cut(k, cut, cutViews); continue; }
                float[] m = k.Type == 1 ? LerpView(m0, m1, alpha) : LerpWorld(m0, m1, alpha);
                if (m is null) { Cuts++; Cut(k, cut, cutViews); continue; }
                copy ??= Copy(cmds);
                copy[i] = new UE2RenderCommand { Slot = c.Slot, I = c.I, F = m, Ref = c.Ref, InterpKey = c.InterpKey };
                if (k.Nth == 0 && k.Type == 0 && k.Tag is not (string or UE2InterpPart)) moved[k.Tag] = (m1, m);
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
            foreach (var (i, k) in _cur.SkinAt)
            {
                if (cut.Contains(k.Tag) || !_prev.Skin.TryGetValue(k, out float[] s0)) continue;
                var c = cmds[i];
                UE2VertexStream st = c.Streams[0];
                float[] s1 = st.Upload;
                if (s0.Length != s1.Length || ReferenceEquals(s0, s1)) continue;
                var sl = Slot(k, s1.Length);
                if (!LerpSkin(s0, s1, alpha, sl.Buf)) continue;
                copy ??= Copy(cmds);
                // the same cache id: an upload of its own (the device compares the data's identity: the slot's buffer differs from
                // the tick's array, and a display frame drawing the slot's buffer again copies its new values at the draw)
                var nc = SlotCommand(sl, c, st); sl.S.Upload = sl.Buf;
                copy[i] = nc;
                Poses++;
            }
            // sprite particles moved back along their last move; projector batch coordinates moved with the projector's actor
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
                        if (!moved.TryGetValue(r.Owner, out var om) || InverseAffine(om.Now) is not { } inow) continue;
                        float[] back = Mul4(inow, om.Tick);   // the display frame's place -> the tick's (inverse of the owner's move)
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
            // camera space coordinates (V the tick's view, V' the display frame's, back the inverse of a projector's actor's move,
            // identity otherwise): S = inverse(V) * M becomes inverse(V') * back * V * S (a direction: no translation);
            // S = transpose(V * M) (the reflection cube) becomes S * transpose(V' * inverse(V))
            foreach (var (i, vi) in _cur.Tex)
            {
                var c = cmds[i];
                float[] v1 = vi >= 0 ? cmds[vi].F : null, vn = vi >= 0 && copy is not null ? copy[vi].F : v1;
                float[] back = null;
                if (c.InterpKey is { } owner && moved.TryGetValue(owner, out var om) && InverseAffine(om.Now) is { } inow)
                    back = Mul4(inow, om.Tick);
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
            $"{Poses} poses, {Particles} sprite streams, {Projectors} projections following an actor, {Texgen} camera-space stages re-aimed; "
            + $"{MeshParticles} mesh particles, {EmitterTransforms} emitter transforms, {Sparks} spark streams, {EmitterStreams} beam/ribbon streams, "
            + $"{VertFrames} vertex-mesh frames, {Lights} lights, {Fovs} projections; {ViewCuts} view cuts ({SweptCuts} within the thresholds)";
        public string LastSummary() =>
            $"{LastLerped} transforms interpolated ({LastViews} views), {LastPoses} poses, {LastParticles} sprite streams, {LastProjectors} projections following an actor, {LastTexgen} camera-space stages; "
            + $"{LastMeshParticles} mesh particles, {LastEmitterTransforms} emitter transforms, {LastSparks} spark streams, {LastEmitterStreams} beam/ribbon streams, "
            + $"{LastVertFrames} vertex-mesh frames, {LastLights} lights, {LastFovs} projections; view cut {(LastViewCut ? 1 : 0)}";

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
