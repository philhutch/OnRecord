using OnRecord.Application.Queries;
using OnRecord.Application.Search;
using OnRecord.Infrastructure.Knowledge;

namespace OnRecord.Infrastructure.LocalSearch.Tests;

/// <summary>A test that needs the real model: set ONRECORD_TEST_SEARCH_MODEL to the folder scripts/get-search-model.sh filled (CI does).</summary>
public sealed class ModelFactAttribute : FactAttribute
{
    public const string Variable = "ONRECORD_TEST_SEARCH_MODEL";

    public ModelFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(Variable)))
        {
            Skip = $"Set {Variable} to run this.";
        }
    }
}

public sealed class MiniLmSearchTests
{
    private static MiniLmEmbedder Embedder() => new(Environment.GetEnvironmentVariable(ModelFactAttribute.Variable)!);

    [Fact]
    public void Says_how_to_get_a_missing_model()
    {
        var error = Assert.Throws<FileNotFoundException>(() => new MiniLmEmbedder(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"))));

        Assert.Contains("get-search-model.sh", error.Message);
    }

    [ModelFact]
    public async Task Finds_example_projects_described_in_other_words()
    {
        using var embedder = Embedder();
        var knowledge = await new FileKnowledgeStore(Path.Combine(AppContext.BaseDirectory, "examples", "jordan-sample")).LoadAsync();
        var search = new RecordSearch(new RecordQueries(knowledge), knowledge, embedder, onFailure: ex => Assert.Fail(ex.ToString()));

        Assert.Contains(new SearchHint(SearchHintKind.Project, "tenant-authorization"),
            search.Find("How do you stop one customer from seeing another customer's data?"));
        Assert.Contains(new SearchHint(SearchHintKind.Project, "order-platform-migration"),
            search.Find("How did Jordan move a system while customers kept using it?"));
        Assert.Empty(search.Find("Can Jordan bake sourdough bread?"));
    }

    [ModelFact]
    public void Gives_vectors_of_length_one_whatever_the_text()
    {
        using var embedder = Embedder();

        Assert.All(["", "?", "Azure SQL", "Ünïcode 数据库 🙂", string.Join(' ', Enumerable.Repeat("migration", 1000))], text =>
        {
            var vector = embedder.Embed(text);
            Assert.Equal(384, vector.Length);
            Assert.Equal(1, vector.Sum(v => v * v), precision: 3);
        });
    }

    [ModelFact]
    public void Gives_the_same_vector_from_several_threads()
    {
        using var embedder = Embedder();
        var texts = Enumerable.Range(0, 40).Select(i => $"Project {i} moved {i * 3} tables.").ToArray();
        var expected = texts.Select(embedder.Embed).ToArray();

        var actual = new float[texts.Length][];
        Parallel.For(0, texts.Length, i => actual[i] = embedder.Embed(texts[i]));

        Assert.Equal(expected, actual);
    }
}
