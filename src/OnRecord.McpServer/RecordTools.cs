using System.ComponentModel;
using ModelContextProtocol.Server;
using OnRecord.Application.Queries;
using OnRecord.Domain.Knowledge;

namespace OnRecord.McpServer;

/// <summary>One MCP tool per lookup in <see cref="RecordQueries"/>. Every tool is read-only.</summary>
[McpServerToolType]
public sealed class RecordTools(RecordQueries queries, KnowledgeBase knowledge)
{
    [McpServerTool(Name = "get_profile", Title = "Profile", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("The person's profile: headline, location, summary, the roles they want, work setup, availability, contact email, links, and when the record was last updated.")]
    public Profile GetProfile() => queries.GetProfile();

    [McpServerTool(Name = "list_experience", Title = "Experience", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Every role, newest first, with its period and summary, and the projects done in it (id, title, period, one-line summary).")]
    public IReadOnlyList<ExperienceEntry> ListExperience() => queries.ListExperience();

    [McpServerTool(Name = "get_project", Title = "Project", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("The full story of one project: what it was, how it was done, its dates and the skills it shows. Returns status NotOnRecord when no project matches.")]
    public object GetProject(
        [Description("A project id from another tool's answer, or words from the project's title in any order.")] string idOrTitle)
    {
        var project = queries.GetProject(idOrTitle);
        return project is null
            ? new NotOnRecord(idOrTitle, EvidenceStatus.NotOnRecord, knowledge.Policy.UnknownAnswer)
            : project;
    }

    [McpServerTool(Name = "find_evidence", Title = "Find evidence for a skill", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Looks up one skill by name or alias. Status is Evidenced (with every project that shows it, best first), ListedWithoutEvidence (listed, but no project shows it) or NotOnRecord. Read the skill's note for caveats.")]
    public SkillEvidence FindEvidence(
        [Description("One skill or technology, such as \"EF Core\" or \"OAuth\".")] string skill) =>
        queries.FindEvidence(skill);

    [McpServerTool(Name = "match_requirements", Title = "Match job requirements", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Pairs each job requirement with the evidence on record: a status, the skills it matched (each skill's name and note, and matchedTerm when an alias matched rather than the skill's name; compare the name or matchedTerm with the requirement, since either can be only part of it) and the ids of the best projects that show them. Each project's details are listed once, under projects. moreProjects counts the projects left out; call find_evidence on a skill to see them all. A requirement with no match comes back NotOnRecord; report that plainly rather than guessing.")]
    public RequirementsMatch MatchRequirements(
        [Description("Job requirements, one technology or ability each. Split \"C# and Azure\" into two requirements.")] string[] requirements,
        [Description("The most projects to cite per requirement, best first. Defaults to 3.")] int maxProjects = RecordQueries.DefaultProjectsPerRequirement) =>
        queries.MatchRequirements(requirements, Math.Max(1, maxProjects));

    [McpServerTool(Name = "check_question", Title = "Check a question first", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Call this before answering a question about the person. Returns candidates: approved answers first, then declined topics whose keywords appear in the question. Keywords can match a word used in another sense (\"health\" in \"health checks\"), so check each candidate's faqQuestion or declinedTopic against what was asked. Use the first candidate that really fits: give its reply word for word. An approved answer stands even if it touches a declined topic. If none fits, or there are none, answer from the other tools, but still decline a listed topic the question is clearly about.")]
    public QuestionCheck CheckQuestion(
        [Description("The question as asked.")] string question) =>
        queries.CheckQuestion(question);

    /// <summary>The answer when a lookup finds nothing.</summary>
    public sealed record NotOnRecord(string Query, EvidenceStatus Status, string Message);
}
