using System.Text.Json;

namespace UniversalClipboard.Clips;

public static class ClipRecordJson
{
    public static JsonSerializerOptions SerializerOptions { get; } = new(JsonSerializerDefaults.Web);

    public static string Serialize(ClipRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);

        return JsonSerializer.Serialize(record, SerializerOptions);
    }

    public static ClipRecord Deserialize(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            throw new ArgumentException("Clip JSON is required.", nameof(json));
        }

        var record = JsonSerializer.Deserialize<ClipRecord>(json, SerializerOptions)
            ?? throw new JsonException("Clip JSON did not contain a clip record.");

        if (record.SchemaVersion != ClipRecord.CurrentSchemaVersion)
        {
            throw new JsonException($"Unsupported clip schema version {record.SchemaVersion}.");
        }

        return record;
    }
}
