# Taking Nemesis past a portfolio project

Written 2026-12-07. Research notes and a ranked plan. Nothing here is built yet; every item is a proposal for Ray to accept or drop (D-004).

## The one gap that matters

Every number Nemesis has comes from bots. The 3.1 review ended with the same open item as the README's known issue 5: the boss has never been measured against people. The slowed hunter is a stand-in, and the review itself says it may be a poor one.

The projects this one would be compared with closed that gap first. Sony's GT Sophy was tuned against human testers every week or two before its rematch with top drivers, and its team said the hard part was sportsmanship, which only people could judge ([MIT Technology Review](https://www.technologyreview.com/2022/07/19/1056176/sonys-racing-ai-destroyed-its-human-competitors-by-being-nice-and-fast/), [Sony AI blog](https://ai.sony/blog/dont-cross-that-line-how-our-ai-agent-learned-sportsmanship)). Studies of game agents find that players judge an AI on perceived fairness and intelligence more than on raw skill ([TU Delft thesis](https://repository.tudelft.nl/record/uuid:6b85728c-e986-4f41-97a6-58f7e647818d), [Navigates Like Me, arXiv 2303.02160](https://arxiv.org/pdf/2303.02160)).

Most hobby RL boss projects stop at "it learned to win" (for example [ML Agent Boss Fight](https://marctved.itch.io/mlagent), [NeuroReality](https://tojak.itch.io/neuroreality)). Nemesis is already past that: it has measured evaluation, a league, exploiters and a review that changed its own claims. Real-player data would make it a small study instead of a demo.

## Ranked plan

### 1. Turn the web build into a player study (highest value)

- **Blind A/B.** Each new visitor is randomly given the 3.0 boss (v8, old rule) or the 3.1 boss (v10, new rule). The page does not say which. This answers the question the review could not: which boss do people beat more often, and which do they find fair?
- **What to log, anonymously and only with opt-in:** a random session id, which boss, the result of each fight, its length, the phase reached, the player's damage taken per phase, and the time from each boss wind-up to the player's dash. No names, no IP addresses stored.
- **Two questions after a fight:** "Did that feel fair?" and "Would you fight it again?" (1 to 5).
- **Backend:** a small HTTPS endpoint that takes batched JSON (a Cloudflare Worker writing to D1 or Supabase are both common patterns; I have not checked current free-tier limits). The WebGL build needs a small `.jslib` sender. Unity Analytics and GameAnalytics also support WebGL, but a custom endpoint keeps the data in your hands.
- **How many fights:** telling 35% from 50% boss wins needs roughly 170 fights per boss; 25% vs 45% needs roughly 85. Fights by the same person are correlated, so real needs are higher. A portfolio link alone will not get there; a post on itch.io or a playtest subreddit, plus a moderated session with 8 to 10 friends, probably would.
- **Effort:** about 2 days of code (Unity sender, endpoint, consent line, dashboard query). No training.
- **Ray decides:** whether data collection is acceptable on the portfolio page, the consent wording, and where the data lives.

### 2. Check whether the bot stand-in predicts people

With item 1's data, compare human dash timing to the hunter's 0.16 to 0.30 s lag, and human win rates to the slowed-hunter rates (71% to 77% boss wins for 3.1). Either result is worth reporting: if the proxy holds, the cheap bot eval is validated; if it fails, the README learns by how much. Effort: an afternoon once data exists.

### 3. Put a human-like opponent in the league

Log the hunter's 19 observations and the human's action every 0.2 s (about 20 floats per step, small). Train a behaviour-cloned "human hunter" from it and add it to the league, so the boss trains against how people actually play. This follows a 2024 fighting-game paper that pairs an imitation agent of the player with an RL agent trained to beat it ([Personalized DDA, arXiv 2408.06818](https://arxiv.org/pdf/2408.06818)). Effort: 1 to 2 days of code, then a training run (needs Ray's OK for multi-hour runs). Depends on item 1.

### 4. Difficulty that matches the player

Nemesis already has a ladder of checkpoints (v6 to v10) with measured strength. Cheapest version: pick the boss checkpoint from the player's first fight (win fast, get a harder boss). Fuller version: train one boss with a difficulty input. Measured against item 1's "would you fight it again". Effort: half a day for the ladder; a retrain for the conditioned boss.

### 5. Fix the variety loss

The review found 3.1 uses two moves (about 80% attack, 20% special) and never waits or dodges. Published options: train a set of bosses with similar strength and different styles (Halina and Guzdial's diversity-based deep RL for fighting games is the closest match I found, but I have no confirmed link for it; see also [Diverse Behavior Is What Game AI Needs, arXiv 1910.09022](https://arxiv.org/pdf/1910.09022) and [MAP-Elites playstyles, arXiv 2104.08641](https://arxiv.org/pdf/2104.08641)), or add a small entropy floor per phase. Success test: action entropy back near 3.0's 1.4 bits without losing the 48% vs the v9 hunter. Effort: a retrain; Ray decides (D-004).

### 6. Make exploitability a release gate

The 30-minute exploiter in the review is the approximate-exploitability method from the literature ([Timbers et al., arXiv 2004.09677](https://arxiv.org/pdf/2004.09677); AlphaStar's main exploiters work the same way). Script it so every candidate boss gets the same exploiter run and a pass or fail line before it can ship. Riot's RL job listings ask for applying RL to production problems and for model telemetry ([Riot Games listing](https://www.riotgames.com/en/work-with-us/job/8104456)); a release gate is that skill in a form someone can read in a minute. Effort: 1 day, then 30 min of training per candidate.

### 7. Write it up

- A short technical report on arXiv, or a submission to the IEEE Conference on Games. CoG 2026 took full and auxiliary papers ([CoG 2026 CFP](https://cog2026.fdi.ucm.es/cfp)); I could not confirm the 2027 dates from an official page.
- The best story is the measured one: the train/deploy mismatch, the timer exploit, the free missed special, and a review that cut its own claims. Items 1 and 2 would give it a human result, which a paper needs.
- Effort: about a week of writing once items 1 and 2 have data.

### 8. Ship it as a game page

An itch.io page with the web build, after moving the eval-only models out of `Resources` (known issue 4). Low effort, and it is the main source of players for item 1.

## What I would not spend time on

- More visual polish. The presentation is already beyond what the AI work needs.
- Expanding the LLM taunts. It reads as a gimmick next to the RL work, and needs an API key at runtime.
- Bigger training runs before item 1. Without human data there is no way to tell whether a stronger boss is a better one.

## Order

1 and 8 together, then 2. Then 3 or 5 depending on what the human data shows (if people lose too often, 4 first). 6 can happen any time. 7 last.

## What this rests on

- Checked: the repo state (README known issues, REVIEW_3_1 open items), and each linked page's search summary.
- Not checked: free-tier limits of any backend, the CoG 2027 deadline, full text of the linked papers (summaries only). Sample sizes are a standard two-proportion estimate (alpha 0.05, power 0.8), not a full power analysis.
