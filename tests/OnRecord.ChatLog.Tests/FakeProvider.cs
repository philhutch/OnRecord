using System.Collections.Specialized;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Web;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace OnRecord.ChatLog.Tests;

/// <summary>
/// A made-up OpenID Connect provider. It answers the app's own calls (settings, keys, code for token), and signs a visitor
/// in the way a browser would: follow the redirect, then post the code back.
/// </summary>
public sealed class FakeProvider : HttpMessageHandler
{
    public const string Issuer = "https://login.example.test/contoso";
    public const string ClientId = "chat-log-page";

    private static readonly RsaSecurityKey Key = new(RSA.Create(2048)) { KeyId = "real" };
    private static readonly RsaSecurityKey OtherKey = new(RSA.Create(2048)) { KeyId = "real" };
    private string? _idToken;

    /// <summary>Whether the provider has an address to sign out at.</summary>
    public bool CanSignOut { get; set; } = true;

    public bool IsDown { get; set; }

    /// <summary>Whether the provider takes the sign-in request from the app itself first. That call needs the app's secret.</summary>
    public bool TakesPushedRequests { get; set; }

    /// <summary>What the app sent in exchange for each code.</summary>
    public List<NameValueCollection> TokenRequests { get; } = [];

    /// <summary>The account that signs in, and everything that can be wrong with its token.</summary>
    public sealed record Account(string Sub, string? Oid = null)
    {
        public string Issuer { get; init; } = FakeProvider.Issuer;
        public string Audience { get; init; } = ClientId;
        public string? Nonce { get; init; }
        public bool SignedByProvider { get; init; } = true;
        public TimeSpan Age { get; init; }
        public string Email { get; init; } = "jordan@example.com";
    }

    /// <summary>Opens <paramref name="path"/>, signs in as <paramref name="account"/>, and returns the answer to the browser.</summary>
    public async Task<HttpResponseMessage> SignInAsync(HttpClient browser, Account account, string path = "/")
    {
        var redirect = await browser.GetAsync(path);
        Assert.Equal(HttpStatusCode.Redirect, redirect.StatusCode);
        var asked = Query(redirect.Headers.Location!);
        Assert.Equal(("code", "S256"), (asked["response_type"], asked["code_challenge_method"]));

        var now = DateTime.UtcNow - account.Age;
        _idToken = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = account.Issuer,
            Audience = account.Audience,
            IssuedAt = now,
            NotBefore = now,
            Expires = now.AddHours(1),
            SigningCredentials = new SigningCredentials(account.SignedByProvider ? Key : OtherKey, SecurityAlgorithms.RsaSha256),
            Claims = new Dictionary<string, object?>
            {
                ["sub"] = account.Sub,
                ["oid"] = account.Oid,
                ["name"] = "Jordan Sample",
                ["email"] = account.Email,
                ["nonce"] = account.Nonce ?? asked["nonce"],
            }.Where(claim => claim.Value is not null).ToDictionary(claim => claim.Key, claim => claim.Value!),
        });
        return await browser.PostAsync(new Uri(asked["redirect_uri"]!).PathAndQuery, new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["code"] = "the-code",
            ["state"] = asked["state"]!,
        }));
    }

    public static NameValueCollection Query(Uri address) => HttpUtility.ParseQueryString(address.Query);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (IsDown)
        {
            throw new HttpRequestException("The provider is down.");
        }

        object answer;
        switch (request.RequestUri!.AbsoluteUri)
        {
            case Issuer + "/.well-known/openid-configuration":
                var settings = new Dictionary<string, object>
                {
                    ["issuer"] = Issuer,
                    ["authorization_endpoint"] = Issuer + "/authorize",
                    ["token_endpoint"] = Issuer + "/token",
                    ["jwks_uri"] = Issuer + "/keys",
                };
                if (CanSignOut)
                {
                    settings["end_session_endpoint"] = Issuer + "/sign-out";
                }

                if (TakesPushedRequests)
                {
                    settings["pushed_authorization_request_endpoint"] = Issuer + "/push";
                }

                answer = settings;
                break;
            case Issuer + "/keys":
                var key = Key.Rsa.ExportParameters(includePrivateParameters: false);
                answer = new
                {
                    keys = new[] { new { kty = "RSA", use = "sig", kid = Key.KeyId, n = Base64UrlEncoder.Encode(key.Modulus), e = Base64UrlEncoder.Encode(key.Exponent) } },
                };
                break;
            case Issuer + "/token":
                TokenRequests.Add(HttpUtility.ParseQueryString(await request.Content!.ReadAsStringAsync(cancellationToken)));
                answer = new { access_token = "unused", token_type = "Bearer", expires_in = 3600, id_token = _idToken };
                break;
            default:
                return new HttpResponseMessage(HttpStatusCode.NotFound);
        }

        return new HttpResponseMessage { Content = JsonContent.Create(answer) };
    }
}
