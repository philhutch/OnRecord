using System.Text;
using System.Text.RegularExpressions;

namespace OnRecord.Infrastructure.Site;

/// <summary>
/// A page template with <c>{{token}}</c> placeholders. Every placeholder must be one the builder knows, so a typo in a
/// site's own template fails the build instead of showing "{{nmae}}" to visitors. Values are inserted as given: the
/// builder encodes text before it gets here.
/// </summary>
public static partial class SiteTemplate
{
    public static string Fill(string template, string templateName, IReadOnlyDictionary<string, string> values)
    {
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(values);

        var unknown = Placeholder().Matches(template)
            .Select(m => m.Groups[1].Value)
            .Where(token => !values.ContainsKey(token))
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (unknown.Count > 0)
        {
            throw new SiteBuildException(
                $"Template '{templateName}' uses unknown placeholders: {string.Join(", ", unknown.Select(t => "{{" + t + "}}"))}. "
                + $"Known: {string.Join(", ", values.Keys.Order(StringComparer.Ordinal).Select(t => "{{" + t + "}}"))}.");
        }

        // One pass, so a value that happens to contain "{{content}}" is never expanded again.
        var result = new StringBuilder(template.Length);
        var last = 0;
        foreach (Match match in Placeholder().Matches(template))
        {
            result.Append(template, last, match.Index - last).Append(values[match.Groups[1].Value]);
            last = match.Index + match.Length;
        }

        return result.Append(template, last, template.Length - last).ToString();
    }

    [GeneratedRegex(@"\{\{\s*([A-Za-z][A-Za-z0-9]*)\s*\}\}")]
    private static partial Regex Placeholder();
}

/// <summary>The site could not be built, for a reason other than the knowledge folder itself.</summary>
public sealed class SiteBuildException(string message) : Exception(message);
