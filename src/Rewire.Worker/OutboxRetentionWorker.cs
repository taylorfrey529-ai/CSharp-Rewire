using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Rewire.Application;

namespace Rewire.Worker;

public sealed class OutboxRetentionWorker : BackgroundService
{
    private static readonly Action<ILogger, int, int, Exception?> LogPruned =
        LoggerMessage.Define<int, int>(
            LogLevel.Information,
            new EventId(4, nameof(OutboxRetentionWorker)),
            "Pruned terminal outbox records: delivered={DeliveredDeleted}, deadLetter={DeadLetterDeleted}.");

    private static readonly Action<ILogger, Exception?> LogPruneFailure =
        LoggerMessage.Define(
            LogLevel.Warning,
            new EventId(5, nameof(OutboxRetentionWorker)),
            "The outbox retention pass failed.");

    private readonly IOutboxRetention _retention;
    private readonly WorkerOptions _options;
    private readonly ILogger<OutboxRetentionWorker> _logger;

    public OutboxRetentionWorker(
        IOutboxRetention retention,
        WorkerOptions options,
        ILogger<OutboxRetentionWorker> logger)
    {
        ArgumentNullException.ThrowIfNull(retention);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(logger);

        options.Validate();
        _retention = retention;
        _options = options;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(_options.RetentionInterval);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var now = DateTimeOffset.UtcNow;
                var result = await _retention.PruneTerminalAsync(
                    now.Subtract(_options.DeliveredRetention),
                    now.Subtract(_options.DeadLetterRetention),
                    _options.RetentionBatchSize,
                    stoppingToken);

                if (result.TotalDeleted > 0)
                {
                    LogPruned(_logger, result.DeliveredDeleted, result.DeadLetterDeleted, null);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                LogPruneFailure(_logger, exception);
            }

            if (!await timer.WaitForNextTickAsync(stoppingToken))
            {
                break;
            }
        }
    }
}
