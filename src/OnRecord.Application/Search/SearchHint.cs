namespace OnRecord.Application.Search;

public enum SearchHintKind
{
    Skill,
    Role,
    Project,
}

/// <summary>
/// Something on record that may bear on a question. It says where to look and nothing about what is there, so the
/// facts still have to come from a lookup. <see cref="Id"/> is a project or role id, or a skill's name.
/// </summary>
public sealed record SearchHint(SearchHintKind Kind, string Id);
