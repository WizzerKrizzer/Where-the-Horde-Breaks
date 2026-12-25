#!/usr/bin/env python3
"""Scan Tools/Audio/raw/ and print a compact catalog of candidate files matching keywords."""
import os
import sys
from pathlib import Path
import numpy as np
import soundfile as sf

RAW_DIR = Path("Tools/Audio/raw")
keywords = sys.argv[1:] if len(sys.argv) > 1 else [
    "rock", "stone", "hit", "wood", "break", "fall", "air", "slam", "blade", "explosion", "thunder", "swish", "whip", "hammer"
]

matches = []
for p in sorted(RAW_DIR.rglob("*")):
    if p.suffix.lower() not in (".wav", ".ogg", ".mp3", ".flac"):
        continue
    name = p.name.lower()
    if "prev" in name:
        continue
    if any(k in name for k in keywords):
        try:
            info = sf.info(str(p))
            matches.append((str(p.relative_to(RAW_DIR)), round(info.duration * 1000), info.samplerate, info.channels))
        except Exception:
            pass

for rel, dur, sr, ch in matches[:140]:
    print(f"{rel:55s} {dur:5d}ms  {sr}Hz {ch}ch")
print(f"TOTAL_MATCHES: {len(matches)}")
