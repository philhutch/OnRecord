using OnRecord.Application.JobMatch.Related;

namespace OnRecord.Application.Evaluation;

/// <summary>
/// Requirement lines of a made-up job posting, matched together as they would be on a site. The same prompt can give other picks on a
/// repeat run, so limits over all lines decide (<see cref="EvalLimit"/>), and not one line.
/// </summary>
/// <param name="HeldBack">Kept out of the runs for tuning the prompt, and held to the limits on its own as well.</param>
public sealed record EvalPosting(string Name, bool HeldBack, IReadOnlyList<EvalPostingLine> Lines);

/// <summary>What the record has for a line of a posting, where the line's own words don't say it.</summary>
public enum EvalLineKind
{
    /// <summary>A skill covers what the line asks for, in other words.</summary>
    OtherWords,

    /// <summary>No skill covers it, but a role's or project's description tells of it.</summary>
    Description,

    /// <summary>The line asks for a product, language or method that isn't on record, and a similar one is.</summary>
    Similar,

    /// <summary>Nothing sensible is on record.</summary>
    Nothing,

    /// <summary>The line asks for a number of years, which one job of several would make look too few.</summary>
    Years,
}

/// <summary>
/// One line, and everything on record that fits it. What a run shows and isn't listed counts as not fitting, until someone who doesn't know
/// where the pick came from has read it and put it here.
/// </summary>
/// <param name="Skills">
/// The skills that are right. For <see cref="EvalLineKind.Similar"/> they are right as closest only. For <see cref="EvalLineKind.Years"/> they
/// are for the part of a job that the line asks for as well, if it does, such as leading a team.
/// </param>
public sealed record EvalPostingLine(string Text, EvalLineKind Kind, IReadOnlyList<string> Skills)
{
    /// <summary>For <see cref="EvalLineKind.Similar"/>: skills that may be called related too, because they are the work itself and not another product.</summary>
    public IReadOnlyList<string> AlsoRelated { get; init; } = [];

    /// <summary>Other skills that fit the line, but aren't the answer.</summary>
    public IReadOnlyList<string> AlsoFine { get; init; } = [];

    /// <summary>How the sentences start that fit the line. One that names a skill in <see cref="Skills"/> fits without being here.</summary>
    public IReadOnlyList<string> Sentences { get; init; } = [];

    /// <summary>For <see cref="EvalLineKind.Years"/>: the ids of the roles that fit.</summary>
    public IReadOnlyList<string> Roles { get; init; } = [];

    /// <summary>The names in the line that must not be on record, in the code or in the prompt. Without that, a pass would prove nothing.</summary>
    public IReadOnlyList<string> Products { get; init; } = [];
}

/// <summary>One run of a posting. <see cref="Errors"/> has what went wrong with the calls, if anything did.</summary>
public sealed record EvalPostingResult(
    EvalPosting Posting, int Run, bool Backwards, IReadOnlyList<EvalLineResult> Lines, IReadOnlyList<string> Errors, LiveUsage Usage)
{
    /// <summary>Whether the chat model got to every line before the time was up.</summary>
    public bool Complete => Lines.All(l => l.Rows is not null);
}

/// <summary>What one run shows for a line.</summary>
/// <param name="Rows">Null when the chat model didn't get to the line.</param>
/// <param name="Failure">Why the line failed, or null when it passed.</param>
/// <param name="CalledRelated">Something is shown as related that is only similar, or that has nothing to do with the line.</param>
/// <param name="Shown">How many skills, sentences and roles are shown.</param>
/// <param name="Unlisted">Those of them that the case doesn't list as fitting.</param>
public sealed record EvalLineResult(
    EvalPostingLine Line, IReadOnlyList<RelatedRow>? Rows, string? Failure, bool CalledRelated, int Shown, IReadOnlyList<string> Unlisted)
{
    /// <summary>Whether the line's words matched at least one skill on record that should stay found.</summary>
    public bool HasExpectedMatch { get; init; }

    /// <summary>Whether the chat model wrongly moved a matched skill that should stay found to closest.</summary>
    public bool MovedExpectedMatch { get; init; }
}

/// <summary>
/// One of the limits that decide whether the related work is good enough to turn on. <see cref="Needed"/> is the least that
/// <see cref="Count"/> may be when <see cref="AtLeast"/> is set, and otherwise the most.
/// </summary>
public sealed record EvalLimit(string Name, int Count, int Of, bool AtLeast, int Needed)
{
    public bool Kept => AtLeast ? Count >= Needed : Count <= Needed;
}
