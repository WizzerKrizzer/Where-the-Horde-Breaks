"""Finds each special's main number so that its power per sigil hits one target (2026-11-28).

python tune.py [target]     default target 80 more kills on the 8th level 2 run, per sigil
Writes level2_tuning.md. The specials are tuned all at once, a step at a time, on every core.
"""
import sys
from multiprocessing import Pool
import tree
from power import job, level1_starts, SEEDS
from specials import cost

# special nodes, its Victory Sigil tower, the knob, and the range (ints are tried one by one)
SPECIALS = [
    ("Extra Slinger", ["slingers_crew"], None, "crew_price", [1, 2, 3, 4, 5]),
    ("Ricochet", ["slingers_ricochet"], None, "ricochet_frac", (5.0, 80.0)),
    ("Shrapnel", ["slingers_shrapnel"], None, "shrapnel_frac", (5.0, 80.0)),
    ("Stun", ["slingers_stun"], None, "stun_chance", (15.0, 100.0)),
    ("Volley", ["spear_volley"], None, "volley_price", [3, 4, 5, 6, 7]),
    ("Heavy Spear", ["spear_heavy"], None, "heavy_frac", (30.0, 150.0)),
    ("Precise", ["spear_precise"], None, "precise_chance", (15.0, 100.0)),
    ("Pierce", ["spear_pierce"], "spear", "pierce_count", [1, 2]),
    ("Poison", ["spear_poison"], "spear", "poison_dps", (2.0, 40.0)),
    ("Big Game", ["spear_big_game"], "spear", "big_game_mult", (2.0, 12.0)),
    ("Shields", ["cave_shields"], "cave", "shield_pct", (10.0, 80.0)),
    ("Chief", ["cave_chief"], "cave", "chief_aura", (25.0, 200.0)),
    ("Torches", ["cave_torches"], "cave", "torch_dps", (2.0, 40.0)),
]


def evaluate(pool, starts, settings):
    """settings: list of (special index, knob value). Returns {(index, value): power per sigil}."""
    jobs = []
    for idx, value in settings:
        name, nodes, tower, knob, rng = SPECIALS[idx]
        knobs = {knob: value}
        for k, (r, ke) in enumerate(starts):
            jobs.append((tower, f"{idx}|{value}", nodes, r, ke, SEEDS[k], knobs))
    for tower in (None, "cave", "spear"):
        for k, (r, ke) in enumerate(starts):
            jobs.append((tower, "base", [], r, ke, SEEDS[k], {}))
    out = pool.map(job, jobs)
    base = {}
    raw = {}
    for tower, label, s in out:
        if label == "base":
            base.setdefault(tower, []).append(s)
        else:
            raw.setdefault(label, []).append(s)
    base = {t: sum(v) / len(v) for t, v in base.items()}
    result = {}
    for idx, value in settings:
        name, nodes, tower, knob, rng = SPECIALS[idx]
        tree.KNOBS[knob] = value
        sig = cost(nodes)
        tree.KNOBS[knob] = DEFAULTS[knob]
        vals = raw[f"{idx}|{value}"]
        result[(idx, value)] = ((sum(vals) / len(vals)) - base[tower]) / sig
    return result


DEFAULTS = dict(tree.KNOBS)


def main(target):
    starts = level1_starts()
    lines = [f"Target: {target:+.0f} kills on the 8th level 2 run, per sigil.", "",
             "| Special | Number | Now | Power now | Tuned | Power tuned |", "|---|---|---|---|---|---|"]
    with Pool() as pool:
        now = evaluate(pool, starts, [(i, DEFAULTS[s[3]]) for i, s in enumerate(SPECIALS)])
        # Whole numbers: try every value once.
        discrete = [(i, v) for i, s in enumerate(SPECIALS) if isinstance(s[4], list) for v in s[4]]
        found = evaluate(pool, starts, discrete)
        best = {}
        for i, s in enumerate(SPECIALS):
            if isinstance(s[4], list):
                v = min(s[4], key=lambda v: abs(found[(i, v)] - target))
                best[i] = (v, found[(i, v)])
        # Ranges: bisection, power grows with the number.
        cont = [i for i, s in enumerate(SPECIALS) if not isinstance(s[4], list)]
        lo = {i: SPECIALS[i][4][0] for i in cont}
        hi = {i: SPECIALS[i][4][1] for i in cont}
        last = {}
        for step in range(7):
            mids = {i: (lo[i] + hi[i]) / 2 for i in cont}
            res = evaluate(pool, starts, [(i, mids[i]) for i in cont])
            for i in cont:
                p = res[(i, mids[i])]
                last[i] = (mids[i], p)
                if p < target:
                    lo[i] = mids[i]
                else:
                    hi[i] = mids[i]
            print("step", step + 1, {SPECIALS[i][0]: (round(mids[i], 1), round(res[(i, mids[i])])) for i in cont}, flush=True)
        best.update(last)
    for i, s in enumerate(SPECIALS):
        v, p = best[i]
        lines.append(f"| {s[0]} | {s[3]} | {DEFAULTS[s[3]]} | {now[(i, DEFAULTS[s[3]])]:+.0f} | "
                     f"{v if isinstance(v, int) else round(v, 1)} | {p:+.0f} |")
    with open("level2_tuning.md", "w", encoding="utf-8") as f:
        f.write(chr(10).join(lines) + chr(10))
    print(chr(10).join(lines))


if __name__ == "__main__":
    main(float(sys.argv[1]) if len(sys.argv) > 1 else 80.0)
