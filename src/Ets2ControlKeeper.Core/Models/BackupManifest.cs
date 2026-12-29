using System.Text.Json.Serialization;

namespace Ets2ControlKeeper.Core.Models;

public sealed class BackupManifest
{
    public string Id { get; set; } = string.Empty;

    public DateTimeOffset CreatedAtUtc { get; set; }

    public string Reason { get; set; } = string.Empty;

    public string? PresetId { get; set; }

    public string PresetName { get; set; } = string.Empty;

    public string StrategyDescription { get; set; } = string.Empty;

    public string TargetProfileName { get; set; } = string.Empty;

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public Ets2ProfileKind TargetProfileKind { get; set; }

    public string TargetProfileFolder { get; set; } = string.Empty;

    public string TargetProfileDirectory { get; set; } = string.Empty;

    public string HomeDirectory { get; set; } = string.Empty;

    public List<BackupFileEntry> Files { get; set; } = new();
}

public sealed class BackupFileEntry
{
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public BackupScope Scope { get; set; }

    public string FileName { get; set; } = string.Empty;

    public bool ExistedBefore { get; set; }

    public string? BackupFileName { get; set; }

    public long? OriginalLength { get; set; }
}
