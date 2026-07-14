namespace Rewire.Application;

public sealed record EventIngressResult(
    string EventId,
    uint ShardId);
