"""The fast method (2026-11-28): every special alone and every pair, not every combination.

Combinations grow into thousands, but a combination is about as strong as its parts plus their
pairwise synergies. So: (1) each special alone must land inside the target band of tries, (2) no
pair may be much stronger than its two parts suggest. Specials x specials is a few hundred
campaigns, minutes on all cores; the full table is then only a check on the extremes.

python specials.py            singles and pairs on level 2, written to level2_specials.md
"""
import sys
from itertools import combinations
from multiprocessing import Pool
from campaign import play, LEVEL1, LEVEL2, GENERAL, OWN, SHORT

TOWER_UNLOCK = {"cave": "cave_unlock", "spear": "spear_unlock", "mammoth": "mammoth_unlock"}
SIGILS = 6
SEEDS = (10, 11)


def specials_for(tower):
    items = [(SHORT[k], [k]) for k in {**GENERAL, **OWN[tower]}]
    items += [("1 Extra Slinger", ["slingers_crew"]), ("2 Extra Slinger", ["slingers_crew"] * 2),
              ("3 Extra Slinger", ["slingers_crew"] * 3)]
    return items


def cost(nodes):
    from tree import KNOBS, NODES
    prices = {**GENERAL, **OWN["cave"], **OWN["spear"], **OWN["mammoth"], "spear_volley": KNOBS["volley_price"]}
    crew = nodes.count("slingers_crew")
    p = KNOBS["crew_price"]
    crew_costs = NODES["slingers_crew"].costs
    crew_total = sum(crew_costs[:crew]) if p == crew_costs[0] else sum(p + 2 * i for i in range(crew))
    return sum(prices[n] for n in nodes if n != "slingers_crew") + crew_total


def case(args):
    tower, label, nodes, start, ke, seed = args
    r = dict(start)
    if tower:
        r[TOWER_UNLOCK[tower]] = 1
    for n in nodes:
        r[n] = r.get(n, 0) + 1
    tries, r, ke, log = play(LEVEL2, r, ke, seed)
    return tower, label, tries, sum(x[3] for x in log) / 60


def table(rows, path):
    rows.sort(key=lambda x: (x[2], x[3]))
    lines = ["| Victory Sigil | Specials | Sigils | Tries | Play time | |", "|---|---|---|---|---|---|"]
    for tower, label, mean, minutes, sig in rows:
        flag = "too easy" if mean < 5 else ("too hard" if mean > 25 else "ok")
        lines.append(f"| {tower} | {label} | {sig} | {'>40' if mean >= 99 else round(mean, 1)} | {minutes:.0f} min | {flag} |")
    with open(path, "w", encoding="utf-8") as f:
        f.write(chr(10).join(lines) + chr(10))


def main(pairs=True, path="level2_specials.md"):
    with Pool() as pool:
        res = pool.starmap(play, [(LEVEL1, {}, 0, s) for s in range(len(SEEDS))])
    starts = [(r, ke) for tries, r, ke, log in res]
    print("Level 1 tries:", [x[0] for x in res], flush=True)
    jobs = []
    for tower in (None, "cave", "spear"):
        singles = specials_for(tower)
        groups = [(l, n) for l, n in singles]
        if pairs:
            for (l1, n1), (l2, n2) in combinations(singles, 2):
                if "Extra Slinger" in l1 and "Extra Slinger" in l2:
                    continue
                groups.append((f"{l1} + {l2}", n1 + n2))
        for label, nodes in groups:
            if cost(nodes) > SIGILS:
                continue
            for k, (r, ke) in enumerate(starts):
                jobs.append((tower, label, nodes, r, ke, SEEDS[k]))
    print(f"{len(jobs)} campaigns...", flush=True)
    with Pool() as pool:
        out = pool.map(case, jobs)
    by = {}
    for tower, label, tries, minutes in out:
        by.setdefault((tower, label), []).append((tries or 99, minutes))
    rows = []
    for (tower, label), res in by.items():
        mean = 99 if any(t == 99 for t, m in res) else sum(t for t, m in res) / len(res)
        nodes = next(j[2] for j in jobs if j[0] == tower and j[1] == label)
        rows.append(({None: "none", "cave": "Cave", "spear": "Spear Throwers"}[tower], label, mean,
                     sum(m for t, m in res) / len(res), cost(nodes)))
    table(rows, path)
    print("written to", path)
    return rows


if __name__ == "__main__":
    main(pairs="singles" not in sys.argv)
