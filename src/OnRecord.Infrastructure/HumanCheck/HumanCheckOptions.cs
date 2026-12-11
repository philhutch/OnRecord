using System.Security.Cryptography;
using System.Text;

namespace OnRecord.Infrastructure.HumanCheck;

/// <summary>Settings for the human check (<c>Chat:HumanCheck</c>).</summary>
public sealed class HumanCheckOptions
{
    /// <summary>
    /// How long a used challenge is remembered after it expires, so a cleanup on a server whose clock runs ahead can't
    /// forget it while another server still accepts it.
    /// </summary>
    public static readonly TimeSpan KeepSpentAfterExpiry = TimeSpan.FromMinutes(10);

    /// <summary>Shortest accepted <see cref="Secret"/>.</summary>
    public const int MinSecretLength = 32;

    /// <summary><c>altcha</c> (self-hosted proof of work, the default) or <c>none</c>.</summary>
    public string Provider { get; set; } = "altcha";

    /// <summary>
    /// Signs challenges and session tokens. Set the same value on every instance so a token from one is accepted by
    /// the others and survives restarts. Without it a new one is made each time the server starts, and visitors
    /// simply solve a new puzzle.
    /// </summary>
    public string? Secret { get; set; }

    /// <summary>
    /// The puzzle's size: the browser tries on average half this many hashes. 100,000 takes well under a second on a
    /// phone. Raise it to slow scripts down further.
    /// </summary>
    public long MaxNumber { get; set; } = 100_000;

    /// <summary>How long a challenge can be solved and used.</summary>
    public int ChallengeMinutes { get; set; } = 10;

    /// <summary>How long a session token lasts. The front end solves a new puzzle when it expires.</summary>
    public int SessionMinutes { get; set; } = 120;

    public void Validate()
    {
        if (MaxNumber < 1_000 || MaxNumber > 100_000_000)
        {
            throw new ArgumentOutOfRangeException(nameof(MaxNumber), "Chat:HumanCheck:MaxNumber must be between 1,000 and 100,000,000.");
        }

        if (ChallengeMinutes < 1 || SessionMinutes < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(SessionMinutes), "Chat:HumanCheck:ChallengeMinutes and SessionMinutes must be at least 1.");
        }

        if (!string.IsNullOrWhiteSpace(Secret) && Secret.Length < MinSecretLength)
        {
            throw new ArgumentException($"Chat:HumanCheck:Secret must be at least {MinSecretLength} characters.", nameof(Secret));
        }
    }

    /// <summary>
    /// A separate key for each use, derived from one secret, so a challenge signature can never pass as a token
    /// signature.
    /// </summary>
    public static byte[] DeriveKey(byte[] secret, string purpose) =>
        HMACSHA256.HashData(secret, Encoding.UTF8.GetBytes("onrecord/" + purpose));
}
