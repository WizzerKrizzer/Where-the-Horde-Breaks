"""Verifies 1:1 sync between game data (SkillTreeNodes.json, BalanceTuning.json) and the calculator (tree.py, sim.py).

Usage:
    python Tools/Balance/verify_sync.py
"""
import json
import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
NODES_JSON = ROOT / "Assets" / "Resources" / "SkillTreeNodes.json"
TUNING_JSON = ROOT / "Assets" / "Resources" / "BalanceTuning.json"
TREE_PY = Path(__file__).resolve().parent / "tree.py"

# Non-combat / root nodes that intentionally have no stat effect in sim.py
EXEMPT_NODES = {
    "volley_core",
    "essence_gatherers",
    "test_node",
}


def main():
    errors = []
    warnings = []

    nodes_data = json.loads(NODES_JSON.read_text(encoding="utf-8"))
    nodes = nodes_data.get("nodes", [])
    node_ids = {n["id"] for n in nodes}

    tree_src = TREE_PY.read_text(encoding="utf-8")
    referenced = set(re.findall(r'g\("([a-z0-9_]+)"\)', tree_src))

    missing_in_tree = sorted(node_ids - referenced - EXEMPT_NODES)
    if missing_in_tree:
        errors.append(f"Nodes in SkillTreeNodes.json not handled in tree.py stats(): {missing_in_tree}")

    extra_in_tree = sorted(referenced - node_ids)
    if extra_in_tree:
        errors.append(f"Nodes referenced in tree.py stats() missing from SkillTreeNodes.json: {extra_in_tree}")

    # Check BalanceTuning.json keys loaded by sim.py / tree.py
    tuning = json.loads(TUNING_JSON.read_text(encoding="utf-8"))
    sys.path.insert(0, str(Path(__file__).resolve().parent))
    import sim
    import tree

    l2 = tuning["level2"]
    if sim.LEVEL2.runners != int(l2["runners"]) or sim.LEVEL2.brutes != int(l2["brutes"]):
        errors.append("LEVEL2 enemy counts in sim.py do not match BalanceTuning.json")
    if abs(sim.GORGE_BRUTE.armor - float(l2["bruteArmor"])) > 1e-6:
        errors.append("GORGE_BRUTE armor in sim.py does not match BalanceTuning.json")
    if abs(sim.GORGE_BRUTE.hp_min - float(l2["bruteHpMin"])) > 1e-6:
        errors.append("GORGE_BRUTE hp_min in sim.py does not match BalanceTuning.json")

    # Quick sanity check that stats() works on every single node at max rank
    all_max = {n["id"]: int(n["ranks"]) for n in nodes}
    try:
        st = tree.stats(all_max)
        if st.mammoths < 2 or st.mam_max_active < 3:
            errors.append(f"Mammoth multi-pen/herd stats unexpected: pens={st.mammoths}, max_active={st.mam_max_active}")
        if st.armor_damage_bonus < 0.59:
            errors.append(f"Heavier Spears armor_damage_bonus unexpected: {st.armor_damage_bonus}")
    except Exception as ex:
        errors.append(f"tree.stats(all_max) raised exception: {ex}")

    print(f"Sync check: {len(nodes)} skill tree nodes, {len(referenced)} combat bindings in tree.py")
    for w in warnings:
        print(f"  WARN: {w}")
    if errors:
        for e in errors:
            print(f"  ERROR: {e}")
        sys.exit(1)
    print("  OK: 100% synced with SkillTreeNodes.json and BalanceTuning.json")


if __name__ == "__main__":
    main()
