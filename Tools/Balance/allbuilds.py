"""Every level 2 build (2026-12-01): each Victory Sigil tower (none, Cave, Spear Throwers, Mammoth)
with every way to spend level 1's 6 Challenge Sigils, played on several seeds. Writes all of them,
fewest tries first, to level2_allbuilds.md and prints the 10 best and the 10 worst.

python allbuilds.py [--seeds 8] [--max 40]
"""
import argparse
import time
from multiprocessing import Pool
from campaign import play, LEVEL1, LEVEL2, all_plans
from specials import TOWER_UNLOCK
from tree import NODES

SIGILS = 6
TOWERS = {None: "none", "cave": "Cave", "spear": "Spear Throwers", "mammoth": "Mammoth"}


def level1(seed):
    tries, r, ke, _ = play(LEVEL1, {}, 0, seed, buy_seeds=1)
    return r, ke


def level2(args):
    tower, label, plan, r, ke, seed, max_runs = args
    r = dict(r)
    if tower:
        r[TOWER_UNLOCK[tower]] = 1
    crew_cap = 0
    spear_crew_cap = 0
    for nid in plan:
        if nid == "slingers_crew":
            crew_cap += 1
        elif nid == "spear_crew":
            spear_crew_cap += 1
        else:
            r[nid] = r.get(nid, 0) + 1
    tries, r, ke, log = play(LEVEL2, r, ke, seed, max_runs=max_runs, buy_seeds=1, crew_cap=crew_cap, spear_crew_cap=spear_crew_cap)
    return tower, label, tries


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--seeds", type=int, default=8)
    ap.add_argument("--max", type=int, default=40)
    a = ap.parse_args()
    start = time.time()
    builds = []
    for tower in TOWERS:
        # The Mammoth costs Challenge Sigils as well as the Victory Sigil.
        extra_cs = int(NODES["mammoth_unlock"].extra_cost) if tower == "mammoth" else 0
        for label, plan in all_plans(tower, SIGILS - extra_cs):
            builds.append((tower, label or "-", plan))
    with Pool() as pool:
        starts = pool.map(level1, range(a.seeds))
        jobs = [(t, l, p, r, ke, s, a.max) for t, l, p in builds for s, (r, ke) in enumerate(starts)]
        print(f"{len(builds)} builds x {a.seeds} seeds = {len(jobs)} campaigns...", flush=True)
        out = pool.map(level2, jobs, chunksize=1)
    table = {}
    for tower, label, tries in out:
        table.setdefault((tower, label), []).append(tries)
    rows = []
    for (tower, label), tries in table.items():
        won = sorted(t for t in tries if t)
        # Seeds that never won count as max + 10, so a build that sometimes fails ranks lower.
        mean = sum(t if t else a.max + 10 for t in tries) / len(tries)
        middle = won[len(won) // 2] if len(won) * 2 > len(tries) else None
        rows.append((mean, TOWERS[tower], label, middle, len(won), tries))
    rows.sort(key=lambda x: x[0])

    def line(n, row):
        mean, tower, label, middle, won, tries = row
        shown = ", ".join(str(t) if t else "-" for t in tries)
        return f"| {n} | {tower} | {label} | {middle if middle else f'>{a.max}'} | {won}/{len(tries)} | {shown} |"

    head = ["| # | Victory Sigil | Challenge Sigils (6) | Middle tries | Seeds won | Tries per seed |",
            "|---|---|---|---|---|---|"]
    with open("level2_allbuilds.md", "w", encoding="utf-8") as f:
        f.write("\n".join(head + [line(n, r) for n, r in enumerate(rows, 1)]) + "\n")
    print("\n10 BEST")
    print("\n".join(head + [line(n, r) for n, r in enumerate(rows[:10], 1)]))
    print("\n10 WORST")
    print("\n".join(head + [line(len(rows) - 9 + i, r) for i, r in enumerate(rows[-10:])]))
    print(f"\nall {len(rows)} in level2_allbuilds.md ({time.time() - start:.0f} s)")


if __name__ == "__main__":
    main()
