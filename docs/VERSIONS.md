# Version history

Release versions (1.0, 2.0, ...) are separate from policy names (v3, v4, v5: the trained models). What each version of Nemesis was, what changed, and what was learned. The original build is kept unchanged in git: tag `v1.0-legacy` points at commit 0bff669. Details per change are in [BUILD_NOTES.md](BUILD_NOTES.md), numbers in [RESULTS.md](RESULTS.md), decisions in [DECISIONS.md](DECISIONS.md).

| Version | Dates | Git | Look | Boss AI | Evidence |
|---|---|---|---|---|---|
| 1.0 legacy | 2026-03-30 to 2026-04-22 | `v1.0-legacy` (0bff669) | White arena, white boss, chest-height camera | PPO (ML-Agents), 14 inputs, 4 actions, trained in an earlier version of the game (v3 policy) | Python re-implementation reported 0/200 boss wins; never measured in the real game |
| 2.0 measured | 2026-11-23 | 73c12f6 to b775261 | Third-person camera, effects, broadcast HUD | Same v3 policy, bugs fixed (phase-3 special, FSM damage) | First real measurement: 85.0% vs default bot, no better than "always attack" (82.7%) |
| 2.1 playable | 2026-11-23 to 24 | 1a762e8 to 7eef102 | Web build, touch controls, compact phone layout | v3 policy; player can fight it | WebGL build about 14 MB |
| 2.2 retrained (policies v4, v5) | 2026-11-24 | 3eba2d2, 8428390, 22229b6 | unchanged | Custom PPO in the shipped game; v5 adds 4 opponent-profile inputs | 100% vs both bots in about 27 s, but by special-attack spam (86 to 94% of decisions) |
| 3.0 co-trained hunter | 2026-11-25 to 29 | bd2463f to (this commit) | unchanged look; Watch mode now shows the RL hunter | Boss and hunter both learn in a self-play league (league v6 to v9). Ships the league v8 boss and the league v9 hunter. Hunter has a 0.16 to 0.30 s reaction delay and no telegraph timer | v8 boss beats both scripted bots 200/200 and the v9 hunter 71/200 (hunter wins with about 20 HP left); special share about 50% against hunters (v5: 93% against bots) |
| 3.1 special costs stamina | 2026-12-07 | 68517f7 to (this commit) | unchanged | The special costs 30 stamina at its wind-up, hit or miss, in every phase (before: 20, only on a hit, free in phase 3). Boss and hunter retrained together under the new rule (league_v10, 3 h from v8 and the v9 hunter); ships the v10 boss and the v10 hunter | 600-fight review (REVIEW_3_1.md): v10 beats the v9 hunter 48% (3.0 boss: 35%), the v10 hunter 34% (33%), a hunter trained against it 26% (18%); slowed hunters win about a quarter of fights against it and almost none against the 3.0 boss. Special share 18% to 22%, but only two moves used. v8 under the new rule without retraining: 5% against the v9 hunter |

## What each step taught

- **1.0 to 2.0: measure in the real build.** The legacy README and Python evaluation described a different game from the one that shipped. A seeded, headless evaluation inside the actual Unity build was the first trustworthy number, and it showed the policy was no better than a one-line baseline.
- **2.0: baselines in the same body.** Comparing the RL boss to "always attack" and "random" in the same body isolates the brain. Comparing it to the FSM boss alone hid the problem.
- **2.2, policy v4: an optimiser finds the exploit.** Retraining in the shipped game gave a perfect win rate through one move. RL works as an automated playtester: it showed the special attack is dominant.
- **2.2, policy v5: adaptation needs varied opponents.** Profile inputs changed nothing, because the bots it faced did not differ in ways that matter.
- **3.0: the opponent must learn too, and must play fair.** Hand-nerfing the special would only swap one trick for another. A hunter that learns to punish the boss forced variety without scripting it. But each hunter first found an inhuman shortcut: stalling to the timeout (fixed by its reward), then timing dash i-frames off the exact telegraph countdown (fixed by a reaction delay and by hiding the countdown). Only once it saw what a player sees did the boss learn a mixed style. The art direction in REDESIGN.md is not done yet.
- **3.1: a rule change needs a retrain.** A missed special was free, which reading the code showed. Charging it at the wind-up made the 3.0 boss idle 80% of the time and lose; 3 more hours in the league turned that idle time into normal attacks, with the special down to about a fifth of actions. A review against the 3.0 boss on 600-fight evals, baselines and hunters trained to exploit each boss found 3.1 stronger, harder to exploit and fairer to slow players, but not more varied: it uses two moves where 3.0 used three. A single 200-fight run can be off by about 7 points.

## Authorship

1.0 is Ray's original work. From 2.0 on, the code was written with an AI coding assistant, directed and reviewed by Ray (see BUILD_NOTES.md, "Authorship").

## Media

| Version | Media |
|---|---|
| 1.0 legacy | [`gallery/legacy.gif`](gallery/legacy.gif), built from the tag without code changes and recorded from its window |
| 2.0 to 2.2 | stills in [gallery/](gallery/README.md); clips in the gitignored `media/` folder |
