using OnRecord.Application.Ports;
using OnRecord.Infrastructure.AzureTables;
using OnRecord.Infrastructure.Chat.Sqlite;

namespace OnRecord.ChatLog;

/// <param name="Retention">How long the chat API keeps a chat (<c>Chat:Log:RetentionDays</c>).</param>
/// <param name="IsLocal">The log is a file or a storage emulator on this computer, not one in the cloud.</param>
public sealed record LogSource(TimeSpan Retention, bool IsLocal);

/// <summary>Finds the log with the same <c>Chat:Store</c> settings as the chat API, so a site points both at it in one way.</summary>
public static class LogReader
{
    public static LogSource AddLogReader(this WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var days = builder.Configuration.GetValue("Chat:Log:RetentionDays", 90);
        if (days < 1)
        {
            throw new InvalidOperationException("Chat:Log:RetentionDays must be at least 1.");
        }

        var store = builder.Configuration.GetSection("Chat:Store");
        var provider = (store["Provider"] ?? "").Trim().ToLowerInvariant();
        IConversationReader reader;
        var isLocal = true;
        switch (provider)
        {
            case "" or "sqlite":
                var path = store["Sqlite:Path"];
                path = string.IsNullOrWhiteSpace(path) ? "data/onrecord.db" : path;
                reader = new SqliteConversationReader(Path.GetFullPath(path, builder.Environment.ContentRootPath));
                break;

            case "azure-tables":
                var tables = new AzureTablesStore(store.GetSection("AzureTables").Get<AzureTablesOptions>() ?? new AzureTablesOptions());
                reader = new TableConversationReader(tables);
                isLocal = tables.Endpoint.IsLoopback;
                break;

            case "memory":
                throw new InvalidOperationException(
                    "The chat log page can't read Chat:Store:Provider 'memory', because that log never leaves the chat API. Use 'sqlite' or 'azure-tables' in both.");

            default:
                throw new InvalidOperationException($"Unknown Chat:Store:Provider '{provider}'. Use 'sqlite' or 'azure-tables'.");
        }

        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddSingleton(reader);
        return new LogSource(TimeSpan.FromDays(days), isLocal);
    }
}
