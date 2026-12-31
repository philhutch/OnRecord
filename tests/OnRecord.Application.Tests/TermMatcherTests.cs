using OnRecord.Application.Text;

namespace OnRecord.Application.Tests;

public class TermMatcherTests
{
    [Theory]
    [InlineData("5+ years of C# experience", "C#")]
    [InlineData("Strong .NET background", ".NET")]
    [InlineData("Azure SQL or SQL Server", "sql server")]
    [InlineData("ef core", "EF Core")]
    [InlineData("ASP.NET Core", ".NET")]
    [InlineData("Modern C#12 features", "C#")]
    [InlineData("C++17", "C++")]
    [InlineData("C/C++", "C")]
    [InlineData("Built in Node.js.", "Node.js")]
    [InlineData("Write C. Then test it.", "C")]
    public void Matches_whole_terms_ignoring_case(string text, string term)
    {
        Assert.True(TermMatcher.ContainsTerm(text, term));
    }

    [Theory]
    [InlineData("Scala and Clojure", "C")]
    [InlineData("JavaScript", "Java")]
    [InlineData("NoSQL stores", "SQL")]
    [InlineData("C++ developer", "C")]
    [InlineData("C# developer", "C")]
    [InlineData("Node.js", "js")]
    [InlineData("ASP.NET", "ASP")]
    [InlineData("anything", " ")]
    public void Does_not_match_inside_other_words(string text, string term)
    {
        Assert.False(TermMatcher.ContainsTerm(text, term));
    }

    [Theory]
    [InlineData("SOAP and REST", "REST")]
    [InlineData("REST, GraphQL or gRPC", "REST")]
    [InlineData("REST services in C#", "REST")]
    [InlineData("Experience with React", "React")]
    [InlineData("Strong React skills", "React")]
    [InlineData("Senior React developer", "React")]
    [InlineData("React experience", "React")]
    [InlineData("React\u00A0experience", "React")]
    [InlineData("React developer", "React")]
    [InlineData("React engineer", "React")]
    [InlineData("React hooks", "React")]
    [InlineData("React UI development", "React")]
    [InlineData("React front-end work", "React")]
    [InlineData("React programming", "React")]
    [InlineData("React hands-on experience", "React")]
    [InlineData("React strongly preferred", "React")]
    [InlineData("React **strongly** preferred", "React")]
    [InlineData("React\u00A0strongly\u00A0preferred", "React")]
    [InlineData("React **experience**", "React")]
    [InlineData("React nice to have", "React")]
    [InlineData("React would be a plus", "React")]
    [InlineData("React skills required", "React")]
    [InlineData("React knowledge preferred", "React")]
    [InlineData("React expertise", "React")]
    [InlineData("React required", "React")]
    [InlineData("React preferred", "React")]
    [InlineData("React is a plus", "React")]
    [InlineData("React with TypeScript", "React")]
    [InlineData("React in production", "React")]
    [InlineData("React only", "React")]
    [InlineData("React family of libraries", "React")]
    [InlineData("React-based UI", "React")]
    [InlineData("React or Vue", "React")]
    [InlineData("React\u00A0or\u00A0Vue", "React")]
    [InlineData("React and TypeScript", "React")]
    [InlineData("React and/or Vue", "React")]
    [InlineData("React, TypeScript", "React")]
    [InlineData("React / Vue", "React")]
    [InlineData("React/Vue", "React")]
    [InlineData("React (18+)", "React")]
    [InlineData("(React) apps", "React")]
    [InlineData("\"React\" apps", "React")]
    [InlineData("**React**", "React")]
    [InlineData("- **React** experience", "React")]
    [InlineData("● React developer", "React")]
    [InlineData("React 18", "React")]
    [InlineData("React\u00A018", "React")]
    [InlineData("React - 3+ years", "React")]
    [InlineData("React — 3+ years", "React")]
    [InlineData("React: 3+ years", "React")]
    [InlineData("React", "React")]
    [InlineData("React.", "React")]
    [InlineData("- React", "React")]
    [InlineData("Skills: React, Vue", "React")]
    [InlineData("Skills: React", "React")]
    [InlineData("Authentication and Authorization", "Authorization")]
    [InlineData("Authorization and Authentication", "Authorization")]
    public void Matches_case_sensitive_terms_only_when_written_like_a_name(string text, string term)
    {
        Assert.True(TermMatcher.ContainsTerm(text, term, matchCase: true));
    }

    [Theory]
    [InlineData("React quickly when something breaks", "React")]
    [InlineData("React\u00A0quickly when something breaks", "React")]
    [InlineData("- React quickly when something breaks", "React")]
    [InlineData("• React quickly when something breaks", "React")]
    [InlineData("● React quickly when something breaks", "React")]
    [InlineData("▪ React quickly when something breaks", "React")]
    [InlineData("· React quickly when something breaks", "React")]
    [InlineData("✓ React quickly when something breaks", "React")]
    [InlineData("> React quickly when something breaks", "React")]
    [InlineData("**React quickly**", "React")]
    [InlineData("- **React quickly** when something breaks", "React")]
    [InlineData("React **quickly** when something breaks", "React")]
    [InlineData("React _quickly_ when something breaks", "React")]
    [InlineData("1. React quickly when something breaks", "React")]
    [InlineData("1) React quickly when something breaks", "React")]
    [InlineData("Build apps. React quickly when something breaks.", "React")]
    [InlineData("Build apps.\u00A0React quickly when something breaks.", "React")]
    [InlineData("On-call: React quickly when something breaks", "React")]
    [InlineData("\"React quickly\" is our motto", "React")]
    [InlineData("Valid work authorization", "Authorization")]
    [InlineData("Authorization to work in the US", "Authorization")]
    [InlineData("Authorization for US employment", "Authorization")]
    [InlineData("Work with the rest of the team", "REST")]
    [InlineData("Rest of the team works remotely", "REST")]
    [InlineData("react or vue", "React")]
    [InlineData("Experience with react", "React")]
    [InlineData("Go-to-market strategy", "Go")]
    [InlineData("Go above and beyond", "Go")]
    [InlineData("Go beyond expectations", "Go")]
    [InlineData("Go out of your way", "Go")]
    [InlineData("Go the extra mile", "Go")]
    public void Does_not_match_case_sensitive_terms_in_ordinary_prose_or_wrong_case(string text, string term)
    {
        Assert.False(TermMatcher.ContainsTerm(text, term, matchCase: true));
    }

    [Fact]
    public void Finds_a_later_match_after_a_sentence_start_verb_on_the_same_line()
    {
        const string line = "React quickly when something breaks. Experience with React is a plus.";

        var index = Assert.Single(TermMatcher.IndexesOfTerm(line, "React", matchCase: true));

        Assert.Equal(line.LastIndexOf("React", StringComparison.Ordinal), index);
    }
}
