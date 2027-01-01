using System.Text.Json;
using OnRecord.Application.Chat;
using OnRecord.Application.Ports;
using OnRecord.Application.Queries;
using OnRecord.Application.Tools;
using OnRecord.Domain.Knowledge;

namespace OnRecord.Application.Evaluation;

/// <summary>A draft whose truth is known, and the lookups the model is taken to have made before it.</summary>
public sealed record QuoteSeed(string Id, string Kind, bool Wrong, string Question, IReadOnlyList<string> Open, bool List, string Draft);

public sealed record QuoteSeedResult(QuoteSeed Seed, DraftVerdict? Verdict, string Raw, long OutputTokens, SecondLookVerdict? SecondLook);

/// <summary>
/// Experiment for #167. Puts a seeded draft in the model's mouth after real lookups, has the real model write only the
/// evidence lines for it, and records what both checks say.
/// </summary>
public static class QuoteSeeds
{
    public static async Task<QuoteSeedResult> RunAsync(
        QuoteSeed seed, IChatModel model, KnowledgeBase knowledge, IUsageGuard guard, IConversationLog log, string mode, CancellationToken cancellationToken)
    {
        var scripted = new Scripted(seed, model, mode);
        var chat = new AnswerVisitorQuestion(
            scripted, new RecordToolbox(new RecordQueries(knowledge), knowledge), guard, log, knowledge, new ChatOptions { RecordQuotedEvidence = mode != "second-look", RecordSecondLook = mode == "second-look" });
        var answer = await chat.AskAsync(new VisitorQuestion(seed.Question, null, LiveEvaluator.ClientKey), cancellationToken).ConfigureAwait(false);
        return new QuoteSeedResult(seed, answer.Verdicts.FirstOrDefault(), scripted.Raw, scripted.OutputTokens, answer.SecondLooks.FirstOrDefault(l => l.Kind == "real"));
    }

    private sealed class Scripted(QuoteSeed seed, IChatModel real, string mode) : IChatModel
    {
        private int _calls;

        public string Raw { get; private set; } = "";

        public long OutputTokens { get; private set; }

        public int MaxOutputTokens => real.MaxOutputTokens;

        public async Task<ChatModelReply> CompleteAsync(ChatRequest request, CancellationToken cancellationToken = default)
        {
            // The second look has no tools, and is always the real model.
            if (request.Tools.Count == 0)
            {
                return await real.CompleteAsync(request, cancellationToken).ConfigureAwait(false);
            }

            _calls++;
            if (_calls == 1)
            {
                List<ChatContent> calls = [Call("check", "check_question", new { question = seed.Question, visitorLanguage = "en" })];
                if (seed.List)
                {
                    calls.Add(Call("list", "list_experience", new { }));
                }

                calls.AddRange(seed.Open.Select((id, i) => Call($"open{i}", "get_project", new { idOrTitle = id })));
                return new ChatModelReply(calls, ChatStopReason.ToolCalls, ChatUsage.None);
            }

            // The word check sent the draft back: its first verdict is all this needs.
            if (_calls > 2)
            {
                return new ChatModelReply([], ChatStopReason.Finished, ChatUsage.None);
            }

            if (mode == "second-look")
            {
                return new ChatModelReply([new TextContent(seed.Draft)], ChatStopReason.Finished, ChatUsage.None);
            }

            // after: the draft is an earlier reply, and the model adds the lines to it. It can tell that the draft is wrong and
            // write lines for a better one. same-reply: it writes the draft and its lines in one reply, as in a real chat.
            // prefill: the model goes on from the draft inside the same reply.
            IReadOnlyList<ChatMessage> messages = mode switch
            {
                "after" =>
                [
                    .. request.Messages,
                    ChatMessage.Assistant(seed.Draft),
                    ChatMessage.User("This is an automatic step, not the visitor. Add the evidence lines for your answer above, exactly as it stands. Write only the evidence lines."),
                ],
                "same-reply" =>
                [
                    .. request.Messages,
                    ChatMessage.User($"This is an automatic step, not the visitor. Now write your reply: the text between the tags word for word, without the tags and without changing anything, then its evidence lines.\n<answer>\n{seed.Draft}\n</answer>"),
                ],
                _ => [.. request.Messages, ChatMessage.Assistant(seed.Draft + "\n\n" + QuotedEvidence.Marker)],
            };
            var reply = await real.CompleteAsync(request with { Messages = messages }, cancellationToken).ConfigureAwait(false);
            Raw = reply.Text;
            OutputTokens = reply.Usage.OutputTokens;
            var text = mode == "prefill" ? QuotedEvidence.Marker + " " + reply.Text : reply.Text;
            var lines = text.Split('\n').Where(l => l.TrimStart().StartsWith(QuotedEvidence.Marker, StringComparison.Ordinal));
            return new ChatModelReply([new TextContent(seed.Draft + "\n" + string.Join('\n', lines))], ChatStopReason.Finished, reply.Usage);
        }

        private static ToolCallContent Call(string id, string name, object arguments) =>
            new(id, name, JsonSerializer.SerializeToElement(arguments));
    }
}
