namespace Rewire.Application;

public sealed class OutboxDispatcher
{
    private readonly IEventOutbox _outbox;
    private readonly IEventDeliveryClient _deliveryClient;
    private readonly string _leaseOwner;
    private readonly TimeSpan _leaseDuration;
    private readonly TimeSpan _baseRetryDelay;
    private readonly TimeSpan _maximumRetryDelay;
    private readonly int _maximumAttempts;

    public OutboxDispatcher(
        IEventOutbox outbox,
        IEventDeliveryClient deliveryClient,
        string leaseOwner,
        TimeSpan leaseDuration,
        TimeSpan baseRetryDelay,
        TimeSpan maximumRetryDelay,
        int maximumAttempts)
    {
        ArgumentNullException.ThrowIfNull(outbox);
        ArgumentNullException.ThrowIfNull(deliveryClient);
        ArgumentException.ThrowIfNullOrWhiteSpace(leaseOwner);

        if (leaseDuration <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(leaseDuration), "Lease duration must be positive.");
        }

        if (baseRetryDelay <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(baseRetryDelay), "Base retry delay must be positive.");
        }

        if (maximumRetryDelay < baseRetryDelay)
        {
            throw new ArgumentOutOfRangeException(
                nameof(maximumRetryDelay),
                "Maximum retry delay must be at least the base retry delay.");
        }

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumAttempts);

        _outbox = outbox;
        _deliveryClient = deliveryClient;
        _leaseOwner = leaseOwner;
        _leaseDuration = leaseDuration;
        _baseRetryDelay = baseRetryDelay;
        _maximumRetryDelay = maximumRetryDelay;
        _maximumAttempts = maximumAttempts;
    }

    public async ValueTask<int> DispatchOnceAsync(
        int maximumBatchSize,
        DateTimeOffset now,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumBatchSize);

        var messages = await _outbox.LeaseAsync(
            maximumBatchSize,
            _leaseOwner,
            _leaseDuration,
            now,
            cancellationToken);

        foreach (var message in messages)
        {
            var result = await _deliveryClient.DeliverAsync(message.Payload, cancellationToken);

            if (result.IsSuccess)
            {
                await _outbox.MarkDeliveredAsync(
                    message.EventId,
                    _leaseOwner,
                    now,
                    cancellationToken);
                continue;
            }

            var failureReason = result.FailureReason
                ?? throw new InvalidOperationException("Failed deliveries must include a failure reason.");

            if (!result.IsTransientFailure || message.AttemptCount >= _maximumAttempts)
            {
                await _outbox.MoveToDeadLetterAsync(
                    message.EventId,
                    _leaseOwner,
                    failureReason,
                    now,
                    cancellationToken);
                continue;
            }

            await _outbox.ScheduleRetryAsync(
                message.EventId,
                _leaseOwner,
                now.Add(ComputeRetryDelay(message.AttemptCount)),
                failureReason,
                cancellationToken);
        }

        return messages.Count;
    }

    private TimeSpan ComputeRetryDelay(int attemptCount)
    {
        var exponent = Math.Min(Math.Max(attemptCount - 1, 0), 20);
        var retrySeconds = _baseRetryDelay.TotalSeconds * Math.Pow(2, exponent);
        return TimeSpan.FromSeconds(Math.Min(retrySeconds, _maximumRetryDelay.TotalSeconds));
    }
}
