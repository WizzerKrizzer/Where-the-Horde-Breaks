"""Compares the balance calculator against the player's real Unity playtest logs and current profile.

Reads:
  %USERPROFILE%/AppData/LocalLow/Codex Prototype/Tower Defense Roguelite/playtest_log.json
  %USERPROFILE%/AppData/LocalLow/Codex Prototype/Tower Defense Roguelite/profile.json

Usage:
    python Tools/Balance/check_playtests.py [--seeds 4] [--sync-start]
"""
import argparse
import collections
import json
import os
import sys
from multiprocessing import Pool
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import campaign
import sim
import tree

SAVE_DIR = Path(os.path.expandvars(r"%USERPROFILE%\AppData\LocalLow\Codex Prototype\Tower Defense Roguelite"))
PLAYTEST_LOG = SAVE_DIR / "playtest_log.json"
PROFILE_JSON = SAVE_DIR / "profile.json"
START_JSON = Path(__file__).resolve().parent / "l2_player_start.json"

TOWER_UNLOCKS = ("cave_unlock", "spear_unlock", "mammoth_unlock")


def _extract_sigil_plan(start_ranks, final_ranks):
    """Extracts the Victory Sigil tower and Challenge Sigil specials chosen after Level 1."""
    tower = None
    for u in TOWER_UNLOCKS:
        if final_ranks.get(u, 0) > start_ranks.get(u, 0):
            tower = u
            break
    specials = []
    crew_cap = 0
    spear_crew_cap = 0
    for nid, node in tree.NODES.items():
        if node.currency != "CS":
            continue
        diff = final_ranks.get(nid, 0) - start_ranks.get(nid, 0)
        if diff <= 0:
            continue
        if nid == "slingers_crew":
            crew_cap += diff
        elif nid == "spear_crew":
            spear_crew_cap += diff
        else:
            specials.extend([nid] * diff)
    return tower, specials, crew_cap, spear_crew_cap


def _run_campaign_seed(args):
    r0, ke0, seed, max_runs, crew_cap, spear_crew_cap = args
    tries, r_end, ke_end, log = campaign.play(
        sim.LEVEL2, dict(r0), ke0, seed, max_runs=max_runs, buy_seeds=1,
        crew_cap=crew_cap, spear_crew_cap=spear_crew_cap
    )
    return tries, log[-1] if log else None


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--seeds", type=int, default=4)
    ap.add_argument("--max", type=int, default=35)
    ap.add_argument("--sync-start", action="store_true", help="Update l2_player_start.json from playtest_log.json")
    args = ap.parse_args()

    if not PLAYTEST_LOG.exists() or not PROFILE_JSON.exists():
        print(f"Playtest log or profile not found in {SAVE_DIR}")
        sys.exit(1)

    log_data = json.loads(PLAYTEST_LOG.read_text(encoding="utf-8"))
    prof_data = json.loads(PROFILE_JSON.read_text(encoding="utf-8"))

    # 1. Inspect Level 2 checkpoint
    l2_cp = next((c for c in log_data.get("checkpoints", []) if c.get("key") == "level_02"), None)
    if l2_cp and l2_cp.get("profileJson"):
        cp_prof = json.loads(l2_cp["profileJson"])
        cp_ranks = dict(collections.Counter(cp_prof.get("purchasedUpgradeIds", [])))
        cp_ke = 0
        for cur in cp_prof.get("currencies", []):
            if cur.get("currency") == 0:
                cp_ke = int(cur.get("amount", 0))
        if args.sync_start:
            START_JSON.write_text(json.dumps({
                "source": "Player real Level 2 entry checkpoint (synced from playtest_log.json)",
                "kill_essence": cp_ke,
                "challenge_sigils": 6,
                "victory_sigils": 1,
                "ranks": cp_ranks,
            }, indent=2) + "\n", encoding="utf-8")
            print(f"Synced l2_player_start.json: {sum(cp_ranks.values())} ranks, {cp_ke} KE")
    else:
        cp_ranks, cp_ke = campaign.load_l2_player_start()

    # 2. History of real Level 2 wins in playtest_log.json
    l2_wins = []
    for st in log_data.get("stages", []):
        if st.get("key") == "level_02" and st.get("firstWinAttempt", 0) > 0:
            l2_wins.append(int(st["firstWinAttempt"]))
    for arch in log_data.get("archived", []):
        for st in arch.get("stages", []):
            if st.get("key") == "level_02" and st.get("firstWinAttempt", 0) > 0:
                l2_wins.append(int(st["firstWinAttempt"]))

    print("=== Real Player Level 2 History (playtest_log.json) ===")
    if l2_wins:
        s_wins = sorted(l2_wins)
        med = s_wins[len(s_wins) // 2]
        print(f"  Recorded wins ({len(l2_wins)}): {l2_wins} | Min: {s_wins[0]}, Median: {med}, Max: {s_wins[-1]}")
    else:
        print("  No Level 2 wins recorded yet.")

    # 3. Current profile winning build check (single run + full campaign)
    cur_ranks = dict(collections.Counter(prof_data.get("purchasedUpgradeIds", [])))
    cur_l2 = next((st for st in log_data.get("stages", []) if st.get("key") == "level_02"), None)
    actual_tries = int(cur_l2.get("firstWinAttempt", 0)) if cur_l2 else 0

    tower, specials, crew_cap, spear_crew_cap = _extract_sigil_plan(cp_ranks, cur_ranks)
    print("\n=== Current Profile Level 2 Build ===")
    print(f"  Tower: {tower or 'none'} | Specials: {specials or 'none'} | Crew caps: sling={crew_cap}, spear={spear_crew_cap}")
    if actual_tries > 0:
        print(f"  Actual player first win: {actual_tries} tries")

    print("\n  [Single-run verification of exact final profile]")
    st_final = tree.stats(cur_ranks)
    single_wins = 0
    for s in range(args.seeds):
        won, mass, kills, sec = sim.run(sim.LEVEL2, st_final, campaign.MODEL, s)
        single_wins += int(won)
        dealt = {k: round(v) for k, v in sim.LAST.get("dealt", {}).items()}
        print(f"    seed {s}: {'WIN' if won else 'LOSS'} | kills {kills}/{sim.LEVEL2.runners + sim.LEVEL2.brutes} "
              f"| brutes {sim.LAST.get('brute_kills', 0)}/{sim.LEVEL2.brutes} | {sec:.1f}s | dmg {dealt}")

    print("\n  [Campaign prediction from real Level 2 start]")
    r0 = dict(cp_ranks)
    if tower:
        r0[tower] = 1
    for sp in specials:
        r0[sp] = r0.get(sp, 0) + 1
    jobs = [(r0, cp_ke, s, args.max, crew_cap, spear_crew_cap) for s in range(args.seeds)]
    with Pool() as pool:
        res = pool.map(_run_campaign_seed, jobs)
    tries_list = [x[0] for x in res]
    won_tries = sorted(t for t in tries_list if t is not None)
    med_pred = won_tries[len(won_tries) // 2] if len(won_tries) * 2 > len(tries_list) else None
    print(f"    Seeds: {[t if t is not None else f'>{args.max}' for t in tries_list]} | Median: {med_pred or f'>{args.max}'}")
    if actual_tries > 0 and med_pred is not None:
        delta = med_pred - actual_tries
        ok = abs(delta) <= 2
        print(f"    Delta vs player: {delta:+d} tries -> {'CALIBRATED OK' if ok else 'NEEDS CALIBRATION'}")


if __name__ == "__main__":
    main()
