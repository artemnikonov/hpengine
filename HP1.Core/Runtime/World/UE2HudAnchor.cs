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
// - Interface Size (DECISIONS 2026-12-18 "HP2 HUD scale", the same rule for HP3, author «Делай Cc ... Same rule for HP3's HUD
//   icons»): the script's scale (SizeX / 800 = SizeY / 600 of the canvas) gives the same picture on screen at every step, so at
//   a step below Standard (a canvas taller than the Standard step's) each group is scaled by k = the Standard step's canvas
//   height / this canvas's height about its anchor point: the point dividing the group's box in the ratio of its free space
//   (left : right, top : bottom), so an item at an edge stays at that edge, a centred one stays centred. Text keeps its size
//   (the fonts' fixed pixel sizes already follow the step): each text call's glyphs move as one block with their centre.
//   Standard and Larger: k = 1 (never above Standard). A group of text only (and full-width tiles) is not scaled.
// No class or function is named: the chain is the event's own (UE2PlayerSceneNode calls PostRender), a group is a VM call.
// HP1 needs none of this: its HUD draws at 1 canvas pixel and follows the step. HP2's HUD scales by the canvas width; its own
// rule is UEPortScriptOverrides.Hp2Hud (script overrides, DECISIONS 2026-12-18 "HP2 HUD scale").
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
        readonly float _k;                // the groups' scale below Standard (Interface Size, above); 1 at Standard and Larger
        readonly UE2RenderList _ri;
        bool _open; long _key;
        int _text, _runs;                 // the open text call's run number (0: none), the runs so far
        readonly List<(int Type, object Material, float[] Data, int Count)> _held = new();
        readonly List<(int Batch, int Start, float X1, float Y1, float X2, float Y2, int Run)> _tiles = new();
        public int Groups, Pictures, Scaled;   // what the pass placed (a check reads them)

        UE2HudAnchor(UEInterpreter interp, UEObject hud, string ev, int regionWidth, int screenX, int screenY, int scale, float k, UE2RenderList ri)
        {
            _interp = interp; _hud = hud; _event = ev; _depth = interp.RunDepth; _v = regionWidth; _ri = ri; _k = k;
            _sx = screenX; _sy = screenY; _s = scale; _w = UE2Gui.Scaled(screenX, scale); _h = UE2Gui.Scaled(screenY, scale);
        }

        // The last pass's counts (the frame's check line).
        public static int LastGroups, LastPictures, LastScaled;
        public static float LastK = 1f;

        // The groups' scale on a screenY-pixel screen at interface scale `scale`: the Standard step's canvas height / this one's,
        // at most 1 (UEConfig.UIScaleFor; 1 without the interface scale).
        public static float StepScale(int screenY, int scale)
        {
            int standard = UE2Gui.InterfaceScaleOn ? UEConfig.UIScaleFor(screenY, 0) : scale;
            return scale >= standard ? 1f : (float)UE2Gui.Scaled(screenY, standard) / UE2Gui.Scaled(screenY, scale);
        }

        // A canvas text call (UE2ScriptCanvas's DrawText / DrawTextClipped / DrawTextJustified): its glyph tiles are one run.
        public static void Text(UE2Canvas canvas, Action draw)
        {
            UE2HudAnchor a = canvas.Util?.Anchor;
            if (a is null || a._text != 0) { draw(); return; }
            a._text = ++a._runs;
            try { draw(); }
            finally { a._text = 0; }
        }

        // The HUD's event `ev` on `canvas` laid out for a screenX x screenY frame wider than 4:3; null (the original's layout) at 4:3
        // or narrower. The canvas's SizeX / ClipX are the region's and its util the anchor's while the event runs; restored after.
        // scale: the interface scale (the canvas is the screen / scale, UE2ScriptCanvas.Update).
        public static IDisposable Enter(UEInterpreter interp, UEObject hud, string ev, UEObject canvas, int screenX, int screenY, int scale, UE2RenderList ri)
        {
            int v = UEWideScreen.Region43Width(UE2Gui.Scaled(screenX, scale), UE2Gui.Scaled(screenY, scale));
            float k = StepScale(screenY, scale);
            if ((v <= 0 && k >= 1f) || hud is null || canvas is null) return null;
            if (v <= 0) v = UE2Gui.Scaled(screenX, scale);   // 4:3 or narrower below Standard: the canvas's own width
            return new Scope(new UE2HudAnchor(interp, hud, ev, v, screenX, screenY, scale, k, ri), canvas);
        }

        sealed class Scope : IDisposable
        {
            readonly UE2HudAnchor a; readonly UEObject canvas; readonly object sizeX, clipX; readonly UE2CanvasUtil util, mine;
            public Scope(UE2HudAnchor a, UEObject canvas)
            {
                this.a = a; this.canvas = canvas;
                UE2ScriptCanvas.Flush(canvas);
                sizeX = canvas.GetProp("SizeX"); clipX = canvas.GetProp("ClipX");
                canvas.Props.Put("SizeX", a._v); canvas.Props.Put("ClipX", (float)a._v);
                mine = new UE2CanvasUtil(a._sx, a._sy, a._ri, scale: a._s) { Anchor = a };
                util = UE2ScriptCanvas.SwapUtil(canvas, mine);
            }
            public void Dispose()
            {
                a.End(mine);
                mine.Flush();
                UE2ScriptCanvas.SwapUtil(canvas, util);
                canvas.Props.Put("SizeX", sizeX); canvas.Props.Put("ClipX", clipX);
                LastGroups = a.Groups; LastPictures = a.Pictures; LastScaled = a.Scaled; LastK = a._k;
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
            if (_open) _tiles.Add((_held.Count, start, x1, y1, x2, y2, _text));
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
            bool Wide((int, int, float X1, float, float X2, float, int) t) => Math.Min(t.X1, t.X2) <= eps && Math.Max(t.X1, t.X2) >= _v - eps;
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
            // Below Standard: the group scaled by _k about its anchor point (header); text runs move by their centre's move.
            bool scale = !picture && _k < 1f && _tiles.Exists(t => t.Run == 0 && !Wide(t));
            float px = 0f, py = 0f;
            Dictionary<int, (float Dx, float Dy)> runMove = null;
            if (scale)
            {
                float x0 = float.MaxValue, x1 = float.MinValue, y0 = float.MaxValue, y1 = float.MinValue;
                var runBox = new Dictionary<int, (float X0, float Y0, float X1, float Y1)>();
                foreach (var t in _tiles)
                {
                    if (Wide(t)) continue;
                    float a0 = Math.Min(t.X1, t.X2), a1 = Math.Max(t.X1, t.X2), b0 = Math.Min(t.Y1, t.Y2), b1 = Math.Max(t.Y1, t.Y2);
                    x0 = Math.Min(x0, a0); x1 = Math.Max(x1, a1); y0 = Math.Min(y0, b0); y1 = Math.Max(y1, b1);
                    if (t.Run != 0)
                        runBox[t.Run] = runBox.TryGetValue(t.Run, out var r)
                            ? (Math.Min(r.X0, a0), Math.Min(r.Y0, b0), Math.Max(r.X1, a1), Math.Max(r.Y1, b1)) : (a0, b0, a1, b1);
                }
                static float Point(float lo, float hi, float size)
                {
                    float before = Math.Max(0f, lo), after = Math.Max(0f, size - hi);
                    return lo + (hi - lo) * (before + after > 0f ? before / (before + after) : 0.5f);
                }
                px = Point(x0, x1, _v); py = Point(y0, y1, _h);
                runMove = new Dictionary<int, (float, float)>();
                foreach (var (run, b) in runBox)
                {
                    float cx = (b.X0 + b.X1) * 0.5f, cy = (b.Y0 + b.Y1) * 0.5f;
                    runMove[run] = (MathF.Round((px + (cx - px) * _k) - cx), MathF.Round((py + (cy - py) * _k) - cy));
                }
                Scaled++;
            }
            float stretch = (float)_w / _v;
            foreach (var t in _tiles)
            {
                float[] d = _held[t.Batch].Data;
                bool wide = !picture && Wide(t);
                (float dx, float dy) = scale && t.Run != 0 && !wide ? runMove[t.Run] : (0f, 0f);
                for (int k = 0; k < 6; k++)
                {
                    int i = t.Start + k * 6;
                    if (i + 1 >= d.Length) break;
                    if (wide) { d[i] *= stretch; continue; }
                    if (scale && t.Run == 0) { d[i] = px + (d[i] - px) * _k; d[i + 1] = py + (d[i + 1] - py) * _k; }
                    else { d[i] += dx; d[i + 1] += dy; }
                    d[i] += shift;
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
