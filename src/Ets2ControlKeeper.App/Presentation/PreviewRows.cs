using System.Windows.Media;
using Ets2ControlKeeper.Core.Models;

namespace Ets2ControlKeeper.App.Presentation;

internal sealed class RemapRow
{
    public required string Slot { get; init; }

    public required string Name { get; init; }

    public required string StatusLabel { get; init; }

    public required Brush StatusForeground { get; init; }

    public required Brush StatusBackground { get; init; }

    public required string Detail { get; init; }

    public required string VidPid { get; init; }
}

/// <summary>Monta a linha de status de um dispositivo (reutilizada nas prévias de aplicação de preset e de mapeamento).</summary>
internal static class RemapRows
{
    public static RemapRow Build(DeviceRemapStatus device)
    {
        string label;
        Brush foreground;
        Brush background;
        string detail;
        switch (device.Status)
        {
            case RemapStatus.Same:
                label = "Conectado";
                foreground = Palette.Success;
                background = Palette.SuccessSoft;
                detail = $"Instância atual: {device.EffectiveInstanceGuid}";
                break;
            case RemapStatus.Updated:
                label = "GUID atualizado";
                foreground = Palette.Accent;
                background = Palette.AccentSoft;
                detail = $"Instância: {device.OldInstanceGuid} → {device.EffectiveInstanceGuid}";
                break;
            case RemapStatus.Ambiguous:
                label = "Ambíguo";
                foreground = Palette.Warning;
                background = Palette.WarningSoft;
                detail = $"GUID mantido ({device.OldInstanceGuid}): {device.CandidateCount} dispositivos conectados com o mesmo ID de produto.";
                break;
            default:
                label = "Não encontrado";
                foreground = Palette.Danger;
                background = Palette.DangerSoft;
                detail = $"GUID mantido ({device.OldInstanceGuid}): conecte o dispositivo antes de usar o perfil.";
                break;
        }

        return new RemapRow
        {
            Slot = device.Slot,
            Name = device.DisplayName,
            StatusLabel = label,
            StatusForeground = foreground,
            StatusBackground = background,
            Detail = detail,
            VidPid = DeviceIdFormatter.FormatVidPid(device.ProductGuid),
        };
    }
}

internal sealed class FileRow
{
    public required string Title { get; init; }

    public required string Summary { get; init; }

    public required string Pill { get; init; }

    public required Brush PillForeground { get; init; }

    public required Brush PillBackground { get; init; }
}

internal sealed class ChangeRow
{
    public required string Label { get; init; }

    public required string Key { get; init; }

    public required string OldValue { get; init; }

    public required string NewValue { get; init; }
}
