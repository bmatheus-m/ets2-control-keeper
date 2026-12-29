using Ets2ControlKeeper.Core.Backups;
using Ets2ControlKeeper.Core.Config;
using Ets2ControlKeeper.Core.Game;
using Ets2ControlKeeper.Core.Models;
using Ets2ControlKeeper.Core.Presets;
using Ets2ControlKeeper.Core.Sii;
using Ets2ControlKeeper.Core.Utilities;

namespace Ets2ControlKeeper.Core.Services;

public sealed record SavePresetResult(ControlPreset Preset, IReadOnlyList<string> Warnings);

/// <summary>Cria ou atualiza um preset a partir do controls.sii e das chaves relevantes de um perfil existente.</summary>
public sealed class PresetService
{
    private readonly PresetStore _store;
    private readonly IGameProcessProbe _gameProbe;

    public PresetService(PresetStore store, IGameProcessProbe gameProbe)
    {
        _store = store;
        _gameProbe = gameProbe;
    }

    public SavePresetResult SaveFromProfile(
        Ets2Profile profile,
        string name,
        bool includeDrivingSettings,
        IReadOnlyList<InputDeviceInfo> currentDevices,
        string? gameVersion = null,
        DateTimeOffset? now = null)
    {
        CollectedProfile collected = Collect(profile, includeDrivingSettings, currentDevices, gameVersion);
        ControlPreset preset = _store.Create(
            name,
            collected.ControlsText,
            profile.Name,
            profile.Id,
            collected.GameVersion,
            collected.LocalSettings,
            collected.DrivingSettings,
            collected.Devices,
            now);

        return new SavePresetResult(preset, collected.Warnings);
    }

    /// <summary>
    /// Relê o perfil (controls.sii, config_local.cfg e, opcionalmente, ajustes de condução) e substitui
    /// o conteúdo de um preset existente — usado depois de mapear novos botões no perfil.
    /// </summary>
    public SavePresetResult UpdateFromProfile(
        ControlPreset preset,
        Ets2Profile profile,
        bool includeDrivingSettings,
        IReadOnlyList<InputDeviceInfo> currentDevices,
        string? gameVersion = null,
        DateTimeOffset? now = null)
    {
        ArgumentNullException.ThrowIfNull(preset);
        CollectedProfile collected = Collect(profile, includeDrivingSettings, currentDevices, gameVersion);

        // Se os ajustes de condução foram pedidos mas não puderam ser lidos agora, não apaga os que o preset já tinha.
        Dictionary<string, string> drivingSettings = collected.DrivingSettings;
        List<string> warnings = collected.Warnings;
        if (includeDrivingSettings && drivingSettings.Count == 0 && preset.DrivingSettings.Count > 0)
        {
            drivingSettings = new Dictionary<string, string>(preset.DrivingSettings, StringComparer.Ordinal);
            bool configMissing = warnings.Any(w => w.Contains("config.cfg não encontrado", StringComparison.Ordinal));
            warnings = warnings
                .Where(w => !w.Contains("config.cfg", StringComparison.Ordinal))
                .ToList();
            warnings.Add(configMissing
                ? "config.cfg não foi encontrado na pasta do jogo; os ajustes de condução que o preset já tinha foram mantidos."
                : "Nenhum ajuste de condução conhecido foi encontrado no config.cfg; os ajustes que o preset já tinha foram mantidos.");
        }

        ControlPreset updated = _store.Update(
            preset.Id,
            collected.ControlsText,
            profile.Name,
            profile.Id,
            collected.GameVersion,
            collected.LocalSettings,
            drivingSettings,
            collected.Devices,
            now);

        return new SavePresetResult(updated, warnings);
    }

    private CollectedProfile Collect(
        Ets2Profile profile,
        bool includeDrivingSettings,
        IReadOnlyList<InputDeviceInfo> currentDevices,
        string? gameVersion)
    {
        if (_gameProbe.IsRunning())
        {
            throw new GameRunningException();
        }

        if (!Directory.Exists(profile.DirectoryPath))
        {
            throw new PresetValidationException($"A pasta do perfil '{profile.Name}' não existe mais.");
        }

        string controlsPath = Path.Combine(profile.DirectoryPath, "controls.sii");
        if (!File.Exists(controlsPath))
        {
            throw new PresetValidationException(
                $"O perfil '{profile.Name}' ainda não tem controls.sii. Entre no perfil e abra Opções → Controles uma vez para o jogo criar o arquivo.");
        }

        ControlsDocument document;
        string controlsText;
        try
        {
            controlsText = TextFile.ReadText(controlsPath);
            document = ControlsParser.Parse(controlsText);
        }
        catch (Exception ex) when (ex is ControlsFormatException or IOException or UnauthorizedAccessException or System.Text.DecoderFallbackException)
        {
            throw new PresetValidationException($"Não foi possível ler o controls.sii de '{profile.Name}': {ex.Message}");
        }

        var warnings = new List<string>();

        string configLocalPath = Path.Combine(profile.DirectoryPath, "config_local.cfg");
        Dictionary<string, string> localSettings;
        if (File.Exists(configLocalPath))
        {
            try
            {
                localSettings = ConfigFile.ExtractKeys(TextFile.ReadText(configLocalPath), ConfigKeys.LocalControlKeys);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.DecoderFallbackException)
            {
                throw new PresetValidationException($"Não foi possível ler o config_local.cfg de '{profile.Name}': {ex.Message}");
            }

            List<string> missing = ConfigKeys.LocalControlKeys.Where(k => !localSettings.ContainsKey(k)).ToList();
            if (missing.Count > 0)
            {
                warnings.Add("Chaves ausentes no config_local.cfg (não serão incluídas): " + string.Join(", ", missing) + ".");
            }
        }
        else
        {
            localSettings = new Dictionary<string, string>(StringComparer.Ordinal);
            warnings.Add("config_local.cfg não encontrado no perfil; o preset terá apenas o controls.sii.");
        }

        var drivingSettings = new Dictionary<string, string>(StringComparer.Ordinal);
        if (includeDrivingSettings)
        {
            string configPath = Path.Combine(profile.HomePath, "config.cfg");
            if (File.Exists(configPath))
            {
                try
                {
                    drivingSettings = ConfigFile.ExtractKeys(TextFile.ReadText(configPath), ConfigKeys.DrivingAidKeys);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.DecoderFallbackException)
                {
                    warnings.Add($"Não foi possível ler config.cfg para ajustes de condução: {ex.Message}");
                }

                if (drivingSettings.Count == 0 && !warnings.Any(w => w.Contains("config.cfg", StringComparison.Ordinal)))
                {
                    warnings.Add("Nenhum ajuste de condução conhecido foi encontrado no config.cfg.");
                }
            }
            else
            {
                warnings.Add("config.cfg não encontrado na pasta do jogo; ajustes de condução não serão incluídos.");
            }
        }

        List<InputDeviceInfo> normalizedDevices = (currentDevices ?? Array.Empty<InputDeviceInfo>())
            .Select(d => d.Normalize())
            .Where(d => DeviceIdFormatter.IsGuid(d.InstanceGuid) && DeviceIdFormatter.IsGuid(d.ProductGuid))
            .ToList();

        var presetDevices = new List<PresetDeviceInfo>();
        foreach (ControlsDevice device in document.Devices)
        {
            InputDeviceInfo? connected = normalizedDevices.FirstOrDefault(d =>
                                           string.Equals(d.InstanceGuid, device.InstanceGuid, StringComparison.OrdinalIgnoreCase)
                                           && string.Equals(d.ProductGuid, device.ProductGuid, StringComparison.OrdinalIgnoreCase))
                                       ?? normalizedDevices.FirstOrDefault(d =>
                                           string.Equals(d.ProductGuid, device.ProductGuid, StringComparison.OrdinalIgnoreCase));

            presetDevices.Add(new PresetDeviceInfo
            {
                Slot = device.Slot,
                DeviceType = "di8",
                InstanceGuid = device.InstanceGuid,
                ProductGuid = device.ProductGuid,
                DisplayName = connected?.Name ?? $"{device.Slot} ({DeviceIdFormatter.FormatVidPid(device.ProductGuid)})",
            });
        }

        string version = string.IsNullOrWhiteSpace(gameVersion) ? GameVersionReader.Read(profile.HomePath) : gameVersion.Trim();
        return new CollectedProfile(
            controlsText,
            version,
            localSettings,
            drivingSettings,
            presetDevices,
            warnings);
    }

    private sealed record CollectedProfile(
        string ControlsText,
        string GameVersion,
        Dictionary<string, string> LocalSettings,
        Dictionary<string, string> DrivingSettings,
        List<PresetDeviceInfo> Devices,
        List<string> Warnings);
}
