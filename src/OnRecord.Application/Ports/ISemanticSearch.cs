namespace OnRecord.Application.Ports;

/// <summary>Ranks possible sources in one published knowledge snapshot. A hit never changes evidence status.</summary>
public interface ISemanticSearch
{
    IReadOnlyList<SemanticHit> Search(string text, int limit);
}

public enum SemanticSourceKind { Skill, Project, Role }

/// <summary>Id is the canonical skill name, project id or role id. Scores are specific to the index.</summary>
public sealed record SemanticHit(SemanticSourceKind Kind, string Id, float Score);
