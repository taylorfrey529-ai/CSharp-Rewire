# Cubase MIDI Control Bridge

## Scope

The Cubase boundary is separate from the immutable TrinityCore player-state contract. Cubase-facing MIDI messages use the schema `cubase.rewire.control.v1` and are durably accepted into their own SQLite outbox.

This stage includes a Windows/Wine MIDI-device adapter that forwards supported MIDI messages into the standalone C# service. It still does not claim that the World of Warcraft client is being controlled yet. A later command-routing worker will translate selected Cubase control events into explicit game actions.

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

MIDI channel is zero-based and must be 0 through 15. `data1` and `data2` are the two seven-bit MIDI data bytes and must each be 0 through 127. A Note On event with velocity zero is normalized to `midi.note_off`.

Successful intake returns HTTP `202 Accepted` after the event is written to the local SQLite outbox. Repeated intake with the same deterministic event identity is idempotent.

## MIDI-device adapter

`src/Rewire.CubaseMidiAdapter` is the Cubase-facing process. It uses the operating system's MIDI device API to open an existing input port, translates Note On, Note Off, and Control Change messages, and forwards them to the HTTP boundary.

The built-in device layer is intended to run as a Windows build, including under Wine. It does not create a virtual MIDI port. Configure Cubase/Wine and the host MIDI stack so the same port is visible as a Cubase output and as an adapter input.

Required environment variables:

- `REWIRE_CUBASE_MIDI_DEVICE`: exact MIDI input-device name.
- `REWIRE_API_KEY`: the same API key configured on the C# Rewire service.

Optional environment variables:

- `REWIRE_SERVICE_BASE_URI`: defaults to `http://127.0.0.1:8080/`.
- `REWIRE_NODE_ID`: defaults to `cubase-local`.

List visible input devices:

```text
dotnet Rewire.CubaseMidiAdapter.dll --list-devices
```

The MIDI callback only translates and attempts to enqueue into a bounded in-memory channel. HTTP delivery runs on a separate asynchronous consumer. The adapter applies bounded retries to transient HTTP failures and never logs the API key.

## WoW action routing

Pending Cubase control records are routed through an allow-listed gameplay profile on MIDI channel 1 (zero-based channel 0 in the HTTP contract):

- C4 / note 60 Note On -> `wow.jump`
- C#4 / note 61 Note On -> `wow.move.forward.press`
- C#4 / note 61 Note Off -> `wow.move.forward.release`
- D4 / note 62 Note On/Off -> `wow.turn.left.press` / `wow.turn.left.release`
- D#4 / note 63 Note On/Off -> `wow.turn.right.press` / `wow.turn.right.release`
- E4 / note 64 Note On -> `wow.action.slot1`

Unmapped notes, Control Change messages, other MIDI channels, and jump/action-slot Note Off messages are consumed without producing a game action. A Note On with velocity zero is treated as Note Off.

Mapped actions use the immutable schema `wow.rewire.action.v1` and are written idempotently to a dedicated durable `wow_game_action_outbox`. The routing worker never accepts an arbitrary command string from MIDI input.

The final actuator that consumes these named actions is intentionally separate. This repository stage does not claim a live World of Warcraft client action until an actuator is connected to a current runtime and visually validated.

The mapping layer remains independent from `trinitycore.rewire.state.v1`; TrinityCore lifecycle replication is unchanged.
