using System.Security.Claims;

namespace OnRecord.ChatLog;

/// <summary>The accounts that may read the log, by an id that the provider never gives to anyone else.</summary>
public sealed class AllowedReaders
{
    private const string Subject = "sub";
    private const string EntraObjectId = "oid";

    private readonly string _claim;
    private readonly HashSet<string> _ids;

    /// <param name="userClaim">The claim that holds the id: <c>sub</c> when empty, or <c>oid</c>.</param>
    /// <param name="ids">The ids in the list. At least one, and never an email address.</param>
    public AllowedReaders(string? userClaim, IEnumerable<string?> ids)
    {
        ArgumentNullException.ThrowIfNull(ids);
        _claim = string.IsNullOrWhiteSpace(userClaim) ? Subject : userClaim.Trim();
        if (_claim is not (Subject or EntraObjectId))
        {
            throw new InvalidOperationException(
                $"ChatLog:SignIn:UserClaim can't be '{_claim}'. Use '{Subject}' or '{EntraObjectId}', because other claims, such as an email address, can change hands.");
        }

        _ids = ids.Where(id => !string.IsNullOrWhiteSpace(id)).Select(id => Checked(id!.Trim())).ToHashSet(StringComparer.Ordinal);
        if (_ids.Count == 0)
        {
            throw new InvalidOperationException(
                "Set ChatLog:SignIn:AllowedUsers to at least one account id. The chat log page doesn't start without it.");
        }
    }

    /// <summary>True only for a signed-in account whose id, from the verified sign-in, is in the list.</summary>
    public bool Includes(ClaimsPrincipal user)
    {
        ArgumentNullException.ThrowIfNull(user);
        return user.Identity is { IsAuthenticated: true }
            && user.FindAll(_claim).ToList() is [var id]
            && _ids.Contains(_claim == EntraObjectId ? ObjectId(id.Value) ?? "" : id.Value);
    }

    private string Checked(string id)
    {
        if (_claim == EntraObjectId)
        {
            return ObjectId(id) ?? throw new InvalidOperationException(
                "ChatLog:SignIn:AllowedUsers must hold object ids from Microsoft Entra when ChatLog:SignIn:UserClaim is 'oid'.");
        }

        return id.Contains('@')
            ? throw new InvalidOperationException(
                "ChatLog:SignIn:AllowedUsers can't hold email addresses, because they can change hands. Use the provider's permanent id for each account.")
            : id;
    }

    private static string? ObjectId(string text) => Guid.TryParse(text, out var id) && id != Guid.Empty ? id.ToString("D") : null;
}
