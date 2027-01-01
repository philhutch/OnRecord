using System.Text;
using OnRecord.Infrastructure.Knowledge;

namespace OnRecord.Infrastructure.Site;

/// <summary>
/// Builds the static part of a site from a knowledge folder, so it loads fast, can be indexed, and still works when the
/// chat API is down. It writes, under the output folder:
/// <list type="bullet">
/// <item><c>index.html</c>: the chat-first landing page, with the overview card in the page for search engines and
/// visitors without JavaScript;</item>
/// <item><c>resume/index.html</c>: the resume page, which prints to PDF (so there is no separate PDF to keep in step);</item>
/// <item><c>overview.json</c>: the overview card's data, the same as the <c>get_overview</c> lookup;</item>
/// <item><c>overview.html</c>: the overview card as a plain HTML fragment for the landing page;</item>
/// <item><c>assets/</c>: the stylesheet, the chat script and the resume page's print button script;</item>
/// <item>the profile photo, at the same path it has in the knowledge folder;</item>
/// <item><c>{slug}/index.html</c> for each of the site's own extra pages, <c>pages/{slug}.html</c> in its templates
/// folder, such as an About page.</item>
/// </list>
/// Nothing else from the knowledge folder is copied. A site overrides the page template, stylesheet or script by
/// putting a file with the same name (<see cref="TemplateFiles"/>) in its own templates folder. It can also add its own
/// stylesheet, <see cref="SiteStylesheet"/>, which loads after the default one, to hide or restyle parts without
/// copying the whole default stylesheet.
/// </summary>
public sealed class StaticSiteBuilder
{
    /// <summary>The top bar, shared by every page through <c>{{header}}</c>.</summary>
    public const string HeaderTemplate = "header.html";
    public const string LandingTemplate = "index.html";
    public const string ResumeTemplate = "resume.html";

    /// <summary>The "Connect via MCP" guide, on every page through <c>{{connect}}</c> when <see cref="SiteSettings.McpUrl"/> is set.</summary>
    public const string ConnectTemplate = "connect.html";
    public const string Stylesheet = "onrecord.css";
    public const string ChatScript = "chat.js";
    public const string ResumeScript = "resume.js";

    /// <summary>
    /// The site's own extra stylesheet. It has no default: when the templates folder holds one, it is written to
    /// <c>assets/</c> and the pages link it after <see cref="Stylesheet"/> through <c>{{siteStylesheet}}</c>.
    /// </summary>
    public const string SiteStylesheet = "site.css";

    /// <summary>
    /// The folder, inside the templates folder, for the site's own extra pages. <c>pages/about.html</c> is written to
    /// <c>about/index.html</c>, so it is served at <c>/about/</c>.
    /// </summary>
    public const string PagesFolder = "pages";

    /// <summary>The landing page's name in <c>data-nav</c>. An extra page can't be called this.</summary>
    private const string LandingPage = "index";

    /// <summary>Paths the builder writes itself, so an extra page can't take them.</summary>
    private static readonly HashSet<string> ReservedPageNames = new(StringComparer.OrdinalIgnoreCase) { "resume", "assets", "overview" };

    /// <summary>The files a site can override, by name.</summary>
    public static IReadOnlyList<string> TemplateFiles { get; } = [HeaderTemplate, LandingTemplate, ResumeTemplate, ConnectTemplate, Stylesheet, ChatScript, ResumeScript];

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private readonly string _knowledgeFolder;
    private readonly string _outputFolder;
    private readonly string? _templatesFolder;
    private readonly SiteSettings _settings;

    public StaticSiteBuilder(string knowledgeFolder, string outputFolder, string? templatesFolder = null, SiteSettings? settings = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(knowledgeFolder);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputFolder);
        _knowledgeFolder = Path.GetFullPath(knowledgeFolder);
        _outputFolder = Path.GetFullPath(outputFolder);
        _templatesFolder = string.IsNullOrWhiteSpace(templatesFolder) ? null : Path.GetFullPath(templatesFolder);
        _settings = settings ?? new SiteSettings();
    }

    /// <summary>
    /// Loads and validates the knowledge folder, then writes the site. Returns the written files, relative to the
    /// output folder with forward slashes. Throws <see cref="KnowledgeLoadException"/> when the folder doesn't validate
    /// and <see cref="SiteBuildException"/> for a bad template or output folder; nothing is written in either case.
    /// </summary>
    public async Task<IReadOnlyList<string>> BuildAsync(CancellationToken cancellationToken = default)
    {
        _settings.Validate();
        if (_templatesFolder is not null && !Directory.Exists(_templatesFolder))
        {
            throw new SiteBuildException($"Templates folder '{_templatesFolder}' does not exist.");
        }

        if (IsSameOrInside(_outputFolder, _knowledgeFolder))
        {
            throw new SiteBuildException("The output folder can't be the knowledge folder or inside it.");
        }

        var knowledge = await new FileKnowledgeStore(_knowledgeFolder).LoadAsync(cancellationToken);
        var renderer = new SiteRenderer(knowledge);
        var profile = knowledge.Profile;
        var siteStylesheet = await ReadSiteStylesheetAsync(cancellationToken);
        var headerTemplate = await ReadTemplateAsync(HeaderTemplate, cancellationToken);

        // Filled for each page, because {{root}} and the current page differ. The page's own template takes the result
        // as a value, which isn't expanded again.
        string Header(string page, string root) => MarkCurrentPage(
            SiteTemplate.Fill(
                headerTemplate,
                HeaderTemplate,
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["root"] = root,
                    ["name"] = Encode(profile.Name),
                    ["headline"] = Encode(profile.Headline),
                    ["location"] = Encode(profile.Location),
                    ["email"] = Encode(profile.Contact.Email),
                    ["profileLinks"] = renderer.RenderProfileLinks(),
                }).TrimEnd(),
            page);

        // The same on every page, and empty without an address, so a site without an MCP server doesn't mention one.
        var connect = _settings.McpUrl.Length == 0
            ? ""
            : SiteTemplate.Fill(
                await ReadTemplateAsync(ConnectTemplate, cancellationToken),
                ConnectTemplate,
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["name"] = Encode(profile.Name),
                    ["email"] = Encode(profile.Contact.Email),
                    ["mcpUrl"] = Encode(_settings.McpUrl),
                    ["mcpName"] = Encode(_settings.McpName),
                }).TrimEnd();

        // Render everything first, so a bad template stops the build before any file is written.
        var resumePage = SiteTemplate.Fill(
            await ReadTemplateAsync(ResumeTemplate, cancellationToken),
            ResumeTemplate,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["root"] = "../",
                ["name"] = Encode(profile.Name),
                ["headline"] = Encode(profile.Headline),
                ["siteStylesheet"] = SiteStylesheetLink(siteStylesheet, "../"),
                ["header"] = Header("resume", "../"),
                ["connect"] = connect,
                ["content"] = renderer.RenderResumeContent("../"),
                ["resumeHeader"] = renderer.RenderResumeHeader("../"),
                ["resumeBody"] = renderer.RenderResumeBody(),
            });

        var landingPage = SiteTemplate.Fill(
            await ReadTemplateAsync(LandingTemplate, cancellationToken),
            LandingTemplate,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["root"] = "./",
                ["name"] = Encode(profile.Name),
                ["headline"] = Encode(profile.Headline),
                ["siteStylesheet"] = SiteStylesheetLink(siteStylesheet, "./"),
                ["header"] = Header(LandingPage, "./"),
                ["connect"] = connect,
                ["location"] = Encode(profile.Location),
                ["workSetup"] = Encode(profile.WorkPreferences.WorkSetup),
                ["availability"] = Encode(profile.WorkPreferences.Availability),
                ["email"] = Encode(profile.Contact.Email),
                ["photo"] = renderer.RenderPhoto(""),
                ["profileLinks"] = renderer.RenderProfileLinks(),
                ["overview"] = renderer.RenderOverviewCard(""),
                ["apiBase"] = Encode(_settings.ApiBase),
                ["chatDays"] = _settings.ChatDays.ToString(System.Globalization.CultureInfo.InvariantCulture),
                ["logDays"] = _settings.LogDays.ToString(System.Globalization.CultureInfo.InvariantCulture),
                ["chatKept"] = _settings.ChatDays == 0 ? "until you close this tab" : "for " + Days(_settings.ChatDays),
                ["logKept"] = "for " + Days(_settings.LogDays),
                ["maxQuestionLength"] = _settings.MaxQuestionLength.ToString(System.Globalization.CultureInfo.InvariantCulture),
                ["relatedWork"] = _settings.RelatedWork ? "on" : "off",
                ["maxPostingLength"] = _settings.MaxPostingLength.ToString(System.Globalization.CultureInfo.InvariantCulture),
            });

        var files = new List<(string Path, byte[] Bytes)>
        {
            ("index.html", Utf8NoBom.GetBytes(landingPage)),
            ("resume/index.html", Utf8NoBom.GetBytes(resumePage)),
            ("overview.json", Utf8NoBom.GetBytes(renderer.RenderOverviewJson())),
            ("overview.html", Utf8NoBom.GetBytes(renderer.RenderOverviewCard())),
            ("assets/" + Stylesheet, Utf8NoBom.GetBytes(await ReadTemplateAsync(Stylesheet, cancellationToken))),
            ("assets/" + ChatScript, Utf8NoBom.GetBytes(await ReadTemplateAsync(ChatScript, cancellationToken))),
            ("assets/" + ResumeScript, Utf8NoBom.GetBytes(await ReadTemplateAsync(ResumeScript, cancellationToken))),
        };

        foreach (var (slug, template) in await ReadExtraPagesAsync(cancellationToken))
        {
            var page = SiteTemplate.Fill(
                template,
                $"{PagesFolder}/{slug}.html",
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["root"] = "../",
                    ["name"] = Encode(profile.Name),
                    ["headline"] = Encode(profile.Headline),
                    ["siteStylesheet"] = SiteStylesheetLink(siteStylesheet, "../"),
                    ["header"] = Header(slug, "../"),
                    ["connect"] = connect,
                    ["location"] = Encode(profile.Location),
                    ["email"] = Encode(profile.Contact.Email),
                    ["profileLinks"] = renderer.RenderProfileLinks(),
                    ["lastUpdated"] = Encode(profile.LastUpdated.ToString("d MMMM yyyy", System.Globalization.CultureInfo.InvariantCulture)),
                });
            files.Add(($"{slug}/index.html", Utf8NoBom.GetBytes(page)));
        }

        if (siteStylesheet is not null)
        {
            files.Add(("assets/" + SiteStylesheet, Utf8NoBom.GetBytes(siteStylesheet)));
        }

        if (profile.Photo is { } photo)
        {
            // The validator has already checked the path is a relative image path inside the knowledge folder.
            var source = Path.Combine(_knowledgeFolder, photo.Path);
            files.Add((photo.Path.Replace('\\', '/'), await File.ReadAllBytesAsync(source, cancellationToken)));
        }

        foreach (var (relativePath, bytes) in files)
        {
            var target = Path.GetFullPath(Path.Combine(_outputFolder, relativePath));
            if (!IsSameOrInside(target, _outputFolder))
            {
                throw new SiteBuildException($"'{relativePath}' would be written outside the output folder.");
            }

            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            await File.WriteAllBytesAsync(target, bytes, cancellationToken);
        }

        return files.Select(f => f.Path).ToList();
    }

    /// <summary>The site's own copy of a template when it has one, otherwise the default shipped with OnRecord.</summary>
    private async Task<string> ReadTemplateAsync(string name, CancellationToken cancellationToken)
    {
        if (_templatesFolder is not null)
        {
            var custom = Path.Combine(_templatesFolder, name);
            if (File.Exists(custom))
            {
                return await File.ReadAllTextAsync(custom, cancellationToken);
            }
        }

        return await ReadDefaultTemplateAsync(name);
    }

    /// <summary>The site's own extra stylesheet, or null when its templates folder has none.</summary>
    private async Task<string?> ReadSiteStylesheetAsync(CancellationToken cancellationToken)
    {
        if (_templatesFolder is null)
        {
            return null;
        }

        var path = Path.Combine(_templatesFolder, SiteStylesheet);
        return File.Exists(path) ? await File.ReadAllTextAsync(path, cancellationToken) : null;
    }

    /// <summary>
    /// The site's extra pages, <c>pages/{slug}.html</c> in its templates folder, ordered by slug. A slug is lowercase
    /// letters, digits and hyphens, and can't be one the builder writes itself.
    /// </summary>
    private async Task<IReadOnlyList<(string Slug, string Template)>> ReadExtraPagesAsync(CancellationToken cancellationToken)
    {
        var folder = _templatesFolder is null ? null : Path.Combine(_templatesFolder, PagesFolder);
        if (folder is null || !Directory.Exists(folder))
        {
            return [];
        }

        var pages = new List<(string, string)>();
        foreach (var path in Directory.EnumerateFiles(folder).Order(StringComparer.Ordinal))
        {
            var fileName = Path.GetFileName(path);
            if (!fileName.EndsWith(".html", StringComparison.Ordinal))
            {
                throw new SiteBuildException($"'{PagesFolder}/{fileName}' isn't a page: extra pages are .html files.");
            }

            var slug = fileName[..^".html".Length];
            if (!IsSlug(slug))
            {
                throw new SiteBuildException(
                    $"'{PagesFolder}/{fileName}': a page name is lowercase letters, digits and hyphens, such as 'about.html'.");
            }

            if (ReservedPageNames.Contains(slug) || slug == LandingPage)
            {
                throw new SiteBuildException($"'{PagesFolder}/{fileName}': '{slug}' is used by the builder; choose another name.");
            }

            pages.Add((slug, await File.ReadAllTextAsync(path, cancellationToken)));
        }

        return pages;
    }

    private static bool IsSlug(string slug) =>
        slug.Length > 0 && slug[0] != '-' && slug[^1] != '-' && slug.All(c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-');

    /// <summary>
    /// Marks the bar's link to the page being written. Links name their page with <c>data-nav</c>: <c>index</c> for the
    /// landing page, <c>resume</c> or an extra page's slug.
    /// </summary>
    private static string MarkCurrentPage(string header, string page) =>
        header.Replace($"data-nav=\"{page}\"", $"data-nav=\"{page}\" aria-current=\"page\"", StringComparison.Ordinal);

    private static string SiteStylesheetLink(string? siteStylesheet, string root) =>
        siteStylesheet is null ? "" : $"<link rel=\"stylesheet\" href=\"{root}assets/{SiteStylesheet}\">";

    /// <summary>The default template, stylesheet or script shipped with OnRecord, for a site to copy and change.</summary>
    public static async Task<string> ReadDefaultTemplateAsync(string name)
    {
        var resource = typeof(StaticSiteBuilder).Assembly.GetManifestResourceStream($"OnRecord.Infrastructure.Site.Templates.{name}")
            ?? throw new ArgumentException($"There is no default template named '{name}'.", nameof(name));
        await using (resource)
        {
            using var reader = new StreamReader(resource, Encoding.UTF8);
            return await reader.ReadToEndAsync();
        }
    }

    private static string Days(int days) => days == 1 ? "1 day" : days.ToString(System.Globalization.CultureInfo.InvariantCulture) + " days";

    private static string Encode(string text) => System.Text.Encodings.Web.HtmlEncoder.Create(System.Text.Unicode.UnicodeRanges.All).Encode(text);

    private static bool IsSameOrInside(string path, string folder)
    {
        var relative = Path.GetRelativePath(folder, path);
        return relative == "."
            || (relative != ".."
                && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                && !relative.StartsWith("../", StringComparison.Ordinal)
                && !Path.IsPathRooted(relative));
    }
}
