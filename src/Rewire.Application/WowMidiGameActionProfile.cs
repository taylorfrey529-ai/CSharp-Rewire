using Rewire.Domain;

namespace Rewire.Application;

public static class WowMidiGameActionProfile
{
    private const byte GameplayChannel = 0;
    private const byte JumpNote = 60;
    private const byte MoveForwardNote = 61;
    private const byte TurnLeftNote = 62;
    private const byte TurnRightNote = 63;
    private const byte ActionSlot1Note = 64;

    public static WowGameAction? Map(CubaseControlEvent controlEvent)
    {
        ArgumentNullException.ThrowIfNull(controlEvent);

        if (controlEvent.Channel != GameplayChannel)
        {
            return null;
        }

        var eventName = controlEvent.EventName == "midi.note_on" && controlEvent.Data2 == 0
            ? "midi.note_off"
            : controlEvent.EventName;

        var actionName = (eventName, controlEvent.Data1) switch
        {
            ("midi.note_on", JumpNote) => WowGameAction.Jump,
            ("midi.note_on", MoveForwardNote) => WowGameAction.MoveForwardPress,
            ("midi.note_off", MoveForwardNote) => WowGameAction.MoveForwardRelease,
            ("midi.note_on", TurnLeftNote) => WowGameAction.TurnLeftPress,
            ("midi.note_off", TurnLeftNote) => WowGameAction.TurnLeftRelease,
            ("midi.note_on", TurnRightNote) => WowGameAction.TurnRightPress,
            ("midi.note_off", TurnRightNote) => WowGameAction.TurnRightRelease,
            ("midi.note_on", ActionSlot1Note) => WowGameAction.ActionSlot1,
            _ => null
        };

        return actionName is null
            ? null
            : WowGameAction.Create(
                controlEvent.EventId,
                actionName,
                controlEvent.TimestampMs);
    }
}
