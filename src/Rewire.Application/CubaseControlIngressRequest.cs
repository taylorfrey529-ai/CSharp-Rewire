namespace Rewire.Application;

public sealed record CubaseControlIngressRequest(
    string? Schema,
    string? NodeId,
    string? EventName,
    byte Channel,
    byte Data1,
    byte Data2,
    ulong TimestampMs);
