using System.Text.Json;

namespace OnRecord.Infrastructure.Chat.Storage;

/// <summary>
/// When one client asked within the last hour, as a small list a shared store keeps per client key. Same rule as
/// <see cref="InMemoryUsageGuard"/>: a question is admitted when fewer than the limit were asked in the hour before it.
/// Each question has an id, so admitting the same question again (a store re-applying a write that already succeeded)
/// counts it once.
/// </summary>
public sealed class QuestionWindow
{
    public static readonly TimeSpan Length = TimeSpan.FromHours(1);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private QuestionWindow(List<AskedQuestion> asked) => Asked = asked;

    public List<AskedQuestion> Asked { get; }

    public static QuestionWindow Parse(string? json) =>
        new(string.IsNullOrWhiteSpace(json) ? [] : JsonSerializer.Deserialize<List<AskedQuestion>>(json, Json) ?? []);

    public string ToJson() => JsonSerializer.Serialize(Asked, Json);

    /// <summary>
    /// Drops questions older than an hour, then admits and records question <paramref name="id"/> if the limit allows.
    /// A question already recorded is admitted again without counting twice.
    /// </summary>
    public bool TryAdmit(string id, DateTimeOffset now, int perHour)
    {
        ArgumentException.ThrowIfNullOrEmpty(id);
        Asked.RemoveAll(q => now - q.At >= Length);
        if (Asked.Exists(q => q.Id == id))
        {
            return true;
        }

        if (Asked.Count >= perHour)
        {
            return false;
        }

        Asked.Add(new AskedQuestion(id, now));
        return true;
    }

    /// <summary>The time after which this window holds nothing, so the row can be deleted.</summary>
    public DateTimeOffset EmptyAfter => Asked.Count == 0 ? DateTimeOffset.MinValue : Asked.Max(q => q.At) + Length;
}

public sealed record AskedQuestion(string Id, DateTimeOffset At);
