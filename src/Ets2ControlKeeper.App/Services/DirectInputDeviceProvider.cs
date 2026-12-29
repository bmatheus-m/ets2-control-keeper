using Ets2ControlKeeper.Core.Models;
using Vortice.DirectInput;

namespace Ets2ControlKeeper.App.Services;

public sealed record DeviceScanResult(IReadOnlyList<InputDeviceInfo> Devices, string? Error);

/// <summary>Enumera controles de jogo (volantes, pedais, joysticks) via DirectInput 8.</summary>
public sealed class DirectInputDeviceProvider
{
    public DeviceScanResult Scan()
    {
        try
        {
            using IDirectInput8 directInput = DInput.DirectInput8Create();
            var found = directInput.GetDevices(DeviceClass.GameControl, DeviceEnumerationFlags.AttachedOnly);
            var devices = new List<InputDeviceInfo>();
            foreach (DeviceInstance device in found)
            {
                devices.Add(Describe(device));
            }

            return new DeviceScanResult(devices, null);
        }
        catch (Exception ex)
        {
            return new DeviceScanResult(Array.Empty<InputDeviceInfo>(), ex.Message);
        }
    }

    /// <summary>Converte a instância DirectInput no modelo usado pelo restante do programa.</summary>
    internal static InputDeviceInfo Describe(DeviceInstance device)
    {
        string instance = DeviceIdFormatter.NormalizeGuid(device.InstanceGuid.ToString());
        string product = DeviceIdFormatter.NormalizeGuid(device.ProductGuid.ToString());
        string name = !string.IsNullOrWhiteSpace(device.InstanceName)
            ? device.InstanceName
            : !string.IsNullOrWhiteSpace(device.ProductName)
                ? device.ProductName
                : "Dispositivo DirectInput";

        return new InputDeviceInfo(instance, product, name).Normalize();
    }
}
