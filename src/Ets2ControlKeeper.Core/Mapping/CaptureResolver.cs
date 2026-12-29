using Ets2ControlKeeper.Core.Models;
using Ets2ControlKeeper.Core.Sii;

namespace Ets2ControlKeeper.Core.Mapping;

public enum CaptureResolutionStatus
{
    /// <summary>O dispositivo é exatamente o declarado no slot (mesma instância e mesmo produto).</summary>
    SameInstance,

    /// <summary>Mesmo produto, instância diferente: o dispositivo provavelmente mudou de porta USB.</summary>
    MovedInstance,

    /// <summary>Mais de um slot do controls.sii usa o mesmo ID de produto.</summary>
    Ambiguous,

    /// <summary>Nenhum slot do controls.sii declara este dispositivo.</summary>
    NotDeclared,
}

public sealed record CaptureResolution(CaptureResolutionStatus Status, string? Slot, int CandidateCount)
{
    public bool IsResolved => Slot is not null;
}

/// <summary>Descobre em qual slot (joy, joy2…) do controls.sii um dispositivo DirectInput capturado deve ser gravado.</summary>
public static class CaptureResolver
{
    public static CaptureResolution Resolve(InputDeviceInfo device, IReadOnlyList<ControlsDevice> declared)
    {
        ArgumentNullException.ThrowIfNull(device);
        declared ??= Array.Empty<ControlsDevice>();
        InputDeviceInfo normalized = device.Normalize();

        List<ControlsDevice> sameInstance = declared
            .Where(d => string.Equals(d.InstanceGuid, normalized.InstanceGuid, StringComparison.OrdinalIgnoreCase)
                        && string.Equals(d.ProductGuid, normalized.ProductGuid, StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (sameInstance.Count > 0)
        {
            return new CaptureResolution(CaptureResolutionStatus.SameInstance, sameInstance[0].Slot, sameInstance.Count);
        }

        List<ControlsDevice> sameProduct = declared
            .Where(d => string.Equals(d.ProductGuid, normalized.ProductGuid, StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (sameProduct.Count == 1)
        {
            return new CaptureResolution(CaptureResolutionStatus.MovedInstance, sameProduct[0].Slot, 1);
        }

        return sameProduct.Count > 1
            ? new CaptureResolution(CaptureResolutionStatus.Ambiguous, null, sameProduct.Count)
            : new CaptureResolution(CaptureResolutionStatus.NotDeclared, null, 0);
    }

    public static string? DescribeFailure(InputDeviceInfo device, CaptureResolution resolution)
    {
        string name = string.IsNullOrWhiteSpace(device.Name) ? "Dispositivo DirectInput" : device.Name;
        return resolution.Status switch
        {
            CaptureResolutionStatus.Ambiguous =>
                $"Há {resolution.CandidateCount} slots no controls.sii com o mesmo ID de produto de \"{name}\"; não dá para saber em qual gravar. Reconecte o dispositivo ou use a aba Controles.",
            CaptureResolutionStatus.NotDeclared =>
                $"O dispositivo \"{name}\" não está declarado no controls.sii deste perfil. Aplique um preset que inclua esse dispositivo (aba Controles) ou conecte-o antes de abrir Opções → Controles no jogo.",
            _ => null,
        };
    }
}
