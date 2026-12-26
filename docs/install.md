# Installing HPEngine

Back to the [README](../README.md).

You need your own copy of the game: see [Editions](editions.md). HPEngine never changes it: it only reads it and
copies the game data into a folder of its own.

The launcher installs all three games, each from its own tab, and each tab refuses the other game's copy:

- **Harry Potter 1** takes the CD, the game's installer, an installed game folder, a `.zip` of the game folder (and, on
  macOS, a disc image).
- **Harry Potter 2** takes an installed game folder of any edition, or a CD whose setup is an InstallShield archive
  (unpacked, never run). A disc in another installer format: install the game with the disc's `Setup.exe` first (on
  Linux or the Steam Deck through Proton or Wine) and add the installed folder. Then start a **New Game** or
  **Load Game** from the tab.

- **Harry Potter 3** takes the same: CD, disc image, installer, installed folder or `.zip`. Multi-language discs ask
  which language to install.

Pick your system. The launcher is the easy way; the last ways are for people who prefer the terminal.

## macOS (Apple Silicon and Intel)

1. Download `HPEngine-Launcher-macOS.zip` from [Releases](https://github.com/artemnikonov/hpengine/releases) and unpack it.
2. Move **HPEngine Launcher** to Applications and open it. It is not signed by Apple, so the first time macOS blocks
   it: open **System Settings → Privacy & Security** and click **Open Anyway**
   (or run `xattr -dr com.apple.quarantine "/Applications/HPEngine Launcher.app"`).
3. Pick the game's tab, drop your copy of the game onto the launcher window (or click **Choose…**), click **Install**,
   then **Play**.

The launcher keeps itself up to date and only installs updates signed by HPEngine.

## Windows

1. Download `HPEngine-win-x64.zip` from [Releases](https://github.com/artemnikonov/hpengine/releases) and unpack it into an **empty folder**. Inside are
   `HPEngine Launcher.exe`, `README.txt` and the folder `HPEngine\`; keep them together. No admin rights needed.
2. Run `HPEngine Launcher.exe`. The files are not signed: if SmartScreen warns, choose **More info → Run anyway**.
3. Pick the game's tab and drop your copy of the game onto the launcher window, or add it with **Choose folder…** (an
   installed game, or the CD drive) or **Choose files…** (HP1: the game's `Setup.exe` or a `.zip`); click
   **Install**, then **Play**. A disc image: double-click it to mount it, then add the new drive.

## Linux / Steam Deck

1. Download `HPEngine-linux-x64.tar.gz` from [Releases](https://github.com/artemnikonov/hpengine/releases) and unpack it into an empty folder
   (`tar -xzf HPEngine-linux-x64.tar.gz`, or **Extract** in the file manager). Inside are `HPEngine-Launcher`,
   `README.txt` and the folder `HPEngine/`; keep them together.
2. Run `HPEngine-Launcher` (double-click; if the file manager asks, choose **Execute**, or allow running it in the
   file's properties). Needs a Vulkan driver.
3. Pick the game's tab and add your game with **Choose folder…** or **Choose files…** (or drop it onto the window),
   click **Install**, then **Play**. A disc image (`.iso`, `.bin`+`.cue`, `.mdf`+`.mds`) can be added as it is.

Steam Deck: in Desktop Mode, close Steam and choose **Settings → Launcher → Add to Steam…** in the launcher (it keeps a backup of
Steam's shortcut list), or in Steam → **Add a Game → Add a Non-Steam Game…** → browse to `HPEngine-Launcher`. Then
start it from the Steam library (in Game Mode, and in Desktop Mode too). Started from Steam, the Deck's controls work
as a gamepad; started from a desktop shortcut, Steam keeps its desktop layout (trackpad as mouse, triggers as clicks)
until you hold the **≡** (Options) button.

The launcher keeps itself up to date on Windows and Linux too (signed updates only; the game data, saves and settings
are in your user folder and stay). A 0.2.0 launcher on Windows or Linux does not update itself: download and unpack
the new archive over it once.

## Without the launcher: Harry Potter 1 (Windows, Linux)

From the unpacked folder, in a terminal:

```sh
HPEngine/HP1Setup <game folder, CD, installer or .zip>   # checks the copy, copies the data into HPEngine/game/
HPEngine/HPEngine                                        # plays
```

(Windows: `HPEngine\HP1Setup.exe`, `HPEngine\HPEngine.exe`.) A game installer (Inno Setup `Setup.exe` with its `.bin`
files, or InstallShield `data1.cab`) is unpacked, never run. HP1Setup prints the edition it found and refuses to write
into a folder that holds a game it did not install.

On Linux with a touch screen and a gamepad connected at start (a Steam Deck), a finger taps the menus and traces the
spell patterns of Harry Potter 1; nothing is drawn on the screen and the gamepad plays as usual (`--no-touch-controls`
turns it off). Without a gamepad add `--touch-controls`: the on-screen controls then appear after the first touch. No SDL
environment variable is needed.

## Without the launcher: Harry Potter 2

```sh
HPEngine/HP1Setup --game hp2 --dest <folder> <game folder or CD>
HPEngine/HPEngine --root <folder>
```

## Manually, into your game folder: Harry Potter 1 (all systems)

If you already have the game installed (or its installed folder copied from a Windows PC), HPEngine can run it in
place. The **game folder** is the one with `System/` and `Maps/`.

1. Download the archive for your system from [Releases](https://github.com/artemnikonov/hpengine/releases): `HPEngine-win-x64.zip`,
   `HPEngine-linux-x64.tar.gz`, or for macOS `HPEngine-osx-arm64.tar.gz` (Intel Mac: `HPEngine-osx-x64.tar.gz`).
2. Unpack it **into the game folder**. Nothing in it overwrites a game file.
3. Run it:
   - Windows: `HPEngine Launcher.exe` (unpacked into a game folder it works with that game: nothing is installed and
     it never removes your folder), or `HPEngine\HPEngine.exe` directly.
   - Linux / Steam Deck: `./HPEngine-Launcher`, or `./HPEngine/HPEngine`. On a case-sensitive file system keep the
     original file names exactly (`System`, `Maps`, `Lev_Tut1.unr`, ...).
   - macOS: this archive has no launcher and no wrapper folder: `tar -C <game folder> -xzf HPEngine-osx-arm64.tar.gz`,
     then `xattr -dr com.apple.quarantine <game folder>` and run `./HPEngine` from Terminal.

The engine also takes the game folder as `--root <game folder>`. If the game is not found, HPEngine shows what is
missing and exits with code 4.

## Where things are

| | macOS | Windows | Linux / Steam Deck |
|---|---|---|---|
| HP1 game folder (launcher; default, or the folder chosen with **Install location…** before installing) | `~/Library/Application Support/HPEngine/game` | `%LOCALAPPDATA%\HPEngine\game` | `~/.local/share/HPEngine/game` |
| HP1 saves | `<game folder>/Save/` | same | same |
| HP1 settings and logs | `<game folder>/HPEngineData/` (logs in `logs/`) | same | same |
| HP1 mods | `<game folder>/Mods/` | same | same |
| HP2 mods | `<HP2 game folder>/Mods/` (default `HP2Data/game/Mods/`; list: `HP2Data/HPEngineData/Mods.ini`) | same | same |
| HP3 (launcher): game, saves, settings, logs | `~/Library/Application Support/HPEngine/HP3Data/` (`game/`, `HPEngineData/`) | `%LOCALAPPDATA%\HPEngine\HP3Data\` | `~/.local/share/HPEngine/HP3Data/` |
| HP2 (launcher) | `~/Library/Application Support/HPEngine/HP2Data/` | `%LOCALAPPDATA%\HPEngine\HP2Data\` | `~/.local/share/HPEngine/HP2Data/` |

All of these live in one **data folder**: by default `~/Library/Application Support/HPEngine` (macOS),
`%LOCALAPPDATA%\HPEngine` (Windows), `~/.local/share/HPEngine` (Linux / Steam Deck). The table shows the default.

### Data folder and portable mode

**Settings → Launcher → Data Folder** (the same on every game's tab) shows where the data folder is and changes it:

- **Change Folder…** moves the games, saves and settings to a folder you choose, for example on another drive or an SD card.
  The Launcher shows both folders and the size first. It copies, checks every copied file, switches to the new folder and
  only then removes the old copy; **Cancel**, a full disk or an unplugged drive leave the old folder as it was and in use.
  **Start Empty** leaves your data where it is and starts fresh in the new folder. A folder that already has other files
  gets an `HPEngine` subfolder. A folder that already holds HPEngine data is used as it is, and your current data stays
  where it was (nothing is merged or overwritten).
- **Use the Default Folder…** moves everything back.
- **Turn On Portable Mode…** keeps everything in `PortableData` next to the Launcher (macOS: next to `HPEngine Launcher.app`),
  marked by an empty `portable.txt` beside it, and writes nothing to your user folder. Copy the Launcher's folder to a USB
  stick or an external drive and it runs from there on another computer with the same system, whatever the drive's letter
  or mount point. To start portable on a new stick without moving anything, create an empty `portable.txt` next to the Launcher.
  The Windows and Linux Launchers still use the system's temporary folder while they update themselves.
- **Open Data Folder** opens it.

The Launcher restarts after a change. It refuses a folder inside your original game, inside the Launcher itself, or one
it cannot write to (on Windows `Program Files` needs administrator rights: put a portable Launcher somewhere else).
If the chosen folder is not there at start (the drive is not connected), the Launcher says so and offers **Try Again**,
**Locate Folder…** and **Use the Default Folder…**; it never creates a new empty one in its place. On macOS, move a
downloaded Launcher out of Downloads (or into Applications) once before turning portable mode on: macOS runs an app it has
just unpacked from a hidden read-only copy.

A game installed with **Install location…** outside the data folder stays where it is when the data folder moves. On a
computer with several users each user has their own data folder by default, so saves and settings are per user; users
who choose the same data folder share everything in it.

**Install location…** (in the drop zone on each game's tab before that game is installed) takes an empty folder; a
folder with other files in it is refused. If you move an installed game yourself, choose its new folder there and the
Launcher uses it where it is.

Harry Potter 2 is installed into `HP2Data/game` beside the first game's default folder, or into the folder chosen with
**Install location…** on its tab; its saves and settings stay in `HP2Data/Save` and `HP2Data/HPEngineData` wherever the
game is, kept when you install again or remove the game (unless you ask to delete them too).

Without the launcher the HP1 game folder is `HPEngine/game/` (HP1Setup) or your own game folder (manual install). The
launcher's **Settings → Files** opens the saves and the logs folder. The shipped `.ini` files are never rewritten. Saves are in
HPEngine's own format: they stay loadable across HPEngine versions, but saves of the original games are not read.

## Game language

The launcher's **Language** row lists the languages included in your game files (it is shown only when there is
more than one). Select one before pressing
**Play**; the choice is remembered. For multilingual discs, the language is read from each numbered `System` folder's
`Default.ini`, rather than assuming folder `0` is the language you want. The corresponding text, dialogue, menu art
and splash are used together. **Game default** restores the original data selection.

No language files are downloaded. If your copy contains only one language, you need your own game data containing
another language to use it. Original files stay unchanged: the engine builds a working copy (links where available) in
`HPEngineData/modroot`, and applies enabled mods after the selected language. As in the original game, a package with
the language's suffix (such as `AllDialog.fin_uax`) is opened before the plain one (`AllDialog.uax`). Saves stay in the
normal `Save` folder; selecting a language does not change the list of script mods recorded in saves. Removing a
selected language is reported as an error until you select an available language or **Game default**.

The launcher separates multilingual data from its engine family. For example, the Nordic language set shares the
engine family called **UK 1.1**; that match does not identify a UK disc. **Different data** means the Nordic files
differ from that family's reference manifest, which alone does not establish that a disc was modified. The language
set is detected from installed files; identifying an exact source image requires its volume information and hashes.

