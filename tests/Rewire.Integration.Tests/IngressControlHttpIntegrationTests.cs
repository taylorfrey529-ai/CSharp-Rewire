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

public sealed class IngressControlHttpIntegrationTests : IClassFixture<IngressControlHttpIntegrationTests.ApplicationFactory>
{
    private const string ApiKey = "rewire-integration-test-api-key-0001";
    private readonly ApplicationFactory _factory;

    public IngressControlHttpIntegrationTests(ApplicationFactory factory)
    {
        _factory = factory;
        _factory.Outbox.Clear();
        _factory.Control.Resume();
    }

    [Fact]
    public async Task PauseWithoutApiKeyReturnsUnauthorized()
    {
        using var client = _factory.CreateClient();
        var response = await client.PostAsync("/v1/operations/ingress/pause", null);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.False(_factory.Control.IsPaused);
    }

    [Fact]
    public async Task PauseBlocksIngressUntilResume()
    {
        using var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Rewire-Api-Key", ApiKey);

        var pauseResponse = await client.PostAsync("/v1/operations/ingress/pause", null);
        var blockedResponse = await client.PostAsJsonAsync("/v1/events", CreateRequest());
        var statusResponse = await client.GetAsync("/v1/operations/outbox");
        var status = await statusResponse.Content.ReadFromJsonAsync<JsonElement>();
        var resumeResponse = await client.PostAsync("/v1/operations/ingress/resume", null);
        var acceptedResponse = await client.PostAsJsonAsync("/v1/events", CreateRequest());

        Assert.Equal(HttpStatusCode.OK, pauseResponse.StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, blockedResponse.StatusCode);
        Assert.True(status.GetProperty("ingressPaused").GetBoolean());
        Assert.Equal(HttpStatusCode.OK, resumeResponse.StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, acceptedResponse.StatusCode);
        Assert.Single(_factory.Outbox.Events);
    }

    private static EventIngressRequest CreateRequest() =>
        new(EventContractCatalog.StateSchemaV1, "node-a", "player.saved", 42, 1000, 8);

    public sealed class ApplicationFactory : WebApplicationFactory<Program>
    {
        public RecordingOutbox Outbox { get; } = new();
        public IngressControl Control => Services.GetRequiredService<IngressControl>();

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

        public void Clear()
        {
            lock (_events)
            {
                _events.Clear();
            }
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
        public ValueTask<OutboxStatusSnapshot> GetStatusAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new OutboxStatusSnapshot(0, 0, 0, 0, null));
    }
}
