using System.Net;
using System.Net.Http.Json;
using System.Threading.Channels;
using Melanchall.DryWetMidi.Multimedia;
using Rewire.Application;

namespace Rewire.CubaseMidiAdapter;

internal static class Program
{
    private const int QueueCapacity = 1024;
    private const int MaximumSendAttempts = 5;

    public static async Task<int> Main(string[] args)
    {
        if (!OperatingSystem.IsWindows() && !OperatingSystem.IsMacOS())
        {
            Console.Error.WriteLine(
                "The built-in MIDI device adapter requires Windows or macOS. " +
                "For the Cubase/Wine workflow, run the Windows build under Wine.");
            return 2;
        }

        if (args.Contains("--list-devices", StringComparer.Ordinal))
        {
            ListDevices();
            return 0;
        }

        var deviceName = RequireEnvironment("REWIRE_CUBASE_MIDI_DEVICE");
        var apiKey = RequireEnvironment("REWIRE_API_KEY");
        var nodeId = Environment.GetEnvironmentVariable("REWIRE_NODE_ID") ?? "cubase-local";
        var serviceBaseUri = ParseServiceBaseUri(
            Environment.GetEnvironmentVariable("REWIRE_SERVICE_BASE_URI"));

        var queue = Channel.CreateBounded<CubaseControlIngressRequest>(
            new BoundedChannelOptions(QueueCapacity)
            {
                FullMode = BoundedChannelFullMode.DropWrite,
                SingleReader = true,
                SingleWriter = false
            });

        using var httpClient = new HttpClient
        {
            BaseAddress = serviceBaseUri
        };
        httpClient.DefaultRequestHeaders.Add("X-Rewire-Api-Key", apiKey);

        using var inputDevice = InputDevice.GetByName(deviceName);
        using var cancellation = new CancellationTokenSource();
        long droppedCount = 0;

        ConsoleCancelEventHandler cancelHandler = (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            cancellation.Cancel();
        };
        Console.CancelKeyPress += cancelHandler;

        inputDevice.EventReceived += (_, eventArgs) =>
        {
            var request = CubaseMidiEventTranslator.Translate(
                eventArgs.Event,
                nodeId,
                CurrentTimestampMs());
            if (request is not null && !queue.Writer.TryWrite(request))
            {
                Interlocked.Increment(ref droppedCount);
            }
        };

        var senderTask = SendLoopAsync(
            queue.Reader,
            httpClient,
            cancellation.Token);

        try
        {
            inputDevice.StartEventsListening();
            Console.WriteLine(
                "Listening on MIDI device '" + deviceName +
                "' and forwarding supported events to " + serviceBaseUri + ".");

            try
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellation.Token);
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
            {
            }
        }
        finally
        {
            if (inputDevice.IsListeningForEvents)
            {
                inputDevice.StopEventsListening();
            }

            queue.Writer.TryComplete();
            Console.CancelKeyPress -= cancelHandler;
        }

        await senderTask;

        var dropped = Interlocked.Read(ref droppedCount);
        if (dropped > 0)
        {
            Console.Error.WriteLine(
                dropped.ToString(System.Globalization.CultureInfo.InvariantCulture) +
                " MIDI events were dropped because the bounded adapter queue was full.");
        }

        return 0;
    }

    private static async Task SendLoopAsync(
        ChannelReader<CubaseControlIngressRequest> reader,
        HttpClient httpClient,
        CancellationToken cancellationToken)
    {
        try
        {
            await foreach (var request in reader.ReadAllAsync(cancellationToken))
            {
                await SendWithRetryAsync(httpClient, request, cancellationToken);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    private static async Task SendWithRetryAsync(
        HttpClient httpClient,
        CubaseControlIngressRequest request,
        CancellationToken cancellationToken)
    {
        for (var attempt = 1; attempt <= MaximumSendAttempts; attempt++)
        {
            try
            {
                using var response = await httpClient.PostAsJsonAsync(
                    "v1/cubase/events",
                    request,
                    cancellationToken);

                if (response.StatusCode == HttpStatusCode.Accepted)
                {
                    return;
                }

                if (!IsTransient(response.StatusCode))
                {
                    Console.Error.WriteLine(
                        "C# Rewire rejected a MIDI event with HTTP " +
                        ((int)response.StatusCode).ToString(
                            System.Globalization.CultureInfo.InvariantCulture) +
                        ".");
                    return;
                }
            }
            catch (HttpRequestException) when (attempt < MaximumSendAttempts)
            {
            }

            if (attempt < MaximumSendAttempts)
            {
                await Task.Delay(
                    TimeSpan.FromMilliseconds(100 * attempt),
                    cancellationToken);
            }
        }

        Console.Error.WriteLine(
            "A MIDI event could not be delivered after bounded retries.");
    }

    private static bool IsTransient(HttpStatusCode statusCode) =>
        statusCode == HttpStatusCode.RequestTimeout ||
        statusCode == HttpStatusCode.TooManyRequests ||
        (int)statusCode >= 500;

    private static void ListDevices()
    {
        var devices = InputDevice.GetAll();
        try
        {
            foreach (var device in devices)
            {
                Console.WriteLine(device.Name);
            }
        }
        finally
        {
            foreach (var device in devices)
            {
                device.Dispose();
            }
        }
    }

    private static ulong CurrentTimestampMs() =>
        checked((ulong)DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());

    private static string RequireEnvironment(string name)
    {
        var value = Environment.GetEnvironmentVariable(name);
        return string.IsNullOrWhiteSpace(value)
            ? throw new InvalidOperationException(
                "Environment variable '" + name + "' is required.")
            : value;
    }

    private static Uri ParseServiceBaseUri(string? value)
    {
        var candidate = string.IsNullOrWhiteSpace(value)
            ? "http://127.0.0.1:8080/"
            : value;

        if (!Uri.TryCreate(candidate, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            throw new InvalidOperationException(
                "REWIRE_SERVICE_BASE_URI must be an absolute HTTP or HTTPS URI.");
        }

        var builder = new UriBuilder(uri);
        if (!builder.Path.EndsWith("/", StringComparison.Ordinal))
        {
            builder.Path += "/";
        }

        return builder.Uri;
    }
}
