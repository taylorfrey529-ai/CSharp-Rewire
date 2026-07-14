using Rewire.Domain;

namespace Rewire.Application;

public interface IEventOutbox
{
    ValueTask EnqueueAsync(RewireEvent rewireEvent, CancellationToken cancellationToken = default);

    ValueTask<IReadOnlyList<OutboxMessage>> LeaseAsync(
        int maxCount,
        string leaseOwner,
        TimeSpan leaseDuration,
        DateTimeOffset now,
        CancellationToken cancellationToken = default);

    ValueTask MarkDeliveredAsync(
        string eventId,
        string leaseOwner,
        DateTimeOffset deliveredAt,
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

    ValueTask<OutboxStatusSnapshot> GetStatusAsync(
        CancellationToken cancellationToken = default);

    ValueTask<OutboxPruneResult> PruneTerminalAsync(
        DateTimeOffset deliveredBefore,
        DateTimeOffset deadLetterBefore,
        int maxRowsPerState,
        CancellationToken cancellationToken = default);
}
