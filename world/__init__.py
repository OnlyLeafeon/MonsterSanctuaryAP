from typing import Any, Dict, List

from BaseClasses import ItemClassification, Tutorial
from worlds.AutoWorld import World, WebWorld

from .items import MonsterSanctuaryItem, item_table, item_name_to_id, item_name_groups
from .locations import MonsterSanctuaryLocation, location_table
from .monster_logic import (GIFT_EGGS, area_regions, build_monster_map, monster_item_name, monster_rooms,
                            pick_starters, scene_regions)
from .champions import BLOB_MONUMENTS, CHAMPION_EVENT, CHAMPIONS, MONUMENT_EVENT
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
    location_count: int
    starters: List[str]
    option_groups = option_groups

    location_name_to_id = {location.name: location.id for location in location_table}
    item_name_to_id = item_name_to_id
    item_name_groups = item_name_groups

    def generate_early(self) -> None:
        # Where every monster appears. Sent to the client in slot data, so the
        # game uses exactly the placement that logic was built on.
        self.monster_map = {}
        if self.options.monrantyp.value != RandomizeMonstersType.option_off:
            self.monster_map = build_monster_map(self.options.monrangrp.value, self.random)
        self.starters = pick_starters(self.random) if self.options.startran.value else []

    def create_item(self, name: str) -> MonsterSanctuaryItem:
        item_def = _item_by_name[name]
        return MonsterSanctuaryItem(item_def.name, item_def.classification, item_def.id, self.player)

    def excluded_areas(self) -> set:
        """Areas whose chests are not locations, from the Include ... options."""
        areas = set()
        if not self.options.underche.value:
            areas.add("Underworld")
        if not self.options.forgeche.value:
            areas.add("ForgottenWorld")
        return areas

    def create_items(self) -> None:
        # "Mad lord and" champions: the Key of Power is given by the client once
        # enough champions are beaten (an event in logic), not found in a chest.
        skipped = {"Key of Power"} if self.options.goal.value == Goal.option_mad_lord_and else set()
        item_pool = []
        for item_def in item_table:
            if item_def.classification == ItemClassification.filler or item_def.name in skipped:
                continue
            for _ in range(item_def.count):
                item_pool.append(self.create_item(item_def.name))

        filler_names = [
            item_def.name for item_def in item_table
            if item_def.classification == ItemClassification.filler
        ]
        remaining = self.location_count - len(item_pool)
        for _ in range(remaining):
            item_pool.append(self.create_item(self.random.choice(filler_names)))

        self.multiworld.itempool += item_pool

    def create_regions(self) -> None:
        regions = build_regions(self)
        excluded = self.excluded_areas()
        self.location_count = 0
        for location_def in location_table:
            if location_def.region.split("_", 1)[0] in excluded:
                continue
            region = regions[location_def.region]
            region.add_locations({location_def.name: location_def.id}, MonsterSanctuaryLocation)
            self.location_count += 1

        # One event per monster, collected once any room where it is met (after
        # randomization) is reachable. Exploration obstacles check for these
        # (see rules.py). Starting familiars are not counted: the player picks
        # one of four, so logic cannot know which. Events are parented to Menu
        # so that reaching *any* of those rooms counts.
        anchor = regions["Menu"]
        regions_of_room = scene_regions(name for name in regions if name != "Menu")
        for monster, rooms in monster_rooms(self.monster_map).items():
            targets = [region for room in rooms for region in regions_of_room.get(room, [])]
            if not targets:
                continue
            event = MonsterSanctuaryLocation(self.player, f"Meet {monster}", None, anchor)
            event.access_rule = (
                lambda state, targets=targets: any(state.can_reach_region(t, self.player) for t in targets)
            )
            event.place_locked_item(MonsterSanctuaryItem(
                monster_item_name(monster), ItemClassification.progression, None, self.player))
            anchor.locations.append(event)

        rooms_by_area = area_regions(regions)
        met = monster_rooms(self.monster_map)
        for area, monster, trade_for in GIFT_EGGS:
            if trade_for is not None and trade_for not in met:
                continue  # nothing to trade for it in this seed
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

        # Champion fights: one event each, in the fight's room.
        for room, champion in CHAMPIONS:
            targets = regions_of_room.get(room, [])
            assert targets, f"no region for champion room {room}"
            event = MonsterSanctuaryLocation(self.player, f"Defeat {champion}", None, anchor)
            event.access_rule = (
                lambda state, targets=targets: any(state.can_reach_region(t, self.player) for t in targets)
            )
            event.place_locked_item(MonsterSanctuaryItem(CHAMPION_EVENT, ItemClassification.progression, None, self.player))
            anchor.locations.append(event)

        # Blob monuments (need the Blob Key): all three open Blob Burg.
        for room, colour in BLOB_MONUMENTS:
            targets = regions_of_room[room]
            event = MonsterSanctuaryLocation(self.player, f"Activate {colour} Blob Monument", None, anchor)
            event.access_rule = (
                lambda state, targets=targets: state.has("Blob Key", self.player)
                and any(state.can_reach_region(t, self.player) for t in targets)
            )
            event.place_locked_item(MonsterSanctuaryItem(MONUMENT_EVENT, ItemClassification.progression, None, self.player))
            anchor.locations.append(event)

        if self.options.goal.value == Goal.option_mad_lord_and:
            # The client hands over the Key of Power at the champion threshold.
            needed = self.champions_required()
            event = MonsterSanctuaryLocation(self.player, f"Defeat {needed} Champions", None, anchor)
            event.access_rule = lambda state: state.has(CHAMPION_EVENT, self.player, needed)
            event.place_locked_item(MonsterSanctuaryItem("Key of Power", ItemClassification.progression, None, self.player))
            anchor.locations.append(event)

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
        if self.options.goal.value == Goal.option_all_champions:
            total = len(CHAMPIONS)
            self.multiworld.completion_condition[self.player] = lambda state: state.has(CHAMPION_EVENT, self.player, total)
        else:
            self.multiworld.completion_condition[self.player] = lambda state: state.has("Victory", self.player)

    def champions_required(self) -> int:
        return min(self.options.champreq.value, len(CHAMPIONS))

    def fill_slot_data(self) -> Dict[str, Any]:
        return {
            "goal": self.options.goal.value,
            "champreq": self.champions_required(),
            # The champion of each counted fight, as the game names it.
            "champions": [champion for _, champion in CHAMPIONS],
            "startran": self.options.startran.value,
            "monrantyp": self.options.monrantyp.value,
            "monrangrp": self.options.monrangrp.value,
            "underche": self.options.underche.value,
            "forgeche": self.options.forgeche.value,
            "remlore": self.options.remlore.value,
            "scouhint": self.options.scouhint.value,
            "skillran": self.options.skillran.value,
            "eggdrop": self.options.eggdrop.value,
            "death_link": self.options.death_link.value,
            # Area key (room-name prefix) -> {vanilla monster name: replacement}.
            "monster_map": self.monster_map,
            # Monster names to offer in place of the four spectral familiars.
            "starters": self.starters,
        }
