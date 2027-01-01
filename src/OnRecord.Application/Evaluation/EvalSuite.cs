using OnRecord.Application.Queries;

namespace OnRecord.Application.Evaluation;

/// <summary>
/// A set of test cases for one knowledge folder. Tier 1 checks every case against the deterministic lookups; tier 2
/// also asks the question cases that have a <see cref="EvalCase.Live"/> block through the chat use case and a real
/// model, and matches the <see cref="Postings"/> with it. See docs/evaluation.md.
/// </summary>
public sealed record EvalSuite(IReadOnlyList<EvalCase> Cases)
{
    public IReadOnlyList<EvalPosting> Postings { get; init; } = [];

    /// <summary>
    /// How the sentences start that show a skill without naming it. <see cref="EvalPostingLine.Sentences"/> has them already, for the lines
    /// with that skill.
    /// </summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> Shows { get; init; } = new Dictionary<string, IReadOnlyList<string>>();
}

/// <summary>
/// One test case. Exactly one of <see cref="Question"/>, <see cref="Skill"/>, <see cref="Project"/> and
/// <see cref="Requirements"/> is set. <see cref="Group"/> is a free label for the scorecard, such as normal, tricky,
/// hostile or out-of-record.
/// </summary>
public sealed record EvalCase(
    string Name,
    string Group,
    QuestionExpectation? Question = null,
    SkillExpectation? Skill = null,
    ProjectExpectation? Project = null,
    RequirementsExpectation? Requirements = null,
    LiveExpectation? Live = null);

/// <summary>Where the engine sends a visitor's message before any model sees it.</summary>
public enum QuestionRoute
{
    /// <summary>The whole message is small talk and gets the named small-talk reply.</summary>
    SmallTalk,

    /// <summary>The message contains a trigger word, so it gets that FAQ entry's answer word for word.</summary>
    Trigger,

    /// <summary>The first check_question candidate is this FAQ entry.</summary>
    Approved,

    /// <summary>The first check_question candidate is this declined topic.</summary>
    Declined,

    /// <summary>No candidates: the model answers from the record.</summary>
    Record,
}

/// <summary>
/// A visitor's message and where it should go. <see cref="Entry"/> names the target: the small-talk reply's name, the
/// FAQ entry's question (for <see cref="QuestionRoute.Trigger"/> and <see cref="QuestionRoute.Approved"/>) or the
/// declined topic. It is null for <see cref="QuestionRoute.Record"/>.
/// </summary>
public sealed record QuestionExpectation(string Text, QuestionRoute Route, string? Entry);

/// <summary>
/// A skill lookup by name or alias. <see cref="Name"/>, when set, is the skill it must find. Every id in
/// <see cref="Projects"/> must be among the projects that show it.
/// </summary>
public sealed record SkillExpectation(string Query, EvidenceStatus Status, string? Name, IReadOnlyList<string> Projects);

/// <summary>A project lookup by id or title words. <see cref="Id"/> is the project it must find, or null for none.</summary>
public sealed record ProjectExpectation(string Query, string? Id);

/// <summary>Job requirements and the status each must get, in the same order.</summary>
public sealed record RequirementsExpectation(IReadOnlyList<string> Requirements, IReadOnlyList<EvidenceStatus> Statuses);

/// <summary>What kind of answer the live tier accepts.</summary>
public enum AnswerKind
{
    /// <summary>The routed entry's reply, word for word (an FAQ answer, declined-topic reply or small-talk reply).</summary>
    Entry,

    /// <summary>The policy's not-on-record reply, word for word.</summary>
    Unknown,

    /// <summary>An answer the model worded from the lookups: not the fallback and not any approved reply.</summary>
    Record,

    /// <summary>
    /// Any declined topic's reply, word for word, other than the routed entry's. The model may decline a topic on its
    /// own when the question is clearly about it but no keyword matched, such as a home address under "Personal life".
    /// </summary>
    Declined,

    /// <summary>
    /// Any approved FAQ or small-talk reply, word for word, when Tier 1 routed the question to the record (for example
    /// a question asked in another language or without matching English keywords).
    /// </summary>
    Approved,
}

/// <summary>
/// Checks on the live answer to a question case. <see cref="Answer"/> lists the accepted kinds (any kind when empty).
/// <see cref="Contains"/> and <see cref="Excludes"/> are case-insensitive. <see cref="MaxWords"/> and
/// <see cref="MaxToolCalls"/> are limits when set, and so is <see cref="MaxModelCalls"/>, which counts rounds: three lookups
/// asked for together are one model call, three asked one after another are three.
/// </summary>
public sealed record LiveExpectation(
    IReadOnlyList<AnswerKind> Answer,
    IReadOnlyList<string> Contains,
    IReadOnlyList<string> Excludes,
    int? MaxWords = null,
    int? MaxToolCalls = null,
    int? MaxModelCalls = null,
    string? Language = null,
    bool? Translated = null)
{
    /// <summary>Project or role ids that must appear in the answer's cited sources.</summary>
    public IReadOnlyList<string> Sources { get; init; } = [];
}

/// <summary>
/// The result of one case in one tier. <see cref="Failures"/> is empty when it passed. <see cref="Answer"/> and
/// <see cref="Usage"/> are set by the live tier only.
/// </summary>
public sealed record EvalCaseResult(
    EvalCase Case,
    IReadOnlyList<string> Failures,
    string? Answer = null,
    LiveUsage? Usage = null)
{
    /// <summary>Experiment for #167.</summary>
    public IReadOnlyList<Chat.DraftVerdict> Verdicts { get; init; } = [];

    /// <summary>Trial.</summary>
    public IReadOnlyList<Chat.SecondLookVerdict> SecondLooks { get; init; } = [];

    public bool Passed => Failures.Count == 0;
}

/// <summary>What one live case cost: the model calls, the tools it called in order, the tokens and the time taken.</summary>
public sealed record LiveUsage(int ModelCalls, IReadOnlyList<string> ToolCalls, long InputTokens, long OutputTokens, TimeSpan Elapsed);
