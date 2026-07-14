using Rewire.Domain;

namespace Rewire.Application;

public interface IEventDeliveryTransport
{
    ValueTask<DeliveryResult> SendAsync(
        RewireEvent rewireEvent,
        CancellationToken cancellationToken = default);
}
