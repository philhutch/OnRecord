using System.Text.RegularExpressions;

namespace OnRecord.Application.Chat;

/// <summary>
/// Deterministic fidelity checks on a translated chat reply: emails and URLs (exact identifiers with no linguistic
/// variation) must match in both directions — none dropped, altered, or added. Numbers, dates, and wording stay with
/// the isolated translator (and are measured in live evals) rather than chasing locale-specific formatting in code.
/// </summary>
internal static partial class TranslationFidelity
{
    public static bool IsPreserved(string source, string translated)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(translated);

        if (string.IsNullOrWhiteSpace(translated))
        {
            return false;
        }

        return MatchesMultiset(ExtractEmails(source), ExtractEmails(translated))
            && UrlsPreserved(source, translated);
    }

    private static List<string> ExtractEmails(string text) =>
        EmailRegex().Matches(text).Select(m => m.Value.ToLowerInvariant()).ToList();

    /// <summary>
    /// Anchors URL verification on the URLs extracted from <paramref name="source"/> so we never have to guess where a
    /// URL ends inside CJK prose, while preserving non-ASCII URL paths and rejecting altered, extended, or added URLs.
    /// </summary>
    private static bool UrlsPreserved(string source, string translated)
    {
        var sourceUrls = UrlRegex().Matches(source)
            .Select(m => TrimTrailingUrlPunctuation(m.Value))
            .Where(u => u.Length > 0)
            .OrderByDescending(u => u.Length);

        var remaining = translated;
        foreach (var url in sourceUrls)
        {
            if (!TryRemoveUrlOccurrence(remaining, url, out remaining))
            {
                return false;
            }
        }

        return !remaining.Contains("http://", StringComparison.OrdinalIgnoreCase)
            && !remaining.Contains("https://", StringComparison.OrdinalIgnoreCase);
    }

    private static string TrimTrailingUrlPunctuation(string value)
    {
        var end = value.Length;
        while (end > 0 && char.IsPunctuation(value[end - 1]) && !IsDirectUrlChar(value[end - 1]))
        {
            end--;
        }

        return value[..end];
    }

    private static bool TryRemoveUrlOccurrence(string text, string sourceUrl, out string updated)
    {
        var schemeEnd = sourceUrl.IndexOf("://", StringComparison.Ordinal);
        if (schemeEnd < 0)
        {
            updated = text;
            return false;
        }

        var authorityEnd = sourceUrl.IndexOfAny(['/', '?', '#'], schemeEnd + 3);
        var authority = authorityEnd < 0 ? sourceUrl : sourceUrl[..authorityEnd];
        var rest = authorityEnd < 0 ? "" : sourceUrl[authorityEnd..];

        var searchFrom = 0;
        while (searchFrom < text.Length)
        {
            var index = text.IndexOf(authority, searchFrom, StringComparison.OrdinalIgnoreCase);
            if (index < 0)
            {
                break;
            }

            var afterAuthority = index + authority.Length;
            var matchEnd = rest.Length > 0
                ? afterAuthority + rest.Length <= text.Length
                    && string.Compare(text, afterAuthority, rest, 0, rest.Length, StringComparison.Ordinal) == 0
                    ? afterAuthority + rest.Length
                    : -1
                : afterAuthority < text.Length && text[afterAuthority] == '/'
                    ? afterAuthority + 1
                    : afterAuthority;

            if (matchEnd >= 0 && !IsUrlContinuation(text, matchEnd))
            {
                updated = string.Concat(text.AsSpan(0, index), " ", text.AsSpan(matchEnd));
                return true;
            }

            searchFrom = index + 1;
        }

        updated = text;
        return false;
    }

    /// <summary>
    /// True when the character at <paramref name="index"/> extends an ASCII URL (for example <c>:8443</c>,
    /// <c>;other</c>, <c>/workshop</c>, <c>?x=1</c>, or <c>.html</c>), while allowing trailing sentence punctuation
    /// (such as <c>!</c>, <c>?</c>, <c>'</c>, <c>.</c>) and adjacent non-ASCII prose.
    /// </summary>
    private static bool IsUrlContinuation(string text, int index)
    {
        if (index >= text.Length)
        {
            return false;
        }

        var c = text[index];
        if (IsDirectUrlChar(c))
        {
            return true;
        }

        return c is '.' or ',' or ':' or ';' or '!' or '?'
            && index + 1 < text.Length
            && IsDirectUrlChar(text[index + 1]);
    }

    private static bool IsDirectUrlChar(char c) =>
        char.IsAsciiLetterOrDigit(c) || c is '/' or '_' or '~' or '%' or '&' or '#' or '=' or '-' or '+' or '@' or '$' or '*';

    private static bool MatchesMultiset(List<string> left, List<string> right)
    {
        if (left.Count != right.Count)
        {
            return false;
        }

        left.Sort(StringComparer.Ordinal);
        right.Sort(StringComparer.Ordinal);
        for (var i = 0; i < left.Count; i++)
        {
            if (!string.Equals(left[i], right[i], StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    [GeneratedRegex(@"[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}", RegexOptions.CultureInvariant)]
    private static partial Regex EmailRegex();

    [GeneratedRegex(@"https?://[^\s<>""'\)\]]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex UrlRegex();
}
