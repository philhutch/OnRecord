using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using OnRecord.Application.Chat;
using OnRecord.Application.Queries;
using OnRecord.Application.Search;
using OnRecord.Application.Telemetry;
using OnRecord.Domain.Knowledge;

namespace OnRecord.Application.Tools;

/// <summary>
/// The lookups in <see cref="RecordQueries"/> as tools a chat model can call. Every tool is read-only and
/// deterministic: the model chooses which to call, but the answers come only from the record.
/// </summary>
public sealed class RecordToolbox
{
    /// <summary>The most requirements one match_requirements call may take.</summary>
    public const int MaxRequirements = 20;

    /// <summary>The longest query one search_record call may take, in characters.</summary>
    public const int MaxSearchQueryLength = 300;

    private readonly RecordQueries _queries;
    private readonly KnowledgeBase _knowledge;
    private readonly OnRecordMetrics? _metrics;
    private readonly RecordSearch? _search;

    public RecordToolbox(RecordQueries queries, KnowledgeBase knowledge, OnRecordMetrics? metrics = null, RecordSearch? search = null)
    {
        _queries = queries ?? throw new ArgumentNullException(nameof(queries));
        _knowledge = knowledge ?? throw new ArgumentNullException(nameof(knowledge));
        _metrics = metrics;
        _search = search;
        var recordLanguage = LanguageTags.TryNormalize(knowledge.Profile.Language, out var lang) ? lang : LanguageTags.Default;
        var recordLanguageName = LanguageTags.DisplayName(recordLanguage);
        Tools = BuildTools(recordLanguageName, search is not null);
    }

    /// <summary>Whether the optional hint-only <c>search_record</c> tool is available.</summary>
    public bool HasSearch => _search is not null;

    public IReadOnlyList<ChatTool> Tools { get; }

    private static ChatTool[] BuildTools(string recordLanguageName, bool hasSearch)
    {
        var tools = new List<ChatTool>
        {
            Tool(RecordToolText.CheckQuestion, RecordToolText.CheckQuestionDescription,
                ("question", StringSchema($"The visitor's question in {recordLanguageName} (translate it into {recordLanguageName} if the visitor wrote in another language)."), true),
                ("visitorLanguage", StringSchema(CheckQuestionVisitorLanguage), true)),
            Tool(RecordToolText.GetProfile, RecordToolText.GetProfileDescription),
            Tool(RecordToolText.GetOverview, RecordToolText.GetOverviewDescription),
            Tool(RecordToolText.ListExperience, RecordToolText.ListExperienceDescription),
            Tool(RecordToolText.GetProject, RecordToolText.GetProjectDescription,
                ("idOrTitle", StringSchema(RecordToolText.GetProjectIdOrTitle), true)),
            Tool(RecordToolText.ListSkills, RecordToolText.ListSkillsDescription),
            Tool(RecordToolText.ListEducation, RecordToolText.ListEducationDescription),
            Tool(RecordToolText.FindEvidence, RecordToolText.FindEvidenceDescription,
                ("skill", StringSchema(RecordToolText.FindEvidenceSkill), true)),
            Tool(RecordToolText.MatchRequirements, RecordToolText.MatchRequirementsDescription,
                ("requirements", new JsonObject
                {
                    ["type"] = "array",
                    ["items"] = new JsonObject { ["type"] = "string" },
                    ["maxItems"] = MaxRequirements,
                    ["description"] = RecordToolText.MatchRequirementsRequirements,
                }, true),
                ("maxProjects", new JsonObject
                {
                    ["type"] = "integer",
                    ["minimum"] = 1,
                    ["description"] = RecordToolText.MatchRequirementsMaxProjects,
                }, false)),
        };

        if (hasSearch)
        {
            tools.Add(Tool(RecordToolText.SearchRecord, RecordToolText.SearchRecordDescription,
                ("query", new JsonObject
                {
                    ["type"] = "string",
                    ["maxLength"] = MaxSearchQueryLength,
                    ["description"] = $"A short query in {recordLanguageName} describing the work or topic to look for (translate into {recordLanguageName} if the visitor wrote in another language).",
                }, true)));
        }

        return [.. tools];
    }

    private const string CheckQuestionVisitorLanguage =
        "BCP-47 language tag the visitor wrote their message in (such as \"en\", \"fr\", \"fr-CA\", \"es\", \"ja\", \"zh-Hans\"). Always use the language of the visitor's original message, never the language of your translated 'question' argument.";

    /// <summary>The same check as the check_question tool, for the engine's own use.</summary>
    public QuestionCheck CheckQuestion(string question) => _queries.CheckQuestion(question);

    /// <summary>The skills on record that a chat question names (ignoring case). Not a tool: the engine uses it for the search note.</summary>
    internal IReadOnlyList<string> SkillsNamedIn(string text) => _queries.SkillsNamedIn(text, ignoreCase: true);

    /// <summary>The approved small-talk reply for a message, or null. Not a tool: the engine answers small talk itself.</summary>
    public SmallTalkReply? MatchSmallTalk(string message) => _queries.MatchSmallTalk(message);

    public (FaqEntry Entry, string Trigger)? MatchTrigger(string message) => _queries.MatchTrigger(message);

    /// <summary>Runs one tool call. Bad input comes back as an error result for the model, never as an exception.</summary>
    public ToolResultContent Run(ToolCallContent call) => Execute(call).Result;

    /// <summary>Runs one tool call and also returns the lookup's own result object (null on an error), for the engine's own use.</summary>
    internal (ToolResultContent Result, object? Value) Execute(ToolCallContent call, HintNote? note = null)
    {
        ArgumentNullException.ThrowIfNull(call);
        var started = Stopwatch.GetTimestamp();
        using var activity = OnRecordTelemetry.StartToolCall("chat", call.Name);
        try
        {
            object result = call.Name switch
            {
                RecordToolText.GetProfile => _queries.GetProfile(),
                RecordToolText.GetOverview => _queries.GetOverview(),
                RecordToolText.ListExperience => _queries.ListExperience(),
                RecordToolText.ListSkills => _queries.ListSkills(),
                RecordToolText.ListEducation => _queries.ListEducation(),
                RecordToolText.GetProject => GetProject(RequiredString(call.Arguments, "idOrTitle")),
                RecordToolText.FindEvidence => _queries.FindEvidence(RequiredString(call.Arguments, "skill")),
                RecordToolText.MatchRequirements => MatchRequirements(call.Arguments),
                RecordToolText.CheckQuestion => CheckQuestionTool(call.Arguments),
                RecordToolText.SearchRecord when _search is not null => SearchRecordTool(call.Arguments, note),
                _ => throw new ToolInputException($"There is no tool named '{call.Name}'."),
            };
            OnRecordTelemetry.RecordToolInvocation(activity, _metrics, "chat", call.Name, Stopwatch.GetElapsedTime(started), isError: false);
            return (new ToolResultContent(call.Id, JsonSerializer.Serialize(result, RecordJson.Options)), result);
        }
        catch (ToolInputException ex)
        {
            OnRecordTelemetry.RecordToolInvocation(activity, _metrics, "chat", call.Name, Stopwatch.GetElapsedTime(started), isError: true);
            return (new ToolResultContent(call.Id, JsonSerializer.Serialize(new { error = ex.Message }, RecordJson.Options), IsError: true), null);
        }
        catch (Exception ex)
        {
            activity?.SetTag("error.type", ex.GetType().FullName);
            OnRecordTelemetry.RecordToolInvocation(activity, _metrics, "chat", call.Name, Stopwatch.GetElapsedTime(started), isError: true);
            throw;
        }
    }

    /// <summary>
    /// Whether a lookup's result object holds anything from the record. A lookup can succeed and still say only that
    /// there is nothing on record, which backs no claim.
    /// </summary>
    internal static bool FoundSomething(object? value) => value switch
    {
        null or NotOnRecord or ChatSearchResult => false,
        SkillEvidence evidence => evidence.Status != EvidenceStatus.NotOnRecord,
        RequirementsMatch match => match.Requirements.Any(r => r.Status != EvidenceStatus.NotOnRecord),
        System.Collections.ICollection list => list.Count > 0,
        _ => true,
    };

    private ChatSearchResult SearchRecordTool(JsonElement arguments, HintNote? note)
    {
        var query = RequiredString(arguments, "query");
        if (string.IsNullOrWhiteSpace(query))
        {
            throw new ToolInputException("'query' is required and must be a non-empty string.");
        }

        if (query.Length > MaxSearchQueryLength)
        {
            throw new ToolInputException($"Keep search queries to at most {MaxSearchQueryLength} characters.");
        }

        if (!_search!.TryFind(query, out var hints))
        {
            return new ChatSearchResult([], RecordToolText.SearchUnavailableNote);
        }

        if (hints.Count == 0)
        {
            return new ChatSearchResult([], RecordToolText.SearchNoMatchNote);
        }

        var refs = note ?? HintNote.Empty(_knowledge);
        var mapped = new List<ChatSearchHint>(hints.Count);
        var addedExperience = false;
        foreach (var hint in hints)
        {
            if (hint.Kind == SearchHintKind.Project)
            {
                mapped.Add(new ChatSearchHint(RecordToolText.GetProject, refs.RegisterProject(hint.Id)));
            }
            else if (!addedExperience)
            {
                addedExperience = true;
                mapped.Add(new ChatSearchHint(RecordToolText.ListExperience));
            }
        }

        return new ChatSearchResult(mapped, RecordToolText.ChatSearchHintsNote);
    }

    private object CheckQuestionTool(JsonElement arguments)
    {
        var question = RequiredString(arguments, "question");
        var visitorLanguage = RequiredString(arguments, "visitorLanguage");
        if (string.IsNullOrWhiteSpace(visitorLanguage))
        {
            throw new ToolInputException("'visitorLanguage' is required and must be a BCP-47 language tag such as \"en\", \"fr\", or \"ja\".");
        }

        // Small talk in the record's language never gets here, because the engine answers it. In another language, the
        // model translates it first, so the lookup on the translation is what finds the reply. A trigger word still wins.
        var check = _queries.CheckQuestion(question);
        return !check.Candidates.Any(c => c.Triggered) && _queries.MatchSmallTalk(question) is { } smallTalk
            ? new SmallTalkCheck(check.Question, smallTalk.Reply, RecordToolText.SmallTalkNote)
            : check;
    }

    private object GetProject(string idOrTitle) =>
        (object?)_queries.GetProjectDetail(idOrTitle)
        ?? new NotOnRecord(idOrTitle.Trim(), EvidenceStatus.NotOnRecord, _knowledge.Policy.UnknownAnswer);

    private RequirementsMatch MatchRequirements(JsonElement arguments)
    {
        if (!TryGetProperty(arguments, "requirements", out var list) || list.ValueKind != JsonValueKind.Array)
        {
            throw new ToolInputException("'requirements' must be a list of strings.");
        }

        var requirements = list.EnumerateArray()
            .Select(e => e.ValueKind == JsonValueKind.String ? e.GetString()! : throw new ToolInputException("Each requirement must be a string."))
            .ToArray();
        if (requirements.Length > MaxRequirements)
        {
            throw new ToolInputException($"Send at most {MaxRequirements} requirements per call.");
        }

        var maxProjects = RecordQueries.DefaultProjectsPerRequirement;
        if (TryGetProperty(arguments, "maxProjects", out var max) && max.ValueKind == JsonValueKind.Number && max.TryGetInt32(out var value))
        {
            maxProjects = Math.Max(1, value);
        }

        return _queries.MatchRequirements(requirements, maxProjects);
    }

    private static string RequiredString(JsonElement arguments, string name) =>
        TryGetProperty(arguments, name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()!
            : throw new ToolInputException($"'{name}' is required and must be a string.");

    private static bool TryGetProperty(JsonElement arguments, string name, out JsonElement value)
    {
        value = default;
        return arguments.ValueKind == JsonValueKind.Object && arguments.TryGetProperty(name, out value);
    }

    private static JsonObject StringSchema(string description) => new() { ["type"] = "string", ["description"] = description };

    private static ChatTool Tool(string name, string description, params (string Name, JsonObject Schema, bool Required)[] parameters)
    {
        var properties = new JsonObject();
        foreach (var p in parameters)
        {
            properties[p.Name] = p.Schema;
        }

        var schema = new JsonObject
        {
            ["type"] = "object",
            ["properties"] = properties,
            ["required"] = new JsonArray(parameters.Where(p => p.Required).Select(p => (JsonNode)p.Name).ToArray()),
            ["additionalProperties"] = false,
        };
        return new ChatTool(name, description, JsonSerializer.SerializeToElement(schema));
    }

    /// <summary>The answer when a lookup finds nothing.</summary>
    public sealed record NotOnRecord(string Query, EvidenceStatus Status, string Message);

    /// <summary>One opaque hint returned by <c>search_record</c> in the chat API: never carries project or role ids.</summary>
    public sealed record ChatSearchHint(string NextTool, string? IdOrTitle = null);

    /// <summary>Result of <c>search_record</c> in the chat API: hints of where to look, never evidence.</summary>
    public sealed record ChatSearchResult(IReadOnlyList<ChatSearchHint> Hints, string Note);

    private sealed class ToolInputException(string message) : Exception(message);
}
