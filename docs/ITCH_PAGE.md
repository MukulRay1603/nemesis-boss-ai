# itch.io page draft (not published)

Draft for BEYOND_PORTFOLIO item 8. Publishing needs Ray's OK and an itch.io account (D-017 chose an unlisted portfolio page; itch.io would be a second, public home). Upload: zip of `Unity Project/Builds/WebGL` (gzip with decompression fallback, works on itch.io without special headers), kind "HTML", viewport 1280 x 720, fullscreen button on.

## Title

Nemesis: a boss that learned to fight

## Short description

A one-on-one boss fight where every boss move is chosen by a neural network trained with reinforcement learning. Fight it, or watch it fight an AI hunter.

## Page text

Nemesis is a boss fight in Unity. The boss does not run a script: every time it is free to act, a small policy network reads 20 numbers about the fight and picks one of four moves (wait, attack, dodge, special). The network was trained with PPO in a self-play league against a second network, a hunter that has the player's moves and a human-like reaction delay of 0.16 to 0.30 s.

**Fight:** WASD to move, Space or click to attack, Shift to dash (a short window where hits miss you). Touch controls on phones.
**Watch:** the trained hunter fights the boss.
**Tab** shows what the boss is thinking: the probability it gave each move at its last decision.

The boss speeds up below two-thirds and one-third of its health. Its special attack hits twice as hard and costs stamina whether it lands or not.

Measured in the real build over 600 fights against the strongest earlier hunter, the boss wins 48%. How it does against people is the open question; if the page offers to "help test this boss", joining sends anonymous fight results and asks two questions, and nothing else.

Music, wind-ups and the blade hum are synthesized from code; swings, hits and dashes were generated with Woosh (Sony AI, CC BY-NC 4.0, non-commercial). Source, training code and every evaluation: github.com/MukulRay1603/nemesis-boss-ai

## Tags

ai, boss-battle, machine-learning, reinforcement-learning, unity, webgl, action, singleplayer

## Notes before publishing

- The study line above only belongs on the page once the study is live (docs/PLAYER_STUDY.md); remove it otherwise.
- Screenshot candidates: `media/preview.png`, stills from `media/nemesis3_two_fights_1080p60.mp4` (recorded before 3.1 and before sound; re-record for the page).
