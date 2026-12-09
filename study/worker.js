// Player study endpoint (docs/PLAYER_STUDY.md): a Cloudflare Worker with a D1 database bound as DB.
//   POST /e        body {"events":[...]} from the game (Study.cs), up to 50 events
//   GET  /summary  per-arm counts and win rates, no raw rows
// Stores only what the game sends after validation. Does not read or store IP addresses or user agents.

const KINDS = new Set(["fight", "survey"]);
const ARMS = new Set(["a30", "b31"]);
const OUTCOMES = new Set(["BOSS_WIN", "PLAYER_WIN", "TIMEOUT"]);
const CORS = {
  "Access-Control-Allow-Origin": "*",
  "Access-Control-Allow-Methods": "GET, POST, OPTIONS",
  "Access-Control-Allow-Headers": "Content-Type",
};

function json(obj, status = 200) {
  return new Response(JSON.stringify(obj), { status, headers: { "Content-Type": "application/json", ...CORS } });
}

const num = (v, lo, hi) => typeof v === "number" && Number.isFinite(v) && v >= lo && v <= hi;
const str = (v, max) => typeof v === "string" && v.length > 0 && v.length <= max && /^[A-Za-z0-9._-]+$/.test(v);

// Anonymous daily counters (route and outcome only, no ids), so an empty table can be told apart
// from requests that arrived but were rejected.
async function count(env, what, n = 1) {
  if (!n) return;
  const day = new Date().toISOString().slice(0, 10);
  try {
    await env.DB.prepare("INSERT INTO daily (day, what, n) VALUES (?, ?, ?) ON CONFLICT(day, what) DO UPDATE SET n = n + excluded.n")
      .bind(day, what, n).run();
  } catch { /* counting must never break a request */ }
}

function clean(e) {
  if (!e || typeof e !== "object" || !KINDS.has(e.kind) || !ARMS.has(e.arm)) return null;
  if (!str(e.sid, 32) || !str(e.build, 32) || !num(e.n, 1, 100000)) return null;
  const base = { kind: e.kind, v: 1, build: e.build, sid: e.sid, arm: e.arm,
                 forced: e.forced === 1 ? 1 : 0, touch: e.touch === 1 ? 1 : 0, n: e.n };
  if (e.kind === "survey") {
    if (!num(e.fair, 0, 5) || !num(e.again, 0, 5)) return null;
    return { ...base, fair: e.fair, again: e.again };
  }
  if (!OUTCOMES.has(e.outcome) || !num(e.dur, 0, 200) || !num(e.boss_hp, 0, 1000) ||
      !num(e.player_hp, 0, 1000) || !num(e.phase, 0, 2) || !Array.isArray(e.dmg_p) || e.dmg_p.length !== 3 ||
      !e.dmg_p.every((d) => num(d, 0, 10000))) return null;
  const ints = ["swings", "hits", "specials", "dashes", "teles", "teles_dashed"];
  if (!ints.every((k) => num(e[k], 0, 10000)) || !num(e.react_med_ms, -1, 5000)) return null;
  const out = { ...base, outcome: e.outcome, dur: e.dur, boss_hp: e.boss_hp, player_hp: e.player_hp,
                phase: e.phase, dmg_p: e.dmg_p, react_med_ms: e.react_med_ms };
  for (const k of ints) out[k] = e[k];
  return out;
}

export default {
  async fetch(request, env) {
    const url = new URL(request.url);
    if (request.method === "OPTIONS") return new Response(null, { headers: CORS });

    // Global write limit (Workers Rate Limiting binding, per Cloudflare location).
    // Keyed on a fixed string, so no IP or other client detail is read.
    if (request.method === "POST" && env.LIMIT) {
      const { success } = await env.LIMIT.limit({ key: "all" });
      if (!success) return json({ error: "busy" }, 429);
    }

    if (request.method === "POST" && url.pathname === "/e") {
      const text = await request.text();
      if (text.length > 64 * 1024) return json({ error: "too large" }, 413);
      let body;
      try { body = JSON.parse(text); } catch { return json({ error: "bad json" }, 400); }
      const events = Array.isArray(body && body.events) ? body.events.slice(0, 50) : [];
      const now = new Date().toISOString();
      let rows = events.map(clean).filter(Boolean);
      if (rows.length) {
        // Ids that asked to be forgotten stay forgotten: drop late events from them (a send that was
        // in flight when the player switched sharing off).
        const sids = [...new Set(rows.map((r) => r.sid))];
        const { results } = await env.DB.prepare(
          `SELECT sid FROM forgotten WHERE sid IN (${sids.map(() => "?").join(",")})`).bind(...sids).all();
        const gone = new Set((results || []).map((x) => x.sid));
        rows = rows.filter((r) => !gone.has(r.sid));
      }
      if (rows.length) {
        const stmt = env.DB.prepare(
          "INSERT INTO events (received_at, kind, sid, arm, forced, build, payload) VALUES (?, ?, ?, ?, ?, ?, ?)");
        await env.DB.batch(rows.map((r) => stmt.bind(now, r.kind, r.sid, r.arm, r.forced, r.build, JSON.stringify(r))));
      }
      await count(env, "e_requests");
      await count(env, "e_stored", rows.length);
      await count(env, "e_rejected", events.length - rows.length);
      return json({ stored: rows.length, rejected: events.length - rows.length });
    }

    // Withdrawal: the player switched sharing off; delete every event sent under their random id.
    if (request.method === "POST" && url.pathname === "/forget") {
      let body;
      try { body = JSON.parse(await request.text()); } catch { return json({ error: "bad json" }, 400); }
      const sid = body && typeof body.sid === "string" ? body.sid : "";
      if (!/^[0-9a-f]{16}$/.test(sid)) return json({ error: "bad sid" }, 400);
      await env.DB.prepare("INSERT OR IGNORE INTO forgotten (sid) VALUES (?)").bind(sid).run();
      const r = await env.DB.prepare("DELETE FROM events WHERE sid = ?").bind(sid).run();
      await count(env, "forget");
      return json({ deleted: (r && (r.meta ? r.meta.changes : r.changes)) || 0 });
    }

    if (request.method === "GET" && url.pathname === "/summary") {
      const { results } = await env.DB.prepare(
        `SELECT arm,
                COUNT(DISTINCT sid) AS players,
                SUM(kind = 'fight') AS fights,
                SUM(kind = 'fight' AND json_extract(payload, '$.outcome') = 'BOSS_WIN') AS boss_wins,
                AVG(CASE WHEN kind = 'survey' AND json_extract(payload, '$.fair') > 0 THEN json_extract(payload, '$.fair') END) AS fair_avg,
                AVG(CASE WHEN kind = 'survey' AND json_extract(payload, '$.again') > 0 THEN json_extract(payload, '$.again') END) AS again_avg
         FROM events WHERE forced = 0 GROUP BY arm`).all();
      await count(env, "summary");
      const days = await env.DB.prepare("SELECT day, what, n FROM daily ORDER BY day DESC, what LIMIT 60").all();
      return json({ arms: results, daily: days.results || [] });
    }

    return json({ error: "not found" }, 404);
  },
};
