using OnRecord.Application.Queries;

namespace OnRecord.Application.Chat;

/// <summary>What a source points to. Both have a section of their own on the resume page.</summary>
public enum ChatSourceKind
{
    Project,
    Role,
}

/// <summary>
/// A role or project on the resume page that backs an answer. Only records the resume page shows become sources, so
/// a front end can always link <see cref="Anchor"/> on its resume page; approved FAQ answers, declined topics and the
/// profile never do.
/// </summary>
public sealed record ChatSource(ChatSourceKind Kind, string Id, string Title)
{
    /// <summary>The id of the record's section on the resume page, such as <c>project-order-platform-migration</c>.</summary>
    public string Anchor => Kind == ChatSourceKind.Project ? RecordAnchors.Project(Id) : RecordAnchors.Role(Id);
}
