using System.Text.Json;
using OnRecord.Application.Chat;
using OnRecord.Application.Ports;
using OnRecord.Application.Queries;
using OnRecord.Application.Search;
using OnRecord.Application.Tools;
using OnRecord.Domain.Knowledge;

namespace OnRecord.Application.Tests;

/// <summary>The local search, and what the chat does with its hints.</summary>
public class RecordSearchTests
{
    private const string OtherWords = "How were customers kept apart?";

    private readonly FakeGuard _guard = new();
    private readonly FakeLog _log = new();

    /// <summary>Three projects, skills and roles. Only the tenant project is close in meaning to <see cref="OtherWords"/>.</summary>
    private static KnowledgeBase Knowledge()
    {
        var knowledge = RecordQueriesTests.Knowledge();
        return knowledge with
        {
            Projects =
            [
                .. knowledge.Projects.Select(p => p.Id == "platform"
                    ? p with { Story = "## How\n\n- Tenant filters on every query.\n- Rolled out in stages." }
                    : p),
            ],
        };
    }

    private static RecordSearch Search(KnowledgeBase knowledge, ITextEmbedder embedder, Action<Exception>? onFailure = null) =>
        new(knowledge, embedder, onFailure);

    private (AnswerVisitorQuestion Chat, ScriptedModel Model) Chat(RecordSearch? search, params ChatModelReply[] replies)
    {
        var knowledge = Knowledge();
        var model = new ScriptedModel(replies);
        return (new AnswerVisitorQuestion(
            model, new RecordToolbox(new RecordQueries(knowledge), knowledge, search: search), _guard, _log, knowledge, new ChatOptions(), search: search), model);
    }

    [Fact]
    public void Finds_a_project_by_meaning_when_no_word_is_shared()
    {
        var search = Search(Knowledge(), new TopicEmbedder("tenant", "customers kept apart"));

        Assert.Equal([new SearchHint(SearchHintKind.Project, "platform")], search.Find(OtherWords));
    }

    [Fact]
    public void Finds_nothing_when_nothing_is_close()
    {
        var search = Search(Knowledge(), new TopicEmbedder("tenant", "customers kept apart"));

        Assert.Empty(search.Find("Do you play the piano?"));
    }

    [Fact]
    public void Shared_words_alone_are_not_enough()
    {
        // Otherwise one ordinary word in common would send the model to the wrong work.
        var search = Search(Knowledge(), new TopicEmbedder("nothing here"));

        Assert.Empty(search.Find("Which stages did the tenant filters go through on every query?"));
    }

    [Fact]
    public void Shared_words_put_the_better_of_two_close_matches_first()
    {
        var knowledge = Knowledge() with
        {
            Projects =
            [
                new Project("a", "First", "contoso", null, null, [], "Tenant work.", ""),
                new Project("b", "Second", "contoso", null, null, [], "Tenant work with barcode scanners.", ""),
            ],
        };

        var hints = Search(knowledge, new TopicEmbedder("tenant")).Find("Which tenant had barcode scanners?");

        Assert.Equal(["b", "a"], hints.Select(h => h.Id));
    }

    [Fact]
    public void Returns_each_source_once_and_three_at_most()
    {
        var knowledge = Knowledge() with
        {
            Projects = [.. Enumerable.Range(1, 5).Select(i => new Project($"p{i}", $"Tenant {i}", "contoso", null, null, [], "Tenant work.", "Tenant one.\n\nTenant two."))],
        };

        var hints = Search(knowledge, new TopicEmbedder("tenant")).Find("tenant");

        Assert.Equal(["p1", "p2", "p3"], hints.Select(h => h.Id));
    }

    [Fact]
    public void Never_suggests_a_skill()
    {
        var knowledge = Knowledge() with { Projects = [], Roles = [] };

        Assert.Empty(Search(knowledge, new TopicEmbedder("Kubernetes", "container orchestration")).Find("Any container orchestration?"));
    }

    [Fact]
    public void Reports_a_failed_search_and_finds_nothing()
    {
        var embedder = new TopicEmbedder("tenant");
        var failures = new List<Exception>();
        var search = Search(Knowledge(), embedder, failures.Add);
        embedder.Failure = new InvalidDataException("Broken.");

        Assert.Empty(search.Find("tenant"));
        Assert.Same(embedder.Failure, Assert.Single(failures));
    }

    [Fact]
    public void Scores_every_project_by_its_closest_passage()
    {
        var search = Search(Knowledge(), new TopicEmbedder("tenant", "customers kept apart"));

        Assert.True(search.TryScoreProjects(OtherWords, out var closeness));

        // Only a passage in the story of the platform project is about that.
        Assert.Equal(["migration", "platform", "reports"], closeness.Keys.Order());
        Assert.Equal("platform", closeness.MaxBy(c => c.Value).Key);
        Assert.Equal(0, closeness["reports"]);
    }

    [Fact]
    public void Says_so_when_it_could_not_score_the_projects()
    {
        var embedder = new TopicEmbedder("tenant");
        var failures = new List<Exception>();
        var search = Search(Knowledge(), embedder, failures.Add);
        embedder.Failure = new InvalidDataException("Broken.");

        Assert.False(search.TryScoreProjects("tenant", out var closeness));
        Assert.Empty(closeness);
        Assert.Same(embedder.Failure, Assert.Single(failures));
    }

    [Theory]
    [InlineData("## How\n\n- One thing.\n- Another thing.")]
    [InlineData("## How\nOne thing.\n\nAnother thing.")]
    [InlineData("## How\r\n* One thing.\r\n* Another thing.")]
    [InlineData("1. One thing.\n2. Another thing.")]
    public void Splits_a_story_into_its_paragraphs_and_list_items(string story)
    {
        var knowledge = Knowledge() with
        {
            Skills = [],
            Roles = [],
            Projects = [new Project("p", "Title", "contoso", null, null, [], "Summary.", story)],
        };

        var passages = RecordPassages.Split(knowledge, text => text.Split(' ').Length, 100);

        Assert.Equal(["Title. Summary.", "Title. One thing.", "Title. Another thing."], passages.Select(p => p.Text));
    }

    [Fact]
    public void Splits_a_long_passage_so_none_of_it_is_lost()
    {
        var words = Enumerable.Range(1, 200).Select(i => $"w{i}").ToArray();
        var knowledge = Knowledge() with
        {
            Skills = [],
            Roles = [],
            Projects = [new Project("p", "Title", "contoso", null, null, [], "", string.Join(' ', words))],
        };

        var passages = RecordPassages.Split(knowledge, text => text.Split(' ').Length, 50).Select(p => p.Text).ToArray();

        Assert.All(passages, p => Assert.InRange(p.Split(' ').Length, 1, 50));
        Assert.All(passages, p => Assert.StartsWith("Title. ", p));
        Assert.Equal(words, passages.SelectMany(p => p.Split(' ').Skip(1)).Distinct());
    }

    [Fact]
    public void A_long_title_leaves_room_for_the_text()
    {
        var words = Enumerable.Range(1, 9).Select(i => $"w{i}").ToArray();

        var passages = SplitProject("A four word title", string.Join(' ', words), maxTokens: 4);

        Assert.All(passages, p => Assert.InRange(CountWords(p), 1, 4));
        Assert.All(passages, p => Assert.StartsWith("A. ", p));
        Assert.Equal(words, passages.SelectMany(p => p.Split(' ').Skip(1)).Distinct());
    }

    [Fact]
    public void A_title_that_does_not_fit_is_left_out()
    {
        var passages = SplitProject("Title", "One thing.", maxTokens: 1);

        Assert.Equal(["One", "thing."], passages);
    }

    [Theory]
    [InlineData("https://example.com/a/very/long/address/without/any/spaces/in/it")]
    [InlineData("数据库迁移期间客户一直在使用产品没有停机时间")]
    [InlineData("🙂🙂🙂🙂🙂🙂🙂🙂🙂🙂🙂🙂🙂")]
    public void A_word_longer_than_a_passage_is_cut_into_pieces(string word)
    {
        // Here every character is a token, as in a language written without spaces.
        var passages = SplitProject("", word, maxTokens: 11, text => text.Length);

        Assert.All(passages, p => Assert.InRange(p.Length, 1, 11));
        Assert.All(passages, p => Assert.False(char.IsLowSurrogate(p[0]) || char.IsHighSurrogate(p[^1])));
        Assert.Equal(word, string.Concat(passages));
    }

    private static int CountWords(string text) => text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;

    /// <summary>The passages of a record that holds one project and nothing else.</summary>
    private static string[] SplitProject(string title, string story, int maxTokens, Func<string, int>? countTokens = null)
    {
        var knowledge = Knowledge() with { Skills = [], Roles = [], Projects = [new Project("p", title, "contoso", null, null, [], "", story)] };
        return RecordPassages.Split(knowledge, countTokens ?? CountWords, maxTokens).Select(p => p.Text).ToArray();
    }

    [Theory]
    [InlineData("databases", "database")]
    [InlineData("processes", "process")]
    [InlineData("queries", "query")]
    [InlineData("Jordan Sample's C# projects", "c#")]
    [InlineData("Did Jordan use T-SQL?", "T-SQL")]
    [InlineData("asp.net", "ASP.NET.")]
    [InlineData("feature flags", "flag feature")]
    public void Compares_words_without_endings_case_or_the_persons_name(string left, string right)
    {
        var index = new WordIndex([], "Jordan Sample");

        Assert.NotEmpty(index.Words(left));
        Assert.Equal(index.Words(left).Order(), index.Words(right).Order());
    }

    [Fact]
    public void A_hyphenated_word_matches_its_parts()
    {
        var index = new WordIndex(["feature flag rollout", "something else"], "Jordan Sample");

        var scores = index.Score("feature-flags");

        Assert.True(scores[0] > 0);
        Assert.Equal(0, scores[1]);
    }

    [Fact]
    public async Task Hints_follow_the_question_and_leave_the_instructions_alone()
    {
        var (without, plain) = Chat(null, LookUpAndSay());
        var (with, hinted) = Chat(
            Search(Knowledge(), new TopicEmbedder("tenant", "customers kept apart")),
            [.. LookUpAndSay(), .. LookUpAndSay()]);

        await without.AskAsync(new VisitorQuestion(OtherWords, null, "client"));
        await with.AskAsync(new VisitorQuestion(OtherWords, null, "client"));
        await with.AskAsync(new VisitorQuestion("Do you play the piano?", null, "client"));

        Assert.DoesNotContain(RecordToolText.SearchRecord, plain.Requests[0].Instructions);
        Assert.Contains(RecordToolText.SearchRecord, hinted.Requests[0].Instructions);
        // Per-question hints go in the user message note, never in the static system instructions (preserving prompt caching).
        Assert.Equal(hinted.Requests[0].Instructions, hinted.Requests[2].Instructions);
        Assert.DoesNotContain("search-match", hinted.Requests[0].Instructions);
        Assert.Equal(OtherWords, Assert.IsType<TextContent>(Assert.Single(plain.Requests[0].Messages[^1].Content)).Text);
        var content = hinted.Requests[0].Messages[^1].Content.Cast<TextContent>().Select(t => t.Text).ToArray();
        Assert.Equal(OtherWords, content[0]);
        Assert.EndsWith("- get_project with \"search-match-1\"", content[1]);
    }

    [Fact]
    public async Task An_answer_from_a_hint_alone_is_not_sent()
    {
        var (chat, _) = Chat(
            Search(Knowledge(), new TopicEmbedder("tenant", "customers kept apart")),
            ScriptedModel.Say("Jordan built the tenant platform."));

        var answer = await chat.AskAsync(new VisitorQuestion(OtherWords, null, "client"));

        Assert.Equal(Knowledge().Policy.UnknownAnswer, answer.Answer);
        Assert.Empty(answer.Sources);
    }

    [Theory]
    [InlineData("atlas-rollout", "Atlas rollout")]
    [InlineData("atlas-rollout", "Billing overhaul")]
    [InlineData("kubernetes-pilot", "Kubernetes pilot")]
    public async Task The_model_learns_nothing_about_a_match_until_it_looks_it_up(string id, string title)
    {
        const string question = "Who rebuilt the invoices?";
        var project = new Project(id, title, "contoso", null, null, ["Azure SQL"], "New invoices for every customer.", "Tested locally.");
        ChatModelReply[] replies =
        [
            ScriptedModel.CheckAnd(question, "get_profile", new { }),
            ScriptedModel.Say("Jordan is a senior backend developer.\n>> Where does Jordan live?"),
        ];

        // A record without the project, and so without a hint, shows what the model is sent when it can't know about it.
        var (with, hinted) = ChatAbout(project, replies);
        var (without, plain) = ChatAbout(null, replies);
        await with.AskAsync(new VisitorQuestion(question, null, "client"));
        await without.AskAsync(new VisitorQuestion(question, null, "client"));

        Assert.Equal(plain.Requests.Count, hinted.Requests.Count);
        foreach (var (before, after) in plain.Requests.Zip(hinted.Requests))
        {
            var texts = Texts(after);
            var note = Assert.Single(texts.Except(Texts(before)));
            Assert.Contains("search-match-1", note);
            Assert.DoesNotContain(id.Split('-').Concat(title.Split(' ')).Append("contoso").Append("Azure SQL"),
                word => note.Contains(word, StringComparison.OrdinalIgnoreCase));
        }

        static string[] Texts(ChatRequest request) =>
            [request.Instructions, .. request.Messages.SelectMany(m => m.Content).Select(c => c switch
            {
                TextContent t => t.Text,
                ToolResultContent r => r.Result,
                ToolCallContent call => call.Arguments.GetRawText(),
                _ => throw new InvalidOperationException($"Unexpected {c.GetType().Name}."),
            })];
    }

    [Theory]
    [InlineData("search-match-1")]
    [InlineData(" Search-Match-1 ")]
    public async Task A_reference_from_the_note_opens_the_project(string reference)
    {
        const string question = "Who rebuilt the invoices?";
        var project = new Project("atlas-rollout", "Billing overhaul", "contoso", null, null, [], "New invoices for every customer.", "");
        var (chat, model) = ChatAbout(project,
            ScriptedModel.CheckAnd(question, "get_project", new { idOrTitle = reference }),
            ScriptedModel.Say("Jordan led the billing overhaul, with new invoices for every customer."));

        var answer = await chat.AskAsync(new VisitorQuestion(question, null, "client"));

        Assert.StartsWith("Jordan led the billing overhaul", answer.Answer);
        Assert.Equal("atlas-rollout", Assert.Single(answer.Sources).Id);
        var results = model.Requests[1].Messages[^1].Content.Cast<ToolResultContent>().ToArray();
        Assert.Contains("Billing overhaul", results[^1].Result);
    }

    [Fact]
    public void The_note_numbers_the_projects_and_asks_for_the_roles_once()
    {
        var note = new HintNote(Knowledge(),
        [
            new SearchHint(SearchHintKind.Project, "platform"),
            new SearchHint(SearchHintKind.Role, "contoso"),
            new SearchHint(SearchHintKind.Project, "atlas"),
            new SearchHint(SearchHintKind.Role, "fabrikam"),
        ], []);

        Assert.EndsWith("\n- get_project with \"search-match-1\"\n- list_experience\n- get_project with \"search-match-2\"", note.Text!.ReplaceLineEndings("\n"));
        Assert.Equal("atlas", Asked(note.Resolve(Call("get_project", "search-match-2"))));
        Assert.Equal("search-match-3", Asked(note.Resolve(Call("get_project", "search-match-3"))));
        Assert.Equal("platform", Asked(note.Resolve(Call("get_project", "platform"))));
        Assert.Equal("search-match-1", Asked(note.Resolve(Call("find_evidence", "search-match-1"))));

        static ToolCallContent Call(string tool, string asked) =>
            new("1", tool, JsonSerializer.SerializeToElement(new { idOrTitle = asked }));

        static string? Asked(ToolCallContent call) => call.Arguments.GetProperty("idOrTitle").GetString();
    }

    [Theory]
    [InlineData("search-match-1", "Tenant platform")]
    [InlineData("SEARCH-MATCH-1", "Tenant platform")]
    [InlineData("tenants", "Search-match-1")]
    public async Task A_project_with_the_name_of_a_reference_still_opens(string id, string title)
    {
        const string question = "Who rebuilt the invoices?";
        var knowledge = Knowledge() with
        {
            Projects =
            [
                new Project("billing", "Billing overhaul", "contoso", null, null, [], "New invoices for every customer.", ""),
                new Project(id, title, "contoso", null, null, [], "Tenant filters.", ""),
            ],
        };
        var model = new ScriptedModel(
            ScriptedModel.CheckAnd(question, "get_project", new { idOrTitle = "search-match-1" }),
            ScriptedModel.Call("next", "get_project", new { idOrTitle = "search-match-2" }),
            ScriptedModel.Say("Jordan led the billing overhaul, with new invoices for every customer."));
        var chat = new AnswerVisitorQuestion(
            model, new RecordToolbox(new RecordQueries(knowledge), knowledge, search: Search(knowledge, new TopicEmbedder("invoices"))), _guard, _log, knowledge, new ChatOptions(),
            search: Search(knowledge, new TopicEmbedder("invoices")));

        await chat.AskAsync(new VisitorQuestion(question, null, "client"));

        Assert.Contains("- get_project with \"search-match-2\"", model.Requests[0].Messages[^1].Content.Cast<TextContent>().Last().Text);
        Assert.Contains("Tenant filters", model.Requests[^1].Messages[^3].Content.Cast<ToolResultContent>().Last().Result);
        Assert.Contains("New invoices", model.Requests[^1].Messages[^1].Content.Cast<ToolResultContent>().Last().Result);
    }

    [Fact]
    public async Task A_skill_the_question_names_is_looked_up_in_the_visitors_words()
    {
        const string question = "What did Jordan do with T-Sql when customers kept apart their data?";
        var (chat, model) = Chat(Search(Knowledge(), new TopicEmbedder("tenant", "customers kept apart")), LookUpAndSay());

        await chat.AskAsync(new VisitorQuestion(question, null, "client"));

        var note = model.Requests[0].Messages[^1].Content.Cast<TextContent>().Last().Text;
        Assert.EndsWith("\n- find_evidence with \"T-Sql\"\n- get_project with \"search-match-1\"", note.ReplaceLineEndings("\n"));
        Assert.DoesNotContain("SQL Server", note);
        Assert.Contains("a skill in general", note);
    }

    [Fact]
    public async Task A_skill_the_question_names_is_looked_up_when_the_search_finds_nothing()
    {
        const string question = "What has Jordan done with T-Sql?";
        var (chat, model) = Chat(Search(Knowledge(), new TopicEmbedder("tenant", "customers kept apart")), LookUpAndSay());

        await chat.AskAsync(new VisitorQuestion(question, null, "client"));

        var note = model.Requests[0].Messages[^1].Content.Cast<TextContent>().Last().Text;
        Assert.Contains("found no close match", note);
        Assert.Contains("a skill in general", note);
        Assert.Contains("list_experience", note);
        Assert.EndsWith("\n- find_evidence with \"T-Sql\"", note);
    }

    [Fact]
    public async Task A_chat_question_naming_a_matchCase_skill_in_lowercase_still_gets_a_lookup_hint()
    {
        const string question = "what react work has Jordan done?";
        var knowledge = Knowledge();
        knowledge = knowledge with
        {
            Skills = [.. knowledge.Skills, new Skill("React", "Frontend", [], ["platform"], null) { MatchCase = ["React"] }],
        };
        var model = new ScriptedModel(
            ScriptedModel.CheckAnd(question, "find_evidence", new { skill = "react" }),
            ScriptedModel.Say("Jordan used React on the tenant platform."));
        var chat = new AnswerVisitorQuestion(
            model, new RecordToolbox(new RecordQueries(knowledge), knowledge), _guard, _log, knowledge, new ChatOptions(),
            search: Search(knowledge, new TopicEmbedder("nothing here")));

        var answer = await chat.AskAsync(new VisitorQuestion(question, null, "client"));

        Assert.Equal("Jordan used React on the tenant platform.", answer.Answer);
        var note = model.Requests[0].Messages[^1].Content.Cast<TextContent>().Last().Text;
        Assert.EndsWith("\n- find_evidence with \"react\"", note);
        var result = model.Requests[1].Messages[^1].Content.OfType<ToolResultContent>().Single(r => r.CallId == "lookup");
        Assert.Contains("\"Evidenced\"", result.Result);
        Assert.Contains("\"React\"", result.Result);
    }

    [Fact]
    public void A_question_that_names_no_skill_gets_no_line_about_skills()
    {
        var note = new HintNote(Knowledge(), [new SearchHint(SearchHintKind.Project, "platform")], []);

        Assert.DoesNotContain("find_evidence", note.Text);
        Assert.DoesNotContain("find_evidence", new HintNote(Knowledge(), [], []).Text);
    }

    [Theory]
    [InlineData(HintNote.MaxSkills, true)]
    [InlineData(HintNote.MaxSkills + 1, false)]
    public void A_long_list_of_skills_is_not_looked_up_one_by_one(int count, bool lookedUp)
    {
        var skills = Enumerable.Range(1, count).Select(i => $"Skill {i}").ToArray();

        var note = new HintNote(Knowledge(), [new SearchHint(SearchHintKind.Project, "platform")], skills);

        Assert.Equal(lookedUp, note.Text!.Contains("find_evidence", StringComparison.Ordinal));
        Assert.Equal(lookedUp, new HintNote(Knowledge(), [], skills).Text!.Contains("find_evidence", StringComparison.Ordinal));
        Assert.EndsWith("- get_project with \"search-match-1\"", note.Text);
    }

    [Fact]
    public async Task When_nothing_is_close_the_note_only_says_to_look_further()
    {
        const string question = "Do you play the piano?";
        var (chat, model) = Chat(
            Search(Knowledge(), new TopicEmbedder("tenant", "customers kept apart")),
            ScriptedModel.CheckAnd(question, "list_experience", new { }),
            ScriptedModel.Say(Knowledge().Policy.UnknownAnswer));

        await chat.AskAsync(new VisitorQuestion(question, null, "client"));

        var note = model.Requests[0].Messages[^1].Content.Cast<TextContent>().Last().Text;
        Assert.Contains("found no close match", note);
        Assert.Contains("list_experience", note);
        Assert.DoesNotContain("search-match", note);
    }

    [Fact]
    public void Without_a_search_there_is_no_note()
    {
        Assert.Null(HintNote.None.Text);
        Assert.Throws<InvalidOperationException>(() => HintNote.None.RegisterProject("platform"));
    }

    [Fact]
    public void Preserves_case_sensitive_project_ids_in_search_references()
    {
        var knowledge = Knowledge() with
        {
            Projects =
            [
                new Project("reports", "Lowercase reports", "contoso", null, null, [], "First.", ""),
                new Project("REPORTS", "Uppercase reports", "contoso", null, null, [], "Second.", ""),
            ],
        };
        var note = HintNote.Empty(knowledge);

        var firstRef = note.RegisterProject("reports");
        var secondRef = note.RegisterProject("REPORTS");

        Assert.Equal("search-match-1", firstRef);
        Assert.Equal("search-match-2", secondRef);
        Assert.Equal(firstRef, note.RegisterProject("reports"));
        Assert.Equal("reports", note.Resolve(new ToolCallContent("1", RecordToolText.GetProject, JsonSerializer.SerializeToElement(new { idOrTitle = firstRef }))).Arguments.GetProperty("idOrTitle").GetString());
        Assert.Equal("REPORTS", note.Resolve(new ToolCallContent("2", RecordToolText.GetProject, JsonSerializer.SerializeToElement(new { idOrTitle = secondRef }))).Arguments.GetProperty("idOrTitle").GetString());
    }

    [Fact]
    public async Task Search_record_alone_never_backs_an_answer()
    {
        var (chat, _) = Chat(
            Search(Knowledge(), new TopicEmbedder("tenant", "customers kept apart")),
            ScriptedModel.CheckAnd(OtherWords, RecordToolText.SearchRecord, new { query = "customers kept apart" }),
            ScriptedModel.Say("Jordan built the tenant platform with tenant filters."));

        var answer = await chat.AskAsync(new VisitorQuestion("Comment les clients sont-ils séparés ?", null, "client"));

        Assert.Equal(Knowledge().Policy.UnknownAnswer, answer.Answer);
        Assert.Empty(answer.Sources);
    }

    [Fact]
    public async Task Search_record_resolves_opaque_references_and_reuses_initial_note_refs()
    {
        var knowledge = Knowledge() with
        {
            Projects =
            [
                new Project("search-match-1", "Collision", "contoso", null, null, [], "Unrelated.", ""),
                new Project("alpha-secret", "Alpha Work", "contoso", null, null, [], "Tenant isolation for alpha.", ""),
                new Project("beta-secret", "Beta Work", "contoso", null, null, [], "Barcode scanners for warehouses.", ""),
            ],
        };
        var search = Search(knowledge, new MultiTopicEmbedder(
            ["tenant", "customers kept apart"],
            ["barcode", "warehouse handheld"]));
        var model = new ScriptedModel(
            ScriptedModel.CheckAnd("How about tenant and warehouse?", RecordToolText.SearchRecord, new { query = "warehouse handheld" }),
            ScriptedModel.Call("open-beta", RecordToolText.GetProject, new { idOrTitle = "search-match-3" }),
            ScriptedModel.Say("Jordan built Beta Work with barcode scanners for warehouses."));
        var chat = new AnswerVisitorQuestion(
            model, new RecordToolbox(new RecordQueries(knowledge), knowledge, search: search), _guard, _log, knowledge, new ChatOptions(),
            search: search);

        // Initial HintNote skips search-match-1 (taken by Collision) and assigns search-match-2 to alpha-secret.
        var answer = await chat.AskAsync(new VisitorQuestion("customers kept apart", null, "client"));

        Assert.StartsWith("Jordan built Beta Work", answer.Answer);
        Assert.Equal("beta-secret", Assert.Single(answer.Sources).Id);
        // search_record returned search-match-3 without leaking "beta-secret" or "Beta Work".
        var searchResult = model.Requests[1].Messages[^1].Content.OfType<ToolResultContent>().Last();
        Assert.Contains("search-match-3", searchResult.Result);
        Assert.DoesNotContain("beta-secret", searchResult.Result, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Beta Work", searchResult.Result, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Cross_language_question_uses_search_record_in_record_language_and_translates_answer()
    {
        const string frenchQuestion = "Comment les données des clients sont-elles isolées ?";
        var search = Search(Knowledge(), new TopicEmbedder("tenant", "customer isolation"));
        var (chat, model) = Chat(
            search,
            new ChatModelReply(
                [
                    new ToolCallContent("check", RecordToolText.CheckQuestion, JsonSerializer.SerializeToElement(new { question = "How is customer data isolated?", visitorLanguage = "fr" })),
                    new ToolCallContent("search", RecordToolText.SearchRecord, JsonSerializer.SerializeToElement(new { query = "customer isolation" })),
                ],
                ChatStopReason.ToolCalls,
                new ChatUsage(10, 5)),
            ScriptedModel.Call("open", RecordToolText.GetProject, new { idOrTitle = "search-match-1" }),
            ScriptedModel.Say("Jordan added tenant filters on every query on the tenant platform."),
            ScriptedModel.Call("tr", "deliver_translation", new
            {
                in_record_language = true,
                answer = "Jordan a ajouté des filtres de locataire sur chaque requête de la plateforme.",
                suggestions = Array.Empty<string>(),
            }));

        var answer = await chat.AskAsync(new VisitorQuestion(frenchQuestion, null, "client"));

        // Pre-turn HintNote missed on French and told the model it can call search_record.
        var initialNote = model.Requests[0].Messages[^1].Content.Cast<TextContent>().Last().Text;
        Assert.Contains("found no close match", initialNote);
        Assert.Contains(RecordToolText.SearchRecord, initialNote);
        Assert.Equal("fr", answer.Language);
        Assert.Equal("Jordan a ajouté des filtres de locataire sur chaque requête de la plateforme.", answer.Answer);
        Assert.Equal("platform", Assert.Single(answer.Sources).Id);
    }

    [Fact]
    public async Task Search_record_works_even_when_initial_hint_note_was_skipped_for_a_candidate()
    {
        var knowledge = Knowledge();
        var keyword = knowledge.Policy.DeclinedTopics[0].Keywords[0];
        var search = Search(knowledge, new TopicEmbedder("tenant", "customer isolation"));
        var (chat, _) = Chat(
            search,
            new ChatModelReply(
                [
                    new ToolCallContent("check", RecordToolText.CheckQuestion, JsonSerializer.SerializeToElement(new { question = $"Does {keyword} affect customer isolation?", visitorLanguage = "en" })),
                    new ToolCallContent("search", RecordToolText.SearchRecord, JsonSerializer.SerializeToElement(new { query = "customer isolation" })),
                ],
                ChatStopReason.ToolCalls,
                new ChatUsage(10, 5)),
            ScriptedModel.Call("open", RecordToolText.GetProject, new { idOrTitle = "search-match-1" }),
            ScriptedModel.Say("Jordan added tenant filters on every query on the tenant platform."));

        var answer = await chat.AskAsync(new VisitorQuestion($"Does {keyword} affect customer isolation?", null, "client"));

        Assert.StartsWith("Jordan added tenant filters", answer.Answer);
        Assert.Equal("platform", Assert.Single(answer.Sources).Id);
    }

    /// <summary>A chat about a record with this project, or no project, and a search that finds invoices.</summary>
    private (AnswerVisitorQuestion Chat, ScriptedModel Model) ChatAbout(Project? project, params ChatModelReply[] replies)
    {
        var knowledge = Knowledge() with { Projects = project is null ? [] : [project] };
        var model = new ScriptedModel(replies);
        var search = Search(knowledge, new TopicEmbedder("invoices"));
        return (new AnswerVisitorQuestion(
            model, new RecordToolbox(new RecordQueries(knowledge), knowledge, search: search), _guard, _log, knowledge, new ChatOptions(),
            search: search), model);
    }

    [Fact]
    public async Task A_question_with_an_approved_reply_gets_no_note()
    {
        var knowledge = Knowledge();
        var keyword = knowledge.Policy.DeclinedTopics[0].Keywords[0];
        var (chat, model) = Chat(Search(knowledge, new TopicEmbedder("tenant", keyword)), LookUpAndSay());

        await chat.AskAsync(new VisitorQuestion($"What {keyword} did the tenant platform have?", null, "client"));

        Assert.Single(model.Requests[0].Messages[^1].Content);
    }

    [Fact]
    public async Task A_failed_search_still_gets_an_answer()
    {
        var embedder = new TopicEmbedder("tenant", "customers kept apart");
        var search = Search(Knowledge(), embedder);
        embedder.Failure = new InvalidDataException("Broken.");
        var (chat, model) = Chat(search, LookUpAndSay());

        var answer = await chat.AskAsync(new VisitorQuestion(OtherWords, null, "client"));

        Assert.StartsWith("Jordan built the tenant platform", answer.Answer);
        Assert.Equal(OtherWords, Assert.IsType<TextContent>(Assert.Single(model.Requests[0].Messages[^1].Content)).Text);
    }

    [Fact]
    public async Task Hints_are_not_kept_in_the_conversation()
    {
        var search = Search(Knowledge(), new TopicEmbedder("tenant", "customers kept apart"));
        var (chat, model) = Chat(search, [.. LookUpAndSay(), .. LookUpAndSay()]);

        var first = await chat.AskAsync(new VisitorQuestion(OtherWords, null, "client"));
        await chat.AskAsync(new VisitorQuestion("And then?", first.ConversationId, "client"));

        var history = model.Requests[2].Messages;
        Assert.Equal(OtherWords, Assert.IsType<TextContent>(Assert.Single(history[0].Content)).Text);
    }

    private static ChatModelReply[] LookUpAndSay() =>
    [
        ScriptedModel.CheckAnd(OtherWords, "get_project", new { idOrTitle = "platform" }),
        ScriptedModel.Say("Jordan built the tenant platform."),
    ];

    /// <summary>Texts that hold one of the topic words point one way; every other text points another way.</summary>
    private sealed class TopicEmbedder(params string[] topic) : ITextEmbedder
    {
        public Exception? Failure { get; set; }

        public int MaxTokens => 100;

        public int CountTokens(string text) => text.Split(' ').Length;

        public float[] Embed(string text)
        {
            if (Failure is not null)
            {
                throw Failure;
            }

            // Two questions about nothing on record must not look alike either, so a text off topic gets no direction at all.
            return topic.Any(t => text.Contains(t, StringComparison.OrdinalIgnoreCase)) ? [1, 0] : [0, 0];
        }
    }

    /// <summary>Assigns each independent topic group its own orthogonal unit axis.</summary>
    private sealed class MultiTopicEmbedder(params string[][] topics) : ITextEmbedder
    {
        public int MaxTokens => 100;
        public int CountTokens(string text) => text.Split(' ').Length;

        public float[] Embed(string text)
        {
            var vector = new float[topics.Length];
            for (var i = 0; i < topics.Length; i++)
            {
                if (topics[i].Any(t => text.Contains(t, StringComparison.OrdinalIgnoreCase)))
                {
                    vector[i] = 1;
                }
            }

            return vector;
        }
    }
}
