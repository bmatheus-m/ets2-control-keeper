using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Ets2ControlKeeper.Core.Models;
using Ets2ControlKeeper.Core.Utilities;

namespace Ets2ControlKeeper.Core.Backups;

/// <summary>
/// Backups ficam em %LocalAppData%\Ets2ControlKeeper\Backups\<id>\ e nunca dentro da pasta de saves.
/// </summary>
public sealed class BackupStore
{
    private static readonly Regex IdRegex = new(
        @"^[0-9]{8}-[0-9]{6}-[0-9]{3}-[0-9a-f]{8}$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly List<string> _lastErrors = new();

    public BackupStore(string rootDirectory)
    {
        RootDirectory = Path.GetFullPath(rootDirectory);
    }

    public string RootDirectory { get; }

    public IReadOnlyList<string> LastErrors => _lastErrors;

    public BackupManifest CreateBackup(
        string reason,
        string? presetId,
        string presetName,
        string strategyDescription,
        Ets2Profile target,
        IEnumerable<BackupTarget> targets,
        DateTimeOffset? now = null)
    {
        DateTimeOffset timestamp = (now ?? DateTimeOffset.UtcNow).ToUniversalTime();
        string id = $"{timestamp:yyyyMMdd-HHmmss-fff}-{Guid.NewGuid().ToString("N")[..8]}";
        string backupDir = Path.Combine(RootDirectory, id);
        string filesDir = Path.Combine(backupDir, "files");

        var manifest = new BackupManifest
        {
            Id = id,
            CreatedAtUtc = timestamp,
            Reason = reason,
            PresetId = presetId,
            PresetName = presetName,
            StrategyDescription = strategyDescription,
            TargetProfileName = target.Name,
            TargetProfileKind = target.Kind,
            TargetProfileFolder = target.Id,
            TargetProfileDirectory = Path.GetFullPath(target.DirectoryPath),
            HomeDirectory = Path.GetFullPath(target.HomePath),
        };

        Directory.CreateDirectory(filesDir);
        try
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (BackupTarget backupTarget in targets)
            {
                ValidateAllowedFileName(backupTarget.Scope, backupTarget.FileName);
                string expectedPath = backupTarget.Scope == BackupScope.Profile
                    ? Path.Combine(manifest.TargetProfileDirectory, backupTarget.FileName)
                    : Path.Combine(manifest.HomeDirectory, backupTarget.FileName);
                string actualPath = Path.GetFullPath(backupTarget.FullPath);
                if (!string.Equals(Path.GetFullPath(expectedPath), actualPath, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException(
                        $"Caminho de backup fora do destino permitido: {backupTarget.FullPath}");
                }

                string uniqueName = $"{backupTarget.Scope.ToString().ToLowerInvariant()}:{backupTarget.FileName}";
                if (!seen.Add(uniqueName))
                {
                    throw new InvalidOperationException($"Arquivo duplicado no backup: {uniqueName}");
                }

                var entry = new BackupFileEntry
                {
                    Scope = backupTarget.Scope,
                    FileName = backupTarget.FileName,
                    ExistedBefore = false,
                };

                if (File.Exists(actualPath))
                {
                    string backupFileName = backupTarget.Scope == BackupScope.Profile
                        ? backupTarget.FileName
                        : $"home_{backupTarget.FileName}";
                    string backupFilePath = Path.Combine(filesDir, backupFileName);
                    File.Copy(actualPath, backupFilePath, overwrite: true);
                    entry.ExistedBefore = true;
                    entry.BackupFileName = backupFileName;
                    entry.OriginalLength = new FileInfo(backupFilePath).Length;
                }

                manifest.Files.Add(entry);
            }

            TextFile.WriteTextAtomic(
                Path.Combine(backupDir, "manifest.json"),
                JsonSerializer.Serialize(manifest, JsonOptions));
            return manifest;
        }
        catch
        {
            TryDeleteDirectory(backupDir);
            throw;
        }
    }

    public IReadOnlyList<BackupManifest> List()
    {
        _lastErrors.Clear();
        var result = new List<BackupManifest>();
        if (!Directory.Exists(RootDirectory))
        {
            return result;
        }

        foreach (string directory in Directory.EnumerateDirectories(RootDirectory))
        {
            string folderName = Path.GetFileName(directory);
            string manifestPath = Path.Combine(directory, "manifest.json");
            try
            {
                if (!IdRegex.IsMatch(folderName))
                {
                    throw new InvalidDataException("Nome de pasta de backup inválido.");
                }

                if (!File.Exists(manifestPath))
                {
                    throw new InvalidDataException("manifest.json ausente.");
                }

                BackupManifest? manifest = JsonSerializer.Deserialize<BackupManifest>(
                    TextFile.ReadText(manifestPath),
                    JsonOptions);
                if (manifest is null)
                {
                    throw new InvalidDataException("manifest.json vazio.");
                }

                ValidateManifest(manifest, folderName);
                result.Add(manifest);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
            {
                _lastErrors.Add($"Backup '{folderName}' ignorado: {ex.Message}");
            }
        }

        return result
            .OrderByDescending(b => b.CreatedAtUtc)
            .ToList();
    }

    public string GetBackupFilePath(BackupManifest manifest, BackupFileEntry entry)
    {
        if (!IdRegex.IsMatch(manifest.Id))
        {
            throw new InvalidDataException("ID de backup inválido.");
        }

        if (!entry.ExistedBefore || string.IsNullOrWhiteSpace(entry.BackupFileName))
        {
            throw new InvalidDataException("Este arquivo não existia antes do backup.");
        }

        if (!IsSimpleFileName(entry.BackupFileName))
        {
            throw new InvalidDataException("Nome de arquivo de backup inválido.");
        }

        string path = Path.Combine(RootDirectory, manifest.Id, "files", entry.BackupFileName);
        if (!File.Exists(path))
        {
            throw new FileNotFoundException($"Arquivo de backup ausente: {entry.BackupFileName}", path);
        }

        return path;
    }

    public static string ResolveDestinationPath(BackupManifest manifest, BackupFileEntry entry)
    {
        ValidateAllowedFileName(entry.Scope, entry.FileName);
        ValidateManifest(manifest, manifest.Id);
        return entry.Scope == BackupScope.Profile
            ? Path.Combine(manifest.TargetProfileDirectory, entry.FileName)
            : Path.Combine(manifest.HomeDirectory, entry.FileName);
    }

    public static void ValidateManifest(BackupManifest manifest, string expectedFolderName)
    {
        if (!IdRegex.IsMatch(manifest.Id) || !string.Equals(manifest.Id, expectedFolderName, StringComparison.Ordinal))
        {
            throw new InvalidDataException("ID do manifesto não corresponde à pasta.");
        }

        string home = Path.GetFullPath(manifest.HomeDirectory);
        string profileDir = Path.GetFullPath(manifest.TargetProfileDirectory);
        string? profilesRoot = Path.GetDirectoryName(profileDir);
        string? actualHome = profilesRoot is null ? null : Path.GetDirectoryName(profilesRoot);
        string? profileRootName = profilesRoot is null ? null : Path.GetFileName(profilesRoot);

        if (string.IsNullOrEmpty(profilesRoot)
            || string.IsNullOrEmpty(actualHome)
            || !string.Equals(Path.GetFullPath(actualHome), home, StringComparison.OrdinalIgnoreCase)
            || (profileRootName != "profiles" && profileRootName != "steam_profiles")
            || !string.Equals(Path.GetFileName(profileDir), manifest.TargetProfileFolder, StringComparison.Ordinal)
            || !IsSimpleFileName(manifest.TargetProfileFolder))
        {
            throw new InvalidDataException("Destino do backup não é uma pasta de perfil válida do ETS2.");
        }

        bool kindMatches = manifest.TargetProfileKind == Ets2ProfileKind.SteamCloud
            ? profileRootName == "steam_profiles"
            : profileRootName == "profiles";
        if (!kindMatches)
        {
            throw new InvalidDataException("Tipo do perfil no backup não corresponde à pasta.");
        }

        if (manifest.Files.Count == 0)
        {
            throw new InvalidDataException("Backup sem arquivos.");
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (BackupFileEntry entry in manifest.Files)
        {
            ValidateAllowedFileName(entry.Scope, entry.FileName);
            if (!seen.Add($"{entry.Scope}:{entry.FileName}"))
            {
                throw new InvalidDataException("Arquivo duplicado no backup.");
            }

            if (entry.ExistedBefore)
            {
                if (string.IsNullOrWhiteSpace(entry.BackupFileName) || !IsSimpleFileName(entry.BackupFileName))
                {
                    throw new InvalidDataException("Arquivo de backup inválido no manifesto.");
                }
            }
        }
    }

    public static void ValidateAllowedFileName(BackupScope scope, string fileName)
    {
        if (!IsSimpleFileName(fileName))
        {
            throw new InvalidDataException($"Nome de arquivo inválido: {fileName}");
        }

        bool allowed = scope switch
        {
            BackupScope.Profile => fileName is "controls.sii" or "config_local.cfg",
            BackupScope.Home => fileName is "config.cfg",
            _ => false,
        };

        if (!allowed)
        {
            throw new InvalidDataException($"Backup não é permitido para '{fileName}'.");
        }
    }

    public static bool IsSimpleFileName(string value) =>
        !string.IsNullOrWhiteSpace(value)
        && value.IndexOfAny(Path.GetInvalidFileNameChars()) < 0
        && value != "."
        && value != ".."
        && !value.Contains('/')
        && !value.Contains('\\');

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch
        {
            // melhor esforço
        }
    }
}
