using OnRecord.Application.Chat;
using OnRecord.Application.Ports;

namespace OnRecord.ChatLog;

/// <summary><c>GET /api/chats</c>: every chat that is still kept, newest first, for the page to show and search.</summary>
public static class Chats
{
    public static void MapChats(this WebApplication app, LogSource log)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(log);
        app.MapGet("/api/chats", async (HttpContext context, IConversationReader reader, TimeProvider time, ILoggerFactory logs) =>
        {
            try
            {
                var chats = await reader.ListAsync(time.GetUtcNow() - log.Retention, context.RequestAborted);
                return Results.Ok(new ChatList(context.User.Identity?.Name, log.Retention.Days, [.. chats.Select(Chat.From)]));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // An error, never an empty list: the owner has to see that the app can't read the log.
                logs.CreateLogger("OnRecord.ChatLog.Chats").LogError(ex, "The chat log can't be read.");
                return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
            }
        });
    }

    private sealed record ChatList(string? Reader, int RetentionDays, IReadOnlyList<Chat> Chats);

    private sealed record Chat(string Id, DateTimeOffset StartedAt, string? Source, IReadOnlyList<Turn> Turns)
    {
        public static Chat From(Conversation conversation) =>
            new(conversation.Id.Value, conversation.StartedAt, conversation.Source?.Value, [.. conversation.Turns.Select(Turn.From)]);
    }

    /// <param name="Draft">The answer in the record's language, when <paramref name="Answer"/> is a translation of it.</param>
    private sealed record Turn(
        DateTimeOffset At, string Question, string Answer, string? Draft, IReadOnlyList<string> Lookups, bool JobPosting, bool Unanswered)
    {
        public static Turn From(ConversationTurn turn) => new(
            turn.At, turn.Question, turn.Answer, turn.RecordDraft, turn.ToolsCalled, turn.IsJobPosting, turn.ReplyKind == ChatReplyKind.Unknown);
    }
}
