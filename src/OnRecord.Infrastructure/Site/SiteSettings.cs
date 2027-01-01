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

    /// <summary>
    /// The public address of the site's MCP server, such as <c>https://mcp.example.com/mcp</c>, for the "Connect via MCP"
    /// guide. Empty means the pages don't mention MCP.
    /// </summary>
    public string McpUrl { get; init; } = "";

    /// <summary>
    /// The name the guide suggests for the server: its host and any port, with hyphens for everything but letters and digits.
    /// Some MCP clients take nothing else in a name, and the host is different for each site.
    /// </summary>
    internal string McpName =>
        string.Concat(new Uri(McpUrl).Authority.Select(c => char.IsAsciiLetterOrDigit(c) ? c : '-')).Trim('-');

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

        if (McpUrl.Length > 0 && !IsMcpUrl(McpUrl))
        {
            throw new SiteBuildException(
                $"The MCP address '{McpUrl}' must be a full http(s) address, such as https://mcp.example.com/mcp, without a user name, query or fragment. "
                + "It can hold only letters, digits and - . _ ~ % : /, because visitors paste it into a terminal and settings files.");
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
    private static bool IsMcpUrl(string url) =>
        url.All(c => char.IsAsciiLetterOrDigit(c) || "-._~%:/".Contains(c))
        && Uri.TryCreate(url, UriKind.Absolute, out var uri)
        && uri.Scheme is "https" or "http"
        && uri.Host.Length > 0;
}
