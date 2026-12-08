using System.Text.Json;
using OnRecord.Application.Tools;

namespace OnRecord.McpServer;

/// <summary>How tool results are written. Shared with the chat API through <see cref="RecordJson"/>.</summary>
public static class ToolJson
{
    public static JsonSerializerOptions Options => RecordJson.Options;
}
