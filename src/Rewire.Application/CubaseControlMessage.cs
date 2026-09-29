using Rewire.Domain;

namespace Rewire.Application;

public sealed record CubaseControlMessage(
    string EventId,
    CubaseControlEvent Payload,
    int AttemptCount,
    DateTimeOffset AvailableAt,
    DateTimeOffset LeaseExpiresAt);
