namespace Rewire.Application;

public sealed record OutboxPruneResult(
    int DeliveredDeleted,
    int DeadLetterDeleted)
{
    public int TotalDeleted => DeliveredDeleted + DeadLetterDeleted;
}
