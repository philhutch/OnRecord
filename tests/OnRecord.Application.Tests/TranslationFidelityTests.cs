using OnRecord.Application.Chat;

namespace OnRecord.Application.Tests;

public class TranslationFidelityTests
{
    [Fact]
    public void Accepts_faithful_translations_preserving_emails_urls_and_numbers()
    {
        const string Source = "Contact jordan@example.com or visit https://example.com/ramblers. Worked from 2018 to 2023 on 10,000 accounts with 2.5 ms latency.";
        const string Target = "Contactez jordan@example.com ou visitez https://example.com/ramblers. A travaillé de 2018 à 2023 sur 10 000 comptes avec une latence de 2,5 ms.";

        Assert.True(TranslationFidelity.IsPreserved(Source, Target));
    }

    [Fact]
    public void Distinguishes_decimal_fractions_thousands_separators_and_separate_numbers()
    {
        Assert.Equal(["0.125"], TranslationFidelity.ExtractNumbers("Latency was 0.125 seconds."));
        Assert.Equal(["0.125"], TranslationFidelity.ExtractNumbers("La latence était de 0,125 seconde."));
        Assert.Equal(["1000.500"], TranslationFidelity.ExtractNumbers("1,000.500 units"));
        Assert.Equal(["1000.500"], TranslationFidelity.ExtractNumbers("1.000,500 unités"));
        Assert.Equal(["2018", "500"], TranslationFidelity.ExtractNumbers("In 2018 500 services ran."));
    }

    [Fact]
    public void Normalizes_non_ascii_decimal_digits_and_leading_zeros()
    {
        Assert.True(TranslationFidelity.IsPreserved("Joined in 2018 with 05 engineers.", "انضم في ٢٠١٨ مع 5 مهندسين."));
        Assert.True(TranslationFidelity.IsPreserved("Joined in 2018.", "２０１８年に入社しました。"));
    }

    [Fact]
    public void Allows_newly_added_one_or_two_digit_numbers_for_spelled_out_dates_and_counts()
    {
        Assert.True(TranslationFidelity.IsPreserved("Jordan left Fabrikam in March 2018.", "Jordanは2018年3月にFabrikamを退職しました。"));
        Assert.True(TranslationFidelity.IsPreserved("Jordan has eight years of experience and is available in two weeks.", "Jordan a 8 ans d'expérience et est disponible dans 2 semaines."));
    }

    [Theory]
    [InlineData("Jordan works at Contoso.", "Jordan earns 150000 at Contoso.")]
    [InlineData("Jordan works at Contoso.", "Jordan a quitté Contoso en 2025.")]
    [InlineData("Jordan joined in 2018.", "Jordan a rejoint en 2019.")]
    [InlineData("Jordan led a migration in 2023.", "Jordan a mené une migration.")]
    public void Rejects_dropped_numbers_and_added_three_or_more_digit_numbers(string source, string target)
    {
        Assert.False(TranslationFidelity.IsPreserved(source, target));
    }

    [Theory]
    [InlineData("Ask jordan@example.com.", "Demandez directement.")]
    [InlineData("Ask jordan@example.com.", "Demandez à other@example.com.")]
    [InlineData("Ask directly.", "Demandez à jordan@example.com.")]
    [InlineData("See https://example.com/ramblers.", "Voir le site.")]
    [InlineData("See https://example.com/ramblers.", "Voir https://evil.example/ramblers.")]
    [InlineData("See the site.", "Voir https://example.com/ramblers.")]
    public void Rejects_dropped_altered_or_added_emails_and_urls(string source, string target)
    {
        Assert.False(TranslationFidelity.IsPreserved(source, target));
    }
}
