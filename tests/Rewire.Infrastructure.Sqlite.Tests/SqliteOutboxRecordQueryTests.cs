using Microsoft.Data.Sqlite;
using Rewire.Application;
using Rewire.Domain;
using Rewire.Infrastructure.Sqlite;
using Xunit;

namespace Rewire.Infrastructure.Sqlite.Tests;

public sealed class SqliteOutboxRecordQueryTests
{
    [Fact]
    public async Task QueryReturnsBoundedSanitizedMetadata()
    {
        var databasePath = Path.Combine(Path.GetTempPath(), $"rewire-{Guid.NewGuid():N}.db");

        try
        {
            var connectionString = CreateConnectionString(databasePath);
            var outbox = new SqliteEventOutbox(connectionString);
            var query = new SqliteOutboxRecordQuery(connectionString);
            var pending = CreateEvent(10, 10);
            var delivered = CreateEvent(20, 20);
            var deadLetter = CreateEvent(30, 30);

            await outbox.EnqueueAsync(pending);
            await outbox.EnqueueAsync(delivered);
            await outbox.EnqueueAsync(deadLetter);

            var now = DateTimeOffset.UtcNow.AddSeconds(1);
            var deliveredLease = await outbox.LeaseAsync(1, "worker-delivered", TimeSpan.FromMinutes(1), now);
            Assert.Equal(pending.EventId, Assert.Single(deliveredLease).EventId);
            await outbox.MarkDeliveredAsync(pending.EventId, "worker-delivered", now.AddSeconds(1));

            var deadLetterLease = await outbox.LeaseAsync(1, "worker-dead", TimeSpan.FromMinutes(1), now.AddSeconds(2));
            Assert.Equal(delivered.EventId, Assert.Single(deadLetterLease).EventId);
            await outbox.MoveToDeadLetterAsync(
                delivered.EventId,
                "worker-dead",
                "operator-visible details must stay private",
                now.AddSeconds(3));

            var records = await query.QueryAsync(null, 2);

            Assert.Equal(2, records.Count);
            Assert.All(records, record =>
            {
                Assert.Equal(64, record.RecordId.Length);
                Assert.DoesNotContain("node-a", record.RecordId, StringComparison.Ordinal);
                Assert.True(record.AttemptCount >= 0);
            });
        }
        finally
        {
            DeleteDatabase(databasePath);
        }
    }

    [Fact]
    public async Task QueryCanFilterDeadLetterRecords()
    {
        var databasePath = Path.Combine(Path.GetTempPath(), $"rewire-{Guid.NewGuid():N}.db");

        try
        {
            var connectionString = CreateConnectionString(databasePath);
            var outbox = new SqliteEventOutbox(connectionString);
            var query = new SqliteOutboxRecordQuery(connectionString);
            var rewireEvent = CreateEvent(42, 42);
            await outbox.EnqueueAsync(rewireEvent);

            var now = DateTimeOffset.UtcNow.AddSeconds(1);
            var leased = await outbox.LeaseAsync(1, "worker-a", TimeSpan.FromMinutes(1), now);
            Assert.Single(leased);
            await outbox.MoveToDeadLetterAsync(
                rewireEvent.EventId,
                "worker-a",
                "permanent failure",
                now.AddSeconds(1));

            var records = await query.QueryAsync(OutboxRecordState.DeadLetter, 10);

            var record = Assert.Single(records);
            Assert.Equal(OutboxRecordState.DeadLetter, record.State);
            Assert.Equal(1, record.AttemptCount);
            Assert.Null(record.LeaseExpiresAt);
            Assert.Null(record.DeliveredAt);
        }
        finally
        {
            DeleteDatabase(databasePath);
        }
    }

    private static RewireEvent CreateEvent(ulong playerGuid, ulong timestampMs) =>
        RewireEvent.Create(
            "trinitycore.rewire.state.v1",
            "node-a",
            "player.saved",
            playerGuid,
            timestampMs,
            8);

    private static string CreateConnectionString(string databasePath) =>
        new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared,
            Pooling = false
        }.ToString();

    private static void DeleteDatabase(string databasePath)
    {
        foreach (var path in new[] { databasePath, $"{databasePath}-shm", $"{databasePath}-wal" })
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }
}
