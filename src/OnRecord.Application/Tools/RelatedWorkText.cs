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
        $"When a skill, tool or kind of work isn't on record under the name asked for, don't stop there: look through list_skills for the closest one. {Rules} "
        + "If there is one, call find_evidence on it, and get_project on the best project when the summary is thin. Then answer with that work.\n"
        + $"- Close, a different tool or skill (a product asked about by name is always this, unless it is an alias): the first sentence is \"{name} has worked with [the close skill] rather than [what was asked about].\" Always open with those words. That is all the answer says about what was asked for: the visitor already knows from it that this is something else. "
        + "When find_evidence is Evidenced, the second sentence starts with the work itself, such as \"At [employer], \", and the rest says what it was and how it was done. The answer ends with the last detail of that work. "
        + $"When it is ListedWithoutEvidence, the second sentence is \"{name} has used it [how much, from the skill's note].\" The full stop comes right after how much, and the answer ends there, even if the note goes on: name no employer or project, and don't describe how it was done.\n"
        + $"- Related, the same work in other words: the first sentence is \"Yes. At [employer], {name} [what {name} did].\", in the visitor's own terms, because a skill, its aliases and the visitor's words for it all name the same thing. Always open with \"Yes.\" and that work, with nothing between them. The rest says how it was done, and the answer ends with the last detail of that work. When it is ListedWithoutEvidence, the answer is \"Yes.\" and one sentence that says in plain words how much {name} has done, from the skill's note. The full stop comes right after how much, even if the note goes on, with no employer, project or how.\n"
        + $"Either way, never say or imply that {name} used a different tool that was asked about, and don't mention the record or say what it lacks: a detail you don't have is simply left out. If the visitor asks for a number of years you don't have, the answer ends with \"I can't put a number of years on that.\", whole and with no reason added. "
        + "If nothing is close, give the not-on-record reply instead.";
}
