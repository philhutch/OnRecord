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
    [InlineData("de-de", "de-DE")]
    [InlineData("ja-jp", "ja-JP")]
    [InlineData("es-419", "es-419")]
    [InlineData("zh-hans", "zh-Hans")]
    [InlineData("ZH-HANT", "zh-Hant")]
    [InlineData("zh-hant-tw", "zh-Hant-TW")]
    [InlineData("cy", "cy")]
    [InlineData("  ja  ", "ja")]
    public void Normalizes_real_bcp47_tags_from_icu_catalog(string input, string expected)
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
    [InlineData("xx")]
    [InlineData("xx-YY")]
    [InlineData("en-pirate")]
    [InlineData("fr-evil")]
    public void Rejects_unsupported_and_invented_tags(string? input)
    {
        Assert.False(LanguageTags.TryNormalize(input, out _));
        Assert.False(LanguageTags.TryNormalizeForTranslation(input, out _));
    }

    [Fact]
    public void Rejects_unlisted_region_in_profile_normalization_while_falling_back_for_translation()
    {
        Assert.False(LanguageTags.TryNormalize("en-ZZ", out _));
        Assert.True(LanguageTags.TryNormalizeForTranslation("en-ZZ", out var fallback));
        Assert.Equal("en", fallback);
    }

    [Theory]
    [InlineData("de-DE", "de-DE")]
    [InlineData("fr-BE", "fr-BE")]
    [InlineData("fr-CH", "fr-CH")]
    [InlineData("it-IT", "it-IT")]
    [InlineData("ja-JP", "ja-JP")]
    [InlineData("ko-KR", "ko-KR")]
    [InlineData("nl-BE", "nl-BE")]
    [InlineData("es-AR", "es-AR")]
    [InlineData("zh-Hant-TW", "zh-Hant-TW")]
    [InlineData("ja-US", "ja")] // Valid region subtag not in CLDR falls back to base language.
    public void Translation_normalization_keeps_real_locales_and_falls_back_for_unlisted_regions(string input, string expected)
    {
        Assert.True(LanguageTags.TryNormalizeForTranslation(input, out var normalized));
        Assert.Equal(expected, normalized);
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
    [InlineData("zh-Hans", "zh-Hant-TW", false)]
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
    [InlineData("ps", true)]
    [InlineData("en", false)]
    [InlineData("fr-CA", false)]
    [InlineData("zh-Hans", false)]
    public void Identifies_right_to_left_languages_via_culture_info(string tag, bool rtl)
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
