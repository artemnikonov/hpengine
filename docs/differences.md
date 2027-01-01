# Differences from the original

Game logic, physics, timing, progress and saves follow the original code. These differences are deliberate improvements,
not original behaviour. They apply to both games (Harry Potter and the Philosopher's Stone, HP1, and Chamber of Secrets,
HP2) unless a bullet says otherwise; a bullet marked *HP1 only* fixes something HP2's own code already does right or does
not have.

**Harry Potter 3 (Prisoner of Azkaban), all not original**
- Display: Hor+ wide view; menus, loading screens and movies 4:3 with bars; HUD at one scale on wide screens; live
  Alt+Enter and window resizing; the mouse captured in a window; Brightness / Contrast / Gamma also windowed; Interface
  Size; anisotropic filtering; anti-aliasing (MSAA) of the 3D world; 44.1 kHz mixer; menu tiles clamped inside their
  texture; HUD shadow text one screen pixel off.
- Text is drawn smooth in the bundled Philosopher (Belleza for Polish and Czech letters, a system font for Chinese and Japanese).
- Options: a fourth tab "Input 2" (Walking, Turn180, NextSkill, PrevSkill, Mouse Smoothing, Mouse Acceleration, Invert
  Hippogriff), Ambient Volume, Field of View, Show HUD, Screen Flashes, Shadow Detail (None / Simple / Character),
  Anti-aliasing (Off / 2x / 4x / 8x, applied at the next start), and Restore Default Settings on every page. The original's first-run hardware detection is not run.
- Intro movies skip with Enter, Escape, Space or a click, with no menu flash afterwards.
- Gamepad (the original has none): defaults, menu navigation (d-pad by rows and columns, LB / RB for the book's tabs,
  LT / RT for the sections of Options, A takes hold of a slider), pad view of Controls, left trigger jumps like A.
  "Restore Default Settings" is at the bottom left of every Options section; on Sound & Video "View Credits" moved to
  the middle column to make room for it. Zoom and Center View have no pad button because both do nothing in the original.
- The bought-password portraits open on the first approach. In the original about half of the straight approaches play
  the password line and a door sound and leave the door shut.
- A student that the game's own spawner leaves without a body (Hogwarts grounds) is removed instead of stopping the game
  with "Runaway loop"; a save made there loads.
- Detail is not lowered when the frame rate drops.
- Logic runs at most 90 ticks a second: with smooth motion as fast as the machine allows up to that cap, with
  `SmoothMotion=False` paced to whole display refreshes (120 Hz: 60, 144 Hz: 72). The original has no
  limit; above about 100 ticks a second its trigger-controlled doors (the password portraits, the library door) could stay
  shut after Harry walked up to them, and above 150 some scripts race.
- Smooth motion (render interpolation between ticks, improved): on by default, `SmoothMotion=False` turns it off
  ([settings](settings.md)). Logic and saves are the same with it on or off.
- Saves are in HPEngine's own format.

**Picture**
- Widescreen without stretching: the 3D world is Hor+ (wider view on wide screens); menus, loading screens and 2D
  pictures keep 4:3 with black side bars. Interface size is an integer multiple of 480p, so text stays sharp.
- Chamber of Secrets, widescreen: a pickup flying into the HUD (e.g. a bean that hit a wall) is drawn with the game's
  own field of view, placed like the HUD, not with the wider Hor+ view, so it lands on its HUD icon at any aspect.
- Enhanced mode: 16× anisotropic and trilinear texture filtering, anti-aliased edges of the 3D world (MSAA, up to 8x),
  full mesh detail at any distance and frame rate (no LOD collapse, e.g. Dumbledore in the final level), fire without the
  start-up flash. Options → Graphics (Improved / Original) switches it in Harry Potter 1 and 2.
- Masked textures cut palette colour 0 everywhere, so glasses and similar skins no longer show a dark band.
- Light flares (coronas) fade on the game's own frame clock instead of the wall clock.
- Light flares are hidden behind characters standing between the camera and the lamp (the original lets them shine
  through Harry); see-through characters (Harry under the Invisibility Cloak, the ghosts) still let them through.
- The loading screen is drawn at the same brightness as the menus.
- Chamber of Secrets, widescreen: the loading screen is a centred 4:3 picture like the menus, and the shop (vendor) bar
  keeps the world full-width (it is drawn over the playing world, not as a menu). The last rows of that loading picture
  are clipped on wide screens: they hold a few stray red and blue pixels.
- Smoothed 2D pictures do not blend in the opposite edge of their texture, so the loading-screen parchment (HP1) has no
  lines at its piece edges (the original shows a faint seam at 800x600 and a stronger one when stretched).
- Two-sided cloth (robes, capes) keeps the depth offset it has at 800 pixels wide on wider screens; the original's offset
  grows with the screen width, and at 4K/5K Harry's robe showed through his neck.
- Game logic runs at 60 Hz, as the game was designed (several original scripts behave differently at other
  frame rates), so there is no speed-up at very high frame rates and no frozen torch flames above 128 fps (both
  happen in the original). On a machine that cannot keep up with 60 it runs at 30 Hz (`LogicHz` in
  [settings](settings.md) fixes the rate). The picture is drawn at the display's rate from frames interpolated between
  game ticks (`SmoothMotion=False` turns that off).
- After a level loads, the second and third game ticks get at least 0.1 s of game time, standing in for the original's
  slow first frames, so triggers that depend on them (the start music of some HP1 levels) fire as they did on
  the hardware of the time.
- Light rays, webs, ghosts and other see-through or faded characters are always drawn over what is behind them. In the
  original this depends on the way you came to the level.
- Pixels that no surface covers (views past the edge of the world, hairline gaps in level geometry) are black; the
  original shows the previous frame's pixels there.
- The rolling credits keep soft letter edges; the original cuts them, so its letters are thinner and jagged.
- Russian release of HP1, and HP2: particles are not thinned out when drawing them takes long (the original lowers its
  particle budget from the frame time there).
- HP1: how fast the mouse can turn Harry at most follows the mouse sensitivity setting. The original has one top speed for
  every setting; here it rises above the default setting and is the same at the default and below it. The gamepad's stick and the turn keys keep the original's.
- Menu: scrolling combo lists (also with the mouse wheel), all display resolutions offered in every window mode,
  readable key names (HP2: F1-F10, the mouse wheel and the other keys HP2's text files do not name). The resolution list is also filled for scripts without the original's resolution filter (UK 1.1,
  and mods such as the Widescreen Mod, whose list is empty in the original).
- Menu (HP1): Options → Video has Display Mode (Fullscreen or Windowed) in place of Color Depth and Interface Size (Smaller,
  Standard, Larger; only the sizes that differ on the screen) in place of Object Detail, and Graphics (Improved,
  Original) in place of Texture Detail. HP2: Graphics in place of the Object Detail slider, which had no effect on the
  full meshes of the improved mode.
- Russian releases (both games): menu text is drawn with the book-style font Philosopher in place of Windows' MS Sans Serif, so its shapes and line
  breaks differ from the original. It is drawn smooth (antialiased) and at the screen's resolution, where the original
  draws small pixel text.
- *HP1 only:* a native font with any other face name (mods such as 25 Years HD ask for one) is drawn with the same
  Philosopher, the same way; the original takes whatever substitute font Windows picks for that name.
- Menu (*HP1 only*): an open drop-down list closes when the page changes (Esc); the original left it drawn over the next
  page. HP2's pages close their lists themselves.
- Chamber of Secrets, menu: Options → Sound/Video lists every display resolution (the original offered 640x480,
  800x600 and 1024x768, and never the last mode it found) and has Display Mode (Fullscreen or Windowed) in place of
  Color Depth; the launcher has no Video or Sound page — these settings are in the game's own menu.
- Chamber of Secrets, menu: Options → Sound/Video has HP1's Interface Size (Smaller, Standard, Larger; only the sizes
  that differ on the screen) under Sound Volume. The HUD follows it and is scaled from the screen height (never above
  Standard), so on wide screens the duel's spell column does not run over the enemy's health bar.

**Sound**
- 44.1 kHz mixer (the original HP1 mixes at 22 kHz).
- Music resumes where it was after Alt-Tab (both games) or pausing in the menu; songs play to their end instead of being
  cut (HP1: HP2's music loops and pauses with the menu in the original).
- *HP1 only:* the music level does not follow the Sound Volume slider down to silence (HP2's never did).
- Sound moves to the new output device when the old one is removed (headphones unplugged); the original stays silent
  until it is restarted.

**Input and platform**
- Chamber of Secrets, menu: the options input page shows Difficulty (Easy, Medium, Hard) for every player; the original
  showed it only in its debug mode.
- Chamber of Secrets, menu: the options input page has a "Move While Casting" box, ticked by default; untick it for the original. When it
  is ticked, Harry moves while aiming a spell with every cast button (Alt and the gamepad too); the original moves only
  when a mouse button casts and turns the forward keys into aiming otherwise. The box is in the original's scripts and text
  files but the original never shows it.
- One renderer: a `GameRenderDevice` in the game's ini other than D3DDrv or SoftDrv (OpenGLDrv, GlideDrv, a fan renderer)
  does not stop the game; HPEngine draws as with D3DDrv and its log names the ignored value. The ini is left as it is.
  SoftDrv keeps its own settings (no high-detail actors, as in the original's software mode).
- Philosopher's Stone, keyboard: W, A, S, D move and turn like the arrow keys, which stay as they are, and Space
  jumps. The original binds only the arrows, jumps on Ctrl and has the broom boost on A; here the boost is on Shift
  (and stays on the right mouse button, where the original also has it) and Ctrl has no action, so the Controls page
  shows both Jump keys (Right Mouse or Space). A and Ctrl are the only keys of the original layout that changed. Keys you bound yourself are kept, and a mod's own key file wins over these defaults.
- Gamepad (the original has no gamepad bindings): the left stick moves and turns like the arrow keys, the right stick moves the
  camera and the menu cursor, the buttons have default actions (layout in [settings](settings.md)); B, Start and the
  right stick are fixed, the other buttons, the triggers, the d-pad and the left stick can be rebound, and a binding
  replaces the default. The d-pad has no default action in the game. HP2: A is Jump and the broom action, the left stick
  moves and strafes (the right stick turns), Back opens the map, B skips a cut-scene, and the d-pad picks
  the duel spell (Left Rictusempra, Down Mimblewimble, Right Expelliarmus; Up drinks Wiggenweld and, in a duel, cycles the spell);
  the left stick and the d-pad trace spell lessons. HP1: A turns a story-book page, and a click of the left stick toggles
  the boss fight's strafe (the original's F9 key).
- Gamepad: while a gamepad is in use the Controls page lists its buttons and left-stick directions (defaults
  included) under the connected controller type's names ("Pad A", "Pad Cross", "D-pad Up") and rebinds them like keys;
  with keyboard and mouse it is the original page. HP2 shows the pad view; keys are rebound on HP2's Controls page
  as in the original. The Launcher's Settings page has "Reset Gamepad Bindings…". In the menus of
  Philosopher's Stone and Chamber of Secrets the d-pad moves the cursor between controls, changes sliders with
  Left/Right and steps through open drop-down lists (A picks, B closes).
- Gamepad prompts, all three games (not original, UI improvement): while a gamepad is in use, a tutorial or help line that names
  a key or the mouse is drawn with the pad's control for that action, its name and a picture of it ("press Cross"), from the
  current bindings and for the connected controller (Xbox, PlayStation, Switch, Steam Deck, both Steam Controllers). With keyboard and mouse the text is
  the shipped one, and so it is with the on-screen touch controls; the spoken lines are not changed. English text only.
  `GamepadPrompts` in [settings](settings.md) turns it off.
- Several gamepads (HPEngine's own behaviour): the one whose button was pressed last is used, not always the first connected.
- HP2 shops (not original, UI improvement): on a vendor's Yes/No bar the cursor starts on Yes, and the d-pad or the
  left stick moves it between Yes (up) and No (down); A presses the button. The right stick still moves the cursor freely.
- Phones: iOS and Android, a beta (not original). On-screen touch controls act as a gamepad (a movement stick, camera
  turned by dragging, buttons) when no gamepad is in use and only while the player controls Harry; a gamepad is therefore
  always reported as connected, so the Controls page and prompts follow the gamepad profile. The app opens on a start
  screen of its own; the games' Options show Image Quality and Frame Rate rows; the window is always full screen. All of
  it: [HPEngine on a phone](phones.md).
- Linux touch screen (not original): with a gamepad connected at start (a Steam Deck) a finger taps menus and traces
  the HP1 spell lesson, and no on-screen controls are drawn; in the lesson the wand goes under the finger, so the
  figure is traced where it is drawn (also when the system hands the screen over as a mouse). Without a gamepad,
  `--touch-controls` turns on the on-screen gamepad after the first touch. `--no-touch-controls` turns the touch path off.
- Trackpad pointer for touch screens (not original, off by default; `TouchPointer=Trackpad`, Linux and phones): a
  finger moves the pointer by its own travel instead of putting it under itself.
- HP1: any key skips the start-up splash screens, and Space turns a story-book page, the first page and one-page
  stories included, once it has been shown for 2 seconds; the original allows both only in its hidden debug mode.
- Alt+Enter does not toggle again on key repeat. In a window the mouse is captured without an
  extra click.
- The original's developer console, debug mode and cheat codes work as in the original. A console command the original
  understands but HPEngine does not implement prints "Not supported in HPEngine: <command>" instead of running.
- Chamber of Secrets, not on phones: Lua mods (a mod with a `main.lua`, or `--lua <folder>`). A `mod.ini` says which game and other mods one needs; without it a mod
  is for Chamber of Secrets only. A saved script or `mod.ini` loads its mod again while the game runs. With a mod loaded, the console words `lua`, `luamods`, `luareload`, `luaallow` and `luadeny` are taken,
  and messages of mods appear as the game's own warning popup. The console key (the key left of 1) then opens and closes the
  game's console window without debug mode, which stays off.
- While code of a Lua mod runs, also inside game scripts it started, the game does not save (game, settings), does not use the
  clipboard, runs only the console commands on the list in `HPEngine.Lua/CallPolicy.cs` and travels only to maps of its `Maps`
  folder. A door that a mod opens still stores the state of the level the player leaves.
- With a Lua mod loaded, the game's console runs a line only if it is on that list, is one of the words above or was typed by hand as a whole; its scripts bind a key only as
  the menu's page for keys does; and its text boxes use the clipboard only while the Ctrl key is really down.
- A Lua mod can make web requests to the hosts its `mod.ini` lists, once the player has typed `luaallow <mod>` in the console and chosen Allow in a window of the system; `luadeny <mod>` takes that
  back. Without that the engine uses no network for mods. What the player has allowed is kept in `LuaNetwork.json` in HPEngine's data folder.
- What Lua mods keep (`hp.saved`) is written beside each save as `<save>.lua.json`; the save itself is unchanged. A game saved without a Lua mod
  removes such a file of the save it replaces.
- With a Lua mod loaded, nothing collides with an actor whose collision would touch more than 262,144 cubes of 256 units.
- A file name that game scripts give the engine (save info, slot pictures, persistent actors, maps, packages, music, text and
  movie files, saves in a travel URL) must stay inside its folder and have at most 255 characters; the original opens whatever is
  named. The games' own names are not affected.
- With a Lua mod loaded, a level change to an address that is no map (`http://x`, another computer) fails like one to a missing map: the level goes on.
- With a Lua mod loaded, a line break in a saved setting ends the value; the original writes the rest as further lines of the ini file.
- Start-up failures are shown: started without a launcher, the engine shows a dialog when it finds no game folder
  (exit code 4), a mod is broken (5), the start map does not exist (6) or it crashes; the launchers show the same line.
- Linux: X11 (XWayland) is preferred to native Wayland; `SDL_VIDEO_DRIVER=wayland` chooses Wayland.
- Own save format (see [Install](install.md#where-things-are)); the original's saves are not shown.
- Mods are switched on and off from a `Mods` folder without changing the game files (the original has no mod switch).
- `.dds` texture packs (not original): an enabled mod with a `Textures/` folder of `.dds` files replaces world and actor
  textures on the desktop, HP1 and HP2; without such a mod nothing changes. See [mods](mods.md#texture-packs-dds).
- The launchers (Windows, Linux, macOS) can select an installed language before starting the game, and work with a
  gamepad. Multilingual distribution
  folders are assembled in the same working copy as mods; original files are not rewritten or replaced.
- A save made with different script mods (turned on or off since) is checked first. The original loads it by name and
  compares nothing. *HP1 only:* it loads where it was saved when the changed scripts cannot affect it
  ([what loads and what restarts](mods.md#saves-and-mods)). Otherwise, and always in HP2, its level restarts from the
  beginning with the progress you had when you entered it (house points, beans, wizard cards, potions); the Launcher
  names the slots this may happen to. A save made by 0.1.0-beta does not load while mods are on (turn the mods off to load it). In both
  cases the game says so after the load, at the top of the screen, the way it shows the tutorial hints.
- Chamber of Secrets saves: what you found in a level (secrets, beans, cards) is matched to the map by its content. The
  original also compares the map file's date, so after moving a save to another computer or reinstalling the game such
  levels start fresh.
- *HP1 only:* an original bug is fixed: at a steady frame rate some Bertie Bott's beans flew away instead of to Harry.
- *HP1 only:* Peeves no longer stays stuck in a wall during the first fight with him (Lev_Tut3b), flying on the spot and
  immune to spells: he is put on the nearest free point of his way. The original very likely gets him stuck too (not
  checked on the running original); see [Bugs of the original](original-bugs.md).
- Chamber of Secrets: Harry's first fall on a level has its fall pose (an original bug, see
  [Bugs of the original](original-bugs.md)), and a jellybean a gnome held when you left a level is drawn in its rest pose
  when you come back (the original reads leftover memory for it).
- *HP1 only:* the black rectangle by the sky at Hagrid's hut is gone (Graphics: Improved): one wall of the level had been
  left without its sky. With Graphics: Original it is drawn as in the original.
- *HP1 only:* Mrs Norris climbs the library bookcases (Lev4_Sneak2) at any frame rate; in the original her jump only reaches the
  top at about 20-30 fps and she gets stuck against the bookcase at 60.

