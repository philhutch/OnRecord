using System.Diagnostics;
using System.Globalization;
using OnRecord.Application.JobMatch;
using OnRecord.Application.Text;

namespace OnRecord.Application.Tests;

/// <summary>
/// Which lines of a pasted posting are taken for requirements, one layout at a time. Whole postings, and what the page shows for each
/// of their lines, are in examples/postings.
/// </summary>
public class PostingReaderTests
{
    private static readonly string[] SkillsOnRecord = ["C#", ".NET", "Azure SQL", "Kubernetes", "Accessibility"];

    /// <summary>What became of each line: "+" is a requirement, "?" a nice-to-have, and "-" was skipped.</summary>
    private static string Read(string posting)
    {
        var read = PostingReader.Read(posting, text => SkillsOnRecord.Any(s => TermMatcher.ContainsTerm(text, s)));
        return string.Join('\n',
        [
            .. read.Requirements.Select(r => (r.NiceToHave ? "? " : "+ ") + r.Text),
            .. read.Skipped.Select(s => "- " + s),
        ]);
    }

    private static void AssertReads(string posting, params string[] expected) =>
        Assert.Equal(string.Join('\n', expected), Read(posting));

    [Theory]
    [InlineData("Requirements")]
    [InlineData("REQUIREMENTS:")]
    [InlineData("**Requirements: **")]
    [InlineData("## What you'll bring")]
    [InlineData("What you\u2019ll bring")]
    [InlineData("Who you are")]
    [InlineData("Must-haves")]
    [InlineData("Skills & experience")]
    [InlineData("What we're looking for:")]
    [InlineData("What we need to see")]
    [InlineData("Skills and responsibilities")]
    [InlineData("Required and preferred skills")]
    [InlineData("Essential and desirable")]
    [InlineData("Minimum & preferred qualifications")]
    [InlineData("Must have / nice to have")]
    [InlineData("Requirements and nice-to-haves")]
    [InlineData("Person specification")]
    [InlineData("Essential")]
    [InlineData("Your profile.")]
    [InlineData("\U0001F4A1 Requirements")]
    public void The_list_under_a_requirements_heading_counts(string heading) =>
        AssertReads($"Developer\nWe make boxes.\n\n{heading}\n- Kafka\n- Terraform", "+ Kafka", "+ Terraform", "- Developer", "- We make boxes.");

    [Theory]
    [InlineData("Nice to have")]
    [InlineData("Nice-to-haves:")]
    [InlineData("Good to have")]
    [InlineData("Bonus points")]
    [InlineData("Preferred qualifications")]
    [InlineData("Assets")]
    [InlineData("Desirable")]
    [InlineData("What sets you apart")]
    [InlineData("What will set you apart")]
    [InlineData("Nice to have, but not required")]
    [InlineData("Other skills, not required")]
    public void The_list_under_a_nice_to_have_heading_counts_as_that(string heading) =>
        AssertReads($"Requirements\n- Kafka\n\n{heading}\n- Terraform", "+ Kafka", "? Terraform");

    [Theory]
    [InlineData("Skills (nice to have)")]
    [InlineData("Nice to have (or willing to learn)")]
    [InlineData("Other skills (not required)")]
    [InlineData("Other skills (not needed)")]
    [InlineData("Other skills: nice to have")]
    public void It_can_say_so_in_brackets_or_behind_a_colon(string heading) =>
        AssertReads($"Requirements\n- Kafka\n\n{heading}\n- Terraform", "+ Kafka", "? Terraform", $"- {heading}");

    [Theory]
    [InlineData("Nice to have, but not mandatory")]
    [InlineData("Even better if you")]
    [InlineData("It would be great if you have")]
    public void A_nice_to_have_heading_needs_no_bullets_below_it(string heading) =>
        AssertReads($"Requirements\nKafka\n{heading}\nTerraform\nOracle", "+ Kafka", "? Terraform", "? Oracle");

    [Theory]
    [InlineData("Benefits")]
    [InlineData("What we offer:")]
    [InlineData("What we have for you")]
    [InlineData("Employee benefits")]
    [InlineData("Join our team")]
    [InlineData("You will")]
    [InlineData("About us")]
    [InlineData("About Contoso")]
    [InlineData("Why Contoso?")]
    [InlineData("How to apply")]
    [InlineData("Our hiring process")]
    [InlineData("Compensation and bonus")]
    [InlineData("Basic salary and bonus")]
    [InlineData("Location requirements")]
    [InlineData("Technical interview")]
    [InlineData("What you'll do")]
    [InlineData("RESPONSIBILITIES")]
    public void Any_other_known_heading_ends_the_requirements(string heading) =>
        AssertReads($"Requirements\n- Kafka\n\n{heading}\n- A red chair", ["+ Kafka", .. heading is "About Contoso" or "Why Contoso?" ? [$"- {heading}"] : Array.Empty<string>(), "- A red chair"]);

    [Theory]
    [InlineData("The right person will have experience with:", "+")]
    [InlineData("To do well here, you will need:", "+")]
    [InlineData("We'd be extra happy if you have:", "?")]
    [InlineData("It would help if you also know:", "?")]
    [InlineData("With us you will enjoy:", "-")]
    [InlineData("On a daily basis you will:", "-")]
    public void A_line_that_leads_into_a_list_says_what_the_list_is(string line, string kind) =>
        AssertReads($"Must have\n- Kafka\n\n{line}\n- Red chairs", kind == "-"
            ? ["+ Kafka", $"- {line}", "- Red chairs"]
            : ["+ Kafka", $"{kind} Red chairs", $"- {line}"]);

    [Theory]
    [InlineData("You have 5+ years of experience with:", true)]
    [InlineData("You have a degree, and experience with:", true)]
    [InlineData("Your experience with C# goes with one of these:", true)]
    [InlineData("Our tech stack: Kafka, message queues...", true)]
    [InlineData("What we're looking for in 2027:", false)]
    [InlineData("What you need in your first 90 days:", false)]
    [InlineData("You have worked with 3 of these at our 50+ customers:", false)]
    public void Such_a_line_can_ask_for_something_itself(string line, bool counts)
    {
        string[] read = counts ? [$"+ {line}", "+ Red chairs"] : ["+ Red chairs", $"- {line}"];
        AssertReads($"{line}\n- Red chairs", read);
        AssertReads($"Requirements\n- {line}\n  - Red chairs", read);
    }

    [Fact]
    public void A_line_that_says_something_itself_is_no_heading() => AssertReads(
        """
        What you'll bring
        Strong SQL skills
        Great communication skills
        Kafka
        """,
        "+ Strong SQL skills", "+ Great communication skills", "+ Kafka");

    [Theory]
    [InlineData("Travel required", "+")]
    [InlineData("Visa sponsorship not required", "?")]
    [InlineData("Shift work required", "+")]
    [InlineData("Willing to travel", "+")]
    [InlineData("Ability to learn", "+")]
    [InlineData("Must have a licence", "+")]
    [InlineData("You must have your own tools", "+")]
    [InlineData("Must be responsible", "+")]
    [InlineData("Great if you have a licence", "?")]
    [InlineData("We have a great culture", "-")]
    [InlineData("Experience in a similar role", "+")]
    [InlineData("Relevant experience with our tools", "+")]
    [InlineData("Knowledge of our industry", "+")]
    [InlineData("Full stack experience", "+")]
    [InlineData("Project experience", "+")]
    [InlineData("Industry knowledge", "+")]
    [InlineData("Relevant hiring experience", "+")]
    [InlineData("This role requires travel", "+")]
    [InlineData("Own our tech stack", "+")]
    [InlineData("Experience is required", "+")]
    [InlineData("You will use your skills and knowledge to deliver projects for our company and client", "+")]
    [InlineData("Certification is a plus", "?")]
    [InlineData("Relevant certifications would be an asset", "?")]
    [InlineData("Contract position", "-")]
    [InlineData("This is a full-time, permanent role", "-")]
    public void A_line_in_heading_words_can_still_say_something(string line, string kind) =>
        AssertReads($"What you'll bring\nKafka\n{line}\nTerraform", kind == "-"
            ? ["+ Kafka", "+ Terraform", $"- {line}"]
            : ["+ Kafka", $"{kind} {line}", "+ Terraform"]);

    [Theory]
    [InlineData("Accessibility")]
    [InlineData("Accessibility: WCAG 2.2")]
    [InlineData("Accessibility (WCAG 2.2)")]
    [InlineData("Accessibility - required")]
    public void A_heading_word_can_be_a_skill_on_record(string line)
    {
        AssertReads($"What you'll bring\nKafka\n{line}\nTerraform", "+ Kafka", $"+ {line}", "+ Terraform");
        AssertReads($"What you'll bring\n- Kafka\n- {line}:\n- Terraform", "+ Kafka", $"+ {line}:", "+ Terraform");
    }

    [Theory]
    [InlineData("About accessibility\nA ramp at the front door", "- About accessibility", "- A ramp at the front door")]
    [InlineData("Our accessibility policy\nA ramp at the front door", "- Our accessibility policy", "- A ramp at the front door")]
    [InlineData("Accessibility\nPlease tell us how we can help.", "- Accessibility", "- Please tell us how we can help.")]
    [InlineData("\nAccessibility\n- A ramp at the front door", "- Accessibility", "- A ramp at the front door")]
    [InlineData("Accessibility: we can help.\nA ramp at the front door", "- Accessibility: we can help.", "- A ramp at the front door")]
    [InlineData("About Kubernetes\nA ramp at the front door", "- About Kubernetes", "- A ramp at the front door")]
    public void Such_a_word_can_still_be_a_heading(string below, params string[] skipped) =>
        AssertReads($"What you'll bring\nKafka\n{below}", ["+ Kafka", .. skipped]);

    [Theory]
    [InlineData("Required skills (Accessibility)", "+")]
    [InlineData("Required skills: Accessibility", "+")]
    [InlineData("Accessibility requirements", "+")]
    [InlineData("Accessibility (required)", "+")]
    [InlineData("Accessibility: required", "+")]
    [InlineData("Bonus (accessibility)", "?")]
    [InlineData("Bonus: accessibility", "?")]
    [InlineData("Accessibility (nice to have)", "?")]
    public void It_counts_in_any_heading_of_a_list_that_counts(string heading, string kind)
    {
        AssertReads($"{heading}\n- Terraform", $"{kind} {heading}", $"{kind} Terraform");
        AssertReads($"What you'll do\n- Plan releases\n\n{heading}:\n- Terraform", $"{kind} {heading}:", $"{kind} Terraform", "- Plan releases");
    }

    [Theory]
    [InlineData("{0}")]
    [InlineData("{0}\n- Kafka")]
    [InlineData("{0}:\nKafka")]
    [InlineData("Must have\n- Oracle\n\n{0}\n- Kafka")]
    [InlineData("Must have\nOracle\n{0}\nKafka")]
    [InlineData("Must have\n\nOracle\n\n{0}\n\nKafka\n\nBenefits")]
    public void No_heading_takes_a_skill_on_record_away(string posting)
    {
        string[] forms = ["{0} (accessibility)", "{0}: accessibility", "{0} accessibility", "accessibility {0}", "accessibility: {0}", "accessibility ({0})"];
        var lines = PostingPhrases.AllHeadings.Concat(PostingPhrases.Headings.Keys).SelectMany(h => forms.Select(f => string.Format(CultureInfo.InvariantCulture, f, h)));

        Assert.DoesNotContain(lines, l => !Read(string.Format(CultureInfo.InvariantCulture, posting, l)).Contains(l, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("What is required", "+")]
    [InlineData("What you will need to succeed in this role", "+")]
    [InlineData("Need to have", "+")]
    [InlineData("Experience with the following", "+")]
    [InlineData("Skills that are a plus", "?")]
    [InlineData("Would be a plus", "?")]
    [InlineData("Experience with the following would be an asset", "?")]
    [InlineData("This role requires you to have", "+")]
    [InlineData("Education, experience, and licensing requirements", "+")]
    public void A_heading_can_be_worded_as_a_sentence(string heading, string kind) =>
        AssertReads($"Must have\nOracle\n{heading}\nKafka\nTerraform", "+ Oracle", $"{kind} Kafka", $"{kind} Terraform");

    [Theory]
    [InlineData("Required skills (C#, Azure SQL)")]
    [InlineData("Required skills (Kafka, Oracle)")]
    [InlineData("Required skills (kafka, terraform, etc.)")]
    [InlineData("Required skills (any of these: Kafka, Oracle)")]
    [InlineData("Technologies (Kafka, message queues, ...)")]
    [InlineData("Technologies (Kafka, Oracle, and more)")]
    [InlineData("Must have (C#):")]
    [InlineData("Experience (5+ years)")]
    [InlineData("Experience (5+)")]
    [InlineData("Experience (at least one year)")]
    [InlineData("Education (Bachelor's degree)")]
    [InlineData("Education (B.Sc.)")]
    [InlineData("Education (Ph.D. in physics)")]
    [InlineData("Education (BS in physics)")]
    [InlineData("Required skills (Kafka and Oracle)")]
    [InlineData("Requirements (US citizenship, clearance)")]
    [InlineData("Technologies we use (Kafka, Oracle, Python, Java, Go, Rust, React, Angular, Vue, Docker, Linux)")]
    public void A_heading_can_ask_for_something_in_brackets(string heading)
    {
        AssertReads(heading, $"+ {heading}");
        AssertReads($"What you'll do\nPlan releases\n{heading}\nTerraform", $"+ {heading}", "+ Terraform", "- Plan releases");
        AssertReads($"{heading}\n- Terraform\n\nBenefits (dental, pension)\n- Free lunch", $"+ {heading}", "+ Terraform", "- Benefits (dental, pension)", "- Free lunch");
        AssertReads($"{heading}\nDental plan\nFree lunch", $"+ {heading}", "- Dental plan", "- Free lunch");
    }

    [Fact]
    public void Other_kinds_of_headings_can_too()
    {
        AssertReads("Requirements\n- Oracle\n\nNice to have (Kafka, Terraform)", "+ Oracle", "? Nice to have (Kafka, Terraform)");
        AssertReads("• What you bring (C#):\n• Kafka\n• Benefits:\n• Free lunch", "+ What you bring (C#):", "+ Kafka", "- Free lunch");
        AssertReads("What you'll do (first two years)\nBuild order services\nPlan releases", "+ Build order services", "+ Plan releases", "- What you'll do (first two years)");
    }

    [Theory]
    [InlineData("Requirements (please read before applying)")]
    [InlineData("What you'll bring (nobody has all of this, so please apply even if you only have some of it)")]
    [InlineData("Your profile (m/f/d):")]
    [InlineData("Requirements (remote friendly, flexible start)")]
    [InlineData("Requirements (Remote Friendly, Flexible Start)")]
    [InlineData("Requirements (Remote or Seattle)")]
    [InlineData("Requirements (Updated weekly, see below)")]
    [InlineData("Requirements (short and simple)")]
    [InlineData("What You'll Bring (Nobody Has All of This, and That's Fine)")]
    [InlineData("REQUIREMENTS (PLEASE READ ALL, THEN GO ON)")]
    [InlineData("Requirements (ask Dana first, please!)")]
    [InlineData("Requirements (nobody at Contoso has all of this, and that is fine)")]
    [InlineData("Requirements (Hybrid, Seattle)")]
    [InlineData("Requirements (mandatory, non-negotiable)")]
    [InlineData("Requirements (Backend)")]
    [InlineData("Requirements ($120,000 - $150,000)")]
    [InlineData("Requirements ($120,000 - $150,000, depending on years of experience)")]
    [InlineData("Requirements (updated January 5, 2027)")]
    [InlineData("Requirements (travel)")]
    [InlineData("Minimum qualifications (must have)")]
    [InlineData("Requirements: skills and experience")]
    [InlineData("Requirements - travel")]
    public void Any_other_remark_in_brackets_is_among_the_skipped_lines(string heading)
    {
        AssertReads($"What you'll do\nPlan releases\n{heading}\nKafka\nTerraform", "+ Kafka", "+ Terraform", "- Plan releases", $"- {heading}");
        AssertReads($"{heading}\n- Kafka\n- Terraform", "+ Kafka", "+ Terraform", $"- {heading}");
    }

    [Fact]
    public void A_heading_and_a_requirement_can_share_a_line() => AssertReads(
        """
        Developer
        Requirements: 5+ years of C#
        Nice to have: Terraform
        Benefits: dental plan
        Hiring experience: at least one team
        Requirements: travel
        """,
        "+ Requirements: 5+ years of C#", "? Nice to have: Terraform", "+ Hiring experience: at least one team", "+ Requirements: travel", "- Developer", "- Benefits: dental plan");

    [Theory]
    [InlineData("Requirements: Salary $120,000 - $150,000")]
    [InlineData("Requirements: please read this before applying")]
    [InlineData("What you'll bring: nobody has all of this, so please apply anyway")]
    public void What_shares_the_line_has_to_be_a_requirement(string heading)
    {
        AssertReads($"{heading}\n- Kafka\n- Terraform", "+ Kafka", "+ Terraform", $"- {heading}");
        AssertReads($"{heading}\nKafka\nTerraform", "+ Kafka", "+ Terraform", $"- {heading}");
    }

    [Theory]
    [InlineData("Required skills (C#, pension plans)")]
    [InlineData("Requirements: C#, budgets over $250,000")]
    public void A_heading_with_a_skill_counts_whatever_else_it_says(string heading)
    {
        AssertReads($"{heading}\n- Terraform", $"+ {heading}", "+ Terraform");
        AssertReads($"{heading}\nTerraform", $"+ {heading}", "+ Terraform");
    }

    [Theory]
    [InlineData("Our requirements (C#, Azure SQL)")]
    [InlineData("Our tech stack: Kafka")]
    [InlineData("What we use in our tech stack: Kafka")]
    public void Our_requirements_say_nothing_about_the_company(string heading)
    {
        AssertReads($"{heading}\n- Terraform", $"+ {heading}", "+ Terraform");
        AssertReads($"{heading}\nTerraform", $"+ {heading}", "+ Terraform");
        AssertReads("Our projects: order services in C#\nPlan releases", "+ Our projects: order services in C#", "- Plan releases");
    }

    [Theory]
    [InlineData("Experience (5+ years)", "+")]
    [InlineData("Education: a degree", "+")]
    [InlineData("Our tech stack: Terraform", "+")]
    [InlineData("Required skills: accessibility", "+")]
    [InlineData("Languages (English)", "-")]
    [InlineData("Soft skills (communication)", "-")]
    [InlineData("Skills (Backend)", "-")]
    [InlineData("Skills (updated 2026)", "-")]
    public void In_a_list_without_bullets_such_a_line_follows_the_same_rules(string line, string kind)
    {
        string[] below = kind == "+" ? [$"+ {line}", "+ Oracle"] : ["+ Oracle", $"- {line}"];
        AssertReads($"Requirements\nKafka\n{line}\nOracle", ["+ Kafka", .. below]);
        AssertReads($"Requirements\n\nKafka\n\n{line}\n\nOracle\n\nGoodies\n- A bike shed", ["+ Kafka", .. below, "- Goodies", "- A bike shed"]);
    }

    [Fact]
    public void Such_a_line_below_the_bullets_does_not_divide_the_requirements()
    {
        AssertReads("Requirements\n- Kafka\n\nLanguages (English)\n\nGoodies\n- A bike shed", "+ Kafka", "- Languages (English)", "- Goodies", "- A bike shed");
        AssertReads("Requirements\n- Kafka\nEducation: a degree\nClearance: level 2\n\nGoodies\n- A bike shed",
            "+ Kafka", "+ Education: a degree", "+ Clearance: level 2", "- Goodies", "- A bike shed");
        AssertReads("Requirements\n\nEducation: a degree\n\nBackend\n- Kafka\n\nFrontend\n- Accessible forms",
            "+ Education: a degree", "+ Kafka", "+ Accessible forms", "- Backend", "- Frontend");
    }

    [Theory]
    [InlineData("Technical skills\n\nBackend")]
    [InlineData("**Technical skills (by team)**\n\nBackend", "- Technical skills (by team)")]
    [InlineData("Technical skills (by team):\n\nBackend", "- Technical skills (by team):")]
    [InlineData("Technical skills (by team)\nBackend", "- Technical skills (by team)")]
    public void A_heading_below_them_still_does(string headings, params string[] skipped) =>
        AssertReads($"Requirements\n- Kafka\n\n{headings}\n- Oracle\n\nFrontend\n- Accessible forms",
            ["+ Kafka", "+ Oracle", "+ Accessible forms", .. skipped, "- Backend", "- Frontend"]);

    [Theory]
    [InlineData("Must have\nKafka\n\nTechnical skills (in order of importance)\nTerraform")]
    [InlineData("Must have\nKafka\n**Technical skills (in order of importance)**\nTerraform")]
    [InlineData("Must have\n- Kafka\nTechnical skills (in order of importance)\n- Terraform")]
    [InlineData("Must have\n- Kafka\nTechnical skills (in order of importance)\nTerraform")]
    public void Its_place_and_its_form_can_still_make_it_a_heading(string posting) =>
        AssertReads(posting, "+ Kafka", "+ Terraform", "- Technical skills (in order of importance)");

    [Fact]
    public void Brackets_before_or_around_a_colon_change_nothing()
    {
        AssertReads("Requirements (senior level): Kafka\nTerraform\nSalary (USD): 90,000\nOracle", "+ Requirements (senior level): Kafka", "+ Terraform", "+ Oracle", "- Salary (USD): 90,000");
        AssertReads("Requirements (must have: Kafka, Terraform, Oracle)", "+ Requirements (must have: Kafka, Terraform, Oracle)");
    }

    [Theory]
    [InlineData("- ")]
    [InlineData("* ")]
    [InlineData("•")]
    [InlineData("● ")]
    [InlineData("▪ ")]
    [InlineData("◦ ")]
    [InlineData("– ")]
    [InlineData("— ")]
    [InlineData("✓ ")]
    [InlineData("➤ ")]
    [InlineData("· ")]
    [InlineData("\uF0B7\t")]
    [InlineData("o\t")]
    [InlineData("✅ ")]
    [InlineData("\U0001F539")]
    [InlineData("•\n")]
    public void Many_signs_stand_for_a_bullet(string sign) =>
        AssertReads($"Developer\n{sign}Kafka\n{sign}Oracle\n\nWe make boxes.", "+ Kafka", "+ Oracle", "- Developer", "- We make boxes.");

    [Theory]
    [InlineData("1. ", "2. ")]
    [InlineData("1) ", "2) ")]
    [InlineData("(1) ", "(2) ")]
    [InlineData("a) ", "b) ")]
    public void Numbers_and_letters_are_bullets_too(string first, string second) =>
        AssertReads($"Developer\n{first}Kafka\n{second}Oracle\n\nWe make boxes.", "+ Kafka", "+ Oracle", "- Developer", "- We make boxes.");

    [Fact]
    public void Signs_inside_a_line_are_bullets_when_they_start_a_list() => AssertReads(
        """
        Seattle • Hybrid
        Skills: • C# • Kafka • Terraform
        We make boxes.
        """,
        "+ C#", "+ Kafka", "+ Terraform", "- Seattle • Hybrid", "- We make boxes.");

    [Fact]
    public void Marks_and_invisible_characters_are_left_out() => AssertReads(
        "### Requirements\n* **C\u200B#:** 5+ *years*\n*\u2800[Terraform](https://contoso.example/terraform)\n* snake_case and `Kafka`",
        "+ C#: 5+ years", "+ Terraform", "+ snake_case and `Kafka`");

    [Fact]
    public void Lines_that_were_cut_at_a_fixed_width_are_put_back_together() => AssertReads(
        """
        About Contoso
        Contoso makes boxes for small shops. Forty people work here, most of them in
        Chicago, and our customers send twelve million of our boxes a year.

        Qualifications
        • At least five years of professional experience building web applications in
        C#, ASP.NET Core and something for the front end
        • Strong knowledge of relational databases, including query tuning, Azure
        SQL and schema changes on live systems
        • Clear writing
        """,
        "+ At least five years of professional experience building web applications in C#, ASP.NET Core and something for the front end",
        "+ Strong knowledge of relational databases, including query tuning, Azure SQL and schema changes on live systems",
        "+ Clear writing",
        "- About Contoso",
        "- Contoso makes boxes for small shops.",
        "- Forty people work here, most of them in Chicago, and our customers send twelve million of our boxes a year.");

    [Fact]
    public void A_line_that_ends_like_a_cut_one_can_be_whole() => AssertReads(
        """
        What you'll bring
        Experience with software that people depend on
        Kafka
        An eye for detail
        """,
        "+ Experience with software that people depend on", "+ Kafka", "+ An eye for detail");

    [Fact]
    public void Without_a_list_every_sentence_that_asks_for_something_counts() => AssertReads(
        """
        We're hiring a developer for a shop in Chicago. You need 8+ years with .NET. Node.js is only for our tools, e.g. the build.
        A B.Sc. is an asset. Pay is $75 to $85 an hour. The rest is up to you!
        """,
        "+ You need 8+ years with .NET.",
        "? A B.Sc. is an asset.",
        "- We're hiring a developer for a shop in Chicago.",
        "- Node.js is only for our tools, e.g. the build.",
        "- Pay is $75 to $85 an hour.",
        "- The rest is up to you!");

    [Fact]
    public void Without_a_requirements_heading_every_bullet_counts_but_those_about_something_else() => AssertReads(
        """
        Developer

        We build software for schools. You will join a team of six.

        - C# and Kubernetes
        - Kafka
        - Four weeks of vacation

        Benefits
        - Free lunch
        """,
        "+ C# and Kubernetes", "+ Kafka",
        "- Developer", "- We build software for schools.", "- You will join a team of six.", "- Four weeks of vacation", "- Free lunch");

    [Fact]
    public void Requirements_can_be_among_the_duties() => AssertReads(
        """
        What you'll do:
        • Build order services in C#
        • Kafka is a huge plus
        • Take part in sprint planning
        • Must have worked with Kafka
        """,
        "+ Build order services in C#", "? Kafka is a huge plus", "+ Must have worked with Kafka", "- Take part in sprint planning");

    [Theory]
    [InlineData("Plan releases")]
    [InlineData("Other duties as required")]
    [InlineData("Help out in other shops when needed")]
    public void A_posting_that_only_describes_the_work_shows_what_it_describes(string duty) => AssertReads(
        $"""
        Developer

        What you'll do
        - Build order services
        - {duty}

        What we offer
        - Free lunch
        """,
        "+ Build order services", $"+ {duty}", "- Developer", "- Free lunch");

    [Fact]
    public void A_line_above_the_duties_can_name_a_skill() => AssertReads(
        """
        In this role you will use C# every day:
        - Build order services
        - Plan releases
        """,
        "+ In this role you will use C# every day:", "- Build order services", "- Plan releases");

    [Fact]
    public void With_a_requirements_list_the_duties_never_count() => AssertReads(
        """
        What you'll do
        - Build order services in C#
        - Use your experience with Azure SQL

        What you'll bring
        - Kafka
        """,
        "+ Kafka", "- Build order services in C#", "- Use your experience with Azure SQL");

    [Fact]
    public void Under_a_heading_without_bullets_every_line_counts_but_those_about_something_else() => AssertReads(
        """
        What you'll bring
        C# in production
        Location: Seattle
        Notice period: 30 days
        Full-time, permanent
        Terraform
        $90,000 to $110,000 a year
        Clear writing
        Questions? jobs@contoso.example
        Application deadline: 30 January
        Fabrikam will accept applications all year
        Let me know if you're interested!
        Dana
        Technical Recruiter
        Fabrikam
        """,
        "+ C# in production", "+ Terraform", "+ Clear writing", "+ Dana",
        "- Location: Seattle", "- Notice period: 30 days", "- Full-time, permanent", "- $90,000 to $110,000 a year", "- Questions? jobs@contoso.example",
        "- Application deadline: 30 January", "- Fabrikam will accept applications all year", "- Let me know if you're interested!", "- Fabrikam");

    [Fact]
    public void Two_benefits_end_a_list_without_bullets() => AssertReads(
        """
        What you'll bring
        5+ years of C#
        Kafka
        Goodies
        Dental plan
        Free lunch
        A bike shed
        """,
        "+ 5+ years of C#", "+ Kafka", "- Goodies", "- Dental plan", "- Free lunch", "- A bike shed");

    [Fact]
    public void Two_lines_about_the_field_of_work_do_not() => AssertReads(
        """
        What you'll bring
        5+ years of C#
        Health care background
        Pension software
        Kafka
        """,
        "+ 5+ years of C#", "+ Health care background", "+ Pension software", "+ Kafka");

    [Theory]
    [InlineData("Experience with Terraform is a plus.", "?")]
    [InlineData("5 years+ of Terraform", "+")]
    [InlineData("You don't need Terraform, but it helps.", "?")]
    [InlineData("You speak French.", "-")]
    [InlineData("Contoso is an equal opportunity employer.", "-")]
    [InlineData("We value experience of every kind.", "-")]
    [InlineData("The salary for this role is $90,000 to $110,000, depending on experience.", "-")]
    [InlineData("To apply, send your resume and a note about your experience.", "-")]
    [InlineData("We thank you for your interest, but only those with the right experience will be contacted.", "-")]
    [InlineData("Questions about the experience we need? jobs@contoso.example", "-")]
    [InlineData("If you are the one, get in touch!", "-")]
    [InlineData("Let me know if you are the one!", "-")]
    [InlineData("If you are interested, Dana is waiting for you.", "-")]
    [InlineData("https://contoso.example/jobs/12", "-")]
    [InlineData("#LI-Hybrid", "-")]
    public void Below_the_bullets_a_line_has_to_ask_for_something(string line, string kind) =>
        AssertReads($"Requirements\n- Kafka\n\n{line}", "+ Kafka", $"{kind} {line}");

    [Fact]
    public void Every_bullet_under_a_requirements_heading_counts() => AssertReads(
        """
        Requirements
        - Kafka
        - $90,000 to $110,000 a year
        - Based in Seattle
        """,
        "+ Kafka", "+ $90,000 to $110,000 a year", "+ Based in Seattle");

    [Theory]
    [InlineData("90,000 to 110,000")]
    [InlineData("90k - 110k")]
    [InlineData("95,000 USD plus bonus")]
    [InlineData("Up to $120,000, depending on experience")]
    [InlineData("Up to $120,000, depending on your years of experience")]
    [InlineData("C# developer, $120,000")]
    public void An_amount_of_money_is_pay(string line) => AssertReads($"What you'll bring\nKafka\n{line}", "+ Kafka", $"- {line}");

    [Theory]
    [InlineData("Remote-friendly")]
    [InlineData("Flexible start")]
    [InlineData("Read the questions below before applying")]
    [InlineData("Read the questions below before you apply")]
    [InlineData("Please read our blog")]
    [InlineData("Updated 2026")]
    [InlineData("Updated on January 5")]
    [InlineData("Last updated: 5 January 2027")]
    [InlineData("Posted 3 days ago")]
    [InlineData("Posted yesterday")]
    public void A_remark_about_the_set_up_or_how_to_apply_is_skipped_too(string line) => AssertReads($"What you'll bring\nKafka\n{line}", "+ Kafka", $"- {line}");

    [Theory]
    [InlineData("Experience with pension systems")]
    [InlineData("Knowledge of payroll and compensation")]
    [InlineData("Experience managing budgets over $250,000")]
    [InlineData("Systems with 100,000 users")]
    [InlineData("Ready for 10,000 to 100,000 users")]
    [InlineData("Tables that grow to 30,000,000 or more")]
    [InlineData("Tables that grow to 30,000,000")]
    [InlineData("50k+ requests a second")]
    [InlineData("Must have worked in health care")]
    [InlineData("5+ years in health care")]
    [InlineData("Our ideal candidate writes well")]
    public void Words_about_pay_and_the_company_can_be_about_the_work(string line) =>
        AssertReads($"What you'll bring\nKafka\n{line}", "+ Kafka", $"+ {line}");

    [Theory]
    [InlineData("Kafka is a plus")]
    [InlineData("Kafka would be an asset")]
    [InlineData("Ideally, some Kafka")]
    [InlineData("Some Kafka is helpful")]
    [InlineData("Kafka (preferred)")]
    [InlineData("Kafka, but that's not required")]
    [InlineData("Kafka is not strictly required")]
    [InlineData("No experience with Kafka is needed")]
    [InlineData("No B.Sc. required")]
    [InlineData("Kafka is a huge plus")]
    [InlineData("Better if you know Kafka")]
    [InlineData("Bonus points for Kafka")]
    [InlineData("Bonus: Kafka")]
    public void A_line_can_say_that_it_is_a_nice_to_have(string line) =>
        AssertReads($"Requirements\n- Oracle\n- {line}", "+ Oracle", $"? {line}");

    [Theory]
    [InlineData("Kafka is required, preferably in production")]
    [InlineData("Kafka is required, Java is not required")]
    [InlineData("No two days are the same, so flexibility is essential")]
    [InlineData("An asset management system")]
    [InlineData("A bonus calculator in production")]
    [InlineData("Preferences and settings screens")]
    public void Other_lines_under_the_requirements_are_not(string line) =>
        AssertReads($"Requirements\n- Oracle\n- {line}", "+ Oracle", $"+ {line}");

    [Theory]
    [InlineData("C# is required", "+")]
    [InlineData("Must have worked with C#", "+")]
    [InlineData("You must be entitled to work in the US.", "+")]
    [InlineData("You must be available to travel as required.", "+")]
    [InlineData("No weekend work, must travel as required", "+")]
    [InlineData("No Java; C# is required", "+")]
    [InlineData("No Java but C# is required", "+")]
    [InlineData("No shift work and you must have the required licence", "+")]
    [InlineData("C# is required, Kafka is not required", "+")]
    [InlineData("No less than 5 years of Kafka required", "+")]
    [InlineData("Kafka, but that's not mandatory", "?")]
    [InlineData("Kafka isn't strictly required", "?")]
    [InlineData("None of these is required", "?")]
    [InlineData("None of these is a must", "?")]
    [InlineData("No must-haves here", "?")]
    [InlineData("No earlier experience with Kafka is required", "?")]
    [InlineData("No earlier experience with Kafka, Oracle or message queues is required", "?")]
    [InlineData("Some weekend work as required", "?")]
    [InlineData("Weekend work, as may be required", "?")]
    public void Among_the_nice_to_haves_a_line_can_say_that_it_is_required(string line, string kind)
    {
        AssertReads($"Nice to have\n- Oracle\n- {line}", "? Oracle", $"{kind} {line}");
        AssertReads($"Nice to have\n- Oracle\n\n{line}", "? Oracle", $"{kind} {line}");
        AssertReads($"Requirements\n- Any of these is an asset:\n  - Oracle\n  - {line}", "? Oracle", $"{kind} {line}", "- Any of these is an asset:");
    }

    [Theory]
    [InlineData("No sponsorship is available and work authorization is required.", "+")]
    [InlineData("No travel is expected, and C# is required.", "+")]
    [InlineData("No agencies, and Kafka is required", "+")]
    [InlineData("No Java, C# is required", "+")]
    [InlineData("No Java here, C# and Kafka are required", "+")]
    [InlineData("No Java here though C# is required", "+")]
    [InlineData("No beginners because C# is required from day one", "+")]
    [InlineData("No sponsorship is available, a permit or citizenship is required", "+")]
    [InlineData("No experience with Java is fine, and C# is required", "+")]
    [InlineData("No matter the team, C# or Kafka is required", "+")]
    [InlineData("No more than two days of travel are required", "+")]
    [InlineData("No two weeks are the same and a clear head is required", "+")]
    [InlineData("No office so good English is required", "+")]
    [InlineData("There is no dress code while a laptop is required", "+")]
    [InlineData("There is no degree requirement and five years of Kafka are required", "+")]
    [InlineData("None of our teams are remote and a car is required", "+")]
    [InlineData("We do not offer sponsorship and a work permit is required", "+")]
    [InlineData("This is not a remote role and C# is required", "+")]
    [InlineData("You will never work alone and good English is required", "+")]
    [InlineData("Kafka is not only required but loved", "+")]
    [InlineData("Kafka is required as there is no other queue", "+")]
    [InlineData("Kafka is not optional", "+")]
    [InlineData("Kafka is a non-negotiable", "+")]
    [InlineData("No knowledge of accounting and finance is required", "?")]
    [InlineData("No experience with accounting, payroll, and tax is required", "?")]
    [InlineData("No prior experience with the tools of Contoso, Fabrikam, or Northwind is strictly required", "?")]
    [InlineData("No box experience would be required", "?")]
    [InlineData("No degree is needed or required", "?")]
    [InlineData("There is no formal requirement for a degree", "?")]
    [InlineData("There are no formal education requirements", "?")]
    [InlineData("No Kafka experience is expected", "?")]
    [InlineData("Kafka is in no way required", "?")]
    [InlineData("Kafka is neither needed nor a must", "?")]
    [InlineData("Kafka is not an absolute must", "?")]
    [InlineData("Kafka is not a hard requirement", "?")]
    [InlineData("Kafka is not a prerequisite", "?")]
    [InlineData("Kafka is no prerequisite", "?")]
    [InlineData("Kafka is not really necessary", "?")]
    [InlineData("Kafka is not yet required", "?")]
    [InlineData("Kafka will never be required", "?")]
    [InlineData("Not one of these is mandatory", "?")]
    [InlineData("Not every skill below is essential", "?")]
    [InlineData("C# would be great though it is not required", "?")]
    public void A_no_goes_only_for_its_own_clause(string line, string kind)
    {
        AssertReads($"Requirements\n- Oracle\n- {line}", "+ Oracle", $"{kind} {line}");
        AssertReads($"Nice to have\n- Oracle\n- {line}", "? Oracle", $"{kind} {line}");
    }

    [Fact]
    public void One_of_the_sentences_in_a_bullet_is_enough_for_that() =>
        AssertReads("Nice to have\n- Oracle\n- No travel. C# is required.", "? Oracle", "+ No travel. C# is required.");

    [Fact]
    public void A_nice_to_have_line_goes_for_the_list_inside_it() => AssertReads(
        """
        Requirements
        - Oracle
        - Any of these is an asset:
          - Kafka
          - Terraform
        - Clear writing
        """,
        "+ Oracle", "? Kafka", "? Terraform", "+ Clear writing", "- Any of these is an asset:");

    [Fact]
    public void The_requirements_go_on_below_a_list_inside_them()
    {
        AssertReads(
            """
            Requirements
            - Oracle
            - Must have:
              - A permit
            - Travel (rarely):
              - Twice a year
            - Accessibility:
              - Screen readers
            - Kafka
            """,
            "+ Oracle", "+ A permit", "+ Accessibility:", "+ Screen readers", "+ Kafka", "- Must have:", "- Travel (rarely):", "- Twice a year");
        AssertReads(
            """
            - Requirements:
              - Oracle
              - Travel:
                - Twice a year
              - Kafka
            - Benefits:
              - A bike shed
            """,
            "+ Oracle", "+ Kafka", "- Travel:", "- Twice a year", "- A bike shed");
        AssertReads("Requirements\n- Oracle\n- Benefits:\n- A bike shed", "+ Oracle", "- A bike shed");
    }

    [Fact]
    public void So_do_the_nice_to_haves() => AssertReads(
        """
        Nice to have
        - Education:
          - A master's degree
        - Projects:
          - Two or three
        - Kafka
        - Required:
          - A permit
        """,
        "? A master's degree", "? Kafka", "+ A permit", "- Education:", "- Projects:", "- Two or three");

    [Fact]
    public void An_unknown_heading_with_something_else_under_it_ends_the_requirements() => AssertReads(
        """
        Requirements
        - Kafka

        Goodies
        - A bike shed
        - Free lunch
        """,
        "+ Kafka", "- Goodies", "- A bike shed", "- Free lunch");

    [Fact]
    public void Unknown_headings_can_divide_the_requirements() => AssertReads(
        """
        Requirements

        Backend
        - C#
        - Kafka

        Frontend
        - Accessible forms

        Perks
        - Free lunch
        """,
        "+ C#", "+ Kafka", "+ Accessible forms", "- Backend", "- Frontend", "- Free lunch");

    [Fact]
    public void They_need_no_bullets_for_that() => AssertReads(
        """
        Requirements

        Backend

        C#
        Kafka

        Frontend

        Accessible forms
        Red chairs
        """,
        "+ C#", "+ Kafka", "+ Accessible forms", "+ Red chairs", "- Backend", "- Frontend");

    [Theory]
    [InlineData("Benefits")]
    [InlineData("Benefits (for everyone)", "- Benefits (for everyone)")]
    [InlineData("Benefits: a gym", "- Benefits: a gym")]
    [InlineData("Location: Seattle", "- Location: Seattle")]
    [InlineData("**Goodies**", "- Goodies")]
    [InlineData("Goodies:", "- Goodies:")]
    public void The_last_line_above_a_heading_is_none_itself(string heading, params string[] skipped)
    {
        string[] below = [.. skipped, "- Dental plan", "- Free lunch"];
        AssertReads($"Requirements\n\nKafka\n\n{heading}\nDental plan\nFree lunch", ["+ Kafka", .. below]);
        AssertReads($"Requirements\n\nKafka\n\nOracle\n\n{heading}\nDental plan\nFree lunch", ["+ Kafka", "+ Oracle", .. below]);
        AssertReads($"What you'll do\nPlan releases\nRequirements\n\nKafka\n\n{heading}\nDental plan\nFree lunch", ["+ Kafka", "- Plan releases", .. below]);
        AssertReads($"Requirements\nKafka\nOracle\n\nThe nice part\n\n{heading}\nDental plan\nFree lunch", ["+ Kafka", "+ Oracle", "- The nice part", .. below]);
    }

    [Fact]
    public void The_heading_above_them_can_say_something_itself() => AssertReads(
        """
        Requirements (5+ years)

        Backend
        - Kafka

        Frontend
        - Accessible forms
        """,
        "+ Requirements (5+ years)", "+ Kafka", "+ Accessible forms", "- Backend", "- Frontend");

    [Fact]
    public void An_unknown_heading_counts_when_its_list_asks_for_something() => AssertReads(
        """
        The story so far
        We started with one shop.

        Your toolbox
        - 4+ years of C#
        - Kafka or Oracle
        - Experience with message queues

        Our promise
        Contoso is an equal opportunity employer.
        """,
        "+ 4+ years of C#", "+ Kafka or Oracle", "+ Experience with message queues",
        "- The story so far", "- We started with one shop.", "- Our promise", "- Contoso is an equal opportunity employer.");

    [Theory]
    [InlineData("C#\nKafka\nTerraform")]
    [InlineData("- C#\n- Kafka\n- Terraform")]
    [InlineData("C#, Kafka, Terraform")]
    [InlineData("Skills: C#; Kafka; and Terraform")]
    [InlineData("C#, Kafka, Terraform, etc.")]
    [InlineData("C#, Kafka, Terraform and more")]
    [InlineData("C#\r\n\r\nKafka\r\n\r\nTerraform\r\n")]
    public void Only_the_skills_are_a_list_in_any_form(string list) => AssertReads(list, "+ C#", "+ Kafka", "+ Terraform");

    [Fact]
    public void Nice_to_have_skills_on_one_line_are_marked() => AssertReads("Nice to have: C#, Kafka, Terraform", "? C#", "? Kafka", "? Terraform");

    [Theory]
    [InlineData("Benefits: pension, dental, vacation")]
    [InlineData("What we offer: free lunch; a bike shed; and red chairs")]
    [InlineData("About us: boxes, crates, pallets")]
    [InlineData("Location: Seattle, Chicago, Tacoma")]
    public void One_line_about_something_else_is_no_list(string line) => AssertReads(line, $"- {line}");

    [Fact]
    public void A_list_on_one_line_follows_the_rules_of_a_longer_one()
    {
        AssertReads("C#, Kafka (nice to have), dental plan, c#", "+ C#", "? Kafka (nice to have)", "- dental plan");
        AssertReads("Requirements: C#, experience managing budgets over $250,000", "+ Requirements: C#, experience managing budgets over $250,000");
        AssertReads("Requirements: C#, Kafka, experience managing budgets over $250,000", "+ C#", "+ Kafka", "+ experience managing budgets over $250,000");
        AssertReads("C#, message queues (Kafka, RabbitMQ), 10,000 users", "+ C#", "+ message queues (Kafka, RabbitMQ)", "+ 10,000 users");
        AssertReads("Required skills (C#, Kafka, Terraform)", "+ Required skills (C#, Kafka, Terraform)");
        AssertReads("Skills (note: all in production): C#, Kafka, Terraform", "+ C#", "+ Kafka", "+ Terraform", "- Skills (note: all in production):");
        AssertReads("Must know C# and like to work with people, write well, and learn fast", "+ Must know C# and like to work with people, write well, and learn fast");
        AssertReads("pension, dental, vacation", "- pension", "- dental", "- vacation");
        AssertReads("C#, soft skills, responsibility", "+ C#", "+ soft skills", "+ responsibility");
        AssertReads("Responsibilities: order services in C#, sprint planning, releases", "+ order services in C#", "- sprint planning", "- releases");
        AssertReads("Responsibilities: order services, sprint planning, releases", "+ order services", "+ sprint planning", "+ releases");
    }

    [Fact]
    public void A_bare_list_keeps_what_it_cannot_tell_apart() => AssertReads(
        """
        Contoso
        C#
        Kafka
        Questions? jobs@contoso.example
        """,
        "+ Contoso", "+ C#", "+ Kafka", "- Questions? jobs@contoso.example");

    [Theory]
    [InlineData("Contoso makes boxes.", false)]
    [InlineData("Contoso makes boxes. Forty people work here.", false)]
    [InlineData("Contoso makes boxes, crates, and pallets.", false)]
    [InlineData("We need someone with 5 years of Kafka.", true)]
    [InlineData("Terraform", true)]
    public void One_line_is_a_requirement_unless_it_only_tells_something(string text, bool counts) =>
        Assert.Equal(counts, Read(text).StartsWith('+'));

    [Fact]
    public void The_same_line_counts_once() => AssertReads(
        """
        Requirements
        - A degree
        - Kafka

        Minimum qualifications
        - a degree
        """,
        "+ A degree", "+ Kafka");

    [Theory]
    [InlineData("Requirements\n- Kafka\n- Oracle\n\nNice to have\n- kafka")]
    [InlineData("Nice to have\n- Kafka\n\nRequirements\n- kafka\n- Oracle")]
    public void The_same_line_in_both_lists_is_a_requirement(string posting) => AssertReads(posting, "+ Kafka", "+ Oracle");

    [Theory]
    [InlineData("")]
    [InlineData(" \n\t\n ")]
    [InlineData("•\n---\n***\n\U0001F44D")]
    public void Nothing_is_read_from_nothing(string text) => Assert.Equal("", Read(text));

    [Fact]
    public void Blank_lines_around_it_change_nothing() => AssertReads("\n\nContoso\n\nBenefits\nDental plan\n\n", "- Contoso", "- Dental plan");

    [Fact]
    public void Awkward_text_takes_no_longer_than_other_text()
    {
        // Each of these could keep a careless pattern busy for minutes.
        string[] parts = ["*", "**a", "_a", "[a](", "[", "• ", "a. ", "a.b", "(", "\n", "- ", "1. ", "\U0001F539", "e.g. ", "$1,", "a ", "' ", ":\n", "Requirements\n", "no, ", "no experience ", "not all "];
        var started = Stopwatch.GetTimestamp();

        foreach (var part in parts)
        {
            Read(string.Concat(Enumerable.Repeat(part, 8000 / part.Length)));
        }

        Assert.True(Stopwatch.GetElapsedTime(started) < TimeSpan.FromSeconds(20));
    }
}
