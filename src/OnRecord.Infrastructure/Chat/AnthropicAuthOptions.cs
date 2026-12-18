namespace OnRecord.Infrastructure.Chat;

/// <summary>
/// How the chat host signs in to the Claude API, bound from <c>Chat:Model</c>. <see cref="Auth"/> is <c>apikey</c>
/// (the default) or <c>workload-identity</c>. Applies to the Anthropic providers only.
/// </summary>
public sealed class AnthropicAuthOptions
{
    public const string ApiKeyMode = "apikey";
    public const string WorkloadIdentityMode = "workload-identity";

    /// <summary><c>apikey</c> (default) or <c>workload-identity</c>.</summary>
    public string? Auth { get; set; }

    /// <summary>The API key for <c>apikey</c>. When empty the SDK reads <c>ANTHROPIC_API_KEY</c>.</summary>
    public string? ApiKey { get; set; }

    /// <summary>Settings for <c>workload-identity</c>.</summary>
    public WorkloadIdentitySettings WorkloadIdentity { get; set; } = new();

    /// <summary>The auth mode, trimmed and lower case, with <c>apikey</c> for an empty setting.</summary>
    public string Mode => string.IsNullOrWhiteSpace(Auth) ? ApiKeyMode : Auth.Trim().ToLowerInvariant();
}

/// <summary>
/// Workload identity federation: the host presents a JWT from its own identity provider, and the Claude API exchanges
/// it for a short-lived access token. The ids come from the Claude Console; they are identifiers, not secrets.
/// </summary>
public sealed class WorkloadIdentitySettings
{
    public const string FileSource = "file";
    public const string AzureManagedIdentitySource = "azure-managed-identity";

    /// <summary>The federation rule id (<c>fdrl_...</c>). Required.</summary>
    public string? FederationRuleId { get; set; }

    /// <summary>The Claude organization id (a UUID). Required.</summary>
    public string? OrganizationId { get; set; }

    /// <summary>The service account id (<c>svac_...</c>), when the rule needs one.</summary>
    public string? ServiceAccountId { get; set; }

    /// <summary>The workspace id (<c>wrkspc_...</c> or <c>default</c>), when the rule covers more than one.</summary>
    public string? WorkspaceId { get; set; }

    /// <summary>Where the identity token comes from: <c>file</c> or <c>azure-managed-identity</c>.</summary>
    public string? TokenSource { get; set; }

    /// <summary>For <c>file</c>: the path of a file that holds the JWT. It is read again on every exchange.</summary>
    public string? Path { get; set; }

    /// <summary>For <c>azure-managed-identity</c>: the token audience, such as <c>api://&lt;app id&gt;</c>.</summary>
    public string? Audience { get; set; }

    /// <summary>For <c>azure-managed-identity</c>: the client id of a user-assigned identity. Empty for system-assigned.</summary>
    public string? ManagedIdentityClientId { get; set; }

    /// <summary>The token source, trimmed and lower case.</summary>
    public string Source => (TokenSource ?? "").Trim().ToLowerInvariant();
}
