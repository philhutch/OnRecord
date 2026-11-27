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
}
