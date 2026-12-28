namespace OnRecord.Application.Search;

public enum SearchHintKind
{
    Role,
    Project,
}

/// <summary>
/// Something on record that may bear on a question. Skills aren't hinted at, because the lookups list every skill anyway.
/// </summary>
public sealed record SearchHint(SearchHintKind Kind, string Id);
