namespace Ets2ControlKeeper.Core.Models;

/// <summary>Dispositivo DirectInput conectado no momento (GUIDs normalizados em maiúsculas, com chaves).</summary>
public sealed record InputDeviceInfo(string InstanceGuid, string ProductGuid, string Name)
{
    public string VidPidLabel => DeviceIdFormatter.FormatVidPid(ProductGuid);

    public InputDeviceInfo Normalize() => this with
    {
        InstanceGuid = DeviceIdFormatter.NormalizeGuid(InstanceGuid),
        ProductGuid = DeviceIdFormatter.NormalizeGuid(ProductGuid),
        Name = string.IsNullOrWhiteSpace(Name) ? "Dispositivo sem nome" : Name.Trim(),
    };
}

public static class DeviceIdFormatter
{
    public static string NormalizeGuid(string guid)
    {
        if (!Guid.TryParse(guid, out Guid parsed))
        {
            return guid.Trim().ToUpperInvariant();
        }

        return parsed.ToString("B").ToUpperInvariant();
    }

    public static bool IsGuid(string value) => Guid.TryParse(value, out _);

    /// <summary>No GUID de produto do DirectInput o primeiro DWORD contém PID (4 hex) seguido de VID (4 hex).</summary>
    public static string FormatVidPid(string productGuid)
    {
        if (!Guid.TryParse(productGuid, out Guid parsed))
        {
            return "VID/PID desconhecido";
        }

        string hex = parsed.ToString("N").ToUpperInvariant();
        if (hex.Length < 8)
        {
            return "VID/PID desconhecido";
        }

        string pid = hex[..4];
        string vid = hex[4..8];
        return $"VID {vid} · PID {pid}";
    }
}
