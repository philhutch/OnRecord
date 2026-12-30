using OnRecord.Application.Chat;
using OnRecord.Application.Queries;

namespace OnRecord.Application.JobMatch.Related;

/// <summary>How work on record bears on a line of a posting. Neither says that the line's requirement is met.</summary>
public enum RelatedLink
{
    /// <summary>The record shows what the line asks for, in other words.</summary>
    Related,

    /// <summary>The record shows something similar, not the same.</summary>
    Closest,
}

/// <summary>
/// Work on record that the chat model pointed to for a line. All of its words are the record's. <see cref="Quote"/> is one sentence, word
/// for word, and always comes from the first source. <see cref="Skills"/> is empty when only a sentence or a role was picked, and
/// <see cref="Sources"/> when no project shows the skills. <see cref="Notes"/> has the skills' own notes.
/// </summary>
public sealed record RelatedRow(
    RelatedLink Link,
    IReadOnlyList<string> Skills,
    string? Quote,
    IReadOnlyList<RelatedSource> Sources,
    IReadOnlyList<SkillNote> Notes);

/// <summary>
/// A project, and which of the row's skills it shows, or a role. A role's title is the employer, with its dates only for a line that asks
/// for years, and never the job title, which often covers only the later part of a job.
/// </summary>
public sealed record RelatedSource(ChatSourceKind Kind, string Id, string Title, IReadOnlyList<string> Skills)
{
    /// <summary>The id of its section on the resume page.</summary>
    public string Anchor => Kind == ChatSourceKind.Project ? RecordAnchors.Project(Id) : RecordAnchors.Role(Id);
}

public sealed record SkillNote(string Skill, string Note);
