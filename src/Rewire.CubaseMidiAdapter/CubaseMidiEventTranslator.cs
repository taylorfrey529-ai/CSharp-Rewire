using Melanchall.DryWetMidi.Core;
using Rewire.Application;

namespace Rewire.CubaseMidiAdapter;

public static class CubaseMidiEventTranslator
{
    public static CubaseControlIngressRequest? Translate(
        MidiEvent midiEvent,
        string nodeId,
        ulong timestampMs)
    {
        ArgumentNullException.ThrowIfNull(midiEvent);
        ArgumentException.ThrowIfNullOrWhiteSpace(nodeId);

        if (timestampMs == 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(timestampMs),
                "TimestampMs must be greater than zero.");
        }

        return midiEvent switch
        {
            NoteOnEvent noteOn when (byte)noteOn.Velocity == 0 =>
                CreateRequest(
                    nodeId,
                    "midi.note_off",
                    noteOn.Channel,
                    noteOn.NoteNumber,
                    noteOn.Velocity,
                    timestampMs),
            NoteOnEvent noteOn =>
                CreateRequest(
                    nodeId,
                    "midi.note_on",
                    noteOn.Channel,
                    noteOn.NoteNumber,
                    noteOn.Velocity,
                    timestampMs),
            NoteOffEvent noteOff =>
                CreateRequest(
                    nodeId,
                    "midi.note_off",
                    noteOff.Channel,
                    noteOff.NoteNumber,
                    noteOff.Velocity,
                    timestampMs),
            ControlChangeEvent controlChange =>
                CreateRequest(
                    nodeId,
                    "midi.cc",
                    controlChange.Channel,
                    controlChange.ControlNumber,
                    controlChange.ControlValue,
                    timestampMs),
            _ => null
        };
    }

    private static CubaseControlIngressRequest CreateRequest(
        string nodeId,
        string eventName,
        byte channel,
        byte data1,
        byte data2,
        ulong timestampMs) =>
        new(
            CubaseControlContractCatalog.ControlSchemaV1,
            nodeId,
            eventName,
            channel,
            data1,
            data2,
            timestampMs);
}
