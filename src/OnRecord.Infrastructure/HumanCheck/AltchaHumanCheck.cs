using System.Globalization;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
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
public sealed partial class AltchaHumanCheck : IHumanCheck
{
    public const string Algorithm = "SHA-256";

    /// <summary>
    /// The only salt this check makes and accepts: 24 hex digits, the expiry, and a closing <c>&amp;</c>. Because the
    /// hash input is salt + number and the number is digits only, the closing <c>&amp;</c> fixes where one ends and
    /// the other starts, so digits can't be moved between the number and the expiry without changing the hash.
    /// </summary>
    [GeneratedRegex(@"^[0-9a-f]{24}\?expires=([0-9]{1,12})&$", RegexOptions.CultureInvariant)]
    private static partial Regex SaltShape();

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
        var salt = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(12)) + "?expires=" + expires.ToString(CultureInfo.InvariantCulture) + "&";
        var number = RandomNumberGenerator.GetInt32(0, (int)Math.Min(_options.MaxNumber + 1, int.MaxValue));
        var challenge = Hash(salt, number);
        return new HumanChallenge(Algorithm, challenge, salt, Sign(challenge), _options.MaxNumber);
    }

    public async Task<bool> VerifyAsync(string? solution, CancellationToken cancellationToken = default)
    {
        if (!TryRead(solution, out var algorithm, out var challenge, out var salt, out var signature, out var number)
            || algorithm != Algorithm
            || number > _options.MaxNumber
            || ExpiresAt(salt) is not { } expiresAt
            || !FixedTimeEquals(Sign(challenge), signature)
            || !FixedTimeEquals(Hash(salt, number), challenge)
            || expiresAt <= _time.GetUtcNow())
        {
            return false;
        }

        // Last, so only a valid solution is ever stored. Expiry is checked again afterwards: a request that waited
        // past the expiry for the store must fail, even if a cleanup had already forgotten an earlier use.
        return await _spent.TrySpendAsync(challenge, expiresAt, cancellationToken).ConfigureAwait(false)
            && expiresAt > _time.GetUtcNow();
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

    /// <summary>The expiry (Unix seconds) in a salt of the one accepted shape, or null. The salt is covered by the signature.</summary>
    private static DateTimeOffset? ExpiresAt(string salt)
    {
        var match = SaltShape().Match(salt);
        return match.Success
            && long.TryParse(match.Groups[1].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds)
            && seconds < 253_402_300_799
                ? DateTimeOffset.FromUnixTimeSeconds(seconds)
                : null;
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
                || !root.TryGetProperty("number", out var n) || n.ValueKind != JsonValueKind.Number
                || !n.TryGetInt64(out number) || number < 0)
            {
                return false;
            }

            algorithm = a.GetString()!;
            challenge = c.GetString()!;
            salt = s.GetString()!;
            signature = g.GetString()!;
            return challenge.Length == 64 && signature.Length == 64;
        }
        catch (Exception ex) when (ex is FormatException or JsonException or InvalidOperationException)
        {
            return false;
        }
    }
}
