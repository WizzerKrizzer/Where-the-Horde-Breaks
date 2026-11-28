import time
from sim import *
from tree import stats, maxed
import balance_calc as old
MAP = dict(wall="wall_unlock", stakes="wall_health", gatherers="essence_gatherers", stones="slingers_damage",
           slings="slingers_speed", cords="slingers_range", flint="rock_damage", hands="rock_cooldown", crew="slingers_crew")
def conv(d):
    r = {MAP[k]: v for k, v in d.items() if k in MAP}
    if d.get("towers"):
        r["slingers_unlock"] = 1; r["slingers_towers"] = d["towers"] - 1
    return r
m = Model()
t0 = time.time()
for ranks, kills in old.BOT_RUNS:
    res = [run(LEVEL1, stats(conv(ranks)), m, s) for s in range(4)]
    print(f"L1 bot {kills:4d} model {sum(r[2] for r in res)/4:6.1f} win {sum(r[0] for r in res)/4:.0%} {sum(r[3] for r in res)/4:5.1f}s")
print("L1 time", time.time() - t0)
t0 = time.time()
r = maxed(("slingers",))
res = [run(LEVEL2, stats(r), m, s) for s in range(2)]
print("L2 maxed slingers: bot 695 kills 59 s | model", [(x[0], x[2], round(x[3], 1)) for x in res], "time", time.time() - t0)
