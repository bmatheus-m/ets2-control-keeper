using System.Diagnostics;

namespace Ets2ControlKeeper.Core.Game;

public interface IGameProcessProbe
{
    bool IsRunning();
}

/// <summary>Detecta o executável do ETS2 (eurotrucks2.exe) em execução.</summary>
public sealed class Ets2ProcessProbe : IGameProcessProbe
{
    private static readonly string[] ProcessNames = ["eurotrucks2"];

    public bool IsRunning()
    {
        foreach (string name in ProcessNames)
        {
            Process[] processes = Process.GetProcessesByName(name);
            try
            {
                if (processes.Length > 0)
                {
                    return true;
                }
            }
            finally
            {
                foreach (Process process in processes)
                {
                    process.Dispose();
                }
            }
        }

        return false;
    }
}

public sealed class FixedGameProcessProbe : IGameProcessProbe
{
    private bool _running;

    public FixedGameProcessProbe(bool running)
    {
        _running = running;
    }

    public bool IsRunning() => _running;

    public void SetRunning(bool running) => _running = running;
}
