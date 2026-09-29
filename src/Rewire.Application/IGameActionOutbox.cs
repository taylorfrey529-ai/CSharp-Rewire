using Rewire.Domain;

namespace Rewire.Application;

public interface IGameActionOutbox
{
    ValueTask EnqueueAsync(
        WowGameAction action,
        CancellationToken cancellationToken = default);
}
