#!/usr/bin/env python3
"""Fetch additional strictly-CC0 packs from OpenGameArt for creatures, horns, drums, magic, and wind."""
import os
import re
import urllib.request
import urllib.parse
import zipfile

RAW_DIR = "Tools/Audio/raw"
os.makedirs(RAW_DIR, exist_ok=True)
HEADERS = {"User-Agent": "Mozilla/5.0 (Windows NT 10.0; Win64; x64)"}


def fetch_text(url: str) -> str:
    req = urllib.request.Request(url, headers=HEADERS)
    with urllib.request.urlopen(req, timeout=25) as r:
        return r.read().decode("utf-8", errors="ignore")


def download_file(url: str, dst: str):
    if os.path.exists(dst) and os.path.getsize(dst) > 1000:
        print("CACHED:", dst)
        return
    req = urllib.request.Request(url, headers=HEADERS)
    with urllib.request.urlopen(req, timeout=60) as r:
        with open(dst, "wb") as f:
            f.write(r.read())
    print("DOWNLOADED:", dst, os.path.getsize(dst))


def fetch_oga_page(name: str, url: str):
    try:
        html = fetch_text(url)
        is_cc0 = "creativecommons.org/publicdomain/zero/1.0" in html
        if not is_cc0:
            print("SKIP_NOT_CC0:", name, url)
            return
        # Extract author
        m_author = re.search(r'/users/([^"\'<>]+)', html)
        author = m_author.group(1) if m_author else "OpenGameArt contributor"
        links = sorted(set(re.findall(
            r'https://opengameart\.org/sites/default/files/[^"\']+\.(?:zip|wav|ogg|mp3|flac)', html
        )))
        print(f"OGA {name} (by {author}): VERIFIED_CC0, files={len(links)}")
        out_dir = os.path.join(RAW_DIR, name)
        os.makedirs(out_dir, exist_ok=True)
        for lnk in links:
            fname = urllib.parse.unquote(os.path.basename(lnk))
            dst = os.path.join(out_dir, fname)
            download_file(lnk, dst)
            if dst.lower().endswith(".zip"):
                try:
                    with zipfile.ZipFile(dst, "r") as zf:
                        zf.extractall(out_dir)
                except Exception as ze:
                    print("ZIP_ERR:", dst, ze)
    except Exception as e:
        print("ERR_OGA:", name, e)


def main():
    pages = [
        ("oga_creature1", "https://opengameart.org/content/80-cc0-creature-sfx"),
        ("oga_creature2", "https://opengameart.org/content/80-cc0-creture-sfx-2"),
        ("oga_monster2", "https://opengameart.org/content/monster-sound-effects-2"),
        ("oga_magic", "https://opengameart.org/content/50-cc0-sci-fi-sfx"),  # skip sci-fi, let's get magic/fantasy instead
    ]
    # Replace sci-fi with verified fantasy/tribal/wind/drum searches on OGA CC0 filter
    pages = [
        ("oga_creature1", "https://opengameart.org/content/80-cc0-creature-sfx"),
        ("oga_creature2", "https://opengameart.org/content/80-cc0-creture-sfx-2"),
        ("oga_monster2", "https://opengameart.org/content/monster-sound-effects-2"),
        ("oga_wind", "https://opengameart.org/content/wind1"),
        ("oga_tribal_drums", "https://opengameart.org/content/war-drum"),
        ("oga_magic_rpg", "https://opengameart.org/content/rpg-sound-pack"),
        ("oga_200_sfx", "https://opengameart.org/content/200-free-sfx"),
        ("oga_whistle_fall", "https://opengameart.org/content/falling-whistle"),
        ("oga_fanfare", "https://opengameart.org/content/victory-fanfare"),
    ]
    for name, url in pages:
        fetch_oga_page(name, url)

    # Also query OGA search strictly filtered to Art Type = Sound Effect (13) and License = CC0 (4)
    queries = ["war drum", "horn", "wind", "elephant", "mammoth", "magic chime", "victory", "grunt"]
    for q in queries:
        search_url = (
            "https://opengameart.org/art-search-advanced?keys="
            + urllib.parse.quote(q)
            + "&field_art_type_tid%5B%5D=13&field_art_licenses_tid%5B%5D=4"
        )
        try:
            html = fetch_text(search_url)
            hits = re.findall(r'href="(/content/[^"]+)"', html)
            seen = []
            for h in hits:
                if h not in seen:
                    seen.append(h)
            print(f"SEARCH_CC0 '{q}':", seen[:5])
        except Exception as e:
            print(f"SEARCH_ERR '{q}':", e)


if __name__ == "__main__":
    main()
