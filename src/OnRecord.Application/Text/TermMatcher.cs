namespace OnRecord.Application.Text;

/// <summary>
/// Case-insensitive whole-term matching that copes with terms such as "C#" and ".NET",
/// where regular-expression word boundaries don't work.
/// </summary>
public static class TermMatcher
{
    public static bool ContainsTerm(string text, string term)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (string.IsNullOrWhiteSpace(term))
        {
            return false;
        }

        term = term.Trim();
        var index = text.IndexOf(term, StringComparison.OrdinalIgnoreCase);
        while (index >= 0)
        {
            var end = index + term.Length;
            var startsCleanly = index == 0 || !char.IsLetterOrDigit(text[index - 1]);
            var endsCleanly = end == text.Length || !char.IsLetterOrDigit(text[end]);
            if (startsCleanly && endsCleanly)
            {
                return true;
            }

            index = text.IndexOf(term, index + 1, StringComparison.OrdinalIgnoreCase);
        }

        return false;
    }
}
