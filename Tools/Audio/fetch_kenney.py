#!/usr/bin/env python3
"""Fetch Kenney CC0 audio packs."""
import os
import re
import urllib.request
import zipfile

RAW_DIR = "Tools/Audio/raw"
HEADERS = {"User-Agent": "Mozilla/5.0"}

KENNEY_SLUGS = [
    ("kenney_impact", "impact-sounds"),
    ("kenney_rpg", "rpg-audio"),
    ("kenney_interface", "interface-sounds"),
    ("kenney_ui", "ui-audio"),
]

for name, slug in KENNEY_SLUGS:
    url = f"https://kenney.nl/assets/{slug}"
    try:
        html = urllib.request.urlopen(urllib.request.Request(url, headers=HEADERS), timeout=20).read().decode("utf-8", "ignore")
        zips = re.findall(r'https://kenney\.nl/media/pages/assets/[^"\'\s<>]+\.zip', html)
        if not zips:
            zips = re.findall(r'https?://[^"\'\s<>]+kenney_[^"\'\s<>]+\.zip', html)
        if not zips:
            # Try known direct Kenney content URL
            cand = f"https://kenney.nl/content/3-assets/{slug}/kenney_{slug}.zip"
            zips = [cand]
        zurl = zips[0]
        dst = os.path.join(RAW_DIR, f"{name}.zip")
        if not (os.path.exists(dst) and os.path.getsize(dst) > 1000):
            req = urllib.request.Request(zurl, headers=HEADERS)
            with urllib.request.urlopen(req, timeout=60) as r:
                with open(dst, "wb") as f:
                    f.write(r.read())
        out_dir = os.path.join(RAW_DIR, name)
        os.makedirs(out_dir, exist_ok=True)
        with zipfile.ZipFile(dst, "r") as zf:
            zf.extractall(out_dir)
        print("OK_KENNEY:", name, zurl, os.path.getsize(dst))
    except Exception as e:
        print("ERR:", name, e)
