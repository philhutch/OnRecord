using OnRecord.Application.Chat;
using OnRecord.Application.JobMatch;
using OnRecord.Application.Queries;

namespace OnRecord.ChatApi;

/// <summary>
/// The body of POST /match: a whole job posting as the visitor pasted it. <see cref="ConversationId"/> and <see cref="Source"/>
/// work as in <see cref="ChatRequestBody"/>.
/// </summary>
public sealed record MatchRequestBody(string? Posting, string? ConversationId, string? Source = null);

/// <summary>
/// The reply to POST /match: the requirement lines with what is on record for each, and the posting's other lines, both in the
/// posting's order. <see cref="Answer"/> is what to tell the visitor when there is no result, and null when there is.
/// </summary>
public sealed record MatchResponseBody(
    string? ConversationId,
    JobMatchOutcome Outcome,
    string? Answer,
    IReadOnlyList<RequirementBody> Requirements,
    IReadOnlyList<string> Skipped);

/// <summary>
/// One requirement line. <see cref="Sources"/> holds every project that shows one of the matched skills, best first, and each names
/// the skills it shows. A project is no evidence for the line's other skills, and no match means only that no name matched.
/// </summary>
public sealed record RequirementBody(
    string Text,
    bool NiceToHave,
    IReadOnlyList<SkillMatchBody> Matches,
    IReadOnlyList<RequirementSourceBody> Sources);

/// <summary>
/// Words in the line that name a skill on record, for a front end to highlight. Two matches can share some of the words, as
/// "Microsoft Azure" and "Azure SQL" do in "Microsoft Azure SQL".
/// </summary>
public sealed record SkillMatchBody(int Start, int Length, string Skill, EvidenceStatus Status, string? Note);

/// <summary>A project on the resume page, as in <see cref="ChatSourceBody"/>, and which of the line's skills it shows.</summary>
public sealed record RequirementSourceBody(string Kind, string Title, string Anchor, IReadOnlyList<string> Skills);

public static class MatchEndpoint
{
    public const string UnavailableAnswer = "I can't match a posting right now. Please try again in a few minutes.";

    public static async Task<IResult> HandleAsync(
        MatchRequestBody? body,
        HttpContext http,
        MatchJobPosting match,
        ClientKeys clientKeys,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        // An id that doesn't parse starts a new chat; it never reaches the log.
        ConversationId.TryParse(body?.ConversationId, out var conversationId);
        var posting = new JobPosting(body?.Posting ?? "", conversationId, clientKeys.For(http)) { Source = body?.Source };

        JobMatchResult result;
        try
        {
            result = await match.MatchAsync(posting, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            loggers.CreateLogger(typeof(MatchEndpoint)).LogError(ex, "Matching a job posting failed.");
            return Results.Json(
                new MatchResponseBody(conversationId?.Value, JobMatchOutcome.Unavailable, UnavailableAnswer, [], []),
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        var response = new MatchResponseBody(
            result.ConversationId?.Value,
            result.Outcome,
            result.Answer,
            result.Requirements.Select(ToBody).ToList(),
            result.Skipped);
        return result.Outcome switch
        {
            JobMatchOutcome.Rejected => Results.BadRequest(response),
            JobMatchOutcome.LimitReached => Results.Json(response, statusCode: StatusCodes.Status429TooManyRequests),
            _ => Results.Ok(response),
        };
    }

    private static RequirementBody ToBody(MatchedRequirement requirement) => new(
        requirement.Text,
        requirement.NiceToHave,
        requirement.Places.Select(p => new SkillMatchBody(p.Start, p.Length, p.Skill, p.Status, p.Note)).ToList(),
        requirement.Projects.Select(p => new RequirementSourceBody("project", p.Title, RecordAnchors.Project(p.Id), p.Skills)).ToList());
}
