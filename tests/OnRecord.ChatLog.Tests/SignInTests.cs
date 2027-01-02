using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using OnRecord.Application.Chat;
using static OnRecord.ChatLog.Tests.FakeProvider;

namespace OnRecord.ChatLog.Tests;

/// <summary>Only a listed account gets in, and nothing else says anything about the log.</summary>
public sealed class SignInTests
{
    private const string Secret = "Does Jordan know Kubernetes?";
    private static readonly string[] Probes = ["/health", "/alive"];

    /// <summary>Every address in the app, read from the app itself, so that a new one is covered by itself.</summary>
    private static IEnumerable<string> Addresses(ChatLogApp app) =>
        app.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Select(endpoint => "/" + endpoint.RoutePattern.RawText!.TrimStart('/'))
            .Concat(["/nothing-here", "/api/nothing-here", "/appsettings.json", "/favicon.ico"]);

    private static ConversationTurn Turn(ChatLogApp app) => new(app.Time.Now, Secret, "That isn't on record.", []);

    [Fact]
    public async Task Every_address_but_the_probes_needs_a_sign_in()
    {
        await using var app = new ChatLogApp();
        await app.ChatAsync(null, Turn(app));
        using var browser = app.Browser();

        Assert.Contains("/api/chats", Addresses(app));
        foreach (var address in Addresses(app))
        {
            var answer = await browser.GetAsync(address);
            var expected = address == "/" ? HttpStatusCode.Redirect
                : Probes.Contains(address) ? HttpStatusCode.OK
                : HttpStatusCode.Unauthorized;
            Assert.Equal((address, expected), (address, answer.StatusCode));
            Assert.DoesNotContain(Secret, await answer.Content.ReadAsStringAsync());
            if (address == "/")
            {
                Assert.StartsWith(Issuer + "/authorize?", answer.Headers.Location!.AbsoluteUri);
            }
        }
    }

    [Fact]
    public async Task An_account_that_is_not_listed_gets_in_nowhere()
    {
        await using var app = new ChatLogApp();
        await app.ChatAsync(null, Turn(app));
        // The same name and email address as the listed account: only the id counts.
        using var browser = await app.SignedInAsync(new Account("someone-else", Oid: ChatLogApp.Listed));

        foreach (var address in Addresses(app).Except([.. Probes, SignIn.SignOutPath, SignIn.SwitchAccountPath]))
        {
            var answer = await browser.GetAsync(address);
            Assert.Equal((address, HttpStatusCode.Forbidden), (address, answer.StatusCode));
            Assert.DoesNotContain(Secret, await answer.Content.ReadAsStringAsync());
        }

        // Leaving for another account asks which one, or the provider would pick the same one again.
        var other = await browser.GetAsync(SignIn.SwitchAccountPath);
        Assert.Equal("select_account", Query(other.Headers.Location!)["prompt"]);
    }

    [Fact]
    public async Task A_listed_account_reads_the_chats()
    {
        await using var app = new ChatLogApp();
        SourceTag.TryParse("newsletter", out var newsletter);
        var chat = await app.ChatAsync(newsletter,
            new ConversationTurn(app.Time.Now.AddMinutes(-3), "¿Azure?", "Sí, en Contoso.", ["check_question"]) { HistoryNote = "Yes, at Contoso.", ReplyKind = ChatReplyKind.Record },
            Turn(app) with { ReplyKind = ChatReplyKind.Unknown });
        var posting = await app.ChatAsync(null, new ConversationTurn(app.Time.Now.AddMinutes(-1), "C#", "1 of 1", ["match_job_posting"]) { HistoryNote = "C#." });
        await app.ChatAsync(null, new ConversationTurn(app.Time.Now.AddDays(-91), "Too old", "A", []));
        using var browser = await app.SignedInAsync();

        foreach (var (file, type) in new[] { ("/", "text/html"), ("/chat-log.js", "text/javascript"), ("/chat-log.css", "text/css"), ("/onrecord.css", "text/css") })
        {
            Assert.Equal((file, type), (file, (await browser.GetAsync(file)).EnsureSuccessStatusCode().Content.Headers.ContentType?.MediaType));
        }

        var list = JsonDocument.Parse(await browser.GetStringAsync("/api/chats")).RootElement;

        Assert.Equal("Jordan Sample", list.GetProperty("reader").GetString());
        Assert.Equal(90, list.GetProperty("retentionDays").GetInt32());
        var chats = list.GetProperty("chats").EnumerateArray().ToList();
        Assert.Equal([posting.Value, chat.Value], chats.Select(c => c.GetProperty("id").GetString()));
        Assert.Equal([null, "newsletter"], chats.Select(c => c.GetProperty("source").GetString()));
        Assert.True(chats[0].GetProperty("turns")[0].GetProperty("jobPosting").GetBoolean());
        var turns = chats[1].GetProperty("turns");
        Assert.Equal("¿Azure?", turns[0].GetProperty("question").GetString());
        Assert.Equal("Sí, en Contoso.", turns[0].GetProperty("answer").GetString());
        Assert.Equal("Yes, at Contoso.", turns[0].GetProperty("draft").GetString());
        Assert.Equal("check_question", turns[0].GetProperty("lookups")[0].GetString());
        Assert.Equal([false, true], turns.EnumerateArray().Select(t => t.GetProperty("unanswered").GetBoolean()));
        Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync("/nothing-here")).StatusCode);

        // The server's own log may say that someone asked for the chats, never what is in them.
        Assert.NotEmpty(app.ServerLog);
        Assert.DoesNotContain(app.ServerLog, line => line.Contains("Kubernetes") || line.Contains("Contoso."));
    }

    public static TheoryData<string> BadTokens => ["another tenant", "another app", "another sign-in", "another key", "expired"];

    [Theory]
    [MemberData(nameof(BadTokens))]
    public async Task A_token_that_is_not_from_this_sign_in_is_refused(string problem)
    {
        await using var app = new ChatLogApp();
        using var browser = app.Browser();
        var account = new Account(ChatLogApp.Listed);

        var answer = await app.Provider.SignInAsync(browser, problem switch
        {
            "another tenant" => account with { Issuer = "https://login.example.test/fabrikam" },
            "another app" => account with { Audience = "another-app" },
            "another sign-in" => account with { Nonce = "made-up" },
            "another key" => account with { SignedByProvider = false },
            _ => account with { Age = TimeSpan.FromHours(3) },
        });

        Assert.Equal(HttpStatusCode.BadRequest, answer.StatusCode);
        Assert.Contains("didn't finish", await answer.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.GetAsync("/api/chats")).StatusCode);
    }

    [Fact]
    public async Task Another_browser_cannot_finish_a_sign_in()
    {
        await using var app = new ChatLogApp();
        using var browser = app.Browser();
        using var other = app.Browser();
        var state = Query((await browser.GetAsync("/")).Headers.Location!)["state"]!;

        var answer = await other.PostAsync("/signin-oidc", new FormUrlEncodedContent(new Dictionary<string, string> { ["code"] = "the-code", ["state"] = state }));

        Assert.Equal(HttpStatusCode.BadRequest, answer.StatusCode);
        Assert.Empty(app.Provider.TokenRequests);
    }

    [Fact]
    public async Task An_Entra_account_is_matched_by_its_object_id()
    {
        var id = Guid.NewGuid();
        await using var app = new ChatLogApp(("ChatLog:SignIn:UserClaim", "oid"), ("ChatLog:SignIn:AllowedUsers:0", id.ToString("B").ToUpperInvariant()));

        using var listed = await app.SignedInAsync(new Account("anything", Oid: id.ToString()));
        Assert.Equal(HttpStatusCode.OK, (await listed.GetAsync("/api/chats")).StatusCode);

        // The id in another claim doesn't count, nor does a token without one.
        using var other = await app.SignedInAsync(new Account(id.ToString(), Oid: Guid.NewGuid().ToString()));
        Assert.Equal(HttpStatusCode.Forbidden, (await other.GetAsync("/api/chats")).StatusCode);
        using var none = await app.SignedInAsync(new Account(id.ToString()));
        Assert.Equal(HttpStatusCode.Forbidden, (await none.GetAsync("/api/chats")).StatusCode);
    }

    [Fact]
    public async Task A_sign_in_lasts_eight_hours_even_when_it_is_used()
    {
        await using var app = new ChatLogApp();
        using var browser = await app.SignedInAsync();

        app.Time.Now = app.Time.Now.AddHours(7.9);
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/api/chats")).StatusCode);

        app.Time.Now = app.Time.Now.AddHours(0.2);
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.GetAsync("/api/chats")).StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await browser.GetAsync("/")).StatusCode);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Signing_out_ends_the_sign_in_here_and_at_a_provider_that_supports_it(bool supported)
    {
        await using var app = new ChatLogApp();
        app.Provider.CanSignOut = supported;
        using var browser = await app.SignedInAsync();

        var answer = await browser.GetAsync(SignIn.SignOutPath);

        Assert.Equal(HttpStatusCode.Redirect, answer.StatusCode);
        var next = answer.Headers.Location!;
        if (supported)
        {
            Assert.StartsWith(Issuer + "/sign-out?", next.AbsoluteUri);
            Assert.NotEmpty(Query(next)["id_token_hint"]!);
            next = new Uri(Query(next)["post_logout_redirect_uri"]! + "?state=" + Uri.EscapeDataString(Query(next)["state"]!));
            Assert.Equal("log.example.test", next.Host);
            next = (await browser.GetAsync(next.PathAndQuery)).Headers.Location!;
        }

        var signedOut = await browser.GetAsync(next);
        Assert.Contains("signed out of the chat log", await signedOut.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.GetAsync("/api/chats")).StatusCode);
    }

    [Fact]
    public async Task A_client_secret_goes_to_the_provider_and_no_further()
    {
        await using var app = new ChatLogApp(("ChatLog:SignIn:ClientSecret", "made-up-value"));
        using var browser = await app.SignedInAsync();

        var request = Assert.Single(app.Provider.TokenRequests);
        Assert.Equal(("made-up-value", null), (request["client_secret"], request["client_assertion"]));
        Assert.NotEmpty(request["code_verifier"]!);
        Assert.DoesNotContain(app.ServerLog, line => line.Contains("made-up-value"));
    }

    [Fact]
    public async Task A_token_file_stands_in_for_a_secret_and_is_read_for_every_sign_in()
    {
        var file = Path.GetTempFileName();
        try
        {
            await using var app = new ChatLogApp(("ChatLog:SignIn:TokenSource", "file"), ("ChatLog:SignIn:Path", file));
            app.Provider.TakesPushedRequests = true; // Not used, because that call would go without the token.
            await File.WriteAllTextAsync(file, "first");
            using var first = await app.SignedInAsync();
            await File.WriteAllTextAsync(file, "second");
            using var second = await app.SignedInAsync();

            Assert.Equal(["first", "second"], app.Provider.TokenRequests.Select(r => r["client_assertion"]));
            Assert.All(app.Provider.TokenRequests, r =>
            {
                Assert.Equal("urn:ietf:params:oauth:client-assertion-type:jwt-bearer", r["client_assertion_type"]);
                Assert.Null(r["client_secret"]);
            });
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public async Task Behind_a_proxy_that_ends_https_the_way_back_starts_with_https()
    {
        await using var app = new ChatLogApp();
        using var browser = app.Browser("http://log.example.test");
        browser.DefaultRequestHeaders.Add("X-Forwarded-Proto", "https");
        browser.DefaultRequestHeaders.Add("X-Forwarded-Host", "evil.example.test");

        var answer = await browser.GetAsync("/");

        Assert.Equal("https://log.example.test/signin-oidc", Query(answer.Headers.Location!)["redirect_uri"]);
    }

    [Fact]
    public async Task The_sign_in_cookie_stays_on_this_site_over_https_and_out_of_scripts()
    {
        await using var app = new ChatLogApp();

        var done = await app.Provider.SignInAsync(app.Browser(), new Account(ChatLogApp.Listed));

        var cookie = Assert.Single(done.Headers.GetValues("Set-Cookie"), c => c.StartsWith("__Host-chat-log=", StringComparison.Ordinal));
        Assert.Contains("; path=/; secure; samesite=lax; httponly", cookie);
        Assert.DoesNotContain("domain=", cookie);
        Assert.DoesNotContain("expires=", cookie);
    }
}
