using Rewire.Domain;
using Xunit;

namespace Rewire.Domain.Tests;

public sealed class RewireEventTests
{
    [Fact]
    public void Create_builds_deterministic_identity_and_shard()
    {
        var rewireEvent = RewireEvent.Create(
            "trinitycore.rewire.state.v1",
            "node-a",
            "player.save",
            42,
            1_720_000_000_000,
            8);

        Assert.Equal("node-a:42:player.save:1720000000000", rewireEvent.EventId);
        Assert.Equal((uint)2, rewireEvent.ShardId);
    }

    [Fact]
    public void Create_rejects_zero_shards()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            RewireEvent.Create("schema", "node-a", "player.save", 42, 1, 0));
    }
}
