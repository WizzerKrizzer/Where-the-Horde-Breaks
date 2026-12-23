"""Balance calculator, general engine (2026-11-27): a fast model of one run for any level.

Every enemy has a place on the road (metres from its entrance). Towers reach a stretch of road;
the spear reaches everywhere. The wall stops the crowd until the goblins at it break it; caves hold
goblins at their spot while the cavemen live. Damage is reserved like the game does (no overkill).
The numbers that cannot be read from the game's code (how many throws land, how long a tower's reach
is along the road, ...) are fitted to bot runs; see calibrate.py.

Pure Python (no numpy). One run of level 2 takes about half a second.
"""
import bisect
import json
import math
import random
from dataclasses import dataclass, field, replace
from pathlib import Path

def load_balance_tuning():
    path = Path(__file__).resolve().parents[2] / "Assets" / "Resources" / "BalanceTuning.json"
    if path.exists():
        return json.loads(path.read_text(encoding="utf-8"))
    return {
        "stunImmunitySeconds": 2.0,
        "level2": {"runners": 450, "brutes": 52, "seconds": 31.0, "phase1BruteShare": 0.7, "phase1RunnerShare": 0.3,
                   "bruteHpMin": 118.0, "bruteHpMax": 150.0, "bruteArmor": 4.5, "bruteSlowResistance": 0.75,
                   "bruteRewardMass": 4.0, "bruteWallDamage": 5.0},
        "towers": {"spearBasePierce": 1, "ricochetBaseDamagePercent": 25.0, "ricochetStepDamagePercent": 5.0},
    }

TUNING = load_balance_tuning()
STUN_IMMUNITY_SECONDS = float(TUNING.get("stunImmunitySeconds", 2.0))

RUNNER, BRUTE, SHAMAN = 0, 1, 2
LAST = {}   # details of the last run, for reports


@dataclass
class Model:
    # Fitted by calibrate.py on 2026-11-27: level 1 Smart bot campaign + 6 level 2 maxed snapshots.
    tower_eff: float = 0.925      # share of a slinger's throws that land (fitted on level 1)
    spear_eff: float = 0.83      # share of the spear's cooldowns turned into a throw (bot/player)
    window: float = 36.0         # metres of road a slinger tower reaches (fitted on level 1)
    gap: float = 10.0            # metres of road between one tower's spot and the next
    range_gain: float = 2.0      # more metres of reach per metre of extra range
    wall_attackers: int = 3      # goblins that hit the wall at once
    spear_reach: float = 4.0     # metres up the road from the front the spear is thrown at
    gap_flow: float = 20.5       # goblins a second through level 2's 2 m gap
    thrower_eff: float = 0.72    # share of the Spear Throwers' spears that land
    l2_tower_eff: float = 1.0    # level 2: tower throws that land, times tower_eff (the gorge's crowd is thicker)
    l2_spear_eff: float = 1.0    # level 2: spear throws, times spear_eff (the bot clicks fewer there)
    l2_reach: float = 1.0        # level 2's towers reach this many times more road (the gorge's corners)
    sling_skip_brute: float = 0.0   # chance a slinger passes a brute over for a goblin behind it
    body: float = 0.0            # metres added to the heavy spear's radius (the goblins' own bodies)
    crowd: float = 0.49           # how many goblins stand in one square metre of a thick crowd (heavy spear)
    mam_crowd: float = 1.0        # how much the crowd slows the mammoth's charge (not fitted yet)
    # The fighting mammoth's body is solid (2026-12-01, found against the game): the horde jams
    # behind it and only this many goblins a second squeeze past; 1e9 lets them all through.
    mam_pass: float = 1e9
    mam_toss: float = 3.0         # metres a scoop throws a goblin back up the road
    # Auto Throw throws the spear by itself at the pointer at every cooldown. The game's bot does not
    # use it (2026-12-01: +1 kill), but a player does: this calculator counts every cooldown.
    auto_eff: float = 1.0
    # Share of the held goblins' blows that land on the fighting mammoth (2026-12-01: in the game a
    # mammoth lives about 14.5 s in a fight; with every blow landing it lived 9 s and fell 3 times a run).
    mam_hurt: float = 1.0
    # The queue behind a fighting mammoth is at most this many goblins; the rest spill round its body
    # (2026-12-01: an endless queue made a healthier mammoth worse, the flood when it fell).
    mam_queue_max: float = 1e9
    # The mammoth's blows (trample, scoops, fall, riders), times its damage: fitted to the game.
    mam_power: float = 1.0
    mam_press: float = 1.0        # the crowd pressed against the fighting mammoth, times the road's usual density
    thrower_screen: float = 0.0   # share of Spear Throwers' spears aimed at a brute that hit a goblin before it


@dataclass(frozen=True)
class EnemyType:
    hp_min: float
    hp_max: float
    speed: float                 # metres a second
    wall_damage: float           # wall damage a second
    blow: float                  # damage to a caveman a blow
    blow_interval: float
    blow_splash: float = 0.0     # damage to up to two more cavemen
    mass: float = 1.0            # Kill Essence: 10 mass = 1
    heavy: bool = False
    armor: float = 0.0           # flat armor subtracted from physical hits (HordeSimulation.compute)
    slow_resistance: float = 0.0 # share (0-1) of stun/slow duration resisted
    reward_mass: float = 0.0
    heal_amount: float = 0.0     # fraction of target max HP healed per pulse (Shaman)
    heal_interval: float = 0.0   # seconds between heal pulses
    heal_radius: float = 0.0     # metres around shaman
    heal_max_targets: int = 0    # max allies healed per pulse
    attack_range: float = 0.0    # ranged staff attack distance (metres)


GOBLIN = EnemyType(8, 14, 4.0, 1.0, 2.0, 1.0)
_L2 = TUNING["level2"]
GORGE_BRUTE = EnemyType(
    float(_L2["bruteHpMin"]),
    float(_L2["bruteHpMax"]),
    2.04 * 0.8,
    float(_L2["bruteWallDamage"]) / 1.8,
    8.0,
    1.8,
    4.0,
    3.0,
    True,
    float(_L2["bruteArmor"]),
    float(_L2["bruteSlowResistance"]),
    reward_mass=float(_L2["bruteRewardMass"]),
)
SPLIT_VALLEY_RUNNER = EnemyType(8.0, 14.0, 4.0, 1.0, 2.0, 1.0, armor=0.0)
SPLIT_VALLEY_BRUTE = EnemyType(
    165.0,
    210.0,
    1.65,
    float(_L2["bruteWallDamage"]) / 1.8,
    8.0,
    1.8,
    4.0,
    3.0,
    True,
    65.0,
    0.75,
    reward_mass=4.0,
)
SHAMAN_TYPE = EnemyType(
    85.0,
    85.0,
    2.35,
    0.5,
    2.0,
    2.0,
    0.0,
    1.6,
    False,
    0.0,
    0.0,
    reward_mass=5.0,
    heal_amount=0.22,
    heal_interval=2.4,
    heal_radius=4.025,
    heal_max_targets=18,
    attack_range=5.5,
)


@dataclass
class Level:
    name: str
    runners: int
    brutes: int
    seconds: float               # the stream's length
    wall_at: float               # metres from the entrance to the wall
    end_after_wall: float        # metres from the wall to the road's end
    entrance_offsets: tuple = (0.0,)   # a second entrance this many metres nearer the wall
    gap_at: float = None         # a narrow gap: where, and it lets gap_flow goblins a second through
    cave_at: float = None        # where caves hold the road
    allow_spear: bool = True
    allow_wall: bool = True
    max_towers: int = 99
    brute_type: EnemyType = GORGE_BRUTE
    runner_type: EnemyType = GOBLIN
    phase1_brute_share: float = 0.0
    phase1_runner_share: float = 0.0
    shamans: int = 0
    shaman_type: EnemyType = SHAMAN_TYPE
    # Optional explicit wave entries: (kind, count, start_time, duration, entrance_offset)
    wave_entries: tuple = ()
    exits: int = 1               # number of road ends (each with its own wall)
    fork_at: float = None        # pos where the road splits toward the exits


LEVEL1 = Level("Level 1", 200, 0, 20.0, 61.5, 8.5)
# Level 2 (Stone Gorge): reads shared BalanceTuning.json (two-phase wave: 70% brutes + 30% runners first).
LEVEL2 = Level(
    "Level 2",
    int(_L2["runners"]),
    int(_L2["brutes"]),
    float(_L2["seconds"]),
    91.0,
    2.5,
    (0.0, 4.0),
    gap_at=47.0,
    cave_at=47.0,
    phase1_brute_share=float(_L2.get("phase1BruteShare", 0.7)),
    phase1_runner_share=float(_L2.get("phase1RunnerShare", 0.3)),
)
# Level 3 (Split Valley): matches BuildSplitValleyWaveEntries and CreateLevelThree*Path 1:1.
# Unified pos coordinate: Entrance B = 0.0 m, Entrance A = 11.7 m, Entrance C Ambush = 50.3 m.
# Streams meet at (21, 2) (~82.9 m), fork at (29.5, 2) (91.4 m) into two symmetric ~25 m branches:
# North Exit (47.5, 19.2) wall at ~113.9 m, South Exit (40.8, -15.0) wall at ~114.2 m (avg 114.0 m).
LEVEL3 = Level(
    "Level 3",
    1360,
    110,
    38.0,
    114.0,
    2.5,
    (11.7, 0.0, 50.3),
    gap_at=None,
    cave_at=82.5,
    brute_type=SPLIT_VALLEY_BRUTE,
    runner_type=SPLIT_VALLEY_RUNNER,
    shamans=48,
    shaman_type=SHAMAN_TYPE,
    exits=2,
    fork_at=91.4,
    wave_entries=(
        # Entrance A (top left, offset 11.7 m): continuous 0-38 s
        (RUNNER, 520, 0.0, 38.0, 11.7),
        (BRUTE,   44, 1.5, 28.5, 11.7),
        (SHAMAN,  18, 5.0, 31.0, 11.7),
        # Entrance B (bottom left, offset 0.0 m): continuous 0-38 s
        (RUNNER, 520, 0.0, 38.0, 0.0),
        (BRUTE,   44, 1.5, 28.5, 0.0),
        (SHAMAN,  18, 5.0, 31.0, 0.0),
        # Entrance C (southern ambush, offset 50.3 m): starts at 22 s
        (RUNNER, 320, 22.0, 16.0, 50.3),
        (BRUTE,   22, 22.2, 11.8, 50.3),
        (SHAMAN,  12, 22.8, 13.7, 50.3),
    ),
)


# ---------------------------------------------------------------- what a build gives
@dataclass
class Stats:
    # slingers
    slingers: int = 0
    stone: float = 6.0
    sling_interval: float = 1 / 1.15 ** 2
    sling_range_bonus: float = 0.0
    stun_chance: float = 0.0
    stun_seconds: float = 0.0
    ricochet: int = 0
    ricochet_frac: float = 0.0
    shrapnel: int = 0
    shrapnel_frac: float = 0.0
    ricochet_chance: float = 1.0   # per stone (2026-11-28)
    # Group versions of the weak specials (trial, 2026-11-28): each touches the goblins around.
    stun_group: int = 0            # goblins behind the target stunned with it
    crit_pierce: int = 0           # goblins a critical spear passes through at full damage
    poison_cloud: int = 0          # goblins behind the target the poison cloud reaches
    stagger_seconds: float = 0.0   # a brute hit by a spear thrower stops, and the goblins behind it
    stagger_group: int = 0
    shield_block: float = 0.0      # more goblins each caveman holds
    torch_targets: int = 0         # goblins at the cave the torches set alight at once (0: the one hit)
    auto_rate: float = 0.0         # spears a second thrown on their own, besides the clicks
    shrapnel_chance: float = 1.0
    # spear throwers
    throwers: int = 0
    thrower_damage: float = 12.0
    thrower_interval: float = 1.6
    thrower_range_bonus: float = 0.0
    pierce: int = 0
    pierce_keep: float = 1.0
    heavy_mult: float = 1.0
    armor_damage_bonus: float = 0.0
    poison_dps: float = 0.0
    poison_seconds: float = 0.0
    poison_slow: float = 0.0
    poison_weaken: float = 0.0
    # caves
    caves: int = 0
    cavemen: int = 1
    caveman_hp: float = 40.0
    caveman_damage: float = 3.0
    caveman_block: float = 5.0
    respawn: float = 8 / 1.5
    chief: bool = False
    chief_aura: float = 0.0
    chief_hp: float = 1.0
    stun_splash: float = 0.0       # share of the stone the stunned goblins around take
    stun_vuln: float = 0.0         # a stunned goblin takes this much more damage (share)
    chief_targets: int = 3         # goblins one blow of the chief hits (2026-11-28)
    chief_mult: float = 1.5        # the chief's blow, times a caveman's
    chief_speed: float = 1.0       # the chief's blows a second, times a caveman's
    shield: float = 0.0
    thorns: float = 0.0
    torch_dps: float = 0.0
    torch_seconds: float = 0.0
    # mammoth (2026-11-28, from BeastCharge.cs)
    mammoths: int = 0              # number of mammoth pens (1 + mammoth_extra_pen)
    mam_max_active: int = 1        # max active mammoths per pen (1..3)
    mam_damage: float = 9.0        # trample charge damage (mammoth_damage)
    mam_base: float = 9.0          # tower base damage
    mam_melee_damage: float = 9.0  # melee fighting scoop damage (mammoth_melee_damage)
    mam_block: int = 24            # goblins (mass) a fighting mammoth holds
    mam_hp: float = 200.0          # health plus armour (lost first; the same pool here)
    mam_armor: float = 0.0
    mam_armor_dr: float = 0.0
    mam_cooldown: float = 7.0      # seconds until the next mammoth after one falls
    mam_crowd_res: float = 0.0     # share less the crowd slows the charge
    mam_push_brutes: bool = False  # Brute Tosser: brutes are trampled and thrown, not a wall
    mam_rage_bonus: float = 0.0    # Rage: faster and harder scoops
    mam_rage_threshold: float = 0.3
    riders: int = 0
    rider_damage: float = 0.0
    rider_targets: int = 4
    slam_targets: int = 0          # Rearing Slam: goblins hit as a charge ends
    slam_radius: float = 0.0
    slam_mult: float = 0.0
    slam_stun: float = 0.2
    # active spear
    spear: float = 12.0
    spear_cooldown: float = 0.7
    spear_count: int = 1
    splash_radius: float = 0.0
    splash_frac: float = 0.0
    splash_targets: int = 0
    crit_chance: float = 0.0
    crit_mult: float = 3.0
    auto: bool = False
    # wall
    wall: float = 0.0


# ---------------------------------------------------------------- one run
MAM_BLOCK = 24                 # goblins (mass) a fighting mammoth holds (was 8; 2026-12-02)
MAM_SPEED = 6.3
MAM_CHARGE = 24.0
MAM_RADIUS = 2.6
MAM_FALL = (2.6, 0.6, 60)      # the fallen body covers this much road ahead, behind; goblins at most
MAM_QUEUE = 0.35               # metres of road a queued goblin takes, divided by the crowd density
SLAM_STUN_SECONDS = 1.75
SLAM_HEAVY_SLOW_MULT = 0.40
SLAM_HEAVY_SLOW_SECONDS = SLAM_STUN_SECONDS * 1.5
SLAM_KNOCKBACK_GOBLIN = 3.5
SLAM_KNOCKBACK_BRUTE = 1.5


def _mammoth_step(st, model, mam, t, dt, live, alive, pos, kinds, types, mheld, hit, rng,
                  apply_stun=None, apply_heavy_slow=None):
    """One step of the mammoth (BeastCharge.cs, simplified)."""
    s = mam["state"]
    if s == "dead":
        mam["timer"] -= dt
        if mam["timer"] <= 0:
            mam["state"] = "wait"
        return
    if s == "wait":
        # It runs once goblins are on the stretch in front (probes 1.5-8.5 m, 3 m around).
        if any(alive[i] and mam_at_ok(pos[i], mam) for i in live):
            LAST["mam_charges"] = LAST.get("mam_charges", 0) + 1
            mam.update(state="charge", pos=MAM_AT[0], speed=MAM_SPEED, hp=st.mam_hp, tired=0.0,
                       scoop=0.0, rider=0.0, roar=0.0, roared=False)
        return
    riders(st, mam, dt, live, alive, pos, hit)
    if s == "charge":
        # Trample: each goblin under it takes the tower's damage over one pass at full speed.
        lo, hi = mam["pos"] - MAM_RADIUS, mam["pos"] + MAM_RADIUS
        under = [i for i in live if alive[i] and lo <= pos[i] <= hi][:40]
        per = st.mam_damage * MAM_SPEED / (2 * MAM_RADIUS) * dt
        hit_mass = 0.0
        brute = False
        for i in under:
            hit_mass += types[kinds[i]].mass
            brute = brute or (kinds[i] == BRUTE and not st.mam_push_brutes)
            hit(i, per, ignore_armor=True)
            if alive[i]:
                # Thrown aside and back up the road, out of its way.
                pos[i] = max(0.0, lo - rng.random())
        own_hp = max(1.0, st.mam_hp - st.mam_armor)
        has_armor = st.mam_armor > 0.0 and (mam["hp"] - mam["tired"]) > own_hp
        # Every body it hits slows it (two shove steps of 0.05 s per step here).
        mam["speed"] -= 2 * hit_mass * 0.015 * (1 - (st.mam_crowd_res if has_armor else 0.0)) * model.mam_crowd
        remaining = mam["pos"] - (MAM_AT[0] - MAM_CHARGE)
        cap = MAM_SPEED * (0.3 + 0.7 * min(1.0, remaining / 4))
        speed = min(mam["speed"], cap)
        if brute or speed <= 1.5 or remaining <= 0:
            mam["state"] = "fight"
            if st.slam_targets:
                # Rearing Slam: deals heavy damage ahead, knocks survivors back along the road,
                # stuns normal enemies for 1.75 s, and heavily slows Orc Brutes (60% slow for 2.625 s).
                slam_lo = mam["pos"] - (st.slam_radius + 1.5)
                slam_hi = mam["pos"] + 0.5
                ahead = sorted((i for i in live if alive[i] and mam["pos"] - st.slam_radius <= pos[i] <= mam["pos"]),
                               key=lambda i: -pos[i])
                for i in ahead[:st.slam_targets]:
                    hit(i, st.mam_damage * st.slam_mult, ignore_armor=True)
                for i in live:
                    if alive[i] and slam_lo <= pos[i] <= slam_hi:
                        if kinds[i] == BRUTE:
                            pos[i] = max(0.0, pos[i] - SLAM_KNOCKBACK_BRUTE)
                            if apply_heavy_slow is not None:
                                apply_heavy_slow(i, SLAM_HEAVY_SLOW_MULT, st.slam_stun * 1.5)
                        else:
                            pos[i] = max(0.0, pos[i] - SLAM_KNOCKBACK_GOBLIN)
                            if apply_stun is not None:
                                apply_stun(i, st.slam_stun)
            LAST["mam_metres"] = LAST.get("mam_metres", 0.0) + (MAM_AT[0] - mam["pos"])
            return
        mam["pos"] -= speed * dt
        return
    # Fight.
    LAST["mam_fight"] = LAST.get("mam_fight", 0.0) + dt
    maximum = st.mam_hp
    left = mam["hp"] - mam["tired"]
    raging = left <= maximum * max(0.3, st.mam_rage_threshold)
    if raging and not mam["roared"]:
        mam["roared"] = True
        mam["roar"] = 1.8
    if mam["roar"] > 0:
        mam["roar"] -= dt
    else:
        own_hp = max(1.0, st.mam_hp - st.mam_armor)
        has_armor = st.mam_armor > 0.0 and (mam["hp"] - mam["tired"]) > own_hp
        dr = st.mam_armor_dr if has_armor else 0.0
        mam["tired"] += maximum * 0.03 * dt
        for i in live:
            if mheld[i] and alive[i]:
                tp = types[kinds[i]]
                mam["hp"] -= tp.blow * dt / tp.blow_interval * (1.0 - dr) * model.mam_hurt
        tempo = 1 + (0.2 + st.mam_rage_bonus if raging else 0)
        mam["scoop"] += dt * tempo
        if mam["scoop"] >= 2.1:
            mam["scoop"] -= 2.1
            LAST["mam_scoops"] = LAST.get("mam_scoops", 0) + 1
            rage = 1 + st.mam_rage_bonus if raging else 1
            centre = mam["pos"] - 1.8
            front = sorted((i for i in live if alive[i] and abs(pos[i] - centre) <= 1.7),
                           key=lambda i: abs(pos[i] - centre))
            n = min(12, int(model.crowd * model.mam_press * math.pi * 1.7 ** 2 + rng.random()))
            for i in front[:n]:
                if kinds[i] == BRUTE:
                    hit(i, st.mam_melee_damage * 0.7 * rage, ignore_armor=True)
                    if alive[i]:
                        pos[i] = max(0.0, pos[i] - 2.0)
                    continue
                hit(i, st.mam_melee_damage * 0.7 * rage, ignore_armor=True)
                if alive[i]:
                    mheld[i] = False
                    pos[i] = max(0.0, pos[i] - model.mam_toss * rage)      # tossed up the road
    if mam["hp"] - mam["tired"] <= 0:
        LAST["mam_falls"] = LAST.get("mam_falls", 0) + 1
        # It falls on the goblins at its front: twice its damage to each under the body, once
        # (BeastCharge.KeepHordeOffBody; 2026-12-01, it was missing here).
        under = [i for i in live if alive[i] and mam["pos"] - MAM_FALL[0] <= pos[i] <= mam["pos"] + MAM_FALL[1]]
        LAST["mam_crushed"] = LAST.get("mam_crushed", 0) + len(under[:MAM_FALL[2]])
        for i in under[:MAM_FALL[2]]:
            hit(i, st.mam_damage * 2, ignore_armor=True)
        mam["state"] = "dead"
        mam["timer"] = st.mam_cooldown
        for i in live:
            mheld[i] = False


MAM_AT = [0.0]


def mam_at_ok(p, mam):
    return MAM_AT[0] - 11.5 <= p <= MAM_AT[0]


def riders(st, mam, dt, live, alive, pos, hit):
    if not st.riders or not st.rider_damage:
        return
    mam["rider"] -= dt
    if mam["rider"] > 0:
        return
    mam["rider"] += 0.7
    centre = mam["pos"] - 2.5
    near = sorted((i for i in live if alive[i] and abs(pos[i] - centre) <= 3), key=lambda i: abs(pos[i] - centre))
    # Each stone lands among them and hits up to 4 goblins within 1.6 m (2026-12-01).
    for r in range(st.riders):
        if not near:
            break
        spot = centre + (r - (st.riders - 1) / 2) * 1.5
        group = sorted((i for i in near if abs(pos[i] - spot) <= 1.6 and alive[i]), key=lambda i: abs(pos[i] - spot))
        for i in group[:st.rider_targets]:
            hit(i, st.rider_damage, ignore_armor=True)


def run(level, st, model, seed, max_seconds=200.0, dt=0.1, smooth=False):
    """Returns (won, kill_mass, kills, seconds).
    smooth=True uses deterministic accumulators for procs and separates wave RNG from combat RNG,
    eliminating RNG butterfly noise when the buyer compares +1 rank upgrades."""
    wave_rng = random.Random(seed)
    rng = random.Random(seed ^ 0x9E3779B9)
    proc_acc = {}

    def proc(key, p):
        if p <= 0.0:
            return False
        if p >= 1.0:
            return True
        if not smooth:
            return rng.random() < p
        v = proc_acc.get(key, 0.5) + p
        if v >= 1.0:
            proc_acc[key] = v - 1.0
            return True
        proc_acc[key] = v
        return False

    if model.mam_power != 1.0:
        st = replace(
            st,
            mam_damage=st.mam_damage * model.mam_power,
            mam_base=st.mam_base * model.mam_power,
            mam_melee_damage=st.mam_melee_damage * model.mam_power,
        )
    LAST.clear()
    LAST["brute_kills"] = 0
    LAST["shaman_kills"] = 0
    LAST["shaman_healed"] = 0.0
    # Damage really done by each source (2026-12-01), to compare with the game's own split.
    dealt = LAST["dealt"] = {}
    cur = ["other"]
    types = (level.runner_type, level.brute_type, level.shaman_type)
    if level.wave_entries:
        # Explicit multi-entrance timed wave (e.g. Level 3 Split Valley).
        events = []
        for ekind, ecount, estart, edur, eoff in level.wave_entries:
            tp = types[ekind]
            step = edur / max(1, ecount)
            for j in range(ecount):
                jitter = (wave_rng.random() - 0.5) * step * 0.6
                st_t = max(estart, estart + (j + 0.5) * step + jitter)
                ehp = wave_rng.uniform(tp.hp_min, tp.hp_max)
                events.append((st_t, ekind, ehp, eoff))
        events.sort(key=lambda x: x[0])
        total = len(events)
        spawn = [e[0] for e in events]
        kinds = [e[1] for e in events]
        hp = [e[2] for e in events]
        pos = [e[3] for e in events]
    else:
        total = level.runners + level.brutes
        rate = total / level.seconds
        # The wave: supports two-phase distribution (matching BuildStoneGorgeWaveEntries).
        def _scatter_phase(n_run, n_br, rng_w):
            tot = n_run + n_br
            arr = [RUNNER] * tot
            if n_br > 0 and tot > 0:
                sp = tot / n_br
                for i in range(n_br):
                    pl = min(tot - 1, max(0, round((i + 0.5 + (rng_w.random() * 1.8 - 0.9)) * sp)))
                    while arr[pl] == BRUTE:
                        pl = (pl + 1) % tot
                    arr[pl] = BRUTE
            return arr
        r2 = random.Random(2602)
        if level.brutes and level.phase1_brute_share > 0:
            b1 = round(level.brutes * level.phase1_brute_share)
            r1 = round(level.runners * level.phase1_runner_share)
            kinds = _scatter_phase(r1, b1, r2) + _scatter_phase(level.runners - r1, level.brutes - b1, r2)
        else:
            kinds = _scatter_phase(level.runners, level.brutes, r2)
        spawn, hp, pos = [], [], []
        t = 0.0
        for i in range(total):
            tp = types[kinds[i]]
            spawn.append(t)
            hp.append(wave_rng.uniform(tp.hp_min, tp.hp_max))
            pos.append(level.entrance_offsets[i % len(level.entrance_offsets)])
            t += min(wave_rng.expovariate(rate), 3 / rate)
    max_hp = list(hp)
    alive = [True] * total
    stun = [0.0] * total
    stun_immune_until = [0.0] * total
    slow_until = [0.0] * total
    slow_mult = [1.0] * total
    burn_dps = [0.0] * total
    burn_until = [0.0] * total
    poison_weaken_until = [0.0] * total
    held = [False] * total
    reserved = [0.0] * total
    wall_hit_clock = [0.0] * total
    shaman_heal_clock = [0.0] * total
    healed_until = [0.0] * total

    exits = max(1, level.exits)
    branch = [i % exits for i in range(total)]
    has_wall = st.wall > 0 and level.allow_wall
    walls = [st.wall if has_wall else 0.0] * exits
    broken_at = [None] * exits
    end = level.wall_at + level.end_after_wall
    # Towers: the first at the wall (reaching its pile), each next one a gap further up the road.
    is_canyon = level.name in ("Level 2", "Level 3")
    reach = model.l2_reach if is_canyon else 1.0
    w_s = (model.window + model.range_gain * st.sling_range_bonus) * reach
    w_t = (model.window * 9.5 / 6.5 + model.range_gain * st.thrower_range_bonus) * reach
    sources = []   # [ready, rate, kind, lo, hi, target, branch]
    spot = 0
    order = []
    for i in range(st.throwers):
        order.append("thrower")
    for i in range(min(st.slingers, level.max_towers)):
        order.append("sling")
    # Spear Throwers stand nearest the wall, where the brutes come slowest... the bot puts its best
    # tower by the wall; slingers then fill the spots up the road.
    for kind in order:
        w = w_t if kind == "thrower" else w_s
        centre = level.wall_at - w / 2 - spot * model.gap
        lo = max(0.0, centre - w / 2)
        hi = 1e9 if spot == 0 else centre + w / 2
        if kind == "sling":
            rate_k = 1 / st.sling_interval * model.tower_eff * (model.l2_tower_eff if is_canyon else 1)
        else:
            rate_k = 1 / st.thrower_interval * model.thrower_eff
        src_branch = (spot % exits) if (exits > 1 and level.fork_at is not None and hi > level.fork_at) else None
        sources.append([0.0, rate_k, kind, lo, hi, None, src_branch])
        spot += 1
    if level.allow_spear and st.spear > 0 and st.auto_rate:
        sources.append([0.0, st.auto_rate, "spear", 0.0, 1e9, None, None])
    if level.allow_spear and st.spear > 0:
        sources.append([0.0, st.spear_count / st.spear_cooldown * (model.auto_eff if st.auto else model.spear_eff * (model.l2_spear_eff if is_canyon else 1)), "spear", 0.0, 1e9, None, None])

    # Caves: cavemen hold goblins at cave_at.
    cave_at = level.cave_at if level.cave_at is not None else level.wall_at - 10
    cavemen = []   # [hp, max_hp, block, damage, chief, cave]
    cave_timer = [0.0] * st.caves

    def new_caveman(cave, chief):
        hpm = (75.0 * st.chief_hp) if chief else st.caveman_hp
        return [hpm, hpm, (st.caveman_block + st.shield_block) * (2.5 if chief else 1), st.caveman_damage * (st.chief_mult if chief else 1), chief, cave]

    for c in range(st.caves):
        for m in range(st.cavemen):
            cavemen.append(new_caveman(c, st.chief and m == 0))
    cave_clock = 0.0

    # The mammoth (2026-11-28): waits at mam_at, charges up the road into the goblins (trampling
    # them, slowed by every body it hits), then fights where it stops: holds goblins that come to it,
    # scoops the ones in front, tires and falls; the next one comes mam_cooldown later.
    mam_at = cave_at
    MAM_AT[0] = mam_at
    # Support multiple mammoth pens (mammoth_extra_pen) and multiple active beasts per pen
    # (mammoth_herd_second / mammoth_herd_third) with staggered cooldowns.
    mam_total_slots = st.mammoths * max(1, st.mam_max_active) if st.mammoths else 0
    mams = [
        dict(state="wait" if slot < st.mammoths else "dead", pos=mam_at, speed=0.0, hp=0.0, tired=0.0,
             timer=0.0 if slot < st.mammoths else st.mam_cooldown * (slot // max(1, st.mammoths)),
             scoop=0.0, rider=0.0, roar=0.0, roared=False)
        for slot in range(mam_total_slots)
    ]
    mheld = [False] * total
    cur_armor = [types[k].armor for k in kinds]

    spawned = 0
    kills = 0
    mass = 0.0
    t = 0.0
    gap_budget = 0.0
    live = []   # indices spawned and alive

    def kill(i):
        nonlocal kills, mass
        alive[i] = False
        kills += 1
        tp = types[kinds[i]]
        mass += tp.reward_mass if tp.reward_mass > 0 else tp.mass
        LAST["brute_kills"] += kinds[i] == BRUTE
        LAST["shaman_kills"] += kinds[i] == SHAMAN

    def apply_stun(i, seconds):
        if not alive[i] or seconds <= 0.0 or stun_immune_until[i] > t:
            return
        eff = seconds * (1.0 - min(1.0, max(0.0, types[kinds[i]].slow_resistance)))
        if eff <= 0.001:
            return
        stun[i] = max(stun[i], t + eff)
        stun_immune_until[i] = t + eff + STUN_IMMUNITY_SECONDS

    def apply_heavy_slow(i, mult, seconds):
        if not alive[i] or seconds <= 0.0:
            return
        if slow_until[i] <= t:
            slow_mult[i] = mult
        else:
            slow_mult[i] = min(slow_mult[i], mult)
        slow_until[i] = max(slow_until[i], t + seconds)

    def hit(i, dmg, ignore_armor=False, armor_damage_bonus=0.0):
        if not alive[i] or dmg <= 0.0:
            return
        if st.stun_vuln and stun[i] > t:
            dmg *= 1 + st.stun_vuln            # a stunned goblin takes more (2026-11-28)
        if not ignore_armor and cur_armor[i] > 0.0:
            # Matches HordeSimulation.compute ApplyPhysicalDamage 1:1:
            # While armoured: 30% overall reduction + flat 7 reduction (min 1), times (1 + armorDamageBonus).
            # Once broken (cur_armor == 0), armor is gone permanently and never regenerates.
            armor_hit = max(1.0, dmg * 0.7 - 7.0) * (1.0 + max(0.0, armor_damage_bonus))
            if armor_hit < cur_armor[i]:
                cur_armor[i] -= armor_hit
                return
            dmg = armor_hit - cur_armor[i]
            cur_armor[i] = 0.0
            if dmg <= 0.0:
                return
        dealt[cur[0]] = dealt.get(cur[0], 0.0) + min(dmg, hp[i])
        hp[i] -= dmg
        if hp[i] <= 0:
            kill(i)

    while t < max_seconds:
        t += dt
        while spawned < total and spawn[spawned] <= t:
            live.append(spawned)
            spawned += 1
        live = [i for i in live if alive[i]]
        if not live and spawned >= total:
            return True, mass, kills, t

        # Burns and poison.
        cur[0] = "burn"
        for i in live:
            if burn_until[i] > t:
                hit(i, burn_dps[i] * dt, ignore_armor=True)

        # Shamans: periodic heal pulse (prioritising Brutes, never self/other Shamans, max 18 targets,
        # each target healed at most once per pulse window) + 5.5 m ranged staff strike on defenders.
        if level.shamans:
            stp = types[SHAMAN]
            standing_cavemen = [c for c in cavemen if c[0] > 0] if st.caves else []
            fighting_mams_now = [m for m in mams if m["state"] == "fight"]
            for s_idx in live:
                if not alive[s_idx] or kinds[s_idx] != SHAMAN or stun[s_idx] > t:
                    continue
                sp = pos[s_idx]
                shaman_heal_clock[s_idx] += dt
                if shaman_heal_clock[s_idx] >= stp.heal_interval:
                    shaman_heal_clock[s_idx] -= stp.heal_interval
                    r_lo, r_hi = sp - stp.heal_radius, sp + stp.heal_radius
                    wounded_brutes = []
                    wounded_runners = []
                    for j in live:
                        if not alive[j] or kinds[j] == SHAMAN or healed_until[j] > t:
                            continue
                        if hp[j] < max_hp[j] - 0.01 and r_lo <= pos[j] <= r_hi:
                            if kinds[j] == BRUTE:
                                wounded_brutes.append(j)
                            else:
                                wounded_runners.append(j)
                    targets_h = (wounded_brutes + wounded_runners)[:stp.heal_max_targets]
                    total_healed = 0.0
                    for j in targets_h:
                        gain = min(max_hp[j] - hp[j], max_hp[j] * stp.heal_amount)
                        hp[j] += gain
                        healed_until[j] = t + stp.heal_interval - 0.05
                        total_healed += gain
                        LAST["shaman_healed"] += gain
                    if total_healed > 0.001:
                        shaman_share = total_healed * 0.05
                        for j in live:
                            if not alive[j] or kinds[j] != SHAMAN:
                                continue
                            if hp[j] < max_hp[j] - 0.01 and r_lo <= pos[j] <= r_hi:
                                sh_gain = min(max_hp[j] - hp[j], shaman_share)
                                hp[j] += sh_gain
                                LAST["shaman_healed"] += sh_gain
                # Ranged staff strike from 5.5 m against defenders (cavemen or fighting mammoth)
                if stp.attack_range > 0.0 and not held[s_idx] and not mheld[s_idx]:
                    staff_dps = stp.blow * dt / stp.blow_interval
                    if standing_cavemen and abs(sp - cave_at) <= stp.attack_range:
                        standing_cavemen[0][0] -= staff_dps * (1.0 - st.shield)
                    elif fighting_mams_now:
                        near_m = min(fighting_mams_now, key=lambda m: abs(sp - m["pos"]))
                        if abs(sp - near_m["pos"]) <= stp.attack_range:
                            own_hp = max(1.0, st.mam_hp - st.mam_armor)
                            has_armor = st.mam_armor > 0.0 and (near_m["hp"] - near_m["tired"]) > own_hp
                            dr = st.mam_armor_dr if has_armor else 0.0
                            near_m["hp"] -= staff_dps * (1.0 - dr) * model.mam_hurt

        # Movement, front first: the wall, the gap and the caves hold the crowd.
        live.sort(key=pos.__getitem__, reverse=True)   # front first; stable like the old key
        cave_holding = (
            st.caves > 0
            and level.gap_at is not None
            and abs(cave_at - level.gap_at) < 2.0
            and any(c[0] > 0 for c in cavemen)
            and any(alive[j] and held[j] for j in live)
        )
        eff_gap_flow = model.gap_flow * (0.67 if cave_holding else 1.0)
        gap_budget = min(gap_budget + eff_gap_flow * dt, eff_gap_flow * dt + 3.0)
        hold_room = sum(c[2] for c in cavemen if c[0] > 0)
        holding = 0
        fighting_mams = [m for m in mams if m["state"] == "fight"]
        mfight = bool(fighting_mams)
        mam_ref = min(fighting_mams, key=lambda m: m["pos"]) if mfight else None
        total_mam_block = st.mam_block * len(fighting_mams)
        mholding = 0
        body_front = (mam_ref["pos"] - 1.4) if mfight else 1e9
        jam_at = body_front - 0.3 if mfight else 1e9
        mqueued = 0
        if mfight:
            mam_ref["pass"] = min(mam_ref.get("pass", 0.0) + model.mam_pass * dt, model.mam_pass * dt + 1)
        # In a narrow gorge (gap_at), slow heavy Brutes walking ahead physically bottleneck fast
        # Goblins behind them in the corridor (matching GPU crowd separation physics).
        gorge_front_brute = None
        if level.gap_at is not None:
            for j in live:
                if alive[j] and kinds[j] == BRUTE and level.gap_at - 18.0 <= pos[j] <= level.gap_at + 16.0:
                    gorge_front_brute = pos[j]
                    break
        for i in live:
            if not alive[i]:
                continue
            emass = types[kinds[i]].mass
            if mheld[i]:
                if mfight and mholding + emass <= total_mam_block:
                    mholding += emass
                    continue
                mheld[i] = False
            if held[i]:
                if holding + emass <= hold_room:
                    holding += emass
                    continue
                held[i] = False
            if stun[i] > t:
                continue
            p = pos[i]
            spd = types[kinds[i]].speed
            if slow_until[i] > t:
                spd *= slow_mult[i]
            else:
                slow_mult[i] = 1.0
            if gorge_front_brute is not None and kinds[i] == RUNNER and p < gorge_front_brute and p >= level.gap_at - 22.0:
                # Runners caught behind Brutes in the narrow gorge corridor slow down in the crowd jam.
                spd = min(spd, types[BRUTE].speed * 1.15)
            np_ = p + spd * dt
            # The fighting body: goblins stop at its front (1.4 m before its middle, where the
            # tusks and the riders' stones reach them), the first ones fight it and the rest queue
            # up the road behind them (2026-12-01: they used to stand in its middle, out of reach).
            if mfight and np_ > jam_at and p < mam_ref["pos"]:
                if mholding + emass <= total_mam_block:
                    mheld[i] = True           # fights it at its front
                    mholding += emass
                    np_ = body_front
                elif mam_ref["pass"] >= 1 or mqueued >= model.mam_queue_max:
                    if mam_ref["pass"] >= 1:
                        mam_ref["pass"] -= 1      # the head of the queue squeezes past the body
                    np_ = max(np_, mam_ref["pos"] + 1.5)
                else:
                    np_ = jam_at              # jammed in the queue
                    mqueued += 1
                    jam_at -= MAM_QUEUE / (model.crowd * model.mam_press)
            if st.caves and p < cave_at <= np_:
                if holding + emass <= hold_room:
                    held[i] = True
                    holding += emass
                    np_ = cave_at
            if level.gap_at is not None and p < level.gap_at <= np_:
                if gap_budget >= emass:
                    gap_budget -= emass
                else:
                    np_ = level.gap_at - 0.01
            if has_wall and broken_at[branch[i]] is None and np_ >= level.wall_at:
                np_ = level.wall_at
            pos[i] = np_
            if np_ >= end:
                return False, mass, kills, t

        # The wall(s): the goblins standing at each exit's wall hit it.
        if has_wall:
            for b in range(exits):
                if broken_at[b] is not None:
                    continue
                at = [i for i in live if alive[i] and branch[i] == b and pos[i] >= level.wall_at - 0.01]
                for i in at[:model.wall_attackers]:
                    walls[b] -= types[kinds[i]].wall_damage * dt
                if walls[b] <= 0:
                    broken_at[b] = t

        # Caves: held goblins hit the cavemen in front; the cavemen hit back.
        cur[0] = "cave"
        if st.caves:
            standing = [c for c in cavemen if c[0] > 0]
            hold = [i for i in live if alive[i] and held[i]]
            if standing and hold:
                # At most 3 goblins can crowd around each caveman in melee at once.
                for k, i in enumerate(hold[: len(standing) * 3]):
                    tp = types[kinds[i]]
                    c_idx = k % len(standing)
                    c = standing[c_idx]
                    raw_blow = tp.blow * dt / tp.blow_interval
                    if poison_weaken_until[i] > t and st.poison_weaken > 0:
                        raw_blow *= (1.0 - st.poison_weaken)
                    c[0] -= raw_blow * (1 - st.shield)
                    if st.thorns:
                        hit(i, raw_blow * st.thorns, ignore_armor=True)
                    if tp.blow_splash and c_idx + 2 < len(standing):
                        # BruteSplash only hits cavemen standing directly behind the struck one.
                        standing[c_idx + 2][0] -= tp.blow_splash * dt / tp.blow_interval * (1 - st.shield)
                aura = 1 + (st.chief_aura if any(c[4] and c[0] > 0 for c in standing) else 0)
                for c in standing:
                    targets = [i for i in hold if alive[i]][: (st.chief_targets if c[4] else 1)]
                    for i in targets:
                        hit(i, c[3] * (st.chief_speed if c[4] else aura) * dt / 1.1, ignore_armor=True)
                        if st.torch_dps and not st.torch_targets:
                            burn_dps[i] = st.torch_dps
                            burn_until[i] = t + st.torch_seconds
                if st.torch_targets and st.torch_dps:
                    for i in [i for i in hold if alive[i]][:st.torch_targets]:
                        if alive[i]:
                            burn_dps[i] = st.torch_dps
                            burn_until[i] = t + st.torch_seconds
            cavemen = [c for c in cavemen if c[0] > 0]
            for cave in range(st.caves):
                mine = [c for c in cavemen if c[5] == cave]
                if len(mine) < st.cavemen:
                    cave_timer[cave] += dt
                    if cave_timer[cave] >= st.respawn or not mine:
                        if cave_timer[cave] >= st.respawn:
                            cave_timer[cave] = 0.0
                            chief = st.chief and not any(c[4] for c in mine)
                            cavemen.append(new_caveman(cave, chief))
                else:
                    cave_timer[cave] = 0.0

        cur[0] = "mammoth"
        if mams:
            for mam in mams:
                _mammoth_step(st, model, mam, t, dt, live, alive, pos, kinds, types, mheld, hit, rng,
                              apply_stun=apply_stun, apply_heavy_slow=apply_heavy_slow)

        # Shots. live is sorted front first.
        front = [i for i in live if alive[i]]
        positions = [-pos[i] for i in front]   # ascending, for bisect
        taken = set()
        for src in sources:
            src[0] = min(src[0] + src[1] * dt, 1.0 + src[1] * dt)
            kind = src[2]
            cur[0] = kind
            while src[0] >= 1:
                lo, hi, src_branch = src[3], src[4], src[6]
                # The goblin furthest along within reach that no other source is on.
                k = bisect.bisect_left(positions, -hi) if hi < 1e8 else 0
                tgt = None
                best_heavy = None
                best_shaman = None
                while k < len(front) and pos[front[k]] >= lo:
                    i = front[k]
                    if src_branch is not None and pos[i] > level.fork_at and branch[i] != src_branch:
                        k += 1
                        continue
                    if alive[i] and i not in taken and hp[i] - reserved[i] > 0:
                        if kind == "spear":
                            # Active spear targets front-most Brute or Shaman once in the main combat zone.
                            if kinds[i] == BRUTE:
                                best_heavy = i
                                break
                            if kinds[i] == SHAMAN and pos[i] >= level.wall_at - 40.0 and best_shaman is None:
                                best_shaman = i
                            if tgt is None:
                                tgt = i
                        elif kind == "thrower":
                            if kinds[i] == BRUTE:
                                best_heavy = i
                                break
                            if kinds[i] == SHAMAN and best_shaman is None:
                                best_shaman = i
                            if tgt is None:
                                tgt = i
                        elif kinds[i] == BRUTE and kind == "sling" and proc("sling_skip", model.sling_skip_brute):
                            # Slingers mostly pass a brute over for a goblin they can drop (fitted).
                            if tgt is None:
                                tgt = i
                        else:
                            tgt = i
                            break
                    k += 1
                if kind == "spear" and best_shaman is not None:
                    tgt = best_shaman
                elif best_heavy is not None:
                    tgt = best_heavy
                    # The spear flies on a line through the crowd and hits the first goblin on it:
                    # mostly one in front of the brute it was aimed at (2026-12-01, against the game).
                    if kind == "thrower" and proc("thrower_screen", model.thrower_screen):
                        j = front.index(tgt) - 1
                        while j >= 0 and (not alive[front[j]] or front[j] in taken):
                            j -= 1
                        if j >= 0 and pos[front[j]] <= hi:
                            tgt = front[j]
                elif best_shaman is not None:
                    tgt = best_shaman
                if tgt is None:
                    break
                src[0] -= 1
                taken.add(tgt)
                kidx = front.index(tgt) if kind != "sling" or st.ricochet or st.shrapnel or st.stun_group else 0
                if kind == "sling":
                    hit(tgt, st.stone)
                    if st.stun_chance and proc("stun", st.stun_chance):
                        apply_stun(tgt, st.stun_seconds)
                        for b in range(st.stun_group):
                            nxt = _neighbour(front, kidx + 1 + b, alive)
                            if nxt is None:
                                break
                            apply_stun(nxt, st.stun_seconds)
                            if st.stun_splash:
                                hit(nxt, st.stone * st.stun_splash)
                    if st.ricochet and proc("ricochet", st.ricochet_chance):
                        frac = st.ricochet_frac
                        for b in range(st.ricochet):
                            nxt = _neighbour(front, kidx + 1 + b, alive)
                            if nxt is None:
                                break
                            hit(nxt, st.stone * frac)
                    if st.shrapnel and proc("shrapnel", st.shrapnel_chance):
                        frac = st.shrapnel_frac
                        dmg = st.stone
                        for b in range(st.shrapnel):
                            nxt = _neighbour(front, kidx + 1 + b, alive)
                            if nxt is None:
                                break
                            dmg *= frac
                            hit(nxt, dmg)
                elif kind == "thrower":
                    dmg = st.thrower_damage
                    for b in range(1 + st.pierce):
                        i = tgt if b == 0 else _neighbour(front, kidx + b, alive)
                        if i is None:
                            break
                        if st.stagger_seconds and kinds[i] == BRUTE and alive[i]:
                            stun[i] = max(stun[i], t + st.stagger_seconds)
                            for g2 in range(st.stagger_group):
                                nxt = _neighbour(front, kidx + b + 1 + g2, alive)
                                if nxt is None:
                                    break
                                stun[nxt] = max(stun[nxt], t + st.stagger_seconds)
                        hit(i, dmg * (st.heavy_mult if kinds[i] == BRUTE else 1), armor_damage_bonus=st.armor_damage_bonus)
                        if st.poison_dps:
                            for g2 in range(1 + st.poison_cloud):
                                j = i if g2 == 0 else _neighbour(front, kidx + b + g2, alive)
                                if j is None:
                                    break
                                burn_dps[j] = max(burn_dps[j], st.poison_dps)
                                burn_until[j] = t + st.poison_seconds
                                if st.poison_slow > 0:
                                    eff_s = st.poison_seconds * (1.0 - min(1.0, max(0.0, types[kinds[j]].slow_resistance)))
                                    apply_heavy_slow(j, 1.0 - st.poison_slow, eff_s)
                                if st.poison_weaken > 0:
                                    poison_weaken_until[j] = max(poison_weaken_until[j], t + st.poison_seconds)
                        dmg *= st.pierce_keep
                else:
                    crit = bool(st.crit_chance) and proc("crit", st.crit_chance)
                    dmg = st.spear * (st.crit_mult if crit else 1)
                    hit(tgt, dmg)
                    if crit and st.crit_pierce:
                        for b in range(st.crit_pierce):
                            nxt = _neighbour(front, kidx + 1 + b, alive)
                            if nxt is None:
                                break
                            hit(nxt, dmg)
                    if st.splash_targets and st.splash_frac:
                        # Goblins within the radius: the crowd's density there times the circle.
                        expected_splash = model.crowd * math.pi * (st.splash_radius + model.body) ** 2
                        n = min(st.splash_targets, int(expected_splash + (0.5 if smooth else rng.random())))
                        for b in range(n):
                            nxt = _neighbour(front, kidx + 1 + b, alive)
                            if nxt is None:
                                break
                            hit(nxt, st.spear * st.splash_frac)
    return False, mass, kills, t


def _neighbour(front, k, alive):
    while k < len(front):
        if alive[front[k]]:
            return front[k]
        k += 1
    return None
