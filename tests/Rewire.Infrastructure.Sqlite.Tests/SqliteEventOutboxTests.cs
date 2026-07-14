using Microsoft.Data.Sqlite;
using Rewire.Domain;
using Rewire.Infrastructure.Sqlite;
using Xunit;

namespace Rewire.Infrastructure.Sqlite.Tests;

public sealed class SqliteEventOutboxTests
{
    [Fact]
    public async Task EnqueueLeaseAndDeliverRemovesEventFromReadySet()
    {
        var databasePath = Path.Combine(Path.GetTempPath(), $"rewire-{Guid.NewGuid():N}.db");

        try
        {
            var outbox = new SqliteEventOutbox(CreateConnectionString(databasePath));
            var rewireEvent = CreateEvent(42, 1);
            await outbox.EnqueueAsync(rewireEvent);

            var now = DateTimeOffset.UtcNow.AddSeconds(1);
            var leased = await outbox.LeaseAsync(10, "worker-a", TimeSpan.FromMinutes(1), now);

            Assert.Single(leased);
            Assert.Equal(rewireEvent, leased[0].Payload);
            Assert.Equal(1, leased[0].AttemptCount);

            await outbox.MarkDeliveredAsync(rewireEvent.EventId, "worker-a", now.AddSeconds(1));

            var secondLease = await outbox.LeaseAsync(
                10,
                "worker-b",
                TimeSpan.FromMinutes(1),
                now.AddMinutes(2));

            Assert.Empty(secondLease);
        }
        finally
        {
            DeleteDatabase(databasePath);
        }
    }

    [Fact]
    public async Task RetryDefersEventUntilNextAttemptTime()
    {
        var databasePath = Path.Combine(Path.GetTempPath(), $"rewire-{Guid.NewGuid():N}.db");

        try
        {
            var outbox = new SqliteEventOutbox(CreateConnectionString(databasePath));
            var rewireEvent = CreateEvent(84, 2);
            await outbox.EnqueueAsync(rewireEvent);

            var now = DateTimeOffset.UtcNow.AddSeconds(1);
            var leased = await outbox.LeaseAsync(1, "worker-a", TimeSpan.FromMinutes(1), now);
            Assert.Single(leased);

            var nextAttemptAt = now.AddMinutes(5);
            await outbox.ScheduleRetryAsync(
                rewireEvent.EventId,
                "worker-a",
                nextAttemptAt,
                "transient failure");

            var tooEarly = await outbox.LeaseAsync(
                1,
                "worker-b",
                TimeSpan.FromMinutes(1),
                nextAttemptAt.AddSeconds(-1));
            Assert.Empty(tooEarly);

            var retryLease = await outbox.LeaseAsync(
                1,
                "worker-b",
                TimeSpan.FromMinutes(1),
                nextAttemptAt);

            Assert.Single(retryLease);
            Assert.Equal(2, retryLease[0].AttemptCount);
        }
        finally
        {
            DeleteDatabase(databasePath);
        }
    }

    [Fact]
    public async Task DeadLetteredEventCannotBeLeasedAgain()
    {
        var databasePath = Path.Combine(Path.GetTempPath(), $"rewire-{Guid.NewGuid():N}.db");

        try
        {
            var outbox = new SqliteEventOutbox(CreateConnectionString(databasePath));
            var rewireEvent = CreateEvent(126, 3);
            await outbox.EnqueueAsync(rewireEvent);

            var now = DateTimeOffset.UtcNow.AddSeconds(1);
            var leased = await outbox.LeaseAsync(1, "worker-a", TimeSpan.FromMinutes(1), now);
            Assert.Single(leased);

            await outbox.MoveToDeadLetterAsync(
                rewireEvent.EventId,
                "worker-a",
                "permanent failure",
                now.AddSeconds(1));

            var secondLease = await outbox.LeaseAsync(
                1,
                "worker-b",
                TimeSpan.FromMinutes(1),
                now.AddMinutes(2));

            Assert.Empty(secondLease);
        }
        finally
        {
            DeleteDatabase(databasePath);
        }
    }

    [Fact]
    public async Task StatusSnapshotReportsStateCountsAndOldestOutstandingItem()
    {
        var databasePath = Path.Combine(Path.GetTempPath(), $"rewire-{Guid.NewGuid():N}.db");

        try
        {
            var outbox = new SqliteEventOutbox(CreateConnectionString(databasePath));
            var delivered = CreateEvent(20, 20);
            var deadLetter = CreateEvent(30, 30);
            var pending = CreateEvent(10, 10);

            await outbox.EnqueueAsync(delivered);
            await Task.Delay(5);
            await outbox.EnqueueAsync(deadLetter);
            await Task.Delay(5);
            await outbox.EnqueueAsync(pending);

            var now = DateTimeOffset.UtcNow.AddSeconds(1);
            var deliveredLease = await outbox.LeaseAsync(1, "worker-delivered", TimeSpan.FromMinutes(1), now);
            Assert.Equal(delivered.EventId, Assert.Single(deliveredLease).EventId);
            await outbox.MarkDeliveredAsync(delivered.EventId, "worker-delivered", now.AddSeconds(1));

            var deadLetterLease = await outbox.LeaseAsync(1, "worker-dead", TimeSpan.FromMinutes(1), now.AddSeconds(2));
            Assert.Equal(deadLetter.EventId, Assert.Single(deadLetterLease).EventId);
            await outbox.MoveToDeadLetterAsync(
                deadLetter.EventId,
                "worker-dead",
                "invalid payload",
                now.AddSeconds(3));

            var snapshot = await outbox.GetStatusAsync();

            Assert.Equal(1, snapshot.PendingCount);
            Assert.Equal(0, snapshot.LeasedCount);
            Assert.Equal(1, snapshot.DeliveredCount);
            Assert.Equal(1, snapshot.DeadLetterCount);
            Assert.NotNull(snapshot.OldestOutstandingAt);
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
            "player.save",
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
