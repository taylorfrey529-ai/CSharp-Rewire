using Rewire.Domain;
using Xunit;

namespace Rewire.Domain.Tests;

public sealed class CubaseControlEventTests
{
    [Fact]
    public void CreateBuildsDeterministicIdentity()
    {
        var controlEvent = CubaseControlEvent.Create(
            "cubase.rewire.control.v1",
            "cubase-local",
            "midi.note_on",
            0,
            60,
            100,
            1234);

        Assert.Equal(
            "cubase-local:midi.note_on:0:60:100:1234",
            controlEvent.EventId);
        Assert.Equal((byte)60, controlEvent.Data1);
        Assert.Equal((byte)100, controlEvent.Data2);
    }

    [Theory]
    [InlineData(16, 60, 100)]
    [InlineData(0, 128, 100)]
    [InlineData(0, 60, 128)]
    public void CreateRejectsOutOfRangeMidiData(int channel, int data1, int data2)
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => CubaseControlEvent.Create(
                "cubase.rewire.control.v1",
                "cubase-local",
                "midi.note_on",
                (byte)channel,
                (byte)data1,
                (byte)data2,
                1234));
    }
}
