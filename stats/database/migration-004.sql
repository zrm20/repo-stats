CREATE TABLE weapon_events (
    id INTEGER PRIMARY KEY,
    round_id TEXT NOT NULL REFERENCES rounds(id),
    occurred_at TEXT NOT NULL,
    player_steam_id TEXT REFERENCES players(steam_id),
    weapon TEXT NOT NULL,
    kind TEXT NOT NULL CHECK (kind IN ('shot', 'gun_hit', 'melee_hit')),
    damage INTEGER NOT NULL CHECK (
        (kind = 'shot' AND damage = 0) OR (kind IN ('gun_hit', 'melee_hit') AND damage > 0)
    )
);
CREATE INDEX weapon_events_round ON weapon_events(round_id);
PRAGMA user_version = 4;
