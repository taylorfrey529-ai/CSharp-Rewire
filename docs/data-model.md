# REWIRE Data Model

## Decision

REWIRE V2 currently acts as a latest-state replicator. Accepted lifecycle events are persisted through the SQLite transactional outbox and delivered at-least-once to one Firestore document per player GUID. Repeated delivery overwrites the same document, so duplicate delivery is safe for the supported state contract.

The append-only event-stream model is not implemented. Introducing it requires a separate schema, collection, retention policy, and migration plan rather than changing the semantics of the existing state contract.

## Supported contract

Schema: `trinitycore.rewire.state.v1`

Supported event names:

- `player.login`
- `player.logout`
- `player.saved`

Identity and routing:

- `EventId = {nodeId}:{playerGuid}:{eventName}:{timestampMs}`
- `ShardId = playerGuid % shardCount`
- Firestore document ID is the decimal player GUID

## Privacy classification

The contract contains a pseudonymous numeric player identifier. It must not contain player names, email addresses, credentials, access tokens, or service-account material. Operational logs may include event IDs and status codes but must not log API keys or credential content.

## Compatibility rules

A schema version defines both the accepted event-name set and its delivery semantics. Adding a field that changes meaning, changing identity rules, or moving from latest-state overwrite to append-only storage requires a new schema version. Existing versions remain immutable after release.

Unsupported schemas and event names are rejected before durable enqueue. This prevents unknown payload semantics from entering the outbox and reaching Firestore.

## Retention and migration

Delivered and dead-letter outbox records follow the configured local retention windows. Firestore latest-state documents are retained until explicitly removed by an external lifecycle or administrative process; no automatic Firestore deletion policy is defined yet.

Future schema migrations must document source and target versions, backfill behavior, rollback behavior, index requirements, and privacy impact before implementation.
