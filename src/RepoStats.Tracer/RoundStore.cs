using System;
using System.Globalization;
using static RepoStats.Tracer.SqliteDatabase;

namespace RepoStats.Tracer;

internal sealed class RoundStore : IDisposable
{
    private readonly SqliteDatabase db;
    private string? runId;
    private string? roundId;
    private string? nextLevel;
    private int roundNumber;

    internal RoundStore(string path)
    {
        db = new SqliteDatabase(path);
        try
        {
            db.Execute("PRAGMA foreign_keys = ON");
            Transaction(InitializeSchema);
        }
        catch
        {
            db.Dispose();
            throw;
        }
    }

    private void InitializeSchema()
    {
        db.Execute(@"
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
                CREATE VIEW IF NOT EXISTS round_value_recaps AS
                    SELECT r.*, COALESCE(SUM(e.amount), 0) AS observed_value_loss,
                           COUNT(e.id) AS value_loss_events
                    FROM rounds r LEFT JOIN events e
                        ON e.round_id = r.id AND e.kind = 'valuable_loss'
                    GROUP BY r.id;
            ");

        if (db.SchemaVersion() == 0)
        {
            db.Execute(@"
                ALTER TABLE players ADD COLUMN last_color TEXT;
                ALTER TABLE round_players ADD COLUMN character_color TEXT;
                PRAGMA user_version = 1;
            ");
        }
    }

    internal void ChangeLevel(string? playableLevel, bool completed, bool failed, DateTime time)
    {
        if (failed || playableLevel == null)
        {
            EndRun(failed ? "failed" : "left_playable_levels", Outcome(completed, failed), time);
        }
        else if (roundId != null)
        {
            db.Execute(CloseRound(Outcome(completed, failed), time));
            roundId = null;
        }

        nextLevel = playableLevel;
    }

    internal void StartRound(DateTime time)
    {
        if (nextLevel == null)
            return;

        string currentRun = runId ?? NewId();
        string currentRound = NewId();
        int number = roundNumber + 1;
        string started = Timestamp(time);
        string createRun = runId == null
            ? $"INSERT INTO runs (id, started_at) VALUES ({Literal(currentRun)}, {started});"
            : "";
        Transaction($@"
            {createRun}
            INSERT INTO rounds (id, run_id, round_number, level, started_at)
            VALUES ({Literal(currentRound)}, {Literal(currentRun)}, {number},
                    {Literal(nextLevel)}, {started});
        ");
        runId = currentRun;
        roundId = currentRound;
        roundNumber = number;
        nextLevel = null;
    }

    internal void RecordPlayer(string? id, string? name, string? color = null)
    {
        if (roundId == null || !IsSteamId(id))
            return;

        Transaction($@"
            {UpsertPlayer(id!, name, color)}
            INSERT OR IGNORE INTO round_players (round_id, steam_id)
            VALUES ({Literal(roundId)}, {Literal(id)});
            UPDATE round_players
            SET character_color = COALESCE({Literal(color)}, character_color)
            WHERE round_id = {Literal(roundId)} AND steam_id = {Literal(id)};
        ");
    }

    internal void RecordValueLoss(float amount, string? lastGrabberId, string? lastGrabberName, DateTime time)
    {
        if (roundId == null || amount <= 0 || float.IsNaN(amount) || float.IsInfinity(amount))
            return;

        string? grabber = IsSteamId(lastGrabberId) ? lastGrabberId : null;
        string value = amount.ToString("R", CultureInfo.InvariantCulture);
        string evidence = grabber == null ? "" : UpsertPlayer(grabber, lastGrabberName);
        Transaction($@"
            {evidence}
            INSERT INTO events (round_id, occurred_at, kind, amount, last_grabber_id)
            VALUES ({Literal(roundId)}, {Timestamp(time)}, 'valuable_loss', {value}, {Literal(grabber)});
        ");
    }

    internal void EndRun(string runOutcome, string roundOutcome, DateTime time)
    {
        if (runId != null)
        {
            Transaction($@"
                {CloseRound(roundOutcome, time)}
                UPDATE runs SET ended_at = {Timestamp(time)}, outcome = {Literal(runOutcome)}
                WHERE id = {Literal(runId)};
            ");
        }

        nextLevel = null;
        runId = null;
        roundId = null;
        roundNumber = 0;
    }

    private string CloseRound(string outcome, DateTime time) => roundId == null ? "" : $@"
        UPDATE rounds SET ended_at = {Timestamp(time)}, outcome = {Literal(outcome)}
        WHERE id = {Literal(roundId)};
    ";

    private void Transaction(string sql) => Transaction(() => db.Execute(sql));

    private void Transaction(Action action)
    {
        db.Execute("BEGIN IMMEDIATE");
        try
        {
            action();
            db.Execute("COMMIT");
        }
        catch
        {
            db.Execute("ROLLBACK");
            throw;
        }
    }

    private static string UpsertPlayer(string id, string? name, string? color = null) => $@"
        INSERT OR IGNORE INTO players (steam_id) VALUES ({Literal(id)});
        UPDATE players
        SET display_name = COALESCE({Literal(name)}, display_name),
            last_color = COALESCE({Literal(color)}, last_color)
        WHERE steam_id = {Literal(id)};
    ";

    private static bool IsSteamId(string? id) =>
        ulong.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out ulong parsed) && parsed != 0;

    private static string Outcome(bool completed, bool failed) =>
        failed ? "failed" : completed ? "completed" : "interrupted";

    private static string Timestamp(DateTime time) => Literal(time.ToString("O", CultureInfo.InvariantCulture));
    private static string NewId() => Guid.NewGuid().ToString("N");

    public void Dispose() => db.Dispose();
}
