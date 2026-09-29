using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Rewire.Application;
using Rewire.Domain;

namespace Rewire.Infrastructure.Sqlite;

public sealed class SqliteCubaseControlOutbox : ICubaseControlOutbox
{
    private const int PendingState = 0;
    private const int LeasedState = 1;
    private const int RoutedState = 2;
    private const int DeadLetterState = 3;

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

    public async ValueTask<IReadOnlyList<CubaseControlMessage>> LeaseAsync(
        int maxCount,
        string leaseOwner,
        TimeSpan leaseDuration,
        DateTimeOffset now,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxCount);
        ArgumentException.ThrowIfNullOrWhiteSpace(leaseOwner);

        if (leaseDuration <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(leaseDuration));
        }

        await using var connection = await OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var leaseExpiresAt = now.Add(leaseDuration);
        var candidates = new List<string>(maxCount);

        await using (var select = connection.CreateCommand())
        {
            select.Transaction = (SqliteTransaction)transaction;
            select.CommandText = """
                SELECT event_id
                FROM cubase_control_outbox
                WHERE
                    (state = $pending AND available_at_utc <= $now)
                    OR
                    (state = $leased AND lease_expires_at_utc <= $now)
                ORDER BY created_at_utc, event_id
                LIMIT $maxCount;
                """;
            select.Parameters.AddWithValue("$pending", PendingState);
            select.Parameters.AddWithValue("$leased", LeasedState);
            select.Parameters.AddWithValue("$now", Format(now));
            select.Parameters.AddWithValue("$maxCount", maxCount);

            await using var reader = await select.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                candidates.Add(reader.GetString(0));
            }
        }

        var leased = new List<CubaseControlMessage>(candidates.Count);
        foreach (var eventId in candidates)
        {
            await using var update = connection.CreateCommand();
            update.Transaction = (SqliteTransaction)transaction;
            update.CommandText = """
                UPDATE cubase_control_outbox
                SET state = $leased,
                    attempt_count = attempt_count + 1,
                    lease_owner = $leaseOwner,
                    lease_expires_at_utc = $leaseExpiresAt,
                    updated_at_utc = $now
                WHERE event_id = $eventId
                  AND (
                      (state = $pending AND available_at_utc <= $now)
                      OR
                      (state = $leased AND lease_expires_at_utc <= $now)
                  );
                """;
            update.Parameters.AddWithValue("$leased", LeasedState);
            update.Parameters.AddWithValue("$pending", PendingState);
            update.Parameters.AddWithValue("$leaseOwner", leaseOwner);
            update.Parameters.AddWithValue("$leaseExpiresAt", Format(leaseExpiresAt));
            update.Parameters.AddWithValue("$now", Format(now));
            update.Parameters.AddWithValue("$eventId", eventId);

            if (await update.ExecuteNonQueryAsync(cancellationToken) != 1)
            {
                continue;
            }

            await using var read = connection.CreateCommand();
            read.Transaction = (SqliteTransaction)transaction;
            read.CommandText = """
                SELECT payload_json, attempt_count, available_at_utc, lease_expires_at_utc
                FROM cubase_control_outbox
                WHERE event_id = $eventId
                  AND state = $leased
                  AND lease_owner = $leaseOwner;
                """;
            read.Parameters.AddWithValue("$eventId", eventId);
            read.Parameters.AddWithValue("$leased", LeasedState);
            read.Parameters.AddWithValue("$leaseOwner", leaseOwner);

            await using var reader = await read.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
            {
                continue;
            }

            var payload = JsonSerializer.Deserialize<CubaseControlEvent>(reader.GetString(0))
                ?? throw new InvalidOperationException(
                    "Cubase control event '" + eventId + "' has an invalid payload.");

            leased.Add(new CubaseControlMessage(
                eventId,
                payload,
                reader.GetInt32(1),
                Parse(reader.GetString(2)),
                Parse(reader.GetString(3))));
        }

        await transaction.CommitAsync(cancellationToken);
        return leased;
    }

    public ValueTask MarkRoutedAsync(
        string eventId,
        string leaseOwner,
        DateTimeOffset routedAt,
        CancellationToken cancellationToken = default) =>
        TransitionAsync(
            eventId,
            leaseOwner,
            RoutedState,
            routedAt,
            null,
            routedAt,
            cancellationToken);

    public ValueTask ScheduleRetryAsync(
        string eventId,
        string leaseOwner,
        DateTimeOffset nextAttemptAt,
        string failureReason,
        CancellationToken cancellationToken = default) =>
        TransitionAsync(
            eventId,
            leaseOwner,
            PendingState,
            nextAttemptAt,
            failureReason,
            null,
            cancellationToken);

    public ValueTask MoveToDeadLetterAsync(
        string eventId,
        string leaseOwner,
        string failureReason,
        DateTimeOffset movedAt,
        CancellationToken cancellationToken = default) =>
        TransitionAsync(
            eventId,
            leaseOwner,
            DeadLetterState,
            movedAt,
            failureReason,
            null,
            cancellationToken);

    private async ValueTask TransitionAsync(
        string eventId,
        string leaseOwner,
        int targetState,
        DateTimeOffset availableAt,
        string? error,
        DateTimeOffset? routedAt,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(eventId);
        ArgumentException.ThrowIfNullOrWhiteSpace(leaseOwner);

        await using var connection = await OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE cubase_control_outbox
            SET state = $targetState,
                available_at_utc = $availableAt,
                lease_owner = NULL,
                lease_expires_at_utc = NULL,
                last_error = $error,
                delivered_at_utc = $routedAt,
                updated_at_utc = $updatedAt
            WHERE event_id = $eventId
              AND state = $leased
              AND lease_owner = $leaseOwner;
            """;
        command.Parameters.AddWithValue("$targetState", targetState);
        command.Parameters.AddWithValue("$availableAt", Format(availableAt));
        command.Parameters.AddWithValue("$error", (object?)error ?? DBNull.Value);
        command.Parameters.AddWithValue(
            "$routedAt",
            routedAt is null ? DBNull.Value : Format(routedAt.Value));
        command.Parameters.AddWithValue("$updatedAt", Format(DateTimeOffset.UtcNow));
        command.Parameters.AddWithValue("$eventId", eventId);
        command.Parameters.AddWithValue("$leased", LeasedState);
        command.Parameters.AddWithValue("$leaseOwner", leaseOwner);

        if (await command.ExecuteNonQueryAsync(cancellationToken) != 1)
        {
            throw new InvalidOperationException(
                "Cubase control event '" + eventId +
                "' is not leased by '" + leaseOwner + "'.");
        }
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

    private static DateTimeOffset Parse(string value) =>
        DateTimeOffset.Parse(
            value,
            CultureInfo.InvariantCulture,
            DateTimeStyles.RoundtripKind);
}
