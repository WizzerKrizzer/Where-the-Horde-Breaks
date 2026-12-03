"""Quick answer (2026-12-01): how many tries level 2 takes with a set of Challenge Sigil specials,
in under 30 seconds. Plays level 1 like the Smart bot, buys the specials, then plays level 2 on
several seeds at once (one per CPU core) and prints the tries of each and the middle one.

python quick.py spear_volley,slingers_shrapnel            no tower bought with the Victory Sigil
python quick.py spear_pierce,spear_poison spear           with the Spear Throwers
python quick.py "" mammoth --seeds 16 --max 40            no specials, the mammoth, 16 seeds
"""
import argparse
import time
from multiprocessing import Pool
from campaign import play, LEVEL1, LEVEL2
from specials import TOWER_UNLOCK


def game(args):
    plan, tower, seed, max_runs, buy_seeds = args
    l1, r, ke, _ = play(LEVEL1, {}, 0, seed, buy_seeds=buy_seeds)
    r = dict(r)
    if tower:
        r[TOWER_UNLOCK[tower]] = 1
    for nid in plan:
        r[nid] = r.get(nid, 0) + 1
    tries, r, ke, log = play(LEVEL2, r, ke, seed, max_runs=max_runs, buy_seeds=buy_seeds)
    best = max(k for _, _, k, _ in log)
    return l1, tries, best


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("plan", help="comma-separated node ids bought with Challenge Sigils (\"\" for none)")
    ap.add_argument("tower", nargs="?", default=None, help="spear, cave or mammoth (the Victory Sigil tower)")
    ap.add_argument("--seeds", type=int, default=8)
    ap.add_argument("--max", type=int, default=40, help="give up after this many level 2 runs")
    ap.add_argument("--careful", action="store_true", help="the buyer weighs each upgrade on 2 trial runs, like the full tables (twice as slow)")
    a = ap.parse_args()
    plan = [p for p in a.plan.split(",") if p]
    start = time.time()
    with Pool(min(a.seeds, 32)) as pool:
        res = pool.map(game, [(plan, a.tower, s, a.max, 2 if a.careful else 1) for s in range(a.seeds)])
    tries = [t for _, t, _ in res]
    won = sorted(t for t in tries if t)
    print(f"Level 2 with {', '.join(plan) or 'no specials'}{' + ' + a.tower if a.tower else ''}:")
    print(f"  tries per seed: {['-' if t is None else t for t in tries]}  ('-' = no win in {a.max})")
    if won:
        print(f"  middle: {won[len(won) // 2]}   won on {len(won)} of {len(tries)} seeds")
    print(f"  best kills of a run per seed: {[b for _, _, b in res]} (of {LEVEL2.runners + LEVEL2.brutes})")
    print(f"  ({time.time() - start:.0f} s)")


if __name__ == "__main__":
    main()
