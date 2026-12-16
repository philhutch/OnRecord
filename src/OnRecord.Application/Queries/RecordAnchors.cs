namespace OnRecord.Application.Queries;

/// <summary>
/// The page anchors the resume page gives each role and project, so chat answers and citations can link to them. The
/// static site builder writes these ids, and <see cref="Chat.ChatSource"/> hands them out.
/// </summary>
public static class RecordAnchors
{
    public static string Role(string roleId) => "role-" + roleId;

    public static string Project(string projectId) => "project-" + projectId;
}
