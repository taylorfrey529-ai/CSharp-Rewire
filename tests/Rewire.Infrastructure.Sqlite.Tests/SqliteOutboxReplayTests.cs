using Microsoft.Data.Sqlite;
using Rewire.Domain;
using Rewire.Infrastructure.Sqlite;
using Xunit;

namespace Rewire.Infrastructure.Sqlite.Tests;

public sealed class SqliteOutboxReplayTests
{
    [Fact]
    public async Task ReplayDeadLettersMovesOnlyRequestedBatchBackToPending()
    {
        var databasePath = Path.Combine(Path.GetTempPath(), $"rewire-{Guid.NewGuid():N}.db");

        try
        {
            var connectionString = CreateConnectionString(databasePath);
            var outbox = new SqliteEventOutbox(connectionString);
            var replay = new SqliteOutboxReplay(connectionString);
            var first = CreateEvent(10, 10);
            var second = CreateEvent(20, 20);
            await outbox.EnqueueAsync(first);
            await outbox.EnqueueAsync(second);

            var now = DateTimeOffset.UtcNow.AddSeconds(1);
            var firstLease = await outbox.LeaseAsync(1, "worker-a", TimeSpan.FromMinutes(1), now);
            await outbox.MoveToDeadLetterAsync(
                Assert.Single(firstLease).EventId,
                "worker-a",
                "permanent failure",
                now.AddSeconds(1));

            var secondLease = await outbox.LeaseAsync(1, "worker-b", TimeSpan.FromMinutes(1), now.AddSeconds(2));
            await outbox.MoveToDeadLetterAsync(
                Assert.Single(secondLease).EventId,
                "worker-b",
                "permanent failure",
                now.AddSeconds(3));

            var replayedCount = await replay.ReplayDeadLettersAsync(1, now.AddSeconds(4));
            var status = await outbox.GetStatusAsync();
            var replayed = await outbox.LeaseAsync(
                10,
                "worker-c",
                TimeSpan.FromMinutes(1),
                now.AddSeconds(5));

            Assert.Equal(1, replayedCount);
            Assert.Equal(1, status.PendingCount);
            Assert.Equal(1, status.DeadLetterCount);
            Assert.Equal(1, Assert.Single(replayed).AttemptCount);
        }
        finally
        {
            DeleteDatabase(databasePath);
        }
    }

    [Fact]
    public async Task ReplayDeadLettersReturnsZeroWhenQueueIsEmpty()
    {
        var databasePath = Path.Combine(Path.GetTempPath(), $"rewire-{Guid.NewGuid():N}.db");

        try
        {
            var connectionString = CreateConnectionString(databasePath);
            var outbox = new SqliteEventOutbox(connectionString);
            await outbox.GetStatusAsync();
            var replay = new SqliteOutboxReplay(connectionString);

            var replayedCount = await replay.ReplayDeadLettersAsync(
                100,
                DateTimeOffset.UtcNow);

            Assert.Equal(0, replayedCount);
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
