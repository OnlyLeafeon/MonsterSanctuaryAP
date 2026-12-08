# Monster Sanctuary plugins (.mspl)

A plugin changes the randomizer: logic, locations, regions, items, options
and how the game behaves.

**New to plugins?** Start with the
[plugin template and tutorial](https://github.com/MuratDev41/MonsterSanctuaryAP-PluginTemplate). It has an empty plugin to copy and a
commented example that goes step by step from data to game code. This page is
the full reference. One `.mspl` file holds both halves. The **apworld**
reads the generation side, and the **game mod** reads the game side. Use the
same file in both places.

## Installing a plugin

| Side | Folder |
|---|---|
| apworld | `msplugins` next to `monster_sanctuary.apworld` (usually `Archipelago/custom_worlds/msplugins`) |
| game mod | `msplugins` next to `MonsterSanctuaryAP.dll` (`Monster Sanctuary/BepInEx/plugins/msplugins`, created on first start) |

- **Who installs it:** whoever generates the seed needs the plugin in the
  apworld's folder. Every player needs it in the game's folder. The server
  doesn't need it, because the plugin's items and locations are saved in the
  generated multiworld.
- **Plugins are on by default.** Every installed plugin is on for every
  Monster Sanctuary player. A player turns plugins off in their yaml:

  ```yaml
  Monster Sanctuary:
    disabled_plugins: [example]
  ```

- **Version check:** the seed records which plugins, and which versions, each
  player used. When you connect, the game compares that list with its own
  plugins. If a plugin is missing or has a different version, the connection
  text at the top left turns yellow and lists the problem.
- **Website generation:** generation on archipelago.gg can't see your
  plugins, so generate locally (`Generate.py`, or the Archipelago launcher)
  when you use them.

## What's in a .mspl

A `.mspl` is a zip file. While you write a plugin, a **folder** whose name
ends in `.mspl` works too.

```
manifest.json        required
data.json            changes written as data, read by both sides
world/__init__.py    Python code for generation (optional)
world/*.py           more Python modules, imported relatively
mod/*.dll            .NET code for the game (optional)
anything else        your own files (read them with read_file / ReadFile)
```

Pack a folder with `python tools/pack_mspl.py plugins/myplugin`. The packed
file leaves out the C# project (`mod/src`), `bin/`, `obj/` and `__pycache__`.

### manifest.json

```json
{
  "id": "myplugin",
  "name": "My Plugin",
  "version": "1.0.0",
  "author": "you",
  "description": "What it does.",
  "api_version": 1,
  "priority": 0
}
```

- `id`: lowercase letters, digits, `_`, `-` or `.`. It must be unique, and it
  is the name players use in `disabled_plugins`.
- `priority`: plugins with a higher priority load first. Plugins with the
  same priority load in id order.
- `api_version`: the plugin API the plugin needs. If it is newer than what the
  apworld or mod supports, the plugin is skipped.

If a plugin is broken, it is skipped with an error in the log, and the other
plugins still load.

### IDs

New items and locations need Archipelago IDs that nothing else uses. The
built-in IDs are 69000–69157 for items and 4560001–4700055 for locations.
Pick your own range, for example 7000000 and up. The example plugin uses
7000001 and 7000101. A plugin whose IDs or names clash with the world or with
an earlier plugin is skipped as a whole.

## data.json

Every key is optional. Room and region names are the world's region names
(see `world/regions.py`), such as `MountainPath_North2`. The part of a name
before the first `_` is the **area**, such as `MountainPath`.

```jsonc
{
  // ---- items ----
  "items": [
    {"id": 7000001, "name": "Potion Bundle", "classification": "useful", "count": 1,
     "groups": ["Bundles"],
     "grant": {"item": "Small Potion", "quantity": 3}}
  ],
  "item_counts": {"Sanctuary Token": 4},      // copies of an existing item in the pool (0 removes it)
  "remove_items": ["Craft Box"],              // also stops it being picked as random filler
  "start_items": ["Double Jump Boots"],

  // ---- regions and connections ----
  "regions": ["MyArea_Room1"],
  "connections": [{"from": "MountainPath_North1", "to": "MyArea_Room1", "logic": "DJ", "two_way": true}],
  "disconnect": [{"from": "BlueCave_North1", "to": "BlueCave_Switches"}],
  "entrance_logic": [{"from": "BlueCave_North1", "to": "BlueCave_Switches", "logic": "BCK1", "mode": "replace"}],

  // ---- locations ----
  "locations": [
    {"id": 7000101, "name": "(MP) My Check", "region": "MountainPath_North2", "logic": "BW",
     "progress_type": "default",                   // default | priority | excluded
     "chest": {"scene": "MountainPath_North2", "id": 12},   // game side: a chest that sends this check
     "gift":  {"scene": "MountainPath_North2", "id": 345},  // or an NPC gift (GrantItemsAction id)
     "pin":   {"x": 0, "y": 1}}                              // map tracker cell (scene defaults to the chest's or gift's)
  ],
  "remove_locations": ["(MP) West Corridor"],     // the game then keeps that chest's vanilla item
  "location_logic": [{"location": "(MP) Monk Room", "logic": "DJ", "mode": "add"}],
  "events": [{"name": "Lever Pulled", "region": "MyArea_Room1", "item": "Lever", "logic": "GS"}],

  // ---- logic ----
  "tokens": {
    "items": {"PB": ["Potion Bundle", 1]},           // "PB" in logic = has 1 Potion Bundle
    "obstacles": {"WALL": "Breakable Walls"}          // any monster whose ability clears that obstacle (names: RuleFactory.obstacle_table)
  },
  "area_requirements": {"MyArea": {"entry": "DJ", "checks": "S"}},

  // ---- options and slot data ----
  "options": [
    {"name": "my_toggle", "type": "toggle", "display_name": "My Toggle", "default": false,
     "description": "Shown in the yaml template."},
    {"name": "my_count", "type": "range", "min": 0, "max": 10, "default": 3},
    {"name": "my_mode", "type": "choice", "choices": ["easy", "hard"], "default": "easy"},
    {"name": "my_text", "type": "text", "default": ""}
  ],
  "slot_data": {"anything": "the game side can read"},

  // ---- game side only ----
  "flags": {"set": ["SomeStoryFlag"], "clear": ["OtherFlag"], "ints": {"SomeCounter": 1}}
}
```

What each key does:

- **classification**: `filler`, `useful`, `progression`, `trap`,
  `progression_skip_balancing` or `skip_balancing`. An item's copies go into
  the pool, and random filler is reduced to make room for them.
- **grant**: what the game gives when the item arrives. It can be
  `{"item": "<game item name>", "quantity": n}`, `{"gold": n}`,
  `{"flag": "<progress flag>", "value": true}`, or `{"items": [ … ]}` for
  several of these. If an item has no `grant`, its name must be a game item's
  name, or plugin code must handle it (see `RegisterItem`).
- **Logic strings**: these use the world's tokens, such as
  `"DJ | BW & S"`, `"!DJ"` and parentheses. See `RuleFactory` in
  `world/rules.py` for the built-in tokens: items such as `DJ`, `WU` and
  `BCK3`, and obstacles such as `BW`, `S` and `DL`. Your own tokens work
  anywhere once you define them.
- **mode** for `location_logic`: `add` (the default) means the location also
  needs this. `replace` means the location needs only this, on top of
  reaching its region.
- **mode** for `entrance_logic`: `replace` is the default. Use `add` to
  require this on top of the existing rule.
- **area_requirements**: `entry` goes on every entrance into the area's
  rooms. `checks` goes on every location there. Either one replaces the base
  world's rule for that area.
- **Left-out areas**: when the Underworld or Forgotten World is left out by
  options, plugin locations in that area are left out too.
- **Option values**: the game receives them in slot data as
  `plugin_options[<plugin id>][<option name>]`. `slot_data` arrives as
  `plugin_data[<plugin id>]`.
- **flags**: these only apply while the current save's seed uses the plugin.

## Python: the world side

`world/__init__.py` can define `register(api)`, which runs once when the
apworld loads, and **hook functions** named after generation steps. Each
hook gets the player's `world` (a `MonsterSanctuaryWorld`), and it only runs
for players who have the plugin on.

```python
def register(api):
    api.add_item(7000002, "Lucky Charm", "useful", count=2)
    api.add_location(7000102, "(KS) Secret Shelf", "KeeperStronghold_Library", logic="DJ")
    api.add_item_token("LC", "Lucky Charm")
    api.set_location_logic("(MP) Monk Room", "LC", mode="add")

    @api.on("generate_early")
    def early(world):
        world.my_value = world.random.randint(1, 5)


def set_rules(world):          # hooks can also be plain functions
    ...


def fill_slot_data(world, slot_data):
    slot_data["plugin_data"].setdefault("myplugin", {})["value"] = world.my_value
```

**Hooks** run in this order. For each step, a `before_<step>` hook runs
before the world does its part and the plain `<step>` hook runs after:

| Step | Extra arguments |
|---|---|
| `generate_early` | none |
| `create_regions` | `regions` (name → Region), after hook only |
| `create_items` | `pool` (list of items, edit it in place), after hook only |
| `set_rules` | none |
| `connect_entrances`, `generate_basic`, `pre_fill`, `post_fill` | none |
| `fill_slot_data` | `slot_data` (dict, edit it in place) |
| `generate_output` | `output_directory` |

**Rules and the map tracker.** Rules set in `data.json` (and with `api.set_location_logic` /
`api.set_entrance_logic`) are sent to the game's map tracker automatically.
A rule your own Python sets with `add_rule`/`set_rule` can't be sent, so the
tracker shows that location as "maybe". To make it show properly, set it
through `logic_export` with a description of what it checks:

```python
from worlds.monster_sanctuary.logic_export import note_add

def set_rules(world):
    location = world.multiworld.get_location("(MP) Some Chest", world.player)
    note_add(location, lambda state: state.has("Blob Key", world.player), {"has": "Blob Key", "n": 1})
    # clauses: "DJ | BW" (logic tokens), {"has": item, "n": count},
    # {"reach": [regions]} (any), {"reach_all": [regions]}
```

**Game-side details come from data.json or C# only.** The game mod doesn't
run Python. An item or location you add from Python still needs its
game-side details from data.json (`grant`, `chest`, `gift`, `pin`) or from
your C# code (`RegisterItem`, `CheckLocation`). Otherwise the game won't know
what the item gives or when the check happens. The example above pairs with
the C# example below.

**`api` methods**, matching the `data.json` keys:

- Items: `add_item`, `set_item_count`, `remove_item`, `add_start_item`.
- Locations and events: `add_location`, `remove_location`,
  `set_location_logic`, `add_event`.
- Regions: `add_region`, `connect`, `disconnect`, `set_entrance_logic`,
  `set_area_requirement`.
- Logic tokens: `add_item_token`, `add_obstacle_token`.
- Options and slot data: `add_option(name, OptionClass)` for any Archipelago
  option class, and `add_slot_data`.
- Hooks: `hook(step, function)`, or the `on(step)` decorator.
- Plugin files and logging: `read_file`, `read_json`, `logger`.

**Inside hooks** you have the full world: `world.multiworld`,
`world.player`, `world.options`, `world.random`, `world.monster_map`, and
the world's modules (`rules.rf` for logic strings, `regions`, `locations`,
`items`). `world.active_plugins` lists the plugins this player uses.

The plugin package is imported as `_msplugins.<id>`, so
`from .helper import x` works between your own modules.

## C#: the game side

Put one or more .NET Framework 4.7.2 DLLs in `mod/`. At startup the mod:

1. loads each assembly;
2. applies its `[HarmonyPatch]` classes;
3. creates every public class that implements `IMsPlugin` and calls its
   `Load` method.

```csharp
using MonsterSanctuaryAP.Plugins;

public class MyPlugin : IMsPlugin
{
    public void Load(MsPluginContext context)
    {
        context.RegisterItem("Lucky Charm", showPopup => context.GiveGameItem("Small Potion", 2, showPopup));
        context.SceneLoaded += scene =>
        {
            if (scene == "KeeperStronghold_Library" && context.IsActive)
                context.CheckLocation(7000102);
        };
    }
}
```

**`MsPluginContext`** gives you:

- **Plugin details:** `Id`, `Name`, `Version`, `Manifest`, `Data` (the
  plugin's data.json), `Archive`, `Log` and `Harmony`.
- **`IsActive`:** whether the current save's seed uses this plugin. Offline,
  the save remembers this from its last connection.
- **Slot data:** `Options` holds this player's values for the plugin's
  options, and `SlotData` holds `plugin_data[id]`.
- **Events:** `Connected`, `Tick`, `SceneLoaded`, `ItemApplied` and
  `LocationsChecked`. Except for `Tick` and `SceneLoaded`, they only fire
  while the plugin is active.
- **Items and checks:** `RegisterItem`, `GiveGameItem`, `CheckLocation`,
  `IsLocationChecked`, `AddChestLocation`, `AddGiftLocation` and
  `AddMapPin`.
- **Flags:** `SetFlag` and `SetInt`, which override progress flags while
  the plugin is active.
- **Files:** `HasFile`, `ReadFile` and `ReadText` read files inside the
  .mspl.

The rest of the mod's public API is there too. `ApState` covers the session,
slot data and checks; `ItemGranter` covers items and the save; `Locations`
and `MapPins` cover the map. You can also patch the game itself with Harmony.

**Building:** see `plugins/example/mod/src/ExamplePlugin.csproj`. It
references the game's `Assembly-CSharp.dll`, BepInEx, Harmony and
`MonsterSanctuaryAP.dll`, with `Private=false`, and builds into `mod/`. Set
`Game` to your install folder if it is somewhere else.

## Example

`plugins/example` is the tutorial plugin from the
[template repo](https://github.com/MuratDev41/MonsterSanctuaryAP-PluginTemplate), with a project file that builds against this repo's mod.
It uses every part of the system:

- **data.json:** an item that gives 3 Small Potions, a location, a logic
  token, a range option, a flag and slot data.
- **World hook:** a hook that edits logic and slot data.
- **DLL:** sends the location when you reach Mountain Path North 2, gives
  the option's gold, and includes a Harmony patch.

`plugins/test_everything.mspl` is the plugin the world's tests use. It
covers regions, connections, removals, area rules, events and start items.
To run those tests:

```
python tools/pack_mspl.py plugins/example <dir>/example.mspl
cp -r plugins/test_everything.mspl <dir>/
MSPLUGINS_DIR=<dir> python -m pytest worlds/monster_sanctuary/test
```
