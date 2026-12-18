using Anthropic.Credentials;
using Azure.Core;
using Azure.Identity;
using OnRecord.Infrastructure.Chat;

namespace OnRecord.Infrastructure.AzureIdentity;

/// <summary>
/// The <c>azure-managed-identity</c> token source: asks the host's managed identity for an Entra token for the
/// configured audience, and hands it to the Claude API's token exchange. Works on Container Apps, App Service,
/// Functions and VMs.
/// </summary>
public static class AzureManagedIdentityTokenSource
{
    /// <summary>The <c>Chat:Model:WorkloadIdentity:TokenSource</c> value.</summary>
    public const string Name = WorkloadIdentitySettings.AzureManagedIdentitySource;

    /// <summary>Builds the provider from the settings: system-assigned, or user-assigned when a client id is set.</summary>
    public static IIdentityTokenProvider Create(WorkloadIdentitySettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (string.IsNullOrWhiteSpace(settings.Audience))
        {
            throw new InvalidOperationException(
                "Set Chat:Model:WorkloadIdentity:Audience (such as api://<app id>) for the azure-managed-identity token source.");
        }

        var id = string.IsNullOrWhiteSpace(settings.ManagedIdentityClientId)
            ? ManagedIdentityId.SystemAssigned
            : ManagedIdentityId.FromUserAssignedClientId(settings.ManagedIdentityClientId.Trim());
        return new ManagedIdentityTokenProvider(new ManagedIdentityCredential(id), settings.Audience);
    }
}

/// <summary>Gets a fresh Entra token for <c>{audience}/.default</c> each time the SDK exchanges one.</summary>
public sealed class ManagedIdentityTokenProvider : IIdentityTokenProvider
{
    private readonly TokenCredential _credential;
    private readonly TokenRequestContext _request;

    public ManagedIdentityTokenProvider(TokenCredential credential, string audience)
    {
        ArgumentNullException.ThrowIfNull(credential);
        ArgumentException.ThrowIfNullOrWhiteSpace(audience);
        _credential = credential;
        _request = new TokenRequestContext([ScopeFor(audience)]);
    }

    /// <summary>The scope for an audience: <c>api://x</c> becomes <c>api://x/.default</c>.</summary>
    public static string ScopeFor(string audience)
    {
        var trimmed = audience.Trim().TrimEnd('/');
        return trimmed.EndsWith("/.default", StringComparison.OrdinalIgnoreCase) ? trimmed : trimmed + "/.default";
    }

    public async Task<string> GetIdentityTokenAsync(CancellationToken cancellationToken = default) =>
        (await _credential.GetTokenAsync(_request, cancellationToken).ConfigureAwait(false)).Token;
}
