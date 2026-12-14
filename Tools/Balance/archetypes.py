"""Automated Reference Archetypes Gatekeeper ("Traffic Light") for Level 2.

Uses the player's real Level 2 starting checkpoint (l2_player_start.json: 39 ranks, 39 KE, 6 CS)
and checks each focused archetype against the 8-20 tries target corridor (with Mono-Slingers gated >=25).

Usage:
    python Tools/Balance/archetypes.py [--seeds 4] [--max 35]
"""
import argparse
import time
from dataclasses import dataclass
from multiprocessing import Pool
from campaign import play, LEVEL2, load_l2_player_start
from sim import TUNING
from specials import TOWER_UNLOCK


@dataclass(frozen=True)
class Archetype:
    code: str
    name: str
    tower: str          # None, "cave", "spear", "mammoth"
    plan: tuple         # Challenge Sigil specials (up to 6 CS, or 2 CS for Mammoth which costs 4 CS)
    min_tries: int      # lower bound (inclusive)
    max_tries: int      # upper bound (inclusive), or None for "must fail / >= min_tries"


LEVEL2_ARCHETYPES = [
    # Role-violation checks: trying to beat Level 2 with Level 1 Slingers only (no Victory Sigil tower)
    Archetype("B0-Sling", "Mono-Slingers (Stun+Rico+Shrap, 6 CS)", None,
              ("slingers_stun", "slingers_ricochet", "slingers_shrapnel"), 25, None),
    Archetype("B0-Crew", "Mono-Slingers (2 Extra Slinger, 4 CS)", None,
              ("slingers_crew", "slingers_crew"), 18, None),
    # Focused Cave builds (6 CS)
    Archetype("Cave-Chf", "Cave + Chief + Shields + Stun (6 CS)", "cave",
              ("cave_chief", "cave_shields", "slingers_stun"), 8, 20),
    Archetype("Cave-Trc", "Cave + Torches + Shields + Rico (6 CS)", "cave",
              ("cave_torches", "cave_shields", "slingers_ricochet"), 8, 20),
    # Focused Spear Throwers builds (6 CS)
    Archetype("Spear-BG", "Spear + BigGame + Poison + Rico (6 CS)", "spear",
              ("spear_big_game", "spear_poison", "slingers_ricochet"), 8, 20),
    Archetype("Spear-Prc", "Spear + Pierce + Stun (user build, 5 CS)", "spear",
              ("spear_pierce", "slingers_stun"), 8, 20),
    # Focused Mammoth builds (4 CS unlock + 2 CS special = 6 CS)
    Archetype("Mam-Arm", "Mammoth + Armour (6 CS)", "mammoth",
              ("mammoth_armor",), 8, 20),
    Archetype("Mam-Rage", "Mammoth + Rage (6 CS)", "mammoth",
              ("mammoth_rage",), 8, 20),
    Archetype("Mam-Ride", "Mammoth + Riders (6 CS)", "mammoth",
              ("mammoth_riders",), 8, 20),
    # Active Heavy Spear build (6 CS)
    Archetype("HvySpear", "Cave + Heavy Spear + Rico (6 CS)", "cave",
              ("spear_heavy", "slingers_ricochet"), 8, 20),
    # Zero-challenge casual checks (0 CS)
    Archetype("Cas-Cave", "Casual: Cave only (0 CS)", "cave", (), 12, 25),
    Archetype("Cas-Spear", "Casual: Spear Throwers only (0 CS)", "spear", (), 12, 25),
]


def _run_archetype(args):
    arch, base_r, base_ke, seed, max_runs = args
    r = dict(base_r)
    if arch.tower:
        r[TOWER_UNLOCK[arch.tower]] = 1
    crew_cap = 0
    spear_crew_cap = 0
    for nid in arch.plan:
        if nid == "slingers_crew":
            crew_cap += 1
        elif nid == "spear_crew":
            spear_crew_cap += 1
        else:
            r[nid] = r.get(nid, 0) + 1
    tries, _, _, log = play(
        LEVEL2, r, base_ke, seed, max_runs=max_runs, buy_seeds=1,
        crew_cap=crew_cap, spear_crew_cap=spear_crew_cap
    )
    best_kills = max((x[2] for x in log), default=0)
    return arch.code, seed, tries, best_kills


def _evaluate(arch, tries_list, max_runs):
    won = sorted(t for t in tries_list if t is not None)
    if arch.max_tries is None:
        effective = sorted(t if t is not None else max_runs + 1 for t in tries_list)
        median = effective[len(effective) // 2]
        ok = median >= arch.min_tries
        status = "GREEN" if ok else "RED (TOO EASY - ROLE GATE BROKEN)"
        return ok, median, status
    if len(won) * 2 <= len(tries_list):
        return False, None, f"RED (TOO HARD - >{max_runs})"
    median = won[len(won) // 2]
    if median < arch.min_tries:
        return False, median, "RED (TOO EASY)"
    if median > arch.max_tries:
        return False, median, "RED (TOO HARD)"
    return True, median, "GREEN"


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--seeds", type=int, default=4)
    ap.add_argument("--max", type=int, default=35)
    args = ap.parse_args()

    t0 = time.time()
    base_r, base_ke = load_l2_player_start()
    l2 = TUNING["level2"]
    tw = TUNING["towers"]
    print(f"Start: real Level 2 checkpoint ({sum(base_r.values())} ranks, {base_ke} KE, 6 CS)")
    print(f"Tuning: {l2['runners']} runners + {l2['brutes']} brutes (HP {l2['bruteHpMin']:.0f}-{l2['bruteHpMax']:.0f}, "
          f"Armor {l2['bruteArmor']:.0f}) | SpearInt {tw['spearBaseFireInterval']}s | Caveman {tw['cavemanBaseHp']:.0f}HP/{tw['cavemanBaseDamage']:.1f}dmg | "
          f"Mam {tw['mammothBaseHealth']:.0f}HP/{tw['mammothBaseDamage']:.1f}dmg")

    jobs = [
        (arch, base_r, base_ke, s, args.max)
        for arch in LEVEL2_ARCHETYPES
        for s in range(args.seeds)
    ]
    with Pool() as pool:
        results = pool.map(_run_archetype, jobs, chunksize=1)

    grouped = {}
    for code, seed, tries, best_kills in results:
        grouped.setdefault(code, []).append((tries, best_kills))

    print()
    print(f"{'Code':10s} {'Archetype':42s} {'Target':10s} {'Median':8s} {'Seeds':18s} {'Status'}")
    print("-" * 112)
    passed = 0
    for arch in LEVEL2_ARCHETYPES:
        entries = grouped[arch.code]
        tries_list = [e[0] for e in entries]
        ok, median, status = _evaluate(arch, tries_list, args.max)
        passed += int(ok)
        target = f">={arch.min_tries}/fail" if arch.max_tries is None else f"{arch.min_tries}-{arch.max_tries}"
        med_str = f">{args.max}" if (median is None or median > args.max) else str(median)
        seeds_str = ", ".join(str(t) if t is not None else "-" for t in tries_list)
        print(f"{arch.code:10s} {arch.name:42s} {target:10s} {med_str:8s} {seeds_str:18s} {status}")

    print("-" * 112)
    print(f"Result: {passed}/{len(LEVEL2_ARCHETYPES)} GREEN ({time.time() - t0:.1f}s)")


if __name__ == "__main__":
    main()
