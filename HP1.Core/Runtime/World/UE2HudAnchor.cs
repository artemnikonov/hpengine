// NOT ORIGINAL (UEWideScreen; DECISIONS 2026-12-12 "HP3 HUD and loading screen on wide screens", author «Делай по рекомендациям»):
// HP3's HUD script lays its items out in fractions of the canvas (KWHud fScaleX = SizeX / 800, fScaleY = SizeY / 600; HudItem
// positions and sizes in SizeX / SizeY fractions), so on a screen wider than 4:3 the original stretches every item
// horizontally. The port runs the HUD's PostRender on a canvas the width of the centred 4:3 region (UEWideScreen.Region43Width:
// SizeX / 800 = SizeY / 600, one scale from the height) and places what it draws on the whole screen, one group at a time:
// - a group is one call the HUD's PostRender chain (PostRender and its super calls on the HUD) makes - an item's RenderHud,
//   an overlay page's Render, the loading picture's DrawImageAndTip; what the chain draws itself is one group;
// - a group with a tile covering the whole canvas (a full-screen picture: the loading screen, the credits' background) is laid
//   out in the 4:3 region and black bars cover the sides after it, as HP1's and HP2's loading screens;
// - otherwise a tile spanning the canvas's whole width (the cutscene borders) stretches to the screen's width, and the group's
//   other tiles move right by the screen's extra width split in the ratio of the group's free space on its left and right:
//   an item at the left edge stays there, one at the right edge stays at the right edge, a centred one stays centred.
// No class or function is named: the chain is the event's own (UE2PlayerSceneNode calls PostRender), a group is a VM call.
// HP1 and HP2 need none of this: their HUD scripts place items in canvas pixels at the interface scale (D-44), uniform already.
using System;
using System.Collections.Generic;
using HP1.UEScript.Render;

namespace HP1.UEScript
{
    public sealed class UE2HudAnchor
    {
        readonly UEInterpreter _interp;
        readonly UEObject _hud;
        readonly string _event;
        readonly int _depth;              // the index of the event's frame in the interpreter's chain
        readonly int _v, _w, _h;          // the canvas's (region's) width, the screen's width and height, in canvas units
        readonly int _sx, _sy, _s;        // the screen in pixels and the interface scale (NOT ORIGINAL, D-44; UE2Gui.InterfaceScale)
        readonly UE2RenderList _ri;
        bool _open; long _key;
        readonly List<(int Type, object Material, float[] Data, int Count)> _held = new();
        readonly List<(int Batch, int Start, float X1, float Y1, float X2, float Y2)> _tiles = new();
        public int Groups, Pictures;      // what the pass placed (a check reads them)

        UE2HudAnchor(UEInterpreter interp, UEObject hud, string ev, int regionWidth, int screenX, int screenY, int scale, UE2RenderList ri)
        {
            _interp = interp; _hud = hud; _event = ev; _depth = interp.RunDepth; _v = regionWidth; _ri = ri;
            _sx = screenX; _sy = screenY; _s = scale; _w = UE2Gui.Scaled(screenX, scale); _h = UE2Gui.Scaled(screenY, scale);
        }

        // The last pass's counts (the frame's check line).
        public static int LastGroups, LastPictures;

        // The HUD's event `ev` on `canvas` laid out for a screenX x screenY frame wider than 4:3; null (the original's layout) at 4:3
        // or narrower. The canvas's SizeX / ClipX are the region's and its util the anchor's while the event runs; restored after.
        // scale: the interface scale (the canvas is the screen / scale, UE2ScriptCanvas.Update).
        public static IDisposable Enter(UEInterpreter interp, UEObject hud, string ev, UEObject canvas, int screenX, int screenY, int scale, UE2RenderList ri)
        {
            int v = UEWideScreen.Region43Width(UE2Gui.Scaled(screenX, scale), UE2Gui.Scaled(screenY, scale));
            if (v <= 0 || hud is null || canvas is null) return null;
            return new Scope(new UE2HudAnchor(interp, hud, ev, v, screenX, screenY, scale, ri), canvas);
        }

        sealed class Scope : IDisposable
        {
            readonly UE2HudAnchor a; readonly UEObject canvas; readonly object sizeX, clipX; readonly UE2CanvasUtil util, mine;
            public Scope(UE2HudAnchor a, UEObject canvas)
            {
                this.a = a; this.canvas = canvas;
                UE2ScriptCanvas.Flush(canvas);
                sizeX = canvas.GetProp("SizeX"); clipX = canvas.GetProp("ClipX");
                canvas.Props["SizeX"] = a._v; canvas.Props["ClipX"] = (float)a._v;
                mine = new UE2CanvasUtil(a._sx, a._sy, a._ri, scale: a._s) { Anchor = a };
                util = UE2ScriptCanvas.SwapUtil(canvas, mine);
            }
            public void Dispose()
            {
                a.End(mine);
                mine.Flush();
                UE2ScriptCanvas.SwapUtil(canvas, util);
                canvas.Props["SizeX"] = sizeX; canvas.Props["ClipX"] = clipX;
                LastGroups = a.Groups; LastPictures = a.Pictures;
            }
        }

        // The group a draw belongs to: the call number of the first frame above the event's chain, -1 for the chain's own draws.
        long Key()
        {
            int d = _interp.RunDepth, i = _depth;
            while (i < d && _interp.FrameAt(i) is { } f && ReferenceEquals(f.Object, _hud)
                   && string.Equals(f.Func?.Name.ToString(), _event, StringComparison.OrdinalIgnoreCase)) i++;
            return i < d ? _interp.CallAt(i) : -1;
        }

        // Before a tile: a new group ends the open one; the batch open before a group is drawn as it is.
        internal void Enter(UE2CanvasUtil util)
        {
            long k = Key();
            if (_open && k == _key) return;
            End(util);
            util.Flush();
            _open = true; _key = k;
            _held.Clear(); _tiles.Clear();
        }

        // A tile's six vertices from `start` (floats) in the util's open batch.
        internal void Added(int start, float x1, float y1, float x2, float y2)
        {
            if (_open) _tiles.Add((_held.Count, start, x1, y1, x2, y2));
        }

        // The util's Flush inside a group: the batch is held (its material as Flush would draw it) until the group ends.
        internal bool Hold(UE2CanvasUtil util)
        {
            if (!_open) return false;
            _held.Add((util.PrimitiveType, UE2CanvasUtil.CopyOf(util.Material), util.Vertices.ToArray(), util.NumPrimitives));
            return true;
        }

        void End(UE2CanvasUtil util)
        {
            if (!_open) return;
            util.Flush();   // the group's open batch, held
            _open = false;
            Groups++;
            const float eps = 0.5f;
            bool Wide((int, int, float X1, float, float X2, float) t) => Math.Min(t.X1, t.X2) <= eps && Math.Max(t.X1, t.X2) >= _v - eps;
            bool picture = _tiles.Exists(t => Wide(t) && Math.Min(t.Y1, t.Y2) <= eps && Math.Max(t.Y1, t.Y2) >= _h - eps);
            int extra = _w - _v, off = extra / 2;
            float shift = off;
            if (!picture)
            {
                float lo = float.MaxValue, hi = float.MinValue;
                foreach (var t in _tiles)
                    if (!Wide(t)) { lo = Math.Min(lo, Math.Min(t.X1, t.X2)); hi = Math.Max(hi, Math.Max(t.X1, t.X2)); }
                if (lo <= hi)
                {
                    float left = Math.Max(0f, lo), right = Math.Max(0f, _v - hi);
                    shift = left + right > 0f ? MathF.Round(extra * left / (left + right)) : off;
                }
            }
            float stretch = (float)_w / _v;
            foreach (var t in _tiles)
            {
                float[] d = _held[t.Batch].Data;
                bool wide = !picture && Wide(t);
                for (int k = 0; k < 6; k++)
                {
                    int i = t.Start + k * 6;
                    if (i >= d.Length) break;
                    d[i] = wide ? d[i] * stretch : d[i] + shift;
                }
            }
            foreach (var b in _held) util.Emit(b.Type, b.Material, b.Data, b.Count);
            _held.Clear(); _tiles.Clear();
            if (picture)
            {
                Pictures++;
                UE2ScriptCanvas.DrawRegionBars(_ri, _sx, _sy, off * _s, _v * _s);
            }
        }
    }
}
