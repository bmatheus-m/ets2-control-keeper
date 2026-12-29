namespace Ets2ControlKeeper.Core.Game;

/// <summary>Localiza a pasta de dados do ETS2 ("Euro Truck Simulator 2" em Documentos).</summary>
public static class Ets2HomeLocator
{
    public const string FolderName = "Euro Truck Simulator 2";

    public static IReadOnlyList<string> BuildDefaultCandidates()
    {
        var candidates = new List<string>();

        void AddDocumentsRoot(string? documentsRoot)
        {
            if (string.IsNullOrWhiteSpace(documentsRoot))
            {
                return;
            }

            Add(candidates, Path.Combine(documentsRoot, FolderName));
        }

        AddDocumentsRoot(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));

        string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string localDocuments = Path.Combine(userProfile, "Documents");

        // Testa também o Documentos local caso Meus Documentos esteja redirecionado para OneDrive.
        AddDocumentsRoot(localDocuments);

        foreach (string? envName in new[] { "OneDrive", "OneDriveConsumer", "OneDriveCommercial" })
        {
            string? root = Environment.GetEnvironmentVariable(envName);
            if (string.IsNullOrWhiteSpace(root))
            {
                continue;
            }

            AddDocumentsRoot(Path.Combine(root, "Documents"));
            AddDocumentsRoot(Path.Combine(root, "Documentos"));
        }

        AddDocumentsRoot(Path.Combine(userProfile, "OneDrive", "Documents"));
        AddDocumentsRoot(Path.Combine(userProfile, "OneDrive", "Documentos"));
        return candidates;
    }

    public static string? Find(IEnumerable<string> candidates)
    {
        foreach (string candidate in candidates)
        {
            if (LooksLikeEts2Home(candidate))
            {
                return Path.GetFullPath(candidate);
            }
        }

        return null;
    }

    public static string? FindDefault() => Find(BuildDefaultCandidates());

    public static bool LooksLikeEts2Home(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
        {
            return false;
        }

        return File.Exists(Path.Combine(path, "config.cfg"))
               || Directory.Exists(Path.Combine(path, "profiles"))
               || Directory.Exists(Path.Combine(path, "steam_profiles"));
    }

    private static void Add(List<string> list, string path)
    {
        if (list.Any(existing => string.Equals(existing, path, StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        list.Add(path);
    }
}
