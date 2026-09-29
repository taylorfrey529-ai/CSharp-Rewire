namespace Rewire.Application;

public static class CubaseControlContractCatalog
{
    public const string ControlSchemaV1 = "cubase.rewire.control.v1";

    private static readonly IReadOnlySet<string> EventNames =
        new HashSet<string>(StringComparer.Ordinal)
        {
            "midi.note_on",
            "midi.note_off",
            "midi.cc"
        };

    public static void Validate(string schema, string eventName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(schema);
        ArgumentException.ThrowIfNullOrWhiteSpace(eventName);

        if (!string.Equals(schema, ControlSchemaV1, StringComparison.Ordinal))
        {
            throw new ArgumentException(
                "Schema '" + schema + "' is not supported.",
                nameof(schema));
        }

        if (!EventNames.Contains(eventName))
        {
            throw new ArgumentException(
                "Event name '" + eventName + "' is not supported by schema '" + schema + "'.",
                nameof(eventName));
        }
    }
}
