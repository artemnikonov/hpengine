# Changelog

## 1.5.2 — 2026-12-26

New:

- Linux with a touch screen and a gamepad (Steam Deck): the spell lessons of Philosopher's Stone can be traced with a
  finger — touch the figure and follow it; the wand goes under the finger. Menus take taps. Nothing is drawn on the
  screen and no flag is needed. The Linux touch path is by Fernando Tello (#32).

Fixed:

- Philosopher's Stone and Chamber of Secrets on a 120 Hz display (MacBook Pro): since 1.5.0 the game could lose frames
  for a whole session (about 107 a second of 120 in Philosopher's Stone), with uneven motion (#21). A frame that comes half a refresh late or
  more now restarts the frame grid at its own time again, as up to 1.4.5, so a full frame queue empties.
- Launcher: when the setup stops unexpectedly, the message carries the last lines it printed, on macOS too (#35).
- Launcher: moving the data folder to a FAT/exFAT drive finishes now (files are compared by contents when the drive
  keeps another time). A move that was interrupted is reported at the next start, with Move Again / Remove Copy; a
  folder that holds older data than the one in use is shown with both dates before it is used.

Smoother play:

- Prisoner of Azkaban: a logic step and a frame create far less garbage, so the collector runs a few times a minute
  instead of about once a second (Steam Deck, hubs: 54-78 collections a minute before, 2-6 now).
- Philosopher's Stone and Chamber of Secrets: the first step after a level loads is shorter — the light maps, the menu's
  fonts and its textures are prepared behind the loading picture.
- Chamber of Secrets and Prisoner of Azkaban: a song no longer holds a logic step while its file is read; the music
  files are kept in memory (about 64 MB and 94 MB more).
- The run log says more about late frames (`[Present]`, `[Held]`, the map on every `[Pace]` line).

## 1.5.1 — 2026-12-25

Fixed:

- Philosopher's Stone: picking up a chocolate frog or fire seeds, or killing a pixie, could freeze the game, from a
  moment to many seconds (#34). The original's pickup script asks for a move of millions of units on its last step when the logic
  runs at an even 60 steps a second; the collision check now takes the same time whatever the length of the move.
  Found and fixed by Jeroen Evens (#33).

## 1.5.0 — 2026-12-25

New:

- Launcher: the folder with the installed games, saves and settings can be chosen (Settings → Data Folder), for example
  on another drive. The launcher moves what is there, checks the copy and only then removes the old one.
- Launcher: portable mode — everything is kept in a folder next to the launcher, so the whole thing can live on a USB
  drive.

Smoother play:

- All three games: the picture is always built between two logic steps, on 60 Hz displays too, so a late logic step no
  longer holds a frame back. On a 60 Hz display the picture answers the controls about 20 ms later than before;
  `SmoothMotion=False` under `[HPEngine]` in the game's settings file gives the old behaviour (see settings.md).
- All three games: much less is created for the first time while playing (textures, sounds, shader states, compiled
  code): a level prepares what it can need while it loads. Levels take a little longer to load and the games use more
  memory.
- Prisoner of Azkaban on the Steam Deck: no more stalls in the middle of play (about one a minute before), no wait at
  the start of a cutscene, and a character's line heard for the first time no longer waits for a drive that had gone
  idle (35 ms each time).
- Philosopher's Stone and Chamber of Secrets: fewer and shorter pauses of the memory collector.

Fixed:

- Philosopher's Stone and Chamber of Secrets, displays faster than 60 Hz: turning the camera next to a wall or a pillar
  could show a wall from behind for a single frame.
- Prisoner of Azkaban: a save made in the Hogwarts grounds could stop loading ("runaway loop") after a student that the
  game itself removes (#27). Such saves load again.
- Prisoner of Azkaban: memory kept growing through a long session because levels that had been left stayed in memory
  (about 110 MB each; 5.4 GB after 33 levels, now 2.6 GB).
- Philosopher's Stone: movement bound to the d-pad of a gamepad (#24).
- Windows: the game did not start from a folder whose path is longer than 260 characters.

Logs (for bug reports):

- The run log names the graphics driver's answer to the first frame, the window's focus and display changes, memory at
  each level load, what a save's time was spent on, and every item that was made for the first time during play.

## 1.4.5 — 2026-12-22

Smoother play, mostly on the Steam Deck and other handhelds; nothing in the games' logic changes.

Fixed:

- Prisoner of Azkaban and Chamber of Secrets: a short freeze at the start of a cutscene the first time it plays. The
  cutscene's script was read from the disk at that moment, and a drive that had gone idle took 35 ms to answer (Steam
  Deck).
- All three games: the first dialogue line, song, menu picture or spell effect of a session no longer waits for the disk;
  the game's files are read in the background at start.
- Prisoner of Azkaban: memory grew by about 200 MB with every level visited; a level left is now released.
- Prisoner of Azkaban: characters' mouths did not move for a line heard again after a level change or a load.
- Prisoner of Azkaban: shorter level starts and fewer stalls in play (first spell, first subtitle, student spawns, a new
  sound), and much less graphics work per frame in large scenes.
- Philosopher's Stone and Chamber of Secrets: a save no longer stalls the game for as long (Steam Deck: 168 to 57 ms and
  182 to 119 ms); even frame steps; the 30 Hz logic fallback no longer switches on because of a level's first seconds.
- Chamber of Secrets on the Steam Deck: steadier play in the hubs, and a shorter stall when a chest throws out its cards.
- Windows (Direct3D 12): draws with many textures in one frame could overrun a driver table (all three games).

Logs (for bug reports):

- The run log names what a slow tick or frame created for the first time, the machine's load every 10 s, and on Linux
  how much a slow tick read from the disk.

## 1.4.4 — 2026-12-21

Fixed:

- macOS: the game window opened behind the launcher and did not get the keyboard until clicked (since 1.4.3, all three
  games). It comes to the front again, as in 1.4.2.

## 1.4.3 — 2026-12-21

Fixed:

- Philosopher's Stone and Chamber of Secrets on 120 Hz displays (ProMotion): frames are even again, as in 1.3.2. Since
  1.4.0 every 7th–15th refresh showed the previous frame again, which felt sluggish (issue #21).
- Philosopher's Stone: an aimed spell cast (Flipendo and the others) no longer makes the game stall for a moment; the
  first cast costs half as much as before, later ones a quarter (issue #21).
- Prisoner of Azkaban on Windows: a likely fix for Harry, Ron and Hermione drawn without hair (issue #23). Some Direct3D 12
  drivers refuse the smallest levels of compressed textures; they are now uploaded in whole blocks, and the graphics
  library (SDL) is updated to a version with its own fix for this. Not yet confirmed on an affected machine.
- Prisoner of Azkaban: the renderer no longer queues frames without limit, which could use gigabytes of memory and crash
  on machines with less memory.

Logs (for bug reports):

- The log names the graphics card and driver, and a slow frame's line in Philosopher's Stone and Chamber of Secrets
  names the level.

## 1.4.2 — 2026-12-21

Fixed:

- Prisoner of Azkaban: work against the short stalls reported on the Steam Deck and on macOS (issue #21). A sound heard
  for the first time is decoded while frames keep being shown, sound package headers are read once, and the launchers
  start the game with a smaller garbage collector budget, so its pauses are shorter. The game's log is written on a
  background thread.
- Chamber of Secrets tab of the launcher: the New Game and Load Game pages are in the launcher's language too.

Logs (for bug reports):

- A slow frame's line in the log says what the time went to (script, physics, frame building, lighting, garbage
  collection and so on), in all three games.
- Textures the graphics driver refuses to create are written to the log, with the driver's own error, and so are the
  graphics library's warnings. This is to track down the missing hair in Prisoner of Azkaban on Windows (issue #23).

## 1.4.1 — 2026-12-20

New:

- **Graphics: Improved / Original** in the game's Options (Harry Potter 1: Video, in place of Texture Detail; Harry
  Potter 2: Sound/Video, in place of the Object Detail slider, which did nothing with the improved mode's full meshes).
  Original draws the 3D world as the 2001 renderer did; the switch takes effect at once. Improved stays the default.
  The new menu items (Graphics, Display Mode, Interface Size) are translated into the language of your game edition.

Fixed:

- Prisoner of Azkaban on Windows: character shadows were never drawn (the game picked its package files in directory
  listing order; issue #23).
- Prisoner of Azkaban: Harry is thrown off the Glacius ice slide when he crosses its edge, as in the original.
- Prisoner of Azkaban: a challenge star you have already found is shown as a see-through blue ghost when you come back
  to the level, as in the original.
- Philosopher's Stone and Chamber of Secrets: opening the in-game Options no longer drops the game to 30 ticks per
  second on a 60 Hz display (issue #21).
- Chamber of Secrets tab of the launcher: the New Game and Load Game buttons are in the launcher's language.
- iOS builds are signed with the larger memory limit (contributed in #22).

## 1.4.0 — 2026-12-19

New:

- **A new launcher** on macOS, Windows and Linux: each game has its own tab with framed pictures from the game (they
  change every few seconds with a crossfade), a **Settings** page (the gear button, or Start on a gamepad) that gathers
  the language, files, update check and reset actions, and an interface in English, Russian, German, Spanish, French,
  Italian, Polish and Portuguese (**Launcher language** in Settings; it follows the system language by default).
- **Language on every tab.** Chamber of Secrets and Prisoner of Azkaban now keep every language of a multi-language disc
  when you set the game up, and the **Language** row on their tabs switches between them, as Philosopher's Stone's
  already did. A game installed by an earlier version keeps its one language until you set it up again. Language
  names are shown in the launcher's language.
- Chamber of Secrets: the New Game / Load Game pages of the launcher use the game's own text in the chosen language.

Faster and smoother:

- **Performance round** (measured on the Steam Deck, game logic time per tick against 1.3.2): Chamber of Secrets 18 to
  20 % faster (Entrance Hall, Grounds), Philosopher's Stone 11 %, Prisoner of Azkaban 14 to 25 % (Hogwarts Express,
  the hubs). The game itself plays exactly as before.
- All three games spend less time in the game's own work per tick (script interpreter, collision, animation) and
  allocate less, so the occasional stutter from memory clean-up is rarer.
- Prisoner of Azkaban: with smooth motion, frames are shown at an even pace that follows your display's rate, and
  opening the menu no longer stalls to re-read the music (issue #21).
- Philosopher's Stone and Chamber of Secrets: the game logic holds exactly 60 ticks per second and smooth motion holds
  the display's frame rate (before, 58 to 59 ticks per second and a repeated frame once or twice a second were
  possible; issue #21).
- The games now run on .NET 11. It is bundled: nothing to install.

Changed:

- Chamber of Secrets: the HUD follows **Interface Size** and is scaled from the screen height, so on wide screens the
  duel's spell column no longer runs over the enemy's health bar, and Smaller really makes the HUD smaller. It never
  grows beyond Standard. Prisoner of Azkaban: the HUD icons follow Interface Size too. Improved, not original.
- macOS: the game window takes focus at start when the launcher was holding it, so the keyboard works at once.

Fixed:

- Philosopher's Stone and Chamber of Secrets: zone fog no longer disappears after you die or come back to a level you have
  already visited (for example the Forbidden Forest in Chamber of Secrets); it is the same as on the
  first visit.
- Chamber of Secrets: moving objects in fog (the rocks in the Forbidden Forest) are fogged as in the original
  game; before, they were drawn without fog.
- Chamber of Secrets saves: the secrets, beans and cards you found in each level are now kept whatever the letter case
  of the map's name, and they survive moving the save to another computer or reinstalling the game (a level's state is
  matched by the map's content, not its file date). Before, such levels could start fresh, with the counters back to
  zero. A save made by 1.4.0 may not restore those levels in an older version. Improved, not original.

## 1.3.2 — 2026-12-17

Changed:

- All three games run lighter: the game's own work per logic tick is cheaper, measured on the Steam Deck: Prisoner of
  Azkaban about 15 % in the hubs, Chamber of Secrets and Philosopher's Stone about 5 to 10 %.
- Prisoner of Azkaban: with smooth motion on, the game logic no longer drops to half rate when drawing is slow (issue
  #21).
- Prisoner of Azkaban: character shadows cost less to draw and empty render passes are skipped (a small GPU saving).

## 1.3.1 — 2026-12-17

Changed:

- Prisoner of Azkaban: smooth motion is on by default, as in the other two games: frames between the game's logic ticks
  are interpolated (logic still runs at most 90 ticks per second). `SmoothMotion=False` turns it off. Improved, not
  original.
- Prisoner of Azkaban runs lighter: each frame costs less to submit (about 1.4 to 2 times less on the Steam Deck), and on
  the Steam Deck frames are paced to the frame limit set in Steam (addresses part of issue #21).

Known issue: on the Steam Deck the game can rarely stop with an error in an enemy's AI (seen once in many test runs;
also in 1.3.0); it is being investigated.

## 1.3.0 — 2026-12-16

New:

- **Harry Potter and the Prisoner of Azkaban is playable** (the third tab in the launcher), start to end, from your retail
  copy. Saves are HPEngine's own. What differs from the original (wide screens, Interface Size, extra settings, gamepad
  support, optional smooth motion and more) is listed in [docs/differences.md](docs/differences.md).
- **All retail disc editions, with a language choice, for all three games.** The launcher recognises each edition and
  asks which language to install when the disc has several. List: [docs/editions.md](docs/editions.md).
- **Fonts for those languages** (not original): Japanese, Korean and Chinese text is drawn with a font of your system.

Fixed:

- Gamepad in the menus of Philosopher's Stone and Chamber of Secrets: a d-pad press that sometimes did nothing; the d-pad
  now moves to the nearest control in the same column or row first.
- Philosopher's Stone: A turns the story-book page like Space; clicking the left stick toggles the boss fight's strafe
  (the original's F9). Not original.
- Chamber of Secrets: the window title is the game's name, not a text marker.
- Setup: an installer volume beside an unrelated program is not taken for a disc image.

Known limits: Thai discs are not supported; the launcher's own text is English; Prisoner of
Azkaban has no Mods page; the Chamber of Secrets New / Load Game page of the launcher is English only.

## 1.2.3 — 2026-12-14

Fixed:

- Chamber of Secrets (issue #19): saving twice into the same slot no longer stops the game on Windows. A game installed
  from a disc, disc image or archive kept the files' Read-only attribute; setup now installs every file writable, as the
  original installer does, and installs made by earlier versions are repaired once when the game starts.
- Setup (issue #17): a CD whose `System\0\Default.ini` sits beside its own splash screen keeps it there, so the game
  finds `Help\0\splashint.bmp` again.
- Launcher: the About box speaks for all three games. The Prisoner of Azkaban tab has its own maroon and gold stripe.

## 1.2.2 — 2026-12-13

New:

- Install from a disc image on every system (issue #17): `.iso`, `.bin`+`.cue`, `.mdf`+`.mds` or `.img` can be added
  as they are on Windows, Linux and the Steam Deck too, no mounting needed.
- Launcher: a Prisoner of Azkaban tab, coming soon. Each game has its own colour (purple, emerald, gold), and the
  window has a fixed 16:10 size (no full screen on macOS; the Steam Deck stays full screen).

Fixed:

- Launcher (Windows/Linux, issue #17): unpacked into a Chamber of Secrets folder, the Launcher plays that game on its
  own tab instead of starting it from the Philosopher's Stone tab, where the engine refused it.

## 1.2.1 — 2026-12-13

New:

- Chamber of Secrets with a gamepad: the left stick moves Harry sideways (strafe) and the right stick turns, and the
  d-pad traces the spell lessons. Bindings you changed are kept; earlier defaults are updated. Not original.
- Game logic runs at 60 Hz, or at 30 Hz when a machine cannot keep up (measured while playing; `[HPEngine] LogicHz`
  30 or 60 in the ini fixes it). Not original.
- Launcher: choose where each game is installed (issue #17): **Install location…** under the drop zone on both tabs.

Fixed:

- Steam Deck: smooth motion with Steam's 60 fps limit or a 90 Hz panel (the frame rate follows what gamescope
  actually shows), and the Launcher answers the gamepad in Game Mode.
- Chamber of Secrets: no hitch when a card chest opens.
- Launcher: Remove Game on the Chamber of Secrets tab also works for a game folder chosen earlier: the Launcher forgets
  the folder (its files are not touched), so a removed game no longer shows as playable.
- Chamber of Secrets on 1280x800 (Steam Deck): the menu's black borders cover the last row and the right edge.

Faster: the Chamber of Secrets game tick takes less time on the Steam Deck (collision), with the same results as before.

## 1.2.0 — 2026-12-12

New:

- Anti-aliasing (MSAA) of the 3D world in Improved graphics: smooth edges at the device's highest supported level
  (up to 8x, `[HPEngine] Msaa` in the ini; 1 turns it off). Original graphics stay single-sampled, as in the original.
  Not original.
- Chamber of Secrets: Move While Casting (Options → Controls, on by default): Harry keeps walking while he casts. Not
  original.
- Chamber of Secrets: Interface Size (Options, under Sound Volume), the same setting as in Philosopher's Stone. Not
  original.

Fixed:

- Chamber of Secrets: in Fred and George's shop, the d-pad and left stick now move between Yes and No.

Faster: the Chamber of Secrets game tick takes less time (collision, name lookups and math paths), with the same
results as before.

## 1.1.3 — 2026-12-06

Fixed:

- Debug mode (issue #12): the System Console and Chamber of Secrets' Shortcut Window (F4) now draw their contents — text,
  edit line, lists and background — instead of an empty frame. A script struct built field by field lost its last field,
  so every framed debug window got a client area of zero height. Affects both games.
- Debug mode: copying and pasting in the System Console (Ctrl+C, Ctrl+X, Ctrl+V) works and uses the system clipboard;
  pasting no longer stops Chamber of Secrets with "PasteFromClipboard ... is not ported".
- HP1Setup finds a game's language files in the numbered language folders of a multi-language CD (for example Sounds/0
  and Textures/0 on the EU disc, issue #15). Previously such a disc was refused with "game files missing" for
  AllDialog.eng_uax and MenuArt.eng_utx.

Checked: every console command and typed cheat of both games was entered through the console; none stops the game on
its own. Cheat commands such as God, Fly and Ghost need `set PlayerPawn bCheatsEnabled True` first, as in the original.
Engine statistics, screenshots from the console and editor windows answer "Not supported in HPEngine".

## 1.1.2 — 2026-12-05

Fixed:

- Chamber of Secrets no longer stops with "NaN (unordered)" on the Grand Staircase (issue #14): a comparison with an
  undefined number takes the same branch as in the original, in collision, movement, AI senses and animation (both games).
- Both games: a model that crosses the camera plane is clipped as the original clips it; a wide tilted blade with the
  wrong texture no longer appears next to the camera.
- Chamber of Secrets: in the sepia scene with a field of view above 180 degrees, sprites with a non-positive size are
  not drawn, as in the original.
- Philosopher's Stone: sound no longer drops out for half a second after the level reloads on death.
- An unknown `GameRenderDevice` in the settings file no longer stops the start: the game runs as with D3DDrv and
  writes a warning.

## 1.1.1 — 2026-12-03

Fixed (both games):

- Sound no longer drops out during a level load or another long pause of the game: the sound device keeps mixing the
  playing sounds, as the original's audio thread does. Philosopher's Stone keeps the original's 40 ms audio latency.
- Launcher: a mod folder that contains the game itself is refused instead of being copied into the game until the disk
  is full; an odd file name inside a mod archive shows an error instead of closing the launcher; the mod list is saved
  safely on Windows and Linux.
- Launcher: when the engine refuses a game edition, the message now says why.
- Windows and Linux: a window at a fractional display scale (for example 125%) no longer waits three seconds at start.

## 1.1.0 — 2026-12-01

New:

- **Developer console, debug mode and cheat codes** work as the original enables them (issue #12): the key-string
  cheats, `bDebugMode=True` in the settings file, and Shift+F7 in Chamber of Secrets. A console command the original
  understands but HPEngine does not support yet prints "Not supported in HPEngine" instead of stopping the game.
- **iOS, experimental** (Philosopher's Stone, contributed in pull request #9): the game builds for iPhone and iPad with Xcode from the
  source; menus and lessons work by touch. There is no App Store build.
- **Chamber of Secrets installs from every edition**, as Philosopher's Stone does (issue #11): localized copies and
  releases nobody has tested yet install and play instead of being refused.

Fixed (both games):

- Characters and objects are lit from directional lights the way the original lights them (noticeable in Quidditch).
- The launcher no longer fails when it changes the game language and `Default.ini` is read-only.
- Chamber of Secrets installs from discs whose setup picks a language other than English, such as the Dutch and
  French discs (issue #13); an unrelated cabinet on the disc no longer hides the reason when a disc cannot be read.

Documentation: a shorter README; installation details and mods moved to [docs/install.md](docs/install.md) and
[docs/mods.md](docs/mods.md).

## 1.0.1 — 2026-11-29

Fixed (Chamber of Secrets):

- **Lip sync**: characters' mouths did not move while they spoke in 1.0.0. They move with the voice again.
- **A save could not be loaded on some installations** (issue #10): with a Russian localization that sets the save
  extension to `rus`, loading crashed the game. Loading now finds the save the way the original does.
- On a wide screen the health bolt no longer shows beside the loading picture (the original's picture covers it).

Fixed (both games):

- The game no longer stops when its settings file cannot be written (e.g. a read-only `Default.ini`, issue #12): like
  the original, the change stays for the session and the file is left as it is.

## 1.0.0 — 2026-11-29

HPEngine leaves beta. Updating from 0.5.x: the launcher updates itself; your game, saves, settings and mods stay where they are.

Note: the author has not played either campaign through to the end on this release (see Known issues in the README); the
changes below were checked by comparing the port with the running original game.

Fixed (Chamber of Secrets):

- Story progression follows the original more closely: a cutscene that starts a level, travel inside the same map, and
  the order of sounds across loads now match the original on the cases checked.
- **Duels**: on every duel map the game now decides when a shield or spell touches something the way the original does
  (Expelliarmus shield against sound zones, block, win and lose paths).
- Spell casting, Lumos and Diffindo aiming, and other input paths work as in the original.
- Fewer visual differences in some places: surfaces that were wrongly drawn see-through (e.g. grates and trim in the
  Adv11 corridor), the Lumos light inside fog, particle and sprite draw order in several maps.
- A bouncing card dropped onto a moving platform lands on it (Ch6 elevator); doors and platforms at the original's
  precision; a character's lip-sync mouth now stops moving when the voice line ends.

Fixed (Philosopher's Stone):

- Textures that the original marks as masked or unfiltered are drawn that way from the first frame of a level.
- Lights, fog and particles in some levels (e.g. torches, dungeon) match the original's frames more closely.

Fixed (both games):

- Moving platforms and box collisions match the original exactly.
- Resizing the window or toggling fullscreen no longer freezes the game for a moment waiting for the window.
- Several differences in loading order of classes, which could change which of two overlapping effects is drawn on top.

Changed (both games):

- Loading stutter: after a map load the first frame follows the original's timing rules; later frames are given a
  0.1 s minimum so time-based triggers (e.g. the start music in some HP1 levels) fire reliably (not original).
- Pixels that no surface covers (views past the edge of the world, hairline gaps in level geometry) are always black.
  The original shows the previous frame's pixels there; black was kept on purpose (not original).
- Chamber of Secrets: the French and Spanish editions are not supported yet; English and Russian are.
- Measured against the original more broadly (frames, sound, story progression, duels).

Faster (both games; the game logic still runs at the original's 60 ticks per second and was checked unchanged):

- Drawing is no longer capped at 120 frames per second: it follows the display's refresh rate (60, 120, 144, 240 Hz
  give the same game).
- Start-up: Philosopher's Stone reaches the menu about 0.7 s sooner, Chamber of Secrets about 2 s sooner; the first
  moment of an HP2 level and the HP2 level changes are 0.1-0.4 s shorter.
- Less work per frame in busy levels (e.g. the HP2 Entry Hall), far less memory churn while drawing, and a shorter pause
  when saving in Chamber of Secrets.

## 0.5.2-beta — 2026-11-22

Fixed (Chamber of Secrets):

- **A save could crash on load** (issue #7): a jellybean a gnome held when you left Grounds is re-created without its
  holder, and the game stopped on the first frame. The save now loads; such a bean is drawn in its rest pose (the
  original reads undefined memory there).
- A card or item falling onto a moving platform lands on it instead of bouncing (e.g. the Ch6 card on the elevator).
- Touching a box-shaped brush actor uses its box, as in the original.
- A property default read through another package (e.g. a cauldron's starting rotation) had the wrong value.

Fixed (both games):

- Moving platforms glide at the original's precision.
- Box collision (traces and touches) matches the original bit for bit.
- Two differences from the original in key and console command handling.
- A map whose package is missing fails to load the way the original does.

## 0.5.1-beta — 2026-11-21

Fixed (Philosopher's Stone):

- Voice lines in MPEG Layer I (e.g. the Dutch release, issue #5) were silent.
- **Installer: a UK 1.1 copy in another language** (issue #5, e.g. the Dutch retail release). The
  installer takes the language from the copy's `System/Default.ini` (`Language=`) and requires `AllDialog`, `AllEmote`
  and `MenuArt` in that language (`AllDialog.dut_uax`, ...) instead of the English-named ones; the copy's `Default.ini`
  keeps its language.

New (both games):

- **Mods page for Chamber of Secrets**, and on both tabs: **Add Mod…** (or drop a mod folder, a `.zip`, `.7z` or `.rar`,
  or a single map onto the Mods page) and **×** to remove a mod. HP2 mods live in `HP2Data/game/Mods`, switched on and
  off like HP1's. HP2 mods made for Metallicafan212's engine do not load yet (their packages have a newer format); the
  log names such packages.
- An HP2 mod made for Metallicafan212's newer HP2 engine no longer crashes the game: the Mods page says so under the mod,
  and Play refuses it with "<mod> was made for a newer HP2 engine and does not run in HPEngine".

Fixed (both games):

- Windows/Linux launcher: every confirmation dialog (Remove game, Reset settings, About, Add to Steam, replacing an HP2
  save slot) failed to open.

Changed (both games):

- The window no longer flashes up at 1280x720 before switching to the saved size.
- The launcher's "Reset gamepad bindings" is always available (it was greyed out until a button was rebound).
- HP1: the Mouse Sensitivity slider is saved between launches.

- **The launcher no longer labels a copy as verified, supported, modified or "not verified"** (issue #6). Any release
  installs and runs without a label; the edition, hashes and differing files stay in the log for bug reports. The launcher
  warns only about what breaks play: a missing file (the install is refused, naming the file) and, after a run, a port
  script fix that found no target in the copy's scripts.

## 0.5.0-beta — 2026-11-20

Updating from 0.4.0: the launcher updates itself; your game, saves, settings and mods stay where they are.

New — Harry Potter and the Chamber of Secrets (first beta):

- The launcher's **Harry Potter 2** tab is open: drop your copy of the second game (the installed game folder or the
  English retail CD) onto the window and click **Install**, then **New Game** or **Load Game** from the tab. Tested on
  the English retail release and the Russian EA "Hit-Parade" edition; re-releases with changed game scripts install
  and run with a warning. See the README's [Requirements](docs/editions.md) and [Install](docs/install.md).
- It runs on the same engine as the first game: widescreen without stretching, smooth motion at high frame rates,
  gamepad support (Back opens the map, B skips a cut-scene, the d-pad picks the duel spell), and Difficulty shown on
  the options input page for every player (not original). See [differences](docs/differences.md).
- It is installed as its own copy with its own saves and settings (`HP2Data`, see the README); your original
  installation is not changed. Saves are in HPEngine's own format: start a new game (the original's `.usa` saves are
  not read).
- Widescreen: the loading screen is a centred 4:3 picture like the menus at every resolution; the shop (vendor) bar
  keeps the world full-width (not original). Alt+Enter switches fullscreen; the options page shows the mode in use and
  the choice is kept for the next start.

Known limits of Chamber of Secrets in this beta:

- The campaign has not yet been played through to the end on HPEngine; please report anything that stops you.
- Mods are not tested yet, and the launcher cannot switch them on and off yet.
- Rebinding keys or buttons on its Controls page is not available yet.

Fixed (Philosopher's Stone):

- Loading a save made with a mod (for example Restored) while that mod is switched off restarts the level as before, but
  Harry no longer dies at once: the restart now finishes the level start the game itself does (Harry's health is
  topped up to half, as at every level start). Your save slots are still not overwritten by such a restart (not
  original: the original has no mod switch).
- If the save the game reloads after Harry dies (the level-start save) cannot be loaded — for example it was made on a
  map of a mod that is now off — the current level restarts from its beginning instead of retrying forever with Harry
  lying on the floor (not original: the original keeps retrying).
- Harry's shadow moves smoothly with Harry at high frame rates instead of stepping at 60 Hz.
- Glows drawn on moving actors (the Bludger's and the Snitch's halos), particles carried by a moving emitter, and HUD
  items (the cut-scene bars, sliding text) move smoothly at high frame rates instead of stepping at 60 Hz.
- Launchers: a game error is shown as plain text in a banner below the page; **Open log** opens the log of that run and
  × dismisses the banner. On Windows and Linux the banner looks as on macOS.
- The game's blue "Saving…" frame is shown while a game is saved (it was never drawn: the game went on at once).
- The first time the pause menu opens no longer stutters (about 0.1 s).

Fixed (both games):

- macOS: a game started from the launcher keeps the keyboard focus (before, it often stayed behind until a click).
- Launchers: the Harry Potter 2 pages (main menu, new game, load game) are in English like the rest of the launcher,
  whatever the game's language (they were partly Russian with the Russian edition).
- Russian editions of both games: menu, book and on-screen text is drawn with the book-style font Philosopher (with
  Cyrillic) instead of the plain Liberation Sans (**not original**: the original draws Windows' MS Sans Serif); mods that
  ask for another font get it too.
- macOS: the game started from the launcher gets keyboard and mouse at once, without a click (the system cursor stayed
  visible after the splash screen).
- Gamepad: the left stick works exactly like the arrow keys (no slow walk at a partial tilt); the right stick turns and
  aims fast by default (Settings: `GamepadLookSpeed`), and the Sensitivity slider applies to it.
- Steam Deck: the on-screen keyboard no longer opens when the game starts.
- Game folders copied from a Mac (with hidden `._` files next to every file) install and start; such a copy could fail
  to start, for example on the Steam Deck.
- No more occasional single-frame freezes (the game asked the system for the display's refresh rate every frame).
- After the splash the game's first moments are shown, not played behind a blank window.
- Menus and HUD are placed to the sub-pixel as in the original instead of rounded to whole pixels.
- Surfaces lying almost on top of each other (candle bases on tables, plates on walls) no longer flicker: depth is
  computed as precisely as the original's Direct3D renderer does.

## 0.4.0-beta — 2026-11-17

Updating from 0.3.0:

- A 0.3.0 launcher updates itself (macOS, Windows, Linux). Your game, saves, settings and mods stay where they are.
- Saves of 0.3.0 load in 0.4.0. Saves made by 0.4.0 use a newer save format and do not load in 0.3.0 (keep a copy of
  the `Save` folder if you want to go back).

New:

- Redesigned launchers. macOS and Windows/Linux now have the same features: the window in the selected game's colours,
  one main button per screen, rarely used actions in **Menu** (**This game**: open the saved games or logs folder,
  install again, reset settings, reset gamepad bindings, and **Remove game** last, in red; **Launcher**: check for
  updates, Add to Steam on Linux, About), the Mods card opening a Mods page, the **Language** row only when your game
  files have more than one language (now on macOS too), and the **Start map** list for mods that add maps. The Menu,
  Language and Start map lists open at their button and scroll inside the window.
- The launchers work with a gamepad (both launchers, the same layout): A selects, B goes back, LB/RB switch the game,
  Start opens the Menu, Y plays, the d-pad or stick moves between buttons; the button hints show only while a pad is
  connected.
- The launchers keep errors and logs per game: an error is shown on its game's tab, and **Open logs folder** opens that
  game's logs.
- The launcher has a Harry Potter 2 tab, shown as "Coming soon" and not selectable yet.
- Launchers: enabled mods show their apply order (a higher number wins a file both mods have), and two enabled mods
  with the same file are named on the Mods page.
- Space now also turns the first page of a story, so one-page stories can be skipped too, still only once the page has
  been shown for 2 seconds (not original).
- The log's "[Overrides] WARNING: ... differs" lines compare what a function does (its code with references resolved,
  flags, parameters), not its file bytes: a mod package recompiled without touching a function no longer reports it
  (the Unofficial Widescreen Patch: 2 lines instead of 14; Movement & Camera: none instead of 2).

Fixed:

- Two-sided faces of characters (Harry under the Invisibility Cloak in Lev4_Sneak) get the original's small depth
  offset. Wider than 800 pixels the offset stays at its 800-wide size, so Harry's robe does not show through his neck
  at high resolutions (not original: the original's offset grows with the screen width, and at 4K/5K the robe came
  through his neck in the first level's Dumbledore cutscene). At 800 wide and below the picture is the original's.
- Russian edition: menu and book text (drawn with the bundled Liberation Sans in place of MS Sans Serif) is now smooth
  (antialiased) and drawn at the interface scale instead of jagged, pixel-doubled glyphs whose thin strokes could
  vanish (not original: the original draws small aliased pixel text). Line breaks and text layout are unchanged.
- A mod that asks for a native font other than MS Sans Serif (for example 25 Years HD) no longer stops the game: every
  face is drawn with the same bundled Liberation Sans (not original: on Windows the original takes whatever substitute
  font Windows picks).
- macOS: the game started from the launcher gets the keyboard and mouse focus on its first launch.
- Lighting on moving doors and platforms is computed from the surface as it is drawn, as the original does (checked
  against the running original on 69 movers); a light-colour rounding order is corrected (it changes the lightmaps of
  Lev2_Fire2); lights that take their colour from a palette (LightType 8/9, not used by the shipped maps) are lit as in the
  original instead of being refused.
- Particles near wind (the torches in the dungeons and in Fluffy's room, Fluffy's flute effect) and the cauldron and
  lock effects drawn after them start their spin as in the original.
- Russian edition: the wand under the Invisibility Cloak (Lev4_Sneak) draws its faces in the original's order.
- Collision of moving brushes, the collision boxes of animated characters, several BSP surface tests and the reference
  pose of five meshes are now computed with the original's exact floating-point order.
- A mod's tracker song (an `.umx` module such as IT) is silent as in the original with the game's default
  `UseDigitalMusic=False`, without an error line; with `UseDigitalMusic=True` it fails to load and is logged as in the
  original, whose tracker player cannot load any known module either (a module the original could load still stops
  with a clear message).
- Music requested at a song section other than 0 (a mod's `ClientSetMusic` with a section) plays like section 0, as in
  the original, instead of stopping the game; an `OutputRate` in `Default.ini` that the original does not recognise
  (e.g. `OutputRate=22050`) now means 8000 Hz as in the original instead of an error; an mp2 sound whose frames change
  sample rate mid-stream decodes as in the original (a change of channel count still stops with a clear message).
- A script texture import (`CreateTextureFromBMP`) of an 8-bit `.pcx` file works as in the original instead of
  stopping the game, and textures named `<name>_A00`, `_A01`, ... are linked into an animation chain as the original
  does (24-bit images still stop with a clear message).
- More of the original engine is available to mods: config arrays and per-object config files, object/class/struct
  values in property text and console commands, console `SET <class> <property> <value>`, fonts with stored
  properties, the original's localized True/False words in other languages.

## 0.3.0-beta — 2026-11-15

New:

- UK edition: the British release ("Philosopher's Stone") installs and plays with its own logo and British voice-over;
  the launchers show the game's title by edition.
- Large mod packs: Restored + Free Play starts its New Game route; 169 of its 170 maps load (`Entry` has no player
  start, and the original stops on it too). Mods that bring their own classes inside a map or carry lists in placed
  actors now load (were refused before).
- Launcher self-update on Windows and Linux (signed, as on macOS). The Linux launcher offers to add HPEngine to Steam
  (only while Steam is closed, with a backup).
- An unrecognised release of the game still plays; the launcher now offers a one-click **Report** with the file hashes
  so the release can be checked and added.
- Any key skips the start-up splash screens, and Space turns a story-book page from the second page on once it has
  been shown for 2 seconds; the first page and one-page stories turn by themselves (not original: in the original only
  the hidden debug mode allows both). "Reset to defaults" of the keys also restores the gamepad's default buttons.
- Travel to another map at a named spot (`Map#Portal`, used by some mods) works.
- Swimming (not used by the original maps; for mods with water) is ported from the original engine.
- All 20 light effects of the original renderer are ported (Searchlight, FastWave, Shock, Disco, Shell, Rotor were
  missing; used by mods), each checked against the original code.
- More script functions of the original engine are available to mods (colour arithmetic, actor iterators, property
  text get/set, enum names, wind, warnings/errors).
- Game language: the Windows/Linux launcher lists the languages in your game files (multilingual discs such as the
  Nordic CD) and starts the game in the chosen one; the Nordic set is labelled as multilingual data of the UK 1.1 engine
  family. Contributed by Rasmus Kemiläinen (ranpekemi).

Fixed:

- A save-slot picture in `Save/` that is not a valid BMP no longer crashes Start Game: the slot shows without
  its picture, as in the original (issue #4).
- Mouse capture returns after switching window mode or focus (macOS with several monitors, Steam Deck windowed).
- Gamepad in Options: no double stop on a setting in the left column; a mouse click no longer flips the Controls page to
  the keyboard view. The two gamepad hint lines on the Controls page are removed.
- A missing texture or sound is logged and skipped like in the original instead of stopping the game; an unknown console
  command answers like the original.
- A thin crack of light along coplanar walls (Christmas Night mod; the same spot in Lev2_Inc_B) is gone.

## 0.2.0-beta — 2026-11-13

**The project is renamed: OpenHP1 is now HPEngine.** Everything of 0.1.0 keeps working where it is, but 0.2.0 uses
new names for its launcher, folders and settings, and does not move anything by itself.

Coming from 0.1.0:

- macOS: the old "OpenHP1 Launcher" does not update to HPEngine. Download `HPEngine-Launcher-macOS.zip`, add your game
  again, then delete the old app.
- Your saves: copy the files of the old `Save` folder into the new one, after installing the game in the new launcher.
  - macOS: from `~/Library/Application Support/OpenHP1/game/Save` to `~/Library/Application Support/HPEngine/game/Save`
  - Windows: from `game\Save` in the folder where you unpacked 0.1.0 (next to `HP1Setup.exe`) to
    `%LOCALAPPDATA%\HPEngine\game\Save`
  - Linux / Steam Deck: from `game/Save` in the folder where you unpacked 0.1.0 to `~/.local/share/HPEngine/game/Save`
  - installed by hand into the game folder: the saves are in `<game folder>/Save` and stay there.
  Saves of 0.1.0 load in 0.2.0 (with mods off). Settings start fresh (they were in `OpenHP1Data`, now `HPEngineData`).
  After that the old `OpenHP1` folder (macOS: `~/Library/Application Support/OpenHP1`) can be deleted.

New:

- Launcher for Windows and Linux / Steam Deck, with the same steps as on macOS: add your game, install, play; mods,
  saved games, logs, reset settings, remove game, update notice. Unpacked into a game folder it works with that game.
- Intel Macs: the macOS Launcher is universal (Apple Silicon and Intel), and there is an `HPEngine-osx-x64.tar.gz`
  package. Tested under Rosetta on Apple Silicon, not yet on an Intel Mac.
- Mods: existing HP1 mods can be switched on and off without touching the game copy. Put a mod's files (as it ships
  them, e.g. loose `.u` packages) into `Mods/<name>/` of the game folder and enable it in the launcher or in
  `HPEngineData/Mods.ini`. Maps a mod adds are started from **Start map** in the launcher. A save made with a
  different set of script mods restarts its level with the progress you entered it with, and the game says so.
  Beta: not every mod works; large conversions (Restored + Free Play) are not supported yet.
- Gamepad (not original): one model for every controller. Left stick moves (analog), right stick looks, the buttons
  have default bindings; **Options → Controls** shows the gamepad's buttons under the names of your controller type
  and rebinds them; the d-pad and A/B work in the menus; **Reset Gamepad Bindings** in the launcher. Layout:
  docs/settings.md.
- Performance: the game logic runs on its own thread (Steam Deck OLED: about 60 → 88–90 frames per second at 90 Hz).
  `--single-thread` keeps the old loop.
- Interface Size offers only the sizes that differ on your screen.
- Errors are shown: the launchers show the engine's own error line, and the engine started by double-click shows a
  dialog when it cannot find the game, a mod is broken or the start map does not exist.
- Linux: X11 (XWayland) is preferred to native Wayland (a fullscreen hang on Steam Deck desktop mode);
  `SDL_VIDEO_DRIVER=wayland` chooses Wayland.
- An open combo list in Options no longer stays on the screen over the next page.
- Options: the resolution list is also filled when a mod's menu scripts lack the original's resolution filter (the
  Widescreen Mod, whose list is empty in the original).
- Windows and Linux archives: the launcher and `README.txt` at the top, the engine in the folder `HPEngine/`.

## 0.1.0-beta — 2026-11-11 (as OpenHP1)

First public beta.

- The whole campaign has been played through on macOS (Apple Silicon) on this build.
- Licensed under the GNU General Public License, version 3 or later.
- The whole game runs from your own copy of Harry Potter 1 (PC): the original UnrealScript bytecode on HPEngine's VM,
  the engine's native code ported to C#. Editions: US 1.53 — exact (the reference the port is checked against);
  UK 1.1 and the Russian EA release — supported (they play through, not yet proven exact). The edition is detected
  from your files and shown by HP1Setup and the launcher; a release HP1Setup does not know is installed and run as
  unverified, with a warning and the hashes to report (European English and other languages: please send yours).
  Modified copies (the fan 1.55, modded re-releases, changed game files) are installed and run with a warning.
- Russian release: its menu text is drawn with Liberation Sans in place of Windows' MS Sans Serif (**not original**:
  the shapes and line breaks of that text differ from the original game).
- New SDL3 frontend: SDL_GPU renderer (Metal, D3D12, Vulkan), 44.1 kHz mixer, keyboard and mouse.
- Packages for macOS Apple Silicon, Windows x64 and Linux x64 / Steam Deck; no game file is changed. HP1Setup checks
  your copy and copies the game data into a folder of its own; the macOS launcher does this and updates itself with
  signed updates. Windows and Linux are not verified on hardware yet.
- The improvements listed in README.md (Enhanced picture always on; Options → Video → Interface Size in place of Object Detail).
- Own save format, kept loadable across HPEngine versions; the original game's saves are not read.

Known issues: see README.md.

Downloads: `OpenHP1-osx-arm64.tar.gz`, `OpenHP1-win-x64.zip`, `OpenHP1-linux-x64.tar.gz` (both with HP1Setup), and
the macOS launcher `OpenHP1-Launcher-macOS.zip` (with its signature `.sig`).
