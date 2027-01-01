using System.Diagnostics;
using OnRecord.Application.Ports;
using OnRecord.Application.Queries;
using OnRecord.Application.Search;
using OnRecord.Application.Telemetry;
using OnRecord.Domain.Knowledge;
using OnRecord.Infrastructure.Knowledge;
using OnRecord.Infrastructure.LocalSearch;
using OnRecord.McpServer;
using OnRecord.ServiceDefaults;
using ModelContextProtocol.Server;

// A thin host: it loads one knowledge folder and exposes RecordQueries as MCP tools over Streamable HTTP.
// All the answers come from RecordQueries; nothing here decides what is true.
var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults();
builder.WebHost.ConfigureKestrel(kestrel => kestrel.Limits.MaxRequestBodySize = 64 * 1024);

var mcpOptions = builder.Configuration.GetSection("Mcp").Get<McpOptions>() ?? new McpOptions();
mcpOptions.Validate();

builder.Services.AddSingleton(mcpOptions);
builder.Services.AddSingleton<IKnowledgeStore>(services =>
{
    var configured = services.GetRequiredService<IConfiguration>()["Knowledge:Path"];
    if (string.IsNullOrWhiteSpace(configured))
    {
        throw new InvalidOperationException("Set Knowledge:Path (or the Knowledge__Path environment variable) to a knowledge folder.");
    }

    var root = services.GetRequiredService<IHostEnvironment>().ContentRootPath;
    return new FileKnowledgeStore(Path.GetFullPath(configured, root));
});
builder.Services.AddSingleton<KnowledgeBase>(services =>
    services.GetRequiredService<IKnowledgeStore>().LoadAsync().GetAwaiter().GetResult());
builder.Services.AddSingleton(services => new RecordQueries(services.GetRequiredService<KnowledgeBase>()));
builder.Services.AddSingleton<OnRecordMetrics>();

// Optional local AI search (docs/search.md). Off without Mcp:Search:ModelPath (zero runtime memory/startup cost);
// a configured folder that doesn't load stops the server at startup.
var searchModelPath = builder.Configuration["Mcp:Search:ModelPath"];
var hasSearch = !string.IsNullOrWhiteSpace(searchModelPath);
if (hasSearch)
{
    builder.Services.AddSingleton<ITextEmbedder>(services => new MiniLmEmbedder(
        Path.GetFullPath(searchModelPath!.Trim(), services.GetRequiredService<IHostEnvironment>().ContentRootPath)));
    builder.Services.AddSingleton(services =>
    {
        var logger = services.GetRequiredService<ILoggerFactory>().CreateLogger("OnRecord.McpServer.Search");
        var started = Stopwatch.GetTimestamp();
        var search = new RecordSearch(
            services.GetRequiredService<KnowledgeBase>(),
            services.GetRequiredService<ITextEmbedder>(),
            ex => logger.LogError(ex, "The local search failed. This call goes on without hints."));
        logger.LogInformation("Local search is on: {Count} passages read in {Milliseconds} ms.",
            search.PassageCount, (int)Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        return search;
    });
}

builder.Services.AddOptions<McpServerOptions>()
    .Configure<KnowledgeBase>((options, knowledge) => options.ServerInstructions = ServerInstructions.For(knowledge, hasSearch));

var mcpServer = builder.Services
    .AddMcpServer()
    .WithHttpTransport(options => options.Stateless = true)
    .WithTools<RecordTools>(ToolJson.Options);
if (hasSearch)
{
    mcpServer.WithTools<SearchTools>(ToolJson.Options);
}

builder.Services.PostConfigure<McpServerOptions>(options =>
{
    RecordTools.ApplySchemaLimits(options, mcpOptions);
    SearchTools.ApplySchemaLimits(options);
});

var edge = builder.AddEdgeProtection();

var app = builder.Build();

// Load and validate the folder (and search model, if configured) now, so a broken setup stops the server at startup.
_ = app.Services.GetRequiredService<RecordQueries>();
if (hasSearch)
{
    _ = app.Services.GetRequiredService<RecordSearch>();
}

app.UseEdgeProtection(edge);

app.MapDefaultEndpoints();
app.MapGet("/", () => "OnRecord MCP server. Connect an MCP client to /mcp.");
app.MapMcp("/mcp").RequireMcpEdgeProtection();

app.Run();

/// <summary>Visible to the tests' WebApplicationFactory.</summary>
public partial class Program;
