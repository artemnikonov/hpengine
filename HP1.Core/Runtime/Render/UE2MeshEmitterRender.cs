// HP3 (UE2) mesh emitter frame output: UMeshEmitter::RenderParticles, from the HP3 Engine.dll disassembly [0x10446e20..
// 0x10448534] (decompile read alongside). The emitter's UStaticMesh drawn once per live particle and mesh section: the
// mesh's own vertex stream, every UV stream and its index buffer, one transform per particle (scale, spin, location,
// the owner's rotation and location), the particle colour as the global colour, the section's material (or the owner's
// UParticleMaterial / a ColorModifier around the section material).
// Judge: tools/hp3/particle_judge.py (the real body under unicorn with a recording FRenderInterface).
using System;
using System.Collections.Generic;
using HP1.Core;

namespace HP1.UEScript.Render
{
    // What the mesh emitter draw reads outside the emitter objects (the caller's FDynamicActor, the level's assets).
    public sealed class UE2MeshEmitterInputs
    {
        public Func<UE2MeshEmitter, UE2SmMesh> Mesh;          // the emitter's StaticMesh (+0x4b0) data; null: None
        public Func<int, UEMaterialNode> Skin;                // the owner's GetSkin (AActor's, vtable +0xa4): Skins(i) or null
        public UEMaterialNode DefaultMaterial;                // the Material class default's DefaultMaterial (+0x30)
        public IReadOnlyList<object> Lights = Array.Empty<object>();   // the FDynamicActor's light list, as SetLight passes them
        public uint Ambient;                                  // FDynamicActor +0xb8
    }

    public static class UE2MeshEmitterRender
    {
        // The two objects the body constructs on first use and keeps for the process (statics 0x107f9c0c / 0x107f9c08).
        static UEMaterialNode _colorModifier, _wireShader;
        // Made by UE2BspLightPass.ClassDefaults (StaticConstructObject: the class defaults); a new frame host (its own material
        // graph) starts without them, as UE2BspLightPass.ResetStatics.
        public static void ResetStatics() { _colorModifier = _wireShader = null; }

        // the matrices of Transform live in tick scratch: SetTransform copies the product into the frame
        static float[] M() => UE2TickScratch.M16();
        static float[] Scale(UEVector s) => UEHp3Matrix.Set(M(), s.x, 0, 0, 0, 0, s.y, 0, 0, 0, 0, s.z, 0, 0, 0, 0, 1);

        // Original: Engine.dll ?RenderParticles@UMeshEmitter@@UAEHPAVFDynamicActor@@PAVFLevelSceneNode@@PAV?$TList@PAVFDynamicLight@@@@PAVFRenderInterface@@@Z [HP3 0x10446e20]
        // Returns the number of (section, live particle) draws.
        public static int RenderParticles(UE2MeshEmitter e, UE2ParticleDrawView view, UE2RenderList ri, UE2MeshEmitterInputs inp)
        {
            e.MarkRendered();                                  // UParticleEmitter::RenderParticles [0x10464780]
            UE2SmMesh sm = inp.Mesh(e);
            if (sm is null) return 0;
            UE2Emitter o = e.Owner;
            // [0x10446e86..0x10446f51]: lit = UseMeshBlendMode && !IsWire && IsLit; EnableLighting(lit, 0, lit, NULL,
            // RendMap == 7, FSphere(&BoundingBox, 2)); lit: the owner's bUnlit cleared, SetAmbientLight(FDynamicActor +0xb8),
            // SetLight(i, light, 1) per light in list order
            bool lit = e.UseMeshBlendMode && !view.IsWire && view.IsLit;
            FSphere s = UE2Math.Sphere(stackalloc UEVector[] { e.BoundingBox.Min, e.BoundingBox.Max });
            ri.EnableLighting(lit, false, lit, null, view.RendMap == 7, new FSphere4(s.X, s.Y, s.Z, s.W));
            if (lit)
            {
                o.bUnlit = false;
                ri.SetAmbientLight(inp.Ambient);
                for (int i = 0; i < inp.Lights.Count; i++) ri.SetLight(i, inp.Lights[i], 1f);
            }
            // [0x10446f53..0x10446fbe]: SetVertexStreams(0, {VertexStream, UVStreams...}, 1 + UVStreams.Num); SetIndexBuffer(+0xd0, 0)
            ri.SetVertexStreams(0, UE2StaticMeshDraw.VertexAndUVStreams(sm));
            ri.SetIndexBuffer(UE2StaticMeshDraw.MeshIndexBuffer(sm), 0);
            UE2StaticMesh mesh = sm.Data;
            int drawn = 0;
            for (int si = 0; si < mesh.Sections.Length; si++)
            {
                FStaticMeshSection sec = mesh.Sections[si];
                // [0x10446feb..0x1044706b]: GetSkin(i), else Materials[i].Material, else the Material default's DefaultMaterial
                // (a default that is not a UMaterial: GError)
                UEMaterialNode mat = inp.Skin(si);
                if (mat is null)
                {
                    if (si >= sm.Materials.Length) throw new NotSupportedException($"UMeshEmitter::RenderParticles: section {si} past the mesh's Materials array");
                    mat = sm.Materials[si] ?? inp.DefaultMaterial ?? throw new NotSupportedException("UMeshEmitter::RenderParticles: Material.DefaultMaterial is None");
                }
                if (sec.Word10 == 0) continue;
                if (!e.UseMeshBlendMode)
                {
                    // [0x10447092..0x104471ee]: the owner's UParticleMaterial, SetMaterial(it, 0, 0, 0)
                    UE2ParticleMaterial pm = o.ParticleMaterial;
                    pm.ParticleBlending = e.DrawStyle;
                    pm.BitmapMaterial = view.RendMap == 7 ? null : mat.IsA("BitmapMaterial") ? mat : null;
                    pm.BlendBetweenSubdivisions = 0;
                    pm.RenderTwoSided = e.RenderTwoSided ? 1 : 0;
                    pm.UseTFactor = 1;
                    pm.AlphaTest = e.AlphaTest ? 1 : 0; pm.AlphaRef = e.AlphaRef;
                    pm.AcceptsProjectors = e.AcceptsProjectors;
                    pm.ZTest = e.ZTest ? 1 : 0; pm.ZWrite = e.ZWrite ? 1 : 0;
                    pm.Wireframe = view.IsWire ? 1 : 0;
                    ri.SetMaterial(pm.Snapshot());
                }
                else
                {
                    // [0x104471f3..0x1044733d]: the ColorModifier made on first use; wireframe: the Shader made on first use with
                    // Wireframe (+0x60 bit 2) set; else UseParticleColor: ColorModifier.Material (+0x3c) = the section material
                    _colorModifier ??= UE2BspLightPass.ClassDefaults("ColorModifier");
                    if (view.IsWire)
                    {
                        if (_wireShader is null) { _wireShader = UE2BspLightPass.ClassDefaults("Shader"); _wireShader.V["Wireframe"] = 1; }
                        ri.SetMaterial(_wireShader);
                    }
                    else if (e.UseParticleColor)
                    {
                        _colorModifier.R["Material"] = mat;
                        ri.SetMaterial(_colorModifier);
                    }
                    else ri.SetMaterial(mat);
                }
                for (int i = 0; i < e.ActiveParticles; i++)
                {
                    ref FParticle p = ref e.Particles[i];
                    if ((p.Flags & 1) == 0) continue;
                    drawn++;
                    // NOT ORIGINAL, render only (D-93): the particle's transform tagged by its slot, with its Location / OldLocation
                    ri.SetTransform(0, Transform(e, o, p), new UE2InterpPart(o.Obj ?? (object)o, e, i) { HasLocation = true, Location = p.Location, OldLocation = p.OldLocation });
                    ri.SetGlobalColor(p.Color);
                    // DrawPrimitive(IsStrip (+4) != 0, FirstIndex, NumPrimitives, MinVertexIndex, MaxVertexIndex)
                    ri.DrawPrimitive(sec.Int04 != 0 ? 1 : 0, sec.Word08, sec.Word10, sec.Word0A, sec.Word0C);
                }
            }
            return drawn;
        }

        // [0x1044737d..0x1044849b]: M = Translation(-PrePivot) * Scale(Size) [* Rotation(spin)] * Translation(Location)
        // [* Rotation(Owner.Rotation) * Translation(Owner.Location)] for CoordinateSystem 1], products left to right. The spin
        // (SpinParticles): Pitch = ftol(SpinsPerSecond.Y * Time + StartSpin.Y), Yaw from X, Roll from Z.
        static float[] Transform(UE2MeshEmitter e, UE2Emitter o, in FParticle p)
        {
            UEVector pp = o.PrePivot;
            float[] m = UE2Math.MatMul(UE2Math.TranslationMatrix(-pp.x, -pp.y, -pp.z, M()), Scale(p.Size), M());
            if (e.SpinParticles)
            {
                float t = p.Time;
                int Spin(float sps, float start) => UE2Math.Ftol((double)sps * t + start);
                var rot = new UERotator(Spin(p.SpinsPerSecond.y, p.StartSpin.y), Spin(p.SpinsPerSecond.x, p.StartSpin.x), Spin(p.SpinsPerSecond.z, p.StartSpin.z));
                m = UE2Math.MatMul(m, UE2Math.RotationMatrix(rot, M()), M());
            }
            m = UE2Math.MatMul(m, UE2Math.TranslationMatrix(p.Location.x, p.Location.y, p.Location.z, M()), M());
            if (e.CoordinateSystem == 1)
            {
                m = UE2Math.MatMul(m, UE2Math.RotationMatrix(o.Rotation, M()), M());
                m = UE2Math.MatMul(m, UE2Math.TranslationMatrix(o.Location.x, o.Location.y, o.Location.z, M()), M());
            }
            return m;
        }
    }
}
