using OnRecord.Infrastructure.Site;

namespace OnRecord.SiteBuilder.Tests;

public sealed class SiteBuilderCommandTests : IDisposable
{
    private static readonly string Example = Path.Combine(AppContext.BaseDirectory, "examples", "jordan-sample");
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "onrecord-cli-tests-" + Guid.NewGuid().ToString("N"));
    private readonly StringWriter _output = new();
    private readonly StringWriter _error = new();

    [Fact]
    public async Task Builds_the_site_and_lists_the_files()
    {
        var code = await Run("--knowledge", Example, "--out", _scratch);

        Assert.Equal(SiteBuilderCommand.Success, code);
        Assert.Contains("Wrote resume/index.html", _output.ToString());
        Assert.True(File.Exists(Path.Combine(_scratch, "overview.json")));
    }

    [Fact]
    public async Task Chat_settings_reach_the_landing_page()
    {
        var code = await Run(
            "--knowledge", Example, "--out", _scratch,
            "--api-base", "https://api.example.com", "--chat-days", "3", "--log-days", "30", "--max-question-length", "800", "--max-posting-length", "5000", "--related-work",
            "--mcp-url", "https://mcp.example.com/mcp");

        Assert.Equal(SiteBuilderCommand.Success, code);
        var page = await File.ReadAllTextAsync(Path.Combine(_scratch, "index.html"));
        Assert.Contains("data-api-base=\"https://api.example.com\" data-chat-days=\"3\" data-related-work=\"on\"", page);
        Assert.Contains("claude mcp add --scope user --transport http mcp-example-com https://mcp.example.com/mcp</code>", page);
        Assert.Contains("kept for 30 days", page);
        Assert.Contains("maxlength=\"800\"", page);
        Assert.Contains("data-max-length=\"5000\"", page);
    }

    [Theory]
    [InlineData("--chat-days", "seven")]
    [InlineData("--log-days", "-1")]
    [InlineData("--max-question-length", "1e3")]
    [InlineData("--max-posting-length", "8,000")]
    public async Task A_setting_that_is_not_a_whole_number_is_a_usage_error(string option, string value)
    {
        Assert.Equal(SiteBuilderCommand.UsageError, await Run("--knowledge", Example, "--out", _scratch, option, value));
        Assert.Contains(option, _error.ToString());
    }

    [Fact]
    public async Task A_bad_api_base_is_a_usage_error()
    {
        Assert.Equal(SiteBuilderCommand.UsageError, await Run("--knowledge", Example, "--out", _scratch, "--api-base", "api.example.com"));
        Assert.Contains("API base", _error.ToString());
    }

    [Fact]
    public async Task An_invalid_knowledge_folder_prints_the_issues()
    {
        var code = await Run("--knowledge", Path.Combine(_scratch, "missing"), "--out", Path.Combine(_scratch, "out"));

        Assert.Equal(SiteBuilderCommand.InvalidKnowledge, code);
        Assert.Contains("does not exist", _error.ToString());
    }

    [Theory]
    [InlineData]
    [InlineData("--knowledge", "x")]
    [InlineData("--out")]
    [InlineData("--bogus", "x")]
    public async Task Bad_arguments_print_a_usage_error(params string[] args)
    {
        Assert.Equal(SiteBuilderCommand.UsageError, await Run(args));
        Assert.Contains("--help", _error.ToString());
    }

    [Fact]
    public async Task Help_prints_usage()
    {
        Assert.Equal(SiteBuilderCommand.Success, await Run("--help"));
        Assert.Contains("--knowledge <folder>", _output.ToString());
    }

    [Fact]
    public async Task Exports_the_default_templates_without_overwriting()
    {
        Directory.CreateDirectory(_scratch);
        await File.WriteAllTextAsync(Path.Combine(_scratch, "onrecord.css"), "mine");

        Assert.Equal(SiteBuilderCommand.Success, await Run("--export-templates", _scratch));

        Assert.Equal("mine", await File.ReadAllTextAsync(Path.Combine(_scratch, "onrecord.css")));
        Assert.Equal(await StaticSiteBuilder.ReadDefaultTemplateAsync("resume.html"), await File.ReadAllTextAsync(Path.Combine(_scratch, "resume.html")));
        Assert.Contains("Skipped", _error.ToString());
    }

    private Task<int> Run(params string[] args) => SiteBuilderCommand.RunAsync(args, _output, _error);

    public void Dispose()
    {
        if (Directory.Exists(_scratch))
        {
            Directory.Delete(_scratch, recursive: true);
        }
    }
}
