# Monster Sanctuary Archipelago

An [Archipelago](https://archipelago.gg) multiworld randomizer for
[Monster Sanctuary](https://store.steampowered.com/app/814370/Monster_Sanctuary/).
It has two parts:

- **The world** (`world/`): the `monster_sanctuary.apworld` that Archipelago uses
  to generate seeds. It holds the locations, items, logic and options.
- **The mod** (`mod/`): a BepInEx 5 plugin that connects the game to an
  Archipelago server. It sends checks, gives you received items and applies the
  seed's randomization.

## Download

Get the latest release from the
[Releases page](https://github.com/OnlyLeafeon/MonsterSanctuaryAP/releases):

- `MonsterSanctuaryAP-vX.Y.Z.zip`: the mod
- `monster_sanctuary.apworld`: the world

Setup steps are in [world/docs/setup_en.md](world/docs/setup_en.md). In short:

1. Install [BepInEx 5.4.x (x64)](https://github.com/BepInEx/BepInEx/releases) into
   the Monster Sanctuary folder. Start the game once so BepInEx creates its folders.
2. Extract the mod zip into the same folder. That puts four DLLs in `BepInEx/plugins/`.
3. Put `monster_sanctuary.apworld` in Archipelago's `custom_worlds` folder
   (Archipelago 0.6.7 or newer) and generate a game from a player YAML.
4. In game, click the Archipelago box in the top-left corner and enter the
   server, slot name and password.

## Features

- **Locations:** 487 chests and 55 NPC gifts. Underworld and Forgotten World
  chests are optional and off by default. Left-out chests are removed from the game.
- **Goals:**
  - Defeat the Mad Lord.
  - Defeat the Mad Lord after beating a set number of champions; the mod gives
    you the Key of Power once you reach that number.
  - Defeat all 26 champions.
- **Logic** is built from the game's own data: room connections, the monsters in
  each room, and the exploration abilities that clear obstacles. Stricter
  per-chest requirements come from the community requirements sheet.
- **Randomization:** wild monsters (by region, balanced by stage, or completely
  random, optionally with the spectral familiars), the starting familiar, and
  monster skill trees. The world picks the placement and sends it to the game,
  so logic and the game always agree.
- **In game:**
  - Chests and gifts say who an item belongs to.
  - Received items go straight into your inventory and are listed in an item
    feed. Popups wait until you are standing or swimming.
  - Checks made offline are sent when you reconnect. Items are never given twice.
  - The minimap counts checks done and checks left, and the map marks cells
    that still have checks, NPC gifts included. Markers show how many are in
    logic with your items ("2 Checks (1 in logic)"); green means something
    there is in logic.
  - Optional: every monster drops its egg; DeathLink.

## Options

| YAML key | Option | What it does |
| --- | --- | --- |
| `goal` | Goal | `mad_lord`, `mad_lord_and` or `all_champions` |
| `champreq` | Champions Required for goal | Champions needed for `mad_lord_and` (1-26) |
| `startran` | Randomize Familiar | Offers four random monsters instead of the spectral familiars |
| `monrantyp` | Type of Monster Randomization | `off` or a shuffle chosen by the world |
| `monrangrp` | Monster Grouping | Which monsters can swap with which |
| `skillran` | Randomize Skill Trees | Shuffles monster skill trees |
| `ability_lock` | Ability Lock | Explore abilities need unlock items: `off`, `type`, `ability`, `species`, `progression` or `combo` |
| `champran` | Randomize Champions | `off`, `shuffle` (champions swap rooms) or `any` (any monster can be a champion) |
| `underche` | Include Underworld | Underworld chests are locations (default off) |
| `forgeche` | Include Forgotten World | Forgotten World chests are locations (default off) |
| `remlore` | Remove Story | Story events count as already seen, so they no longer block paths (default on) |
| `eggdrop` | Always drops eggs | Every defeated monster adds its egg to the rewards |
| `death_link` | Death Link | Losing a battle is shared with other DeathLink players |
| `disabled_plugins` | Disabled Plugins | Installed plugins this player does not use |

`scouhint` (Hints) is accepted but does nothing yet.

## Plugins

Plugins (`.mspl` files) can change logic, locations, regions, items and
options, and add game code. One file works on both sides. Put it in an
`msplugins` folder next to `monster_sanctuary.apworld` and in an `msplugins`
folder next to `MonsterSanctuaryAP.dll`.

To write one, start from the
[plugin template](https://github.com/MuratDev41/MonsterSanctuaryAP-PluginTemplate). It has an empty plugin to copy and a step-by-step
tutorial plugin. [docs/plugins.md](docs/plugins.md) is the full reference.

## Known limitations

- Champion fights count as soon as their room is reachable; team strength is
  not considered.
- The `dynamic` and `vanilla_rando` monster randomization types both act as a
  fixed shuffle.
- Post-game NPC gifts keep their vanilla items. The Cryomancer's shifted-egg
  rewards never hold progression.
- The two Dragon Lord costume chests in Magma Chamber are not locations.

## Building from source

### World

The world is a normal Archipelago world package. To test it, copy (or link)
`world/` into an Archipelago checkout as `worlds/monster_sanctuary`, then run:

```powershell
python -m pytest worlds/monster_sanctuary/test
```

To build the `.apworld`, zip the folder so that the zip contains a top-level
`monster_sanctuary/` folder, and rename the `.zip` to `.apworld`.

### Mod

Requirements: the .NET SDK (or Visual Studio) and Monster Sanctuary with BepInEx
installed. The project targets .NET Framework 4.7.2 and references the game's
DLLs at the default Steam path
(`C:\Program Files (x86)\Steam\steamapps\common\Monster Sanctuary`). If your
game is somewhere else, change the `HintPath` entries in
`mod/MonsterSanctuaryAP/MonsterSanctuaryAP.csproj`.

```powershell
cd mod/MonsterSanctuaryAP
dotnet build
```

The output is in `bin/Debug/`. Copy `MonsterSanctuaryAP.dll`,
`Archipelago.MultiClient.Net.dll`, `Newtonsoft.Json.dll` and
`websocket-sharp.dll` into `BepInEx/plugins/`. Use the net35 builds of
Archipelago.MultiClient.Net and Newtonsoft.Json from `mod/packages`. The game
has no `System.Numerics`, so other builds fail to load.

## Credits

- OnlyLeafeon and MuratDevelopment.
- Location data, gift IDs and ideas from the original Monster Sanctuary
  Archipelago client
  ([archived fork](https://github.com/OnlyLeafeon/archipelago-monstersanctuary)).
- Per-chest requirements from the Monster Sanctuary community requirements sheet.
