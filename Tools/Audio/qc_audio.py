#!/usr/bin/env python3
"""
Deterministic Audio QC Analyzer for Where the Horde Breaks.
Analyzes a single WAV file or a directory of WAV files and outputs a JSON report.
Uses only numpy, scipy, soundfile, and ffmpeg (ebur128).
"""

import argparse
import json
import math
import os
import re
import subprocess
import sys
from pathlib import Path
import numpy as np
import soundfile as sf


def db(val: float, floor: float = -120.0) -> float:
    if val <= 1e-12:
        return floor
    return float(20.0 * math.log10(val))


def run_ebur128(wav_path: str) -> float | None:
    try:
        proc = subprocess.run(
            [
                "ffmpeg", "-hide_banner", "-nostats", "-i", wav_path,
                "-af", "ebur128=framelog=quiet", "-f", "null", "-"
            ],
            capture_output=True,
            text=True,
            timeout=15,
        )
        m = re.search(r"I:\s*(-?\d+(?:\.\d+)?)\s*LUFS", proc.stderr)
        if m:
            return float(m.group(1))
    except Exception:
        pass
    return None


def analyze_wav(path: str, is_frequent: bool = False, is_ambient: bool = False) -> dict:
    data, sr = sf.read(path, always_2d=True)
    n_samples, n_channels = data.shape
    duration_ms = (n_samples / sr) * 1000.0 if sr > 0 else 0.0

    # Mono mix for spectral / envelope metrics
    mono = np.mean(data, axis=1)
    abs_all = np.abs(data)
    max_abs = float(np.max(abs_all)) if n_samples > 0 else 0.0
    peak_dbfs = db(max_abs)

    # Clipping detection: max_abs >= 0.999 or >= 3 consecutive full-scale samples in any channel
    consec_clip = False
    for ch in range(n_channels):
        full = np.abs(data[:, ch]) >= 0.999
        if np.any(full):
            # Check runs of >= 3
            padded = np.concatenate(([False], full, [False]))
            diffs = np.diff(padded.astype(int))
            starts = np.where(diffs == 1)[0]
            ends = np.where(diffs == -1)[0]
            if np.any((ends - starts) >= 3):
                consec_clip = True
                break
    clipping = bool(max_abs >= 0.999 or consec_clip)

    # DC offset
    dc_offset = float(np.max(np.abs(np.mean(data, axis=0)))) if n_samples > 0 else 0.0
    dc_flag = bool(dc_offset > 0.002)

    # Leading & trailing silence above -45 dBFS
    thresh = 10.0 ** (-45.0 / 20.0)
    env = np.max(abs_all, axis=1)
    above = np.where(env >= thresh)[0]
    if len(above) > 0:
        leading_silence_ms = (int(above[0]) / sr) * 1000.0
        trailing_silence_ms = ((n_samples - 1 - int(above[-1])) / sr) * 1000.0
        active_slice = mono[above[0]:above[-1] + 1]
    else:
        leading_silence_ms = duration_ms
        trailing_silence_ms = duration_ms
        active_slice = mono

    # Boundary click risk
    start_val = float(np.max(np.abs(data[0]))) if n_samples > 0 else 0.0
    end_val = float(np.max(np.abs(data[-1]))) if n_samples > 0 else 0.0
    edge_jump_start = float(np.max(np.abs(data[1] - data[0]))) if n_samples > 1 else 0.0
    edge_jump_end = float(np.max(np.abs(data[-1] - data[-2]))) if n_samples > 1 else 0.0
    boundary_click_risk = bool(
        start_val > 0.01 or end_val > 0.01 or edge_jump_start > 0.05 or edge_jump_end > 0.05
    )

    # Active RMS, Peak, Crest Factor
    active_rms = float(np.sqrt(np.mean(active_slice ** 2))) if len(active_slice) > 0 else 0.0
    active_rms_dbfs = db(active_rms)
    crest_factor_db = peak_dbfs - active_rms_dbfs if active_rms > 1e-12 else 0.0

    # Integrated LUFS for clips >= 400 ms
    lufs = run_ebur128(path) if duration_ms >= 400.0 else None

    # Spectral band energy ratios
    if len(active_slice) >= 64:
        window = np.hanning(len(active_slice))
        spec = np.abs(np.fft.rfft(active_slice * window)) ** 2
        freqs = np.fft.rfftfreq(len(active_slice), d=1.0 / sr)
        total_energy = float(np.sum(spec)) + 1e-18

        def band_ratio(lo: float, hi: float) -> float:
            mask = (freqs >= lo) & (freqs < hi)
            return float(np.sum(spec[mask]) / total_energy)

        sub_80 = band_ratio(0.0, 80.0)
        mud_200_500 = band_ratio(200.0, 500.0)
        pain_2500_5000 = band_ratio(2500.0, 5000.0)
        hiss_12k_plus = band_ratio(12000.0, sr * 0.5 + 1.0)
    else:
        sub_80 = mud_200_500 = pain_2500_5000 = hiss_12k_plus = 0.0

    flags = []
    if clipping:
        flags.append("CLIPPING")
    if dc_flag:
        flags.append("DC_OFFSET")
    if boundary_click_risk:
        flags.append("BOUNDARY_CLICK_RISK")
    if not is_ambient and leading_silence_ms > 20.0:
        flags.append("HARD_CAP_LEADING_SILENCE_GT_20MS")
    elif not is_ambient and leading_silence_ms > 10.0:
        flags.append("LEADING_SILENCE_GT_10MS")
    if is_frequent and pain_2500_5000 > 0.35:
        flags.append("EAR_FATIGUE_PAIN_BAND")
    if hiss_12k_plus > 0.25:
        flags.append("HIGH_FREQ_HISS")

    return {
        "file": os.path.basename(path),
        "path": os.path.abspath(path),
        "sample_rate": int(sr),
        "channels": int(n_channels),
        "duration_ms": round(duration_ms, 2),
        "peak_dbfs": round(peak_dbfs, 2),
        "active_rms_dbfs": round(active_rms_dbfs, 2),
        "crest_factor_db": round(crest_factor_db, 2),
        "lufs_integrated": round(lufs, 2) if lufs is not None else None,
        "clipping": clipping,
        "dc_offset": round(dc_offset, 6),
        "dc_flag": dc_flag,
        "leading_silence_ms": round(leading_silence_ms, 2),
        "trailing_silence_ms": round(trailing_silence_ms, 2),
        "start_abs": round(start_val, 5),
        "end_abs": round(end_val, 5),
        "boundary_click_risk": boundary_click_risk,
        "spectral_ratios": {
            "sub_lt_80hz": round(sub_80, 4),
            "mud_200_500hz": round(mud_200_500, 4),
            "pain_2500_5000hz": round(pain_2500_5000, 4),
            "hiss_gt_12khz": round(hiss_12k_plus, 4),
        },
        "flags": flags,
        "pass": len(flags) == 0,
    }


def main():
    parser = argparse.ArgumentParser(description="Analyze WAV audio quality metrics.")
    parser.add_argument("targets", nargs="+", help="WAV file(s) or directory(ies) to analyze")
    parser.add_argument("--frequent-keys", nargs="*", default=[], help="Key prefixes considered frequent (strict 2.5-5kHz check)")
    parser.add_argument("--out", help="Optional output JSON path")
    args = parser.parse_args()

    import glob
    wav_files = []
    for t in args.targets:
        matches = glob.glob(t)
        if matches:
            for m in sorted(matches):
                mp = Path(m)
                if mp.is_file():
                    wav_files.append(str(mp))
            continue
        p = Path(t)
        if p.is_dir():
            wav_files.extend(sorted(str(f) for f in p.rglob("*.wav")))
        elif p.is_file():
            wav_files.append(str(p))

    results = []
    for wf in wav_files:
        name = os.path.basename(wf).lower()
        is_amb = name.startswith("ambient_")
        is_freq = any(name.startswith(k.lower()) for k in args.frequent_keys)
        results.append(analyze_wav(wf, is_frequent=is_freq, is_ambient=is_amb))

    summary = {
        "total_files": len(results),
        "passed": sum(1 for r in results if r["pass"]),
        "failed": sum(1 for r in results if not r["pass"]),
        "files": results,
    }

    text = json.dumps(summary, indent=2)
    if args.out:
        os.makedirs(os.path.dirname(os.path.abspath(args.out)), exist_ok=True)
        with open(args.out, "w", encoding="utf-8") as f:
            f.write(text)
    print(text)


if __name__ == "__main__":
    main()
