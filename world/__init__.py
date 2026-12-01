from typing import Any, Dict, List

from BaseClasses import ItemClassification, Tutorial
from Options import OptionError
from worlds.AutoWorld import World, WebWorld

from .items import MonsterSanctuaryItem, item_table, item_name_to_id, item_name_groups
from .locations import MonsterSanctuaryLocation, location_table
from .monster_logic import (GIFT_EGGS, area_regions, build_monster_map, monster_item_name, monsters_in_area,
                            pick_starters)
from .options import Goal, MonsterSanctuaryOptions, RandomizeMonstersType, option_groups
from .regions import create_regions as build_regions
from .rules import set_rules as apply_rules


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
    monster_map: Dict[str, Dict[str, str]]
    starters: List[str]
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

        # Where every monster appears. Sent to the client in slot data, so the
        # game uses exactly the placement that logic was built on.
        self.monster_map = {}
        if self.options.monrantyp.value != RandomizeMonstersType.option_off:
            self.monster_map = build_monster_map(self.options.monrangrp.value, self.random)
        self.starters = pick_starters(self.random) if self.options.startran.value else []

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

        # One event per monster the player can meet in an area, collected once
        # any room of that area is reachable. Exploration obstacles check for
        # these (see rules.py). Starting familiars are not counted: the player
        # picks one of four, so logic cannot know which.
        rooms_by_area = area_regions(regions)
        for area, monsters in monsters_in_area(self.monster_map).items():
            rooms = rooms_by_area.get(area)
            if not rooms:
                continue
            # Parented to Menu so that reaching *any* room of the area counts.
            anchor = regions["Menu"]
            for monster in monsters:
                event = MonsterSanctuaryLocation(self.player, f"{area} - {monster} Encounter", None, anchor)
                event.access_rule = (
                    lambda state, rooms=rooms: any(state.can_reach_region(room, self.player) for room in rooms)
                )
                event.place_locked_item(MonsterSanctuaryItem(
                    monster_item_name(monster), ItemClassification.progression, None, self.player))
                anchor.locations.append(event)

        for area, monster, trade_for in GIFT_EGGS:
            rooms = rooms_by_area[area]
            needed = monster_item_name(trade_for) if trade_for else None
            event = MonsterSanctuaryLocation(self.player, f"{area} - {monster} Egg", None, regions["Menu"])
            event.access_rule = (
                lambda state, rooms=rooms, needed=needed:
                (needed is None or state.has(needed, self.player))
                and any(state.can_reach_region(room, self.player) for room in rooms)
            )
            event.place_locked_item(MonsterSanctuaryItem(
                monster_item_name(monster), ItemClassification.progression, None, self.player))
            regions["Menu"].locations.append(event)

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
            # Area key (room-name prefix) -> {vanilla monster name: replacement}.
            "monster_map": self.monster_map,
            # Monster names to offer in place of the four spectral familiars.
            "starters": self.starters,
        }
