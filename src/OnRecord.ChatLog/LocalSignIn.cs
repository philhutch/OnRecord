using System.Net;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.HostFiltering;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.Options;

namespace OnRecord.ChatLog;

/// <summary>
/// Signs in a made-up "Local user" with no password, so that the page runs with nothing to set up. It can't reach a real
/// site: the app won't start with it outside Development, on an address that others can reach, or with a log in the cloud.
/// </summary>
public static class LocalSignIn
{
    private const string UserId = "local-user";

    public static AllowedReaders Readers { get; } = new("sub", [UserId]);

    public static void AddLocalSignIn(this AuthenticationBuilder authentication, WebApplicationBuilder builder, LogSource log)
    {
        ArgumentNullException.ThrowIfNull(authentication);
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(log);
        if (!builder.Environment.IsDevelopment())
        {
            throw Refused("the environment is Development");
        }

        if (!log.IsLocal)
        {
            throw Refused("the log is a SQLite file or the local storage emulator");
        }

        // A web page elsewhere can point its own name at this computer and then read what it answers. Its name gives it away.
        builder.Services.Configure<HostFilteringOptions>(options =>
        {
            options.AllowedHosts = ["localhost"];
            options.AllowEmptyHosts = false;
        });
        builder.Services.AddHostedService<OnlyOnThisComputer>();
        authentication.AddScheme<AuthenticationSchemeOptions, Handler>(SignIn.ChallengeScheme, null);
    }

    /// <summary>True for an address that only this computer can reach.</summary>
    public static bool IsOnThisComputer(string address)
    {
        var host = BindingAddress.Parse(address).Host;
        return host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            || (IPAddress.TryParse(host, out var ip) && IPAddress.IsLoopback(ip));
    }

    private static InvalidOperationException Refused(string unless) =>
        new($"ChatLog:SignIn:Provider 'local' has no password, so it only works when {unless}. Set a real provider instead (docs/chat-log-page.md).");

    private sealed class Handler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : SignOutAuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync() => Task.FromResult(AuthenticateResult.NoResult());

        protected override async Task HandleChallengeAsync(AuthenticationProperties properties)
        {
            var user = new ClaimsIdentity([new("sub", UserId), new("name", "Local user")], Scheme.Name, "name", roleType: null);
            await Context.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(user));
            Response.Redirect("/");
        }

        protected override Task HandleSignOutAsync(AuthenticationProperties? properties)
        {
            Response.Redirect(properties?.RedirectUri ?? "/");
            return Task.CompletedTask;
        }
    }

    /// <summary>Stops the app as soon as the server says where it listens, if anyone else could reach that.</summary>
    private sealed class OnlyOnThisComputer(IServer server) : IHostedLifecycleService
    {
        public Task StartedAsync(CancellationToken cancellationToken)
        {
            var addresses = server.Features.Get<IServerAddressesFeature>()?.Addresses ?? [];
            return addresses.All(IsOnThisComputer)
                ? Task.CompletedTask
                : throw Refused("the app listens only on this computer, such as http://localhost:5082");
        }

        public Task StartingAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task StoppingAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task StoppedAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
