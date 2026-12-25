#!/usr/bin/env python3
"""
Build Batch D (UI, Upgrades, Lifecycle & Prehistoric Ambient) for Where the Horde Breaks.
All sources are verified CC0 from OpenGameArt.
Outputs 44.1 kHz 16-bit stereo WAVs into Assets/Resources/Audio/,
renders rapid-fire stress previews into Tools/Audio/previews/batch_d/,
and updates Assets/Resources/Audio/AUDIO_MANIFEST.json.
"""
import os
import subprocess
import tempfile
import soundfile as sf
from process_sfx import clean_and_shape, match_variant_loudness, render_stress_preview
from manifest_util import upsert_entries

OUT_DIR = "Assets/Resources/Audio"
PREVIEW_DIR = "Tools/Audio/previews/batch_d"
RAW = "Tools/Audio/raw"
os.makedirs(OUT_DIR, exist_ok=True)
os.makedirs(PREVIEW_DIR, exist_ok=True)

SOURCES_META = {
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
    "oga_woodmetal": {
        "source_name": "100 CC0 Metal and Wood SFX",
        "source_url": "https://opengameart.org/content/100-cc0-metal-and-wood-sfx",
        "author": "rubberduck",
        "license": "CC0 1.0 Universal (Public Domain)",
    },
    "oga_ui_pack": {
        "source_name": "UI Sound Effects (CC0)",
        "source_url": "https://opengameart.org/content/ui-sound-effects-button-clicks-user-feedback-notifications",
        "author": "robin-lamb",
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
    "oga_wind": {
        "source_name": "Wind (CC0)",
        "source_url": "https://opengameart.org/content/wind1",
        "author": "lukerustltd",
        "license": "CC0 1.0 Universal (Public Domain)",
    },
}


def mix_layers(layers: list[tuple[str, float, str]], out_wav: str, channels: int = 2):
    cmd = ["ffmpeg", "-y", "-hide_banner", "-loglevel", "error"]
    layout = "stereo" if channels == 2 else "mono"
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


def build_batch_d():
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
                    "processing_notes": f"{base_note} (actual {dur_ms(p)}ms, 44.1kHz stereo PCM16, RMS-matched)",
                })

        # 1. hover (3 variants: ultra-crisp, subtle prehistoric wood/pebble tick, 40-50ms)
        hover_paths = []
        for i, (src, p_c) in enumerate([
            (f"{RAW}/oga_rpg80/wood_02.ogg", 420.0),
            (f"{RAW}/oga_rpg80/wood_01.ogg", 380.0),
            (f"{RAW}/oga_rpg80/item_wood_02.ogg", 460.0),
        ], 1):
            out_p = os.path.join(OUT_DIR, f"hover_{i:02d}.wav")
            clean_and_shape(
                src, out_p, "ui_crisp",
                pitch_cents=p_c,
                tempo_ratio=1.8,
                max_duration_ms_override=46.0,
                extra_eq="highpass=f=450,lowpass=f=6500,equalizer=f=3500:t=q:w=1.0:g=-5.0",
            )
            hover_paths.append(out_p)
        match_variant_loudness(hover_paths, ceiling_dbfs=-2.6)
        record_group(hover_paths, "hover", "oga_rpg80", "Crisp CC0 soft wood tick for tactile UI hover")

        # 2. click (3 variants: warm tactile carved wood/bone button click, 65-75ms)
        click_paths = []
        for i, (src, p_c) in enumerate([
            (f"{RAW}/oga_ui_pack/ui_wav/click_1.wav", -120.0),
            (f"{RAW}/oga_ui_pack/ui_wav/click_2.wav", -150.0),
            (f"{RAW}/oga_ui_pack/ui_wav/click_3.wav", -90.0),
        ], 1):
            layered = os.path.join(tmp, f"click_{i}.wav")
            mix_layers([
                (src, 0.72, f"atrim=0:0.08,rubberband=pitch={2.0**(p_c/1200.0):.3f},lowpass=f=5500"),
                (f"{RAW}/oga_rpg80/wood_0{(i % 3) + 1}.ogg", 0.45, "atrim=0:0.07,highpass=f=240,lowpass=f=4500"),
            ], layered)
            out_p = os.path.join(OUT_DIR, f"click_{i:02d}.wav")
            clean_and_shape(
                layered, out_p, "ui_crisp",
                max_duration_ms_override=72.0,
                extra_eq="highpass=f=240,equalizer=f=3500:t=q:w=1.1:g=-4.5",
            )
            click_paths.append(out_p)
        match_variant_loudness(click_paths, ceiling_dbfs=-2.4)
        record_group(click_paths, "click", "oga_ui_pack", "Layered CC0 tactile click + organic wood body for prehistoric UI click")

        # 3. panel_open (2 variants: warm hide/parchment unfurl whoosh + soft wood settle)
        panel_open_paths = []
        for i, bk in enumerate([f"{RAW}/oga_rpg80/book_01.ogg", f"{RAW}/oga_rpg80/book_02.ogg"], 1):
            layered = os.path.join(tmp, f"panel_open_{i}.wav")
            mix_layers([
                (bk, 0.85, f"atrim=0:0.17,rubberband=pitch={1.12 + i*0.03:.2f}:tempo=1.35,highpass=f=220,lowpass=f=6000"),
                (f"{RAW}/oga_rpg80/wood_02.ogg", 0.30, "atrim=0:0.08,adelay=45|45,highpass=f=300"),
            ], layered)
            out_p = os.path.join(OUT_DIR, f"panel_open_{i:02d}.wav")
            clean_and_shape(
                layered, out_p, "ui_crisp",
                max_duration_ms_override=160.0,
                extra_eq="equalizer=f=3500:t=q:w=1.1:g=-4.5",
            )
            panel_open_paths.append(out_p)
        match_variant_loudness(panel_open_paths, ceiling_dbfs=-2.4)
        record_group(panel_open_paths, "panel_open", "oga_rpg80", "CC0 parchment/hide rustle + soft wood settle for UI panel open")

        # 4. panel_close (2 variants: shorter warm downward hide/parchment tuck matching panel_open)
        panel_close_paths = []
        for i, bk in enumerate([f"{RAW}/oga_rpg80/book_01.ogg", f"{RAW}/oga_rpg80/book_02.ogg"], 1):
            out_p = os.path.join(OUT_DIR, f"panel_close_{i:02d}.wav")
            clean_and_shape(
                bk, out_p, "ui_crisp",
                pitch_cents=[-220.0, -280.0][i - 1],
                tempo_ratio=1.50,
                max_duration_ms_override=125.0,
                extra_eq="highpass=f=180,lowpass=f=2200,equalizer=f=3500:t=q:w=1.0:g=-8.0",
            )
            panel_close_paths.append(out_p)
        match_variant_loudness(panel_close_paths, ceiling_dbfs=-2.4)
        record_group(panel_close_paths, "panel_close", "oga_rpg80", "CC0 warm downward hide/parchment tuck for UI panel close")

        # 5. error (2 variants: Tier 1 cohesive hollow double wood-knock "denied" thud, zero buzzer)
        error_paths = []
        for i, p_off in enumerate([1.00, 0.94], 1):
            layered = os.path.join(tmp, f"error_{i}.wav")
            mix_layers([
                (f"{RAW}/oga_sfx100/wooden_01.ogg", 0.55, f"atrim=0:0.10,rubberband=pitch={0.74 * p_off:.3f},lowpass=f=2400"),
                (f"{RAW}/oga_sfx100/wooden_02.ogg", 0.50, f"atrim=0:0.10,rubberband=pitch={0.72 * p_off:.3f},lowpass=f=2400"),
                (f"{RAW}/oga_sfx100/wooden_01.ogg", 0.58, f"atrim=0:0.12,rubberband=pitch={0.62 * p_off:.3f},adelay=68|68,lowpass=f=2200"),
                (f"{RAW}/oga_sfx100/wooden_02.ogg", 0.52, f"atrim=0:0.12,rubberband=pitch={0.60 * p_off:.3f},adelay=68|68,lowpass=f=2200"),
            ], layered)
            out_p = os.path.join(OUT_DIR, f"error_{i:02d}.wav")
            clean_and_shape(
                layered, out_p, "ui_crisp",
                max_duration_ms_override=180.0,
                extra_eq="highpass=f=110,equalizer=f=260:t=q:w=1.2:g=2.0,equalizer=f=3400:t=q:w=1.1:g=-4.5",
            )
            error_paths.append(out_p)
        match_variant_loudness(error_paths, ceiling_dbfs=-2.0)
        record_group(error_paths, "error", "oga_sfx100", "Double low hollow CC0 wood-knock for organic prehistoric UI error")

        # 6. upgrade_step (1 clean warm tonal variant ~650Hz fundamental for smooth Duolingo pentatonic pitch scaling)
        up_step_mix = os.path.join(tmp, "upgrade_step.wav")
        mix_layers([
            (f"{RAW}/oga_ui_pack/ui_wav/ding_deep.wav", 0.85, "atrim=0:0.24,rubberband=pitch=1.25,lowpass=f=2200"),
            (f"{RAW}/oga_rpg80/wood_02.ogg", 0.42, "atrim=0:0.09,rubberband=pitch=1.10,highpass=f=280,lowpass=f=2400"),
        ], up_step_mix)
        up_step_p = os.path.join(OUT_DIR, "upgrade_step_01.wav")
        clean_and_shape(
            up_step_mix, up_step_p, "ui_crisp",
            max_duration_ms_override=220.0,
            extra_eq="highpass=f=180,lowpass=f=2400,equalizer=f=3500:t=q:w=1.0:g=-8.0",
        )
        record_group([up_step_p], "upgrade_step", "oga_ui_pack", "Warm tonal CC0 bone/marimba chime + wood attack for pentatonic upgrade scaling")

        # 7. upgrade_refund (1 clean tonal variant: softer muted descending wood/chime note)
        up_ref_mix = os.path.join(tmp, "upgrade_refund.wav")
        mix_layers([
            (f"{RAW}/oga_ui_pack/ui_wav/ding_deep.wav", 0.72, "atrim=0:0.19,rubberband=pitch=0.92,lowpass=f=3400"),
            (f"{RAW}/oga_rpg80/wood_01.ogg", 0.38, "atrim=0:0.09,highpass=f=200,lowpass=f=3200"),
        ], up_ref_mix)
        up_ref_p = os.path.join(OUT_DIR, "upgrade_refund_01.wav")
        clean_and_shape(
            up_ref_mix, up_ref_p, "ui_crisp",
            max_duration_ms_override=185.0,
            extra_eq="highpass=f=160,equalizer=f=3500:t=q:w=1.1:g=-4.5",
        )
        record_group([up_ref_p], "upgrade_refund", "oga_ui_pack", "Soft muted CC0 warm low chime + wood tap for upgrade refund")

        # 8. upgrade_max (2 variants: Tier 1 gratifying bone-chime + tribal drum flourish)
        up_max_paths = []
        for i, d_ss in enumerate([0.0, 1.85], 1):
            layered = os.path.join(tmp, f"upgrade_max_{i}.wav")
            mix_layers([
                (f"{RAW}/oga_ui_pack/ui_wav/chimes.wav", 0.78, f"atrim=0:0.65,rubberband=pitch={0.94 + i*0.03:.2f},lowpass=f=5200,afade=t=out:st=0.42:d=0.22"),
                (f"{RAW}/oga_war_drums/horde_war_drums_by_william_hector.wav", 0.62, f"atrim={d_ss:.2f}:{d_ss+0.55:.2f},asetpts=PTS-STARTPTS,afade=t=out:st=0.32:d=0.22"),
            ], layered)
            out_p = os.path.join(OUT_DIR, f"upgrade_max_{i:02d}.wav")
            clean_and_shape(
                layered, out_p, "ui_stinger",
                max_duration_ms_override=650.0,
                extra_eq="equalizer=f=3500:t=q:w=1.1:g=-4.0",
            )
            up_max_paths.append(out_p)
        match_variant_loudness(up_max_paths, ceiling_dbfs=-1.7)
        record_group(up_max_paths, "upgrade_max", "oga_ui_pack", "Layered CC0 warm chimes + tribal war drum flourish for maxed upgrade node")

        # 9. branch_unlock (2 variants: Tier 1 inspiring tribal drum + warm gong/chime unlock)
        branch_unl_paths = []
        for i, (g_src, d_ss) in enumerate([
            (f"{RAW}/oga_sfx100/gong_01.ogg", 0.0),
            (f"{RAW}/oga_sfx100/gong_02.ogg", 3.70),
        ], 1):
            layered = os.path.join(tmp, f"branch_unlock_{i}.wav")
            mix_layers([
                (g_src, 0.72, "atrim=0:0.88,rubberband=pitch=1.08,lowpass=f=4800,afade=t=out:st=0.58:d=0.28"),
                (f"{RAW}/oga_war_drums/horde_war_drums_by_william_hector.wav", 0.70, f"atrim={d_ss:.2f}:{d_ss+0.82:.2f},asetpts=PTS-STARTPTS,afade=t=out:st=0.52:d=0.28"),
                (f"{RAW}/oga_ui_pack/ui_wav/chimes.wav", 0.45, "atrim=0:0.65,lowpass=f=4500,adelay=60|60"),
            ], layered)
            out_p = os.path.join(OUT_DIR, f"branch_unlock_{i:02d}.wav")
            clean_and_shape(
                layered, out_p, "ui_stinger",
                max_duration_ms_override=880.0,
                extra_eq="equalizer=f=3500:t=q:w=1.1:g=-4.0",
            )
            branch_unl_paths.append(out_p)
        match_variant_loudness(branch_unl_paths, ceiling_dbfs=-1.6)
        record_group(branch_unl_paths, "branch_unlock", "oga_sfx100", "Layered CC0 resonant tribal gong + war drums + warm chimes for branch unlock")

        # 10. branch_max (2 variants: Tier 1 celebratory full branch mastery stinger)
        branch_max_paths = []
        for i, d_ss in enumerate([0.0, 1.85], 1):
            layered = os.path.join(tmp, f"branch_max_{i}.wav")
            mix_layers([
                (f"{RAW}/oga_war_drums/horde_war_drums_by_william_hector.wav", 0.78, f"atrim={d_ss:.2f}:{d_ss+1.20:.2f},asetpts=PTS-STARTPTS,afade=t=out:st=0.85:d=0.33"),
                (f"{RAW}/oga_war_horn/theircoming.ogg", 0.65, f"atrim=0:1.15,rubberband=pitch={1.12 + i*0.03:.2f},lowpass=f=3800,afade=t=out:st=0.78:d=0.35"),
                (f"{RAW}/oga_sfx100/gong_01.ogg", 0.52, "atrim=0:1.15,rubberband=pitch=1.15,lowpass=f=4200,adelay=120|120,afade=t=out:st=0.75:d=0.35"),
            ], layered)
            out_p = os.path.join(OUT_DIR, f"branch_max_{i:02d}.wav")
            clean_and_shape(
                layered, out_p, "ui_stinger",
                max_duration_ms_override=1250.0,
                extra_eq="equalizer=f=3500:t=q:w=1.1:g=-4.0",
            )
            branch_max_paths.append(out_p)
        match_variant_loudness(branch_max_paths, ceiling_dbfs=-1.6)
        record_group(branch_max_paths, "branch_max", "oga_war_drums", "Layered CC0 tribal war drums + triumphant horn + resonant gong for maxed branch")

        # 11. battle_start (2 variants: Tier 1 iconic prehistoric battle call — deep drums + resonant war horn)
        battle_start_paths = []
        for i, (d_ss, h_p) in enumerate([(0.0, 0.94), (3.70, 0.98)], 1):
            layered = os.path.join(tmp, f"battle_start_{i}.wav")
            mix_layers([
                (f"{RAW}/oga_war_drums/horde_war_drums_by_william_hector.wav", 0.88, f"atrim={d_ss:.2f}:{d_ss+1.35:.2f},asetpts=PTS-STARTPTS,afade=t=out:st=0.98:d=0.35"),
                (f"{RAW}/oga_war_horn/theircoming.ogg", 0.78, f"atrim=0:1.30,rubberband=pitch={h_p:.2f},lowpass=f=4000,afade=t=out:st=0.92:d=0.35"),
            ], layered)
            out_p = os.path.join(OUT_DIR, f"battle_start_{i:02d}.wav")
            clean_and_shape(
                layered, out_p, "ui_stinger",
                max_duration_ms_override=1350.0,
                extra_eq="equalizer=f=85:t=q:w=1.0:g=3.0,equalizer=f=3500:t=q:w=1.1:g=-3.5",
            )
            battle_start_paths.append(out_p)
        match_variant_loudness(battle_start_paths, ceiling_dbfs=-1.6)
        record_group(battle_start_paths, "battle_start", "oga_war_drums", "Layered CC0 war drums + deep prehistoric war horn for battle start")

        # 12. victory (2 variants: Tier 1 warm prehistoric victory — rolling tribal drums + warmly low-passed horn fanfare)
        victory_paths = []
        for i, (d_ss, f_p) in enumerate([(0.0, 0.94), (1.85, 0.98)], 1):
            layered = os.path.join(tmp, f"victory_{i}.wav")
            mix_layers([
                (f"{RAW}/oga_war_drums/horde_war_drums_by_william_hector.wav", 0.82, f"atrim={d_ss:.2f}:{d_ss+1.75:.2f},asetpts=PTS-STARTPTS,afade=t=out:st=1.30:d=0.42"),
                (f"{RAW}/oga_fanfare/fanfare1.wav", 0.68, f"atrim=0:1.75,rubberband=pitch={f_p:.2f},lowpass=f=3200,afade=t=out:st=1.28:d=0.45"),
                (f"{RAW}/oga_sfx100/gong_01.ogg", 0.40, "atrim=0:1.40,lowpass=f=3600,adelay=180|180,afade=t=out:st=0.95:d=0.42"),
            ], layered)
            out_p = os.path.join(OUT_DIR, f"victory_{i:02d}.wav")
            clean_and_shape(
                layered, out_p, "ui_stinger",
                max_duration_ms_override=1800.0,
                extra_eq="equalizer=f=90:t=q:w=1.0:g=2.5,equalizer=f=3500:t=q:w=1.1:g=-4.5",
            )
            victory_paths.append(out_p)
        match_variant_loudness(victory_paths, ceiling_dbfs=-1.6)
        record_group(victory_paths, "victory", "oga_fanfare", "Layered CC0 tribal war drums + warmly low-passed 3.2kHz horn fanfare + gong for victory")

        # 13. defeat (2 variants: Tier 1 somber grounded defeat — deep hollow drum + descending mournful low horn)
        defeat_paths = []
        for i, (g_src, h_p) in enumerate([
            (f"{RAW}/oga_sfx100/gong_01.ogg", 0.68),
            (f"{RAW}/oga_sfx100/gong_02.ogg", 0.64),
        ], 1):
            layered = os.path.join(tmp, f"defeat_{i}.wav")
            mix_layers([
                (f"{RAW}/oga_sfx100/slam_02.ogg", 0.85, "atrim=0:0.65,rubberband=pitch=0.58,lowpass=f=1200"),
                (f"{RAW}/oga_war_horn/theircoming.ogg", 0.72, f"atrim=0:1.45,rubberband=pitch={h_p:.2f},lowpass=f=2200,adelay=90|90,afade=t=out:st=0.95:d=0.48"),
                (g_src, 0.50, "atrim=0:1.40,rubberband=pitch=0.72,lowpass=f=2400,afade=t=out:st=0.92:d=0.45"),
            ], layered)
            out_p = os.path.join(OUT_DIR, f"defeat_{i:02d}.wav")
            clean_and_shape(
                layered, out_p, "ui_stinger",
                max_duration_ms_override=1550.0,
                extra_eq="equalizer=f=70:t=q:w=1.0:g=3.0,equalizer=f=3500:t=q:w=1.1:g=-4.5",
            )
            defeat_paths.append(out_p)
        match_variant_loudness(defeat_paths, ceiling_dbfs=-1.6)
        record_group(defeat_paths, "defeat", "oga_war_horn", "Layered CC0 deep low drum + mournful low-pitched war horn + dark gong for defeat")

        # 14. life_lost (3 variants: Tier 1 urgent visceral breach warning — low hide-drum thud + tense bone crack)
        life_lost_paths = []
        for i, (cr, p_s) in enumerate([
            (f"{RAW}/oga_woodmetal/wood_cracking_01.ogg", 0.85),
            (f"{RAW}/oga_woodmetal/wood_cracking_02.ogg", 0.80),
            (f"{RAW}/oga_woodmetal/wood_cracking_04.ogg", 0.88),
        ], 1):
            layered = os.path.join(tmp, f"life_lost_{i}.wav")
            mix_layers([
                (f"{RAW}/oga_sfx100/slam_02.ogg", 0.85, f"atrim=0:0.28,rubberband=pitch={0.68 + i*0.02:.2f},lowpass=f=1400"),
                (cr, 0.65, f"atrim=0:0.24,rubberband=pitch={p_s:.2f},highpass=f=180,lowpass=f=4200"),
            ], layered)
            out_p = os.path.join(OUT_DIR, f"life_lost_{i:02d}.wav")
            clean_and_shape(
                layered, out_p, "ui_stinger",
                max_duration_ms_override=310.0,
                extra_eq="equalizer=f=80:t=q:w=1.0:g=3.5,equalizer=f=3500:t=q:w=1.1:g=-4.5",
            )
            life_lost_paths.append(out_p)
        match_variant_loudness(life_lost_paths, ceiling_dbfs=-1.6)
        record_group(life_lost_paths, "life_lost", "oga_woodmetal", "Layered CC0 urgent low drum thud + tense timber/bone crack for Tier 1 life lost")

        # 15. ambient_wind (1 seamless loop ~9s: subtle warm prehistoric valley wind)
        wind_mix = os.path.join(tmp, "ambient_wind_mix.wav")
        mix_layers([
            (f"{RAW}/oga_wind/wind1.wav.ogg", 0.85, "atrim=2.0:12.5,asetpts=PTS-STARTPTS,highpass=f=60,lowpass=f=3200"),
        ], wind_mix)
        wind_p = os.path.join(OUT_DIR, "ambient_wind_01.wav")
        clean_and_shape(
            wind_mix, wind_p, "ambient_loop",
            max_duration_ms_override=10000.0,
            make_seamless_loop=True,
        )
        record_group([wind_p], "ambient_wind", "oga_wind", "Seamless equal-power crossfaded CC0 prehistoric valley wind loop, warm LPF 3.2kHz, -6 dBFS")

        # 16. ambient_horde (1 seamless loop ~9s: subtle tense distant horde war-drum rumble bed)
        horde_bed_mix = os.path.join(tmp, "ambient_horde_mix.wav")
        mix_layers([
            (f"{RAW}/oga_war_drums/horde_war_drums_by_william_hector.wav", 0.78, "atrim=0.0:10.5,asetpts=PTS-STARTPTS,highpass=f=40,lowpass=f=340"),
            (f"{RAW}/oga_wind/wind1.wav.ogg", 0.35, "atrim=14.0:24.5,asetpts=PTS-STARTPTS,highpass=f=50,lowpass=f=900"),
        ], horde_bed_mix)
        horde_bed_p = os.path.join(OUT_DIR, "ambient_horde_01.wav")
        clean_and_shape(
            horde_bed_mix, horde_bed_p, "ambient_loop",
            max_duration_ms_override=10000.0,
            make_seamless_loop=True,
        )
        record_group([horde_bed_p], "ambient_horde", "oga_war_drums", "Seamless equal-power crossfaded CC0 distant low-passed 340Hz war-drum + rumble bed for density-driven horde tension")

        # Stress previews for frequent UI cues
        render_stress_preview(hover_paths, f"{PREVIEW_DIR}/stress_hover.wav", rate_hz=10.0, duration_sec=3.0, pitch_jitter=0.04)
        render_stress_preview(click_paths, f"{PREVIEW_DIR}/stress_click.wav", rate_hz=7.0, duration_sec=3.0, pitch_jitter=0.03)
        render_stress_preview(life_lost_paths, f"{PREVIEW_DIR}/stress_life_lost.wav", rate_hz=3.5, duration_sec=3.0, pitch_jitter=0.04)

    total = upsert_entries(manifest_entries)
    print(f"BATCH_D_DONE: generated {len(manifest_entries)} WAVs (manifest total: {total})")


if __name__ == "__main__":
    build_batch_d()
