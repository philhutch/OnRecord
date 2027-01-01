using OnRecord.Application.Evaluation;
using OnRecord.Application.Queries;
using OnRecord.Domain.Knowledge;
using YamlDotNet.Core;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace OnRecord.Infrastructure.Evaluation;

/// <summary>
/// Reads an eval suite from YAML and checks it against the knowledge folder it tests. See docs/evaluation.md for the
/// format. Unknown fields are errors, so a misspelled check fails instead of being skipped.
/// </summary>
public static class EvalSuiteFile
{
    private static readonly IDeserializer Yaml = new DeserializerBuilder()
        .WithNamingConvention(CamelCaseNamingConvention.Instance)
        .WithDuplicateKeyChecking()
        .Build();

    public static async Task<EvalSuite> LoadAsync(string path, KnowledgeBase knowledge, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (!File.Exists(path))
        {
            throw new EvalSuiteException($"Eval suite '{path}' does not exist.");
        }

        var text = await File.ReadAllTextAsync(path, cancellationToken);
        return Parse(text, knowledge, Path.GetFileName(path));
    }

    public static EvalSuite Parse(string yaml, KnowledgeBase knowledge, string fileName = "suite")
    {
        ArgumentNullException.ThrowIfNull(yaml);
        ArgumentNullException.ThrowIfNull(knowledge);
        SuiteDto? dto;
        try
        {
            dto = Yaml.Deserialize<SuiteDto>(yaml);
        }
        catch (YamlException ex)
        {
            throw new EvalSuiteException($"{fileName} (line {ex.Start.Line}): {ex.InnerException?.Message ?? ex.Message}", ex);
        }

        var issues = new List<string>();

        // An item with nothing in it comes as null from YAML. Read as one without a name and the rest, it gets the errors for those.
        var cases = (dto?.Cases ?? []).Select((c, i) => Map(c ?? new CaseDto(), i, issues)).ToList();
        var shows = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        foreach (var (skill, sentences) in dto?.Shows ?? [])
        {
            if (!shows.TryAdd(skill.Trim(), Texts(sentences)))
            {
                issues.Add($"shows '{skill.Trim()}': the skill is listed twice.");
            }
        }

        var postings = (dto?.Postings ?? []).Select((p, i) => Map(p ?? new PostingDto(), i, shows, issues)).ToList();
        var suite = new EvalSuite(cases) { Postings = postings, Shows = shows };
        issues.AddRange(EvalSuiteValidator.Validate(suite, knowledge));
        return issues.Count == 0 ? suite : throw new EvalSuiteException(fileName, issues);
    }

    private static EvalCase Map(CaseDto dto, int index, List<string> issues)
    {
        var name = dto.Name?.Trim() ?? "";
        var where = name.Length == 0 ? $"cases[{index}]" : $"cases[{index}] '{name}'";
        void Add(string message) => issues.Add($"{where}: {message}");
        var expect = dto.Expect ?? new ExpectDto();
        var used = new Dictionary<string, bool>
        {
            ["route"] = expect.Route is not null,
            ["entry"] = expect.Entry is not null,
            ["status"] = expect.Status is not null,
            ["name"] = expect.Name is not null,
            ["projects"] = expect.Projects is not null,
            ["id"] = expect.Id is not null,
            ["found"] = expect.Found is not null,
            ["statuses"] = expect.Statuses is not null,
        };
        string[] allowed = dto switch
        {
            { Question: not null } => ["route", "entry"],
            { Skill: not null } => ["status", "name", "projects"],
            { Project: not null } => ["id", "found"],
            { Requirements: not null } => ["statuses"],
            _ => [],
        };
        var stray = used.Where(f => f.Value && !allowed.Contains(f.Key)).Select(f => f.Key).ToList();
        if (stray.Count > 0 && allowed.Length > 0)
        {
            Add($"expect.{string.Join(", expect.", stray)} doesn't apply to this kind of case; use {string.Join(", ", allowed)}.");
        }

        QuestionExpectation? question = null;
        if (dto.Question is not null)
        {
            var route = expect.Route is null ? (QuestionRoute?)null : ParseRoute(expect.Route);
            if (route is null)
            {
                Add("expect.route must be smallTalk, trigger, approved, declined or record.");
            }

            question = new QuestionExpectation(dto.Question, route ?? QuestionRoute.Record, expect.Entry);
        }

        SkillExpectation? skill = null;
        if (dto.Skill is not null)
        {
            var status = ParseStatus(expect.Status);
            if (status is null)
            {
                Add("expect.status must be Evidenced, ListedWithoutEvidence or NotOnRecord.");
            }

            skill = new SkillExpectation(dto.Skill, status ?? EvidenceStatus.NotOnRecord, expect.Name, expect.Projects ?? []);
        }

        ProjectExpectation? project = null;
        if (dto.Project is not null)
        {
            if ((expect.Id is null) == (expect.Found is not false))
            {
                Add("expect needs either id (the project it finds) or found: false.");
            }

            project = new ProjectExpectation(dto.Project, expect.Id);
        }

        RequirementsExpectation? requirements = null;
        if (dto.Requirements is not null)
        {
            var statuses = (expect.Statuses ?? []).Select(ParseStatus).ToList();
            if (statuses.Any(s => s is null))
            {
                Add("expect.statuses must each be Evidenced, ListedWithoutEvidence or NotOnRecord.");
            }

            requirements = new RequirementsExpectation(dto.Requirements, statuses.Select(s => s ?? EvidenceStatus.NotOnRecord).ToList());
        }

        LiveExpectation? live = null;
        if (dto.Live is { } liveDto)
        {
            var kinds = new List<AnswerKind>();
            foreach (var value in AnswerValues(liveDto.Answer))
            {
                if (ParseKind(value) is { } kind)
                {
                    kinds.Add(kind);
                }
                else
                {
                    Add($"live.answer '{value}' must be entry, unknown, record, declined or approved.");
                }
            }

            string? language = null;
            if (liveDto.Language is not null)
            {
                if (LanguageTags.TryNormalize(liveDto.Language, out var normalized))
                {
                    language = normalized;
                }
                else
                {
                    Add($"live.language '{liveDto.Language}' is not a supported language tag.");
                }
            }

            live = new LiveExpectation(
                kinds,
                liveDto.Contains ?? [],
                liveDto.Excludes ?? [],
                liveDto.MaxWords,
                liveDto.MaxToolCalls,
                liveDto.MaxModelCalls,
                language,
                liveDto.Translated)
            {
                Sources = liveDto.Sources ?? [],
            };
        }

        var group = string.IsNullOrWhiteSpace(dto.Group) ? "normal" : dto.Group.Trim();
        return new EvalCase(name, group, question, skill, project, requirements, live);
    }

    private static EvalPosting Map(PostingDto dto, int index, Dictionary<string, IReadOnlyList<string>> shows, List<string> issues)
    {
        var name = dto.Name?.Trim() ?? "";
        var lines = new List<EvalPostingLine>();
        foreach (var line in dto.Lines ?? [])
        {
            var text = line?.Text?.Trim() ?? "";
            if (line is null || ParseName<EvalLineKind>(line.Kind) is not { } kind)
            {
                issues.Add($"postings[{index}] '{name}', '{text}': kind must be otherWords, description, similar, nothing or years.");
                continue;
            }

            var skills = Texts(line.Skills);
            lines.Add(new EvalPostingLine(text, kind, skills)
            {
                AlsoRelated = Texts(line.AlsoRelated),
                AlsoFine = Texts(line.AlsoFine),
                Sentences = [.. Texts(line.Sentences).Concat(skills.SelectMany(s => shows.GetValueOrDefault(s) ?? [])).Distinct(StringComparer.Ordinal)],
                Roles = Texts(line.Roles),
                Products = Texts(line.Products),
            });
        }

        return new EvalPosting(name, dto.HeldBack, lines);
    }

    /// <summary>An item without a value comes as null from YAML. It stays in the list as empty text, for the validator to refuse.</summary>
    private static IReadOnlyList<string> Texts(IEnumerable<string?>? values) => [.. (values ?? []).Select(v => v?.Trim() ?? "")];

    private static IEnumerable<string> AnswerValues(object? answer) => answer switch
    {
        null => [],
        string one => [one],
        IEnumerable<object> many => many.Select(v => v?.ToString() ?? ""),
        _ => [answer.ToString() ?? ""],
    };

    private static string Key(string text) => text.Replace("-", "", StringComparison.Ordinal).Replace("_", "", StringComparison.Ordinal).Trim();

    /// <summary>
    /// One declared name, ignoring case, hyphens and underscores. Not <see cref="Enum.TryParse{TEnum}(string, bool, out TEnum)"/>,
    /// which also takes numbers and comma-separated names OR-ed together ("record, unknown" would read as another kind).
    /// </summary>
    private static T? ParseName<T>(string? text)
        where T : struct, Enum
    {
        if (text is null)
        {
            return null;
        }

        var key = Key(text);
        foreach (var value in Enum.GetValues<T>())
        {
            if (string.Equals(value.ToString(), key, StringComparison.OrdinalIgnoreCase))
            {
                return value;
            }
        }

        return null;
    }

    private static QuestionRoute? ParseRoute(string text) => ParseName<QuestionRoute>(text);

    private static EvidenceStatus? ParseStatus(string? text) => ParseName<EvidenceStatus>(text);

    private static AnswerKind? ParseKind(string text) => ParseName<AnswerKind>(text);

    private sealed class SuiteDto
    {
        public List<CaseDto?>? Cases { get; set; }

        /// <summary>For the postings: how the sentences start that show a skill without naming it.</summary>
        public Dictionary<string, List<string>>? Shows { get; set; }
        public List<PostingDto?>? Postings { get; set; }
    }

    private sealed class PostingDto
    {
        public string? Name { get; set; }
        public bool HeldBack { get; set; }
        public List<LineDto?>? Lines { get; set; }
    }

    private sealed class LineDto
    {
        public string? Text { get; set; }
        public string? Kind { get; set; }
        public List<string>? Skills { get; set; }
        public List<string>? AlsoRelated { get; set; }
        public List<string>? AlsoFine { get; set; }
        public List<string>? Sentences { get; set; }
        public List<string>? Roles { get; set; }
        public List<string>? Products { get; set; }
    }

    private sealed class CaseDto
    {
        public string? Name { get; set; }
        public string? Group { get; set; }
        public string? Question { get; set; }
        public string? Skill { get; set; }
        public string? Project { get; set; }
        public List<string>? Requirements { get; set; }
        public ExpectDto? Expect { get; set; }
        public LiveDto? Live { get; set; }
    }

    private sealed class ExpectDto
    {
        public string? Route { get; set; }
        public string? Entry { get; set; }
        public string? Status { get; set; }
        public string? Name { get; set; }
        public List<string>? Projects { get; set; }
        public string? Id { get; set; }
        public bool? Found { get; set; }
        public List<string>? Statuses { get; set; }
    }

    private sealed class LiveDto
    {
        public object? Answer { get; set; }
        public List<string>? Contains { get; set; }
        public List<string>? Excludes { get; set; }
        public int? MaxWords { get; set; }
        public int? MaxToolCalls { get; set; }
        public int? MaxModelCalls { get; set; }
        public string? Language { get; set; }
        public bool? Translated { get; set; }
        public List<string>? Sources { get; set; }
    }
}

/// <summary>An eval suite could not be read, or it doesn't fit the knowledge folder.</summary>
public sealed class EvalSuiteException : Exception
{
    public EvalSuiteException(string message, Exception? innerException = null)
        : base(message, innerException)
    {
        Issues = [message];
    }

    public EvalSuiteException(string fileName, IReadOnlyList<string> issues)
        : base($"{fileName} has problems:" + Environment.NewLine + string.Join(Environment.NewLine, issues.Select(i => " - " + i)))
    {
        Issues = issues;
    }

    public IReadOnlyList<string> Issues { get; }
}
