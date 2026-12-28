namespace OnRecord.Application.Search;

public enum SearchHintKind
{
    Role,
    Project,
}

/// <summary>
/// Something on record that may bear on a question. It says where to look and nothing about what is there, so the
/// facts still have to come from a lookup. Skills aren't hinted at: a skill's name would already be a claim, and the
/// lookups list every skill anyway.
/// </summary>
public sealed record SearchHint(SearchHintKind Kind, string Id);
