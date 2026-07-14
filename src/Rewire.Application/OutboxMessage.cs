using Rewire.Domain;

namespace Rewire.Application;

public sealed record OutboxMessage(
    string EventId,
    RewireEvent Payload,
    int AttemptCount,
    DateTimeOffset AvailableAt,
    DateTimeOffset LeaseExpiresAt);
