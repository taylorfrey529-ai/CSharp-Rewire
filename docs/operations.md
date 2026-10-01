# Operational Observability and Controls

## Health endpoints

- `GET /health/live` confirms that the process is running.
- `GET /health/ready` verifies that the service can query the durable outbox.

These endpoints intentionally expose only coarse health state and do not require the REWIRE API key.

## Authenticated outbox status

`GET /v1/operations/outbox` returns a sanitized snapshot of the SQLite outbox. Supply the same `X-Rewire-Api-Key` header used by the event-ingress endpoint.

Example:

```bash
curl \
  -H "X-Rewire-Api-Key: ${REWIRE_API_KEY}" \
  http://localhost:8080/v1/operations/outbox
```

Example response:

```json
{
  "observedAt": "2026-07-14T23:45:00+00:00",
  "ingressPaused": false,
  "pendingCount": 3,
  "leasedCount": 1,
  "deliveredCount": 120,
  "deadLetterCount": 0,
  "oldestOutstandingAt": "2026-07-14T23:40:00+00:00",
  "oldestOutstandingAgeSeconds": 300
}
```

The response contains queue counts, backlog age, and ingress state only. It does not expose event payloads, player names, API keys, credentials, lease owners, or failure reasons.

## Ingress pause and resume

Use the authenticated controls below to stop or restart acceptance of new lifecycle events:

```bash
curl -X POST \
  -H "X-Rewire-Api-Key: ${REWIRE_API_KEY}" \
  http://localhost:8080/v1/operations/ingress/pause

curl -X POST \
  -H "X-Rewire-Api-Key: ${REWIRE_API_KEY}" \
  http://localhost:8080/v1/operations/ingress/resume
```

While ingress is paused, authenticated `POST /v1/events` requests return HTTP 503 and are not written to the outbox. Existing pending and leased records continue through the normal delivery path. Both control operations are idempotent and process-local; a service restart returns ingress to the default resumed state. Resume returns HTTP 409 while a delivery drain is active so intake cannot reopen before the drain finishes.

## Delivery drain

Use the authenticated drain endpoint to pause new ingress and wait for pending and leased delivery work to reach zero:

```bash
curl -X POST \
  -H "X-Rewire-Api-Key: ${REWIRE_API_KEY}" \
  "http://localhost:8080/v1/operations/outbox/drain?timeoutSeconds=30"
```

`timeoutSeconds` defaults to 30 and must be between 1 and 300. The operation atomically blocks new ingress admissions, waits for requests admitted before the pause to finish writing, and only then polls the sanitized outbox status. Concurrent drain requests are serialized. The endpoint returns HTTP 200 when both pending and leased counts reach zero. If work remains when the timeout expires, it returns HTTP 202 with the latest counts so the operator can continue observing or retry the drain.

A successful, timed-out, cancelled, or failed drain leaves ingress paused. Resume intake explicitly with `POST /v1/operations/ingress/resume` after confirming maintenance state. Resume returns HTTP 409 while a drain is still active. Dead-letter records do not block drain completion because they are already isolated from normal delivery. Drain never force-transitions pending or leased records; a persistent leased count requires separate operator investigation and recovery.

Drain coordination is process-local. In a multi-instance deployment, each ingress-serving instance must be drained or removed from routing through the deployment orchestrator before maintenance begins.

## Dead-letter replay

Use the authenticated replay endpoint to move a bounded batch of dead-letter records back to pending delivery:

```bash
curl -X POST \
  -H "X-Rewire-Api-Key: ${REWIRE_API_KEY}" \
  "http://localhost:8080/v1/operations/outbox/dead-letters/replay?maxCount=100"
```

`maxCount` defaults to 100 and must be between 1 and 1000. Replayed records are selected deterministically from the oldest dead-letter updates first. Their lease metadata, failure reason, and delivery timestamp are cleared, their attempt counter is reset, and they become immediately available to the normal at-least-once delivery worker.

The response reports only the number of records replayed and the availability timestamp. It does not expose event payloads, player identifiers, failure reasons, or credentials. Repeating the operation is safe for records that remain in the dead-letter state; already replayed records are not selected again unless normal delivery returns them to dead-letter later.

## Sanitized record query

`GET /v1/operations/outbox/records` returns up to 50 recent outbox records as operational metadata. `maxCount` may be set from 1 through 100. The optional `state` filter accepts `pending`, `leased`, `delivered`, or `dead-letter`.

```bash
curl \
  -H "X-Rewire-Api-Key: ${REWIRE_API_KEY}" \
  "http://localhost:8080/v1/operations/outbox/records?state=dead-letter&maxCount=50"
```

Each result contains a SHA-256-derived record identifier, state, attempt count, availability and lease timing, delivery timing when applicable, and creation and update timestamps. The endpoint never returns the source event ID, payload, player GUID, player name, lease owner, failure reason, API key, or credentials. The derived record identifier is intended only for correlating repeated operator queries; it cannot be submitted to mutate a record.

## Interpretation

- `ingressPaused` shows whether new event intake is currently blocked.
- `pendingCount` is work available for delivery or retry.
- `leasedCount` is work currently owned by a delivery worker.
- `deliveredCount` is retained delivery history and is bounded by retention settings.
- `deadLetterCount` is permanently failed work awaiting operator action or retention cleanup.
- `oldestOutstandingAgeSeconds` is the age of the oldest pending or leased record. A steadily increasing value indicates that the worker is not keeping pace or delivery is blocked.

Ingress pause and resume affect event intake only. Drain combines ingress pause with bounded waiting for pending and leased records to clear. Dead-letter replay affects only records already isolated from normal delivery. The record query is read-only and sanitized.
