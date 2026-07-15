namespace Rewire.Application;

public enum OutboxRecordState
{
    Pending = 0,
    Leased = 1,
    Delivered = 2,
    DeadLetter = 3
}

public sealed record OutboxRecordSummary(
    string RecordId,
    OutboxRecordState State,
    int AttemptCount,
    DateTimeOffset AvailableAt,
    DateTimeOffset? LeaseExpiresAt,
    DateTimeOffset? DeliveredAt,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

public interface IOutboxRecordQuery
{
    ValueTask<IReadOnlyList<OutboxRecordSummary>> QueryAsync(
        OutboxRecordState? state,
        int maxCount,
        CancellationToken cancellationToken = default);
}
