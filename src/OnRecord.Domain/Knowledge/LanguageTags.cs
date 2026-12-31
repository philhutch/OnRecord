using System.Globalization;

namespace OnRecord.Domain.Knowledge;

/// <summary>
/// Validated BCP-47 language tags backed by .NET's built-in ICU/CLDR <see cref="CultureInfo"/> catalog
/// (<see cref="CultureInfo.GetCultureInfo(string, bool)"/> with <c>predefinedOnly: true</c>).
/// </summary>
public static class LanguageTags
{
    public const string Default = "en";

    /// <summary>
    /// Normalizes a predefined BCP-47 language tag to canonical casing (for example <c>fr_ca</c> to <c>fr-CA</c>).
    /// Returns false when <paramref name="raw"/> is blank or not a predefined CLDR/ICU culture.
    /// </summary>
    public static bool TryNormalize(string? raw, out string normalized)
    {
        if (IsDefaultTag(raw))
        {
            normalized = Default;
            return true;
        }

        if (TryLookup(raw, out var culture))
        {
            normalized = culture.Name;
            return true;
        }

        normalized = "";
        return false;
    }

    /// <summary>
    /// Normalizes a visitor language tag emitted by the model for translation. Predefined tags win; if a real
    /// language carries a valid BCP-47 region subtag (2 ASCII letters or 3 ASCII digits) not in the predefined
    /// catalog, falls back to the nearest predefined prefix. Invented subtags (such as <c>en-pirate</c> or
    /// <c>fr-evil</c>) are rejected.
    /// </summary>
    public static bool TryNormalizeForTranslation(string? raw, out string normalized)
    {
        if (TryNormalize(raw, out normalized))
        {
            return true;
        }

        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        var parts = raw.Trim().Replace('_', '-').Split('-');
        for (var length = parts.Length - 1; length >= 1; length--)
        {
            if (!IsRegionSubtag(parts[length]))
            {
                return false;
            }

            var prefix = string.Join('-', parts, 0, length);
            if (TryNormalize(prefix, out normalized))
            {
                return true;
            }
        }

        normalized = "";
        return false;
    }

    /// <summary>
    /// Whether two tags share the same base language and compatible script: <c>en</c> and <c>en-GB</c> match,
    /// <c>fr</c> and <c>fr-CA</c> match, and <c>zh-Hans</c> and <c>zh-CN</c> match, while <c>zh-Hans</c> and
    /// <c>zh-Hant</c> (or <c>zh-CN</c> and <c>zh-TW</c>) do not.
    /// </summary>
    public static bool SameLanguageAndScript(string? left, string? right)
    {
        if (IsDefaultTag(left) && IsDefaultTag(right))
        {
            return true;
        }

        if (!TryLookup(left, out var a) || !TryLookup(right, out var b))
        {
            return false;
        }

        if (!string.Equals(BaseLanguage(a), BaseLanguage(b), StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var scriptA = ScriptOf(a);
        var scriptB = ScriptOf(b);
        return scriptA is null || scriptB is null || string.Equals(scriptA, scriptB, StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsRightToLeft(string? tag) => !IsDefaultTag(tag) && TryLookup(tag, out var culture) && culture.TextInfo.IsRightToLeft;

    public static string DisplayName(string? tag) =>
        IsDefaultTag(tag) ? "English" : TryLookup(tag, out var culture) ? culture.EnglishName : (tag ?? Default);

    private static bool IsDefaultTag(string? raw) =>
        !string.IsNullOrWhiteSpace(raw) && string.Equals(raw.Trim(), Default, StringComparison.OrdinalIgnoreCase);

    private static bool TryLookup(string? raw, out CultureInfo culture)
    {
        if (!string.IsNullOrWhiteSpace(raw))
        {
            var key = raw.Trim().Replace('_', '-');
            try
            {
                culture = CultureInfo.GetCultureInfo(key, predefinedOnly: true);
                if (culture.Name.Length > 0)
                {
                    return true;
                }
            }
            catch (CultureNotFoundException)
            {
                // Not a predefined CLDR/ICU culture.
            }
        }

        culture = null!;
        return false;
    }

    private static string BaseLanguage(CultureInfo culture)
    {
        var name = culture.Name;
        var dash = name.IndexOf('-');
        return dash < 0 ? name : name[..dash];
    }

    private static string? ScriptOf(CultureInfo culture)
    {
        for (var current = culture; current.Name.Length > 0; current = current.Parent)
        {
            var parts = current.Name.Split('-');
            if (parts.Length >= 2 && parts[1].Length == 4 && parts[1].All(char.IsAsciiLetter))
            {
                return parts[1];
            }
        }

        return null;
    }

    private static bool IsRegionSubtag(string subtag) =>
        (subtag.Length == 2 && subtag.All(char.IsAsciiLetter))
        || (subtag.Length == 3 && subtag.All(char.IsAsciiDigit));
}
