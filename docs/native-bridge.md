# Native C++ Bridge Contract

## Scope

The native bridge is intentionally thin. TrinityCore owns event detection and schedules non-blocking delivery work; the standalone C# service owns validation, durable enqueue, retry policy, dead-letter handling, Firestore delivery, retention, and operational reporting.

The bridge must not embed Firestore SDK logic or duplicate outbox behavior inside the game server.

## HTTP boundary

Endpoint: `POST /v1/events`

Required header: `X-Rewire-Api-Key`

Content type: `application/json`

Request body:

```json
{
  "schema": "trinitycore.rewire.state.v1",
  "nodeId": "realm-1",
  "eventName": "player.saved",
  "playerGuid": 42,
  "timestampMs": 1000,
  "shardCount": 8
}
```

Accepted event names are:

- `player.login`
- `player.logout`
- `player.saved`

The C# service calculates:

- `EventId = {nodeId}:{playerGuid}:{eventName}:{timestampMs}`
- `ShardId = playerGuid % shardCount`

Successful intake returns HTTP `202 Accepted` after the event is durably enqueued. A `202` response does not mean the Firestore write has completed.

## Native helper

`native/include/rewire/bridge.hpp` provides a dependency-free C++20 request builder. It validates the immutable v1 contract, escapes JSON string fields, and returns the path, authentication header name, content type, and serialized body required by an HTTP client chosen by the TrinityCore integration.

The helper deliberately does not perform network I/O. This keeps transport ownership explicit and allows TrinityCore to use its existing asynchronous networking and lifecycle facilities.

## Threading and failure behavior

Lifecycle hooks must not block the world thread on HTTP or Firestore work. The caller should queue the request to an existing asynchronous executor and enforce a bounded local submission queue.

Recommended handling:

- Treat HTTP `202` as accepted.
- Treat HTTP `400` as a permanent contract error and log only sanitized metadata.
- Treat HTTP `401` as a configuration or credential error.
- Retry connection failures, timeouts, and HTTP `5xx` responses with bounded backoff outside the world thread.
- Never log the API key, credentials, player names, or request bodies containing future sensitive fields.

The bridge does not claim exactly-once delivery. The service contract is at-least-once, and deterministic event identity makes duplicate intake safe for the current latest-state model.

## Versioning

`trinitycore.rewire.state.v1` is immutable. Any semantic change to fields, supported event names, identity rules, or delivery model requires a new schema version and a coordinated bridge/service rollout.
