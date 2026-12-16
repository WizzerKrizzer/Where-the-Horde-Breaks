"""How many tries each choice takes (2026-11-27): plays level 1 like the Smart bot, then level 2
with every choice of Victory Sigil tower and Challenge Sigil specials, and counts the runs to the
first win. Uses every CPU core.

python campaign.py            level 1, then the level 2 table
"""
import sys
from multiprocessing import Pool
from sim import Model, LEVEL1, LEVEL2, LEVEL3, run, LAST
from tree import NODES, TOWER_NODES, stats

def _load_model():
    import json, os
    path = os.path.join(os.path.dirname(os.path.abspath(__file__)), "model_fit.json")
    if os.path.exists(path):
        with open(path) as f:
            return Model(**json.load(f))
    return Model()


MODEL = _load_model()
TOWER_UNLOCKS = {"slingers_unlock", "spear_unlock", "cave_unlock", "mammoth_unlock"}


def node_ke_price(nid, rank):
    n = NODES[nid]
    return int(n.extra_price(rank)) if n.currency == "CS" else int(n.price(rank))


def can_buy(r, nid, allowed_unlocks, crew_cap=0, spear_crew_cap=0, level_name=None):
    n = NODES[nid]
    if nid == "slingers_crew":
        return r.get(nid, 0) < min(n.ranks, crew_cap) and bool(r.get("slingers_unlock"))
    if nid == "spear_crew":
        return r.get(nid, 0) < min(n.ranks, spear_crew_cap) and bool(r.get("spear_unlock"))
    if nid == "wall_health_more" and level_name == "Level 1":
        return False
    if n.currency != "KE" or r.get(nid, 0) >= n.ranks:
        return False
    if n.needs and not r.get(n.needs):
        return False
    if n.needs_max and r.get(n.needs, 0) < NODES[n.needs].ranks:
        return False
    # The other towers' nodes stay shut until their tower is unlocked.
    for unlock in ("spear_unlock", "cave_unlock", "mammoth_unlock"):
        if nid.startswith(unlock.split("_")[0] + "_") and nid != "spear_unlock" and not r.get(unlock):
            if not (nid.startswith("spear_") and nid in SPEAR_ACTIVE):
                return False
    return True


# The thrown spear's nodes share the "spear_" prefix with the Spear Throwers'; these belong to the spear.
SPEAR_ACTIVE = {"spear_auto", "spear_heavy", "spear_heavy_reach", "spear_heavy_power", "spear_heavy_targets",
                "spear_volley", "spear_volley_more", "spear_volley_chance", "spear_volley_chance_more", "spear_precise", "spear_precise_chance", "spear_precise_damage"}


_VALUE_CACHE = {}


def value(level, r, seeds):
    # The same ranks on the same seeds always play the same: remember them (2026-12-01, speed).
    from tree import KNOBS
    key = (level.name, tuple(sorted((k, v) for k, v in r.items() if v)), tuple(seeds), repr(sorted(KNOBS.items())))
    hit = _VALUE_CACHE.get(key)
    if hit is not None:
        return hit
    hit = _value(level, r, seeds)
    if len(_VALUE_CACHE) > 200000:
        _VALUE_CACHE.clear()
    _VALUE_CACHE[key] = hit
    return hit


def _value(level, r, seeds):
    total = level.runners + level.brutes + getattr(level, "shamans", 0)
    v = 0.0
    for s in seeds:
        won, mass, kills, sec = run(level, stats(r), MODEL, s, smooth=True)
        v += mass + (0.3 * total * 6 if won else 0)
    return v / len(seeds)


def load_l2_player_start():
    """Loads the real player's Level 2 entry checkpoint (after Level 1 + 3 challenges: 39 ranks, 39 KE, 6 CS)."""
    import json, os
    path = os.path.join(os.path.dirname(os.path.abspath(__file__)), "l2_player_start.json")
    with open(path, encoding="utf-8") as f:
        data = json.load(f)
    return dict(data["ranks"]), int(data["kill_essence"])


def buy(level, r, ke, seeds, runs_left=10, crew_cap=0, spear_crew_cap=0):
    """The Smart bot's way: its opening, then the best value per Kill Essence; it saves up for the
    best one when it cannot pay for it yet."""
    for nid, upto in (("slingers_unlock", 1), ("wall_unlock", 1), ("essence_gatherers", 3)):
        while r.get(nid, 0) < upto:
            price = node_ke_price(nid, r.get(nid, 0))
            if price > ke:
                return ke
            ke -= price
            r[nid] = r.get(nid, 0) + 1
    base = value(level, r, seeds)
    ranked = []
    for nid in NODES:
        if not can_buy(r, nid, None, crew_cap, spear_crew_cap, level.name) or nid in TOWER_UNLOCKS:
            continue
        price = node_ke_price(nid, r.get(nid, 0))
        if nid == "essence_gatherers":
            gain = 3 * 10 * 0.5 * min(5, runs_left)
        else:
            trial = dict(r)
            trial[nid] = trial.get(nid, 0) + 1
            gain = value(level, trial, seeds) - base
        ranked.append((gain / price, nid))
    ranked.sort(reverse=True)
    bought = False
    best_ratio = ranked[0][0] if ranked else 0.0
    est_run_ke = max(30, int((level.runners + level.brutes * 3 + getattr(level, "shamans", 0) * 5) * 0.08) + 3 * r.get("essence_gatherers", 0))
    max_upgrade_ke = max(
        (node_ke_price(nid, r.get(nid, 0)) for nid in NODES
         if can_buy(r, nid, None, crew_cap, spear_crew_cap, level.name) and nid not in TOWER_UNLOCKS),
        default=0,
    )
    for ratio, nid in ranked:
        if ratio <= 0:
            break
        price = node_ke_price(nid, r.get(nid, 0))
        if price <= ke:
            ke -= price
            r[nid] = r.get(nid, 0) + 1
            bought = True
            continue
        # Save up only if the better upgrade is reachable within ~1.5 runs and below the most expensive upgrade.
        if price <= ke + est_run_ke * 1.5 and ke < max_upgrade_ke:
            min_ratio = best_ratio * 0.78
            for r2, nid2 in ranked:
                if r2 < min_ratio or r2 <= 0:
                    break
                if not can_buy(r, nid2, None, crew_cap, spear_crew_cap, level.name):
                    continue
                p2 = node_ke_price(nid2, r.get(nid2, 0))
                if p2 <= ke:
                    ke -= p2
                    r[nid2] = r.get(nid2, 0) + 1
                    bought = True
            break
        if ke < max_upgrade_ke and ratio < best_ratio * 0.35:
            break
    if not bought and ranked and ranked[0][0] <= 0:
        # Near a win every trial run already kills almost all, so no upgrade shows a gain; a player
        # still spends: the cheapest one left (2026-12-01: it used to stop buying at ~1050 of 1063).
        for _ in range(len(NODES)):
            avail = [(node_ke_price(n, r.get(n, 0)), n) for n in NODES if can_buy(r, n, None, crew_cap, spear_crew_cap, level.name) and n not in TOWER_UNLOCKS]
            if not avail:
                break
            cheapest = min(avail)
            if cheapest[0] > ke:
                break
            ke -= cheapest[0]
            r[cheapest[1]] = r.get(cheapest[1], 0) + 1
    return ke


def play(level, r, ke, seed, max_runs=40, buy_seeds=2, crew_cap=0, spear_crew_cap=0):
    """Runs until the first win. Returns (tries or None, ranks, Kill Essence left, log).
    buy_seeds: trial runs the buyer weighs each upgrade on (1 is about twice as fast)."""
    log = []
    for attempt in range(1, max_runs + 1):
        ke = buy(level, r, ke, (seed * 100 + 1, seed * 100 + 2)[:buy_seeds], runs_left=max(1, max_runs - attempt), crew_cap=crew_cap, spear_crew_cap=spear_crew_cap)
        won, mass, kills, sec = run(level, stats(r), MODEL, seed * 1000 + attempt)
        log.append((attempt, won, kills, round(sec)))
        ke += int(mass // 10) + 3 * r.get("essence_gatherers", 0)
        if won:
            return attempt, r, ke, log
    return None, r, ke, log


# Level 2 choices: the Victory Sigil tower, and the 6 Challenge Sigils of level 1's challenges.
PLANS = {
    None: [
        ("6 Extra Slingers sigils (crew 5)", ["slingers_crew"] * 3),
        ("Stun + Heavy Spear (user's run)", ["slingers_stun", "spear_heavy"]),
        ("Stun + Shrapnel", ["slingers_stun", "slingers_shrapnel"]),
        ("Stun + Ricochet + 1 slinger", ["slingers_stun", "slingers_ricochet", "slingers_crew"]),
        ("Shrapnel + Auto Throw", ["slingers_shrapnel", "spear_auto"]),
        ("Heavy Spear + Auto Throw", ["spear_heavy", "spear_auto"]),
        ("Volley + Ricochet", ["spear_volley", "slingers_ricochet"]),
        ("Volley + Precise", ["spear_volley", "spear_precise"]),
        ("Precise + Stun + 1 slinger", ["spear_precise", "slingers_stun", "slingers_crew"]),
    ],
    "cave": [
        ("Chief + Shields + 1 slinger", ["cave_chief", "cave_shields", "slingers_crew"]),
        ("Torches + Shields", ["cave_torches", "cave_shields"]),
    ],
    "spear": [
        ("Pierce + Poison + 1 slinger", ["spear_pierce", "spear_poison", "slingers_crew"]),
        ("Big Game + Poison", ["spear_big_game", "spear_poison"]),
    ],
}


def level2_case(args):
    tower, plan_name, plan, start, ke, seed = args
    r = dict(start)
    if tower:
        r[{"cave": "cave_unlock", "spear": "spear_unlock"}[tower]] = 1
    for nid in plan:
        r[nid] = r.get(nid, 0) + 1
    tries, r, ke, log = play(LEVEL2, r, ke, seed)
    return tower, plan_name, seed, tries, log, r


def main():
    print("Level 1 (Smart buyer)...", flush=True)
    starts = []
    with Pool() as pool:
        res = pool.starmap(play, [(LEVEL1, {}, 0, s) for s in range(4)])
    for tries, r, ke, log in res:
        starts.append((r, ke))
    print("  tries:", [x[0] for x in res], " Kill Essence left:", [x[2] for x in res])
    # Level 2, every tower with the plans everyone can take plus its own.
    cases = []
    for tower in (None, "cave", "spear"):
        plans = PLANS[None] + (PLANS[tower] if tower else [])
        for plan_name, plan in plans:
            for k, (r, ke) in enumerate(starts[:3]):
                cases.append((tower, plan_name, plan, r, ke, 10 + k))
    print(f"Level 2: {len(cases)} campaigns...", flush=True)
    with Pool() as pool:
        out = pool.map(level2_case, cases)
    table = {}
    for tower, plan_name, seed, tries, log, r in out:
        table.setdefault((tower or "slingers only", plan_name), []).append(tries)
    print()
    print(f"{'Victory Sigil tower':16s} {'Challenge Sigils':36s} tries (3 campaigns)")
    for (tower, plan_name), tries in sorted(table.items(), key=lambda kv: (kv[0][0], sum(t or 99 for t in kv[1]))):
        shown = ", ".join(str(t) if t else ">40" for t in tries)
        ok = [t for t in tries if t]
        mean = sum(ok) / len(ok) if len(ok) == len(tries) else None
        flag = "!! too easy" if mean is not None and mean < 5 else ("!! too hard" if mean is None or mean > 25 else "")
        print(f"{tower:16s} {plan_name:36s} {shown:14s} {flag}")


GENERAL = {"slingers_stun": 3, "slingers_ricochet": 2, "slingers_shrapnel": 2, "spear_auto": 1,
           "spear_heavy": 4, "spear_volley": 4, "spear_precise": 2}
OWN = {None: {}, "cave": {"cave_shields": 2, "cave_chief": 3, "cave_torches": 3},
       "spear": {"spear_poison": 2, "spear_pierce": 3, "spear_big_game": 3},
       "mammoth": {"mammoth_rage": 2, "mammoth_riders": 2, "mammoth_armor": 2, "mammoth_slam": 3}}
SHORT = {"slingers_stun": "Stun", "slingers_ricochet": "Ricochet", "slingers_shrapnel": "Shrapnel",
         "spear_auto": "Auto Throw", "spear_heavy": "Heavy Spear", "spear_volley": "Volley",
         "spear_precise": "Precise", "cave_shields": "Shields", "cave_chief": "Chief", "cave_torches": "Torches",
         "spear_poison": "Poison", "spear_pierce": "Pierce", "spear_big_game": "Big Game",
         "mammoth_rage": "Rage", "mammoth_riders": "Riders", "mammoth_armor": "Armour", "mammoth_slam": "Slam"}


def all_plans(tower, sigils=6):
    """Every way to spend all the sigils (nothing left that one more special or slinger could take)."""
    from itertools import combinations
    from tree import NODES
    specials = {**GENERAL, **OWN[tower]}
    names = list(specials)
    crew_costs = NODES["slingers_crew"].costs
    spear_crew_costs = NODES["spear_crew"].costs if tower == "spear" else ()
    plans = []
    for n in range(0, 4):
        for chosen in combinations(names, n):
            cost = sum(specials[x] for x in chosen)
            for crew in range(0, len(crew_costs) + 1):
                crew_cost = sum(crew_costs[:crew])
                next_crew = crew_costs[crew] if crew < len(crew_costs) else 999
                for sc in range(0, len(spear_crew_costs) + 1):
                    total = cost + crew_cost + sum(spear_crew_costs[:sc])
                    left = sigils - total
                    next_sc = spear_crew_costs[sc] if sc < len(spear_crew_costs) else 999
                    if left < 0 or any(specials[x] <= left for x in names if x not in chosen) or next_crew <= left or next_sc <= left:
                        continue
                    parts = [SHORT[x] for x in chosen]
                    if crew:
                        parts.append(f"{crew} Extra Slinger")
                    if sc:
                        parts.append(f"{sc} Extra Spear")
                    label = " + ".join(parts)
                    plans.append((label, list(chosen) + ["slingers_crew"] * crew + ["spear_crew"] * sc))
    return plans


def full():
    print("Level 1 (Smart buyer)...", flush=True)
    with Pool() as pool:
        res = pool.starmap(play, [(LEVEL1, {}, 0, s) for s in range(3)])
    starts = [(r, ke) for tries, r, ke, log in res]
    print("  tries:", [x[0] for x in res], " Kill Essence left:", [x[2] for x in res])
    cases = []
    for tower in (None, "cave", "spear"):
        for plan_name, plan in all_plans(tower):
            for k, (r, ke) in enumerate(starts):
                cases.append((tower, plan_name, plan, r, ke, 10 + k))
    print(f"Level 2: {len(cases)} campaigns...", flush=True)
    with Pool() as pool:
        out = pool.map(level2_case, cases)
    table = {}
    for tower, plan_name, seed, tries, log, r in out:
        minutes = sum(x[3] for x in log) / 60
        table.setdefault((tower or "-", plan_name), []).append((tries, minutes))
    rows = []
    for (tower, plan_name), res in table.items():
        won = [t for t, m in res if t]
        mean = sum(won) / len(won) if len(won) == len(res) else 99
        rows.append((mean, sum(m for t, m in res) / len(res), tower, plan_name, res))
    rows.sort()
    lines = ["| # | Victory Sigil | Challenge Sigils (6) | Tries | Mean | Play time | |", "|---|---|---|---|---|---|---|"]
    for n, (mean, minutes, tower, plan_name, res) in enumerate(rows, 1):
        tries = ", ".join(str(t) if t else ">40" for t, m in res)
        flag = "🔴 too easy" if mean < 5 else ("🔴 too hard" if mean > 25 else "✅")
        tw = {"-": "none", "cave": "Cave", "spear": "Spear Throwers"}[tower]
        lines.append(f"| {n} | {tw} | {plan_name or '-'} | {tries} | {mean if mean < 99 else '>40'} | {minutes:.0f} min | {flag} |")
    text = chr(10).join(lines)
    with open("level2_table.md", "w", encoding="utf-8") as f:
        f.write(text + chr(10))
    print("written to level2_table.md")


if __name__ == "__main__":
    if len(sys.argv) > 1 and sys.argv[1] == "full":
        full()
    else:
        main()
