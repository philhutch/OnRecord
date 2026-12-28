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

    /// <summary>Three projects, a skill and a role. Only the tenant project is close in meaning to <see cref="OtherWords"/>.</summary>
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
        new(new RecordQueries(knowledge), knowledge, embedder, onFailure);

    private (AnswerVisitorQuestion Chat, ScriptedModel Model) Chat(RecordSearch? search, params ChatModelReply[] replies)
    {
        var knowledge = Knowledge();
        var model = new ScriptedModel(replies);
        return (new AnswerVisitorQuestion(
            model, new RecordToolbox(new RecordQueries(knowledge), knowledge), _guard, _log, knowledge, new ChatOptions(), search: search), model);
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
    public void Leaves_out_a_skill_the_question_names()
    {
        // find_evidence already finds it; the hint would only take the place of something less obvious.
        var search = Search(Knowledge(), new TopicEmbedder("Azure SQL", "relational database"));

        var hint = new SearchHint(SearchHintKind.Skill, "Azure SQL");
        Assert.DoesNotContain(hint, search.Find("Azure SQL experience?"));
        Assert.Contains(hint, search.Find("Any relational database?"));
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
        var (with, hinted) = Chat(Search(Knowledge(), new TopicEmbedder("tenant", "customers kept apart")), LookUpAndSay());

        await without.AskAsync(new VisitorQuestion(OtherWords, null, "client"));
        await with.AskAsync(new VisitorQuestion(OtherWords, null, "client"));

        Assert.Equal(plain.Requests[0].Instructions, hinted.Requests[0].Instructions);
        Assert.Equal(OtherWords, Assert.IsType<TextContent>(Assert.Single(plain.Requests[0].Messages[^1].Content)).Text);
        var content = hinted.Requests[0].Messages[^1].Content.Cast<TextContent>().Select(t => t.Text).ToArray();
        Assert.Equal(OtherWords, content[0]);
        Assert.EndsWith("""[{"kind":"project","id":"platform"}]""", content[1]);

        // An id only: a fact in the hint could reach the visitor without a lookup.
        Assert.DoesNotContain("Tenant filters", content[1]);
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
    [InlineData("Jordan ran Kubernetes in production.")]
    [InlineData("Jordan ran kubernetes in production.")]
    public async Task A_skill_only_a_hint_named_is_not_sent_after_an_unrelated_lookup(string claim)
    {
        const string question = "Has Jordan run container orchestration in production?";
        var (chat, model) = Chat(
            Search(Knowledge(), new TopicEmbedder("Kubernetes", "container orchestration")),
            ScriptedModel.CheckAnd(question, "get_overview", new { }),
            ScriptedModel.Say(claim),
            ScriptedModel.Say(claim));

        var answer = await chat.AskAsync(new VisitorQuestion(question, null, "client"));

        Assert.Equal(Knowledge().Policy.UnknownAnswer, answer.Answer);
        Assert.Contains("find_evidence with \"Kubernetes\"", Assert.IsType<TextContent>(Assert.Single(model.Requests[^1].Messages[^1].Content)).Text);
    }

    [Fact]
    public async Task A_hinted_skill_can_be_named_once_a_lookup_returned_it()
    {
        const string question = "Has Jordan run container orchestration in production?";
        var (chat, _) = Chat(
            Search(Knowledge(), new TopicEmbedder("Kubernetes", "container orchestration")),
            ScriptedModel.CheckAnd(question, "get_overview", new { }),
            ScriptedModel.Say("Jordan ran Kubernetes in production."),
            ScriptedModel.Call("again", "find_evidence", new { skill = "Kubernetes" }),
            ScriptedModel.Say("Jordan has used Kubernetes a little."));

        var answer = await chat.AskAsync(new VisitorQuestion(question, null, "client"));

        Assert.Equal("Jordan has used Kubernetes a little.", answer.Answer);
    }

    [Fact]
    public async Task Asking_a_lookup_about_a_hinted_skill_is_not_the_same_as_finding_it()
    {
        // find_evidence repeats what it was asked for, also when it finds nothing.
        const string question = "Has Jordan run container orchestration in production?";
        var (chat, _) = Chat(
            Search(Knowledge(), new TopicEmbedder("Kubernetes", "container orchestration")),
            ScriptedModel.Calls(
                ("check", "check_question", new { question }),
                ("one", "get_overview", new { }),
                ("two", "find_evidence", new { skill = "Kubernetes clusters at scale" })),
            ScriptedModel.Say("Jordan ran Kubernetes in production."),
            ScriptedModel.Say("Jordan ran Kubernetes in production."));

        var answer = await chat.AskAsync(new VisitorQuestion(question, null, "client"));

        Assert.Equal(Knowledge().Policy.UnknownAnswer, answer.Answer);
    }

    [Theory]
    [InlineData(SearchHintKind.Skill, "OAuth 2.0 / OpenID Connect", "Jordan set up OpenID Connect.", true)]
    [InlineData(SearchHintKind.Skill, "Go", "Jordan wrote it in Go.", true)]
    [InlineData(SearchHintKind.Skill, "Go", "Jordan let the release go out in stages.", false)]
    [InlineData(SearchHintKind.Role, "fabrikam", "Jordan worked at Fabrikam, Inc.", true)]
    [InlineData(SearchHintKind.Role, "fabrikam", "Jordan worked at Fabrikam.", true)]
    [InlineData(SearchHintKind.Role, "fabrikam", "Jordan worked at Contoso.", false)]
    public void Knows_which_names_came_from_a_hint(SearchHintKind kind, string id, string answer, bool named)
    {
        var hint = new SearchHint(kind, id);
        var names = new HintedNames(Knowledge(), [hint]);

        Assert.Equal(named ? [hint] : [], names.OnlyHinted(answer));

        names.Returned([answer.Replace(' ', '\n')]);
        Assert.Empty(names.OnlyHinted(answer));
    }

    [Fact]
    public void A_hinted_project_named_by_its_title_needs_a_lookup_too()
    {
        var project = Knowledge().Projects[0];
        var names = new HintedNames(Knowledge(), [new SearchHint(SearchHintKind.Project, project.Id)]);

        Assert.Single(names.OnlyHinted($"Jordan worked on {project.Title}."));
        Assert.Empty(names.OnlyHinted("Jordan worked on something else."));
    }

    [Fact]
    public async Task A_question_with_an_approved_reply_gets_no_hints()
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
        Assert.Single(model.Requests[0].Messages[^1].Content);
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
}
