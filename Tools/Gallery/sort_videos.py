"""Copies every video under Logs/Captures into a sorted folder for Google Drive (2026-11-28).

python Tools/Gallery/sort_videos.py [destination] [--dry]   (--dry: only print the folders)
Default destination: Documents/Tower Defense Videos. The originals stay where they are; a video
already copied is skipped, so rerun it after new captures. Each file is named
"<date> <name>.mp4" so a folder sorts by date. Unknown videos go to "99 Други".
"""
import datetime
import os
import re
import shutil
import sys

SRC = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", "..", "Logs", "Captures"))
PROJECT = os.path.dirname(os.path.dirname(SRC))
ARGS = [a for a in sys.argv[1:] if not a.startswith("--")]
DRY = "--dry" in sys.argv
DEST = ARGS[0] if ARGS else os.path.join(os.path.dirname(PROJECT), "Tower Defense Videos")

L1 = "01 Ниво 1"
L2 = "02 Ниво 2"
GOB = "03 Гоблини"
ORC = "04 Орки"
DEATH = "05 Смърт и трупове"
BOMB = "06 Бомби и взривове"
MIX = "07 Смесени тълпи (гоблини и орки)"
TOW = "08 Кули и защитници"
STYLE = "09 Стил и анимации (проби)"
CAM = "10 Камера"
OPT = "11 Оптимизация (стари срещу нови)"


def folder(rel):
    """rel: path under Logs/Captures with forward slashes."""
    top, _, rest = rel.partition("/")
    name = os.path.splitext(os.path.basename(rel))[0].lower()
    bare = re.sub(r"^\d+_", "", name)          # GoblinShowcase clips start with a version number

    # Folders that are one subject already.
    by_top = {
        "LevelOneBotWin": f"{L1}/Бот - победа (15 опита)",
        "SlingerSpecialsLevelTwo": f"{L2}/Прашкари - специални умения",
        "CavemenLevelTwo": f"{L2}/Пещерняци",
        "MammothLevelTwo": f"{L2}/Мамут",
        "SpearLevelTwo": f"{L2}/Копие",
        "RockLevelTwo": f"{L2}/Камък",
        "CameraPitchClips": CAM,
        "CrewTowers": f"{TOW}/Прашкари и копиехвъргачи",
        "PrehistoricTowers": f"{TOW}/Всички кули заедно",
        "Far": f"{TOW}/Всички кули заедно",
        "StyleTowers": f"{TOW}/Дизайн на кулите",
        "Caveman": f"{TOW}/Пещерняци",
        "Mammoth": f"{TOW}/Мамут",
        "SpearHunter": f"{TOW}/Копие и камък",
        "SpearRock": f"{TOW}/Копие и камък",
        "SpecialEffects": f"{TOW}/Специални ефекти",
        "HordeBlast": BOMB,
        "GoblinModel": f"{GOB}/Модел и размер",
        "GoblinLooks": f"{GOB}/Модел и размер",
        "StyleLowPoly": f"{STYLE}/Low poly",
    }
    if top in by_top:
        return by_top[top]
    if top == "StyleDefenders":
        sub = rest.split("/")[0] if "/" in rest else ""
        if sub == "mixamo":
            return f"{STYLE}/Mixamo движения"
        if "goblin" in name:
            return f"{STYLE}/Гоблини"
        return f"{STYLE}/Прашкари"
    if "/" not in rel:                          # level2_*.mp4 at the top
        if "sigils" in name:
            return f"{L2}/Бот - по сигили"
        if "maxed" in name:
            return f"{L2}/Бот - максимални ъпгрейди"
        return f"{L2}/Бот - опити"

    # GoblinShowcase: sorted by what the clip shows.
    if "level1" in bare:
        return f"{L1}/Карта и поток"
    if "old_vs" in bare or "optimized" in bare:
        return OPT
    if "camera" in bare:
        return CAM
    if "death" in bare or "corpse" in bare:
        return DEATH
    if "bomb" in bare or "blast" in bare:
        return BOMB
    if bare.startswith("mix_") or bare.startswith("wave"):
        return MIX
    if "brute" in bare:
        if "overtaken" in bare:
            return f"{ORC}/Изпреварване от гоблини"
        if "swing" in bare:
            return f"{ORC}/Удар"
        if "crowd" in bare:
            return f"{ORC}/В тълпа"
        if "face" in bare or "hands" in bare:
            return f"{ORC}/Лице и ръце"
        return f"{ORC}/Сам"
    if "swing" in bare or "face" in bare or "hands" in bare or "alone" in bare or "portrait" in bare:
        return f"{GOB}/Анимации, лице и ръце"
    if "count" in bare or "crowd" in bare or "bottleneck" in bare:
        return f"{GOB}/Брой и тълпа"
    if "height" in bare:
        return f"{GOB}/Модел и размер"
    return f"{GOB}/Движение и поведение"


def main():
    copied = skipped = 0
    counts = {}
    for d, _, files in os.walk(SRC):
        for f in files:
            if not f.lower().endswith(".mp4"):
                continue
            src = os.path.join(d, f)
            rel = os.path.relpath(src, SRC).replace(os.sep, "/")
            target_dir = os.path.join(DEST, *folder(rel).split("/"))
            date = datetime.datetime.fromtimestamp(os.path.getmtime(src)).strftime("%Y-%m-%d")
            parent = os.path.basename(d) if d != SRC else ""
            base = os.path.splitext(f)[0]
            # Same-named clips from different folders (seg_1, variant-A-close, ...) keep their folder.
            if parent and parent not in ("clips", "GoblinShowcase") and parent.lower() not in base.lower():
                base = f"{parent} {base}"
            dst = os.path.join(target_dir, f"{date} {base}.mp4")
            counts[folder(rel)] = counts.get(folder(rel), 0) + 1
            if DRY:
                continue
            if os.path.exists(dst) and os.path.getsize(dst) == os.path.getsize(src):
                skipped += 1
                continue
            os.makedirs(target_dir, exist_ok=True)
            shutil.copy2(src, dst)
            copied += 1
    for k in sorted(counts):
        print(f"{counts[k]:4d}  {k}")
    print(f"{copied} copied, {skipped} already there -> {DEST}")


if __name__ == "__main__":
    main()
