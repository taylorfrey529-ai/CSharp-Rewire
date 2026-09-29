namespace Rewire.Application;

public sealed class CubaseControlRoutingProcessor
{
    private readonly ICubaseControlOutbox _controlOutbox;
    private readonly IGameActionOutbox _actionOutbox;
    private readonly WowMidiGameActionProfile _profile;
    private readonly DeliveryOptions _options;
    private readonly string _leaseOwner;
    private readonly TimeProvider _timeProvider;

    public CubaseControlRoutingProcessor(
        ICubaseControlOutbox controlOutbox,
        IGameActionOutbox actionOutbox,
        WowMidiGameActionProfile profile,
        DeliveryOptions options,
        string leaseOwner,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(controlOutbox);
        ArgumentNullException.ThrowIfNull(actionOutbox);
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(leaseOwner);

        options.Validate();
        _controlOutbox = controlOutbox;
        _actionOutbox = actionOutbox;
        _profile = profile;
        _options = options;
        _leaseOwner = leaseOwner;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async ValueTask<int> RunOnceAsync(CancellationToken cancellationToken = default)
    {
        var now = _timeProvider.GetUtcNow();
        var leased = await _controlOutbox.LeaseAsync(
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
        CubaseControlMessage message,
        CancellationToken cancellationToken)
    {
        try
        {
            var action = _profile.Map(message.Payload);
            if (action is not null)
            {
                await _actionOutbox.EnqueueAsync(action, cancellationToken);
            }

            await _controlOutbox.MarkRoutedAsync(
                message.EventId,
                _leaseOwner,
                _timeProvider.GetUtcNow(),
                cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            var now = _timeProvider.GetUtcNow();
            var failureReason = exception.Message;

            if (message.AttemptCount >= _options.MaximumAttempts)
            {
                await _controlOutbox.MoveToDeadLetterAsync(
                    message.EventId,
                    _leaseOwner,
                    failureReason,
                    now,
                    cancellationToken);
                return;
            }

            await _controlOutbox.ScheduleRetryAsync(
                message.EventId,
                _leaseOwner,
                now.Add(CalculateRetryDelay(message.AttemptCount)),
                failureReason,
                cancellationToken);
        }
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
