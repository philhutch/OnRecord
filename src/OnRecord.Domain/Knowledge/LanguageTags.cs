namespace OnRecord.Domain.Knowledge;

/// <summary>
/// Validated BCP-47 language tags accepted in <see cref="Profile.Language"/> and for cross-language chat translation.
/// Keeping a fixed allowlist prevents untrusted or invented language strings from reaching translation prompts or caches.
/// </summary>
public static class LanguageTags
{
    public const string Default = "en";

    private sealed record TagInfo(string Canonical, string BaseLanguage, string? Script, string Name, bool RightToLeft = false);

    private static readonly TagInfo[] Supported =
    [
        new("ar", "ar", null, "Arabic", RightToLeft: true),
        new("bg", "bg", null, "Bulgarian"),
        new("bn", "bn", null, "Bengali"),
        new("ca", "ca", null, "Catalan"),
        new("cs", "cs", null, "Czech"),
        new("da", "da", null, "Danish"),
        new("de", "de", null, "German"),
        new("el", "el", null, "Greek"),
        new("en", "en", null, "English"),
        new("en-AU", "en", null, "Australian English"),
        new("en-CA", "en", null, "Canadian English"),
        new("en-GB", "en", null, "British English"),
        new("en-US", "en", null, "American English"),
        new("es", "es", null, "Spanish"),
        new("es-419", "es", null, "Latin American Spanish"),
        new("es-ES", "es", null, "European Spanish"),
        new("es-MX", "es", null, "Mexican Spanish"),
        new("et", "et", null, "Estonian"),
        new("fa", "fa", null, "Persian", RightToLeft: true),
        new("fi", "fi", null, "Finnish"),
        new("fr", "fr", null, "French"),
        new("fr-CA", "fr", null, "Canadian French"),
        new("fr-FR", "fr", null, "European French"),
        new("he", "he", null, "Hebrew", RightToLeft: true),
        new("hi", "hi", null, "Hindi"),
        new("hr", "hr", null, "Croatian"),
        new("hu", "hu", null, "Hungarian"),
        new("id", "id", null, "Indonesian"),
        new("it", "it", null, "Italian"),
        new("ja", "ja", null, "Japanese"),
        new("ko", "ko", null, "Korean"),
        new("lt", "lt", null, "Lithuanian"),
        new("lv", "lv", null, "Latvian"),
        new("ms", "ms", null, "Malay"),
        new("nb", "nb", null, "Norwegian Bokmal"),
        new("nl", "nl", null, "Dutch"),
        new("no", "no", null, "Norwegian"),
        new("pl", "pl", null, "Polish"),
        new("pt", "pt", null, "Portuguese"),
        new("pt-BR", "pt", null, "Brazilian Portuguese"),
        new("pt-PT", "pt", null, "European Portuguese"),
        new("ro", "ro", null, "Romanian"),
        new("ru", "ru", null, "Russian"),
        new("sk", "sk", null, "Slovak"),
        new("sl", "sl", null, "Slovenian"),
        new("sr", "sr", null, "Serbian"),
        new("sv", "sv", null, "Swedish"),
        new("th", "th", null, "Thai"),
        new("tr", "tr", null, "Turkish"),
        new("uk", "uk", null, "Ukrainian"),
        new("ur", "ur", null, "Urdu", RightToLeft: true),
        new("vi", "vi", null, "Vietnamese"),
        new("zh", "zh", null, "Chinese"),
        new("zh-Hans", "zh", "Hans", "Simplified Chinese"),
        new("zh-Hant", "zh", "Hant", "Traditional Chinese"),
        new("zh-CN", "zh", "Hans", "Simplified Chinese"),
        new("zh-TW", "zh", "Hant", "Traditional Chinese"),
        new("zh-HK", "zh", "Hant", "Traditional Chinese"),
    ];

    private static readonly Dictionary<string, TagInfo> ByTag =
        Supported.ToDictionary(t => t.Canonical, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Normalizes a supported tag to canonical BCP-47 casing (for example <c>fr_ca</c> to <c>fr-CA</c>).
    /// Returns false when <paramref name="raw"/> is blank or outside the allowlist.
    /// </summary>
    public static bool TryNormalize(string? raw, out string normalized)
    {
        if (!string.IsNullOrWhiteSpace(raw))
        {
            var key = raw.Trim().Replace('_', '-');
            if (ByTag.TryGetValue(key, out var info))
            {
                normalized = info.Canonical;
                return true;
            }
        }

        normalized = "";
        return false;
    }

    /// <summary>
    /// Normalizes a visitor language tag emitted by the model for translation. Exact matches win; when a supported
    /// language carries a valid BCP-47 region or script subtag not listed explicitly (such as <c>de-DE</c>,
    /// <c>ja-JP</c>, or <c>zh-Hant-TW</c>), falls back to the nearest supported prefix (<c>de</c>, <c>ja</c>,
    /// <c>zh-Hant</c>). Invented subtags (such as <c>en-pirate</c>) are still rejected.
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
            if (!IsValidTrailingSubtag(parts[length]))
            {
                return false;
            }

            var prefix = string.Join('-', parts, 0, length);
            if (ByTag.TryGetValue(prefix, out var info))
            {
                normalized = info.Canonical;
                return true;
            }
        }

        normalized = "";
        return false;
    }

    private static bool IsValidTrailingSubtag(string subtag) =>
        (subtag.Length == 2 && subtag.All(char.IsAsciiLetter))
        || (subtag.Length == 3 && subtag.All(char.IsAsciiDigit));

    /// <summary>
    /// Whether two tags share the same base language and compatible script: <c>en</c> and <c>en-GB</c> match,
    /// <c>fr</c> and <c>fr-CA</c> match, and <c>zh-Hans</c> and <c>zh-CN</c> match, while <c>zh-Hans</c> and
    /// <c>zh-Hant</c> do not.
    /// </summary>
    public static bool SameLanguageAndScript(string? left, string? right)
    {
        if (!TryLookup(left, out var a) || !TryLookup(right, out var b))
        {
            return false;
        }

        if (!string.Equals(a.BaseLanguage, b.BaseLanguage, StringComparison.Ordinal))
        {
            return false;
        }

        return a.Script is null || b.Script is null || string.Equals(a.Script, b.Script, StringComparison.Ordinal);
    }

    public static bool IsRightToLeft(string? tag) => TryLookup(tag, out var info) && info.RightToLeft;

    public static string DisplayName(string? tag) =>
        TryLookup(tag, out var info) ? info.Name : (tag ?? Default);

    private static bool TryLookup(string? raw, out TagInfo info)
    {
        if (!string.IsNullOrWhiteSpace(raw))
        {
            var key = raw.Trim().Replace('_', '-');
            if (ByTag.TryGetValue(key, out info!))
            {
                return true;
            }
        }

        info = null!;
        return false;
    }
}
