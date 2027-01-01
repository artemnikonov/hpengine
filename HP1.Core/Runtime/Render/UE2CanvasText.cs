// HP3 (UE2) canvas text with bitmap fonts (UFont pages): the measuring and drawing bodies of UCanvas (ClippedStrLen,
// ClippedPrint, WrappedPrint and its StrLen / Printf wrappers, DrawTextJustified, WrapStringToArray) and the script
// natives behind them (DrawText, DrawTextClipped, DrawTextJustified, TextSize, StrLen, WrapStringToArray). Characters are
// drawn through UCanvas::DrawTile (UE2Canvas.cs) into the FCanvasUtil batch, so the frame data stays Core's.
// Ported from the HP3 Engine.dll disassembly (the decompile loses the x87 operands of these bodies); x87 at control word
// 0x027F: a register value is a double, a store to a float rounds once. A text is a C string: it ends at its first NUL.
// Native fonts (UFont +0x74 set: UWindowsViewport::CreateNativeFont, the Russian release's HUD and GUI fonts): the
// original measures through UWindowsViewport::GetCharSize / GetTextSize (GDI GetTextExtentPoint32W) and draws the string
// rendered by GDI into an OS surface, copied in 256-pixel chunks into cached 256x256 textures. GDI is served by the shared
// substitute UENativeFont (NOT ORIGINAL, DECISIONS 2026-11-03 / 11-15 / 11-20; the same font as HP1 / HP2): GetTextSize =
// (UENativeFont.Width, LineHeight), the chunk's texels = its glyphs. The chunk texture cache (atlas placement, its
// rdtsc LRU) is render scheduling: every chunk is its own UE2NativeTextChunk at U, V = 0, 0.
// Not ported either: a font with IsRemapped (no shipped font has one; assets_judge over 115 fonts).
// Judge: tools/hp3/font_judge.py (the real bodies under unicorn over shipped fonts, against --hp3-canvas text ops).
using System;
using System.Collections.Generic;
using HP1.Core;

namespace HP1.UEScript.Render
{
    public sealed partial class UE2Canvas
    {
        public UE2Font Font;                         // +0x2c
        public bool bCenter;                         // +0x60 bit 0
        public int ViewportSizeY;                    // Viewport (+0x9c) SizeY (+0x90): WrappedPrint draws only above it
        // the queries the text bodies' DrawTile makes of a page (IsA, MaterialUSize / VSize), as DrawTile's parameters
        public Func<object, UE2CanvasMaterialKind> MaterialKind;
        public Func<object, (int u, int v)> MaterialSize;
        // FFrame::Logf / GLog warnings the exec bodies raise ("DrawText: No font", ...)
        public Action<string> Warn;

        static ushort At(string s, int i) => i < s.Length ? s[i] : (ushort)0;

        // NOT ORIGINAL (HP3 smooth text, DECISIONS 2026-12-13 "HP3 text in the bundled font"; D-39 extended to HP3): the product
        // (UEHp3Game.Start) draws a bitmap font's characters from UE2VectorFontPage (the bundled font's glyphs rendered into the
        // page's character cells at the interface scale, antialiased) and a native font's strings antialiased
        // (UE2NativeTextChunk.Smooth). Only the drawn texels change: every measure, position, texture window, colour and style
        // stays the original's. Off (the original's pages and GDI's aliased raster) in the headless checks and judges.
        public static bool SmoothText;

        // UFont::RemapChar and its inlined copies: the CharRemap TMap lookup when IsRemapped, else the character.
        // Original: Engine.dll ?RemapChar@UFont@@QAEGG@Z [HP3 thunk 0x103043b3, body 0x1035c930]
        static ushort Remap(UE2Font f, ushort c) => f.IsRemapped == 0 ? c
            : throw new NotSupportedException("UFont::RemapChar with IsRemapped: no shipped font has a remap, the TMap lookup is not ported");

        // NOT ORIGINAL (UEPadPrompts): a gamepad button's picture in a bitmap font's text, as high as the font's "W".
        static int IconHeight(UE2Font f) => Math.Max(8, f.Native is null && 'W' < f.Characters.Length ? f.Characters['W'].VSize : 0);
        static string PadPrompt(string text, UE2Font font) => UEPadPrompts.Resolve(text, icons: font?.Native is null);
        int DrawPadIcon(char icon, UE2Font font, float scaleX, float scaleY, int x, int y, (float r, float g, float b, float a) color)
        {
            static float R(float f) => UE2Math.AppRound(f);
            UENativeFont icons = UEPadPrompts.Font(IconHeight(font));
            float k = Math.Max(color.r, Math.Max(color.g, color.b));   // a line that fades takes its pictures along
            int w = 0;
            foreach (var (glyph, c) in UEPadPrompts.Layers(icon))
            {
                w = icons.Glyph(glyph).Advance;
                int h = icons.LineHeight;
                DrawTile(new UE2NativeTextChunk(icons, glyph.ToString(), 0, w, h, Util.Scale, true), R((float)(x + (double)OrgX)), R((float)(y + (double)OrgY)),
                    R(w * scaleX), R(h * scaleY), 0f, 0f, w, h, 0f, (c.x / 255f * k, c.y / 255f * k, c.z / 255f * k, color.a),
                    _ => UE2CanvasMaterialKind.Texture, o => o is UE2NativeTextChunk t ? (t.USize, t.VSize) : MaterialSize(o));
            }
            return w;
        }

        // The character's USize / VSize after the remap; 0 for a character past the font's table.
        // Original: not exported: FUN_103f8c60 [HP3 0x103f8c60] (called by ClippedStrLen 0x103f9920 and WrappedPrint 0x103faffa)
        static (int w, int h) CharSize(UE2Font f, ushort c)
        {
            if (UEPadPrompts.IsIcon((char)c)) return (UEPadPrompts.Font(IconHeight(f)).Glyph(UEPadPrompts.Layers((char)c)[0].Glyph).Advance, 0);   // NOT ORIGINAL
            int r = Remap(f, c);
            // a native font: Viewport->GetCharSize(Font, c) (vtable +0xcc) with the character before the remap
            // [WinDrv 0x111042d0: GetTextSize of the one-character string]
            if (f.Native is { } nf) return (nf.Width(((char)c).ToString()), nf.LineHeight);
            return r < f.Characters.Length ? (f.Characters[r].USize, f.Characters[r].VSize) : (0, 0);
        }

        // Every character's width (with Kerning + SpaceX unless it is the last) and height, each scaled and truncated:
        // XL the sum, YL the largest. No font (the argument nor the canvas's): 0, 0.
        // Original: Engine.dll ?ClippedStrLen@UCanvas@@UAEXPAVUFont@@MMAAH1PBG@Z [HP3 thunk 0x10304a2a, body 0x103f98c0]
        public void ClippedStrLen(UE2Font font, float scaleX, float scaleY, out int xl, out int yl, string text)
        {
            xl = 0; yl = 0;
            font ??= Font;
            if (font == null) return;
            text = PadPrompt(text, font);
            for (int i = 0; At(text, i) != 0; i++)
            {
                var (w, h) = CharSize(font, At(text, i));
                double x = At(text, i + 1) != 0 ? ((double)font.Kerning + SpaceX) + w : w;
                int dx = UE2Math.Ftol(x * scaleX), dy = UE2Math.Ftol((double)h * scaleY);
                xl += dx;
                if (yl < dy) yl = dy;
            }
        }

        // The characters at (X, Y) + Org, one DrawTile (+0x74) of the page each, sizes and texture window rounded
        // (appRound); returns the drawn width. bClip: a character wholly left of / above the canvas or past ClipX / ClipY
        // is skipped, one crossing the left / top edge cut (texture window moved), one crossing ClipX / ClipY shortened.
        // bHandleAmpersand: "&c" draws c, then an underscore over it as the next character, advancing by c's width; "&&"
        // draws "&"; a trailing "&" ends the text. A character past the table, on a page past Textures, or on a None page
        // draws nothing and does not advance.
        // Original: not exported: FUN_103fa5a0 [HP3 0x103fa5a0] (called by WrappedPrint 0x103fb192, ClippedPrint 0x103fb791,
        // execDrawTextClipped 0x103fbb27)
        int DrawStringZ(string text, UE2Font font, float scaleX, float scaleY, int x, int y, (float r, float g, float b, float a) color,
            bool clip, bool amp)
        {
            if (Util == null || At(text, 0) == 0) return 0;
            text = PadPrompt(text, font);
            if (font.Native is { } nf) return DrawNativeString(Left(text, 0, int.MaxValue), nf, scaleX, scaleY, x, y, color);
            int drawn = 0, underW = 0;
            bool pending = false;
            for (int i = 0; ;)
            {
                ushort c = At(text, i);
                if (UEPadPrompts.IsIcon((char)c))   // NOT ORIGINAL
                {
                    drawn += UE2Math.Ftol((((double)font.Kerning + SpaceX) + DrawPadIcon((char)c, font, scaleX, scaleY, drawn + x, y, color)) * scaleX);
                    i++;
                    if (At(text, i) == 0) return drawn;
                    continue;
                }
                bool hot = false;
                int ch = Remap(font, c);
                if (amp)
                {
                    if (pending) ch = Remap(font, 0x5f);
                    if (c == '&')
                    {
                        ushort c2 = At(text, i + 1);
                        if (c2 == 0) return drawn;
                        if (c2 != c) { hot = true; ch = Remap(font, c2); }
                    }
                }
                if (ch < font.Characters.Length)
                {
                    UE2FontCharacter fc = font.Characters[ch];
                    object page = fc.TextureIndex < font.Textures.Length ? font.Pages[fc.TextureIndex] : null;
                    if (page != null)
                    {
                        if (SmoothText) page = UE2VectorFontPage.Of(font, fc.TextureIndex, page, Util.Scale);
                        int w = fc.USize;
                        if (pending && underW <= w) w = underW;
                        int adv = w, dx = drawn + x, dy = y, dw = w, dh = fc.VSize, du = fc.StartU, dv = fc.StartV;
                        bool draw = true;
                        if (clip)
                        {
                            draw = dw + dx > 0 && (double)dx <= ClipX && dy + dh > 0 && (double)dy <= ClipY;
                            if (draw)
                            {
                                if (dx < 0) { du -= dx; dw = dx + w; dx = 0; }
                                if (dy < 0) { dv -= dy; dh = dy + fc.VSize; dy = 0; }
                                if ((double)(dw + dx) > ClipX) dw = UE2Math.Ftol((double)ClipX - dx);
                                if ((double)(dh + dy) > ClipY) dh = UE2Math.Ftol((double)ClipY - dy);
                            }
                        }
                        if (draw)
                        {
                            static float R(float f) => UE2Math.AppRound(f);
                            DrawTile(page, R((float)(dx + (double)OrgX)), R((float)(dy + (double)OrgY)),
                                R((float)((double)(float)dw * scaleX)), R((float)((double)(float)dh * scaleY)),
                                R(du), R(dv), R(dw), R(dh), 0f, color,
                                o => o is UE2VectorFontPage ? UE2CanvasMaterialKind.Texture : MaterialKind(o),
                                o => o is UE2VectorFontPage vp ? MaterialSize(vp.Original) : MaterialSize(o));
                        }
                        if (pending) adv = underW;
                        if (!hot) drawn += UE2Math.Ftol((((double)font.Kerning + SpaceX) + adv) * scaleX);
                        else underW = fc.USize;
                        pending = hot;
                    }
                }
                i++;
                if (At(text, i) == 0) return drawn;
            }
        }

        // DrawStringZ's native branch (0x103fa5d5 -> 0x103fa5db..0x103fa93f): the string's size from Viewport->GetTextSize
        // (W, H); for each 256-pixel column chunk x0 < W (width cw = min(W - x0, 256)) one DrawTile of the chunk texture at
        // (appRound(x0 + OrgX + X), appRound(Y + OrgY)), size appRound(cw * ScaleX) x appRound(H * ScaleY), texture window
        // (U, V, cw, H), Z 0, Color, no fog. No clip, no ampersands. Returns W. Not ported: the viewport missing / the OS
        // surface failing to be made (a log line and 0 in the original; the port always has both).
        int DrawNativeString(string text, UENativeFont nf, float scaleX, float scaleY, int x, int y, (float r, float g, float b, float a) color)
        {
            int w = nf.Width(text), h = nf.LineHeight;
            static float R(float f) => UE2Math.AppRound(f);
            float xf = x, yf = y;
            for (int x0 = 0; x0 < w; x0 += 256)
            {
                int cw = Math.Min(w - x0, 256);
                var chunk = new UE2NativeTextChunk(nf, text, x0, cw, h, Util?.Scale ?? 1, SmoothText);
                DrawTile(chunk, R((float)(((double)x0 + OrgX) + xf)), R((float)((double)yf + OrgY)), R((float)((double)cw * scaleX)),
                    R((float)((double)h * scaleY)), R(0f), R(0f), R(cw), R(h), 0f, color,
                    o => o is UE2NativeTextChunk ? UE2CanvasMaterialKind.Texture : MaterialKind(o),
                    o => o is UE2NativeTextChunk c ? (c.USize, c.VSize) : MaterialSize(o));
            }
            return w;
        }

        // DrawStringZ at the cursor (truncated), clipped, in DrawColor; no ampersands; the cursor stays. bCenter is not read.
        // Original: Engine.dll ?ClippedPrint@UCanvas@@UAEXPAVUFont@@MMHPBG@Z [HP3 thunk 0x10305821, body 0x103fb6f0]
        public void ClippedPrint(UE2Font font, float scaleX, float scaleY, bool center, string text)
            => DrawStringZ(text, font, scaleX, scaleY,
                UE2Math.Ftol(CurX), UE2Math.Ftol(CurY), PlaneFromFColor(DrawColor), true, false);

        // Lines broken at spaces / '\n' so the cursor's x (from CurX) stays within ClipX; a first word wider than that
        // breaks at a character. Per line: drawn when bDraw, the line's top (OrgY + CurY) above the viewport's bottom and
        // its bottom below 0 (at CurX, or centred in ClipX); then CurX = 0, CurY += the line height. XL = the widest line's
        // end x, YL = the heights' sum. Nothing (XL / YL untouched) when ClipX or ClipY < 0. A '\n' right after a line
        // ends the text (the next line would have no characters).
        // Original: Engine.dll ?WrappedPrint@UCanvas@@AAEXW4ERenderStyle@@AAH1PAVUFont@@MMHPBG@Z [HP3 thunk 0x103020fe, body 0x103faf20]
        public void WrappedPrint(bool draw, ref int xl, ref int yl, UE2Font font, float scaleX, float scaleY, bool center, string text)
        {
            if (ClipX < 0f || ClipY < 0f) return;
            if (font == null) throw new InvalidOperationException("UCanvas::WrappedPrint: appFailAssert(Font) [UnCanvas.cpp 0x2e8]");
            text = PadPrompt(text, font);
            var color = PlaneFromFColor(DrawColor);
            yl = 0; xl = 0;
            int p = 0;
            do
            {
                int lineChars = 0, cx = UE2Math.Ftol(CurX), lineXL = 0, cy = 0, lineYL = 0, i = 0;
                bool saw = false;
                for (; ; )
                {
                    ushort c = At(text, p + i);
                    if (c == 0 || c == 10) break;
                    var (w, h) = CharSize(font, c);
                    cx += UE2Math.Ftol((((double)font.Kerning + SpaceX) + w) * scaleX);
                    int t = UE2Math.Ftol(SpaceY) + h;
                    if (cy < t) cy = t;
                    cy = UE2Math.Ftol((double)cy * scaleY);
                    if ((double)cx > ClipX) break;
                    i++;
                    ushort c2 = At(text, p + i);
                    bool end = c2 == ' ' || c2 == 10 || c2 == 0;
                    if (!end && saw) continue;
                    lineXL = cx; lineChars = i; lineYL = cy; saw = saw || end;
                }
                if (lineChars == 0) return;
                if (draw)
                {
                    double top = (double)OrgY + CurY;
                    if (top < ViewportSizeY && (double)lineYL + top > 0)
                    {
                        int x = center ? UE2Math.Ftol(((double)ClipX - lineXL) * 0.5f + CurX) : UE2Math.Ftol(CurX);
                        string line = Left(text, p, lineChars);
                        int r = DrawStringZ(line, font, scaleX, scaleY, x, UE2Math.Ftol(CurY), color, false, false);
                        CurX = x + r;
                    }
                }
                CurX = 0;
                CurY = (float)((double)lineYL + CurY);
                yl += lineYL;
                if (xl < lineXL) xl = lineXL;
                p += lineChars;
                while (At(text, p) == ' ') p++;
            } while (At(text, p) != 0);
        }

        // FString(text + p).Left(n): at most n characters, up to the first NUL.
        static string Left(string text, int p, int n)
        {
            int e = p;
            while (e - p < n && At(text, e) != 0) e++;
            return text.Substring(p, e - p);
        }

        // The cdecl varargs wrappers (the format already applied: the callers' format is "%s" with one string).
        // WrappedStrLenf passes the caller's XL / YL straight through (untouched when WrappedPrint returns early);
        // WrappedPrintf's are its own zeroed locals. The unscaled overloads (+0x80 / +0x88) are these with 1.0, 1.0.
        // Original: Engine.dll ?WrappedStrLenf@UCanvas@@UAAXPAVUFont@@MMAAH1PBGZZ [HP3 thunk 0x103069b0, body 0x103fb510]
        public void WrappedStrLenf(UE2Font font, float scaleX, float scaleY, ref int xl, ref int yl, string text)
            => WrappedPrint(false, ref xl, ref yl, font, scaleX, scaleY, false, text);

        // Original: Engine.dll ?WrappedPrintf@UCanvas@@UAAXPAVUFont@@MMHPBGZZ [HP3 thunk 0x10303684, body 0x103fb600]
        public void WrappedPrintf(UE2Font font, float scaleX, float scaleY, bool center, string text)
        {
            int xl = 0, yl = 0;
            WrappedPrint(true, ref xl, ref yl, font, scaleX, scaleY, center, text);
        }

        // The text measured (ClippedStrLen of the canvas font), placed in the box: CurY = (Y2 - Y1) / 2 - YL / 2 (integer
        // halving), CurX = 0 (justification 0 / other), centred when it fits (1), right-aligned (2); then printed with
        // Org = (X1, Y1) and Clip = the box's size, and Org / Clip restored TRUNCATED to whole numbers. CurX / CurY stay.
        // Original: Engine.dll ?DrawTextJustified@UCanvas@@UAAXEMMMMPBGZZ [HP3 thunk 0x1030564b, body 0x103f57b0]
        public void DrawTextJustified(byte just, float x1, float y1, float x2, float y2, string text)
        {
            CurX = 0f; CurY = 0f;
            ClippedStrLen(Font, 1f, 1f, out int xl, out int yl, text);
            double d = (double)y2 - y1;
            CurY = (float)(d * 0.5 - yl / 2);
            if (just == 0) CurX = 0f;
            else if (just == 1)
            {
                double w = (double)x2 - x1;
                CurX = !(xl > w) ? (float)(w * 0.5 - xl / 2) : 0f;
            }
            else if (just == 2) CurX = (float)(((double)x2 - x1) - xl);
            int clipX = UE2Math.Ftol(ClipX), clipY = UE2Math.Ftol(ClipY), orgX = UE2Math.Ftol(OrgX), orgY = UE2Math.Ftol(OrgY);
            ClipX = (float)((double)x2 - x1); OrgY = y1; ClipY = (float)d; OrgX = x1;
            ClippedPrint(Font, 1f, 1f, false, text);
            ClipX = clipX; ClipY = clipY; OrgX = orgX; OrgY = orgY;
        }

        // The width WrapStringToArray wraps at: the lines broken as WrapStringToArray breaks them at maxWidth, the sum of
        // every measured character's (Kerning + USize + SpaceX) over the line count, x 1.1, ceil; maxWidth when larger.
        // Original: not exported: FUN_103f8d00 [HP3 0x103f8d00] (thunk 0x10309458, called by WrapStringToArray 0x103f90d9)
        static double WrapWidth(string text, float spaceX, float maxWidth, UE2Font font, ushort eol)
        {
            if (At(text, 0) == 0) return 0.0;
            int count = 0, p = 0;
            float total = 0f;
            for (; ; )
            {
                while (At(text, p) == eol) { p++; count++; }
                if (At(text, p) == 0) break;
                int breakLen = 0, lineW = 0, esc = 0, i = 0;
                bool saw = false;
                for (; ; )
                {
                    ushort c = At(text, p + i);
                    if (c == eol) break;
                    if (c == 0x1b) esc = 4;
                    if (esc != 0) esc--;
                    else
                    {
                        double cw = ((double)font.Kerning + CharSize(font, c).w) + spaceX;
                        total = (float)((double)total + cw);
                        lineW += UE2Math.Ftol(cw);
                        if ((double)lineW > maxWidth) break;
                    }
                    i++;
                    ushort c2 = At(text, p + i);
                    bool end = c2 == ' ' || c2 == eol || c2 == 0;
                    if (end || !saw) { breakLen = i; saw = saw || end; }
                    if (c2 == 0) break;
                }
                if (breakLen == 0) { if (At(text, p) != 0) { count++; p++; } }
                else count++;
                p += breakLen;
                while (At(text, p) == ' ') p++;
                if (At(text, p) == eol) p++;
                if (At(text, p) == 0) break;
            }
            double r = Math.Ceiling((double)total * 1.1 / count);
            return r > maxWidth ? maxWidth : r;
        }

        // The text cut into lines appended to OutArray: each EOL character on its own gives an empty line; a line ends
        // where its width (Kerning + USize + SpaceX per character, truncated) passes the wrap width (WrapWidth), at the last
        // space / EOL / end before that (a first word is cut at a character). An ESC (0x1b) and the 3 characters after it
        // are a colour code: not measured, kept, and the last one seen starts every later line. Font None: the canvas's.
        // A line whose first character alone passes the width: the original appends Printf("%c", <the text pointer>),
        // the low word of an address: not reproducible, it stops here.
        // Original: Engine.dll ?WrapStringToArray@UCanvas@@UAEXPBGPAV?$TArray@VFString@@@@MPAVUFont@@G@Z [HP3 thunk 0x10307efa, body 0x103f9020]
        public void WrapStringToArray(string text, List<string> outArray, float width, UE2Font font, ushort eol)
        {
            if (At(text, 0) == 0) return;
            font ??= Font ?? throw new NullReferenceException("UCanvas::WrapStringToArray: no font (read unchecked)");
            text = PadPrompt(text, font);
            float w = (float)WrapWidth(text, SpaceX, width, font, eol);
            var pre = new char[4];
            bool hasColor = false;
            int p = 0;
            do
            {
                while (At(text, p) == eol) { outArray.Add(""); p++; }
                if (At(text, p) == 0) return;
                string line = hasColor ? Left(new string(pre), 0, 4) : "";
                int breakLen = 0, lineW = 0, esc = 0, i = 0;
                bool saw = false;
                for (; ; )
                {
                    ushort c = At(text, p + i);
                    if (c == eol) break;
                    if (c == 0x1b) esc = 4;
                    if (esc != 0) { pre[4 - esc] = (char)c; esc--; hasColor = true; }
                    else
                    {
                        lineW += UE2Math.Ftol(((double)font.Kerning + CharSize(font, c).w) + SpaceX);
                        if ((double)lineW > w) break;
                    }
                    i++;
                    ushort c2 = At(text, p + i);
                    bool end = c2 == ' ' || c2 == eol || c2 == 0;
                    if (end || !saw) { breakLen = i; saw = saw || end; }
                    if (c2 == 0) break;
                }
                if (breakLen == 0)
                    throw new NotSupportedException("UCanvas::WrapStringToArray: the line's first character is wider than the wrap width (the original appends Printf(\"%c\", text pointer))");
                outArray.Add(line + Left(text, p, breakLen));
                p += breakLen;
                while (At(text, p) == ' ') p++;
                if (At(text, p) == eol) p++;
            } while (At(text, p) != 0);
        }

        // ---- script natives (the parameters already read) ----

        // Nothing with Style 0; "DrawText: No font" without a font. WrappedPrint at the cursor (bCenter), then CurX += XL,
        // CurYL = max(CurYL, YL); with CR the cursor goes to the next line (CurY += that, CurX = CurYL = 0).
        // Original: Engine.dll ?execDrawText@UCanvas@@QAEXAAUFFrame@@QAX@Z [HP3 thunk 0x1030b91f, body 0x103fb7d0]
        public void ExecDrawText(string text, bool cr)
        {
            if (Style == 0) return;
            if (Font == null) { Warn?.Invoke("DrawText: No font"); return; }
            int xl = 0, yl = 0;
            WrappedPrint(true, ref xl, ref yl, Font, 1f, 1f, bCenter, text);
            CurX = (float)((double)xl + CurX);
            double m = CurYL >= yl ? CurYL : yl;
            CurYL = (float)m;
            if (cr) { CurY = (float)(m + CurY); CurX = 0f; CurYL = 0f; }
        }

        // DrawStringZ at the cursor, clipped, ampersands when bCheckHotKey; the cursor stays. Style is not read.
        // Original: Engine.dll ?execDrawTextClipped@UCanvas@@QAEXAAUFFrame@@QAX@Z [HP3 thunk 0x10306d6b, body 0x103fba00]
        public void ExecDrawTextClipped(string text, bool checkHotKey)
        {
            if (Font == null) { Warn?.Invoke("DrawTextClipped: No font"); return; }
            DrawStringZ(text, Font, 1f, 1f, UE2Math.Ftol(CurX), UE2Math.Ftol(CurY), PlaneFromFColor(DrawColor), true, checkHotKey);
        }

        // Original: Engine.dll ?execDrawTextJustified@UCanvas@@QAEXAAUFFrame@@QAX@Z [HP3 thunk 0x1030567d, body 0x103f5480]
        public void ExecDrawTextJustified(string text, byte just, float x1, float y1, float x2, float y2)
            => DrawTextJustified(just, x1, y1, x2, y2, text);

        // ClippedStrLen of the canvas font; "TextSize: No font" (XL / YL untouched) without one.
        // Original: Engine.dll ?execTextSize@UCanvas@@QAEXAAUFFrame@@QAX@Z [HP3 thunk 0x10305e70, body 0x103f67c0]
        public void ExecTextSize(string text, ref float xl, ref float yl)
        {
            if (Font == null) { Warn?.Invoke("TextSize: No font"); return; }
            ClippedStrLen(Font, 1f, 1f, out int x, out int y, text);
            xl = x; yl = y;
        }

        // WrappedStrLenf from the cursor at (0, 0), the cursor restored TRUNCATED. Its XL / YL are uninitialised locals in
        // the original: with ClipX or ClipY < 0 (WrappedPrint returns early) the result is stack garbage: it stops here.
        // Original: Engine.dll ?execStrLen@UCanvas@@QAEXAAUFFrame@@QAX@Z [HP3 thunk 0x1030baa5, body 0x103f4dc0]
        public void ExecStrLen(string text, out float xl, out float yl)
        {
            if (ClipX < 0f || ClipY < 0f) throw new NotSupportedException("UCanvas::execStrLen with ClipX or ClipY < 0: the original returns uninitialised locals");
            int cx = UE2Math.Ftol(CurX), cy = UE2Math.Ftol(CurY);
            CurX = 0f; CurY = 0f;
            int x = 0, y = 0;
            WrappedStrLenf(Font, 1f, 1f, ref x, ref y, text);
            CurY = cy; CurX = cx;
            xl = x; yl = y;
        }

        // WrapStringToArray with the canvas font, the EOL the first character of the EOL string (default "|"); the lines
        // are appended to the script's array.
        // Original: Engine.dll ?execWrapStringToArray@UCanvas@@QAEXAAUFFrame@@QAX@Z [HP3 thunk 0x10303251, body 0x103f9690]
        public void ExecWrapStringToArray(string text, List<string> outArray, float width, string eol)
        {
            if (string.IsNullOrEmpty(eol)) throw new NotSupportedException("UCanvas::execWrapStringToArray with an empty EOL string: the original indexes an empty FString");
            WrapStringToArray(text, outArray, width, null, eol[0]);
        }
    }

    // A chunk of a native-font string drawn as a texture (the original's cached 256x256 texture holding the GDI raster of
    // columns [X0, X0 + Width) x [0, Height) of the string): its texels are Font's glyphs of Text from pixel X0 on.
    // Scale (NOT ORIGINAL, D-44 Interface Size: the canvas util's scale; 1 = the original): above 1 the chunk is a texture of its
    // own Width x Height texels, each `Scale` x `Scale` pixels of the glyphs rastered at that size (UENativeFont.Aliased), so the
    // text drawn scaled up stays sharp.
    // Smooth (NOT ORIGINAL, UE2Canvas.SmoothText): the glyphs' coverage as the texels' alpha (UENativeFont.Smooth) instead of
    // GDI's aliased 0 / 1.
    public sealed class UE2NativeTextChunk
    {
        public const int Size = 256;
        public readonly UENativeFont Font; public readonly string Text; public readonly int X0, Width, Height, Scale;
        public readonly bool Smooth;
        public UE2NativeTextChunk(UENativeFont font, string text, int x0, int width, int height, int scale = 1, bool smooth = false)
        { Font = font; Text = text; X0 = x0; Width = width; Height = height; Scale = scale; Smooth = smooth; }
        // the texture's size the tile's texture window is read against (MaterialUSize / VSize)
        public int USize => Scale == 1 && !Smooth ? Size : Width;
        public int VSize => Scale == 1 && !Smooth ? Size : Height;
        public override string ToString() => $"nativetext({Font.Name},{X0},{Width}x{Height}{(Scale == 1 ? "" : $",x{Scale}")}{(Smooth ? ",smooth" : "")})";
    }

    // NOT ORIGINAL (UE2Canvas.SmoothText): a bitmap font page as the product draws it, the bundled font's glyph of each of the
    // page's characters rendered into that character's cell (StartU, StartV, USize, VSize) at `Scale` texels per page texel
    // (UEHp3FrameHost.VectorPageNode). The tiles keep the page's texture window: MaterialUSize / VSize are the page's.
    // One object per (font, page, scale), so the canvas batches the page's characters as it batches the page.
    public sealed class UE2VectorFontPage
    {
        public readonly UE2Font Font; public readonly int Page; public readonly object Original; public readonly int Scale;
        UE2VectorFontPage(UE2Font font, int page, object original, int scale) { Font = font; Page = page; Original = original; Scale = scale; }
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<UE2Font, Dictionary<(int, int), UE2VectorFontPage>> Made = new();
        public static UE2VectorFontPage Of(UE2Font font, int page, object original, int scale)
        {
            lock (Made)
            {
                var pages = Made.GetOrCreateValue(font);
                if (!pages.TryGetValue((page, scale), out var p)) pages[(page, scale)] = p = new UE2VectorFontPage(font, page, original, scale);
                return p;
            }
        }
        public override string ToString() => $"vectorpage({Original},x{Scale})";
    }
}
