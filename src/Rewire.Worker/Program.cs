using Google.Api.Gax;
using Google.Cloud.Firestore;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Rewire.Application;
using Rewire.Infrastructure.Firestore;
using Rewire.Infrastructure.Sqlite;
using Rewire.Worker;

var builder = WebApplication.CreateBuilder(args);

var configuration = builder.Configuration;
var firestoreOptions = new FirestoreOptions
{
    ProjectId = Require(configuration["Firestore:ProjectId"], "Firestore:ProjectId"),
    DatabaseId = configuration["Firestore:DatabaseId"] ?? "(default)",
    CollectionName = configuration["Firestore:CollectionName"] ?? "rewire-player-state"
};
firestoreOptions.Validate();

var deliveryOptions = new DeliveryOptions
{
    BatchSize = ParseInt(configuration["Delivery:BatchSize"], 100, "Delivery:BatchSize"),
    LeaseDuration = ParseDuration(configuration["Delivery:LeaseDuration"], TimeSpan.FromMinutes(1), "Delivery:LeaseDuration"),
    BaseRetryDelay = ParseDuration(configuration["Delivery:BaseRetryDelay"], TimeSpan.FromSeconds(5), "Delivery:BaseRetryDelay"),
    MaximumRetryDelay = ParseDuration(configuration["Delivery:MaximumRetryDelay"], TimeSpan.FromMinutes(5), "Delivery:MaximumRetryDelay"),
    MaximumAttempts = ParseInt(configuration["Delivery:MaximumAttempts"], 10, "Delivery:MaximumAttempts")
};
deliveryOptions.Validate();

var workerOptions = new WorkerOptions
{
    SqliteConnectionString = configuration["Worker:SqliteConnectionString"] ?? "Data Source=rewire.db",
    LeaseOwner = configuration["Worker:LeaseOwner"] ?? $"{Environment.MachineName}-{Environment.ProcessId}",
    PollInterval = ParseDuration(configuration["Worker:PollInterval"], TimeSpan.FromSeconds(1), "Worker:PollInterval"),
    StatusInterval = ParseDuration(configuration["Worker:StatusInterval"], TimeSpan.FromMinutes(1), "Worker:StatusInterval"),
    RetentionInterval = ParseDuration(configuration["Worker:RetentionInterval"], TimeSpan.FromHours(1), "Worker:RetentionInterval"),
    DeliveredRetention = ParseDuration(configuration["Worker:DeliveredRetention"], TimeSpan.FromDays(7), "Worker:DeliveredRetention"),
    DeadLetterRetention = ParseDuration(configuration["Worker:DeadLetterRetention"], TimeSpan.FromDays(30), "Worker:DeadLetterRetention"),
    RetentionBatchSize = ParseInt(configuration["Worker:RetentionBatchSize"], 1000, "Worker:RetentionBatchSize")
};
workerOptions.Validate();

var ingressApiKey = Require(configuration["Ingress:ApiKey"], "Ingress:ApiKey");

builder.Services.AddSingleton(firestoreOptions);
builder.Services.AddSingleton(deliveryOptions);
builder.Services.AddSingleton(workerOptions);
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<IngressControl>();
builder.Services.AddSingleton<DeliveryDrainCoordinator>();
builder.Services.AddSingleton(new ApiKeyAuthenticator(ingressApiKey));
builder.Services.AddSingleton(
    _ => new FirestoreDbBuilder
    {
        ProjectId = firestoreOptions.ProjectId,
        DatabaseId = firestoreOptions.DatabaseId,
        EmulatorDetection = EmulatorDetection.EmulatorOrProduction
    }.Build());
builder.Services.AddSingleton<IEventOutbox>(
    _ => new SqliteEventOutbox(workerOptions.SqliteConnectionString));
builder.Services.AddSingleton<ICubaseControlOutbox>(
    _ => new SqliteCubaseControlOutbox(workerOptions.SqliteConnectionString));
builder.Services.AddSingleton<IOutboxRetention>(
    _ => new SqliteOutboxRetention(workerOptions.SqliteConnectionString));
builder.Services.AddSingleton<IOutboxReplay>(
    _ => new SqliteOutboxReplay(workerOptions.SqliteConnectionString));
builder.Services.AddSingleton<IOutboxRecordQuery>(
    _ => new SqliteOutboxRecordQuery(workerOptions.SqliteConnectionString));
builder.Services.AddSingleton<IEventDeliveryTransport, FirestoreEventDeliveryTransport>();
builder.Services.AddSingleton<EventIngressService>();
builder.Services.AddSingleton<CubaseControlIngressService>();
builder.Services.AddSingleton(
    serviceProvider => new EventDeliveryProcessor(
        serviceProvider.GetRequiredService<IEventOutbox>(),
        serviceProvider.GetRequiredService<IEventDeliveryTransport>(),
        deliveryOptions,
        workerOptions.LeaseOwner));
builder.Services.AddHostedService<DeliveryWorker>();
builder.Services.AddHostedService<OutboxStatusReporter>();
builder.Services.AddHostedService<OutboxRetentionWorker>();

var app = builder.Build();

app.MapGet("/health/live", () => Results.Ok(new { status = "live" }));
app.MapGet(
    "/health/ready",
    async (IEventOutbox outbox, CancellationToken cancellationToken) =>
    {
        await outbox.GetStatusAsync(cancellationToken);
        return Results.Ok(new { status = "ready" });
    });
app.MapGet(
    "/v1/operations/outbox",
    async (
        HttpRequest httpRequest,
        ApiKeyAuthenticator authenticator,
        IEventOutbox outbox,
        IngressControl ingressControl,
        TimeProvider timeProvider,
        CancellationToken cancellationToken) =>
    {
        if (!IsAuthorized(httpRequest, authenticator))
        {
            return Results.Unauthorized();
        }

        var status = await outbox.GetStatusAsync(cancellationToken);
        var now = timeProvider.GetUtcNow();
        var oldestOutstandingAgeSeconds = status.OldestOutstandingAt is null
            ? (long?)null
            : Math.Max(0, (long)(now - status.OldestOutstandingAt.Value).TotalSeconds);

        return Results.Ok(new
        {
            observedAt = now,
            ingressPaused = ingressControl.IsPaused,
            status.PendingCount,
            status.LeasedCount,
            status.DeliveredCount,
            status.DeadLetterCount,
            status.OldestOutstandingAt,
            oldestOutstandingAgeSeconds
        });
    });
app.MapGet(
    "/v1/operations/outbox/records",
    async (
        HttpRequest httpRequest,
        string? state,
        int? maxCount,
        ApiKeyAuthenticator authenticator,
        IEventOutbox outbox,
        IOutboxRecordQuery recordQuery,
        CancellationToken cancellationToken) =>
    {
        if (!IsAuthorized(httpRequest, authenticator))
        {
            return Results.Unauthorized();
        }

        var requestedCount = maxCount ?? 50;
        if (requestedCount is < 1 or > 100)
        {
            return Results.BadRequest(new { error = "maxCount must be between 1 and 100." });
        }

        if (!TryParseOutboxRecordState(state, out var parsedState))
        {
            return Results.BadRequest(new { error = "state must be pending, leased, delivered, or dead-letter." });
        }

        await outbox.GetStatusAsync(cancellationToken);
        var records = await recordQuery.QueryAsync(parsedState, requestedCount, cancellationToken);
        return Results.Ok(new
        {
            count = records.Count,
            records = records.Select(record => new
            {
                record.RecordId,
                state = FormatOutboxRecordState(record.State),
                record.AttemptCount,
                record.AvailableAt,
                record.LeaseExpiresAt,
                record.DeliveredAt,
                record.CreatedAt,
                record.UpdatedAt
            })
        });
    });
app.MapPost(
    "/v1/operations/outbox/drain",
    async (
        HttpRequest httpRequest,
        int? timeoutSeconds,
        ApiKeyAuthenticator authenticator,
        DeliveryDrainCoordinator coordinator,
        IngressControl ingressControl,
        CancellationToken cancellationToken) =>
    {
        if (!IsAuthorized(httpRequest, authenticator))
        {
            return Results.Unauthorized();
        }

        var requestedTimeoutSeconds = timeoutSeconds ?? 30;
        if (requestedTimeoutSeconds is < 1 or > 300)
        {
            return Results.BadRequest(new { error = "timeoutSeconds must be between 1 and 300." });
        }

        var result = await coordinator.DrainAsync(
            TimeSpan.FromSeconds(requestedTimeoutSeconds),
            TimeSpan.FromMilliseconds(250),
            cancellationToken);
        var response = new
        {
            result.Drained,
            ingressPaused = ingressControl.IsPaused,
            result.PendingCount,
            result.LeasedCount,
            result.ObservedAt,
            elapsedSeconds = Math.Max(0, (long)result.Elapsed.TotalSeconds)
        };

        if (result.Drained)
        {
            return Results.Ok(response);
        }

        return Results.Accepted(value: response);
    });
app.MapPost(
    "/v1/operations/outbox/dead-letters/replay",
    async (
        HttpRequest httpRequest,
        int? maxCount,
        ApiKeyAuthenticator authenticator,
        IOutboxReplay replay,
        TimeProvider timeProvider,
        CancellationToken cancellationToken) =>
    {
        if (!IsAuthorized(httpRequest, authenticator))
        {
            return Results.Unauthorized();
        }

        var requestedCount = maxCount ?? 100;
        if (requestedCount is < 1 or > 1000)
        {
            return Results.BadRequest(new { error = "maxCount must be between 1 and 1000." });
        }

        var availableAt = timeProvider.GetUtcNow();
        var replayedCount = await replay.ReplayDeadLettersAsync(
            requestedCount,
            availableAt,
            cancellationToken);
        return Results.Ok(new { replayedCount, availableAt });
    });
app.MapPost(
    "/v1/operations/ingress/pause",
    (HttpRequest httpRequest, ApiKeyAuthenticator authenticator, IngressControl ingressControl) =>
    {
        if (!IsAuthorized(httpRequest, authenticator))
        {
            return Results.Unauthorized();
        }

        ingressControl.Pause();
        return Results.Ok(new { ingressPaused = true });
    });
app.MapPost(
    "/v1/operations/ingress/resume",
    (HttpRequest httpRequest, ApiKeyAuthenticator authenticator, IngressControl ingressControl) =>
    {
        if (!IsAuthorized(httpRequest, authenticator))
        {
            return Results.Unauthorized();
        }

        if (!ingressControl.Resume())
        {
            return Results.Conflict(new
            {
                error = "Ingress cannot be resumed while a delivery drain is active.",
                ingressPaused = true
            });
        }

        return Results.Ok(new { ingressPaused = false });
    });
app.MapPost(
    "/v1/cubase/events",
    async (
        HttpRequest httpRequest,
        CubaseControlIngressRequest request,
        ApiKeyAuthenticator authenticator,
        IngressControl ingressControl,
        CubaseControlIngressService ingressService,
        CancellationToken cancellationToken) =>
    {
        if (!IsAuthorized(httpRequest, authenticator))
        {
            return Results.Unauthorized();
        }

        if (ingressControl.IsPaused)
        {
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        try
        {
            var result = await ingressService.IngestAsync(request, cancellationToken);
            return Results.Accepted(value: result);
        }
        catch (ArgumentException exception)
        {
            return Results.BadRequest(new { error = exception.Message });
        }
    });
app.MapPost(
    "/v1/events",
    async (
        HttpRequest httpRequest,
        EventIngressRequest request,
        ApiKeyAuthenticator authenticator,
        IngressControl ingressControl,
        EventIngressService ingressService,
        CancellationToken cancellationToken) =>
    {
        if (!IsAuthorized(httpRequest, authenticator))
        {
            return Results.Unauthorized();
        }

        using var ingressAdmission = ingressControl.TryAcquireIngress();
        if (ingressAdmission is null)
        {
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        try
        {
            var result = await ingressService.IngestAsync(request, cancellationToken);
            return Results.Accepted(value: result);
        }
        catch (ArgumentException exception)
        {
            return Results.BadRequest(new { error = exception.Message });
        }
    });

await app.RunAsync();

static bool IsAuthorized(HttpRequest request, ApiKeyAuthenticator authenticator) =>
    authenticator.IsAuthorized(request.Headers["X-Rewire-Api-Key"].ToString());

static bool TryParseOutboxRecordState(string? value, out OutboxRecordState? state)
{
    state = value?.Trim().ToLowerInvariant() switch
    {
        null or "" => null,
        "pending" => OutboxRecordState.Pending,
        "leased" => OutboxRecordState.Leased,
        "delivered" => OutboxRecordState.Delivered,
        "dead-letter" => OutboxRecordState.DeadLetter,
        _ => (OutboxRecordState?)null
    };

    return string.IsNullOrWhiteSpace(value) || state is not null;
}

static string FormatOutboxRecordState(OutboxRecordState state) => state switch
{
    OutboxRecordState.Pending => "pending",
    OutboxRecordState.Leased => "leased",
    OutboxRecordState.Delivered => "delivered",
    OutboxRecordState.DeadLetter => "dead-letter",
    _ => throw new ArgumentOutOfRangeException(nameof(state), state, "Unsupported outbox state.")
};

static string Require(string? value, string key) =>
    string.IsNullOrWhiteSpace(value)
        ? throw new InvalidOperationException($"Configuration value '{key}' is required.")
        : value;

static int ParseInt(string? value, int fallback, string key) =>
    string.IsNullOrWhiteSpace(value)
        ? fallback
        : int.TryParse(value, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : throw new InvalidOperationException($"Configuration value '{key}' must be an integer.");

static TimeSpan ParseDuration(string? value, TimeSpan fallback, string key) =>
    string.IsNullOrWhiteSpace(value)
        ? fallback
        : TimeSpan.TryParse(value, System.Globalization.CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : throw new InvalidOperationException($"Configuration value '{key}' must be a TimeSpan.");

public partial class Program;
