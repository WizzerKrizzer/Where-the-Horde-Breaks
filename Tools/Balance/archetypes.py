"""Automated 5 Reference Archetypes Gatekeeper ("Traffic Light") for Level 2 (and future levels).

Runs fixed control builds in parallel and checks each against its pass/fail attempt corridor
before any manual playtest or Unity bot run.

Usage:
    python Tools/Balance/archetypes.py [--seeds 4] [--max 35]
"""
import argparse
import time
from dataclasses import dataclass
from multiprocessing import Pool
from campaign import play, LEVEL1, LEVEL2
from sim import TUNING
from specials import TOWER_UNLOCK


@dataclass(frozen=True)
class Archetype:
    code: str
    name: str
    tower: str          # None, "cave", "spear", "mammoth"
    plan: tuple
    extra_ke: int       # carry-over KE on top of Level 1 clear
    min_tries: int      # lower bound (inclusive)
    max_tries: int      # upper bound (inclusive), or None for "must fail / >= min_tries"


LEVEL2_ARCHETYPES = [
    # Build 0: Role-Violation (user's exact exploit test: 6 Slingers + Stun + Ricochet + Shrapnel + 97 KE)
    Archetype("B0", "Mono-Slingers (Stun+Rico+Shrap, +97 KE)", None,
              ("slingers_stun", "slingers_ricochet", "slingers_shrapnel"), 97, 25, None),
    # Build 1: Casual / Zero-Challenge (1 new tower, 0 CS, +20 KE)
    Archetype("B1-Cave", "Casual: Cave (0 CS, +20 KE)", "cave", (), 20, 8, 18),
    Archetype("B1-Spear", "Casual: Spear Throwers (0 CS, +20 KE)", "spear", (), 20, 8, 18),
    # Build 2: Standard Player (1 new tower, 3 CS, +40 KE)
    Archetype("B2-Cave", "Standard: Cave + Rico + Shields (3 CS)", "cave",
              ("slingers_ricochet", "cave_shields"), 40, 5, 12),
    Archetype("B2-Spear", "Standard: Spear + BigGame + Rico (3 CS)", "spear",
              ("spear_big_game", "slingers_ricochet"), 40, 5, 12),
    Archetype("B2-Mam", "Standard: Mammoth (3 CS unlock)", "mammoth", (), 40, 5, 12),
    # Build 3: Synergy / Completionist (1 new tower, 6 CS, +80 KE)
    Archetype("B3-Cave", "Synergy: Cave + Rico + Chief + Shields", "cave",
              ("slingers_ricochet", "cave_chief", "cave_shields"), 80, 3, 7),
    Archetype("B3-Spear", "Synergy: Spear + BigGame + Rico + Poison", "spear",
              ("spear_big_game", "slingers_ricochet", "spear_poison"), 80, 3, 7),
    Archetype("B3-Mam", "Synergy: Mammoth + Rico + Armour", "mammoth",
              ("slingers_ricochet", "mammoth_armor"), 80, 3, 7),
    # Build 4: Sub-optimal build with new tower (must still be winnable, no >40 dead ends)
    Archetype("B4-Cave", "Sub-optimal: Cave + Stun + Torches", "cave",
              ("slingers_stun", "cave_torches"), 40, 8, 22),
    Archetype("B4-Spear", "Sub-optimal: Spear + Stun + Pierce", "spear",
              ("slingers_stun", "spear_pierce"), 40, 8, 22),
    Archetype("B4-Mam", "Sub-optimal: Mammoth + Rage + Armour", "mammoth",
              ("mammoth_rage", "mammoth_armor"), 40, 6, 20),
]


def _run_level1(seed):
    _, r, ke, _ = play(LEVEL1, {}, 0, seed, buy_seeds=1)
    return r, ke


def _run_archetype(args):
    arch, base_r, base_ke, seed, max_runs = args
    r = dict(base_r)
    if arch.tower:
        r[TOWER_UNLOCK[arch.tower]] = 1
    for nid in arch.plan:
        r[nid] = r.get(nid, 0) + 1
    ke = base_ke + arch.extra_ke
    tries, _, _, log = play(LEVEL2, r, ke, seed, max_runs=max_runs, buy_seeds=1)
    best_kills = max((x[2] for x in log), default=0)
    return arch.code, seed, tries, best_kills


def _evaluate(arch, tries_list, max_runs):
    won = sorted(t for t in tries_list if t is not None)
    if arch.max_tries is None:
        # Role-violation build: MUST fail or take >= min_tries on median.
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
    l2 = TUNING["level2"]
    tw = TUNING["towers"]
    print(f"BalanceTuning: Brute HP {l2['bruteHpMin']:.0f}-{l2['bruteHpMax']:.0f}, "
          f"Armor {l2['bruteArmor']}, SlowRes {l2['bruteSlowResistance']:.0%}, "
          f"RewardMass {l2['bruteRewardMass']}, StunImmunity {TUNING['stunImmunitySeconds']}s | "
          f"SpearBasePierce {tw['spearBasePierce']}, Rico {tw['ricochetBaseDamagePercent']}%+{tw['ricochetStepDamagePercent']}%")

    with Pool() as pool:
        starts = pool.map(_run_level1, range(args.seeds))
        jobs = [
            (arch, base_r, base_ke, s, args.max)
            for arch in LEVEL2_ARCHETYPES
            for s, (base_r, base_ke) in enumerate(starts)
        ]
        results = pool.map(_run_archetype, jobs, chunksize=1)

    grouped = {}
    for code, seed, tries, best_kills in results:
        grouped.setdefault(code, []).append((tries, best_kills))

    print()
    print(f"{'Code':10s} {'Archetype':44s} {'Target':10s} {'Median':8s} {'Seeds':18s} {'Status'}")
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
        print(f"{arch.code:10s} {arch.name:44s} {target:10s} {med_str:8s} {seeds_str:18s} {status}")

    print("-" * 112)
    print(f"Result: {passed}/{len(LEVEL2_ARCHETYPES)} GREEN ({time.time() - t0:.1f}s)")


if __name__ == "__main__":
    main()
