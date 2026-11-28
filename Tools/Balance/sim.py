"""Balance calculator, general engine (2026-11-27): a fast model of one run for any level.

Every enemy has a place on the road (metres from its entrance). Towers reach a stretch of road;
the spear reaches everywhere. The wall stops the crowd until the goblins at it break it; caves hold
goblins at their spot while the cavemen live. Damage is reserved like the game does (no overkill).
The numbers that cannot be read from the game's code (how many throws land, how long a tower's reach
is along the road, ...) are fitted to bot runs; see calibrate.py.

Pure Python (no numpy). One run of level 2 takes about half a second.
"""
import bisect
import math
import random
from dataclasses import dataclass, field

RUNNER, BRUTE = 0, 1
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


GOBLIN = EnemyType(8, 14, 4.0, 1.0, 2.0, 1.0)
GORGE_BRUTE = EnemyType(114, 151, 2.04, 3 / 1.8, 8.0, 1.8, 4.0, 6.0, True)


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


LEVEL1 = Level("Level 1", 200, 0, 20.0, 52.0, 6.0)
# Level 2 (Stone Gorge): 91 m to the wall from the left entrance, 87 from the right; the 2 m gap
# 47-53 m in; the wall 14 m before the road's end.
LEVEL2 = Level("Level 2", 1000, 63, 31.0, 91.0, 10.0, (0.0, 4.0), gap_at=47.0, cave_at=47.0)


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
    poison_dps: float = 0.0
    poison_seconds: float = 0.0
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
def run(level, st, model, seed, max_seconds=200.0, dt=0.1):
    """Returns (won, kill_mass, kills, seconds)."""
    rng = random.Random(seed)
    LAST.clear()
    LAST["brute_kills"] = 0
    total = level.runners + level.brutes
    rate = total / level.seconds
    # The wave: brutes scattered evenly through the stream (like BuildStoneGorgeWaveEntries).
    kinds = [RUNNER] * total
    if level.brutes:
        spacing = total / level.brutes
        r2 = random.Random(2602)
        for i in range(level.brutes):
            place = min(total - 1, max(0, round((i + 0.5 + (r2.random() * 1.8 - 0.9)) * spacing)))
            while kinds[place] == BRUTE:
                place = (place + 1) % total
            kinds[place] = BRUTE
    types = (level.runner_type, level.brute_type)
    spawn, hp, pos, alive, stun, burn_dps, burn_until, held = [], [], [], [], [], [], [], []
    t = 0.0
    for i in range(total):
        tp = types[kinds[i]]
        spawn.append(t)
        hp.append(rng.uniform(tp.hp_min, tp.hp_max))
        pos.append(level.entrance_offsets[i % len(level.entrance_offsets)])
        t += min(rng.expovariate(rate), 3 / rate)
    alive = [True] * total
    stun = [0.0] * total
    burn_dps = [0.0] * total
    burn_until = [0.0] * total
    held = [False] * total
    reserved = [0.0] * total
    wall_hit_clock = [0.0] * total

    has_wall = st.wall > 0 and level.allow_wall
    wall = st.wall if has_wall else 0.0
    broken_at = None
    end = level.wall_at + level.end_after_wall
    # Towers: the first at the wall (reaching its pile), each next one a gap further up the road.
    reach = model.l2_reach if level.name == "Level 2" else 1.0
    w_s = (model.window + model.range_gain * st.sling_range_bonus) * reach
    w_t = (model.window * 9.5 / 6.5 + model.range_gain * st.thrower_range_bonus) * reach
    sources = []   # [ready, rate, kind, lo, hi, target]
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
            rate_k = 1 / st.sling_interval * model.tower_eff * (model.l2_tower_eff if level.name == "Level 2" else 1)
        else:
            rate_k = 3 / st.thrower_interval * model.thrower_eff
        sources.append([0.0, rate_k, kind, lo, hi, None])
        spot += 1
    if level.allow_spear and st.spear > 0 and st.auto_rate:
        sources.append([0.0, st.auto_rate, "spear", 0.0, 1e9, None])
    if level.allow_spear and st.spear > 0:
        sources.append([0.0, st.spear_count / st.spear_cooldown * (1.0 if st.auto else model.spear_eff * (model.l2_spear_eff if level.name == "Level 2" else 1)), "spear", 0.0, 1e9, None])

    # Caves: cavemen hold goblins at cave_at.
    cave_at = level.cave_at if level.cave_at is not None else level.wall_at - 10
    cavemen = []   # [hp, max_hp, block, damage, chief, cave]
    cave_timer = [0.0] * st.caves

    def new_caveman(cave, chief):
        hpm = st.caveman_hp * (2 * st.chief_hp if chief else 1)
        return [hpm, hpm, (st.caveman_block + st.shield_block) * (3 if chief else 1), st.caveman_damage * (st.chief_mult if chief else 1), chief, cave]

    for c in range(st.caves):
        cavemen.append(new_caveman(c, st.chief))
    cave_clock = 0.0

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
        mass += types[kinds[i]].mass
        LAST["brute_kills"] += kinds[i] == BRUTE

    def hit(i, dmg):
        if not alive[i]:
            return
        if st.stun_vuln and stun[i] > t:
            dmg *= 1 + st.stun_vuln            # a stunned goblin takes more (2026-11-28)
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
        for i in live:
            if burn_until[i] > t:
                hit(i, burn_dps[i] * dt)

        # Movement, front first: the wall, the gap and the caves hold the crowd.
        live.sort(key=lambda i: -pos[i])
        gap_budget = min(gap_budget + model.gap_flow * dt, model.gap_flow * dt + 1)
        hold_room = sum(c[2] for c in cavemen if c[0] > 0)
        holding = 0
        for i in live:
            if not alive[i]:
                continue
            if held[i]:
                if holding < hold_room:
                    holding += 1
                    continue
                held[i] = False
            if stun[i] > t:
                continue
            p = pos[i]
            np_ = p + types[kinds[i]].speed * dt
            if st.caves and p < cave_at <= np_:
                if holding < hold_room:
                    held[i] = True
                    holding += 1
                    np_ = cave_at
            if level.gap_at is not None and p < level.gap_at <= np_:
                if gap_budget >= 1:
                    gap_budget -= 1
                else:
                    np_ = level.gap_at - 0.01
            if broken_at is None and has_wall and np_ >= level.wall_at:
                np_ = level.wall_at
            pos[i] = np_
            if np_ >= end:
                return False, mass, kills, t

        # The wall: the goblins standing at it hit it.
        if has_wall and broken_at is None:
            at = [i for i in live if alive[i] and pos[i] >= level.wall_at - 0.01]
            for i in at[:model.wall_attackers]:
                wall -= types[kinds[i]].wall_damage * dt
            if wall <= 0:
                broken_at = t

        # Caves: held goblins hit the cavemen in front; the cavemen hit back.
        if st.caves:
            standing = [c for c in cavemen if c[0] > 0]
            hold = [i for i in live if alive[i] and held[i]]
            if standing and hold:
                for k, i in enumerate(hold):
                    tp = types[kinds[i]]
                    c = standing[k % len(standing)]
                    blow = tp.blow * dt / tp.blow_interval * (1 - st.shield)
                    c[0] -= blow
                    if st.thorns:
                        hit(i, blow * st.thorns)
                    if tp.blow_splash:
                        for c2 in standing[1:3]:
                            c2[0] -= tp.blow_splash * dt / tp.blow_interval * (1 - st.shield)
                aura = 1 + (st.chief_aura if any(c[4] and c[0] > 0 for c in standing) else 0)
                for c in standing:
                    targets = [i for i in hold if alive[i]][: (st.chief_targets if c[4] else 1)]
                    for i in targets:
                        hit(i, c[3] * (st.chief_speed if c[4] else aura) * dt / 1.1)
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

        # Shots. live is sorted front first.
        front = [i for i in live if alive[i]]
        positions = [-pos[i] for i in front]   # ascending, for bisect
        taken = set()
        for src in sources:
            src[0] = min(src[0] + src[1] * dt, 1.0 + src[1] * dt)
            kind = src[2]
            while src[0] >= 1:
                lo, hi = src[3], src[4]
                # The goblin furthest along within reach that no other source is on.
                k = bisect.bisect_left(positions, -hi) if hi < 1e8 else 0
                tgt = None
                best_heavy = None
                while k < len(front) and pos[front[k]] >= lo:
                    i = front[k]
                    if alive[i] and i not in taken and hp[i] - reserved[i] > 0:
                        if kind == "thrower":
                            if kinds[i] == BRUTE:
                                best_heavy = i
                                break
                            if tgt is None:
                                tgt = i
                        elif kinds[i] == BRUTE and kind == "sling" and rng.random() < model.sling_skip_brute:
                            # Slingers mostly pass a brute over for a goblin they can drop (fitted).
                            if tgt is None:
                                tgt = i
                        else:
                            tgt = i
                            break
                    k += 1
                if best_heavy is not None:
                    tgt = best_heavy
                if tgt is None:
                    break
                src[0] -= 1
                taken.add(tgt)
                kidx = front.index(tgt) if kind != "sling" or st.ricochet or st.shrapnel or st.stun_group else 0
                if kind == "sling":
                    hit(tgt, st.stone)
                    if st.stun_chance and rng.random() < st.stun_chance:
                        stun[tgt] = t + st.stun_seconds
                        for b in range(st.stun_group):
                            nxt = _neighbour(front, kidx + 1 + b, alive)
                            if nxt is None:
                                break
                            stun[nxt] = max(stun[nxt], t + st.stun_seconds)
                            if st.stun_splash:
                                hit(nxt, st.stone * st.stun_splash)
                    if st.ricochet and rng.random() < st.ricochet_chance:
                        frac = st.ricochet_frac
                        for b in range(st.ricochet):
                            nxt = _neighbour(front, kidx + 1 + b, alive)
                            if nxt is None:
                                break
                            hit(nxt, st.stone * frac)
                    if st.shrapnel and rng.random() < st.shrapnel_chance:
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
                        hit(i, dmg * (st.heavy_mult if kinds[i] == BRUTE else 1))
                        if st.poison_dps:
                            for g2 in range(1 + st.poison_cloud):
                                j = i if g2 == 0 else _neighbour(front, kidx + b + g2, alive)
                                if j is None:
                                    break
                                burn_dps[j] = max(burn_dps[j], st.poison_dps)
                                burn_until[j] = t + st.poison_seconds
                        dmg *= st.pierce_keep
                else:
                    crit = bool(st.crit_chance) and rng.random() < st.crit_chance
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
                        n = min(st.splash_targets, int(model.crowd * math.pi * (st.splash_radius + model.body) ** 2 + rng.random()))
                        for b in range(n):
                            nxt = _neighbour(front, kidx + 1 + b, alive)
                            if nxt is None:
                                break
                            hit(nxt, dmg * st.splash_frac)
    return False, mass, kills, t


def _neighbour(front, k, alive):
    while k < len(front):
        if alive[front[k]]:
            return front[k]
        k += 1
    return None
