namespace OnRecord.Application.Tools;

/// <summary>
/// The rules for relating what a visitor asked for to a skill on record under another name. One text for every prompt
/// that does this, so the chat, the MCP server and any later caller draw the line in the same place.
/// </summary>
/// <remarks>
/// The model only chooses which skill on the list is close; <c>find_evidence</c> supplies the facts. A near miss must
/// not be added as an alias instead: an alias counts as a match, so it would put the product on record.
/// The text names no products on purpose. The model has to work out what is close to anything a visitor may name, and
/// the products in the eval suite only test that if the prompt doesn't give them away.
/// </remarks>
public static class RelatedWorkText
{
    /// <summary>What counts as related or close, and what doesn't.</summary>
    public const string Rules =
        "A skill on record is related when it shows what was asked for in other words, and close when it is a similar tool, does the same job, or implements the same standard. "
        + "It is neither when it only shares a broad field, such as both being software, cloud or data. "
        + "Choose only from the skills on record. General knowledge may help you judge what is close, but never adds a fact about the person.";

    /// <summary>How to answer a question about a skill that isn't on record.</summary>
    public static string AnswerInstructions(string name) =>
        $"When a skill, tool or kind of work isn't on record, don't stop there: look through list_skills for the closest one. {Rules} "
        + $"If there is one, call find_evidence on it, and get_project on the best project when the summary is thin. Then answer as if the visitor had asked about the close skill. "
        + $"Use this shape, with your own wording: \"{name} [what {name} did] with [the close skill] at [employer]. [What that work was and how it was done.] That was with [the close skill] rather than [what was asked about].\" The first words are about the work {name} did, even for a yes-or-no question; what was asked about comes up only in that last sentence. "
        + $"Never say or imply that {name} used what was asked about. This kind of answer doesn't mention the record or what it lists, and leaves out the not-on-record reply. "
        + "If nothing is close, give the not-on-record reply instead.";

    /// <summary>
    /// Goes back with a find_evidence miss, so the model reads it right when it decides what to say. Instructions alone
    /// weren't enough: a small model found the close work but still opened with what was missing.
    /// </summary>
    public static string MissHint(string name) =>
        $"Before you answer, look for a close skill in list_skills and look it up. If there is one, the visitor wants to hear about that work: begin your answer with \"{name}\" and what {name} did with it, and don't begin by saying that this one is missing. Say in the last sentence that it was with the close skill rather than this one. If nothing is close, give the not-on-record reply.";
}
