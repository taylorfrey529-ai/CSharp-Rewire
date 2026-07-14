namespace Rewire.Application;

public sealed record DeliveryResult(
    bool Succeeded,
    bool IsPermanentFailure,
    string? FailureReason)
{
    public static DeliveryResult Success() => new(true, false, null);

    public static DeliveryResult Retry(string failureReason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(failureReason);
        return new DeliveryResult(false, false, failureReason);
    }

    public static DeliveryResult PermanentFailure(string failureReason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(failureReason);
        return new DeliveryResult(false, true, failureReason);
    }
}
