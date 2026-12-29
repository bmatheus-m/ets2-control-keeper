namespace Ets2ControlKeeper.Core.Models;

public sealed class ControlPreset
{
    public string Id { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public DateTimeOffset CreatedAtUtc { get; set; }

    public DateTimeOffset UpdatedAtUtc { get; set; }

    public string SourceProfileName { get; set; } = string.Empty;

    public string SourceProfileFolder { get; set; } = string.Empty;

    public string GameVersion { get; set; } = string.Empty;

    public int ControlsVersion { get; set; }

    public int ControlsLineCount { get; set; }

    public string ControlsFileSha256 { get; set; } = string.Empty;

    /// <summary>Chaves de câmbio/pedais/direção extraídas do config_local.cfg do perfil.</summary>
    public Dictionary<string, string> LocalSettings { get; set; } = new(StringComparer.Ordinal);

    /// <summary>Ajustes de condução opcionais extraídos do config.cfg da pasta do jogo.</summary>
    public Dictionary<string, string> DrivingSettings { get; set; } = new(StringComparer.Ordinal);

    public List<PresetDeviceInfo> Devices { get; set; } = new();
}

public sealed class PresetDeviceInfo
{
    public string Slot { get; set; } = string.Empty;

    public string DeviceType { get; set; } = "di8";

    public string InstanceGuid { get; set; } = string.Empty;

    public string ProductGuid { get; set; } = string.Empty;

    public string DisplayName { get; set; } = string.Empty;
}
