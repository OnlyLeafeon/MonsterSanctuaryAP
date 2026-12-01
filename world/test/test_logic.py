import json

from . import MonsterSanctuaryTestBase
from .. import ability_data
from ..monster_logic import (ENCOUNTERS, GIFT_EGGS, covers_every_obstacle, monster_item_name,
                             native_monsters)
from ..rules import RuleFactory


class TestDefault(MonsterSanctuaryTestBase):
    """WorldTestBase also runs: all locations reachable with all items, something
    reachable with nothing, and a full fill."""

    def test_goal_needs_key_of_power(self) -> None:
        from BaseClasses import CollectionState
        pool = [item for item in self.multiworld.itempool if item.player == self.player]
        state = CollectionState(self.multiworld)
        self.assertFalse(self.multiworld.can_beat_game(state))
        for item in pool:
            if item.name != "Key of Power":
                state.collect(item, True)
        self.assertFalse(self.multiworld.can_beat_game(state), "beatable without the Key of Power")
        state.collect(next(item for item in pool if item.name == "Key of Power"), True)
        self.assertTrue(self.multiworld.can_beat_game(state))

    def test_every_obstacle_is_clearable_with_everything(self) -> None:
        self.collect_all_but([])
        for token, obstacle in RuleFactory.obstacle_table.items():
            rule = RuleFactory.build_rule(token, self.player)
            self.assertTrue(rule(self.multiworld.state), f"{token} ({obstacle}) can never be cleared")

    def test_slot_data_is_json(self) -> None:
        slot_data = self.world.fill_slot_data()
        self.assertEqual(json.loads(json.dumps(slot_data)), slot_data)
        self.assertEqual(slot_data["monster_map"], {})
        self.assertEqual(slot_data["starters"], [])


class TestData(MonsterSanctuaryTestBase):
    run_default_tests = False

    def test_encounter_monsters_are_known(self) -> None:
        for scene, room in ENCOUNTERS.items():
            for name in room["wild"] + room["champion"]:
                self.assertIn(name, ability_data.monsterlist, f"{name} in {scene}")

    def test_gift_egg_trades_exist(self) -> None:
        wild = {name for names in native_monsters().values() for name in names}
        for _, monster, trade_for in GIFT_EGGS:
            self.assertIn(monster, ability_data.monsterlist)
            if trade_for:
                self.assertIn(trade_for, wild)

    def test_vanilla_placement_covers_every_obstacle(self) -> None:
        self.assertTrue(covers_every_obstacle({}))


class _Randomized(MonsterSanctuaryTestBase):
    run_default_tests = False
    grouping = 0

    @property
    def options(self):
        return {"monrantyp": "per_slot", "monrangrp": self.grouping, "startran": True, "skillran": True}

    def test_reachable_and_slot_data(self) -> None:
        if type(self) is _Randomized:
            return
        self.collect_all_but([])
        unreachable = [loc.name for loc in self.multiworld.get_locations(self.player)
                       if not loc.can_reach(self.multiworld.state)]
        self.assertEqual(unreachable, [])
        slot_data = self.world.fill_slot_data()
        self.assertTrue(slot_data["monster_map"], "monsters were not shuffled")
        self.assertEqual(len(slot_data["starters"]), 4)
        for area, changes in slot_data["monster_map"].items():
            for src, dst in changes.items():
                self.assertIn(src, ability_data.monsterlist)
                self.assertIn(dst, ability_data.monsterlist)
        # every shuffled-in monster is something logic knows how to collect
        self.assertTrue(all(monster_item_name(m) for m in slot_data["starters"]))


class TestRegion(_Randomized):
    grouping = 0


class TestBalanced(_Randomized):
    grouping = 1


class TestCompletelyRandom(_Randomized):
    grouping = 2


class TestRegionSpectral(_Randomized):
    grouping = 3


class TestBalancedEarlySpectral(_Randomized):
    grouping = 4


class TestBalancedLateSpectral(_Randomized):
    grouping = 5


class TestRandomSpectral(_Randomized):
    grouping = 6


class TestUnimplementedGoal(MonsterSanctuaryTestBase):
    run_default_tests = False

    def test_champion_goals_rejected(self) -> None:
        from Options import OptionError
        for goal in (1, 2):
            self.world.options.goal.value = goal
            with self.assertRaises(OptionError):
                self.world.generate_early()


def _location_areas(test) -> set:
    return {loc.parent_region.name.split("_", 1)[0]
            for loc in test.multiworld.get_locations(test.player) if loc.address is not None}


class TestAreasOffByDefault(MonsterSanctuaryTestBase):
    def test_underworld_and_forgotten_world_excluded(self) -> None:
        areas = _location_areas(self)
        self.assertNotIn("Underworld", areas)
        self.assertNotIn("ForgottenWorld", areas)
        # The Underworld Key stays: its door guards rooms whose monsters still count.
        self.assertIn("Underworld Key", [i.name for i in self.multiworld.itempool])
        real = [loc for loc in self.multiworld.get_locations(self.player) if loc.address is not None]
        self.assertEqual(len(real), len([i for i in self.multiworld.itempool if i.player == self.player]))


class TestAreasOn(MonsterSanctuaryTestBase):
    options = {"underche": True, "forgeche": True}

    def test_all_locations_present(self) -> None:
        from ..locations import location_table
        real = [loc for loc in self.multiworld.get_locations(self.player) if loc.address is not None]
        self.assertEqual(len(real), len(location_table))
        self.assertIn("Underworld", _location_areas(self))
        self.assertIn("ForgottenWorld", _location_areas(self))
        self.assertIn("Underworld Key", [i.name for i in self.multiworld.itempool])


class TestOnlyUnderworld(MonsterSanctuaryTestBase):
    options = {"underche": True}

    def test_only_underworld_present(self) -> None:
        areas = _location_areas(self)
        self.assertIn("Underworld", areas)
        self.assertNotIn("ForgottenWorld", areas)
