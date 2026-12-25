// HP3 (D-93, stage 5 lip sync): FLipGenLipSync, the lip-sync object of a dialog USound (+0x6c, made by USound::Serialize
// when +0x68 is 2 [HP3 0x103eb9b0]; 0x38 bytes, vtable 0x1066ad8c: +4 Start, +8 Stop, +0xc Update, +0x10 Serialize, +0x14
// Pause). It drives the speaking pawn's face: nine viseme channels (25..33) of its USkeletalMeshInstance, each blended from
// the pawn's MouthBone with a one-frame viseme animation (AI, E, O, U, CDGKNRSthYZ, L, WQ, MBP, FV) whose blend alpha follows
// the sound's per-frame phoneme weights. Game state: Core owns it (CLAUDE.md §2); ALAudio calls it (UEALAudio.Hp3.cs).
// Layout: +4 the USound, +8 the instance (Start's), +0xc double start time, +0x14 double time of the last update, +0x1c..+0x28
// four ints (+0x20 frames per second, +0x24 first frame, +0x28 last frame), +0x2c TArray<float> (26 phonemes per frame).
// FAmplitudeLipSync (+0x68 == 1, 0x2c bytes, vtable 0x1066ac74) is not ported: no shipped USound carries it (ru_ea and
// en_preinstalled: 2596 dialog sounds +0x68 = 2, every other sound 0 or older than Ver 0x7f) — UEHp3Sound refuses it.
// x87 at 53 bits (HP3 FPCW 0x027F): a register value is a double; a store to a float rounds.
using System;
using HP1.Core;

namespace HP1.UEScript
{
    public sealed class UEHp3LipGen
    {
        // The viseme table [HP3 Engine .data 0x10732738] (9 entries of 0x30 bytes: +0 channel, +4 the animation name, +8 the
        // weight scale, +0xc the phoneme count, +0x10 the phonemes; static data, no code writes it).
        static readonly (int Channel, string Anim, float Scale, int[] Phonemes)[] Visemes =
        {
            (25, "AI", 1f, new[] { 2 }), (26, "E", 0.6f, new[] { 0 }), (27, "O", 1f, new[] { 3 }), (28, "U", 1f, new[] { 4 }),
            (29, "CDGKNRSthYZ", 1f, new[] { 1, 6, 7, 9, 12, 14 }), (30, "L", 1f, new[] { 10 }), (31, "WQ", 1f, new[] { 5, 13 }),
            (32, "MBP", 1f, new[] { 11 }), (33, "FV", 1f, new[] { 8 }),
        };
        const int Phonemes = 26;           // imul 0x1a [0x103e8f48]

        public readonly int F1c, Fps, First, Last;   // +0x1c..+0x28 (Serialize [HP3 0x103eb750]: four ints)
        public readonly float[] Weights;             // +0x2c (TArray<float>: compact count, floats [HP3 0x103eac40])
        readonly string _what;
        // A device actor id (UObject index) -> the object, in the level now running: the USound outlives a level, so a travel or a
        // load gives it the new level's (UEHp3Audio.Carry).
        internal Func<int, (UEObject Actor, UEInterpreter Interp)> ActorOf;
        UE2SkeletalMeshInstance _inst;     // +8
        double _start, _last;              // +0xc, +0x14

        public UEHp3LipGen(string what, int f1c, int fps, int first, int last, float[] weights, Func<int, (UEObject, UEInterpreter)> actor)
        {
            _what = what; F1c = f1c; Fps = fps; First = first; Last = last; Weights = weights; ActorOf = actor;
        }

        // Original: not exported: FUN_103e9f90 [HP3 0x103e9f90] (FLipGenLipSync vtable +4; ALAudio PlaySound after alSourcePlay)
        // Actor IsA APawn (FUN_103e9bb0) with a Mesh (+0xb8): Mesh->MeshGetInstance(pawn) (vtable +0x94) cast to
        // USkeletalMeshInstance (FUN_103bdea0) into +8. MatchRefBone(MouthBone +0x614) == -1: "Can't find mouth bone for %s"
        // (GLog) and +8 = 0. Else per viseme: SetBlendParams(ch, 1.0, 0.5, 0, MouthBone, 0), PlayAnim(ch, name, 0, 0, 0)
        // (vtable +0xac), SetAnimFrame(ch, 0.5, 0) (vtable +0x114), SetBlendAlpha(ch, 0).
        public void Start(int actor, double time)
        {
            _start = time; _last = 0;
            _inst = null;
            if (actor == 0) return;
            var (pawn, interp) = ActorOf(actor);
            if (pawn is null || !UEInterpreter.ClassIsA(pawn.Class, "Pawn") || pawn.GetProp("Mesh") is null) return;
            _inst = UEHp3AnimNatives.SkeletalInstanceOf(pawn, interp, "FLipGenLipSync::Start");
            if (_inst is null) return;
            UEName bone = pawn.GetProp("MouthBone") as UEName ?? new UEName("None");
            if (_inst.MatchRefBone(bone) == -1) { _inst = null; return; }
            foreach (var v in Visemes)
            {
                _inst.SetBlendParams(v.Channel, 1f, 0.5f, 0f, bone, 0);
                _inst.PlayAnim(v.Channel, new UEName(v.Anim), 0f, 0f, 0);
                _inst.SetAnimFrame(v.Channel, 0.5f, 0);
                _inst.SetBlendAlpha(v.Channel, 0f);
            }
        }

        // A level travel (UEHp3Audio.Carry): +8 is the mesh instance of the pawn that spoke the line last, a pawn of the level
        // left. LoadMap's Audio->SetViewport(NULL) [HP3 Engine 0x1041c7f0] stopped the sources before this (Stop above ran on
        // that instance), and Start writes +8 afresh before a source reads it again, so the original's pointer is dead here;
        // kept, it held the pawn and its whole level for the session (the USound is the process's).
        internal void LevelLeft() { if (!HP1.Core.UELevelRelease.Hold("lip")) _inst = null; }

        // Original: not exported: FUN_103e7d70 [HP3 0x103e7d70] (FLipGenLipSync vtable +8; ALAudio StopSound)
        public void Stop(double time)
        {
            _start = time; _last = 0;
            if (_inst is null) return;
            foreach (var v in Visemes) _inst.BlendToAlpha(v.Channel, 0f, 0.2f);
        }

        // Original: not exported: FUN_103e7d40 [HP3 0x103e7d40] (vtable +0x14 of both classes; ALAudio Update, a paused source)
        public void Pause(double dt) => _start = dt + _start;

        // Original: not exported: FUN_103eb5f0 [HP3 0x103eb5f0] (FLipGenLipSync vtable +0xc; ALAudio Update, every playing source)
        // t = time - start (double); t - last below 0.033f (as double; NaN too: test ah,1) -> nothing. Else last = t and, with an
        // instance, per viseme UpdateBlendAlpha(ch, (float)(0.8f * GetVisemeWeight(i, (float)t)), 0.2).
        public void Update(double time)
        {
            if (!Step(time, out float t) || _inst is null) return;
            for (int i = 0; i < Visemes.Length; i++) _inst.UpdateBlendAlpha(Visemes[i].Channel, Alpha(i, t), 0.2f);
        }

        // Update's gate (true: +0x14 = t, t as the float the weights read) and one viseme's target alpha; the judge's entries.
        public bool Step(double time, out float t)
        {
            double d = time - _start;
            t = (float)d;
            if (!(d - _last >= (double)0.033f)) return false;
            _last = d;
            return true;
        }
        public float Alpha(int viseme, float t) => (float)((double)0.8f * VisemeWeight(viseme, t));

        // Original: not exported: FUN_103ea1d0 [HP3 0x103ea1d0] (FLipGenLipSync::GetVisemeWeight)
        // Each phoneme weight (stored float) above 0.001 (double; NaN not): sum = (float)(w * Scale + sum), n++. n == 0 -> 0,
        // else (float)(sum / n).
        public float VisemeWeight(int viseme, float t)
        {
            var v = Visemes[viseme];
            float sum = 0f;
            int n = 0;
            foreach (int ph in v.Phonemes)
            {
                float w = PhonemeWeight(t, ph);
                if (!(w > 0.001)) continue;
                sum = (float)((double)w * v.Scale + sum);
                n++;
            }
            return n == 0 ? 0f : (float)((double)sum / n);
        }

        // Original: not exported: FUN_103e8ef0 [HP3 0x103e8ef0] (thunk 0x1030ae61)
        // frame = Clamp(_ftol(Fps * t), 0, Last) (FUN_10344fc0: below 0 -> 0, not below Last -> Last); index = (frame - First)
        // * 26 + phoneme, not below the count -> count - 1; the float there.
        public float PhonemeWeight(float t, int phoneme)
        {
            int f = Ftol((double)Fps * t);   // fild +0x20; fmul dword t
            f = f < 0 ? 0 : f >= Last ? Last : f;
            int i = (f - First) * Phonemes + phoneme;
            if (i >= Weights.Length) i = Weights.Length - 1;
            if (i < 0) throw new NotSupportedException($"FLipGenLipSync {_what}: weight index {i} (frame {f}, first {First}): the original reads before the array");
            return Weights[i];
        }

        // _ftol [HP3 0x105f8858] (fistp qword, then corrected toward zero): truncation. Outside the int range (the low-dword
        // and correction paths) it is not established here: refused.
        int Ftol(double v) => v > -2147483649.0 && v < 2147483648.0 ? (int)v
            : throw new NotSupportedException($"FLipGenLipSync {_what}: _ftol of {v} (outside the int range: not ported)");
    }
}
