namespace OnRecord.Application.JobMatch;

/// <summary>Limits for <see cref="MatchJobPosting"/>. Owners set these in their host settings (<c>Chat:Match</c>).</summary>
public sealed class JobMatchOptions
{
    /// <summary>Longest posting accepted, in characters.</summary>
    public int MaxPostingLength { get; set; } = 8000;

    /// <summary>Most requirement lines in one posting.</summary>
    public int MaxRequirements { get; set; } = 60;

    /// <summary>Throws when a setting is out of range, so a bad configuration stops the host at startup.</summary>
    public void Validate()
    {
        if (MaxPostingLength < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(MaxPostingLength), MaxPostingLength, "Chat:Match:MaxPostingLength must be at least 1.");
        }

        if (MaxRequirements < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(MaxRequirements), MaxRequirements, "Chat:Match:MaxRequirements must be at least 1.");
        }
    }
}
