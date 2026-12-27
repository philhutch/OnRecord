using OnRecord.Application.Queries;

namespace OnRecord.LocalAi;

public enum LeadKind
{
    Skill,
    Project,
    Role,
}

/// <summary>
/// One ranked lead returned by a local retriever. Only verified record IDs and optional structural section hints
/// leave the retriever — never raw body excerpts that could bypass <c>EvidenceCheck</c> or <c>AnswerSources</c>.
/// </summary>
public sealed record RetrievalLead(
    LeadKind Kind,
    string Id,
    float Score,
    string? SectionHint = null);

/// <summary>
/// A context-enriched passage extracted from a published knowledge snapshot.
/// </summary>
public sealed record RecordPassage(
    LeadKind Kind,
    string Id,
    string Text,
    string? SectionHint = null);

/// <summary>
/// Clean Architecture port for optional local retrieval. Direct <see cref="RecordQueries"/> lookups remain
/// deterministic and authoritative; a lead never upgrades <see cref="EvidenceStatus"/>.
/// </summary>
public interface IRecordRetriever
{
    string Name { get; }

    IReadOnlyList<RetrievalLead> Search(string query, int limit);
}

/// <summary>
/// Combined output of deterministic matching plus optional local AI leads.
/// </summary>
public sealed record CombinedRetrieval(
    RequirementMatch Direct,
    IReadOnlyList<RetrievalLead> Leads);
