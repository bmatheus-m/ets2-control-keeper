using System.IO;
using System.Text;
using System.Text.Json;
using Ets2ControlKeeper.Core.Utilities;

namespace Ets2ControlKeeper.App.Services;

/// <summary>Pastas do aplicativo em %LocalAppData%\Ets2ControlKeeper (nunca dentro dos saves do jogo).</summary>
public sealed class AppPaths
{
    public AppPaths(string rootDirectory)
    {
        Root = Path.GetFullPath(rootDirectory);
        PresetsDirectory = Path.Combine(Root, "Presets");
        BackupsDirectory = Path.Combine(Root, "Backups");
        SettingsPath = Path.Combine(Root, "settings.json");
    }

    public static AppPaths Default => new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Ets2ControlKeeper"));

    public string Root { get; }

    public string PresetsDirectory { get; }

    public string BackupsDirectory { get; }

    public string SettingsPath { get; }
}

public sealed class AppSettings
{
    /// <summary>Pasta de dados do ETS2 escolhida pelo usuário; vazio = detectar automaticamente.</summary>
    public string? HomeDirectory { get; set; }
}

public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly string _path;
    private readonly List<string> _errors = new();

    public SettingsStore(string path)
    {
        _path = Path.GetFullPath(path);
    }

    public IReadOnlyList<string> LastErrors => _errors;

    public AppSettings Load()
    {
        _errors.Clear();
        if (!File.Exists(_path))
        {
            return new AppSettings();
        }

        try
        {
            AppSettings? settings = JsonSerializer.Deserialize<AppSettings>(TextFile.ReadText(_path), JsonOptions);
            return settings ?? new AppSettings();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or DecoderFallbackException)
        {
            _errors.Add($"settings.json inválido, usando padrões: {ex.Message}");
            return new AppSettings();
        }
    }

    public void Save(AppSettings settings)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        TextFile.WriteTextAtomic(_path, JsonSerializer.Serialize(settings, JsonOptions));
    }
}
