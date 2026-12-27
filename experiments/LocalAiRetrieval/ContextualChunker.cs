using System.Text;
using OnRecord.Domain.Knowledge;

namespace OnRecord.LocalAi;

/// <summary>
/// Builds context-enriched, token-budget-safe passages from a <see cref="KnowledgeBase"/>.
/// Prepends role, employer, and skill context to each project paragraph/bullet and splits long passages with
/// overlap so local encoders never crash or silently truncate long real-world stories.
/// </summary>
internal static class ContextualChunker
{
    public const int DefaultMaxWordsPerChunk = 80;
    public const int DefaultOverlapWords = 16;

    /// <summary>
    /// Codex-style raw passages (kept as a control so we can measure contextual chunking independently).
    /// </summary>
    public static RecordPassage[] BuildCodexPassages(KnowledgeBase record)
    {
        var list = new List<RecordPassage>();
        foreach (var skill in record.Skills)
        {
            list.Add(new(LeadKind.Skill, skill.Name,
                $"{skill.Category}: {string.Join(", ", skill.Names)}. {skill.Note}".Trim()));
        }

        foreach (var role in record.Roles)
        {
            list.Add(new(LeadKind.Role, role.Id, $"{role.Title}, {role.Employer}. {role.Summary}"));
        }

        foreach (var project in record.Projects)
        {
            list.Add(new(LeadKind.Project, project.Id, $"{project.Title}. {project.Summary}"));
            var body = project.Story.ReplaceLineEndings("\n");
            foreach (var item in body.Split(["\n\n", "\n- "], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                         .Where(item => !item.StartsWith('#')))
            {
                list.Add(new(LeadKind.Project, project.Id, $"{project.Title}. {item.TrimStart('-', ' ')}"));
            }
        }

        return [.. list];
    }

    /// <summary>
    /// Contextual, section-aware, sliding-window passages for two-stage hybrid + cross-encoder retrieval.
    /// </summary>
    public static RecordPassage[] BuildContextualPassages(
        KnowledgeBase record,
        int maxWordsPerChunk = DefaultMaxWordsPerChunk,
        int overlapWords = DefaultOverlapWords)
    {
        var rolesById = record.Roles.ToDictionary(r => r.Id, StringComparer.Ordinal);
        var list = new List<RecordPassage>();

        foreach (var skill in record.Skills)
        {
            var aliases = skill.Aliases.Count > 0 ? $" Also known as: {string.Join(", ", skill.Aliases)}." : "";
            var note = string.IsNullOrWhiteSpace(skill.Note) ? "" : $" {skill.Note.Trim()}";
            var text = $"Skill: {skill.Name} ({skill.Category}).{aliases}{note}";
            list.Add(new(LeadKind.Skill, skill.Name, text, "skill"));
        }

        foreach (var role in record.Roles)
        {
            var period = role.End is { } end ? $"{role.Start} to {end}" : $"{role.Start} to present";
            var text = $"Role: {role.Title} at {role.Employer} ({period}). {role.Summary}";
            foreach (var chunk in SplitWithOverlap(text, maxWordsPerChunk, overlapWords))
            {
                list.Add(new(LeadKind.Role, role.Id, chunk, "role"));
            }
        }

        foreach (var project in record.Projects)
        {
            var roleContext = rolesById.TryGetValue(project.RoleId, out var role)
                ? $"{role.Title} at {role.Employer}"
                : project.RoleId;
            var skills = project.Skills.Count > 0 ? $"; skills: {string.Join(", ", project.Skills)}" : "";
            var header = $"Project: {project.Title} ({roleContext}{skills}).";

            list.Add(new(LeadKind.Project, project.Id, $"{header} {project.Summary}", "summary"));

            var body = project.Story.ReplaceLineEndings("\n");
            string? activeHeading = null;
            var currentParagraph = new StringBuilder();

            void FlushParagraph()
            {
                var raw = currentParagraph.ToString().Trim();
                currentParagraph.Clear();
                if (raw.Length == 0)
                {
                    return;
                }

                var sectionLabel = activeHeading is not null ? $" [{activeHeading}]" : "";
                var prefix = $"{header}{sectionLabel} ";
                var budget = Math.Max(24, maxWordsPerChunk - CountWords(prefix));
                foreach (var slice in SplitWithOverlap(raw, budget, Math.Min(overlapWords, budget / 3)))
                {
                    list.Add(new(LeadKind.Project, project.Id, prefix + slice, activeHeading ?? "story"));
                }
            }

            foreach (var rawLine in body.Split('\n'))
            {
                var line = rawLine.Trim();
                if (line.Length == 0)
                {
                    FlushParagraph();
                    continue;
                }

                if (line.StartsWith('#'))
                {
                    FlushParagraph();
                    activeHeading = line.TrimStart('#', ' ');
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

    internal static IEnumerable<string> SplitWithOverlap(string text, int maxWords, int overlapWords)
    {
        var words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length <= maxWords)
        {
            yield return string.Join(' ', words);
            yield break;
        }

        var step = Math.Max(1, maxWords - overlapWords);
        for (var start = 0; start < words.Length; start += step)
        {
            var length = Math.Min(maxWords, words.Length - start);
            yield return string.Join(' ', words, start, length);
            if (start + length >= words.Length)
            {
                break;
            }
        }
    }

    private static int CountWords(string text) =>
        text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
}
