using System.Text.RegularExpressions;

namespace OnRecord.Application.Chat;

/// <summary>
/// Masks email addresses and phone numbers before a turn is logged. Other identifying text a visitor types, such
/// as a name or an employer, is not detected and stays in the log for its retention period.
/// </summary>
public static partial class TranscriptRedactor
{
    public const string Email = "[email]";
    public const string Phone = "[phone]";

    public static string Redact(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        text = EmailPattern().Replace(text, Email);
        return PhonePattern().Replace(text, m => Digits(m.Value) >= 7 && !IsoDate().IsMatch(m.Value) && !YearRange().IsMatch(m.Value) ? Phone : m.Value);
    }

    private static int Digits(string value) => value.Count(char.IsAsciiDigit);

    [GeneratedRegex(@"[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 200)]
    private static partial Regex EmailPattern();

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 200)]
    private static partial Regex IsoDate();

    [GeneratedRegex(@"^(19|20)\d{2}\s*[-–]\s*(19|20)\d{2}$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 200)]
    private static partial Regex YearRange();

    // Seven or more digits with optional +, spaces, dots, dashes or brackets between them. Years and short figures
    // ("2018", "100+ clients") have too few digits, and ISO dates and year ranges ("2020-2025") are left alone.
    [GeneratedRegex(@"\+?\(?\d[\d\s().\-]{5,}\d", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 200)]
    private static partial Regex PhonePattern();
}
