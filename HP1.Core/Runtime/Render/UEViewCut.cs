// NOT ORIGINAL, render only (DECISIONS 2026-12-23 "HP1/HP2 view cut marker"): the fact "this frame's view is a cut", so the
// frontend's display interpolation draws no view between the two shots. The original draws one frame per tick and has no
// such notion. No script, logic, digest or judge reads anything here, and nothing here writes game state.
//
// HP3 has its own (UEHp3ViewCut: its cutscene camera is another script system).
//
// WHAT A CUT IS. In both games the camera is an actor (HP1 HPBase.BaseCam, HP2 hgame.BaseCam; Harry.PlayerCalcView returns
// ViewTarget's Location and Rotation), and the scripts place actors with the natives SetLocation (267) and SetRotation (299)
// both for cuts and for motion: HP2's camera is moved ONLY by SetLocation, every tick (BaseCam.UpdatePosition), and HP1's
// camera turns by SetRotation every tick (BaseCam.Standardstate.Tick). The native cannot tell the two apart; the script
// function that calls it can. So every script function of the shipped bytecode that places the view actor, the camera's
// look-at target or the player is listed below as one of two kinds, read from the bytecode (HP1 extracted/Scripts and
// --dumpfunc; HP2 --hp2-script-text):
//   Cut     the function places the actor once: a cutscene command (HP1 CutScene.handleCast / CutScriptII.handleActor
//           "goto"; HP2 Actor.CutCommand "Teleport", HPawn.CutCommand_FlyTo without a time: MoveType SNAP), a camera mode's
//           start (HP1 BaseCam.CutState.BeginState, HP2 BaseCam.InitPosition / InitRotation), a restore, a teleporter;
//   Driver  the function runs every tick and moves the actor by that tick's step (HP2 BaseCam.UpdatePosition,
//           FlyToController.DoingTheFlyTo.Tick; HP1 BaseCam.GeneralStationaryModeCamera).
// A function in neither list that places the view, its target or the player is UNLISTED: counted, named in the log, and not
// a cut (the frontend's distance and angle thresholds still catch a large jump). Physics and Move / MoveSmooth are motion.
//
// A frame's view is a cut when, since the previous frame:
//   - PlayerCalcView's view actor changed; or
//   - a Cut function placed the view actor; or
//   - the camera's own driver placed the view for the first time after a Cut function had placed the view, the camera's
//     target (HP2 BaseCam.CamTarget) or the actor the camera follows (HP1: the player; HP2: the actor the target is attached
//     to, once the target's driver has moved the target to it). Both cameras recompute the view from those every tick -
//     HP2 UpdateRotation: rCurrRotation = Rotator(CamTarget.Location - Location) with bSyncRotationWithTarget,
//     UpdatePosition from CamTarget.Location; HP1 Standardstate.Tick: SetRotation(Rotator(tpoint - Location)) - so the
//     driver's first run after such a placement (the camera's own class's driver, not another actor's that moves the
//     camera, e.g. HP2 FlyToController) is the camera's answer to it and belongs to the cut. Whether that run is in
//     the placement's own tick or the next depends on the actors' tick order, which is why the ORDER of the two native
//     calls is recorded, not the tick: a driver that already ran after the placement owes nothing, and an answer that has
//     not come by the end of the next frame is not owed (the camera's state places nothing by a native: HP1 CutState
//     moves by MoveSmooth). HP2's InitPosition / InitRotation (Hp2CutOwn) set the driver's own state with the placement
//     (vCurrPosition = vDestPosition, rCurrRotation = rDestRotation), so the driver goes on from it: no answer owed; or
//   - HP1: Standardstate.Tick aimed the camera for the first time after the camera's script state became Standardstate
//     (it sets the rotation outright from the player's place: SetRotation(Rotator(tpoint - Location)); the states before
//     it turned the camera their own way).
// NOT a cut by itself: a change of the camera's script state (HP2's states place the camera in BeginState through
// InitPosition / InitRotation, which are Cut functions; a state that places nothing leaves the view where it was), a
// placement of the target or the followed actor that the camera has not answered yet, the tick after a cut.
// (Until 2026-12-24 a state change and "the tick after" were cuts by themselves: they marked ticks where the view did not
// move or moved as on the ticks around - HP1 Standardstate -> CutState, HP2 the tick after a placement the camera had
// already answered. tools/view_cut_check.py free lists every mark with the view's step on it and around it.)
//
// LEFT UNMARKED, blended as before the marker (the frontend's thresholds still cut a large jump), because the source does
// not tell them from motion: HP2 BaseCam.UpdatePosition's CheckCollisionWithWorld pulling the camera in front of a wall
// in one tick; the first run of an HP1 driver other than Standardstate.Tick after a state change (RotateAroundHarry.Tick
// SetLocation(CurrentVector), QuidditchStateRot.PositionCamera SetRotation(LocRot)); a view change made only by property
// writes the camera's Tick follows.
//
// THE FIELD OF VIEW. HP1's game packages never write FovAngle (only Engine.PlayerPawn's zoom console commands do). In HP2
// it has two writers, both of hgame.FOVController ("BaseCam FOV Angle=n [Time=t]"): stateUpdateFOV.Tick, the timed
// change's step, and Finish, which sets FovAngle = FOVEnd at once and destroys the controller. Finish is a cut when it ends
// the change early: no time (FOVTime 0: the first Tick finishes), a cutscene bypass, a newer controller
// (DestroyAllFOVControllers) - not as the last step of a timed change (CurTime > FOVTime > 0). The same rule as HP3's
// (UEPortScriptOverrides.Hp3ViewCutFov); seen here at Finish's own Destroy() call, native 279.
using System;
using System.Collections.Generic;
using UELib.Core;

namespace HP1.UEScript.Render
{
    public sealed class UEViewCut
    {
        enum Kind : byte { Unlisted, Cut, CutOwn, Driver, Aim }
        const string Hp2FovFinish = "FOVController.Finish";

        static readonly string[] Hp1Cut =
        {
            "BaseCam.CutState.BeginState",      // SetLocation(PositionActor.Location): the camera enters a cutscene at its shot
            "BaseCam.RestoreStateWithoutPop",   // bRestorePostion: the saved place and rotation
            "BaseCam.exitCutCamera",            // preCutLocation / preCutRotation
            "CutScene.handleCast",              // command 1 (goto): actorName.SetLocation(Target.Location), the camera's SetRotation(newHeading)
            "CutScriptII.handleActor",          // the same command of the second cutscene interpreter
            "SpellLearnTrigger.Trigger",        // the lesson's shot: Cam.SetLocation / Cam.SetRotation
            "SpellLearnTrigger.Judge",          // state code: Cam.SetLocation back to the lesson's shot
            "SpellLearnTrigger.Template",
            "QuidCam.cut",                      // state code: SetRotation / SetLocation(forcelocation)
            "baseHarry.GotoShortcut",           // the debug warp: Harry and the camera
            "baseHarry.CutMovingTo",            // state code: gave up walking, SetLocation(CutWalkDest.Location)
            "baseHarry.CutMovingTo.PlayerTick", // the walk's timeout: SetLocation(CutWalkDest.Location)
            "BroomHarry.FlyOnPath",             // onto the path's first point
            "Teleporter.Accept",
            "GameInfo.RestartPlayer",
            "InterpolationManager.InstantMove", // to a path's first point (Init with bJumpToStart) or across bInstantNextPath
            "Pawn.ClientSetLocation",           // its callers place once: InstantMove, RestartPlayer, WarpZoneInfo.ActorEntered
        };
        static readonly string[] Hp1Driver =
        {
            "BaseCam.GeneralStationaryModeCamera",        // SetLocation(TrackingPoint + Location), at most 300 uu/s
            "BaseCam.RotateAroundHarry.Tick",
            "BaseCam.QuidditchStateRot.PositionCamera",
            "BaseCam.Standardstate.Tick",                 // SetRotation(Rotator(tpoint - Location)) every tick
            "QuidCam.Tick",
            "baseProps.Tick",                             // the levitated object lifts the camera 3 uu a tick
            "Harry.UpdateRotation",                       // ViewTarget.SetRotation(NewRotation): the mouse
            "Harry.UpdateRotationToTarget",
            "PlayerPawn.UpdateRotation",
            "BroomHarry.PlayerWalking.UpdateRotation",
        };
        // HP2 Cut functions that set the camera's driver state with the placement (InitPosition: vCurrPosition = vDestPosition;
        // InitRotation: rCurrRotation = rDestRotation = Rot): the driver goes on from there, so its next run is no answer.
        static readonly string[] Hp2CutOwn = { "BaseCam.InitPosition", "BaseCam.InitRotation" };
        // The one HP1 driver that sets the view outright from other actors' places, with no easing: Standardstate.Tick's
        // SetRotation(Rotator(tpoint - Location)). Every other HP1 camera state turns by DesiredRotation and the rotation
        // physics. Its first run after the camera was in another state is a jump of the view (a Driver all the same).
        static readonly string[] Hp1Aim = { "BaseCam.Standardstate.Tick" };
        const string Hp1AimState = "Standardstate";
        static readonly string[] Hp2Cut =
        {
            "Actor.SetLocation2",                         // its callers place once: CutCommand "Teleport", CutCommand_FlyTo SNAP, CutBypass, WalkTo's end
            "HPawn.CutCommand_FlyTo",                     // bFastFlag: SetLocation(A.Location)
            "Pawn.CutCommand_FollowSpline",               // onto the spline's first point
            "Pawn.GlobalCutBypass",
            "BaseCam.StateCutSceneCam.BeginState",        // CamTarget.SetLocation: the target leaves the actor it was attached to
            "BaseCamTarget.SetAttachedToByCutName",       // "target attachedto=": the target jumps to the named actor
            "BaseCamTarget.SetAttachedToByName",
            "QuidditchDirector.SetCameraTargetToFollowSnitch",
            "BroomHarry.CutCommand_FlyOnPath",
            "BroomHarry.FlyOnPath",
            "FlyingCarHarry.Possess",
            "harry.GotoLocation",
            "harry.GotoShortcut",
            "harry.TravelPostAccept",
            "harry.stateDead.FindFaintLocation",
            "Teleporter.Accept",
            "GameInfo.RestartPlayer",
            "InterpolationManager.InstantMove", // to a path's first point (Init with bJumpToStart) or across bInstantNextPath
            "Pawn.ClientSetLocation",           // its callers place once: InstantMove, RestartPlayer, WarpZoneInfo.ActorEntered
        };
        static readonly string[] Hp2Driver =
        {
            "BaseCam.UpdatePosition",                     // vCurrPosition += (vDestPosition - vCurrPosition) * step; SetLocation(vCurrPosition)
            "BaseCam.SetFinalRotation",
            "BaseCam.StateFreeCam.Tick",
            "BaseCamTarget.UpdateOrientation",            // the target follows the actor it is attached to
            "BaseCamTarget.SetNewRotation",
            "FlyToController.DoingTheFlyTo.Tick",         // the timed FlyTo's step; with no time it keeps the place CutCommand_FlyTo set
            "FlyingCarHarry.PlayerWalking.UpdateRotation",
            "QuidditchDirector.SetSeekersToFollowSnitch",
            "PlayerPawn.UpdateRotation",
            "BroomHarry.PlayerWalking.UpdateRotation",
            "harry.UpdateRotationToTarget",
        };

        readonly Dictionary<string, Kind> _table = new(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<UStruct, Kind> _kind = new(ReferenceEqualityComparer.Instance);
        readonly Dictionary<UStruct, string> _path = new(ReferenceEqualityComparer.Instance), _owner = new(ReferenceEqualityComparer.Instance);
        // Since the last frame, in the order they happened (_seq). Key: actor id * 2 + (1: its location was set, 0: its
        // rotation) -> the function and when; for the drivers: actor id -> when it was last placed by one.
        readonly Dictionary<long, (UStruct By, long At)> _cut = new();
        readonly Dictionary<long, UStruct> _unlisted = new();
        readonly Dictionary<int, long> _driver = new(), _aim = new();
        long _seq;
        int _lastView = -1;
        string _lastState;
        // A Cut function placed the view, its target, the target's actor or the player at _pending (a _seq), and the view's
        // own driver has not placed the view since: the driver's next placement is the camera's answer to it.
        long _pending = -1;
        int _pendingAge, _pendingTargetAge, _pendingAimAge;   // frames resolved since it was set; dropped after the next frame
        long _pendingTarget = -1; int _pendingTargetId;   // HP2: a Cut function placed the actor the target is attached to; the target has not followed yet
        string _pendingWhy;
        // HP1: the view's script state changed and BaseCam.Standardstate.Tick has not aimed the camera since
        bool _pendingAim;
        string _pendingAimWhy;
        readonly bool _hp2;
        string _fov;   // set by a FOVController.Finish that ended its change early, since the last frame

        // the count of frames whose view is a cut (CameraSnapshot.Cut copies it)
        public int Count { get; private set; }
        // placements of the view, its target or the player by a function in neither list
        public int Unlisted { get; private set; }
        // HP1_VIEWCUT_LOG=1 or 2 (a check's switch): every cut frame with what made it, and every unlisted placement
        public static readonly bool Log = Environment.GetEnvironmentVariable("HP1_VIEWCUT_LOG") is "1" or "2";
        // HP1_VIEWCUT_OFF=1 (the check's mutant): no frame is marked; the log still names the cuts
        static readonly bool Off = Environment.GetEnvironmentVariable("HP1_VIEWCUT_OFF") == "1";
        string _why;
        readonly List<string> _placedLog = new();   // the check's log: every actor a Cut function moved since the last frame

        public UEViewCut()
        {
            bool hp2 = _hp2 = UEGameProfile.Current.Game == UEEdition.Game.HP2;
            foreach (string s in hp2 ? Hp2Cut : Hp1Cut) _table[s] = Kind.Cut;
            foreach (string s in hp2 ? Hp2Driver : Hp1Driver) _table[s] = Kind.Driver;
            if (hp2) foreach (string s in Hp2CutOwn) _table[s] = Kind.CutOwn;
            else foreach (string s in Hp1Aim) _table[s] = Kind.Aim;
        }

        // Class.Function, Class.State.Function or Class.State (state code)
        string PathOf(UStruct s)
        {
            if (_path.TryGetValue(s, out string p)) return p;
            p = s.Name.ToString();
            for (UELib.Core.UObject o = s.Outer; o is UStruct; o = o.Outer) p = o.Name + "." + p;
            return _path[s] = p;
        }

        // the class whose code `s` is
        string OwnerOf(UStruct s)
        {
            if (_owner.TryGetValue(s, out string n)) return n;
            UELib.Core.UObject o = s;
            while (o.Outer is UStruct) o = o.Outer;
            return _owner[s] = o.Name.ToString();
        }

        // Natives 267 / 299 placed `actor`; `caller` is the script function (or state code) that called the native.
        public void ScriptSet(UEObject actor, UStruct caller, bool location)
        {
            if (actor is null || caller is null) return;
            if (!_kind.TryGetValue(caller, out Kind k)) _kind[caller] = k = _table.TryGetValue(PathOf(caller), out Kind t) ? t : Kind.Unlisted;
            long at = ++_seq;
            if (k is Kind.Driver or Kind.Aim)
            {
                // Only the actor's own class's driver is its answer (BaseCam.SetFinalRotation on the camera), not another
                // actor's that moves it (HP2 FlyToController.DoingTheFlyTo.Tick flying the camera: H.SetLocation).
                if (!UEInterpreter.ClassIsA(actor.Class, OwnerOf(caller))) return;
                _driver[actor.ObjectId] = at;
                if (k == Kind.Aim) _aim[actor.ObjectId] = at;
                return;
            }
            long key = actor.ObjectId * 2L + (location ? 1 : 0);
            if (k == Kind.Unlisted) _unlisted[key] = caller; else _cut[key] = (caller, k == Kind.Cut ? at : 0);
            if (Log && k != Kind.Unlisted && location) _placedLog.Add($"{actor.Class?.Name}#{actor.ObjectId} by {PathOf(caller)}");
        }

        // Native 279 (Destroy) of `actor`, called by the script function `caller`.
        public void ScriptDestroy(UEObject actor, UStruct caller)
        {
            if (!_hp2 || actor is null || caller is null || caller.Name.ToString() != "Finish") return;
            if (!string.Equals(PathOf(caller), Hp2FovFinish, StringComparison.OrdinalIgnoreCase)) return;
            float time = actor.GetF("FOVTime"), cur = actor.GetF("CurTime");
            if (!(time > 0f) || cur < time) _fov = $"FOV set at once by {Hp2FovFinish}, FOVTime {time:0.###}, CurTime {cur:0.###}";
        }

        // After PlayerCalcView of a frame: the frame's cut count. tick: for the log.
        public int Resolve(UEObject view, UEObject player, int tick)
        {
            int viewId = view?.ObjectId ?? -1;
            bool cut = false;
            _why = null;
            string state = view?.CurrentStateName;
            if (_lastView >= 0 && viewId >= 0 && viewId != _lastView)
            {
                cut = true; _why = "view actor";
                _pending = _pendingTarget = -1; _pendingAim = false;   // another camera: nothing is owed by this one
            }
            else if (!_hp2 && viewId >= 0 && viewId == _lastView && !string.Equals(state, _lastState, StringComparison.OrdinalIgnoreCase)
                && string.Equals(state, Hp1AimState, StringComparison.OrdinalIgnoreCase))
            {
                _pendingAim = true; _pendingAimAge = 0;
                if (Log) _pendingAimWhy = $"view state {_lastState} -> {state}";
            }
            if (view is not null)
            {
                long placed = -1;
                if (_cut.Count > 0 || _unlisted.Count > 0)
                {
                    string before = _why;
                    long v = Math.Max(Placed(view, true, "view"), Placed(view, false, "view"));
                    if (v >= 0) cut = true;   // also 0: a placement that owes no answer is a cut all the same
                    placed = v;
                    string viewWhy = _why; _why = null;
                    UEObject target = view.GetProp("CamTarget") as UEObject;
                    if (target is not null) placed = Math.Max(placed, Math.Max(Placed(target, true, "target"), Placed(target, false, "target")));
                    // The actor the camera follows. HP1: the player (BaseCam.Standardstate.Tick aims at him). HP2: the actor the
                    // target is attached to (BaseCamTarget.UpdateOrientation moves the target to it every tick; in play that is
                    // the player) - any game actor, so only a Cut function's placement of it counts, its other movers are not
                    // judged; the camera answers only after the target has followed it.
                    UEObject followed = _hp2 ? target?.GetProp("aAttachedTo") as UEObject : player;
                    if (followed is not null && !ReferenceEquals(followed, view))
                    {
                        long f = Placed(followed, true, _hp2 ? "target's actor" : "player", judgeUnlisted: !_hp2);
                        if (f >= 0) { if (_hp2) { _pendingTarget = f; _pendingTargetId = target.ObjectId; _pendingTargetAge = 0; } else placed = Math.Max(placed, f); }
                    }
                    string others = _why; _why = viewWhy ?? before;
                    if (placed > 0)
                    {
                        _pending = placed; _pendingAge = 0;
                        if (Log) _pendingWhy = viewWhy is null ? others : others is null ? viewWhy : viewWhy + ", " + others;
                    }
                }
                // HP2: the target's own driver moved it to the placed actor: now the camera owes its answer
                if (_pendingTarget >= 0 && _driver.TryGetValue(_pendingTargetId, out long followedAt) && followedAt > _pendingTarget)
                {
                    if (followedAt > _pending) { _pending = followedAt; _pendingAge = 0; if (Log) _pendingWhy = "the target followed its placed actor"; }
                    _pendingTarget = -1;
                }
                // the camera's own answer: its driver placed the view after the placement it had not followed yet
                if (_pending >= 0 && _driver.TryGetValue(viewId, out long drove) && drove > _pending)
                {
                    cut = true;
                    if (Log) _why = (_why is null ? "" : _why + ", ") + (placed > 0 && _why is not null ? "followed by the camera's own placement" : $"the camera's first own placement after ({_pendingWhy})");
                    _pending = -1;
                }
                if (_pendingAim && _aim.ContainsKey(viewId))
                {
                    cut = true; _pendingAim = false;
                    if (Log) _why = (_why is null ? "" : _why + ", ") + $"the camera's first aim after ({_pendingAimWhy})";
                }
            }
            // The camera and its target run their Tick once a frame: an answer comes in the placement's frame (they ticked after
            // it) or in the next one (they had ticked before it). A state that does not place the view by a native owes nothing.
            if (_pending >= 0 && _pendingAge++ > 0) _pending = -1;
            if (_pendingTarget >= 0 && _pendingTargetAge++ > 0) _pendingTarget = -1;
            if (_pendingAim && _pendingAimAge++ > 0) _pendingAim = false;
            if (_fov is not null) { cut = true; _why = (_why is null ? "" : _why + ", ") + _fov; _fov = null; }
            _cut.Clear(); _unlisted.Clear(); _driver.Clear(); _aim.Clear();
            _lastView = viewId; _lastState = state;
            if (Log && _placedLog.Count > 0)
            {
                Console.WriteLine($"[ViewCut] core: tick {tick} placed: {string.Join("; ", _placedLog)}");
                _placedLog.Clear();
            }
            if (cut)
            {
                if (!Off) Count++;
                if (Log) Console.WriteLine($"[ViewCut] core: tick {tick} cut ({_why}){(Off ? " NOT RAISED" : "")}");
            }
            return Count;
        }

        // When a Cut function placed `a` since the last frame (-1: it did not; 0: one that owes no answer, Hp2CutOwn).
        long Placed(UEObject a, bool location, string role, bool judgeUnlisted = true)
        {
            long key = a.ObjectId * 2L + (location ? 1 : 0);
            if (judgeUnlisted && _unlisted.TryGetValue(key, out UStruct by))
            {
                Unlisted++;
                if (Log || Unlisted <= 20) Console.WriteLine($"[ViewCut] unlisted placement ({(location ? "SetLocation" : "SetRotation")}) of {a.Class?.Name} by {PathOf(by)}");
            }
            if (!_cut.TryGetValue(key, out var site)) return -1;
            if (Log) _why = (_why is null ? "" : _why + ", ") + $"{role} {(location ? "SetLocation" : "SetRotation")} by {PathOf(site.By)}";
            return site.At;
        }
    }
}
