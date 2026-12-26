// HP3 (UE2) UVertMeshInstance::Render: the FRenderInterface calls that draw one vertex-animated actor (transform, lighting,
// the mesh's dynamic vertex stream filled by GetFrame, a dynamic index buffer built per frame from the faces the LOD keeps,
// one DrawPrimitive per section with its material), recorded into Core's UE2RenderList (UE2RenderInterface.cs).
// Ported from the HP3 Engine.dll bodies named above each function (disassembly read). x87 at control word 0x027F: a register
// value is a double, a store to a float rounds once.
// Refused loudly (NotSupportedException), editor or debug paths: wireframe (UViewport::IsWire or instance +0x70: transient
// UShaders built by StaticConstructObject replace the materials), RendMap 7 (the same for the lighting-only view), the
// bounding box (viewport +0x108).
// Judge: tools/hp3/mesh_judge.py, operation VDR (the real Render under unicorn with a recording FRenderInterface).
using System;
using System.Collections.Generic;
using HP1.UEScript;
using HP1.UEScript.Render;

namespace HP1.Core
{
    // A section of UVertMesh +0x1d8 (0x60 bytes; the members Render reads). Built by RenderPreProcess.
    public sealed class FVertMeshSection
    {
        public ushort Material00;            // +0: the faces' material index (face +6)
        public ushort FirstIndex02;          // +2: Render writes the index count before the section's faces
        public ushort MinIndex04, MaxIndex06;   // +4 = 0, +6 = wedge count - 1
        public ushort FirstFace0E;           // +0xe
        public ushort NumFaces10;            // +0x10
    }

    public static class UE2VertMeshRender
    {
        const double FovToHalfRad = 0.008726646259971648;   // qword 0x10675f78
        const float LodVertScale = 0.003f, LodVertBias = 0.25f;           // 0x1067534c, 0x1066d6c8
        const float LodSizeScale = 0.00109375f, LodSizeBias = 0.3f;       // 0x1067a73c, 0x1066ca74
        const float LodMetricScale = 530f;                                // 0x1067e45c

        // Once per mesh (the sections array empty): the stream's records (+0x194, one per wedge, 0x20 bytes) rebuilt with the
        // wedges' U, V (+0x18, +0x1c; positions and normals are GetFrame's), the stream revision (+0x1a8) bumped, a log line,
        // and the sections: consecutive faces (+0xac) of one material (face +6) share one. Returns 0 when already done.
        // Original: Engine.dll ?RenderPreProcess@UVertMesh@@QAEHXZ [HP3 thunk 0x10309949, body 0x1054b750]
        public static int RenderPreProcess(UE2VertMesh m)
        {
            if (m.Sections1D8 != null && m.Sections1D8.Count != 0) return 0;
            // FArray::Add (0x1054b7c3) leaves the records uninitialised; GetFrame's tween branch caps its writes at CachedVerts
            // (+0xa0) while Render indexes up to the metric LOD, so a LOD growing during a tween draws records never written
            // NOT ORIGINAL (author 2026-12-09): the original draws uninitialised stream records here
            var v = new FAnimMeshVertex[m.ItemsC4.Length];
            for (int i = 0; i < v.Length; i++) { v[i].F18 = m.ItemsC4[i].Float04; v[i].F1C = m.ItemsC4[i].Float08; }
            m.Vertices194 = v;
            m.Int1A8++;
            var secs = new List<FVertMeshSection>();
            FVertMeshSection cur = null;
            for (int f = 0; f < m.ItemsAC.Length; f++)
            {
                ushort mat = m.ItemsAC[f].Word06;
                if (cur == null || cur.Material00 != mat)
                {
                    cur = new FVertMeshSection { Material00 = mat, FirstFace0E = (ushort)f, MinIndex04 = 0, MaxIndex06 = (ushort)(m.ItemsC4.Length - 1) };
                    secs.Add(cur);
                }
                cur.NumFaces10++;
            }
            m.Sections1D8 = secs;
            return 1;
        }

        // Original: Core.dll ?GetAbsMax@FVector@@QBEMXZ [HP3 Core 0x1010b980] (fcom/fchs: an unordered component is negated;
        // an unordered compare takes the later one)
        static float GetAbsMax(in UEVector v)
        {
            float az = v.z < 0f || float.IsNaN(v.z) ? -v.z : v.z, ay = v.y < 0f || float.IsNaN(v.y) ? -v.y : v.y, ax = v.x < 0f || float.IsNaN(v.x) ? -v.x : v.x;
            float m = ax < ay || float.IsNaN(ax) || float.IsNaN(ay) ? ay : ax;
            return m < az || float.IsNaN(m) || float.IsNaN(az) ? az : m;
        }

        // Original: Core.dll ?appRound@@YAHM@Z [HP3 Core 0x10118cb0]   _ftol2(floor((double)f + 0.5))
        static int AppRound(float f) => UE2Math.Ftol(Math.Floor((double)f + 0.5));

        // The LOD's vertex count: the metric of the skeletal body with the viewport's +0x8c in place of the render target size,
        // the scene node's projection, 530 and the mesh's vertex count as factors, at least the mesh's +0xe4, rounded,
        // at most the vertex count.
        static int LodVerts(UE2VertMesh m, UE2SkelDrawActor a, UE2SkelDrawView view)
        {
            float tan = UEX87Transcendental.AppTan(X87Ext.From((double)view.FovAngle * FovToHalfRad)).ToFloat();
            float va = (float)((double)m.Int60 * LodVertScale + LodVertBias);
            float vb = (float)((double)view.Viewport8C * LodSizeScale + LodSizeBias);
            double d = (double)UE2SkeletalRender.ProjectW(view.Projection, a.Pose.Location) - m.FloatEC;
            if (!(1.0 < d) && !double.IsNaN(d)) d = 1.0;               // fcomp: 1.0 below d or unordered keeps d
            float q = (float)(((d * m.FloatE0) * va) * tan);
            float s = a.Pose.DrawScale;
            if (s < 0f || float.IsNaN(s)) s = -s;
            float gmax = GetAbsMax(a.Pose.DrawScale3D);
            double metric = (((((((double)m.FloatDC / q) * a.LODBias) * s) * gmax) * vb) * LodMetricScale) * m.Int60;
            float minv = m.IntE4;
            float v = minv < metric || double.IsNaN(metric) ? (float)metric : minv;
            int lod = AppRound(v);
            return lod > m.Int60 ? m.Int60 : lod;
        }

        static readonly UE2VertexComponent[] AnimMeshComponents = { new(1, 0), new(1, 1), new(2, 4) };

        // da: FDynamicActor +0xa8 bounding sphere, +0xb8 ambient colour. lights: the TList nodes' lights in order.
        // meshMaterial: the mesh's Materials (+0x70) element by index. The stream (the mesh's +0x188, Kind "VertStream", stride
        // 0x20) holds the mesh's records after GetFrame; the index buffer is this frame's (Kind "RawIndexBuffer").
        // Original: Engine.dll ?Render@UVertMeshInstance@@UAEXPAVFDynamicActor@@PAVFLevelSceneNode@@PAV?$TList@PAVFDynamicLight@@@@PAV?$TList@PAVFProjectorRenderInfo@@@@PAVFRenderInterface@@@Z [HP3 0x1054b9a0]
        public static void Render(UE2VertMeshInstance inst, UE2SkelDrawActor a, in FSphere4 daSphere, uint daAmbient,
            UE2SkelDrawView view, IReadOnlyList<object> lights, Func<int, object> meshMaterial, UE2RenderList ri)
        {
            UE2VertMesh m = inst.Mesh;                                   // the actor's Mesh (+0xb8)
            if (m.Sections1D8 == null || m.Sections1D8.Count == 0) RenderPreProcess(m);
            ri.SetTransform(0, inst.MeshToWorldMatrix(a.Pose, UE2TickScratch.M16()), ri.InterpActor);   // SetTransform copies it
            int lod = LodVerts(m, a, view);
            if (m.Sections1D8.Count == 0) return;
            if (!a.HasTexture && !a.ZoneEnvironmentMap && !a.LevelEnvironmentMap) return;   // +0x25c, Region.Zone +0x464, Level +0x464
            bool wire = view.IsWire;
            if (wire || inst.Int70 != 0) throw new NotSupportedException("vertex mesh Render: wireframe (IsWire or instance +0x70)");

            // GetFrame (vtable +0x124) into the stream's records, flags 0: per wedge position and normal
            int lodv = lod;
            float[] rec = new float[m.Vertices194.Length * 8];
            for (int i = 0; i < m.Vertices194.Length; i++) Unpack(m.Vertices194[i], rec, i * 8);
            inst.GetFrame(rec, 8, ref lodv, 0);
            for (int i = 0; i < m.Vertices194.Length; i++) m.Vertices194[i] = Pack(rec, i * 8);

            // the index list: per section, the faces whose collapse threshold (+0xa0) is within the LOD, corners in the order
            // +4, +2, +0, each wedge followed down the collapse chain (+0xb8) while its vertex is past the LOD
            var idx = new List<ushort>(m.ItemsAC.Length * 3);
            var counts = new int[m.Sections1D8.Count];
            for (int s = 0; s < m.Sections1D8.Count; s++)
            {
                FVertMeshSection sec = m.Sections1D8[s];
                sec.FirstIndex02 = (ushort)idx.Count;
                int drawn = 0;
                for (int j = 0; j < sec.NumFaces10; j++)
                {
                    int f = sec.FirstFace0E + j;
                    if (m.WordsA0[f] > lod) continue;
                    FLodMeshItemAC face = m.ItemsAC[f];
                    foreach (ushort c in new[] { face.Word04, face.Word02, face.Word00 })
                    {
                        int w = c;
                        while (m.ItemsC4[w].Word00 >= lod) w = m.WordsB8[w];
                        idx.Add((ushort)w);
                    }
                    drawn++;
                }
                counts[s] = drawn;
            }

            bool rm7 = view.RendMap == 7;
            if (a.Selected && (view.ShowFlags & 0x20000) != 0)
            {
                ri.EnableLighting(true, false, false, null, true, new FSphere4(0, 0, 0, 0));
                ri.SetAmbientLight(0xff80ff80);
            }
            else if ((UE2SkeletalRender.GetAmbientLightingActor(a).Flags2C0 & 1) == 0 && view.IsLit)
            {
                ri.EnableLighting(true, false, true, null, rm7, daSphere);
                for (int i = 0; i < lights.Count && i < a.MaxLights; i++) ri.SetLight(i, lights[i], 1f);
                ri.SetAmbientLight(daAmbient);
            }
            else ri.SetAmbientLight(0xffffffff);

            // the mesh's +0x188 is an FAnimMeshVertexStream (UVertMesh ctor 0x103aac1c): GetComponents [HP3 0x1033a0b0] Float3
            // Position, Float3 Normal, Float2 TexCoord0
            // InterpKey: NOT ORIGINAL, render only (D-93): this actor's animated frame across ticks
            var stream = new UE2VertexStream
            {
                Owner = m,
                Kind = "VertStream",
                Stride = 0x20,
                Data = rec,
                Components = AnimMeshComponents,
                InterpKey = ri.InterpActor is null ? null : new UE2InterpPart(ri.InterpActor, inst, 0)
            };
            ri.SetDynamicStream(0, stream);
            ri.SetDynamicIndexBuffer(new UE2IndexBuffer { Owner = inst, Kind = "RawIndexBuffer", Indices = idx.ToArray() }, UE2RenderList.DynamicBase);
            if (rm7) throw new NotSupportedException("vertex mesh Render: RendMap 7 (a transient lighting-only UShader)");
            for (int s = 0; s < m.Sections1D8.Count; s++)
            {
                FVertMeshSection sec = m.Sections1D8[s];
                if (counts[s] == 0 || sec.NumFaces10 == 0) continue;
                // the mesh's MeshGetInstance(actor) (vtable +0x94) is this instance; its GetMaterial (vtable +0x120)
                object mat = UE2SkeletalRender.GetMaterial(m, meshMaterial, m.ItemsD0[sec.Material00].Int04, a);
                if (sec.Material00 < a.Skins.Length) mat = a.Skins[sec.Material00];   // AActor::GetSkin (vtable +0xa4)
                ri.SetMaterial(mat);
                ri.DrawPrimitiveAtDynamicIndex(0, sec.FirstIndex02, counts[s], sec.MinIndex04, sec.MaxIndex06);
            }
            if (view.Vp108 != 0) throw new NotSupportedException("vertex mesh Render: bounding box (viewport +0x108)");
        }

        static void Unpack(in FAnimMeshVertex v, float[] d, int o)
        { d[o] = v.F00; d[o + 1] = v.F04; d[o + 2] = v.F08; d[o + 3] = v.F0C; d[o + 4] = v.F10; d[o + 5] = v.F14; d[o + 6] = v.F18; d[o + 7] = v.F1C; }
        static FAnimMeshVertex Pack(float[] d, int o) => new()
        { F00 = d[o], F04 = d[o + 1], F08 = d[o + 2], F0C = d[o + 3], F10 = d[o + 4], F14 = d[o + 5], F18 = d[o + 6], F1C = d[o + 7] };
    }
}
