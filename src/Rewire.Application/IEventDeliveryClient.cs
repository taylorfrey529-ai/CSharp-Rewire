using Rewire.Domain;

namespace Rewire.Application;

public interface IEventDeliveryClient
{
    ValueTask<EventDeliveryResult> DeliverAsync(
        RewireEvent rewireEvent,
        CancellationToken cancellationToken = default);
}
