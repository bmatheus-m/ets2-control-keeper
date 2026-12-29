using System.Globalization;
using System.Windows.Media;
using Ets2ControlKeeper.Core.Config;
using Ets2ControlKeeper.Core.Models;

namespace Ets2ControlKeeper.App.Presentation;

internal static class Palette
{
    public static readonly Brush Accent = Make("#F59E0B");
    public static readonly Brush AccentSoft = Make("#2C2312");
    public static readonly Brush TextPrimary = Make("#F1F4F8");
    public static readonly Brush TextSecondary = Make("#A9B3C1");
    public static readonly Brush TextMuted = Make("#7C8797");
    public static readonly Brush Success = Make("#34D399");
    public static readonly Brush SuccessSoft = Make("#12291F");
    public static readonly Brush Warning = Make("#FBBF24");
    public static readonly Brush WarningSoft = Make("#2B2413");
    public static readonly Brush Danger = Make("#F87171");
    public static readonly Brush DangerSoft = Make("#2F1719");
    public static readonly Brush Info = Make("#60A5FA");
    public static readonly Brush InfoSoft = Make("#15243A");
    public static readonly Brush SurfaceAlt = Make("#1E2530");
    public static readonly Brush SurfaceHover = Make("#262F3C");

    private static Brush Make(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }
}

internal static class Formatting
{
    public static string LocalDate(DateTimeOffset utc) =>
        utc.ToLocalTime().ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);

    public static string FileSize(long bytes)
    {
        if (bytes < 1024)
        {
            return $"{bytes} bytes";
        }

        return $"{bytes / 1024.0:0.0} KB";
    }
}

internal sealed class ProfileRow
{
    public ProfileRow(Ets2Profile profile)
    {
        Profile = profile;
    }

    public Ets2Profile Profile { get; }

    public string Key => $"{(Profile.Kind == Ets2ProfileKind.SteamCloud ? "steam" : "local")}:{Profile.Id}";

    public string Name => Profile.Name;

    public string Initial => string.IsNullOrWhiteSpace(Profile.Name) ? "?" : Profile.Name.Trim()[..1].ToUpperInvariant();

    public string KindLabel => Profile.KindLabel;

    public Brush KindForeground => Profile.Kind == Ets2ProfileKind.SteamCloud ? Palette.Info : Palette.TextSecondary;

    public Brush KindBackground => Profile.Kind == Ets2ProfileKind.SteamCloud ? Palette.InfoSoft : Palette.SurfaceHover;

    public Brush AvatarBackground => Profile.Kind == Ets2ProfileKind.SteamCloud ? Palette.InfoSoft : Palette.AccentSoft;

    public Brush AvatarForeground => Profile.Kind == Ets2ProfileKind.SteamCloud ? Palette.Info : Palette.Accent;

    public string ControlsStatus => Profile.ControlsStatusLabel;

    public Brush ControlsBrush => !Profile.HasControlsFile
        ? Palette.TextMuted
        : Profile.ControlsValid ? Palette.Success : Palette.Danger;

    public string Tooltip =>
        $"Perfil: {Profile.Name}\nTipo: {Profile.KindLabel}\nPasta: {Profile.DirectoryPath}\nControls: {Profile.ControlsStatusLabel}";
}

internal sealed class PresetRow
{
    public PresetRow(ControlPreset preset)
    {
        Preset = preset;
    }

    public ControlPreset Preset { get; }

    public string Name => Preset.Name;

    public string Subtitle
    {
        get
        {
            string origin = string.IsNullOrWhiteSpace(Preset.SourceProfileName) ? "origem desconhecida" : Preset.SourceProfileName;
            return $"{origin} · {Preset.Devices.Count} disp. · {Formatting.LocalDate(Preset.CreatedAtUtc)}";
        }
    }

    public string VersionBadge => $"v{Preset.ControlsVersion}";

    public string Tooltip =>
        $"Preset: {Preset.Name}\nSalvo em: {Formatting.LocalDate(Preset.CreatedAtUtc)}\nOrigem: {Preset.SourceProfileName}\ncontrols.sii v{Preset.ControlsVersion} ({Preset.ControlsLineCount} linhas)";
}

internal sealed class BackupRow
{
    public BackupRow(BackupManifest manifest)
    {
        Manifest = manifest;
    }

    public BackupManifest Manifest { get; }

    public string Title => Manifest.Reason;

    public string Subtitle
    {
        get
        {
            string files = string.Join(", ", Manifest.Files.Select(f => f.FileName));
            return string.IsNullOrWhiteSpace(Manifest.PresetName)
                ? $"{Manifest.TargetProfileName} · {files}"
                : $"{Manifest.TargetProfileName} · {Manifest.PresetName} · {files}";
        }
    }

    public string DateLabel => Formatting.LocalDate(Manifest.CreatedAtUtc);

    public string Tooltip =>
        $"Backup {Manifest.Id}\nCriado em {Formatting.LocalDate(Manifest.CreatedAtUtc)}\nPerfil: {Manifest.TargetProfileName}\nEstratégia: {Manifest.StrategyDescription}";
}

internal sealed record KeyValueRow(string Key, string Label, string Value);

internal sealed record DetailDeviceRow(string Slot, string Name, string VidPid);

internal sealed record BackupFileRow(string FileName, string ScopeLabel, string StatusLabel, Brush StatusForeground, Brush StatusBackground);
