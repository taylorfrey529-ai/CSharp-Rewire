# Cubase MIDI Control Bridge

## Scope

The Cubase boundary is separate from the immutable TrinityCore player-state contract. Cubase-facing MIDI messages use the schema `cubase.rewire.control.v1` and are durably accepted into their own SQLite outbox.

This milestone intentionally stops at durable intake. It does not claim that Cubase can directly call TrinityCore or that the World of Warcraft client is being controlled yet. A later command-routing worker will translate selected Cubase control events into explicit TrinityCore commands.

## HTTP boundary

Endpoint: `POST /v1/cubase/events`

Required header: `X-Rewire-Api-Key`

Content type: `application/json`

Example MIDI note-on event:

```json
{
  "schema": "cubase.rewire.control.v1",
  "nodeId": "cubase-local",
  "eventName": "midi.note_on",
  "channel": 0,
  "data1": 60,
  "data2": 100,
  "timestampMs": 1234
}
```

Supported v1 event names:

- `midi.note_on`
- `midi.note_off`
- `midi.cc`

MIDI channel is zero-based and must be 0 through 15. `data1` and `data2` are the two seven-bit MIDI data bytes and must each be 0 through 127.

Successful intake returns HTTP `202 Accepted` after the event is written to the local SQLite outbox. Repeated intake with the same deterministic event identity is idempotent.

## Cubase adapter responsibility

Cubase does not natively issue this HTTP request. A local adapter should receive MIDI from a Cubase-visible virtual MIDI port and translate each supported message into the HTTP contract above.

The adapter must stay outside Cubase's real-time audio processing path. Database access, HTTP, retries, logging, and TrinityCore command delivery belong in the standalone C# service.

## Planned TrinityCore routing

The next layer will consume pending Cubase-control records and apply an explicit mapping profile. For example, a profile may map MIDI note 60 to a server-side test command such as jump or another harmless visible action.

The mapping layer must be versioned independently from `trinitycore.rewire.state.v1`. TrinityCore lifecycle replication remains unchanged.
