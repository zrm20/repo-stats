ALTER TABLE players ADD COLUMN last_color TEXT;
ALTER TABLE round_players ADD COLUMN character_color TEXT;
PRAGMA user_version = 1;
