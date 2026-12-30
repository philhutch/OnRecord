using System.Diagnostics;
using System.Text.Json.Serialization;
using Anthropic;
using Anthropic.Models.Messages;
using OnRecord.Application.Chat;
using OnRecord.Application.JobMatch;
using OnRecord.Application.JobMatch.Related;
using OnRecord.Application.Ports;
using OnRecord.Application.Queries;
using OnRecord.Application.Search;
using OnRecord.Application.Telemetry;
using OnRecord.Application.Tools;
using OnRecord.ChatApi;
using OnRecord.Domain.Knowledge;
using OnRecord.Infrastructure.AzureIdentity;
using OnRecord.Infrastructure.Chat;
using OnRecord.Infrastructure.Knowledge;
using OnRecord.Infrastructure.LocalSearch;
using OnRecord.ServiceDefaults;
using Microsoft.Extensions.AI;
using Microsoft.OpenApi;
using System.Text.Json.Nodes;
using ChatOptions = OnRecord.Application.Chat.ChatOptions;

// A thin host: it loads one knowledge folder and answers visitors' questions with a language model that can only
// call the RecordQueries lookups. It also matches a pasted job posting with the record, where the model can only point to related
// work, if that is turned on. Nothing here decides what is true.
// "--cleanup" deletes expired conversations and limit rows, then exits: for a scheduled job next to a host that
// scales to zero and so may never run its own cleanup timer.
var cleanupOnly = args.Contains("--cleanup", StringComparer.Ordinal);
var builder = WebApplication.CreateBuilder(args.Where(a => a != "--cleanup").ToArray());
builder.AddServiceDefaults();
builder.WebHost.ConfigureKestrel(kestrel => kestrel.Limits.MaxRequestBodySize = 64 * 1024);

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
builder.Services.AddSingleton<RecordToolbox>();

var chatSection = builder.Configuration.GetSection("Chat");
var chatOptions = chatSection.Get<ChatOptions>() ?? new ChatOptions();
var matchOptions = chatSection.GetSection("Match").Get<JobMatchOptions>() ?? new JobMatchOptions();
var limits = chatSection.GetSection("Limits").Get<UsageLimits>() ?? new UsageLimits();
var modelOptions = chatSection.GetSection("Model").Get<AnthropicChatModelOptions>() ?? new AnthropicChatModelOptions();
var retentionDays = chatSection.GetValue("Log:RetentionDays", 90);

builder.Services.AddSingleton(chatOptions);
builder.Services.AddSingleton(matchOptions);
builder.Services.AddSingleton(TimeProvider.System);
limits.Validate();
chatOptions.Validate();
matchOptions.Validate();
if (retentionDays < 1)
{
    throw new InvalidOperationException("Chat:Log:RetentionDays must be at least 1.");
}

var storeProvider = builder.AddChatStores(limits, TimeSpan.FromDays(retentionDays));
var authOptions = chatSection.GetSection("Model").Get<AnthropicAuthOptions>() ?? new AnthropicAuthOptions();
var modelProvider = (chatSection["Model:Provider"] ?? "anthropic").Trim().ToLowerInvariant();
if (string.IsNullOrEmpty(modelProvider))
{
    modelProvider = "anthropic";
}

switch (modelProvider)
{
    case "anthropic":
        builder.Services.AddSingleton<IChatModel>(services =>
        {
            if (string.IsNullOrWhiteSpace(modelOptions.Model))
            {
                throw new InvalidOperationException("Set Chat:Model:Model (or Chat__Model__Model) to a Claude model id, such as claude-opus-5-5.");
            }

            return new AnthropicChatModel(CreateAnthropicClient(services), modelOptions);
        });
        break;

    case "anthropic-meai":
        // Wire the Microsoft.Extensions.AI IChatClient pipeline in the composition root so DI owns disposal.
        // The innermost client comes from a keyed factory so integration tests can swap only the transport
        // while still exercising the host's UseOpenTelemetry middleware and EnableSensitiveData = false.
        // UseFunctionInvocation is intentionally omitted so AnswerVisitorQuestion controls reservations and EvidenceCheck.
        builder.Services.AddKeyedSingleton<Func<IServiceProvider, IChatClient>>(Program.InnerChatClientKey, (_, _) => services =>
        {
            if (string.IsNullOrWhiteSpace(modelOptions.Model))
            {
                throw new InvalidOperationException("Set Chat:Model:Model (or Chat__Model__Model) to a Claude model id, such as claude-opus-5-5.");
            }

            return CreateAnthropicClient(services).AsIChatClient(modelOptions.Model);
        });

        builder.Services.AddChatClient(services =>
            services.GetRequiredKeyedService<Func<IServiceProvider, IChatClient>>(Program.InnerChatClientKey)(services))
        .UseOpenTelemetry(configure: otel => otel.EnableSensitiveData = false);

        builder.Services.AddSingleton<IChatModel>(services =>
        {
            var effort = string.IsNullOrWhiteSpace(modelOptions.Effort)
                ? (Effort?)null
                : AnthropicChatModel.ParseEffort(modelOptions.Effort);

            return new ChatClientChatModel(
                services.GetRequiredService<IChatClient>(),
                new ChatClientChatModelOptions
                {
                    Model = modelOptions.Model,
                    MaxOutputTokens = modelOptions.MaxOutputTokens,
                    // Preserve Claude prompt caching and optional effort via RawRepresentationFactory
                    // (without setting ChatOptions.Reasoning, which would also enable adaptive thinking).
                    RawRepresentationFactory = request => AnthropicChatModel.CreateRawParams(
                        modelOptions.Model,
                        modelOptions.MaxOutputTokens,
                        effort,
                        request),
                });
        });
        break;

    case "gemini":
        builder.Services.AddKeyedSingleton<Func<IServiceProvider, IChatClient>>(Program.InnerChatClientKey, (_, _) => services =>
        {
            if (string.IsNullOrWhiteSpace(modelOptions.Model))
            {
                throw new InvalidOperationException("Set Chat:Model:Model (or Chat__Model__Model) to a current Gemini model id, such as gemini-3.8-flash.");
            }

            // The key comes from Chat:Model:ApiKey when set; otherwise Google.GenAI reads GEMINI_API_KEY / GOOGLE_API_KEY.
            var apiKey = services.GetRequiredService<IConfiguration>()["Chat:Model:ApiKey"];
            var client = string.IsNullOrWhiteSpace(apiKey)
                ? new Google.GenAI.Client()
                : new Google.GenAI.Client(apiKey: apiKey);
            return client.AsIChatClient(modelOptions.Model);
        });

        builder.Services.AddChatClient(services =>
            services.GetRequiredKeyedService<Func<IServiceProvider, IChatClient>>(Program.InnerChatClientKey)(services))
        .UseOpenTelemetry(configure: otel => otel.EnableSensitiveData = false);

        builder.Services.AddSingleton<IChatModel>(services =>
        {
            if (authOptions.Mode != AnthropicAuthOptions.ApiKeyMode)
            {
                throw new ArgumentException(
                    "Chat:Model:Auth applies to the 'anthropic' and 'anthropic-meai' providers only. Leave it empty or 'apikey' for 'gemini'.");
            }

            if (!string.IsNullOrWhiteSpace(modelOptions.Effort))
            {
                throw new ArgumentException(
                    "Chat:Model:Effort is not supported for 'gemini' yet. Leave it empty when using 'gemini', or use 'anthropic' / 'anthropic-meai'.");
            }

            return new ChatClientChatModel(
                services.GetRequiredService<IChatClient>(),
                new ChatClientChatModelOptions
                {
                    Model = modelOptions.Model,
                    MaxOutputTokens = modelOptions.MaxOutputTokens,
                });
        });
        break;

    default:
        builder.Services.AddSingleton<IChatModel>(_ =>
            throw new ArgumentException($"Unknown Chat:Model:Provider '{modelProvider}'. Use 'anthropic', 'anthropic-meai' or 'gemini'."));
        break;
}

// The local AI search (docs/search.md). Off without a model folder; a folder that doesn't load stops the server at startup.
var searchModelPath = chatSection["Search:ModelPath"];
if (!string.IsNullOrWhiteSpace(searchModelPath))
{
    builder.Services.AddSingleton<ITextEmbedder>(services => new MiniLmEmbedder(
        Path.GetFullPath(searchModelPath.Trim(), services.GetRequiredService<IHostEnvironment>().ContentRootPath)));
    builder.Services.AddSingleton(services =>
    {
        var logger = services.GetRequiredService<ILoggerFactory>().CreateLogger("OnRecord.ChatApi.Search");
        var started = Stopwatch.GetTimestamp();
        var search = new RecordSearch(
            services.GetRequiredService<KnowledgeBase>(),
            services.GetRequiredService<ITextEmbedder>(),
            ex => logger.LogError(ex, "The local search failed. This question or job posting goes on without it."));
        logger.LogInformation("Local search is on: {Count} passages read in {Milliseconds} ms.",
            search.PassageCount, (int)Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        return search;
    });
}

// The chat model's part in matching a job posting (docs/job-match.md). Off until the owner turns it on.
if (matchOptions.RelatedWork.Enabled)
{
    builder.Services.AddSingleton(services =>
    {
        var logger = services.GetRequiredService<ILoggerFactory>().CreateLogger("OnRecord.ChatApi.RelatedWork");
        return new RelatedWork(
            services.GetRequiredService<KnowledgeBase>(),
            services.GetRequiredService<RecordQueries>(),
            services.GetRequiredService<IChatModel>(),
            services.GetRequiredService<IUsageGuard>(),
            matchOptions.RelatedWork,
            services.GetRequiredService<OnRecordMetrics>(),
            ex => logger.LogError(ex, "A call for related work failed. Its lines go without."));
    });
}

builder.Services.AddSingleton<ConversationGates>();
builder.Services.AddSingleton<AnswerVisitorQuestion>();
builder.Services.AddSingleton<MatchJobPosting>();
builder.Services.AddSingleton(services => new ClientKeys(services.GetRequiredService<IConfiguration>()["Chat:ClientKeySecret"]));

// An OpenAPI document and a Swagger page for trying /chat and /match by hand. Only served in Development (see below).
if (builder.Environment.IsDevelopment())
{
    builder.Services.AddOpenApi(openApi => openApi.AddOperationTransformer((operation, context, _) =>
    {
        // Prefill the forms with a first question and a short posting rather than a blank body.
        JsonObject? example = context.Description.RelativePath?.ToLowerInvariant() switch
        {
            "chat" => new JsonObject { ["message"] = "What has this person built with Azure?" },
            "match" => new JsonObject { ["posting"] = "Requirements\n- 5+ years of C# and .NET\n- Kafka\nNice to have\n- Kubernetes" },
            _ => null,
        };
        if (example is not null
            && operation.RequestBody?.Content?.TryGetValue("application/json", out var json) == true
            && json is OpenApiMediaType media)
        {
            media.Example = example;
        }

        return Task.CompletedTask;
    }));
}

builder.Services.ConfigureHttpJsonOptions(json =>
    json.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));

// Behind a reverse proxy the connection comes from the proxy, so every visitor would share one rate limit. The
// proxies to trust, the header that carries the visitor's address, request rate limits and CORS all come from
// settings (see docs/hosting.md).
var edge = builder.AddEdgeProtection();

// A self-hosted proof-of-work check before any model call, so scripts can't spend the model budget (Chat:HumanCheck).
var humanCheck = builder.AddHumanCheck();

var app = builder.Build();

if (cleanupOnly)
{
    var deleted = await ChatStores.PurgeExpiredAsync(app.Services);
    app.Logger.LogInformation("Cleanup deleted {Count} expired records.", deleted);
    // Flushes the console log before the process exits, so a scheduled job's output isn't lost.
    await app.DisposeAsync();
    return;
}

// Load the folder and check the model, limit and log settings now, so a broken setup stops the server at startup.
_ = app.Services.GetRequiredService<AnswerVisitorQuestion>();
_ = app.Services.GetRequiredService<MatchJobPosting>();
if (humanCheck)
{
    _ = app.Services.GetRequiredService<StartVisitorSession>();
}
var clientKeys = app.Services.GetRequiredService<ClientKeys>();
if (storeProvider != "memory" && !clientKeys.IsStable)
{
    app.Logger.LogWarning("Chat:ClientKeySecret is not set, so per-visitor limits start over whenever the server restarts.");
}

app.UseEdgeProtection(edge);

if (app.Environment.IsDevelopment())
{
    // Local testing only: open /swagger, pick POST /chat and send a question.
    app.MapOpenApi();
    app.UseSwaggerUI(swagger =>
    {
        swagger.SwaggerEndpoint("/openapi/v1.json", "OnRecord chat API");
        swagger.DocumentTitle = "OnRecord chat API";
    });
}

app.MapDefaultEndpoints();
app.MapGet("/", () => "OnRecord chat API. POST a question to /chat, or a job posting to /match.").ExcludeFromDescription();
if (humanCheck)
{
    app.MapHumanCheck();
}

var chatEndpoint = app.MapPost("/chat", ChatEndpoint.HandleAsync)
    .RequireChatRateLimits()
    .WithTags("Chat")
    .WithSummary("Ask a question about the person on record.")
    .WithDescription("Leave conversationId out for the first question, then send back the one from the reply. "
        + "Small talk that matches the policy's smallTalk phrases (such as \"hi\") gets the approved reply with outcome SmallTalk, "
        + "without calling the model. Other answers need a lookup behind them.")
    .Produces<ChatResponseBody>(StatusCodes.Status200OK)
    .Produces<ChatResponseBody>(StatusCodes.Status400BadRequest)
    .Produces<ChatResponseBody>(StatusCodes.Status429TooManyRequests)
    .Produces<ChatResponseBody>(StatusCodes.Status401Unauthorized)
    .Produces<ChatResponseBody>(StatusCodes.Status503ServiceUnavailable);
var matchEndpoint = app.MapPost("/match", MatchEndpoint.HandleAsync)
    .RequireChatRateLimits()
    .WithTags("Job match")
    .WithSummary("Show what is on record for each requirement of a job posting.")
    .WithDescription("Paste the posting's text as it is. Each requirement line comes back with the words in it that name a skill on record, "
        + "and the projects that show those skills. A match says that a word is on record, not that the requirement is met. "
        + "When Chat:Match:RelatedWork is on, the chat model also points to related work, which comes back in the record's own words under related.")
    .Produces<MatchResponseBody>(StatusCodes.Status200OK)
    .Produces<MatchResponseBody>(StatusCodes.Status400BadRequest)
    .Produces<MatchResponseBody>(StatusCodes.Status429TooManyRequests)
    .Produces<ChatResponseBody>(StatusCodes.Status401Unauthorized)
    .Produces<MatchResponseBody>(StatusCodes.Status503ServiceUnavailable);
if (humanCheck)
{
    chatEndpoint.RequireSessionToken();
    matchEndpoint.RequireSessionToken();
}

app.Run();

// One place builds the Claude client for both Anthropic providers, so they sign in the same way (Chat:Model:Auth).
// Environment variables are read through configuration, which holds them all, so tests can set them.
AnthropicClient CreateAnthropicClient(IServiceProvider services)
{
    var configuration = services.GetRequiredService<IConfiguration>();
    var client = AnthropicClientFactory.Create(
        authOptions,
        name => configuration[name],
        new Dictionary<string, Func<WorkloadIdentitySettings, Anthropic.Credentials.IIdentityTokenProvider>>
        {
            [AzureManagedIdentityTokenSource.Name] = AzureManagedIdentityTokenSource.Create,
        });
    services.GetRequiredService<ILoggerFactory>().CreateLogger("OnRecord.ChatApi.ModelAuth")
        .LogInformation("Claude API sign-in: {Mode}.", AnthropicClientFactory.Describe(authOptions));
    return client;
}

/// <summary>Visible to the tests' WebApplicationFactory.</summary>
public partial class Program
{
    public const string InnerChatClientKey = "chat-client-inner";
}
