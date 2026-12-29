using Ets2ControlKeeper.Core.Mapping;
using Ets2ControlKeeper.Core.Models;
using Vortice.DirectInput;

namespace Ets2ControlKeeper.App.Services;

public enum CaptureSignalKind
{
    Button,
    PointOfView,

    /// <summary>POV inclinado na diagonal: o ETS2 não tem token cardinal para isso, então a captura continua aguardando.</summary>
    DiagonalPov,
}

/// <summary>Pressão nova (borda de subida) de um botão ou movimento novo de um POV em um dispositivo DirectInput.</summary>
public sealed record CaptureSignal(
    InputDeviceInfo Device,
    CaptureSignalKind Kind,
    int Number,
    string? Direction,
    int RawValue);

/// <summary>
/// Sessão de captura ao vivo via DirectInput 8: adquire todos os controles de jogo conectados que tenham
/// botões ou POVs e, a cada <see cref="Poll"/>, devolve apenas os eventos novos (botão que acabou de ser
/// pressionado ou POV que acabou de sair do centro). Deve ser usada na thread de UI: o timer fica no chamador.
/// </summary>
public sealed class DirectInputCaptureSession : IDisposable
{
    private readonly IDirectInput8? _directInput;
    private readonly List<CapturedDevice> _devices;
    private readonly List<string> _warnings;
    private bool _disposed;

    private DirectInputCaptureSession(IDirectInput8? directInput, List<CapturedDevice> devices, List<string> warnings)
    {
        _directInput = directInput;
        _devices = devices;
        _warnings = warnings;
    }

    public int DeviceCount => _devices.Count;

    /// <summary>Nomes dos dispositivos monitorados (para exibir na interface).</summary>
    public IReadOnlyList<string> DeviceNames => _devices.Select(d => d.Info.Name).ToList();

    public IReadOnlyList<string> Warnings => _warnings;

    public static DirectInputCaptureSession Start(IntPtr windowHandle)
    {
        var warnings = new List<string>();
        IDirectInput8? directInput = null;
        var devices = new List<CapturedDevice>();

        try
        {
            directInput = DInput.DirectInput8Create();
            IList<DeviceInstance> found = directInput.GetDevices(DeviceClass.GameControl, DeviceEnumerationFlags.AttachedOnly);
            foreach (DeviceInstance instance in found)
            {
                InputDeviceInfo info = DirectInputDeviceProvider.Describe(instance);
                IDirectInputDevice8? device = null;
                try
                {
                    device = directInput.CreateDevice(instance.InstanceGuid);
                    var capabilities = device.Capabilities;
                    int buttonCount = Math.Clamp(capabilities.ButtonCount, 0, 128);
                    int povCount = Math.Clamp(capabilities.PovCount, 0, 4);
                    if (buttonCount == 0 && povCount == 0)
                    {
                        // Pedais e eixos analógicos não têm botões/POV para capturar.
                        device.Dispose();
                        continue;
                    }

                    var cooperative = device.SetCooperativeLevel(windowHandle, CooperativeLevel.NonExclusive | CooperativeLevel.Background);
                    if (cooperative.Failure)
                    {
                        warnings.Add($"Não foi possível monitorar \"{info.Name}\" para captura (cooperative level {cooperative.Code:X8}).");
                        device.Dispose();
                        continue;
                    }

                    var format = device.SetDataFormat<RawJoystickState>();
                    if (format.Failure)
                    {
                        warnings.Add($"Não foi possível preparar \"{info.Name}\" para captura (formato {format.Code:X8}).");
                        device.Dispose();
                        continue;
                    }

                    var acquire = device.Acquire();
                    if (acquire.Failure)
                    {
                        warnings.Add($"Não foi possível capturar \"{info.Name}\": outro programa pode estar usando o dispositivo em modo exclusivo.");
                        device.Dispose();
                        continue;
                    }

                    devices.Add(new CapturedDevice(info, device, buttonCount, povCount));
                    device = null;
                }
                catch (Exception ex)
                {
                    warnings.Add($"Falha ao abrir \"{info.Name}\" para captura: {ex.Message}");
                    device?.Dispose();
                }
            }
        }
        catch (Exception ex)
        {
            warnings.Add($"DirectInput indisponível para captura: {ex.Message}");
            directInput?.Dispose();
            directInput = null;
        }

        return new DirectInputCaptureSession(directInput, devices, warnings);
    }

    /// <summary>
    /// Lê o estado atual de cada dispositivo monitorado. A primeira leitura de cada dispositivo só guarda
    /// o estado de referência (botões que já estavam pressionados não disparam captura).
    /// </summary>
    public IReadOnlyList<CaptureSignal> Poll()
    {
        if (_disposed || _devices.Count == 0)
        {
            return Array.Empty<CaptureSignal>();
        }

        List<CaptureSignal>? signals = null;
        foreach (CapturedDevice captured in _devices)
        {
            try
            {
                var poll = captured.Device.Poll();
                if (poll.Failure)
                {
                    // O dispositivo pode ter sido desadquirido (troca de janela, suspensão): tenta re-adquirir.
                    if (captured.Device.Acquire().Failure)
                    {
                        continue;
                    }

                    poll = captured.Device.Poll();
                    if (poll.Failure)
                    {
                        continue;
                    }
                }

                JoystickState state = captured.Device.GetCurrentJoystickState();
                bool[] buttons = state.Buttons ?? Array.Empty<bool>();
                int[] povs = state.PointOfViewControllers ?? Array.Empty<int>();

                int buttonLimit = Math.Min(captured.ButtonCount, buttons.Length);
                int povLimit = Math.Min(captured.PovCount, povs.Length);

                if (!captured.HasBaseline)
                {
                    captured.SetBaseline(buttons, buttonLimit, povs, povLimit);
                    continue;
                }

                for (int i = 0; i < buttonLimit; i++)
                {
                    if (buttons[i] && !captured.LastButtons[i])
                    {
                        (signals ??= new List<CaptureSignal>()).Add(
                            new CaptureSignal(captured.Info, CaptureSignalKind.Button, i + 1, null, 0));
                    }
                }

                for (int k = 0; k < povLimit; k++)
                {
                    int value = povs[k];
                    if (value == captured.LastPovs[k])
                    {
                        continue;
                    }

                    // Centro (-1) ou qualquer valor negativo: apenas atualiza a referência.
                    if (value < 0)
                    {
                        continue;
                    }

                    string? direction = PhysicalToken.PovDirectionFromDegrees(value);
                    if (direction is not null)
                    {
                        (signals ??= new List<CaptureSignal>()).Add(
                            new CaptureSignal(captured.Info, CaptureSignalKind.PointOfView, k + 1, direction, value));
                    }
                    else if (PhysicalToken.IsPovDiagonal(value) || (value > 0 && value < 36000))
                    {
                        (signals ??= new List<CaptureSignal>()).Add(
                            new CaptureSignal(captured.Info, CaptureSignalKind.DiagonalPov, k + 1, null, value));
                    }
                }

                captured.Commit(buttons, buttonLimit, povs, povLimit);
            }
            catch
            {
                // Dispositivo desconectado no meio da captura: tenta re-adquirir na próxima leitura.
                try
                {
                    captured.Device.Unacquire();
                    captured.Device.Acquire();
                }
                catch
                {
                    // melhor esforço; a sessão continua monitorando os demais dispositivos
                }
            }
        }

        return signals ?? (IReadOnlyList<CaptureSignal>)Array.Empty<CaptureSignal>();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        foreach (CapturedDevice captured in _devices)
        {
            try
            {
                captured.Device.Unacquire();
            }
            catch
            {
                // melhor esforço
            }

            captured.Device.Dispose();
        }

        _devices.Clear();
        _directInput?.Dispose();
    }

    private sealed class CapturedDevice
    {
        public CapturedDevice(InputDeviceInfo info, IDirectInputDevice8 device, int buttonCount, int povCount)
        {
            Info = info;
            Device = device;
            ButtonCount = buttonCount;
            PovCount = povCount;
            LastButtons = new bool[buttonCount];
            LastPovs = new int[povCount];
            for (int i = 0; i < LastPovs.Length; i++)
            {
                LastPovs[i] = -1;
            }
        }

        public InputDeviceInfo Info { get; }

        public IDirectInputDevice8 Device { get; }

        public int ButtonCount { get; }

        public int PovCount { get; }

        public bool[] LastButtons { get; }

        public int[] LastPovs { get; }

        public bool HasBaseline { get; private set; }

        public void SetBaseline(bool[] buttons, int buttonLimit, int[] povs, int povLimit)
        {
            Array.Clear(LastButtons);
            for (int i = 0; i < buttonLimit; i++)
            {
                LastButtons[i] = buttons[i];
            }

            for (int k = 0; k < LastPovs.Length; k++)
            {
                LastPovs[k] = -1;
            }

            for (int k = 0; k < povLimit; k++)
            {
                LastPovs[k] = povs[k];
            }

            // Se o estado inicial não pôde ser lido de verdade (arrays vazios), ainda assim considera referência.
            HasBaseline = true;
        }

        public void Commit(bool[] buttons, int buttonLimit, int[] povs, int povLimit)
        {
            for (int i = 0; i < buttonLimit; i++)
            {
                LastButtons[i] = buttons[i];
            }

            for (int k = 0; k < povLimit; k++)
            {
                LastPovs[k] = povs[k];
            }
        }
    }
}
