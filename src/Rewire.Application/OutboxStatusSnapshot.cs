namespace Rewire.Application;

public sealed record OutboxStatusSnapshot(
    long PendingCount,
    long LeasedCount,
    long DeliveredCount,
    long DeadLetterCount,
    DateTimeOffset? OldestOutstandingAt);
