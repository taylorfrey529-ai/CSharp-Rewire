using Rewire.Domain;

namespace Rewire.Application;

public sealed class CubaseControlIngressService
{
    private readonly ICubaseControlOutbox _outbox;

    public CubaseControlIngressService(ICubaseControlOutbox outbox)
    {
        ArgumentNullException.ThrowIfNull(outbox);
        _outbox = outbox;
    }

    public async ValueTask<CubaseControlIngressResult> IngestAsync(
        CubaseControlIngressRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var schema = request.Schema ?? string.Empty;
        var eventName = request.EventName ?? string.Empty;
        CubaseControlContractCatalog.Validate(schema, eventName);

        var controlEvent = CubaseControlEvent.Create(
            schema,
            request.NodeId ?? string.Empty,
            eventName,
            request.Channel,
            request.Data1,
            request.Data2,
            request.TimestampMs);

        await _outbox.EnqueueAsync(controlEvent, cancellationToken);
        return new CubaseControlIngressResult(controlEvent.EventId);
    }
}
