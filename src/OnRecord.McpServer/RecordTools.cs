using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Nodes;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using OnRecord.Application.Queries;
using OnRecord.Application.Telemetry;
using OnRecord.Application.Tools;
using OnRecord.Domain.Knowledge;

namespace OnRecord.McpServer;

/// <summary>One MCP tool per lookup in <see cref="RecordQueries"/>. Every tool is read-only.</summary>
[McpServerToolType]
public sealed class RecordTools(
    RecordQueries queries,
    KnowledgeBase knowledge,
    OnRecordMetrics? metrics = null,
    McpOptions? options = null)
{
    private const string TelemetryHost = "mcp";
    private static readonly McpOptions DefaultOptions = new();

    [McpServerTool(Name = RecordToolText.GetProfile, Title = "Profile", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(RecordToolText.GetProfileDescription)]
    public Profile GetProfile() =>
        Trace(RecordToolText.GetProfile, queries.GetProfile);

    [McpServerTool(Name = RecordToolText.GetOverview, Title = "Overview", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(RecordToolText.GetOverviewDescription)]
    public Overview GetOverview() =>
        Trace(RecordToolText.GetOverview, queries.GetOverview);

    [McpServerTool(Name = RecordToolText.ListExperience, Title = "Experience", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(RecordToolText.ListExperienceDescription)]
    public IReadOnlyList<ExperienceEntry> ListExperience() =>
        Trace(RecordToolText.ListExperience, queries.ListExperience);

    [McpServerTool(Name = RecordToolText.GetProject, Title = "Project", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(RecordToolText.GetProjectDescription)]
    public object GetProject(
        [Description(RecordToolText.GetProjectIdOrTitle)] string idOrTitle) =>
        Trace<object>(RecordToolText.GetProject, () =>
        {
            var project = queries.GetProjectDetail(idOrTitle);
            return project is null
                ? new RecordToolbox.NotOnRecord((idOrTitle ?? "").Trim(), EvidenceStatus.NotOnRecord, knowledge.Policy.UnknownAnswer)
                : project;
        });

    [McpServerTool(Name = RecordToolText.ListSkills, Title = "Skills", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(RecordToolText.ListSkillsDescription)]
    public IReadOnlyList<SkillCategory> ListSkills() =>
        Trace(RecordToolText.ListSkills, queries.ListSkills);

    [McpServerTool(Name = RecordToolText.ListEducation, Title = "Education", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(RecordToolText.ListEducationDescription)]
    public IReadOnlyList<Education> ListEducation() =>
        Trace(RecordToolText.ListEducation, queries.ListEducation);

    [McpServerTool(Name = RecordToolText.FindEvidence, Title = "Find evidence for a skill", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(RecordToolText.FindEvidenceDescription)]
    public SkillEvidence FindEvidence(
        [Description(RecordToolText.FindEvidenceSkill)] string skill) =>
        Trace(RecordToolText.FindEvidence, () => queries.FindEvidence(skill));

    [McpServerTool(Name = RecordToolText.MatchRequirements, Title = "Match job requirements", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(RecordToolText.MatchRequirementsDescription)]
    public RequirementsMatch MatchRequirements(
        [Description(RecordToolText.MatchRequirementsRequirements)] string[] requirements,
        [Description(RecordToolText.MatchRequirementsMaxProjects)] int maxProjects = RecordQueries.DefaultProjectsPerRequirement) =>
        Trace(RecordToolText.MatchRequirements, () =>
        {
            if (requirements is null)
            {
                throw new McpException("'requirements' must be a list of strings.");
            }

            var maxRequirements = (options ?? DefaultOptions).MaxRequirements;
            if (requirements.Length > maxRequirements)
            {
                throw new McpException($"Send at most {maxRequirements} requirements per call.");
            }

            return queries.MatchRequirements(requirements, Math.Max(1, maxProjects));
        });

    [McpServerTool(Name = RecordToolText.CheckQuestion, Title = "Check a question first", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(RecordToolText.CheckQuestionDescription)]
    public QuestionCheck CheckQuestion(
        [Description(RecordToolText.CheckQuestionQuestion)] string question) =>
        Trace(RecordToolText.CheckQuestion, () => queries.CheckQuestion(question));

    /// <summary>Adds the configured <see cref="McpOptions.MaxRequirements"/> cap to the advertised <c>match_requirements</c> schema.</summary>
    internal static void ApplySchemaLimits(McpServerOptions serverOptions, McpOptions mcpOptions)
    {
        if (serverOptions.ToolCollection is null
            || !serverOptions.ToolCollection.TryGetPrimitive(RecordToolText.MatchRequirements, out var tool)
            || JsonNode.Parse(tool.ProtocolTool.InputSchema.GetRawText()) is not JsonObject schema
            || schema["properties"] is not JsonObject properties)
        {
            return;
        }

        if (properties["requirements"] is JsonObject requirements)
        {
            requirements["maxItems"] = mcpOptions.MaxRequirements;
        }

        if (properties["maxProjects"] is JsonObject maxProjects)
        {
            maxProjects["minimum"] = 1;
        }

        tool.ProtocolTool.InputSchema = JsonSerializer.SerializeToElement(schema);
    }

    private T Trace<T>(string toolName, Func<T> execute) =>
        OnRecordTelemetry.TraceTool(TelemetryHost, toolName, execute, metrics);
}
