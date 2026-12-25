#!/usr/bin/env python3
"""Search OpenGameArt strictly for CC0 whoosh/swish/whip/arrow/spear packs and download top matches."""
import os
import re
import urllib.request
import urllib.parse
import zipfile

RAW_DIR = "Tools/Audio/raw"
HEADERS = {"User-Agent": "Mozilla/5.0"}

def fetch(url):
    return urllib.request.urlopen(urllib.request.Request(url, headers=HEADERS), timeout=20).read().decode("utf-8", "ignore")

for q in ["whoosh", "swish", "whip", "arrow"]:
    url = f"https://opengameart.org/art-search-advanced?keys={urllib.parse.quote(q)}&field_art_type_tid%5B%5D=13&field_art_licenses_tid%5B%5D=4"
    try:
        html = fetch(url)
        hits = []
        for m in re.findall(r'href="(/content/[^"]+)"', html):
            if m not in hits:
                hits.append(m)
        print(f"CC0 '{q}':", hits[:5])
    except Exception as e:
        print(f"ERR '{q}':", e)
