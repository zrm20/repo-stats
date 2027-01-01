ALTER TABLE enemy_events ADD COLUMN killer_steam_id TEXT REFERENCES players(steam_id);
PRAGMA user_version = 5;
