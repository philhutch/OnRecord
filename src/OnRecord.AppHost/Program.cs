// Optional dev-time orchestrator for local F5 / dotnet run.
// No other project depends on this one at runtime or in production.
var builder = DistributedApplication.CreateBuilder(args);

var knowledgePath = builder.AddParameter("knowledge-path")
    .WithDescription("Path to the knowledge folder (defaults to examples/jordan-sample).");

// Optional: chat model provider ("anthropic" by default, "anthropic-meai" for Claude via Microsoft.Extensions.AI,
// or "gemini" for Google AI Studio Gemini via Microsoft.Extensions.AI). Set Parameters:chat-provider in User Secrets
// or select the "https (MEAI)" or "https (Gemini)" launch profile.
var chatProvider = builder.Configuration["Parameters:chat-provider"];
var isGemini = string.Equals(chatProvider?.Trim(), "gemini", StringComparison.OrdinalIgnoreCase);

var chatModel = isGemini
    ? builder.AddParameter("gemini-model")
        .WithDescription("Gemini model id for OnRecord.ChatApi (for example, a current Gemini Flash model id such as gemini-3.8-flash).")
    : builder.AddParameter("chat-model")
        .WithDescription("Claude model id for OnRecord.ChatApi (for example, claude-opus-5-5).");
var chatApiKey = isGemini
    ? builder.AddParameter("gemini-api-key", secret: true)
        .WithDescription("Google AI Studio Gemini API key (saved to AppHost User Secrets, masked in the dashboard).")
    : builder.AddParameter("anthropic-api-key", secret: true)
        .WithDescription("Anthropic API key (saved to AppHost User Secrets, masked in the dashboard).");

var mcpServer = builder.AddDotnetProject("mcp-server", "../OnRecord.McpServer/OnRecord.McpServer.csproj")
    .WithHttpHealthCheck("/health")
    .WithEnvironment("Knowledge__Path", knowledgePath)
    .WithUrlForEndpoint("http", url =>
    {
        url.Url = "/mcp";
        url.DisplayText = "MCP endpoint";
    });

var chatApi = builder.AddDotnetProject("chat-api", "../OnRecord.ChatApi/OnRecord.ChatApi.csproj")
    .WithHttpHealthCheck("/health")
    .WithEnvironment("Knowledge__Path", knowledgePath)
    .WithEnvironment("Chat__Model__Model", chatModel)
    .WithEnvironment("Chat__Model__ApiKey", chatApiKey)
    .WithUrlForEndpoint("http", url =>
    {
        url.Url = "/swagger";
        url.DisplayText = "Swagger UI";
    });

if (!string.IsNullOrWhiteSpace(chatProvider))
{
    chatApi.WithEnvironment("Chat__Model__Provider", chatProvider);
}

// Dev-only preview of the static site (landing page, chat, resume page), built from the same knowledge folder at
// startup with the chat pointed at chat-api. The two refer to each other's address, so neither waits for the other:
// the overview card and resume page work even while chat-api is still starting or failed for a missing setting.
var sitePreview = builder.AddDotnetProject("site-preview", "../OnRecord.SitePreview/OnRecord.SitePreview.csproj")
    .WithHttpHealthCheck("/health")
    .WithEnvironment("Knowledge__Path", knowledgePath)
    .WithEnvironment("Site__ApiBase", chatApi.GetEndpoint("http"))
    .WithEnvironment("Site__McpUrl", ReferenceExpression.Create($"{mcpServer.GetEndpoint("http")}/mcp"))
    .WithUrlForEndpoint("http", url => url.DisplayText = "Site preview");

// Optional: a site's own templates folder (page templates and site.css), so the preview looks like the real site.
// Set Parameters:site-templates in User Secrets; leave it unset for the default templates. Relative paths resolve from
// the site preview's project folder, like knowledge-path.
var siteTemplates = builder.Configuration["Parameters:site-templates"];
if (!string.IsNullOrWhiteSpace(siteTemplates))
{
    sitePreview.WithEnvironment("Site__Templates", siteTemplates);
}

// The browser calls chat-api from the preview's origin, so allow it there (CORS), as a real site would.
chatApi.WithEnvironment("Chat__AllowedOrigins__0", sitePreview.GetEndpoint("http"));

// The owner's private page for reading the chat log. Its Development settings read the file that chat-api writes, and sign
// in a made-up local user with no password, so it needs no setup and doesn't wait for chat-api.
builder.AddDotnetProject("chat-log", "../OnRecord.ChatLog/OnRecord.ChatLog.csproj")
    .WithHttpHealthCheck("/health")
    .WithUrlForEndpoint("http", url => url.DisplayText = "Chat log");

builder.Build().Run();
