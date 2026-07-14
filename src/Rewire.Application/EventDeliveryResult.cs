namespace Rewire.Application;

public sealed record EventDeliveryResult(
    bool IsSuccess,
    bool IsTransientFailure,
    string? FailureReason)
{
    public static EventDeliveryResult Delivered() => new(true, false, null);

    public static EventDeliveryResult Retry(string failureReason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(failureReason);
        return new EventDeliveryResult(false, true, failureReason);
    }

    public static EventDeliveryResult DeadLetter(string failureReason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(failureReason);
        return new EventDeliveryResult(false, false, failureReason);
    }
}
