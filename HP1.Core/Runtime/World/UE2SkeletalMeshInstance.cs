// HP3 (UE2) USkeletalMeshInstance: animation channels, their control functions and the per-tick advance.
// Ported from the HP3 Engine.dll bodies named above each function (disassembly read; the decompile loses the x87 order).
// x87: the live game runs these under control word 0x027F (53-bit, measured), so every register value is a double and
// every store to a float member rounds once; the C# below writes that as double arithmetic with explicit float casts.
// The pose (GetFrame) and the rotation controllers are UE2SkeletalPose.cs. NOT here yet (see
// the stage notes (stage_anim.md)): bone scalers, location and direction controllers, root motion, skinning.
// Judge: tools/hp3/anim_judge.py (the real bodies under unicorn over shipped meshes and animations).
using System;
using System.Collections.Generic;
using HP1.UEScript;
using HP1.UEScript.Render;

namespace HP1.Core
{
    // An element of USkeletalMeshInstance +0x100, 0x70 bytes. Members the bodies below do not touch are not declared.
    public sealed class UE2AnimChannel
    {
        public int MeshAnimIndex;        // +0x04: index into the instance's anim linkups (+0xb0)
        public UEName AnimSequence;      // +0x08 (null = NAME_None)
        public float AnimRate;           // +0x0c
        public float AnimFrame;          // +0x10
        public float AnimLast;           // +0x14
        public float TweenRate;          // +0x18
        public float OldAnimRate;        // +0x1c
        public float OrigRate;           // +0x20: sequence rate / frame count
        public int Int2C;                // +0x2c: only ever cleared by these bodies
        public int bAnimLoop;            // +0x30
        public int bAnimNotify;          // +0x34
        public int bBlendingToAlpha;     // +0x38: BlendToAlpha in progress
        public int bNotifyDisabled;      // +0x44: EnableChannelNotify(channel, 0) sets it
        public int bGlobalPose;          // +0x48
        public float BlendAlpha;         // +0x4c
        public float BlendInRate;        // +0x50
        public float BlendOutRate;       // +0x54
        public float BlendTime;          // +0x58: time left of BlendToAlpha
        public float BlendTarget;        // +0x5c
        public float TweenAlpha60;       // +0x60: GetFrame's tween-from-the-previous-pose state (UE2SkeletalPose.cs)
        public int StartBone;            // +0x64
        public float TweenFrame68;       // +0x68
        public UEName TweenSeq6C;        // +0x6c
    }

    // An element of USkeletalMeshInstance +0xb0, 0x18 bytes
    public sealed class UE2AnimLinkup
    {
        public UE2MeshAnimation Anim;    // +0
        public object Mesh;              // +4: the mesh CachedLinks was built for
        public int[] CachedLinks = Array.Empty<int>();   // +0xc: per mesh bone the animation's ref-bone index, or -1
    }

    // What the instance asks of its actor (AActor members and virtuals; the offsets are AActor's).
    public interface IUE2AnimOwner
    {
        bool AnimByOwnerSkeletal { get; }   // bAnimByOwner (+0x2c0 & 0x2000) && Owner (+0x48) && Owner.Mesh (+0xb8) IsA SkeletalMesh
        bool DrawTypeIsMesh { get; }        // DrawType (+0x42) == 2
        bool HasMesh { get; }               // Mesh (+0xb8) != null
        UEVector Velocity { get; }          // +0x168
        UE2PoseActor PoseActor { get; }     // the members GetFrame / MeshToWorld read, as they are now
        void AnimEnd(int channel);          // vtable +0xd0
        // UAnimNotify::Notify(instance, actor) (vtable +0x6c) of the sequence's notify `index` (its object is not null);
        // the instance is a UE2SkeletalMeshInstance or a UE2VertMeshInstance
        void Notify(object instance, FMeshAnimSeq seq, int index);
        void ReplicateAnim(int channel, UEName sequence, float rate, float frame, float tweenRate, float last, int loop);
        void Log(string text);
    }

    public sealed partial class UE2SkeletalMeshInstance : IUE2MeshInstance
    {
        public IUE2AnimOwner Owner;                                   // ULodMeshInstance::GetActor
        public UE2SkeletalMesh Mesh;                                  // +0x58 (ULodMeshInstance::GetMesh)
        public UE2MeshAnimation MeshDefaultAnim;                      // Mesh +0x220, resolved by the loader
        public object MeshDefaultAnimMesh;                            // Mesh +0x224, resolved by the loader
        public int Status;                                            // ULodMeshInstance::GetStatus / SetStatus
        public bool Deleted;                                          // vtable +0xc (1) was called: the instance deleted itself
        public readonly List<UE2AnimLinkup> Linkups = new();          // +0xb0
        public readonly List<UE2AnimChannel> Channels = new();        // +0x100
        public int LastNotifyChannel;                                 // +0x130
        public int LastAnimEndChannel;                                // +0x134
        public int Int210;                                            // +0x210: set to 1 by every UpdateAnimation
        public string Name = "SkeletalMeshInstance";

        static bool Same(UEName a, UEName b) => string.Equals(a?.Value ?? "None", b?.Value ?? "None", StringComparison.OrdinalIgnoreCase);
        static bool IsNone(UEName a) => Same(a, null);

        // Original: Engine.dll ?ValidateAnimChannel@USkeletalMeshInstance@@QAEHH@Z [HP3 0x104e3f00]
        public bool ValidateAnimChannel(int channel)
        {
            if (channel > 0x100 || channel < 0) return false;
            while (Channels.Count <= channel) Channels.Add(new UE2AnimChannel());
            return true;
        }

        // Original: not exported: FUN_104e5660 [HP3 0x104e5660] (first call of GetAnimNamed / FindAnimObjectForSequence /
        // CurrentSkelAnim / GetAnimCount: links the mesh's default animation when nothing is linked)
        void LinkDefaultAnim()
        {
            if (Linkups.Count == 0 && Mesh is not null && MeshDefaultAnim is not null) SetSkelAnim(MeshDefaultAnim, MeshDefaultAnimMesh);
        }

        // Original: Engine.dll ?SetSkelAnim@USkeletalMeshInstance@@QAEHPAVUMeshAnimation@@PAVUSkeletalMesh@@@Z [HP3 0x104e55c0]
        public bool SetSkelAnim(UE2MeshAnimation anim, object mesh)
        {
            if (anim is not null)
            {
                if (!Linkups.Exists(l => ReferenceEquals(l.Anim, anim))) Linkups.Add(new UE2AnimLinkup { Anim = anim, Mesh = mesh });
                ActualizeAnimLinkups();
            }
            return true;
        }

        // Original: Engine.dll ?ActualizeAnimLinkups@USkeletalMeshInstance@@UAEXXZ [HP3 0x104ea420]
        // Original: not exported: FUN_104ea0b0 [HP3 0x104ea0b0] (called only from ActualizeAnimLinkups: the bone table)
        public void ActualizeAnimLinkups()
        {
            foreach (UE2AnimLinkup l in Linkups)
            {
                if (l.Anim is null || ReferenceEquals(l.Mesh, Mesh)) continue;
                var links = new int[Mesh.Bones1E0.Length];
                int matched = 0;
                for (int b = 0; b < links.Length; b++)
                {
                    links[b] = -1;
                    for (int r = 0; r < l.Anim.RefBones30.Length; r++)
                        if (Same(Mesh.Bones1E0[b].Name00, l.Anim.RefBones30[r].Name00)) { links[b] = r; matched++; break; }
                }
                if (matched == 0) Owner?.Log("Warning: Unable to match any animation bone to the mesh skeleton");
                l.CachedLinks = links;
                l.Mesh = Mesh;
            }
        }

        // Original: Engine.dll ?SetMesh@USkeletalMeshInstance@@UAEXPAVUMesh@@@Z [HP3 0x104ea4c0]
        // (of the six pose arrays it empties, +0xbc +0x138 +0x144 +0x118 are ported; +0x10c +0x124 are the bone scalers and
        // direction controllers)
        public void SetMesh(UE2SkeletalMesh mesh, UE2MeshAnimation defaultAnim, object defaultAnimMesh)
        {
            Mesh = mesh; MeshDefaultAnim = defaultAnim; MeshDefaultAnimMesh = defaultAnimMesh;
            BoneCoords = Array.Empty<FCoords>(); Quats138 = Array.Empty<FAnimQuat>(); Vectors144 = Array.Empty<UEVector>();
            BoneRotators118.Clear();
            if (Mesh is not null) ActualizeAnimLinkups();
        }

        // Original: Engine.dll ?GetAnimNamed@USkeletalMeshInstance@@UAEPAXVFName@@@Z [HP3 0x104e5950]
        public FMeshAnimSeq GetAnimNamed(UEName name)
        {
            LinkDefaultAnim();
            foreach (UE2AnimLinkup l in Linkups)
                if (l.Anim is not null)
                    foreach (FMeshAnimSeq s in l.Anim.AnimSeqs48)
                        if (Same(name, s.Name00)) return s;
            return null;
        }

        // Original: Engine.dll ?GetAnimSeq@UMeshAnimation@@UAEPAUFMeshAnimSeq@@VFName@@@Z [HP3 0x1034b810]
        public static FMeshAnimSeq GetAnimSeq(UE2MeshAnimation anim, UEName name)
        {
            foreach (FMeshAnimSeq s in anim.AnimSeqs48) if (Same(name, s.Name00)) return s;
            return null;
        }

        // Original: Engine.dll ?FindAnimObjectForSequence@USkeletalMeshInstance@@UAEPAVUMeshAnimation@@VFName@@@Z [HP3 0x104e5b20]
        public UE2MeshAnimation FindAnimObjectForSequence(UEName name)
        {
            LinkDefaultAnim();
            foreach (UE2AnimLinkup l in Linkups)
                if (l.Anim is not null && GetAnimSeq(l.Anim, name) is not null) return l.Anim;
            return null;
        }

        // Original: not exported: FUN_104e4bf0 [HP3 0x104e4bf0] (called from PlayAnim and AnimForcePose with the linkup array)
        int LinkupIndex(UE2MeshAnimation anim) => Linkups.FindIndex(l => ReferenceEquals(l.Anim, anim));

        // Original: Engine.dll ?CurrentSkelAnim@USkeletalMeshInstance@@UAEPAVUMeshAnimation@@H@Z [HP3 0x104e57f0]
        public UE2MeshAnimation CurrentSkelAnim(int channel)
        {
            LinkDefaultAnim();
            if (channel < 0 || channel >= Channels.Count) return MeshDefaultAnim;
            int i = Channels[channel].MeshAnimIndex;
            return i < 0 || i >= Linkups.Count || Linkups[i].Anim is null ? MeshDefaultAnim : Linkups[i].Anim;
        }

        // Original: Engine.dll ?GetAnimCount@USkeletalMeshInstance@@UAEHXZ [HP3 0x104e5880]
        public int GetAnimCount()
        {
            LinkDefaultAnim();
            int n = 0;
            foreach (UE2AnimLinkup l in Linkups) if (l.Anim is not null) n += l.Anim.AnimSeqs48.Length;
            return n;
        }

        // Original: Engine.dll ?AnimGetFrameCount@USkeletalMeshInstance@@UAEMPAX@Z [HP3 0x104e13f0] (fild of the int at +0x14)
        static float FrameCount(FMeshAnimSeq s) => s is null ? 0f : s.Int14;
        // Original: Engine.dll ?AnimGetRate@USkeletalMeshInstance@@UAEMPAX@Z [HP3 0x104e1420]
        static float Rate(FMeshAnimSeq s) => s is null ? 0f : s.Float18;
        // Original: Engine.dll ?AnimGetNotifyCount@USkeletalMeshInstance@@UAEHPAX@Z [HP3 0x104e1450]
        static int NotifyCount(FMeshAnimSeq s) => s is null ? 0 : s.Notifys1C.Length;

        // Original: Engine.dll ?AnimIsInGroup@USkeletalMeshInstance@@UAEHPAXVFName@@@Z [HP3 0x104ea5e0]
        public static bool AnimIsInGroup(FMeshAnimSeq s, UEName group)
        {
            if (s is null) return false;
            foreach (UEName g in s.Names04) if (Same(g, group)) return true;
            return false;
        }

        // Original: Engine.dll ?MatchRefBone@USkeletalMeshInstance@@QAEHVFName@@@Z [HP3 0x104e3c90]
        public int MatchRefBone(UEName bone)
        {
            if (IsNone(bone)) return -1;
            for (int i = 0; i < Mesh.Names2F0.Length; i++)
                if (Same(bone, Mesh.Names2F0[i])) { bone = Mesh.Names2FC[i]; break; }
            for (int i = 0; i < Mesh.Bones1E0.Length; i++)
                if (Same(Mesh.Bones1E0[i].Name00, bone)) return i;
            return -1;
        }

        // Original: Engine.dll ?IsAnimating@USkeletalMeshInstance@@UAEHH@Z [HP3 0x104e3f80]
        public bool IsAnimating(int channel)
        {
            if (channel >= Channels.Count || channel < 0) return false;
            UE2AnimChannel c = Channels[channel];
            if (IsNone(c.AnimSequence)) return false;
            return (c.AnimFrame < 0f || float.IsNaN(c.AnimFrame) ? c.TweenRate : c.AnimRate) != 0f;   // test ah,1: below or unordered
        }

        // Original: Engine.dll ?IsAnimating@AActor@@QBEHH@Z [HP3 0x103da220] (the actor's mesh instance is this one:
        // UMesh::MeshGetInstance [HP3 0x10446200] returns the actor's existing instance when its actor and mesh match)
        bool ActorIsAnimating(int channel) => Owner.DrawTypeIsMesh && Owner.HasMesh && IsAnimating(channel);

        // Original: Engine.dll ?IsAnimTweening@USkeletalMeshInstance@@UAEHH@Z [HP3 0x104e40b0]
        public bool IsAnimTweening(int channel)
            => channel < Channels.Count && channel >= 0 && Channels[channel].AnimFrame < 0f && IsAnimating(channel);

        // Original: Engine.dll ?IsAnimLooping@USkeletalMeshInstance@@UAEHH@Z [HP3 0x104e41a0]
        public int IsAnimLooping(int channel) => channel < Channels.Count && channel >= 0 ? Channels[channel].bAnimLoop : 0;

        // Original: Engine.dll ?IsAnimPastLastFrame@USkeletalMeshInstance@@UAEHH@Z [HP3 0x104e41e0]
        public bool IsAnimPastLastFrame(int channel)
            => channel < Channels.Count && channel >= 0 && Channels[channel].AnimLast <= Channels[channel].AnimFrame;

        // Original: Engine.dll ?AnimStopLooping@USkeletalMeshInstance@@UAEHH@Z [HP3 0x104e4230]
        public bool AnimStopLooping(int channel)
        {
            if (channel >= Channels.Count || channel < 0) return false;
            Channels[channel].bAnimLoop = 0; Channels[channel].Int2C = 0;
            return true;
        }

        // Original: Engine.dll ?FreezeAnimAt@USkeletalMeshInstance@@UAEHMH@Z [HP3 0x104e4040]
        public bool FreezeAnimAt(float time, int channel)
        {
            if (channel < 0 || channel >= Channels.Count) return false;
            UE2AnimChannel c = Channels[channel];
            c.AnimFrame = time; c.AnimRate = 0f; c.TweenRate = 0f;
            return true;
        }

        // Original: Engine.dll ?SetAnimFrame@USkeletalMeshInstance@@UAEXHMH@Z [HP3 0x104e8ee0]
        public void SetAnimFrame(int channel, float frame, int unitTime)
        {
            if (channel < 0 || channel >= Channels.Count) return;
            UE2AnimChannel c = Channels[channel];
            if (unitTime == 0)
            {
                double n = FrameCount(GetAnimNamed(c.AnimSequence));
                if (n >= 1.0)
                {
                    double q = frame / (n - 1.0);
                    // 0/0 (frame 0 of a one-frame sequence): the x87 default NaN has the sign bit set
                    c.AnimFrame = frame == 0f && n == 1.0 ? BitConverter.UInt32BitsToSingle(0xffc00000) : (float)q;
                    return;
                }
            }
            c.AnimFrame = frame;
        }

        // Original: Engine.dll ?StopAnimating@USkeletalMeshInstance@@QAEHH@Z [HP3 0x104e9fc0]
        // (with the flag it also empties the controllers +0x118 and +0x124; +0x124 is not ported)
        public bool StopAnimating(bool clearAllButBase)
        {
            foreach (UE2AnimChannel c in Channels) { c.AnimRate = 0f; c.TweenRate = 0f; }
            if (clearAllButBase)
            {
                BoneRotators118.Clear();
                for (int i = 1; i < Channels.Count; i++) { Channels[i].BlendAlpha = 0f; Channels[i].AnimSequence = null; }
            }
            return true;
        }

        // Original: Engine.dll ?SetBlendParams@USkeletalMeshInstance@@QAEHHMMMVFName@@H@Z [HP3 0x104e56e0]
        public bool SetBlendParams(int channel, float blendAlpha, float inRate, float outRate, UEName bone, int globalPose)
        {
            if (!ValidateAnimChannel(channel)) return false;
            if (channel == 0) { Owner?.Log($"Warning: attempt to set blending parameters for the base channel of {Name}"); return false; }
            int b = MatchRefBone(bone);
            if (b < 0) b = 0;
            UE2AnimChannel c = Channels[channel];
            c.BlendAlpha = blendAlpha;
            c.BlendInRate = inRate <= 1f ? inRate : 1f;      // fcomp 1.0; test ah,0x41; jp: above 1.0 or unordered -> 1.0
            c.BlendOutRate = outRate <= 1f ? outRate : 1f;
            c.StartBone = b;
            c.bBlendingToAlpha = 0;
            c.bGlobalPose = globalPose != 0 ? 1 : 0;
            return true;
        }

        // Original: Engine.dll ?BlendToAlpha@USkeletalMeshInstance@@QAEXHMM@Z [HP3 0x104e93d0]
        // (the original also enters with a channel out of range when the time is negative, and then writes outside the
        // array: that case is refused here)
        public void BlendToAlpha(int channel, float target, float time)
        {
            if (channel < 0 || channel >= Channels.Count)
            {
                if (time < 0f) throw new NotSupportedException("HP3 BlendToAlpha: channel out of range with a negative time writes outside the channel array in the original");
                return;
            }
            UE2AnimChannel c = Channels[channel];
            c.BlendTarget = target; c.BlendTime = time; c.bBlendingToAlpha = 1;
        }

        // Original: Engine.dll ?SetBlendAlpha@USkeletalMeshInstance@@QAEXHM@Z [HP3 0x104e8e10]
        public void SetBlendAlpha(int channel, float alpha)
        {
            if (channel < 0 || channel >= Channels.Count) return;
            Channels[channel].BlendAlpha = alpha < 0f ? 0f : alpha < 1f ? alpha : 1f;
        }

        // Original: Engine.dll ?GetBlendAlpha@USkeletalMeshInstance@@QAEMH@Z [HP3 0x104e8ea0]
        public float GetBlendAlpha(int channel) => channel < 0 || channel >= Channels.Count ? 0f : Channels[channel].BlendAlpha;

        // Original: Engine.dll ?SetAnimRate@USkeletalMeshInstance@@QAEXHM@Z [HP3 0x104e8d90]
        public void SetAnimRate(int channel, float rate)
        {
            if (channel < 0 || channel >= Channels.Count) return;
            Channels[channel].AnimRate = (float)((double)rate * Channels[channel].OrigRate);
        }

        // Original: Engine.dll ?ForceAnimRate@USkeletalMeshInstance@@QAEXHM@Z [HP3 0x104e8dd0]
        public void ForceAnimRate(int channel, float rate)
        {
            if (channel >= 0 && channel < Channels.Count) Channels[channel].AnimRate = rate;
        }

        // Original: Engine.dll ?SetAnimSequence@USkeletalMeshInstance@@QAEXHVFName@@@Z [HP3 0x104e91c0]
        public void SetAnimSequence(int channel, UEName sequence)
        {
            if (channel < 0 || channel >= Channels.Count) return;
            UE2AnimChannel c = Channels[channel];
            c.AnimSequence = sequence;
            FMeshAnimSeq s = GetAnimNamed(sequence);
            c.OrigRate = s is null ? 0f : Rate(s) / FrameCount(s);   // fdivp of two float loads, one store
            c.bAnimNotify = NotifyCount(s) != 0 ? 1 : 0;
        }

        // Original: Engine.dll ?EnableChannelNotify@USkeletalMeshInstance@@QAEHHH@Z [HP3 0x104e7180]
        public bool EnableChannelNotify(int channel, int enable)
        {
            if (!ValidateAnimChannel(channel)) return false;
            Channels[channel].bNotifyDisabled = enable == 0 ? 1 : 0;
            return true;
        }

        // Original: Engine.dll ?CopyAnimation@USkeletalMeshInstance@@QAEXHH@Z [HP3 0x104e8c50]
        public void CopyAnimation(int from, int to)
        {
            if (from < 0 || from >= Channels.Count || to < 0 || !ValidateAnimChannel(to)) return;
            UE2AnimChannel s = Channels[from], d = Channels[to];
            d.AnimSequence = s.AnimSequence; d.MeshAnimIndex = s.MeshAnimIndex; d.AnimRate = s.AnimRate; d.OrigRate = s.OrigRate;
            d.AnimFrame = s.AnimFrame; d.BlendAlpha = s.BlendAlpha; d.AnimLast = s.AnimLast; d.bAnimNotify = s.bAnimNotify;
            d.Int2C = s.Int2C; d.bAnimLoop = s.bAnimLoop; d.TweenRate = s.TweenRate; d.OldAnimRate = s.OldAnimRate;
            d.bBlendingToAlpha = s.bBlendingToAlpha; d.BlendTarget = s.BlendTarget; d.BlendTime = s.BlendTime;
        }

        // Original: Engine.dll ?GetActiveAnimFrame@USkeletalMeshInstance@@UAEMH@Z [HP3 0x104e43b0]
        // Original: Engine.dll ?GetAnimFrame@USkeletalMeshInstance@@QAEMH@Z [HP3 0x104e9020] (the same value: st0, not stored)
        public double GetActiveAnimFrame(int channel)
            => channel < Channels.Count && channel >= 0 ? (double)FrameCount(GetAnimNamed(Channels[channel].AnimSequence)) * Channels[channel].AnimFrame : 0.0;

        // Original: Engine.dll ?GetActiveAnimSequence@USkeletalMeshInstance@@UAE?AVFName@@H@Z [HP3 0x104e4280] (out of range: None)
        public UEName GetActiveAnimSequence(int channel)
            => channel < Channels.Count && channel >= 0 ? Channels[channel].AnimSequence ?? new UEName("None") : new UEName("None");
        // Original: Engine.dll ?GetActiveAnimRate@USkeletalMeshInstance@@UAEMH@Z [HP3 0x104e4370] (out of range: 0)
        public float GetActiveAnimRate(int channel) => channel < Channels.Count && channel >= 0 ? Channels[channel].AnimRate : 0f;
        // Original: Engine.dll ?GetActiveAnimTime@USkeletalMeshInstance@@UAEMH@Z [HP3 0x104e44c0] (+0x10; out of range: 0)
        public float GetActiveAnimTime(int channel) => channel < Channels.Count && channel >= 0 ? Channels[channel].AnimFrame : 0f;
        // The named sequence's frame count (AnimGetFrameCount, vtable +0xc8); out of range or no such sequence: 0.
        // Original: Engine.dll ?GetActiveAnimNumFrames@USkeletalMeshInstance@@UAEMH@Z [HP3 0x104e4500]
        public float GetActiveAnimNumFrames(int channel)
            => channel < Channels.Count && channel >= 0 && GetAnimNamed(Channels[channel].AnimSequence) is { } s ? FrameCount(s) : 0f;

        // Out of range: FName(NAME_None) constructed into the return slot (0x104e934c: push 0; call FName::FName(EName)).
        // Original: Engine.dll ?GetAnimSequence@USkeletalMeshInstance@@QAE?AVFName@@H@Z [HP3 0x104e92f0]
        public UEName GetAnimSequence(int channel)
            => channel >= 0 && channel < Channels.Count ? Channels[channel].AnimSequence ?? new UEName("None") : new UEName("None");

        // A valid channel's sequence rate (AnimGetRate of GetAnimNamed); 30 when the channel is not valid or the rate is 0.
        // Original: Engine.dll ?GetAnimRateOnChannel@USkeletalMeshInstance@@QAEMH@Z [HP3 0x104ea560]
        public float GetAnimRateOnChannel(int channel)
        {
            if (!ValidateAnimChannel(channel)) return 30f;
            float r = Rate(GetAnimNamed(Channels[channel].AnimSequence));
            return r == 0f ? 30f : r;   // fcom 0; test ah,0x44; jp: NaN keeps the rate
        }

        // BlendAlpha (+0x4c) moves to Target by at most Rate: |Alpha - Target| <= Rate -> Target; else Target <= Alpha (or
        // unordered) -> Alpha - Rate, otherwise Alpha + Rate. A channel out of range: nothing.
        // Original: Engine.dll ?UpdateBlendAlpha@USkeletalMeshInstance@@QAEXHMM@Z [HP3 0x104e9130]
        public void UpdateBlendAlpha(int channel, float target, float rate)
        {
            if (channel < 0 || channel >= Channels.Count) return;
            UE2AnimChannel c = Channels[channel];
            double d = Math.Abs((double)c.BlendAlpha - target);
            if (d < rate || d == rate) c.BlendAlpha = target;   // test ah,0x41; jnp: exactly one of C0 / C3
            else if (!(target > c.BlendAlpha)) c.BlendAlpha = (float)((double)c.BlendAlpha - rate);
            else c.BlendAlpha = (float)((double)c.BlendAlpha + rate);
        }

        // Original: not exported: FUN_103dab80 [HP3 0x103dab80] (PlayAnim's two calls: fld a; fcomp b; C0 -> b, else a)
        static float MaxOrFirst(float a, float b) => a < b ? b : a;

        // Original: Engine.dll ?PlayAnim@USkeletalMeshInstance@@UAEHHVFName@@MMH@Z [HP3 0x104e4c30]
        public bool PlayAnim(int channel, UEName sequence, float rate, float tweenTime, int loop)
        {
            if (channel < 0 || !ValidateAnimChannel(channel)) { Owner?.Log($"Invalid active channel: {channel}"); return false; }
            FMeshAnimSeq seq = GetAnimNamed(sequence);
            if (seq is null) { Owner?.Log($"PlayAnim: Sequence '{sequence?.Value ?? "None"}' not found"); return false; }
            if (Owner is null) return false;
            UE2AnimChannel c = Channels[channel];
            UE2MeshAnimation anim = FindAnimObjectForSequence(sequence);
            if (anim is null) { Owner.Log($"No animation object found which contains '{sequence?.Value ?? "None"}'"); return false; }
            c.MeshAnimIndex = LinkupIndex(anim);
            float frames = FrameCount(seq), seqRate = Rate(seq);
            double inv;
            float invF;
            if (loop != 0)
            {
                if (frames <= 0f) return false;                        // 0x104e4fea
                if (Same(c.AnimSequence, sequence) && c.bAnimLoop != 0 && ActorIsAnimating(channel))
                {
                    c.Int2C = 0;
                    double o = (double)seqRate / frames;               // 0x104e5040: st0 kept for the next product
                    c.OrigRate = (float)o;
                    c.AnimRate = c.OldAnimRate = (float)(o * rate);
                    return true;
                }
            }
            else
            {
                if (!(rate > 0f))                                      // 0x104e4d3c: test ah,0x41
                {
                    if (rate < 0f || rate > 0f) return false;          // 0x104e52a5: not equal; unordered goes on as zero
                    if (frames <= 0f) return false;
                    inv = 1.0 / frames;
                    c.AnimSequence = sequence; c.AnimLast = 0f; c.bAnimNotify = 0; c.Int2C = 0; c.bAnimLoop = 0; c.AnimRate = 0f; c.OldAnimRate = 0f;
                    c.OrigRate = (float)(seqRate * inv);
                    if (tweenTime > 0f)
                    {
                        c.TweenRate = (float)(1.0 / ((double)frames * tweenTime));
                        c.AnimFrame = (float)(inv * -1.0);
                    }
                    else { c.TweenRate = 0f; c.AnimFrame = 0f; }
                    return true;
                }
                if (IsNone(c.AnimSequence)) tweenTime = 0f;
                if (frames <= 0f) return false;
            }
            c.AnimSequence = sequence;
            inv = 1.0 / frames; invF = (float)inv;                     // fst [ebp+8]: the float copy; st0 stays
            double orig = inv * seqRate;
            c.OrigRate = (float)orig;
            c.AnimRate = (float)(orig * rate);
            c.AnimLast = (float)(1.0 - invF);
            c.Int2C = 0; c.bAnimLoop = loop != 0 ? 1 : 0; c.bAnimNotify = NotifyCount(seq) != 0 ? 1 : 0;
            if (c.AnimLast == 0f)
            {
                c.bAnimNotify = 0; c.OldAnimRate = 0f; c.AnimRate = 0f;
                c.TweenRate = tweenTime > 0f ? (float)(1.0 / tweenTime) : 10f;
                c.AnimFrame = (float)(invF * -1.0);
                return true;
            }
            if (tweenTime > 0f)
            {
                c.OldAnimRate = c.AnimRate;
                c.TweenRate = (float)(1.0 / ((double)frames * tweenTime));
                c.AnimFrame = (float)(invF * -1.0);
                return true;
            }
            if (tweenTime != -1f)                                      // also unordered
            {
                c.OldAnimRate = c.AnimRate; c.TweenRate = 0f;
                c.AnimFrame = loop != 0 ? 0.0001f : 0.001f;            // 0x38d1b717 / 0x3a83126f
                return true;
            }
            c.AnimFrame = (float)(invF * -1.0);
            if (c.OldAnimRate > 0f) c.TweenRate = c.OldAnimRate;
            else if (!(c.OldAnimRate < 0f)) c.TweenRate = (float)(1.0 / ((double)frames * 0.025f));
            else
            {
                double size = HP1.UEScript.Render.UE2Math.Size(Owner.Velocity);    // FVector::Size, st0
                c.TweenRate = MaxOrFirst((float)(c.AnimRate * 0.5), (float)(size * c.OldAnimRate * -1.0));
            }
            c.OldAnimRate = c.AnimRate;
            return true;
        }

        // Original: Engine.dll ?AnimForcePose@USkeletalMeshInstance@@UAEHVFName@@MMH@Z [HP3 0x104e5bb0]
        public bool AnimForcePose(UEName sequence, float frame, float delta, int channel)
        {
            if (!ValidateAnimChannel(channel)) return false;
            UE2MeshAnimation anim = FindAnimObjectForSequence(sequence);
            if (anim is null) return false;
            FMeshAnimSeq seq = GetAnimSeq(anim, sequence);
            if (seq is not null)
            {
                float prev = (float)((double)frame - delta);
                for (int i = 0; i < NotifyCount(seq); i++)
                {
                    float t = seq.Notifys1C[i].Float00;
                    bool fire = false;
                    if (delta > 0f)
                    {
                        if (t <= frame && (t > prev || (t == 0f && prev == 0f))) fire = true;
                        else if ((double)prev + 1.0 < t) fire = true;
                    }
                    if (!fire && delta < 0f && !(t < frame) && (t < prev || (t == 0f && prev == 0f))) fire = true;
                    if (fire && seq.Notifys1C[i].Object08 != 0) Owner.Notify(this, seq, i);
                }
            }
            UE2AnimChannel c = Channels[channel];
            c.MeshAnimIndex = LinkupIndex(anim); c.AnimFrame = frame; c.AnimSequence = sequence;
            return true;
        }

        // Original: Engine.dll ?UpdateAnimation@USkeletalMeshInstance@@UAEHM@Z [HP3 0x104e5e50]
        public bool UpdateAnimation(float deltaSeconds)
        {
            if (Owner.AnimByOwnerSkeletal)
            {
                if ((Status & 2) != 0) Deleted = true;
                return true;
            }
            Status = 1;
            Int210 = 1;
            if ((Status & 2) == 0)
                for (int i = 0; i < Channels.Count; i++)
                {
                    UpdateChannel(i, deltaSeconds);
                    if (i == 0)
                    {
                        UE2AnimChannel c = Channels[0];
                        Owner.ReplicateAnim(0, c.AnimSequence, c.AnimRate, c.AnimFrame, c.TweenRate, c.AnimLast, c.bAnimLoop);
                    }
                }
            if ((Status & 2) == 0) Status = 0; else Deleted = true;
            return true;
        }

        void UpdateChannel(int index, float deltaSeconds)
        {
            UE2AnimChannel c = Channels[index];
            float seconds = deltaSeconds;
            int iterations = 0;
            if (c.bBlendingToAlpha != 0)
            {
                if (c.MeshAnimIndex <= -1) return;
                if (deltaSeconds > 0f)
                {
                    double t = (double)deltaSeconds / c.BlendTime;
                    if (1.0 <= t) t = 1.0;                             // fld 1.0; fcomp st(1); test ah,0x41; jp
                    c.BlendAlpha = (float)(((double)c.BlendTarget - c.BlendAlpha) * t + c.BlendAlpha);
                    double left = (double)c.BlendTime - deltaSeconds;
                    if (left < 0.0) left = 0.0;
                    c.BlendTime = (float)left;
                    if (left == 0.0) c.bBlendingToAlpha = 0;           // the register value, not the stored float
                }
            }
            while (true)
            {
                if (c.MeshAnimIndex <= -1) return;
                if (!ActorIsAnimating(index) || !(seconds > 0f) || ++iterations > 4) return;
                float old = c.AnimFrame;
                if (c.AnimFrame < 0f || float.IsNaN(c.AnimFrame))     // test ah,1: below or unordered
                {
                    // tweening [0x104e62b0]
                    double v = (double)seconds * c.TweenRate + c.AnimFrame;
                    c.AnimFrame = (float)v;
                    if (v < 0.0 || double.IsNaN(v)) return;                // fcom 0; test ah,1
                    c.AnimFrame = 0f;
                    seconds = (float)(((double)seconds * v) / (v - old));
                    if (c.AnimRate == 0f)
                    {
                        LastAnimEndChannel = index;
                        if (c.bNotifyDisabled == 0) Owner.AnimEnd(LastAnimEndChannel);
                    }
                    continue;
                }
                double step;
                if (c.AnimRate < 0f || float.IsNaN(c.AnimRate))       // test ah,1
                {
                    step = -(HP1.UEScript.Render.UE2Math.Size(Owner.Velocity) * c.AnimRate);
                    if (0.3f >= step) step = 0.3f;                     // fld 0.3f; fcomp st(1); C0 keeps the product
                    step *= seconds;
                }
                else step = (double)seconds * c.AnimRate;
                c.AnimFrame = (float)(step + c.AnimFrame);
                if (c.bAnimNotify != 0 && Owner.HasMesh && c.bNotifyDisabled == 0 && GetAnimNamed(c.AnimSequence) is FMeshAnimSeq seq)
                {
                    float best = 100000f;
                    int bestIndex = -1;
                    for (int n = 0; n < NotifyCount(seq); n++)
                    {
                        float t = seq.Notifys1C[n].Float00;
                        if (!(old < t) || c.AnimFrame < t || float.IsNaN(c.AnimFrame) || float.IsNaN(t)) continue;
                        double d = (double)t - old;
                        if (bestIndex != -1 && !(d < best)) continue;
                        best = (float)d; bestIndex = n;
                    }
                    if (bestIndex > -1)
                    {
                        float t = seq.Notifys1C[bestIndex].Float00;
                        seconds = (float)((((double)c.AnimFrame - t) * seconds) / ((double)c.AnimFrame - old));
                        c.AnimFrame = t;
                        if (seq.Notifys1C[bestIndex].Object08 != 0)
                        {
                            LastNotifyChannel = index;
                            Owner.Notify(this, seq, bestIndex);
                        }
                        continue;
                    }
                }
                if (c.AnimFrame < c.AnimLast) return;                  // test ah,0x5; jnp: only "below" leaves
                if (c.bAnimLoop != 0)
                {
                    if (c.AnimFrame < 1f) seconds = 0f;
                    else
                    {
                        seconds = (float)((((double)c.AnimFrame - 1.0) * seconds) / ((double)c.AnimFrame - old));
                        c.AnimFrame = 0f;
                    }
                    if (!(old < c.AnimLast)) continue;
                    LastAnimEndChannel = index;
                    if (c.bNotifyDisabled == 0) Owner.AnimEnd(LastAnimEndChannel);
                }
                else
                {
                    seconds = (float)((((double)c.AnimFrame - c.AnimLast) * seconds) / ((double)c.AnimFrame - old));
                    c.AnimFrame = c.AnimLast;
                    LastAnimEndChannel = index;
                    bool end = c.bNotifyDisabled == 0 && c.AnimRate > 0f;
                    c.AnimRate = 0f;
                    if (end) Owner.AnimEnd(LastAnimEndChannel);
                }
            }
        }
    }
}
