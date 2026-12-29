using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace JobMatchTrial;

/// <summary>The labelled lines (lines.yaml) and the picks a reader judged afterwards (judged.yaml).</summary>
internal sealed class Suite
{
    public Dictionary<string, List<string>> Shows { get; set; } = [];

    public List<Posting> Postings { get; set; } = [];

    public IEnumerable<(Posting Posting, Line Line)> Lines => Postings.SelectMany(p => p.Lines.Select(l => (p, l)));

    public static Suite Load(string path) => Reader.Deserialize<Suite>(File.ReadAllText(path));

    /// <summary>What a reader decided about a sentence or a skill picked for a line. Empty when nobody has judged any yet.</summary>
    public static Dictionary<(string Line, string Pick), bool> LoadJudged(string path) =>
        File.Exists(path)
            ? (Reader.Deserialize<List<Judged>?>(File.ReadAllText(path)) ?? []).ToDictionary(j => (j.Line, j.Sentence ?? j.Skill!), j => j.Fits)
            : [];

    private static readonly IDeserializer Reader = new DeserializerBuilder().WithNamingConvention(CamelCaseNamingConvention.Instance).Build();

    private sealed class Judged
    {
        public string Line { get; set; } = "";

        public string? Sentence { get; set; }

        public string? Skill { get; set; }

        public bool Fits { get; set; }

        public string? Why { get; set; }
    }
}

internal sealed class Posting
{
    public string Id { get; set; } = "";

    public string Title { get; set; } = "";

    public bool HeldBack { get; set; }

    public List<Line> Lines { get; set; } = [];
}

internal sealed class Line
{
    public string Kind { get; set; } = "";

    public string Text { get; set; } = "";

    public List<string> Skills { get; set; } = [];

    public List<string> AlsoRelated { get; set; } = [];

    public List<string> AlsoFine { get; set; } = [];

    public List<string> Sentences { get; set; } = [];

    public List<string> Roles { get; set; } = [];
}
