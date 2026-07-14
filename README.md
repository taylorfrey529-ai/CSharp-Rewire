# C# Rewire

C# Rewire is the clean-room .NET successor to the embedded C++ REWIRE prototype. It is designed as a standalone service that receives versioned TrinityCore lifecycle events, persists them through a durable outbox, and delivers normalized state to Firestore without blocking the game-server thread.

The repository is being bootstrapped with a linear-history workflow. Feature work is expected to use short-lived branches and squash merges into `main`.
