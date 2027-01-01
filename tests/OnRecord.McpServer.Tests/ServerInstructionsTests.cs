using OnRecord.Domain.Knowledge;

namespace OnRecord.McpServer.Tests;

public sealed class ServerInstructionsTests
{
    [Fact]
    public void Uses_first_person_wording_when_policy_voice_is_first_person()
    {
        var instructions = ServerInstructions.For(SampleKnowledge(NarrativeVoice.FirstPerson));

        Assert.Contains("Quote Jordan Sample in the first person where the record does.", instructions);
        Assert.DoesNotContain("third person", instructions);
    }

    [Fact]
    public void Uses_third_person_wording_when_policy_voice_is_third_person()
    {
        var instructions = ServerInstructions.For(SampleKnowledge(NarrativeVoice.ThirdPerson));

        Assert.Contains("Refer to Jordan Sample in the third person.", instructions);
        Assert.DoesNotContain("first person", instructions);
    }

    [Fact]
    public void Omits_declined_topics_section_when_there_are_none()
    {
        var instructions = ServerInstructions.For(SampleKnowledge(NarrativeVoice.FirstPerson, declinedTopics: []));

        Assert.DoesNotContain("Don't discuss these topics", instructions);
    }

    [Fact]
    public void Rejects_null_knowledge_base()
    {
        Assert.Throws<ArgumentNullException>(() => ServerInstructions.For(null!));
    }

    [Fact]
    public void Includes_record_language_and_cross_language_translation_guidance()
    {
        var english = ServerInstructions.For(SampleKnowledge(NarrativeVoice.ThirdPerson));
        var french = ServerInstructions.For(SampleKnowledge(NarrativeVoice.ThirdPerson, language: "fr"));

        Assert.Contains("English (en)", english);
        Assert.Contains("Visitors may ask in any language.", english);
        Assert.Contains("translate your answer", english);
        Assert.Contains("French (fr)", french);
    }

    [Fact]
    public void Includes_search_record_guidance_only_when_search_is_enabled()
    {
        var without = ServerInstructions.For(SampleKnowledge(NarrativeVoice.ThirdPerson), hasSearch: false);
        var with = ServerInstructions.For(SampleKnowledge(NarrativeVoice.ThirdPerson), hasSearch: true);

        Assert.DoesNotContain("search_record", without);
        Assert.Contains("search_record", with);
        Assert.Contains("Hints are not evidence", with);
    }

    private static KnowledgeBase SampleKnowledge(
        NarrativeVoice voice,
        IReadOnlyList<DeclinedTopic>? declinedTopics = null,
        string language = "en")
    {
        var profile = new Profile(
            Name: "Jordan Sample",
            Headline: "Senior Backend Developer",
            Location: "Contoso City",
            Summary: "Builds web APIs at Contoso.",
            WorkPreferences: new WorkPreferences(["Senior Backend Developer"], "Hybrid", "Open to work"),
            Contact: new ContactInfo("jordan@example.com", null),
            Links: [],
            LastUpdated: new DateOnly(2026, 11, 27))
        {
            Language = language,
        };
        var policy = new DisclosurePolicy(
            Voice: voice,
            UnknownAnswer: "That isn't on Jordan's public record. Ask jordan@example.com.",
            DeclinedTopics: declinedTopics ?? [new DeclinedTopic("Compensation", ["salary"], "Ask jordan@example.com directly.")]);

        return new KnowledgeBase(profile, [], [], [], [], [], policy);
    }
}
