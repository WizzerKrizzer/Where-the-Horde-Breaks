#!/usr/bin/env python3
"""
Build Batch C (Allies, Mammoth, Shaman & Boss) for Where the Horde Breaks.
All sources are verified CC0 from OpenGameArt.
Outputs 44.1 kHz 16-bit mono WAVs into Assets/Resources/Audio/,
renders rapid-fire stress previews into Tools/Audio/previews/batch_c/,
and updates Assets/Resources/Audio/AUDIO_MANIFEST.json.
"""
import os
import subprocess
import tempfile
import soundfile as sf
from process_sfx import clean_and_shape, match_variant_loudness, render_stress_preview
from manifest_util import upsert_entries

OUT_DIR = "Assets/Resources/Audio"
PREVIEW_DIR = "Tools/Audio/previews/batch_c"
RAW = "Tools/Audio/raw"
os.makedirs(OUT_DIR, exist_ok=True)
os.makedirs(PREVIEW_DIR, exist_ok=True)

SOURCES_META = {
    "oga_woodmetal": {
        "source_name": "100 CC0 Metal and Wood SFX",
        "source_url": "https://opengameart.org/content/100-cc0-metal-and-wood-sfx",
        "author": "rubberduck",
        "license": "CC0 1.0 Universal (Public Domain)",
    },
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
    "oga_monster2": {
        "source_name": "Monster Sound Effects 2 (CC0)",
        "source_url": "https://opengameart.org/content/monster-sound-effects-2",
        "author": "ogrebane",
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
    "oga_heal": {
        "source_name": "Magic Words / Healing Sound Effect (CC0)",
        "source_url": "https://opengameart.org/content/magic-words-healing-sound-effect",
        "author": "spring-spring",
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
    return int(round(sf.info(path).duration * 1000.0))


def build_batch_c():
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

        # 1. caveman_hit (4 variants: chunky wooden club / stone axe melee thwack, cohesive timbre)
        caveman_pairs = [
            (f"{RAW}/oga_woodmetal/wood_slam_01.ogg", f"{RAW}/oga_breaking/bfh1_hit_03.ogg", 1.04, "equalizer=f=180:t=q:w=1.0:g=2.5,equalizer=f=3400:t=q:w=1.1:g=-4.5"),
            (f"{RAW}/oga_woodmetal/wood_slam_02.ogg", f"{RAW}/oga_breaking/bfh1_hit_04.ogg", 0.98, "equalizer=f=180:t=q:w=1.0:g=2.5,equalizer=f=3400:t=q:w=1.1:g=-4.5"),
            (f"{RAW}/oga_woodmetal/wood_slam_03.ogg", f"{RAW}/oga_breaking/bfh1_hit_07.ogg", 1.08, "equalizer=f=180:t=q:w=1.0:g=2.5,equalizer=f=3400:t=q:w=1.1:g=-4.5"),
            (f"{RAW}/oga_woodmetal/wood_slam_04.ogg", f"{RAW}/oga_breaking/bfh1_hit_03.ogg", 1.02, "equalizer=f=300:t=q:w=1.1:g=-3.0,equalizer=f=1200:t=q:w=1.0:g=3.0,equalizer=f=3400:t=q:w=1.1:g=-4.5"),
        ]
        caveman_paths = []
        for i, (w, h, p_s, eq) in enumerate(caveman_pairs, 1):
            layered = os.path.join(tmp, f"caveman_hit_{i}.wav")
            mix_layers([
                (w, 0.80, f"atrim=0:0.16,rubberband=pitch={p_s:.2f}:tempo=1.35"),
                (h, 0.68, "atrim=0:0.14,highpass=f=140,lowpass=f=4500"),
            ], layered)
            out_p = os.path.join(OUT_DIR, f"caveman_hit_{i:02d}.wav")
            clean_and_shape(
                layered, out_p, "rapid_hit",
                max_duration_ms_override=150.0,
                extra_eq=eq,
            )
            caveman_paths.append(out_p)
        match_variant_loudness(caveman_paths, ceiling_dbfs=-2.0)
        record_group(caveman_paths, "caveman_hit", "oga_woodmetal", "Layered CC0 heavy wooden club slam + flesh impact for caveman melee hit")

        # 2. unit_death (3 variants: prehistoric warrior grunt + crisp body fall thud)
        unit_death_sources = [
            (f"{RAW}/oga_creature1/grunt_02.ogg", f"{RAW}/oga_sfx100/hit_02.ogg", 1.05, 0.78),
            (f"{RAW}/oga_creature1/grunt_03.ogg", f"{RAW}/oga_sfx100/hit_02.ogg", 1.00, 0.58),
            (f"{RAW}/oga_creature1/grunt_04.ogg", f"{RAW}/oga_sfx100/hit_03.ogg", 1.08, 0.58),
        ]
        unit_death_paths = []
        for i, (g, th, p_s, th_gain) in enumerate(unit_death_sources, 1):
            layered = os.path.join(tmp, f"unit_death_{i}.wav")
            mix_layers([
                (g, 0.80, f"atrim=0:0.26,rubberband=pitch={p_s:.2f}:tempo=1.25,highpass=f=150,lowpass=f=5000"),
                (th, th_gain, "atrim=0:0.18,rubberband=pitch=0.90,lowpass=f=2400"),
            ], layered)
            out_p = os.path.join(OUT_DIR, f"unit_death_{i:02d}.wav")
            clean_and_shape(
                layered, out_p, "medium_combat",
                max_duration_ms_override=250.0,
                extra_eq="equalizer=f=3400:t=q:w=1.1:g=-4.0",
            )
            unit_death_paths.append(out_p)
        match_variant_loudness(unit_death_paths, ceiling_dbfs=-1.9)
        record_group(unit_death_paths, "unit_death", "oga_creature1", "Layered CC0 warrior grunt + body fall thud for allied caveman death")

        # 3. unit_death_heavy (3 variants: deep chief warrior death groan + heavy collapse)
        unit_heavy_sources = [
            (f"{RAW}/oga_creature1/troll_01.ogg", f"{RAW}/oga_sfx100/slam_04.ogg", 0.86),
            (f"{RAW}/oga_creature1/troll_02.ogg", f"{RAW}/oga_sfx100/slam_05.ogg", 0.82),
            (f"{RAW}/oga_creature1/troll_03.ogg", f"{RAW}/oga_sfx100/slam_01.ogg", 0.88),
        ]
        unit_heavy_paths = []
        for i, (tr, sl, p_s) in enumerate(unit_heavy_sources, 1):
            layered = os.path.join(tmp, f"unit_death_heavy_{i}.wav")
            mix_layers([
                (tr, 0.85, f"atrim=0:0.38,rubberband=pitch={p_s:.2f}:tempo=1.15,lowpass=f=4800"),
                (sl, 0.72, "atrim=0:0.28,rubberband=pitch=0.74,lowpass=f=1800"),
            ], layered)
            out_p = os.path.join(OUT_DIR, f"unit_death_heavy_{i:02d}.wav")
            clean_and_shape(
                layered, out_p, "heavy_impact",
                max_duration_ms_override=380.0,
                extra_eq="equalizer=f=90:t=q:w=1.0:g=3.0,equalizer=f=3400:t=q:w=1.1:g=-3.5",
            )
            unit_heavy_paths.append(out_p)
        match_variant_loudness(unit_heavy_paths, ceiling_dbfs=-1.6)
        record_group(unit_heavy_paths, "unit_death_heavy", "oga_creature1", "Layered CC0 deep chief groan + heavy body collapse for chief unit death")

        # 4. mammoth_windup (2 variants: deep inhaling beast snort + rising primal tusk-horn)
        mammoth_windup_paths = []
        for i, (m_src, p_s) in enumerate([
            (f"{RAW}/oga_monster2/monster_sfx_pack_2/monster-4.wav", 0.84),
            (f"{RAW}/oga_monster2/monster_sfx_pack_2/monster-12.wav", 0.80),
        ], 1):
            layered = os.path.join(tmp, f"mammoth_windup_{i}.wav")
            mix_layers([
                (m_src, 0.85, f"atrim=0:0.52,rubberband=pitch={p_s:.2f},lowpass=f=5000"),
                (f"{RAW}/oga_war_horn/theircoming3.ogg", 0.55, f"atrim=0.0:0.48,rubberband=pitch={1.15 + i*0.04:.2f},highpass=f=140,lowpass=f=3800"),
            ], layered)
            out_p = os.path.join(OUT_DIR, f"mammoth_windup_{i:02d}.wav")
            clean_and_shape(
                layered, out_p, "creature_roar",
                max_duration_ms_override=520.0,
                extra_eq="equalizer=f=120:t=q:w=1.0:g=2.5,equalizer=f=3500:t=q:w=1.1:g=-3.5",
            )
            mammoth_windup_paths.append(out_p)
        match_variant_loudness(mammoth_windup_paths, ceiling_dbfs=-1.6)
        record_group(mammoth_windup_paths, "mammoth_windup", "oga_monster2", "Layered CC0 beast snort + primal tusk-horn windup for mammoth charge telegraph")

        # 5. mammoth_charge (2 variants: thundering tribal war drums + roaring mammoth surge)
        mammoth_charge_paths = []
        for i, (r_src, d_ss) in enumerate([
            (f"{RAW}/oga_rpg80/creature_roar_02.ogg", 0.0),
            (f"{RAW}/oga_rpg80/creature_roar_03.ogg", 1.85),
        ], 1):
            layered = os.path.join(tmp, f"mammoth_charge_{i}.wav")
            mix_layers([
                (r_src, 0.85, f"atrim=0:0.75,rubberband=pitch={0.92 + i*0.04:.2f},lowpass=f=5500"),
                (f"{RAW}/oga_war_drums/horde_war_drums_by_william_hector.wav", 0.72, f"atrim={d_ss:.2f}:{d_ss+0.78:.2f},asetpts=PTS-STARTPTS,afade=t=out:st=0.55:d=0.22"),
                (f"{RAW}/oga_war_horn/theircoming.ogg", 0.48, "atrim=0.0:0.70,rubberband=pitch=1.22,lowpass=f=4200,afade=t=out:st=0.45:d=0.22"),
            ], layered)
            out_p = os.path.join(OUT_DIR, f"mammoth_charge_{i:02d}.wav")
            clean_and_shape(
                layered, out_p, "creature_roar",
                max_duration_ms_override=760.0,
                extra_eq="equalizer=f=90:t=q:w=1.0:g=3.0,equalizer=f=3500:t=q:w=1.1:g=-3.5",
            )
            mammoth_charge_paths.append(out_p)
        match_variant_loudness(mammoth_charge_paths, ceiling_dbfs=-1.6)
        record_group(mammoth_charge_paths, "mammoth_charge", "oga_rpg80", "Layered CC0 mammoth roar + war drums + horn surge for mammoth charge")

        # 6. mammoth_step (4 variants: massive earth-shaking stomp + 120-280Hz small-speaker translation thump)
        step_sources = [
            (f"{RAW}/oga_sfx100_2/sfx100v2_footstep_01.ogg", f"{RAW}/oga_woodmetal/wood_slam_01.ogg"),
            (f"{RAW}/oga_sfx100_2/sfx100v2_footstep_02.ogg", f"{RAW}/oga_woodmetal/wood_slam_02.ogg"),
            (f"{RAW}/oga_sfx100_2/sfx100v2_footstep_wood_01.ogg", f"{RAW}/oga_woodmetal/wood_slam_03.ogg"),
            (f"{RAW}/oga_sfx100_2/sfx100v2_footstep_wood_02.ogg", f"{RAW}/oga_woodmetal/wood_slam_04.ogg"),
        ]
        mammoth_step_paths = []
        for i, (st, th) in enumerate(step_sources, 1):
            layered = os.path.join(tmp, f"mammoth_step_{i}.wav")
            mix_layers([
                (f"{RAW}/oga_sfx100/slam_02.ogg", 0.72, f"atrim=0:0.17,rubberband=pitch={0.62 + i*0.02:.2f},lowpass=f=200"),
                (th, 0.52, f"atrim=0:0.14,rubberband=pitch={0.76 + i*0.02:.2f},highpass=f=110,lowpass=f=340"),
                (st, 0.55, f"atrim=0:0.16,rubberband=pitch={0.78 + i*0.03:.2f},lowpass=f=2200"),
            ], layered)
            out_p = os.path.join(OUT_DIR, f"mammoth_step_{i:02d}.wav")
            clean_and_shape(
                layered, out_p, "heavy_impact",
                max_duration_ms_override=170.0,
                extra_eq="equalizer=f=65:t=q:w=1.0:g=2.0,equalizer=f=180:t=q:w=1.0:g=3.5",
            )
            mammoth_step_paths.append(out_p)
        match_variant_loudness(mammoth_step_paths, ceiling_dbfs=-1.8)
        record_group(mammoth_step_paths, "mammoth_step", "oga_sfx100_2", "Layered CC0 sub earth-thump + heavy footstep for mammoth marching stride")

        # 7. mammoth_slam (3 variants: colossal tusk/stomp shockwave + seismic earth slam)
        mammoth_slam_pairs = [
            (f"{RAW}/oga_sfx100/slam_02.ogg", f"{RAW}/oga_breaking/bfh1_rock_falling_04.ogg"),
            (f"{RAW}/oga_sfx100/slam_03.ogg", f"{RAW}/oga_breaking/bfh1_rock_falling_07.ogg"),
            (f"{RAW}/oga_sfx100/slam_06.ogg", f"{RAW}/oga_breaking/bfh1_rock_falling_08.ogg"),
        ]
        mammoth_slam_paths = []
        for i, (sl, rk) in enumerate(mammoth_slam_pairs, 1):
            layered = os.path.join(tmp, f"mammoth_slam_{i}.wav")
            mix_layers([
                (sl, 0.85, "atrim=0:0.48,rubberband=pitch=0.66,lowpass=f=3200"),
                (f"{RAW}/oga_sfx100/slam_02.ogg", 0.72, f"atrim=0:0.42,rubberband=pitch={0.60 + i*0.02:.2f},lowpass=f=130"),
                (rk, 0.50, "atrim=0:0.35,highpass=f=200,lowpass=f=5000"),
            ], layered)
            out_p = os.path.join(OUT_DIR, f"mammoth_slam_{i:02d}.wav")
            clean_and_shape(
                layered, out_p, "heavy_impact",
                max_duration_ms_override=520.0,
                extra_eq="equalizer=f=60:t=q:w=1.0:g=4.0,equalizer=f=300:t=q:w=1.2:g=-3.0",
            )
            mammoth_slam_paths.append(out_p)
        match_variant_loudness(mammoth_slam_paths, ceiling_dbfs=-1.5)
        record_group(mammoth_slam_paths, "mammoth_slam", "oga_sfx100", "Layered CC0 seismic sub slam + earth debris for mammoth ground-slam")

        # 8. mammoth_roar (3 variants: cohesive woolly mammoth trumpet/bellow with uniform chest sub & controlled mids)
        roar_sources = [
            (f"{RAW}/oga_rpg80/creature_roar_01.ogg", 1.04, 1.28, "highpass=f=65,equalizer=f=70:t=q:w=1.0:g=-5.0"),
            (f"{RAW}/oga_rpg80/creature_roar_02.ogg", 0.98, 1.24, "equalizer=f=75:t=q:w=1.0:g=2.5"),
            (f"{RAW}/oga_creature2/roar_04.ogg", 1.02, 1.32, "equalizer=f=340:t=q:w=1.1:g=-5.0,equalizer=f=75:t=q:w=1.0:g=2.5"),
        ]
        mammoth_roar_paths = []
        for i, (r_src, r_p, h_p, r_eq) in enumerate(roar_sources, 1):
            layered = os.path.join(tmp, f"mammoth_roar_{i}.wav")
            mix_layers([
                (r_src, 0.82, f"atrim=0:0.78,rubberband=pitch={r_p:.2f},lowpass=f=5500,{r_eq}"),
                # Shared low-chest sub resonance for uniform megafauna body
                (f"{RAW}/oga_sfx100_2/sfx100v2_thunder_01.ogg", 0.48, f"atrim={0.20 + i*0.25:.2f}:{0.92 + i*0.25:.2f},asetpts=PTS-STARTPTS,lowpass=f=110,afade=t=out:st=0.45:d=0.25"),
                (f"{RAW}/oga_war_horn/theircoming.ogg", 0.62, f"atrim=0.05:0.78,asetpts=PTS-STARTPTS,rubberband=pitch={h_p:.2f},highpass=f=180,lowpass=f=4200,afade=t=out:st=0.52:d=0.25"),
            ], layered)
            out_p = os.path.join(OUT_DIR, f"mammoth_roar_{i:02d}.wav")
            clean_and_shape(
                layered, out_p, "creature_roar",
                max_duration_ms_override=780.0,
                extra_eq="equalizer=f=480:t=q:w=1.2:g=1.5,equalizer=f=3500:t=q:w=1.1:g=-4.0",
            )
            mammoth_roar_paths.append(out_p)
        match_variant_loudness(mammoth_roar_paths, ceiling_dbfs=-1.6)
        record_group(mammoth_roar_paths, "mammoth_roar", "oga_rpg80", "Layered CC0 deep beast roar + high-pitched primal horn trumpet for woolly mammoth roar")

        # 9. mammoth_death (2 variants: tragic massive falling bellow + earth-shattering collapse)
        mammoth_death_paths = []
        for i, (r_src, th_ss) in enumerate([
            (f"{RAW}/oga_creature2/roar_05.ogg", 0.25),
            (f"{RAW}/oga_creature2/roar_06.ogg", 0.65),
        ], 1):
            layered = os.path.join(tmp, f"mammoth_death_{i}.wav")
            mix_layers([
                (r_src, 0.82, f"atrim=0:0.88,rubberband=pitch={0.76 - i*0.02:.2f},lowpass=f=4200"),
                (f"{RAW}/oga_sfx100/slam_02.ogg", 0.85, "atrim=0:0.55,rubberband=pitch=0.60,adelay=120|120,lowpass=f=1200"),
                (f"{RAW}/oga_sfx100_2/sfx100v2_thunder_01.ogg", 0.55, f"atrim={th_ss:.2f}:{th_ss+0.75:.2f},asetpts=PTS-STARTPTS,lowpass=f=380,adelay=120|120"),
            ], layered)
            out_p = os.path.join(OUT_DIR, f"mammoth_death_{i:02d}.wav")
            clean_and_shape(
                layered, out_p, "heavy_impact",
                max_duration_ms_override=900.0,
                extra_eq="equalizer=f=65:t=q:w=1.0:g=4.0,equalizer=f=3500:t=q:w=1.1:g=-4.0",
            )
            mammoth_death_paths.append(out_p)
        match_variant_loudness(mammoth_death_paths, ceiling_dbfs=-1.5)
        record_group(mammoth_death_paths, "mammoth_death", "oga_creature2", "Layered CC0 deep falling bellow + delayed seismic collapse for mammoth death")

        # 10. shaman_heal (3 variants: warm organic primal spirit breath & bone-chime resonance)
        shaman_heal_paths = []
        for i, (h_ss, p_s) in enumerate([(0.05, 0.94), (0.35, 1.00), (0.65, 1.06)], 1):
            layered = os.path.join(tmp, f"shaman_heal_{i}.wav")
            mix_layers([
                (f"{RAW}/oga_heal/health_restore.wav", 0.78, f"atrim={h_ss:.2f}:{h_ss+0.50:.2f},asetpts=PTS-STARTPTS,rubberband=pitch={p_s:.2f},highpass=f=180,lowpass=f=4800,afade=t=out:st=0.32:d=0.18"),
                (f"{RAW}/oga_rpg80/spell_01.ogg", 0.42, f"atrim=0:0.42,rubberband=pitch={0.86 + i*0.03:.2f},lowpass=f=3600"),
            ], layered)
            out_p = os.path.join(OUT_DIR, f"shaman_heal_{i:02d}.wav")
            clean_and_shape(
                layered, out_p, "medium_combat",
                max_duration_ms_override=490.0,
                extra_eq="equalizer=f=3500:t=q:w=1.1:g=-4.5,equalizer=f=650:t=q:w=1.0:g=2.0",
            )
            shaman_heal_paths.append(out_p)
        match_variant_loudness(shaman_heal_paths, ceiling_dbfs=-1.9)
        record_group(shaman_heal_paths, "shaman_heal", "oga_heal", "Layered CC0 warm organic healing chime + soft primal spirit swell for shaman heal")

        # 11. shaman_zap (3 variants: cohesive warm crackling primal ember spark + bone snap, pain <= 0.10)
        shaman_zap_pairs = [
            (f"{RAW}/oga_rpg80/spell_fire_01.ogg", f"{RAW}/oga_breaking/bfh1_wood_breaking_01.ogg", "equalizer=f=3600:t=q:w=1.0:g=-9.0,equalizer=f=900:t=q:w=1.0:g=2.5"),
            (f"{RAW}/oga_rpg80/spell_fire_02.ogg", f"{RAW}/oga_breaking/bfh1_wood_breaking_02.ogg", "equalizer=f=3500:t=q:w=1.0:g=-6.0,equalizer=f=900:t=q:w=1.0:g=2.0"),
            (f"{RAW}/oga_rpg80/spell_fire_07.ogg", f"{RAW}/oga_breaking/bfh1_wood_breaking_04.ogg", "highpass=f=280,equalizer=f=320:t=q:w=1.1:g=-3.5,equalizer=f=1100:t=q:w=1.0:g=3.0,equalizer=f=3500:t=q:w=1.0:g=-5.0"),
        ]
        shaman_zap_paths = []
        for i, (sf_src, cr_src, eq) in enumerate(shaman_zap_pairs, 1):
            layered = os.path.join(tmp, f"shaman_zap_{i}.wav")
            mix_layers([
                (sf_src, 0.88, f"atrim=0:0.24,rubberband=pitch={1.06 + i*0.03:.2f}:tempo=1.30,highpass=f=220,lowpass=f=4500"),
                (cr_src, 0.36, "atrim=0:0.16,highpass=f=320,lowpass=f=3800"),
            ], layered)
            out_p = os.path.join(OUT_DIR, f"shaman_zap_{i:02d}.wav")
            clean_and_shape(
                layered, out_p, "medium_combat",
                max_duration_ms_override=230.0,
                extra_eq=eq,
            )
            shaman_zap_paths.append(out_p)
        match_variant_loudness(shaman_zap_paths, ceiling_dbfs=-1.8, max_boost_db=7.5)
        record_group(shaman_zap_paths, "shaman_zap", "oga_rpg80", "Layered CC0 primal fire-burst + dry bone crackle for shaman zap")

        # 12. boss_spawn (2 variants: Tier 1 Critical earth-shattering prehistoric titan entrance, uniform sub weight)
        boss_spawn_paths = []
        for i, (m_src, th_ss, th_gain) in enumerate([
            (f"{RAW}/oga_monster2/monster_sfx_pack_2/monster-1.wav", 0.15, 0.72),
            (f"{RAW}/oga_rpg80/creature_roar_03.ogg", 0.30, 0.95),
        ], 1):
            layered = os.path.join(tmp, f"boss_spawn_{i}.wav")
            mix_layers([
                (f"{RAW}/oga_war_horn/theircoming.ogg", 0.80, f"atrim=0:1.15,rubberband=pitch={0.72 + i*0.02:.2f},lowpass=f=3800,afade=t=out:st=0.82:d=0.32"),
                (m_src, 0.82, f"atrim=0:1.05,rubberband=pitch={0.70 + i*0.02:.2f},lowpass=f=4500,adelay=60|60"),
                (f"{RAW}/oga_sfx100_2/sfx100v2_thunder_01.ogg", th_gain, f"atrim={th_ss:.2f}:{th_ss+1.10:.2f},asetpts=PTS-STARTPTS,lowpass=f=240"),
            ], layered)
            out_p = os.path.join(OUT_DIR, f"boss_spawn_{i:02d}.wav")
            clean_and_shape(
                layered, out_p, "creature_roar",
                max_duration_ms_override=1150.0,
                extra_eq="equalizer=f=65:t=q:w=1.0:g=4.0,equalizer=f=3500:t=q:w=1.1:g=-4.0",
            )
            boss_spawn_paths.append(out_p)
        match_variant_loudness(boss_spawn_paths, ceiling_dbfs=-1.5)
        record_group(boss_spawn_paths, "boss_spawn", "oga_monster2", "Layered CC0 deep war horn + titan roar + seismic thunder for Tier 1 boss spawn")

        # 13. boss_slam (3 variants: colossal boss ground-pound shockwave, cohesive sub-60Hz floor)
        boss_slam_sources = [
            (f"{RAW}/oga_sfx100/slam_03.ogg", 0.20, 0.82),
            (f"{RAW}/oga_sfx100/slam_06.ogg", 0.45, 0.92),
            (f"{RAW}/oga_sfx100/slam_07.ogg", 0.70, 1.15),
        ]
        boss_slam_paths = []
        for i, (b_src, th_ss, sub_g) in enumerate(boss_slam_sources, 1):
            layered = os.path.join(tmp, f"boss_slam_{i}.wav")
            mix_layers([
                (b_src, 0.82, "atrim=0:0.55,rubberband=pitch=0.60,lowpass=f=3200"),
                (f"{RAW}/oga_sfx100/slam_02.ogg", sub_g, f"atrim=0:0.50,rubberband=pitch={0.56 + i*0.02:.2f},lowpass=f=130"),
                (f"{RAW}/oga_sfx100_2/sfx100v2_thunder_01.ogg", 0.72, f"atrim={th_ss:.2f}:{th_ss+0.58:.2f},asetpts=PTS-STARTPTS,lowpass=f=280"),
                (f"{RAW}/oga_breaking/bfh1_rock_breaking_0{(i % 3) + 1}.ogg", 0.45, "atrim=0:0.42,highpass=f=200,lowpass=f=5000"),
            ], layered)
            out_p = os.path.join(OUT_DIR, f"boss_slam_{i:02d}.wav")
            clean_and_shape(
                layered, out_p, "heavy_impact",
                max_duration_ms_override=600.0,
                extra_eq="equalizer=f=55:t=q:w=1.0:g=4.5,equalizer=f=300:t=q:w=1.2:g=-3.0",
            )
            boss_slam_paths.append(out_p)
        match_variant_loudness(boss_slam_paths, ceiling_dbfs=-1.5)
        record_group(boss_slam_paths, "boss_slam", "oga_sfx100", "Layered CC0 sub-60Hz seismic boom + thunder + rock rubble for boss ground slam")

        # Stress previews for frequent Batch C cues
        render_stress_preview(caveman_paths, f"{PREVIEW_DIR}/stress_caveman_hit.wav", rate_hz=7.0, duration_sec=3.5, pitch_jitter=0.10)
        render_stress_preview(mammoth_step_paths, f"{PREVIEW_DIR}/stress_mammoth_step.wav", rate_hz=4.5, duration_sec=3.5, pitch_jitter=0.08)
        render_stress_preview(shaman_zap_paths, f"{PREVIEW_DIR}/stress_shaman_zap.wav", rate_hz=5.0, duration_sec=3.5, pitch_jitter=0.08)

    total = upsert_entries(manifest_entries)
    print(f"BATCH_C_DONE: generated {len(manifest_entries)} WAVs (manifest total: {total})")


if __name__ == "__main__":
    build_batch_c()
