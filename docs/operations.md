# Operational Observability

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
  "pendingCount": 3,
  "leasedCount": 1,
  "deliveredCount": 120,
  "deadLetterCount": 0,
  "oldestOutstandingAt": "2026-07-14T23:40:00+00:00",
  "oldestOutstandingAgeSeconds": 300
}
```

The response contains queue counts and backlog age only. It does not expose event payloads, player names, API keys, credentials, lease owners, or failure reasons.

## Interpretation

- `pendingCount` is work available for delivery or retry.
- `leasedCount` is work currently owned by a delivery worker.
- `deliveredCount` is retained delivery history and is bounded by retention settings.
- `deadLetterCount` is permanently failed work awaiting operator action or retention cleanup.
- `oldestOutstandingAgeSeconds` is the age of the oldest pending or leased record. A steadily increasing value indicates that the worker is not keeping pace or delivery is blocked.

This endpoint is diagnostic only. It does not pause, resume, drain, replay, or mutate queue state. Those operator controls remain a separate milestone.