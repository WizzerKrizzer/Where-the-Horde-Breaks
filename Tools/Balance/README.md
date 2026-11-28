# Balance calculator

A quick estimate of how many tries a level takes with each choice of towers and specials.
It uses math instead of Unity: a whole level 2 table takes minutes, not hours of bot runs.

| File | What it does |
|---|---|
| `sim.py` | One run of a level: goblins and brutes on the road, the wall, caves, towers, the spear, the specials. |
| `tree.py` | The skill tree's prices and what each rank does. **Update it by hand when the tree changes.** |
| `calibrate.py` | Fits the model's free numbers (how many throws land, a tower's reach along the road, the gap's flow, ...) to bot runs measured in Unity. |
| `campaign.py` | Plays level 1 like the Smart bot, then level 2 with every tower and sigil plan, and prints the tries. |
| `balance_calc.py` | The first, level 1 only version. It holds the level 1 bot data that `calibrate.py` reads. |

```
python Tools/Balance/campaign.py      # the table
python Tools/Balance/calibrate.py     # refit after a mechanic changes (about 2 minutes)
```

**When to measure in Unity again:** a new mechanic, or a changed one that the model can only guess.
Run the bot on a maxed snapshot, for example:

```
BOT_PROFILE=Smart MAXED_MIX=slingers SIGIL_PLAN="slingers_stun,slingers_shrapnel" TARGET_ATTEMPTS=2 \
  Tools/Testing/run_tests.sh "LevelOneBestBotTests.BestBot_BeatsLevelTwo" l2-stun-shrapnel
```

Then add its kills and time as a line in `calibrate.py`'s `OBS` and refit.

**Known limits (2026-11-27):**
- The Mammoth is not modelled yet.
- With only Slingers on level 2, the model kills about 30% fewer than the bot.
- The level 2 bot snapshot with Extra Slinger ×3 showed no gain. A direct test (`TowerFrameRateTests.Slingers_ExtraCrewThrowsMore`) shows ×2.5 throws and kills, so the game works and that bot run is kept out of the fit.
- The user's real run (Cave + Stun + Heavy Spear, 19 tries) comes out as over 40 here: the model undervalues a half-upgraded Heavy Spear.
