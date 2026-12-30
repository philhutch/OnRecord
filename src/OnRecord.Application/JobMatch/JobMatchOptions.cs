namespace OnRecord.Application.JobMatch;

/// <summary>Limits for <see cref="MatchJobPosting"/>. Owners set these in their host settings (<c>Chat:Match</c>).</summary>
public sealed class JobMatchOptions
{
    /// <summary>Longest posting accepted, in characters.</summary>
    public int MaxPostingLength { get; set; } = 8000;

    /// <summary>Most requirement lines in one posting.</summary>
    public int MaxRequirements { get; set; } = 60;

    /// <summary>The chat model's part.</summary>
    public RelatedWorkOptions RelatedWork { get; set; } = new();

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

        RelatedWork.Validate();
    }
}

/// <summary>Settings for the related work that the chat model finds (<c>Chat:Match:RelatedWork</c>).</summary>
public sealed class RelatedWorkOptions
{
    public const int LongestTimeLimitSeconds = 600;

    /// <summary>Off until a site's own evaluation cases pass and someone has read the picks.</summary>
    public bool Enabled { get; set; }

    /// <summary>
    /// How long a posting may take, from when the server gets it. When the time is up, the visitor gets what is there, and the lines that the
    /// chat model didn't get to say so.
    /// </summary>
    public int TimeLimitSeconds { get; set; } = 20;

    /// <summary>
    /// Most tokens in the answer to one call, the model's thinking included. An answer that is cut off counts for nothing, so this has more
    /// room than ten lines have needed.
    /// </summary>
    public int MaxOutputTokens { get; set; } = 8000;

    internal void Validate()
    {
        if (TimeLimitSeconds is < 1 or > LongestTimeLimitSeconds)
        {
            throw new ArgumentOutOfRangeException(nameof(TimeLimitSeconds), TimeLimitSeconds, $"Chat:Match:RelatedWork:TimeLimitSeconds must be from 1 to {LongestTimeLimitSeconds}.");
        }

        if (MaxOutputTokens < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(MaxOutputTokens), MaxOutputTokens, "Chat:Match:RelatedWork:MaxOutputTokens must be at least 1.");
        }
    }
}
