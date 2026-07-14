# Service Packaging and Deployment

## Container image

The repository root contains a multi-stage `Dockerfile` for the standalone REWIRE service. The build stage restores and publishes only the worker and its project references. The runtime stage uses the .NET 10 ASP.NET image, runs as the built-in non-root `app` user, listens on port `8080`, and stores SQLite state under `/var/lib/rewire`.

Build locally:

```bash
docker build -t csharp-rewire:local .
```

## Required configuration

ASP.NET Core maps environment variables containing double underscores to configuration sections. The service requires these values at startup:

| Environment variable | Purpose |
| --- | --- |
| `Firestore__ProjectId` | Google Cloud project containing the destination Firestore database. |
| `Ingress__ApiKey` | Shared secret required in the `X-Rewire-Api-Key` request header. |

Production deployments should inject secrets through the platform secret manager. Do not bake API keys or credential files into an image.

## Optional configuration

| Environment variable | Default |
| --- | --- |
| `Firestore__DatabaseId` | `(default)` |
| `Firestore__CollectionName` | `rewire-player-state` |
| `Delivery__BatchSize` | `100` |
| `Delivery__LeaseDuration` | `00:01:00` |
| `Delivery__BaseRetryDelay` | `00:00:05` |
| `Delivery__MaximumRetryDelay` | `00:05:00` |
| `Delivery__MaximumAttempts` | `10` |
| `Worker__SqliteConnectionString` | `Data Source=/var/lib/rewire/rewire.db` in the container |
| `Worker__LeaseOwner` | Machine name and process ID |
| `Worker__PollInterval` | `00:00:01` |
| `Worker__StatusInterval` | `00:01:00` |
| `Worker__RetentionInterval` | `01:00:00` |
| `Worker__DeliveredRetention` | `7.00:00:00` |
| `Worker__DeadLetterRetention` | `30.00:00:00` |
| `Worker__RetentionBatchSize` | `1000` |

Durations use the invariant .NET `TimeSpan` format.

## Firestore credentials

The service uses Google Application Default Credentials. Select one platform-appropriate method:

- workload identity or metadata-server credentials on the hosting platform;
- a secret-mounted service-account file referenced by `GOOGLE_APPLICATION_CREDENTIALS`;
- emulator settings for controlled local validation only.

Grant only the Firestore permissions required for the configured collection. Never log credential contents or mount them in a path served by the application.

## Persistent storage

Mount durable storage at `/var/lib/rewire`. The SQLite database, WAL, and shared-memory files must survive container replacement to preserve the documented at-least-once delivery behavior.

Example:

```bash
docker run --rm \
  -p 8080:8080 \
  -v rewire-data:/var/lib/rewire \
  -e Firestore__ProjectId=my-project \
  -e Ingress__ApiKey='replace-through-a-secret-manager' \
  csharp-rewire:local
```

## Health endpoints

- `GET /health/live` confirms that the process is running.
- `GET /health/ready` verifies that the SQLite outbox can be queried.

A ready response does not prove that Firestore is reachable. Production routing should use readiness for local service admission and separate delivery metrics or alerts for downstream health.

## Upgrade and rollback

Before replacing an instance:

1. preserve the `/var/lib/rewire` volume;
2. avoid running multiple instances against the same SQLite file;
3. deploy the new image with the same ingress and Firestore configuration;
4. verify readiness and queue health before removing the previous instance.

Rollback by restoring the previous image while keeping the same persistent volume. Schema changes to the SQLite outbox require an explicit migration and compatibility plan before release.
