using System.Text.Json.Serialization;

namespace UniversalClipboard.Clips;

public sealed record ClipRecord
{
    public const string TextPlainContentType = "text/plain";
    public const string FileBundleContentType = "application/vnd.universalclipboard.file-bundle+json";
    public const int CurrentSchemaVersion = 1;
    public const int MinSupportedSchemaVersion = 1;

    public string ClipId { get; init; } = string.Empty;

    public string SyncNamespace { get; init; } = string.Empty;

    public DateTimeOffset CreatedUtc { get; init; }

    public string SourceMachine { get; init; } = string.Empty;

    public ClipKind Kind { get; init; } = ClipKind.Text;

    public string ContentType { get; init; } = TextPlainContentType;

    public string Text { get; init; } = string.Empty;

    public int TextByteLength { get; init; }

    public string Sha256 { get; init; } = string.Empty;

    public FileBundleClipPayload? FileBundle { get; init; }

    public int SchemaVersion { get; init; } = CurrentSchemaVersion;

    [JsonIgnore]
    public long Score => CreatedUtc.ToUnixTimeMilliseconds();

    public string ToJson() => ClipRecordJson.Serialize(this);

    public static ClipRecord FromJson(string json) => ClipRecordJson.Deserialize(json);
}
