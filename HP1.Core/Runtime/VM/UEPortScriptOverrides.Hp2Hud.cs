using System;

namespace HP1.UEScript
{
    // HP2 HUD scale (DECISIONS 2026-12-18 "HP2 HUD scale", author «Делай Cc, но поправь раскладку на «Меньше»»; NOT ORIGINAL,
    // improvements list). The shipped HUD lays its items out in a 640 x 480 frame scaled by the canvas WIDTH:
    // HudItemManager.GetScaleFactor(Canvas) = SizeX / 640, StatusGroup.GetScaleFactor(nCanvasSizeX) = nCanvasSizeX / 640,
    // Canvas.GetHudScaleFactor() = SizeX / 640, positions and sizes multiplied by it. On a canvas wider than 4:3 the frame is
    // taller than the canvas (the duel's spell column runs over the enemy bar, as in the original at any wide mode), and under
    // Interface Size (D-44: the canvas is screen / s) the scale cancels the step (icons are screenW / 640 px per texel at every
    // step). The port:
    // 1. scale f = min(canvas height, the Standard step's canvas height) / 480: from the height (at 4:3 the shipped value),
    //    following Smaller, never above Standard (a larger HUD than Standard's fills the 4:3 height and overlaps again);
    // 2. the frame (640 f x 480 f) is smaller than the canvas on a wide screen and at Smaller; the script places most items
    //    from the canvas's edges (SizeX - k f, SizeY - k f, SizeX / 2) or from the top-left corner (k f, small k), which keep
    //    their places. The items it places at frame coordinates far from the top-left corner are moved by the canvas's extra
    //    width / height, so each keeps its place next to the items it is laid out with (the same corner as at 4:3):
    //    the duel's spell column (SpellSelector, y 175..379 of 480, above the bottom-anchored enemy bar: bottom-left);
    //    the Quidditch score (QuidScoreManager.DrawQuidScore, x 520 / 578 of 640), the stars (StatusGroupStars, x 490) and
    //    the wizard cards (StatusGroupWizardCards, x 416), beside the house points at the right edge (top-right).
    //    Every other frame position is near the top-left corner (x <= 25, y <= 290 on the left: bolts, beans, locks, Quidditch
    //    gear, magic strength, muggle meter) and keeps it.
    // At 4:3 Standard / Larger the frame is the canvas: the shipped layout, the extra is 0.
    public static partial class UEPortScriptOverrides
    {
        // The HUD scale for a canvas `canvasY` rows high (1. above).
        static float Hp2HudScale(UEInterpreter interp, int canvasY)
        {
            int standard = (interp.Natives as UENativesCore)?.FrameProducer?.StandardCanvasY ?? canvasY;
            return Math.Min(canvasY, standard > 0 ? standard : canvasY) / 480f;
        }

        // The canvas's extra width / height over the frame (2. above), whole canvas units.
        static int Hp2HudExtra(int canvasSize, int frameSize, float scale) => Math.Max(0, (int)MathF.Round(canvasSize - frameSize * scale));

        static int CanvasInt(UEObject canvas, string prop) => UEInterpreter.ToInt(canvas.GetProp(prop));

        // HudItemManager.GetScaleFactor(Canvas Canvas): Canvas.SizeX / 640 in the original.
        static object Hp2HudItemScale(UEInterpreter interp, UEObject self, object[] args, Func<object> original)
        {
            Hp2HudBranch("hud_item_scale");
            return args is { Length: > 0 } && args[0] is UEObject c ? Hp2HudScale(interp, CanvasInt(c, "SizeY")) : original();
        }

        // Canvas.GetHudScaleFactor(): SizeX / 640 in the original (CountdownTimerManager, VendorManager).
        static object Hp2CanvasHudScale(UEInterpreter interp, UEObject self, object[] args, Func<object> original)
        {
            Hp2HudBranch("canvas_hud_scale");
            return Hp2HudScale(interp, CanvasInt(self, "SizeY"));
        }

        // StatusGroup.GetScaleFactor(int nCanvasSizeX): nCanvasSizeX / 640 in the original. The height is the status manager's
        // nCanvasSizeY (StatusManager.RenderHudItemManager stores the canvas's SizeX / SizeY every frame, before its groups draw);
        // before the first HUD frame (0) the frame producer's canvas.
        static object Hp2StatusGroupScale(UEInterpreter interp, UEObject self, object[] args, Func<object> original)
        {
            Hp2HudBranch("status_group_scale");
            int y = self.GetProp("smParent") is UEObject sm ? UEInterpreter.ToInt(sm.GetProp("nCanvasSizeY")) : 0;
            if (y <= 0) y = (interp.Natives as UENativesCore)?.FrameProducer?.ViewportY ?? 0;
            return y > 0 ? Hp2HudScale(interp, y) : original();
        }

        // SpellSelector.RenderHudItemManager: the column drawn with the canvas origin moved down by the extra height (bottom-left).
        static object Hp2SpellColumn(UEInterpreter interp, UEObject self, object[] args, Func<object> original)
        {
            if (args is not { Length: > 0 } || args[0] is not UEObject c) return original();
            int extra = Hp2HudExtra(CanvasInt(c, "SizeY"), 480, Hp2HudScale(interp, CanvasInt(c, "SizeY")));
            Hp2HudBranch(extra > 0 ? "spell_column_moved" : "spell_column_in_place");
            return Hp2WithOrigin(c, "OrgY", extra, original);
        }

        // QuidScoreManager.DrawQuidScore(Canvas Canvas): the two score icons drawn with the origin moved right by the extra width.
        static object Hp2QuidScore(UEInterpreter interp, UEObject self, object[] args, Func<object> original)
        {
            if (args is not { Length: > 0 } || args[0] is not UEObject c) return original();
            int extra = Hp2HudExtra(CanvasInt(c, "SizeX"), 640, Hp2HudScale(interp, CanvasInt(c, "SizeY")));
            Hp2HudBranch(extra > 0 ? "quid_score_moved" : "quid_score_in_place");
            return Hp2WithOrigin(c, "OrgX", extra, original);
        }

        // StatusGroupStars / StatusGroupWizardCards.GetGroupFinalXY_2(bMenuMode, nCanvasSizeX, nCanvasSizeY, nIconWidth,
        // nIconHeight, out nOutX, out nOutY): the group's place, read by its draw, its fly-in origin and the items flying to it;
        // nOutX moved right by the extra width.
        static object Hp2StatusGroupRight(UEInterpreter interp, UEObject self, object[] args, Func<object> original)
        {
            object r = original();
            if (args is { Length: > 5 })
            {
                int sizeX = UEInterpreter.ToInt(args[1]), sizeY = UEInterpreter.ToInt(args[2]);
                int extra = sizeY > 0 ? Hp2HudExtra(sizeX, 640, Hp2HudScale(interp, sizeY)) : 0;
                Hp2HudBranch(extra > 0 ? "status_group_moved" : "status_group_in_place");
                if (extra > 0) args[5] = UEInterpreter.ToInt(args[5]) + extra;
            }
            return r;
        }

        static object Hp2WithOrigin(UEObject canvas, string prop, int extra, Func<object> original)
        {
            if (extra <= 0) return original();
            object saved = canvas.GetProp(prop);
            canvas.Props[prop] = UEInterpreter.AsFloat(saved) + extra;
            try { return original(); }
            finally { canvas.Props[prop] = saved; }
        }

        // The branches the overrides took, counted only while a check asks (runtime_poc HeadlessHp2Improvements, hp2impr hud_scale).
        public static System.Collections.Concurrent.ConcurrentDictionary<string, int> Hp2HudBranches;
        static void Hp2HudBranch(string name) => Hp2HudBranches?.AddOrUpdate(name, 1, (_, n) => n + 1);
    }
}
