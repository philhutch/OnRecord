using System.Text;
using System.Text.Json;
using OnRecord.Application.Queries;
using OnRecord.Domain.Knowledge;

namespace OnRecord.LocalAi;

/// <summary>
/// Bridges local AI retrieval with OnRecord's chat prompt architecture while preserving:
/// 1. Prompt caching (static project directory sits in the cached system prompt; per-question leads sit in a separate
///    post-cache block or user context wrapper).
/// 2. PR #140's <c>EvidenceCheck</c> and <c>AnswerSources</c> (only verified IDs and structural section names are passed;
///    raw project facts are never injected, so the model must still call <c>get_project</c> to answer with detail).
/// 3. Policy and small-talk routing (hints are skipped whenever small talk or <c>check_question</c> triggers).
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
    /// Compact static project index (IDs and titles only — no summaries or facts) for the cached system prompt.
    /// Safe under PR #140's <c>EvidenceCheck</c> because titles contain no body claims and still require <c>get_project</c>.
    /// </summary>
    public string BuildCachedProjectDirectory()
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
    /// Returns verified, margin-pruned ID leads for a post-cache block, or null if skipped (small talk, policy match,
    /// or no lead clears the calibrated threshold).
    /// </summary>
    public RetrievalLead[] GetLeads(string question)
    {
        if (_queries.MatchSmallTalk(question) is not null || _queries.CheckQuestion(question).Candidates.Count > 0)
        {
            return [];
        }

        var combined = _coordinator.Find(question, maxLeads: 3);
        var filtered = _filter.Select(combined.Leads, maxCount: 3)
            .Where(lead => _validIds.Contains((lead.Kind, lead.Id)))
            .ToArray();

        return filtered;
    }

    /// <summary>
    /// Formats a post-cache routing note containing only verified IDs and structural section cues (never body excerpts),
    /// instructing the model to open the full project story via <c>get_project</c> for rich detail.
    /// </summary>
    public string? BuildPostCacheLeadBlock(string question)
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
            section = l.SectionHint,
        });

        return """
            Local retrieval leads (unverified navigation hints only — follow check_question and evidence rules):
            For any relevant project lead below, call get_project(id) to read the complete story rather than stopping at a summary, so your answer includes the specific mechanism, constraints, and outcome on record. Never claim experience that the returned tool results do not support.
            """ + "\n" + JsonSerializer.Serialize(payload);
    }
}
