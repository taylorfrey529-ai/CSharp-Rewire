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

public sealed class CubaseControlIngressHttpIntegrationTests :
    IClassFixture<CubaseControlIngressHttpIntegrationTests.ApplicationFactory>
{
    private const string ApiKey = "rewire-integration-test-api-key-0001";
    private readonly ApplicationFactory _factory;

    public CubaseControlIngressHttpIntegrationTests(ApplicationFactory factory)
    {
        _factory = factory;
        _factory.Outbox.Reset();
    }

    [Fact]
    public async Task CubaseIngressWithoutApiKeyReturnsUnauthorized()
    {
        using var client = _factory.CreateClient();

        var response = await client.PostAsJsonAsync(
            "/v1/cubase/events",
            CreateRequest());

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(0, _factory.Outbox.EnqueueCount);
    }

    [Fact]
    public async Task CubaseIngressDurablyAcceptsSupportedMidiEvent()
    {
        using var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Rewire-Api-Key", ApiKey);

        var response = await client.PostAsJsonAsync(
            "/v1/cubase/events",
            CreateRequest());
        var document = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal(1, _factory.Outbox.EnqueueCount);
        Assert.NotNull(_factory.Outbox.LastEvent);
        Assert.Equal("midi.note_on", _factory.Outbox.LastEvent.EventName);
        Assert.Equal((byte)60, _factory.Outbox.LastEvent.Data1);
        Assert.Equal(
            "cubase-local:midi.note_on:0:60:100:1234",
            document.GetProperty("eventId").GetString());
    }

    [Fact]
    public async Task CubaseIngressRejectsUnknownSchemaWithoutEnqueue()
    {
        using var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Rewire-Api-Key", ApiKey);

        var request = CreateRequest() with { Schema = "cubase.rewire.control.v2" };
        var response = await client.PostAsJsonAsync("/v1/cubase/events", request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, _factory.Outbox.EnqueueCount);
    }

    private static CubaseControlIngressRequest CreateRequest() =>
        new(
            CubaseControlContractCatalog.ControlSchemaV1,
            "cubase-local",
            "midi.note_on",
            0,
            60,
            100,
            1234);

    public sealed class ApplicationFactory : WebApplicationFactory<Program>
    {
        public RecordingCubaseControlOutbox Outbox { get; } = new();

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

                    services.RemoveAll<ICubaseControlOutbox>();
                    services.AddSingleton<ICubaseControlOutbox>(Outbox);
                });
        }
    }

    public sealed class RecordingCubaseControlOutbox : ICubaseControlOutbox
    {
        public int EnqueueCount { get; private set; }
        public CubaseControlEvent? LastEvent { get; private set; }

        public void Reset()
        {
            EnqueueCount = 0;
            LastEvent = null;
        }

        public ValueTask EnqueueAsync(
            CubaseControlEvent controlEvent,
            CancellationToken cancellationToken = default)
        {
            EnqueueCount++;
            LastEvent = controlEvent;
            return ValueTask.CompletedTask;
        }
    }
}
