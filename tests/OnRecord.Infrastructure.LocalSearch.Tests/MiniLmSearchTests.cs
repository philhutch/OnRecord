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

    [Fact]
    public void Says_which_file_is_damaged()
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        try
        {
            File.WriteAllText(Path.Combine(folder, MiniLmEmbedder.VocabularyFile), "[PAD]\n[UNK]\n[CLS]\n[SEP]\n[MASK]\ntenant\n");
            File.WriteAllText(Path.Combine(folder, MiniLmEmbedder.ModelFile), "not a model");

            var model = Assert.Throws<InvalidDataException>(() => new MiniLmEmbedder(folder));
            Assert.Contains(MiniLmEmbedder.ModelFile, model.Message);
            Assert.Contains("get-search-model.sh", model.Message);

            File.WriteAllText(Path.Combine(folder, MiniLmEmbedder.VocabularyFile), "");
            var vocabulary = Assert.Throws<InvalidDataException>(() => new MiniLmEmbedder(folder));
            Assert.Contains(MiniLmEmbedder.VocabularyFile, vocabulary.Message);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [ModelFact]
    public async Task Reads_the_text_of_a_project_with_a_very_long_title()
    {
        using var embedder = Embedder();
        var knowledge = await new FileKnowledgeStore(Path.Combine(AppContext.BaseDirectory, "examples", "jordan-sample")).LoadAsync();
        var project = knowledge.Projects.Single(p => p.Id == "tenant-authorization");
        knowledge = knowledge with { Projects = [project with { Title = string.Join(' ', Enumerable.Repeat("Quarterly programme", 100)) }] };
        var search = new RecordSearch(knowledge, embedder, onFailure: ex => Assert.Fail(ex.ToString()));

        Assert.Contains(new SearchHint(SearchHintKind.Project, project.Id), search.Find("Multi-tenant sign-in and authorization checks"));
    }

    [ModelFact]
    public async Task Finds_example_projects_described_in_other_words()
    {
        using var embedder = Embedder();
        var knowledge = await new FileKnowledgeStore(Path.Combine(AppContext.BaseDirectory, "examples", "jordan-sample")).LoadAsync();
        var search = new RecordSearch(knowledge, embedder, onFailure: ex => Assert.Fail(ex.ToString()));

        Assert.Contains(new SearchHint(SearchHintKind.Project, "tenant-authorization"),
            search.Find("How do you stop one customer from seeing another customer's data?"));
        Assert.Contains(new SearchHint(SearchHintKind.Project, "order-platform-migration"),
            search.Find("How did Jordan move a system while customers kept using it?"));
        Assert.Empty(search.Find("Can Jordan bake sourdough bread?"));
    }

    [ModelFact]
    public async Task Finds_buried_story_details_in_the_larger_record()
    {
        using var embedder = Embedder();
        var knowledge = await new FileKnowledgeStore(Path.Combine(AppContext.BaseDirectory, "examples", "evals", "jordan-large")).LoadAsync();
        var search = new RecordSearch(knowledge, embedder, onFailure: ex => Assert.Fail(ex.ToString()));

        Assert.Contains(new SearchHint(SearchHintKind.Project, "customs-papers"),
            search.Find("names printed as empty squares fallback font for each script"));
        Assert.Contains(new SearchHint(SearchHintKind.Project, "shipping-mail"),
            search.Find("bounced email addresses not reaching the inbox"));
        Assert.Contains(new SearchHint(SearchHintKind.Project, "fraud-screening"),
            search.Find("stolen credit cards scored before an order ships"));
        Assert.Contains(new SearchHint(SearchHintKind.Project, "scanner-sync"),
            search.Find("gloves too thick for small buttons in a cold room"));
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
