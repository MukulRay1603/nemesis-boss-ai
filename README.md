# Nemesis Boss AI

A boss fight in Unity where the boss's decisions come from a PPO policy, exported to ONNX and run in-game with Unity Sentis. In version 3.0 the boss was trained in a self-play league against a second policy, an RL hunter that uses the player's moveset, so it had to learn to fight an opponent that adapts back. Version 3.1 makes the special attack cost stamina whether it hits or not, and retrains both sides under that rule. You can fight the boss yourself or watch it fight the trained hunter. A separate Python bridge can add LLM-generated taunts.

![Nemesis fight](media/preview.png)

**Versions.** This README describes 3.1. The original April 2026 build (white arena) is kept unchanged under tag [`v1.0-legacy`](../../tree/v1.0-legacy). [docs/VERSIONS.md](docs/VERSIONS.md) lists every version since, what changed and what each step showed.

![Nemesis 1.0 legacy: white boss and hunter in the original arena](docs/gallery/legacy.gif)

*Version 1.0 (legacy, April 2026), built from tag `v1.0-legacy` without code changes and recorded from its window ([`eval/capture_legacy.ps1`](eval/capture_legacy.ps1)).*

## What it does

- **Policy-driven boss.** Every time the boss is idle it reads its observations (20 for the shipped model, see [below](#observation-vector)) and asks the ONNX policy for one of four actions: idle, attack, dodge or special attack. The chosen action then plays out through a fixed state machine: Idle, Telegraph (wind-up), Attack, Recovery (vulnerable), Dodge.
- **Co-trained RL hunter.** A second PPO policy controls the player character with the same moves a human has (move, attack, dash with 0.2 s of invulnerability), deciding every 0.2 s. It sees what a player sees, about 0.16 to 0.30 s late, and not the exact countdown of the boss's wind-up. Earlier hunters without these limits beat every boss by timing their dashes to the frame (see [docs/RESULTS.md](docs/RESULTS.md)).
- **Two modes.** Fight: you control the hunter (WASD, Space or click to attack, Shift to dash; touch controls on phones). Watch: the RL hunter fights the boss. `-watchBot` puts the old scripted bot back in Watch mode.
- **Phase escalation.** Below 66% and 33% HP the boss speeds up (x1.3, x1.6) and its recovery window shrinks (0.85 s, 0.65 s, 0.45 s).
- **Scripted opponent.** `PlayerController` also has a scripted bot that keeps its distance, punishes the boss during Recovery, and dodges wind-ups. It is the opponent in the older evaluation tables.
- **AI overlay.** A "boss brain" card says in plain words what the boss is doing and what that means for the player ("winding up, dash now", "recovering, open: hit it"), its next move and how sure the policy is, the probability of all four moves at the last decision (read from the model's softmax layer), its stamina against the special's cost, the moves it used in each phase, and how it reads its opponent. Above it, a decision heat map shows the last 24 decisions: one column per decision, one row per move, each cell shaded by the probability the policy gave that move, with the chosen move outlined. The HUD scales with the screen's real size, so it stays readable in a small browser window.
- **Presentation layer.** A third-person lock-on camera, energy blades with procedural sword animation tied to the boss's real state machine, telegraph rings that show attack range and wind-up progress, hit sparks, damage numbers, phase-coloured arena lighting, drifting motes, light pools under each fighter, dust on dashes and dodges, and post-processing. Hits flinch the victim and pause time for a few hundredths of a second, the boss rears up on each phase change, and the loser of a fight collapses. All of it is visual only and does not change fight outcomes (verified below).
- **Sound and music.** Swings, hits, dashes and the boss's dodge are generated with Woosh, Sony AI's text-to-audio model, from short text prompts, then cut to the game's timing, low-passed and level-matched by [`tools/woosh_sfx.py`](tools/woosh_sfx.py). The wind-ups, the blade hum that rises with blade speed, the phase swell, the win/lose chimes and both music loops are synthesized from code by [`tools/make_audio.py`](tools/make_audio.py). The music is two 32 s loops in D minor; the second, with driving drums and an arpeggio, fades in as the boss reaches phase 2 and 3. Music and sound can be switched off in the settings menu (M toggles music).
- **Graphics presets.** Low, Medium, High and Ultra, plus Auto, which picks one from the machine's VRAM, CPU threads and shader level.
- **Taunts (optional).** `llm_layer/state_bridge.py` receives game state over TCP and returns a short in-character line from Groq (`llama-3.3-70b-versatile`), filtered by a NeMo Guardrails config.

## Measured results

All numbers below were measured in the real Unity build (not a re-implementation), with the commands in [Reproducing the evaluation](#reproducing-the-evaluation). Episodes are 90 s at most.

### 3.1: special attack costs stamina, hit or miss

Before 3.1, a special attack that missed cost nothing (stamina was charged only on a hit), and in phase 3 the stamina check was skipped, so the boss could use it every cycle. In 3.1 the special costs 30 stamina when its wind-up starts, in every phase; damage is unchanged. The v8 boss and v9 hunter were then trained together for another 3 hours under the new rule (league_v10). Learned-hunter cells are 600 fights (seeds 1 to 3), the rest 200; each boss plays under its own rule. Data: [`results/review31/`](results/review31/); the full comparison, including what could not be tested, is in [docs/REVIEW_3_1.md](docs/REVIEW_3_1.md).

| Boss | vs hard bot | vs notimer hunter | vs v9 hunter | vs v10 hunter | vs a hunter trained 30 min against it | vs slowed hunters (0.30 to 0.50 s) | Special share vs hunters |
|---|---|---|---|---|---|---|---|
| League v10, new rule (shipped) | 100% | 92% | 48% | 34% | 26% | 71% to 77% | 18% to 22% |
| League v8, old rule (3.0) | 100% | 86% | 35% | 33% | 18% | 98% to 100% | 46% to 55% |
| League v8, new rule, not retrained | 18%, 164 of 200 timeouts | 22% | 5% | 3% | not run | not run | 12% to 13% |
| Same body, always attack | not run | not run | 16% | 2% | not run | not run | 0% |

Boss win rates. Under the new rule the old v8 boss idles about 80% of the time while it waits for stamina, and loses most fights. After retraining, v10 is stronger than the 3.0 boss against the v9 and notimer hunters, level against the v10 hunter, and harder to exploit. It is also easier to beat for a hunter that reacts late: slowed to 0.30 to 0.50 s, the hunters win 23% to 29% of fights against v10 and almost none against the 3.0 boss. It is not more varied: v10 never idles and uses two moves, normal attacks (78% to 82%) and the special (18% to 22%), where the 3.0 boss also idled. Neither boss uses the dodge action. In Watch mode the v10 hunter wins 66% against the v10 boss, the same balance as 3.0 (65%).

### 3.0: bosses against learned hunters

200 fights per cell, seed 1. Both hunters were trained with the reaction delay and without the wind-up countdown, and play with them here. "v9 hunter" is the strongest hunter, from the last 3-hour league run. Data: [`results/league_v9/eval/`](results/league_v9/eval/).

| Boss | vs hard bot | vs notimer hunter | vs v9 hunter | Special share vs hunters |
|---|---|---|---|---|
| League v8 (shipped in 3.0) | 200/200 | 178/200 | 71/200 | 47% to 53% |
| League v9 | 200/200 | 193/200 | 60/200 | 71% to 77% |
| League notimer (15 min run) | 200/200 | 139/200 | 3/200 | 74% to 76% |
| v5 (scripted-bot training) | 200/200 | 72/200 | 19/200 | 67% to 75% |
| v3 (original) | 163/200, 37 timeouts | 130/200 | 37/200 | 0% |

Boss wins out of 200. The v8 and v9 bosses are about equally strong against the two hunters (62% and 63% of 400 fights). v8 shipped in 3.0 because it uses its special attack about half the time against hunters instead of 71% to 77%, which is the variety the league was meant to produce. Against the v9 hunter, the v8 boss loses 129 of 200, but the hunter finishes with about 20 of 100 HP left on average, so most fights are close. The v9 hunter cancels roughly half of the hits that reach it with dash invulnerability; with the wind-up countdown visible, an earlier hunter cancelled over 93%.

Bosses trained only against scripted bots (v3, v5) lose most fights to the learned hunters, even though v5 beats both bots every time. Every number, including the training curves, is in [docs/RESULTS.md](docs/RESULTS.md).

### Against the scripted bot

The opponent is the scripted player bot in every run below.

The default bot is the scene's scripted opponent; the hard bot moves 30% faster, attacks 25% more often and keeps a wider gap. The FSM boss deals 10 damage, matched to the RL boss (results from before the bug fixes are kept in `eval/unity_pre_fix/`).

<!-- RESULTS:START -->
| Boss | vs default bot | vs hard bot |
|---|---|---|
| Retrained PPO policy, adaptive (v5) | 100.0% (99.4% to 100.0%), 27 s avg | 100.0% (99.4% to 100.0%), 28 s avg |
| Retrained PPO policy (v4) | 100.0% (99.4% to 100.0%), 27 s avg | 100.0% (99.4% to 100.0%), 27 s avg |
| Original PPO policy (v3) | 85.0% (81.9% to 87.6%), 74 s avg | 82.3% (79.1% to 85.2%), 78 s avg |
| Same boss, always attack | 82.7% (79.4% to 85.5%), 77 s avg | 86.7% (83.7% to 89.2%), 77 s avg |
| Same boss, random move | 99.7% (98.8% to 99.9%), 55 s avg | 70.2% (66.4% to 73.7%), 77 s avg |
| Scripted boss, no wind-up or recovery | 100.0% (99.4% to 100.0%), 15 s avg | 100.0% (99.4% to 100.0%), 17 s avg |

Boss win rate with 95% Wilson interval and mean fight length. 600 fights per cell (3 seeds x 200), fights capped at 90 s. Generated by eval/update_results.py from eval/unity/.
<!-- RESULTS:END -->

Per-episode CSVs and summaries are in [`eval/unity/`](eval/unity/).

**Reading this honestly.** The original v3 policy is not better than "always attack" in the same boss body, and a uniformly random policy beats the default bot more often and faster. v3 picks attack about 89% of the time. The likely cause is a train/deploy mismatch (see [Known issues](#known-issues)): it was trained in an earlier version of the game with one action per physics step, 100 HP, 15 s episodes and no state machine.

Retraining in the shipped game (v4, and v5 with four opponent-profile inputs, about 1.3 to 1.4 million decisions each in 75 minutes) wins every evaluation fight against both bots in about 27 s, 2.7x faster than v3. Both reached this by the same narrow strategy: the special attack whenever stamina allows (86 to 94% of decisions), dodge while it recharges, and almost never the normal attack. That says the special is overpowered in the current balance, not that the boss plays well. v5's extra inputs did not change its behaviour against these bots. The scripted FSM boss also wins every fight, but it is a different body with no telegraph and no recovery window.

**Inference time per decision** (tensor setup, `Execute`, and reading the result back), Sentis 1.2 on the CPU backend, i9-10900K, measured over every decision in the RL runs above (about 8,200 decisions per seed, first 10 skipped as warm-up):

| | mean | p50 | p95 | p99 |
|---|---|---|---|---|
| Sentis CPU | 0.38 ms | 0.35 ms | 0.58 ms | 0.92 ms |

These runs had 8 evaluation processes running in parallel on a 10-core CPU, so single-instance latency is likely lower. In a short windowed run the GPUCompute backend averaged 1.9 ms per decision, but that sample was small (19 decisions) and the GPU was shared with another workload, so treat it as indicative only. The boss makes about one decision every 1.5 to 2 s, so either backend is negligible next to the frame budget.

**Determinism.** With a fixed `-seed`, repeated runs produce byte-identical episode CSVs, including runs at different time scales (25x and 100x) and the 1080p recording run with every visual effect enabled.

**Frame time** is not reported yet: the GPU was busy with another workload during this session. Measure it with:

```powershell
& ".\Unity Project\Builds\Windows\Nemesis.exe" -nemesisFrames 60 -quality high -screen-width 1920 -screen-height 1080 -screen-fullscreen 0 -out eval\frames_high
```

## Running it

Requirements: Unity 2022.3.62f3 (packages resolve from `Unity Project/Packages/manifest.json`: Sentis 1.2.0-exp.2, URP 14.0.12, TextMesh Pro 3.0.7). Python 3.10+ only for the taunt bridge and the result summariser.

**In the Editor.** Open `Unity Project/` in Unity Hub, open `Assets/Scenes/CombatScene.unity`, press Play. The camera, overlay, effects and settings menu are created at runtime, so the scene file is unchanged.

**As a build.**

```powershell
& "C:\Program Files\Unity\Hub\Editor\2022.3.62f3\Editor\Unity.exe" -batchmode -quit -nographics -projectPath "Unity Project" -executeMethod NemesisBuild.BuildWindows
```

```powershell
& ".\Unity Project\Builds\Windows\Nemesis.exe"
```

### Controls and settings

| Key | Action |
|---|---|
| W / S, Enter, 1 2 3 | Home screen: choose Fight, Watch or Settings |
| Esc | Pause (in a fight) or back: graphics, camera, overlay, FPS, sound, data sharing, mode, main menu (Q) |
| Tab | Show or hide the HUD and AI overlay |
| C | Switch camera: third-person lock-on or elevated broadcast view |

| Preset | Pipeline asset | Render scale | AA | Shadows | Post-processing | Effects |
|---|---|---|---|---|---|---|
| Low | URP-Performant | 0.75 | none | off | off | minimal, 60 fps cap |
| Medium | URP-Balanced | 1.0 | 2x MSAA | 35 m | tonemapping, vignette | reduced |
| High | URP-HighFidelity | 1.0 | 4x MSAA + SMAA | 50 m | full, with bloom | full |
| Ultra | URP-HighFidelity | 1.5 | 4x MSAA + SMAA | 80 m | full, with bloom | full + pillar lights |

The game opens on a home screen with the boss fighting the AI hunter behind it in slow motion (0.3x), shown in held side-on shots that cut to a new angle when the fighters line up. Pausing slows the fight down to a stop in Fight mode, so the player cannot be hit while the menu is open, and to 0.15x in Watch mode; colour drains, film grain and letterbox bars come in, and sound drops in pitch. Resuming ramps back in about a quarter of a second.

Auto picks a starting preset from the device, then measures the frame rate (3 s windows after a 4 s warm-up): it steps down below 40 fps and steps up after two windows at 57 fps or more, and never steps up again after a step down. Starting presets: Low for handhelds, shader level below 4.5 or under 2 GB VRAM; Medium for integrated GPUs, under 4 GB VRAM or under 4 threads; High under 8 GB VRAM or under 8 threads; Ultra otherwise. A manual choice is saved between runs. Command-line overrides: `-quality low|medium|high|ultra|auto`, `-camera third|broadcast`, `-fixedCamera` (original scene camera), `-noFx`, `-noOverlay`, `-menuPreview` (open the settings menu at start, for screenshots), `-perfLog PATH` (scripted 4.5 min performance run: frame times per preset, memory every 5 s, then quits).

### Taunt bridge (optional)

```powershell
copy .env.example .env   # then set GROQ_API_KEY
pip install -r requirements.txt
python llm_layer/state_bridge.py
```

Unity sends `{"boss_hp", "phase", "last_move", "player_hp"}` every 6 s over TCP port 9999 and shows the reply in the dialogue panel. Without the bridge the game logs one warning and runs normally. `python test_bridge.py` checks the bridge without Unity.

## Reproducing the evaluation

`EvalRunner` is built into the player and only activates with command-line flags. Everything game-related runs in `FixedUpdate` (50 Hz), so time scale changes speed, not results.

```powershell
.\eval\run_unity_eval.ps1                     # builds, then 200 episodes x seeds 1,2,3 for every row above
.\eval\run_unity_eval.ps1 -Episodes 50 -Seeds 1 -SkipBuild
```

Single runs:

| Flag | Meaning |
|---|---|
| `-nemesisEval N` | run N episodes headless, write `<out>_episodes.csv` and `<out>_summary.json`, quit |
| `-boss rl\|fsm` | RL boss or scripted FSM baseline |
| `-policy random\|attack` | ablation: keep the RL boss body, replace the policy's choice |
| `-fsmDamage X` | override the FSM baseline's damage |
| `-seed N` | seeds the player bot, the FSM boss and the policy's action sampling |
| `-sentis cpu\|gpu` | Sentis backend (CPU is used automatically with `-nographics`) |
| `-nemesisFrames S` | run S seconds in real time and record frame times |
| `-nemesisRecord S` | render offscreen at a fixed frame rate and pipe frames to ffmpeg (`-fps`, `-width`, `-height`, `-ffmpeg`) |

`python eval/summarize_unity_eval.py eval/unity` prints the results table.

The older `eval/run_eval.py` is a standalone Python re-implementation of the fight. Its constants differ from the Unity scene (boss damage 12 vs 10, player damage 4 vs 10, 60 s vs 90 s episodes, player HP 250 vs 100), and its committed `eval/results.csv` (RL boss 0/200 wins, all timeouts) does not match the Unity build. Use the Unity harness for any reported number.

## The gameplay clip

`media/nemesis31_two_fights_1080p60.mp4` (64.4 s, 1920x1080, 60 fps, about 61 MB, no audio, gitignored) is two full fights between the shipped 3.1 boss (league v10) and the shipped hunter, Ultra preset, recorded offscreen on 2026-12-07. Seed 14: the boss wins at 31.8 s with 10/300 HP left. Seed 4: the hunter wins at 32.6 s with 10/100 HP left. Both reach phase 3, and each matches the same seed run headless. Recorded with:

```powershell
& ".\Unity Project\Builds\Windows\Nemesis.exe" -batchmode -nemesisRecord 60 -fights 1 -fps 60 -seed 14 -sentis cpu -quality ultra -ffmpeg ffmpeg -hunterBrain HunterAgent -out media\nemesis31_fight_seed14_1080p60
```

The recorder captures frames only; the game's sound is not in the clip.

The earlier 3.0 clip, `media/nemesis3_two_fights_1080p60.mp4` (68.9 s), is two fights between the 3.0 boss (v8) and the v9 hunter, recorded before the 3.1 rule change. Each fight was recorded with:

```powershell
& ".\Unity Project\Builds\Windows\Nemesis.exe" -batchmode -nemesisRecord 60 -fights 1 -fps 60 -seed 13 -sentis cpu -quality ultra -ffmpeg ffmpeg -hunterBrain HunterAgent -out media\nemesis3_fight_seed13_1080p60
```

Seed 13: the boss wins at 33.3 s with 10/300 HP left. Seed 8: the hunter wins at 35.6 s with 10/100 HP left. Both reach the boss's third phase, and each matches the same seed run headless. The 2.x clip of the v3 boss against the scripted bot (`media/nemesis_fight_seed21_1080p60.mp4`, seed 21) is kept.

## Combat values (from the scene)

| | Boss | Player bot | FSM baseline |
|---|---|---|---|
| HP | 300 | 100 | 300 |
| Damage | 10 (special 20) | 10 | 10 (8 in the scene file) |
| Range | 2.5 | 2.8 | 2.4 |
| Attack cooldown | state machine | 1.2 s | 1.2 s |
| Move speed | 3.0 (x1.3, x1.6 by phase) | 2.0 | 3.0 |
| Dash | | 0.2 s invulnerable, 0.8 s cooldown (human and RL hunter only) | |

Boss state timings: Idle 0.35 s, Telegraph 0.45 s, Attack 0.30 s, Recovery 0.85 / 0.65 / 0.45 s by phase, Dodge 0.50 s. The special attack costs 30 stamina when its wind-up starts, hit or miss, in every phase (3.1; before, 20 stamina only on a hit and none in phase 3, which `-legacySpecial 1` restores).

## Observation vector

The boss reads 14, 18 or 20 floats, depending on the model; the game takes the size from the ONNX input. The shipped model uses 20.

| Index | Feature |
|---|---|
| 0, 1 | boss HP / max, player HP / max |
| 2 to 5 | boss x, z and player x, z, divided by 10 |
| 6 | distance / 20 |
| 7 | phase / 2 |
| 8 | last action / 3 |
| 9, 10 | player velocity x, z / 10 |
| 11 | stamina / 100 |
| 12 | episode time / 90 |
| 13 | constant 1/3 (curriculum player speed during training) |
| 14 to 17 | opponent profile: aggression, evasion, range, pressure (v5 and later) |
| 18, 19 | opponent's dash ready, opponent invulnerable (league models) |

The hunter reads 19 floats (`HunterIO.cs`): distance and positions, both HP values, the boss's state (one-hot), whether the coming swing is a special, the boss's stamina and phase, its own attack and dash readiness, and the episode time. Input 12, the time left in the boss's state, is kept at 0.

## Training

**3.0, self-play league** (`training/train_league.py`). A custom PPO trainer in PyTorch drives 10 headless copies of the game over TCP (`TrainingBridge.cs`). In each fight the current boss plays the current hunter, a past snapshot of either side, or (15% of fights) the scripted bot. The boss starts from v5. The hunter's reward is weighted by HP so even trades are worth taking, and a timeout counts as a loss. Both policies are 2 x 256 MLPs; the boss decides at each Idle, the hunter every 0.2 s.

```powershell
python training/train_league.py --envs 10 --max-hours 3 --run-id league_v9 --boss-init results/ppo_v5/agent.pt
```

| Run | Length | What it found | Kept |
|---|---|---|---|
| league_v6, v7 | 11 to 20 min | hunter stalled to the timeout (reward problem) | record only |
| league_test_fix | 15 min | hunter dashed through about 98% of hits by reading the exact wind-up countdown | record only |
| league_v8 | 3 h | with a 0.16 to 0.30 s reaction delay, still over 93% | boss shipped in 3.0 |
| league_v9 | 3 h | countdown hidden: the lead changes hands, the hunter cancels about half of hits | hunter shipped in 3.0 |
| league_v10 | 3 h | 3.1 special rule, from v8 and the v9 hunter: the boss falls to about 8% wins, then recovers to about 30% by trading idle time for normal attacks | boss and hunter shipped in 3.1 |

Decisions behind each change are in [docs/DECISIONS.md](docs/DECISIONS.md) (D-019 to D-024).

**v4, v5** (`training/train_ppo.py`): the same trainer against randomised scripted bots, 75 minutes each.

**v3 (1.0)**: the original model (`results/boss_v3/`) was trained with ML-Agents PPO for 300,000 steps using `config/boss_ppo.yaml` (batch 1024, buffer 10240, learning rate 3e-4 linear, gamma 0.99, lambda 0.95, epsilon 0.2, 2 x 256 hidden units, normalised inputs). The training-time agent is preserved, commented out, in git history (`a13f261`, `BossAgent.cs`).

| Run | Steps | Final mean reward |
|---|---|---|
| `boss_curriculum01` | 18,379 | 5.53 |
| `boss_final1` | 300,035 | 16.66 |
| `boss_v3` (shipped) | 300,030 | 14.93 |

`train_rllib.py` is a separate distributed PPO benchmark on a simplified gym environment (100 HP, 300-step episodes), not the shipped policy. Wall time for about 52,000 steps:

| Rollout workers | Wall time | Speedup |
|---|---|---|
| 1 | 77.2 s | 1.00x |
| 2 | 50.8 s | 1.52x |
| 4 | 35.5 s | 2.17x |
| 8 | 29.5 s | 2.62x |

## Known issues

1. **Fixed: train/deploy mismatch (v3).** v3 was trained in an earlier version of the game. v4 and later were trained in the shipped game.
2. **Fixed: special attack in phase 3** dealt no damage below 20 stamina (D-012).
3. **Fixed: uneven baseline.** The FSM baseline now deals 10, matched to the RL boss.
4. **Eval-only models ship in the Windows build.** `Assets/Resources` holds the models used in the evaluation tables (about 14 small ONNX files). `NemesisBuild.BuildWebGL` moves them aside during the web build, so the web game ships only the boss, the hunter and the 3.0 boss used by the player study.
5. **Not tested with people.** The shipped boss was chosen against learned and scripted opponents. An opt-in, blind 3.0 vs 3.1 player study is live in the web build since 2026-12-08 ([docs/PLAYER_STUDY.md](docs/PLAYER_STUDY.md)). No player data has come in yet.
6. **Missing volume profile on fresh clones.** The scene's post-processing profile (`SampleSceneProfile.asset`) is gitignored. The runtime visual layer replaces it, so this only matters with `-noFx`.

## Project structure

```
nemesis-boss-ai/
  config/                 ML-Agents PPO and curriculum configs
  eval/
    run_unity_eval.ps1    headless evaluation in the Unity build
    summarize_unity_eval.py
    unity/                per-episode CSVs and summaries behind the results table
    run_eval.py           older Python re-implementation (see note above)
  llm_layer/              taunt bridge and guardrails config
  media/                  recorded clips (gitignored, except preview.png)
  results/                training runs: ONNX, logs, in-game evals (league_v9/eval/ for 3.0)
  training/               custom PPO trainers: train_league.py (3.0), train_ppo.py (v4, v5)
  docs/                   RESULTS, DECISIONS, VERSIONS, BUILD_NOTES
  train_rllib.py          RLlib distributed PPO benchmark
  Unity Project/
    Assets/Scripts/
      BossAgent.cs        Sentis inference + boss state machine + phases
      PlayerController.cs player: human input, RL hunter actions, or the scripted bot
      HunterBrain.cs      runs the RL hunter in the game (Watch mode, evals, recording)
      HunterIO.cs         hunter observations, reaction delay, moves (shared with training)
      TrainingBridge.cs   TCP link to the Python trainers
      GameFlow.cs         start screen, Fight and Watch modes
      ScriptedBoss.cs     FSM baseline boss
      EvalRunner.cs       headless evaluation, frame timing, offscreen recording
      BossDebugOverlay.cs AI overlay
      ArenaCamera.cs      third-person and broadcast cameras, camera shake
      VisualFX.cs         lighting, post-processing, arena, effects
      FighterAnimator.cs  energy blades and procedural sword animation
      QualityPresets.cs   Low / Medium / High / Ultra / Auto
      SettingsMenu.cs     in-game settings
      UiKit.cs            shared HUD palette, type and rounded bars
      TauntDisplay.cs     taunt bridge client and dialogue panel
    Assets/Editor/NemesisBuild.cs   command-line build, FX material generation
    Assets/Resources/NemesisFX/     effect materials and the recording composite shader
```

## License

Code: MIT, see `LICENSE`.

Sound effects in `Unity Project/Assets/Resources/Audio/` listed in `tools/woosh_sfx.py` were generated with [Woosh](https://github.com/SonyResearch/Woosh) (Sony AI), whose model weights are licensed CC BY-NC 4.0: those sounds are for non-commercial use only. `python tools/make_audio.py --synth-all` replaces them with the synthesized versions, which have no such limit. See `docs/ASSETS.md`.
