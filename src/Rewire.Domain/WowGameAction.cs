namespace Rewire.Domain;

public sealed record WowGameAction(
    string Schema,
    string ActionId,
    string SourceEventId,
    string ActionName,
    ulong TimestampMs)
{
    public const string SchemaV1 = "wow.rewire.action.v1";

    public const string Jump = "wow.jump";
    public const string MoveForwardPress = "wow.move.forward.press";
    public const string MoveForwardRelease = "wow.move.forward.release";
    public const string TurnLeftPress = "wow.turn.left.press";
    public const string TurnLeftRelease = "wow.turn.left.release";
    public const string TurnRightPress = "wow.turn.right.press";
    public const string TurnRightRelease = "wow.turn.right.release";
    public const string ActionSlot1 = "wow.action.slot1";

    public static WowGameAction Create(
        string sourceEventId,
        string actionName,
        ulong timestampMs)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceEventId);
        ArgumentException.ThrowIfNullOrWhiteSpace(actionName);

        if (!IsSupportedAction(actionName))
        {
            throw new ArgumentException(
                "Game action '" + actionName + "' is not supported by " + SchemaV1 + ".",
                nameof(actionName));
        }

        if (timestampMs == 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(timestampMs),
                "TimestampMs must be greater than zero.");
        }

        return new WowGameAction(
            SchemaV1,
            sourceEventId + ":" + actionName,
            sourceEventId,
            actionName,
            timestampMs);
    }

    public static bool IsSupportedAction(string actionName) =>
        actionName is
            Jump or
            MoveForwardPress or
            MoveForwardRelease or
            TurnLeftPress or
            TurnLeftRelease or
            TurnRightPress or
            TurnRightRelease or
            ActionSlot1;
}
