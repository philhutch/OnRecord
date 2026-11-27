using OnRecord.Domain.Knowledge;

namespace OnRecord.Domain.Tests;

internal static class Sample
{
    public static KnowledgeBase Knowledge() => new(
        new Profile(
            "Jordan Sample",
            "Senior Backend Developer",
            "Seattle, WA",
            "Builds things.",
            new WorkPreferences(["Senior Software Developer"], "Hybrid", "Two weeks"),
            new ContactInfo("jordan@example.com", null),
            [],
            new DateOnly(2026, 11, 27)),
        [new Role("contoso", "Contoso Ltd.", "Senior Developer", new MonthYear(2018, 4), null, null, "Led things.", ["migration"])],
        [],
        [new Project("migration", "Order migration", "contoso", new MonthYear(2023, 2), new MonthYear(2023, 8), ["C#"], "Moved data.", "## How\n\nCarefully.")],
        [new Skill("C#", "Languages", ["csharp"], ["migration"], null)],
        [],
        new DisclosurePolicy(NarrativeVoice.ThirdPerson, "Not on record.", []));
}
