using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using OnRecord.Domain.Knowledge;

namespace OnRecord.McpServer;

/// <summary>
/// How tool results are written: camelCase, statuses as words, months as YYYY-MM, and text left readable
/// (no escaping of quotes or accented letters), since another AI reads it.
/// </summary>
public static class ToolJson
{
    public static JsonSerializerOptions Options { get; } = new(JsonSerializerDefaults.Web)
    {
        TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { LeaveOutDerivedNames } },
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter(), new MonthYearConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary><see cref="Skill.Names"/> only repeats the name and aliases, so it isn't written.</summary>
    private static void LeaveOutDerivedNames(JsonTypeInfo info)
    {
        if (info.Type == typeof(Skill) && info.Properties.FirstOrDefault(p => p.Name == "names") is { } names)
        {
            info.Properties.Remove(names);
        }
    }

    private sealed class MonthYearConverter : JsonConverter<MonthYear>
    {
        public override MonthYear Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            MonthYear.Parse(reader.GetString() ?? "");

        public override void Write(Utf8JsonWriter writer, MonthYear value, JsonSerializerOptions options) =>
            writer.WriteStringValue(value.ToString());
    }
}
