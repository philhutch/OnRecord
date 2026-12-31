using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace OnRecord.Application.Chat;

/// <summary>
/// Deterministic fidelity checks on a translated chat reply:
/// <list type="bullet">
/// <item>Emails must match in both directions (none dropped, altered, or added).</item>
/// <item>Every URL in the draft must appear verbatim in the translation (scheme/host case-insensitive, path/query
/// exact case, handling both non-ASCII URL paths and adjacent CJK text) and no extra URLs may be added.</item>
/// <item>Every four-digit year (1900–2099) must match in both directions after converting Unicode decimal digits to
/// ASCII, while other number formatting stays with the isolated translator.</item>
/// </list>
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

        if (!MatchesMultiset(ExtractEmails(source), ExtractEmails(translated)))
        {
            return false;
        }

        if (!TryMatchAndStripUrls(source, translated, out var sourceWithoutUrls, out var translatedWithoutUrls))
        {
            return false;
        }

        var sourceYears = ExtractYears(EmailRegex().Replace(sourceWithoutUrls, " "));
        var translatedYears = ExtractYears(EmailRegex().Replace(translatedWithoutUrls, " "));
        return MatchesMultiset(sourceYears, translatedYears);
    }

    private static List<string> ExtractEmails(string text) =>
        EmailRegex().Matches(text).Select(m => m.Value.ToLowerInvariant()).ToList();

    /// <summary>
    /// Anchors URL verification on the URLs extracted from <paramref name="source"/> so we never have to guess where a
    /// URL ends inside CJK prose, while still preserving non-ASCII paths and rejecting altered or added URLs.
    /// </summary>
    private static bool TryMatchAndStripUrls(
        string source, string translated, out string sourceWithoutUrls, out string translatedWithoutUrls)
    {
        var sourceUrls = UrlRegex().Matches(source)
            .Select(m => m.Value.TrimEnd('.', ',', ';', ':', '!', '?', ')', ']'))
            .Where(u => u.Length > 0)
            .OrderByDescending(u => u.Length)
            .ToList();

        sourceWithoutUrls = UrlRegex().Replace(source, " ");
        var remaining = translated;

        foreach (var url in sourceUrls)
        {
            if (!TryRemoveUrlOccurrence(remaining, url, out remaining))
            {
                translatedWithoutUrls = "";
                return false;
            }
        }

        if (remaining.Contains("http://", StringComparison.OrdinalIgnoreCase)
            || remaining.Contains("https://", StringComparison.OrdinalIgnoreCase))
        {
            translatedWithoutUrls = "";
            return false;
        }

        translatedWithoutUrls = remaining;
        return true;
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
            var matchEnd = -1;
            if (rest.Length > 0)
            {
                if (afterAuthority + rest.Length <= text.Length
                    && string.Compare(text, afterAuthority, rest, 0, rest.Length, StringComparison.Ordinal) == 0)
                {
                    matchEnd = afterAuthority + rest.Length;
                }
            }
            else
            {
                // Root URL without path ("https://example.com") also matches "https://example.com/".
                matchEnd = afterAuthority < text.Length && text[afterAuthority] == '/'
                    ? afterAuthority + 1
                    : afterAuthority;
            }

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
    /// True when the character at <paramref name="index"/> extends an ASCII URL (for example <c>/work</c> inside
    /// <c>/workshop</c> or <c>/work.html</c>), while allowing trailing sentence punctuation (<c>.</c>) and adjacent CJK
    /// prose (<c>をご覧ください</c>, <c>。</c>).
    /// </summary>
    private static bool IsUrlContinuation(string text, int index)
    {
        if (index >= text.Length)
        {
            return false;
        }

        var c = text[index];
        if (char.IsAsciiLetterOrDigit(c) || c is '/' or '_' or '~' or '%' or '?' or '&' or '#' or '=' or '-' or '+')
        {
            return true;
        }

        return c == '.' && index + 1 < text.Length && char.IsAsciiLetterOrDigit(text[index + 1]);
    }

    private static List<string> ExtractYears(string text)
    {
        var years = new List<string>();
        var digits = new StringBuilder(4);
        var i = 0;
        while (i < text.Length)
        {
            if (DigitValue(text[i]) < 0)
            {
                i++;
                continue;
            }

            digits.Clear();
            while (i < text.Length && DigitValue(text[i]) is >= 0 and var d)
            {
                digits.Append((char)('0' + d));
                i++;
            }

            if (digits.Length == 4)
            {
                var candidate = digits.ToString();
                if (int.TryParse(candidate, NumberStyles.None, CultureInfo.InvariantCulture, out var year)
                    && year is >= 1900 and <= 2099)
                {
                    years.Add(candidate);
                }
            }
        }

        return years;
    }

    private static int DigitValue(char c) =>
        c is >= '0' and <= '9' ? c - '0' : CharUnicodeInfo.GetDecimalDigitValue(c);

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
