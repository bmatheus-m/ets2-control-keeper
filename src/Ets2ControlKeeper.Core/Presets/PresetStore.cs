using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Ets2ControlKeeper.Core.Models;
using Ets2ControlKeeper.Core.Sii;
using Ets2ControlKeeper.Core.Utilities;

namespace Ets2ControlKeeper.Core.Presets;

/// <summary>Armazena presets em %LocalAppData%\Ets2ControlKeeper\Presets\<id>\ (preset.json + controls.sii).</summary>
public sealed class PresetStore
{
    private static readonly Regex IdRegex = new(@"^[0-9a-f]{32}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly List<string> _lastErrors = new();

    public PresetStore(string rootDirectory)
    {
        RootDirectory = Path.GetFullPath(rootDirectory);
    }

    public string RootDirectory { get; }

    public IReadOnlyList<string> LastErrors => _lastErrors;

    public IReadOnlyList<ControlPreset> List()
    {
        _lastErrors.Clear();
        var result = new List<ControlPreset>();
        if (!Directory.Exists(RootDirectory))
        {
            return result;
        }

        foreach (string directory in Directory.EnumerateDirectories(RootDirectory))
        {
            string folderName = Path.GetFileName(directory);
            string metadataPath = Path.Combine(directory, "preset.json");
            try
            {
                if (!IdRegex.IsMatch(folderName) || !File.Exists(metadataPath))
                {
                    throw new InvalidDataException("Pasta de preset inválida.");
                }

                ControlPreset? preset = JsonSerializer.Deserialize<ControlPreset>(TextFile.ReadText(metadataPath), JsonOptions);
                if (preset is null)
                {
                    throw new InvalidDataException("Metadados vazios.");
                }

                ValidateLoadedPreset(preset, folderName, Path.Combine(directory, "controls.sii"));
                result.Add(preset);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException or DecoderFallbackException)
            {
                _lastErrors.Add($"Preset '{folderName}' ignorado: {ex.Message}");
            }
        }

        return result
            .OrderByDescending(p => p.CreatedAtUtc)
            .ToList();
    }

    public ControlPreset Create(
        string name,
        string controlsText,
        string sourceProfileName,
        string sourceProfileFolder,
        string gameVersion,
        IReadOnlyDictionary<string, string> localSettings,
        IReadOnlyDictionary<string, string> drivingSettings,
        IReadOnlyList<PresetDeviceInfo> devices,
        DateTimeOffset? now = null)
    {
        string trimmedName = ValidateName(name);
        ControlsDocument document = ControlsParser.Parse(controlsText);
        string id = Guid.NewGuid().ToString("N");
        DateTimeOffset timestamp = (now ?? DateTimeOffset.UtcNow).ToUniversalTime();

        List<string> existingNames = List()
            .Select(p => p.Name)
            .ToList();
        string uniqueName = MakeUniqueName(trimmedName, existingNames);

        var preset = new ControlPreset
        {
            Id = id,
            Name = uniqueName,
            CreatedAtUtc = timestamp,
            UpdatedAtUtc = timestamp,
            SourceProfileName = sourceProfileName ?? string.Empty,
            SourceProfileFolder = sourceProfileFolder ?? string.Empty,
            GameVersion = gameVersion ?? "Desconhecida",
            ControlsVersion = document.Version,
            ControlsLineCount = document.DeclaredLineCount,
            ControlsFileSha256 = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(controlsText))),
            LocalSettings = new Dictionary<string, string>(localSettings, StringComparer.Ordinal),
            DrivingSettings = new Dictionary<string, string>(drivingSettings, StringComparer.Ordinal),
            Devices = devices.Select(CloneDevice).ToList(),
        };

        string presetDir = Path.Combine(RootDirectory, id);
        try
        {
            Directory.CreateDirectory(presetDir);
            TextFile.WriteTextAtomic(Path.Combine(presetDir, "controls.sii"), controlsText);
            TextFile.WriteTextAtomic(Path.Combine(presetDir, "preset.json"), JsonSerializer.Serialize(preset, JsonOptions));
            return preset;
        }
        catch
        {
            try
            {
                if (Directory.Exists(presetDir))
                {
                    Directory.Delete(presetDir, recursive: true);
                }
            }
            catch
            {
                // melhor esforço
            }

            throw;
        }
    }

    /// <summary>
    /// Substitui o controls.sii e os metadados de um preset existente, mantendo ID, nome e data de criação.
    /// As duas gravações são atômicas; se a segunda falhar, a primeira é revertida.
    /// </summary>
    public ControlPreset Update(
        string presetId,
        string controlsText,
        string sourceProfileName,
        string sourceProfileFolder,
        string gameVersion,
        IReadOnlyDictionary<string, string> localSettings,
        IReadOnlyDictionary<string, string> drivingSettings,
        IReadOnlyList<PresetDeviceInfo> devices,
        DateTimeOffset? now = null)
    {
        ValidateId(presetId);
        ControlsDocument document = ControlsParser.Parse(controlsText);
        string presetDir = GetPresetDirectory(presetId);
        string metadataPath = Path.Combine(presetDir, "preset.json");
        string controlsPath = Path.Combine(presetDir, "controls.sii");
        if (!Directory.Exists(presetDir) || !File.Exists(metadataPath))
        {
            throw new PresetValidationException("O preset selecionado não existe mais. Atualize a lista de presets.");
        }

        ControlPreset? existing;
        byte[] oldMetadataBytes;
        byte[]? oldControlsBytes;
        try
        {
            oldMetadataBytes = File.ReadAllBytes(metadataPath);
            existing = JsonSerializer.Deserialize<ControlPreset>(TextFile.ReadText(metadataPath), JsonOptions);
            oldControlsBytes = File.Exists(controlsPath) ? File.ReadAllBytes(controlsPath) : null;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or DecoderFallbackException)
        {
            throw new PresetValidationException($"Não foi possível ler o preset selecionado: {ex.Message}");
        }

        if (existing is null || !string.Equals(existing.Id, presetId, StringComparison.Ordinal))
        {
            throw new PresetValidationException("Os metadados do preset selecionado estão inválidos.");
        }

        DateTimeOffset timestamp = (now ?? DateTimeOffset.UtcNow).ToUniversalTime();
        existing.UpdatedAtUtc = timestamp;
        existing.SourceProfileName = sourceProfileName ?? string.Empty;
        existing.SourceProfileFolder = sourceProfileFolder ?? string.Empty;
        existing.GameVersion = gameVersion ?? "Desconhecida";
        existing.ControlsVersion = document.Version;
        existing.ControlsLineCount = document.DeclaredLineCount;
        existing.ControlsFileSha256 = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(controlsText)));
        existing.LocalSettings = new Dictionary<string, string>(localSettings, StringComparer.Ordinal);
        existing.DrivingSettings = new Dictionary<string, string>(drivingSettings, StringComparer.Ordinal);
        existing.Devices = devices.Select(CloneDevice).ToList();

        try
        {
            TextFile.WriteTextAtomic(controlsPath, controlsText);
            TextFile.WriteTextAtomic(metadataPath, JsonSerializer.Serialize(existing, JsonOptions));
        }
        catch
        {
            try
            {
                if (oldControlsBytes is not null)
                {
                    TextFile.WriteBytesAtomic(controlsPath, oldControlsBytes);
                }
                else if (File.Exists(controlsPath))
                {
                    File.Delete(controlsPath);
                }

                TextFile.WriteBytesAtomic(metadataPath, oldMetadataBytes);
            }
            catch
            {
                // melhor esforço: o erro original é propagado
            }

            throw;
        }

        return existing;
    }

    public string LoadControlsText(string presetId)
    {
        ValidateId(presetId);
        string controlsPath = Path.Combine(GetPresetDirectory(presetId), "controls.sii");
        if (!File.Exists(controlsPath))
        {
            throw new FileNotFoundException("controls.sii do preset não encontrado.", controlsPath);
        }

        return TextFile.ReadText(controlsPath);
    }

    public void Delete(string presetId)
    {
        ValidateId(presetId);
        string directory = GetPresetDirectory(presetId);
        string rootWithSeparator = RootDirectory.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!directory.StartsWith(rootWithSeparator, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Caminho de preset inválido.");
        }

        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    public string GetPresetDirectory(string presetId)
    {
        ValidateId(presetId);
        return Path.Combine(RootDirectory, presetId);
    }

    private static void ValidateLoadedPreset(ControlPreset preset, string folderName, string controlsPath)
    {
        if (!string.Equals(preset.Id, folderName, StringComparison.Ordinal))
        {
            throw new InvalidDataException("ID do preset não corresponde à pasta.");
        }

        if (string.IsNullOrWhiteSpace(preset.Name))
        {
            throw new InvalidDataException("Preset sem nome.");
        }

        if (preset.ControlsVersion <= 0 || preset.ControlsLineCount <= 0)
        {
            throw new InvalidDataException("Metadados de controles inválidos.");
        }

        if (!File.Exists(controlsPath) || new FileInfo(controlsPath).Length == 0)
        {
            throw new InvalidDataException("controls.sii ausente.");
        }

        preset.LocalSettings ??= new Dictionary<string, string>(StringComparer.Ordinal);
        preset.DrivingSettings ??= new Dictionary<string, string>(StringComparer.Ordinal);
        preset.Devices ??= new List<PresetDeviceInfo>();
        preset.SourceProfileName ??= string.Empty;
        preset.SourceProfileFolder ??= string.Empty;
        preset.GameVersion ??= "Desconhecida";
    }

    private static string ValidateName(string name)
    {
        string trimmed = (name ?? string.Empty).Trim();
        if (trimmed.Length == 0)
        {
            throw new PresetValidationException("Digite um nome para o preset.");
        }

        if (trimmed.Length > 100)
        {
            throw new PresetValidationException("O nome do preset deve ter no máximo 100 caracteres.");
        }

        if (trimmed.Any(char.IsControl))
        {
            throw new PresetValidationException("O nome do preset contém caracteres inválidos.");
        }

        return trimmed;
    }

    private static string MakeUniqueName(string baseName, IEnumerable<string> existingNames)
    {
        var names = new HashSet<string>(existingNames, StringComparer.CurrentCultureIgnoreCase);
        if (!names.Contains(baseName))
        {
            return baseName;
        }

        for (int suffix = 2; ; suffix++)
        {
            string candidate = $"{baseName} ({suffix})";
            if (!names.Contains(candidate))
            {
                return candidate;
            }
        }
    }

    private static void ValidateId(string presetId)
    {
        if (string.IsNullOrWhiteSpace(presetId) || !IdRegex.IsMatch(presetId))
        {
            throw new ArgumentException("ID de preset inválido.", nameof(presetId));
        }
    }

    private static PresetDeviceInfo CloneDevice(PresetDeviceInfo device) => new()
    {
        Slot = device.Slot,
        DeviceType = device.DeviceType,
        InstanceGuid = DeviceIdFormatter.NormalizeGuid(device.InstanceGuid),
        ProductGuid = DeviceIdFormatter.NormalizeGuid(device.ProductGuid),
        DisplayName = device.DisplayName,
    };
}
