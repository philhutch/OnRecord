using System.Text;
using OnRecord.Domain.Knowledge;

namespace OnRecord.LocalAi;

/// <summary>
/// Builds passages from a <see cref="KnowledgeBase"/> using actual tokenizer token budgets when a counter is provided,
/// so long passages (including long skill lists) are split cleanly with overlap instead of being silently truncated
/// at an encoder's token limit.
/// </summary>
internal static class PassageBuilder
{
    /// <summary>Default token budget leaving headroom for <c>[CLS]</c> and <c>[SEP]</c> inside MiniLM's 128-token cap.</summary>
    public const int DefaultMaxTokens = 120;
    public const int DefaultOverlapTokens = 20;

    /// <summary>
    /// Plain passages matching the #137 baseline layout (title + paragraph/bullet, no repeated employer/skill prefix),
    /// with token-budget-safe splitting for long passages.
    /// </summary>
    public static RecordPassage[] BuildPlainPassages(
        KnowledgeBase record,
        Func<string, int>? countTokens = null,
        int maxTokens = DefaultMaxTokens,
        int overlapTokens = DefaultOverlapTokens)
    {
        var counter = countTokens ?? ApproximateTokens;
        var list = new List<RecordPassage>();

        foreach (var skill in record.Skills)
        {
            var text = $"{skill.Category}: {string.Join(", ", skill.Names)}. {skill.Note}".Trim();
            foreach (var slice in SplitByTokenBudget("", text, counter, maxTokens, overlapTokens))
            {
                list.Add(new(LeadKind.Skill, skill.Name, slice));
            }
        }

        foreach (var role in record.Roles)
        {
            var text = $"{role.Title}, {role.Employer}. {role.Summary}";
            foreach (var slice in SplitByTokenBudget("", text, counter, maxTokens, overlapTokens))
            {
                list.Add(new(LeadKind.Role, role.Id, slice));
            }
        }

        foreach (var project in record.Projects)
        {
            foreach (var slice in SplitByTokenBudget($"{project.Title}. ", project.Summary, counter, maxTokens, overlapTokens))
            {
                list.Add(new(LeadKind.Project, project.Id, slice));
            }

            var body = project.Story.ReplaceLineEndings("\n");
            foreach (var item in body.Split(["\n\n", "\n- "], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                         .Where(item => !item.StartsWith('#')))
            {
                foreach (var slice in SplitByTokenBudget($"{project.Title}. ", item.TrimStart('-', ' '), counter, maxTokens, overlapTokens))
                {
                    list.Add(new(LeadKind.Project, project.Id, slice));
                }
            }
        }

        return [.. list];
    }

    /// <summary>
    /// Contextual passages prepending role, employer, and skill metadata (kept for ablation comparison against plain passages).
    /// Uses actual token counts so a project with many skills never overflows MiniLM's 128-token limit.
    /// </summary>
    public static RecordPassage[] BuildContextualPassages(
        KnowledgeBase record,
        Func<string, int>? countTokens = null,
        int maxTokens = DefaultMaxTokens,
        int overlapTokens = DefaultOverlapTokens)
    {
        var counter = countTokens ?? ApproximateTokens;
        var rolesById = record.Roles.ToDictionary(r => r.Id, StringComparer.Ordinal);
        var list = new List<RecordPassage>();

        foreach (var skill in record.Skills)
        {
            var aliases = skill.Aliases.Count > 0 ? $" Also known as: {string.Join(", ", skill.Aliases)}." : "";
            var note = string.IsNullOrWhiteSpace(skill.Note) ? "" : $" {skill.Note.Trim()}";
            var text = $"Skill: {skill.Name} ({skill.Category}).{aliases}{note}";
            foreach (var slice in SplitByTokenBudget("", text, counter, maxTokens, overlapTokens))
            {
                list.Add(new(LeadKind.Skill, skill.Name, slice));
            }
        }

        foreach (var role in record.Roles)
        {
            var period = role.End is { } end ? $"{role.Start} to {end}" : $"{role.Start} to present";
            var text = $"Role: {role.Title} at {role.Employer} ({period}). {role.Summary}";
            foreach (var slice in SplitByTokenBudget("", text, counter, maxTokens, overlapTokens))
            {
                list.Add(new(LeadKind.Role, role.Id, slice));
            }
        }

        foreach (var project in record.Projects)
        {
            var roleContext = rolesById.TryGetValue(project.RoleId, out var role)
                ? $"{role.Title} at {role.Employer}"
                : project.RoleId;
            var skills = project.Skills.Count > 0 ? $"; skills: {string.Join(", ", project.Skills)}" : "";
            var header = $"Project: {project.Title} ({roleContext}{skills}). ";

            // Cap prefix to at most half the token budget so a long skill list cannot starve the body text.
            if (counter(header) > maxTokens / 2)
            {
                header = $"Project: {project.Title} ({roleContext}). ";
            }

            foreach (var slice in SplitByTokenBudget(header, project.Summary, counter, maxTokens, overlapTokens))
            {
                list.Add(new(LeadKind.Project, project.Id, slice));
            }

            var body = project.Story.ReplaceLineEndings("\n");
            var currentParagraph = new StringBuilder();

            void FlushParagraph()
            {
                var raw = currentParagraph.ToString().Trim();
                currentParagraph.Clear();
                if (raw.Length == 0)
                {
                    return;
                }

                foreach (var slice in SplitByTokenBudget(header, raw, counter, maxTokens, overlapTokens))
                {
                    list.Add(new(LeadKind.Project, project.Id, slice));
                }
            }

            foreach (var rawLine in body.Split('\n'))
            {
                var line = rawLine.Trim();
                if (line.Length == 0 || line.StartsWith('#'))
                {
                    FlushParagraph();
                    continue;
                }

                if (line.StartsWith("- ", StringComparison.Ordinal) || line.StartsWith("* ", StringComparison.Ordinal))
                {
                    FlushParagraph();
                    currentParagraph.Append(line[2..].Trim());
                    FlushParagraph();
                    continue;
                }

                if (currentParagraph.Length > 0)
                {
                    currentParagraph.Append(' ');
                }

                currentParagraph.Append(line);
            }

            FlushParagraph();
        }

        return [.. list];
    }

    internal static IEnumerable<string> SplitByTokenBudget(
        string prefix,
        string body,
        Func<string, int> countTokens,
        int maxTokens,
        int overlapTokens)
    {
        var words = body.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0)
        {
            yield break;
        }

        var full = prefix + string.Join(' ', words);
        if (countTokens(full) <= maxTokens)
        {
            yield return full;
            yield break;
        }

        int start = 0;
        while (start < words.Length)
        {
            int end = start + 1;
            while (end < words.Length)
            {
                var candidate = prefix + string.Join(' ', words, start, end - start + 1);
                if (countTokens(candidate) > maxTokens)
                {
                    break;
                }

                end++;
            }

            yield return prefix + string.Join(' ', words, start, end - start);
            if (end >= words.Length)
            {
                break;
            }

            // Walk backward from `end` until overlap tokens are covered, guaranteeing forward progress.
            int nextStart = end;
            int overlapCount = 0;
            while (nextStart > start + 1 && overlapCount < overlapTokens)
            {
                nextStart--;
                overlapCount += Math.Max(1, countTokens(words[nextStart]));
            }

            start = Math.Max(start + 1, nextStart);
        }
    }

    /// <summary>Conservative offline fallback when no BERT tokenizer is loaded (~1.5 subword tokens per word).</summary>
    internal static int ApproximateTokens(string text)
    {
        int total = 0;
        foreach (var word in text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            total += Math.Max(1, (word.Length + 3) / 4);
        }

        return total;
    }
}
