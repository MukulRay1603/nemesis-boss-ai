"""
Progress of a train_league.py run: time bar, ETA, latest win rates and the boss's special share.

    python training/league_status.py               # league_v6
    python training/league_status.py league_v6
"""

import csv
import datetime
import json
import os
import sys

REPO = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))


def main():
    run = sys.argv[1] if len(sys.argv) > 1 else "league_v6"
    out = os.path.join(REPO, "results", run)
    cfg_path, log_path = os.path.join(out, "config.json"), os.path.join(out, "log.csv")
    if not os.path.exists(cfg_path):
        print(f"{run}: not started")
        return
    cfg = json.load(open(cfg_path))
    started = datetime.datetime.fromtimestamp(os.path.getmtime(cfg_path))
    total_min = cfg["max_hours"] * 60
    end_path = os.path.join(out, "run_end.json")
    rows = list(csv.DictReader(open(log_path))) if os.path.exists(log_path) else []

    if os.path.exists(end_path):
        end = json.load(open(end_path))
        done_min, state = end["minutes"], f"finished: {end['stop_reason']}"
    else:
        done_min = (datetime.datetime.now() - started).total_seconds() / 60
        state = "running"
    frac = max(0.0, min(1.0, done_min / total_min))
    bar = "#" * round(frac * 30) + "-" * (30 - round(frac * 30))
    print(f"{run}  [{bar}] {frac * 100:4.0f}%  {done_min:5.1f} / {total_min:.0f} min  ({state})")
    if state == "running":
        eta = started + datetime.timedelta(minutes=total_min)
        print(f"started {started:%H:%M}, ETA {eta:%H:%M} (plus about 1 min to save)")
    if rows:
        r = rows[-1]
        print(f"update {r['update']}, {int(r['rounds']):,} rounds, hunter pool {r['pool']}")
        print(f"vs current hunter: boss {r['boss_win_vs_current']}  hunter {r['hunter_win_vs_current']}  "
              f"timeout {r['timeout_vs_current']}   |   vs scripted bot: boss {r['boss_win_vs_scripted']}")
        print(f"boss special share {r['boss_special_share']}   hunter attack {r['hunter_attack_share']}  "
              f"dash {r['hunter_dash_share']}")
        if "hunter_win_vs_easy" in r:
            print(f"hunter wins vs easy boss {r['hunter_win_vs_easy']} (easy share {r['p_easy']})   "
                  f"free RAM {r['free_gb']} GB, trainer {r['trainer_gb']} GB, instances {r['instances_gb']} GB")
        if len(rows) >= 10:
            first = rows[: len(rows) // 10 or 1]
            avg = lambda rs, k: sum(float(x[k]) for x in rs if x[k] != "nan") / max(1, sum(1 for x in rs if x[k] != "nan"))
            last = rows[-(len(rows) // 10 or 1):]
            print(f"trend (first vs last 10% of updates): boss special {avg(first, 'boss_special_share'):.2f} -> "
                  f"{avg(last, 'boss_special_share'):.2f}, hunter wins {avg(first, 'hunter_win_vs_current'):.2f} -> "
                  f"{avg(last, 'hunter_win_vs_current'):.2f}")


if __name__ == "__main__":
    main()
