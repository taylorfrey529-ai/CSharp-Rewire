namespace Rewire.Application;

public interface IOutboxRetention
{
    ValueTask<OutboxPruneResult> PruneTerminalAsync(
        DateTimeOffset deliveredBefore,
        DateTimeOffset deadLetterBefore,
        int maxRowsPerState,
        CancellationToken cancellationToken = default);
}
