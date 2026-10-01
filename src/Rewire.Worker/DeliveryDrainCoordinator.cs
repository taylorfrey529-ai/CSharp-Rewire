using Rewire.Application;

namespace Rewire.Worker;

public sealed record DeliveryDrainResult(
    bool Drained,
    long PendingCount,
    long LeasedCount,
    DateTimeOffset ObservedAt,
    TimeSpan Elapsed);

public sealed class DeliveryDrainCoordinator
{
    private readonly IEventOutbox _outbox;
    private readonly IngressControl _ingressControl;
    private readonly TimeProvider _timeProvider;

    public DeliveryDrainCoordinator(
        IEventOutbox outbox,
        IngressControl ingressControl,
        TimeProvider timeProvider)
    {
        _outbox = outbox;
        _ingressControl = ingressControl;
        _timeProvider = timeProvider;
    }

    public async ValueTask<DeliveryDrainResult> DrainAsync(
        TimeSpan timeout,
        TimeSpan pollInterval,
        CancellationToken cancellationToken = default)
    {
        if (timeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(timeout), timeout, "Timeout must be positive.");
        }

        if (pollInterval <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(pollInterval), pollInterval, "Poll interval must be positive.");
        }

        var startedAt = _timeProvider.GetUtcNow();
        var deadline = startedAt + timeout;
        using var timeoutCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCancellation.CancelAfter(timeout);

        try
        {
            using var drainOperation = await _ingressControl.BeginDrainAsync(timeoutCancellation.Token);

            while (true)
            {
                var status = await _outbox.GetStatusAsync(timeoutCancellation.Token);
                var observedAt = _timeProvider.GetUtcNow();
                var drained = status.PendingCount == 0 && status.LeasedCount == 0;
                if (drained || observedAt >= deadline)
                {
                    return new DeliveryDrainResult(
                        drained,
                        status.PendingCount,
                        status.LeasedCount,
                        observedAt,
                        observedAt - startedAt);
                }

                var remaining = deadline - observedAt;
                var delay = remaining < pollInterval ? remaining : pollInterval;
                await Task.Delay(delay, _timeProvider, timeoutCancellation.Token);
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            var status = await _outbox.GetStatusAsync(cancellationToken);
            var observedAt = _timeProvider.GetUtcNow();
            return new DeliveryDrainResult(
                false,
                status.PendingCount,
                status.LeasedCount,
                observedAt,
                observedAt - startedAt);
        }
    }
}
