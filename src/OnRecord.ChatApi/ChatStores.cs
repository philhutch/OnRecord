using OnRecord.Application.Ports;
using OnRecord.Infrastructure.AzureTables;
using OnRecord.Infrastructure.Chat;
using OnRecord.Infrastructure.Chat.Sqlite;
using OnRecord.Infrastructure.Chat.Storage;
using OnRecord.Infrastructure.HumanCheck;

namespace OnRecord.ChatApi;

/// <summary>
/// Picks where the usage limits, used human-check challenges and the conversation log are kept (<c>Chat:Store:Provider</c>):
/// <c>sqlite</c> (the default, a file on the server's disk), <c>memory</c> (lost on restart; for tests and quick
/// local runs) or <c>azure-tables</c> (Azure Table Storage, shared by several instances).
/// </summary>
public static class ChatStores
{
    public const string DefaultSqlitePath = "data/onrecord.db";

    public static string AddChatStores(this WebApplicationBuilder builder, UsageLimits limits, TimeSpan retention)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(limits);
        var store = builder.Configuration.GetSection("Chat:Store");
        var provider = (store["Provider"] ?? "").Trim().ToLowerInvariant();
        if (provider.Length == 0)
        {
            provider = "sqlite";
        }

        var services = builder.Services;
        switch (provider)
        {
            case "memory":
                services.AddSingleton<IUsageGuard>(s => new InMemoryUsageGuard(limits, s.GetRequiredService<TimeProvider>()));
                services.AddSingleton<IConversationLog>(s => new InMemoryConversationLog(retention, s.GetRequiredService<TimeProvider>()));
                services.AddSingleton<ISpentChallenges>(s => new InMemorySpentChallenges(s.GetRequiredService<TimeProvider>()));
                break;

            case "sqlite":
                var path = store["Sqlite:Path"];
                path = Path.GetFullPath(string.IsNullOrWhiteSpace(path) ? DefaultSqlitePath : path, builder.Environment.ContentRootPath);
                services.AddSingleton(_ =>
                {
                    var sqlite = new SqliteChatStore(path);
                    sqlite.EnsureCreated();
                    return sqlite;
                });
                services.AddSingleton(s => new SqliteUsageGuard(s.GetRequiredService<SqliteChatStore>(), limits, s.GetRequiredService<TimeProvider>()));
                services.AddSingleton(s => new SqliteConversationLog(s.GetRequiredService<SqliteChatStore>(), retention, s.GetRequiredService<TimeProvider>()));
                services.AddSingleton(s => new SqliteSpentChallenges(s.GetRequiredService<SqliteChatStore>(), s.GetRequiredService<TimeProvider>()));
                Expose<SqliteUsageGuard, SqliteConversationLog, SqliteSpentChallenges>(services);
                break;

            case "azure-tables":
                var options = store.GetSection("AzureTables").Get<AzureTablesOptions>() ?? new AzureTablesOptions();
                services.AddSingleton(_ => new AzureTablesStore(options));
                services.AddSingleton(s => new TableUsageGuard(s.GetRequiredService<AzureTablesStore>(), limits, s.GetRequiredService<TimeProvider>()));
                services.AddSingleton(s => new TableConversationLog(s.GetRequiredService<AzureTablesStore>(), retention, s.GetRequiredService<TimeProvider>()));
                services.AddSingleton(s => new TableSpentChallenges(s.GetRequiredService<AzureTablesStore>(), s.GetRequiredService<TimeProvider>()));
                Expose<TableUsageGuard, TableConversationLog, TableSpentChallenges>(services);
                break;

            default:
                throw new InvalidOperationException($"Unknown Chat:Store:Provider '{provider}'. Use 'sqlite', 'memory' or 'azure-tables'.");
        }

        var hours = store.GetValue("CleanupIntervalHours", 6.0);
        if (hours < 0)
        {
            throw new InvalidOperationException("Chat:Store:CleanupIntervalHours can't be negative (0 turns the timer off).");
        }

        if (hours > 0)
        {
            services.AddHostedService(s => new StoreCleanupService(
                s.GetServices<IStoreMaintenance>(),
                TimeSpan.FromHours(hours),
                s.GetRequiredService<ILogger<StoreCleanupService>>()));
        }

        return provider;
    }

    /// <summary>Runs every store's cleanup once, for a scheduled job (<c>--cleanup</c>).</summary>
    public static async Task<int> PurgeExpiredAsync(IServiceProvider services, CancellationToken cancellationToken = default)
    {
        var deleted = 0;
        foreach (var store in services.GetServices<IStoreMaintenance>())
        {
            deleted += await store.PurgeExpiredAsync(cancellationToken).ConfigureAwait(false);
        }

        return deleted;
    }

    private static void Expose<TGuard, TLog, TSpent>(IServiceCollection services)
        where TGuard : class, IUsageGuard, IStoreMaintenance
        where TLog : class, IConversationLog, IStoreMaintenance
        where TSpent : class, ISpentChallenges, IStoreMaintenance
    {
        services.AddSingleton<IUsageGuard>(s => s.GetRequiredService<TGuard>());
        services.AddSingleton<IConversationLog>(s => s.GetRequiredService<TLog>());
        services.AddSingleton<ISpentChallenges>(s => s.GetRequiredService<TSpent>());
        services.AddSingleton<IStoreMaintenance>(s => s.GetRequiredService<TGuard>());
        services.AddSingleton<IStoreMaintenance>(s => s.GetRequiredService<TLog>());
        services.AddSingleton<IStoreMaintenance>(s => s.GetRequiredService<TSpent>());
    }
}

/// <summary>Deletes expired conversations and idle limit rows when the server starts and then on a timer.</summary>
public sealed class StoreCleanupService(IEnumerable<IStoreMaintenance> stores, TimeSpan every, ILogger<StoreCleanupService> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var all = stores.ToList();
        if (all.Count == 0)
        {
            return;
        }

        using var timer = new PeriodicTimer(every);
        do
        {
            foreach (var store in all)
            {
                try
                {
                    var deleted = await store.PurgeExpiredAsync(stoppingToken).ConfigureAwait(false);
                    if (deleted > 0)
                    {
                        logger.LogInformation("Deleted {Count} expired records from {Store}.", deleted, store.GetType().Name);
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogWarning(ex, "Cleanup of {Store} failed; it will be tried again on the next run.", store.GetType().Name);
                }
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
    }
}
