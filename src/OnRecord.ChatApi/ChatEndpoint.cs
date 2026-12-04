using System.Security.Cryptography;
using System.Text;
using OnRecord.Application.Chat;

namespace OnRecord.ChatApi;

/// <summary>The body of POST /chat. Leave <see cref="ConversationId"/> out for the first question of a chat.</summary>
public sealed record ChatRequestBody(string? Message, string? ConversationId);

/// <summary>The reply to POST /chat. Send <see cref="ConversationId"/> back with the next question.</summary>
public sealed record ChatResponseBody(string? ConversationId, string Answer, IReadOnlyList<string> Suggestions, ChatOutcome Outcome);

public static class ChatEndpoint
{
    public const string UnavailableAnswer = "The chatbot can't answer right now. Please try again in a few minutes.";

    public static async Task<IResult> HandleAsync(
        ChatRequestBody? body,
        HttpContext http,
        AnswerVisitorQuestion chat,
        ClientKeys clientKeys,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        // An id that doesn't parse starts a new chat; it never reaches the log.
        ConversationId.TryParse(body?.ConversationId, out var conversationId);
        var question = new VisitorQuestion(body?.Message ?? "", conversationId, clientKeys.For(http));

        ChatAnswer answer;
        try
        {
            answer = await chat.AskAsync(question, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            loggers.CreateLogger(typeof(ChatEndpoint)).LogError(ex, "The chat model call failed.");
            return Results.Json(
                new ChatResponseBody(conversationId?.Value, UnavailableAnswer, [], ChatOutcome.Unavailable),
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        var response = new ChatResponseBody(answer.ConversationId?.Value, answer.Answer, answer.Suggestions, answer.Outcome);
        return answer.Outcome switch
        {
            ChatOutcome.Rejected => Results.BadRequest(response),
            ChatOutcome.LimitReached => Results.Json(response, statusCode: StatusCodes.Status429TooManyRequests),
            _ => Results.Ok(response),
        };
    }
}

/// <summary>
/// Turns the caller's address into an opaque key for rate limits. The salt is new each time the process starts,
/// so keys can't be matched to addresses or across restarts.
/// </summary>
public sealed class ClientKeys
{
    private readonly byte[] _salt = RandomNumberGenerator.GetBytes(32);

    public string For(HttpContext http)
    {
        ArgumentNullException.ThrowIfNull(http);
        var address = http.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        return Convert.ToHexString(HMACSHA256.HashData(_salt, Encoding.UTF8.GetBytes(address)));
    }
}
