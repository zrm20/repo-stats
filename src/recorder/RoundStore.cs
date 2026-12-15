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
        db.ExecuteResource("schema.sql");

        if (db.SchemaVersion() == 0)
        {
            db.ExecuteResource("migration-001.sql");
        }
        if (db.SchemaVersion() == 1)
        {
            db.ExecuteResource("migration-002.sql");
        }
        if (db.SchemaVersion() == 2)
        {
            db.ExecuteResource("migration-003.sql");
        }
        if (db.SchemaVersion() == 3)
        {
            db.ExecuteResource("migration-004.sql");
        }
        if (db.SchemaVersion() == 4)
        {
            db.ExecuteResource("migration-005.sql");
        }
    }

    internal void RememberSave(string? saveFile)
    {
        if (runId == null || string.IsNullOrWhiteSpace(saveFile))
            return;
        db.Execute($@"
            UPDATE runs SET save_file = {Literal(saveFile)}
            WHERE id = {Literal(runId)} AND save_file IS NULL;
        ");
    }

    internal void ResumeRun(string saveFile, int levelsCompleted, DateTime time)
    {
        if (runId != null)
            return;
        string? resumedId = null;
        int resumedRound = 0;
        Transaction(() =>
        {
            string? savedRun = db.Scalar($@"
                SELECT r.id FROM runs r
                WHERE r.save_file = {Literal(saveFile)}
                ORDER BY r.started_at DESC LIMIT 1;
            ");
            if (savedRun == null)
                return;
            string? outcome = db.Scalar($"SELECT outcome FROM runs WHERE id = {Literal(savedRun)};");
            if (outcome is "failed" or "reset")
                return;
            string rounds = $"FROM rounds WHERE run_id = {Literal(savedRun)}";
            int completed = int.Parse(db.Scalar($"SELECT COUNT(*) {rounds} AND outcome = 'completed';")!,
                CultureInfo.InvariantCulture);
            if (completed != levelsCompleted)
                return;
            int lastRound = int.Parse(db.Scalar($"SELECT MAX(round_number) {rounds};")!,
                CultureInfo.InvariantCulture);
            db.Execute($@"
                UPDATE rounds SET ended_at = {Timestamp(time)}, outcome = 'interrupted'
                WHERE run_id = {Literal(savedRun)} AND ended_at IS NULL;
                UPDATE runs SET ended_at = NULL, outcome = NULL WHERE id = {Literal(savedRun)};
            ");
            resumedId = savedRun;
            resumedRound = lastRound;
        });
        runId = resumedId;
        roundNumber = resumedRound;
    }

    internal void ChangeLevel(string? playableLevel, bool betweenRounds, bool completed, bool failed, DateTime time)
    {
        if (failed)
        {
            EndRun("failed", "failed", time);
        }
        else if (playableLevel == null && !betweenRounds)
        {
            EndRun("left_playable_levels", Outcome(completed), time);
            return;
        }
        else if (roundId != null)
        {
            db.Execute(CloseRound(Outcome(completed), time));
            roundId = null;
        }

        nextLevel = playableLevel;
    }

    internal void StartRound(DateTime time, string? saveFile)
    {
        if (nextLevel == null)
            return;

        string currentRun = runId ?? NewId();
        string currentRound = NewId();
        int number = roundNumber + 1;
        string started = Timestamp(time);
        string createRun = runId == null
            ? $"INSERT INTO runs (id, started_at, save_file) VALUES ({Literal(currentRun)}, {started}, {Literal(saveFile)});"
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

    internal void RecordEnemyEvent(string kind, string? enemyName, DateTime time,
        string? victimId = null, string? victimName = null,
        string? killerId = null, string? killerName = null)
    {
        if (roundId == null)
            return;

        string? victim = IsSteamId(victimId) ? victimId : null;
        string? killer = IsSteamId(killerId) ? killerId : null;
        string evidence = victim == null ? "" : UpsertPlayer(victim, victimName);
        if (killer != null)
            evidence += UpsertPlayer(killer, killerName);
        Transaction($@"
            {evidence}
            INSERT INTO enemy_events (round_id, occurred_at, kind, enemy_name, victim_steam_id, killer_steam_id)
            VALUES ({Literal(roundId)}, {Timestamp(time)}, {Literal(kind)},
                    {Literal(string.IsNullOrWhiteSpace(enemyName) ? null : enemyName)}, {Literal(victim)}, {Literal(killer)});
        ");
    }

    internal void RecordWeaponEvent(string kind, string weapon, int damage, DateTime time,
        string? playerId, string? playerName)
    {
        if (roundId == null)
            return;

        string? player = IsSteamId(playerId) ? playerId : null;
        string evidence = player == null ? "" : UpsertPlayer(player, playerName);
        Transaction($@"
            {evidence}
            INSERT INTO weapon_events (round_id, occurred_at, player_steam_id, weapon, kind, damage)
            VALUES ({Literal(roundId)}, {Timestamp(time)}, {Literal(player)}, {Literal(weapon)},
                    {Literal(kind)}, {damage.ToString(CultureInfo.InvariantCulture)});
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

    private static string Outcome(bool completed) => completed ? "completed" : "interrupted";

    private static string Timestamp(DateTime time) => Literal(time.ToString("O", CultureInfo.InvariantCulture));
    private static string NewId() => Guid.NewGuid().ToString("N");

    public void Dispose() => db.Dispose();
}
