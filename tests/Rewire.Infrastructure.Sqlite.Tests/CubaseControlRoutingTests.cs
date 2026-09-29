using System.Text.Json;
using Microsoft.Data.Sqlite;
using Rewire.Application;
using Rewire.Domain;
using Rewire.Infrastructure.Sqlite;
using Xunit;

namespace Rewire.Infrastructure.Sqlite.Tests;

public sealed class CubaseControlRoutingTests
{
    [Fact]
    public async Task NoteOnRoutesToOneDurableAllowListedAction()
    {
        var databasePath = Path.Combine(
            Path.GetTempPath(),
            "rewire-" + Guid.NewGuid().ToString("N") + ".db");

        try
        {
            var connectionString = CreateConnectionString(databasePath);
            var controlOutbox = new SqliteCubaseControlOutbox(connectionString);
            var actionOutbox = new SqliteGameActionOutbox(connectionString);
            var options = new DeliveryOptions();
            var processor = new CubaseControlRoutingProcessor(
                controlOutbox,
                actionOutbox,
                new WowMidiGameActionProfile(),
                options,
                "routing-test");

            var controlEvent = CubaseControlEvent.Create(
                CubaseControlContractCatalog.ControlSchemaV1,
                "cubase-local",
                "midi.note_on",
                0,
                60,
                100,
                1234);
            await controlOutbox.EnqueueAsync(controlEvent);

            Assert.Equal(1, await processor.RunOnceAsync());
            Assert.Equal(0, await processor.RunOnceAsync());

            await using var connection = new SqliteConnection(connectionString);
            await connection.OpenAsync();

            await using var actionCommand = connection.CreateCommand();
            actionCommand.CommandText = """
                SELECT COUNT(*), MIN(payload_json)
                FROM wow_game_action_outbox;
                """;
            await using var actionReader = await actionCommand.ExecuteReaderAsync();
            Assert.True(await actionReader.ReadAsync());
            Assert.Equal(1, actionReader.GetInt64(0));

            var action = JsonSerializer.Deserialize<WowGameAction>(
                actionReader.GetString(1));
            Assert.NotNull(action);
            Assert.Equal(WowGameAction.Jump, action.ActionName);
            Assert.Equal(controlEvent.EventId, action.SourceEventId);
            await actionReader.DisposeAsync();

            await using var stateCommand = connection.CreateCommand();
            stateCommand.CommandText = """
                SELECT state
                FROM cubase_control_outbox
                WHERE event_id = $eventId;
                """;
            stateCommand.Parameters.AddWithValue("$eventId", controlEvent.EventId);
            Assert.Equal(2L, (long)(await stateCommand.ExecuteScalarAsync())!);
        }
        finally
        {
            DeleteDatabase(databasePath);
        }
    }

    [Fact]
    public async Task UnmappedControlEventIsMarkedRoutedWithoutAction()
    {
        var databasePath = Path.Combine(
            Path.GetTempPath(),
            "rewire-" + Guid.NewGuid().ToString("N") + ".db");

        try
        {
            var connectionString = CreateConnectionString(databasePath);
            var controlOutbox = new SqliteCubaseControlOutbox(connectionString);
            var actionOutbox = new SqliteGameActionOutbox(connectionString);
            var processor = new CubaseControlRoutingProcessor(
                controlOutbox,
                actionOutbox,
                new WowMidiGameActionProfile(),
                new DeliveryOptions(),
                "routing-test");

            await controlOutbox.EnqueueAsync(
                CubaseControlEvent.Create(
                    CubaseControlContractCatalog.ControlSchemaV1,
                    "cubase-local",
                    "midi.cc",
                    0,
                    1,
                    127,
                    1234));

            Assert.Equal(1, await processor.RunOnceAsync());

            await using var connection = new SqliteConnection(connectionString);
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM wow_game_action_outbox;";
            Assert.Equal(0L, (long)(await command.ExecuteScalarAsync())!);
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
