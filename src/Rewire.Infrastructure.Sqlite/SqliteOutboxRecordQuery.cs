using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;
using Rewire.Application;

namespace Rewire.Infrastructure.Sqlite;

public sealed class SqliteOutboxRecordQuery : IOutboxRecordQuery
{
    private readonly string _connectionString;

    public SqliteOutboxRecordQuery(string connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        _connectionString = connectionString;
    }

    public async ValueTask<IReadOnlyList<OutboxRecordSummary>> QueryAsync(
        OutboxRecordState? state,
        int maxCount,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxCount);

        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = state is null
            ? """
                SELECT event_id, state, attempt_count, available_at_utc,
                       lease_expires_at_utc, delivered_at_utc, created_at_utc, updated_at_utc
                FROM rewire_outbox
                ORDER BY updated_at_utc DESC, event_id
                LIMIT $maxCount;
                """
            : """
                SELECT event_id, state, attempt_count, available_at_utc,
                       lease_expires_at_utc, delivered_at_utc, created_at_utc, updated_at_utc
                FROM rewire_outbox
                WHERE state = $state
                ORDER BY updated_at_utc DESC, event_id
                LIMIT $maxCount;
                """;
        command.Parameters.AddWithValue("$maxCount", maxCount);
        if (state is not null)
        {
            command.Parameters.AddWithValue("$state", (int)state.Value);
        }

        var records = new List<OutboxRecordSummary>(maxCount);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            records.Add(new OutboxRecordSummary(
                HashRecordId(reader.GetString(0)),
                (OutboxRecordState)reader.GetInt32(1),
                reader.GetInt32(2),
                Parse(reader.GetString(3)),
                ParseNullable(reader, 4),
                ParseNullable(reader, 5),
                Parse(reader.GetString(6)),
                Parse(reader.GetString(7))));
        }

        return records;
    }

    private static string HashRecordId(string eventId) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(eventId))).ToLowerInvariant();

    private static DateTimeOffset? ParseNullable(SqliteDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? null : Parse(reader.GetString(ordinal));

    private static DateTimeOffset Parse(string value) =>
        DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
}
