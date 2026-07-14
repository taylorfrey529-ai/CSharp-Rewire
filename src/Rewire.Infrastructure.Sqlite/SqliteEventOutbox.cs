using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Rewire.Application;
using Rewire.Domain;

namespace Rewire.Infrastructure.Sqlite;

public sealed class SqliteEventOutbox : IEventOutbox
{
    private const int PendingState = 0;
    private const int LeasedState = 1;
    private const int DeliveredState = 2;
    private const int DeadLetterState = 3;

    private readonly string _connectionString;

    public SqliteEventOutbox(string connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        _connectionString = connectionString;
    }

    public async ValueTask EnqueueAsync(
        RewireEvent rewireEvent,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(rewireEvent);

        await using var connection = await OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO rewire_outbox (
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
        command.Parameters.AddWithValue("$eventId", rewireEvent.EventId);
        command.Parameters.AddWithValue("$payload", JsonSerializer.Serialize(rewireEvent));
        command.Parameters.AddWithValue("$state", PendingState);
        command.Parameters.AddWithValue("$availableAt", Format(now));
        command.Parameters.AddWithValue("$createdAt", Format(now));
        command.Parameters.AddWithValue("$updatedAt", Format(now));

        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async ValueTask<IReadOnlyList<OutboxMessage>> LeaseAsync(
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
            throw new ArgumentOutOfRangeException(nameof(leaseDuration), "Lease duration must be positive.");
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
                FROM rewire_outbox
                WHERE state = $pending
                  AND available_at_utc <= $now
                  AND (lease_expires_at_utc IS NULL OR lease_expires_at_utc <= $now)
                ORDER BY created_at_utc, event_id
                LIMIT $maxCount;
                """;
            select.Parameters.AddWithValue("$pending", PendingState);
            select.Parameters.AddWithValue("$now", Format(now));
            select.Parameters.AddWithValue("$maxCount", maxCount);

            await using var reader = await select.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                candidates.Add(reader.GetString(0));
            }
        }

        var leased = new List<OutboxMessage>(candidates.Count);
        foreach (var eventId in candidates)
        {
            await using var update = connection.CreateCommand();
            update.Transaction = (SqliteTransaction)transaction;
            update.CommandText = """
                UPDATE rewire_outbox
                SET state = $leased,
                    attempt_count = attempt_count + 1,
                    lease_owner = $leaseOwner,
                    lease_expires_at_utc = $leaseExpiresAt,
                    updated_at_utc = $now
                WHERE event_id = $eventId
                  AND state = $pending
                  AND available_at_utc <= $now
                  AND (lease_expires_at_utc IS NULL OR lease_expires_at_utc <= $now);
                """;
            update.Parameters.AddWithValue("$leased", LeasedState);
            update.Parameters.AddWithValue("$leaseOwner", leaseOwner);
            update.Parameters.AddWithValue("$leaseExpiresAt", Format(leaseExpiresAt));
            update.Parameters.AddWithValue("$now", Format(now));
            update.Parameters.AddWithValue("$eventId", eventId);
            update.Parameters.AddWithValue("$pending", PendingState);

            if (await update.ExecuteNonQueryAsync(cancellationToken) != 1)
            {
                continue;
            }

            await using var read = connection.CreateCommand();
            read.Transaction = (SqliteTransaction)transaction;
            read.CommandText = """
                SELECT payload_json, attempt_count, available_at_utc, lease_expires_at_utc
                FROM rewire_outbox
                WHERE event_id = $eventId
                  AND state = $leased
                  AND lease_owner = $leaseOwner;
                """;
            read.Parameters.AddWithValue("$eventId", eventId);
            read.Parameters.AddWithValue("$leased", LeasedState);
            read.Parameters.AddWithValue("$leaseOwner", leaseOwner);

            await using var reader = await read.ExecuteReaderAsync(cancellationToken);
            if (await reader.ReadAsync(cancellationToken))
            {
                var payload = JsonSerializer.Deserialize<RewireEvent>(reader.GetString(0))
                    ?? throw new InvalidOperationException($"Outbox event '{eventId}' has an invalid payload.");

                leased.Add(new OutboxMessage(
                    eventId,
                    payload,
                    reader.GetInt32(1),
                    Parse(reader.GetString(2)),
                    Parse(reader.GetString(3))));
            }
        }

        await transaction.CommitAsync(cancellationToken);
        return leased;
    }

    public ValueTask MarkDeliveredAsync(
        string eventId,
        string leaseOwner,
        DateTimeOffset deliveredAt,
        CancellationToken cancellationToken = default) =>
        TransitionAsync(
            eventId,
            leaseOwner,
            DeliveredState,
            deliveredAt,
            null,
            deliveredAt,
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

    public async ValueTask<OutboxStatusSnapshot> GetStatusAsync(
        CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT
                COUNT(CASE WHEN state = $pending THEN 1 END),
                COUNT(CASE WHEN state = $leased THEN 1 END),
                COUNT(CASE WHEN state = $delivered THEN 1 END),
                COUNT(CASE WHEN state = $deadLetter THEN 1 END),
                MIN(CASE WHEN state IN ($pending, $leased) THEN created_at_utc END)
            FROM rewire_outbox;
            """;
        command.Parameters.AddWithValue("$pending", PendingState);
        command.Parameters.AddWithValue("$leased", LeasedState);
        command.Parameters.AddWithValue("$delivered", DeliveredState);
        command.Parameters.AddWithValue("$deadLetter", DeadLetterState);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            throw new InvalidOperationException("The outbox status query returned no row.");
        }

        DateTimeOffset? oldestOutstandingAt = reader.IsDBNull(4)
            ? null
            : Parse(reader.GetString(4));

        return new OutboxStatusSnapshot(
            reader.GetInt64(0),
            reader.GetInt64(1),
            reader.GetInt64(2),
            reader.GetInt64(3),
            oldestOutstandingAt);
    }

    private async ValueTask TransitionAsync(
        string eventId,
        string leaseOwner,
        int targetState,
        DateTimeOffset availableAt,
        string? error,
        DateTimeOffset? deliveredAt,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(eventId);
        ArgumentException.ThrowIfNullOrWhiteSpace(leaseOwner);

        await using var connection = await OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE rewire_outbox
            SET state = $targetState,
                available_at_utc = $availableAt,
                lease_owner = NULL,
                lease_expires_at_utc = NULL,
                last_error = $error,
                delivered_at_utc = $deliveredAt,
                updated_at_utc = $updatedAt
            WHERE event_id = $eventId
              AND state = $leased
              AND lease_owner = $leaseOwner;
            """;
        command.Parameters.AddWithValue("$targetState", targetState);
        command.Parameters.AddWithValue("$availableAt", Format(availableAt));
        command.Parameters.AddWithValue("$error", (object?)error ?? DBNull.Value);
        command.Parameters.AddWithValue("$deliveredAt", deliveredAt is null ? DBNull.Value : Format(deliveredAt.Value));
        command.Parameters.AddWithValue("$updatedAt", Format(DateTimeOffset.UtcNow));
        command.Parameters.AddWithValue("$eventId", eventId);
        command.Parameters.AddWithValue("$leased", LeasedState);
        command.Parameters.AddWithValue("$leaseOwner", leaseOwner);

        if (await command.ExecuteNonQueryAsync(cancellationToken) != 1)
        {
            throw new InvalidOperationException(
                $"Outbox event '{eventId}' is not leased by '{leaseOwner}'.");
        }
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

            CREATE INDEX IF NOT EXISTS ix_rewire_outbox_ready
                ON rewire_outbox (state, available_at_utc, lease_expires_at_utc, created_at_utc);
            """;
        await command.ExecuteNonQueryAsync(cancellationToken);
        return connection;
    }

    private static string Format(DateTimeOffset value) =>
        value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);

    private static DateTimeOffset Parse(string value) =>
        DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
}
