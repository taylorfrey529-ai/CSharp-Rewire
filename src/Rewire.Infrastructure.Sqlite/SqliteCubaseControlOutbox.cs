using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Rewire.Application;
using Rewire.Domain;

namespace Rewire.Infrastructure.Sqlite;

public sealed class SqliteCubaseControlOutbox : ICubaseControlOutbox
{
    private const int PendingState = 0;
    private readonly string _connectionString;

    public SqliteCubaseControlOutbox(string connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        _connectionString = connectionString;
    }

    public async ValueTask EnqueueAsync(
        CubaseControlEvent controlEvent,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(controlEvent);

        await using var connection = await OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO cubase_control_outbox (
                event_id,
                payload_json,
                state,
                attempt_count,
                available_at_utc,
                created_at_utc,
                updated_at_utc)
            VALUES (
                $eventId,
                $payload,
                $state,
                0,
                $availableAt,
                $createdAt,
                $updatedAt)
            ON CONFLICT(event_id) DO NOTHING;
            """;

        var now = DateTimeOffset.UtcNow;
        command.Parameters.AddWithValue("$eventId", controlEvent.EventId);
        command.Parameters.AddWithValue("$payload", JsonSerializer.Serialize(controlEvent));
        command.Parameters.AddWithValue("$state", PendingState);
        command.Parameters.AddWithValue("$availableAt", Format(now));
        command.Parameters.AddWithValue("$createdAt", Format(now));
        command.Parameters.AddWithValue("$updatedAt", Format(now));

        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private async ValueTask<SqliteConnection> OpenConnectionAsync(CancellationToken cancellationToken)
    {
        var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        await using var command = connection.CreateCommand();
        command.CommandText = """
            PRAGMA journal_mode = WAL;
            PRAGMA synchronous = FULL;

            CREATE TABLE IF NOT EXISTS cubase_control_outbox (
                event_id TEXT PRIMARY KEY,
                payload_json TEXT NOT NULL,
                state INTEGER NOT NULL,
                attempt_count INTEGER NOT NULL,
                available_at_utc TEXT NOT NULL,
                lease_owner TEXT NULL,
                lease_expires_at_utc TEXT NULL,
                last_error TEXT NULL,
                delivered_at_utc TEXT NULL,
                created_at_utc TEXT NOT NULL,
                updated_at_utc TEXT NOT NULL
            );

            CREATE INDEX IF NOT EXISTS ix_cubase_control_outbox_ready
                ON cubase_control_outbox (
                    state,
                    available_at_utc,
                    lease_expires_at_utc,
                    created_at_utc);
            """;
        await command.ExecuteNonQueryAsync(cancellationToken);
        return connection;
    }

    private static string Format(DateTimeOffset value) =>
        value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);
}
