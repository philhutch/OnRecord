using OnRecord.Domain.Knowledge;

namespace OnRecord.Domain.Tests;

public class LanguageTagsTests
{
    [Theory]
    [InlineData("en", "en")]
    [InlineData("EN", "en")]
    [InlineData("en-gb", "en-GB")]
    [InlineData("en_gb", "en-GB")]
    [InlineData("fr-ca", "fr-CA")]
    [InlineData("es-419", "es-419")]
    [InlineData("zh-hans", "zh-Hans")]
    [InlineData("ZH-HANT", "zh-Hant")]
    [InlineData("  ja  ", "ja")]
    public void Normalizes_supported_tags(string input, string expected)
    {
        Assert.True(LanguageTags.TryNormalize(input, out var normalized));
        Assert.Equal(expected, normalized);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("pirate")]
    [InlineData("english")]
    [InlineData("en-ZZ")]
    [InlineData("xx")]
    public void Rejects_unsupported_tags(string? input)
    {
        Assert.False(LanguageTags.TryNormalize(input, out _));
    }

    [Theory]
    [InlineData("en", "en", true)]
    [InlineData("en", "en-GB", true)]
    [InlineData("fr", "fr-CA", true)]
    [InlineData("zh-Hans", "zh-CN", true)]
    [InlineData("zh-Hant", "zh-TW", true)]
    [InlineData("zh-Hant", "zh-HK", true)]
    [InlineData("zh-Hans", "zh-Hant", false)]
    [InlineData("zh-CN", "zh-TW", false)]
    [InlineData("en", "fr", false)]
    public void Compares_by_language_and_script(string a, string b, bool same)
    {
        Assert.Equal(same, LanguageTags.SameLanguageAndScript(a, b));
    }

    [Theory]
    [InlineData("ar", true)]
    [InlineData("fa", true)]
    [InlineData("he", true)]
    [InlineData("ur", true)]
    [InlineData("en", false)]
    [InlineData("fr-CA", false)]
    [InlineData("zh-Hans", false)]
    public void Identifies_right_to_left_languages(string tag, bool rtl)
    {
        Assert.Equal(rtl, LanguageTags.IsRightToLeft(tag));
    }

    [Fact]
    public void KnowledgeValidator_accepts_a_valid_profile_language_and_rejects_an_invalid_one()
    {
        var valid = Sample.Knowledge() with { Profile = Sample.Knowledge().Profile with { Language = "fr-CA" } };
        var invalid = Sample.Knowledge() with { Profile = Sample.Knowledge().Profile with { Language = "pirate" } };

        Assert.Empty(KnowledgeValidator.Validate(valid));
        var issue = Assert.Single(KnowledgeValidator.Validate(invalid));
        Assert.Equal("profile.language", issue.Location);
    }
}
