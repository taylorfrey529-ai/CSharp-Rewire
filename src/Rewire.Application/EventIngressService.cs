using Rewire.Domain;

namespace Rewire.Application;

public sealed class EventIngressService
{
    private readonly IEventOutbox _outbox;

    public EventIngressService(IEventOutbox outbox)
    {
        ArgumentNullException.ThrowIfNull(outbox);
        _outbox = outbox;
    }

    public async ValueTask<EventIngressResult> IngestAsync(
        EventIngressRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.PlayerGuid == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(request), "PlayerGuid must be greater than zero.");
        }

        if (request.TimestampMs == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(request), "TimestampMs must be greater than zero.");
        }

        var schema = request.Schema ?? string.Empty;
        var eventName = request.EventName ?? string.Empty;
        EventContractCatalog.Validate(schema, eventName);

        var rewireEvent = RewireEvent.Create(
            schema,
            request.NodeId ?? string.Empty,
            eventName,
            request.PlayerGuid,
            request.TimestampMs,
            request.ShardCount);

        await _outbox.EnqueueAsync(rewireEvent, cancellationToken);
        return new EventIngressResult(rewireEvent.EventId, rewireEvent.ShardId);
    }
}
