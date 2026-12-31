using System.Text.RegularExpressions;

namespace OnRecord.Application.Chat;

/// <summary>
/// Deterministic fidelity checks on a translated chat reply: emails and URLs (exact identifiers with no linguistic
/// variation) must match in both directions — none dropped, altered, or added. Numbers and wording are left to the
/// isolated translator rather than chasing locale-specific formatting rules in code.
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
            && MatchesMultiset(ExtractUrls(source), ExtractUrls(translated));
    }

    private static List<string> ExtractEmails(string text) =>
        EmailRegex().Matches(text).Select(m => m.Value.ToLowerInvariant()).ToList();

    private static List<string> ExtractUrls(string text) =>
        UrlRegex().Matches(text)
            .Select(m => NormalizeUrl(m.Value.TrimEnd('.', ',', ';', ':', '!', '?', ')', ']')))
            .Where(u => u.Length > 0)
            .ToList();

    /// <summary>
    /// Uses <see cref="Uri"/> to normalize scheme, host, and default port while preserving exact casing in path,
    /// query, and fragment so a translation cannot alter case-sensitive routes or tokens.
    /// </summary>
    private static string NormalizeUrl(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri.AbsoluteUri : url;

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

    [GeneratedRegex(@"https?://[^\s\x00-\x20\x7F-\uFFFF<>""'\)\]]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex UrlRegex();
}
