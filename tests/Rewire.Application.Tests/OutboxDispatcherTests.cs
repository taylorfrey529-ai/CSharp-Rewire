using Rewire.Domain;
using Xunit;

namespace Rewire.Application.Tests;

public sealed class OutboxDispatcherTests
{
    [Fact]
    public async Task SuccessfulDeliveryMarksMessageDelivered()
    {
        var now = DateTimeOffset.UtcNow;
        var message = CreateMessage(attemptCount: 1, now);
        var outbox = new RecordingOutbox(message);
        var client = new StubDeliveryClient(EventDeliveryResult.Delivered());
        var dispatcher = CreateDispatcher(outbox, client);

        var processed = await dispatcher.DispatchOnceAsync(10, now);

        Assert.Equal(1, processed);
        Assert.Equal(message.EventId, outbox.DeliveredEventId);
        Assert.Null(outbox.RetriedEventId);
        Assert.Null(outbox.DeadLetteredEventId);
    }

    [Fact]
    public async Task TransientFailureSchedulesRetryWithBackoff()
    {
        var now = DateTimeOffset.UtcNow;
        var message = CreateMessage(attemptCount: 2, now);
        var outbox = new RecordingOutbox(message);
        var client = new StubDeliveryClient(EventDeliveryResult.Retry("temporary failure"));
        var dispatcher = CreateDispatcher(outbox, client);

        await dispatcher.DispatchOnceAsync(10, now);

        Assert.Equal(message.EventId, outbox.RetriedEventId);
        Assert.Equal(now.AddSeconds(10), outbox.NextAttemptAt);
        Assert.Equal("temporary failure", outbox.FailureReason);
    }

    [Fact]
    public async Task PermanentFailureMovesMessageToDeadLetter()
    {
        var now = DateTimeOffset.UtcNow;
        var message = CreateMessage(attemptCount: 1, now);
        var outbox = new RecordingOutbox(message);
        var client = new StubDeliveryClient(EventDeliveryResult.DeadLetter("invalid payload"));
        var dispatcher = CreateDispatcher(outbox, client);

        await dispatcher.DispatchOnceAsync(10, now);

        Assert.Equal(message.EventId, outbox.DeadLetteredEventId);
        Assert.Equal("invalid payload", outbox.FailureReason);
    }

    [Fact]
    public async Task ExhaustedTransientFailureMovesMessageToDeadLetter()
    {
        var now = DateTimeOffset.UtcNow;
        var message = CreateMessage(attemptCount: 3, now);
        var outbox = new RecordingOutbox(message);
        var client = new StubDeliveryClient(EventDeliveryResult.Retry("still unavailable"));
        var dispatcher = CreateDispatcher(outbox, client);

        await dispatcher.DispatchOnceAsync(10, now);

        Assert.Equal(message.EventId, outbox.DeadLetteredEventId);
        Assert.Equal("still unavailable", outbox.FailureReason);
    }

    private static OutboxDispatcher CreateDispatcher(
        IEventOutbox outbox,
        IEventDeliveryClient client) =>
        new(
            outbox,
            client,
            "worker-a",
            TimeSpan.FromMinutes(1),
            TimeSpan.FromSeconds(5),
            TimeSpan.FromMinutes(1),
            maximumAttempts: 3);

    private static OutboxMessage CreateMessage(int attemptCount, DateTimeOffset now)
    {
        var rewireEvent = RewireEvent.Create(
            "rewire.v1",
            "node-a",
            "player.updated",
            42,
            1_000,
            4);

        return new OutboxMessage(
            rewireEvent.EventId,
            rewireEvent,
            attemptCount,
            now,
            now.AddMinutes(1));
    }

    private sealed class StubDeliveryClient(EventDeliveryResult result) : IEventDeliveryClient
    {
        public ValueTask<EventDeliveryResult> DeliverAsync(
            RewireEvent rewireEvent,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(rewireEvent);
            return ValueTask.FromResult(result);
        }
    }

    private sealed class RecordingOutbox(OutboxMessage message) : IEventOutbox
    {
        public string? DeliveredEventId { get; private set; }

        public string? RetriedEventId { get; private set; }

        public string? DeadLetteredEventId { get; private set; }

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
            ValueTask.FromResult<IReadOnlyList<OutboxMessage>>([message]);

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
            DeadLetteredEventId = eventId;
            FailureReason = failureReason;
            return ValueTask.CompletedTask;
        }
    }
}
