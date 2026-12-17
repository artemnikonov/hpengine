// HP3 animation natives on level actors: the actor's skeletal mesh instance (AActor +0xdc MeshInstance, made by
// UMesh::MeshGetInstance) over the actor's UEObject, the script animation natives, the actor-side animation virtuals the
// tick calls (UpdateAnimation, StartAnimPoll, CheckAnimFinished, NotifyAnimEnd) and the notifies. Source: HP3 Engine.dll
// disassembly with the matching decompile. The instance bodies
// themselves are UE2SkeletalMeshInstance / UE2SkeletalPose (judged by tools/hp3/anim_judge.py).
using System;
using System.IO;
using System.Runtime.CompilerServices;
using HP1.Core;
using HP1.UEScript.Render;
using UELib.Core;

namespace HP1.UEScript
{
    // A USkeletalMesh as the level's loader resolves it: the mesh and its DefaultAnimation (+0x220; +0x224 is None in
    // every shipped mesh, the loader refuses otherwise). One object per mesh export, shared by every actor using it.
    public sealed class UEHp3SkeletalMeshAsset
    {
        public UE2SkeletalMesh Mesh;
        public UE2MeshAnimation DefaultAnim;
        public object[] Materials;          // +0x70: references for UEHp3World.LoadedObject (null = None)
    }

    // UAnimNotify_Script as AActor::execAddNotify makes it: NotifyName (+0x3c). Script never reads the object.
    public sealed class UEHp3ScriptNotify { public UEName NotifyName; }

    public static class UEHp3AnimNatives
    {
        public static readonly string[] NativeNames =
        {
            "AttachToBone", "GetBoneCoords", "PlayAnim", "LoopAnim", "TweenAnim", "IsAnimating", "HasAnim", "GetAnimParams",
            "GetAnimSequence", "GetAnimTime", "GetAnimFrame", "GetAnimRate", "GetAnimNumFrames", "AnimIsInGroup", "StopAnimating",
            "LinkMesh", "GetAnimObjectByName", "AddNotify", "AddNotifyObj", "AnimBlendParams", "AnimBlendToAlpha", "LinkSkelAnim", "SetAnimTime", "SetAnimFrame", "FreezeAnimAt",
            "SetBoneRotation", "HasBone", "DetachFromBone", "GetBoneRotation", "SetAnimRate", "GetRootLocation",
        };

        // Mesh (+0xb8) IsA USkeletalMesh [PrivateStaticClass 0x1094beb8] and its object; null = None or another mesh class.
        // Set by the level's loader (the mesh lives in a package, not in the VM).
        public static Func<object, UEHp3SkeletalMeshAsset> SkeletalMeshOf = _ => null;
        // A MeshAnimation object by its reference (execDynamicLoadObject's): the loader's one object per export, the same one
        // a mesh's DefaultAnimation is. Set by the level's loader.
        public static Func<UEResourceRef, UE2MeshAnimation> MeshAnimationOf = r => throw new NotSupportedException($"HP3 MeshAnimation {r}: no loader");
        // Mesh IsA UVertMesh and its object; null = None or another mesh class. Set by the level's loader.
        public static Func<object, UE2VertMesh> VertMeshOf = _ => null;

        // A sequence notify's object reference (a package notify's, read by the anim's loader) to its object, loaded with its
        // properties (UEHp3World.LoadedObject); and the level's count of a stage seam. Set by the level's loader.
        public static Func<object, UEObject> NotifyObjectOf = r => throw new NotSupportedException($"HP3 notify object {r}: no loader");
        public static Action<string> LevelSeam = s => throw new NotSupportedException($"HP3 {s}: no level");
        // UAnimNotify_Sound::Notify's XLevel->Engine->Audio->PlaySound (UEHp3Audio.AnimNotifySound; no Audio: nothing)
        public static Action<UEObject, UEObject> NotifySound = (n, a) => throw new NotSupportedException("HP3 UAnimNotify_Sound::Notify: no level");

        // GTicks: Core's engine frame counter [HP3 Core ?GTicks@@3_JA 0x10197900], 1 in the DLL's data. Its only writer in the
        // readable binaries is the end of UGameEngine::Tick (EndEngineTick); the boot (LoadMap inside UGameEngine::Init) runs
        // inside the first value. Readers: USkeletalMeshInstance::GetFrame's same-frame cache (+0x64/+0x68) and
        // GetBoneCoords' stale-pose test.
        public static long GTicks = 1;

        // GTicks++ after the level ticks and the client's tick (Client vtable +0x84) [HP3 0x10423c0f..0x10423c22].
        // Original: Engine.dll ?Tick@UGameEngine@@UAEXM@Z [HP3 thunk 0x1030336e, body 0x10423000] (its last statement)
        public static void EndEngineTick() => GTicks++;

        // AActor +0xdc (var transient MeshInstance MeshInstance): the one place the actor's instance lives. Script never
        // reads it in shipped HP3; keyed by the actor object so it dies with it.
        static readonly ConditionalWeakTable<UEObject, IUE2MeshInstance> MeshInstance = new();

        // UMesh +0x58: the mesh's shared instance (a pending-kill actor's), made on first use; keyed by the mesh object.
        static readonly ConditionalWeakTable<object, IUE2MeshInstance> SharedInstance = new();
        // The actor's instance as it stands (none made): the journal's "#M" lines (runtime_poc HeadlessHp3Level.AnimState).
        public static UE2SkeletalMeshInstance ExistingSkeletalInstance(UEObject a) => MeshInstance.TryGetValue(a, out var i) ? i as UE2SkeletalMeshInstance : null;

        // The mesh's instance for the actor. UMesh::MeshGetInstance is what USkeletalMesh's vtable +0x94 holds. A pending-kill
        // actor (+0x70 & 0x1000, bDeleteMe) gets the mesh's shared instance (+0x58): when there is one it is returned as it is
        // (its actor unchanged), else one is made as below and stored there, SetMesh, then SetActor(this pending-kill
        // actor) [HP3 0x1044621e..0x10446234, 0x1044628b..0x104462ee]. An instance of the actor whose
        // GetMesh is this mesh is returned; otherwise the old one is released (vtable +0xc or +0xa0(2), by its status bit)
        // and a new one of the mesh's instance class (USkeletalMeshInstance) is made: SetMesh (+0x9c), then SetActor (+0x94).
        // Original: Engine.dll ?MeshGetInstance@UMesh@@UAEPAVUMeshInstance@@PBVAActor@@@Z [HP3 thunk 0x10302897, body 0x10446200]
        public static UE2SkeletalMeshInstance MeshGetInstance(UEObject a, UEHp3SkeletalMeshAsset m, UEInterpreter interp)
        {
            if (a.Destroyed && SharedInstance.TryGetValue(m.Mesh, out var shared)) return (UE2SkeletalMeshInstance)shared;
            if (!a.Destroyed && MeshInstance.TryGetValue(a, out var old) && old is UE2SkeletalMeshInstance s && ReferenceEquals(s.Mesh, m.Mesh)) return s;
            var inst = new UE2SkeletalMeshInstance();
            inst.SetMesh(m.Mesh, m.DefaultAnim, null);
            inst.Owner = new Owner(a, interp);
            if (a.Destroyed) SharedInstance.AddOrUpdate(m.Mesh, inst);
            else MeshInstance.AddOrUpdate(a, inst);
            return inst;
        }

        // The same body for a UVertMesh (its vtable +0x94 is UMesh::MeshGetInstance too): the instance class is
        // UVertMeshInstance (UVertMesh::MeshGetInstanceClass [HP3 0x1033b450]); its constructor [HP3 0x10374700] leaves the
        // channel zeroed; SetMesh / SetActor are ULodMeshInstance's (+0x58, +0x5c).
        // Original: Engine.dll ?MeshGetInstance@UMesh@@UAEPAVUMeshInstance@@PBVAActor@@@Z [HP3 thunk 0x10302897, body 0x10446200]
        public static UE2VertMeshInstance MeshGetInstance(UEObject a, UE2VertMesh m, UEInterpreter interp)
        {
            if (a.Destroyed && SharedInstance.TryGetValue(m, out var shared)) return (UE2VertMeshInstance)shared;
            if (!a.Destroyed && MeshInstance.TryGetValue(a, out var old) && old is UE2VertMeshInstance v && ReferenceEquals(v.Mesh, m)) return v;
            var inst = new UE2VertMeshInstance { Mesh = m, Owner = new Owner(a, interp) };
            if (a.Destroyed) SharedInstance.AddOrUpdate(m, inst);
            else MeshInstance.AddOrUpdate(a, inst);
            return inst;
        }

        // IUE2EmitterWorld.SkeletalJoints for the level (the test UParticleEmitter::UpdateParticles makes before the call
        // [HP3 0x10466456..0x104664d9]): bDeleteMe clear, GetFlags() != 0, Mesh IsA USkeletalMesh, Mesh->MeshGetInstance.
        // GetFlags() of a live level actor is never 0 (UE2Actor.HasObjectFlags), so that test holds here.
        public static int EmitterSkeletalJoints(object actor, System.Collections.Generic.List<UEVector> joints, UEInterpreter interp)
        {
            if (actor is not UEObject a || UEInterpreter.ToBool(a.GetProp("bDeleteMe")) || Skeletal(a) is not { } m) return 0;
            return MeshGetInstance(a, m, interp).GetMeshJointsAndNormals(joints, GTicks);
        }

        static UEHp3SkeletalMeshAsset Skeletal(UEObject a) => a is null ? null : SkeletalMeshOf(a.GetProp("Mesh"));
        static UEName Name(object v) => v as UEName ?? (v is null ? null : new UEName(v.ToString()));
        static bool NameIsNone(UEName n) => n is null || string.Equals(n.Value, "None", StringComparison.OrdinalIgnoreCase);
        static object Arg(object[] a, int i) => i < a.Length ? a[i] : null;
        static int IntOr(object v, int d) => v is null ? d : UEInterpreter.ToInt(v);
        static float FloatOr(object v, float d) => v is null ? d : UEValue.AsFloat(v);
        static UEObject Self(UEFrame f) => f.Context ?? f.Object;

        // Mesh (+0xb8) set: Mesh->MeshGetInstance(this) then the instance (+0xdc). The instance of a mesh that is neither a
        // USkeletalMesh nor a UVertMesh is not ported: the call is the unported-native stop, named `body`.
        static IUE2MeshInstance Instance(UEObject a, UEInterpreter interp, string body)
        {
            if (a?.GetProp(PK.Mesh) is null) return null;
            if (Skeletal(a) is { } m) return MeshGetInstance(a, m, interp);
            if (VertMeshOf(a.GetProp(PK.Mesh)) is { } vm) return MeshGetInstance(a, vm, interp);
            interp.Natives.OnUnknownNative(0, body + " (instance of a mesh that is neither a SkeletalMesh nor a VertMesh)", a.Class?.Name);
            return null;
        }

        // Mesh->MeshGetInstance(a) cast to USkeletalMeshInstance (FUN_103bdea0: IsA, else NULL); the caller tested the Mesh.
        public static UE2SkeletalMeshInstance SkeletalInstanceOf(UEObject a, UEInterpreter interp, string body) => Instance(a, interp, body) as UE2SkeletalMeshInstance;

        // AActor vtable +0x16c. No Mesh: the "no mesh" log line (0x1074d04c) unless bHidden (+0x70 & 0x200); nothing else.
        // Original: Engine.dll ?PlayAnim@AActor@@UAEXHVFName@@MMH@Z [HP3 0x104cfc20]
        public static void PlayAnim(UEObject a, int channel, UEName sequence, float rate, float tweenTime, int loop, UEInterpreter interp)
            => Instance(a, interp, "AActor::PlayAnim")?.PlayAnim(channel, sequence, rate, tweenTime, loop);

        // DrawType (+0x42) == DT_Mesh and a Mesh: the instance's IsAnimating(channel); otherwise 0.
        // Original: Engine.dll ?IsAnimating@AActor@@QBEHH@Z [HP3 0x103da220]
        public static bool IsAnimating(UEObject a, int channel, UEInterpreter interp)
            => UEInterpreter.ToInt(a.GetProp(PK.DrawType)) == 2 && Instance(a, interp, "AActor::IsAnimating") is { } i && i.IsAnimating(channel);

        // AActor vtable +0xd4: a Mesh -> the instance's UpdateAnimation(DeltaSeconds) (vtable +0xa8, tail call): a
        // USkeletalMeshInstance's or a UVertMeshInstance's.
        // Original: Engine.dll ?UpdateAnimation@AActor@@UAEXM@Z [HP3 0x103da270]
        public static void UpdateAnimation(UEObject a, float deltaSeconds, UEInterpreter interp)
            => Instance(a, interp, "AActor::UpdateAnimation")?.UpdateAnimation(deltaSeconds);

        // AActor vtable +0xd8, from execFinishAnim. `anim` is the actor whose mesh animates: the actor itself (AActor's), the
        // Controller's Pawn (+0x3f8, AController's); channel = ftol(LatentFloat) of the actor the latent action runs on.
        // A looping channel stops looping (+0xf0, +0xf8); while the channel animates and is not past its last frame the
        // latent action becomes 0x181 (execPollFinishAnim): returns true then. No Mesh (or no Pawn): nothing.
        // Original: Engine.dll ?StartAnimPoll@AActor@@UAEXXZ [HP3 0x104cf6e0]
        // Original: Engine.dll ?StartAnimPoll@AController@@UAEXXZ [HP3 0x104cf7c0]
        public static bool StartAnimPoll(UEObject anim, int channel, UEInterpreter interp)
        {
            if (Instance(anim, interp, "AActor::StartAnimPoll") is not { } i) return false;
            if (i.IsAnimLooping(channel) != 0) i.AnimStopLooping(channel);
            return IsAnimating(anim, channel, interp) && !i.IsAnimPastLastFrame(channel);
        }

        // AActor vtable +0xdc: no Mesh -> 1; animating and not past the last frame -> 0; otherwise 1.
        // Original: Engine.dll ?CheckAnimFinished@AActor@@UAEHH@Z [HP3 0x104cf8d0]
        // Original: Engine.dll ?CheckAnimFinished@AController@@UAEHH@Z [HP3 0x104cf950] (the Pawn's; no Pawn -> 1)
        public static bool CheckAnimFinished(UEObject anim, int channel, UEInterpreter interp)
        {
            if (Instance(anim, interp, "AActor::CheckAnimFinished") is not { } i) return true;
            return !(IsAnimating(anim, channel, interp) && !i.IsAnimPastLastFrame(channel));
        }

        static bool B(UEObject a, string n) => UEInterpreter.ToBool(a.GetProp(n));
        static float Fl(UEObject a, string n) => UEValue.AsFloat(a.GetProp(n));
        static UEVector V(UEObject a, string n) => UEInterpreter.AsVector3(a.GetProp(n));
        static UEName N(UEObject a, string n) => Name(a.GetProp(n));
        static UEName MovementAnim(UEObject a, int i) => Name((a.GetProp("MovementAnims") as System.Collections.Generic.IList<object>)?[i]);
        static float F(double v) => (float)v;
        // ProcessEvent(FindFunctionChecked(Name), Parms) on the pawn (the event wrappers do the same).
        public static Action<string, object[]> PawnEvents(UEInterpreter interp, UEObject p) => (n, args) => UELifecycle.CallEventResult(interp, p, n, args);

        // Original: Engine.dll ?GetMaxSpeed@APawn@@QAEMXZ [HP3 thunk 0x1030bc30, body 0x10470b30]
        // PHYS_Flying (4) -> AirSpeed (+0x478), PHYS_Swimming (3) -> WaterSpeed (+0x474), else GroundSpeed (+0x470).
        static float GetMaxSpeed(UEObject p)
        {
            int phys = UEInterpreter.ToInt(p.GetProp("Physics"));
            return phys == 4 ? Fl(p, "AirSpeed") : phys == 3 ? Fl(p, "WaterSpeed") : Fl(p, "GroundSpeed");
        }

        // The pawn's MeshInstance when it is a USkeletalMeshInstance, else null. Channels [Start, End): any BlendAlpha above
        // 0 moves toward 0 by Rate (UpdateBlendAlpha); when none was above 0, every channel gets rate 0 and frame 0.
        // Original: Engine.dll ?ZeroMovementAlpha@APawn@@QAEXHHM@Z [HP3 0x10478340]
        static void ZeroMovementAlpha(UE2SkeletalMeshInstance inst, int start, int end, float rate)
        {
            if (inst is null) return;
            bool allZero = true;
            for (int i = start; i < end; i++)
                if (inst.GetBlendAlpha(i) > 0f) { inst.UpdateBlendAlpha(i, 0f, rate); allZero = false; }
            if (!allZero) return;
            for (int i = start; i < end; i++) { inst.SetAnimRate(i, 0f); inst.SetAnimFrame(i, 0f, 0); }
        }

        // APawn vtable: the pawn's movement animation (channels 2..11), from APawn::TickSpecial with bPhysicsAnimUpdate. A
        // dedicated server (Level.NetMode 1) or an instance that is not a USkeletalMeshInstance: nothing. Raises
        // ChangeAnimation, PlayLandingAnimation(Velocity.Z), PlayJump, PlayFalling, PlayDying (event name globals
        // 0x107e65fc..0x107e6608, initialised from 0x10736418.. at 0x10408845).
        // Original: Engine.dll ?UpdateMovementAnimation@APawn@@UAEXM@Z [HP3 0x10478470]
        public static void UpdateMovementAnimation(UEObject p, float deltaSeconds, UEInterpreter interp, Action<string, object[]> raise)
        {
            if ((p.GetProp(PK.Level) as UEObject) is { } li && UEInterpreter.ToInt(li.GetProp(PK.NetMode)) == 1) return;
            // Mesh->MeshGetInstance(this), then IsA USkeletalMeshInstance [0x104784cd]: a UVertMeshInstance returns here
            if (Instance(p, interp, "APawn::UpdateMovementAnimation") is not UE2SkeletalMeshInstance inst) return;
            if (!B(p, "bInitializeAnimation"))
            {
                p.Props["bInitializeAnimation"] = true;
                PlayAnim(p, 2, N(p, "TurnRightAnim"), 1f, 0.1f, 1, interp);
                PlayAnim(p, 3, N(p, "TurnLeftAnim"), 1f, 0.1f, 1, interp);
                for (int i = 4; i < 8; i++) PlayAnim(p, i, MovementAnim(p, i - 4), 1f, 0.1f, 1, interp);
                for (int i = 2; i < 12; i++) { inst.EnableChannelNotify(i, 0); inst.SetBlendAlpha(i, 0f); }
                inst.EnableChannelNotify(4, 1);
            }
            float blendRate = F((double)deltaSeconds / Fl(p, "BlendChangeTime"));
            if (B(p, "bTearOff"))
            {
                if (!B(p, "bPlayedDeath")) raise("PlayDying", new object[] { p.GetProp(PK.HitDamageType), V(p, "TakeHitLocation") });
                ZeroMovementAlpha(inst, 2, 12, blendRate);
                return;
            }
            if (B(p, "bIsCrouched") != B(p, "bWasCrouched") || B(p, "bIsWalking") != B(p, "bWasWalking"))
            {
                raise("ChangeAnimation", Array.Empty<object>());
                p.Props["bWasCrouched"] = B(p, "bIsCrouched");
                p.Props["bWasWalking"] = B(p, "bIsWalking");
            }
            int phys = UEInterpreter.ToInt(p.GetProp(PK.Physics)), old = UEInterpreter.ToInt(p.GetProp(PK.OldPhysics));
            if ((old == 2) != (phys == 2))
            {
                if (phys == 1) raise("PlayLandingAnimation", new object[] { V(p, "Velocity").z });
                else if (B(p, "bWasOnGround") && V(p, "Velocity").z > 0f) raise("PlayJump", Array.Empty<object>());
                else raise("PlayFalling", Array.Empty<object>());
            }
            phys = UEInterpreter.ToInt(p.GetProp(PK.Physics)); old = UEInterpreter.ToInt(p.GetProp(PK.OldPhysics));   // re-read (0x104786e7)
            if (phys != old && phys != 2) raise("ChangeAnimation", Array.Empty<object>());
            phys = UEInterpreter.ToInt(p.GetProp(PK.Physics));   // re-read (0x1047870e)
            p.Props["OldPhysics"] = (byte)phys;
            p.Props["bWasOnGround"] = phys == 1;
            if (phys == 2 || Fl(p, "MovementBlendStartTime") > Fl((UEObject)p.GetProp(PK.Level), "TimeSeconds"))
            { ZeroMovementAlpha(inst, 2, 12, blendRate); return; }

            UEVector acc = V(p, "Acceleration"), cacc = V(p, "ConstantAcceleration");
            var accel = new UEVector(F((double)acc.x + cacc.x), F((double)acc.y + cacc.y), F((double)acc.z + cacc.z));
            UEVector vel = V(p, "Velocity");
            bool moving = !(accel.x == 0f && accel.y == 0f && accel.z == 0f)
                          && (UEInterpreter.ToInt(p.GetProp(PK.Physics)) == 11 || !((double)vel.x * vel.x + (double)vel.y * vel.y < 25.0));   // SizeSquared2D in st0
            if (moving) MoveBlend(p, inst, phys, accel, blendRate);
            else Turn(p, inst, deltaSeconds, blendRate, phys, raise);
        }

        // The moving half of UpdateMovementAnimation [HP3 0x104787bf..0x10478b6f].
        static void MoveBlend(UEObject p, UE2SkeletalMeshInstance inst, int phys, UEVector accel, float blendRate)
        {
            ZeroMovementAlpha(inst, 2, 4, blendRate);
            UEVector dir = UEHp3MoveActor.Div(UE2Math.Unit, UEInterpreter.AsRotator(p.GetProp("Rotation"))).X;   // FRotator::Vector
            if (phys == 1) dir.z = 0f;
            else if (phys == 11 && p.GetProp("OnLadder") is UEObject ladder) dir = V(ladder, "ClimbDir");
            dir = UE2Math.SafeNormal(dir);
            UEVector accN = UE2Math.SafeNormal(accel);
            // dir ^ (0,0,1): (y·1 - z·0, z·0 - x·1, x·0 - y·0) as the register computes it
            UEVector left = UE2Math.SafeNormal(new UEVector(F((double)dir.y - (double)dir.z * 0.0), F((double)dir.z * 0.0 - dir.x), F((double)dir.x * 0.0 - (double)dir.y * 0.0)));
            float forward = F(((double)accN.x * dir.x + (double)accN.z * dir.z) + (double)accN.y * dir.y);
            float side = F(((double)left.x * accN.x + (double)accN.z * left.z) + (double)accN.y * left.y);
            float fwdAlpha = F((double)forward * forward), sideAlpha = F((double)side * side);
            if (fwdAlpha > 0f)
            {
                fwdAlpha = 1f;
                if (sideAlpha > 0.1f)
                    sideAlpha = F((1.0 - sideAlpha) * (forward > 0f ? Fl(p, "ForwardStrafeBias") : Fl(p, "BackwardStrafeBias")) + sideAlpha);
            }
            float speedRate = F((double)GetMaxSpeed(p) / Fl(p, "BaseMovementRate"));
            int n = 0; double r = 0.0, r1 = 0.0;
            if (forward != 0f) { n = 1; r = r1 = inst.GetAnimRateOnChannel(forward > 0f ? 4 : 6); }
            if (side != 0f) { n++; r = (double)inst.GetAnimRateOnChannel(side > 0f ? 5 : 7) + r1; }
            if (n == 2) r *= 0.5;
            float animRate = F(r * speedRate);
            for (int i = 4; i < 8; i++)
            {
                UEName want = MovementAnim(p, i - 4);
                if (string.Equals(inst.GetAnimSequence(i)?.Value ?? "None", want?.Value ?? "None", StringComparison.OrdinalIgnoreCase)) continue;
                if (inst.GetBlendAlpha(i + 4) < inst.GetBlendAlpha(i)) inst.CopyAnimation(i, i + 4);
                inst.SetAnimSequence(i, want);
            }
            if (forward >= 0f) { inst.UpdateBlendAlpha(4, fwdAlpha, blendRate); inst.UpdateBlendAlpha(5, 0f, blendRate); }
            else { inst.UpdateBlendAlpha(4, 0f, blendRate); inst.UpdateBlendAlpha(5, fwdAlpha, blendRate); }
            if (side >= 0f) { inst.UpdateBlendAlpha(6, sideAlpha, blendRate); inst.UpdateBlendAlpha(7, 0f, blendRate); }
            else { inst.UpdateBlendAlpha(6, 0f, blendRate); inst.UpdateBlendAlpha(7, sideAlpha, blendRate); }
            for (int i = 8; i < 12; i++) inst.UpdateBlendAlpha(i, 0f, blendRate);
            for (int i = 4; i < 12; i++) inst.SetAnimRate(i, F((double)animRate / inst.GetAnimRateOnChannel(i)));
            float frame = (float)inst.GetActiveAnimFrame(4);
            for (int i = 5; i < 12; i++) inst.SetAnimFrame(i, frame, 0);
        }

        // The standing half of UpdateMovementAnimation [HP3 0x10478b71..0x10478d0d]: turn-in-place channels 2 / 3.
        static void Turn(UEObject p, UE2SkeletalMeshInstance inst, float deltaSeconds, float blendRate, int phys, Action<string, object[]> raise)
        {
            UEVector oa = V(p, "OldAcceleration");
            if (!(oa.x == 0f && oa.y == 0f && oa.z == 0f) && UEInterpreter.ToInt(p.GetProp(PK.Physics)) != 2) raise("ChangeAnimation", Array.Empty<object>());
            ZeroMovementAlpha(inst, 4, 12, blendRate);
            UERotator rot = UEInterpreter.AsRotator(p.GetProp(PK.Rotation));
            rot.Yaw &= 0xffff;   // mov word ptr [esi+0x162], 0
            p.Props["Rotation"] = rot;
            float yaw = rot.Yaw, oldYaw = Fl(p, "OldRotYaw");
            if ((double)yaw - oldYaw > 32768.0) p.Props["OldRotYaw"] = oldYaw = F((double)oldYaw + 65536.0);
            else if ((double)oldYaw - yaw > 32768.0) p.Props["OldRotYaw"] = oldYaw = F((double)oldYaw - 65536.0);
            phys = UEInterpreter.ToInt(p.GetProp(PK.Physics));
            if ((phys == 1 || phys == 3) && UEInterpreter.ToInt(p.GetProp(PK.Role)) > 2)
            {
                double turnD = ((double)yaw - oldYaw) / deltaSeconds;   // compared in the register, then fst
                float rate = F(Math.Abs(F(turnD)) * 6.103515625e-05);
                if (turnD > 1000.0) { inst.SetAnimSequence(2, N(p, "TurnRightAnim")); inst.UpdateBlendAlpha(2, 1f, blendRate); inst.SetAnimRate(2, rate); }
                else ZeroMovementAlpha(inst, 2, 3, blendRate);
                if (turnD < -1000.0) { inst.SetAnimSequence(3, N(p, "TurnLeftAnim")); inst.UpdateBlendAlpha(3, 1f, blendRate); inst.SetAnimRate(3, rate); }
                else ZeroMovementAlpha(inst, 3, 4, blendRate);
            }
            if ((float)rot.Yaw != Fl(p, "OldRotYaw")) p.Props["OldRotYaw"] = (float)rot.Yaw;
        }

        // Original: Engine.dll ?AttachToBone@AActor@@QAEHPAV1@VFName@@@Z [HP3 thunk 0x10304a11, body 0x103e2b30]
        // A skeletal Mesh, a bone of it (MatchRefBone > -1) and a valid Attachment: Attachment.AttachmentBone (+0x98) = the
        // bone, then Attachment->SetBase(this, (0,0,1), 1) (vtable +0xcc); 1. Otherwise a log line ("no bone or socket" /
        // "Invalid attachment", 0x10731c50 / 0x10731ce8) and 0; no skeletal mesh: 0. UObject::IsValid of a live object
        // reference is true (a destroyed actor stays a valid object until garbage collection).
        public static bool AttachToBone(UEHp3Level level, UEObject self, UEObject attachment, UEName bone)
        {
            UEHp3SkeletalMeshAsset m = Skeletal(self);
            if (m is null) return false;
            if (MeshGetInstance(self, m, level.Interp).MatchRefBone(bone) > -1 && attachment is not null)
            {
                attachment.Props["AttachmentBone"] = bone;
                level.SetBase(attachment, self, true, new UEVector(0f, 0f, 1f));
                return true;
            }
            return false;
        }

        // A skeletal Mesh: Attachment->SetBase(NULL, (0,0,1), 1) (vtable +0xcc), Attachment.AttachmentBone (+0x98) = None, 1;
        // otherwise 0. A None Attachment: the original calls through NULL — refused.
        // Original: Engine.dll ?DetachFromBone@AActor@@QAEHPAV1@@Z [HP3 thunk 0x1030a9c5, body 0x103e2cc0]
        public static bool DetachFromBone(UEHp3Level level, UEObject self, UEObject attachment)
        {
            if (Skeletal(self) is null) return false;
            if (attachment is null) throw new InvalidOperationException("HP3 DetachFromBone(None): the original calls SetBase through NULL");
            level.SetBase(attachment, null, true, new UEVector(0f, 0f, 1f));
            attachment.Props["AttachmentBone"] = new UEName("None");
            return true;
        }

        // Original: Engine.dll ?execAddNotify@AActor@@QAEXAAUFFrame@@QAX@Z [HP3 0x104dcb40]
        // AnimSet's sequence (UMeshAnimation::GetAnimSeq, vtable +0x6c): unless a UAnimNotify_Script with this NotifyName
        // already sits within 0.0001 (double, 0x106688b8; strict) of Frame / (NumFrames - 1), a new UAnimNotify_Script
        // (NotifyName = EventName) is appended at Time = Frame / (NumFrames - 1) when NumFrames > 1 and Frame < NumFrames - 1
        // (else 0), Name None. A notify within the distance that is not a UAnimNotify_Script: the original reads
        // NotifyName through a null pointer (0x104dcc91) — refused.
        public static void AddNotify(UE2MeshAnimation anim, UEName sequence, float frame, UEName eventName)
        {
            if (anim is null || UE2SkeletalMeshInstance.GetAnimSeq(anim, sequence) is not FMeshAnimSeq s) return;
            for (int k = 0; k < s.Notifys1C.Length; k++)
            {
                double at = (double)frame / ((double)s.Int14 - 1.0);   // fild; fsub 1.0f; fdivr Frame (PC53)
                if (!(Math.Abs((double)s.Notifys1C[k].Float00 - at) < 0.0001)) continue;
                if (!ScriptNotifyName(s, k, out UEName nn))
                    throw new InvalidDataException($"HP3 AddNotify: a notify that is not a UAnimNotify_Script at the same time of {sequence} (the original dereferences null)");
                if (!NameIsNone(nn) && SameName(nn, eventName)) return;
            }
            float time = 0f;
            if (s.Int14 > 1 && frame < (double)s.Int14 - 1.0) time = (float)(frame / ((double)s.Int14 - 1.0));
            var list = new FMeshAnimNotify[s.Notifys1C.Length + 1];
            s.Notifys1C.CopyTo(list, 0);
            list[^1] = new FMeshAnimNotify { Float00 = time, Name04 = null, Object08 = -1, Obj = new UEHp3ScriptNotify { NotifyName = eventName } };
            s.Notifys1C = list;
        }

        static bool SameName(UEName a, UEName b) => string.Equals(a?.Value ?? "None", b?.Value ?? "None", StringComparison.OrdinalIgnoreCase);

        // A sequence notify's object (+8): the run-time one, or a package notify's loaded on first use and kept.
        static object NotifyObject(FMeshAnimSeq s, int k)
        {
            object o = s.Notifys1C[k].Obj;
            if (o is null || o is UEHp3ScriptNotify || o is UEObject) return o;
            return s.Notifys1C[k].Obj = NotifyObjectOf(o);
        }

        // Cast<UAnimNotify_Script>(notify +8) [HP3 0x104da170, IsA 0x1094dda8] and its NotifyName (+0x3c); false: not one.
        static bool ScriptNotifyName(FMeshAnimSeq s, int k, out UEName name)
        {
            switch (NotifyObject(s, k))
            {
                case UEHp3ScriptNotify sn: name = sn.NotifyName; return true;
                case UEObject o when UEInterpreter.ClassIsA(o.Class, "AnimNotify_Script"): name = Name(o.GetProp("NotifyName")); return true;
                default: name = null; return false;
            }
        }

        // AActor::SetAnimNotifys' call per AnimNotifys entry and the script's AddNotifyObj. Not a UAnimNotify (None too: the
        // "AddNotifyObj Error" log): nothing. No Mesh: nothing. Mesh->MeshGetInstance(this) (vtable +0x94), then the
        // instance (+0xdc) cast to USkeletalMeshInstance (0x103bdea0) and its FindAnimObjectForSequence(AnimName) (+0x140),
        // that animation's GetAnimSeq(AnimName) (+0x6c); a missing one is a log line only (0x1074d638 / 0x1074d5c8). When the
        // notify is a UAnimNotify_Script, a UAnimNotify_Script of the sequence within 0.0001 (double, 0x106688b8; strict) of
        // Frame / (NumFrames - 1) whose NotifyName is not None and equals the notify's ends the call. Then {Time, None,
        // notify} is appended: Time = Frame / (NumFrames - 1) when Frame != 0, NumFrames > 1 and Frame < NumFrames - 1 (an
        // unordered Frame takes Time), else the notify's Time. The sequence belongs to the shared animation: every call
        // appends, so each spawn of an actor adds its notifies again (Script ones excepted).
        // Original: Engine.dll ?AddNotifyObj@AActor@@QAEXPAVUObject@@@Z [HP3 thunk 0x1030ac81, body 0x104dce40]
        public static void AddNotifyObj(UEObject a, UEObject notify, UEInterpreter interp)
        {
            if (notify is null || !UEInterpreter.ClassIsA(notify.Class, "AnimNotify") || a.GetProp("Mesh") is null) return;
            // a vertex mesh's instance is not a USkeletalMeshInstance: the log line
            var inst = Instance(a, interp, "AActor::AddNotifyObj") as UE2SkeletalMeshInstance;
            UEName seqName = Name(notify.GetProp("AnimName"));
            if (inst?.FindAnimObjectForSequence(seqName) is not { } anim || UE2SkeletalMeshInstance.GetAnimSeq(anim, seqName) is not FMeshAnimSeq s) return;
            float frame = UEValue.AsFloat(notify.GetProp("frame"));
            if (UEInterpreter.ClassIsA(notify.Class, "AnimNotify_Script"))
                for (int k = 0; k < s.Notifys1C.Length; k++)
                {
                    if (!ScriptNotifyName(s, k, out UEName nn)) continue;
                    double at = (double)frame / ((double)s.Int14 - 1.0);   // fild; fsub 1.0f; fdivr Frame (PC53)
                    if (!(Math.Abs((double)s.Notifys1C[k].Float00 - at) < 0.0001)) continue;
                    if (!NameIsNone(nn) && SameName(nn, Name(notify.GetProp("NotifyName")))) return;
                }
            float time = UEValue.AsFloat(notify.GetProp("Time"));
            if (frame != 0f && s.Int14 > 1 && frame < (double)s.Int14 - 1.0) time = (float)(frame / ((double)s.Int14 - 1.0));
            var list = new FMeshAnimNotify[s.Notifys1C.Length + 1];
            s.Notifys1C.CopyTo(list, 0);
            list[^1] = new FMeshAnimNotify { Float00 = time, Name04 = null, Object08 = -1, Obj = notify };
            s.Notifys1C = list;
        }

        // Original: Engine.dll ?execLinkMesh@AActor@@QAEXAAUFFrame@@QAX@Z [HP3 0x104db190]
        // NewMesh == Mesh: nothing. A skeletal NewMesh while a Mesh is set: under PHYS_KarmaRagDoll (14) with the instance's
        // +0x2fc (FUN_104db050) not ported, refused; with bKeepAnim the current instance takes NewMesh (SetMesh, vtable
        // +0x9c). Then Mesh = NewMesh, bNetDirty, and a Pawn whose HeadScale (+0x4fc) is not 1.0 gets SetHeadScale(HeadScale).
        static void LinkMesh(UEObject a, object newMesh, bool keepAnim, UEInterpreter interp)
        {
            object old = a.GetProp("Mesh");
            if (ReferenceEquals(old, newMesh) || (old is not null && old.Equals(newMesh))
                || (SkeletalMeshOf(old) is { } om && ReferenceEquals(om, SkeletalMeshOf(newMesh)))) return;   // the same mesh object
            if (newMesh is not null && SkeletalMeshOf(newMesh) is { } nm && a.GetProp("Mesh") is not null)
            {
                IUE2MeshInstance curI = Instance(a, interp, "AActor::execLinkMesh");
                if (curI is UE2VertMeshInstance && (keepAnim || UEInterpreter.ToInt(a.GetProp("Physics")) == 14))
                    throw new NotSupportedException("HP3 execLinkMesh: a UVertMeshInstance given a skeletal mesh (bKeepAnim or PHYS_KarmaRagDoll) is not ported");
                var cur = curI as UE2SkeletalMeshInstance;
                if (UEInterpreter.ToInt(a.GetProp("Physics")) == 14 && cur is not null)
                    throw new NotSupportedException("HP3 execLinkMesh under PHYS_KarmaRagDoll (FUN_104db050) is not ported");
                if (keepAnim && cur is not null) cur.SetMesh(nm.Mesh, nm.DefaultAnim, null);
            }
            a.Props["Mesh"] = newMesh;
            a.Props["bNetDirty"] = true;
            if (UEInterpreter.ClassIsA(a.Class, "Pawn") && UEValue.AsFloat(a.GetProp("HeadScale")) is var hs && BitConverter.SingleToInt32Bits(hs) != 0x3f800000)
                UELifecycle.CallEventResult(interp, a, "SetHeadScale", hs);
        }

        // AActor::ReplicateAnim: SimAnim (+0x344) as the network replicates it. Only with bReplicateAnimations (+0x78 &
        // 0x2000) and channel 0. Rate = 124 when Last is 0, else (clamp(Rate, -4, 4) + 4) * 31; a changed sequence, rate
        // byte or loop bit sets bNetDirty (+0x78 & 0x20). Bytes are _ftol's low byte.
        // Original: Engine.dll ?ReplicateAnim@AActor@@QAEXHVFName@@MMMMH@Z [HP3 thunk 0x1030226b, body 0x103e1a20]
        static void ReplicateAnim(UEObject a, int channel, UEName sequence, float rate, float frame, float tweenRate, float last, int loop)
        {
            if (!UEInterpreter.ToBool(a.GetProp(PK.bReplicateAnimations)) || channel != 0) return;
            static float Clamp(float v, float lo, float hi) => v < lo ? lo : v < hi ? v : hi;   // fcomp; test ah,5; jp
            float r = last == 0f ? 124f : (float)(((double)Clamp(rate, -4f, 4f) + 4.0) * 31.0);
            UEObject sim = (a.GetProp(PK.SimAnim) as UEObject)?.CloneStruct() ?? new UEObject(UEPropLayout.ForStructName("AnimRep")) { IsStruct = true };
            UEName oldSeq = Name(sim.GetProp(PK.AnimSequence));
            bool same = string.Equals(oldSeq?.Value ?? "None", sequence?.Value ?? "None", StringComparison.OrdinalIgnoreCase)
                        && (float)(UEInterpreter.ToInt(sim.GetProp(PK.AnimRate)) & 0xff) == r
                        && (UEInterpreter.ToBool(sim.GetProp(PK.bAnimLoop)) ? -1 : 0) == loop;
            if (!same) a.Props["bNetDirty"] = true;
            sim.Props["AnimSequence"] = sequence;
            sim.Props["bAnimLoop"] = (loop & 1) != 0;
            sim.Props["AnimRate"] = (byte)UEHp3Tick.Ftol(r);
            sim.Props["AnimFrame"] = (byte)UEHp3Tick.Ftol(((double)Clamp(frame, -1f, 1f) + 1.0) * 127.0);
            sim.Props["TweenRate"] = (byte)UEHp3Tick.Ftol((double)Clamp(tweenRate, 0f, 63f) * 4.0);
            a.Props["SimAnim"] = sim;
        }

        public static void Register(Action<int, string, UENativeHandler> pair, UEHp3Level level)
        {
            // Original: Engine.dll ?execAttachToBone@AActor@@QAEXAAUFFrame@@QAX@Z [HP3 0x104d13c0]
            pair(0, "AttachToBone", (interp, frame, args) =>
                AttachToBone(level, Self(frame), Arg(args, 0) as UEObject, Name(Arg(args, 1))));
            // Original: Engine.dll ?execDetachFromBone@AActor@@QAEXAAUFFrame@@QAX@Z [HP3 thunk 0x1030b596, body 0x104d1490]
            pair(0, "DetachFromBone", (interp, frame, args) => DetachFromBone(level, Self(frame), Arg(args, 0) as UEObject));
            // BoneName (None), Space (0); a skeletal Mesh: Mesh->MeshGetInstance(this), bone = MatchRefBone(BoneName): >= 0 the
            // instance's GetBoneRotation(bone, Space), else "Warning: Invalid bone index (%i)" and (0,0,0); any other mesh leaves
            // the result as the caller zeroed it.
            // Original: Engine.dll ?execGetBoneRotation@AActor@@QAEXAAUFFrame@@QAX@Z [HP3 thunk 0x10302243, body 0x104d3f30]
            pair(0, "GetBoneRotation", (interp, frame, args) =>
            {
                UEObject self = Self(frame);
                if (Skeletal(self) is not { } m) return default(UERotator);
                UE2SkeletalMeshInstance inst = MeshGetInstance(self, m, interp);
                int b = inst.MatchRefBone(Name(Arg(args, 0)));
                if (b >= 0) return inst.GetBoneRotation((uint)b, GTicks);
                inst.Owner?.Log($"Warning: Invalid bone index ({b})");
                return default(UERotator);
            });
            // A skeletal Mesh: Mesh->MeshGetInstance(this) (vtable +0x94), then the actor's MeshInstance (+0xdc)
            // GetRootLocation() copied to the result; any other mesh leaves the result as the caller zeroed it.
            // Original: Engine.dll ?execGetRootLocation@AActor@@QAEXAAUFFrame@@QAX@Z [HP3 thunk 0x103016d6, body 0x104d40a0]
            pair(0, "GetRootLocation", (interp, frame, args) =>
            {
                UEObject self = Self(frame);
                if (Skeletal(self) is not { } m) return default(UEVector);
                return MeshGetInstance(self, m, interp).GetRootLocation(GTicks);
            });
            // Rate (0), Channel (default DefaultAnimChannel +0x3ac); a Mesh: Mesh->MeshGetInstance(this) (vtable +0x94), then
            // the actor's instance IsA USkeletalMeshInstance: its SetAnimRate(Channel, Rate).
            // Original: Engine.dll ?execSetAnimRate@AActor@@QAEXAAUFFrame@@QAX@Z [HP3 0x104dae70]
            pair(0, "SetAnimRate", (interp, frame, args) =>
            {
                UEObject a = Self(frame);
                if (Instance(a, interp, "AActor::execSetAnimRate") is UE2SkeletalMeshInstance s) s.SetAnimRate(IntOr(Arg(args, 1), DefCh(a)), FloatOr(Arg(args, 0), 0f));
                return null;
            });
            // A skeletal Mesh: Mesh->MeshGetInstance(this), bone = MatchRefBone(BoneName), the instance's GetBoneCoords(bone,
            // 0 when below 0) copied to the result; any other mesh leaves the result as the caller zeroed it.
            // Original: Engine.dll not exported: FUN_104d3e20 [HP3 0x104d3e20] (execGetBoneCoords: the native table entry of
            // Actor.GetBoneCoords; calls ?GetBoneCoords@USkeletalMeshInstance@@QAE?AVFCoords@@K@Z)
            pair(0, "GetBoneCoords", (interp, frame, args) =>
            {
                UEObject self = Self(frame);
                var c = new UEObject(UEPropLayout.ForStructName("Coords")) { IsStruct = true };
                UEVector o = default, x = default, y = default, z = default;
                if (Skeletal(self) is { } m)
                {
                    UE2SkeletalMeshInstance inst = MeshGetInstance(self, m, interp);
                    int b = inst.MatchRefBone(Name(Arg(args, 0)));
                    FCoords r = inst.GetBoneCoords((uint)(b < 0 ? 0 : b), GTicks);
                    (o, x, y, z) = (r.Origin, r.X, r.Y, r.Z);
                }
                c.Props["Origin"] = o; c.Props["XAxis"] = x; c.Props["YAxis"] = y; c.Props["ZAxis"] = z;
                return c;
            });

            // 0; a skeletal Mesh: Mesh->MeshGetInstance(this) (vtable +0x94), then the actor's MeshInstance (+0xdc)
            // MatchRefBone(BoneName) >= 0: 1.
            // Original: Engine.dll ?execHasBone@AActor@@QAEXAAUFFrame@@QAX@Z [HP3 thunk 0x103048b8, body 0x104d3d40]
            pair(0, "HasBone", (interp, frame, args) =>
                Skeletal(Self(frame)) is { } m && MeshGetInstance(Self(frame), m, interp).MatchRefBone(Name(Arg(args, 0))) >= 0);

            // The optional parameters default to the actor's fDefaultAnimRate (+0x3a4), fDefaultTweenTime (+0x3a8) and
            // DefaultAnimChannel (+0x3ac); the result is not written (the caller's zero).
            int DefCh(UEObject a) => UEInterpreter.ToInt(a.GetProp("DefaultAnimChannel"));
            object Play(UEInterpreter interp, UEFrame frame, object[] args, int loop)
            {
                UEObject a = Self(frame);
                PlayAnim(a, IntOr(Arg(args, 3), DefCh(a)), Name(Arg(args, 0)), FloatOr(Arg(args, 1), UEValue.AsFloat(a.GetProp("fDefaultAnimRate"))),
                         FloatOr(Arg(args, 2), UEValue.AsFloat(a.GetProp("fDefaultTweenTime"))), loop, interp);
                return null;
            }
            // Original: Engine.dll ?execPlayAnim@AActor@@QAEXAAUFFrame@@QAX@Z [HP3 0x104cfd40]
            pair(259, "PlayAnim", (interp, frame, args) => Play(interp, frame, args, 0));
            // Original: Engine.dll ?execLoopAnim@AActor@@QAEXAAUFFrame@@QAX@Z [HP3 0x104cfe70]
            pair(260, "LoopAnim", (interp, frame, args) => Play(interp, frame, args, 1));
            // PlayAnim(Channel, Sequence, Rate 0, TweenTime Time, loop 0)
            // Original: Engine.dll ?execTweenAnim@AActor@@QAEXAAUFFrame@@QAX@Z [HP3 0x104cffa0]
            pair(294, "TweenAnim", (interp, frame, args) =>
            {
                UEObject a = Self(frame);
                PlayAnim(a, IntOr(Arg(args, 2), DefCh(a)), Name(Arg(args, 0)), 0f, FloatOr(Arg(args, 1), 0f), 0, interp);
                return null;
            });
            // Original: Engine.dll ?execIsAnimating@AActor@@QAEXAAUFFrame@@QAX@Z [HP3 0x104d00b0]
            pair(282, "IsAnimating", (interp, frame, args) => { UEObject a = Self(frame); return IsAnimating(a, IntOr(Arg(args, 0), DefCh(a)), interp); });
            // A Mesh: the instance's GetAnimNamed(Sequence) != null; no Mesh: the result as the caller zeroed it.
            // Original: Engine.dll ?execHasAnim@AActor@@QAEXAAUFFrame@@QAX@Z [HP3 0x104d08a0]
            pair(263, "HasAnim", (interp, frame, args) => Instance(Self(frame), interp, "AActor::execHasAnim") is { } i && i.GetAnimNamed(Name(Arg(args, 0))) is not null);
            // Channel, then the out parameters: None / 0 / 0, then with a Mesh the instance's GetActiveAnimSequence (+0xfc),
            // GetActiveAnimFrame (+0x104), GetActiveAnimRate (+0x100) of the channel.
            // Original: Engine.dll ?execGetAnimParams@AActor@@QAEXAAUFFrame@@QAX@Z [HP3 0x104d0980]
            pair(0, "GetAnimParams", (interp, frame, args) =>
            {
                int ch = IntOr(Arg(args, 0), 0);
                UEName seq = new UEName("None"); float f = 0f, r = 0f;
                if (Instance(Self(frame), interp, "AActor::execGetAnimParams") is { } i)
                    (seq, f, r) = (i.GetActiveAnimSequence(ch), (float)i.GetActiveAnimFrame(ch), i.GetActiveAnimRate(ch));
                if (args.Length > 1) args[1] = seq;
                if (args.Length > 2) args[2] = f;
                if (args.Length > 3) args[3] = r;
                return null;
            });
            // Channel (default DefaultAnimChannel); the float results are 0 first, then with a Mesh the instance's value.
            // Original: Engine.dll ?execGetAnimSequence@AActor@@QAEXAAUFFrame@@QAX@Z [HP3 0x104d0660] (+0xfc; no Mesh: the caller's None)
            pair(603, "GetAnimSequence", (interp, frame, args) =>
            { UEObject a = Self(frame); return Instance(a, interp, "AActor::execGetAnimSequence")?.GetActiveAnimSequence(IntOr(Arg(args, 0), DefCh(a))) ?? new UEName("None"); });
            // Original: Engine.dll ?execGetAnimTime@AActor@@QAEXAAUFFrame@@QAX@Z [HP3 0x104d05a0] (+0x108)
            pair(602, "GetAnimTime", (interp, frame, args) =>
            { UEObject a = Self(frame); return Instance(a, interp, "AActor::execGetAnimTime")?.GetActiveAnimTime(IntOr(Arg(args, 0), DefCh(a))) ?? 0f; });
            // Original: Engine.dll ?execGetAnimFrame@AActor@@QAEXAAUFFrame@@QAX@Z [HP3 0x104d04e0] (+0x104, stored as float)
            pair(601, "GetAnimFrame", (interp, frame, args) =>
            { UEObject a = Self(frame); return Instance(a, interp, "AActor::execGetAnimFrame") is { } i ? (float)i.GetActiveAnimFrame(IntOr(Arg(args, 0), DefCh(a))) : 0f; });
            // Original: Engine.dll ?execGetAnimRate@AActor@@QAEXAAUFFrame@@QAX@Z [HP3 0x104d0420] (+0x100)
            pair(600, "GetAnimRate", (interp, frame, args) =>
            { UEObject a = Self(frame); return Instance(a, interp, "AActor::execGetAnimRate")?.GetActiveAnimRate(IntOr(Arg(args, 0), DefCh(a))) ?? 0f; });
            // Original: Engine.dll ?execGetAnimNumFrames@AActor@@QAEXAAUFFrame@@QAX@Z [HP3 0x104d0720] (+0x10c)
            pair(604, "GetAnimNumFrames", (interp, frame, args) =>
            { UEObject a = Self(frame); return Instance(a, interp, "AActor::execGetAnimNumFrames")?.GetActiveAnimNumFrames(IntOr(Arg(args, 0), DefCh(a))) ?? 0f; });
            // Channel, GroupName: 0 first; with a Mesh, the channel's active sequence (+0xfc), when not None and named in the
            // instance (+0xb8), tested with AnimIsInGroup (+0xc4).
            // Original: Engine.dll ?execAnimIsInGroup@AActor@@QAEXAAUFFrame@@QAX@Z [HP3 0x104d0bf0]
            // (UVertMeshInstance::AnimIsInGroup [HP3 0x1054a090] is the same Names04 FindItem as the skeletal one)
            pair(0, "AnimIsInGroup", (interp, frame, args) =>
            {
                if (Instance(Self(frame), interp, "AActor::execAnimIsInGroup") is not { } i) return false;
                UEName seq = i.GetActiveAnimSequence(IntOr(Arg(args, 0), 0));
                return !NameIsNone(seq) && i.GetAnimNamed(seq) is { } s && UE2SkeletalMeshInstance.AnimIsInGroup(s, Name(Arg(args, 1)));
            });
            // A Mesh: a USkeletalMeshInstance stops with ClearAllButBase (QAE StopAnimating); another instance class gets
            // UMeshInstance::StopAnimating (vtable +0xe4): UVertMeshInstance's.
            // Original: Engine.dll ?execStopAnimating@AActor@@QAEXAAUFFrame@@QAX@Z [HP3 0x104dad90]
            pair(0, "StopAnimating", (interp, frame, args) =>
            {
                switch (Instance(Self(frame), interp, "AActor::execStopAnimating"))
                {
                    case UE2SkeletalMeshInstance s: s.StopAnimating(UEInterpreter.ToBool(Arg(args, 0))); break;
                    case UE2VertMeshInstance v: v.StopAnimating(); break;
                }
                return null;
            });
            pair(0, "LinkMesh", (interp, frame, args) => { LinkMesh(Self(frame), Arg(args, 0), UEInterpreter.ToBool(Arg(args, 1)), interp); return null; });
            // The Mesh's instance (no Mesh test: the original calls through Mesh unchecked), a USkeletalMeshInstance:
            // FindAnimObjectForSequence (+0x140); otherwise the caller's None.
            // Original: Engine.dll ?execGetAnimObjectByName@AActor@@QAEXAAUFFrame@@QAX@Z [HP3 0x104daf60]
            pair(605, "GetAnimObjectByName", (interp, frame, args) =>
            {
                UEObject a = Self(frame);
                if (a.GetProp("Mesh") is null) throw new InvalidDataException("HP3 execGetAnimObjectByName without a Mesh: the original calls through a null Mesh");
                return (Instance(a, interp, "AActor::execGetAnimObjectByName") as UE2SkeletalMeshInstance)?.FindAnimObjectForSequence(Name(Arg(args, 0)));
            });
            // Only a USkeletalMesh (IsA 0x1094beb8): Mesh->MeshGetInstance(this), then the instance (+0xdc).
            UE2SkeletalMeshInstance SkelInstance(UEObject a, UEInterpreter interp) => Skeletal(a) is { } m ? MeshGetInstance(a, m, interp) : null;
            // Channel, BlendAlpha 0, InTime 0, OutTime 0, BoneName None, bGlobalPose false -> SetBlendParams.
            // Original: Engine.dll ?execAnimBlendParams@AActor@@QAEXAAUFFrame@@QAX@Z [HP3 0x104d43e0]
            pair(0, "AnimBlendParams", (interp, frame, args) =>
            {
                SkelInstance(Self(frame), interp)?.SetBlendParams(IntOr(Arg(args, 0), 0), FloatOr(Arg(args, 1), 0f), FloatOr(Arg(args, 2), 0f),
                    FloatOr(Arg(args, 3), 0f), Name(Arg(args, 4)) ?? new UEName("None"), UEInterpreter.ToBool(Arg(args, 5)) ? 1 : 0);
                return null;
            });
            // Original: Engine.dll ?execAnimBlendToAlpha@AActor@@QAEXAAUFFrame@@QAX@Z [HP3 0x104d45a0]
            pair(0, "AnimBlendToAlpha", (interp, frame, args) =>
            {
                SkelInstance(Self(frame), interp)?.BlendToAlpha(IntOr(Arg(args, 0), 0), FloatOr(Arg(args, 1), 0f), FloatOr(Arg(args, 2), 0f));
                return null;
            });
            // SetSkelAnim(Anim, NewMesh); its 0 result only logs (0x1074d0b0).
            // Original: Engine.dll ?execLinkSkelAnim@AActor@@QAEXAAUFFrame@@QAX@Z [HP3 0x104d3b50]
            pair(0, "LinkSkelAnim", (interp, frame, args) =>
            {
                if (Arg(args, 0) is not null and not UE2MeshAnimation) throw new InvalidDataException($"HP3 LinkSkelAnim: Anim is a {Arg(args, 0).GetType().Name}");
                object nm = Arg(args, 1);
                SkelInstance(Self(frame), interp)?.SetSkelAnim(Arg(args, 0) as UE2MeshAnimation, nm is null ? null : (object)SkeletalMeshOf(nm)?.Mesh ?? nm);
                return null;
            });
            // Time, Channel (default DefaultAnimChannel): a Mesh -> the instance's SetAnimTime (vtable +0x110), which is
            // SetAnimFrame(Channel, Time, 1) (USkeletalMeshInstance::SetAnimTime [HP3 0x104e2140]); a UVertMeshInstance has
            // UMeshInstance::SetAnimTime [HP3 0x10339b20]: ret 8.
            // Original: Engine.dll ?execSetAnimTime@AActor@@QAEXAAUFFrame@@QAX@Z [HP3 0x104d0340]
            pair(0, "SetAnimTime", (interp, frame, args) =>
            {
                UEObject a = Self(frame);
                if (Instance(a, interp, "AActor::execSetAnimTime") is UE2SkeletalMeshInstance s) s.SetAnimFrame(IntOr(Arg(args, 1), DefCh(a)), FloatOr(Arg(args, 0), 0f), 1);
                return null;
            });
            // Time (0), Channel (default DefaultAnimChannel +0x3ac); a Mesh: Mesh->MeshGetInstance(this) (vtable +0x94), then the
            // instance's FreezeAnimAt(Time, Channel) (vtable +0xe8, result unused) [0x104d01b5..0x104d01da]; a UVertMeshInstance
            // has UMeshInstance::FreezeAnimAt [HP3 0x103399d0]: return 0.
            // Original: Engine.dll ?execFreezeAnimAt@AActor@@QAEXAAUFFrame@@QAX@Z [HP3 thunk 0x1030cf09, body 0x104d0140]
            pair(0, "FreezeAnimAt", (interp, frame, args) =>
            {
                UEObject a = Self(frame);
                if (Instance(a, interp, "AActor::execFreezeAnimAt") is UE2SkeletalMeshInstance s) s.FreezeAnimAt(FloatOr(Arg(args, 0), 0f), IntOr(Arg(args, 1), DefCh(a)));
                return null;
            });
            // Time (0), Channel (default DefaultAnimChannel +0x3ac), UnitTime (0); a Mesh: Mesh->MeshGetInstance(this) (vtable
            // +0x94), then the instance's SetAnimFrame(Channel, Time, UnitTime) (vtable +0x114) [0x104d02ba..0x104d02e4]
            // Original: Engine.dll ?execSetAnimFrame@AActor@@QAEXAAUFFrame@@QAX@Z [HP3 thunk 0x1030a62d, body 0x104d0220]
            pair(0, "SetAnimFrame", (interp, frame, args) =>
            {
                UEObject a = Self(frame);
                Instance(a, interp, "AActor::execSetAnimFrame")?.SetAnimFrame(IntOr(Arg(args, 1), DefCh(a)), FloatOr(Arg(args, 0), 0f), IntOr(Arg(args, 2), 0));
                return null;
            });
            // BoneName, BoneTurn (0,0,0), Space 0, Alpha 1.0 (the defaults are the locals before each parameter is read); a Mesh
            // IsA USkeletalMesh: Mesh->MeshGetInstance(this) (vtable +0x94), then the instance's SetBoneRotation (result unused).
            // Original: Engine.dll ?execSetBoneRotation@AActor@@QAEXAAUFFrame@@QAX@Z [HP3 thunk 0x10301852, body 0x104d4b30]
            pair(0, "SetBoneRotation", (interp, frame, args) =>
            {
                SkelInstance(Self(frame), interp)?.SetBoneRotation(Name(Arg(args, 0)), UEValue.AsRotator(Arg(args, 1)), IntOr(Arg(args, 2), 0), FloatOr(Arg(args, 3), 1f));
                return null;
            });
            pair(0, "AddNotify", (interp, frame, args) =>
            {
                if (Arg(args, 0) is not null and not UE2MeshAnimation) throw new InvalidDataException($"HP3 AddNotify: AnimSet is a {Arg(args, 0).GetType().Name}");
                AddNotify(Arg(args, 0) as UE2MeshAnimation, Name(Arg(args, 1)), FloatOr(Arg(args, 2), 0f), Name(Arg(args, 3)));
                return null;
            });
            // Original: Engine.dll ?execAddNotifyObj@AActor@@QAEXAAUFFrame@@QAX@Z [HP3 thunk 0x103080e9, body 0x104dd2f0]
            pair(0, "AddNotifyObj", (interp, frame, args) =>
            {
                if (Arg(args, 0) is UEObject n) AddNotifyObj(Self(frame), n, interp);
                else if (Arg(args, 0) is not null) throw new InvalidDataException($"HP3 AddNotifyObj: the argument is a {Arg(args, 0).GetType().Name}");
                return null;
            });
        }

        // The instance's actor (ULodMeshInstance::GetActor) read through the actor's object as it is now.
        sealed class Owner : IUE2AnimOwner
        {
            readonly UEObject _a;
            readonly UEInterpreter _interp;
            public Owner(UEObject a, UEInterpreter interp) { _a = a; _interp = interp; }
            bool Bit(int k) => UEInterpreter.ToBool(_a.GetProp(k));
            UEVector Vec(int k) => UEInterpreter.AsVector3(_a.GetProp(k));

            public bool AnimByOwnerSkeletal => Bit(PK.bAnimByOwner) && Skeletal(_a.GetProp(PK.Owner) as UEObject) is not null;
            public bool DrawTypeIsMesh => UEInterpreter.ToInt(_a.GetProp(PK.DrawType)) == 2;
            public bool HasMesh => _a.GetProp(PK.Mesh) is not null;
            public UEVector Velocity => Vec(PK.Velocity);
            // +0x2ac SavedPrePivot, +0x2e4 CollisionHeight, +0x364 bAlignBottom (1) / bAlignBottomAlways (2), +0x2ec bCollideWorld (8)
            public UE2PoseActor PoseActor => new UE2PoseActor
            {
                Location = Vec(PK.Location),
                Rotation = UEInterpreter.AsRotator(_a.GetProp(PK.Rotation)),
                DrawScale = UEValue.AsFloat(_a.GetProp(PK.DrawScale)),
                DrawScale3D = Vec(PK.DrawScale3D),
                PrePivot = Vec(PK.PrePivot),
                Vector2AC = Vec(PK.SavedPrePivot),
                ZOffset = Bit(PK.bAlignBottomAlways) || (Bit(PK.bAlignBottom) && Bit(PK.bCollideWorld)),
                Float2E4 = UEValue.AsFloat(_a.GetProp(PK.CollisionHeight)),
                Physics = (byte)UEInterpreter.ToInt(_a.GetProp(PK.Physics)),
            };
            // AActor::NotifyAnimEnd: if probing AnimEnd, ProcessEvent(AnimEnd, channel). APawn's: a Controller (+0x3f8) probing
            // AnimEnd gets Controller->eventAnimEnd(channel); otherwise the pawn's own eventAnimEnd(channel).
            // Original: Engine.dll ?NotifyAnimEnd@AActor@@UAEXH@Z [HP3 thunk 0x10307e55, body 0x103e1c90]
            // Original: Engine.dll ?NotifyAnimEnd@APawn@@UAEXH@Z [HP3 0x10470ea0]
            public void AnimEnd(int channel)
            {
                if (UEInterpreter.ClassIsA(_a.Class, "Pawn"))
                {
                    if (_a.GetProp(PK.Controller) is UEObject c && UEInterpreter.IsProbing(c, "AnimEnd")) UELifecycle.CallEventResult(_interp, c, "AnimEnd", channel);
                    else UELifecycle.CallEventResult(_interp, _a, "AnimEnd", channel);
                }
                else if (UEInterpreter.IsProbing(_a, "AnimEnd")) UELifecycle.CallEventResult(_interp, _a, "AnimEnd", channel);
            }
            // UAnimNotify::Notify(instance, actor) (vtable +0x6c), by the notify object's class. The shipped notify objects are
            // AnimNotify_KWSound (a UAnimNotify_Scripted), AnimNotify_Sound (census of every package) and the
            // UAnimNotify_Script objects execAddNotify makes; the other classes' bodies are not ported and stop.
            public void Notify(object instance, FMeshAnimSeq seq, int index)
            {
                if (ScriptNotifyName(seq, index, out UEName name)) { ScriptNotify(name); return; }
                var n = (UEObject)NotifyObject(seq, index);
                if (n is null) throw new InvalidDataException($"HP3 notify {index} of {seq.Name00}: a package notify whose object the loader did not read");
                // Original: Engine.dll ?Notify@UAnimNotify_Trigger@@UAEXPAVUMeshInstance@@PAVAActor@@@Z [HP3 0x104e96d0] (not ported)
                if (UEInterpreter.ClassIsA(n.Class, "AnimNotify_Trigger")) throw new NotSupportedException("HP3 UAnimNotify_Trigger::Notify is not ported (no shipped instance)");
                // Not GIsEditor: ProcessEvent(FindFunctionChecked(NAME_Notify), &Owner) on the notify object.
                // Original: Engine.dll ?Notify@UAnimNotify_Scripted@@UAEXPAVUMeshInstance@@PAVAActor@@@Z [HP3 0x104e95b0]
                if (UEInterpreter.ClassIsA(n.Class, "AnimNotify_Scripted"))
                {
                    UFunction fn = _interp.FindEventFunction(n, "Notify") ?? throw new InvalidDataException($"HP3 {n.Class.Name}: no function Notify (FindFunctionChecked)");
                    UELifecycle.CallEventResult(_interp, n, "Notify", _a);
                    return;
                }
                // Sound (+0x3c) and the actor with XLevel->Engine->Audio: Audio->PlaySound (UEHp3Audio.AnimNotifySound). No hearing walk.
                // Original: Engine.dll ?Notify@UAnimNotify_Sound@@UAEXPAVUMeshInstance@@PAVAActor@@@Z [HP3 0x104e9440]
                if (UEInterpreter.ClassIsA(n.Class, "AnimNotify_Sound"))
                {
                    NotifySound(n, _a);
                    return;
                }
                // Original: Engine.dll ?Notify@UAnimNotify_Effect@@UAEXPAVUMeshInstance@@PAVAActor@@@Z [HP3 0x104ead10] (not ported)
                // Original: Engine.dll ?Notify@UAnimNotify_DestroyEffect@@UAEXPAVUMeshInstance@@PAVAActor@@@Z [HP3 0x104eb1a0] (not ported)
                // Original: Engine.dll ?Notify@UAnimNotify_MatSubAction@@UAEXPAVUMeshInstance@@PAVAActor@@@Z [HP3 0x104eb310] (not ported)
                if (!UEInterpreter.ClassIsA(n.Class, "AnimNotify") || UEInterpreter.ClassIsA(n.Class, "AnimNotify_Effect")
                    || UEInterpreter.ClassIsA(n.Class, "AnimNotify_DestroyEffect") || UEInterpreter.ClassIsA(n.Class, "AnimNotify_MatSubAction"))
                    throw new NotSupportedException($"HP3 {n.Class.Name}::Notify is not ported (no shipped instance)");
                // Original: Engine.dll ?Notify@UAnimNotify@@UAEXPAVUMeshInstance@@PAVAActor@@@Z [HP3 0x1032d970] (empty)
            }

            // NotifyName != None, the actor's FindFunction(NotifyName) (0x10965bf0), a delegate function (FunctionFlags +0x84 &
            // 0x100000) not ported, otherwise ProcessEvent(function, null).
            // Original: Engine.dll ?Notify@UAnimNotify_Script@@UAEXPAVUMeshInstance@@PAVAActor@@@Z [HP3 0x104f4d90]
            void ScriptNotify(UEName name)
            {
                if (NameIsNone(name)) return;
                UFunction fn = _interp.FindEventFunction(_a, name.Value);
                if (fn is null) return;
                if (fn.FunctionFlags.HasFlag(UELib.Flags.FunctionFlag.Delegate))
                    throw new NotSupportedException($"HP3 UAnimNotify_Script::Notify of a delegate function {name} is not ported");
                UELifecycle.CallEventResult(_interp, _a, name.Value);
            }
            public void ReplicateAnim(int channel, UEName sequence, float rate, float frame, float tweenRate, float last, int loop)
                => UEHp3AnimNatives.ReplicateAnim(_a, channel, sequence, rate, frame, tweenRate, last, loop);
            public void Log(string text) { }   // GLog->Logf: the engine log, nothing the game reads
        }
    }
}
