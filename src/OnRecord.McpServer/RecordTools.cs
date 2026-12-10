using System.ComponentModel;
using ModelContextProtocol.Server;
using OnRecord.Application.Queries;
using OnRecord.Application.Tools;
using OnRecord.Domain.Knowledge;

namespace OnRecord.McpServer;

/// <summary>One MCP tool per lookup in <see cref="RecordQueries"/>. Every tool is read-only.</summary>
[McpServerToolType]
public sealed class RecordTools(RecordQueries queries, KnowledgeBase knowledge)
{
    [McpServerTool(Name = RecordToolText.GetProfile, Title = "Profile", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(RecordToolText.GetProfileDescription)]
    public Profile GetProfile() => queries.GetProfile();

    [McpServerTool(Name = RecordToolText.GetOverview, Title = "Overview", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(RecordToolText.GetOverviewDescription)]
    public Overview GetOverview() => queries.GetOverview();

    [McpServerTool(Name = RecordToolText.ListExperience, Title = "Experience", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(RecordToolText.ListExperienceDescription)]
    public IReadOnlyList<ExperienceEntry> ListExperience() => queries.ListExperience();

    [McpServerTool(Name = RecordToolText.GetProject, Title = "Project", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(RecordToolText.GetProjectDescription)]
    public object GetProject(
        [Description(RecordToolText.GetProjectIdOrTitle)] string idOrTitle)
    {
        var project = queries.GetProject(idOrTitle);
        return project is null
            ? new RecordToolbox.NotOnRecord(idOrTitle.Trim(), EvidenceStatus.NotOnRecord, knowledge.Policy.UnknownAnswer)
            : project;
    }

    [McpServerTool(Name = RecordToolText.ListSkills, Title = "Skills", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(RecordToolText.ListSkillsDescription)]
    public IReadOnlyList<SkillCategory> ListSkills() => queries.ListSkills();

    [McpServerTool(Name = RecordToolText.ListEducation, Title = "Education", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(RecordToolText.ListEducationDescription)]
    public IReadOnlyList<Education> ListEducation() => queries.ListEducation();

    [McpServerTool(Name = RecordToolText.FindEvidence, Title = "Find evidence for a skill", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(RecordToolText.FindEvidenceDescription)]
    public SkillEvidence FindEvidence(
        [Description(RecordToolText.FindEvidenceSkill)] string skill) =>
        queries.FindEvidence(skill);

    [McpServerTool(Name = RecordToolText.MatchRequirements, Title = "Match job requirements", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(RecordToolText.MatchRequirementsDescription)]
    public RequirementsMatch MatchRequirements(
        [Description(RecordToolText.MatchRequirementsRequirements)] string[] requirements,
        [Description(RecordToolText.MatchRequirementsMaxProjects)] int maxProjects = RecordQueries.DefaultProjectsPerRequirement) =>
        queries.MatchRequirements(requirements, Math.Max(1, maxProjects));

    [McpServerTool(Name = RecordToolText.CheckQuestion, Title = "Check a question first", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(RecordToolText.CheckQuestionDescription)]
    public QuestionCheck CheckQuestion(
        [Description(RecordToolText.CheckQuestionQuestion)] string question) =>
        queries.CheckQuestion(question);
}
