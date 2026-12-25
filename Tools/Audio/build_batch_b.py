#!/usr/bin/env python3
"""
Build Batch B (Horde, Wall, Placement & Waves) for Where the Horde Breaks.
All sources are verified CC0 from OpenGameArt.
Outputs 44.1 kHz 16-bit WAVs (mono combat, stereo UI/stingers) into Assets/Resources/Audio/,
renders rapid-fire stress previews into Tools/Audio/previews/batch_b/,
and updates Assets/Resources/Audio/AUDIO_MANIFEST.json.
"""
import os
import subprocess
import tempfile
import soundfile as sf
from process_sfx import clean_and_shape, match_variant_loudness, render_stress_preview
from manifest_util import upsert_entries

OUT_DIR = "Assets/Resources/Audio"
PREVIEW_DIR = "Tools/Audio/previews/batch_b"
RAW = "Tools/Audio/raw"
os.makedirs(OUT_DIR, exist_ok=True)
os.makedirs(PREVIEW_DIR, exist_ok=True)

SOURCES_META = {
    "oga_creature1": {
        "source_name": "80 CC0 creature SFX",
        "source_url": "https://opengameart.org/content/80-cc0-creature-sfx",
        "author": "rubberduck",
        "license": "CC0 1.0 Universal (Public Domain)",
    },
    "oga_creature2": {
        "source_name": "80 CC0 creature SFX #2",
        "source_url": "https://opengameart.org/content/80-cc0-creture-sfx-2",
        "author": "rubberduck",
        "license": "CC0 1.0 Universal (Public Domain)",
    },
    "oga_woodmetal": {
        "source_name": "100 CC0 Metal and Wood SFX",
        "source_url": "https://opengameart.org/content/100-cc0-metal-and-wood-sfx",
        "author": "rubberduck",
        "license": "CC0 1.0 Universal (Public Domain)",
    },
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
    "oga_war_drums": {
        "source_name": "Horde War Drums Loop (CC0)",
        "source_url": "https://opengameart.org/content/horde-war-drums-loop",
        "author": "william-hector",
        "license": "CC0 1.0 Universal (Public Domain)",
    },
    "oga_war_horn": {
        "source_name": "Their Coming - Generic Horn Sound (CC0)",
        "source_url": "https://opengameart.org/content/their-coming-generic-horn-sound",
        "author": "stumpystrust",
        "license": "CC0 1.0 Universal (Public Domain)",
    },
    "oga_fanfare": {
        "source_name": "Victory Fanfare (CC0)",
        "source_url": "https://opengameart.org/content/victory-fanfare",
        "author": "aroachifoundonmypillow",
        "license": "CC0 1.0 Universal (Public Domain)",
    },
}


def mix_layers(layers: list[tuple[str, float, str]], out_wav: str, channels: int = 1):
    cmd = ["ffmpeg", "-y", "-hide_banner", "-loglevel", "error"]
    layout = "mono" if channels == 1 else "stereo"
    fc_parts = []
    labels = []
    for idx, (path, gain, flt) in enumerate(layers):
        cmd += ["-i", path]
        chain = f"[{idx}:a]aformat=sample_rates=44100:channel_layouts={layout}"
        if flt:
            chain += f",{flt}"
        chain += f",volume={gain:.3f}[a{idx}]"
        fc_parts.append(chain)
        labels.append(f"[a{idx}]")
    fc = ";".join(fc_parts) + f";{''.join(labels)}amix=inputs={len(layers)}:duration=longest:normalize=0[out]"
    cmd += ["-filter_complex", fc, "-map", "[out]", "-ar", "44100", "-ac", str(channels), "-c:a", "pcm_f32le", out_wav]
    proc = subprocess.run(cmd, capture_output=True, text=True)
    if proc.returncode != 0:
        raise RuntimeError(f"mix_layers failed: {proc.stderr}")


def dur_ms(path: str) -> int:
    return int(round(sf.info(path).duration * 1000.0))


def build_batch_b():
    manifest_entries = []
    with tempfile.TemporaryDirectory() as tmp:
        def record_group(paths: list[str], cue_key: str, pack_key: str, base_note: str, ch_label: str = "mono"):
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
                    "processing_notes": f"{base_note} (actual {dur_ms(p)}ms, 44.1kHz {ch_label} PCM16, RMS-matched)",
                })

        # 1. horde_kill (4 variants: aggregated goblin/horde kill burst — cohesive crisp thud + short feral grunt)
        horde_kill_sources = [
            (f"{RAW}/oga_creature1/hurt_02.ogg", f"{RAW}/oga_breaking/bfh1_hit_05.ogg", 1.12),
            (f"{RAW}/oga_creature1/hurt_03.ogg", f"{RAW}/oga_breaking/bfh1_hit_09.ogg", 1.06),
            (f"{RAW}/oga_creature1/hurt_04.ogg", f"{RAW}/oga_breaking/bfh1_hit_10.ogg", 1.15),
            (f"{RAW}/oga_creature1/hurt_05.ogg", f"{RAW}/oga_breaking/bfh1_hit_11.ogg", 1.08),
        ]
        horde_kill_paths = []
        for i, (vox, thud, pitch) in enumerate(horde_kill_sources, 1):
            layered = os.path.join(tmp, f"horde_kill_{i}.wav")
            mix_layers([
                (vox, 0.72, f"atrim=0:0.18,rubberband=pitch={pitch:.2f}:tempo=1.35,highpass=f=240,lowpass=f=5500"),
                (thud, 0.58, "atrim=0:0.12,rubberband=pitch=0.95,highpass=f=160,lowpass=f=2800"),
            ], layered, channels=1)
            out_p = os.path.join(OUT_DIR, f"horde_kill_{i:02d}.wav")
            clean_and_shape(
                layered, out_p, "rapid_hit",
                max_duration_ms_override=155.0,
                extra_eq="equalizer=f=320:t=q:w=1.1:g=-3.0,equalizer=f=3400:t=q:w=1.1:g=-4.5",
            )
            horde_kill_paths.append(out_p)
        match_variant_loudness(horde_kill_paths, ceiling_dbfs=-2.0)
        record_group(horde_kill_paths, "horde_kill", "oga_creature1", "Layered CC0 feral goblin grunt + soft flesh thud for aggregated horde kills")

        # 2. brute_kill (3 variants: weighty heavy body fall + deep brute death groan)
        brute_kill_sources = [
            (f"{RAW}/oga_creature2/die_01.ogg", f"{RAW}/oga_sfx100/slam_04.ogg", 0.78),
            (f"{RAW}/oga_creature2/die_02.ogg", f"{RAW}/oga_sfx100/slam_05.ogg", 0.74),
            (f"{RAW}/oga_creature2/die_03.ogg", f"{RAW}/oga_sfx100/slam_01.ogg", 0.76),
        ]
        brute_kill_paths = []
        for i, (vox, slam, pitch) in enumerate(brute_kill_sources, 1):
            layered = os.path.join(tmp, f"brute_kill_{i}.wav")
            mix_layers([
                (vox, 0.85, f"atrim=0:0.42,rubberband=pitch={pitch:.2f}:tempo=1.15,lowpass=f=5500"),
                (slam, 0.70, "atrim=0:0.30,rubberband=pitch=0.72,lowpass=f=1800"),
            ], layered, channels=1)
            out_p = os.path.join(OUT_DIR, f"brute_kill_{i:02d}.wav")
            clean_and_shape(
                layered, out_p, "heavy_impact",
                max_duration_ms_override=410.0,
                extra_eq="equalizer=f=85:t=q:w=1.0:g=3.0,equalizer=f=3400:t=q:w=1.1:g=-3.5",
            )
            brute_kill_paths.append(out_p)
        match_variant_loudness(brute_kill_paths, ceiling_dbfs=-1.6)
        record_group(brute_kill_paths, "brute_kill", "oga_creature2", "Layered CC0 deep brute death groan + heavy body-drop slam")

        # 3. wall_hit (3 variants: chunky timber/stone palisade structural impact)
        wall_hit_pairs = [
            (f"{RAW}/oga_woodmetal/wood_hit_01.ogg", f"{RAW}/oga_woodmetal/wood_cracking_01.ogg"),
            (f"{RAW}/oga_woodmetal/wood_hit_02.ogg", f"{RAW}/oga_woodmetal/wood_cracking_02.ogg"),
            (f"{RAW}/oga_woodmetal/wood_hit_03.ogg", f"{RAW}/oga_woodmetal/wood_cracking_04.ogg"),
        ]
        wall_hit_paths = []
        for i, (wh, wc) in enumerate(wall_hit_pairs, 1):
            layered = os.path.join(tmp, f"wall_hit_{i}.wav")
            mix_layers([
                (wh, 0.90, f"atrim=0:0.24,rubberband=pitch={0.82 + i*0.03:.2f}"),
                (wc, 0.45, "atrim=0:0.20,highpass=f=220"),
            ], layered, channels=1)
            out_p = os.path.join(OUT_DIR, f"wall_hit_{i:02d}.wav")
            clean_and_shape(
                layered, out_p, "medium_combat",
                max_duration_ms_override=230.0,
                extra_eq="equalizer=f=120:t=q:w=1.0:g=3.5,equalizer=f=3400:t=q:w=1.1:g=-4.0",
            )
            wall_hit_paths.append(out_p)
        match_variant_loudness(wall_hit_paths, ceiling_dbfs=-1.8)
        record_group(wall_hit_paths, "wall_hit", "oga_woodmetal", "Layered CC0 heavy timber hit + wood structural creak for palisade wall hit")

        # 4. wall_break (3 variants: Tier 1 critical dramatic palisade/stone wall collapse, uniform sub weight)
        wall_break_triples = [
            (f"{RAW}/oga_woodmetal/wood_breaking_01.ogg", f"{RAW}/oga_breaking/bfh1_rock_breaking_01.ogg", f"{RAW}/oga_sfx100/slam_02.ogg"),
            (f"{RAW}/oga_woodmetal/wood_breaking_02.ogg", f"{RAW}/oga_breaking/bfh1_rock_breaking_02.ogg", f"{RAW}/oga_sfx100/slam_06.ogg"),
            (f"{RAW}/oga_breaking/bfh1_breaking_01.ogg", f"{RAW}/oga_breaking/bfh1_wood_falling_01.ogg", f"{RAW}/oga_sfx100/slam_07.ogg"),
        ]
        wall_break_paths = []
        for i, (wb, rb, sl) in enumerate(wall_break_triples, 1):
            layered = os.path.join(tmp, f"wall_break_{i}.wav")
            mix_layers([
                (sl, 0.80, "atrim=0:0.55,rubberband=pitch=0.68,lowpass=f=2400"),
                (f"{RAW}/oga_sfx100/slam_02.ogg", 0.65, f"atrim=0:0.50,rubberband=pitch={0.64 + i*0.02:.2f},lowpass=f=140"),
                (wb, 0.85, "atrim=0:0.60,rubberband=pitch=0.90"),
                (rb, 0.55, "atrim=0:0.65,highpass=f=180"),
            ], layered, channels=1)
            out_p = os.path.join(OUT_DIR, f"wall_break_{i:02d}.wav")
            clean_and_shape(
                layered, out_p, "heavy_impact",
                max_duration_ms_override=630.0,
                extra_eq="equalizer=f=70:t=q:w=1.0:g=4.0,equalizer=f=3500:t=q:w=1.1:g=-3.5",
            )
            wall_break_paths.append(out_p)
        match_variant_loudness(wall_break_paths, ceiling_dbfs=-1.5)
        record_group(wall_break_paths, "wall_break", "oga_woodmetal", "Layered CC0 timber collapse + stone rubble + deep structural slam for Tier 1 wall break")

        # 5. tower_place (3 variants: tactile prehistoric timber stake + stone foundation settle)
        tower_place_pairs = [
            (f"{RAW}/oga_woodmetal/wood_hammer_01.ogg", f"{RAW}/oga_rpg80/item_stone_02.ogg"),
            (f"{RAW}/oga_woodmetal/wood_hammer_02.ogg", f"{RAW}/oga_rpg80/item_stone_03.ogg"),
            (f"{RAW}/oga_woodmetal/wood_hit_04.ogg", f"{RAW}/oga_rpg80/item_stone_04.ogg"),
        ]
        tower_place_paths = []
        for i, (wh, st) in enumerate(tower_place_pairs, 1):
            layered = os.path.join(tmp, f"tower_place_{i}.wav")
            mix_layers([
                (wh, 0.88, f"atrim=0:0.22,rubberband=pitch={0.86 + i*0.03:.2f}"),
                (st, 0.50, "atrim=0:0.20,highpass=f=200,adelay=18|18"),
            ], layered, channels=1)
            out_p = os.path.join(OUT_DIR, f"tower_place_{i:02d}.wav")
            clean_and_shape(
                layered, out_p, "medium_combat",
                max_duration_ms_override=220.0,
                extra_eq="equalizer=f=140:t=q:w=1.0:g=3.0,equalizer=f=3500:t=q:w=1.1:g=-3.5",
            )
            tower_place_paths.append(out_p)
        match_variant_loudness(tower_place_paths, ceiling_dbfs=-1.8)
        record_group(tower_place_paths, "tower_place", "oga_woodmetal", "Layered CC0 wooden stake thump + dry stone settle for prehistoric tower placement")

        # 6. tower_remove (3 variants: brisk wood unseat/dismantle + light rubble rustle)
        tower_rem_pairs = [
            (f"{RAW}/oga_woodmetal/wood_falling_02.ogg", f"{RAW}/oga_rpg80/wood_01.ogg"),
            (f"{RAW}/oga_woodmetal/wood_falling_03.ogg", f"{RAW}/oga_rpg80/wood_03.ogg"),
            (f"{RAW}/oga_woodmetal/wood_falling_04.ogg", f"{RAW}/oga_rpg80/wood_05.ogg"),
        ]
        tower_rem_paths = []
        for i, (wf, wd) in enumerate(tower_rem_pairs, 1):
            layered = os.path.join(tmp, f"tower_remove_{i}.wav")
            mix_layers([
                (wf, 0.72, f"atrim=0:0.22,rubberband=pitch={1.06 + i*0.03:.2f}:tempo=1.35"),
                (wd, 0.55, "atrim=0:0.16,highpass=f=240"),
            ], layered, channels=1)
            out_p = os.path.join(OUT_DIR, f"tower_remove_{i:02d}.wav")
            clean_and_shape(
                layered, out_p, "medium_combat",
                max_duration_ms_override=195.0,
                extra_eq="highpass=f=150,equalizer=f=3500:t=q:w=1.1:g=-4.0",
            )
            tower_rem_paths.append(out_p)
        match_variant_loudness(tower_rem_paths, ceiling_dbfs=-2.0)
        record_group(tower_rem_paths, "tower_remove", "oga_woodmetal", "Layered CC0 falling wood + light timber unseat for tower removal/sell")

        # 7. tower_select (3 variants: crisp organic prehistoric wood/bone tap, stereo UI)
        tower_sel_sources = [
            f"{RAW}/oga_rpg80/wood_02.ogg",
            f"{RAW}/oga_rpg80/item_wood_01.ogg",
            f"{RAW}/oga_rpg80/item_wood_02.ogg",
        ]
        tower_sel_paths = []
        for i, src in enumerate(tower_sel_sources, 1):
            out_p = os.path.join(OUT_DIR, f"tower_select_{i:02d}.wav")
            clean_and_shape(
                src, out_p, "ui_crisp",
                pitch_cents=[140.0, 90.0, 180.0][i - 1],
                tempo_ratio=1.45,
                max_duration_ms_override=95.0,
                extra_eq="highpass=f=260,equalizer=f=3600:t=q:w=1.1:g=-4.5",
            )
            tower_sel_paths.append(out_p)
        match_variant_loudness(tower_sel_paths, ceiling_dbfs=-2.4)
        record_group(tower_sel_paths, "tower_select", "oga_rpg80", "Crisp CC0 organic wood tap for tower selection, stereo UI", ch_label="stereo")

        # 8. wave_start (2 variants: Tier 1 primal war-drums + deep prehistoric war horn)
        wave_start_paths = []
        for i, (drum_ss, horn_pitch) in enumerate([(0.0, 0.86), (1.85, 0.90)], 1):
            layered = os.path.join(tmp, f"wave_start_{i}.wav")
            mix_layers([
                (f"{RAW}/oga_war_drums/horde_war_drums_by_william_hector.wav", 0.85, f"atrim={drum_ss:.2f}:{drum_ss+1.15:.2f},asetpts=PTS-STARTPTS,afade=t=out:st=0.85:d=0.30"),
                (f"{RAW}/oga_war_horn/theircoming.ogg", 0.72, f"atrim=0.05:1.15,asetpts=PTS-STARTPTS,rubberband=pitch={horn_pitch:.2f},lowpass=f=4500,afade=t=out:st=0.80:d=0.30"),
            ], layered, channels=2)
            out_p = os.path.join(OUT_DIR, f"wave_start_{i:02d}.wav")
            clean_and_shape(
                layered, out_p, "ui_stinger",
                max_duration_ms_override=1200.0,
                extra_eq="equalizer=f=90:t=q:w=1.0:g=3.0,equalizer=f=3500:t=q:w=1.1:g=-3.0",
            )
            wave_start_paths.append(out_p)
        match_variant_loudness(wave_start_paths, ceiling_dbfs=-1.6)
        record_group(wave_start_paths, "wave_start", "oga_war_drums", "Layered CC0 horde war drums + deep war horn call for Tier 1 wave start", ch_label="stereo")

        # 9. wave_clear (2 variants: Tier 1 triumphant prehistoric horn/fanfare + warm war-drum resolve)
        wave_clear_paths = []
        for i, (f_pitch, drum_ss) in enumerate([(0.96, 0.0), (1.02, 3.70)], 1):
            layered = os.path.join(tmp, f"wave_clear_{i}.wav")
            mix_layers([
                (f"{RAW}/oga_fanfare/fanfare1.wav", 0.78, f"atrim=0.0:1.45,asetpts=PTS-STARTPTS,rubberband=pitch={f_pitch:.2f},lowpass=f=7500,afade=t=out:st=1.05:d=0.38"),
                (f"{RAW}/oga_war_drums/horde_war_drums_by_william_hector.wav", 0.55, f"atrim={drum_ss:.2f}:{drum_ss+0.95:.2f},asetpts=PTS-STARTPTS,afade=t=out:st=0.65:d=0.28"),
            ], layered, channels=2)
            out_p = os.path.join(OUT_DIR, f"wave_clear_{i:02d}.wav")
            clean_and_shape(
                layered, out_p, "ui_stinger",
                max_duration_ms_override=1450.0,
                extra_eq="equalizer=f=3500:t=q:w=1.1:g=-3.5",
            )
            wave_clear_paths.append(out_p)
        match_variant_loudness(wave_clear_paths, ceiling_dbfs=-1.6)
        record_group(wave_clear_paths, "wave_clear", "oga_fanfare", "Layered CC0 warm horn fanfare + tribal war-drum resolve for Tier 1 wave clear", ch_label="stereo")

        # Stress previews for frequent Batch B cues
        render_stress_preview(horde_kill_paths, f"{PREVIEW_DIR}/stress_horde_kill.wav", rate_hz=6.0, duration_sec=3.5, pitch_jitter=0.11)
        render_stress_preview(wall_hit_paths, f"{PREVIEW_DIR}/stress_wall_hit.wav", rate_hz=5.5, duration_sec=3.5, pitch_jitter=0.08)
        render_stress_preview(tower_sel_paths, f"{PREVIEW_DIR}/stress_tower_select.wav", rate_hz=5.0, duration_sec=3.0, pitch_jitter=0.04)

    total = upsert_entries(manifest_entries)
    print(f"BATCH_B_DONE: generated {len(manifest_entries)} WAVs (manifest total: {total})")


if __name__ == "__main__":
    build_batch_b()
