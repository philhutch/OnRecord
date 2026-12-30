using System.Text.Json;
using OnRecord.Application.Chat;
using Xunit;

namespace SemanticSearch.Tests;

public sealed class ProjectLookupPolicyTests
{
    private static ToolCallContent Call(string name, string json) =>
        new("test", name, JsonSerializer.Deserialize<JsonElement>(json));

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void LeavesFinalLookupForTheModel(int remaining)
    {
        var policy = new ProjectLookupPolicy(null);
        Assert.Null(policy.Automatic(["kiln"], new Dictionary<string, float> { ["kiln"] = 1 }, remaining));
    }

    [Fact]
    public void ScopePrecedesRankingAndAutomaticSelection()
    {
        var policy = new ProjectLookupPolicy(["atlas", "atlas-log"]);
        string[] leads = ["outside", "atlas", "atlas-log"];
        var scores = new Dictionary<string, float> { ["outside"] = 1, ["atlas"] = .3f, ["atlas-log"] = .8f };
        Assert.Equal(["atlas", "atlas-log"], policy.Leads(leads, 2));
        Assert.Equal("atlas-log", policy.Automatic(leads, scores, 2));
        Assert.Null(policy.Automatic(["outside"], scores, 2));
        Assert.Empty(new ProjectLookupPolicy([]).Leads(leads, 10));
    }

    [Theory]
    [InlineData("get_project", "{\"idOrTitle\":\"atlas\"}", true)]
    [InlineData("get_project", "{\"idOrTitle\":\"elsewhere\"}", false)]
    [InlineData("get_project", "{\"idOrTitle\":\"atlas\",\"idOrTitle\":\"elsewhere\"}", false)]
    [InlineData("get_project", "{\"idOrTitle\":null}", false)]
    [InlineData("get_project", "{}", false)]
    [InlineData("find_evidence", "{}", false)]
    [InlineData("get_overview", "{}", false)]
    [InlineData("check_question", "{}", true)]
    public void ScopedToolCheckUsesCanonicalIds(string name, string json, bool expected) =>
        Assert.Equal(expected, new ProjectLookupPolicy(["atlas"]).AllowsTool(Call(name, json)));

    [Fact]
    public void QualifierInFirstSentenceReachesTheEncoder()
    {
        var policy = new ProjectLookupPolicy(null);
        var passages = new Dictionary<string, string> { ["ceramic"] = "clay", ["glass"] = "glass" };
        const string question = "Use glass, not ceramic. How long does cooling take?";
        var scores = ProjectLookupPolicy.Score(question, passages,
            text => text == question ? [0f, 1f] : [1f, 0f],
            text => text == "glass" ? [0f, 1f] : [1f, 0f]);
        Assert.Equal("glass", policy.Automatic(passages.Keys, scores, 2));
    }
}
