// HP3 (UE2) UVertMeshInstance: the instance UMesh::MeshGetInstance makes for a UVertMesh (UVertMesh::MeshGetInstanceClass
// [HP3 0x1033b450]); one animation channel in the instance itself (+0xb8..+0xe4), the sequences are the mesh's (+0x15c).
// Ported from the HP3 Engine.dll bodies named above each function (disassembly read; the decompile loses the x87 order).
// x87: control word 0x027F (53-bit), so register values are doubles and every float store rounds once.
// NOT here: GetMeshVerts / the pose bounds, FreezeAnimAt (UMeshInstance's). GetFrame (the vertex pose) is below; Render is
// UE2VertMeshRender.cs.
// Judge: tools/hp3/anim_judge.py, vertex units (the real bodies under unicorn over every shipped UVertMesh).
using System;
using HP1.UEScript;
using HP1.UEScript.Render;

namespace HP1.Core
{
    // The UMeshInstance virtuals the actor's animation natives call through the instance (vtable slots noted), as both
    // instance classes implement them.
    public interface IUE2MeshInstance
    {
        bool PlayAnim(int channel, UEName sequence, float rate, float tweenTime, int loop);   // +0xac
        bool UpdateAnimation(float deltaSeconds);                                               // +0xa8
        FMeshAnimSeq GetAnimNamed(UEName name);                                                 // +0xb8
        bool IsAnimating(int channel);                                                          // +0xe0
        int IsAnimLooping(int channel);                                                         // +0xf0
        bool IsAnimPastLastFrame(int channel);                                                  // +0xf4
        bool AnimStopLooping(int channel);                                                      // +0xf8
        UEName GetActiveAnimSequence(int channel);                                              // +0xfc
        float GetActiveAnimRate(int channel);                                                   // +0x100
        double GetActiveAnimFrame(int channel);                                                 // +0x104 (st0)
        float GetActiveAnimTime(int channel);                                                   // +0x108
        float GetActiveAnimNumFrames(int channel);                                              // +0x10c
        void SetAnimFrame(int channel, float frame, int unitTime);                              // +0x114
    }

    public sealed class UE2VertMeshInstance : IUE2MeshInstance
    {
        public IUE2AnimOwner Owner;          // ULodMeshInstance::GetActor (+0x5c)
        public UE2VertMesh Mesh;             // +0x58 (ULodMeshInstance::GetMesh)
        public int Status;                   // ULodMeshInstance::GetStatus / SetStatus
        public bool Deleted;                 // vtable +0xc (1) was called: the instance deleted itself
        public UEName AnimSequence;          // +0xb8 (null = NAME_None)
        public float AnimRate;               // +0xbc
        public float AnimFrame;              // +0xc0
        public float AnimLast;               // +0xc4
        public float TweenRate;              // +0xc8
        public float OldAnimRate;            // +0xcc
        public float OrigRate;               // +0xd0
        public int IntDC;                    // +0xdc: only ever cleared
        public int bAnimLoop;                // +0xe0
        public int bAnimNotify;              // +0xe4
        public int Int70;                    // +0x70: wireframe (vertex Render refuses it)
        public int Int7C;                    // +0x7c (ULodMeshInstance): MeshToWorld: Location / Rotation / scale only; the port has no writer

        static bool Same(UEName a, UEName b) => string.Equals(a?.Value ?? "None", b?.Value ?? "None", StringComparison.OrdinalIgnoreCase);
        static bool IsNone(UEName a) => Same(a, null);

        // Original: Engine.dll ?GetAnimNamed@UVertMeshInstance@@UAEPAXVFName@@@Z [HP3 0x10549250]
        // Original: Engine.dll ?GetAnimSeq@UVertMeshInstance@@QAEPAUFMeshAnimSeq@@VFName@@@Z [HP3 0x105485d0] (the same walk)
        public FMeshAnimSeq GetAnimNamed(UEName name)
        {
            foreach (FMeshAnimSeq s in Mesh.AnimSeqs15C) if (Same(name, s.Name00)) return s;
            return null;
        }

        // Original: Engine.dll ?AnimGetFrameCount@UVertMeshInstance@@UAEMPAX@Z [HP3 0x10547d50] (fild +0x14; a null
        // sequence is read through: refused)
        static float FrameCount(FMeshAnimSeq s) => s?.Int14 ?? throw new InvalidOperationException("HP3 UVertMeshInstance::AnimGetFrameCount of no sequence: the original reads through a null pointer");
        // Original: Engine.dll ?AnimGetRate@UVertMeshInstance@@UAEMPAX@Z [HP3 0x10547d70]
        static float Rate(FMeshAnimSeq s) => s.Float18;
        // Original: Engine.dll ?AnimGetNotifyCount@UVertMeshInstance@@UAEHPAX@Z [HP3 0x10547d90]
        static int NotifyCount(FMeshAnimSeq s) => s.Notifys1C.Length;

        // AActor::IsAnimating(0) [HP3 0x103da220] of the instance's actor: its instance is this one (UMesh::MeshGetInstance
        // returns the actor's instance when actor and mesh match).
        bool ActorIsAnimating() => Owner.DrawTypeIsMesh && Owner.HasMesh && IsAnimating(0);

        // Original: Engine.dll ?IsAnimating@UVertMeshInstance@@UAEHH@Z [HP3 0x10548060]
        // An actor, channel 0, a sequence; tweening (frame below 0 or unordered): TweenRate != 0, else AnimRate != 0
        // (test ah,0x44: unordered counts as not equal).
        public bool IsAnimating(int channel)
        {
            if (Owner is null || channel != 0 || IsNone(AnimSequence)) return false;
            return (AnimFrame < 0f || float.IsNaN(AnimFrame) ? TweenRate : AnimRate) != 0f;
        }

        // Original: Engine.dll ?IsAnimTweening@UVertMeshInstance@@UAEHH@Z [HP3 0x10548270] (0)
        public bool IsAnimTweening(int channel) => false;
        // Original: Engine.dll ?IsAnimLooping@UVertMeshInstance@@UAEHH@Z [HP3 0x10548290] (any channel)
        public int IsAnimLooping(int channel) => bAnimLoop;
        // fld AnimFrame; fcomp AnimLast; test ah,5; jp: true only when AnimFrame is below AnimLast (any channel).
        // Original: Engine.dll ?IsAnimPastLastFrame@UVertMeshInstance@@UAEHH@Z [HP3 0x105482b0]
        public bool IsAnimPastLastFrame(int channel) => AnimFrame < AnimLast;
        // Original: Engine.dll ?AnimStopLooping@UVertMeshInstance@@UAEHH@Z [HP3 0x105482e0]
        public bool AnimStopLooping(int channel) { bAnimLoop = 0; IntDC = 0; return true; }

        // Original: Engine.dll ?GetActiveAnimSequence@UVertMeshInstance@@UAE?AVFName@@H@Z [HP3 0x10548310]
        public UEName GetActiveAnimSequence(int channel) => channel == 0 ? AnimSequence ?? new UEName("None") : new UEName("None");
        // Original: Engine.dll ?GetActiveAnimRate@UVertMeshInstance@@UAEMH@Z [HP3 0x10548350]
        public float GetActiveAnimRate(int channel) => channel == 0 ? AnimRate : 0f;
        // Original: Engine.dll ?GetActiveAnimFrame@UVertMeshInstance@@UAEMH@Z [HP3 0x10548380] (frame count * AnimFrame, st0)
        public double GetActiveAnimFrame(int channel) => channel == 0 ? (double)FrameCount(GetAnimNamed(AnimSequence)) * AnimFrame : 0.0;
        // Original: Engine.dll ?GetActiveAnimTime@UVertMeshInstance@@UAEMH@Z [HP3 0x105483d0]
        public float GetActiveAnimTime(int channel) => channel == 0 ? AnimFrame : 0f;
        // Original: Engine.dll ?GetActiveAnimNumFrames@UVertMeshInstance@@UAEMH@Z [HP3 0x10548400] (no such sequence: 0)
        public float GetActiveAnimNumFrames(int channel) => channel == 0 && GetAnimNamed(AnimSequence) is { } s ? FrameCount(s) : 0f;

        // Original: Engine.dll ?StopAnimating@UVertMeshInstance@@UAEHXZ [HP3 0x10548190]
        public bool StopAnimating()
        {
            if (Owner is null) return false;
            AnimSequence = null; AnimFrame = 0f; AnimRate = 0f;
            return true;
        }

        // Channel ignored. UnitTime 0: AnimFrame = Frame; else Frame / (frame count - 1) when the count is at least 1.
        // Original: Engine.dll ?SetAnimFrame@UVertMeshInstance@@UAEXHMH@Z [HP3 0x10547bd0]
        public void SetAnimFrame(int channel, float frame, int unitTime)
        {
            if (unitTime == 0) { AnimFrame = frame; return; }
            double n = FrameCount(GetAnimNamed(AnimSequence));
            if (n < 1.0) { AnimFrame = frame; return; }                 // fcom 1.0; test ah,1: below (or unordered) keeps Frame
            // a one-frame sequence and Frame 0: 0 / 0, the x87's invalid result is the negative quiet NaN 0xffc00000
            // (the host's default NaN differs by platform)
            AnimFrame = frame == 0f && n == 1.0 ? BitConverter.Int32BitsToSingle(unchecked((int)0xffc00000)) : (float)(frame / (n - 1.0));
        }

        // Channel 0 only (else a log line and 0): AnimSequence and AnimFrame set; no notifies.
        // Original: Engine.dll ?AnimForcePose@UVertMeshInstance@@UAEHVFName@@MMH@Z [HP3 0x10547db0]
        public bool AnimForcePose(UEName sequence, float frame, float delta, int channel)
        {
            if (channel != 0) { Owner?.Log($"AnimForcePose: channel {channel}"); return false; }
            AnimSequence = sequence; AnimFrame = frame;
            return true;
        }

        // Original: not exported: FUN_103dab80 [HP3 0x103dab80] (fld a; fcomp b; C0 -> b, else a)
        static float MaxOrFirst(float a, float b) => a < b ? b : a;

        // The channel argument is not read. Sequence not found: a log line, 0; no actor: 0.
        // Original: Engine.dll ?PlayAnim@UVertMeshInstance@@UAEHHVFName@@MMH@Z [HP3 0x10548b40]
        public bool PlayAnim(int channel, UEName sequence, float rate, float tweenTime, int loop)
        {
            FMeshAnimSeq seq = GetAnimNamed(sequence);
            if (seq is null) { Owner?.Log($"PlayAnim: Sequence '{sequence?.Value ?? "None"}' not found"); return false; }
            if (Owner is null) return false;
            float frames, seqRate, invF;
            double inv;
            if (loop == 0)
            {
                if (!(rate > 0f))                                       // 0x10548be3: test ah,0x41
                {
                    if (rate != 0f) return false;                       // 0x10548fe9: not equal or unordered
                    frames = FrameCount(seq);
                    AnimSequence = sequence; AnimLast = 0f; bAnimNotify = 0; IntDC = 0; bAnimLoop = 0; AnimRate = 0f; OldAnimRate = 0f;
                    if (tweenTime > 0f)
                    {
                        TweenRate = (float)(1.0 / ((double)tweenTime * frames));
                        AnimFrame = (float)(-1.0 / frames);
                    }
                    else { TweenRate = 0f; AnimFrame = 0f; }
                    return true;
                }
                if (IsNone(AnimSequence)) tweenTime = 0f;
                frames = FrameCount(seq);
                AnimSequence = sequence;
                seqRate = Rate(seq);
            }
            else
            {
                frames = FrameCount(seq); seqRate = Rate(seq);
                if (Same(AnimSequence, sequence) && bAnimLoop != 0 && ActorIsAnimating())
                {
                    double o = (double)seqRate / frames;                // 0x10548e04: st0 kept for the product
                    IntDC = 0;
                    OrigRate = (float)o;
                    AnimRate = OldAnimRate = (float)(o * rate);
                    return true;
                }
                AnimSequence = sequence;
            }
            inv = 1.0 / frames; invF = (float)inv;                      // fst: the float copy; st0 goes on
            double orig = inv * seqRate;
            OrigRate = (float)orig;
            AnimRate = (float)(orig * rate);
            AnimLast = (float)(1.0 - invF);
            int notifies = NotifyCount(seq);
            IntDC = 0; bAnimLoop = loop != 0 ? 1 : 0; bAnimNotify = notifies != 0 ? 1 : 0;
            if (AnimLast == 0f)
            {
                bAnimNotify = 0; OldAnimRate = 0f;
                TweenRate = tweenTime > 0f ? (float)(1.0 / tweenTime) : 10f;
                AnimRate = 0f;
                AnimFrame = (float)(invF * -1.0);
            }
            else if (tweenTime > 0f)
            {
                TweenRate = (float)(1.0 / ((double)frames * tweenTime));
                AnimFrame = (float)(invF * -1.0);
            }
            else if (tweenTime != -1f)                                  // also unordered
            {
                AnimFrame = loop != 0 ? 0.0001f : 0.001f;               // 0x38d1b717 / 0x3a83126f
                TweenRate = 0f;
            }
            else
            {
                AnimFrame = (float)(invF * -1.0);
                if (OldAnimRate > 0f) TweenRate = OldAnimRate;
                else if (!(OldAnimRate < 0f)) TweenRate = (float)(1.0 / ((double)frames * 0.025f));
                else
                {
                    double size = UE2Math.Size(Owner.Velocity);    // FVector::Size, st0
                    TweenRate = MaxOrFirst((float)(AnimRate * 0.5), (float)(size * OldAnimRate * -1.0));
                }
            }
            OldAnimRate = AnimRate;                                     // 0x10548d81
            return true;
        }

        // Up to four steps while the actor animates and time is left (> 0): tween to frame 0 (AnimEnd when the rate is 0),
        // advance by AnimRate (a negative rate scales by the actor's speed, at least 0.3), the nearest crossed notify
        // (its object's Notify), the end: a loop wraps past 1.0 (AnimEnd once per lap), a play stops at AnimLast (AnimEnd).
        // Then ReplicateAnim of the channel; a status 2 set meanwhile deletes the instance.
        // Original: Engine.dll ?UpdateAnimation@UVertMeshInstance@@UAEHM@Z [HP3 0x10548650]
        public bool UpdateAnimation(float deltaSeconds)
        {
            Status = 1;
            float seconds = deltaSeconds;
            int iterations = 0;
            while (ActorIsAnimating() && seconds > 0f && ++iterations <= 4 && (Status & 2) == 0)
            {
                float old = AnimFrame;
                if (AnimFrame < 0f || float.IsNaN(AnimFrame))           // test ah,1: below or unordered
                {
                    double v = (double)seconds * TweenRate + AnimFrame;   // 0x10548936
                    AnimFrame = (float)v;
                    if (v < 0.0 || double.IsNaN(v)) break;
                    AnimFrame = 0f;
                    seconds = (float)(((double)seconds * v) / (v - old));
                    if (AnimRate == 0f) Owner.AnimEnd(0);               // test ah,0x44; jp: equal only
                    continue;
                }
                double step;
                if (AnimRate < 0f || float.IsNaN(AnimRate))            // test ah,1
                {
                    step = -(UE2Math.Size(Owner.Velocity) * AnimRate);
                    if (0.3f >= step) step = 0.3f;                      // fld 0.3f; fcomp st(1); C0 keeps the product
                    step *= seconds;
                }
                else step = (double)seconds * AnimRate;
                AnimFrame = (float)(step + AnimFrame);
                if (bAnimNotify != 0 && Owner.HasMesh && GetAnimNamed(AnimSequence) is FMeshAnimSeq seq)
                {
                    float best = 100000f;
                    int bestIndex = -1;
                    for (int n = 0; n < NotifyCount(seq); n++)
                    {
                        float t = seq.Notifys1C[n].Float00;             // AnimGetNotifyTime [HP3 0x10549350]
                        if (!(old < t) || AnimFrame < t || float.IsNaN(AnimFrame) || float.IsNaN(t)) continue;
                        double d = (double)t - old;
                        if (bestIndex != -1 && !(d < best)) continue;
                        best = (float)d; bestIndex = n;
                    }
                    if (bestIndex > -1)
                    {
                        float t = seq.Notifys1C[bestIndex].Float00;
                        seconds = (float)((((double)AnimFrame - t) * seconds) / ((double)AnimFrame - old));
                        AnimFrame = t;
                        // AnimGetNotifyObject [HP3 0x105493b0]: the notify's object (+8), its Notify (vtable +0x6c)
                        if (seq.Notifys1C[bestIndex].Object08 != 0) Owner.Notify(this, seq, bestIndex);
                        continue;
                    }
                }
                if (AnimFrame < AnimLast) break;                        // test ah,0x5; jnp: only "below" leaves
                if (bAnimLoop != 0)
                {
                    if (AnimFrame < 1f) seconds = 0f;                   // test ah,5; jp: at least 1 (or unordered) wraps
                    else
                    {
                        seconds = (float)((((double)AnimFrame - 1.0) * seconds) / ((double)AnimFrame - old));
                        AnimFrame = 0f;
                    }
                    if (old < AnimLast) Owner.AnimEnd(0);
                }
                else
                {
                    AnimRate = 0f;
                    seconds = (float)((((double)AnimFrame - AnimLast) * seconds) / ((double)AnimFrame - old));
                    AnimFrame = AnimLast;
                    Owner.AnimEnd(0);
                }
            }
            Owner.ReplicateAnim(0, AnimSequence, AnimRate, AnimFrame, TweenRate, AnimLast, bAnimLoop);
            if ((Status & 2) != 0) Deleted = true; else Status = 0;
            return true;
        }

        // GetMesh() (vtable +0x98, +0x58)'s BoundingSphere (UPrimitive +0x48), copied.
        // Original: Engine.dll ?GetRenderBoundingSphere@UVertMeshInstance@@UAE?AVFSphere@@PBVAActor@@@Z [HP3 thunk 0x10307d97, body 0x10547fa0]
        public FSphere GetRenderBoundingSphere() => Mesh.BoundingSphere;

        // The sequence (+0xb8) with AnimFrame (+0xc0) not below 0 (fcomp: unordered counts as below): i = appFloor(float((AnimFrame
        // + 1.0) * NumFrames)), the box Boxes168[i % N + Start] + Boxes168[(i + 1) % N + Start] (FBox::operator+, idiv's
        // remainder); otherwise the mesh's BoundingBox (+0x2c).
        // Original: Engine.dll ?GetRenderBoundingBox@UVertMeshInstance@@UAE?AVFBox@@PBVAActor@@@Z [HP3 thunk 0x10303738, body 0x105493e0]
        public FBox GetRenderBoundingBox()
        {
            FMeshAnimSeq s = GetAnimNamed(AnimSequence);
            if (s is null || AnimFrame < 0f || float.IsNaN(AnimFrame)) return Mesh.BoundingBox;
            int i = UE2Math.Ftol(Math.Floor((float)(((double)AnimFrame + 1.0) * s.Int14)));   // Core appFloor [HP3 import 0x109653ec]
            int a = i % s.Int14 + s.Int10, b = (i + 1) % s.Int14 + s.Int10;
            if ((uint)a >= (uint)Mesh.Boxes168.Length || (uint)b >= (uint)Mesh.Boxes168.Length)
                throw new NotSupportedException($"UVertMeshInstance::GetRenderBoundingBox: frame box {Math.Max(a, b)} past the mesh's {Mesh.Boxes168.Length} (the original reads past the array)");
            return UE2Math.Add(Mesh.Boxes168[a], Mesh.Boxes168[b]);
        }

        // GetFrame's vertex cache (+0x80..+0xa8). FArray::Add does not clear: the port's zeros are never read (GetFrame
        // writes every vertex below the count it later reads).
        public readonly System.Collections.Generic.List<UEVector> Verts80 = new(), Normals8C = new();   // +0x80, +0x8c
        public float Float98;                // +0x98: the tween's reference frame (-1/NumFrames of the target, then AnimFrame)
        public UEName Name9C;                // +0x9c: the sequence the cache tweens toward (null = NAME_None)
        public int CachedVerts;              // +0xa0
        public UE2VertMesh MeshA4;           // +0xa4: the mesh the cache was built for
        public float TweenAlpha;             // +0xa8

        // A packed vertex: x bits 0..10, y bits 11..21, z bits 22..31, each signed; a packed normal: three unsigned 10-bit
        // fields minus 512 (not normalized).
        static UEVector Pos(uint d) => new((int)(d << 21) >> 21, (int)(d << 10) >> 21, (int)d >> 22);
        static UEVector Nrm(uint d) => new((float)((double)(d & 0x3ff) - 512.0), (float)((double)((d >> 10) & 0x3ff) - 512.0), (float)((double)((d >> 20) & 0x3ff) - 512.0));
        // A frame blend, all three components: F(F(d * a) + p0) (d exact: integer differences)
        static UEVector Lerp(in UEVector p0, in UEVector p1, float a)
            => new((float)((double)(float)Mul((double)p1.x - p0.x, a) + p0.x), (float)((double)(float)Mul((double)p1.y - p0.y, a) + p0.y),
                   (float)((double)(float)Mul((double)p1.z - p0.z, a) + p0.z));
        // fmul: an invalid product (0 * infinity) of non-NaN operands is the x87's negative quiet NaN (the host's sign differs)
        static double Mul(double x, double y)
        {
            double r = x * y;
            return double.IsNaN(r) && !double.IsNaN(x) && !double.IsNaN(y) ? BitConverter.Int64BitsToDouble(unchecked((long)0xfff8000000000000)) : r;
        }
        // The tween toward the target, as the body orders it: x's difference is stored before the multiply, y's product is
        // stored, z stays in the register to the add.
        static UEVector Tween(in UEVector c, in UEVector t, float a)
            => new((float)((double)(float)Mul((float)((double)t.x - c.x), a) + c.x), (float)((double)(float)Mul((double)t.y - c.y, a) + c.y),
                   (float)(Mul((double)t.z - c.z, a) + c.z));

        // The vertex pose into dst (floats, stride in floats). lodVerts in: the vertices wanted, out: the vertices given.
        // A fresh cache (empty or another mesh) decodes; AnimFrame < 0 (or unordered) blends the cache toward the target
        // sequence's first frame by 1 - AnimFrame/Float98 (a new target restarts the tween; past 0.97 accumulated, only the
        // vertices the cache lacks are decoded); else frames floor(N*f) and the next, wrapped, blended by the fraction.
        // flags 1: the cache's positions; else per wedge (+0xc4) of a vertex below the count: position, normal at +3.
        // Original: Engine.dll ?GetFrame@UVertMeshInstance@@UAEXPAVAActor@@PAVFLevelSceneNode@@PAVFVector@@HAAHK@Z [HP3 thunk 0x103071c1, body 0x1054a0d0]
        public void GetFrame(float[] dst, int stride, ref int lodVerts, uint flags)
        {
            UE2VertMesh m = Mesh;
            int req = Math.Min(lodVerts, m.Int60), lod = req;
            bool kept = true;
            if (Verts80.Count == 0 || !ReferenceEquals(MeshA4, m))
            {
                if (!ReferenceEquals(MeshA4, m)) { Verts80.Clear(); Normals8C.Clear(); }
                for (int i = 0; i < m.Int60; i++) { Verts80.Add(default); Normals8C.Add(default); }
                kept = false;
                TweenAlpha = 1f; MeshA4 = m; Name9C = null; Float98 = 0f;
            }
            FMeshAnimSeq seq = GetAnimNamed(AnimSequence);   // GetAnimSeq [HP3 thunk 0x1030d233]
            if (!(AnimFrame >= 0f) && kept)
            {
                if (lod > CachedVerts) lod = CachedVerts;
                CachedVerts = lod; lodVerts = lod;
                float step = seq != null ? (float)(-1.0 / seq.Int14) : 0f;
                int target = seq != null ? seq.Int10 * m.Int60 : 0;
                float alpha = (float)(1.0 - (double)AnimFrame / Float98);
                bool newTarget = !Same(Name9C, AnimSequence);
                if (newTarget) TweenAlpha = 0f;
                if (newTarget || alpha < 0f || alpha > 1f) { Float98 = step; alpha = 0f; Name9C = AnimSequence; }
                TweenAlpha = (float)((1.0 - TweenAlpha) * alpha + TweenAlpha);
                if (TweenAlpha > 0.97f)
                {
                    alpha = 0f;
                    if (lod < req)
                    {
                        RefusePast(target + lod, req - lod);
                        for (int i = lod; i < req; i++) { Verts80[i] = Pos(m.Dwords64[target + i]); Normals8C[i] = Nrm(m.Dwords144[target + i]); }
                        lodVerts = lod = CachedVerts = req;
                    }
                }
                if (!(alpha <= 0f)) RefusePast(target, lod);
                if (!(alpha <= 0f))                          // test ah,0x41; jnp: unordered blends too
                    for (int i = 0; i < lod; i++)
                    {
                        Verts80[i] = Tween(Verts80[i], Pos(m.Dwords64[target + i]), alpha);
                        Normals8C[i] = Tween(Normals8C[i], Nrm(m.Dwords144[target + i]), alpha);
                    }
                Float98 = AnimFrame;
            }
            else
            {
                lodVerts = lod; CachedVerts = lod;
                int f0 = 0, f1 = 0; float a = 0f;
                if (seq != null)
                {
                    float fr = AnimFrame >= 0f ? AnimFrame : 0f;
                    float t = (float)((double)seq.Int14 * fr);
                    int fl = UE2Math.Floor(t);
                    a = (float)((double)t - fl);
                    f0 = (fl % seq.Int14 + seq.Int10) * m.Int60;
                    f1 = ((fl + 1) % seq.Int14 + seq.Int10) * m.Int60;
                }
                bool blend = seq != null && !(a <= 0f);
                RefusePast(f0, lod);
                if (blend) RefusePast(f1, lod);
                for (int i = 0; i < lod; i++)
                {
                    Verts80[i] = blend ? Lerp(Pos(m.Dwords64[f0 + i]), Pos(m.Dwords64[f1 + i]), a) : Pos(m.Dwords64[f0 + i]);
                    Normals8C[i] = blend ? Lerp(Nrm(m.Dwords144[f0 + i]), Nrm(m.Dwords144[f1 + i]), a) : Nrm(m.Dwords144[f0 + i]);
                }
            }
            if (flags == 1)
            {
                for (int i = 0; i < lodVerts; i++) Put(dst, i * stride, Verts80[i]);
                return;
            }
            for (int w = 0; w < m.ItemsC4.Length; w++)
            {
                int vi = m.ItemsC4[w].Word00;
                if (vi < lod) { Put(dst, w * stride, Verts80[vi]); Put(dst, w * stride + 3, Normals8C[vi]); }
            }
        }

        // A sequence whose frames reach past the mesh's packed frames (shipped: Firefly 'fastfly', frames 4..5 of 0..4): the
        // original's GetFrame reads the heap past the arrays there (undefined vertices); a read past them is refused
        // (CLAUDE.md §4; no shipped script or map names fastfly, proof in stage4_mesh.md, author 2026-12-09: keep refusing).
        // The judges skip GetFrame while such a sequence is set (PastFrames).
        public static bool PastFrames(UE2VertMesh m, FMeshAnimSeq s)
            => s != null && m.Int60 != 0 && (long)(s.Int10 + s.Int14) * m.Int60 > m.Dwords64.Length;
        void RefusePast(int first, int count)
        {
            if (count > 0 && (long)first + count > Mesh.Dwords64.Length)
                throw new InvalidOperationException($"HP3 UVertMeshInstance::GetFrame: {AnimSequence?.Value} reads vertex {first + count - 1} of the mesh's {Mesh.Dwords64.Length}: the original reads undefined memory past the frames");
        }

        static void Put(float[] d, int o, in UEVector v) { d[o] = v.x; d[o + 1] = v.y; d[o + 2] = v.z; }

        // vtable +0x128, rebuilt from the actor each call. S = diag(DrawScale * DrawScale3D (stored) * mesh scale +0x7c..+0x84
        // (stored)). +0x7c set: S * R(actor) * T(Location); else S * R(mesh +0x94) * R(actor) * T(Location + PrePivot), then
        // the mesh origin (+0x88), negated, through the 3x3 into row 3: x ((ox r0 + oz r8) + oy r4) + r12, y and z
        // ((ox r1 + oy r5) + oz r9) + r13 (each sum in the register, stored once). No z-offset or physics term (the skeletal
        // body's). FMatrix::operator* is Core's [HP3 0x10107e80], FRotationMatrix the thunk 0x1030924b.
        // Original: Engine.dll ?MeshToWorld@UVertMeshInstance@@UAE?AVFMatrix@@XZ [HP3 thunk 0x10309b29, body 0x10549690]
        // into (allocation only, NOT ORIGINAL): the array the result is written to; null: a new one
        public float[] MeshToWorldMatrix(in UE2PoseActor a, float[] into = null)
        {
            static float[] T() => HP1.UEScript.Render.UE2TickScratch.M16();   // the factors and partial products die here
            UE2VertMesh m = Mesh;
            float ds = a.DrawScale;
            float dz = (float)((double)ds * a.DrawScale3D.z), dy = (float)((double)ds * a.DrawScale3D.y), dx = (float)((double)ds * a.DrawScale3D.x);
            float[] s = UEHp3Matrix.Set(T(), (float)((double)dx * m.Float7C), 0, 0, 0, 0, (float)((double)dy * m.Float80), 0, 0, 0, 0, (float)((double)dz * m.Float84), 0, 0, 0, 0, 1);
            if (Int7C != 0)
                return UE2Math.MatMul(UE2Math.MatMul(s, UE2Math.RotationMatrix(a.Rotation, T()), T()), UE2Math.TranslationMatrix(a.Location.x, a.Location.y, a.Location.z, T()), into);
            float tx = (float)((double)a.Location.x + a.PrePivot.x), ty = (float)((double)a.Location.y + a.PrePivot.y), tz = (float)((double)a.PrePivot.z + a.Location.z);
            float[] r = UE2Math.MatMul(UE2Math.MatMul(UE2Math.MatMul(s, UE2Math.RotationMatrix(new UERotator(m.Int94, m.Int98, m.Int9C), T()), T()),
                UE2Math.RotationMatrix(a.Rotation, T()), T()), UE2Math.TranslationMatrix(tx, ty, tz, T()), into);
            double ox = -(double)m.Float88, oy = -(double)m.Float8C, oz = -(double)m.Float90;   // fchs on each load
            r[12] = (float)(((ox * r[0] + oz * r[8]) + oy * r[4]) + r[12]);
            r[13] = (float)(((ox * r[1] + oy * r[5]) + oz * r[9]) + r[13]);
            r[14] = (float)(((ox * r[2] + oy * r[6]) + oz * r[10]) + r[14]);
            return r;
        }
    }
}
