using Google.Api.Gax;
using Google.Cloud.Firestore;
using Rewire.Application;
using Rewire.Domain;
using Rewire.Infrastructure.Firestore;
using Rewire.Infrastructure.Sqlite;
using Xunit;

namespace Rewire.Integration.Tests;

public sealed class FirestoreDeliveryIntegrationTests
{
    [Fact]
    [Trait("Category", "FirestoreEmulator")]
    public async Task ProcessorDeliversQueuedEventToFirestoreEmulator()
    {
        var emulatorHost = Environment.GetEnvironmentVariable("FIRESTORE_EMULATOR_HOST");
        Assert.False(string.IsNullOrWhiteSpace(emulatorHost));

        var projectId = $"rewire-test-{Guid.NewGuid():N}";
        var collectionName = $"rewire-state-{Guid.NewGuid():N}";
        var database = new FirestoreDbBuilder
        {
            ProjectId = projectId,
            EmulatorDetection = EmulatorDetection.EmulatorOnly
        }.Build();

        var databasePath = Path.Combine(Path.GetTempPath(), $"rewire-{Guid.NewGuid():N}.db");

        try
        {
            var outbox = new SqliteEventOutbox($"Data Source={databasePath}");
            var transport = new FirestoreEventDeliveryTransport(
                database,
                new FirestoreOptions
                {
                    ProjectId = projectId,
                    CollectionName = collectionName
                });
            var processor = new EventDeliveryProcessor(
                outbox,
                transport,
                new DeliveryOptions
                {
                    BatchSize = 10,
                    LeaseDuration = TimeSpan.FromMinutes(1),
                    BaseRetryDelay = TimeSpan.FromMilliseconds(100),
                    MaximumRetryDelay = TimeSpan.FromSeconds(1),
                    MaximumAttempts = 3
                },
                "integration-worker");

            var rewireEvent = RewireEvent.Create(
                "rewire.event.v1",
                "node-integration",
                "player.saved",
                42,
                1_752_528_000_000,
                16);

            await outbox.EnqueueAsync(rewireEvent);
            var processed = await processor.RunOnceAsync();

            Assert.Equal(1, processed);

            var snapshot = await database
                .Collection(collectionName)
                .Document("42")
                .GetSnapshotAsync();

            Assert.True(snapshot.Exists);
            Assert.Equal(rewireEvent.EventId, snapshot.GetValue<string>("eventId"));
            Assert.Equal(rewireEvent.NodeId, snapshot.GetValue<string>("nodeId"));
            Assert.Equal("42", snapshot.GetValue<string>("playerGuid"));

            var secondPass = await processor.RunOnceAsync();
            Assert.Equal(0, secondPass);
        }
        finally
        {
            DeleteDatabase(databasePath);
        }
    }

    private static void DeleteDatabase(string databasePath)
    {
        foreach (var suffix in new[] { string.Empty, "-shm", "-wal" })
        {
            var path = databasePath + suffix;
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }
}
