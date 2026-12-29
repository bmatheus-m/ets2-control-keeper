using System.Text.RegularExpressions;
using Ets2ControlKeeper.Core.Config;
using Ets2ControlKeeper.Core.Utilities;

namespace Ets2ControlKeeper.Core.Game;

public static class GameVersionReader
{
    private static readonly Regex GameLogRegex = new(
        @"init ver\.(?<version>[0-9]+(?:\.[0-9]+)+[a-z]?)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex BackupFolderRegex = new(
        @"^steam_profiles\((?<version>[^)]+)\)\.bak$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    public static string Read(string homeDirectory)
    {
        try
        {
            string configPath = Path.Combine(homeDirectory, "config.cfg");
            if (File.Exists(configPath))
            {
                string? fromConfig = ConfigFile.ExtractValue(TextFile.ReadText(configPath), "g_game_version");
                if (!string.IsNullOrWhiteSpace(fromConfig))
                {
                    return fromConfig.Trim();
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.DecoderFallbackException)
        {
            // segue para as próximas fontes
        }

        try
        {
            string logPath = Path.Combine(homeDirectory, "game.log.txt");
            if (File.Exists(logPath))
            {
                using var stream = new FileStream(logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using var reader = new StreamReader(stream);
                string content = reader.ReadToEnd();
                Match match = GameLogRegex.Match(content);
                if (match.Success)
                {
                    return match.Groups["version"].Value;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // segue para a próxima fonte
        }

        try
        {
            if (Directory.Exists(homeDirectory))
            {
                foreach (string directory in Directory.EnumerateDirectories(homeDirectory, "steam_profiles(*).bak"))
                {
                    Match match = BackupFolderRegex.Match(Path.GetFileName(directory));
                    if (match.Success)
                    {
                        return match.Groups["version"].Value;
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // sem versão disponível
        }

        return "Desconhecida";
    }
}
