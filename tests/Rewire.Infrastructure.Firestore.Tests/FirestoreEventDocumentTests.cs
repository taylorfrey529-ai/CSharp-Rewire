using Rewire.Domain;
using Rewire.Infrastructure.Firestore;
using Xunit;

namespace Rewire.Infrastructure.Firestore.Tests;

public sealed class FirestoreEventDocumentTests
{
    [Fact]
    public void FromMapsDeterministicStateDocument()
    {
        var rewireEvent = RewireEvent.Create(
            "rewire.event.v1",
            "node-a",
            "player.saved",
            42,
            1_721_000_000_000,
            16);

        var document = FirestoreEventDocument.From(rewireEvent);

        Assert.Equal(rewireEvent.Schema, document.Schema);
        Assert.Equal(rewireEvent.EventId, document.EventId);
        Assert.Equal(rewireEvent.NodeId, document.NodeId);
        Assert.Equal(rewireEvent.EventName, document.EventName);
        Assert.Equal("42", document.PlayerGuid);
        Assert.Equal((long)rewireEvent.TimestampMs, document.TimestampMs);
        Assert.Equal((long)rewireEvent.ShardCount, document.ShardCount);
        Assert.Equal((long)rewireEvent.ShardId, document.ShardId);
        Assert.Equal(
            DateTimeOffset.FromUnixTimeMilliseconds((long)rewireEvent.TimestampMs),
            document.UpdatedAt.ToDateTimeOffset());
    }

    [Fact]
    public void OptionsRejectNestedCollectionPaths()
    {
        var options = new FirestoreOptions
        {
            ProjectId = "project-a",
            CollectionName = "rewire/state"
        };

        Assert.Throws<ArgumentException>(options.Validate);
    }
}
