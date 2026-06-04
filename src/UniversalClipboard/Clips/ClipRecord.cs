using System.Text.Json.Serialization;

namespace UniversalClipboard.Clips;

public sealed record ClipRecord
{
    public const string TextPlainContentType = "text/plain";
    public const int CurrentSchemaVersion = 1;

    public required string ClipId { get; init; }

    public required string SyncNamespace { get; init; }

    public required DateTimeOffset CreatedUtc { get; init; }

    public required string SourceMachine { get; init; }

    public string ContentType { get; init; } = TextPlainContentType;

    public required string Text { get; init; }

    public required int TextByteLength { get; init; }

    public required string Sha256 { get; init; }

    public int SchemaVersion { get; init; } = CurrentSchemaVersion;

    [JsonIgnore]
    public long Score => CreatedUtc.ToUnixTimeMilliseconds();

    public string ToJson() => ClipRecordJson.Serialize(this);

    public static ClipRecord FromJson(string json) => ClipRecordJson.Deserialize(json);
}
