// HP3 (UE2) USkeletalMeshInstance::GetFrame: the bone pose of a skeletal mesh instance.
// Ported from the HP3 Engine.dll / Core.dll bodies named above each function (disassembly read). x87 as in
// UE2SkeletalMeshInstance.cs: control word 0x027F, every register value a double, every store to a float rounds once.
// fsin and _CIacos keep their own results (UEX87Transcendental), rounded where the body's next instruction rounds.
// NOT ported, the port throws when the state asks for them (see the stage notes (stage_anim.md), part 2):
// the bAnimByOwner path, TaskFlag 3 (root only), global-pose channels, bone scalers (+0x10c), the location part of
// +0x118 (SetBoneLocation), the direction controllers (+0x124), the root lock (+0x1ac), the per-bone flags +0x2d8, flex (compressed) tracks, the debug skeleton copy, the
// mesh's cached inverse reference pose (mesh +0x2d8: read by skinning only).
// Judge: tools/hp3/anim_judge.py (operation O: the real GetFrame under unicorn).
using System;
using System.Collections.Generic;
using HP1.UEScript;
using HP1.UEScript.Render;

namespace HP1.Core
{
    // The AActor members GetFrame reads (offsets are AActor's, HP3).
    public struct UE2PoseActor
    {
        public UEVector Location;        // +0x150
        public UERotator Rotation;       // +0x15c
        public float DrawScale;          // +0x268
        public UEVector DrawScale3D;     // +0x26c
        public UEVector PrePivot;        // +0x278
        public UEVector Vector2AC;       // +0x2ac
        public bool ZOffset;             // (+0x364 & 2) || ((+0x364 & 1) && (+0x2ec & 8))
        public float Float2E4;           // +0x2e4: with ZOffset the mesh sits Float2E4 + 5.0 lower and the mesh origin is not added
        public byte Physics;             // +0x41 (MeshToWorld: with ZOffset and Physics != 0 another 5.0 lower)
    }

    public sealed partial class UE2SkeletalMeshInstance
    {
        public FCoords[] BoneCoords = Array.Empty<FCoords>();     // +0xbc: bone 0 in mesh space, every other bone pivoted by its parent
        public FCoords MeshToWorld;                               // +0xc8
        public FAnimQuat[] Quats138 = Array.Empty<FAnimQuat>();   // +0x138: the local rotation of every bone
        public UEVector[] Vectors144 = Array.Empty<UEVector>();   // +0x144: the local position of every bone
        public long PoseTicks;                                    // +0x64: GTicks of the last GetFrame
        public float PoseFrame;                                   // +0x6c: channel 0's frame of the last GetFrame
        public int Int7C;                                         // +0x7c: nonzero = Location / Rotation / scale only
        public bool PoseValid;                                    // +0x16c
        public int Int1A0;                                        // +0x1a0: nonzero = every bone starts from the reference pose
        public int Int1AC;                                        // +0x1ac: root lock (not ported)
        public UEVector RootLocation1B0;                          // +0x1b0: GetFrame's root branch writes it
        public FCoords Coords1E0;                                 // +0x1e0: written only by LockRootMotion (not ported): zero
        public int Int78;                                         // +0x78 (ULodMeshInstance): only its copy operator writes it [HP3 0x1036d9b5]

        static uint Bits(float f) => BitConverter.SingleToUInt32Bits(f);

        // Original: Engine.dll ?GetMovement@UMeshAnimation@@UAEPAVMotionChunk@@VFName@@@Z [HP3 0x1034b880]
        static MotionChunk GetMovement(UE2MeshAnimation anim, UEName name)
        {
            int i = anim.IndexOf(name);
            return i >= 0 ? anim.Chunks3C[i] : null;
        }

        // The quaternion blend of the pose: a slerp below cos 0.55f [0x10670130], linear above, then a normalisation
        // (1 / appSqrt of the squared length; below 1e-5f [0x106799c8] the identity).
        // Original: Engine.dll not exported: FUN_104e2250 [HP3 0x104e2250] (called from GetFrame 0x104f6fcb.. through the
        // thunk 0x103058c1 and from the key lookup FUN_104e7af0)
        internal static FAnimQuat Slerp(in FAnimQuat q1, in FAnimQuat q2, float alpha)
        {
            double cd = (((double)q1.Z * q2.Z + (double)q1.Y * q2.Y) + (double)q2.W * q1.W) + (double)q1.X * q2.X;
            float c = (float)cd;
            double st = c < 0f ? -(double)c : cd;      // fchs of the reloaded float; the unrounded register otherwise
            float scale0; double scale1;
            if (st < 0.55f)
            {
                X87Ext one = X87Ext.From(1f);
                X87Ext om = UEX87Transcendental.CIacos(X87Ext.From(st), false);                      // appAcos [HP3 Core 0x10118ba0]
                float omf = om.ToFloat();
                float inv = X87Ext.Div53(one, UEX87Transcendental.Fsin(X87Ext.From(om.ToDouble()))).ToFloat();
                scale0 = X87Ext.Round53(UEX87Transcendental.Fsin(X87Ext.From((1.0 - alpha) * omf)) * X87Ext.From(inv)).ToFloat();
                scale1 = X87Ext.Round53(UEX87Transcendental.Fsin(X87Ext.From((double)omf * alpha)) * X87Ext.From(inv)).ToDouble();
            }
            else { scale0 = (float)(1.0 - alpha); scale1 = alpha; }
            if (c < 0f) scale1 = -scale1;
            FAnimQuat r;
            r.X = (float)((double)scale0 * q1.X + scale1 * q2.X);
            r.Y = (float)((double)scale0 * q1.Y + scale1 * q2.Y);
            r.Z = (float)((double)scale0 * q1.Z + scale1 * q2.Z);
            double w = scale1 * q2.W + (double)scale0 * q1.W;      // stored as a float, the register goes on
            r.W = (float)w;
            double len2 = (((double)r.X * r.X + (double)r.Y * r.Y) + (double)r.Z * r.Z) + w * w;
            if (!(len2 >= 9.99999975e-06f)) return new FAnimQuat { W = 1f };
            double k = 1.0 / Math.Sqrt(len2);
            r.X = (float)(k * r.X); r.Y = (float)(k * r.Y); r.Z = (float)(k * r.Z); r.W = (float)(k * r.W);
            return r;
        }

        // cur + w * (target - cur), the x difference stored as a float before the product, y and z kept in the register.
        // Original: Engine.dll ?GetFrame@USkeletalMeshInstance@@... [HP3 0x104f63d0] (inline: 0x104f738e and 0x104f774f)
        static UEVector LerpPos(in UEVector cur, in UEVector target, float w)
        {
            float dx = (float)((double)target.x - cur.x);
            float wz = (float)((double)w * ((double)target.z - cur.z));
            float wy = (float)((double)w * ((double)target.y - cur.y));
            float wx = (float)((double)w * dx);
            return new UEVector((float)((double)wx + cur.x), (float)((double)cur.y + wy), (float)((double)cur.z + wz));
        }

        // The key of one bone track at `time` (seconds on the track): the last key not after it and the next one (the
        // first key again past the last, the gap then measured to the chunk's track time +0xc), blended by Slerp and a
        // position lerp. Times are compared as unsigned bit patterns. Root-motion argument (the last one) 0 only.
        // Original: Engine.dll not exported: FUN_104e7af0 [HP3 0x104e7af0] (called from GetFrame 0x104f6f77 and 0x104f72fb
        // through the thunk 0x1030a08d)
        void KeyLookup(MotionChunk chunk, int trackIndex, float time, out FAnimQuat q, out UEVector p)
        {
            if (chunk.FlexTracks58 is { Length: > 0 }) throw new NotSupportedException("HP3 pose: flex (compressed) track, no shipped sequence has one");
            if (chunk.Tracks24.Length == 0) { Owner.Log("GetFrame: sequence without tracks"); q = default; p = default; return; }
            FAnalogTrack t = chunk.Tracks24[trackIndex];
            float[] times = t.Floats1C;
            int n = times.Length, last = n - 1, lo = 0;
            uint tb = Bits(time);
            if (n > 1)
            {
                if (n > 0x1e)
                {
                    if (tb < Bits(times[1])) lo = 0;
                    else if (Bits(times[last]) <= tb) lo = last;
                    else
                    {
                        int e = last >> 1, step = e;
                        for (int count = 1; ; count++)
                        {
                            if (step > 1) step >>= 1;
                            if (e >= last) { e = last; break; }
                            if (tb < Bits(times[e])) { e -= step; if (e < 0) e = 0; }
                            else
                            {
                                if (Bits(times[e + 1]) > tb) break;
                                e += step; if (e > last) e = last;
                            }
                            if (count >= 0x20) break;
                        }
                        lo = e;
                    }
                }
                else
                {
                    lo = last;
                    for (int i = 1; i < n; i++) if (tb < Bits(times[i])) { lo = i - 1; break; }
                }
            }
            int hi = lo + 1; bool wrap = false;
            if (hi >= n) { hi = 0; wrap = true; }
            float alpha = 0f;
            if (lo != hi)
            {
                double d;
                if (wrap) d = (double)chunk.Float0C - times[lo];
                else { d = (double)times[hi] - times[lo]; if (d < 0) d = -d; }
                alpha = d > 9.99999975e-05f ? (float)(((double)time - times[lo]) / d) : 1f;
            }
            if (lo == hi || alpha == 0f)
            {
                q = t.Quats04[lo];
                p = t.Vectors10.Length > 1 ? t.Vectors10[lo] : t.Vectors10[0];
                return;
            }
            q = Slerp(t.Quats04[lo], t.Quats04[hi], alpha);
            if (t.Vectors10.Length <= 1) { p = t.Vectors10[0]; return; }
            UEVector p1 = t.Vectors10[lo], p2 = t.Vectors10[hi];
            double dx = (double)p2.x - p1.x;
            float dy = (float)((double)p2.y - p1.y), dz = (float)((double)p2.z - p1.z);
            float az = (float)((double)dz * alpha);
            p = new UEVector((float)(dx * alpha + p1.x), (float)((double)dy * alpha + p1.y), (float)((double)az + p1.z));
        }

        // FCoords of a bone from its rotation and position (the doubled products xx..wx stored as floats, wy and wz in
        // the register).
        // Original: Engine.dll not exported: FUN_104c7460 [HP3 0x104c7460] (called from GetFrame 0x104f7aee through the
        // thunk 0x10301d52; FUN_104e2460 [HP3 0x104e2460] is the same body, used for the mesh's reference pose)
        internal static FCoords QuatCoords(in FAnimQuat q, in UEVector p)
        {
            double x2 = (double)q.X + q.X, y2 = (double)q.Y + q.Y, z2 = (double)q.Z + q.Z;
            float xx = (float)(x2 * q.X), xy = (float)(y2 * q.X), xz = (float)(z2 * q.X), yy = (float)(y2 * q.Y);
            float yz = (float)(z2 * q.Y), zz = (float)(z2 * q.Z), wx = (float)(x2 * q.W);
            double wy = y2 * q.W, wz = z2 * q.W;
            return new FCoords
            {
                Origin = p,
                X = new UEVector((float)(1.0 - ((double)zz + yy)), (float)(xy - wz), (float)(xz + wy)),
                Y = new UEVector((float)(wz + xy), (float)(1.0 - ((double)zz + xx)), (float)((double)yz - wx)),
                Z = new UEVector((float)(xz - wy), (float)((double)wx + yz), (float)(1.0 - ((double)yy + xx))),
            };
        }

        // Original: Core.dll ?ApplyPivot@FCoords@@QBE?AV1@ABV1@@Z [HP3 0x101332e0]
        internal static FCoords ApplyPivot(in FCoords c, in FCoords pivot)
        {
            UEVector o = UE2Math.TransformVectorBy(c.Origin, pivot);
            return new FCoords
            {
                Origin = new UEVector((float)((double)o.x + pivot.Origin.x), (float)((double)o.y + pivot.Origin.y), (float)((double)o.z + pivot.Origin.z)),
                X = UE2Math.TransformVectorBy(pivot.X, c),
                Y = UE2Math.TransformVectorBy(pivot.Y, c),
                Z = UE2Math.TransformVectorBy(pivot.Z, c),
            };
        }

        // Original: Core.dll ??XFCoords@@QAEAAV0@ABVFScale@@@Z [HP3 0x10107590] (sheer axis 0: *= UnitCoords first)
        // Original: Core.dll ??DFCoords@@QBE?AV0@ABVFScale@@@Z [HP3 0x10107690]   a copy, then *= Scale
        static FCoords DivScale(in FCoords a, in UEVector s)
        {
            FCoords c = UE2Math.Mul(a, UE2Math.Unit);
            static UEVector M(in UEVector v, in UEVector s) => new UEVector((float)((double)v.x * s.x), (float)((double)v.y * s.y), (float)((double)v.z * s.z));
            return new FCoords
            {
                Origin = new UEVector((float)((double)c.Origin.x / s.x), (float)((double)c.Origin.y / s.y), (float)((double)c.Origin.z / s.z)),
                X = M(c.X, s),
                Y = M(c.Y, s),
                Z = M(c.Z, s),
            };
        }

        // Original: Core.dll ??XFCoords@@QAEAAV0@ABVFVector@@@Z [HP3 0x10107140]   Origin -= V
        // Original: Core.dll ??DFCoords@@QBE?AV0@ABVFVector@@@Z [HP3 0x10107170]   a copy, then *= V
        static FCoords DivVector(FCoords c, in UEVector v)
        {
            c.Origin = new UEVector((float)((double)c.Origin.x - v.x), (float)((double)c.Origin.y - v.y), (float)((double)c.Origin.z - v.z));
            return c;
        }

        // The mesh-to-world frame (+0xc8), 0x104f6659..0x104f690f of GetFrame.
        // Original: Engine.dll ?GetFrame@USkeletalMeshInstance@@... [HP3 0x104f63d0] (inline)
        FCoords MeshToWorldOf(in UE2PoseActor a)
        {
            var scale = new UEVector(
                (float)((double)(float)((double)a.DrawScale * Mesh.Float7C) * a.DrawScale3D.x),
                (float)((double)(float)((double)a.DrawScale * Mesh.Float80) * a.DrawScale3D.y),
                (float)((double)(float)((double)a.DrawScale * Mesh.Float84) * a.DrawScale3D.z));
            if (Int7C != 0) return DivScale(UE2Math.Mul(DivVector(UE2Math.Unit, a.Location), a.Rotation), scale);
            float zoff = a.ZOffset ? (float)(-(double)a.Float2E4 - 5.0) : 0f;
            var loc = new UEVector(
                (float)((double)(float)((double)a.Location.x + a.PrePivot.x) + a.Vector2AC.x),
                (float)((double)(float)((double)a.Location.y + a.PrePivot.y) + a.Vector2AC.y),
                (float)((double)(float)(((double)a.Location.z + zoff) + a.PrePivot.z) + a.Vector2AC.z));
            FCoords c = UE2Math.Mul(UE2Math.Mul(DivVector(UE2Math.Unit, loc), a.Rotation), new UERotator(Mesh.Int94, Mesh.Int98, Mesh.Int9C));
            c = DivScale(c, scale);
            if (!a.ZOffset)
                c.Origin = new UEVector((float)((double)Mesh.Float88 + c.Origin.x), (float)((double)Mesh.Float8C + c.Origin.y), (float)((double)Mesh.Float90 + c.Origin.z));
            return c;
        }

        // GetFrame's scratch (bone states, channel mask, sampled entries), reused per call
        byte[] poseState = Array.Empty<byte>(); bool[] poseMask = Array.Empty<bool>();
        readonly List<(FAnimQuat Q, UEVector P, int Bone, int Channel)> poseEntries = new();

        // The pose for the actor at engine tick `ticks` (GTicks): MeshToWorld, Quats138 / Vectors144 (local) and BoneCoords.
        // A second call in the same tick with channel 0 on the same frame only rebuilds MeshToWorld (GIsEditor is 0).
        // rootOnly = TaskFlag 3 (the last argument == 3, 0x104f654d): the same-frame stamp (+0x64/+0x68/+0x6c) is not
        // written and, unless cached, the channels are not sampled (0x104f6c8f); the root branch 0x104f780f..0x104f791c
        // instead: C = the quaternion frame of Quats138[0] (FUN_104e2eb0 [HP3 0x104e2eb0] through the thunk 0x1030871f: the
        // products of QuatCoords, z+z stored as a float, which is exact) with Origin = Vectors144[0]; D = C * (+0x1e0)
        // (??DFCoords [Core 0x10106db0]); +0x278 = C, +0x2a8 = D, RootLocation (+0x1b0) = D.Origin, +0x1bc =
        // D.OrthoRotation(), +0x210 = 0. +0x1e0's only writer besides the copy is LockRootMotion [HP3 0x104e17e0] (not
        // reachable, see UEHp3Level.cs setPhysics), so it is the zeroed FCoords of the new object and D is a zero frame;
        // of the root writes only +0x1b0 and +0x210 have a reader in the port (GetRootLocation), the others are not kept.
        // Original: Engine.dll ?GetFrame@USkeletalMeshInstance@@UAEXPAVAActor@@PAVFLevelSceneNode@@PAVFVector@@HAAHK@Z [HP3 0x104f63d0]
        public void GetFrame(in UE2PoseActor a, long ticks, bool rootOnly = false)
        {
            if (Channels.Count <= 0) Channels.Add(new UE2AnimChannel());
            if (Owner.AnimByOwnerSkeletal) throw new NotSupportedException("HP3 pose: bAnimByOwner is not ported");
            float frame0 = Channels[0].AnimFrame;
            bool cached = PoseTicks == ticks && PoseFrame == frame0;
            if (!rootOnly) { PoseFrame = frame0; PoseTicks = ticks; }
            FSkelBone[] bones = Mesh.Bones1E0;
            int n = bones.Length;
            if (Quats138.Length == 0)
            {
                cached = false; Quats138 = new FAnimQuat[n]; Vectors144 = new UEVector[n];
                foreach (UE2AnimChannel ch in Channels) ch.TweenFrame68 = 0f;
            }
            if (BoneCoords.Length != n) { cached = false; BoneCoords = new FCoords[n]; }
            MeshToWorld = MeshToWorldOf(a);
            ActualizeAnimLinkups();
            if (cached) return;
            CurrentSkelAnim(0);
            if (rootOnly)
            {
                FCoords c = QuatCoords(Quats138[0], Vectors144[0]);
                RootLocation1B0 = UE2Math.Mul(c, Coords1E0).Origin;
                Int210 = 0;
                return;
            }
            if (Int1AC != 0) throw new NotSupportedException("HP3 pose: the root lock is not ported");

            // the call's scratch, kept on the instance and cleared here (as fresh arrays): no garbage per pose
            if (poseState.Length != n) { poseState = new byte[n]; poseMask = new bool[n]; }
            else { Array.Clear(poseState); Array.Clear(poseMask); }
            var state = poseState;         // 0 untouched, 1 set this call, 2 the previous pose kept
            var entries = poseEntries; entries.Clear();
            var mask = poseMask;
            for (int ci = 0; ci < Channels.Count; ci++)
            {
                UE2AnimChannel ch = Channels[ci];
                float alpha = ci == 0 ? 1f : ch.BlendAlpha;
                if (ch.MeshAnimIndex <= -1 || Linkups.Count == 0) continue;
                if (ch.MeshAnimIndex >= Linkups.Count) throw new InvalidOperationException("HP3 pose: channel anim index past the linkups (the original reads outside the array)");
                UE2AnimLinkup link = Linkups[ch.MeshAnimIndex];
                if (link.CachedLinks.Length == 0 || !(alpha > 0f)) continue;
                bool tween = ch.AnimFrame < 0f && PoseValid;
                MotionChunk chunk = link.Anim is null ? null : GetMovement(link.Anim, ch.AnimSequence);
                FMeshAnimSeq seq = link.Anim is null ? null : GetAnimSeq(link.Anim, ch.AnimSequence);
                float time = 0f;
                if (seq is not null)
                {
                    float f = ch.AnimFrame;
                    double clamp = !(f >= 0f) ? 0.0 : (1f > f ? f : 1.0);
                    time = (float)(clamp * chunk.Float0C);
                }
                if (chunk is null && !tween) continue;
                if (tween && seq is null)
                {
                    if (PoseValid) for (int b = 0; b < n; b++) state[b] = 2;
                    continue;
                }
                float ta = 0f;
                if (tween)
                {
                    ta = (float)(1.0 - (double)ch.AnimFrame / ch.TweenFrame68);
                    if (Same(ch.TweenSeq6C, ch.AnimSequence) && !(ta < 0f) && !(ta > 1f))
                    {
                        ch.TweenFrame68 = ch.AnimFrame;
                        ch.TweenAlpha60 = (float)((1.0 - ch.TweenAlpha60) * ta + ch.TweenAlpha60);
                    }
                    else
                    {
                        ch.TweenFrame68 = (float)(-1.0 / seq.Int14); ta = 0f;
                        ch.TweenSeq6C = ch.AnimSequence; ch.TweenAlpha60 = 0f;
                    }
                }
                for (int b = 0; b < n; b++)
                {
                    mask[b] = ch.StartBone == b || (b != 0 && mask[bones[b].Int34]);
                    if (!mask[b] || link.CachedLinks[b] < 0) continue;
                    if (ch.bGlobalPose != 0 && (!tween || (ch.StartBone == b && b != 0)))
                        throw new NotSupportedException("HP3 pose: a global-pose channel is not ported");
                    if (!tween)
                    {
                        KeyLookup(chunk, link.CachedLinks[b], time, out FAnimQuat q, out UEVector p);
                        entries.Add((q, p, b, ci));
                    }
                    else
                    {
                        KeyLookup(chunk, link.CachedLinks[b], 0f, out FAnimQuat kq, out UEVector kp);
                        entries.Add((Slerp(Quats138[b], kq, ta), LerpPos(Vectors144[b], kp, ta), b, ci));
                    }
                }
            }

            foreach ((FAnimQuat q, UEVector p, int b, int ci) in entries)
            {
                if (ci != 0)
                {
                    UE2AnimChannel ch = Channels[ci];
                    float w = ch.BlendAlpha;
                    bool refPose;
                    if (ch.BlendInRate > 0f && ch.AnimFrame < 0f) { w = 0f; refPose = state[b] == 0 || Int1A0 != 0; }
                    else
                    {
                        if (ch.BlendInRate > 0f && ch.AnimFrame < ch.BlendInRate) w = (float)((double)ch.AnimFrame / ch.BlendInRate * w);
                        refPose = w < 1f ? state[b] == 0 || Int1A0 != 0 : Int1A0 != 0;
                    }
                    if (refPose) { Quats138[b] = RefQuat(bones[b]); Vectors144[b] = RefPos(bones[b]); state[b] = 1; }
                    if (w == 0f) continue;
                    if (!(w >= 1f))
                    {
                        Quats138[b] = Slerp(Quats138[b], q, w);
                        Vectors144[b] = LerpPos(Vectors144[b], p, w);
                        continue;
                    }
                }
                Quats138[b] = q; Vectors144[b] = p; state[b] = 1;
            }

            for (int b = 0; b < n; b++)
            {
                if (state[b] == 0 || Int1A0 != 0) { Quats138[b] = RefQuat(bones[b]); Vectors144[b] = RefPos(bones[b]); }
                BoneCoords[b] = QuatCoords(Quats138[b], Vectors144[b]);
            }
            PoseValid = true;
            // 0x104f7c60..0x104f7e0f: the rotation controllers (+0x118), on the bone's local frame before the parent pivot.
            // A bone inside BoneCoords and Alpha > 0.0f [0x1065202c] (fcomp; test ah,0x41: not above or unordered skips):
            // the axes become (UnitCoords * (UnitCoords / (Rotation * Alpha))) * Transpose(bone), the origin kept. Space
            // (+0x20) is not read. The location part (+0x28 > 0: Origin += +0x28 * +0x14) needs SetBoneLocation, which
            // nothing in the port calls: every element here has +0x28 = 0 (SetBoneRotation's new element).
            foreach (UE2BoneRotator c in BoneRotators118)
            {
                if (c.Bone < 0 || c.Bone >= BoneCoords.Length || !(c.Alpha > 0f)) continue;
                UERotator r = c.Rotation;
                var scaled = new UERotator(UE2Math.Ftol((double)r.Pitch * c.Alpha), UE2Math.Ftol((double)r.Yaw * c.Alpha), UE2Math.Ftol((double)r.Roll * c.Alpha));
                FCoords m = UE2Math.Mul(UE2Math.Unit, UE2Math.Div(UE2Math.Unit, scaled));
                UEVector origin = BoneCoords[c.Bone].Origin;
                FCoords nc = UE2Math.Mul(m, Transpose(BoneCoords[c.Bone]));
                nc.Origin = origin;
                BoneCoords[c.Bone] = nc;
            }
            for (int b = 1; b < n; b++) BoneCoords[b] = ApplyPivot(BoneCoords[b], BoneCoords[bones[b].Int34]);
        }

        // An element of +0x118 (0x2c bytes): a rotation controller. +0x14 (a vector) and +0x28 belong to SetBoneLocation.
        public sealed class UE2BoneRotator
        {
            public int Bone;             // +0x00: MatchRefBone of the name when the element was added
            public UEName Name;          // +0x04: as the caller passed it (FName ==: the bone name or its alias)
            public UERotator Rotation;   // +0x08
            public int Space;            // +0x20: stored, GetFrame does not read it
            public float Alpha;          // +0x24
        }
        public readonly List<UE2BoneRotator> BoneRotators118 = new();

        // The first element whose name equals BoneName (FName ==) or a new one (Bone = MatchRefBone, +0x28 = 0) gets
        // Rotation, Space and Alpha; 1. No new element past 255 (count >= 0x100 refuses before the name test) and none for a
        // name MatchRefBone does not find: 0.
        // Original: Engine.dll ?SetBoneRotation@USkeletalMeshInstance@@QAEHVFName@@VFRotator@@HM@Z [HP3 thunk 0x10307a54, body 0x104e4960]
        public bool SetBoneRotation(UEName boneName, UERotator rotation, int space, float alpha)
        {
            if (BoneRotators118.Count >= 0x100) return false;
            int bone = MatchRefBone(boneName);
            if (bone < 0) return false;
            UE2BoneRotator c = BoneRotators118.Find(x => Same(x.Name, boneName));
            if (c is null) BoneRotators118.Add(c = new UE2BoneRotator { Bone = bone, Name = boneName });
            c.Space = space; c.Alpha = alpha; c.Rotation = rotation;
            return true;
        }

        // Original: Core.dll ?Transpose@FCoords@@QBE?AV1@XZ [HP3 0x101068c0]
        static FCoords Transpose(in FCoords c)
        {
            UEVector o = UE2Math.TransformVectorBy(c.Origin, c);
            return new FCoords
            {
                Origin = new UEVector(-o.x, -o.y, -o.z),
                X = new UEVector(c.X.x, c.Y.x, c.Z.x),
                Y = new UEVector(c.X.y, c.Y.y, c.Z.y),
                Z = new UEVector(c.X.z, c.Y.z, c.Z.z),
            };
        }

        // Original: Core.dll ?Matrix@FCoords@@QBE?AVFMatrix@@XZ [HP3 0x101336c0]
        // Rows 0..2 = (X.i, Y.i, Z.i, 0); row 3 = ((-O.z A.z + -O.y A.y) + -O.x A.x) for A = X, Y, Z (fchs on each O load), then 1.
        // into (allocation only, NOT ORIGINAL; here and in MeshToWorldMatrix): the array the result is written to; null: a new one
        public static float[] CoordsMatrix(FCoords c, float[] into = null)
        {
            double ox = -(double)c.Origin.x, oy = -(double)c.Origin.y, oz = -(double)c.Origin.z;
            float Dot(in UEVector a) => (float)((oz * a.z + oy * a.y) + ox * a.x);
            return UEHp3Matrix.Set(into, c.X.x, c.Y.x, c.Z.x, 0, c.X.y, c.Y.y, c.Z.y, 0, c.X.z, c.Y.z, c.Z.z, 0, Dot(c.X), Dot(c.Y), Dot(c.Z), 1);
        }

        // FMatrix::TransformFPlane, inline in GetBoneCoords (0x104e680b..0x104e6890): ((P0 M0j + P1 M1j) + P2 M2j) + P3 M3j,
        // every element stored once; the w component is not used by the caller.
        static UEVector TransformPlane(float p0, float p1, float p2, float p3, float[] m)
        {
            float E(int j) => (float)((((double)p0 * m[j] + (double)p1 * m[4 + j]) + (double)p2 * m[8 + j]) + (double)p3 * m[12 + j]);
            return new UEVector(E(0), E(1), E(2));
        }

        // vtable +0x128. Not the cached +0xc8: rebuilt from the actor each call. +0x7c set: S * R(actor) * T(Location); else
        // S * R(mesh +0x94) * R(actor) * T(Location + PrePivot + +0x2ac). S = DrawScale * DrawScale3D * mesh scale; z keeps
        // DrawScale * DrawScale3D.z in the register, x and y store it first. With +0x78 and +0x7c clear the mesh origin
        // (+0x88), negated, goes into row 3 through the 3x3 (z only without the z-offset case); the z-offset case with bones lowers
        // row 3 z by +0x2e4, and by 5.0 more [0x10667134] when the actor has a physics mode.
        // Original: Engine.dll ?MeshToWorld@USkeletalMeshInstance@@UAE?AVFMatrix@@XZ [HP3 thunk 0x10305272, body 0x104e80c0]
        public float[] MeshToWorldMatrix(in UE2PoseActor a, float[] into = null)
        {
            static float[] T() => HP1.UEScript.Render.UE2TickScratch.M16();   // the factors and partial products die here
            UE2SkeletalMesh m = Mesh;
            float ds = a.DrawScale;
            float sx = (float)((double)(float)((double)ds * a.DrawScale3D.x) * m.Float7C);
            float sy = (float)((double)(float)((double)ds * a.DrawScale3D.y) * m.Float80);
            float sz = (float)((double)ds * a.DrawScale3D.z * m.Float84);
            float[] scale = UEHp3Matrix.Set(T(), sx, 0, 0, 0, 0, sy, 0, 0, 0, 0, sz, 0, 0, 0, 0, 1);
            float[] r;
            if (Int7C != 0)
                r = UE2Math.MatMul(UE2Math.MatMul(scale, UE2Math.RotationMatrix(a.Rotation, T()), T()), UE2Math.TranslationMatrix(a.Location.x, a.Location.y, a.Location.z, T()), into);
            else
            {
                float tx = (float)((double)(float)((double)a.Location.x + a.PrePivot.x) + a.Vector2AC.x);
                float ty = (float)((double)(float)((double)a.Location.y + a.PrePivot.y) + a.Vector2AC.y);
                float tz = (float)((double)(float)((double)a.Location.z + a.PrePivot.z) + a.Vector2AC.z);
                r = UE2Math.MatMul(UE2Math.MatMul(UE2Math.MatMul(scale, UE2Math.RotationMatrix(new UERotator(m.Int94, m.Int98, m.Int9C), T()), T()),
                    UE2Math.RotationMatrix(a.Rotation, T()), T()), UE2Math.TranslationMatrix(tx, ty, tz, T()), into);
            }
            if (Int78 == 0 && Int7C == 0)
            {
                double ox = -(double)m.Float88, oy = -(double)m.Float8C, oz = -(double)m.Float90;   // fchs on each load
                r[12] = (float)(((ox * r[0] + oz * r[8]) + oy * r[4]) + r[12]);
                r[13] = (float)(((ox * r[1] + oz * r[9]) + oy * r[5]) + r[13]);
                if (!a.ZOffset) r[14] = (float)(((oz * r[10] + oy * r[6]) + ox * r[2]) + r[14]);
            }
            if (a.ZOffset && BoneCoords.Length != 0)
            {
                r[14] = (float)((double)r[14] - a.Float2E4);
                if (a.Physics != 0) r[14] = (float)((double)r[14] - 5.0);
            }
            return r;
        }

        // A stale pose (no bones yet, or the last GetFrame before this GTicks) is rebuilt first through the actor (GetFrame,
        // TaskFlag 2 = as 0). A bone past the pose -> GMath.UnitCoords. Else R = Matrix(bone) * MeshToWorld; the axes are R's
        // rows 0..2 (each through TransformFPlane) normalised; the origin is the bone origin through MeshToWorld (not R).
        // Original: Engine.dll ?GetBoneCoords@USkeletalMeshInstance@@QAE?AVFCoords@@K@Z [HP3 thunk 0x10304f0c, body 0x104e66c0]
        public FCoords GetBoneCoords(uint bone, long ticks)
        {
            if ((BoneCoords.Length == 0 || PoseTicks < ticks) && Owner is not null) GetFrame(Owner.PoseActor, ticks);
            if (BoneCoords.Length == 0 || bone >= (uint)BoneCoords.Length) return UE2Math.Unit;
            UE2PoseActor a = (Owner ?? throw new NullReferenceException("HP3 GetBoneCoords: no actor (the original reads through NULL)")).PoseActor;
            float[] m2w = MeshToWorldMatrix(a, HP1.UEScript.Render.UE2TickScratch.M16());   // read below only
            float[] r = UE2Math.MatMul(CoordsMatrix(BoneCoords[bone], HP1.UEScript.Render.UE2TickScratch.M16()), m2w, HP1.UEScript.Render.UE2TickScratch.M16());
            UEVector x = TransformPlane(1, 0, 0, 0, r); UE2Math.Normalize(ref x);
            UEVector y = TransformPlane(0, 1, 0, 0, r); UE2Math.Normalize(ref y);
            UEVector z = TransformPlane(0, 0, 1, 0, r); UE2Math.Normalize(ref z);
            UEVector o = BoneCoords[bone].Origin;
            return new FCoords { Origin = TransformPlane(o.x, o.y, o.z, 1, m2w), X = x, Y = y, Z = z };
        }

        // The same stale-pose rebuild as GetBoneCoords; no bones or a bone past the pose -> (0,0,0); else
        // (Transpose(bone) * MeshToWorld (+0xc8)).OrthoRotation(). The Space argument is not read.
        // Original: Engine.dll ?GetBoneRotation@USkeletalMeshInstance@@QAE?AVFRotator@@KH@Z [HP3 thunk 0x1030499e, body 0x104e6d50]
        public UERotator GetBoneRotation(uint bone, long ticks)
        {
            if ((BoneCoords.Length == 0 || PoseTicks < ticks) && Owner is not null) GetFrame(Owner.PoseActor, ticks);
            if (BoneCoords.Length == 0 || bone >= (uint)BoneCoords.Length) return default;
            FCoords o = UE2Math.Mul(Transpose(BoneCoords[bone]), MeshToWorld);
            return X87.OrthoRotation(o.X, o.Y, o.Z);
        }

        // The placement of an actor attached to a bone of this instance's actor (the math of SetAttachmentLocation; the
        // caller writes Location / Rotation). The bone: AttachmentBone found in TagAliases (+0x2f0, FUN_104e9770: the first
        // FName ==) names TagNames[i] (+0x2fc) with TagCoords[i] (+0x308) as the attachment frame; not an alias -> the bone of
        // that name with GMath.UnitCoords. The bone is searched in the RefSkeleton (+0x1e0, FName ==) and read from the pose
        // as it stands (+0xbc, no GetFrame here); a bone not found or past the pose (+0xc0): the log line, false.
        // P = Attach.ApplyPivot(Bone); P.Origin += RelativeLocation.TransformVectorBy(P) (fld; fadd; fstp per axis);
        // Location = (P * MeshToWorld (+0xc8)).Origin; P *= UnitCoords / RelativeRotation;
        // Rotation = (P.Transpose() * MeshToWorld).OrthoRotation().
        // Original: Engine.dll ?SetAttachmentLocation@USkeletalMesh@@QAEHPAVAActor@@0@Z [HP3 thunk 0x10308c65, body 0x104ea8e0]
        // Original: not exported: FUN_104e9770 [HP3 0x104e9770] (TArray<FName> find, called at 0x104ea932)
        public bool AttachmentPlacement(UEName bone, UEVector relativeLocation, UERotator relativeRotation, out UEVector location, out UERotator rotation)
        {
            location = default; rotation = default;
            int alias = -1;
            for (int i = 0; i < Mesh.Names2F0.Length; i++) if (Same(Mesh.Names2F0[i], bone)) { alias = i; break; }
            UEName name = alias == -1 ? bone : Mesh.Names2FC[alias];
            int b = -1;
            for (int i = 0; i < Mesh.Bones1E0.Length; i++) if (Same(name, Mesh.Bones1E0[i].Name00)) { b = i; break; }
            if (b < 0 || b >= BoneCoords.Length)
            {
                Owner?.Log($"Attachment not found for bone {bone?.Value ?? "None"}");
                return false;
            }
            FCoords attach = UE2Math.Unit;
            if (alias != -1) { var t = Mesh.Coords308[alias]; attach = new FCoords { Origin = t.V0, X = t.V1, Y = t.V2, Z = t.V3 }; }
            FCoords p = ApplyPivot(attach, BoneCoords[b]);
            UEVector rel = UE2Math.TransformVectorBy(relativeLocation, p);
            FCoords r = UE2Math.Div(UE2Math.Unit, relativeRotation);
            p.Origin = new UEVector((float)((double)rel.x + p.Origin.x), (float)((double)rel.y + p.Origin.y), (float)((double)rel.z + p.Origin.z));
            location = UE2Math.Mul(p, MeshToWorld).Origin;
            p = UE2Math.Mul(p, r);
            FCoords o = UE2Math.Mul(Transpose(p), MeshToWorld);
            rotation = X87.OrthoRotation(o.X, o.Y, o.Z);
            return true;
        }

        // The joints of the pose for UParticleEmitter's skeletal placement: no LOD model (mesh +0x1f4 == 0) -> `joints`
        // emptied, the log line, 0. Else GetFrame (vtable +0x124: the actor, no scene node, no vertices, TaskFlag 1, which
        // GetFrame does not test apart from 3) and n = min(bone count of the mesh +0x1e4, of the pose +0xc0); with more than
        // one, bone 0 is skipped (n - 1 joints from bone 1). Joint i is a pair: the bone's origin (+0xbc, 0x30 a bone), then
        // the direction to its parent's origin (each axis parent - bone, one rounding, then FVector::Normalize), (1,0,0) for
        // a bone that is its own parent (+0x34 of the 0x40-byte mesh bone). Returns the joint count.
        // Original: Engine.dll ?GetMeshJointsAndNormals@USkeletalMeshInstance@@QAEHPAVAActor@@PAV?$TArray@VFVector@@@@H@Z [HP3 thunk 0x10308a03, body 0x104ea620]
        public int GetMeshJointsAndNormals(List<UEVector> joints, long ticks)
        {
            joints.Clear();
            if (Mesh.LodModels1F0.Length == 0)
            {
                Owner?.Log("Error - no prepared LOD model data available to extract joint positions from.");
                return 0;
            }
            GetFrame(Owner.PoseActor, ticks);
            int n = Math.Min(Mesh.Bones1E0.Length, BoneCoords.Length), first = 0;
            if (n > 1) { n--; first = 1; }
            for (int i = 0; i < n; i++)
            {
                int bone = i + first, parent = Mesh.Bones1E0[bone].Int34;
                UEVector o = BoneCoords[bone].Origin;
                joints.Add(o);
                if (parent == bone) { joints.Add(new UEVector(1f, 0f, 0f)); continue; }
                UEVector p = BoneCoords[parent].Origin;
                var d = new UEVector((float)((double)p.x - o.x), (float)((double)p.y - o.y), (float)((double)p.z - o.z));
                UE2Math.Normalize(ref d);
                joints.Add(d);
            }
            return n;
        }

        // +0x210 set (an UpdateAnimation since the last root pose) and an actor: GetFrame(actor, no scene node, no vertices,
        // stride 0, &lod, TaskFlag 3) first; then +0x1b0.
        // Original: Engine.dll ?GetRootLocation@USkeletalMeshInstance@@QAE?AVFVector@@XZ [HP3 thunk 0x10306b22, body 0x104e1570]
        public UEVector GetRootLocation(long ticks)
        {
            if (Int210 != 0 && Owner is not null) GetFrame(Owner.PoseActor, ticks, rootOnly: true);
            return RootLocation1B0;
        }

        static FAnimQuat RefQuat(in FSkelBone b) => new FAnimQuat { X = b.Float08, Y = b.Float0C, Z = b.Float10, W = b.Float14 };
        static UEVector RefPos(in FSkelBone b) => new UEVector(b.Float18, b.Float1C, b.Float20);
    }
}
