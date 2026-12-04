using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using OnRecord.Domain.Knowledge;

namespace OnRecord.Application.Tools;

/// <summary>
/// How lookup results are written for a model: camelCase, statuses as words, months as YYYY-MM, and text left
/// readable (no escaping of quotes or accented letters), since another AI reads it.
/// </summary>
public static class RecordJson
{
    public static JsonSerializerOptions Options { get; } = new(JsonSerializerDefaults.Web)
    {
        TypeInfoResolver = new DefaultJsonTypeInfoResolver(),
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter(), new MonthYearConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private sealed class MonthYearConverter : JsonConverter<MonthYear>
    {
        public override MonthYear Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            MonthYear.Parse(reader.GetString() ?? "");

        public override void Write(Utf8JsonWriter writer, MonthYear value, JsonSerializerOptions options) =>
            writer.WriteStringValue(value.ToString());
    }
}
