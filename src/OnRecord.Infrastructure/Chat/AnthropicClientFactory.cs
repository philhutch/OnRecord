using Anthropic;
using Anthropic.Core;
using Anthropic.Credentials;

namespace OnRecord.Infrastructure.Chat;

/// <summary>
/// Builds the <see cref="AnthropicClient"/> for every Anthropic provider, so they all sign in the same way. With
/// <c>apikey</c> it behaves as before; with <c>workload-identity</c> it exchanges the host's identity token for a
/// short-lived Claude token, which the SDK refreshes before it expires.
/// </summary>
public static class AnthropicClientFactory
{
    private static readonly string[] KeyVariables = ["ANTHROPIC_API_KEY", "ANTHROPIC_AUTH_TOKEN"];

    /// <summary>
    /// Checks the settings and builds the client. <paramref name="tokenSources"/> adds identity token sources by name
    /// (such as <c>azure-managed-identity</c>) on top of the built-in <c>file</c>, so this project needs no cloud SDK.
    /// <paramref name="environment"/> reads environment variables; it is a parameter so tests don't touch the real ones.
    /// </summary>
    public static AnthropicClient Create(
        AnthropicAuthOptions options,
        Func<string, string?> environment,
        IReadOnlyDictionary<string, Func<WorkloadIdentitySettings, IIdentityTokenProvider>>? tokenSources = null,
        HttpClient? httpClient = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(environment);

        switch (options.Mode)
        {
            case AnthropicAuthOptions.ApiKeyMode:
                // The key comes from Chat:Model:ApiKey when set; otherwise the SDK reads ANTHROPIC_API_KEY.
                return (string.IsNullOrWhiteSpace(options.ApiKey), httpClient is null) switch
                {
                    (true, true) => new AnthropicClient(),
                    (true, false) => new AnthropicClient { HttpClient = httpClient! },
                    (false, true) => new AnthropicClient { ApiKey = options.ApiKey },
                    (false, false) => new AnthropicClient { ApiKey = options.ApiKey, HttpClient = httpClient! },
                };

            case AnthropicAuthOptions.WorkloadIdentityMode:
                var identity = options.WorkloadIdentity;
                var provider = CreateIdentityTokenProvider(options, environment, tokenSources);
                var credentials = new WorkloadIdentityCredentials(new WorkloadIdentityOptions
                {
                    FederationRuleId = identity.FederationRuleId!.Trim(),
                    OrganizationId = identity.OrganizationId!.Trim(),
                    ServiceAccountId = NullIfBlank(identity.ServiceAccountId),
                    WorkspaceId = NullIfBlank(identity.WorkspaceId),
                    IdentityTokenProvider = provider,
                    HttpClient = httpClient,
                });
                return new AnthropicClient(httpClient is null
                    ? new ClientOptions { Credentials = credentials }
                    : new ClientOptions { Credentials = credentials, HttpClient = httpClient });

            default:
                throw new InvalidOperationException(
                    $"Unknown Chat:Model:Auth '{options.Auth}'. Use '{AnthropicAuthOptions.ApiKeyMode}' or '{AnthropicAuthOptions.WorkloadIdentityMode}'.");
        }
    }

    /// <summary>A line for the startup log that names the auth mode and token source, never a key or token.</summary>
    public static string Describe(AnthropicAuthOptions options) => options.Mode == AnthropicAuthOptions.WorkloadIdentityMode
        ? $"workload identity ({options.WorkloadIdentity.Source})"
        : "API key";

    private static IIdentityTokenProvider CreateIdentityTokenProvider(
        AnthropicAuthOptions options,
        Func<string, string?> environment,
        IReadOnlyDictionary<string, Func<WorkloadIdentitySettings, IIdentityTokenProvider>>? tokenSources)
    {
        // The SDK lets an API key quietly win over federation in some setups. Refuse to guess which one was meant.
        if (!string.IsNullOrWhiteSpace(options.ApiKey))
        {
            throw new InvalidOperationException(
                "Chat:Model:ApiKey is set while Chat:Model:Auth is 'workload-identity'. Remove the key, or set Auth to 'apikey'.");
        }

        foreach (var variable in KeyVariables)
        {
            if (!string.IsNullOrWhiteSpace(environment(variable)))
            {
                throw new InvalidOperationException(
                    $"{variable} is set while Chat:Model:Auth is 'workload-identity'. Remove it, or set Auth to 'apikey'.");
            }
        }

        var identity = options.WorkloadIdentity;
        Require(identity.FederationRuleId, "FederationRuleId");
        Require(identity.OrganizationId, "OrganizationId");

        var source = identity.Source;
        if (source == WorkloadIdentitySettings.FileSource)
        {
            Require(identity.Path, "Path");
            return new FileIdentityTokenProvider(identity.Path!.Trim());
        }

        if (source.Length > 0 && tokenSources?.TryGetValue(source, out var create) == true)
        {
            return create(identity);
        }

        var known = new[] { WorkloadIdentitySettings.FileSource }.Concat(tokenSources?.Keys ?? []).Order(StringComparer.Ordinal);
        throw new InvalidOperationException(source.Length == 0
            ? $"Set Chat:Model:WorkloadIdentity:TokenSource to one of: {string.Join(", ", known)}."
            : $"Unknown Chat:Model:WorkloadIdentity:TokenSource '{identity.TokenSource}'. Use one of: {string.Join(", ", known)}.");
    }

    private static void Require(string? value, string name)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new InvalidOperationException($"Set Chat:Model:WorkloadIdentity:{name} for workload-identity sign-in.");
        }
    }

    private static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
