"""The prehistoric skill tree as the calculator sees it: prices and what each rank does.
Copied by hand from TowerDefenseBootstrap.cs (2026-11-27); keep it in step when the tree changes.
"""
import math
from dataclasses import dataclass
from sim import Stats, TUNING


@dataclass
class Node:
    id: str
    ranks: int
    cost: float
    growth: float = 1.2
    currency: str = "KE"
    costs: tuple = None
    needs: str = None            # prerequisite node
    needs_max: bool = False      # the prerequisite must have all its ranks (a second window)
    extra_currency: str = None
    extra_cost: float = 0.0
    extra_costs: tuple = None

    def price(self, rank):
        if self.costs:
            return self.costs[rank]
        return max(1, math.ceil(self.cost * self.growth ** rank - 1e-9))

    def extra_price(self, rank):
        if self.extra_costs:
            return self.extra_costs[rank]
        return self.extra_cost


import json as _json
from pathlib import Path as _Path


def _load_shared_nodes():
    json_path = _Path(__file__).resolve().parents[2] / "Assets" / "Resources" / "SkillTreeNodes.json"
    data = _json.loads(json_path.read_text(encoding="utf-8"))
    out = []
    for e in data["nodes"]:
        costs = tuple(e["costs"]) if e.get("costs") else None
        extra_costs = tuple(e["extra_costs"]) if e.get("extra_costs") else None
        needs = e.get("needs") or None
        out.append(Node(
            e["id"],
            int(e["ranks"]),
            float(e["cost"]),
            float(e.get("growth", 1.2)),
            e.get("currency", "KE"),
            costs=costs,
            needs=needs,
            needs_max=bool(e.get("needs_max", False)),
            extra_currency=e.get("extra_currency") or None,
            extra_cost=float(e.get("extra_cost", 0.0)),
            extra_costs=extra_costs,
        ))
    return out


_N = _load_shared_nodes()
NODES = {n.id: n for n in _N}
# Bought with Kill Essence but adding a whole tower: the buyer values them by a run.
TOWER_NODES = {"slingers_unlock", "slingers_towers", "cave_more"}


# The main number of each special, as in the game now (2026-11-28). tune.py changes these to find
# the numbers that give every special the same power per sigil.
KNOBS = dict(
    mam_base_dmg=float(TUNING["towers"].get("mammothBaseDamage", 3.15)),
    mam_block=12,            # goblins a fighting mammoth holds
    slam_targets=14,         # Rearing Slam: goblins it hits as a charge ends
    slam_more=4,             # more a rank
    slam_radius=2.0,         # metres ahead
    slam_mult=2.0,           # times the mammoth's damage
    slam_stun=0.2,           # base stun seconds
    slam_stun_step=0.16,     # +0.16 s per rank up to 1.0 s
    mam_base_hp=float(TUNING["towers"].get("mammothBaseHealth", 50.0)),          # its own health
    mam_base_cd=float(TUNING["towers"].get("mammothBaseCooldown", 13.8)),        # seconds until the next mammoth
    rider_base=2.0,          # Slingers on its Back: damage of a stone
    rider_step=0.8,          # Riders' Stones: more a rank
    rider_targets=2,         # goblins a rider's stone hits
    armor_dmg=0,             # Armoured Mammoth: no bonus damage (pure defense/ram)
    armor_hp=20,             # Armoured Mammoth: base armour
    crew_price=1,            # Extra Slinger: (1, 3, 6) Sigils
    ricochet_frac=float(TUNING["towers"]["ricochetBaseDamagePercent"]),
    ricochet_chance=12,      # % per stone; Lucky Bounce +5% chance a rank, up to 37%
    ricochet_step_chance=5,  # Lucky Bounce: +% bounce chance a rank
    ricochet_step_dmg=float(TUNING["towers"]["ricochetStepDamagePercent"]),
    shrapnel_chance=8,       # % per stone; Brittle Stones +3 a rank, Cracked Flint +4 a rank, up to 43%
    shrapnel_frac=38,        # % of the hit the first pebble deals
    shrapnel_more_chance=4,  # Cracked Flint: +% chance a rank
    shrapnel_more_dmg=6,     # Cracked Flint: +% pebble damage a rank
    volley_price=4,          # Sigils for Volley
    volley_chance=12,        # deterministic cadence % (about every 8th spear at base)
    pierce_keep=30,          # % of the damage the next goblin takes (up to 55%)
    pierce_count=2,          # goblins a spear passes through
    heavy_frac=6,            # % of the spear's damage the shake deals
    stun_chance=12,          # % per stone
    stun_vuln=0,              # % more damage a stunned goblin takes
    stun_splash=8,           # % of the stone the stunned around take
    stun_opt=None,           # tuning: (knob, value)
    precise_chance=6,        # % per spear
    poison_dps=0.9,
    big_game_mult=float(TUNING["towers"].get("spearBigGameMult", 3.2)),  # times the damage against heavy enemies
    torch_dps=2.5,
    shield_pct=15,           # % less damage taken
    chief_aura=10,           # % harder hits near the chief
    chief_targets=2,         # goblins a blow of the chief hits
    chief_mult=1.1,          # his blow, times a caveman's
    chief_speed=1.0,         # his blows a second, times a caveman's
    chief_opt=None,          # tuning: (targets, mult, speed) at once
    # Group versions (trial 2026-11-28); group=0 keeps the single-target specials of the game.
    group=1,
    stun_group=6,            # goblins behind the target stunned with it
    precise_pierce=2,        # goblins a critical spear passes through
    poison_cloud=3,          # goblins the poison cloud reaches
    stagger_seconds=0.0,     # Big Game: unchanged in the game (user, 2026-11-28: kept for orcs and the boss); trial 2.0
    stagger_group=0,
    shield_block=0.0,        # Shields: unchanged in the game (user, 2026-11-28); trial 3.0
    torch_targets=6,         # Torches: goblins at the cave set alight at once
)


def stats(r, extra=None):
    """r: node id -> rank. extra: test-only additions such as {"caves": 2}."""
    g = lambda k: r.get(k, 0)
    extra = extra or {}
    s = Stats()
    s.slingers = g("slingers_unlock") + g("slingers_towers")
    crew = min(8, 2 + 2 * g("slingers_crew"))
    s.stone = 6.0 * (1 + 0.12 * g("slingers_damage"))
    s.sling_interval = (1 / 1.15 ** 2) / (1 + 0.08 * g("slingers_speed")) * 2 / crew
    s.sling_range_bonus = 0.4 * g("slingers_range")
    if g("slingers_stun"):
        s.stun_chance = (KNOBS["stun_chance"] + 4 * g("slingers_stun_chance")) / 100
        s.stun_seconds = 0.7 + 0.15 * g("slingers_stun_time")
        if KNOBS["group"]:
            s.stun_group = KNOBS["stun_group"]
        s.stun_vuln = KNOBS["stun_vuln"] / 100
        s.stun_splash = KNOBS["stun_splash"] / 100
        if KNOBS.get("stun_opt"):
            setattr(s, KNOBS["stun_opt"][0], KNOBS["stun_opt"][1] / 100)
    if g("slingers_ricochet"):
        s.ricochet = 1 + g("slingers_ricochet_bounces")
        s.ricochet_frac = (KNOBS["ricochet_frac"] + KNOBS["ricochet_step_dmg"] * g("slingers_ricochet_damage")) / 100
        s.ricochet_chance = (KNOBS["ricochet_chance"] + KNOBS["ricochet_step_chance"] * g("slingers_ricochet_damage")) / 100
    if g("slingers_shrapnel"):
        s.shrapnel = 1 + g("slingers_shrapnel_count")
        s.shrapnel_frac = (KNOBS["shrapnel_frac"] + KNOBS["shrapnel_more_dmg"] * g("slingers_shrapnel_chance_more")) / 100
        s.shrapnel_chance = (KNOBS["shrapnel_chance"] + 3 * g("slingers_shrapnel_damage") + KNOBS["shrapnel_more_chance"] * g("slingers_shrapnel_chance_more")) / 100
    s.throwers = (g("spear_unlock") + g("spear_more") if g("spear_unlock") else 0) + extra.get("throwers", 0)
    s.thrower_damage = 15.5 * (1 + 0.08 * g("spear_damage"))
    spear_crew = min(8, 1 + g("spear_crew"))
    s.thrower_interval = float(TUNING["towers"].get("spearBaseFireInterval", 1.38)) / (1 + 0.08 * g("spear_speed")) / spear_crew
    s.thrower_range_bonus = 0.5 * g("spear_range")
    base_spear_pierce = int(TUNING["towers"].get("spearBasePierce", 0))
    s.pierce = base_spear_pierce
    if g("spear_pierce"):
        s.pierce = base_spear_pierce + KNOBS["pierce_count"] + g("spear_pierce_count")
        s.pierce_keep = min(1.0, (KNOBS["pierce_keep"] + 5 * g("spear_pierce_keep")) / 100)
    s.heavy_mult = float(TUNING["towers"].get("spearBaseHeavyMult", 1.0))
    if g("spear_big_game"):
        s.heavy_mult = KNOBS["big_game_mult"] + 0.25 * g("spear_big_game_damage")
        w = g("spear_big_game_weight")
        s.armor_damage_bonus = (0.40 + 0.05 * (w - 1)) if w > 0 else 0.0
        if KNOBS["group"]:
            s.stagger_seconds = KNOBS["stagger_seconds"]
            s.stagger_group = KNOBS["stagger_group"]
    if g("spear_poison"):
        s.poison_dps = KNOBS["poison_dps"] + 0.4 * g("spear_poison_damage")
        s.poison_seconds = 3.0 + 0.4 * g("spear_poison_time")
        sp_slow = g("spear_poison_slow")
        s.poison_slow = (0.10 + 0.076 * (sp_slow - 1)) if sp_slow > 0 else 0.0
        s.poison_weaken = 0.06 * g("spear_poison_weaken")
        if KNOBS["group"]:
            s.poison_cloud = KNOBS["poison_cloud"]
    s.caves = (g("cave_unlock") + g("cave_more") if g("cave_unlock") else 0) + extra.get("caves", 0)
    s.cavemen = min(5, 1 + g("cave_capacity"))
    s.caveman_hp = float(TUNING["towers"].get("cavemanBaseHp", 30.0)) * (1 + 0.04 * g("cave_health"))
    s.caveman_damage = float(TUNING["towers"].get("cavemanBaseDamage", 3.0)) * (1 + 0.04 * g("cave_damage"))
    s.caveman_block = 5 + g("cave_hold")
    s.respawn = 8 / 1.5 * max(0.1, 1 - 0.10 * g("cave_respawn"))
    s.chief = bool(g("cave_chief"))
    s.chief_aura = (KNOBS["chief_aura"] + 10 * g("cave_chief_aura")) / 100 if s.chief else 0
    s.chief_hp = 1 + 0.08 * g("cave_chief_health")
    if s.chief:
        s.chief_targets = KNOBS["chief_targets"]
        s.chief_mult = KNOBS["chief_mult"]
        s.chief_speed = KNOBS["chief_speed"]
        if KNOBS.get("chief_opt"):
            s.chief_targets, s.chief_mult, s.chief_speed = KNOBS["chief_opt"]
    if g("cave_shields"):
        s.shield = (KNOBS["shield_pct"] + 3 * g("cave_shields_strong")) / 100
        s.thorns = 0.10 * g("cave_shields_hide")
        if KNOBS["group"]:
            s.shield_block = KNOBS["shield_block"]
    if g("cave_torches"):
        s.torch_dps = KNOBS["torch_dps"] + 0.25 * g("cave_torches_hot")
        s.torch_seconds = 3.0 + 0.5 * g("cave_torches_long")
        if KNOBS["group"]:
            s.torch_targets = KNOBS["torch_targets"]
    s.spear = 12 * (1 + 0.10 * g("rock_damage"))
    s.spear_cooldown = 0.7 * max(0.1, 1 - 0.06 * g("rock_cooldown"))
    s.spear_count = 1 + (g("spear_volley") + g("spear_volley_more")) * min(100, KNOBS["volley_chance"] + 5 * g("spear_volley_chance") + 5 * g("spear_volley_chance_more")) / 100
    if g("spear_heavy"):
        s.splash_radius = 0.5 + 0.3 * g("spear_heavy_reach")
        s.splash_frac = (KNOBS["heavy_frac"] + 4 * g("spear_heavy_power")) / 100
        s.splash_targets = 6 + 2 * g("spear_heavy_targets")
    if g("spear_precise"):
        s.crit_chance = (KNOBS["precise_chance"] + 2 * g("spear_precise_chance")) / 100
        s.crit_mult = 3 + 0.25 * g("spear_precise_damage")
        if KNOBS["group"]:
            s.crit_pierce = KNOBS["precise_pierce"]
    # Auto Throw: the spear throws itself as fast as the fastest clicking would (user, 2026-11-28:
    # a comfort for the player, not a power).
    s.auto = bool(g("spear_auto"))
    s.wall = (20 + 5 * g("wall_health") + 10 * g("wall_health_more")) if g("wall_unlock") else 0
    if g("mammoth_unlock"):
        s.mammoths = 1 + g("mammoth_extra_pen")
        s.mam_max_active = 1 + g("mammoth_herd_second") + g("mammoth_herd_third")
        s.mam_base = KNOBS["mam_base_dmg"]
        s.mam_melee_damage = KNOBS["mam_base_dmg"] * (1 + 0.12 * g("mammoth_melee_damage"))
        s.mam_block = KNOBS["mam_block"]
        armor = g("mammoth_armor")
        s.mam_damage = KNOBS["mam_base_dmg"] * (1 + 0.19 * g("mammoth_damage") + KNOBS["armor_dmg"] / 100 * armor)
        s.mam_hp = KNOBS["mam_base_hp"] + 6 * g("mammoth_health") + (KNOBS["armor_hp"] + 10 * g("mammoth_armor_thick")) * armor
        s.mam_armor = (KNOBS["armor_hp"] + 10 * g("mammoth_armor_thick")) * armor
        s.mam_armor_dr = min(0.9, (0.20 + 0.01 * g("mammoth_armor_reduce")) * armor)
        s.mam_cooldown = KNOBS["mam_base_cd"] / (1 + 0.08 * g("mammoth_herd"))
        s.mam_push_brutes = True   # the base mammoth throws brutes (user, 2026-12-02)
        if g("mammoth_slam"):
            s.slam_targets = KNOBS["slam_targets"] + KNOBS["slam_more"] * g("mammoth_slam_more")
            s.slam_radius = KNOBS["slam_radius"] + 0.5 * g("mammoth_slam_wide")
            s.slam_mult = KNOBS["slam_mult"]
            s.slam_stun = KNOBS["slam_stun"] + KNOBS["slam_stun_step"] * g("mammoth_slam_stun")
        s.mam_crowd_res = min(0.9, (0.25 + 0.10 * g("mammoth_armor_ram")) * armor)
        if g("mammoth_rage"):
            s.mam_rage_bonus = (20 + 6 * g("mammoth_rage_power")) / 100
            s.mam_rage_threshold = (30 + 5 * g("mammoth_rage_early")) / 100
        if g("mammoth_riders"):
            s.riders = 2  # no More Riders node: 2 at most (user, 2026-12-01)
            s.rider_damage = KNOBS["rider_base"] + KNOBS["rider_step"] * g("mammoth_riders_damage")
            s.rider_targets = KNOBS["rider_targets"]
    return s


def maxed(towers=("slingers",), sigil_nodes=()):
    """Every Kill Essence node of the given towers at its top rank, plus the sigil nodes."""
    allowed_unlocks = {"slingers": "slingers_unlock", "spear": "spear_unlock", "cave": "cave_unlock", "mammoth": "mammoth_unlock"}
    unlocks = {allowed_unlocks[t] for t in towers}
    r = {}
    for nid in sigil_nodes:
        r[nid] = r.get(nid, 0) + 1
    r.update({u: 1 for u in unlocks})
    changed = True
    while changed:
        changed = False
        for n in _N:
            if n.currency != "KE" or r.get(n.id, 0) >= n.ranks:
                continue
            if n.needs and not r.get(n.needs):
                continue
            if n.needs_max and r.get(n.needs, 0) < NODES[n.needs].ranks:
                continue
            if n.id in ("slingers_unlock", "spear_unlock", "cave_unlock", "mammoth_unlock") and n.id not in unlocks:
                continue
            r[n.id] = n.ranks
            changed = True
    return r
