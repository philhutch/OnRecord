using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using OnRecord.Application.Queries;
using OnRecord.Infrastructure.Knowledge;
using OnRecord.Infrastructure.SemanticSearch;
using SemanticSearch;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
if (args.Length != 2 || args[0] is not ("keywords" or "words" or "mini" or "bge") || args[1] is not ("dev" or "test"))
{
    throw new ArgumentException("Run from experiments/SemanticSearch with <keywords|words|mini|bge> <dev|test>.");
}

var model = args[0];
var split = args[1];
var started = Stopwatch.StartNew();
var knowledge = await new FileKnowledgeStore("../../examples/jordan-sample").LoadAsync();
var queries = new RecordQueries(knowledge);
var sources = Source.Read(knowledge).ToArray();
var loaded = started.Elapsed.TotalMilliseconds;
using var encoder = model is "keywords" or "words" ? null : new OnnxEncoder(model);
var initialized = started.Elapsed.TotalMilliseconds;
var index = model switch
{
    "keywords" => null,
    "words" => SearchIndex.Lexical(sources),
    _ => SearchIndex.Semantic(sources, encoder!)
};
var retrieve = new Retriever(queries, index);
var indexed = started.Elapsed.TotalMilliseconds;

var cases = File.ReadLines("cases.psv").Skip(1).Where(line => split == "test" || line.StartsWith("dev|", StringComparison.Ordinal))
    .Select(Case.Parse).ToArray();
var ids = sources.Select(s => s.Id).ToHashSet();
if (ids.Count != sources.DistinctBy(s => (s.Kind, s.Id)).Count())
{
    throw new InvalidDataException("Case labels require distinct skill, role and project IDs.");
}
if (cases.Any(c => c.Expected.Any(id => !ids.Contains(id))) || cases.DistinctBy(c => c.Text).Count() != cases.Length)
{
    throw new InvalidDataException("Unknown label or duplicate question.");
}

var trials = cases.Select(c => new Trial(c, retrieve.Find(c.Text))).ToArray();
var cuts = Thresholds.Fit(trials);
foreach (var trial in trials)
{
    var baseline = queries.MatchRequirements([trial.Case.Text]).Requirements.Single();
    if (JsonSerializer.Serialize(baseline) != JsonSerializer.Serialize(trial.Result.Direct))
    {
        throw new InvalidDataException("The direct evidence changed.");
    }
}
var rows = trials.Where(t => t.Case.Split == split).ToArray();
Console.WriteLine($"{model} {split} | show {cuts.Show:F2}, related {cuts.Related:F2}");
Console.WriteLine($"Load snapshot {loaded:F1} ms, load model {initialized - loaded:F1} ms, build index {indexed - initialized:F1} ms");
foreach (var group in rows.GroupBy(t => t.Case.Kind))
{
    var total = group.Count();
    var passed = group.Count(t => t.Case.Kind switch
    {
        "none" => !t.Suggested(cuts.Show),
        "closest" => t.Found(cuts.Show) && !t.Suggested(cuts.Related),
        "exact" => t.DirectHit,
        _ => t.Found(cuts.Show)
    });
    Console.WriteLine($"{group.Key} ({total}) | pass {passed} | direct {group.Count(t => t.DirectHit)} | raw@3 {group.Count(t => t.Found(float.NegativeInfinity))} | " +
        $"kept@1 {group.Count(t => t.Found(cuts.Show, 1))} | kept@3 {group.Count(t => t.Found(cuts.Show))} | " +
        $"any suggestion {group.Count(t => t.Suggested(cuts.Show))} | labelled related {group.Count(t => t.Suggested(cuts.Related))} | " +
        $"expected labelled related {group.Count(t => t.Found(cuts.Related) && !t.DirectHit)} | extra picks {group.Sum(t => t.Extra(cuts.Show))}");
}

Directory.CreateDirectory("artifacts");
File.WriteAllText($"artifacts/{model}-{split}.json", JsonSerializer.Serialize(new { cuts, rows }));
// Time one question and a nine-requirement workload separately. No parsing, HTTP or model provider.
var posting = cases.Where(c => c.Split == "dev").GroupBy(c => c.Kind)
    .SelectMany(group => group.Take(group.Key == "related" ? 3 : 2)).Select(c => c.Text).ToArray();
Measure("question", [posting[2]]);
Measure("nine lines", posting);
Console.WriteLine($"Peak process working set {Process.GetCurrentProcess().PeakWorkingSet64 / 1048576.0:F1} MiB");
if (rows.Any(t => t.Case.Kind == "exact" && !t.DirectHit))
{
    throw new InvalidDataException("An exact match was lost.");
}

void Measure(string label, string[] texts)
{
    var samples = new double[50];
    for (var i = 0; i < samples.Length; i++)
    {
        var start = Stopwatch.GetTimestamp();
        foreach (var text in texts)
        {
            retrieve.Find(text);
        }
        samples[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
    }
    Array.Sort(samples);
    Console.WriteLine($"{label} | p50 {samples[24]:F3} ms, p95 {samples[47]:F3} ms");
}
