"""The prehistoric skill tree as the calculator sees it: prices and what each rank does.
Copied by hand from TowerDefenseBootstrap.cs (2026-11-27); keep it in step when the tree changes.
"""
import math
from dataclasses import dataclass
from sim import Stats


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

    def price(self, rank):
        if self.costs:
            return self.costs[rank]
        return max(1, math.ceil(self.cost * self.growth ** rank - 1e-9))


_N = [
    Node("slingers_unlock", 1, 1),
    Node("slingers_towers", 5, 0, costs=(3, 7, 15, 24, 46), needs="slingers_unlock"),
    Node("slingers_crew", 3, 0, currency="CS", costs=(3, 5, 7), needs="slingers_unlock"),
    Node("wall_unlock", 1, 1),
    Node("wall_health", 10, 2, 1.3, needs="wall_unlock"),
    Node("essence_gatherers", 5, 0, costs=(2, 4, 8, 10, 26)),
    Node("slingers_damage", 8, 2, needs="slingers_unlock"),
    Node("slingers_speed", 8, 3, needs="slingers_unlock"),
    Node("slingers_range", 6, 4, 1.25, needs="slingers_unlock"),
    Node("slingers_stun", 1, 2, currency="CS", needs="slingers_unlock"),
    Node("slingers_stun_chance", 5, 6, 1.25, needs="slingers_stun"),
    Node("slingers_stun_time", 5, 6, 1.25, needs="slingers_stun"),
    Node("slingers_ricochet", 1, 2, currency="CS", needs="slingers_unlock"),
    Node("slingers_ricochet_bounces", 1, 28, 1.5, needs="slingers_ricochet"),
    Node("slingers_ricochet_damage", 5, 14, 1.35, needs="slingers_ricochet"),
    Node("slingers_shrapnel", 1, 2, currency="CS", needs="slingers_unlock"),
    Node("slingers_shrapnel_count", 4, 0, costs=(8, 27, 92, 314), needs="slingers_shrapnel"),
    Node("slingers_shrapnel_damage", 5, 6, 1.25, needs="slingers_shrapnel"),
    Node("slingers_shrapnel_chance_more", 5, 18, 1.25, needs="slingers_shrapnel_damage", needs_max=True),
    Node("spear_unlock", 1, 1, currency="VS"),
    Node("spear_damage", 10, 2, needs="spear_unlock"),
    Node("spear_speed", 8, 3, needs="spear_unlock"),
    Node("spear_range", 5, 4, 1.25, needs="spear_unlock"),
    Node("spear_poison", 1, 3, currency="CS", needs="spear_unlock"),
    Node("spear_poison_damage", 5, 6, 1.25, needs="spear_poison"),
    Node("spear_poison_time", 5, 6, 1.25, needs="spear_poison"),
    Node("spear_pierce", 1, 4, currency="CS", needs="spear_unlock"),
    Node("spear_pierce_count", 5, 6, 1.25, needs="spear_pierce"),
    Node("spear_pierce_keep", 5, 6, 1.25, needs="spear_pierce"),
    Node("spear_big_game", 1, 1, currency="CS", needs="spear_unlock"),
    Node("spear_big_game_damage", 5, 6, 1.25, needs="spear_big_game"),
    Node("spear_big_game_weight", 5, 6, 1.25, needs="spear_big_game"),
    Node("cave_unlock", 1, 1, currency="VS"),
    Node("cave_damage", 10, 2, needs="cave_unlock"),
    Node("cave_health", 10, 2, needs="cave_unlock"),
    Node("cave_capacity", 4, 16, 2.0, needs="cave_unlock"),
    Node("cave_more", 2, 0, costs=(168, 412), needs="cave_unlock"),
    Node("cave_hold", 5, 6, 1.5, needs="cave_unlock"),
    Node("cave_respawn", 5, 6, 1.5, needs="cave_health"),
    Node("cave_shields", 1, 1, currency="CS", needs="cave_unlock"),
    Node("cave_shields_strong", 5, 6, 1.25, needs="cave_shields"),
    Node("cave_shields_hide", 5, 6, 1.25, needs="cave_shields"),
    Node("cave_chief", 1, 3, currency="CS", needs="cave_unlock"),
    Node("cave_chief_aura", 5, 6, 1.25, needs="cave_chief"),
    Node("cave_chief_health", 5, 6, 1.25, needs="cave_chief"),
    Node("cave_torches", 1, 4, currency="CS", needs="cave_unlock"),
    Node("cave_torches_hot", 5, 6, 1.25, needs="cave_torches"),
    Node("cave_torches_long", 5, 6, 1.25, needs="cave_torches"),
    Node("rock_damage", 10, 2),
    Node("spear_auto", 1, 1, currency="CS", needs="rock_damage"),
    Node("rock_cooldown", 8, 3),
    Node("spear_heavy", 1, 4, currency="CS"),
    Node("spear_heavy_reach", 5, 20, 1.6, needs="spear_heavy"),
    Node("spear_heavy_power", 5, 20, 1.6, needs="spear_heavy_reach"),
    Node("spear_heavy_targets", 6, 20, 1.5, needs="spear_heavy"),
    Node("spear_volley", 1, 4, currency="CS"),
    Node("spear_volley_more", 3, 40, 2.0, needs="spear_volley"),
    Node("spear_volley_chance", 5, 6, 1.25, needs="spear_volley"),
    Node("spear_volley_chance_more", 5, 18, 1.25, needs="spear_volley_chance", needs_max=True),
    Node("spear_precise", 1, 3, currency="CS"),
    # The mammoth (2026-11-28). mammoth_unlock: a Victory Sigil and 3 Challenge Sigils.
    Node("mammoth_unlock", 1, 1),
    Node("mammoth_damage", 10, 3, 1.2, needs="mammoth_unlock"),
    Node("mammoth_health", 8, 3, 1.2, needs="mammoth_unlock"),
    Node("mammoth_herd", 5, 4, 1.25, needs="mammoth_unlock"),
    Node("mammoth_rage", 1, 2, currency="CS", needs="mammoth_unlock"),
    Node("mammoth_rage_power", 5, 6, 1.25, needs="mammoth_rage"),
    Node("mammoth_rage_early", 4, 6, 1.25, needs="mammoth_rage"),
    Node("mammoth_riders", 1, 2, currency="CS", needs="mammoth_unlock"),
    Node("mammoth_riders_damage", 5, 6, 1.25, needs="mammoth_riders"),
    Node("mammoth_armor", 1, 1, currency="CS", needs="mammoth_unlock"),
    Node("mammoth_armor_thick", 5, 6, 1.25, needs="mammoth_armor"),
    Node("mammoth_armor_ram", 5, 6, 1.25, needs="mammoth_armor"),
    # Brute Tosser is the base mammoth now; Rearing Slam took its place (user, 2026-12-02).
    Node("mammoth_slam", 1, 2, currency="CS", needs="mammoth_unlock"),
    Node("mammoth_slam_more", 5, 6, 1.25, needs="mammoth_slam"),
    Node("mammoth_slam_wide", 4, 6, 1.25, needs="mammoth_slam"),
    Node("spear_precise_chance", 10, 6, 1.25, needs="spear_precise"),
    Node("spear_precise_damage", 5, 6, 1.25, needs="spear_precise"),
]
NODES = {n.id: n for n in _N}
# Bought with Kill Essence but adding a whole tower: the buyer values them by a run.
TOWER_NODES = {"slingers_unlock", "slingers_towers", "cave_more"}


# The main number of each special, as in the game now (2026-11-28). tune.py changes these to find
# the numbers that give every special the same power per sigil.
KNOBS = dict(
    mam_base_dmg=3.15,
    mam_block=3,             # goblins a fighting mammoth holds
    slam_targets=22,         # Rearing Slam: goblins it hits as a charge ends
    slam_more=4,             # more a rank
    slam_radius=4.0,         # metres ahead
    slam_mult=2.8,           # times the mammoth's damage
    mam_base_hp=50,          # its own health
    mam_base_cd=13.8,        # seconds until the next mammoth
    rider_base=2.0,          # Slingers on its Back: damage of a stone
    rider_step=0.8,          # Riders' Stones: more a rank
    rider_targets=2,         # goblins a rider's stone hits
    armor_dmg=37,            # Armoured Mammoth: % harder hits
    armor_hp=0,              # Armoured Mammoth: armour
    crew_price=3,            # Extra Slinger: (3, 5, 7) Sigils
    ricochet_frac=42,        # % of the hit a bounce deals
    ricochet_chance=12,      # % per stone; Lucky Bounce +7% & +11% dmg a rank, up to 47%
    ricochet_step_chance=7,  # Lucky Bounce: +% bounce chance a rank
    ricochet_step_dmg=11,    # Lucky Bounce: +% bounce damage a rank
    shrapnel_chance=8,       # % per stone; Brittle Stones +3 a rank, Cracked Flint +8 a rank, up to 63%
    shrapnel_frac=38,        # % of the hit the first pebble deals
    shrapnel_more_chance=8,  # Cracked Flint: +% chance a rank
    shrapnel_more_dmg=8,     # Cracked Flint: +% pebble damage a rank
    volley_price=4,          # Sigils for Volley
    volley_chance=7,         # % of clicks on which the extra spears fly (2026-11-28)
    pierce_keep=35,          # % of the damage the next goblin takes (was 30% falloff)
    pierce_count=2,          # goblins a spear passes through
    heavy_frac=6,            # % of the spear's damage the shake deals
    stun_chance=12,          # % per stone
    stun_vuln=0,              # % more damage a stunned goblin takes
    stun_splash=8,           # % of the stone the stunned around take
    stun_opt=None,           # tuning: (knob, value)
    precise_chance=10,       # % per spear
    poison_dps=0.9,
    big_game_mult=4.0,       # times the damage against heavy enemies
    torch_dps=2.5,
    shield_pct=35,           # % less damage taken
    chief_aura=20,           # % harder hits near the chief
    chief_targets=5,         # goblins a blow of the chief hits (2026-11-28: he comes out at once)
    chief_mult=1.35,         # his blow, times a caveman's
    chief_speed=1.2,         # his blows a second, times a caveman's
    chief_opt=None,          # tuning: (targets, mult, speed) at once
    # Group versions (trial 2026-11-28); group=0 keeps the single-target specials of the game.
    group=1,
    stun_group=6,            # goblins behind the target stunned with it
    precise_pierce=4,        # goblins a critical spear passes through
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
    crew = min(8, 2 + g("slingers_crew"))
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
    s.throwers = g("spear_unlock") + extra.get("throwers", 0)
    s.thrower_damage = 15.5 * (1 + 0.10 * g("spear_damage") + 0.05 * g("spear_big_game_weight"))
    s.thrower_interval = 1.38 / (1 + 0.06 * g("spear_speed"))
    s.thrower_range_bonus = 0.5 * g("spear_range")
    if g("spear_pierce"):
        s.pierce = KNOBS["pierce_count"] + g("spear_pierce_count")
        s.pierce_keep = min(1.0, (KNOBS["pierce_keep"] + 5 * g("spear_pierce_keep")) / 100)
    if g("spear_big_game"):
        s.heavy_mult = KNOBS["big_game_mult"] + 0.25 * g("spear_big_game_damage")
        if KNOBS["group"]:
            s.stagger_seconds = KNOBS["stagger_seconds"]
            s.stagger_group = KNOBS["stagger_group"]
    if g("spear_poison"):
        s.poison_dps = KNOBS["poison_dps"] + g("spear_poison_damage")
        s.poison_seconds = 3 + g("spear_poison_time")
        if KNOBS["group"]:
            s.poison_cloud = KNOBS["poison_cloud"]
    s.caves = (g("cave_unlock") + g("cave_more") if g("cave_unlock") else 0) + extra.get("caves", 0)
    s.cavemen = min(5, 1 + g("cave_capacity"))
    s.caveman_hp = 30 * (1 + 0.08 * g("cave_health"))
    s.caveman_damage = 3 * (1 + 0.08 * g("cave_damage"))
    s.caveman_block = 5 + g("cave_hold")
    s.respawn = 8 / 1.5 * max(0.1, 1 - 0.10 * g("cave_respawn"))
    s.chief = bool(g("cave_chief"))
    s.chief_aura = (KNOBS["chief_aura"] + 10 * g("cave_chief_aura")) / 100 if s.chief else 0
    s.chief_hp = 1 + 0.25 * g("cave_chief_health")
    if s.chief:
        s.chief_targets = KNOBS["chief_targets"]
        s.chief_mult = KNOBS["chief_mult"]
        s.chief_speed = KNOBS["chief_speed"]
        if KNOBS.get("chief_opt"):
            s.chief_targets, s.chief_mult, s.chief_speed = KNOBS["chief_opt"]
    if g("cave_shields"):
        s.shield = (KNOBS["shield_pct"] + 5 * g("cave_shields_strong")) / 100
        s.thorns = 0.10 * g("cave_shields_hide")
        if KNOBS["group"]:
            s.shield_block = KNOBS["shield_block"]
    if g("cave_torches"):
        s.torch_dps = KNOBS["torch_dps"] + g("cave_torches_hot")
        s.torch_seconds = 3 + g("cave_torches_long")
        if KNOBS["group"]:
            s.torch_targets = KNOBS["torch_targets"]
    s.spear = 12 * (1 + 0.10 * g("rock_damage"))
    s.spear_cooldown = 0.7 * max(0.1, 1 - 0.06 * g("rock_cooldown"))
    s.spear_count = 1 + (g("spear_volley") + g("spear_volley_more")) * min(100, KNOBS["volley_chance"] + 4 * g("spear_volley_chance") + 8 * g("spear_volley_chance_more")) / 100
    if g("spear_heavy"):
        s.splash_radius = 0.5 + 0.2 * g("spear_heavy_reach")
        s.splash_frac = (KNOBS["heavy_frac"] + 2 * g("spear_heavy_power")) / 100
        s.splash_targets = 6 + 2 * g("spear_heavy_targets")
    if g("spear_precise"):
        s.crit_chance = (KNOBS["precise_chance"] + 2 * g("spear_precise_chance")) / 100
        s.crit_mult = 3 + 0.25 * g("spear_precise_damage")
        if KNOBS["group"]:
            s.crit_pierce = KNOBS["precise_pierce"]
    # Auto Throw: the spear throws itself as fast as the fastest clicking would (user, 2026-11-28:
    # a comfort for the player, not a power).
    s.auto = bool(g("spear_auto"))
    s.wall = (20 + 5 * g("wall_health")) if g("wall_unlock") else 0
    if g("mammoth_unlock"):
        s.mammoths = 1
        s.mam_base = KNOBS["mam_base_dmg"]
        s.mam_block = KNOBS["mam_block"]
        armor = g("mammoth_armor")
        s.mam_damage = KNOBS["mam_base_dmg"] * (1 + 0.10 * g("mammoth_damage") + KNOBS["armor_dmg"] / 100 * armor)
        s.mam_hp = KNOBS["mam_base_hp"] + 6 * g("mammoth_health") + (KNOBS["armor_hp"] + 6 * g("mammoth_armor_thick")) * armor
        s.mam_cooldown = KNOBS["mam_base_cd"] / (1 + 0.08 * g("mammoth_herd"))
        s.mam_push_brutes = True   # the base mammoth throws brutes (user, 2026-12-02)
        if g("mammoth_slam"):
            s.slam_targets = KNOBS["slam_targets"] + KNOBS["slam_more"] * g("mammoth_slam_more")
            s.slam_radius = KNOBS["slam_radius"] + 0.5 * g("mammoth_slam_wide")
            s.slam_mult = KNOBS["slam_mult"]
        s.mam_crowd_res = min(0.9, (0.30 + 0.10 * g("mammoth_armor_ram")) * armor)
        if g("mammoth_rage"):
            s.mam_rage_bonus = (30 + 10 * g("mammoth_rage_power")) / 100
            s.mam_rage_threshold = (40 + 10 * g("mammoth_rage_early")) / 100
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
