using System.Net;
using System.Text;
using Anthropic.Credentials;
using Azure.Core;
using OnRecord.Application.Chat;
using OnRecord.Infrastructure.AzureIdentity;
using OnRecord.Infrastructure.Chat;

namespace OnRecord.Infrastructure.Tests.Chat;

/// <summary>Sign-in to the Claude API: API key and workload identity, against a stub HTTP handler (no network).</summary>
public class AnthropicClientFactoryTests
{
    private const string IdentityJwt = "header.jordan-identity.signature";
    private const string AccessToken = "short-lived-test-token";

    private static readonly Func<string, string?> NoEnvironment = _ => null;

    private static AnthropicAuthOptions WorkloadIdentity(Action<WorkloadIdentitySettings>? change = null)
    {
        var options = new AnthropicAuthOptions
        {
            Auth = "workload-identity",
            WorkloadIdentity = new WorkloadIdentitySettings
            {
                FederationRuleId = "fdrl_01contoso",
                OrganizationId = "00000000-0000-4000-8000-000000000001",
                ServiceAccountId = "svac_01contoso",
                TokenSource = "fake",
            },
        };
        change?.Invoke(options.WorkloadIdentity);
        return options;
    }

    private static Dictionary<string, Func<WorkloadIdentitySettings, IIdentityTokenProvider>> FakeSource(FakeIdentity identity) =>
        new() { ["fake"] = _ => identity };

    [Fact]
    public async Task Api_key_mode_sends_the_configured_key()
    {
        var handler = new StubHandler();
        var client = AnthropicClientFactory.Create(new AnthropicAuthOptions { ApiKey = "test-key" }, NoEnvironment, httpClient: new HttpClient(handler));

        await Ask(client);

        var request = Assert.Single(handler.Requests);
        Assert.EndsWith("/v1/messages", request.Path);
        Assert.Equal("test-key", request.ApiKey ?? request.Bearer);
    }

    [Fact]
    public async Task Workload_identity_exchanges_the_identity_token_and_sends_the_short_lived_token()
    {
        var handler = new StubHandler();
        var identity = new FakeIdentity();
        var client = AnthropicClientFactory.Create(WorkloadIdentity(), NoEnvironment, FakeSource(identity), new HttpClient(handler));

        await Ask(client);

        Assert.Equal(2, handler.Requests.Count);
        var exchange = handler.Requests[0];
        Assert.EndsWith("/v1/oauth/token", exchange.Path);
        Assert.Contains(IdentityJwt, exchange.Body);
        Assert.Contains("fdrl_01contoso", exchange.Body);
        Assert.Contains("svac_01contoso", exchange.Body);
        var call = handler.Requests[1];
        Assert.EndsWith("/v1/messages", call.Path);
        Assert.Equal(AccessToken, call.Bearer);
        Assert.Null(call.ApiKey);
        Assert.Equal(1, identity.Calls);
    }

    [Fact]
    public async Task File_token_source_reads_the_token_from_the_file()
    {
        var path = Path.Combine(Path.GetTempPath(), "onrecord-tests", Guid.NewGuid().ToString("N") + ".jwt");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path, IdentityJwt);
        try
        {
            var handler = new StubHandler();
            var options = WorkloadIdentity(w => { w.TokenSource = "file"; w.Path = path; });
            var client = AnthropicClientFactory.Create(options, NoEnvironment, httpClient: new HttpClient(handler));

            await Ask(client);

            Assert.Contains(IdentityJwt, handler.Requests[0].Body);
            Assert.Equal(AccessToken, handler.Requests[1].Bearer);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData("ANTHROPIC_API_KEY")]
    [InlineData("ANTHROPIC_AUTH_TOKEN")]
    public void Workload_identity_refuses_a_key_in_the_environment(string variable)
    {
        var error = Assert.Throws<InvalidOperationException>(() => AnthropicClientFactory.Create(
            WorkloadIdentity(), name => name == variable ? "leftover-test-key" : null, FakeSource(new FakeIdentity())));

        Assert.Contains(variable, error.Message);
        Assert.DoesNotContain("leftover", error.Message);
    }

    [Fact]
    public void Workload_identity_refuses_a_configured_key()
    {
        var options = WorkloadIdentity();
        options.ApiKey = "leftover-test-key";

        var error = Assert.Throws<InvalidOperationException>(() => AnthropicClientFactory.Create(options, NoEnvironment, FakeSource(new FakeIdentity())));

        Assert.Contains("Chat:Model:ApiKey", error.Message);
        Assert.DoesNotContain("leftover", error.Message);
    }

    [Theory]
    [InlineData("FederationRuleId")]
    [InlineData("OrganizationId")]
    [InlineData("TokenSource")]
    [InlineData("Path")]
    public void Workload_identity_needs_its_settings(string missing)
    {
        var options = WorkloadIdentity(w =>
        {
            if (missing == "Path") { w.TokenSource = "file"; w.Path = " "; }
            if (missing == "FederationRuleId") { w.FederationRuleId = ""; }
            if (missing == "OrganizationId") { w.OrganizationId = null; }
            if (missing == "TokenSource") { w.TokenSource = ""; }
        });

        var error = Assert.Throws<InvalidOperationException>(() => AnthropicClientFactory.Create(options, NoEnvironment, FakeSource(new FakeIdentity())));

        Assert.Contains(missing, error.Message);
    }

    [Fact]
    public void Rejects_an_unknown_token_source_and_lists_the_known_ones()
    {
        var error = Assert.Throws<InvalidOperationException>(() => AnthropicClientFactory.Create(
            WorkloadIdentity(w => w.TokenSource = "gcp"), NoEnvironment, FakeSource(new FakeIdentity())));

        Assert.Contains("'gcp'", error.Message);
        Assert.Contains("fake, file", error.Message);
    }

    [Fact]
    public void Rejects_an_unknown_auth_mode()
    {
        var error = Assert.Throws<InvalidOperationException>(() => AnthropicClientFactory.Create(
            new AnthropicAuthOptions { Auth = "oauth" }, NoEnvironment));

        Assert.Contains("'oauth'", error.Message);
    }

    [Theory]
    [InlineData(null, "API key")]
    [InlineData(" APIKEY ", "API key")]
    [InlineData("Workload-Identity", "workload identity (fake)")]
    public void Describes_the_mode_without_secrets(string? auth, string expected)
    {
        var options = WorkloadIdentity();
        options.Auth = auth;

        Assert.Equal(expected, AnthropicClientFactory.Describe(options));
    }

    [Theory]
    [InlineData("api://11111111-2222-3333-4444-555555555555", "api://11111111-2222-3333-4444-555555555555/.default")]
    [InlineData("api://contoso-claude/", "api://contoso-claude/.default")]
    [InlineData("api://contoso-claude/.default", "api://contoso-claude/.default")]
    public async Task Managed_identity_asks_for_the_configured_audience(string audience, string scope)
    {
        var credential = new FakeCredential();
        var provider = new ManagedIdentityTokenProvider(credential, audience);

        Assert.Equal("entra-token", await provider.GetIdentityTokenAsync());
        Assert.Equal([scope], credential.Scopes);
    }

    [Fact]
    public void Managed_identity_source_needs_an_audience()
    {
        var error = Assert.Throws<InvalidOperationException>(() => AzureManagedIdentityTokenSource.Create(new WorkloadIdentitySettings()));

        Assert.Contains("Audience", error.Message);
    }

    [Fact]
    public void Managed_identity_source_builds_a_provider_without_calling_azure()
    {
        var provider = AzureManagedIdentityTokenSource.Create(new WorkloadIdentitySettings
        {
            Audience = "api://contoso-claude",
            ManagedIdentityClientId = "99999999-0000-4000-8000-000000000000",
        });

        Assert.IsType<ManagedIdentityTokenProvider>(provider);
    }

    private static Task Ask(Anthropic.AnthropicClient client) =>
        new AnthropicChatModel(client, new AnthropicChatModelOptions { Model = "claude-opus-5-5", MaxOutputTokens = 16 })
            .CompleteAsync(new ChatRequest("Answer briefly.", [ChatMessage.User("Hi")], []));

    private sealed class FakeIdentity : IIdentityTokenProvider
    {
        public int Calls { get; private set; }

        public Task<string> GetIdentityTokenAsync(CancellationToken cancellationToken = default)
        {
            Calls++;
            return Task.FromResult(IdentityJwt);
        }
    }

    private sealed class FakeCredential : TokenCredential
    {
        public string[] Scopes { get; private set; } = [];

        public override Azure.Core.AccessToken GetToken(TokenRequestContext requestContext, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public override ValueTask<Azure.Core.AccessToken> GetTokenAsync(TokenRequestContext requestContext, CancellationToken cancellationToken)
        {
            Scopes = requestContext.Scopes;
            return ValueTask.FromResult(new Azure.Core.AccessToken("entra-token", DateTimeOffset.UtcNow.AddHours(1)));
        }
    }

    private sealed record SeenRequest(string Path, string Body, string? Bearer, string? ApiKey);

    private sealed class StubHandler : HttpMessageHandler
    {
        public List<SeenRequest> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
            var bearer = request.Headers.Authorization?.Scheme == "Bearer" ? request.Headers.Authorization.Parameter : null;
            var apiKey = request.Headers.TryGetValues("x-api-key", out var keys) ? keys.Single() : null;
            Requests.Add(new SeenRequest(request.RequestUri!.AbsolutePath, body, bearer, apiKey));

            var reply = request.RequestUri.AbsolutePath.EndsWith("/oauth/token", StringComparison.Ordinal)
                ? $$"""{ "access_token": "{{AccessToken}}", "token_type": "Bearer", "expires_in": 3600 }"""
                : """
                  {
                    "id": "msg_1", "type": "message", "role": "assistant", "model": "claude-opus-5-5",
                    "content": [ { "type": "text", "text": "Hello." } ],
                    "stop_reason": "end_turn", "stop_sequence": null,
                    "usage": { "input_tokens": 5, "output_tokens": 2 }
                  }
                  """;
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(reply, Encoding.UTF8, "application/json") };
        }
    }
}
