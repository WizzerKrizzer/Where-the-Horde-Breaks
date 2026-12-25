#!/usr/bin/env python3
"""Print per-cue RMS spread, LUFS spread, and spectral consistency from a QC JSON."""
import json
import sys
from collections import defaultdict

d = json.load(open(sys.argv[1]))
groups = defaultdict(list)
for f in d["files"]:
    base = f["file"].rsplit("_", 1)[0]
    groups[base].append(f)

for k in sorted(groups):
    items = groups[k]
    rms = [x["active_rms_dbfs"] for x in items]
    lufs = [x["lufs_integrated"] for x in items if x["lufs_integrated"] is not None]
    sub = [x["spectral_ratios"]["sub_lt_80hz"] for x in items]
    mud = [x["spectral_ratios"]["mud_200_500hz"] for x in items]
    pain = [x["spectral_ratios"]["pain_2500_5000hz"] for x in items]
    durs = [x["duration_ms"] for x in items]
    lufs_str = f"LUFS_span={max(lufs)-min(lufs):.1f}" if len(lufs) >= 2 else ""
    print(f"{k:18s} n={len(items)} RMS_span={max(rms)-min(rms):.2f}dB dur={min(durs):.0f}-{max(durs):.0f}ms sub={min(sub):.2f}-{max(sub):.2f} mud={min(mud):.2f}-{max(mud):.2f} pain_max={max(pain):.2f} {lufs_str}")
