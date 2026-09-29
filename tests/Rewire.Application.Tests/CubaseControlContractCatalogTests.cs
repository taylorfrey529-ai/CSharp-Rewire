using Rewire.Application;
using Xunit;

namespace Rewire.Application.Tests;

public sealed class CubaseControlContractCatalogTests
{
    [Theory]
    [InlineData("midi.note_on")]
    [InlineData("midi.note_off")]
    [InlineData("midi.cc")]
    public void V1AcceptsSupportedMidiEvents(string eventName)
    {
        CubaseControlContractCatalog.Validate(
            CubaseControlContractCatalog.ControlSchemaV1,
            eventName);
    }

    [Fact]
    public void V1RejectsUnknownEvent()
    {
        Assert.Throws<ArgumentException>(
            () => CubaseControlContractCatalog.Validate(
                CubaseControlContractCatalog.ControlSchemaV1,
                "midi.pitch_bend"));
    }
}
