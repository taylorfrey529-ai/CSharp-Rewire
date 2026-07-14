using System.Globalization;
using Microsoft.Data.Sqlite;
using Rewire.Application;

namespace Rewire.Infrastructure.Sqlite;

public sealed class SqliteOutboxRetention : IOutboxRetention
{
    private const int DeliveredState = 2;
    private const int DeadLetterState = 3;

    private readonly string _connectionString;

    public SqliteOutboxRetention(string connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        _connectionString = connectionString;
    }

    public async ValueTask<OutboxPruneResult> PruneTerminalAsync(
        DateTimeOffset deliveredBefore,
        DateTimeOffset deadLetterBefore,
        int maxRowsPerState,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxRowsPerState);

        await using var connection = await OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        var deliveredDeleted = await DeleteStateAsync(
            connection,
            (SqliteTransaction)transaction,
            DeliveredState,
            deliveredBefore,
            maxRowsPerState,
            cancellationToken);
        var deadLetterDeleted = await DeleteStateAsync(
            connection,
            (SqliteTransaction)transaction,
            DeadLetterState,
            deadLetterBefore,
            maxRowsPerState,
            cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        return new OutboxPruneResult(deliveredDeleted, deadLetterDeleted);
    }

    private static async ValueTask<int> DeleteStateAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        int state,
        DateTimeOffset cutoff,
        int maxRows,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            DELETE FROM rewire_outbox
            WHERE event_id IN (
                SELECT event_id
                FROM rewire_outbox
                WHERE state = $state
                  AND updated_at_utc < $cutoff
                ORDER BY updated_at_utc, event_id
                LIMIT $maxRows);
            """;
        command.Parameters.AddWithValue("$state", state);
        command.Parameters.AddWithValue("$cutoff", Format(cutoff));
        command.Parameters.AddWithValue("$maxRows", maxRows);
        return await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private async ValueTask<SqliteConnection> OpenConnectionAsync(CancellationToken cancellationToken)
    {
        var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        await using var command = connection.CreateCommand();
        command.CommandText = """
            PRAGMA journal_mode = WAL;
            PRAGMA synchronous = FULL;

            CREATE TABLE IF NOT EXISTS rewire_outbox (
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
            """;
        await command.ExecuteNonQueryAsync(cancellationToken);
        return connection;
    }

    private static string Format(DateTimeOffset value) =>
        value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);
}
