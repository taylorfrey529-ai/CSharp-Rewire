namespace Rewire.Worker;

public sealed class WorkerOptions
{
    public string SqliteConnectionString { get; init; } = "Data Source=rewire.db";

    public string LeaseOwner { get; init; } = $"{Environment.MachineName}-{Environment.ProcessId}";

    public TimeSpan PollInterval { get; init; } = TimeSpan.FromSeconds(1);

    public TimeSpan StatusInterval { get; init; } = TimeSpan.FromMinutes(1);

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
    }
}
