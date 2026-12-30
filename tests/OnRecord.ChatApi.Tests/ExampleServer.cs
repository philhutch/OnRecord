using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using OnRecord.Application.Chat;
using OnRecord.Application.Ports;

namespace OnRecord.ChatApi.Tests;

/// <summary>The real host with the example person's record, and a scripted model in place of Claude.</summary>
internal sealed class ExampleServer(
    bool replaceModel = true,
    Dictionary<string, string>? settings = null,
    string environment = "Production",
    Action<IServiceCollection>? configureServices = null) : WebApplicationFactory<Program>
{
    private static readonly string Example = Path.Combine(AppContext.BaseDirectory, "examples", "jordan-sample");

    public ScriptedModel Model { get; } = new();

    /// <summary>A fresh database per server, unless the settings name one.</summary>
    public string SqlitePath { get; } = settings?.GetValueOrDefault("Chat:Store:Sqlite:Path")
        ?? Path.Combine(Path.GetTempPath(), "onrecord-tests", Guid.NewGuid().ToString("N") + ".db");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(environment);
        builder.UseSetting("Knowledge:Path", Example);
        builder.UseSetting("Chat:Limits:QuestionsPerClientPerHour", "2");
        builder.UseSetting("Chat:Store:Sqlite:Path", SqlitePath);
        // Most tests skip the human check. The ones about it turn it on.
        builder.UseSetting("Chat:HumanCheck:Provider", "none");
        foreach (var (key, value) in settings ?? [])
        {
            builder.UseSetting(key, value);
        }

        if (replaceModel)
        {
            builder.ConfigureTestServices(services => services.AddSingleton<IChatModel>(Model));
        }

        if (configureServices is not null)
        {
            builder.ConfigureTestServices(configureServices);
        }
    }
}

/// <summary>Plays back replies in order and remembers every request.</summary>
internal sealed class ScriptedModel : IChatModel
{
    private readonly Queue<ChatModelReply> _replies = new();

    public List<ChatRequest> Requests { get; } = [];

    public bool Fail { get; set; }

    public int MaxOutputTokens => 100;

    public void Enqueue(ChatModelReply reply) => _replies.Enqueue(reply);

    public Task<ChatModelReply> CompleteAsync(ChatRequest request, CancellationToken cancellationToken = default)
    {
        if (Fail)
        {
            throw new HttpRequestException("The model is down.");
        }

        Requests.Add(request with { Messages = [.. request.Messages] });
        return Task.FromResult(_replies.Dequeue());
    }
}
