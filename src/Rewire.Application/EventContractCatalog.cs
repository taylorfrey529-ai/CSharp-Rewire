namespace Rewire.Application;

public sealed record EventContractDefinition(
    string Schema,
    IReadOnlyList<string> EventNames,
    string DeliveryModel,
    string PrivacyClassification);

public static class EventContractCatalog
{
    public const string StateSchemaV1 = "trinitycore.rewire.state.v1";

    private static readonly string[] StateEventNames =
    [
        "player