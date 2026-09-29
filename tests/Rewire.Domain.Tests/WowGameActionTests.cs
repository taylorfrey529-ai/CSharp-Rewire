using Rewire.Domain;
using Xunit;

namespace Rewire.Domain.Tests;

public sealed class WowGameActionTests
{
    [Fact]
    public void CreateBuildsDeterministicActionIdentity()
    {
        var action = WowGameAction.Create(
            "cubase-local:midi.note_on:0:60:100:1234",
            WowGameAction.Jump,
            1234);

        Assert.Equal(WowGameAction.SchemaV1, action.Schema);
        Assert.Equal(
            "cubase-local:midi.note_on:0:60:100:1234:wow.jump",
            action.ActionId);
        Assert.Equal(WowGameAction.Jump, action.ActionName);
    }

    [Fact]
    public void CreateRejectsUnknownAction()
    {
        Assert.Throws<ArgumentException>(
            () => WowGameAction.Create(
                "source-event",
                "wow.console.arbitrary",
                1234));
    }
}
