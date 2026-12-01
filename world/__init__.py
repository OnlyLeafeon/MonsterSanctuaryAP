from typing import Any, Dict

from BaseClasses import ItemClassification, Tutorial
from Options import OptionError
from worlds.AutoWorld import World, WebWorld

from .items import MonsterSanctuaryItem, item_table, item_name_to_id, item_name_groups
from .locations import MonsterSanctuaryLocation, location_table
from .options import Goal, MonsterSanctuaryOptions, option_groups
from .regions import create_regions as build_regions
from .rules import set_rules as apply_rules, RuleFactory


_item_by_name = {item.name: item for item in item_table}


class MonsterSanctuaryWebWorld(WebWorld):
    theme = "grass"
    tutorials = [
        Tutorial(
            "Multiworld Setup Guide",
            "A guide to setting up Monster Sanctuary for Archipelago multiworld games.",
            "English",
            "setup_en.md",
            "setup/en",
            ["OnlyLeafeon", "MuratDevelopment"],
        )
    ]


class MonsterSanctuaryWorld(World):
    """
    Monster Sanctuary is a Metroidvania-style monster-taming game. Explore
    Monster Sanctuary, capture and train monsters, and take on the game's
    champions and the Mad Lord.
    """

    game = "Monster Sanctuary"
    web = MonsterSanctuaryWebWorld()
    options_dataclass = MonsterSanctuaryOptions
    options: MonsterSanctuaryOptions
    option_groups = option_groups

    location_name_to_id = {location.name: location.id for location in location_table}
    item_name_to_id = item_name_to_id
    item_name_groups = item_name_groups

    def generate_early(self) -> None:
        if self.options.goal.value != Goal.option_mad_lord:
            # Champion fights are not modelled as locations or events yet, so
            # these goals cannot be checked for beatability.
            raise OptionError(
                f"Monster Sanctuary ({self.player_name}): goal "
                f"'{self.options.goal.current_key}' is not implemented yet; use 'mad_lord'."
            )
        RuleFactory.set_seed(self.multiworld.seed_name)

    def create_item(self, name: str) -> MonsterSanctuaryItem:
        item_def = _item_by_name[name]
        return MonsterSanctuaryItem(item_def.name, item_def.classification, item_def.id, self.player)

    def create_items(self) -> None:
        item_pool = []
        for item_def in item_table:
            if item_def.classification == ItemClassification.filler:
                continue
            for _ in range(item_def.count):
                item_pool.append(self.create_item(item_def.name))

        filler_names = [
            item_def.name for item_def in item_table
            if item_def.classification == ItemClassification.filler
        ]
        remaining = len(location_table) - len(item_pool)
        for _ in range(remaining):
            item_pool.append(self.create_item(self.random.choice(filler_names)))

        self.multiworld.itempool += item_pool

    def create_regions(self) -> None:
        regions = build_regions(self)
        for location_def in location_table:
            region = regions[location_def.region]
            region.add_locations({location_def.name: location_def.id}, MonsterSanctuaryLocation)

        # Goal: beat the Mad Lord at the top of the Abandoned Tower. Reaching the
        # tower already requires the Key of Power (see regions.py).
        final = regions["AbandonedTower_Final"]
        mad_lord = MonsterSanctuaryLocation(self.player, "Defeat the Mad Lord", None, final)
        mad_lord.place_locked_item(
            MonsterSanctuaryItem("Victory", ItemClassification.progression, None, self.player)
        )
        final.locations.append(mad_lord)

    def set_rules(self) -> None:
        apply_rules(self)
        self.multiworld.completion_condition[self.player] = lambda state: state.has("Victory", self.player)

    def fill_slot_data(self) -> Dict[str, Any]:
        return {
            "goal": self.options.goal.value,
            "champreq": self.options.champreq.value,
            "startran": self.options.startran.value,
            "monrantyp": self.options.monrantyp.value,
            "monrangrp": self.options.monrangrp.value,
            "underche": self.options.underche.value,
            "forgeche": self.options.forgeche.value,
            "remlore": self.options.remlore.value,
            "scouhint": self.options.scouhint.value,
            "skillran": self.options.skillran.value,
            "eggdrop": self.options.eggdrop.value,
        }
