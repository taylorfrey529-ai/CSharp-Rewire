using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Rewire.Application;

namespace Rewire.Worker;

public sealed class CubaseControlRoutingWorker : BackgroundService
{
    private static readonly Action<ILogger, Exception?> LogIterationFailure =
        LoggerMessage.Define(
            LogLevel.Error,
            new EventId(1, nameof(CubaseControlRoutingWorker)),
            "The Cubase control routing worker iteration failed.");

    private readonly CubaseControlRoutingProcessor _processor;
    private readonly WorkerOptions _options;
    private readonly ILogger<CubaseControlRoutingWorker> _logger;

    public CubaseControlRoutingWorker(
        CubaseControlRoutingProcessor processor,
        WorkerOptions options,
        ILogger<CubaseControlRoutingWorker> logger)
    {
        ArgumentNullException.ThrowIfNull(processor);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(logger);

        options.Validate();
        _processor = processor;
        _options = options;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var processed = await _processor.RunOnceAsync(stoppingToken);
                if (processed == 0)
                {
                    await Task.Delay(_options.PollInterval, stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                LogIterationFailure(_logger, exception);
                await Task.Delay(_options.PollInterval, stoppingToken);
            }
        }
    }
}
