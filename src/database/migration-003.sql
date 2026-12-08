ALTER TABLE runs ADD COLUMN save_file TEXT;
CREATE INDEX runs_by_save_file ON runs(save_file);
PRAGMA user_version = 3;
