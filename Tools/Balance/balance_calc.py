"""Balance calculator (2026-11-27): how many tries a level takes, by math, without Unity.

A run is a small queue model: goblins spawn in a random stream, walk to the wall, and the
towers and the spear hit the front-most goblin in reach. The wall falls to the goblins
standing at it; the first goblin past the broken wall loses the run. Kill Essence from each
run buys upgrades (a greedy buyer like the Smart bot), and the calculator counts the runs
until the first win.

Usage:  python Tools/Balance/balance_calc.py [calibrate|level1|strategies|challenges|all]
"""
import bisect
import math
import random
import sys
from dataclasses import dataclass, field

# ---------------------------------------------------------------- model constants
# Fitted to the Smart bot's level 1 report (Logs/Reports/LevelOneBot/report.txt); see calibrate().
@dataclass
class Model:
    tower_eff: float = 0.80      # share of a tower's throws that land on a goblin
    spear_eff: float = 0.90      # share of the spear's cooldowns turned into a hit (player/bot clicking)
    reach_age: float = 1.0       # seconds after spawning before the spear reaches a goblin
    wall_age: float = 13.0       # seconds a goblin walks to the wall
    wall_attackers: int = 3      # goblins that can hit the wall at once
    escape_after_break: float = 1.5   # seconds from the broken wall to the road's end
    window: float = 9.0          # seconds of walk a tower reaches (its range along the road)
    gap: float = 2.5             # seconds of walk between one tower's spot and the next
    range_gain: float = 0.5      # more seconds of reach per metre of extra range


# ---------------------------------------------------------------- level data
@dataclass
class Level:
    name: str
    count: int
    rate: float                  # goblins a second
    hp_min: float
    hp_max: float
    wall_hit: float = 1.0        # wall damage a goblin deals a second
    allow_spear: bool = True
    allow_wall: bool = True
    max_towers: int = 99


LEVEL1 = Level("Level 1", 200, 10.0, 8.0, 14.0)


# ---------------------------------------------------------------- upgrades (level 1 tree)
@dataclass
class Node:
    id: str
    ranks: int
    cost: float
    growth: float = 1.2
    costs: list = None           # explicit per-rank prices
    currency: str = "KE"

    def price(self, rank):
        if self.costs:
            return self.costs[rank]
        return max(1, math.ceil(self.cost * self.growth ** rank - 1e-9))


NODES = {n.id: n for n in [
    Node("towers", 6, 0, costs=[1, 3, 7, 15, 24, 46]),          # Slingers unlock + More Towers
    Node("wall", 1, 1),
    Node("stakes", 10, 2, 1.3),                                  # +5 wall health
    Node("gatherers", 5, 0, costs=[2, 4, 8, 10, 26]),            # +3 KE a run
    Node("stones", 8, 2, 1.2),                                   # +12% slinger damage
    Node("slings", 8, 3, 1.2),                                   # +8% slinger fire rate
    Node("cords", 6, 4, 1.25),                                   # +0.4 m range
    Node("flint", 10, 2, 1.2),                                   # +10% spear damage
    Node("hands", 8, 3, 1.2),                                    # -6% spear cooldown
    Node("crew", 6, 0, costs=[1, 2, 3, 4, 5, 6], currency="CS"),  # +1 slinger a tower
]}


@dataclass
class Build:
    ranks: dict = field(default_factory=lambda: {k: 0 for k in NODES})

    def copy(self):
        return Build(dict(self.ranks))

    # The numbers the game derives from the ranks (GameSession.ApplyProgressionStats).
    def stats(self, level):
        r = self.ranks
        towers = min(r["towers"], level.max_towers)
        crew = 2 + r["crew"]
        stone = 6.0 * (1 + 0.12 * r["stones"])
        interval = (1 / 1.15 ** 2) / (1 + 0.08 * r["slings"]) * 2 / crew
        spear = 12.0 * (1 + 0.10 * r["flint"]) if level.allow_spear else 0.0
        cooldown = 0.7 * max(0.1, 1 - 0.06 * r["hands"])
        wall = (20 + 5 * r["stakes"]) if (r["wall"] and level.allow_wall) else 0
        return dict(towers=towers, stone=stone, interval=interval, range_bonus=0.4 * r["cords"],
                    spear=spear, cooldown=cooldown, wall=wall)


# ---------------------------------------------------------------- one run
def run(level, build, model, seed):
    """Returns (won, kills, seconds)."""
    rng = random.Random(seed)
    s = build.stats(level)
    mean_gap = 1 / level.rate
    spawn, hp, t = [], [], 0.0
    for _ in range(level.count):
        spawn.append(t)
        hp.append(rng.uniform(level.hp_min, level.hp_max))
        t += min(rng.expovariate(1 / mean_gap), 3 * mean_gap)

    per_tower = s["towers"] and 1 / s["interval"] * model.tower_eff
    spear_rate = (1 / s["cooldown"]) * model.spear_eff if s["spear"] > 0 else 0.0
    dt = 0.05
    t = 0.0
    front = 0                       # the oldest goblin still alive
    spawned = 0
    alive = [True] * level.count
    # Where each tower stands, as the walk ages of the goblins it reaches: the first by the wall
    # (it also reaches the pile there), the next ones a gap further up the road each.
    w = model.window + model.range_gain * s["range_bonus"]
    # [ready shots, shots a second, damage, target, youngest age, oldest age]
    sources = []
    for i in range(s["towers"]):
        centre = model.wall_age - w / 2 - i * model.gap
        sources.append([0.0, per_tower, s["stone"], None, max(0.0, centre - w / 2), 1e9 if i == 0 else centre + w / 2])
    if spear_rate > 0:
        sources.append([0.0, spear_rate, s["spear"], None, model.reach_age, 1e9])
    wall = s["wall"]
    has_wall = wall > 0
    broken_at = None
    kills = 0
    while True:
        t += dt
        while spawned < level.count and spawn[spawned] <= t:
            spawned += 1
        # Each source (every tower, the spear) keeps its own goblin, the oldest one in reach that
        # no other source is on; a ready shot waits for a goblin and is not lost.
        for src in sources:
            src[0] = min(src[0] + src[1] * dt, 1.0 + src[1] * dt)
            while src[0] >= 1:
                tgt = src[3]
                if tgt is None or not alive[tgt] or t - spawn[tgt] > src[5]:
                    taken = {o[3] for o in sources if o is not src}
                    tgt = None
                    i = max(front, bisect.bisect_left(spawn, t - src[5]))
                    while i < spawned and t - spawn[i] >= src[4]:
                        if alive[i] and i not in taken:
                            tgt = i
                            break
                        i += 1
                    src[3] = tgt
                if tgt is None:
                    break
                src[0] -= 1
                hp[tgt] -= src[2]
                if hp[tgt] <= 0:
                    alive[tgt] = False
                    kills += 1
        while front < spawned and not alive[front]:
            front += 1
        if kills >= level.count:
            return True, kills, t
        # Goblins at the wall (alive and old enough).
        at_wall = 0
        i = front
        while i < spawned and t - spawn[i] >= model.wall_age:
            at_wall += alive[i]
            i += 1
        if has_wall and broken_at is None:
            wall -= min(at_wall, model.wall_attackers) * level.wall_hit * dt
            if wall <= 0:
                broken_at = t
        if at_wall:
            gone = (broken_at is not None and t - broken_at >= model.escape_after_break) or \
                   (not has_wall and t - spawn[front] >= model.wall_age + model.escape_after_break)
            if gone:
                return False, kills, t
        if t > 300:
            return False, kills, t


def mean_run(level, build, model, seeds):
    res = [run(level, build, model, s) for s in seeds]
    return (sum(r[0] for r in res) / len(res), sum(r[1] for r in res) / len(res),
            sum(r[2] for r in res) / len(res))


# ---------------------------------------------------------------- calibration
# Smart bot, report of 2026-11-19: ranks before each run and the kills it got.
BOT_RUNS = [
    (dict(), 20),
    (dict(towers=1, wall=1), 31),
    (dict(towers=1, wall=1, gatherers=1), 37),
    (dict(towers=1, wall=1, gatherers=2), 31),
    (dict(towers=2, wall=1, gatherers=3), 39),
    (dict(towers=3, wall=1, gatherers=3, stakes=1, flint=1, stones=1), 56),
    (dict(towers=3, wall=1, gatherers=4, stakes=1, flint=1, stones=1, slings=1), 56),
    (dict(towers=4, wall=1, gatherers=4, stakes=2, flint=1, stones=1, slings=1), 75),
    (dict(towers=4, wall=1, gatherers=4, stakes=2, flint=1, stones=5, slings=2), 105),
    (dict(towers=4, wall=1, gatherers=4, stakes=3, flint=2, stones=5, slings=3, cords=2), 102),
    (dict(towers=4, wall=1, gatherers=4, stakes=4, flint=2, stones=7, slings=4, cords=2), 140),
    (dict(towers=5, wall=1, gatherers=4, stakes=4, flint=2, stones=7, slings=4, cords=2), 158),
    (dict(towers=5, wall=1, gatherers=4, stakes=5, flint=2, stones=7, slings=5, cords=4), 200),
]


def build_of(ranks):
    b = Build()
    b.ranks.update(ranks)
    return b


# The bot's challenge results (2026-11-25, 20 ladders): the chance one try wins, with about the
# builds it bought from each budget.
BOT_CHALLENGES = [
    (Level("Small Outpost", 200, 10.0, 8.0, 14.0, max_towers=3),
     dict(towers=3, wall=1, stakes=5, stones=8, slings=6, cords=1, flint=2, hands=2, crew=1), 0.9),
    (Level("No Spear", 200, 10.0, 8.0, 14.0, allow_spear=False),
     dict(towers=5, wall=1, stakes=1, stones=5, slings=6, crew=2), 0.31),
    (Level("Double Horde", 400, 20.0, 8.0, 14.0, allow_wall=False),
     dict(towers=6, stones=8, slings=8, flint=2, hands=2, crew=2), 0.12),
]


CHALLENGE_WEIGHT = 0.0  # the bot's challenge builds are guesses; only a check, not fitted


def calibration_error(model, seeds=range(4), challenge_seeds=range(12)):
    err = 0.0
    for ranks, kills in BOT_RUNS:
        _, k, _ = mean_run(LEVEL1, build_of(ranks), model, seeds)
        err += (k - kills) ** 2
    kills_rms = math.sqrt(err / len(BOT_RUNS))
    win_err = 0.0
    for level, ranks, win in BOT_CHALLENGES:
        w, _, _ = mean_run(level, build_of(ranks), model, [900 + i for i in challenge_seeds])
        win_err += (w - win) ** 2
    # 10 kills of error weigh like 25% of win chance.
    return kills_rms + CHALLENGE_WEIGHT * math.sqrt(win_err / len(BOT_CHALLENGES))


def calibrate():
    import itertools
    best = None
    grid = itertools.product((0.5, 0.65, 0.8, 0.95), (0.75, 0.9, 1.0), (3.0, 5.0, 7.0, 9.0), (1.5, 2.5, 3.5), (3, 4))
    for tower_eff, spear_eff, window, gap, attackers in grid:
        m = Model(tower_eff=tower_eff, spear_eff=spear_eff, window=window, gap=gap, wall_attackers=attackers)
        e = calibration_error(m, seeds=range(2), challenge_seeds=range(6))
        if best is None or e < best[0]:
            best = (e, m)
    e, m = best
    print(f"best fit: score {e:.1f}  {m}")
    report(m)
    return m


def report(m):
    for ranks, kills in BOT_RUNS:
        won, k, sec = mean_run(LEVEL1, build_of(ranks), m, range(6))
        print(f"  bot {kills:4d}  model {k:6.1f}  win {won:.0%}  {sec:5.1f} s")
    for level, ranks, win in BOT_CHALLENGES:
        w, k, _ = mean_run(level, build_of(ranks), m, [900 + i for i in range(30)])
        print(f"  {level.name:14s} bot win {win:.0%}  model {w:.0%}  kills {k:.0f}")


# ---------------------------------------------------------------- the buyer (like the Smart bot)
def value(level, build, model, seeds):
    win, kills, _ = mean_run(level, build, model, seeds)
    return kills + 100 * win


def campaign(level, model, seed, plan=None, sigils=0, start=None, max_runs=60, eval_seeds=(101, 102, 103),
             allowed=None, ke=0):
    """Plays runs until the first win. Returns the number of runs (or None) and the log."""
    build = start.copy() if start else Build()
    cs = sigils
    log = []
    allowed = allowed or [k for k in NODES]
    for attempt in range(1, max_runs + 1):
        ke = buy(level, build, model, ke, eval_seeds, allowed, plan, cs_left=[cs])
        won, kills, sec = run(level, build, model, seed * 1000 + attempt)
        log.append((attempt, won, kills, sec, dict(build.ranks)))
        if won:
            return attempt, log
        ke += kills // 10 + 3 * build.ranks["gatherers"]
    return None, log


def buy(level, b, model, ke, seeds, allowed, plan, cs_left, save=True):
    # Sigils go first, in the plan's order.
    for node_id in (plan or []):
        n = NODES[node_id]
        if b.ranks[node_id] < n.ranks and n.price(b.ranks[node_id]) <= cs_left[0]:
            cs_left[0] -= n.price(b.ranks[node_id])
            b.ranks[node_id] += 1
    # The Smart bot's opening: the first tower, the wall, then Gatherers to 3.
    for node_id, upto in (("towers", 1), ("wall", 1), ("gatherers", 3)):
        while node_id in allowed and b.ranks[node_id] < upto and NODES[node_id].price(b.ranks[node_id]) <= ke:
            ke -= NODES[node_id].price(b.ranks[node_id])
            b.ranks[node_id] += 1
        if b.ranks[node_id] < upto and node_id in allowed:
            return ke
    while True:
        base = value(level, b, model, seeds)
        best = None
        for node_id in allowed:
            n = NODES[node_id]
            if n.currency != "KE" or b.ranks[node_id] >= n.ranks:
                continue
            price = n.price(b.ranks[node_id])
            if not save and price > ke:
                continue
            if node_id == "gatherers":
                gain = 15.0
            else:
                trial = b.copy()
                trial.ranks[node_id] += 1
                gain = value(level, trial, model, seeds) - base
            if best is None or gain / price > best[0]:
                best = (gain / price, node_id, price)
        if best is None or best[0] <= 0 or best[2] > ke:
            return ke
        ke -= best[2]
        b.ranks[best[1]] += 1


def level1(model, campaigns=10):
    tries = []
    for c in range(campaigns):
        n, log = campaign(LEVEL1, model, seed=c)
        tries.append(n)
    ok = [t for t in tries if t]
    print(f"Level 1, Smart buyer: tries {sorted(ok)}  mean {sum(ok)/len(ok):.1f}  (bot 13-15, user 12)")
    n, log = campaign(LEVEL1, model, seed=0)
    for attempt, won, kills, sec, ranks in log:
        short = " ".join(f"{k}{v}" for k, v in ranks.items() if v)
        print(f"  run {attempt:2d} {'WIN ' if won else 'loss'} kills {kills:3d} {sec:4.1f}s  {short}")


STRATEGIES = [
    ("Smart (all upgrades)", None),
    ("no Gatherers", [k for k in NODES if k != "gatherers"]),
    ("towers only, spear never upgraded", [k for k in NODES if k not in ("flint", "hands")]),
    ("spear only, one tower", ["wall", "stakes", "gatherers", "flint", "hands"]),
    ("no wall", [k for k in NODES if k not in ("wall", "stakes")]),
]


def strategies(model, campaigns=8):
    print("Level 1 strategies (tries to the first win, %d campaigns each):" % campaigns)
    for name, allowed in STRATEGIES:
        start = None
        if allowed is not None and "towers" not in allowed:
            start = build_of({"towers": 1})
        tries = [campaign(LEVEL1, model, seed=c, allowed=allowed, start=start, max_runs=40)[0] for c in range(campaigns)]
        ok = sorted(t for t in tries if t)
        lost = len(tries) - len(ok)
        mean = f"{sum(ok)/len(ok):5.1f}" if ok else "  -  "
        print(f"  {name:36s} mean {mean}  range {ok[0] if ok else '-'}-{ok[-1] if ok else '-'}" + (f"  never won {lost}/{len(tries)}" if lost else ""))


def spend_budget(level, model, ke, cs, plan, allowed):
    b = Build()
    cs_left = [cs]
    for node_id in plan:
        n = NODES[node_id]
        if b.ranks[node_id] < n.ranks and n.price(b.ranks[node_id]) <= cs_left[0]:
            cs_left[0] -= n.price(b.ranks[node_id])
            b.ranks[node_id] += 1
    for node_id in ("towers", "wall"):
        if node_id in allowed and ke >= NODES[node_id].price(0):
            ke -= NODES[node_id].price(0)
            b.ranks[node_id] += 1
    buy(level, b, model, ke, (201, 202, 203), [k for k in allowed if k != "gatherers"], None, [0], save=False)
    return b


CHALLENGES = [
    # name, level, KE, CS, goal (bot, 2026-11-25)
    ("Easy: Small Outpost (3 towers)", Level("Small Outpost", 200, 10.0, 8.0, 14.0, max_towers=3), 185, 1, "try 1"),
    ("Medium: No Spear", Level("No Spear", 200, 10.0, 8.0, 14.0, allow_spear=False), 110, 3, "~3 tries"),
    ("Hard: Double Horde (400, no wall)", Level("Double Horde", 400, 20.0, 8.0, 14.0, allow_wall=False), 210, 3, "~8 tries"),
]


def challenges(model, seeds=40):
    print("Level 1 challenges (fresh tree with the budget, Extra Slingers bought with the sigils):")
    for name, level, ke, cs, goal in CHALLENGES:
        allowed = [k for k in NODES if not (not level.allow_spear and k in ("flint", "hands"))
                   and not (not level.allow_wall and k in ("wall", "stakes"))]
        b = spend_budget(level, model, ke, cs, ["crew"] * 6, allowed)
        wins = sum(run(level, b, model, 5000 + i)[0] for i in range(seeds)) / seeds
        tries = f"{1 / wins:4.1f}" if wins > 0 else "never"
        short = " ".join(f"{k}{v}" for k, v in b.ranks.items() if v)
        print(f"  {name:36s} win {wins:4.0%}  ~tries {tries}  (goal {goal})  {short}")


if __name__ == "__main__":
    what = sys.argv[1] if len(sys.argv) > 1 else "level1"
    m = Model()
    if what == "calibrate":
        calibrate()
    elif what == "report":
        report(m)
    elif what == "level1":
        level1(m)
    elif what == "strategies":
        strategies(m)
    elif what == "challenges":
        challenges(m)
    elif what == "all":
        level1(m)
        strategies(m)
        challenges(m)
