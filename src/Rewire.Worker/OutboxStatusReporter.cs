using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Rewire.Application;

namespace Rewire.Worker;

public sealed class OutboxStatusReporter : BackgroundService
{
    private static readonly Action<ILogger, long, long, long, long, DateTimeOffset?, Exception?> LogStatus =
        LoggerMessage.Define<long, long, long, long, DateTimeOffset?>(
            LogLevel.Information,
            new EventId(2, nameof(OutboxStatusReporter)),
            "Outbox status: pending={PendingCount}, leased={LeasedCount}, delivered={DeliveredCount}, deadLetter={DeadLetterCount}, oldestOutstandingAt={OldestOutstandingAt}.");

    private static readonly Action<ILogger, Exception?> LogStatusFailure =
        LoggerMessage.Define(
            LogLevel.Warning,
            new EventId(3, nameof(OutboxStatusReporter)),
            "The outbox status query failed.");

    private readonly IEventOutbox _outbox;
    private readonly WorkerOptions _options;
    private readonly ILogger<OutboxStatusReporter> _logger;

    public OutboxStatusReporter(
        IEventOutbox outbox,
        WorkerOptions options,
        ILogger<OutboxStatusReporter> logger)
    {
        ArgumentNullException.ThrowIfNull(outbox);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(logger);

        options.Validate();
        _outbox = outbox;
        _options = options;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(_options.StatusInterval);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var status = await _outbox.GetStatusAsync(stoppingToken);
                LogStatus(
                    _logger,
                    status.PendingCount,
                    status.LeasedCount,
                    status.DeliveredCount,
                    status.DeadLetterCount,
                    status.OldestOutstandingAt,
                    null);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                LogStatusFailure(_logger, exception);
            }

            if (!await timer.WaitForNextTickAsync(stoppingToken))
            {
                break;
            }
        }
    }
}
