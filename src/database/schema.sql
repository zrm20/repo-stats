CREATE TABLE IF NOT EXISTS players (
    steam_id TEXT PRIMARY KEY NOT NULL,
    display_name TEXT
);
CREATE TABLE IF NOT EXISTS runs (
    id TEXT PRIMARY KEY NOT NULL,
    started_at TEXT NOT NULL,
    ended_at TEXT,
    outcome TEXT
);
CREATE TABLE IF NOT EXISTS rounds (
    id TEXT PRIMARY KEY NOT NULL,
    run_id TEXT NOT NULL REFERENCES runs(id),
    round_number INTEGER NOT NULL,
    level TEXT NOT NULL,
    started_at TEXT NOT NULL,
    ended_at TEXT,
    outcome TEXT,
    UNIQUE (run_id, round_number)
);
CREATE TABLE IF NOT EXISTS round_players (
    round_id TEXT NOT NULL REFERENCES rounds(id),
    steam_id TEXT NOT NULL REFERENCES players(steam_id),
    PRIMARY KEY (round_id, steam_id)
);
CREATE TABLE IF NOT EXISTS events (
    id INTEGER PRIMARY KEY,
    round_id TEXT NOT NULL REFERENCES rounds(id),
    occurred_at TEXT NOT NULL,
    kind TEXT NOT NULL,
    amount REAL NOT NULL,
    player_id TEXT REFERENCES players(steam_id),
    last_grabber_id TEXT REFERENCES players(steam_id)
);
CREATE INDEX IF NOT EXISTS events_by_round ON events(round_id);
CREATE TABLE IF NOT EXISTS enemy_events (
    id INTEGER PRIMARY KEY,
    round_id TEXT NOT NULL REFERENCES rounds(id),
    occurred_at TEXT NOT NULL,
    kind TEXT NOT NULL CHECK (kind IN ('enemy_death', 'player_death')),
    enemy_name TEXT
);
CREATE INDEX IF NOT EXISTS enemy_events_by_round ON enemy_events(round_id);
CREATE VIEW IF NOT EXISTS round_enemy_recaps AS
    SELECT round_id, enemy_name,
           SUM(CASE WHEN kind = 'player_death' THEN 1 ELSE 0 END) AS player_kills,
           SUM(CASE WHEN kind = 'enemy_death' THEN 1 ELSE 0 END) AS enemy_deaths
    FROM enemy_events
    GROUP BY round_id, enemy_name;
CREATE VIEW IF NOT EXISTS round_value_recaps AS
    SELECT r.*, COALESCE(SUM(e.amount), 0) AS observed_value_loss,
           COUNT(e.id) AS value_loss_events
    FROM rounds r LEFT JOIN events e
        ON e.round_id = r.id AND e.kind = 'valuable_loss'
    GROUP BY r.id;
