#!/usr/bin/env bash
# In-game power per sigil: level 2 from the Smart bot's level 1 snapshot, 8 runs, kills per run.
cd "/c/Users/Svetoslav/Documents/Tower Defense Game"
export BOT_PROFILE=Smart FROM_SNAPSHOT=1 TARGET_ATTEMPTS=8
REP=${REP:-1}
while IFS='|' read -r label towers plan; do
  [ -z "$label" ] && continue
  for r in $(seq 1 $REP); do
    export BOT_ONLY_TOWERS="$towers" CAMPAIGN_SIGIL_PLAN="$plan"
    name="power-$label-$r"
    Tools/Testing/run_tests.sh "LevelOneBestBotTests.BestBot_BeatsLevelTwo" "$name" > /dev/null 2>&1
    echo "== $label $r: $(grep -o 'BOT level_02 run [0-9]*: [A-Za-z]* after [0-9,.]* s, kills [0-9]*' Logs/TestRuns/$(date +%F)/$name.log | sed 's/BOT level_02 //; s/ after [0-9,.]* s,//' | tr '\n' ';')"
  done
done <<LIST
${CONFIGS}
LIST
