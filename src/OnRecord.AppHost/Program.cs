using Microsoft.Extensions.Configuration;

// Optional dev-time orchestrator for local F5 / dotnet run.
// Neither OnRecord.ChatApi nor OnRecord.McpServer depends on this project at runtime or in production.
var builder = DistributedApplication.CreateBuilder(args);

var knowledgePath = builder.AddParameter("knowledge-path")
    .WithDescription("Path to the knowledge folder (defaults to examples/jordan-sample).");
var chatModel = builder.AddParameter("chat-model")
    .WithDescription("Claude model id for OnRecord.ChatApi (for example, claude-opus-5-5).");
var anthropicApiKey = builder.AddParameter("anthropic-api-key", secret: true)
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
    .WithEnvironment("Chat__Model__ApiKey", anthropicApiKey)
    .WithUrlForEndpoint("http", url =>
    {
        url.Url = "/swagger";
        url.DisplayText = "Swagger UI";
    });

// Opt-in local Azure Storage emulator (Azurite) for exercising Table Storage adapters without requiring Docker by default.
if (builder.Configuration.GetValue("OnRecord:UseAzurite", false))
{
    var tables = builder.AddAzureStorage("storage")
        .RunAsEmulator()
        .AddTables("tables");

    chatApi
        .WithReference(tables)
        .WaitFor(tables);
}

builder.Build().Run();
