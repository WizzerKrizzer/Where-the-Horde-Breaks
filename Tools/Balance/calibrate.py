"""Fits the model's free numbers to bot runs measured in Unity (2026-11-27).

python calibrate.py         fit, then print every observation against the model
python calibrate.py check   only print, with the numbers in sim.Model
"""
import sys
import random
from dataclasses import replace
from sim import Model, LEVEL1, LEVEL2, run
from tree import stats, maxed
import balance_calc as old

MAP = dict(wall="wall_unlock", stakes="wall_health", gatherers="essence_gatherers", stones="slingers_damage",
           slings="slingers_speed", cords="slingers_range", flint="rock_damage", hands="rock_cooldown", crew="slingers_crew")


def from_level1(d):
    r = {MAP[k]: v for k, v in d.items() if k in MAP}
    if d.get("towers"):
        r["slingers_unlock"] = 1
        r["slingers_towers"] = d["towers"] - 1
    return r


# (name, level, ranks, extra towers, bot kills, bot seconds, bot won)
OBS = [(f"L1 bot run {i + 1}", LEVEL1, from_level1(ranks), None, kills, None, kills >= 200)
       for i, (ranks, kills) in enumerate(old.BOT_RUNS)]
# Level 2 as it is on 2026-11-27 (1000 goblins, 63 brutes, 31 s), MAXED_MIX snapshots, 2-3 runs each.
OBS += [
    ("L2 maxed slingers", LEVEL2, maxed(("slingers",)), None, 695, 59.6, False),
    # Extra Slinger x3 added no damage in Unity (8675 against 8645): suspected bug, kept out of the fit.
    ("L2 + 3 extra slingers (suspect)", LEVEL2, maxed(("slingers",), ["slingers_crew"] * 3), None, 670, 58.6, False),
    ("L2 + 5 caves", LEVEL2, maxed(("slingers", "cave")), {"caves": 2}, 639, 75.7, False),
    ("L2 + 5 spear throwers", LEVEL2, maxed(("slingers", "spear")), {"throwers": 4}, 545, 52.5, False),
    ("L2 + stun, shrapnel", LEVEL2, maxed(("slingers",), ["slingers_stun", "slingers_shrapnel"]), None, 1063, 79.0, True),
    ("L2 + ricochet, stun", LEVEL2, maxed(("slingers",), ["slingers_ricochet", "slingers_stun"]), None, 1063, 83.5, True),
    ("L2 + heavy spear", LEVEL2, maxed(("slingers",), ["spear_heavy"]), None, 980, 77.9, False),
    ("L2 + volley", LEVEL2, maxed(("slingers",), ["spear_volley"]), None, 1063, 88.3, True),
    ("L2 + stun", LEVEL2, maxed(("slingers",), ["slingers_stun"]), None, 716, 60.7, False),
    ("L2 + heavy spear, volley", LEVEL2, maxed(("slingers",), ["spear_heavy", "spear_volley"]), None, 1063, 42.0, True),
]


def score(model, obs=OBS, seeds=(1, 2)):
    err = 0.0
    for name, level, ranks, extra, kills, seconds, won in obs:
        if "suspect" in name:
            continue
        res = [run(level, stats(ranks, extra), model, s) for s in seeds]
        k = sum(r[2] for r in res) / len(res)
        # Kills as a share of the level's goblins, so level 2's 1063 do not drown level 1's 200.
        n = level.runners + level.brutes
        err += ((k - kills) / n * 200) ** 2
        if won and seconds:
            # A won run: also how long it took (10 s off weighs like 10% of the goblins).
            sec = sum(r[3] for r in res) / len(res)
            err += ((sec - seconds) * 2) ** 2
    return (err / len(obs)) ** 0.5


FREE = dict(tower_eff=(0.5, 1.0), spear_eff=(0.5, 1.0), window=(15.0, 50.0), gap=(4.0, 16.0),
            gap_flow=(15.0, 60.0), thrower_eff=(0.4, 1.0), crowd=(0.2, 3.0), l2_reach=(0.6, 3.0),
            sling_skip_brute=(0.0, 1.0), body=(0.0, 0.8),
            l2_tower_eff=(0.8, 1.5), l2_spear_eff=(0.3, 1.2))


def fit(model, rounds=3, obs=OBS):
    best = score(model, obs)
    rng = random.Random(7)
    for _ in range(rounds):
        for name, (lo, hi) in FREE.items():
            for step in (0.25, 0.1, 0.04):
                for sign in (1, -1):
                    v = getattr(model, name) + sign * step * (hi - lo)
                    if not lo <= v <= hi:
                        continue
                    trial = replace(model, **{name: v})
                    e = score(trial, obs)
                    if e < best:
                        best, model = e, trial
    return model, best


def show(model):
    for name, level, ranks, extra, kills, seconds, won in OBS:
        res = [run(level, stats(ranks, extra), model, s) for s in range(4)]
        k = sum(r[2] for r in res) / 4
        sec = sum(r[3] for r in res) / 4
        w = sum(r[0] for r in res) / 4
        print(f"  {name:28s} bot {kills:5d} {'' if seconds is None else f'{seconds:4.0f}s'}{' WIN' if won else ''}"
              f"   model {k:6.0f} {sec:4.0f}s win {w:.0%}")


if __name__ == "__main__":
    import json, os
    m = Model(**json.load(open('model_fit.json'))) if os.path.exists('model_fit.json') else Model()
    if len(sys.argv) < 2 or sys.argv[1] != "check":
        m, e = fit(m)
        print(f"fit score {e:.1f}: {m}")
        import json, dataclasses
        with open("model_fit.json", "w") as f:
            json.dump(dataclasses.asdict(m), f, indent=1)
    show(m)
