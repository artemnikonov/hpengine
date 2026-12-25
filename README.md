# HPEngine

<p align="center">
  <img src="images/hpengine-banner.jpg" alt="HPEngine: Philosopher's Stone, Chamber of Secrets and Prisoner of Azkaban" width="100%">
</p>

<p align="center">
  <a href="../../releases"><img alt="Latest release" src="https://img.shields.io/github/v/release/artemnikonov/hpengine?include_prereleases&label=release"></a>
  <a href="LICENSE"><img alt="License: GPL-3.0" src="https://img.shields.io/badge/license-GPL--3.0-blue"></a>
  <img alt="Platforms: macOS, Windows, Linux" src="https://img.shields.io/badge/platforms-macOS%20%7C%20Windows%20%7C%20Linux-lightgrey">
</p>

<p align="center">
  <b>The original games, checked against the originals.</b><br>
  <sub>An unofficial fan project, not affiliated with or endorsed by Warner Bros., Electronic Arts or KnowWonder.
  See <a href="#legal">Legal</a>.</sub>
</p>

HPEngine is an unofficial, open-source replacement for the engine behind the first three Harry Potter PC games
(Electronic Arts; Unreal Engine 1 and 2). It contains nothing of the games: it reads the maps, scripts, textures,
sounds and music from **a copy you own** and runs them on new code.

Version **1.4.0** · [Changelog](CHANGELOG.md)

## Quick start

1. **Download** the launcher for your system from [Releases](../../releases):
   macOS `HPEngine-Launcher-macOS.zip` · Windows `HPEngine-win-x64.zip` · Linux / Steam Deck `HPEngine-linux-x64.tar.gz`.
2. **Add your game.** Start the launcher, pick the **Harry Potter 1**, **2** or **3** tab and drop your CD, game
   folder or installer onto the window. The launcher never changes your files.
3. **Play.**

First launch: the builds are not signed. macOS: **System Settings → Privacy & Security → Open Anyway**. Windows
SmartScreen: **More info → Run anyway**. Step by step for each system, the Steam Deck, and running without the
launcher: [docs/install.md](docs/install.md).

## Status

| game | status |
|---|---|
| Harry Potter 1 (Philosopher's / Sorcerer's Stone) | **playable** |
| Harry Potter 2 (Chamber of Secrets) | **playable** |
| Harry Potter 3 (Prisoner of Azkaban) | **playable** |

| system | status |
|---|---|
| macOS, Apple Silicon | developed and played on |
| macOS, Intel | universal launcher; untested on a real Intel Mac |
| Windows x64 | supported (D3D12) |
| Linux x64 / Steam Deck | supported, natively on the Deck (no Proton; Vulkan) |

**You need your own copy** of each game. **Editions.** The retail PC discs of all three games are supported, with the
language choice they offer (English, French, German, Italian, Spanish, Portuguese, Dutch, Swedish, Norwegian, Danish,
Finnish, Polish, Czech, Russian, Japanese, Korean, Chinese); the Thai discs are not supported. Full list:
[docs/editions.md](docs/editions.md). Any other edition just installs and plays; if you like,
[tell us](#reporting-a-bug) how it went.

## Highlights

- **Native**: Apple Silicon and Intel Macs, Windows, Linux; no Wine, no emulator, no CD or SafeDisc check.
- **The games' own code**: the shipped scripts run unchanged; the engine is rewritten from the original binaries and
  checked against them function by function and frame by frame. Logic, physics, timing and saves behave as in the original games.
- **Modern displays**: any resolution, wide screen without stretching, sharp interface, smooth motion at high refresh
  rates while the game logic keeps a fixed pace.
- **Launcher**: one tab per game with its own look; installs all three games, picks the game's language when the disc has
  several, switches mods on and off, keeps itself up to date; interface in English, Russian, German, Spanish, French,
  Italian, Polish or Portuguese; mouse, keyboard or gamepad.
- **Smooth**: the game logic holds 60 ticks per second (Prisoner of Azkaban: up to 90) and smooth motion follows your
  display's refresh rate; made to run
  well on a Steam Deck and on weak hardware.
- **Gamepad** support, mods, and the original's developer console and cheats.

Everything HPEngine does differently from the original is listed, marked "not original", in
[docs/differences.md](docs/differences.md).

## Screenshots

### Harry Potter and the Philosopher's Stone

<table>
  <tr>
    <td><img src="images/astronomy-tower-moon.jpg" alt="The Astronomy Tower at night" width="100%"></td>
    <td><img src="images/troll-doorway.jpg" alt="The troll in the doorway" width="100%"></td>
  </tr>
  <tr>
    <td><img src="images/common-room-fireplace.jpg" alt="The Gryffindor common room" width="100%"></td>
    <td><img src="images/library.jpg" alt="The library" width="100%"></td>
  </tr>
  <tr>
    <td><img src="images/norbert-charlie-moon.jpg" alt="Norbert is handed over to Charlie's friends on the Astronomy Tower" width="100%"></td>
    <td><img src="images/wingardium-rooftops.jpg" alt="The rooftops of the Wingardium Leviosa challenge" width="100%"></td>
  </tr>
  <tr>
    <td><img src="images/great-staircase-hall.jpg" alt="The entrance hall and the grand staircase" width="100%"></td>
    <td><img src="images/mirror-of-erised.jpg" alt="The Mirror of Erised" width="100%"></td>
  </tr>
</table>
<p align="center"><sub>HPEngine at 1920x1080 with the US 1.53 game files. Game content © its owners.</sub></p>

### Harry Potter and the Chamber of Secrets

<table>
  <tr>
    <td><img src="images/hp2-privet-drive-house.jpg" alt="Number four, Privet Drive at night" width="100%"></td>
    <td><img src="images/hp2-great-hall.jpg" alt="The Great Hall at the start of term" width="100%"></td>
  </tr>
  <tr>
    <td><img src="images/hp2-staff-table.jpg" alt="Dumbledore, Snape and Sprout at the staff table" width="100%"></td>
    <td><img src="images/hp2-great-hall-students.jpg" alt="Fred and George among the students in the Great Hall" width="100%"></td>
  </tr>
  <tr>
    <td><img src="images/hp2-dueling-club.jpg" alt="Harry on the Dueling Club stage" width="100%"></td>
    <td><img src="images/hp2-lockhart-corridor.jpg" alt="Lockhart and Ron in the corridor" width="100%"></td>
  </tr>
  <tr>
    <td><img src="images/hp2-slytherin-statue.jpg" alt="The statue of Slytherin in the Chamber" width="100%"></td>
    <td><img src="images/hp2-tom-riddle.jpg" alt="Tom Riddle in the Chamber" width="100%"></td>
  </tr>
</table>
<p align="center"><sub>HPEngine at 1920x1080 with the English retail game files. Game content © its owners.</sub></p>

### Harry Potter and the Prisoner of Azkaban

<table>
  <tr>
    <td><img src="images/hp3-express-viaduct.jpg" alt="The Hogwarts Express crosses a viaduct at dawn" width="100%"></td>
    <td><img src="images/hp3-castle-facade.jpg" alt="The castle front with the great clock" width="100%"></td>
  </tr>
  <tr>
    <td><img src="images/hp3-boggart-dementor.jpg" alt="The boggart takes the shape of a Dementor" width="100%"></td>
    <td><img src="images/hp3-hagrid-buckbeak.jpg" alt="Hagrid introduces Buckbeak to the class" width="100%"></td>
  </tr>
  <tr>
    <td><img src="images/hp3-lupin-sirius.jpg" alt="Lupin and Sirius Black in the Shrieking Shack" width="100%"></td>
    <td><img src="images/hp3-werewolf.jpg" alt="The werewolf rises over the black dog" width="100%"></td>
  </tr>
  <tr>
    <td><img src="images/hp3-night-roofs.jpg" alt="Buckbeak over the moonlit castle roofs" width="100%"></td>
    <td><img src="images/hp3-sirius-moon.jpg" alt="Sirius flies away on Buckbeak against the full moon" width="100%"></td>
  </tr>
</table>
<p align="center"><sub>HPEngine at 1920x1080 with the English retail game files. Game content © its owners.</sub></p>

## Controls, settings and mods

Keyboard and mouse work as in the original; **Alt+Enter** toggles fullscreen. A gamepad works out of the box. Layout,
interface size (menus, text and the HUD), the original-look mode and other settings: [docs/settings.md](docs/settings.md).

Mods (the first two games) are switched on and off in the launcher (**Mods** on the game's tab) without changing your game copy. Small mods
(scripts, textures, translations, maps) are the ones expected to work. Details and what is known not to work:
[docs/mods.md](docs/mods.md).

## Known issues

- macOS and Windows builds are not signed: Gatekeeper and SmartScreen warn on first launch.
- Modified copies (fan patches, re-releases) also run; if something breaks, check it on an unmodified copy before
  reporting it.
- Prisoner of Azkaban: no Mods page.

## Reporting a bug

Please [open an issue](../../issues/new/choose) with:

- **the game, edition and system** (the launcher and the first lines of the log name the edition);
- **where and what**: the map or place in the story, what you did, what happened, what you expected;
- **the log** of that session: launcher **Settings → Files → Open Logs Folder**, the newest `run_<date>_<time>.log` (it may contain
  your user name; remove it if you prefer);
- **a save** close to the problem, if there is one (launcher **Settings → Files → Open Saved Games Folder**).

Questions and help with setup: [Discussions](../../discussions).

## FAQ

**Where do I get the games?** You need the original PC release: the CD or a copy installed from it. The games are not
sold digitally. "Abandonware" is not a legal status: the games are still under copyright, so HPEngine cannot include or
link their files.

**No disc drive?** Install the game, or copy its CD, on a computer that has one and bring over the game folder.

**Is this the PS1 / PS2 game?** No: the **PC** games, which differ from the console versions.

**Is it an emulator?** No. It is a new engine that runs the games' own scripts and data; the original engine's
functions are rewritten from the original PC binaries and checked against them.

**My disc is in another language.** Every retail PC disc edition is recognised; the Launcher asks which language to
install when the disc has several, and the **Language** row on each game's tab switches between them afterwards. List: [docs/editions.md](docs/editions.md).

**Where is the game installed?** In HPEngine's own folder (on Windows `%LOCALAPPDATA%\HPEngine`), so your original
install stays untouched. **Install location…** on a game's tab picks another folder before installing. **Settings → Data Folder** moves everything
(games, saves, settings) to another folder or drive, and **portable mode** keeps it all next to the Launcher, for a USB
stick; details in [docs/install.md](docs/install.md).

**Do saves from the original games work?** No: HPEngine has its own save format; its saves stay loadable in later
versions.

**iPhone, iPad, Android?** An **experimental** iOS build of HP1 can be built from source with Xcode
([docs/building.md](docs/building.md)); it is not tested or supported, and there is no store version. No Android.

**Is this legal?** HPEngine contains no code, data or assets of the games; it runs a copy you own. See [Legal](#legal).

**Does it go online?** Only to check GitHub for a new HPEngine version and download a signed update. It sends no
statistics and collects no data.

## More

[Install in detail](docs/install.md) · [Editions](docs/editions.md) · [Settings](docs/settings.md) ·
[Mods](docs/mods.md) · [Differences from the original](docs/differences.md) ·
[Bugs of the original](docs/original-bugs.md) · [Building from source](docs/building.md) ·
[How the original engine works](docs/README.md) · [Architecture](docs/architecture.md) ·
[Contributing](docs/contributing.md)

## Credits, license, legal

- HPEngine: Artem Nikonov and contributors. Original games: KnowWonder, published by Electronic Arts; Unreal Engine 1 and 2
  by Epic Games. Third-party components: [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).
- The source code is under the GNU General Public License, version 3 or later ([LICENSE](LICENSE)). Copyright (C) 2026
  Artem Nikonov and HPEngine contributors. The license covers the port's code only and grants no rights to the
  original games or their files.

### Legal

HPEngine is a fan project. It is not affiliated with, endorsed by or sponsored by Warner Bros. Entertainment, Wizarding
World Digital, Electronic Arts, KnowWonder, Epic Games or J.K. Rowling. Harry Potter names and marks are trademarks of
their owners. This repository contains no game assets, code or data of the original games. Do not open issues asking
for game files.
