using OnRecord.Application.Chat;

namespace OnRecord.Application.Tests;

public class TranslationFidelityTests
{
    [Fact]
    public void Accepts_faithful_translations_preserving_emails_and_urls_while_letting_numbers_localize_naturally()
    {
        const string Source = "Contact jordan@example.com or visit https://example.com/ramblers. Handled 10,000 requests in March 2018.";
        const string French = "Contactez jordan@example.com ou visitez https://example.com/ramblers. A traité 10 000 requêtes en mars 2018.";
        const string Japanese = "詳しくはhttps://example.com/ramblersをご覧ください。連絡先はjordan@example.comです。2018年3月に1万件のリクエストを処理しました。";

        Assert.True(TranslationFidelity.IsPreserved(Source, French));
        Assert.True(TranslationFidelity.IsPreserved(Source, Japanese));
    }

    [Theory]
    [InlineData("See https://example.com/work for more.", "詳しくはhttps://example.com/workをご覧ください。")]
    [InlineData("See https://example.com/work.", "请参阅 https://example.com/work。")]
    [InlineData("See HTTPS://EXAMPLE.COM/Work for more.", "Voir https://example.com/Work pour plus de détails.")]
    [InlineData("See https://example.com for more.", "Voir https://example.com/ pour plus de détails.")]
    public void Preserves_urls_adjacent_to_cjk_text_and_normalizes_scheme_host_and_root_slash(string source, string target)
    {
        Assert.True(TranslationFidelity.IsPreserved(source, target));
    }

    [Theory]
    [InlineData("See https://example.com/Work.", "Voir https://example.com/work.")]
    [InlineData("Download https://example.com/Resume.pdf?token=AbC123", "Télécharger https://example.com/resume.pdf?token=abc123")]
    public void Rejects_urls_whose_path_or_query_casing_changed(string source, string target)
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
