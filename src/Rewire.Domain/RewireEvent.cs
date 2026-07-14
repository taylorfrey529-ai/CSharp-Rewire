namespace Rewire.Domain;

public sealed record RewireEvent(
    string Schema,
    string EventId,
    string NodeId,
    string EventName,
    ulong PlayerGuid,
    ulong TimestampMs,
    uint ShardCount,
    uint ShardId)
{
    public static RewireEvent Create(
        string schema,
        string nodeId,
        string eventName,
        ulong playerGuid,
        ulong timestampMs,
        uint shardCount)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(schema);
        ArgumentException.ThrowIfNullOrWhiteSpace(nodeId);
        ArgumentException.ThrowIfNullOrWhiteSpace(eventName);

        if (shardCount == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(shardCount), "Shard count must be greater than zero.");
        }

        var shardId = (uint)(playerGuid % shardCount);
        var eventId = $"{nodeId}:{playerGuid}:{eventName}:{timestampMs}";

        return new RewireEvent(schema, eventId, nodeId, eventName, playerGuid, timestampMs, shardCount, shardId);
    }
}
