using System.Globalization;
using Microsoft.Data.Sqlite;
using Rewire.Application;

namespace Rewire.Infrastructure.Sqlite;

public sealed class SqliteOutboxReplay : IOutboxReplay
{
    private const int PendingState = 0;
    private const int DeadLetterState = 3;

    private readonly string _connectionString;

    public SqliteOutboxReplay(string connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        _connectionString = connectionString;
    }

    public async ValueTask<int> ReplayDeadLettersAsync(
        int maxCount,
        DateTimeOffset availableAt,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxCount);

        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.Transaction = (SqliteTransaction)transaction;
        command.CommandText = """
            UPDATE rewire_outbox
            SET state = $pending,
                attempt_count = 0,
                available_at_utc = $availableAt,
                lease_owner = NULL,
                lease_expires_at_utc = NULL,
                last_error = NULL,
                delivered_at_utc = NULL,
                updated_at_utc = $updatedAt
            WHERE event_id IN (
                SELECT event_id
                FROM rewire_outbox
                WHERE state = $deadLetter
                ORDER BY updated_at_utc, event_id
                LIMIT $maxCount
            );
            """;
        command.Parameters.AddWithValue("$pending", PendingState);
        command.Parameters.AddWithValue("$deadLetter", DeadLetterState);
        command.Parameters.AddWithValue("$availableAt", Format(availableAt));
        command.Parameters.AddWithValue("$updatedAt", Format(DateTimeOffset.UtcNow));
        command.Parameters.AddWithValue("$maxCount", maxCount);

        var replayedCount = await command.ExecuteNonQueryAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return replayedCount;
    }

    private static string Format(DateTimeOffset value) =>
        value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);
}
