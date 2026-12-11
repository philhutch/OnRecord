using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using OnRecord.Application.Chat;
using OnRecord.Application.Ports;
using OnRecord.Infrastructure.HumanCheck;
using OnRecord.Infrastructure.Tests.Chat;

namespace OnRecord.Infrastructure.Tests;

public class HumanCheckTests
{
    private static readonly byte[] Key = Encoding.UTF8.GetBytes(new string('k', 32));
    private readonly ManualTime _time = new(new DateTimeOffset(2026, 3, 10, 12, 0, 0, TimeSpan.Zero));

    private AltchaHumanCheck Check(byte[]? key = null, ISpentChallenges? spent = null) =>
        new(key ?? Key, new HumanCheckOptions { MaxNumber = 5_000, ChallengeMinutes = 10 }, spent ?? new InMemorySpentChallenges(_time), _time);

    [Fact]
    public async Task A_solved_challenge_passes_once()
    {
        var check = Check();
        var solution = AltchaHumanCheck.Solve(check.CreateChallenge());

        Assert.True(await check.VerifyAsync(solution));
        Assert.False(await check.VerifyAsync(solution)); // replay
    }

    [Fact]
    public async Task A_challenge_expires()
    {
        var check = Check();
        var solution = AltchaHumanCheck.Solve(check.CreateChallenge());

        _time.Now = _time.Now.AddMinutes(11);
        Assert.False(await check.VerifyAsync(solution));
    }

    [Fact]
    public async Task A_challenge_signed_with_another_key_fails()
    {
        var solution = AltchaHumanCheck.Solve(Check(Encoding.UTF8.GetBytes(new string('x', 32))).CreateChallenge());

        Assert.False(await Check().VerifyAsync(solution));
    }

    [Theory]
    [InlineData("number")]
    [InlineData("salt")]
    [InlineData("signature")]
    [InlineData("algorithm")]
    public async Task A_tampered_solution_fails(string field)
    {
        var check = Check();
        var json = JsonNode.Parse(Convert.FromBase64String(AltchaHumanCheck.Solve(check.CreateChallenge())))!.AsObject();
        json[field] = field switch
        {
            "number" => json["number"]!.GetValue<long>() + 1,
            // A later expiry would need a new challenge hash, which needs the key to sign.
            "salt" => json["salt"]!.GetValue<string>().Replace("expires=", "expires=9", StringComparison.Ordinal),
            "signature" => new string('0', 64),
            _ => "SHA-1",
        };

        Assert.False(await check.VerifyAsync(Convert.ToBase64String(Encoding.UTF8.GetBytes(json.ToJsonString()))));
    }

    [Fact]
    public async Task Digits_cannot_be_moved_between_the_number_and_the_expiry()
    {
        var check = Check();
        JsonObject json;
        do
        {
            json = JsonNode.Parse(Convert.FromBase64String(AltchaHumanCheck.Solve(check.CreateChallenge())))!.AsObject();
        }
        while (json["number"]!.GetValue<long>() < 10);

        // salt + number is the same string either way, so the hash and signature still match; the expiry would grow.
        var number = json["number"]!.GetValue<long>().ToString(System.Globalization.CultureInfo.InvariantCulture);
        var salt = json["salt"]!.GetValue<string>();
        json["salt"] = salt + number[0];
        json["number"] = long.Parse(number[1..], System.Globalization.CultureInfo.InvariantCulture);
        Assert.False(await check.VerifyAsync(Encode(json)));

        // The same move against the expiry digits themselves, which a salt without the closing '&' allowed.
        json["salt"] = salt.TrimEnd('&') + number[0] + "&";
        Assert.False(await check.VerifyAsync(Encode(json)));
    }

    [Theory]
    [InlineData("\"5\"")]
    [InlineData("{}")]
    [InlineData("[]")]
    [InlineData("1.5")]
    [InlineData("-1")]
    [InlineData("true")]
    public async Task A_number_that_is_not_a_whole_number_fails_without_throwing(string number)
    {
        var check = Check();
        var json = JsonNode.Parse(Convert.FromBase64String(AltchaHumanCheck.Solve(check.CreateChallenge())))!.AsObject();
        json["number"] = JsonNode.Parse(number);

        Assert.False(await check.VerifyAsync(Encode(json)));
    }

    [Fact]
    public async Task A_solution_that_expires_while_it_is_being_recorded_fails()
    {
        var check = Check(spent: new SlowSpentChallenges(_time, TimeSpan.FromMinutes(11)));
        var solution = AltchaHumanCheck.Solve(check.CreateChallenge());

        Assert.False(await check.VerifyAsync(solution));
    }

    private static string Encode(JsonObject json) => Convert.ToBase64String(Encoding.UTF8.GetBytes(json.ToJsonString()));

    /// <summary>Records every challenge as new, but the clock moves on while it does.</summary>
    private sealed class SlowSpentChallenges(ManualTime time, TimeSpan delay) : ISpentChallenges
    {
        public Task<bool> TrySpendAsync(string challenge, DateTimeOffset expiresAt, CancellationToken cancellationToken = default)
        {
            time.Now += delay;
            return Task.FromResult(true);
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not base64!")]
    [InlineData("bnVsbA==")] // "null"
    [InlineData("e30=")] // "{}"
    public async Task Garbage_fails(string? solution) => Assert.False(await Check().VerifyAsync(solution));

    [Fact]
    public void The_challenge_follows_the_altcha_format()
    {
        var challenge = Check().CreateChallenge();

        Assert.Equal("SHA-256", challenge.Algorithm);
        Assert.Matches("^[0-9a-f]{64}$", challenge.Challenge);
        Assert.Matches("^[0-9a-f]{64}$", challenge.Signature);
        Assert.Matches(@"^[0-9a-f]{24}\?expires=\d+&$", challenge.Salt);
        Assert.Equal(5_000, challenge.MaxNumber);
    }

    [Fact]
    public void Session_tokens_are_signed_and_expire()
    {
        var tokens = new SignedSessionTokens(Key, TimeSpan.FromMinutes(120), _time);
        var token = tokens.Issue();

        Assert.True(tokens.IsValid(token.Value));
        Assert.Equal(_time.Now.AddMinutes(120), token.ExpiresAt);
        Assert.False(new SignedSessionTokens(Encoding.UTF8.GetBytes(new string('x', 32)), TimeSpan.FromMinutes(120), _time).IsValid(token.Value));
        var parts = token.Value.Split('.');
        Assert.False(tokens.IsValid(string.Join('.', parts[0], parts[1], (long.Parse(parts[2], System.Globalization.CultureInfo.InvariantCulture) + 3600).ToString(System.Globalization.CultureInfo.InvariantCulture), parts[3])));
        Assert.False(tokens.IsValid(null));
        Assert.False(tokens.IsValid("v1.a.b"));

        _time.Now = _time.Now.AddMinutes(121);
        Assert.False(tokens.IsValid(token.Value));
    }

    [Fact]
    public async Task Starting_a_session_needs_a_valid_solution()
    {
        var check = Check();
        var sessions = new StartVisitorSession(check, new SignedSessionTokens(Key, TimeSpan.FromMinutes(5), _time));

        Assert.Null(await sessions.StartAsync("e30="));
        Assert.NotNull(await sessions.StartAsync(AltchaHumanCheck.Solve(check.CreateChallenge())));
    }

    [Theory]
    [MemberData(nameof(DurableStores.Kinds), MemberType = typeof(DurableStores))]
    public async Task Durable_stores_refuse_a_spent_challenge_across_instances_until_it_expires(string kind)
    {
        var place = DurableStores.NewLocation(kind);
        var first = place.Spent(_time);
        var expires = _time.Now.AddMinutes(10);

        Assert.True(await first.TrySpendAsync(new string('a', 64), expires));
        Assert.False(await place.Spent(_time).TrySpendAsync(new string('a', 64), expires));
        Assert.True(await place.Spent(_time).TrySpendAsync(new string('b', 64), expires));

        _time.Now = _time.Now.AddMinutes(11);
        Assert.Equal(0, await ((OnRecord.Infrastructure.Chat.Storage.IStoreMaintenance)first).PurgeExpiredAsync()); // kept a while past expiry
        _time.Now = _time.Now.AddMinutes(10);
        Assert.Equal(2, await ((OnRecord.Infrastructure.Chat.Storage.IStoreMaintenance)first).PurgeExpiredAsync());
    }

    [Fact]
    public async Task Concurrent_uses_of_one_solution_pass_only_once()
    {
        var place = DurableStores.NewLocation("sqlite");
        var checks = Enumerable.Range(0, 4).Select(_ => Check(spent: place.Spent(_time))).ToList();
        var solution = AltchaHumanCheck.Solve(checks[0].CreateChallenge());

        var results = await Task.WhenAll(Enumerable.Range(0, 12).Select(i => Task.Run(() => checks[i % 4].VerifyAsync(solution))));

        Assert.Equal(1, results.Count(r => r));
    }
}
