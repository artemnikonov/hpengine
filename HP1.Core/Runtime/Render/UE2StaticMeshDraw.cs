// HP3 (UE2) per-actor static mesh draw, from the HP3 Engine.dll disassembly (decompile read alongside): the body
// FDynamicActor::Render calls for a DT_StaticMesh actor that is not drawn through the static mesh batch list (movers,
// pickups, any non-static or Lumos actor, and batched actors lit by a dynamic light or under a projector in their leaf):
//  - its lighting (EnableLighting / SetAmbientLight / SetLight, the StaticMeshInstance re-light when a light changed);
//  - batched actors (StaticSectionBatches covering the mesh): each section drawn from its batch's streams, sorted
//    sections through a per-actor sorted index buffer;
//  - other actors: the mesh's own streams (vertices, colour or alpha, the instance colours, the UV streams the section
//    materials need) and index buffer, Lumos fade (FUN_104b0940) first;
// The editor-only branches (wireframe, selection highlight) are refused loudly; the projector passes draw each live
// projector over the section with its FProjectorRenderInfo::GetMaterial (UE2Projector.cs).
// Judge: tools/hp3/staticmesh_judge.py (the real bodies under unicorn over shipped maps).
using System;
using System.Collections.Generic;
using HP1.Core;

namespace HP1.UEScript.Render
{
    // What the draw reads of the scene node / viewport.
    public sealed class UE2SmDrawView
    {
        public bool IsLit, IsWire;                    // UViewport::IsLit / IsWire
        public uint ShowFlags;                        // viewport actor +0x5c4
        public int RendMap;                           // viewport actor +0x5d0
        public UEVector ViewOrigin;                   // scene node +0x194
        public bool DebugNormals;                     // viewport +0x114
        public int KarmaDebugDrawOpt;                 // the Karma globals' (*0x107894c8) +0x15220
    }

    // The Lumos state FUN_104b0940 reads and writes (Actor LumosType +0x2c and bHidden +0x70 bit 0x200 are written back
    // by the caller), and the player pawn (LevelInfo +0x66c) it measures from.
    public sealed class UE2SmLumos
    {
        public byte LumosType;                        // actor +0x2c (bits 1, 2, 0x10)
        public bool bHidden;                          // actor +0x70 bit 0x200
        public UEVector Location;                     // actor +0x150
        public bool HasPawn;                          // LevelInfo +0x66c != None (and XLevel, Actors[0] set)
        public UEVector PawnLocation;                 // pawn +0x150
        public bool PawnLumos;                        // pawn +0x620 bit 4
        public float PawnLumosRadius;                 // pawn +0x624
    }

    public static class UE2StaticMeshDraw
    {
        static readonly float[] Identity = { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1 };   // FMatrix::Identity
        static UEVector V3(uint[] b) => new UEVector(BitConverter.UInt32BitsToSingle(b[0]), BitConverter.UInt32BitsToSingle(b[1]), BitConverter.UInt32BitsToSingle(b[2]));

        // The section's material: AActor::GetSkin, the mesh's Materials[s], the Material class default's DefaultMaterial.
        static UEMaterialNode SectionMaterial(UE2SmActor a, int s, UEMaterialNode dflt)
        {
            UEMaterialNode m = s < a.Skins.Length ? a.Skins[s] : null;
            if (m is null) m = s < a.StaticMesh.Materials.Length ? a.StaticMesh.Materials[s] : throw new NotSupportedException($"static mesh section {s} past its Materials array");
            return m ?? dflt ?? throw new NotSupportedException("Material.DefaultMaterial is None");
        }

        // The StaticMeshProjectors part of FUN_104b1180 [0x104b28d1..0x104b2b9c] and of FUN_104b0b50 [0x104b0c5f..0x104b0e31]
        // (the same code): per info, FProjectorRenderInfo::Render (FUN_10416580) with the batches' Level.TimeSeconds; expired:
        // the info destroyed and removed (the next takes its index); else a terrain-kind item (vtable 0x10676304: index count
        // +0x24, vertex count +0xc) into the level's FProjectorRenderBatch list [0x109422e8] under the key (RenderInfo
        // Material, FrameBufferBlendingOp, MaterialBlendingOp, the info's Material +4, TwoSided +0x2c).
        internal static void StaticMeshProjectorPass(IList<UE2StaticProjectorInfo> list, UE2ProjectorBatches batches)
        {
            if (list.Count == 0) return;
            if (batches == null) throw new NotSupportedException("static mesh projectors: no projector batch list (a frame without a projector world)");
            for (int i = 0; i < list.Count; i++)
            {
                UE2StaticProjectorInfo info = list[i];
                if (!info.RenderInfo.Render(batches.Time, batches.EngineRenders)) { list.RemoveAt(i); i--; continue; }
                batches.Add(info.RenderInfo, info.Material, info.Int2C, new UE2ProjectorBatch.TerrainItem(info));
            }
        }

        // A translucent section near the view (bounds centre within 8192 of the view origin) is drawn sorted.
        static bool Near(UE2SmRenderData rd, UEVector o)
            => UE2Math.SizeSquared(new UEVector(rd.BoundsCenter.x - o.x, rd.BoundsCenter.y - o.y, rd.BoundsCenter.z - o.z)) < 67108864.0;

        static bool Dynamic(UE2SmLight l) => l is null || l.Int34 != 0 || l.Int38 != 0;

        // Original: not exported: FUN_104b1180 [HP3 0x104b1180] (cdecl (FDynamicActor*, FLevelSceneNode*, FDynamicLightList*,
        //   FProjectorList*, FRenderInterface*); reached through the jmp thunk 0x103089d1, called at
        //   0x1049cd87 in the body of ?Render@FDynamicActor@@QAEXPAVFLevelSceneNode@@...@Z [HP3 thunk 0x103049a3])
        // lights: the actor's dynamic light list in list order (the light objects as SetLight passes them);
        // projectors: FUN_104bb6b0's dynamic projector list, head first; batches: the level's static mesh batches; time: the
        // actor's Level.TimeSeconds (+0x9c -> +0x488) and engineRenders the gate FProjectorRenderInfo::Render reads.
        public static void Render(UE2RenderList ri, UE2SmActor a, UE2SmDrawView v, IReadOnlyList<UE2SmLight> lights, IReadOnlyList<UE2ProjectorRenderInfo> projectors,
                                  IReadOnlyList<UE2StaticMeshBatch> batches, UEMaterialNode dflt, UE2SmLumos lumos, Action<float> setOpacity,
                                  double time = 0, bool engineRenders = true, UE2ProjectorBatches projectorBatches = null)
        {
            UE2SmMesh sm = a.StaticMesh;
            UE2StaticMesh mesh = sm.Data;
            UE2SmRenderData rd = a.RenderData;
            if (mesh.Vertices.Length == 0) return;
            if (a.Flag35c_1000 && (v.ShowFlags & 0x20000) != 0) throw new NotSupportedException("FUN_104b1180: the selection highlight (editor)");
            if (v.IsWire) throw new NotSupportedException("FUN_104b1180: the wireframe branch");
            var sphere0 = new FSphere4(rd.BoundsCenter.x, rd.BoundsCenter.y, rd.BoundsCenter.z, rd.BoundsRadius);
            UE2StaticMeshInstance inst = null;
            if (a.AmbientActorUnlit || !v.IsLit)
            {
                ri.EnableLighting(true, true, false, null, v.RendMap == 7, sphere0);
                ri.SetAmbientLight(0xffffffff);
            }
            else
            {
                // the instance counts when it covers the mesh and every light info's bit mask covers its vertices
                if (a.StaticMeshInstance is { } si && si.ColorStream.Colors.Length == mesh.Vertices.Length)
                {
                    int bytes = (mesh.Vertices.Length + 7) >> 3;
                    bool all = true;
                    foreach (FStaticMeshLightInfo li in si.LightInfos) if (li.Bytes04.Length != bytes) { all = false; break; }
                    if (all) inst = si;
                }
                if (inst is not null)
                {
                    // a light whose state (dynamic / gone) equals its info's "applied" flag re-lights the instance; a light
                    // info whose actor is gone is removed and the scan resumes at 1 (0 when it was the first)
                    for (int i = 0; i < inst.LightInfos.Length;)
                    {
                        FStaticMeshLightInfo li = inst.LightInfos[i];
                        if (li.Object00 == 0)
                        {
                            inst.LightInfos = Remove(inst.LightInfos, i);
                            a.InstanceLights = Remove(a.InstanceLights, i);
                            i = i - 1 >= 0 ? 1 : 0;
                            continue;
                        }
                        if ((Dynamic(a.InstanceLights[i]) ? 1 : 0) == li.Int10) { UE2SmStaticLight.Apply(mesh, inst, a); break; }
                        i++;
                    }
                }
                var sphere = sphere0;
                if (a.Flag70_1 && !a.Flag2c0_4) sphere.W = -1f;
                if (a.StaticSectionBatches.Count != mesh.Sections.Length)
                {
                    ri.EnableLighting(true, true, true, null, v.RendMap == 7, sphere);
                    uint c = rd.AmbientColor;
                    ri.SetAmbientLight(UE2Canvas.FColorFromPlane(Half(c >> 16), Half(c >> 8), Half(c), Half(c >> 24)));
                }
                else
                {
                    bool dyn = false;
                    foreach (UE2SmLight l in lights) if (inst is null || l.Int34 != 0 || l.Int38 != 0) { dyn = true; break; }
                    ri.EnableLighting(dyn, true, true, null, v.RendMap == 7, sphere);
                    ri.SetAmbientLight(0xff000000);
                }
                int k = 0;
                foreach (UE2SmLight l in lights)
                    if (inst is null || l.Int34 != 0 || l.Int38 != 0) ri.SetLight(k++, l, 1f);
            }

            bool showProjectors = (v.ShowFlags & 0x20000000) != 0;   // IsWire is refused above
            // one projector pass of section s: lighting off, the info's projector material over the section's, the draw
            // (the draw is DrawPrimitive's arguments, not a delegate: no object per call)
            void Pass(UE2ProjectorRenderInfo info, int s, int type, int first, int count, int min, int max)
            {
                ri.EnableLighting(false, false, false, null, false, default);
                ri.SetMaterial(info.GetMaterial(SectionMaterial(a, s, dflt), ri.Binder), info.InterpOwner);
                ri.DrawPrimitive(type, first, count, min, max);
            }
            // [0x104b1cd4..0x104b2089] after a batched section's draw (`draw` repeats it): the projector base's projectors
            // inside PushState / PopState, an expired one (FProjectorRenderInfo::Render false) removed from the base's
            // Projectors (TArray::Remove, the index steps back); then the dynamic list inside PushState / PopState, an expired
            // one skipped.
            void BatchedProjectorPasses(int s, int type, int first, int count, int min, int max)
            {
                if (!showProjectors) return;
                var bp = a.ProjectorBaseProjectors;
                if (bp.Count != 0)
                {
                    ri.PushState();
                    for (int i = 0; i < bp.Count; i++)
                    {
                        if (!bp[i].Render(time, engineRenders)) { bp.RemoveAt(i); i--; continue; }
                        Pass(bp[i], s, type, first, count, min, max);
                    }
                    ri.PopState();
                }
                ri.PushState();
                for (int i = 0; i < projectors.Count; i++) { var info = projectors[i]; if (info.Render(time, engineRenders)) Pass(info, s, type, first, count, min, max); }
                ri.PopState();
            }
            // [0x104b240c..0x104b28a5] after the unbatched mesh: the base's projectors with the mesh index buffer and z bias 1
            // (0 after), the dynamic list with the mesh index buffer, PushState, z bias 1, PopState; per live projector every
            // section with triangles (Word10 > 0) through FUN_104af970.
            void UnbatchedProjectorPasses()
            {
                if (!showProjectors) return;
                var bp = a.ProjectorBaseProjectors;
                void Sections(UE2ProjectorRenderInfo info)
                {
                    for (int s = 0; s < mesh.Sections.Length; s++)
                    {
                        FStaticMeshSection sec = mesh.Sections[s];   // DrawSection's draw
                        if (sec.Word10 != 0) Pass(info, s, sec.Int04 != 0 ? 1 : 0, sec.Word08, sec.Word10, sec.Word0A, sec.Word0C);
                    }
                }
                if (bp.Count != 0)
                {
                    ri.SetIndexBuffer(MeshIndexBuffer(sm), 0);
                    ri.SetZBias(1);
                    for (int i = 0; i < bp.Count; i++)
                    {
                        if (!bp[i].Render(time, engineRenders)) { bp.RemoveAt(i); i--; continue; }
                        Sections(bp[i]);
                    }
                    ri.SetZBias(0);
                }
                ri.SetIndexBuffer(MeshIndexBuffer(sm), 0);
                ri.PushState();
                ri.SetZBias(1);
                for (int i = 0; i < projectors.Count; i++) { var info = projectors[i]; if (info.Render(time, engineRenders)) Sections(info); }
                ri.PopState();
            }
            void DebugTail()
            {
                // [0x104b28a5..0x104b2b9c]: not IsWire (refused above) and ShowFlags 0x20000000 [0x104b28c1]
                if (showProjectors) StaticMeshProjectorPass(a.StaticMeshProjectors, projectorBatches);
                if (v.DebugNormals) throw new NotSupportedException("FUN_104b1180: the normals debug lines");
                // mesh KarmaProps with actor +0x2ec bit 0x800: the Karma model's debug draw (FUN_103b6ba0 draws only for
                // KarmaDebugDrawOpt bits 1/2/4) or UKMeshProps::Draw (draws only for ShowFlags 0x8000000 / 0x2000; its empty
                // FLineBatcher's destructor flushes nothing)
                if (a.KarmaProps && (a.KarmaModel ? (v.KarmaDebugDrawOpt & 7) != 0 : (v.ShowFlags & 0x8002000) != 0))
                    throw new NotSupportedException("FUN_104b1180: the Karma debug draw");
                if ((int)v.ShowFlags < 0 && sm.HasCollision) throw new NotSupportedException("FUN_104b1180: the collision debug lines");
            }

            if (a.StaticSectionBatches.Count == mesh.Sections.Length)
            {
                // drawn from the batches: unsorted sections first, then sorted ones
                ri.SetCullMode(0);
                for (int pass = 0; pass < 2; pass++)
                    for (int s = 0; s < mesh.Sections.Length; s++)
                    {
                        var (bi, ei) = a.StaticSectionBatches[s];
                        if (ei == -1) continue;
                        UE2StaticMeshBatch batch = batches[bi];
                        UEMaterialNode mat = SectionMaterial(a, s, dflt);
                        bool sorted = UE2MaterialProps.RequiresSorting(mat) && Near(rd, v.ViewOrigin);
                        ri.SetMaterial(mat);
                        ri.SetVertexStreams(0, new[] { batch.Stream });
                        UE2SmElement el = batch.Elements[ei];
                        if (el.NumTriangles <= 0) continue;
                        int first;
                        if (pass == 0)
                        {
                            if (sorted) continue;
                            ri.SetIndexBuffer(batch.IndexBuffer, 0);
                            first = el.FirstIndex;
                        }
                        else
                        {
                            if (!sorted) continue;
                            ri.SetDynamicIndexBuffer(new UE2IndexBuffer
                            {
                                Owner = sm,
                                Kind = "StaticMeshSortedIndexBuffer",
                                Indices = SortedSection(mesh, s, LocalOrigin(rd, v.ViewOrigin), el.MinVertexIndex, rd.Determinant < 0f),
                            }, 0);
                            first = UE2RenderList.DynamicIndexBase;
                        }
                        ri.DrawPrimitive(0, first, el.NumTriangles, (ushort)el.MinVertexIndex, (ushort)el.MaxVertexIndex);
                        BatchedProjectorPasses(s, 0, first, el.NumTriangles, (ushort)el.MinVertexIndex, (ushort)el.MaxVertexIndex);
                    }
                DebugTail();
                return;
            }

            // the mesh's own streams
            ri.SetTransform(0, rd.LocalToWorld, ri.InterpActor);
            byte uvMask = 0;
            for (int s = 0; s < sm.Materials.Length; s++) uvMask |= UE2MaterialProps.RequiredUVStreams(SectionMaterial(a, s, dflt));
            var streams = UE2TickScratch.List<UE2VertexStream>();   // copied out below
            streams.Add(MeshVertexStream(sm));
            streams.Add(sm.UseVertexColor ? Kept(sm, "StaticMeshColorStream") ?? Keep(sm, "StaticMeshColorStream", 4, ColorData(mesh.ColorStream), ColorComponents)
                                          : Kept(sm, "StaticMeshAlphaStream") ?? Keep(sm, "StaticMeshAlphaStream", 4, ColorData(mesh.AlphaStream), ColorComponents));
            // this draw's own stream object: its data is this frame's alone
            if (inst is not null) streams.Add(new UE2VertexStream { Owner = inst, Kind = "StaticMeshInstanceColorStream", Stride = 4, Data = ColorData(inst.ColorStream, frame: true), Components = RawColorComponents });
            for (int i = 0, bit = 0xff; i < mesh.UVStreams.Length; i++, bit = (bit << 1) & 0xff)
                if ((uvMask & bit) != 0) streams.Add(MeshUVStream(sm, i));
            int opacity = Lumos(lumos);
            if (lumos?.bHidden ?? a.bHidden) return;   // !GIsEditor && bHidden (the fade may just have written it)
            if (opacity != -1 && opacity != 0xff) setOpacity((float)(opacity * (double)0.003921568859368563f));
            ri.SetVertexStreams(0, streams.ToArray());
            ri.SetIndexBuffer(MeshIndexBuffer(sm), 0);
            for (int pass = 0; pass < 2; pass++)
                for (int s = 0; s < mesh.Sections.Length; s++)
                {
                    UEMaterialNode mat = SectionMaterial(a, s, dflt);
                    bool sorted = UE2MaterialProps.RequiresSorting(mat) && Near(rd, v.ViewOrigin);
                    if (sorted != (pass == 1)) continue;
                    FStaticMeshSection sec = mesh.Sections[s];
                    if (sec.Word10 == 0) continue;
                    ri.SetMaterial(mat);
                    int type = sec.Int04 != 0 ? 1 : 0;
                    if (!sorted) DrawSection(ri, sec);
                    else
                    {
                        // Original: not exported: FUN_104afa40 [HP3 0x104afa40] (cdecl (scene node, FDynamicActor*, UStaticMesh*,
                        //   section, UMaterial*, RI): the sorted index buffer with base Word0A and no mirroring)
                        ri.SetDynamicIndexBuffer(new UE2IndexBuffer
                        {
                            Owner = sm,
                            Kind = "StaticMeshSortedIndexBuffer",
                            Indices = SortedSection(mesh, s, LocalOrigin(rd, v.ViewOrigin), (short)sec.Word0A, false),
                        }, 0);
                        ri.DrawPrimitive(type, UE2RenderList.DynamicIndexBase, sec.Word10, sec.Word0A, sec.Word0C);
                    }
                }
            UnbatchedProjectorPasses();
            DebugTail();
        }

        // Original: not exported: FUN_104af970 [HP3 0x104af970] (cdecl (UStaticMesh*, section, UMaterial*, RI); the caller has
        //   set the material: SetMaterial comes first in the body, with the same material): a section with triangles
        //   (Word10 > 0) drawn from the mesh index buffer, type 1 when Int04 is set
        static void DrawSection(UE2RenderList ri, FStaticMeshSection sec)
        {
            if (sec.Word10 == 0) return;
            ri.DrawPrimitive(sec.Int04 != 0 ? 1 : 0, sec.Word08, sec.Word10, sec.Word0A, sec.Word0C);
        }

        static float Half(uint c) => (float)((double)(float)((double)(c & 0xff) * 0.003921568859368563f) * 0.5);

        static UEVector LocalOrigin(UE2SmRenderData rd, UEVector o)
        {
            var b = UE2TickScratch.Array<uint>(3);
            UE2StaticMeshBatch.Transform(rd.WorldToLocal, o, 1f, b, 0);
            return V3(b);
        }

        static T[] Remove<T>(T[] a, int i)
        {
            var r = new T[a.Length - 1];
            Array.Copy(a, 0, r, 0, i); Array.Copy(a, i + 1, r, i, a.Length - i - 1);
            return r;
        }

        // The device's copies of the mesh's streams: built once per mesh (the original's cache ids make the device upload
        // them once; their contents never change).
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<UE2SmMesh, Dictionary<string, object>> Cache = new();
        // Original: Engine.dll ?GetComponents@FStaticMeshVertexStream@@UAEHPAUFVertexComponent@@@Z [HP3 thunk 0x1030ace0, body
        //   0x1033d750]: (Float3, Position), (Float3, Normal)
        // Original: Engine.dll ?GetComponents@FStaticMeshColorStream@@UAEHPAUFVertexComponent@@@Z [HP3 thunk 0x103095b1, body
        //   0x1033d7c0]: (Color, Specular) — UStaticMesh ColorStream / AlphaStream (+0x84 / +0xa4)
        // Original: Engine.dll ?GetComponents@FRawColorStream@@UAEHPAUFVertexComponent@@@Z [HP3 thunk 0x10306bf9, body
        //   0x104b4260]: (Color, Diffuse) — UStaticMeshInstance ColorStream (+0x38)
        // Original: Engine.dll ?GetComponents@FStaticMeshUVStream@@UAEHPAUFVertexComponent@@@Z [HP3 thunk 0x1030b258, body
        //   0x1033d8a0]: (Float2, TexCoord0 + CoordinateIndex (+0x14))
        static readonly UE2VertexComponent[] VertexComponents = { new(1, 0), new(1, 1) }, ColorComponents = { new(4, 3) }, RawColorComponents = { new(4, 2) };
        // A mesh's stream object, made once per mesh and kind: Kept ?? Keep(.., its data, ..) (the data is built only when missing)
        static UE2VertexStream Kept(UE2SmMesh m, string kind) => Cache.GetOrCreateValue(m).TryGetValue(kind, out object s) ? (UE2VertexStream)s : null;
        static UE2VertexStream Keep(UE2SmMesh m, string kind, int stride, float[] data, UE2VertexComponent[] components)
        {
            var s = new UE2VertexStream { Owner = m, Kind = kind, Stride = stride, Data = data, Components = components };
            Cache.GetOrCreateValue(m)[kind] = s;
            return s;
        }
        static UE2VertexStream MeshVertexStream(UE2SmMesh m) => Kept(m, "StaticMeshVertexStream") ?? Keep(m, "StaticMeshVertexStream", 0x18, VertexData(m.Data), VertexComponents);
        static readonly string[] UVKinds = BuildUVKinds();
        static string[] BuildUVKinds() { var k = new string[8]; for (int i = 0; i < 8; i++) k[i] = "StaticMeshUVStream" + i; return k; }
        static UE2VertexStream MeshUVStream(UE2SmMesh m, int n)
        {
            string kind = n < UVKinds.Length ? UVKinds[n] : "StaticMeshUVStream" + n;
            return Kept(m, kind) ?? Keep(m, kind, 8, UVData(m.Data.UVStreams[n]), new[] { new UE2VertexComponent(2, 4 + m.Data.UVStreams[n].Int14) });
        }
        // UMeshEmitter::RenderParticles' streams: the vertex stream (+0x64) and every UV stream (+0xc4), the same objects as here
        internal static UE2VertexStream[] VertexAndUVStreams(UE2SmMesh sm)
        {
            UE2StaticMesh mesh = sm.Data;
            var s = new UE2VertexStream[1 + mesh.UVStreams.Length];
            s[0] = MeshVertexStream(sm);
            for (int i = 0; i < mesh.UVStreams.Length; i++) s[1 + i] = MeshUVStream(sm, i);
            return s;
        }
        internal static UE2IndexBuffer MeshIndexBuffer(UE2SmMesh m)
        {
            var d = Cache.GetOrCreateValue(m);
            if (!d.TryGetValue("ib", out object s)) d["ib"] = s = new UE2IndexBuffer { Owner = m, Kind = "StaticMeshIndexBuffer", Indices = m.Data.IndexBuffer.Indices };
            return (UE2IndexBuffer)s;
        }
        static float[] VertexData(UE2StaticMesh m)
        {
            var o = new float[m.Vertices.Length * 6];
            for (int i = 0; i < m.Vertices.Length; i++)
            {
                var p = m.Vertices[i].Position; var n = m.Vertices[i].Normal;
                o[6 * i] = p.x; o[6 * i + 1] = p.y; o[6 * i + 2] = p.z; o[6 * i + 3] = n.x; o[6 * i + 4] = n.y; o[6 * i + 5] = n.z;
            }
            return o;
        }
        // frame: for a stream object made for one frame's draw (the array is the frame's, UE2FrameRecycle)
        static float[] ColorData(FRawColorStream c, bool frame = false)
        {
            if (!frame) return Array.ConvertAll(c.Colors, BitConverter.UInt32BitsToSingle);
            uint[] src = c.Colors;
            float[] o = UE2FrameRecycle.FrameFloats(src.Length, false);
            for (int i = 0; i < src.Length; i++) o[i] = BitConverter.UInt32BitsToSingle(src[i]);
            return o;
        }
        static float[] UVData(FStaticMeshUVStream s)
        {
            var o = new float[s.UVs.Length * 2];
            for (int i = 0; i < s.UVs.Length; i++) { o[2 * i] = s.UVs[i].U; o[2 * i + 1] = s.UVs[i].V; }
            return o;
        }

        // Original: not exported: FUN_104afcb0 [HP3 0x104afcb0] (GetContents of the per-actor sorted index buffer, vtable
        //   0x1067735c: +4 mesh, +8 section, +0xc local view origin, +0x28 base, +0x2c mirrored)
        // The section's Word0E triangles keyed by the largest rounded squared distance of their vertices to the local view
        // origin (stored as a float), sorted far first by FUN_104b0050, rebased to `baseIndex`, reversed when mirrored.
        static ushort[] SortedSection(UE2StaticMesh m, int s, UEVector o, short baseIndex, bool mirrored)
        {
            FStaticMeshSection sec = m.Sections[s];
            ushort[] ib = m.IndexBuffer.Indices;
            var t = UE2TickScratch.Array<SortTri>(sec.Word0E);   // sorted here, read into the frame's indices below
            for (int i = 0; i < t.Length; i++)
            {
                int p = sec.Word08 + 3 * i;
                int Key(ushort x)
                {
                    UEVector v = m.Vertices[x].Position;
                    float f = (float)UE2Math.SizeSquared(new UEVector(v.x - o.x, v.y - o.y, v.z - o.z));
                    double r = Math.Round((double)f, MidpointRounding.ToEven);
                    return r >= -2147483648.0 && r <= 2147483647.0 ? (int)r : int.MinValue;
                }
                int k0 = Key(ib[p]), k1 = Key(ib[p + 1]), k2 = Key(ib[p + 2]);
                int k = k2 < k1 ? k1 : k2;
                if (k0 >= k) k = k0;
                t[i] = new SortTri { Key = k, A = ib[p], B = ib[p + 1], C = ib[p + 2] };
            }
            Sort(t);
            var o2 = UE2FrameRecycle.FrameUShorts(t.Length * 3, false);   // every element written; a new index buffer object's, per frame
            short d = (short)(baseIndex - (short)sec.Word0A);
            for (int i = 0; i < t.Length; i++)
            {
                int a = t[i].A, c = t[i].C;
                if (mirrored) (a, c) = (c, a);
                o2[3 * i] = (ushort)(a + d); o2[3 * i + 1] = (ushort)(t[i].B + d); o2[3 * i + 2] = (ushort)(c + d);
            }
            return o2;
        }

        struct SortTri { public float Key; public int A, B, C; }   // 0x10 bytes: the key stored as a float (fild / fstp)

        // _ftol of the 53-bit difference of two float keys (truncation toward zero, low 32 bits) [msvcr70 inline 0x105f8858]
        static int Cmp(in SortTri a, in SortTri b) => unchecked((int)(long)Math.Truncate((double)a.Key - b.Key));

        // Original: not exported: FUN_104b0050 [HP3 0x104b0050] (the sorted triangles' sort: explicit stack; a run of more
        //   than 8 is partitioned around its middle element swapped to the front, the smaller side pushed; a run of 8 or
        //   fewer is a selection sort moving the smallest key (Cmp > 0) to its end). Far keys end up first.
        [ThreadStatic] static Stack<(int, int)> t_sortStack;
        static void Sort(SortTri[] a)
        {
            int n = a.Length;
            if (n < 2) return;
            var stack = t_sortStack ??= new Stack<(int, int)>();   // empty between calls (the loop ends when it is)
            stack.Clear();
            stack.Push((0, n - 1));
            while (stack.Count > 0)
            {
                var (lo, hi) = stack.Pop();
                while (true)
                {
                    int count = hi - lo + 1;
                    if (count <= 8)
                    {
                        while (hi > lo)
                        {
                            int m = lo;
                            for (int k = lo + 1; k <= hi; k++) if (Cmp(a[m], a[k]) > 0) m = k;
                            (a[m], a[hi]) = (a[hi], a[m]);
                            hi--;
                        }
                        break;
                    }
                    int mid = lo + count / 2;
                    (a[mid], a[lo]) = (a[lo], a[mid]);
                    int i = lo, j = hi + 1;
                    while (true)
                    {
                        do i++; while (i <= hi && Cmp(a[lo], a[i]) <= 0);
                        do j--; while (j > lo && Cmp(a[lo], a[j]) >= 0);
                        if (i > j) break;
                        (a[i], a[j]) = (a[j], a[i]);
                    }
                    (a[lo], a[j]) = (a[j], a[lo]);
                    if (j - 1 - lo >= hi - i)
                    {
                        if (lo + 1 < j) stack.Push((lo, j - 1));
                        if (hi <= i) break;
                        lo = i;
                    }
                    else
                    {
                        if (i < hi) stack.Push((i, hi));
                        if (lo + 1 >= j) break;
                        hi = j - 1;
                    }
                }
            }
        }

        // Original: not exported: FUN_104b0940 [HP3 0x104b0940] (the Lumos fade: -1 none, else the opacity 0..255)
        // A Lumos actor (LumosType != 0) near a player pawn casting Lumos (pawn +0x620 bit 4, 2D distance under +0x624) gets
        // LumosType bit 0x10; bHidden is cleared, then set again for a bit-1 actor without 0x10. With 0x10: bit 2 fades in
        // (255 * min(1, d / (0.8 r)), at least 16), bit 1 fades out (255 - that, at most 200, at least 16), neither: -1.
        public static int Lumos(UE2SmLumos l)
        {
            if (l is null || !l.HasPawn || l.LumosType == 0) return -1;
            float dx = l.Location.x - l.PawnLocation.x, dy = l.Location.y - l.PawnLocation.y;
            float dist = (float)Math.Sqrt((double)dx * dx + (double)dy * dy);   // Core FVector::Size2D [HP3 0x101041e0]
            if (l.PawnLumos && dist < l.PawnLumosRadius) l.LumosType |= 0x10;
            l.bHidden = false;
            if ((l.LumosType & 0x10) == 0)
            {
                if ((l.LumosType & 1) != 0) l.bHidden = true;
                return 0xff;
            }
            double r8 = (double)l.PawnLumosRadius * 0.8f;
            if ((l.LumosType & 2) == 0 && (l.LumosType & 1) == 0) return -1;
            float t = (float)(dist / r8);
            // `cmp 1.0f bits, t bits; jae`: t's bits as unsigned, so a negative t takes 1.0
            double x = BitConverter.SingleToUInt32Bits(1f) >= BitConverter.SingleToUInt32Bits(t) ? t : 1.0;
            int v;
            if ((l.LumosType & 2) != 0) v = Ftol(x * 255.0f);
            else { v = Ftol(255.0f - x * 255.0f); if (v > 200) return 200; }
            return v < 0x10 ? 0x10 : v;
        }

        static int Ftol(double x) => unchecked((int)(long)Math.Truncate(x));
    }
}
