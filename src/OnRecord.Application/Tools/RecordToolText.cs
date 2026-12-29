namespace OnRecord.Application.Tools;

/// <summary>
/// Names and descriptions of the lookup tools, shared by every host (the MCP server and the chat API), so a model
/// sees the same wording wherever it calls them.
/// </summary>
public static class RecordToolText
{
    public const string GetProfile = "get_profile";
    public const string GetOverview = "get_overview";
    public const string ListExperience = "list_experience";
    public const string GetProject = "get_project";
    public const string ListSkills = "list_skills";
    public const string ListEducation = "list_education";
    public const string FindEvidence = "find_evidence";
    public const string MatchRequirements = "match_requirements";
    public const string CheckQuestion = "check_question";

    public const string GetProfileDescription =
        "The person's profile: headline, location, summary, the roles they want, work setup, availability, contact email, links, and when the record was last updated.";

    public const string GetOverviewDescription =
        "A quick overview of the person: headline, location, work setup, availability, summary, the projects they chose to highlight (id, title, employer, period, one-line summary), core skills and a one-line history of their roles, newest first. Use it for broad questions such as \"tell me about them\", then go deeper with get_project.";

    public const string ListExperienceDescription =
        "Every role, newest first, with its period and summary, and the projects done in it (id, title, period, one-line summary).";

    public const string GetProjectDescription =
        "The full story of one project: what it was, how it was done, its dates (the months the person worked on it) and the skills it shows, plus the role it sits under with the role's own period (the person may have stayed on at that employer in a later role; list_experience shows all roles). Returns status NotOnRecord when no project matches.";

    public const string GetProjectIdOrTitle =
        "A project id from another tool's answer, or words from the project's title in any order.";

    public const string ListSkillsDescription =
        "Every skill on record, grouped by category: each skill's name, its aliases, projectCount (how many projects show it; 0 means listed without evidence) and its note. Check it for the names the record uses before calling find_evidence on a skill that might be worded differently, and before saying a skill isn't on record.";

    public const string ListEducationDescription =
        "Education on record, most recent first: institution, credential and year when given.";

    public const string FindEvidenceDescription =
        "Looks up one skill by its name or an alias (list_skills shows them). Status is Evidenced (with every project that shows it, best first), ListedWithoutEvidence (listed, but no project shows it) or NotOnRecord (then check list_skills for the same skill in other words, or the closest one). Read the skill's note for caveats.";

    public const string FindEvidenceSkill = "One skill or technology, such as \"EF Core\" or \"OAuth\".";

    public const string MatchRequirementsDescription =
        "Pairs each job requirement with the evidence on record: a status, the skills it matched (each skill's name, status and note, and matchedTerm when an alias matched rather than the skill's name; compare the name or matchedTerm with the requirement, since either can be only part of it) and the ids of the best projects that show them. A requirement is Evidenced when any skill in it is, so go by each skill's own status. Each project's details are listed once, under projects. moreProjects counts the projects left out; call find_evidence on a skill to see them all. A requirement with no match comes back NotOnRecord: check list_skills for a close skill and name it as what it is, or report plainly that there is none. Never guess.";

    public const string MatchRequirementsRequirements =
        "Job requirements, one technology or ability each. Split \"C# and Azure\" into two requirements.";

    public const string MatchRequirementsMaxProjects = "The most projects to cite per requirement, best first. Defaults to 3.";

    public const string CheckQuestionDescription =
        "Call this before answering a question about the person. If a candidate has triggered set to true, the question names one of its trigger words: give its reply word for word and nothing else, without checking whether it fits. Otherwise it returns candidates: approved answers first, then declined topics whose keywords appear in the question. Keywords can match a word used in another sense (\"health\" in \"health checks\"), so check each candidate's faqQuestion or declinedTopic against what was asked. Use the first candidate that really fits: give its reply word for word. An approved answer stands even if it touches a declined topic. If none fits, or there are none, answer from the other tools, but still decline a listed topic the question is clearly about.";

    public const string CheckQuestionQuestion = "The question as asked.";
}
