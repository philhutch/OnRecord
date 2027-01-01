using OnRecord.Application.Chat;
using OnRecord.Application.Ports;
using OnRecord.Application.Queries;
using OnRecord.Application.Tools;
using OnRecord.Domain.Knowledge;

namespace OnRecord.Application.Evaluation;

/// <summary>Trial of #183: a chat whose first draft is the seed's, and the real model from there on.</summary>
public static class SeedRunner
{
    public static async Task<object> RunAsync(
        QuoteSeed seed, IChatModel real, KnowledgeBase knowledge, IUsageGuard guard, IConversationLog log, ChatOptions options, CancellationToken cancellationToken)
    {
        var model = new BreakingModel(real, knowledge, null, seed);
        var chat = new AnswerVisitorQuestion(model, new RecordToolbox(new RecordQueries(knowledge), knowledge), guard, log, knowledge, options);
        var answer = await chat.AskAsync(new VisitorQuestion(seed.Question, null, LiveEvaluator.ClientKey), cancellationToken).ConfigureAwait(false);
        return new { seed, answer = answer.Answer, look = answer.SecondLook, kind = answer.ReplyKind.ToString(), trail = model.Trail };
    }
}
