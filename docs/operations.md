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

While ingress is paused, authenticated `POST /v1/events` requests return HTTP 503 and are not written to the outbox. Existing pending and leased records continue through the normal delivery path. Both control operations are idempotent and process-local; a service restart returns ingress to the default resumed state.

## Interpretation

- `ingressPaused` shows whether new event intake is currently blocked.
- `pendingCount` is work available for delivery or retry.
- `leasedCount` is work currently owned by a delivery worker.
- `deliveredCount` is retained delivery history and is bounded by retention settings.
- `deadLetterCount` is permanently failed work awaiting operator action or retention cleanup.
- `oldestOutstandingAgeSeconds` is the age of the oldest pending or leased record. A steadily increasing value indicates that the worker is not keeping pace or delivery is blocked.

The current controls affect event intake only. Delivery pause, drain, dead-letter replay, and record-level inspection remain separate milestones.
