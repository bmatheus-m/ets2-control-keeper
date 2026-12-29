using Ets2ControlKeeper.Core.Models;

namespace Ets2ControlKeeper.Core.Tests;

internal static class TestPaths
{
    public static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "Fixtures", name);

    public static string ReadFixture(string name) => File.ReadAllText(Fixture(name));

    public static string NewTempDirectory()
    {
        string path = Path.Combine(Path.GetTempPath(), "Ets2ControlKeeper.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    public static void SafeDelete(string directory)
    {
        try
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
        catch
        {
            // limpeza de teste
        }
    }
}

internal sealed class TempFolder : IDisposable
{
    public TempFolder()
    {
        Root = TestPaths.NewTempDirectory();
    }

    public string Root { get; }

    public string Combine(params string[] parts) => Path.Combine(new[] { Root }.Concat(parts).ToArray());

    public void Dispose() => TestPaths.SafeDelete(Root);
}

/// <summary>Home do ETS2 falso para testes de integração, sempre em pasta temporária.</summary>
internal sealed class FakeEts2Home : IDisposable
{
    public const string DragoulHex = "44726167686F756C";
    public const string DragoulName = "Draghoul";

    private readonly TempFolder _temp = new();

    public FakeEts2Home(bool withRealConfig = true)
    {
        Home = _temp.Combine("Euro Truck Simulator 2");
        Directory.CreateDirectory(Home);
        Directory.CreateDirectory(Path.Combine(Home, "steam_profiles"));
        Directory.CreateDirectory(Path.Combine(Home, "profiles"));

        if (withRealConfig)
        {
            File.Copy(TestPaths.Fixture("config-global-real.cfg"), Path.Combine(Home, "config.cfg"));
        }
    }

    public string Home { get; }

    public string SteamRoot => Path.Combine(Home, "steam_profiles");

    public string LocalRoot => Path.Combine(Home, "profiles");

    public string AddSteamProfile(string hexName, bool withControls, bool withConfigLocal = true, string? controlsText = null, string? configLocalText = null)
    {
        return AddProfile(SteamRoot, hexName, withControls, withConfigLocal, controlsText, configLocalText);
    }

    public string AddLocalProfile(string hexName, bool withControls, bool withConfigLocal = true, string? controlsText = null, string? configLocalText = null)
    {
        return AddProfile(LocalRoot, hexName, withControls, withConfigLocal, controlsText, configLocalText);
    }

    private string AddProfile(string root, string hexName, bool withControls, bool withConfigLocal, string? controlsText, string? configLocalText)
    {
        string dir = Path.Combine(root, hexName);
        Directory.CreateDirectory(dir);
        if (withControls)
        {
            File.WriteAllText(
                Path.Combine(dir, "controls.sii"),
                controlsText ?? File.ReadAllText(TestPaths.Fixture("controls-v32-real.sii")));
        }

        if (withConfigLocal)
        {
            File.WriteAllText(
                Path.Combine(dir, "config_local.cfg"),
                configLocalText ?? File.ReadAllText(TestPaths.Fixture("config_local-real.cfg")));
        }

        return dir;
    }

    public void Dispose() => _temp.Dispose();
}

internal static class DeviceFixtures
{
    public const string WheelInstance = "{A6BFD9D0-0398-11F2-8002-444553540000}";
    public const string WheelProduct = "{324511FF-0000-0000-0000-504944564944}";
    public const string PedalsInstance = "{374D1EA0-0398-11F2-8001-444553540000}";
    public const string PedalsProduct = "{A30111FF-0000-0000-0000-504944564944}";

    public const string WheelMovedInstance = "{B6BFD9D0-0398-11F2-8003-444553540000}";
    public const string PedalsMovedInstance = "{474D1EA0-0398-11F2-8004-444553540000}";

    public static InputDeviceInfo Wheel(string instance = WheelInstance) => new(instance, WheelProduct, "PXN-V10 Wheel");

    public static InputDeviceInfo Pedals(string instance = PedalsInstance) => new(instance, PedalsProduct, "PXN-A3?0");

    public static IReadOnlyList<InputDeviceInfo> Both() => [Wheel(), Pedals()];
}

internal static class SampleControls
{
    /// <summary>Arquivo pequeno e válido para testar versões e chaves diferentes.</summary>
    public static string Create(int version = 32, int extraLines = 0, string gear1Value = "joy2.b23")
    {
        var lines = new List<string>
        {
            "device keyboard `sys.keyboard`",
            "device joy `di8.'{374D1EA0-0398-11F2-8001-444553540000}|{A30111FF-0000-0000-0000-504944564944}'`",
            "device joy2 `di8.'{A6BFD9D0-0398-11F2-8002-444553540000}|{324511FF-0000-0000-0000-504944564944}'`",
            "input j_steer `joy2.x`",
            "input j_throttle `joy.y`",
            "constant c_steer_dz 0.020000",
            "constant c_ff_gain 5.000000",
            "mix steering `memory(j_steer_c?1, normalize(j_steer?0))`",
            "mix engine `keyboard.e?0 | semantical.engine?0`",
            $"mix gear1 `{gear1Value}?0 | semantical.gear1?0`",
        };

        for (int i = 0; i < extraLines; i++)
        {
            lines.Add($"mix custom{i} `keyboard.key{i}?0`");
        }

        var builder = new System.Text.StringBuilder();
        builder.Append("SiiNunit\n{\ninput_config : _nameless.1234 {\n");
        builder.Append($" version: {version}\n");
        builder.Append($" config_lines: {lines.Count}\n");
        for (int i = 0; i < lines.Count; i++)
        {
            builder.Append($" config_lines[{i}]: \"{lines[i]}\"\n");
        }

        builder.Append("}\n\n}\n");
        return builder.ToString();
    }
}
