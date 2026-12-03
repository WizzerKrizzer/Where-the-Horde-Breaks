"""Power per sigil (2026-11-28): the fast way to balance specials however many combinations there are.

For each special: play level 1 like the Smart bot, then 8 runs of level 2 with the special bought
from the start (its Kill Essence upgrades bought as the bot sees fit). Its power is how many more
enemies the 8th run kills than without it, per sigil it costs. When every special has about the same
power per sigil, every way to spend the same sigils is about as strong, so the combinations need no
table of their own; pairs (synergies) are checked separately.

python power.py           every special, written to level2_power.md
"""
import sys
from multiprocessing import Pool
from campaign import buy, LEVEL1, LEVEL2, MODEL, play
from sim import run
from tree import stats
from specials import specials_for, cost, TOWER_UNLOCK

RUNS = 8
_DEFAULT_KNOBS = None
SEEDS = (21, 22, 23, 24, 25, 26)


def strength(level, r, ke, seed, runs=RUNS):
    """Kills of the last of `runs` runs (the whole wave, plus a bonus when it was already won)."""
    total = level.runners + level.brutes
    r = dict(r)
    score = 0.0
    for attempt in range(1, runs + 1):
        ke = buy(level, r, ke, (seed * 100 + 1, seed * 100 + 2))
        won, mass, kills, sec = run(level, stats(r), MODEL, seed * 1000 + attempt)
        ke += int(mass // 10) + 3 * r.get("essence_gatherers", 0)
        if attempt == runs:
            score = kills
        if won:
            # Won early: worth more the earlier it fell.
            return total + 50 * (runs - attempt + 1)
    return score


def job(args):
    tower, label, nodes, start, ke, seed = args[:6]
    import tree
    # A worker runs many jobs: start each from the default knobs.
    global _DEFAULT_KNOBS
    if _DEFAULT_KNOBS is None:
        _DEFAULT_KNOBS = dict(tree.KNOBS)
    tree.KNOBS.clear()
    tree.KNOBS.update(_DEFAULT_KNOBS)
    if len(args) > 6:
        tree.KNOBS.update(args[6])
    r = dict(start)
    if tower:
        r[TOWER_UNLOCK[tower]] = 1
    for n in nodes:
        r[n] = r.get(n, 0) + 1
    return tower, label, strength(LEVEL2, r, ke, seed)


def level1_starts():
    with Pool() as pool:
        res = pool.starmap(play, [(LEVEL1, {}, 0, s) for s in range(len(SEEDS))])
    return [(r, ke) for tries, r, ke, log in res]


def powers(groups_by_tower, starts):
    jobs = []
    for tower, groups in groups_by_tower.items():
        for label, nodes in [("(nothing)", [])] + groups:
            for k, (r, ke) in enumerate(starts):
                jobs.append((tower, label, nodes, r, ke, SEEDS[k]))
    with Pool() as pool:
        out = pool.map(job, jobs)
    by = {}
    for tower, label, s in out:
        by.setdefault((tower, label), []).append(s)
    mean = {k: sum(v) / len(v) for k, v in by.items()}
    result = []
    for tower, groups in groups_by_tower.items():
        base = mean[(tower, "(nothing)")]
        for label, nodes in groups:
            sig = cost(nodes)
            result.append((tower, label, sig, mean[(tower, label)], (mean[(tower, label)] - base) / sig, base))
    return result


def main():
    starts = level1_starts()
    groups = {t: specials_for(t) for t in (None, "cave", "spear", "mammoth")}
    result = powers(groups, starts)
    result.sort(key=lambda x: -x[4])
    lines = ["| Victory Sigil | Special | Sigils | Kills on run 8 | Without | Power per sigil |", "|---|---|---|---|---|---|"]
    for tower, label, sig, s, per, base in result:
        tw = {None: "none", "cave": "Cave", "spear": "Spear Throwers", "mammoth": "Mammoth"}[tower]
        lines.append(f"| {tw} | {label} | {sig} | {s:.0f} | {base:.0f} | {per:+.0f} |")
    with open("level2_power.md", "w", encoding="utf-8") as f:
        f.write(chr(10).join(lines) + chr(10))
    print(chr(10).join(lines))


if __name__ == "__main__":
    main()
