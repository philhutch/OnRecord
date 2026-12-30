using OnRecord.Infrastructure.SemanticSearch;

namespace SemanticSearch;

// Offline diagnostic. Isolate selection between two plausible passages after a gap.
internal static class LookupPolicyReplay
{
    internal static void Run()
    {
        using var encoder = new OnnxEncoder("mini");
        var policy = new ProjectLookupPolicy(null);
        int total = 0, lastHits = 0, fullHits = 0;
        foreach (var line in File.ReadLines("lookup-pairs.psv").Skip(1))
        {
            var fields = line.Split('|');
            if (fields.Length != 7)
                throw new InvalidDataException("Expected seven columns in lookup-pairs.psv.");
            var item = fields[1];
            var unit = fields[2];
            var passages = new Dictionary<string, string>();
            for (int i = 3; i <= 4; i++)
            {
                var service = fields[i];
                passages.Add(service, $"The {service} service set {item} to {fields[i + 2]} {unit} each.");
            }

            string Pick(string question)
            {
                var scores = ProjectLookupPolicy.Score(question, passages,
                    text => encoder.Encode(text, true), text => encoder.Encode(text, false));
                if (policy.Automatic(passages.Keys, scores, 1) != null)
                    throw new InvalidOperationException("The final lookup must remain available.");
                return policy.Automatic(passages.Keys, scores, 2)
                    ?? throw new InvalidOperationException("No selectable passage.");
            }

            string last = $"How many {unit} were specified for {item} (answer in digits)?";
            string previous = Pick(last);
            foreach (var (wanted, other) in new[] { (fields[3], fields[4]), (fields[4], fields[3]) })
            {
                string full = Pick($"I need the {wanted} service, not the {other} one. {last}");
                total++;
                if (previous == wanted) lastHits++;
                if (full == wanted) fullHits++;
                Console.WriteLine($"{fields[0]} wanted={wanted} last={previous} full={full}");
            }
        }
        Console.WriteLine($"Target selections out of {total} paired questions: last={lastHits}, full={fullHits}");
    }
}
