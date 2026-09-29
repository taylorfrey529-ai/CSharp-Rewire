using Melanchall.DryWetMidi.Common;
using Melanchall.DryWetMidi.Core;
using Xunit;

namespace Rewire.CubaseMidiAdapter.Tests;

public sealed class CubaseMidiEventTranslatorTests
{
    [Fact]
    public void NoteOnTranslatesToControlContract()
    {
        var midiEvent = new NoteOnEvent((SevenBitNumber)60, (SevenBitNumber)100)
        {
            Channel = (FourBitNumber)2
        };

        var request = CubaseMidiEventTranslator.Translate(
            midiEvent,
            "cubase-local",
            1234);

        Assert.NotNull(request);
        Assert.Equal("cubase.rewire.control.v1", request.Schema);
        Assert.Equal("midi.note_on", request.EventName);
        Assert.Equal((byte)2, request.Channel);
        Assert.Equal((byte)60, request.Data1);
        Assert.Equal((byte)100, request.Data2);
        Assert.Equal((ulong)1234, request.TimestampMs);
    }

    [Fact]
    public void ZeroVelocityNoteOnNormalizesToNoteOff()
    {
        var midiEvent = new NoteOnEvent((SevenBitNumber)61, SevenBitNumber.MinValue)
        {
            Channel = (FourBitNumber)3
        };

        var request = CubaseMidiEventTranslator.Translate(
            midiEvent,
            "cubase-local",
            1234);

        Assert.NotNull(request);
        Assert.Equal("midi.note_off", request.EventName);
        Assert.Equal((byte)61, request.Data1);
        Assert.Equal((byte)0, request.Data2);
    }

    [Fact]
    public void NoteOffTranslatesReleaseVelocity()
    {
        var midiEvent = new NoteOffEvent((SevenBitNumber)62, (SevenBitNumber)45)
        {
            Channel = (FourBitNumber)4
        };

        var request = CubaseMidiEventTranslator.Translate(
            midiEvent,
            "cubase-local",
            1234);

        Assert.NotNull(request);
        Assert.Equal("midi.note_off", request.EventName);
        Assert.Equal((byte)4, request.Channel);
        Assert.Equal((byte)62, request.Data1);
        Assert.Equal((byte)45, request.Data2);
    }

    [Fact]
    public void ControlChangeTranslatesControllerAndValue()
    {
        var midiEvent = new ControlChangeEvent((SevenBitNumber)1, (SevenBitNumber)127)
        {
            Channel = (FourBitNumber)5
        };

        var request = CubaseMidiEventTranslator.Translate(
            midiEvent,
            "cubase-local",
            1234);

        Assert.NotNull(request);
        Assert.Equal("midi.cc", request.EventName);
        Assert.Equal((byte)5, request.Channel);
        Assert.Equal((byte)1, request.Data1);
        Assert.Equal((byte)127, request.Data2);
    }

    [Fact]
    public void UnsupportedMidiEventIsIgnored()
    {
        var request = CubaseMidiEventTranslator.Translate(
            new TimingClockEvent(),
            "cubase-local",
            1234);

        Assert.Null(request);
    }
}
