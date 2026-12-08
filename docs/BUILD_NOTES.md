# Build notes

Chronological log. Newest entry at the bottom. Each entry: what changed, why, how it was verified, commits, open items. Decisions are in [DECISIONS.md](DECISIONS.md) (D-0NN), numbers in [RESULTS.md](RESULTS.md).

---

## Phase 0: original build (2026-03-30 to 2026-04-22), by Ray

Reconstructed from git history.

| Date | Commit | Change |
|---|---|---|
| 2026-03-30 | 3a9d99d, 8ce3b42 | Repo created. Environment: Python 3.10.8, ML-Agents 0.30.0, PyTorch 2.0.1+cu117 |
| 2026-03-30 | 31157e4 | Observation space, dense reward shaping, PPO config |
| 2026-03-30 | 141be35, f133ec1 | First 300k-step PPO run, ONNX export |
| 2026-03-31 | 017880d | PlayerController with Rigidbody, curriculum config, player velocity observations |
| 2026-04-01 | 8cf7887 | `boss_final1` 300k-step run |
| 2026-04-01 | 3d9f613 | Sentis runtime inference working |
| 2026-04-02 | a13f261 | Unity project added; old ML-Agents training agent kept commented out in `BossAgent.cs` |
| 2026-04-02 | 70bbd4b | RLlib distributed PPO benchmark (1 to 8 workers) |
| 2026-04-02 | 4e9b788, 6e70698 | Boss state machine (telegraph / attack / recovery / dodge), player reaction AI, phase system |
| 2026-04-20 to 22 | e651ad3, 0641573, d957480, 0bff669 | README rewrite, repo cleanup, gitignore hardening |

The state at 0bff669 is reviewed in [AUDIT.md](AUDIT.md).

---

## 2026-11-23, session 1: audit, evaluation, presentation (AI-assisted)

**Audit.** Project opens and compiles in Unity 2022.3.62f3 with no fixes needed. Findings in AUDIT.md. Git author for this repo set locally to Mukul Rayana (noreply address), no attribution trailers.

**Evaluation harness** (73c12f6, D-001, D-002, D-003)
- `EvalRunner.cs`: `-nemesisEval N` runs seeded headless episodes in the real build and writes per-episode CSV plus summary JSON; `-nemesisFrames S` for frame time; `-nemesisRecord S` for offscreen 1080p capture piped to ffmpeg.
- `BossAgent.cs` instrumentation: per-decision timing, seeded policy sampling (`PolicySeed`), softmax readout, ablation policies (`-policy random|attack`).
- `EpisodeStats.cs` (episode results), `Editor/NemesisBuild.cs` (command-line builds).
- `eval/run_unity_eval.ps1`, `eval/summarize_unity_eval.py`.
- Verified: repeated runs and different time scales give byte-identical CSVs.
- First results: v3 85.0%, always attack 82.7%, random 99.7%, FSM 100% (default bot). The shipped policy is no better than always attacking.

**Presentation** (dac002d, 99083b7)
- `ArenaCamera.cs` third-person lock-on and broadcast cameras with hit shake; `VisualFX.cs` lighting, post-processing, procedural floor, phase-coloured trim, telegraph rings, trails, sparks, damage numbers; `FighterAnimator.cs` energy blades and procedural sword animation driven by the boss state machine.
- `QualityPresets.cs` Low / Medium / High / Ultra / Auto; `SettingsMenu.cs`.
- HUD redesigned to a minimal style (`UiKit.cs`), D-005.
- Recording: HUD composited over the post-processed scene with a two-pass (over black / over white) shader, because URP writes opaque alpha.
- Verified: seed 21 recorded fight matches the headless result exactly.

**Bug fixes, training, HUD, play mode** (b775261, D-006 to D-012)
- Fixes: phase-3 special now lands; FSM baseline damage 10.
- `TrainingBridge.cs` + `training/train_ppo.py`: PPO trained inside the shipped game over TCP, ONNX export with the same interface. Smoke and 12-instance dry runs pass; Sentis loads the export.
- Hard opponent preset; baseline matrix re-run on the fixed build (`eval/unity/`), pre-fix data kept in `eval/unity_pre_fix/`.
- Broadcast versus HUD with Boss AI card, decision timeline, per-phase mix.
- `GameFlow.cs` start screen (Fight / Watch); human control in `PlayerController` (WASD, attack, dash with i-frames). Verified bot path unchanged (same hash).
- Scheduled one-time task `NemesisOvernightTraining` for 2026-11-24 04:00.

**WebGL** (1a762e8, 504f32e, D-013, D-014)
- WebGL Build Support installed with Ray's OK. Sentis falls back to CPU without compute shaders; taunt bridge skipped in browsers; web Auto preset defaults to Medium.
- Custom page template (`Assets/WebGLTemplates/Nemesis`): full-width game, Watch vs Fight, how the AI works, results.
- `TouchControls.cs`: floating joystick, Attack, Dash, Menu. Verified in the browser pane with real touch events (fight start, movement, hit).

**Adaptive boss** (3eba2d2, D-015)
- `PlayerProfile.cs`: aggression, evasion, range, pressure; ~10 s moving averages, reset per fight, no randomness.
- `BossAgent` takes its input size from the model (14 or 18); `train_ppo.py --obs 14|18`.
- Verified: 18-input export trains, loads and runs in the game; v3 hash unchanged.
- Overnight script now trains and evaluates v4 (14 inputs) then v5 (18 inputs, only if before 06:15).

## 2026-11-24, session 1 continued (AI-assisted)

**Compact phone layout and fixes** (dfb4ca3, D-016)
- Phones: compact AI card, scaled versus card so Menu has room, FPS off by default, shorter page; v5 "How it reads you" row on desktop; camera framing for Fight mode and narrow screens; hover lift on start buttons.
- Windows and WebGL rebuilt before 04:00; v3 hash unchanged.
- Incident: a ~30 s browser-pane GPU test at about 03:40 ran while `F:\Genshin Edits\Assets\Scripts\gpu.lock` was held by "SPARK local model bench medium" (taken 03:32). The lock check output was misread; stopped once noticed. Rule going forward: check the lock folder's existence explicitly before any GPU work.

**Results tooling** (7eef102)
- `eval/update_results.py` regenerates the results tables in README and the web page between `RESULTS` markers. Verified idempotent.

**Documentation** (this commit)
- `docs/` added: this log, decisions, results, audit.

**Overnight job status at 04:11:** v4 training running (239,616 decisions in 11.5 min, in-training boss win rate 1.00, policy entropy 0.03). Expected: v4 eval ~05:30, v5 training to ~06:45, v5 eval ~07:00.

**Overnight results** (2026-11-24, job 04:00 to 06:37)
- v4 (14 inputs) and v5 (18 inputs, opponent profile) both win 600/600 against the default and the hard bot, about 27 s per fight. Both use the special attack for 86 to 94% of decisions (D-019). v5 shows no visible adaptation against these bots. Details in RESULTS.md.
- README results table regenerated and "Reading this honestly" rewritten.
- Model state: `Unity Project/Assets/Models/BossAgent.onnx` restored to the committed v3 file (shipped model still pending D-018). Note: `Builds/Windows/Nemesis.exe` was rebuilt by the overnight eval and currently contains **v5**; the WebGL build still has v3. Rebuild both after Ray picks the model.
- Kept: final `BossAgent.onnx`, `agent.pt`, `log.csv`, `config.json` per run (committed), eval CSVs and summaries (committed), the overnight log (gitignored, kept on disk). Moved to the Recycle Bin: per-run `checkpoints/` and `unity_logs/` folders and the session's `%TEMP%\nem` scratch folder. The four test clips from that scratch folder (v2 to v4 looks, 2026-11-23) were kept in `media/archive/` (gitignored) for the visual history.

### Open items
1. Ray picks the shipped model (D-018) and the special-attack fix (D-019) before any further training.
2. Ray picks the shipped model (D-018); rebuild WebGL; re-record the clip (check gpu.lock first).
3. Hosting choice (D-017); results page charts and trailer.
4. Training throughput: asynchronous env stepping and an env-count benchmark (8 / 12 / 16 / 20).
5. Candidate next directions for Ray: difficulty dial, experience metrics (fight length, close calls), opt-in playtest stats from the web build, CI regression check on AI behaviour.
6. Frame time per preset, measured on an idle GPU.
7. Keys listed in `ROTATION_CHECKLIST.md` still to be rotated (Ray).

### Authorship
Phase 0 is Ray's original work. Everything from 2026-11-23 on was written with an AI coding assistant, directed and reviewed by Ray: the files named in the entries above, plus edits to `BossAgent.cs`, `PlayerController.cs`, `ScriptedBoss.cs`, `TauntDisplay.cs` and the scene (FSM damage value). Whether to state this publicly is Ray's decision.

## 2026-11-26: versions, legacy tag, co-trained hunter (AI-assisted)

**Versions and GitHub**
- `docs/VERSIONS.md`: release versions 1.0 (legacy) to 3.0 (planned) with what each step taught; README links it.
- Original build tagged `v1.0-legacy` (0bff669) and pushed with main (Ray: "merge main to the same repo rn"). A `legacy` branch was refused by GitHub's email-privacy check on the old commits, so the tag alone preserves it.
- `eval/capture_legacy.ps1`: records the original `Nemesis-ai.exe` from its window (ffmpeg gdigrab) into `media/archive/legacy_v1.mp4` and `docs/gallery/legacy.gif`. Waits for a free GPU lock.

**Co-trained hunter** (D-020)
- `PlayerController`: agent-control path that drives the human moveset (move direction, attack, dash with i-frames). Scripted bot and human play unchanged.
- `TrainingBridge -hunter 1`: hunter decisions every 10 physics steps, 19 inputs (positions, HP, boss state and time left, whether the telegraph is the special, stamina, phase, own cooldowns), 14 actions relative to the boss. Message kinds 0 boss / 1 hunter / 2 episode end; the reply to an episode end picks agent or scripted hunter for the next fight. The boss-only protocol (`train_ppo.py`) is unchanged.
- `training/train_league.py`: two PPO learners, snapshot pool (every 10 updates, 8 kept), per-fight assignment (current vs current; 20% current boss vs past hunter; 15% past boss vs current hunter; 15% current boss vs scripted bot). Logs win rates per matchup and the boss's special share per update, which is the arms-race chart.
- Smoke test (2 instances, 6,144 rounds, boss started from v5): runs end to end, exports both ONNX models, all instances exit. Numbers from it are not results.
- Next: the full run (needs Ray's OK, CPU for about 3 h), then a Sentis hunter brain in the game so evaluation and the AI Lab can show boss vs learned hunter.

**Legacy capture** (2026-11-26, about 03:00 to 03:10, GPU lock taken and released for each attempt)
- `Unity Project/Build/Nemesis-ai.exe` turned out to be the 30 March ML-Agents training environment (its log stops at "Registered Communicator in Agent"; it waits for a trainer and nothing moves). It is not the legacy fight.
- The legacy game was therefore built from tag `v1.0-legacy` in a separate worktree (`..\nemesis-legacy`), with no code changes. The one file added was the scene's post-processing profile `SampleSceneProfile.asset` (gitignored in the original repo, present on Ray's disk; the unchanged Unity template file dated 2024). Unity re-serialised three URP assets and `ShaderGraphSettings.asset` on import (format upgrade only).
- Capture problems solved: the legacy player pauses when unfocused (`runInBackground: 0`), so the script keeps it in front; grabbing a Direct3D window by title gives a stale frame, so the script records the window's screen region instead.
- Result: `docs/gallery/legacy.gif` (12 s, 560 px, 2.2 MB) in the README and `media/archive/legacy_v1.mp4` (20 s, 1280x720, gitignored). The legacy build itself is kept at `..\nemesis-legacy-build\` for the before/after video.

**First co-training run, league_v6** (2026-11-26, 06:21 to 06:40)
- Slot agreed with Rogue (after its renders, gpu.lock released 06:20) and Tinker (Ray's go-ahead relayed). Tinker's conditions are now built into `train_league.py`: every 15 s it checks for GTA5_Enhanced, GTA5, PlayGTAV, NexusAnima, GenshinImpact, YuanShen and obs64 and kills all instances at once if one appears; below 8 GB free RAM or above 45 GB commit it stops one instance at a time, and stops the run below 4; the reason goes to `run_end.json`. Both paths save the final models. Tested with 2 instances before the run.
- The memory guard stopped the run at 19.8 min (see RESULTS.md). The hunter learned to stall to the timeout and never won (D-021). Models kept in `results/league_v6/` as a record only.
- `training/league_status.py`: progress bar, ETA and latest numbers for a running league.
- Memory growth source not found; per-update memory columns added to `log.csv` for the next run.
- Cleanup: `checkpoints/` and `unity_logs/` moved to the Recycle Bin; no Nemesis.exe, Unity or trainer process left.
- Next: Ray decides D-021; then one more run with the fix.

**Rerun, league_v7** (2026-11-26, 16:56 to 17:06, Ray: "Yes, fix and rerun")
- Fix applied in the trainer, no rebuild: when a fight times out, the hunter's reward from the game (-0.25 timeout term) is replaced by `--hunter-timeout -1`, the same as a loss.
- 10 instances. Memory stayed flat: free RAM 13.1 GB at the lowest, commit 31.5 GB at most, trainer 1.26 GB, all 10 instances together 1.85 GB. The v6 memory growth did not recur.
- The hunter stalled again: last 30 updates 99% timeouts, boss special 97%, hunter 0 wins in 2,125 fights. Stopped at 10.8 min with a STOP file, so the slot was not spent on it.
- Why the fix was not enough: a real loss also costs the hunter its full HP through the damage-taken shaping (about -2 in total), so stalling (-1) still pays; and the terminal penalty lands about 450 decisions later, discounted to about 10% at gamma 0.995, while dodging pays immediately.
- Next fix, implemented, not yet run: `--hunter-step-cost 0.003` per hunter decision (about -1.35 over a full fight), so time spent running costs the hunter when it happens. A third run needs Ray's OK.

**Root cause and stall fix** (2026-11-26, Ray via Tinker: "start with the optimal and best fixes", short tests in slots Tinker gives)
- Root cause: the game's hunter shaping counts damage as a fraction of each side's own max HP. In the scene the boss has 300 HP and the hunter 100, both hit for 10, so a boss hit cost the hunter 0.1 and a hunter hit earned 0.033. Fighting lost about 3 to 1 even on even trades; running away was the correct policy. A new hunter also almost never beat v5, so it never saw the win reward.
- Fix, trainer only (no rebuild): `--hunter-reward python` computes the hunter's reward from its observations (own HP, boss HP) with `--hunter-dealt-weight 3`; terminal +1 win plus the rest of the boss HP, -1 loss minus the rest of its own HP, -1 timeout; the step cost; and an easy-boss curriculum (`--p-easy-start 0.3`, `--p-easy-end 0.05`, `--easy-updates 300`). New log columns `hunter_win_vs_easy`, `p_easy`; `league_status.py` shows them.
- Test slot from Tinker after SPARK (10 instances, 15 min). Result in RESULTS.md: stall gone, hunter beats the boss 98% by the end, boss not yet adapting (about 15% of the hunter's sample count). Memory flat (13.1 GB free at the lowest).
- Before a long run: give the boss more learning per sample (more epochs or a higher learning rate for the boss) so the arms race can go both ways; watch the hunter in the game to check its wins are not an exploit. A multi-hour run needs Ray's OK in this chat.

**Boss learning fix and in-game hunter** (2026-11-27, Ray: "Sure that's fine", answering "speed up the boss's learning and add an in-game hunter to watch?")
- Boss learning: the boss decides only when idle, so an update had about 641 boss samples against 2,822 hunter samples. With one minibatch size (1,024) the boss got 4 gradient steps per update and the hunter 12. New `--boss-minibatch 256` (and `--boss-epochs 4`) gives the boss about 12 too. Same PPO clip, so each step stays bounded. New log columns `boss_kl`, `hunter_kl` show how far each policy moves per update. Smoke-tested offline on random data; not yet run in the game.
- In-game hunter: `HunterIO.cs` now holds the hunter's observations, mask and moves, used by both `TrainingBridge` (training) and the new `HunterBrain.cs` (Sentis, CPU, decides every 10 physics steps, as in training). `-hunterBrain HunterAgent` puts the RL hunter in control; `-bossModel BossAgent_league` swaps the boss's ONNX. Both models are the league_test_fix exports, copied to `Assets/Resources`. EvalRunner's summary gains `hunter`, attack, dash, hold and away shares and the action counts.
- Note: files in `Assets/Resources` ship in every build, including WebGL (about 0.6 MB). Move them out before a web release if the web game does not use them.
- Waiting for a slot: gpu.lock held by another job; Tinker asked for build plus two short tests.

**Fair-dodge fixes** (2026-11-27, Ray: "Both fixes", after the watch test showed the hunter dashing through about 98% of hits)
- Hunter reaction delay (`HunterIO.Lag`, `-hunterLag 8-15`, trainer `--hunter-lag`): what the hunter sees of the boss (position, HP, state, telegraph timer, stamina, phase) comes from a random 8 to 15 physics steps earlier (0.16 to 0.30 s), drawn fresh each decision. Its own position, HP and cooldowns stay current. Same code in training and in `HunterBrain`.
- Boss sees the hunter's dash: 20-input boss models get two more inputs, dash ready and invulnerable now. 14- and 18-input models (the shipped v5) are unaffected. `train_league.py --obs 20` is the new default; `--boss-init` widens v5 from 18 to 20 inputs with zero weights on the new ones, checked to give identical outputs on random inputs (max logit difference 0.0).
- Not yet built or run.
- First 15 min test (league_test_dash, 18:30) crashed at 1.8 min: with the boss minibatch at 256, a leftover chunk could hold one sample, whose advantage std is NaN, and the boss's weights became NaN. The crash also left all 10 instances running (idle) until they were killed at about 18:46. Fixes: minibatches are now equal-size chunks (k = round(n / minibatch)), updates with fewer than 8 samples are skipped, and the trainer kills its instances at exit, crash included (`atexit`). Tested on batch sizes 1, 9, 222, 257, 405 and 4,400: no NaN. Rerun started in the same slot.
- Rerun 18:33: stable past the crash point; stopped at 3.0 min with a STOP file when Ray wanted to game (Tinker). Partial result in RESULTS.md. Longer runs wait for an overnight slot.
- Full 15 min test (league_test_dash2, Tinker's overnight slot, Ray via Tinker: "Let them work I need to head out!"): finished by the time limit, no crash, all 10 instances closed. Models copied to `Assets/Resources` as `HunterAgent_dash2.onnx` and `BossAgent_dash2.onnx` (alongside the league_test_fix ones), build rebuilt, five 200-fight evals. Results in RESULTS.md. The 3 hour run was not started: it needs Ray's OK in this chat.

**league_v8, 3 hour run** (2026-11-28, Ray: "Run 3 hours ok... but get a slot from tinker after rogue"; Tinker's go at 05:52 after Rogue's renders and SPARK unloaded)
- 05:52 to 08:52, 10 instances, from v5, both fair-dodge fixes. Finished by the time limit, no crash, no instance lost. Models copied to `Assets/Resources` as `HunterAgent_v8.onnx` and `BossAgent_v8.onnx`, build rebuilt, six 200-fight evals.
- Found while reading the evals: `boss_hits` counts connecting hits including ones cancelled by dash i-frames, so it is not damage. The league_test_dash2 write-up had used it as damage and concluded the hunter no longer dodges; corrected in RESULTS.md. Damage taken per fight is the measure now used.
- Result: the hunter still times its dashes through at least 93% of hits with the delay on. Options for Ray in D-023. Not acted on.
- Intermediates (checkpoints, unity_logs) sent to the Recycle Bin.

**Telegraph timer hidden from the hunter** (2026-11-28, D-023, Ray: "Hide the telegraph timer")
- `HunterIO.Write` sets input 12 (time left in the boss's state) to 0, so the hunter knows which state the boss is in (delayed 0.16 to 0.30 s) but not when it ends. Input count stays 19, so older hunter ONNX files still load. `-hunterTimer 1` in the game and `--hunter-timer 1` in `train_league.py` turn it back on, for evaluating hunters trained with it.
- Hunters trained before this (league_test_fix, league_test_dash2, league_v8) saw the timer; their results with it hidden are not comparable to the ones above. A new hunter has to be trained.
- Built (Windows, success). 15 min test league_test_notimer (22:45, Tinker slot): no crash, all instances closed. Models in `Assets/Resources` as `HunterAgent_nt.onnx` and `BossAgent_nt.onnx`, rebuilt, six 200-fight evals. Results in RESULTS.md: the exploit is gone, hunter wins about 30%.

## 2026-11-29: league_v9, shipped models, Watch mode with the RL hunter, 3.0 clip
- league_v9: 3 h, 10 instances, timer hidden, from v5. Ray approved the run in chat; slot from Tinker. Finished by the time limit, no crash or guard event. Memory: free 16.4 GB at the lowest, commit 28.7 GB at most. Models copied to `Assets/Resources` as `HunterAgent_v9.onnx` / `BossAgent_v9.onnx`.
- Found while evaluating: the build's default boss, `Assets/Models/BossAgent.onnx`, was still v3 (restored after the 11-24 overnight eval). Every in-game eval labelled "v5 (shipped)" since the league started was v3. RESULTS.md rows relabelled with a correction note; the real v5 is now in Resources as `BossAgent_v5.onnx` and evaluated in the league_v9 section. Training runs were not affected (they start from `results/ppo_v5/agent.pt`).
- D-018 decided (Ray delegated the call): ship the league v8 boss. `Assets/Models/BossAgent.onnx` is now `results/league_v8/BossAgent.onnx`.
- D-024: Watch mode uses the RL hunter. `HunterBrain` loads `Resources/HunterAgent` in a normal window (not in eval, record or frames runs, not with `-watchBot`) and idles while the human plays Fight mode. `Resources/HunterAgent.onnx` is now the league_v9 hunter (the previous one, league_test_fix, is in git history). Start screen button reads "AI vs AI hunter"; the versus card labels the player "RL HUNTER".
- Clip: two seeded fights recorded offscreen, Ultra, 1080p60, v8 boss vs v9 hunter: seed 13 (boss wins with 10 HP left) and seed 8 (hunter wins with 10 HP left). Each matches its headless run.
- Still in Resources and in every build: the eval-only models (dash2, nt, v5, v8, v9 pairs, BossAgent_league). Move them out before a web release; the shipped pair is `Models/BossAgent.onnx` and `Resources/HunterAgent.onnx`.
- WebGL build not rebuilt yet (hosting D-017 still Ray's call).
- Windowed check (2026-11-30, gpu.lock held about 1 minute): the Windows build started in a 1280x720 window with no flags loads the RL hunter ("[Hunter] RL hunter 'HunterAgent' controls the player, reaction lag 8-15 steps") and logs no exceptions in 45 s. The Watch button itself was not clicked; the hunter control path in a window is what was checked.

## 2026-12-01: web build for the portfolio (D-017)

- Ray chose to host the WebGL build on his portfolio site, unlisted (D-017). The page has `noindex, nofollow`; nothing in the repo links to the hosted copy. Anyone with the exact URL can still open it.
- `NemesisBuild.BuildWebGL` moves the 10 eval-only models (Resources/*_*.onnx) to `Assets/EvalModelsHeld` for the build and puts them back afterwards. The Windows build keeps them for the evals.
- The page (`Assets/WebGLTemplates/Nemesis/index.html`) has 3.0 copy: the RL hunter in Watch, 20 boss inputs, the league, and the 3.0 results table from RESULTS.md. The 2.x scripted-bot table is kept.
- Build: 2 min 21 s, 0 errors, 14 MB.
- Browser test (local server, browser pane, gpu.lock held): loads, the start screen shows "AI vs AI hunter", ESC starts Watch, the RL hunter and the boss trade hits, the boss uses its special, and the console shows no errors. One click on the Watch button did not register (ESC did); worth a check by hand.
- Staged by HAWK on the portfolio repo (branch `nemesis-web`, not live; going live needs Ray's OK). Only link: "Play in browser" on the portfolio's Nemesis card; not in the sitemap. GitHub Pages cannot set headers, so no `frame-ancestors`. HAWK's test on a static server with no Content-Encoding header: loads in about 2 s through the gzip fallback, and a real mouse click on WATCH starts the fight, so the missed click above was the test tool, not the game.

## 2026-12-07: 3.1 special-attack nerf (D-019) and league_v10

- Found while reading the code: a special that missed cost no stamina (it was charged only on a hit), and in phase 3 the stamina check was skipped, so the boss could use it every cycle.
- New rule (`BossAgent.SpecialCost`, default 30): stamina is spent when the special's wind-up starts, hit or miss, and the mask needs 30 stamina in every phase. Damage stays 20. Regen stays 4 per second. `-specialCost N` changes the cost; `-legacySpecial 1` restores the old rule.
- Check: with `-legacySpecial 1`, v8 against the v9 hunter gives 71/200 again, matching the 3.0 table.
- v8 under the new rule, before retraining (`results/special31/eval_pre/`): 10/200 against the v9 hunter, and 36/200 against the hard bot with 164 timeouts. It idles whenever the special is not affordable, so a retrain is needed.
- `train_league.py --hunter-init` starts the hunter from a league `hunter.pt`.
- league_v10: 10 envs, 3 h, boss from `results/league_v8/boss.pt`, hunter from `results/league_v9/hunter.pt`, easy-boss share fixed at 5% (both start trained). CPU only; Tinker and SPARK told; check_load GO.
- Tinker asked for lower priority mid-run: the 10 instances and the trainer were set to BelowNormal, and the trainer now launches them that way (f1715e5).
- league_v10 ended at the 3 h limit: 3,180 updates, 1.63 million rounds, no crash. The boss's win rate against the current hunter went from about 8% to about 30%.
- Evals (`results/special31/eval_v10/`, numbers in RESULTS.md): v10 boss 95/200 against the v9 hunter, 182/200 against the notimer hunter, 80/200 against the v10 hunter, 200/200 against both bots, 0 timeouts. It never idles and uses the special for about a fifth of its actions.
- Shipped (D-025): `Assets/Models/BossAgent.onnx` = league_v10 boss; `Assets/Resources/HunterAgent.onnx` = league_v10 hunter. Eval copies `BossAgent_v10` and `HunterAgent_v10` added to Resources. Windows and WebGL rebuilt.

## 2026-12-07: 3.1 review (Ray, via FALERI: "grill itself till it breaks")

- `train_league.py`: `--freeze-boss` (only the hunter learns; exploitability test) and `--game-args` (extra game arguments for every instance, e.g. `"-legacySpecial 1"`).
- Eval grid `results/review31/` (36 runs, 200 fights each, at most 2 instances at a time, BelowNormal): v8 under the old rule and v10 under the new rule against the v9, v10 and notimer hunters on seeds 1 to 3, both bots, "always attack" and "random" baselines, hunters slowed with `-hunterLag 15-25`, and the two exploit hunters.
- Exploit runs `exploit_v8old` and `exploit_v10`: 30 min each, 10 instances, boss frozen, hunter from the notimer hunter, no scripted or easy-boss fights. Their hunters are in Resources as `HunterAgent_xv8` and `HunterAgent_xv10`.
- Findings and verdict: `docs/REVIEW_3_1.md`. The 3.1 docs and web page now use the pooled numbers and drop the variety claim. Nothing pushed until Ray answers.

## 2026-12-07: player study and sound (Ray: "Yes, start it"; "Can you add sound? animations?"; "Add even music")

- Player study (BEYOND_PORTFOLIO item 1, D-026): opt-in blind 3.0 vs 3.1 A/B in the web build, anonymous fight events, two survey questions, Cloudflare Worker + D1 endpoint (not deployed) and `study/analyze.py`. Off until `window.NEMESIS_STUDY_URL` is set. Details and test results: docs/PLAYER_STUDY.md.
- `BossAgent`: model loading moved into `LoadModel()` and `SetModel()` added (the study swaps the boss); notification event `TelegraphStarted`. `PlayerController`: notification event `HumanDashed`.
- Sound: `tools/make_audio.py` synthesizes 13 effects and two 32 s music loops (numpy/scipy, seeded) into `Resources/Audio`; `Editor/AudioImport.cs` sets Vorbis compression. `AudioFX.cs` plays them from notification events and the boss's public state; music has a base layer and an intensity layer faded in by phase. Settings menu: AUDIO section (Music, Sound effects), saved in PlayerPrefs; M toggles music. Skipped in eval and training runs and with `-noAudio`.
- Level check of the generated files: no clipping (one sample in hit_special at full scale), 2 ms fade-in on every effect, music loops end where they start (reverb rendered over two copies). Not listened to by the assistant.
- Animation: hit flinch (lean back and squash) and a boss rear-up on phase change (`FighterAnimator`); hit-stop of 35 to 90 ms on hits and a knock-out collapse of the loser's body (`VisualFX`). Hit-stop changes only how fast fixed steps run in real time, never the steps themselves; off in recordings and with `-noHitStop`.
- Regression: v10 boss vs v9 hunter, seed 1, 200 fights, after each change: the same 200 episodes as `results/review31/new_onnx_v9h_s1` (95 boss wins), fight for fight.
- Blade sound pass (Ray: "Not bonk, try smth like slash, light saber"): swings, wind-ups and hits are now energy-blade sounds, all synthesized: a humming blade tone whose pitch bends through a swing, a crackling sizzle and a falling zap on hits (no low thump), a brighter clash with a crackling tail for the special, and a charging hum for wind-ups. New `blade_hum` loop: one quiet hum per fighter whose volume and pitch rise with blade-tip speed. Music start fixed for browsers (waits for both loops to decode, then starts them on the same DSP time; fallback after 12 s). WebGL: 15 MB, loads clean, `[Audio] music started` logged; Unity's "sound which is not loaded yet" lines still appear on the first play of some clips. Not listened to by the assistant.


## 2026-12-07: HUD, scaling, soft sound and visual detail pass (Ray: "Text is too small, scale per device, UI polish, the sounds are too harsh"; then "Fix all the scaling, alignment, overlap")

- Cause of the small text, measured in the browser: the game frame on the page is about 550 CSS px tall and the UI was laid out for 1080 units, so it drew at about half size. A second bug doubled the units on 2x displays (the reference resolution was multiplied by the pixel ratio).
- Scaling: one UI unit is now one CSS pixel (`UiKit.UnitsHigh`, clamped to 480..1080; pixel ratio read from the canvas by `Plugins/WebGL/NemesisPage.jslib`). Text keeps its size on every screen instead of shrinking with the canvas.
- HUD (`BossDebugOverlay`): plain-language "Boss brain" card (state and what it means for the player, next move and how sure, four move bars, stamina against the special's cost, moves per phase, opponent profile) and a decision heat map above it (last 24 decisions, probability per move, chosen move outlined, phase changes marked). The layout picks the richest tier that fits under the top card at 85 % scale or more, every frame: heat map + full card, heat map + compact card, compact card, or a one-line strip under the top card (phones, very small windows). The top card is 940 units wide (was 1280) and keeps clear of the touch MENU button. FPS line bottom left, controls card above it, key hint under the top card, centre titles below the top cards; the HUD fades out behind the start screen, settings and survey.
- Start card and study offer are laid out as a pair and scaled to fit; the offer card's text no longer runs under its buttons. Settings and survey panels scale to fit; the long graphics note wraps. Music and sound switches now animate (they did not before).
- Checked in the browser at 800x450, the default page size, 1600x1000 and a 740x360 touch phone: no overlaps. One fixed during the check (phase mix bars ran into the next label).
- Sound: every effect rebuilt from sines and filtered noise, low-passed under about 5 kHz, attacks of 3 to 4 ms, no square buzz or crackle. Spectral centroid of the hits about 1.4 kHz (the first blade version measured about 5.7 kHz), largest sample step under 0.1 (that version: 1.5). Music: softer hats, snare and kick click, arpeggio low-passed, whole mix low-passed at 8 to 9 kHz. In-game volumes lowered (hum 0.03 to 0.2). Not listened to by the assistant.
- Visual detail (`VisualFX`, by effects tier): drifting motes tinted by phase, a light pool on the floor under each fighter (the boss's swells on wind-ups), dust puffs on dashes and dodges.

## 2026-12-07: home screen, slow-motion pause, consent in the menu, adaptive Auto graphics (Ray: "Change the menu ... let the game play in the back ... static slowed ramp that looks cinematic when the game is paused. And put a consent there for testers")

- Home screen (`GameFlow`, rewritten): left column with the title, a one-line description and FIGHT / WATCH / SETTINGS (W/S or arrows, Enter, keys 1 to 3, tap or click), over a live AI-vs-AI fight at 0.3x. The title splits into red and blue copies for a moment on every hit in the background fight. On wide screens a "Live" card top right shows the background boss's current move and its four move probabilities. Letterbox bars, a dark gradient behind the column, staggered slide-in on open.
- Consent card on the home screen: "Help tune the boss", two equal buttons (NO THANKS, YES, SHARE), nothing preselected, plain text on what is sent and what is not. After a choice it shrinks to one line that opens Settings. Settings has a Privacy switch; switching it off deletes what was sent (`POST /forget` on the endpoint, tested locally) and drops the browser id. The old start card and the J-to-join offer are gone. No endpoint is set, so nothing is sent from any build.
- Slow-motion pause (`TimeDirector`, new): game speed eases to 0 in Fight mode (the player cannot be hit while paused), 0.15x in Watch mode, 0.3x on the home screen; back to 1x with a faster ease (about 0.25 s). Hit-stop and the survey keep control of time when active. While slowed, both fighters' rigidbodies interpolate so slow motion is smooth. Not created in eval, training or recording runs.
- Cinematic look while slowed: camera blends to a slow orbit around the fighters with a narrower field of view (subjects right of centre on the home screen); colour drains (saturation -70 paused, -28 home), film grain on High and Ultra, stronger vignette; sound pitch and volume drop, music quieter.
- Pause screen: titled PAUSED in play and SETTINGS from home, sections Graphics, Camera, Display and sound, Privacy, Mode, with RESUME (BACK) and MAIN MENU (Q). Damage numbers hide while a menu is open.
- Auto graphics now adapts (`QualityPresets.AutoTuner`): starts from the device guess as before, then measures frame times after a 4 s warm-up in 3 s windows (frames over 0.5 s skipped). Below 40 fps it steps down one preset; after two windows at 57 fps or more with p90 under 22 ms it steps up (to High at most on the web, Ultra on desktop); after any step down it does not step up again in that session. Settings shows what Auto is running and why.
- UI easing moved to unscaled time so menus animate while the fight is frozen.
- Checked: WebGL in the browser at the pane size, 1600x1000 and a 740x360 touch phone (home screen, Fight then Esc pause, Q to main menu, Watch pause, consent by keyboard, Settings from home), no console errors. Fixed during the check: consent text ran into its buttons, FPS line on the home screen, the fighters behind the pause text (scrim 0.62 to 0.74), frozen damage numbers over the pause title, home screen showing through Settings. Windows build: the 200-fight eval (v10 boss vs v9 hunter, seed 1) matched the 3.1 review run on all 201 rows, so the time and camera changes do not touch the fight. Not checked: mouse clicks on the menu (the test browser's clicks do not reach the game), a real phone, how it looks above 30 fps.

## 2026-12-07: AI sound effects in the game, full audit (Ray: "u pick the best ones and put it in game ... run a full audit, testing and check for UI, UX scalability issues, overload")

- Sound: Woosh-Flow (Sony AI, text to audio, run locally; test notes in `D:\AI-Tests\_results\sfx\notes.md`) takes for swings, hits, dashes and the boss dodge, cut to the game's timing (telegraph 0.45 s, attack 0.30 s), low-passed and matched in loudness (loudest 50 ms) to the synthesized sounds they replace, by `tools/woosh_sfx.py`. The player swing, boss hit on the player and boss dodge are pitch-shifted copies of the boss swing, hit and dash takes, so the set sounds like one family. The wind-ups stay synthesized: the Woosh take was centred near 170 Hz, too low for laptop and phone speakers, and it is the cue the player dodges on. First pass of the hits was too bright (spectral centroid about 2.4 kHz); low-passed harder to about 1 kHz (the synthesized ones were 1.4 kHz). The weights are CC BY-NC 4.0: credited in README, ASSETS, the page footer and the itch draft; `make_audio.py` now skips these sounds unless `--synth-all`. Not listened to by the assistant.
- Audit by a separate reviewer (read-only), 13 findings, all confirmed in the code and fixed except where noted:
  - Study: switching sharing off while a send was in flight crashed the send loop and could let the delete overtake the insert. Now the delete waits for the send, the endpoint keeps a `forgotten` table and refuses later events from those ids (tested on the local endpoint: late event refused, summary correct), a failed delete is retried on the next visit, and no survey event is queued after withdrawal.
  - Consent card and Settings switch are hidden when no endpoint is set (every build now): there is nothing to consent to.
  - Pause in Fight: time still eases to a stop (the look Ray asked for), and the player now takes no damage while the pause screen is open, so a swing already under way during the ramp cannot cost health. Eval and training are unaffected (the shield needs TimeDirector, which they do not create).
  - Survey: Settings no longer unblocks input under the survey, the touch MENU button hides under it, and the home screen ignores keys while it is open.
  - A new material leaked with every hit ring (the background fight runs forever on the home screen): one shared material now.
  - Web: no frame cap on Low (a cap makes the browser judder); `FindObjectOfType` no longer runs every frame in the camera; the HUD skips layout and text while hidden behind a menu; the home screen's live card and the settings menu stop building strings and arrays every frame; the consent decision is read once.
  - Scaling: the consent card sits beside the menu when there is room (phones in landscape included) instead of shrinking it; Settings closes the privacy gap when the study is off; the UI rescales on browser zoom; the touch joystick re-centres after rotation; the graphics note shows a short GPU name ("a desktop browser" on the web) instead of the full driver string, which ran into the next heading.
  - Not changed: no rate limit in the Worker itself (added to the going-live steps as a Cloudflare dashboard rule); Settings on a 360 px tall phone is still small (scale about 0.74 with the privacy row hidden).
- Performance probe (`PerfProbe.cs`, only with `-perfLog PATH`): Windows build, 1280x720 windowed, vsync off, 4.5 min: home screen at Low and Ultra, Watch at each preset, the Watch pause, then 90 s at Ultra. On the RTX 3080 every phase ran at the 260 Hz display limit (median 3.85 ms, 99th percentile at most 4.0 ms), one 50 ms frame at startup. Memory flat over the 90 s soak (managed 7.5 to 8.3 MB, Unity total 75.5 MB, no growth); about one gen-0 collection every 3 s in fights, none on the home screen. This says the game has headroom on this PC; it does not measure a weak laptop or phone. GPU peak 80 %, 52 C.
- 200-fight eval (v10 boss vs v9 hunter, seed 1) after the fixes: 201/201 rows identical to the 3.1 review run, 95 boss wins.
- Pushed to GitHub (Ray: "Looks good push"). New portfolio clip `media/nemesis31_two_fights_1080p60.mp4` (seeds 14 and 4, shipped boss and hunter, both fights match their headless runs); sent to HAWK with the web build path and the Woosh credit line (Ray: "send video clip to HAWK.. update in Portfolio"). Recording took 168 s on the GPU (68 %, 48 C) under Tinker's slot.

## 2026-12-08: player study endpoint live (Ray: "I will get the cloudfare ... do what u need. No payment stuff if possible. then finish everything and ask HAWK to push it live")

- Signed wrangler 4.171.1 in with six scopes only (account and user read, Workers, Workers scripts, Workers tail, D1). The default login also asks for billing write, so it was narrowed. The consent screen was approved in Ray's signed-in Edge, at his request.
- D1 `nemesis-study` (id in `study/wrangler.toml`), schema applied remotely. Worker `nemesis-study` deployed to `https://nemesis-study.mukulray.workers.dev` with a Rate Limiting binding (120 POSTs per 60 s, fixed key). The account had no workers.dev subdomain and the dashboard onboarding page returned 404, so `mukulray` was registered through the API. Everything is on the free plan.
- `window.NEMESIS_STUDY_URL` set in the WebGL template and in the existing `Builds/WebGL/index.html`. The game reads it at runtime, so the build from 81a28e2 is unchanged apart from that line.
- Live tests and the full opt-in, fight, survey, withdraw loop in the game: see docs/PLAYER_STUDY.md. The database was left empty. The rate limit did not trip on a 140-request burst; recorded as unverified.
- To check results: `curl https://nemesis-study.mukulray.workers.dev/summary` (per-arm totals, test rows excluded), or `npx wrangler d1 execute nemesis-study --remote --command "SELECT ..."` from `study/`.

## 2026-12-08: camera (Ray: "tf is that outro rotation loop, it makes me dizzy, also work on the camera angles")

- Menus and pause: the slow orbit, which also moved up and down and in and out, is replaced by held side-on two-shots. The camera takes the side with more room before the walls, turned 25 degrees toward the player's end, and pushes in about 6% over 14 s. It cuts to a new angle only when the fighters line up one behind the other, and at most every 5 s. Near a wall it rises and looks down instead of moving into the fighters (before, clamping x and z separately put it inside the capsules in the pause screen).
- End of a fight: when both fighters respawn the camera cuts to the new view instead of swinging across the arena.
- Third person: the turn toward the boss is damped (rate 1.2 to 4.5 per s, slower when the boss is within about 4 m), so the view no longer whips round when the boss passes the player.
- Checked in Edge on the new web build: the home screen holds its shots, the pause shot stays still with both fighters in frame, and after a respawn the view comes back clean behind the player. Still cramped: when the boss pins the player in a corner, the follow camera ends up close and steep.
- No eval rerun: eval, training and recording runs do not create the camera rig.
