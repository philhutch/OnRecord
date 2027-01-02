using Anthropic.Credentials;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using OnRecord.Infrastructure.AzureIdentity;
using OnRecord.Infrastructure.Chat;

namespace OnRecord.ChatLog;

/// <summary>
/// The sign-in, and the rule that every address needs a listed account unless the code exempts it. It is in the app, not in
/// front of it, so no hosting setting can turn it off.
/// </summary>
public static class SignIn
{
    /// <summary>The scheme that sends a visitor to sign in: the OpenID Connect provider, or the local sign-in.</summary>
    public const string ChallengeScheme = "sign-in";

    public const string SignOutPath = "/sign-out";
    public const string SwitchAccountPath = "/switch-account";

    /// <summary>Where a sign-out ends. It has no endpoint: without a sign-in, every address but the page says "signed out".</summary>
    private const string SignedOutPath = "/signed-out";

    private const string ClientAssertionType = "urn:ietf:params:oauth:client-assertion-type:jwt-bearer";

    /// <summary>What a Microsoft Entra app expects in a token from a managed identity that it trusts.</summary>
    private const string EntraTokenExchangeAudience = "api://AzureADTokenExchange";

    public static void AddSignIn(this WebApplicationBuilder builder, LogSource log)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(log);
        var settings = SignInSettings.From(builder.Configuration);
        var isLocal = settings.Provider == SignInSettings.LocalProvider;
        var readers = isLocal ? LocalSignIn.Readers : new AllowedReaders(settings.UserClaim, settings.AllowedUsers);

        // The keys that protect the cookie stay in memory: nothing to store or leak, and a restart asks for a new sign-in.
        builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();

        var authentication = builder.Services.AddAuthentication(options =>
        {
            options.DefaultScheme = CookieAuthenticationDefaults.AuthenticationScheme;
            options.DefaultChallengeScheme = ChallengeScheme;
        });
        authentication.AddCookie(options =>
        {
            // A browser only accepts a __Host- cookie over HTTPS, for this exact host. A developer's computer has no HTTPS.
            var development = builder.Environment.IsDevelopment();
            options.Cookie.Name = development ? "chat-log" : "__Host-chat-log";
            options.Cookie.SecurePolicy = development ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
            options.Cookie.HttpOnly = true;
            options.Cookie.SameSite = SameSiteMode.Lax;
            options.ExpireTimeSpan = TimeSpan.FromHours(8);
            options.SlidingExpiration = false;
        });
        if (isLocal)
        {
            authentication.AddLocalSignIn(builder, log);
        }
        else
        {
            authentication.AddOpenIdConnect(ChallengeScheme, options => Configure(options, settings));
        }

        // The list is checked on every request, not only at sign-in. The fallback covers every endpoint without a rule of
        // its own, and addresses that don't exist.
        var listed = new AuthorizationPolicyBuilder()
            .RequireAuthenticatedUser()
            .RequireAssertion(context => readers.Includes(context.User))
            .Build();
        builder.Services.AddAuthorizationBuilder().SetDefaultPolicy(listed).SetFallbackPolicy(listed);
        builder.Services.AddSingleton<IAuthorizationMiddlewareResultHandler, Refusals>();
    }

    /// <summary>Both are open to any signed-in account, so that someone who picked the wrong one can leave it.</summary>
    public static void MapSignOut(this WebApplication app)
    {
        app.MapGet(SignOutPath, () => Results.SignOut(
                new AuthenticationProperties { RedirectUri = SignedOutPath },
                [CookieAuthenticationDefaults.AuthenticationScheme, ChallengeScheme]))
            .RequireAuthorization(policy => policy.RequireAuthenticatedUser());

        app.MapGet(SwitchAccountPath, () =>
            {
                var properties = new AuthenticationProperties { RedirectUri = "/" };
                properties.SetParameter(OpenIdConnectParameterNames.Prompt, "select_account");
                return Results.Challenge(properties, [ChallengeScheme]);
            })
            .RequireAuthorization(policy => policy.RequireAuthenticatedUser());
    }

    private static void Configure(OpenIdConnectOptions options, SignInSettings settings)
    {
        options.Authority = settings.Authority;
        options.ClientId = settings.ClientId;
        options.ClientSecret = settings.ClientSecret;
        options.ResponseType = OpenIdConnectResponseType.Code; // With PKCE, which is on by default.
        options.MapInboundClaims = false; // Keeps the provider's own claim names, such as sub and oid.
        options.TokenValidationParameters.NameClaimType = "name";
        options.SignedOutRedirectUri = SignedOutPath;

        if (TokenSource(settings) is { } tokens)
        {
            // The handler would push the request to a provider that supports it, without the token that stands in for a secret.
            options.PushedAuthorizationBehavior = PushedAuthorizationBehavior.Disable;
            options.Events.OnAuthorizationCodeReceived = async context =>
            {
                context.TokenEndpointRequest!.ClientAssertionType = ClientAssertionType;
                context.TokenEndpointRequest.ClientAssertion = await tokens.GetIdentityTokenAsync(context.HttpContext.RequestAborted);
            };
        }

        options.Events.OnTokenValidated = context =>
        {
            // Lets the provider end the right session without asking which. Nothing else from the provider is kept.
            if (context.TokenEndpointResponse?.IdToken is { Length: > 0 } idToken)
            {
                context.Properties!.StoreTokens([new AuthenticationToken { Name = OpenIdConnectParameterNames.IdToken, Value = idToken }]);
            }

            return Task.CompletedTask;
        };
        options.Events.OnRedirectToIdentityProviderForSignOut = context =>
        {
            // Not every provider has an address to sign out at. The app's own sign-in has ended by now either way.
            if (string.IsNullOrEmpty(context.ProtocolMessage.IssuerAddress))
            {
                context.Response.Redirect(SignedOutPath);
                context.HandleResponse();
            }

            return Task.CompletedTask;
        };
        options.Events.OnRemoteFailure = async context =>
        {
            context.HttpContext.RequestServices.GetRequiredService<ILoggerFactory>()
                .CreateLogger("OnRecord.ChatLog.SignIn").LogWarning(context.Failure, "A sign-in didn't finish.");
            context.HandleResponse();
            await SmallPages.SignInFailedAsync(context.HttpContext);
        };
    }

    /// <summary>The same sources as the chat API's model sign-in, here for the token that stands in for a client secret.</summary>
    private static IIdentityTokenProvider? TokenSource(SignInSettings settings) => settings.TokenSource switch
    {
        SignInSettings.AzureManagedIdentitySource => AzureManagedIdentityTokenSource.Create(new WorkloadIdentitySettings
        {
            Audience = EntraTokenExchangeAudience,
            ManagedIdentityClientId = settings.ManagedIdentityClientId,
        }),
        SignInSettings.FileSource => new FileIdentityTokenProvider(settings.Path!),
        _ => null,
    };

    /// <summary>
    /// What someone without access gets. Only the page itself starts a sign-in; a script can't follow that redirect, so
    /// everything else says 401.
    /// </summary>
    private sealed class Refusals : IAuthorizationMiddlewareResultHandler
    {
        private readonly AuthorizationMiddlewareResultHandler _default = new();

        public Task HandleAsync(RequestDelegate next, HttpContext context, AuthorizationPolicy policy, PolicyAuthorizationResult result) =>
            result switch
            {
                { Forbidden: true } => SmallPages.NotListedAsync(context),
                { Challenged: true } when context.Request.Path != "/" => SmallPages.SignedOutAsync(context),
                _ => _default.HandleAsync(next, context, policy, result),
            };
    }
}
