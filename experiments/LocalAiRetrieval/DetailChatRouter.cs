using System.Text;
using System.Text.Json;
using Microsoft.ML.OnnxRuntime;
using OnRecord.Application.Queries;
using OnRecord.Domain.Knowledge;

namespace OnRecord.LocalAi;

/// <summary>
/// Bridges local retrieval with OnRecord's chat prompt architecture while preserving:
/// 1. Evidence rules (#140): only verified <c>(kind, id)</c> pairs leave the retriever — never author headings or
///    body excerpts — so the model must still call <c>get_project</c> to answer and populate <c>AnswerSources</c>.
/// 2. Policy and small-talk routing: leads are skipped whenever small talk or <c>check_question</c> matches.
/// 3. Graceful fallback: any runtime search failure is caught and logged, falling back to ordinary tool-only chat.
/// </summary>
internal sealed class DetailChatRouter
{
    private readonly KnowledgeBase _knowledge;
    private readonly RecordQueries _queries;
    private readonly RecordSearchCoordinator _coordinator;
    private readonly LeadFilter _filter;
    private readonly HashSet<(LeadKind, string)> _validIds;

    public DetailChatRouter(KnowledgeBase knowledge, IRecordRetriever? retriever, LeadFilter filter)
    {
        _knowledge = knowledge;
        _queries = new RecordQueries(knowledge);
        _coordinator = new RecordSearchCoordinator(_queries, retriever);
        _filter = filter;
        _validIds = knowledge.Skills.Select(s => (LeadKind.Skill, s.Name))
            .Concat(knowledge.Roles.Select(r => (LeadKind.Role, r.Id)))
            .Concat(knowledge.Projects.Select(p => (LeadKind.Project, p.Id)))
            .ToHashSet();
    }

    /// <summary>
    /// Optional static project directory (IDs and titles only — no summaries or facts).
    /// Note: #113 kept a static directory out of the default prompt; include only behind an explicit flag/experiment.
    /// </summary>
    public string BuildOptionalProjectDirectory()
    {
        if (_knowledge.Projects.Count == 0)
        {
            return "";
        }

        var sb = new StringBuilder();
        sb.AppendLine("Published projects (IDs and titles only; always call get_project(id) for details before answering):");
        foreach (var project in _knowledge.Projects)
        {
            sb.Append("- ").Append(project.Id).Append(": ").AppendLine(project.Title);
        }

        return sb.ToString().TrimEnd();
    }

    /// <summary>
    /// Returns verified, margin-pruned ID leads, or an empty array if skipped (small talk, policy match,
    /// below threshold, or runtime search error).
    /// </summary>
    public RetrievalLead[] GetLeads(string question)
    {
        if (_queries.MatchSmallTalk(question) is not null || _queries.CheckQuestion(question).Candidates.Count > 0)
        {
            return [];
        }

        try
        {
            var combined = _coordinator.Find(question, maxLeads: 3);
            return _filter.Select(combined.Leads, maxCount: 3)
                .Where(lead => _validIds.Contains((lead.Kind, lead.Id)))
                .ToArray();
        }
        catch (Exception ex) when (ex is OnnxRuntimeException or IOException or InvalidDataException or ArgumentException or TimeoutException)
        {
            Console.Error.WriteLine($"Continuing without retrieval leads after search error: {ex.GetType().Name}");
            return [];
        }
    }

    /// <summary>
    /// Formats a lead block containing only verified <c>(kind, id)</c> pairs (no headings or body text).
    /// In production, this block requires an <c>IChatModel</c> change to place per-question text after an explicit
    /// prompt-cache breakpoint so it does not invalidate the cached system instructions.
    /// </summary>
    public string? BuildLeadBlock(string question)
    {
        var leads = GetLeads(question);
        if (leads.Length == 0)
        {
            return null;
        }

        var payload = leads.Select(l => new
        {
            kind = l.Kind.ToString().ToLowerInvariant(),
            id = l.Id,
        });

        return """
            Local retrieval leads (unverified navigation IDs only — follow check_question and evidence rules):
            For any relevant project ID below, call get_project(id) to read the complete story rather than stopping at a summary, so your answer includes the specific mechanism, constraints, and outcome on record. Never claim experience that the returned tool results do not support.
            """ + "\n" + JsonSerializer.Serialize(payload);
    }
}
