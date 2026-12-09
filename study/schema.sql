-- Player study events (docs/PLAYER_STUDY.md). One row per event; no IP address, no user agent.
CREATE TABLE IF NOT EXISTS events (
  id          INTEGER PRIMARY KEY AUTOINCREMENT,
  received_at TEXT    NOT NULL,           -- UTC, ISO 8601, set by the endpoint
  kind        TEXT    NOT NULL,           -- fight | survey
  sid         TEXT    NOT NULL,           -- random id kept in the player's browser
  arm         TEXT    NOT NULL,           -- a30 | b31
  forced      INTEGER NOT NULL DEFAULT 0, -- 1 = arm forced by a test URL; leave out of the analysis
  build       TEXT    NOT NULL,
  payload     TEXT    NOT NULL            -- the whole event as JSON
);
CREATE INDEX IF NOT EXISTS events_arm ON events (arm, kind);

-- Ids whose owners switched sharing off. Their events are deleted and later ones are refused.
-- Holds only the random id, nothing else.
CREATE TABLE IF NOT EXISTS forgotten (
  sid TEXT PRIMARY KEY
);

-- Anonymous daily request counters (no ids): e_requests, e_stored, e_rejected, forget, summary.
CREATE TABLE IF NOT EXISTS daily (day TEXT NOT NULL, what TEXT NOT NULL, n INTEGER NOT NULL, PRIMARY KEY (day, what));
