namespace Rewire.Domain;

public sealed record CubaseControlEvent(
    string Schema,
    string EventId,
    string NodeId,
    string EventName,
    byte Channel,
    byte Data1,
    byte Data2,
    ulong TimestampMs)
{
    public static CubaseControlEvent Create(
        string schema,
        string nodeId,
        string eventName,
        byte channel,
        byte data1,
        byte data2,
        ulong timestampMs)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(schema);
        ArgumentException.ThrowIfNullOrWhiteSpace(nodeId);
        ArgumentException.ThrowIfNullOrWhiteSpace(eventName);

        if (channel > 15)
        {
            throw new ArgumentOutOfRangeException(nameof(channel), "MIDI channel must be between 0 and 15.");
        }

        if (data1 > 127)
        {
            throw new ArgumentOutOfRangeException(nameof(data1), "MIDI data1 must be between 0 and 127.");
        }

        if (data2 > 127)
        {
            throw new ArgumentOutOfRangeException(nameof(data2), "MIDI data2 must be between 0 and 127.");
        }

        if (timestampMs == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(timestampMs), "TimestampMs must be greater than zero.");
        }

        var eventId =
            nodeId + ":" +
            eventName + ":" +
            channel.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" +
            data1.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" +
            data2.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" +
            timestampMs.ToString(System.Globalization.CultureInfo.InvariantCulture);

        return new CubaseControlEvent(
            schema,
            eventId,
            nodeId,
            eventName,
            channel,
            data1,
            data2,
            timestampMs);
    }
}
