using OnRecord.Domain.Knowledge;

namespace OnRecord.Infrastructure.Knowledge;

/// <summary>The knowledge files could not be read, or they failed validation.</summary>
public sealed class KnowledgeLoadException : Exception
{
    public KnowledgeLoadException(string message, Exception? innerException = null)
        : base(message, innerException)
    {
        Issues = [];
    }

    public KnowledgeLoadException(IReadOnlyList<ValidationIssue> issues)
        : base("The knowledge files failed validation:" + Environment.NewLine + string.Join(Environment.NewLine, issues.Select(i => " - " + i)))
    {
        Issues = issues;
    }

    public IReadOnlyList<ValidationIssue> Issues { get; }
}
