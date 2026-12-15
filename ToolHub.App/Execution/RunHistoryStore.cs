using System.Globalization;
using Microsoft.Data.Sqlite;
using ToolHub.App.Models;

namespace ToolHub.App;

internal sealed class RunHistoryStore
{
    private const int CurrentSchemaVersion = 1;

    private readonly string _databasePath;

    internal RunHistoryStore(string databasePath)
    {
        _databasePath = databasePath;
        Initialize();
        MarkInterruptedRuns();
    }

    internal void Upsert(RunInfo run)
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO run_history
                (run_id, tool_id, tool_name, status, start_time, end_time, exit_code, pid)
            VALUES
                ($runId, $toolId, $toolName, $status, $startTime, $endTime, $exitCode, $pid)
            ON CONFLICT(run_id) DO UPDATE SET
                tool_id = excluded.tool_id,
                tool_name = excluded.tool_name,
                status = excluded.status,
                start_time = excluded.start_time,
                end_time = excluded.end_time,
                exit_code = excluded.exit_code,
                pid = excluded.pid;
            """;
        command.Parameters.AddWithValue("$runId", run.RunId);
        command.Parameters.AddWithValue("$toolId", run.ToolId);
        command.Parameters.AddWithValue("$toolName", run.ToolName);
        command.Parameters.AddWithValue("$status", run.Status);
        command.Parameters.AddWithValue("$startTime", run.StartTime.ToString("O", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("$endTime", run.EndTime is null
            ? DBNull.Value
            : run.EndTime.Value.ToString("O", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("$exitCode", (object?)run.ExitCode ?? DBNull.Value);
        command.Parameters.AddWithValue("$pid", (object?)run.Pid ?? DBNull.Value);
        command.ExecuteNonQuery();
    }

    internal IReadOnlyList<RunInfo> GetRecent(int maxCount)
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT run_id, tool_id, tool_name, status, start_time, end_time, exit_code, pid
            FROM run_history
            ORDER BY start_time DESC
            LIMIT $limit;
            """;
        command.Parameters.AddWithValue("$limit", Math.Max(1, maxCount));

        var runs = new List<RunInfo>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            runs.Add(new RunInfo
            {
                RunId = reader.GetString(0),
                ToolId = reader.GetString(1),
                ToolName = reader.GetString(2),
                Status = reader.GetString(3),
                StartTime = DateTimeOffset.Parse(reader.GetString(4), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
                EndTime = reader.IsDBNull(5)
                    ? null
                    : DateTimeOffset.Parse(reader.GetString(5), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
                ExitCode = reader.IsDBNull(6) ? null : reader.GetInt32(6),
                Pid = reader.IsDBNull(7) ? null : reader.GetInt32(7)
            });
        }

        return runs;
    }

    internal void TrimCompleted(int maxCount)
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            DELETE FROM run_history
            WHERE run_id IN (
                SELECT run_id
                FROM run_history
                WHERE status <> $running
                ORDER BY start_time DESC
                LIMIT -1 OFFSET $limit
            );
            """;
        command.Parameters.AddWithValue("$running", RunStates.Running);
        command.Parameters.AddWithValue("$limit", Math.Max(1, maxCount));
        command.ExecuteNonQuery();
    }

    private void Initialize()
    {
        var directory = Path.GetDirectoryName(_databasePath) ?? Directory.GetCurrentDirectory();
        Directory.CreateDirectory(directory);

        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            PRAGMA journal_mode = WAL;
            CREATE TABLE IF NOT EXISTS metadata (key TEXT PRIMARY KEY, value TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS run_history (
                run_id TEXT PRIMARY KEY,
                tool_id TEXT NOT NULL,
                tool_name TEXT NOT NULL,
                status TEXT NOT NULL,
                start_time TEXT NOT NULL,
                end_time TEXT NULL,
                exit_code INTEGER NULL,
                pid INTEGER NULL
            );
            CREATE INDEX IF NOT EXISTS idx_run_history_start_time
                ON run_history(start_time DESC);
            INSERT INTO metadata(key, value) VALUES ('runHistorySchemaVersion', $version)
                ON CONFLICT(key) DO NOTHING;
            """;
        command.Parameters.AddWithValue("$version", CurrentSchemaVersion.ToString(CultureInfo.InvariantCulture));
        command.ExecuteNonQuery();

        using var versionCommand = connection.CreateCommand();
        versionCommand.CommandText = "SELECT value FROM metadata WHERE key = 'runHistorySchemaVersion' LIMIT 1;";
        var storedVersion = Convert.ToInt32(versionCommand.ExecuteScalar(), CultureInfo.InvariantCulture);
        if (storedVersion > CurrentSchemaVersion)
        {
            throw new InvalidDataException(
                $"Run history schema version {storedVersion} is newer than supported version {CurrentSchemaVersion}."
            );
        }
    }

    private void MarkInterruptedRuns()
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE run_history
            SET status = $failed, end_time = $endTime, exit_code = NULL, pid = NULL
            WHERE status = $running;
            """;
        command.Parameters.AddWithValue("$failed", RunStates.Failed);
        command.Parameters.AddWithValue("$running", RunStates.Running);
        command.Parameters.AddWithValue("$endTime", DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture));
        command.ExecuteNonQuery();
    }

    private SqliteConnection OpenConnection()
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = _databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Private,
            Pooling = false,
            DefaultTimeout = 5
        }.ToString());
        connection.Open();
        return connection;
    }
}
