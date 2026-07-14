namespace Rewire.Infrastructure.Firestore;

public sealed class FirestoreOptions
{
    public string ProjectId { get; init; } = string.Empty;

    public string DatabaseId { get; init; } = "(default)";

    public string CollectionName { get; init; } = "rewire-player-state";

    public void Validate()
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ProjectId);
        ArgumentException.ThrowIfNullOrWhiteSpace(DatabaseId);
        ArgumentException.ThrowIfNullOrWhiteSpace(CollectionName);

        if (CollectionName.Contains('/'))
        {
            throw new ArgumentException(
                "Collection name must identify a single Firestore collection.",
                nameof(CollectionName));
        }
    }
}
