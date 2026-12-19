using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;

namespace OnRecord.Application.Chat;

/// <summary>
/// A short label for where a chat started, such as <c>newsletter</c> from <c>/ask?from=newsletter</c>. Only lowercase
/// letters, digits and hyphens, at most <see cref="MaxLength"/> characters, so it can never carry free text. The site
/// owner lists the tags they accept in <see cref="ChatOptions.SourceTags"/>; any other tag is dropped, never stored.
/// </summary>
public readonly partial record struct SourceTag
{
    public const int MaxLength = 24;

    private SourceTag(string value) => Value = value;

    public string Value { get; }

    /// <summary>Accepts <c>^[a-z0-9-]{1,24}$</c>, ignoring case and surrounding spaces. The tag is kept in lowercase.</summary>
    public static bool TryParse(string? text, [NotNullWhen(true)] out SourceTag? tag)
    {
        tag = null;
        var trimmed = text?.Trim().ToLowerInvariant();
        if (trimmed is null || !Shape().IsMatch(trimmed))
        {
            return false;
        }

        tag = new SourceTag(trimmed);
        return true;
    }

    public override string ToString() => Value;

    [GeneratedRegex("^[a-z0-9-]{1,24}$", RegexOptions.CultureInvariant)]
    private static partial Regex Shape();
}
