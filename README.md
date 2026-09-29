# C# Rewire

C# Rewire is the clean-room .NET successor to the embedded C++ REWIRE prototype. It is designed as a standalone service that receives versioned TrinityCore lifecycle events, persists them through a durable outbox, and delivers normalized state to Firestore without blocking the game-server thread.

The repository also contains a separate versioned Cubase MIDI control ingress and a Windows/Wine MIDI-device adapter. Cubase control messages are not mixed into the immutable TrinityCore player-state schema.

The repository uses a linear-history workflow. Feature work is developed on short-lived branches and squash-merged into `main`.

## Build and test

```bash
dotnet restore CSharp-Rewire.slnx
dotnet build CSharp-Rewire.slnx --configuration Release --no-restore
dotnet test CSharp-Rewire.slnx --configuration Release --no-build --filter "Category!=FirestoreEmulator"
```

## Container image

```bash
docker build -t csharp-rewire:local .
```

The runtime image listens on port `8080`, runs as a non-root user, and expects durable SQLite storage at `/var/lib/rewire`.

See [`docs/deployment.md`](docs/deployment.md) for required configuration, Firestore credentials, persistent storage, health endpoints, upgrades, and rollback guidance. See [`docs/native-bridge.md`](docs/native-bridge.md) for the TrinityCore HTTP boundary. See [`docs/cubase-bridge.md`](docs/cubase-bridge.md) for the Cubase MIDI control ingress and adapter boundary.
