using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace OnRecord.Application.Chat;

/// <summary>
/// Deterministic fidelity checks on a translated chat reply:
/// <list type="bullet">
/// <item>Emails and URLs must match in both directions (none dropped, altered, or added).</item>
/// <item>Every number in the record-language draft must survive (ignoring thousands separators and converting non-ASCII
/// decimal digits).</item>
/// <item>Added numbers fail only when they have three or more digits (catching invented years or figures while
/// allowing valid translations such as "March 2018" -&gt; "2018年3月" and "eight years" -&gt; "8 ans").</item>
/// </list>
/// </summary>
internal static partial class TranslationFidelity
{
    private const int MaxAllowedAddedDigits = 2;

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

        if (!MatchesMultiset(ExtractUrls(source), ExtractUrls(translated)))
        {
            return false;
        }

        return NumbersPreserved(StripEmailsAndUrls(source), StripEmailsAndUrls(translated));
    }

    private static List<string> ExtractEmails(string text) =>
        EmailRegex().Matches(text).Select(m => m.Value.ToLowerInvariant()).ToList();

    private static List<string> ExtractUrls(string text) =>
        UrlRegex().Matches(text)
            .Select(m => NormalizeUrl(m.Value.TrimEnd('.', ',', ';', ':', '!', '?', ')', ']')))
            .Where(u => u.Length > 0)
            .ToList();

    /// <summary>
    /// Lowercases only scheme and host (case-insensitive per RFC 3986), preserving exact casing in path, query, and
    /// fragment so a translation cannot silently alter case-sensitive routes or tokens.
    /// </summary>
    private static string NormalizeUrl(string url)
    {
        var schemeEnd = url.IndexOf("://", StringComparison.Ordinal);
        if (schemeEnd < 0)
        {
            return url;
        }

        var authorityEnd = url.IndexOfAny(['/', '?', '#'], schemeEnd + 3);
        return authorityEnd < 0
            ? url.ToLowerInvariant()
            : url[..authorityEnd].ToLowerInvariant() + url[authorityEnd..];
    }

    private static string StripEmailsAndUrls(string text) =>
        EmailRegex().Replace(UrlRegex().Replace(text, " "), " ");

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

    private static bool NumbersPreserved(string source, string translated)
    {
        var expected = ExtractNumbers(source);
        var actual = ExtractNumbers(translated);

        var remaining = new List<string>(actual);
        foreach (var number in expected)
        {
            var match = remaining.FindIndex(n => string.Equals(n, number, StringComparison.Ordinal));
            if (match < 0)
            {
                return false;
            }

            remaining.RemoveAt(match);
        }

        // Any newly introduced number with 3+ digits (such as an invented year or salary) fails the check.
        return remaining.TrueForAll(n => CountDigits(n) <= MaxAllowedAddedDigits);
    }

    /// <summary>
    /// Extracts normalized numeric tokens from <paramref name="text"/>: converts any Unicode decimal digit to ASCII
    /// '0'-'9', strips thousands separators (comma, dot, or horizontal space followed by exactly 3 digits), normalizes
    /// decimal commas to '.', and strips redundant leading zeros on the integer part ("02" -&gt; "2").
    /// </summary>
    internal static List<string> ExtractNumbers(string text)
    {
        var numbers = new List<string>();
        var i = 0;
        while (i < text.Length)
        {
            if (DigitValue(text[i]) < 0)
            {
                i++;
                continue;
            }

            var digits = new StringBuilder();
            while (i < text.Length && DigitValue(text[i]) is >= 0 and var d)
            {
                digits.Append((char)('0' + d));
                i++;
            }

            // Consume one or more thousands-separated 3-digit groups ("10,000", "10 000", "10.000", "١٠٬٠٠٠",
            // "1,234,567"), or Indian grouping ("1,00,000", "12,34,567"), locking the separator character so a
            // trailing decimal part ("1,000.500" / "1.000,500") stays fractional, and leaving leading zeros ("0.125")
            // and 4+-digit numbers ("2018 500") untouched.
            if (digits.Length <= 3 && digits[0] != '0'
                && i < text.Length && IsThousandsSeparator(text[i]) && HasExactlyThreeDigitsAt(text, i + 1))
            {
                var separator = text[i];
                while (i < text.Length && text[i] == separator && HasExactlyThreeDigitsAt(text, i + 1))
                {
                    i++;
                    for (var k = 0; k < 3; k++)
                    {
                        digits.Append((char)('0' + DigitValue(text[i++])));
                    }
                }
            }
            else if (digits.Length <= 2 && digits[0] != '0' && TryConsumeIndianGrouping(text, ref i, digits))
            {
                // Consumed ",XX,...,XXX".
            }

            // Optional fractional part ("2.5", "2,5", "٩٩٫٩٥") when not followed by another separator.
            var integerPart = StripLeadingZeros(digits.ToString());
            if (i + 1 < text.Length && text[i] is '.' or ',' or '\u066B' && DigitValue(text[i + 1]) >= 0)
            {
                var fraction = new StringBuilder();
                var j = i + 1;
                while (j < text.Length && DigitValue(text[j]) is >= 0 and var fd)
                {
                    fraction.Append((char)('0' + fd));
                    j++;
                }

                i = j;
                numbers.Add($"{integerPart}.{fraction}");
            }
            else
            {
                numbers.Add(integerPart);
            }
        }

        return numbers;
    }

    private static bool TryConsumeIndianGrouping(string text, ref int index, StringBuilder digits)
    {
        var pos = index;
        var twoDigitGroups = 0;
        var buffered = new StringBuilder();

        while (pos + 3 <= text.Length
            && text[pos] == ','
            && DigitValue(text[pos + 1]) is >= 0 and var d1
            && DigitValue(text[pos + 2]) is >= 0 and var d2
            && pos + 3 < text.Length
            && text[pos + 3] == ',')
        {
            buffered.Append((char)('0' + d1));
            buffered.Append((char)('0' + d2));
            pos += 3;
            twoDigitGroups++;
        }

        if (twoDigitGroups == 0 || pos >= text.Length || text[pos] != ',' || !HasExactlyThreeDigitsAt(text, pos + 1))
        {
            return false;
        }

        pos++;
        for (var k = 0; k < 3; k++)
        {
            buffered.Append((char)('0' + DigitValue(text[pos++])));
        }

        digits.Append(buffered);
        index = pos;
        return true;
    }

    private static bool IsThousandsSeparator(char c) => c is ',' or '.' or ' ' or '\u00A0' or '\u202F' or '\u066C';

    private static bool HasExactlyThreeDigitsAt(string text, int start) =>
        start + 3 <= text.Length
        && DigitValue(text[start]) >= 0
        && DigitValue(text[start + 1]) >= 0
        && DigitValue(text[start + 2]) >= 0
        && (start + 3 == text.Length || DigitValue(text[start + 3]) < 0);

    private static int DigitValue(char c) =>
        c is >= '0' and <= '9' ? c - '0' : CharUnicodeInfo.GetDecimalDigitValue(c);

    private static string StripLeadingZeros(string digits)
    {
        var trimmed = digits.TrimStart('0');
        return trimmed.Length == 0 ? "0" : trimmed;
    }

    private static int CountDigits(string normalizedNumber) =>
        normalizedNumber.Count(c => c is >= '0' and <= '9');

    [GeneratedRegex(@"[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}", RegexOptions.CultureInvariant)]
    private static partial Regex EmailRegex();

    [GeneratedRegex(@"https?://[^\s\x00-\x20\x7F-\uFFFF<>""'\)\]]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex UrlRegex();
}
