# Mods

Back to the [README](../README.md).

Existing mods can be switched on and off without changing your game copy, for Philosopher's Stone and Chamber of Secrets in the same way (Prisoner of Azkaban has no Mods page). Each game
tab has a **Mods** row that opens its Mods page:

1. **Add Mod…** (or drop the mod onto the Mods page) takes the mod's folder, its `.zip`, `.7z` or `.rar` archive, or a
   single game file such as a map (`.unr`). The launcher copies it into `Mods/<mod name>/` in that game's folder; one
   wrapper folder around the mod (as in `Mod-v1.zip/Mod-v1/System/...`) is dropped. A mod's installer (`.exe`) is
   never run: unpack the mod first. You can also put the files into the folder yourself (**Open Mods Folder**). Loose
   packages such as `HPBase.u` are fine: each file goes where the game itself looks for that kind of file.
2. Switch the mod on (or add `Enabled=<mod name>` under `[Mods]` in `Mods.ini`; see [Where things are](install.md#where-things-are)).
   When two mods change the same file, the launcher numbers the enabled mods in apply order and the higher number wins;
   the Mods page names two enabled mods with the same file. **×** on a mod's row removes it (to the Trash / Recycle Bin).

A mod that adds its own maps: choose the map in **Start map** next to **Play** (without the launcher:
`--map <map name>`).

Your saved games stay in the same place with or without mods. A save made with a different set of script mods
restarts its level from the beginning, with the progress you had when you entered it; the game says so at the top of
the screen. A save made by 0.1.0 loads only with the mods off.

Mods are experimental: a mod may not work. Small mods (changed scripts, textures, translations, single maps) are the ones to
expect to work. Checked on 0.3.0: every map of 11 popular mods, including Restored + Free Play, loads, except two maps
named `Entry` (they have no player start; the original stops on them too) and Sofas and Armchairs, which needs a class
from Harry Potter 2. Mods made for the fan 1.55 may misbehave on 1.53. If a mod fails, the launcher shows the reason:
please report it with the mod's name. Check any other bug without mods before reporting it.

HPEngine runs mods made for the original games' engines. Mods that require a different fan-made engine, such as
Metallicafan212's Harry Potter 2 engine (HP2 PC Extended and other mods built for it), are not supported: their packages
use a newer format, and the launcher shows "was made for a newer HP2 engine and does not run in HPEngine" under such a mod.
Play those in the engine they were made for.
