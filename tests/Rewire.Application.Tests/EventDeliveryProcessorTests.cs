using Rewire.Domain;
using Xunit;

namespace Rewire.Application.Tests;

public sealed class EventDeliveryProcessorTests
{
    [Fact]
    public async Task SuccessfulDeliveryMarksMessageDelivered()
    {
        var now = new DateTimeOffset(2026, 7, 14, 20, 0, 0, TimeSpan.Zero);
        var outbox = new RecordingOutbox(CreateMessage(attemptCount: 1));
        var transport = new DelegateTransport(_ => DeliveryResult.Success());
        var processor = CreateProcessor(outbox, transport, now);

        var processed = await processor.RunOnceAsync();

        Assert.Equal(1, processed);
        Assert.Equal(outbox.Message.EventId, outbox.DeliveredEventId);
        Assert.Null(outbox.RetriedEventId);
        Assert.Null(outbox.DeadLetterEventId);
    }

    [Fact]
    public async Task TransientFailureSchedulesExponentialRetry()
    {
        var now = new DateTimeOffset(2026, 7, 14, 20, 0, 0, TimeSpan.Zero);
        var outbox = new RecordingOutbox(CreateMessage(attemptCount: 3));
        var transport = new DelegateTransport(_ => DeliveryResult.Retry("unavailable"));
        var processor = CreateProcessor(outbox, transport, now);

        await processor.RunOnceAsync();

        Assert.Equal(outbox.Message.EventId, outbox.RetriedEventId);
        Assert.Equal(now.AddSeconds(20), outbox.NextAttemptAt);
        Assert.Equal("unavailable", outbox.FailureReason);
    }

    [Fact]
    public async Task PermanentFailureMovesMessageToDeadLetter()
    {
        var now = new DateTimeOffset(2026, 7, 14, 20, 0, 0, TimeSpan.Zero);
        var outbox = new RecordingOutbox(CreateMessage(attemptCount: 1));
        var transport = new DelegateTransport(_ => DeliveryResult.PermanentFailure("invalid payload"));
        var processor = CreateProcessor(outbox, transport, now);

        await processor.RunOnceAsync();

        Assert.Equal(outbox.Message.EventId, outbox.DeadLetterEventId);
        Assert.Equal("invalid payload", outbox.FailureReason);
    }

    [Fact]
    public async Task MaximumAttemptsMovesTransientFailureToDeadLetter()
    {
        var now = new DateTimeOffset(2026, 7, 14, 20, 0, 0, TimeSpan.Zero);
        var outbox = new RecordingOutbox(CreateMessage(attemptCount: 5));
        var transport = new DelegateTransport(_ => DeliveryResult.Retry("still unavailable"));
        var processor = CreateProcessor(outbox, transport, now, maximumAttempts: 5);

        await processor.RunOnceAsync();

        Assert.Equal(outbox.Message.EventId, outbox.DeadLetterEventId);
        Assert.Null(outbox.RetriedEventId);
    }

    [Fact]
    public async Task TransportExceptionSchedulesRetry()
    {
        var now = new DateTimeOffset(2026, 7, 14, 20, 0, 0, TimeSpan.Zero);
        var outbox = new RecordingOutbox(CreateMessage(attemptCount: 1));
        var transport = new DelegateTransport(_ => throw new HttpRequestException("network down"));
        var processor = CreateProcessor(outbox, transport, now);

        await processor.RunOnceAsync();

        Assert.Equal(outbox.Message.EventId, outbox.RetriedEventId);
        Assert.Equal("network down", outbox.FailureReason);
    }

    private static EventDeliveryProcessor CreateProcessor(
        RecordingOutbox outbox,
        IEventDeliveryTransport transport,
        DateTimeOffset now,
        int maximumAttempts = 10) =>
        new(
            outbox,
            transport,
            new DeliveryOptions
            {
                BatchSize = 10,
                LeaseDuration = TimeSpan.FromMinutes(1),
                BaseRetryDelay = TimeSpan.FromSeconds(5),
                MaximumRetryDelay = TimeSpan.FromMinutes(1),
                MaximumAttempts = maximumAttempts
            },
            "worker-a",
            new FixedTimeProvider(now));

    private static OutboxMessage CreateMessage(int attemptCount)
    {
        var payload = RewireEvent.Create("rewire.event.v1", "node-a", "player.saved", 42, 1000, 16);
        return new OutboxMessage(
            payload.EventId,
            payload,
            attemptCount,
            DateTimeOffset.UnixEpoch,
            DateTimeOffset.UnixEpoch.AddMinutes(1));
    }

    private sealed class DelegateTransport(Func<RewireEvent, DeliveryResult> send) : IEventDeliveryTransport
    {
        public ValueTask<DeliveryResult> SendAsync(
            RewireEvent rewireEvent,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(send(rewireEvent));
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class RecordingOutbox(OutboxMessage message) : IEventOutbox
    {
        public OutboxMessage Message { get; } = message;

        public string? DeliveredEventId { get; private set; }

        public string? RetriedEventId { get; private set; }

        public string? DeadLetterEventId { get; private set; }

        public DateTimeOffset? NextAttemptAt { get; private set; }

        public string? FailureReason { get; private set; }

        public ValueTask EnqueueAsync(
            RewireEvent rewireEvent,
            CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        public ValueTask<IReadOnlyList<OutboxMessage>> LeaseAsync(
            int maxCount,
            string leaseOwner,
            TimeSpan leaseDuration,
            DateTimeOffset now,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<OutboxMessage>>([Message]);

        public ValueTask MarkDeliveredAsync(
            string eventId,
            string leaseOwner,
            DateTimeOffset deliveredAt,
            CancellationToken cancellationToken = default)
        {
            DeliveredEventId = eventId;
            return ValueTask.CompletedTask;
        }

        public ValueTask ScheduleRetryAsync(
            string eventId,
            string leaseOwner,
            DateTimeOffset nextAttemptAt,
            string failureReason,
            CancellationToken cancellationToken = default)
        {
            RetriedEventId = eventId;
            NextAttemptAt = nextAttemptAt;
            FailureReason = failureReason;
            return ValueTask.CompletedTask;
        }

        public ValueTask MoveToDeadLetterAsync(
            string eventId,
            string leaseOwner,
            string failureReason,
            DateTimeOffset movedAt,
            CancellationToken cancellationToken = default)
        {
            DeadLetterEventId = eventId;
            FailureReason = failureReason;
            return ValueTask.CompletedTask;
        }

        public ValueTask<OutboxStatusSnapshot> GetStatusAsync(
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new OutboxStatusSnapshot(0, 0, 0, 0, null));
    }
}
