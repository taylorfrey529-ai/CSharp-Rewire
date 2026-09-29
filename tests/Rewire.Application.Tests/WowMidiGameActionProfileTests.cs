using Rewire.Application;
using Rewire.Domain;
using Xunit;

namespace Rewire.Application.Tests;

public sealed class WowMidiGameActionProfileTests
{
    private readonly WowMidiGameActionProfile _profile = new();

    [Theory]
    [InlineData("midi.note_on", 60, 100, WowGameAction.Jump)]
    [InlineData("midi.note_on", 61, 100, WowGameAction.MoveForwardPress)]
    [InlineData("midi.note_off", 61, 0, WowGameAction.MoveForwardRelease)]
    [InlineData("midi.note_on", 62, 100, WowGameAction.TurnLeftPress)]
    [InlineData("midi.note_off", 62, 0, WowGameAction.TurnLeftRelease)]
    [InlineData("midi.note_on", 63, 100, WowGameAction.TurnRightPress)]
    [InlineData("midi.note_off", 63, 0, WowGameAction.TurnRightRelease)]
    [InlineData("midi.note_on", 64, 100, WowGameAction.ActionSlot1)]
    public void GameplayChannelMapsAllowListedNotes(
        string eventName,
        byte note,
        byte value,
        string expectedAction)
    {
        var controlEvent = CreateEvent(eventName, 0, note, value);

        var action = _profile.Map(controlEvent);

        Assert.NotNull(action);
        Assert.Equal(expectedAction, action.ActionName);
        Assert.Equal(controlEvent.EventId, action.SourceEventId);
    }

    [Fact]
    public void ZeroVelocityNoteOnMapsAsNoteOff()
    {
        var controlEvent = CreateEvent("midi.note_on", 0, 61, 0);

        var action = _profile.Map(controlEvent);

        Assert.NotNull(action);
        Assert.Equal(WowGameAction.MoveForwardRelease, action.ActionName);
    }

    [Theory]
    [InlineData("midi.cc", 0, 1, 127)]
    [InlineData("midi.note_on", 1, 60, 100)]
    [InlineData("midi.note_on", 0, 65, 100)]
    [InlineData("midi.note_off", 0, 60, 0)]
    public void UnmappedMessagesAreIgnored(
        string eventName,
        byte channel,
        byte data1,
        byte data2)
    {
        var controlEvent = CreateEvent(eventName, channel, data1, data2);

        Assert.Null(_profile.Map(controlEvent));
    }

    private static CubaseControlEvent CreateEvent(
        string eventName,
        byte channel,
        byte data1,
        byte data2) =>
        CubaseControlEvent.Create(
            CubaseControlContractCatalog.ControlSchemaV1,
            "cubase-local",
            eventName,
            channel,
            data1,
            data2,
            1234);
}
