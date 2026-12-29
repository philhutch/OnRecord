using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Anthropic;
using Anthropic.Models.Messages;
using JobMatchTrial;
using OnRecord.Application.Chat;
using OnRecord.Infrastructure.Chat;
using OnRecord.Infrastructure.LocalSearch;

// check  <search model> <record>...                         Checks the lines and their answers, and tries the local search's own two jobs. No calls.
// prompt <search model> <record> <reads> <posting>          Prints one prompt. No calls.
// run    <search model> <record> <reads> <passes> <postings: all, tuning, or P01,P02...>
// long   <search model> <record> <reads> <passes> <lines in one call>
// count  <search model> <record>                            Counts the tokens of the parts that change from posting to posting. Free.
// best   <search model> <record> [shift]                    Prints CALL lines with the best answer each version could give, to test the scoring. With a
//                                                           shift of 1, every line gets the answer of the next one, which has to fail. No calls.
// score  <search model> <record> <log>...                   Scores the CALL lines in the logs. No calls.
const string Model = "claude-haiku-5-5";
const int MaxOutput = 16_000;
const double TimeLimit = 15;
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

var folder = AppContext.GetData("TrialFolder") as string ?? FindFolder();
var suite = Suite.Load(Path.Combine(folder, "lines.yaml"));
var judged = Suite.LoadJudged(Path.Combine(folder, "judged.yaml"));
using var embedder = new MiniLmEmbedder(args[1]);

switch (args[0])
{
    case "check":
        var problems = 0;
        foreach (var path in args[2..])
        {
            problems += Check(await TrialRecord.LoadAsync(path, embedder), path);
        }

        return problems == 0 ? 0 : 1;

    case "prompt":
    {
        var record = await TrialRecord.LoadAsync(args[2], embedder);
        var request = Prompt.Build(record, Texts(args[4]), Enum.Parse<Reads>(args[3], true));
        Console.WriteLine(request.Instructions + "\n\n=====\n" + string.Join("\n", request.Messages[0].Content.Cast<OnRecord.Application.Chat.TextContent>().Select(t => t.Text)));
        return 0;
    }

    case "run":
    {
        var record = await TrialRecord.LoadAsync(args[2], embedder);
        var ids = args[5] switch
        {
            "all" => suite.Postings.Select(p => p.Id),
            "tuning" => suite.Postings.Where(p => !p.HeldBack).Select(p => p.Id),
            var some => some.Split(','),
        };
        var jobs = Enumerable.Range(1, int.Parse(args[4])).SelectMany(pass => ids.Select(id => (Id: id, Pass: pass, Lines: Texts(id, pass))));
        return await CallAsync(record, args[2], Enum.Parse<Reads>(args[3], true), jobs, 4);
    }

    case "long":
    {
        // The first six postings without their questions about years: 60 lines.
        var record = await TrialRecord.LoadAsync(args[2], embedder);
        var lines = suite.Postings.Take(6).SelectMany(p => p.Lines).Where(l => l.Kind != "years").Select(l => l.Text).ToArray();
        var chunks = lines.Chunk(int.Parse(args[5])).ToArray();
        var result = 0;
        for (var pass = 1; pass <= int.Parse(args[4]); pass++)
        {
            // All parts of one posting at the same time, as the product would.
            var watch = Stopwatch.StartNew();
            result |= await CallAsync(record, args[2], Enum.Parse<Reads>(args[3], true), chunks.Select((c, i) => (Id: $"long-{lines.Length}-{chunks.Length}-{i + 1}", Pass: pass, Lines: c)), chunks.Length);
            Console.WriteLine($"LONG {args[3]} {lines.Length} lines in {chunks.Length} calls, pass {pass}: {watch.Elapsed.TotalSeconds:0.0} s");
        }

        return result;
    }

    case "count":
        await CountAsync(await TrialRecord.LoadAsync(args[2], embedder), args[2]);
        return 0;

    case "best":
        BestAnswers(await TrialRecord.LoadAsync(args[2], embedder), args[2], args.Length > 3 ? int.Parse(args[3]) : 0);
        return 0;

    case "score":
        return Score(await TrialRecord.LoadAsync(args[2], embedder), args[2], args[3..]);

    default:
        Console.Error.WriteLine($"Unknown: {args[0]}");
        return 2;
}

string[] Texts(string id, int pass = 1) => id.StartsWith("long-", StringComparison.Ordinal)
    ? LongPart(id)
    : Asked(id, pass).Select(l => l.Text).ToArray();

// The second of every three runs asks the lines from the last to the first, to see whether the order matters.
Line[] Asked(string id, int pass)
{
    var lines = suite.Postings.Single(p => p.Id == id).Lines.ToArray();
    if (pass % 3 == 2)
    {
        Array.Reverse(lines);
    }

    return lines;
}

string[] LongPart(string id)
{
    var parts = id.Split('-').Skip(1).Select(int.Parse).ToArray();
    var all = suite.Postings.Take(6).SelectMany(p => p.Lines).Where(l => l.Kind != "years").Select(l => l.Text).ToArray();
    return all.Chunk((all.Length + parts[1] - 1) / parts[1]).ElementAt(parts[2] - 1);
}

async Task<int> CallAsync(TrialRecord record, string size, Reads reads, IEnumerable<(string Id, int Pass, string[] Lines)> jobs, int atOnce)
{
    if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("ANTHROPIC_API_KEY")))
    {
        throw new InvalidOperationException("Set ANTHROPIC_API_KEY.");
    }

    // No retries inside the client, so that the time is that of one call. No cache, so that each posting counts on its own.
    var model = new AnthropicChatModel(
        new AnthropicClient { MaxRetries = 0, Timeout = TimeSpan.FromMinutes(5) },
        new AnthropicChatModelOptions { Model = Model, MaxOutputTokens = MaxOutput, Cache = false });
    var failed = new ConcurrentBag<string>();
    await Parallel.ForEachAsync(jobs, new ParallelOptions { MaxDegreeOfParallelism = atOnce }, async (job, _) =>
    {
        var request = Prompt.Build(record, job.Lines, reads);
        for (var attempt = 1; ; attempt++)
        {
            var watch = Stopwatch.StartNew();
            try
            {
                var reply = await model.CompleteAsync(request, CancellationToken.None);
                var answer = reply.ToolCalls.FirstOrDefault(c => c.Name == Prompt.Tool.Name)?.Arguments;
                Console.WriteLine("CALL " + JsonSerializer.Serialize(new Call(Path.GetFileName(size), reads.ToString(), job.Id, job.Pass, Math.Round(watch.Elapsed.TotalSeconds, 2),
                    reply.Usage.InputTokens, reply.Usage.OutputTokens, reply.StopReason.ToString(), attempt, reply.ToolCalls.Count(), answer, reply.Text)));
                return;
            }
            catch (Exception ex) when (attempt < 5)
            {
                Console.Error.WriteLine($"{job.Id}: {ex.GetType().Name} after {watch.Elapsed.TotalSeconds:0.0} s, trying again");
                await Task.Delay(TimeSpan.FromSeconds(10 * attempt));
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"{job.Id}: {ex.GetType().Name}, given up");
                failed.Add(job.Id);
                return;
            }
        }
    });
    return failed.IsEmpty ? 0 : 1;
}

async Task CountAsync(TrialRecord record, string size)
{
    var client = new AnthropicClient();
    foreach (var reads in Enum.GetValues<Reads>())
    {
        foreach (var posting in suite.Postings)
        {
            // What differs from posting to posting: the lines, and for a shortlist the sentences too.
            var blocks = Prompt.Build(record, Texts(posting.Id), reads).Messages[0].Content.Cast<OnRecord.Application.Chat.TextContent>().Select(t => t.Text).ToArray();
            var changing = string.Join("\n", reads == Reads.Shortlist ? blocks[1..] : blocks[2..]);
            var count = await client.Messages.CountTokens(new MessageCountTokensParams { Model = Model, Messages = [new UserMessageParam { Content = changing }] });
            Console.WriteLine("COUNT " + JsonSerializer.Serialize(new Count(Path.GetFileName(size), reads.ToString(), posting.Id, count.InputTokens)));
        }
    }
}

// The answers from lines.yaml, written the way the model would. A shortlist can only point to sentences it was given.
void BestAnswers(TrialRecord record, string size, int shift)
{
    var answers = new Answers(suite, record, judged);
    foreach (var reads in Enum.GetValues<Reads>())
    {
        foreach (var (posting, pass) in suite.Postings.SelectMany(p => new[] { (p, 1), (p, 2), (p, 3) }))
        {
            var shown = reads == Reads.Shortlist ? posting.Lines.SelectMany(l => record.Pick(l.Text)).ToHashSet() : [.. record.Sentences];
            var asked = Asked(posting.Id, pass);
            var lines = asked.Select((_, i) =>
            {
                var line = asked[(i + shift) % asked.Length];
                var closest = line.Kind == "similar";
                var sentence = line.Kind is "nothing" or "years" ? null : record.Sentences.FirstOrDefault(s => shown.Contains(s) && answers.Fits(line, s) == true)?.Number;
                var skills = line.Skills.Take(2).ToArray();
                return new Dictionary<string, object?>
                {
                    ["line"] = i + 1,
                    [closest ? "closest" : "related"] = skills,
                    [closest ? "closest_sentence" : "related_sentence"] = sentence,
                    ["role"] = line.Kind == "years" ? record.Knowledge.Roles[0].Id : null,
                };
            });
            Console.WriteLine("CALL " + JsonSerializer.Serialize(new Call(Path.GetFileName(size), reads.ToString(), posting.Id, pass, 0, 0, 0, "ToolCalls", 1, 1, JsonSerializer.SerializeToElement(new { lines }), "")));
        }
    }
}

int Check(TrialRecord record, string path)
{
    var problems = new List<string>();
    var skills = record.Knowledge.Skills.Select(s => s.Name).ToHashSet();
    foreach (var name in suite.Shows.Keys.Concat(suite.Lines.SelectMany(x => x.Line.Skills.Concat(x.Line.AlsoRelated).Concat(x.Line.AlsoFine))).Distinct().Where(n => !skills.Contains(n)))
    {
        problems.Add($"No skill is called {name}");
    }

    foreach (var role in suite.Lines.SelectMany(x => x.Line.Roles).Distinct().Where(r => record.Knowledge.Roles.All(x => x.Id != r)))
    {
        problems.Add($"No role is called {role}");
    }

    foreach (var start in suite.Shows.Values.SelectMany(s => s).Concat(suite.Lines.SelectMany(x => x.Line.Sentences)).Distinct())
    {
        var found = record.Sentences.Count(s => s.Text.StartsWith(start, StringComparison.Ordinal));
        if (found != 1)
        {
            problems.Add($"{found} sentences start with \"{start}\"");
        }
    }

    Console.WriteLine($"\n{path}: {record.Knowledge.Projects.Count} projects, {skills.Count} skills, {record.PassageCount} passages, {record.Sentences.Count} sentences, {suite.Lines.Count()} lines");
    problems.ForEach(p => Console.WriteLine("PROBLEM " + p));
    foreach (var (posting, line) in suite.Lines.Where(x => record.Matched(x.Line.Text).Length > 0))
    {
        Console.WriteLine($"  matched: {posting.Id} {line.Text} -> {string.Join(", ", record.Matched(line.Text))}");
    }

    var answers = new Answers(suite, record, judged);

    // What each version sends, and whether the right work is in the ten passages that the search picks.
    foreach (var reads in Enum.GetValues<Reads>())
    {
        var length = suite.Postings.Average(p => Prompt.Build(record, Texts(p.Id), reads).Messages[0].Content.Cast<OnRecord.Application.Chat.TextContent>().Sum(t => t.Text.Length));
        Console.WriteLine($"  {reads}: {length:N0} characters for a posting");
    }

    foreach (var kind in new[] { "words", "description", "similar" })
    {
        var lines = suite.Lines.Where(x => x.Line.Kind == kind).Select(x => x.Line).ToArray();
        var missed = lines.Where(l => !record.Pick(l.Text).Any(s => answers.Fits(l, s) == true)).Select(l => l.Text).ToArray();
        Console.WriteLine($"  {kind}: a fitting sentence is among the passages picked for {lines.Length - missed.Length} of {lines.Length}. Missed: {string.Join("; ", missed)}");
    }

    foreach (var (posting, line) in suite.Lines.Where(x => x.Line.Kind == "description"))
    {
        var (rank, where) = Place(record, answers, posting, line);
        Console.WriteLine($"  PLACE {posting.Id}{(posting.HeldBack ? "*" : "")} ranked {rank}, {where}: {line.Text}");
    }

    Order(record);
    StandIn(record, answers);
    return problems.Count;
}

// Where the search has the right sentence for a line that only a description shows: the rank of its passage, and whose ten it is in.
static (int? Rank, string Where) Place(TrialRecord record, Answers answers, Posting posting, Line line)
{
    bool Right(Sentence s) => answers.Fits(line, s) == true;
    return (record.Rank(line.Text, Right),
        record.Pick(line.Text).Any(Right) ? "in the line's own ten" : posting.Lines.Any(l => record.Pick(l.Text).Any(Right)) ? "only in another line's ten" : "in no line's ten");
}

// The order: with "C# and" in front of the line, is a project that shows the rest of it among the first three?
void Order(TrialRecord record)
{
    const string Skill = "C#";
    var projects = record.Knowledge.Projects.ToDictionary(p => p.Id);
    int newest = 0, closest = 0, tried = 0;
    foreach (var (_, line) in suite.Lines.Where(x => x.Line.Kind is "words" or "description"))
    {
        var right = line.Kind == "words"
            ? projects.Values.Where(p => p.Skills.Intersect(line.Skills).Any()).Select(p => p.Id)
            : record.Sentences.Where(s => !s.IsRole && line.Sentences.Any(t => s.Text.StartsWith(t, StringComparison.Ordinal))).Select(s => s.Id);
        var wanted = right.Where(id => projects[id].Skills.Contains(Skill)).ToHashSet();
        if (wanted.Count == 0)
        {
            continue;
        }

        var text = line.Text.Contains(Skill, StringComparison.Ordinal) ? line.Text : $"{Skill} and {line.Text}";
        var match = record.Queries.MatchRequirements([text], 1000).Requirements[0];
        var names = match.Skills.Select(s => s.Name).ToHashSet();
        var scores = record.ProjectScores(text);
        var ordered = match.ProjectIds.OrderByDescending(id => projects[id].Skills.Count(names.Contains)).ThenByDescending(id => scores[id]).ToArray();
        tried++;
        newest += match.ProjectIds.Take(3).Any(wanted.Contains) ? 1 : 0;
        closest += ordered.Take(3).Any(wanted.Contains) ? 1 : 0;
    }

    Console.WriteLine($"  ORDER a right project is among the first three: newest first {newest} of {tried}, closest first {closest} of {tried}");
}

// The stand-in: the search's best find on its own, for lines without matching words.
void StandIn(TrialRecord record, Answers answers)
{
    var finds = suite.Lines.Where(x => x.Line.Kind != "years" && record.Matched(x.Line.Text).Length == 0)
        .Select(x => (x.Posting.HeldBack, x.Line, Best: record.Best(x.Line.Text))).ToArray();
    (int Rows, int Right, int Unjudged, int Nothing, int NothingLines, int Found, int Work) At(double score, bool heldBack)
    {
        var mine = finds.Where(f => f.HeldBack == heldBack).ToArray();
        var rows = mine.Where(f => f.Best.Score >= score).ToArray();
        bool Right((bool, Line Line, (double, Sentence Sentence) Best) f) => f.Line.Kind != "nothing" && answers.Fits(f.Line, f.Best.Sentence) == true;
        return (rows.Length, rows.Count(Right), rows.Count(f => f.Line.Kind != "nothing" && answers.Fits(f.Line, f.Best.Sentence) is null),
            rows.Count(f => f.Line.Kind == "nothing"), mine.Count(f => f.Line.Kind == "nothing"),
            rows.Count(f => f.Line.Kind is "words" or "description" && Right(f)), mine.Count(f => f.Line.Kind is "words" or "description"));
    }

    double? chosen = null;
    for (var score = 0.20; score <= 0.70; score += 0.01)
    {
        var t = At(score, false);
        if (t.Rows > 0 && t.Right >= 0.8 * t.Rows && t.Nothing <= 0.2 * t.NothingLines)
        {
            chosen = Math.Round(score, 2);
            break;
        }
    }

    foreach (var (heldBack, label) in new[] { (false, "tuning"), (true, "held back") })
    {
        foreach (var score in new[] { 0.30, 0.35, 0.40, 0.45, 0.50 }.Concat(chosen is { } c ? [c] : []).Order().Distinct())
        {
            var t = At(score, heldBack);
            Console.WriteLine($"  STAND-IN {label}, score {score:0.00}{(score == chosen ? " (chosen)" : "")}: {t.Rows} rows, {t.Right} right, {t.Unjudged} not judged; right for {t.Found} of {t.Work} lines with the work on record; a row for {t.Nothing} of {t.NothingLines} lines with nothing");
        }
    }

    foreach (var f in finds.Where(f => f.Line.Kind != "nothing" && answers.Fits(f.Line, f.Best.Sentence) is null))
    {
        Console.WriteLine($"  JUDGE {f.Line.Text} | {f.Best.Sentence.Text}");
    }
}

int Score(TrialRecord record, string size, string[] logs)
{
    var name = Path.GetFileName(size);
    var text = logs.SelectMany(File.ReadLines).ToArray();
    T[] Read<T>(string mark) => text.Where(l => l.Contains(mark + " {", StringComparison.Ordinal)).Select(l => JsonSerializer.Deserialize<T>(l[(l.IndexOf(mark + " {", StringComparison.Ordinal) + mark.Length + 1)..])!).ToArray();
    var everyCall = Read<Call>("CALL").Where(c => c.Size == name).ToArray();
    var calls = everyCall.Where(c => !c.Posting.StartsWith("long-", StringComparison.Ordinal)).ToArray();
    var counts = Read<Count>("COUNT").Where(c => c.Size == name).ToDictionary(c => (c.Reads, c.Posting), c => c.Tokens);
    var answers = new Answers(suite, record, judged);
    var checkedCalls = calls.Select(call =>
    {
        var posting = suite.Postings.Single(p => p.Id == call.Posting);
        var picks = new Picks(record, Texts(posting.Id, call.Pass), Enum.Parse<Reads>(call.Reads), call.Answer);
        return (Call: call, Posting: posting, picks.Dropped, picks.Corrected, Outcomes: Asked(posting.Id, call.Pass).Select((line, i) => answers.Check(line, picks[i + 1])).ToArray());
    }).ToArray();
    var places = suite.Lines.Where(x => x.Line.Kind == "description").ToDictionary(x => x.Line, x => Place(record, answers, x.Posting, x.Line));

    foreach (var version in checkedCalls.GroupBy(c => c.Call.Reads).OrderBy(g => Enum.Parse<Reads>(g.Key)))
    {
        Console.WriteLine($"\n== {name}, {version.Key}: {version.Count()} calls");
        foreach (var (label, some) in new[] { ("all", version.ToArray()), ("held back", version.Where(c => c.Posting.HeldBack).ToArray()) })
        {
            if (some.Length == 0)
            {
                continue;
            }

            Outcome[] Of(string kind) => some.SelectMany(c => c.Outcomes).Where(o => o.Line.Kind == kind).ToArray();
            string Share(string kind, double limit) => Of(kind) is { Length: > 0 } o ? $"{o.Count(x => x.Passed)}/{o.Length}{(o.Count(x => x.Passed) >= limit * o.Length ? "" : " BELOW THE LIMIT")}" : "-";
            var similar = Of("similar");
            var nothing = Of("nothing");
            var found = Of("words").Concat(Of("description")).Concat(similar).ToArray();
            var every = some.SelectMany(c => c.Outcomes).ToArray();
            var (shown, loose) = (every.Sum(o => o.Shown), every.Sum(o => o.Loose.Length));
            Console.WriteLine($"  {label}: other words {Share("words", 0.9)}, description {Share("description", 0.9)}, similar {Share("similar", 0.8)}, "
                + $"similar called related {similar.Count(o => o.CalledRelated)}/{similar.Length}{(similar.Count(o => o.CalledRelated) <= 0.1 * similar.Length ? "" : " ABOVE THE LIMIT")}, "
                + $"nothing: picked {nothing.Count(o => !o.Passed)}/{nothing.Length}{(nothing.Count(o => !o.Passed) <= 0.2 * nothing.Length ? "" : " ABOVE THE LIMIT")}, "
                + $"as related {nothing.Count(o => o.CalledRelated)}/{nothing.Length}{(nothing.Count(o => o.CalledRelated) <= nothing.Length / 30.0 ? "" : " ABOVE THE LIMIT")}. "
                + $"FOUND {found.Count(o => o.Passed)}/{found.Length}. "
                + $"Fits, of everything shown: {shown - loose}/{shown}{(shown - loose >= 0.8 * shown ? "" : " BELOW THE LIMIT")}. Dropped by the checks: {some.Sum(c => c.Dropped)}, wrong numbers put right: {some.Sum(c => c.Corrected)}. Not judged yet: {every.Sum(o => o.Open.Length)}");
        }

        Console.WriteLine($"  found by run (the second one backwards): {string.Join(", ", version.GroupBy(c => c.Call.Pass).OrderBy(g => g.Key).Select(g => g.SelectMany(c => c.Outcomes).Where(o => o.Line.Kind is "words" or "description" or "similar").ToArray()).Select(o => $"{o.Count(x => x.Passed)}/{o.Length}"))}");

        // A miss by the search, or by the chat model? Everything and Pointers send every sentence, a shortlist only those in some line's ten.
        var described = version.SelectMany(c => c.Outcomes).Where(o => places.ContainsKey(o.Line)).ToArray();
        string Split(IEnumerable<IGrouping<string, Outcome>> groups) => string.Join(", ", groups.Select(g => $"{g.Key} {g.Count(o => o.Passed)}/{g.Count()}"));
        Console.WriteLine($"  only a description shows it, found when the right sentence is {Split(described.GroupBy(o => places[o.Line].Where).OrderBy(g => g.Key))}"
            + $"; when its passage is ranked {Split(described.GroupBy(o => places[o.Line].Rank switch { <= 3 => "1 to 3", <= 10 => "4 to 10", _ => "lower" }).OrderBy(g => g.Key))}");

        var all = version.Select(c => c.Call).ToArray();
        var times = all.Select(c => c.Seconds).Order().ToArray();
        double At(double share) => times[(int)Math.Ceiling(share * times.Length) - 1];
        double Cost(double input, double output) => ((input * 0.10) + (output * 0.50)) / 1000; // Dollars for 1,000 postings.
        var input = all.Average(c => c.Input);
        var output = all.Average(c => c.Output);
        Console.WriteLine($"  time: half within {At(0.5):0.0} s, 95 in 100 within {At(0.95):0.0} s, slowest {times[^1]:0.0} s; within {TimeLimit} s: {times.Count(t => t <= TimeLimit)}/{times.Length}{(times.Count(t => t <= TimeLimit) >= 0.95 * times.Length ? "" : " TOO SLOW")}");
        Console.WriteLine($"  tokens: {input:N0} in, {output:N0} out (most {all.Max(c => c.Output):N0}); 1,000 postings cost ${Cost(input, output):0.00}"
            + (all.All(c => counts.ContainsKey((c.Reads, c.Posting)))
                ? $", and with a warm cache ${Cost(all.Average(c => counts[(c.Reads, c.Posting)] + (0.1 * (c.Input - counts[(c.Reads, c.Posting)]))), output):0.00}" : ""));
        Console.WriteLine($"  answers without a tool call: {all.Count(c => c.Answer is null)}, cut off: {all.Count(c => c.Stop == nameof(ChatStopReason.TooLong))}, more than one tool call: {all.Count(c => c.ToolCalls > 1)}, tried again: {all.Count(c => c.Attempt > 1)}");
    }

    // The posting of 60 lines, whole and split over calls that run at the same time.
    foreach (var version in everyCall.Except(calls).GroupBy(c => (c.Reads, Parts: int.Parse(c.Posting.Split('-')[2]))).OrderBy(g => Enum.Parse<Reads>(g.Key.Reads)).ThenBy(g => g.Key.Parts))
    {
        var outcomes = version.SelectMany(call =>
        {
            var texts = Texts(call.Posting);
            var picks = new Picks(record, texts, Enum.Parse<Reads>(call.Reads), call.Answer);
            return texts.Select((t, i) => answers.Check(suite.Lines.Single(x => x.Line.Text == t).Line, picks[i + 1]));
        }).ToArray();
        var found = outcomes.Where(o => o.Line.Kind != "nothing").ToArray();
        var nothing = outcomes.Where(o => o.Line.Kind == "nothing").ToArray();
        var passes = version.GroupBy(c => c.Pass).Select(p => p.Max(c => c.Seconds)).Order().ToArray();
        Console.WriteLine($"\n== {name}, {version.Key.Reads}, 60 lines in {version.Key.Parts} calls, {passes.Length} runs: FOUND {found.Count(o => o.Passed)}/{found.Length}, nothing: picked {nothing.Count(o => !o.Passed)}/{nothing.Length}. "
            + $"Ready after {string.Join(" and ", passes.Select(t => $"{t:0.0} s"))}. Most tokens out in one call {version.Max(c => c.Output):N0}, all together {version.GroupBy(c => c.Pass).Average(p => p.Sum(c => c.Output)):N0}; in {version.GroupBy(c => c.Pass).Average(p => p.Sum(c => c.Input)):N0}. Cut off: {version.Count(c => c.Stop == nameof(ChatStopReason.TooLong))}, without a tool call: {version.Count(c => c.Answer is null)}, not judged yet: {outcomes.Sum(o => o.Open.Length)}");
        foreach (var (line, pick) in outcomes.SelectMany(o => o.Open.Select(p => (o.Line.Text, p))).Distinct())
        {
            Console.WriteLine($"JUDGE {line} | {pick}");
        }
    }

    // For the reader: every pick once, without saying which version made it.
    Console.WriteLine("\n== Every pick, for reading");
    foreach (var (posting, line) in suite.Lines)
    {
        var outcomes = checkedCalls.Where(c => c.Posting == posting).SelectMany(c => c.Outcomes).Where(o => o.Line == line).ToArray();
        if (outcomes.Length == 0)
        {
            continue;
        }

        Console.WriteLine($"[{posting.Id}{(posting.HeldBack ? "*" : "")} {line.Kind}] {line.Text}: {outcomes.Count(o => o.Passed)}/{outcomes.Length} passed");
        foreach (var pick in outcomes.GroupBy(o => (Shape(o.Picks), o.Why)).OrderByDescending(g => g.Count()))
        {
            Console.WriteLine($"    {pick.Count()}x {pick.Key.Why}: {pick.Key.Item1}{(pick.First().Loose is { Length: > 0 } loose && line.Kind != "nothing" ? $" [doesn't fit: {string.Join("; ", loose)}]" : "")}");
        }
    }

    var open = checkedCalls.SelectMany(c => c.Outcomes).SelectMany(o => o.Open.Select(p => (o.Line.Text, p))).Distinct().OrderBy(x => x).ToArray();
    foreach (var (line, pick) in open)
    {
        Console.WriteLine($"JUDGE {line} | {pick}");
    }

    return open.Length == 0 ? 0 : 1;
}

static string Shape(LinePicks picks) => picks.Rows.Length == 0 && picks.Role is null ? "nothing" : string.Join(" || ",
    picks.Rows.Select(r => $"{(r.Closest ? "closest" : "related")}: {string.Join(", ", r.Skills)}{(r.Sentence is { } s ? $" \"{s.Text}\"" : "")}")
        .Concat(picks.Role is { } role ? [$"role {role}"] : []));

static string FindFolder()
{
    for (var dir = new DirectoryInfo(Environment.CurrentDirectory); dir is not null; dir = dir.Parent)
    {
        var folder = Path.Combine(dir.FullName, "experiments", "JobMatchTrial");
        if (File.Exists(Path.Combine(folder, "lines.yaml")))
        {
            return folder;
        }
    }

    throw new InvalidOperationException("Run this from the repository.");
}

internal sealed record Call(string Size, string Reads, string Posting, int Pass, double Seconds, long Input, long Output, string Stop, int Attempt, int ToolCalls, JsonElement? Answer, string Text);

internal sealed record Count(string Size, string Reads, string Posting, long Tokens);
