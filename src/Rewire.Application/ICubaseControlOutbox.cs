using Rewire.Domain;

namespace Rewire.Application;

public interface ICubaseControlOutbox
{
    ValueTask EnqueueAsync(
        CubaseControlEvent controlEvent,
        CancellationToken cancellationToken = default);
}
