using System.Text.Json;
using Microsoft.Data.Sqlite;
using Rewire.Domain;
using Rewire.Infrastructure.Sqlite;
using Xunit;

namespace Rewire.Infrastructure.Sqlite.Tests;

public sealed class SqliteCubaseControlOutboxTests
{
    [Fact]
    public async Task DuplicateControlEventIsStoredOnce()
    {
        var databasePath = Path.Combine(
            Path.GetTempPath(),
            "rewire-" + Guid.NewGuid().ToString("N") + ".db");

        try
        {
            var connectionString = CreateConnectionString(databasePath);
            var outbox = new SqliteCubaseControlOutbox(connectionString);
            var controlEvent = CubaseControlEvent.Create(
                "cubase.rewire.control.v1",
                "cubase-local",
                "midi.note_on",
                0,
                60,
                100,
                1234);

            await outbox.EnqueueAsync(controlEvent);
            await outbox.EnqueueAsync(controlEvent);

            await using var connection = new SqliteConnection(connectionString);
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = """
                SELECT COUNT(*), MIN(payload_json)
                FROM cubase_control_outbox;
                """;

            await using var reader = await command.ExecuteReaderAsync();
            Assert.True(await reader.ReadAsync());
            Assert.Equal(1, reader.GetInt64(0));

            var payload = JsonSerializer.Deserialize<CubaseControlEvent>(reader.GetString(1));
            Assert.NotNull(payload);
            Assert.Equal(controlEvent.EventId, payload.EventId);
        }
        finally
        {
            DeleteDatabase(databasePath);
        }
    }

    private static string CreateConnectionString(string databasePath) =>
        new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared,
            Pooling = false
        }.ToString();

    private static void DeleteDatabase(string databasePath)
    {
        foreach (var path in new[] { databasePath, databasePath + "-shm", databasePath + "-wal" })
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }
}
