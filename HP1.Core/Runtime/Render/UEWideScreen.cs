// The port's wide-screen presentation, one owner for HP1, HP2 and HP3 (NOT ORIGINAL; author decisions: DECISIONS.md
// 2026-09-29 "wide screens: Hor+" and "menu backgrounds on wide screens: 4:3 centred with black side bars", 2026-12-12 "HP3
// gets the same display behaviour"; improvements list audit/DEFERRED_DEBT_2026-10-04.md "Hor+ on wide screens", "4:3 console
// region"). The originals keep FovAngle horizontal over the whole width (UE1 URender::ComputeRenderSize, UE2 FSceneNode) and
// lay their menus out over the whole canvas; the port keeps the 4:3 vertical view and the menus' 4:3 proportions.
using System;

namespace HP1.UEScript
{
    public static class UEWideScreen
    {
        // Hor+: the horizontal FOV of a w x h frame that keeps the vertical FOV a 4:3 frame of horizontal FOV `fov` has.
        // A frame of 4:3 or narrower, or a FOV outside (0, 180), keeps `fov` unchanged.
        public static float HorPlusFov(float fov, int w, int h)
        {
            if (!(fov > 0f) || !(fov < 180f) || h <= 0 || (long)w * 3 <= (long)h * 4) return fov;
            double t = Math.Tan(fov * 0.5 * Math.PI / 180.0) * (w * 3.0) / (h * 4.0);
            return (float)(2.0 * Math.Atan(t) * 180.0 / Math.PI);
        }

        // The width of the centred 4:3 region of a w x h screen wider than 4:3 (h * 4 / 3, integer); 0 for 4:3 or narrower.
        public static int Region43Width(int w, int h) => (long)w * 3 > (long)h * 4 ? h * 4 / 3 : 0;
    }
}
