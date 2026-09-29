using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Rewire.Application;
using Rewire.Domain;

namespace Rewire.Infrastructure.Sqlite;

public sealed class SqliteGameActionOutbox : IGameActionOutbox
{
    private const int PendingState = 0;
    private readonly string _connectionString;

    public SqliteGameActionOutbox(string connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        _connectionString = connectionString;
    }

    public async ValueTask EnqueueAsync(
        WowGameAction action,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(action);

        await using var connection = await OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO wow_game_action_outbox (
                action_id,
                source_event_id,
                payload_json,
                state,
                attempt_count,
                available_at_utc,
                created_at_utc,
                updated_at_utc)
            VALUES (
                $actionId,
                $sourceEventId,
                $payload,
                $state,
                0,
                $availableAt,
                $createdAt,
                $updatedAt)
            ON CONFLICT(action_id) DO NOTHING;
            """;

        var now = DateTimeOffset.UtcNow;
        command.Parameters.AddWithValue("$actionId", action.ActionId);
        command.Parameters.AddWithValue("$sourceEventId", action.SourceEventId);
        command.Parameters.AddWithValue("$payload", JsonSerializer.Serialize(action));
        command.Parameters.AddWithValue("$state", PendingState);
        command.Parameters.AddWithValue("$availableAt", Format(now));
        command.Parameters.AddWithValue("$createdAt", Format(now));
        command.Parameters.AddWithValue("$updatedAt", Format(now));

        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private async ValueTask<SqliteConnection> OpenConnectionAsync(
        CancellationToken cancellationToken)
    {
        var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        await using var command = connection.CreateCommand();
        command.CommandText = """
            PRAGMA journal_mode = WAL;
            PRAGMA synchronous = FULL;

            CREATE TABLE IF NOT EXISTS wow_game_action_outbox (
                action_id TEXT PRIMARY KEY,
                source_event_id TEXT NOT NULL,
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

            CREATE INDEX IF NOT EXISTS ix_wow_game_action_outbox_ready
                ON wow_game_action_outbox (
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
