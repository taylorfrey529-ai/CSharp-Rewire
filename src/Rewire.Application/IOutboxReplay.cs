namespace Rewire.Application;

public interface IOutboxReplay
{
    ValueTask<int> ReplayDeadLettersAsync(
        int maxCount,
        DateTimeOffset availableAt,
        CancellationToken cancellationToken = default);
}
