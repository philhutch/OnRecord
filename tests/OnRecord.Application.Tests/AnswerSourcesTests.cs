using OnRecord.Application.Chat;
using OnRecord.Application.Queries;
using OnRecord.Application.Tools;
using OnRecord.Domain.Knowledge;

namespace OnRecord.Application.Tests;

/// <summary>The resume roles and projects returned with an answer as its sources.</summary>
public class AnswerSourcesTests
{
    private readonly FakeGuard _guard = new();
    private readonly FakeLog _log = new();
    private readonly ChatOptions _options = new();

    private Task<ChatAnswer> Ask(string question, params ChatModelReply[] replies) =>
        Ask(RecordQueriesTests.Knowledge(), question, replies);

    private Task<ChatAnswer> Ask(KnowledgeBase knowledge, string question, params ChatModelReply[] replies)
    {
        var chat = new AnswerVisitorQuestion(
            new ScriptedModel(replies), new RecordToolbox(new RecordQueries(knowledge), knowledge), _guard, _log, knowledge, _options);
        return chat.AskAsync(new VisitorQuestion(question, null, "client-1"));
    }

    private static (ChatSourceKind, string, string) Shape(ChatSource s) => (s.Kind, s.Title, s.Anchor);

    [Fact]
    public async Task Cites_the_project_a_skill_answer_names()
    {
        var answer = await Ask(
            "Has Jordan worked with Azure SQL?",
            ScriptedModel.CheckAnd("Has Jordan worked with Azure SQL?", "find_evidence", new { skill = "Azure SQL" }),
            ScriptedModel.Say("Yes. Jordan used Azure SQL in the order platform migration.\n>> What did the migration involve?"));

        var source = Assert.Single(answer.Sources);
        Assert.Equal((ChatSourceKind.Project, "Order platform migration", "project-migration"), Shape(source));
    }

    [Fact]
    public async Task Leaves_out_listed_projects_the_answer_does_not_name()
    {
        // find_evidence on C# returns all three projects; the answer talks about one.
        var answer = await Ask(
            "Has Jordan used C#?",
            ScriptedModel.CheckAnd("Has Jordan used C#?", "find_evidence", new { skill = "C#" }),
            ScriptedModel.Say("Yes. Most recently on the tenant platform."));

        Assert.Equal(["project-platform"], answer.Sources.Select(s => s.Anchor));
    }

    [Fact]
    public async Task Cites_a_project_looked_up_on_its_own_even_when_the_answer_rewords_it()
    {
        var answer = await Ask(
            "What was the migration?",
            ScriptedModel.CheckAnd("What was the migration?", "get_project", new { idOrTitle = "migration" }),
            ScriptedModel.Say("Jordan moved the orders database to the cloud over six months."));

        Assert.Equal(["project-migration"], answer.Sources.Select(s => s.Anchor));
    }

    [Fact]
    public async Task Cites_roles_by_employer_in_the_order_the_answer_names_them()
    {
        var answer = await Ask(
            "Where has Jordan worked?",
            ScriptedModel.CheckAnd("Where has Jordan worked?", "list_experience", new { }),
            ScriptedModel.Say("Jordan was a developer at Fabrikam, then joined Contoso as a senior developer."));

        Assert.Equal(
            [
                (ChatSourceKind.Role, "Developer, Fabrikam, Inc.", "role-fabrikam"),
                (ChatSourceKind.Role, "Senior Developer, Contoso Ltd.", "role-contoso"),
            ],
            answer.Sources.Select(Shape));
    }

    [Fact]
    public async Task Needs_the_job_title_when_several_roles_share_an_employer()
    {
        // A promotion: two roles at Contoso. The employer alone doesn't say which one, so only the named title counts.
        var knowledge = RecordQueriesTests.Knowledge();
        knowledge = knowledge with
        {
            Roles = [.. knowledge.Roles, new Role("contoso-lead", "Contoso Ltd.", "Technical Lead", new MonthYear(2024, 6), null, null, "Leads.", [])],
        };
        Task<ChatAnswer> Say(string text) => Ask(
            knowledge,
            "Where has Jordan worked?",
            ScriptedModel.CheckAnd("Where has Jordan worked?", "list_experience", new { }),
            ScriptedModel.Say(text));

        var vague = await Say("Jordan has worked at Contoso since 2018.");
        var named = await Say("Jordan joined Contoso as a Senior Developer and was promoted to Technical Lead.");

        Assert.Empty(vague.Sources);
        Assert.Equal(["role-contoso", "role-contoso-lead"], named.Sources.Select(s => s.Anchor));
    }

    [Fact]
    public async Task A_job_title_inside_a_longer_one_does_not_name_its_role()
    {
        var knowledge = RecordQueriesTests.Knowledge();
        knowledge = knowledge with
        {
            Roles = [.. knowledge.Roles, new Role("contoso-dev", "Contoso Ltd.", "Developer", new MonthYear(2016, 1), new MonthYear(2018, 3), null, "Code.", [])],
        };
        Task<ChatAnswer> Say(string text) => Ask(
            knowledge,
            "Where does Jordan work?",
            ScriptedModel.CheckAnd("Where does Jordan work?", "list_experience", new { }),
            ScriptedModel.Say(text));

        var senior = await Say("Jordan is a Senior Developer at Contoso.");
        var both = await Say("Jordan joined Contoso as a Developer and is now a Senior Developer.");

        Assert.Equal(["role-contoso"], senior.Sources.Select(s => s.Anchor));
        Assert.Equal(["role-contoso-dev", "role-contoso"], both.Sources.Select(s => s.Anchor));
    }

    [Fact]
    public async Task Cites_a_role_from_the_overview_without_a_highlighted_project()
    {
        // The overview highlights only the migration (at Contoso), but its role history lists Fabrikam too.
        var knowledge = RecordQueriesTests.Knowledge();
        knowledge = knowledge with { Profile = knowledge.Profile with { Highlights = ["migration"] } };

        var answer = await Ask(
            knowledge,
            "Give me an overview",
            ScriptedModel.CheckAnd("Give me an overview", "get_overview", new { }),
            ScriptedModel.Say("Jordan was a Developer at Fabrikam before moving on."));

        Assert.Equal(["role-fabrikam"], answer.Sources.Select(s => s.Anchor));
    }

    [Fact]
    public async Task A_whole_title_wins_over_a_partial_match_on_the_same_words()
    {
        _options.MaxSources = 1;
        var knowledge = RecordQueriesTests.Knowledge();
        knowledge = knowledge with
        {
            Projects = knowledge.Projects.Select(p => p.Id == "platform" ? p with { Title = "Order platform redesign" } : p).ToList(),
        };

        var answer = await Ask(
            knowledge,
            "What has Jordan worked on?",
            ScriptedModel.CheckAnd("What has Jordan worked on?", "list_experience", new { }),
            ScriptedModel.Say("Jordan worked on the Order platform migration."));

        Assert.Equal(["project-migration"], answer.Sources.Select(s => s.Anchor));
    }

    [Theory]
    [InlineData("Jordan worked on the Order platform migration.", new[] { "project-migration" })]
    [InlineData("Jordan built the Order platform, then led the Order platform migration.", new[] { "project-platform", "project-migration" })]
    public async Task A_title_inside_a_longer_title_names_only_the_longer_one(string text, string[] expected)
    {
        _options.MaxSources = expected.Length;
        var knowledge = RecordQueriesTests.Knowledge();
        knowledge = knowledge with
        {
            Projects = knowledge.Projects.Select(p => p.Id == "platform" ? p with { Title = "Order platform" } : p).ToList(),
        };

        var answer = await Ask(
            knowledge,
            "What has Jordan worked on?",
            ScriptedModel.CheckAnd("What has Jordan worked on?", "list_experience", new { }),
            ScriptedModel.Say(text));

        Assert.Equal(expected, answer.Sources.Select(s => s.Anchor));
    }

    /// <summary>The usual record, with two storefront projects: one on tenant access and one on API protection.</summary>
    private static KnowledgeBase Storefronts()
    {
        var knowledge = RecordQueriesTests.Knowledge();
        Project Storefront(string id, string title, string summary) =>
            knowledge.Projects[0] with { Id = id, RoleId = "contoso", Title = title, Summary = summary, Story = "", Skills = ["C#"] };
        return knowledge with
        {
            Roles = [.. knowledge.Roles.Select(r => r.Id == "contoso" ? r with { ProjectIds = [.. r.ProjectIds, "tenants", "edge"] } : r)],
            Projects =
            [
                .. knowledge.Projects,
                Storefront("tenants", "Multi-tenant storefront access layer", "Moved single-customer deployments onto a shared backend with strict data boundaries."),
                Storefront("edge", "Public API edge protection", "Guards storefront endpoints against scraper bursts and runaway partner scripts."),
            ],
        };
    }

    private Task<ChatAnswer> AskAboutStorefronts(string answer) => Ask(
        Storefronts(),
        "What has Jordan worked on?",
        ScriptedModel.CheckAnd("What has Jordan worked on?", "list_experience", new { }),
        ScriptedModel.Say(answer));

    [Theory]
    [InlineData("Built a public API edge protection layer that guards storefront endpoints against scraper bursts and runaway partner scripts.")]
    [InlineData("Jordan protected the public API from scraper bursts at the edge. Another layer kept storefront endpoints up.")]
    [InlineData("Jordan built public API edge protection for the storefront. Access: a separate topic.")]
    [InlineData("Jordan built Public API edge protection. This layer protects the storefront.")] // a sentence with nothing but title words
    [InlineData("Jordan built Public API edge protection for the storefront, and a layer of rate limiting guarded endpoints.")] // a comma between them
    public async Task Leaves_out_a_project_whose_title_words_only_turn_up_apart(string text)
    {
        var answer = await AskAboutStorefronts(text);

        Assert.Equal(["project-edge"], answer.Sources.Select(s => s.Anchor));
    }

    [Theory]
    [InlineData("Jordan built the access layer for the storefront.")] // side by side, with only minor words between
    [InlineData("Jordan built the storefront's access.")]
    [InlineData("Jordan built the **storefront**\u2019s access.")]
    [InlineData("Jordan built the storefront **access** layer.")] // the bold marks aren't words
    [InlineData("Jordan built the _access_ **for** the `storefront`.")]
    [InlineData("Jordan moved single-customer storefront deployments onto a shared multi-tenant backend.")] // apart, in a sentence about it
    public async Task Cites_a_listed_project_the_answer_names_in_its_own_words(string text)
    {
        var answer = await AskAboutStorefronts(text);

        Assert.Equal(["project-tenants"], answer.Sources.Select(s => s.Anchor));
    }

    [Fact]
    public async Task Orders_a_reworded_project_by_the_sentence_that_describes_it()
    {
        // "storefront" is in the first sentence too, but that one is about the other project.
        var answer = await AskAboutStorefronts(
            "- Storefront endpoints got public API edge protection against scraper bursts.\n- Jordan moved single-customer deployments onto a shared multi-tenant backend with strict data boundaries.");

        Assert.Equal(["project-edge", "project-tenants"], answer.Sources.Select(s => s.Anchor));
    }

    [Theory]
    [InlineData("scraper bursts and runaway partner scripts, and a storefront access layer that moved")] // title words side by side
    [InlineData("scraper bursts, and moved storefront customers from")] // title words apart
    public async Task A_project_named_later_in_the_sentence_that_describes_it_stays_later(string middle)
    {
        _options.MaxSources = 1;

        var answer = await AskAboutStorefronts(
            $"Jordan built Public API edge protection that guards endpoints against {middle} single-customer deployments onto a shared multi-tenant backend with strict data boundaries.");

        Assert.Equal(["project-edge"], answer.Sources.Select(s => s.Anchor));
    }

    [Theory]
    [InlineData("storefront deployments onto a shared multi-tenant backend.", "")]
    [InlineData("storefront deployments onto a shared multi-tenant backend.", " The storefront access layer enforced strict data boundaries.")]
    [InlineData("deployments onto a shared backend with strict data boundaries.", " The storefront access layer enforced strict data boundaries.")] // no title word at first
    public async Task A_project_described_first_stays_first_when_it_is_named_again(string first, string ending)
    {
        _options.MaxSources = 1;

        var answer = await AskAboutStorefronts(
            $"Jordan moved single-customer {first} Jordan also built Public API edge protection.{ending}");

        Assert.Equal(["project-tenants"], answer.Sources.Select(s => s.Anchor));
    }

    [Fact]
    public async Task Leaves_out_a_role_when_one_of_its_projects_is_cited()
    {
        var answer = await Ask(
            "Where has Jordan used Azure SQL?",
            ScriptedModel.CheckAnd("Where has Jordan used Azure SQL?", "find_evidence", new { skill = "Azure SQL" }),
            ScriptedModel.Say("At Contoso, in the order platform migration."));

        Assert.Equal(["project-migration"], answer.Sources.Select(s => s.Anchor));
    }

    [Fact]
    public async Task Stops_at_the_source_limit()
    {
        _options.MaxSources = 1;

        var answer = await Ask(
            "Has Jordan used C#?",
            ScriptedModel.CheckAnd("Has Jordan used C#?", "find_evidence", new { skill = "C#" }),
            ScriptedModel.Say("Yes: the Reporting API, the order platform migration and the tenant platform."));

        Assert.Equal(["project-reports"], answer.Sources.Select(s => s.Anchor));
    }

    [Fact]
    public async Task Has_none_when_sources_are_turned_off()
    {
        _options.MaxSources = 0;

        var answer = await Ask(
            "Has Jordan worked with Azure SQL?",
            ScriptedModel.CheckAnd("Has Jordan worked with Azure SQL?", "find_evidence", new { skill = "Azure SQL" }),
            ScriptedModel.Say("Yes, in the order platform migration."));

        Assert.Empty(answer.Sources);
    }

    [Fact]
    public async Task Has_none_for_lookups_without_a_resume_section()
    {
        var answer = await Ask(
            "Who is Jordan?",
            ScriptedModel.CheckAnd("Who is Jordan?", "get_profile", new { }),
            ScriptedModel.Say("Jordan Sample is a senior backend developer in Seattle."));

        Assert.Empty(answer.Sources);
    }

    [Fact]
    public async Task Has_none_for_an_approved_faq_reply()
    {
        var answer = await Ask(
            "Is Jordan open to relocating?",
            ScriptedModel.Calls(("check", "check_question", new { question = "Is Jordan open to relocating?", visitorLanguage = "en" }), ("lookup", "list_experience", new { })),
            ScriptedModel.Say("Jordan prefers hybrid work in the Seattle area."));

        Assert.Equal(ChatOutcome.Answered, answer.Outcome);
        Assert.Empty(answer.Sources);
    }

    [Fact]
    public async Task Has_none_when_the_answer_is_not_backed()
    {
        // No check_question call, so the evidence check turns the answer into "not on record".
        var answer = await Ask(
            "Has Jordan worked with Azure SQL?",
            ScriptedModel.Call("lookup", "find_evidence", new { skill = "Azure SQL" }),
            ScriptedModel.Say("Yes, in the order platform migration."));

        Assert.Equal("Not on record.", answer.Answer);
        Assert.Empty(answer.Sources);
    }

    [Fact]
    public async Task Has_none_for_small_talk()
    {
        var answer = await Ask("Hi");

        Assert.Equal(ChatOutcome.SmallTalk, answer.Outcome);
        Assert.Empty(answer.Sources);
    }

    [Fact]
    public async Task Ignores_a_project_lookup_that_found_nothing()
    {
        var answer = await Ask(
            "Tell me about the Kubernetes rollout",
            ScriptedModel.CheckAnd("Tell me about the Kubernetes rollout", "get_project", new { idOrTitle = "Kubernetes rollout" }),
            ScriptedModel.Say("Not on record."));

        Assert.Empty(answer.Sources);
    }

    [Fact]
    public void Anchors_match_the_resume_page()
    {
        Assert.Equal("project-migration", new ChatSource(ChatSourceKind.Project, "migration", "Order platform migration").Anchor);
        Assert.Equal("role-contoso", new ChatSource(ChatSourceKind.Role, "contoso", "Senior Developer, Contoso Ltd.").Anchor);
        Assert.Equal("role-contoso", RecordAnchors.Role("contoso"));
    }
}
