// NOT ORIGINAL, render only (D-93 "HP3 display interpolation", phase 3): the cutscene camera's instant moves, so the frontend
// draws no camera between the two shots of a cut. No script, logic or judge reads anything here; nothing here writes game
// state. Source (shipped kwGame.u / HGame.u bytecode, design notes §13):
// a cutscene's FlyTo / TargetFlyTo without a time (KWACTION_FlyTo.SerializeFrom: MoveType MOVE_SNAP) reach
// FlyToDelegate.StartFlyTo with TimeSpan <= 0, whose StateFlyTo.BeginState ForceFinish()es: Controlled.SetLocation(dest) in
// the same tick - the view camera (HPCam, a BaseCam) for FlyTo, its CamTarget (the point StateCutSceneCam.Tick turns the
// camera to) for TargetFlyTo; BaseCam.Transition(t <= 0) (InitTarget without a time) drops the blend from the old view;
// a new ViewActor from PlayerCalcView is a new camera; FOVController.Finish ending an FOV change early (a cutscene's
// "FOV Angle=n" without a time) snaps the hero controller's FovAngle.
using System.Collections.Generic;

namespace HP1.UEScript.Render
{
    public static class UEHp3ViewCut
    {
        static readonly HashSet<UEObject> _snapped = new(ReferenceEqualityComparer.Instance);
        static UEObject _lastView;
        static int _hold;
        static bool _fov;
        // the count of frames whose view is a cut (UE2FinishedFrame.ViewCut copies it)
        public static int Count { get; private set; }

        // A snap of `a` this tick (an observer of the scripts' calls; the original body runs unchanged).
        public static void Snapped(UEObject a) { if (a is not null) _snapped.Add(a); }
        public static void FovSnapped() => _fov = true;

        // After PlayerCalcView of a frame: this frame's view is a cut when the view actor changed or it (or its CamTarget) snapped
        // since the last frame. The frame after a cut counts as one too: the camera's rotation follows the CamTarget in
        // BaseCam's own Tick, which may run before the cutscene action that moved the target (one tick later).
        public static void Resolve(UEObject view)
        {
            bool cut = _fov || _lastView is not null && view is not null && !ReferenceEquals(view, _lastView);
            if (view is not null && _snapped.Count > 0)
                cut |= _snapped.Contains(view) || view.GetProp("CamTarget") is UEObject t && _snapped.Contains(t);
            if (cut) { Count++; _hold = 1; }
            else if (_hold > 0) { Count++; _hold--; }
            _snapped.Clear();
            _fov = false;
            _lastView = view;
        }
    }
}
