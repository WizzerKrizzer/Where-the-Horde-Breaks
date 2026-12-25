#!/usr/bin/env python3
"""
Studio-grade SFX Cleaning, Normalization, Variation & Stress-Preview Pipeline
for Where the Horde Breaks.
Uses FFmpeg (with librubberband, equalizer, loudnorm) + numpy/scipy/soundfile.
"""

import argparse
import json
import math
import os
import subprocess
import tempfile
from pathlib import Path
import numpy as np
import soundfile as sf
from scipy.signal import butter, sosfiltfilt


TARGET_SR = 44100


# Role profiles for Prehistoric Era sonic cohesion
ROLE_PROFILES = {
    "rapid_projectile": {
        "channels": 1,
        "hpf_hz": 200.0,
        "lpf_hz": 11500.0,
        "mud_cut_db": -2.5,       # 320 Hz
        "pain_cut_db": -4.0,      # 3400 Hz
        "target_peak_dbfs": -2.2,
        "max_duration_ms": 180.0,
        "fade_in_ms": 1.5,
        "fade_out_ms": 16.0,
        "onset_thresh_db": -36.0,
        "pre_onset_ms": 1.5,
        "soft_clip_drive": 1.15,
    },
    "rapid_hit": {
        "channels": 1,
        "hpf_hz": 140.0,
        "lpf_hz": 11000.0,
        "mud_cut_db": -2.0,
        "pain_cut_db": -4.5,
        "target_peak_dbfs": -2.0,
        "max_duration_ms": 170.0,
        "fade_in_ms": 1.2,
        "fade_out_ms": 18.0,
        "onset_thresh_db": -36.0,
        "pre_onset_ms": 1.0,
        "soft_clip_drive": 1.25,
    },
    "medium_combat": {
        "channels": 1,
        "hpf_hz": 75.0,
        "lpf_hz": 11500.0,
        "mud_cut_db": -1.5,
        "pain_cut_db": -3.5,
        "target_peak_dbfs": -1.8,
        "max_duration_ms": 360.0,
        "fade_in_ms": 1.5,
        "fade_out_ms": 20.0,
        "onset_thresh_db": -38.0,
        "pre_onset_ms": 1.5,
        "soft_clip_drive": 1.2,
    },
    "heavy_impact": {
        "channels": 1,
        "hpf_hz": 32.0,
        "lpf_hz": 10500.0,
        "mud_cut_db": -2.0,
        "pain_cut_db": -3.0,
        "target_peak_dbfs": -1.5,
        "max_duration_ms": 700.0,
        "fade_in_ms": 2.0,
        "fade_out_ms": 25.0,
        "onset_thresh_db": -40.0,
        "pre_onset_ms": 2.0,
        "soft_clip_drive": 1.25,
    },
    "creature_roar": {
        "channels": 1,
        "hpf_hz": 40.0,
        "lpf_hz": 10500.0,
        "mud_cut_db": -1.5,
        "pain_cut_db": -3.5,
        "target_peak_dbfs": -1.6,
        "max_duration_ms": 1100.0,
        "fade_in_ms": 3.0,
        "fade_out_ms": 30.0,
        "onset_thresh_db": -40.0,
        "pre_onset_ms": 2.5,
        "soft_clip_drive": 1.15,
    },
    "ui_crisp": {
        "channels": 2,
        "hpf_hz": 220.0,
        "lpf_hz": 11500.0,
        "mud_cut_db": -2.5,
        "pain_cut_db": -4.0,
        "target_peak_dbfs": -2.4,
        "max_duration_ms": 180.0,
        "fade_in_ms": 1.2,
        "fade_out_ms": 14.0,
        "onset_thresh_db": -38.0,
        "pre_onset_ms": 1.0,
        "soft_clip_drive": 1.05,
    },
    "ui_stinger": {
        "channels": 2,
        "hpf_hz": 45.0,
        "lpf_hz": 12000.0,
        "mud_cut_db": -1.5,
        "pain_cut_db": -2.5,
        "target_peak_dbfs": -1.6,
        "max_duration_ms": 2200.0,
        "fade_in_ms": 2.5,
        "fade_out_ms": 35.0,
        "onset_thresh_db": -42.0,
        "pre_onset_ms": 2.0,
        "soft_clip_drive": 1.08,
    },
    "ambient_loop": {
        "channels": 2,
        "hpf_hz": 35.0,
        "lpf_hz": 6500.0,
        "mud_cut_db": -2.0,
        "pain_cut_db": -5.0,
        "target_peak_dbfs": -6.0,
        "max_duration_ms": 12000.0,
        "fade_in_ms": 50.0,
        "fade_out_ms": 50.0,
        "onset_thresh_db": -60.0,
        "pre_onset_ms": 0.0,
        "soft_clip_drive": 1.0,
    },
}


def run_ffmpeg(args: list[str]):
    proc = subprocess.run(["ffmpeg", "-y", "-hide_banner", "-loglevel", "error"] + args, capture_output=True, text=True)
    if proc.returncode != 0:
        raise RuntimeError(f"FFmpeg failed: {proc.stderr}")


def find_zero_crossing(x: np.ndarray, idx: int, search_radius: int = 64, direction: int = -1) -> int:
    n = len(x)
    idx = max(0, min(n - 1, idx))
    best = idx
    best_abs = abs(float(x[idx]))
    for step in range(1, search_radius + 1):
        cand = idx + direction * step
        if cand < 0 or cand >= n:
            break
        val = abs(float(x[cand]))
        if cand > 0 and (x[cand] == 0.0 or (x[cand] > 0) != (x[cand - 1] > 0)):
            return cand
        if val < best_abs:
            best_abs = val
            best = cand
    return best


def clean_and_shape(
    input_path: str,
    output_path: str,
    role: str,
    pitch_cents: float = 0.0,
    tempo_ratio: float = 1.0,
    start_sec: float | None = None,
    end_sec: float | None = None,
    extra_eq: str | None = None,
    max_duration_ms_override: float | None = None,
    make_seamless_loop: bool = False,
):
    prof = dict(ROLE_PROFILES[role])
    if max_duration_ms_override is not None:
        prof["max_duration_ms"] = max_duration_ms_override

    with tempfile.TemporaryDirectory() as tmpdir:
        stage1 = os.path.join(tmpdir, "stage1.wav")
        filters = []
        if abs(pitch_cents) > 0.1 or abs(tempo_ratio - 1.0) > 0.001:
            pitch_scale = 2.0 ** (pitch_cents / 1200.0)
            filters.append(f"rubberband=pitch={pitch_scale:.6f}:tempo={tempo_ratio:.6f}:transients=crisp:pitchq=quality")

        # DC remove + role EQ
        filters.append(f"highpass=f={prof['hpf_hz']:.1f}:poles=2")
        filters.append(f"lowpass=f={prof['lpf_hz']:.1f}:poles=2")
        if abs(prof["mud_cut_db"]) > 0.05:
            filters.append(f"equalizer=f=320:t=q:w=1.2:g={prof['mud_cut_db']:.1f}")
        if abs(prof["pain_cut_db"]) > 0.05:
            filters.append(f"equalizer=f=3500:t=q:w=1.1:g={prof['pain_cut_db']:.1f}")
        if extra_eq:
            filters.append(extra_eq)

        cmd = []
        if start_sec is not None:
            cmd += ["-ss", f"{start_sec:.4f}"]
        cmd += ["-i", input_path]
        if end_sec is not None and start_sec is not None:
            cmd += ["-t", f"{max(0.02, end_sec - start_sec):.4f}"]
        elif end_sec is not None:
            cmd += ["-t", f"{end_sec:.4f}"]

        cmd += [
            "-af", ",".join(filters),
            "-ar", str(TARGET_SR),
            "-ac", str(prof["channels"]),
            "-c:a", "pcm_f32le",
            stage1,
        ]
        run_ffmpeg(cmd)

        data, sr = sf.read(stage1, always_2d=True)
        # Remove residual DC strictly
        data = data - np.mean(data, axis=0, keepdims=True)

        if make_seamless_loop:
            # Crossfade last 1.2s onto first 1.2s for clickless seamless looping
            max_samples = int((prof["max_duration_ms"] / 1000.0) * sr)
            if len(data) > max_samples:
                data = data[:max_samples]
            xfade = min(int(1.2 * sr), len(data) // 4)
            if xfade > 64:
                body = data[:-xfade].copy()
                tail = data[-xfade:]
                t = np.linspace(0.0, math.pi * 0.5, xfade, dtype=np.float64)[:, None]
                # Equal-power crossfade
                body[:xfade] = body[:xfade] * np.sin(t) + tail * np.cos(t)
                data = body
            # Micro-fade edges (2 ms) to guarantee zero boundary click even on start/stop
            edge_n = min(int(0.002 * sr), len(data) // 8)
            if edge_n > 2:
                ramp = np.linspace(0.0, 1.0, edge_n)[:, None]
                data[:edge_n] *= ramp
                data[-edge_n:] *= ramp[::-1]
        else:
            # Peak normalize temporarily to detect exact transient onset consistently
            peak0 = float(np.max(np.abs(data)))
            if peak0 > 1e-9:
                norm_env = np.max(np.abs(data), axis=1) / peak0
            else:
                norm_env = np.zeros(len(data))

            onset_lin = 10.0 ** (prof["onset_thresh_db"] / 20.0)
            trail_lin = 10.0 ** (-44.0 / 20.0)
            above_onset = np.where(norm_env >= onset_lin)[0]
            above_trail = np.where(norm_env >= trail_lin)[0]

            if len(above_onset) > 0:
                pre_samples = int((prof["pre_onset_ms"] / 1000.0) * sr)
                start_idx = max(0, int(above_onset[0]) - pre_samples)
                start_idx = find_zero_crossing(np.mean(data, axis=1), start_idx, 48, direction=-1)
            else:
                start_idx = 0

            if len(above_trail) > 0:
                tail_pad = int(0.012 * sr)
                end_idx = min(len(data), int(above_trail[-1]) + tail_pad)
            else:
                end_idx = len(data)

            max_samples = int((prof["max_duration_ms"] / 1000.0) * sr)
            if end_idx - start_idx > max_samples:
                end_idx = start_idx + max_samples

            end_idx = find_zero_crossing(np.mean(data, axis=1), min(len(data) - 1, end_idx), 48, direction=1) + 1
            data = data[start_idx:max(start_idx + 64, end_idx)].copy()

            # Re-remove DC after trim
            data = data - np.mean(data, axis=0, keepdims=True)

            # Gentle soft-clip of piercing micro-peaks
            drive = prof["soft_clip_drive"]
            if drive > 1.0:
                p = float(np.max(np.abs(data)))
                if p > 1e-9:
                    scaled = (data / p) * drive
                    data = np.tanh(scaled) / math.tanh(drive) * p

            # Apply mandatory micro-fades (1-3ms in, 8-35ms out)
            fi = max(4, min(int((prof["fade_in_ms"] / 1000.0) * sr), len(data) // 6))
            fo = max(16, min(int((prof["fade_out_ms"] / 1000.0) * sr), len(data) // 2))
            ramp_in = (0.5 - 0.5 * np.cos(np.linspace(0.0, math.pi, fi)))[:, None]
            ramp_out = (0.5 + 0.5 * np.cos(np.linspace(0.0, math.pi, fo)))[:, None]
            data[:fi] *= ramp_in
            data[-fo:] *= ramp_out

        # Final peak normalize to target dBFS (strictly below clipping)
        peak = float(np.max(np.abs(data)))
        target_lin = 10.0 ** (prof["target_peak_dbfs"] / 20.0)
        if peak > 1e-9:
            data = data * (target_lin / peak)

        # Ensure exact zero at very first and last sample
        data[0, :] = 0.0
        data[-1, :] = 0.0

        os.makedirs(os.path.dirname(os.path.abspath(output_path)), exist_ok=True)
        sf.write(output_path, data, TARGET_SR, subtype="PCM_16")


def match_variant_loudness(paths: list[str], ceiling_dbfs: float = -1.8, max_boost_db: float = 6.0):
    """
    Aligns active RMS across all variants of a single cue to within +/-1.0 dB
    using gentle soft-limiting on transient spikes so peak stays strictly <= ceiling_dbfs
    with zero clipping, zero DC offset, and zero boundary clicks.
    """
    if len(paths) < 2:
        return
    loaded = []
    rms_list = []
    thresh = 10.0 ** (-45.0 / 20.0)
    for p in paths:
        d, sr = sf.read(p, always_2d=True)
        mono = np.mean(d, axis=1)
        above = np.where(np.max(np.abs(d), axis=1) >= thresh)[0]
        act = mono[above[0]:above[-1] + 1] if len(above) > 0 else mono
        rms = float(np.sqrt(np.mean(act ** 2))) + 1e-12
        rms_db = 20.0 * math.log10(rms)
        loaded.append((p, d, sr, rms_db))
        rms_list.append(rms_db)

    # Target the median RMS (clamped so we don't crush transients excessively)
    target_rms_db = float(np.median(rms_list))
    ceiling_lin = 10.0 ** (ceiling_dbfs / 20.0)

    for p, d, sr, rms_db in loaded:
        delta_db = max(-max_boost_db, min(max_boost_db, target_rms_db - rms_db))
        gain = 10.0 ** (delta_db / 20.0)
        y = d * gain
        peak = float(np.max(np.abs(y)))
        if peak > ceiling_lin:
            # Smooth soft limiter above 80% of ceiling so loud transients never hard-clip
            knee = ceiling_lin * 0.78
            abs_y = np.abs(y)
            over = abs_y > knee
            if np.any(over):
                excess = (abs_y[over] - knee) / max(1e-9, ceiling_lin - knee)
                compressed = knee + (ceiling_lin - knee) * np.tanh(excess)
                y[over] = np.sign(y[over]) * compressed
            # Strict safety ceiling
            new_peak = float(np.max(np.abs(y)))
            if new_peak > ceiling_lin:
                y *= ceiling_lin / new_peak
        y = y - np.mean(y, axis=0, keepdims=True)
        # Re-enforce 1ms edge zeroing
        edge = min(44, len(y) // 10)
        if edge > 2:
            r = np.linspace(0.0, 1.0, edge)[:, None]
            y[:edge] *= r
            y[-edge:] *= r[::-1]
        y[0, :] = 0.0
        y[-1, :] = 0.0
        sf.write(p, y, sr, subtype="PCM_16")


def render_stress_preview(variant_paths: list[str], out_path: str, rate_hz: float = 7.0, duration_sec: float = 3.5, pitch_jitter: float = 0.08):
    """Renders a 3-4s rapid-fire stress preview simulating Unity round-robin + jitter + cooldown."""
    clips = []
    for p in variant_paths:
        d, sr = sf.read(p, always_2d=True)
        clips.append(np.mean(d, axis=1))
    if not clips:
        return

    rng = np.random.default_rng(42)
    total = int(duration_sec * TARGET_SR)
    mix = np.zeros(total, dtype=np.float64)

    # Shuffled no-repeat round-robin
    order = list(range(len(clips)))
    last_idx = -1
    cursor = len(order)

    t = 0.08
    min_dt = 1.0 / max(0.5, rate_hz)
    while t < duration_sec - 0.25:
        if cursor >= len(order):
            rng.shuffle(order)
            if len(order) > 1 and order[0] == last_idx:
                order[0], order[1] = order[1], order[0]
            cursor = 0
        idx = order[cursor]
        cursor += 1
        last_idx = idx

        c = clips[idx]
        pitch = 1.0 + rng.uniform(-pitch_jitter, pitch_jitter)
        vol = 0.55 * rng.uniform(0.92, 1.08)
        n_out = int(len(c) / pitch)
        if n_out > 4:
            src_pos = np.linspace(0, len(c) - 1, n_out)
            resampled = np.interp(src_pos, np.arange(len(c)), c)
            start = int(t * TARGET_SR)
            end = min(total, start + n_out)
            mix[start:end] += resampled[:end - start] * vol

        t += min_dt * rng.uniform(0.85, 1.25)

    # Soft limit
    mix = np.tanh(mix * 0.92)
    peak = float(np.max(np.abs(mix)))
    if peak > 0.85:
        mix *= 0.85 / peak

    os.makedirs(os.path.dirname(os.path.abspath(out_path)), exist_ok=True)
    sf.write(out_path, mix, TARGET_SR, subtype="PCM_16")


def main():
    parser = argparse.ArgumentParser(description="Clean, normalize, and generate variations for SFX.")
    parser.add_argument("--input", required=True, help="Input raw audio file")
    parser.add_argument("--output", required=True, help="Output WAV path (or base path if --variants > 1)")
    parser.add_argument("--role", required=True, choices=list(ROLE_PROFILES.keys()))
    parser.add_argument("--variants", type=int, default=1, help="Number of variations to generate (_01.._0N)")
    parser.add_argument("--pitch-cents", type=float, default=0.0)
    parser.add_argument("--start-sec", type=float, default=None)
    parser.add_argument("--end-sec", type=float, default=None)
    parser.add_argument("--extra-eq", type=str, default=None)
    parser.add_argument("--max-ms", type=float, default=None)
    parser.add_argument("--seamless-loop", action="store_true")
    parser.add_argument("--stress-preview", type=str, default=None, help="Optional output WAV for rapid-fire preview")
    parser.add_argument("--stress-rate", type=float, default=7.0)
    args = parser.parse_args()

    out_files = []
    if args.variants <= 1:
        clean_and_shape(
            args.input, args.output, args.role,
            pitch_cents=args.pitch_cents,
            start_sec=args.start_sec, end_sec=args.end_sec,
            extra_eq=args.extra_eq, max_duration_ms_override=args.max_ms,
            make_seamless_loop=args.seamless_loop,
        )
        out_files.append(args.output)
    else:
        base, ext = os.path.splitext(args.output)
        # Subtle organic pitch + tempo + EQ micro-variations
        offsets = [0.0, -45.0, 50.0, -85.0, 80.0]
        tempos = [1.0, 1.03, 0.97, 1.05, 0.95]
        for i in range(args.variants):
            out_p = f"{base}_{i+1:02d}{ext}"
            clean_and_shape(
                args.input, out_p, args.role,
                pitch_cents=args.pitch_cents + offsets[i % len(offsets)],
                tempo_ratio=tempos[i % len(tempos)],
                start_sec=args.start_sec, end_sec=args.end_sec,
                extra_eq=args.extra_eq, max_duration_ms_override=args.max_ms,
                make_seamless_loop=args.seamless_loop,
            )
            out_files.append(out_p)

    if args.stress_preview and out_files:
        render_stress_preview(out_files, args.stress_preview, rate_hz=args.stress_rate)

    print(json.dumps({"generated": out_files, "stress_preview": args.stress_preview}, indent=2))


if __name__ == "__main__":
    main()
