# Player study: 3.0 boss vs 3.1 boss, played by people

Status (2026-12-07): built and tested locally. **Off in every build until an endpoint is set.** Not deployed, no data collected from anyone. Going live needs Ray's OK on three things listed at the end.

## Question

Every result so far comes from bots. The 3.1 review (docs/REVIEW_3_1.md) could not say which boss people beat more often, or which one they find fair. This study asks real players, blind.

## Design

- **Opt-in.** With an endpoint set, the home screen shows a "Help tune the boss" card with two equal buttons, NO THANKS and YES, SHARE; nothing is preselected and nothing is sent unless the player says yes. With no endpoint set (every build now) neither the card nor the Settings switch is shown, since there would be nothing to consent to. After a choice the card shrinks to one line. The choice can be changed at any time in Settings (Privacy). Switching it off asks the endpoint to delete every event sent under that browser's id (`POST /forget`) and drops the id. The delete waits for any send already in flight, the endpoint keeps the withdrawn id in a `forgotten` table and refuses later events from it, and if the request fails the id is kept in the browser and the delete is retried on the next visit.
- **Blind A/B.** On joining, the player is randomly and permanently (per browser) given one arm:
  - `a30`: the 3.0 boss (league v8, `Resources/Study/BossAgent30.onnx`) under the old special rule;
  - `b31`: the shipped 3.1 boss (league v10) under the 3.1 rule.
  The game does not say which. Players who decline or never answer get the shipped 3.1 boss.
- **Per fight** (Fight mode only): result, length, boss and player HP left, phase reached, damage taken in each phase, boss swings, hits and specials, the player's dashes, how many wind-ups were followed by a dash before the swing ended, and the median time from wind-up start to that dash.
- **Survey** after fights 1, 3 and 6: "Did that fight feel fair?" and "Would you fight this boss again?", 1 to 5. The game pauses until the player sends or skips (keys 1 to 5, Enter, Backspace).
- **Identity.** A random 16-character id stored in the browser. No names, no free text. The endpoint does not read or store IP addresses or user agents.

## Pieces

| File | What it does |
|---|---|
| `Unity Project/Assets/Scripts/Study.cs` | Consent (`SetConsent`, `Forget`), arm assignment, measurements, survey, sending (retries after the next fight) |
| `Unity Project/Assets/Plugins/WebGL/NemesisStudy.jslib` | Reads `window.NEMESIS_STUDY_URL` and the page query |
| `Unity Project/Assets/WebGLTemplates/Nemesis/index.html` | `window.NEMESIS_STUDY_URL = ""` (empty = off) |
| `study/worker.js`, `study/schema.sql`, `study/wrangler.toml` | Cloudflare Worker + D1 endpoint: `POST /e` (validated events), `POST /forget` (deletes one id's events), `GET /summary` (per-arm totals only) |
| `study/local_server.mjs` | Runs the same `worker.js` on `http://127.0.0.1:8787` with SQLite, for testing |
| `study/analyze.py` | Per-arm win rate with a player-level bootstrap interval, survey means |

Measurement code only listens to notification events (`BossAgent.TelegraphStarted`, `PlayerController.HumanDashed`, `CombatEvents.Hit`, `EpisodeStats.Ended`); nothing feeds back into the fight. The boss's model loading moved into `LoadModel()` so the study can swap it; a 200-fight eval (v10 boss vs v9 hunter, seed 1) gave the same 200 episodes as the review run, fight for fight.

Test hook: `?arm=a` or `?arm=b` in the page URL (desktop: `-studyArm a|b`) forces an arm; those events carry `forced=1` and the analysis drops them. Desktop builds take `-studyUrl URL`.

## Tested (2026-12-07)

- Endpoint, run locally through `local_server.mjs`: stores valid events, rejects malformed ones, CORS preflight answered, `/summary` correct.
- WebGL build, served locally with the URL pointed at the local endpoint: offer card shown (since replaced by the home screen card), J joins, arm `a30` assigned and the 3.0 model loaded; four fights recorded; survey appeared after fight 1 and paused the game; answers 4 and 2 stored as entered; with real key presses, 3 dashes, 2 wind-ups dashed and a 620 ms median reaction were recorded; `?arm=b` gave `arm=b31, forced=1`.
- `analyze.py` on the test data.
- `/forget` through `local_server.mjs`: with events from two ids stored, deleting one removed only that id's rows, `/summary` then showed only the other arm, a malformed id was refused.
- Not tested: a deployed Worker (no account), phones and touch, the survey buttons by mouse (the test browser's clicks do not reach the game; keys do), and what happens when PlayerPrefs storage is blocked (private browsing).

## How many players

Telling 35% from 50% boss wins needs about 170 fights per arm, 25% vs 45% about 85 (two-proportion estimate, alpha 0.05, power 0.8). Fights from one person are correlated, so more are needed in practice. The portfolio link alone is unlikely to get there; an itch.io page, a playtest subreddit post and a moderated session with friends probably would.

## Going live (needs Ray)

1. **OK to collect** anonymous gameplay data on the portfolio page and itch.io, and the consent wording on the home screen card (current text: "Share anonymous fight data (moves, hits, fight length) and two quick ratings, to compare two boss versions. No name, account or IP address. The game is the same either way. Change it anytime in Settings; switching it off also deletes what was sent.").
2. **A Cloudflare account** (free tier) to deploy the Worker, or another host for the same three routes (`/e`, `/forget`, `/summary`). Then:
   ```
   cd study
   npx wrangler d1 create nemesis-study        # paste the id into wrangler.toml
   npx wrangler d1 execute nemesis-study --remote --file schema.sql
   npx wrangler deploy
   ```
3. **Rate limit** the Worker's route in the Cloudflare dashboard (for example 60 requests per minute per IP), so nobody can fill the database.
4. **Set the URL** in the page: `window.NEMESIS_STUDY_URL = "https://nemesis-study.<account>.workers.dev"` (no rebuild needed, it is read at runtime).
