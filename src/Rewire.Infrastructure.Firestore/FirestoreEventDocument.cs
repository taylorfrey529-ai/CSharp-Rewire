using Google.Cloud.Firestore;
using Rewire.Domain;

namespace Rewire.Infrastructure.Firestore;

[FirestoreData]
public sealed class FirestoreEventDocument
{
    [FirestoreProperty("schema")]
    public string Schema { get; init; } = string.Empty;

    [FirestoreProperty("eventId")]
    public string EventId { get; init; } = string.Empty;

    [FirestoreProperty("nodeId")]
    public string NodeId { get; init; } = string.Empty;

    [FirestoreProperty("eventName")]
    public string EventName { get; init; } = string.Empty;

    [FirestoreProperty("playerGuid")]
    public string PlayerGuid { get; init; } = string.Empty;

    [FirestoreProperty("timestampMs")]
    public long TimestampMs { get; init; }

    [FirestoreProperty("shardCount")]
    public long ShardCount { get; init; }

    [FirestoreProperty("shardId")]
    public long ShardId { get; init; }

    [FirestoreProperty("updatedAt")]
    public Timestamp UpdatedAt { get; init; }

    public static FirestoreEventDocument From(RewireEvent rewireEvent)
    {
        ArgumentNullException.ThrowIfNull(rewireEvent);

        return new FirestoreEventDocument
        {
            Schema = rewireEvent.Schema,
            EventId = rewireEvent.EventId,
            NodeId = rewireEvent.NodeId,
            EventName = rewireEvent.EventName,
            PlayerGuid = rewireEvent.PlayerGuid.ToString(System.Globalization.CultureInfo.InvariantCulture),
            TimestampMs = checked((long)rewireEvent.TimestampMs),
            ShardCount = rewireEvent.ShardCount,
            ShardId = rewireEvent.ShardId,
            UpdatedAt = Timestamp.FromDateTimeOffset(
                DateTimeOffset.FromUnixTimeMilliseconds(checked((long)rewireEvent.TimestampMs)))
        };
    }
}
