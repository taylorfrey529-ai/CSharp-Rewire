using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Rewire.Application;
using Rewire.Domain;
using Rewire.Infrastructure.Sqlite;
using Rewire.Worker;
using Xunit;

namespace Rewire.Integration.Tests;

public sealed class DeliveryDrainHttpIntegrationTests : IClassFixture<DeliveryDrainHttpIntegrationTests.DrainApplicationFactory>
{
    private const string ApiKey = "rewire-integration-test-api-key-0001";
    private readonly DrainApplicationFactory _factory;

    public DeliveryDrainHttpIntegrationTests(DrainApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task DrainWithoutApiKeyReturnsUnauthorized()
    {
        using var client = CreateClient();
        var response = await client.PostAsync("/v1/operations/outbox/drain", null);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.False(_factory.Services.GetRequiredService<IngressControl>().IsPaused);
    }

    [Fact]
    public async Task DrainRejectsOutOfRangeTimeout()
    {
        using var client = CreateClient();
        client.DefaultRequestHeaders.Add("X-Rewire-Api-Key", ApiKey);
        var response = await client.PostAsync("/v1/operations/outbox/drain?timeoutSeconds=301", null);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.False(_factory.Services.GetRequiredService<IngressControl>().IsPaused);
    }

    [Fact]
    public async Task DrainPausesIngressAndReturnsCompletedSnapshot()
    {
        _factory.Outbox.Status = new OutboxStatusSnapshot(0, 0, 12, 2, null);
        using var client = CreateClient();
        client.DefaultRequestHeaders.Add("X-Rewire-Api-Key", ApiKey);

        var response = await client.PostAsync("/v1/operations/outbox/drain?timeoutSeconds=5", null);
        var document = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(document.GetProperty("drained").GetBoolean());
        Assert.True(document.GetProperty("ingressPaused").GetBoolean());
        Assert.Equal(0, document.GetProperty("pendingCount").GetInt64());
        Assert.Equal(0, document.GetProperty("leasedCount").GetInt64());
        Assert.True(_factory.Services.GetRequiredService<IngressControl>().IsPaused);
        Assert.Equal(1, _factory.Outbox.StatusReadCount);
    }

    [Fact]
    public async Task DrainReturnsAcceptedWithLatestCountsWhenTimeoutExpires()
    {
        _factory.Outbox.Status = new OutboxStatusSnapshot(2, 1, 12, 2, DateTimeOffset.UtcNow);
        using var client = CreateClient(resetOutbox: false);
        client.DefaultRequestHeaders.Add("X-Rewire-Api-Key", ApiKey);

        var response = await client.PostAsync("/v1/operations/outbox/drain?timeoutSeconds=1", null);
        var document = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.False(document.GetProperty("drained").GetBoolean());
        Assert.True(document.GetProperty("ingressPaused").GetBoolean());
        Assert.Equal(2, document.GetProperty("pendingCount").GetInt64());
        Assert.Equal(1, document.GetProperty("leasedCount").GetInt64());
        Assert.True(_factory.Outbox.StatusReadCount >= 2);
    }

    [Fact]
    public async Task DrainWaitsForAdmittedIngressBeforeReadingOutbox()
    {
        using var client = CreateClient();
        client.DefaultRequestHeaders.Add("X-Rewire-Api-Key", ApiKey);
        var ingressControl = _factory.Services.GetRequiredService<IngressControl>();
        var admission = ingressControl.TryAcquireIngress()
            ?? throw new InvalidOperationException("Expected ingress admission to succeed.");

        try
        {
            var drainTask = client.PostAsync("/v1/operations/outbox/drain?timeoutSeconds=5", null);
            await WaitUntilAsync(() => ingressControl.IsDrainActive);
            Assert.Equal(0, _factory.Outbox.StatusReadCount);

            admission.Dispose();
            var response = await drainTask;

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(1, _factory.Outbox.StatusReadCount);
        }
        finally
        {
            admission.Dispose();
        }
    }

    [Fact]
    public async Task ResumeReturnsConflictWhileDrainIsActive()
    {
        _factory.Outbox.Status = new OutboxStatusSnapshot(1, 0, 0, 0, DateTimeOffset.UtcNow);
        using var client = CreateClient(resetOutbox: false);
        client.DefaultRequestHeaders.Add("X-Rewire-Api-Key", ApiKey);
        var ingressControl = _factory.Services.GetRequiredService<IngressControl>();

        var drainTask = client.PostAsync("/v1/operations/outbox/drain?timeoutSeconds=5", null);
        await WaitUntilAsync(() => ingressControl.IsDrainActive);

        var resumeDuringDrain = await client.PostAsync("/v1/operations/ingress/resume", null);
        Assert.Equal(HttpStatusCode.Conflict, resumeDuringDrain.StatusCode);
        Assert.True(ingressControl.IsPaused);

        _factory.Outbox.Status = new OutboxStatusSnapshot(0, 0, 1, 0, null);
        var drainResponse = await drainTask;
        Assert.Equal(HttpStatusCode.OK, drainResponse.StatusCode);

        var resumeAfterDrain = await client.PostAsync("/v1/operations/ingress/resume", null);
        Assert.Equal(HttpStatusCode.OK, resumeAfterDrain.StatusCode);
        Assert.False(ingressControl.IsPaused);
    }

    [Fact]
    public async Task CancelledDrainLeavesIngressPausedAndReleasesDrainExclusivity()
    {
        _factory.Outbox.Status = new OutboxStatusSnapshot(1, 0, 0, 0, DateTimeOffset.UtcNow);
        var ingressControl = _factory.Services.GetRequiredService<IngressControl>();
        Assert.True(ingressControl.Resume());
        var coordinator = _factory.Services.GetRequiredService<DeliveryDrainCoordinator>();
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => coordinator.DrainAsync(
                TimeSpan.FromSeconds(5),
                TimeSpan.FromMilliseconds(250),
                cancellation.Token).AsTask());

        Assert.True(ingressControl.IsPaused);
        Assert.False(ingressControl.IsDrainActive);
        Assert.True(ingressControl.Resume());
    }

    [Fact]
    public async Task DrainTimeoutIncludesWaitingForAdmittedIngress()
    {
        _factory.Outbox.Reset();
        var ingressControl = _factory.Services.GetRequiredService<IngressControl>();
        Assert.True(ingressControl.Resume());
        var admission = ingressControl.TryAcquireIngress()
            ?? throw new InvalidOperationException("Expected ingress admission to succeed.");
        var coordinator = _factory.Services.GetRequiredService<DeliveryDrainCoordinator>();

        try
        {
            var result = await coordinator.DrainAsync(
                TimeSpan.FromMilliseconds(50),
                TimeSpan.FromMilliseconds(10));

            Assert.False(result.Drained);
            Assert.True(ingressControl.IsPaused);
            Assert.False(ingressControl.IsDrainActive);
        }
        finally
        {
            admission.Dispose();
            Assert.True(ingressControl.Resume());
        }
    }

    [Fact]
    public async Task DrainCompletesAfterSqliteRecordIsDelivered()
    {
        var databasePath = Path.Combine(Path.GetTempPath(), $"rewire-{Guid.NewGuid():N}.db");

        try
        {
            var connectionString = new SqliteConnectionStringBuilder
            {
                DataSource = databasePath,
                Mode = SqliteOpenMode.ReadWriteCreate,
                Cache = SqliteCacheMode.Shared,
                Pooling = false
            }.ToString();
            var outbox = new SqliteEventOutbox(connectionString);
            var ingressControl = new IngressControl();
            var coordinator = new DeliveryDrainCoordinator(outbox, ingressControl, TimeProvider.System);
            var options = new DeliveryOptions
            {
                BatchSize = 1,
                LeaseDuration = TimeSpan.FromMinutes(1),
                BaseRetryDelay = TimeSpan.FromSeconds(1),
                MaximumRetryDelay = TimeSpan.FromSeconds(5),
                MaximumAttempts = 3
            };
            var processor = new EventDeliveryProcessor(
                outbox,
                new SuccessfulTransport(),
                options,
                "drain-integration-worker");
            var rewireEvent = RewireEvent.Create(
                "trinitycore.rewire.state.v1",
                "node-a",
                "player.saved",
                42,
                1_784_073_600_000,
                8);
            await outbox.EnqueueAsync(rewireEvent);

            var drainTask = coordinator.DrainAsync(
                TimeSpan.FromSeconds(5),
                TimeSpan.FromMilliseconds(10)).AsTask();
            await WaitUntilAsync(() => ingressControl.IsDrainActive);

            Assert.Equal(1, await processor.RunOnceAsync());
            var result = await drainTask;

            Assert.True(result.Drained);
            Assert.Equal(0, result.PendingCount);
            Assert.Equal(0, result.LeasedCount);
            Assert.True(ingressControl.IsPaused);
        }
        finally
        {
            DeleteDatabase(databasePath);
        }
    }

    private HttpClient CreateClient(bool resetOutbox = true)
    {
        var client = _factory.CreateClient();
        var ingressControl = _factory.Services.GetRequiredService<IngressControl>();
        if (!ingressControl.Resume())
        {
            throw new InvalidOperationException("Cannot reset ingress while a drain is active.");
        }

        if (resetOutbox)
        {
            _factory.Outbox.Reset();
        }

        return client;
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTimeOffset.UtcNow.AddSeconds(5);
        while (!condition())
        {
            if (DateTimeOffset.UtcNow >= deadline)
            {
                throw new TimeoutException("The expected condition was not reached.");
            }

            await Task.Delay(TimeSpan.FromMilliseconds(10));
        }
    }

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

    public sealed class DrainApplicationFactory : WebApplicationFactory<Program>
    {
        public RecordingOutbox Outbox { get; } = new();

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseSetting("Firestore:ProjectId", "demo-csharp-rewire");
            builder.UseSetting("Ingress:ApiKey", ApiKey);
            builder.ConfigureTestServices(
                services =>
                {
                    var hostedServices = services
                        .Where(descriptor => descriptor.ServiceType == typeof(IHostedService))
                        .ToArray();
                    foreach (var descriptor in hostedServices)
                    {
                        services.Remove(descriptor);
                    }

                    services.RemoveAll<IEventOutbox>();
                    services.AddSingleton<IEventOutbox>(Outbox);
                });
        }
    }

    public sealed class RecordingOutbox : IEventOutbox
    {
        private readonly object _sync = new();
        private int _statusReadCount;
        private OutboxStatusSnapshot _status = new(0, 0, 0, 0, null);

        public int StatusReadCount
        {
            get
            {
                lock (_sync)
                {
                    return _statusReadCount;
                }
            }
        }

        public OutboxStatusSnapshot Status
        {
            get
            {
                lock (_sync)
                {
                    return _status;
                }
            }
            set
            {
                lock (_sync)
                {
                    _status = value;
                }
            }
        }

        public void Reset()
        {
            lock (_sync)
            {
                _statusReadCount = 0;
                _status = new OutboxStatusSnapshot(0, 0, 0, 0, null);
            }
        }

        public ValueTask EnqueueAsync(RewireEvent rewireEvent, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        public ValueTask<IReadOnlyList<OutboxMessage>> LeaseAsync(
            int maxCount,
            string leaseOwner,
            TimeSpan leaseDuration,
            DateTimeOffset now,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<OutboxMessage>>([]);

        public ValueTask MarkDeliveredAsync(
            string eventId,
            string leaseOwner,
            DateTimeOffset deliveredAt,
            CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        public ValueTask ScheduleRetryAsync(
            string eventId,
            string leaseOwner,
            DateTimeOffset nextAttemptAt,
            string failureReason,
            CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        public ValueTask MoveToDeadLetterAsync(
            string eventId,
            string leaseOwner,
            string failureReason,
            DateTimeOffset movedAt,
            CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        public ValueTask<OutboxStatusSnapshot> GetStatusAsync(CancellationToken cancellationToken = default)
        {
            lock (_sync)
            {
                _statusReadCount++;
                return ValueTask.FromResult(_status);
            }
        }
    }

    private sealed class SuccessfulTransport : IEventDeliveryTransport
    {
        public ValueTask<DeliveryResult> SendAsync(
            RewireEvent rewireEvent,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(DeliveryResult.Success());
    }
}
