using System.Text;
using System.Text.Json;
using OnRecord.Application.Chat;
using OnRecord.Application.Tools;
using OnRecord.Domain.Knowledge;

namespace JobMatchTrial;

/// <summary>What the chat model reads: every sentence, only those the local search picked, or every sentence with those pointed out.</summary>
internal enum Reads
{
    Everything,
    Shortlist,
    Pointers,
}

/// <summary>The prompt. It is the same in all three versions, apart from the sentences and one line about the pointers.</summary>
internal static class Prompt
{
    public static string Instructions(string name, Reads reads) =>
        $"""
        You connect the lines of a job posting to the record of one person, {name}. You point to skills, sentences and roles on the record, and a program copies them from the record onto a page. A recruiter then sees work that is on the record in other words than the posting uses.

        {RelatedWorkText.Rules} The same goes for a sentence: it is related when it tells of the work a line asks for, and close when it tells of similar work. Sharing a word or a topic isn't enough.

        Go through the lines one by one:
        1. After each line, square brackets say which skills are on the page for it already. Look at what else the line asks for. When none is, that is the whole line.
        2. Compare that with every skill and every sentence on the record. Much of the work is only in the sentences.
        3. Under related, give up to two related skills, and the one sentence that shows the work best. When no skill covers the work, give the sentence on its own. When no sentence shows the work by itself, give the skills on their own.
        4. Under closest, do the same for work that is close. When a line asks for a product, language, framework or method that isn't on the record, look for the ones that do the same job. A different one is always closest, never related.
        5. When a line asks for a number of years, give the id of the role that fits it best. When only part of that job fits, such as leading a team, give the sentence that says so instead.
        Give a skill by its name in quotes, without its other names. Give a sentence by its number and its first four words, copied exactly.

        Leaving out real experience is a worse mistake than showing something that turns out to be a loose fit. So when you aren't sure whether something is close enough, include it as closest, and when you aren't sure whether it is related or close, call it closest. When two skills fit equally well, give the one that a project shows.
        A line gets nothing only when the skills that are on the page already cover all of it, or when nothing on the record is related or close.
        {(reads == Reads.Pointers ? "The numbers after \"found\" are sentences that a search picked for the line. Start with them, then go through the rest of the record as well, because the best sentence can be another one.\n" : "")}
        Call relate_lines once, with an entry for every line, in the order of the posting. A line that gets nothing has only its number.
        """;

    public static readonly ChatTool Tool = new(
        "relate_lines",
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
                            related = new { type = "array", items = new { type = "string" }, description = "Up to two related skills, each by its name in quotes in the list and nothing else. Leave out when there are none." },
                            related_sentence = new { type = "integer", description = "The number of the one sentence that shows the related work best." },
                            related_starts = new { type = "string", description = "The first four words of that sentence, copied exactly." },
                            closest = new { type = "array", items = new { type = "string" }, description = "Up to two skills that are close, each by its name in quotes in the list and nothing else. Leave out when there are none." },
                            closest_sentence = new { type = "integer", description = "The number of the one sentence that shows the close work best." },
                            closest_starts = new { type = "string", description = "The first four words of that sentence, copied exactly." },
                            role = new { type = "string", description = "Only for a line that asks for years: the id of the role that fits it best." },
                        },
                        required = new[] { "line" },
                    },
                },
            },
            required = new[] { "lines" },
        }));

    /// <summary>
    /// The three blocks of the message, in an order that puts what is the same for every posting first: the skills, the roles and
    /// projects with their sentences, and the lines. A shortlist holds what was picked for the whole posting, also when a call only
    /// asks some of its lines, because the right sentence is sometimes picked for another line.
    /// </summary>
    public static ChatRequest Build(TrialRecord record, IReadOnlyList<string> posting, IReadOnlyList<string> lines, Reads reads)
    {
        var picks = reads == Reads.Pointers ? lines.Select(record.Pick).ToArray() : [];
        var shown = reads == Reads.Shortlist ? posting.SelectMany(record.Pick).Select(s => s.Number).ToHashSet() : null;
        var knowledge = record.Knowledge;

        var skills = new StringBuilder("# Skills on record\n");
        foreach (var skill in knowledge.Skills)
        {
            skills.Append("- \"").Append(skill.Name).Append('"');
            if (skill.Aliases.Count > 0)
            {
                skills.Append(", other names: ").AppendJoin(", ", skill.Aliases);
            }

            if (skill.EvidenceProjectIds.Count == 0)
            {
                skills.Append(". No project shows it");
            }

            if (skill.Note is not null)
            {
                skills.Append(". Note: ").Append(skill.Note);
            }

            skills.Append('\n');
        }

        var work = new StringBuilder("# Roles and projects on record\n");
        foreach (var role in knowledge.Roles)
        {
            work.Append($"\n## Role {role.Id}: {role.Title}, {role.Employer}, {role.Start} to {(role.End is { } end ? end.ToString() : "now")}\n");
            Add(role.Id, isRole: true);
            foreach (var project in knowledge.Projects.Where(p => p.RoleId == role.Id))
            {
                work.Append($"### Project: {project.Title}\n");
                Add(project.Id, isRole: false);
            }
        }

        void Add(string id, bool isRole)
        {
            foreach (var s in record.Sentences.Where(s => s.IsRole == isRole && s.Id == id && (shown is null || shown.Contains(s.Number))))
            {
                work.Append($"{s.Number}. {s.Text}\n");
            }
        }

        var asked = new StringBuilder("# Lines of the posting\n");
        for (var i = 0; i < lines.Count; i++)
        {
            asked.Append($"{i + 1}. {lines[i]}");
            asked.Append(" [on the page already: ").Append(record.Matched(lines[i]) is { Length: > 0 } matched ? string.Join(", ", matched) : "none").Append(']');

            if (reads == Reads.Pointers)
            {
                asked.Append(" [found: ").AppendJoin(", ", picks[i].Select(s => s.Number)).Append(']');
            }

            asked.Append('\n');
        }

        return new ChatRequest(
            Instructions(knowledge.Profile.Name, reads),
            [new ChatMessage(ChatRole.User, [new TextContent(skills.ToString()), new TextContent(work.ToString()), new TextContent(asked.ToString())])],
            [Tool]);
    }
}
