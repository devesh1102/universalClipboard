using System.Text.Json;
using UniversalClipboard.Clips;
using Xunit;

namespace UniversalClipboard.Tests.Clips;

public sealed class ClipRecordTests
{
    [Fact]
    public void DefaultsIdentifyPlainTextSchemaAndTimestampScore()
    {
        var createdUtc = DateTimeOffset.FromUnixTimeMilliseconds(1_735_689_600_123);
        var record = new ClipRecord
        {
            ClipId = "20250101000000123-0000",
            SyncNamespace = "dev",
            CreatedUtc = createdUtc,
            SourceMachine = "machine",
            Text = "hello",
            TextByteLength = 5,
            Sha256 = "hash"
        };

        Assert.Equal("text/plain", record.ContentType);
        Assert.Equal(ClipKind.Text, record.Kind);
        Assert.Equal(1, record.SchemaVersion);
        Assert.Equal(1_735_689_600_123, record.Score);
    }

    [Fact]
    public void JsonRoundTripUsesCamelCasePlainTextSchema()
    {
        var createdUtc = DateTimeOffset.FromUnixTimeMilliseconds(1_735_689_600_123);
        var record = new ClipRecord
        {
            ClipId = "20250101000000123-0000",
            SyncNamespace = "dev",
            CreatedUtc = createdUtc,
            SourceMachine = "machine",
            Text = "hello",
            TextByteLength = 5,
            Sha256 = "2cf24dba5fb0a30e26e83b2ac5b9e29e1b161e5c1fa7425e73043362938b9824"
        };

        var json = record.ToJson();
        var roundTrip = ClipRecord.FromJson(json);

        Assert.Contains("\"clipId\":\"20250101000000123-0000\"", json);
        Assert.Contains("\"kind\":\"text\"", json);
        Assert.Contains("\"contentType\":\"text/plain\"", json);
        Assert.Contains("\"schemaVersion\":1", json);
        Assert.DoesNotContain("\"score\"", json, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(record.ClipId, roundTrip.ClipId);
        Assert.Equal(record.SyncNamespace, roundTrip.SyncNamespace);
        Assert.Equal(record.CreatedUtc, roundTrip.CreatedUtc);
        Assert.Equal(record.SourceMachine, roundTrip.SourceMachine);
        Assert.Equal(record.Kind, roundTrip.Kind);
        Assert.Equal(record.ContentType, roundTrip.ContentType);
        Assert.Equal(record.Text, roundTrip.Text);
        Assert.Equal(record.TextByteLength, roundTrip.TextByteLength);
        Assert.Equal(record.Sha256, roundTrip.Sha256);
        Assert.Equal(record.SchemaVersion, roundTrip.SchemaVersion);
        Assert.Equal(record.Score, roundTrip.Score);
    }

    [Fact]
    public void FromJsonReadsLegacyTextRecordWithoutKind()
    {
        const string json = """
            {
              "clipId": "20250101000000123-0000",
              "syncNamespace": "dev",
              "createdUtc": "2025-01-01T00:00:00.123+00:00",
              "sourceMachine": "machine",
              "contentType": "text/plain",
              "text": "hello",
              "textByteLength": 5,
              "sha256": "hash",
              "schemaVersion": 1
            }
            """;

        var record = ClipRecord.FromJson(json);

        Assert.Equal(ClipKind.Text, record.Kind);
        Assert.Equal("hello", record.Text);
        Assert.Equal("text/plain", record.ContentType);
    }

    [Fact]
    public void JsonRoundTripSupportsFileBundleMetadata()
    {
        var createdUtc = DateTimeOffset.FromUnixTimeMilliseconds(1_735_689_600_123);
        var record = new ClipRecord
        {
            ClipId = "20250101000000123-0000",
            SyncNamespace = "dev",
            CreatedUtc = createdUtc,
            SourceMachine = "machine",
            Kind = ClipKind.FileBundle,
            ContentType = ClipRecord.FileBundleContentType,
            FileBundle = new FileBundleClipPayload
            {
                BlobName = "dev/20250101000000123-0000/files.zip",
                TotalByteLength = 1234,
                FileCount = 2,
                Sha256 = "bundle-hash",
                Files =
                [
                    new FileBundleEntry
                    {
                        RelativePath = "first.txt",
                        ByteLength = 100,
                        Sha256 = "first-hash"
                    },
                    new FileBundleEntry
                    {
                        RelativePath = "nested/second.txt",
                        ByteLength = 1134,
                        Sha256 = "second-hash"
                    }
                ]
            }
        };

        var json = record.ToJson();
        var roundTrip = ClipRecord.FromJson(json);

        Assert.Contains("\"kind\":\"fileBundle\"", json);
        Assert.Contains("\"contentType\":", json);
        Assert.Equal(ClipKind.FileBundle, roundTrip.Kind);
        Assert.Equal(ClipRecord.FileBundleContentType, roundTrip.ContentType);
        Assert.NotNull(roundTrip.FileBundle);
        Assert.Equal("dev/20250101000000123-0000/files.zip", roundTrip.FileBundle.BlobName);
        Assert.Equal(2, roundTrip.FileBundle.FileCount);
        Assert.Equal(1234, roundTrip.FileBundle.TotalByteLength);
        Assert.Equal(["first.txt", "nested/second.txt"], roundTrip.FileBundle.Files.Select(static file => file.RelativePath));
    }

    [Fact]
    public void FromJsonRejectsUnsupportedSchemaVersion()
    {
        const string json = """
            {
              "clipId": "20250101000000123-0000",
              "syncNamespace": "dev",
              "createdUtc": "2025-01-01T00:00:00.123+00:00",
              "sourceMachine": "machine",
              "contentType": "text/plain",
              "text": "hello",
              "textByteLength": 5,
              "sha256": "hash",
              "schemaVersion": 2
            }
            """;

        Assert.Throws<JsonException>(() => ClipRecord.FromJson(json));
    }
}
