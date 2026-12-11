using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using OnRecord.Application.Ports;

namespace OnRecord.Infrastructure.HumanCheck;

/// <summary>
/// Session tokens signed with HMAC-SHA-256: <c>v1.{random id}.{expiry, Unix seconds}.{signature}</c>. Checking one
/// needs only the key, so any instance that shares the key accepts it. The token says nothing about the visitor.
/// </summary>
public sealed class SignedSessionTokens : ISessionTokens
{
    private const string Version = "v1";

    private readonly byte[] _key;
    private readonly TimeSpan _lifetime;
    private readonly TimeProvider _time;

    public SignedSessionTokens(byte[] key, TimeSpan lifetime, TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (key.Length < 32)
        {
            throw new ArgumentException("The key must be at least 32 bytes.", nameof(key));
        }

        if (lifetime <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(lifetime), "The lifetime must be positive.");
        }

        _key = key;
        _lifetime = lifetime;
        _time = time ?? TimeProvider.System;
    }

    public SessionToken Issue()
    {
        var expiresAt = DateTimeOffset.FromUnixTimeSeconds(_time.GetUtcNow().Add(_lifetime).ToUnixTimeSeconds());
        var body = string.Join('.', Version, Base64Url(RandomNumberGenerator.GetBytes(16)), expiresAt.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture));
        return new SessionToken(body + "." + Sign(body), expiresAt);
    }

    public bool IsValid(string? token)
    {
        if (string.IsNullOrEmpty(token) || token.Length > 256)
        {
            return false;
        }

        var parts = token.Split('.');
        if (parts.Length != 4 || parts[0] != Version)
        {
            return false;
        }

        var body = string.Join('.', parts[0], parts[1], parts[2]);
        if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Sign(body)), Encoding.ASCII.GetBytes(parts[3])))
        {
            return false;
        }

        return long.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out var expires)
            && expires > _time.GetUtcNow().ToUnixTimeSeconds();
    }

    private string Sign(string body) => Base64Url(HMACSHA256.HashData(_key, Encoding.ASCII.GetBytes(body)));

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
