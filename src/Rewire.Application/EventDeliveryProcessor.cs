namespace Rewire.Application;

public sealed class EventDeliveryProcessor
{
    private readonly IEventOutbox _outbox;
    private readonly IEventDeliveryTransport _transport;
    private readonly DeliveryOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly string _leaseOwner;

    public EventDeliveryProcessor(
        IEventOutbox outbox,
        IEventDeliveryTransport transport,
        DeliveryOptions options,
        string leaseOwner,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(outbox);
        ArgumentNullException.ThrowIfNull(transport);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(leaseOwner);

        options.Validate();
        _outbox = outbox;
        _transport = transport;
        _options = options;
        _leaseOwner = leaseOwner;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async ValueTask<int> RunOnceAsync(CancellationToken cancellationToken = default)
    {
        var now = _timeProvider.GetUtcNow();
        var leased = await _outbox.LeaseAsync(
            _options.BatchSize,
            _leaseOwner,
            _options.LeaseDuration,
            now,
            cancellationToken);

        foreach (var message in leased)
        {
            await ProcessAsync(message, cancellationToken);
        }

        return leased.Count;
    }

    private async ValueTask ProcessAsync(
        OutboxMessage message,
        CancellationToken cancellationToken)
    {
        DeliveryResult result;

        try
        {
            result = await _transport.SendAsync(message.Payload, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            result = DeliveryResult.Retry(exception.Message);
        }

        var now = _timeProvider.GetUtcNow();

        if (result.Succeeded)
        {
            await _outbox.MarkDeliveredAsync(
                message.EventId,
                _leaseOwner,
                now,
                cancellationToken);
            return;
        }

        var failureReason = result.FailureReason ?? "Delivery failed without a reason.";
        if (result.IsPermanentFailure || message.AttemptCount >= _options.MaximumAttempts)
        {
            await _outbox.MoveToDeadLetterAsync(
                message.EventId,
                _leaseOwner,
                failureReason,
                now,
                cancellationToken);
            return;
        }

        await _outbox.ScheduleRetryAsync(
            message.EventId,
            _leaseOwner,
            now.Add(CalculateRetryDelay(message.AttemptCount)),
            failureReason,
            cancellationToken);
    }

    private TimeSpan CalculateRetryDelay(int attemptCount)
    {
        var exponent = Math.Clamp(attemptCount - 1, 0, 30);
        var multiplier = Math.Pow(2, exponent);
        var delayTicks = Math.Min(
            _options.BaseRetryDelay.Ticks * multiplier,
            _options.MaximumRetryDelay.Ticks);

        return TimeSpan.FromTicks((long)delayTicks);
    }
}
