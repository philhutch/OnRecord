using OnRecord.Application.Ports;
using OnRecord.Infrastructure.AzureTables;
using OnRecord.Infrastructure.Chat;
using OnRecord.Infrastructure.Chat.Sqlite;
using OnRecord.Infrastructure.Chat.Storage;

namespace OnRecord.Infrastructure.Tests.Chat;

/// <summary>
/// The durable stores under test. SQLite always runs; Azure Table Storage runs when ONRECORD_TEST_TABLES holds a
/// connection string, such as <c>UseDevelopmentStorage=true</c> with Azurite running (CI starts one).
/// </summary>
public static class DurableStores
{
    public const string TablesVariable = "ONRECORD_TEST_TABLES";

    public static TheoryData<string> Kinds
    {
        get
        {
            var kinds = new TheoryData<string> { "sqlite" };
            if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(TablesVariable)))
            {
                kinds.Add("tables");
            }

            return kinds;
        }
    }

    /// <summary>A fresh, empty place to keep data. Call <see cref="Location.Guard"/> or <see cref="Location.Log"/> again to simulate a restart.</summary>
    public static Location NewLocation(string kind) => kind switch
    {
        "sqlite" => new Location(kind, Path.Combine(Path.GetTempPath(), "onrecord-tests", Guid.NewGuid().ToString("N") + ".db")),
        "tables" => new Location(kind, "T" + Guid.NewGuid().ToString("N")[..16]),
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    public sealed record Location(string Kind, string Where)
    {
        public IUsageGuard Guard(UsageLimits limits, TimeProvider time) => Kind == "sqlite"
            ? new SqliteUsageGuard(new SqliteChatStore(Where), limits, time)
            : new TableUsageGuard(Tables(), limits, time);

        public IConversationLog Log(TimeSpan retention, TimeProvider time) => Kind == "sqlite"
            ? new SqliteConversationLog(new SqliteChatStore(Where), retention, time)
            : new TableConversationLog(Tables(), retention, time);

        public IConversationReader Reader() => Kind == "sqlite"
            ? new SqliteConversationReader(Where)
            : new TableConversationReader(Tables());

        public ISpentChallenges Spent(TimeProvider time) => Kind == "sqlite"
            ? new SqliteSpentChallenges(new SqliteChatStore(Where), time)
            : new TableSpentChallenges(Tables(), time);

        private AzureTablesStore Tables() => new(new AzureTablesOptions
        {
            ConnectionString = Environment.GetEnvironmentVariable(TablesVariable),
            TablePrefix = Where,
        });
    }
}
