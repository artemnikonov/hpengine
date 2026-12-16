// NOT ORIGINAL (UEWideScreen; DECISIONS 2026-12-12 "HP3 display: Hor+, 4:3 GUI region, movies with bars, desktop size"):
// HP3's GUI pages are laid out over the whole viewport in the original (UGUIComponent::Actual* scale by Viewports(0).SizeX /
// SizeY), so a screen wider than 4:3 stretches them. The port lays the GUI out in the centred 4:3 region (the GUI's width is
// UEWideScreen.Region43Width, UE2Gui.GuiSize), and while a page is open the frame's canvas passes (the interactions and
// myHUD's PostRender, whose KWHud.fScaleX the folio pages read) draw into that region; black bars cover the sides after the
// GUI. The same improvement as HP1/HP2's 4:3 console region (UEWorldFrameProducer.SetConsoleRegion).
using System;
using System.Collections.Generic;
using HP1.UEScript.Render;

namespace HP1.UEScript
{
    public readonly struct UE2GuiRegion
    {
        // Width: the region's width in canvas units (0: no region this frame); OffsetX: its left edge on the screen in pixels;
        // Scale: the interface scale (NOT ORIGINAL, D-44 Interface Size, UE2Gui.InterfaceScale; 1 = none).
        public readonly int Width, OffsetX, ScreenX, ScreenY, Scale;
        UE2GuiRegion(int width, int offsetX, int screenX, int screenY, int scale) { Width = width; OffsetX = offsetX; ScreenX = screenX; ScreenY = screenY; Scale = scale; }
        public bool Active => Width > 0;

        // The region of a screenX x screenY frame at the interface scale: active when UE2Gui.GuiRegionOn (the product), the
        // screen is wider than 4:3 and a visible native-events GUI controller of the master (what MasterProcessPostRender draws)
        // has a page open.
        public static UE2GuiRegion Of(UEObject master, int screenX, int screenY, int scale = 1)
        {
            int w = UE2Gui.GuiRegionWidth(UE2Gui.Scaled(screenX, scale), UE2Gui.Scaled(screenY, scale));
            return w > 0 && master is not null && MenuOpen(master) ? new UE2GuiRegion(w, (screenX - w * scale) / 2, screenX, screenY, scale)
                : new UE2GuiRegion(0, 0, screenX, screenY, scale);
        }

        static bool MenuOpen(UEObject master)
        {
            if (master.GetProp("GlobalInteractions") is not List<object> g) return false;
            foreach (object o in g)
                if (o is UEObject it && UEInterpreter.ClassIsA(it.Class, "GUIController") && UEValue.ToBool(it.GetProp("bNativeEvents"))
                    && UEValue.ToBool(it.GetProp("bVisible")) && it.GetProp("MenuStack") is List<object> { Count: > 0 })
                    return true;
            return false;
        }

        // The canvas pass in the region: the canvas's util flushed, the canvas SizeX / ClipX the region's width, its util one with
        // the region's origin, the viewport's windows mouse in region canvas units; all restored (the region's util flushed)
        // after. Without a region but at an interface scale above 1 only the windows mouse is in canvas units.
        public IDisposable Enter(UEObject canvas, UE2RenderList ri) => Active || Scale > 1 ? new Scope(this, canvas, ri) : null;

        public void DrawBars(UE2RenderList ri) { if (Active) UE2ScriptCanvas.DrawRegionBars(ri, ScreenX, ScreenY, OffsetX, Width * Scale); }

        sealed class Scope : IDisposable
        {
            readonly UEObject canvas, vp; readonly object sizeX, clipX, mouseX, mouseY; readonly UE2CanvasUtil util, mine;
            public Scope(UE2GuiRegion r, UEObject canvas, UE2RenderList ri)
            {
                this.canvas = canvas;
                if (r.Active)
                {
                    UE2ScriptCanvas.Flush(canvas);
                    sizeX = canvas.GetProp("SizeX"); clipX = canvas.GetProp("ClipX");
                    canvas.Props["SizeX"] = r.Width; canvas.Props["ClipX"] = (float)r.Width;
                    mine = new UE2CanvasUtil(r.ScreenX, r.ScreenY, ri, originX: r.OffsetX, scale: r.Scale);
                    util = UE2ScriptCanvas.SwapUtil(canvas, mine);
                }
                vp = canvas.GetProp("Viewport") as UEObject;
                mouseX = vp?.GetProp("WindowsMouseX"); mouseY = vp?.GetProp("WindowsMouseY");
                if (vp is not null && mouseX is not null) vp.Props["WindowsMouseX"] = (UEValue.AsFloat(mouseX) - r.OffsetX) / r.Scale;
                if (vp is not null && mouseY is not null && r.Scale > 1) vp.Props["WindowsMouseY"] = UEValue.AsFloat(mouseY) / r.Scale;
            }
            public void Dispose()
            {
                if (mine is not null)
                {
                    mine.Flush();
                    UE2ScriptCanvas.SwapUtil(canvas, util);
                    canvas.Props["SizeX"] = sizeX; canvas.Props["ClipX"] = clipX;
                }
                if (vp is not null && mouseX is not null) vp.Props["WindowsMouseX"] = mouseX;
                if (vp is not null && mouseY is not null) vp.Props["WindowsMouseY"] = mouseY;
            }
        }
    }
}
