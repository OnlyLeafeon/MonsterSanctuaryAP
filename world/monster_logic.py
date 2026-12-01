"""Monster randomization and the "which monsters can the player have" logic.

The world decides where every monster appears and sends that mapping to the
client in slot data, so logic and game always agree. Logic then models each
monster that appears in an area as an event, collectable once any room of that
area is reachable, and exploration obstacles check for a monster whose ability
clears them (see rules.py).
"""
from __future__ import annotations

from random import Random
from typing import Dict, Iterable, List

from . import ability_data

# Area keys are the room-name prefixes used by regions.py and by the game's
# scene names (e.g. "MountainPath_North3" -> "MountainPath").
AREA_KEYS = [
    "MountainPath", "BlueCave", "StrongholdDungeon", "SnowyPeaks", "SunPalace",
    "AncientWoods", "HorizonBeach", "MagmaChamber", "MysticalWorkshop",
    "Underworld", "BlobBurg", "ForgottenWorld", "AbandonedTower",
]
# Eternity's End lives inside the Keeper Stronghold scenes.
ETERNITYS_END = "KeeperStronghold"
ETERNITYS_END_REGIONS = ["KeeperStronghold_EndOfTime"]

# Used by the "balanced" monster grouping: monsters only move within a tier.
TIERS = {
    "early": ["MountainPath", "BlueCave", "StrongholdDungeon"],
    "mid": ["SnowyPeaks", "SunPalace", "AncientWoods", "HorizonBeach"],
    "late": ["MagmaChamber", "MysticalWorkshop", "Underworld", "BlobBurg",
             "ForgottenWorld", "AbandonedTower"],
}

SPECTRALS = sorted(name for name, info in ability_data.monsterlist.items()
                   if "Spectral Familiars" in info["regions"])
# Never shuffled and never counted as obtainable.
UNCATCHABLE = {"Mad Lord"}

# RandomizeMonsterGrouping values (see options.py).
GROUP_REGION = 0
GROUP_BALANCED = 1
GROUP_RANDOM = 2
GROUP_REGION_SPECTRAL = 3
GROUP_BALANCED_EARLY_SPECTRAL = 4
GROUP_BALANCED_LATE_SPECTRAL = 5
GROUP_RANDOM_SPECTRAL = 6


def _area_key(region_label: str) -> "str | None":
    if region_label == "Eternity's End":
        return ETERNITYS_END
    key = ability_data.normalize_region(region_label)
    return key if key in AREA_KEYS else None


def native_monsters() -> Dict[str, List[str]]:
    """Area key -> monsters that appear there in the vanilla game."""
    natives: Dict[str, List[str]] = {key: [] for key in AREA_KEYS + [ETERNITYS_END]}
    for name, info in ability_data.monsterlist.items():
        if name in UNCATCHABLE:
            continue
        for label in info["regions"]:
            key = _area_key(label)
            if key is not None and name not in natives[key]:
                natives[key].append(name)
    for key in natives:
        natives[key].sort()
    return natives


def _wild(natives: Dict[str, List[str]]) -> List[str]:
    return sorted({name for key in AREA_KEYS for name in natives[key]})


def _bijection(pool: Iterable[str], rng: Random) -> Dict[str, str]:
    sources = sorted(set(pool))
    targets = list(sources)
    rng.shuffle(targets)
    return dict(zip(sources, targets))


def build_monster_map(grouping: int, rng: Random) -> Dict[str, Dict[str, str]]:
    """Area key -> {vanilla monster: replacement}, only listing changed monsters.

    Eternity's End (the spectral familiars) is never shuffled.
    """
    natives = native_monsters()
    per_area: Dict[str, Dict[str, str]] = {}

    if grouping in (GROUP_REGION, GROUP_REGION_SPECTRAL):
        for key in AREA_KEYS:
            pool = list(natives[key])
            if grouping == GROUP_REGION_SPECTRAL:
                pool += SPECTRALS
            per_area[key] = _bijection(pool, rng)
    elif grouping in (GROUP_BALANCED, GROUP_BALANCED_EARLY_SPECTRAL, GROUP_BALANCED_LATE_SPECTRAL):
        for tier, keys in TIERS.items():
            pool = [name for key in keys for name in natives[key]]
            if (grouping == GROUP_BALANCED_EARLY_SPECTRAL and tier == "early") or \
                    (grouping == GROUP_BALANCED_LATE_SPECTRAL and tier == "late"):
                pool += SPECTRALS
            mapping = _bijection(pool, rng)
            for key in keys:
                per_area[key] = mapping
    else:  # completely random, with or without spectrals
        pool = _wild(natives)
        if grouping == GROUP_RANDOM_SPECTRAL:
            pool += SPECTRALS
        mapping = _bijection(pool, rng)
        for key in AREA_KEYS:
            per_area[key] = mapping

    return {
        key: {src: mapping[src] for src in natives[key] if mapping.get(src, src) != src}
        for key, mapping in per_area.items()
        if any(mapping.get(src, src) != src for src in natives[key])
    }


def monsters_in_area(monster_map: Dict[str, Dict[str, str]]) -> Dict[str, List[str]]:
    """Area key -> monsters the player can meet there after randomization."""
    result = {}
    for key, names in native_monsters().items():
        changes = monster_map.get(key, {})
        result[key] = sorted({changes.get(name, name) for name in names})
    return result


# Monsters given as eggs by NPCs rather than met in encounters (so never
# shuffled). Area key -> (monster, monster needed for the trade or None).
GIFT_EGGS = [
    ("SnowyPeaks", "Shockhopper", "Dodo"),   # Lady Stasis trades it for a Dodo egg
    ("MagmaChamber", "Skorch", None),        # Bex, after a battle
]


def pick_starters(rng: Random) -> List[str]:
    """Four monsters to offer instead of the spectral familiars."""
    return rng.sample(_wild(native_monsters()), 4)


def area_regions(region_names: Iterable[str]) -> Dict[str, List[str]]:
    """Area key -> names of the regions that belong to it."""
    names = list(region_names)
    result = {key: [n for n in names if n.split("_", 1)[0] == key] for key in AREA_KEYS}
    result[ETERNITYS_END] = [n for n in ETERNITYS_END_REGIONS if n in names]
    return result


def monster_item_name(monster: str) -> str:
    return f"{monster} (Monster)"


def monster_items_for_obstacle(obstacle: str) -> List[str]:
    """Event item names of every monster whose ability clears `obstacle`."""
    abilities = set(ability_data.abilities_for_obstacle(obstacle))
    return sorted(
        monster_item_name(name)
        for name, info in ability_data.monsterlist.items()
        if name not in UNCATCHABLE and abilities & set(info["ability"])
    )
