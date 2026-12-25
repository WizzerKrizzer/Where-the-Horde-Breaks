#!/usr/bin/env python3
"""Helper to maintain Assets/Resources/Audio/AUDIO_MANIFEST.json cleanly."""
import json
import os
from datetime import date

MANIFEST_PATH = "Assets/Resources/Audio/AUDIO_MANIFEST.json"


def load_manifest() -> dict:
    if os.path.exists(MANIFEST_PATH):
        with open(MANIFEST_PATH, "r", encoding="utf-8") as f:
            return json.load(f)
    return {
        "project": "Where the Horde Breaks",
        "era": "Prehistoric Era Vertical Slice (Levels 1-4 + Boss)",
        "license_policy": "Commercial-safe CC0 / Public Domain only",
        "entries": [],
    }


def upsert_entries(new_entries: list[dict]):
    manifest = load_manifest()
    by_path = {e["asset_path"]: e for e in manifest.get("entries", [])}
    today = date.today().isoformat()
    for e in new_entries:
        entry = {
            "asset_path": e["asset_path"].replace("\\", "/"),
            "cue_key": e["cue_key"],
            "source_name": e["source_name"],
            "source_url": e["source_url"],
            "author": e["author"],
            "license": e["license"],
            "date_acquired": e.get("date_acquired", today),
            "processing_notes": e["processing_notes"],
        }
        by_path[entry["asset_path"]] = entry
    manifest["entries"] = [by_path[k] for k in sorted(by_path.keys())]
    os.makedirs(os.path.dirname(MANIFEST_PATH), exist_ok=True)
    with open(MANIFEST_PATH, "w", encoding="utf-8") as f:
        json.dump(manifest, f, indent=2)
    return len(manifest["entries"])
