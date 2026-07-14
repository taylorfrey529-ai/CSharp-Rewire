namespace Rewire.Worker;

public sealed class WorkerOptions
{
    public string SqliteConnectionString { get; init; } = "Data Source=rewire.db";

    public string LeaseOwner { get; init; } = $"{Environment.MachineName}-{Environment.ProcessId}";

    public TimeSpan PollInterval { get; init; } = TimeSpan.FromSeconds(1);

    public TimeSpan StatusInterval { get; init; } = TimeSpan.FromMinutes(1);

    public TimeSpan RetentionInterval { get; init; } = TimeSpan.FromHours(1);

    public TimeSpan DeliveredRetention { get; init; } = TimeSpan.FromDays(7);

    public TimeSpan DeadLetterRetention { get; init; } = TimeSpan.FromDays(30);

    public int RetentionBatchSize { get; init; } = 1000;

    public void Validate()
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(SqliteConnectionString);
        ArgumentException.ThrowIfNullOrWhiteSpace(LeaseOwner);

        if (PollInterval <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(PollInterval));
        }

        if (StatusInterval <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(StatusInterval));
        }

        if (RetentionInterval <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(RetentionInterval));
        }

        if (DeliveredRetention <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(DeliveredRetention));
        }

        if (DeadLetterRetention <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(DeadLetterRetention));
        }

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(RetentionBatchSize);
    }
}
