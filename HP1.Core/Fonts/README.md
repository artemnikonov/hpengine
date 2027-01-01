# Bundled font (NOT ORIGINAL)

`Philosopher-Regular.ttf` — Philosopher 2.001 Regular by Jovanny Lemonad (https://github.com/alexeiva/philosopher; file
taken from https://github.com/google/fonts `ofl/philosopher/Philosopher-Regular.ttf`), unmodified, SHA-256
`e1cba0b5003b5694f1d6cc0fbe629f78362ad38a9ffd4d0cb7abfd9698a575ed`. License: SIL Open Font License 1.1
(`Philosopher-OFL.txt`; no Reserved Font Name).

Use: the RU (EA) edition's `HPConsole.SetupLanguage` asks for OS fonts — `CreateNativeFont('MS Sans Serif', 24/16/10/12)`
(`System/SAPFont.rus`). The original draws them with GDI (WinDrv `UWindowsViewport::DrawString`); MS Sans Serif is a
Windows system font that is not part of any install. Author decision 2026-11-03 ("a free font with Cyrillic"):
a free font with Cyrillic, bundled with the port — an improvement-class substitution, not original. Author decision
2026-11-20: Philosopher (a book-style face with Cyrillic, the face the 25 Years HD mod asks for) replaces Liberation Sans
(Arial metrics, used 2026-11-03..2026-11-20), whose plain sans text did not suit the storybook menus. Core rasterises it
(`UENativeFont.cs`), antialiased and at the interface scale (author 2026-11-16, not original: GDI draws
NONANTIALIASED_QUALITY pixels at the canvas resolution).

Every other face a script asks for (mods, e.g. 25 Years HD's `CreateNativeFont('Philosopher', 42)`) gets the same
font: author decision 2026-11-15, not original (the original's GDI font mapper substitutes on the user's Windows).

HP3 (author decision 2026-12-13, NOT ORIGINAL; DECISIONS 2026-12-13 "HP3 text in the bundled font"): the product also draws
the glyphs of HP3's shipped bitmap fonts (UFont pages) with this font, antialiased, into the same character cells at the
interface scale; the layout and every metric stay the bitmap font's. RU EA's native strings are drawn antialiased too.

## Belleza (NOT ORIGINAL)

`Belleza-Regular.ttf` — Belleza Regular by Eduardo Tunni (https://github.com/etunni/belleza; file taken from
https://github.com/google/fonts `ofl/belleza/Belleza-Regular.ttf`), unmodified, SHA-256
`a88eb0fdf4e78687a40d3478e1c90d4d3079e8c0d7d3a2452488a3ba805bff1d`. License: SIL Open Font License 1.1
(`Belleza-OFL.txt`; no Reserved Font Name).

Use (author decision 2026-12-15, DECISIONS "HP3 fonts"): the second font of the bundled chain. Philosopher 2.001 (the only
release, upstream and Google Fonts alike) has no Latin Extended-A letters the shipped Polish and Czech HP3 text uses
(ą ć ę ł ń ś ź ż, č ď ě ň ř ť ů and their capitals); a character Philosopher lacks is drawn with Belleza (a humanist sans with
Philosopher's cap height, 0.662 / 0.660 em, chosen beside it from a dozen OFL faces), at the same height. Every other character
stays Philosopher's. Coverage of every shipped HP3 localization: `tools/hp3/font_coverage.py`.

## PadButtons (NOT ORIGINAL)

`PadButtons.ttf` — pictures of gamepad buttons in the Private Use Area (U+E200 on), made by `padbuttons.py` in this folder:
plain shapes drawn there (discs, rounded boxes, the D-pad, arrows, the PlayStation shapes), with the letters on them taken from Noto Sans
Bold (https://github.com/notofonts/latin-greek-cyrillic). SHA-256
`4ffc9f0084e120c5e0464632ec1e68aff1220bf68ca4c925c13e9832bb31110e`. License: SIL Open Font License 1.1 (`PadButtons-OFL.txt`).

Use: the gamepad prompts (`UEPadPrompts.cs`); each picture is one or two glyphs, each in one colour.

## CJK: the computer's own font, none bundled (NOT ORIGINAL)

Chinese (HP3 ZH-CN `Language=Sim`, ZH-TW `Tra`) asks for `simsun` / `PMingLiU` (System/SAPFont.sim / .tra). The port uses that
font when it is installed, else the platform's Song / Ming or sans CJK font (`HP1.Core/Runtime/VM/UESystemFonts.cs`); none is
found: one `[Font] WARNING` line and the launcher's warning banner. Author decision 2026-12-15 (CJK through the system font).
