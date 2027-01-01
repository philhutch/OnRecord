namespace OnRecord.Application.Chat;

/// <summary>Limits and wording for <see cref="AnswerVisitorQuestion"/>. Owners set these in their host settings.</summary>
public sealed class ChatOptions
{
    /// <summary>Longest question accepted, in characters.</summary>
    public int MaxQuestionLength { get; set; } = 1000;

    /// <summary>Most model calls for one question. If the model still wants tools after that, the bot says the answer is not on record.</summary>
    public int MaxToolRounds { get; set; } = 8;

    /// <summary>Most questions in one conversation.</summary>
    public int MaxTurnsPerConversation { get; set; } = 20;

    /// <summary>How many earlier questions and answers are sent back to the model as context.</summary>
    public int HistoryTurns { get; set; } = 6;

    /// <summary>Most follow-up suggestions returned with an answer.</summary>
    public int MaxSuggestions { get; set; } = 3;

    /// <summary>Most sources (resume roles and projects) returned with an answer. 0 turns sources off.</summary>
    public int MaxSources { get; set; } = 4;

    /// <summary>The owner's own style rules, added after the engine's rules (for example, how long answers should be).</summary>
    public string? ExtraInstructions { get; set; }

    /// <summary>Experiment for #167: also ask for quoted evidence and record what it says. It decides nothing.</summary>
    public bool RecordQuotedEvidence { get; set; }

    /// <summary>Trial: have a second call check each draft, and drafts broken on purpose, and record what it says. It decides nothing.</summary>
    public bool RecordSecondLook { get; set; }

    /// <summary>Trial: also give the second look copies of the draft that are wrong on purpose.</summary>
    public bool BreakDrafts { get; set; }

    /// <summary>The reply when a usage limit is reached.</summary>
    public string LimitReachedAnswer { get; set; } = "That's all the questions I can take for now. Please try again later.";

    /// <summary>The reply when the model's answer is cut off by its output limit.</summary>
    public string TooLongAnswer { get; set; } = "That answer ran too long to show here. Please ask about one part of it at a time.";

    /// <summary>
    /// The link source tags this site accepts (for example <c>newsletter</c> and <c>business-card</c>), each
    /// <c>^[a-z0-9-]{1,24}$</c>. A new conversation whose front end sends one of these keeps it in the conversation log;
    /// any other tag is dropped. Empty (the default) keeps none.
    /// </summary>
    public List<string> SourceTags { get; set; } = [];

    /// <summary>The tag a visitor came with, or null when it isn't one of <see cref="SourceTags"/>.</summary>
    internal SourceTag? ApprovedSource(string? text) =>
        SourceTag.TryParse(text, out var tag) && (SourceTags ?? []).Exists(t => SourceTag.TryParse(t, out var own) && own == tag) ? tag : null;

    /// <summary>Throws when a setting is out of range, so a bad configuration stops the host at startup.</summary>
    public void Validate()
    {
        static void AtLeast(int value, int minimum, string name)
        {
            if (value < minimum)
            {
                throw new ArgumentOutOfRangeException(name, value, $"Chat:{name} must be at least {minimum}.");
            }
        }

        AtLeast(MaxQuestionLength, 1, nameof(MaxQuestionLength));
        AtLeast(MaxToolRounds, 1, nameof(MaxToolRounds));
        AtLeast(MaxTurnsPerConversation, 1, nameof(MaxTurnsPerConversation));
        AtLeast(HistoryTurns, 0, nameof(HistoryTurns));
        AtLeast(MaxSuggestions, 0, nameof(MaxSuggestions));
        AtLeast(MaxSources, 0, nameof(MaxSources));
        foreach (var tag in SourceTags ?? [])
        {
            if (!SourceTag.TryParse(tag, out _))
            {
                throw new ArgumentException(
                    $"Chat:SourceTags entry '{tag}' must be 1 to {SourceTag.MaxLength} lowercase letters, digits or hyphens.",
                    nameof(SourceTags));
            }
        }

        if (string.IsNullOrWhiteSpace(LimitReachedAnswer))
        {
            throw new ArgumentException("Chat:LimitReachedAnswer can't be blank.", nameof(LimitReachedAnswer));
        }

        if (string.IsNullOrWhiteSpace(TooLongAnswer))
        {
            throw new ArgumentException("Chat:TooLongAnswer can't be blank.", nameof(TooLongAnswer));
        }
    }
}
