using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Rewire.Application;
using Rewire.Domain;
using Xunit;

namespace Rewire.Integration.Tests;

public sealed class EventIngressHttpIntegrationTests : IClassFixture<EventIngressHttpIntegrationTests.IngressApplicationFactory>
{
    private const string ApiKey = "rewire-integration-test-api-key-0001";
    private readonly IngressApplicationFactory _factory;

    public EventIngressHttpIntegrationTests(IngressApplicationFactory factory)
    {
        _factory = factory;
        _factory.Outbox.Clear();
    }

    [Fact]
    public async Task PostWithoutApiKeyReturnsUnauthorized()
    {
        using var client = _factory.CreateClient();
        var response = await client.PostAsJsonAsync("/v1/events", CreateRequest());
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Empty(_factory.Outbox.Events);
    }

    [Fact]
    public async Task PostWithValidApiKeyQueuesEventAndReturnsAccepted()
    {
        using var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Rewire-Api-Key", ApiKey);
        var response = await client.PostAsJsonAsync("/v1/events", CreateRequest());
        var result = await response.Content.ReadFromJsonAsync<EventIngressResult>();
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.NotNull(result);
        Assert.Equal("node-a:42:player.saved:1000", result.EventId);
        Assert.Equal(2U, result.ShardId);
        var queued = Assert.Single(_factory.Outbox.Events);
        Assert.Equal(EventContractCatalog.StateSchemaV1, queued.Schema);
        Assert.Equal(result.EventId, queued.EventId);
        Assert.Equal("node-a", queued.NodeId);
        Assert.Equal("player.saved", queued.EventName);
        Assert.Equal(42UL, queued.PlayerGuid);
        Assert.Equal(1000UL, queued.TimestampMs);
        Assert.Equal(8U, queued.ShardCount);
        Assert.Equal(2U, queued.ShardId);
    }

    [Fact]
    public async Task PostWithUnsupportedEventReturnsBadRequestWithoutQueueing()
    {
        using var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Rewire-Api-Key", ApiKey);
        var request = CreateRequest() with { EventName = "player.deleted" };
        var response = await client.PostAsJsonAsync("/v1/events", request);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(_factory.Outbox.Events);
    }

    [Fact]
    public async Task ReadinessEndpointUsesOutboxStatus()
    {
        using var client = _factory.CreateClient();
        var response = await client.GetAsync("/health/ready");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, _factory.Outbox.StatusReadCount);
    }

    [Fact]
    public async Task OutboxStatusWithoutApiKeyReturnsUnauthorized()
    {
        using var client = _factory.CreateClient();
        var response = await client.GetAsync("/v1/operations/outbox");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(0, _factory.Outbox.StatusReadCount);
    }

    [Fact]
    public async Task OutboxStatusWithApiKeyReturnsSanitizedSnapshot()
    {
        _factory.Outbox.Status = new OutboxStatusSnapshot(3, 2, 11, 1, null);
        using var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Rewire-Api-Key", ApiKey);
        var response = await client.GetAsync("/v1/operations/outbox");
        var document = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(3, document.GetProperty("pendingCount").GetInt64());
        Assert.Equal(2, document.GetProperty("leasedCount").GetInt64());
        Assert.Equal(11, document.GetProperty("deliveredCount").GetInt64());
        Assert.Equal(1, document.GetProperty("deadLetterCount").GetInt64());
        Assert.Equal(JsonValueKind.Null, document.GetProperty("oldestOutstandingAt").ValueKind);
        Assert.Equal(JsonValueKind.Null, document.GetProperty("oldestOutstandingAgeSeconds").ValueKind);
        Assert.Equal(1, _factory.Outbox.StatusReadCount);
    }

    private static EventIngressRequest CreateRequest() =>
        new(EventContractCatalog.StateSchemaV1, "node-a", "player.saved", 42, 1000, 8);

    public sealed class IngressApplicationFactory : WebApplicationFactory<Program>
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
        private readonly List<RewireEvent> _events = [];
        public IReadOnlyList<RewireEvent> Events
        {
            get
            {
                lock (_events)
                {
                    return _events.ToArray();
                }
            }
        }

        public int StatusReadCount { get; private set; }
        public OutboxStatusSnapshot Status { get; set; } = new(0, 0, 0, 0, null);

        public void Clear()
        {
            lock (_events)
            {
                _events.Clear();
            }
            StatusReadCount = 0;
            Status = new OutboxStatusSnapshot(0, 0, 0, 0, null);
        }

        public ValueTask EnqueueAsync(RewireEvent rewireEvent, CancellationToken cancellationToken = default)
        {
            lock (_events)
            {
                _events.Add(rewireEvent);
            }
            return ValueTask.CompletedTask;
        }

        public ValueTask<IReadOnlyList<OutboxMessage>> LeaseAsync(int maxCount, string leaseOwner, TimeSpan leaseDuration, DateTimeOffset now, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<OutboxMessage>>([]);

        public ValueTask MarkDeliveredAsync(string eventId, string leaseOwner, DateTimeOffset deliveredAt, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        public ValueTask ScheduleRetryAsync(string eventId, string leaseOwner, DateTimeOffset nextAttemptAt, string failureReason, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        public ValueTask MoveToDeadLetterAsync(string eventId, string leaseOwner, string failureReason, DateTimeOffset movedAt, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        public ValueTask<OutboxStatusSnapshot> GetStatusAsync(CancellationToken cancellationToken = default)
        {
            StatusReadCount++;
            return ValueTask.FromResult(Status);
        }
    }
}