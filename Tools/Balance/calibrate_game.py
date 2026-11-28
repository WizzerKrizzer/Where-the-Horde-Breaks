"""Refit sim.Model to the 2026-11-28 in-game measurements (fixed ranks, level 2, 8 runs each)."""
import sys, json, collections, random, dataclasses
sys.path.insert(0, r"C:\Users\Svetoslav\Documents\Tower Defense Game\Tools\Balance")
from multiprocessing import Pool
from dataclasses import replace
from sim import Model, LEVEL2, run
from tree import stats
import calibrate

SNAP = r"C:\Users\Svetoslav\AppData\LocalLow\Codex Prototype\Tower Defense Roguelite\balance_bot_smart_level_01.json"
BASE = dict(collections.Counter(json.load(open(SNAP))["purchasedUpgradeIds"]))
# label: (plan, game kills mean of 8, base label)
GAME = {
    "none": ("", 358.9, None), "stun": ("slingers_stun", 359.6, "none"), "precise": ("spear_precise", 395.9, "none"),
    "ricochet": ("slingers_ricochet", 378.0, "none"), "shrapnel": ("slingers_shrapnel", 364.8, "none"),
    "volley": ("spear_volley", 368.0, "none"), "heavy": ("spear_heavy", 509.4, "none"), "crew": ("slingers_crew", 510.8, "none"),
    "spear": ("spear_unlock", 372.1, "none"), "poison": ("spear_unlock,spear_poison", 387.1, "spear"),
    "pierce": ("spear_unlock,spear_pierce", 381.9, "spear"), "cave": ("cave_unlock", 361.9, "none"),
    "torches": ("cave_unlock,cave_torches", 379.8, "cave"), "chief": ("cave_unlock,cave_chief", 357.4, "cave"),
}
GAME_SECONDS = 50.3
SEEDS = range(1, 7)
# Level 1 bot runs and the level 2 maxed runs whose mechanics did not change since.
KEEP = [o for o in calibrate.OBS if o[0].startswith("L1") or o[0] in ("L2 maxed slingers", "L2 + 5 caves", "L2 + 5 spear throwers")]


def ranks(plan):
    r = dict(BASE)
    for n in [p for p in plan.split(",") if p]:
        r[n] = r.get(n, 0) + 1
    return r


def one(a):
    model, kind, key, seed = a
    if kind == "g":
        won, mass, kills, sec = run(LEVEL2, stats(ranks(GAME[key][0])), model, seed)
        return kind, key, kills, sec
    name, level, rk, extra, kills, seconds, won = KEEP[key]
    res = run(level, stats(rk, extra), model, seed)
    return kind, key, res[2], res[3]


def evaluate(model, pool):
    jobs = [(model, "g", k, s) for k in GAME for s in SEEDS] + [(model, "o", i, s) for i in range(len(KEEP)) for s in (1, 2)]
    acc = collections.defaultdict(list)
    for kind, key, k, sec in pool.map(one, jobs):
        acc[(kind, key)].append((k, sec))
    mean = {key: (sum(x[0] for x in v) / len(v), sum(x[1] for x in v) / len(v)) for key, v in acc.items()}
    return mean


def score(model, pool, verbose=False):
    m = evaluate(model, pool)
    err, n = 0.0, 0
    for key, (plan, kills, base) in GAME.items():
        k, sec = m[("g", key)]
        err += ((k - kills) / 1063 * 200) ** 2; n += 1
        if base:
            d_model = k - m[("g", base)][0]
            d_game = kills - GAME[base][1]
            err += 2 * ((d_model - d_game) / 1063 * 200) ** 2; n += 1   # the gains count twice
        else:
            err += ((sec - GAME_SECONDS) * 2) ** 2; n += 1
        if verbose:
            print(f"  {key:9s} game {kills:6.1f}  model {k:6.1f} ({sec:4.1f}s)" + (f"  gain game {kills - GAME[base][1]:+6.1f} model {k - m[('g', base)][0]:+6.1f}" if base else ""))
    for i, (name, level, rk, extra, kills, seconds, won) in enumerate(KEEP):
        k, sec = m[("o", i)]
        err += ((k - kills) / (level.runners + level.brutes) * 200) ** 2; n += 1
        if verbose and not name.startswith("L1"):
            print(f"  {name:28s} bot {kills} model {k:.0f}")
    return (err / n) ** 0.5


if __name__ == "__main__":
    m = Model(**json.load(open(r"C:\Users\Svetoslav\Documents\Tower Defense Game\Tools\Balance\model_fit.json")))
    with Pool() as pool:
        if "check" in sys.argv:
            print(score(m, pool, True)); sys.exit()
        best = score(m, pool)
        print("start", round(best, 2), flush=True)
        FREE = dict(calibrate.FREE, spear_reach=(1.0, 10.0), wall_attackers=(2, 8))
        for rnd in range(3):
            for name, (lo, hi) in FREE.items():
                for step in (0.25, 0.1, 0.04):
                    for sign in (1, -1):
                        v = getattr(m, name) + sign * step * (hi - lo)
                        if isinstance(getattr(m, name), int):
                            v = int(round(v))
                        if not lo <= v <= hi:
                            continue
                        t = replace(m, **{name: v})
                        e = score(t, pool)
                        if e < best:
                            best, m = e, t
                            print(f"{rnd} {name}={v:.3f} -> {e:.2f}", flush=True)
        print(dataclasses.asdict(m))
        json.dump(dataclasses.asdict(m), open(sys.argv[1] if len(sys.argv) > 1 else "fit_out.json", "w"), indent=1)
        score(m, pool, True)
