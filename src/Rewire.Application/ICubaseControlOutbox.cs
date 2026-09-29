using Rewire.Domain;

namespace Rewire.Application;

public interface ICubaseControlOutbox
{
    ValueTask EnqueueAsync(
        CubaseControlEvent controlEvent,
        CancellationToken cancellationToken = default);

    ValueTask<IReadOnlyList<CubaseControlMessage>> LeaseAsync(
        int maxCount,
        string leaseOwner,
        TimeSpan leaseDuration,
        DateTimeOffset now,
        CancellationToken cancellationToken = default);

    ValueTask MarkRoutedAsync(
        string eventId,
        string leaseOwner,
        DateTimeOffset routedAt,
        CancellationToken cancellationToken = default);

    ValueTask ScheduleRetryAsync(
        string eventId,
        string leaseOwner,
        DateTimeOffset nextAttemptAt,
        string failureReason,
        CancellationToken cancellationToken = default);

    ValueTask MoveToDeadLetterAsync(
        string eventId,
        string leaseOwner,
        string failureReason,
        DateTimeOffset movedAt,
        CancellationToken cancellationToken = default);
}
