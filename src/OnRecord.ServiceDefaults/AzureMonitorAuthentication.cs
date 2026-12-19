using Azure.Core;
using Azure.Identity;

namespace OnRecord.ServiceDefaults;

/// <summary>
/// Reads <c>APPLICATIONINSIGHTS_AUTHENTICATION_STRING</c>, the setting Azure Monitor's other language agents use to send
/// telemetry with a Microsoft Entra token instead of the instrumentation key. Needed when the Application Insights
/// resource has local authentication turned off. The format is <c>Authorization=AAD</c> for a system-assigned managed
/// identity, or <c>Authorization=AAD;ClientId=&lt;client id&gt;</c> for a user-assigned one.
/// </summary>
public static class AzureMonitorAuthentication
{
    public const string SettingName = "APPLICATIONINSIGHTS_AUTHENTICATION_STRING";

    /// <summary>
    /// Returns the managed identity credential the setting asks for, or <see langword="null"/> when it is empty
    /// (the exporter then uses the connection string's instrumentation key). Throws on anything else, so a typo stops
    /// the host at startup instead of silently dropping telemetry.
    /// </summary>
    public static TokenCredential? CreateCredential(string? authenticationString)
    {
        if (string.IsNullOrWhiteSpace(authenticationString))
        {
            return null;
        }

        string? authorization = null;
        string? clientId = null;
        foreach (var part in authenticationString.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var pair = part.Split('=', 2, StringSplitOptions.TrimEntries);
            if (pair.Length != 2 || pair[1].Length == 0)
            {
                throw Invalid("each part must be Key=Value");
            }

            if (pair[0].Equals("Authorization", StringComparison.OrdinalIgnoreCase))
            {
                authorization = authorization is null ? pair[1] : throw Invalid("Authorization appears more than once");
            }
            else if (pair[0].Equals("ClientId", StringComparison.OrdinalIgnoreCase))
            {
                clientId = clientId is null ? pair[1] : throw Invalid("ClientId appears more than once");
            }
            else
            {
                throw Invalid($"unknown key '{pair[0]}' (expected Authorization and optionally ClientId)");
            }
        }

        if (!string.Equals(authorization, "AAD", StringComparison.OrdinalIgnoreCase))
        {
            throw Invalid("Authorization must be AAD");
        }

        if (clientId is null)
        {
            return new ManagedIdentityCredential(ManagedIdentityId.SystemAssigned);
        }

        if (!Guid.TryParse(clientId, out var parsedClientId))
        {
            throw Invalid("ClientId must be the managed identity's client id (a GUID)");
        }

        return new ManagedIdentityCredential(ManagedIdentityId.FromUserAssignedClientId(parsedClientId.ToString("D")));
    }

    private static InvalidOperationException Invalid(string reason) =>
        new($"{SettingName} is not valid: {reason}. Use Authorization=AAD or Authorization=AAD;ClientId=<client id>.");
}
