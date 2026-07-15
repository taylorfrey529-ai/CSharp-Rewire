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

    private HttpClient CreateClient()
    {
        var client = _factory.CreateClient();
        _factory.Services.GetRequiredService<IngressControl>().Resume();
        _factory.Outbox.Reset();
        return client;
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
        public int StatusReadCount { get; private set; }
        public OutboxStatusSnapshot Status { get; set; } = new(0, 0, 0, 0, null);

        public void Reset()
        {
            StatusReadCount = 0;
            Status = new OutboxStatusSnapshot(0, 0, 0, 0, null);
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
            StatusReadCount++;
            return ValueTask.FromResult(Status);
        }
    }
}
