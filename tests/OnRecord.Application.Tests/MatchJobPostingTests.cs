using OnRecord.Application.Chat;
using OnRecord.Application.JobMatch;
using OnRecord.Application.Ports;
using OnRecord.Application.Queries;
using OnRecord.Application.Search;
using OnRecord.Application.Tools;
using OnRecord.Domain.Knowledge;

namespace OnRecord.Application.Tests;

/// <summary>A pasted posting from the first check to the log, and what the chat gets of it afterwards.</summary>
public class MatchJobPostingTests
{
    private const string Posting = """
        Backend Developer

        Requirements
        - C# on Kubernetes
        - Kafka

        Nice to have
        - Azure SQL

        Benefits
        - Free lunch
        """;

    private static readonly DateTimeOffset Now = new(2026, 3, 10, 12, 0, 0, TimeSpan.Zero);

    private readonly FakeGuard _guard = new();
    private readonly FakeLog _log = new();
    private readonly ChatOptions _chatOptions = new() { SourceTags = ["newsletter"], MaxTurnsPerConversation = 3 };
    private readonly JobMatchOptions _options = new();
    private readonly ConversationGates _gates = new();

    private MatchJobPosting Match(RecordSearch? search = null, KnowledgeBase? knowledge = null) => new(
        new RecordQueries(knowledge ?? RecordQueriesTests.Knowledge()), _guard, _log, _chatOptions, _options, new FixedTime(Now), search: search, gates: _gates);

    private AnswerVisitorQuestion Chat(ScriptedModel model, IConversationLog? log = null)
    {
        var knowledge = RecordQueriesTests.Knowledge();
        return new AnswerVisitorQuestion(
            model, new RecordToolbox(new RecordQueries(knowledge), knowledge), _guard, log ?? _log, knowledge, _chatOptions, gates: _gates);
    }

    private static JobPosting Paste(string text, ConversationId? id = null, string? source = null) => new(text, id, "client-1") { Source = source };

    private ConversationTurn LoggedTurn(JobMatchResult result) => _log.Conversations[result.ConversationId!.Value].Turns[^1];

    [Fact]
    public async Task Shows_what_is_on_record_for_each_requirement()
    {
        var result = await Match().MatchAsync(Paste(Posting));

        Assert.Equal(JobMatchOutcome.Matched, result.Outcome);
        Assert.Null(result.Answer);
        Assert.Equal(["Backend Developer", "Free lunch"], result.Skipped);
        Assert.Equal(["C# on Kubernetes", "Kafka", "Azure SQL"], result.Requirements.Select(r => r.Text));
        Assert.Equal([false, false, true], result.Requirements.Select(r => r.NiceToHave));

        var first = result.Requirements[0];
        Assert.Equal(
            [new SkillPlace(0, 2, "C#", EvidenceStatus.Evidenced, null), new SkillPlace(6, 10, "Kubernetes", EvidenceStatus.ListedWithoutEvidence, "No project on record.")],
            first.Places);
        Assert.Equal(["Tenant platform", "Order platform migration", "Reporting API"], first.Projects.Select(p => p.Title));
        Assert.All(first.Projects, p => Assert.Equal(["C#"], p.Skills));

        Assert.Empty(result.Requirements[1].Places);
        Assert.Empty(result.Requirements[1].Projects);
        Assert.Equal("migration", Assert.Single(result.Requirements[2].Projects).Id);
    }

    [Fact]
    public async Task A_posting_respects_matchCase_on_ordinary_words()
    {
        var knowledge = RecordQueriesTests.Knowledge();
        knowledge = knowledge with
        {
            Skills =
            [
                .. knowledge.Skills,
                new Skill("React", "Frontend", [], ["platform"], null) { MatchCase = ["React"] },
                new Skill("Authorization", "Security", [], ["platform"], null) { MatchCase = ["Authorization"] },
                new Skill("REST APIs", "Architecture", ["rest api"], ["reports"], null) { MatchCase = ["REST"] },
            ],
        };
        const string text = """
            Requirements
            - Ability to react quickly when something breaks
            - Valid work authorization
            - React or Vue
            - SOAP and REST
            - REST, GraphQL or gRPC
            - Work with the rest of the team
            """;

        var result = await Match(knowledge: knowledge).MatchAsync(Paste(text));

        Assert.Equal(JobMatchOutcome.Matched, result.Outcome);
        Assert.Equal(
            [[], [], ["React"], ["REST APIs"], ["REST APIs"], []],
            result.Requirements.Select(r => r.Places.Select(p => p.Skill).ToArray()));
        Assert.Equal("Skills on record that the posting names: React, REST APIs.", LoggedTurn(result).HistoryNote);
    }

    [Theory]
    [InlineData("  \n ", "Please paste a job posting.")]
    [InlineData("https://contoso.example/jobs/12", "Please paste the posting's text. I can't open links.")]
    [InlineData(" www.contoso.example/jobs/12\n", "Please paste the posting's text. I can't open links.")]
    public async Task Rejects_a_text_that_is_no_posting(string text, string answer)
    {
        await AssertRejected(text, answer);
    }

    [Fact]
    public async Task Rejects_a_posting_over_a_limit()
    {
        const string tooLong = "That's over 8,000 characters. Try pasting just the list of what they're looking for.";
        const string tooMany = "That's more than 60 requirements. Try pasting the ones that matter most.";
        string Lines(int count) => string.Join('\n', Enumerable.Range(1, count).Select(i => $"- Tool {i}"));

        await AssertRejected(new string('a', 8001), tooLong);
        await AssertRejected(Lines(61), tooMany);

        Assert.Equal(60, (await Match().MatchAsync(Paste(Lines(60)))).Requirements.Count);
        Assert.Equal(JobMatchOutcome.Matched, (await Match().MatchAsync(Paste($"  {new string('a', 8000)}\n"))).Outcome);
    }

    /// <summary>Nothing is logged or counted, so the visitor can put it right and try again.</summary>
    private async Task AssertRejected(string text, string answer)
    {
        var id = ConversationId.New();

        var result = await Match().MatchAsync(Paste(text, id));

        Assert.Equal((JobMatchOutcome.Rejected, id, answer), (result.Outcome, result.ConversationId, result.Answer));
        Assert.Empty(result.Requirements);
        Assert.Empty(result.Skipped);
        Assert.Empty(_log.Conversations);
        Assert.Empty(_guard.Checked);
    }

    [Fact]
    public async Task A_posting_without_requirements_is_logged_with_what_the_visitor_was_told()
    {
        const string text = "Contoso makes boxes. Forty people work here.";

        var result = await Match().MatchAsync(Paste(text));

        Assert.Equal(JobMatchOutcome.NoRequirements, result.Outcome);
        Assert.StartsWith("I couldn't find any requirements in that.", result.Answer);
        Assert.Empty(result.Requirements);
        Assert.Equal(["Contoso makes boxes.", "Forty people work here."], result.Skipped);
        var turn = LoggedTurn(result);
        Assert.Equal((text, result.Answer, null), (turn.Question, turn.Answer, turn.HistoryNote));
        Assert.Equal((true, null), (turn.IsJobPosting, turn.ReplyKind));
        Assert.Single(_guard.Checked);
    }

    [Fact]
    public async Task The_log_holds_the_posting_and_the_result_as_text()
    {
        var result = await Match().MatchAsync(Paste("Requirements\n- Kafka\n- C# on Kubernetes\n- Kubernetes\nNice to have\n- Azure SQL"));

        var turn = LoggedTurn(result);
        Assert.Equal(Now, turn.At);
        Assert.Equal("Requirements\n- Kafka\n- C# on Kubernetes\n- Kubernetes\nNice to have\n- Azure SQL", turn.Question);
        Assert.Equal(
            """
            Found on record
            - C# on Kubernetes
              C#: Tenant platform; Order platform migration; Reporting API
              Kubernetes: listed, with no project to show it
            - Azure SQL (nice to have)
              Azure SQL: Order platform migration

            Listed, with no project to show it
            - Kubernetes
              Kubernetes: listed, with no project to show it

            Worth asking about
            - Kafka
            """.ReplaceLineEndings("\n"),
            turn.Answer);
        Assert.Equal(["match_job_posting"], turn.ToolsCalled);
        Assert.Equal("Skills on record that the posting names: C#, Kubernetes, Azure SQL.", turn.HistoryNote);
    }

    [Fact]
    public async Task The_log_counts_the_projects_beyond_three()
    {
        var knowledge = RecordQueriesTests.Knowledge();
        var projects = Enumerable.Range(1, 5).Select(i => new Project($"p{i}", $"Project {i}", "contoso", new MonthYear(2020 + i, 1), null, ["C#"], "", "")).ToList();
        knowledge = knowledge with { Projects = projects, Skills = [new Skill("C#", "Languages", [], [.. projects.Select(p => p.Id)], null)] };

        var result = await Match(knowledge: knowledge).MatchAsync(Paste("C#"));

        Assert.Equal(5, Assert.Single(result.Requirements).Projects.Count);
        Assert.Equal("Found on record\n- C#\n  C#: Project 5; Project 4; Project 3; and 2 more", LoggedTurn(result).Answer);
    }

    [Fact]
    public async Task Emails_and_phone_numbers_are_masked_in_the_log_and_not_on_the_page()
    {
        var result = await Match().MatchAsync(Paste("Requirements\n- C# (ask Sam, 206-555-0100)\n- Kafka\n\nSend it to sam@contoso.example"));

        Assert.Equal("C# (ask Sam, 206-555-0100)", result.Requirements[0].Text);
        var turn = LoggedTurn(result);
        foreach (var text in new[] { turn.Question, turn.Answer })
        {
            Assert.DoesNotContain("0100", text);
            Assert.DoesNotContain("sam@", text);
            Assert.Contains("C# (ask Sam, ", text);
        }
    }

    [Fact]
    public async Task Numbers_on_two_lines_are_not_one_phone_number()
    {
        var result = await Match().MatchAsync(Paste("Requirements\n- Offices open since 2015\n- 401 k plans\n- 555 stores"));

        Assert.Equal("Requirements\n- Offices open since 2015\n- 401 k plans\n- 555 stores", LoggedTurn(result).Question);
    }

    [Fact]
    public async Task A_posting_and_the_questions_around_it_are_one_conversation()
    {
        var question = await Chat(new ScriptedModel()).AskAsync(new VisitorQuestion("Hi", null, "client-1") { Source = "newsletter" });
        var posting = await Match().MatchAsync(Paste(Posting, question.ConversationId, source: "newsletter"));

        Assert.Equal(question.ConversationId, posting.ConversationId);
        Assert.Equal(2, _log.Conversations[question.ConversationId!.Value].Turns.Count);

        // An id that isn't in the log starts a conversation of its own.
        var unknown = ConversationId.New();
        Assert.NotEqual(unknown, (await Match().MatchAsync(Paste(Posting, unknown))).ConversationId);
    }

    [Theory]
    [InlineData("newsletter", "newsletter")]
    [InlineData("podcast", null)]
    [InlineData(null, null)]
    public async Task Keeps_an_approved_source_tag_when_a_posting_starts_the_conversation(string? sent, string? kept)
    {
        var first = await Match().MatchAsync(Paste(Posting, source: sent));
        await Match().MatchAsync(Paste(Posting, first.ConversationId, source: "newsletter"));

        Assert.Equal(kept, _log.Conversations[first.ConversationId!.Value].Source?.Value);
    }

    [Fact]
    public async Task Postings_have_a_limit_of_their_own()
    {
        await Match().MatchAsync(Paste(Posting));

        Assert.Equal((UsageKind.Posting, "client-1"), Assert.Single(_guard.Checked.Select(r => (r.Kind, r.ClientKey))));
    }

    [Fact]
    public async Task A_posting_over_a_usage_limit_gets_the_usual_message_and_no_id()
    {
        _guard.Allow = false;

        var result = await Match().MatchAsync(Paste(Posting));

        Assert.Equal((JobMatchOutcome.LimitReached, null, _chatOptions.LimitReachedAnswer), (result.Outcome, result.ConversationId, result.Answer));
        Assert.Empty(result.Requirements);
        Assert.Empty(_log.Conversations);
    }

    [Fact]
    public async Task A_posting_counts_towards_the_turn_limit()
    {
        var id = (await Match().MatchAsync(Paste(Posting))).ConversationId;
        await Match().MatchAsync(Paste(Posting, id));
        await Match().MatchAsync(Paste(Posting, id));

        var result = await Match().MatchAsync(Paste(Posting, id));

        Assert.Equal((JobMatchOutcome.LimitReached, id, _chatOptions.LimitReachedAnswer), (result.Outcome, result.ConversationId, result.Answer));
        Assert.Equal(3, _log.Conversations[id!.Value].Turns.Count);
        Assert.Equal(3, _guard.Checked.Count);
    }

    [Fact]
    public async Task The_local_search_puts_the_closest_projects_first()
    {
        var embedder = new CountingEmbedder("Reporting", "reports");

        var result = await Match(new RecordSearch(RecordQueriesTests.Knowledge(), embedder)).MatchAsync(Paste("Requirements\n- C# for reports\n- Azure SQL\n- Kafka"));

        Assert.Equal("reports", result.Requirements[0].Projects[0].Id);

        // One project, or none, needs no order, so only the first line took a search.
        Assert.Equal(["C# for reports"], embedder.Searched);
    }

    [Fact]
    public async Task When_the_search_fails_the_newest_projects_come_first_and_it_is_not_asked_again()
    {
        var embedder = new CountingEmbedder("Reporting", "reports");
        var failures = new List<Exception>();
        var search = new RecordSearch(RecordQueriesTests.Knowledge(), embedder, failures.Add);
        embedder.Failure = new InvalidDataException("Broken.");

        var result = await Match(search).MatchAsync(Paste("Requirements\n- C# for reports\n- C# for more reports"));

        Assert.Equal(JobMatchOutcome.Matched, result.Outcome);
        Assert.All(result.Requirements, r => Assert.Equal(["platform", "migration", "reports"], r.Projects.Select(p => p.Id)));
        Assert.Same(embedder.Failure, Assert.Single(failures));
    }

    [Fact]
    public async Task The_chat_model_never_gets_a_postings_text()
    {
        const string secret = "zebra crossing";
        var posting = await Match().MatchAsync(Paste($"Requirements\n- C# for a {secret}\n- Kafka\n\nBenefits\n- A {secret}"));
        var model = new ScriptedModel([.. LookUpAndSay(), .. LookUpAndSay()]);
        var chat = Chat(model);

        await chat.AskAsync(new VisitorQuestion("Which of those did Jordan use last?", posting.ConversationId, "client-1"));
        await chat.AskAsync(new VisitorQuestion("And before that?", posting.ConversationId, "client-1"));

        Assert.Equal(4, model.Requests.Count);
        Assert.All(model.Requests, r => Assert.DoesNotContain(secret, AllText(r)));

        // In its place goes one line that holds only names from the record.
        Assert.Equal(
            ["[I pasted a job posting here. Its text is left out.]", "Skills on record that the posting names: C#.", "Which of those did Jordan use last?"],
            model.Requests[0].Messages.Select(m => Assert.IsType<TextContent>(m.Content[0]).Text));
    }

    [Fact]
    public async Task A_posting_that_names_nothing_on_record_leaves_no_trace_in_the_chat()
    {
        var posting = await Match().MatchAsync(Paste("Kafka"));

        await AssertOnlyTheQuestionIsSent(posting.ConversationId, _log);
    }

    [Fact]
    public async Task A_store_that_loses_the_note_still_keeps_the_posting_from_the_chat_model()
    {
        var posting = await Match().MatchAsync(Paste(Posting));

        await AssertOnlyTheQuestionIsSent(posting.ConversationId, new ForgetfulLog(_log));
    }

    private async Task AssertOnlyTheQuestionIsSent(ConversationId? id, IConversationLog log)
    {
        var model = new ScriptedModel(LookUpAndSay());

        await Chat(model, log).AskAsync(new VisitorQuestion("Which of those did Jordan use last?", id, "client-1"));

        Assert.Equal("Which of those did Jordan use last?", Assert.IsType<TextContent>(Assert.Single(model.Requests[0].Messages).Content[0]).Text);
    }

    [Fact]
    public async Task A_posting_takes_no_place_from_the_questions_the_chat_remembers()
    {
        _chatOptions.HistoryTurns = 1;
        var first = await Chat(new ScriptedModel(LookUpAndSay())).AskAsync(new VisitorQuestion("Has Jordan used C#?", null, "client-1"));
        await Match().MatchAsync(Paste("Kafka", first.ConversationId));
        var model = new ScriptedModel(LookUpAndSay());

        await Chat(model).AskAsync(new VisitorQuestion("Where?", first.ConversationId, "client-1"));

        Assert.Equal("Has Jordan used C#?", Assert.IsType<TextContent>(model.Requests[0].Messages[0].Content[0]).Text);
    }

    [Fact]
    public async Task A_posting_waits_for_the_question_before_it()
    {
        var id = (await Chat(new ScriptedModel()).AskAsync(new VisitorQuestion("Hi", null, "client-1"))).ConversationId;
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var asking = Chat(new ScriptedModel(LookUpAndSay()) { Hold = (0, release) }).AskAsync(new VisitorQuestion("Has Jordan used C#?", id, "client-1"));

        var matching = Match().MatchAsync(Paste(Posting, id));
        var another = await Match().MatchAsync(Paste(Posting));

        Assert.False(matching.IsCompleted);
        Assert.Equal(JobMatchOutcome.Matched, another.Outcome);
        release.SetResult();
        await asking;
        await matching;
        Assert.Equal(["Hi", "Has Jordan used C#?", Posting.ReplaceLineEndings("\n")], _log.Conversations[id!.Value].Turns.Select(t => t.Question));
    }

    [Fact]
    public async Task A_cancelled_request_logs_nothing()
    {
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Match().MatchAsync(Paste(Posting), cancelled.Token));

        Assert.Empty(_log.Conversations);
    }

    [Theory]
    [InlineData(0, 60, "Chat:Match:MaxPostingLength")]
    [InlineData(8000, 0, "Chat:Match:MaxRequirements")]
    public void Settings_refuse_a_limit_out_of_range(int length, int requirements, string setting)
    {
        (_options.MaxPostingLength, _options.MaxRequirements) = (length, requirements);

        Assert.Contains(setting, Assert.Throws<ArgumentOutOfRangeException>(() => Match()).Message);
    }

    private static ChatModelReply[] LookUpAndSay() =>
    [
        ScriptedModel.CheckAnd("Has Jordan used C#?", "find_evidence", new { skill = "C#" }),
        ScriptedModel.Say("Jordan used C# on the tenant platform."),
    ];

    private static string AllText(ChatRequest request) => string.Join('\n',
    [
        request.Instructions,
        .. request.Messages.SelectMany(m => m.Content).Select(c => c switch
        {
            TextContent t => t.Text,
            ToolResultContent r => r.Result,
            ToolCallContent call => call.Arguments.GetRawText(),
            _ => throw new InvalidOperationException($"Unexpected {c.GetType().Name}."),
        }),
    ]);

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    /// <summary>A store written before a turn had a note for the chat model.</summary>
    private sealed class ForgetfulLog(FakeLog log) : IConversationLog
    {
        public async Task<Conversation?> GetAsync(ConversationId id, CancellationToken cancellationToken = default) =>
            await log.GetAsync(id, cancellationToken) is { } found
                ? found with { Turns = [.. found.Turns.Select(t => t with { HistoryNote = null })] }
                : null;

        public Task AppendAsync(ConversationId id, ConversationTurn turn, CancellationToken cancellationToken = default) =>
            log.AppendAsync(id, turn, cancellationToken);
    }

    /// <summary>Texts that hold one of the topic words are close to each other. It remembers what was searched for after the record was read.</summary>
    private sealed class CountingEmbedder(params string[] topic) : ITextEmbedder
    {
        private readonly HashSet<string> _record = [];

        public Exception? Failure { get; set; }

        public List<string> Searched { get; } = [];

        public int MaxTokens => 100;

        public int CountTokens(string text)
        {
            _record.Add(text);
            return text.Split(' ').Length;
        }

        public float[] Embed(string text)
        {
            if (Failure is not null)
            {
                throw Failure;
            }

            if (!_record.Contains(text))
            {
                Searched.Add(text);
            }

            return topic.Any(t => text.Contains(t, StringComparison.OrdinalIgnoreCase)) ? [1, 0] : [0, 0];
        }
    }
}
