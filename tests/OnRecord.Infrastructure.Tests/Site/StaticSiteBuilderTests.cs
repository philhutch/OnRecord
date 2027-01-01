using System.Text.Json;
using OnRecord.Infrastructure.Knowledge;
using OnRecord.Infrastructure.Site;

namespace OnRecord.Infrastructure.Tests.Site;

public sealed class StaticSiteBuilderTests : IDisposable
{
    private static readonly string Example = Path.Combine(AppContext.BaseDirectory, "examples", "jordan-sample");
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "onrecord-site-tests-" + Guid.NewGuid().ToString("N"));

    private string Out => Path.Combine(_scratch, "out");

    [Fact]
    public async Task Builds_the_example_person()
    {
        var written = await new StaticSiteBuilder(Example, Out).BuildAsync();

        Assert.Equal(
            ["index.html", "resume/index.html", "overview.json", "overview.html", "assets/onrecord.css", "assets/chat.js", "assets/resume.js", "images/jordan-placeholder.png"],
            written);
        foreach (var file in written)
        {
            Assert.True(File.Exists(Path.Combine(Out, file)), file);
        }

        Assert.Equal(
            await File.ReadAllBytesAsync(Path.Combine(Example, "images", "jordan-placeholder.png")),
            await File.ReadAllBytesAsync(Path.Combine(Out, "images", "jordan-placeholder.png")));
    }

    [Fact]
    public async Task Resume_page_holds_the_record_with_stable_anchors_and_no_leftover_placeholders()
    {
        await new StaticSiteBuilder(Example, Out).BuildAsync();
        var page = await File.ReadAllTextAsync(Path.Combine(Out, "resume", "index.html"));

        Assert.StartsWith("<!DOCTYPE html>", page);
        Assert.Contains("<meta name=\"color-scheme\" content=\"light dark\">", page);
        Assert.Contains("<title>Jordan Sample: Resume</title>", page);
        Assert.Contains("<h1 data-field=\"name\">Jordan Sample</h1>", page);
        Assert.Contains("href=\"../assets/onrecord.css\"", page);
        Assert.Contains("src=\"../images/jordan-placeholder.png\"", page);
        Assert.Contains("id=\"role-contoso\"", page);
        Assert.Contains("id=\"project-order-platform-migration\"", page);
        Assert.Contains("Apr 2018 – present", page);
        Assert.Contains("Jun 2015 – Mar 2018", page);
        Assert.Contains("Kubernetes <span class=\"resume-skill-note\">(Used occasionally; no project on record)</span>", page);
        Assert.Contains("B.Sc. Computer Science", page);
        Assert.Contains("href=\"mailto:jordan@example.com\"", page);
        Assert.Contains("<time datetime=\"2026-11-27\">27 November 2026</time>", page);
        Assert.DoesNotContain("{{", page);
        Assert.DoesNotContain("style=", page);

        // Roles come newest first, and each project sits under its own role.
        Assert.True(page.IndexOf("role-contoso", StringComparison.Ordinal) < page.IndexOf("role-fabrikam", StringComparison.Ordinal));
        Assert.True(page.IndexOf("role-fabrikam", StringComparison.Ordinal) < page.IndexOf("project-reporting-api", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Resume_page_does_not_include_project_stories()
    {
        await new StaticSiteBuilder(Example, Out).BuildAsync();
        var page = await File.ReadAllTextAsync(Path.Combine(Out, "resume", "index.html"));

        // Stories stay in the chat; the page shows each project's summary.
        Assert.DoesNotContain("## What", page);
    }

    [Fact]
    public async Task Overview_json_matches_the_overview_lookup()
    {
        await new StaticSiteBuilder(Example, Out).BuildAsync();
        using var json = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(Out, "overview.json")));
        var root = json.RootElement;

        Assert.Equal("Jordan Sample", root.GetProperty("name").GetString());
        Assert.Equal("images/jordan-placeholder.png", root.GetProperty("photo").GetProperty("path").GetString());
        Assert.Equal(
            ["order-platform-migration", "tenant-authorization"],
            root.GetProperty("highlights").EnumerateArray().Select(h => h.GetProperty("id").GetString()));
        Assert.Equal("2026-11-27", root.GetProperty("lastUpdated").GetString());
    }

    [Fact]
    public async Task Landing_page_holds_the_chat_hooks_and_the_overview_card()
    {
        await new StaticSiteBuilder(Example, Out).BuildAsync();
        var page = await File.ReadAllTextAsync(Path.Combine(Out, "index.html"));

        Assert.StartsWith("<!DOCTYPE html>", page);
        Assert.Contains("<meta name=\"color-scheme\" content=\"light dark\">", page);
        Assert.Contains("<title>Jordan Sample: Senior Backend Developer (.NET, Azure)</title>", page);
        Assert.Contains("<h1>Jordan Sample</h1>", page);
        Assert.Contains("data-api-base=\"\" data-chat-days=\"7\" data-related-work=\"off\" data-name=\"Jordan Sample\" data-resume-url=\"./resume/\"", page);
        Assert.Contains("placeholder=\"Ask in any language about Jordan Sample's experience, or paste a job requirement\"", page);
        Assert.Contains("maxlength=\"1000\"", page);
        Assert.Contains("<a href=\"./resume/\" data-nav=\"resume\">Resume</a>", page);
        Assert.Contains("<a href=\"https://www.linkedin.com/in/jordan-sample-example\" data-profile-link>LinkedIn</a>", page);
        Assert.Contains("href=\"mailto:jordan@example.com\" data-contact", page);
        Assert.Contains("<img class=\"onrecord-photo\" src=\"images/jordan-placeholder.png\"", page);
        Assert.Contains("kept for 90 days", page);
        Assert.Contains("stays in this browser for 7 days", page);
        Assert.Contains("data-action=\"overview\"", page);
        Assert.Contains("data-action=\"job-match\"", page);

        // The overview card is in the page, for search engines and visitors without JavaScript.
        var overview = page.IndexOf("data-static-overview", StringComparison.Ordinal);
        Assert.True(overview > 0);
        Assert.Contains("<article class=\"onrecord-overview\" data-overview", page[overview..]);
        Assert.Contains("href=\"resume/#project-order-platform-migration\"", page);

        // Strict Content Security Policy friendly: no inline styles or scripts.
        Assert.DoesNotContain("{{", page);
        Assert.DoesNotContain("style=", page);
        Assert.DoesNotContain("<script>", page);
        Assert.Contains("<script src=\"./assets/chat.js\"></script>", page);
    }

    [Fact]
    public async Task Landing_page_holds_the_paste_box_and_the_wording_of_a_match()
    {
        await new StaticSiteBuilder(Example, Out).BuildAsync();
        var page = await File.ReadAllTextAsync(Path.Combine(Out, "index.html"));

        // The limit isn't a maxlength, because browsers cut a longer paste without saying so.
        var box = page[page.IndexOf("<textarea id=\"onrecord-posting\"", StringComparison.Ordinal)..];
        box = box[..box.IndexOf("</textarea>", StringComparison.Ordinal)];
        Assert.Contains("data-max-length=\"8000\"", box);
        Assert.DoesNotContain("maxlength", box);

        foreach (var name in new[] { "posting", "match", "match-row" })
        {
            Assert.Contains($"<template data-template=\"{name}\">", page);
        }

        // The build fills in the person. The script fills in what is in single braces, for each posting.
        Assert.Contains("Match Jordan Sample to my job posting: {title}", page);
        Assert.Contains("data-ask='The posting asks for \"{line}\". Does Jordan Sample have that?'", page);
        Assert.Contains("href=\"mailto:jordan@example.com\" data-contact>Contact Jordan Sample about this role</a>", page);
    }

    [Fact]
    public async Task Chat_settings_are_written_into_the_landing_page()
    {
        var settings = new SiteSettings { ApiBase = "https://api.example.com", ChatDays = 0, LogDays = 1, MaxQuestionLength = 500, MaxPostingLength = 9000, RelatedWork = true };

        await new StaticSiteBuilder(Example, Out, settings: settings).BuildAsync();
        var page = await File.ReadAllTextAsync(Path.Combine(Out, "index.html"));

        Assert.Contains("data-api-base=\"https://api.example.com\" data-chat-days=\"0\" data-related-work=\"on\"", page);
        Assert.Contains("maxlength=\"500\"", page);
        Assert.Contains("data-max-length=\"9000\"", page);
        Assert.Contains("What you type is kept for 1 day,", page);
        Assert.Contains("The posting is kept for 1 day,", page);
        Assert.Contains("Your chat stays in this browser until you close this tab.", page);
        Assert.Contains("It stays in this browser, with the result, until you close this tab.", page);
    }

    [Fact]
    public async Task Without_an_mcp_address_no_page_mentions_mcp()
    {
        var templates = Path.Combine(_scratch, "templates");
        Directory.CreateDirectory(Path.Combine(templates, "pages"));
        await File.WriteAllTextAsync(Path.Combine(templates, "pages", "about.html"), "<main>About</main>{{connect}}");

        await new StaticSiteBuilder(Example, Out, templates).BuildAsync();

        foreach (var page in new[] { "index.html", "resume/index.html", "about/index.html" })
        {
            var html = await File.ReadAllTextAsync(Path.Combine(Out, page));
            Assert.DoesNotContain("<dialog", html);
            Assert.DoesNotContain("data-connect-open", html);
        }
    }

    [Fact]
    public async Task The_mcp_guide_is_on_every_page_with_the_sites_address()
    {
        var templates = Path.Combine(_scratch, "templates");
        Directory.CreateDirectory(Path.Combine(templates, "pages"));
        await File.WriteAllTextAsync(Path.Combine(templates, "pages", "about.html"), "<main>About</main>{{connect}}");

        await new StaticSiteBuilder(Example, Out, templates, new SiteSettings { McpUrl = "https://mcp.example.com:8443/mcp" }).BuildAsync();

        foreach (var page in new[] { "index.html", "resume/index.html", "about/index.html" })
        {
            var html = await File.ReadAllTextAsync(Path.Combine(Out, page));
            Assert.Contains("Ask about Jordan Sample from your own AI tool.", html);
            Assert.Contains("<code data-copy-text>https://mcp.example.com:8443/mcp</code>", html);
            Assert.Contains("--transport http mcp-example-com-8443 https://mcp.example.com:8443/mcp</code>", html);
            Assert.DoesNotContain("{{", html);
            Assert.DoesNotContain("style=", html);

            // What a visitor copies for a settings file is valid JSON.
            var start = html.IndexOf("<code data-copy-text>{", StringComparison.Ordinal) + "<code data-copy-text>".Length;
            using var json = JsonDocument.Parse(html[start..html.IndexOf("</code>", start, StringComparison.Ordinal)]);
            Assert.Equal(
                "https://mcp.example.com:8443/mcp",
                json.RootElement.GetProperty("mcpServers").GetProperty("mcp-example-com-8443").GetProperty("url").GetString());
        }
    }

    [Fact]
    public async Task A_site_can_replace_the_mcp_guide()
    {
        var templates = Path.Combine(_scratch, "templates");
        Directory.CreateDirectory(templates);
        await File.WriteAllTextAsync(Path.Combine(templates, "connect.html"), "<footer>{{name}}, {{email}}: {{mcpName}} at {{mcpUrl}}</footer>");

        await new StaticSiteBuilder(Example, Out, templates, new SiteSettings { McpUrl = "http://localhost:5080/mcp" }).BuildAsync();

        Assert.Contains(
            "<footer>Jordan Sample, jordan@example.com: localhost-5080 at http://localhost:5080/mcp</footer>",
            await File.ReadAllTextAsync(Path.Combine(Out, "index.html")));
    }

    [Theory]
    [InlineData("mcp.example.com/mcp")]
    [InlineData("/mcp")]
    [InlineData("//mcp.example.com/mcp")]
    [InlineData("ftp://mcp.example.com/mcp")]
    [InlineData("https://user@mcp.example.com/mcp")]
    [InlineData("https://mcp.example.com/mcp?key=1")]
    [InlineData("https://mcp.example.com/mcp#part")]
    [InlineData("https://mcp.example.com/mcp;echo")]
    [InlineData("https://mcp.example.com/$(echo)")]
    [InlineData("https://mcp.example.com/my mcp")]
    [InlineData("https://mcp.example.com/mcp\n")]
    public async Task A_bad_mcp_address_fails_before_anything_is_written(string mcpUrl)
    {
        var error = await Assert.ThrowsAsync<SiteBuildException>(
            () => new StaticSiteBuilder(Example, Out, settings: new SiteSettings { McpUrl = mcpUrl }).BuildAsync());

        Assert.Contains("MCP address", error.Message);
        Assert.False(Directory.Exists(Out));
    }

    [Theory]
    [InlineData("api.example.com")]
    [InlineData("//api.example.com")]
    [InlineData("ftp://api.example.com")]
    [InlineData("https://api.example.com/?key=1")]
    [InlineData("javascript:alert(1)")]
    [InlineData("/api?key=1")]
    [InlineData("/api#frag")]
    [InlineData("/my api")]
    [InlineData("https://api.example.com/#frag")]
    public async Task A_bad_api_base_fails_before_anything_is_written(string apiBase)
    {
        var error = await Assert.ThrowsAsync<SiteBuildException>(
            () => new StaticSiteBuilder(Example, Out, settings: new SiteSettings { ApiBase = apiBase }).BuildAsync());

        Assert.Contains("API base", error.Message);
        Assert.False(Directory.Exists(Out));
    }

    [Theory]
    [InlineData("")]
    [InlineData("/api")]
    [InlineData("http://localhost:5081")]
    [InlineData("https://api.example.com/v1/")]
    public void Good_api_bases_pass(string apiBase) => new SiteSettings { ApiBase = apiBase }.Validate();

    [Theory]
    [InlineData(-1, 90, 1000, 8000)]
    [InlineData(366, 90, 1000, 8000)]
    [InlineData(7, 0, 1000, 8000)]
    [InlineData(7, 90, 0, 8000)]
    [InlineData(7, 90, 1000, 0)]
    [InlineData(7, 90, 1000, 100_001)]
    public void Out_of_range_settings_are_refused(int chatDays, int logDays, int maxLength, int maxPosting) =>
        Assert.Throws<SiteBuildException>(() => new SiteSettings
        {
            ChatDays = chatDays,
            LogDays = logDays,
            MaxQuestionLength = maxLength,
            MaxPostingLength = maxPosting,
        }.Validate());

    [Fact]
    public async Task Resume_page_loads_the_theme_script_before_paint()
    {
        await new StaticSiteBuilder(Example, Out).BuildAsync();
        var page = await File.ReadAllTextAsync(Path.Combine(Out, "resume", "index.html"));

        Assert.Contains("<script src=\"../assets/chat.js\"></script>", page);
        Assert.Contains("data-theme-toggle", page);
    }

    [Fact]
    public async Task Overview_card_links_highlights_to_the_resume_page()
    {
        await new StaticSiteBuilder(Example, Out).BuildAsync();
        var card = await File.ReadAllTextAsync(Path.Combine(Out, "overview.html"));

        Assert.StartsWith("<article class=\"onrecord-overview\" data-overview", card);
        Assert.Contains("href=\"resume/#project-order-platform-migration\"", card);
        Assert.Contains("src=\"images/jordan-placeholder.png\"", card);
        Assert.Contains("<span data-field=\"availability\">Available within two weeks</span>", card);
        Assert.Contains("2018 – present", card);
        Assert.DoesNotContain("reporting-api", card);
    }

    [Fact]
    public async Task Text_from_the_knowledge_folder_is_html_encoded()
    {
        var folder = CopyExample();
        var profile = Path.Combine(folder, "profile.yaml");
        await File.WriteAllTextAsync(profile, (await File.ReadAllTextAsync(profile))
            .Replace("headline: Senior Backend Developer (.NET, Azure)", "headline: \"<script>alert(1)</script> & \\\"more\\\"\"", StringComparison.Ordinal));

        await new StaticSiteBuilder(folder, Out).BuildAsync();
        var page = await File.ReadAllTextAsync(Path.Combine(Out, "resume", "index.html"));
        var card = await File.ReadAllTextAsync(Path.Combine(Out, "overview.html"));

        var landing = await File.ReadAllTextAsync(Path.Combine(Out, "index.html"));
        foreach (var html in new[] { page, card, landing })
        {
            Assert.DoesNotContain("<script>alert", html);
            Assert.Contains("&lt;script&gt;alert(1)&lt;/script&gt; &amp; &quot;more&quot;", html);
        }
    }

    [Fact]
    public async Task A_site_template_replaces_the_default_by_name()
    {
        var templates = Directory.CreateDirectory(Path.Combine(_scratch, "templates")).FullName;
        await File.WriteAllTextAsync(Path.Combine(templates, "resume.html"), "<html><title>{{ name }}</title><body>{{content}}</body></html>");
        await File.WriteAllTextAsync(Path.Combine(templates, "onrecord.css"), ":root { --onrecord-accent: rebeccapurple; }");

        await new StaticSiteBuilder(Example, Out, templates).BuildAsync();

        var page = await File.ReadAllTextAsync(Path.Combine(Out, "resume", "index.html"));
        Assert.StartsWith("<html><title>Jordan Sample</title><body><header class=\"resume-header\">", page);
        Assert.Equal(":root { --onrecord-accent: rebeccapurple; }", await File.ReadAllTextAsync(Path.Combine(Out, "assets", "onrecord.css")));

        // A template the site didn't override keeps the default.
        Assert.Equal(await StaticSiteBuilder.ReadDefaultTemplateAsync("resume.js"), await File.ReadAllTextAsync(Path.Combine(Out, "assets", "resume.js")));
    }

    [Fact]
    public async Task A_site_stylesheet_is_written_and_linked_after_the_default()
    {
        var templates = Directory.CreateDirectory(Path.Combine(_scratch, "templates")).FullName;
        await File.WriteAllTextAsync(Path.Combine(templates, "site.css"), "[data-field=\"availability\"] { display: none; }");

        var written = await new StaticSiteBuilder(Example, Out, templates).BuildAsync();

        Assert.Contains("assets/site.css", written);
        Assert.Equal("[data-field=\"availability\"] { display: none; }", await File.ReadAllTextAsync(Path.Combine(Out, "assets", "site.css")));

        var landing = await File.ReadAllTextAsync(Path.Combine(Out, "index.html"));
        var resume = await File.ReadAllTextAsync(Path.Combine(Out, "resume", "index.html"));
        Assert.Contains("<link rel=\"stylesheet\" href=\"./assets/site.css\">", landing);
        Assert.Contains("<link rel=\"stylesheet\" href=\"../assets/site.css\">", resume);
        Assert.Contains("<link rel=\"stylesheet\" href=\"./assets/onrecord.css\">", landing);
        Assert.Contains("<link rel=\"stylesheet\" href=\"../assets/onrecord.css\">", resume);
        Assert.True(landing.IndexOf("assets/onrecord.css", StringComparison.Ordinal) < landing.IndexOf("assets/site.css", StringComparison.Ordinal));
        Assert.True(resume.IndexOf("assets/onrecord.css", StringComparison.Ordinal) < resume.IndexOf("assets/site.css", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Without_a_site_stylesheet_nothing_links_one()
    {
        var written = await new StaticSiteBuilder(Example, Out).BuildAsync();

        Assert.DoesNotContain("assets/site.css", written);
        Assert.DoesNotContain("site.css", await File.ReadAllTextAsync(Path.Combine(Out, "index.html")));
        Assert.DoesNotContain("site.css", await File.ReadAllTextAsync(Path.Combine(Out, "resume", "index.html")));
    }

    [Fact]
    public async Task An_extra_page_is_written_to_its_own_folder_with_the_shared_placeholders()
    {
        var templates = Directory.CreateDirectory(Path.Combine(_scratch, "templates")).FullName;
        var pages = Directory.CreateDirectory(Path.Combine(templates, "pages")).FullName;
        await File.WriteAllTextAsync(Path.Combine(templates, "site.css"), "body { }");
        await File.WriteAllTextAsync(
            Path.Combine(pages, "about.html"),
            "<title>About {{name}}</title>{{siteStylesheet}}<a href=\"{{root}}\">Chat</a> {{headline}} {{location}} {{email}} {{profileLinks}} {{lastUpdated}}");

        var written = await new StaticSiteBuilder(Example, Out, templates).BuildAsync();

        Assert.Contains("about/index.html", written);
        var page = await File.ReadAllTextAsync(Path.Combine(Out, "about", "index.html"));
        Assert.StartsWith("<title>About Jordan Sample</title><link rel=\"stylesheet\" href=\"../assets/site.css\"><a href=\"../\">Chat</a>", page);
        Assert.Contains("jordan@example.com", page);
        Assert.Contains("27 November 2026", page);
        Assert.DoesNotContain("{{", page);
    }

    [Fact]
    public async Task Every_page_has_the_shared_bar_with_its_own_link_marked()
    {
        var templates = Directory.CreateDirectory(Path.Combine(_scratch, "templates")).FullName;
        var pages = Directory.CreateDirectory(Path.Combine(templates, "pages")).FullName;
        await File.WriteAllTextAsync(
            Path.Combine(templates, "header.html"),
            "<header><a href=\"{{root}}\">{{name}}</a> <a href=\"{{root}}\" data-nav=\"index\">Home</a> <a href=\"{{root}}chat/\" data-nav=\"chat\">Chat</a> "
            + "<a href=\"{{root}}resume/\" data-nav=\"resume\">Resume</a> <a href=\"{{root}}about-me/\" data-nav=\"about-me\">About</a> "
            + "{{profileLinks}} <a href=\"mailto:{{email}}\">Contact</a></header>\n");
        await File.WriteAllTextAsync(Path.Combine(pages, "about-me.html"), "<body>{{header}}</body>");
        await File.WriteAllTextAsync(Path.Combine(pages, "chat.html"), "<body>{{header}}</body>");
        await File.WriteAllTextAsync(Path.Combine(pages, "plain.html"), "<body>No bar</body>");

        var written = await new StaticSiteBuilder(Example, Out, templates).BuildAsync();

        Assert.DoesNotContain("header.html", written);
        foreach (var (file, root, current) in new[]
        {
            ("index.html", "./", "index"),
            ("resume/index.html", "../", "resume"),
            ("about-me/index.html", "../", "about-me"),
            ("chat/index.html", "../", "chat"),
        })
        {
            var page = await File.ReadAllTextAsync(Path.Combine(Out, file));
            Assert.Contains($"<header><a href=\"{root}\">Jordan Sample</a> ", page);
            Assert.Contains($"<a href=\"{root}resume/\" data-nav=\"resume\"", page);
            Assert.Contains($"<a href=\"{root}about-me/\" data-nav=\"about-me\"", page);
            Assert.Contains("data-profile-link>LinkedIn</a>", page);
            Assert.Contains("<a href=\"mailto:jordan@example.com\">Contact</a></header>", page);
            Assert.Equal(1, page.Split("aria-current").Length - 1);
            Assert.Contains($"data-nav=\"{current}\" aria-current=\"page\"", page);
            Assert.DoesNotContain("{{", page);
        }

        // A page without the placeholder still builds.
        Assert.Equal("<body>No bar</body>", await File.ReadAllTextAsync(Path.Combine(Out, "plain", "index.html")));
    }

    [Fact]
    public async Task An_unknown_placeholder_in_the_bar_names_its_template()
    {
        var templates = Directory.CreateDirectory(Path.Combine(_scratch, "templates")).FullName;
        await File.WriteAllTextAsync(Path.Combine(templates, "header.html"), "<header>{{nmae}}</header>");

        var error = await Assert.ThrowsAsync<SiteBuildException>(() => new StaticSiteBuilder(Example, Out, templates).BuildAsync());

        Assert.Contains("header.html", error.Message);
        Assert.False(Directory.Exists(Out));
    }

    [Theory]
    [InlineData("About.html")]
    [InlineData("my page.html")]
    [InlineData("-about.html")]
    [InlineData("resume.html")]
    [InlineData("assets.html")]
    [InlineData("index.html")]
    [InlineData("about.htm")]
    public async Task A_bad_extra_page_name_fails_before_anything_is_written(string fileName)
    {
        var pages = Directory.CreateDirectory(Path.Combine(_scratch, "templates", "pages")).FullName;
        await File.WriteAllTextAsync(Path.Combine(pages, fileName), "<p>Hi</p>");

        await Assert.ThrowsAsync<SiteBuildException>(() => new StaticSiteBuilder(Example, Out, Path.Combine(_scratch, "templates")).BuildAsync());
        Assert.False(Directory.Exists(Out));
    }

    [Fact]
    public async Task An_extra_page_with_an_unknown_placeholder_names_the_page()
    {
        var pages = Directory.CreateDirectory(Path.Combine(_scratch, "templates", "pages")).FullName;
        await File.WriteAllTextAsync(Path.Combine(pages, "about.html"), "{{content}}");

        var error = await Assert.ThrowsAsync<SiteBuildException>(() => new StaticSiteBuilder(Example, Out, Path.Combine(_scratch, "templates")).BuildAsync());

        Assert.Contains("pages/about.html", error.Message);
        Assert.False(Directory.Exists(Out));
    }

    [Fact]
    public async Task An_unknown_placeholder_fails_before_anything_is_written()
    {
        var templates = Directory.CreateDirectory(Path.Combine(_scratch, "templates")).FullName;
        await File.WriteAllTextAsync(Path.Combine(templates, "resume.html"), "<title>{{nmae}}</title>{{content}}");

        var error = await Assert.ThrowsAsync<SiteBuildException>(() => new StaticSiteBuilder(Example, Out, templates).BuildAsync());

        Assert.Contains("{{nmae}}", error.Message);
        Assert.False(Directory.Exists(Out));
    }

    [Fact]
    public async Task An_invalid_knowledge_folder_fails_before_anything_is_written()
    {
        var folder = CopyExample();
        File.Delete(Path.Combine(folder, "profile.yaml"));

        await Assert.ThrowsAsync<KnowledgeLoadException>(() => new StaticSiteBuilder(folder, Out).BuildAsync());
        Assert.False(Directory.Exists(Out));
    }

    [Fact]
    public async Task Output_inside_the_knowledge_folder_is_refused()
    {
        var folder = CopyExample();

        await Assert.ThrowsAsync<SiteBuildException>(() => new StaticSiteBuilder(folder, Path.Combine(folder, "site")).BuildAsync());
        await Assert.ThrowsAsync<SiteBuildException>(() => new StaticSiteBuilder(folder, folder).BuildAsync());
    }

    [Fact]
    public async Task Without_a_photo_the_pages_leave_it_out()
    {
        var folder = CopyExample();
        var profile = Path.Combine(folder, "profile.yaml");
        var lines = (await File.ReadAllLinesAsync(profile))
            .Where(l => !l.StartsWith("photo:", StringComparison.Ordinal) && !l.StartsWith("  path: images", StringComparison.Ordinal) && !l.StartsWith("  alt: Placeholder", StringComparison.Ordinal));
        await File.WriteAllLinesAsync(profile, lines);

        var written = await new StaticSiteBuilder(folder, Out).BuildAsync();

        Assert.DoesNotContain(written, f => f.StartsWith("images/", StringComparison.Ordinal));
        Assert.DoesNotContain("<img", await File.ReadAllTextAsync(Path.Combine(Out, "resume", "index.html")));
        Assert.DoesNotContain("<img", await File.ReadAllTextAsync(Path.Combine(Out, "overview.html")));
    }

    [Theory]
    [InlineData(2018, 4, null, null, "2018 – present")]
    [InlineData(2015, 6, 2018, 3, "2015 – 2018")]
    [InlineData(2021, 1, 2021, 9, "2021")]
    public void Year_span_for_the_overview_card(int startYear, int startMonth, int? endYear, int? endMonth, string expected)
    {
        var end = endYear is { } y ? new Domain.Knowledge.MonthYear(y, endMonth!.Value) : (Domain.Knowledge.MonthYear?)null;
        Assert.Equal(expected, SiteRenderer.YearSpan(new Domain.Knowledge.MonthYear(startYear, startMonth), end));
    }

    [Fact]
    public void Photo_url_escapes_each_part_of_the_path()
    {
        Assert.Equal("images/my%20photo.png", SiteRenderer.PhotoUrl(new Domain.Knowledge.ProfilePhoto("images/my photo.png", "Me")));
    }

    [Fact]
    public async Task Non_english_records_mark_record_content_with_lang_and_dir_without_changing_english_chrome()
    {
        var englishKnowledge = await new FileKnowledgeStore(Example).LoadAsync();
        var englishRenderer = new SiteRenderer(englishKnowledge);
        Assert.DoesNotContain(" lang=\"", englishRenderer.RenderOverviewCard());
        Assert.DoesNotContain(" lang=\"", englishRenderer.RenderResumeContent("../"));

        var frenchFolder = CopyExample();
        var profilePath = Path.Combine(frenchFolder, "profile.yaml");
        await File.WriteAllTextAsync(profilePath, (await File.ReadAllTextAsync(profilePath)).Replace("language: en", "language: fr", StringComparison.Ordinal));
        await new StaticSiteBuilder(frenchFolder, Out).BuildAsync();

        var resume = await File.ReadAllTextAsync(Path.Combine(Out, "resume", "index.html"));
        Assert.Contains("<html lang=\"en\">", resume);
        Assert.Contains("<h2 id=\"experience\">Experience</h2>", resume);
        Assert.Contains("data-field=\"headline\" lang=\"fr\"", resume);
        Assert.Contains("<dl class=\"resume-skills\" lang=\"fr\">", resume);
        Assert.DoesNotContain("dir=\"rtl\"", resume);

        var arabicKnowledge = englishKnowledge with { Profile = englishKnowledge.Profile with { Language = "ar" } };
        var arabicRenderer = new SiteRenderer(arabicKnowledge);
        var arabicOverview = arabicRenderer.RenderOverviewCard();
        Assert.Contains("data-field=\"headline\" lang=\"ar\" dir=\"rtl\"", arabicOverview);
        Assert.Contains("data-field=\"summary\" lang=\"ar\" dir=\"rtl\"", arabicOverview);
        Assert.Contains("<h3>Core skills</h3>", arabicOverview);
    }

    private string CopyExample()
    {
        var target = Path.Combine(_scratch, "knowledge");
        foreach (var file in Directory.EnumerateFiles(Example, "*", SearchOption.AllDirectories))
        {
            var destination = Path.Combine(target, Path.GetRelativePath(Example, file));
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Copy(file, destination);
        }

        return target;
    }

    public void Dispose()
    {
        if (Directory.Exists(_scratch))
        {
            Directory.Delete(_scratch, recursive: true);
        }
    }
}
