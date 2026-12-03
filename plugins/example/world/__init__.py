"""World (apworld) side of the example plugin.

Tutorial step 3. data.json already adds an item, a location, a logic token, an
option and slot data, with no code at all. This file shows what code adds:

- register(api) runs once, when the apworld loads. It can add anything
  data.json can (api.add_item, api.add_location, api.connect, ...).
- Functions named after a generation step are hooks. They run while a seed is
  generated, for every player who has this plugin on. Each one gets that
  player's world (MonsterSanctuaryWorld), so it can change anything about it.
"""


def register(api):
    # Shows up in the generator's output, so you can see the plugin loaded.
    api.logger.info("example plugin registered")


def set_rules(world):
    # Runs after the world has set every rule. data.json put the welcome check
    # in MountainPath_North2; here we make sure it needs nothing else.
    location = world.multiworld.get_location("(Example) Mountain Path Welcome", world.player)
    location.access_rule = lambda state: True


def fill_slot_data(world, slot_data):
    # slot_data is what the game receives when it connects. Plugin data lives
    # under plugin_data[<plugin id>]; the game side reads it as context.SlotData.
    slot_data.setdefault("plugin_data", {}).setdefault("example", {})["hooked"] = True
