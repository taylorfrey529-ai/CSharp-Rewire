using Rewire.Domain;

namespace Rewire.Application;

public interface IEventOutbox
{
    ValueTask EnqueueAsync(RewireEvent rewireEvent, CancellationToken cancellationToken = default);
}
