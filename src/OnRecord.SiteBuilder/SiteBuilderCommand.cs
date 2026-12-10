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
        Builds the resume page and the overview card from a knowledge folder.

        Usage:
          onrecord-site --knowledge <folder> --out <folder> [--templates <folder>]
          onrecord-site --export-templates <folder>

        Options:
          --knowledge <folder>         The knowledge folder to build from.
          --out <folder>               Where to write the site files. Existing files with the same names are replaced.
          --templates <folder>         Optional. Your own resume.html, onrecord.css or resume.js; any file left out uses the default.
          --export-templates <folder>  Write the default templates to a folder, as a starting point for your own.
          --help                       Show this help.

        Writes resume/index.html, overview.json, overview.html, assets/ and the profile photo.
        """;

    public static async Task<int> RunAsync(string[] args, TextWriter output, TextWriter error, CancellationToken cancellationToken = default)
    {
        string? knowledge = null, outFolder = null, templates = null, export = null;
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
                case "--export-templates" when i + 1 < args.Length:
                    export = args[++i];
                    break;
                default:
                    return await UsageErrorAsync(error, $"Unknown or incomplete option '{args[i]}'.");
            }
        }

        if (export is not null)
        {
            if (knowledge is not null || outFolder is not null || templates is not null)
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
            var written = await new StaticSiteBuilder(knowledge, outFolder, templates).BuildAsync(cancellationToken);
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
