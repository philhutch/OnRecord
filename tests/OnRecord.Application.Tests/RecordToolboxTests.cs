using System.Text.Json;
using OnRecord.Application.Chat;
using OnRecord.Application.Ports;
using OnRecord.Application.Queries;
using OnRecord.Application.Search;
using OnRecord.Application.Tools;
using OnRecord.Domain.Knowledge;

namespace OnRecord.Application.Tests;

public class RecordToolboxTests
{
    private readonly RecordToolbox _toolbox;

    public RecordToolboxTests()
    {
        var knowledge = RecordQueriesTests.Knowledge();
        _toolbox = new RecordToolbox(new RecordQueries(knowledge), knowledge);
    }

    private ToolResultContent Run(string tool, object arguments) =>
        _toolbox.Run(new ToolCallContent("id", tool, JsonSerializer.SerializeToElement(arguments)));

    [Fact]
    public void Offers_one_tool_per_lookup_with_an_object_schema()
    {
        Assert.Equal(
            ["check_question", "find_evidence", "get_overview", "get_profile", "get_project", "list_education", "list_experience", "list_skills", "match_requirements"],
            _toolbox.Tools.Select(t => t.Name).Order());
        Assert.All(_toolbox.Tools, t => Assert.Equal("object", t.InputSchema.GetProperty("type").GetString()));
    }

    [Fact]
    public void List_skills_is_compact_json()
    {
        var result = Run("list_skills", new { });

        Assert.False(result.IsError);
        using var json = JsonDocument.Parse(result.Result);
        var data = json.RootElement[1];
        Assert.Equal("Data", data.GetProperty("category").GetString());
        Assert.False(data.GetProperty("skills")[0].TryGetProperty("aliases", out _));
        Assert.Equal(1, data.GetProperty("skills")[0].GetProperty("projectCount").GetInt32());
    }

    [Fact]
    public void List_education_leaves_out_a_missing_year()
    {
        var result = Run("list_education", new { });

        Assert.False(result.IsError);
        using var json = JsonDocument.Parse(result.Result);
        var entries = json.RootElement;
        Assert.Equal(2021, entries[0].GetProperty("year").GetInt32());
        Assert.Equal("Example Community College", entries[2].GetProperty("institution").GetString());
        Assert.False(entries[2].TryGetProperty("year", out _));
    }

    [Fact]
    public void Get_overview_returns_the_highlights_and_role_history()
    {
        var result = Run("get_overview", new { });

        Assert.False(result.IsError);
        using var json = JsonDocument.Parse(result.Result);
        Assert.Equal("platform", json.RootElement.GetProperty("highlights")[0].GetProperty("id").GetString());
        Assert.Equal("Contoso Ltd.", json.RootElement.GetProperty("roles")[0].GetProperty("employer").GetString());
    }

    [Fact]
    public void Get_project_reports_not_on_record()
    {
        var result = Run("get_project", new { idOrTitle = " blockchain " });

        Assert.False(result.IsError);
        Assert.Contains("\"status\":\"NotOnRecord\"", result.Result);
        Assert.Contains("\"query\":\"blockchain\"", result.Result);
    }

    [Fact]
    public void Match_requirements_reads_the_list_and_the_project_cap()
    {
        var result = Run("match_requirements", new { requirements = new[] { "Azure SQL", "Kubernetes" }, maxProjects = 1 });

        Assert.False(result.IsError);
        using var json = JsonDocument.Parse(result.Result);
        var matches = json.RootElement.GetProperty("requirements");
        Assert.Equal("Evidenced", matches[0].GetProperty("status").GetString());
        Assert.Equal("ListedWithoutEvidence", matches[1].GetProperty("status").GetString());
    }

    [Fact]
    public void Too_many_requirements_is_an_error_for_the_model()
    {
        var result = Run("match_requirements", new { requirements = Enumerable.Repeat("C#", RecordToolbox.MaxRequirements + 1) });

        Assert.True(result.IsError);
    }

    [Theory]
    [InlineData("find_evidence")]
    [InlineData("get_project")]
    [InlineData("check_question")]
    [InlineData("match_requirements")]
    public void Missing_arguments_are_errors_for_the_model(string tool)
    {
        var result = Run(tool, new { });

        Assert.True(result.IsError);
        Assert.Contains("error", result.Result);
    }

    [Fact]
    public void Check_question_requires_a_non_blank_visitor_language()
    {
        var missing = Run("check_question", new { question = "Who is Jordan?" });
        var blank = Run("check_question", new { question = "Who is Jordan?", visitorLanguage = "  " });
        var ok = Run("check_question", new { question = "Who is Jordan?", visitorLanguage = "fr" });

        Assert.True(missing.IsError);
        Assert.True(blank.IsError);
        Assert.False(ok.IsError);
    }

    [Fact]
    public void An_unknown_tool_is_an_error_for_the_model()
    {
        var result = Run("delete_everything", new { });

        Assert.True(result.IsError);
        Assert.Contains("delete_everything", result.Result);
    }

    [Fact]
    public void Offers_search_record_only_when_search_is_configured()
    {
        Assert.False(_toolbox.HasSearch);
        Assert.True(Run("search_record", new { query = "tenant" }).IsError);

        var knowledge = RecordQueriesTests.Knowledge();
        var search = new RecordSearch(knowledge, new FakeEmbedder("tenant"));
        var withSearch = new RecordToolbox(new RecordQueries(knowledge), knowledge, search: search);

        Assert.True(withSearch.HasSearch);
        Assert.Contains(withSearch.Tools, t => t.Name == RecordToolText.SearchRecord);
        Assert.Equal(10, withSearch.Tools.Count);
    }

    [Fact]
    public void Search_record_returns_opaque_hints_deduplicates_roles_and_rejects_blank_queries()
    {
        var knowledge = RecordQueriesTests.Knowledge() with
        {
            Projects =
            [
                new Project("secret-proj", "Secret Project", "contoso", null, null, [], "Tenant isolation work.", ""),
            ],
            Roles =
            [
                new Role("contoso", "Contoso Ltd.", "Lead", new MonthYear(2020, 1), null, "Seattle", "Tenant role one.", ["secret-proj"]),
                new Role("fabrikam", "Fabrikam, Inc.", "Dev", new MonthYear(2018, 1), new MonthYear(2019, 12), "Portland", "Tenant role two.", []),
            ],
        };
        var search = new RecordSearch(knowledge, new FakeEmbedder("tenant"));
        var toolbox = new RecordToolbox(new RecordQueries(knowledge), knowledge, search: search);

        var blank = toolbox.Run(new ToolCallContent("1", "search_record", JsonSerializer.SerializeToElement(new { query = "   " })));
        Assert.True(blank.IsError);

        var tooLong = toolbox.Run(new ToolCallContent("1b", "search_record", JsonSerializer.SerializeToElement(new { query = new string('a', RecordToolbox.MaxSearchQueryLength + 1) })));
        Assert.True(tooLong.IsError);

        var searchTool = toolbox.Tools.Single(t => t.Name == RecordToolText.SearchRecord);
        Assert.Equal(
            RecordToolbox.MaxSearchQueryLength,
            searchTool.InputSchema.GetProperty("properties").GetProperty("query").GetProperty("maxLength").GetInt32());

        var (ok, value) = toolbox.Execute(new ToolCallContent("2", "search_record", JsonSerializer.SerializeToElement(new { query = "tenant" })));
        Assert.False(ok.IsError);
        Assert.False(RecordToolbox.FoundSomething(value));
        Assert.DoesNotContain("secret-proj", ok.Result, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Secret Project", ok.Result, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("contoso", ok.Result, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("fabrikam", ok.Result, StringComparison.OrdinalIgnoreCase);

        using var json = JsonDocument.Parse(ok.Result);
        var hints = json.RootElement.GetProperty("hints").EnumerateArray().ToArray();
        Assert.Equal(2, hints.Length);
        Assert.Contains(hints, h => h.GetProperty("nextTool").GetString() == "get_project"
            && h.GetProperty("idOrTitle").GetString() == "search-match-1");
        Assert.Single(hints, h => h.GetProperty("nextTool").GetString() == "list_experience");
    }

    [Fact]
    public void Search_record_reports_unavailability_when_search_fails()
    {
        var knowledge = RecordQueriesTests.Knowledge();
        var embedder = new FakeEmbedder("tenant");
        var search = new RecordSearch(knowledge, embedder);
        var toolbox = new RecordToolbox(new RecordQueries(knowledge), knowledge, search: search);
        embedder.Failure = new InvalidDataException("Broken.");

        var result = toolbox.Run(new ToolCallContent("1", "search_record", JsonSerializer.SerializeToElement(new { query = "tenant" })));

        Assert.False(result.IsError);
        using var json = JsonDocument.Parse(result.Result);
        Assert.Empty(json.RootElement.GetProperty("hints").EnumerateArray());
        Assert.Contains("unavailable", json.RootElement.GetProperty("note").GetString(), StringComparison.OrdinalIgnoreCase);
    }

    private sealed class FakeEmbedder(params string[] topic) : ITextEmbedder
    {
        public Exception? Failure { get; set; }
        public int MaxTokens => 100;
        public int CountTokens(string text) => text.Split(' ').Length;
        public float[] Embed(string text)
        {
            if (Failure is not null)
            {
                throw Failure;
            }

            return topic.Any(t => text.Contains(t, StringComparison.OrdinalIgnoreCase)) ? [1, 0] : [0, 0];
        }
    }
}
