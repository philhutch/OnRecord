using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;
using OnRecord.Application.Queries;
using OnRecord.Application.Tools;
using OnRecord.Domain.Knowledge;

namespace OnRecord.Infrastructure.Site;

/// <summary>
/// Turns a knowledge base into the static parts of a site: the resume page body, the overview card as plain HTML, and
/// the overview data as JSON. Everything comes from <see cref="RecordQueries"/>, so the pages say exactly what the chat
/// and MCP server say. The markup is plain and semantic, with classes and <c>data-</c> attributes for styling and no
/// inline styles, so a site restyles it with CSS alone.
/// </summary>
public sealed class SiteRenderer
{
    /// <summary>Encodes markup-significant characters only, so names and accented letters stay readable in the source.</summary>
    private static readonly HtmlEncoder Html = HtmlEncoder.Create(UnicodeRanges.All);

    private static readonly JsonSerializerOptions OverviewJsonOptions = new(RecordJson.Options) { WriteIndented = true };

    private readonly RecordQueries _queries;
    private readonly Dictionary<string, Project> _projectsById;
    private readonly Dictionary<string, Role> _rolesById;
    private readonly Profile _profile;
    private readonly string _contentLangAttrs;

    public SiteRenderer(KnowledgeBase knowledge)
    {
        ArgumentNullException.ThrowIfNull(knowledge);
        _queries = new RecordQueries(knowledge);
        _projectsById = knowledge.Projects.ToDictionary(p => p.Id, StringComparer.Ordinal);
        _rolesById = knowledge.Roles.ToDictionary(r => r.Id, StringComparer.Ordinal);
        _profile = knowledge.Profile;
        var lang = LanguageTags.TryNormalize(_profile.Language, out var normalized) ? normalized : LanguageTags.Default;
        _contentLangAttrs = LanguageTags.SameLanguageAndScript(lang, LanguageTags.Default)
            ? ""
            : LanguageTags.IsRightToLeft(lang)
                ? $" lang=\"{E(lang)}\" dir=\"rtl\""
                : $" lang=\"{E(lang)}\"";
    }

    /// <summary>The overview from the <c>get_overview</c> lookup, as indented JSON for a front end to fetch.</summary>
    public string RenderOverviewJson() => JsonSerializer.Serialize(_queries.GetOverview(), OverviewJsonOptions) + "\n";

    /// <summary>
    /// The overview card as an HTML fragment, for the landing page to show without JavaScript or a running server.
    /// <paramref name="root"/> is the path from the page showing it to the site root, such as "" or "../".
    /// </summary>
    public string RenderOverviewCard(string root = "")
    {
        var overview = _queries.GetOverview();
        var html = new StringBuilder();
        html.Append("<article class=\"onrecord-overview\" data-overview aria-label=\"Overview of ").Append(E(overview.Name)).Append("\">\n");
        html.Append("  <header class=\"onrecord-overview-header\">\n");
        AppendPhoto(html, "    ", overview.Photo, root);
        html.Append("    <div>\n");
        html.Append("      <h2 data-field=\"name\">").Append(E(overview.Name)).Append("</h2>\n");
        html.Append("      <p data-field=\"headline\"").Append(_contentLangAttrs).Append('>').Append(E(overview.Headline)).Append("</p>\n");
        html.Append("      <p class=\"onrecord-meta\"").Append(_contentLangAttrs).Append('>');
        html.Append("<span data-field=\"location\">").Append(E(overview.Location)).Append("</span> ");
        html.Append("<span data-field=\"workSetup\">").Append(E(overview.WorkSetup)).Append("</span> ");
        html.Append("<span data-field=\"availability\">").Append(E(overview.Availability)).Append("</span></p>\n");
        html.Append("    </div>\n");
        html.Append("  </header>\n");
        html.Append("  <p data-field=\"summary\"").Append(_contentLangAttrs).Append('>').Append(E(overview.Summary)).Append("</p>\n");

        if (overview.Highlights.Count > 0)
        {
            html.Append("  <ul class=\"onrecord-highlights\" data-field=\"highlights\" aria-label=\"Highlights\">\n");
            foreach (var project in overview.Highlights)
            {
                html.Append("    <li data-project=\"").Append(E(project.Id)).Append('"').Append(_contentLangAttrs).Append('>');
                html.Append("<a href=\"").Append(E(root)).Append("resume/#").Append(E(RecordAnchors.Project(project.Id))).Append("\">").Append(E(project.Title)).Append("</a> ");
                html.Append("<span class=\"onrecord-employer\">").Append(E(project.Employer)).Append("</span> ");
                html.Append("<span class=\"onrecord-summary\">").Append(E(project.Summary)).Append("</span></li>\n");
            }

            html.Append("  </ul>\n");
        }

        if (overview.CoreSkills.Count > 0)
        {
            html.Append("  <section data-field=\"coreSkills\">\n");
            html.Append("    <h3>Core skills</h3>\n");
            AppendList(html, "    ", "onrecord-skill-list", overview.CoreSkills.Select(E), _contentLangAttrs);
            html.Append("  </section>\n");
        }

        var experience = _queries.ListExperience();
        if (experience.Count > 0)
        {
            html.Append("  <section data-field=\"roles\">\n");
            html.Append("    <h3>Experience</h3>\n");
            AppendList(
                html,
                "    ",
                "onrecord-role-list",
                experience.Select(r =>
                    $"<span class=\"onrecord-title\">{E(r.Title)}</span>, <span class=\"onrecord-employer\">{E(r.Employer)}</span>, "
                    + $"<span class=\"onrecord-period\">{E(YearSpan(_rolesById[r.RoleId].Start, _rolesById[r.RoleId].End))}</span>"),
                _contentLangAttrs);
            html.Append("  </section>\n");
        }

        html.Append("  <p class=\"onrecord-provenance\">Built straight from ").Append(E(overview.Name))
            .Append("'s knowledge folder, not written by AI. Last updated <time datetime=\"")
            .Append(overview.LastUpdated.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).Append("\">")
            .Append(E(LongDate(overview.LastUpdated))).Append("</time>.</p>\n");
        html.Append("</article>\n");
        return html.ToString();
    }

    /// <summary>
    /// The main content of the resume page: header, summary, experience with each role's projects, skills and education.
    /// Roles and projects get stable anchors (<c>#role-{id}</c>, <c>#project-{id}</c>) that chat answers can link to.
    /// </summary>
    public string RenderResumeContent(string root) => RenderResumeHeader(root) + "\n\n" + RenderResumeBody();

    /// <summary>The top of the resume: photo, name, headline, location and contact details.</summary>
    public string RenderResumeHeader(string root)
    {
        var profile = _queries.GetProfile();
        var html = new StringBuilder();

        html.Append("<header class=\"resume-header\">\n");
        AppendPhoto(html, "  ", profile.Photo, root);
        html.Append("  <div>\n");
        html.Append("    <h1 data-field=\"name\">").Append(E(profile.Name)).Append("</h1>\n");
        html.Append("    <p class=\"resume-headline\" data-field=\"headline\"").Append(_contentLangAttrs).Append('>').Append(E(profile.Headline)).Append("</p>\n");
        html.Append("    <p class=\"onrecord-meta\"").Append(_contentLangAttrs).Append('>');
        html.Append("<span data-field=\"location\">").Append(E(profile.Location)).Append("</span> ");
        html.Append("<span data-field=\"workSetup\">").Append(E(profile.WorkPreferences.WorkSetup)).Append("</span> ");
        html.Append("<span data-field=\"availability\">").Append(E(profile.WorkPreferences.Availability)).Append("</span></p>\n");
        html.Append("    <p class=\"resume-contact\" data-field=\"contact\">");
        html.Append("<a href=\"mailto:").Append(E(profile.Contact.Email)).Append("\">").Append(E(profile.Contact.Email)).Append("</a>");
        foreach (var link in profile.Links.Where(l => l.Url.Scheme is "https" or "http"))
        {
            html.Append(" <a href=\"").Append(E(link.Url.AbsoluteUri)).Append("\">").Append(E(link.Label)).Append("</a>");
        }

        html.Append("</p>\n");
        if (!string.IsNullOrWhiteSpace(profile.Contact.Note))
        {
            html.Append("    <p class=\"resume-contact-note\" data-field=\"contactNote\"").Append(_contentLangAttrs).Append('>').Append(E(profile.Contact.Note)).Append("</p>\n");
        }

        html.Append("  </div>\n");
        html.Append("</header>");
        return html.ToString();
    }

    /// <summary>The resume under its header: summary, experience, skills and education.</summary>
    public string RenderResumeBody()
    {
        var profile = _queries.GetProfile();
        var html = new StringBuilder();

        html.Append("<section class=\"resume-section\" aria-labelledby=\"summary\">\n");
        html.Append("  <h2 id=\"summary\">Summary</h2>\n");
        html.Append("  <p").Append(_contentLangAttrs).Append('>').Append(E(profile.Summary)).Append("</p>\n");
        if (profile.WorkPreferences.TargetRoles.Count > 0)
        {
            var rolesText = string.Join(", ", profile.WorkPreferences.TargetRoles.Select(E));
            html.Append("  <p class=\"resume-target-roles\" data-field=\"targetRoles\">Looking for: ");
            if (_contentLangAttrs.Length > 0)
            {
                html.Append("<span").Append(_contentLangAttrs).Append('>').Append(rolesText).Append("</span>");
            }
            else
            {
                html.Append(rolesText);
            }

            html.Append("</p>\n");
        }

        html.Append("</section>\n\n");

        AppendExperience(html);
        AppendSkills(html);
        AppendEducation(html);

        html.Append("<p class=\"onrecord-provenance\">Built straight from ").Append(E(profile.Name))
            .Append("'s knowledge folder. Last updated <time datetime=\"")
            .Append(profile.LastUpdated.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).Append("\">")
            .Append(E(LongDate(profile.LastUpdated))).Append("</time>.</p>\n");
        return html.ToString();
    }

    private void AppendExperience(StringBuilder html)
    {
        var experience = _queries.ListExperience();
        if (experience.Count == 0)
        {
            return;
        }

        html.Append("<section class=\"resume-section\" aria-labelledby=\"experience\">\n");
        html.Append("  <h2 id=\"experience\">Experience</h2>\n");
        foreach (var entry in experience)
        {
            var role = _rolesById[entry.RoleId];
            html.Append("  <article class=\"resume-role\" id=\"").Append(E(RecordAnchors.Role(entry.RoleId))).Append("\">\n");
            html.Append("    <h3").Append(_contentLangAttrs).Append("><span class=\"resume-title\">").Append(E(entry.Title)).Append("</span> <span class=\"resume-employer\">")
                .Append(E(entry.Employer)).Append("</span></h3>\n");
            html.Append("    <p class=\"resume-when\"><span class=\"resume-period\">").Append(E(MonthSpan(role.Start, role.End))).Append("</span>");
            if (!string.IsNullOrWhiteSpace(entry.Location))
            {
                html.Append(" <span class=\"resume-location\"").Append(_contentLangAttrs).Append('>').Append(E(entry.Location)).Append("</span>");
            }

            html.Append("</p>\n");
            html.Append("    <p").Append(_contentLangAttrs).Append('>').Append(E(entry.Summary)).Append("</p>\n");

            if (entry.Projects.Count > 0)
            {
                html.Append("    <ul class=\"resume-projects\">\n");
                foreach (var summary in entry.Projects)
                {
                    var project = _projectsById[summary.Id];
                    html.Append("      <li class=\"resume-project\" id=\"").Append(E(RecordAnchors.Project(project.Id))).Append("\">\n");
                    html.Append("        <h4").Append(_contentLangAttrs).Append('>').Append(E(project.Title)).Append("</h4>\n");
                    if (project.Start is { } start)
                    {
                        html.Append("        <p class=\"resume-period\">").Append(E(MonthSpan(start, project.End))).Append("</p>\n");
                    }

                    html.Append("        <p").Append(_contentLangAttrs).Append('>').Append(E(project.Summary)).Append("</p>\n");
                    if (project.Skills.Count > 0)
                    {
                        var skillsText = string.Join(", ", project.Skills.Select(s => E(s.Trim())));
                        html.Append("        <p class=\"resume-project-skills\"><span class=\"resume-label\">Skills:</span> ");
                        if (_contentLangAttrs.Length > 0)
                        {
                            html.Append("<span").Append(_contentLangAttrs).Append('>').Append(skillsText).Append("</span>");
                        }
                        else
                        {
                            html.Append(skillsText);
                        }

                        html.Append("</p>\n");
                    }

                    html.Append("      </li>\n");
                }

                html.Append("    </ul>\n");
            }

            html.Append("  </article>\n");
        }

        html.Append("</section>\n\n");
    }

    private void AppendSkills(StringBuilder html)
    {
        var categories = _queries.ListSkills();
        if (categories.Count == 0)
        {
            return;
        }

        html.Append("<section class=\"resume-section\" aria-labelledby=\"skills\">\n");
        html.Append("  <h2 id=\"skills\">Skills</h2>\n");
        html.Append("  <dl class=\"resume-skills\"").Append(_contentLangAttrs).Append(">\n");
        foreach (var category in categories)
        {
            html.Append("    <dt>").Append(E(category.Category)).Append("</dt>\n");
            html.Append("    <dd>").Append(string.Join(", ", category.Skills.Select(SkillHtml))).Append("</dd>\n");
        }

        html.Append("  </dl>\n");
        html.Append("</section>\n\n");

        // A skill's note is a caveat the reader should see with it, such as how deep the experience goes.
        static string SkillHtml(SkillListing skill) =>
            string.IsNullOrWhiteSpace(skill.Note)
                ? E(skill.Name)
                : $"{E(skill.Name)} <span class=\"resume-skill-note\">({E(skill.Note.Trim().TrimEnd('.'))})</span>";
    }

    private void AppendEducation(StringBuilder html)
    {
        var education = _queries.ListEducation();
        if (education.Count == 0)
        {
            return;
        }

        html.Append("<section class=\"resume-section\" aria-labelledby=\"education\">\n");
        html.Append("  <h2 id=\"education\">Education</h2>\n");
        html.Append("  <ul class=\"resume-education\"").Append(_contentLangAttrs).Append(">\n");
        foreach (var entry in education)
        {
            html.Append("    <li><span class=\"resume-credential\">").Append(E(entry.Credential)).Append("</span>, ")
                .Append("<span class=\"resume-institution\">").Append(E(entry.Institution)).Append("</span>");
            if (entry.Year is { } year)
            {
                html.Append(", <span class=\"resume-period\">").Append(year.ToString(CultureInfo.InvariantCulture)).Append("</span>");
            }

            html.Append("</li>\n");
        }

        html.Append("  </ul>\n");
        html.Append("</section>\n");
    }

    private static void AppendPhoto(StringBuilder html, string indent, ProfilePhoto? photo, string root)
    {
        if (photo is null)
        {
            return;
        }

        html.Append(indent).Append("<img class=\"onrecord-photo\" src=\"").Append(E(root + PhotoUrl(photo)))
            .Append("\" alt=\"").Append(E(photo.Alt)).Append("\" width=\"96\" height=\"96\">\n");
    }

    private static void AppendList(StringBuilder html, string indent, string cssClass, IEnumerable<string> itemsHtml, string extraAttrs = "")
    {
        html.Append(indent).Append("<ul class=\"").Append(cssClass).Append('"').Append(extraAttrs).Append('>');
        foreach (var item in itemsHtml)
        {
            html.Append("<li>").Append(item).Append("</li>");
        }

        html.Append("</ul>\n");
    }

    /// <summary>The profile photo as an <c>img</c> element, or an empty string when the record has none.</summary>
    public string RenderPhoto(string root)
    {
        var html = new StringBuilder();
        AppendPhoto(html, "", _profile.Photo, root);
        return html.ToString().TrimEnd('\n');
    }

    /// <summary>The profile's web links (http and https only) as <c>a</c> elements, one per line.</summary>
    public string RenderProfileLinks(string indent = "") =>
        string.Join(
            "\n",
            _profile.Links
                .Where(l => l.Url.Scheme is "https" or "http")
                .Select(l => $"{indent}<a href=\"{E(l.Url.AbsoluteUri)}\" data-profile-link>{E(l.Label)}</a>"));

    /// <summary>The photo's URL relative to the site root: the same path it has in the knowledge folder, each part escaped.</summary>
    public static string PhotoUrl(ProfilePhoto photo) =>
        string.Join('/', photo.Path.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries).Select(Uri.EscapeDataString));

    /// <summary>"Apr 2018 – present", for the resume page.</summary>
    public static string MonthSpan(MonthYear start, MonthYear? end) =>
        $"{MonthName(start)} – {(end is { } finish ? MonthName(finish) : "present")}";

    /// <summary>"2018 – present", or "2015 – 2018", for the overview card's one-line role history.</summary>
    public static string YearSpan(MonthYear start, MonthYear? end) =>
        end is { } finish
            ? finish.Year == start.Year ? start.Year.ToString(CultureInfo.InvariantCulture) : $"{start.Year} – {finish.Year}"
            : $"{start.Year} – present";

    private static string MonthName(MonthYear value) =>
        new DateOnly(value.Year, value.Month, 1).ToString("MMM yyyy", CultureInfo.InvariantCulture);

    private static string LongDate(DateOnly date) => date.ToString("d MMMM yyyy", CultureInfo.InvariantCulture);

    private static string E(string text) => Html.Encode(text);
}
