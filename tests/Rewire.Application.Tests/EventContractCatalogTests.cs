using Rewire.Application;
using Xunit;

namespace Rewire.Application.Tests;

public sealed class EventContractCatalogTests
{
    [Fact]
    public void ResolveReturnsStateV1Contract()
    {
        var contract = EventContractCatalog.Resolve(EventContractCatalog.StateSchemaV1);

        Assert.Equal("latest-state", contract.DeliveryModel);
        Assert.Equal("pseudonymous-player-identifier", contract.PrivacyClassification);
        Assert.Contains("player.login", contract.EventNames);
        Assert.Contains("player.logout", contract.EventNames);
        Assert.Contains("player.saved", contract.EventNames);
    }

    [Fact]
    public void ResolveRejectsUnknownSchema()
    {
        var exception = Assert.Throws<ArgumentException>(
            () => EventContractCatalog.Resolve("trinitycore.rewire.state.v2"));

        Assert.Equal("schema", exception.ParamName);
    }

    [Fact]
    public void ValidateRejectsUnsupportedEventName()
    {
        var exception = Assert.Throws<ArgumentException>(
            () => EventContractCatalog.Validate(
                EventContractCatalog.StateSchemaV1,
                "player.deleted"));

        Assert.Equal("eventName", exception.ParamName);
    }
}
