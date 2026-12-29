namespace Ets2ControlKeeper.Core.Models;

public enum ApplyStrategy
{
    NewFile,
    ReplaceSameVersion,
    OverlayDifferentVersion,
    ReplaceInvalid,
}

public enum RemapStatus
{
    Same,
    Updated,
    NotFound,
    Ambiguous,
}

public enum BackupScope
{
    Profile,
    Home,
}

public sealed record DeviceRemapStatus(
    string Slot,
    string DisplayName,
    string OldInstanceGuid,
    string ProductGuid,
    string EffectiveInstanceGuid,
    RemapStatus Status,
    int CandidateCount);

public sealed record ControlsRemapResult(
    string Text,
    IReadOnlyList<DeviceRemapStatus> Devices);

public sealed record KeyChange(
    string Scope,
    string Key,
    string? OldValue,
    string? NewValue,
    bool Changed,
    string Label);

public sealed record FileChangeSummary(
    string Scope,
    string FileName,
    bool WillWrite,
    string Summary);

public sealed record BackupTarget(
    BackupScope Scope,
    string FileName,
    string FullPath);

public sealed class ApplyPlan
{
    public required ControlPreset Preset { get; init; }

    public required string PresetControlsText { get; init; }

    public required Ets2Profile Target { get; init; }

    public required ApplyStrategy Strategy { get; init; }

    public required string StrategyLabel { get; init; }

    public required ControlsRemapResult Remap { get; init; }

    public required string NewControlsText { get; init; }

    /// <summary>Versão que o controls.sii gerado terá (no overlay é a versão do destino).</summary>
    public int ResultingControlsVersion { get; init; }

    public string? NewConfigLocalText { get; init; }

    public string? NewConfigText { get; init; }

    public bool ControlsWillBeWritten { get; init; }

    public bool ConfigLocalWillBeWritten { get; init; }

    public bool ConfigCfgWillBeWritten { get; init; }

    public bool IncludeDrivingSettings { get; init; }

    public required IReadOnlyList<KeyChange> LocalChanges { get; init; }

    public required IReadOnlyList<KeyChange> DrivingChanges { get; init; }

    public required IReadOnlyList<FileChangeSummary> Files { get; init; }

    public required IReadOnlyList<string> Warnings { get; init; }

    public required string ControlsSummary { get; init; }

    public required string ConfigLocalSummary { get; init; }

    public required string ConfigCfgSummary { get; init; }

    public required IReadOnlyDictionary<string, string?> SourceHashes { get; init; }

    public bool GameRunningAtPreview { get; init; }

    public int ChangedControlsCount { get; init; }

    public int SkippedPresetKeys { get; init; }

    public bool HasChanges => ControlsWillBeWritten || ConfigLocalWillBeWritten || ConfigCfgWillBeWritten;

    public IReadOnlyList<DeviceRemapStatus> Devices => Remap.Devices;

    public IEnumerable<KeyChange> ChangedLocalKeys => LocalChanges.Where(c => c.Changed);

    public IEnumerable<KeyChange> ChangedDrivingKeys => DrivingChanges.Where(c => c.Changed);
}

public sealed record ApplyResult(
    bool Changed,
    ApplyPlan Plan,
    BackupManifest? Backup,
    IReadOnlyList<string> WrittenFiles);

public sealed record RestoreResult(
    bool Changed,
    BackupManifest Manifest,
    BackupManifest? SafetyBackup,
    IReadOnlyList<string> RestoredFiles);

public sealed class GameRunningException : Exception
{
    public GameRunningException()
        : base("O Euro Truck Simulator 2 está aberto. Feche o jogo antes de salvar, aplicar ou restaurar controles.")
    {
    }
}

public sealed class ApplyConflictException : Exception
{
    public ApplyConflictException(string message) : base(message)
    {
    }
}

public sealed class ApplyFailedException : Exception
{
    public ApplyFailedException(string message, Exception innerException) : base(message, innerException)
    {
    }
}

public sealed class PresetValidationException : Exception
{
    public PresetValidationException(string message) : base(message)
    {
    }
}
