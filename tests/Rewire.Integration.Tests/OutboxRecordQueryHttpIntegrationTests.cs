using System.Globalization;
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

public sealed class OutboxRecordQueryHttpIntegrationTests : IClassFixture<OutboxRecordQueryHttpIntegrationTests.ApplicationFactory>
{
    private const string ApiKey = "rewire-integration-test-api-key-0001";
    private readonly ApplicationFactory _factory;

    public OutboxRecordQueryHttpIntegrationTests(ApplicationFactory factory)
    {
        _factory = factory;
        _factory.Query.Reset();
    }

    [Fact]
    public async Task QueryWithoutApiKeyReturnsUnauthorized()
    {
        using var client = _factory.CreateClient();

        var response = await client.GetAsync("/v1/operations/outbox/records");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(0, _factory.Query.QueryCount);
    }

    [Fact]
    public async Task QueryReturnsSanitizedBoundedMetadata()
    {
        using var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Rewire-Api-Key", ApiKey);

        var response = await client.GetAsync("/v1/operations/outbox/records?state=dead-letter&maxCount=25");
        var document = await response.Content.ReadFromJsonAsync<JsonElement>();
        var serialized = document.ToString();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, document.GetProperty("count").GetInt32());
        var record = document.GetProperty("records")[0];
        Assert.Equal(new string('a', 64), record.GetProperty("recordId").GetString());
        Assert.Equal("dead-letter", record.GetProperty("state").GetString());
        Assert.Equal(3, record.GetProperty("attemptCount").GetInt32());
        Assert.DoesNotContain("playerGuid", serialized, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("eventId", serialized, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("failure", serialized, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(OutboxRecordState.DeadLetter, _factory.Query.LastState);
        Assert.Equal(25, _factory.Query.LastMaxCount);
    }

    [Fact]
    public async Task InvalidStateReturnsBadRequestWithoutQuerying()
    {
        using var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Rewire-Api-Key", ApiKey);

        var response = await client.GetAsync("/v1/operations/outbox/records?state=unknown");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, _factory.Query.QueryCount);
    }

    public sealed class ApplicationFactory : WebApplicationFactory<Program>
    {
        public RecordingQuery Query { get; } = new();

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
                    services.AddSingleton<IEventOutbox, EmptyOutbox>();
                    services.RemoveAll<IOutboxRecordQuery>();
                    services.AddSingleton<IOutboxRecordQuery>(Query);
                });
        }
    }

    public sealed class RecordingQuery : IOutboxRecordQuery
    {
        public int QueryCount { get; private set; }
        public OutboxRecordState? LastState { get; private set; }
        public int LastMaxCount { get; private set; }

        public void Reset()
        {
            QueryCount = 0;
            LastState = null;
            LastMaxCount = 0;
        }

        public ValueTask<IReadOnlyList<OutboxRecordSummary>> QueryAsync(
            OutboxRecordState? state,
            int maxCount,
            CancellationToken cancellationToken = default)
        {
            QueryCount++;
            LastState = state;
            LastMaxCount = maxCount;
            IReadOnlyList<OutboxRecordSummary> records =
            [
                new(
                    new string('a', 64),
                    OutboxRecordState.DeadLetter,
                    3,
                    ParseTimestamp("2026-07-15T00:00:00+00:00"),
                    null,
                    null,
                    ParseTimestamp("2026-07-14T23:00:00+00:00"),
                    ParseTimestamp("2026-07-15T00:00:00+00:00"))
            ];
            return ValueTask.FromResult(records);
        }

        private static DateTimeOffset ParseTimestamp(string value) =>
            DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
    }

    public sealed class EmptyOutbox : IEventOutbox
    {
        public ValueTask EnqueueAsync(RewireEvent rewireEvent, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        public ValueTask<IReadOnlyList<OutboxMessage>> LeaseAsync(int maxCount, string leaseOwner, TimeSpan leaseDuration, DateTimeOffset now, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<OutboxMessage>>([]);
        public ValueTask MarkDeliveredAsync(string eventId, string leaseOwner, DateTimeOffset deliveredAt, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        public ValueTask ScheduleRetryAsync(string eventId, string leaseOwner, DateTimeOffset nextAttemptAt, string failureReason, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        public ValueTask MoveToDeadLetterAsync(string eventId, string leaseOwner, string failureReason, DateTimeOffset movedAt, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        public ValueTask<OutboxStatusSnapshot> GetStatusAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new OutboxStatusSnapshot(0, 0, 0, 0, null));
    }
}
