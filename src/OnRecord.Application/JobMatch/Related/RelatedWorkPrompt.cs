using System.Text;
using System.Text.Json;
using OnRecord.Application.Chat;
using OnRecord.Application.Queries;
using OnRecord.Application.Tools;
using OnRecord.Domain.Knowledge;

namespace OnRecord.Application.JobMatch.Related;

/// <summary>A line of the posting, and what its own words match.</summary>
internal sealed record AskedLine(string Text, LineMatch Found);

/// <summary>
/// What the chat model is asked: which skills, sentences and roles on record are related to the lines of a posting, or close. It gets
/// everything on record, because what someone has done is often only in a description, and nothing of the posting but the lines.
/// </summary>
/// <remarks>
/// The wording won the trial in docs/job-match.md, and the live evaluation cases hold it to that. No product is named here, and a test keeps
/// it so: the model has to work out what is close to anything a posting may ask for.
/// </remarks>
internal sealed class RelatedWorkPrompt
{
    public const string ToolName = "relate_lines";

    private static readonly ChatTool Tool = new(
        ToolName,
        "Reports what on the record is related or close to the lines of the posting.",
        JsonSerializer.SerializeToElement(new
        {
            type = "object",
            properties = new
            {
                lines = new
                {
                    type = "array",
                    description = "One entry for each line of the posting, in order. A line that gets nothing has only its number.",
                    items = new
                    {
                        type = "object",
                        properties = new
                        {
                            line = new { type = "integer", description = "The line's number." },
                            only_closest = new { type = "array", items = new { type = "string" }, description = "Only for skills listed in [on the page already]: give each skill's name in quotes ONLY when those matched words were a general alias describing another named product of the same kind (not a separate tool listed alongside it), or part of a different named product's name, and the line does not ask for or accept the skill on record (unlike 'this or that', or a general term with no other product of its kind named). Leave out otherwise." },
                            related = new { type = "array", items = new { type = "string" }, description = "Up to two related skills, each by its name in quotes in the list and nothing else. Leave out when there are none." },
                            related_sentence = new { type = "integer", description = "The number of the one sentence that shows the related work best." },
                            related_starts = new { type = "string", description = "The first four words of that sentence, copied exactly." },
                            closest = new { type = "array", items = new { type = "string" }, description = "Up to two skills that are close, each by its name in quotes in the list and nothing else. Leave out when there are none." },
                            closest_sentence = new { type = "integer", description = "The number of the one sentence that shows the close work best." },
                            closest_starts = new { type = "string", description = "The first four words of that sentence, copied exactly." },
                            roles = new { type = "array", items = new { type = "string" }, description = "Only for a line that asks for years: the id of every role with this kind of work in it, the latest first, up to three." },
                        },
                        required = new[] { "line" },
                    },
                },
            },
            required = new[] { "lines" },
        }));

    private readonly string _instructions;
    private readonly string _skills;
    private readonly string _work;
    private readonly int _maxOutputTokens;

    public RelatedWorkPrompt(KnowledgeBase knowledge, RecordQueries queries, IReadOnlyList<RecordSentence> sentences, int maxOutputTokens)
    {
        _instructions = Instructions(knowledge.Profile.Name);
        _skills = SkillsText(queries);
        _work = WorkText(sentences);
        _maxOutputTokens = maxOutputTokens;
    }

    public ChatRequest For(IReadOnlyList<AskedLine> lines)
    {
        var asked = new StringBuilder("# Lines of the posting\n");
        for (var i = 0; i < lines.Count; i++)
        {
            // Without "none" there, plain lines sometimes got nothing.
            var matched = DescribeMatched(lines[i]);
            asked.Append(i + 1).Append(". ").Append(TranscriptRedactor.Redact(lines[i].Text))
                .Append(" [on the page already: ").Append(matched).Append("]\n");
        }

        return new ChatRequest(
            _instructions,
            [new ChatMessage(ChatRole.User, [new TextContent(_skills), new TextContent(_work), new TextContent(asked.ToString())])],
            [Tool])
        {
            MaxOutputTokens = _maxOutputTokens,

            // A copy lasts minutes, and few sites get a posting that often.
            Cache = false,
        };
    }

    private static string DescribeMatched(AskedLine line)
    {
        if (line.Found.Places.Count == 0)
        {
            return "none";
        }

        return string.Join(", ", line.Found.Places
            .GroupBy(p => p.Skill, StringComparer.Ordinal)
            .Select(group =>
            {
                var terms = group
                    .Select(p => line.Text.Substring(p.Start, p.Length))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
                var ownName = terms.Any(t => string.Equals(t, group.Key, StringComparison.OrdinalIgnoreCase));
                return ownName
                    ? group.Key
                    : $"{group.Key} (from \"{string.Join("\", \"", terms.Select(TranscriptRedactor.Redact))}\")";
            }));
    }

    internal static string Instructions(string name) =>
        $"""
        You connect the lines of a job posting to the record of one person, {name}. You point to skills, sentences and roles on the record, and a program copies them from the record onto a page. A recruiter then sees work that is on the record in other words than the posting uses.

        {RelatedWorkText.Rules} The same goes for a sentence: it is related when it tells of the work a line asks for, and close when it tells of similar work. Sharing a word or a topic isn't enough.

        Go through the lines one by one:
        1. After each line, square brackets say which skills are on the page for it already (found by matching words). First check whether any of those matched only because the line used a general term to describe another named product of the same kind (not a separate tool listed alongside it), or because the skill's name sits inside a different named product's name: ONLY in those two cases — when the line names a different specific product, framework or tool for that same kind of work and does not ask for or accept the skill on record (unlike "this or that", or a general term with no other product of its kind named) — put that skill under only_closest so the page shows it as closest instead of as found. Leave every other matched skill alone. Then look at what else the line asks for. When none is on the page already, that is the whole line.
        2. Compare that with every skill and every sentence on the record. Much of the work is only in the sentences.
        3. Under related, give up to two related skills, and the one sentence that shows the work best. When no skill covers the work, give the sentence on its own. When no sentence shows the work by itself, give the skills on their own. Never put a skill or a sentence under related for something already covered by the skills on the page, or for a different product, language, framework or tool that isn't on the record.
        4. Under closest, do the same for work that is close. When a line asks for a product, language, framework or method that isn't on the record, look for the ones that do the same job. One programming language does the same job as another that is used for the same kind of software. A different one is always closest, never related — and so is any sentence that shows the similar work (put that sentence under closest_sentence, never related_sentence). The one exception is a line that says itself that any other of the same kind will do: a skill of that kind is then what the line asks for, so it is related.
        5. When a line asks for a number of years, answer with roles and nothing else. Look at every role and not only at the latest, and give the ids of all of those with this kind of work in them, the latest first, up to three. A recruiter adds up their dates, so one role on its own would look like fewer years than there are. Only when a line also asks for years of something that is just a part of a job, such as leading a team, give the skill or the sentence for that part instead.
        Give a skill by its name in quotes, without its other names. Give a sentence by its number and its first four words, copied exactly.

        Leaving out real experience is a worse mistake than showing something that turns out to be a loose fit. So when you aren't sure whether something is close enough, include it as closest, and when you aren't sure whether it is related or close, call it closest. When two skills fit equally well, give the one that a project shows.
        A line gets nothing only when the skills that are on the page already cover all of it, or when nothing on the record is related or close.

        Call {ToolName} once, with an entry for every line, in the order of the posting. A line that gets nothing has only its number.
        """;

    private static string SkillsText(RecordQueries queries)
    {
        var text = new StringBuilder("# Skills on record\n");
        foreach (var skill in queries.ListSkills().SelectMany(c => c.Skills))
        {
            text.Append("- \"").Append(skill.Name).Append('"');
            if (skill.Aliases is not null)
            {
                text.Append(", other names: ").AppendJoin(", ", skill.Aliases);
            }

            text.Append(skill.ProjectCount == 0 ? ". No project shows it" : "")
                .Append(skill.Note is null ? "" : $". Note: {skill.Note}")
                .Append('\n');
        }

        return text.ToString();
    }

    private static string WorkText(IReadOnlyList<RecordSentence> sentences)
    {
        var text = new StringBuilder("# Roles and projects on record\n");
        foreach (var ofRole in sentences.GroupBy(s => s.Role))
        {
            var role = ofRole.Key;
            text.Append($"\n## Role {role.Id}: {role.Title}, {role.Employer}, {role.Start} to {role.End?.ToString() ?? "now"}\n");
            foreach (var ofWork in ofRole.GroupBy(s => s.Project))
            {
                if (ofWork.Key is { } project)
                {
                    text.Append($"### Project: {project.Title}\n");
                }

                foreach (var sentence in ofWork)
                {
                    text.Append($"{sentence.Number}. {sentence.Text}\n");
                }
            }
        }

        return text.ToString();
    }
}
