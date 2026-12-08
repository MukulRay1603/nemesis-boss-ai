# Third-party assets

Every external asset, where it came from, its licence, and where it is used. Downloaded 2026-11-24 with Ray's approval into `D:\Projects\Nemesis\asset-staging\` (outside the repo); files copied into the Unity project are listed under "Used in".

| Asset | Author | Source | Licence | Size | Used in |
|---|---|---|---|---|---|
| KayKit Character Pack: Skeletons 1.0 (Skeleton_Warrior, 95 animations) | Kay Lousberg | github.com/KayKit-Game-Assets/KayKit-Character-Pack-Skeletons-1.0 (commit 15b62b9), mirrored in the Godot asset library | CC0 1.0 (LICENSE.txt in pack) | 26 MB extracted | planned: boss model |
| KayKit Character Pack: Adventurers 1.0 (Knight, 76 animations) | Kay Lousberg | github.com/KayKit-Game-Assets/KayKit-Character-Pack-Adventures-1.0 (commit 672074b) | CC0 1.0 | 24 MB extracted | planned: hunter model |
| KayKit Character Animations 1.2 | Kay Lousberg | opengameart.org/content/kaykit-character-animations | CC0 1.0 | 8.0 MB zip | reference / spare animations |
| LowPoly Animated Knight | Quaternius | opengameart.org/content/lowpoly-animated-knight | CC0 1.0 | 2.5 MB zip | not used yet (alternative) |

CC0 requires no attribution. The README credits the authors anyway.

To add an asset: record it here first (source URL, licence text checked, size), then copy only the files actually used into `Unity Project/Assets/ThirdParty/<pack>/` together with its licence file.

## Generated sound effects (2026-12-07)

| Asset | Made with | Source | Licence | Used in |
|---|---|---|---|---|
| boss_swing, player_swing, hit_boss, hit_player, hit_special, dash, boss_dodge (`Resources/Audio/`) | Woosh-Flow v1.0.0, Sony AI (text to audio), run locally on the RTX 3080; prompts in `D:\AI-Tests\_results\sfx
otes.md` and the cut/filter settings in `tools/woosh_sfx.py` | github.com/SonyResearch/Woosh, release v1.0.0 | Model weights CC BY-NC 4.0 (README, License section): non-commercial use, credit required. Code MIT. | Fight sounds, web and desktop builds |

Ray asked for the AI versions in the game (2026-12-07, "u pick the best ones and put it in game"). The two wind-ups stay synthesized (the Woosh take was too low to hear on small speakers). Credit is in the README and the web page footer. Before any commercial release (paid, ads, store), run `python tools/make_audio.py --synth-all` to go back to the synthesized sounds.
