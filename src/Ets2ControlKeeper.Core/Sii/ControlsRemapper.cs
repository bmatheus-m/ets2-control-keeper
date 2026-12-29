using Ets2ControlKeeper.Core.Models;

namespace Ets2ControlKeeper.Core.Sii;

/// <summary>
/// Atualiza os GUIDs de instância quando um dispositivo mudou de porta USB.
/// O GUID de produto identifica o modelo; a instância é a porta/conexão atual.
/// </summary>
public static class ControlsRemapper
{
    public static ControlsRemapResult Remap(
        ControlsDocument presetDocument,
        IReadOnlyList<InputDeviceInfo> currentDevices,
        IReadOnlyList<PresetDeviceInfo>? presetDevices = null)
    {
        List<InputDeviceInfo> normalized = currentDevices
            .Select(d => d.Normalize())
            .Where(d => DeviceIdFormatter.IsGuid(d.InstanceGuid) && DeviceIdFormatter.IsGuid(d.ProductGuid))
            .GroupBy(d => (d.InstanceGuid, d.ProductGuid))
            .Select(g => g.First())
            .ToList();

        var replacements = new Dictionary<string, string>(StringComparer.Ordinal);
        var statuses = new List<DeviceRemapStatus>();

        foreach (ControlsDevice device in presetDocument.Devices)
        {
            List<InputDeviceInfo> sameInstance = normalized
                .Where(d => string.Equals(d.InstanceGuid, device.InstanceGuid, StringComparison.OrdinalIgnoreCase)
                            && string.Equals(d.ProductGuid, device.ProductGuid, StringComparison.OrdinalIgnoreCase))
                .ToList();

            List<InputDeviceInfo> sameProduct = normalized
                .Where(d => string.Equals(d.ProductGuid, device.ProductGuid, StringComparison.OrdinalIgnoreCase))
                .ToList();

            string displayName = ResolveDisplayName(device, presetDevices, sameInstance, sameProduct);
            RemapStatus status;
            string effectiveInstance = device.InstanceGuid;
            int candidateCount = sameProduct.Count;

            if (sameInstance.Count > 0)
            {
                status = RemapStatus.Same;
            }
            else if (sameProduct.Count == 1)
            {
                status = RemapStatus.Updated;
                effectiveInstance = sameProduct[0].InstanceGuid;
                string expression = $"di8.'{effectiveInstance}|{device.ProductGuid}'";
                string content = ControlsParser.BuildContent("device", device.Slot, $"`{expression}`");
                replacements[device.Line.LogicalKey] = content;
            }
            else if (sameProduct.Count > 1)
            {
                status = RemapStatus.Ambiguous;
            }
            else
            {
                status = RemapStatus.NotFound;
            }

            statuses.Add(new DeviceRemapStatus(
                device.Slot,
                displayName,
                device.InstanceGuid,
                device.ProductGuid,
                effectiveInstance,
                status,
                candidateCount));
        }

        string text = replacements.Count == 0
            ? presetDocument.OriginalText
            : presetDocument.RenderWithReplacements(replacements);

        return new ControlsRemapResult(text, statuses);
    }

    private static string ResolveDisplayName(
        ControlsDevice device,
        IReadOnlyList<PresetDeviceInfo>? presetDevices,
        IReadOnlyList<InputDeviceInfo> sameInstance,
        IReadOnlyList<InputDeviceInfo> sameProduct)
    {
        PresetDeviceInfo? fromPreset = presetDevices?.FirstOrDefault(p =>
            string.Equals(p.Slot, device.Slot, StringComparison.OrdinalIgnoreCase)
            && (string.Equals(p.ProductGuid, device.ProductGuid, StringComparison.OrdinalIgnoreCase)
                || DeviceIdFormatter.NormalizeGuid(p.ProductGuid) == device.ProductGuid));

        if (!string.IsNullOrWhiteSpace(fromPreset?.DisplayName))
        {
            return fromPreset.DisplayName.Trim();
        }

        InputDeviceInfo? current = sameInstance.FirstOrDefault() ?? sameProduct.FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(current?.Name))
        {
            return current.Name.Trim();
        }

        return $"{device.Slot} ({DeviceIdFormatter.FormatVidPid(device.ProductGuid)})";
    }
}
