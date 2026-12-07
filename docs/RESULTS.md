# Measured results

Only measured numbers. Each row says how it was measured and where the raw data is. Re-measurements are added as new rows with their date; old rows are not edited.

Hardware for all rows unless noted: Intel i9-10900K (10 cores / 20 threads), RTX 3080 10 GB, 32 GB RAM, Windows 11. Unity 2022.3.62f3, Sentis 1.2.0-exp.2.

## Win rates (Unity build, headless)

Method: `EvalRunner` (`-nemesisEval`) in the Windows player, `-batchmode -nographics`, Sentis CPU backend, time scale 100, fights capped at 90 s, opponent is the scripted `PlayerController` bot. Seeds 1, 2, 3 x 200 episodes = 600 fights per row. 95% Wilson intervals. Summaries via `eval/summarize_unity_eval.py` or `eval/update_results.py`.

### Before the bug fixes (2026-11-23, build at 73c12f6), default bot only. Data: `eval/unity_pre_fix/`

| Boss | Fights | Boss wins | Player wins | Timeouts | Boss win rate (95% CI) | Mean fight |
|---|---|---|---|---|---|---|
| v3 PPO policy | 600 | 510 | 0 | 90 | 85.0% (81.9 to 87.6) | 74.3 s |
| Same body, always attack | 600 | 496 | 0 | 104 | 82.7% (79.4 to 85.5) | 76.5 s |
| Same body, uniform random | 600 | 598 | 0 | 2 | 99.7% (98.8 to 99.9) | 55.3 s |
| FSM boss, 8 damage (scene default then) | 600 | 600 | 0 | 0 | 100.0% (99.4 to 100.0) | 19.6 s |
| FSM boss, 10 damage | 600 | 600 | 0 | 0 | 100.0% (99.4 to 100.0) | 15.3 s |

v3 action mix (default bot): attack 88.2 to 89.5%, dodge 5.6 to 6.4%, special 2.1 to 2.8%, idle 2.6 to 2.8% (per seed). Boss hit rate per swing 23.8%.

### After the bug fixes (2026-11-23, build at b775261), both opponents. Data: `eval/unity/`

"Hard" bot = default bot with move speed x1.3, attack cooldown x0.75, preferred gap x1.2, retreat speed x1.2 (`EvalRunner.ApplyHardPlayer`).

| Boss | vs default bot | vs hard bot |
|---|---|---|
| v3 PPO policy | 85.0% (81.9 to 87.6), 74.3 s | 82.3% (79.1 to 85.2), 77.9 s, 1 player win |
| Same body, always attack | 82.7% (79.4 to 85.5), 76.5 s | 86.7% (83.7 to 89.2), 76.7 s, 2 player wins |
| Same body, uniform random | 99.7% (98.8 to 99.9), 55.3 s | 70.2% (66.4 to 73.7), 76.9 s |
| FSM boss, 10 damage | 100.0% (99.4 to 100.0), 15.3 s | 100.0% (99.4 to 100.0), 16.6 s |

Every non-win is a timeout except where player wins are listed.

### v4: retrained in the shipped game (2026-11-24, eval finished 05:20). Data: `eval/unity/v4_*`, model `results/ppo_v4/`

Training: custom PPO, 12 instances, 1,327,104 decisions in 75 min (time cap), 14 inputs, randomised opponent.

| Boss | vs default bot | vs hard bot |
|---|---|---|
| v4 PPO policy | 100.0% (99.4 to 100.0), 27 s avg | 100.0% (99.4 to 100.0), 27 s avg |

Action mix: default bot idle 0.0 to 0.2%, attack 0.0%, dodge 12.6 to 13.2%, special 86.8 to 87.2%; hard bot dodge 6.3 to 6.6%, special 93.4 to 93.6% (per seed).

Reading: v4 beats every baseline in the same boss body and finishes fights 2.7x faster than v3, but by a degenerate strategy: special whenever stamina allows (20 damage, longer lunge, 20 stamina which refills in 5 s), dodge while waiting, never the normal attack. RL exposed that the special attack is dominant, which is a game balance finding (see D-019).

### v5: adaptive, 18 inputs (2026-11-24, eval finished 06:37). Data: `eval/unity/v5_*`, model `results/ppo_v5/`

Training: same setup as v4 plus the 4 opponent-profile inputs (PlayerProfile: aggression, evasion, range, pressure), 1,419,264 decisions in 75 min (time cap).

| Boss | vs default bot | vs hard bot |
|---|---|---|
| v5 PPO policy | 100.0% (99.4 to 100.0), 26.7 s avg (seeds 26.46 / 27.06 / 26.54) | 100.0% (99.4 to 100.0), 27.8 s avg (27.78 / 28.28 / 27.20) |

Action mix: default bot idle 0.0 to 0.2%, attack 0.0 to 0.1%, dodge 12.9 to 13.6%, special 86.2 to 86.9%; hard bot dodge 6.8 to 7.3%, special 92.5 to 93.2% (per seed).

Reading: same strategy as v4. The profile inputs did not produce visible adaptation against these two bots; the special-attack imbalance (D-019) dominates. A fair test of adaptation needs the balance fixed first and opponents with clearly different styles.

## Inference time per decision

Method: stopwatch around tensor setup, `Execute` and readback in `BossAgent.QueryPolicy`, every decision, first 10 skipped.

| Date | Setup | n | mean | p50 | p95 | p99 |
|---|---|---|---|---|---|---|
| 2026-11-23 | v3, Sentis CPU, headless, 8 eval processes in parallel, seed 1 | 8,204 | 0.379 ms | 0.345 ms | 0.581 ms | 0.923 ms |
| 2026-11-23 | same, seed 2 | 8,445 | 0.377 ms | 0.345 ms | 0.585 ms | 0.871 ms |
| 2026-11-23 | same, seed 3 | 8,236 | 0.377 ms | 0.345 ms | 0.584 ms | 0.871 ms |
| 2026-11-23 | v3, Sentis GPUCompute, windowed 1080p, GPU shared with another workload | 19 | 1.90 ms | 1.45 ms | 3.58 ms | 3.58 ms |
| 2026-11-23 | PPO export (smoke model), Sentis CPU, headless, 5 episodes | 230 | 0.20 ms | 0.19 ms | 0.30 ms | 0.39 ms |
| 2026-11-23 | 18-input export (v5 smoke), Sentis CPU, headless, 5 episodes | 220 | 0.47 ms | 0.38 ms | 0.93 ms | 1.43 ms |

| 2026-11-24 | v4, Sentis CPU, headless, overnight eval (3 seeds x 2 bots) | 17,917 | 0.61 to 0.64 ms | 0.44 to 0.45 ms | 1.38 to 1.51 ms | 3.4 to 4.0 ms |
| 2026-11-24 | v5 (18 inputs), same | 17,960 | 0.27 to 0.28 ms | 0.26 ms | 0.37 to 0.38 ms | 0.46 to 0.51 ms |

The GPUCompute row is a small sample on a shared GPU; treat it as indicative only. The v4 and v5 rows are per-seed ranges from the overnight log; the two networks differ only in input size (14 vs 18), so the v4/v5 gap most likely comes from machine load at the time, not the model. Not investigated.

## Frame time

Not measured cleanly yet. The only attempt (2026-11-23, windowed 1080p, before the visual overhaul) ran while another workload held the GPU at 50 to 96% utilisation, so it is not reported. Command to measure: see README.

## Determinism

Seeded runs (`-seed N`, which seeds the bot, the FSM boss and the policy's sampling) give byte-identical episode CSVs:
- across repeated runs and across time scales 25 and 100 (2026-11-23)
- with every visual layer enabled in the 1080p recording run (seed 21: BOSS_WIN at 74.84 s, 80 HP left, both headless and recorded)
- after every code change since: first 20 episodes of v3 seed 1 hash `8b46d492f4f490addfa5e10552b99c6a`, last re-checked 2026-11-24 03:46

## Co-training run league_v6 (2026-11-26, stopped early, not a shippable model)

Boss started from v5, hunter from scratch, 12 instances, planned 3 h. The memory guard stopped it after 19.8 min (422 updates, 216,506 rounds, 3,763 fights); see "Memory" below. In-training numbers from `results/league_v6/log.csv`, sampled policies, not a seeded evaluation.

| | Updates 1 to 20 | Updates 100 to 422 |
|---|---|---|
| Boss wins vs current hunter | 45.6% | 1.6% |
| Hunter wins vs current boss | 0% | 0% |
| Timeouts vs current hunter | 54.3% | 98.4% (100% over the last 50 updates) |
| Boss wins vs scripted bot | 100% | 100% |
| Boss special share | 26.0% | 86.8% |
| Hunter attack / dash share | 8.8% / 14.5% | 9.9% / 16.4% |

Reading: the hunter never won a fight. Within about 30 s of training it learned to survive to the 90 s timeout instead, because its reward ranks a timeout (-0.25) well above a loss (-1). The boss could not catch a hunter that only runs, and went back to the special attack. This is a reward-design flaw in the hunter, not a result about the boss (D-021).

Memory: free RAM fell from about 12.7 GB to 2.8 GB and commit rose to 44.1 GB between minute 15 and 17, while the guard was stopping instances (12 to 4). Killing instances did not free memory, so the growth was elsewhere; the run had no per-process memory data. The trainer now logs free RAM, commit, its own and the instances' memory every update.

## Co-training run league_v7 (2026-11-26, hunter timeout = loss, stopped at 10.8 min)

Same setup as league_v6 but 10 instances and a hunter timeout reward of -1. 227 updates, 116,691 rounds, 2,125 fights, in-training numbers from `results/league_v7/log.csv`.

| | First 20 updates | Last 30 updates |
|---|---|---|
| Boss wins vs current hunter | 71% | 1% |
| Hunter wins vs current boss | 0% | 0% |
| Timeouts vs current hunter | 29% | 99% |
| Boss wins vs scripted bot | 100% | 100% |
| Boss special share | 47% | 97% |

Memory with 10 instances: lowest free RAM 13.1 GB, highest commit 31.5 GB, trainer 1.26 GB, instances 1.85 GB in total.

## Stall-fix test, league_test_fix (2026-11-26, 15 min, 10 instances)

Changes from league_v7, all in the trainer: the hunter's reward is computed from its own observations, with boss HP removed weighted x3 (boss 300 HP, hunter 100 HP, so an even trade scores 0); a timeout counts as a loss; a 0.003 cost per hunter decision; an untrained "easy" boss in 30% of fights at the start, falling to 5% over 300 updates. 293 updates, 150,016 rounds, 4,150 fights, in-training numbers from `results/league_test_fix/log.csv`.

| Updates (minutes) | Boss wins vs current hunter | Hunter wins | Timeouts | Hunter wins vs easy boss | Boss special share | Boss dodge share |
|---|---|---|---|---|---|---|
| 1 to 60 (0 to 2.8) | 85% | 0% | 15% | 0% | 74% | 19% |
| 61 to 120 (2.8 to 5.7) | 67% | 26% | 7% | 17% | 84% | 15% |
| 121 to 180 (5.8 to 8.9) | 1% | 99% | 0% | 95% | 76% | 24% |
| 181 to 240 (9.0 to 12.2) | 10% | 90% | 0% | 100% | 75% | 21% |
| 241 to 293 (12.2 to 15.1) | 2% | 98% | 0% | 99% | 71% | 22% |

Reading: the stall is gone (timeouts 0% from minute 6). The hunter learned to beat the v5 boss in about 6 minutes, which says a learning opponent can punish the special-attack strategy. The boss has not caught up in 15 minutes: it receives about 15% as many training samples as the hunter (it decides at each Idle, the hunter every 0.2 s), so it adapts much more slowly. The boss still beats the scripted bot 100%. What the hunter actually does has not been watched yet (needs the in-game hunter brain).

Memory: lowest free RAM 13.1 GB, highest commit 31.1 GB, trainer 1.27 GB, instances 1.85 GB in total.


> **Correction (2026-11-29).** In the in-game evals from here to the league_test_notimer section, rows labelled "v5 (shipped)" were run without `-bossModel`, so the build used its default `Assets/Models/BossAgent.onnx`, which was still the original **v3** policy (same file as `results/boss_v3/BossAgent.onnx`). Those rows are relabelled v3 below. The training runs did start from the real v5 (`--boss-init results/ppo_v5/agent.pt`). Real v5 in-game numbers are in the league_v9 section.

## Watching the league_test_fix hunter in the game (2026-11-27, build at 0b9986b). Data: `results/league_test_fix/eval/`
Method: `EvalRunner -nemesisEval 200 -seed 1 -timeScale 100 -sentis cpu`, Windows player, one instance. The RL hunter runs in the game through `HunterBrain` (`-hunterBrain HunterAgent`), with the same observations, moves and decision rate as in training. "Boss hits" counts specials and attacks that reached the hunter, including ones the dash i-frames cancelled.

| Boss | Hunter | Fights | Boss wins | Hunter wins | Timeouts | Mean fight (s) | Hunter HP left | Boss swings | Boss hits | Boss special share |
|---|---|---|---|---|---|---|---|---|---|---|
| league_test_fix | scripted bot | 200 | 200 | 0 | 0 | 22.6 | 0.0 | 2,239 | 1,000 | 81% |
| league_test_fix | RL hunter | 200 | 0 | 200 | 0 | 33.0 | 94.4 | 3,042 | 2,817 | 100% of attacks |
| v3 (build default; labelled v5 until 2026-11-29) | RL hunter | 200 | 0 | 200 | 0 | 33.9 | 81.5 | 3,834 | 3,343 | 0% (all basic attacks) |

What the hunter does: about 19% attacks, 13 to 15% dashes, almost all of them dash-left (action 11). Against the league boss, 2,817 specials reached it, 20 damage each, yet it lost only 5.6 HP per fight on average, so about 98% of them landed inside the dash's 0.2 s of invulnerability. Against v3 (labelled v5 at the time) it lost 18.5 HP per fight from 3,343 basic attacks of 10 damage (about 89% cancelled).

Why it can do this: the hunter observes the exact time left in the boss's telegraph (0.45 s) and decides every 0.2 s, so it can dash on the last decision before the hit. The boss does not observe whether the hunter's dash is ready (0.8 s cooldown), so it cannot learn to bait the dash and strike after it. This uses a real game mechanic, not a bug, but with timing a human does not have. Not yet watched on video: recording needs the GPU, which another job held.

Same hunter with the reaction delay (2026-11-27, build at 82f3cbc, `-hunterLag 8-15`: what it sees of the boss is 0.16 to 0.30 s old). This hunter was trained without the delay, so this measures how much its wins depended on exact timing, not how a hunter trained with the delay would do.

| Boss | Hunter | Fights | Boss wins | Hunter wins | Timeouts | Mean fight (s) | Boss HP left | Boss swings | Boss hits |
|---|---|---|---|---|---|---|---|---|---|
| league_test_fix | RL hunter, delay | 200 | 200 | 0 | 0 | 11.7 | 223.0 | 1,242 | 1,038 |
| v3 (build default; labelled v5 until 2026-11-29) | RL hunter, delay | 200 | 200 | 0 | 0 | 22.6 | 122.6 | 2,444 | 2,103 |

With the delay, 1,038 specials hit for 20 each over 200 fights, about 104 damage per fight, so nearly every one that reached it landed (it has 100 HP). Its dash share barely changed (16.7% vs 13.3%). The 400-0 record came from the exact telegraph timer.

## Both fair-dodge fixes, league_test_dash (2026-11-27, 18:33, 10 instances, stopped at 3.0 min for Ray's game). Data: `results/league_test_dash/`
Hunter reaction delay 0.16 to 0.30 s; boss with 20 inputs (dash ready, invulnerable), warm-started from v5; boss minibatch 256 in equal chunks. Partial: 3 of the planned 15 minutes, so this shows the run is stable, not where it goes.

| Minutes | Boss wins vs current hunter | Hunter wins | Timeouts | Boss vs scripted bot | Boss special share | Hunter vs easy boss |
|---|---|---|---|---|---|---|
| 0.1 to 1.0 | 36% | 0% | 64% | 100% | 21% | 0% |
| 1.0 to 2.0 | 43% | 0% | 57% | 100% | 64% | 0% |
| 2.0 to 3.0 | 75% | 0% | 25% | 100% | 65% | 0% |

No NaN (the first attempt crashed at 1.8 min, see BUILD_NOTES). Boss samples per update 290 to 490, hunter about 4,000. In league_test_fix the hunter's first wins came between minutes 3 and 6, so 0 wins at 3 minutes is not yet a stall. Memory: free RAM 14.9 GB at the lowest, commit 30.9 GB at most, trainer 1.26 GB, all 10 instances 1.86 GB.

## Both fair-dodge fixes, full 15 min test, league_test_dash2 (2026-11-27, 10 instances, Tinker's overnight slot). Data: `results/league_test_dash2/`
Same setup as league_test_dash above, run to its full 15 minutes: 275 updates, 140,800 rounds, stopped by the time limit.

Training log, wins weighted by fights in each minute:

| Minutes | Boss wins vs current hunter | Hunter wins | Timeouts | Boss special share |
|---|---|---|---|---|
| 0 to 1 | 72% | 0% | 28% | 26% |
| 1 to 2 | 27% | 0% | 73% | 34% |
| 2 to 3 | 45% | 0% | 55% | 69% |
| 3 to 4 | 88% | 0% | 12% | 66% |
| 4 to 5 | 98% | 0% | 2% | 63% |
| 5 to 6 | 100% | 0% | 0% | 69% |
| 6 to 7 | 94% | 6% | 0% | 70% |
| 7 to 8 | 78% | 22% | 0% | 71% |
| 8 to 9 | 46% | 54% | 0% | 66% |
| 9 to 10 | 10% | 90% | 0% | 65% |
| 10 to 15 | 5% to 10% | 90% to 95% | 0% | 48% to 59% |

The boss beat the scripted bot 100% in every minute that had bot fights. Boss samples per update 152 to 797, boss KL at most 0.054. Memory: free RAM 10.7 GB at the lowest, commit 40.1 GB at most (Rogue's GPU render ran at the same time), trainer 1.27 GB, all 10 instances 1.86 GB.

In-game evals of the exported models (Windows build, 200 fights each, seed 1, Sentis CPU). "Delay" is the 0.16 to 0.30 s reaction delay, on by default:

| Boss | Hunter | Fights | Boss wins | Hunter wins | Timeouts | Mean fight (s) | Boss swings | Boss hits | Hunter dash share |
|---|---|---|---|---|---|---|---|---|---|
| league_test_dash2 | Scripted bot | 200 | 200 | 0 | 0 | 22.5 | 2,229 | 1,000 | n/a |
| league_test_dash2 | league_test_dash2 hunter, delay | 200 | 20 | 180 | 0 | 33.0 | 2,531 | 2,213 | 7.8% |
| league_test_dash2 | league_test_dash2 hunter, no delay | 200 | 199 | 1 | 0 | 13.0 | 1,336 | 1,044 | 10.8% |
| league_test_dash2 | league_test_fix hunter (old), delay | 200 | 200 | 0 | 0 | 12.4 | 1,338 | 1,063 | 16.3% |
| v3 (build default; labelled v5 until 2026-11-29) | league_test_dash2 hunter, delay | 200 | 100 | 100 | 0 | 32.2 | 3,584 | 3,141 | 11.3% |

What this shows:
- Correction (2026-11-28): an earlier version of this line said the boss "landed 87% of its swings" and that the hunter does not win by dodging. That was wrong. `boss_hits` counts every hit that connects, including those that dash i-frames cancel (`PlayerController.TakeDamage` returns early while invulnerable), so it is not damage. Damage actually taken was 48.0 HP per fight over 11.1 connecting hits, and each hit is at least 10, so at most 43% of them dealt damage: the hunter cancelled at least 57% with dash i-frames, even with the delay.
- With the delay turned off, the same hunter loses 199 of 200. It learned its timing against the delayed view, so the delay is now part of how it plays, not a handicap it gets around.
- Against the default boss in the build (v3, labelled v5 at the time) it wins half its fights. v3 answered it almost only with plain attacks (3,578 of 3,621 actions), the new boss mostly with specials and dodges.
- 15 minutes is short. The hunter led for the last 6 minutes, so a longer run is needed to see whether the boss answers back.

## 3 hour league run with both fair-dodge fixes, league_v8 (2026-11-28, 05:52 to 08:52, 10 instances, Ray: "Run 3 hours ok", slot from Tinker). Data: `results/league_v8/`
Same setup as league_test_dash2, from the v5 boss: 3,577 updates, 1,831,424 rounds, stopped by the time limit. No crash, all 10 instances stayed up.

| Minutes | Boss wins vs current hunter | Hunter wins | Timeouts | Boss special share | Hunter dash share |
|---|---|---|---|---|---|
| 0 to 30 | 29% | 69% | 2% | 56% | 10.0% |
| 30 to 60 | 19% | 81% | 0% | 41% | 8.7% |
| 60 to 90 | 13% | 87% | 0% | 46% | 9.3% |
| 90 to 120 | 27% | 73% | 0% | 43% | 10.1% |
| 120 to 150 | 21% | 79% | 0% | 39% | 10.2% |
| 150 to 180 | 17% | 83% | 0% | 49% | 10.4% |

Boss vs scripted bot: 100% in every update that had bot fights. Memory: free RAM 14.4 GB at the lowest, commit 32.1 GB at most, trainer 1.27 GB, all 10 instances 1.86 GB.

In-game evals (200 fights each, seed 1, Sentis CPU, delay on unless noted). "Damage share" = damage the hunter took / (connecting hits x 10); each hit does 10 or 20, so this is an upper bound on the share of connecting hits that dealt damage:

| Boss | Hunter | Boss wins | Hunter wins | Timeouts | Mean fight (s) | Damage taken per fight | Connecting hits per fight | Damage share at most |
|---|---|---|---|---|---|---|---|---|
| v8 | Scripted bot | 200 | 0 | 0 | 26.4 | 100.0 | 5.0 | n/a (no i-frames) |
| v8 | v8 hunter | 6 | 194 | 0 | 32.3 | 11.6 | 16.8 | 7% |
| v8 | v8 hunter, no delay | 200 | 0 | 0 | 15.4 | 100.0 | 7.3 | n/a |
| v8 | league_test_dash2 hunter | 93 | 107 | 0 | 28.6 | 79.3 | 12.9 | 61% |
| league_test_dash2 | v8 hunter | 20 | 180 | 0 | 30.3 | 39.5 | 11.9 | 33% |
| v3 (build default; labelled v5 until 2026-11-29) | v8 hunter | 1 | 199 | 0 | 32.8 | 9.6 | 17.2 | 6% |
| league_test_dash2 | league_test_dash2 hunter | 20 | 180 | 0 | 33.0 | 48.0 | 11.1 | 43% |
| v3 (build default; labelled v5 until 2026-11-29) | league_test_dash2 hunter | 100 | 100 | 0 | 32.2 | 88.4 | 15.7 | 56% |

What this shows:
- The dodge exploit is back, with the delay on. The v8 hunter cancels at least 93% of the boss's connecting hits with dash i-frames (7% at most deal damage) and beats every boss: v8 194/200, v3 (labelled v5 at the time) 199/200. Its dash share is only about 10%, so the dashes are timed, not spammed.
- The delay did not stop it, it only shifted the timing. With the delay off the same hunter loses 200/200. A random 0.16 to 0.30 s lag still leaves the telegraph timer (input 12, state time left) exact to within 0.14 s, and the i-frames last 0.2 s, so a fixed dash timing works for every lag in the range.
- The boss did improve: against the league_test_dash2 hunter it wins 93/200, where the league_test_dash2 boss won 20/200. It still beats the scripted bot 200/200.
- The boss gets dash ready and invulnerable as inputs, but has no move that beats a timed dash (a delayed or feinted swing), so seeing the dash does not help it.
- Next step is Ray's call (D-004), see D-023 in DECISIONS.md.
## Telegraph timer hidden from the hunter, league_test_notimer (2026-11-28, 22:45, 15 min, 10 instances, D-023, slot from Tinker). Data: `results/league_test_notimer/`
Same setup as league_test_dash2 (from v5, 0.16 to 0.30 s delay, boss with 20 inputs), with the hunter's input 12 (time left in the boss's state) set to 0. 269 updates, 137,728 rounds, stopped by the time limit, no crash.

| Minutes | Boss wins vs current hunter | Hunter wins | Timeouts | Boss special share | Hunter dash share |
|---|---|---|---|---|---|
| 0 to 1 | 73% | 0% | 27% | 33% | 14.3% |
| 1 to 5 | 54% to 90% | 0% | 10% to 46% | 76% to 87% | 15.6% to 16.9% |
| 5 to 6 | 97% | 3% | 0% | 78% | 13.7% |
| 6 to 15 | 65% to 73% | 27% to 35% | 0% | 77% to 80% | 10.0% to 11.0% |

For comparison, league_test_dash2 (timer visible) had the hunter at 90% to 95% from minute 9. Memory: free RAM 13.2 GB at the lowest, commit 33.7 GB at most (Rogue exporting Shorts on the GPU at the same time), trainer 1.27 GB, all 10 instances 1.86 GB.

In-game evals (200 fights each, seed 1, Sentis CPU, delay on and timer hidden unless noted). Each connecting hit does 10 (attack) or 20 (special), so the share of connecting hits that dealt damage lies between damage taken / (hits x 20) and damage taken / (hits x 10):

| Boss | Hunter | Boss wins | Hunter wins | Timeouts | Mean fight (s) | Damage taken per fight | Connecting hits per fight | Hits that dealt damage |
|---|---|---|---|---|---|---|---|---|
| notimer | Scripted bot | 200 | 0 | 0 | 27.5 | 100.0 | 5.0 | all (no i-frames) |
| notimer | notimer hunter | 139 | 61 | 0 | 27.0 | 90.2 | 10.0 | 45% to 90% |
| notimer | notimer hunter, no delay | 200 | 0 | 0 | 15.5 | 100.0 | 5.1 | n/a |
| v3 (build default; labelled v5 until 2026-11-29) | notimer hunter | 130 | 70 | 0 | 35.1 | 91.8 | 15.4 | 30% to 60% |
| v8 | notimer hunter | 178 | 22 | 0 | 26.0 | 97.3 | 9.2 | 53% to 100% |
| v8 | v8 hunter (trained with the timer), timer now hidden | 175 | 25 | 0 | 22.2 | 97.1 | 11.1 | 44% to 87% |

For reference, the v8 hunter with the timer visible against the v8 boss: 194 hunter wins, 11.6 damage taken per fight, 7% of hits at most dealt damage.

What this shows:
- Hiding the timer removed the timed-dash exploit. The v8 hunter goes from 194 wins to 25 against the v8 boss once it cannot see the countdown, and the new hunter takes 90 damage per fight instead of 12.
- The new hunter still wins 30% of fights against its own boss and 35% against v5 (the shipped boss), with a dash share of about 11%, so it fights rather than stalls (no timeouts).
- The v8 boss, trained against the exploiting hunter, beats the new hunter 178/200, more than the new boss does (139). It is the stronger boss here, but it was trained against a hunter that no longer exists, so this needs a longer run before choosing.
- Without the delay the new hunter loses 200/200, as before: its timing is learned against the delayed view.
- 15 minutes only. A longer run would show where both sides settle.

## 3 hour league run with the timer hidden, league_v9 (2026-11-29, 04:03 to 07:03, 10 instances, Ray: "3 hour run is okay", slot from Tinker). Data: `results/league_v9/`
Same setup as league_test_notimer (from v5, 0.16 to 0.30 s delay, boss with 20 inputs, hunter's input 12 hidden): 3,556 updates, 1,820,672 rounds, stopped by the time limit. No crash, all 10 instances stayed up, no guard events.

| Minutes | Boss wins vs current hunter | Hunter wins | Timeouts | Boss special share | Hunter dash share |
|---|---|---|---|---|---|
| 0 to 30 | 56% | 38% | 6% | 76% | 11.3% |
| 30 to 60 | 37% | 63% | 0% | 75% | 9.7% |
| 60 to 90 | 61% | 39% | 0% | 73% | 9.9% |
| 90 to 120 | 61% | 39% | 0% | 73% | 10.0% |
| 120 to 150 | 43% | 57% | 0% | 73% | 9.8% |
| 150 to 180 | 35% | 65% | 0% | 74% | 9.8% |

The lead changed hands twice (the hunter pulled ahead around minute 22, the boss answered by minute 45, the hunter again from minute 120). Boss vs scripted bot: 100% in every update that had bot fights. Memory: free RAM 16.4 GB at the lowest, commit 28.7 GB at most, trainer 1.27 GB, all 10 instances 1.86 GB.

In-game cross-evals (Windows build, 200 fights each, seed 1, Sentis CPU, delay on, timer hidden). "v3" is the build's old default model; "v5" is the real v5 (`results/ppo_v5/BossAgent.onnx`, loaded with `-bossModel BossAgent_v5`). Hits that dealt damage: between damage taken / (hits x 20) and damage taken / (hits x 10).

| Boss | Opponent | Boss wins | Hunter wins | Timeouts | Mean fight (s) | Damage taken per fight | Connecting hits per fight | Hits that dealt damage | Boss special share |
|---|---|---|---|---|---|---|---|---|---|
| v3 | hard bot | 163 | 0 | 37 | 78.2 | 94.5 | 9.1 | 52% to 100% | 1% |
| v5 | hard bot | 200 | 0 | 0 | 27.8 | 100.0 | 5.0 | all | 93% |
| v8 | hard bot | 200 | 0 | 0 | 31.8 | 100.0 | 5.0 | all | 73% |
| notimer | hard bot | 200 | 0 | 0 | 26.6 | 100.0 | 5.0 | all | 98% |
| v9 | hard bot | 200 | 0 | 0 | 26.4 | 100.0 | 5.0 | all | 97% |
| v3 | notimer hunter | 130 | 70 | 0 | 35.1 | 91.8 | 15.4 | 30% to 60% | 0% |
| v5 | notimer hunter | 72 | 128 | 0 | 34.5 | 60.5 | 13.4 | 23% to 45% | 67% |
| v8 | notimer hunter | 178 | 22 | 0 | 26.0 | 97.3 | 9.2 | 53% to 100% | 47% |
| notimer | notimer hunter | 139 | 61 | 0 | 27.0 | 90.2 | 10.0 | 45% to 90% | 74% |
| v9 | notimer hunter | 193 | 7 | 0 | 23.3 | 99.2 | 8.9 | 56% to 100% | 77% |
| v3 | v9 hunter | 37 | 163 | 0 | 33.2 | 68.5 | 15.9 | 22% to 43% | 0% |
| v5 | v9 hunter | 19 | 181 | 0 | 32.3 | 30.4 | 13.5 | 11% to 23% | 75% |
| v8 | v9 hunter | 71 | 129 | 0 | 31.6 | 78.3 | 14.1 | 28% to 56% | 53% |
| notimer | v9 hunter | 3 | 197 | 0 | 33.2 | 22.6 | 14.0 | 8% to 16% | 76% |
| v9 | v9 hunter | 60 | 140 | 0 | 32.3 | 82.0 | 14.1 | 29% to 58% | 71% |
| v9 | scripted bot | 200 | 0 | 0 | 26.9 | 100.0 | 5.0 | all | 97% |
| v9 | v9 hunter, no delay | 200 | 0 | 0 | 12.9 | 100.0 | 5.0 | all | 100% |
| v9 | v8 hunter (trained with the timer) | 192 | 8 | 0 | 19.2 | 99.3 | 8.7 | 57% to 100% | 72% |

What this shows:
- The v9 hunter is the strongest learned hunter: it beats every boss. Against the bosses that hold it best (v8, v9) it still takes 78 to 82 damage per fight and wins with about 20 HP left, so the fights are close. Without the timer it dodges by reacting to the wind-up it sees, 0.16 to 0.30 s late, and cancels roughly half of the connecting hits; with the timer (league_v8) it cancelled over 93%.
- It dodges far better against bosses that open with specials from a distance (notimer, v5: 8% to 23% of hits dealt damage) than against v8, whose mix has more plain attacks (47% to 53% specials).
- The v8 and v9 bosses are about equally strong against the two learned hunters: v8 wins 71 + 178 of 400 (62%), v9 60 + 193 (63%). v8 uses its special for about half its actions against hunters and 73% against bots; v9 for 71% to 97%.
- The v9 hunter still needs the delay it was trained with: with it off, it loses 200 of 200.
- `v9hunter_vs_shipped` (the build's new default boss, v8, against the default hunter, v9) gives the same 200 results as `v9hunter_vs_v8boss`, as expected from the seeded runs.

## 3.1 special rule, league_v10 (2026-12-07, 3 h, 10 instances, D-019, CPU slot from Tinker, SPARK told). Data: `results/league_v10/`, `results/special31/`
New rule: the special costs 30 stamina when its wind-up starts, hit or miss, in every phase (before: 20, only on a hit, free in phase 3). Started from the v8 boss and the v9 hunter (`--boss-init`, `--hunter-init`), easy-boss share 5%: 3,180 updates, 1,628,160 rounds, stopped by the time limit. No crash, all 10 instances stayed up. Memory: free RAM 12.3 GB at the lowest, commit 31.3 GB at most, trainer 1.27 GB, all 10 instances 1.86 GB.

| Minutes | Boss wins vs current hunter | Hunter wins | Timeouts | Boss special share | Hunter dash share |
|---|---|---|---|---|---|
| 0 to 30 | 8% | 92% | 0% | 12% | 6.8% |
| 30 to 60 | 11% | 89% | 0% | 13% | 7.6% |
| 60 to 90 | 7% | 93% | 0% | 14% | 6.9% |
| 90 to 120 | 27% | 73% | 0% | 18% | 9.3% |
| 120 to 150 | 31% | 69% | 0% | 23% | 9.8% |
| 150 to 180 | 29% | 71% | 0% | 24% | 9.9% |

Boss vs scripted bot: 95% averaged over the updates that had bot fights (a few fights per update).

In-game cross-evals (Windows build, 200 fights each, seed 1, Sentis CPU, delay on, timer hidden, new rule unless marked). Columns as in the league_v9 table.

| Boss | Opponent | Boss wins | Hunter wins | Timeouts | Mean fight (s) | Damage taken per fight | Connecting hits per fight | Hits that dealt damage | Idle | Attack | Special |
|---|---|---|---|---|---|---|---|---|---|---|---|
| v8, old rule | v9 hunter | 71 | 129 | 0 | 31.6 | 78.3 | 14.1 | 28% to 56% | 29% | 18% | 53% |
| v8 | v9 hunter | 10 | 190 | 0 | 33.7 | 43.6 | 8.1 | 27% to 54% | 80% | 8% | 12% |
| v8 | notimer hunter | 43 | 157 | 0 | 36.4 | 69.0 | 7.0 | 49% to 99% | 81% | 7% | 12% |
| v8 | v10 hunter | 5 | 195 | 0 | 32.8 | 36.1 | 7.6 | 24% to 47% | 78% | 9% | 13% |
| v8 | hard bot | 36 | 0 | 164 | 87.9 | 61.4 | 3.1 | all | 89% | 3% | 8% |
| v8 | default bot | 200 | 0 | 0 | 46.0 | 100.0 | 5.0 | all | 82% | 6% | 11% |
| v10 | v9 hunter | 95 | 105 | 0 | 31.6 | 88.0 | 15.2 | 29% to 58% | 0% | 78% | 22% |
| v10 | notimer hunter | 182 | 18 | 0 | 31.3 | 98.5 | 13.3 | 37% to 74% | 0% | 82% | 18% |
| v10 | v10 hunter | 80 | 120 | 0 | 32.1 | 84.7 | 15.1 | 28% to 56% | 0% | 77% | 23% |
| v10 | hard bot | 200 | 0 | 0 | 49.7 | 100.0 | 6.4 | 78% to 100% | 0% | 68% | 32% |
| v10 | default bot | 200 | 0 | 0 | 39.0 | 100.0 | 6.2 | 81% to 100% | 0% | 66% | 34% |

No boss used dodge (0% in every row).

What this shows:
- The old rule let the boss use a free special: v8 relied on it. Charged at the wind-up, v8 waits for stamina about 80% of the time and loses to every learned hunter; against the hard bot most fights reach the 90 s limit.
- After 3 hours in the league, v10 never idles. It attacks normally while stamina refills and uses the special for 18% to 23% of its actions against hunters (v8 under the old rule: 53%). It wins more against the v9 hunter than v8 did under the old rule (95 vs 71 of 200).
- v10 needs about 6 hits to beat a scripted bot instead of 5, and fights against the bots take 39 to 50 s instead of about 32.
- The v10 hunter wins 120 of 200 against the v10 boss with about 15 HP left on average, and 195 of 200 against v8 under the new rule.
- These are single seeds. The review (`docs/REVIEW_3_1.md`, data in `results/review31/`) repeats the learned-hunter cells on 3 seeds: v10 wins 48% against the v9 hunter, 34% against the v10 hunter (seed 1's 80/200 was the high end; seeds 2 and 3 gave 67 and 55) and 92% against the notimer hunter. It also compares the 3.0 boss under its own rule, baselines, slowed hunters and hunters trained against each frozen boss for 30 minutes (`results/exploit_v8old/`, `results/exploit_v10/`).

## Training throughput (custom PPO over TCP, CPU)

| Date | Setup | Throughput |
|---|---|---|
| 2026-11-23 | 2 game instances, smoke test | 1,024 decisions in about 6 s |
| 2026-11-23 | 12 instances, dry run | 768 decisions, start to shutdown 9 s |
| 2026-11-24 | 12 instances, v4 overnight, first 11.5 min | 239,616 decisions (about 20,800 per minute) |
| 2026-11-24 | 12 instances, v4 full run (75 min cap) | 1,327,104 decisions (about 17,700 per minute) |
| 2026-11-24 | 12 instances, v5 full run (75 min cap) | 1,419,264 decisions (about 18,900 per minute) |
| 2026-11-26 | league_v6, 12 instances (4 at the end), boss and hunter | 216,506 rounds in 19.8 min; a round is one message (boss or hunter decision, or episode end) per live instance |

## Builds

| Date | Build | Size |
|---|---|---|
| 2026-11-23 | WebGL (gzip, decompression fallback) | about 14 MB (data 5.9 MB, wasm 8.6 MB) |

## Original project numbers (from its README / logs, not re-measured)

| Claim | Source | Status |
|---|---|---|
| ML-Agents final mean reward: boss_final1 16.66, boss_v3 14.93, curriculum01 5.53 | `results/*/run_logs` | From training logs, not re-measured |
| RLlib speedup 1.52x / 2.17x / 2.62x at 2 / 4 / 8 workers, 52k steps | `eval/rllib_benchmark.csv` | Real, but for the simplified gym env, not the shipped policy |
| Python eval: RL boss 0/200 wins | `eval/results.csv` | Superseded: the Python sim does not match the Unity game |
