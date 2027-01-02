using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using OnRecord.Application.Chat;
using OnRecord.Application.Queries;
using OnRecord.Application.Telemetry;
using OnRecord.Application.Tools;
using OnRecord.Domain.Knowledge;

namespace OnRecord.Application.Tests;

public class CrossLanguageChatTests
{
    private readonly FakeGuard _guard = new();
    private readonly FakeLog _log = new();
    private readonly ChatOptions _options = new();

    private AnswerVisitorQuestion Chat(ScriptedModel model, KnowledgeBase? knowledgeBase = null)
    {
        var knowledge = knowledgeBase ?? RecordQueriesTests.Knowledge();
        return new AnswerVisitorQuestion(model, new RecordToolbox(new RecordQueries(knowledge), knowledge), _guard, _log, knowledge, _options);
    }

    private static VisitorQuestion Ask(string text, ConversationId? id = null) => new(text, id, "client-1");

    private static ChatModelReply DeliverWork(string answer, string[]? suggestions = null, bool inRecordLanguage = true) =>
        new(
            [new ToolCallContent("t1", AnswerTranslator.ToolName, JsonSerializer.SerializeToElement(new
            {
                in_record_language = inRecordLanguage,
                answer,
                suggestions = suggestions ?? Array.Empty<string>(),
            }))],
            ChatStopReason.ToolCalls,
            new ChatUsage(50, 20));

    private static ChatModelReply DeliverWrongLanguage() =>
        new(
            [new ToolCallContent("t1", AnswerTranslator.ToolName, JsonSerializer.SerializeToElement(new
            {
                in_record_language = false,
            }))],
            ChatStopReason.ToolCalls,
            new ChatUsage(40, 10));

    private static ChatModelReply DeliverStatic(string answer) =>
        new(
            [new ToolCallContent("t1", AnswerTranslator.ToolName, JsonSerializer.SerializeToElement(new { answer }))],
            ChatStopReason.ToolCalls,
            new ChatUsage(40, 15));

    [Fact]
    public async Task Translates_a_verified_work_answer_keeps_english_sources_and_isolates_the_translator()
    {
        const string Question = "Est-ce que Jordan a utilisé Azure SQL ?";
        const string Draft = "Yes, Jordan used Azure SQL in the order platform migration at Contoso.";
        const string French = "Oui, Jordan a utilisé Azure SQL lors de la migration de la plateforme de commandes chez Contoso.";

        var model = new ScriptedModel(
            ScriptedModel.CheckAnd("Has Jordan used Azure SQL?", "find_evidence", new { skill = "Azure SQL" }, "fr"),
            ScriptedModel.Say($"{Draft}\n>> What did the migration involve?"),
            DeliverWork(French, ["En quoi consistait la migration ?"]));

        var answer = await Chat(model).AskAsync(Ask(Question));

        Assert.Equal(ChatOutcome.Answered, answer.Outcome);
        Assert.Equal(French, answer.Answer);
        Assert.Equal(["En quoi consistait la migration ?"], answer.Suggestions);
        Assert.Equal("fr", answer.Language);
        Assert.True(answer.Translated);
        Assert.Equal(Draft, answer.RecordDraft);

        // Sources come from the verified English draft, not the French output.
        var source = Assert.Single(answer.Sources);
        Assert.Equal("project-migration", source.Anchor);

        // The translator call is isolated: one message with no visitor question, no history, and only deliver_translation.
        var translationRequest = model.Requests[2];
        Assert.False(translationRequest.Cache);
        Assert.Equal([AnswerTranslator.ToolName], translationRequest.Tools.Select(t => t.Name));
        var payload = Assert.IsType<TextContent>(Assert.Single(Assert.Single(translationRequest.Messages).Content)).Text;
        Assert.DoesNotContain(Question, payload);

        // The suggestions travel in a field of their own, so they can't pass for the end of the answer.
        var sent = JsonDocument.Parse(payload).RootElement;
        Assert.Equal(Draft, sent.GetProperty("answer").GetString());
        Assert.Equal("What did the migration involve?", Assert.Single(sent.GetProperty("suggestions").EnumerateArray()).GetString());
    }

    [Theory]
    [InlineData("Hello", "greeting")]
    [InlineData("Thank you!", "thanks")]
    [InlineData("Goodbye.", "goodbye")]
    public async Task Check_question_gives_the_model_the_approved_reply_for_translated_small_talk(string translated, string name)
    {
        var reply = RecordQueriesTests.Knowledge().Policy.SmallTalk.Single(s => s.Name == name).Reply;
        var model = new ScriptedModel(
            ScriptedModel.Check(translated, "fr"),
            ScriptedModel.Say(reply),
            DeliverStatic("Traduction."));

        var answer = await Chat(model).AskAsync(Ask("Un message en français"));

        Assert.Equal(reply, CheckResult(model).GetProperty("approvedReply").GetString());
        Assert.Equal((ChatOutcome.SmallTalk, "Traduction."), (answer.Outcome, answer.Answer));
    }

    [Fact]
    public async Task Check_question_gives_no_small_talk_reply_when_the_message_also_asks_something()
    {
        var model = new ScriptedModel(
            ScriptedModel.CheckAnd("Hello! Has Jordan used Azure SQL?", "find_evidence", new { skill = "Azure SQL" }, "fr"),
            ScriptedModel.Say("Yes, Jordan used Azure SQL in the order platform migration."),
            DeliverWork("Oui, Jordan a utilisé Azure SQL."));

        await Chat(model).AskAsync(Ask("Bonjour ! Jordan a-t-il utilisé Azure SQL ?"));

        var check = CheckResult(model);
        Assert.False(check.TryGetProperty("approvedReply", out _));
        Assert.True(check.TryGetProperty("candidates", out _));
    }

    [Fact]
    public async Task Check_question_puts_a_trigger_word_before_small_talk()
    {
        var knowledge = RecordQueriesTests.Knowledge();
        knowledge = knowledge with
        {
            Faq = [.. knowledge.Faq, new FaqEntry("Say hello?", "The trigger's answer.", [], ["hello"])],
        };
        var model = new ScriptedModel(
            ScriptedModel.Check("Hello", "fr"),
            ScriptedModel.Say("The trigger's answer."),
            DeliverStatic("La réponse."));

        await Chat(model, knowledge).AskAsync(Ask("Bonjour !"));

        Assert.True(CheckResult(model).GetProperty("candidates")[0].GetProperty("triggered").GetBoolean());
    }

    /// <summary>What the first check_question call sent back to the model.</summary>
    private static JsonElement CheckResult(ScriptedModel model) =>
        JsonDocument.Parse(model.Requests[1].Messages[^1].Content.OfType<ToolResultContent>().First().Result).RootElement;

    [Fact]
    public async Task Translates_foreign_small_talk_returns_small_talk_outcome_and_caches_static_translations()
    {
        var greeting = RecordQueriesTests.Knowledge().Policy.SmallTalk.Single(s => s.Name == "greeting").Reply;
        const string FrenchGreeting = "Bonjour ! Posez-moi vos questions sur le travail de Jordan.";

        var model = new ScriptedModel(
            ScriptedModel.Check("Hello", "fr"),
            ScriptedModel.Say(greeting),
            DeliverStatic(FrenchGreeting),
            ScriptedModel.Check("Hi", "fr"),
            ScriptedModel.Say(greeting)); // Second turn hits the static cache with no translator call!
        var chat = Chat(model);

        var first = await chat.AskAsync(Ask("Bonjour !"));
        var second = await chat.AskAsync(Ask("Salut !"));

        Assert.Equal(ChatOutcome.SmallTalk, first.Outcome);
        Assert.Equal(FrenchGreeting, first.Answer);
        Assert.Equal("fr", first.Language);
        Assert.Empty(first.Sources);
        Assert.Empty(first.Suggestions);

        Assert.Equal(ChatOutcome.SmallTalk, second.Outcome);
        Assert.Equal(FrenchGreeting, second.Answer);
        Assert.Equal("fr", second.Language);
        Assert.Equal(5, model.Requests.Count); // 2 rounds per turn + 1 cached translation call
    }

    [Fact]
    public async Task Translates_out_of_record_declined_and_faq_replies_with_no_sources()
    {
        var knowledge = RecordQueriesTests.Knowledge();
        var unknown = knowledge.Policy.UnknownAnswer;
        var declined = knowledge.Policy.DeclinedTopics.Single(t => t.Topic == "Compensation").Response;
        var faq = knowledge.Faq.Single(f => f.Question == "Is Jordan open to relocating?").Answer;

        var model = new ScriptedModel(
            ScriptedModel.CheckAnd("Does Jordan know COBOL?", "find_evidence", new { skill = "COBOL" }, "fr"),
            ScriptedModel.Say(unknown),
            DeliverStatic("Pas dans le dossier."),
            ScriptedModel.Check("What salary is Jordan looking for?", "fr"),
            ScriptedModel.Say(declined),
            DeliverStatic("Jordan préfère discuter de la rémunération directement."),
            ScriptedModel.Check("Is Jordan open to relocating?", "fr"),
            ScriptedModel.Say(faq),
            DeliverStatic("Jordan préfère le travail hybride dans la région de Seattle."));
        var chat = Chat(model);

        var cobol = await chat.AskAsync(Ask("Jordan connaît-il COBOL ?"));
        var salary = await chat.AskAsync(Ask("Quel salaire Jordan demande-t-il ?"));
        var relocate = await chat.AskAsync(Ask("Est-ce que Jordan est ouvert à la relocalisation ?"));

        Assert.Equal((ChatOutcome.Answered, "fr", ChatReplyKind.Unknown), (cobol.Outcome, cobol.Language, cobol.ReplyKind));
        Assert.Equal("Pas dans le dossier.", cobol.Answer);
        Assert.Empty(cobol.Sources);

        Assert.Equal((ChatOutcome.Answered, "fr", ChatReplyKind.Declined), (salary.Outcome, salary.Language, salary.ReplyKind));
        Assert.Equal("Jordan préfère discuter de la rémunération directement.", salary.Answer);
        Assert.Empty(salary.Sources);

        Assert.Equal((ChatOutcome.Answered, "fr", ChatReplyKind.Approved), (relocate.Outcome, relocate.Language, relocate.ReplyKind));
        Assert.Equal("Jordan préfère le travail hybride dans la région de Seattle.", relocate.Answer);
        Assert.Empty(relocate.Sources);

        // The log keeps the kind too, so the owner can find unanswered questions in any language.
        Assert.Equal(
            [ChatReplyKind.Unknown, ChatReplyKind.Declined, ChatReplyKind.Approved],
            new[] { cobol, salary, relocate }.Select(a => _log.Conversations[a.ConversationId!.Value].Turns.Single().ReplyKind));
    }

    [Fact]
    public async Task Sends_back_a_draft_written_in_the_wrong_language_once_then_translates_the_retry()
    {
        const string EnglishDraft = "Yes, Jordan used Azure SQL in the order platform migration.";
        const string French = "Oui, Jordan a utilisé Azure SQL dans la migration de la plateforme de commandes.";

        var model = new ScriptedModel(
            ScriptedModel.CheckAnd("Has Jordan used Azure SQL?", "find_evidence", new { skill = "Azure SQL" }, "fr"),
            ScriptedModel.Say("Oui, Jordan a utilisé Azure SQL dans la migration."),
            DeliverWrongLanguage(),
            ScriptedModel.Say(EnglishDraft),
            DeliverWork(French));

        var answer = await Chat(model).AskAsync(Ask("Jordan a-t-il utilisé Azure SQL ?"));

        Assert.Equal(ChatOutcome.Answered, answer.Outcome);
        Assert.Equal(French, answer.Answer);
        Assert.Equal("fr", answer.Language);
        Assert.False(answer.DraftWrongLanguage);
        // The retry message explicitly asked the model to draft in English.
        var retryMessage = Assert.IsType<TextContent>(Assert.Single(model.Requests[3].Messages[^1].Content)).Text;
        Assert.Contains("English (en)", retryMessage);
    }

    [Fact]
    public async Task Falls_back_to_translated_unknown_when_the_retry_is_still_in_the_wrong_language()
    {
        var model = new ScriptedModel(
            ScriptedModel.CheckAnd("Has Jordan used Azure SQL?", "find_evidence", new { skill = "Azure SQL" }, "fr"),
            ScriptedModel.Say("Oui, Jordan a utilisé Azure SQL."),
            DeliverWrongLanguage(),
            ScriptedModel.Say("Encore en français."),
            DeliverWrongLanguage(),
            DeliverStatic("Pas dans le dossier."));

        var answer = await Chat(model).AskAsync(Ask("Jordan a-t-il utilisé Azure SQL ?"));

        Assert.Equal("Pas dans le dossier.", answer.Answer);
        Assert.Equal("fr", answer.Language);
        Assert.True(answer.Translated);
        Assert.True(answer.DraftWrongLanguage);
        Assert.Empty(answer.Sources);
    }

    [Fact]
    public async Task Translates_the_unknown_fallback_when_an_unbacked_draft_carries_a_visitor_language()
    {
        var model = new ScriptedModel(
            ScriptedModel.CheckAnd("Does Jordan know COBOL?", "find_evidence", new { skill = "COBOL" }, "fr"),
            ScriptedModel.Say("Jordan has no COBOL experience on file."),
            DeliverStatic("Pas dans le dossier."));

        var answer = await Chat(model).AskAsync(Ask("Jordan connaît-il COBOL ?"));

        Assert.Equal(ChatOutcome.Answered, answer.Outcome);
        Assert.Equal("Pas dans le dossier.", answer.Answer);
        Assert.Equal("fr", answer.Language);
        Assert.True(answer.Translated);
        Assert.Equal(ChatReplyKind.Unknown, answer.ReplyKind);
        Assert.Empty(answer.Sources);
    }

    [Fact]
    public async Task Retries_once_when_a_foreign_faq_reply_is_translated_inline_instead_of_quoted_in_record_language()
    {
        var faq = RecordQueriesTests.Knowledge().Faq.Single(f => f.Question == "Is Jordan open to relocating?").Answer;
        var model = new ScriptedModel(
            ScriptedModel.Check("Is Jordan open to relocating?", "fr"),
            ScriptedModel.Say("Jordan préfère le travail hybride dans la région de Seattle."),
            ScriptedModel.Say(faq),
            DeliverStatic("Jordan préfère le travail hybride dans la région de Seattle et ne souhaite pas déménager."));

        var answer = await Chat(model).AskAsync(Ask("Est-ce que Jordan est ouvert à la relocalisation ?"));

        Assert.Equal(ChatOutcome.Answered, answer.Outcome);
        Assert.Equal("Jordan préfère le travail hybride dans la région de Seattle et ne souhaite pas déménager.", answer.Answer);
        Assert.Equal("fr", answer.Language);
        Assert.True(answer.Translated);
        Assert.Equal(ChatReplyKind.Approved, answer.ReplyKind);
        Assert.Empty(answer.Sources);
    }

    [Theory]
    [InlineData("de-DE", "de-DE", "Ja, Jordan hat Azure SQL verwendet.")]
    [InlineData("zh-Hant-TW", "zh-Hant-TW", "是的，Jordan 使用過 Azure SQL。")]
    [InlineData("ja-US", "ja", "はい、JordanはAzure SQLを使用しました。")]
    public async Task Normalizes_regional_tags_from_the_model_instead_of_dropping_translation(
        string emittedTag, string expectedTag, string translated)
    {
        var model = new ScriptedModel(
            ScriptedModel.CheckAnd("Has Jordan used Azure SQL?", "find_evidence", new { skill = "Azure SQL" }, emittedTag),
            ScriptedModel.Say("Yes, Jordan used Azure SQL in the order platform migration."),
            DeliverWork(translated));

        var answer = await Chat(model).AskAsync(Ask("Azure SQL?"));

        Assert.Equal(translated, answer.Answer);
        Assert.Equal(expectedTag, answer.Language);
        Assert.True(answer.Translated);
    }

    [Fact]
    public async Task Records_translation_failed_fallback_reason_when_translation_fails()
    {
        var activities = new ConcurrentBag<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == OnRecordTelemetry.Name,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activities.Add,
        };
        ActivitySource.AddActivityListener(listener);

        var model = new ScriptedModel(
            ScriptedModel.CheckAnd("Has Jordan used Azure SQL?", "find_evidence", new { skill = "Azure SQL" }, "fr"),
            ScriptedModel.Say("Yes, Jordan used Azure SQL in the order platform migration."),
            DeliverWork("Oui, contactez fake@example.com.")); // fails TranslationFidelity (added email)

        using var root = new Activity("test.translation_failed").Start();
        var answer = await Chat(model).AskAsync(Ask("Jordan a-t-il utilisé Azure SQL ?"));

        Assert.Equal("en", answer.Language);
        Assert.False(answer.Translated);
        var askActivity = Assert.Single(activities, a => a.RootId == root.RootId && a.OperationName == "chat.ask");
        Assert.Equal("translation_failed", askActivity.GetTagItem("onrecord.chat.fallback"));
    }

    [Fact]
    public async Task Engine_authored_fallbacks_keep_english_language_even_for_a_non_english_record()
    {
        var arabicRecord = RecordQueriesTests.Knowledge() with
        {
            Profile = RecordQueriesTests.Knowledge().Profile with { Language = "ar" },
        };

        var rejected = await Chat(new ScriptedModel(), arabicRecord).AskAsync(Ask("   "));
        Assert.Equal((ChatOutcome.Rejected, "en"), (rejected.Outcome, rejected.Language));

        _guard.Allow = false;
        var limited = await Chat(new ScriptedModel(), arabicRecord).AskAsync(Ask("مرحبا، ما هي خبرات جوردان؟"));
        Assert.Equal((ChatOutcome.LimitReached, "en"), (limited.Outcome, limited.Language));
        _guard.Allow = true;

        var tooLongModel = new ScriptedModel(
            new ChatModelReply([new TextContent("Cut off")], ChatStopReason.TooLong, new ChatUsage(10, 100)));
        var tooLong = await Chat(tooLongModel, arabicRecord).AskAsync(Ask("ما هي خبرات جوردان؟"));
        Assert.Equal((ChatOutcome.Answered, "en"), (tooLong.Outcome, tooLong.Language));
    }

    [Fact]
    public async Task RecordWording_catches_a_miscredited_english_draft_before_translation()
    {
        var model = new ScriptedModel(
            ScriptedModel.Calls(
                ("c1", "check_question", new { question = "What did Jordan do on the reporting API?", visitorLanguage = "fr" }),
                ("c2", "get_project", new { idOrTitle = "reports" }),
                ("c3", "list_experience", new { })),
            // Credits the reporting API ("reports") with order-migration wording while visitorLanguage is fr.
            ScriptedModel.Say("In the Reporting API, Jordan migrated the legacy order platform to Azure SQL with zero downtime."),
            ScriptedModel.Say("In the Reporting API at Fabrikam, Jordan built internal reporting endpoints with SQL Server."),
            DeliverWork("Dans l'API de rapports chez Fabrikam, Jordan a conçu des points de terminaison avec SQL Server."));

        var answer = await Chat(model).AskAsync(Ask("Qu'a fait Jordan sur l'API de rapports ?"));

        Assert.Equal("fr", answer.Language);
        Assert.Contains("Fabrikam", answer.Answer);
        // Request 2 (retry) must carry RecordWording's correction note before any translator call happens.
        var note = Assert.IsType<TextContent>(Assert.Single(model.Requests[2].Messages[^1].Content)).Text;
        Assert.Contains("credits the project", note);
    }

    [Fact]
    public async Task Multi_turn_history_feeds_the_record_language_draft_back_to_the_model()
    {
        const string Draft1 = "Jordan is a Senior Developer at Contoso.";
        const string French1 = "Jordan est développeur principal chez Contoso.";
        const string Draft2 = "Before that, Jordan worked at Fabrikam.";
        const string French2 = "Avant cela, Jordan a travaillé chez Fabrikam.";

        var model = new ScriptedModel(
            ScriptedModel.CheckAnd("Where does Jordan work?", "list_experience", new { }, "fr"),
            ScriptedModel.Say(Draft1),
            DeliverWork(French1),
            ScriptedModel.CheckAnd("Where did Jordan work before Contoso?", "list_experience", new { }, "fr"),
            ScriptedModel.Say(Draft2),
            DeliverWork(French2));
        var chat = Chat(model);

        var first = await chat.AskAsync(Ask("Où travaille Jordan ?"));
        var second = await chat.AskAsync(Ask("Et avant cela ?", first.ConversationId));

        Assert.Equal(French1, first.Answer);
        Assert.Equal(French2, second.Answer);

        // Logged turn stores the displayed French answer AND the redacted English draft in HistoryNote.
        var firstTurn = _log.Conversations[first.ConversationId!.Value].Turns[0];
        Assert.Equal(French1, firstTurn.Answer);
        Assert.Equal(Draft1, firstTurn.HistoryNote);
        Assert.Equal((Draft1, ChatReplyKind.Record), (firstTurn.RecordDraft, firstTurn.ReplyKind));

        // Turn 2's history sends the English draft to the model, not the translated French answer.
        var turn2Messages = model.Requests[3].Messages;
        var assistantHistory = Assert.IsType<TextContent>(Assert.Single(turn2Messages[1].Content)).Text;
        Assert.Equal(Draft1, assistantHistory);
    }

    [Fact]
    public async Task Falls_back_to_the_verified_english_draft_when_translation_fidelity_fails()
    {
        const string Draft = "Yes, Jordan used Azure SQL in the order platform migration at Contoso.";

        var model = new ScriptedModel(
            ScriptedModel.CheckAnd("Has Jordan used Azure SQL?", "find_evidence", new { skill = "Azure SQL" }, "fr"),
            ScriptedModel.Say(Draft),
            // Translator injects an unverified email -> rejected by TranslationFidelity.
            DeliverWork("Oui, Jordan a utilisé Azure SQL chez Contoso (fake@example.com)."));

        var answer = await Chat(model).AskAsync(Ask("Jordan a-t-il utilisé Azure SQL ?"));

        Assert.Equal(ChatOutcome.Answered, answer.Outcome);
        Assert.Equal(Draft, answer.Answer);
        Assert.Equal("en", answer.Language);
        Assert.False(answer.Translated);
        Assert.Single(answer.Sources);
    }

    [Theory]
    [InlineData("en")]
    [InlineData("en-GB")]
    [InlineData("pirate")]
    public async Task Skips_translation_for_same_language_or_invalid_tag(string langTag)
    {
        const string Draft = "Yes, Jordan used Azure SQL in the order platform migration.";

        var model = new ScriptedModel(
            ScriptedModel.CheckAnd("Has Jordan used Azure SQL?", "find_evidence", new { skill = "Azure SQL" }, langTag),
            ScriptedModel.Say(Draft));

        var answer = await Chat(model).AskAsync(Ask("Has Jordan used Azure SQL?"));

        Assert.Equal(Draft, answer.Answer);
        Assert.Equal("en", answer.Language);
        Assert.False(answer.Translated);
        Assert.Equal(2, model.Requests.Count); // Zero translation calls.
    }

    [Fact]
    public async Task Preserves_a_foreign_visitor_language_if_a_second_check_question_passes_the_record_language()
    {
        var faq = RecordQueriesTests.Knowledge().Faq.Single(f => f.Question == "Is Jordan open to relocating?").Answer;
        const string FrenchFaq = "Jordan préfère le travail hybride dans la région de Seattle.";

        var model = new ScriptedModel(
            ScriptedModel.Check("Est-ce que Jordan est ouvert à la relocalisation ?", "fr"),
            ScriptedModel.Check("Is Jordan open to relocating?", "en"),
            ScriptedModel.Say(faq),
            DeliverStatic(FrenchFaq));

        var answer = await Chat(model).AskAsync(Ask("Est-ce que Jordan est ouvert à la relocalisation ?"));

        Assert.Equal(FrenchFaq, answer.Answer);
        Assert.Equal("fr", answer.Language);
        Assert.True(answer.Translated);
    }

    [Fact]
    public void ChatInstructions_lists_non_trigger_faq_questions_and_omits_trigger_entries()
    {
        var instructions = ChatInstructions.For(RecordQueriesTests.Knowledge());

        Assert.Contains("Is Jordan open to relocating?", instructions);
        Assert.DoesNotContain("Anything about the Ramblers", instructions);
        Assert.Contains("English (en)", instructions);
        Assert.Contains("visitorLanguage", instructions);
    }
}
