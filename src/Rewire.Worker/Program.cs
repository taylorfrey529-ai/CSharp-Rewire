using Google.Api.Gax;
using Google.Cloud.Firestore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Rewire.Application;
using Rewire.Infrastructure.Firestore;
using Rewire.Infrastructure.Sqlite;
using Rewire.Worker;

var builder = Host.CreateApplicationBuilder(args);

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

builder.Services.AddSingleton(firestoreOptions);
builder.Services.AddSingleton(deliveryOptions);
builder.Services.AddSingleton(workerOptions);
builder.Services.AddSingleton(
    _ => new FirestoreDbBuilder
    {
        ProjectId = firestoreOptions.ProjectId,
        DatabaseId = firestoreOptions.DatabaseId,
        EmulatorDetection = EmulatorDetection.EmulatorOrProduction
    }.Build());
builder.Services.AddSingleton<IEventOutbox>(
    _ => new SqliteEventOutbox(workerOptions.SqliteConnectionString));
builder.Services.AddSingleton<IOutboxRetention>(
    _ => new SqliteOutboxRetention(workerOptions.SqliteConnectionString));
builder.Services.AddSingleton<IEventDeliveryTransport, FirestoreEventDeliveryTransport>();
builder.Services.AddSingleton(
    serviceProvider => new EventDeliveryProcessor(
        serviceProvider.GetRequiredService<IEventOutbox>(),
        serviceProvider.GetRequiredService<IEventDeliveryTransport>(),
        deliveryOptions,
        workerOptions.LeaseOwner));
builder.Services.AddHostedService<DeliveryWorker>();
builder.Services.AddHostedService<OutboxStatusReporter>();
builder.Services.AddHostedService<OutboxRetentionWorker>();

using var host = builder.Build();
await host.RunAsync();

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
