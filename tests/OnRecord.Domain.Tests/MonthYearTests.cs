using OnRecord.Domain.Knowledge;

namespace OnRecord.Domain.Tests;

public class MonthYearTests
{
    [Theory]
    [InlineData("2024-03", 2024, 3)]
    [InlineData(" 2016-07 ", 2016, 7)]
    public void Parse_reads_year_and_month(string text, int year, int month)
    {
        var value = MonthYear.Parse(text);

        Assert.Equal(new MonthYear(year, month), value);
        Assert.Equal($"{year:D4}-{month:D2}", value.ToString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("2024")]
    [InlineData("2024-3")]
    [InlineData("2024-13")]
    [InlineData("24-03")]
    [InlineData("March 2024")]
    public void TryParse_rejects_anything_but_YYYY_MM(string text)
    {
        Assert.False(MonthYear.TryParse(text, out _));
    }

    [Fact]
    public void Comparison_follows_the_calendar()
    {
        Assert.True(new MonthYear(2023, 12) < new MonthYear(2024, 1));
        Assert.True(new MonthYear(2024, 2) > new MonthYear(2024, 1));
    }
}
