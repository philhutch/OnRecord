using OnRecord.Application.Ports;

namespace OnRecord.Application.Chat;

/// <summary>
/// Turns a solved human check into a session token. The chat endpoint then only needs the token, so the visitor
/// solves one puzzle per session rather than one per question.
/// </summary>
public sealed class StartVisitorSession(IHumanCheck humanCheck, ISessionTokens tokens)
{
    private readonly IHumanCheck _humanCheck = humanCheck ?? throw new ArgumentNullException(nameof(humanCheck));
    private readonly ISessionTokens _tokens = tokens ?? throw new ArgumentNullException(nameof(tokens));

    /// <summary>A new token, or null when the solution is wrong, expired or already used.</summary>
    public async Task<SessionToken?> StartAsync(string? solution, CancellationToken cancellationToken = default) =>
        await _humanCheck.VerifyAsync(solution, cancellationToken).ConfigureAwait(false) ? _tokens.Issue() : null;
}
