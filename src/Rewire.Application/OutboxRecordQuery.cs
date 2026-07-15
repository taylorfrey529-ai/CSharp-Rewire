namespace Rewire.Application;

public enum OutboxRecordState
{
    None = 0,
    Pending = 1,
    Leased = 2,
    Delivered = 3,
    DeadLetter = 4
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
