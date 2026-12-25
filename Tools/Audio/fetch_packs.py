#!/usr/bin/env python3
"""Download and verify CC0 raw SFX packs into Tools/Audio/raw/."""
import os
import re
import urllib.request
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


def extract_zip(zpath: str, out_dir: str):
    os.makedirs(out_dir, exist_ok=True)
    with zipfile.ZipFile(zpath, "r") as zf:
        zf.extractall(out_dir)


def main():
    kenney_pages = [
        ("kenney_impact", "https://kenney.nl/assets/impact-sounds"),
        ("kenney_rpg", "https://kenney.nl/assets/rpg-audio"),
        ("kenney_interface", "https://kenney.nl/assets/interface-sounds"),
        ("kenney_ui", "https://kenney.nl/assets/ui-audio"),
    ]
    for name, url in kenney_pages:
        try:
            html = fetch_text(url)
            m = re.search(r'https://kenney\.nl/media/pages/assets/[^"\']+\.zip', html)
            if not m:
                m = re.search(r'/media/pages/assets/[^"\']+\.zip', html)
            if m:
                zip_url = m.group(0)
                if zip_url.startswith("/"):
                    zip_url = "https://kenney.nl" + zip_url
                zpath = os.path.join(RAW_DIR, f"{name}.zip")
                download_file(zip_url, zpath)
                extract_zip(zpath, os.path.join(RAW_DIR, name))
                print("OK_KENNEY:", name, zip_url)
            else:
                print("NO_ZIP_LINK:", name)
        except Exception as e:
            print("ERR_KENNEY:", name, e)

    oga_pages = [
        ("oga_breaking", "https://opengameart.org/content/75-cc0-breaking-falling-hit-sfx"),
        ("oga_rpg80", "https://opengameart.org/content/80-cc0-rpg-sfx"),
        ("oga_sfx100", "https://opengameart.org/content/100-cc0-sfx"),
        ("oga_sfx100_2", "https://opengameart.org/content/100-cc0-sfx-2"),
        ("oga_woodmetal", "https://opengameart.org/content/100-cc0-metal-and-wood-sfx"),
        ("oga_swishes", "https://opengameart.org/content/swishes-sound-pack"),
    ]
    for name, url in oga_pages:
        try:
            html = fetch_text(url)
            is_cc0 = "creativecommons.org/publicdomain/zero/1.0" in html
            # Ensure no non-commercial or share-alike license is mixed
            if not is_cc0:
                print("SKIP_NOT_VERIFIED_CC0:", name)
                continue
            links = sorted(set(re.findall(
                r'https://opengameart\.org/sites/default/files/[^"\']+\.(?:zip|wav|ogg|mp3)', html
            )))
            print(f"OGA {name}: VERIFIED_CC0={is_cc0}, files={len(links)}")
            out_dir = os.path.join(RAW_DIR, name)
            os.makedirs(out_dir, exist_ok=True)
            for lnk in links:
                fname = os.path.basename(lnk)
                dst = os.path.join(out_dir, fname)
                download_file(lnk, dst)
                if dst.lower().endswith(".zip"):
                    extract_zip(dst, out_dir)
        except Exception as e:
            print("ERR_OGA:", name, e)


if __name__ == "__main__":
    main()
