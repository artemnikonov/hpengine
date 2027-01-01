# Controls and settings

- **Keyboard and mouse**: exactly as the original — the default layout comes from the game's own `DefUser.ini` (arrows
  move, Ctrl jumps, Alt or the left mouse button casts, Enter toggles look mode, Escape opens the menu). Rebind keys in
  **Options → Controls**.
- **Alt+Enter** toggles fullscreen.
- **Options → Video → Display Mode** (in place of Color Depth; not original): Fullscreen or Windowed.
- **Gamepad** (not original: the 2001 game has no gamepad bindings). Any standard controller works, also plugged in
  while the game runs. Defaults:

  | control | action |
  |---|---|
  | left stick | move and turn (on the broom: steer) |
  | right stick | camera; in menus the cursor |
  | A (South) | jump; in menus select |
  | X (West), right trigger | cast |
  | Y (North) | look mode |
  | RB / LB | broom: speed up / slow down |
  | B (East) | skip, close; in menus back |
  | Start / Menu | the book (pause menu) |
  | d-pad | in menus: move between controls; free to bind in the game |

  Chamber of Secrets (HP2) differs: A also does the broom action; B skips a cut-scene; **Back / View** opens the map;
  the d-pad picks the duel spell (Left Rictusempra, Down Mimblewimble, Right Expelliarmus; Up drinks Wiggenweld and, in a duel, cycles the spell); the left
  stick strafes left and right (the right stick turns); the left stick and the d-pad also trace spell lessons.

  With a gamepad in use, **Options → Controls** shows the gamepad's buttons under their own names (Xbox, PlayStation
  or Nintendo) and binds gamepad buttons; with the keyboard it is the original page. A button you bind stops doing
  what it did before. B, Start and the right stick are fixed. Camera and menu cursor speed follow the mouse
  sensitivity slider in Options. In the Launcher, **Settings → Reset and remove → Reset Gamepad Bindings…** brings the
  defaults back.
- **Launcher with a gamepad** (not original; both launchers): A selects, B goes back, LB/RB switch the game tab, Start
  opens Settings, Y plays, the d-pad or the left stick moves between buttons and through open lists.
- **Options → Video → Interface Size** (in place of Object Detail; not original): **Smaller**, **Standard** or
  **Larger**. Menus, HUD and text are scaled by whole pixels so they stay sharp; only sizes that differ on your screen
  are offered (below 960 pixels of height, e.g. Steam Deck or 720p, Smaller would equal Standard and is not shown; from
  960 to 1079 pixels Larger is not shown, the menus would not fit).
  The HUD of Chamber of Secrets and the icons of Prisoner of Azkaban follow it too (scaled from the screen height, never
  above Standard).
- **Graphics** (not original; Harry Potter 1: Options → Video, in place of Texture Detail; Harry Potter 2: Options →
  Sound/Video, in place of the Object Detail slider): **Improved** (the default) or **Original**, the same choice as
  `VisualMode` below. It takes effect at once, without a restart. Prisoner of Azkaban has no such item: it has no
  improved mode.

Optional keys in the `[HPEngine]` section of `<game folder>/HPEngineData/Default.ini`:

| key | default | meaning |
|---|---|---|
| `VisualMode` | `Enhanced` | `Original` turns the visual improvements below off and draws the 3D world as the 2001 renderer did (the Graphics item above writes it) |
| `UIScaleStep` | `0` | the Interface Size choice above (`-1`, `0`, `1`; saved by the menu) |
| `SmoothMotion` | `True` | `False`: no interpolated frames between game ticks, one frame per tick |
| `Anisotropy` | `16` | anisotropic texture filtering, `0` or `1` turns it off |
| `Msaa` | `8` | anti-aliasing of the 3D world (smooth polygon edges): `1` off, `2`, `4` or `8` samples; the graphics card's highest supported level not above it is used. Harry Potter 1 and 2: Improved graphics only. Harry Potter 3: also the **Anti-aliasing** row of Options > Advanced (Off / 2x / 4x / 8x; all four are offered whatever the card supports). Read when the game starts |
| `TouchPointer` | `Direct` | `Trackpad`: with a touch screen (Linux, phones) a finger moves the pointer from where it stands, by as far as the finger moves, in menus and, on Linux, the Harry Potter 1 spell lesson (on a phone the lesson always works so). With a gamepad on Linux the finger does not click: **A** clicks in menus, **X** or the right trigger casts. Without one, a short tap clicks where the pointer stands. Anything else: the pointer goes under the finger. Read when the game starts; on a phone the start screen writes it (**Touch controls > Settings > Pointer**). Not as in the original |
| `GamepadLookSpeed` | `24` (HP2 `72`, HP3 `32`) | right stick speed at full tilt, pixels per 1/60 s (camera; the menu cursor moves 8 at the default), before the Sensitivity slider |
| `GamepadPrompts` | `Both` | while a gamepad is in use, help lines that name a key or the mouse show the pad's button: `Both` its name and picture, `Glyphs` the picture, `Text` the name; `False`: the shipped text |
| `GamepadDefaults` | `True` | `False`: no default gamepad bindings, only the ones you bind |
| `LogicHz` | automatic | Harry Potter 1 and 2: `60` or `30` fixes the game logic rate; without the key it is 60 ticks a second, or 30 on a machine that cannot keep up with 60 |
| `MoveWhileCasting` | `True` | Harry Potter 2: the Move While Casting box in Options (saved by the menu); `False` is the original's rule |

**Harry Potter 3.** Pad defaults: the left stick moves and strafes, the right stick turns the camera, A and the left
trigger jump, X and the right trigger cast, B uses and skips a cut-scene, LB walks, Back / View opens the map, Start
opens the menu. The
d-pad or the left stick moves in menus by rows and columns (Left / Right along a row, Up / Down along a column; a move
and its opposite always return). LB / RB switch the tabs at the top of the book, LT / RT the sections of Options. A
selects; on a slider A takes hold of it, Left / Right change it, A or B lets go. A save slot is one stop, and Right from
it is its chapter list. B goes one step back: closes an open list, lets go of a slider, closes the menu. The Controls
page shows the pad's buttons while the pad is in use. Settings are in `HP3Data/HPEngineData/Default.ini` (location in
[install](install.md#where-things-are)). Harry Potter 3 runs at most 90 logic ticks a second and, like Harry Potter 1
and 2, draws the frames between ticks at the display rate (smooth motion, improved, not original); to draw one frame
per tick instead:

```ini
[HPEngine]
SmoothMotion=False
```

Smooth motion draws the frames between ticks (camera, characters, shadows, particles, lights; cut-scene camera cuts stay
cuts) and changes nothing in the game logic.

Pad extras in the first two games: in Harry Potter 1 the A button turns a story-book page, and a click of the left stick
toggles the boss fight's strafe (the original's F9 key, unbound there).

Linux: the game prefers X11 (XWayland) to native Wayland; set the environment variable `SDL_VIDEO_DRIVER=wayland` to
choose Wayland.

