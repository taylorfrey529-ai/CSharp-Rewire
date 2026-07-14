using Microsoft.Data.Sqlite;
using Rewire.Domain;
using Rewire.Infrastructure.Sqlite;
using Xunit;

namespace Rewire.Infrastructure.Sqlite.Tests;

public sealed class SqliteOutboxRetentionTests
{
    [Fact]
    public async Task PruneTerminalAsyncDeletesOnlyBoundedTerminalRows()
    {
        var databasePath = Path.Combine(Path.GetTempPath(), $"rewire-{Guid.NewGuid():N}.db");

        try
        {
            var connectionString = CreateConnectionString(databasePath);
            var outbox = new SqliteEventOutbox(connectionString);
            var retention = new SqliteOutboxRetention(connectionString);
            var deliveredEvents = new[] { CreateEvent(10, 10), CreateEvent(20, 20) };
            var deadLetterEvents = new[] { CreateEvent(30, 30), CreateEvent(40, 40) };
            var pendingEvent = CreateEvent(50, 50);

            foreach (var rewireEvent in deliveredEvents.Concat(deadLetterEvents).Append(pendingEvent))
            {
                await outbox.EnqueueAsync(rewireEvent);
                await Task.Delay(5);
            }

            var now = DateTimeOffset.UtcNow.AddSeconds(1);
            var deliveredLease = await outbox.LeaseAsync(2, "worker-delivered", TimeSpan.FromMinutes(1), now);
            Assert.Equal(2, deliveredLease.Count);
            foreach (var message in deliveredLease)
            {
                await outbox.MarkDeliveredAsync(message.EventId, "worker-delivered", now.AddSeconds(1));
            }

            var deadLetterLease = await outbox.LeaseAsync(2, "worker-dead", TimeSpan.FromMinutes(1), now.AddSeconds(2));
            Assert.Equal(2, deadLetterLease.Count);
            foreach (var message in deadLetterLease)
            {
                await outbox.MoveToDeadLetterAsync(
                    message.EventId,
                    "worker-dead",
                    "permanent failure",
                    now.AddSeconds(3));
            }

            var firstPrune = await retention.PruneTerminalAsync(
                now.AddMinutes(1),
                now.AddMinutes(1),
                maxRowsPerState: 1);

            Assert.Equal(1, firstPrune.DeliveredDeleted);
            Assert.Equal(1, firstPrune.DeadLetterDeleted);
            Assert.Equal(2, firstPrune.TotalDeleted);

            var afterFirstPrune = await outbox.GetStatusAsync();
            Assert.Equal(1, afterFirstPrune.PendingCount);
            Assert.Equal(1, afterFirstPrune.DeliveredCount);
            Assert.Equal(1, afterFirstPrune.DeadLetterCount);

            var secondPrune = await retention.PruneTerminalAsync(
                now.AddMinutes(1),
                now.AddMinutes(1),
                maxRowsPerState: 10);

            Assert.Equal(1, secondPrune.DeliveredDeleted);
            Assert.Equal(1, secondPrune.DeadLetterDeleted);

            var finalStatus = await outbox.GetStatusAsync();
            Assert.Equal(1, finalStatus.PendingCount);
            Assert.Equal(0, finalStatus.DeliveredCount);
            Assert.Equal(0, finalStatus.DeadLetterCount);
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
