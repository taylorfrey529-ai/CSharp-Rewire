namespace Rewire.Application;

public sealed record EventIngressRequest(
    string? Schema,
    string? NodeId,
    string? EventName,
    ulong PlayerGuid,
    ulong TimestampMs,
    uint ShardCount);
