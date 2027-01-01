using OnRecord.Infrastructure.Knowledge;
using OnRecord.Infrastructure.Site;

namespace OnRecord.SiteBuilder;

/// <summary>The command line for the static build step.</summary>
internal static class SiteBuilderCommand
{
    public const int Success = 0;
    public const int InvalidKnowledge = 1;
    public const int UsageError = 2;

    public const string Usage = """
        Builds the landing page with the chat, the resume page and the overview card from a knowledge folder.

        Usage:
          onrecord-site --knowledge <folder> --out <folder> [--templates <folder>] [chat settings]
          onrecord-site --export-templates <folder>

        Options:
          --knowledge <folder>         The knowledge folder to build from.
          --out <folder>               Where to write the site files. Existing files with the same names are replaced.
          --templates <folder>         Optional. Your own header.html, index.html, resume.html, connect.html,
                                       onrecord.css, chat.js or resume.js; any file left out uses the default. Extra pages go in its pages/ folder:
                                       pages/about.html is written to about/index.html.
          --api-base <url>             Where the chat API is, such as https://api.example.com. Default: the same site (/chat).
          --chat-days <days>           Days the chat stays in the visitor's browser; 0 keeps it until the tab closes. Default: 7.
          --log-days <days>            Days the API keeps what visitors type, for the notice. Default: 90.
          --max-question-length <n>    The API's Chat:MaxQuestionLength. Default: 1000.
          --max-posting-length <n>     The API's Chat:Match:MaxPostingLength. Default: 8000.
          --related-work               Say under the paste box that AI looks for related work too. For when the API's
                                       Chat:Match:RelatedWork:Enabled is on.
          --mcp-url <url>              The public address of your MCP server, such as https://mcp.example.com/mcp. Adds a
                                       "Connect via MCP" guide to the pages. Default: none, and no guide.
          --export-templates <folder>  Write the default templates to a folder, as a starting point for your own.
          --help                       Show this help.

        Writes index.html, resume/index.html, overview.json, overview.html, assets/ and the profile photo.
        """;

    public static async Task<int> RunAsync(string[] args, TextWriter output, TextWriter error, CancellationToken cancellationToken = default)
    {
        string? knowledge = null, outFolder = null, templates = null, export = null;
        var settings = new SiteSettings();
        var settingsGiven = false;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "-h" or "--help":
                    await output.WriteLineAsync(Usage);
                    return Success;
                case "--knowledge" when i + 1 < args.Length:
                    knowledge = args[++i];
                    break;
                case "--out" when i + 1 < args.Length:
                    outFolder = args[++i];
                    break;
                case "--templates" when i + 1 < args.Length:
                    templates = args[++i];
                    break;
                case "--api-base" when i + 1 < args.Length:
                    settings = settings with { ApiBase = args[++i] };
                    settingsGiven = true;
                    break;
                case "--chat-days" or "--log-days" or "--max-question-length" or "--max-posting-length" when i + 1 < args.Length:
                    var option = args[i];
                    if (!int.TryParse(args[++i], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var number))
                    {
                        return await UsageErrorAsync(error, $"{option} needs a whole number, not '{args[i]}'.");
                    }

                    settings = option switch
                    {
                        "--chat-days" => settings with { ChatDays = number },
                        "--log-days" => settings with { LogDays = number },
                        "--max-question-length" => settings with { MaxQuestionLength = number },
                        _ => settings with { MaxPostingLength = number },
                    };
                    settingsGiven = true;
                    break;
                case "--mcp-url" when i + 1 < args.Length:
                    settings = settings with { McpUrl = args[++i] };
                    settingsGiven = true;
                    break;
                case "--related-work":
                    settings = settings with { RelatedWork = true };
                    settingsGiven = true;
                    break;
                case "--export-templates" when i + 1 < args.Length:
                    export = args[++i];
                    break;
                default:
                    return await UsageErrorAsync(error, $"Unknown or incomplete option '{args[i]}'.");
            }
        }

        if (export is not null)
        {
            if (knowledge is not null || outFolder is not null || templates is not null || settingsGiven)
            {
                return await UsageErrorAsync(error, "--export-templates can't be combined with other options.");
            }

            Directory.CreateDirectory(export);
            foreach (var name in StaticSiteBuilder.TemplateFiles)
            {
                var target = Path.Combine(export, name);
                if (File.Exists(target))
                {
                    await error.WriteLineAsync($"Skipped {target}: it already exists.");
                    continue;
                }

                await File.WriteAllTextAsync(target, await StaticSiteBuilder.ReadDefaultTemplateAsync(name), cancellationToken);
                await output.WriteLineAsync($"Wrote {target}");
            }

            return Success;
        }

        if (knowledge is null || outFolder is null)
        {
            return await UsageErrorAsync(error, "Both --knowledge and --out are required.");
        }

        try
        {
            var written = await new StaticSiteBuilder(knowledge, outFolder, templates, settings).BuildAsync(cancellationToken);
            foreach (var file in written)
            {
                await output.WriteLineAsync($"Wrote {file}");
            }

            return Success;
        }
        catch (KnowledgeLoadException ex)
        {
            await error.WriteLineAsync(ex.Message);
            return InvalidKnowledge;
        }
        catch (SiteBuildException ex)
        {
            await error.WriteLineAsync(ex.Message);
            return UsageError;
        }
    }

    private static async Task<int> UsageErrorAsync(TextWriter error, string message)
    {
        await error.WriteLineAsync(message);
        await error.WriteLineAsync("Run with --help for usage.");
        return UsageError;
    }
}
