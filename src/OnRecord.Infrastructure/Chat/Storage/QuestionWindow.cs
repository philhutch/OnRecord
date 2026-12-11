using System.Text.Json;

namespace OnRecord.Infrastructure.Chat.Storage;

/// <summary>
/// When one client asked within the last hour, as a small list a shared store keeps per client key. Same rule as
/// <see cref="InMemoryUsageGuard"/>: a question is admitted when fewer than the limit were asked in the hour before it.
/// </summary>
public sealed class QuestionWindow
{
    public static readonly TimeSpan Length = TimeSpan.FromHours(1);

    private QuestionWindow(List<DateTimeOffset> asked) => Asked = asked;

    public List<DateTimeOffset> Asked { get; }

    public static QuestionWindow Parse(string? json) =>
        new(string.IsNullOrWhiteSpace(json) ? [] : JsonSerializer.Deserialize<List<DateTimeOffset>>(json) ?? []);

    public string ToJson() => JsonSerializer.Serialize(Asked);

    /// <summary>Drops questions older than an hour, then admits and records this one if the limit allows.</summary>
    public bool TryAdmit(DateTimeOffset now, int perHour)
    {
        Asked.RemoveAll(at => now - at >= Length);
        if (Asked.Count >= perHour)
        {
            return false;
        }

        Asked.Add(now);
        return true;
    }

    /// <summary>The time after which this window holds nothing, so the row can be deleted.</summary>
    public DateTimeOffset EmptyAfter => Asked.Count == 0 ? DateTimeOffset.MinValue : Asked.Max() + Length;
}
