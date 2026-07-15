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
using Xunit;

namespace Rewire.Integration.Tests;

public sealed class DeadLetterReplayHttpIntegrationTests : IClassFixture<DeadLetterReplayHttpIntegrationTests.ApplicationFactory>
{
    private const string ApiKey = "rewire-integration-test-api-key-0001";
    private readonly ApplicationFactory _factory;

    public DeadLetterReplayHttpIntegrationTests(ApplicationFactory factory)
    {
        _factory = factory;
        _factory.Replay.Reset();
    }

    [Fact]
    public async Task ReplayWithoutApiKeyReturnsUnauthorized()
    {
        using var client = _factory.CreateClient();

        var response = await client.PostAsync(
            "/v1/operations/outbox/dead-letters/replay?maxCount=25",
            null);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(0, _factory.Replay.CallCount);
    }

    [Fact]
    public async Task ReplayWithApiKeyUsesBoundedBatchAndReturnsCount()
    {
        _factory.Replay.Result = 7;
        using var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Rewire-Api-Key", ApiKey);

        var response = await client.PostAsync(
            "/v1/operations/outbox/dead-letters/replay?maxCount=25",
            null);
        var document = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(7, document.GetProperty("replayedCount").GetInt32());
        Assert.Equal(25, _factory.Replay.LastMaxCount);
        Assert.Equal(1, _factory.Replay.CallCount);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1001)]
    public async Task ReplayRejectsOutOfRangeBatchWithoutMutation(int maxCount)
    {
        using var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Rewire-Api-Key", ApiKey);

        var response = await client.PostAsync(
            $"/v1/operations/outbox/dead-letters/replay?maxCount={maxCount}",
            null);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, _factory.Replay.CallCount);
    }

    public sealed class ApplicationFactory : WebApplicationFactory<Program>
    {
        public RecordingReplay Replay { get; } = new();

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

                    services.RemoveAll<IOutboxReplay>();
                    services.AddSingleton<IOutboxReplay>(Replay);
                });
        }
    }

    public sealed class RecordingReplay : IOutboxReplay
    {
        public int CallCount { get; private set; }
        public int LastMaxCount { get; private set; }
        public int Result { get; set; }

        public void Reset()
        {
            CallCount = 0;
            LastMaxCount = 0;
            Result = 0;
        }

        public ValueTask<int> ReplayDeadLettersAsync(
            int maxCount,
            DateTimeOffset availableAt,
            CancellationToken cancellationToken = default)
        {
            CallCount++;
            LastMaxCount = maxCount;
            return ValueTask.FromResult(Result);
        }
    }
}
