# Review: 3.0 (v8, old special rule) vs 3.1 (v10, special costs stamina)

2026-12-07. Ray asked for a hard review of what ships before anything else changes. Everything below was measured in the Windows build, headless, 200 fights per run, seed given, Sentis CPU, hunter reaction delay 0.16 to 0.30 s unless marked. Data: `results/review31/`, `results/exploit_v8old/`, `results/exploit_v10/`. Each boss plays under its own rule: v8 with `-legacySpecial 1` (what 3.0 shipped), v10 with the 3.1 rule.

## Candidates

| Candidate | Boss | Special rule | Watch-mode hunter |
|---|---|---|---|
| A: 3.0 (Ray's Dec 4 pick, live on the portfolio) | league v8 | 20 stamina, only on a hit; free in phase 3 | v9 |
| B: 3.1 (pushed as f36f388) | league v10 | 30 stamina at the wind-up, hit or miss, every phase | v10 |
| Not candidates | v8 under the 3.1 rule without retraining (10/200 vs the v9 hunter, idles 80%); v9 boss (lost to v8 in the 3.0 review); same body with "always attack" or "random" (baselines below) | | |

## Results

Boss wins, with a 95% interval. Seeds 1 to 3 (600 fights) where marked, otherwise seed 1 (200).

| Opponent | A: v8, old rule | B: v10, new rule |
|---|---|---|
| v9 hunter (600) | 209 = 35% (31 to 39%) | 289 = 48% (44 to 52%) |
| v10 hunter (600) | 198 = 33% (29 to 37%) | 202 = 34% (30 to 38%) |
| notimer hunter (600) | 518 = 86% (83 to 89%) | 550 = 92% (89 to 94%) |
| hunter trained 30 min against this frozen boss (400, seeds 1 and 2) | 72 = 18% | 103 = 26% |
| hunter trained against the other boss (400) | 193 = 48% (vs the v10 exploiter) | 271 = 68% (vs the v8 exploiter) |
| v9 hunter, slowed to 0.30 to 0.50 s | 199 = 100% | 154 = 77% |
| v10 hunter, slowed to 0.30 to 0.50 s | 197 = 98% | 142 = 71% |
| hard scripted bot | 200 = 100% (fights 31.8 s) | 200 = 100% (49.7 s) |
| default scripted bot | 200 = 100% (26.4 s) | 200 = 100% (39.0 s) |

Same body, no policy (the rule makes no difference for "always attack", which never uses the special):

| Opponent | Always attack | Random, old rule | Random, new rule |
|---|---|---|---|
| v9 hunter | 32 = 16% | 22 = 11% | 14 = 7% |
| v10 hunter | 5 = 2% | 32 = 16% | 20 = 10% |

Move mix against the learned hunters (share of decisions, idle / attack / dodge / special, and how spread the mix is):

| Boss | Mix | Spread (bits, max 2) |
|---|---|---|
| A: v8, old rule | 26 to 34% / 18 to 19% / 0% / 46 to 55% | 1.4 to 1.5 |
| B: v10, new rule | 0% / 78 to 82% / 0% / 18 to 22% | 0.7 to 0.8 |

Seed spread: the same pairing varies by up to 25 wins in 200 between seeds (v10 vs the v10 hunter: 80, 67, 55). Single 200-fight numbers move by about 7 points.

Exploitability, training-time win rate of the hunter while it learns against the frozen boss (started from the notimer hunter, 10 instances, 30 min):

| Minutes | Hunter wins vs A | Hunter wins vs B |
|---|---|---|
| 0 to 5 | 30% | 26% |
| 10 to 15 | 70% | 67% |
| 25 to 30 | 84% | 74% |

## The case for B (3.1)

1. Against every learned hunter it is at least as strong as A: better against the v9 hunter (48% vs 35%, intervals do not overlap) and the notimer hunter (92% vs 86%), level against the v10 hunter (34% vs 33%).
2. It is harder to exploit. A hunter trained only against it for 30 minutes beats it 74% of the time (in-game: boss keeps 26%); against A the same training reaches 84% (boss keeps 18%), and the hunter ends with about 42 HP on average against A vs about 21 against B.
3. It is fairer to slower players. With the hunter's reaction slowed to 0.30 to 0.50 s, closer to a person's, A wins 98 to 100% of fights; B wins 71 to 77%. Under the old rule a free, missable special means a player who reacts late almost never wins.
4. The rule itself was a defect: a missed special was free and phase 3 skipped the stamina check. B fixes the rule; A depends on it (A's special share is 46 to 55%).
5. The policy is doing real work: B beats "always attack" by 32 points against the v9 hunter (48% vs 16%) and random by 41 points.

## Attacks on that case

- **Overfitting to its training partner.** B was trained against the v10 hunter's lineage, and that hunter is the one it does worst against (34%). A and B are level there. Against hunters B never trained with (notimer, the exploiters) B holds up as well or better than A. Survives.
- **Too few fights.** The headline v10 numbers in the 3.1 docs (95/200, 80/200) were single seeds; 80/200 was the high end (pooled 34%). The v9-hunter gap (48% vs 35%) holds across three seeds with non-overlapping intervals. The v10-hunter cell is a tie, not a win. Survives, with the docs corrected.
- **"The nerf only moved the numbers."** Partly true. Special spam became normal-attack spam: B uses two moves (attack 78 to 82%, special 18 to 22%) and never idles or dodges, so its mix is narrower than A's (0.7 vs 1.4 bits). The 3.1 docs implied more variety; that claim does not hold and is corrected. What did change: B is not "always attack" (that wins 16%), it times its specials, and it is more beatable by slow opponents. Survives on strength and fairness; fails on variety.
- **Neither boss dodges.** Both use the dodge action under 1% of the time. Not a difference between A and B; a known limit.
- **Both are exploitable.** A hunter trained against either frozen boss for 30 minutes beats it about three times in four. B is somewhat harder to exploit, not robust. Survives only as "less exploitable".
- **Player feel.** Not tested with people. The slowed hunter is a proxy: its policy was trained with a shorter delay, so slowing it may degrade it in ways a person would not. Both bosses face the same slowed hunter, so the comparison is fair, but the absolute numbers are not a human win rate. Fights against bots last longer under B (39 to 50 s vs 26 to 32 s) because a normal hit does 10 instead of 20. Open.
- **Watch mode balance.** In Watch, B's hunter (v10) wins 66% against B; A's hunter (v9) wins 65% against A. Same balance. Survives.
- **Web build regressions.** The 3.1 WebGL build loads both models, runs the background fight and shows the 3.1 tables with no new console errors. A click on Watch or Fight could not be made from the test browser (known tool limit), so Watch and Fight were not played in the web build this time; they were in 3.0, and the 3.1 change does not touch input or UI code. Partly open.

## Verdict

B (3.1, v10) is the better version on strength, exploitability and fairness to slow players, and it removes a rule defect. It is not more varied, and that claim is withdrawn. Recommendation: keep 3.1 (f36f388), do not revert; correct the 3.1 docs and web page to the pooled numbers and the variety finding.

## Not tested

- Human players (no playtest).
- More than 30 minutes of exploit training, or an exploiter trained from scratch.
- A boss that uses dodge or idle on purpose under the new rule (would need reward shaping or a different cost; a design question for Ray).
