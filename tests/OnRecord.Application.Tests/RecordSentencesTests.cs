using OnRecord.Application.JobMatch.Related;
using OnRecord.Domain.Knowledge;

namespace OnRecord.Application.Tests;

/// <summary>What counts as one sentence of the record, and what is left of its Markdown.</summary>
public class RecordSentencesTests
{
    [Fact]
    public void Numbers_the_sentences_of_each_role_and_its_projects()
    {
        var sentences = RecordSentences.Of(RelatedWorkTests.Knowledge());

        Assert.Equal(Enumerable.Range(1, sentences.Count), sentences.Select(s => s.Number));
        Assert.Equal(
            [
                ("contoso", null, "Backend developer, then technical lead, on a multi-tenant order management SaaS."),
                ("contoso", null, "Set technical direction for a team of five."),
                ("contoso", "migration", "Moved the order domain to Azure SQL over six months while customers kept using the product."),
                ("contoso", "migration", "The order domain lived in a shared database."),
                ("contoso", "migration", "Released in stages behind feature flags, so each step could be rolled back"),
                ("contoso", "migration", ".NET services read from both stores during the move."),
                ("contoso", "sign-in", "Added single sign-on for each customer."),
                ("contoso", "sign-in", "Implemented OpenID Connect sign-in per tenant, with group-to-role mapping."),
                ("fabrikam", null, "Built internal reporting tools."),
                ("fabrikam", "reports", "Built a REST API that replaced hand-run SQL reports."),
                ("fabrikam", "reports", "Wrote parameterised SQL Server queries."),
            ],
            sentences.Select(s => (s.Role.Id, s.Project?.Id, s.Text)));
    }

    [Theory]
    [InlineData("## What\n\nOne thing. Another thing!\n\n### How\nA third?", new[] { "One thing.", "Another thing!", "A third?" })]
    [InlineData("What it was\n===========\n\nOne thing.\n\nHow it went\n---\nAnother thing.", new[] { "One thing.", "Another thing." })]
    [InlineData("A sentence that was\nwrapped at a\nfixed width. Then more.", new[] { "A sentence that was wrapped at a fixed width.", "Then more." })]
    [InlineData("It started in\n2019. Then it grew.", new[] { "It started in 2019.", "Then it grew." })]
    [InlineData("- One item\n- Another item, with\n  a second line\n* A third. With two sentences.\n\n1. First\n2. Second", new[] { "One item", "Another item, with a second line", "A third.", "With two sentences.", "First", "Second" })]
    [InlineData("- [x] Done\n- [ ] Not done\n  - Nested", new[] { "Done", "Not done", "Nested" })]
    [InlineData("- One item\n---\nAfter the rule.\n\n* * *\n", new[] { "One item", "After the rule." })]
    [InlineData("> A quote\n> goes on.\n>\n> - An item in it", new[] { "A quote goes on.", "An item in it" })]
    [InlineData("Before.\n\n```csharp\nvar code = 1; // Not a sentence.\n```\n\nAfter.", new[] { "Before.", "After." })]
    [InlineData("Before.\n\n| Tool | Use |\n| --- | --- |\n| C# | All of it |\n\nAfter.", new[] { "Before.", "After." })]
    [InlineData("Before.\n\nTool | Use\n--- | ---\nC# | All of it\nBicep\n\nAfter.", new[] { "Before.", "After." })]
    [InlineData("Before,\nand more.\nTool | Use\n:-- | :-:\nC# | All of it\n## Then\nAfter.", new[] { "Before, and more.", "After." })]
    [InlineData("Tool | Use\n|---|---|\nC# | All of it\n- An item", new[] { "An item" })]
    [InlineData("Chose A | B, not C.\n\nThen D.", new[] { "Chose A | B, not C.", "Then D." })]
    [InlineData("Before.\n\n    Console.WriteLine(\"demo\");\n\n    // More code.\n\nAfter.", new[] { "Before.", "After." })]
    [InlineData("Before.\n\n\tvar code = 1;\n\nAfter.", new[] { "Before.", "After." })]
    [InlineData("A sentence that goes on\n    with an indent.", new[] { "A sentence that goes on with an indent." })]
    [InlineData("- One\n\n  More of one.\n\n    - Nested\n\n      More of nested.\n\n  Still one.\n\n      code();\n\nAfter.\n\n    code();", new[] { "One", "More of one.", "Nested", "More of nested.", "Still one.", "After." })]
    [InlineData("10. Ten\n\n    More of ten.\n\n        code();", new[] { "Ten", "More of ten." })]
    [InlineData("> Quoted.\n>\n>     code();", new[] { "Quoted." })]
    [InlineData("- [x] Done\n\n    - Nested", new[] { "Done", "Nested" })]
    [InlineData("A | B\n--- | ---\n1 | 2\n```\ncode();\n```\nAfter.", new[] { "After." })]
    [InlineData("- ```csharp\n  code();\n  ```\n\nAfter.", new[] { "After." })]
    [InlineData("1. ~~~\n   code();\n\n   more();\n   ~~~\n   After.\n2. ```\n   code();\nAfter the list.", new[] { "After.", "After the list." })]
    [InlineData("-     code();\n\n  After.", new[] { "After." })]
    [InlineData("    code();\n\nAfter.", new[] { "After." })]
    [InlineData("- ## Heading\n  After.\n- - Nested\n- > Quoted\n  > on.\n- * * *", new[] { "After.", "Nested", "Quoted on." })]
    [InlineData("- > ```\n  > code();\n  After.", new[] { "After." })]
    [InlineData("> ```\n> code();\nAfter.", new[] { "After." })]
    [InlineData("- A | B\n  --- | ---\n  1 | 2\n\n  After.", new[] { "After." })]
    [InlineData("- An item that goes\non without an indent.", new[] { "An item that goes on without an indent." })]
    [InlineData("-\tOne\n\n\tMore.\n\n\t\tcode();", new[] { "One", "More." })]
    [InlineData("```code``` at the start\n\nAfter.", new[] { "code at the start", "After." })]
    [InlineData("Before.\n<pre>\ncode();\n\nmore();\n</pre>\nAfter.", new[] { "Before.", "After." })]
    [InlineData("<details>\n<summary>More</summary>\n\nInside.\n\n</details>\n\n<pre>code();</pre>\nAfter.", new[] { "Inside.", "After." })]
    [InlineData("Seen.<!-- Not for\nanyone else. --> Also seen.", new[] { "Seen.", "Also seen." })]
    [InlineData("Used ASP.NET, Node.js and .NET 8. .NET came first.", new[] { "Used ASP.NET, Node.js and .NET 8.", ".NET came first." })]
    [InlineData("Worked at Contoso Ltd. Seattle on it. Then left.", new[] { "Worked at Contoso Ltd. Seattle on it.", "Then left." })]
    [InlineData("## Only a heading", new string[0])]
    [InlineData("---\n\n***", new string[0])]
    [InlineData("", new string[0])]
    public void Splits_a_text_into_sentences(string markdown, string[] expected)
    {
        Assert.Equal(expected, RecordSentences.In(markdown));
    }

    [Theory]
    [InlineData("**Moved** the *order* domain to __Azure SQL__ in _six_ months.", "Moved the order domain to Azure SQL in six months.")]
    [InlineData("***Both*** and **bold with *italic* in it**.", "Both and bold with italic in it.")]
    [InlineData("Kept `order_line_total` and order_line_total, and `a * b * c`.", "Kept order_line_total and order_line_total, and a * b * c.")]
    [InlineData("Read [the plan](https://example.com/a_(b) \"Title\") and [the notes][1], then <https://example.com>.", "Read the plan and the notes, then https://example.com.")]
    [InlineData("A picture ![of a chart](chart.png) and a footnote[^1].", "A picture and a footnote.")]
    [InlineData("Cut ~~two~~ three \\*stars\\* and 5 * 3 * 2.", "Cut two three *stars* and 5 * 3 * 2.")]
    [InlineData("Used C\\# with ``a `tick` in it``.", "Used C# with a `tick` in it.")]
    [InlineData("A line break \\\ngoes on.", "A line break goes on.")]
    [InlineData("**`Code`** in bold.", "Code in bold.")]
    [InlineData("A <b>bold</b> line<br>break and a List<string>.", "A bold line break and a List<string>.")]
    public void Takes_the_Markdown_marks_off(string markdown, string expected)
    {
        Assert.Equal([expected], RecordSentences.In(markdown));
    }

    [Fact]
    public void A_sentence_that_a_story_repeats_from_the_summary_is_there_once()
    {
        var knowledge = RelatedWorkTests.Knowledge();
        knowledge = knowledge with { Projects = [knowledge.Projects[0] with { Summary = "Moved it. Then more.", Story = "Moved it.\n\n- Then more." }] };

        Assert.Equal(["Moved it.", "Then more."], RecordSentences.Of(knowledge).Where(s => s.Project is not null).Select(s => s.Text));
    }

    [Fact]
    public void A_name_that_looks_like_a_held_place_changes_nothing()
    {
        Assert.Equal(["Odd 0 text and code."], RecordSentences.In("Odd \uE0000\uE000 text and `code`."));
    }
}
