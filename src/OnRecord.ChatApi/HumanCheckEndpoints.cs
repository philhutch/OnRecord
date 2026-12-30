using System.Security.Cryptography;
using System.Text;
using OnRecord.Application.Chat;
using OnRecord.Application.Ports;
using OnRecord.Infrastructure.HumanCheck;

namespace OnRecord.ChatApi;

/// <summary>The body of POST /chat/session: the solved challenge, as the Base64 JSON an ALTCHA solver produces.</summary>
public sealed record SessionRequestBody(string? Solution);

/// <summary>The reply to POST /chat/session. Send <see cref="Token"/> in the X-OnRecord-Session header of POST /chat and POST /match.</summary>
public sealed record SessionResponseBody(string Token, DateTimeOffset ExpiresAt);

/// <summary>
/// The human check in front of POST /chat and POST /match (<c>Chat:HumanCheck</c>): GET /chat/challenge hands out a
/// proof-of-work puzzle, POST /chat/session swaps a solution for a signed session token, and both require the token.
/// </summary>
public static class HumanCheckEndpoints
{
    /// <summary>The <c>WWW-Authenticate</c> scheme a 401 names, so a front end knows to run the check.</summary>
    public const string Scheme = "OnRecord-HumanCheck";

    public const string CheckNeededAnswer = "Please let the page check that you're a person, then ask again.";

    public const string CheckFailedAnswer = "The check didn't pass. Please reload the page and try again.";

    /// <summary>Registers the check from settings. False when it is turned off (<c>Provider = none</c>).</summary>
    public static bool AddHumanCheck(this WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var options = builder.Configuration.GetSection("Chat:HumanCheck").Get<HumanCheckOptions>() ?? new HumanCheckOptions();
        var provider = (options.Provider ?? "").Trim().ToLowerInvariant();
        switch (provider)
        {
            case "none":
                return false;
            case "altcha" or "":
                break;
            default:
                throw new InvalidOperationException($"Unknown Chat:HumanCheck:Provider '{options.Provider}'. Use 'altcha' or 'none'.");
        }

        options.Validate();

        // One secret for both signatures (each gets its own derived key). Falls back to Chat:ClientKeySecret, then to
        // random bytes, in which case challenges and tokens don't survive a restart and visitors solve a new puzzle.
        // A blank value counts as unset, as it does for Chat:ClientKeySecret.
        var configured = string.IsNullOrWhiteSpace(options.Secret) ? builder.Configuration["Chat:ClientKeySecret"] : options.Secret;
        var secret = string.IsNullOrWhiteSpace(configured) ? RandomNumberGenerator.GetBytes(32) : Encoding.UTF8.GetBytes(configured);
        var services = builder.Services;
        services.AddSingleton(options);
        services.AddSingleton<IHumanCheck>(s => new AltchaHumanCheck(
            HumanCheckOptions.DeriveKey(secret, "altcha"), options, s.GetRequiredService<ISpentChallenges>(), s.GetRequiredService<TimeProvider>()));
        services.AddSingleton<ISessionTokens>(s => new SignedSessionTokens(
            HumanCheckOptions.DeriveKey(secret, "session"), TimeSpan.FromMinutes(options.SessionMinutes), s.GetRequiredService<TimeProvider>()));
        services.AddSingleton<StartVisitorSession>();
        return true;
    }

    public static void MapHumanCheck(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        app.MapGet("/chat/challenge", (HttpContext http, IHumanCheck check) =>
            {
                http.Response.Headers.CacheControl = "no-store";
                var challenge = check.CreateChallenge();
                // ALTCHA's field names, so an ALTCHA-compatible solver can read it as it is.
                return Results.Json(new
                {
                    algorithm = challenge.Algorithm,
                    challenge = challenge.Challenge,
                    maxnumber = challenge.MaxNumber,
                    salt = challenge.Salt,
                    signature = challenge.Signature,
                });
            })
            .RequireChatRateLimits()
            .WithTags("Human check")
            .WithSummary("Get a proof-of-work puzzle (ALTCHA format).")
            .WithDescription("Find the number n (0 to maxnumber) where SHA-256(salt + n) in hex equals challenge, then send the solution to POST /chat/session.");

        app.MapPost("/chat/session", async (SessionRequestBody? body, StartVisitorSession sessions, CancellationToken cancellationToken) =>
            {
                var token = await sessions.StartAsync(body?.Solution, cancellationToken);
                return token is null
                    ? Results.BadRequest(new ChatResponseBody(null, CheckFailedAnswer, [], ChatOutcome.Rejected))
                    : Results.Ok(new SessionResponseBody(token.Value, token.ExpiresAt));
            })
            .RequireChatRateLimits()
            .WithTags("Human check")
            .WithSummary("Swap a solved puzzle for a session token.")
            .WithDescription("solution is Base64 JSON with algorithm, challenge, number, salt and signature. Each puzzle works once.")
            .Produces<SessionResponseBody>(StatusCodes.Status200OK)
            .Produces<ChatResponseBody>(StatusCodes.Status400BadRequest);
    }

    /// <summary>Turns away a request without a valid session token: 401, naming <see cref="Scheme"/>.</summary>
    public static RouteHandlerBuilder RequireSessionToken(this RouteHandlerBuilder builder) =>
        builder.AddEndpointFilter(async (context, next) =>
        {
            var http = context.HttpContext;
            var token = http.Request.Headers[ChatHeaders.SessionToken].ToString();
            if (!http.RequestServices.GetRequiredService<ISessionTokens>().IsValid(token))
            {
                http.Response.Headers.WWWAuthenticate = Scheme;
                return Results.Json(new ChatResponseBody(null, CheckNeededAnswer, [], ChatOutcome.Rejected), statusCode: StatusCodes.Status401Unauthorized);
            }

            return await next(context);
        });
}
