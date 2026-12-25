#!/usr/bin/env python3
"""Download strictly-CC0 packs for Batches B, C, D (war drums, war horn, grunts, healing, UI)."""
import os
import re
import urllib.request
import urllib.parse
import zipfile

RAW_DIR = "Tools/Audio/raw"
HEADERS = {"User-Agent": "Mozilla/5.0"}

PAGES = [
    ("oga_war_drums", "https://opengameart.org/content/horde-war-drums-loop"),
    ("oga_war_horn", "https://opengameart.org/content/their-coming-generic-horn-sound"),
    ("oga_heal", "https://opengameart.org/content/magic-words-healing-sound-effect"),
    ("oga_grunts", "https://opengameart.org/content/grunts-male-death-and-pain"),
    ("oga_ui_pack", "https://opengameart.org/content/ui-sound-effects-button-clicks-user-feedback-notifications"),
]

for name, url in PAGES:
    try:
        html = urllib.request.urlopen(urllib.request.Request(url, headers=HEADERS), timeout=20).read().decode("utf-8", "ignore")
        if "creativecommons.org/publicdomain/zero/1.0" not in html:
            print("SKIP_NOT_CC0:", name)
            continue
        m_author = re.search(r'/users/([^"\'<>]+)', html)
        author = m_author.group(1) if m_author else "OpenGameArt contributor"
        links = sorted(set(re.findall(
            r'https://opengameart\.org/sites/default/files/[^"\']+\.(?:zip|wav|ogg|mp3|flac)', html
        )))
        out_dir = os.path.join(RAW_DIR, name)
        os.makedirs(out_dir, exist_ok=True)
        print(f"OK_CC0 {name} (by {author}): {len(links)} files")
        for lnk in links:
            fname = urllib.parse.unquote(os.path.basename(lnk))
            dst = os.path.join(out_dir, fname)
            if not (os.path.exists(dst) and os.path.getsize(dst) > 500):
                try:
                    req = urllib.request.Request(lnk, headers=HEADERS)
                    with urllib.request.urlopen(req, timeout=45) as r:
                        with open(dst, "wb") as f:
                            f.write(r.read())
                except Exception as de:
                    print("  DL_ERR:", fname, de)
                    continue
            if dst.lower().endswith(".zip"):
                try:
                    with zipfile.ZipFile(dst, "r") as zf:
                        zf.extractall(out_dir)
                except Exception as ze:
                    print("  ZIP_ERR:", fname, ze)
            print("  GOT:", fname)
    except Exception as e:
        print("ERR:", name, e)
