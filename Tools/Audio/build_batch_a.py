#!/usr/bin/env python3
"""
Build Batch A (Core Towers & Weapons) — Revision 2 (RMS-matched & spectrally cohesive).
All sources are verified CC0 from OpenGameArt.
Outputs 44.1 kHz 16-bit mono WAVs into Assets/Resources/Audio/,
renders rapid-fire stress previews into Tools/Audio/previews/batch_a/,
and updates Assets/Resources/Audio/AUDIO_MANIFEST.json with exact durations.
"""
import os
import subprocess
import tempfile
import soundfile as sf
from process_sfx import clean_and_shape, match_variant_loudness, render_stress_preview
from manifest_util import upsert_entries

OUT_DIR = "Assets/Resources/Audio"
PREVIEW_DIR = "Tools/Audio/previews/batch_a"
RAW = "Tools/Audio/raw"
os.makedirs(OUT_DIR, exist_ok=True)
os.makedirs(PREVIEW_DIR, exist_ok=True)

SOURCES_META = {
    "oga_breaking": {
        "source_name": "75 CC0 breaking / falling / hit sfx",
        "source_url": "https://opengameart.org/content/75-cc0-breaking-falling-hit-sfx",
        "author": "rubberduck",
        "license": "CC0 1.0 Universal (Public Domain)",
    },
    "oga_rpg80": {
        "source_name": "80 CC0 RPG SFX",
        "source_url": "https://opengameart.org/content/80-cc0-rpg-sfx",
        "author": "rubberduck",
        "license": "CC0 1.0 Universal (Public Domain)",
    },
    "oga_sfx100": {
        "source_name": "100 CC0 SFX",
        "source_url": "https://opengameart.org/content/100-cc0-sfx",
        "author": "rubberduck",
        "license": "CC0 1.0 Universal (Public Domain)",
    },
    "oga_sfx100_2": {
        "source_name": "100 CC0 SFX #2",
        "source_url": "https://opengameart.org/content/100-cc0-sfx-2",
        "author": "rubberduck",
        "license": "CC0 1.0 Universal (Public Domain)",
    },
    "oga_air_whoosh": {
        "source_name": "Air Whoosh (CC0)",
        "source_url": "https://opengameart.org/content/air-whoosh",
        "author": "pyranostudios",
        "license": "CC0 1.0 Universal (Public Domain)",
    },
}


def mix_layers(layers: list[tuple[str, float, str]], out_wav: str):
    cmd = ["ffmpeg", "-y", "-hide_banner", "-loglevel", "error"]
    fc_parts = []
    labels = []
    for idx, (path, gain, flt) in enumerate(layers):
        cmd += ["-i", path]
        chain = f"[{idx}:a]aformat=sample_rates=44100:channel_layouts=mono"
        if flt:
            chain += f",{flt}"
        chain += f",volume={gain:.3f}[a{idx}]"
        fc_parts.append(chain)
        labels.append(f"[a{idx}]")
    fc = ";".join(fc_parts) + f";{''.join(labels)}amix=inputs={len(layers)}:duration=longest:normalize=0[out]"
    cmd += ["-filter_complex", fc, "-map", "[out]", "-ar", "44100", "-ac", "1", "-c:a", "pcm_f32le", out_wav]
    proc = subprocess.run(cmd, capture_output=True, text=True)
    if proc.returncode != 0:
        raise RuntimeError(f"mix_layers failed: {proc.stderr}")


def dur_ms(path: str) -> int:
    info = sf.info(path)
    return int(round(info.duration * 1000.0))


def build_batch_a():
    manifest_entries = []
    with tempfile.TemporaryDirectory() as tmp:
        def record_group(paths: list[str], cue_key: str, pack_key: str, base_note: str):
            meta = SOURCES_META[pack_key]
            for p in paths:
                out_rel = os.path.basename(p)
                manifest_entries.append({
                    "asset_path": f"Assets/Resources/Audio/{out_rel}",
                    "cue_key": cue_key,
                    "source_name": meta["source_name"],
                    "source_url": meta["source_url"],
                    "author": meta["author"],
                    "license": meta["license"],
                    "processing_notes": f"{base_note} (actual {dur_ms(p)}ms, 44.1kHz mono PCM16, RMS-matched)",
                })

        # 1. sling_throw (4 variants: crisp taut sinew/leather whip snap)
        sling_throw_paths = []
        wood_snaps = [
            f"{RAW}/oga_breaking/bfh1_wood_hit_01.ogg",
            f"{RAW}/oga_breaking/bfh1_wood_hit_02.ogg",
            f"{RAW}/oga_breaking/bfh1_wood_hit_03.ogg",
            f"{RAW}/oga_rpg80/wood_02.ogg",
        ]
        for i, snap in enumerate(wood_snaps, 1):
            layered = os.path.join(tmp, f"sling_throw_{i}.wav")
            mix_layers([
                (f"{RAW}/oga_air_whoosh/whoosh2_0.wav", 0.72, f"atrim=0:0.15,rubberband=pitch={1.32 + i*0.025:.3f}:tempo=1.55"),
                (snap, 0.45, f"atrim=0:0.08,rubberband=pitch={1.24 + i*0.03:.3f},highpass=f=360"),
            ], layered)
            out_p = os.path.join(OUT_DIR, f"sling_throw_{i:02d}.wav")
            clean_and_shape(
                layered, out_p, "rapid_projectile",
                max_duration_ms_override=115.0,
                extra_eq="equalizer=f=3400:t=q:w=1.2:g=-3.5,equalizer=f=1400:t=q:w=1.0:g=1.5",
            )
            sling_throw_paths.append(out_p)
        match_variant_loudness(sling_throw_paths, ceiling_dbfs=-2.2)
        record_group(sling_throw_paths, "sling_throw", "oga_air_whoosh", "Layered CC0 air whoosh + taut sinew/wood snap, HPF 200Hz, pain-band tamed")

        # 2. sling_hit (4 variants: crisp pebble smack on hide/flesh, RMS-matched)
        sling_hit_sources = [
            f"{RAW}/oga_breaking/bfh1_rock_hit_01.ogg",
            f"{RAW}/oga_breaking/bfh1_hit_05.ogg",
            f"{RAW}/oga_breaking/bfh1_hit_09.ogg",
            f"{RAW}/oga_breaking/bfh1_hit_10.ogg",
        ]
        sling_hit_paths = []
        for i, src in enumerate(sling_hit_sources, 1):
            out_p = os.path.join(OUT_DIR, f"sling_hit_{i:02d}.wav")
            clean_and_shape(
                src, out_p, "rapid_hit",
                pitch_cents=[30.0, -25.0, 65.0, -50.0][i - 1],
                max_duration_ms_override=100.0,
                extra_eq="equalizer=f=3500:t=q:w=1.0:g=-6.0,equalizer=f=500:t=q:w=1.0:g=3.0",
            )
            sling_hit_paths.append(out_p)
        match_variant_loudness(sling_hit_paths, ceiling_dbfs=-2.0, max_boost_db=7.0)
        record_group(sling_hit_paths, "sling_hit", "oga_breaking", "Distinct CC0 stone/impact takes, HPF 140Hz, pain-band tamed")

        # 3. sling_stun (3 variants: cohesive hollow prehistoric wood/bone daze bonk)
        sling_stun_paths = []
        for i, (knock_src, p_c) in enumerate([
            (f"{RAW}/oga_sfx100/wooden_02.ogg", -40.0),
            (f"{RAW}/oga_sfx100/wooden_03.ogg", 35.0),
            (f"{RAW}/oga_breaking/bfh1_wood_hit_01.ogg", -110.0),
        ], 1):
            layered = os.path.join(tmp, f"sling_stun_{i}.wav")
            mix_layers([
                (f"{RAW}/oga_sfx100/wooden_01.ogg", 0.65, f"atrim=0:0.18,rubberband=pitch={0.96 + i*0.035:.3f}"),
                (knock_src, 0.52, f"atrim=0:0.15,rubberband=pitch={1.0 + p_c/1200.0:.3f},highpass=f=220,lowpass=f=4200"),
            ], layered)
            out_p = os.path.join(OUT_DIR, f"sling_stun_{i:02d}.wav")
            clean_and_shape(
                layered, out_p, "medium_combat",
                max_duration_ms_override=185.0,
                extra_eq="equalizer=f=380:t=q:w=1.5:g=3.0,equalizer=f=3400:t=q:w=1.0:g=-4.5",
            )
            sling_stun_paths.append(out_p)
        match_variant_loudness(sling_stun_paths, ceiling_dbfs=-1.8)
        record_group(sling_stun_paths, "sling_stun", "oga_sfx100", "Blended CC0 hollow wood resonance + wood/bone knock for cohesive stun bonk")

        # 4. spear_throw (4 variants: taut wooden shaft launch + aerodynamic cut, consistent low-mids)
        spear_throw_paths = []
        wood_launches = [
            f"{RAW}/oga_rpg80/wood_01.ogg",
            f"{RAW}/oga_rpg80/wood_02.ogg",
            f"{RAW}/oga_rpg80/wood_03.ogg",
            f"{RAW}/oga_rpg80/item_wood_01.ogg",
        ]
        for i, w in enumerate(wood_launches, 1):
            layered = os.path.join(tmp, f"spear_throw_{i}.wav")
            mix_layers([
                (f"{RAW}/oga_air_whoosh/whoosh2_0.wav", 0.90, f"atrim=0:0.19,rubberband=pitch={0.96 + i*0.035:.3f}:tempo=1.35"),
                (w, 0.32, f"atrim=0:0.08,rubberband=pitch={1.08 + i*0.03:.3f},highpass=f=320"),
            ], layered)
            out_p = os.path.join(OUT_DIR, f"spear_throw_{i:02d}.wav")
            clean_and_shape(
                layered, out_p, "rapid_projectile",
                max_duration_ms_override=148.0,
                extra_eq="highpass=f=240,equalizer=f=320:t=q:w=1.1:g=-3.0,equalizer=f=3500:t=q:w=1.0:g=-3.0,equalizer=f=950:t=q:w=1.0:g=1.5",
            )
            spear_throw_paths.append(out_p)
        match_variant_loudness(spear_throw_paths, ceiling_dbfs=-2.2)
        record_group(spear_throw_paths, "spear_throw", "oga_air_whoosh", "Layered CC0 air whoosh + wooden shaft transient, consistent 240Hz+ pocket")

        # 5. spear_whoosh (3 variants: cohesive sleek high-velocity flint spear air cut)
        spear_whoosh_paths = []
        for i, (src, p_c, tempo) in enumerate([
            (f"{RAW}/oga_sfx100_2/sfx100v2_air_03.ogg", 140.0, 1.35),
            (f"{RAW}/oga_sfx100_2/sfx100v2_air_03.ogg", 230.0, 1.45),
            (f"{RAW}/oga_air_whoosh/whoosh2_0.wav", 290.0, 1.45),
        ], 1):
            out_p = os.path.join(OUT_DIR, f"spear_whoosh_{i:02d}.wav")
            clean_and_shape(
                src, out_p, "rapid_projectile",
                pitch_cents=p_c,
                tempo_ratio=tempo,
                max_duration_ms_override=135.0,
                extra_eq="highpass=f=480,lowpass=f=8200,equalizer=f=3500:t=q:w=1.0:g=-3.5",
            )
            spear_whoosh_paths.append(out_p)
        match_variant_loudness(spear_whoosh_paths, ceiling_dbfs=-2.2)
        record_group(spear_whoosh_paths, "spear_whoosh", "oga_sfx100_2", "CC0 air cut shaped for sleek flint spear flyby, uniform 480Hz-8.2kHz pocket")

        # 6. spear_hit (4 variants: visceral flint-and-wood piercing impact, RMS-matched)
        spear_hit_sources = [
            f"{RAW}/oga_sfx100/hit_01.ogg",
            f"{RAW}/oga_sfx100/hit_02.ogg",
            f"{RAW}/oga_sfx100_2/sfx100v2_hit_03.ogg",
            f"{RAW}/oga_breaking/bfh1_hit_11.ogg",
        ]
        spear_hit_paths = []
        for i, src in enumerate(spear_hit_sources, 1):
            layered = os.path.join(tmp, f"spear_hit_{i}.wav")
            mix_layers([
                (src, 0.88, f"rubberband=pitch={0.96 + i*0.025:.3f}"),
                (f"{RAW}/oga_breaking/bfh1_wood_hit_0{(i % 3) + 1}.ogg", 0.35, "atrim=0:0.09,highpass=f=280"),
            ], layered)
            out_p = os.path.join(OUT_DIR, f"spear_hit_{i:02d}.wav")
            clean_and_shape(
                layered, out_p, "rapid_hit",
                max_duration_ms_override=155.0,
                extra_eq="equalizer=f=180:t=q:w=1.0:g=2.5,equalizer=f=3400:t=q:w=1.1:g=-3.5",
            )
            spear_hit_paths.append(out_p)
        match_variant_loudness(spear_hit_paths, ceiling_dbfs=-2.0, max_boost_db=6.5)
        record_group(spear_hit_paths, "spear_hit", "oga_sfx100", "Distinct CC0 impact + wood/flint transient bite, 180Hz punch, pain-band tamed")

        # 7. spear_special (3 variants: heavy crit big-game skewer crunch)
        spear_spec_pairs = [
            (f"{RAW}/oga_sfx100/hit_03.ogg", f"{RAW}/oga_breaking/bfh1_wood_breaking_01.ogg"),
            (f"{RAW}/oga_sfx100/hit_04.ogg", f"{RAW}/oga_breaking/bfh1_wood_breaking_02.ogg"),
            (f"{RAW}/oga_sfx100_2/sfx100v2_hit_01.ogg", f"{RAW}/oga_breaking/bfh1_wood_breaking_04.ogg"),
        ]
        spear_spec_paths = []
        for i, (h_src, c_src) in enumerate(spear_spec_pairs, 1):
            layered = os.path.join(tmp, f"spear_special_{i}.wav")
            mix_layers([
                (h_src, 0.90, "rubberband=pitch=0.88"),
                (c_src, 0.65, "atrim=0:0.22,highpass=f=220"),
            ], layered)
            out_p = os.path.join(OUT_DIR, f"spear_special_{i:02d}.wav")
            clean_and_shape(
                layered, out_p, "medium_combat",
                max_duration_ms_override=255.0,
                extra_eq="equalizer=f=120:t=q:w=1.0:g=3.0,equalizer=f=3500:t=q:w=1.1:g=-2.5",
            )
            spear_spec_paths.append(out_p)
        match_variant_loudness(spear_spec_paths, ceiling_dbfs=-1.8)
        record_group(spear_spec_paths, "spear_special", "oga_sfx100", "Layered CC0 heavy impact + bone/wood crunch for big-game crit")

        # 8. armor_crack (3 variants: cohesive brittle bone/stone armor fracture, matched duration & RMS)
        armor_pairs = [
            (f"{RAW}/oga_breaking/bfh1_wood_breaking_01.ogg", f"{RAW}/oga_breaking/bfh1_rock_falling_05.ogg", 90.0),
            (f"{RAW}/oga_breaking/bfh1_wood_breaking_03.ogg", f"{RAW}/oga_breaking/bfh1_rock_falling_06.ogg", 30.0),
            (f"{RAW}/oga_breaking/bfh1_rock_breaking_03.ogg", f"{RAW}/oga_breaking/bfh1_wood_breaking_02.ogg", -30.0),
        ]
        armor_paths = []
        for i, (a_src, b_src, p_c) in enumerate(armor_pairs, 1):
            layered = os.path.join(tmp, f"armor_crack_{i}.wav")
            mix_layers([
                (a_src, 0.85, f"rubberband=pitch={2.0**(p_c/1200.0):.3f}"),
                (b_src, 0.42, "atrim=0:0.21,highpass=f=240"),
            ], layered)
            out_p = os.path.join(OUT_DIR, f"armor_crack_{i:02d}.wav")
            clean_and_shape(
                layered, out_p, "medium_combat",
                max_duration_ms_override=225.0,
                extra_eq="highpass=f=160,equalizer=f=1300:t=q:w=1.0:g=2.5,equalizer=f=3600:t=q:w=1.0:g=-5.5",
            )
            armor_paths.append(out_p)
        match_variant_loudness(armor_paths, ceiling_dbfs=-1.8, max_boost_db=6.0)
        record_group(armor_paths, "armor_crack", "oga_breaking", "Layered CC0 wood/stone fracture takes for prehistoric bone/stone armor crack")

        # 9. boulder_launch (3 variants: heavy timber catapult heave + deep air whoosh)
        boulder_launch_slams = [
            f"{RAW}/oga_sfx100/slam_04.ogg",
            f"{RAW}/oga_sfx100/slam_05.ogg",
            f"{RAW}/oga_sfx100/slam_01.ogg",
        ]
        boulder_launch_paths = []
        for i, slam in enumerate(boulder_launch_slams, 1):
            layered = os.path.join(tmp, f"boulder_launch_{i}.wav")
            mix_layers([
                (slam, 0.72, "atrim=0:0.24,rubberband=pitch=0.78,lowpass=f=3200"),
                (f"{RAW}/oga_sfx100_2/sfx100v2_air_02.ogg", 0.78, f"atrim=0:0.30,rubberband=pitch={0.72 + i*0.03:.3f}:tempo=1.35,lowpass=f=4500"),
            ], layered)
            out_p = os.path.join(OUT_DIR, f"boulder_launch_{i:02d}.wav")
            clean_and_shape(
                layered, out_p, "heavy_impact",
                max_duration_ms_override=260.0,
                extra_eq="equalizer=f=95:t=q:w=1.0:g=3.0",
            )
            boulder_launch_paths.append(out_p)
        match_variant_loudness(boulder_launch_paths, ceiling_dbfs=-1.5)
        record_group(boulder_launch_paths, "boulder_launch", "oga_sfx100", "Layered CC0 timber slam + low air heave for prehistoric catapult launch")

        # 10. falling_whistle (3 variants: organic descending boulder wind-rush)
        falling_paths = []
        for i, (start_t, p_c) in enumerate([(0.05, 80.0), (0.18, -30.0), (0.30, 150.0)], 1):
            out_p = os.path.join(OUT_DIR, f"falling_whistle_{i:02d}.wav")
            clean_and_shape(
                f"{RAW}/oga_sfx100_2/sfx100v2_air_02.ogg", out_p, "medium_combat",
                pitch_cents=p_c,
                tempo_ratio=1.15,
                start_sec=start_t,
                end_sec=start_t + 0.45,
                max_duration_ms_override=380.0,
                extra_eq="highpass=f=240,lowpass=f=5200,equalizer=f=950:t=q:w=1.5:g=3.5",
            )
            falling_paths.append(out_p)
        match_variant_loudness(falling_paths, ceiling_dbfs=-1.8)
        record_group(falling_paths, "falling_whistle", "oga_sfx100_2", "CC0 organic rushing air shaped for descending boulder wind-whistle")

        # 11. rock_impact (3 variants: massive earthy boulder thud + consistent sub-80Hz weight + stone crunch)
        rock_imp_pairs = [
            (f"{RAW}/oga_sfx100/slam_02.ogg", f"{RAW}/oga_breaking/bfh1_rock_falling_04.ogg", 0.72),
            (f"{RAW}/oga_sfx100/slam_06.ogg", f"{RAW}/oga_breaking/bfh1_rock_falling_07.ogg", 0.70),
            (f"{RAW}/oga_sfx100/slam_07.ogg", f"{RAW}/oga_breaking/bfh1_rock_falling_08.ogg", 0.68),
        ]
        rock_impact_paths = []
        for i, (s_src, r_src, p_scale) in enumerate(rock_imp_pairs, 1):
            layered = os.path.join(tmp, f"rock_impact_{i}.wav")
            mix_layers([
                (s_src, 0.85, f"rubberband=pitch={p_scale:.2f}"),
                # Consistent sub-80Hz boulder ground-thump body across all 3 variants
                (f"{RAW}/oga_sfx100/slam_02.ogg", 0.72, f"atrim=0:0.36,rubberband=pitch={0.66 + i*0.02:.2f},lowpass=f=150"),
                (r_src, 0.60, "atrim=0:0.35,highpass=f=200"),
            ], layered)
            out_p = os.path.join(OUT_DIR, f"rock_impact_{i:02d}.wav")
            clean_and_shape(
                layered, out_p, "heavy_impact",
                max_duration_ms_override=440.0,
                extra_eq="equalizer=f=70:t=q:w=1.0:g=4.0,equalizer=f=320:t=q:w=1.2:g=-2.5",
            )
            rock_impact_paths.append(out_p)
        match_variant_loudness(rock_impact_paths, ceiling_dbfs=-1.5)
        record_group(rock_impact_paths, "rock_impact", "oga_sfx100", "Layered CC0 heavy slam + uniform sub-80Hz thud + rock debris crunch")

        # 12. rock_quake (3 variants: deep seismic prehistoric ground-shake, tightly LUFS/RMS matched)
        quake_slams = [
            f"{RAW}/oga_sfx100/explosion.ogg",
            f"{RAW}/oga_sfx100/slam_03.ogg",
            f"{RAW}/oga_sfx100/slam_07.ogg",
        ]
        rock_quake_paths = []
        for i, q_src in enumerate(quake_slams, 1):
            layered = os.path.join(tmp, f"rock_quake_{i}.wav")
            mix_layers([
                (q_src, 0.85, "rubberband=pitch=0.68,lowpass=f=4000"),
                (f"{RAW}/oga_sfx100_2/sfx100v2_thunder_01.ogg", 0.78, f"atrim={0.25 + i*0.20:.2f}:{0.90 + i*0.20:.2f},asetpts=PTS-STARTPTS,lowpass=f=420"),
                (f"{RAW}/oga_breaking/bfh1_rock_breaking_0{(i % 3) + 1}.ogg", 0.42, "atrim=0:0.38,highpass=f=220"),
            ], layered)
            out_p = os.path.join(OUT_DIR, f"rock_quake_{i:02d}.wav")
            clean_and_shape(
                layered, out_p, "heavy_impact",
                max_duration_ms_override=610.0,
                extra_eq="equalizer=f=60:t=q:w=1.0:g=4.5,equalizer=f=300:t=q:w=1.2:g=-3.0",
            )
            rock_quake_paths.append(out_p)
        match_variant_loudness(rock_quake_paths, ceiling_dbfs=-1.5, max_boost_db=7.5)
        record_group(rock_quake_paths, "rock_quake", "oga_sfx100_2", "Layered CC0 seismic thunder rumble + heavy slam + rock crunch")

        # 13. rock_shatter (3 genuinely distinct cascading stone debris shatter takes)
        rock_shatter_paths = []
        # _01: bfh1_rock_breaking_01
        out1 = os.path.join(OUT_DIR, "rock_shatter_01.wav")
        clean_and_shape(
            f"{RAW}/oga_breaking/bfh1_rock_breaking_01.ogg", out1, "medium_combat",
            pitch_cents=0.0, max_duration_ms_override=390.0,
            extra_eq="highpass=f=120,equalizer=f=3500:t=q:w=1.1:g=-3.5",
        )
        rock_shatter_paths.append(out1)
        # _02: bfh1_rock_breaking_02
        out2 = os.path.join(OUT_DIR, "rock_shatter_02.wav")
        clean_and_shape(
            f"{RAW}/oga_breaking/bfh1_rock_breaking_02.ogg", out2, "medium_combat",
            pitch_cents=-45.0, max_duration_ms_override=390.0,
            extra_eq="highpass=f=120,equalizer=f=3500:t=q:w=1.1:g=-3.5",
        )
        rock_shatter_paths.append(out2)
        # _03: genuinely distinct layered rock falling + breaking take
        shatter3_mix = os.path.join(tmp, "rock_shatter_3.wav")
        mix_layers([
            (f"{RAW}/oga_breaking/bfh1_rock_falling_01.ogg", 0.80, "atrim=0:0.42,rubberband=pitch=1.05"),
            (f"{RAW}/oga_breaking/bfh1_breaking_02.ogg", 0.55, "atrim=0:0.35,highpass=f=220"),
        ], shatter3_mix)
        out3 = os.path.join(OUT_DIR, "rock_shatter_03.wav")
        clean_and_shape(
            shatter3_mix, out3, "medium_combat",
            max_duration_ms_override=390.0,
            extra_eq="highpass=f=120,equalizer=f=3500:t=q:w=1.1:g=-3.5",
        )
        rock_shatter_paths.append(out3)
        match_variant_loudness(rock_shatter_paths, ceiling_dbfs=-1.8, max_boost_db=6.0)
        record_group(rock_shatter_paths, "rock_shatter", "oga_breaking", "3 distinct CC0 stone shatter & rock debris takes")

        # Render rapid-fire stress previews (3.5s) for frequent Batch A cues
        render_stress_preview(sling_throw_paths, f"{PREVIEW_DIR}/stress_sling_throw.wav", rate_hz=8.5, duration_sec=3.5, pitch_jitter=0.08)
        render_stress_preview(sling_hit_paths, f"{PREVIEW_DIR}/stress_sling_hit.wav", rate_hz=9.0, duration_sec=3.5, pitch_jitter=0.10)
        render_stress_preview(spear_throw_paths, f"{PREVIEW_DIR}/stress_spear_throw.wav", rate_hz=7.5, duration_sec=3.5, pitch_jitter=0.08)
        render_stress_preview(spear_whoosh_paths, f"{PREVIEW_DIR}/stress_spear_whoosh.wav", rate_hz=7.0, duration_sec=3.5, pitch_jitter=0.09)
        render_stress_preview(spear_hit_paths, f"{PREVIEW_DIR}/stress_spear_hit.wav", rate_hz=8.5, duration_sec=3.5, pitch_jitter=0.09)
        render_stress_preview(rock_impact_paths, f"{PREVIEW_DIR}/stress_rock_impact.wav", rate_hz=4.0, duration_sec=3.5, pitch_jitter=0.07)

    total = upsert_entries(manifest_entries)
    print(f"BATCH_A_V2_DONE: generated {len(manifest_entries)} WAVs (manifest total: {total})")


if __name__ == "__main__":
    build_batch_a()
