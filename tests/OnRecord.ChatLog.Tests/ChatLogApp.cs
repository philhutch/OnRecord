using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using OnRecord.Application.Chat;
using OnRecord.Infrastructure.Chat.Sqlite;

namespace OnRecord.ChatLog.Tests;

/// <summary>The real app, with a made-up provider, and a log that the chat API's own code writes.</summary>
public sealed class ChatLogApp : WebApplicationFactory<Program>
{
    public const string Listed = "jordan-at-contoso";

    private readonly Dictionary<string, string?> _settings = new()
    {
        ["environment"] = "Production",
        ["ChatLog:SignIn:Authority"] = FakeProvider.Issuer,
        ["ChatLog:SignIn:ClientId"] = FakeProvider.ClientId,
        ["ChatLog:SignIn:AllowedUsers:0"] = Listed,
    };

    public ChatLogApp(params (string Key, string? Value)[] settings)
    {
        LogFile = Path.Combine(Path.GetTempPath(), "onrecord-tests", Guid.NewGuid().ToString("N") + ".db");
        _settings["Chat:Store:Sqlite:Path"] = LogFile;
        foreach (var (key, value) in settings)
        {
            _settings[key] = value;
        }
    }

    public FakeProvider Provider { get; } = new();

    public ManualTime Time { get; } = new(DateTimeOffset.UtcNow);

    public string LogFile { get; }

    /// <summary>Everything the app wrote to its own log, one line each.</summary>
    public List<string> ServerLog { get; } = [];

    public Action<IServiceCollection>? Replace { get; init; }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        foreach (var (key, value) in _settings)
        {
            builder.UseSetting(key, value);
        }

        builder.ConfigureLogging(logging => logging.SetMinimumLevel(LogLevel.Trace).AddProvider(new Lines(ServerLog)));
        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<TimeProvider>(Time);
            services.Configure<OpenIdConnectOptions>(SignIn.ChallengeScheme, options => options.BackchannelHttpHandler = Provider);
            Replace?.Invoke(services);
        });
    }

    /// <summary>A browser with its own cookies, which shows redirects instead of following them.</summary>
    public HttpClient Browser(string address = "https://log.example.test") =>
        CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri(address), AllowAutoRedirect = false });

    public async Task<HttpClient> SignedInAsync(FakeProvider.Account? account = null)
    {
        var browser = Browser();
        var done = await Provider.SignInAsync(browser, account ?? new FakeProvider.Account(Listed));
        Assert.Equal("/", done.Headers.Location?.OriginalString);
        return browser;
    }

    public async Task<ConversationId> ChatAsync(SourceTag? source, params ConversationTurn[] turns)
    {
        var log = new SqliteConversationLog(new SqliteChatStore(LogFile), TimeSpan.FromDays(90), Time);
        var id = ConversationId.New();
        foreach (var turn in turns)
        {
            await log.AppendAsync(id, turn, source);
        }

        return id;
    }

    private sealed class Lines(List<string> lines) : ILoggerProvider, ILogger
    {
        public ILogger CreateLogger(string categoryName) => this;
        public void Dispose() { }
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? exception, Func<TState, Exception?, string> format)
        {
            lock (lines)
            {
                lines.Add($"{level}: {format(state, exception)} {exception}");
            }
        }
    }
}

public sealed class ManualTime(DateTimeOffset now) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = now;

    public override DateTimeOffset GetUtcNow() => Now;
}
