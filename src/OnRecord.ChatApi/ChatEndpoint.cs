using System.Security.Cryptography;
using System.Text;
using OnRecord.Application.Chat;

namespace OnRecord.ChatApi;

/// <summary>
/// The body of POST /chat. Leave <see cref="ConversationId"/> out for the first question of a chat.
/// <see cref="Source"/> is an optional link source tag (for example <c>newsletter</c>); the API keeps it with a new
/// conversation only when it is listed in <c>Chat:SourceTags</c>, and drops it otherwise.
/// </summary>
public sealed record ChatRequestBody(string? Message, string? ConversationId, string? Source = null);

/// <summary>The reply to POST /chat. Send <see cref="ConversationId"/> back with the next question.</summary>
public sealed record ChatResponseBody(string? ConversationId, string Answer, IReadOnlyList<string> Suggestions, ChatOutcome Outcome)
{
    /// <summary>The resume roles and projects behind the answer, best first. Empty unless the answer came from the record.</summary>
    public IReadOnlyList<ChatSourceBody> Sources { get; init; } = [];

    /// <summary>BCP-47 language tag of <see cref="Answer"/>.</summary>
    public string? Language { get; init; }
}

/// <summary>
/// One source: <see cref="Kind"/> is <c>project</c> or <c>role</c>, and <see cref="Anchor"/> the id of its section on the
/// resume page, so a front end links to <c>resume/#{anchor}</c>.
/// </summary>
public sealed record ChatSourceBody(string Kind, string Title, string Anchor)
{
    public static ChatSourceBody From(ChatSource source) =>
        new(source.Kind == ChatSourceKind.Project ? "project" : "role", source.Title, source.Anchor);
}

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
        var question = new VisitorQuestion(body?.Message ?? "", conversationId, clientKeys.For(http)) { Source = body?.Source };

        ChatAnswer answer;
        try
        {
            answer = await chat.AskAsync(question, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            loggers.CreateLogger(typeof(ChatEndpoint)).LogError(ex, "The chat model call failed.");
            return Results.Json(
                new ChatResponseBody(conversationId?.Value, UnavailableAnswer, [], ChatOutcome.Unavailable)
                {
                    Language = OnRecord.Domain.Knowledge.LanguageTags.Default,
                },
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        var response = new ChatResponseBody(answer.ConversationId?.Value, answer.Answer, answer.Suggestions, answer.Outcome)
        {
            Sources = answer.Sources.Select(ChatSourceBody.From).ToList(),
            Language = answer.Language,
        };
        return answer.Outcome switch
        {
            ChatOutcome.Rejected => Results.BadRequest(response),
            ChatOutcome.LimitReached => Results.Json(response, statusCode: StatusCodes.Status429TooManyRequests),
            _ => Results.Ok(response),
        };
    }
}

/// <summary>
/// Turns the caller's address into an opaque key for rate limits: an HMAC of the address, so a key can't be turned
/// back into an address without the secret. With <c>Chat:ClientKeySecret</c> set, a visitor keeps the same key across
/// restarts and instances, so durable limits hold; without it the secret is new each time the process starts.
/// </summary>
public sealed class ClientKeys
{
    /// <summary>Shortest accepted <c>Chat:ClientKeySecret</c>.</summary>
    public const int MinSecretLength = 32;

    private readonly byte[] _salt;

    public ClientKeys(string? secret = null)
    {
        if (string.IsNullOrWhiteSpace(secret))
        {
            _salt = RandomNumberGenerator.GetBytes(32);
            IsStable = false;
            return;
        }

        if (secret.Length < MinSecretLength)
        {
            throw new ArgumentException($"Chat:ClientKeySecret must be at least {MinSecretLength} characters.", nameof(secret));
        }

        _salt = Encoding.UTF8.GetBytes(secret);
        IsStable = true;
    }

    /// <summary>True when keys stay the same across restarts.</summary>
    public bool IsStable { get; }

    public string For(HttpContext http)
    {
        ArgumentNullException.ThrowIfNull(http);
        var address = http.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        return Convert.ToHexString(HMACSHA256.HashData(_salt, Encoding.UTF8.GetBytes(address)));
    }
}
