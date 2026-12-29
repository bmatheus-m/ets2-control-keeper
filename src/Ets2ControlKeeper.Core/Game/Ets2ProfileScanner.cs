using System.Text;
using Ets2ControlKeeper.Core.Models;
using Ets2ControlKeeper.Core.Sii;
using Ets2ControlKeeper.Core.Utilities;

namespace Ets2ControlKeeper.Core.Game;

public sealed record ProfileScanResult(
    IReadOnlyList<Ets2Profile> Profiles,
    IReadOnlyList<string> Errors);

public static class Ets2ProfileScanner
{
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    public static ProfileScanResult Scan(string homeDirectory)
    {
        var profiles = new List<Ets2Profile>();
        var errors = new List<string>();

        if (string.IsNullOrWhiteSpace(homeDirectory) || !Directory.Exists(homeDirectory))
        {
            errors.Add("Pasta do ETS2 não encontrada.");
            return new ProfileScanResult(profiles, errors);
        }

        ScanRoot(Path.Combine(homeDirectory, "steam_profiles"), Ets2ProfileKind.SteamCloud, homeDirectory, profiles, errors);
        ScanRoot(Path.Combine(homeDirectory, "profiles"), Ets2ProfileKind.Local, homeDirectory, profiles, errors);

        return new ProfileScanResult(
            profiles
                .OrderBy(p => p.Kind == Ets2ProfileKind.SteamCloud ? 0 : 1)
                .ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList(),
            errors);
    }

    /// <summary>Nomes de perfil são gravados como UTF-8 em hexadecimal (ex.: 44726167686F756C = Draghoul).</summary>
    public static string? TryDecodeHexName(string folderName)
    {
        if (string.IsNullOrWhiteSpace(folderName) || folderName.Length % 2 != 0)
        {
            return null;
        }

        if (!folderName.All(Uri.IsHexDigit))
        {
            return null;
        }

        try
        {
            byte[] bytes = Convert.FromHexString(folderName);
            string decoded = StrictUtf8.GetString(bytes);
            if (string.IsNullOrWhiteSpace(decoded) || decoded.Any(char.IsControl))
            {
                return null;
            }

            return decoded.Trim();
        }
        catch (Exception ex) when (ex is FormatException or DecoderFallbackException)
        {
            return null;
        }
    }

    private static void ScanRoot(
        string root,
        Ets2ProfileKind kind,
        string homeDirectory,
        List<Ets2Profile> profiles,
        List<string> errors)
    {
        if (!Directory.Exists(root))
        {
            return;
        }

        IEnumerable<string> directories;
        try
        {
            directories = Directory.EnumerateDirectories(root).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            errors.Add($"Não foi possível listar '{root}': {ex.Message}");
            return;
        }

        foreach (string directory in directories)
        {
            string folderName = Path.GetFileName(directory);
            if (!Backups.BackupStore.IsSimpleFileName(folderName))
            {
                continue;
            }

            try
            {
                string displayName = TryDecodeHexName(folderName) ?? folderName;
                string controlsPath = Path.Combine(directory, "controls.sii");
                string configLocalPath = Path.Combine(directory, "config_local.cfg");
                bool hasControls = File.Exists(controlsPath);
                bool controlsValid = false;
                int? version = null;
                int? lineCount = null;

                if (hasControls)
                {
                    try
                    {
                        ControlsDocument document = ControlsParser.Parse(TextFile.ReadText(controlsPath));
                        controlsValid = true;
                        version = document.Version;
                        lineCount = document.DeclaredLineCount;
                    }
                    catch (Exception ex) when (ex is ControlsFormatException or IOException or UnauthorizedAccessException or DecoderFallbackException)
                    {
                        controlsValid = false;
                    }
                }

                DateTime? lastWrite = null;
                if (File.Exists(controlsPath))
                {
                    lastWrite = File.GetLastWriteTimeUtc(controlsPath);
                }
                else if (File.Exists(configLocalPath))
                {
                    lastWrite = File.GetLastWriteTimeUtc(configLocalPath);
                }
                else
                {
                    lastWrite = Directory.GetLastWriteTimeUtc(directory);
                }

                profiles.Add(new Ets2Profile(
                    folderName,
                    displayName,
                    kind,
                    Path.GetFullPath(directory),
                    Path.GetFullPath(homeDirectory),
                    hasControls,
                    controlsValid,
                    version,
                    lineCount,
                    File.Exists(configLocalPath),
                    lastWrite));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                errors.Add($"Perfil '{folderName}' ignorado: {ex.Message}");
            }
        }
    }
}
