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
    [InlineData("Expérience avec React", "React")]
    [InlineData("React or Vue", "React")]
    [InlineData("React experience", "React")]
    [InlineData("React\u00A0experience", "React")]
    [InlineData("React hooks", "React")]
    [InlineData("React family of libraries", "React")]
    [InlineData("Authentication and Authorization", "Authorization")]
    public void Matches_case_sensitive_terms_when_casing_matches(string text, string term)
    {
        Assert.True(TermMatcher.ContainsTerm(text, term, matchCase: true));
    }

    [Theory]
    [InlineData("Valid work authorization", "Authorization")]
    [InlineData("Ability to react quickly when something breaks", "React")]
    [InlineData("Work with the rest of the team", "REST")]
    [InlineData("Rest of the team works remotely", "REST")]
    [InlineData("react or vue", "React")]
    [InlineData("Experience with react", "React")]
    [InlineData("REACT or Vue", "React")]
    [InlineData("go-to-market strategy", "Go")]
    [InlineData("une vue d'ensemble", "Vue")]
    [InlineData("RESTful services", "REST")]
    public void Does_not_match_case_sensitive_terms_when_casing_differs_or_inside_words(string text, string term)
    {
        Assert.False(TermMatcher.ContainsTerm(text, term, matchCase: true));
    }
}
