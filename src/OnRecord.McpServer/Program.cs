using OnRecord.Application.Ports;
using OnRecord.Application.Queries;
using OnRecord.Application.Telemetry;
using OnRecord.Domain.Knowledge;
using OnRecord.Infrastructure.Knowledge;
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
builder.Services.AddOptions<McpServerOptions>()
    .Configure<KnowledgeBase>((options, knowledge) => options.ServerInstructions = ServerInstructions.For(knowledge));

builder.Services
    .AddMcpServer()
    .WithHttpTransport(options => options.Stateless = true)
    .WithTools<RecordTools>(ToolJson.Options);
builder.Services.PostConfigure<McpServerOptions>(options => RecordTools.ApplySchemaLimits(options, mcpOptions));

var edge = builder.AddEdgeProtection();

var app = builder.Build();

// Load and validate the folder now, so a broken folder stops the server at startup, not mid-conversation.
_ = app.Services.GetRequiredService<RecordQueries>();

app.UseEdgeProtection(edge);

app.MapDefaultEndpoints();
app.MapGet("/", () => "OnRecord MCP server. Connect an MCP client to /mcp.");
app.MapMcp("/mcp").RequireMcpEdgeProtection();

app.Run();

/// <summary>Visible to the tests' WebApplicationFactory.</summary>
public partial class Program;
