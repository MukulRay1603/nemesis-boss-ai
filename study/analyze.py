"""Player study analysis (docs/PLAYER_STUDY.md).

Reads events from a SQLite file (study/local_server.mjs) or a JSON export of the D1 table
(npx wrangler d1 execute nemesis-study --remote --json --command "SELECT * FROM events" > events.json)
and prints, per boss arm: players, fights, boss win rate with a 95% interval, and the survey means.

The interval is a player-level bootstrap: fights by the same player are correlated, so players,
not fights, are resampled. Test events (forced=1) are left out.

    python study/analyze.py study/local.db
    python study/analyze.py events.json
"""
import json
import random
import sqlite3
import sys
from collections import defaultdict


def load(path):
    if path.endswith(".json"):
        data = json.load(open(path, encoding="utf-8"))
        rows = data[0]["results"] if isinstance(data, list) and data and "results" in data[0] else data
    else:
        con = sqlite3.connect(path)
        con.row_factory = sqlite3.Row
        rows = [dict(r) for r in con.execute("SELECT * FROM events")]
    return [json.loads(r["payload"]) for r in rows if not r.get("forced")]


def boot_ci(by_player, n=2000, seed=0):
    rng = random.Random(seed)
    players = list(by_player)
    rates = []
    for _ in range(n):
        pick = [by_player[rng.choice(players)] for _ in players]
        f = sum(len(p) for p in pick)
        rates.append(sum(sum(p) for p in pick) / f if f else 0.0)
    rates.sort()
    return rates[int(0.025 * n)], rates[int(0.975 * n) - 1]


def main(path):
    events = load(path)
    fights = defaultdict(lambda: defaultdict(list))   # arm -> sid -> [1 if boss won]
    survey = defaultdict(lambda: {"fair": [], "again": []})
    for e in events:
        if e["kind"] == "fight":
            fights[e["arm"]][e["sid"]].append(1 if e["outcome"] == "BOSS_WIN" else 0)
        elif e["kind"] == "survey":
            for k in ("fair", "again"):
                if e[k] > 0:
                    survey[e["arm"]][k].append(e[k])
    print(f"{'arm':5} {'players':>7} {'fights':>6} {'boss win':>8}  {'95% (player bootstrap)':>22}  {'fair':>5} {'again':>5}")
    for arm in sorted(set(fights) | set(survey)):
        bp = fights[arm]
        nf = sum(len(v) for v in bp.values())
        wins = sum(sum(v) for v in bp.values())
        lo, hi = boot_ci(bp) if bp else (0, 0)
        fair = survey[arm]["fair"]; again = survey[arm]["again"]
        avg = lambda xs: f"{sum(xs) / len(xs):.2f}" if xs else "-"
        rate = f"{wins / nf:.0%}" if nf else "-"
        print(f"{arm:5} {len(bp):>7} {nf:>6} {rate:>8}  {lo:>10.0%} to {hi:<9.0%}  {avg(fair):>5} {avg(again):>5}")


if __name__ == "__main__":
    main(sys.argv[1] if len(sys.argv) > 1 else "study/local.db")
