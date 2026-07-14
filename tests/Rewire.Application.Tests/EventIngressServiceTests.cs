using Rewire.Application;
using Rewire.Domain;
using Xunit;

namespace Rewire.Application.Tests;

public sealed class EventIngressServiceTests
{
    [Fact]
    public void ApiKeyAuthenticatorAcceptsOnlyConfiguredKey()
    {
        const string expected = "0123456789abcdef0123456789abcdef";
        var authenticator = new ApiKeyAuthenticator(expected);

        Assert.True(authenticator.IsAuthorized(expected));
        Assert.False(authenticator.IsAuthorized(null));
        Assert.False(authenticator.IsAuthorized(string.Empty));
        Assert.False(authenticator.IsAuthorized("fedcba9876543210fedcba9876543210"));
    }

    [Fact]
    public void ApiKeyAuthenticatorRejectsShortConfiguredKey()
    {
        var exception = Assert.Throws<ArgumentException>(
            () => new ApiKeyAuthenticator("too-short"));

        Assert.Equal("apiKey", exception.ParamName);
    }

    [Fact]
    public async Task IngestPersistsDeterministicEvent()
    {
        var outbox = new CapturingOutbox();
        var service = new EventIngressService(outbox);
        var request = new EventIngressRequest(
            "trinitycore.rewire.state.v1",
            "node-a",
            "player.saved",
            42,
            1_752_528_000_000,
            16);

        var result = await service.IngestAsync(request);

        var persisted = Assert.IsType<RewireEvent>(outbox.EnqueuedEvent);
        Assert.Equal("node-a:42:player.saved:1752528000000", result.EventId);
        Assert.Equal((uint)10, result.ShardId);
        Assert.Equal(result.EventId, persisted.EventId);
        Assert.Equal(result.ShardId, persisted.ShardId);
        Assert.Equal((ulong)42, persisted.PlayerGuid);
    }

    [Fact]
    public async Task IngestRejectsZeroPlayerGuid()
    {
        var service = new EventIngressService(new CapturingOutbox());
        var request = new EventIngressRequest(
            "trinitycore.rewire.state.v1",
            "node-a",
            "player.saved",
            0,
            1_752_528_000_000,
            16);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            async () => await service.IngestAsync(request));
    }

    private sealed class CapturingOutbox : IEventOutbox
    {
        public RewireEvent? EnqueuedEvent { get; private set; }

        public ValueTask EnqueueAsync(
            RewireEvent rewireEvent,
            CancellationToken cancellationToken = default)
        {
            EnqueuedEvent = rewireEvent;
            return ValueTask.CompletedTask;
        }

        public ValueTask<IReadOnlyList<OutboxMessage>> LeaseAsync(
            int maxCount,
            string leaseOwner,
            TimeSpan leaseDuration,
            DateTimeOffset now,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<OutboxMessage>>([]);

        public ValueTask MarkDeliveredAsync(
            string eventId,
            string leaseOwner,
            DateTimeOffset deliveredAt,
            CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        public ValueTask ScheduleRetryAsync(
            string eventId,
            string leaseOwner,
            DateTimeOffset nextAttemptAt,
            string failureReason,
            CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        public ValueTask MoveToDeadLetterAsync(
            string eventId,
            string leaseOwner,
            string failureReason,
            DateTimeOffset movedAt,
            CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        public ValueTask<OutboxStatusSnapshot> GetStatusAsync(
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new OutboxStatusSnapshot(0, 0, 0, 0, null));
    }
}
