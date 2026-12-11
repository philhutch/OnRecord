namespace OnRecord.Application.Ports;

/// <summary>
/// A puzzle a browser solves to show it is a person's browser and not a script calling the API in bulk. The fields
/// follow the ALTCHA proof-of-work format, so any ALTCHA-compatible solver can answer it.
/// </summary>
public sealed record HumanChallenge(string Algorithm, string Challenge, string Salt, string Signature, long MaxNumber);

/// <summary>
/// A human check in front of every model call, so scripts can't spend the site owner's model credits. The default
/// adapter is self-hosted proof of work; a hosted check could be another adapter.
/// </summary>
public interface IHumanCheck
{
    HumanChallenge CreateChallenge();

    /// <summary>
    /// True when <paramref name="solution"/> solves a challenge this check made, that challenge hasn't expired and it
    /// hasn't been used before. A solved challenge is spent by this call, so it can't be used twice.
    /// </summary>
    Task<bool> VerifyAsync(string? solution, CancellationToken cancellationToken = default);
}

/// <summary>Remembers which challenges were already used, until they expire, so one solution can't be replayed.</summary>
public interface ISpentChallenges
{
    /// <summary>Marks <paramref name="challenge"/> as used. False when it was already used.</summary>
    Task<bool> TrySpendAsync(string challenge, DateTimeOffset expiresAt, CancellationToken cancellationToken = default);
}

/// <summary>A short-lived proof that the visitor passed the human check.</summary>
public sealed record SessionToken(string Value, DateTimeOffset ExpiresAt);

/// <summary>Issues and checks session tokens. Tokens are signed, so checking one needs no store.</summary>
public interface ISessionTokens
{
    SessionToken Issue();

    bool IsValid(string? token);
}
