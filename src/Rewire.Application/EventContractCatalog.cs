namespace Rewire.Application;

public sealed record EventContractDefinition(
    string Schema,
    IReadOnlySet<string> EventNames,
    string DeliveryModel,
    string PrivacyClassification);

public static class EventContractCatalog
{
    public const string StateSchemaV1 = "trinitycore.rewire.state.v1";

    private static readonly EventContractDefinition StateV1 = new(
        StateSchemaV1,
        new HashSet<string>(StringComparer.Ordinal)
        {
            "player.login",
            "player.logout",
            "player.saved"
        },
        "latest-state",
        "pseudonymous-player-identifier");

    public static EventContractDefinition Resolve(string schema)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(schema);

        return string.Equals(schema, StateSchemaV1, StringComparison.Ordinal)
            ? StateV1
            : throw new ArgumentException($"Schema '{schema}' is not supported.", nameof(schema));
    }

    public static void Validate(string schema, string eventName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(eventName);

        var contract = Resolve(schema);
        if (!contract.EventNames.Contains(eventName))
        {
            throw new ArgumentException(
                $"Event name '{eventName}' is not supported by schema '{schema}'.",
                nameof(eventName));
        }
    }
}
