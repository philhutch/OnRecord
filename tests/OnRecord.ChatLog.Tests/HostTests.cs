using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using OnRecord.Application.Chat;
using OnRecord.Application.Ports;

namespace OnRecord.ChatLog.Tests;

public sealed class HostTests
{
    private static readonly (string, string?)[] LocalSettings = [("environment", "Development"), ("ChatLog:SignIn:Provider", "local")];

    private static string StartupError(ChatLogApp app)
    {
        var error = Assert.ThrowsAny<Exception>(() => app.CreateClient());
        return (error is AggregateException { InnerException: { } inner } ? inner : error).Message;
    }

    [Theory]
    [InlineData("ChatLog:SignIn:Authority", "", "Set ChatLog:SignIn:Authority")]
    [InlineData("ChatLog:SignIn:Authority", "http://login.example.test", "https://")]
    [InlineData("ChatLog:SignIn:Authority", "https://login.microsoftonline.com", "one Microsoft Entra tenant")]
    [InlineData("ChatLog:SignIn:Authority", "https://login.microsoftonline.com/common/v2.0", "one Microsoft Entra tenant")]
    [InlineData("ChatLog:SignIn:Authority", "https://login.microsoftonline.com/Organizations/v2.0", "one Microsoft Entra tenant")]
    [InlineData("ChatLog:SignIn:Authority", "https://login.microsoftonline.com//common/v2.0", "one Microsoft Entra tenant")]
    [InlineData("ChatLog:SignIn:ClientId", " ", "Set ChatLog:SignIn:ClientId")]
    [InlineData("ChatLog:SignIn:AllowedUsers:0", "", "at least one account id")]
    [InlineData("ChatLog:SignIn:AllowedUsers:0", "jordan@example.com", "can't hold email addresses")]
    [InlineData("ChatLog:SignIn:UserClaim", "email", "can't be 'email'")]
    [InlineData("ChatLog:SignIn:UserClaim", "oid", "object ids from Microsoft Entra")]
    [InlineData("ChatLog:SignIn:TokenSource", "file", "Set ChatLog:SignIn:Path")]
    [InlineData("ChatLog:SignIn:TokenSource", "azure-managed-identity", "Set ChatLog:SignIn:ManagedIdentityClientId")]
    [InlineData("ChatLog:SignIn:TokenSource", "vault", "Unknown ChatLog:SignIn:TokenSource")]
    [InlineData("ChatLog:SignIn:Provider", "none", "Unknown ChatLog:SignIn:Provider")]
    [InlineData("ChatLog:SignIn:Provider", "local", "only works when the environment is Development")]
    [InlineData("Chat:Store:Provider", "memory", "never leaves the chat API")]
    [InlineData("Chat:Store:Provider", "files", "Unknown Chat:Store:Provider")]
    [InlineData("Chat:Log:RetentionDays", "0", "at least 1")]
    public async Task Does_not_start_with_a_setting_that_leaves_it_open_or_cannot_work(string key, string value, string message)
    {
        await using var app = new ChatLogApp((key, value));

        Assert.Contains(message, StartupError(app));
    }

    [Fact]
    public async Task Does_not_start_with_both_a_secret_and_a_token_source()
    {
        await using var app = new ChatLogApp(
            ("ChatLog:SignIn:ClientSecret", "made-up-value"), ("ChatLog:SignIn:TokenSource", "file"), ("ChatLog:SignIn:Path", "token"));

        Assert.Contains("not both", StartupError(app));
    }

    [Theory]
    [InlineData("Chat:Store:AzureTables:ServiceUri", "https://contoso.table.core.windows.net", true)]
    [InlineData("Chat:Store:AzureTables:ServiceUri", "https://contoso.table.core.windows.net", false)]
    [InlineData("Chat:Store:AzureTables:ConnectionString", "UseDevelopmentStorage=true;DevelopmentStorageProxyUri=http://contoso.example.test", true)]
    public async Task The_local_sign_in_never_opens_a_log_in_the_cloud(string key, string value, bool local)
    {
        (string, string?)[] store = [("Chat:Store:Provider", "azure-tables"), (key, value)];
        await using var app = new ChatLogApp(local ? [.. LocalSettings, .. store] : store);

        if (local)
        {
            Assert.Contains("only works when the log is a SQLite file or the local storage emulator", StartupError(app));
        }
        else
        {
            using var browser = app.Browser();
            Assert.Equal(HttpStatusCode.Redirect, (await browser.GetAsync("/")).StatusCode);
        }
    }

    [Theory]
    [InlineData("http://localhost:5082", true)]
    [InlineData("http://127.0.0.1:5082", true)]
    [InlineData("https://[::1]:5082", true)]
    [InlineData("http://0.0.0.0:8080", false)]
    [InlineData("http://[::]:8080", false)]
    [InlineData("http://*:8080", false)]
    [InlineData("http://+:8080", false)]
    [InlineData("http://192.168.1.20:5082", false)]
    [InlineData("http://localhost.example.test:5082", false)]
    [InlineData("http://unix:/tmp/chat-log.sock", false)]
    public void Knows_which_addresses_only_this_computer_can_reach(string address, bool expected) =>
        Assert.Equal(expected, LocalSignIn.IsOnThisComputer(address));

    [Theory]
    [InlineData("127.0.0.1", true)]
    [InlineData("0.0.0.0", false)]
    public async Task The_local_sign_in_stops_an_app_that_others_can_reach(string listen, bool starts)
    {
        await using var app = new ChatLogApp(LocalSettings);
        app.UseKestrel(kestrel => kestrel.Listen(IPAddress.Parse(listen), 0));

        if (starts)
        {
            app.StartServer();
        }
        else
        {
            Assert.Contains("listens only on this computer", Assert.ThrowsAny<Exception>(app.StartServer).ToString());
        }
    }

    [Fact]
    public async Task The_local_sign_in_needs_no_password_and_still_follows_the_rules()
    {
        await using var app = new ChatLogApp(LocalSettings);
        await app.ChatAsync(null, new ConversationTurn(app.Time.Now, "Has Jordan led a team?", "Yes.", []));
        using var browser = app.Browser("http://localhost:5082");

        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.GetAsync("/api/chats")).StatusCode);
        Assert.Equal("/", (await browser.GetAsync("/")).Headers.Location?.OriginalString);
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/")).StatusCode);
        var chats = await browser.GetStringAsync("/api/chats");
        Assert.Contains("Has Jordan led a team?", chats);
        Assert.Contains("\"reader\":\"Local user\"", chats);

        var signedOut = await browser.GetAsync((await browser.GetAsync(SignIn.SignOutPath)).Headers.Location);
        Assert.Contains("signed out of the chat log", await signedOut.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.GetAsync("/api/chats")).StatusCode);
    }

    [Theory]
    [InlineData("http://evil.example.test")]
    [InlineData("http://192.168.1.20:5082")]
    public async Task The_local_sign_in_answers_only_to_localhost(string address)
    {
        await using var app = new ChatLogApp(LocalSettings);
        using var browser = app.Browser(address);

        foreach (var path in new[] { "/", "/api/chats", "/health" })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await browser.GetAsync(path)).StatusCode);
        }
    }

    [Fact]
    public async Task Every_answer_says_not_to_store_index_or_run_anything_else()
    {
        await using var app = new ChatLogApp { Replace = services => services.AddSingleton<IConversationReader, NoAccess>() };
        await using var broken = new ChatLogApp();
        broken.Provider.IsDown = true;
        using var unlucky = broken.Browser();
        using var visitor = app.Browser();
        using var owner = await app.SignedInAsync();
        var error = await unlucky.GetAsync("/");
        Assert.Equal(HttpStatusCode.InternalServerError, error.StatusCode);
        Assert.Contains("Something went wrong", await error.Content.ReadAsStringAsync());

        foreach (var answer in new[]
        {
            error, await visitor.GetAsync("/"), await visitor.GetAsync("/health"), await visitor.GetAsync("/api/chats"),
            await owner.GetAsync("/"), await owner.GetAsync("/api/chats"), await owner.GetAsync("/nothing-here"),
        })
        {
            Assert.Equal("no-store", answer.Headers.CacheControl?.ToString());
            Assert.Equal("noindex, nofollow", Assert.Single(answer.Headers.GetValues("X-Robots-Tag")));
            Assert.Equal("nosniff", Assert.Single(answer.Headers.GetValues("X-Content-Type-Options")));
            Assert.Equal("max-age=31536000", Assert.Single(answer.Headers.GetValues("Strict-Transport-Security")));
            var policy = Assert.Single(answer.Headers.GetValues("Content-Security-Policy"));
            Assert.StartsWith("default-src 'none'; script-src 'self';", policy);
            Assert.DoesNotContain("unsafe", policy);
        }
    }

    [Fact]
    public async Task A_log_that_refuses_access_is_an_error_and_not_an_empty_list()
    {
        await using var app = new ChatLogApp { Replace = services => services.AddSingleton<IConversationReader, NoAccess>() };
        using var browser = await app.SignedInAsync();

        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await browser.GetAsync("/api/chats")).StatusCode);
        Assert.Contains(app.ServerLog, line => line.StartsWith("Error: The chat log can't be read.", StringComparison.Ordinal) && line.Contains("No access."));
    }

    [Fact]
    public async Task A_log_that_does_not_exist_yet_is_empty()
    {
        await using var app = new ChatLogApp();
        using var browser = await app.SignedInAsync();

        Assert.Contains("\"chats\":[]", await browser.GetStringAsync("/api/chats"));
        Assert.False(File.Exists(app.LogFile));
    }

    private sealed class NoAccess : IConversationReader
    {
        public Task<IReadOnlyList<Conversation>> ListAsync(DateTimeOffset startedSince, CancellationToken cancellationToken = default) =>
            throw new UnauthorizedAccessException("No access.");
    }
}
