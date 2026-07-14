using Google.Cloud.Firestore;
using Grpc.Core;
using Rewire.Application;
using Rewire.Domain;

namespace Rewire.Infrastructure.Firestore;

public sealed class FirestoreEventDeliveryTransport : IEventDeliveryTransport
{
    private readonly FirestoreDb _database;
    private readonly FirestoreOptions _options;

    public FirestoreEventDeliveryTransport(FirestoreDb database, FirestoreOptions options)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(options);

        options.Validate();
        _database = database;
        _options = options;
    }

    public async ValueTask<DeliveryResult> SendAsync(
        RewireEvent rewireEvent,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(rewireEvent);

        try
        {
            var document = _database
                .Collection(_options.CollectionName)
                .Document(rewireEvent.PlayerGuid.ToString(System.Globalization.CultureInfo.InvariantCulture));

            await document.SetAsync(
                FirestoreEventDocument.From(rewireEvent),
                SetOptions.Overwrite,
                cancellationToken);

            return DeliveryResult.Success();
        }
        catch (RpcException exception) when (IsPermanent(exception.StatusCode))
        {
            return DeliveryResult.PermanentFailure(
                $"Firestore rejected event '{rewireEvent.EventId}': {exception.StatusCode}.");
        }
        catch (RpcException exception)
        {
            return DeliveryResult.Retry(
                $"Firestore delivery failed for event '{rewireEvent.EventId}': {exception.StatusCode}.");
        }
    }

    private static bool IsPermanent(StatusCode statusCode) =>
        statusCode is StatusCode.InvalidArgument
            or StatusCode.PermissionDenied
            or StatusCode.Unauthenticated
            or StatusCode.NotFound
            or StatusCode.AlreadyExists
            or StatusCode.FailedPrecondition
            or StatusCode.OutOfRange
            or StatusCode.Unimplemented;
}
