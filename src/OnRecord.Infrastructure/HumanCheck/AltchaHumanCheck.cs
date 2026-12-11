using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using OnRecord.Application.Ports;

namespace OnRecord.Infrastructure.HumanCheck;

/// <summary>
/// Self-hosted proof of work in the ALTCHA format. The server picks a random salt (with an expiry) and a secret number,
/// and sends SHA-256(salt + number) signed with its key. The browser finds the number by trying them in turn, which
/// costs a person's browser a moment once per session and a script the same for every session it wants. Nothing is
/// loaded from a third party, and no cookie or personal data is involved.
/// </summary>
public sealed class AltchaHumanCheck : IHumanCheck
{
    public const string Algorithm = "SHA-256";

    private readonly byte[] _key;
    private readonly HumanCheckOptions _options;
    private readonly ISpentChallenges _spent;
    private readonly TimeProvider _time;

    public AltchaHumanCheck(byte[] key, HumanCheckOptions options, ISpentChallenges spent, TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (key.Length < 32)
        {
            throw new ArgumentException("The key must be at least 32 bytes.", nameof(key));
        }

        _key = key;
        _options = options ?? throw new ArgumentNullException(nameof(options));
        options.Validate();
        _spent = spent ?? throw new ArgumentNullException(nameof(spent));
        _time = time ?? TimeProvider.System;
    }

    public HumanChallenge CreateChallenge()
    {
        var expires = _time.GetUtcNow().AddMinutes(_options.ChallengeMinutes).ToUnixTimeSeconds();
        var salt = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(12)) + "?expires=" + expires.ToString(CultureInfo.InvariantCulture);
        var number = RandomNumberGenerator.GetInt32(0, (int)Math.Min(_options.MaxNumber + 1, int.MaxValue));
        var challenge = Hash(salt, number);
        return new HumanChallenge(Algorithm, challenge, salt, Sign(challenge), _options.MaxNumber);
    }

    public async Task<bool> VerifyAsync(string? solution, CancellationToken cancellationToken = default)
    {
        if (!TryRead(solution, out var algorithm, out var challenge, out var salt, out var signature, out var number)
            || algorithm != Algorithm
            || !FixedTimeEquals(Sign(challenge), signature)
            || !FixedTimeEquals(Hash(salt, number), challenge)
            || ExpiresAt(salt) is not { } expiresAt
            || expiresAt <= _time.GetUtcNow())
        {
            return false;
        }

        // Last, so only a valid solution is ever stored.
        return await _spent.TrySpendAsync(challenge, expiresAt, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The solver's side, for tests and tools: finds the number and returns the Base64 solution.</summary>
    public static string Solve(HumanChallenge challenge)
    {
        ArgumentNullException.ThrowIfNull(challenge);
        for (long n = 0; n <= challenge.MaxNumber; n++)
        {
            if (Hash(challenge.Salt, n) == challenge.Challenge)
            {
                return Encode(challenge, n);
            }
        }

        throw new InvalidOperationException("The challenge has no solution.");
    }

    /// <summary>The Base64 JSON an ALTCHA solver sends back.</summary>
    public static string Encode(HumanChallenge challenge, long number)
    {
        ArgumentNullException.ThrowIfNull(challenge);
        return Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(new
        {
            algorithm = challenge.Algorithm,
            challenge = challenge.Challenge,
            number,
            salt = challenge.Salt,
            signature = challenge.Signature,
        }));
    }

    private static string Hash(string salt, long number) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(salt + number.ToString(CultureInfo.InvariantCulture))));

    private string Sign(string challenge) =>
        Convert.ToHexStringLower(HMACSHA256.HashData(_key, Encoding.UTF8.GetBytes(challenge)));

    private static bool FixedTimeEquals(string expected, string actual) =>
        CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(expected), Encoding.ASCII.GetBytes(actual));

    /// <summary>The <c>expires</c> parameter (Unix seconds) in the salt's query string. The salt is signed with the challenge.</summary>
    private static DateTimeOffset? ExpiresAt(string salt)
    {
        var query = salt.IndexOf('?', StringComparison.Ordinal);
        if (query < 0)
        {
            return null;
        }

        foreach (var part in salt[(query + 1)..].Split('&'))
        {
            if (part.StartsWith("expires=", StringComparison.Ordinal)
                && long.TryParse(part["expires=".Length..], NumberStyles.None, CultureInfo.InvariantCulture, out var seconds)
                && seconds < 253_402_300_799)
            {
                return DateTimeOffset.FromUnixTimeSeconds(seconds);
            }
        }

        return null;
    }

    private static bool TryRead(
        string? solution,
        out string algorithm,
        out string challenge,
        out string salt,
        out string signature,
        out long number)
    {
        algorithm = challenge = salt = signature = "";
        number = -1;
        if (string.IsNullOrWhiteSpace(solution) || solution.Length > 2048)
        {
            return false;
        }

        try
        {
            using var json = JsonDocument.Parse(Convert.FromBase64String(solution.Trim()));
            var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("algorithm", out var a) || a.ValueKind != JsonValueKind.String
                || !root.TryGetProperty("challenge", out var c) || c.ValueKind != JsonValueKind.String
                || !root.TryGetProperty("salt", out var s) || s.ValueKind != JsonValueKind.String
                || !root.TryGetProperty("signature", out var g) || g.ValueKind != JsonValueKind.String
                || !root.TryGetProperty("number", out var n) || !n.TryGetInt64(out number) || number < 0)
            {
                return false;
            }

            algorithm = a.GetString()!;
            challenge = c.GetString()!;
            salt = s.GetString()!;
            signature = g.GetString()!;
            return challenge.Length == 64 && signature.Length == 64;
        }
        catch (Exception ex) when (ex is FormatException or JsonException)
        {
            return false;
        }
    }
}
