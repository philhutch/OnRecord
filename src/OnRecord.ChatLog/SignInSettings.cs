namespace OnRecord.ChatLog;

/// <summary>Who may read the log and how they sign in (<c>ChatLog:SignIn</c>).</summary>
public sealed class SignInSettings
{
    public const string OidcProvider = "oidc";
    public const string LocalProvider = "local";
    public const string FileSource = "file";
    public const string AzureManagedIdentitySource = "azure-managed-identity";

    /// <summary><c>oidc</c> (the default), or <c>local</c> for a sign-in with no password on a developer's own computer.</summary>
    public string? Provider { get; set; }

    /// <summary>The OpenID Connect provider's address, such as <c>https://accounts.google.com</c>.</summary>
    public string? Authority { get; set; }

    /// <summary>The id that the provider gave the app.</summary>
    public string? ClientId { get; set; }

    /// <summary>The app's secret, for a provider that needs one. Keep it in a secret store.</summary>
    public string? ClientSecret { get; set; }

    /// <summary>In place of a secret: <c>azure-managed-identity</c>, or <c>file</c> for a token that the platform writes to disk.</summary>
    public string? TokenSource { get; set; }

    /// <summary>For <c>azure-managed-identity</c>: the client id of the user-assigned identity that the provider trusts.</summary>
    public string? ManagedIdentityClientId { get; set; }

    /// <summary>For <c>file</c>: the path of the token. It is read again for every sign-in.</summary>
    public string? Path { get; set; }

    /// <summary>The accounts that may read the log, by the provider's permanent id for each.</summary>
    public string[] AllowedUsers { get; set; } = [];

    /// <summary>The claim that holds that id: <c>sub</c> (the default), or <c>oid</c> for the object id in Microsoft Entra.</summary>
    public string? UserClaim { get; set; }

    /// <summary>
    /// Reads and checks the settings. Throws when one that the sign-in depends on is missing or can't be right, so the app
    /// never starts without a lock.
    /// </summary>
    public static SignInSettings From(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var settings = configuration.GetSection("ChatLog:SignIn").Get<SignInSettings>() ?? new SignInSettings();
        settings.Provider = Clean(settings.Provider)?.ToLowerInvariant() ?? OidcProvider;
        settings.Authority = Clean(settings.Authority);
        settings.ClientId = Clean(settings.ClientId);
        settings.ClientSecret = Clean(settings.ClientSecret);
        settings.TokenSource = Clean(settings.TokenSource)?.ToLowerInvariant();
        settings.ManagedIdentityClientId = Clean(settings.ManagedIdentityClientId);
        settings.Path = Clean(settings.Path);

        switch (settings.Provider)
        {
            case LocalProvider:
                break; // Everything it needs is fixed. LocalSignIn decides whether it may be used.
            case OidcProvider:
                CheckAuthority(settings.Authority);
                Require(settings.ClientId, nameof(ClientId));
                settings.CheckTokenSource();
                break;
            default:
                throw new InvalidOperationException($"Unknown ChatLog:SignIn:Provider '{settings.Provider}'. Use '{OidcProvider}' or '{LocalProvider}'.");
        }

        return settings;
    }

    private static void CheckAuthority(string? authority)
    {
        Require(authority, nameof(Authority));
        if (!Uri.TryCreate(authority, UriKind.Absolute, out var address) || address.Scheme != Uri.UriSchemeHttps)
        {
            throw new InvalidOperationException("ChatLog:SignIn:Authority must be the provider's full address, starting with https://.");
        }

        // These Microsoft addresses sign in accounts from every organization, and the ids in them are only unique in one.
        var tenant = address.Segments.Select(segment => segment.Trim('/').ToLowerInvariant()).FirstOrDefault(segment => segment.Length > 0);
        if (address.Host.Contains("login.microsoftonline.", StringComparison.OrdinalIgnoreCase)
            && tenant is null or "common" or "organizations" or "consumers")
        {
            throw new InvalidOperationException(
                "ChatLog:SignIn:Authority must name one Microsoft Entra tenant, as in https://login.microsoftonline.com/<tenant id>/v2.0.");
        }
    }

    private void CheckTokenSource()
    {
        if (TokenSource is null)
        {
            return;
        }

        if (ClientSecret is not null)
        {
            throw new InvalidOperationException("Set ChatLog:SignIn:ClientSecret or ChatLog:SignIn:TokenSource, not both.");
        }

        switch (TokenSource)
        {
            case FileSource:
                Require(Path, nameof(Path));
                break;
            case AzureManagedIdentitySource:
                // Microsoft Entra apps can't trust a system-assigned identity, so there is no default to fall back on.
                Require(ManagedIdentityClientId, nameof(ManagedIdentityClientId));
                break;
            default:
                throw new InvalidOperationException(
                    $"Unknown ChatLog:SignIn:TokenSource '{TokenSource}'. Use '{AzureManagedIdentitySource}' or '{FileSource}'.");
        }
    }

    private static void Require(string? value, string name)
    {
        if (value is null)
        {
            throw new InvalidOperationException($"Set ChatLog:SignIn:{name}. The chat log page doesn't start without it.");
        }
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
