using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using OnRecord.Application.Chat;
using OnRecord.Application.Ports;

namespace OnRecord.ChatApi.Tests;

/// <summary>Posts to /match on the real host, with the example person's record.</summary>
public sealed class MatchEndpointTests : IDisposable
{
    private static readonly string Postings = Path.Combine(AppContext.BaseDirectory, "examples", "postings");

    private readonly ExampleServer _server = new(settings: new() { ["Chat:Limits:PostingsPerClientPerHour"] = "3" });

    public void Dispose() => _server.Dispose();

    public static TheoryData<string> ExamplePostings =>
        [.. Directory.EnumerateFiles(Postings, "*.expected.txt").Select(f => Path.GetFileName(f)[..^".expected.txt".Length]).Order()];

    /// <summary>
    /// The made-up postings in examples/postings, each with every line that the visitor gets back. Read the lines in a failure
    /// before they become the expected ones: examples/postings/README.md says what they should show.
    /// </summary>
    [Theory]
    [MemberData(nameof(ExamplePostings))]
    public async Task An_example_posting_gives_exactly_the_expected_lines(string name)
    {
        var posting = await File.ReadAllTextAsync(Path.Combine(Postings, name + ".txt"));
        var expected = await File.ReadAllTextAsync(Path.Combine(Postings, name + ".expected.txt"));

        var body = await ReadAsync(await PostAsync(_server, posting));

        Assert.Equal("Matched", body.GetProperty("outcome").GetString());
        Assert.Equal(expected.ReplaceLineEndings("\n"), AsText(body));
    }

    [Fact]
    public void Every_example_posting_has_its_expected_lines()
    {
        var postings = Directory.EnumerateFiles(Postings, "*.txt").Select(f => Path.GetFileName(f)!).ToHashSet();

        Assert.All(postings, name => Assert.Contains(name.EndsWith(".expected.txt", StringComparison.Ordinal)
            ? name.Replace(".expected.txt", ".txt", StringComparison.Ordinal)
            : Path.ChangeExtension(name, ".expected.txt"), postings));
    }

    /// <summary>The lines as in the expected files, with the words that name a skill in square brackets.</summary>
    private static string AsText(JsonElement body)
    {
        var requirements = body.GetProperty("requirements").EnumerateArray()
            .Select(r => (r.GetProperty("niceToHave").GetBoolean() ? "nice to have  " : "required      ") + Marked(r));
        var skipped = body.GetProperty("skipped").EnumerateArray().Select(s => "skipped       " + s.GetString());
        return string.Concat(requirements.Concat(skipped).Select(line => line + "\n"));
    }

    private static string Marked(JsonElement requirement)
    {
        var text = requirement.GetProperty("text").GetString()!;
        foreach (var match in requirement.GetProperty("matches").EnumerateArray().Reverse())
        {
            int start = match.GetProperty("start").GetInt32(), length = match.GetProperty("length").GetInt32();
            var (words, skill) = (text.Substring(start, length), match.GetProperty("skill").GetString()!);
            text = $"{text[..start]}[{words}{(words.Equals(skill, StringComparison.OrdinalIgnoreCase) ? "" : $" = {skill}")}]{text[(start + length)..]}";
        }

        return text;
    }

    [Fact]
    public async Task Every_match_says_where_it_is_and_every_project_which_skills_it_shows()
    {
        var response = await PostAsync(_server, "Requirements\n- C# services running on Kubernetes\nNice to have\n- OAuth or OpenID Connect\n- Kafka\nBenefits\n- Free lunch");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ReadAsync(response);
        Assert.True(ConversationId.TryParse(body.GetProperty("conversationId").GetString(), out _));
        Assert.Equal(JsonValueKind.Null, body.GetProperty("answer").ValueKind);

        // Compared as JSON, because the page reads these names.
        const string expected = """
            [
              {
                "text": "C# services running on Kubernetes",
                "niceToHave": false,
                "matches": [
                  { "start": 0, "length": 2, "skill": "C#", "status": "Evidenced", "note": null },
                  { "start": 23, "length": 10, "skill": "Kubernetes", "status": "ListedWithoutEvidence", "note": "Used occasionally; no project on record." }
                ],
                "sources": [
                  { "kind": "project", "title": "Live migration of the order platform to Azure SQL", "anchor": "project-order-platform-migration", "skills": ["C#"] },
                  { "kind": "project", "title": "Multi-tenant sign-in and authorization", "anchor": "project-tenant-authorization", "skills": ["C#"] },
                  { "kind": "project", "title": "Reporting API for internal dashboards", "anchor": "project-reporting-api", "skills": ["C#"] }
                ],
                "related": null
              },
              {
                "text": "OAuth or OpenID Connect",
                "niceToHave": true,
                "matches": [
                  { "start": 0, "length": 5, "skill": "OAuth 2.0 / OpenID Connect", "status": "Evidenced", "note": null },
                  { "start": 9, "length": 14, "skill": "OAuth 2.0 / OpenID Connect", "status": "Evidenced", "note": null }
                ],
                "sources": [
                  { "kind": "project", "title": "Multi-tenant sign-in and authorization", "anchor": "project-tenant-authorization", "skills": ["OAuth 2.0 / OpenID Connect"] }
                ],
                "related": null
              },
              { "text": "Kafka", "niceToHave": true, "matches": [], "sources": [], "related": null }
            ]
            """;
        using var document = JsonDocument.Parse(expected);
        Assert.True(JsonElement.DeepEquals(document.RootElement, body.GetProperty("requirements")), body.GetProperty("requirements").GetRawText());
        Assert.Equal(["Free lunch"], body.GetProperty("skipped").EnumerateArray().Select(s => s.GetString()));
    }

    [Fact]
    public async Task The_chat_model_is_not_asked_unless_related_work_is_on()
    {
        await PostAsync(_server, "Requirements\n- C#\n- Kafka");

        Assert.Empty(_server.Model.Requests);
    }

    [Fact]
    public async Task Related_work_comes_back_in_the_records_own_words()
    {
        using var server = new ExampleServer(settings: new() { ["Chat:Match:RelatedWork:Enabled"] = "true" });
        server.Model.Enqueue(new ChatModelReply(
            [new ToolCallContent("1", "relate_lines", JsonSerializer.SerializeToElement(new
            {
                lines = new object[]
                {
                    new { line = 1, closest = new[] { "OAuth 2.0 / OpenID Connect" }, closest_sentence = 1, closest_starts = "Implemented OpenID Connect sign-in" },
                    new { line = 2, roles = new[] { "contoso" } },
                    new { line = 3 },
                },
            }))],
            ChatStopReason.ToolCalls,
            new ChatUsage(10, 5)));

        var body = await ReadAsync(await PostAsync(server, "Requirements\n- Experience with Okta\n- 5+ years of backend work\n- Kafka\n- Terraform"));

        // Compared as JSON, because the page reads these names.
        const string expected = """
            [
              [
                {
                  "link": "closest",
                  "skills": ["OAuth 2.0 / OpenID Connect"],
                  "quote": "Implemented OpenID Connect sign-in per tenant, with group-to-role mapping.",
                  "sources": [
                    { "kind": "project", "title": "Multi-tenant sign-in and authorization", "anchor": "project-tenant-authorization", "skills": ["OAuth 2.0 / OpenID Connect"] }
                  ],
                  "notes": []
                }
              ],
              [
                { "link": "related", "skills": [], "quote": null, "sources": [{ "kind": "role", "title": "Contoso Ltd., 2018 to now", "anchor": "role-contoso", "skills": [] }], "notes": [] }
              ],
              [],
              null
            ]
            """;
        using var document = JsonDocument.Parse(expected);
        var related = JsonSerializer.SerializeToElement(body.GetProperty("requirements").EnumerateArray().Select(r => r.GetProperty("related")));
        Assert.True(JsonElement.DeepEquals(document.RootElement, related), related.GetRawText());
    }

    [Theory]
    [InlineData("false")]
    [InlineData("true")]
    public async Task Works_while_the_chat_model_is_down(string relatedWork)
    {
        using var server = new ExampleServer(settings: new() { ["Chat:Match:RelatedWork:Enabled"] = relatedWork });
        server.Model.Fail = true;

        var response = await PostAsync(server, "C#");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var line = Assert.Single((await ReadAsync(response)).GetProperty("requirements").EnumerateArray());
        Assert.Equal(3, line.GetProperty("sources").GetArrayLength());
        Assert.Equal(JsonValueKind.Null, line.GetProperty("related").ValueKind);
    }

    [Fact]
    public async Task A_posting_without_requirements_says_what_to_try()
    {
        var response = await PostAsync(_server, "Contoso makes boxes.");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ReadAsync(response);
        Assert.Equal("NoRequirements", body.GetProperty("outcome").GetString());
        Assert.StartsWith("I couldn't find any requirements", body.GetProperty("answer").GetString(), StringComparison.Ordinal);
        Assert.Equal(["Contoso makes boxes."], body.GetProperty("skipped").EnumerateArray().Select(s => s.GetString()));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("  ")]
    [InlineData("https://contoso.example/jobs/12")]
    public async Task A_text_that_is_no_posting_is_a_bad_request(string? posting)
    {
        var response = await PostAsync(_server, posting);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await ReadAsync(response);
        Assert.Equal("Rejected", body.GetProperty("outcome").GetString());
        Assert.False(string.IsNullOrEmpty(body.GetProperty("answer").GetString()));
    }

    [Fact]
    public async Task Too_many_postings_get_429_and_questions_go_on()
    {
        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await PostAsync(_server, "C#")).StatusCode);
        }

        var fourth = await PostAsync(_server, "C#");

        Assert.Equal(HttpStatusCode.TooManyRequests, fourth.StatusCode);
        Assert.Equal("LimitReached", (await ReadAsync(fourth)).GetProperty("outcome").GetString());
        Assert.Equal(HttpStatusCode.OK, (await _server.CreateClient().PostAsJsonAsync("/chat", new { message = "Hi!" })).StatusCode);
    }

    [Fact]
    public async Task A_burst_from_one_visitor_gets_429_as_in_the_chat()
    {
        using var server = new ExampleServer(settings: new() { ["Chat:RateLimits:PerClientPerMinute"] = "1" });

        Assert.Equal(HttpStatusCode.OK, (await PostAsync(server, "C#")).StatusCode);
        var second = await PostAsync(server, "C#");

        Assert.Equal(HttpStatusCode.TooManyRequests, second.StatusCode);
        Assert.Equal(EdgeProtection.TooManyRequestsAnswer, (await ReadAsync(second)).GetProperty("answer").GetString());
    }

    [Fact]
    public async Task A_failing_store_gets_503_with_a_polite_answer()
    {
        using var server = new ExampleServer(configureServices: services => services.AddSingleton<IConversationLog, FailingLog>());

        var response = await PostAsync(server, "C#");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        var body = await ReadAsync(response);
        Assert.Equal("Unavailable", body.GetProperty("outcome").GetString());
        Assert.Equal(MatchEndpoint.UnavailableAnswer, body.GetProperty("answer").GetString());
    }

    [Fact]
    public async Task With_the_human_check_on_a_posting_needs_a_session_token_too()
    {
        using var server = new ExampleServer(settings: new() { ["Chat:HumanCheck:Provider"] = "altcha" });

        var response = await PostAsync(server, "C#");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(HumanCheckEndpoints.Scheme, response.Headers.WwwAuthenticate.ToString());
    }

    [Fact]
    public async Task A_question_after_a_posting_goes_on_in_its_conversation_without_its_text()
    {
        const string secret = "zebra crossing";
        using var server = new ExampleServer(settings: new() { ["Chat:SourceTags:0"] = "newsletter" });
        var id = (await ReadAsync(await PostAsync(server, $"Requirements\n- C# for a {secret}", source: "newsletter"))).GetProperty("conversationId").GetString();
        server.Model.Enqueue(new ChatModelReply([new TextContent("On three projects.")], ChatStopReason.Finished, new ChatUsage(10, 5)));

        var answer = await server.CreateClient().PostAsJsonAsync("/chat", new { message = "Where did Jordan use that?", conversationId = id });

        Assert.Equal(id, (await ReadAsync(answer)).GetProperty("conversationId").GetString());
        var sent = server.Model.Requests[0].Messages.SelectMany(m => m.Content).OfType<TextContent>().Select(t => t.Text).ToList();
        Assert.Equal(3, sent.Count);
        Assert.Equal("Skills on record that the posting names: C#.", sent[1]);
        Assert.DoesNotContain(sent, text => text.Contains(secret, StringComparison.Ordinal));

        // The owner's log has it all.
        Assert.True(ConversationId.TryParse(id, out var conversationId));
        var logged = (await server.Services.GetRequiredService<IConversationLog>().GetAsync(conversationId!.Value))!;
        Assert.Equal("newsletter", logged.Source?.Value);
        Assert.Contains(secret, logged.Turns[0].Question, StringComparison.Ordinal);
        Assert.Contains($"- C# for a {secret}", logged.Turns[0].Answer, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Chat:Match:MaxPostingLength")]
    [InlineData("Chat:Match:MaxRequirements")]
    [InlineData("Chat:Match:RelatedWork:TimeLimitSeconds")]
    [InlineData("Chat:Match:RelatedWork:MaxOutputTokens")]
    [InlineData("Chat:Limits:PostingsPerClientPerHour")]
    public void Refuses_to_start_with_a_limit_of_zero(string setting)
    {
        using var server = new ExampleServer(settings: new() { [setting] = "0" });

        Assert.Contains(setting, Assert.Throws<ArgumentOutOfRangeException>(() => server.CreateClient()).Message);
    }

    [Fact]
    public async Task The_swagger_page_has_a_posting_to_try()
    {
        using var server = new ExampleServer(environment: "Development");
        using var document = JsonDocument.Parse(await server.CreateClient().GetStringAsync("/openapi/v1.json"));

        var match = document.RootElement.GetProperty("paths").GetProperty("/match").GetProperty("post");

        Assert.Equal(["200", "400", "401", "429", "503"], match.GetProperty("responses").EnumerateObject().Select(response => response.Name).Order());
        var example = match.GetProperty("requestBody").GetProperty("content").GetProperty("application/json").GetProperty("example").GetProperty("posting").GetString();
        Assert.Equal("Matched", (await ReadAsync(await PostAsync(server, example))).GetProperty("outcome").GetString());
    }

    private static Task<HttpResponseMessage> PostAsync(ExampleServer server, string? posting, string? conversationId = null, string? source = null) =>
        server.CreateClient().PostAsJsonAsync("/match", new { posting, conversationId, source });

    private static Task<JsonElement> ReadAsync(HttpResponseMessage response) => response.Content.ReadFromJsonAsync<JsonElement>();

    private sealed class FailingLog : IConversationLog
    {
        public Task<Conversation?> GetAsync(ConversationId id, CancellationToken cancellationToken = default) => Task.FromResult<Conversation?>(null);

        public Task AppendAsync(ConversationId id, ConversationTurn turn, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("The disk is full.");
    }
}
