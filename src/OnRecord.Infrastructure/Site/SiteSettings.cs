namespace OnRecord.Infrastructure.Site;

/// <summary>
/// Settings the landing page's chat needs, written into the page so the script needs no separate config file.
/// </summary>
public sealed record SiteSettings
{
    /// <summary>
    /// Where the chat API lives, such as <c>https://api.example.com</c>. Empty means the same site as the pages
    /// (<c>/chat</c>). A different origin must list the site in the API's <c>Chat:AllowedOrigins</c> (CORS).
    /// </summary>
    public string ApiBase { get; init; } = "";

    /// <summary>Days the chat is kept in the visitor's browser. 0 keeps it only until the page is closed.</summary>
    public int ChatDays { get; init; } = 7;

    /// <summary>Days the chat API keeps what visitors type, for the notice. Match the API's <c>Chat:Log:RetentionDays</c>.</summary>
    public int LogDays { get; init; } = 90;

    /// <summary>The longest question the API takes. Match the API's <c>Chat:MaxQuestionLength</c>.</summary>
    public int MaxQuestionLength { get; init; } = 1000;

    /// <summary>The longest job posting the API takes. Match the API's <c>Chat:Match:MaxPostingLength</c>.</summary>
    public int MaxPostingLength { get; init; } = 8000;

    /// <summary>
    /// Whether AI looks for related work when a visitor pastes a job posting, for the notice under the paste box. Match the API's
    /// <c>Chat:Match:RelatedWork:Enabled</c>.
    /// </summary>
    public bool RelatedWork { get; init; }

    /// <summary>Throws <see cref="SiteBuildException"/> when a setting can't work.</summary>
    public void Validate()
    {
        var isPath = ApiBase.StartsWith('/') && ApiBase.IndexOfAny(['?', '#']) < 0 && !ApiBase.Any(char.IsWhiteSpace);
        var isUrl = Uri.TryCreate(ApiBase, UriKind.Absolute, out var uri)
            && uri.Scheme is "https" or "http"
            && ApiBase.IndexOfAny(['?', '#']) < 0
            && !ApiBase.Any(char.IsWhiteSpace);
        if (ApiBase.Length > 0 && !isPath && !isUrl)
        {
            throw new SiteBuildException($"The API base '{ApiBase}' must be an http(s) address or a path starting with '/', without a query or fragment.");
        }

        if (ApiBase.StartsWith("//", StringComparison.Ordinal))
        {
            throw new SiteBuildException($"The API base '{ApiBase}' must include the scheme (https://).");
        }

        if (ChatDays is < 0 or > 365)
        {
            throw new SiteBuildException("Chat days must be from 0 to 365.");
        }

        if (LogDays is < 1 or > 3650)
        {
            throw new SiteBuildException("Log days must be from 1 to 3650.");
        }

        if (MaxQuestionLength is < 1 or > 100_000)
        {
            throw new SiteBuildException("The maximum question length must be from 1 to 100000.");
        }

        if (MaxPostingLength is < 1 or > 100_000)
        {
            throw new SiteBuildException("The maximum posting length must be from 1 to 100000.");
        }
    }
}
